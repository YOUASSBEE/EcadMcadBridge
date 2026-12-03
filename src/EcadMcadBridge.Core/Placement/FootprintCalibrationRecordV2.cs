using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using EcadMcadBridge.Core.Model;

namespace EcadMcadBridge.Core.Placement;

/// <summary>
/// Versioned schema 2.0 calibration record. It stores the body-centre transform contract
/// (BRIDGE-000114) and explicit provenance. It is not read by the production builder unless
/// the caller supplies a qualified catalog and explicitly enables Bottom placement.
/// </summary>
public sealed class FootprintCalibrationRecordV2
{
    public const string SchemaVersionValue = "2.0.0";
    public const string QualifiedStatus = "qualified";
    public const string ResearchOnlyStatus = "research-only";
    public const string BlockedStatus = "blocked";

    public string SchemaVersion { get; set; } = SchemaVersionValue;
    public string CalibrationId { get; set; } = string.Empty;
    public string Footprint { get; set; } = string.Empty;
    public string FootprintSourceUniqueId { get; set; } = string.Empty;
    public string FootprintIdentityKind { get; set; } = string.Empty;
    public string LibraryDocumentSha256 { get; set; } = string.Empty;
    public string StepAssetSha256 { get; set; } = string.Empty;
    public string BodyIdentityKind { get; set; } = string.Empty;
    public int BodyOrdinal { get; set; }
    public double[] ModelRotation { get; set; } = Array.Empty<double>();
    public double[] SourceEulerDeg { get; set; } = Array.Empty<double>();
    public string EulerOrder { get; set; } = "Rz*Ry*Rx";
    public double[] BodyCenterModelMm { get; set; } = Array.Empty<double>();
    public double[] BodyCenterLocalMm { get; set; } = Array.Empty<double>();
    public double[] FootprintOriginBoardMm { get; set; } = Array.Empty<double>();
    public double[] ModelOriginBoardMm { get; set; } = Array.Empty<double>();
    public double[]? TopTransform { get; set; }
    public double[] BottomTransform { get; set; } = Array.Empty<double>();
    public double ThicknessMm { get; set; }
    public double TopSurfaceZMm { get; set; }
    public double BottomSurfaceZMm { get; set; }
    public int LandmarkCount { get; set; }
    public double MaxLandmarkResidualMm { get; set; }
    public double ReopenMaxLandmarkResidualMm { get; set; }
    public bool SaveReopen { get; set; }
    public string FixtureId { get; set; } = string.Empty;
    public string AdVersion { get; set; } = string.Empty;
    public string MeasuredAtUtc { get; set; } = string.Empty;
    public string MethodVersion { get; set; } = string.Empty;
    public string? Preserves { get; set; }
    public string? Corrects { get; set; }
    public string? Supersedes { get; set; }
    public string Status { get; set; } = ResearchOnlyStatus;

    [JsonIgnore]
    public FootprintCalibrationKeyV2 Key =>
        new(Footprint, StepAssetSha256, BodyOrdinal);

    public FootprintCalibrationRecordV2 WithComputedId()
    {
        var copy = (FootprintCalibrationRecordV2)MemberwiseClone();
        copy.CalibrationId = FootprintCalibrationV2Json.ComputeCalibrationId(copy);
        return copy;
    }

    public ModelRotation GetModelRotation() =>
        global::EcadMcadBridge.Core.Placement.ModelRotation.FromMatrix(ModelRotation);

    public Matrix4x4D GetBottomTransform() => ToMatrix(BottomTransform);

    public Matrix4x4D? GetTopTransform() => TopTransform is { Length: 16 } ? ToMatrix(TopTransform) : null;

    public Vector3Mm GetBodyCenterModel() => ToVector(BodyCenterModelMm);

    public Vector3Mm GetBodyCenterLocal() => ToVector(BodyCenterLocalMm);

    public Vector2Mm GetFootprintOrigin() => new(FootprintOriginBoardMm[0], FootprintOriginBoardMm[1]);

    public Vector2Mm GetModelOrigin() => new(ModelOriginBoardMm[0], ModelOriginBoardMm[1]);

    private static Matrix4x4D ToMatrix(IReadOnlyList<double> values) =>
        new(
            values[0], values[1], values[2], values[3],
            values[4], values[5], values[6], values[7],
            values[8], values[9], values[10], values[11],
            values[12], values[13], values[14], values[15]);

    private static Vector3Mm ToVector(IReadOnlyList<double> values) =>
        new(values[0], values[1], values[2]);
}

