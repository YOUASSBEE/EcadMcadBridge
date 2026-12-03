using EcadMcadBridge.Core.Placement;
using Xunit;

namespace EcadMcadBridge.Core.Tests;

public sealed class BottomTransformContractTests
{
    [Fact]
    public void TopBodyCentreLandsOnTopSurfacePlusHalfHeight()
    {
        var matrix = Build(
            ComponentSide.Top,
            bodyCenterLocal: new Vector3Mm(0, 0, 1),
            footprintRotationDeg: 0);

        var center = Transform(matrix, new Vector3Mm(0, 0, 0));

        Assert.Equal(10, center.X, precision: 9);
        Assert.Equal(20, center.Y, precision: 9);
        Assert.Equal(1.5, center.Z, precision: 9);
    }

    [Fact]
    public void BottomBodyCentreLandsOnBottomSurfaceMinusHalfHeight()
    {
        var matrix = Build(
            ComponentSide.Bottom,
            bodyCenterLocal: new Vector3Mm(0, 0, 1),
            footprintRotationDeg: 0);

        var center = Transform(matrix, new Vector3Mm(0, 0, 0));

        Assert.Equal(10, center.X, precision: 9);
        Assert.Equal(20, center.Y, precision: 9);
        Assert.Equal(-1.5, center.Z, precision: 9);
    }

    [Fact]
    public void FootprintRotationTurnsAroundTheFootprintOrigin()
    {
        var matrix = Build(
            ComponentSide.Top,
            bodyCenterLocal: new Vector3Mm(1, 0, 1),
            footprintRotationDeg: 90);

        var center = Transform(matrix, new Vector3Mm(0, 0, 0));

        Assert.Equal(10, center.X, precision: 9);
        Assert.Equal(21, center.Y, precision: 9);
        Assert.Equal(1.5, center.Z, precision: 9);
    }

    [Fact]
    public void ModelRotationMapsTheModelOriginAroundTheBodyCentre()
    {
        var matrix = Build(
            ComponentSide.Top,
            bodyCenterLocal: Vector3Mm.Zero,
            footprintRotationDeg: 0,
            bodyCenterModel: new Vector3Mm(0, 0, 1),
            modelRotation: ModelRotation.FromEulerDegrees(90, 0, 0));

        var modelOrigin = Transform(matrix, Vector3Mm.Zero);

        Assert.Equal(10, modelOrigin.X, precision: 9);
        Assert.Equal(21, modelOrigin.Y, precision: 9);
        Assert.Equal(0.5, modelOrigin.Z, precision: 9);
    }

    [Fact]
    public void TransformRoundTripsThroughItsInverse()
    {
        var matrix = Build(
            ComponentSide.Bottom,
            bodyCenterLocal: new Vector3Mm(0.25, -0.5, 0.7),
            footprintRotationDeg: -90,
            bodyCenterModel: new Vector3Mm(0.1, 0.2, 0.3),
            modelRotation: ModelRotation.FromEulerDegrees(90, 0, 0));

        Assert.True(matrix.TryInvertRigid(out var inverse));
        var point = new Vector3Mm(3.5, -1.25, 2.75);
        var roundTrip = Transform(inverse, Transform(matrix, point));

        Assert.Equal(point.X, roundTrip.X, precision: 9);
        Assert.Equal(point.Y, roundTrip.Y, precision: 9);
        Assert.Equal(point.Z, roundTrip.Z, precision: 9);
    }

    [Fact]
    public void EulerConstructionUsesExplicitRzRyRxOrder()
    {
        var euler = ModelRotation.FromEulerDegrees(90, 0, 90);
        var expected = ModelRotation.FromMatrix(new[]
        {
            0.0, 0, 1,
            1, 0, 0,
            0, 1, 0,
        });

        Assert.True(euler.NearlyEquals(expected, 1e-12));
    }

    [Fact]
    public void EquivalentRotationsAreCanonicalForIdentity()
    {
        var fullTurn = ModelRotation.FromEulerDegrees(0, 0, 360);
        var identity = ModelRotation.Identity;

        Assert.True(fullTurn.NearlyEquals(identity, 1e-12));
        Assert.Equal(identity.GetHashCode(), fullTurn.GetHashCode());
    }

    [Fact]
    public void InvalidModelRotationIsRejected()
    {
        Assert.Throws<ArgumentException>(() => ModelRotation.FromMatrix(new[]
        {
            1.0, 0, 0,
            0, 1, 0,
            0, 0, 2,
        }));
    }

    private static Matrix4x4D Build(
        ComponentSide side,
        Vector3Mm bodyCenterLocal,
        double footprintRotationDeg,
        Vector3Mm? bodyCenterModel = null,
        ModelRotation? modelRotation = null) =>
        BottomTransformContract.Build(new BottomTransformRequest
        {
            FootprintOriginBoardMm = new Vector2Mm(10, 20),
            FootprintRotationDeg = footprintRotationDeg,
            ComponentSide = side,
            ModelRotation = modelRotation ?? ModelRotation.Identity,
            BodyCenterModelMm = bodyCenterModel ?? Vector3Mm.Zero,
            BodyCenterLocalMm = bodyCenterLocal,
            BoardSurfaceFrame = new BoardSurfaceFrame(0.5, -0.5),
        });

    private static Vector3Mm Transform(Matrix4x4D matrix, Vector3Mm point) =>
        new(
            matrix[0, 0] * point.X + matrix[0, 1] * point.Y + matrix[0, 2] * point.Z + matrix[0, 3],
            matrix[1, 0] * point.X + matrix[1, 1] * point.Y + matrix[1, 2] * point.Z + matrix[1, 3],
            matrix[2, 0] * point.X + matrix[2, 1] * point.Y + matrix[2, 2] * point.Z + matrix[2, 3]);
}
