using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using EcadMcadBridge.Core.Packaging;
using EcadMcadBridge.Core.Placement;
using EcadMcadBridge.SolidWorks.Importing;
using EcadMcadBridge.SolidWorks.Placement;
using SolidWorks.Interop.sldworks;

namespace EcadMcadBridge.SolidWorks.Assemblies;

/// <summary>Outcome of reconciling a saved preview against the live assembly after an uncertain apply.</summary>
public enum BridgeSyncReconciliationStatus
{
    VerifiedApplied,
    NotApplied,
    PartiallyApplied,
    Conflict,
    Unverifiable,
}

/// <summary>Outcome of an explicit operator resolution of a reconciled preview.</summary>
public sealed record BridgeSyncResolutionResult(
    bool Success,
    string Status,
    string PreviewId,
    string? PackageId,
    string? RejectionCode,
    IReadOnlyList<string> Blockers,
    string Reason);

/// <summary>Operator-facing reconciliation of an apply that ended uncertain or was interrupted.</summary>
public sealed record BridgeSyncReconciliationResult(
    BridgeSyncReconciliationStatus Status,
    string PreviewId,
    string? PackageId,
    string PackageFingerprint,
    string InventoryFingerprint,
    string OwnershipFingerprint,
    string PlanFingerprint,
    BridgeSyncInventory ExpectedInventory,
    BridgeSyncInventory? ActualInventory,
    IReadOnlyList<BridgeSyncChange> Changes,
    IReadOnlyList<string> Blockers,
    IReadOnlyList<string> Warnings,
    string Reason,
    string? LastCompletedStep = null,
    string? FirstUncertainStep = null,
    string? ExecutionJournalStatus = null,
    bool ExecutionJournalConsistent = false,
    IReadOnlyList<string>? RecoveryEvidence = null,
    string? LastVerifiedCheckpoint = null,
    string? CurrentCheckpoint = null,
    int CompletedBatchCount = 0,
    int RemainingBatchCount = 0,
    bool CheckpointChainConsistent = false,
    bool ResumeAllowed = false,
    IReadOnlyList<string>? ResumeBlockers = null,
    string ResolutionAction = "none");

