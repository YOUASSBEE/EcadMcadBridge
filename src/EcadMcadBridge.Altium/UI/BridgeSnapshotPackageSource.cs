using EcadMcadBridge.Core.Snapshots;

namespace EcadMcadBridge.Altium.UI;

/// <summary>
/// Package to revision conversion used by the exchange screen. Tests replace it with a deterministic
/// implementation so the presenter can be exercised without writing a real Exchange Package.
/// </summary>
public interface IBridgeSnapshotPackageSource
{
    BridgeSnapshotPackageReadResult Read(
        string packageDirectory,
        string projectName,
        string boardName,
        string exportStatus,
        string? comment,
        DateTimeOffset createdAt);
}

/// <summary>Default source: reads the Core Exchange Package that the export pipeline just wrote.</summary>
public sealed class BridgeSnapshotPackageSource : IBridgeSnapshotPackageSource
{
    public static BridgeSnapshotPackageSource Default { get; } = new();

    public BridgeSnapshotPackageReadResult Read(
        string packageDirectory,
        string projectName,
        string boardName,
        string exportStatus,
        string? comment,
        DateTimeOffset createdAt) =>
        BridgeSnapshotPackageReader.Read(
            packageDirectory, projectName, boardName, exportStatus, comment, createdAt);
}
