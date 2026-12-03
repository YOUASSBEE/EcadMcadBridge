namespace EcadMcadBridge.Core.Placement;

/// <summary>Outcome of the universal seating transform solve.</summary>
public enum UniversalPlacementStatus
{
    /// <summary>The transform reproduces the placed seating geometry within tolerance.</summary>
    Validated,

    /// <summary>The transform is computed, but a human must confirm a scoped decision (for example Bottom).</summary>
    OperatorConfirmationRequired,

    /// <summary>No reliable placement can be produced.</summary>
    Unknown,

    /// <summary>A hard contract or residual failure prevents automatic placement.</summary>
    Blocked,

    /// <summary>The component has no 3D body by ECAD policy.</summary>
    Geometryless,
}

/// <summary>Tolerances for the universal transform solve. Each value is documented in the builder contract.</summary>
public sealed record UniversalPlacementToleranceProfile
{
    /// <summary>Allowed X/Y translation difference against the reference placed transform.</summary>
    public double TranslationToleranceMm { get; init; } = 1e-6;

    /// <summary>Allowed orientation basis difference against the reference placed transform.</summary>
    public double OrientationTolerance { get; init; } = 1e-9;

    /// <summary>Allowed seating-surface residual after the solve.</summary>
    public double SeatingToleranceMm { get; init; } = 1e-5;

    /// <summary>Allowed difference between the declared and measured physical gap.</summary>
    public double GapToleranceMm { get; init; } = 1e-6;
}

/// <summary>An explicit request to solve the universal placement transform for one component.</summary>
public sealed record UniversalPlacementRequest
{
    /// <summary>Extractor result for the same component. The builder never re-detects seating surfaces.</summary>
    public required ComponentSeatingExtractionResult Extraction { get; init; }

    /// <summary>PCB document revision/hash. Must match the extraction.</summary>
    public required string PcbRevision { get; init; }

    /// <summary>Bridge component id. Must match the extraction.</summary>
    public required string ComponentId { get; init; }

    /// <summary>ECAD designator. Must match the extraction.</summary>
    public required string Designator { get; init; }

    /// <summary>Component side.</summary>
    public required ComponentSide Side { get; init; }

    /// <summary>Explicit board surface reference in the board-local frame.</summary>
    public required SeatingBoardSurface BoardSurface { get; init; }

    /// <summary>
    /// The actual placed model transform from Altium, mapping local model coordinates to the
    /// board-local frame. The builder takes X/Y and orientation from it and solves Z.
    /// </summary>
    public required Matrix4x4D PlacedModelTransform { get; init; }

    /// <summary>Model origin in local coordinates; zero for the current Altium export contract.</summary>
    public Vector3Mm AssetOriginLocalMm { get; init; } = Vector3Mm.Zero;

    /// <summary>Expected model asset SHA-256. When supplied it must match the extraction.</summary>
    public string? AssetSha256 { get; init; }

    /// <summary>
    /// True only when the actual Bottom transform has been independently proven (OQ-01). Default
    /// false, so Bottom always returns OperatorConfirmationRequired.
    /// </summary>
    public bool BottomTransformConfirmed { get; init; }

    /// <summary>Optional reference transform (the existing production transform) for residual reporting.</summary>
    public Matrix4x4D? ReferenceTransform { get; init; }

    /// <summary>Tolerances for this solve.</summary>
    public UniversalPlacementToleranceProfile Tolerances { get; init; } = new();
}

/// <summary>Per-surface residual of the solved transform.</summary>
public sealed record UniversalSurfaceResidual(
    string SurfaceId,
    double ExpectedBoardZMm,
    double ActualBoardZMm,
    double ResidualMm);

/// <summary>The solved placement and its diagnostics.</summary>
public sealed record UniversalPlacementSolution(
    string ComponentId,
    string Designator,
    ComponentSide Side,
    UniversalPlacementStatus Status,
    Matrix4x4D? Transform,
    double? SeatingResidualMm,
    double? XResidualMm,
    double? YResidualMm,
    double? ZResidualMm,
    double? OrientationResidual,
    double? GapMm,
    double? GapResidualMm,
    bool GapPreserved,
    string Provenance,
    IReadOnlyList<UniversalSurfaceResidual> SurfaceResiduals,
    IReadOnlyList<SeatingDiagnostic> Diagnostics);
