using EcadMcadBridge.Core.Diagnostics;
using EcadMcadBridge.Core.Model;
using EcadMcadBridge.Core.Placement;
using Xunit;

namespace EcadMcadBridge.Core.Tests;

public sealed class FootprintCalibrationV2Tests
{
    private const string AssetSha = "199291787bc3b21a3a9e34b0806302ed25d38b6e980f0c3c822e74d0986a8fb6";
    private const string LibrarySha = "76832a0cf3744b02f1b33948f5200bf0101bed361c8145caa2ce4bb4cff45f82";

    [Fact]
    public void ValidSchema2Record_IsAcceptedAndRoundTrips()
    {
        var record = Record();
        var json = FootprintCalibrationV2Json.Serialize(record);
        var parsed = FootprintCalibrationV2Json.Deserialize(json);

        Assert.True(FootprintCalibrationV2Json.Validate(record).IsValid);
        Assert.Equal(record.CalibrationId, parsed.CalibrationId);
        Assert.True(FootprintCalibrationV2Json.Validate(parsed).IsValid);
    }

    [Fact]
    public void TamperedId_IsRejected()
    {
        var record = Record();
        record.CalibrationId = new string('a', 64);

        var result = FootprintCalibrationV2Json.Validate(record);

        Assert.Contains(result.Issues, issue => issue.Contains("canonical", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void StaleAssetAndDuplicateRecord_AreRejected()
    {
        var first = Record();
        var second = Record();
        second.StepAssetSha256 = new string('b', 64);
        second.CalibrationId = second.WithComputedId().CalibrationId;

        var duplicate = FootprintCalibrationV2Json.ValidateSet(new[] { first, Record() });
        var catalog = FootprintCalibrationCatalog.FromRecords(new[] { first });

        Assert.Contains(duplicate.Issues, issue => issue.Contains("Duplicate", StringComparison.OrdinalIgnoreCase));
        Assert.True(catalog.TryMatch("CAP 0402_1005", AssetSha, 0, out _));
        Assert.False(catalog.TryMatch("CAP 0402_1005", second.StepAssetSha256, 0, out _));
    }

    [Fact]
    public void ResearchOnlyRecord_IsNotMatchableForProduction()
    {
        var research = Record();
        research.Status = FootprintCalibrationRecordV2.ResearchOnlyStatus;
        research.CalibrationId = research.WithComputedId().CalibrationId;
        var catalog = FootprintCalibrationCatalog.FromRecords(new[] { research });

        Assert.False(catalog.TryMatch("CAP 0402_1005", AssetSha, 0, out _));
    }

    [Fact]
    public void VersionReader_DispatchesV1AndRejectsUnknown()
    {
        var v1 = V1Record();
        var v2 = Record();

        var parsedV1 = FootprintCalibrationVersionReader.Read(FootprintCalibrationJson.Serialize(v1));
        var parsedV2 = FootprintCalibrationVersionReader.Read(FootprintCalibrationV2Json.Serialize(v2));

        Assert.Equal("1.1.0", parsedV1.SchemaVersion);
        Assert.NotNull(parsedV1.V1);
        Assert.Equal("2.0.0", parsedV2.SchemaVersion);
        Assert.NotNull(parsedV2.V2);
        Assert.Throws<InvalidOperationException>(() =>
            FootprintCalibrationVersionReader.Read("{\"schemaVersion\":\"9.9.9\"}"));
    }

    [Fact]
    public void CommittedSchema2Records_LoadAndMatchAllFourFootprints()
    {
        var repository = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var directory = Path.Combine(repository, ".agent", "calibrations", "BRIDGE-000115", "records");
        var files = new[]
        {
            "CAP-0402_1005.json",
            "RES-0402_1005.json",
            "SOD323.json",
            "WDFN-8_2x2_.json",
        };
        var catalog = FootprintCalibrationCatalog.Load(files.Select(file => Path.Combine(directory, file)));

        Assert.Equal(4, catalog.Records.Count);
        foreach (var record in catalog.Records)
        {
            Assert.True(catalog.TryMatch(
                record.Footprint,
                record.StepAssetSha256,
                record.BodyOrdinal,
                out var matched));
            Assert.Equal(record.CalibrationId, matched!.CalibrationId);
        }
    }

    [Fact]
    public void InvalidRotationAndTransform_AreRejected()
    {
        var rotation = Record();
        rotation.ModelRotation = new double[] { 1, 0, 0, 0, 1, 0, 9, 0, 1 };
        rotation.CalibrationId = rotation.WithComputedId().CalibrationId;

        var transform = Record();
        transform.BottomTransform = new double[16];
        transform.CalibrationId = transform.WithComputedId().CalibrationId;

        Assert.Contains(FootprintCalibrationV2Json.Validate(rotation).Issues,
            issue => issue.Contains("rotation", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(FootprintCalibrationV2Json.Validate(transform).Issues,
            issue => issue.Contains("bottomTransform", StringComparison.OrdinalIgnoreCase));
    }

    private static FootprintCalibrationRecordV2 Record()
    {
        var rotation = ModelRotation.FromEulerDegrees(90, 0, 0);
        var matrix = BottomTransformContract.Build(new BottomTransformRequest
        {
            FootprintOriginBoardMm = new Vector2Mm(56.55, 40.97499298),
            FootprintRotationDeg = -180,
            ComponentSide = ComponentSide.Bottom,
            ModelRotation = rotation,
            BodyCenterModelMm = new Vector3Mm(0, 0.262, 0),
            BodyCenterLocalMm = new Vector3Mm(0.000081, 0.000079, 0.2619995),
            BoardSurfaceFrame = new BoardSurfaceFrame(0.80700118, -0.80700118),
        });
        var record = new FootprintCalibrationRecordV2
        {
            Footprint = "CAP 0402_1005",
            FootprintSourceUniqueId = "64C491D3",
            FootprintIdentityKind = "pcblib-package-specific-hash",
            LibraryDocumentSha256 = LibrarySha,
            StepAssetSha256 = AssetSha,
            BodyIdentityKind = "step-asset-sha256",
            BodyOrdinal = 0,
            ModelRotation = rotation.Matrix.ToArray(),
            SourceEulerDeg = new[] { 90.0, 0, 0 },
            EulerOrder = "Rz*Ry*Rx",
            BodyCenterModelMm = new[] { 0.0, 0.262, 0 },
            BodyCenterLocalMm = new[] { 0.000081, 0.000079, 0.2619995 },
            FootprintOriginBoardMm = new[] { 56.55, 40.97499298 },
            ModelOriginBoardMm = new[] { 56.54991738, 40.97507172 },
            BottomTransform = ToArray(matrix),
            TopTransform = null,
            ThicknessMm = 1.61400236,
            TopSurfaceZMm = 0.80700118,
            BottomSurfaceZMm = -0.80700118,
            LandmarkCount = 8,
            MaxLandmarkResidualMm = 0.000004,
            ReopenMaxLandmarkResidualMm = 0.000004,
            SaveReopen = true,
            FixtureId = "test-cap",
            AdVersion = "26.12.2.9",
            MeasuredAtUtc = "2026-12-03T10:35:00Z",
            MethodVersion = "bridge-115/1.0.0",
            Preserves = "BRIDGE-000112/CAP-0402_1005.json",
            Status = FootprintCalibrationRecordV2.QualifiedStatus,
        };
        return record.WithComputedId();
    }

    private static FootprintCalibrationRecord V1Record()
    {
        var top = new Vector2Mm(0.00008382, 0.00007874);
        var bottomLocal = new Vector2Mm(0.00008382, -0.00007874);
        var bottomBoard = new Vector2Mm(0.00008382, 0.00007874);
        return new FootprintCalibrationRecord
        {
            FootprintSourceUniqueId = "64C491D3",
            FootprintIdentityKind = FootprintCalibrationIdentityKind.PcbLibPackageSpecificHash,
            LibraryDocumentSha256 = LibrarySha,
            BodyUniqueId = AssetSha,
            BodyIdentityKind = FootprintCalibrationBodyIdentityKind.StepAssetSha256,
            BodyOrdinal = 0,
            StepAssetSha256 = AssetSha,
            TopModelOriginOffsetIuX = AltiumUnits.MmToIu(top.X),
            TopModelOriginOffsetIuY = AltiumUnits.MmToIu(top.Y),
            TopModelOriginOffsetMmX = top.X,
            TopModelOriginOffsetMmY = top.Y,
            BottomModelOriginOffsetLocalIuX = AltiumUnits.MmToIu(bottomLocal.X),
            BottomModelOriginOffsetLocalIuY = AltiumUnits.MmToIu(bottomLocal.Y),
            BottomModelOriginOffsetLocalMmX = bottomLocal.X,
            BottomModelOriginOffsetLocalMmY = bottomLocal.Y,
            BottomModelOriginOffsetBoardIuX = AltiumUnits.MmToIu(bottomBoard.X),
            BottomModelOriginOffsetBoardIuY = AltiumUnits.MmToIu(bottomBoard.Y),
            BottomModelOriginOffsetBoardMmX = bottomBoard.X,
            BottomModelOriginOffsetBoardMmY = bottomBoard.Y,
            Representation = ComponentModelRepresentation.Generic,
            SourceOrigin = ComponentModelSourceOrigin.Embedded,
            AssetAcquisition = ComponentModelAssetAcquisition.SdkExport,
            AssetFormat = ComponentModelAssetFormat.StepAp214,
            ModelStateSource = ComponentModelStateSource.PlacedBodyEffective,
            ModelStateRxDeg = 90,
            ModelStateRyDeg = 0,
            ModelStateRzDeg = 180,
            ModelStateDzMm = 0,
            NormalizedModelStateRzDeg = 0,
            FixtureId = "bridge-112-cap-0402-c34",
            AdVersion = "26.12.2.9",
            MeasuredAtUtc = "2026-12-03T02:00:00Z",
            MethodVersion = "bridge-112/1.0.0",
            ResidualMm = 0,
        }.WithComputedId();
    }

    private static double[] ToArray(Matrix4x4D matrix) =>
        Enumerable.Range(0, 4)
            .SelectMany(row => Enumerable.Range(0, 4).Select(column => matrix[row, column]))
            .ToArray();
}
