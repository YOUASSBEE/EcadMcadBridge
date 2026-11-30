using System.Runtime.InteropServices;
using DXP;
using EcadMcadBridge.Altium.Application;

namespace CSharpPlugin
{
    [ClassInterface(ClassInterfaceType.AutoDispatch)]
    public partial class BridgeServerModule : ServerModule
    {
        public const string ServerName = "EcadMcadBridge";

        public BridgeServerModule(IClient client, string moduleName)
            : base(client, moduleName)
        {
            BridgeLogger.Write("INFO", "BOOTSTRAP_MODULE", "module=" + moduleName);
            RegisterViews(client);
        }

        partial void RegisterViews(IClient client);

        protected override void InitializeCommands()
        {
            var launcher = (CommandLauncher)CommandLauncher;
            launcher.RegisterCommand(
                ExportSmokeSnapshotHandler.CommandName,
                ExportSmokeSnapshotHandler.Execute,
                ExportSmokeSnapshotHandler.GetState);
            launcher.RegisterCommand(
                ExportBoardSnapshotHandler.CommandName,
                ExportBoardSnapshotHandler.Execute,
                ExportBoardSnapshotHandler.GetState);
            launcher.RegisterCommand(
                BridgePanelCommands.OpenPanelCommand,
                BridgePanelCommands.ExecuteOpenPanel,
                BridgePanelCommands.GetState);
            launcher.RegisterCommand(
                BridgePanelCommands.RefreshCommand,
                BridgePanelCommands.ExecuteRefresh,
                BridgePanelCommands.GetState);
            launcher.RegisterCommand(
                BridgePanelCommands.PrepareGeometryCommand,
                BridgePanelCommands.ExecutePrepareGeometry,
                BridgePanelCommands.GetState);
            launcher.RegisterCommand(
                BridgePanelCommands.RefreshPreviewCommand,
                BridgePanelCommands.ExecuteRefreshPreview,
                BridgePanelCommands.GetState);
            launcher.RegisterCommand(
                BridgePanelCommands.PreviewSelectedCommand,
                BridgePanelCommands.ExecutePreviewSelected,
                BridgePanelCommands.GetState);
            launcher.RegisterCommand(
                BridgePanelCommands.SynchronizeCommand,
                BridgePanelCommands.ExecuteSynchronize,
                BridgePanelCommands.GetState);
            launcher.RegisterCommand(
                BridgePanelCommands.CancelCommand,
                BridgePanelCommands.ExecuteCancel,
                BridgePanelCommands.GetState);
            launcher.RegisterCommand(
                BridgePanelCommands.ReconcileCommand,
                BridgePanelCommands.ExecuteReconcile,
                BridgePanelCommands.GetState);
            launcher.RegisterCommand(
                BridgePanelCommands.OpenReportCommand,
                BridgePanelCommands.ExecuteOpenReport,
                BridgePanelCommands.GetState);
            BridgeLogger.Write(
                "INFO",
                "BOOTSTRAP_COMMANDS",
                "commands=" + ExportSmokeSnapshotHandler.CommandName + "," +
                ExportBoardSnapshotHandler.CommandName + "," +
                BridgePanelCommands.OpenPanelCommand + "," +
                BridgePanelCommands.RefreshCommand + "," +
                BridgePanelCommands.PrepareGeometryCommand + "," +
                BridgePanelCommands.RefreshPreviewCommand + "," +
                BridgePanelCommands.PreviewSelectedCommand + "," +
                BridgePanelCommands.SynchronizeCommand + "," +
                BridgePanelCommands.CancelCommand + "," +
                BridgePanelCommands.ReconcileCommand + "," +
                BridgePanelCommands.OpenReportCommand);
        }

        protected override IServerDocument NewDocumentInstance(string kind, string fileName) => null!;
    }
}
