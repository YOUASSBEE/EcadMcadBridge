using System.Globalization;
using EcadMcadBridge.Core.Model;
using EcadMcadBridge.Core.Placement;
using EcadMcadBridge.SolidWorks.Placement;

namespace EcadMcadBridge.SolidWorks.Assemblies;

/// <summary>Classification of one occurrence by the incremental planner.</summary>
public enum BridgeIncrementalClassification
{
    Unchanged,
    GeometryChanged,
    PlacementChanged,
    GeometryAndPlacementChanged,
    Added,
    Removed,
    IdentityUnresolved,
    Conflict,
    Preserved,
}

/// <summary>Minimal CAD action selected for one occurrence.</summary>
public enum BridgeIncrementalAction
{
    NoOp,
    Replace,
    Transform,
    Add,
    Remove,
    Block,
    Conflict,
}

/// <summary>One deterministic incremental decision with reason code and evidence.</summary>
public sealed record BridgeIncrementalDecision(
    string Key,
    string? ComponentId,
    int? BodyOrdinal,
    string OccurrenceName,
    BridgeIncrementalClassification Classification,
    BridgeIncrementalAction Action,
    string GeometryFingerprint,
    string PlacementFingerprint,
    string IdentityFingerprint,
    string ReasonCode,
    string Evidence,
    bool MutatesAssembly,
    string ArtifactFingerprint = "",
    string ArtifactSourcePath = "");

/// <summary>
/// Minimal deterministic mutation plan. Unchanged occurrences are NoOp and never enter the CAD
/// mutation set; every decision carries a reason code and evidence.
/// </summary>
public sealed record BridgeIncrementalPlan(
    IReadOnlyList<BridgeIncrementalDecision> Decisions,
    int TotalOccurrences,
    int Unchanged,
    int Added,
    int Removed,
    int GeometryChanged,
    int PlacementChanged,
    int IdentityUnresolved,
    int Conflicts,
    int EstimatedMutationCount,
    int NoOpCount,
    string PlanFingerprint,
    string GeometryFingerprint,
    string PlacementFingerprint,
    bool CanApply)
{
    public IReadOnlyList<BridgeIncrementalDecision> MutationSet =>
        Decisions.Where(item => item.MutatesAssembly).ToArray();
}

/// <summary>
/// Computes the minimal mutation set between the confirmed Bridge state, the live assembly and the
/// current package. Identity is only ComponentId + BodyOrdinal; geometry/placement fingerprints are
/// evidence, never identity.
/// </summary>
public static class BridgeIncrementalSyncPlanner
{
    public static BridgeIncrementalPlan Build(
        BridgeAssemblyState state,
        IReadOnlyList<SolidWorksPlacementRequest> requests,
        IReadOnlyList<SolidWorksAssemblyComponentSnapshot> actual,
        ComponentModelCatalog? catalog,
        IReadOnlyDictionary<string, string> artifactHashes)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(requests);
        ArgumentNullException.ThrowIfNull(actual);

        var decisions = new List<BridgeIncrementalDecision>();
        var stateByKey = new Dictionary<string, BridgeAssemblyEntity>(StringComparer.Ordinal);
        foreach (var entity in state.Entities)
            stateByKey[SolidWorksAssemblySyncPlanner.BuildKey(entity.ComponentId, entity.BodyOrdinal)] = entity;

        var requestByKey = new Dictionary<string, SolidWorksPlacementRequest>(StringComparer.Ordinal);
        foreach (var request in requests)
            requestByKey[SolidWorksAssemblySyncPlanner.BuildKey(request.ComponentId, request.BodyOrdinal)] = request;

        var actualByName = new Dictionary<string, SolidWorksAssemblyComponentSnapshot>(StringComparer.Ordinal);
        foreach (var component in actual)
            actualByName[component.OccurrenceName] = component;

