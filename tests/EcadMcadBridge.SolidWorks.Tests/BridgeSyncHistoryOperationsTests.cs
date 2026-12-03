using EcadMcadBridge.Core.Placement;
using EcadMcadBridge.SolidWorks.Assemblies;
using EcadMcadBridge.SolidWorks.Importing;
using EcadMcadBridge.SolidWorks.Placement;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using Xunit;

namespace EcadMcadBridge.SolidWorks.Tests;

public sealed class BridgeSyncHistoryOperationsTests
{
    private static readonly Matrix4x4D TransformA = Matrix4x4D.CreateTranslation(10, 20, 1);
    private static readonly Matrix4x4D TransformB = Matrix4x4D.CreateTranslation(30, 40, 1);

    [Fact]
    public void History_List_IsSortedAndReportsCountsWithoutOpeningCad()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var path = WriteAssembly(temp.Path, "history.SLDASM");
        var first = VerifiedEntry(
            "sync-1",
            null,
            Inventory(Entity("C1", 0, "part-a.SLDPRT", TransformA)),
            new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            Change(BridgeSyncChangeCategory.Added, "C1\u001f0"),
            Change(BridgeSyncChangeCategory.Conflict, "C1\u001f0"));
        var middle = VerifiedEntry(
            "sync-2",
            "sync-1",
            Inventory(Entity("C2", 0, "part-c.SLDPRT", TransformA)),
            new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.Zero),
            Change(BridgeSyncChangeCategory.Removed, "C2\u001f0"));
        var last = VerifiedEntry(
            "sync-3",
            "sync-2",
            Inventory(Entity("C3", 0, "part-d.SLDPRT", TransformA)),
            new DateTimeOffset(2026, 1, 3, 0, 0, 0, TimeSpan.Zero),
            Change(BridgeSyncChangeCategory.IdentityUnresolved, "C3\u001f0"));
        WriteState(path, State(path, new[] { Entity("C3", 0, "part-d.SLDPRT", TransformA) }, null,
            new[] { first, middle, last }, confirmed: "sync-1"));

        var view = new BridgeSyncHistoryService().List(path);

        Assert.True(view.Success);
        Assert.Equal("completed", view.Status);
        Assert.Equal("not_required", view.Verification);
        Assert.NotNull(view.History);
        Assert.Equal(new[] { "sync-3", "sync-2", "sync-1" }, view.History.Rows.Select(item => item.SyncId));
        Assert.Equal("sync-1", view.History.ConfirmedSyncId);
        Assert.True(view.History.Rows[2].IsConfirmed);
        Assert.Equal(1, view.History.Rows[2].Conflicts);
        Assert.Equal(1, view.History.Rows[0].Unresolved);
        Assert.Equal(2, view.History.Rows[2].ChangeCount);
    }

    [Fact]
    public void Compare_TwoVersions_ShowsEveryCategoryAndBothSnapshots()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var path = WriteAssembly(temp.Path, "compare.SLDASM");
        var beforeEntity = Entity("C1", 0, "part-a.SLDPRT", TransformA);
        var afterEntity = Entity("C1", 0, "part-b.SLDPRT", TransformB);
        var duplicate = afterEntity with { ComponentId = "C1", BodyOrdinal = 0 };
        var unresolved = Entity("C4", 0, "part-x.SLDPRT", TransformA, occurrenceName: "USER-CLASH");
        var beforeInventory = new BridgeSyncInventory(new[] { beforeEntity, unresolved }, Board("board-a.SLDPRT", TransformA));
        var afterInventory = new BridgeSyncInventory(
            new[] { afterEntity, duplicate },
            Board("board-b.SLDPRT", TransformB));
        var source = VerifiedEntry("old", null, beforeInventory, new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var target = VerifiedEntry("new", "old", afterInventory, new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.Zero));
        WriteState(path, State(path, Array.Empty<BridgeAssemblyEntity>(), null, new[] { source, target }, confirmed: "new"));

        var result = new BridgeSyncHistoryService().Compare(path, "old", "new");

        Assert.True(result.Success, result.Reason);
        Assert.NotNull(result.Comparison);
        Assert.Equal("old", result.Comparison.SourceSyncId);
        Assert.Equal("new", result.Comparison.TargetSyncId);
        Assert.Equal(2, result.Comparison.SourceState.Entities.Count);
        Assert.Equal(2, result.Comparison.TargetState.Entities.Count);
        Assert.Equal("board-a.SLDPRT", result.Comparison.SourceState.Board!.NativePartFileName);
        Assert.Equal("board-b.SLDPRT", result.Comparison.TargetState.Board!.NativePartFileName);
        var categories = result.Comparison.Changes.Select(item => item.Category).ToHashSet();
        Assert.Contains(BridgeSyncChangeCategory.GeometryChanged, categories);
        Assert.Contains(BridgeSyncChangeCategory.PlacementChanged, categories);
        Assert.Contains(BridgeSyncChangeCategory.BoardChanged, categories);
        Assert.Contains(BridgeSyncChangeCategory.Conflict, categories);
        // A display-name-only difference is not identity: the non-BRIDGE name must not
        // produce IdentityUnresolved now that GetID is the durable identity.
        Assert.DoesNotContain(BridgeSyncChangeCategory.IdentityUnresolved, categories);
        Assert.True(result.Comparison.Conflicts > 0);
        Assert.Equal(0, result.Comparison.Unresolved);
        Assert.Equal(result.Comparison.Changes.Count, result.ChangeCount);
    }

    [Fact]
    public void Compare_UnconfirmedTarget_IsBlocked()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var path = WriteAssembly(temp.Path, "blocked.SLDASM");
        var confirmed = VerifiedEntry("confirmed", null, Inventory(Entity("C1", 0, "part-a.SLDPRT", TransformA)),
            new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var unfinished = BridgeSyncHistory.Create(null, "confirmed", Inventory(Entity("C1", 0, "part-a.SLDPRT", TransformA)),
            Array.Empty<BridgeSyncChange>(), new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.Zero)) with
        {
            SyncId = "open",
            Status = BridgeSyncStatus.Planned,
            ResultStatus = "planned",
        };
        WriteState(path, State(path, Array.Empty<BridgeAssemblyEntity>(), null, new[] { confirmed, unfinished },
            active: "open", confirmed: "confirmed"));

        var result = new BridgeSyncHistoryService().Compare(path, "confirmed", "open");

        Assert.False(result.Success);
        Assert.Equal("blocked", result.Status);
        Assert.Contains("not confirmed", result.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Replace_ConfirmedEntry_IsImmutable()
    {
        var entry = VerifiedEntry("confirmed", null, Inventory(Entity("C1", 0, "part-a.SLDPRT", TransformA)),
            new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));

        var unchanged = BridgeSyncHistory.Replace(new[] { entry }, entry);

        Assert.Same(entry, Assert.Single(unchanged));
        Assert.Throws<InvalidOperationException>(() =>
            BridgeSyncHistory.Replace(new[] { entry }, entry with { ResultStatus = "tampered" }));
    }

    [Fact]
    public void Reject_UnfinishedAttempt_KeepsHistoryAndAssemblyUntouched()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var path = WriteAssembly(temp.Path, "reject.SLDASM");
        var confirmed = VerifiedEntry("confirmed", null, Inventory(Entity("C1", 0, "part-a.SLDPRT", TransformA)),
            new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            Change(BridgeSyncChangeCategory.Added, "C1\u001f0"));
        var unfinished = BridgeSyncHistory.Create(null, "confirmed",
            Inventory(Entity("C1", 0, "part-a.SLDPRT", TransformA)),
            new[] { Change(BridgeSyncChangeCategory.Removed, "C1\u001f0") },
            new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.Zero)) with
        {
            SyncId = "open",
            Status = BridgeSyncStatus.Planned,
            ResultStatus = "planned",
        };
        var entities = new[] { Entity("C1", 0, "part-a.SLDPRT", TransformA) };
        WriteState(path, State(path, entities, null, new[] { confirmed, unfinished }, active: "open", confirmed: "confirmed"));
        var assemblyBefore = File.ReadAllText(path);

        var result = new BridgeSyncHistoryService().Reject(path, "Operator cancelled the attempt.");

        Assert.True(result.Success);
        Assert.Equal("rejected", result.Status);
        Assert.Equal("open", result.SourceSyncId);
        Assert.Equal("Operator cancelled the attempt.", result.Reason);
        Assert.Equal(assemblyBefore, File.ReadAllText(path));
        var after = BridgeAssemblyStateStore.TryLoad(BridgeAssemblyState.SidePathFor(path), out var error);
        Assert.NotNull(after);
        Assert.Equal(string.Empty, error);
        Assert.Equal(2, after.History.Count);
        Assert.Null(after.ActiveSyncId);
        Assert.Equal("confirmed", after.ConfirmedSyncId);
        Assert.Equal(BridgeSyncStatus.Verified, after.History[0].Status);
        Assert.Equal("ok", after.History[0].ResultStatus);
        Assert.Null(after.History[0].Reason);
        Assert.Equal(BridgeSyncStatus.Rejected, after.History[1].Status);
        Assert.Equal("Operator cancelled the attempt.", after.History[1].Reason);
        Assert.Equal(entities[0], Assert.Single(after.Entities));
    }

    [Fact]
    public void Reject_CorruptedState_IsBlockedAndLeavesFileUntouched()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var path = WriteAssembly(temp.Path, "corrupt.SLDASM");
        var statePath = BridgeAssemblyState.SidePathFor(path);
        File.WriteAllText(statePath, """
            {
              "schema": "ecad-mcad-bridge/solidworks-bridge-assembly",
              "schemaVersion": "1.1.0",
              "assemblyFileName": "corrupt.SLDASM",
              "entities": [],
              "history": [ { "syncId": "open", "timestampUtc": "2026-01-01T00:00:00Z",
                "status": "Bogus", "resultStatus": "planned", "changes": [],
                "before": { "entities": [], "board": null } } ],
              "activeSyncId": "open"
            }
            """);
        var before = File.ReadAllText(statePath);

        var result = new BridgeSyncHistoryService().Reject(path, "cancel");

        Assert.False(result.Success);
        Assert.Contains("invalid synchronization history", result.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(before, File.ReadAllText(statePath));
    }

    [Fact]
    public void ValidateRollback_RequiresAncestorAndMatchingInventory()
    {
        var inventoryA = Inventory(Entity("C1", 0, "part-a.SLDPRT", TransformA));
        var inventoryB = Inventory(Entity("C1", 0, "part-b.SLDPRT", TransformA));
        var oldEntry = VerifiedEntry("old", null, inventoryA, new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var currentEntry = VerifiedEntry("current", "old", inventoryB, new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.Zero));
        var state = State("chain.SLDASM", inventoryB.Entities, null, new[] { oldEntry, currentEntry }, confirmed: "current");
        var service = new BridgeSyncHistoryService();

        Assert.Null(service.ValidateRollback(state, "old", inventoryA));
        Assert.Contains("does not match", service.ValidateRollback(state, "old", inventoryB), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("was not found", service.ValidateRollback(state, "missing", inventoryA), StringComparison.OrdinalIgnoreCase);

        var unrelated = VerifiedEntry("unrelated", null, inventoryA, new DateTimeOffset(2026, 1, 3, 0, 0, 0, TimeSpan.Zero));
        var withUnrelated = state with { History = new[] { oldEntry, currentEntry, unrelated } };
        Assert.Contains("not an ancestor", service.ValidateRollback(withUnrelated, "unrelated", inventoryA), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Rollback_BlockedPreflight_DoesNotCallCadOrWriteState()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var setup = Setup(temp.Path, componentCount: 1);
        var entity = RequestEntity(setup.Placement.Requests[0]);
        var target = VerifiedEntry("old", null, Inventory(entity), new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var current = VerifiedEntry("current", "old", Inventory(entity), new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.Zero));
        WriteState(setup.AssemblyPath, State(setup.AssemblyPath, new[] { entity }, null,
            new[] { target, current }, confirmed: "current"));
        var stateBefore = File.ReadAllText(BridgeAssemblyState.SidePathFor(setup.AssemblyPath));
        var (solidWorks, recorder) = RecordingSldWorksProxy.Create();

        var result = new SolidWorksAssemblyRecoveryService(solidWorks).Rollback(
            setup.AssemblyPath,
            "missing",
            setup.Read,
            setup.ImportPlan,
            setup.Placement);

        Assert.False(result.Success);
        Assert.Equal("blocked", result.Status);
        Assert.Contains("was not found", result.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(recorder.Calls);
        Assert.Equal(stateBefore, File.ReadAllText(BridgeAssemblyState.SidePathFor(setup.AssemblyPath)));
    }

    [Fact]
    public void Retry_UnfinishedAttempt_ReusesItWithoutApplyingThePackageAgain()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var setup = Setup(temp.Path, componentCount: 1);
        var request = setup.Placement.Requests[0];
        var entity = RequestEntity(request);
        var component = new FakeComponent(entity.OccurrenceName, request.NativePartPath, request.Transform);
        var assembly = new FakeAssemblyDocument(setup.AssemblyPath, new[] { component });
        var unfinished = BridgeSyncHistory.Create(
            setup.Read.Manifest!.PackageId,
            null,
            Inventory(Entity("C0", 0, "previous.SLDPRT", TransformA)),
            new[] { Change(BridgeSyncChangeCategory.Added, BuildKey(entity)) },
            new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.Zero)) with
        {
            SyncId = "open",
            Status = BridgeSyncStatus.Planned,
            ResultStatus = "planned",
            After = Inventory(entity),
        };
        WriteState(setup.AssemblyPath, State(setup.AssemblyPath, Array.Empty<BridgeAssemblyEntity>(), null,
            new[] { unfinished }, active: "open"));
        var (solidWorks, _) = SolidWorksFor(assembly);

        var result = new SolidWorksAssemblyRecoveryService(solidWorks).Retry(
            setup.AssemblyPath,
            setup.Read,
            setup.ImportPlan,
            setup.Placement);

        Assert.True(result.Success, result.Status + ": " + result.Reason);
        Assert.Equal("verified", result.Verification);
        Assert.Equal("open", result.SourceSyncId);
        Assert.Equal("open", result.TargetSyncId);
        Assert.Equal(0, assembly.AddCalls);
        Assert.Equal(0, assembly.SaveCalls);
        var final = BridgeAssemblyStateStore.TryLoad(BridgeAssemblyState.SidePathFor(setup.AssemblyPath), out _);
        Assert.NotNull(final);
        Assert.Equal("open", final.ConfirmedSyncId);
        Assert.Null(final.ActiveSyncId);
        Assert.True(final.History.Single().Recovered);
    }

    [Fact]
    public void Rollback_ToEarlierConfirmedGeometry_CreatesNewVerifiedSync()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var setup = Setup(temp.Path, componentCount: 1);
        var request = setup.Placement.Requests[0];
        var oldPartPath = Path.Combine(Path.GetDirectoryName(request.NativePartPath)!, "old-part.SLDPRT");
        File.WriteAllText(oldPartPath, string.Empty);
        var rollbackPlan = setup.Placement with
        {
            Requests = new[] { request with { NativePartPath = oldPartPath } },
        };
        var oldEntity = Entity(request.ComponentId, request.BodyOrdinal, "old-part.SLDPRT", request.Transform,
            designator: request.Designator);
        var currentEntity = Entity(request.ComponentId, request.BodyOrdinal, "current-part.SLDPRT", request.Transform,
            designator: request.Designator);
        var oldEntry = VerifiedEntry("old", null, Inventory(oldEntity),
            new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var currentEntry = VerifiedEntry("current", "old", Inventory(currentEntity),
            new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.Zero));
        var component = new FakeComponent(
            currentEntity.OccurrenceName,
            Path.Combine(temp.Path, "current-part.SLDPRT"),
            currentEntity.AppliedTransform,
            componentId: 500);
        var assembly = new FakeAssemblyDocument(setup.AssemblyPath, new[] { component });
        WriteState(setup.AssemblyPath, State(setup.AssemblyPath, new[] { currentEntity }, null,
            new[] { oldEntry, currentEntry }, confirmed: "current") with
        {
            Identities = new[]
            {
                new BridgeOccurrenceIdentity(
                    500,
                    currentEntity.OccurrenceName,
                    currentEntity.ComponentId,
                    currentEntity.BodyOrdinal,
                    "current",
                    "current-part.SLDPRT"),
            },
        });
        var (solidWorks, _) = SolidWorksFor(assembly);

        var result = new SolidWorksAssemblyRecoveryService(solidWorks).Rollback(
            setup.AssemblyPath,
            "old",
            setup.Read,
            setup.ImportPlan,
            rollbackPlan);

        Assert.True(result.Success, result.Status + ": " + result.Reason);
        Assert.Equal("verified", result.Verification);
        Assert.Equal("current", result.SourceSyncId);
        Assert.NotEqual("old", result.TargetSyncId);
        Assert.Equal(1, assembly.SaveCalls);
        var final = BridgeAssemblyStateStore.TryLoad(BridgeAssemblyState.SidePathFor(setup.AssemblyPath), out _);
        Assert.NotNull(final);
        Assert.Equal(result.TargetSyncId, final.ConfirmedSyncId);
        Assert.Equal("old-part.SLDPRT", Assert.Single(final.Entities).NativePartFileName);
        Assert.Equal(3, final.History.Count);
        Assert.Null(final.ActiveSyncId);
        Assert.Contains(final.History, item => item.Status == BridgeSyncStatus.Verified && item.SyncId == "old");
    }

    private static string BuildKey(BridgeAssemblyEntity entity) =>
        SolidWorksAssemblySyncPlanner.BuildKey(entity.ComponentId, entity.BodyOrdinal);

    private static BridgeSyncChange Change(BridgeSyncChangeCategory category, string key) =>
        new(category, key, null, null, category.ToString(), null, null, null, null);

    private static BridgeAssemblyEntity Entity(
        string componentId,
        int bodyOrdinal,
        string part,
        Matrix4x4D transform,
        BridgeAssemblyEntityStatus status = BridgeAssemblyEntityStatus.Active,
        string? occurrenceName = null,
        string? designator = null) =>
        new(
            componentId,
            bodyOrdinal,
            designator ?? "R" + bodyOrdinal.ToString(System.Globalization.CultureInfo.InvariantCulture),
            occurrenceName ?? (string.IsNullOrWhiteSpace(componentId)
                ? string.Empty
                : SolidWorksAssemblySyncPlanner.BuildOccurrenceName(componentId, bodyOrdinal)),
            part,
            transform,
            status);

    private static BridgeAssemblyEntity RequestEntity(SolidWorksPlacementRequest request) =>
        Entity(
            request.ComponentId,
            request.BodyOrdinal,
            SolidWorksAssemblySyncPlanner.PartFileName(request.NativePartPath),
            request.Transform,
            designator: request.Designator);

    private static BridgeAssemblyBoardEntity Board(string part, Matrix4x4D transform) =>
        new(SolidWorksPlacedAssemblyService.BoardOccurrenceName, part, transform);

    private static BridgeSyncInventory Inventory(params BridgeAssemblyEntity[] entities) =>
        new(entities, null);

    private static BridgeSyncHistoryEntry VerifiedEntry(
        string syncId,
        string? previous,
        BridgeSyncInventory after,
        DateTimeOffset timestamp,
        params BridgeSyncChange[] changes) =>
        BridgeSyncHistory.Create(null, previous, new BridgeSyncInventory(Array.Empty<BridgeAssemblyEntity>(), null),
            changes, timestamp) with
        {
            SyncId = syncId,
            Status = BridgeSyncStatus.Verified,
            ResultStatus = "ok",
            Verified = true,
            After = after,
        };

    private static BridgeAssemblyState State(
        string assemblyPath,
        IReadOnlyList<BridgeAssemblyEntity> entities,
        BridgeAssemblyBoardEntity? board,
        IReadOnlyList<BridgeSyncHistoryEntry>? history = null,
        string? active = null,
        string? confirmed = null) =>
        new(
            BridgeAssemblyState.SchemaName,
            BridgeAssemblyState.SchemaVersionValue,
            Path.GetFileName(assemblyPath),
            entities,
            board)
        {
            History = history ?? Array.Empty<BridgeSyncHistoryEntry>(),
            ActiveSyncId = active,
            ConfirmedSyncId = confirmed,
        };

    private static string WriteAssembly(string directory, string name)
    {
        var path = Path.Combine(directory, name);
        File.WriteAllText(path, "SLDASM");
        return path;
    }

    private static void WriteState(string assemblyPath, BridgeAssemblyState state) =>
        BridgeAssemblyStateStore.Write(BridgeAssemblyState.SidePathFor(assemblyPath), state);

    private static SetupData Setup(string directory, int componentCount)
    {
        var package = SolidWorksAssemblySyncServiceTests.WritePackage(directory, componentCount);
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

    private static (ISldWorks Proxy, FakeAssemblyDocument Assembly) SolidWorksFor(FakeAssemblyDocument assembly)
    {
        var mathUtility = new FakeMathUtility();
        var proxy = RecordingSldWorksProxy.Create((method, args) => method switch
        {
            "GetDocuments" => Array.Empty<object>(),
            "GetOpenDocument" => null,
            "OpenDoc6" => args is { Length: > 1 } && args[1] is int type
                           && type == (int)swDocumentTypes_e.swDocASSEMBLY
                ? assembly.Proxy
                : new FakePartDocument(args?[0] as string ?? string.Empty).Proxy,
            "GetMathUtility" => mathUtility.Proxy,
            "ActivateDoc3" => assembly.Proxy,
            _ => null,
        }).Proxy;
        return (proxy, assembly);
    }

    private sealed record SetupData(
        EcadMcadBridge.Core.Packaging.PackageReadResult Read,
        string Directory,
        SolidWorksImportPlan ImportPlan,
        SolidWorksPlacementPlan Placement,
        string AssemblyPath);
}
