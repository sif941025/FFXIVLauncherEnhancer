namespace FFXIVLauncherEnhancer.Services;

/// <summary>
/// Reuse an existing launcher only when resuming a pending login for the same
/// account/process. A new account launch must receive its own XIVLauncher
/// process so its --account argument is applied to that instance.
/// </summary>
public static class LauncherInstancePolicy
{
    public static bool ShouldReuseExistingInstance(int? preferredProcessId) =>
        preferredProcessId is > 0;
}
