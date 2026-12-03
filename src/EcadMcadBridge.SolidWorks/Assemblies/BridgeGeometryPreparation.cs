using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EcadMcadBridge.SolidWorks.Assemblies;

/// <summary>Registry entry for one shared geometry artifact. It is not a component identity source.</summary>
public sealed record BridgeGeometryRegistryEntry(
    string ArtifactSha256,
    string PackageId,
    string GeometryFingerprint,
    string Format,
    long Size,
    string Provenance,
    string SchemaVersion,
    int ConsumerCount,
    IReadOnlyList<string> Consumers,
    string CreatedAtUtc);

/// <summary>
/// Content-addressed registry of shared geometry artifacts with reference counting. Two components may
/// share the same artifact; that never means they are the same component.
/// </summary>
public sealed class BridgeGeometryArtifactRegistry
{
    public const string SchemaVersionValue = "1.0.0";

    private static readonly UTF8Encoding Utf8 = new(false, true);

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly string _directory;

    public BridgeGeometryArtifactRegistry(string? directory = null)
    {
        _directory = string.IsNullOrWhiteSpace(directory)
            ? Path.Combine(BridgeSyncExecutionJournalStore.DefaultDirectory, "geometry-registry")
            : directory;
    }

    public bool TryRegister(BridgeGeometryRegistryEntry entry, out string error)
    {
        error = string.Empty;
        if (!IsSha256(entry.ArtifactSha256)
            || string.IsNullOrWhiteSpace(entry.PackageId)
            || string.IsNullOrWhiteSpace(entry.Format)
            || entry.Size < 0
            || string.IsNullOrWhiteSpace(entry.Provenance)
            || string.Equals(entry.Provenance, "unknown", StringComparison.OrdinalIgnoreCase)
            || !string.Equals(entry.SchemaVersion, SchemaVersionValue, StringComparison.Ordinal))
        {
            error = "The registry entry has unproven provenance or invalid metadata.";
            return false;
        }

        return Write(entry with
        {
            ArtifactSha256 = entry.ArtifactSha256.ToLowerInvariant(),
            CreatedAtUtc = string.IsNullOrWhiteSpace(entry.CreatedAtUtc)
                ? BridgeSyncHistory.FormatTimestamp(DateTimeOffset.UtcNow)
                : entry.CreatedAtUtc,
        }, out error);
    }

    public bool TryGet(string artifactSha256, out BridgeGeometryRegistryEntry? entry, out string error)
    {
        entry = null;
        error = string.Empty;
        if (!IsSha256(artifactSha256))
        {
            error = "The artifact hash is not a SHA-256 value.";
            return false;
        }

        var path = PathFor(artifactSha256);
        if (!File.Exists(path))
            return true;

        try
        {
            entry = JsonSerializer.Deserialize<BridgeGeometryRegistryEntry>(File.ReadAllText(path, Utf8), Options);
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
            error = "The registry entry is corrupt: " + ex.GetType().Name + ".";
            return false;
        }

        if (entry is null
            || !string.Equals(entry.SchemaVersion, SchemaVersionValue, StringComparison.Ordinal)
            || !string.Equals(entry.ArtifactSha256, artifactSha256, StringComparison.OrdinalIgnoreCase)
            || entry.Size < 0)
        {
            entry = null;
            error = "The registry entry is invalid.";
            return false;
        }

        return true;
    }

    public bool TryAddConsumer(
        string artifactSha256,
        string consumerId,
        out BridgeGeometryRegistryEntry? entry,
        out string error)
    {
        entry = null;
        if (!TryGet(artifactSha256, out var existing, out error))
            return false;
        if (existing is null)
        {
            error = "The registry entry is missing.";
            return false;
        }

        var consumers = existing.Consumers
            .Concat(new[] { consumerId })
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var updated = existing with { Consumers = consumers, ConsumerCount = consumers.Length };
        if (!Write(updated, out error))
            return false;
        entry = updated;
        return true;
    }

    public bool TryReleaseConsumer(
        string artifactSha256,
        string consumerId,
        out BridgeGeometryRegistryEntry? entry,
        out string error)
    {
        entry = null;
        if (!TryGet(artifactSha256, out var existing, out error))
            return false;
        if (existing is null)
        {
            error = "The registry entry is missing.";
            return false;
        }

        if (!existing.Consumers.Contains(consumerId, StringComparer.Ordinal))
        {
            error = "The consumer is not registered.";
            return false;
        }

        var consumers = existing.Consumers
            .Where(item => !string.Equals(item, consumerId, StringComparison.Ordinal))
            .ToArray();
        var updated = existing with { Consumers = consumers, ConsumerCount = consumers.Length };
        if (!Write(updated, out error))
            return false;
        entry = updated;
        return true;
    }

