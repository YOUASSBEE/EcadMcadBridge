using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using EcadMcadBridge.Core.Packaging;
using EcadMcadBridge.Core.Placement;

namespace EcadMcadBridge.SolidWorks.Assemblies;

/// <summary>Live assembly inventory recorded with a preview for later stale-state detection.</summary>
public sealed record BridgeSyncPreviewInventoryEntry(
    string OccurrenceName,
    string NativePartFileName,
    IReadOnlyList<double> Transform,
    bool IsFixed);

/// <summary>
/// Bridge ownership state recorded with a preview. Identity is ComponentId + BodyOrdinal only;
/// the board row is marked by an empty identity and must not be treated as a component body.
/// </summary>
public sealed record BridgeSyncPreviewOwnershipEntry(
    string ComponentId,
    int? BodyOrdinal,
    string Designator,
    string OccurrenceName,
    string NativePartFileName,
    IReadOnlyList<double> Transform,
    string Status);

/// <summary>
/// Stable fingerprints of the inputs and decisions behind a saved preview. They never include
/// clocks, CAD handles, file names used as identity, or absolute user paths inside a package.
/// </summary>
internal static class BridgeSyncPreviewFingerprints
{
    public static string Package(PackageReadResult? package)
    {
        if (package is null || !package.IsSuccess || package.Manifest is null)
            return string.Empty;

        var files = (package.Manifest.Files ?? Array.Empty<PackageFileEntry>())
            .Select(item => Escape(item.Path) + ":" + Escape(item.Sha256) + ":" +
                            item.Size.ToString(CultureInfo.InvariantCulture))
            .OrderBy(item => item, StringComparer.Ordinal)
            .ToArray();
        return Hash(
            "package",
            package.Manifest.PackageId.ToString("D"),
            Escape(package.Manifest.SchemaVersion),
            string.Join("|", files));
    }

    public static string Inventory(IReadOnlyList<SolidWorksAssemblyComponentSnapshot>? components)
    {
        if (components is null)
            return string.Empty;

        return Hash(string.Join("|", Entries(components).Select(item =>
            Escape(item.OccurrenceName) + ":" + Escape(item.NativePartFileName) + ":" +
            Numbers(item.Transform) + ":" + item.IsFixed)));
    }

    /// <summary>Stable fingerprint of an expected/actual assembly inventory used by checkpoints.</summary>
    internal static string Inventory(BridgeSyncInventory inventory)
    {
        var entities = string.Join("|", inventory.Entities
            .OrderBy(item => item.OccurrenceName, StringComparer.Ordinal)
            .Select(item =>
                Escape(item.OccurrenceName) + ":" + Escape(item.NativePartFileName) + ":" +
                Numbers(Flatten(item.AppliedTransform)) + ":" + Escape(item.Status.ToString())));
        var board = inventory.Board is null
            ? "board:none"
            : "board:" + Escape(inventory.Board.OccurrenceName) + ":" +
              Escape(inventory.Board.NativePartFileName) + ":" +
              Numbers(Flatten(inventory.Board.AppliedTransform));
        return Hash(entities, board);
    }

    public static string Ownership(BridgeAssemblyState state) =>
        Hash(string.Join("|", OwnershipEntries(state).Select(item =>
            Escape(item.ComponentId) + ":" +
            (item.BodyOrdinal?.ToString(CultureInfo.InvariantCulture) ?? "-") + ":" +
            Escape(item.Designator) + ":" + Escape(item.OccurrenceName) + ":" +
            Escape(item.NativePartFileName) + ":" + Numbers(item.Transform) + ":" +
            Escape(item.Status))));

