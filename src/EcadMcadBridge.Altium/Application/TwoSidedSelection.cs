using EcadMcadBridge.Altium.Adapter;
using EcadMcadBridge.Core.Model;
using EcadMcadBridge.Core.Packaging;

namespace EcadMcadBridge.Altium.Application;

internal sealed record TwoSidedSelectionCandidate(
    string Reference,
    AltiumComponentKey Key,
    bool OwnershipAvailable,
    bool BodyInventoryReadable,
    bool BodyProjectionsValid,
    bool ModelAvailable);

internal sealed record TwoSidedExportEntry(string Reference, string? ComponentId, BoardSide? Side);

internal sealed record TwoSidedSkipEntry(string Reference, string Reason);

internal sealed record TwoSidedFilterResult(
    bool Allowed,
    string? Error,
    AltiumBoardSnapshotResult? Snapshot,
    IReadOnlyList<TwoSidedExportEntry> Selected,
    IReadOnlyList<TwoSidedExportEntry> Exported,
    IReadOnlyList<TwoSidedSkipEntry> Skipped);

internal delegate TwoSidedFilterResult ExportTwoSidedFilter(AltiumBoardSnapshotResult snapshot);

/// <summary>Pure two-sided selection policy; no CAD objects cross this boundary.</summary>
internal static class TwoSidedSelectionFilter
{
    public static TwoSidedFilterResult Apply(
        AltiumBoardSnapshotResult source,
        IReadOnlyList<TwoSidedSelectionCandidate> candidates)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(candidates);

        var selected = new List<TwoSidedExportEntry>(candidates.Count);
        var exported = new List<TwoSidedExportEntry>();
        var skipped = new List<TwoSidedSkipEntry>();
        var allowed = new HashSet<string>(StringComparer.Ordinal);

        if (source.ComponentIdentities is null || source.Snapshot is null)
            return Reject("Component ownership data is unavailable.", selected, skipped);

        var resolver = AltiumComponentIdentityResolver.Build(source.ComponentIdentities);
        foreach (var candidate in candidates)
        {
            if (!candidate.OwnershipAvailable)
            {
                Skip(candidate.Reference, "Component ownership could not be read.", selected, skipped);
                continue;
            }

            var resolution = resolver.Resolve(candidate.Key);
            if (resolution.Status != AltiumComponentResolutionStatus.Resolved
                || string.IsNullOrWhiteSpace(resolution.ComponentId))
            {
                Skip(candidate.Reference, "Component ownership could not be proven.", selected, skipped);
                continue;
            }

            var component = source.Snapshot.Components.FirstOrDefault(
                item => string.Equals(item.Id, resolution.ComponentId, StringComparison.Ordinal));
            var entry = new TwoSidedExportEntry(candidate.Reference, resolution.ComponentId, component?.Placement.Side);
            selected.Add(entry);

            if (component is null)
            {
                skipped.Add(new TwoSidedSkipEntry(candidate.Reference, "Component is absent from the board snapshot."));
                continue;
            }

            if (!candidate.BodyInventoryReadable)
            {
                skipped.Add(new TwoSidedSkipEntry(candidate.Reference, "Component body ownership could not be verified."));
                continue;
            }

            if (!candidate.BodyProjectionsValid)
            {
                skipped.Add(new TwoSidedSkipEntry(
                    candidate.Reference,
                    "Component contains a body with an unknown projection; the side contract cannot be preserved."));
                continue;
            }

            // ModelAvailable is intentionally not required: components without a usable STEP model
            // stay in the inventory with an explicit not-acquired body entry instead of being
            // silently dropped from the exchange package.

            exported.Add(entry);
            allowed.Add(component.Id);
        }

        if (allowed.Count == 0)
            return Reject("No selected component satisfied the two-sided contract.", selected, skipped);

        var filtered = TwoSidedSnapshotBuilder.Filter(source, allowed);
        return new TwoSidedFilterResult(true, null, filtered, selected, exported, skipped);
    }

    private static void Skip(
        string reference,
        string reason,
        List<TwoSidedExportEntry> selected,
        List<TwoSidedSkipEntry> skipped)
    {
        selected.Add(new TwoSidedExportEntry(reference, null, null));
        skipped.Add(new TwoSidedSkipEntry(reference, reason));
    }

    private static TwoSidedFilterResult Reject(
        string error,
        IReadOnlyList<TwoSidedExportEntry> selected,
        IReadOnlyList<TwoSidedSkipEntry> skipped) =>
        new(false, error, null, selected, Array.Empty<TwoSidedExportEntry>(), skipped);
}

