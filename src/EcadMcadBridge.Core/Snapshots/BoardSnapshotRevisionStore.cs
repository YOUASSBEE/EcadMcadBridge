using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace EcadMcadBridge.Core.Snapshots;

/// <summary>
/// Immutable side-car history of board snapshot revisions. Each revision is one file written with a
/// temporary file plus a non-overwriting move, so a crash can never leave a half-written revision and
/// an existing revision is never replaced. The store holds no CAD state and no synchronization state.
/// </summary>
public sealed class BoardSnapshotRevisionStore
{
    public const string EnvironmentVariable = "ECAD_MCAD_BRIDGE_SNAPSHOT_ROOT";

    public const string RevisionFilePrefix = "revision-";

    public const string RevisionFileExtension = ".json";

    public const int CommentLengthLimit = 500;

    private const int AppendAttemptLimit = 5;

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    private static readonly JsonSerializerOptions ReadOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = true,
    };

    public BoardSnapshotRevisionStore(string? root = null)
    {
        var resolved = root;
        if (string.IsNullOrWhiteSpace(resolved))
            resolved = Environment.GetEnvironmentVariable(EnvironmentVariable);
        if (string.IsNullOrWhiteSpace(resolved))
        {
            resolved = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "EcadMcadBridge",
                "SnapshotHistory");
        }

        Root = Path.GetFullPath(resolved);
    }

    public string Root { get; }

    /// <summary>Stable, path-free key for one Altium project and board pair.</summary>
    public static string ComputeBoardKey(string? projectName, string? boardName)
    {
        var text = (projectName ?? string.Empty).Trim().ToLowerInvariant() + "|" +
                   (boardName ?? string.Empty).Trim().ToLowerInvariant();
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(text));
        return Convert.ToHexString(hash).ToLowerInvariant()[..16];
    }

    public static bool IsValidBoardKey(string? boardKey) =>
        !string.IsNullOrWhiteSpace(boardKey)
        && boardKey.Length == 16
        && boardKey.All(character => character is >= '0' and <= '9' or >= 'a' and <= 'f');

    public string GetBoardDirectory(string boardKey)
    {
        if (!IsValidBoardKey(boardKey))
            throw new ArgumentException("The board key is invalid.", nameof(boardKey));
        return Path.Combine(Root, boardKey);
    }

    /// <summary>All revisions of one board, newest first. Unreadable files are skipped.</summary>
    public IReadOnlyList<BoardSnapshotRevision> Read(string boardKey)
    {
        if (!IsValidBoardKey(boardKey))
            return Array.Empty<BoardSnapshotRevision>();

        var directory = Path.Combine(Root, boardKey);
        if (!Directory.Exists(directory))
            return Array.Empty<BoardSnapshotRevision>();

        var revisions = new List<BoardSnapshotRevision>();
        foreach (var path in Directory.EnumerateFiles(directory, RevisionFilePrefix + "*" + RevisionFileExtension))
        {
            var revision = TryReadFile(path);
            if (revision is not null)
                revisions.Add(revision);
        }

        return revisions
            .OrderByDescending(item => item.Revision)
            .ThenByDescending(item => item.CreatedAtUtc)
            .ToArray();
    }

    public BoardSnapshotRevision? Latest(string boardKey) => Read(boardKey).FirstOrDefault();

    /// <summary>
    /// Appends a revision unless the board content is unchanged. An identical fingerprint returns the
    /// existing latest revision instead of creating a new one.
    /// </summary>
    public BoardSnapshotAppendResult Append(string boardKey, BoardSnapshotRevisionDraft draft)
    {
        if (!IsValidBoardKey(boardKey))
            return BoardSnapshotAppendResult.Failed("The board key is invalid.");
        if (draft is null)
            return BoardSnapshotAppendResult.Failed("No revision data was supplied.");
        if (string.IsNullOrWhiteSpace(draft.ContentFingerprint))
            return BoardSnapshotAppendResult.Failed("The board fingerprint is missing.");
        if (draft.CreatedAtUtc == default)
            return BoardSnapshotAppendResult.Failed("The revision timestamp is missing.");
        if (draft.PackageId == Guid.Empty)
            return BoardSnapshotAppendResult.Failed("The package id is missing.");

        var comment = NormalizeComment(draft.Comment);
        var directory = Path.Combine(Root, boardKey);
        try
        {
            Directory.CreateDirectory(directory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException
                                       or ArgumentException)
        {
            return BoardSnapshotAppendResult.Failed("The snapshot history folder is unavailable: " + ex.Message);
        }

        for (var attempt = 0; attempt < AppendAttemptLimit; attempt++)
        {
            var latest = Latest(boardKey);
            if (latest is not null && SameContent(latest, draft))
                return new BoardSnapshotAppendResult(
                    true,
                    false,
                    latest,
                    CommentReuseMessage(latest, comment));

            var next = (latest?.Revision ?? 0) + 1;
            var revision = new BoardSnapshotRevision
            {
                SnapshotId = Guid.NewGuid(),
                Revision = next,
                CreatedAtUtc = draft.CreatedAtUtc,
                ProjectName = draft.ProjectName.Trim(),
                BoardName = draft.BoardName.Trim(),
                DocumentSha256 = draft.DocumentSha256.Trim().ToLowerInvariant(),
                ContentFingerprint = draft.ContentFingerprint.Trim().ToLowerInvariant(),
                ComponentCount = draft.ComponentCount,
                ComponentsWithGeometry = draft.ComponentsWithGeometry,
                GeometryStatus = draft.GeometryStatus,
                Comment = comment,
                PackageId = draft.PackageId,
                ExportStatus = draft.ExportStatus.Trim(),
            };

            var path = Path.Combine(directory, FileName(next));
            if (File.Exists(path))
                continue;

            var temporary = path + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllText(temporary, JsonSerializer.Serialize(revision, WriteOptions));
                File.Move(temporary, path);
                return new BoardSnapshotAppendResult(true, true, revision, "Revision " + next + " created.");
            }
            catch (IOException) when (File.Exists(path))
            {
                // Another writer created the same revision number; retry against the new latest.
            }
            catch (IOException ex)
            {
                return BoardSnapshotAppendResult.Failed("The revision could not be written: " + ex.Message);
            }
            catch (UnauthorizedAccessException ex)
            {
                return BoardSnapshotAppendResult.Failed("The revision could not be written: " + ex.Message);
            }
            finally
            {
                TryDelete(temporary);
            }
        }

        return BoardSnapshotAppendResult.Failed(
            "The revision could not be written because the history kept changing.");
    }

    public static string NormalizeComment(string? comment)
    {
        var value = (comment ?? string.Empty).Replace("\r\n", "\n").Trim();
        if (value.Length > CommentLengthLimit)
            value = value[..CommentLengthLimit];
        return value;
    }

    private static bool SameContent(BoardSnapshotRevision latest, BoardSnapshotRevisionDraft draft) =>
        string.Equals(latest.ContentFingerprint, draft.ContentFingerprint.Trim(),
            StringComparison.OrdinalIgnoreCase)
        && latest.ComponentCount == draft.ComponentCount;

    private static string CommentReuseMessage(BoardSnapshotRevision latest, string comment)
    {
        if (string.Equals(latest.Comment, comment, StringComparison.Ordinal))
            return "The board is unchanged; revision " + latest.Revision + " is reused.";

        return "The board is unchanged; revision " + latest.Revision + " is reused and its comment " +
               "is kept because revisions are immutable.";
    }

    private static string FileName(int revision) =>
        RevisionFilePrefix + revision.ToString("D4", System.Globalization.CultureInfo.InvariantCulture) +
        RevisionFileExtension;

    private static BoardSnapshotRevision? TryReadFile(string path)
    {
        try
        {
            var revision = JsonSerializer.Deserialize<BoardSnapshotRevision>(
                File.ReadAllText(path), ReadOptions);
            return revision is { Revision: > 0 } ? revision : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
                                       or NotSupportedException or ArgumentException)
        {
            return null;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A leftover temporary file is harmless; the next append uses a new name.
        }
    }
}
