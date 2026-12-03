namespace EcadMcadBridge.Core.Placement;

/// <summary>
/// Solves the universal seating placement transform from an extractor result and the actual placed
/// model transform. It never re-detects seating surfaces and never changes the production pipeline.
/// </summary>
public static class UniversalSeatingPlacementTransformBuilder
{
    /// <summary>Solves one component placement.</summary>
    public static UniversalPlacementSolution Build(UniversalPlacementRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var extraction = request.Extraction;
        var path = DisplayPath(request);
        var diagnostics = new List<SeatingDiagnostic>();
        var tolerances = request.Tolerances;

        if (!string.Equals(request.PcbRevision, extraction.PcbRevision, StringComparison.Ordinal))
        {
            Add(
                diagnostics,
                "SEAT-008",
                SeatingDiagnosticSeverity.Error,
                path,
                "PCB revision does not match the extraction.");
        }

        if (!string.Equals(request.ComponentId, extraction.ComponentId, StringComparison.Ordinal) ||
            !string.Equals(request.Designator, extraction.Designator, StringComparison.Ordinal))
        {
            Add(
                diagnostics,
                "SEAT-008",
                SeatingDiagnosticSeverity.Error,
                path,
                "Component identity does not match the extraction.");
        }

        if (request.AssetSha256 is { } expectedAsset &&
            extraction.AssetSha256 is { } actualAsset &&
            !string.Equals(expectedAsset, actualAsset, StringComparison.OrdinalIgnoreCase))
        {
            Add(
                diagnostics,
                "SEAT-007",
                SeatingDiagnosticSeverity.Error,
                path,
                "The requested asset SHA-256 does not match the extraction.");
        }

        if (request.Side != extraction.Geometry.Side)
        {
            Add(
                diagnostics,
                "SEAT-014",
                SeatingDiagnosticSeverity.Error,
                path,
                "The requested side does not match the extracted seating side.");
        }

        if (!TryValidateBoard(request.BoardSurface, out var boardError))
        {
            Add(
                diagnostics,
                "SEAT-003",
                SeatingDiagnosticSeverity.Error,
                path,
                boardError!);
        }

        if (diagnostics.Any(item => item.Severity == SeatingDiagnosticSeverity.Error))
            return Empty(request, UniversalPlacementStatus.Blocked, diagnostics, "Blocked");

        if (extraction.GeometryAvailability == SeatingGeometryAvailability.Geometryless ||
            extraction.SeatingStatus == SeatingStatus.NotApplicable)
        {
            return Empty(request, UniversalPlacementStatus.Geometryless, diagnostics, "Geometryless");
        }

        if (extraction.SeatingStatus == SeatingStatus.Blocked ||
            extraction.ExtractionStatus == SeatingExtractionStatus.Blocked)
        {
            Add(
                diagnostics,
                "UNI-003",
                SeatingDiagnosticSeverity.Error,
                path,
                "The extractor returned a blocked seating result.");
            return Empty(request, UniversalPlacementStatus.Blocked, diagnostics, "Blocked");
        }

        if (extraction.SeatingStatus == SeatingStatus.Unknown)
        {
            Add(
                diagnostics,
                "UNI-003",
                SeatingDiagnosticSeverity.Warning,
                path,
                "The extractor returned an unknown seating result.");
            return Empty(request, UniversalPlacementStatus.Unknown, diagnostics, "Unknown");
        }

        var surfaces = extraction.Geometry.SeatingSurfaces;
        if (surfaces.Count == 0)
        {
            Add(
                diagnostics,
                "UNI-002",
                SeatingDiagnosticSeverity.Error,
                path,
                "No seating surface is available to solve the transform.");
            return Empty(request, UniversalPlacementStatus.Unknown, diagnostics, "Unknown");
        }

        if (!request.PlacedModelTransform.TryInvertRigid(out _))
        {
            Add(
                diagnostics,
                "SEAT-004",
                SeatingDiagnosticSeverity.Error,
                path,
                "The placed model transform is not a finite rigid transform with determinant +1.");
            return Empty(request, UniversalPlacementStatus.Blocked, diagnostics, "Blocked");
        }

        var rotation = RotationOf(request.PlacedModelTransform);
        var placed = request.PlacedModelTransform;
        var assetOffset = rotation.TransformDirection(request.AssetOriginLocalMm);
        var translationX = placed[0, 3] + assetOffset.X;
        var translationY = placed[1, 3] + assetOffset.Y;

        var primary = surfaces
            .OrderBy(surface => surface.DistanceToSurfaceMm)
            .ThenBy(surface => surface.SurfaceId, StringComparer.Ordinal)
            .First();
        var gap = extraction.Geometry.GapMm ?? 0;
        var surfaceZ = request.Side == ComponentSide.Top
            ? request.BoardSurface.TopZMm
            : request.BoardSurface.BottomZMm;
        var sign = request.Side == ComponentSide.Top ? 1 : -1;
        var rotatedPrimary = rotation.TransformPoint(primary.PlanePointLocalMm);
        var translationZ = surfaceZ + sign * gap - rotatedPrimary.Z;

        var solved = Matrix4x4D.Multiply(
            Matrix4x4D.Multiply(
                Matrix4x4D.CreateTranslation(translationX, translationY, translationZ),
                rotation),
            Matrix4x4D.CreateTranslation(
                -request.AssetOriginLocalMm.X,
                -request.AssetOriginLocalMm.Y,
                -request.AssetOriginLocalMm.Z));

        var surfaceResiduals = new List<UniversalSurfaceResidual>(surfaces.Count);
        var maximumSeating = 0.0;
        foreach (var surface in surfaces)
        {
            var point = solved.TransformPoint(surface.PlanePointLocalMm);
            var expectedZ = surfaceZ + sign * surface.DistanceToSurfaceMm;
            var residual = point.Z - expectedZ;
            maximumSeating = Math.Max(maximumSeating, Math.Abs(residual));
            surfaceResiduals.Add(new UniversalSurfaceResidual(
                surface.SurfaceId,
                expectedZ,
                point.Z,
                residual));
        }

        var primaryBoard = solved.TransformPoint(primary.PlanePointLocalMm);
        var measuredGap = sign * (primaryBoard.Z - surfaceZ);
        var gapResidual = Math.Abs(measuredGap - gap);
        var gapPreserved = gapResidual <= tolerances.GapToleranceMm;

        double? xResidual = null;
        double? yResidual = null;
        double? zResidual = null;
        double? orientationResidual = null;
        if (request.ReferenceTransform is { } reference)
        {
            xResidual = solved[0, 3] - reference[0, 3];
            yResidual = solved[1, 3] - reference[1, 3];
            zResidual = solved[2, 3] - reference[2, 3];
            orientationResidual = MaxOrientationDelta(rotation, RotationOf(reference));
        }

        UniversalPlacementStatus status;
        if (request.Side == ComponentSide.Bottom && !request.BottomTransformConfirmed)
        {
            status = UniversalPlacementStatus.OperatorConfirmationRequired;
            Add(
                diagnostics,
                "UNI-001",
                SeatingDiagnosticSeverity.Warning,
                path,
                "The actual Altium Bottom transform is not independently confirmed (OQ-01); " +
                "the transform is shadow-only and operator confirmation is required.");
        }
        else if (maximumSeating > tolerances.SeatingToleranceMm ||
                 gapResidual > tolerances.GapToleranceMm ||
                 IsTranslationOutOfTolerance(xResidual, tolerances) ||
                 IsTranslationOutOfTolerance(yResidual, tolerances) ||
                 IsTranslationOutOfTolerance(zResidual, tolerances) ||
                 (orientationResidual is { } orientation &&
                  orientation > tolerances.OrientationTolerance))
        {
            status = UniversalPlacementStatus.Blocked;
            Add(
                diagnostics,
                "UNI-005",
                SeatingDiagnosticSeverity.Error,
                path,
                "The solved placement residual exceeds the category tolerance.");
        }
        else
        {
            status = UniversalPlacementStatus.Validated;
        }

        var provenance =
            "seating=" + extraction.Geometry.Method +
            "; gap=" + extraction.Geometry.GapProvenance.Kind +
            "; geometry=" + extraction.GeometryAvailability +
            "; transform=AltiumPlacedModelTransform";

        return new UniversalPlacementSolution(
            request.ComponentId,
            request.Designator,
            request.Side,
            status,
            solved,
            maximumSeating,
            xResidual,
            yResidual,
            zResidual,
            orientationResidual,
            gap,
            gapResidual,
            gapPreserved,
            provenance,
            surfaceResiduals.ToArray(),
            diagnostics.ToArray());
    }

