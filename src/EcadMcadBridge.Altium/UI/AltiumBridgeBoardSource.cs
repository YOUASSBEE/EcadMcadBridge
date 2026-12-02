using System.IO;
using DXP;
using EcadMcadBridge.Altium.Adapter;
using EcadMcadBridge.Altium.Application;
using EcadMcadBridge.Core.Snapshots;

namespace EcadMcadBridge.Altium.UI;

/// <summary>
/// Reads the active PCB and exports the Exchange Package through the existing Altium adapter and
/// export pipeline. This is the only place where the panel touches the Altium SDK.
/// </summary>
public sealed class AltiumBridgeBoardSource : IBridgeBoardSource
{
    private readonly Func<IServerDocumentView?> _view;

    public AltiumBridgeBoardSource(Func<IServerDocumentView?> view)
    {
        _view = view ?? throw new ArgumentNullException(nameof(view));
    }

    public Task<BridgeBoardSnapshot> ReadAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = AltiumBoardSnapshotAdapter.Read(_view());
        var boardPath = ResolveBoardPath(result.Board.GetState_FileName(),
            result.Snapshot.Source.DocumentFileName);
        var projectName = string.IsNullOrWhiteSpace(boardPath)
            ? result.Snapshot.Source.DocumentFileName ?? string.Empty
            : Path.GetFileNameWithoutExtension(boardPath);
        var components = result.Snapshot.Components
            .Select(component => new BridgeBoardComponent(
                component.Designator,
                component.Id,
                component.Footprint ?? string.Empty,
                component.Placement.Side?.ToString() ?? "Unknown",
                component.Placement.Position.XMm,
                component.Placement.Position.YMm,
                component.Placement.RotationDeg,
                component.SourceUniqueId ?? string.Empty,
                component.Comment ?? string.Empty))
            .ToArray();
        return Task.FromResult(new BridgeBoardSnapshot(projectName, boardPath, components,
            result.Warnings.ToArray(), BoardSnapshotFingerprint.Compute(result.Snapshot)));
    }

    public Task<BridgePackageExport> ExportAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var view = _view();
        if (view is null)
            return Task.FromResult(new BridgePackageExport(false, null, "No active document."));
        string? packageDirectory = null;
        var (message, _) = ExportBoardSnapshotHandler.Export(
            view, parameters: null, onPackageWritten: path => packageDirectory = path,
            includeAllComponentsWhenSelectionEmpty: true);
        return Task.FromResult(new BridgePackageExport(
            packageDirectory is not null, packageDirectory, message));
    }

    private static string ResolveBoardPath(string? fileName, string? documentFileName)
    {
        var candidate = string.IsNullOrWhiteSpace(fileName) ? documentFileName : fileName;
        if (string.IsNullOrWhiteSpace(candidate))
            return string.Empty;
        try
        {
            return Path.GetFullPath(candidate);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return candidate;
        }
    }
}