        foreach (var request in requests)
        {
            var key = SolidWorksAssemblySyncPlanner.BuildKey(request.ComponentId, request.BodyOrdinal);
            var occurrenceName = SolidWorksAssemblySyncPlanner.BuildOccurrenceName(
                request.ComponentId,
                request.BodyOrdinal);
            var body = FindBody(catalog, request.ComponentId, request.BodyOrdinal);
            var geometryFp = GeometryFingerprint(request, body, artifactHashes);
            var artifactFp = ArtifactFingerprintOf(request, artifactHashes);
            var placementFp = PlacementFingerprint(request.Transform);
            var identity = IdentityFingerprint(request.ComponentId, request.BodyOrdinal);
            stateByKey.TryGetValue(key, out var previous);
            actualByName.TryGetValue(occurrenceName, out var current);

            if (previous is null)
            {
                decisions.Add(new BridgeIncrementalDecision(
                    key,
                    request.ComponentId,
                    request.BodyOrdinal,
                    occurrenceName,
                    BridgeIncrementalClassification.Added,
                    BridgeIncrementalAction.Add,
                    geometryFp,
                    placementFp,
                    identity,
                    "added",
                    "The package contains a confirmed occurrence that is not in the Bridge state.",
                    true,
                    artifactFp,
                    request.AssetPath));
                continue;
            }

            if (current is null)
            {
                decisions.Add(new BridgeIncrementalDecision(
                    key,
                    request.ComponentId,
                    request.BodyOrdinal,
                    occurrenceName,
                    BridgeIncrementalClassification.Conflict,
                    BridgeIncrementalAction.Conflict,
                    geometryFp,
                    placementFp,
                    identity,
                    "missing_occurrence",
                    "The confirmed occurrence is missing from the live assembly.",
                    false,
                    artifactFp,
                    request.AssetPath));
                continue;
            }

            var geometryChanged = !string.Equals(
                previous.NativePartFileName,
                Path.GetFileName(request.NativePartPath),
                StringComparison.OrdinalIgnoreCase);
            var placementChanged = !SolidWorksAssemblySyncPlanner.TransformMatches(
                previous.AppliedTransform,
                request.Transform);
            var classification = (geometryChanged, placementChanged) switch
            {
                (true, true) => BridgeIncrementalClassification.GeometryAndPlacementChanged,
                (true, false) => BridgeIncrementalClassification.GeometryChanged,
                (false, true) => BridgeIncrementalClassification.PlacementChanged,
                _ => BridgeIncrementalClassification.Unchanged,
            };
            var action = classification switch
            {
                BridgeIncrementalClassification.GeometryChanged => BridgeIncrementalAction.Replace,
                BridgeIncrementalClassification.PlacementChanged => BridgeIncrementalAction.Transform,
                BridgeIncrementalClassification.GeometryAndPlacementChanged => BridgeIncrementalAction.Replace,
                _ => BridgeIncrementalAction.NoOp,
            };
            decisions.Add(new BridgeIncrementalDecision(
                key,
                request.ComponentId,
                request.BodyOrdinal,
                occurrenceName,
                classification,
                action,
                geometryFp,
                placementFp,
                identity,
                action == BridgeIncrementalAction.NoOp ? "noop_unchanged" : "changed_" +
                    classification.ToString().ToLowerInvariant(),
                action == BridgeIncrementalAction.NoOp
                    ? "Geometry and placement fingerprints match the confirmed state; no CAD operation."
                    : "The occurrence differs from the confirmed state.",
                action != BridgeIncrementalAction.NoOp,
                artifactFp,
                request.AssetPath));
        }

        foreach (var entity in state.Entities)
        {
            var key = SolidWorksAssemblySyncPlanner.BuildKey(entity.ComponentId, entity.BodyOrdinal);
            if (requestByKey.ContainsKey(key))
                continue;
            decisions.Add(new BridgeIncrementalDecision(
                key,
                entity.ComponentId,
                entity.BodyOrdinal,
                entity.OccurrenceName,
                BridgeIncrementalClassification.Removed,
                BridgeIncrementalAction.Remove,
                string.Empty,
                PlacementFingerprint(entity.AppliedTransform),
                IdentityFingerprint(entity.ComponentId, entity.BodyOrdinal),
                "removed",
                "The confirmed occurrence is no longer present in the package.",
                true));
        }