    public bool CleanupUnused(out int removed, out string error)
    {
        removed = 0;
        error = string.Empty;
        if (!Directory.Exists(_directory))
            return true;

        foreach (var path in Directory.EnumerateFiles(_directory, "*.json"))
        {
            var sha = Path.GetFileNameWithoutExtension(path);
            if (!TryGet(sha, out var entry, out var readError))
            {
                error = readError;
                continue;
            }

            if (entry is not null && entry.ConsumerCount <= 0)
            {
                try
                {
                    File.Delete(path);
                    removed++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    error = "The unused registry entry could not be removed: " + ex.GetType().Name + ".";
                }
            }
        }

        return string.IsNullOrWhiteSpace(error);
    }

    private bool Write(BridgeGeometryRegistryEntry entry, out string error)
    {
        error = string.Empty;
        try
        {
            Directory.CreateDirectory(_directory);
            var path = PathFor(entry.ArtifactSha256);
            var temporary = path + ".tmp-" + Guid.NewGuid().ToString("N");
            File.WriteAllText(temporary, JsonSerializer.Serialize(entry, Options), Utf8);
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
            error = "The registry entry could not be written: " + ex.GetType().Name + ".";
            return false;
        }
    }

    private string PathFor(string artifactSha256) =>
        Path.Combine(_directory, artifactSha256.ToLowerInvariant() + ".json");

    private static bool IsSha256(string? value) =>
        value is not null && value.Length == 64 && value.All(item => Uri.IsHexDigit(item));
}

/// <summary>Status of one prepared geometry artifact.</summary>
public enum BridgePreparationStatus
{
    Prepared,
    Reused,
    Failed,
    Cancelled,
    Uncertain,
    Invalidated,
}

/// <summary>Result of preparing one geometry artifact.</summary>
public sealed record BridgePreparedGeometryArtifact(
    string ArtifactId,
    string SourceArtifactFingerprint,
    string PackageId,
    string GeometryFingerprint,
    string PreparationVersion,
    string OutputFormat,
    long OutputSize,
    string OutputFingerprint,
    BridgePreparationStatus Status,
    string CreatedAtUtc,
    string Provenance,
    string? Diagnostic,
    string SourceSha256 = "",
    string PreparedSha256 = "",
    long SourceSize = 0,
    string KernelIdentity = "",
    string KernelVersion = "",
    string StepSchema = "",
    string Units = "",
    int BodyCount = 0,
    string BoundingBox = "",
    string ValidationStatus = "");

/// <summary>Persists prepared artifacts and decides whether an existing result is reusable.</summary>
public sealed class BridgePreparedGeometryArtifactStore
{
    public const string PreparationVersionValue = "1.0.0";

    public const string SchemaVersionValue = "1.0.0";

    private static readonly UTF8Encoding Utf8 = new(false, true);

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly string _directory;

    public BridgePreparedGeometryArtifactStore(string? directory = null)
    {
        _directory = string.IsNullOrWhiteSpace(directory)
            ? Path.Combine(BridgeSyncExecutionJournalStore.DefaultDirectory, "prepared")
            : directory;
    }

    public string DirectoryPath => _directory;

    public static string IdFor(string artifactFingerprint) =>
        "prepared-" + artifactFingerprint[..Math.Min(16, artifactFingerprint.Length)];

    /// <summary>Reuse requires the same source/geometry fingerprints, preparation version and provenance.</summary>
    public static bool IsReusable(
        BridgePreparedGeometryArtifact? artifact,
        BridgePreparationTask task) =>
        artifact is not null
        && artifact.Status is BridgePreparationStatus.Prepared or BridgePreparationStatus.Reused
        && string.Equals(artifact.SourceArtifactFingerprint, task.ArtifactFingerprint, StringComparison.Ordinal)
        && string.Equals(artifact.GeometryFingerprint, task.GeometryFingerprint, StringComparison.Ordinal)
        && string.Equals(artifact.PreparationVersion, PreparationVersionValue, StringComparison.Ordinal)
        && !string.IsNullOrWhiteSpace(artifact.Provenance)
        && !string.Equals(artifact.Provenance, "unknown", StringComparison.OrdinalIgnoreCase);

    public bool TryGet(string artifactId, out BridgePreparedGeometryArtifact? artifact, out string error)
    {
        artifact = null;
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(artifactId))
        {
            error = "The prepared artifact id is missing.";
            return false;
        }

