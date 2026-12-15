using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Win32;

namespace FFXIVLauncherEnhancer.Services;

/// <summary>
/// Locates the separately installed Stable copy without confusing it with the
/// Beta executable, which intentionally has the same EXE file name.
/// </summary>
public static class StableInstallationLocator
{
    private const string StableDisplayName = "FFXIV Launcher Enhancer";
    private const string StableAppId = "{C6F2B9B7-4D4A-4D2B-9D36-4D7F4B1B0A11}";

    public static string? FindExecutable()
    {
        var candidates = new List<string>();
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        candidates.Add(Path.Combine(
            localAppData, "Programs", StableDisplayName, "FFXIVLauncherEnhancer.exe"));

        AddUninstallEntryCandidate(
            Registry.CurrentUser.OpenSubKey(
                $@"Software\Microsoft\Windows\CurrentVersion\Uninstall\{StableAppId}_is1"),
            candidates);

        AddUninstallEntryCandidate(
            Registry.LocalMachine.OpenSubKey(
                $@"Software\Microsoft\Windows\CurrentVersion\Uninstall\{StableAppId}_is1"),
            candidates);

        AddMatchingUninstallEntries(
            Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall"),
            candidates);
        AddMatchingUninstallEntries(
            Registry.LocalMachine.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall"),
            candidates);

        return candidates
            .Select(Path.GetFullPath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(File.Exists);
    }

    public static bool IsRunning(string stableExecutablePath)
    {
        var expectedPath = Path.GetFullPath(stableExecutablePath);

        foreach (var process in Process.GetProcessesByName("FFXIVLauncherEnhancer"))
        {
            using (process)
            {
                try
                {
                    if (process.HasExited)
                        continue;

                    var actualPath = process.MainModule?.FileName;
                    if (string.IsNullOrWhiteSpace(actualPath))
                        return true;

                    if (string.Equals(
                            Path.GetFullPath(actualPath),
                            expectedPath,
                            StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                catch (Win32Exception)
                {
                    // Fail closed: an inaccessible same-name process could be Stable.
                    return true;
                }
                catch (InvalidOperationException)
                {
                    // The process exited while being inspected.
                }
            }
        }

        return false;
    }

    private static void AddMatchingUninstallEntries(RegistryKey? root, List<string> candidates)
    {
        if (root is null)
            return;

        using (root)
        {
            foreach (var subKeyName in root.GetSubKeyNames())
            {
                try
                {
                    using var subKey = root.OpenSubKey(subKeyName);
                    if (subKey is null)
                        continue;

                    var displayName = subKey.GetValue("DisplayName") as string;
                    if (!string.Equals(displayName, StableDisplayName, StringComparison.OrdinalIgnoreCase))
                        continue;

                    AddUninstallEntryCandidate(subKey, candidates, leaveOpen: true);
                }
                catch
                {
                    // One malformed uninstall entry must not prevent other candidates being checked.
                }
            }
        }
    }

    private static void AddUninstallEntryCandidate(
        RegistryKey? key,
        List<string> candidates,
        bool leaveOpen = false)
    {
        if (key is null)
            return;

        try
        {
            var installLocation = key.GetValue("InstallLocation") as string;
            if (!string.IsNullOrWhiteSpace(installLocation))
                candidates.Add(Path.Combine(installLocation, "FFXIVLauncherEnhancer.exe"));

            var displayIcon = key.GetValue("DisplayIcon") as string;
            if (!string.IsNullOrWhiteSpace(displayIcon))
            {
                var iconPath = displayIcon.Trim().Trim('"');
                var comma = iconPath.LastIndexOf(',');
                if (comma >= 0 && int.TryParse(iconPath[(comma + 1)..], out _))
                    iconPath = iconPath[..comma].Trim().Trim('"');
                if (string.Equals(
                        Path.GetFileName(iconPath),
                        "FFXIVLauncherEnhancer.exe",
                        StringComparison.OrdinalIgnoreCase))
                    candidates.Add(iconPath);
            }
        }
        finally
        {
            if (!leaveOpen)
                key.Dispose();
        }
    }
}
