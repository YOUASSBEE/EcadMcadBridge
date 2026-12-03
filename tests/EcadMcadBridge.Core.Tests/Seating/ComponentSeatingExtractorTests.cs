using System.Text.Json;
using EcadMcadBridge.Core.Model;
using EcadMcadBridge.Core.Placement;
using Xunit;

namespace EcadMcadBridge.Core.Tests.Seating;

public sealed class ComponentSeatingExtractorTests
{
    [Theory]
    [InlineData("P1", SeatingStatus.ValidatedWithMultipleSeatingSurfaces, 2)]
    [InlineData("P2", SeatingStatus.ValidatedWithMultipleSeatingSurfaces, 2)]
    [InlineData("P3", SeatingStatus.ValidatedWithMultipleSeatingSurfaces, 2)]
    [InlineData("P4", SeatingStatus.ValidatedWithMultipleSeatingSurfaces, 2)]
    [InlineData("P5", SeatingStatus.ValidatedWithMultipleSeatingSurfaces, 2)]
    [InlineData("T1", SeatingStatus.Validated, 1)]
    [InlineData("J1", SeatingStatus.ValidatedWithMultipleSeatingSurfaces, 4)]
    [InlineData("J2", SeatingStatus.ValidatedWithMultipleSeatingSurfaces, 4)]
    [InlineData("L2", SeatingStatus.Validated, 1)]
    [InlineData("T2", SeatingStatus.Validated, 1)]
    [InlineData("U9", SeatingStatus.Validated, 1)]
    [InlineData("C1", SeatingStatus.ValidatedWithMultipleSeatingSurfaces, 2)]
    [InlineData("C10", SeatingStatus.ValidatedWithMultipleSeatingSurfaces, 3)]
    [InlineData("U3", SeatingStatus.ValidatedWithMultipleSeatingSurfaces, 3)]
    public void ContactControls_ReproduceSeating(string designator, SeatingStatus expectedStatus, int expectedSurfaces)
    {
        var result = ComponentSeatingExtractor.Extract(Resolve(designator));

        Assert.Equal(expectedStatus, result.SeatingStatus);
        Assert.Equal(SeatingGeometryAvailability.Available, result.GeometryAvailability);
        Assert.Equal(SeatingExtractionStatus.Extracted, result.ExtractionStatus);
        Assert.Equal(0, result.Geometry.GapMm!.Value, 6);
        Assert.Equal(SeatingGapKind.PhysicalContact, result.Geometry.GapProvenance.Kind);
        Assert.Equal(expectedSurfaces, result.Geometry.SeatingSurfaces.Count);
        Assert.All(
            result.Geometry.SeatingSurfaces,
            surface => Assert.InRange(surface.DistanceToSurfaceMm, -1e-6, 0.02));

        var minimumZ = result.Geometry.SeatingSurfaces.Min(surface => surface.PlanePointBoardMm.Z);
        Assert.InRange(minimumZ, SeatingFixtureCatalog.BoardTop - 1e-6, SeatingFixtureCatalog.BoardTop + 1e-6);
        Assert.NotEmpty(result.Geometry.Bodies);
    }

    [Fact]
    public void BottomControl_UsesTheBottomSurfaceWithoutMirroringTheContract()
    {
        var result = ComponentSeatingExtractor.Extract(SeatingFixtureCatalog.C34Bottom());

        Assert.Equal(SeatingStatus.ValidatedWithMultipleSeatingSurfaces, result.SeatingStatus);
        Assert.Equal(SeatingGeometryAvailability.Available, result.GeometryAvailability);
        Assert.Equal(3, result.Geometry.SeatingSurfaces.Count);
        Assert.All(
            result.Geometry.SeatingSurfaces,
            surface => Assert.Equal(1, surface.PlaneNormalBoard.Z, 9));
        Assert.All(
            result.Geometry.SeatingSurfaces,
            surface => Assert.InRange(
                surface.PlanePointBoardMm.Z,
                SeatingFixtureCatalog.BoardBottom - 0.02,
                SeatingFixtureCatalog.BoardBottom + 1e-6));
        Assert.Equal(0, result.Geometry.GapMm!.Value, 6);
    }

