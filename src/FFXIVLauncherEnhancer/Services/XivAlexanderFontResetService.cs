using System.IO;

namespace FFXIVLauncherEnhancer.Services;

public sealed record XivAlexanderFontResetResult(
    int DisabledEnhancerProfileCount,
    int DisabledNativeFontReplacementCount,
    string? BackupPath,
    bool RuntimeConfigFound,
    IReadOnlyList<string> BackupPaths);

/// <summary>
/// Restores the game's normal font path by disabling Enhancer-owned TTMP
/// profiles and native FontReplacement settings. Other modding options remain.
/// </summary>
public sealed class XivAlexanderFontResetService
{
    private readonly StandaloneFontModService _fontModService;
    private readonly XivAlexanderClientConfigStore _configStore;

    public XivAlexanderFontResetService(
        StandaloneFontModService fontModService,
        string? configurationDirectoryOrFile = null)
    {
        ArgumentNullException.ThrowIfNull(fontModService);
        _fontModService = fontModService;

        if (!string.IsNullOrWhiteSpace(configurationDirectoryOrFile) &&
            Path.GetExtension(configurationDirectoryOrFile).Equals(".json", StringComparison.OrdinalIgnoreCase))
        {
            var fullPath = Path.GetFullPath(configurationDirectoryOrFile);
            _configStore = new XivAlexanderClientConfigStore(
                Path.GetDirectoryName(fullPath),
                explicitConfigFile: fullPath);
        }
        else
        {
            _configStore = new XivAlexanderClientConfigStore(configurationDirectoryOrFile);
        }
    }

    public string ConfigurationDirectory => _configStore.ConfigurationDirectory;

    public XivAlexanderFontResetResult RestoreOriginalFonts()
    {
        // Parse and back up config before changing any profile markers. If a
        // config is malformed, the operation stops without partially resetting.
        var mutation = _configStore.DisableNativeFontReplacement();

        var disabledProfiles = 0;
        foreach (var profile in _fontModService.GetProfiles().Where(profile => profile.IsEnabled))
        {
            _fontModService.SetEnabled(profile.Id, enabled: false);
            disabledProfiles++;
        }

        return new XivAlexanderFontResetResult(
            disabledProfiles,
            mutation.ChangedClientCount,
            mutation.BackupPaths.FirstOrDefault(),
            mutation.ConfigFound,
            mutation.BackupPaths);
    }
}
