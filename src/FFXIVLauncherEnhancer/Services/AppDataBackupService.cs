using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace FFXIVLauncherEnhancer.Services;

/// <summary>
/// Creates a verified snapshot of Stable Enhancer-owned data before a Beta install
/// and restores that exact snapshot when leaving the Beta channel.
/// XIVLauncher's own account files and credentials are deliberately outside scope.
/// </summary>
public sealed class AppDataBackupService
{
    private const int CurrentFormatVersion = 1;
    private const string ManifestEntryName = "backup-manifest.json";

    private static readonly HashSet<string> ExcludedDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        "Updates",
        "Logs",
        "Crashes"
    };

    private readonly string _stableRoamingDirectory;
    private readonly string _stableLocalDirectory;
    private readonly string _backupDirectory;

    public string BackupArchivePath => Path.Combine(_backupDirectory, "stable-before-beta.zip");

    public AppDataBackupService(
        string? roamingBasePath = null,
        string? localBasePath = null,
        string? backupDirectory = null)
    {
        var roamingBase = roamingBasePath ??
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var localBase = localBasePath ??
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        _stableRoamingDirectory = Path.GetFullPath(
            Path.Combine(roamingBase, "SIF Shifts", "FFXIVLauncherEnhancer"));
        _stableLocalDirectory = Path.GetFullPath(
            Path.Combine(localBase, "SIF Shifts", "FFXIVLauncherEnhancer"));
        _backupDirectory = Path.GetFullPath(backupDirectory ??
            Path.Combine(localBase, "SIF Shifts", "FFXIVLauncherEnhancer-Rollback"));
    }

    public bool HasValidBackup => GetBackupInfo() is not null;

    public AppDataBackupInfo? GetBackupInfo()
    {
        if (!File.Exists(BackupArchivePath))
            return null;

        try
        {
            var manifest = ReadAndVerifyBackup(BackupArchivePath);
            return new AppDataBackupInfo(
                manifest.SourceVersion,
                manifest.CreatedUtc,
                manifest.Files.Count,
                new FileInfo(BackupArchivePath).Length);
        }
        catch
        {
            return null;
        }
    }

    public AppDataBackupInfo CreateBackup(string sourceVersion)
    {
        if (string.IsNullOrWhiteSpace(sourceVersion))
            throw new ArgumentException("The current Stable version must be specified.", nameof(sourceVersion));

        Directory.CreateDirectory(_backupDirectory);
        var temporaryArchive = BackupArchivePath + "." + Guid.NewGuid().ToString("N") + ".tmp";

        try
        {
            var manifest = new BackupManifest
            {
                FormatVersion = CurrentFormatVersion,
                SourceVersion = sourceVersion,
                CreatedUtc = DateTimeOffset.UtcNow,
                Files = []
            };

            using (var archiveStream = new FileStream(
                temporaryArchive, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            using (var archive = new ZipArchive(archiveStream, ZipArchiveMode.Create, leaveOpen: false))
            {
                AddDirectoryToArchive(archive, "Roaming", _stableRoamingDirectory, manifest.Files);
                AddDirectoryToArchive(archive, "Local", _stableLocalDirectory, manifest.Files);

                var manifestEntry = archive.CreateEntry(ManifestEntryName, CompressionLevel.Optimal);
                using var manifestStream = manifestEntry.Open();
                JsonSerializer.Serialize(manifestStream, manifest, JsonOptions);
            }

            // Re-open and verify every archived file before replacing the last known-good backup.
            var verified = ReadAndVerifyBackup(temporaryArchive);
            File.Move(temporaryArchive, BackupArchivePath, overwrite: true);

            return new AppDataBackupInfo(
                verified.SourceVersion,
                verified.CreatedUtc,
                verified.Files.Count,
                new FileInfo(BackupArchivePath).Length);
        }
        finally
        {
            TryDeleteFile(temporaryArchive);
        }
    }

    public void RestoreStableData()
    {
        if (!File.Exists(BackupArchivePath))
            throw new FileNotFoundException("The backup required to return to Stable could not be found.", BackupArchivePath);

        // Validate the entire archive before touching either Stable data directory.
        var manifest = ReadAndVerifyBackup(BackupArchivePath);
        var token = Guid.NewGuid().ToString("N");
        var roamingStage = _stableRoamingDirectory + ".restore-stage-" + token;
        var localStage = _stableLocalDirectory + ".restore-stage-" + token;
        var swaps = new List<DirectorySwap>();

        try
        {
            Directory.CreateDirectory(roamingStage);
            Directory.CreateDirectory(localStage);

            using (var archiveStream = File.OpenRead(BackupArchivePath))
            using (var archive = new ZipArchive(archiveStream, ZipArchiveMode.Read, leaveOpen: false))
            {
                foreach (var file in manifest.Files)
                {
                    var rootName = file.Path.StartsWith("Roaming/", StringComparison.Ordinal)
                        ? "Roaming"
                        : "Local";
                    var relativePath = file.Path[(rootName.Length + 1)..];
                    var stageRoot = rootName == "Roaming" ? roamingStage : localStage;
                    var destination = GetSafeDestination(stageRoot, relativePath);

                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    var entry = archive.GetEntry(file.Path)
                        ?? throw new InvalidDataException($"The backup is missing a file: {file.Path}");

                    using var source = entry.Open();
                    using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    var buffer = new byte[81920];
                    long copied = 0;
                    int read;
                    while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        output.Write(buffer, 0, read);
                        hash.AppendData(buffer, 0, read);
                        copied += read;
                    }

                    var digest = Convert.ToHexString(hash.GetHashAndReset());
                    if (copied != file.Length ||
                        !digest.Equals(file.Sha256, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidDataException($"Backup file verification failed: {file.Path}");
                    }
                }
            }

            // A rollback returns the Stable settings to Stable mode even if the
            // pre-switch snapshot was captured after the Beta checkbox was enabled.
            ResetStableBetaPreference(Path.Combine(roamingStage, "settings.json"));

            SwapDirectory(_stableRoamingDirectory, roamingStage, token, swaps);
            SwapDirectory(_stableLocalDirectory, localStage, token, swaps);

            // The rollback archive is intentionally retained. It is replaced by a fresh
            // snapshot the next time Stable enables Beta, not deleted during recovery.
            foreach (var swap in swaps)
                TryDeleteDirectory(swap.PreviousDirectory);
        }
        catch
        {
            // If the second directory replacement fails, put every already-swapped
            // Stable directory back exactly where it was before the rollback attempt.
            for (var i = swaps.Count - 1; i >= 0; i--)
            {
                var swap = swaps[i];
                TryDeleteDirectory(swap.TargetDirectory);
                if (Directory.Exists(swap.PreviousDirectory))
                {
                    try { Directory.Move(swap.PreviousDirectory, swap.TargetDirectory); }
                    catch { /* Keep the old directory on disk for manual recovery. */ }
                }
            }

            throw;
        }
        finally
        {
            TryDeleteDirectory(roamingStage);
            TryDeleteDirectory(localStage);
        }
    }

    private static void AddDirectoryToArchive(
        ZipArchive archive,
        string rootName,
        string sourceRoot,
        List<BackupFileEntry> manifestFiles)
    {
        if (!Directory.Exists(sourceRoot))
            return;

        foreach (var filePath in EnumerateFiles(sourceRoot))
        {
            var relative = Path.GetRelativePath(sourceRoot, filePath)
                .Replace(Path.DirectorySeparatorChar, '/')
                .Replace(Path.AltDirectorySeparatorChar, '/');
            var entryName = rootName + "/" + relative;
            var entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);

            using var source = new FileStream(
                filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
                81920, FileOptions.SequentialScan);
            using var destination = entry.Open();
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

            var buffer = new byte[81920];
            long length = 0;
            int read;
            while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
            {
                destination.Write(buffer, 0, read);
                hash.AppendData(buffer, 0, read);
                length += read;
            }

            manifestFiles.Add(new BackupFileEntry
            {
                Path = entryName,
                Length = length,
                Sha256 = Convert.ToHexString(hash.GetHashAndReset())
            });
        }
    }

    private static IEnumerable<string> EnumerateFiles(string root)
    {
        var pending = new Stack<string>();
        pending.Push(root);

        while (pending.Count > 0)
        {
            var current = pending.Pop();

            foreach (var file in Directory.EnumerateFiles(current))
            {
                FileAttributes attributes;
                try { attributes = File.GetAttributes(file); }
                catch { continue; }

                if (!attributes.HasFlag(FileAttributes.ReparsePoint))
                    yield return file;
            }

            foreach (var directory in Directory.EnumerateDirectories(current))
            {
                var name = Path.GetFileName(directory);
                FileAttributes attributes;
                try { attributes = File.GetAttributes(directory); }
                catch { continue; }

                if (ExcludedDirectories.Contains(name) ||
                    attributes.HasFlag(FileAttributes.ReparsePoint))
                    continue;

                pending.Push(directory);
            }
        }
    }

    private static BackupManifest ReadAndVerifyBackup(string archivePath)
    {
        using var archiveStream = File.OpenRead(archivePath);
        using var archive = new ZipArchive(archiveStream, ZipArchiveMode.Read, leaveOpen: false);

        var manifestEntry = archive.GetEntry(ManifestEntryName)
            ?? throw new InvalidDataException("The backup index is missing. Restore cannot continue safely.");

        BackupManifest? manifest;
        using (var stream = manifestEntry.Open())
            manifest = JsonSerializer.Deserialize<BackupManifest>(stream, JsonOptions);

        if (manifest is null ||
            manifest.FormatVersion != CurrentFormatVersion ||
            string.IsNullOrWhiteSpace(manifest.SourceVersion) ||
            manifest.Files is null ||
            manifest.Files.Count > 50000)
        {
            throw new InvalidDataException("The backup format is unsupported or the index is invalid.");
        }

        var listedEntries = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in manifest.Files)
        {
            ValidateArchivePath(file.Path);
            if (!listedEntries.Add(file.Path))
                throw new InvalidDataException("The backup index contains duplicate files.");

            var entry = archive.GetEntry(file.Path)
                ?? throw new InvalidDataException($"The backup is missing a file: {file.Path}");
            if (entry.Length != file.Length)
                throw new InvalidDataException($"Backup file size mismatch: {file.Path}");

            using var entryStream = entry.Open();
            var digest = Convert.ToHexString(SHA256.HashData(entryStream));
            if (!digest.Equals(file.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Backup file hash mismatch: {file.Path}");
        }

        foreach (var entry in archive.Entries)
        {
            if (entry.FullName == ManifestEntryName)
                continue;
            if (!listedEntries.Contains(entry.FullName))
                throw new InvalidDataException("The backup contains additional content not listed in the index.");
        }

        return manifest;
    }

    private static void ValidateArchivePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) ||
            !(path.StartsWith("Roaming/", StringComparison.Ordinal) ||
              path.StartsWith("Local/", StringComparison.Ordinal)) ||
            path.Contains('\\') ||
            Path.IsPathRooted(path))
        {
            throw new InvalidDataException("The backup contains an unsafe file path.");
        }

        var segments = path.Split('/');
        if (segments.Any(segment =>
                string.IsNullOrWhiteSpace(segment) ||
                segment is "." or ".." ||
                segment.Contains(':')))
        {
            throw new InvalidDataException("The backup contains an unsafe file path.");
        }
    }

    private static string GetSafeDestination(string root, string relativePath)
    {
        var destination = Path.GetFullPath(Path.Combine(root, relativePath));
        var normalizedRoot = Path.GetFullPath(root)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;

        if (!destination.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The backup file path is outside the restore directory.");

        return destination;
    }

    private static void ResetStableBetaPreference(string settingsPath)
    {
        if (!File.Exists(settingsPath))
            return;

        var node = JsonNode.Parse(File.ReadAllText(settingsPath)) as JsonObject
            ?? throw new InvalidDataException("The Stable settings file is not a valid JSON object.");

        var property = node.Select(pair => pair.Key)
            .FirstOrDefault(key => string.Equals(key, "EnableBetaChannel", StringComparison.OrdinalIgnoreCase));

        node[property ?? "EnableBetaChannel"] = false;

        var temporaryPath = settingsPath + ".rollback-tmp";
        File.WriteAllText(temporaryPath, node.ToJsonString(JsonOptions));
        File.Move(temporaryPath, settingsPath, overwrite: true);
    }

    private static void SwapDirectory(
        string targetDirectory,
        string stagedDirectory,
        string token,
        List<DirectorySwap> swaps)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(targetDirectory)!);
        var previousDirectory = targetDirectory + ".pre-rollback-" + token;
        var hadPrevious = Directory.Exists(targetDirectory);

        if (hadPrevious)
            Directory.Move(targetDirectory, previousDirectory);

        try
        {
            Directory.Move(stagedDirectory, targetDirectory);
            swaps.Add(new DirectorySwap(targetDirectory, previousDirectory, hadPrevious));
        }
        catch
        {
            if (hadPrevious && Directory.Exists(previousDirectory))
                Directory.Move(previousDirectory, targetDirectory);
            throw;
        }
    }

    private static void TryDeleteFile(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch { /* Best-effort temporary-file cleanup. */ }
    }

    private static void TryDeleteDirectory(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); }
        catch { /* Best-effort cleanup; never delete the retained backup archive. */ }
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public sealed class BackupManifest
    {
        public int FormatVersion { get; set; }
        public string SourceVersion { get; set; } = string.Empty;
        public DateTimeOffset CreatedUtc { get; set; }
        public List<BackupFileEntry> Files { get; set; } = [];
    }

    public sealed class BackupFileEntry
    {
        public string Path { get; set; } = string.Empty;
        public long Length { get; set; }
        public string Sha256 { get; set; } = string.Empty;
    }

    private sealed record DirectorySwap(
        string TargetDirectory,
        string PreviousDirectory,
        bool HadPrevious);
}

public sealed record AppDataBackupInfo(
    string SourceVersion,
    DateTimeOffset CreatedUtc,
    int FileCount,
    long ArchiveSizeBytes)
{
    public string ToDisplayString(string? language = null) =>
        LocalizationService.Normalize(language) == LocalizationService.TraditionalChinese
            ? $"備份版本 v{SourceVersion} · {CreatedUtc.ToLocalTime():yyyy/MM/dd HH:mm} · {FileCount:N0} files"
            : $"Backup version v{SourceVersion} · {CreatedUtc.ToLocalTime():yyyy/MM/dd HH:mm} · {FileCount:N0} files";
}
