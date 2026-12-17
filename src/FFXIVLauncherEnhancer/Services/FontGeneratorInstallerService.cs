using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;

namespace FFXIVLauncherEnhancer.Services;

/// <summary>
/// Downloads the official standalone FFXIV-FontChanger generator and verifies
/// the exact upstream release asset digest before extracting or running it.
/// </summary>
public sealed class FontGeneratorInstallerService
{
    public const string Version = "0.0.0.13";
    public const string ReleasePageUrl = "https://github.com/Soreepeong/FFXIV-FontChanger/releases/tag/0.0.0.13";

    private const string DownloadUrl =
        "https://github.com/Soreepeong/FFXIV-FontChanger/releases/download/0.0.0.13/XivRes.FontGenerator64.zip";
    private const string ExpectedSha256 =
        "a0c1cd0427c32e8f6bd7848182b7a7111ed8ec184ef76e386ca340509568169b";
    private const long MaximumDownloadBytes = 64L * 1024 * 1024;
    private const long MaximumExpandedBytes = 256L * 1024 * 1024;
    private const int MaximumArchiveEntries = 2_000;

    private static readonly HttpClient HttpClient = new()
    {
        Timeout = TimeSpan.FromMinutes(2)
    };

    private readonly string _installDirectory;

    public FontGeneratorInstallerService(string? installDirectory = null)
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var defaultDirectory = Path.Combine(
            localAppData, "SIF Shifts", "FFXIVLauncherEnhancer", "Tools", "FontChanger-" + Version);

        _installDirectory = Path.GetFullPath(
            string.IsNullOrWhiteSpace(installDirectory) ? defaultDirectory : installDirectory);
    }

    public string InstallDirectory => _installDirectory;

    public string? FindExecutable()
    {
        if (!Directory.Exists(_installDirectory))
            return null;

        return Directory.EnumerateFiles(_installDirectory, "FontChanger.FontEditor*.exe", SearchOption.AllDirectories)
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
    }

    public async Task<string> EnsureInstalledAsync(
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var existing = FindExecutable();
        if (existing is not null)
            return existing;

        var parentDirectory = Path.GetDirectoryName(_installDirectory)
            ?? throw new InvalidOperationException("The font generator installation directory is unavailable.");
        Directory.CreateDirectory(parentDirectory);

        var downloadPath = Path.Combine(parentDirectory, "FontChanger-" + Guid.NewGuid().ToString("N") + ".zip");
        var stagingDirectory = Path.Combine(parentDirectory, "FontChanger-staging-" + Guid.NewGuid().ToString("N"));

        try
        {
            using (var response = await HttpClient.GetAsync(
                DownloadUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken))
            {
                response.EnsureSuccessStatusCode();

                if (response.Content.Headers.ContentLength is long length &&
                    (length <= 0 || length > MaximumDownloadBytes))
                    throw new InvalidDataException("The official font generator archive has an unexpected size.");

                await using var input = await response.Content.ReadAsStreamAsync(cancellationToken);
                await using var output = new FileStream(
                    downloadPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);

                var buffer = new byte[81920];
                long totalBytes = 0;
                while (true)
                {
                    var read = await input.ReadAsync(buffer, cancellationToken);
                    if (read == 0)
                        break;

                    totalBytes += read;
                    if (totalBytes > MaximumDownloadBytes)
                        throw new InvalidDataException("The font generator download exceeded the 64 MB safety limit.");

                    await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    if (response.Content.Headers.ContentLength is long expectedLength && expectedLength > 0)
                        progress?.Report(Math.Clamp((double)totalBytes / expectedLength, 0, 1));
                }
            }

            var actualHash = await ComputeSha256Async(downloadPath, cancellationToken);
            if (!CryptographicOperations.FixedTimeEquals(
                Convert.FromHexString(actualHash),
                Convert.FromHexString(ExpectedSha256)))
                throw new InvalidDataException("The font generator SHA-256 did not match the official GitHub release.");

            Directory.CreateDirectory(stagingDirectory);
            ExtractArchiveSafely(downloadPath, stagingDirectory);

            var executable = Directory
                .EnumerateFiles(stagingDirectory, "FontChanger.FontEditor*.exe", SearchOption.AllDirectories)
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();

            if (executable is null)
                throw new InvalidDataException("The verified archive did not contain the expected x64 font editor.");

            if (Directory.Exists(_installDirectory))
                Directory.Delete(_installDirectory, recursive: true);

            Directory.Move(stagingDirectory, _installDirectory);
            progress?.Report(1);

            return FindExecutable()
                ?? throw new InvalidDataException("The font editor was not present after installation.");
        }
        finally
        {
            TryDeleteFile(downloadPath);
            TryDeleteDirectory(stagingDirectory);
        }
    }

    private static async Task<string> ComputeSha256Async(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(
            path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken);
        return Convert.ToHexStringLower(hash);
    }

    private static void ExtractArchiveSafely(string archivePath, string stagingDirectory)
    {
        using var archive = ZipFile.OpenRead(archivePath);
        if (archive.Entries.Count == 0 || archive.Entries.Count > MaximumArchiveEntries)
            throw new InvalidDataException("The font generator archive contains an invalid number of entries.");

        long expandedBytes = 0;
        var root = Path.GetFullPath(stagingDirectory);
        var rootPrefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;

        foreach (var entry in archive.Entries)
        {
            expandedBytes = checked(expandedBytes + entry.Length);
            if (expandedBytes > MaximumExpandedBytes)
                throw new InvalidDataException("The extracted font generator exceeds the 256 MB safety limit.");

            var unixFileType = (entry.ExternalAttributes >> 16) & 0xF000;
            if (unixFileType == 0xA000)
                throw new InvalidDataException("The font generator archive contains a symbolic link.");

            var destinationPath = Path.GetFullPath(Path.Combine(root, entry.FullName));
            var isRoot = string.Equals(destinationPath, root, StringComparison.OrdinalIgnoreCase);
            if (!isRoot && !destinationPath.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The font generator archive contains an unsafe path.");

            if (string.IsNullOrEmpty(entry.Name))
            {
                Directory.CreateDirectory(destinationPath);
                continue;
            }

            var parent = Path.GetDirectoryName(destinationPath)
                ?? throw new InvalidDataException("The font generator archive contains an invalid path.");
            Directory.CreateDirectory(parent);
            entry.ExtractToFile(destinationPath, overwrite: false);
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // Temporary archive cleanup is best effort.
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch
        {
            // Temporary extraction cleanup is best effort.
        }
    }
}
