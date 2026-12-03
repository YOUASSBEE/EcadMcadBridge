using EcadMcadBridge.Core.Placement;
using Xunit;

namespace EcadMcadBridge.Core.Tests.Seating;

public sealed class UniversalSeatingPlacementTransformBuilderTests
{
    [Theory]
    [InlineData("P1")]
    [InlineData("P2")]
    [InlineData("P3")]
    [InlineData("P4")]
    [InlineData("P5")]
    [InlineData("T1")]
    [InlineData("J1")]
    [InlineData("J2")]
    [InlineData("L2")]
    [InlineData("T2")]
    [InlineData("U9")]
    [InlineData("C1")]
    [InlineData("C10")]
    [InlineData("U3")]
    public void BuilderReproducesConfirmedTopPlacement(string designator)
    {
        var request = Resolve(designator);
        var extraction = ComponentSeatingExtractor.Extract(request);
        var actual = request.Bodies[0].PlacedModelTransform;

        var solution = Build(request, extraction, actual);

        Assert.Equal(UniversalPlacementStatus.Validated, solution.Status);
        Assert.NotNull(solution.Transform);
        Assert.Equal(actual[0, 3], solution.Transform!.Value[0, 3], 9);
        Assert.Equal(actual[1, 3], solution.Transform!.Value[1, 3], 9);
        Assert.Equal(actual[2, 3], solution.Transform!.Value[2, 3], 9);
        Assert.Equal(0, solution.SeatingResidualMm!.Value, 6);
        Assert.Equal(0, solution.XResidualMm!.Value, 12);
        Assert.Equal(0, solution.YResidualMm!.Value, 12);
        Assert.Equal(0, solution.ZResidualMm!.Value, 9);
        Assert.Equal(0, solution.OrientationResidual!.Value, 12);
        Assert.True(solution.GapPreserved);
        Assert.Equal(0, solution.GapResidualMm!.Value, 9);
    }

    [Theory]
    [InlineData("L1", 0.0253996)]
    [InlineData("U1", 0.0253989)]
    [InlineData("U4", 0.0253989)]
    [InlineData("U6", 0.0253989)]
    [InlineData("U10", 0.0253989)]
    [InlineData("UA1", 0.02539908)]
    [InlineData("UA2", 0.02539908)]
    public void BuilderPreservesPhysicalGap(string designator, double expectedGap)
    {
        var request = Resolve(designator);
        var extraction = ComponentSeatingExtractor.Extract(request);
        var actual = request.Bodies[0].PlacedModelTransform;

        var solution = Build(request, extraction, actual);

        Assert.Equal(UniversalPlacementStatus.Validated, solution.Status);
        Assert.Equal(expectedGap, solution.GapMm!.Value, 9);
        Assert.True(solution.GapPreserved);
        Assert.Equal(0, solution.GapResidualMm!.Value, 9);
        Assert.Equal(0, solution.SeatingResidualMm!.Value, 9);
        Assert.Equal(actual[2, 3], solution.Transform!.Value[2, 3], 9);
        Assert.Equal(
            SeatingFixtureCatalog.BoardTop + expectedGap,
            solution.Transform!.Value[2, 3] + request.Bodies[0].LocalMinZMm!.Value,
            9);
    }

    [Fact]
    public void BuilderMarksBottomAsOperatorConfirmationRequiredByDefault()
    {
        var request = SeatingFixtureCatalog.C34Bottom();
        var extraction = ComponentSeatingExtractor.Extract(request);
        var actual = request.Bodies[0].PlacedModelTransform;

        var shadow = Build(request, extraction, actual);
        Assert.Equal(UniversalPlacementStatus.OperatorConfirmationRequired, shadow.Status);
        Assert.NotNull(shadow.Transform);
        Assert.Contains(shadow.Diagnostics, diagnostic => diagnostic.Code == "UNI-001");
        Assert.Equal(actual[2, 3], shadow.Transform!.Value[2, 3], 6);
        Assert.True(shadow.GapPreserved);

        var confirmed = Build(request, extraction, actual, bottomConfirmed: true);
        Assert.Equal(UniversalPlacementStatus.Validated, confirmed.Status);
    }

    [Fact]
    public void GeometrylessComponentHasNoTransform()
    {
        var request = SeatingFixtureCatalog.Geometryless("C3", "altium:component:CKQBALJU");
        var extraction = ComponentSeatingExtractor.Extract(request);

        var solution = Build(request, extraction, null);

        Assert.Equal(UniversalPlacementStatus.Geometryless, solution.Status);
        Assert.Null(solution.Transform);
        Assert.Null(solution.SeatingResidualMm);
    }

