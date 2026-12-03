using EcadMcadBridge.Core.Diagnostics;

namespace EcadMcadBridge.Core.Placement;

/// <summary>
/// Canonical model rotation. The matrix is right-handed, maps the STEP model frame to the
/// footprint-local frame, and is the only authoritative representation; Euler values are
/// provenance. Euler construction uses the explicit order Rz * Ry * Rx (column vectors).
/// </summary>
public sealed class ModelRotation : IEquatable<ModelRotation>
{
    public const double DefaultTolerance = 1e-9;

    private readonly double[] _m;

    private ModelRotation(double[] matrix)
    {
        _m = matrix;
    }

    /// <summary>Identity model rotation.</summary>
    public static ModelRotation Identity { get; } = FromMatrix(new double[]
    {
        1, 0, 0,
        0, 1, 0,
        0, 0, 1,
    });

    /// <summary>Creates a rotation from explicit Rz * Ry * Rx Euler angles in degrees.</summary>
    public static ModelRotation FromEulerDegrees(double rx, double ry, double rz)
    {
        var x = Matrix4x4D.CreateRotationX(AngleNormalizer.NormalizeDegrees(rx));
        var y = Matrix4x4D.CreateRotationY(AngleNormalizer.NormalizeDegrees(ry));
        var z = Matrix4x4D.CreateRotationZ(AngleNormalizer.NormalizeDegrees(rz));
        var matrix = Matrix4x4D.Multiply(Matrix4x4D.Multiply(z, y), x);
        return FromMatrix(new[]
        {
            matrix[0, 0], matrix[0, 1], matrix[0, 2],
            matrix[1, 0], matrix[1, 1], matrix[1, 2],
            matrix[2, 0], matrix[2, 1], matrix[2, 2],
        });
    }

    /// <summary>Creates a rotation from a row-major 3x3 matrix; requires determinant +1.</summary>
    public static ModelRotation FromMatrix(IReadOnlyList<double> matrix)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        if (matrix.Count != 9 || matrix.Any(value => !double.IsFinite(value)))
            throw new ArgumentException("A model rotation requires nine finite values.", nameof(matrix));

        var m = matrix.ToArray();
        var det =
            m[0] * (m[4] * m[8] - m[5] * m[7]) -
            m[1] * (m[3] * m[8] - m[5] * m[6]) +
            m[2] * (m[3] * m[7] - m[4] * m[6]);
        if (Math.Abs(det - 1.0) > 1e-7)
            throw new ArgumentException("The model rotation determinant must be +1.", nameof(matrix));

        var identity = new[]
        {
            1.0, 0, 0,
            0, 1.0, 0,
            0, 0, 1.0,
        };
        var product = Multiply(m, Transpose(m));
        for (var i = 0; i < 9; i++)
        {
            if (Math.Abs(product[i] - identity[i]) > 1e-7)
                throw new ArgumentException("The model rotation must be orthonormal.", nameof(matrix));
        }

        return new ModelRotation(m);
    }

    /// <summary>Row-major 3x3 values.</summary>
    public IReadOnlyList<double> Matrix => _m;

    /// <summary>Returns the equivalent 4x4 homogeneous rotation.</summary>
    public Matrix4x4D ToMatrix4x4() =>
        new(
            _m[0], _m[1], _m[2], 0,
            _m[3], _m[4], _m[5], 0,
            _m[6], _m[7], _m[8], 0,
            0, 0, 0, 1);

    /// <summary>Returns the inverse rotation.</summary>
    public ModelRotation Inverse() => FromMatrix(Transpose(_m));

    /// <summary>Compares two rotations by matrix values, not by Euler history.</summary>
    public bool NearlyEquals(ModelRotation other, double tolerance = DefaultTolerance)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (!double.IsFinite(tolerance) || tolerance < 0)
            throw new ArgumentOutOfRangeException(nameof(tolerance));
        for (var i = 0; i < 9; i++)
        {
            if (Math.Abs(_m[i] - other._m[i]) > tolerance)
                return false;
        }

        return true;
    }

    /// <inheritdoc />
    public bool Equals(ModelRotation? other) => other is not null && NearlyEquals(other, 0);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is ModelRotation other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var value in _m)
            hash.Add(Math.Round(value, 12));
        return hash.ToHashCode();
    }

    private static double[] Multiply(IReadOnlyList<double> a, IReadOnlyList<double> b)
    {
        var result = new double[9];
        for (var row = 0; row < 3; row++)
        {
            for (var column = 0; column < 3; column++)
            {
                result[row * 3 + column] =
                    a[row * 3] * b[column] +
                    a[row * 3 + 1] * b[3 + column] +
                    a[row * 3 + 2] * b[6 + column];
            }
        }

        return result;
    }

    private static double[] Transpose(IReadOnlyList<double> m) => new[]
    {
        m[0], m[3], m[6],
        m[1], m[4], m[7],
        m[2], m[5], m[8],
    };
}

