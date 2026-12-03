using System.Security.Cryptography;
using System.Text.Json;

namespace EcadMcadBridge.Core.Packaging;

/// <summary>
/// Versioned package-level representation manifest. It keeps STEP identity, native artifact
/// identity, footprint provenance and database-record provenance separate, and it makes a
/// Geometryless component explicit instead of inventing a solid body for it.
/// </summary>
public sealed class PackageRepresentationManifest
{
    public const string SchemaName = "ecad-mcad-bridge/package-representation";

    public const string SchemaVersionValue = "1.0.0";

    public const string FileName = "representation.json";

    public string Schema { get; set; } = SchemaName;

    public string RepresentationSchemaVersion { get; set; } = SchemaVersionValue;

    public string PackageId { get; set; } = string.Empty;

    public RepresentationPackageFingerprint PackageFingerprint { get; set; } = new();

    public DateTimeOffset CreatedAtUtc { get; set; }

    public List<PackageRepresentationEntry> Components { get; set; } = new();
}

/// <summary>Package identity the representation manifest belongs to.</summary>
public sealed class RepresentationPackageFingerprint
{
    public string SourceDocumentSha256 { get; set; } = string.Empty;
}

/// <summary>Allowed representation kinds. A component has exactly one kind.</summary>
public static class RepresentationKinds
{
    public const string Part = "Part";
    public const string Subassembly = "Subassembly";
    public const string Geometryless = "Geometryless";
}

/// <summary>Geometry state. GeometryAbsent is never treated as a successful solid check.</summary>
public static class RepresentationGeometryStatuses
{
    public const string Solid = "Solid";
    public const string SolidAssembly = "SolidAssembly";
    public const string SolidFlattened = "SolidFlattened";
    public const string GeometryAbsent = "GeometryAbsent";
}

/// <summary>Independent provenance status for each provenance source.</summary>
public static class RepresentationProvenanceStatuses
{
    public const string Complete = "Complete";
    public const string Incomplete = "Incomplete";
    public const string NotApplicable = "NotApplicable";
}

/// <summary>One logical Altium component and its native SOLIDWORKS representation.</summary>
public sealed class PackageRepresentationEntry
{
    public string RepresentationSchemaVersion { get; set; } = PackageRepresentationManifest.SchemaVersionValue;

    public string ComponentId { get; set; } = string.Empty;

    public string Designator { get; set; } = string.Empty;

    public string Side { get; set; } = string.Empty;

    public string Footprint { get; set; } = string.Empty;

    public string StepSha256 { get; set; } = string.Empty;

    public string RepresentationKind { get; set; } = string.Empty;

    public string NativeArtifactPath { get; set; } = string.Empty;

    public string NativeArtifactSha256 { get; set; } = string.Empty;

    public int BodyCount { get; set; }

    public int NestedComponentCount { get; set; }

    public RepresentationBoundingBox? BoundingBox { get; set; }

    public string GeometryStatus { get; set; } = string.Empty;

    public string GeometryProvenance { get; set; } = string.Empty;

    public string? CalibrationId { get; set; }

    public string? FootprintProvenance { get; set; }

    public string DatabaseRecordProvenance { get; set; } = RepresentationProvenanceStatuses.NotApplicable;

    public string HeightStatus { get; set; } = string.Empty;

    public string ValidationStatus { get; set; } = string.Empty;

    public bool OccurrenceSupported { get; set; }

    /// <summary>
    /// Geometryless by contract: no body counts as geometry evidence and no bbox is invented.
    /// </summary>
    public bool IsGeometryless => string.Equals(
        RepresentationKind,
        RepresentationKinds.Geometryless,
        StringComparison.Ordinal);
}

/// <summary>Axis-aligned bounding box in millimetres.</summary>
public sealed class RepresentationBoundingBox
{
    public double MinX { get; set; }

    public double MinY { get; set; }

    public double MinZ { get; set; }

    public double MaxX { get; set; }

    public double MaxY { get; set; }

    public double MaxZ { get; set; }

    public bool IsFiniteOrdered =>
        new[] { MinX, MinY, MinZ, MaxX, MaxY, MaxZ }.All(double.IsFinite)
        && MinX <= MaxX
        && MinY <= MaxY
        && MinZ <= MaxZ;
}

