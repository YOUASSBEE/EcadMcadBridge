using EcadMcadBridge.Core.Model;

namespace EcadMcadBridge.Core.Placement;

/// <summary>Seating classification of a component after extraction.</summary>
public enum SeatingStatus
{
    /// <summary>Exactly one seating surface at the contact plane.</summary>
    Validated,

    /// <summary>Two or more distinct seating/support surfaces at the contact plane.</summary>
    ValidatedWithMultipleSeatingSurfaces,

    /// <summary>A seating face confirmed above the surface by Altium-defined provenance.</summary>
    ConfirmedPhysicalGap,

    /// <summary>A seating plane confirmed by a scoped operator record.</summary>
    OperatorConfirmed,

    /// <summary>No usable or unambiguous seating plane. Automatic placement must stop.</summary>
    Unknown,

    /// <summary>A hard contract error. Automatic placement must stop.</summary>
    Blocked,

    /// <summary>Geometryless occurrence with no seating surface.</summary>
    NotApplicable,
}

/// <summary>Availability of transferable CAD geometry, independent of seating.</summary>
public enum SeatingGeometryAvailability
{
    /// <summary>An exact exported body is present and bound to the model by hash.</summary>
    Available,

    /// <summary>Seating may be known, but there is no transferable body.</summary>
    Unavailable,

    /// <summary>No 3D body by ECAD policy (D-043).</summary>
    Geometryless,
}

/// <summary>Outcome category of one extraction.</summary>
public enum SeatingExtractionStatus
{
    /// <summary>A seating geometry result was produced (may still be Unknown/Blocked).</summary>
    Extracted,

    /// <summary>The component is a Geometryless ECAD occurrence.</summary>
    Geometryless,

    /// <summary>The component has no transferable geometry.</summary>
    GeometryUnavailable,

    /// <summary>A hard contract error prevented a safe result.</summary>
    Blocked,
}

/// <summary>The geometric type of a seating surface.</summary>
public enum SeatingSurfaceKind
{
    /// <summary>A planar face.</summary>
    Planar,
}

/// <summary>Role of a seating surface within the selected set.</summary>
public enum SeatingContactClass
{
    /// <summary>A face on the primary contact plane.</summary>
    Contact,

    /// <summary>A support face near the contact plane (for example a second pad).</summary>
    Support,

    /// <summary>A pad-like contact face.</summary>
    Pad,
}

/// <summary>Provenance category of a physical gap.</summary>
public enum SeatingGapKind
{
    /// <summary>The seating plane coincides with the board surface.</summary>
    PhysicalContact,

    /// <summary>The gap is explained by standoff + model Dz + local minimum.</summary>
    StandoffPlusDzPlusLocalMin,

    /// <summary>The gap was confirmed by an operator for this exact component.</summary>
    OperatorConfirmed,

    /// <summary>No body or no gap applies.</summary>
    NotApplicable,
}

/// <summary>Severity of a seating diagnostic.</summary>
public enum SeatingDiagnosticSeverity
{
    /// <summary>Informational.</summary>
    Info,

    /// <summary>Non-blocking warning.</summary>
    Warning,

    /// <summary>Blocking error.</summary>
    Error,
}

/// <summary>A stable diagnostic. Codes follow the BRIDGE-000149 SEAT-001..SEAT-015 contract.</summary>
public sealed record SeatingDiagnostic(
    string Code,
    SeatingDiagnosticSeverity Severity,
    string Path,
    string Message);

/// <summary>Explicit board surface reference in the board-local frame.</summary>
public sealed record SeatingBoardSurface(double TopZMm, double BottomZMm, double ThicknessMm);

/// <summary>
/// Tolerances for one extraction. Every value has an explicit source rationale in
/// BRIDGE-000150 evidence; the defaults follow BRIDGE-000147/000148 measurements.
/// </summary>
public sealed record SeatingToleranceProfile
{
    /// <summary>Distance treated as physical contact (BRIDGE-000149 default).</summary>
    public double ContactToleranceMm { get; init; } = 1e-4;

    /// <summary>Faces within this distance of the nearest plane are the same plane.</summary>
    public double SurfaceClusterToleranceMm { get; init; } = 1e-5;

    /// <summary>
    /// Band above the nearest plane that still counts as support contact. Derived from the
    /// BRIDGE-000147 plane tolerance of 0.02 mm, which reproduced the 116 multi-surface cases.
    /// </summary>
    public double ContactBandToleranceMm { get; init; } = 0.02;

    /// <summary>Planarity fit tolerance for a supplied planar face.</summary>
    public double PlaneFitToleranceMm { get; init; } = 1e-5;

    /// <summary>Allowed difference between measured gap and standoff + dz + localMin.</summary>
    public double GapProvenanceToleranceMm { get; init; } = 1e-6;

    /// <summary>Largest gap accepted as physical without an operator decision.</summary>
    public double MaxAcceptedGapMm { get; init; } = 0.05;

    /// <summary>Angle tolerance for the face normal to oppose the board normal.</summary>
    public double AngleToleranceDeg { get; init; } = 1e-3;

    /// <summary>Faces smaller than this area are ignored when area is known.</summary>
    public double MinAreaMm2 { get; init; }
}

/// <summary>
/// One planar face of a placed model in its local coordinates. <see cref="SourceFaceIndex"/> is a
/// transient source index and is never used as durable identity; <see cref="SurfaceKey"/> is an
/// optional durable key from the geometry source.
/// </summary>
public sealed record SeatingFaceInput(
    int SourceFaceIndex,
    Vector3Mm PlanePointLocalMm,
    Vector3Mm PlaneNormalLocal,
    double? AreaMm2 = null,
    SeatingContactClass? ContactClass = null,
    double? PlanarityResidualMm = null,
    string? SurfaceKey = null);

