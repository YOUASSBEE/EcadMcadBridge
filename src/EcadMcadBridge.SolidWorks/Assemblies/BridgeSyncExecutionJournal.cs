using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EcadMcadBridge.SolidWorks.Assemblies;

/// <summary>Lifecycle of one durable execution journal operation.</summary>
public enum BridgeSyncExecutionStatus
{
    Started,
    Completed,
    Failed,
    Uncertain,
    Verified,
}

/// <summary>Kind of one durable execution step.</summary>
public enum BridgeSyncStepAction
{
    Add,
    Remove,
    Replace,
    Transform,
    Save,
    Reopen,
    Verify,
    NoOp,
}

/// <summary>Result of one durable execution step.</summary>
public enum BridgeSyncStepStatus
{
    Started,
    Completed,
    Failed,
    Uncertain,
    Skipped,
}

/// <summary>
/// One durable execution step. Identity is the proven ComponentId + BodyOrdinal; the occurrence
/// name is only the deterministic Bridge name and never a filename or checksum.
/// </summary>
public sealed record BridgeSyncExecutionStep(
    string StepId,
    int Ordinal,
    BridgeSyncStepAction Action,
    string? ComponentId,
    int? BodyOrdinal,
    string? OccurrenceName,
    string? ExpectedBefore,
    string? ExpectedAfter,
    string? StartedAtUtc,
    string? CompletedAtUtc,
    BridgeSyncStepStatus Result,
    string? Error,
    IReadOnlyList<string> Diagnostics,
    string? CheckpointId = null,
    string? BatchId = null,
    int? BatchOrdinal = null,
    string? ExpectedPreStateFingerprint = null,
    string? ExpectedPostStateFingerprint = null);

/// <summary>One durable execution of a saved preview apply.</summary>
public sealed record BridgeSyncExecutionJournalEntry(
    string ExecutionId,
    string PreviewId,
    string? PackageId,
    string AssemblyKey,
    string AssemblyFileName,
    string SchemaVersion,
    string CreatedAtUtc,
    BridgeSyncExecutionStatus Status,
    IReadOnlyList<BridgeSyncExecutionStep> Steps,
    string? CompletedAtUtc,
    string? FinalStatus,
    string? Reason);

/// <summary>Persisted envelope of one execution journal file.</summary>
public sealed record BridgeSyncExecutionJournalFile(
    string Schema,
    string SchemaVersion,
    BridgeSyncExecutionJournalEntry Execution);

/// <summary>
/// Durable execution journal storage. Each execution is stored in its own file, separately from the
/// confirmed sync side-car, and is linked to it only through executionId and previewId. No absolute
/// user path is persisted: the assembly is referenced by a stable hash and its file name.
/// </summary>
public static class BridgeSyncExecutionJournalStore
{
    public const string SchemaName = "ecad-mcad-bridge/solidworks-execution-journal";

    public const string SchemaVersionValue = "1.0.0";

    private static readonly UTF8Encoding Utf8 = new(false, true);

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public static string DefaultDirectory =>
        Path.Combine(Path.GetTempPath(), "EcadMcadBridge", "journals");