        var path = Path.Combine(_directory, artifactId + ".json");
        if (!File.Exists(path))
            return true;

        try
        {
            artifact = JsonSerializer.Deserialize<BridgePreparedGeometryArtifact>(File.ReadAllText(path, Utf8), Options);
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
            error = "The prepared artifact is corrupt: " + ex.GetType().Name + ".";
            return false;
        }

        if (artifact is null
            || !string.Equals(artifact.PreparationVersion, PreparationVersionValue, StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(artifact.OutputFingerprint)
            || string.IsNullOrWhiteSpace(artifact.Provenance)
            || string.Equals(artifact.Provenance, "unknown", StringComparison.OrdinalIgnoreCase))
        {
            artifact = null;
            error = "The prepared artifact is invalid or has unproven provenance.";
            return false;
        }

        if (!string.IsNullOrWhiteSpace(artifact.PreparedSha256))
        {
            if (!TryGetContent(artifactId, out var content, out var contentError))
            {
                artifact = null;
                error = contentError;
                return false;
            }

            var actual = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(content))
                .ToLowerInvariant();
            if (!string.Equals(actual, artifact.PreparedSha256, StringComparison.OrdinalIgnoreCase))
            {
                artifact = null;
                error = "The prepared artifact content hash does not match its metadata.";
                return false;
            }
        }

        return true;
    }

    public IReadOnlyList<BridgePreparedGeometryArtifact> List(string? packageId, out string error)
    {
        error = string.Empty;
        var result = new List<BridgePreparedGeometryArtifact>();
        if (!Directory.Exists(_directory))
            return result;

        foreach (var path in Directory.EnumerateFiles(_directory, "*.json"))
        {
            var artifactId = Path.GetFileNameWithoutExtension(path);
            var artifact = TryGet(artifactId, out var item, out var readError);
            if (!artifact || item is null)
            {
                error = string.IsNullOrWhiteSpace(error) ? readError : error;
                continue;
            }

            if (string.IsNullOrWhiteSpace(packageId)
                || string.Equals(item.PackageId, packageId, StringComparison.Ordinal))
            {
                result.Add(item);
            }
        }

        return result
            .OrderBy(item => item.ArtifactId, StringComparer.Ordinal)
            .ToArray();
    }

    public bool TryWrite(BridgePreparedGeometryArtifact artifact, out string error) =>
        TryWrite(artifact, null, out error);

    /// <summary>
    /// Writes the prepared STEP content and metadata atomically. Content is moved into place before
    /// metadata, so a metadata record never points at a missing/incomplete content file.
    /// </summary>
    public bool TryWrite(BridgePreparedGeometryArtifact artifact, byte[]? content, out string error)
    {
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(artifact.ArtifactId)
            || string.IsNullOrWhiteSpace(artifact.OutputFingerprint)
            || !string.Equals(artifact.PreparationVersion, PreparationVersionValue, StringComparison.Ordinal))
        {
            error = "The prepared artifact has invalid metadata.";
            return false;
        }

        if (content is not null && artifact.PreparedSha256.Length > 0)
        {
            var actual = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(content))
                .ToLowerInvariant();
            if (!string.Equals(actual, artifact.PreparedSha256, StringComparison.OrdinalIgnoreCase))
            {
                error = "The prepared content hash does not match the artifact metadata.";
                return false;
            }
        }

        var gate = WriteGates.GetOrAdd(artifact.ArtifactId, _ => new object());
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                lock (gate)
                {
                    Directory.CreateDirectory(_directory);
                    if (content is not null)
                    {
                        var contentPath = ContentPathFor(artifact.ArtifactId);
                        var temporaryContent = contentPath + ".tmp-" + Guid.NewGuid().ToString("N");
                        File.WriteAllBytes(temporaryContent, content);
                        File.Move(temporaryContent, contentPath, overwrite: true);
                    }

                    var path = Path.Combine(_directory, artifact.ArtifactId + ".json");
                    var temporary = path + ".tmp-" + Guid.NewGuid().ToString("N");
                    File.WriteAllText(temporary, JsonSerializer.Serialize(artifact, Options), Utf8);
                    File.Move(temporary, path, overwrite: true);
                }

                return true;
            }
            catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && attempt < 3)
            {
                Thread.Sleep(20);
            }
            catch (Exception ex) when (ex is IOException
                                           or UnauthorizedAccessException
                                           or System.Security.SecurityException
                                           or ArgumentException
                                           or NotSupportedException
                                           or PathTooLongException)
            {
                error = "The prepared artifact could not be written: " + ex.GetType().Name + ".";
                return false;
            }
        }
    }

    public bool TryGetContentPath(string artifactId, out string path, out string error)
    {
        path = ContentPathFor(artifactId);
        error = File.Exists(path) ? string.Empty : "The prepared artifact content is missing.";
        return error.Length == 0;
    }

    public bool TryGetContent(string artifactId, out byte[] content, out string error)
    {
        content = Array.Empty<byte>();
        error = string.Empty;
        var path = ContentPathFor(artifactId);
        if (!File.Exists(path))
        {
            error = "The prepared artifact content is missing.";
            return false;
        }

        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            content = memory.ToArray();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error = "The prepared artifact content could not be read: " + ex.GetType().Name + ".";
            return false;
        }
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, object> WriteGates =
        new(StringComparer.Ordinal);

    private string ContentPathFor(string artifactId) =>
        Path.Combine(_directory, artifactId + ".step");
}

