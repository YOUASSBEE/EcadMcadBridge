using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EcadMcadBridge.Altium.UI;

/// <summary>Where the resolved Bridge CLI came from.</summary>
public enum BridgeCliSource
{
    None,
    Settings,
    Environment,
    InstallationManifest,
    InstallationRoot,
}

/// <summary>Operator-visible state of the Bridge command-line backend.</summary>
public enum BridgeCliState
{
    Unknown,
    Available,
    Missing,
    InvalidConfiguration,
    Incompatible,
    InvalidManifest,
}

/// <summary>Result of resolving and validating the Bridge CLI executable.</summary>
public sealed record BridgeCliStatus(
    BridgeCliState State,
    string Message,
    string? ExecutablePath = null,
    string? Version = null,
    BridgeCliSource Source = BridgeCliSource.None)
{
    public bool Available => State == BridgeCliState.Available;

    public static BridgeCliStatus Unknown { get; } =
        new(BridgeCliState.Unknown, "Bridge CLI discovery has not run yet.");

    public string SourceText => Source switch
    {
        BridgeCliSource.Settings => "settings override",
        BridgeCliSource.Environment => "ECAD_MCAD_BRIDGE_CLI",
        BridgeCliSource.InstallationManifest => "installation manifest",
        BridgeCliSource.InstallationRoot => "installation root",
        _ => "not configured",
    };
}

