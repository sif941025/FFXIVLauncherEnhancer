using System.Diagnostics;
using System.IO;
using System.Net.Http;

namespace FFXIVLauncherEnhancer.Services;

/// <summary>
/// Starts the installed XIVLauncher with its native account-selection and
/// autologin command-line options, then supplies TOTP through XL's localhost OTP listener.
/// </summary>
public sealed class LauncherLoginService
{
    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(2)
    };

    public int GetRunningLauncherCount()
    {
        var count = 0;
        foreach (var process in Process.GetProcessesByName("XIVLauncher"))
        {
            using (process)
            {
                try
                {
                    if (!process.HasExited)
                        count++;
                }
                catch
                {
                    // Ignore processes that exit while being inspected.
                }
            }
        }

        return count;
    }

    public bool IsLauncherRunning() => GetRunningLauncherCount() > 0;

    public Process StartSelectedAccount(
        string executablePath,
        XivLauncherAccount account,
        out bool reusedExistingInstance,
        int? preferredProcessId = null)
    {
        if (!File.Exists(executablePath))
            throw new FileNotFoundException("XIVLauncher.exe could not be found.", executablePath);

        // XIVLauncher is single-instance. Starting it again while its UI is already
        // open can return a short-lived forwarding process, not the process that
        // actually owns the window. Attach to the existing matching installation
        // so UI Automation targets the real login form and its OTP dialogs.
        var existing = FindExistingLauncherProcess(executablePath, preferredProcessId);
        if (existing is not null)
        {
            reusedExistingInstance = true;
            return existing;
        }

        reusedExistingInstance = false;
        var workingDirectory = Path.GetDirectoryName(executablePath)
            ?? Environment.CurrentDirectory;

        // Always suppress XIVLauncher's automatic default-mode login. Enhancer
        // must first choose the user's requested native action (Normal / no Dalamud /
        // no plugins) from the launcher dropdown. Saved passwords remain in XL's
        // Credential Manager and are still prefilled into its login form.
        var startInfo = new ProcessStartInfo
        {
            FileName = executablePath,
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            CreateNoWindow = false
        };

        startInfo.ArgumentList.Add("--account");
        startInfo.ArgumentList.Add(account.Id);
        startInfo.ArgumentList.Add("--noautologin");

        var process = Process.Start(startInfo);
        return process
            ?? throw new InvalidOperationException("Windows could not start XIVLauncher.");
    }

    private static Process? FindExistingLauncherProcess(
        string executablePath, int? preferredProcessId)
    {
        string expectedPath;
        try
        {
            expectedPath = Path.GetFullPath(executablePath);
        }
        catch
        {
            return null;
        }

        var candidates = new List<(Process Process, bool HasMainWindow, DateTime StartTime)>();
        try
        {
            foreach (var process in Process.GetProcessesByName("XIVLauncher"))
            {
                try
                {
                    if (process.HasExited)
                    {
                        process.Dispose();
                        continue;
                    }

                    var actualPath = process.MainModule?.FileName;
                    if (string.IsNullOrWhiteSpace(actualPath) ||
                        !string.Equals(
                            Path.GetFullPath(actualPath),
                            expectedPath,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        process.Dispose();
                        continue;
                    }

                    var startTime = process.StartTime.ToUniversalTime();
                    var hasMainWindow = process.MainWindowHandle != IntPtr.Zero;
                    candidates.Add((process, hasMainWindow, startTime));
                }
                catch
                {
                    process.Dispose();
                }
            }
        }
        catch
        {
            // Process enumeration is best-effort. Fall back to starting a new request.
        }

        if (candidates.Count == 0)
            return null;

        var selected = preferredProcessId.HasValue
            ? candidates.FirstOrDefault(candidate => candidate.Process.Id == preferredProcessId.Value).Process
            : null;

        selected ??= candidates
            .OrderByDescending(candidate => candidate.HasMainWindow)
            .ThenBy(candidate => candidate.StartTime)
            .Select(candidate => candidate.Process)
            .FirstOrDefault();

        foreach (var candidate in candidates)
        {
            if (!ReferenceEquals(candidate.Process, selected))
                candidate.Process.Dispose();
        }

        return selected;
    }

    public async Task<bool> SendOtpWhenPromptIsReadyAsync(
        string secret,
        TimeSpan timeout,
        IProgress<string>? status = null,
        CancellationToken cancellationToken = default)
    {
        var endpoint = new Uri("http://127.0.0.1:4646/ffxivlauncher/");
        var deadline = DateTimeOffset.UtcNow + timeout;
        Exception? lastError = null;

        while (DateTimeOffset.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Generate at send time so a code that expires during launcher startup is never reused.
            var code = TotpGenerator.Generate(secret);
            try
            {
                using var response = await Http.GetAsync(
                    new Uri(endpoint, code), cancellationToken);
                if (response.IsSuccessStatusCode)
                {
                    var payload = await response.Content.ReadAsStringAsync(cancellationToken);
                    using var document = System.Text.Json.JsonDocument.Parse(payload);
                    if (document.RootElement.TryGetProperty("app", out var appName) &&
                        string.Equals(appName.GetString(), "XIVLauncher", StringComparison.Ordinal))
                    {
                        status?.Report("XIVLauncher received the OTP code.");
                        return true;
                    }

                    lastError = new InvalidDataException("127.0.0.1:4646  is not the XIVLauncher OTP service.");
                }
                else
                {
                    lastError = new HttpRequestException(
                        $"XIVLauncher OTP listener returned HTTP {(int)response.StatusCode}.");
                }
            }
            catch (Exception ex) when (
                (ex is HttpRequestException or TaskCanceledException) &&
                !cancellationToken.IsCancellationRequested)
            {
                lastError = ex;
            }

            status?.Report("Waiting for the XIVLauncher OTP prompt...");
            await Task.Delay(TimeSpan.FromMilliseconds(500), cancellationToken);
        }

        status?.Report(lastError is null
            ? "Timed out while waiting for the OTP prompt."
            : $"Unable to connect to the XIVLauncher OTP interface: {lastError.Message}");
        return false;
    }
}

/// <summary>
/// Reads, but never changes, XIVLauncher's own OTP HTTP listener setting.
/// </summary>
public sealed class XivLauncherSettingsReader
{
    private readonly string _settingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "XIVLauncher", "launcher.json");

    public bool IsOtpServerEnabled()
    {
        if (!File.Exists(_settingsPath))
            return false;

        using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(_settingsPath));
        foreach (var property in document.RootElement.EnumerateObject())
        {
            if (string.Equals(property.Name, "OtpServerEnabled", StringComparison.OrdinalIgnoreCase))
                return property.Value.ValueKind == System.Text.Json.JsonValueKind.True;
        }

        return false;
    }
}
