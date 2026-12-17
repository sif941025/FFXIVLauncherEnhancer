using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace FFXIVLauncherEnhancer.Services;

public sealed record XivAlexanderFontResetResult(
    int DisabledEnhancerProfileCount,
    int DisabledNativeFontReplacementCount,
    string? BackupPath,
    bool RuntimeConfigFound);

/// <summary>
/// Restores the game's normal font path by disabling only Enhancer-owned TTMP
/// font profiles and XivAlexander's native FontReplacement feature.
/// Third-party TTMP packs and game data files are never modified.
/// </summary>
public sealed class XivAlexanderFontResetService
{
    private readonly StandaloneFontModService _fontModService;
    private readonly string _runtimeConfigPath;

    public XivAlexanderFontResetService(
        StandaloneFontModService fontModService,
        string? runtimeConfigPath = null)
    {
        ArgumentNullException.ThrowIfNull(fontModService);
        _fontModService = fontModService;

        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        _runtimeConfigPath = Path.GetFullPath(
            string.IsNullOrWhiteSpace(runtimeConfigPath)
                ? Path.Combine(roaming, "XivAlexander", "config.runtime.json")
                : runtimeConfigPath);
    }

    public string RuntimeConfigPath => _runtimeConfigPath;

    public XivAlexanderFontResetResult RestoreOriginalFonts()
    {
        JsonObject? configRoot = null;
        var runtimeConfigFound = File.Exists(_runtimeConfigPath);
        var changedNativeSettings = 0;

        // Parse and validate before changing any profile markers. A malformed
        // config must never leave the profile set half-reset.
        if (runtimeConfigFound)
        {
            configRoot = JsonNode.Parse(File.ReadAllText(_runtimeConfigPath)) as JsonObject
                ?? throw new InvalidDataException("XivAlexander config.runtime.json must contain a JSON object.");

            foreach (var section in configRoot.ToList())
            {
                if (section.Value is not JsonObject sectionObject)
                    continue;

                var fontReplacement = FindProperty(sectionObject, "FontReplacement");
                if (fontReplacement?.Value is not JsonObject fontReplacementObject)
                    continue;

                var enabled = FindProperty(fontReplacementObject, "Enabled");
                if (enabled?.Value is JsonValue enabledValue &&
                    enabledValue.TryGetValue<bool>(out var isEnabled) &&
                    isEnabled)
                {
                    fontReplacementObject[enabled.Value.Key] = false;
                    changedNativeSettings++;
                }
            }
        }

        string? backupPath = null;
        if (changedNativeSettings > 0)
        {
            backupPath = _runtimeConfigPath +
                         $".font-reset-{DateTime.UtcNow:yyyyMMdd-HHmmssfff}-{Guid.NewGuid():N}.bak";
            File.Copy(_runtimeConfigPath, backupPath, overwrite: false);

            var temporaryPath = _runtimeConfigPath + ".font-reset.tmp";
            try
            {
                File.WriteAllText(temporaryPath, configRoot!.ToJsonString(new JsonSerializerOptions
                {
                    WriteIndented = true
                }));
                File.Move(temporaryPath, _runtimeConfigPath, overwrite: true);
            }
            finally
            {
                if (File.Exists(temporaryPath))
                    File.Delete(temporaryPath);
            }
        }

        var disabledProfiles = 0;
        foreach (var profile in _fontModService.GetProfiles().Where(profile => profile.IsEnabled))
        {
            _fontModService.SetEnabled(profile.Id, enabled: false);
            disabledProfiles++;
        }

        return new XivAlexanderFontResetResult(
            disabledProfiles,
            changedNativeSettings,
            backupPath,
            runtimeConfigFound);
    }

    private static KeyValuePair<string, JsonNode?>? FindProperty(JsonObject parent, string propertyName)
    {
        foreach (var property in parent)
        {
            if (property.Key.Equals(propertyName, StringComparison.OrdinalIgnoreCase))
                return property;
        }

        return null;
    }
}
