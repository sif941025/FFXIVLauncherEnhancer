using System.IO;
using System.Text.Json;

namespace FFXIVLauncherEnhancer.Services;

/// <summary>
/// Reads the configured FFXIV installation from XIVLauncher's own settings.
/// This is read-only; the launcher configuration is never modified.
/// </summary>
public sealed class XivLauncherGamePathReader
{
    private readonly string _settingsPath;

    public XivLauncherGamePathReader(string? settingsPath = null)
    {
        _settingsPath = Path.GetFullPath(settingsPath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "XIVLauncher",
            "launcherConfigV3.json"));
    }

    public string? ReadGameExecutablePath()
    {
        if (!File.Exists(_settingsPath))
            return null;

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(_settingsPath));
            if (!TryFindStringProperty(document.RootElement, "GamePath", out var gamePath) ||
                string.IsNullOrWhiteSpace(gamePath))
                return null;

            return ResolveGameExecutablePath(gamePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public static string? ResolveGameExecutablePath(string gamePath)
    {
        if (string.IsNullOrWhiteSpace(gamePath))
            return null;

        try
        {
            var fullPath = Path.GetFullPath(Environment.ExpandEnvironmentVariables(gamePath.Trim().Trim('"')));
            var candidates = new[]
            {
                fullPath,
                Path.Combine(fullPath, "ffxiv_dx11.exe"),
                Path.Combine(fullPath, "game", "ffxiv_dx11.exe")
            };

            return candidates.FirstOrDefault(candidate =>
                Path.GetFileName(candidate).Equals("ffxiv_dx11.exe", StringComparison.OrdinalIgnoreCase) &&
                File.Exists(candidate));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    private static bool TryFindStringProperty(JsonElement element, string propertyName, out string? value)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (property.Name.Equals(propertyName, StringComparison.OrdinalIgnoreCase) &&
                    property.Value.ValueKind == JsonValueKind.String)
                {
                    value = property.Value.GetString();
                    return true;
                }

                if (TryFindStringProperty(property.Value, propertyName, out value))
                    return true;
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                if (TryFindStringProperty(item, propertyName, out value))
                    return true;
            }
        }

        value = null;
        return false;
    }
}
