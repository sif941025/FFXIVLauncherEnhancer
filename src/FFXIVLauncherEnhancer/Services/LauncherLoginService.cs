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
        int? preferredProcessId = null,
        DateTime? preferredProcessStartUtc = null)
    {
        if (!File.Exists(executablePath))
            throw new FileNotFoundException("XIVLauncher.exe could not be found.", executablePath);

        // Only attach to an existing process when resuming this account's own
        // pending login. A different account always gets a fresh XIVLauncher
        // process so the --account argument is applied to the correct instance.
        if (LauncherInstancePolicy.ShouldReuseExistingInstance(preferredProcessId))
        {
            var existing = FindExistingLauncherProcess(
                executablePath, preferredProcessId!.Value, preferredProcessStartUtc);
            if (existing is not null)
            {
                reusedExistingInstance = true;
                return existing;
            }
        }

        reusedExistingInstance = false;
        var workingDirectory = Path.GetDirectoryName(executablePath)
            ?? Environment.CurrentDirectory;

        // Keep each account launch isolated in its own launcher process. This
        // lets XIVLauncher apply --account to the new instance even while another
        // account's game and launcher remain open.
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
        string executablePath,
        int preferredProcessId,
        DateTime? preferredProcessStartUtc)
    {
        Process process;
        try
        {
            process = Process.GetProcessById(preferredProcessId);
        }
        catch
        {
            return null;
        }

        try
        {
            if (process.HasExited ||
                !string.Equals(process.ProcessName, "XIVLauncher", StringComparison.OrdinalIgnoreCase))
            {
                process.Dispose();
                return null;
            }

            var actualPath = process.MainModule?.FileName;
            if (string.IsNullOrWhiteSpace(actualPath) ||
                !string.Equals(
                    Path.GetFullPath(actualPath),
                    Path.GetFullPath(executablePath),
                    StringComparison.OrdinalIgnoreCase))
            {
                process.Dispose();
                return null;
            }

            var actualStartUtc = process.StartTime.ToUniversalTime();
            if (preferredProcessStartUtc.HasValue &&
                Math.Abs((actualStartUtc - preferredProcessStartUtc.Value.ToUniversalTime()).TotalSeconds) > 2)
            {
                // The PID was reused. Never attach a pending login to another process.
                process.Dispose();
                return null;
            }

            return process;
        }
        catch
        {
            process.Dispose();
            return null;
        }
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