        foreach (var component in actual)
        {
            if (state.Entities.Any(entity =>
                    string.Equals(entity.OccurrenceName, component.OccurrenceName, StringComparison.Ordinal))
                || requests.Any(request =>
                    string.Equals(
                        SolidWorksAssemblySyncPlanner.BuildOccurrenceName(request.ComponentId, request.BodyOrdinal),
                        component.OccurrenceName,
                        StringComparison.Ordinal)))
            {
                continue;
            }

            var bridgeOwned = component.OccurrenceName.StartsWith("BRIDGE-", StringComparison.Ordinal)
                || string.Equals(
                    component.OccurrenceName,
                    SolidWorksPlacedAssemblyService.BoardOccurrenceName,
                    StringComparison.Ordinal);
            decisions.Add(new BridgeIncrementalDecision(
                component.OccurrenceName,
                null,
                null,
                component.OccurrenceName,
                bridgeOwned
                    ? BridgeIncrementalClassification.IdentityUnresolved
                    : BridgeIncrementalClassification.Conflict,
                BridgeIncrementalAction.Block,
                string.Empty,
                PlacementFingerprint(component.Transform),
                string.Empty,
                bridgeOwned ? "identity_unresolved" : "user_or_unknown_occurrence",
                "The live assembly contains an occurrence whose Bridge identity is not proven.",
                false));
        }

        decisions = decisions
            .OrderBy(item => item.Classification == BridgeIncrementalClassification.Added ? 1 : 0)
            .ThenBy(item => item.Key, StringComparer.Ordinal)
            .ToList();

