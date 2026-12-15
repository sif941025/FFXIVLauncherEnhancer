namespace FFXIVLauncherEnhancer.Services;

public static class AppBuildChannel
{
#if BETA_BUILD
    public const bool IsBeta = true;
    public const string DisplayName = "FFXIV Launcher Enhancer Beta";
#else
    public const bool IsBeta = false;
    public const string DisplayName = "FFXIV Launcher Enhancer";
#endif
}
