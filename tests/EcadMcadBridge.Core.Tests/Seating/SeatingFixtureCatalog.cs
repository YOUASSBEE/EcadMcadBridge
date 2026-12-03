using EcadMcadBridge.Core.Model;
using EcadMcadBridge.Core.Placement;

namespace EcadMcadBridge.Core.Tests.Seating;

/// <summary>
/// Deterministic seating fixtures built from BRIDGE-000147/000148 evidence. Board-local frames are
/// explicit; no fixture uses the bounding-box minimum as a seating surface.
/// </summary>
internal static class SeatingFixtureCatalog
{
    public const string Revision =
        "pcb:0b3d67b6144aa7d766c850daa797287319ca17aab8345be4557bd0d8807d167f";

    public const double BoardTop = 0.80700118;
    public const double BoardBottom = -0.80700118;
    public const double Thickness = 1.61400236;

    public const string AssetP1 = "ec63f3057a3ebbdea208431681a37912d7524996e1456444c32fccbf1185560e";
    public const string AssetT1 = "fc7665a8b08671ff9f177523a3806d10da56aef08d75cf6e85d22d7d16d069f7";
    public const string AssetJ1 = "bb4e2d7ddb7ec419815a5e027d87231b623d2b2d7c73741db1f0337f6ddb772b";
    public const string AssetJ2 = "cde4338bc76d7df387e7ca9000460016699d73c0ac543ce7c6d78b0c696d8c9b";
    public const string AssetL1 = "2ce131c7b659a4733004933e49c2b2494e2657c2a1c637c3f7e44bd8db685167";
    public const string AssetU1 = "7fa8eac5fee287a5f40c1053984a54ef81b94ca115c899861d59f828d5d6ef0b";
    public const string AssetUA1 = "cf9556076e5c1c2fd86e2a35261fadd31c3bde608cd8f4a2989096ffc08b2853";
    public const string AssetL2 = "42e0aaa90e19b02e4a085661af9d5a79fd704ba98538d4f58d3a26f80115de9d";
    public const string AssetT2 = "ec1ca084cb255e0583ff4a29aed69f106899d5cd6dc681575f98c2d0a36aca1b";
    public const string AssetC1 = "d43642a764af51dd6d8daa36853645b831a1cabf8a534bb7066b2e4a905f9592";
    public const string AssetC10 = "9dc9de6ac4e5ba07564196b2e0b4a234829837493540f747f46de6f601616d8a";
    public const string AssetU3 = "f268b1e82b8745131ba38ce292eb1a0a2030e7a878ac3f0129347012e2f22854";
    public const string AssetU9 = "d2a89df82ee5f0f56ef23ee59c8161b8d4e92af2b21959d72778316dde3f9f22";
    public const string AssetC34 = "199291787bc3b21a3a9e34b0806302ed25d38b6e980f0c3c822e74d0986a8fb6";
    public const string AssetC3 = "bc3de14d8a3d9b1400238e288c5dbbeee7040d29d589c142a5fc745650581d1e";
    public const string AssetExtra = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    public static readonly SeatingBoardSurface Board = new(BoardTop, BoardBottom, Thickness);

    public static SeatingExtractionRequest P1() => Contact(
        "P1", "altium:component:ONSBUKYD", "CONN-TH_2P-P3.81", AssetP1,
        standoff: -3.9499997199999997, rotation: 270,
        points: [new(3.700007, 29.84987, BoardTop), new(3.700007, 33.65987, BoardTop)]);

    public static SeatingExtractionRequest P2() => Contact(
        "P2", "altium:component:AWBUJNMD", "CONN-TH_2P-P3.81", AssetP1,
        standoff: -3.9499997199999997, rotation: 90,
        points: [new(66.300007, 33.460131, BoardTop), new(66.300007, 29.650131, BoardTop)]);

    public static SeatingExtractionRequest P3() => Contact(
        "P3", "altium:component:POUJSYOF", "CONN-TH_2P-P3.81", AssetP1,
        standoff: -3.9499997199999997, rotation: 270,
        points: [new(3.700007, 22.23987, BoardTop), new(3.700007, 26.04987, BoardTop)]);

