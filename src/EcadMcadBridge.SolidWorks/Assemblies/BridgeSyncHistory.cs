using System.Globalization;
using EcadMcadBridge.Core.Placement;
using EcadMcadBridge.SolidWorks.Placement;

namespace EcadMcadBridge.SolidWorks.Assemblies;

/// <summary>Lifecycle of one persistent synchronization attempt.</summary>
public enum BridgeSyncStatus
{
    Detected,
    Planned,
    Applied,
    Verified,
    Rejected,
    Uncertain,
}

/// <summary>Category of one change between two confirmed inventories.</summary>
public enum BridgeSyncChangeCategory
{
    Added,
    Removed,
    GeometryChanged,
    PlacementChanged,
    BoardChanged,
    IdentityUnresolved,
    Conflict,
    Preserved,
}

/// <summary>
/// One journal record. Both confirmed inventories are kept where they are available; identity is
/// ComponentId + BodyOrdinal, never a checksum or a file name.
/// </summary>
public sealed record BridgeSyncChange(
    BridgeSyncChangeCategory Category,
    string Key,
    string? ComponentId,
    int? BodyOrdinal,
    string Reason,
    BridgeAssemblyEntity? Before,
    BridgeAssemblyEntity? After,
    BridgeAssemblyBoardEntity? BoardBefore,
    BridgeAssemblyBoardEntity? BoardAfter);

/// <summary>Confirmed occurrence inventory used as the before/after state of a journal entry.</summary>
public sealed record BridgeSyncInventory(
    IReadOnlyList<BridgeAssemblyEntity> Entities,
    BridgeAssemblyBoardEntity? Board)
{
    public const string BoardKey = "board";

    public static BridgeSyncInventory Of(BridgeAssemblyState state) => new(state.Entities, state.Board);

    public static BridgeSyncInventory OfRequests(
        IReadOnlyList<SolidWorksPlacedOccurrence> requests,
        SolidWorksPlacedBoardOccurrence? board,
        string boardOccurrenceName) =>
        new(
            requests.Select(item => new BridgeAssemblyEntity(
                item.ComponentId,
                item.BodyOrdinal,
                item.Designator,
                SolidWorksAssemblySyncPlanner.BuildOccurrenceName(item.ComponentId, item.BodyOrdinal),
                SolidWorksAssemblySyncPlanner.PartFileName(item.NativePartPath),
                item.RequestedTransform,
                BridgeAssemblyEntityStatus.Active)).ToArray(),
            board is null
                ? null
                : new BridgeAssemblyBoardEntity(
                    boardOccurrenceName,
                    SolidWorksAssemblySyncPlanner.PartFileName(board.NativePartPath),
                    board.RequestedTransform));
}

/// <summary>Persistent record of one synchronization attempt.</summary>
public sealed record BridgeSyncHistoryEntry(
    string SyncId,
    string? PackageId,
    string? PreviousConfirmedSyncId,
    string TimestampUtc,
    BridgeSyncStatus Status,
    string ResultStatus,
    bool Verified,
    IReadOnlyList<BridgeSyncChange> Changes,
    BridgeSyncInventory Before,
    BridgeSyncInventory? After,
    bool Recovered)
{
    /// <summary>Exact operator-facing reason for a rejected or uncertain attempt.</summary>
    public string? Reason { get; init; }
}

/// <summary>Operator-facing summary derived from a history-bearing state file.</summary>
public sealed record BridgeSyncSummary(
    int NewChanges,
    int AppliedChanges,
    int ConfirmedChanges,
    int Conflicts,
    int Unresolved,
    int IncompleteOperations);

