using System.Reflection;
using EcadMcadBridge.Core.Model;
using EcadMcadBridge.Core.Packaging;
using EcadMcadBridge.Core.Placement;
using EcadMcadBridge.SolidWorks.Assemblies;
using EcadMcadBridge.SolidWorks.Importing;
using EcadMcadBridge.SolidWorks.Placement;
using SolidWorks.Interop.sldworks;
using Xunit;

namespace EcadMcadBridge.SolidWorks.Tests;

/// <summary>
/// Service-level fail-closed tests. The proxy records calls instead of opening CAD documents;
/// no SOLIDWORKS runtime is involved.
/// </summary>
public sealed class SolidWorksAssemblySyncServiceTests
{
    private static readonly Matrix4x4D StoredTransform = Matrix4x4D.CreateTranslation(12.5, 34.25, 1.0);

    [Fact]
    public void TruncatedInventory_FailsBeforeAnyCadCall()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var package = WritePackage(temp.Path, componentCount: 2);
        var importPlan = SolidWorksImportPlanBuilder.Build(
            package.Read,
            package.Directory,
            Path.Combine(temp.Path, "native"));
        var full = SolidWorksPlacementRequestBuilder.Build(package.Read, importPlan, maxComponents: int.MaxValue);
        var truncated = SolidWorksPlacementRequestBuilder.Build(package.Read, importPlan, maxComponents: 1);
        Assert.True(full.IsValid);
        Assert.True(truncated.IsValid);
        Assert.Equal(2, full.SupportedBodyReferences);
        Assert.Single(truncated.Requests);

        var assemblyPath = Path.Combine(temp.Path, "bridge.SLDASM");
        File.WriteAllText(assemblyPath, string.Empty);
        var (solidWorks, recorder) = RecordingSldWorksProxy.Create();
        var service = new SolidWorksAssemblySyncService(solidWorks);

        var result = service.Sync(assemblyPath, package.Read, importPlan, truncated);

