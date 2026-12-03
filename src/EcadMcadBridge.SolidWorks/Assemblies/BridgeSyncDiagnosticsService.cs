using System.Globalization;
using System.Text.Json;
using EcadMcadBridge.SolidWorks.Importing;

namespace EcadMcadBridge.SolidWorks.Assemblies;

/// <summary>Operator-facing health of a bridge assembly.</summary>
public enum BridgeSyncHealthStatus
{
    Healthy,
    Warning,
    Blocked,
    Uncertain,
}

/// <summary>A structured, machine-readable diagnostic finding.</summary>
public sealed record BridgeSyncDiagnosticMessage(
    string Code,
    string Severity,
    string Message,
    string? Subject = null);

/// <summary>Per-identity state shown to the operator. Identity is ComponentId + BodyOrdinal only.</summary>
public sealed record BridgeSyncComponentDiagnostic(
    string? ComponentId,
    int? BodyOrdinal,
    string PackageState,
    string AssemblyState,
    string Ownership,
    bool HasChanges,
    bool CanUpdateSafely,
    IReadOnlyList<string> Reasons);

/// <summary>Consistency of the side-car journal and the confirmed inventory.</summary>
public sealed record BridgeSyncHistoryDiagnostics(
    string? ConfirmedSyncId,
    string? ConfirmedPackageId,
    string? ActiveSyncId,
    bool HasUnfinished,
    bool ConfirmedEntryValid,
    int ChangeCount,
    int Conflicts,
    int Unresolved,
    IReadOnlyList<string> Issues);

/// <summary>Recovery operations that can be attempted from the current state.</summary>
public sealed record BridgeSyncRecoveryCapabilities(
    bool HasUnfinished,
    bool RetryAvailable,
    string RetryReason,
    bool RejectAvailable,
    string RejectReason,
    bool RollbackAvailable,
    string RollbackReason);

/// <summary>Complete, read-only diagnosis of one assembly and its D-026/D-027 side-car.</summary>
public sealed record BridgeSyncDiagnosticsReport(
    DateTimeOffset TimestampUtc,
    string AssemblyPath,
    string StatePath,
    string? SchemaVersion,
    BridgeSyncHealthStatus OverallStatus,
    string? ConfirmedSyncId,
    string? ConfirmedPackageId,
    IReadOnlyList<BridgeSyncComponentDiagnostic> Components,
    BridgeSyncHistoryDiagnostics History,
    BridgeSyncRecoveryCapabilities Recovery,
    IReadOnlyList<BridgeSyncDiagnosticMessage> BlockingReasons,
    IReadOnlyList<BridgeSyncDiagnosticMessage> Warnings,
    IReadOnlyList<BridgeSyncDiagnosticMessage> Uncertainties,
    bool ActualAssemblyVerified,
    bool RepeatSyncAllowed,
    string Reason);

