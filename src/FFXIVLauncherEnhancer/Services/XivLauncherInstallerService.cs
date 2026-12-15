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
            throw new InvalidDataException("GitHub returned a draft release, which cannot be installed.");

        if (root.TryGetProperty("prerelease", out var prerelease) && prerelease.GetBoolean())
            throw new InvalidDataException("GitHub returned a prerelease. Installation was rejected.");

        var version = root.TryGetProperty("tag_name", out var tag)
            ? tag.GetString()
            : null;
        var releasePage = root.TryGetProperty("html_url", out var html)
            ? html.GetString()
            : null;

        if (string.IsNullOrWhiteSpace(version) || string.IsNullOrWhiteSpace(releasePage))
            throw new InvalidDataException("The GitHub release is missing its version or official page URL.");

        if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("The GitHub release does not include an installer asset list.");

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
            throw new FileNotFoundException("XIVLauncher-win-Setup.exe was not found in the latest official release.");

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
            throw new InvalidDataException("The installer URL is not from an official XIVLauncher GitHub release. Download rejected.");
        }

        if (string.IsNullOrWhiteSpace(digest) ||
            !digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(
                "GitHub did not provide an installer SHA-256 checksum. Installation was stopped to prevent running an unverified installer.");
        }

        var sha256 = digest["sha256:".Length..].Trim();
        if (sha256.Length != 64 || !sha256.All(Uri.IsHexDigit))
            throw new InvalidDataException("The SHA-256 checksum provided by GitHub is invalid.");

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
                        $"Downloaded file size mismatch. Expected {release.InstallerSize:N0} bytes; received {downloaded:N0} bytes。");
            }

            await using var verifyStream = File.OpenRead(partialPath);
            var actualHash = Convert.ToHexString(await SHA256.HashDataAsync(
                verifyStream, cancellationToken));

            if (!CryptographicOperations.FixedTimeEquals(
                    Convert.FromHexString(actualHash),
                    Convert.FromHexString(release.Sha256)))
            {
                throw new CryptographicException(
                    "Installer SHA-256 verification failed. The file may be incomplete or tampered with. Execution was rejected.");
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
            throw new FileNotFoundException("The downloaded XIVLauncher installer does not exist.", installerPath);

        var startInfo = new ProcessStartInfo
        {
            FileName = installerPath,
            UseShellExecute = true,
            WorkingDirectory = Path.GetDirectoryName(installerPath) ?? Environment.CurrentDirectory
        };

        return Process.Start(startInfo)
            ?? throw new InvalidOperationException("Windows could not start the XIVLauncher installer.");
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
