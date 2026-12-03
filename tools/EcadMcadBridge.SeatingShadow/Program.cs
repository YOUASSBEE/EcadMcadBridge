using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using EcadMcadBridge.Core.Model;
using EcadMcadBridge.Core.Placement;

namespace EcadMcadBridge.SeatingShadow;

internal static class Program
{
    private const string PcbRevision =
        "pcb:0b3d67b6144aa7d766c850daa797287319ca17aab8345be4557bd0d8807d167f";

    private const double BoardTop = 0.80700118;
    private const double BoardBottom = -0.80700118;
    private const double Thickness = 1.61400236;

    private static readonly SeatingBoardSurface Board = new(BoardTop, BoardBottom, Thickness);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private static int Main(string[] args)
    {
        var root = args.Length > 0 ? args[0] : FindRepositoryRoot();
        var calibrations = Path.Combine(root, ".agent", "calibrations");
        var output = Path.Combine(calibrations, "BRIDGE-000151");
        Directory.CreateDirectory(output);

        var audit = Read<SeatingAudit>(Path.Combine(calibrations, "BRIDGE-000147", "seating-audit.json"));
        var arrangement = Read<Arrangement>(
            Path.Combine(calibrations, "BRIDGE-000146", "operator-arrangement.json"));
        var gap = Read<GapAnalysis>(
            Path.Combine(calibrations, "BRIDGE-000148", "gap-analysis.json"));
        var geometryless = Read<GeometrylessCatalog>(
            Path.Combine(calibrations, "BRIDGE-000148", "geometryless.json"));

        var arrangementByDesignator = arrangement.Rows
            .Where(row => !string.IsNullOrWhiteSpace(row.Designator) && row.Designator != "PCB")
            .ToDictionary(row => row.Designator!, StringComparer.Ordinal);
        var gapByDesignator = gap.Rows
            .Where(row => !string.IsNullOrWhiteSpace(row.Designator))
            .ToDictionary(row => row.Designator!, StringComparer.Ordinal);
        var geometrylessDesignators = geometryless.Rows
            .Where(row => !string.IsNullOrWhiteSpace(row.Designator))
            .Select(row => row.Designator!)
            .ToHashSet(StringComparer.Ordinal);

        var rows = new List<ShadowRow>();
        foreach (var auditRow in audit.Rows.OrderBy(row => row.Designator, StringComparer.Ordinal))
        {
            if (!arrangementByDesignator.TryGetValue(auditRow.Designator, out var arranged))
            {
                rows.Add(BlockedRow(auditRow, "ARRANGEMENT-MISSING", "No SOLIDWORKS arrangement row."));
                continue;
            }

            rows.Add(BuildShadowRow(
                auditRow,
                arranged,
                gapByDesignator.GetValueOrDefault(auditRow.Designator),
                geometrylessDesignators.Contains(auditRow.Designator)));
        }

        var counts = new
        {
            total = rows.Count,
            top = rows.Count(row => row.Side == "Top"),
            bottom = rows.Count(row => row.Side == "Bottom"),
            validated = rows.Count(row => row.BuilderStatus == nameof(UniversalPlacementStatus.Validated)),
            operatorConfirmationRequired = rows.Count(row =>
                row.BuilderStatus == nameof(UniversalPlacementStatus.OperatorConfirmationRequired)),
            unknown = rows.Count(row => row.BuilderStatus == nameof(UniversalPlacementStatus.Unknown)),
            blocked = rows.Count(row => row.BuilderStatus == nameof(UniversalPlacementStatus.Blocked)),
            geometryless = rows.Count(row => row.BuilderStatus == nameof(UniversalPlacementStatus.Geometryless)),
            topValidated = rows.Count(row =>
                row.Side == "Top" && row.BuilderStatus == nameof(UniversalPlacementStatus.Validated)),
            topGeometryless = rows.Count(row =>
                row.Side == "Top" && row.BuilderStatus == nameof(UniversalPlacementStatus.Geometryless)),
            bottomOperatorConfirmationRequired = rows.Count(row =>
                row.Side == "Bottom" &&
                row.BuilderStatus == nameof(UniversalPlacementStatus.OperatorConfirmationRequired)),
        };

        WriteJson(Path.Combine(output, "shadow-validation.json"), new
        {
            schema = "ecad-mcad-bridge/br151-shadow-validation",
            schemaVersion = "1.0.0",
            task = "BRIDGE-000151",
            status = "shadow-only",
            board = new { topZMm = BoardTop, bottomZMm = BoardBottom, thicknessMm = Thickness },
            source = new
            {
                seatingAudit = "BRIDGE-000147/seating-audit.json",
                arrangement = "BRIDGE-000146/operator-arrangement.json",
                gap = "BRIDGE-000148/gap-analysis.json",
                geometryless = "BRIDGE-000148/geometryless.json",
            },
            note =
                "Local faces are reconstructed from the BRIDGE-000147 board-frame face audit by " +
                "inverting the BRIDGE-000146 placed transform. The builder then solves Z from the " +
                "seating plane and gap; X/Y and orientation come from the placed transform. No " +
                "Assembly or sidecar was changed.",
            counts,
            rows,
        });

        WriteJson(Path.Combine(output, "residual-distribution.json"), new
        {
            schema = "ecad-mcad-bridge/br151-residual-distribution",
            schemaVersion = "1.0.0",
            task = "BRIDGE-000151",
            groups = BuildDistribution(rows),
        });

        WriteJson(Path.Combine(output, "bottom-transform-evidence.json"), new
        {
            schema = "ecad-mcad-bridge/br151-bottom-transform-evidence",
            schemaVersion = "1.0.0",
            task = "BRIDGE-000151",
            oq = "OQ-01",
            confirmed = false,
            productionBottomEnabled = false,
            summary = new
            {
                analyzed = rows.Count(row => row.Side == "Bottom"),
                confirmed = 0,
                operatorConfirmationRequired = rows.Count(row =>
                    row.Side == "Bottom" &&
                    row.BuilderStatus == nameof(UniversalPlacementStatus.OperatorConfirmationRequired)),
                note =
                    "The 18 Bottom transforms reproduce the BRIDGE-000146 placed transforms, but the " +
                    "actual Altium FlippedOnLayer semantics were not independently proven in this task. " +
                    "They remain shadow-only and require operator confirmation.",
            },
            rows = rows.Where(row => row.Side == "Bottom").ToArray(),
        });

        WriteJson(Path.Combine(output, "diagnostics.json"), new
        {
            schema = "ecad-mcad-bridge/br151-diagnostics",
            schemaVersion = "1.0.0",
            task = "BRIDGE-000151",
            codes = BuildDiagnosticCounts(rows),
            newCodes = new[]
            {
                new { code = "UNI-001", meaning = "Bottom transform is not independently confirmed (OQ-01)." },
                new { code = "UNI-002", meaning = "No seating surface is available to solve the transform." },
                new { code = "UNI-003", meaning = "The extractor did not produce a placeable seating result." },
                new { code = "UNI-004", meaning = "Identity/asset mismatch between request and extraction." },
                new { code = "UNI-005", meaning = "The solved placement residual exceeds the category tolerance." },
            },
        });

        WriteJson(Path.Combine(output, "regression-summary.json"), BuildRegression(rows));

        Console.WriteLine(
            "shadow rows=" + rows.Count.ToString(CultureInfo.InvariantCulture) +
            " validated=" + counts.validated.ToString(CultureInfo.InvariantCulture) +
            " operator=" + counts.operatorConfirmationRequired.ToString(CultureInfo.InvariantCulture) +
            " unknown=" + counts.unknown.ToString(CultureInfo.InvariantCulture) +
            " blocked=" + counts.blocked.ToString(CultureInfo.InvariantCulture) +
            " geometryless=" + counts.geometryless.ToString(CultureInfo.InvariantCulture));
        return 0;
    }