    public static SeatingExtractionRequest P4() => Contact(
        "P4", "altium:component:CUMNEHBW", "CONN-TH_2P-P3.81", AssetP1,
        standoff: -3.9499997199999997, rotation: 90,
        points: [new(66.300007, 25.850131, BoardTop), new(66.300007, 22.040131, BoardTop)]);

    public static SeatingExtractionRequest P5() => Contact(
        "P5", "altium:component:IHSIWDUT", "CONN-TH_2P-P3.81", AssetP1,
        standoff: -3.9499997199999997, rotation: 270,
        points: [new(3.700007, 14.63987, BoardTop), new(3.700007, 18.44987, BoardTop)]);

    public static SeatingExtractionRequest T1() => Contact(
        "T1", "altium:component:SEHXEQAG", "MDM15-1V05M", AssetT1,
        standoff: -1.38729974, rotation: 0,
        points: [new(31.14348, 42.544263, BoardTop)]);

    public static SeatingExtractionRequest J1() => Contact(
        "J1", "altium:component:DSEOESKO", "U.FL-R-SMT-1", AssetJ1,
        standoff: -0.0010007599999999998, rotation: 180,
        points:
        [
            new(64.784948, 38.502328, BoardTop),
            new(67.384948, 38.502328, BoardTop),
            new(66.084948, 37.927328, BoardTop),
            new(66.084948, 38.502328, BoardTop + 0.001),
        ]);

    public static SeatingExtractionRequest J2() => Contact(
        "J2", "altium:component:IFWRXQHR", "U.FL-R-SMT-1", AssetJ2,
        standoff: -0.0010007599999999998, rotation: 270,
        points:
        [
            new(12.300008, 31.100001, BoardTop),
            new(12.300008, 33.700001, BoardTop),
            new(12.875008, 32.400001, BoardTop),
            new(12.300008, 32.400001, BoardTop + 0.001),
        ]);

    public static SeatingExtractionRequest L1() => Gap(
        "L1", "altium:component:BCEEDHTH", "SMD_L13.5-W12.6-H6.2", AssetL1,
        standoff: 0.0127, dz: 0.2126996, localMin: -0.2, rotation: 270);

    public static SeatingExtractionRequest U1() => Gap(
        "U1", "altium:component:KYMDOEEH", "SOT-23-5", AssetU1,
        standoff: 0.0127, dz: 0.5626989, localMin: -0.55, rotation: 90);

    public static SeatingExtractionRequest U4() => Gap(
        "U4", "altium:component:U4", "SOT-23-5", AssetU1,
        standoff: 0.0127, dz: 0.5626989, localMin: -0.55, rotation: 90);

    public static SeatingExtractionRequest U6() => Gap(
        "U6", "altium:component:U6", "SOT-23-5", AssetU1,
        standoff: 0.0127, dz: 0.5626989, localMin: -0.55, rotation: 90);

    public static SeatingExtractionRequest U10() => Gap(
        "U10", "altium:component:U10", "SOT-23-5", AssetU1,
        standoff: 0.0127, dz: 0.5626989, localMin: -0.55, rotation: 90);

    public static SeatingExtractionRequest UA1() => Gap(
        "UA1", "altium:component:NGWHJOUV", "SOP-4_4.4x2.6mm_P1.27mm", AssetUA1,
        standoff: 0.0127, dz: 1.10769908, localMin: -1.095, rotation: 90);

    public static SeatingExtractionRequest UA2() => Gap(
        "UA2", "altium:component:UA2", "SOP-4_4.4x2.6mm_P1.27mm", AssetUA1,
        standoff: 0.0127, dz: 1.10769908, localMin: -1.095, rotation: 90);

    public static SeatingExtractionRequest L2() => Contact(
        "L2", "altium:component:ETAQXOJF", "SMD3x3(1212)", AssetL2,
        standoff: 0, rotation: 0,
        points: [new(14.775021, 2.324732, BoardTop)]);

    public static SeatingExtractionRequest T2() => Contact(
        "T2", "altium:component:AJUTETLU", "PA0173NL", AssetT2,
        standoff: 0, rotation: 90,
        points: [new(34.850004, 18.599998, BoardTop)]);

    public static SeatingExtractionRequest C1() => Contact(
        "C1", "altium:component:UOOQEMYR", "CAP 1210_3225 - 2.5MM", AssetC1,
        standoff: 0, rotation: 90,
        points: [new(19.574937, 44.920915, BoardTop), new(19.574937, 47.570915, BoardTop)]);

