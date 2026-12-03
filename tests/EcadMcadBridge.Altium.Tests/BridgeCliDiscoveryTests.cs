using System.Text.Json;
using EcadMcadBridge.Altium.UI;
using Xunit;

namespace EcadMcadBridge.Altium.Tests;

[CollectionDefinition("BridgeCliEnvironment", DisableParallelization = true)]
public sealed class BridgeCliEnvironmentCollection : ICollectionFixture<BridgeCliEnvironmentFixture>
{
}

/// <summary>Keeps the machine's real CLI override out of discovery tests.</summary>
public sealed class BridgeCliEnvironmentFixture : IDisposable
{
    private readonly string? _previous;

    public BridgeCliEnvironmentFixture()
    {
        _previous = Environment.GetEnvironmentVariable(BridgeCliResolver.EnvironmentVariable);
        Environment.SetEnvironmentVariable(BridgeCliResolver.EnvironmentVariable, null);
    }

    public void Dispose() =>
        Environment.SetEnvironmentVariable(BridgeCliResolver.EnvironmentVariable, _previous);
}

[Collection("BridgeCliEnvironment")]
public sealed class BridgeCliDiscoveryTests
{
    private static readonly object EnvironmentGate = new();

    [Fact]
    public void ExplicitPath_IsUsedAndNormalized()
    {
        using var temp = new TestTempDirectory();
        var cli = WriteCli(temp.Path, "cli");
        var probe = new FakeProbe("0.4.1");

        var status = Resolver(temp.Path, probe).Resolve(new BridgeUiSettings(CliPath: cli));

        Assert.True(status.Available);
        Assert.Equal(BridgeCliSource.Settings, status.Source);
        Assert.Equal(Path.GetFullPath(cli), status.ExecutablePath);
        Assert.Equal("0.4.1", status.Version);
        Assert.Single(probe.Paths);
    }

    [Fact]
    public void ExplicitMissingPath_IsNotReplacedByFallback()
    {
        using var temp = new TestTempDirectory();
        var fallback = WriteCli(temp.Path, "Tools/EcadMcadBridge.SolidWorks.Smoke");
        Assert.True(File.Exists(fallback));
        var missing = Path.Combine(temp.Path, "missing", "EcadMcadBridge.SolidWorks.Smoke.exe");

        var status = Resolver(temp.Path, new FakeProbe("0.4.1"))
            .Resolve(new BridgeUiSettings(CliPath: missing));

        Assert.Equal(BridgeCliState.InvalidConfiguration, status.State);
        Assert.Equal(BridgeCliSource.Settings, status.Source);
        Assert.Contains("does not exist", status.Message);
    }

    [Fact]
    public void RelativeExplicitPath_IsRejected()
    {
        using var temp = new TestTempDirectory();
        WriteCli(temp.Path, "cli");

        var status = Resolver(temp.Path).Resolve(
            new BridgeUiSettings(CliPath: "cli/EcadMcadBridge.SolidWorks.Smoke.exe"));

        Assert.Equal(BridgeCliState.InvalidConfiguration, status.State);
        Assert.Contains("absolute", status.Message);
    }

    [Fact]
    public void EnvironmentPath_IsUsedWhenNoSettingsOverride()
    {
        using var temp = new TestTempDirectory();
        var cli = WriteCli(temp.Path, "cli");
        lock (EnvironmentGate)
        {
            var previous = Environment.GetEnvironmentVariable(BridgeCliResolver.EnvironmentVariable);
            try
            {
                Environment.SetEnvironmentVariable(BridgeCliResolver.EnvironmentVariable, cli);
                var status = Resolver(temp.Path).Resolve(new BridgeUiSettings());
                Assert.True(status.Available);
                Assert.Equal(BridgeCliSource.Environment, status.Source);
            }
            finally
            {
                Environment.SetEnvironmentVariable(BridgeCliResolver.EnvironmentVariable, previous);
            }
        }
    }

    [Fact]
    public void EnvironmentMissingPath_IsNotReplacedByFallback()
    {
        using var temp = new TestTempDirectory();
        WriteCli(temp.Path, "Tools/EcadMcadBridge.SolidWorks.Smoke");
        lock (EnvironmentGate)
        {
            var previous = Environment.GetEnvironmentVariable(BridgeCliResolver.EnvironmentVariable);
            try
            {
                Environment.SetEnvironmentVariable(
                    BridgeCliResolver.EnvironmentVariable,
                    Path.Combine(temp.Path, "missing.exe"));
                var status = Resolver(temp.Path).Resolve(new BridgeUiSettings());
                Assert.Equal(BridgeCliState.InvalidConfiguration, status.State);
                Assert.Equal(BridgeCliSource.Environment, status.Source);
            }
            finally
            {
                Environment.SetEnvironmentVariable(BridgeCliResolver.EnvironmentVariable, previous);
            }
        }
    }