/// <summary>Versioned installation manifest shared by the Add-in and its CLI.</summary>
public sealed record BridgeInstallationManifest(
    int SchemaVersion,
    string ProductVersion,
    string AddInVersion,
    string CliVersion,
    string CliRelativePath,
    string MinimumSupportedCliVersion,
    string SupportedAltiumVersionRange,
    string InstallationId,
    string ManifestFingerprint)
{
    public const int CurrentSchemaVersion = 1;
    public const string FileName = "bridge-installation.json";
    public const string DirectoryName = "manifests";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    public static string RelativeManifestPath =>
        Path.Combine(DirectoryName, FileName);

    public static BridgeInstallationManifest Create(
        string productVersion,
        string addInVersion,
        string cliVersion,
        string cliRelativePath,
        string minimumSupportedCliVersion,
        string supportedAltiumVersionRange,
        string? installationId = null)
    {
        var normalizedPath = NormalizeRelativePath(cliRelativePath);
        var id = string.IsNullOrWhiteSpace(installationId)
            ? Guid.NewGuid().ToString("D")
            : installationId!;
        var fingerprint = ComputeFingerprint(
            CurrentSchemaVersion,
            productVersion,
            addInVersion,
            cliVersion,
            normalizedPath,
            minimumSupportedCliVersion,
            supportedAltiumVersionRange,
            id);
        return new BridgeInstallationManifest(
            CurrentSchemaVersion,
            productVersion,
            addInVersion,
            cliVersion,
            normalizedPath,
            minimumSupportedCliVersion,
            supportedAltiumVersionRange,
            id,
            fingerprint);
    }

    public string ComputeFingerprint() =>
        ComputeFingerprint(
            SchemaVersion,
            ProductVersion,
            AddInVersion,
            CliVersion,
            CliRelativePath,
            MinimumSupportedCliVersion,
            SupportedAltiumVersionRange,
            InstallationId);

    public static string ComputeFingerprint(
        int schemaVersion,
        string productVersion,
        string addInVersion,
        string cliVersion,
        string cliRelativePath,
        string minimumSupportedCliVersion,
        string supportedAltiumVersionRange,
        string installationId)
    {
        var canonical = string.Join(
            "\n",
            schemaVersion.ToString(CultureInfo.InvariantCulture),
            productVersion.Trim(),
            addInVersion.Trim(),
            cliVersion.Trim(),
            NormalizeRelativePath(cliRelativePath),
            minimumSupportedCliVersion.Trim(),
            supportedAltiumVersionRange.Trim(),
            installationId.Trim().ToLowerInvariant());
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)))
            .ToLowerInvariant();
    }

    public static string NormalizeRelativePath(string path) =>
        path.Replace('\\', '/').Trim();

    public static bool TryLoad(
        string path,
        out BridgeInstallationManifest? manifest,
        out string error)
    {
        manifest = null;
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            error = "The installation manifest is missing: " + path;
            return false;
        }

        BridgeInstallationManifest? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<BridgeInstallationManifest>(
                File.ReadAllText(path),
                JsonOptions);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
                                       or ArgumentException or NotSupportedException)
        {
            error = "The installation manifest could not be read: " + ex.GetType().Name + ".";
            return false;
        }

        if (parsed is null)
        {
            error = "The installation manifest is empty.";
            return false;
        }

        if (parsed.SchemaVersion != CurrentSchemaVersion)
        {
            error = "The installation manifest schema version is unsupported: " +
                    parsed.SchemaVersion.ToString(CultureInfo.InvariantCulture) + ".";
            return false;
        }

        var required = new (string Name, string? Value)[]
        {
            (nameof(ProductVersion), parsed.ProductVersion),
            (nameof(AddInVersion), parsed.AddInVersion),
            (nameof(CliVersion), parsed.CliVersion),
            (nameof(CliRelativePath), parsed.CliRelativePath),
            (nameof(MinimumSupportedCliVersion), parsed.MinimumSupportedCliVersion),
            (nameof(SupportedAltiumVersionRange), parsed.SupportedAltiumVersionRange),
            (nameof(InstallationId), parsed.InstallationId),
            (nameof(ManifestFingerprint), parsed.ManifestFingerprint),
        };
        var missing = required.Where(item => string.IsNullOrWhiteSpace(item.Value))
            .Select(item => item.Name)
            .ToArray();
        if (missing.Length > 0)
        {
            error = "The installation manifest is missing required fields: " + string.Join(", ", missing) + ".";
            return false;
        }

        if (!Guid.TryParse(parsed.InstallationId, out _))
        {
            error = "The installation manifest installationId is not a GUID.";
            return false;
        }

        if (!TryParseVersion(parsed.ProductVersion, out _)
            || !TryParseVersion(parsed.AddInVersion, out _)
            || !TryParseVersion(parsed.CliVersion, out var cliVersion)
            || !TryParseVersion(parsed.MinimumSupportedCliVersion, out var minimumVersion))
        {
            error = "The installation manifest contains an invalid version field.";
            return false;
        }

        if (cliVersion < minimumVersion)
        {
            error = "The installation manifest cliVersion is below minimumSupportedCliVersion.";
            return false;
        }

        if (Path.IsPathRooted(parsed.CliRelativePath)
            || NormalizeRelativePath(parsed.CliRelativePath).Split('/')
                .Any(segment => string.Equals(segment, "..", StringComparison.Ordinal)))
        {
            error = "The installation manifest cliRelativePath must be a relative path without '..'.";
            return false;
        }

        var expected = ComputeFingerprint(
            parsed.SchemaVersion,
            parsed.ProductVersion,
            parsed.AddInVersion,
            parsed.CliVersion,
            parsed.CliRelativePath,
            parsed.MinimumSupportedCliVersion,
            parsed.SupportedAltiumVersionRange,
            parsed.InstallationId);
        if (!string.Equals(expected, parsed.ManifestFingerprint, StringComparison.OrdinalIgnoreCase))
        {
            error = "The installation manifest fingerprint does not match its content.";
            return false;
        }

        manifest = parsed;
        return true;
    }

    public static bool TryParseVersion(string? text, out Version version) =>
        Version.TryParse(text?.Trim(), out version!);
}

/// <summary>Filesystem contract for the installed product, independent of the Git repository.</summary>
public static class BridgeInstallationLayout
{
    public const int MaxManifestSearchDepth = 4;