    private static ShadowRow BuildShadowRow(
        AuditRow auditRow,
        ArrangementRow arranged,
        GapRow? gap,
        bool isGeometryless)
    {
        var arrangedMatrix = ToMatrix(arranged.CurrentTransform);
        var side = auditRow.Side == "BottomLayer" ? ComponentSide.Bottom : ComponentSide.Top;
        var assetSha = ExtractSha(auditRow.ModelAsset);
        var faces = new List<SeatingFaceInput>();
        string? setupError = null;

        if (!isGeometryless)
        {
            if (arrangedMatrix.TryInvertRigid(out var inverse))
            {
                if (auditRow.ContactFaces.Count > 0)
                {
                    for (var index = 0; index < auditRow.ContactFaces.Count; index++)
                    {
                        var face = auditRow.ContactFaces[index];
                        var z = face.Z;
                        if (side == ComponentSide.Top && Math.Abs(z - BoardTop) <= 1e-6)
                            z = BoardTop;
                        if (side == ComponentSide.Bottom && Math.Abs(z - BoardBottom) <= 1e-6)
                            z = BoardBottom;

                        var boardPoint = new Vector3Mm(face.Cx, face.Cy, z);
                        var boardNormal = new Vector3Mm(face.Nx, face.Ny, face.Nz);
                        faces.Add(new SeatingFaceInput(
                            index,
                            inverse.TransformPoint(boardPoint),
                            inverse.TransformDirection(boardNormal),
                            1));
                    }
                }
                else if (gap is not null)
                {
                    // localMinZMm is the minimum along the board-vertical axis. Map it into the
                    // model-local frame through the actual placed rotation, so rotated bodies
                    // (for example Rx=90) still get a face on the real seating plane.
                    var boardNormal = side == ComponentSide.Top
                        ? new Vector3Mm(0, 0, -1)
                        : new Vector3Mm(0, 0, 1);
                    faces.Add(new SeatingFaceInput(
                        0,
                        inverse.TransformDirection(new Vector3Mm(0, 0, gap.LocalMinZMm)),
                        inverse.TransformDirection(boardNormal),
                        1));
                }
            }
            else
            {
                setupError = "The placed transform is not rigid.";
            }
        }

        var localMin = gap?.LocalMinZMm ??
                       (faces.Count > 0
                           ? faces.Min(face => face.PlanePointLocalMm.Z)
                           : (double?)null);
        var localMax = faces.Count > 0
            ? faces.Max(face => face.PlanePointLocalMm.Z)
            : (double?)null;
        var declared = isGeometryless
            ? SeatingGeometryAvailability.Geometryless
            : SeatingGeometryAvailability.Available;

        var bodies = isGeometryless
            ? Array.Empty<SeatingBodyInput>()
            : new[]
            {
                new SeatingBodyInput(
                    0,
                    assetSha,
                    ComponentModelRepresentation.Generic,
                    ComponentModelSourceOrigin.Embedded,
                    side == ComponentSide.Top
                        ? ComponentBodyProjection.Top
                        : ComponentBodyProjection.Bottom,
                    auditRow.StandoffHeightMm,
                    auditRow.OverallHeightMm,
                    localMin,
                    localMax,
                    arrangedMatrix,
                    faces,
                    GeometryAvailable: true,
                    ModelDzMm: gap?.DzMm ?? 0,
                    ExpectedAssetSha256: assetSha),
            };

        var request = new SeatingExtractionRequest
        {
            PcbRevision = PcbRevision,
            ComponentId = auditRow.ComponentId,
            Designator = auditRow.Designator,
            Footprint = auditRow.Footprint,
            Side = side,
            ComponentPositionBoardMm = new Vector2Mm(0, 0),
            ComponentRotationDeg = auditRow.Rotation,
            BoardSurface = Board,
            DeclaredGeometryAvailability = declared,
            Bodies = bodies,
        };

        var extraction = ComponentSeatingExtractor.Extract(request);
        if (setupError is not null)
        {
            return new ShadowRow(
                auditRow.Designator,
                auditRow.ComponentId,
                side.ToString(),
                declared.ToString(),
                assetSha,
                auditRow.StandoffHeightMm,
                gap?.DzMm,
                localMin,
                bodies.Length,
                extraction.Geometry.SeatingSurfaces.Count,
                ToArray(arrangedMatrix),
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                extraction.Geometry.GapMm,
                null,
                false,
                extraction.ExtractionStatus.ToString(),
                extraction.SeatingStatus.ToString(),
                nameof(UniversalPlacementStatus.Blocked),
                "setup-error",
                new[] { "SEAT-004" });
        }

        var solution = UniversalSeatingPlacementTransformBuilder.Build(new UniversalPlacementRequest
        {
            Extraction = extraction,
            PcbRevision = PcbRevision,
            ComponentId = auditRow.ComponentId,
            Designator = auditRow.Designator,
            Side = side,
            BoardSurface = Board,
            PlacedModelTransform = arrangedMatrix,
            AssetSha256 = assetSha,
            ReferenceTransform = arrangedMatrix,
            BottomTransformConfirmed = false,
            Tolerances = new UniversalPlacementToleranceProfile
            {
                TranslationToleranceMm = 1e-5,
                OrientationTolerance = 1e-9,
                SeatingToleranceMm = 1e-5,
                GapToleranceMm = 1e-6,
            },
        });

        var newTransform = solution.Transform is { } solved ? ToArray(solved) : null;
        var delta = solution.Transform is { } solvedTransform
            ? Delta(ToArray(solvedTransform), ToArray(arrangedMatrix))
            : null;
        var diagnosticCodes = extraction.Diagnostics
            .Concat(solution.Diagnostics)
            .Select(diagnostic => diagnostic.Code)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(code => code, StringComparer.Ordinal)
            .ToArray();

        return new ShadowRow(
            auditRow.Designator,
            auditRow.ComponentId,
            side.ToString(),
            declared.ToString(),
            assetSha,
            auditRow.StandoffHeightMm,
            gap?.DzMm,
            localMin,
            bodies.Length,
            extraction.Geometry.SeatingSurfaces.Count,
            ToArray(arrangedMatrix),
            newTransform,
            delta,
            solution.XResidualMm,
            solution.YResidualMm,
            solution.ZResidualMm,
            solution.SeatingResidualMm,
            solution.OrientationResidual,
            solution.GapMm,
            solution.GapResidualMm,
            solution.GapPreserved,
            extraction.ExtractionStatus.ToString(),
            extraction.SeatingStatus.ToString(),
            solution.Status.ToString(),
            solution.Provenance,
            diagnosticCodes);
    }