/// <summary>
/// One model body placed in the board frame. <see cref="PlacedModelTransform"/> maps local model
/// coordinates to the board-local frame and must be rigid (determinant +1).
/// </summary>
public sealed record SeatingBodyInput(
    int BodyOrdinal,
    string? ModelAssetSha256,
    ComponentModelRepresentation Representation,
    ComponentModelSourceOrigin SourceOrigin,
    ComponentBodyProjection Projection,
    double? StandoffHeightMm,
    double? OverallHeightMm,
    double? LocalMinZMm,
    double? LocalMaxZMm,
    Matrix4x4D PlacedModelTransform,
    IReadOnlyList<SeatingFaceInput> Faces,
    bool GeometryAvailable = true,
    double? ModelDzMm = null,
    string? ExpectedAssetSha256 = null);

/// <summary>
/// A scoped operator confirmation. It applies only to the exact component, PCB revision, asset and
/// surface id; it never becomes a global rule and never changes a tolerance.
/// </summary>
public sealed record OperatorSeatingConfirmation(
    string ComponentId,
    string PcbRevision,
    string AssetSha256,
    string SurfaceId,
    string Operator,
    string Reason,
    Vector3Mm? PlanePointLocalMm = null,
    Vector3Mm? PlaneNormalLocal = null);

/// <summary>An explicit, immutable request to extract the seating geometry of one component.</summary>
public sealed record SeatingExtractionRequest
{
    /// <summary>Stable PCB document revision/hash.</summary>
    public required string PcbRevision { get; init; }

    /// <summary>Bridge component id.</summary>
    public required string ComponentId { get; init; }

    /// <summary>ECAD designator.</summary>
    public required string Designator { get; init; }

    /// <summary>Footprint name.</summary>
    public required string Footprint { get; init; }

    /// <summary>Component side from Altium placement.</summary>
    public required ComponentSide Side { get; init; }

    /// <summary>Component position in the board-local frame, mm.</summary>
    public required Vector2Mm ComponentPositionBoardMm { get; init; }

    /// <summary>Altium component rotation, degrees.</summary>
    public required double ComponentRotationDeg { get; init; }

    /// <summary>Length units of this request. Only <c>mm</c> is accepted.</summary>
    public string Units { get; init; } = "mm";

    /// <summary>Coordinate-system identifier. Only <c>board-local-mm</c> is accepted.</summary>
    public string CoordinateSystem { get; init; } = "board-local-mm";

    /// <summary>Geometry availability declared by the representation manifest.</summary>
    public SeatingGeometryAvailability DeclaredGeometryAvailability { get; init; } =
        SeatingGeometryAvailability.Available;

    /// <summary>Explicit board surface reference.</summary>
    public required SeatingBoardSurface BoardSurface { get; init; }

    /// <summary>Model bodies in a deterministic order.</summary>
    public IReadOnlyList<SeatingBodyInput> Bodies { get; init; } = Array.Empty<SeatingBodyInput>();

    /// <summary>Tolerances for this extraction.</summary>
    public SeatingToleranceProfile Tolerances { get; init; } = new();

    /// <summary>Optional scoped operator confirmation.</summary>
    public OperatorSeatingConfirmation? OperatorConfirmation { get; init; }
}

/// <summary>One selected seating/support surface in both local and board coordinates.</summary>
public sealed record SeatingSurface(
    string SurfaceId,
    int BodyOrdinal,
    string? ModelAssetSha256,
    SeatingSurfaceKind Kind,
    SeatingContactClass ContactClass,
    Vector3Mm PlanePointLocalMm,
    Vector3Mm PlaneNormalLocal,
    Vector3Mm PlanePointBoardMm,
    Vector3Mm PlaneNormalBoard,
    double DistanceToSurfaceMm,
    double? AreaMm2,
    string Method,
    string Provenance,
    double ResidualMm);

/// <summary>Provenance of the declared gap.</summary>
public sealed record SeatingGapProvenance(
    SeatingGapKind Kind,
    double? StandoffHeightMm,
    double? DzMm,
    double? LocalMinZMm,
    double? SumMm,
    double ToleranceMm);

/// <summary>Per-body extraction summary.</summary>
public sealed record SeatingBodyGeometry(
    int BodyOrdinal,
    string? ModelAssetSha256,
    Matrix4x4D PlacedModelTransform,
    double? LocalMinZMm,
    double? LocalMaxZMm,
    int FaceCount,
    double? MinimumDistanceMm);

/// <summary>The complete seating geometry of one component.</summary>
public sealed record ComponentSeatingGeometry(
    string ComponentId,
    string Designator,
    string PcbRevision,
    ComponentSide Side,
    IReadOnlyList<SeatingBodyGeometry> Bodies,
    IReadOnlyList<SeatingSurface> SeatingSurfaces,
    IReadOnlyList<SeatingSurface> SupportSurfaces,
    double? GapMm,
    SeatingGapProvenance GapProvenance,
    string Method,
    double Confidence,
    double ResidualMm,
    IReadOnlyList<SeatingDiagnostic> Diagnostics);

/// <summary>
/// Shadow extraction result. It never changes the Assembly, sidecar, representation plan or
/// production transforms.
/// </summary>
public sealed record ComponentSeatingExtractionResult(
    string ComponentId,
    string Designator,
    string PcbRevision,
    string? AssetSha256,
    SeatingStatus SeatingStatus,
    SeatingGeometryAvailability GeometryAvailability,
    SeatingExtractionStatus ExtractionStatus,
    ComponentSeatingGeometry Geometry,
    IReadOnlyList<SeatingDiagnostic> Diagnostics);
