namespace FFXIVLauncherEnhancer.Models;

public sealed class AppSettings
{
    public string? LauncherExecutablePath { get; set; }

    // Default to the companion workflow: opening Enhancer also opens XIVLauncher.
    public bool AutoStartLauncher { get; set; } = true;
}