        var unchanged = decisions.Count(item =>
            item.Classification is BridgeIncrementalClassification.Unchanged
                or BridgeIncrementalClassification.Preserved);
        var added = decisions.Count(item => item.Classification == BridgeIncrementalClassification.Added);
        var removed = decisions.Count(item => item.Classification == BridgeIncrementalClassification.Removed);
        var geometry = decisions.Count(item => item.Classification == BridgeIncrementalClassification.GeometryChanged);
        var placement = decisions.Count(item => item.Classification == BridgeIncrementalClassification.PlacementChanged);
        var unresolved = decisions.Count(item =>
            item.Classification == BridgeIncrementalClassification.IdentityUnresolved);
        var conflicts = decisions.Count(item => item.Classification == BridgeIncrementalClassification.Conflict);
        var mutations = decisions.Count(item => item.MutatesAssembly);
        var noOp = decisions.Count(item => item.Action == BridgeIncrementalAction.NoOp);
        var planFingerprint = BridgeSyncPreviewFingerprints.Hash(
            decisions.Select(item =>
                item.Key + ":" + item.Classification + ":" + item.Action + ":" +
                item.GeometryFingerprint + ":" + item.PlacementFingerprint).ToArray());
        var geometryFingerprint = BridgeSyncPreviewFingerprints.Hash(
            decisions.Select(item => item.Key + ":" + item.GeometryFingerprint).ToArray());
        var placementFingerprint = BridgeSyncPreviewFingerprints.Hash(
            decisions.Select(item => item.Key + ":" + item.PlacementFingerprint).ToArray());
        return new BridgeIncrementalPlan(
            decisions,
            decisions.Count,
            unchanged,
            added,
            removed,
            geometry,
            placement,
            unresolved,
            conflicts,
            mutations,
            noOp,
            planFingerprint,
            geometryFingerprint,
            placementFingerprint,
            conflicts == 0 && unresolved == 0);
    }

    public static string IdentityFingerprint(string componentId, int bodyOrdinal) =>
        BridgeSyncPreviewFingerprints.Hash(
            "identity",
            componentId,
            bodyOrdinal.ToString(CultureInfo.InvariantCulture));

    public static string PlacementFingerprint(Matrix4x4D transform)
    {
        var values = new double[16];
        for (var row = 0; row < 4; row++)
        {
            for (var column = 0; column < 4; column++)
                values[row * 4 + column] = transform[row, column];
        }

        return BridgeSyncPreviewFingerprints.Hash(
            "placement",
            string.Join(",", values.Select(value => value.ToString("R", CultureInfo.InvariantCulture))),
            "mm");
    }

    private static string GeometryFingerprint(
        SolidWorksPlacementRequest request,
        ComponentBodyEntry? body,
        IReadOnlyDictionary<string, string> artifactHashes)
    {
        TryLookupArtifact(artifactHashes, request.AssetPath, out var contentHash);
        return BridgeSyncPreviewFingerprints.Hash(
            "geometry",
            request.ComponentId,
            request.BodyOrdinal.ToString(CultureInfo.InvariantCulture),
            Path.GetFileName(request.NativePartPath),
            body?.Representation.ToString() ?? "unknown",
            body?.SourceOrigin.ToString() ?? "unknown",
            body?.AssetAcquisition.ToString() ?? "unknown",
            body?.AssetFormat?.ToString() ?? "unknown",
            body?.BodyProjection.ToString() ?? "unknown",
            body?.ModelStateSource.ToString() ?? "unknown",
            body?.StandoffHeight.Mm?.ToString("R", CultureInfo.InvariantCulture) ?? "-",
            body?.OverallHeight.Mm?.ToString("R", CultureInfo.InvariantCulture) ?? "-",
            string.IsNullOrWhiteSpace(contentHash) ? "unproven" : contentHash);
    }

    private static string ArtifactFingerprintOf(
        SolidWorksPlacementRequest request,
        IReadOnlyDictionary<string, string> artifactHashes) =>
        TryLookupArtifact(artifactHashes, request.AssetPath, out var sha) ? sha : string.Empty;

    private static bool TryLookupArtifact(
        IReadOnlyDictionary<string, string> artifactHashes,
        string assetPath,
        out string sha)
    {
        sha = string.Empty;
        if (string.IsNullOrWhiteSpace(assetPath))
            return false;
        if (artifactHashes.TryGetValue(assetPath, out var direct) && !string.IsNullOrWhiteSpace(direct))
        {
            sha = direct;
            return true;
        }

        var normalized = assetPath.Replace('\\', '/');
        foreach (var pair in artifactHashes)
        {
            if (string.IsNullOrWhiteSpace(pair.Value))
                continue;
            var key = pair.Key.Replace('\\', '/');
            if (string.Equals(key, normalized, StringComparison.OrdinalIgnoreCase)
                || key.EndsWith("/" + normalized, StringComparison.OrdinalIgnoreCase)
                || normalized.EndsWith("/" + key, StringComparison.OrdinalIgnoreCase))
            {
                sha = pair.Value;
                return true;
            }
        }

        try
        {
            var full = Path.GetFullPath(assetPath).Replace('\\', '/');
            foreach (var pair in artifactHashes)
            {
                if (!string.IsNullOrWhiteSpace(pair.Value)
                    && string.Equals(pair.Key.Replace('\\', '/'), full, StringComparison.OrdinalIgnoreCase))
                {
                    sha = pair.Value;
                    return true;
                }
            }
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            // An unusable path is treated as unproven provenance.
        }

        return false;
    }

    private static ComponentBodyEntry? FindBody(
        ComponentModelCatalog? catalog,
        string componentId,
        int bodyOrdinal)
    {
        var component = catalog?.Components.FirstOrDefault(item =>
            string.Equals(item.ComponentId, componentId, StringComparison.Ordinal));
        return component?.Bodies.FirstOrDefault(item => item.BodyOrdinal == bodyOrdinal);
    }
}
