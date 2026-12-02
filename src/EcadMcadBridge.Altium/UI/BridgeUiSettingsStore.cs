using System.IO;
using System.Text.Json;

namespace EcadMcadBridge.Altium.UI;

/// <summary>
/// Persists UI-only settings (package root, assembly path, command executable) under LocalAppData.
/// Synchronization state is never stored here; it remains owned by the SOLIDWORKS side-car.
/// </summary>
public static class BridgeUiSettingsStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "EcadMcadBridge",
        "ui-settings.json");

    public static BridgeUiSettings Load(string? path = null)
    {
        var resolved = string.IsNullOrWhiteSpace(path) ? DefaultPath : path;
        try
        {
            if (!File.Exists(resolved))
                return new BridgeUiSettings();
            var settings = JsonSerializer.Deserialize<BridgeUiSettings>(
                File.ReadAllText(resolved), Options);
            return settings ?? new BridgeUiSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
                                       or ArgumentException or NotSupportedException)
        {
            return new BridgeUiSettings();
        }
    }

    public static void Save(BridgeUiSettings settings, string? path = null)
    {
        var resolved = string.IsNullOrWhiteSpace(path) ? DefaultPath : path;
        string? temporary = null;
        try
        {
            var directory = Path.GetDirectoryName(resolved);
            if (!string.IsNullOrWhiteSpace(directory))
                Directory.CreateDirectory(directory);
            temporary = resolved + ".tmp-" + Guid.NewGuid().ToString("N");
            File.WriteAllText(temporary, JsonSerializer.Serialize(settings, Options));
            // Replace atomically so an interrupted save never leaves a half-written settings file.
            File.Move(temporary, resolved, overwrite: true);
            temporary = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                                       or NotSupportedException)
        {
            // UI settings are best effort; a read-only profile must not block the panel.
        }
        finally
        {
            if (temporary is not null)
            {
                try
                {
                    if (File.Exists(temporary))
                        File.Delete(temporary);
                }
                catch
                {
                    // Best effort cleanup; the original settings file is untouched.
                }
            }
        }
    }
}
