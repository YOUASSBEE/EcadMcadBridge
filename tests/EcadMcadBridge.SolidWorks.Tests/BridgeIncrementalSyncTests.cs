using EcadMcadBridge.Core.Model;
using EcadMcadBridge.Core.Packaging;
using EcadMcadBridge.Core.Placement;
using EcadMcadBridge.SolidWorks.Assemblies;
using EcadMcadBridge.SolidWorks.Importing;
using EcadMcadBridge.SolidWorks.Interop;
using EcadMcadBridge.SolidWorks.Placement;
using Xunit;

namespace EcadMcadBridge.SolidWorks.Tests;

public sealed class BridgeIncrementalSyncTests
{
    private static readonly Guid PackageId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");

    [Fact]
    public void UnchangedAssembly_ProducesNoMutation()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request);
        WriteState(fixture.AssemblyPath, new[] { entity });

        var plan = Plan(fixture, Snapshot(entity));

        Assert.True(plan.CanApply);
        Assert.Equal(0, plan.EstimatedMutationCount);
        Assert.Equal(1, plan.NoOpCount);
        Assert.All(plan.Decisions, item => Assert.Equal(BridgeIncrementalAction.NoOp, item.Action));
    }

    [Fact]
    public void PlacementChange_ProducesOnlyTransform()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var moved = Matrix4x4D.CreateTranslation(
            request.Transform[0, 3] + 25,
            request.Transform[1, 3],
            request.Transform[2, 3]);
        var entity = Entity(request, transform: moved);
        WriteState(fixture.AssemblyPath, new[] { entity });

        var plan = Plan(fixture, Snapshot(entity));

        var decision = Assert.Single(plan.Decisions);
        Assert.Equal(BridgeIncrementalClassification.PlacementChanged, decision.Classification);
        Assert.Equal(BridgeIncrementalAction.Transform, decision.Action);
        Assert.Equal(1, plan.EstimatedMutationCount);
        Assert.DoesNotContain(plan.Decisions, item => item.Action == BridgeIncrementalAction.Replace);
    }

    [Fact]
    public void GeometryChange_ProducesOnlyReplace()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request, "old-part.SLDPRT");
        WriteState(fixture.AssemblyPath, new[] { entity });

        var plan = Plan(fixture, Snapshot(entity));

        var decision = Assert.Single(plan.Decisions);
        Assert.Equal(BridgeIncrementalClassification.GeometryChanged, decision.Classification);
        Assert.Equal(BridgeIncrementalAction.Replace, decision.Action);
        Assert.Equal(1, plan.EstimatedMutationCount);
        Assert.DoesNotContain(plan.Decisions, item => item.Action == BridgeIncrementalAction.Transform);
    }

    [Fact]
    public void GeometryAndPlacementChange_ProducesReplace()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var moved = Matrix4x4D.CreateTranslation(
            request.Transform[0, 3] + 25,
            request.Transform[1, 3],
            request.Transform[2, 3]);
        var entity = Entity(request, "old-part.SLDPRT", moved);
        WriteState(fixture.AssemblyPath, new[] { entity });

        var plan = Plan(fixture, Snapshot(entity));

        var decision = Assert.Single(plan.Decisions);
        Assert.Equal(BridgeIncrementalClassification.GeometryAndPlacementChanged, decision.Classification);
        Assert.Equal(BridgeIncrementalAction.Replace, decision.Action);
    }

    [Fact]
    public void AddedOccurrence_IsPlanned()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        WriteState(fixture.AssemblyPath, Array.Empty<BridgeAssemblyEntity>());

        var plan = Plan(fixture, Array.Empty<SolidWorksAssemblyComponentSnapshot>());

        var decision = Assert.Single(plan.Decisions);
        Assert.Equal(BridgeIncrementalClassification.Added, decision.Classification);
        Assert.Equal(BridgeIncrementalAction.Add, decision.Action);
    }

    [Fact]
    public void RemovedOccurrence_IsPlanned()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var retained = Entity(request);
        var removed = new BridgeAssemblyEntity(
            "component-removed",
            0,
            "R99",
            SolidWorksAssemblySyncPlanner.BuildOccurrenceName("component-removed", 0),
            "removed.SLDPRT",
            request.Transform,
            BridgeAssemblyEntityStatus.Active);
        WriteState(fixture.AssemblyPath, new[] { retained, removed });

        var plan = Plan(fixture, Snapshot(retained).Concat(Snapshot(removed)).ToArray());

        Assert.Contains(plan.Decisions, item =>
            item.Classification == BridgeIncrementalClassification.Removed
            && item.Action == BridgeIncrementalAction.Remove);
    }

    [Fact]
    public void OneChangedComponent_ProducesOneMutation()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 3);
        var requests = fixture.Placement.Requests.ToArray();
        var entities = requests
            .Select((request, index) => index == 0
                ? Entity(request, "old-part.SLDPRT")
                : Entity(request))
            .ToArray();
        WriteState(fixture.AssemblyPath, entities);
        var actual = entities.SelectMany(Snapshot).ToArray();

        var plan = Plan(fixture, actual);

        Assert.Equal(2, plan.NoOpCount);
        Assert.Equal(1, plan.EstimatedMutationCount);
        Assert.Contains(plan.Decisions, item =>
            item.Classification == BridgeIncrementalClassification.GeometryChanged);
    }

    [Fact]
    public void RepeatedPreview_IsDeterministic()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 2);
        var requests = fixture.Placement.Requests.ToArray();
        var entities = requests.Select(request => Entity(request)).ToArray();
        WriteState(fixture.AssemblyPath, entities);
        var actual = entities.SelectMany(Snapshot).ToArray();

        var first = Preview(fixture, actual);
        var second = Preview(fixture, actual);

        Assert.Equal(first.IncrementalPlanFingerprint, second.IncrementalPlanFingerprint);
        Assert.Equal(first.EstimatedMutationCount, second.EstimatedMutationCount);
        Assert.Equal(first.TotalOccurrences, second.TotalOccurrences);
    }

    [Fact]
    public void ChangedStepArtifact_IsCacheMissAndUnchangedArtifactIsHit()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var cache = new BridgeGeometryArtifactCache(Path.Combine(temp.Path, "cache"));
        var sha = new string('a', 64);
        var entry = new BridgeGeometryCacheEntry(
            sha, PackageId.ToString("D"), "component-1", 0, "StepAp214", 12, "SdkExport",
            BridgeGeometryArtifactCache.SchemaVersionValue, string.Empty);

        Assert.True(cache.TryPut(entry, out var putError), putError);
        Assert.True(cache.TryGet(sha, out var loaded, out var getError), getError);
        Assert.Equal(sha, loaded!.ArtifactSha256);

        var otherSha = new string('b', 64);
        Assert.False(cache.Contains(otherSha));
        Assert.True(cache.TryGet(otherSha, out _, out _));
    }

    [Fact]
    public void CorruptCacheMetadata_IsRejected()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var directory = Path.Combine(temp.Path, "cache");
        Directory.CreateDirectory(directory);
        var sha = new string('a', 64);
        File.WriteAllText(Path.Combine(directory, sha + ".json"), "{ not json");

        var cache = new BridgeGeometryArtifactCache(directory);

        Assert.False(cache.TryGet(sha, out var entry, out var error));
        Assert.Null(entry);
        Assert.Contains("corrupt", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void UnknownCacheSchema_IsRejected()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var directory = Path.Combine(temp.Path, "cache");
        Directory.CreateDirectory(directory);
        var sha = new string('a', 64);
        File.WriteAllText(
            Path.Combine(directory, sha + ".json"),
            "{\"artifactSha256\":\"" + sha + "\",\"packageId\":\"x\",\"componentId\":\"c\",\"bodyOrdinal\":0," +
            "\"format\":\"StepAp214\",\"size\":1,\"provenance\":\"SdkExport\",\"schemaVersion\":\"9.9.9\"}");

        var cache = new BridgeGeometryArtifactCache(directory);

        Assert.False(cache.TryGet(sha, out _, out var error));
        Assert.Contains("invalid", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void UnprovenProvenance_IsRefusedByCache()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var cache = new BridgeGeometryArtifactCache(Path.Combine(temp.Path, "cache"));
        var entry = new BridgeGeometryCacheEntry(
            new string('a', 64), PackageId.ToString("D"), "component-1", 0, "StepAp214", 12, "unknown",
            BridgeGeometryArtifactCache.SchemaVersionValue, string.Empty);

        Assert.False(cache.TryPut(entry, out var error));
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void UnprovenBridgeIdentity_IsBlocked()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request);
        WriteState(fixture.AssemblyPath, new[] { entity });
        var actual = Snapshot(entity)
            .Append(new SolidWorksAssemblyComponentSnapshot(
                SolidWorksAssemblySyncPlanner.BuildOccurrenceName("component-unknown", 0),
                "unknown.SLDPRT",
                Matrix4x4D.Identity,
                false))
            .ToArray();

        var plan = Plan(fixture, actual);

        Assert.Contains(plan.Decisions, item =>
            item.Action == BridgeIncrementalAction.Block
            && item.Classification == BridgeIncrementalClassification.IdentityUnresolved);
        Assert.False(plan.CanApply);
    }

    [Fact]
    public void UserOccurrence_IsConflict()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request);
        WriteState(fixture.AssemblyPath, new[] { entity });
        var actual = Snapshot(entity)
            .Append(new SolidWorksAssemblyComponentSnapshot(
                "USER-PART-1",
                "user.SLDPRT",
                Matrix4x4D.Identity,
                false))
            .ToArray();

        var plan = Plan(fixture, actual);

        Assert.Contains(plan.Decisions, item =>
            item.Classification == BridgeIncrementalClassification.Conflict);
        Assert.False(plan.CanApply);
    }

    [Fact]
    public void NoOpStep_IsJournaledAsSkipped()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request);
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = Preview(fixture, Snapshot(entity));
        var directory = Path.Combine(temp.Path, "journal");

        var result = new BridgeSyncApplyService().Apply(
            preview,
            fixture.AssemblyPath,
            fixture.Read,
            fixture.ImportPlan,
            fixture.Placement,
            Snapshot(entity),
            baselineError: null,
            inspectionWarnings: null,
            executor: (target, _, _, _, _, previewId) =>
            {
                MarkApplied(target, previewId!);
                return Success(target);
            },
            journalDirectory: directory);

        Assert.Equal(BridgeSyncApplyStatus.Verified, result.Status);
        var entry = new BridgeSyncExecutionJournalService(directory)
            .TryRead(result.ExecutionId!, out var error);
        Assert.NotNull(entry);
        Assert.Contains(entry!.Steps, step =>
            step.Action == BridgeSyncStepAction.NoOp
            && step.Result == BridgeSyncStepStatus.Skipped
            && step.Error == "noop_unchanged");
    }

    [Fact]
    public void Checkpoint_ContainsOnlyRealCadOperations()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request, "old-part.SLDPRT");
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = Preview(fixture, Snapshot(entity));
        var directory = Path.Combine(temp.Path, "journal");

        var result = new BridgeSyncApplyService().Apply(
            preview,
            fixture.AssemblyPath,
            fixture.Read,
            fixture.ImportPlan,
            fixture.Placement,
            Snapshot(entity),
            baselineError: null,
            inspectionWarnings: null,
            executor: (target, _, _, _, _, previewId) =>
            {
                MarkApplied(target, previewId!);
                return Success(target);
            },
            journalDirectory: directory);

        var chain = new BridgeSyncCheckpointService(directory).Load(result.ExecutionId!, out var error);
        Assert.True(string.IsNullOrEmpty(error), error);
        var completed = chain.Last(item => item.Status == BridgeSyncCheckpointStatus.Completed);
        Assert.DoesNotContain(completed.CompletedStepIds, id =>
            new BridgeSyncExecutionJournalService(directory)
                .TryRead(result.ExecutionId!, out _)!
                .Steps.Any(step => step.StepId == id && step.Action == BridgeSyncStepAction.NoOp));
    }

    [Fact]
    public void Preview_ReportsIncrementalSummary()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 2);
        var requests = fixture.Placement.Requests.ToArray();
        var entities = requests.Select(request => Entity(request)).ToArray();
        WriteState(fixture.AssemblyPath, entities);
        var actual = entities.SelectMany(Snapshot).ToArray();

        var report = Preview(fixture, actual);

        Assert.Equal(2, report.TotalOccurrences);
        Assert.Equal(2, report.UnchangedCount);
        Assert.Equal(0, report.EstimatedMutationCount);
        Assert.Equal(2, report.NoOpCount);
        Assert.False(string.IsNullOrWhiteSpace(report.IncrementalPlanFingerprint));
        Assert.False(string.IsNullOrWhiteSpace(report.GeometryPlanFingerprint));
        Assert.False(string.IsNullOrWhiteSpace(report.PlacementPlanFingerprint));
        Assert.NotNull(report.IncrementalDecisions);
    }

    private static BridgeIncrementalPlan Plan(
        Fixture fixture,
        IReadOnlyList<SolidWorksAssemblyComponentSnapshot> actual)
    {
        var state = BridgeAssemblyStateStore.TryLoad(
            BridgeAssemblyState.SidePathFor(fixture.AssemblyPath), out var error);
        Assert.NotNull(state);
        return BridgeIncrementalSyncPlanner.Build(
            state!,
            fixture.Placement.Requests,
            actual,
            fixture.Read.Models,
            ArtifactHashes(fixture));
    }

    private static IReadOnlyDictionary<string, string> ArtifactHashes(Fixture fixture)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in fixture.Read.Manifest!.Files)
            map[Path.GetFullPath(Path.Combine(fixture.PackageDirectory, file.Path))] = file.Sha256;
        return map;
    }

    private static BridgeSyncPreviewReport Preview(
        Fixture fixture,
        IReadOnlyList<SolidWorksAssemblyComponentSnapshot> actual) =>
        new BridgeSyncPreviewService().Preview(
            fixture.AssemblyPath,
            fixture.PackageDirectory,
            fixture.Read,
            fixture.ImportPlan,
            fixture.Placement,
            actual);

    private static void MarkApplied(string assemblyPath, string previewId)
    {
        var path = BridgeAssemblyState.SidePathFor(assemblyPath);
        var state = BridgeAssemblyStateStore.TryLoad(path, out _);
        BridgeAssemblyStateStore.Write(path, state! with { AppliedPreviewId = previewId });
    }

    private static SolidWorksAssemblySyncResult Success(string assemblyPath) =>
        new(
            assemblyPath,
            "verified",
            true,
            0,
            1,
            0,
            0,
            0,
            Array.Empty<string>(),
            Array.Empty<SolidWorksDiagnostic>(),
            new SolidWorksDocumentLifecycle(
                1, 1, 1, 0, Array.Empty<string>(), SolidWorksCleanupStatus.Verified,
                SolidWorksDocumentSnapshotStatus.Available, SolidWorksDocumentSnapshotStatus.Available),
            new BridgeSyncSummary(0, 0, 1, 0, 0, 0));

    private static Fixture Setup(string directory, int componentCount)
    {
        var package = SolidWorksAssemblySyncServiceTests.WritePackage(directory, componentCount);
        var importPlan = SolidWorksImportPlanBuilder.Build(
            package.Read,
            package.Directory,
            Path.Combine(directory, "native"));
        var placement = SolidWorksPlacementRequestBuilder.Build(
            package.Read,
            importPlan,
            designators: null,
            maxComponents: int.MaxValue);
        Assert.True(importPlan.IsValid);
        Assert.True(placement.IsValid);
        var assemblyPath = Path.Combine(directory, "bridge.SLDASM");
        File.WriteAllText(assemblyPath, "SLDASM");
        return new Fixture(assemblyPath, package.Directory, package.Read, importPlan, placement);
    }

    private static BridgeAssemblyEntity Entity(
        SolidWorksPlacementRequest request,
        string? partFileName = null,
        Matrix4x4D? transform = null) =>
        new(
            request.ComponentId,
            request.BodyOrdinal,
            request.Designator,
            SolidWorksAssemblySyncPlanner.BuildOccurrenceName(request.ComponentId, request.BodyOrdinal),
            partFileName ?? Path.GetFileName(request.NativePartPath),
            transform ?? request.Transform,
            BridgeAssemblyEntityStatus.Active);

    private static SolidWorksAssemblyComponentSnapshot[] Snapshot(BridgeAssemblyEntity entity) =>
        new[]
        {
            new SolidWorksAssemblyComponentSnapshot(
                entity.OccurrenceName,
                entity.NativePartFileName,
                entity.AppliedTransform,
                false),
        };

    private static void WriteState(string assemblyPath, IReadOnlyList<BridgeAssemblyEntity> entities)
    {
        var inventory = new BridgeSyncInventory(entities, null);
        var entry = BridgeSyncHistory.Create(
            PackageId,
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
                ConfirmedPackageId = PackageId,
            });
    }

    private sealed record Fixture(
        string AssemblyPath,
        string PackageDirectory,
        PackageReadResult Read,
        SolidWorksImportPlan ImportPlan,
        SolidWorksPlacementPlan Placement);
}
