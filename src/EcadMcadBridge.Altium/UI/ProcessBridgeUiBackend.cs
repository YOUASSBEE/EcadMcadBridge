using System.Diagnostics;
using System.IO;

namespace EcadMcadBridge.Altium.UI;

/// <summary>Runs the existing SOLIDWORKS command boundary as a separate process.</summary>
public sealed class ProcessBridgeCliRunner : IBridgeCliRunner
{
    public async Task<BridgeCliResult> RunAsync(
        string executable,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(executable) || !File.Exists(executable))
            throw new BridgeUiException("The Bridge command executable was not found: " + executable);

        var startInfo = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(executable) ?? Environment.CurrentDirectory,
        };
        foreach (var argument in arguments)
            startInfo.ArgumentList.Add(argument);

        using var process = new Process { StartInfo = startInfo };
        try
        {
            if (!process.Start())
                throw new BridgeUiException("The Bridge command process could not be started.");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            throw new BridgeUiException("The Bridge command process could not be started: " + ex.Message);
        }

        var stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderr = process.StandardError.ReadToEndAsync(cancellationToken);
        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            TryKill(process);
            throw;
        }

        return new BridgeCliResult(process.ExitCode, await stdout.ConfigureAwait(false),
            await stderr.ConfigureAwait(false));
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch
        {
            // Best effort; the caller reports cancellation.
        }
    }
}

/// <summary>
/// Process-based MCAD boundary. It invokes the existing SOLIDWORKS command surface and parses its
/// JSON contracts; it contains no SOLIDWORKS interop and no synchronization logic.
/// </summary>
public sealed class ProcessBridgeUiBackend : IBridgeUiBackend
{
    private readonly string _executable;
    private readonly string _outputRoot;
    private readonly IBridgeCliRunner _runner;

    public ProcessBridgeUiBackend(
        string executable,
        string? outputRoot = null,
        IBridgeCliRunner? runner = null)
    {
        _executable = executable ?? throw new ArgumentNullException(nameof(executable));
        _outputRoot = string.IsNullOrWhiteSpace(outputRoot)
            ? Path.Combine(Path.GetTempPath(), "EcadMcadBridge", "ui")
            : outputRoot;
        _runner = runner ?? new ProcessBridgeCliRunner();
    }

