using System.Globalization;

namespace EcadMcadBridge.Altium.UI;

/// <summary>Operator-visible state of the Bridge panel.</summary>
public enum BridgePanelState
{
    NotConnected,
    Ready,
    PreviewAvailable,
    Synchronizing,
    Synchronized,
    ChangesDetected,
    RecoveryRequired,
    Error,
}

/// <summary>Geometry preparation state shown for one board component.</summary>
public enum BridgeGeometryStatus
{
    NotPrepared,
    Preparing,
    Prepared,
    Missing,
    Invalid,
    Stale,
    Failed,
}

/// <summary>Synchronization state shown for one board component.</summary>
public enum BridgeComponentSyncStatus
{
    NotSynced,
    Synchronized,
    Added,
    Changed,
    Removed,
    PlacementChanged,
    MissingGeometry,
    IdentityConflict,
    Blocked,
}

/// <summary>Group of one change-set row.</summary>
public enum BridgeChangeGroup
{
    Added,
    Changed,
    Removed,
    Unchanged,
    PlacementChanged,
    MissingGeometry,
    IdentityConflict,
    Blocked,
}

/// <summary>One PCB component read from the active board through the existing Altium adapter.</summary>
public sealed record BridgeBoardComponent(
    string Designator,
    string ComponentId,
    string Footprint,
    string Side,
    double? XMm,
    double? YMm,
    double? RotationDeg,
    string SourceUniqueId,
    string Comment);

/// <summary>Read-only board inventory used by the panel; identity is ComponentInstance.Id.</summary>
public sealed record BridgeBoardSnapshot(
    string ProjectName,
    string BoardPath,
    IReadOnlyList<BridgeBoardComponent> Components,
    IReadOnlyList<string> Warnings);

/// <summary>One component of the existing SOLIDWORKS preview service.</summary>
public sealed record BridgePreviewComponent(
    string? ComponentId,
    int? BodyOrdinal,
    string Designator,
    string OccurrenceName,
    string ExpectedOccurrence,
    string CurrentState,
    string PackageState,
    string Ownership,
    string Action,
    string Placement,
    string Geometry,
    string? CurrentPart,
    string? ExpectedPart,
    string? CurrentTransform,
    string? ExpectedTransform,
    string? Classification,
    string? ReasonCode,
    string? Evidence,
    bool? MutatesAssembly,
    bool WillChangeAssembly,
    IReadOnlyList<string> Reasons);

/// <summary>One incremental decision of the existing planner.</summary>
public sealed record BridgePreviewDecision(
    string? ComponentId,
    int? BodyOrdinal,
    string OccurrenceName,
    string Classification,
    string Action,
    string ReasonCode,
    string Evidence,
    bool MutatesAssembly,
    string GeometryFingerprint);

/// <summary>Summary counters of the existing repeat-import planner.</summary>
public sealed record BridgePreviewSummary(
    int TotalOccurrences,
    int Unchanged,
    int Added,
    int Removed,
    int GeometryChanged,
    int PlacementChanged,
    int IdentityUnresolved,
    int Conflict,
    int EstimatedMutationCount,
    int NoOpCount);

/// <summary>One blocking/warning diagnostic of the existing preview service.</summary>
public sealed record BridgePreviewDiagnostic(
    string Code,
    string Severity,
    string Message,
    string? Subject);

/// <summary>Read-only preview produced by the existing synchronization services.</summary>
public sealed record BridgePreviewData(
    string? Schema,
    string? SchemaVersion,
    string? PreviewId,
    string? AssemblyPath,
    string? PackagePath,
    bool CanApply,
    string Reason,
    bool InventoryVerified,
    string InventoryStatus,
    IReadOnlyList<BridgePreviewComponent> Components,
    IReadOnlyList<BridgePreviewDecision> Decisions,
    BridgePreviewSummary Summary,
    IReadOnlyList<BridgePreviewDiagnostic> BlockingReasons,
    IReadOnlyList<BridgePreviewDiagnostic> Warnings,
    string RawJsonPath);

/// <summary>SOLIDWORKS status returned by the read-only UI status command.</summary>
public sealed record BridgeSolidWorksStatus(
    bool Connected,
    string Message,
    string? Version,
    string? Build,
    string? ActiveTitle,
    string? ActiveType,
    string? ActivePath,
    int? ComponentCount,
    string? AssemblyPath,
    string? Verification);

/// <summary>One preparation task result.</summary>
public sealed record BridgePreparationTaskStatus(
    string TaskId,
    string ArtifactFingerprint,
    string Status,
    double DurationMs,
    string? Diagnostic);