    [Theory]
    [InlineData("L1", 0.0253996, -0.2, 0.2126996)]
    [InlineData("U1", 0.0253989, -0.55, 0.5626989)]
    [InlineData("U4", 0.0253989, -0.55, 0.5626989)]
    [InlineData("U6", 0.0253989, -0.55, 0.5626989)]
    [InlineData("U10", 0.0253989, -0.55, 0.5626989)]
    [InlineData("UA1", 0.02539908, -1.095, 1.10769908)]
    [InlineData("UA2", 0.02539908, -1.095, 1.10769908)]
    public void ConfirmedPhysicalGap_PreservesAltiumGapWithoutCompensation(
        string designator,
        double expectedGap,
        double localMin,
        double dz)
    {
        var result = ComponentSeatingExtractor.Extract(Resolve(designator));

        Assert.Equal(SeatingStatus.ConfirmedPhysicalGap, result.SeatingStatus);
        Assert.Equal(SeatingExtractionStatus.Extracted, result.ExtractionStatus);
        Assert.Equal(expectedGap, result.Geometry.GapMm!.Value, 9);
        Assert.Equal(expectedGap, result.Geometry.SeatingSurfaces[0].DistanceToSurfaceMm, 9);
        Assert.Single(result.Geometry.SeatingSurfaces);

        var provenance = result.Geometry.GapProvenance;
        Assert.Equal(SeatingGapKind.StandoffPlusDzPlusLocalMin, provenance.Kind);
        Assert.Equal(0.0127, provenance.StandoffHeightMm!.Value, 9);
        Assert.Equal(dz, provenance.DzMm!.Value, 9);
        Assert.Equal(localMin, provenance.LocalMinZMm!.Value, 9);
        Assert.Equal(expectedGap, provenance.SumMm!.Value, 9);

        var surfaceZ = result.Geometry.SeatingSurfaces[0].PlanePointBoardMm.Z;
        Assert.Equal(SeatingFixtureCatalog.BoardTop + expectedGap, surfaceZ, 9);
        Assert.True(surfaceZ > SeatingFixtureCatalog.BoardTop + 0.02);
    }

    [Fact]
    public void StandoffHeight_IsNotUsedAsSeatingHeight()
    {
        // P1 has a -3.95 mm standoff metadata value; the seating face is exactly on the board.
        var result = ComponentSeatingExtractor.Extract(SeatingFixtureCatalog.P1());

        Assert.Equal(0, result.Geometry.GapMm!.Value, 9);
        Assert.All(
            result.Geometry.SeatingSurfaces,
            surface => Assert.Equal(SeatingFixtureCatalog.BoardTop, surface.PlanePointBoardMm.Z, 6));
        Assert.NotEqual(3.95, result.Geometry.GapMm!.Value);
    }

    [Fact]
    public void BoundingBoxMinimum_IsNotUsedAsSeatingSurface()
    {
        var transform = Matrix4x4D.CreateTranslation(0, 0, SeatingFixtureCatalog.BoardTop);
        var body = new SeatingBodyInput(
            0,
            SeatingFixtureCatalog.AssetExtra,
            ComponentModelRepresentation.Generic,
            ComponentModelSourceOrigin.Embedded,
            ComponentBodyProjection.Top,
            0,
            null,
            -10,
            null,
            transform,
            [new SeatingFaceInput(0, Vector3Mm.Zero, new Vector3Mm(0, 0, -1), 1)],
            ModelDzMm: 0);
        var request = new SeatingExtractionRequest
        {
            PcbRevision = SeatingFixtureCatalog.Revision,
            ComponentId = "altium:component:BBOX",
            Designator = "BBOX",
            Footprint = "SYNTH",
            Side = ComponentSide.Top,
            ComponentPositionBoardMm = new Vector2Mm(0, 0),
            ComponentRotationDeg = 0,
            BoardSurface = SeatingFixtureCatalog.Board,
            Bodies = [body],
        };

        var result = ComponentSeatingExtractor.Extract(request);

        Assert.Equal(SeatingStatus.Validated, result.SeatingStatus);
        Assert.Equal(-10, result.Geometry.Bodies[0].LocalMinZMm!.Value, 9);
        Assert.Equal(SeatingFixtureCatalog.BoardTop, result.Geometry.SeatingSurfaces[0].PlanePointBoardMm.Z, 9);
    }

