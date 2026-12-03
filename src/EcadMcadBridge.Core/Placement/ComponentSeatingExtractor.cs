using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using EcadMcadBridge.Core.Model;

namespace EcadMcadBridge.Core.Placement;

/// <summary>
/// Extracts the seating geometry of a placed Altium model from supplied local planar faces and the
/// placed model transform. It is pure Core: no Altium SDK, no SOLIDWORKS COM, no file access and no
/// production placement change.
/// </summary>
public static class ComponentSeatingExtractor
{
    /// <summary>The only coordinate system accepted by this extractor.</summary>
    public const string BoardLocalCoordinateSystem = "board-local-mm";

    /// <summary>The only length unit accepted by this extractor.</summary>
    public const string MillimetreUnits = "mm";

    private const double DegreesToRadians = Math.PI / 180.0;

    /// <summary>Extracts a shadow seating result for one component.</summary>
    public static ComponentSeatingExtractionResult Extract(SeatingExtractionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var tolerances = request.Tolerances;
        var path = DisplayPath(request);
        var diagnostics = new List<SeatingDiagnostic>();

        if (string.IsNullOrWhiteSpace(request.PcbRevision))
            Add(diagnostics, "SEAT-008", SeatingDiagnosticSeverity.Error, path, "PCB revision is required.");
        if (!string.Equals(request.Units, MillimetreUnits, StringComparison.OrdinalIgnoreCase))
            Add(diagnostics, "SEAT-006", SeatingDiagnosticSeverity.Error, path, "Only millimetres are supported.");
        if (!string.Equals(request.CoordinateSystem, BoardLocalCoordinateSystem, StringComparison.OrdinalIgnoreCase))
            Add(diagnostics, "SEAT-005", SeatingDiagnosticSeverity.Error, path, "Unknown coordinate system.");
        if (!TryValidateBoard(request.BoardSurface, out var boardError))
            Add(diagnostics, "SEAT-003", SeatingDiagnosticSeverity.Error, path, boardError!);

        if (diagnostics.Any(item => item.Severity == SeatingDiagnosticSeverity.Error))
            return Blocked(request, diagnostics, SeatingGeometryAvailability.Unavailable, "Blocked");

        if (request.DeclaredGeometryAvailability == SeatingGeometryAvailability.Geometryless)
        {
            if (request.Bodies.Any(body => body.GeometryAvailable && body.Faces.Count > 0))
            {
                Add(
                    diagnostics,
                    "SEAT-007",
                    SeatingDiagnosticSeverity.Error,
                    path,
                    "A Geometryless component must not supply 3D body faces.");
                return Blocked(request, diagnostics, SeatingGeometryAvailability.Geometryless, "Blocked");
            }

            Add(
                diagnostics,
                "SEAT-011",
                SeatingDiagnosticSeverity.Info,
                path,
                "Geometryless ECAD occurrence; no body and no synthetic seating surface.");
            return Geometryless(request, diagnostics);
        }

        var hasGeometry = request.Bodies.Any(body => body.GeometryAvailable && body.Faces.Count > 0);
        var availability = request.DeclaredGeometryAvailability switch
        {
            SeatingGeometryAvailability.Unavailable => SeatingGeometryAvailability.Unavailable,
            SeatingGeometryAvailability.Geometryless => SeatingGeometryAvailability.Geometryless,
            _ => hasGeometry
                ? SeatingGeometryAvailability.Available
                : SeatingGeometryAvailability.Unavailable,
        };

        if (!hasGeometry)
        {
            Add(
                diagnostics,
                "SEAT-010",
                SeatingDiagnosticSeverity.Warning,
                path,
                request.Bodies.Count == 0
                    ? "No model bodies were supplied; geometry is unavailable."
                    : "Model bodies exist but no transferable faces were supplied; geometry is unavailable.");
        }

        var bodyGeometries = new List<SeatingBodyGeometry>();
        var candidates = new List<Candidate>();
        var nearestFacing = new Dictionary<int, double>();

        foreach (var body in request.Bodies.OrderBy(item => item.BodyOrdinal))
        {
            var localMin = ResolveLocalMin(body);
            var localMax = ResolveLocalMax(body);
            var bodyPath = path + "/" + body.BodyOrdinal.ToString(CultureInfo.InvariantCulture);

            if (!body.GeometryAvailable || body.Faces.Count == 0)
            {
                bodyGeometries.Add(new SeatingBodyGeometry(
                    body.BodyOrdinal,
                    body.ModelAssetSha256,
                    body.PlacedModelTransform,
                    localMin,
                    localMax,
                    0,
                    null));
                continue;
            }

            if (!IsValidAssetSha(body.ModelAssetSha256))
            {
                Add(
                    diagnostics,
                    "SEAT-007",
                    SeatingDiagnosticSeverity.Error,
                    bodyPath,
                    "A 64-character SHA-256 of the exported model asset is required.");
                bodyGeometries.Add(new SeatingBodyGeometry(
                    body.BodyOrdinal,
                    body.ModelAssetSha256,
                    body.PlacedModelTransform,
                    localMin,
                    localMax,
                    body.Faces.Count,
                    null));
                continue;
            }

            if (body.ExpectedAssetSha256 is { } expected &&
                !string.Equals(expected, body.ModelAssetSha256, StringComparison.OrdinalIgnoreCase))
            {
                Add(
                    diagnostics,
                    "SEAT-007",
                    SeatingDiagnosticSeverity.Error,
                    bodyPath,
                    "The exported model asset does not match the expected source model hash.");
                bodyGeometries.Add(new SeatingBodyGeometry(
                    body.BodyOrdinal,
                    body.ModelAssetSha256,
                    body.PlacedModelTransform,
                    localMin,
                    localMax,
                    body.Faces.Count,
                    null));
                continue;
            }

            if (!IsProjectionCompatible(request.Side, body.Projection))
            {
                Add(
                    diagnostics,
                    "SEAT-014",
                    SeatingDiagnosticSeverity.Error,
                    bodyPath,
                    "Component side and body projection do not agree.");
                bodyGeometries.Add(new SeatingBodyGeometry(
                    body.BodyOrdinal,
                    body.ModelAssetSha256,
                    body.PlacedModelTransform,
                    localMin,
                    localMax,
                    body.Faces.Count,
                    null));
                continue;
            }

            if (!body.PlacedModelTransform.TryInvertRigid(out _))
            {
                Add(
                    diagnostics,
                    "SEAT-004",
                    SeatingDiagnosticSeverity.Error,
                    bodyPath,
                    "The placed model transform is not a finite rigid transform with determinant +1.");
                bodyGeometries.Add(new SeatingBodyGeometry(
                    body.BodyOrdinal,
                    body.ModelAssetSha256,
                    body.PlacedModelTransform,
                    localMin,
                    localMax,
                    body.Faces.Count,
                    null));
                continue;
            }

            var bodyCandidates = 0;
            var nearest = double.PositiveInfinity;
            foreach (var face in body.Faces)
            {
                if (face.PlanarityResidualMm is { } planarity &&
                    planarity > tolerances.PlaneFitToleranceMm)
                {
                    Add(
                        diagnostics,
                        "SEAT-015",
                        SeatingDiagnosticSeverity.Error,
                        bodyPath + "/face-" + face.SourceFaceIndex.ToString(CultureInfo.InvariantCulture),
                        "The seating face is not planar within the fit tolerance.");
                    continue;
                }

                if (face.AreaMm2 is { } area && area < tolerances.MinAreaMm2)
                    continue;

                if (Normalize(face.PlaneNormalLocal) is not { } normalLocal)
                {
                    Add(
                        diagnostics,
                        "SEAT-015",
                        SeatingDiagnosticSeverity.Error,
                        bodyPath + "/face-" + face.SourceFaceIndex.ToString(CultureInfo.InvariantCulture),
                        "The seating face normal is zero or not finite.");
                    continue;
                }

                var pointBoard = body.PlacedModelTransform.TransformPoint(face.PlanePointLocalMm);
                if (Normalize(body.PlacedModelTransform.TransformDirection(normalLocal)) is not { } normalBoard)
                {
                    Add(
                        diagnostics,
                        "SEAT-015",
                        SeatingDiagnosticSeverity.Error,
                        bodyPath + "/face-" + face.SourceFaceIndex.ToString(CultureInfo.InvariantCulture),
                        "The transformed seating face normal is zero.");
                    continue;
                }

                var outward = request.Side == ComponentSide.Top
                    ? new Vector3Mm(0, 0, 1)
                    : new Vector3Mm(0, 0, -1);
                var cosLimit = Math.Cos(tolerances.AngleToleranceDeg * DegreesToRadians);
                if (Dot(normalBoard, outward) >= -cosLimit)
                    continue;

                var distance = request.Side == ComponentSide.Top
                    ? pointBoard.Z - request.BoardSurface.TopZMm
                    : request.BoardSurface.BottomZMm - pointBoard.Z;

                if (distance < -tolerances.ContactToleranceMm)
                    continue;

                nearest = Math.Min(nearest, distance);
                if (distance >
                    tolerances.MaxAcceptedGapMm + tolerances.ContactBandToleranceMm)
                    continue;

                candidates.Add(new Candidate(
                    body,
                    face,
                    normalLocal,
                    pointBoard,
                    normalBoard,
                    distance));
                bodyCandidates++;
            }

            if (bodyCandidates == 0 && double.IsPositiveInfinity(nearest))
            {
                Add(
                    diagnostics,
                    "SEAT-001",
                    SeatingDiagnosticSeverity.Warning,
                    bodyPath,
                    "No face of this body opposes the board surface.");
            }

            var minimum = double.IsPositiveInfinity(nearest) ? (double?)null : nearest;
            if (minimum is { } value)
                nearestFacing[body.BodyOrdinal] = value;

            bodyGeometries.Add(new SeatingBodyGeometry(
                body.BodyOrdinal,
                body.ModelAssetSha256,
                body.PlacedModelTransform,
                localMin,
                localMax,
                body.Faces.Count,
                minimum));
        }

        if (diagnostics.Any(item => item.Severity == SeatingDiagnosticSeverity.Error))
        {
            return Blocked(
                request,
                diagnostics,
                availability,
                availability == SeatingGeometryAvailability.Unavailable
                    ? "GeometryUnavailable"
                    : "Blocked",
                bodyGeometries);
        }

        if (candidates.Count == 0)
        {
            if (TryApplyOperatorConfirmation(
                    request,
                    tolerances,
                    Array.Empty<Candidate>(),
                    Array.Empty<SeatingSurface>(),
                    out var operatorSurface,
                    diagnostics))
            {
                return OperatorConfirmed(request, operatorSurface!, availability, diagnostics, bodyGeometries);
            }

            var message = nearestFacing.Count > 0
                ? "The nearest facing surface is " +
                  nearestFacing.Values.Min().ToString("R", CultureInfo.InvariantCulture) +
                  " mm from the board surface, which is not an accepted seating distance."
                : "No usable seating face was found.";
            Add(diagnostics, "SEAT-001", SeatingDiagnosticSeverity.Error, path, message);
            return Unknown(
                request,
                diagnostics,
                availability,
                bodyGeometries,
                availability == SeatingGeometryAvailability.Unavailable
                    ? "GeometryUnavailable"
                    : "Unknown");
        }

        var minDistance = candidates.Min(item => item.DistanceMm);
        var nearestCluster = candidates
            .Where(item => Math.Abs(item.DistanceMm - minDistance) <= tolerances.SurfaceClusterToleranceMm)
            .ToArray();

        if (HasAmbiguousNormals(nearestCluster, tolerances.AngleToleranceDeg))
        {
            Add(
                diagnostics,
                "SEAT-002",
                SeatingDiagnosticSeverity.Error,
                path,
                "Two distinct seating planes are equally close; the seating surface is ambiguous.");
            return Blocked(request, diagnostics, availability, "Blocked", bodyGeometries);
        }

        var perBodyMinimum = candidates
            .GroupBy(item => item.Body.BodyOrdinal)
            .Select(group => group.Min(item => item.DistanceMm))
            .ToArray();
        if (perBodyMinimum.Length > 1 &&
            perBodyMinimum.Max() - perBodyMinimum.Min() >
            Math.Max(tolerances.SurfaceClusterToleranceMm, tolerances.GapProvenanceToleranceMm))
        {
            Add(
                diagnostics,
                "SEAT-013",
                SeatingDiagnosticSeverity.Error,
                path,
                "Bodies of the same component disagree on the seating plane.");
            return Blocked(request, diagnostics, availability, "Blocked", bodyGeometries);
        }

        var gap = Math.Max(0, minDistance);
        var contact = gap <= tolerances.ContactToleranceMm;
        var selected = contact
            ? candidates
                .Where(item =>
                    item.DistanceMm <= minDistance + tolerances.ContactBandToleranceMm)
                .ToArray()
            : nearestCluster;

        var surfaces = BuildSurfaces(request, selected, minDistance, tolerances);
        var gapProvenance = contact
            ? new SeatingGapProvenance(
                SeatingGapKind.PhysicalContact,
                null,
                null,
                null,
                0,
                tolerances.GapProvenanceToleranceMm)
            : BuildGapProvenance(selected, tolerances);

        SeatingStatus status;
        string method;
        double confidence;
        double residual;
        var distinctSurfaces = surfaces.Select(item => item.SurfaceId).Distinct(StringComparer.Ordinal).Count();

        if (contact)
        {
            status = distinctSurfaces >= 2
                ? SeatingStatus.ValidatedWithMultipleSeatingSurfaces
                : SeatingStatus.Validated;
            method = "PlacedModelFaceContact";
            confidence = 1.0;
            residual = 0;
        }
        else if (gapProvenance.Kind == SeatingGapKind.StandoffPlusDzPlusLocalMin)
        {
            status = SeatingStatus.ConfirmedPhysicalGap;
            method = "PlacedModelFaceGap";
            confidence = 1.0;
            residual = Math.Abs(gap - gapProvenance.SumMm!.Value);
        }
        else
        {
            if (TryApplyOperatorConfirmation(
                    request,
                    tolerances,
                    selected,
                    surfaces,
                    out var operatorSurface,
                    diagnostics))
            {
                return OperatorConfirmed(request, operatorSurface!, availability, diagnostics, bodyGeometries);
            }

            if (HasMultiplePlausiblePlanes(candidates, tolerances))
            {
                Add(
                    diagnostics,
                    "SEAT-002",
                    SeatingDiagnosticSeverity.Error,
                    path,
                    "Several plausible seating planes exist and none is proven by provenance.");
                return Blocked(request, diagnostics, availability, "Blocked", bodyGeometries);
            }

            Add(
                diagnostics,
                "SEAT-012",
                SeatingDiagnosticSeverity.Warning,
                path,
                "A non-zero gap is not explained by standoff + Dz + local minimum.");
            if (gapProvenance.SumMm is { } declaredGap)
            {
                Add(
                    diagnostics,
                    "SEAT-009",
                    SeatingDiagnosticSeverity.Error,
                    path,
                    "The measured gap differs from the declared provenance by " +
                    Math.Abs(gap - declaredGap).ToString("R", CultureInfo.InvariantCulture) +
                    " mm, above the tolerance.");
            }
            else
            {
                Add(
                    diagnostics,
                    "SEAT-008",
                    SeatingDiagnosticSeverity.Error,
                    path,
                    "The physical gap has no complete provenance.");
            }

            Add(
                diagnostics,
                "SEAT-001",
                SeatingDiagnosticSeverity.Error,
                path,
                "The seating plane cannot be validated.");
            return Unknown(request, diagnostics, availability, bodyGeometries, "Unknown");
        }

        var support = surfaces
            .Where(item => item.ContactClass == SeatingContactClass.Support)
            .ToArray();
        var assetSha = SingleAssetSha(request.Bodies);
        var geometry = new ComponentSeatingGeometry(
            request.ComponentId,
            request.Designator,
            request.PcbRevision,
            request.Side,
            bodyGeometries,
            surfaces,
            support,
            gap,
            gapProvenance,
            method,
            confidence,
            residual,
            diagnostics.ToArray());

        return new ComponentSeatingExtractionResult(
            request.ComponentId,
            request.Designator,
            request.PcbRevision,
            assetSha,
            status,
            availability,
            SeatingExtractionStatus.Extracted,
            geometry,
            diagnostics.ToArray());
    }

