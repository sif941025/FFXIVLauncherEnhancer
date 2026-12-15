namespace FFXIVLauncherEnhancer.Models;

public sealed class LauncherCandidate
{
    public LauncherCandidate(string executablePath, string source, bool isRunning)
    {
        ExecutablePath = executablePath;
        Source = source;
        IsRunning = isRunning;
    }

    public string ExecutablePath { get; }
    public string Source { get; }
    public bool IsRunning { get; }
}