/// <summary>Serialization, validation and atomic write for the representation manifest.</summary>
public static class PackageRepresentationManifestJson
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    public static string Serialize(PackageRepresentationManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        return JsonSerializer.Serialize(manifest, Options);
    }

    public static PackageRepresentationManifest Deserialize(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        return JsonSerializer.Deserialize<PackageRepresentationManifest>(json, Options)
               ?? throw new InvalidOperationException("The representation manifest is empty.");
    }

    /// <summary>Structural validation. Artifact bytes are checked separately.</summary>
    public static RepresentationValidationResult Validate(PackageRepresentationManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        var issues = new List<string>();
        if (!string.Equals(manifest.Schema, PackageRepresentationManifest.SchemaName, StringComparison.Ordinal))
            issues.Add("schema must be " + PackageRepresentationManifest.SchemaName + ".");
        if (!string.Equals(
                manifest.RepresentationSchemaVersion,
                PackageRepresentationManifest.SchemaVersionValue,
                StringComparison.Ordinal))
            issues.Add("representationSchemaVersion is not supported: " + manifest.RepresentationSchemaVersion + ".");
        if (string.IsNullOrWhiteSpace(manifest.PackageId))
            issues.Add("packageId is required.");
        if (!IsSha256(manifest.PackageFingerprint.SourceDocumentSha256))
            issues.Add("packageFingerprint.sourceDocumentSha256 must be lower-case SHA-256.");
        if (manifest.Components.Count == 0)
            issues.Add("components must not be empty.");

        var componentIds = new HashSet<string>(StringComparer.Ordinal);
        var designators = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in manifest.Components)
        {
            if (!componentIds.Add(entry.ComponentId))
                issues.Add("Duplicate componentId: " + entry.ComponentId + ".");
            if (!designators.Add(entry.Designator))
                issues.Add("Duplicate designator: " + entry.Designator + ".");
            issues.AddRange(ValidateEntry(entry));
        }

        return issues.Count == 0
            ? new RepresentationValidationResult(true, Array.Empty<string>())
            : new RepresentationValidationResult(false, issues);
    }

    /// <summary>Fail-closed stale-artifact check; a missing or changed native file is an error.</summary>
    public static RepresentationValidationResult ValidateArtifacts(PackageRepresentationManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        var issues = new List<string>();
        foreach (var entry in manifest.Components)
        {
            if (string.IsNullOrWhiteSpace(entry.NativeArtifactPath))
            {
                issues.Add(entry.Designator + ": nativeArtifactPath is required.");
                continue;
            }

            if (!File.Exists(entry.NativeArtifactPath))
            {
                issues.Add(entry.Designator + ": native artifact is missing.");
                continue;
            }

            string actual;
            try
            {
                actual = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(entry.NativeArtifactPath)))
                    .ToLowerInvariant();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                issues.Add(entry.Designator + ": native artifact could not be read for verification.");
                continue;
            }
            if (!string.Equals(actual, entry.NativeArtifactSha256, StringComparison.Ordinal))
                issues.Add(entry.Designator + ": native artifact SHA-256 does not match the manifest (stale artifact).");
        }

        return issues.Count == 0
            ? new RepresentationValidationResult(true, Array.Empty<string>())
            : new RepresentationValidationResult(false, issues);
    }

    /// <summary>Writes to a temporary file and replaces the target atomically.</summary>
    public static void WriteAtomic(string path, PackageRepresentationManifest manifest)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(manifest);
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var tempPath = fullPath + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(tempPath, Serialize(manifest));
            File.Move(tempPath, fullPath, true);
        }
        finally
        {
            if (File.Exists(tempPath))
                File.Delete(tempPath);
        }
    }

    /// <summary>Loads a manifest and rejects it when structural validation fails.</summary>
    public static PackageRepresentationManifest LoadValidated(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var manifest = Deserialize(File.ReadAllText(path));
        var result = Validate(manifest);
        if (!result.IsValid)
            throw new InvalidOperationException("Invalid representation manifest: " + string.Join(" ", result.Issues));
        return manifest;
    }

    private static IEnumerable<string> ValidateEntry(PackageRepresentationEntry entry)
    {
        var prefix = string.IsNullOrWhiteSpace(entry.Designator) ? "component" : entry.Designator;
        if (!string.Equals(
                entry.RepresentationSchemaVersion,
                PackageRepresentationManifest.SchemaVersionValue,
                StringComparison.Ordinal))
            yield return prefix + ": representationSchemaVersion is not supported.";
        if (string.IsNullOrWhiteSpace(entry.ComponentId))
            yield return prefix + ": componentId is required.";
        if (string.IsNullOrWhiteSpace(entry.Designator))
            yield return prefix + ": designator is required.";
        if (string.IsNullOrWhiteSpace(entry.Footprint))
            yield return prefix + ": footprint is required.";        if (entry.Side is not ("top" or "bottom"))
            yield return prefix + ": side must be top or bottom.";
        if (!IsSha256(entry.StepSha256))
            yield return prefix + ": stepSha256 must be lower-case SHA-256.";
        if (entry.RepresentationKind is not (RepresentationKinds.Part
            or RepresentationKinds.Subassembly
            or RepresentationKinds.Geometryless))
            yield return prefix + ": representationKind must be Part, Subassembly or Geometryless.";
        if (entry.GeometryStatus is not (RepresentationGeometryStatuses.Solid
            or RepresentationGeometryStatuses.SolidAssembly
            or RepresentationGeometryStatuses.SolidFlattened
            or RepresentationGeometryStatuses.GeometryAbsent))
            yield return prefix + ": geometryStatus is not supported.";
        if (entry.DatabaseRecordProvenance is not (RepresentationProvenanceStatuses.Complete
            or RepresentationProvenanceStatuses.Incomplete
            or RepresentationProvenanceStatuses.NotApplicable))
            yield return prefix + ": databaseRecordProvenance is not supported.";
        if (entry.CalibrationId is not null && !IsSha256(entry.CalibrationId))
            yield return prefix + ": calibrationId must be null or lower-case SHA-256.";
        if (entry.FootprintProvenance is not null && !IsSha256(entry.FootprintProvenance))
            yield return prefix + ": footprintProvenance must be null or lower-case SHA-256.";
        if (!IsSha256(entry.NativeArtifactSha256))
            yield return prefix + ": nativeArtifactSha256 must be lower-case SHA-256.";
        if (string.IsNullOrWhiteSpace(entry.NativeArtifactPath))
            yield return prefix + ": nativeArtifactPath is required.";
        if (string.IsNullOrWhiteSpace(entry.GeometryProvenance))
            yield return prefix + ": geometryProvenance is required.";
        if (string.IsNullOrWhiteSpace(entry.ValidationStatus))
            yield return prefix + ": validationStatus is required.";

        if (entry.IsGeometryless)
        {
            if (entry.BodyCount != 0 || entry.NestedComponentCount != 0)
                yield return prefix + ": Geometryless must have zero body and nested counts.";
            if (entry.BoundingBox is not null)
                yield return prefix + ": Geometryless must not carry a bounding box.";
            if (!string.Equals(
                    entry.GeometryStatus,
                    RepresentationGeometryStatuses.GeometryAbsent,
                    StringComparison.Ordinal))
                yield return prefix + ": Geometryless requires geometryStatus GeometryAbsent.";
        }
        else
        {
            if (entry.BodyCount < 1 && entry.NestedComponentCount < 1)
                yield return prefix + ": a geometric representation requires at least one body or nested component.";
            if (entry.BoundingBox is null || !entry.BoundingBox.IsFiniteOrdered)
                yield return prefix + ": a geometric representation requires a finite ordered bounding box.";
            if (string.Equals(entry.GeometryStatus, RepresentationGeometryStatuses.GeometryAbsent, StringComparison.Ordinal))
                yield return prefix + ": GeometryAbsent is only valid for RepresentationKind Geometryless.";
        }

        if (string.Equals(entry.RepresentationKind, RepresentationKinds.Subassembly, StringComparison.Ordinal)
            && entry.NestedComponentCount < 1)
            yield return prefix + ": Subassembly requires at least one nested component.";
        if (string.Equals(entry.RepresentationKind, RepresentationKinds.Part, StringComparison.Ordinal)
            && entry.NestedComponentCount != 0)
            yield return prefix + ": Part must not declare nested components.";
    }

    private static bool IsSha256(string value) =>
        value.Length == 64 && value.All(ch => ch is >= '0' and <= '9' or >= 'a' and <= 'f');
}

/// <summary>Manifest validation result.</summary>
public sealed record RepresentationValidationResult(bool IsValid, IReadOnlyList<string> Issues);