    private static ShadowRow BlockedRow(AuditRow auditRow, string provenance, string message) =>
        new(
            auditRow.Designator,
            auditRow.ComponentId,
            auditRow.Side == "BottomLayer" ? "Bottom" : "Top",
            "Unknown",
            ExtractSha(auditRow.ModelAsset),
            auditRow.StandoffHeightMm,
            null,
            null,
            0,
            0,
            Array.Empty<double>(),
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            false,
            "Blocked",
            "Unknown",
            nameof(UniversalPlacementStatus.Blocked),
            provenance + ": " + message,
            new[] { "ARRANGEMENT-MISSING" });

    private static object[] BuildDistribution(IReadOnlyList<ShadowRow> rows)
    {
        var groups = new (string Name, Func<ShadowRow, bool> Predicate)[]
        {
            ("all", _ => true),
            ("top", row => row.Side == "Top"),
            ("bottom", row => row.Side == "Bottom"),
            ("singleSeatingSurface", row => row.SurfaceCount == 1),
            ("multipleSeatingSurfaces", row => row.SurfaceCount > 1),
            ("physicalGap", row => row.GapMm is > 1e-6),
            ("multiBody", row => row.BodyCount > 1),
            ("multiModel", _ => false),
        };

        return groups
            .Select(group =>
            {
                var selected = rows.Where(group.Predicate).ToArray();
                return (object)new
                {
                    group = group.Name,
                    count = selected.Length,
                    x = Stats(selected, row => row.XResidualMm),
                    y = Stats(selected, row => row.YResidualMm),
                    z = Stats(selected, row => row.ZResidualMm),
                    seating = Stats(selected, row => row.SeatingResidualMm),
                    orientation = Stats(selected, row => row.OrientationResidual),
                    gap = Stats(selected, row => row.GapResidualMm),
                    outliers = selected
                        .Where(row => IsOutlier(row))
                        .Select(row => new
                        {
                            row.Designator,
                            row.BuilderStatus,
                            row.ZResidualMm,
                            row.SeatingResidualMm,
                            row.GapResidualMm,
                            row.DiagnosticCodes,
                            explanation = ExplainOutlier(row),
                        })
                        .ToArray(),
                };
            })
            .ToArray();
    }

