using System.Globalization;

namespace EcadMcadBridge.Altium.UI;

/// <summary>Overall runtime readiness of the Bridge panel.</summary>
public enum BridgeReadiness
{
    Blocked,
    Ready,
    Busy,
}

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

/// <summary>Operator-visible state of one Import Altium → SOLIDWORKS command.</summary>
public enum BridgeImportUiState
{
    Ready,
    Validating,
    Importing,
    Completed,
    Failed,
    Cancelled,
    Blocked,
}

/// <summary>One import run: stage, result and the correlation/diagnostic id shown by the panel.</summary>
public sealed record BridgeImportUiStatus(
    BridgeImportUiState State,
    string Message,
    string? CorrelationId = null,
    string? DiagnosticId = null,
    string? Stage = null,
    DateTimeOffset? StartedAt = null,
    DateTimeOffset? CompletedAt = null)
{
    public static BridgeImportUiStatus Ready { get; } = new(BridgeImportUiState.Ready, "Ready.");

    public bool IsBusy => State is BridgeImportUiState.Validating or BridgeImportUiState.Importing;

    public bool IsTerminal => State is BridgeImportUiState.Completed
        or BridgeImportUiState.Failed
        or BridgeImportUiState.Cancelled
        or BridgeImportUiState.Blocked;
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
    Excluded,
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
    IReadOnlyList<string> Warnings,
    string? ContentFingerprint = null);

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
    IReadOnlyList<string> Reasons,
    int? BodyCount = null,
    string? AssetPath = null,
    string? AssetSha256 = null,
    bool? Suppressed = null,
    string? GeometryFingerprint = null,
    string? PlacementFingerprint = null,
    string? IdentityFingerprint = null);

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

/// <summary>One live assembly occurrence in the preview inventory.</summary>
public sealed record BridgeInventoryEntry(
    string OccurrenceName,
    string NativePartFileName,
    string Transform,
    bool IsFixed);

/// <summary>One proven Bridge identity and its occurrence mapping.</summary>
public sealed record BridgeOwnershipEntry(
    string? ComponentId,
    int? BodyOrdinal,
    string Designator,
    string OccurrenceName,
    string NativePartFileName,
    string Transform,
    string Status);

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
    string RawJsonPath,
    IReadOnlyList<string>? ExcludedDesignators = null,
    string? PackageFingerprint = null,
    string? InventoryFingerprint = null,
    string? OwnershipFingerprint = null,
    string? PlanFingerprint = null,
    IReadOnlyList<BridgeInventoryEntry>? Inventory = null,
    IReadOnlyList<BridgeOwnershipEntry>? Ownership = null);

/// <summary>SOLIDWORKS status returned by the read-only UI status command.</summary>
public sealed record BridgeInitialImportData(
    bool Success,
    string? AssemblyPath,
    string? SideCarPath,
    string? ConfirmedSyncId,
    int Components,
    int BoardOccurrences,
    int IdentityCount,
    IReadOnlyList<string> Errors);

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
    string? Verification,
    bool Checked = true);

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
    string RawJsonPath,
    string? ExecutionId = null);

/// <summary>Result of the existing reconciliation command.</summary>
public sealed record BridgeReconcileData(
    string Status,
    bool ConfirmedActualState,
    IReadOnlyList<string> Blockers,
    IReadOnlyList<string> Warnings,
    string? Reason,
    string? PreviewId,
    string RawJsonPath);

/// <summary>Status of one execution stage shown in the Execution area.</summary>
public enum BridgeExecutionStageStatus
{
    Pending,
    Running,
    Passed,
    Skipped,
    Blocked,
    Failed,
    NoOp,
    Partial,
    RecoveryRequired,
}

/// <summary>Actual progress emitted by the existing apply service.</summary>
public sealed record BridgeApplyProgress(
    string Stage,
    string? ComponentId,
    string? OccurrenceName,
    int Completed,
    int Total,
    string? Message);

/// <summary>One stage of the actual synchronization execution.</summary>
public sealed record BridgeExecutionStage(
    string Name,
    string Summary,
    BridgeExecutionStageStatus Status);