    private static SeatingSurface[] BuildSurfaces(
        SeatingExtractionRequest request,
        IReadOnlyList<Candidate> selected,
        double minDistance,
        SeatingToleranceProfile tolerances)
    {
        var surfaces = new List<SeatingSurface>(selected.Count);
        foreach (var candidate in selected
                     .OrderBy(item => item.DistanceMm)
                     .ThenBy(item => item.Body.BodyOrdinal)
                     .ThenBy(item => item.Face.SourceFaceIndex))
        {
            var atPrimary = Math.Abs(candidate.DistanceMm - minDistance) <=
                            tolerances.SurfaceClusterToleranceMm;
            var contactClass = candidate.Face.ContactClass ??
                               (atPrimary ? SeatingContactClass.Contact : SeatingContactClass.Support);
            surfaces.Add(new SeatingSurface(
                ComputeSurfaceId(
                    candidate.Body.ModelAssetSha256,
                    candidate.Face.SurfaceKey,
                    candidate.Face.PlanePointLocalMm,
                    candidate.NormalLocal,
                    candidate.Face.AreaMm2),
                candidate.Body.BodyOrdinal,
                candidate.Body.ModelAssetSha256,
                SeatingSurfaceKind.Planar,
                contactClass,
                candidate.Face.PlanePointLocalMm,
                candidate.NormalLocal,
                candidate.PointBoard,
                candidate.NormalBoard,
                candidate.DistanceMm,
                candidate.Face.AreaMm2,
                "PlacedModelFace",
                "AltiumModelDerived",
                candidate.Face.PlanarityResidualMm ?? 0));
        }

        return surfaces.ToArray();
    }

