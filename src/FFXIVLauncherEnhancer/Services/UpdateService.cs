using System.Windows;
using System.IO;
using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FFXIVLauncherEnhancer.Services;

public sealed class UpdateService
{
#if BETA_BUILD
    private const string LatestReleaseApi =
        "https://api.github.com/repos/sif941025/FFXIVLauncherEnhancer/releases?per_page=30";
    private const string UpdateAssetName = "FFXIVLauncherEnhancer-Beta-Portable-win-x64.exe";
#else
    private const string LatestReleaseApi =
        "https://api.github.com/repos/sif941025/FFXIVLauncherEnhancer/releases/latest";
    private const string InstallerAssetName = "FFXIVLauncherEnhancer-Setup-win-x64.exe";
#endif

    private const string BetaReleaseApi =
        "https://api.github.com/repos/sif941025/FFXIVLauncherEnhancer/releases?per_page=30";
    private const string BetaInstallerAssetName = "FFXIVLauncherEnhancer-Beta-Setup-win-x64.exe";

    private static readonly HttpClient Http = CreateHttpClient();

    public Version CurrentVersion { get; } =
        Version.TryParse(typeof(App).Assembly.GetName().Version?.ToString(), out var version)
            ? version
            : new Version(0, 1, 1);

    public async Task<UpdateCheckResult> CheckForUpdateAsync(CancellationToken cancellationToken = default)
    {
        using var response = await Http.GetAsync(LatestReleaseApi, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
#if BETA_BUILD
        var releases = await JsonSerializer.DeserializeAsync<List<GitHubRelease>>(
            stream, cancellationToken: cancellationToken);
        var release = releases?
            .Where(item => item.Prerelease &&
                item.TagName?.StartsWith("beta-", StringComparison.OrdinalIgnoreCase) == true)
            .OrderByDescending(item => item.PublishedAt ?? item.CreatedAt)
            .FirstOrDefault();
#else
        var release = await JsonSerializer.DeserializeAsync<GitHubRelease>(
            stream, cancellationToken: cancellationToken);
#endif

        if (release is null || string.IsNullOrWhiteSpace(release.TagName))
            throw new InvalidDataException("GitHub did not return valid release information.");

#if BETA_BUILD
        var versionText = release.TagName["beta-".Length..];
#else
        var versionText = release.TagName.Trim().TrimStart('v', 'V');
#endif
        if (!Version.TryParse(versionText, out var latestVersion))
            throw new InvalidDataException($"Unable to identify version number: {release.TagName}");

        if (latestVersion <= CurrentVersion)
            return new UpdateCheckResult(false, CurrentVersion, latestVersion, release.HtmlUrl, null, null, release.Body);

#if BETA_BUILD
        var updateAsset = release.Assets?.FirstOrDefault(asset =>
            string.Equals(asset.Name, UpdateAssetName, StringComparison.OrdinalIgnoreCase));
#else
        var updateAsset = release.Assets?.FirstOrDefault(asset =>
            string.Equals(asset.Name, InstallerAssetName, StringComparison.OrdinalIgnoreCase));
#endif

        if (updateAsset is null || string.IsNullOrWhiteSpace(updateAsset.BrowserDownloadUrl))
            throw new InvalidDataException("The latest release does not include a usable Windows update package.");

        var expectedHash = updateAsset.Digest;
        if (string.IsNullOrWhiteSpace(expectedHash) ||
            !expectedHash.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The release is missing its SHA-256 checksum. Installation was cancelled for security.");

        return new UpdateCheckResult(
            true, CurrentVersion, latestVersion, release.HtmlUrl,
            updateAsset.BrowserDownloadUrl, expectedHash["sha256:".Length..], release.Body);
    }

    public async Task<string> DownloadAndVerifyUpdateAsync(
        UpdateCheckResult update,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!update.HasUpdate ||
            string.IsNullOrWhiteSpace(update.UpdateUrl) ||
            string.IsNullOrWhiteSpace(update.Sha256))
            throw new InvalidOperationException("No valid update is available to download.");

        var tempDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
#if BETA_BUILD
            "SIF Shifts", "FFXIVLauncherEnhancer-Beta", "Updates", update.LatestVersion.ToString());
#else
            "SIF Shifts", "FFXIVLauncherEnhancer", "Updates", update.LatestVersion.ToString());
#endif
        Directory.CreateDirectory(tempDirectory);
        var updatePath = Path.Combine(tempDirectory, "FFXIVLauncherEnhancer.exe");