/// <summary>One occurrence row of the live SOLIDWORKS assembly overview.</summary>
public sealed record BridgeAssemblyRow(
    string OccurrenceName,
    string PartFileName,
    string Transform,
    bool IsFixed,
    bool Suppressed,
    string Identity,
    string Status);

/// <summary>ECAD to MCAD assembly correspondence and verification state.</summary>
public sealed record BridgeAssemblyOverview(
    string AssemblyPath,
    int OccurrenceCount,
    int EcadIdentityCount,
    IReadOnlyList<BridgeAssemblyRow> Occurrences,
    IReadOnlyList<string> MissingEcad,
    IReadOnlyList<string> ExtraOccurrences,
    IReadOnlyList<string> IdentityConflicts,
    string GeometryVerification,
    string SaveReopenVerification);

/// <summary>One board snapshot revision shown in the history list.</summary>
public sealed record BridgeRevisionView(
    int Revision,
    string SnapshotId,
    string CreatedText,
    string Comment,
    int ComponentCount,
    int ComponentsWithGeometry,
    string GeometryStatus,
    string ExportStatus,
    string PackageId)
{
    public string RevisionText => "rev " + Revision.ToString(CultureInfo.InvariantCulture);

    public string GeometryText => GeometryStatus switch
    {
        "prepared" => "geometry prepared",
        "partial" => ComponentsWithGeometry.ToString(CultureInfo.InvariantCulture) + " of " +
                     ComponentCount.ToString(CultureInfo.InvariantCulture) + " with geometry",
        _ => "no geometry prepared",
    };

    public string ComponentsText => ComponentCount.ToString(CultureInfo.InvariantCulture) + " components";

    public string CommentText => string.IsNullOrWhiteSpace(Comment) ? "(no comment)" : Comment;
}

/// <summary>Counts shown before an Altium to SOLIDWORKS import changes anything.</summary>
public sealed record BridgeImportConfirmation(
    string RevisionText,
    string RevisionComment,
    string AssemblyPath,
    string PackagePath,
    int ComponentCount,
    int ComponentsWithGeometry,
    int WillAdd,
    int WillUpdate,
    int Unchanged,
    int PlacementOnly,
    int Blocked,
    bool BoardUnchanged);

/// <summary>One difference detected between the SOLIDWORKS assembly and the last snapshot.</summary>
public sealed record BridgeReverseChange(
    string Designator,
    string ComponentId,
    string Occurrence,
    string Change,
    string Current,
    string Baseline);

/// <summary>Read-only SOLIDWORKS to Altium analysis of the live assembly against the last snapshot.</summary>
public sealed record BridgeReversePreview(
    bool Available,
    string AssemblyPath,
    string PackageLabel,
    string Summary,
    int Matched,
    int ChangedInSolidWorks,
    int MissingFromAssembly,
    int ExtraOccurrences,
    int IdentityConflicts,
    IReadOnlyList<BridgeReverseChange> Changes,
    IReadOnlyList<string> Limitations,
    string Reason);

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
    bool IsChangedSinceLastSync,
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
    bool Blocked,
    bool Excluded = false);

