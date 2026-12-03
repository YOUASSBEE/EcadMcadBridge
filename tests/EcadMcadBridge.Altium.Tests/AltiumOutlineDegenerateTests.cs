using EcadMcadBridge.Altium.Adapter;
using EcadMcadBridge.Core.Model;
using Xunit;

namespace EcadMcadBridge.Altium.Tests;

public sealed class AltiumOutlineDegenerateTests
{
    [Fact]
    public void ToCoreSegments_DropsZeroLengthLineButKeepsTheClosedLoop()
    {
        var a = Point2D.FromIu(0, 0);
        var b = Point2D.FromIu(10_000, 0);
        var c = Point2D.FromIu(10_000, 10_000);
        var loop = new List<OutlineSegment>
        {
            new(a, a, Point2D.Origin, 0, null),
            new(a, b, Point2D.Origin, 0, null),
            new(b, c, Point2D.Origin, 0, null),
            new(c, a, Point2D.Origin, 0, null),
        };

        var segments = AltiumOutlineReader.ToCoreSegments(loop);

        Assert.Equal(3, segments.Length);
        Assert.DoesNotContain(segments, segment => segment.Start.Equals(segment.End));
        Assert.Equal(segments[^1].End, segments[0].Start);
    }

    [Fact]
    public void ToCoreSegments_DoesNotDropAZeroLengthArc()
    {
        var a = Point2D.FromIu(0, 0);
        var arc = new OutlineSegment(a, a, Point2D.Origin, 100, ArcSweepDirection.CounterClockwise);

        var segments = AltiumOutlineReader.ToCoreSegments(new[] { arc });

        Assert.Single(segments);
        Assert.IsType<ArcSegment>(segments[0]);
    }
}