/// <summary>
/// Read-only reconciliation of a saved preview against the live assembly after an uncertain or
/// interrupted apply. Classification is strict: an undetermined state is reported as
/// <see cref="BridgeSyncReconciliationStatus.Unverifiable"/> and never upgraded to success implicitly.
/// </summary>
public sealed class BridgeSyncReconciliationService
{
    private static readonly JsonSerializerOptions ReadOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = false,
    };

    public BridgeSyncReconciliationResult Reconcile(
        BridgeAssemblyState state,
        BridgeSyncPreviewReport preview,
        IReadOnlyList<SolidWorksAssemblyComponentSnapshot>? actualComponents,
        string? baselineError,
        PackageReadResult package,
        SolidWorksImportPlan importPlan,
        SolidWorksPlacementPlan placementPlan,
        SolidWorksPlacedBoardOccurrence? board,
        IReadOnlyList<string>? inspectionWarnings,
        BridgeSyncExecutionJournalEntry? journal = null,
        IReadOnlyList<BridgeSyncCheckpoint>? checkpoints = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(preview);
        ArgumentNullException.ThrowIfNull(package);

        var blockers = new List<string>(preview.BlockingReasons.Select(item => item.Message));
        var warnings = new List<string>(preview.Warnings.Select(item => item.Message));
        var packageId = package.IsSuccess ? package.Manifest?.PackageId.ToString("D") : null;
        var packageFingerprint = BridgeSyncPreviewFingerprints.Package(package);
        var inventoryFingerprint = BridgeSyncPreviewFingerprints.Inventory(actualComponents);
        var ownershipFingerprint = state is null
            ? string.Empty
            : BridgeSyncPreviewFingerprints.Ownership(state);

        BridgeSyncReconciliationStatus status;
        string reason;
        if (blockers.Count > 0)
        {
            status = BridgeSyncReconciliationStatus.Conflict;
            reason = blockers[0];
        }
        else if (actualComponents is null || !string.IsNullOrWhiteSpace(baselineError))
        {
            status = BridgeSyncReconciliationStatus.Unverifiable;
            reason = string.IsNullOrWhiteSpace(baselineError)
                ? "The live assembly inventory is unavailable; reconciliation cannot classify the apply."
                : baselineError;
        }
        else if (!preview.CanApply)
        {
            status = BridgeSyncReconciliationStatus.Conflict;
            reason = "The saved preview is not applicable: " + preview.Reason;
        }
        else if (!string.Equals(preview.PackageId, packageId, StringComparison.Ordinal)
            || !string.Equals(preview.PackageFingerprint, packageFingerprint, StringComparison.Ordinal))
        {
            status = BridgeSyncReconciliationStatus.Conflict;
            reason = "The package changed after the preview was created.";
        }
        else if (!string.Equals(preview.OwnershipFingerprint, ownershipFingerprint, StringComparison.Ordinal))
        {
            status = BridgeSyncReconciliationStatus.Conflict;
            reason = "The ownership state changed after the preview was created; the side-car no longer matches the preview.";
        }
        else
        {
            var classification = Classify(state!, preview, actualComponents, placementPlan, board);
            status = classification.Status;
            reason = classification.Reason;
        }

        BridgeSyncInventory expected;
        BridgeSyncInventory? actual;
        IReadOnlyList<BridgeSyncChange> changes;
        if (actualComponents is null)
        {
            expected = new BridgeSyncInventory(Array.Empty<BridgeAssemblyEntity>(), null);
            actual = null;
            changes = Array.Empty<BridgeSyncChange>();
        }
        else
        {
            expected = BuildExpectedInventory(placementPlan, board);
            actual = BuildActualInventory(state!, actualComponents);
            changes = BridgeSyncChangeDetector.Detect(BridgeSyncInventory.Of(state!), actual);
        }

        var lastCompleted = journal?.Steps
            .Where(item => item.Result == BridgeSyncStepStatus.Completed)
            .OrderBy(item => item.Ordinal)
            .LastOrDefault();
        var firstUncertain = journal?.Steps
            .Where(item => item.Result is BridgeSyncStepStatus.Started or BridgeSyncStepStatus.Uncertain)
            .OrderBy(item => item.Ordinal)
            .FirstOrDefault();
        var journalConsistent = journal is not null
            && string.Equals(journal.PreviewId, preview.PreviewId, StringComparison.Ordinal)
            && string.Equals(journal.PackageId, packageId, StringComparison.Ordinal);
        if (journal is not null && !journalConsistent)
        {
            status = BridgeSyncReconciliationStatus.Conflict;
            reason = "The execution journal does not match the saved preview or package.";
        }
        else if (journal is not null
                 && journal.Status == BridgeSyncExecutionStatus.Verified
                 && status != BridgeSyncReconciliationStatus.VerifiedApplied)
        {
            status = BridgeSyncReconciliationStatus.Conflict;
            reason = "The execution journal claims a verified apply, but the live inventory does not match.";
        }

        var evidence = new List<string>();
        evidence.Add("LastCompletedStep=" + DescribeStep(lastCompleted));
        evidence.Add("FirstUncertainStep=" + DescribeStep(firstUncertain));
        evidence.Add("ExecutionJournalStatus=" + (journal?.Status.ToString() ?? "none"));
        evidence.Add("ExecutionJournalConsistent=" + journalConsistent);
        if (journal is null)
            evidence.Add("No execution journal was supplied; the journal cannot strengthen the classification.");
        else if (firstUncertain is not null)
            evidence.Add("The first unresolved step is not treated as completed.");

        var checkpointEvidence = EvaluateCheckpoints(checkpoints, actualComponents, inventoryFingerprint);
        if (checkpointEvidence.Conflict)
        {
            status = BridgeSyncReconciliationStatus.Conflict;
            reason = checkpointEvidence.Reason;
        }

        return new BridgeSyncReconciliationResult(
            status,
            preview.PreviewId,
            packageId,
            packageFingerprint,
            inventoryFingerprint,
            ownershipFingerprint,
            preview.PlanFingerprint,
            expected,
            actual,
            changes,
            blockers,
            warnings,
            reason,
            DescribeStep(lastCompleted),
            DescribeStep(firstUncertain),
            journal?.Status.ToString(),
            journalConsistent,
            evidence,
            checkpointEvidence.LastVerified,
            checkpointEvidence.Current,
            checkpointEvidence.CompletedBatches,
            checkpointEvidence.RemainingBatches,
            checkpointEvidence.Consistent,
            checkpointEvidence.ResumeAllowed,
            checkpointEvidence.ResumeBlockers);
    }

    private static (
        bool Conflict,
        string Reason,
        string? LastVerified,
        string? Current,
        int CompletedBatches,
        int RemainingBatches,
        bool Consistent,
        bool ResumeAllowed,
        IReadOnlyList<string> ResumeBlockers) EvaluateCheckpoints(
        IReadOnlyList<BridgeSyncCheckpoint>? checkpoints,
        IReadOnlyList<SolidWorksAssemblyComponentSnapshot>? actualComponents,
        string liveFingerprint)
    {
        var blockers = new List<string>();
        if (checkpoints is null || checkpoints.Count == 0)
        {
            return (false, string.Empty, null, null, 0, 0, false, false,
                new[] { "No checkpoints are available." });
        }

        var ordered = checkpoints.OrderBy(item => item.Ordinal).ToArray();
        var consistent = true;
        for (var i = 1; i < ordered.Length; i++)
        {
            if (ordered[i].Ordinal <= ordered[i - 1].Ordinal
                || !string.Equals(
                    ordered[i].PreviousCheckpointId,
                    ordered[i - 1].CheckpointId,
                    StringComparison.Ordinal))
            {
                consistent = false;
                blockers.Add("The checkpoint chain is not monotonic.");
                break;
            }
        }

        var lastVerified = ordered
            .Where(item => item.Status == BridgeSyncCheckpointStatus.Completed)
            .LastOrDefault();
        var current = ordered[^1];
        var completedBatches = ordered.Count(item => item.Status == BridgeSyncCheckpointStatus.Completed);
        var remainingBatches = lastVerified?.RemainingStepIds.Count ?? 0;
        var conflict = false;
        var reason = string.Empty;
        if (lastVerified is not null
            && !string.Equals(lastVerified.AssemblyInventoryFingerprint, liveFingerprint, StringComparison.Ordinal)
            && actualComponents is not null)
        {
            conflict = true;
            reason = "The live inventory does not match the last verified checkpoint.";
        }

        if (lastVerified is null)
            blockers.Add("No verified checkpoint is available to resume from.");
        if (current.Status is BridgeSyncCheckpointStatus.Uncertain or BridgeSyncCheckpointStatus.Interrupted)
            blockers.Add("The current checkpoint is " + current.Status + "; resume is refused.");
        if (actualComponents is null)
            blockers.Add("Live inventory is unavailable; resume is refused.");

        var resumeAllowed = consistent && conflict == false && blockers.Count == 0;
        return (conflict, reason, lastVerified?.CheckpointId, current.CheckpointId,
            completedBatches, remainingBatches, consistent, resumeAllowed, blockers);
    }

    private static string? DescribeStep(BridgeSyncExecutionStep? step) =>
        step is null ? null : step.Ordinal.ToString(CultureInfo.InvariantCulture) + ":" + step.Action;

    public BridgeSyncResolutionResult ConfirmApplied(
        BridgeAssemblyState state,
        string statePath,
        BridgeSyncPreviewReport preview,
        BridgeSyncReconciliationResult reconciliation,
        PackageReadResult package,
        DateTimeOffset timestamp,
        Action<string, BridgeAssemblyState>? writeState = null)
    {
        var gate = Gate(state, preview, reconciliation, writeState);
        if (gate is not null)
            return gate;
        if (reconciliation.Status != BridgeSyncReconciliationStatus.VerifiedApplied)
        {
            return Reject(
                preview,
                "NotVerifiedApplied",
                "Only a verified-applied reconciliation can be confirmed; the status is " +
                reconciliation.Status + ".");
        }

        var packageId = package.IsSuccess ? package.Manifest?.PackageId : null;
        var before = BridgeSyncInventory.Of(state);
        var after = reconciliation.ActualInventory ?? before;
        var entry = BridgeSyncHistory.Create(
            packageId,
            state.ConfirmedSyncId,
            before,
            reconciliation.Changes,
            timestamp) with
        {
            Status = BridgeSyncStatus.Verified,
            ResultStatus = "reconciled_applied",
            Verified = true,
            After = after,
            Reason = reconciliation.Reason,
        };
        var closed = CloseActive(state, "The unfinished attempt was resolved by reconciliation.");
        var updated = closed with
        {
            History = BridgeSyncHistory.Replace(closed.History, entry),
            ActiveSyncId = null,
            ConfirmedSyncId = entry.SyncId,
            ConfirmedPackageId = packageId ?? state.ConfirmedPackageId,
            AppliedPreviewId = preview.PreviewId,
            ReconciliationStatus = BridgeSyncReconciliationStatus.VerifiedApplied,
            ResolvedPreviewId = preview.PreviewId,
            ResolutionAction = "confirmed_applied",
            ResolvedAtUtc = BridgeSyncHistory.FormatTimestamp(timestamp),
            ActualInventoryFingerprint = reconciliation.InventoryFingerprint,
            ReconciliationReason = reconciliation.Reason,
        };
        return Persist(
            preview,
            updated,
            statePath,
            reconciliation,
            "ConfirmedApplied",
            "The verified apply was recorded as confirmed.",
            writeState);
    }

    public BridgeSyncResolutionResult ConfirmNotApplied(
        BridgeAssemblyState state,
        string statePath,
        BridgeSyncPreviewReport preview,
        BridgeSyncReconciliationResult reconciliation,
        PackageReadResult package,
        DateTimeOffset timestamp,
        Action<string, BridgeAssemblyState>? writeState = null)
    {
        var gate = Gate(state, preview, reconciliation, writeState);
        if (gate is not null)
            return gate;
        if (reconciliation.Status != BridgeSyncReconciliationStatus.NotApplied)
        {
            return Reject(
                preview,
                "NotNotApplied",
                "Only a not-applied reconciliation can be closed; the status is " +
                reconciliation.Status + ".");
        }

        var packageId = package.IsSuccess ? package.Manifest?.PackageId : null;
        var before = BridgeSyncInventory.Of(state);
        var entry = BridgeSyncHistory.Create(
            packageId,
            state.ConfirmedSyncId,
            before,
            reconciliation.Changes,
            timestamp) with
        {
            Status = BridgeSyncStatus.Rejected,
            ResultStatus = "reconciled_not_applied",
            Verified = false,
            After = before,
            Reason = reconciliation.Reason,
        };
        var closed = CloseActive(state, "The unfinished attempt was closed as not applied.");
        var updated = closed with
        {
            History = BridgeSyncHistory.Replace(closed.History, entry),
            ActiveSyncId = null,
            ReconciliationStatus = BridgeSyncReconciliationStatus.NotApplied,
            ResolvedPreviewId = preview.PreviewId,
            ResolutionAction = "confirmed_not_applied",
            ResolvedAtUtc = BridgeSyncHistory.FormatTimestamp(timestamp),
            ActualInventoryFingerprint = reconciliation.InventoryFingerprint,
            ReconciliationReason = reconciliation.Reason,
        };
        return Persist(
            preview,
            updated,
            statePath,
            reconciliation,
            "ConfirmedNotApplied",
            "The not-applied attempt was closed without changing confirmed state.",
            writeState);
    }

    private static BridgeSyncResolutionResult? Gate(
        BridgeAssemblyState state,
        BridgeSyncPreviewReport preview,
        BridgeSyncReconciliationResult reconciliation,
        Action<string, BridgeAssemblyState>? writeState)
    {
        if (!string.Equals(preview.PreviewId, reconciliation.PreviewId, StringComparison.Ordinal))
        {
            return Reject(preview, "PreviewMismatch", "The reconciliation does not belong to the saved preview.");
        }

        if (string.Equals(state.ResolvedPreviewId, preview.PreviewId, StringComparison.Ordinal))
        {
            return Reject(preview, "AlreadyResolved", "This preview has already been resolved.");
        }

        return null;
    }

    private static BridgeAssemblyState CloseActive(BridgeAssemblyState state, string reason)
    {
        if (string.IsNullOrWhiteSpace(state.ActiveSyncId))
            return state with { ActiveSyncId = null };

        var active = state.History.FirstOrDefault(item =>
            string.Equals(item.SyncId, state.ActiveSyncId, StringComparison.Ordinal));
        if (active is null)
            return state with { ActiveSyncId = null };
        if (active.Status == BridgeSyncStatus.Verified)
            return state with { ActiveSyncId = null };

        var closed = active with
        {
            Status = BridgeSyncStatus.Rejected,
            ResultStatus = "reconciled_closed",
            Reason = reason,
        };
        return state with
        {
            History = BridgeSyncHistory.Replace(state.History, closed),
            ActiveSyncId = null,
        };
    }

    private static BridgeSyncResolutionResult Persist(
        BridgeSyncPreviewReport preview,
        BridgeAssemblyState state,
        string statePath,
        BridgeSyncReconciliationResult reconciliation,
        string status,
        string reason,
        Action<string, BridgeAssemblyState>? writeState)
    {
        var write = writeState ?? BridgeAssemblyStateStore.Write;
        try
        {
            write(statePath, state);
        }
        catch (Exception ex) when (ex is IOException
                                       or UnauthorizedAccessException
                                       or System.Security.SecurityException
                                       or ArgumentException
                                       or NotSupportedException
                                       or PathTooLongException)
        {
            return new BridgeSyncResolutionResult(
                false,
                "Rejected",
                preview.PreviewId,
                reconciliation.PackageId,
                "StateWriteFailed",
                new[] { "The side-car could not be written: " + ex.GetType().Name + "." },
                "The confirmation was not recorded.");
        }

        return new BridgeSyncResolutionResult(
            true,
            status,
            preview.PreviewId,
            reconciliation.PackageId,
            null,
            Array.Empty<string>(),
            reason);
    }

    private static BridgeSyncResolutionResult Reject(
        BridgeSyncPreviewReport preview,
        string code,
        string reason) =>
        new(
            false,
            "Rejected",
            preview.PreviewId,
            preview.PackageId,
            code,
            new[] { reason },
            reason);

    private static (BridgeSyncReconciliationStatus Status, string Reason) Classify(
        BridgeAssemblyState state,
        BridgeSyncPreviewReport preview,
        IReadOnlyList<SolidWorksAssemblyComponentSnapshot> actual,
        SolidWorksPlacementPlan placementPlan,
        SolidWorksPlacedBoardOccurrence? board)
    {
        var expected = BuildExpectedInventory(placementPlan, board);
        var expectedNames = new HashSet<string>(
            expected.Entities.Select(item => item.OccurrenceName),
            StringComparer.Ordinal);
        var stateNames = new HashSet<string>(
            state.Entities.Select(item => item.OccurrenceName),
            StringComparer.Ordinal);
        var previewNames = new HashSet<string>(
            preview.Components.Select(item => item.OccurrenceName),
            StringComparer.Ordinal);
        var actualNames = new HashSet<string>(
            actual.Select(item => item.OccurrenceName),
            StringComparer.Ordinal);

        foreach (var entity in state.Entities)
        {
            if (!actualNames.Contains(entity.OccurrenceName))
            {
                return (BridgeSyncReconciliationStatus.Conflict,
                    "The recorded occurrence " + entity.OccurrenceName + " is missing from the live assembly.");
            }
        }

        foreach (var component in actual)
        {
            if (stateNames.Contains(component.OccurrenceName)
                || expectedNames.Contains(component.OccurrenceName)
                || previewNames.Contains(component.OccurrenceName))
            {
                continue;
            }

            var bridgeOwned = component.OccurrenceName.StartsWith("BRIDGE-", StringComparison.Ordinal)
                || string.Equals(
                    component.OccurrenceName,
                    SolidWorksPlacedAssemblyService.BoardOccurrenceName,
                    StringComparison.Ordinal);
            if (bridgeOwned)
            {
                return (BridgeSyncReconciliationStatus.Conflict,
                    "The assembly contains an unrecorded bridge-owned occurrence " +
                    component.OccurrenceName + ".");
            }

            return (BridgeSyncReconciliationStatus.Conflict,
                "The assembly contains an occurrence whose Bridge ownership is not proven: " +
                component.OccurrenceName + ".");
        }

        var changeComponents = preview.Components
            .Where(item =>
                string.Equals(item.Action, nameof(SolidWorksSyncAction.Add), StringComparison.Ordinal)
                || string.Equals(item.Action, nameof(SolidWorksSyncAction.ReplaceGeometry), StringComparison.Ordinal)
                || string.Equals(item.Action, nameof(SolidWorksSyncAction.Reactivate), StringComparison.Ordinal))
            .ToArray();
        if (changeComponents.Length == 0)
        {
            return (BridgeSyncReconciliationStatus.NotApplied,
                "The saved preview required no change and the assembly is unchanged.");
        }

        var reflected = changeComponents.Count(item =>
            ComponentIsReflected(item, state, actual, placementPlan));
        if (reflected == changeComponents.Length)
        {
            return (BridgeSyncReconciliationStatus.VerifiedApplied,
                "The live assembly matches the expected post-apply inventory.");
        }

        if (reflected == 0)
        {
            return (BridgeSyncReconciliationStatus.NotApplied,
                "The live assembly matches the saved confirmed inventory.");
        }

        return (BridgeSyncReconciliationStatus.PartiallyApplied,
            "Only " + reflected.ToString(CultureInfo.InvariantCulture) + " of " +
            changeComponents.Length.ToString(CultureInfo.InvariantCulture) +
            " preview actions are reflected in the live assembly.");
    }

    private static bool ComponentIsReflected(
        BridgeSyncPreviewComponent component,
        BridgeAssemblyState state,
        IReadOnlyList<SolidWorksAssemblyComponentSnapshot> actual,
        SolidWorksPlacementPlan placementPlan)
    {
        if (component.ComponentId is null || component.BodyOrdinal is null)
            return false;

        var request = placementPlan.Requests.FirstOrDefault(item =>
            string.Equals(item.ComponentId, component.ComponentId, StringComparison.Ordinal)
            && item.BodyOrdinal == component.BodyOrdinal);
        if (request is null)
            return false;

        var snapshot = actual.FirstOrDefault(item =>
            string.Equals(item.OccurrenceName, component.OccurrenceName, StringComparison.Ordinal));
        if (snapshot is null)
            return false;

        if (string.Equals(component.Action, nameof(SolidWorksSyncAction.Add), StringComparison.Ordinal))
        {
            return string.Equals(
                snapshot.NativePartFileName,
                Path.GetFileName(request.NativePartPath),
                StringComparison.OrdinalIgnoreCase);
        }

        if (string.Equals(component.Action, nameof(SolidWorksSyncAction.ReplaceGeometry), StringComparison.Ordinal))
        {
            return string.Equals(
                snapshot.NativePartFileName,
                Path.GetFileName(request.NativePartPath),
                StringComparison.OrdinalIgnoreCase);
        }

        if (string.Equals(component.Action, nameof(SolidWorksSyncAction.Reactivate), StringComparison.Ordinal))
        {
            var entity = state.Entities.FirstOrDefault(item =>
                string.Equals(item.ComponentId, component.ComponentId, StringComparison.Ordinal)
                && item.BodyOrdinal == component.BodyOrdinal);
            return entity is not null
                && string.Equals(
                    snapshot.NativePartFileName,
                    entity.NativePartFileName,
                    StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }

    private static BridgeSyncInventory BuildExpectedInventory(
        SolidWorksPlacementPlan placementPlan,
        SolidWorksPlacedBoardOccurrence? board) =>
        BridgeSyncInventory.OfRequests(
            placementPlan.Requests
                .Select(request => new SolidWorksPlacedOccurrence(
                    request.ComponentId,
                    request.Designator,
                    request.BodyOrdinal,
                    request.NativePartPath,
                    request.Transform))
                .ToArray(),
            board,
            SolidWorksPlacedAssemblyService.BoardOccurrenceName);

    private static BridgeSyncInventory BuildActualInventory(
        BridgeAssemblyState state,
        IReadOnlyList<SolidWorksAssemblyComponentSnapshot> actual)
    {
        var byName = new Dictionary<string, BridgeAssemblyEntity>(StringComparer.Ordinal);
        foreach (var entity in state.Entities)
            byName[entity.OccurrenceName] = entity;

        var entities = new List<BridgeAssemblyEntity>();
        foreach (var component in actual)
        {
            if (!byName.TryGetValue(component.OccurrenceName, out var entity))
                continue;
            entities.Add(entity with { Status = BridgeAssemblyEntityStatus.Active });
        }

        return new BridgeSyncInventory(
            entities,
            state.Board is null
                ? null
                : new BridgeAssemblyBoardEntity(
                    state.Board.OccurrenceName,
                    state.Board.NativePartFileName,
                    state.Board.AppliedTransform));
    }
}