    [Fact]
    public void BlockedExtractionBlocksTheBuilder()
    {
        var request = SeatingFixtureCatalog.Ambiguous();
        var extraction = ComponentSeatingExtractor.Extract(request);

        var solution = Build(request, extraction, request.Bodies[0].PlacedModelTransform);

        Assert.Equal(UniversalPlacementStatus.Blocked, solution.Status);
        Assert.Null(solution.Transform);
        Assert.Contains(solution.Diagnostics, diagnostic => diagnostic.Code == "UNI-003");
    }

    [Fact]
    public void UnknownExtractionReturnsUnknown()
    {
        var request = SeatingFixtureCatalog.UnavailableWithoutConfirmation();
        var extraction = ComponentSeatingExtractor.Extract(request);

        var solution = Build(request, extraction, request.Bodies[0].PlacedModelTransform);

        Assert.Equal(UniversalPlacementStatus.Unknown, solution.Status);
        Assert.Null(solution.Transform);
        Assert.Contains(solution.Diagnostics, diagnostic => diagnostic.Code == "UNI-003");
    }

    [Fact]
    public void OperatorConfirmedExtractionProducesAValidatedTransform()
    {
        var request = SeatingFixtureCatalog.UnavailableWithOperatorPlane();
        var extraction = ComponentSeatingExtractor.Extract(request);

        var solution = Build(request, extraction, request.Bodies[0].PlacedModelTransform);

        Assert.Equal(UniversalPlacementStatus.Validated, solution.Status);
        Assert.NotNull(solution.Transform);
        Assert.Equal(SeatingFixtureCatalog.BoardTop, solution.Transform!.Value[2, 3], 9);
    }

    [Fact]
    public void ReferenceResidualAboveToleranceBlocksTheBuilder()
    {
        var request = SeatingFixtureCatalog.P1();
        var extraction = ComponentSeatingExtractor.Extract(request);
        var actual = request.Bodies[0].PlacedModelTransform;
        var shifted = Matrix4x4D.Multiply(
            Matrix4x4D.CreateTranslation(0, 0, 0.01),
            actual);

        var solution = Build(request, extraction, shifted);

        Assert.Equal(UniversalPlacementStatus.Blocked, solution.Status);
        Assert.Contains(solution.Diagnostics, diagnostic => diagnostic.Code == "UNI-005");
        Assert.Equal(0.01, Math.Abs(solution.ZResidualMm!.Value), 9);
    }

    [Fact]
    public void RevisionMismatchBlocksTheBuilder()
    {
        var request = SeatingFixtureCatalog.P1();
        var extraction = ComponentSeatingExtractor.Extract(request);

        var solution = UniversalSeatingPlacementTransformBuilder.Build(new UniversalPlacementRequest
        {
            Extraction = extraction,
            PcbRevision = "different-revision",
            ComponentId = request.ComponentId,
            Designator = request.Designator,
            Side = request.Side,
            BoardSurface = request.BoardSurface,
            PlacedModelTransform = request.Bodies[0].PlacedModelTransform,
        });

        Assert.Equal(UniversalPlacementStatus.Blocked, solution.Status);
        Assert.Contains(solution.Diagnostics, diagnostic => diagnostic.Code == "SEAT-008");
    }

    [Fact]
    public void AssetMismatchBlocksTheBuilder()
    {
        var request = SeatingFixtureCatalog.P1();
        var extraction = ComponentSeatingExtractor.Extract(request);

        var solution = UniversalSeatingPlacementTransformBuilder.Build(new UniversalPlacementRequest
        {
            Extraction = extraction,
            PcbRevision = request.PcbRevision,
            ComponentId = request.ComponentId,
            Designator = request.Designator,
            Side = request.Side,
            BoardSurface = request.BoardSurface,
            PlacedModelTransform = request.Bodies[0].PlacedModelTransform,
            AssetSha256 = SeatingFixtureCatalog.AssetC1,
        });

        Assert.Equal(UniversalPlacementStatus.Blocked, solution.Status);
        Assert.Contains(solution.Diagnostics, diagnostic => diagnostic.Code == "SEAT-007");
    }