    private static UniversalPlacementSolution Empty(
        UniversalPlacementRequest request,
        UniversalPlacementStatus status,
        List<SeatingDiagnostic> diagnostics,
        string provenance) =>
        new(
            request.ComponentId,
            request.Designator,
            request.Side,
            status,
            null,
            null,
            null,
            null,
            null,
            null,
            request.Extraction.Geometry.GapMm,
            null,
            false,
            provenance,
            Array.Empty<UniversalSurfaceResidual>(),
            diagnostics.ToArray());

    private static Matrix4x4D RotationOf(Matrix4x4D matrix) =>
        new(
            matrix[0, 0], matrix[0, 1], matrix[0, 2], 0,
            matrix[1, 0], matrix[1, 1], matrix[1, 2], 0,
            matrix[2, 0], matrix[2, 1], matrix[2, 2], 0,
            0, 0, 0, 1);

    private static double MaxOrientationDelta(Matrix4x4D left, Matrix4x4D right)
    {
        var maximum = 0.0;
        for (var row = 0; row < 3; row++)
        {
            for (var column = 0; column < 3; column++)
            {
                maximum = Math.Max(maximum, Math.Abs(left[row, column] - right[row, column]));
            }
        }

        return maximum;
    }

    private static bool IsTranslationOutOfTolerance(
        double? residual,
        UniversalPlacementToleranceProfile tolerances) =>
        residual is { } value && Math.Abs(value) > tolerances.TranslationToleranceMm;

    private static bool TryValidateBoard(SeatingBoardSurface board, out string? error)
    {
        if (!double.IsFinite(board.TopZMm) ||
            !double.IsFinite(board.BottomZMm) ||
            !double.IsFinite(board.ThicknessMm) ||
            board.TopZMm <= board.BottomZMm ||
            board.ThicknessMm <= 0 ||
            Math.Abs(board.TopZMm - board.BottomZMm - board.ThicknessMm) > 1e-6)
        {
            error = "Board surfaces must be finite, top > bottom, and match a positive thickness.";
            return false;
        }

        error = null;
        return true;
    }

    private static string DisplayPath(UniversalPlacementRequest request) =>
        string.IsNullOrWhiteSpace(request.Designator)
            ? request.ComponentId
            : request.Designator;

    private static void Add(
        List<SeatingDiagnostic> diagnostics,
        string code,
        SeatingDiagnosticSeverity severity,
        string path,
        string message) =>
        diagnostics.Add(new SeatingDiagnostic(code, severity, path, message));
}
