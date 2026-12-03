using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EcadMcadBridge.Core.Diagnostics;
using EcadMcadBridge.Core.Model;

namespace EcadMcadBridge.Core.Placement;

/// <summary>
/// How the footprint identity in a calibration record was obtained. D-024 originally
/// required a library-level SDK ID; the Altium board API does not expose one for the
/// tested libraries, so the stable PcbLib package hash is the confirmed substitute.
/// </summary>
public enum FootprintCalibrationIdentityKind
{
    SdkFootprintUniqueId,
    PcbLibPackageSpecificHash,
}

/// <summary>
/// How the body identity in a calibration record was obtained. When the SDK exposes no
/// stable body ID, the exact STEP asset SHA-256 is the geometry identity.
/// </summary>
public enum FootprintCalibrationBodyIdentityKind
{
    SdkBodyUniqueId,
    StepAssetSha256,
}

/// <summary>
/// D-024 calibration record, schema 1.1.0. Schema 1.1.0 keeps the 1.0.0 keys and adds
/// explicit identity kinds and the observed/normalized model state. Production placement
/// remains disabled; this record is evidence, not authorization.
/// </summary>
public sealed record FootprintCalibrationRecord
{
    public const string SchemaVersionValue = "1.1.0";

    public string SchemaVersion { get; init; } = SchemaVersionValue;

    public string CalibrationId { get; init; } = string.Empty;

    public string FootprintSourceUniqueId { get; init; } = string.Empty;

    public FootprintCalibrationIdentityKind FootprintIdentityKind { get; init; }

    public string LibraryDocumentSha256 { get; init; } = string.Empty;

    public string BodyUniqueId { get; init; } = string.Empty;

    public FootprintCalibrationBodyIdentityKind BodyIdentityKind { get; init; }

    public int BodyOrdinal { get; init; }

    public string StepAssetSha256 { get; init; } = string.Empty;

    public int TopModelOriginOffsetIuX { get; init; }

    public int TopModelOriginOffsetIuY { get; init; }

    public double TopModelOriginOffsetMmX { get; init; }

    public double TopModelOriginOffsetMmY { get; init; }

    public int BottomModelOriginOffsetLocalIuX { get; init; }

    public int BottomModelOriginOffsetLocalIuY { get; init; }

    public double BottomModelOriginOffsetLocalMmX { get; init; }

    public double BottomModelOriginOffsetLocalMmY { get; init; }

    public int BottomModelOriginOffsetBoardIuX { get; init; }

    public int BottomModelOriginOffsetBoardIuY { get; init; }

    public double BottomModelOriginOffsetBoardMmX { get; init; }

    public double BottomModelOriginOffsetBoardMmY { get; init; }

    public ComponentModelRepresentation Representation { get; init; }

    public ComponentModelSourceOrigin SourceOrigin { get; init; }

    public ComponentModelAssetAcquisition AssetAcquisition { get; init; }

    public ComponentModelAssetFormat AssetFormat { get; init; }

    public ComponentModelStateSource ModelStateSource { get; init; }

    public double ModelStateRxDeg { get; init; }

    public double ModelStateRyDeg { get; init; }

    public double ModelStateRzDeg { get; init; }

    public double ModelStateDzMm { get; init; }

    public double NormalizedModelStateRzDeg { get; init; }

    public string FixtureId { get; init; } = string.Empty;

    public string AdVersion { get; init; } = string.Empty;

    public string MeasuredAtUtc { get; init; } = string.Empty;

    public string MethodVersion { get; init; } = string.Empty;

    public double ResidualMm { get; init; }

    public FootprintCalibrationKey Key =>
        new(FootprintSourceUniqueId, BodyUniqueId, BodyOrdinal, StepAssetSha256);

    /// <summary>Creates a copy with a recomputed canonical calibration ID.</summary>
    public FootprintCalibrationRecord WithComputedId() =>
        this with { CalibrationId = FootprintCalibrationJson.ComputeCalibrationId(this) };
}

/// <summary>The exact D-024 identity key.</summary>
public readonly record struct FootprintCalibrationKey(
    string FootprintSourceUniqueId,
    string BodyUniqueId,
    int BodyOrdinal,
    string StepAssetSha256);

