using System.Security.Cryptography;
using System.Text;
using EcadMcadBridge.SolidWorks.Assemblies;
using EcadMcadBridge.SolidWorks.Importing;
using EcadMcadBridge.SolidWorks.Placement;
using Xunit;

namespace EcadMcadBridge.SolidWorks.Tests;

public sealed class StepGeometryPipelineTests
{
    [Fact]
    public void ValidSingleBodyStep_IsParsed()
    {
        var parser = new StepStructuralParser();

        var result = parser.Parse(StepTestFixtures.OneBody);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Equal(1, result.Geometry!.BodyCount);
        Assert.Equal("mm", result.Geometry.Units);
        Assert.Contains("MANIFOLD_SOLID_BREP", result.Geometry.RepresentationTypes);
        Assert.Equal(-2, result.Geometry.BoundingBox!.MinX, 6);
        Assert.Equal(10, result.Geometry.BoundingBox.MaxX, 6);
        Assert.Equal(20, result.Geometry.BoundingBox.MaxY, 6);
    }

    [Fact]
    public void ValidMultiBodyStep_IsParsed()
    {
        var result = new StepStructuralParser().Parse(StepTestFixtures.TwoBodies);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Equal(2, result.Geometry!.BodyCount);
    }

    [Fact]
    public void ComplexUnitEntity_IsSupported()
    {
        var result = new StepStructuralParser().Parse(StepTestFixtures.ComplexUnits);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Equal("mm", result.Geometry!.Units);
        Assert.Equal(1, result.Geometry.BodyCount);
    }

    [Fact]
    public void EmptyStep_IsRejected()
    {
        Assert.False(new StepStructuralParser().Parse(StepTestFixtures.Empty).Success);
    }

    [Fact]
    public void CorruptStep_IsRejected()
    {
        var result = new StepStructuralParser().Parse(StepTestFixtures.Corrupt);

        Assert.False(result.Success);
        Assert.NotEmpty(result.Errors);
    }

