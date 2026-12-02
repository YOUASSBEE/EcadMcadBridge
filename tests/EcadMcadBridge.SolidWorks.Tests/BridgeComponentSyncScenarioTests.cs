using EcadMcadBridge.Core.Model;
using EcadMcadBridge.Core.Packaging;
using EcadMcadBridge.Core.Placement;
using EcadMcadBridge.SolidWorks.Assemblies;
using EcadMcadBridge.SolidWorks.Importing;
using EcadMcadBridge.SolidWorks.Interop;
using EcadMcadBridge.SolidWorks.Placement;
using Xunit;

namespace EcadMcadBridge.SolidWorks.Tests;

public sealed class BridgeComponentSyncScenarioTests
{
    private static readonly Guid PackageId = Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd");

    [Fact]
    public void SingleComponent_GeometryChange_IsVerified()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request, "old-part.SLDPRT");
        WriteState(fixture.AssemblyPath, new[] { entity });

        var result = Scenario(temp.Path).Sync(Request(fixture, entity, Snapshot(entity), ApplyPart(fixture, entity)));

        Assert.Equal(BridgeComponentSyncStatus.Verified, result.Status);
        Assert.True(result.Verified);
        Assert.Equal(BridgeIncrementalClassification.GeometryChanged.ToString(), result.Classification);
        Assert.NotNull(result.PreviewId);
        Assert.NotNull(result.ExecutionId);
        Assert.Equal(
            Path.GetFileName(request.NativePartPath),
            LoadState(fixture.AssemblyPath).Entities.Single().NativePartFileName);
        Assert.Empty(result.Deviations);
    }

    [Fact]
    public void GeometryChange_PreservesRequestedTransform()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request, "old-part.SLDPRT");
        WriteState(fixture.AssemblyPath, new[] { entity });

        var result = Scenario(temp.Path).Sync(Request(fixture, entity, Snapshot(entity), ApplyPart(fixture, entity)));

        Assert.Equal(BridgeComponentSyncStatus.Verified, result.Status);
        var applied = LoadState(fixture.AssemblyPath).Entities.Single();
        Assert.True(SolidWorksAssemblySyncPlanner.TransformMatches(applied.AppliedTransform, request.Transform));
        Assert.Equal(request.Transform[0, 3], applied.AppliedTransform[0, 3], 6);
        Assert.Equal(request.Transform[1, 3], applied.AppliedTransform[1, 3], 6);
    }

    [Fact]
    public void RecordedPlacementChange_IsBlockedByFailClosed()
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
        var calls = 0;
        var executor = ApplyPart(fixture, entity);

        var result = Scenario(temp.Path).Sync(new BridgeComponentSyncRequest(
            entity.ComponentId,
            entity.BodyOrdinal,
            fixture.AssemblyPath,
            fixture.PackageDirectory,
            fixture.Read,
            fixture.ImportPlan,
            fixture.Placement,
            Snapshot(entity),
            Executor: (target, read, plan, placement, board, previewId) =>
            {
                calls++;
                return executor(target, read, plan, placement, board, previewId);
            },
            JournalDirectory: Path.Combine(temp.Path, "journal")));

        Assert.True(
            result.Status is BridgeComponentSyncStatus.Blocked or BridgeComponentSyncStatus.Rejected,
            result.Status + ": " + string.Join("; ", result.Diagnostics));
        Assert.Equal(0, calls);
        Assert.Contains(result.Diagnostics, item =>
            item.Contains("preview", StringComparison.OrdinalIgnoreCase)
            || item.Contains("placement", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void RepeatWithoutChanges_IsNoOp()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request, "old-part.SLDPRT");
        WriteState(fixture.AssemblyPath, new[] { entity });
        var calls = 0;
        var executor = ApplyPart(fixture, entity);
        Func<string, PackageReadResult, SolidWorksImportPlan, SolidWorksPlacementPlan,
            SolidWorksPlacedBoardOccurrence?, string?, SolidWorksAssemblySyncResult> countingExecutor =
            (target, read, plan, placement, board, previewId) =>
            {
                calls++;
                return executor(target, read, plan, placement, board, previewId);
            };

        var first = Scenario(temp.Path).Sync(Request(fixture, entity, Snapshot(entity), countingExecutor));
        var appliedEntity = LoadState(fixture.AssemblyPath).Entities.Single();
        var second = Scenario(temp.Path).Sync(Request(fixture, appliedEntity, Snapshot(appliedEntity), countingExecutor));

        Assert.Equal(BridgeComponentSyncStatus.Verified, first.Status);
        Assert.Equal(BridgeComponentSyncStatus.NoOp, second.Status);
        Assert.Null(second.ApplyResult);
        Assert.Equal(1, calls);
    }

    [Fact]
    public void OneChangedComponent_DoesNotTouchOthers()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 2);
        var requests = fixture.Placement.Requests.ToArray();
        var changed = Entity(requests[0], "old-part.SLDPRT");
        var untouched = Entity(requests[1]);
        WriteState(fixture.AssemblyPath, new[] { changed, untouched });
        var untouchedBefore = LoadState(fixture.AssemblyPath).Entities
            .Single(item => item.ComponentId == untouched.ComponentId);

        var result = Scenario(temp.Path).Sync(
            Request(fixture, changed, new[] { Snapshot(changed)[0], Snapshot(untouched)[0] },
                ApplyPart(fixture, changed)));

        Assert.Equal(BridgeComponentSyncStatus.Verified, result.Status);
        Assert.Equal(1, result.Plan.EstimatedMutationCount);
        var after = LoadState(fixture.AssemblyPath);
        var untouchedAfter = after.Entities.Single(item => item.ComponentId == untouched.ComponentId);
        Assert.Equal(untouchedBefore.NativePartFileName, untouchedAfter.NativePartFileName);
        Assert.True(SolidWorksAssemblySyncPlanner.TransformMatches(
            untouchedBefore.AppliedTransform,
            untouchedAfter.AppliedTransform));
    }

    [Fact]
    public void StalePreview_BlocksApply()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request, "old-part.SLDPRT");
        WriteState(fixture.AssemblyPath, new[] { entity });
        var savedPreview = Preview(fixture, Snapshot(entity));
        var changedActual = new[]
        {
            new SolidWorksAssemblyComponentSnapshot(
                entity.OccurrenceName,
                "different.SLDPRT",
                entity.AppliedTransform,
                false),
        };
        var calls = 0;
        var executor = ApplyPart(fixture, entity);

        var result = Scenario(temp.Path).Sync(new BridgeComponentSyncRequest(
            entity.ComponentId,
            entity.BodyOrdinal,
            fixture.AssemblyPath,
            fixture.PackageDirectory,
            fixture.Read,
            fixture.ImportPlan,
            fixture.Placement,
            changedActual,
            Executor: (target, read, plan, placement, board, previewId) =>
            {
                calls++;
                return executor(target, read, plan, placement, board, previewId);
            },
            JournalDirectory: Path.Combine(temp.Path, "journal"),
            SavedPreview: savedPreview));

        Assert.Equal(BridgeComponentSyncStatus.Rejected, result.Status);
        Assert.Equal("StalePreview", result.ApplyResult?.RejectionCode);
        Assert.Equal(0, calls);
    }

    [Fact]
    public void UnavailableGeometry_BlocksBeforeCadMutation()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request, "old-part.SLDPRT");
        WriteState(fixture.AssemblyPath, new[] { entity });
        var calls = 0;
        var executor = ApplyPart(fixture, entity);

        var result = Scenario(temp.Path).Sync(new BridgeComponentSyncRequest(
            entity.ComponentId,
            entity.BodyOrdinal,
            fixture.AssemblyPath,
            fixture.PackageDirectory,
            fixture.Read,
            fixture.ImportPlan,
            fixture.Placement,
            Snapshot(entity),
            Executor: (target, read, plan, placement, board, previewId) =>
            {
                calls++;
                return executor(target, read, plan, placement, board, previewId);
            },
            JournalDirectory: Path.Combine(temp.Path, "journal"),
            PreparationScheduler: new BridgeGeometryPreparationScheduler(
                1,
                (_, _) => throw new InvalidOperationException("geometry unavailable"))));

        Assert.Equal(BridgeComponentSyncStatus.Rejected, result.Status);
        Assert.Equal("PreparationIncomplete", result.ApplyResult?.RejectionCode);
        Assert.Equal(0, calls);
    }

    [Fact]
    public void CadMutationError_IsUncertainAndJournaled()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request, "old-part.SLDPRT");
        WriteState(fixture.AssemblyPath, new[] { entity });
        var journalDirectory = Path.Combine(temp.Path, "journal");

        var result = Scenario(temp.Path).Sync(new BridgeComponentSyncRequest(
            entity.ComponentId,
            entity.BodyOrdinal,
            fixture.AssemblyPath,
            fixture.PackageDirectory,
            fixture.Read,
            fixture.ImportPlan,
            fixture.Placement,
            Snapshot(entity),
            Executor: (_, _, _, _, _, _) => throw new InvalidOperationException("injected CAD failure"),
            JournalDirectory: journalDirectory));

        Assert.Equal(BridgeComponentSyncStatus.Uncertain, result.Status);
        Assert.NotNull(result.ExecutionId);
        var entry = new BridgeSyncExecutionJournalService(journalDirectory)
            .TryRead(result.ExecutionId!, out var error);
        Assert.NotNull(entry);
        Assert.Equal(BridgeSyncExecutionStatus.Uncertain, entry!.Status);
        Assert.Contains(entry.Steps, step => step.Result == BridgeSyncStepStatus.Uncertain);
        var chain = new BridgeSyncCheckpointService(journalDirectory).Load(result.ExecutionId!, out _);
        Assert.DoesNotContain(chain, item => item.Status == BridgeSyncCheckpointStatus.Completed);
    }

    [Fact]
    public void VerificationMismatch_IsAppliedUnverified()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request, "old-part.SLDPRT");
        WriteState(fixture.AssemblyPath, new[] { entity });

        var result = Scenario(temp.Path).Sync(new BridgeComponentSyncRequest(
            entity.ComponentId,
            entity.BodyOrdinal,
            fixture.AssemblyPath,
            fixture.PackageDirectory,
            fixture.Read,
            fixture.ImportPlan,
            fixture.Placement,
            Snapshot(entity),
            Executor: (target, _, _, _, _, _) => Success(target),
            JournalDirectory: Path.Combine(temp.Path, "journal")));

        Assert.NotEqual(BridgeComponentSyncStatus.Verified, result.Status);
        Assert.False(result.Verified);
        Assert.Contains(result.Deviations, item => item.Contains("geometry", StringComparison.OrdinalIgnoreCase)
            || item.Contains("placement", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void UnprovenIdentity_BlocksOperation()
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
        var calls = 0;

        var result = Scenario(temp.Path).Sync(new BridgeComponentSyncRequest(
            entity.ComponentId,
            entity.BodyOrdinal,
            fixture.AssemblyPath,
            fixture.PackageDirectory,
            fixture.Read,
            fixture.ImportPlan,
            fixture.Placement,
            actual,
            Executor: (_, _, _, _, _, _) =>
            {
                calls++;
                return Success(fixture.AssemblyPath);
            },
            JournalDirectory: Path.Combine(temp.Path, "journal")));

        Assert.Equal(BridgeComponentSyncStatus.Blocked, result.Status);
        Assert.Equal(0, calls);
    }

    [Fact]
    public void RepeatAfterUncertain_DoesNotDuplicateComponent()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request, "old-part.SLDPRT");
        WriteState(fixture.AssemblyPath, new[] { entity });
        var journalDirectory = Path.Combine(temp.Path, "journal");
        var failing = Scenario(temp.Path).Sync(new BridgeComponentSyncRequest(
            entity.ComponentId,
            entity.BodyOrdinal,
            fixture.AssemblyPath,
            fixture.PackageDirectory,
            fixture.Read,
            fixture.ImportPlan,
            fixture.Placement,
            Snapshot(entity),
            Executor: (_, _, _, _, _, _) => throw new InvalidOperationException("interrupted"),
            JournalDirectory: journalDirectory));

        Assert.Equal(BridgeComponentSyncStatus.Uncertain, failing.Status);

        var recovered = Scenario(temp.Path).Sync(new BridgeComponentSyncRequest(
            entity.ComponentId,
            entity.BodyOrdinal,
            fixture.AssemblyPath,
            fixture.PackageDirectory,
            fixture.Read,
            fixture.ImportPlan,
            fixture.Placement,
            Snapshot(entity),
            Executor: ApplyPart(fixture, entity),
            JournalDirectory: journalDirectory));

        Assert.Equal(BridgeComponentSyncStatus.Verified, recovered.Status);
        Assert.Single(LoadState(fixture.AssemblyPath).Entities);
    }

    private static BridgeComponentSyncScenario Scenario(string directory) => new();

    private static BridgeComponentSyncRequest Request(
        Fixture fixture,
        BridgeAssemblyEntity entity,
        IReadOnlyList<SolidWorksAssemblyComponentSnapshot> actual,
        Func<string, PackageReadResult, SolidWorksImportPlan, SolidWorksPlacementPlan,
            SolidWorksPlacedBoardOccurrence?, string?, SolidWorksAssemblySyncResult> executor) =>
        new(
            entity.ComponentId,
            entity.BodyOrdinal,
            fixture.AssemblyPath,
            fixture.PackageDirectory,
            fixture.Read,
            fixture.ImportPlan,
            fixture.Placement,
            actual,
            Executor: executor,
            JournalDirectory: Path.Combine(fixture.PackageDirectory, "journal"));

    private static Func<string, PackageReadResult, SolidWorksImportPlan, SolidWorksPlacementPlan,
        SolidWorksPlacedBoardOccurrence?, string?, SolidWorksAssemblySyncResult> ApplyPart(
        Fixture fixture,
        BridgeAssemblyEntity entity) =>
        (target, read, plan, placement, board, previewId) =>
        {
            var request = placement.Requests.First(item =>
                string.Equals(item.ComponentId, entity.ComponentId, StringComparison.Ordinal)
                && item.BodyOrdinal == entity.BodyOrdinal);
            var state = LoadState(target);
            var updated = state with
            {
                Entities = state.Entities
                    .Select(item => string.Equals(item.ComponentId, entity.ComponentId, StringComparison.Ordinal)
                                    && item.BodyOrdinal == entity.BodyOrdinal
                        ? item with
                        {
                            NativePartFileName = Path.GetFileName(request.NativePartPath),
                            AppliedTransform = request.Transform,
                        }
                        : item)
                    .ToArray(),
                AppliedPreviewId = previewId,
            };
            BridgeAssemblyStateStore.Write(BridgeAssemblyState.SidePathFor(target), updated);
            return Success(target);
        };

    private static BridgeAssemblyState LoadState(string assemblyPath) =>
        BridgeAssemblyStateStore.TryLoad(BridgeAssemblyState.SidePathFor(assemblyPath), out var error)
        ?? throw new InvalidOperationException(error);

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