/// <summary>Expected geometry identity used to detect stale records.</summary>
public sealed record FootprintCalibrationExpectation(
    string FootprintSourceUniqueId,
    string BodyUniqueId,
    int BodyOrdinal,
    string StepAssetSha256,
    string LibraryDocumentSha256);

/// <summary>One validation failure with a stable code and the field it belongs to.</summary>
public sealed record FootprintCalibrationIssue(string Code, string Field, string Message);

/// <summary>Validation outcome; no record is accepted with any issue.</summary>
public sealed record FootprintCalibrationValidationResult(
    bool IsValid,
    IReadOnlyList<FootprintCalibrationIssue> Issues)
{
    public static FootprintCalibrationValidationResult Valid { get; } =
        new(true, Array.Empty<FootprintCalibrationIssue>());

    public static FootprintCalibrationValidationResult Invalid(params FootprintCalibrationIssue[] issues) =>
        new(false, issues);
}

/// <summary>
/// Validates the D-024 1.1.0 research record. It never turns a calibration into an
/// authorization for production placement; SW-PLC-006/007 remain the production gate.
/// </summary>
public static class FootprintCalibrationValidator
{
    public const double LengthToleranceMm = 1e-9;
    public const double MaximumResidualMm = 0.001;

    public static FootprintCalibrationValidationResult Validate(
        FootprintCalibrationRecord record,
        FootprintCalibrationExpectation? expectation = null)
    {
        ArgumentNullException.ThrowIfNull(record);
        var issues = new List<FootprintCalibrationIssue>();

        if (!string.Equals(record.SchemaVersion, FootprintCalibrationRecord.SchemaVersionValue, StringComparison.Ordinal))
        {
            issues.Add(Issue(
                "CAL-001",
                nameof(record.SchemaVersion),
                "Unsupported calibration schema version: " + record.SchemaVersion + "."));
        }

        RequireText(issues, nameof(record.FootprintSourceUniqueId), record.FootprintSourceUniqueId);
        RequireText(issues, nameof(record.LibraryDocumentSha256), record.LibraryDocumentSha256);
        RequireText(issues, nameof(record.BodyUniqueId), record.BodyUniqueId);
        RequireText(issues, nameof(record.StepAssetSha256), record.StepAssetSha256);
        RequireText(issues, nameof(record.FixtureId), record.FixtureId);
        RequireText(issues, nameof(record.AdVersion), record.AdVersion);
        RequireText(issues, nameof(record.MethodVersion), record.MethodVersion);

        if (!IsSha256(record.LibraryDocumentSha256))
            issues.Add(Issue("CAL-002", nameof(record.LibraryDocumentSha256), "libraryDocumentSha256 must be lower-case hex SHA-256."));
        if (!IsSha256(record.StepAssetSha256))
            issues.Add(Issue("CAL-003", nameof(record.StepAssetSha256), "stepAssetSha256 must be lower-case hex SHA-256."));

        if (record.FootprintIdentityKind == FootprintCalibrationIdentityKind.PcbLibPackageSpecificHash)
        {
            if (record.FootprintSourceUniqueId.Length != 8
                || record.FootprintSourceUniqueId.Any(ch => !Uri.IsHexDigit(ch)))
            {
                issues.Add(Issue(
                    "CAL-004",
                    nameof(record.FootprintSourceUniqueId),
                    "A PcbLib package hash must be exactly 8 hexadecimal characters."));
            }
        }
        else if (record.FootprintIdentityKind != FootprintCalibrationIdentityKind.SdkFootprintUniqueId)
        {
            issues.Add(Issue("CAL-005", nameof(record.FootprintIdentityKind), "Unknown footprint identity kind."));
        }

        if (record.BodyIdentityKind == FootprintCalibrationBodyIdentityKind.StepAssetSha256)
        {
            if (!string.Equals(record.BodyUniqueId, record.StepAssetSha256, StringComparison.Ordinal))
            {
                issues.Add(Issue(
                    "CAL-006",
                    nameof(record.BodyUniqueId),
                    "A STEP-asset body identity must equal stepAssetSha256."));
            }
        }
        else if (record.BodyIdentityKind != FootprintCalibrationBodyIdentityKind.SdkBodyUniqueId)
        {
            issues.Add(Issue("CAL-007", nameof(record.BodyIdentityKind), "Unknown body identity kind."));
        }

        if (record.BodyOrdinal < 0)
            issues.Add(Issue("CAL-008", nameof(record.BodyOrdinal), "bodyOrdinal must be non-negative."));

        CheckPair(issues, nameof(record.TopModelOriginOffsetIuX), record.TopModelOriginOffsetIuX, record.TopModelOriginOffsetMmX);
        CheckPair(issues, nameof(record.TopModelOriginOffsetIuY), record.TopModelOriginOffsetIuY, record.TopModelOriginOffsetMmY);
        CheckPair(issues, nameof(record.BottomModelOriginOffsetLocalIuX), record.BottomModelOriginOffsetLocalIuX, record.BottomModelOriginOffsetLocalMmX);
        CheckPair(issues, nameof(record.BottomModelOriginOffsetLocalIuY), record.BottomModelOriginOffsetLocalIuY, record.BottomModelOriginOffsetLocalMmY);
        CheckPair(issues, nameof(record.BottomModelOriginOffsetBoardIuX), record.BottomModelOriginOffsetBoardIuX, record.BottomModelOriginOffsetBoardMmX);
        CheckPair(issues, nameof(record.BottomModelOriginOffsetBoardIuY), record.BottomModelOriginOffsetBoardIuY, record.BottomModelOriginOffsetBoardMmY);

        if (Math.Abs(record.BottomModelOriginOffsetBoardMmX - record.BottomModelOriginOffsetLocalMmX) > LengthToleranceMm)
        {
            issues.Add(Issue(
                "CAL-009",
                nameof(record.BottomModelOriginOffsetBoardMmX),
                "Bottom board X must equal bottom local X."));
        }

        if (Math.Abs(record.BottomModelOriginOffsetBoardMmY + record.BottomModelOriginOffsetLocalMmY) > LengthToleranceMm)
        {
            issues.Add(Issue(
                "CAL-010",
                nameof(record.BottomModelOriginOffsetBoardMmY),
                "Bottom board Y must be the negated bottom local Y."));
        }

        if (record.Representation != ComponentModelRepresentation.Generic)
            issues.Add(Issue("CAL-011", nameof(record.Representation), "Only Generic representation is supported."));
        if (record.SourceOrigin != ComponentModelSourceOrigin.Embedded)
            issues.Add(Issue("CAL-012", nameof(record.SourceOrigin), "Only Embedded source origin is supported."));
        if (record.AssetAcquisition != ComponentModelAssetAcquisition.SdkExport)
            issues.Add(Issue("CAL-013", nameof(record.AssetAcquisition), "Only SdkExport assets are supported."));
        if (record.AssetFormat != ComponentModelAssetFormat.StepAp214)
            issues.Add(Issue("CAL-014", nameof(record.AssetFormat), "Only step-ap214 assets are supported."));
        if (record.ModelStateSource != ComponentModelStateSource.PlacedBodyEffective)
            issues.Add(Issue("CAL-015", nameof(record.ModelStateSource), "Only PlacedBodyEffective state is supported."));

        if (!IsFinite(record.ModelStateRxDeg)
            || !IsFinite(record.ModelStateRyDeg)
            || !IsFinite(record.ModelStateRzDeg)
            || !IsFinite(record.ModelStateDzMm)
            || !IsFinite(record.NormalizedModelStateRzDeg))
        {
            issues.Add(Issue("CAL-016", nameof(record.ModelStateRxDeg), "Model state values must be finite."));
        }

        if (Math.Abs(AngleNormalizer.NormalizeDegrees(record.NormalizedModelStateRzDeg)) > LengthToleranceMm)
        {
            issues.Add(Issue(
                "CAL-017",
                nameof(record.NormalizedModelStateRzDeg),
                "The normalized bottom Rz must be zero; compound state is not calibrated."));
        }

        if (!DateTimeOffset.TryParseExact(
                record.MeasuredAtUtc,
                "yyyy-MM-ddTHH:mm:ssZ",
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out _))
        {
            issues.Add(Issue("CAL-018", nameof(record.MeasuredAtUtc), "measuredAtUtc must be yyyy-MM-ddTHH:mm:ssZ."));
        }

        if (!IsFinite(record.ResidualMm) || record.ResidualMm < 0 || record.ResidualMm > MaximumResidualMm)
        {
            issues.Add(Issue(
                "CAL-019",
                nameof(record.ResidualMm),
                "residualMm must be finite, non-negative and at most " +
                MaximumResidualMm.ToString(CultureInfo.InvariantCulture) + " mm."));
        }

        if (!IsSha256(record.CalibrationId))
        {
            issues.Add(Issue("CAL-020", nameof(record.CalibrationId), "calibrationId must be lower-case hex SHA-256."));
        }
        else
        {
            var computed = FootprintCalibrationJson.ComputeCalibrationId(record);
            if (!string.Equals(computed, record.CalibrationId, StringComparison.Ordinal))
                issues.Add(Issue("CAL-021", nameof(record.CalibrationId), "calibrationId does not match the canonical record."));
        }

        if (expectation is not null)
        {
            if (!string.Equals(record.FootprintSourceUniqueId, expectation.FootprintSourceUniqueId, StringComparison.Ordinal)
                || !string.Equals(record.BodyUniqueId, expectation.BodyUniqueId, StringComparison.Ordinal)
                || record.BodyOrdinal != expectation.BodyOrdinal
                || !string.Equals(record.StepAssetSha256, expectation.StepAssetSha256, StringComparison.Ordinal))
            {
                issues.Add(Issue("CAL-022", nameof(record.Key), "The calibration key does not match the current geometry identity."));
            }

            if (!string.Equals(record.LibraryDocumentSha256, expectation.LibraryDocumentSha256, StringComparison.Ordinal))
            {
                issues.Add(Issue(
                    "CAL-023",
                    nameof(record.LibraryDocumentSha256),
                    "libraryDocumentSha256 is stale for the current footprint library."));
            }
        }

        return issues.Count == 0
            ? FootprintCalibrationValidationResult.Valid
            : new FootprintCalibrationValidationResult(false, issues);
    }

