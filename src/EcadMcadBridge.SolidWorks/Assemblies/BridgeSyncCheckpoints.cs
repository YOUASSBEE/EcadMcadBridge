using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using EcadMcadBridge.Core.Packaging;

namespace EcadMcadBridge.SolidWorks.Assemblies;

/// <summary>Lifecycle of one durable execution checkpoint.</summary>
public enum BridgeSyncCheckpointStatus
{
    Prepared,
    Applying,
    Completed,
    Interrupted,
    Uncertain,
    Invalidated,
}

/// <summary>
/// One durable checkpoint of an apply execution. Checkpoints are append-only: a transition is a new
/// record linked through <see cref="PreviousCheckpointId"/>; a Completed checkpoint is immutable.
/// </summary>
public sealed record BridgeSyncCheckpoint(
    string CheckpointId,
    string ExecutionId,
    string PreviewId,
    string? PackageId,
    int Ordinal,
    string CreatedAtUtc,
    BridgeSyncCheckpointStatus Status,
    IReadOnlyList<string> CompletedStepIds,
    IReadOnlyList<string> RemainingStepIds,
    string AssemblyInventoryFingerprint,
    string ExecutionJournalFingerprint,
    string? PreviousCheckpointId,
    string? Reason);

/// <summary>Persisted checkpoint chain of one execution.</summary>
public sealed record BridgeSyncCheckpointFile(
    string Schema,
    string SchemaVersion,
    IReadOnlyList<BridgeSyncCheckpoint> Checkpoints);

/// <summary>One sequential execution batch. It is a bookkeeping boundary, not an ACID transaction.</summary>
public sealed record BridgeSyncExecutionBatch(
    string BatchId,
    int Ordinal,
    IReadOnlyList<string> StepIds,
    string ExpectedPreStateFingerprint,
    string ExpectedPostStateFingerprint);

/// <summary>
/// Append-only checkpoint storage. Completed checkpoints are never rewritten and the chain is
/// validated monotonically; a damaged or unknown file is refused.
/// </summary>
public static class BridgeSyncCheckpointStore
{
    public const string SchemaName = "ecad-mcad-bridge/solidworks-sync-checkpoints";

    public const string SchemaVersionValue = "1.0.0";

    private static readonly UTF8Encoding Utf8 = new(false, true);

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public static string PathFor(string executionId, string directory) =>
        Path.Combine(directory, executionId + ".checkpoints.json");

    public static bool TryRead(
        string executionId,
        string directory,
        out IReadOnlyList<BridgeSyncCheckpoint> checkpoints,
        out string error)
    {
        checkpoints = Array.Empty<BridgeSyncCheckpoint>();
        error = string.Empty;
        if (!Guid.TryParseExact(executionId, "D", out _))
        {
            error = "The execution id is not a GUID.";
            return false;
        }

        var path = PathFor(executionId, directory);
        if (!File.Exists(path))
            return true;

        BridgeSyncCheckpointFile? file;
        try
        {
            file = JsonSerializer.Deserialize<BridgeSyncCheckpointFile>(
                File.ReadAllText(path, Utf8),
                Options);
        }
        catch (Exception ex) when (ex is JsonException
                                       or IOException
                                       or DecoderFallbackException
                                       or UnauthorizedAccessException
                                       or ArgumentException
                                       or NotSupportedException
                                       or System.Security.SecurityException
                                       or PathTooLongException)
        {
            error = "The checkpoint file is corrupt: " + ex.GetType().Name + ".";
            return false;
        }

        if (file is null
            || !string.Equals(file.Schema, SchemaName, StringComparison.Ordinal)
            || !string.Equals(file.SchemaVersion, SchemaVersionValue, StringComparison.Ordinal))
        {
            error = "The checkpoint schema or version is unsupported.";
            return false;
        }

        if (!ValidateChain(file.Checkpoints ?? Array.Empty<BridgeSyncCheckpoint>(), executionId, out error))
            return false;
        checkpoints = file.Checkpoints!;
        return true;
    }