        using var response = await Http.GetAsync(
            update.UpdateUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();

        var totalBytes = response.Content.Headers.ContentLength;
        await using var input = await response.Content.ReadAsStreamAsync(cancellationToken);
        await using (var output = new FileStream(
            updatePath, FileMode.Create, FileAccess.Write, FileShare.None,
            81920, FileOptions.Asynchronous | FileOptions.SequentialScan))
        {
            var buffer = new byte[81920];
            long received = 0;
            int read;
            while ((read = await input.ReadAsync(buffer, cancellationToken)) > 0)
            {
                await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                received += read;
                if (totalBytes is > 0)
                    progress?.Report((double)received / totalBytes.Value);
            }
        }

        await using var file = File.OpenRead(updatePath);
        var actualHash = Convert.ToHexString(await SHA256.HashDataAsync(file, cancellationToken));
        if (!actualHash.Equals(update.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(updatePath);
            throw new InvalidDataException("Update SHA-256 verification failed. The update was cancelled.");
        }

        progress?.Report(1);
        return updatePath;
    }

    public void StartSelfUpdateAndExit(string updatePath)
    {
        if (!File.Exists(updatePath))
            throw new FileNotFoundException("The downloaded update file could not be found.", updatePath);

        var targetPath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(targetPath) ||
            !string.Equals(Path.GetFileName(targetPath), "FFXIVLauncherEnhancer.exe", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Unable to safely determine the current Enhancer executable path.");

        var processId = Environment.ProcessId;
        var scriptPath = Path.Combine(Path.GetDirectoryName(updatePath)!, "apply-update.ps1");
        var script = """
param(
    [Parameter(Mandatory=$true)][int]$ProcessId,
    [Parameter(Mandatory=$true)][string]$SourcePath,
    [Parameter(Mandatory=$true)][string]$TargetPath
)
$ErrorActionPreference = 'Stop'
try {
    Wait-Process -Id $ProcessId -ErrorAction SilentlyContinue
    $replacement = "$TargetPath.new"
    Copy-Item -LiteralPath $SourcePath -Destination $replacement -Force
    Move-Item -LiteralPath $replacement -Destination $TargetPath -Force
    Start-Process -FilePath $TargetPath
    Start-Sleep -Seconds 3
    Remove-Item -LiteralPath $SourcePath -Force -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $PSCommandPath -Force -ErrorAction SilentlyContinue
} catch {
    Add-Content -LiteralPath (Join-Path $env:TEMP 'FFXIVLauncherEnhancer-update.log') -Value $_
}
""";
        File.WriteAllText(scriptPath, script, System.Text.Encoding.UTF8);

        var startInfo = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\" -ProcessId {processId} -SourcePath \"{updatePath}\" -TargetPath \"{targetPath}\"",
            UseShellExecute = false,
            CreateNoWindow = true
        };

        var updater = Process.Start(startInfo);
        if (updater is null)
            throw new InvalidOperationException("Windows could not start the automatic updater.");

        updater.Dispose();
        System.Windows.Application.Current.Shutdown();
    }

    public async Task<UpdateCheckResult> CheckForLatestBetaReleaseAsync(
        CancellationToken cancellationToken = default)
    {
        using var response = await Http.GetAsync(BetaReleaseApi, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        var releases = await JsonSerializer.DeserializeAsync<List<GitHubRelease>>(
            stream, cancellationToken: cancellationToken);
        var release = releases?
            .Where(item => item.Prerelease &&
                item.TagName?.StartsWith("beta-", StringComparison.OrdinalIgnoreCase) == true)
            .OrderByDescending(item => item.PublishedAt ?? item.CreatedAt)
            .FirstOrDefault();

        if (release is null || string.IsNullOrWhiteSpace(release.TagName))
            throw new InvalidDataException("No usable Beta release was found on GitHub.");

        var versionText = release.TagName["beta-".Length..];
        if (!Version.TryParse(versionText, out var latestVersion))
            throw new InvalidDataException($"Unable to identify Beta version number: {release.TagName}");

        if (latestVersion <= CurrentVersion)
        {
            return new UpdateCheckResult(
                false, CurrentVersion, latestVersion, release.HtmlUrl, null, null, release.Body);
        }

        var asset = release.Assets?.FirstOrDefault(item =>
            string.Equals(item.Name, BetaInstallerAssetName, StringComparison.OrdinalIgnoreCase));
        if (asset is null || string.IsNullOrWhiteSpace(asset.BrowserDownloadUrl))
            throw new InvalidDataException("The latest Beta release does not include a usable Windows installer.");

        var expectedHash = asset.Digest;
        if (string.IsNullOrWhiteSpace(expectedHash) ||
            !expectedHash.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The Beta installer is missing its SHA-256 checksum. Installation was cancelled for security.");

        return new UpdateCheckResult(
            true,
            CurrentVersion,
            latestVersion,
            release.HtmlUrl,
            asset.BrowserDownloadUrl,
            expectedHash["sha256:".Length..],
            release.Body);
    }

    public async Task<string> DownloadAndVerifyBetaInstallerAsync(
        UpdateCheckResult update,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!update.HasUpdate ||
            string.IsNullOrWhiteSpace(update.UpdateUrl) ||
            string.IsNullOrWhiteSpace(update.Sha256))
            throw new InvalidOperationException("No valid Beta installer is available to download.");

        var tempDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SIF Shifts", "FFXIVLauncherEnhancer", "Updates", "Beta");
        Directory.CreateDirectory(tempDirectory);
        var installerPath = Path.Combine(
            tempDirectory, $"FFXIVLauncherEnhancer-Beta-Setup-{update.LatestVersion}.exe");

        using var response = await Http.GetAsync(
            update.UpdateUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();

        var totalBytes = response.Content.Headers.ContentLength;
        await using var input = await response.Content.ReadAsStreamAsync(cancellationToken);
        await using (var output = new FileStream(
            installerPath, FileMode.Create, FileAccess.Write, FileShare.None,
            81920, FileOptions.Asynchronous | FileOptions.SequentialScan))
        {
            var buffer = new byte[81920];
            long received = 0;
            int read;
            while ((read = await input.ReadAsync(buffer, cancellationToken)) > 0)
            {
                await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                received += read;
                if (totalBytes is > 0)
                    progress?.Report((double)received / totalBytes.Value);
            }
        }

        await using var file = File.OpenRead(installerPath);
        var actualHash = Convert.ToHexString(await SHA256.HashDataAsync(file, cancellationToken));
        if (!actualHash.Equals(update.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(installerPath);
            throw new InvalidDataException("Beta installer SHA-256 verification failed. Installation was cancelled.");
        }

        progress?.Report(1);
        return installerPath;
    }

    public void StartBetaInstallerAndExit(string installerPath)
    {
        if (!File.Exists(installerPath))
            throw new FileNotFoundException("The Beta installer could not be found.", installerPath);

        var process = Process.Start(new ProcessStartInfo
        {
            FileName = installerPath,
            Arguments = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS /RESTARTAPPLICATIONS",
            UseShellExecute = true
        });
        if (process is null)
            throw new InvalidOperationException("Windows could not start the Beta installer.");

        process.Dispose();
        System.Windows.Application.Current.Shutdown();
    }

#if !BETA_BUILD
    public async Task<string> DownloadAndVerifyInstallerAsync(
        UpdateCheckResult update,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!update.HasUpdate || string.IsNullOrWhiteSpace(update.UpdateUrl) ||
            string.IsNullOrWhiteSpace(update.Sha256))
            throw new InvalidOperationException("No valid update is available to download.");

        var tempDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SIF Shifts", "FFXIVLauncherEnhancer", "Updates");
        Directory.CreateDirectory(tempDirectory);
        var installerPath = Path.Combine(tempDirectory, $"FFXIVLauncherEnhancer-Setup-{update.LatestVersion}.exe");

        using var response = await Http.GetAsync(update.UpdateUrl,
            HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        var totalBytes = response.Content.Headers.ContentLength;
        await using var input = await response.Content.ReadAsStreamAsync(cancellationToken);
        await using (var output = new FileStream(installerPath, FileMode.Create, FileAccess.Write, FileShare.None,
            81920, FileOptions.Asynchronous | FileOptions.SequentialScan))
        {
            var buffer = new byte[81920];
            long received = 0;
            int read;
            while ((read = await input.ReadAsync(buffer, cancellationToken)) > 0)
            {
                await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                received += read;
                if (totalBytes is > 0) progress?.Report((double)received / totalBytes.Value);
            }
        }

        await using var file = File.OpenRead(installerPath);
        var actualHash = Convert.ToHexString(await SHA256.HashDataAsync(file, cancellationToken));
        if (!actualHash.Equals(update.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(installerPath);
            throw new InvalidDataException("Installer SHA-256 verification failed. The update was cancelled.");
        }
        progress?.Report(1);
        return installerPath;
    }

    public void StartInstallerAndExit(string installerPath)
    {
        if (!File.Exists(installerPath))
            throw new FileNotFoundException("The downloaded update installer could not be found.", installerPath);
        var process = Process.Start(new ProcessStartInfo
        {
            FileName = installerPath,
            Arguments = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS /RESTARTAPPLICATIONS",
            UseShellExecute = true
        });
        if (process is null) throw new InvalidOperationException("Windows could not start the update installer.");
        process.Dispose();
        System.Windows.Application.Current.Shutdown();
    }
#endif

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.UserAgent.Add(
            new ProductInfoHeaderValue("FFXIVLauncherEnhancer", "0.1"));
        client.DefaultRequestHeaders.Accept.Add(
            new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    private sealed class GitHubRelease
    {
        [JsonPropertyName("tag_name")]
        public string? TagName { get; set; }

        [JsonPropertyName("html_url")]
        public string? HtmlUrl { get; set; }

        [JsonPropertyName("assets")]
        public List<GitHubReleaseAsset>? Assets { get; set; }

        [JsonPropertyName("body")]
        public string? Body { get; set; }

        [JsonPropertyName("prerelease")]
        public bool Prerelease { get; set; }

        [JsonPropertyName("published_at")]
        public DateTimeOffset? PublishedAt { get; set; }

        [JsonPropertyName("created_at")]
        public DateTimeOffset? CreatedAt { get; set; }
    }

    private sealed class GitHubReleaseAsset
    {
        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("browser_download_url")]
        public string? BrowserDownloadUrl { get; set; }

        [JsonPropertyName("digest")]
        public string? Digest { get; set; }
    }
}

public sealed record UpdateCheckResult(
    bool HasUpdate,
    Version CurrentVersion,
    Version LatestVersion,
    string? ReleaseUrl,
    string? UpdateUrl,
    string? Sha256,
    string? ReleaseNotes);