/// <summary>
/// Explicit frame contract for a component body. Frames:
/// board-local B; footprint placement F (origin at component position); model M (STEP);
/// body-centre reference C; SOLIDWORKS assembly is B plus a fixed board placement.
/// </summary>
public sealed record BottomTransformRequest
{
    /// <summary>Footprint origin in the board-local XY frame, millimetres.</summary>
    public required Vector2Mm FootprintOriginBoardMm { get; init; }

    /// <summary>Footprint rotation about the board Z axis in degrees.</summary>
    public required double FootprintRotationDeg { get; init; }

    /// <summary>Component side.</summary>
    public required ComponentSide ComponentSide { get; init; }

    /// <summary>Rotation from the STEP model frame to the footprint-local frame.</summary>
    public required ModelRotation ModelRotation { get; init; }

    /// <summary>STEP body-centre reference in the model frame, millimetres.</summary>
    public required Vector3Mm BodyCenterModelMm { get; init; }

    /// <summary>
    /// Body-centre reference in the footprint-local frame, millimetres. Z is positive
    /// outward from the board on the component side, including standoff and half height.
    /// </summary>
    public required Vector3Mm BodyCenterLocalMm { get; init; }

    /// <summary>Explicit board surfaces in the board-local frame.</summary>
    public required BoardSurfaceFrame BoardSurfaceFrame { get; init; }
}

/// <summary>
/// Research-only body-centre transform contract. It is deliberately not wired into the
/// production placement builder; SW-PLC-006/007 remain the production gate.
/// </summary>
public static class BottomTransformContract
{
    /// <summary>
    /// Builds the model-to-board matrix. Order (right to left):
    /// T(-bodyCenterModel) → model rotation → body-centre local offset → side orientation
    /// → translate to footprint origin/surface → rotate about the footprint origin.
    /// </summary>
    public static Matrix4x4D Build(BottomTransformRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.ModelRotation);
        ArgumentNullException.ThrowIfNull(request.BoardSurfaceFrame);
        if (!double.IsFinite(request.FootprintRotationDeg))
            throw new ArgumentOutOfRangeException(nameof(request.FootprintRotationDeg));
        if (!Enum.IsDefined(request.ComponentSide))
            throw new ArgumentOutOfRangeException(nameof(request.ComponentSide));

        var surfaceZ = request.ComponentSide == ComponentSide.Top
            ? request.BoardSurfaceFrame.TopSurfaceZMm
            : request.BoardSurfaceFrame.BottomSurfaceZMm;
        var sideRotation = request.ComponentSide == ComponentSide.Top
            ? Matrix4x4D.Identity
            : Matrix4x4D.CreateRotationX(180);
        var p = request.FootprintOriginBoardMm;

        var placeBody = Matrix4x4D.Multiply(
            Matrix4x4D.Multiply(
                Matrix4x4D.Multiply(
                    Matrix4x4D.Multiply(
                        Matrix4x4D.CreateTranslation(p.X, p.Y, surfaceZ),
                        sideRotation),
                    Matrix4x4D.CreateTranslation(
                        request.BodyCenterLocalMm.X,
                        request.BodyCenterLocalMm.Y,
                        request.BodyCenterLocalMm.Z)),
                request.ModelRotation.ToMatrix4x4()),
            Matrix4x4D.CreateTranslation(
                -request.BodyCenterModelMm.X,
                -request.BodyCenterModelMm.Y,
                -request.BodyCenterModelMm.Z));

        var rotateAboutFootprint = Matrix4x4D.Multiply(
            Matrix4x4D.Multiply(
                Matrix4x4D.CreateTranslation(p.X, p.Y, 0),
                Matrix4x4D.CreateRotationZ(request.FootprintRotationDeg)),
            Matrix4x4D.CreateTranslation(-p.X, -p.Y, 0));

        var matrix = Matrix4x4D.Multiply(rotateAboutFootprint, placeBody);
        if (!matrix.TryInvertRigid(out _))
            throw new InvalidOperationException("The body-centre transform is not a finite rigid transform.");
        return matrix;
    }
}
