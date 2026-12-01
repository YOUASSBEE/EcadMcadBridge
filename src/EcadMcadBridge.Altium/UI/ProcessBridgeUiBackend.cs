using System.Diagnostics;
using System.IO;
using System.Text;

namespace EcadMcadBridge.Altium.UI;

/// <summary>Runs the existing SOLIDWORKS command boundary as a separate process.</summary>
public sealed class ProcessBridgeCliRunner : IBridgeCliRunner
{
    public async Task<BridgeCliResult> RunAsync(
        string executable,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken,
        Action<string>? onLine = null)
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

        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        var stdoutTask = Task.Run(async () =>
        {
            try
            {
                while (await process.StandardOutput.ReadLineAsync(cancellationToken).ConfigureAwait(false)
                       is { } line)
                {
                    stdout.AppendLine(line);
                    try
                    {
                        onLine?.Invoke(line);
                    }
                    catch
                    {
                        // A malformed progress line must not abort the command.
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // The process is being stopped by the caller.
            }
        }, cancellationToken);
        var stderrTask = Task.Run(async () =>
        {
            try
            {
                while (await process.StandardError.ReadLineAsync(cancellationToken).ConfigureAwait(false)
                       is { } line)
                {
                    stderr.AppendLine(line);
                }
            }
            catch (OperationCanceledException)
            {
                // The process is being stopped by the caller.
            }
        }, cancellationToken);
        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            await Task.WhenAll(stdoutTask, stderrTask).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            TryKill(process);
            throw;
        }

        return new BridgeCliResult(process.ExitCode, stdout.ToString(), stderr.ToString());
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
        // The command surface rejects a missing --ui-assembly file, which would turn a healthy
        // connection into a false "not connected". Only ask for a diagnosis when the file exists.
        if (!string.IsNullOrWhiteSpace(assemblyPath) && File.Exists(assemblyPath))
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
        IReadOnlyList<string> excludedDesignators,
        CancellationToken cancellationToken)
    {
        var output = NewOutputDirectory("preview");
        var arguments = new List<string>
        {
            "--sync-preview", assemblyPath,
            "--package", packageDirectory,
            "--output", output,
        };
        if (excludedDesignators.Count > 0)
        {
            arguments.Add("--exclude");
            arguments.Add(string.Join(",", excludedDesignators));
        }

        return RunAsync(
            "preview",
            arguments,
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
        IReadOnlyList<string> excludedDesignators,
        CancellationToken cancellationToken,
        Action<BridgeApplyProgress>? progress = null)
    {
        var output = NewOutputDirectory("apply");
        var arguments = new List<string>
        {
            "--sync-apply", assemblyPath,
            "--preview", previewJsonPath,
            "--output", output,
        };
        if (excludedDesignators.Count > 0)
        {
            arguments.Add("--exclude");
            arguments.Add(string.Join(",", excludedDesignators));
        }

        return RunAsync(
            "apply",
            arguments,
            json => BridgeOutputParser.ParseApply(json, Path.Combine(output, "smoke-result.json")),
            cancellationToken,
            line => ParseProgressLine(line, progress));
    }

    private static void ParseProgressLine(string line, Action<BridgeApplyProgress>? progress)
    {
        if (progress is null || !line.StartsWith("progress|", StringComparison.Ordinal))
            return;
        var parts = line.Split('|', 7);
        if (parts.Length < 7)
            return;
        if (!int.TryParse(parts[4], System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out var completed))
            completed = 0;
        if (!int.TryParse(parts[5], System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out var total))
            total = 0;
        progress(new BridgeApplyProgress(
            parts[1],
            string.IsNullOrWhiteSpace(parts[2]) ? null : parts[2],
            string.IsNullOrWhiteSpace(parts[3]) ? null : parts[3],
            completed,
            total,
            string.IsNullOrWhiteSpace(parts[6]) ? null : parts[6]));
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
                "--sync-reconcile", assemblyPath,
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
        CancellationToken cancellationToken,
        Action<string>? onLine = null)
    {
        BridgeCliResult result;
        try
        {
            result = await _runner.RunAsync(_executable, arguments, cancellationToken, onLine)
                .ConfigureAwait(false);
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
