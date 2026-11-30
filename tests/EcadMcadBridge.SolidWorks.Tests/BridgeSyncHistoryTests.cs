using System.Text.Json;
using EcadMcadBridge.Core.Placement;
using EcadMcadBridge.SolidWorks.Assemblies;
using Xunit;

namespace EcadMcadBridge.SolidWorks.Tests;

public sealed class BridgeSyncHistoryTests
{
    [Fact]
    public void LegacySideCar_IsMigratedInMemoryAndWrittenAsCurrentSchema()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var path = Path.Combine(temp.Path, "legacy.bridge-sync.json");
        File.WriteAllText(path, """
            {
              "schema": "ecad-mcad-bridge/solidworks-bridge-assembly",
              "schemaVersion": "1.0.0",
              "assemblyFileName": "legacy.SLDASM",
              "entities": [],
              "board": null
            }
            """);

        var loaded = BridgeAssemblyStateStore.TryLoad(path, out var error);

        Assert.NotNull(loaded);
        Assert.Equal(string.Empty, error);
        Assert.Equal(BridgeAssemblyState.SchemaVersionValue, loaded.SchemaVersion);
        Assert.Empty(loaded.History);
        Assert.Null(loaded.ActiveSyncId);
        Assert.Null(loaded.ConfirmedSyncId);
        Assert.Null(loaded.ConfirmedPackageId);