    /// <summary>
    /// The directory of the loaded Add-in assembly. Altium sets AppContext.BaseDirectory to the
    /// host executable directory (for example ...\Altium\AD26), not to the extension directory,
    /// so the assembly location is the only reliable installation anchor.
    /// </summary>
    public static string AssemblyBaseDirectory()
    {
        try
        {
            var location = typeof(BridgeInstallationLayout).Assembly.Location;
            if (!string.IsNullOrWhiteSpace(location))
            {
                var directory = Path.GetDirectoryName(location);
                if (!string.IsNullOrWhiteSpace(directory))
                    return directory!;
            }
        }
        catch (Exception ex) when (ex is NotSupportedException or ArgumentException)
        {
            // Fall through to the host base directory.
        }

        return AppContext.BaseDirectory;
    }

    /// <summary>
    /// Finds the installation root by walking only the ancestors of the loaded Add-in and looking
    /// for the fixed manifest path. The current working directory is never used.
    /// </summary>
    public static string ResolveRoot(string? baseDirectory = null)
    {
        var start = Path.GetFullPath(string.IsNullOrWhiteSpace(baseDirectory)
            ? AssemblyBaseDirectory()
            : baseDirectory);
        var current = start;
        for (var depth = 0; depth < MaxManifestSearchDepth && !string.IsNullOrWhiteSpace(current); depth++)
        {
            if (File.Exists(Path.Combine(current, BridgeInstallationManifest.RelativeManifestPath)))
                return current;
            current = Directory.GetParent(current)?.FullName;
        }

        var parent = Directory.GetParent(start)?.FullName;
        if (parent is not null
            && string.Equals(Path.GetFileName(parent), "Extensions", StringComparison.OrdinalIgnoreCase))
        {
            return Directory.GetParent(parent)?.FullName ?? start;
        }

        return start;
    }

    public static string ManifestPath(string root) =>
        Path.Combine(root, BridgeInstallationManifest.RelativeManifestPath);

    public static string FallbackCliPath(string root) =>
        Path.Combine(
            root,
            "Tools",
            "EcadMcadBridge.SolidWorks.Smoke",
            BridgeCliResolver.ExecutableName);
}

/// <summary>One attempt to execute the CLI version probe.</summary>
public sealed record BridgeCliProbeResult(
    bool Started,
    int ExitCode,
    string StandardOutput,
    string StandardError,
    string? Error)
{
    public static BridgeCliProbeResult Failed(string error) =>
        new(false, -1, string.Empty, string.Empty, error);
}

public interface IBridgeCliProbe
{
    BridgeCliProbeResult Probe(string executable);
}

/// <summary>Runs the CLI's side-effect-free --version command with a bounded timeout.</summary>
public sealed class ProcessBridgeCliProbe : IBridgeCliProbe
{
    private const int TimeoutMilliseconds = 5000;

    public BridgeCliProbeResult Probe(string executable)
    {
        try
        {
            var startInfo = new ProcessStartInfo(executable)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = Path.GetDirectoryName(executable) ?? Environment.CurrentDirectory,
            };
            startInfo.ArgumentList.Add("--version");
            using var process = Process.Start(startInfo);
            if (process is null)
                return BridgeCliProbeResult.Failed("The CLI process could not be started.");

            if (!process.WaitForExit(TimeoutMilliseconds))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch
                {
                    // Best effort; the caller reports the timeout.
                }

                return BridgeCliProbeResult.Failed("The CLI version probe timed out.");
            }

            var stdout = process.StandardOutput.ReadToEnd();
            var stderr = process.StandardError.ReadToEnd();
            return new BridgeCliProbeResult(true, process.ExitCode, stdout, stderr, null);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException
                                       or IOException or UnauthorizedAccessException)
        {
            return BridgeCliProbeResult.Failed("The CLI could not be started: " + ex.GetType().Name + ".");
        }
    }
}

public interface IBridgeCliResolver
{
    BridgeCliStatus Resolve(BridgeUiSettings settings);
}

/// <summary>
/// Deterministic CLI discovery. Explicit overrides are never silently replaced by a fallback;
/// only an absent override falls through to the environment, manifest and installation root.
/// </summary>
public sealed class BridgeCliResolver : IBridgeCliResolver
{
    public const string EnvironmentVariable = "ECAD_MCAD_BRIDGE_CLI";
    public const string ExecutableName = "EcadMcadBridge.SolidWorks.Smoke.exe";

