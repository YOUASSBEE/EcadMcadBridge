using EcadMcadBridge.Altium.UI;
using Xunit;

namespace EcadMcadBridge.Altium.Tests;

public sealed class BridgeSettingsAndBackendTests
{
    [Fact]
    public void Settings_RoundTrip()
    {
        var path = Path.Combine(Path.GetTempPath(), "bridge-ui-settings-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var settings = new BridgeUiSettings(
                PackageRoot: @"C:\packages",
                AssemblyPath: @"C:\work\Main.SLDASM",
                CliPath: @"C:\tools\cli.exe",
                SideFilter: "Top",
                SyncFilter: "Changed",
                Search: "R1",
                SelectedTab: 3,
                PanelWidth: 1200,
                PanelHeight: 800);
            BridgeUiSettingsStore.Save(settings, path);
            var loaded = BridgeUiSettingsStore.Load(path);

            Assert.Equal(settings.AssemblyPath, loaded.AssemblyPath);
            Assert.Equal(settings.SideFilter, loaded.SideFilter);
            Assert.Equal(settings.SyncFilter, loaded.SyncFilter);
            Assert.Equal(settings.Search, loaded.Search);
            Assert.Equal(3, loaded.SelectedTab);
            Assert.Equal(1200, loaded.PanelWidth);
            Assert.Equal(800, loaded.PanelHeight);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public async Task Backend_PassesExclusionsAndParsesPreview()
    {
        var runner = new RecordingRunner(PreviewJson());
        var backend = new ProcessBridgeUiBackend(
            "bridge.exe",
            Path.Combine(Path.GetTempPath(), "bridge-ui-backend-" + Guid.NewGuid().ToString("N")),
            runner);

        var preview = await backend.GetPreviewAsync(
            @"C:\packages\p1", @"C:\work\Main.SLDASM", new[] { "R1", "R2" }, CancellationToken.None);

        Assert.Equal("preview-1", preview.PreviewId);
        Assert.Contains("--exclude", runner.Arguments);
        Assert.Contains("R1,R2", runner.Arguments);
        Assert.Contains("--sync-preview", runner.Arguments);
    }

    [Fact]
    public async Task Backend_PutsAssemblyImmediatelyAfterSyncVerb()
    {
        var runner = new RecordingRunner(PreviewJson());
        var backend = new ProcessBridgeUiBackend(
            "bridge.exe",
            Path.Combine(Path.GetTempPath(), "bridge-ui-backend-" + Guid.NewGuid().ToString("N")),
            runner);

        await backend.GetPreviewAsync(@"C:\packages\p1", @"C:\work\Main.SLDASM",
            Array.Empty<string>(), CancellationToken.None);

        // The command surface reads the assembly path as the value of --sync-preview; a flag in
        // between is consumed as the path and the call fails before any preview is built.
        var arguments = runner.Arguments.ToList();
        Assert.Equal("--sync-preview", arguments[0]);
        Assert.Equal(@"C:\work\Main.SLDASM", arguments[1]);
        Assert.DoesNotContain("--assembly", arguments);
    }

    [Fact]
    public async Task Backend_MissingResult_ReportsCommandError()
    {
        var backend = new ProcessBridgeUiBackend(
            "bridge.exe",
            Path.Combine(Path.GetTempPath(), "bridge-ui-backend-" + Guid.NewGuid().ToString("N")),
            new RecordingRunner(null, standardError: "command surface failed"));

        var exception = await Assert.ThrowsAsync<BridgeUiException>(() =>
            backend.GetPreviewAsync("pkg", "asm", Array.Empty<string>(), CancellationToken.None));

        Assert.Contains("command surface failed", exception.Message);
    }

    private static string PreviewJson() => """
    {
      "schema": "ecad-mcad-bridge/solidworks-sync-preview",
      "schemaVersion": "1.0.0",
      "previewId": "preview-1",
      "assemblyPath": "C:\\work\\Main.SLDASM",
      "packagePath": "C:\\packages\\p1",
      "excludedDesignators": ["R1", "R2"],
      "packageFingerprint": "pkg-fp",
      "inventoryFingerprint": "inv-fp",
      "ownershipFingerprint": "own-fp",
      "planFingerprint": "plan-fp",
      "canApply": true,
      "reason": "Ready.",
      "inventoryVerified": true,
      "inventoryStatus": "verified",
      "components": [],
      "inventory": [],
      "ownership": [],
      "summary": {
        "preserve": 0, "reactivate": 0, "replaceGeometry": 0, "add": 0,
        "markStale": 0, "conflict": 0, "unresolvedIdentity": 0
      },
      "incremental": {
        "totalOccurrences": 0,
        "unchanged": 0,
        "added": 0,
        "removed": 0,
        "geometryChanged": 0,
        "placementChanged": 0,
        "identityUnresolved": 0,
        "conflict": 0,
        "estimatedMutationCount": 0,
        "noOpCount": 0,
        "decisions": []
      },
      "blockingReasons": [],
      "warnings": []
    }
    """;

    private sealed class RecordingRunner : IBridgeCliRunner
    {
        private readonly string? _resultJson;
        private readonly string _standardError;

        public RecordingRunner(string? resultJson, string standardError = "")
        {
            _resultJson = resultJson;
            _standardError = standardError;
        }

        public IReadOnlyList<string> Arguments { get; private set; } = Array.Empty<string>();

        public Task<BridgeCliResult> RunAsync(
            string executable,
            IReadOnlyList<string> arguments,
            CancellationToken cancellationToken,
            Action<string>? onLine = null)
        {
            Arguments = arguments.ToArray();
            if (_resultJson is not null)
            {
                var outputIndex = arguments.ToList().IndexOf("--output");
                if (outputIndex >= 0 && outputIndex + 1 < arguments.Count)
                {
                    var output = arguments[outputIndex + 1];
                    Directory.CreateDirectory(output);
                    File.WriteAllText(Path.Combine(output, "smoke-result.json"), _resultJson);
                }
            }

            return Task.FromResult(new BridgeCliResult(0, string.Empty, _standardError));
        }
    }
}
