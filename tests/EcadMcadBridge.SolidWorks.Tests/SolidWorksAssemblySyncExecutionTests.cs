using EcadMcadBridge.Core.Placement;
using EcadMcadBridge.SolidWorks.Assemblies;
using EcadMcadBridge.SolidWorks.Importing;
using EcadMcadBridge.SolidWorks.Placement;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using Xunit;

namespace EcadMcadBridge.SolidWorks.Tests;

/// <summary>
/// Service execution-path tests with typed interop test doubles. The doubles mutate their own
/// component model, so save/reopen verification reads back real state changes instead of a
/// pre-programmed success flag.
/// </summary>
public sealed class SolidWorksAssemblySyncExecutionTests
{
    private static readonly Matrix4x4D StoredTransform = Matrix4x4D.CreateTranslation(12.5, 34.25, 1.0);
    private static readonly Matrix4x4D ChangedTransform = Matrix4x4D.CreateTranslation(99, 99, 1.0);

    [Fact]
    public void AddPath_MutatesSavesReopensAndCommitsState()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var setup = Setup(temp.Path, componentCount: 1);
        var request = setup.Placement.Requests[0];
        var expectedName = SolidWorksAssemblySyncPlanner.BuildOccurrenceName(
            request.ComponentId,
            request.BodyOrdinal);
        var boardPath = Path.Combine(temp.Path, "board.SLDPRT");
        var board = new FakeComponent(
            SolidWorksPlacedAssemblyService.BoardOccurrenceName,
            boardPath,
            StoredTransform,
            isFixed: true);
        var assembly = new FakeAssemblyDocument(setup.AssemblyPath, new[] { board });
        var state = State(
            setup.AssemblyPath,
            Array.Empty<BridgeAssemblyEntity>(),
            new BridgeAssemblyBoardEntity(
                SolidWorksPlacedAssemblyService.BoardOccurrenceName,
                "board.SLDPRT",
                StoredTransform));
        WriteState(setup.AssemblyPath, state);
        var before = File.ReadAllText(BridgeAssemblyState.SidePathFor(setup.AssemblyPath));
        var (solidWorks, _) = SolidWorksFor(assembly);

        var result = new SolidWorksAssemblySyncService(solidWorks).Sync(
            setup.AssemblyPath,
            setup.Read,
            setup.ImportPlan,
            setup.Placement,
            new SolidWorksPlacedBoardOccurrence(boardPath, StoredTransform));