    private readonly string _baseDirectory;
    private readonly IBridgeCliProbe _probe;

    public BridgeCliResolver(string? baseDirectory = null, IBridgeCliProbe? probe = null)
    {
        _baseDirectory = string.IsNullOrWhiteSpace(baseDirectory)
            ? BridgeInstallationLayout.AssemblyBaseDirectory()
            : baseDirectory!;
        _probe = probe ?? new ProcessBridgeCliProbe();
    }

    public static string CurrentAddInVersion
    {
        get
        {
            var version = typeof(BridgeCliResolver).Assembly.GetName().Version;
            return version is null
                ? "0.0.0"
                : version.Major + "." + version.Minor + "." + Math.Max(0, version.Build);
        }
    }

    public BridgeCliStatus Resolve(BridgeUiSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (!string.IsNullOrWhiteSpace(settings.CliPath))
            return ResolveExplicit(settings.CliPath!, BridgeCliSource.Settings);

        var environment = Environment.GetEnvironmentVariable(EnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(environment))
            return ResolveExplicit(environment, BridgeCliSource.Environment);

        var root = BridgeInstallationLayout.ResolveRoot(_baseDirectory);
        var manifestPath = BridgeInstallationLayout.ManifestPath(root);
        if (File.Exists(manifestPath))
        {
            if (!BridgeInstallationManifest.TryLoad(manifestPath, out var manifest, out var manifestError)
                || manifest is null)
            {
                return new BridgeCliStatus(
                    BridgeCliState.InvalidManifest,
                    manifestError,
                    Source: BridgeCliSource.InstallationManifest);
            }

            var addInVersion = CurrentAddInVersion;
            if (!VersionsEqual(manifest.AddInVersion, addInVersion))
            {
                return new BridgeCliStatus(
                    BridgeCliState.Incompatible,
                    "The installation manifest targets Add-in " + manifest.AddInVersion +
                    " but the loaded Add-in is " + addInVersion + ".",
                    Source: BridgeCliSource.InstallationManifest);
            }

            string path;
            try
            {
                path = CombineRelative(root, manifest.CliRelativePath);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return new BridgeCliStatus(
                    BridgeCliState.InvalidManifest,
                    "The installation manifest cliRelativePath cannot be resolved.",
                    Source: BridgeCliSource.InstallationManifest);
            }

            return Validate(path, BridgeCliSource.InstallationManifest, manifest.MinimumSupportedCliVersion,
                manifest.CliVersion);
        }

        var fallback = BridgeInstallationLayout.FallbackCliPath(root);
        if (!File.Exists(fallback))
        {
            return new BridgeCliStatus(
                BridgeCliState.Missing,
                "No Bridge CLI was found. Set the CLI path in the panel, define " +
                EnvironmentVariable + ", or install the CLI under " + Path.Combine(root, "Tools") + ".",
                Source: BridgeCliSource.None);
        }

        return Validate(fallback, BridgeCliSource.InstallationRoot, CurrentAddInVersion, CurrentAddInVersion);
    }

    private BridgeCliStatus ResolveExplicit(string configured, BridgeCliSource source)
    {
        if (!Path.IsPathRooted(configured))
        {
            return new BridgeCliStatus(
                BridgeCliState.InvalidConfiguration,
                "The configured CLI path must be absolute: " + configured,
                Source: source);
        }

        string path;
        try
        {
            path = Path.GetFullPath(configured);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return new BridgeCliStatus(
                BridgeCliState.InvalidConfiguration,
                "The configured CLI path is invalid: " + configured,
                Source: source);
        }

        if (!File.Exists(path))
        {
            return new BridgeCliStatus(
                BridgeCliState.InvalidConfiguration,
                "The configured CLI executable does not exist: " + path,
                path,
                Source: source);
        }

        return Validate(path, source, CurrentAddInVersion, null);
    }

