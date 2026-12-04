using EcadMcadBridge.Core.Diagnostics;
using EcadMcadBridge.Core.Model;
using EcadMcadBridge.SolidWorks.Importing;
using SolidWorks.Interop.sldworks;
using Xunit;

namespace EcadMcadBridge.SolidWorks.Tests;

public sealed class NativePcbBuilderTests
{
    [Fact]
    public void MissingThickness_FailsBeforeCad()
    {
        var builder = new NativePcbBuilder(InteropFakes.Create<ISldWorks>());
        var result = builder.Build(Snapshot(thickness: null), TempPath("pcb.sldprt"), (0.1, 0.3, 0.1));

        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, item =>
            item.Severity == SolidWorksDiagnosticSeverity.Error
            && item.Message.Contains("thickness", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void MissingOutline_FailsBeforeCad()
    {
        var builder = new NativePcbBuilder(InteropFakes.Create<ISldWorks>());
        var result = builder.Build(Snapshot(thickness: 1.6, includeOutline: false), TempPath("pcb.sldprt"), (0.1, 0.3, 0.1));

        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, item =>
            item.Severity == SolidWorksDiagnosticSeverity.Error
            && item.Message.Contains("outline", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void MissingPadHoles_FailsBeforeCad()
    {
        var builder = new NativePcbBuilder(InteropFakes.Create<ISldWorks>());
        var result = builder.Build(Snapshot(thickness: 1.6, includeHoles: false), TempPath("pcb.sldprt"), (0.1, 0.3, 0.1));

        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, item =>
            item.Severity == SolidWorksDiagnosticSeverity.Error
            && item.Message.Contains("hole", StringComparison.OrdinalIgnoreCase));
    }

    private static string TempPath(string name) =>
        Path.Combine(Path.GetTempPath(), "EcadMcadBridge", "BRIDGE-000171-tests", name);

    private static BoardSnapshot Snapshot(
        double? thickness,
        bool includeOutline = true,
        bool includeHoles = true)
    {
        var outer = new Contour
        {
            Id = "outer",
            Role = ContourRole.Outer,
            Segments = new ContourSegment[]
            {
                Line(0, 0, 10, 0),
                Line(10, 0, 10, 5),
                Line(10, 5, 0, 5),
                Line(0, 5, 0, 0),
            },
        };
        var pads = includeHoles
            ? new[]
            {
                new Pad
                {
                    Id = "pad-1",
                    Position = Point2D.FromIu(
                        AltiumUnits.MmToIu(1.0),
                        AltiumUnits.MmToIu(1.0)),
                    Hole = new PadHole
                    {
                        Diameter = LengthValue.FromIu(500_000),
                    },
                },
            }
            : Array.Empty<Pad>();
        return new BoardSnapshot
        {
            Properties = new BoardProperties
            {
                Thickness = thickness is null
                    ? LengthValue.FromIu(null)
                    : LengthValue.FromIu(AltiumUnits.MmToIu(thickness.Value)),
            },
            Outline = new BoardOutline
            {
                Contours = includeOutline ? new[] { outer } : Array.Empty<Contour>(),
            },
            Pads = pads,
        };
    }

    private static LineSegment Line(double x1, double y1, double x2, double y2) =>
        new()
        {
            Start = Point(x1, y1),
            End = Point(x2, y2),
        };

    private static Point2D Point(double x, double y) =>
        Point2D.FromIu(AltiumUnits.MmToIu(x), AltiumUnits.MmToIu(y));
}
