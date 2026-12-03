using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using EcadMcadBridge.Core.Placement;
using EcadMcadBridge.SolidWorks.Importing;
using EcadMcadBridge.SolidWorks.Placement;

namespace EcadMcadBridge.SolidWorks.Assemblies;

/// <summary>Action computed for one package body or one previously owned occurrence.</summary>
public enum SolidWorksSyncAction
{
    Preserve,
    Reactivate,
    ReplaceGeometry,
    Add,
    MarkStale,
    Conflict,
}

/// <summary>Read-only view of one component occurrence in an open assembly.</summary>
public sealed record SolidWorksAssemblyComponentSnapshot(
    string OccurrenceName,
    string NativePartFileName,
    Matrix4x4D Transform,
    bool IsFixed,
    bool Suppressed = false,
    int SolidWorksComponentId = 0);

/// <summary>One deterministic repeat-import decision.</summary>
public sealed record SolidWorksSyncDecision(
    string Key,
    string ComponentId,
    int BodyOrdinal,
    string Designator,
    SolidWorksSyncAction Action,
    string OccurrenceName,
    string CurrentPartFileName,
    string RequestedPartFileName,
    string Reason);

/// <summary>
/// Deterministic, side-effect-free plan for repeat import into a Bridge-created assembly.
/// </summary>
public sealed record SolidWorksSyncPlan(
    IReadOnlyList<SolidWorksSyncDecision> Decisions,
    IReadOnlyList<SolidWorksDiagnostic> Diagnostics,
    int Updated,
    int Added,
    int MarkedStale,
    int Skipped,
    int Conflicts)
{
    public bool CanApply => Conflicts == 0
        && Diagnostics.All(item => item.Severity != SolidWorksDiagnosticSeverity.Error);

    public string Status => Conflicts > 0
        ? "conflict"
        : MarkedStale > 0
            ? "completed_with_stale"
            : "ok";
}

/// <summary>
/// Matches a validated package placement inventory against the persisted Bridge ownership state
/// and the current assembly. Matching uses only ComponentId + BodyOrdinal, the per-package join
/// key proven for the current Top-only workflow. Native part names are geometry versions, never
/// identity. Ambiguous or user-modified state is refused before any CAD mutation.
/// </summary>
public static class SolidWorksAssemblySyncPlanner
{
    /// <summary>Plan semantics version recorded in previews and checked before applying them.</summary>
    public const string PlannerVersion = "1.0.0";

    public const double TransformToleranceMm = 0.001;
    public const double RotationTolerance = 1e-8;

    public static string BuildKey(string componentId, int bodyOrdinal) =>
        componentId + "\u001f" + bodyOrdinal.ToString(CultureInfo.InvariantCulture);

    public static string BuildOccurrenceName(string componentId, int bodyOrdinal)
    {
        var bytes = Encoding.UTF8.GetBytes(BuildKey(componentId, bodyOrdinal));
        var digest = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        return "BRIDGE-" + digest[..16];
    }

    public static string PartFileName(string path) =>
        string.IsNullOrWhiteSpace(path) ? string.Empty : Path.GetFileName(path);

