using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace EcadMcadBridge.SolidWorks.Importing;

/// <summary>Axis-aligned extent of every cartesian point in one STEP asset.</summary>
public sealed record StepAssetBounds(
    double MinX,
    double MinY,
    double MinZ,
    double MaxX,
    double MaxY,
    double MaxZ)
{
    public double SizeX => MaxX - MinX;

    public double SizeY => MaxY - MinY;

    public double SizeZ => MaxZ - MinZ;
}

/// <summary>
/// Deterministic, read-only structure report for one STEP asset. It is produced without SOLIDWORKS
/// and never feeds component identity: filename and checksum stay diagnostic only.
/// </summary>
public sealed record StepAssetDiagnostic(
    string AssetPath,
    string FileName,
    string Sha256,
    long SizeBytes,
    string Schema,
    string Description,
    long EntityCount,
    int SolidBodyCount,
    int ShellCount,
    int FaceCount,
    int LoopCount,
    int MinimumLoopEdgeCount,
    int EdgeCurveCount,
    int VertexCount,
    int ProductCount,
    int ProductDefinitionCount,
    int DegenerateEdgeCount,
    int UnresolvedReferenceCount,
    int DuplicateEntityIdCount,
    string Units,
    bool HasAssemblyStructure,
    StepAssetBounds? Bounds,
    IReadOnlyList<string> Findings,
    bool IsSuspect);

/// <summary>
/// Static STEP (ISO 10303-21) scanner used before any CAD import. It only proves structural
/// properties of the exchange file; it cannot prove that a CAD kernel will tessellate it.
/// </summary>
public static class StepAssetDiagnostics
{
    public const string Version = "1.0.0";

    private const long LargeFileBytes = 8L * 1024 * 1024;
    private const long LargeEntityCount = 500_000;

    private static readonly string[] SupportedSchemaMarkers =
    {
        "AUTOMOTIVE_DESIGN",
        "CONFIG_CONTROL_DESIGN",
        "AP242",
        "AP203",
        "AP214",
    };

