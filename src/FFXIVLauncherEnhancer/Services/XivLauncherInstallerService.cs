using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace FFXIVLauncherEnhancer.Services;

public sealed record XivLauncherInstallerRelease(
    string Version,
    string ReleasePageUrl,
    string InstallerUrl,
    long InstallerSize,
    string Sha256);

/// <summary>
/// Retrieves the official stable Windows installer from goatcorp's GitHub Releases,
/// verifies it against GitHub's published SHA-256 digest, and starts the visible setup UI.
/// </summary>
public sealed class XivLauncherInstallerService
{
    private const string LatestReleaseApi =
        "https://api.github.com/repos/goatcorp/FFXIVQuickLauncher/releases/latest";
    private const string OfficialRepositoryPrefix =
        "https://github.com/goatcorp/FFXIVQuickLauncher/releases/download/";

    private static readonly HttpClient Http = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient
        {
            Timeout = TimeSpan.FromMinutes(10)
        };
        client.DefaultRequestHeaders.UserAgent.Add(
            new ProductInfoHeaderValue("FFXIVLauncherEnhancer", "0.1.17"));
        client.DefaultRequestHeaders.Accept.Add(
            new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    public async Task<XivLauncherInstallerRelease> GetLatestStableInstallerAsync(
        CancellationToken cancellationToken = default)
    {
        using var response = await Http.GetAsync(
            LatestReleaseApi, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var root = document.RootElement;

        if (root.TryGetProperty("draft", out var draft) && draft.GetBoolean())
            throw new InvalidDataException("GitHub 回傳的版本是草稿，不能用來安裝。");

        if (root.TryGetProperty("prerelease", out var prerelease) && prerelease.GetBoolean())
            throw new InvalidDataException("GitHub 回傳的是預覽版本，已拒絕安裝。");

        var version = root.TryGetProperty("tag_name", out var tag)
            ? tag.GetString()
            : null;
        var releasePage = root.TryGetProperty("html_url", out var html)
            ? html.GetString()
            : null;

        if (string.IsNullOrWhiteSpace(version) || string.IsNullOrWhiteSpace(releasePage))
            throw new InvalidDataException("GitHub Release 缺少版本或官方頁面網址。");

        if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("GitHub Release 沒有提供安裝檔清單。");

        JsonElement installer = default;
        foreach (var asset in assets.EnumerateArray())
        {
            var name = asset.TryGetProperty("name", out var assetName)
                ? assetName.GetString()
                : null;

            if (string.Equals(name, "XIVLauncher-win-Setup.exe", StringComparison.OrdinalIgnoreCase))
            {
                installer = asset;
                break;
            }
        }

        if (installer.ValueKind == JsonValueKind.Undefined)
            throw new FileNotFoundException("官方最新 Release 找不到 XIVLauncher-win-Setup.exe。");

        var downloadUrl = installer.GetProperty("browser_download_url").GetString();
        var digest = installer.TryGetProperty("digest", out var digestElement)
            ? digestElement.GetString()
            : null;
        var size = installer.TryGetProperty("size", out var sizeElement)
            ? sizeElement.GetInt64()
            : 0;

        if (!Uri.TryCreate(downloadUrl, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps ||
            !uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) ||
            !uri.AbsoluteUri.StartsWith(OfficialRepositoryPrefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("安裝檔網址不是 XIVLauncher 官方 GitHub Release，已拒絕下載。");
        }

        if (string.IsNullOrWhiteSpace(digest) ||
            !digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(
                "GitHub 沒有提供安裝檔 SHA-256 校驗值。為了避免執行未驗證的安裝檔，已停止安裝。");
        }

        var sha256 = digest["sha256:".Length..].Trim();
        if (sha256.Length != 64 || !sha256.All(Uri.IsHexDigit))
            throw new InvalidDataException("GitHub 提供的 SHA-256 格式無效。");

        return new XivLauncherInstallerRelease(
            version,
            releasePage,
            uri.AbsoluteUri,
            size,
            sha256.ToUpperInvariant());
    }

    public async Task<string> DownloadAndVerifyAsync(
        XivLauncherInstallerRelease release,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var directory = Path.Combine(
            Path.GetTempPath(), "SIF Shifts", "XIVLauncherInstaller");
        Directory.CreateDirectory(directory);

        var finalPath = Path.Combine(directory, $"XIVLauncher-win-Setup-{Guid.NewGuid():N}.exe");
        var partialPath = finalPath + ".download";

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, release.InstallerUrl);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/octet-stream"));

            using var response = await Http.SendAsync(
                request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();

            var totalBytes = release.InstallerSize > 0
                ? release.InstallerSize
                : response.Content.Headers.ContentLength.GetValueOrDefault();

            await using (var input = await response.Content.ReadAsStreamAsync(cancellationToken))
            await using (var output = new FileStream(
                partialPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                bufferSize: 1024 * 128, useAsync: true))
            {
                var buffer = new byte[1024 * 128];
                long downloaded = 0;
                int read;
                while ((read = await input.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    downloaded += read;

                    if (totalBytes > 0)
                        progress?.Report(Math.Clamp((double)downloaded / totalBytes, 0, 1));
                }

                await output.FlushAsync(cancellationToken);

                if (release.InstallerSize > 0 && downloaded != release.InstallerSize)
                    throw new InvalidDataException(
                        $"下載大小不符。預期 {release.InstallerSize:N0} bytes，實際 {downloaded:N0} bytes。");
            }

            await using var verifyStream = File.OpenRead(partialPath);
            var actualHash = Convert.ToHexString(await SHA256.HashDataAsync(
                verifyStream, cancellationToken));

            if (!CryptographicOperations.FixedTimeEquals(
                    Convert.FromHexString(actualHash),
                    Convert.FromHexString(release.Sha256)))
            {
                throw new CryptographicException(
                    "安裝檔 SHA-256 驗證失敗。檔案可能不完整或已遭竄改，已拒絕執行。");
            }

            File.Move(partialPath, finalPath, overwrite: false);
            progress?.Report(1);
            return finalPath;
        }
        catch
        {
            TryDelete(partialPath);
            TryDelete(finalPath);
            throw;
        }
    }

    public Process StartVisibleInstaller(string installerPath)
    {
        if (!File.Exists(installerPath))
            throw new FileNotFoundException("已下載的 XIVLauncher 安裝檔不存在。", installerPath);

        var startInfo = new ProcessStartInfo
        {
            FileName = installerPath,
            UseShellExecute = true,
            WorkingDirectory = Path.GetDirectoryName(installerPath) ?? Environment.CurrentDirectory
        };

        return Process.Start(startInfo)
            ?? throw new InvalidOperationException("Windows 無法啟動 XIVLauncher 安裝程式。");
    }

    public static string FormatSize(long bytes)
    {
        return bytes >= 1024L * 1024 * 1024
            ? $"{bytes / (1024d * 1024 * 1024):0.0} GB"
            : $"{bytes / (1024d * 1024):0.0} MB";
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // A temporary installer file can be removed at the next cleanup.
        }
    }
}
