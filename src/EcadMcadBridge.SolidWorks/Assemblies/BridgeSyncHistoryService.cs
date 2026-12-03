using System.Globalization;

namespace EcadMcadBridge.SolidWorks.Assemblies;

/// <summary>One operator-visible row of the persistent synchronization journal.</summary>
public sealed record BridgeSyncHistoryRow(
    string SyncId,
    string? PackageId,
    string TimestampUtc,
    BridgeSyncStatus Status,
    string ResultStatus,
    bool Verified,
    bool Recovered,
    string? PreviousConfirmedSyncId,
    int ChangeCount,
    IReadOnlyDictionary<BridgeSyncChangeCategory, int> ChangeCounts,
    int Conflicts,
    int Unresolved,
    bool IsConfirmed)
{
    public string? Reason { get; init; }
}

/// <summary>Read-only journal view; it never opens or mutates a CAD document.</summary>
public sealed record BridgeSyncHistoryView(
    string AssemblyPath,
    string StatePath,
    string SchemaVersion,
    string? ActiveSyncId,
    string? ConfirmedSyncId,
    IReadOnlyList<BridgeSyncHistoryRow> Rows);

/// <summary>Difference of two confirmed inventory snapshots of the same assembly.</summary>
public sealed record BridgeSyncComparison(
    string SourceSyncId,
    string TargetSyncId,
    BridgeSyncInventory SourceState,
    BridgeSyncInventory TargetState,
    IReadOnlyList<BridgeSyncChange> Changes,
    IReadOnlyDictionary<BridgeSyncChangeCategory, int> ChangeCounts,
    int Conflicts,
    int Unresolved);

/// <summary>
/// Uniform operator result: selected source/target versions, change count, operation status,
/// verification result and the exact reason when an operation is blocked or uncertain.
/// </summary>
public sealed record BridgeSyncOperationResult(
    string Operation,
    string? SourceSyncId,
    string? TargetSyncId,
    bool Success,
    string Status,
    string Verification,
    int ChangeCount,
    IReadOnlyList<BridgeSyncChange> Changes,
    string? Reason,
    BridgeSyncHistoryView? History = null,
    BridgeSyncComparison? Comparison = null,
    BridgeSyncSummary? Summary = null);

/// <summary>
/// File-backed operator operations over the D-026/D-027 side-car. Viewing, comparing and refusing
/// an unfinished attempt are read-only with respect to CAD; recovery only prepares or validates an
/// operation and delegates CAD mutation to <see cref="SolidWorksAssemblySyncService"/>.
/// </summary>
public sealed class BridgeSyncHistoryService
{
    public static readonly IReadOnlyList<BridgeSyncChangeCategory> Categories =
        Enum.GetValues<BridgeSyncChangeCategory>().ToArray();

    public BridgeSyncOperationResult List(string assemblyPath)
    {
        var path = ResolveAssemblyPath(assemblyPath, out var pathError);
        if (path is null)
            return Blocked("list", pathError);

        var state = Load(path, out var loadError);
        if (state is null)
            return Blocked("list", loadError);

        return new BridgeSyncOperationResult(
            "list",
            state.ConfirmedSyncId,
            state.ActiveSyncId,
            true,
            "completed",
            "not_required",
            state.History.SummaryCount(),
            Array.Empty<BridgeSyncChange>(),
            null,
            BuildView(path, state));
    }

    public BridgeSyncOperationResult Compare(string assemblyPath, string sourceSelector, string targetSelector)
    {
        var path = ResolveAssemblyPath(assemblyPath, out var pathError);
        if (path is null)
            return Blocked("compare", pathError);

        var state = Load(path, out var loadError);
        if (state is null)
            return Blocked("compare", loadError);

        var sourceError = Resolve(state, sourceSelector, out var sourceId);
        if (sourceError is not null)
            return Blocked("compare", sourceError);
        var targetError = Resolve(state, targetSelector, out var targetId);
        if (targetError is not null)
            return Blocked("compare", targetError);

        var source = state.History.FirstOrDefault(item => string.Equals(item.SyncId, sourceId, StringComparison.Ordinal));
        var target = state.History.FirstOrDefault(item => string.Equals(item.SyncId, targetId, StringComparison.Ordinal));
        if (source is null)
            return Blocked("compare", "Source synchronization was not found: " + sourceId);
        if (target is null)
            return Blocked("compare", "Target synchronization was not found: " + targetId);

        if (!IsConfirmed(source))
            return Blocked("compare", "Source synchronization is not confirmed: " + sourceId + " (" + source.Status + ").");
        if (!IsConfirmed(target))
            return Blocked("compare", "Target synchronization is not confirmed: " + targetId + " (" + target.Status + ").");

        var changes = BridgeSyncChangeDetector.Detect(source.After, target.After!);
        var counts = Counts(changes);
        return new BridgeSyncOperationResult(
            "compare",
            sourceId,
            targetId,
            true,
            "completed",
            "not_required",
            changes.Count,
            changes,
            null,
            BuildView(path, state),
            new BridgeSyncComparison(
                sourceId!,
                targetId!,
                source.After!,
                target.After!,
                changes,
                counts,
                counts[BridgeSyncChangeCategory.Conflict],
                counts[BridgeSyncChangeCategory.IdentityUnresolved]));
    }