    public static FootprintCalibrationValidationResult ValidateSet(IEnumerable<FootprintCalibrationRecord> records)
    {
        ArgumentNullException.ThrowIfNull(records);
        var issues = new List<FootprintCalibrationIssue>();
        var seen = new Dictionary<FootprintCalibrationKey, int>();
        var index = 0;
        foreach (var record in records)
        {
            index++;
            var result = Validate(record);
            issues.AddRange(result.Issues);
            if (seen.TryGetValue(record.Key, out var first))
            {
                issues.Add(Issue(
                    "CAL-024",
                    nameof(record.Key),
                    "Duplicate calibration key in record " + index.ToString(CultureInfo.InvariantCulture) +
                    "; first seen in record " + first.ToString(CultureInfo.InvariantCulture) + "."));
            }
            else
            {
                seen.Add(record.Key, index);
            }
        }

        return issues.Count == 0
            ? FootprintCalibrationValidationResult.Valid
            : new FootprintCalibrationValidationResult(false, issues);
    }

    private static void RequireText(List<FootprintCalibrationIssue> issues, string field, string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            issues.Add(Issue("CAL-025", field, field + " is required."));
    }

    private static void CheckPair(
        List<FootprintCalibrationIssue> issues,
        string field,
        int iu,
        double mm)
    {
        if (!IsFinite(mm))
        {
            issues.Add(Issue("CAL-026", field, field + " mm must be finite."));
            return;
        }

        if (Math.Abs(AltiumUnits.IuToMm(iu) - mm) > LengthToleranceMm)
            issues.Add(Issue("CAL-027", field, field + " IU and mm values are inconsistent."));
    }

