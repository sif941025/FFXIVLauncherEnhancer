using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace FFXIVLauncherEnhancer.Services;

/// <summary>
/// Uses the official XIVLauncher-installed Dalamud Injector to inject a selected
/// profile into one exact, already-running FFXIV process.
/// </summary>
public sealed class DalamudInjectionService
{
    private readonly string _launcherRoot = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "XIVLauncher");

    public async Task InjectIntoSessionAsync(
        TrackedGameSession session,
        DalamudProfilePaths profilePaths,
        bool noPlugins,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (profilePaths.IsShared)
            throw new InvalidOperationException("The shared profile must be loaded natively by XIVLauncher. Do not use the isolated-profile injection flow.");

        if (!GameSessionTracker.IsGameSessionRunning(session))
            throw new InvalidOperationException("The target FFXIV process has exited or its identity does not match. Dalamud injection was cancelled.");

        var install = ResolveOfficialInstall();
        Directory.CreateDirectory(profilePaths.Root);
        Directory.CreateDirectory(profilePaths.PluginDirectory);
        Directory.CreateDirectory(profilePaths.DevPluginDirectory);
        Directory.CreateDirectory(profilePaths.PluginConfigsDirectory);
        Directory.CreateDirectory(profilePaths.LogsDirectory);
        Directory.CreateDirectory(profilePaths.TempDirectory);

        if (!File.Exists(profilePaths.ConfigurationPath))
            File.WriteAllText(profilePaths.ConfigurationPath, "{}");

        var workingDirectory = Path.GetDirectoryName(install.InjectorPath)
            ?? throw new DirectoryNotFoundException("Unable to locate the Dalamud Injector working directory.");

        var startInfo = new ProcessStartInfo
        {
            FileName = install.InjectorPath,
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        startInfo.ArgumentList.Add("inject");
        startInfo.ArgumentList.Add(session.GameProcessId.ToString());
        startInfo.ArgumentList.Add($"--dalamud-working-directory={workingDirectory}");
        startInfo.ArgumentList.Add($"--dalamud-configuration-path={profilePaths.ConfigurationPath}");
        startInfo.ArgumentList.Add($"--dalamud-plugin-directory={profilePaths.PluginDirectory}");
        startInfo.ArgumentList.Add($"--dalamud-asset-directory={install.AssetDirectory}");
        startInfo.ArgumentList.Add($"--dalamud-client-language={install.ClientLanguage}");
        startInfo.ArgumentList.Add($"--dalamud-delay-initialize={install.InjectionDelayMs}");
        startInfo.ArgumentList.Add($"--dalamud-temp-directory={profilePaths.TempDirectory}");
        startInfo.ArgumentList.Add($"--logpath={profilePaths.LogsDirectory}");
        startInfo.ArgumentList.Add("--fix-acl");
        startInfo.ArgumentList.Add("--se-debug-privilege");

        if (noPlugins)
            startInfo.ArgumentList.Add("--no-plugin");

        startInfo.Environment["DALAMUD_RUNTIME"] = install.RuntimeDirectory;
        startInfo.Environment["DOTNET_ROOT"] = install.RuntimeDirectory;

        progress?.Report(noPlugins
            ? $"Launching Dalamud with the \"{session.AccountName}\" profile (without loading plugins)..."
            : $"Launching Dalamud with the \"{session.AccountName}\" isolated profile...");

        using var injector = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Windows could not start the official Dalamud.Injector.exe.");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(75));

        var stdoutTask = injector.StandardOutput.ReadToEndAsync(timeout.Token);
        var stderrTask = injector.StandardError.ReadToEndAsync(timeout.Token);

        try
        {
            await injector.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                if (!injector.HasExited)
                    injector.Kill(entireProcessTree: true);
            }
            catch
            {
                // Preserve the timeout message below.
            }

            throw new TimeoutException("Dalamud Injector did not complete within 75 seconds. Check the profile's logs folder.");
        }

        var stdout = await stdoutTask;
        var stderr = await stderrTask;

        if (injector.ExitCode != 0)
        {
            var details = string.Join(
                Environment.NewLine,
                new[] { stderr.Trim(), stdout.Trim() }.Where(x => !string.IsNullOrWhiteSpace(x)));

            throw new InvalidOperationException(
                $"Official Dalamud Injector exit code: {injector.ExitCode}.{Environment.NewLine}{details}");
        }

        progress?.Report(noPlugins
            ? "Dalamud started. No plugins were loaded for this session."
            : "The Dalamud plugin profile assigned to this account was loaded successfully.");
    }

    public void ValidatePrerequisites()
    {
        _ = ResolveOfficialInstall();
    }

    private OfficialDalamudInstall ResolveOfficialInstall()
    {
        var addonRoot = Path.Combine(_launcherRoot, "addon", "Hooks");
        if (!Directory.Exists(addonRoot))
        {
            throw new DirectoryNotFoundException(
                "The Dalamud Injector installed by XIVLauncher could not be found. Launch the game once using XIVLauncher's normal Dalamud mode so it can download the official Dalamud files.");
        }

        var injectorCandidates = Directory.EnumerateDirectories(addonRoot)
            .Select(path => new
            {
                Path = path,
                Version = Version.TryParse(Path.GetFileName(path), out var version)
                    ? version
                    : new Version(0, 0)
            })
            .Where(x => File.Exists(Path.Combine(x.Path, "Dalamud.Injector.exe")) &&
                        File.Exists(Path.Combine(x.Path, "Dalamud.Boot.dll")) &&
                        File.Exists(Path.Combine(x.Path, "Dalamud.dll")))
            .OrderByDescending(x => x.Version)
            .ThenByDescending(x => Directory.GetLastWriteTimeUtc(x.Path))
            .ToList();

        if (injectorCandidates.Count == 0)
        {
            throw new FileNotFoundException(
                "The Dalamud installation managed by XIVLauncher is incomplete; the official Injector or Boot files are missing. Update Dalamud through XIVLauncher first.");
        }

        var injectorPath = Path.Combine(injectorCandidates[0].Path, "Dalamud.Injector.exe");

        var runtimeDirectory = Path.Combine(_launcherRoot, "runtime");
        if (!Directory.Exists(Path.Combine(runtimeDirectory, "host", "fxr")) ||
            !Directory.Exists(Path.Combine(runtimeDirectory, "shared", "Microsoft.NETCore.App")))
        {
            throw new DirectoryNotFoundException(
                "The .NET runtime managed by XIVLauncher could not be found. Launch the game normally through XIVLauncher once so it can download the Dalamud runtime.");
        }

        var assetRoot = Path.Combine(_launcherRoot, "dalamudAssets");
        var assetVersionFile = Path.Combine(assetRoot, "asset.ver");
        string? assetDirectory = null;

        if (File.Exists(assetVersionFile) &&
            int.TryParse(File.ReadAllText(assetVersionFile).Trim(), out var assetVersion))
        {
            var versioned = Path.Combine(assetRoot, assetVersion.ToString());
            if (Directory.Exists(versioned))
                assetDirectory = versioned;
        }

        // Some older installs retain a complete dev asset mirror; use it only
        // when the version marker is absent or the version directory is missing.
        if (assetDirectory is null && Directory.Exists(Path.Combine(assetRoot, "dev")))
            assetDirectory = Path.Combine(assetRoot, "dev");

        if (assetDirectory is null)
        {
            throw new DirectoryNotFoundException(
                "The Dalamud assets downloaded by XIVLauncher could not be found. Launch once using XIVLauncher's native Dalamud mode to complete the asset update.");
        }

        return new OfficialDalamudInstall(
            injectorPath,
            runtimeDirectory,
            assetDirectory,
            ReadClientLanguage(),
            ReadInjectionDelay());
    }

    private string ReadClientLanguage()
    {
        var settingsPath = Path.Combine(_launcherRoot, "launcherConfigV3.json");
        if (!File.Exists(settingsPath))
            return "english";

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(settingsPath));
            if (!TryFindProperty(document.RootElement, "Language", out var value))
                return "english";

            if (value.ValueKind == JsonValueKind.Number &&
                value.TryGetInt32(out var number))
            {
                return number switch
                {
                    0 => "japanese",
                    1 => "english",
                    2 => "german",
                    3 => "french",
                    _ => "english"
                };
            }

            if (value.ValueKind == JsonValueKind.String)
            {
                return value.GetString()?.ToLowerInvariant() switch
                {
                    "japanese" or "ja" => "japanese",
                    "english" or "en" => "english",
                    "german" or "de" => "german",
                    "french" or "fr" => "french",
                    _ => "english"
                };
            }
        }
        catch
        {
            // Language is a best-effort setting; official English is the safe fallback.
        }

        return "english";
    }

    private int ReadInjectionDelay()
    {
        var settingsPath = Path.Combine(_launcherRoot, "launcherConfigV3.json");
        if (!File.Exists(settingsPath))
            return 0;

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(settingsPath));
            if (TryFindProperty(document.RootElement, "DalamudInjectionDelayMs", out var value) &&
                value.ValueKind == JsonValueKind.Number &&
                value.TryGetDecimal(out var decimalValue))
            {
                return (int)Math.Clamp(decimalValue, 0, 30000);
            }
        }
        catch
        {
            // Use the official launcher's zero-delay default if settings cannot be read.
        }

        return 0;
    }

    private static bool TryFindProperty(JsonElement element, string name, out JsonElement value)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    return true;
                }

                if (TryFindProperty(property.Value, name, out value))
                    return true;
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                if (TryFindProperty(item, name, out value))
                    return true;
            }
        }

        value = default;
        return false;
    }

    private sealed record OfficialDalamudInstall(
        string InjectorPath,
        string RuntimeDirectory,
        string AssetDirectory,
        string ClientLanguage,
        int InjectionDelayMs);
}
