using System.IO;
using System.Text.RegularExpressions;

namespace FFXIVLauncherEnhancer.Services;

/// <summary>
/// Builds arguments for Dalamud's official development-only Fake Launch command.
/// Fake Launch uses local test arguments; it is not an authenticated game session.
/// </summary>
public static class DalamudFakeLaunchCommand
{
    public static IReadOnlyList<string> BuildArguments(
        string gameExecutablePath,
        string injectorWorkingDirectory,
        string configurationPath,
        string pluginDirectory,
        string assetDirectory,
        string tempDirectory,
        string logDirectory,
        string clientLanguage,
        int delayInitializeMs,
        bool loadPlugins,
        string logName = "FakeLaunch")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameExecutablePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(injectorWorkingDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(configurationPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(assetDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(tempDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(logDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(clientLanguage);
        if (string.IsNullOrWhiteSpace(logName) ||
            logName.Length > 64 ||
            !Regex.IsMatch(logName, "^[A-Za-z0-9._-]+$", RegexOptions.CultureInvariant))
        {
            throw new ArgumentException("The Fake Launch log name contains unsupported characters.", nameof(logName));
        }

        var normalizedGamePath = Path.GetFullPath(gameExecutablePath);
        if (!Path.GetFileName(normalizedGamePath).Equals("ffxiv_dx11.exe", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Fake Launch requires the FFXIV DirectX 11 executable.", nameof(gameExecutablePath));

        var args = new List<string>
        {
            "launch",
            "-f",
            "-g",
            normalizedGamePath,
            "-m",
            "inject",
            $"--dalamud-working-directory={Path.GetFullPath(injectorWorkingDirectory)}",
            $"--dalamud-configuration-path={Path.GetFullPath(configurationPath)}",
            $"--dalamud-plugin-directory={Path.GetFullPath(pluginDirectory)}",
            $"--dalamud-asset-directory={Path.GetFullPath(assetDirectory)}",
            $"--dalamud-temp-directory={Path.GetFullPath(tempDirectory)}",
            $"--dalamud-client-language={clientLanguage}",
            $"--dalamud-delay-initialize={Math.Clamp(delayInitializeMs, 0, 30000)}",
            $"--logpath={Path.GetFullPath(logDirectory)}",
            $"--logname={logName}"
        };

        if (!loadPlugins)
            args.Add("--no-plugin");

        return args;
    }
}