    public static string? ResolveExecutable(string? configured = null)
    {
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured))
            return Path.GetFullPath(configured);
        var environment = Environment.GetEnvironmentVariable("ECAD_MCAD_BRIDGE_CLI");
        if (!string.IsNullOrWhiteSpace(environment) && File.Exists(environment))
            return Path.GetFullPath(environment);

        var directory = AppContext.BaseDirectory;
        for (var depth = 0; depth < 8 && !string.IsNullOrWhiteSpace(directory); depth++)
        {
            foreach (var configuration in new[] { "Release", "Debug" })
            {
                var candidate = Path.Combine(
                    directory,
                    "tools",
                    "EcadMcadBridge.SolidWorks.Smoke",
                    "bin",
                    configuration,
                    "net10.0-windows",
                    "EcadMcadBridge.SolidWorks.Smoke.exe");
                if (File.Exists(candidate))
                    return candidate;
            }

            directory = Directory.GetParent(directory)?.FullName;
        }

        return null;
    }

    public Task<BridgeSolidWorksStatus> GetStatusAsync(
        string? assemblyPath,
        CancellationToken cancellationToken)
    {
        var output = NewOutputDirectory("status");
        var arguments = new List<string> { "--ui-status", "--output", output };
        if (!string.IsNullOrWhiteSpace(assemblyPath))
        {
            arguments.Add("--ui-assembly");
            arguments.Add(assemblyPath);
        }

        return RunAsync(
            "status",
            arguments,
            BridgeOutputParser.ParseStatus,
            cancellationToken);
    }

    public Task<BridgePreviewData> GetPreviewAsync(
        string packageDirectory,
        string assemblyPath,
        CancellationToken cancellationToken)
    {
        var output = NewOutputDirectory("preview");
        return RunAsync(
            "preview",
            new[]
            {
                "--sync-preview",
                "--package", packageDirectory,
                "--assembly", assemblyPath,
                "--output", output,
            },
            json => BridgeOutputParser.ParsePreview(json, Path.Combine(output, "smoke-result.json")),
            cancellationToken);
    }

    public Task<BridgePreparationData> PrepareAsync(
        string previewJsonPath,
        IReadOnlyList<string> designators,
        CancellationToken cancellationToken)
    {
        var output = NewOutputDirectory("prepare");
        var arguments = new List<string> { "--sync-prepare", previewJsonPath, "--output", output };
        if (designators.Count > 0)
        {
            arguments.Add("--designators");
            arguments.Add(string.Join(",", designators));
        }

        return RunAsync(
            "prepare",
            arguments,
            json => BridgeOutputParser.ParsePreparation(json, Path.Combine(output, "smoke-result.json")),
            cancellationToken);
    }

    public Task<BridgeApplyData> ApplyAsync(
        string assemblyPath,
        string previewJsonPath,
        CancellationToken cancellationToken)
    {
        var output = NewOutputDirectory("apply");
        return RunAsync(
            "apply",
            new[]
            {
                "--sync-apply",
                "--assembly", assemblyPath,
                "--preview", previewJsonPath,
                "--output", output,
            },
            json => BridgeOutputParser.ParseApply(json, Path.Combine(output, "smoke-result.json")),
            cancellationToken);
    }

    public Task<BridgeReconcileData> ReconcileAsync(
        string assemblyPath,
        string previewJsonPath,
        CancellationToken cancellationToken)
    {
        var output = NewOutputDirectory("reconcile");
        return RunAsync(
            "reconcile",
            new[]
            {
                "--sync-reconcile",
                "--assembly", assemblyPath,
                "--preview", previewJsonPath,
                "--output", output,
            },
            json => BridgeOutputParser.ParseReconcile(json, Path.Combine(output, "smoke-result.json")),
            cancellationToken);
    }

    private async Task<T> RunAsync<T>(
        string label,
        IReadOnlyList<string> arguments,
        Func<string, T> parse,
        CancellationToken cancellationToken)
    {
        BridgeCliResult result;
        try
        {
            result = await _runner.RunAsync(_executable, arguments, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (BridgeUiException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new BridgeUiException("The " + label + " command failed: " + ex.Message);
        }

        var outputDirectory = FindOutputDirectory(arguments);
        var resultPath = outputDirectory is null
            ? string.Empty
            : Path.Combine(outputDirectory, "smoke-result.json");
        if (string.IsNullOrWhiteSpace(resultPath) || !File.Exists(resultPath))
        {
            var detail = string.IsNullOrWhiteSpace(result.StandardError)
                ? result.StandardOutput
                : result.StandardError;
            throw new BridgeUiException("The " + label + " command did not produce a result" +
                                        (string.IsNullOrWhiteSpace(detail) ? "." : ": " + detail.Trim()));
        }

        try
        {
            return parse(File.ReadAllText(resultPath));
        }
        catch (BridgeUiException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new BridgeUiException("The " + label + " result could not be read: " + ex.Message);
        }
    }

    private string NewOutputDirectory(string label)
    {
        var path = Path.Combine(_outputRoot, "BRIDGE-000088", label + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static string? FindOutputDirectory(IReadOnlyList<string> arguments)
    {
        for (var index = 0; index < arguments.Count - 1; index++)
        {
            if (string.Equals(arguments[index], "--output", StringComparison.Ordinal))
                return arguments[index + 1];
        }

        return null;
    }

    private static IReadOnlyList<string> BuildArguments(string mode, string[]? extra)
    {
        var arguments = new List<string> { mode };
        if (extra is not null)
            arguments.AddRange(extra);
        return arguments;
    }
}
/// <summary>Shell-opens the report file; no CAD API is involved.</summary>
public sealed class ShellBridgeReportLauncher : IBridgeReportLauncher
{
    public bool TryOpen(string path, out string error)
    {
        try
        {
            if (!File.Exists(path))
            {
                error = "The report file does not exist: " + path;
                return false;
            }

            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            error = string.Empty;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }
}