    private static bool IsFinite(double value) => double.IsFinite(value);

    private static bool IsSha256(string value) =>
        value.Length == 64 && value.All(ch => ch is >= '0' and <= '9' or >= 'a' and <= 'f');

    private static FootprintCalibrationIssue Issue(string code, string field, string message) =>
        new(code, field, message);
}

/// <summary>Canonical JSON for a D-024 1.1.0 calibration record.</summary>
public static class FootprintCalibrationJson
{
    private static readonly JsonSerializerOptions ReadOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    public static string Serialize(FootprintCalibrationRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        var withId = string.IsNullOrEmpty(record.CalibrationId)
            ? record.WithComputedId()
            : record;
        return Write(withId, includeCalibrationId: true);
    }

    public static FootprintCalibrationRecord Deserialize(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        return new FootprintCalibrationRecord
        {
            SchemaVersion = GetString(root, "schemaVersion"),
            CalibrationId = GetString(root, "calibrationId"),
            FootprintSourceUniqueId = GetString(root, "footprintSourceUniqueId"),
            FootprintIdentityKind = ParseIdentityKind(GetString(root, "footprintIdentityKind")),
            LibraryDocumentSha256 = GetString(root, "libraryDocumentSha256"),
            BodyUniqueId = GetString(root, "bodyUniqueId"),
            BodyIdentityKind = ParseBodyIdentityKind(GetString(root, "bodyIdentityKind")),
            BodyOrdinal = root.GetProperty("bodyOrdinal").GetInt32(),
            StepAssetSha256 = GetString(root, "stepAssetSha256"),
            TopModelOriginOffsetIuX = root.GetProperty("topModelOriginOffsetIuX").GetInt32(),
            TopModelOriginOffsetIuY = root.GetProperty("topModelOriginOffsetIuY").GetInt32(),
            TopModelOriginOffsetMmX = root.GetProperty("topModelOriginOffsetMmX").GetDouble(),
            TopModelOriginOffsetMmY = root.GetProperty("topModelOriginOffsetMmY").GetDouble(),
            BottomModelOriginOffsetLocalIuX = root.GetProperty("bottomModelOriginOffsetLocalIuX").GetInt32(),
            BottomModelOriginOffsetLocalIuY = root.GetProperty("bottomModelOriginOffsetLocalIuY").GetInt32(),
            BottomModelOriginOffsetLocalMmX = root.GetProperty("bottomModelOriginOffsetLocalMmX").GetDouble(),
            BottomModelOriginOffsetLocalMmY = root.GetProperty("bottomModelOriginOffsetLocalMmY").GetDouble(),
            BottomModelOriginOffsetBoardIuX = root.GetProperty("bottomModelOriginOffsetBoardIuX").GetInt32(),
            BottomModelOriginOffsetBoardIuY = root.GetProperty("bottomModelOriginOffsetBoardIuY").GetInt32(),
            BottomModelOriginOffsetBoardMmX = root.GetProperty("bottomModelOriginOffsetBoardMmX").GetDouble(),
            BottomModelOriginOffsetBoardMmY = root.GetProperty("bottomModelOriginOffsetBoardMmY").GetDouble(),
            Representation = ParseRepresentation(GetString(root, "representation")),
            SourceOrigin = ParseSourceOrigin(GetString(root, "sourceOrigin")),
            AssetAcquisition = ParseAssetAcquisition(GetString(root, "assetAcquisition")),
            AssetFormat = ParseAssetFormat(GetString(root, "assetFormat")),
            ModelStateSource = ParseStateSource(GetString(root, "modelStateSource")),
            ModelStateRxDeg = root.GetProperty("modelStateRxDeg").GetDouble(),
            ModelStateRyDeg = root.GetProperty("modelStateRyDeg").GetDouble(),
            ModelStateRzDeg = root.GetProperty("modelStateRzDeg").GetDouble(),
            ModelStateDzMm = root.GetProperty("modelStateDzMm").GetDouble(),
            NormalizedModelStateRzDeg = root.GetProperty("normalizedModelStateRzDeg").GetDouble(),
            FixtureId = GetString(root, "fixtureId"),
            AdVersion = GetString(root, "adVersion"),
            MeasuredAtUtc = GetString(root, "measuredAtUtc"),
            MethodVersion = GetString(root, "methodVersion"),
            ResidualMm = root.GetProperty("residualMm").GetDouble(),
        };
    }