    private BridgeCliStatus Validate(
        string path,
        BridgeCliSource source,
        string minimumVersionText,
        string? expectedVersionText)
    {
        if (!File.Exists(path))
        {
            return new BridgeCliStatus(
                BridgeCliState.Missing,
                "The Bridge CLI is missing: " + path,
                path,
                Source: source);
        }

        if (!string.Equals(Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase)
            || !string.Equals(Path.GetFileName(path), ExecutableName, StringComparison.OrdinalIgnoreCase))
        {
            return new BridgeCliStatus(
                BridgeCliState.Incompatible,
                "The selected executable is not " + ExecutableName + ": " + Path.GetFileName(path),
                path,
                Source: source);
        }

        var probe = _probe.Probe(path);
        if (!probe.Started)
        {
            return new BridgeCliStatus(
                BridgeCliState.Incompatible,
                probe.Error ?? "The Bridge CLI could not be started.",
                path,
                Source: source);
        }

        if (probe.ExitCode != 0)
        {
            return new BridgeCliStatus(
                BridgeCliState.Incompatible,
                "The Bridge CLI version probe failed with exit code " +
                probe.ExitCode.ToString(CultureInfo.InvariantCulture) + ".",
                path,
                Source: source);
        }

        var version = ParseProbeVersion(probe.StandardOutput);
        if (version is null)
        {
            return new BridgeCliStatus(
                BridgeCliState.Incompatible,
                "The Bridge CLI did not report a product version.",
                path,
                Source: source);
        }

        if (!BridgeInstallationManifest.TryParseVersion(minimumVersionText, out var minimum))
        {
            return new BridgeCliStatus(
                BridgeCliState.Incompatible,
                "The minimum supported CLI version is invalid: " + minimumVersionText,
                path,
                version.ToString(),
                source);
        }

        if (version < minimum)
        {
            return new BridgeCliStatus(
                BridgeCliState.Incompatible,
                "The Bridge CLI " + version + " is older than the minimum supported version " + minimum + ".",
                path,
                version.ToString(),
                source);
        }

        if (!string.IsNullOrWhiteSpace(expectedVersionText))
        {
            if (!BridgeInstallationManifest.TryParseVersion(expectedVersionText, out var expected))
            {
                return new BridgeCliStatus(
                    BridgeCliState.InvalidManifest,
                    "The manifest CLI version is invalid: " + expectedVersionText,
                    path,
                    version.ToString(),
                    source);
            }

            if (!VersionsEqual(version.ToString(), expected.ToString()))
            {
                return new BridgeCliStatus(
                    BridgeCliState.Incompatible,
                    "The Bridge CLI version " + version + " does not match the installation manifest " +
                    expected + ".",
                    path,
                    version.ToString(),
                    source);
            }
        }

        return new BridgeCliStatus(
            BridgeCliState.Available,
            "Bridge CLI " + version + " is available (" + source + ").",
            path,
            version.ToString(),
            source);
    }

    private static Version? ParseProbeVersion(string stdout)
    {
        foreach (var line in stdout.Split('\n', StringSplitOptions.TrimEntries))
        {
            var separator = line.IndexOf('=');
            if (separator <= 0)
                continue;
            if (!string.Equals(line[..separator], "productVersion", StringComparison.OrdinalIgnoreCase))
                continue;
            return BridgeInstallationManifest.TryParseVersion(line[(separator + 1)..], out var version)
                ? version
                : null;
        }

        return null;
    }

    private static string CombineRelative(string root, string relative)
    {
        var normalized = relative.Replace('/', Path.DirectorySeparatorChar);
        return Path.GetFullPath(Path.Combine(root, normalized));
    }

    private static bool VersionsEqual(string left, string right)
    {
        if (!BridgeInstallationManifest.TryParseVersion(left, out var leftVersion)
            || !BridgeInstallationManifest.TryParseVersion(right, out var rightVersion))
            return false;
        return leftVersion == rightVersion;
    }
}
