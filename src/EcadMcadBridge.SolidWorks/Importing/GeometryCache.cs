using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EcadMcadBridge.SolidWorks.Importing;

/// <summary>One persisted STEP/native-Part pair. Paths are relative to the cache root.</summary>
public sealed record GeometryCacheEntry(
    int SchemaVersion,
    string BridgeComponentId,
    string SourceArtifactId,
    string SourceGeometryFingerprint,
    string StepRelativePath,
    string StepSha256,
    string NativePartRelativePath,
    string NativePartSha256,
    int BodyCount,
    string ImportStatus,
    string ValidationStatus,
    string CreatedAtUtc,
    string LastValidatedAtUtc);

/// <summary>Versioned geometry cache manifest.</summary>
public sealed record GeometryCacheManifest(
    int SchemaVersion,
    IReadOnlyList<GeometryCacheEntry> Entries)
{
    public const int CurrentSchemaVersion = 1;
    public const string SchemaName = "ecad-mcad-bridge/geometry-cache";
}

/// <summary>Result of restoring one cached native Part.</summary>
public sealed record GeometryCacheRestore(
    SolidWorksImportedAsset Asset,
    IReadOnlyList<ImportedBodyPart> BodyParts,
    GeometryCacheEntry Entry);

/// <summary>
/// Persistent Bridge-owned STEP/native-Part cache. A cache hit requires the STEP and native Part
/// to exist with the recorded SHA-256, the source geometry fingerprint to match, a supported
/// schema, and a matching body count. Any uncertainty is a cache miss; entries are never deleted
/// or overwritten without an explicit ownership decision.
/// </summary>
public sealed class GeometryCache
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    private static readonly object ManifestGate = new();

    private readonly string _root;

    public GeometryCache(string? root = null)
    {
        _root = Path.GetFullPath(string.IsNullOrWhiteSpace(root)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "EcadMcadBridge",
                "BridgeCache")
            : root!);
        StepDirectory = Path.Combine(_root, "Step");
        PartsDirectory = Path.Combine(_root, "Parts");
        ManifestPath = Path.Combine(_root, "Manifest", "geometry-cache.json");
    }

    public string Root => _root;

    public string StepDirectory { get; }

    public string PartsDirectory { get; }

    public string ManifestPath { get; }

    public static string ComputeFileSha256(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    /// <summary>Conservative stable fingerprint of the source STEP artifact.</summary>
    public static string ComputeSourceGeometryFingerprint(string stepPath) =>
        ComputeFileSha256(stepPath);

    public bool TryRestore(
        string bridgeComponentId,
        string sourceArtifactId,
        string stepPath,
        int expectedBodyCount,
        string nativeTargetPath,
        out GeometryCacheRestore? restore,
        out string diagnostic)
    {
        restore = null;
        diagnostic = string.Empty;
        if (string.IsNullOrWhiteSpace(bridgeComponentId)
            || string.IsNullOrWhiteSpace(sourceArtifactId)
            || string.IsNullOrWhiteSpace(stepPath)
            || !File.Exists(stepPath))
        {
            diagnostic = "The source STEP asset is missing; cache miss.";
            return false;
        }

        var sourceFingerprint = ComputeSourceGeometryFingerprint(stepPath);
        var manifest = ReadManifest();
        if (manifest is null || manifest.SchemaVersion != GeometryCacheManifest.CurrentSchemaVersion)
        {
            diagnostic = "The geometry cache manifest is missing or unsupported; cache miss.";
            return false;
        }

        var entry = manifest.Entries.FirstOrDefault(item =>
            item.SchemaVersion == GeometryCacheManifest.CurrentSchemaVersion
            && string.Equals(item.SourceArtifactId, sourceArtifactId, StringComparison.Ordinal)
            && string.Equals(item.SourceGeometryFingerprint, sourceFingerprint,
                StringComparison.OrdinalIgnoreCase)
            && string.Equals(item.ImportStatus, "Verified", StringComparison.Ordinal)
            && string.Equals(item.ValidationStatus, "Valid", StringComparison.Ordinal)
            && item.BodyCount == expectedBodyCount);
        if (entry is null)
        {
            diagnostic = "No matching cache entry for the current source geometry; cache miss.";
            return false;
        }

        var step = ResolveRelative(entry.StepRelativePath);
        var native = ResolveRelative(entry.NativePartRelativePath);
        if (step is null || native is null || !File.Exists(step) || !File.Exists(native))
        {
            diagnostic = "A cached STEP or native Part is missing; cache miss.";
            return false;
        }

        if (!string.Equals(ComputeFileSha256(step), entry.StepSha256, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(ComputeFileSha256(native), entry.NativePartSha256,
                StringComparison.OrdinalIgnoreCase))
        {
            diagnostic = "A cached artifact hash does not match the manifest; cache miss.";
            return false;
        }

        try
        {
            var targetDirectory = Path.GetDirectoryName(nativeTargetPath);
            if (!string.IsNullOrWhiteSpace(targetDirectory))
                Directory.CreateDirectory(targetDirectory);
            File.Copy(native, nativeTargetPath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            diagnostic = "The cached native Part could not be restored: " + ex.GetType().Name + ".";
            return false;
        }

        var asset = new SolidWorksImportedAsset(
            sourceArtifactId,
            nativeTargetPath,
            entry.BodyCount,
            entry.BodyCount,
            true,
            true,
            0,
            0,
            0,
            0);
        var bodyParts = new List<ImportedBodyPart>(expectedBodyCount);
        for (var ordinal = 0; ordinal < expectedBodyCount; ordinal++)
        {
            bodyParts.Add(new ImportedBodyPart(
                bridgeComponentId,
                string.Empty,
                ordinal,
                sourceArtifactId,
                nativeTargetPath,
                entry.BodyCount));
        }

        restore = new GeometryCacheRestore(asset, bodyParts, entry with
        {
            LastValidatedAtUtc = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture),
        });
        diagnostic = "Geometry cache hit: " + entry.NativePartRelativePath;
        return true;
    }

    public bool Store(
        string bridgeComponentId,
        string sourceArtifactId,
        string stepPath,
        string nativePartPath,
        int bodyCount,
        out string diagnostic)
    {
        diagnostic = string.Empty;
        if (!File.Exists(stepPath) || !File.Exists(nativePartPath))
        {
            diagnostic = "The STEP or native Part is missing; cache was not written.";
            return false;
        }

        var stepSha = ComputeFileSha256(stepPath);
        var nativeSha = ComputeFileSha256(nativePartPath);
        var sourceFingerprint = ComputeSourceGeometryFingerprint(stepPath);
        try
        {
            Directory.CreateDirectory(StepDirectory);
            Directory.CreateDirectory(PartsDirectory);
            var stepName = SelectAvailableName(
                StepDirectory, Path.GetFileName(stepPath), ".step", stepSha);
            var nativeName = SelectAvailableName(
                PartsDirectory, Path.GetFileName(nativePartPath), ".sldprt", nativeSha);
            CommitFile(stepPath, Path.Combine(StepDirectory, stepName), stepSha);
            CommitFile(nativePartPath, Path.Combine(PartsDirectory, nativeName), nativeSha);

            lock (ManifestGate)
            {
                var existingManifest = ReadManifest();
                if (existingManifest is null && File.Exists(ManifestPath))
                {
                    diagnostic = "The existing geometry cache manifest is invalid; it was not overwritten.";
                    return false;
                }

                var manifest = existingManifest ?? new GeometryCacheManifest(
                    GeometryCacheManifest.CurrentSchemaVersion,
                    Array.Empty<GeometryCacheEntry>());
                var now = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
                var entries = manifest.Entries
                    .Where(item => !(string.Equals(item.SourceArtifactId, sourceArtifactId,
                                        StringComparison.Ordinal)
                                    && string.Equals(item.SourceGeometryFingerprint, sourceFingerprint,
                                        StringComparison.OrdinalIgnoreCase)
                                    && item.BodyCount == bodyCount))
                    .Append(new GeometryCacheEntry(
                        GeometryCacheManifest.CurrentSchemaVersion,
                        bridgeComponentId,
                        sourceArtifactId,
                        sourceFingerprint,
                        "Step/" + stepName,
                        stepSha,
                        "Parts/" + nativeName,
                        nativeSha,
                        bodyCount,
                        "Verified",
                        "Valid",
                        now,
                        now))
                    .ToArray();
                WriteManifest(new GeometryCacheManifest(
                    GeometryCacheManifest.CurrentSchemaVersion, entries));
            }

            diagnostic = "Geometry cache entry stored.";
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       or JsonException or ArgumentException)
        {
            diagnostic = "The geometry cache could not be written: " + ex.GetType().Name + ".";
            return false;
        }
    }

    public GeometryCacheManifest? ReadManifest()
    {
        try
        {
            if (!File.Exists(ManifestPath))
                return null;
            var manifest = JsonSerializer.Deserialize<GeometryCacheManifest>(
                File.ReadAllText(ManifestPath), JsonOptions);
            if (manifest is null
                || manifest.SchemaVersion != GeometryCacheManifest.CurrentSchemaVersion
                || manifest.Entries is null)
                return null;
            return manifest;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private void WriteManifest(GeometryCacheManifest manifest)
    {
        var directory = Path.GetDirectoryName(ManifestPath);
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);
        var temporary = ManifestPath + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(manifest, JsonOptions));
            File.Move(temporary, ManifestPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                try
                {
                    File.Delete(temporary);
                }
                catch
                {
                    // Best effort; the committed manifest remains intact.
                }
            }
        }
    }

    private string? ResolveRelative(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath))
            return null;
        var normalized = relativePath.Replace('/', Path.DirectorySeparatorChar);
        if (normalized.Split(Path.DirectorySeparatorChar)
            .Any(segment => string.Equals(segment, "..", StringComparison.Ordinal)))
            return null;
        var full = Path.GetFullPath(Path.Combine(_root, normalized));
        return full.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            ? full
            : null;
    }

    private static string SelectAvailableName(
        string directory,
        string originalName,
        string extension,
        string sha)
    {
        var safe = string.Concat(originalName.Select(character =>
            Path.GetInvalidFileNameChars().Contains(character) ? '_' : character));
        if (string.IsNullOrWhiteSpace(safe))
            safe = "asset";
        if (!safe.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
            safe += extension;
        var candidate = Path.Combine(directory, safe);
        if (!File.Exists(candidate) || HashMatches(candidate, sha))
            return safe;
        var stem = Path.GetFileNameWithoutExtension(safe);
        return stem + "-" + sha[..12] + extension;
    }

    private static void CommitFile(string source, string target, string expectedSha)
    {
        if (File.Exists(target) && HashMatches(target, expectedSha))
            return;
        var temporary = target + ".tmp-" + Guid.NewGuid().ToString("N");
        File.Copy(source, temporary, overwrite: true);
        File.Move(temporary, target, overwrite: true);
    }

    private static bool HashMatches(string path, string expected) =>
        string.Equals(ComputeFileSha256(path), expected, StringComparison.OrdinalIgnoreCase);
}