    /// <summary>
    /// Refuses the active unfinished attempt by appending a terminal record. No assembly is opened,
    /// no occurrence is touched, and previously confirmed records keep their identity and content.
    /// </summary>
    public BridgeSyncOperationResult Reject(string assemblyPath, string? reason)
    {
        var path = ResolveAssemblyPath(assemblyPath, out var pathError);
        if (path is null)
            return Blocked("reject", pathError);

        var statePath = BridgeAssemblyState.SidePathFor(path);
        var state = Load(path, out var loadError);
        if (state is null)
            return Blocked("reject", loadError);

        var unfinished = BridgeSyncHistory.FindIncomplete(state);
        if (unfinished is null)
        {
            return Blocked(
                "reject",
                string.IsNullOrWhiteSpace(state.ActiveSyncId)
                    ? "No unfinished synchronization is active."
                    : "Active synchronization has no unfinished journal entry: " + state.ActiveSyncId);
        }

        var text = string.IsNullOrWhiteSpace(reason) ? "Rejected by operator." : reason.Trim();
        var terminal = unfinished with
        {
            Status = BridgeSyncStatus.Rejected,
            ResultStatus = "rejected",
            Verified = false,
            After = null,
            Reason = text,
        };
        var history = BridgeSyncHistory.Replace(state.History, terminal);
        EnsureConfirmedPreserved(state.History, history);
        var committed = state with
        {
            History = history,
            ActiveSyncId = null,
        };

        try
        {
            BridgeAssemblyStateStore.Write(statePath, committed);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                                      or NotSupportedException or System.Security.SecurityException)
        {
            return Blocked("reject", "The synchronization history could not be committed: " + ex.GetType().Name + ".");
        }

        return new BridgeSyncOperationResult(
            "reject",
            unfinished.SyncId,
            unfinished.SyncId,
            true,
            "rejected",
            "not_required",
            terminal.Changes.Count,
            terminal.Changes,
            text,
            BuildView(path, committed));
    }

    /// <summary>
    /// Preflight for retrying an unfinished attempt. Returns null when the CAD operation may start,
    /// otherwise the exact reason. No file or CAD mutation is performed here.
    /// </summary>
    public string? ValidateRetry(BridgeAssemblyState state, Guid? packageId, BridgeSyncInventory requested)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(requested);

        var unfinished = BridgeSyncHistory.FindIncomplete(state);
        if (unfinished is null)
        {
            return string.IsNullOrWhiteSpace(state.ActiveSyncId)
                ? "No unfinished synchronization is active."
                : "Active synchronization has no unfinished journal entry: " + state.ActiveSyncId;
        }

        if (packageId is not null
            && unfinished.PackageId is not null
            && !string.Equals(packageId?.ToString("D"), unfinished.PackageId, StringComparison.OrdinalIgnoreCase))
        {
            return "The supplied package does not match the unfinished synchronization: " + unfinished.PackageId;
        }

        if (unfinished.After is not null)
        {
            var issue = FirstMaterialIssue(
                BridgeSyncChangeDetector.Detect(unfinished.After, requested),
                "The supplied package does not match the unfinished synchronization inventory");
            if (issue is not null)
                return issue;
        }

