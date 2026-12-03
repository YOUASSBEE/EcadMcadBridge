namespace EcadMcadBridge.Core.Placement;

/// <summary>One independently expected landmark and its measured position after placement.</summary>
public sealed record CalibrationLandmark(string Name, Vector3Mm Expected, Vector3Mm Actual);

/// <summary>Landmark validation outcome; any issue fails the calibration evidence.</summary>
public sealed record CalibrationLandmarkValidationResult(
    bool IsValid,
    double MaxResidualMm,
    IReadOnlyList<string> Issues)
{
    public static CalibrationLandmarkValidationResult Invalid(double maxResidualMm, params string[] issues) =>
        new(false, maxResidualMm, issues);
}

/// <summary>
/// Independent-landmark gate for D-024 evidence. It requires at least three non-collinear
/// landmarks, a maximum residual at or below 0.001 mm (the D-024 landmark tolerance),
/// and a verified save/reopen cycle.
/// It is deliberately independent of the offsets that produced the placement transform.
/// </summary>
public static class CalibrationLandmarkValidator
{
    public const double MaximumResidualMm = 0.001;
    public const double CollinearityToleranceMm = 1e-9;

    public static CalibrationLandmarkValidationResult Validate(
        IReadOnlyList<CalibrationLandmark> landmarks,
        bool saved,
        bool reopened)
    {
        ArgumentNullException.ThrowIfNull(landmarks);
        var issues = new List<string>();
        if (landmarks.Count < 3)
            issues.Add("At least three non-collinear landmarks are required.");
        if (!saved)
            issues.Add("The fixture assembly was not saved.");
        if (!reopened)
            issues.Add("The fixture assembly was not reopened.");

        var maximum = 0.0;
        foreach (var landmark in landmarks)
        {
            if (!IsFinite(landmark.Expected) || !IsFinite(landmark.Actual))
            {
                issues.Add("Landmark '" + landmark.Name + "' contains a non-finite coordinate.");
                continue;
            }

            maximum = Math.Max(maximum, Distance(landmark.Expected, landmark.Actual));
        }

        if (landmarks.Count >= 3 && !IsNonCollinear(landmarks))
            issues.Add("The first three landmarks are collinear; they cannot prove orientation.");

        if (maximum > MaximumResidualMm)
            issues.Add(
                "Maximum landmark residual " + maximum.ToString("R", System.Globalization.CultureInfo.InvariantCulture) +
                " mm exceeds " + MaximumResidualMm.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + " mm.");

        return issues.Count == 0
            ? new CalibrationLandmarkValidationResult(true, maximum, Array.Empty<string>())
            : CalibrationLandmarkValidationResult.Invalid(maximum, issues.ToArray());
    }

    private static bool IsNonCollinear(IReadOnlyList<CalibrationLandmark> landmarks)
    {
        var a = landmarks[0].Expected;
        var b = landmarks[1].Expected;
        var c = landmarks[2].Expected;
        var ab = new Vector3Mm(b.X - a.X, b.Y - a.Y, b.Z - a.Z);
        var ac = new Vector3Mm(c.X - a.X, c.Y - a.Y, c.Z - a.Z);
        var cross = new Vector3Mm(
            ab.Y * ac.Z - ab.Z * ac.Y,
            ab.Z * ac.X - ab.X * ac.Z,
            ab.X * ac.Y - ab.Y * ac.X);
        return Math.Sqrt(cross.X * cross.X + cross.Y * cross.Y + cross.Z * cross.Z) > CollinearityToleranceMm;
    }

    private static double Distance(Vector3Mm a, Vector3Mm b)
    {
        var dx = a.X - b.X;
        var dy = a.Y - b.Y;
        var dz = a.Z - b.Z;
        return Math.Sqrt(dx * dx + dy * dy + dz * dz);
    }

    private static bool IsFinite(Vector3Mm value) =>
        double.IsFinite(value.X) && double.IsFinite(value.Y) && double.IsFinite(value.Z);
}