/// <summary>Outcome of one preparation task (shared artifacts fan out to every consumer).</summary>
public sealed record BridgePreparationTaskResult(
    string TaskId,
    string ArtifactFingerprint,
    BridgePreparationStatus Status,
    string? OutputFingerprint,
    long OutputSize,
    string? Diagnostic,
    double DurationMs);

/// <summary>Measured result of one preparation run.</summary>
public sealed record BridgePreparationRunResult(
    IReadOnlyList<BridgePreparationTaskResult> Results,
    int MaxDegreeOfParallelism,
    int EffectiveParallelism,
    int UniqueTaskCount,
    int DeduplicatedCount,
    bool AllPrepared,
    string ManifestFingerprint,
    double TotalDurationMs,
    int RetriedTasks);

/// <summary>
/// Bounded parallel preparation of independent geometry artifacts. It never calls SOLIDWORKS: the
/// executor is a pure delegate and the CAD execution path stays sequential.
/// </summary>
public sealed class BridgeGeometryPreparationScheduler
{
    private readonly int _maxDegreeOfParallelism;
    private readonly Func<BridgePreparationTask, CancellationToken, BridgePreparedGeometryArtifact>? _executor;
    private readonly TimeSpan _taskTimeout;
    private readonly int _retryCount;

    public BridgeGeometryPreparationScheduler(
        int maxDegreeOfParallelism = 2,
        Func<BridgePreparationTask, CancellationToken, BridgePreparedGeometryArtifact>? executor = null,
        TimeSpan? taskTimeout = null,
        int retryCount = 1)
    {
        _maxDegreeOfParallelism = Math.Max(1, maxDegreeOfParallelism);
        _executor = executor;
        _taskTimeout = taskTimeout ?? TimeSpan.FromSeconds(30);
        _retryCount = Math.Max(0, retryCount);
    }

    public int MaxDegreeOfParallelism => _maxDegreeOfParallelism;