    public static StepAssetDiagnostic Analyze(string assetPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(assetPath);
        var path = Path.GetFullPath(assetPath);
        var bytes = File.ReadAllBytes(path);
        var text = Encoding.UTF8.GetString(bytes);

        var schema = ReadHeaderValue(text, "FILE_SCHEMA");
        var description = ReadHeaderValue(text, "FILE_DESCRIPTION");
        var units = ReadUnits(text);

        var definitions = new HashSet<int>();
        var references = new List<int>();
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var entityCount = 0;
        var duplicateIds = 0;
        var minimumLoopEdges = int.MaxValue;
        var loopCount = 0;
        var points = new Dictionary<int, (double X, double Y, double Z)>();
        var vertices = new Dictionary<int, int>();
        var edges = new List<(int Start, int End)>();
        double minX = double.PositiveInfinity, minY = double.PositiveInfinity, minZ = double.PositiveInfinity;
        double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity, maxZ = double.NegativeInfinity;
        var pointCount = 0;

        var dataStart = text.IndexOf("DATA;", StringComparison.Ordinal);
        var body = dataStart >= 0 ? text[dataStart..] : text;

        foreach (var statement in EnumerateStatements(body))
        {
            var trimmed = statement.TrimStart();
            if (trimmed.Length < 3 || trimmed[0] != '#')
                continue;

            var equals = trimmed.IndexOf('=');
            if (equals < 2 || !int.TryParse(trimmed.AsSpan(1, equals - 1), out var id))
                continue;

            entityCount++;
            if (!definitions.Add(id))
                duplicateIds++;

            var rest = trimmed.AsSpan(equals + 1).TrimStart();
            var typeLength = 0;
            while (typeLength < rest.Length && (char.IsLetterOrDigit(rest[typeLength]) || rest[typeLength] == '_'))
                typeLength++;
            var typeName = rest[..typeLength].ToString();
            counts[typeName] = counts.TryGetValue(typeName, out var existing) ? existing + 1 : 1;

            var entityReferences = 0;
            var statementReferences = new List<int>(4);
            for (var i = 0; i < rest.Length; i++)
            {
                if (rest[i] != '#')
                    continue;

                var digits = 0;
                var value = 0;
                while (i + 1 + digits < rest.Length && char.IsAsciiDigit(rest[i + 1 + digits]))
                {
                    value = value * 10 + (rest[i + 1 + digits] - '0');
                    digits++;
                    if (value < 0)
                        break;
                }

                if (digits == 0)
                    continue;

                references.Add(value);
                statementReferences.Add(value);
                entityReferences++;
                i += digits;
            }

            if (string.Equals(typeName, "EDGE_LOOP", StringComparison.Ordinal))
            {
                loopCount++;
                if (entityReferences < minimumLoopEdges)
                    minimumLoopEdges = entityReferences;
            }
            else if (string.Equals(typeName, "CARTESIAN_POINT", StringComparison.Ordinal)
                     && TryReadPoint(trimmed, out var x, out var y, out var z))
            {
                pointCount++;
                if (!points.TryAdd(id, (x, y, z)))
                    points[id] = (x, y, z);
                if (x < minX) minX = x;
                if (y < minY) minY = y;
                if (z < minZ) minZ = z;
                if (x > maxX) maxX = x;
                if (y > maxY) maxY = y;
                if (z > maxZ) maxZ = z;
            }
            else if (string.Equals(typeName, "VERTEX_POINT", StringComparison.Ordinal)
                     && statementReferences.Count > 0)
            {
                vertices[id] = statementReferences[0];
            }
            else if (string.Equals(typeName, "EDGE_CURVE", StringComparison.Ordinal)
                     && statementReferences.Count >= 2)
            {
                edges.Add((statementReferences[0], statementReferences[1]));
            }
        }

        var degenerateEdges = 0;
        foreach (var (start, end) in edges)
        {
            if (!vertices.TryGetValue(start, out var startPoint)
                || !vertices.TryGetValue(end, out var endPoint)
                || !points.TryGetValue(startPoint, out var startCoordinate)
                || !points.TryGetValue(endPoint, out var endCoordinate))
            {
                continue;
            }

            if (startCoordinate.X.Equals(endCoordinate.X)
                && startCoordinate.Y.Equals(endCoordinate.Y)
                && startCoordinate.Z.Equals(endCoordinate.Z))
            {
                degenerateEdges++;
            }
        }

        var solidBodies = Count(counts, "MANIFOLD_SOLID_BREP") + Count(counts, "BREP_WITH_VOIDS");
        var faces = Count(counts, "ADVANCED_FACE");
        var unresolved = 0;
        foreach (var reference in references.Distinct())
        {
            if (!definitions.Contains(reference))
                unresolved++;
        }

        var findings = new List<string>();
        if (string.IsNullOrWhiteSpace(schema))
            findings.Add("STEP header has no FILE_SCHEMA.");
        else if (!SupportedSchemaMarkers.Any(marker =>
                     schema.Contains(marker, StringComparison.OrdinalIgnoreCase)))
            findings.Add("STEP schema '" + schema + "' is not a supported AP203/AP214/AP242 profile.");
        if (definitions.Count == 0)
            findings.Add("STEP file has no DATA entity instances.");
        if (unresolved > 0)
            findings.Add(unresolved.ToString(CultureInfo.InvariantCulture) +
                         " entity reference(s) resolve to a missing instance.");
        if (duplicateIds > 0)
            findings.Add(duplicateIds.ToString(CultureInfo.InvariantCulture) + " duplicate entity id(s).");
        if (solidBodies == 0)
            findings.Add("STEP file declares no solid body.");
        if (faces == 0 && solidBodies > 0)
            findings.Add("STEP file declares a solid body without ADVANCED_FACE entities.");
        if (string.Equals(units, "unknown", StringComparison.Ordinal))
            findings.Add("STEP length unit could not be read.");
        if (bytes.LongLength > LargeFileBytes)
            findings.Add("STEP file is larger than " +
                         (LargeFileBytes / (1024 * 1024)).ToString(CultureInfo.InvariantCulture) + " MiB.");
        if (entityCount > LargeEntityCount)
            findings.Add("STEP file has more than " +
                         LargeEntityCount.ToString(CultureInfo.InvariantCulture) + " entity instances.");
        if (pointCount > 0 && minX == maxX && minY == maxY && minZ == maxZ)
            findings.Add("All cartesian points collapse to a single coordinate.");
        if (degenerateEdges > 0)
            findings.Add(degenerateEdges.ToString(CultureInfo.InvariantCulture) +
                         " edge curve(s) connect vertices at identical coordinates.");

        var isSuspect = unresolved > 0
                        || duplicateIds > 0
                        || solidBodies == 0
                        || definitions.Count == 0;

        StepAssetBounds? bounds = pointCount == 0
            ? null
            : new StepAssetBounds(minX, minY, minZ, maxX, maxY, maxZ);

        return new StepAssetDiagnostic(
            path,
            Path.GetFileName(path),
            Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(),
            bytes.LongLength,
            schema,
            description,
            entityCount,
            solidBodies,
            Count(counts, "CLOSED_SHELL"),
            faces,
            loopCount,
            loopCount == 0 ? 0 : minimumLoopEdges,
            edges.Count,
            vertices.Count,
            Count(counts, "PRODUCT"),
            Count(counts, "PRODUCT_DEFINITION"),
            degenerateEdges,
            unresolved,
            duplicateIds,
            units,
            Count(counts, "NEXT_ASSEMBLY_USAGE_OCCURRENCE") > 0,
            bounds,
            findings,
            isSuspect);
    }

