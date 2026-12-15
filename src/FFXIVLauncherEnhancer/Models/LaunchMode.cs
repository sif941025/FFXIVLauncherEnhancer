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
        LaunchMode.Normal => "一般模式（載入 Dalamud）",
        LaunchMode.WithoutDalamud => "停用 Dalamud",
        LaunchMode.WithoutAllPlugins => "停用所有外掛程式",
        _ => "一般模式（載入 Dalamud）"
    };
}
