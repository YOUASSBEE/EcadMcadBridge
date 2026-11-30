using System.Globalization;
using System.Text.Json;

namespace EcadMcadBridge.SolidWorks.Assemblies;

/// <summary>Kind of one operation in a change set.</summary>
public enum BridgeChangeSetOperationType
{
    ReplaceOccurrence,
    AddOccurrence,
    RemoveOccurrence,
    KeepUnchanged,
}

/// <summary>Execution status of one change-set operation.</summary>
public enum BridgeChangeSetOperationStatus
{
    Pending,
    Applied,
    Verified,
    Failed,
    Skipped,
}

/// <summary>
/// One explicitly identified change-set operation. Identity is ComponentId + BodyOrdinal; the
/// occurrence name is only a locator confirmed by the baseline and is never used instead of identity.
/// </summary>
public sealed record BridgeChangeSetOperation(
    string OperationId,
    BridgeChangeSetOperationType Type,
    string ComponentId,
    int BodyOrdinal,
    string? PreviousPartPath,
    string? NewArtifactId,
    string? NewPartPath,
    string? PreviousGeometryFingerprint,
    string? ExpectedGeometryFingerprint,
    string? ExpectedTransform,
    bool ExpectedSuppressed = false,
    BridgeChangeSetOperationStatus Status = BridgeChangeSetOperationStatus.Pending,
    string? OccurrenceName = null);

/// <summary>Journal states of a change-set execution.</summary>
public enum BridgeChangeSetJournalState
{
    PreflightCompleted,
    PreparationCompleted,
    MutationStarted,
    OperationApplied,
    OperationVerified,
    AssemblySaved,
    Reopened,
    FinalVerified,
    RecoveryRequired,
}

/// <summary>One journal entry of a change-set execution.</summary>
public sealed record BridgeChangeSetJournalEntry(
    BridgeChangeSetJournalState State,
    string? OperationId,
    string Detail,
    string TimestampUtc);