    public BridgePreparationRunResult Run(
        IReadOnlyList<BridgePreparationTask> tasks,
        CancellationToken cancellationToken = default)
    {
        var started = DateTimeOffset.UtcNow;
        var unique = tasks
            .GroupBy(item => item.ArtifactFingerprint, StringComparer.Ordinal)
            .Select(group => group.First())
            .OrderBy(item => item.ArtifactFingerprint, StringComparer.Ordinal)
            .ToArray();
        var results = new ConcurrentDictionary<string, BridgePreparationTaskResult>(StringComparer.Ordinal);
        var effective = 0;
        var maxEffective = 0;
        var retried = 0;
        using var semaphore = new SemaphoreSlim(_maxDegreeOfParallelism);
        var workers = unique.Select(task => Task.Run(async () =>
        {
            await semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
            var active = Interlocked.Increment(ref effective);
            UpdateMax(ref maxEffective, active);
            try
            {
                var result = await PrepareWithRetryAsync(task, cancellationToken, () => Interlocked.Increment(ref retried))
                    .ConfigureAwait(false);
                results[task.ArtifactFingerprint] = result with { TaskId = task.TaskId };
            }
            finally
            {
                Interlocked.Decrement(ref effective);
                semaphore.Release();
            }
        }, cancellationToken)).ToArray();

        try
        {
            Task.WaitAll(workers, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            foreach (var task in unique)
            {
                results.TryAdd(task.ArtifactFingerprint, new BridgePreparationTaskResult(
                    task.TaskId, task.ArtifactFingerprint, BridgePreparationStatus.Cancelled,
                    null, 0, "cancelled", 0));
            }
        }

        var taskResults = tasks
            .Select(task =>
            {
                var uniqueResult = results.GetValueOrDefault(task.ArtifactFingerprint);
                if (uniqueResult is null)
                {
                    return new BridgePreparationTaskResult(
                        task.TaskId, task.ArtifactFingerprint, BridgePreparationStatus.Uncertain,
                        null, 0, "no result was recorded", 0);
                }

                return uniqueResult with { TaskId = task.TaskId };
            })
            .ToArray();
        var manifest = BridgeSyncPreviewFingerprints.Hash(
            taskResults
                .Select(item => item.ArtifactFingerprint + ":" + item.Status + ":" + (item.OutputFingerprint ?? "-"))
                .OrderBy(item => item, StringComparer.Ordinal)
                .ToArray());
        var allPrepared = taskResults.All(item =>
            item.Status is BridgePreparationStatus.Prepared or BridgePreparationStatus.Reused);
        return new BridgePreparationRunResult(
            taskResults,
            _maxDegreeOfParallelism,
            maxEffective,
            unique.Length,
            tasks.Count - unique.Length,
            allPrepared,
            manifest,
            (DateTimeOffset.UtcNow - started).TotalMilliseconds,
            retried);
    }

    private async Task<BridgePreparationTaskResult> PrepareWithRetryAsync(
        BridgePreparationTask task,
        CancellationToken cancellationToken,
        Action onRetry)
    {
        var attempt = 0;
        while (true)
        {
            var started = DateTimeOffset.UtcNow;
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                var executor = _executor ?? DefaultPrepare;
                var work = Task.Run(() => executor(task, timeout.Token), timeout.Token);
                var delay = Task.Delay(_taskTimeout, timeout.Token);
                var completed = await Task.WhenAny(work, delay).ConfigureAwait(false);
                if (completed != work)
                {
                    _ = work.ContinueWith(
                        item => _ = item.Exception,
                        CancellationToken.None,
                        TaskContinuationOptions.OnlyOnFaulted,
                        TaskScheduler.Default);
                    return new BridgePreparationTaskResult(
                        task.TaskId, task.ArtifactFingerprint, BridgePreparationStatus.Uncertain,
                        null, 0, "timeout", (DateTimeOffset.UtcNow - started).TotalMilliseconds);
                }

                var artifact = await work.ConfigureAwait(false);
                return new BridgePreparationTaskResult(
                    task.TaskId,
                    task.ArtifactFingerprint,
                    artifact.Status,
                    artifact.OutputFingerprint,
                    artifact.OutputSize,
                    artifact.Diagnostic,
                    (DateTimeOffset.UtcNow - started).TotalMilliseconds);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return new BridgePreparationTaskResult(
                    task.TaskId, task.ArtifactFingerprint, BridgePreparationStatus.Cancelled,
                    null, 0, "cancelled", (DateTimeOffset.UtcNow - started).TotalMilliseconds);
            }
            catch (OperationCanceledException)
            {
                return new BridgePreparationTaskResult(
                    task.TaskId, task.ArtifactFingerprint, BridgePreparationStatus.Uncertain,
                    null, 0, "timeout", (DateTimeOffset.UtcNow - started).TotalMilliseconds);
            }
            catch (Exception ex)
            {
                if (!task.Idempotent || attempt >= _retryCount)
                {
                    return new BridgePreparationTaskResult(
                        task.TaskId, task.ArtifactFingerprint, BridgePreparationStatus.Failed,
                        null, 0, ex.GetType().Name, (DateTimeOffset.UtcNow - started).TotalMilliseconds);
                }

                attempt++;
                onRetry();
            }
        }
    }

    private static void UpdateMax(ref int target, int value)
    {
        while (true)
        {
            var current = Volatile.Read(ref target);
            if (value <= current)
                return;
            if (Interlocked.CompareExchange(ref target, value, current) == current)
                return;
        }
    }

    private static BridgePreparedGeometryArtifact DefaultPrepare(
        BridgePreparationTask task,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var outputFingerprint = BridgeSyncPreviewFingerprints.Hash(
            "prepared",
            task.ArtifactFingerprint,
            task.GeometryFingerprint,
            BridgePreparedGeometryArtifactStore.PreparationVersionValue);
        return new BridgePreparedGeometryArtifact(
            BridgePreparedGeometryArtifactStore.IdFor(task.ArtifactFingerprint),
            task.ArtifactFingerprint,
            task.PackageId,
            task.GeometryFingerprint,
            BridgePreparedGeometryArtifactStore.PreparationVersionValue,
            "StepAp214",
            0,
            outputFingerprint,
            BridgePreparationStatus.Prepared,
            BridgeSyncHistory.FormatTimestamp(DateTimeOffset.UtcNow),
            "package-artifact-sha256",
            null);
    }
}