        Assert.True(
            result.Success,
            result.Status + ": " + string.Join("; ", result.Diagnostics.Select(item => item.Code)));
        Assert.Equal("ok", result.Status);
        Assert.Equal(1, result.Added);
        Assert.Equal(1, assembly.SaveCalls);
        Assert.Equal(2, assembly.Components.Count);
        var committed = BridgeAssemblyStateStore.TryLoad(
            BridgeAssemblyState.SidePathFor(setup.AssemblyPath),
            out var error);
        Assert.NotNull(committed);
        Assert.Equal(string.Empty, error);
        var entity = Assert.Single(committed!.Entities);
        Assert.Equal(expectedName, entity.OccurrenceName);
        var identity = Assert.Single(committed.Identities);
        Assert.Equal(expectedName, identity.BridgeOccurrenceId);
        Assert.Contains(assembly.Components, item => item.ComponentId == identity.SolidWorksComponentId);
        Assert.Equal(BridgeAssemblyEntityStatus.Active, entity.Status);
        Assert.NotEqual(before, File.ReadAllText(BridgeAssemblyState.SidePathFor(setup.AssemblyPath)));
    }

    [Fact]
    public void PartialMutationFailure_DoesNotSaveOrCommitState()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var setup = Setup(temp.Path, componentCount: 2);
        var assembly = new FakeAssemblyDocument(setup.AssemblyPath);
        assembly.AddFailureAtCall = 2;
        var state = State(setup.AssemblyPath, Array.Empty<BridgeAssemblyEntity>(), null);
        WriteState(setup.AssemblyPath, state);
        var before = File.ReadAllText(BridgeAssemblyState.SidePathFor(setup.AssemblyPath));
        var (solidWorks, _) = SolidWorksFor(assembly);

        var result = new SolidWorksAssemblySyncService(
                solidWorks,
                insertionStrategy: SolidWorksInsertionStrategy.Sequential,
                partLoadMode: SolidWorksPartLoadMode.Preload)
            .Sync(
            setup.AssemblyPath,
            setup.Read,
            setup.ImportPlan,
            setup.Placement);

        Assert.False(result.Success);
        Assert.Equal("uncertain", result.Status);
        Assert.Equal(1, result.Added);
        Assert.Contains(result.Diagnostics, item => item.Code == "SW-SYNC-112");
        Assert.Equal(0, assembly.SaveCalls);
        Assert.NotEqual(before, File.ReadAllText(BridgeAssemblyState.SidePathFor(setup.AssemblyPath)));
        var after = BridgeAssemblyStateStore.TryLoad(BridgeAssemblyState.SidePathFor(setup.AssemblyPath), out _);
        Assert.NotNull(after);
        Assert.Empty(after.Entities);
        Assert.Null(after.ActiveSyncId);
        Assert.Contains(after.History, item => item.Status == BridgeSyncStatus.Uncertain);
        Assert.NotNull(result.ChangeSummary);
    }

    [Fact]
    public void ReopenFailure_ReportsVerificationFailed_AndKeepsPreviousState()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var setup = Setup(temp.Path, componentCount: 1);
        var assembly = new FakeAssemblyDocument(setup.AssemblyPath);
        var state = State(setup.AssemblyPath, Array.Empty<BridgeAssemblyEntity>(), null);
        WriteState(setup.AssemblyPath, state);
        var before = File.ReadAllText(BridgeAssemblyState.SidePathFor(setup.AssemblyPath));
        var (solidWorks, _) = SolidWorksFor(assembly, allowAssemblyOpen: open => open == 1);

        var result = new SolidWorksAssemblySyncService(solidWorks).Sync(
            setup.AssemblyPath,
            setup.Read,
            setup.ImportPlan,
            setup.Placement);

        Assert.False(result.Success);
        Assert.True(
            result.Status == "verification_failed",
            result.Status + ": " + string.Join("; ", result.Diagnostics.Select(item => item.Code)));
        Assert.Contains(result.Diagnostics, item => item.Code == "SW-SYNC-144");
        Assert.Equal(1, assembly.SaveCalls);
        Assert.NotEqual(before, File.ReadAllText(BridgeAssemblyState.SidePathFor(setup.AssemblyPath)));
        var after = BridgeAssemblyStateStore.TryLoad(BridgeAssemblyState.SidePathFor(setup.AssemblyPath), out _);
        Assert.NotNull(after);
        Assert.Empty(after.Entities);
        Assert.Null(after.ActiveSyncId);
        Assert.Contains(after.History, item => item.Status == BridgeSyncStatus.Uncertain);
        Assert.NotNull(result.ChangeSummary);
    }

    [Fact]
    public void ChangedBoardPlacement_FailsBeforeGeometryReplacementOrSave()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var setup = Setup(temp.Path, componentCount: 1);
        var request = setup.Placement.Requests[0];
        var componentName = SolidWorksAssemblySyncPlanner.BuildOccurrenceName(
            request.ComponentId,
            request.BodyOrdinal);
        var entity = new BridgeAssemblyEntity(
            request.ComponentId,
            request.BodyOrdinal,
            request.Designator,
            componentName,
            "old.SLDPRT",
            request.Transform,
            BridgeAssemblyEntityStatus.Active);
        var component = new FakeComponent(
            componentName,
            Path.Combine(temp.Path, "old.SLDPRT"),
            request.Transform);
        var board = new FakeComponent(
            SolidWorksPlacedAssemblyService.BoardOccurrenceName,
            Path.Combine(temp.Path, "board.SLDPRT"),
            StoredTransform,
            isFixed: true);
        var assembly = new FakeAssemblyDocument(setup.AssemblyPath, new[] { component, board });
        var state = State(
            setup.AssemblyPath,
            new[] { entity },
            new BridgeAssemblyBoardEntity(
                SolidWorksPlacedAssemblyService.BoardOccurrenceName,
                "board.SLDPRT",
                StoredTransform));
        WriteState(setup.AssemblyPath, state);
        var before = File.ReadAllText(BridgeAssemblyState.SidePathFor(setup.AssemblyPath));
        var (solidWorks, _) = SolidWorksFor(assembly);
        var changedBoard = new SolidWorksPlacedBoardOccurrence(
            Path.Combine(temp.Path, "board.SLDPRT"),
            ChangedTransform);
        Assert.Same(
            changedBoard,
            SolidWorksAssemblySyncService.RequestedBoardForRepeatSync(state, changedBoard));

        var result = new SolidWorksAssemblySyncService(solidWorks).Sync(
            setup.AssemblyPath,
            setup.Read,
            setup.ImportPlan,
            setup.Placement,
            SolidWorksAssemblySyncService.RequestedBoardForRepeatSync(state, changedBoard));

        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, item => item.Code == "SW-SYNC-148");
        Assert.Equal(0, component.ReplaceCalls);
        Assert.Equal(0, assembly.SaveCalls);
        Assert.NotEqual(before, File.ReadAllText(BridgeAssemblyState.SidePathFor(setup.AssemblyPath)));
        var after = BridgeAssemblyStateStore.TryLoad(
            BridgeAssemblyState.SidePathFor(setup.AssemblyPath),
            out _);
        Assert.NotNull(after);
        Assert.Single(after.Entities);
        Assert.NotNull(after.Board);
        Assert.Null(after.ActiveSyncId);
        var entry = Assert.Single(after.History);
        Assert.Equal(BridgeSyncStatus.Rejected, entry.Status);
        Assert.Contains(entry.Changes, item => item.Category == BridgeSyncChangeCategory.BoardChanged);
        Assert.NotNull(result.ChangeSummary);
        Assert.True(result.ChangeSummary.NewChanges > 0);
        Assert.True(result.ChangeSummary.Conflicts > 0);
    }

    [Fact]
    public void UserOccurrence_FailsBeforeAnySave()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var setup = Setup(temp.Path, componentCount: 1);
        var request = setup.Placement.Requests[0];
        var part = Path.GetFileName(request.NativePartPath);
        var entity = new BridgeAssemblyEntity(
            request.ComponentId,
            request.BodyOrdinal,
            request.Designator,
            SolidWorksAssemblySyncPlanner.BuildOccurrenceName(request.ComponentId, request.BodyOrdinal),
            part,
            StoredTransform,
            BridgeAssemblyEntityStatus.Active);
        var component = new FakeComponent(entity.OccurrenceName, request.NativePartPath, StoredTransform);
        var board = new FakeComponent(
            SolidWorksPlacedAssemblyService.BoardOccurrenceName,
            Path.Combine(temp.Path, "board.SLDPRT"),
            StoredTransform,
            isFixed: true);
        var user = new FakeComponent("USER-1", Path.Combine(temp.Path, "user.SLDPRT"), StoredTransform);
        var assembly = new FakeAssemblyDocument(setup.AssemblyPath, new[] { component, board, user });
        var state = State(
            setup.AssemblyPath,
            new[] { entity },
            new BridgeAssemblyBoardEntity(
                SolidWorksPlacedAssemblyService.BoardOccurrenceName,
                "board.SLDPRT",
                StoredTransform));
        WriteState(setup.AssemblyPath, state);
        var before = File.ReadAllText(BridgeAssemblyState.SidePathFor(setup.AssemblyPath));
        var (solidWorks, _) = SolidWorksFor(assembly);

        var result = new SolidWorksAssemblySyncService(solidWorks).Sync(
            setup.AssemblyPath,
            setup.Read,
            setup.ImportPlan,
            setup.Placement,
            new SolidWorksPlacedBoardOccurrence(Path.Combine(temp.Path, "board.SLDPRT"), StoredTransform));

        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, item => item.Code == "SW-SYNC-149");
        Assert.Equal(0, component.ReplaceCalls);
        Assert.Equal(0, assembly.SaveCalls);
        Assert.Equal(3, assembly.Components.Count);
        Assert.NotEqual(before, File.ReadAllText(BridgeAssemblyState.SidePathFor(setup.AssemblyPath)));
        var after = BridgeAssemblyStateStore.TryLoad(
            BridgeAssemblyState.SidePathFor(setup.AssemblyPath),
            out _);
        Assert.NotNull(after);
        Assert.Single(after.Entities);
        Assert.Null(after.ActiveSyncId);
        var entry = Assert.Single(after.History);
        Assert.Equal(BridgeSyncStatus.Rejected, entry.Status);
        Assert.Contains(entry.Changes, item => item.Category == BridgeSyncChangeCategory.IdentityUnresolved);
        Assert.NotNull(result.ChangeSummary);
        Assert.True(result.ChangeSummary.Unresolved > 0);
    }

    [Fact]
    public void UnverifiedCleanup_FailsAfterSaveInsteadOfClaimingSuccess()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var setup = Setup(temp.Path, componentCount: 1);
        var assembly = new FakeAssemblyDocument(setup.AssemblyPath);
        var state = State(setup.AssemblyPath, Array.Empty<BridgeAssemblyEntity>(), null);
        WriteState(setup.AssemblyPath, state);
        var before = File.ReadAllText(BridgeAssemblyState.SidePathFor(setup.AssemblyPath));
        var unknown = new FakePartDocument(Path.Combine(temp.Path, "user-open.SLDPRT"));
        var (solidWorks, _) = SolidWorksFor(
            assembly,
            postBaselineDocuments: new object[] { unknown.Proxy },
            postBaselineFromCall: 4);

        var result = new SolidWorksAssemblySyncService(
                solidWorks,
                occurrenceNaming: SolidWorksOccurrenceNaming.Rename,
                partLoadMode: SolidWorksPartLoadMode.Preload)
            .Sync(
            setup.AssemblyPath,
            setup.Read,
            setup.ImportPlan,
            setup.Placement);

        Assert.False(result.Success);
        Assert.True(
            result.Status == "failed",
            result.Status + ": " + string.Join("; ", result.Diagnostics.Select(item => item.Code + "=" + item.Message)));
        Assert.Contains(result.Diagnostics, item => item.Code == "SW-SYNC-CLEANUP-STATUS");
        Assert.Equal(1, assembly.SaveCalls);
        Assert.NotEqual(before, File.ReadAllText(BridgeAssemblyState.SidePathFor(setup.AssemblyPath)));
        var after = BridgeAssemblyStateStore.TryLoad(
            BridgeAssemblyState.SidePathFor(setup.AssemblyPath),
            out _);
        Assert.NotNull(after);
        var entry = Assert.Single(after.History);
        Assert.Equal(BridgeSyncStatus.Verified, entry.Status);
        Assert.Equal("failed", entry.ResultStatus);
        Assert.Equal(entry.SyncId, after.ConfirmedSyncId);
        Assert.NotNull(result.ChangeSummary);
        Assert.Equal(0, result.ChangeSummary.IncompleteOperations);
    }

    [Fact]
    public void UnavailableBaseline_FailsBeforeOpeningTheTarget()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var setup = Setup(temp.Path, componentCount: 1);
        var state = State(setup.AssemblyPath, Array.Empty<BridgeAssemblyEntity>(), null);
        WriteState(setup.AssemblyPath, state);
        var (solidWorks, recorder) = SolidWorksFor(
            new FakeAssemblyDocument(setup.AssemblyPath),
            baseline: new object[] { new object() });

        var result = new SolidWorksAssemblySyncService(solidWorks).Sync(
            setup.AssemblyPath,
            setup.Read,
            setup.ImportPlan,
            setup.Placement);

        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, item => item.Code == "SW-SYNC-150");
        Assert.DoesNotContain("OpenDoc6", recorder.Calls);
        Assert.DoesNotContain("Save3", recorder.Calls);
    }

    [Fact]
    public void SuccessfulSync_CommitsVerifiedJournalEntryAndSummary()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var setup = Setup(temp.Path, componentCount: 1);
        var assembly = new FakeAssemblyDocument(setup.AssemblyPath);
        var state = State(setup.AssemblyPath, Array.Empty<BridgeAssemblyEntity>(), null);
        WriteState(setup.AssemblyPath, state);
        var (solidWorks, _) = SolidWorksFor(assembly);

        var result = new SolidWorksAssemblySyncService(solidWorks).Sync(
            setup.AssemblyPath,
            setup.Read,
            setup.ImportPlan,
            setup.Placement);

        Assert.True(result.Success);
        var loaded = BridgeAssemblyStateStore.TryLoad(
            BridgeAssemblyState.SidePathFor(setup.AssemblyPath),
            out _);
        Assert.NotNull(loaded);
        var entry = Assert.Single(loaded.History);
        Assert.Equal(BridgeSyncStatus.Verified, entry.Status);
        Assert.True(entry.Verified);
        Assert.Equal(result.Status, entry.ResultStatus);
        Assert.Null(loaded.ActiveSyncId);
        Assert.Equal(entry.SyncId, loaded.ConfirmedSyncId);
        Assert.Equal(setup.Read.Manifest!.PackageId, loaded.ConfirmedPackageId);
        Assert.Empty(entry.Before.Entities);
        Assert.Single(entry.After!.Entities);
        Assert.NotNull(result.ChangeSummary);
        Assert.True(result.ChangeSummary.NewChanges > 0);
        Assert.True(result.ChangeSummary.ConfirmedChanges > 0);
        Assert.Equal(0, result.ChangeSummary.IncompleteOperations);
    }

    [Fact]
    public void IncompleteSync_IsRecoveredWithoutDuplicatingOccurrences()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var setup = Setup(temp.Path, componentCount: 1);
        var request = setup.Placement.Requests[0];
        var requestEntity = RequestEntity(request);
        var component = new FakeComponent(
            requestEntity.OccurrenceName,
            request.NativePartPath,
            request.Transform);
        var assembly = new FakeAssemblyDocument(setup.AssemblyPath, new[] { component });
        var emptyInventory = new BridgeSyncInventory(Array.Empty<BridgeAssemblyEntity>(), null);
        var entry = BridgeSyncHistory.Create(
            setup.Read.Manifest!.PackageId,
            null,
            emptyInventory,
            Array.Empty<BridgeSyncChange>(),
            DateTimeOffset.UtcNow) with
        {
            Status = BridgeSyncStatus.Planned,
            After = new BridgeSyncInventory(new[] { requestEntity }, null),
        };
        var state = State(setup.AssemblyPath, Array.Empty<BridgeAssemblyEntity>(), null) with
        {
            History = new[] { entry },
            ActiveSyncId = entry.SyncId,
        };
        WriteState(setup.AssemblyPath, state);
        var (solidWorks, _) = SolidWorksFor(assembly);

        var result = new SolidWorksAssemblySyncService(solidWorks).Sync(
            setup.AssemblyPath,
            setup.Read,
            setup.ImportPlan,
            setup.Placement);

        Assert.Contains(result.Diagnostics, item => item.Code == "SW-SYNC-151");
        Assert.True(
            assembly.AddCalls == 0,
            "status=" + result.Status + "; diagnostics=" +
            string.Join(",", result.Diagnostics.Select(item => item.Code)));
        var loaded = BridgeAssemblyStateStore.TryLoad(
            BridgeAssemblyState.SidePathFor(setup.AssemblyPath),
            out _);
        Assert.NotNull(loaded);
        var recovered = Assert.Single(loaded.History);
        Assert.True(recovered.Recovered);
        Assert.Equal(BridgeSyncStatus.Verified, recovered.Status);
        Assert.Equal("recovered", recovered.ResultStatus);
        Assert.Null(loaded.ActiveSyncId);
        Assert.Single(loaded.Entities);
        Assert.NotNull(result.ChangeSummary);
        Assert.Equal(0, result.ChangeSummary.NewChanges);
    }

    [Fact]
    public void AlreadyConfirmedPackage_IsNotAppliedAgain()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var setup = Setup(temp.Path, componentCount: 1);
        var request = setup.Placement.Requests[0];
        var requestEntity = RequestEntity(request);
        var component = new FakeComponent(
            requestEntity.OccurrenceName,
            request.NativePartPath,
            request.Transform);
        var assembly = new FakeAssemblyDocument(setup.AssemblyPath, new[] { component });
        var entry = BridgeSyncHistory.Create(
            setup.Read.Manifest!.PackageId,
            null,
            new BridgeSyncInventory(new[] { requestEntity }, null),
            new[]
            {
                new BridgeSyncChange(
                    BridgeSyncChangeCategory.Added,
                    SolidWorksAssemblySyncPlanner.BuildKey(request.ComponentId, request.BodyOrdinal),
                    request.ComponentId,
                    request.BodyOrdinal,
                    "Previously confirmed.",
                    null,
                    requestEntity,
                    null,
                    null),
            },
            DateTimeOffset.UtcNow) with
        {
            Status = BridgeSyncStatus.Verified,
            ResultStatus = "ok",
            Verified = true,
            After = new BridgeSyncInventory(new[] { requestEntity }, null),
        };
        var state = State(setup.AssemblyPath, new[] { requestEntity }, null) with
        {
            History = new[] { entry },
            ConfirmedSyncId = entry.SyncId,
            ConfirmedPackageId = setup.Read.Manifest.PackageId,
        };
        WriteState(setup.AssemblyPath, state);
        var before = File.ReadAllText(BridgeAssemblyState.SidePathFor(setup.AssemblyPath));
        var (solidWorks, _) = SolidWorksFor(assembly);
        var packageBoard = new SolidWorksPlacedBoardOccurrence(
            Path.Combine(temp.Path, "board.SLDPRT"),
            StoredTransform);
        Assert.Null(SolidWorksAssemblySyncService.RequestedBoardForRepeatSync(state, packageBoard));

        var result = new SolidWorksAssemblySyncService(solidWorks).Sync(
            setup.AssemblyPath,
            setup.Read,
            setup.ImportPlan,
            setup.Placement,
            SolidWorksAssemblySyncService.RequestedBoardForRepeatSync(state, packageBoard));

        Assert.True(result.Success);
        Assert.True(
            assembly.AddCalls == 0 && assembly.SaveCalls == 0,
            "status=" + result.Status + " new=" + result.ChangeSummary?.NewChanges +
            "; diagnostics=" + string.Join(",", result.Diagnostics.Select(item => item.Code)));
        Assert.Equal(before, File.ReadAllText(BridgeAssemblyState.SidePathFor(setup.AssemblyPath)));
        Assert.NotNull(result.ChangeSummary);
        Assert.Equal(0, result.ChangeSummary.NewChanges);
        Assert.True(result.ChangeSummary.ConfirmedChanges > 0);
    }

    [Fact]
    public void MultiGroupSync_SavesTheAssemblyOnceForAllPartGroups()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var setup = Setup(temp.Path, componentCount: 10);
        var assembly = new FakeAssemblyDocument(setup.AssemblyPath);
        WriteState(setup.AssemblyPath, State(setup.AssemblyPath, Array.Empty<BridgeAssemblyEntity>(), null));
        var (solidWorks, _) = SolidWorksFor(assembly);

        var result = new SolidWorksAssemblySyncService(
                solidWorks,
                insertionStrategy: SolidWorksInsertionStrategy.Sequential,
                partLoadMode: SolidWorksPartLoadMode.Preload)
            .Sync(
            setup.AssemblyPath,
            setup.Read,
            setup.ImportPlan,
            setup.Placement);

        Assert.True(
            result.Success,
            result.Status + ": " + string.Join("; ", result.Diagnostics.Select(item => item.Code)));
        Assert.Equal(10, assembly.AddCalls);
        Assert.Equal(1, assembly.SaveCalls);
        Assert.NotNull(result.Metrics);
        var metrics = result.Metrics!;
        Assert.Equal(10, metrics.Occurrences);
        Assert.Equal(10, metrics.UniqueParts);
        Assert.Equal(2, metrics.PartGroups);
        Assert.Equal(10, metrics.PartOpens);
        Assert.Equal(10, metrics.PartCloses);
        Assert.Equal(0, metrics.ReusedPartOccurrences);
        Assert.Equal(1, metrics.AssemblySaves);
        Assert.Equal(1, metrics.AssemblyReopens);
        Assert.Equal(0, metrics.Rebuilds);
        Assert.True(metrics.TotalMs >= 0);
    }

    [Fact]
    public void SharedPartSync_InsertsEveryOccurrenceWithOnePartLoadPerGeometry()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var setup = Setup(temp.Path, componentCount: 10, uniqueAssetCount: 2);
        var assembly = new FakeAssemblyDocument(setup.AssemblyPath);
        WriteState(setup.AssemblyPath, State(setup.AssemblyPath, Array.Empty<BridgeAssemblyEntity>(), null));
        var (solidWorks, _) = SolidWorksFor(assembly);

        var result = new SolidWorksAssemblySyncService(
                solidWorks,
                insertionStrategy: SolidWorksInsertionStrategy.Sequential,
                partLoadMode: SolidWorksPartLoadMode.Preload)
            .Sync(
            setup.AssemblyPath,
            setup.Read,
            setup.ImportPlan,
            setup.Placement);

        Assert.True(
            result.Success,
            result.Status + ": " + string.Join("; ", result.Diagnostics.Select(item => item.Code)));
        Assert.Equal(10, assembly.AddCalls);
        Assert.Equal(1, assembly.SaveCalls);
        Assert.NotNull(result.Metrics);
        var metrics = result.Metrics!;
        Assert.Equal(10, metrics.Occurrences);
        Assert.Equal(2, metrics.UniqueParts);
        Assert.Equal(1, metrics.PartGroups);
        Assert.Equal(2, metrics.PartOpens);
        Assert.Equal(2, metrics.PartCloses);
        Assert.Equal(8, metrics.ReusedPartOccurrences);
        Assert.Equal(1, metrics.AssemblySaves);
        Assert.Equal(1, metrics.AssemblyReopens);
        var identities = BridgeAssemblyStateStore.TryLoad(
            BridgeAssemblyState.SidePathFor(setup.AssemblyPath),
            out _);
        Assert.NotNull(identities);
        Assert.Equal(10, identities!.Identities.Count);
    }

    [Fact]
    public void BatchedInsertion_InsertsTheWholeGroupInOneCall()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var setup = Setup(temp.Path, componentCount: 10, uniqueAssetCount: 2);
        var assembly = new FakeAssemblyDocument(setup.AssemblyPath);
        WriteState(setup.AssemblyPath, State(setup.AssemblyPath, Array.Empty<BridgeAssemblyEntity>(), null));
        var (solidWorks, _) = SolidWorksFor(assembly);

        var result = new SolidWorksAssemblySyncService(
                solidWorks,
                insertionStrategy: SolidWorksInsertionStrategy.Batched)
            .Sync(
                setup.AssemblyPath,
                setup.Read,
                setup.ImportPlan,
                setup.Placement);

        Assert.True(
            result.Success,
            result.Status + ": " + string.Join("; ", result.Diagnostics.Select(item => item.Code)));
        Assert.Equal(0, assembly.AddCalls);
        Assert.Equal(1, assembly.BatchAddCalls);
        Assert.Equal(10, assembly.Components.Count);
        Assert.Equal(1, assembly.SaveCalls);
        Assert.Equal(10, result.Added);
        Assert.NotNull(result.Metrics?.Insertion);
        var insertion = result.Metrics!.Insertion!;
        Assert.Equal("Batched", insertion.Strategy);
        Assert.Equal(0, insertion.AddComponentCalls);
        Assert.Equal(1, insertion.BatchAddCalls);
        Assert.Equal(0, insertion.TransformCalls);
        Assert.Equal(10, insertion.IdentityReadCalls);
        Assert.Equal(10, insertion.Samples.Count);
        var identities = BridgeAssemblyStateStore.TryLoad(
            BridgeAssemblyState.SidePathFor(setup.AssemblyPath),
            out _);
        Assert.NotNull(identities);
        Assert.Equal(10, identities!.Identities.Count);
        Assert.Equal(10, identities.Identities.Select(item => item.SolidWorksComponentId).Distinct().Count());
        Assert.All(identities.Identities, item =>
            Assert.NotNull(assembly.Proxy.GetComponentByID(item.SolidWorksComponentId)));
        // Solid-body geometry belongs to the Part, so each unique Part is probed once even
        // though its occurrences are ten.
        Assert.Equal(2, assembly.Components.Sum(item => item.PartDocLookups));
        Assert.NotNull(result.Metrics.Verification);
        var verification = result.Metrics.Verification!;
        Assert.Equal(10, verification.Occurrences);
        Assert.Equal(10, verification.GetComponentByIdCalls);
        Assert.Equal(10, verification.GetIdCalls);
        Assert.Equal(10, verification.PathReads);
        Assert.Equal(10, verification.TransformReads);
        Assert.Equal(1, verification.GetComponentsCalls);
    }

    [Fact]
    public void VerificationOnlyRead_SkipsOptionalComponentProperties()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var assemblyPath = Path.Combine(temp.Path, "bridge.SLDASM");
        var first = new FakeComponent("part-a", Path.Combine(temp.Path, "a.SLDPRT"), StoredTransform, isFixed: true);
        var second = new FakeComponent("part-b", Path.Combine(temp.Path, "b.SLDPRT"), StoredTransform, isFixed: true);
        var assembly = new FakeAssemblyDocument(assemblyPath, new[] { first, second });
        var identities = new[]
        {
            new BridgeOccurrenceIdentity(first.ComponentId, "BRIDGE-a", "component-a", 0, "sync", "a.SLDPRT"),
            new BridgeOccurrenceIdentity(second.ComponentId, "BRIDGE-b", "component-b", 0, "sync", "b.SLDPRT"),
        };
        var diagnostics = new List<SolidWorksDiagnostic>();
        var calls = new SolidWorksComCallCounter();
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var byId = new Dictionary<int, Component2>();

        var components = SolidWorksAssemblySyncService.ReadComponents(
            assembly.Proxy,
            diagnostics,
            identities: identities,
            calls: calls,
            verificationOnly: true,
            componentPaths: paths,
            componentsById: byId);

        Assert.NotNull(components);
        Assert.Empty(diagnostics);
        Assert.Equal(2, components!.Count);
        Assert.All(components, item =>
        {
            Assert.False(item.IsFixed);
            Assert.False(item.Suppressed);
        });
        Assert.Equal(0, first.Name2Reads + second.Name2Reads);
        Assert.Equal(0, first.SuppressedReads + second.SuppressedReads);
        Assert.Equal(0, first.FixedReads + second.FixedReads);
        Assert.Equal(2, calls.GetIdCalls);
        Assert.Equal(2, calls.PathReads);
        Assert.Equal(2, calls.TransformReads);
        Assert.Equal(1, calls.GetComponentsCalls);
        Assert.Equal(2, paths.Count);
        Assert.Equal(2, byId.Count);
    }

    [Fact]
    public void WrongComponentByIdResolution_FailsClosedWithoutSave()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var setup = Setup(temp.Path, componentCount: 10, uniqueAssetCount: 2);
        var assembly = new FakeAssemblyDocument(setup.AssemblyPath)
        {
            ReturnWrongComponentById = true,
        };
        WriteState(setup.AssemblyPath, State(setup.AssemblyPath, Array.Empty<BridgeAssemblyEntity>(), null));
        var (solidWorks, _) = SolidWorksFor(assembly);

        var result = new SolidWorksAssemblySyncService(
                solidWorks,
                insertionStrategy: SolidWorksInsertionStrategy.Batched)
            .Sync(
                setup.AssemblyPath,
                setup.Read,
                setup.ImportPlan,
                setup.Placement);

        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, item => item.Code == "SW-SYNC-154");
        // The assembly is saved before reopen verification; a failed GetComponentByID proof
        // must leave the side-car without new entities.
        Assert.Equal(1, assembly.SaveCalls);
        var state = BridgeAssemblyStateStore.TryLoad(
            BridgeAssemblyState.SidePathFor(setup.AssemblyPath),
            out _);
        Assert.NotNull(state);
        Assert.Empty(state!.Entities);
    }

    [Fact]
    public void BatchedInsertion_ShortComponentArray_FailsClosedWithoutSave()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var setup = Setup(temp.Path, componentCount: 10, uniqueAssetCount: 2);
        var assembly = new FakeAssemblyDocument(setup.AssemblyPath);
        assembly.BatchFailureAtCall = 1;
        WriteState(setup.AssemblyPath, State(setup.AssemblyPath, Array.Empty<BridgeAssemblyEntity>(), null));
        var (solidWorks, _) = SolidWorksFor(assembly);

        var result = new SolidWorksAssemblySyncService(
                solidWorks,
                insertionStrategy: SolidWorksInsertionStrategy.Batched)
            .Sync(
                setup.AssemblyPath,
                setup.Read,
                setup.ImportPlan,
                setup.Placement);

        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, item => item.Code == "SW-SYNC-153");
        Assert.Contains(result.Diagnostics, item => item.Code == "SW-SYNC-112");
        Assert.Equal(0, assembly.SaveCalls);
        var state = BridgeAssemblyStateStore.TryLoad(
            BridgeAssemblyState.SidePathFor(setup.AssemblyPath),
            out _);
        Assert.NotNull(state);
        Assert.Empty(state!.Entities);
    }

    [Fact]
    public void IdentityOnlyNaming_SkipsRenameAndKeepsComponentIdentity()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var setup = Setup(temp.Path, componentCount: 10, uniqueAssetCount: 2);
        var assembly = new FakeAssemblyDocument(setup.AssemblyPath);
        WriteState(setup.AssemblyPath, State(setup.AssemblyPath, Array.Empty<BridgeAssemblyEntity>(), null));
        var (solidWorks, _) = SolidWorksFor(assembly);

        var result = new SolidWorksAssemblySyncService(
                solidWorks,
                insertionStrategy: SolidWorksInsertionStrategy.Batched,
                occurrenceNaming: SolidWorksOccurrenceNaming.IdentityOnly,
                partLoadMode: SolidWorksPartLoadMode.Preload)
            .Sync(
                setup.AssemblyPath,
                setup.Read,
                setup.ImportPlan,
                setup.Placement);

        Assert.True(
            result.Success,
            result.Status + ": " + string.Join("; ", result.Diagnostics.Select(item => item.Code)));
        Assert.NotNull(result.Metrics?.Insertion);
        Assert.Equal(0, result.Metrics!.Insertion!.RenameCalls);
        Assert.Equal(0, result.Metrics.Insertion.RenameMs);
        var state = BridgeAssemblyStateStore.TryLoad(
            BridgeAssemblyState.SidePathFor(setup.AssemblyPath),
            out _);
        Assert.NotNull(state);
        Assert.Equal(10, state!.Identities.Count);
        Assert.All(state.Identities, identity =>
        {
            var component = assembly.Proxy.GetComponentByID(identity.SolidWorksComponentId) as Component2;
            Assert.NotNull(component);
            Assert.NotEqual(identity.BridgeOccurrenceId, component!.Name2);
        });
    }

    [Fact]
    public void ImplicitPartLoading_SkipsExplicitPartOpenAndAssemblyActivation()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var setup = Setup(temp.Path, componentCount: 10, uniqueAssetCount: 2);
        var assembly = new FakeAssemblyDocument(setup.AssemblyPath);
        WriteState(setup.AssemblyPath, State(setup.AssemblyPath, Array.Empty<BridgeAssemblyEntity>(), null));
        var (solidWorks, _) = SolidWorksFor(assembly);

        var result = new SolidWorksAssemblySyncService(
                solidWorks,
                insertionStrategy: SolidWorksInsertionStrategy.Batched,
                occurrenceNaming: SolidWorksOccurrenceNaming.Rename,
                partLoadMode: SolidWorksPartLoadMode.Implicit)
            .Sync(
                setup.AssemblyPath,
                setup.Read,
                setup.ImportPlan,
                setup.Placement);

        Assert.True(
            result.Success,
            result.Status + ": " + string.Join("; ", result.Diagnostics.Select(item => item.Code)));
        Assert.NotNull(result.Metrics?.PartLoading);
        var partLoading = result.Metrics!.PartLoading!;
        Assert.Equal("Implicit", partLoading.Mode);
        Assert.Equal(0, partLoading.OpenCalls);
        Assert.Equal(0, partLoading.ActivateCalls);
        Assert.Equal(0, result.Metrics.PartOpens);
        Assert.Equal(10, result.Metrics.Occurrences);
        Assert.Equal(1, assembly.SaveCalls);
    }

    private static BridgeAssemblyEntity RequestEntity(SolidWorksPlacementRequest request) =>
        new(
            request.ComponentId,
            request.BodyOrdinal,
            request.Designator,
            SolidWorksAssemblySyncPlanner.BuildOccurrenceName(request.ComponentId, request.BodyOrdinal),
            SolidWorksAssemblySyncPlanner.PartFileName(request.NativePartPath),
            request.Transform,
            BridgeAssemblyEntityStatus.Active);

    private static SetupData Setup(string directory, int componentCount, int uniqueAssetCount = 0)
    {
        var package = SolidWorksAssemblySyncServiceTests.WritePackage(
            directory,
            componentCount,
            uniqueAssetCount);
        var importPlan = SolidWorksImportPlanBuilder.Build(
            package.Read,
            package.Directory,
            Path.Combine(directory, "native"));
        var placement = SolidWorksPlacementRequestBuilder.Build(
            package.Read,
            importPlan,
            maxComponents: int.MaxValue);
        Assert.True(placement.IsValid);
        foreach (var request in placement.Requests)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(request.NativePartPath)!);
            File.WriteAllText(request.NativePartPath, string.Empty);
        }

        var assemblyPath = Path.Combine(directory, "bridge.SLDASM");
        File.WriteAllText(assemblyPath, "SLDASM");
        return new SetupData(package.Read, package.Directory, importPlan, placement, assemblyPath);
    }

    private static BridgeAssemblyState State(
        string assemblyPath,
        IReadOnlyList<BridgeAssemblyEntity> entities,
        BridgeAssemblyBoardEntity? board) =>
        new(
            BridgeAssemblyState.SchemaName,
            BridgeAssemblyState.SchemaVersionValue,
            Path.GetFileName(assemblyPath),
            entities,
            board);

    private static void WriteState(string assemblyPath, BridgeAssemblyState state) =>
        BridgeAssemblyStateStore.Write(BridgeAssemblyState.SidePathFor(assemblyPath), state);

    private static (ISldWorks Proxy, RecordingSldWorksProxy Recorder) SolidWorksFor(
        FakeAssemblyDocument assembly,
        Func<int, bool>? allowAssemblyOpen = null,
        object? baseline = null,
        object[]? postBaselineDocuments = null,
        int postBaselineFromCall = int.MaxValue)
    {
        var mathUtility = new FakeMathUtility();
        var assemblyOpens = 0;
        var documentReads = 0;
        return RecordingSldWorksProxy.Create((method, args) =>
        {
            switch (method)
            {
                case "GetDocuments":
                    documentReads++;
                    if (documentReads == 1)
                        return baseline ?? Array.Empty<object>();
                    return documentReads >= postBaselineFromCall
                        ? postBaselineDocuments ?? Array.Empty<object>()
                        : Array.Empty<object>();
                case "GetOpenDocument":
                    return null;
                case "OpenDoc6":
                    var documentType = args is { Length: > 1 } && args[1] is int value ? value : 0;
                    if (documentType == (int)swDocumentTypes_e.swDocASSEMBLY)
                    {
                        assemblyOpens++;
                        return allowAssemblyOpen is null || allowAssemblyOpen(assemblyOpens)
                            ? assembly.Proxy
                            : null;
                    }
                    return new FakePartDocument(args?[0] as string ?? string.Empty).Proxy;
                case "GetMathUtility":
                    return mathUtility.Proxy;
                case "ActivateDoc3":
                    if (args is { Length: > 3 })
                        args[3] = 0;
                    return assembly.Proxy;
                default:
                    return null;
            }
        });
    }

    private sealed record SetupData(
        EcadMcadBridge.Core.Packaging.PackageReadResult Read,
        string Directory,
        SolidWorksImportPlan ImportPlan,
        SolidWorksPlacementPlan Placement,
        string AssemblyPath);
}
