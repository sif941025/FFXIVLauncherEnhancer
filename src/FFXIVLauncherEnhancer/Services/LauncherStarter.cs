using System.Diagnostics;

namespace FFXIVLauncherEnhancer.Services;

public sealed class LauncherStarter
{
    public bool IsRunning()
    {
        try
        {
            return Process.GetProcessesByName("XIVLauncher").Length > 0;
        }
        catch
        {
            return false;
        }
    }

    public LauncherStartResult Start(string executablePath)
    {
        if (IsRunning())
            return new LauncherStartResult(AlreadyRunning: true);

        if (!File.Exists(executablePath))
            throw new FileNotFoundException("找不到 XIVLauncher.exe。", executablePath);

        var workingDirectory = Path.GetDirectoryName(executablePath)
            ?? Environment.CurrentDirectory;

        var startInfo = new ProcessStartInfo
        {
            FileName = executablePath,
            WorkingDirectory = workingDirectory,
            UseShellExecute = true
        };

        var process = Process.Start(startInfo);
        if (process is null)
            throw new InvalidOperationException("Windows 未能啟動 XIVLauncher。");

        process.Dispose();
        return new LauncherStartResult(AlreadyRunning: false);
    }
}

public sealed record LauncherStartResult(bool AlreadyRunning);