    public static string ComputeCalibrationId(FootprintCalibrationRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        var canonical = Write(record with { CalibrationId = string.Empty }, includeCalibrationId: false);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();
    }

    private static string Write(FootprintCalibrationRecord record, bool includeCalibrationId)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = false }))
        {
            writer.WriteStartObject();
            writer.WriteString("schemaVersion", record.SchemaVersion);
            if (includeCalibrationId)
                writer.WriteString("calibrationId", record.CalibrationId);
            writer.WriteString("footprintSourceUniqueId", record.FootprintSourceUniqueId);
            writer.WriteString("footprintIdentityKind", CatalogName(record.FootprintIdentityKind));
            writer.WriteString("libraryDocumentSha256", record.LibraryDocumentSha256);
            writer.WriteString("bodyUniqueId", record.BodyUniqueId);
            writer.WriteString("bodyIdentityKind", CatalogName(record.BodyIdentityKind));
            writer.WriteNumber("bodyOrdinal", record.BodyOrdinal);
            writer.WriteString("stepAssetSha256", record.StepAssetSha256);
            WriteIu(writer, "topModelOriginOffsetIuX", record.TopModelOriginOffsetIuX);
            WriteIu(writer, "topModelOriginOffsetIuY", record.TopModelOriginOffsetIuY);
            WriteMm(writer, "topModelOriginOffsetMmX", record.TopModelOriginOffsetMmX);
            WriteMm(writer, "topModelOriginOffsetMmY", record.TopModelOriginOffsetMmY);
            WriteIu(writer, "bottomModelOriginOffsetLocalIuX", record.BottomModelOriginOffsetLocalIuX);
            WriteIu(writer, "bottomModelOriginOffsetLocalIuY", record.BottomModelOriginOffsetLocalIuY);
            WriteMm(writer, "bottomModelOriginOffsetLocalMmX", record.BottomModelOriginOffsetLocalMmX);
            WriteMm(writer, "bottomModelOriginOffsetLocalMmY", record.BottomModelOriginOffsetLocalMmY);
            WriteIu(writer, "bottomModelOriginOffsetBoardIuX", record.BottomModelOriginOffsetBoardIuX);
            WriteIu(writer, "bottomModelOriginOffsetBoardIuY", record.BottomModelOriginOffsetBoardIuY);
            WriteMm(writer, "bottomModelOriginOffsetBoardMmX", record.BottomModelOriginOffsetBoardMmX);
            WriteMm(writer, "bottomModelOriginOffsetBoardMmY", record.BottomModelOriginOffsetBoardMmY);
            writer.WriteString("representation", CatalogName(record.Representation));
            writer.WriteString("sourceOrigin", CatalogName(record.SourceOrigin));
            writer.WriteString("assetAcquisition", CatalogName(record.AssetAcquisition));
            writer.WriteString("assetFormat", CatalogName(record.AssetFormat));
            writer.WriteString("modelStateSource", CatalogName(record.ModelStateSource));
            WriteMm(writer, "modelStateRxDeg", record.ModelStateRxDeg);
            WriteMm(writer, "modelStateRyDeg", record.ModelStateRyDeg);
            WriteMm(writer, "modelStateRzDeg", record.ModelStateRzDeg);
            WriteMm(writer, "modelStateDzMm", record.ModelStateDzMm);
            WriteMm(writer, "normalizedModelStateRzDeg", record.NormalizedModelStateRzDeg);
            writer.WriteString("fixtureId", record.FixtureId);
            writer.WriteString("adVersion", record.AdVersion);
            writer.WriteString("measuredAtUtc", record.MeasuredAtUtc);
            writer.WriteString("methodVersion", record.MethodVersion);
            WriteMm(writer, "residualMm", record.ResidualMm);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void WriteIu(Utf8JsonWriter writer, string name, int value) =>
        writer.WriteNumber(name, value);

    private static void WriteMm(Utf8JsonWriter writer, string name, double value)
    {
        writer.WritePropertyName(name);
        writer.WriteRawValue(value.ToString("F9", CultureInfo.InvariantCulture), skipInputValidation: true);
    }

    private static string GetString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;

    private static string CatalogName(FootprintCalibrationIdentityKind value) => value switch
    {
        FootprintCalibrationIdentityKind.SdkFootprintUniqueId => "sdk-footprint-unique-id",
        FootprintCalibrationIdentityKind.PcbLibPackageSpecificHash => "pcblib-package-specific-hash",
        _ => "unknown",
    };

    private static string CatalogName(FootprintCalibrationBodyIdentityKind value) => value switch
    {
        FootprintCalibrationBodyIdentityKind.SdkBodyUniqueId => "sdk-body-unique-id",
        FootprintCalibrationBodyIdentityKind.StepAssetSha256 => "step-asset-sha256",
        _ => "unknown",
    };

    private static string CatalogName(ComponentModelRepresentation value) => value switch
    {
        ComponentModelRepresentation.Generic => "generic",
        ComponentModelRepresentation.Native => "native",
        _ => "unknown",
    };

    private static string CatalogName(ComponentModelSourceOrigin value) => value switch
    {
        ComponentModelSourceOrigin.Embedded => "embedded",
        ComponentModelSourceOrigin.Native => "native",
        ComponentModelSourceOrigin.Linked => "linked",
        _ => "unknown",
    };

    private static string CatalogName(ComponentModelAssetAcquisition value) => value switch
    {
        ComponentModelAssetAcquisition.SdkExport => "sdk-export",
        ComponentModelAssetAcquisition.SourceCopyVerified => "source-copy-verified",
        ComponentModelAssetAcquisition.NotAcquired => "not-acquired",
        _ => "unknown",
    };

    private static string CatalogName(ComponentModelAssetFormat value) => value switch
    {
        ComponentModelAssetFormat.StepAp214 => "step-ap214",
        ComponentModelAssetFormat.ParasolidXT => "parasolid-xt",
        _ => "unknown",
    };

    private static string CatalogName(ComponentModelStateSource value) => value switch
    {
        ComponentModelStateSource.PlacedBodyEffective => "placed-body-effective",
        ComponentModelStateSource.SourceFootprint => "source-footprint",
        _ => "unknown",
    };

    private static FootprintCalibrationIdentityKind ParseIdentityKind(string value) => value switch
    {
        "sdk-footprint-unique-id" => FootprintCalibrationIdentityKind.SdkFootprintUniqueId,
        "pcblib-package-specific-hash" => FootprintCalibrationIdentityKind.PcbLibPackageSpecificHash,
        _ => (FootprintCalibrationIdentityKind)(-1),
    };

    private static FootprintCalibrationBodyIdentityKind ParseBodyIdentityKind(string value) => value switch
    {
        "sdk-body-unique-id" => FootprintCalibrationBodyIdentityKind.SdkBodyUniqueId,
        "step-asset-sha256" => FootprintCalibrationBodyIdentityKind.StepAssetSha256,
        _ => (FootprintCalibrationBodyIdentityKind)(-1),
    };

    private static ComponentModelRepresentation ParseRepresentation(string value) => value switch
    {
        "generic" => ComponentModelRepresentation.Generic,
        "native" => ComponentModelRepresentation.Native,
        _ => ComponentModelRepresentation.Unknown,
    };

    private static ComponentModelSourceOrigin ParseSourceOrigin(string value) => value switch
    {
        "embedded" => ComponentModelSourceOrigin.Embedded,
        "native" => ComponentModelSourceOrigin.Native,
        "linked" => ComponentModelSourceOrigin.Linked,
        _ => ComponentModelSourceOrigin.Unknown,
    };

    private static ComponentModelAssetAcquisition ParseAssetAcquisition(string value) => value switch
    {
        "sdk-export" => ComponentModelAssetAcquisition.SdkExport,
        "source-copy-verified" => ComponentModelAssetAcquisition.SourceCopyVerified,
        "not-acquired" => ComponentModelAssetAcquisition.NotAcquired,
        _ => ComponentModelAssetAcquisition.Unknown,
    };

    private static ComponentModelAssetFormat ParseAssetFormat(string value) => value switch
    {
        "step-ap214" => ComponentModelAssetFormat.StepAp214,
        "parasolid-xt" => ComponentModelAssetFormat.ParasolidXT,
        _ => (ComponentModelAssetFormat)(-1),
    };

    private static ComponentModelStateSource ParseStateSource(string value) => value switch
    {
        "placed-body-effective" => ComponentModelStateSource.PlacedBodyEffective,
        "source-footprint" => ComponentModelStateSource.SourceFootprint,
        _ => ComponentModelStateSource.Unknown,
    };
}