    [Fact]
    public void SideMismatchBlocksTheBuilder()
    {
        var request = SeatingFixtureCatalog.P1();
        var extraction = ComponentSeatingExtractor.Extract(request);

        var solution = UniversalSeatingPlacementTransformBuilder.Build(new UniversalPlacementRequest
        {
            Extraction = extraction,
            PcbRevision = request.PcbRevision,
            ComponentId = request.ComponentId,
            Designator = request.Designator,
            Side = ComponentSide.Bottom,
            BoardSurface = request.BoardSurface,
            PlacedModelTransform = request.Bodies[0].PlacedModelTransform,
        });

        Assert.Equal(UniversalPlacementStatus.Blocked, solution.Status);
        Assert.Contains(solution.Diagnostics, diagnostic => diagnostic.Code == "SEAT-014");
    }

    [Fact]
    public void MissingSeatingSurfaceReturnsUnknown()
    {
        var request = SeatingFixtureCatalog.P1();
        var extraction = ComponentSeatingExtractor.Extract(request);
        var withoutSurfaces = extraction with
        {
            Geometry = extraction.Geometry with
            {
                SeatingSurfaces = Array.Empty<SeatingSurface>(),
            },
        };

        var solution = Build(request, withoutSurfaces, request.Bodies[0].PlacedModelTransform);

        Assert.Equal(UniversalPlacementStatus.Unknown, solution.Status);
        Assert.Contains(solution.Diagnostics, diagnostic => diagnostic.Code == "UNI-002");
    }

    [Fact]
    public void InvalidBoardBlocksTheBuilder()
    {
        var request = SeatingFixtureCatalog.P1();
        var extraction = ComponentSeatingExtractor.Extract(request);

        var solution = UniversalSeatingPlacementTransformBuilder.Build(new UniversalPlacementRequest
        {
            Extraction = extraction,
            PcbRevision = request.PcbRevision,
            ComponentId = request.ComponentId,
            Designator = request.Designator,
            Side = request.Side,
            BoardSurface = new SeatingBoardSurface(0.807, 1.807, 1.614),
            PlacedModelTransform = request.Bodies[0].PlacedModelTransform,
        });

        Assert.Equal(UniversalPlacementStatus.Blocked, solution.Status);
        Assert.Contains(solution.Diagnostics, diagnostic => diagnostic.Code == "SEAT-003");
    }

    [Fact]
    public void NonRigidPlacedTransformBlocksTheBuilder()
    {
        var request = SeatingFixtureCatalog.P1();
        var extraction = ComponentSeatingExtractor.Extract(request);

        var solution = UniversalSeatingPlacementTransformBuilder.Build(new UniversalPlacementRequest
        {
            Extraction = extraction,
            PcbRevision = request.PcbRevision,
            ComponentId = request.ComponentId,
            Designator = request.Designator,
            Side = request.Side,
            BoardSurface = request.BoardSurface,
            PlacedModelTransform = new Matrix4x4D(
                2, 0, 0, 0,
                0, 2, 0, 0,
                0, 0, 2, 0,
                0, 0, 0, 1),
        });

        Assert.Equal(UniversalPlacementStatus.Blocked, solution.Status);
        Assert.Contains(solution.Diagnostics, diagnostic => diagnostic.Code == "SEAT-004");
    }

    [Fact]
    public void RepeatedBuildIsDeterministic()
    {
        var request = SeatingFixtureCatalog.L1();
        var extraction = ComponentSeatingExtractor.Extract(request);
        var actual = request.Bodies[0].PlacedModelTransform;

        var first = Build(request, extraction, actual);
        var second = Build(request, extraction, actual);

        Assert.Equal(first.Status, second.Status);
        Assert.Equal(first.Transform, second.Transform);
        Assert.Equal(first.GapMm, second.GapMm);
        Assert.Equal(first.SeatingResidualMm, second.SeatingResidualMm);
        Assert.Equal(
            first.SurfaceResiduals.Select(item => item.SurfaceId),
            second.SurfaceResiduals.Select(item => item.SurfaceId));
    }

    private static UniversalPlacementSolution Build(
        SeatingExtractionRequest request,
        ComponentSeatingExtractionResult extraction,
        Matrix4x4D? reference,
        bool bottomConfirmed = false)
    {
        var body = request.Bodies.Count > 0 ? request.Bodies[0] : null;
        return UniversalSeatingPlacementTransformBuilder.Build(new UniversalPlacementRequest
        {
            Extraction = extraction,
            PcbRevision = request.PcbRevision,
            ComponentId = request.ComponentId,
            Designator = request.Designator,
            Side = request.Side,
            BoardSurface = request.BoardSurface,
            PlacedModelTransform = body?.PlacedModelTransform ?? Matrix4x4D.Identity,
            AssetSha256 = body?.ModelAssetSha256,
            ReferenceTransform = reference,
            BottomTransformConfirmed = bottomConfirmed,
        });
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
