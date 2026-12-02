using System.Globalization;
using System.IO;
using EcadMcadBridge.SolidWorks.Placement;

namespace EcadMcadBridge.SolidWorks.Assemblies;

/// <summary>
/// Builds the effective full-inventory plan when the operator excludes components from a preview.
/// Excluded existing occurrences are replaced by their current recorded part and transform so the
/// existing planner produces a Preserve/NoOp decision; excluded new occurrences are omitted. No CAD
/// mutation and no deletion occurs for an excluded component.
/// </summary>
public static class BridgeSyncExclusionPlan
{
    public static IReadOnlySet<string> Normalize(IEnumerable<string>? designators) =>
        new HashSet<string>(
            (designators ?? Array.Empty<string>())
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .Select(item => item.Trim()),
            StringComparer.Ordinal);

    public static IReadOnlyList<SolidWorksPlacementRequest> EffectiveRequests(
        IReadOnlyList<SolidWorksPlacementRequest> requests,
        BridgeAssemblyState state,
        IReadOnlySet<string> excluded)
    {
        if (excluded.Count == 0)
            return requests;

        var stateByKey = new Dictionary<string, BridgeAssemblyEntity>(StringComparer.Ordinal);
        foreach (var entity in state.Entities)
            stateByKey[SolidWorksAssemblySyncPlanner.BuildKey(entity.ComponentId, entity.BodyOrdinal)] = entity;

        var result = new List<SolidWorksPlacementRequest>(requests.Count);
        foreach (var request in requests)
        {
            if (!excluded.Contains(request.Designator))
            {
                result.Add(request);
                continue;
            }

            if (!stateByKey.TryGetValue(
                    SolidWorksAssemblySyncPlanner.BuildKey(request.ComponentId, request.BodyOrdinal),
                    out var entity))
            {
                // Excluded component that was never synchronized: do not add it.
                continue;
            }

            var directory = Path.GetDirectoryName(request.NativePartPath);
            var currentPart = string.IsNullOrWhiteSpace(directory)
                ? entity.NativePartFileName
                : Path.Combine(directory, entity.NativePartFileName);
            result.Add(request with
            {
                NativePartPath = currentPart,
                Transform = entity.AppliedTransform,
            });
        }

        return result;
    }

    public static IReadOnlyList<SolidWorksPlacedOccurrence> EffectiveOccurrences(
        IReadOnlyList<SolidWorksPlacementRequest> requests,
        BridgeAssemblyState state,
        IReadOnlySet<string> excluded) =>
        EffectiveRequests(requests, state, excluded)
            .Select(request => new SolidWorksPlacedOccurrence(
                request.ComponentId,
                request.Designator,
                request.BodyOrdinal,
                request.NativePartPath,
                request.Transform))
            .ToArray();

    public static IReadOnlyList<string> UnknownExclusions(
        IReadOnlyList<SolidWorksPlacementRequest> requests,
        BridgeAssemblyState state,
        IReadOnlySet<string> excluded) =>
        excluded
            .Where(designator =>
                !requests.Any(request =>
                    string.Equals(request.Designator, designator, StringComparison.Ordinal))
                && !state.Entities.Any(entity =>
                    string.Equals(entity.Designator, designator, StringComparison.Ordinal)))
            .OrderBy(item => item, StringComparer.Ordinal)
            .ToArray();

    public static IReadOnlyList<string> BlockedExclusions(
        IReadOnlyList<SolidWorksPlacementRequest> requests,
        BridgeAssemblyState state,
        IReadOnlyList<SolidWorksAssemblyComponentSnapshot> actual,
        IReadOnlySet<string> excluded,
        string assemblyPath)
    {
        if (excluded.Count == 0)
            return Array.Empty<string>();

        var blocked = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entity in state.Entities)
        {
            if (!excluded.Contains(entity.Designator))
                continue;
            var expectedName = SolidWorksAssemblySyncPlanner.BuildOccurrenceName(
                entity.ComponentId, entity.BodyOrdinal);
            if (!string.Equals(entity.OccurrenceName, expectedName, StringComparison.Ordinal))
                blocked.Add(entity.Designator);
        }

        var occurrences = requests
            .Select(request => new SolidWorksPlacedOccurrence(
                request.ComponentId,
                request.Designator,
                request.BodyOrdinal,
                request.NativePartPath,
                request.Transform))
            .ToArray();
        var plan = SolidWorksAssemblySyncPlanner.Build(occurrences, state, actual, assemblyPath);
        foreach (var decision in plan.Decisions)
        {
            if (!excluded.Contains(decision.Designator))
                continue;
            if (decision.Action == SolidWorksSyncAction.Conflict)
                blocked.Add(decision.Designator);
        }