/// <summary>Read-back assertion: package contents must match the approved two-sided selection.</summary>
internal static class TwoSidedPackageVerifier
{
    public static string? Verify(PackageReadResult read, BoardSnapshot expected)
    {
        if (read.Snapshot is null || read.Models is null)
            return "The verified package has no snapshot or component model catalog.";

        var expectedIds = expected.Components
            .Select(component => component.Id)
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToArray();
        var actualIds = read.Snapshot.Components
            .Select(component => component.Id)
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToArray();
        if (!expectedIds.SequenceEqual(actualIds, StringComparer.Ordinal))
            return "Verified package components differ from the approved two-sided selection.";

        if (expectedIds.Distinct(StringComparer.Ordinal).Count() != expectedIds.Length
            || actualIds.Distinct(StringComparer.Ordinal).Count() != actualIds.Length)
            return "Verified package contains duplicate component identifiers.";

        var expectedSides = expected.Components.ToDictionary(
            component => component.Id,
            component => component.Placement.Side,
            StringComparer.Ordinal);
        foreach (var component in read.Snapshot.Components)
        {
            if (!expectedSides.TryGetValue(component.Id, out var expectedSide))
                return "Verified package contains a component outside the approved selection.";
            if (component.Placement.Side != expectedSide)
                return "Verified package changed the side of a component.";
        }

        var expectedModelIds = expectedIds;
        var actualModelIds = read.Models.Components
            .Select(component => component.ComponentId)
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToArray();
        if (!expectedModelIds.SequenceEqual(actualModelIds, StringComparer.Ordinal))
            return "Verified package catalog differs from the approved two-sided selection.";
        if (actualModelIds.Distinct(StringComparer.Ordinal).Count() != actualModelIds.Length)
            return "Verified package catalog contains duplicate component identifiers.";

        var manifestAssets = new HashSet<string>(
            read.Manifest?.Files.Select(file => file.Path) ?? Array.Empty<string>(),
            StringComparer.Ordinal);
        foreach (var component in read.Models.Components)
        {
            var ordinals = new HashSet<int>();
            foreach (var body in component.Bodies)
            {
                if (!ordinals.Add(body.BodyOrdinal))
                    return "Verified package catalog contains duplicate body ordinals.";
                if (body.BodyProjection is not (ComponentBodyProjection.Top or ComponentBodyProjection.Bottom))
                    return "Verified package contains a body without a preserved Top/Bottom projection.";
                if (body.AssetPath is null)
                {
                    if (body.AssetAcquisition != ComponentModelAssetAcquisition.NotAcquired)
                        return "Verified package contains a body with missing geometry that is not marked not-acquired.";
                    continue;
                }

                if (!manifestAssets.Contains(body.AssetPath))
                    return "Verified package contains a body whose asset is absent from the manifest.";
            }
        }

        return null;
    }
}

internal static class TwoSidedSnapshotBuilder
{
    public static AltiumBoardSnapshotResult Filter(
        AltiumBoardSnapshotResult source,
        IReadOnlySet<string> allowed)
    {
        var snapshot = source.Snapshot;
        var components = snapshot.Components
            .Where(component => allowed.Contains(component.Id))
            .ToArray();
        var componentIds = components.Select(component => component.Id).ToHashSet(StringComparer.Ordinal);
        var filtered = new BoardSnapshot
        {
            Source = snapshot.Source,
            SourceUnits = snapshot.SourceUnits,
            Units = snapshot.Units,
            Properties = snapshot.Properties,
            Outline = snapshot.Outline,
            Layers = snapshot.Layers,
            Components = components,
            PadStacks = snapshot.PadStacks,
            Pads = snapshot.Pads
                .Where(pad => string.IsNullOrEmpty(pad.ComponentId) || componentIds.Contains(pad.ComponentId))
                .ToArray(),
            Nets = snapshot.Nets,
            Tracks = snapshot.Tracks,
            Vias = snapshot.Vias,
            Regions = snapshot.Regions,
            Texts = snapshot.Texts
                .Where(text => text.ComponentId is null || componentIds.Contains(text.ComponentId))
                .ToArray(),
        };

        return new AltiumBoardSnapshotResult(
            filtered,
            source.Board,
            source.ComponentIdentities,
            source.Warnings,
            source.Regions,
            source.Diagnostics,
            allowed);
    }
}