    private static SeatingGapProvenance BuildGapProvenance(
        IReadOnlyList<Candidate> selected,
        SeatingToleranceProfile tolerances)
    {
        var tolerance = tolerances.GapProvenanceToleranceMm;

        foreach (var body in selected
                     .Select(item => item.Body)
                     .DistinctBy(body => body.BodyOrdinal))
        {
            var standoff = body.StandoffHeightMm;
            var dz = body.ModelDzMm;
            var localMin = body.LocalMinZMm ?? ResolveLocalMin(body);
            if (standoff is null || dz is null || localMin is null)
                continue;

            var sum = standoff.Value + dz.Value + localMin.Value;
            var explained = selected.All(item =>
                                Math.Abs(item.DistanceMm - sum) <= tolerance) &&
                            sum >= 0 &&
                            sum <= tolerances.MaxAcceptedGapMm;
            if (explained)
            {
                return new SeatingGapProvenance(
                    SeatingGapKind.StandoffPlusDzPlusLocalMin,
                    standoff,
                    dz,
                    localMin,
                    sum,
                    tolerance);
            }
        }

        var first = selected[0].Body;
        var firstStandoff = first.StandoffHeightMm;
        var firstDz = first.ModelDzMm;
        var firstLocalMin = first.LocalMinZMm ?? ResolveLocalMin(first);
        double? firstSum = firstStandoff is not null && firstDz is not null && firstLocalMin is not null
            ? firstStandoff.Value + firstDz.Value + firstLocalMin.Value
            : null;
        return new SeatingGapProvenance(
            SeatingGapKind.NotApplicable,
            firstStandoff,
            firstDz,
            firstLocalMin,
            firstSum,
            tolerance);
    }

