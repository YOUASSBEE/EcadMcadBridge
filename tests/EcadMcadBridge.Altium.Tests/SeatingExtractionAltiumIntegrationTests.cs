using EcadMcadBridge.Altium.Adapter;
using EcadMcadBridge.Core.Diagnostics;
using EcadMcadBridge.Core.Model;
using EcadMcadBridge.Core.Placement;
using PCB;
using Xunit;

namespace EcadMcadBridge.Altium.Tests;

/// <summary>
/// Verifies that the Altium metadata mapping feeds the Core seating extractor with the same units,
/// side and model-state values the extractor contract expects.
/// </summary>
public sealed class SeatingExtractionAltiumIntegrationTests
{
    private const string Revision =
        "pcb:0b3d67b6144aa7d766c850daa797287319ca17aab8345be4557bd0d8807d167f";

    private const string AssetL1 =
        "2ce131c7b659a4733004933e49c2b2494e2657c2a1c637c3f7e44bd8db685167";

    [Fact]
    public void AltiumMetadataFeedsTheSeatingContractWithIuToMmState()
    {
        var dzIu = AltiumUnits.MmToIu(0.2126996);
        var standoffIu = AltiumUnits.MmToIu(0.0127);

        var state = AltiumModelMetadataMapper.MapState(0, 0, 0, dzIu);
        var standoff = AltiumModelMetadataMapper.MapLength(standoffIu);
        var projection = AltiumModelMetadataMapper.MapBodyProjection(TBoardSide.eBoardSide_Top);
        var rotation = AltiumModelMetadataMapper.MapRotation(270);

        Assert.Equal(0.2126996, state.DzMm!.Value, 9);
        Assert.Equal(0.0127, standoff.Mm!.Value, 9);
        Assert.Equal(ComponentBodyProjection.Top, projection);
        Assert.Equal(-90, rotation);

        var transform = Matrix4x4D.Multiply(
            Matrix4x4D.CreateTranslation(
                0,
                0,
                0.80700118 + standoff.Mm.Value + state.DzMm.Value),
            Matrix4x4D.CreateRotationZ(rotation!.Value));

        var body = new SeatingBodyInput(
            0,
            AssetL1,
            ComponentModelRepresentation.Generic,
            ComponentModelSourceOrigin.Embedded,
            projection,
            standoff.Mm,
            null,
            -0.2,
            null,
            transform,
            [new SeatingFaceInput(0, new Vector3Mm(0, 0, -0.2), new Vector3Mm(0, 0, -1), 1)],
            ModelDzMm: state.DzMm);

        var request = new SeatingExtractionRequest
        {
            PcbRevision = Revision,
            ComponentId = "altium:component:BCEEDHTH",
            Designator = "L1",
            Footprint = "SMD_L13.5-W12.6-H6.2",
            Side = ComponentSide.Top,
            ComponentPositionBoardMm = new Vector2Mm(0, 0),
            ComponentRotationDeg = rotation.Value,
            BoardSurface = new SeatingBoardSurface(0.80700118, -0.80700118, 1.61400236),
            Bodies = [body],
        };

        var result = ComponentSeatingExtractor.Extract(request);

        Assert.Equal(SeatingStatus.ConfirmedPhysicalGap, result.SeatingStatus);
        Assert.Equal(SeatingExtractionStatus.Extracted, result.ExtractionStatus);
        Assert.Equal(0.0253996, result.Geometry.GapMm!.Value, 9);
        Assert.Equal(SeatingGapKind.StandoffPlusDzPlusLocalMin, result.Geometry.GapProvenance.Kind);
        Assert.Equal(0.0253996, result.Geometry.GapProvenance.SumMm!.Value, 9);
        Assert.Equal(0.2126996, result.Geometry.GapProvenance.DzMm!.Value, 9);
        Assert.Equal(0.0127, result.Geometry.GapProvenance.StandoffHeightMm!.Value, 9);

        var solution = UniversalSeatingPlacementTransformBuilder.Build(new UniversalPlacementRequest
        {
            Extraction = result,
            PcbRevision = request.PcbRevision,
            ComponentId = request.ComponentId,
            Designator = request.Designator,
            Side = request.Side,
            BoardSurface = request.BoardSurface,
            PlacedModelTransform = transform,
            AssetSha256 = AssetL1,
            ReferenceTransform = transform,
        });

        Assert.Equal(UniversalPlacementStatus.Validated, solution.Status);
        Assert.NotNull(solution.Transform);
        Assert.Equal(transform[2, 3], solution.Transform!.Value[2, 3], 9);
        Assert.True(solution.GapPreserved);
        Assert.Equal(0, solution.GapResidualMm!.Value, 9);
    }

    [Fact]
    public void BottomProjectionIsMappedButRemainsOutsideTheSupportedContract()
    {
        var projection = AltiumModelMetadataMapper.MapBodyProjection(TBoardSide.eBoardSide_Bottom);

        Assert.Equal(ComponentBodyProjection.Bottom, projection);

        var request = new SeatingExtractionRequest
        {
            PcbRevision = Revision,
            ComponentId = "altium:component:BOTTOM",
            Designator = "BOTTOM",
            Footprint = "SYNTH",
            Side = ComponentSide.Top,
            ComponentPositionBoardMm = new Vector2Mm(0, 0),
            ComponentRotationDeg = 0,
            BoardSurface = new SeatingBoardSurface(0.80700118, -0.80700118, 1.61400236),
            Bodies =
            [
                new SeatingBodyInput(
                    0,
                    AssetL1,
                    ComponentModelRepresentation.Generic,
                    ComponentModelSourceOrigin.Embedded,
                    projection,
                    0,
                    null,
                    0,
                    null,
                    Matrix4x4D.CreateTranslation(0, 0, 0.80700118),
                    [new SeatingFaceInput(0, Vector3Mm.Zero, new Vector3Mm(0, 0, -1), 1)]),
            ],
        };

        var result = ComponentSeatingExtractor.Extract(request);

        Assert.Equal(SeatingStatus.Blocked, result.SeatingStatus);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == "SEAT-014");
    }
}