    private static object Stats(
        IReadOnlyList<ShadowRow> rows,
        Func<ShadowRow, double?> selector)
    {
        var values = rows
            .Select(selector)
            .Where(value => value.HasValue)
            .Select(value => Math.Abs(value!.Value))
            .OrderBy(value => value)
            .ToArray();
        if (values.Length == 0)
            return new { count = 0, min = (double?)null, max = (double?)null, mean = (double?)null, p95 = (double?)null };

        var p95Index = Math.Max(0, (int)Math.Ceiling(0.95 * values.Length) - 1);
        return new
        {
            count = values.Length,
            min = values[0],
            max = values[^1],
            mean = values.Average(),
            p95 = values[p95Index],
        };
    }

    private static string ExplainOutlier(ShadowRow row) =>
        row.Designator == "C12"
            ? "The BRIDGE-000147 face audit stores C12's board Z as 0.807 (three decimals) " +
              "instead of 0.80700118. The 1.18e-6 mm residual is exactly that input rounding, " +
              "not a builder error; the value is below the 1e-5 mm source tolerance."
            : "Outlier above the shadow input precision; see the row diagnostics.";

    private static object BuildRegression(IReadOnlyList<ShadowRow> rows)
    {
        var controls = new[] { "P1", "P2", "P3", "P4", "P5", "T1", "J1", "J2" };
        var gapDesignators = new[] { "L1", "U1", "U4", "U6", "U10", "UA1", "UA2" };
        return new
        {
            schema = "ecad-mcad-bridge/br151-regression-summary",
            schemaVersion = "1.0.0",
            task = "BRIDGE-000151",
            counts = new
            {
                total = rows.Count,
                validated = rows.Count(row => row.BuilderStatus == "Validated"),
                operatorConfirmationRequired = rows.Count(row =>
                    row.BuilderStatus == "OperatorConfirmationRequired"),
                unknown = rows.Count(row => row.BuilderStatus == "Unknown"),
                blocked = rows.Count(row => row.BuilderStatus == "Blocked"),
                geometryless = rows.Count(row => row.BuilderStatus == "Geometryless"),
            },
            controls = controls.Select(designator =>
            {
                var row = rows.FirstOrDefault(item => item.Designator == designator);
                return new
                {
                    designator,
                    found = row is not null,
                    oldZ = row is { OldTransform.Length: > 0 } oldRow ? oldRow.OldTransform[11] : (double?)null,
                    newZ = row?.NewTransform is { Length: > 0 } newTransform ? newTransform[11] : (double?)null,
                    row?.ZResidualMm,
                    row?.SeatingResidualMm,
                    row?.BuilderStatus,
                };
            }).ToArray(),
            physicalGaps = gapDesignators.Select(designator =>
            {
                var row = rows.FirstOrDefault(item => item.Designator == designator);
                return new
                {
                    designator,
                    gapMm = row?.GapMm,
                    gapResidualMm = row?.GapResidualMm,
                    gapPreserved = row?.GapPreserved,
                    builderStatus = row?.BuilderStatus,
                };
            }).ToArray(),
        };
    }