/// <summary>Detects changes between two confirmed inventories without using file names as identity.</summary>
public static class BridgeSyncChangeDetector
{
    public static IReadOnlyList<BridgeSyncChange> Detect(
        BridgeSyncInventory? before,
        BridgeSyncInventory after)
    {
        ArgumentNullException.ThrowIfNull(after);

        var changes = new List<BridgeSyncChange>();
        var beforeByIdentity = new Dictionary<string, BridgeAssemblyEntity>(StringComparer.Ordinal);
        var afterByIdentity = new Dictionary<string, BridgeAssemblyEntity>(StringComparer.Ordinal);

        Collect(before?.Entities, beforeByIdentity, changes, "before");
        Collect(after.Entities, afterByIdentity, changes, "after");

        foreach (var item in before?.Entities ?? Array.Empty<BridgeAssemblyEntity>())
        {
            var key = SolidWorksAssemblySyncPlanner.BuildKey(item.ComponentId, item.BodyOrdinal);
            if (!afterByIdentity.ContainsKey(key))
            {
                changes.Add(new BridgeSyncChange(
                    BridgeSyncChangeCategory.Removed,
                    key,
                    item.ComponentId,
                    item.BodyOrdinal,
                    "The confirmed occurrence is no longer present in the package inventory.",
                    item,
                    null,
                    null,
                    null));
            }
        }

        foreach (var item in after.Entities)
        {
            var key = SolidWorksAssemblySyncPlanner.BuildKey(item.ComponentId, item.BodyOrdinal);
            if (beforeByIdentity.TryGetValue(key, out var previous))
            {
                if (!string.Equals(previous.OccurrenceName, item.OccurrenceName, StringComparison.Ordinal))
                {
                    changes.Add(new BridgeSyncChange(
                        BridgeSyncChangeCategory.IdentityUnresolved,
                        key,
                        item.ComponentId,
                        item.BodyOrdinal,
                        "The confirmed occurrence name changed for the same package key.",
                        previous,
                        item,
                        null,
                        null));
                    continue;
                }

                if (!string.Equals(previous.Designator, item.Designator, StringComparison.Ordinal))
                {
                    changes.Add(new BridgeSyncChange(
                        BridgeSyncChangeCategory.Conflict,
                        key,
                        item.ComponentId,
                        item.BodyOrdinal,
                        "The designator changed for the same package key.",
                        previous,
                        item,
                        null,
                        null));
                }

                if (!string.Equals(
                        previous.NativePartFileName,
                        item.NativePartFileName,
                        StringComparison.OrdinalIgnoreCase))
                {
                    changes.Add(new BridgeSyncChange(
                        BridgeSyncChangeCategory.GeometryChanged,
                        key,
                        item.ComponentId,
                        item.BodyOrdinal,
                        "The native part of the confirmed occurrence changed.",
                        previous,
                        item,
                        null,
                        null));
                }

                if (!SolidWorksAssemblySyncPlanner.TransformMatches(previous.AppliedTransform, item.AppliedTransform))
                {
                    changes.Add(new BridgeSyncChange(
                        BridgeSyncChangeCategory.PlacementChanged,
                        key,
                        item.ComponentId,
                        item.BodyOrdinal,
                        "The transform of the confirmed occurrence changed.",
                        previous,
                        item,
                        null,
                        null));
                }

                if (string.Equals(previous.Designator, item.Designator, StringComparison.Ordinal)
                    && string.Equals(previous.NativePartFileName, item.NativePartFileName, StringComparison.OrdinalIgnoreCase)
                    && SolidWorksAssemblySyncPlanner.TransformMatches(previous.AppliedTransform, item.AppliedTransform)
                    && string.Equals(previous.OccurrenceName, item.OccurrenceName, StringComparison.Ordinal))
                {
                    changes.Add(new BridgeSyncChange(
                        BridgeSyncChangeCategory.Preserved,
                        key,
                        item.ComponentId,
                        item.BodyOrdinal,
                        "The confirmed occurrence is unchanged.",
                        previous,
                        item,
                        null,
                        null));
                }
            }
            else
            {
                changes.Add(new BridgeSyncChange(
                    BridgeSyncChangeCategory.Added,
                    key,
                    item.ComponentId,
                    item.BodyOrdinal,
                    "The package inventory contains a new confirmed occurrence.",
                    null,
                    item,
                    null,
                    null));
            }
        }

        if (!EquivalentBoard(before?.Board, after.Board))
        {
            changes.Add(new BridgeSyncChange(
                BridgeSyncChangeCategory.BoardChanged,
                BridgeSyncInventory.BoardKey,
                null,
                null,
                "The confirmed board occurrence or its placement changed.",
                null,
                null,
                before?.Board,
                after.Board));
        }

        return changes;
    }

    private static void Collect(
        IReadOnlyList<BridgeAssemblyEntity>? entities,
        Dictionary<string, BridgeAssemblyEntity> byIdentity,
        List<BridgeSyncChange> changes,
        string side)
    {
        foreach (var item in entities ?? Array.Empty<BridgeAssemblyEntity>())
        {
            var key = SolidWorksAssemblySyncPlanner.BuildKey(item.ComponentId, item.BodyOrdinal);
            if (string.IsNullOrWhiteSpace(item.ComponentId) || string.IsNullOrWhiteSpace(item.OccurrenceName))
            {
                changes.Add(new BridgeSyncChange(
                    BridgeSyncChangeCategory.IdentityUnresolved,
                    key,
                    item.ComponentId,
                    item.BodyOrdinal,
                    "The " + side + " inventory has no provable occurrence identity.",
                    item,
                    null,
                    null,
                    null));
                continue;
            }

            if (!string.Equals(
                    item.OccurrenceName,
                    SolidWorksAssemblySyncPlanner.BuildOccurrenceName(item.ComponentId, item.BodyOrdinal),
                    StringComparison.Ordinal))
            {
                changes.Add(new BridgeSyncChange(
                    BridgeSyncChangeCategory.IdentityUnresolved,
                    key,
                    item.ComponentId,
                    item.BodyOrdinal,
                    "The " + side + " inventory uses an occurrence name that is not proven Bridge-owned.",
                    item,
                    null,
                    null,
                    null));
                continue;
            }

            if (!byIdentity.TryAdd(key, item))
            {
                changes.Add(new BridgeSyncChange(
                    BridgeSyncChangeCategory.Conflict,
                    key,
                    item.ComponentId,
                    item.BodyOrdinal,
                    "The " + side + " inventory contains a duplicate component/body key.",
                    item,
                    null,
                    null,
                    null));
            }
        }
    }

