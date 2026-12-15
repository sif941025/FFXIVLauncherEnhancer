namespace FFXIVLauncherEnhancer.Models;

public enum LaunchMode
{
    Normal = 0,
    WithoutDalamud = 1,
    WithoutAllPlugins = 2
}

public static class LaunchModeExtensions
{
    public static string ToDisplayName(this LaunchMode mode) => mode switch
    {
        LaunchMode.Normal => "Normal (Load Dalamud)",
        LaunchMode.WithoutDalamud => "Disable Dalamud",
        LaunchMode.WithoutAllPlugins => "Disable All Plugins",
        _ => "Normal (Load Dalamud)"
    };
}