/// <summary>
/// Append-only change-set journal. The journal is advisory: recovery always reconciles the live
/// assembly first and never replays a mutation because the journal says so. A missing or stale journal
/// cannot corrupt the assembly; at most it makes the next run inspect the live state.
/// </summary>
public sealed class BridgeChangeSetJournal
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    private readonly List<BridgeChangeSetJournalEntry> _entries;

    public BridgeChangeSetJournal(string? path = null, IEnumerable<BridgeChangeSetJournalEntry>? entries = null)
    {
        Path = path;
        _entries = entries is null ? new List<BridgeChangeSetJournalEntry>() : new List<BridgeChangeSetJournalEntry>(entries);
    }

    public string? Path { get; }

    public IReadOnlyList<BridgeChangeSetJournalEntry> Entries => _entries;

    public void Append(BridgeChangeSetJournalState state, string? operationId, string detail)
    {
        var entry = new BridgeChangeSetJournalEntry(
            state, operationId, detail, BridgeSyncHistory.FormatTimestamp(DateTimeOffset.UtcNow));
        _entries.Add(entry);
        if (string.IsNullOrWhiteSpace(Path))
            return;
        try
        {
            var directory = System.IO.Path.GetDirectoryName(Path);
            if (!string.IsNullOrWhiteSpace(directory))
                Directory.CreateDirectory(directory);
            File.AppendAllText(Path, JsonSerializer.Serialize(entry, Options) + Environment.NewLine);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                                       or NotSupportedException or System.Security.SecurityException)
        {
            // The journal is advisory; a write failure never blocks or rolls back CAD work.
        }
    }

    /// <summary>Loads a journal written by <see cref="Append"/>; a damaged line is ignored.</summary>
    public static BridgeChangeSetJournal Load(string path)
    {
        if (!File.Exists(path))
            return new BridgeChangeSetJournal(path);
        var entries = new List<BridgeChangeSetJournalEntry>();
        try
        {
            foreach (var line in File.ReadLines(path))
            {
                if (string.IsNullOrWhiteSpace(line))
                    continue;
                try
                {
                    var entry = JsonSerializer.Deserialize<BridgeChangeSetJournalEntry>(line, Options);
                    if (entry is not null)
                        entries.Add(entry);
                }
                catch (JsonException)
                {
                    // A truncated last line after an interruption is ignored.
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                                       or NotSupportedException or System.Security.SecurityException)
        {
            // An unreadable journal behaves like a missing one.
        }

        return new BridgeChangeSetJournal(path, entries);
    }
}

/// <summary>Result of a change-set execution.</summary>
public sealed record BridgeChangeSetResult(
    BridgeInPlaceUpdateStatus Status,
    string AssemblyPath,
    IReadOnlyList<BridgeChangeSetOperation> Operations,
    IReadOnlyList<BridgeChangeSetJournalEntry> Journal,
    IReadOnlyList<string> Diagnostics,
    IReadOnlyList<string> Deviations,
    bool Saved,
    bool Reopened,
    string Reason);

/// <summary>
/// Executes one explicit change set (Replace/Add/Remove/KeepUnchanged) against an existing assembly
/// through the BRIDGE-000084/085 <see cref="IBridgeAssemblyAccess"/> boundary. The whole change set is
/// preflighted before the first CAD mutation; new parts are prepared and verified before any Replace or
/// Add; every mutation is followed by a fresh read, verification and save checkpoint. Idempotency and
/// recovery are driven by reconciliation of the live assembly, never by replaying the journal.
///
/// Success after Save/Reopen is reported as <see cref="BridgeInPlaceUpdateStatus.Verified"/> when every
/// operation was applied by this run, and as <see cref="BridgeInPlaceUpdateStatus.Updated"/> when some
/// operations had already been applied by an earlier interrupted run and the rest were completed now.
/// </summary>
public sealed class BridgeChangeSetExecutionService
{
    public BridgeChangeSetResult Execute(
        string assemblyPath,
        IReadOnlyList<BridgeChangeSetOperation> operations,
        IBridgeAssemblyAccess access,
        Func<BridgeChangeSetOperation, string?>? prepare = null,
        Func<string, bool>? artifactAvailable = null,
        BridgeChangeSetJournal? journal = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(assemblyPath);
        ArgumentNullException.ThrowIfNull(operations);
        ArgumentNullException.ThrowIfNull(access);

        var run = journal ?? new BridgeChangeSetJournal();
        var diagnostics = new List<string>();
        var deviations = new List<string>();
        var state = operations.ToArray();
        var live = access.Read(assemblyPath, reopen: false);
        if (live is null)
        {
            return Result(BridgeInPlaceUpdateStatus.Blocked, assemblyPath, state, run, diagnostics, deviations,
                false, false, "The assembly could not be read.");
        }

        // Structural preflight. Nothing below this block touches CAD.
        if (state.Length == 0)
        {
            diagnostics.Add("The change set contains no operations.");
            return Result(BridgeInPlaceUpdateStatus.Blocked, assemblyPath, state, run, diagnostics, deviations,
                false, false, "The change set is empty.");
        }

        var operationIds = new HashSet<string>(StringComparer.Ordinal);
        var identities = new HashSet<string>(StringComparer.Ordinal);
        var locators = new HashSet<string>(StringComparer.Ordinal);
        var newPartPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var operation in state)
        {
            if (string.IsNullOrWhiteSpace(operation.OperationId) || !operationIds.Add(operation.OperationId))
            {
                diagnostics.Add("Missing or duplicate operation id: '" + operation.OperationId + "'.");
                return Blocked("Operation ids must be present and unique.");
            }

            if (string.IsNullOrWhiteSpace(operation.ComponentId))
            {
                diagnostics.Add("The operation " + operation.OperationId + " has no component identity.");
                return Blocked("Every operation needs a proven component identity.");
            }

            var identity = Identity(operation);
            if (!identities.Add(identity))
            {
                diagnostics.Add("Duplicate identity in the change set: " + operation.OperationId + ".");
                return Blocked("A component identity appears in more than one operation.");
            }

            var locator = Locator(operation);
            if (!locators.Add(locator))
            {
                diagnostics.Add("Two operations target the same occurrence: " + locator + ".");
                return Blocked("Two operations target the same occurrence.");
            }

            var validation = Validate(operation);
            if (validation is not null)
            {
                diagnostics.Add(validation);
                return Blocked("An operation is incomplete.");
            }

            if (operation.Type is BridgeChangeSetOperationType.ReplaceOccurrence
                or BridgeChangeSetOperationType.AddOccurrence)
            {
                if (!newPartPaths.Add(operation.NewPartPath!))
                {
                    diagnostics.Add("The new part path is shared by more than one operation: " +
                                    operation.NewPartPath + ".");
                    return Blocked("Each Changed/Added operation needs a distinct prepared part.");
                }

                if (artifactAvailable is not null && !artifactAvailable(operation.NewArtifactId!))
                {
                    diagnostics.Add("The prepared artifact is unavailable for " + operation.OperationId + ".");
                    return Blocked("A prepared artifact is unavailable.");
                }
            }
        }

        // Unknown occurrences are only allowed when they are the renamed result of an applied Replace.
        var coveredLocators = state.Select(Locator).ToHashSet(StringComparer.Ordinal);
        foreach (var occurrence in live)
        {
            if (coveredLocators.Contains(occurrence.OccurrenceName))
                continue;
            var explained = state.Any(item =>
                item.Type is BridgeChangeSetOperationType.ReplaceOccurrence
                    or BridgeChangeSetOperationType.AddOccurrence
                && string.Equals(item.NewPartPath, occurrence.PartPath, StringComparison.OrdinalIgnoreCase));
            if (!explained)
            {
                diagnostics.Add("Unknown occurrence is not part of the change set: " + occurrence.OccurrenceName + ".");
                return Blocked("The assembly contains an occurrence that the change set does not account for.");
            }
        }

        // Reconciliation: classify every operation from the live assembly.
        var dispositions = new Dictionary<string, Disposition>(StringComparer.Ordinal);
        foreach (var operation in state)
        {
            var disposition = Classify(operation, live);
            dispositions[operation.OperationId] = disposition;
            if (disposition.Kind == DispositionKind.Inconsistent)
            {
                diagnostics.Add("Operation " + operation.OperationId + " does not match the live assembly: " +
                                disposition.Reason + ".");
                if (IsJournalApplied(run, operation.OperationId))
                {
                    run.Append(BridgeChangeSetJournalState.RecoveryRequired, operation.OperationId,
                        "journal reports an applied operation that the assembly contradicts");
                    return Result(BridgeInPlaceUpdateStatus.RecoveryRequired, assemblyPath, state, run,
                        diagnostics, deviations, false, false, "The journal and the assembly disagree.");
                }

                return Blocked("The live assembly does not match the change-set preconditions.");
            }

            if (disposition.Kind == DispositionKind.Applied && !IsJournalApplied(run, operation.OperationId))
                diagnostics.Add("Detected an already-applied operation through reconciliation: " +
                                operation.OperationId + ".");
            if (disposition.Kind == DispositionKind.Pending && IsJournalApplied(run, operation.OperationId))
            {
                diagnostics.Add("The journal reports " + operation.OperationId +
                                " as applied but the assembly does not show it.");
                run.Append(BridgeChangeSetJournalState.RecoveryRequired, operation.OperationId,
                    "journal is ahead of the assembly");
                return Result(BridgeInPlaceUpdateStatus.RecoveryRequired, assemblyPath, state, run, diagnostics,
                    deviations, false, false, "The journal is ahead of the assembly; do not replay blindly.");
            }
        }

        run.Append(BridgeChangeSetJournalState.PreflightCompleted, null, "preflight passed");

        var pending = state.Where(item => dispositions[item.OperationId].Kind == DispositionKind.Pending).ToArray();
        if (pending.Length == 0)
        {
            var already = VerifyFinal(live, state, new Dictionary<string, string>(StringComparer.Ordinal),
                deviations);
            if (already != BridgeInPlaceUpdateStatus.Verified)
            {
                run.Append(BridgeChangeSetJournalState.RecoveryRequired, null,
                    "all operations look applied but the composition differs");
                return Result(BridgeInPlaceUpdateStatus.Conflict, assemblyPath, state, run, diagnostics, deviations,
                    false, false, "All operations look applied, but the final composition differs.");
            }

            state = state.Select(item => item with { Status = BridgeChangeSetOperationStatus.Verified }).ToArray();
            run.Append(BridgeChangeSetJournalState.FinalVerified, null, "all operations were already applied");
            return Result(BridgeInPlaceUpdateStatus.NoOp, assemblyPath, state, run, diagnostics, deviations,
                false, false, "The assembly already matches the change set; no CAD mutation.");
        }

        // Preparation: all new parts before the first CAD mutation.
        var preparedPaths = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var operation in pending.Where(item => item.Type
                     is BridgeChangeSetOperationType.ReplaceOccurrence or BridgeChangeSetOperationType.AddOccurrence))
        {
            string? preparedPath;
            try
            {
                preparedPath = prepare is null ? operation.NewPartPath : prepare(operation);
            }
            catch (Exception ex)
            {
                diagnostics.Add("Preparation threw for " + operation.OperationId + ": " + ex.GetType().Name + ".");
                return Result(BridgeInPlaceUpdateStatus.ImportFailed, assemblyPath, state, run, diagnostics,
                    deviations, false, false, "New geometry preparation failed.");
            }

            if (string.IsNullOrWhiteSpace(preparedPath))
            {
                diagnostics.Add("Preparation failed for " + operation.OperationId + ".");
                return Result(BridgeInPlaceUpdateStatus.ImportFailed, assemblyPath, state, run, diagnostics,
                    deviations, false, false, "New geometry preparation failed.");
            }

            if (!string.Equals(preparedPath, operation.NewPartPath, StringComparison.OrdinalIgnoreCase))
            {
                diagnostics.Add("Preparation for " + operation.OperationId +
                                " returned a path different from the recorded new part.");
                return Result(BridgeInPlaceUpdateStatus.ImportFailed, assemblyPath, state, run, diagnostics,
                    deviations, false, false, "The prepared part does not match the recorded new part.");
            }

            var (solid, box) = access.ReadPartGeometry(preparedPath);
            var fingerprint = solid.ToString(CultureInfo.InvariantCulture) + "|" + box;
            if (!string.Equals(fingerprint, operation.ExpectedGeometryFingerprint, StringComparison.Ordinal))
            {
                deviations.Add("Prepared geometry does not match the expected fingerprint for " +
                               operation.OperationId + ".");
                return Result(BridgeInPlaceUpdateStatus.GeometryMismatch, assemblyPath, state, run, diagnostics,
                    deviations, false, false, "Prepared geometry verification failed.");
            }

            preparedPaths[operation.OperationId] = preparedPath;
        }

        run.Append(BridgeChangeSetJournalState.PreparationCompleted, null,
            preparedPaths.Count.ToString(CultureInfo.InvariantCulture) + " part(s) verified");

        // Deterministic order: Replace -> Add -> Remove. KeepUnchanged is verification only.
        var ordered = pending
            .OrderBy(item => item.Type switch
            {
                BridgeChangeSetOperationType.ReplaceOccurrence => 0,
                BridgeChangeSetOperationType.AddOccurrence => 1,
                BridgeChangeSetOperationType.RemoveOccurrence => 2,
                _ => 3,
            })
            .ThenBy(item => item.OperationId, StringComparer.Ordinal)
            .ToArray();

        var saved = false;
        foreach (var operation in ordered)
        {
            var checkpoint = access.Read(assemblyPath, reopen: false);
            if (checkpoint is null)
            {
                run.Append(BridgeChangeSetJournalState.RecoveryRequired, operation.OperationId,
                    "assembly unreadable at checkpoint");
                return Result(BridgeInPlaceUpdateStatus.RecoveryRequired, assemblyPath, state, run, diagnostics,
                    deviations, saved, false, "The assembly is unreadable before a mutation.");
            }

            if (!MatchesPreState(checkpoint, operation))
            {
                deviations.Add("The checkpoint for " + operation.OperationId +
                               " no longer matches the pre-state.");
                run.Append(BridgeChangeSetJournalState.RecoveryRequired, operation.OperationId,
                    "checkpoint mismatch");
                return Result(BridgeInPlaceUpdateStatus.RecoveryRequired, assemblyPath, state, run, diagnostics,
                    deviations, saved, false, "The assembly changed before an operation could be applied.");
            }

            run.Append(BridgeChangeSetJournalState.MutationStarted, operation.OperationId,
                operation.Type.ToString());
            var success = operation.Type switch
            {
                BridgeChangeSetOperationType.ReplaceOccurrence =>
                    access.ReplaceOccurrence(assemblyPath, Locator(operation),
                        preparedPaths[operation.OperationId]),
                BridgeChangeSetOperationType.AddOccurrence =>
                    access.AddOccurrence(assemblyPath, Locator(operation), preparedPaths[operation.OperationId]),
                BridgeChangeSetOperationType.RemoveOccurrence =>
                    access.RemoveOccurrence(assemblyPath, Locator(operation)),
                _ => true,
            };
            if (!success)
            {
                state = SetStatus(state, operation.OperationId, BridgeChangeSetOperationStatus.Failed);
                deviations.Add("CAD mutation failed for " + operation.OperationId + ".");
                run.Append(BridgeChangeSetJournalState.RecoveryRequired, operation.OperationId,
                    "CAD mutation failed");
                return Result(BridgeInPlaceUpdateStatus.RecoveryRequired, assemblyPath, state, run, diagnostics,
                    deviations, saved, false, "A change-set mutation failed.");
            }

            run.Append(BridgeChangeSetJournalState.OperationApplied, operation.OperationId, "applied");
            var after = access.Read(assemblyPath, reopen: false);
            if (after is null)
            {
                state = SetStatus(state, operation.OperationId, BridgeChangeSetOperationStatus.Failed);
                run.Append(BridgeChangeSetJournalState.RecoveryRequired, operation.OperationId,
                    "assembly unreadable after mutation");
                return Result(BridgeInPlaceUpdateStatus.RecoveryRequired, assemblyPath, state, run, diagnostics,
                    deviations, saved, false, "The assembly is unreadable after a mutation.");
            }

            if (!VerifyOperation(after, operation, preparedPaths, deviations))
            {
                state = SetStatus(state, operation.OperationId, BridgeChangeSetOperationStatus.Failed);
                run.Append(BridgeChangeSetJournalState.RecoveryRequired, operation.OperationId,
                    "post-mutation verification failed");
                return Result(BridgeInPlaceUpdateStatus.RecoveryRequired, assemblyPath, state, run, diagnostics,
                    deviations, saved, false, "Post-mutation verification failed.");
            }

            state = SetStatus(state, operation.OperationId, BridgeChangeSetOperationStatus.Verified);
            run.Append(BridgeChangeSetJournalState.OperationVerified, operation.OperationId, "verified");

            if (!access.Save(assemblyPath))
            {
                run.Append(BridgeChangeSetJournalState.RecoveryRequired, operation.OperationId, "save failed");
                return Result(BridgeInPlaceUpdateStatus.RecoveryRequired, assemblyPath, state, run, diagnostics,
                    deviations, false, false, "Saving the assembly failed.");
            }

            saved = true;
            run.Append(BridgeChangeSetJournalState.AssemblySaved, operation.OperationId, "saved");
        }

        var final = access.Read(assemblyPath, reopen: false);
        if (final is null)
        {
            run.Append(BridgeChangeSetJournalState.RecoveryRequired, null, "final read failed");
            return Result(BridgeInPlaceUpdateStatus.RecoveryRequired, assemblyPath, state, run, diagnostics,
                deviations, saved, false, "The assembly could not be read for final verification.");
        }

        var finalStatus = VerifyFinal(final, state, preparedPaths, deviations);
        if (finalStatus != BridgeInPlaceUpdateStatus.Verified)
        {
            run.Append(BridgeChangeSetJournalState.RecoveryRequired, null, "final verification failed");
            return Result(finalStatus, assemblyPath, state, run, diagnostics, deviations, saved, false,
                "Final verification failed.");
        }

        var reopened = access.Read(assemblyPath, reopen: true);
        if (reopened is null)
        {
            run.Append(BridgeChangeSetJournalState.RecoveryRequired, null, "reopen failed");
            return Result(BridgeInPlaceUpdateStatus.ImportedUnverified, assemblyPath, state, run, diagnostics,
                deviations, true, false, "The assembly could not be reopened.");
        }

        var reopenedStatus = VerifyFinal(reopened, state, preparedPaths, deviations);
        if (reopenedStatus != BridgeInPlaceUpdateStatus.Verified)
        {
            run.Append(BridgeChangeSetJournalState.RecoveryRequired, null, "reopened verification failed");
            return Result(reopenedStatus, assemblyPath, state, run, diagnostics, deviations, true, true,
                "Reopened assembly verification failed.");
        }

        state = state.Select(item => item with { Status = BridgeChangeSetOperationStatus.Verified }).ToArray();
        run.Append(BridgeChangeSetJournalState.Reopened, null, "reopened");
        run.Append(BridgeChangeSetJournalState.FinalVerified, null, "change set verified");
        var status = pending.Length == state.Count(item => item.Type != BridgeChangeSetOperationType.KeepUnchanged)
            ? BridgeInPlaceUpdateStatus.Verified
            : BridgeInPlaceUpdateStatus.Updated;
        return Result(status, assemblyPath, state, run, diagnostics, deviations, true, true,
            "The change set was applied and verified after reopen.");

        BridgeChangeSetResult Blocked(string reason) =>
            Result(BridgeInPlaceUpdateStatus.Blocked, assemblyPath, state, run, diagnostics, deviations,
                false, false, reason);
    }

    private static string Identity(BridgeChangeSetOperation operation) =>
        operation.ComponentId + "\u001f" + operation.BodyOrdinal.ToString(CultureInfo.InvariantCulture);

    private static string Locator(BridgeChangeSetOperation operation) =>
        string.IsNullOrWhiteSpace(operation.OccurrenceName)
            ? BridgeInPlaceComponentUpdateService.OccurrenceName(operation.ComponentId, operation.BodyOrdinal)
            : operation.OccurrenceName;

    private static string? Validate(BridgeChangeSetOperation operation)
    {
        if (operation.Type is BridgeChangeSetOperationType.ReplaceOccurrence
            or BridgeChangeSetOperationType.RemoveOccurrence
            or BridgeChangeSetOperationType.KeepUnchanged)
        {
            if (string.IsNullOrWhiteSpace(operation.PreviousPartPath))
                return "The operation " + operation.OperationId + " has no previous part reference.";
            if (string.IsNullOrWhiteSpace(operation.PreviousGeometryFingerprint))
                return "The operation " + operation.OperationId + " has no previous geometry fingerprint.";
        }

        if (operation.Type is BridgeChangeSetOperationType.ReplaceOccurrence
            or BridgeChangeSetOperationType.AddOccurrence)
        {
            if (string.IsNullOrWhiteSpace(operation.NewArtifactId))
                return "The operation " + operation.OperationId + " has no prepared artifact reference.";
            if (string.IsNullOrWhiteSpace(operation.NewPartPath))
                return "The operation " + operation.OperationId + " has no prepared part path.";
            if (string.IsNullOrWhiteSpace(operation.ExpectedGeometryFingerprint))
                return "The operation " + operation.OperationId + " has no expected geometry fingerprint.";
        }

        if (operation.Type == BridgeChangeSetOperationType.KeepUnchanged
            && string.IsNullOrWhiteSpace(operation.ExpectedGeometryFingerprint))
            return "The unchanged operation " + operation.OperationId + " has no expected fingerprint.";

        if (string.IsNullOrWhiteSpace(operation.ExpectedTransform))
            return "The operation " + operation.OperationId + " has no expected transform (D-026 fail-closed).";

        return null;
    }

    private enum DispositionKind
    {
        Applied,
        Pending,
        Inconsistent,
    }

    private sealed record Disposition(DispositionKind Kind, string Reason);

    private static Disposition Classify(
        BridgeChangeSetOperation operation,
        IReadOnlyList<BridgeOccurrenceSnapshot> live)
    {
        var name = Locator(operation);
        var occurrence = live.FirstOrDefault(item =>
            string.Equals(item.OccurrenceName, name, StringComparison.Ordinal));
        switch (operation.Type)
        {
            case BridgeChangeSetOperationType.AddOccurrence:
                if (occurrence is not null)
                    return string.Equals(occurrence.PartPath, operation.NewPartPath, StringComparison.OrdinalIgnoreCase)
                           && occurrence.Suppressed == operation.ExpectedSuppressed
                        ? new Disposition(DispositionKind.Applied, "already present")
                        : new Disposition(DispositionKind.Inconsistent,
                            "the target name already references a different part or suppression state");

                // AddComponent5 may name the occurrence from the part file. If the recorded locator is
                // absent but exactly one occurrence already references the prepared part, it was added.
                var added = live.Where(item =>
                        string.Equals(item.PartPath, operation.NewPartPath, StringComparison.OrdinalIgnoreCase))
                    .ToArray();
                if (added.Length == 1
                    && string.Equals(added[0].Transform, operation.ExpectedTransform, StringComparison.Ordinal)
                    && string.Equals(Fingerprint(added[0]), operation.ExpectedGeometryFingerprint,
                        StringComparison.Ordinal)
                    && added[0].Suppressed == operation.ExpectedSuppressed)
                    return new Disposition(DispositionKind.Applied, "already present under a different name");
                if (added.Length > 0)
                    return new Disposition(DispositionKind.Inconsistent,
                        "the prepared part is already present under an ambiguous name");
                return new Disposition(DispositionKind.Pending, "missing");
            case BridgeChangeSetOperationType.RemoveOccurrence:
                if (occurrence is null)
                    return new Disposition(DispositionKind.Applied, "already removed");
                if (!string.Equals(occurrence.PartPath, operation.PreviousPartPath, StringComparison.OrdinalIgnoreCase))
                    return new Disposition(DispositionKind.Inconsistent,
                        "the target references an unexpected part");
                if (!string.Equals(Fingerprint(occurrence), operation.PreviousGeometryFingerprint, StringComparison.Ordinal))
                    return new Disposition(DispositionKind.Inconsistent, "the target geometry is stale");
                if (occurrence.Suppressed != operation.ExpectedSuppressed)
                    return new Disposition(DispositionKind.Inconsistent, "the target suppression state changed");
                return string.Equals(occurrence.Transform, operation.ExpectedTransform, StringComparison.Ordinal)
                    ? new Disposition(DispositionKind.Pending, "present")
                    : new Disposition(DispositionKind.Inconsistent, "the target placement changed (D-026)");
            case BridgeChangeSetOperationType.KeepUnchanged:
                if (occurrence is null)
                    return new Disposition(DispositionKind.Inconsistent, "the unchanged occurrence is missing");
                if (!string.Equals(occurrence.PartPath, operation.PreviousPartPath, StringComparison.OrdinalIgnoreCase))
                    return new Disposition(DispositionKind.Inconsistent,
                        "the unchanged occurrence references an unexpected part");
                if (!string.Equals(Fingerprint(occurrence), operation.ExpectedGeometryFingerprint, StringComparison.Ordinal))
                    return new Disposition(DispositionKind.Inconsistent, "the unchanged geometry changed");
                if (occurrence.Suppressed != operation.ExpectedSuppressed)
                    return new Disposition(DispositionKind.Inconsistent, "the unchanged suppression state changed");
                return string.Equals(occurrence.Transform, operation.ExpectedTransform, StringComparison.Ordinal)
                    ? new Disposition(DispositionKind.Applied, "preserved")
                    : new Disposition(DispositionKind.Inconsistent, "the unchanged placement changed (D-026)");
            case BridgeChangeSetOperationType.ReplaceOccurrence:
                if (occurrence is not null
                    && string.Equals(occurrence.PartPath, operation.NewPartPath, StringComparison.OrdinalIgnoreCase))
                {
                    if (!string.Equals(Fingerprint(occurrence), operation.ExpectedGeometryFingerprint,
                            StringComparison.Ordinal))
                        return new Disposition(DispositionKind.Inconsistent, "the replaced geometry is wrong");
                    if (occurrence.Suppressed != operation.ExpectedSuppressed)
                        return new Disposition(DispositionKind.Inconsistent, "the replaced suppression state changed");
                    return string.Equals(occurrence.Transform, operation.ExpectedTransform, StringComparison.Ordinal)
                        ? new Disposition(DispositionKind.Applied, "already replaced")
                        : new Disposition(DispositionKind.Inconsistent, "the replaced placement changed (D-026)");
                }

                if (occurrence is not null
                    && string.Equals(occurrence.PartPath, operation.PreviousPartPath, StringComparison.OrdinalIgnoreCase))
                {
                    if (live.Any(item => string.Equals(item.PartPath, operation.NewPartPath,
                            StringComparison.OrdinalIgnoreCase)))
                        return new Disposition(DispositionKind.Inconsistent,
                            "the new part is already present alongside the old occurrence");
                    if (!string.Equals(Fingerprint(occurrence), operation.PreviousGeometryFingerprint,
                            StringComparison.Ordinal))
                        return new Disposition(DispositionKind.Inconsistent, "the preview is stale");
                    if (occurrence.Suppressed != operation.ExpectedSuppressed)
                        return new Disposition(DispositionKind.Inconsistent, "the target suppression state changed");
                    return string.Equals(occurrence.Transform, operation.ExpectedTransform, StringComparison.Ordinal)
                        ? new Disposition(DispositionKind.Pending, "ready")
                        : new Disposition(DispositionKind.Inconsistent, "the target placement changed (D-026)");
                }

                // ReplaceComponents may rename the occurrence to the new part name (BRIDGE-000085).
                var replaced = live.Where(item =>
                        string.Equals(item.PartPath, operation.NewPartPath, StringComparison.OrdinalIgnoreCase))
                    .ToArray();
                if (replaced.Length == 1
                    && string.Equals(replaced[0].Transform, operation.ExpectedTransform, StringComparison.Ordinal)
                    && string.Equals(Fingerprint(replaced[0]), operation.ExpectedGeometryFingerprint,
                        StringComparison.Ordinal)
                    && replaced[0].Suppressed == operation.ExpectedSuppressed)
                    return new Disposition(DispositionKind.Applied, "already replaced under a new name");
                if (replaced.Length > 1)
                    return new Disposition(DispositionKind.Inconsistent,
                        "the new part is referenced by more than one occurrence");
                if (occurrence is null)
                    return new Disposition(DispositionKind.Inconsistent, "the target occurrence is missing");
                return new Disposition(DispositionKind.Inconsistent, "the target references an unexpected part");
            default:
                return new Disposition(DispositionKind.Inconsistent, "unknown operation type");
        }
    }

    private static bool MatchesPreState(
        IReadOnlyList<BridgeOccurrenceSnapshot> snapshot,
        BridgeChangeSetOperation operation)
    {
        var occurrence = snapshot.FirstOrDefault(item =>
            string.Equals(item.OccurrenceName, Locator(operation), StringComparison.Ordinal));
        return operation.Type switch
        {
            BridgeChangeSetOperationType.AddOccurrence => occurrence is null,
            _ => occurrence is not null
                 && string.Equals(occurrence.PartPath, operation.PreviousPartPath,
                     StringComparison.OrdinalIgnoreCase)
                 && string.Equals(Fingerprint(occurrence), operation.PreviousGeometryFingerprint,
                     StringComparison.Ordinal)
                 && string.Equals(occurrence.Transform, operation.ExpectedTransform, StringComparison.Ordinal)
                 && occurrence.Suppressed == operation.ExpectedSuppressed,
        };
    }

    private static bool VerifyOperation(
        IReadOnlyList<BridgeOccurrenceSnapshot> snapshot,
        BridgeChangeSetOperation operation,
        IReadOnlyDictionary<string, string> preparedPaths,
        List<string> deviations)
    {
        var name = Locator(operation);
        var intendedPart = preparedPaths.TryGetValue(operation.OperationId, out var path)
            ? path
            : operation.NewPartPath;
        switch (operation.Type)
        {
            case BridgeChangeSetOperationType.RemoveOccurrence:
                if (snapshot.Any(item => string.Equals(item.OccurrenceName, name, StringComparison.Ordinal)))
                {
                    deviations.Add("The removed occurrence is still present: " + operation.OperationId + ".");
                    return false;
                }

                return true;
            default:
                var matches = snapshot.Where(item =>
                    string.Equals(item.PartPath, intendedPart, StringComparison.OrdinalIgnoreCase)).ToArray();
                if (matches.Length != 1)
                {
                    deviations.Add("The resulting occurrence for " + operation.OperationId +
                                   " is missing or ambiguous (" + matches.Length + ").");
                    return false;
                }

                if (!string.Equals(matches[0].Transform, operation.ExpectedTransform, StringComparison.Ordinal))
                {
                    deviations.Add("The resulting occurrence moved: " + operation.OperationId + ".");
                    return false;
                }

                if (!string.Equals(Fingerprint(matches[0]), operation.ExpectedGeometryFingerprint,
                        StringComparison.Ordinal))
                {
                    deviations.Add("The resulting geometry differs: " + operation.OperationId + ".");
                    return false;
                }

                if (matches[0].Suppressed != operation.ExpectedSuppressed)
                {
                    deviations.Add("The resulting suppression state differs: " + operation.OperationId + ".");
                    return false;
                }

                return true;
        }
    }

    private static BridgeInPlaceUpdateStatus VerifyFinal(
        IReadOnlyList<BridgeOccurrenceSnapshot> snapshot,
        IReadOnlyList<BridgeChangeSetOperation> operations,
        IReadOnlyDictionary<string, string> preparedPaths,
        List<string> deviations)
    {
        var expectedCount = operations.Count(item => item.Type != BridgeChangeSetOperationType.RemoveOccurrence);
        if (snapshot.Count != expectedCount)
        {
            deviations.Add("Final occurrence count " + snapshot.Count.ToString(CultureInfo.InvariantCulture) +
                           " differs from expected " + expectedCount.ToString(CultureInfo.InvariantCulture) + ".");
            return BridgeInPlaceUpdateStatus.IdentityMismatch;
        }

        var status = BridgeInPlaceUpdateStatus.Verified;
        foreach (var operation in operations)
        {
            var name = Locator(operation);
            var occurrence = snapshot.FirstOrDefault(item =>
                string.Equals(item.OccurrenceName, name, StringComparison.Ordinal));
            switch (operation.Type)
            {
                case BridgeChangeSetOperationType.RemoveOccurrence:
                    if (occurrence is not null)
                    {
                        deviations.Add("Removed occurrence is still present: " + operation.OperationId + ".");
                        status = BridgeInPlaceUpdateStatus.IdentityMismatch;
                    }

                    break;
                case BridgeChangeSetOperationType.KeepUnchanged:
                    if (occurrence is null
                        || !string.Equals(occurrence.PartPath, operation.PreviousPartPath,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        deviations.Add("Unchanged occurrence reference is not preserved: " +
                                       operation.OperationId + ".");
                        status = BridgeInPlaceUpdateStatus.IdentityMismatch;
                        break;
                    }

                    if (!string.Equals(occurrence.Transform, operation.ExpectedTransform, StringComparison.Ordinal))
                    {
                        deviations.Add("Unchanged occurrence transform changed: " + operation.OperationId + ".");
                        status = BridgeInPlaceUpdateStatus.GeometryMismatch;
                    }

                    if (!string.Equals(Fingerprint(occurrence), operation.ExpectedGeometryFingerprint,
                            StringComparison.Ordinal))
                    {
                        deviations.Add("Unchanged occurrence geometry changed: " + operation.OperationId + ".");
                        status = BridgeInPlaceUpdateStatus.GeometryMismatch;
                    }

                    if (occurrence.Suppressed != operation.ExpectedSuppressed)
                    {
                        deviations.Add("Unchanged occurrence suppression changed: " + operation.OperationId + ".");
                        status = BridgeInPlaceUpdateStatus.IdentityMismatch;
                    }

                    break;
                default:
                    var intendedPart = preparedPaths.TryGetValue(operation.OperationId, out var path)
                        ? path
                        : operation.NewPartPath;
                    var matches = snapshot.Where(item =>
                            string.Equals(item.PartPath, intendedPart, StringComparison.OrdinalIgnoreCase))
                        .ToArray();
                    if (matches.Length != 1)
                    {
                        deviations.Add("The updated occurrence is missing or ambiguous: " +
                                       operation.OperationId + ".");
                        status = BridgeInPlaceUpdateStatus.IdentityMismatch;
                        break;
                    }

                    if (operation.Type == BridgeChangeSetOperationType.ReplaceOccurrence
                        && occurrence is not null
                        && string.Equals(occurrence.PartPath, operation.PreviousPartPath,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        deviations.Add("The previous occurrence is still referenced: " +
                                       operation.OperationId + ".");
                        status = BridgeInPlaceUpdateStatus.IdentityMismatch;
                    }

                    if (!string.Equals(matches[0].Transform, operation.ExpectedTransform, StringComparison.Ordinal))
                    {
                        deviations.Add("The updated occurrence transform changed: " + operation.OperationId + ".");
                        status = BridgeInPlaceUpdateStatus.GeometryMismatch;
                    }

                    if (!string.Equals(Fingerprint(matches[0]), operation.ExpectedGeometryFingerprint,
                            StringComparison.Ordinal))
                    {
                        deviations.Add("The updated occurrence geometry differs: " + operation.OperationId + ".");
                        status = BridgeInPlaceUpdateStatus.GeometryMismatch;
                    }

                    if (matches[0].Suppressed != operation.ExpectedSuppressed)
                    {
                        deviations.Add("The updated occurrence suppression differs: " + operation.OperationId + ".");
                        status = BridgeInPlaceUpdateStatus.IdentityMismatch;
                    }

                    break;
            }
        }

        return status;
    }

    private static bool IsJournalApplied(BridgeChangeSetJournal journal, string operationId) =>
        journal.Entries.Any(entry =>
            string.Equals(entry.OperationId, operationId, StringComparison.Ordinal)
            && entry.State is BridgeChangeSetJournalState.OperationApplied
                or BridgeChangeSetJournalState.OperationVerified);

    private static string Fingerprint(BridgeOccurrenceSnapshot occurrence) =>
        occurrence.SolidBodyCount.ToString(CultureInfo.InvariantCulture) + "|" + occurrence.BoundingBox;

    private static BridgeChangeSetOperation[] SetStatus(
        IReadOnlyList<BridgeChangeSetOperation> operations,
        string operationId,
        BridgeChangeSetOperationStatus status) =>
        operations.Select(item => string.Equals(item.OperationId, operationId, StringComparison.Ordinal)
            ? item with { Status = status }
            : item).ToArray();

    private static BridgeChangeSetResult Result(
        BridgeInPlaceUpdateStatus status,
        string assemblyPath,
        IReadOnlyList<BridgeChangeSetOperation> operations,
        BridgeChangeSetJournal journal,
        IReadOnlyList<string> diagnostics,
        IReadOnlyList<string> deviations,
        bool saved,
        bool reopened,
        string reason) =>
        new(status, assemblyPath, operations, journal.Entries, diagnostics, deviations, saved, reopened, reason);
}
