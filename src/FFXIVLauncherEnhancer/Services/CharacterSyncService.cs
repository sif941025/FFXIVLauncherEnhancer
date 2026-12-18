using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FFXIVLauncherEnhancer.Services;

/// <summary>
/// Safely snapshots and transfers a deliberately limited set of per-character FFXIV files.
/// The game file formats are opaque; this service never edits their contents.
/// </summary>
public sealed class CharacterSyncService
{
    private const string CharacterFolderPrefix = "FFXIV_CHR";
    private const string CharacterDataFolderName = "FINAL FANTASY XIV - A Realm Reborn";
    private static readonly Regex CharacterFolderPattern = new(
        "^FFXIV_CHR[0-9A-F]{8,64}$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly HashSet<string> AllowedFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "ADDON.DAT",
        "HOTBAR.DAT",
        "KEYBIND.DAT",
        "COMMON.DAT",
        "CONTROL0.DAT",
        "CONTROL1.DAT",
        "LOGFLTR.DAT",
        "MACRO.DAT"
    };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly string _storageRoot;

    public CharacterSyncService(string? storageRoot = null)
    {
        if (string.IsNullOrWhiteSpace(storageRoot))
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
#if BETA_BUILD
            _storageRoot = Path.Combine(localAppData, "SIF Shifts", "FFXIVLauncherEnhancer-Beta", "CharacterSync");
#else
            _storageRoot = Path.Combine(localAppData, "SIF Shifts", "FFXIVLauncherEnhancer", "CharacterSync");
#endif
        }
        else
        {
            _storageRoot = Path.GetFullPath(storageRoot);
        }
    }

    public string StorageRoot => _storageRoot;

    public static string GetDefaultCharacterDataDirectory(string? gameExecutablePath = null)
    {
        var candidates = new List<string>();
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (!string.IsNullOrWhiteSpace(documents))
            candidates.Add(Path.Combine(documents, "My Games", CharacterDataFolderName));

        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(userProfile))
        {
            candidates.Add(Path.Combine(userProfile, "Documents", "My Games", CharacterDataFolderName));
            candidates.Add(Path.Combine(userProfile, "OneDrive", "Documents", "My Games", CharacterDataFolderName));
        }

        if (!string.IsNullOrWhiteSpace(gameExecutablePath))
        {
            try
            {
                var current = new DirectoryInfo(Path.GetDirectoryName(Path.GetFullPath(gameExecutablePath))!);
                for (var depth = 0; current is not null && depth < 7; depth++, current = current.Parent)
                {
                    candidates.Add(Path.Combine(current.FullName, "My Games", CharacterDataFolderName));
                    candidates.Add(Path.Combine(current.FullName, "game", "My Games", CharacterDataFolderName));
                }
            }
            catch
            {
                // Invalid custom paths are ignored; the standard Documents location remains available.
            }
        }

        var unique = candidates
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(Path.GetFullPath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return unique.FirstOrDefault(Directory.Exists)
            ?? unique.FirstOrDefault()
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "My Games", CharacterDataFolderName);
    }

    public IReadOnlyList<CharacterSyncFolder> GetCharacterFolders(string dataDirectory)
    {
        var root = NormalizeRoot(dataDirectory);
        if (!Directory.Exists(root))
            return [];

        var results = new List<CharacterSyncFolder>();
        foreach (var path in Directory.EnumerateDirectories(root, CharacterFolderPrefix + "*", SearchOption.TopDirectoryOnly))
        {
            var id = Path.GetFileName(path);
            if (!IsValidCharacterFolderId(id))
                continue;

            try
            {
                var info = new DirectoryInfo(path);
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
                    continue;

                var lastUpdated = info.LastWriteTimeUtc;
                foreach (var file in info.EnumerateFiles("*", SearchOption.TopDirectoryOnly))
                {
                    if (file.LastWriteTimeUtc > lastUpdated)
                        lastUpdated = file.LastWriteTimeUtc;
                }

                results.Add(new CharacterSyncFolder(id, info.FullName, lastUpdated));
            }
            catch (IOException)
            {
                // A folder that cannot be inspected is not offered as a sync target.
            }
            catch (UnauthorizedAccessException)
            {
                // A folder that cannot be inspected is not offered as a sync target.
            }
        }

        return results
            .OrderByDescending(folder => folder.LastUpdatedUtc)
            .ThenBy(folder => folder.Id, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public CharacterSyncFolder FindCharacterFolder(string dataDirectory, string folderId)
    {
        var normalizedId = NormalizeCharacterFolderId(folderId);
        var root = NormalizeRoot(dataDirectory);
        var path = Path.GetFullPath(Path.Combine(root, normalizedId));
        EnsureDirectChild(root, path);

        if (!Directory.Exists(path))
            throw new DirectoryNotFoundException($"Character folder was not found: {normalizedId}");

        var info = new DirectoryInfo(path);
        if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Symbolic-link character folders are not supported for safety.");

        return new CharacterSyncFolder(normalizedId, path, info.LastWriteTimeUtc);
    }

    public string? GetLatestSnapshotDirectory(string sourceFolderId)
    {
        var sourceId = NormalizeCharacterFolderId(sourceFolderId);
        var parent = Path.Combine(_storageRoot, "Snapshots", sourceId);
        if (!Directory.Exists(parent))
            return null;

        foreach (var directory in Directory.EnumerateDirectories(parent)
                     .OrderByDescending(directory => Path.GetFileName(directory), StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var manifest = ReadManifest<SnapshotManifest>(Path.Combine(directory, "manifest.json"));
                if (!string.Equals(manifest.SourceFolderId, sourceId, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (manifest.Files.Count == 0)
                    continue;

                return directory;
            }
            catch
            {
                // Skip incomplete snapshots and continue to the last valid snapshot.
            }
        }

        return null;
    }

    public IReadOnlyList<string> GetSnapshotFileNames(string snapshotDirectory)
    {
        var snapshotPath = EnsureSnapshotPath(snapshotDirectory);
        var manifest = ReadManifest<SnapshotManifest>(Path.Combine(snapshotPath, "manifest.json"));
        return manifest.Files
            .Where(entry => IsAllowedFileName(entry.Name))
            .Select(entry => entry.Name.ToUpperInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public CharacterSyncResult CreateSnapshot(
        string dataDirectory,
        string sourceFolderId,
        IEnumerable<string> selectedFileNames)
    {
        EnsureGameClosed();

        var source = FindCharacterFolder(dataDirectory, sourceFolderId);
        var selected = NormalizeFileNames(selectedFileNames);
        if (selected.Count == 0)
            throw new InvalidOperationException("Select at least one supported setting category.");

        var missingSourceFiles = selected
            .Where(fileName => !File.Exists(Path.Combine(source.Path, fileName)))
            .ToList();
        if (missingSourceFiles.Count > 0)
            throw new FileNotFoundException(
                "The source character folder does not contain: " +
                string.Join(", ", missingSourceFiles) +
                ". No new snapshot was created; the previous snapshot remains available.");

        var parent = Path.Combine(_storageRoot, "Snapshots", source.Id);
        Directory.CreateDirectory(parent);

        var timestamp = DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss-fff");
        var snapshotDirectory = Path.Combine(parent, timestamp);
        var temporaryDirectory = Path.Combine(parent, ".tmp-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temporaryDirectory);

        try
        {
            var entries = new List<SnapshotFileEntry>();
            foreach (var fileName in selected)
            {
                var sourcePath = Path.Combine(source.Path, fileName);
                var destination = Path.Combine(temporaryDirectory, fileName);
                File.Copy(sourcePath, destination, overwrite: false);
                entries.Add(new SnapshotFileEntry
                {
                    Name = fileName,
                    Sha256 = ComputeSha256(destination),
                    Length = new FileInfo(destination).Length
                });
            }

            if (entries.Count == 0)
                throw new InvalidOperationException("None of the selected setting files exist in the source character folder.");

            var manifest = new SnapshotManifest
            {
                SourceFolderId = source.Id,
                CapturedAtUtc = DateTimeOffset.UtcNow,
                Files = entries
            };
            WriteManifest(Path.Combine(temporaryDirectory, "manifest.json"), manifest);
            Directory.Move(temporaryDirectory, snapshotDirectory);

            return new CharacterSyncResult(
                snapshotDirectory,
                entries.Count,
                entries.Select(entry => entry.Name).ToList(),
                null);
        }
        catch
        {
            TryDeleteDirectory(temporaryDirectory);
            throw;
        }
    }

    public CharacterSyncResult ApplySnapshot(
        string snapshotDirectory,
        string dataDirectory,
        string targetFolderId,
        IEnumerable<string> selectedFileNames)
    {
        EnsureGameClosed();

        var snapshotPath = EnsureSnapshotPath(snapshotDirectory);
        var snapshot = ReadManifest<SnapshotManifest>(Path.Combine(snapshotPath, "manifest.json"));
        var sourceId = NormalizeCharacterFolderId(snapshot.SourceFolderId);
        var target = FindCharacterFolder(dataDirectory, targetFolderId);

        if (string.Equals(sourceId, target.Id, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The source and target are the same character. Choose a different target.");

        var selected = NormalizeFileNames(selectedFileNames);
        var availableFiles = snapshot.Files
            .Where(entry => IsAllowedFileName(entry.Name))
            .ToDictionary(entry => entry.Name, StringComparer.OrdinalIgnoreCase);

        var missingFromSnapshot = selected
            .Where(name => !availableFiles.ContainsKey(name))
            .ToList();
        if (missingFromSnapshot.Count > 0)
            throw new InvalidOperationException(
                "The saved source snapshot does not contain: " + string.Join(", ", missingFromSnapshot) +
                ". Save a new snapshot with these categories selected.");

        var filesToApply = selected
            .Select(name => availableFiles[name])
            .ToList();

        if (filesToApply.Count == 0)
            throw new InvalidOperationException("The selected categories are not present in the saved source snapshot. Save a new snapshot first.");

        foreach (var entry in filesToApply)
        {
            var sourcePath = Path.Combine(snapshotPath, entry.Name);
            if (!File.Exists(sourcePath))
                throw new FileNotFoundException($"A file is missing from the saved snapshot: {entry.Name}", sourcePath);

            if (!string.Equals(ComputeSha256(sourcePath), entry.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Snapshot verification failed for {entry.Name}. No target files were changed.");
        }

        var backupDirectory = CreateTargetBackup(target, sourceId, filesToApply);
        try
        {
            foreach (var entry in filesToApply)
                CopyAtomically(Path.Combine(snapshotPath, entry.Name), Path.Combine(target.Path, entry.Name));

            return new CharacterSyncResult(
                backupDirectory,
                filesToApply.Count,
                filesToApply.Select(entry => entry.Name).ToList(),
                backupDirectory);
        }
        catch (Exception applyException)
        {
            try
            {
                RestoreBackupDirectory(backupDirectory, target);
            }
            catch (Exception rollbackException)
            {
                throw new IOException(
                    "Applying the character settings failed, and automatic rollback also failed. The backup has been preserved at: " +
                    backupDirectory + Environment.NewLine + rollbackException.Message,
                    new AggregateException(applyException, rollbackException));
            }

            throw new IOException(
                "Applying the character settings failed. The target character was rolled back from its backup.",
                applyException);
        }
    }

    public CharacterSyncResult RestoreLatestBackup(string dataDirectory, string targetFolderId)
    {
        EnsureGameClosed();

        var target = FindCharacterFolder(dataDirectory, targetFolderId);
        var backupRoot = Path.Combine(_storageRoot, "Backups");
        if (!Directory.Exists(backupRoot))
            throw new DirectoryNotFoundException("No Character Sync backups were found.");

        var candidates = new List<(string Path, BackupManifest Manifest)>();
        foreach (var directory in Directory.EnumerateDirectories(backupRoot))
        {
            try
            {
                var manifest = ReadManifest<BackupManifest>(Path.Combine(directory, "manifest.json"));
                if (string.Equals(manifest.TargetFolderId, target.Id, StringComparison.OrdinalIgnoreCase))
                    candidates.Add((directory, manifest));
            }
            catch
            {
                // Ignore incomplete backup folders.
            }
        }

        var latest = candidates.OrderByDescending(item => item.Manifest.CreatedAtUtc).FirstOrDefault();
        if (latest.Path is null)
            throw new DirectoryNotFoundException("No valid backup was found for the selected target character.");

        RestoreBackupDirectory(latest.Path, target);
        var restoredFiles = latest.Manifest.Files.Select(entry => entry.Name)
            .Concat(latest.Manifest.MissingTargetFiles)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new CharacterSyncResult(latest.Path, restoredFiles.Count, restoredFiles, latest.Path);
    }

    public static bool IsFfxivRunning()
    {
        var processes = new List<Process>();
        try
        {
            processes.AddRange(Process.GetProcessesByName("ffxiv_dx11"));
            processes.AddRange(Process.GetProcessesByName("ffxiv"));
            foreach (var process in processes)
            {
                try
                {
                    if (!process.HasExited)
                        return true;
                }
                catch
                {
                    return true;
                }
            }

            return false;
        }
        catch
        {
            // Fail closed if process inspection is unavailable.
            return true;
        }
        finally
        {
            foreach (var process in processes)
                process.Dispose();
        }
    }

    private string CreateTargetBackup(
        CharacterSyncFolder target,
        string sourceFolderId,
        IReadOnlyList<SnapshotFileEntry> files)
    {
        var backupRoot = Path.Combine(_storageRoot, "Backups");
        Directory.CreateDirectory(backupRoot);

        var timestamp = DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss-fff");
        var backupDirectory = Path.Combine(
            backupRoot,
            timestamp + "_" + target.Id + "_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(backupDirectory);

        var manifest = new BackupManifest
        {
            TargetFolderId = target.Id,
            SourceFolderId = sourceFolderId,
            CreatedAtUtc = DateTimeOffset.UtcNow
        };

        try
        {
            foreach (var entry in files)
            {
                var targetPath = Path.Combine(target.Path, entry.Name);
                if (!File.Exists(targetPath))
                {
                    manifest.MissingTargetFiles.Add(entry.Name);
                    continue;
                }

                var backupPath = Path.Combine(backupDirectory, entry.Name);
                File.Copy(targetPath, backupPath, overwrite: false);
                manifest.Files.Add(new SnapshotFileEntry
                {
                    Name = entry.Name,
                    Sha256 = ComputeSha256(backupPath),
                    Length = new FileInfo(backupPath).Length
                });
            }

            WriteManifest(Path.Combine(backupDirectory, "manifest.json"), manifest);
            return backupDirectory;
        }
        catch
        {
            TryDeleteDirectory(backupDirectory);
            throw;
        }
    }

    private static void RestoreBackupDirectory(string backupDirectory, CharacterSyncFolder target)
    {
        var manifest = ReadManifest<BackupManifest>(Path.Combine(backupDirectory, "manifest.json"));
        if (!string.Equals(manifest.TargetFolderId, target.Id, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The backup belongs to a different target character.");

        foreach (var entry in manifest.Files)
        {
            if (!IsAllowedFileName(entry.Name))
                throw new InvalidDataException("The backup contains an unsupported file entry.");

            var backupPath = Path.Combine(backupDirectory, entry.Name);
            if (!File.Exists(backupPath) ||
                !string.Equals(ComputeSha256(backupPath), entry.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Backup verification failed for {entry.Name}.");
        }

        foreach (var entry in manifest.Files)
        {
            var backupPath = Path.Combine(backupDirectory, entry.Name);
            CopyAtomically(backupPath, Path.Combine(target.Path, entry.Name));
        }

        foreach (var missingFile in manifest.MissingTargetFiles)
        {
            if (!IsAllowedFileName(missingFile))
                throw new InvalidDataException("The backup contains an unsupported missing-file entry.");

            var targetPath = Path.Combine(target.Path, missingFile);
            if (File.Exists(targetPath))
                File.Delete(targetPath);
        }
    }

    private string EnsureSnapshotPath(string snapshotDirectory)
    {
        var root = Path.GetFullPath(Path.Combine(_storageRoot, "Snapshots")) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(snapshotDirectory);
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The selected snapshot is outside Enhancer's Character Sync storage.");

        if (!Directory.Exists(full))
            throw new DirectoryNotFoundException("The selected Character Sync snapshot no longer exists.");

        return full;
    }

    private static string NormalizeRoot(string dataDirectory)
    {
        if (string.IsNullOrWhiteSpace(dataDirectory))
            throw new ArgumentException("Select the FFXIV character data directory first.", nameof(dataDirectory));

        return Path.GetFullPath(dataDirectory.Trim());
    }

    private static string NormalizeCharacterFolderId(string folderId)
    {
        var normalized = (folderId ?? string.Empty).Trim().ToUpperInvariant();
        if (!IsValidCharacterFolderId(normalized))
            throw new ArgumentException("The character folder ID is not valid.", nameof(folderId));

        return normalized;
    }

    private static bool IsValidCharacterFolderId(string? value) =>
        !string.IsNullOrWhiteSpace(value) && CharacterFolderPattern.IsMatch(value);

    private static void EnsureDirectChild(string root, string path)
    {
        var parent = Path.GetDirectoryName(path);
        var normalizedRoot = Path.TrimEndingDirectorySeparator(root);
        if (!string.Equals(parent, normalizedRoot, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Character folders must be direct children of the selected FFXIV data directory.");
    }

    private static List<string> NormalizeFileNames(IEnumerable<string> fileNames)
    {
        return (fileNames ?? [])
            .Where(IsAllowedFileName)
            .Select(name => name.Trim().ToUpperInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static bool IsAllowedFileName(string? name) =>
        !string.IsNullOrWhiteSpace(name) &&
        !name.Contains(Path.DirectorySeparatorChar) &&
        !name.Contains(Path.AltDirectorySeparatorChar) &&
        AllowedFiles.Contains(name.Trim());

    private static void EnsureGameClosed()
    {
        if (IsFfxivRunning())
            throw new InvalidOperationException("Close every FFXIV game client before capturing or applying character settings.");
    }

    private static string ComputeSha256(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static void CopyAtomically(string sourcePath, string targetPath)
    {
        var directory = Path.GetDirectoryName(targetPath)
            ?? throw new InvalidOperationException("The target directory is unavailable.");
        Directory.CreateDirectory(directory);

        var temporaryPath = targetPath + ".enhancer-sync-" + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.Copy(sourcePath, temporaryPath, overwrite: false);
            File.Move(temporaryPath, targetPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
                File.Delete(temporaryPath);
        }
    }

    private static T ReadManifest<T>(string path) where T : class, new()
    {
        if (!File.Exists(path))
            throw new FileNotFoundException("Character Sync manifest was not found.", path);

        var json = File.ReadAllText(path);
        return JsonSerializer.Deserialize<T>(json, JsonOptions)
            ?? throw new InvalidDataException("The Character Sync manifest is empty or invalid.");
    }

    private static void WriteManifest<T>(string path, T manifest)
    {
        var temporaryPath = path + ".tmp";
        try
        {
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(manifest, JsonOptions));
            File.Move(temporaryPath, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
                File.Delete(temporaryPath);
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
            // Do not mask the original snapshot or backup error.
        }
    }

    private sealed class SnapshotManifest
    {
        public string SourceFolderId { get; set; } = string.Empty;
        public DateTimeOffset CapturedAtUtc { get; set; }
        public List<SnapshotFileEntry> Files { get; set; } = [];
    }

    private sealed class BackupManifest
    {
        public string TargetFolderId { get; set; } = string.Empty;
        public string SourceFolderId { get; set; } = string.Empty;
        public DateTimeOffset CreatedAtUtc { get; set; }
        public List<SnapshotFileEntry> Files { get; set; } = [];
        public List<string> MissingTargetFiles { get; set; } = [];
    }

    private sealed class SnapshotFileEntry
    {
        public string Name { get; set; } = string.Empty;
        public string Sha256 { get; set; } = string.Empty;
        public long Length { get; set; }
    }
}

public sealed record CharacterSyncFolder(string Id, string Path, DateTime LastUpdatedUtc);

public sealed record CharacterSyncResult(
    string Location,
    int FileCount,
    IReadOnlyList<string> Files,
    string? BackupPath);