/// <summary>Schema 2.0 identity key.</summary>
public readonly record struct FootprintCalibrationKeyV2(string Footprint, string StepAssetSha256, int BodyOrdinal);

/// <summary>Canonical serialization and validation for schema 2.0 records.</summary>
public static class FootprintCalibrationV2Json
{
    public const double LandmarkToleranceMm = 0.001;
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    public static string Serialize(FootprintCalibrationRecordV2 record)
    {
        ArgumentNullException.ThrowIfNull(record);
        var withId = string.IsNullOrWhiteSpace(record.CalibrationId)
            ? record.WithComputedId()
            : record;
        return JsonSerializer.Serialize(withId, Options);
    }

    public static FootprintCalibrationRecordV2 Deserialize(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        return JsonSerializer.Deserialize<FootprintCalibrationRecordV2>(json, Options)
               ?? throw new InvalidOperationException("The calibration record is empty.");
    }

    public static string ComputeCalibrationId(FootprintCalibrationRecordV2 record)
    {
        ArgumentNullException.ThrowIfNull(record);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(CanonicalString(record))))
            .ToLowerInvariant();
    }

    public static FootprintCalibrationValidationResultV2 Validate(FootprintCalibrationRecordV2 record)
    {
        ArgumentNullException.ThrowIfNull(record);
        var issues = new List<string>();
        if (!string.Equals(record.SchemaVersion, FootprintCalibrationRecordV2.SchemaVersionValue, StringComparison.Ordinal))
            issues.Add("Unsupported schemaVersion: " + record.SchemaVersion + ".");

        Require(issues, nameof(record.Footprint), record.Footprint);
        Require(issues, nameof(record.FootprintSourceUniqueId), record.FootprintSourceUniqueId);
        Require(issues, nameof(record.FootprintIdentityKind), record.FootprintIdentityKind);
        Require(issues, nameof(record.LibraryDocumentSha256), record.LibraryDocumentSha256);
        Require(issues, nameof(record.StepAssetSha256), record.StepAssetSha256);
        Require(issues, nameof(record.BodyIdentityKind), record.BodyIdentityKind);
        Require(issues, nameof(record.FixtureId), record.FixtureId);
        Require(issues, nameof(record.AdVersion), record.AdVersion);
        Require(issues, nameof(record.MethodVersion), record.MethodVersion);
        if (!IsSha256(record.LibraryDocumentSha256) || !IsSha256(record.StepAssetSha256))
            issues.Add("Library and STEP identities must be lower-case SHA-256.");
        if (!string.Equals(record.BodyIdentityKind, "step-asset-sha256", StringComparison.Ordinal)
            || !string.Equals(record.FootprintIdentityKind, "pcblib-package-specific-hash", StringComparison.Ordinal))
            issues.Add("Schema 2.0 requires step-asset-sha256 and pcblib-package-specific-hash identity kinds.");

        if (record.BodyOrdinal < 0)
            issues.Add("bodyOrdinal must be non-negative.");
        if (!IsRotation(record.ModelRotation))
            issues.Add("modelRotation must be a finite orthonormal 3x3 matrix with determinant +1.");
        if (record.SourceEulerDeg.Length != 3 || record.SourceEulerDeg.Any(value => !double.IsFinite(value)))
            issues.Add("sourceEulerDeg must contain three finite values.");
        if (!string.Equals(record.EulerOrder, "Rz*Ry*Rx", StringComparison.Ordinal))
            issues.Add("eulerOrder must be Rz*Ry*Rx.");
        if (!IsVector(record.BodyCenterModelMm) || !IsVector(record.BodyCenterLocalMm))
            issues.Add("Body centres must be finite 3D vectors.");
        if (!IsVector2(record.FootprintOriginBoardMm) || !IsVector2(record.ModelOriginBoardMm))
            issues.Add("Footprint and model origins must be finite 2D vectors.");
        if (!IsRigid(record.BottomTransform))
            issues.Add("bottomTransform must be a finite rigid 4x4 matrix.");
        if (record.TopTransform is not null && !IsRigid(record.TopTransform))
            issues.Add("topTransform must be null or a finite rigid 4x4 matrix.");
        if (!double.IsFinite(record.ThicknessMm) || record.ThicknessMm <= 0)
            issues.Add("thicknessMm must be finite and positive.");
        if (!double.IsFinite(record.TopSurfaceZMm) || !double.IsFinite(record.BottomSurfaceZMm)
            || record.TopSurfaceZMm <= record.BottomSurfaceZMm)
            issues.Add("PCB surfaces must be finite with top > bottom.");
        if (Math.Abs(record.TopSurfaceZMm + record.BottomSurfaceZMm) > 1e-9
            || Math.Abs(record.TopSurfaceZMm - record.BottomSurfaceZMm - record.ThicknessMm) > 1e-9)
            issues.Add("PCB surfaces must be symmetric around Z=0 and match thickness.");

        if (record.LandmarkCount < 3)
            issues.Add("At least three landmarks are required.");
        if (!double.IsFinite(record.MaxLandmarkResidualMm)
            || record.MaxLandmarkResidualMm < 0
            || record.MaxLandmarkResidualMm > LandmarkToleranceMm)
            issues.Add("maxLandmarkResidualMm exceeds the 0.001 mm tolerance.");
        if (!double.IsFinite(record.ReopenMaxLandmarkResidualMm)
            || record.ReopenMaxLandmarkResidualMm < 0
            || record.ReopenMaxLandmarkResidualMm > LandmarkToleranceMm)
            issues.Add("reopenMaxLandmarkResidualMm exceeds the 0.001 mm tolerance.");
        if (!record.SaveReopen)
            issues.Add("saveReopen evidence is required.");
        if (!DateTimeOffset.TryParseExact(
                record.MeasuredAtUtc,
                "yyyy-MM-ddTHH:mm:ssZ",
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out _))
        {
            issues.Add("measuredAtUtc must be yyyy-MM-ddTHH:mm:ssZ.");
        }

        if (record.Status is not (FootprintCalibrationRecordV2.QualifiedStatus
            or FootprintCalibrationRecordV2.ResearchOnlyStatus
            or FootprintCalibrationRecordV2.BlockedStatus))
        {
            issues.Add("status must be qualified, research-only or blocked.");
        }

        if (!IsSha256(record.CalibrationId))
        {
            issues.Add("calibrationId must be lower-case SHA-256.");
        }
        else if (!string.Equals(ComputeCalibrationId(record), record.CalibrationId, StringComparison.Ordinal))
        {
            issues.Add("calibrationId does not match the canonical fields.");
        }

        return issues.Count == 0
            ? new FootprintCalibrationValidationResultV2(true, Array.Empty<string>())
            : new FootprintCalibrationValidationResultV2(false, issues);
    }

    public static FootprintCalibrationValidationResultV2 ValidateSet(IEnumerable<FootprintCalibrationRecordV2> records)
    {
        ArgumentNullException.ThrowIfNull(records);
        var issues = new List<string>();
        var seen = new HashSet<FootprintCalibrationKeyV2>();
        foreach (var record in records)
        {
            var result = Validate(record);
            issues.AddRange(result.Issues);
            if (!seen.Add(record.Key))
                issues.Add("Duplicate schema 2.0 calibration key: " + record.Key + ".");
        }

        return issues.Count == 0
            ? new FootprintCalibrationValidationResultV2(true, Array.Empty<string>())
            : new FootprintCalibrationValidationResultV2(false, issues);
    }

    private static string CanonicalString(FootprintCalibrationRecordV2 r)
    {
        var values = new[]
        {
            r.SchemaVersion,
            r.Footprint,
            r.FootprintSourceUniqueId,
            r.FootprintIdentityKind,
            r.LibraryDocumentSha256,
            r.StepAssetSha256,
            r.BodyIdentityKind,
            r.BodyOrdinal.ToString(CultureInfo.InvariantCulture),
            Numbers(r.ModelRotation),
            Numbers(r.SourceEulerDeg),
            r.EulerOrder,
            Numbers(r.BodyCenterModelMm),
            Numbers(r.BodyCenterLocalMm),
            Numbers(r.FootprintOriginBoardMm),
            Numbers(r.ModelOriginBoardMm),
            r.TopTransform is null ? "null" : Numbers(r.TopTransform),
            Numbers(r.BottomTransform),
            Mm(r.ThicknessMm),
            Mm(r.TopSurfaceZMm),
            Mm(r.BottomSurfaceZMm),
            r.LandmarkCount.ToString(CultureInfo.InvariantCulture),
            Mm(r.MaxLandmarkResidualMm),
            Mm(r.ReopenMaxLandmarkResidualMm),
            r.SaveReopen ? "true" : "false",
            r.FixtureId,
            r.AdVersion,
            r.MeasuredAtUtc,
            r.MethodVersion,
            r.Preserves ?? string.Empty,
            r.Corrects ?? string.Empty,
            r.Supersedes ?? string.Empty,
            r.Status,
        };
        return string.Join("\u001f", values);
    }

    private static string Numbers(IEnumerable<double> values) =>
        string.Join(",", values.Select(Mm));

    private static string Mm(double value) => value.ToString("F9", CultureInfo.InvariantCulture);

    private static bool IsRotation(IReadOnlyList<double> values)
    {
        try
        {
            ModelRotation.FromMatrix(values);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static bool IsRigid(IReadOnlyList<double> values)
    {
        if (values.Count != 16 || values.Any(value => !double.IsFinite(value)))
            return false;
        var matrix = new Matrix4x4D(
            values[0], values[1], values[2], values[3],
            values[4], values[5], values[6], values[7],
            values[8], values[9], values[10], values[11],
            values[12], values[13], values[14], values[15]);
        return matrix.TryInvertRigid(out _);
    }

    private static bool IsVector(IReadOnlyList<double> values) =>
        values.Count == 3 && values.All(double.IsFinite);

    private static bool IsVector2(IReadOnlyList<double> values) =>
        values.Count == 2 && values.All(double.IsFinite);

    private static bool IsSha256(string value) =>
        value.Length == 64 && value.All(ch => ch is >= '0' and <= '9' or >= 'a' and <= 'f');

    private static void Require(List<string> issues, string field, string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            issues.Add(field + " is required.");
    }
}

/// <summary>Schema 2.0 validation result.</summary>
public sealed record FootprintCalibrationValidationResultV2(bool IsValid, IReadOnlyList<string> Issues);

/// <summary>
/// Qualified calibration catalog used by the explicit Bottom placement engine. A record is
/// matchable only when its status is qualified and the footprint/asset/body key is exact.
/// </summary>
public sealed class FootprintCalibrationCatalog
{
    private readonly Dictionary<FootprintCalibrationKeyV2, FootprintCalibrationRecordV2> _byKey;

    private FootprintCalibrationCatalog(IReadOnlyList<FootprintCalibrationRecordV2> records)
    {
        Records = records;
        _byKey = records
            .Where(record => string.Equals(record.Status, FootprintCalibrationRecordV2.QualifiedStatus, StringComparison.Ordinal))
            .GroupBy(record => record.Key)
            .ToDictionary(group => group.Key, group => group.First());
    }

    public IReadOnlyList<FootprintCalibrationRecordV2> Records { get; }

    public static FootprintCalibrationCatalog FromRecords(IEnumerable<FootprintCalibrationRecordV2> records)
    {
        ArgumentNullException.ThrowIfNull(records);
        var array = records.ToArray();
        var validation = FootprintCalibrationV2Json.ValidateSet(array);
        if (!validation.IsValid)
            throw new ArgumentException("Invalid calibration catalog: " + string.Join("; ", validation.Issues));
        return new FootprintCalibrationCatalog(array);
    }

    public static FootprintCalibrationCatalog Load(IEnumerable<string> jsonFiles)
    {
        ArgumentNullException.ThrowIfNull(jsonFiles);
        return FromRecords(jsonFiles.Select(path =>
            FootprintCalibrationV2Json.Deserialize(File.ReadAllText(path))));
    }

    public bool TryMatch(
        string footprint,
        string stepAssetSha256,
        int bodyOrdinal,
        out FootprintCalibrationRecordV2? record)
    {
        record = null;
        if (string.IsNullOrWhiteSpace(footprint) || string.IsNullOrWhiteSpace(stepAssetSha256))
            return false;
        return _byKey.TryGetValue(
            new FootprintCalibrationKeyV2(footprint, stepAssetSha256, bodyOrdinal),
            out record);
    }
}

/// <summary>A parsed calibration document; exactly one schema version is populated.</summary>
public sealed record FootprintCalibrationDocument(
    FootprintCalibrationRecord? V1,
    FootprintCalibrationRecordV2? V2)
{
    public string SchemaVersion => V1?.SchemaVersion ?? V2?.SchemaVersion ?? string.Empty;
}

/// <summary>Explicit schema-version dispatch; unknown versions are rejected without downgrade.</summary>
public static class FootprintCalibrationVersionReader
{
    public static FootprintCalibrationDocument Read(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("schemaVersion", out var versionElement)
            || versionElement.ValueKind != JsonValueKind.String)
            throw new InvalidOperationException("Calibration document has no string schemaVersion.");
        return versionElement.GetString() switch
        {
            "1.1.0" => new FootprintCalibrationDocument(FootprintCalibrationJson.Deserialize(json), null),
            "2.0.0" => new FootprintCalibrationDocument(null, FootprintCalibrationV2Json.Deserialize(json)),
            var version => throw new InvalidOperationException("Unsupported calibration schemaVersion: " + version + "."),
        };
    }
}