        return blocked.OrderBy(item => item, StringComparer.Ordinal).ToArray();
    }

    public static IReadOnlyList<BridgeSyncPreviewComponent> ApplyToComponents(
        IReadOnlyList<BridgeSyncPreviewComponent> components,
        IReadOnlyList<SolidWorksPlacementRequest> requests,
        BridgeAssemblyState state,
        IReadOnlySet<string> excluded)
    {
        if (excluded.Count == 0)
            return components;

        var stateKeys = state.Entities
            .Select(entity => SolidWorksAssemblySyncPlanner.BuildKey(entity.ComponentId, entity.BodyOrdinal))
            .ToHashSet(StringComparer.Ordinal);
        var rows = new List<BridgeSyncPreviewComponent>(components.Count);
        foreach (var component in components)
        {
            if (!excluded.Contains(component.Designator))
            {
                rows.Add(component);
                continue;
            }

            var reason = component.CurrentState == "absent"
                ? "Excluded by operator; this component will not be added to the assembly."
                : "Excluded by operator; the current occurrence is preserved and package changes are not applied.";
            rows.Add(component with
            {
                Action = nameof(SolidWorksSyncAction.Preserve),
                Placement = "preserved",
                Geometry = component.CurrentState == "absent" ? "present" : "unchanged",
                WillChangeAssembly = false,
                Reasons = component.Reasons
                    .Prepend(reason)
                    .Distinct(StringComparer.Ordinal)
                    .ToArray(),
            });
        }

        foreach (var request in requests)
        {
            if (!excluded.Contains(request.Designator))
                continue;
            var key = SolidWorksAssemblySyncPlanner.BuildKey(request.ComponentId, request.BodyOrdinal);
            if (stateKeys.Contains(key))
                continue;
            var occurrence = SolidWorksAssemblySyncPlanner.BuildOccurrenceName(
                request.ComponentId, request.BodyOrdinal);
            if (rows.Any(item => string.Equals(item.OccurrenceName, occurrence, StringComparison.Ordinal)))
                continue;
            rows.Add(new BridgeSyncPreviewComponent(
                request.ComponentId,
                request.BodyOrdinal,
                request.Designator,
                occurrence,
                "absent",
                "present",
                "bridge-owned",
                nameof(SolidWorksSyncAction.Preserve),
                "preserved",
                "present",
                false,
                new[] { "Excluded by operator; this component will not be added to the assembly." }));
        }

        return rows;
    }

    public static IReadOnlyList<BridgeIncrementalDecision> ApplyToDecisions(
        IReadOnlyList<BridgeIncrementalDecision> decisions,
        IReadOnlyList<SolidWorksPlacementRequest> requests,
        BridgeAssemblyState state,
        IReadOnlySet<string> excluded)
    {
        if (excluded.Count == 0)
            return decisions;

        var designatorByKey = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entity in state.Entities)
            designatorByKey[SolidWorksAssemblySyncPlanner.BuildKey(entity.ComponentId, entity.BodyOrdinal)] =
                entity.Designator;
        foreach (var request in requests)
            designatorByKey[SolidWorksAssemblySyncPlanner.BuildKey(request.ComponentId, request.BodyOrdinal)] =
                request.Designator;

        var rows = new List<BridgeIncrementalDecision>(decisions.Count);
        foreach (var decision in decisions)
        {
            designatorByKey.TryGetValue(decision.Key, out var designator);
            if (designator is null || !excluded.Contains(designator))
            {
                rows.Add(decision);
                continue;
            }

            rows.Add(decision with
            {
                Classification = BridgeIncrementalClassification.Preserved,
                Action = BridgeIncrementalAction.NoOp,
                ReasonCode = "excluded_by_operator",
                Evidence = "Excluded by operator; the current occurrence is preserved.",
                MutatesAssembly = false,
            });
        }

        return rows;
    }

    public static BridgeIncrementalPlan Rebuild(
        BridgeIncrementalPlan source,
        IReadOnlyList<BridgeIncrementalDecision> decisions)
    {
        var unchanged = decisions.Count(item =>
            item.Classification is BridgeIncrementalClassification.Unchanged
                or BridgeIncrementalClassification.Preserved);
        var added = decisions.Count(item => item.Classification == BridgeIncrementalClassification.Added);
        var removed = decisions.Count(item => item.Classification == BridgeIncrementalClassification.Removed);
        var geometry = decisions.Count(item =>
            item.Classification == BridgeIncrementalClassification.GeometryChanged);
        var placement = decisions.Count(item =>
            item.Classification == BridgeIncrementalClassification.PlacementChanged);
        var unresolved = decisions.Count(item =>
            item.Classification == BridgeIncrementalClassification.IdentityUnresolved);
        var conflicts = decisions.Count(item => item.Classification == BridgeIncrementalClassification.Conflict);
        var planFingerprint = BridgeSyncPreviewFingerprints.Hash(
            decisions.Select(item =>
                item.Key + ":" + item.Classification + ":" + item.Action + ":" +
                item.GeometryFingerprint + ":" + item.PlacementFingerprint).ToArray());
        var geometryFingerprint = BridgeSyncPreviewFingerprints.Hash(
            decisions.Select(item => item.Key + ":" + item.GeometryFingerprint).ToArray());
        var placementFingerprint = BridgeSyncPreviewFingerprints.Hash(
            decisions.Select(item => item.Key + ":" + item.PlacementFingerprint).ToArray());
        return source with
        {
            Decisions = decisions,
            TotalOccurrences = decisions.Count,
            Unchanged = unchanged,
            Added = added,
            Removed = removed,
            GeometryChanged = geometry,
            PlacementChanged = placement,
            IdentityUnresolved = unresolved,
            Conflicts = conflicts,
            EstimatedMutationCount = decisions.Count(item => item.MutatesAssembly),
            NoOpCount = decisions.Count(item => item.Action == BridgeIncrementalAction.NoOp),
            PlanFingerprint = planFingerprint,
            GeometryFingerprint = geometryFingerprint,
            PlacementFingerprint = placementFingerprint,
            CanApply = conflicts == 0 && unresolved == 0,
        };
    }

    public static string DescribeUnknownExclusions(IEnumerable<string> designators) =>
        "Unknown excluded components: " + string.Join(", ", designators) + ".";

    public static string DescribeBlockedExclusions(IEnumerable<string> designators) =>
        "Blocked components cannot be excluded: " + string.Join(", ", designators) + ".";

    public static string Key(string componentId, int bodyOrdinal) =>
        componentId + "\u001f" + bodyOrdinal.ToString(CultureInfo.InvariantCulture);
}
