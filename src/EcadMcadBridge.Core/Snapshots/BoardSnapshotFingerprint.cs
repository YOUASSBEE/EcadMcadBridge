using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using EcadMcadBridge.Core.Model;
using EcadMcadBridge.Core.Serialization;

namespace EcadMcadBridge.Core.Snapshots;

/// <summary>
/// Stable fingerprint of the exchange-relevant board content.
/// The snapshot carries per-export metadata (<c>source.exportedAtUtc</c>, <c>source.toolVersion</c>);
/// those fields are removed before hashing so that two exports of an unchanged board produce the
/// same fingerprint. Everything else is hashed, so any PCB change produces a different value.
/// </summary>
public static class BoardSnapshotFingerprint
{
    private static readonly JsonSerializerOptions Compact = new() { WriteIndented = false };

    public static string Compute(BoardSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var node = JsonNode.Parse(BoardSnapshotJson.Serialize(snapshot))
                   ?? throw new InvalidOperationException("The board snapshot could not be parsed.");
        if (node is JsonObject root && root["source"] is JsonObject source)
        {
            source.Remove("exportedAtUtc");
            source.Remove("toolVersion");
        }

        var bytes = Encoding.UTF8.GetBytes(node.ToJsonString(Compact));
        return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    }

    /// <summary>Fingerprint of a package snapshot file; the file is hashed with the same normalization.</summary>
    public static string ComputeFile(string snapshotJsonPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(snapshotJsonPath);
        var snapshot = BoardSnapshotJson.Deserialize(File.ReadAllText(snapshotJsonPath));
        return Compute(snapshot);
    }
}
