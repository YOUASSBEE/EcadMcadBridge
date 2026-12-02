using System.Globalization;
using System.Security;
using System.Text.Json;
using System.Text.Json.Serialization;
using EcadMcadBridge.Core.Packaging;
using EcadMcadBridge.SolidWorks.Importing;
using EcadMcadBridge.SolidWorks.Placement;
using SolidWorks.Interop.sldworks;

namespace EcadMcadBridge.SolidWorks.Assemblies;

/// <summary>Operator-facing outcome of applying a saved synchronization preview.</summary>
public enum BridgeSyncApplyStatus
{
    Rejected,
    Applied,
    Verified,
    Uncertain,
}

/// <summary>
/// Result of a preview application. Blockers are returned before any CAD mutation when the saved
/// preview no longer describes the current package, assembly or ownership state.
/// </summary>
public sealed record BridgeSyncApplyResult(
    BridgeSyncApplyStatus Status,
    string PreviewId,
    string? PackageId,
    IReadOnlyList<string> AppliedActions,
    bool Verified,
    int Conflicts,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<string> BlockingReasons,
    string Reason,
    string? RejectionCode = null,
    SolidWorksAssemblySyncResult? SyncResult = null,
    string? ExecutionId = null,
    BridgeSyncApplyMetrics? Metrics = null);

/// <summary>Phase timings and cache/import counters for one applied preview.</summary>
public sealed record BridgeSyncApplyMetrics(
    int Occurrences,
    int UniqueAssets,
    int UniqueNativeParts,
    int StepImports,
    int CacheRestores,
    int CacheMisses,
    int MissingNativeParts,
    long PreparationMs,
    long ImportMs,
    long SyncMs,
    long TotalMs,
    SolidWorksSyncMetrics? Sync = null);

/// <summary>Actual progress emitted by the existing apply pipeline.</summary>
public sealed record BridgeSyncApplyProgress(
    string Stage,
    string? ComponentId,
    string? OccurrenceName,
    int Completed,
    int Total,
    string? Message);

/// <summary>Native Part import work performed for one apply (cache restores do not import STEP).</summary>
internal sealed record BridgeNativePartImportMetrics(
    int Assets,
    int MissingNativeParts,
    int Imported,
    int CacheRestored,
    int CacheMisses);

/// <summary>
/// Applies only a saved, still-valid preview through the existing synchronization service.
/// Preflight is read-only; no CAD document, side-car or history is touched when the preview is stale.
/// </summary>
public sealed class BridgeSyncApplyService
{
    private readonly GeometryCache _geometryCache;

    public BridgeSyncApplyService(GeometryCache? geometryCache = null)
    {
        _geometryCache = geometryCache ?? new GeometryCache();
    }