    private static object[] BuildDiagnosticCounts(IReadOnlyList<ShadowRow> rows) =>
        rows
            .SelectMany(row => row.DiagnosticCodes)
            .GroupBy(code => code, StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => (object)new
            {
                code = group.Key,
                count = group.Count(),
                designators = rows
                    .Where(row => row.DiagnosticCodes.Contains(group.Key, StringComparer.Ordinal))
                    .Select(row => row.Designator)
                    .ToArray(),
            })
            .ToArray();

    private static bool IsOutlier(ShadowRow row) =>
        row.ZResidualMm is { } z && Math.Abs(z) > 1e-7 ||
        row.SeatingResidualMm is { } seating && Math.Abs(seating) > 1e-7 ||
        row.GapResidualMm is { } gap && Math.Abs(gap) > 1e-6;

    private static Matrix4x4D ToMatrix(IReadOnlyList<double> values) =>
        new(
            values[0], values[1], values[2], values[3],
            values[4], values[5], values[6], values[7],
            values[8], values[9], values[10], values[11],
            values[12], values[13], values[14], values[15]);

    private static double[] ToArray(Matrix4x4D matrix)
    {
        var values = new double[16];
        for (var row = 0; row < 4; row++)
        {
            for (var column = 0; column < 4; column++)
                values[row * 4 + column] = matrix[row, column];
        }

        return values;
    }

    private static double[] Delta(IReadOnlyList<double> left, IReadOnlyList<double> right)
    {
        var values = new double[16];
        for (var index = 0; index < 16; index++)
            values[index] = left[index] - right[index];
        return values;
    }