/// <summary>One operation-log entry.</summary>
public sealed record BridgeOperationLogEntry(
    DateTimeOffset Timestamp,
    string Operation,
    string Component,
    string Result,
    string Message,
    string? ChangeSetId,
    string RecoveryState,
    string? ReportPath = null)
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
    string? CliPath = null,
    string? SideFilter = null,
    string? SyncFilter = null,
    string? Search = null,
    string? ChangeGroupFilter = null,
    string? ChangeSearch = null,
    int? SelectedTab = null,
    int? PanelWidth = null,
    int? PanelHeight = null,
    string? SnapshotComment = null);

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
    IReadOnlyList<BridgeExecutionStage> Execution,
    string ExecutionResult,
    IReadOnlyList<BridgeComponentRow> UnpreparedGeometry,
    BridgeAssemblyOverview Assembly,
    IReadOnlyList<BridgeOperationLogEntry> Log,
    bool IsBusy,
    string ProgressText,
    string? PreviewId,
    string? ChangeSetId,
    string? LastReportPath,
    IReadOnlyList<string> BlockedReasons,
    bool CanSynchronize,
    BridgePanelFilter Filter,
    BridgeUiSettings Settings,
    BridgeRevisionView? CurrentRevision = null,
    IReadOnlyList<BridgeRevisionView>? Revisions = null,
    BridgeReversePreview? ReversePreview = null,
    string LastExchangeStatus = "",
    BridgeCliStatus? Cli = null,
    BridgeReadiness Readiness = BridgeReadiness.Blocked)
{
    /// <summary>Import command state and result; never cleared by unrelated panel operations.</summary>
    public BridgeImportUiStatus ImportStatus { get; init; } = BridgeImportUiStatus.Ready;

    public static BridgePanelSnapshot Empty { get; } = new(
        BridgePanelState.NotConnected,
        "Not connected",
        string.Empty,
        string.Empty,
        new BridgeSolidWorksStatus(false, "SOLIDWORKS status has not been checked.", null, null, null, null,
            null, null, null, null, Checked: false),
        "No synchronization preview.",
        Array.Empty<BridgeComponentRow>(),
        Array.Empty<BridgeComponentRow>(),
        Array.Empty<BridgeChangeRow>(),
        Array.Empty<BridgeExecutionStage>(),
        "None",
        Array.Empty<BridgeComponentRow>(),
        new BridgeAssemblyOverview(string.Empty, 0, 0, Array.Empty<BridgeAssemblyRow>(),
            Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), "not checked", "not checked"),
        Array.Empty<BridgeOperationLogEntry>(),
        false,
        string.Empty,
        null,
        null,
        null,
        Array.Empty<string>(),
        false,
        BridgePanelFilter.Empty,
        new BridgeUiSettings(),
        Cli: BridgeCliStatus.Unknown,
        Readiness: BridgeReadiness.Blocked);
}

/// <summary>Result of exporting the active PCB through the existing export pipeline.</summary>
public sealed record BridgePackageExport(bool Success, string? PackageDirectory, string Message);

/// <summary>Deterministic Component Browser sorting used by the panel and tests.</summary>
public static class BridgeUiSort
{
    public static IReadOnlyList<BridgeComponentRow> Apply(
        IReadOnlyList<BridgeComponentRow> rows,
        string column,
        bool ascending)
    {
        string Key(BridgeComponentRow row) => column switch
        {
            "Side" => row.Side,
            "Geometry" => row.GeometryText,
            "Sync" => row.SyncStatusText,
            _ => row.Designator,
        };

        return ascending
            ? rows.OrderBy(Key, StringComparer.OrdinalIgnoreCase).ToArray()
            : rows.OrderByDescending(Key, StringComparer.OrdinalIgnoreCase).ToArray();
    }
}

/// <summary>Filtering for the interactive ChangeSet table.</summary>
public static class BridgeUiChangeFilter
{
    public static IReadOnlyList<BridgeChangeRow> Apply(
        IReadOnlyList<BridgeChangeRow> rows,
        string? group,
        string? search)
    {
        var groupValue = string.IsNullOrWhiteSpace(group) ? "All" : group;
        var searchValue = search?.Trim() ?? string.Empty;
        return rows
            .Where(item =>
                (string.Equals(groupValue, "All", StringComparison.OrdinalIgnoreCase)
                 || string.Equals(item.GroupText, groupValue, StringComparison.OrdinalIgnoreCase))
                && (searchValue.Length == 0
                    || item.Designator.Contains(searchValue, StringComparison.OrdinalIgnoreCase)
                    || item.ComponentId.Contains(searchValue, StringComparison.OrdinalIgnoreCase)
                    || item.CurrentOccurrence.Contains(searchValue, StringComparison.OrdinalIgnoreCase)
                    || item.ExpectedOccurrence.Contains(searchValue, StringComparison.OrdinalIgnoreCase)
                    || item.Reason.Contains(searchValue, StringComparison.OrdinalIgnoreCase)))
            .ToArray();
    }
}

/// <summary>Raised when a user-facing UI operation cannot continue.</summary>
public sealed class BridgeUiException : Exception
{
    public BridgeUiException(string message)
        : base(message)
    {
    }
}