    public static SolidWorksSyncPlan Build(
        IReadOnlyList<SolidWorksPlacedOccurrence> requested,
        BridgeAssemblyState state,
        IReadOnlyList<SolidWorksAssemblyComponentSnapshot> actual,
        string assemblyFileName)
    {
        ArgumentNullException.ThrowIfNull(requested);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(actual);

        var diagnostics = new List<SolidWorksDiagnostic>();
        var decisions = new List<SolidWorksSyncDecision>();

        if (!string.Equals(state.AssemblyFileName, Path.GetFileName(assemblyFileName), StringComparison.OrdinalIgnoreCase))
            diagnostics.Add(Error("SW-SYNC-002", assemblyFileName, "The state file belongs to a different assembly."));

        var byRequestKey = new Dictionary<string, SolidWorksPlacedOccurrence>(StringComparer.Ordinal);
        foreach (var item in requested)
        {
            var key = BuildKey(item.ComponentId, item.BodyOrdinal);
            if (!byRequestKey.TryAdd(key, item))
                diagnostics.Add(Error("SW-SYNC-003", key, "Duplicate component/body ordinal in the package."));
        }

        var hasIdentityMap = state.Identities.Count > 0;
        var identityByKey = state.Identities
            .GroupBy(item => BuildKey(item.BridgeComponentId, item.BodyOrdinal), StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);

        var byStateKey = new Dictionary<string, BridgeAssemblyEntity>(StringComparer.Ordinal);
        var byStateOccurrence = new Dictionary<string, BridgeAssemblyEntity>(StringComparer.Ordinal);
        foreach (var entity in state.Entities)
        {
            var key = BuildKey(entity.ComponentId, entity.BodyOrdinal);
            if (!byStateKey.TryAdd(key, entity))
                diagnostics.Add(Error("SW-SYNC-004", key, "Duplicate component/body ordinal in the bridge state."));
            if (!byStateOccurrence.TryAdd(entity.OccurrenceName, entity) && !hasIdentityMap)
                diagnostics.Add(Error("SW-SYNC-005", entity.OccurrenceName, "Duplicate occurrence name in the bridge state."));
            if (hasIdentityMap)
            {
                if (!identityByKey.TryGetValue(key, out var identity) || identity.SolidWorksComponentId <= 0)
                {
                    diagnostics.Add(Error(
                        "SW-SYNC-017",
                        entity.OccurrenceName,
                        "The bridge state has no persistent identity mapping for this occurrence."));
                }
            }
            else if (!string.Equals(
                         entity.OccurrenceName,
                         BuildOccurrenceName(entity.ComponentId, entity.BodyOrdinal),
                         StringComparison.Ordinal))
            {
                diagnostics.Add(Error(
                    "SW-SYNC-017",
                    entity.OccurrenceName,
                    "The bridge state occurrence name is not the deterministic Bridge-owned name for its key."));
            }
        }

        if (state.Board is not null && byStateOccurrence.ContainsKey(state.Board.OccurrenceName))
            diagnostics.Add(Error(
                "SW-SYNC-005",
                state.Board.OccurrenceName,
                "The bridge state reuses the board occurrence name for a component."));

        var byActualName = new Dictionary<string, SolidWorksAssemblyComponentSnapshot>(StringComparer.Ordinal);
        var actualById = new Dictionary<int, SolidWorksAssemblyComponentSnapshot>();
        foreach (var component in actual)
        {
            if (!byActualName.TryAdd(component.OccurrenceName, component) && !hasIdentityMap)
                diagnostics.Add(Error("SW-SYNC-006", component.OccurrenceName, "Duplicate occurrence name in the assembly."));
            if (component.SolidWorksComponentId > 0)
                actualById.TryAdd(component.SolidWorksComponentId, component);
        }

        if (diagnostics.Any(item => item.Severity == SolidWorksDiagnosticSeverity.Error))
            return Blocked(decisions, diagnostics);

        var confirmed = new Dictionary<string, SolidWorksAssemblyComponentSnapshot>(StringComparer.Ordinal);
        foreach (var entity in state.Entities)
        {
            var key = BuildKey(entity.ComponentId, entity.BodyOrdinal);
            SolidWorksAssemblyComponentSnapshot? component = null;
            if (hasIdentityMap)
            {
                if (identityByKey.TryGetValue(key, out var identity) && identity.SolidWorksComponentId > 0)
                    actualById.TryGetValue(identity.SolidWorksComponentId, out component);
            }
            else
            {
                byActualName.TryGetValue(entity.OccurrenceName, out component);
            }

            if (component is null)
            {
                diagnostics.Add(Error(
                    "SW-SYNC-007",
                    entity.OccurrenceName,
                    "A bridge-owned occurrence is missing from the assembly."));
                continue;
            }

            if (!string.Equals(PartFileName(component.NativePartFileName), entity.NativePartFileName, StringComparison.OrdinalIgnoreCase))
            {
                diagnostics.Add(Error(
                    "SW-SYNC-008",
                    entity.OccurrenceName,
                    "The bridge-owned occurrence references a different part than the recorded state."));
                continue;
            }

            if (!TransformMatches(entity.AppliedTransform, component.Transform))
            {
                diagnostics.Add(Error(
                    "SW-SYNC-009",
                    entity.OccurrenceName,
                    "The bridge-owned occurrence placement differs from the recorded state."));
                continue;
            }

            confirmed.Add(entity.OccurrenceName, component);
        }

        if (diagnostics.Any(item => item.Severity == SolidWorksDiagnosticSeverity.Error))
            return Blocked(decisions, diagnostics);

        var knownOccurrences = new HashSet<string>(
            state.Entities.Select(item => item.OccurrenceName),
            StringComparer.Ordinal);
        if (state.Board is not null)
            knownOccurrences.Add(state.Board.OccurrenceName);
        var recordedIds = new HashSet<int>(state.Identities.Select(item => item.SolidWorksComponentId));
        foreach (var component in actual)
        {
            if (hasIdentityMap)
            {
                if (component.SolidWorksComponentId > 0 && recordedIds.Contains(component.SolidWorksComponentId))
                    continue;
            }
            else if (knownOccurrences.Contains(component.OccurrenceName))
            {
                continue;
            }

            diagnostics.Add(Error(
                "SW-SYNC-149",
                component.OccurrenceName,
                "The assembly contains an occurrence whose Bridge ownership is not proven; no mutation was applied."));
        }

        if (diagnostics.Any(item => item.Severity == SolidWorksDiagnosticSeverity.Error))
            return Blocked(decisions, diagnostics);

        var requestedKeys = new HashSet<string>(byRequestKey.Keys, StringComparer.Ordinal);
        var addedKeys = byRequestKey.Keys.Where(key => !byStateKey.ContainsKey(key)).ToArray();
        var removedKeys = byStateKey.Keys.Where(key => !requestedKeys.Contains(key)).ToArray();
        if (addedKeys.Length > 0 && removedKeys.Length > 0)
        {
            diagnostics.Add(Error(
                "SW-SYNC-013",
                assemblyFileName,
                "The package has both new and missing bridge-owned keys; stable identity is unproven, so no component was added or removed."));
            return Blocked(decisions, diagnostics);
        }

        foreach (var entity in state.Entities)
        {
            if (requestedKeys.Contains(BuildKey(entity.ComponentId, entity.BodyOrdinal)))
                continue;

            decisions.Add(new SolidWorksSyncDecision(
                BuildKey(entity.ComponentId, entity.BodyOrdinal),
                entity.ComponentId,
                entity.BodyOrdinal,
                entity.Designator,
                SolidWorksSyncAction.MarkStale,
                entity.OccurrenceName,
                entity.NativePartFileName,
                string.Empty,
                "The package no longer contains this bridge-owned occurrence; it is kept and marked stale."));
            diagnostics.Add(Warning(
                "SW-SYNC-010",
                entity.OccurrenceName,
                "Removed package component was kept in the assembly and marked stale."));
        }

        foreach (var item in requested)
        {
            var key = BuildKey(item.ComponentId, item.BodyOrdinal);
            var requestedPart = PartFileName(item.NativePartPath);
            if (byStateKey.TryGetValue(key, out var owned))
            {
                var occurrence = confirmed[owned.OccurrenceName];
                var designatorMatches = string.Equals(owned.Designator, item.Designator, StringComparison.Ordinal);
                if (!designatorMatches)
                {
                    diagnostics.Add(Error(
                        "SW-SYNC-014",
                        owned.OccurrenceName,
                        "The bridge ownership state does not confirm this designator; the occurrence is unchanged."));
                    decisions.Add(new SolidWorksSyncDecision(
                        key,
                        item.ComponentId,
                        item.BodyOrdinal,
                        item.Designator,
                        SolidWorksSyncAction.Conflict,
                        occurrence.OccurrenceName,
                        occurrence.NativePartFileName,
                        requestedPart,
                        "Ownership state designator differs; no mutation was applied."));
                    continue;
                }

                if (owned.Status == BridgeAssemblyEntityStatus.Stale)
                {
                    var canReactivate = string.Equals(
                            owned.NativePartFileName,
                            requestedPart,
                            StringComparison.OrdinalIgnoreCase)
                        && TransformMatches(owned.AppliedTransform, item.RequestedTransform)
                        && !occurrence.IsFixed;
                    if (!canReactivate)
                    {
                        diagnostics.Add(Error(
                            "SW-SYNC-014",
                            owned.OccurrenceName,
                            "The stale bridge-owned occurrence cannot be safely reactivated."));
                        decisions.Add(new SolidWorksSyncDecision(
                            key,
                            item.ComponentId,
                            item.BodyOrdinal,
                            item.Designator,
                            SolidWorksSyncAction.Conflict,
                            occurrence.OccurrenceName,
                            occurrence.NativePartFileName,
                            requestedPart,
                            "Stale ownership cannot be confirmed; no mutation was applied."));
                        continue;
                    }

                    decisions.Add(new SolidWorksSyncDecision(
                        key,
                        item.ComponentId,
                        item.BodyOrdinal,
                        item.Designator,
                        SolidWorksSyncAction.Reactivate,
                        occurrence.OccurrenceName,
                        requestedPart,
                        requestedPart,
                        "Stale bridge-owned occurrence matches the package and is reactivated without a new component."));
                    diagnostics.Add(Warning(
                        "SW-SYNC-146",
                        occurrence.OccurrenceName,
                        "A stale bridge-owned occurrence was reactivated instead of adding a duplicate."));
                    continue;
                }

                if (owned.Status != BridgeAssemblyEntityStatus.Active)
                {
                    diagnostics.Add(Error(
                        "SW-SYNC-014",
                        owned.OccurrenceName,
                        "The bridge ownership state does not confirm this package key; the occurrence is unchanged."));
                    decisions.Add(new SolidWorksSyncDecision(
                        key,
                        item.ComponentId,
                        item.BodyOrdinal,
                        item.Designator,
                        SolidWorksSyncAction.Conflict,
                        occurrence.OccurrenceName,
                        occurrence.NativePartFileName,
                        requestedPart,
                        "Ownership state is not active; no mutation was applied."));
                    continue;
                }

                if (string.Equals(owned.NativePartFileName, requestedPart, StringComparison.OrdinalIgnoreCase))
                {
                    if (!TransformMatches(owned.AppliedTransform, item.RequestedTransform))
                    {
                        diagnostics.Add(Error(
                            "SW-SYNC-143",
                            occurrence.OccurrenceName,
                            "The package placement differs from the saved bridge-owned placement; no mutation was applied."));
                        decisions.Add(new SolidWorksSyncDecision(
                            key,
                            item.ComponentId,
                            item.BodyOrdinal,
                            item.Designator,
                            SolidWorksSyncAction.Conflict,
                            occurrence.OccurrenceName,
                            requestedPart,
                            requestedPart,
                            "Package placement changed; applying a new matrix is not covered by the repeat-import policy."));
                        continue;
                    }

                    decisions.Add(new SolidWorksSyncDecision(
                        key,
                        item.ComponentId,
                        item.BodyOrdinal,
                        item.Designator,
                        SolidWorksSyncAction.Preserve,
                        occurrence.OccurrenceName,
                        requestedPart,
                        requestedPart,
                        "Geometry and bridge-owned placement are unchanged; the occurrence is preserved."));
                    continue;
                }

                if (!TransformMatches(owned.AppliedTransform, item.RequestedTransform))
                {
                    diagnostics.Add(Error(
                        "SW-SYNC-143",
                        occurrence.OccurrenceName,
                        "The package placement differs from the saved bridge-owned placement; no mutation was applied."));
                    decisions.Add(new SolidWorksSyncDecision(
                        key,
                        item.ComponentId,
                        item.BodyOrdinal,
                        item.Designator,
                        SolidWorksSyncAction.Conflict,
                        occurrence.OccurrenceName,
                        owned.NativePartFileName,
                        requestedPart,
                        "Package placement changed; applying a new matrix is not covered by the repeat-import policy."));
                    continue;
                }

                diagnostics.Add(Warning(
                    "SW-SYNC-147",
                    occurrence.OccurrenceName,
                    "Geometry replacement relies on per-package ComponentId continuity; cross-package identity is not proven (D-010). Operator confirmation is required before production use."));

                if (occurrence.IsFixed)
                {
                    diagnostics.Add(Error(
                        "SW-SYNC-015",
                        occurrence.OccurrenceName,
                        "The bridge-owned occurrence is fixed; its geometry was not replaced."));
                    decisions.Add(new SolidWorksSyncDecision(
                        key,
                        item.ComponentId,
                        item.BodyOrdinal,
                        item.Designator,
                        SolidWorksSyncAction.Conflict,
                        occurrence.OccurrenceName,
                        occurrence.NativePartFileName,
                        requestedPart,
                        "Fixed bridge-owned occurrence; no mutation was applied."));
                    continue;
                }

                decisions.Add(new SolidWorksSyncDecision(
                    key,
                    item.ComponentId,
                    item.BodyOrdinal,
                    item.Designator,
                    SolidWorksSyncAction.ReplaceGeometry,
                    occurrence.OccurrenceName,
                    owned.NativePartFileName,
                    requestedPart,
                    "Package geometry changed; the bridge-owned occurrence reference is replaced and its placement is preserved."));
                continue;
            }

            var unowned = actual.FirstOrDefault(component =>
                string.Equals(component.NativePartFileName, requestedPart, StringComparison.OrdinalIgnoreCase)
                && TransformMatches(component.Transform, item.RequestedTransform));
            if (unowned is not null)
            {
                diagnostics.Add(Error(
                    "SW-SYNC-011",
                    unowned.OccurrenceName,
                    "A non-bridge occurrence already matches the new package body; it was not modified or duplicated."));
                decisions.Add(new SolidWorksSyncDecision(
                    key,
                    item.ComponentId,
                    item.BodyOrdinal,
                    item.Designator,
                    SolidWorksSyncAction.Conflict,
                    unowned.OccurrenceName,
                    unowned.NativePartFileName,
                    requestedPart,
                    "Ambiguous unowned occurrence; no component was added."));
                continue;
            }

            decisions.Add(new SolidWorksSyncDecision(
                key,
                item.ComponentId,
                item.BodyOrdinal,
                item.Designator,
                SolidWorksSyncAction.Add,
                BuildOccurrenceName(item.ComponentId, item.BodyOrdinal),
                string.Empty,
                requestedPart,
                "New package body; a bridge-owned occurrence is added from the package transform."));
        }

        return new SolidWorksSyncPlan(
            decisions,
            diagnostics,
            decisions.Count(item => item.Action == SolidWorksSyncAction.ReplaceGeometry),
            decisions.Count(item => item.Action == SolidWorksSyncAction.Add),
            decisions.Count(item => item.Action == SolidWorksSyncAction.MarkStale),
            decisions.Count(item => item.Action
                is SolidWorksSyncAction.Preserve or SolidWorksSyncAction.Reactivate),
            decisions.Count(item => item.Action == SolidWorksSyncAction.Conflict));
    }

    public static bool TransformMatches(Matrix4x4D expected, Matrix4x4D actual)
    {
        var residual = SolidWorksTransformConverter.Measure(expected, actual);
        return residual.TranslationMm <= TransformToleranceMm
            && residual.RotationBasisMax <= RotationTolerance
            && Math.Abs(residual.Determinant - 1.0) <= RotationTolerance;
    }

    private static SolidWorksSyncPlan Blocked(
        List<SolidWorksSyncDecision> decisions,
        List<SolidWorksDiagnostic> diagnostics) =>
        new(
            decisions,
            diagnostics,
            0,
            0,
            0,
            0,
            Math.Max(1, decisions.Count(item => item.Action == SolidWorksSyncAction.Conflict)));

    private static SolidWorksDiagnostic Error(string code, string path, string message) =>
        new(code, SolidWorksDiagnosticSeverity.Error, path, message);

    private static SolidWorksDiagnostic Warning(string code, string path, string message) =>
        new(code, SolidWorksDiagnosticSeverity.Warning, path, message);
}