        var target = Path.Combine(temp.Path, "current.bridge-sync.json");
        BridgeAssemblyStateStore.Write(target, loaded);
        Assert.Contains("\"schemaVersion\": \"1.1.0\"", File.ReadAllText(target));
    }

    [Fact]
    public void UnknownSchemaVersion_IsRejectedExplicitly()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var path = Path.Combine(temp.Path, "future.bridge-sync.json");
        File.WriteAllText(path, """
            {
              "schema": "ecad-mcad-bridge/solidworks-bridge-assembly",
              "schemaVersion": "2.0.0",
              "assemblyFileName": "future.SLDASM",
              "entities": []
            }
            """);

        var loaded = BridgeAssemblyStateStore.TryLoad(path, out var error);

        Assert.Null(loaded);
        Assert.Contains("unsupported", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CorruptedHistory_IsRejectedWithoutBeingTreatedAsConfirmed()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var path = Path.Combine(temp.Path, "corrupt.bridge-sync.json");
        File.WriteAllText(path, """
            {
              "schema": "ecad-mcad-bridge/solidworks-bridge-assembly",
              "schemaVersion": "1.1.0",
              "assemblyFileName": "corrupt.SLDASM",
              "entities": [],
              "history": [
                {
                  "syncId": "open",
                  "timestampUtc": "2026-11-30T10:11:12Z",
                  "status": "BogusStatus",
                  "resultStatus": "planned",
                  "verified": false,
                  "changes": [],
                  "before": { "entities": [], "board": null }
                }
              ],
              "activeSyncId": "open"
            }
            """);

        var loaded = BridgeAssemblyStateStore.TryLoad(path, out var error);

        Assert.Null(loaded);
        Assert.Contains("invalid synchronization history", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void HistoryEntry_RoundTripsAllChangeCategoriesAndSnapshots()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var path = Path.Combine(temp.Path, "history.bridge-sync.json");
        var beforeEntity = Entity("C1", 0, "R1", "part-a.SLDPRT");
        var afterEntity = Entity("C1", 0, "R1", "part-b.SLDPRT");
        var before = new BridgeSyncInventory(new[] { beforeEntity }, null);
        var after = new BridgeSyncInventory(new[] { afterEntity }, Board());
        var changes = Enum.GetValues<BridgeSyncChangeCategory>()
            .Select(category => new BridgeSyncChange(
                category,
                "C1\u001f0",
                "C1",
                0,
                category.ToString(),
                beforeEntity,
                afterEntity,
                null,
                Board()))
            .ToArray();
        var detected = BridgeSyncHistory.Create(
            Guid.NewGuid(),
            "previous-sync",
            before,
            changes,
            DateTimeOffset.Parse("2026-11-30T10:11:12Z"));
        Assert.Equal(BridgeSyncStatus.Detected, detected.Status);
        Assert.Equal("detected", detected.ResultStatus);
        var entry = detected with
        {
            Status = BridgeSyncStatus.Verified,
            ResultStatus = "ok",
            Verified = true,
            After = after,
        };
        var state = new BridgeAssemblyState(
            BridgeAssemblyState.SchemaName,
            BridgeAssemblyState.SchemaVersionValue,
            "history.SLDASM",
            new[] { afterEntity },
            Board())
        {
            History = new[] { entry },
            ActiveSyncId = null,
            ConfirmedSyncId = entry.SyncId,
            ConfirmedPackageId = Guid.Parse(entry.PackageId!),
        };

        BridgeAssemblyStateStore.Write(path, state);
        var loaded = BridgeAssemblyStateStore.TryLoad(path, out var error);

        Assert.NotNull(loaded);
        Assert.Equal(string.Empty, error);
        Assert.Equal(entry.SyncId, loaded.ConfirmedSyncId);
        Assert.Equal(Guid.Parse(entry.PackageId!), loaded.ConfirmedPackageId);
        var loadedEntry = Assert.Single(loaded.History);
        Assert.Equal(BridgeSyncStatus.Verified, loadedEntry.Status);
        Assert.True(loadedEntry.Verified);
        Assert.Equal("ok", loadedEntry.ResultStatus);
        Assert.Equal("previous-sync", loadedEntry.PreviousConfirmedSyncId);
        Assert.Equal(8, loadedEntry.Changes.Count);
        Assert.Equal(
            Enum.GetValues<BridgeSyncChangeCategory>(),
            loadedEntry.Changes.Select(item => item.Category).ToArray());
        Assert.Equal("C1", loadedEntry.Before.Entities[0].ComponentId);
        Assert.Equal("board.SLDPRT", loadedEntry.After!.Board!.NativePartFileName);
        Assert.Contains(
            loadedEntry.Changes,
            item => item.Category == BridgeSyncChangeCategory.BoardChanged && item.Reason == "BoardChanged");
    }

    [Fact]
    public void Detector_ClassifiesChangesWithoutUsingFileNameAsIdentity()
    {
        var beforeGeometry = Entity("C1", 0, "R1", "part-a.SLDPRT");
        var movedTransform = new Matrix4x4D(1, 0, 0, 2, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1);
        var beforeMoved = Entity("C2", 0, "R2", "part-a.SLDPRT");
        var removed = Entity("C3", 0, "R3", "part-a.SLDPRT");
        var unresolved = Entity(string.Empty, 0, "R4", "part-a.SLDPRT");
        var duplicate = Entity("C6", 0, "R6", "part-a.SLDPRT");
        var preserved = Entity("C5", 0, "R5", "part-a.SLDPRT");
        var before = new BridgeSyncInventory(
            new[]
            {
                beforeGeometry,
                beforeMoved,
                removed,
                unresolved,
                duplicate,
                duplicate,
                preserved,
            },
            null);
        var after = new BridgeSyncInventory(
            new[]
            {
                Entity("C1", 0, "R1", "part-b.SLDPRT"),
                Entity("C2", 0, "R2", "part-a.SLDPRT", movedTransform),
                Entity("C4", 0, "R4", "part-a.SLDPRT"),
                preserved,
            },
            Board());

        var changes = BridgeSyncChangeDetector.Detect(before, after);

        Assert.Contains(changes, item => item.Category == BridgeSyncChangeCategory.GeometryChanged
            && item.Key == "C1\u001f0");
        Assert.DoesNotContain(changes, item => item.Category == BridgeSyncChangeCategory.Added
            && item.Key == "C1\u001f0");
        Assert.Contains(changes, item => item.Category == BridgeSyncChangeCategory.PlacementChanged
            && item.Key == "C2\u001f0");
        Assert.Contains(changes, item => item.Category == BridgeSyncChangeCategory.Removed
            && item.Key == "C3\u001f0");
        Assert.Contains(changes, item => item.Category == BridgeSyncChangeCategory.Added
            && item.Key == "C4\u001f0");
        Assert.Contains(changes, item => item.Category == BridgeSyncChangeCategory.BoardChanged);
        Assert.Contains(changes, item => item.Category == BridgeSyncChangeCategory.IdentityUnresolved);
        Assert.Contains(changes, item => item.Category == BridgeSyncChangeCategory.Conflict);
        Assert.Contains(changes, item => item.Category == BridgeSyncChangeCategory.Preserved
            && item.Key == "C5\u001f0");
    }

    [Fact]
    public void Summary_CountsNewConfirmedConflictedUnresolvedAndIncompleteWork()
    {
        var inventory = new BridgeSyncInventory(Array.Empty<BridgeAssemblyEntity>(), null);
        var confirmed = Entry("confirmed", BridgeSyncStatus.Verified, "ok", true, new[]
        {
            Change(BridgeSyncChangeCategory.Added),
            Change(BridgeSyncChangeCategory.Preserved),
        });
        var incomplete = Entry("open", BridgeSyncStatus.Applied, "applied", false, new[]
        {
            Change(BridgeSyncChangeCategory.GeometryChanged),
            Change(BridgeSyncChangeCategory.Conflict),
            Change(BridgeSyncChangeCategory.IdentityUnresolved),
        });
        var state = new BridgeAssemblyState(
            BridgeAssemblyState.SchemaName,
            BridgeAssemblyState.SchemaVersionValue,
            "summary.SLDASM",
            Array.Empty<BridgeAssemblyEntity>(),
            null)
        {
            History = new[] { confirmed, incomplete },
            ActiveSyncId = "open",
            ConfirmedSyncId = "confirmed",
        };

        var summary = BridgeSyncHistory.Summarize(state, 1, 2);

        Assert.Equal(3, summary.NewChanges);
        Assert.Equal(1, summary.AppliedChanges);
        Assert.Equal(1, summary.ConfirmedChanges);
        Assert.Equal(2, summary.Conflicts);
        Assert.Equal(1, summary.Unresolved);
        Assert.Equal(1, summary.IncompleteOperations);
    }

    private static BridgeSyncHistoryEntry Entry(
        string id,
        BridgeSyncStatus status,
        string resultStatus,
        bool verified,
        IReadOnlyList<BridgeSyncChange> changes) =>
        new(
            id,
            null,
            null,
            "2026-11-30T10:11:12.0000000Z",
            status,
            resultStatus,
            verified,
            changes,
            new BridgeSyncInventory(Array.Empty<BridgeAssemblyEntity>(), null),
            null,
            false);

    private static BridgeSyncChange Change(BridgeSyncChangeCategory category) =>
        new(category, "C1\u001f0", "C1", 0, category.ToString(), null, null, null, null);

    private static BridgeAssemblyEntity Entity(
        string componentId,
        int ordinal,
        string designator,
        string part,
        Matrix4x4D? transform = null) =>
        new(
            componentId,
            ordinal,
            designator,
            SolidWorksAssemblySyncPlanner.BuildOccurrenceName(componentId, ordinal),
            part,
            transform ?? Matrix4x4D.Identity,
            BridgeAssemblyEntityStatus.Active);

    private static BridgeAssemblyBoardEntity Board() =>
        new("BRIDGE-BOARD", "board.SLDPRT", Matrix4x4D.Identity);
}