/// <summary>Result of the existing dependency preparation command.</summary>
public sealed record BridgePreparationData(
    bool ReadyForCadExecution,
    int PreparedCount,
    int ReusedCount,
    IReadOnlyList<BridgePreparationTaskStatus> Tasks,
    IReadOnlyList<string> Blockers,
    string RawJsonPath);

/// <summary>Result of the existing synchronization apply command.</summary>
public sealed record BridgeApplyData(
    string Status,
    bool Success,
    bool Verified,
    IReadOnlyList<string> AppliedActions,
    IReadOnlyList<string> BlockingReasons,
    IReadOnlyList<string> Warnings,
    string? Reason,
    string? PreviewId,
    string? RejectionCode,
    string RawJsonPath);

/// <summary>Result of the existing reconciliation command.</summary>
public sealed record BridgeReconcileData(
    string Status,
    bool ConfirmedActualState,
    IReadOnlyList<string> Blockers,
    IReadOnlyList<string> Warnings,
    string? Reason,
    string? PreviewId,
    string RawJsonPath);

/// <summary>One row of the Component Browser.</summary>
public sealed record BridgeComponentRow(
    string Designator,
    string ComponentId,
    string Footprint,
    string Side,
    string X,
    string Y,
    string Rotation,
    BridgeGeometryStatus Geometry,
    string GeometryText,
    string SolidWorksOccurrence,
    BridgeComponentSyncStatus SyncStatus,
    string SyncStatusText,
    bool HasIdentityConflict,
    bool HasMissingGeometry,
    string Details);

/// <summary>One row of the ChangeSet view.</summary>
public sealed record BridgeChangeRow(
    BridgeChangeGroup Group,
    string GroupText,
    string Designator,
    string ComponentId,
    string CurrentOccurrence,
    string ExpectedOccurrence,
    string CurrentGeometry,
    string ExpectedGeometry,
    string CurrentTransform,
    string ExpectedTransform,
    string Reason,
    string? ReasonCode,
    bool Blocked);

/// <summary>One operation-log entry.</summary>
public sealed record BridgeOperationLogEntry(
    DateTimeOffset Timestamp,
    string Operation,
    string Component,
    string Result,
    string Message,
    string? ChangeSetId,
    string RecoveryState)
{
    public string TimeText => Timestamp.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
}

/// <summary>Component Browser filter state.</summary>
public sealed record BridgePanelFilter(string Search, string Side, string SyncStatus)
{
    public static BridgePanelFilter Empty { get; } = new(string.Empty, "All", "All");
}

/// <summary>Persisted UI settings; never contains synchronization state.</summary>
public sealed record BridgeUiSettings(
    string? PackageRoot = null,
    string? AssemblyPath = null,
    string? CliPath = null);

/// <summary>Immutable snapshot rendered by the WinForms view.</summary>
public sealed record BridgePanelSnapshot(
    BridgePanelState State,
    string StatusMessage,
    string ProjectName,
    string BoardPath,
    BridgeSolidWorksStatus SolidWorks,
    string SyncSummary,
    IReadOnlyList<BridgeComponentRow> Components,
    IReadOnlyList<BridgeComponentRow> FilteredComponents,
    IReadOnlyList<BridgeChangeRow> Changes,
    IReadOnlyList<BridgeOperationLogEntry> Log,
    bool IsBusy,
    string ProgressText,
    string? PreviewId,
    string? ChangeSetId,
    string? LastReportPath,
    IReadOnlyList<string> BlockedReasons,
    bool CanSynchronize,
    BridgePanelFilter Filter,
    BridgeUiSettings Settings)
{
    public static BridgePanelSnapshot Empty { get; } = new(
        BridgePanelState.NotConnected,
        "Not connected",
        string.Empty,
        string.Empty,
        new BridgeSolidWorksStatus(false, "SOLIDWORKS is not connected.", null, null, null, null, null, null,
            null, null),
        "No synchronization preview.",
        Array.Empty<BridgeComponentRow>(),
        Array.Empty<BridgeComponentRow>(),
        Array.Empty<BridgeChangeRow>(),
        Array.Empty<BridgeOperationLogEntry>(),
        false,
        string.Empty,
        null,
        null,
        null,
        Array.Empty<string>(),
        false,
        BridgePanelFilter.Empty,
        new BridgeUiSettings());
}

/// <summary>Result of exporting the active PCB through the existing export pipeline.</summary>
public sealed record BridgePackageExport(bool Success, string? PackageDirectory, string Message);

/// <summary>Raised when a user-facing UI operation cannot continue.</summary>
public sealed class BridgeUiException : Exception
{
    public BridgeUiException(string message)
        : base(message)
    {
    }
}
