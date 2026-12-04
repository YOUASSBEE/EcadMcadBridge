namespace EcadMcadBridge.Altium.UI;

/// <summary>
/// Board side of the panel. Implemented in-process through the existing Altium adapter; no SOLIDWORKS
/// or MCAD type crosses this boundary.
/// </summary>
public interface IBridgeBoardSource
{
    Task<BridgeBoardSnapshot> ReadAsync(CancellationToken cancellationToken);

    Task<BridgePackageExport> ExportAsync(CancellationToken cancellationToken);
}

/// <summary>
/// MCAD side of the panel. Implemented by the process boundary that runs the existing SOLIDWORKS
/// services; the Altium add-in never references SOLIDWORKS interop.
/// </summary>
public interface IBridgeUiBackend
{
    Task<BridgeSolidWorksStatus> GetStatusAsync(string? assemblyPath, CancellationToken cancellationToken);

    Task<BridgePreviewData> GetPreviewAsync(
        string packageDirectory,
        string assemblyPath,
        IReadOnlyList<string> excludedDesignators,
        CancellationToken cancellationToken);

    Task<BridgeInitialImportData> InitialImportAsync(
        string packageDirectory,
        string assemblyPath,
        CancellationToken cancellationToken,
        Action<string>? progress = null);

    Task<BridgePreparationData> PrepareAsync(
        string previewJsonPath,
        IReadOnlyList<string> designators,
        CancellationToken cancellationToken);

    Task<BridgeApplyData> ApplyAsync(
        string assemblyPath,
        string previewJsonPath,
        IReadOnlyList<string> excludedDesignators,
        CancellationToken cancellationToken,
        Action<BridgeApplyProgress>? progress = null);

    Task<BridgeReconcileData> ReconcileAsync(
        string assemblyPath,
        string previewJsonPath,
        CancellationToken cancellationToken);
}

/// <summary>Creates the process backend for a resolved CLI executable without restarting Altium.</summary>
public interface IBridgeUiBackendFactory
{
    IBridgeUiBackend Create(string executable);
}

/// <summary>Result of one external Bridge command invocation.</summary>
public sealed record BridgeCliResult(int ExitCode, string StandardOutput, string StandardError);

/// <summary>Runs one external Bridge command. Tests replace it with a deterministic fake.</summary>
public interface IBridgeCliRunner
{
    Task<BridgeCliResult> RunAsync(
        string executable,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken,
        Action<string>? onLine = null);
}

/// <summary>Opens an operator report without touching CAD.</summary>
public interface IBridgeReportLauncher
{
    bool TryOpen(string path, out string error);
}