/// <summary>
/// Inspects the local side-car and, when a real occurrence snapshot is supplied, the live assembly
/// inventory. It never writes state, never calls CAD and never performs recovery.
/// </summary>
public sealed class BridgeSyncDiagnosticsService
{
    public BridgeSyncDiagnosticsReport Diagnose(
        string assemblyPath,
        IReadOnlyList<SolidWorksAssemblyComponentSnapshot>? actualComponents = null,
        string? baselineError = null,
        IReadOnlyList<string>? inspectionWarnings = null)
    {
        var blockers = new List<BridgeSyncDiagnosticMessage>();
        var warnings = new List<BridgeSyncDiagnosticMessage>();
        var uncertainties = new List<BridgeSyncDiagnosticMessage>();
        var statePath = string.Empty;
        string? schemaVersion = null;
        var path = ResolveAssemblyPath(assemblyPath, out var pathError);
        if (path is null)
        {
            blockers.Add(Block("EMB-DIAG-001", pathError, "assembly"));
            return Build(
                assemblyPath,
                statePath,
                schemaVersion,
                blockers,
                warnings,
                uncertainties,
                null,
                null,
                null,
                false,
                false,
                "The assembly path is not usable.");
        }

        statePath = BridgeAssemblyState.SidePathFor(path);
        schemaVersion = TryReadSchemaVersion(statePath);
        var state = BridgeAssemblyStateStore.TryLoad(statePath, out var stateError);
        if (state is null)
        {
            var code = stateError.Contains("schema or version", StringComparison.OrdinalIgnoreCase)
                ? "EMB-DIAG-003"
                : stateError.Contains("missing", StringComparison.OrdinalIgnoreCase)
                    ? "EMB-DIAG-001"
                    : "EMB-DIAG-002";
            blockers.Add(Block(code, stateError, statePath));
            return Build(
                path,
                statePath,
                schemaVersion,
                blockers,
                warnings,
                uncertainties,
                null,
                null,
                null,
                false,
                false,
                stateError);
        }

        if (!string.Equals(state.AssemblyFileName, Path.GetFileName(path), StringComparison.OrdinalIgnoreCase))
        {
            blockers.Add(Block(
                "EMB-DIAG-004",
                "The state file belongs to a different assembly.",
                statePath));
        }

        foreach (var warning in inspectionWarnings ?? Array.Empty<string>())
            warnings.Add(new BridgeSyncDiagnosticMessage("EMB-DIAG-010", "Warning", warning, path));

        if (!string.IsNullOrWhiteSpace(baselineError))
        {
            uncertainties.Add(new BridgeSyncDiagnosticMessage(
                "EMB-DIAG-012",
                "Uncertain",
                baselineError,
                "documents"));
        }
        else if (actualComponents is null)
        {
            uncertainties.Add(new BridgeSyncDiagnosticMessage(
                "EMB-DIAG-011",
                "Uncertain",
                "Actual assembly inventory was not supplied; live ownership could not be confirmed.",
                path));
        }

        var history = state.History;
        var duplicateIds = history
            .GroupBy(item => item.SyncId, StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToArray();
        foreach (var id in duplicateIds)
        {
            blockers.Add(Block(
                "EMB-DIAG-005",
                "The synchronization history contains a duplicate sync id: " + id,
                statePath));
        }

        var byId = new Dictionary<string, BridgeSyncHistoryEntry>(StringComparer.Ordinal);
        foreach (var entry in history)
            byId.TryAdd(entry.SyncId, entry);

        BridgeSyncHistoryEntry? confirmed = null;
        if (state.ConfirmedSyncId is not null)
        {
            if (!byId.TryGetValue(state.ConfirmedSyncId, out confirmed) || confirmed is null)
            {
                blockers.Add(Block(
                    "EMB-DIAG-005",
                    "confirmedSyncId does not reference a history entry: " + state.ConfirmedSyncId,
                    statePath));
            }
            else if (confirmed.Status != BridgeSyncStatus.Verified || !confirmed.Verified)
            {
                blockers.Add(Block(
                    "EMB-DIAG-005",
                    "confirmedSyncId does not reference a verified synchronization: " + state.ConfirmedSyncId,
                    statePath));
            }
            else if (confirmed.After is null)
            {
                blockers.Add(Block(
                    "EMB-DIAG-007",
                    "The confirmed synchronization has no confirmed inventory: " + state.ConfirmedSyncId,
                    statePath));
            }
        }
        else
        {
            confirmed = FindLastConfirmed(state);
            if (confirmed is null)
            {
                blockers.Add(Block(
                    "EMB-DIAG-005",
                    "No confirmed synchronization is recorded in the side-car.",
                    statePath));
            }
        }

        if (confirmed is not null
            && state.ConfirmedPackageId is not null
            && confirmed.PackageId is not null
            && !string.Equals(
                state.ConfirmedPackageId.Value.ToString("D"),
                confirmed.PackageId,
                StringComparison.OrdinalIgnoreCase))
        {
            blockers.Add(Block(
                "EMB-DIAG-005",
                "confirmedPackageId does not match the confirmed synchronization.",
                statePath));
        }

        foreach (var entry in history.Where(item => item.Status == BridgeSyncStatus.Verified
                                                    && item.After is null))
        {
            warnings.Add(new BridgeSyncDiagnosticMessage(
                "EMB-DIAG-007",
                "Warning",
                "A verified synchronization has no inventory snapshot: " + entry.SyncId,
                statePath));
        }

        var incomplete = BridgeSyncHistory.FindIncomplete(state);
        var hasActive = !string.IsNullOrWhiteSpace(state.ActiveSyncId);
        if (hasActive && incomplete is null)
        {
            blockers.Add(Block(
                "EMB-DIAG-005",
                "Active synchronization has no unfinished journal entry: " + state.ActiveSyncId,
                statePath));
        }

        if (incomplete is not null)
        {
            blockers.Add(Block(
                "EMB-DIAG-006",
                "Unfinished synchronization " + incomplete.SyncId +
                " must be retried or rejected first.",
                statePath));
        }

        var recorded = BridgeSyncInventory.Of(state);
        var confirmedInventory = confirmed?.After;
        var changeCount = 0;
        var conflicts = 0;
        var unresolved = 0;
        if (confirmedInventory is not null)
        {
            foreach (var change in BridgeSyncChangeDetector.Detect(confirmedInventory, recorded))
            {
                if (change.Category == BridgeSyncChangeCategory.Preserved)
                    continue;

                var staleOnly = (change.After?.Status == BridgeAssemblyEntityStatus.Stale
                                 || change.Before?.Status == BridgeAssemblyEntityStatus.Stale)
                                && change.Category is BridgeSyncChangeCategory.Added
                                    or BridgeSyncChangeCategory.Removed;
                if (staleOnly)
                {
                    warnings.Add(new BridgeSyncDiagnosticMessage(
                        "EMB-DIAG-010",
                        "Warning",
                        "A stale bridge-owned occurrence differs from the confirmed inventory: " +
                        change.Key + ". " + change.Reason,
                        statePath));
                    continue;
                }

                changeCount++;
                if (change.Category == BridgeSyncChangeCategory.Conflict)
                    conflicts++;
                if (change.Category == BridgeSyncChangeCategory.IdentityUnresolved)
                    unresolved++;

                blockers.Add(new BridgeSyncDiagnosticMessage(
                    "EMB-DIAG-007",
                    "Error",
                    "The current inventory differs from the confirmed inventory: " +
                    change.Category + " " + change.Key + ". " + change.Reason,
                    statePath));
            }
        }

        foreach (var change in BridgeSyncChangeDetector.Detect(recorded, recorded))
        {
            if (change.Category != BridgeSyncChangeCategory.Conflict
                && change.Category != BridgeSyncChangeCategory.IdentityUnresolved)
            {
                continue;
            }

            if (change.Category == BridgeSyncChangeCategory.Conflict)
                conflicts++;
            else
                unresolved++;

            blockers.Add(new BridgeSyncDiagnosticMessage(
                "EMB-DIAG-008",
                "Error",
                change.Reason,
                change.Key));
        }

        var components = BuildComponents(state, confirmedInventory, actualComponents, incomplete is not null);
        AddActualInventoryFindings(state, actualComponents, blockers, warnings);

        var summary = BridgeSyncHistory.Summarize(state, 0, conflicts);
        var historyIssues = blockers
            .Where(item => item.Code is "EMB-DIAG-005" or "EMB-DIAG-006" or "EMB-DIAG-007" or "EMB-DIAG-008")
            .Select(item => item.Message)
            .ToArray();
        var historyDiagnostics = new BridgeSyncHistoryDiagnostics(
            state.ConfirmedSyncId ?? confirmed?.SyncId,
            state.ConfirmedPackageId?.ToString("D") ?? confirmed?.PackageId,
            state.ActiveSyncId,
            incomplete is not null || hasActive,
            confirmed is not null && confirmed.Status == BridgeSyncStatus.Verified && confirmed.Verified,
            changeCount == 0 ? summary.NewChanges : changeCount,
            conflicts,
            unresolved,
            historyIssues);

        var recovery = BuildRecovery(state, incomplete, byId);
        var actualVerified = actualComponents is not null
                             && baselineError is null
                             && blockers.All(item => item.Code != "EMB-DIAG-009");
        var repeatAllowed = blockers.Count == 0
                            && uncertainties.Count == 0
                            && state.ConfirmedSyncId is not null
                            && confirmed is not null;

        var reason = blockers.Count > 0
            ? blockers[0].Message
            : uncertainties.Count > 0
                ? uncertainties[0].Message
                : warnings.Count > 0
                    ? warnings[0].Message
                    : "The confirmed state and the inspected assembly inventory agree.";

        return Build(
            path,
            statePath,
            schemaVersion,
            blockers,
            warnings,
            uncertainties,
            historyDiagnostics,
            recovery,
            components,
            actualVerified,
            repeatAllowed,
            reason);
    }

    private static BridgeSyncDiagnosticsReport Build(
        string assemblyPath,
        string statePath,
        string? schemaVersion,
        IReadOnlyList<BridgeSyncDiagnosticMessage> blockers,
        IReadOnlyList<BridgeSyncDiagnosticMessage> warnings,
        IReadOnlyList<BridgeSyncDiagnosticMessage> uncertainties,
        BridgeSyncHistoryDiagnostics? history,
        BridgeSyncRecoveryCapabilities? recovery,
        IReadOnlyList<BridgeSyncComponentDiagnostic>? components,
        bool actualVerified,
        bool repeatAllowed,
        string reason)
    {
        var status = blockers.Count > 0
            ? BridgeSyncHealthStatus.Blocked
            : uncertainties.Count > 0
                ? BridgeSyncHealthStatus.Uncertain
                : warnings.Count > 0
                    ? BridgeSyncHealthStatus.Warning
                    : BridgeSyncHealthStatus.Healthy;
        return new BridgeSyncDiagnosticsReport(
            DateTimeOffset.UtcNow,
            assemblyPath,
            statePath,
            schemaVersion,
            status,
            history?.ConfirmedSyncId,
            history?.ConfirmedPackageId,
            components ?? Array.Empty<BridgeSyncComponentDiagnostic>(),
            history ?? new BridgeSyncHistoryDiagnostics(
                null, null, null, false, false, 0, 0, 0, Array.Empty<string>()),
            recovery ?? new BridgeSyncRecoveryCapabilities(
                false,
                false,
                "The side-car could not be read.",
                false,
                "The side-car could not be read.",
                false,
                "The side-car could not be read."),
            blockers,
            warnings,
            uncertainties,
            actualVerified,
            repeatAllowed,
            reason);
    }

    private static BridgeSyncRecoveryCapabilities BuildRecovery(
        BridgeAssemblyState state,
        BridgeSyncHistoryEntry? incomplete,
        IReadOnlyDictionary<string, BridgeSyncHistoryEntry> byId)
    {
        var retryReason = incomplete is not null
            ? "The unfinished synchronization can be retried with its matching package."
            : state.ActiveSyncId is not null
                ? "Active synchronization has no unfinished journal entry: " + state.ActiveSyncId
                : "No unfinished synchronization is active.";
        var rejectReason = incomplete is not null
            ? "The unfinished synchronization can be rejected without changing confirmed history."
            : "No unfinished synchronization is active.";
        var (candidate, rollbackReason) = FindRollbackCandidate(state, incomplete, byId);
        return new BridgeSyncRecoveryCapabilities(
            incomplete is not null,
            incomplete is not null,
            retryReason,
            incomplete is not null,
            rejectReason,
            candidate is not null,
            rollbackReason);
    }

    private static (BridgeSyncHistoryEntry? Candidate, string Reason) FindRollbackCandidate(
        BridgeAssemblyState state,
        BridgeSyncHistoryEntry? incomplete,
        IReadOnlyDictionary<string, BridgeSyncHistoryEntry> byId)
    {
        if (incomplete is not null)
            return (null, "Unfinished synchronization " + incomplete.SyncId + " must be retried or rejected first.");

        var confirmedId = state.ConfirmedSyncId;
        if (confirmedId is null || !byId.TryGetValue(confirmedId, out var confirmed))
            return (null, "No confirmed synchronization is available as a rollback source.");

        var visited = new HashSet<string>(StringComparer.Ordinal);
        var parentId = confirmed.PreviousConfirmedSyncId;
        while (!string.IsNullOrWhiteSpace(parentId) && visited.Add(parentId))
        {
            if (byId.TryGetValue(parentId, out var parent)
                && parent.Status == BridgeSyncStatus.Verified
                && parent.Verified
                && parent.After is not null)
            {
                return (parent, "Target " + parent.SyncId +
                    " requires a package whose inventory matches its confirmed inventory.");
            }

            parentId = parent?.PreviousConfirmedSyncId;
        }

        return (null, "No earlier confirmed synchronization is available.");
    }

    private static IReadOnlyList<BridgeSyncComponentDiagnostic> BuildComponents(
        BridgeAssemblyState state,
        BridgeSyncInventory? confirmedInventory,
        IReadOnlyList<SolidWorksAssemblyComponentSnapshot>? actualComponents,
        bool hasUnfinished)
    {
        var result = new List<BridgeSyncComponentDiagnostic>();
        var confirmedByKey = new Dictionary<string, BridgeAssemblyEntity>(StringComparer.Ordinal);
        if (confirmedInventory is not null)
        {
            foreach (var entity in confirmedInventory.Entities)
                confirmedByKey.TryAdd(SolidWorksAssemblySyncPlanner.BuildKey(entity.ComponentId, entity.BodyOrdinal), entity);
        }

        var identityByKey = IdentityByKey(state);
        var actualById = new Dictionary<int, SolidWorksAssemblyComponentSnapshot>();
        var actualByName = new Dictionary<string, SolidWorksAssemblyComponentSnapshot>(StringComparer.Ordinal);
        if (actualComponents is not null)
        {
            foreach (var component in actualComponents)
            {
                if (component.SolidWorksComponentId > 0)
                    actualById.TryAdd(component.SolidWorksComponentId, component);
                actualByName.TryAdd(component.OccurrenceName, component);
            }
        }

        foreach (var entity in state.Entities)
        {
            var key = SolidWorksAssemblySyncPlanner.BuildKey(entity.ComponentId, entity.BodyOrdinal);
            var reasons = new List<string>();
            var packageState = confirmedByKey.ContainsKey(key) ? "confirmed" : "not-confirmed";
            if (!confirmedByKey.ContainsKey(key))
                reasons.Add("The current identity is not part of the confirmed inventory.");

            var ownership = identityByKey.TryGetValue(key, out var identity)
                            && identity.SolidWorksComponentId > 0
                ? entity.Status == BridgeAssemblyEntityStatus.Stale ? "stale bridge-owned" : "bridge-owned"
                : IsDeterministicName(entity)
                    ? entity.Status == BridgeAssemblyEntityStatus.Stale ? "stale bridge-owned" : "bridge-owned"
                    : "unproven";
            if (ownership == "unproven")
                reasons.Add("The occurrence has no persistent identity mapping (GetID).");

            string assemblyState;
            var hasChanges = false;
            if (actualComponents is null)
            {
                assemblyState = "unverified";
            }
            else
            {
                var actual = FindActual(entity, identity, actualById, actualByName);
                if (actual is null)
                {
                    assemblyState = "missing";
                    hasChanges = true;
                    reasons.Add("The bridge-owned occurrence is missing from the assembly.");
                }
                else
                {
                    var partMatches = string.Equals(
                        actual.NativePartFileName,
                        entity.NativePartFileName,
                        StringComparison.OrdinalIgnoreCase);
                    var transformMatches = SolidWorksAssemblySyncPlanner.TransformMatches(
                        entity.AppliedTransform,
                        actual.Transform);
                    var suppressed = actual.Suppressed;
                    assemblyState = partMatches && transformMatches && !suppressed ? "verified" : "changed";
                    hasChanges = !partMatches || !transformMatches || suppressed;
                    if (!partMatches)
                        reasons.Add("The assembly occurrence references a different part than the recorded state.");
                    if (!transformMatches)
                        reasons.Add("The assembly occurrence placement differs from the recorded state.");
                    if (suppressed)
                        reasons.Add("The assembly occurrence is suppressed.");
                }
            }

            var canUpdate = ownership != "unproven"
                            && assemblyState != "missing"
                            && assemblyState != "changed"
                            && confirmedByKey.ContainsKey(key)
                            && !hasUnfinished;
            result.Add(new BridgeSyncComponentDiagnostic(
                entity.ComponentId,
                entity.BodyOrdinal,
                packageState,
                assemblyState,
                ownership,
                hasChanges,
                canUpdate,
                reasons));
        }

        if (actualComponents is null)
            return result;

        var recordedIds = identityByKey.Values
            .Select(item => item.SolidWorksComponentId)
            .ToHashSet();
        var recordedNames = new HashSet<string>(
            state.Entities.Select(item => item.OccurrenceName)
                .Concat(state.Board is null ? Array.Empty<string>() : new[] { state.Board.OccurrenceName }),
            StringComparer.Ordinal);
        var hasIdentityMap = state.Identities.Count > 0;
        foreach (var component in actualComponents)
        {
            if (hasIdentityMap)
            {
                if (component.SolidWorksComponentId > 0 && recordedIds.Contains(component.SolidWorksComponentId))
                    continue;
            }
            else if (recordedNames.Contains(component.OccurrenceName))
            {
                continue;
            }

            var bridgeNamed = IsBridgeOwnedName(component.OccurrenceName);
            result.Add(new BridgeSyncComponentDiagnostic(
                null,
                null,
                "absent",
                bridgeNamed ? "unrecorded bridge-owned" : "user-owned occurrence",
                "unproven",
                true,
                false,
                new[]
                {
                    bridgeNamed
                        ? "The assembly contains an unrecorded bridge-owned occurrence."
                        : "The assembly contains an occurrence whose Bridge ownership is not proven; no mutation was applied.",
                }));
        }

        return result;
    }

    private static Dictionary<string, BridgeOccurrenceIdentity> IdentityByKey(BridgeAssemblyState state) =>
        state.Identities
            .GroupBy(
                item => SolidWorksAssemblySyncPlanner.BuildKey(item.BridgeComponentId, item.BodyOrdinal),
                StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);

    private static SolidWorksAssemblyComponentSnapshot? FindActual(
        BridgeAssemblyEntity entity,
        BridgeOccurrenceIdentity? identity,
        IReadOnlyDictionary<int, SolidWorksAssemblyComponentSnapshot> byId,
        IReadOnlyDictionary<string, SolidWorksAssemblyComponentSnapshot> byName)
    {
        if (identity is not null)
        {
            return identity.SolidWorksComponentId > 0
                   && byId.TryGetValue(identity.SolidWorksComponentId, out var byIdMatch)
                ? byIdMatch
                : null;
        }
        byName.TryGetValue(entity.OccurrenceName, out var byNameMatch);
        return byNameMatch;
    }

    private static SolidWorksAssemblyComponentSnapshot? FindBoard(
        BridgeAssemblyBoardEntity board,
        BridgeOccurrenceIdentity? identity,
        IReadOnlyDictionary<int, SolidWorksAssemblyComponentSnapshot> byId,
        IReadOnlyDictionary<string, SolidWorksAssemblyComponentSnapshot> byName)
    {
        if (identity is not null)
        {
            return identity.SolidWorksComponentId > 0
                   && byId.TryGetValue(identity.SolidWorksComponentId, out var byIdMatch)
                ? byIdMatch
                : null;
        }
        byName.TryGetValue(board.OccurrenceName, out var byNameMatch);
        return byNameMatch;
    }

    private static bool IsDeterministicName(BridgeAssemblyEntity entity) =>
        string.Equals(
            entity.OccurrenceName,
            SolidWorksAssemblySyncPlanner.BuildOccurrenceName(entity.ComponentId, entity.BodyOrdinal),
            StringComparison.Ordinal);

    private static void AddActualInventoryFindings(
        BridgeAssemblyState state,
        IReadOnlyList<SolidWorksAssemblyComponentSnapshot>? actualComponents,
        List<BridgeSyncDiagnosticMessage> blockers,
        List<BridgeSyncDiagnosticMessage> warnings)
    {
        if (actualComponents is null)
            return;

        var byName = new Dictionary<string, SolidWorksAssemblyComponentSnapshot>(StringComparer.Ordinal);
        var byId = new Dictionary<int, SolidWorksAssemblyComponentSnapshot>();
        foreach (var component in actualComponents)
        {
            if (!byName.TryAdd(component.OccurrenceName, component))
            {
                // Display names are not identity; duplicate names are a UI warning, not a sync blocker.
                warnings.Add(new BridgeSyncDiagnosticMessage(
                    "EMB-DIAG-010",
                    "Warning",
                    "Duplicated occurrence display name in the assembly: " + component.OccurrenceName,
                    "assembly"));
            }
            if (component.SolidWorksComponentId > 0)
                byId.TryAdd(component.SolidWorksComponentId, component);
        }

        AddIdentityFindings(state, actualComponents, blockers);

        var identityByKey = IdentityByKey(state);
        var hasIdentityMap = state.Identities.Count > 0;
        foreach (var entity in state.Entities)
        {
            identityByKey.TryGetValue(
                SolidWorksAssemblySyncPlanner.BuildKey(entity.ComponentId, entity.BodyOrdinal),
                out var identity);
            var component = FindActual(entity, identity, byId, byName);
            if (component is null)
            {
                blockers.Add(Block(
                    "EMB-DIAG-009",
                    "A bridge-owned occurrence is missing from the assembly: " + entity.Designator,
                    entity.Designator));
                continue;
            }

            if (!string.Equals(
                    component.NativePartFileName,
                    entity.NativePartFileName,
                    StringComparison.OrdinalIgnoreCase))
            {
                blockers.Add(Block(
                    "EMB-DIAG-009",
                    "The assembly occurrence references a different part than the recorded state: " +
                    entity.Designator,
                    entity.Designator));
            }

            if (!SolidWorksAssemblySyncPlanner.TransformMatches(
                    entity.AppliedTransform,
                    component.Transform))
            {
                blockers.Add(Block(
                    "EMB-DIAG-009",
                    "The assembly occurrence placement differs from the recorded state: " +
                    entity.Designator,
                    entity.Designator));
            }

            if (component.Suppressed)
            {
                blockers.Add(Block(
                    "EMB-DIAG-009",
                    "A bridge-owned occurrence is suppressed: " + entity.Designator,
                    entity.Designator));
            }

            if (hasIdentityMap && !IsDeterministicName(entity))
            {
                warnings.Add(new BridgeSyncDiagnosticMessage(
                    "EMB-DIAG-010",
                    "Warning",
                    "The occurrence display name differs from the deterministic Bridge name; " +
                    "identity is GetID-based: " + entity.OccurrenceName,
                    entity.OccurrenceName));
            }

            if (entity.Status == BridgeAssemblyEntityStatus.Stale)
            {
                warnings.Add(new BridgeSyncDiagnosticMessage(
                    "EMB-DIAG-010",
                    "Warning",
                    "A stale bridge-owned occurrence is still present in the assembly: " +
                    entity.Designator,
                    entity.Designator));
            }
        }

        var recordedIds = identityByKey.Values
            .Select(item => item.SolidWorksComponentId)
            .ToHashSet();
        var recordedNames = new HashSet<string>(
            state.Entities.Select(item => item.OccurrenceName)
                .Concat(state.Board is null ? Array.Empty<string>() : new[] { state.Board.OccurrenceName }),
            StringComparer.Ordinal);
        foreach (var component in actualComponents)
        {
            if (hasIdentityMap)
            {
                if (component.SolidWorksComponentId > 0 && recordedIds.Contains(component.SolidWorksComponentId))
                    continue;
            }
            else if (recordedNames.Contains(component.OccurrenceName))
            {
                continue;
            }

            var message = IsBridgeOwnedName(component.OccurrenceName)
                ? "The assembly contains an unrecorded bridge-owned occurrence: " + component.OccurrenceName
                : "The assembly contains an occurrence whose Bridge ownership is not proven: " +
                  component.OccurrenceName;
            blockers.Add(Block("EMB-DIAG-009", message, component.OccurrenceName));
        }

        if (state.Board is not null)
        {
            var boardIdentity = state.Identities.FirstOrDefault(item =>
                string.Equals(item.BridgeComponentId, "board", StringComparison.Ordinal));
            var board = FindBoard(state.Board, boardIdentity, byId, byName);
            if (board is null)
            {
                blockers.Add(Block(
                    "EMB-DIAG-009",
                    "The bridge-owned board occurrence is missing from the assembly.",
                    state.Board.OccurrenceName));
            }
            else if (!string.Equals(board.NativePartFileName, state.Board.NativePartFileName, StringComparison.OrdinalIgnoreCase)
                     || !SolidWorksAssemblySyncPlanner.TransformMatches(state.Board.AppliedTransform, board.Transform)
                     || !board.IsFixed)
            {
                blockers.Add(Block(
                    "EMB-DIAG-009",
                    "The board occurrence does not match the recorded part, placement or fixed state.",
                    state.Board.OccurrenceName));
            }
        }
    }

    private static void AddIdentityFindings(
        BridgeAssemblyState state,
        IReadOnlyList<SolidWorksAssemblyComponentSnapshot> actualComponents,
        List<BridgeSyncDiagnosticMessage> blockers)
    {
        if (state.Identities.Count == 0)
            return;

        var catalog = new BridgeOccurrenceIdentityCatalog(
            BridgeOccurrenceIdentityCatalog.SchemaName,
            state.IdentitySchemaVersion,
            state.Identities);
        foreach (var error in catalog.Validate())
        {
            blockers.Add(Block("EMB-DIAG-013", error, "identity"));
        }

        var actualIds = actualComponents
            .Where(item => item.SolidWorksComponentId > 0)
            .Select(item => item.SolidWorksComponentId)
            .ToArray();
        if (actualIds.Length != actualComponents.Count)
        {
            blockers.Add(Block(
                "EMB-DIAG-013",
                "At least one assembly occurrence has no SOLIDWORKS component ID.",
                "assembly"));
        }

        var reconciliation = catalog.Reconcile(actualIds);
        foreach (var componentId in reconciliation.DuplicateComponentIds)
        {
            blockers.Add(Block(
                "EMB-DIAG-013",
                "The assembly contains a duplicated SOLIDWORKS component ID: " + componentId + ".",
                componentId.ToString(CultureInfo.InvariantCulture)));
        }

        foreach (var componentId in reconciliation.MissingComponentIds)
        {
            blockers.Add(Block(
                "EMB-DIAG-013",
                "A recorded bridge-owned occurrence is missing from the assembly (component ID " +
                componentId + ").",
                componentId.ToString(CultureInfo.InvariantCulture)));
        }

        foreach (var componentId in reconciliation.UnknownComponentIds)
        {
            blockers.Add(Block(
                "EMB-DIAG-013",
                "The assembly contains an occurrence whose SOLIDWORKS component ID is not recorded " +
                "in the bridge identity map: " + componentId + ".",
                componentId.ToString(CultureInfo.InvariantCulture)));
        }

        var identityByKey = IdentityByKey(state);
        foreach (var entity in state.Entities)
        {
            var key = SolidWorksAssemblySyncPlanner.BuildKey(entity.ComponentId, entity.BodyOrdinal);
            if (!identityByKey.TryGetValue(key, out var identity))
            {
                blockers.Add(Block(
                    "EMB-DIAG-013",
                    "A bridge-owned occurrence has no persistent identity mapping: " + entity.Designator,
                    entity.Designator));
                continue;
            }

            if (!string.Equals(identity.PartFileName, entity.NativePartFileName, StringComparison.OrdinalIgnoreCase))
            {
                blockers.Add(Block(
                    "EMB-DIAG-013",
                    "The identity part mapping differs from the recorded part: " + entity.Designator,
                    entity.Designator));
            }
        }

        if (state.Board is not null
            && !state.Identities.Any(item =>
                string.Equals(item.BridgeComponentId, "board", StringComparison.Ordinal)))
        {
            blockers.Add(Block(
                "EMB-DIAG-013",
                "The board occurrence has no persistent identity mapping.",
                "board"));
        }
    }

    private static bool IsBridgeOwnedName(string occurrenceName) =>
        string.Equals(
            occurrenceName,
            SolidWorksPlacedAssemblyService.BoardOccurrenceName,
            StringComparison.Ordinal)
        || occurrenceName.StartsWith("BRIDGE-", StringComparison.Ordinal);

    private static BridgeSyncHistoryEntry? FindLastConfirmed(BridgeAssemblyState state) =>
        state.History
            .Where(item => item.Status == BridgeSyncStatus.Verified && item.Verified && item.After is not null)
            .MaxBy(item => item.TimestampUtc);

    private static BridgeSyncDiagnosticMessage Block(string code, string? message, string? subject) =>
        new(code, "Error", message ?? "The operation was blocked.", subject);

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

    private static string? TryReadSchemaVersion(string statePath)
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(statePath));
            return document.RootElement.TryGetProperty("schemaVersion", out var version)
                   && version.ValueKind == JsonValueKind.String
                ? version.GetString()
                : null;
        }
        catch
        {
            return null;
        }
    }
}