    public static bool TryWrite(
        string executionId,
        IReadOnlyList<BridgeSyncCheckpoint> checkpoints,
        string directory,
        out string error)
    {
        error = string.Empty;
        if (!ValidateChain(checkpoints, executionId, out error))
            return false;

        try
        {
            Directory.CreateDirectory(directory);
            var path = PathFor(executionId, directory);
            var file = new BridgeSyncCheckpointFile(SchemaName, SchemaVersionValue, checkpoints);
            var temporary = path + ".tmp-" + Guid.NewGuid().ToString("N");
            File.WriteAllText(temporary, JsonSerializer.Serialize(file, Options), Utf8);
            File.Move(temporary, path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException
                                       or UnauthorizedAccessException
                                       or System.Security.SecurityException
                                       or ArgumentException
                                       or NotSupportedException
                                       or PathTooLongException)
        {
            error = "The checkpoint file could not be written: " + ex.GetType().Name + ".";
            return false;
        }
    }

    private static bool ValidateChain(
        IReadOnlyList<BridgeSyncCheckpoint> checkpoints,
        string executionId,
        out string error)
    {
        error = string.Empty;
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var previous = (string?)null;
        var ordinal = 0;
        foreach (var checkpoint in checkpoints)
        {
            if (checkpoint is null
                || !Guid.TryParseExact(checkpoint.CheckpointId, "D", out _)
                || !ids.Add(checkpoint.CheckpointId)
                || !string.Equals(checkpoint.ExecutionId, executionId, StringComparison.Ordinal)
                || !Guid.TryParseExact(checkpoint.PreviewId, "D", out _)
                || !Enum.IsDefined(checkpoint.Status)
                || checkpoint.Ordinal <= ordinal
                || !string.Equals(checkpoint.PreviousCheckpointId, previous, StringComparison.Ordinal)
                || !DateTimeOffset.TryParse(
                    checkpoint.CreatedAtUtc,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind,
                    out _))
            {
                error = "The checkpoint chain is invalid or out of order.";
                return false;
            }

            if (!string.IsNullOrWhiteSpace(checkpoint.PackageId)
                && !Guid.TryParseExact(checkpoint.PackageId, "D", out _))
            {
                error = "The checkpoint has an invalid package id.";
                return false;
            }

            previous = checkpoint.CheckpointId;
            ordinal = checkpoint.Ordinal;
        }

        return true;
    }
}

/// <summary>
/// Creates and advances checkpoints. Every transition is a new immutable record appended atomically;
/// a completed checkpoint is never modified.
/// </summary>
public sealed class BridgeSyncCheckpointService
{
    private readonly string _directory;

    public BridgeSyncCheckpointService(string? directory = null)
    {
        _directory = string.IsNullOrWhiteSpace(directory)
            ? BridgeSyncExecutionJournalStore.DefaultDirectory
            : directory;
    }

    public string Directory => _directory;

    public IReadOnlyList<BridgeSyncCheckpoint> Load(string executionId, out string error) =>
        BridgeSyncCheckpointStore.TryRead(executionId, _directory, out var checkpoints, out error)
            ? checkpoints
            : Array.Empty<BridgeSyncCheckpoint>();

    public bool TryAppend(BridgeSyncCheckpoint checkpoint, out string error) =>
        BridgeSyncCheckpointStore.TryWrite(checkpoint.ExecutionId, Load(checkpoint.ExecutionId, out _)
            .Append(checkpoint)
            .ToArray(), _directory, out error);

    public BridgeSyncCheckpoint? LastCompleted(IReadOnlyList<BridgeSyncCheckpoint> checkpoints) =>
        checkpoints
            .Where(item => item.Status == BridgeSyncCheckpointStatus.Completed)
            .OrderBy(item => item.Ordinal)
            .LastOrDefault();

    public BridgeSyncCheckpoint? Current(IReadOnlyList<BridgeSyncCheckpoint> checkpoints) =>
        checkpoints.OrderBy(item => item.Ordinal).LastOrDefault();

    public bool TryTransition(
        string executionId,
        string previousCheckpointId,
        BridgeSyncCheckpointStatus status,
        string? reason,
        out BridgeSyncCheckpoint? checkpoint,
        out string error)
    {
        checkpoint = null;
        var existing = Load(executionId, out error);
        if (error.Length > 0)
            return false;
        var previous = existing.FirstOrDefault(item =>
            string.Equals(item.CheckpointId, previousCheckpointId, StringComparison.Ordinal));
        if (previous is null)
        {
            error = "The previous checkpoint is missing.";
            return false;
        }

        if (previous.Status == BridgeSyncCheckpointStatus.Completed)
        {
            error = "A completed checkpoint is immutable.";
            return false;
        }

        var completedStepIds = previous.CompletedStepIds;
        var remainingStepIds = previous.RemainingStepIds;
        if (status == BridgeSyncCheckpointStatus.Completed)
        {
            completedStepIds = previous.CompletedStepIds
                .Concat(previous.RemainingStepIds)
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            remainingStepIds = Array.Empty<string>();
        }

        checkpoint = new BridgeSyncCheckpoint(
            Guid.NewGuid().ToString("D"),
            executionId,
            previous.PreviewId,
            previous.PackageId,
            previous.Ordinal + 1,
            BridgeSyncHistory.FormatTimestamp(DateTimeOffset.UtcNow),
            status,
            completedStepIds,
            remainingStepIds,
            previous.AssemblyInventoryFingerprint,
            previous.ExecutionJournalFingerprint,
            previous.CheckpointId,
            reason);
        return BridgeSyncCheckpointStore.TryWrite(
            executionId, existing.Append(checkpoint).ToArray(), _directory, out error);
    }