        Assert.False(result.Success);
        Assert.Equal("failed", result.Status);
        Assert.Contains(result.Diagnostics, item => item.Code == "SW-SYNC-137");
        Assert.DoesNotContain("OpenDoc6", recorder.Calls);
        Assert.DoesNotContain("Save3", recorder.Calls);
        Assert.False(File.Exists(BridgeAssemblyState.SidePathFor(assemblyPath)));
    }

    [Fact]
    public void CorruptState_FailsBeforeAnyCadCall()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var package = WritePackage(temp.Path, componentCount: 1);
        var importPlan = SolidWorksImportPlanBuilder.Build(
            package.Read,
            package.Directory,
            Path.Combine(temp.Path, "native"));
        var placement = SolidWorksPlacementRequestBuilder.Build(package.Read, importPlan, maxComponents: int.MaxValue);
        Assert.True(placement.IsValid);

        var assemblyPath = Path.Combine(temp.Path, "bridge.SLDASM");
        File.WriteAllText(assemblyPath, string.Empty);
        File.WriteAllText(BridgeAssemblyState.SidePathFor(assemblyPath), "{");
        var (solidWorks, recorder) = RecordingSldWorksProxy.Create();

        var result = new SolidWorksAssemblySyncService(solidWorks).Sync(
            assemblyPath,
            package.Read,
            importPlan,
            placement);

        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, item => item.Code == "SW-SYNC-106");
        Assert.DoesNotContain("OpenDoc6", recorder.Calls);
    }

    [Fact]
    public void MissingState_FailsBeforeAnyCadCall()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var package = WritePackage(temp.Path, componentCount: 1);
        var importPlan = SolidWorksImportPlanBuilder.Build(
            package.Read,
            package.Directory,
            Path.Combine(temp.Path, "native"));
        var placement = SolidWorksPlacementRequestBuilder.Build(package.Read, importPlan, maxComponents: int.MaxValue);
        var assemblyPath = Path.Combine(temp.Path, "bridge.SLDASM");
        File.WriteAllText(assemblyPath, string.Empty);
        var (solidWorks, recorder) = RecordingSldWorksProxy.Create();

        var result = new SolidWorksAssemblySyncService(solidWorks).Sync(
            assemblyPath,
            package.Read,
            importPlan,
            placement);

        Assert.False(result.Success);
        Assert.Equal("failed", result.Status);
        Assert.Contains(result.Diagnostics, item => item.Code == "SW-SYNC-106");
        Assert.DoesNotContain("OpenDoc6", recorder.Calls);
    }

    [Fact]
    public void ForeignState_FailsBeforeAnyCadCall()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var package = WritePackage(temp.Path, componentCount: 1);
        var importPlan = SolidWorksImportPlanBuilder.Build(
            package.Read,
            package.Directory,
            Path.Combine(temp.Path, "native"));
        var placement = SolidWorksPlacementRequestBuilder.Build(package.Read, importPlan, maxComponents: int.MaxValue);
        var assemblyPath = Path.Combine(temp.Path, "bridge.SLDASM");
        File.WriteAllText(assemblyPath, string.Empty);
        BridgeAssemblyStateStore.Write(
            BridgeAssemblyState.SidePathFor(assemblyPath),
            new BridgeAssemblyState(
                BridgeAssemblyState.SchemaName,
                BridgeAssemblyState.SchemaVersionValue,
                "other.SLDASM",
                Array.Empty<BridgeAssemblyEntity>(),
                null));
        var (solidWorks, recorder) = RecordingSldWorksProxy.Create();

        var result = new SolidWorksAssemblySyncService(solidWorks).Sync(
            assemblyPath,
            package.Read,
            importPlan,
            placement);

        Assert.False(result.Success);
        Assert.Equal("failed", result.Status);
        Assert.Contains(result.Diagnostics, item => item.Code == "SW-SYNC-107");
        Assert.DoesNotContain("OpenDoc6", recorder.Calls);
    }

    [Fact]
    public void DuplicateIdentityMap_FailsBeforeAnyCadCall()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var package = WritePackage(temp.Path, componentCount: 1);
        var importPlan = SolidWorksImportPlanBuilder.Build(
            package.Read,
            package.Directory,
            Path.Combine(temp.Path, "native"));
        var placement = SolidWorksPlacementRequestBuilder.Build(package.Read, importPlan, maxComponents: int.MaxValue);
        var assemblyPath = Path.Combine(temp.Path, "bridge.SLDASM");
        File.WriteAllText(assemblyPath, string.Empty);
        BridgeAssemblyStateStore.Write(
            BridgeAssemblyState.SidePathFor(assemblyPath),
            new BridgeAssemblyState(
                BridgeAssemblyState.SchemaName,
                BridgeAssemblyState.SchemaVersionValue,
                Path.GetFileName(assemblyPath),
                Array.Empty<BridgeAssemblyEntity>(),
                null)
            {
                Identities = new[]
                {
                    new BridgeOccurrenceIdentity(7, "BRIDGE-first", "component-1", 0, "sync-1", "a.SLDPRT"),
                    new BridgeOccurrenceIdentity(7, "BRIDGE-second", "component-1", 0, "sync-1", "a.SLDPRT"),
                },
            });
        var (solidWorks, recorder) = RecordingSldWorksProxy.Create();

        var result = new SolidWorksAssemblySyncService(solidWorks).Sync(
            assemblyPath,
            package.Read,
            importPlan,
            placement);

        Assert.False(result.Success);
        Assert.Equal("failed", result.Status);
        var diagnostic = Assert.Single(result.Diagnostics, item => item.Code == "SW-SYNC-106");
        Assert.Contains("duplicated", diagnostic.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("OpenDoc6", recorder.Calls);
    }

    [Fact]
    public void ComException_ReturnsFailureInsteadOfEscaping()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var package = WritePackage(temp.Path, componentCount: 1);
        var importPlan = SolidWorksImportPlanBuilder.Build(
            package.Read,
            package.Directory,
            Path.Combine(temp.Path, "native"));
        var placement = SolidWorksPlacementRequestBuilder.Build(package.Read, importPlan, maxComponents: int.MaxValue);
        var assemblyPath = Path.Combine(temp.Path, "bridge.SLDASM");
        File.WriteAllText(assemblyPath, string.Empty);
        BridgeAssemblyStateStore.Write(
            BridgeAssemblyState.SidePathFor(assemblyPath),
            new BridgeAssemblyState(
                BridgeAssemblyState.SchemaName,
                BridgeAssemblyState.SchemaVersionValue,
                Path.GetFileName(assemblyPath),
                Array.Empty<BridgeAssemblyEntity>(),
                null));
        var (solidWorks, recorder) = RecordingSldWorksProxy.Create();
        recorder.Handler = (method, _) => method == "GetOpenDocument"
            ? throw new InvalidOperationException("simulated COM failure")
            : null;

        var result = new SolidWorksAssemblySyncService(solidWorks).Sync(
            assemblyPath,
            package.Read,
            importPlan,
            placement);

        Assert.False(result.Success);
        Assert.Equal("failed", result.Status);
        Assert.Contains(result.Diagnostics, item => item.Code == "SW-SYNC-136");
        Assert.Contains("GetOpenDocument", recorder.Calls);
    }

    [Fact]
    public void SavedStateMismatch_IsReportedAsFailure()
    {
        var entity = new BridgeAssemblyEntity(
            "component-1",
            0,
            "R1",
            SolidWorksAssemblySyncPlanner.BuildOccurrenceName("component-1", 0),
            "asset-a.SLDPRT",
            StoredTransform,
            BridgeAssemblyEntityStatus.Active);
        var state = new BridgeAssemblyState(
            BridgeAssemblyState.SchemaName,
            BridgeAssemblyState.SchemaVersionValue,
            "bridge.SLDASM",
            new[] { entity },
            null);
        var diagnostics = new List<SolidWorksDiagnostic>();
        var mismatched = new[]
        {
            new SolidWorksAssemblyComponentSnapshot(
                entity.OccurrenceName,
                entity.NativePartFileName,
                Matrix4x4D.CreateTranslation(99, 99, 1),
                false),
        };

        Assert.False(SolidWorksAssemblySyncService.VerifyPersistedState(state, mismatched, null, diagnostics));
        Assert.Contains(diagnostics, item => item.Code == "SW-SYNC-142");
    }

    [Fact]
    public void VerifyPersistedState_UsesGetIdWhenOccurrenceNameDiffers()
    {
        var entity = new BridgeAssemblyEntity(
            "component-1", 0, "R1", "BRIDGE-old", "asset-a.SLDPRT", StoredTransform,
            BridgeAssemblyEntityStatus.Active);
        var board = new BridgeAssemblyBoardEntity("BRIDGE-BOARD", "board.SLDPRT", StoredTransform);
        var state = new BridgeAssemblyState(
            BridgeAssemblyState.SchemaName,
            BridgeAssemblyState.SchemaVersionValue,
            "bridge.SLDASM",
            new[] { entity },
            board)
        {
            Identities = new[]
            {
                new BridgeOccurrenceIdentity(27, "BRIDGE-old", "component-1", 0, "sync-1", "asset-a.SLDPRT"),
                new BridgeOccurrenceIdentity(30, "BRIDGE-BOARD", "board", 0, "sync-1", "board.SLDPRT"),
            },
        };
        var actual = new[]
        {
            new SolidWorksAssemblyComponentSnapshot("file-component-1", "asset-a.SLDPRT", StoredTransform, false, false, 27),
            new SolidWorksAssemblyComponentSnapshot("file-board-1", "board.SLDPRT", StoredTransform, true, false, 30),
        };
        var diagnostics = new List<SolidWorksDiagnostic>();

        Assert.True(SolidWorksAssemblySyncService.VerifyPersistedState(state, actual, null, diagnostics));
        Assert.Empty(diagnostics);
    }

    [Fact]
    public void VerifyPersistedState_MissingGetIdDoesNotFallBackToName()
    {
        var entity = new BridgeAssemblyEntity(
            "component-1", 0, "R1", "BRIDGE-old", "asset-a.SLDPRT", StoredTransform,
            BridgeAssemblyEntityStatus.Active);
        var state = new BridgeAssemblyState(
            BridgeAssemblyState.SchemaName,
            BridgeAssemblyState.SchemaVersionValue,
            "bridge.SLDASM",
            new[] { entity },
            null)
        {
            Identities = new[]
            {
                new BridgeOccurrenceIdentity(27, "BRIDGE-old", "component-1", 0, "sync-1", "asset-a.SLDPRT"),
            },
        };
        var actual = new[]
        {
            new SolidWorksAssemblyComponentSnapshot("BRIDGE-old", "asset-a.SLDPRT", StoredTransform, false, false, 28),
        };
        var diagnostics = new List<SolidWorksDiagnostic>();

        Assert.False(SolidWorksAssemblySyncService.VerifyPersistedState(state, actual, null, diagnostics));
        Assert.Contains(diagnostics, item => item.Code == "SW-SYNC-142");
    }

    [Fact]
    public void ReactivateDecision_MarksTheEntityActiveAgain()
    {
        var stale = new BridgeAssemblyEntity(
            "component-1",
            0,
            "R1",
            SolidWorksAssemblySyncPlanner.BuildOccurrenceName("component-1", 0),
            "asset-a.SLDPRT",
            StoredTransform,
            BridgeAssemblyEntityStatus.Stale);
        var state = new BridgeAssemblyState(
            BridgeAssemblyState.SchemaName,
            BridgeAssemblyState.SchemaVersionValue,
            "bridge.SLDASM",
            new[] { stale },
            null);
        var request = new SolidWorksPlacedOccurrence(
            "component-1",
            "R1",
            0,
            Path.Combine("native", "asset-a.SLDPRT"),
            StoredTransform);
        var plan = new SolidWorksSyncPlan(
            new[]
            {
                new SolidWorksSyncDecision(
                    SolidWorksAssemblySyncPlanner.BuildKey("component-1", 0),
                    "component-1",
                    0,
                    "R1",
                    SolidWorksSyncAction.Reactivate,
                    stale.OccurrenceName,
                    "asset-a.SLDPRT",
                    "asset-a.SLDPRT",
                    "reactivated"),
            },
            Array.Empty<SolidWorksDiagnostic>(),
            0,
            0,
            0,
            1,
            0);

        var next = SolidWorksAssemblySyncService.BuildNextState(
            state,
            plan,
            new Dictionary<string, SolidWorksPlacedOccurrence>
            {
                [SolidWorksAssemblySyncPlanner.BuildKey("component-1", 0)] = request,
            });

        var entity = Assert.Single(next.Entities);
        Assert.Equal(BridgeAssemblyEntityStatus.Active, entity.Status);
        Assert.Equal(stale.OccurrenceName, entity.OccurrenceName);
        Assert.Equal(StoredTransform, entity.AppliedTransform);
    }

    [Fact]
    public void FailureStatus_DistinguishesSavedAssemblyFromUncertainMutation()
    {
        Assert.Equal("state_update_required", SolidWorksAssemblySyncService.SyncFailureStatus(true, false, 2));
        Assert.Equal("uncertain", SolidWorksAssemblySyncService.SyncFailureStatus(false, false, 1));
        Assert.Equal("failed", SolidWorksAssemblySyncService.SyncFailureStatus(false, false, 0));
        Assert.Equal(
            "verification_failed",
            SolidWorksAssemblySyncService.SyncFailureStatus(true, false, 1, verificationFailed: true));
    }

    internal static (PackageReadResult Read, string Directory) WritePackage(
        string directory,
        int componentCount,
        int uniqueAssetCount = 0)
    {
        var ids = Enumerable.Range(1, componentCount)
            .Select(index => "component-" + index.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .ToArray();
        var snapshot = PlanTestFixture.Snapshot(ids);
        var assetCount = uniqueAssetCount <= 0
            ? componentCount
            : Math.Min(uniqueAssetCount, componentCount);
        var assets = Enumerable.Range(0, assetCount)
            .Select(index =>
            {
                var assetKey = "a" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
                var step = Path.Combine(directory, assetKey + ".step");
                File.WriteAllText(
                    step,
                    StepTestFixtures.OneBody + "\n// asset " + assetKey);
                return (assetKey, step);
            })
            .ToArray();
        var written = ExchangePackageWriter.Write(
            directory,
            snapshot,
            new PackageWriteOptions
            {
                PackageId = Guid.Parse("66666666-6666-6666-6666-666666666666"),
                CreatedAtUtc = new DateTimeOffset(2026, 11, 30, 0, 0, 0, TimeSpan.Zero),
                Producer = new PackageProducer { Component = "EcadMcadBridge.Tests", Version = "0.4.0" },
                Source = new PackageSource
                {
                    Cad = "altium",
                    DocumentSha256 = "dddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddd",
                },
                Capabilities = new[] { "component-placement" },
            },
            new ComponentModelsWriteRequest
            {
                Assets = assets
                    .Select(item => new ComponentModelAssetSource
                    {
                        AssetKey = item.assetKey,
                        SourcePath = item.step,
                        Format = ComponentModelAssetFormat.StepAp214,
                    })
                    .ToArray(),
                Components = ids
                    .Select((id, index) => new ComponentModelWriteEntry
                    {
                        ComponentId = id,
                        Designator = "U" + (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
                        Bodies = new[]
                        {
                            new ComponentBodyWriteEntry
                            {
                                BodyOrdinal = 0,
                                Representation = ComponentModelRepresentation.Generic,
                                SourceOrigin = ComponentModelSourceOrigin.Embedded,
                                AssetAcquisition = ComponentModelAssetAcquisition.SdkExport,
                                AssetKey = assets[index % assetCount].assetKey,
                                Origin = new ModelOrigin { XIu = 0, XMm = 0, YIu = 0, YMm = 0 },
                                State = new ModelState
                                {
                                    RotationXDegRaw = 0,
                                    RotationYDegRaw = 0,
                                    RotationZDegRaw = 0,
                                    DzIu = 0,
                                    DzMm = 0,
                                },
                                ModelRotationDegRaw = 0,
                                BodyProjection = ComponentBodyProjection.Top,
                                ModelStateSource = ComponentModelStateSource.PlacedBodyEffective,
                                StandoffHeight = LengthValue.FromIu(0),
                                OverallHeight = LengthValue.FromIu(3_000_000),
                            },
                        },
                    })
                    .ToArray(),
            });
        Assert.True(written.IsSuccess, string.Join("; ", written.Errors.Select(item => item.Message)));

        var read = ExchangePackageReader.Read(written.PackageDirectory!);
        Assert.True(read.IsSuccess, string.Join("; ", read.Errors.Select(item => item.Message)));
        return (read, written.PackageDirectory!);
    }
}

/// <summary>Records ISldWorks calls; returns inert values unless a test supplies a handler.</summary>
public class RecordingSldWorksProxy : DispatchProxy
{
    public List<string> Calls { get; } = new();

    public Func<string, object?[]?, object?>? Handler { get; set; }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        var method = targetMethod?.Name ?? string.Empty;
        Calls.Add(method);
        return Handler?.Invoke(method, args);
    }

    internal static (ISldWorks Proxy, RecordingSldWorksProxy Recorder) Create(
        Func<string, object?[]?, object?>? handler = null)
    {
        var proxy = DispatchProxy.Create<ISldWorks, RecordingSldWorksProxy>();
        var recorder = (RecordingSldWorksProxy)(object)proxy;
        recorder.Handler = handler;
        return (proxy, recorder);
    }
}