    [Fact]
    public void UnsupportedSchema_IsRejected()
    {
        var result = new StepStructuralParser().Parse(StepTestFixtures.UnsupportedSchema);

        Assert.False(result.Success);
        Assert.Contains(result.Errors, item => item.Contains("schema", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void AutomotiveDesignCc2_IsParsed()
    {
        var step = StepTestFixtures.OneBody.Replace(
            "AUTOMOTIVE_DESIGN",
            "AUTOMOTIVE_DESIGN_CC2",
            StringComparison.Ordinal);

        var result = new StepStructuralParser().Parse(step);

        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Equal("AUTOMOTIVE_DESIGN_CC2", result.Geometry!.Schema);
        Assert.Equal(1, result.Geometry.BodyCount);
    }

    [Fact]
    public void MissingUnits_IsRejected()
    {
        var result = new StepStructuralParser().Parse(StepTestFixtures.MissingUnits);

        Assert.False(result.Success);
        Assert.Contains(result.Errors, item => item.Contains("unit", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void NoBodies_IsRejected()
    {
        var result = new StepStructuralParser().Parse(StepTestFixtures.NoBodies);

        Assert.False(result.Success);
        Assert.Contains(result.Errors, item => item.Contains("bodies", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Prepare_WritesAndVerifiesArtifact()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var source = WriteSource(temp.Path, StepTestFixtures.OneBody, "one.step");
        var store = new BridgePreparedGeometryArtifactStore(Path.Combine(temp.Path, "prepared"));
        var pipeline = new StepGeometryPreparationPipeline(store);

        var artifact = pipeline.Prepare(TaskFor(source));

        Assert.Equal(BridgePreparationStatus.Prepared, artifact.Status);
        Assert.Equal(1, artifact.BodyCount);
        Assert.Equal("mm", artifact.Units);
        Assert.Equal("Valid", artifact.ValidationStatus);
        Assert.False(string.IsNullOrWhiteSpace(artifact.PreparedSha256));
        Assert.True(store.TryGetContent(artifact.ArtifactId, out var content, out var error), error);
        Assert.Equal(artifact.PreparedSha256, Sha256(content));
    }

    [Fact]
    public void Prepare_SourceWithBomAndCrlf_UsesRawFileFingerprint()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var path = Path.Combine(temp.Path, "bom-crlf.step");
        var body = StepTestFixtures.OneBody.Replace("\n", "\r\n", StringComparison.Ordinal);
        var content = new byte[] { 0xEF, 0xBB, 0xBF }
            .Concat(Encoding.UTF8.GetBytes(body))
            .ToArray();
        File.WriteAllBytes(path, content);
        var store = new BridgePreparedGeometryArtifactStore(Path.Combine(temp.Path, "prepared"));
        var pipeline = new StepGeometryPreparationPipeline(store);

        var artifact = pipeline.Prepare(TaskFor(path));

        Assert.Equal(BridgePreparationStatus.Prepared, artifact.Status);
        Assert.Equal(Sha256(content), artifact.SourceSha256);
        Assert.Equal(1, artifact.BodyCount);
    }

    [Fact]
    public void Prepare_SameSource_IsReusable()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var source = WriteSource(temp.Path, StepTestFixtures.OneBody, "one.step");
        var store = new BridgePreparedGeometryArtifactStore(Path.Combine(temp.Path, "prepared"));
        var pipeline = new StepGeometryPreparationPipeline(store);
        var task = TaskFor(source);

        var first = pipeline.Prepare(task);
        var second = pipeline.Prepare(task);

        Assert.Equal(BridgePreparationStatus.Prepared, first.Status);
        Assert.Equal(first.PreparedSha256, second.PreparedSha256);
        Assert.Equal(first.GeometryFingerprint, second.GeometryFingerprint);
        Assert.Equal(
            BridgePreparedGeometryArtifactStore.IdFor(task.ArtifactFingerprint),
            first.ArtifactId);
    }

    [Fact]
    public void Prepare_ChangedSource_HasNewFingerprintAndDoesNotReuse()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var firstSource = WriteSource(temp.Path, StepTestFixtures.OneBody, "one.step");
        var secondSource = WriteSource(temp.Path, StepTestFixtures.TwoBodies, "two.step");
        var store = new BridgePreparedGeometryArtifactStore(Path.Combine(temp.Path, "prepared"));
        var pipeline = new StepGeometryPreparationPipeline(store);

        var first = pipeline.Prepare(TaskFor(firstSource));
        var second = pipeline.Prepare(TaskFor(secondSource));

        Assert.Equal(BridgePreparationStatus.Prepared, first.Status);
        Assert.Equal(BridgePreparationStatus.Prepared, second.Status);
        Assert.NotEqual(first.ArtifactId, second.ArtifactId);
        Assert.NotEqual(first.PreparedSha256, second.PreparedSha256);
        Assert.NotEqual(first.GeometryFingerprint, second.GeometryFingerprint);
    }

    [Fact]
    public void Prepare_Cancellation_ReturnsCancelled()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var source = WriteSource(temp.Path, StepTestFixtures.OneBody, "one.step");
        var pipeline = new StepGeometryPreparationPipeline(
            new BridgePreparedGeometryArtifactStore(Path.Combine(temp.Path, "prepared")));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        var artifact = pipeline.Prepare(TaskFor(source), cancellation.Token);

        Assert.Equal(BridgePreparationStatus.Cancelled, artifact.Status);
    }

    [Fact]
    public void Prepare_MissingSource_IsFailed()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var pipeline = new StepGeometryPreparationPipeline(
            new BridgePreparedGeometryArtifactStore(Path.Combine(temp.Path, "prepared")));
        var task = new BridgePreparationTask(
            "task", new string('a', 64), "geometry", "package", true, new string('a', 64),
            Path.Combine(temp.Path, "missing.step"));

        var artifact = pipeline.Prepare(task);

        Assert.Equal(BridgePreparationStatus.Failed, artifact.Status);
        Assert.Contains("source_step", artifact.Diagnostic, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Store_TamperedContent_IsRejected()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var source = WriteSource(temp.Path, StepTestFixtures.OneBody, "one.step");
        var directory = Path.Combine(temp.Path, "prepared");
        var store = new BridgePreparedGeometryArtifactStore(directory);
        var artifact = new StepGeometryPreparationPipeline(store).Prepare(TaskFor(source));
        Assert.Equal(BridgePreparationStatus.Prepared, artifact.Status);

        File.WriteAllText(Path.Combine(directory, artifact.ArtifactId + ".step"), "tampered");

        Assert.False(store.TryGet(artifact.ArtifactId, out _, out var error));
        Assert.Contains("hash", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Store_ContentHashMismatch_IsRejectedOnWrite()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var directory = Path.Combine(temp.Path, "prepared");
        var store = new BridgePreparedGeometryArtifactStore(directory);
        var artifact = new BridgePreparedGeometryArtifact(
            "prepared-test",
            new string('a', 64),
            "package",
            "geometry",
            BridgePreparedGeometryArtifactStore.PreparationVersionValue,
            "StepAp214",
            10,
            new string('b', 64),
            BridgePreparationStatus.Prepared,
            DateTimeOffset.UtcNow.ToString("O"),
            "package-step-sha256",
            null,
            new string('a', 64),
            new string('b', 64),
            100,
            "kernel",
            "1.0.0",
            "AUTOMOTIVE_DESIGN",
            "mm",
            1,
            "0,0,0,1,1,1",
            "Valid");

        Assert.False(store.TryWrite(artifact, Encoding.UTF8.GetBytes("different"), out var error));
        Assert.Contains("hash", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Prepare_ConcurrentSameGeometry_IsConsistent()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var source = WriteSource(temp.Path, StepTestFixtures.OneBody, "one.step");
        var directory = Path.Combine(temp.Path, "prepared");
        var task = TaskFor(source);
        var first = new StepGeometryPreparationPipeline(new BridgePreparedGeometryArtifactStore(directory));
        var second = new StepGeometryPreparationPipeline(new BridgePreparedGeometryArtifactStore(directory));

        var results = await Task.WhenAll(
            Task.Run(() => first.Prepare(task)),
            Task.Run(() => second.Prepare(task)));

        Assert.All(results, item => Assert.Equal(BridgePreparationStatus.Prepared, item.Status));
        Assert.Equal(results[0].PreparedSha256, results[1].PreparedSha256);
        var stored = new BridgePreparedGeometryArtifactStore(directory);
        Assert.True(stored.TryGet(results[0].ArtifactId, out var artifact, out var error), error);
        Assert.NotNull(artifact);
    }

    [Fact]
    public void Apply_WithUnavailablePreparedStep_IsBlocked()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = SolidWorksAssemblySyncServiceTests.WritePackage(temp.Path, componentCount: 1);
        var request = fixture.Read;
        var importPlan = SolidWorksImportPlanBuilder.Build(
            request,
            fixture.Directory,
            Path.Combine(temp.Path, "native"));
        var placement = SolidWorksPlacementRequestBuilder.Build(
            request,
            importPlan,
            designators: null,
            maxComponents: int.MaxValue);
        var assemblyPath = Path.Combine(temp.Path, "bridge.SLDASM");
        File.WriteAllText(assemblyPath, "SLDASM");
        var plane = Assert.Single(placement.Requests);
        var entity = new BridgeAssemblyEntity(
            plane.ComponentId,
            plane.BodyOrdinal,
            plane.Designator,
            SolidWorksAssemblySyncPlanner.BuildOccurrenceName(plane.ComponentId, plane.BodyOrdinal),
            "old-part.SLDPRT",
            plane.Transform,
            BridgeAssemblyEntityStatus.Active);
        WriteState(assemblyPath, new[] { entity });
        var actual = new[]
        {
            new SolidWorksAssemblyComponentSnapshot(
                entity.OccurrenceName, entity.NativePartFileName, entity.AppliedTransform, false),
        };
        var preview = new BridgeSyncPreviewService().Preview(
            assemblyPath,
            fixture.Directory,
            request,
            importPlan,
            placement,
            actual);
        var pipeline = new StepGeometryPreparationPipeline(
            new BridgePreparedGeometryArtifactStore(Path.Combine(temp.Path, "prepared")),
            resolvePath: _ => null);
        var calls = 0;

        var result = new BridgeSyncApplyService().Apply(
            preview,
            assemblyPath,
            request,
            importPlan,
            placement,
            actual,
            baselineError: null,
            inspectionWarnings: null,
            executor: (_, _, _, _, _, _) =>
            {
                calls++;
                throw new InvalidOperationException("must not run");
            },
            journalDirectory: Path.Combine(temp.Path, "journal"),
            preparationScheduler: new BridgeGeometryPreparationScheduler(
                1,
                (task, token) => pipeline.Prepare(task, token)));

        Assert.True(
            result.Status == BridgeSyncApplyStatus.Rejected,
            result.Status + ": " + result.RejectionCode + " | " + string.Join("; ", result.BlockingReasons));
        Assert.True(
            result.RejectionCode == "PreparationIncomplete",
            result.RejectionCode + ": " + string.Join("; ", result.BlockingReasons));
        Assert.Equal(0, calls);
    }

    private static void WriteState(string assemblyPath, IReadOnlyList<BridgeAssemblyEntity> entities)
    {
        var packageId = Guid.Parse("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee");
        var inventory = new BridgeSyncInventory(entities, null);
        var entry = BridgeSyncHistory.Create(
            packageId,
            null,
            new BridgeSyncInventory(Array.Empty<BridgeAssemblyEntity>(), null),
            Array.Empty<BridgeSyncChange>(),
            DateTimeOffset.UtcNow) with
        {
            SyncId = "sync-1",
            Status = BridgeSyncStatus.Verified,
            ResultStatus = "ok",
            Verified = true,
            After = inventory,
        };
        BridgeAssemblyStateStore.Write(
            BridgeAssemblyState.SidePathFor(assemblyPath),
            new BridgeAssemblyState(
                BridgeAssemblyState.SchemaName,
                BridgeAssemblyState.SchemaVersionValue,
                Path.GetFileName(assemblyPath),
                entities,
                null)
            {
                History = new[] { entry },
                ConfirmedSyncId = "sync-1",
                ConfirmedPackageId = packageId,
            });
    }

    private static string WriteSource(string directory, string content, string name)
    {
        var path = Path.Combine(directory, name);
        File.WriteAllText(path, content, new UTF8Encoding(false));
        return path;
    }

    private static BridgePreparationTask TaskFor(string path)
    {
        var sha = Sha256(File.ReadAllBytes(path));
        return new BridgePreparationTask("task", sha, "geometry", "package", true, sha, path);
    }

    private static string Sha256(byte[] content) =>
        Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();
}
