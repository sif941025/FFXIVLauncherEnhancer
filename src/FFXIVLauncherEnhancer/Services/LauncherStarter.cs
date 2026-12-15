using System.Diagnostics;
using System.IO;

namespace FFXIVLauncherEnhancer.Services;

public sealed class LauncherStarter
{
    public bool IsRunning()
    {
        try
        {
            foreach (var process in Process.GetProcessesByName("XIVLauncher"))
            {
                using (process)
                {
                    try
                    {
                        if (!process.HasExited)
                            return true;
                    }
                    catch
                    {
                        // Ignore a process that exits while being inspected.
                    }
                }
            }
        }
        catch
        {
            // Process enumeration is best-effort.
        }

        return false;
    }

    /// <summary>
    /// Always issues a new Windows process-start request, even if another
    /// XIVLauncher process is already present. XIVLauncher's own single-instance
    /// behavior remains outside the Enhancer's control.
    /// </summary>
    public LauncherStartResult Start(string executablePath)
    {
        if (!File.Exists(executablePath))
            throw new FileNotFoundException("XIVLauncher.exe could not be found.", executablePath);

        var existingProcessDetected = IsRunning();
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
            throw new InvalidOperationException("Windows could not send the XIVLauncher launch request.");

        process.Dispose();
        return new LauncherStartResult(
            LaunchRequestIssued: true,
            ExistingProcessDetected: existingProcessDetected);
    }
}

public sealed record LauncherStartResult(
    bool LaunchRequestIssued,
    bool ExistingProcessDetected);
