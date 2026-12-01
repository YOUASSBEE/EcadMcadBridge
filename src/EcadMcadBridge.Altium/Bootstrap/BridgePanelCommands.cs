using System.Windows.Forms;
using DXP;
using EcadMcadBridge.Altium.Application;
using EcadMcadBridge.Altium.UI;

namespace CSharpPlugin
{
    /// <summary>
    /// Command handlers registered in the existing ServerModule command launcher. Every command delegates
    /// to the single panel presenter; no command owns synchronization state.
    /// </summary>
    internal static class BridgePanelCommands
    {
        public const string RefreshCommand = "BridgeRefresh";
        public const string OpenPanelCommand = "BridgeOpenPanel";
        public const string PrepareGeometryCommand = "BridgePrepareGeometry";
        public const string RefreshPreviewCommand = "BridgeRefreshPreview";
        public const string PreviewSelectedCommand = "BridgePreviewSelected";
        public const string SynchronizeCommand = "BridgeSynchronize";
        public const string CancelCommand = "BridgeCancel";
        public const string ReconcileCommand = "BridgeReconcile";
        public const string OpenReportCommand = "BridgeOpenReport";

        public static void ExecuteRefresh(IServerDocumentView view, ref string parameters)
        {
            BridgeLogger.Write("INFO", "COMMAND_INVOKED", RefreshCommand);
            BridgePanelHost.Run(presenter => presenter.RefreshAsync());
        }

        public static void ExecuteOpenPanel(IServerDocumentView view, ref string parameters)
        {
            BridgeLogger.Write("INFO", "COMMAND_INVOKED", OpenPanelCommand);
            BridgePanelHost.Show(notify: true);
        }

        public static void ExecutePrepareGeometry(IServerDocumentView view, ref string parameters) =>
            BridgePanelHost.Run(presenter => presenter.PrepareGeometryAsync(presenter.SelectedDesignators));

        public static void ExecuteRefreshPreview(IServerDocumentView view, ref string parameters) =>
            BridgePanelHost.Run(presenter => presenter.RefreshPreviewAsync());

        public static void ExecutePreviewSelected(IServerDocumentView view, ref string parameters) =>
            BridgePanelHost.Run(presenter => presenter.RefreshSelectedPreviewAsync());

        public static void ExecuteSynchronize(IServerDocumentView view, ref string parameters) =>
            BridgePanelHost.Run(presenter =>
            {
                var snapshot = presenter.Snapshot;
                if (!snapshot.CanSynchronize)
                {
                    DXP.Utils.ShowWarning(
                        "Synchronization is blocked. Review the preview and blocked reasons in the panel.",
                        BridgePanelForm.Caption);
                    return;
                }

                var counts = snapshot.Changes
                    .GroupBy(item => item.GroupText)
                    .OrderBy(group => group.Key, StringComparer.Ordinal)
                    .Select(group => group.Key + ": " + group.Count());
                var text = "Apply the change set?" + Environment.NewLine + Environment.NewLine +
                           string.Join(Environment.NewLine, counts) +
                           Environment.NewLine + Environment.NewLine + snapshot.SyncSummary;
                if (MessageBox.Show(text, BridgePanelForm.Caption, MessageBoxButtons.YesNo,
                        MessageBoxIcon.Question) != DialogResult.Yes)
                    return;
                _ = presenter.SynchronizeAsync();
            });

        public static void ExecuteCancel(IServerDocumentView view, ref string parameters) =>
            BridgePanelHost.Run(presenter => presenter.Cancel());

        public static void ExecuteReconcile(IServerDocumentView view, ref string parameters) =>
            BridgePanelHost.Run(presenter => presenter.ReconcileAsync());

        public static void ExecuteOpenReport(IServerDocumentView view, ref string parameters) =>
            BridgePanelHost.Run(presenter => presenter.OpenReport());

        public static void GetState(
            IServerDocumentView view,
            ref string parameters,
            ref bool enabled,
            ref bool @checked,
            ref bool visible,
            ref string caption,
            ref string imageFile)
        {
            enabled = true;
            visible = true;
        }
    }
}
