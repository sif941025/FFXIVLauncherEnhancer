using System.Diagnostics;
using System.IO;
using Microsoft.Win32;
using FFXIVLauncherEnhancer.Models;

namespace FFXIVLauncherEnhancer.Services;

/// <summary>
/// Locates the official Windows XIVLauncher installation without assuming
/// that its versioned executable lives at one fixed path.
/// </summary>
public sealed class LauncherLocator
{
    private const string ExecutableName = "XIVLauncher.exe";
    private const string UninstallRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";

    public LauncherDetectionResult Detect(string? preferredExecutablePath = null)
    {
        var found = new Dictionary<string, (LauncherCandidate Candidate, int Priority)>(
            StringComparer.OrdinalIgnoreCase);

        void AddExecutable(string? path, string source, int priority, bool isRunning = false)
        {
            if (string.IsNullOrWhiteSpace(path))
                return;

            try
            {
                var fullPath = Path.GetFullPath(Environment.ExpandEnvironmentVariables(path.Trim().Trim('"')));
                if (!Path.GetFileName(fullPath).Equals(ExecutableName, StringComparison.OrdinalIgnoreCase))
                    return;

                if (!File.Exists(fullPath))
                    return;

                var candidate = new LauncherCandidate(fullPath, source, isRunning);
                if (!found.TryGetValue(fullPath, out var existing) || priority > existing.Priority ||
                    (isRunning && !existing.Candidate.IsRunning))
                {
                    found[fullPath] = (candidate, priority);
                }
            }
            catch
            {
                // Ignore malformed registry values and inaccessible paths.
            }
        }

        void AddInstallRoot(string? root, string source, int priority)
        {
            if (string.IsNullOrWhiteSpace(root))
                return;

            try
            {
                root = Environment.ExpandEnvironmentVariables(root.Trim().Trim('"'));
                if (File.Exists(root))
                {
                    AddExecutable(root, source, priority);
                    return;
                }

                if (!Directory.Exists(root))
                    return;

                AddExecutable(Path.Combine(root, ExecutableName), source + " / root", priority);
                AddExecutable(Path.Combine(root, "current", ExecutableName), source + " / current", priority - 1);

                var versionDirectories = Directory.GetDirectories(root, "app-*")
                    .Select(path => new
                    {
                        Path = path,
                        Version = ParseAppVersion(path),
                        Modified = SafeLastWriteTime(path)
                    })
                    .OrderByDescending(item => item.Version)
                    .ThenByDescending(item => item.Modified)
                    .ToList();

                for (var index = 0; index < versionDirectories.Count; index++)
                {
                    var item = versionDirectories[index];
                    AddExecutable(
                        Path.Combine(item.Path, ExecutableName),
                        source + " / version directory",
                        priority - 10 - index);
                }
            }
            catch
            {
                // Directory enumeration can fail because of permissions or concurrent updates.
            }
        }

        // Prefer the exact executable that is already running.
        try
        {
            foreach (var process in Process.GetProcessesByName("XIVLauncher"))
            {
                using (process)
                {
                    try
                    {
                        AddExecutable(process.MainModule?.FileName, "Currently running XIVLauncher", 1000, true);
                    }
                    catch
                    {
                        // MainModule can be inaccessible across privilege boundaries.
                    }
                }
            }
        }
        catch
        {
            // Process enumeration is best-effort.
        }

        // A path selected by the user is more reliable than inferred registry entries.
        AddExecutable(preferredExecutablePath, "User-specified path", 900);

        // Official Windows installer default and Squirrel-style version folders.
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var defaultRoot = Path.Combine(localAppData, "XIVLauncher");
        AddInstallRoot(defaultRoot, "Default Local AppData installation directory", 800);

        // Look through Add/Remove Programs entries. The official installer is an EXE
        // installer, but Windows may still register an uninstall entry here.
        ScanUninstallRegistry((path, source, priority) => AddExecutable(path, source, priority), AddInstallRoot);

        var ordered = found.Values
            .OrderByDescending(item => item.Candidate.IsRunning)
            .ThenByDescending(item => item.Priority)
            .Select(item => item.Candidate)
            .ToList();

        return new LauncherDetectionResult(ordered);
    }

    private static void ScanUninstallRegistry(
        Action<string?, string, int> addExecutable,
        Action<string?, string, int> addInstallRoot)
    {
        var registryViews = new[] { RegistryView.Registry64, RegistryView.Registry32 };
        var registryHives = new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine };

        foreach (var hive in registryHives)
        {
            foreach (var view in registryViews)
            {
                try
                {
                    using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                    using var uninstallKey = baseKey.OpenSubKey(UninstallRegistryPath);
                    if (uninstallKey is null)
                        continue;

                    foreach (var subKeyName in uninstallKey.GetSubKeyNames())
                    {
                        try
                        {
                            using var appKey = uninstallKey.OpenSubKey(subKeyName);
                            if (appKey is null)
                                continue;

                            var displayName = appKey.GetValue("DisplayName") as string;
                            if (displayName?.Contains("XIVLauncher", StringComparison.OrdinalIgnoreCase) != true)
                                continue;

                            const int registryPriority = 700;
                            var installLocation = appKey.GetValue("InstallLocation") as string;
                            var displayIcon = appKey.GetValue("DisplayIcon") as string;
                            var uninstallString = appKey.GetValue("UninstallString") as string;

                            addInstallRoot(installLocation, "Windows application registry entry", registryPriority);

                            var iconExecutable = ExtractExecutablePath(displayIcon);
                            addExecutable(iconExecutable, "Windows application icon registry entry", registryPriority + 1);
                            if (!string.IsNullOrWhiteSpace(iconExecutable))
                                addInstallRoot(Path.GetDirectoryName(iconExecutable), "Windows application icon directory", registryPriority);

                            var uninstallExecutable = ExtractExecutablePath(uninstallString);
                            if (!string.IsNullOrWhiteSpace(uninstallExecutable))
                                addInstallRoot(Path.GetDirectoryName(uninstallExecutable), "Windows uninstall registry entry", registryPriority - 5);
                        }
                        catch
                        {
                            // Ignore one malformed or inaccessible uninstall entry.
                        }
                    }
                }
                catch
                {
                    // Some registry hives/views may be unavailable to the current user.
                }
            }
        }
    }

    private static string? ExtractExecutablePath(string? command)
    {
        if (string.IsNullOrWhiteSpace(command))
            return null;

        var value = command.Trim();
        if (value.StartsWith('"'))
        {
            var closingQuote = value.IndexOf('"', 1);
            if (closingQuote > 1)
                return value[1..closingQuote];
        }

        var exeIndex = value.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return exeIndex >= 0 ? value[..(exeIndex + 4)].Trim().Trim('"') : null;
    }

    private static Version ParseAppVersion(string directoryPath)
    {
        var directoryName = Path.GetFileName(directoryPath);
        var versionText = directoryName.StartsWith("app-", StringComparison.OrdinalIgnoreCase)
            ? directoryName[4..]
            : directoryName;

        return Version.TryParse(versionText, out var version)
            ? version
            : new Version(0, 0);
    }

    private static DateTime SafeLastWriteTime(string path)
    {
        try
        {
            return Directory.GetLastWriteTimeUtc(path);
        }
        catch
        {
            return DateTime.MinValue;
        }
    }
}