    [Theory]
    [InlineData("C3", "altium:component:CKQBALJU")]
    [InlineData("C4", "altium:component:RWTWBEER")]
    [InlineData("C5", "altium:component:LDQTTLHD")]
    public void Geometryless_PreservesIdentityWithoutSyntheticGeometry(string designator, string componentId)
    {
        var result = ComponentSeatingExtractor.Extract(
            SeatingFixtureCatalog.Geometryless(designator, componentId));

        Assert.Equal(SeatingStatus.NotApplicable, result.SeatingStatus);
        Assert.Equal(SeatingGeometryAvailability.Geometryless, result.GeometryAvailability);
        Assert.Equal(SeatingExtractionStatus.Geometryless, result.ExtractionStatus);
        Assert.Equal(componentId, result.ComponentId);
        Assert.Equal(designator, result.Designator);
        Assert.Equal(SeatingFixtureCatalog.Revision, result.PcbRevision);
        Assert.Empty(result.Geometry.SeatingSurfaces);
        Assert.Empty(result.Geometry.Bodies);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == "SEAT-011");
    }

    [Fact]
    public void GeometryUnavailable_WithScopedOperatorPlane_ProducesSeatingWithoutGeometry()
    {
        var result = ComponentSeatingExtractor.Extract(SeatingFixtureCatalog.UnavailableWithOperatorPlane());

        Assert.Equal(SeatingStatus.OperatorConfirmed, result.SeatingStatus);
        Assert.Equal(SeatingGeometryAvailability.Unavailable, result.GeometryAvailability);
        Assert.Equal(SeatingExtractionStatus.GeometryUnavailable, result.ExtractionStatus);
        Assert.Single(result.Geometry.SeatingSurfaces);
        Assert.Equal("operator-surface-1", result.Geometry.SeatingSurfaces[0].SurfaceId);
        Assert.Equal(SeatingGapKind.OperatorConfirmed, result.Geometry.GapProvenance.Kind);
        Assert.Equal(0, result.Geometry.GapMm!.Value, 9);
    }

    [Fact]
    public void GeometryUnavailable_WithoutASeatingSource_IsUnknownAndNonBlocking()
    {
        var result = ComponentSeatingExtractor.Extract(SeatingFixtureCatalog.UnavailableWithoutConfirmation());

        Assert.Equal(SeatingStatus.Unknown, result.SeatingStatus);
        Assert.Equal(SeatingGeometryAvailability.Unavailable, result.GeometryAvailability);
        Assert.Equal(SeatingExtractionStatus.GeometryUnavailable, result.ExtractionStatus);
        Assert.Empty(result.Geometry.SeatingSurfaces);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == "SEAT-010");
    }

    [Fact]
    public void AmbiguousSurfaces_AreBlocked()
    {
        var result = ComponentSeatingExtractor.Extract(SeatingFixtureCatalog.Ambiguous());

        Assert.Equal(SeatingStatus.Blocked, result.SeatingStatus);
        Assert.Equal(SeatingExtractionStatus.Blocked, result.ExtractionStatus);
        Assert.Empty(result.Geometry.SeatingSurfaces);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == "SEAT-002");
    }

    [Fact]
    public void NonPlanarFace_IsBlocked()
    {
        var result = ComponentSeatingExtractor.Extract(SeatingFixtureCatalog.NonPlanar());

        Assert.Equal(SeatingStatus.Blocked, result.SeatingStatus);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == "SEAT-015");
    }

    [Fact]
    public void UnexplainedGap_IsNotValidated()
    {
        var result = ComponentSeatingExtractor.Extract(SeatingFixtureCatalog.UnexplainedGap());

        Assert.Equal(SeatingStatus.Unknown, result.SeatingStatus);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == "SEAT-009");
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == "SEAT-012");
        Assert.NotEqual(SeatingStatus.ConfirmedPhysicalGap, result.SeatingStatus);
    }

    [Fact]
    public void MissingGapProvenance_IsNotValidated()
    {
        var result = ComponentSeatingExtractor.Extract(SeatingFixtureCatalog.MissingProvenance());

        Assert.Equal(SeatingStatus.Unknown, result.SeatingStatus);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == "SEAT-008");
        Assert.NotEqual(SeatingStatus.ConfirmedPhysicalGap, result.SeatingStatus);
    }

    [Fact]
    public void MissingAssetHash_IsBlocked()
    {
        var result = ComponentSeatingExtractor.Extract(SeatingFixtureCatalog.BadAsset());

        Assert.Equal(SeatingStatus.Blocked, result.SeatingStatus);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == "SEAT-007");
    }

    [Fact]
    public void MismatchedAssetBinding_IsBlocked()
    {
        var result = ComponentSeatingExtractor.Extract(SeatingFixtureCatalog.MismatchedAssetBinding());

        Assert.Equal(SeatingStatus.Blocked, result.SeatingStatus);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == "SEAT-007");
    }

    [Fact]
    public void NonRigidTransform_IsBlocked()
    {
        var result = ComponentSeatingExtractor.Extract(SeatingFixtureCatalog.NonRigidTransform());

        Assert.Equal(SeatingStatus.Blocked, result.SeatingStatus);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == "SEAT-004");
    }

    [Fact]
    public void InvalidBoardSurface_IsBlocked()
    {
        var result = ComponentSeatingExtractor.Extract(SeatingFixtureCatalog.WithInvalidBoard());

        Assert.Equal(SeatingStatus.Blocked, result.SeatingStatus);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == "SEAT-003");
    }

    [Fact]
    public void UnknownUnits_AreBlocked()
    {
        var result = ComponentSeatingExtractor.Extract(SeatingFixtureCatalog.WithUnknownUnits());

        Assert.Equal(SeatingStatus.Blocked, result.SeatingStatus);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == "SEAT-006");
    }

    [Fact]
    public void UnknownCoordinateSystem_IsBlocked()
    {
        var result = ComponentSeatingExtractor.Extract(SeatingFixtureCatalog.WithUnknownCoordinateSystem());

        Assert.Equal(SeatingStatus.Blocked, result.SeatingStatus);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == "SEAT-005");
    }

    [Fact]
    public void SideProjectionMismatch_IsBlocked()
    {
        var result = ComponentSeatingExtractor.Extract(SeatingFixtureCatalog.ProjectionMismatch());

        Assert.Equal(SeatingStatus.Blocked, result.SeatingStatus);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == "SEAT-014");
    }

    [Fact]
    public void MultiBodyAgreement_ProducesMultipleSurfaces()
    {
        var result = ComponentSeatingExtractor.Extract(SeatingFixtureCatalog.MultiBodyAgreeing());

        Assert.Equal(SeatingStatus.ValidatedWithMultipleSeatingSurfaces, result.SeatingStatus);
        Assert.Equal(2, result.Geometry.Bodies.Count);
        Assert.Equal(2, result.Geometry.SeatingSurfaces.Count);
        Assert.Equal(2, result.Geometry.SeatingSurfaces.Select(item => item.BodyOrdinal).Distinct().Count());
    }

    [Fact]
    public void MultiBodyDisagreement_IsBlocked()
    {
        var result = ComponentSeatingExtractor.Extract(SeatingFixtureCatalog.MultiBodyDisagreeing());

        Assert.Equal(SeatingStatus.Blocked, result.SeatingStatus);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == "SEAT-013");
    }

    [Fact]
    public void MultiModelSamePlane_KeepsBothAssets()
    {
        var result = ComponentSeatingExtractor.Extract(SeatingFixtureCatalog.MultiModelSamePlane());

        Assert.Equal(SeatingStatus.ValidatedWithMultipleSeatingSurfaces, result.SeatingStatus);
        Assert.Null(result.AssetSha256);
        Assert.Equal(
            2,
            result.Geometry.SeatingSurfaces
                .Select(item => item.ModelAssetSha256)
                .Distinct(StringComparer.Ordinal)
                .Count());
    }

    [Fact]
    public void SurfaceIdentity_IsStableAndNotBodyOrdinal()
    {
        var first = ComponentSeatingExtractor.Extract(SeatingFixtureCatalog.P1());
        var second = ComponentSeatingExtractor.Extract(SeatingFixtureCatalog.WithBodyOrdinal(42));

        var firstIds = first.Geometry.SeatingSurfaces.Select(item => item.SurfaceId).ToArray();
        var secondIds = second.Geometry.SeatingSurfaces.Select(item => item.SurfaceId).ToArray();

        Assert.Equal(firstIds, secondIds);
        Assert.All(firstIds, id => Assert.NotEqual("0", id));
        Assert.All(firstIds, id => Assert.Equal(16, id.Length));
        Assert.Equal(firstIds.Length, firstIds.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void RepeatedExtraction_IsDeterministic()
    {
        var first = ComponentSeatingExtractor.Extract(SeatingFixtureCatalog.P1());
        var second = ComponentSeatingExtractor.Extract(SeatingFixtureCatalog.P1());

        Assert.Equal(first.SeatingStatus, second.SeatingStatus);
        Assert.Equal(first.GeometryAvailability, second.GeometryAvailability);
        Assert.Equal(first.ExtractionStatus, second.ExtractionStatus);
        Assert.Equal(first.Geometry.GapMm, second.Geometry.GapMm);
        Assert.Equal(
            first.Geometry.SeatingSurfaces.Select(item => item.SurfaceId),
            second.Geometry.SeatingSurfaces.Select(item => item.SurfaceId));
        Assert.Equal(
            first.Geometry.SeatingSurfaces.Select(item => item.PlanePointBoardMm),
            second.Geometry.SeatingSurfaces.Select(item => item.PlanePointBoardMm));
        Assert.Equal(JsonSerializer.Serialize(first), JsonSerializer.Serialize(second));
    }

    [Fact]
    public void LocalFrameAndSurfaceCoordinates_ArePreservedExactly()
    {
        var request = SeatingFixtureCatalog.P1();
        var result = ComponentSeatingExtractor.Extract(request);

        Assert.Equal(request.Bodies[0].PlacedModelTransform, result.Geometry.Bodies[0].PlacedModelTransform);
        Assert.Equal(request.Bodies[0].BodyOrdinal, result.Geometry.Bodies[0].BodyOrdinal);
        Assert.All(
            request.Bodies[0].Faces,
            face => Assert.Contains(
                result.Geometry.SeatingSurfaces,
                surface => surface.PlanePointLocalMm.Equals(face.PlanePointLocalMm)));
    }

    private static SeatingExtractionRequest Resolve(string designator) => designator switch
    {
        "P1" => SeatingFixtureCatalog.P1(),
        "P2" => SeatingFixtureCatalog.P2(),
        "P3" => SeatingFixtureCatalog.P3(),
        "P4" => SeatingFixtureCatalog.P4(),
        "P5" => SeatingFixtureCatalog.P5(),
        "T1" => SeatingFixtureCatalog.T1(),
        "J1" => SeatingFixtureCatalog.J1(),
        "J2" => SeatingFixtureCatalog.J2(),
        "L1" => SeatingFixtureCatalog.L1(),
        "U1" => SeatingFixtureCatalog.U1(),
        "U4" => SeatingFixtureCatalog.U4(),
        "U6" => SeatingFixtureCatalog.U6(),
        "U10" => SeatingFixtureCatalog.U10(),
        "UA1" => SeatingFixtureCatalog.UA1(),
        "UA2" => SeatingFixtureCatalog.UA2(),
        "L2" => SeatingFixtureCatalog.L2(),
        "T2" => SeatingFixtureCatalog.T2(),
        "U9" => SeatingFixtureCatalog.U9(),
        "C1" => SeatingFixtureCatalog.C1(),
        "C10" => SeatingFixtureCatalog.C10(),
        "U3" => SeatingFixtureCatalog.U3(),
        _ => throw new ArgumentOutOfRangeException(nameof(designator), designator, "Unknown fixture."),
    };
}
