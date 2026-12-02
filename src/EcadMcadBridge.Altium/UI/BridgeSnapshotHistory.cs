using System.IO;
using EcadMcadBridge.Core.Packaging;
using EcadMcadBridge.Core.Snapshots;

namespace EcadMcadBridge.Altium.UI;

/// <summary>Revision data extracted from a freshly written Exchange Package.</summary>
public sealed record BridgeSnapshotPackageReadResult(
    bool IsSuccess,
    string Message,
    BoardSnapshotRevisionDraft? Draft);

/// <summary>
/// Side-car snapshot history used by the panel. Implemented over the Core revision store and the
/// runtime package root; tests replace it with a deterministic in-memory implementation.
/// </summary>
public interface IBridgeSnapshotHistory
{
    string BoardKey(string? projectName, string? boardName);

    IReadOnlyList<BoardSnapshotRevision> Read(string boardKey);

    BoardSnapshotAppendResult Append(string boardKey, BoardSnapshotRevisionDraft draft);

    /// <summary>Absolute package directory of one revision, or null when it is gone.</summary>
    string? ResolvePackageDirectory(string packageId);
}

/// <summary>Default history: immutable revision files under LocalAppData plus the runtime package root.</summary>
public sealed class BridgeSnapshotHistory : IBridgeSnapshotHistory
{
    private readonly BoardSnapshotRevisionStore _store;

    public BridgeSnapshotHistory(BoardSnapshotRevisionStore? store = null)
    {
        _store = store ?? new BoardSnapshotRevisionStore();
    }

    public static BridgeSnapshotHistory Default { get; } = new();

    public string Root => _store.Root;

    public string BoardKey(string? projectName, string? boardName) =>
        BoardSnapshotRevisionStore.ComputeBoardKey(projectName, boardName);

    public IReadOnlyList<BoardSnapshotRevision> Read(string boardKey) => _store.Read(boardKey);

    public BoardSnapshotAppendResult Append(string boardKey, BoardSnapshotRevisionDraft draft) =>
        _store.Append(boardKey, draft);

    public string? ResolvePackageDirectory(string packageId)
    {
        if (!Guid.TryParse(packageId, out var id))
            return null;
        var root = PackageRootResolver.Resolve();
        if (!root.IsSuccess || root.Root is null)
            return null;
        var directory = Path.Combine(root.Root, id.ToString("D"));
        return Directory.Exists(directory) ? directory : null;
    }
}