    private static bool EquivalentBoard(BridgeAssemblyBoardEntity? before, BridgeAssemblyBoardEntity? after)
    {
        if (before is null || after is null)
            return before is null && after is null;

        return string.Equals(before.OccurrenceName, after.OccurrenceName, StringComparison.Ordinal)
            && string.Equals(before.NativePartFileName, after.NativePartFileName, StringComparison.OrdinalIgnoreCase)
            && SolidWorksAssemblySyncPlanner.TransformMatches(before.AppliedTransform, after.AppliedTransform);
    }
}

/// <summary>Persistent history helpers used by the repeat-sync service and the state store.</summary>
public static class BridgeSyncHistory
{
    public static string FormatTimestamp(DateTimeOffset value) =>
        value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'", CultureInfo.InvariantCulture);

    public static BridgeSyncHistoryEntry Create(
        Guid? packageId,
        string? previousConfirmedSyncId,
        BridgeSyncInventory before,
        IReadOnlyList<BridgeSyncChange> changes,
        DateTimeOffset timestamp) =>
        new(
            Guid.NewGuid().ToString("D"),
            packageId is null ? null : packageId.Value.ToString("D"),
            previousConfirmedSyncId,
            FormatTimestamp(timestamp),
            BridgeSyncStatus.Detected,
            "detected",
            false,
            changes,
            before,
            null,
            false);

    public static bool IsIncomplete(BridgeSyncHistoryEntry entry) =>
        entry.Status is BridgeSyncStatus.Planned or BridgeSyncStatus.Applied;

    public static BridgeSyncHistoryEntry? FindIncomplete(BridgeAssemblyState state) =>
        string.IsNullOrEmpty(state.ActiveSyncId)
            ? null
            : state.History.FirstOrDefault(item =>
                string.Equals(item.SyncId, state.ActiveSyncId, StringComparison.Ordinal) && IsIncomplete(item));

    public static IReadOnlyList<BridgeSyncHistoryEntry> Replace(
        IReadOnlyList<BridgeSyncHistoryEntry> history,
        BridgeSyncHistoryEntry entry)
    {
        var result = new List<BridgeSyncHistoryEntry>(history.Count + 1);
        var replaced = false;
        foreach (var item in history)
        {
            if (string.Equals(item.SyncId, entry.SyncId, StringComparison.Ordinal))
            {
                if (item.Status == BridgeSyncStatus.Verified && !ReferenceEquals(item, entry))
                {
                    throw new InvalidOperationException("A confirmed synchronization entry is immutable.");
                }

                result.Add(entry);
                replaced = true;
            }
            else
            {
                result.Add(item);
            }
        }

        if (!replaced)
            result.Add(entry);
        return result;
    }

    public static BridgeSyncSummary Summarize(
        BridgeAssemblyState state,
        int appliedChanges,
        int conflicts)
    {
        var last = state.History.Count == 0 ? null : state.History[^1];
        var meaningful = (IReadOnlyList<BridgeSyncChange>?)(last?.Changes
            .Where(item => item.Category != BridgeSyncChangeCategory.Preserved)
            .ToArray());
        var confirmed = state.History.LastOrDefault(item => item.Status == BridgeSyncStatus.Verified);
        var confirmedChanges = confirmed?.Changes.Count(item => item.Category != BridgeSyncChangeCategory.Preserved) ?? 0;
        var unresolved = last?.Changes.Count(item => item.Category == BridgeSyncChangeCategory.IdentityUnresolved) ?? 0;
        var incomplete = state.History.Count(IsIncomplete);
        if (state.ActiveSyncId is not null && incomplete == 0)
            incomplete = 1;

        return new BridgeSyncSummary(
            meaningful?.Count ?? 0,
            appliedChanges,
            confirmedChanges,
            Math.Max(conflicts, last?.Changes.Count(item => item.Category == BridgeSyncChangeCategory.Conflict) ?? 0),
            unresolved,
            incomplete);
    }
}