        return null;
    }

    /// <summary>
    /// Preflight for returning to a previous confirmed version. The target must be an ancestor of
    /// the confirmed state, no attempt may be open, and the supplied package must reproduce that
    /// target inventory exactly under ComponentId + BodyOrdinal identity.
    /// </summary>
    public string? ValidateRollback(BridgeAssemblyState state, string targetSyncId, BridgeSyncInventory requested)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(requested);
        if (string.IsNullOrWhiteSpace(targetSyncId))
            return "A target synchronization id is required.";

        if (!string.IsNullOrWhiteSpace(state.ActiveSyncId))
            return "Unfinished synchronization " + state.ActiveSyncId + " must be retried or rejected first.";

        var target = state.History.FirstOrDefault(item => string.Equals(item.SyncId, targetSyncId, StringComparison.Ordinal));
        if (target is null)
            return "Target synchronization was not found: " + targetSyncId;
        if (!IsConfirmed(target))
            return "Target synchronization is not confirmed: " + targetSyncId + " (" + target.Status + ").";

        if (!IsAncestor(state, targetSyncId))
        {
            return "Target synchronization is not an ancestor of confirmed " +
                   (state.ConfirmedSyncId ?? "none") + ": " + targetSyncId;
        }

        return FirstMaterialIssue(
            BridgeSyncChangeDetector.Detect(target.After, requested),
            "The supplied package does not match the target confirmed inventory");
    }

    /// <summary>True when the saved state contains exactly the requested inventory.</summary>
    public string? ValidatePostcondition(BridgeAssemblyState state, BridgeSyncInventory target)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(target);
        if (state.Entities.Any(item => item.Status != BridgeAssemblyEntityStatus.Active))
            return "The restored assembly still contains stale bridge-owned occurrences.";

        return FirstMaterialIssue(
            BridgeSyncChangeDetector.Detect(target, new BridgeSyncInventory(state.Entities, state.Board)),
            "The saved assembly does not match the target confirmed inventory");
    }

    public string? ResolveSync(string assemblyPath, string selector, out string? syncId)
    {
        syncId = null;
        var path = ResolveAssemblyPath(assemblyPath, out var pathError);
        if (path is null)
            return pathError;

        var state = Load(path, out var loadError);
        if (state is null)
            return loadError;

        return Resolve(state, selector, out syncId);
    }

    internal static BridgeSyncOperationResult Blocked(string operation, string? reason) =>
        new(operation, null, null, false, "blocked", "not_required", 0,
            Array.Empty<BridgeSyncChange>(), reason ?? "The operation was blocked.");

    internal static BridgeSyncOperationResult FromSync(
        string operation,
        string? sourceSyncId,
        string? targetSyncId,
        string status,
        string verification,
        int changeCount,
        IReadOnlyList<BridgeSyncChange> changes,
        string? reason,
        BridgeSyncSummary? summary = null) =>
        new(
            operation,
            sourceSyncId,
            targetSyncId,
            status is "verified" or "completed" or "rejected",
            status,
            verification,
            changeCount,
            changes,
            reason,
            Summary: summary);

    internal static string? LastConfirmedSyncId(BridgeAssemblyState state) =>
        state.History.LastOrDefault(item => IsConfirmed(item))?.SyncId;

    internal static BridgeSyncHistoryEntry? Find(BridgeAssemblyState state, string syncId) =>
        state.History.FirstOrDefault(item => string.Equals(item.SyncId, syncId, StringComparison.Ordinal));

    internal static IReadOnlyDictionary<BridgeSyncChangeCategory, int> Counts(
        IEnumerable<BridgeSyncChange> changes)
    {
        var counts = Categories.ToDictionary(item => item, _ => 0);
        foreach (var change in changes)
            counts[change.Category]++;
        return counts;
    }

    private static bool IsConfirmed(BridgeSyncHistoryEntry entry) =>
        entry.Status == BridgeSyncStatus.Verified && entry.Verified && entry.After is not null;

    private static bool IsAncestor(BridgeAssemblyState state, string targetSyncId)
    {
        var current = state.ConfirmedSyncId;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        while (current is not null && seen.Add(current))
        {
            if (string.Equals(current, targetSyncId, StringComparison.Ordinal))
                return true;
            current = Find(state, current)?.PreviousConfirmedSyncId;
        }

        return false;
    }

    private static string? FirstMaterialIssue(
        IReadOnlyList<BridgeSyncChange> changes,
        string prefix)
    {
        var issue = changes.FirstOrDefault(item =>
            item.Category is not BridgeSyncChangeCategory.Preserved
            && item.Category is not BridgeSyncChangeCategory.Conflict
            && item.Category is not BridgeSyncChangeCategory.IdentityUnresolved);
        if (issue is not null)
            return prefix + ": " + issue.Category + " " + issue.Key + ".";

        var ambiguous = changes.FirstOrDefault(item =>
            item.Category is BridgeSyncChangeCategory.Conflict or BridgeSyncChangeCategory.IdentityUnresolved);
        return ambiguous is null
            ? null
            : prefix + ": " + ambiguous.Category + " " + ambiguous.Key + ".";
    }

    private static string? Resolve(BridgeAssemblyState state, string selector, out string? syncId)
    {
        syncId = null;
        if (string.IsNullOrWhiteSpace(selector))
            return "A synchronization selector is required.";

        if (string.Equals(selector, "confirmed", StringComparison.OrdinalIgnoreCase))
            syncId = state.ConfirmedSyncId ?? LastConfirmedSyncId(state);
        else if (string.Equals(selector, "active", StringComparison.OrdinalIgnoreCase))
            syncId = state.ActiveSyncId;
        else
            syncId = selector.Trim();

        return syncId is null ? "Synchronization selector has no resolved version: " + selector : null;
    }

    private static BridgeSyncHistoryView BuildView(string assemblyPath, BridgeAssemblyState state)
    {
        var rows = state.History
            .Select(entry => new BridgeSyncHistoryRow(
                entry.SyncId,
                entry.PackageId,
                entry.TimestampUtc,
                entry.Status,
                entry.ResultStatus,
                entry.Verified,
                entry.Recovered,
                entry.PreviousConfirmedSyncId,
                entry.Changes.Count,
                Counts(entry.Changes),
                entry.Changes.Count(item => item.Category == BridgeSyncChangeCategory.Conflict),
                entry.Changes.Count(item => item.Category == BridgeSyncChangeCategory.IdentityUnresolved),
                string.Equals(entry.SyncId, state.ConfirmedSyncId, StringComparison.Ordinal))
            {
                Reason = entry.Reason,
            })
            .OrderByDescending(row => ParseTimestamp(row.TimestampUtc))
            .ThenByDescending(row => row.SyncId, StringComparer.Ordinal)
            .ToArray();

        return new BridgeSyncHistoryView(
            assemblyPath,
            BridgeAssemblyState.SidePathFor(assemblyPath),
            state.SchemaVersion,
            state.ActiveSyncId,
            state.ConfirmedSyncId,
            rows);
    }

    private static DateTimeOffset ParseTimestamp(string value) =>
        DateTimeOffset.TryParse(
            value,
            CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind,
            out var parsed)
            ? parsed
            : DateTimeOffset.MinValue;

    private static string? ResolveAssemblyPath(string assemblyPath, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(assemblyPath))
        {
            error = "An assembly path is required.";
            return null;
        }

        try
        {
            var path = Path.GetFullPath(assemblyPath);
            if (!File.Exists(path))
            {
                error = "The bridge assembly is missing: " + path;
                return null;
            }

            return path;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            error = "Assembly path is invalid: " + ex.GetType().Name + ".";
            return null;
        }
    }

    private static BridgeAssemblyState? Load(string assemblyPath, out string error)
    {
        error = string.Empty;
        var statePath = BridgeAssemblyState.SidePathFor(assemblyPath);
        var state = BridgeAssemblyStateStore.TryLoad(statePath, out var loadError);
        if (state is null)
        {
            error = loadError;
            return null;
        }

        if (!string.Equals(
                state.AssemblyFileName,
                Path.GetFileName(assemblyPath),
                StringComparison.OrdinalIgnoreCase))
        {
            error = "The state file belongs to a different assembly.";
            return null;
        }

        return state;
    }

    private static void EnsureConfirmedPreserved(
        IReadOnlyList<BridgeSyncHistoryEntry> original,
        IReadOnlyList<BridgeSyncHistoryEntry> updated)
    {
        foreach (var entry in original.Where(item => item.Status == BridgeSyncStatus.Verified))
        {
            if (!updated.Any(item => ReferenceEquals(item, entry)))
                throw new InvalidOperationException("A confirmed synchronization entry is immutable.");
        }
    }
}

internal static class BridgeSyncHistoryServiceExtensions
{
    internal static int SummaryCount(this IReadOnlyList<BridgeSyncHistoryEntry> history) =>
        history.Sum(entry => entry.Changes.Count(item => item.Category != BridgeSyncChangeCategory.Preserved));
}
