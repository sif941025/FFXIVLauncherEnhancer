namespace FFXIVLauncherEnhancer.Models;

public sealed class AppSettings
{
    public string? LauncherExecutablePath { get; set; }

    // Account login must be initiated from Enhancer so the selected account arguments are applied.
    public bool AutoStartLauncher { get; set; } = false;
}