    /// <summary>Ordered inventory; ordering is ordinal by asset path so results are reproducible.</summary>
    public static IReadOnlyList<StepAssetDiagnostic> Inventory(IEnumerable<string> assetPaths)
    {
        ArgumentNullException.ThrowIfNull(assetPaths);
        return assetPaths
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .Select(Path.GetFullPath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(item => item, StringComparer.Ordinal)
            .Select(Analyze)
            .ToArray();
    }

    private static int Count(IReadOnlyDictionary<string, int> counts, string name) =>
        counts.TryGetValue(name, out var value) ? value : 0;

    private static IEnumerable<string> EnumerateStatements(string text)
    {
        var start = 0;
        var inString = false;
        for (var i = 0; i < text.Length; i++)
        {
            var current = text[i];
            if (current == '\'')
            {
                if (inString && i + 1 < text.Length && text[i + 1] == '\'')
                {
                    i++;
                    continue;
                }

                inString = !inString;
                continue;
            }

            if (current != ';' || inString)
                continue;

            yield return text[start..i];
            start = i + 1;
        }

        if (start < text.Length)
            yield return text[start..];
    }

    private static bool TryReadPoint(string statement, out double x, out double y, out double z)
    {
        x = y = z = 0;
        var close = statement.LastIndexOf(')');
        if (close < 0)
            return false;
        var open = statement.LastIndexOf('(', close - 1);
        if (open < 0)
            return false;

        var parts = statement[(open + 1)..close].Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length < 2)
            return false;

        if (!double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out x)
            || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out y))
        {
            return false;
        }

        z = parts.Length > 2
            && double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedZ)
                ? parsedZ
                : 0;

        return !(double.IsNaN(x) || double.IsInfinity(x)
                 || double.IsNaN(y) || double.IsInfinity(y)
                 || double.IsNaN(z) || double.IsInfinity(z));
    }

    private static string ReadHeaderValue(string text, string keyword)
    {
        var index = text.IndexOf(keyword, StringComparison.Ordinal);
        if (index < 0)
            return string.Empty;

        var cursor = index + keyword.Length;
        while (cursor < text.Length && char.IsWhiteSpace(text[cursor]))
            cursor++;
        if (cursor >= text.Length || text[cursor] != '(')
            cursor = text.IndexOf('(', index);
        if (cursor < 0)
            return string.Empty;

        var open = text.IndexOf('\'', cursor + 1);
        if (open < 0)
            return string.Empty;
        var close = text.IndexOf('\'', open + 1);
        return close < 0 ? string.Empty : text[(open + 1)..close].Trim();
    }

    private static string ReadUnits(string text)
    {
        var index = 0;
        while (true)
        {
            index = text.IndexOf("SI_UNIT", index, StringComparison.Ordinal);
            if (index < 0)
                break;

            var length = Math.Min(64, text.Length - index);
            var window = text.Substring(index, length);
            var unit = new string(window.Where(c => !char.IsWhiteSpace(c)).ToArray());
            if (unit.Contains(".MILLI.,.METRE.", StringComparison.Ordinal))
                return "mm";
            if (unit.Contains(".CENTI.,.METRE.", StringComparison.Ordinal))
                return "cm";
            if (unit.Contains("$,.METRE.", StringComparison.Ordinal))
                return "m";
            index += "SI_UNIT".Length;
        }

        return text.Contains("CONVERSION_BASED_UNIT", StringComparison.OrdinalIgnoreCase)
               && text.Contains("INCH", StringComparison.OrdinalIgnoreCase)
            ? "inch"
            : "unknown";
    }
}