    public static SeatingExtractionRequest C10() => Contact(
        "C10", "altium:component:FCRKMJUU", "CAP 0603_1608", AssetC10,
        standoff: 0, rotation: 180,
        points:
        [
            new(21.02493, 10.399654, BoardTop),
            new(19.72493, 10.399654, BoardTop),
            new(20.37493, 10.399654, BoardTop + 0.012),
        ]);

    public static SeatingExtractionRequest U3() => Contact(
        "U3", "altium:component:GYPNLMRO", "QFN-20-1EP", AssetU3,
        standoff: -0.0050012599999999996, rotation: 270,
        points:
        [
            new(19.000011, 25.750006, BoardTop),
            new(19.000011, 26.250006, BoardTop),
            new(17.250011, 26.250006, BoardTop + 0.005),
        ]);

    public static SeatingExtractionRequest U9() => Contact(
        "U9", "altium:component:UHDSVXSB", "SMD_4P-L3.2-W2.5", AssetU9,
        standoff: 0, rotation: 0,
        points: [new(25.250921, 30.749086, BoardTop)]);

    public static SeatingExtractionRequest C34Bottom() => BottomContact(
        "C34", "altium:component:IEHSNVJO", "CAP 0402_1005", AssetC34,
        rotation: 180,
        points:
        [
            new(56.949928, 40.975072, BoardBottom),
            new(56.149928, 40.975072, BoardBottom),
            new(56.549928, 40.975072, BoardBottom - 0.012),
        ]);

    public static SeatingExtractionRequest Geometryless(string designator, string componentId) =>
        new()
        {
            PcbRevision = Revision,
            ComponentId = componentId,
            Designator = designator,
            Footprint = "CASE-A-7343-19",
            Side = ComponentSide.Top,
            ComponentPositionBoardMm = new Vector2Mm(0, 0),
            ComponentRotationDeg = 270,
            BoardSurface = Board,
            DeclaredGeometryAvailability = SeatingGeometryAvailability.Geometryless,
        };

    public static SeatingExtractionRequest UnavailableWithOperatorPlane()
    {
        var transform = Matrix4x4D.CreateTranslation(0, 0, BoardTop);
        var body = new SeatingBodyInput(
            0, AssetC3, ComponentModelRepresentation.Generic, ComponentModelSourceOrigin.Embedded,
            ComponentBodyProjection.Top, 0.0127, null, 0, null, transform,
            Array.Empty<SeatingFaceInput>(), GeometryAvailable: false, ModelDzMm: 0);
        return new SeatingExtractionRequest
        {
            PcbRevision = Revision,
            ComponentId = "altium:component:UNAVAILABLE",
            Designator = "UNAVAILABLE",
            Footprint = "SYNTH",
            Side = ComponentSide.Top,
            ComponentPositionBoardMm = new Vector2Mm(0, 0),
            ComponentRotationDeg = 0,
            BoardSurface = Board,
            DeclaredGeometryAvailability = SeatingGeometryAvailability.Unavailable,
            Bodies = [body],
            OperatorConfirmation = new OperatorSeatingConfirmation(
                "altium:component:UNAVAILABLE",
                Revision,
                AssetC3,
                "operator-surface-1",
                "operator",
                "Confirmed from a trusted engineering source.",
                new Vector3Mm(0, 0, 0),
                new Vector3Mm(0, 0, -1)),
        };
    }

    public static SeatingExtractionRequest UnavailableWithoutConfirmation()
    {
        var transform = Matrix4x4D.CreateTranslation(0, 0, BoardTop);
        var body = new SeatingBodyInput(
            0, AssetC3, ComponentModelRepresentation.Generic, ComponentModelSourceOrigin.Embedded,
            ComponentBodyProjection.Top, 0, null, null, null, transform,
            Array.Empty<SeatingFaceInput>(), GeometryAvailable: false);
        return new SeatingExtractionRequest
        {
            PcbRevision = Revision,
            ComponentId = "altium:component:NOGEOM",
            Designator = "NOGEOM",
            Footprint = "SYNTH",
            Side = ComponentSide.Top,
            ComponentPositionBoardMm = new Vector2Mm(0, 0),
            ComponentRotationDeg = 0,
            BoardSurface = Board,
            DeclaredGeometryAvailability = SeatingGeometryAvailability.Unavailable,
            Bodies = [body],
        };
    }