    private static bool TryApplyOperatorConfirmation(
        SeatingExtractionRequest request,
        SeatingToleranceProfile tolerances,
        IReadOnlyList<Candidate> selected,
        IReadOnlyList<SeatingSurface> surfaces,
        out SeatingSurface? surface,
        List<SeatingDiagnostic> diagnostics)
    {
        surface = null;
        var confirmation = request.OperatorConfirmation;
        if (confirmation is null)
            return false;

        var path = DisplayPath(request);
        if (!string.Equals(confirmation.ComponentId, request.ComponentId, StringComparison.Ordinal) ||
            !string.Equals(confirmation.PcbRevision, request.PcbRevision, StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(confirmation.AssetSha256) ||
            string.IsNullOrWhiteSpace(confirmation.SurfaceId) ||
            string.IsNullOrWhiteSpace(confirmation.Operator) ||
            string.IsNullOrWhiteSpace(confirmation.Reason))
        {
            Add(
                diagnostics,
                "SEAT-008",
                SeatingDiagnosticSeverity.Warning,
                path,
                "The operator confirmation is incomplete or does not match this component/revision/asset.");
            return false;
        }

        var matching = surfaces.FirstOrDefault(item =>
            string.Equals(item.SurfaceId, confirmation.SurfaceId, StringComparison.Ordinal));
        if (matching is not null)
        {
            surface = matching with
            {
                Method = "OperatorConfirmed",
                Provenance = "OperatorConfirmed",
            };
            return true;
        }

        if (confirmation.PlanePointLocalMm is not { } pointLocal ||
            confirmation.PlaneNormalLocal is not { } normalLocal ||
            Normalize(normalLocal) is not { } unitNormal)
        {
            Add(
                diagnostics,
                "SEAT-008",
                SeatingDiagnosticSeverity.Warning,
                path,
                "The operator confirmation names an unknown surface id and supplies no valid plane.");
            return false;
        }

        var body = selected.Count > 0 ? selected[0].Body : request.Bodies.FirstOrDefault();
        if (body is null)
        {
            Add(
                diagnostics,
                "SEAT-008",
                SeatingDiagnosticSeverity.Warning,
                path,
                "The operator confirmation supplies a plane but no body exists.");
            return false;
        }

        if (!string.Equals(confirmation.AssetSha256, body.ModelAssetSha256, StringComparison.OrdinalIgnoreCase))
        {
            Add(
                diagnostics,
                "SEAT-008",
                SeatingDiagnosticSeverity.Warning,
                path,
                "The operator confirmation asset hash does not match the body asset.");
            return false;
        }

        var pointBoard = body.PlacedModelTransform.TransformPoint(pointLocal);
        if (Normalize(body.PlacedModelTransform.TransformDirection(unitNormal)) is not { } normalBoard)
            return false;

        var distance = request.Side == ComponentSide.Top
            ? pointBoard.Z - request.BoardSurface.TopZMm
            : request.BoardSurface.BottomZMm - pointBoard.Z;

        surface = new SeatingSurface(
            confirmation.SurfaceId,
            body.BodyOrdinal,
            body.ModelAssetSha256,
            SeatingSurfaceKind.Planar,
            SeatingContactClass.Contact,
            pointLocal,
            unitNormal,
            pointBoard,
            normalBoard,
            distance,
            null,
            "OperatorConfirmed",
            "OperatorConfirmed",
            0);
        return true;
    }

    private static bool HasAmbiguousNormals(
        IReadOnlyList<Candidate> cluster,
        double angleToleranceDeg)
    {
        if (cluster.Count < 2)
            return false;

        var cosLimit = Math.Cos(2 * angleToleranceDeg * DegreesToRadians);
        for (var i = 0; i < cluster.Count; i++)
        {
            for (var j = i + 1; j < cluster.Count; j++)
            {
                if (Dot(cluster[i].NormalBoard, cluster[j].NormalBoard) < cosLimit)
                    return true;
            }
        }

        return false;
    }

    private static bool HasMultiplePlausiblePlanes(
        IReadOnlyList<Candidate> candidates,
        SeatingToleranceProfile tolerances)
    {
        if (candidates.Count < 2)
            return false;

        var ordered = candidates
            .Select(item => item.DistanceMm)
            .OrderBy(distance => distance)
            .ToArray();
        var planes = 1;
        for (var index = 1; index < ordered.Length; index++)
        {
            if (ordered[index] - ordered[index - 1] >
                tolerances.SurfaceClusterToleranceMm)
                planes++;
        }

        return planes > 1;
    }

    private static ComponentSeatingExtractionResult Geometryless(
        SeatingExtractionRequest request,
        List<SeatingDiagnostic> diagnostics)
    {
        var geometry = EmptyGeometry(
            request,
            Array.Empty<SeatingBodyGeometry>(),
            "Geometryless",
            null,
            new SeatingGapProvenance(
                SeatingGapKind.NotApplicable,
                null,
                null,
                null,
                null,
                request.Tolerances.GapProvenanceToleranceMm),
            diagnostics);
        return new ComponentSeatingExtractionResult(
            request.ComponentId,
            request.Designator,
            request.PcbRevision,
            null,
            SeatingStatus.NotApplicable,
            SeatingGeometryAvailability.Geometryless,
            SeatingExtractionStatus.Geometryless,
            geometry,
            diagnostics.ToArray());
    }

    private static ComponentSeatingExtractionResult OperatorConfirmed(
        SeatingExtractionRequest request,
        SeatingSurface surface,
        SeatingGeometryAvailability availability,
        List<SeatingDiagnostic> diagnostics,
        IReadOnlyList<SeatingBodyGeometry>? bodies = null)
    {
        var gap = Math.Max(0, surface.DistanceToSurfaceMm);
        var provenance = new SeatingGapProvenance(
            SeatingGapKind.OperatorConfirmed,
            null,
            null,
            null,
            gap,
            request.Tolerances.GapProvenanceToleranceMm);
        var geometry = EmptyGeometry(
            request,
            bodies ?? Array.Empty<SeatingBodyGeometry>(),
            "OperatorConfirmed",
            gap,
            provenance,
            diagnostics,
            [surface]);
        return new ComponentSeatingExtractionResult(
            request.ComponentId,
            request.Designator,
            request.PcbRevision,
            surface.ModelAssetSha256,
            SeatingStatus.OperatorConfirmed,
            availability,
            availability == SeatingGeometryAvailability.Unavailable
                ? SeatingExtractionStatus.GeometryUnavailable
                : SeatingExtractionStatus.Extracted,
            geometry,
            diagnostics.ToArray());
    }

    private static ComponentSeatingExtractionResult Unknown(
        SeatingExtractionRequest request,
        List<SeatingDiagnostic> diagnostics,
        SeatingGeometryAvailability availability,
        IReadOnlyList<SeatingBodyGeometry> bodies,
        string method)
    {
        var geometry = EmptyGeometry(
            request,
            bodies,
            method,
            null,
            new SeatingGapProvenance(
                SeatingGapKind.NotApplicable,
                null,
                null,
                null,
                null,
                request.Tolerances.GapProvenanceToleranceMm),
            diagnostics);
        return new ComponentSeatingExtractionResult(
            request.ComponentId,
            request.Designator,
            request.PcbRevision,
            SingleAssetSha(request.Bodies),
            SeatingStatus.Unknown,
            availability,
            availability == SeatingGeometryAvailability.Unavailable
                ? SeatingExtractionStatus.GeometryUnavailable
                : SeatingExtractionStatus.Extracted,
            geometry,
            diagnostics.ToArray());
    }

    private static ComponentSeatingExtractionResult Blocked(
        SeatingExtractionRequest request,
        List<SeatingDiagnostic> diagnostics,
        SeatingGeometryAvailability availability,
        string method,
        IReadOnlyList<SeatingBodyGeometry>? bodies = null)
    {
        var geometry = EmptyGeometry(
            request,
            bodies ?? Array.Empty<SeatingBodyGeometry>(),
            method,
            null,
            new SeatingGapProvenance(
                SeatingGapKind.NotApplicable,
                null,
                null,
                null,
                null,
                request.Tolerances.GapProvenanceToleranceMm),
            diagnostics);
        return new ComponentSeatingExtractionResult(
            request.ComponentId,
            request.Designator,
            request.PcbRevision,
            SingleAssetSha(request.Bodies),
            SeatingStatus.Blocked,
            availability,
            SeatingExtractionStatus.Blocked,
            geometry,
            diagnostics.ToArray());
    }

    private static ComponentSeatingGeometry EmptyGeometry(
        SeatingExtractionRequest request,
        IReadOnlyList<SeatingBodyGeometry> bodies,
        string method,
        double? gapMm,
        SeatingGapProvenance provenance,
        IReadOnlyList<SeatingDiagnostic> diagnostics,
        IReadOnlyList<SeatingSurface>? surfaces = null)
    {
        var selected = surfaces ?? Array.Empty<SeatingSurface>();
        return new ComponentSeatingGeometry(
            request.ComponentId,
            request.Designator,
            request.PcbRevision,
            request.Side,
            bodies,
            selected,
            Array.Empty<SeatingSurface>(),
            gapMm,
            provenance,
            method,
            method == "OperatorConfirmed" ? 0.5 : 0,
            0,
            diagnostics.ToArray());
    }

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

    private static bool IsProjectionCompatible(
        ComponentSide side,
        ComponentBodyProjection projection) =>
        projection != ComponentBodyProjection.Unknown &&
        (side == ComponentSide.Top
            ? projection == ComponentBodyProjection.Top
            : projection == ComponentBodyProjection.Bottom);

    private static bool IsValidAssetSha(string? sha) =>
        sha is { Length: 64 } &&
        sha.All(character =>
            character is >= '0' and <= '9' or >= 'a' and <= 'f' or >= 'A' and <= 'F');

    private static double? ResolveLocalMin(SeatingBodyInput body) =>
        body.LocalMinZMm ?? (body.Faces.Count == 0
            ? null
            : body.Faces.Min(face => face.PlanePointLocalMm.Z));

    private static double? ResolveLocalMax(SeatingBodyInput body) =>
        body.LocalMaxZMm ?? (body.Faces.Count == 0
            ? null
            : body.Faces.Max(face => face.PlanePointLocalMm.Z));

    private static string? SingleAssetSha(IReadOnlyList<SeatingBodyInput> bodies)
    {
        var hashes = bodies
            .Select(body => body.ModelAssetSha256)
            .Where(hash => !string.IsNullOrWhiteSpace(hash))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return hashes.Length == 1 ? hashes[0] : null;
    }

    private static string ComputeSurfaceId(
        string? assetSha,
        string? surfaceKey,
        Vector3Mm point,
        Vector3Mm normal,
        double? area)
    {
        var text = string.Join(
            "|",
            assetSha ?? string.Empty,
            surfaceKey ?? string.Empty,
            Round(point.X),
            Round(point.Y),
            Round(point.Z),
            Round(normal.X),
            Round(normal.Y),
            Round(normal.Z),
            area.HasValue ? Round(area.Value) : "na");
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(text));
        return Convert.ToHexString(hash)[..16].ToLowerInvariant();
    }

    private static string Round(double value) =>
        Math.Round(value, 6, MidpointRounding.AwayFromZero)
            .ToString("F6", CultureInfo.InvariantCulture);

    private static Vector3Mm? Normalize(Vector3Mm value)
    {
        var length = value.Length;
        if (!double.IsFinite(length) || length <= 1e-12)
            return null;
        return new Vector3Mm(value.X / length, value.Y / length, value.Z / length);
    }

    private static double Dot(Vector3Mm left, Vector3Mm right) =>
        left.X * right.X + left.Y * right.Y + left.Z * right.Z;

    private static string DisplayPath(SeatingExtractionRequest request) =>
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

    private readonly record struct Candidate(
        SeatingBodyInput Body,
        SeatingFaceInput Face,
        Vector3Mm NormalLocal,
        Vector3Mm PointBoard,
        Vector3Mm NormalBoard,
        double DistanceMm);
}
