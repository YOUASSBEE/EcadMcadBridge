using EcadMcadBridge.Core.Packaging;
using EcadMcadBridge.Core.Snapshots;

namespace EcadMcadBridge.Altium.UI;

/// <summary>
/// Turns a freshly written Exchange Package into the immutable revision data of the snapshot history.
/// It only reads Core package files; no CAD API is involved.
/// </summary>
internal static class BridgeSnapshotPackageReader
{
    public static BridgeSnapshotPackageReadResult Read(
        string packageDirectory,
        string projectName,
        string boardName,
        string exportStatus,
        string? comment,
        DateTimeOffset createdAt)
    {
        var read = ExchangePackageReader.Read(packageDirectory);
        if (!read.IsSuccess || read.Manifest is null || read.Snapshot is null)
        {
            var message = read.Errors.Count > 0
                ? read.Errors[0].Code + ": " + read.Errors[0].Message
                : "The Exchange Package could not be read.";
            return new BridgeSnapshotPackageReadResult(false, message, null);
        }

        var componentCount = read.Snapshot.Components.Count;
        var withGeometry = read.Models is null
            ? 0
            : read.Models.Components.Count(entry =>
                entry.Bodies.Any(body => !string.IsNullOrWhiteSpace(body.AssetPath)));
        var geometryStatus = componentCount == 0 || withGeometry == 0
            ? BoardSnapshotRevision.MissingGeometry
            : withGeometry >= componentCount
                ? BoardSnapshotRevision.PreparedGeometry
                : BoardSnapshotRevision.PartialGeometry;

        return new BridgeSnapshotPackageReadResult(true, "ok", new BoardSnapshotRevisionDraft
        {
            CreatedAtUtc = createdAt,
            ProjectName = projectName,
            BoardName = boardName,
            DocumentSha256 = read.Manifest.Source.DocumentSha256,
            ContentFingerprint = BoardSnapshotFingerprint.Compute(read.Snapshot),
            ComponentCount = componentCount,
            ComponentsWithGeometry = withGeometry,
            GeometryStatus = geometryStatus,
            Comment = BoardSnapshotRevisionStore.NormalizeComment(comment),
            PackageId = read.Manifest.PackageId,
            ExportStatus = exportStatus,
        });
    }
}