    public static SeatingExtractionRequest Ambiguous()
    {
        var transform = Matrix4x4D.CreateTranslation(0, 0, BoardTop);
        var faces = new[]
        {
            new SeatingFaceInput(0, new Vector3Mm(0, 0, 0.01), new Vector3Mm(0, 0, -1), 1),
            new SeatingFaceInput(1, new Vector3Mm(5, 0, 0.02), new Vector3Mm(0, 0, -1), 1),
        };
        return Synthetic("AMBIGUOUS", AssetExtra, transform, faces, localMin: 0);
    }

    public static SeatingExtractionRequest NonPlanar()
    {
        var transform = Matrix4x4D.CreateTranslation(0, 0, BoardTop);
        var faces = new[]
        {
            new SeatingFaceInput(
                0, new Vector3Mm(0, 0, 0), new Vector3Mm(0, 0, -1), 1,
                PlanarityResidualMm: 0.01),
        };
        return Synthetic("NONPLANAR", AssetExtra, transform, faces, localMin: 0);
    }

    public static SeatingExtractionRequest UnexplainedGap()
    {
        var transform = Matrix4x4D.CreateTranslation(0, 0, BoardTop);
        var body = new SeatingBodyInput(
            0, AssetExtra, ComponentModelRepresentation.Generic, ComponentModelSourceOrigin.Embedded,
            ComponentBodyProjection.Top, 0.02, null, 0, null, transform,
            [new SeatingFaceInput(0, new Vector3Mm(0, 0, 0.01), new Vector3Mm(0, 0, -1), 1)],
            ModelDzMm: 0);
        return Build("UNEXPLAINED", body);
    }

    public static SeatingExtractionRequest MissingProvenance()
    {
        var transform = Matrix4x4D.CreateTranslation(0, 0, BoardTop);
        var body = new SeatingBodyInput(
            0, AssetExtra, ComponentModelRepresentation.Generic, ComponentModelSourceOrigin.Embedded,
            ComponentBodyProjection.Top, null, null, 0, null, transform,
            [new SeatingFaceInput(0, new Vector3Mm(0, 0, 0.01), new Vector3Mm(0, 0, -1), 1)]);
        return Build("MISSINGPROV", body);
    }

    public static SeatingExtractionRequest BadAsset() =>
        Synthetic("BADASSET", "not-a-sha", Matrix4x4D.CreateTranslation(0, 0, BoardTop),
            [new SeatingFaceInput(0, Vector3Mm.Zero, new Vector3Mm(0, 0, -1), 1)], localMin: 0);

    public static SeatingExtractionRequest MismatchedAssetBinding()
    {
        var transform = Matrix4x4D.CreateTranslation(0, 0, BoardTop);
        var body = new SeatingBodyInput(
            0, AssetExtra, ComponentModelRepresentation.Generic, ComponentModelSourceOrigin.Embedded,
            ComponentBodyProjection.Top, 0, null, 0, null, transform,
            [new SeatingFaceInput(0, Vector3Mm.Zero, new Vector3Mm(0, 0, -1), 1)],
            ModelDzMm: 0,
            ExpectedAssetSha256: AssetC1);
        return Build("MISMATCH", body);
    }

    public static SeatingExtractionRequest NonRigidTransform()
    {
        var scaled = new Matrix4x4D(
            2, 0, 0, 0,
            0, 2, 0, 0,
            0, 0, 2, 0,
            0, 0, 0, 1);
        return Synthetic("NONRIGID", AssetExtra, scaled,
            [new SeatingFaceInput(0, Vector3Mm.Zero, new Vector3Mm(0, 0, -1), 1)], localMin: 0);
    }

    public static SeatingExtractionRequest ProjectionMismatch()
    {
        var transform = Matrix4x4D.CreateTranslation(0, 0, BoardTop);
        var body = new SeatingBodyInput(
            0, AssetExtra, ComponentModelRepresentation.Generic, ComponentModelSourceOrigin.Embedded,
            ComponentBodyProjection.Bottom, 0, null, 0, null, transform,
            [new SeatingFaceInput(0, Vector3Mm.Zero, new Vector3Mm(0, 0, -1), 1)]);
        return Build("PROJMISMATCH", body);
    }

