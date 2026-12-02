using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace EcadMcadBridge.SolidWorks.Assemblies;

/// <summary>Axis-aligned bounding box in millimetres.</summary>
public sealed record StepBoundingBox(
    double MinX,
    double MinY,
    double MinZ,
    double MaxX,
    double MaxY,
    double MaxZ);

/// <summary>Geometric facts extracted from a STEP file by the parser adapter.</summary>
public sealed record StepGeometryInfo(
    string Schema,
    string Units,
    int BodyCount,
    IReadOnlyList<string> RepresentationTypes,
    StepBoundingBox? BoundingBox,
    int PointCount);

/// <summary>Result of structural/geometric STEP parsing.</summary>
public sealed record StepParseResult(
    bool Success,
    StepGeometryInfo? Geometry,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Warnings);

/// <summary>
/// Isolated STEP parser adapter contract. A real geometry kernel can replace the default structural
/// parser without changing the pipeline, the artifact store or Apply.
/// </summary>
public interface IStepGeometryParser
{
    string KernelIdentity { get; }

    string KernelVersion { get; }

    StepParseResult Parse(string stepText);
}

/// <summary>
/// In-repository STEP (ISO 10303-21) structural parser. It validates the envelope, schema, entity
/// references, units, geometric bodies and point coordinates, and extracts a bounding box and body
/// count. It does not perform B-rep topological/watertightness checks: that requires a geometry kernel
/// dependency which is not part of this repository (documented in the BRIDGE-000080 report).
/// </summary>
public sealed class StepStructuralParser : IStepGeometryParser
{
    private static readonly HashSet<string> SupportedSchemas = new(StringComparer.OrdinalIgnoreCase)
    {
        "AUTOMOTIVE_DESIGN",
        "AUTOMOTIVE_DESIGN_CC2",
        "CONFIG_CONTROL_DESIGN",
        "AP242_MANAGED_MODEL_BASED_3D_ENGINEERING",
    };

    private static readonly HashSet<string> BodyTypes = new(StringComparer.Ordinal)
    {
        "MANIFOLD_SOLID_BREP",
        "BREP_WITH_VOIDS",
        "FACETED_BREP",
    };