    public bool TryPrepare(
        string executionId,
        BridgeSyncPreviewReport preview,
        string? packageId,
        IReadOnlyList<string> completedStepIds,
        IReadOnlyList<string> remainingStepIds,
        string assemblyInventoryFingerprint,
        string executionJournalFingerprint,
        out BridgeSyncCheckpoint? checkpoint,
        out string error)
    {
        checkpoint = null;
        var existing = Load(executionId, out error);
        if (error.Length > 0)
            return false;

        var previous = Current(existing);
        checkpoint = new BridgeSyncCheckpoint(
            Guid.NewGuid().ToString("D"),
            executionId,
            preview.PreviewId,
            packageId,
            (previous?.Ordinal ?? 0) + 1,
            BridgeSyncHistory.FormatTimestamp(DateTimeOffset.UtcNow),
            BridgeSyncCheckpointStatus.Prepared,
            completedStepIds,
            remainingStepIds,
            assemblyInventoryFingerprint,
            executionJournalFingerprint,
            previous?.CheckpointId,
            null);
        return BridgeSyncCheckpointStore.TryWrite(
            executionId, existing.Append(checkpoint).ToArray(), _directory, out error);
    }
}

/// <summary>Read-only inspection and validation of an execution checkpoint chain.</summary>
public sealed record BridgeSyncCheckpointInspection(
    string ExecutionId,
    string? PreviewId,
    string? PackageId,
    BridgeSyncCheckpoint? LastCompleted,
    BridgeSyncCheckpoint? Current,
    int CompletedBatches,
    int RemainingBatches,
    bool ChainConsistent,
    bool ResumeAllowed,
    IReadOnlyList<string> Blockers,
    IReadOnlyList<string> Warnings);

/// <summary>
/// Checkpoint recovery: inspect, validate, resume from the first unconfirmed group and abort without
/// rollback. Resume never repeats a completed action and is refused on uncertain or inconsistent state.
/// </summary>
public sealed class BridgeSyncCheckpointRecoveryService
{
    private readonly BridgeSyncCheckpointService _checkpoints;
    private readonly BridgeSyncExecutionJournalService _journal;

    public BridgeSyncCheckpointRecoveryService(string? directory = null)
    {
        _checkpoints = new BridgeSyncCheckpointService(directory);
        _journal = new BridgeSyncExecutionJournalService(directory);
    }

    public BridgeSyncCheckpointInspection Inspect(string executionId)
    {
        var checkpoints = _checkpoints.Load(executionId, out var error);
        var lastCompleted = _checkpoints.LastCompleted(checkpoints);
        var current = _checkpoints.Current(checkpoints);
        var completed = checkpoints.Count(item => item.Status == BridgeSyncCheckpointStatus.Completed);
        var remaining = lastCompleted?.RemainingStepIds.Count ?? 0;
        return new BridgeSyncCheckpointInspection(
            executionId,
            current?.PreviewId,
            current?.PackageId,
            lastCompleted,
            current,
            completed,
            remaining,
            error.Length == 0,
            false,
            error.Length == 0 ? Array.Empty<string>() : new[] { error },
            Array.Empty<string>());
    }