    public static string KeyForAssembly(string assemblyPath)
    {
        var normalized = Path.GetFullPath(assemblyPath).ToLowerInvariant();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)))
            .ToLowerInvariant()[..32];
    }

    public static string PathFor(string executionId, string directory) =>
        Path.Combine(directory, executionId + ".json");

    public static bool TryWrite(BridgeSyncExecutionJournalEntry entry, string directory, out string error)
    {
        error = string.Empty;
        try
        {
            Directory.CreateDirectory(directory);
            var path = PathFor(entry.ExecutionId, directory);
            var file = new BridgeSyncExecutionJournalFile(SchemaName, SchemaVersionValue, entry);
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
            error = "The execution journal could not be written: " + ex.GetType().Name + ".";
            return false;
        }
    }

    public static BridgeSyncExecutionJournalEntry? TryRead(
        string executionId,
        string directory,
        out string error)
    {
        error = string.Empty;
        if (!Guid.TryParseExact(executionId, "D", out _))
        {
            error = "The execution id is not a GUID.";
            return null;
        }

        var path = PathFor(executionId, directory);
        if (!File.Exists(path))
        {
            error = "The execution journal is missing.";
            return null;
        }

        BridgeSyncExecutionJournalFile? file;
        try
        {
            file = JsonSerializer.Deserialize<BridgeSyncExecutionJournalFile>(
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
            error = "The execution journal is corrupt: " + ex.GetType().Name + ".";
            return null;
        }

        if (file is null
            || !string.Equals(file.Schema, SchemaName, StringComparison.Ordinal)
            || !string.Equals(file.SchemaVersion, SchemaVersionValue, StringComparison.Ordinal))
        {
            error = "The execution journal schema or version is unsupported.";
            return null;
        }

        if (!Validate(file.Execution, executionId, out error))
            return null;
        return file.Execution;
    }

    public static IReadOnlyList<BridgeSyncExecutionJournalEntry> ListForAssembly(
        string assemblyPath,
        string directory,
        out string error)
    {
        error = string.Empty;
        var key = KeyForAssembly(assemblyPath);
        var result = new List<BridgeSyncExecutionJournalEntry>();
        if (!Directory.Exists(directory))
            return result;

        foreach (var path in Directory.EnumerateFiles(directory, "*.json"))
        {
            var executionId = Path.GetFileNameWithoutExtension(path);
            if (!Guid.TryParseExact(executionId, "D", out _))
                continue;
            var entry = TryRead(executionId, directory, out var readError);
            if (entry is null)
            {
                error = string.IsNullOrWhiteSpace(error) ? readError : error;
                continue;
            }

            if (string.Equals(entry.AssemblyKey, key, StringComparison.Ordinal))
                result.Add(entry);
        }

        return result
            .OrderBy(item => item.CreatedAtUtc, StringComparer.Ordinal)
            .ThenBy(item => item.ExecutionId, StringComparer.Ordinal)
            .ToArray();
    }

    private static bool Validate(
        BridgeSyncExecutionJournalEntry? entry,
        string expectedExecutionId,
        out string error)
    {
        error = string.Empty;
        if (entry is null
            || !string.Equals(entry.ExecutionId, expectedExecutionId, StringComparison.Ordinal)
            || !Guid.TryParseExact(entry.ExecutionId, "D", out _)
            || !Guid.TryParseExact(entry.PreviewId, "D", out _)
            || string.IsNullOrWhiteSpace(entry.AssemblyKey)
            || string.IsNullOrWhiteSpace(entry.AssemblyFileName)
            || !Enum.IsDefined(entry.Status)
            || !DateTimeOffset.TryParse(
                entry.CreatedAtUtc,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out _))
        {
            error = "The execution journal has missing or invalid fields.";
            return false;
        }

        if (!string.IsNullOrWhiteSpace(entry.PackageId)
            && !Guid.TryParseExact(entry.PackageId, "D", out _))
        {
            error = "The execution journal has an invalid package id.";
            return false;
        }

        var stepIds = new HashSet<string>(StringComparer.Ordinal);
        var ordinals = new HashSet<int>();
        foreach (var step in entry.Steps ?? Array.Empty<BridgeSyncExecutionStep>())
        {
            if (step is null
                || string.IsNullOrWhiteSpace(step.StepId)
                || !Enum.IsDefined(step.Action)
                || !Enum.IsDefined(step.Result)
                || !stepIds.Add(step.StepId)
                || !ordinals.Add(step.Ordinal))
            {
                error = "The execution journal has a duplicate or invalid step.";
                return false;
            }
        }

        return true;
    }
}

/// <summary>
/// Durable execution journal service. Every transition is persisted atomically before the CAD step it
/// describes is allowed to proceed, and a failed write is reported instead of being swallowed.
/// </summary>
public sealed class BridgeSyncExecutionJournalService
{
    private readonly string _directory;

    public BridgeSyncExecutionJournalService(string? directory = null)
    {
        _directory = string.IsNullOrWhiteSpace(directory)
            ? BridgeSyncExecutionJournalStore.DefaultDirectory
            : directory;
    }

    public string Directory => _directory;

    public bool TryBegin(
        string assemblyPath,
        BridgeSyncPreviewReport preview,
        string? packageId,
        DateTimeOffset timestamp,
        out string executionId,
        out string error)
    {
        executionId = Guid.NewGuid().ToString("D");
        var existing = BridgeSyncExecutionJournalStore.ListForAssembly(assemblyPath, _directory, out var listError);
        if (!string.IsNullOrWhiteSpace(listError) && existing.Count == 0)
        {
            error = listError;
            return false;
        }

        if (existing.Any(item =>
                string.Equals(item.PreviewId, preview.PreviewId, StringComparison.Ordinal)
                && item.Status is BridgeSyncExecutionStatus.Completed
                    or BridgeSyncExecutionStatus.Verified))
        {
            error = "This preview already has a completed execution journal; a new apply is not started.";
            return false;
        }

        var entry = new BridgeSyncExecutionJournalEntry(
            executionId,
            preview.PreviewId,
            packageId,
            BridgeSyncExecutionJournalStore.KeyForAssembly(assemblyPath),
            Path.GetFileName(assemblyPath),
            BridgeSyncExecutionJournalStore.SchemaVersionValue,
            BridgeSyncHistory.FormatTimestamp(timestamp),
            BridgeSyncExecutionStatus.Started,
            Array.Empty<BridgeSyncExecutionStep>(),
            null,
            "started",
            null);
        if (!BridgeSyncExecutionJournalStore.TryWrite(entry, _directory, out error))
            return false;
        error = string.Empty;
        return true;
    }