    [Fact]
    public void ValidManifest_ResolvesRelativeCli()
    {
        using var temp = new TestTempDirectory();
        var root = Path.Combine(temp.Path, "root with space", "Écad");
        var cli = WriteCli(root, "Tools/EcadMcadBridge.SolidWorks.Smoke");
        WriteManifest(root, cliVersion: "0.4.1");
        var extension = Path.Combine(root, "Extensions", "EcadMcadBridge");
        Directory.CreateDirectory(extension);

        var status = Resolver(extension, new FakeProbe("0.4.1")).Resolve(new BridgeUiSettings());

        Assert.True(status.Available);
        Assert.Equal(BridgeCliSource.InstallationManifest, status.Source);
        Assert.Equal(Path.GetFullPath(cli), status.ExecutablePath);
    }

    [Fact]
    public void InvalidManifestFingerprint_IsReportedAndDoesNotFallBack()
    {
        using var temp = new TestTempDirectory();
        var root = temp.Path;
        WriteCli(root, "Tools/EcadMcadBridge.SolidWorks.Smoke");
        var manifestPath = WriteManifest(root, cliVersion: "0.4.1");
        var text = File.ReadAllText(manifestPath);
        var json = JsonSerializer.Deserialize<Dictionary<string, object>>(text)!;
        json["manifestFingerprint"] = "deadbeef";
        File.WriteAllText(manifestPath, JsonSerializer.Serialize(json, JsonOptions));

        var status = Resolver(root, new FakeProbe("0.4.1")).Resolve(new BridgeUiSettings());

        Assert.Equal(BridgeCliState.InvalidManifest, status.State);
        Assert.Contains("fingerprint", status.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void UnknownManifestSchema_IsRejected()
    {
        using var temp = new TestTempDirectory();
        WriteCli(temp.Path, "Tools/EcadMcadBridge.SolidWorks.Smoke");
        var manifestPath = WriteManifest(temp.Path, cliVersion: "0.4.1");
        var json = JsonSerializer.Deserialize<Dictionary<string, object>>(
            File.ReadAllText(manifestPath))!;
        json["schemaVersion"] = 2;
        File.WriteAllText(manifestPath, JsonSerializer.Serialize(json, JsonOptions));

        var status = Resolver(temp.Path).Resolve(new BridgeUiSettings());

        Assert.Equal(BridgeCliState.InvalidManifest, status.State);
        Assert.Contains("schema version", status.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ManifestWithMissingField_IsRejected()
    {
        using var temp = new TestTempDirectory();
        WriteCli(temp.Path, "Tools/EcadMcadBridge.SolidWorks.Smoke");
        var manifestPath = WriteManifest(temp.Path, cliVersion: "0.4.1");
        var json = JsonSerializer.Deserialize<Dictionary<string, object>>(
            File.ReadAllText(manifestPath))!;
        json.Remove("productVersion");
        File.WriteAllText(manifestPath, JsonSerializer.Serialize(json, JsonOptions));

        var status = Resolver(temp.Path).Resolve(new BridgeUiSettings());

        Assert.Equal(BridgeCliState.InvalidManifest, status.State);
        Assert.Contains("missing required fields", status.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MissingManifest_UsesDocumentedInstallationRootFallback()
    {
        using var temp = new TestTempDirectory();
        WriteCli(temp.Path, "Tools/EcadMcadBridge.SolidWorks.Smoke");

        var status = Resolver(temp.Path, new FakeProbe("0.4.1")).Resolve(new BridgeUiSettings());

        Assert.True(status.Available);
        Assert.Equal(BridgeCliSource.InstallationRoot, status.Source);
    }

    [Fact]
    public void MissingCli_ReportsActionableMissingState()
    {
        using var temp = new TestTempDirectory();

        var status = Resolver(temp.Path).Resolve(new BridgeUiSettings());

        Assert.Equal(BridgeCliState.Missing, status.State);
        Assert.Contains(BridgeCliResolver.EnvironmentVariable, status.Message);
        Assert.Contains("Tools", status.Message);
    }

    [Fact]
    public void IncompatibleCliVersion_IsRejected()
    {
        using var temp = new TestTempDirectory();
        var cli = WriteCli(temp.Path, "cli");

        var status = Resolver(temp.Path, new FakeProbe("0.4.0"))
            .Resolve(new BridgeUiSettings(CliPath: cli));

        Assert.Equal(BridgeCliState.Incompatible, status.State);
        Assert.Contains("older than", status.Message);
    }

    [Fact]
    public void ManifestAddInMismatch_IsRejected()
    {
        using var temp = new TestTempDirectory();
        var root = temp.Path;
        WriteCli(root, "Tools/EcadMcadBridge.SolidWorks.Smoke");
        var manifest = BridgeInstallationManifest.Create(
            "0.4.1",
            "0.4.0",
            "0.4.1",
            "Tools/EcadMcadBridge.SolidWorks.Smoke/EcadMcadBridge.SolidWorks.Smoke.exe",
            "0.4.1",
            "26.0-26.99");
        var path = Path.Combine(root, BridgeInstallationManifest.RelativeManifestPath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(manifest, JsonOptions));

        var status = Resolver(root, new FakeProbe("0.4.1")).Resolve(new BridgeUiSettings());

        Assert.Equal(BridgeCliState.Incompatible, status.State);
        Assert.Contains("targets Add-in", status.Message);
    }

    [Fact]
    public void WrongExecutableName_IsRejected()
    {
        using var temp = new TestTempDirectory();
        var wrong = Path.Combine(temp.Path, "other.exe");
        File.WriteAllText(wrong, string.Empty);

        var status = Resolver(temp.Path).Resolve(new BridgeUiSettings(CliPath: wrong));

        Assert.Equal(BridgeCliState.Incompatible, status.State);
        Assert.Contains("not EcadMcadBridge.SolidWorks.Smoke.exe", status.Message);
    }

    [Fact]
    public void ExplicitOverride_WinsOverManifest()
    {
        using var temp = new TestTempDirectory();
        var root = temp.Path;
        WriteCli(root, "Tools/EcadMcadBridge.SolidWorks.Smoke");
        WriteManifest(root, cliVersion: "0.4.1");
        var explicitCli = WriteCli(root, "explicit");

        var status = Resolver(root, new FakeProbe("0.4.1"))
            .Resolve(new BridgeUiSettings(CliPath: explicitCli));

        Assert.True(status.Available);
        Assert.Equal(BridgeCliSource.Settings, status.Source);
        Assert.Equal(Path.GetFullPath(explicitCli), status.ExecutablePath);
    }

    [Fact]
    public void SettingsSave_IsAtomicAndLeavesNoTemporaryFile()
    {
        using var temp = new TestTempDirectory();
        var path = temp.File("ui-settings.json");
        var settings = new BridgeUiSettings(CliPath: @"C:\tools\bridge.exe");

        BridgeUiSettingsStore.Save(settings, path);

        Assert.True(File.Exists(path));
        Assert.Empty(Directory.GetFiles(temp.Path, "*.tmp-*"));
        Assert.Equal(settings.CliPath, BridgeUiSettingsStore.Load(path).CliPath);
    }

    private static BridgeCliResolver Resolver(string baseDirectory, IBridgeCliProbe? probe = null) =>
        new(baseDirectory, probe ?? new FakeProbe("0.4.1"));

    private static string WriteCli(string root, string relativeDirectory)
    {
        var directory = Path.Combine(root, relativeDirectory.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, BridgeCliResolver.ExecutableName);
        File.WriteAllText(path, string.Empty);
        return path;
    }

    private static string WriteManifest(string root, string cliVersion)
    {
        var manifest = BridgeInstallationManifest.Create(
            productVersion: BridgeCliResolver.CurrentAddInVersion,
            addInVersion: BridgeCliResolver.CurrentAddInVersion,
            cliVersion: cliVersion,
            cliRelativePath: "Tools/EcadMcadBridge.SolidWorks.Smoke/" + BridgeCliResolver.ExecutableName,
            minimumSupportedCliVersion: cliVersion,
            supportedAltiumVersionRange: "26.0-26.99");
        var path = Path.Combine(root, BridgeInstallationManifest.RelativeManifestPath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(manifest, JsonOptions));
        return path;
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    private sealed class FakeProbe : IBridgeCliProbe
    {
        private readonly string _version;

        public FakeProbe(string version)
        {
            _version = version;
        }

        public List<string> Paths { get; } = new();

        public BridgeCliProbeResult Probe(string executable)
        {
            Paths.Add(executable);
            return new BridgeCliProbeResult(
                true,
                0,
                "schemaVersion=1\nproductVersion=" + _version + "\n",
                string.Empty,
                null);
        }
    }
}