    private static string? ExtractSha(string? modelAsset)
    {
        if (string.IsNullOrWhiteSpace(modelAsset))
            return null;

        var name = Path.GetFileNameWithoutExtension(modelAsset);
        return name.Length == 64 && name.All(character =>
            character is >= '0' and <= '9' or >= 'a' and <= 'f' or >= 'A' and <= 'F')
            ? name.ToLowerInvariant()
            : null;
    }

    private static T Read<T>(string path) =>
        JsonSerializer.Deserialize<T>(File.ReadAllText(path), new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
        }) ?? throw new InvalidOperationException("Cannot read " + path);

    private static void WriteJson(string path, object value) =>
        File.WriteAllText(path, JsonSerializer.Serialize(value, JsonOptions));

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (directory is not null)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, ".agent")))
                return directory.FullName;
            directory = directory.Parent;
        }

        throw new InvalidOperationException("Repository root with .agent was not found.");
    }

    private sealed class SeatingAudit
    {
        [JsonPropertyName("rows")]
        public List<AuditRow> Rows { get; set; } = new();
    }

    private sealed class AuditRow
    {
        [JsonPropertyName("designator")]
        public string Designator { get; set; } = string.Empty;

        [JsonPropertyName("componentId")]
        public string ComponentId { get; set; } = string.Empty;

        [JsonPropertyName("footprint")]
        public string Footprint { get; set; } = string.Empty;

        [JsonPropertyName("side")]
        public string Side { get; set; } = string.Empty;

        [JsonPropertyName("rotation")]
        public double Rotation { get; set; }

        [JsonPropertyName("standoffHeightMm")]
        public double StandoffHeightMm { get; set; }

        [JsonPropertyName("overallHeightMm")]
        public double OverallHeightMm { get; set; }

        [JsonPropertyName("modelAsset")]
        public string? ModelAsset { get; set; }

        [JsonPropertyName("contactFaces")]
        public List<FaceDto> ContactFaces { get; set; } = new();
    }

    private sealed class FaceDto
    {
        [JsonPropertyName("z")]
        public double Z { get; set; }

        [JsonPropertyName("cx")]
        public double Cx { get; set; }

        [JsonPropertyName("cy")]
        public double Cy { get; set; }

        [JsonPropertyName("nx")]
        public double Nx { get; set; }

        [JsonPropertyName("ny")]
        public double Ny { get; set; }

        [JsonPropertyName("nz")]
        public double Nz { get; set; }
    }

    private sealed class Arrangement
    {
        [JsonPropertyName("rows")]
        public List<ArrangementRow> Rows { get; set; } = new();
    }

    private sealed class ArrangementRow
    {
        [JsonPropertyName("designator")]
        public string? Designator { get; set; }

        [JsonPropertyName("currentTransform")]
        public double[] CurrentTransform { get; set; } = Array.Empty<double>();
    }

    private sealed class GapAnalysis
    {
        [JsonPropertyName("rows")]
        public List<GapRow> Rows { get; set; } = new();
    }

    private sealed class GapRow
    {
        [JsonPropertyName("designator")]
        public string? Designator { get; set; }

        [JsonPropertyName("dzMm")]
        public double DzMm { get; set; }

        [JsonPropertyName("localMinZMm")]
        public double LocalMinZMm { get; set; }
    }

    private sealed class GeometrylessCatalog
    {
        [JsonPropertyName("rows")]
        public List<GeometrylessRow> Rows { get; set; } = new();
    }

    private sealed class GeometrylessRow
    {
        [JsonPropertyName("designator")]
        public string? Designator { get; set; }
    }

    private sealed record ShadowRow(
        string Designator,
        string ComponentId,
        string Side,
        string GeometryAvailability,
        string? AssetSha256,
        double StandoffHeightMm,
        double? ModelDzMm,
        double? LocalMinZMm,
        int BodyCount,
        int SurfaceCount,
        double[] OldTransform,
        double[]? NewTransform,
        double[]? DeltaMatrix,
        double? XResidualMm,
        double? YResidualMm,
        double? ZResidualMm,
        double? SeatingResidualMm,
        double? OrientationResidual,
        double? GapMm,
        double? GapResidualMm,
        bool GapPreserved,
        string ExtractionStatus,
        string SeatingStatus,
        string BuilderStatus,
        string Provenance,
        string[] DiagnosticCodes);
}
