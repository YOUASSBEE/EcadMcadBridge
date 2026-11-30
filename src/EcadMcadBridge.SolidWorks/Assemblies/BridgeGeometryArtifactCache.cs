using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EcadMcadBridge.SolidWorks.Assemblies;

/// <summary>
/// Metadata of one content-addressed geometry artifact. The cache never stores identity: the
/// ComponentId/BodyOrdinal link is evidence only and never replaces the package join key.
/// </summary>
public sealed record BridgeGeometryCacheEntry(
    string ArtifactSha256,
    string PackageId,
    string ComponentId,
    int BodyOrdinal,
    string Format,
    long Size,
    string Provenance,
    string SchemaVersion,
    string CreatedAtUtc);

/// <summary>
/// Content-addressed cache of geometry artifacts. It prevents re-processing of unchanged STEP files;
/// a changed artifact has a different SHA-256 and therefore misses. Cache metadata is written
/// atomically and validated on read; unknown versions or unproven provenance are refused.
/// </summary>
public sealed class BridgeGeometryArtifactCache
{
    public const string SchemaVersionValue = "1.0.0";

    private static readonly UTF8Encoding Utf8 = new(false, true);

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly string _directory;

    public BridgeGeometryArtifactCache(string? directory = null)
    {
        _directory = string.IsNullOrWhiteSpace(directory)
            ? Path.Combine(BridgeSyncExecutionJournalStore.DefaultDirectory, "geometry-cache")
            : directory;
    }

    public string DirectoryPath => _directory;

    public bool TryGet(
        string artifactSha256,
        out BridgeGeometryCacheEntry? entry,
        out string error)
    {
        entry = null;
        error = string.Empty;
        if (!IsSha256(artifactSha256))
        {
            error = "The artifact hash is not a SHA-256 value.";
            return false;
        }

        var path = PathFor(artifactSha256);
        if (!File.Exists(path))
            return true;

        try
        {
            entry = JsonSerializer.Deserialize<BridgeGeometryCacheEntry>(File.ReadAllText(path, Utf8), Options);
        }
        catch (Exception ex) when (ex is JsonException
                                       or IOException
                                       or DecoderFallbackException
                                       or UnauthorizedAccessException
                                       or ArgumentException
                                       or NotSupportedException
                                       or System.Security.SecurityException
                                       or PathTooLongException)
        {
            error = "The geometry cache entry is corrupt: " + ex.GetType().Name + ".";
            return false;
        }

        if (entry is null
            || !string.Equals(entry.SchemaVersion, SchemaVersionValue, StringComparison.Ordinal)
            || !string.Equals(entry.ArtifactSha256, artifactSha256, StringComparison.OrdinalIgnoreCase)
            || !IsSha256(entry.ArtifactSha256)
            || string.IsNullOrWhiteSpace(entry.PackageId)
            || string.IsNullOrWhiteSpace(entry.ComponentId)
            || string.IsNullOrWhiteSpace(entry.Format)
            || entry.Size < 0
            || string.IsNullOrWhiteSpace(entry.Provenance)
            || string.Equals(entry.Provenance, "unknown", StringComparison.OrdinalIgnoreCase))
        {
            entry = null;
            error = "The geometry cache entry is invalid or has unproven provenance.";
            return false;
        }

        return true;
    }

    public bool TryPut(BridgeGeometryCacheEntry entry, out string error)
    {
        error = string.Empty;
        if (!IsSha256(entry.ArtifactSha256)
            || string.IsNullOrWhiteSpace(entry.PackageId)
            || string.IsNullOrWhiteSpace(entry.ComponentId)
            || string.IsNullOrWhiteSpace(entry.Format)
            || entry.Size < 0
            || string.IsNullOrWhiteSpace(entry.Provenance)
            || string.Equals(entry.Provenance, "unknown", StringComparison.OrdinalIgnoreCase)
            || !string.Equals(entry.SchemaVersion, SchemaVersionValue, StringComparison.Ordinal))
        {
            error = "The geometry cache entry has unproven provenance or invalid metadata.";
            return false;
        }

        try
        {
            Directory.CreateDirectory(_directory);
            var path = PathFor(entry.ArtifactSha256);
            var normalized = entry with
            {
                ArtifactSha256 = entry.ArtifactSha256.ToLowerInvariant(),
                CreatedAtUtc = string.IsNullOrWhiteSpace(entry.CreatedAtUtc)
                    ? BridgeSyncHistory.FormatTimestamp(DateTimeOffset.UtcNow)
                    : entry.CreatedAtUtc,
            };
            var temporary = path + ".tmp-" + Guid.NewGuid().ToString("N");
            File.WriteAllText(temporary, JsonSerializer.Serialize(normalized, Options), Utf8);
            File.Move(temporary, path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException
                                       or UnauthorizedAccessException
                                       or System.Security.SecurityException
                                       or ArgumentException
                                       or NotSupportedException
                                       or PathTooLongException)
        {
            error = "The geometry cache entry could not be written: " + ex.GetType().Name + ".";
            return false;
        }
    }

    public bool Contains(string artifactSha256) => File.Exists(PathFor(artifactSha256));

    private string PathFor(string artifactSha256) =>
        Path.Combine(_directory, artifactSha256.ToLowerInvariant() + ".json");

    private static bool IsSha256(string? value) =>
        value is not null
        && value.Length == 64
        && value.All(item => Uri.IsHexDigit(item));
}
