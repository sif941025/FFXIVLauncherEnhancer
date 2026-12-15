using FFXIVLauncherEnhancer.Models;

namespace FFXIVLauncherEnhancer.Models;

public sealed class AppSettings
{
    public string? LauncherExecutablePath { get; set; }

    // Account login must be initiated from Enhancer so the selected account arguments are applied.
    public bool AutoStartLauncher { get; set; } = false;

    public LaunchMode LaunchMode { get; set; } = LaunchMode.Normal;

    // By default, close only the exact XIVLauncher instance started for a game
    // session after that game exits, preventing the old launcher window reappearing.
    public bool CloseLauncherAfterGameExit { get; set; } = true;

    // User-defined website shortcuts shown on the main screen.
    public List<QuickLinkSetting> CustomQuickLinks { get; set; } = [];
}
