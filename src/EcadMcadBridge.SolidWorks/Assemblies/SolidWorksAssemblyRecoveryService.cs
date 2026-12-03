using EcadMcadBridge.Core.Packaging;
using EcadMcadBridge.SolidWorks.Importing;
using EcadMcadBridge.SolidWorks.Placement;
using SolidWorks.Interop.sldworks;

namespace EcadMcadBridge.SolidWorks.Assemblies;

/// <summary>
/// Operator recovery operations. Every CAD mutation is delegated to the existing repeat-sync
/// service after a file-only preflight; a blocked preflight never opens an assembly or writes state.
/// </summary>
public sealed class SolidWorksAssemblyRecoveryService
{
    private readonly SolidWorksAssemblySyncService _syncService;
    private readonly BridgeSyncHistoryService _history = new();

    public SolidWorksAssemblyRecoveryService(ISldWorks solidWorks)
    {
        ArgumentNullException.ThrowIfNull(solidWorks);
        _syncService = new SolidWorksAssemblySyncService(solidWorks);
    }

    /// <summary>Replays the unfinished attempt with the package that produced it.</summary>
    public BridgeSyncOperationResult Retry(
        string assemblyPath,
        PackageReadResult package,
        SolidWorksImportPlan importPlan,
        SolidWorksPlacementPlan placementPlan,
        SolidWorksPlacedBoardOccurrence? board = null)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentNullException.ThrowIfNull(importPlan);
        ArgumentNullException.ThrowIfNull(placementPlan);

        var path = ResolveAssemblyPath(assemblyPath, out var pathError);
        if (path is null)
            return BridgeSyncHistoryService.Blocked("retry", pathError);
        var state = Load(path, out var loadError);
        if (state is null)
            return BridgeSyncHistoryService.Blocked("retry", loadError);

        var unfinished = BridgeSyncHistory.FindIncomplete(state);
        var issue = _history.ValidateRetry(
            state,
            package.Manifest?.PackageId,
            RequestedInventory(placementPlan, board));
        if (issue is not null)
            return BridgeSyncHistoryService.Blocked("retry", issue);
        if (unfinished is null)
            return BridgeSyncHistoryService.Blocked("retry", "No unfinished synchronization is active.");

        var result = _syncService.Sync(path, package, importPlan, placementPlan, board);
        var final = BridgeAssemblyStateStore.TryLoad(BridgeAssemblyState.SidePathFor(path), out _);
        var targetId = final is null ? BridgeSyncHistoryService.LastConfirmedSyncId(state) : final.ConfirmedSyncId;
        var verification = result.Success && targetId is not null ? "verified" : "failed";
        var status = result.Success && targetId is not null ? "verified" : result.Status;
        return BridgeSyncHistoryService.FromSync(
            "retry",
            unfinished.SyncId,
            targetId,
            status,
            verification,
            result.ChangeSummary?.NewChanges ?? 0,
            Array.Empty<BridgeSyncChange>(),
            result.Success ? null : FailureReason(result),
            result.ChangeSummary);
    }

    /// <summary>
    /// Creates a new confirmed synchronization that restores an earlier confirmed inventory. The
    /// target must be an ancestor of the current confirmed state, the supplied package must match
    /// it exactly, and no user or stale occurrence may be required for the restore.
    /// </summary>
    public BridgeSyncOperationResult Rollback(
        string assemblyPath,
        string targetSyncId,
        PackageReadResult package,
        SolidWorksImportPlan importPlan,
        SolidWorksPlacementPlan placementPlan,
        SolidWorksPlacedBoardOccurrence? board = null)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentNullException.ThrowIfNull(importPlan);
        ArgumentNullException.ThrowIfNull(placementPlan);

        var path = ResolveAssemblyPath(assemblyPath, out var pathError);
        if (path is null)
            return BridgeSyncHistoryService.Blocked("rollback", pathError);
        var state = Load(path, out var loadError);
        if (state is null)
            return BridgeSyncHistoryService.Blocked("rollback", loadError);

        var target = BridgeSyncHistoryService.Find(state, targetSyncId);
        var requested = RequestedInventory(placementPlan, board);
        var issue = _history.ValidateRollback(state, targetSyncId, requested);
        if (issue is not null)
            return BridgeSyncHistoryService.Blocked("rollback", issue);
        if (target?.After is null)
            return BridgeSyncHistoryService.Blocked("rollback", "Target synchronization has no confirmed inventory.");

        var changes = BridgeSyncChangeDetector.Detect(BridgeSyncInventory.Of(state), target.After);
        var sourceId = state.ConfirmedSyncId ?? BridgeSyncHistoryService.LastConfirmedSyncId(state);
        var result = _syncService.Sync(path, package, importPlan, placementPlan, board);
        if (!result.Success)
        {
            return BridgeSyncHistoryService.FromSync(
                "rollback",
                sourceId,
                targetSyncId,
                result.Status,
                "failed",
                changes.Count,
                changes,
                FailureReason(result),
                result.ChangeSummary);
        }

        var final = BridgeAssemblyStateStore.TryLoad(BridgeAssemblyState.SidePathFor(path), out var finalError);
        if (final is null)
        {
            return BridgeSyncHistoryService.FromSync(
                "rollback",
                sourceId,
                targetSyncId,
                "uncertain",
                "failed",
                changes.Count,
                changes,
                "The restored state could not be re-read: " + finalError,
                result.ChangeSummary);
        }

        var newSyncId = final.ConfirmedSyncId;
        var postcondition = _history.ValidatePostcondition(final, target.After);
        if (postcondition is not null || newSyncId is null)
        {
            return BridgeSyncHistoryService.FromSync(
                "rollback",
                sourceId,
                newSyncId ?? targetSyncId,
                "uncertain",
                "failed",
                changes.Count,
                changes,
                postcondition ?? "The rollback did not create a confirmed synchronization.",
                result.ChangeSummary);
        }

        return BridgeSyncHistoryService.FromSync(
            "rollback",
            sourceId,
            newSyncId,
            "verified",
            "verified",
            changes.Count,
            changes,
            null,
            result.ChangeSummary);
    }

    private static BridgeSyncInventory RequestedInventory(
        SolidWorksPlacementPlan placementPlan,
        SolidWorksPlacedBoardOccurrence? board) =>
        BridgeSyncInventory.OfRequests(
            placementPlan.Requests
                .Select(request => new SolidWorksPlacedOccurrence(
                    request.ComponentId,
                    request.Designator,
                    request.BodyOrdinal,
                    request.NativePartPath,
                    request.Transform))
                .ToArray(),
            board,
            SolidWorksPlacedAssemblyService.BoardOccurrenceName);

    private static string? FailureReason(SolidWorksAssemblySyncResult result)
    {
        var error = result.Diagnostics.FirstOrDefault(item =>
            item.Severity == SolidWorksDiagnosticSeverity.Error);
        return error is null
            ? result.Status
            : error.Code + ": " + error.Message;
    }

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
}
