using System.Text.Json;
using EcadMcadBridge.SolidWorks.Assemblies;
using EcadMcadBridge.SolidWorks.Importing;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using Xunit;

namespace EcadMcadBridge.SolidWorks.Tests;

public sealed class BridgeStepPartImportTests
{
    [Fact]
    public void ValidPreparedStep_IsImportedAndVerified()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var (store, artifact) = PrepareArtifact(temp.Path);
        var cad = FakeCad.Create(solidBodies: 1, box: ExpectedBox(), saveSucceeds: true, reopenWorks: true);
        var target = Path.Combine(temp.Path, "part.SLDPRT");

        var result = new BridgeStepPartImportService(cad.SolidWorks, store).Import(artifact.ArtifactId, target);

        Assert.Equal(BridgePartImportStatus.Verified, result.Status);
        Assert.True(result.Saved);
        Assert.True(result.ReopenedDocument);
        Assert.NotNull(result.Imported);
        Assert.NotNull(result.Reopened);
        Assert.True(File.Exists(target));
        Assert.Contains("LoadFile4", cad.Calls);
        Assert.Contains("OpenDoc6", cad.Calls);
    }

    [Fact]
    public void TamperedStepContent_IsBlockedBeforeCad()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var (store, artifact) = PrepareArtifact(temp.Path);
        store.TryGetContentPath(artifact.ArtifactId, out var path, out _);
        File.WriteAllText(path, "tampered");
        var cad = FakeCad.Create(1, ExpectedBox(), true, true);

        var result = new BridgeStepPartImportService(cad.SolidWorks, store)
            .Import(artifact.ArtifactId, Path.Combine(temp.Path, "part.SLDPRT"));

        Assert.Equal(BridgePartImportStatus.Blocked, result.Status);
        Assert.DoesNotContain("LoadFile4", cad.Calls);
    }

    [Fact]
    public void MetadataShaMismatch_IsBlocked()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var (store, artifact) = PrepareArtifact(temp.Path);
        RewriteMetadata(store.DirectoryPath, artifact with { PreparedSha256 = new string('0', 64) });
        var cad = FakeCad.Create(1, ExpectedBox(), true, true);

        var result = new BridgeStepPartImportService(cad.SolidWorks, store)
            .Import(artifact.ArtifactId, Path.Combine(temp.Path, "part.SLDPRT"));

        Assert.Equal(BridgePartImportStatus.Blocked, result.Status);
        Assert.DoesNotContain("LoadFile4", cad.Calls);
    }

    [Fact]
    public void UnprovenProvenance_IsBlocked()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var (store, artifact) = PrepareArtifact(temp.Path);
        RewriteMetadata(store.DirectoryPath, artifact with { Provenance = "unknown" });
        var cad = FakeCad.Create(1, ExpectedBox(), true, true);

        var result = new BridgeStepPartImportService(cad.SolidWorks, store)
            .Import(artifact.ArtifactId, Path.Combine(temp.Path, "part.SLDPRT"));

        Assert.Equal(BridgePartImportStatus.Blocked, result.Status);
        Assert.DoesNotContain("LoadFile4", cad.Calls);
    }

    [Fact]
    public void UnsupportedUnits_AreBlocked()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var (store, artifact) = PrepareArtifact(temp.Path);
        RewriteMetadata(store.DirectoryPath, artifact with { Units = "inch" });
        var cad = FakeCad.Create(1, ExpectedBox(), true, true);

        var result = new BridgeStepPartImportService(cad.SolidWorks, store)
            .Import(artifact.ArtifactId, Path.Combine(temp.Path, "part.SLDPRT"));

        Assert.Equal(BridgePartImportStatus.Blocked, result.Status);
        Assert.DoesNotContain("LoadFile4", cad.Calls);
    }

    [Fact]
    public void BodyCountMismatch_IsGeometryMismatch()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var (store, artifact) = PrepareArtifact(temp.Path);
        var cad = FakeCad.Create(solidBodies: 2, box: ExpectedBox(), saveSucceeds: true, reopenWorks: true);

        var result = new BridgeStepPartImportService(cad.SolidWorks, store)
            .Import(artifact.ArtifactId, Path.Combine(temp.Path, "part.SLDPRT"));

        Assert.Equal(BridgePartImportStatus.GeometryMismatch, result.Status);
        Assert.Contains(result.Deviations, item => item.Contains("Body count", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void BoundingBoxMismatch_IsGeometryMismatch()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var (store, artifact) = PrepareArtifact(temp.Path);
        var shifted = ExpectedBox();
        shifted[0] += 5;
        shifted[3] += 5;
        var cad = FakeCad.Create(solidBodies: 1, box: shifted, saveSucceeds: true, reopenWorks: true);

        var result = new BridgeStepPartImportService(cad.SolidWorks, store)
            .Import(artifact.ArtifactId, Path.Combine(temp.Path, "part.SLDPRT"));

        Assert.Equal(BridgePartImportStatus.GeometryMismatch, result.Status);
        Assert.Contains(result.Deviations, item =>
            item.Contains("bounding box", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void EmptyPart_IsNotVerified()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var (store, artifact) = PrepareArtifact(temp.Path);
        var cad = FakeCad.Create(solidBodies: 0, box: ExpectedBox(), saveSucceeds: true, reopenWorks: true);

        var result = new BridgeStepPartImportService(cad.SolidWorks, store)
            .Import(artifact.ArtifactId, Path.Combine(temp.Path, "part.SLDPRT"));

        Assert.Equal(BridgePartImportStatus.GeometryMismatch, result.Status);
        Assert.NotEqual(BridgePartImportStatus.Verified, result.Status);
    }

    [Fact]
    public void ImportFailure_IsJournaledAndNotVerified()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var (store, artifact) = PrepareArtifact(temp.Path);
        var cad = FakeCad.Create(1, ExpectedBox(), true, true, loadFails: true);
        var journal = new BridgeSyncExecutionJournalService(Path.Combine(temp.Path, "journal"));
        var executionId = BeginJournal(journal, Path.Combine(temp.Path, "assembly.SLDASM"), artifact);

        var result = new BridgeStepPartImportService(cad.SolidWorks, store)
            .Import(artifact.ArtifactId, Path.Combine(temp.Path, "part.SLDPRT"), journal, executionId);

        Assert.True(
            result.Status == BridgePartImportStatus.ImportFailed,
            result.Status + ": " + result.Reason + " | " + string.Join("; ", result.Diagnostics));
        var entry = journal.TryRead(executionId, out var error);
        Assert.NotNull(entry);
        Assert.Contains(entry!.Steps, step => step.Result == BridgeSyncStepStatus.Failed);
    }

    [Fact]
    public void SaveFailure_IsImportFailed()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var (store, artifact) = PrepareArtifact(temp.Path);
        var cad = FakeCad.Create(1, ExpectedBox(), saveSucceeds: false, reopenWorks: true);

        var result = new BridgeStepPartImportService(cad.SolidWorks, store)
            .Import(artifact.ArtifactId, Path.Combine(temp.Path, "part.SLDPRT"));

        Assert.Equal(BridgePartImportStatus.ImportFailed, result.Status);
        Assert.True(result.Imported is not null);
    }

    [Fact]
    public void ReopenFailure_IsImportedUnverified()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var (store, artifact) = PrepareArtifact(temp.Path);
        var cad = FakeCad.Create(1, ExpectedBox(), saveSucceeds: true, reopenWorks: false);

        var result = new BridgeStepPartImportService(cad.SolidWorks, store)
            .Import(artifact.ArtifactId, Path.Combine(temp.Path, "part.SLDPRT"));

        Assert.Equal(BridgePartImportStatus.ImportedUnverified, result.Status);
        Assert.False(result.ReopenedDocument);
    }

    [Fact]
    public void ReopenGeometryMismatch_IsGeometryMismatch()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var (store, artifact) = PrepareArtifact(temp.Path);
        var reopenedBox = ExpectedBox();
        reopenedBox[3] += 10;
        var cad = FakeCad.Create(
            1, ExpectedBox(), true, true,
            reopenedBox: reopenedBox);

        var result = new BridgeStepPartImportService(cad.SolidWorks, store)
            .Import(artifact.ArtifactId, Path.Combine(temp.Path, "part.SLDPRT"));

        Assert.Equal(BridgePartImportStatus.GeometryMismatch, result.Status);
        Assert.NotNull(result.Reopened);
        Assert.Contains(result.Deviations, item =>
            item.Contains("Reopened", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void RepeatImport_DoesNotCreateDuplicatePart()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var (store, artifact) = PrepareArtifact(temp.Path);
        var cad = FakeCad.Create(1, ExpectedBox(), true, true);
        var service = new BridgeStepPartImportService(cad.SolidWorks, store);
        var target = Path.Combine(temp.Path, "part.SLDPRT");

        var first = service.Import(artifact.ArtifactId, target);
        var before = File.ReadAllBytes(target);
        var second = service.Import(artifact.ArtifactId, target);

        Assert.Equal(BridgePartImportStatus.Verified, first.Status);
        Assert.Equal(BridgePartImportStatus.Blocked, second.Status);
        Assert.Equal(before, File.ReadAllBytes(target));
    }

    [Fact]
    public void MissingArtifact_IsBlocked()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var store = new BridgePreparedGeometryArtifactStore(Path.Combine(temp.Path, "prepared"));
        var cad = FakeCad.Create(1, ExpectedBox(), true, true);

        var result = new BridgeStepPartImportService(cad.SolidWorks, store)
            .Import("prepared-missing", Path.Combine(temp.Path, "part.SLDPRT"));

        Assert.Equal(BridgePartImportStatus.Blocked, result.Status);
    }

    private static (BridgePreparedGeometryArtifactStore Store, BridgePreparedGeometryArtifact Artifact)
        PrepareArtifact(string directory)
    {
        var source = Path.Combine(directory, "source.step");
        File.WriteAllText(source, StepTestFixtures.OneBody);
        var store = new BridgePreparedGeometryArtifactStore(Path.Combine(directory, "prepared"));
        var hash = Convert.ToHexString(
                System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(source)))
            .ToLowerInvariant();
        var task = new BridgePreparationTask("task", hash, "geometry", "package", true, hash, source);
        var artifact = new StepGeometryPreparationPipeline(store).Prepare(task);
        Assert.Equal(BridgePreparationStatus.Prepared, artifact.Status);
        return (store, artifact);
    }

    private static void RewriteMetadata(string directory, BridgePreparedGeometryArtifact artifact)
    {
        var path = Path.Combine(directory, artifact.ArtifactId + ".json");
        File.WriteAllText(
            path,
            JsonSerializer.Serialize(
                artifact,
                new JsonSerializerOptions
                {
                    WriteIndented = true,
                    PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                }));
    }

    private static string BeginJournal(
        BridgeSyncExecutionJournalService journal,
        string assemblyPath,
        BridgePreparedGeometryArtifact artifact)
    {
        var preview = new BridgeSyncPreviewReport(
            DateTimeOffset.UtcNow,
            assemblyPath,
            "package",
            null,
            null,
            null,
            false,
            "unavailable",
            Array.Empty<BridgeSyncPreviewComponent>(),
            new BridgeSyncPreviewSummary(0, 0, 0, 0, 0, 0, 0),
            Array.Empty<BridgeSyncDiagnosticMessage>(),
            Array.Empty<BridgeSyncDiagnosticMessage>(),
            false,
            string.Empty,
            BridgeSyncPreviewService.PreviewSchemaName,
            BridgeSyncPreviewService.PreviewSchemaVersionValue,
            SolidWorksAssemblySyncPlanner.PlannerVersion,
            Guid.NewGuid().ToString("D"),
            new string('a', 64),
            new string('b', 64),
            new string('c', 64),
            new string('d', 64),
            Array.Empty<BridgeSyncPreviewInventoryEntry>(),
            Array.Empty<BridgeSyncPreviewOwnershipEntry>());
        Assert.True(journal.TryBegin(
            assemblyPath, preview, Guid.NewGuid().ToString("D"), DateTimeOffset.UtcNow,
            out var executionId, out var error), error);
        return executionId;
    }

    private static double[] ExpectedBox() => new double[] { -2, 0, 0, 10, 20, 5 };

    private sealed record FakeCad(
        ISldWorks SolidWorks,
        List<string> Calls,
        Func<object?[]?, object?>? SaveHandler)
    {
        public static FakeCad Create(
            int solidBodies,
            double[] box,
            bool saveSucceeds,
            bool reopenWorks,
            bool loadFails = false,
            double[]? reopenedBox = null)
        {
            var calls = new List<string>();
            var targetPath = (string?)null;
            var geometryBox = box;
            var reopened = reopenedBox ?? box;
            var saved = saveSucceeds;

            object? Save(object?[]? args)
            {
                if (args is { Length: > 0 } && args[0] is string path)
                {
                    targetPath = path;
                    if (saved)
                        File.WriteAllText(path, "SLDPRT");
                }

                return saved;
            }

            var extension = InteropFakes.Create<ModelDocExtension>((method, args) => method switch
            {
                "SaveAs3" => Save(args),
                _ => null,
            });
            var importedBodies = BuildBodies(solidBodies, geometryBox);
            var reopenedBodies = BuildBodies(solidBodies, reopened);
            var part = InteropFakes.Create<IFakePartDocument>((method, args) => method switch
            {
                "GetType" => (int)swDocumentTypes_e.swDocPART,
                "get_Extension" => extension,
                "GetBodies2" => BodyResult(args, importedBodies),
                _ => null,
            });
            var reopenedPart = InteropFakes.Create<IFakePartDocument>((method, args) => method switch
            {
                "GetType" => (int)swDocumentTypes_e.swDocPART,
                "get_Extension" => extension,
                "GetBodies2" => BodyResult(args, reopenedBodies),
                _ => null,
            });
            var importData = InteropFakes.Create<IImportStepData>((_, _) => null);
            var (proxy, _) = RecordingSldWorksProxy.Create((method, args) =>
            {
                calls.Add(method);
                return method switch
                {
                    "GetImportFileData" => importData,
                    "LoadFile4" => loadFails ? null : part,
                    "OpenDoc6" => reopenWorks ? reopenedPart : null,
                    "CloseDoc" => null,
                    _ => null,
                };
            });
            _ = targetPath;
            return new FakeCad(proxy, calls, Save);
        }

        private static object[] BuildBodies(int count, double[] box)
        {
            var bodies = new object[count];
            for (var index = 0; index < count; index++)
                bodies[index] = InteropFakes.Create<IBody2>((method, _) =>
                    method == "GetBodyBox" ? ConvertToMetres(box) : null);
            return bodies;
        }

        private static object? BodyResult(object?[]? args, object[] bodies)
        {
            if (args is not { Length: > 0 } || args[0] is not int type)
                return bodies;
            return type == (int)swBodyType_e.swSolidBody ? bodies : Array.Empty<object>();
        }

        private static double[] ConvertToMetres(double[] millimetres) =>
            millimetres.Select(value => value / 1000.0).ToArray();
    }
}
