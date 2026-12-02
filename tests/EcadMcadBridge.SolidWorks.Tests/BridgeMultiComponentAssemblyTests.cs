using EcadMcadBridge.SolidWorks.Assemblies;
using EcadMcadBridge.SolidWorks.Importing;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using Xunit;

namespace EcadMcadBridge.SolidWorks.Tests;

public sealed class BridgeMultiComponentAssemblyTests
{
    [Fact]
    public void ThreeComponents_AreAddedAndVerified()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var components = BuildComponents(temp.Path, 3);
        var cad = FakeCad.Create(components, saveAssemblySucceeds: true, reopenAssemblyWorks: true);
        var assemblyPath = Path.Combine(temp.Path, "assembly.SLDASM");

        var result = new BridgeMultiComponentAssemblyService(cad.SolidWorks, components.Store).Sync(
            components.Components,
            Path.Combine(temp.Path, "template.asmdot"),
            assemblyPath,
            Path.Combine(temp.Path, "work"));

        Assert.True(
            result.Status == BridgeMultiAssemblyStatus.Verified,
            result.Status + ": " + result.Reason + " | " + string.Join("; ", result.Diagnostics));
        Assert.Equal(3, result.Instances.Count);
        Assert.All(result.Instances, item => Assert.Equal("Verified", item.Status));
        Assert.True(result.Saved);
        Assert.True(result.Reopened);
        Assert.True(File.Exists(assemblyPath));
        Assert.Equal(3, cad.AssemblyParts.Count);
    }

    [Fact]
    public void DuplicateLogicalIdentity_IsBlocked()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var components = BuildComponents(temp.Path, 2);
        var cad = FakeCad.Create(components, true, true);
        var duplicate = components.Components
            .Concat(new[] { components.Components[0] })
            .ToArray();

        var result = new BridgeMultiComponentAssemblyService(cad.SolidWorks, components.Store).Sync(
            duplicate,
            Path.Combine(temp.Path, "template.asmdot"),
            Path.Combine(temp.Path, "assembly.SLDASM"),
            Path.Combine(temp.Path, "work"));

        Assert.Equal(BridgeMultiAssemblyStatus.IdentityMismatch, result.Status);
        Assert.Empty(cad.AssemblyParts);
    }

    [Fact]
    public void UnavailableArtifact_IsBlocked()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var components = BuildComponents(temp.Path, 2);
        var cad = FakeCad.Create(components, true, true);
        var broken = components.Components
            .Select((item, index) => index == 1 ? item with { ArtifactId = "prepared-missing" } : item)
            .ToArray();

        var result = new BridgeMultiComponentAssemblyService(cad.SolidWorks, components.Store).Sync(
            broken,
            Path.Combine(temp.Path, "template.asmdot"),
            Path.Combine(temp.Path, "assembly.SLDASM"),
            Path.Combine(temp.Path, "work"));

        Assert.Equal(BridgeMultiAssemblyStatus.Blocked, result.Status);
        Assert.Empty(cad.AssemblyParts);
    }

    [Fact]
    public void SamePartNamesDoNotMergeDistinctComponents()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var components = BuildComponents(temp.Path, 3);
        var cad = FakeCad.Create(components, true, true);

        var result = new BridgeMultiComponentAssemblyService(cad.SolidWorks, components.Store).Sync(
            components.Components,
            Path.Combine(temp.Path, "template.asmdot"),
            Path.Combine(temp.Path, "assembly.SLDASM"),
            Path.Combine(temp.Path, "work"));

        Assert.Equal(BridgeMultiAssemblyStatus.Verified, result.Status);
        Assert.Equal(3, result.Instances.Select(item => item.OccurrenceName).Distinct().Count());
        Assert.Equal(3, result.Instances.Select(item => item.ComponentId).Distinct().Count());
    }

    [Fact]
    public void RepeatSync_IsNoOp()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var components = BuildComponents(temp.Path, 3);
        var cad = FakeCad.Create(components, true, true);
        var service = new BridgeMultiComponentAssemblyService(cad.SolidWorks, components.Store);
        var assemblyPath = Path.Combine(temp.Path, "assembly.SLDASM");

        var first = service.Sync(components.Components, Path.Combine(temp.Path, "template.asmdot"),
            assemblyPath, Path.Combine(temp.Path, "work"));
        var before = File.ReadAllBytes(assemblyPath);
        var second = service.Sync(components.Components, Path.Combine(temp.Path, "template.asmdot"),
            assemblyPath, Path.Combine(temp.Path, "work"));

        Assert.Equal(BridgeMultiAssemblyStatus.Verified, first.Status);
        Assert.Equal(BridgeMultiAssemblyStatus.NoOp, second.Status);
        Assert.Equal(before, File.ReadAllBytes(assemblyPath));
    }

    [Fact]
    public void SecondImportFailure_IsDiagnosedWithoutAssembly()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var components = BuildComponents(temp.Path, 3);
        var cad = FakeCad.Create(components, true, true, failLoadPath: components.StepPaths[1]);

        var result = new BridgeMultiComponentAssemblyService(cad.SolidWorks, components.Store).Sync(
            components.Components,
            Path.Combine(temp.Path, "template.asmdot"),
            Path.Combine(temp.Path, "assembly.SLDASM"),
            Path.Combine(temp.Path, "work"));

        Assert.Equal(BridgeMultiAssemblyStatus.ImportFailed, result.Status);
        Assert.NotEmpty(result.Diagnostics);
    }

    [Fact]
    public void AssemblySaveFailure_IsImportFailed()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var components = BuildComponents(temp.Path, 3);
        var cad = FakeCad.Create(components, saveAssemblySucceeds: false, reopenAssemblyWorks: true);

        var result = new BridgeMultiComponentAssemblyService(cad.SolidWorks, components.Store).Sync(
            components.Components,
            Path.Combine(temp.Path, "template.asmdot"),
            Path.Combine(temp.Path, "assembly.SLDASM"),
            Path.Combine(temp.Path, "work"));

        Assert.Equal(BridgeMultiAssemblyStatus.ImportFailed, result.Status);
        Assert.False(result.Saved);
    }

    [Fact]
    public void AssemblyReopenFailure_IsImportedUnverified()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var components = BuildComponents(temp.Path, 3);
        var cad = FakeCad.Create(components, saveAssemblySucceeds: true, reopenAssemblyWorks: false);

        var result = new BridgeMultiComponentAssemblyService(cad.SolidWorks, components.Store).Sync(
            components.Components,
            Path.Combine(temp.Path, "template.asmdot"),
            Path.Combine(temp.Path, "assembly.SLDASM"),
            Path.Combine(temp.Path, "work"));

        Assert.Equal(BridgeMultiAssemblyStatus.ImportedUnverified, result.Status);
        Assert.True(result.Saved);
        Assert.False(result.Reopened);
    }

    [Fact]
    public void OneComponentGeometryMismatch_BlocksVerified()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var components = BuildComponents(temp.Path, 3);
        var cad = FakeCad.Create(components, true, true, bodyCountOverride: 2);

        var result = new BridgeMultiComponentAssemblyService(cad.SolidWorks, components.Store).Sync(
            components.Components,
            Path.Combine(temp.Path, "template.asmdot"),
            Path.Combine(temp.Path, "assembly.SLDASM"),
            Path.Combine(temp.Path, "work"));

        Assert.NotEqual(BridgeMultiAssemblyStatus.Verified, result.Status);
        Assert.Contains(result.Deviations, item => item.Contains("Body count", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void AddComponentFailure_IsDetectedByComposition()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var components = BuildComponents(temp.Path, 3);
        var cad = FakeCad.Create(components, true, true, addNullIndex: 1);

        var result = new BridgeMultiComponentAssemblyService(cad.SolidWorks, components.Store).Sync(
            components.Components,
            Path.Combine(temp.Path, "template.asmdot"),
            Path.Combine(temp.Path, "assembly.SLDASM"),
            Path.Combine(temp.Path, "work"));

        Assert.NotEqual(BridgeMultiAssemblyStatus.Verified, result.Status);
        Assert.Contains(result.Deviations, item =>
            item.Contains("count", StringComparison.OrdinalIgnoreCase)
            || item.Contains("missing", StringComparison.OrdinalIgnoreCase));
    }

    private static ComponentSet BuildComponents(string directory, int count)
    {
        var store = new BridgePreparedGeometryArtifactStore(Path.Combine(directory, "prepared"));
        var fixtures = new[] { StepTestFixtures.OneBody, StepTestFixtures.TwoBodies, StepTestFixtures.OneBodyB };
        var components = new List<BridgeAssemblyComponent>();
        var stepPaths = new List<string>();
        var geometries = new Dictionary<string, (int Solid, double[] Box)>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < count; index++)
        {
            var source = Path.Combine(directory, "component-" + index + ".step");
            File.WriteAllText(source, fixtures[index % fixtures.Length]);
            var hash = Convert.ToHexString(
                    System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(source)))
                .ToLowerInvariant();
            var artifact = new StepGeometryPreparationPipeline(store).Prepare(
                new BridgePreparationTask("task-" + index, hash, "geometry-" + index, "package", true, hash, source));
            Assert.Equal(BridgePreparationStatus.Prepared, artifact.Status);
            store.TryGetContentPath(artifact.ArtifactId, out var stepPath, out _);
            stepPaths.Add(stepPath);
            geometries[stepPath] = (artifact.BodyCount, artifact.BoundingBox
                .Split(',', StringSplitOptions.TrimEntries)
                .Select(value => double.Parse(value, System.Globalization.CultureInfo.InvariantCulture))
                .ToArray());
            components.Add(new BridgeAssemblyComponent("component-" + index, 0, artifact.ArtifactId));
        }

        return new ComponentSet(store, components.ToArray(), stepPaths.ToArray(), geometries);
    }

    private sealed record ComponentSet(
        BridgePreparedGeometryArtifactStore Store,
        BridgeAssemblyComponent[] Components,
        string[] StepPaths,
        Dictionary<string, (int Solid, double[] Box)> Geometries);

    private sealed class FakeCad
    {
        private FakeCad(
            ISldWorks solidWorks,
            List<string> assemblyParts,
            bool saveAssemblySucceeds,
            bool reopenAssemblyWorks,
            string? failLoadPath,
            int? addNullIndex,
            int? bodyCountOverride)
        {
            SolidWorks = solidWorks;
            AssemblyParts = assemblyParts;
        }

        public ISldWorks SolidWorks { get; }

        public List<string> AssemblyParts { get; }

        public static FakeCad Create(
            ComponentSet components,
            bool saveAssemblySucceeds,
            bool reopenAssemblyWorks,
            string? failLoadPath = null,
            int? addNullIndex = null,
            int? bodyCountOverride = null)
        {
            var assemblyParts = new List<string>();
            var partsByStep = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            var partsByPath = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            object? lastImportedPart = null;

            object BuildPart((int Solid, double[] Box) geometry)
            {
                var bodies = new object[geometry.Solid];
                for (var index = 0; index < geometry.Solid; index++)
                {
                    bodies[index] = InteropFakes.Create<IBody2>((method, _) =>
                        method == "GetBodyBox"
                            ? geometry.Box.Select(value => value / 1000.0).ToArray()
                            : null);
                }

                var solidBodies = bodyCountOverride is null
                    ? bodies
                    : new object[bodyCountOverride.Value];
                if (bodyCountOverride is int overrideCount && overrideCount != geometry.Solid)
                {
                    for (var index = 0; index < overrideCount; index++)
                        solidBodies[index] = bodies[0];
                }

                var extension = InteropFakes.Create<ModelDocExtension>((method, args) =>
                {
                    if (method != "SaveAs3" || args is not { Length: > 0 } || args[0] is not string path)
                        return null;
                    File.WriteAllText(path, "SLDPRT");
                    if (lastImportedPart is not null)
                        partsByPath[path] = lastImportedPart;
                    return true;
                });
                return InteropFakes.Create<IFakePartDocument>((method, args) => method switch
                {
                    "GetType" => (int)swDocumentTypes_e.swDocPART,
                    "get_Extension" => extension,
                    "GetBodies2" => (int?)args?[0] == (int)swBodyType_e.swSolidBody
                        ? solidBodies
                        : Array.Empty<object>(),
                    _ => null,
                });
            }

            foreach (var (stepPath, geometry) in components.Geometries)
                partsByStep[stepPath] = BuildPart(geometry);

            var assemblyExtension = InteropFakes.Create<ModelDocExtension>((method, args) =>
            {
                if (method != "SaveAs3" || args is not { Length: > 0 } || args[0] is not string path)
                    return null;
                if (!saveAssemblySucceeds)
                    return false;
                File.WriteAllText(path, "SLDASM");
                return true;
            });

            object? assemblyProxy = null;
            var addIndex = 0;
            assemblyProxy = InteropFakes.Create<IFakeAssemblyDocument>((method, args) => method switch
            {
                "GetType" => (int)swDocumentTypes_e.swDocASSEMBLY,
                "get_Extension" => assemblyExtension,
                "AddComponent5" => AddComponent(args),
                "GetComponents" => BuildComponents(),
                _ => null,
            });

            object? AddComponent(object?[]? args)
            {
                if (addNullIndex is int failIndex && addIndex == failIndex)
                {
                    addIndex++;
                    return null;
                }

                addIndex++;
                if (args is not { Length: > 0 } || args[0] is not string partPath)
                    return null;
                assemblyParts.Add(partPath);
                return null;
            }

            object[] BuildComponents() =>
                assemblyParts.Select(ComponentFor).ToArray();

            object PartForPath(string partPath)
            {
                if (!partsByPath.TryGetValue(partPath, out var part))
                {
                    part = BuildPart((1, new double[] { 0, 0, 0, 10, 10, 10 }));
                    partsByPath[partPath] = part;
                }

                return part;
            }

            object ComponentFor(string partPath) =>
                InteropFakes.Create<IComponent2>((method, _) => method switch
                {
                    "get_Name2" => Path.GetFileNameWithoutExtension(partPath),
                    "GetModelDoc2" => PartForPath(partPath),
                    "GetPathName" => partPath,
                    _ => null,
                });

            var template = InteropFakes.Create<IFakeAssemblyDocument>((method, _) => method switch
            {
                "GetType" => (int)swDocumentTypes_e.swDocASSEMBLY,
                "get_Extension" => assemblyExtension,
                "GetComponents" => BuildComponents(),
                _ => null,
            });

            var importData = InteropFakes.Create<IImportStepData>((_, _) => null);
            var (proxy, _) = RecordingSldWorksProxy.Create((method, args) =>
            {
                switch (method)
                {
                    case "GetImportFileData":
                        return importData;
                    case "LoadFile4":
                        if (args is { Length: > 0 } && args[0] is string loadPath)
                        {
                            if (failLoadPath is not null
                                && string.Equals(loadPath, failLoadPath, StringComparison.OrdinalIgnoreCase))
                            {
                                return null;
                            }

                            var part = partsByStep.TryGetValue(loadPath, out var known)
                                ? known
                                : BuildPart((1, new double[] { 0, 0, 0, 10, 10, 10 }));
                            lastImportedPart = part;
                            return part;
                        }

                        return null;
                    case "NewDocument":
                        return assemblyProxy;
                    case "OpenDoc6":
                        if (args is { Length: > 0 } && args[0] is string openPath)
                        {
                            if (openPath.EndsWith(".SLDASM", StringComparison.OrdinalIgnoreCase))
                                return reopenAssemblyWorks ? assemblyProxy : null;
                            if (openPath.EndsWith(".SLDPRT", StringComparison.OrdinalIgnoreCase))
                                return PartForPath(openPath);
                        }

                        return null;
                    case "ActivateDoc3":
                        return assemblyProxy;
                    case "CloseDoc":
                        return null;
                    default:
                        return null;
                }
            });
            return new FakeCad(proxy, assemblyParts, saveAssemblySucceeds, reopenAssemblyWorks,
                failLoadPath, addNullIndex, bodyCountOverride);
        }
    }
}
