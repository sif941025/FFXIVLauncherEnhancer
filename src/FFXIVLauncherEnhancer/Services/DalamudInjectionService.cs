using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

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

        var logName = DalamudInjectionDiagnostics.CreateLogName(
            session.GameProcessId, DateTime.UtcNow);
        var injectorLogPath = Path.Combine(
            profilePaths.LogsDirectory, $"dalamud.injector-{logName}.log");
        var bootLogPath = Path.Combine(
            profilePaths.LogsDirectory, $"dalamud.boot-{logName}.log");

        var startInfo = new ProcessStartInfo
        {
            FileName = install.InjectorPath,
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        foreach (var argument in DalamudInjectionDiagnostics.BuildArguments(
                     session.GameProcessId,
                     workingDirectory,
                     profilePaths.ConfigurationPath,
                     profilePaths.PluginDirectory,
                     install.AssetDirectory,
                     install.ClientLanguage,
                     install.InjectionDelayMs,
                     profilePaths.TempDirectory,
                     profilePaths.LogsDirectory,
                     logName,
                     noPlugins))
        {
            startInfo.ArgumentList.Add(argument);
        }

        startInfo.Environment["DALAMUD_RUNTIME"] = install.RuntimeDirectory;
        startInfo.Environment["DOTNET_ROOT"] = install.RuntimeDirectory;

        progress?.Report(
            $"Injecting Dalamud into FFXIV PID {session.GameProcessId} using profile \"{session.AccountName}\". " +
            $"Verbose logs: {profilePaths.LogsDirectory}");

        using var injector = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Windows could not start the official Dalamud.Injector.exe.");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(75));

        // Drain both redirected pipes immediately so the Injector cannot block
        // when its verbose console output fills an OS pipe buffer.
        var stdoutTask = injector.StandardOutput.ReadToEndAsync();
        var stderrTask = injector.StandardError.ReadToEndAsync();

        try
        {
            await injector.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            try
            {
                if (!injector.HasExited)
                    injector.Kill(entireProcessTree: true);
            }
            catch
            {
                // Preserve the timeout/cancellation diagnostics below.
            }

            try
            {
                await injector.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            }
            catch
            {
                // The timeout report still includes the log paths and available output.
            }

            var timeoutStdout = await TryReadInjectorOutputAsync(stdoutTask);
            var timeoutStderr = await TryReadInjectorOutputAsync(stderrTask);
            var timeoutInjectorLog = DalamudInjectionDiagnostics.ReadLogTail(injectorLogPath);
            var timeoutBootLog = DalamudInjectionDiagnostics.ReadLogTail(bootLogPath);
            var timeoutExitCode = injector.HasExited ? injector.ExitCode : -1;
            var timeoutDetails = DalamudInjectionDiagnostics.BuildFailureDetails(
                timeoutExitCode,
                profilePaths.LogsDirectory,
                injectorLogPath,
                bootLogPath,
                timeoutStdout,
                timeoutStderr,
                timeoutInjectorLog,
                timeoutBootLog);

            if (cancellationToken.IsCancellationRequested)
                throw new OperationCanceledException(
                    "Dalamud injection was cancelled. " + timeoutDetails,
                    cancellationToken);

            throw new TimeoutException(
                "Dalamud Injector did not complete within 75 seconds." +
                Environment.NewLine + timeoutDetails);
        }

        var stdout = await stdoutTask;
        var stderr = await stderrTask;
        var injectorLog = DalamudInjectionDiagnostics.ReadLogTail(injectorLogPath);
        var bootLog = DalamudInjectionDiagnostics.ReadLogTail(bootLogPath);

        if (!DalamudInjectionDiagnostics.IsSuccessful(
                injector.ExitCode, stdout, stderr, injectorLog, bootLog))
        {
            var details = DalamudInjectionDiagnostics.BuildFailureDetails(
                injector.ExitCode,
                profilePaths.LogsDirectory,
                injectorLogPath,
                bootLogPath,
                stdout,
                stderr,
                injectorLog,
                bootLog);

            throw new InvalidOperationException(details);
        }

        if (!GameSessionTracker.IsGameSessionRunning(session))
        {
            throw new InvalidOperationException(
                "The official Injector reported successful Dalamud boot initialization, but the target FFXIV process exited immediately afterwards." +
                Environment.NewLine +
                DalamudInjectionDiagnostics.BuildFailureDetails(
                    injector.ExitCode,
                    profilePaths.LogsDirectory,
                    injectorLogPath,
                    bootLogPath,
                    stdout,
                    stderr,
                    injectorLog,
                    bootLog));
        }

        progress?.Report(noPlugins
            ? "Dalamud boot initialization completed. No plugins were loaded for this session."
            : "Dalamud boot initialization completed and the isolated profile was applied.");
    }

    private static async Task<string> TryReadInjectorOutputAsync(Task<string> outputTask)
    {
        try
        {
            return await outputTask.WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (Exception ex)
        {
            return $"(output collection failed: {ex.GetType().Name}: {ex.Message})";
        }
    }

    /// <summary>
    /// Starts the official Dalamud development Fake Launch flow. It uses
    /// XivLauncher's installed injector and local fake arguments, not account
    /// credentials or an authenticated online session.
    /// </summary>
    public async Task<DalamudFakeLaunchResult> LaunchFakeTestSessionAsync(
        string gameExecutablePath,
        DalamudProfilePaths profilePaths,
        bool loadPlugins,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameExecutablePath);
        ArgumentNullException.ThrowIfNull(profilePaths);

        if (DalamudProfileService.IsAnyGameRunning())
            throw new InvalidOperationException(
                "Close every FFXIV game process before starting a Fake Launch test session.");

        var normalizedGamePath = Path.GetFullPath(gameExecutablePath);
        if (!Path.GetFileName(normalizedGamePath).Equals("ffxiv_dx11.exe", StringComparison.OrdinalIgnoreCase) ||
            !File.Exists(normalizedGamePath))
        {
            throw new FileNotFoundException(
                "Select the installed FFXIV DirectX 11 executable (game\\ffxiv_dx11.exe).",
                normalizedGamePath);
        }

        var gameDirectory = Path.GetDirectoryName(normalizedGamePath)
            ?? throw new DirectoryNotFoundException("Unable to determine the FFXIV game directory.");
        if (!File.Exists(Path.Combine(gameDirectory, "ffxivgame.ver")))
            throw new FileNotFoundException(
                "The FFXIV installation is missing game\\ffxivgame.ver. Complete a normal game update before using Fake Launch.",
                Path.Combine(gameDirectory, "ffxivgame.ver"));

        var install = ResolveOfficialInstall();
        var workingDirectory = Path.GetDirectoryName(install.InjectorPath)
            ?? throw new DirectoryNotFoundException("Unable to locate the Dalamud Injector working directory.");

        Directory.CreateDirectory(profilePaths.Root);
        Directory.CreateDirectory(profilePaths.PluginDirectory);
        Directory.CreateDirectory(profilePaths.DevPluginDirectory);
        Directory.CreateDirectory(profilePaths.PluginConfigsDirectory);
        Directory.CreateDirectory(profilePaths.LogsDirectory);
        Directory.CreateDirectory(profilePaths.TempDirectory);

        if (!File.Exists(profilePaths.ConfigurationPath))
            File.WriteAllText(profilePaths.ConfigurationPath, "{}");

        // Use a unique log name for every Fake Launch run so an earlier
        // successful session cannot make a later failed run look successful.
        var logName = "fake-launch-" + DalamudInjectionDiagnostics.CreateLogName(
            Environment.ProcessId, DateTime.UtcNow);
        var injectorLogPath = Path.Combine(
            profilePaths.LogsDirectory, $"dalamud.injector-{logName}.log");
        var bootLogPath = Path.Combine(
            profilePaths.LogsDirectory, $"dalamud.boot-{logName}.log");

        var arguments = DalamudFakeLaunchCommand.BuildArguments(
            normalizedGamePath,
            workingDirectory,
            profilePaths.ConfigurationPath,
            profilePaths.PluginDirectory,
            install.AssetDirectory,
            profilePaths.TempDirectory,
            profilePaths.LogsDirectory,
            install.ClientLanguage,
            install.InjectionDelayMs,
            loadPlugins,
            logName);

        var startInfo = new ProcessStartInfo
        {
            FileName = install.InjectorPath,
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        foreach (var argument in arguments)
            startInfo.ArgumentList.Add(argument);

        startInfo.Environment["DALAMUD_RUNTIME"] = install.RuntimeDirectory;
        startInfo.Environment["DOTNET_ROOT"] = install.RuntimeDirectory;

        progress?.Report(loadPlugins
            ? "Starting the official Dalamud Fake Launch test session with the shared installed plugins..."
            : "Starting the official Dalamud Fake Launch test session without loading plugins...");

        using var injector = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Windows could not start the official Dalamud.Injector.exe.");

        var stdoutTask = injector.StandardOutput.ReadToEndAsync();
        var stderrTask = injector.StandardError.ReadToEndAsync();

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(120));

        try
        {
            await injector.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            try
            {
                if (!injector.HasExited)
                    injector.Kill(entireProcessTree: true);
            }
            catch
            {
                // Preserve the timeout/cancellation diagnostics below.
            }

            try
            {
                await injector.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            }
            catch
            {
                // Continue with the output and log data available so far.
            }

            var timeoutStdout = await TryReadInjectorOutputAsync(stdoutTask);
            var timeoutStderr = await TryReadInjectorOutputAsync(stderrTask);
            var timeoutInjectorLog = DalamudInjectionDiagnostics.ReadLogTail(injectorLogPath);
            var timeoutBootLog = DalamudInjectionDiagnostics.ReadLogTail(bootLogPath);
            var timeoutExitCode = injector.HasExited ? injector.ExitCode : -1;
            var timeoutDetails = DalamudInjectionDiagnostics.BuildFailureDetails(
                timeoutExitCode,
                profilePaths.LogsDirectory,
                injectorLogPath,
                bootLogPath,
                timeoutStdout,
                timeoutStderr,
                timeoutInjectorLog,
                timeoutBootLog);

            if (cancellationToken.IsCancellationRequested)
                throw new OperationCanceledException(
                    "Fake Launch was cancelled. " + timeoutDetails,
                    cancellationToken);

            throw new TimeoutException(
                "Dalamud Injector did not finish starting the Fake Launch session within 120 seconds." +
                Environment.NewLine + timeoutDetails);
        }

        var stdout = await stdoutTask;
        var stderr = await stderrTask;
        var injectorLog = DalamudInjectionDiagnostics.ReadLogTail(injectorLogPath);
        var bootLog = DalamudInjectionDiagnostics.ReadLogTail(bootLogPath);

        if (!DalamudInjectionDiagnostics.IsSuccessful(
                injector.ExitCode, stdout, stderr, injectorLog, bootLog))
        {
            var details = DalamudInjectionDiagnostics.BuildFailureDetails(
                injector.ExitCode,
                profilePaths.LogsDirectory,
                injectorLogPath,
                bootLogPath,
                stdout,
                stderr,
                injectorLog,
                bootLog);

            throw new InvalidOperationException(
                "Official Dalamud Fake Launch did not confirm successful boot initialization." +
                Environment.NewLine + details);
        }

        int? gameProcessId = null;
        var processMatch = Regex.Match(
            stdout + Environment.NewLine + stderr,
            "\\\"pid\\\"\\s*:\\s*(\\d+)",
            RegexOptions.CultureInvariant);
        if (processMatch.Success && int.TryParse(processMatch.Groups[1].Value, out var parsedPid))
            gameProcessId = parsedPid;

        progress?.Report(gameProcessId.HasValue
            ? $"Fake Launch started. FFXIV PID: {gameProcessId.Value}. This is a local test session, not an online login."
            : "The official injector completed the Fake Launch request. Check the game window and FakeLaunch injector log.");

        return new DalamudFakeLaunchResult(
            gameProcessId,
            profilePaths.LogsDirectory,
            loadPlugins,
            stdout,
            stderr);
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

public sealed record DalamudFakeLaunchResult(
    int? GameProcessId,
    string LogDirectory,
    bool PluginsLoaded,
    string StandardOutput,
    string StandardError);