    public static string Plan(IReadOnlyList<BridgeSyncPreviewComponent> components) =>
        Hash(string.Join("|", components
            .OrderBy(item => item.ComponentId ?? string.Empty, StringComparer.Ordinal)
            .ThenBy(item => item.BodyOrdinal ?? -1)
            .ThenBy(item => item.OccurrenceName, StringComparer.Ordinal)
            .Select(item =>
                Escape(item.ComponentId ?? string.Empty) + ":" +
                (item.BodyOrdinal?.ToString(CultureInfo.InvariantCulture) ?? "-") + ":" +
                Escape(item.Designator) + ":" + Escape(item.OccurrenceName) + ":" +
                Escape(item.CurrentState) + ":" + Escape(item.PackageState) + ":" +
                Escape(item.Ownership) + ":" + Escape(item.Action) + ":" +
                Escape(item.Placement) + ":" + Escape(item.Geometry) + ":" +
                (item.WillChangeAssembly ? "1" : "0") + ":" +
                string.Join(";", item.Reasons.OrderBy(reason => reason, StringComparer.Ordinal).Select(Escape)))));

    public static string PreviewId(
        string schema,
        string schemaVersion,
        string plannerVersion,
        string assemblyPath,
        string packageId,
        string packageFingerprint,
        string confirmedSyncId,
        string confirmedPackageId,
        string inventoryFingerprint,
        string ownershipFingerprint,
        string planFingerprint)
    {
        var hash = Hash(
            "preview",
            schema,
            schemaVersion,
            plannerVersion,
            Escape(assemblyPath),
            packageId,
            packageFingerprint,
            Escape(confirmedSyncId ?? string.Empty),
            confirmedPackageId,
            inventoryFingerprint,
            ownershipFingerprint,
            planFingerprint);
        return Guid.ParseExact(hash[..32], "N").ToString("D");
    }

    public static IReadOnlyList<BridgeSyncPreviewInventoryEntry> Entries(
        IReadOnlyList<SolidWorksAssemblyComponentSnapshot>? components) =>
        (components ?? Array.Empty<SolidWorksAssemblyComponentSnapshot>())
        .Select(item => new BridgeSyncPreviewInventoryEntry(
            item.OccurrenceName,
            item.NativePartFileName,
            Flatten(item.Transform),
            item.IsFixed))
        .OrderBy(item => item.OccurrenceName, StringComparer.Ordinal)
        .ToArray();

    public static IReadOnlyList<BridgeSyncPreviewOwnershipEntry> OwnershipEntries(BridgeAssemblyState state)
    {
        var entries = state.Entities
            .Select(item => new BridgeSyncPreviewOwnershipEntry(
                item.ComponentId,
                item.BodyOrdinal,
                item.Designator,
                item.OccurrenceName,
                item.NativePartFileName,
                Flatten(item.AppliedTransform),
                item.Status.ToString()))
            .ToList();
        if (state.Board is not null)
        {
            entries.Add(new BridgeSyncPreviewOwnershipEntry(
                string.Empty,
                null,
                string.Empty,
                state.Board.OccurrenceName,
                state.Board.NativePartFileName,
                Flatten(state.Board.AppliedTransform),
                "board"));
        }

        return entries
            .OrderBy(item => item.OccurrenceName, StringComparer.Ordinal)
            .ToArray();
    }

    public static string Hash(params string[] parts) =>
        Convert.ToHexString(SHA256.HashData(
            Encoding.UTF8.GetBytes(
                string.Join("\u001e", parts.Select(item => item.Length.ToString(CultureInfo.InvariantCulture) + ":" + item)))))
            .ToLowerInvariant();

    private static IReadOnlyList<double> Flatten(Matrix4x4D transform)
    {
        var values = new double[16];
        for (var row = 0; row < 4; row++)
        {
            for (var column = 0; column < 4; column++)
                values[row * 4 + column] = transform[row, column];
        }

        return values;
    }

    private static string Numbers(IEnumerable<double> values) =>
        string.Join(",", values.Select(value => value.ToString("R", CultureInfo.InvariantCulture)));

    private static string Escape(string value) => value
        .Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace("\u001e", "\\u001e", StringComparison.Ordinal)
        .Replace("|", "\\p", StringComparison.Ordinal)
        .Replace(":", "\\c", StringComparison.Ordinal)
        .Replace(";", "\\s", StringComparison.Ordinal);
}