    public bool TryStartStep(
        string executionId,
        BridgeSyncStepAction action,
        string? componentId,
        int? bodyOrdinal,
        string? occurrenceName,
        string? expectedBefore,
        string? expectedAfter,
        DateTimeOffset timestamp,
        out string stepId,
        out string error,
        string? checkpointId = null,
        string? batchId = null,
        int? batchOrdinal = null,
        string? expectedPreStateFingerprint = null,
        string? expectedPostStateFingerprint = null,
        string? stepIdOverride = null)
    {
        stepId = string.IsNullOrWhiteSpace(stepIdOverride) ? Guid.NewGuid().ToString("D") : stepIdOverride;
        var entry = LoadForUpdate(executionId, out error);
        if (entry is null)
            return false;

        var ordinal = entry.Steps.Count == 0 ? 1 : entry.Steps.Max(item => item.Ordinal) + 1;
        var step = new BridgeSyncExecutionStep(
            stepId,
            ordinal,
            action,
            componentId,
            bodyOrdinal,
            occurrenceName,
            expectedBefore,
            expectedAfter,
            BridgeSyncHistory.FormatTimestamp(timestamp),
            null,
            BridgeSyncStepStatus.Started,
            null,
            Array.Empty<string>(),
            checkpointId,
            batchId,
            batchOrdinal,
            expectedPreStateFingerprint,
            expectedPostStateFingerprint);
        var updated = entry with { Steps = entry.Steps.Append(step).ToArray() };
        return BridgeSyncExecutionJournalStore.TryWrite(updated, _directory, out error);
    }

    public bool TryCompleteStep(
        string executionId,
        string stepId,
        BridgeSyncStepStatus result,
        string? stepError,
        IReadOnlyList<string>? diagnostics,
        DateTimeOffset timestamp,
        out string error)
    {
        var entry = LoadForUpdate(executionId, out error);
        if (entry is null)
            return false;

        var step = entry.Steps.FirstOrDefault(item =>
            string.Equals(item.StepId, stepId, StringComparison.Ordinal));
        if (step is null)
        {
            error = "The execution journal step is missing.";
            return false;
        }

        if (step.Result != BridgeSyncStepStatus.Started)
        {
            error = "The execution journal step was already resolved.";
            return false;
        }

        var updatedStep = step with
        {
            Result = result,
            CompletedAtUtc = BridgeSyncHistory.FormatTimestamp(timestamp),
            Error = stepError,
            Diagnostics = diagnostics ?? Array.Empty<string>(),
        };
        var updated = entry with
        {
            Steps = entry.Steps
                .Select(item => string.Equals(item.StepId, stepId, StringComparison.Ordinal)
                    ? updatedStep
                    : item)
                .ToArray(),
        };
        return BridgeSyncExecutionJournalStore.TryWrite(updated, _directory, out error);
    }

    public bool TryFinish(
        string executionId,
        BridgeSyncExecutionStatus status,
        string finalStatus,
        string? reason,
        DateTimeOffset timestamp,
        out string error)
    {
        var entry = LoadForUpdate(executionId, out error);
        if (entry is null)
            return false;

        if (entry.Status is BridgeSyncExecutionStatus.Verified)
        {
            error = "The execution journal is already verified.";
            return false;
        }

        var updated = entry with
        {
            Status = status,
            CompletedAtUtc = BridgeSyncHistory.FormatTimestamp(timestamp),
            FinalStatus = finalStatus,
            Reason = reason,
        };
        return BridgeSyncExecutionJournalStore.TryWrite(updated, _directory, out error);
    }

    public BridgeSyncExecutionJournalEntry? TryRead(string executionId, out string error) =>
        BridgeSyncExecutionJournalStore.TryRead(executionId, _directory, out error);

    public IReadOnlyList<BridgeSyncExecutionJournalEntry> ListForAssembly(
        string assemblyPath,
        out string error) =>
        BridgeSyncExecutionJournalStore.ListForAssembly(assemblyPath, _directory, out error);

    private BridgeSyncExecutionJournalEntry? LoadForUpdate(string executionId, out string error)
    {
        var entry = BridgeSyncExecutionJournalStore.TryRead(executionId, _directory, out error);
        if (entry is null)
            return null;
        if (entry.Status is BridgeSyncExecutionStatus.Verified or BridgeSyncExecutionStatus.Failed)
        {
            error = "The execution journal is already closed.";
            return null;
        }

        return entry;
    }
}