    public BridgeSyncCheckpointInspection Validate(
        string executionId,
        BridgeSyncPreviewReport preview,
        IReadOnlyList<SolidWorksAssemblyComponentSnapshot>? actualComponents,
        string? baselineError,
        PackageReadResult package)
    {
        var blockers = new List<string>();
        var warnings = new List<string>();
        var checkpoints = _checkpoints.Load(executionId, out var checkpointError);
        if (checkpointError.Length > 0)
            blockers.Add(checkpointError);

        var lastCompleted = _checkpoints.LastCompleted(checkpoints);
        var current = _checkpoints.Current(checkpoints);
        var journal = _journal.TryRead(executionId, out var journalError);
        if (journal is null)
            blockers.Add(journalError);
        else if (!string.Equals(journal.PreviewId, preview.PreviewId, StringComparison.Ordinal))
            blockers.Add("The execution journal does not belong to the saved preview.");

        var packageId = package.IsSuccess ? package.Manifest?.PackageId.ToString("D") : null;
        if (!string.Equals(preview.PackageId, packageId, StringComparison.Ordinal))
            blockers.Add("The package changed after the preview was created.");

        if (lastCompleted is null)
            blockers.Add("No completed checkpoint is available to resume from.");
        if (current is not null
            && current.Status is BridgeSyncCheckpointStatus.Uncertain or BridgeSyncCheckpointStatus.Interrupted)
        {
            blockers.Add("The current checkpoint is " + current.Status + "; automatic resume is refused.");
        }

        if (journal is not null
            && journal.Status is BridgeSyncExecutionStatus.Verified or BridgeSyncExecutionStatus.Completed)
        {
            blockers.Add("The execution is already completed; a repeated resume is refused.");
        }

        if (actualComponents is null || !string.IsNullOrWhiteSpace(baselineError))
        {
            blockers.Add(string.IsNullOrWhiteSpace(baselineError)
                ? "Live inventory is unavailable; resume is refused."
                : baselineError);
        }
        else if (lastCompleted is not null)
        {
            var liveFingerprint = BridgeSyncPreviewFingerprints.Inventory(actualComponents);
            if (!string.Equals(
                    lastCompleted.AssemblyInventoryFingerprint,
                    liveFingerprint,
                    StringComparison.Ordinal))
            {
                blockers.Add("The live assembly inventory does not match the last completed checkpoint.");
            }
        }

        if (checkpoints.Any(item =>
                item.Status is BridgeSyncCheckpointStatus.Completed or BridgeSyncCheckpointStatus.Applying)
            && !string.Equals(checkpoints[0].PreviewId, preview.PreviewId, StringComparison.Ordinal))
        {
            blockers.Add("The checkpoint chain does not belong to the saved preview.");
        }

        foreach (var step in journal?.Steps ?? Array.Empty<BridgeSyncExecutionStep>())
        {
            if (step.Result is BridgeSyncStepStatus.Started or BridgeSyncStepStatus.Uncertain)
                warnings.Add("Step " + step.Ordinal + ":" + step.Action + " is not confirmed.");
        }

        var remainder = lastCompleted?.RemainingStepIds.Count ?? 0;
        var allowed = blockers.Count == 0;
        return new BridgeSyncCheckpointInspection(
            executionId,
            current?.PreviewId ?? preview.PreviewId,
            current?.PackageId ?? packageId,
            lastCompleted,
            current,
            checkpoints.Count(item => item.Status == BridgeSyncCheckpointStatus.Completed),
            remainder,
            checkpointError.Length == 0,
            allowed,
            blockers,
            warnings);
    }

    public IReadOnlyList<BridgeSyncCheckpoint> LoadChain(string executionId, out string error) =>
        _checkpoints.Load(executionId, out error);

    /// <summary>
    /// Resumes from the first unconfirmed group when validation allows it. The supplied executor must
    /// be the existing apply path, so already-applied actions are re-planned as no-ops and never repeated.
    /// </summary>
    public bool TryResume(
        string executionId,
        BridgeSyncPreviewReport preview,
        PackageReadResult package,
        IReadOnlyList<SolidWorksAssemblyComponentSnapshot>? actualComponents,
        string? baselineError,
        Func<BridgeSyncApplyResult> apply,
        out BridgeSyncApplyResult? result,
        out BridgeSyncCheckpointInspection inspection)
    {
        inspection = Validate(executionId, preview, actualComponents, baselineError, package);
        result = null;
        if (!inspection.ResumeAllowed)
            return false;

        result = apply();
        return result.Status is BridgeSyncApplyStatus.Verified or BridgeSyncApplyStatus.Applied;
    }

    public bool TryAbort(string executionId, out string error)
    {
        var checkpoints = _checkpoints.Load(executionId, out error);
        if (error.Length > 0)
            return false;
        var current = _checkpoints.Current(checkpoints);
        if (current is null)
        {
            error = "No checkpoint exists for the execution.";
            return false;
        }

        if (current.Status is BridgeSyncCheckpointStatus.Completed
            or BridgeSyncCheckpointStatus.Invalidated)
        {
            error = "The execution is already closed.";
            return false;
        }

        if (!_checkpoints.TryTransition(
                executionId,
                current.CheckpointId,
                BridgeSyncCheckpointStatus.Invalidated,
                "Aborted by the operator without rollback.",
                out _,
                out error))
        {
            return false;
        }

        _journal.TryFinish(
            executionId,
            BridgeSyncExecutionStatus.Failed,
            "aborted",
            "Aborted by the operator without rollback.",
            DateTimeOffset.UtcNow,
            out _);
        return true;
    }
}