    private static readonly JsonSerializerOptions ReadOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = false,
    };

    /// <summary>Loads and validates the shape/version of a preview file without touching CAD.</summary>
    public bool TryLoad(string path, out BridgeSyncPreviewReport? preview, out string error)
    {
        preview = null;
        if (string.IsNullOrWhiteSpace(path))
        {
            error = "A preview path is required.";
            return false;
        }

        string text;
        try
        {
            text = File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                                       or NotSupportedException or PathTooLongException or SecurityException)
        {
            error = "The preview file could not be read: " + ex.GetType().Name + ".";
            return false;
        }

        PreviewDto? dto;
        try
        {
            dto = JsonSerializer.Deserialize<PreviewDto>(text, ReadOptions);
        }
        catch (Exception ex) when (ex is JsonException or FormatException or ArgumentException)
        {
            error = "The preview file is not valid JSON.";
            return false;
        }

        if (dto is null)
        {
            error = "The preview file is empty.";
            return false;
        }

        if (!string.Equals(dto.Schema, BridgeSyncPreviewService.PreviewSchemaName, StringComparison.Ordinal)
            || !string.Equals(dto.SchemaVersion, BridgeSyncPreviewService.PreviewSchemaVersionValue, StringComparison.Ordinal))
        {
            error = "The preview schema or version is unsupported.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(dto.AssemblyPath)
            || string.IsNullOrWhiteSpace(dto.PackagePath)
            || !Guid.TryParseExact(dto.PreviewId, "D", out _)
            || !IsFingerprint(dto.PackageFingerprint)
            || !IsFingerprint(dto.InventoryFingerprint)
            || !IsFingerprint(dto.OwnershipFingerprint)
            || !IsFingerprint(dto.PlanFingerprint)
            || dto.Summary is null
            || !DateTimeOffset.TryParse(
                dto.TimestampUtc,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out var timestamp))
        {
            error = "The preview file is missing required data.";
            return false;
        }

        preview = new BridgeSyncPreviewReport(
            timestamp,
            dto.AssemblyPath,
            dto.PackagePath,
            NullIfEmpty(dto.PackageId),
            NullIfEmpty(dto.ConfirmedSyncId),
            NullIfEmpty(dto.ConfirmedPackageId),
            dto.InventoryVerified,
            dto.InventoryStatus ?? string.Empty,
            (dto.Components ?? Array.Empty<ComponentDto>()).Select(ToComponent).ToArray(),
            new BridgeSyncPreviewSummary(
                dto.Summary.Preserve,
                dto.Summary.Reactivate,
                dto.Summary.ReplaceGeometry,
                dto.Summary.Add,
                dto.Summary.MarkStale,
                dto.Summary.Conflict,
                dto.Summary.UnresolvedIdentity),
            (dto.BlockingReasons ?? Array.Empty<DiagnosticDto>()).Select(ToDiagnostic).ToArray(),
            (dto.Warnings ?? Array.Empty<DiagnosticDto>()).Select(ToDiagnostic).ToArray(),
            dto.CanApply,
            dto.Reason ?? string.Empty,
            dto.Schema!,
            dto.SchemaVersion!,
            dto.PlannerVersion ?? string.Empty,
            dto.PreviewId!,
            dto.PackageFingerprint!,
            dto.InventoryFingerprint!,
            dto.OwnershipFingerprint!,
            dto.PlanFingerprint!,
            (dto.Inventory ?? Array.Empty<InventoryDto>()).Select(ToInventory).ToArray(),
            (dto.Ownership ?? Array.Empty<OwnershipDto>()).Select(ToOwnership).ToArray());
        error = string.Empty;
        return true;
    }

    /// <summary>
    /// Confirms the saved preview against the current package, assembly and side-car, then applies it
    /// through <see cref="SolidWorksAssemblySyncService"/>. A stale preview is rejected before any
    /// CAD mutation or state write.
    /// </summary>
    public BridgeSyncApplyResult Apply(
        BridgeSyncPreviewReport preview,
        string assemblyPath,
        PackageReadResult package,
        SolidWorksImportPlan importPlan,
        SolidWorksPlacementPlan placementPlan,
        IReadOnlyList<SolidWorksAssemblyComponentSnapshot>? actualComponents,
        string? baselineError,
        IReadOnlyList<string>? inspectionWarnings,
        ISldWorks? solidWorks = null,
        SolidWorksPlacedBoardOccurrence? board = null,
        Func<string, PackageReadResult, SolidWorksImportPlan, SolidWorksPlacementPlan,
            SolidWorksPlacedBoardOccurrence?, string?, SolidWorksAssemblySyncResult>? executor = null,
        string? journalDirectory = null,
        BridgeGeometryPreparationScheduler? preparationScheduler = null,
        IReadOnlyList<string>? excludedDesignators = null,
        Action<BridgeSyncApplyProgress>? progress = null,
        SolidWorksInsertionStrategy insertionStrategy = SolidWorksInsertionStrategy.Batched,
        SolidWorksOccurrenceNaming occurrenceNaming = SolidWorksOccurrenceNaming.IdentityOnly,
        SolidWorksPartLoadMode partLoadMode = SolidWorksPartLoadMode.Implicit,
        SolidWorksAssemblyOpenMode assemblyOpenMode = SolidWorksAssemblyOpenMode.Default)
    {
        ArgumentNullException.ThrowIfNull(preview);
        ArgumentNullException.ThrowIfNull(package);
        ArgumentNullException.ThrowIfNull(importPlan);
        ArgumentNullException.ThrowIfNull(placementPlan);

        var blockers = new List<string>();
        var rejectionCode = "InvalidPreview";
        var totalWatch = System.Diagnostics.Stopwatch.StartNew();
        long preparationMs = 0;
        long importMs = 0;
        long syncMs = 0;
        BridgeNativePartImportMetrics? importMetrics = null;
        var cacheNotes = new List<string>();
        progress?.Invoke(new BridgeSyncApplyProgress("preflight", null, null, 0, 0, "Preflight"));
        var path = ResolvePath(assemblyPath, out var pathError);
        if (path is null)
        {
            blockers.Add(pathError ?? "The assembly path is not usable.");
            return Reject(preview, blockers, rejectionCode);
        }

        if (!string.Equals(Normalize(preview.AssemblyPath), path, StringComparison.OrdinalIgnoreCase))
        {
            rejectionCode = "StalePreview";
            blockers.Add("The preview belongs to a different assembly.");
        }

        var statePath = BridgeAssemblyState.SidePathFor(path);
        var state = BridgeAssemblyStateStore.TryLoad(statePath, out var stateError);
        if (state is null)
        {
            blockers.Add(stateError);
            return Reject(preview, blockers, rejectionCode);
        }

        var excluded = BridgeSyncExclusionPlan.Normalize(excludedDesignators);
        if (excluded.Count > 0)
        {
            var unknown = BridgeSyncExclusionPlan.UnknownExclusions(placementPlan.Requests, state, excluded);
            if (unknown.Count > 0)
                blockers.Add(BridgeSyncExclusionPlan.DescribeUnknownExclusions(unknown));
            if (actualComponents is not null)
            {
                var blocked = BridgeSyncExclusionPlan.BlockedExclusions(
                    placementPlan.Requests, state, actualComponents, excluded, path);
                if (blocked.Count > 0)
                    blockers.Add(BridgeSyncExclusionPlan.DescribeBlockedExclusions(blocked));
            }
        }

        var packageId = package.IsSuccess ? package.Manifest?.PackageId.ToString("D") : null;
        var currentPackageFingerprint = BridgeSyncPreviewFingerprints.Package(package);
        if (packageId is null || !package.IsSuccess || !importPlan.IsValid || !placementPlan.IsValid
            || !SolidWorksAssemblySyncService.IsFullInventory(placementPlan))
        {
            blockers.Add("The package or its full inventory plan is not available for application.");
        }

        if (!string.Equals(preview.SchemaVersion, BridgeSyncPreviewService.PreviewSchemaVersionValue, StringComparison.Ordinal))
        {
            blockers.Add("The preview schema version is unsupported.");
        }
        else if (!string.Equals(preview.PlannerVersion, SolidWorksAssemblySyncPlanner.PlannerVersion, StringComparison.Ordinal))
        {
            rejectionCode = "StalePreview";
            blockers.Add("The planner version changed; the preview must be regenerated.");
        }

        if (!preview.CanApply)
            blockers.Add("The saved preview is not applicable: " + preview.Reason);
        if (preview.Summary.Conflict > 0)
            blockers.Add("The saved preview contains identity conflicts.");
        if (preview.BlockingReasons.Count > 0)
            blockers.Add(preview.BlockingReasons[0].Message);

        BridgeSyncPreviewReport? currentPreview = null;
        if (actualComponents is null || !string.IsNullOrWhiteSpace(baselineError))
        {
            blockers.Add(string.IsNullOrWhiteSpace(baselineError)
                ? "The live assembly inventory is unavailable; the preview cannot be confirmed."
                : baselineError);
        }
        else
        {
            var current = new BridgeSyncPreviewService().Preview(
                path,
                preview.PackagePath,
                package,
                importPlan,
                placementPlan,
                actualComponents,
                baselineError,
                inspectionWarnings,
                excludedDesignators);
            currentPreview = current;
            if (!current.CanApply || current.Summary.Conflict > 0 || current.BlockingReasons.Count > 0)
            {
                rejectionCode = "StalePreview";
                blockers.Add("The current assembly does not match an applicable preview: " + current.Reason);
            }

            rejectionCode = Compare(preview, current, packageId, currentPackageFingerprint, state, blockers, rejectionCode);
        }

        if (preview.Components.Any(item =>
                item.Ownership.StartsWith("unproven", StringComparison.OrdinalIgnoreCase)
                || item.Ownership.StartsWith("unrecorded", StringComparison.OrdinalIgnoreCase)))
        {
            blockers.Add("The preview contains an occurrence whose Bridge ownership is not proven.");
        }

        if (string.Equals(state.AppliedPreviewId, preview.PreviewId, StringComparison.Ordinal))
        {
            rejectionCode = "AlreadyApplied";
            blockers.Add("This preview has already been applied and confirmed.");
        }

        if (blockers.Count > 0)
        {
            progress?.Invoke(new BridgeSyncApplyProgress(
                "blocked", null, null, 0, 0, blockers[0]));
            return Reject(preview, blockers, rejectionCode);
        }

        progress?.Invoke(new BridgeSyncApplyProgress(
            "preflight-completed", null, null, 0, preview.EstimatedMutationCount, "Preflight passed"));

        string preparationManifest = string.Empty;
        var incrementalDecisions = preview.IncrementalDecisions is { Count: > 0 }
            ? preview.IncrementalDecisions
            : currentPreview?.IncrementalDecisions;
        if (incrementalDecisions is { Count: > 0 })
        {
            progress?.Invoke(new BridgeSyncApplyProgress(
                "geometry-preparation", null, null, 0, preview.EstimatedMutationCount,
                "Preparing geometry"));
            var graph = BridgeSyncDependencyGraphBuilder.Build(
                incrementalDecisions,
                preview.PreviewId,
                packageId ?? string.Empty,
                string.IsNullOrWhiteSpace(preview.IncrementalPlanFingerprint)
                    ? currentPreview?.IncrementalPlanFingerprint ?? preview.PlanFingerprint
                    : preview.IncrementalPlanFingerprint);
            if (!graph.CanExecute)
            {
                return Reject(
                    preview,
                    graph.Blockers.Concat(new[] { "The dependency graph cannot be executed." }).ToArray(),
                    "DependencyBlocked");
            }

            var scheduler = preparationScheduler ?? CreatePipelineScheduler(preview.PackagePath, journalDirectory);
            var preparationWatch = System.Diagnostics.Stopwatch.StartNew();
            var preparation = scheduler.Run(graph.PreparationTasks);
            preparationMs = preparationWatch.ElapsedMilliseconds;
            if (!preparation.AllPrepared)
            {
                return Reject(
                    preview,
                    preparation.Results
                        .Where(item => item.Status is not BridgePreparationStatus.Prepared
                            and not BridgePreparationStatus.Reused)
                        .Select(item => "Preparation failed for " + item.ArtifactFingerprint + ": " +
                                        item.Status + (item.Diagnostic is null ? string.Empty : " (" + item.Diagnostic + ")"))
                        .Concat(new[] { "The preparation phase is incomplete; no CAD mutation was attempted." })
                        .ToArray(),
                    "PreparationIncomplete");
            }

            preparationManifest = preparation.ManifestFingerprint;
            progress?.Invoke(new BridgeSyncApplyProgress(
                "geometry-preparation-completed", null, null,
                preview.EstimatedMutationCount, preview.EstimatedMutationCount,
                "Geometry prepared"));
        }

        var journal = new BridgeSyncExecutionJournalService(journalDirectory);
        var now = DateTimeOffset.UtcNow;
        if (!journal.TryBegin(path, preview, packageId, now, out var executionId, out var journalError))
        {
            return new BridgeSyncApplyResult(
                BridgeSyncApplyStatus.Rejected,
                preview.PreviewId,
                packageId,
                AppliedActions(preview),
                false,
                preview.Summary.Conflict,
                preview.Warnings.Select(item => item.Message).ToArray(),
                new[] { journalError },
                "The execution journal could not be created; no CAD mutation was attempted.",
                "JournalWriteFailed",
                ExecutionId: null);
        }

        var checkpointService = new BridgeSyncCheckpointService(journalDirectory);
        var planned = preview.Components
            .Where(item => JournalAction(item.Action) is not null)
            .Select(item => (StepId: Guid.NewGuid().ToString("D"), Component: item))
            .ToArray();
        var allStepIds = planned.Select(item => item.StepId).ToArray();
        var expectedPostFingerprint = BridgeSyncPreviewFingerprints.Inventory(
            BridgeSyncInventory.OfRequests(
                BridgeSyncExclusionPlan.EffectiveOccurrences(placementPlan.Requests, state, excluded),
                board,
                SolidWorksPlacedAssemblyService.BoardOccurrenceName));
        var journalFingerprint = BridgeSyncPreviewFingerprints.Hash(
            executionId,
            preview.PreviewId,
            string.Join(",", allStepIds),
            preparationManifest);
        if (!checkpointService.TryPrepare(
                executionId,
                preview,
                packageId,
                Array.Empty<string>(),
                allStepIds,
                preview.InventoryFingerprint,
                journalFingerprint,
                out var preparedCheckpoint,
                out var checkpointError)
            || preparedCheckpoint is null)
        {
            return new BridgeSyncApplyResult(
                BridgeSyncApplyStatus.Rejected,
                preview.PreviewId,
                packageId,
                AppliedActions(preview),
                false,
                preview.Summary.Conflict,
                preview.Warnings.Select(item => item.Message).ToArray(),
                new[] { checkpointError },
                "The execution checkpoint could not be prepared; no CAD mutation was attempted.",
                "CheckpointWriteFailed",
                ExecutionId: executionId);
        }

        if (!checkpointService.TryTransition(
                executionId,
                preparedCheckpoint.CheckpointId,
                BridgeSyncCheckpointStatus.Applying,
                null,
                out var applyingCheckpoint,
                out checkpointError)
            || applyingCheckpoint is null)
        {
            return new BridgeSyncApplyResult(
                BridgeSyncApplyStatus.Rejected,
                preview.PreviewId,
                packageId,
                AppliedActions(preview),
                false,
                preview.Summary.Conflict,
                preview.Warnings.Select(item => item.Message).ToArray(),
                new[] { checkpointError },
                "The execution checkpoint could not be started; no CAD mutation was attempted.",
                "CheckpointWriteFailed",
                ExecutionId: executionId);
        }

        var steps = new List<(string StepId, BridgeSyncPreviewComponent Component)>();
        foreach (var (plannedStepId, component) in planned)
        {
            if (!journal.TryStartStep(
                    executionId,
                    JournalAction(component.Action)!.Value,
                    component.ComponentId,
                    component.BodyOrdinal,
                    component.OccurrenceName,
                    component.CurrentState + ";placement=" + component.Placement + ";geometry=" + component.Geometry,
                    component.PackageState,
                    now,
                    out var stepId,
                    out var stepError,
                    checkpointId: applyingCheckpoint.CheckpointId,
                    batchId: "batch-1",
                    batchOrdinal: 1,
                    expectedPreStateFingerprint: preview.InventoryFingerprint,
                    expectedPostStateFingerprint: expectedPostFingerprint,
                    stepIdOverride: plannedStepId))
            {
                checkpointService.TryTransition(
                    executionId,
                    applyingCheckpoint.CheckpointId,
                    BridgeSyncCheckpointStatus.Interrupted,
                    "The execution journal step could not be recorded.",
                    out _,
                    out _);
                return new BridgeSyncApplyResult(
                    BridgeSyncApplyStatus.Rejected,
                    preview.PreviewId,
                    packageId,
                    AppliedActions(preview),
                    false,
                    preview.Summary.Conflict,
                    preview.Warnings.Select(item => item.Message).ToArray(),
                    new[] { stepError },
                    "The execution journal step could not be recorded; no CAD mutation was attempted.",
                    "JournalWriteFailed",
                    ExecutionId: executionId);
            }

            steps.Add((stepId, component));
        }

        // Unchanged occurrences are recorded as Skipped NoOp steps and never enter the checkpoint
        // mutation set or trigger a CAD operation.
        foreach (var component in preview.Components.Where(item =>
                     string.Equals(item.Action, nameof(SolidWorksSyncAction.Preserve), StringComparison.Ordinal)))
        {
            if (journal.TryStartStep(
                    executionId,
                    BridgeSyncStepAction.NoOp,
                    component.ComponentId,
                    component.BodyOrdinal,
                    component.OccurrenceName,
                    component.CurrentState + ";placement=" + component.Placement + ";geometry=" + component.Geometry,
                    component.PackageState,
                    now,
                    out var noOpStepId,
                    out _,
                    checkpointId: applyingCheckpoint.CheckpointId,
                    expectedPreStateFingerprint: preview.InventoryFingerprint,
                    expectedPostStateFingerprint: expectedPostFingerprint))
            {
                journal.TryCompleteStep(
                    executionId,
                    noOpStepId,
                    BridgeSyncStepStatus.Skipped,
                    "noop_unchanged",
                    new[] { "Geometry and placement fingerprints match the confirmed state; no CAD operation." },
                    now,
                    out _);
            }
        }

        Func<string, PackageReadResult, SolidWorksImportPlan, SolidWorksPlacementPlan,
            SolidWorksPlacedBoardOccurrence?, string?, SolidWorksAssemblySyncResult> defaultApply =
            (target, read, plan, placement, requestedBoard, previewId) =>
            {
                if (solidWorks is null)
                    throw new InvalidOperationException("SOLIDWORKS is unavailable.");
                var importWatch = System.Diagnostics.Stopwatch.StartNew();
                importMetrics = ImportMissingNativeParts(
                    solidWorks,
                    plan,
                    placement,
                    progress,
                    cacheNotes);
                importMs = importWatch.ElapsedMilliseconds;
                progress?.Invoke(new BridgeSyncApplyProgress(
                    "assembly-changes", null, null, 0, preview.EstimatedMutationCount, "Applying"));
                var syncWatch = System.Diagnostics.Stopwatch.StartNew();
                var syncOutcome = new SolidWorksAssemblySyncService(
                        solidWorks,
                        insertionStrategy: insertionStrategy,
                        occurrenceNaming: occurrenceNaming,
                        partLoadMode: partLoadMode,
                        assemblyOpenMode: assemblyOpenMode)
                    .Sync(
                    target,
                    read,
                    plan,
                    placement,
                    requestedBoard,
                    previewId,
                    excludedDesignators,
                    value => progress?.Invoke(new BridgeSyncApplyProgress(
                        value.Stage, value.ComponentId, value.OccurrenceName,
                        value.Completed, value.Total, value.Message)));
                syncMs = syncWatch.ElapsedMilliseconds;
                return syncOutcome;
            };
        var apply = executor ?? defaultApply;

        SolidWorksAssemblySyncResult syncResult;
        try
        {
            syncResult = apply(path, package, importPlan, placementPlan, board, preview.PreviewId);
        }
        catch (Exception ex)
        {
            var failure = "The synchronization service failed: " + ex.GetType().Name + ": " + ex.Message;
            RecordUncertain(journal, executionId, steps, failure, DateTimeOffset.UtcNow, out _);
            checkpointService.TryTransition(
                executionId,
                applyingCheckpoint.CheckpointId,
                BridgeSyncCheckpointStatus.Interrupted,
                failure,
                out _,
                out _);
            journal.TryFinish(
                executionId,
                BridgeSyncExecutionStatus.Uncertain,
                "cad_mutation_failed",
                failure,
                DateTimeOffset.UtcNow,
                out _);
            return new BridgeSyncApplyResult(
                BridgeSyncApplyStatus.Uncertain,
                preview.PreviewId,
                packageId,
                AppliedActions(preview),
                false,
                preview.Summary.Conflict,
                preview.Warnings.Select(item => item.Message).ToArray(),
                new[] { failure },
                "The preview was accepted but the CAD mutation could not be completed.",
                "CadMutationFailed",
                ExecutionId: executionId);
        }

        var stateAfter = BridgeAssemblyStateStore.TryLoad(statePath, out _);
        var verified = syncResult.Success
                       && string.Equals(stateAfter?.AppliedPreviewId, preview.PreviewId, StringComparison.Ordinal);
        var status = !syncResult.Success
            ? BridgeSyncApplyStatus.Uncertain
            : verified
                ? BridgeSyncApplyStatus.Verified
                : BridgeSyncApplyStatus.Applied;
        var warnings = preview.Warnings
            .Select(item => item.Message)
            .Concat(syncResult.Warnings)
            .Concat(cacheNotes)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var reason = status switch
        {
            BridgeSyncApplyStatus.Verified =>
                "The confirmed preview was applied and verified after save and reopen.",
            BridgeSyncApplyStatus.Applied =>
                "The confirmed preview required no mutation; no new confirmed state was created.",
            _ => "The preview was accepted, but the synchronization result is uncertain: " + syncResult.Status + ".",
        };

        if (!RecordPhaseSteps(
                journal,
                executionId,
                steps,
                syncResult,
                DateTimeOffset.UtcNow,
                out var journalFailure))
        {
            return new BridgeSyncApplyResult(
                BridgeSyncApplyStatus.Uncertain,
                preview.PreviewId,
                packageId,
                AppliedActions(preview),
                false,
                syncResult.Conflicts,
                warnings,
                new[] { journalFailure },
                "The CAD mutation ran, but the execution journal could not record the outcome.",
                "JournalWriteFailed",
                ExecutionId: executionId);
        }

        var checkpointStatus = status == BridgeSyncApplyStatus.Verified
            ? BridgeSyncCheckpointStatus.Completed
            : BridgeSyncCheckpointStatus.Uncertain;
        if (!checkpointService.TryTransition(
                executionId,
                applyingCheckpoint.CheckpointId,
                checkpointStatus,
                reason,
                out _,
                out var checkpointFinishError))
        {
            return new BridgeSyncApplyResult(
                BridgeSyncApplyStatus.Uncertain,
                preview.PreviewId,
                packageId,
                AppliedActions(preview),
                false,
                syncResult.Conflicts,
                warnings,
                new[] { checkpointFinishError },
                "The CAD mutation ran, but the execution checkpoint could not be confirmed.",
                "CheckpointWriteFailed",
                ExecutionId: executionId);
        }

        var finalJournalStatus = status == BridgeSyncApplyStatus.Verified
            ? BridgeSyncExecutionStatus.Verified
            : syncResult.Success
                ? BridgeSyncExecutionStatus.Completed
                : BridgeSyncExecutionStatus.Uncertain;
        if (!journal.TryFinish(
                executionId,
                finalJournalStatus,
                status == BridgeSyncApplyStatus.Verified ? "verified" : syncResult.Status,
                reason,
                DateTimeOffset.UtcNow,
                out var finishError))
        {
            return new BridgeSyncApplyResult(
                BridgeSyncApplyStatus.Uncertain,
                preview.PreviewId,
                packageId,
                AppliedActions(preview),
                false,
                syncResult.Conflicts,
                warnings,
                new[] { finishError },
                "The CAD mutation ran, but the execution journal could not be closed.",
                "JournalWriteFailed",
                ExecutionId: executionId);
        }

        var effectiveOccurrences = BridgeSyncExclusionPlan.EffectiveOccurrences(
            placementPlan.Requests, state, excluded);
        var effectiveNativeParts = effectiveOccurrences
            .Select(item => item.NativePartPath)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var metrics = new BridgeSyncApplyMetrics(
            effectiveOccurrences.Count,
            importPlan.Assets
                .Where(item => effectiveNativeParts.Contains(item.NativePartPath))
                .Select(item => item.AssetPath)
                .Distinct(StringComparer.Ordinal)
                .Count(),
            effectiveNativeParts.Count,
            importMetrics?.Imported ?? 0,
            importMetrics?.CacheRestored ?? 0,
            importMetrics?.CacheMisses ?? 0,
            importMetrics?.MissingNativeParts ?? 0,
            preparationMs,
            importMs,
            syncMs,
            totalWatch.ElapsedMilliseconds,
            syncResult.Metrics);

        return new BridgeSyncApplyResult(
            status,
            preview.PreviewId,
            packageId,
            AppliedActions(preview),
            verified,
            syncResult.Conflicts,
            warnings,
            syncResult.Diagnostics
                .Where(item => item.Severity == SolidWorksDiagnosticSeverity.Error)
                .Select(item => item.Message)
                .ToArray(),
            reason,
            ExecutionId: executionId,
            Metrics: metrics);
    }

    /// <summary>
    /// Imports each STEP asset that has no native SLDPRT yet, using the existing verified import
    /// pipeline. Existing parts are left untouched for the sync/repeat path.
    /// </summary>
    private BridgeNativePartImportMetrics ImportMissingNativeParts(
        ISldWorks solidWorks,
        SolidWorksImportPlan importPlan,
        SolidWorksPlacementPlan placementPlan,
        Action<BridgeSyncApplyProgress>? progress,
        List<string> cacheNotes)
    {
        var neededAssets = placementPlan.Requests
            .Select(item => item.AssetPath)
            .ToHashSet(StringComparer.Ordinal);
        var neededAssetPaths = importPlan.Assets
            .Where(item => neededAssets.Contains(item.AssetPath))
            .GroupBy(item => item.NativePartPath, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToArray();
        var missingAssets = neededAssetPaths
            .Where(item => !File.Exists(item.NativePartPath))
            .Select(item => item.AssetPath)
            .ToHashSet(StringComparer.Ordinal);
        if (missingAssets.Count == 0)
            return new BridgeNativePartImportMetrics(neededAssetPaths.Length, 0, 0, 0, 0);

        // Import one asset per call. A single large Import call accumulates SOLIDWORKS session
        // state across all 100+ STEP files; on AD26/SW2026 the 105th asset then fails SaveAs3
        // even though the same asset imports cleanly on its own. Per-asset calls keep the
        // verified Save/Reopen/cleanup boundary of SolidWorksImportService and avoid carrying
        // that state into the next file.
        var assetPaths = missingAssets.OrderBy(item => item, StringComparer.Ordinal).ToArray();
        var importedAssets = new List<SolidWorksImportedAsset>();
        var bodyParts = new List<ImportedBodyPart>();
        var diagnostics = new List<SolidWorksDiagnostic>();
        var expectedBodies = 0;
        var imported = 0;
        var cacheRestored = 0;
        var cacheMisses = 0;
        for (var index = 0; index < assetPaths.Length; index++)
        {
            var assetPath = assetPaths[index];
            var selected = importPlan.SelectAssets(new[] { assetPath });
            selected = selected with { BoardAsset = null, Snapshot = null };
            expectedBodies += selected.BodyReferences.Count;
            progress?.Invoke(new BridgeSyncApplyProgress(
                "part-import", null, null, index, assetPaths.Length,
                "Importing native parts (" + (index + 1).ToString(CultureInfo.InvariantCulture) + "/" +
                assetPaths.Length.ToString(CultureInfo.InvariantCulture) + ")"));
            var asset = selected.Assets.Single();
            var componentId = selected.BodyReferences.FirstOrDefault()?.ComponentId ?? assetPath;
            if (_geometryCache.TryRestore(
                    componentId,
                    assetPath,
                    asset.FullPath,
                    selected.BodyReferences.Count,
                    asset.NativePartPath,
                    out var cached,
                    out var cacheDiagnostic)
                && cached is not null)
            {
                diagnostics.Add(new SolidWorksDiagnostic(
                    "SW-CACHE-HIT",
                    SolidWorksDiagnosticSeverity.Info,
                    assetPath,
                    cacheDiagnostic));
                importedAssets.Add(cached.Asset);
                bodyParts.AddRange(cached.BodyParts);
                cacheRestored++;
                continue;
            }

            if (!string.IsNullOrWhiteSpace(cacheDiagnostic))
            {
                cacheMisses++;
                cacheNotes.Add("Geometry cache miss for " + assetPath + ": " + cacheDiagnostic);
                diagnostics.Add(new SolidWorksDiagnostic(
                    "SW-CACHE-MISS",
                    SolidWorksDiagnosticSeverity.Info,
                    assetPath,
                    cacheDiagnostic));
            }

            var result = new SolidWorksImportService(solidWorks).Import(selected);
            imported++;
            diagnostics.AddRange(result.Diagnostics);
            importedAssets.AddRange(result.Assets);
            bodyParts.AddRange(result.BodyParts);
            if (result.Assets.Count == 1
                && result.Assets[0].SaveSucceeded
                && result.Assets[0].ReopenSucceeded
                && _geometryCache.Store(
                    componentId,
                    assetPath,
                    asset.FullPath,
                    asset.NativePartPath,
                    selected.BodyReferences.Count,
                    out var cacheStoreDiagnostic) == false)
            {
                diagnostics.Add(new SolidWorksDiagnostic(
                    "SW-CACHE-WRITE",
                    SolidWorksDiagnosticSeverity.Warning,
                    assetPath,
                    cacheStoreDiagnostic));
            }
        }

        var errors = diagnostics
            .Where(item => item.Severity == SolidWorksDiagnosticSeverity.Error)
            .ToArray();
        var failedAssets = importedAssets
            .Where(item => !item.SaveSucceeded || !item.ReopenSucceeded)
            .ToArray();
        var mappedBodies = bodyParts
            .GroupBy(item => item.AssetPath + "\u001f" + item.ComponentId + "\u001f" +
                             item.BodyOrdinal.ToString(CultureInfo.InvariantCulture),
                StringComparer.Ordinal)
            .Count();
        var missingBodies = expectedBodies - mappedBodies;
        if (errors.Length > 0 || failedAssets.Length > 0 || missingBodies > 0)
        {
            var details = errors
                .Select(item => item.Code + " " + item.Path + ": " + item.Message)
                .Concat(failedAssets.Select(item =>
                    "SW-IMP-ASSET " + item.AssetPath + ": save/reopen verification failed."))
                .Concat(missingBodies > 0
                    ? new[] { "SW-IMP-MAPPING " + missingBodies + " body reference(s) were not mapped." }
                    : Array.Empty<string>());
            throw new InvalidOperationException(
                "Native part import failed: " + string.Join("; ", details));
        }

        progress?.Invoke(new BridgeSyncApplyProgress(
            "part-import-completed", null, null, assetPaths.Length, assetPaths.Length,
            "Native parts imported"));
        return new BridgeNativePartImportMetrics(
            neededAssetPaths.Length,
            missingAssets.Count,
            imported,
            cacheRestored,
            cacheMisses);
    }

    /// <summary>
    /// Default preparation gate: a real STEP pipeline, so a metadata-only result can never count as a
    /// successful preparation for the apply path.
    /// </summary>
    private static BridgeGeometryPreparationScheduler CreatePipelineScheduler(
        string packagePath,
        string? journalDirectory)
    {
        var store = new BridgePreparedGeometryArtifactStore(
            string.IsNullOrWhiteSpace(journalDirectory)
                ? null
                : Path.Combine(journalDirectory, "prepared"));
        var pipeline = new StepGeometryPreparationPipeline(
            store,
            resolvePath: path =>
            {
                if (string.IsNullOrWhiteSpace(path))
                    return null;
                if (File.Exists(path))
                    return path;
                var combined = Path.Combine(packagePath, path);
                return File.Exists(combined) ? combined : null;
            });
        return new BridgeGeometryPreparationScheduler(
            2,
            (task, cancellationToken) => pipeline.Prepare(task, cancellationToken));
    }

    private static BridgeSyncStepAction? JournalAction(string action) => action switch
    {
        nameof(SolidWorksSyncAction.Add) => BridgeSyncStepAction.Add,
        nameof(SolidWorksSyncAction.ReplaceGeometry) => BridgeSyncStepAction.Replace,
        nameof(SolidWorksSyncAction.Reactivate) => BridgeSyncStepAction.Transform,
        _ => null,
    };

    private static void RecordUncertain(
        BridgeSyncExecutionJournalService journal,
        string executionId,
        IReadOnlyList<(string StepId, BridgeSyncPreviewComponent Component)> steps,
        string error,
        DateTimeOffset timestamp,
        out string journalError)
    {
        journalError = string.Empty;
        foreach (var (stepId, _) in steps)
        {
            journal.TryCompleteStep(
                executionId,
                stepId,
                BridgeSyncStepStatus.Uncertain,
                error,
                Array.Empty<string>(),
                timestamp,
                out journalError);
        }
    }

    private static bool RecordPhaseSteps(
        BridgeSyncExecutionJournalService journal,
        string executionId,
        IReadOnlyList<(string StepId, BridgeSyncPreviewComponent Component)> steps,
        SolidWorksAssemblySyncResult syncResult,
        DateTimeOffset timestamp,
        out string error)
    {
        var actionStatus = syncResult.Success
            ? BridgeSyncStepStatus.Completed
            : BridgeSyncStepStatus.Uncertain;
        foreach (var (stepId, _) in steps)
        {
            if (!journal.TryCompleteStep(
                    executionId,
                    stepId,
                    actionStatus,
                    syncResult.Success ? null : syncResult.Status,
                    syncResult.Warnings,
                    timestamp,
                    out error))
            {
                return false;
            }
        }

        var saveResult = syncResult.Success
            ? BridgeSyncStepStatus.Completed
            : syncResult.Status is "verification_failed" or "uncertain"
                ? BridgeSyncStepStatus.Completed
                : BridgeSyncStepStatus.Uncertain;
        var reopenResult = syncResult.Success
            ? BridgeSyncStepStatus.Completed
            : syncResult.Status is "verification_failed" or "uncertain"
                ? BridgeSyncStepStatus.Failed
                : BridgeSyncStepStatus.Uncertain;
        var verifyResult = syncResult.Success
            ? BridgeSyncStepStatus.Completed
            : BridgeSyncStepStatus.Failed;
        return TryRecordStep(journal, executionId, BridgeSyncStepAction.Save, saveResult, syncResult, timestamp, out error)
            && TryRecordStep(journal, executionId, BridgeSyncStepAction.Reopen, reopenResult, syncResult, timestamp, out error)
            && TryRecordStep(journal, executionId, BridgeSyncStepAction.Verify, verifyResult, syncResult, timestamp, out error);
    }

    private static bool TryRecordStep(
        BridgeSyncExecutionJournalService journal,
        string executionId,
        BridgeSyncStepAction action,
        BridgeSyncStepStatus result,
        SolidWorksAssemblySyncResult syncResult,
        DateTimeOffset timestamp,
        out string error)
    {
        if (!journal.TryStartStep(
                executionId,
                action,
                null,
                null,
                null,
                null,
                null,
                timestamp,
                out var stepId,
                out error))
        {
            return false;
        }

        return journal.TryCompleteStep(
            executionId,
            stepId,
            result,
            result == BridgeSyncStepStatus.Completed ? null : syncResult.Status,
            syncResult.Warnings,
            timestamp,
            out error);
    }

    private static string Compare(
        BridgeSyncPreviewReport preview,
        BridgeSyncPreviewReport current,
        string? packageId,
        string packageFingerprint,
        BridgeAssemblyState state,
        List<string> blockers,
        string rejectionCode)
    {
        if (!string.Equals(preview.PackageId, packageId, StringComparison.Ordinal)
            || !string.Equals(preview.PackageFingerprint, packageFingerprint, StringComparison.Ordinal))
        {
            rejectionCode = "StalePreview";
            blockers.Add("The package changed after the preview was created.");
        }

        if (!string.Equals(preview.ConfirmedSyncId, state.ConfirmedSyncId, StringComparison.Ordinal)
            || !string.Equals(preview.ConfirmedPackageId, state.ConfirmedPackageId?.ToString("D"), StringComparison.Ordinal))
        {
            rejectionCode = "StalePreview";
            blockers.Add("The confirmed synchronization changed after the preview was created.");
        }

        if (!string.Equals(preview.InventoryFingerprint, current.InventoryFingerprint, StringComparison.Ordinal))
        {
            rejectionCode = "StalePreview";
            blockers.Add("The assembly inventory changed after the preview was created.");
        }

        if (!string.Equals(preview.OwnershipFingerprint, current.OwnershipFingerprint, StringComparison.Ordinal))
        {
            rejectionCode = "StalePreview";
            blockers.Add("The ownership state changed after the preview was created.");
        }

        if (!string.Equals(preview.PlanFingerprint, current.PlanFingerprint, StringComparison.Ordinal))
        {
            rejectionCode = "StalePreview";
            blockers.Add("The current planner output does not match the saved preview.");
        }

        return rejectionCode;
    }

    private static BridgeSyncApplyResult Reject(
        BridgeSyncPreviewReport preview,
        IReadOnlyList<string> blockers,
        string code) =>
        new(
            BridgeSyncApplyStatus.Rejected,
            preview.PreviewId,
            preview.PackageId,
            AppliedActions(preview),
            false,
            preview.Summary.Conflict,
            preview.Warnings.Select(item => item.Message).ToArray(),
            blockers,
            "The preview was rejected before any CAD mutation.",
            code);

    private static string[] AppliedActions(BridgeSyncPreviewReport preview) =>
        preview.Components
            .Select(item => (item.ComponentId ?? "unproven") + "/" +
                            (item.BodyOrdinal?.ToString(CultureInfo.InvariantCulture) ?? "-") +
                            ":" + item.Action +
                            " placement=" + item.Placement +
                            " geometry=" + item.Geometry)
            .ToArray();

    private static string? ResolvePath(string assemblyPath, out string? error)
    {
        error = null;
        try
        {
            var path = Path.GetFullPath(assemblyPath);
            if (!File.Exists(path))
                error = "The bridge assembly is missing: " + path;
            return error is null ? path : null;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            error = "Assembly path is invalid: " + ex.GetType().Name + ".";
            return null;
        }
    }

    private static string Normalize(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path;
        }
    }

    private static bool IsFingerprint(string? value) =>
        value is not null && value.Length == 64 && value.All(item => Uri.IsHexDigit(item));

    private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private static BridgeSyncPreviewComponent ToComponent(ComponentDto dto) =>
        new(
            NullIfEmpty(dto.ComponentId),
            dto.BodyOrdinal,
            dto.Designator ?? string.Empty,
            dto.OccurrenceName ?? string.Empty,
            dto.CurrentState ?? string.Empty,
            dto.PackageState ?? string.Empty,
            dto.Ownership ?? string.Empty,
            dto.Action ?? string.Empty,
            dto.Placement ?? string.Empty,
            dto.Geometry ?? string.Empty,
            dto.WillChangeAssembly,
            (dto.Reasons ?? Array.Empty<string>()).Where(item => !string.IsNullOrWhiteSpace(item)).ToArray());

    private static BridgeSyncDiagnosticMessage ToDiagnostic(DiagnosticDto dto) =>
        new(
            dto.Code ?? string.Empty,
            dto.Severity ?? string.Empty,
            dto.Message ?? string.Empty,
            NullIfEmpty(dto.Subject));

    private static BridgeSyncPreviewInventoryEntry ToInventory(InventoryDto dto) =>
        new(
            dto.OccurrenceName ?? string.Empty,
            dto.NativePartFileName ?? string.Empty,
            (dto.Transform ?? Array.Empty<double>()).ToArray(),
            dto.IsFixed);

    private static BridgeSyncPreviewOwnershipEntry ToOwnership(OwnershipDto dto) =>
        new(
            NullIfEmpty(dto.ComponentId) ?? string.Empty,
            dto.BodyOrdinal,
            dto.Designator ?? string.Empty,
            dto.OccurrenceName ?? string.Empty,
            dto.NativePartFileName ?? string.Empty,
            (dto.Transform ?? Array.Empty<double>()).ToArray(),
            dto.Status ?? string.Empty);

    private sealed class PreviewDto
    {
        [JsonPropertyName("schema")]
        public string? Schema { get; set; }

        [JsonPropertyName("schemaVersion")]
        public string? SchemaVersion { get; set; }

        [JsonPropertyName("plannerVersion")]
        public string? PlannerVersion { get; set; }

        [JsonPropertyName("previewId")]
        public string? PreviewId { get; set; }

        [JsonPropertyName("timestampUtc")]
        public string? TimestampUtc { get; set; }

        [JsonPropertyName("assemblyPath")]
        public string? AssemblyPath { get; set; }

        [JsonPropertyName("packagePath")]
        public string? PackagePath { get; set; }

        [JsonPropertyName("packageId")]
        public string? PackageId { get; set; }

        [JsonPropertyName("confirmedSyncId")]
        public string? ConfirmedSyncId { get; set; }

        [JsonPropertyName("confirmedPackageId")]
        public string? ConfirmedPackageId { get; set; }

        [JsonPropertyName("inventoryVerified")]
        public bool InventoryVerified { get; set; }

        [JsonPropertyName("inventoryStatus")]
        public string? InventoryStatus { get; set; }

        [JsonPropertyName("canApply")]
        public bool CanApply { get; set; }

        [JsonPropertyName("reason")]
        public string? Reason { get; set; }

        [JsonPropertyName("packageFingerprint")]
        public string? PackageFingerprint { get; set; }

        [JsonPropertyName("inventoryFingerprint")]
        public string? InventoryFingerprint { get; set; }

        [JsonPropertyName("ownershipFingerprint")]
        public string? OwnershipFingerprint { get; set; }

        [JsonPropertyName("planFingerprint")]
        public string? PlanFingerprint { get; set; }

        [JsonPropertyName("components")]
        public ComponentDto[]? Components { get; set; }

        [JsonPropertyName("summary")]
        public SummaryDto? Summary { get; set; }

        [JsonPropertyName("blockingReasons")]
        public DiagnosticDto[]? BlockingReasons { get; set; }

        [JsonPropertyName("warnings")]
        public DiagnosticDto[]? Warnings { get; set; }

        [JsonPropertyName("inventory")]
        public InventoryDto[]? Inventory { get; set; }

        [JsonPropertyName("ownership")]
        public OwnershipDto[]? Ownership { get; set; }
    }

    private sealed class ComponentDto
    {
        [JsonPropertyName("componentId")]
        public string? ComponentId { get; set; }

        [JsonPropertyName("bodyOrdinal")]
        public int? BodyOrdinal { get; set; }

        [JsonPropertyName("designator")]
        public string? Designator { get; set; }

        [JsonPropertyName("occurrenceName")]
        public string? OccurrenceName { get; set; }

        [JsonPropertyName("currentState")]
        public string? CurrentState { get; set; }

        [JsonPropertyName("packageState")]
        public string? PackageState { get; set; }

        [JsonPropertyName("ownership")]
        public string? Ownership { get; set; }

        [JsonPropertyName("action")]
        public string? Action { get; set; }

        [JsonPropertyName("placement")]
        public string? Placement { get; set; }

        [JsonPropertyName("geometry")]
        public string? Geometry { get; set; }

        [JsonPropertyName("willChangeAssembly")]
        public bool WillChangeAssembly { get; set; }

        [JsonPropertyName("reasons")]
        public string[]? Reasons { get; set; }
    }

    private sealed class SummaryDto
    {
        [JsonPropertyName("preserve")]
        public int Preserve { get; set; }

        [JsonPropertyName("reactivate")]
        public int Reactivate { get; set; }

        [JsonPropertyName("replaceGeometry")]
        public int ReplaceGeometry { get; set; }

        [JsonPropertyName("add")]
        public int Add { get; set; }

        [JsonPropertyName("markStale")]
        public int MarkStale { get; set; }

        [JsonPropertyName("conflict")]
        public int Conflict { get; set; }

        [JsonPropertyName("unresolvedIdentity")]
        public int UnresolvedIdentity { get; set; }
    }

    private sealed class DiagnosticDto
    {
        [JsonPropertyName("code")]
        public string? Code { get; set; }

        [JsonPropertyName("severity")]
        public string? Severity { get; set; }

        [JsonPropertyName("message")]
        public string? Message { get; set; }

        [JsonPropertyName("subject")]
        public string? Subject { get; set; }
    }

    private sealed class InventoryDto
    {
        [JsonPropertyName("occurrenceName")]
        public string? OccurrenceName { get; set; }

        [JsonPropertyName("nativePartFileName")]
        public string? NativePartFileName { get; set; }

        [JsonPropertyName("transform")]
        public double[]? Transform { get; set; }

        [JsonPropertyName("isFixed")]
        public bool IsFixed { get; set; }
    }

    private sealed class OwnershipDto
    {
        [JsonPropertyName("componentId")]
        public string? ComponentId { get; set; }

        [JsonPropertyName("bodyOrdinal")]
        public int? BodyOrdinal { get; set; }

        [JsonPropertyName("designator")]
        public string? Designator { get; set; }

        [JsonPropertyName("occurrenceName")]
        public string? OccurrenceName { get; set; }

        [JsonPropertyName("nativePartFileName")]
        public string? NativePartFileName { get; set; }

        [JsonPropertyName("transform")]
        public double[]? Transform { get; set; }

        [JsonPropertyName("status")]
        public string? Status { get; set; }
    }
}

