using EcadMcadBridge.Core.Diagnostics;
using EcadMcadBridge.Core.Model;
using EcadMcadBridge.Core.Placement;
using Xunit;

namespace EcadMcadBridge.Core.Tests;

public sealed class FootprintCalibrationTests
{
    private const string AssetSha = "199291787bc3b21a3a9e34b0806302ed25d38b6e980f0c3c822e74d0986a8fb6";
    private const string LibrarySha = "76832a0cf3744b02f1b33948f5200bf0101bed361c8145caa2ce4bb4cff45f82";

    [Fact]
    public void ValidRecord_IsAccepted()
    {
        var record = Record();

        var result = FootprintCalibrationValidator.Validate(record);

        Assert.True(result.IsValid, Describe(result));
    }

    [Fact]
    public void CanonicalJson_RoundTripsAndKeepsCalibrationId()
    {
        var record = Record();
        var json = FootprintCalibrationJson.Serialize(record);
        var parsed = FootprintCalibrationJson.Deserialize(json);

        Assert.Equal(record.CalibrationId, parsed.CalibrationId);
        Assert.True(FootprintCalibrationValidator.Validate(parsed).IsValid);
    }

    [Fact]
    public void TamperedCalibrationId_IsRejected()
    {
        var record = Record() with { CalibrationId = new string('a', 64) };

        var result = FootprintCalibrationValidator.Validate(record);

        Assert.Contains(result.Issues, issue => issue.Code == "CAL-021");
    }

    [Fact]
    public void UnknownSchema_IsRejected()
    {
        var record = Record() with { SchemaVersion = "9.9.9" };

        var result = FootprintCalibrationValidator.Validate(record);

        Assert.Contains(result.Issues, issue => issue.Code == "CAL-001");
    }

    [Fact]
    public void StaleStepAsset_IsRejectedAgainstExpectation()
    {
        var record = Record();
        var expectation = new FootprintCalibrationExpectation(
            record.FootprintSourceUniqueId,
            record.BodyUniqueId,
            record.BodyOrdinal,
            new string('b', 64),
            record.LibraryDocumentSha256);

        var result = FootprintCalibrationValidator.Validate(record, expectation);

        Assert.Contains(result.Issues, issue => issue.Code == "CAL-022");
    }

    [Fact]
    public void StaleLibraryDocument_IsRejectedAgainstExpectation()
    {
        var record = Record();
        var expectation = new FootprintCalibrationExpectation(
            record.FootprintSourceUniqueId,
            record.BodyUniqueId,
            record.BodyOrdinal,
            record.StepAssetSha256,
            new string('c', 64));

        var result = FootprintCalibrationValidator.Validate(record, expectation);

        Assert.Contains(result.Issues, issue => issue.Code == "CAL-023");
    }

    [Fact]
    public void InconsistentBottomBoardOffset_IsRejected()
    {
        var record = Record() with { BottomModelOriginOffsetBoardMmY = 0.5 };

        var result = FootprintCalibrationValidator.Validate(record);

        Assert.Contains(result.Issues, issue => issue.Code == "CAL-010");
    }

    [Fact]
    public void MissingProvenance_IsRejected()
    {
        var record = Record() with { FixtureId = string.Empty, AdVersion = string.Empty };

        var result = FootprintCalibrationValidator.Validate(record);

        Assert.Contains(result.Issues, issue => issue.Code == "CAL-025" && issue.Field == nameof(record.FixtureId));
        Assert.Contains(result.Issues, issue => issue.Code == "CAL-025" && issue.Field == nameof(record.AdVersion));
    }

    [Fact]
    public void ExcessiveResidual_IsRejected()
    {
        var record = Record() with { ResidualMm = 0.01 };

        var result = FootprintCalibrationValidator.Validate(record);

        Assert.Contains(result.Issues, issue => issue.Code == "CAL-019");
    }

    [Fact]
    public void DuplicateKey_IsRejected()
    {
        var first = Record();
        var second = Record() with { CalibrationId = string.Empty, FixtureId = "fixture-2" };
        second = second.WithComputedId();

        var result = FootprintCalibrationValidator.ValidateSet(new[] { first, second });

        Assert.Contains(result.Issues, issue => issue.Code == "CAL-024");
    }

    [Fact]
    public void ProposedRecords_AreValidAndUnique()
    {
        var repository = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var directory = Path.Combine(repository, ".agent", "calibrations", "BRIDGE-000112");
        var files = new[]
        {
            "CAP-0402_1005.json",
            "RES-0402_1005.json",
            "SOD323.json",
        };
        var records = files
            .Select(file => FootprintCalibrationJson.Deserialize(
                File.ReadAllText(Path.Combine(directory, file))))
            .ToArray();

        var result = FootprintCalibrationValidator.ValidateSet(records);

        Assert.True(result.IsValid, Describe(result));
        Assert.Equal(3, records.Select(record => record.Key).Distinct().Count());
    }

    [Fact]
    public void NonZeroNormalizedRz_IsRejected()
    {
        var record = Record() with { NormalizedModelStateRzDeg = 90 };

        var result = FootprintCalibrationValidator.Validate(record);

        Assert.Contains(result.Issues, issue => issue.Code == "CAL-017");
    }

    private static FootprintCalibrationRecord Record()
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

    private static string Describe(FootprintCalibrationValidationResult result) =>
        string.Join("; ", result.Issues.Select(issue => issue.Code + " " + issue.Field + ": " + issue.Message));
}
