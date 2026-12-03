using EcadMcadBridge.Core.Placement;
using Xunit;

namespace EcadMcadBridge.Core.Tests;

public sealed class CalibrationLandmarkTests
{
    [Fact]
    public void ThreeNonCollinearLandmarksWithinTolerance_AreAccepted()
    {
        var landmarks = new[]
        {
            Landmark("min", 0, 0, 0, 0.001, 0, 0),
            Landmark("x", 1, 0, 0, 1.0005, 0, 0),
            Landmark("y", 0, 1, 0, 0, 1.001, 0),
        };

        var result = CalibrationLandmarkValidator.Validate(landmarks, saved: true, reopened: true);

        Assert.True(result.IsValid, string.Join("; ", result.Issues));
        Assert.Equal(0.001, result.MaxResidualMm, precision: 9);
    }

    [Fact]
    public void ResidualAboveTolerance_IsRejected()
    {
        var landmarks = new[]
        {
            Landmark("min", 0, 0, 0, 0.02, 0, 0),
            Landmark("x", 1, 0, 0, 1, 0, 0),
            Landmark("y", 0, 1, 0, 0, 1, 0),
        };

        var result = CalibrationLandmarkValidator.Validate(landmarks, saved: true, reopened: true);

        Assert.False(result.IsValid);
        Assert.Contains(result.Issues, issue => issue.Contains("exceeds", StringComparison.Ordinal));
    }

    [Fact]
    public void CollinearLandmarks_AreRejected()
    {
        var landmarks = new[]
        {
            Landmark("a", 0, 0, 0, 0, 0, 0),
            Landmark("b", 1, 0, 0, 1, 0, 0),
            Landmark("c", 2, 0, 0, 2, 0, 0),
        };

        var result = CalibrationLandmarkValidator.Validate(landmarks, saved: true, reopened: true);

        Assert.False(result.IsValid);
        Assert.Contains(result.Issues, issue => issue.Contains("collinear", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void FewerThanThreeLandmarks_AreRejected()
    {
        var landmarks = new[]
        {
            Landmark("a", 0, 0, 0, 0, 0, 0),
            Landmark("b", 1, 0, 0, 1, 0, 0),
        };

        var result = CalibrationLandmarkValidator.Validate(landmarks, saved: true, reopened: true);

        Assert.False(result.IsValid);
        Assert.Contains(result.Issues, issue => issue.Contains("three", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void SaveOrReopenFailure_IsRejected()
    {
        var landmarks = new[]
        {
            Landmark("a", 0, 0, 0, 0, 0, 0),
            Landmark("b", 1, 0, 0, 1, 0, 0),
            Landmark("c", 0, 1, 0, 0, 1, 0),
        };

        var result = CalibrationLandmarkValidator.Validate(landmarks, saved: false, reopened: false);

        Assert.False(result.IsValid);
        Assert.Contains(result.Issues, issue => issue.Contains("not saved", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Issues, issue => issue.Contains("not reopened", StringComparison.OrdinalIgnoreCase));
    }

    private static CalibrationLandmark Landmark(
        string name,
        double ex,
        double ey,
        double ez,
        double ax,
        double ay,
        double az) =>
        new(name, new Vector3Mm(ex, ey, ez), new Vector3Mm(ax, ay, az));
}
