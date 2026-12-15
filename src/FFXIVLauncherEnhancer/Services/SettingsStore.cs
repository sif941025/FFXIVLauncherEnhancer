using System.Text.Json;
using System.IO;
using FFXIVLauncherEnhancer.Models;

namespace FFXIVLauncherEnhancer.Services;

public sealed class SettingsStore
{
    private readonly string _settingsPath;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public SettingsStore()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
#if BETA_BUILD
        var settingsDirectory = Path.Combine(appData, "SIF Shifts", "FFXIVLauncherEnhancer-Beta");
#else
        var settingsDirectory = Path.Combine(appData, "SIF Shifts", "FFXIVLauncherEnhancer");
#endif
        _settingsPath = Path.Combine(settingsDirectory, "settings.json");
    }

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(_settingsPath))
                return new AppSettings();

            var json = File.ReadAllText(_settingsPath);
            return JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
        }
        catch
        {
            // A damaged settings file should not prevent the companion app from opening.
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        var directory = Path.GetDirectoryName(_settingsPath)
            ?? throw new InvalidOperationException("Settings directory is unavailable.");

        Directory.CreateDirectory(directory);
        var temporaryPath = _settingsPath + ".tmp";
        var json = JsonSerializer.Serialize(settings, JsonOptions);
        File.WriteAllText(temporaryPath, json);
        File.Move(temporaryPath, _settingsPath, overwrite: true);
    }
}
