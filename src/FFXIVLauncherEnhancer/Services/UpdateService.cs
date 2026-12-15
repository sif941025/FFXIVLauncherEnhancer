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
    private const string InstallerAssetName = "FFXIVLauncherEnhancer-Beta-Setup-win-x64.exe";
#else
    private const string LatestReleaseApi =
        "https://api.github.com/repos/sif941025/FFXIVLauncherEnhancer/releases/latest";
    private const string InstallerAssetName = "FFXIVLauncherEnhancer-Setup-win-x64.exe";
#endif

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
            throw new InvalidDataException("GitHub 沒有回傳有效的版本資訊。");

#if BETA_BUILD
        var versionText = release.TagName["beta-".Length..];
#else
        var versionText = release.TagName.Trim().TrimStart('v', 'V');
#endif
        if (!Version.TryParse(versionText, out var latestVersion))
            throw new InvalidDataException($"無法識別版本號：{release.TagName}");

        if (latestVersion <= CurrentVersion)
            return new UpdateCheckResult(false, CurrentVersion, latestVersion, release.HtmlUrl, null, null);

        var installer = release.Assets?.FirstOrDefault(asset =>
            string.Equals(asset.Name, InstallerAssetName, StringComparison.OrdinalIgnoreCase));

        if (installer is null || string.IsNullOrWhiteSpace(installer.BrowserDownloadUrl))
            throw new InvalidDataException("最新版本沒有附上 Windows 安裝檔。");

        var expectedHash = installer.Digest;
        if (string.IsNullOrWhiteSpace(expectedHash) ||
            !expectedHash.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("發布檔缺少 SHA-256 摘要，為安全起見不會安裝。");

        return new UpdateCheckResult(
            true, CurrentVersion, latestVersion, release.HtmlUrl,
            installer.BrowserDownloadUrl, expectedHash["sha256:".Length..]);
    }

    public async Task<string> DownloadAndVerifyInstallerAsync(
        UpdateCheckResult update,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!update.HasUpdate ||
            string.IsNullOrWhiteSpace(update.InstallerUrl) ||
            string.IsNullOrWhiteSpace(update.Sha256))
            throw new InvalidOperationException("沒有可下載的有效更新。");

        var tempDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
#if BETA_BUILD
            "SIF Shifts", "FFXIVLauncherEnhancer-Beta", "Updates");
#else
            "SIF Shifts", "FFXIVLauncherEnhancer", "Updates");
#endif
        Directory.CreateDirectory(tempDirectory);

        var installerPath = Path.Combine(
            tempDirectory, $"FFXIVLauncherEnhancer-{(AppBuildChannel.IsBeta ? "Beta-" : "")}Setup-{update.LatestVersion}.exe");

        using var response = await Http.GetAsync(
            update.InstallerUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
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
            throw new InvalidDataException("安裝檔 SHA-256 驗證失敗，已取消更新。");
        }

        progress?.Report(1);
        return installerPath;
    }

    public void StartInstallerAndExit(string installerPath)
    {
        if (!File.Exists(installerPath))
            throw new FileNotFoundException("找不到下載的更新安裝檔。", installerPath);

        var startInfo = new ProcessStartInfo
        {
            FileName = installerPath,
            Arguments = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS /RESTARTAPPLICATIONS",
            UseShellExecute = true
        };

        var installerProcess = Process.Start(startInfo);
        if (installerProcess is null)
            throw new InvalidOperationException("Windows 無法啟動更新安裝程式。");

        installerProcess.Dispose();

        // Give Windows a moment to start the installer before releasing our own files.
        System.Windows.Application.Current.Shutdown();
    }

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
    string? InstallerUrl,
    string? Sha256);