    public static SeatingExtractionRequest MultiBodyAgreeing()
    {
        var transform = Matrix4x4D.CreateTranslation(0, 0, BoardTop);
        var body0 = new SeatingBodyInput(
            0, AssetExtra, ComponentModelRepresentation.Generic, ComponentModelSourceOrigin.Embedded,
            ComponentBodyProjection.Top, 0, null, 0, null, transform,
            [new SeatingFaceInput(0, new Vector3Mm(1, 0, 0), new Vector3Mm(0, 0, -1), 1)]);
        var body1 = new SeatingBodyInput(
            1, AssetC1, ComponentModelRepresentation.Generic, ComponentModelSourceOrigin.Embedded,
            ComponentBodyProjection.Top, 0, null, 0, null, transform,
            [new SeatingFaceInput(0, new Vector3Mm(3, 0, 0), new Vector3Mm(0, 0, -1), 1)]);
        return Build("MULTIBODY", body0, body1);
    }

    public static SeatingExtractionRequest MultiBodyDisagreeing()
    {
        var transform = Matrix4x4D.CreateTranslation(0, 0, BoardTop);
        var body0 = new SeatingBodyInput(
            0, AssetExtra, ComponentModelRepresentation.Generic, ComponentModelSourceOrigin.Embedded,
            ComponentBodyProjection.Top, 0, null, 0, null, transform,
            [new SeatingFaceInput(0, new Vector3Mm(1, 0, 0), new Vector3Mm(0, 0, -1), 1)]);
        var body1 = new SeatingBodyInput(
            1, AssetC1, ComponentModelRepresentation.Generic, ComponentModelSourceOrigin.Embedded,
            ComponentBodyProjection.Top, 0, null, 0.01, null, transform,
            [new SeatingFaceInput(0, new Vector3Mm(3, 0, 0.01), new Vector3Mm(0, 0, -1), 1)]);
        return Build("MULTIBODY-DISAGREE", body0, body1);
    }

    public static SeatingExtractionRequest MultiModelSamePlane()
    {
        var transform = Matrix4x4D.CreateTranslation(0, 0, BoardTop);
        var body0 = new SeatingBodyInput(
            0, AssetExtra, ComponentModelRepresentation.Generic, ComponentModelSourceOrigin.Embedded,
            ComponentBodyProjection.Top, 0, null, 0, null, transform,
            [new SeatingFaceInput(0, new Vector3Mm(1, 0, 0), new Vector3Mm(0, 0, -1), 1)]);
        var body1 = new SeatingBodyInput(
            1, AssetC1, ComponentModelRepresentation.Generic, ComponentModelSourceOrigin.Embedded,
            ComponentBodyProjection.Top, 0, null, 0, null, transform,
            [new SeatingFaceInput(0, new Vector3Mm(3, 0, 0), new Vector3Mm(0, 0, -1), 1)]);
        return Build("MULTIMODEL", body0, body1);
    }

    public static SeatingExtractionRequest WithUnknownUnits()
    {
        var request = P1();
        return request with { Units = "inch" };
    }

    public static SeatingExtractionRequest WithUnknownCoordinateSystem()
    {
        var request = P1();
        return request with { CoordinateSystem = "pcb-frame" };
    }

    public static SeatingExtractionRequest WithInvalidBoard()
    {
        var request = P1();
        return request with { BoardSurface = new SeatingBoardSurface(BoardTop, BoardTop + 1, Thickness) };
    }

    public static SeatingExtractionRequest WithBodyOrdinal(int ordinal)
    {
        var request = P1();
        var body = request.Bodies[0] with { BodyOrdinal = ordinal };
        return request with { Bodies = [body] };
    }

    private static SeatingExtractionRequest Contact(
        string designator,
        string componentId,
        string footprint,
        string asset,
        double standoff,
        double rotation,
        IReadOnlyList<Vector3Mm> points)
    {
        var tz = BoardTop + Math.Abs(standoff);
        var transform = Matrix4x4D.Multiply(
            Matrix4x4D.CreateTranslation(0, 0, tz),
            Matrix4x4D.CreateRotationZ(rotation));
        var faces = points
            .Select((point, index) => FaceFromBoard(transform, point, new Vector3Mm(0, 0, -1), index))
            .ToArray();
        var body = new SeatingBodyInput(
            0, asset, ComponentModelRepresentation.Generic, ComponentModelSourceOrigin.Embedded,
            ComponentBodyProjection.Top, standoff, null, null, null, transform, faces, ModelDzMm: 0);
        return Build(designator, body, componentId, footprint, ComponentSide.Top, rotation);
    }