    private static readonly Regex EntityPattern = new(
        @"#(?<id>\d+)\s*=\s*(?<type>[A-Z0-9_]+)\s*\(",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex SchemaPattern = new(
        @"FILE_SCHEMA\s*\(\s*\(\s*'(?<schema>[^']+)'",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    public string KernelIdentity => "ecad-mcad-bridge.step-structural-parser";

    public string KernelVersion => "1.0.0";

    public StepParseResult Parse(string stepText)
    {
        var errors = new List<string>();
        var warnings = new List<string>();
        if (string.IsNullOrWhiteSpace(stepText))
            return new StepParseResult(false, null, new[] { "The STEP file is empty." }, warnings);

        var normalized = stepText.Replace("\r\n", "\n").Replace('\r', '\n');
        if (!normalized.Contains("ISO-10303-21;", StringComparison.Ordinal)
            || !normalized.Contains("END-ISO-10303-21;", StringComparison.Ordinal)
            || !normalized.Contains("DATA;", StringComparison.Ordinal))
        {
            return new StepParseResult(false, null, new[] { "The STEP envelope is incomplete." }, warnings);
        }

        var schemaMatch = SchemaPattern.Match(normalized);
        var schema = schemaMatch.Success ? schemaMatch.Groups["schema"].Value.Split(' ')[0] : string.Empty;
        if (string.IsNullOrWhiteSpace(schema))
            return new StepParseResult(false, null, new[] { "FILE_SCHEMA is missing." }, warnings);
        if (!SupportedSchemas.Contains(schema))
            return new StepParseResult(false, null, new[] { "Unsupported STEP schema: " + schema + "." }, warnings);

        var dataStart = normalized.IndexOf("DATA;", StringComparison.Ordinal);
        var dataEnd = normalized.IndexOf("ENDSEC;", dataStart, StringComparison.Ordinal);
        if (dataEnd < 0)
            return new StepParseResult(false, null, new[] { "The DATA section is not terminated." }, warnings);
        var data = normalized[(dataStart + "DATA;".Length)..dataEnd];

        var entities = ParseEntities(data, errors);
        if (errors.Count > 0)
            return new StepParseResult(false, null, errors, warnings);

        foreach (var entity in entities.Values)
        {
            foreach (var reference in entity.References)
            {
                if (!entities.ContainsKey(reference))
                    errors.Add("Entity #" + reference + " is referenced but not defined.");
            }
        }

        var units = ResolveUnits(data, errors);
        var bodies = entities.Values.Count(item => BodyTypes.Contains(item.Type));
        if (bodies == 0)
            errors.Add("The STEP file contains no manifold solid bodies.");
        var points = entities.Values
            .Where(item => string.Equals(item.Type, "CARTESIAN_POINT", StringComparison.Ordinal))
            .Select(item => TryReadPoint(item.Arguments, out var point) ? (ok: true, point) : (ok: false, point: default))
            .Where(item => item.ok)
            .Select(item => item.point)
            .ToArray();
        if (points.Length == 0)
            errors.Add("The STEP file contains no cartesian points.");
        if (errors.Count > 0)
            return new StepParseResult(false, null, errors, warnings);

        var box = new StepBoundingBox(
            points.Min(item => item.X) * units.ScaleToMm,
            points.Min(item => item.Y) * units.ScaleToMm,
            points.Min(item => item.Z) * units.ScaleToMm,
            points.Max(item => item.X) * units.ScaleToMm,
            points.Max(item => item.Y) * units.ScaleToMm,
            points.Max(item => item.Z) * units.ScaleToMm);
        var types = entities.Values
            .Select(item => item.Type)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(item => item, StringComparer.Ordinal)
            .ToArray();
        return new StepParseResult(
            true,
            new StepGeometryInfo(schema, units.Name, bodies, types, box, points.Length),
            Array.Empty<string>(),
            warnings);
    }

    private static Dictionary<int, StepEntity> ParseEntities(string data, List<string> errors)
    {
        var result = new Dictionary<int, StepEntity>();
        var position = 0;
        while (position < data.Length)
        {
            var semicolon = FindStatementEnd(data, position);
            if (semicolon < 0)
                break;
            var statement = data[position..semicolon].Trim();
            position = semicolon + 1;
            if (statement.Length == 0)
                continue;
            var match = EntityPattern.Match(statement);
            if (!match.Success)
            {
                // Complex entity instances (#id = (TYPE(...) TYPE(...))) are common for units. They are
                // registered as a placeholder so their references stay resolvable; unit detection scans
                // the raw DATA text separately.
                var complex = Regex.Match(
                    statement,
                    @"^#(?<id>\d+)\s*=\s*\((?<body>.*)\)\s*$",
                    RegexOptions.CultureInvariant | RegexOptions.Singleline);
                if (complex.Success
                    && int.TryParse(complex.Groups["id"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var complexId))
                {
                    var complexBody = complex.Groups["body"].Value;
                    var complexReferences = Regex.Matches(complexBody, @"#(\d+)", RegexOptions.CultureInvariant)
                        .Select(item => int.Parse(item.Groups[1].Value, CultureInfo.InvariantCulture))
                        .ToArray();
                    if (!result.TryAdd(complexId, new StepEntity(complexId, "COMPLEX", complexBody, complexReferences)))
                        errors.Add("The STEP file defines entity #" + complexId + " more than once.");
                    continue;
                }

                if (statement.TrimStart().StartsWith("#", StringComparison.Ordinal))
                    errors.Add("A STEP entity statement is malformed.");
                continue;
            }

            if (!int.TryParse(match.Groups["id"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var id))
            {
                errors.Add("A STEP entity id is invalid.");
                continue;
            }

            var type = match.Groups["type"].Value;
            var open = statement.IndexOf('(', match.Index + match.Length - 1);
            var close = statement.LastIndexOf(')');
            var arguments = open >= 0 && close > open ? statement[(open + 1)..close] : string.Empty;
            var references = Regex.Matches(arguments, @"#(\d+)", RegexOptions.CultureInvariant)
                .Select(item => int.Parse(item.Groups[1].Value, CultureInfo.InvariantCulture))
                .ToArray();
            if (!result.TryAdd(id, new StepEntity(id, type, arguments, references)))
                errors.Add("The STEP file defines entity #" + id + " more than once.");
        }

        return result;
    }

    private static int FindStatementEnd(string text, int start)
    {
        var depth = 0;
        var quoted = false;
        for (var index = start; index < text.Length; index++)
        {
            var character = text[index];
            if (character == '\'')
            {
                quoted = !quoted;
                continue;
            }

            if (quoted)
                continue;
            if (character == '(')
                depth++;
            else if (character == ')')
                depth = Math.Max(0, depth - 1);
            else if (character == ';' && depth == 0)
                return index;
        }

        return -1;
    }

    private static (string Name, double ScaleToMm) ResolveUnits(string data, List<string> errors)
    {
        var matches = Regex.Matches(
            data,
            @"SI_UNIT\s*\(([^)]*)\)",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
        foreach (Match match in matches)
        {
            var upper = match.Groups[1].Value.ToUpperInvariant();
            if (!upper.Contains(".METRE.", StringComparison.Ordinal))
                continue;
            if (upper.Contains(".MILLI.", StringComparison.Ordinal))
                return ("mm", 1.0);
            if (upper.Contains(".CENTI.", StringComparison.Ordinal))
                return ("cm", 10.0);
            if (upper.Contains(".MICRO.", StringComparison.Ordinal))
                return ("um", 0.001);
            if (upper.Contains(".KILO.", StringComparison.Ordinal))
                return ("km", 1_000_000.0);
            return ("m", 1000.0);
        }

        errors.Add("The STEP file has no supported length unit.");
        return (string.Empty, 0);
    }

    private static bool TryReadPoint(string arguments, out (double X, double Y, double Z) point)
    {
        point = default;
        const string number = @"[-+]?(?:[0-9]+\.?[0-9]*|\.[0-9]+)(?:[Ee][-+]?[0-9]+)?";
        var match = Regex.Match(
            arguments,
            "(" + number + @")\s*,\s*(" + number + @")\s*,\s*(" + number + ")");
        if (!match.Success)
            return false;
        if (!double.TryParse(match.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
            || !double.TryParse(match.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var y)
            || !double.TryParse(match.Groups[3].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var z)
            || !double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(z))
        {
            return false;
        }

        point = (x, y, z);
        return true;
    }

    private sealed record StepEntity(int Id, string Type, string Arguments, IReadOnlyList<int> References);
}

/// <summary>
/// Real STEP preparation pipeline: validates the source, normalizes it deterministically, writes a
/// prepared artifact atomically, re-reads it to verify SHA-256, and returns a prepared artifact that the
/// existing dependency preparation/Apply workflow can consume.
/// </summary>
public sealed class StepGeometryPreparationPipeline
{
    public const string PipelineVersion = "1.0.0";

    public const long DefaultMaxSourceBytes = 64L * 1024 * 1024;

    private readonly BridgePreparedGeometryArtifactStore _store;
    private readonly IStepGeometryParser _parser;
    private readonly long _maxSourceBytes;
    private readonly Func<string, string?> _resolvePath;

    public StepGeometryPreparationPipeline(
        BridgePreparedGeometryArtifactStore store,
        IStepGeometryParser? parser = null,
        long? maxSourceBytes = null,
        Func<string, string?>? resolvePath = null)
    {
        _store = store;
        _parser = parser ?? new StepStructuralParser();
        _maxSourceBytes = maxSourceBytes ?? DefaultMaxSourceBytes;
        _resolvePath = resolvePath ?? (path => File.Exists(path) ? path : null);
    }

    public string KernelIdentity => _parser.KernelIdentity;

    public string KernelVersion => _parser.KernelVersion;

    public BridgePreparedGeometryArtifact Prepare(
        BridgePreparationTask task,
        CancellationToken cancellationToken = default)
    {
        var timestamp = DateTimeOffset.UtcNow;
        var artifactId = BridgePreparedGeometryArtifactStore.IdFor(task.ArtifactFingerprint);
        var sourcePath = string.IsNullOrWhiteSpace(task.SourcePath) ? null : _resolvePath(task.SourcePath);
        if (sourcePath is null)
            return Failed(artifactId, task, timestamp, "source_step_unavailable");

        var info = new FileInfo(sourcePath);
        if (!info.Exists)
            return Failed(artifactId, task, timestamp, "source_step_missing");
        if (info.Length <= 0)
            return Failed(artifactId, task, timestamp, "source_step_empty");
        if (info.Length > _maxSourceBytes)
            return Failed(artifactId, task, timestamp, "source_step_too_large");

        string text;
        byte[] sourceBytes;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            sourceBytes = File.ReadAllBytes(sourcePath);
            text = DecodeUtf8(sourceBytes);
        }
        catch (OperationCanceledException)
        {
            return Result(artifactId, task, timestamp, BridgePreparationStatus.Cancelled, null,
                "cancelled", null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DecoderFallbackException)
        {
            return Failed(artifactId, task, timestamp, "source_step_unreadable");
        }

        cancellationToken.ThrowIfCancellationRequested();
        var parse = _parser.Parse(text);
        if (!parse.Success || parse.Geometry is null)
            return Failed(artifactId, task, timestamp, "step_invalid: " + string.Join("; ", parse.Errors),
                parse.Errors);

        cancellationToken.ThrowIfCancellationRequested();
        var normalized = Normalize(text);
        var preparedBytes = Encoding.UTF8.GetBytes(normalized);
        var sourceSha = Sha256(sourceBytes);
        var preparedSha = Sha256(preparedBytes);
        if (!string.Equals(task.ArtifactFingerprint, sourceSha, StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(task.ArtifactFingerprint)
            && !string.Equals(task.ArtifactFingerprint, sourceSha, StringComparison.Ordinal))
        {
            // The package fingerprint is authoritative; a mismatch means the source changed after planning.
            return Failed(artifactId, task, timestamp, "source_fingerprint_mismatch");
        }

        var geometryFingerprint = GeometryFingerprint(parse.Geometry, preparedSha);
        var artifact = new BridgePreparedGeometryArtifact(
            artifactId,
            task.ArtifactFingerprint,
            task.PackageId,
            geometryFingerprint,
            BridgePreparedGeometryArtifactStore.PreparationVersionValue,
            "StepAp214",
            preparedBytes.LongLength,
            preparedSha,
            BridgePreparationStatus.Prepared,
            BridgeHistoryFormat(timestamp),
            "package-step-sha256",
            null,
            sourceSha,
            preparedSha,
            sourceBytes.LongLength,
            _parser.KernelIdentity,
            _parser.KernelVersion,
            parse.Geometry.Schema,
            parse.Geometry.Units,
            parse.Geometry.BodyCount,
            DescribeBox(parse.Geometry.BoundingBox),
            "Valid");

        cancellationToken.ThrowIfCancellationRequested();
        if (!_store.TryWrite(artifact, preparedBytes, out var writeError))
            return Failed(artifactId, task, timestamp, "artifact_write_failed: " + writeError);

        // Re-read the artifact and verify the content hash before reporting success.
        if (!_store.TryGet(artifactId, out var stored, out var readError) || stored is null)
            return Failed(artifactId, task, timestamp, "artifact_readback_failed: " + readError);
        if (!string.Equals(stored.PreparedSha256, preparedSha, StringComparison.OrdinalIgnoreCase))
            return Failed(artifactId, task, timestamp, "artifact_checksum_mismatch");

        return stored;
    }

    private static string DecodeUtf8(byte[] content)
    {
        if (content.Length >= 3
            && content[0] == 0xEF
            && content[1] == 0xBB
            && content[2] == 0xBF)
        {
            return Encoding.UTF8.GetString(content, 3, content.Length - 3);
        }

        return Encoding.UTF8.GetString(content);
    }

    private static string Normalize(string text)
    {
        var lines = text
            .Replace("\r\n", "\n")
            .Replace('\r', '\n')
            .Split('\n')
            .Select(line => line.TrimEnd(' ', '\t'))
            .ToArray();
        return string.Join("\n", lines).TrimEnd('\n') + "\n";
    }

    private static string GeometryFingerprint(StepGeometryInfo geometry, string preparedSha) =>
        BridgeSyncPreviewFingerprints.Hash(
            "step-geometry",
            geometry.Schema,
            geometry.Units,
            geometry.BodyCount.ToString(CultureInfo.InvariantCulture),
            geometry.PointCount.ToString(CultureInfo.InvariantCulture),
            DescribeBox(geometry.BoundingBox),
            preparedSha);

    private static string DescribeBox(StepBoundingBox? box) =>
        box is null
            ? "none"
            : string.Join(
                ",",
                new[] { box.MinX, box.MinY, box.MinZ, box.MaxX, box.MaxY, box.MaxZ }
                    .Select(value => value.ToString("R", CultureInfo.InvariantCulture)));

    private static string Sha256(byte[] content) =>
        Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();

    private static string BridgeHistoryFormat(DateTimeOffset timestamp) =>
        BridgeSyncHistory.FormatTimestamp(timestamp);

    private static BridgePreparedGeometryArtifact Failed(
        string artifactId,
        BridgePreparationTask task,
        DateTimeOffset timestamp,
        string diagnostic,
        IReadOnlyList<string>? details = null) =>
        Result(artifactId, task, timestamp, BridgePreparationStatus.Failed, null,
            details is null ? diagnostic : diagnostic + " (" + string.Join("; ", details) + ")", null);

    private static BridgePreparedGeometryArtifact Result(
        string artifactId,
        BridgePreparationTask task,
        DateTimeOffset timestamp,
        BridgePreparationStatus status,
        string? outputFingerprint,
        string? diagnostic,
        string? geometryFingerprint) =>
        new(
            artifactId,
            task.ArtifactFingerprint,
            task.PackageId,
            geometryFingerprint ?? string.Empty,
            BridgePreparedGeometryArtifactStore.PreparationVersionValue,
            "StepAp214",
            0,
            outputFingerprint ?? string.Empty,
            status,
            BridgeHistoryFormat(timestamp),
            "package-step-sha256",
            diagnostic);
}