    private static SeatingExtractionRequest BottomContact(
        string designator,
        string componentId,
        string footprint,
        string asset,
        double rotation,
        IReadOnlyList<Vector3Mm> points)
    {
        var transform = Matrix4x4D.Multiply(
            Matrix4x4D.CreateTranslation(0, 0, BoardBottom),
            Matrix4x4D.CreateRotationX(180));
        var faces = points
            .Select((point, index) => FaceFromBoard(transform, point, new Vector3Mm(0, 0, 1), index))
            .ToArray();
        var body = new SeatingBodyInput(
            0, asset, ComponentModelRepresentation.Generic, ComponentModelSourceOrigin.Embedded,
            ComponentBodyProjection.Bottom, 0, null, null, null, transform, faces, ModelDzMm: 0);
        return Build(designator, body, componentId, footprint, ComponentSide.Bottom, rotation);
    }

    private static SeatingExtractionRequest Gap(
        string designator,
        string componentId,
        string footprint,
        string asset,
        double standoff,
        double dz,
        double localMin,
        double rotation)
    {
        var tz = BoardTop + standoff + dz;
        var transform = Matrix4x4D.Multiply(
            Matrix4x4D.CreateTranslation(0, 0, tz),
            Matrix4x4D.CreateRotationZ(rotation));
        var face = new SeatingFaceInput(
            0,
            new Vector3Mm(0, 0, localMin),
            new Vector3Mm(0, 0, -1),
            1,
            SeatingContactClass.Contact);
        var body = new SeatingBodyInput(
            0, asset, ComponentModelRepresentation.Generic, ComponentModelSourceOrigin.Embedded,
            ComponentBodyProjection.Top, standoff, null, localMin, null, transform,
            [face], ModelDzMm: dz);
        return Build(designator, body, componentId, footprint, ComponentSide.Top, rotation);
    }

    private static SeatingExtractionRequest Synthetic(
        string designator,
        string asset,
        Matrix4x4D transform,
        IReadOnlyList<SeatingFaceInput> faces,
        double? localMin)
    {
        var body = new SeatingBodyInput(
            0, asset, ComponentModelRepresentation.Generic, ComponentModelSourceOrigin.Embedded,
            ComponentBodyProjection.Top, 0, null, localMin, null, transform, faces, ModelDzMm: 0);
        return Build(designator, body);
    }

    private static SeatingExtractionRequest Build(
        string designator,
        SeatingBodyInput body,
        string? componentId = null,
        string footprint = "SYNTH",
        ComponentSide side = ComponentSide.Top,
        double rotation = 0) =>
        new()
        {
            PcbRevision = Revision,
            ComponentId = componentId ?? "altium:component:" + designator,
            Designator = designator,
            Footprint = footprint,
            Side = side,
            ComponentPositionBoardMm = new Vector2Mm(0, 0),
            ComponentRotationDeg = rotation,
            BoardSurface = Board,
            Bodies = [body],
        };

    private static SeatingExtractionRequest Build(
        string designator,
        params SeatingBodyInput[] bodies) =>
        new()
        {
            PcbRevision = Revision,
            ComponentId = "altium:component:" + designator,
            Designator = designator,
            Footprint = "SYNTH",
            Side = ComponentSide.Top,
            ComponentPositionBoardMm = new Vector2Mm(0, 0),
            ComponentRotationDeg = 0,
            BoardSurface = Board,
            Bodies = bodies,
        };

    private static SeatingFaceInput FaceFromBoard(
        Matrix4x4D localToBoard,
        Vector3Mm boardPoint,
        Vector3Mm boardNormal,
        int index,
        double area = 1)
    {
        if (!localToBoard.TryInvertRigid(out var inverse))
            throw new InvalidOperationException("Fixture transforms must be rigid.");

        return new SeatingFaceInput(
            index,
            inverse.TransformPoint(boardPoint),
            inverse.TransformDirection(boardNormal),
            area,
            SeatingContactClass.Contact);
    }
}
