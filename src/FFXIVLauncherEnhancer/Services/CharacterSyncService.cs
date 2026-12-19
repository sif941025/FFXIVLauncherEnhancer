using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FFXIVLauncherEnhancer.Services;

/// <summary>
/// Safely snapshots and transfers complete per-character FFXIV folders, including nested files and directories.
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

    public bool IsFullFolderSnapshot(string snapshotDirectory)
    {
        var snapshotPath = EnsureSnapshotPath(snapshotDirectory);
        var manifest = ReadManifest<SnapshotManifest>(Path.Combine(snapshotPath, "manifest.json"));
        return manifest.FullFolder;
    }

    public IReadOnlyList<string> GetSnapshotFileNames(string snapshotDirectory)
    {
        var snapshotPath = EnsureSnapshotPath(snapshotDirectory);
        var manifest = ReadManifest<SnapshotManifest>(Path.Combine(snapshotPath, "manifest.json"));
        return manifest.Files
            .Select(entry => NormalizeRelativePath(entry.Name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public IReadOnlyList<string> GetSnapshotDirectoryNames(string snapshotDirectory)
    {
        var snapshotPath = EnsureSnapshotPath(snapshotDirectory);
        var manifest = ReadManifest<SnapshotManifest>(Path.Combine(snapshotPath, "manifest.json"));
        return manifest.Directories
            .Select(NormalizeRelativePath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Captures every file and subdirectory under a character's FFXIV_CHR folder.
    /// The snapshot payload is separate from its manifest so every source filename
    /// can be copied, including a file that happens to be named manifest.json.
    /// Reparse points are rejected rather than followed outside the character folder.
    /// </summary>
    public CharacterSyncResult CreateFullFolderSnapshot(string dataDirectory, string sourceFolderId)
    {
        var source = FindCharacterFolder(dataDirectory, sourceFolderId);
        var content = EnumerateFolderContent(source.Path);
        if (content.Files.Count == 0)
            throw new InvalidOperationException("The source character folder contains no files to snapshot.");

        var parent = Path.Combine(_storageRoot, "Snapshots", source.Id);
        Directory.CreateDirectory(parent);

        var timestamp = DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss-fff");
        var snapshotDirectory = Path.Combine(parent, timestamp);
        var temporaryDirectory = Path.Combine(parent, ".tmp-" + Guid.NewGuid().ToString("N"));
        var payloadDirectory = Path.Combine(temporaryDirectory, "payload");
        Directory.CreateDirectory(payloadDirectory);

        try
        {
            foreach (var relativeDirectory in content.Directories)
                Directory.CreateDirectory(ResolveRelativePath(payloadDirectory, relativeDirectory));

            var entries = new List<SnapshotFileEntry>();
            foreach (var file in content.Files)
            {
                var destination = ResolveRelativePath(payloadDirectory, file.RelativePath);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(file.FullPath, destination, overwrite: false);
                entries.Add(new SnapshotFileEntry
                {
                    Name = file.RelativePath,
                    Sha256 = ComputeSha256(destination),
                    Length = new FileInfo(destination).Length
                });
            }

            var manifest = new SnapshotManifest
            {
                SourceFolderId = source.Id,
                CapturedAtUtc = DateTimeOffset.UtcNow,
                FullFolder = true,
                Directories = content.Directories.ToList(),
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

    /// <summary>
    /// Copies every source snapshot file/subdirectory into the existing target
    /// character folder, overwriting matching paths and preserving target-only
    /// files to match normal Windows Explorer folder-copy behavior.
    /// </summary>
    public CharacterSyncResult ApplyFullFolderSnapshot(
        string snapshotDirectory,
        string dataDirectory,
        string targetFolderId,
        IEnumerable<string>? selectedFileNames = null)
    {
        var snapshotPath = EnsureSnapshotPath(snapshotDirectory);
        var manifest = ReadManifest<SnapshotManifest>(Path.Combine(snapshotPath, "manifest.json"));
        if (!manifest.FullFolder)
            throw new InvalidOperationException("This is an older selective-file snapshot. Save a new full-folder snapshot first.");

        var sourceId = NormalizeCharacterFolderId(manifest.SourceFolderId);
        var target = FindCharacterFolder(dataDirectory, targetFolderId);
        if (string.Equals(sourceId, target.Id, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The source and target are the same character. Choose a different target.");

        var availableEntries = manifest.Files
            .Select(entry => (Entry: entry, RelativePath: NormalizeRelativePath(entry.Name)))
            .ToDictionary(item => item.RelativePath, item => item.Entry, StringComparer.OrdinalIgnoreCase);

        var selectedPaths = (selectedFileNames ?? availableEntries.Keys)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(NormalizeRelativePath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (selectedPaths.Count == 0)
            throw new InvalidOperationException("Select at least one file to copy.");

        var missingFiles = selectedPaths
            .Where(name => !availableEntries.ContainsKey(name))
            .ToList();
        if (missingFiles.Count > 0)
            throw new InvalidOperationException(
                "The source snapshot does not contain: " + string.Join(", ", missingFiles) +
                ". Refresh the preview and select from the current source files.");

        var filesToApply = selectedPaths.Select(name => availableEntries[name]).ToList();
        var payloadDirectory = Path.Combine(snapshotPath, "payload");
        ValidateSnapshotPayload(payloadDirectory, manifest.Files, manifest.Directories);

        // A complete target backup is retained even for a selective copy so Restore
        // can return the target to its exact pre-sync state.
        var backupDirectory = CreateFullFolderBackup(target, sourceId);
        try
        {
            foreach (var entry in filesToApply)
            {
                var sourcePath = ResolveRelativePath(payloadDirectory, entry.Name);
                var targetPath = ResolveRelativePath(target.Path, entry.Name);
                CopyAtomically(sourcePath, targetPath);
            }

            return new CharacterSyncResult(
                backupDirectory,
                filesToApply.Count,
                filesToApply.Select(entry => NormalizeRelativePath(entry.Name)).ToList(),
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
                    "Applying the selected character files failed, and automatic rollback also failed. The full target backup remains at: " +
                    backupDirectory + Environment.NewLine + rollbackException.Message,
                    new AggregateException(applyException, rollbackException));
            }

            throw new IOException(
                "Applying the selected character files failed. The target was restored from its complete pre-sync backup.",
                applyException);
        }
    }

    public string GetFullFolderSnapshotSourceFolderId(string snapshotDirectory)
    {
        var snapshotPath = EnsureSnapshotPath(snapshotDirectory);
        var manifest = ReadManifest<SnapshotManifest>(Path.Combine(snapshotPath, "manifest.json"));
        if (!manifest.FullFolder)
            throw new InvalidOperationException("The selected snapshot is not a full-folder snapshot.");

        return NormalizeCharacterFolderId(manifest.SourceFolderId);
    }

    public CharacterSyncFilePreviewPlan GetFullFolderSnapshotPreview(
        string snapshotDirectory,
        string dataDirectory,
        IEnumerable<string> targetFolderIds)
    {
        ArgumentNullException.ThrowIfNull(targetFolderIds);

        var snapshotPath = EnsureSnapshotPath(snapshotDirectory);
        var manifest = ReadManifest<SnapshotManifest>(Path.Combine(snapshotPath, "manifest.json"));
        if (!manifest.FullFolder)
            throw new InvalidOperationException("The selected snapshot is not a full-folder snapshot.");

        var sourceId = NormalizeCharacterFolderId(manifest.SourceFolderId);
        var payloadDirectory = Path.Combine(snapshotPath, "payload");
        ValidateSnapshotPayload(payloadDirectory, manifest.Files, manifest.Directories);

        var availableTargets = new List<CharacterSyncFolder>();
        var missingTargetCount = 0;
        var uniqueTargetIds = targetFolderIds
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase);

        foreach (var targetId in uniqueTargetIds)
        {
            try
            {
                var target = FindCharacterFolder(dataDirectory, targetId);
                if (string.Equals(sourceId, target.Id, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("The master character cannot also be a sync target.");

                availableTargets.Add(target);
            }
            catch (DirectoryNotFoundException)
            {
                missingTargetCount++;
            }
        }

        var files = manifest.Files
            .Select(entry =>
            {
                var relativePath = NormalizeRelativePath(entry.Name);
                var existingCount = availableTargets.Count(target =>
                    File.Exists(ResolveRelativePath(target.Path, relativePath)));
                return new CharacterSyncFilePreview(
                    relativePath,
                    entry.Length,
                    existingCount,
                    availableTargets.Count);
            })
            .OrderBy(file => file.RelativePath, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new CharacterSyncFilePreviewPlan(
            sourceId,
            files,
            availableTargets.Count,
            missingTargetCount);
    }

    public CharacterSyncResult CreateSnapshot(
        string dataDirectory,
        string sourceFolderId,
        IEnumerable<string> selectedFileNames)
    {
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

    private string CreateFullFolderBackup(CharacterSyncFolder target, string sourceFolderId)
    {
        var content = EnumerateFolderContent(target.Path);
        var backupRoot = Path.Combine(_storageRoot, "Backups");
        Directory.CreateDirectory(backupRoot);

        var timestamp = DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss-fff");
        var backupDirectory = Path.Combine(
            backupRoot,
            timestamp + "_" + target.Id + "_full_" + Guid.NewGuid().ToString("N")[..8]);
        var payloadDirectory = Path.Combine(backupDirectory, "payload");
        Directory.CreateDirectory(payloadDirectory);

        try
        {
            foreach (var relativeDirectory in content.Directories)
                Directory.CreateDirectory(ResolveRelativePath(payloadDirectory, relativeDirectory));

            var entries = new List<SnapshotFileEntry>();
            foreach (var file in content.Files)
            {
                var destination = ResolveRelativePath(payloadDirectory, file.RelativePath);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(file.FullPath, destination, overwrite: false);
                entries.Add(new SnapshotFileEntry
                {
                    Name = file.RelativePath,
                    Sha256 = ComputeSha256(destination),
                    Length = new FileInfo(destination).Length
                });
            }

            var manifest = new BackupManifest
            {
                TargetFolderId = target.Id,
                SourceFolderId = sourceFolderId,
                CreatedAtUtc = DateTimeOffset.UtcNow,
                FullFolder = true,
                Directories = content.Directories.ToList(),
                Files = entries
            };
            WriteManifest(Path.Combine(backupDirectory, "manifest.json"), manifest);
            return backupDirectory;
        }
        catch
        {
            TryDeleteDirectory(backupDirectory);
            throw;
        }
    }

    private static void RestoreFullFolderBackup(
        string backupDirectory,
        CharacterSyncFolder target,
        BackupManifest manifest)
    {
        var payloadDirectory = Path.Combine(backupDirectory, "payload");
        ValidateSnapshotPayload(payloadDirectory, manifest.Files, manifest.Directories);

        // A complete backup restores the folder to its exact pre-sync state.
        // This removes files/folders introduced by the sync and restores every
        // original file, including nested directories such as log.
        var backupPaths = new HashSet<string>(
            manifest.Files.Select(entry => NormalizeRelativePath(entry.Name)),
            StringComparer.OrdinalIgnoreCase);
        var current = EnumerateFolderContent(target.Path);

        foreach (var file in current.Files)
        {
            if (!backupPaths.Contains(file.RelativePath))
                File.Delete(file.FullPath);
        }

        foreach (var relativeDirectory in manifest.Directories)
            Directory.CreateDirectory(ResolveRelativePath(target.Path, relativeDirectory));

        foreach (var entry in manifest.Files)
        {
            var sourcePath = ResolveRelativePath(payloadDirectory, entry.Name);
            var targetPath = ResolveRelativePath(target.Path, entry.Name);
            CopyAtomically(sourcePath, targetPath);
        }

        var preservedDirectories = new HashSet<string>(
            manifest.Directories.Select(NormalizeRelativePath),
            StringComparer.OrdinalIgnoreCase);
        foreach (var directory in current.Directories
                     .OrderByDescending(path => path.Count(character => character == '/')))
        {
            if (preservedDirectories.Contains(directory))
                continue;

            var fullPath = ResolveRelativePath(target.Path, directory);
            if (Directory.Exists(fullPath) && !Directory.EnumerateFileSystemEntries(fullPath).Any())
                Directory.Delete(fullPath, recursive: false);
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

        if (manifest.FullFolder)
        {
            RestoreFullFolderBackup(backupDirectory, target, manifest);
            return;
        }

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

    private static FolderContent EnumerateFolderContent(string root)
    {
        var normalizedRoot = Path.GetFullPath(root);
        var files = new List<FolderFile>();
        var directories = new List<string>();
        var pending = new Stack<string>();
        pending.Push(normalizedRoot);

        while (pending.Count > 0)
        {
            var current = pending.Pop();
            foreach (var entry in Directory.EnumerateFileSystemEntries(current))
            {
                var attributes = File.GetAttributes(entry);
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Character folders containing symbolic links or reparse points are not supported.");

                var relative = NormalizeRelativePath(
                    Path.GetRelativePath(normalizedRoot, entry).Replace(Path.DirectorySeparatorChar, '/'));

                if ((attributes & FileAttributes.Directory) != 0)
                {
                    directories.Add(relative);
                    pending.Push(entry);
                }
                else
                {
                    files.Add(new FolderFile(relative, entry));
                }
            }
        }

        files.Sort((left, right) => StringComparer.OrdinalIgnoreCase.Compare(left.RelativePath, right.RelativePath));
        directories.Sort(StringComparer.OrdinalIgnoreCase);
        return new FolderContent(files, directories);
    }

    private static void ValidateSnapshotPayload(
        string payloadDirectory,
        IReadOnlyList<SnapshotFileEntry> expectedFiles,
        IReadOnlyList<string> expectedDirectories)
    {
        if (!Directory.Exists(payloadDirectory))
            throw new DirectoryNotFoundException("The full-folder snapshot payload directory is missing.");

        var actual = EnumerateFolderContent(payloadDirectory);
        var expectedPaths = new HashSet<string>(
            expectedFiles.Select(entry => NormalizeRelativePath(entry.Name)),
            StringComparer.OrdinalIgnoreCase);
        var actualPaths = new HashSet<string>(
            actual.Files.Select(file => file.RelativePath),
            StringComparer.OrdinalIgnoreCase);
        if (!expectedPaths.SetEquals(actualPaths))
            throw new InvalidDataException("The snapshot payload file list does not match its manifest.");

        var expectedDirectoryPaths = new HashSet<string>(
            expectedDirectories.Select(NormalizeRelativePath),
            StringComparer.OrdinalIgnoreCase);
        var actualDirectoryPaths = new HashSet<string>(actual.Directories, StringComparer.OrdinalIgnoreCase);
        if (!expectedDirectoryPaths.SetEquals(actualDirectoryPaths))
            throw new InvalidDataException("The snapshot payload directory list does not match its manifest.");

        foreach (var entry in expectedFiles)
        {
            var relative = NormalizeRelativePath(entry.Name);
            var path = ResolveRelativePath(payloadDirectory, relative);
            var info = new FileInfo(path);
            if (!info.Exists ||
                info.Length != entry.Length ||
                !string.Equals(ComputeSha256(path), entry.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Snapshot verification failed for {relative}. No target files were changed.");
        }
    }

    private static string NormalizeRelativePath(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
            throw new InvalidDataException("A folder-sync entry has an empty relative path.");

        var normalized = relativePath.Replace('\\', '/');
        if (Path.IsPathRooted(normalized) || normalized.StartsWith("/", StringComparison.Ordinal) ||
            normalized.Contains(':') || normalized.Contains('\\'))
            throw new InvalidDataException("A folder-sync entry contains a rooted or invalid path.");

        var segments = normalized.Split('/');
        if (segments.Any(segment =>
                segment.Length == 0 ||
                segment == "." ||
                segment == ".." ||
                segment.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
            throw new InvalidDataException("A folder-sync entry contains an unsafe path segment.");

        return string.Join("/", segments);
    }

    private static string ResolveRelativePath(string root, string relativePath)
    {
        var normalizedRoot = Path.GetFullPath(root);
        var relative = NormalizeRelativePath(relativePath)
            .Replace('/', Path.DirectorySeparatorChar);
        var fullPath = Path.GetFullPath(Path.Combine(normalizedRoot, relative));
        var prefix = Path.TrimEndingDirectorySeparator(normalizedRoot) + Path.DirectorySeparatorChar;
        if (!fullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("A folder-sync path resolves outside its destination directory.");

        return fullPath;
    }

    private sealed record FolderFile(string RelativePath, string FullPath);
    private sealed record FolderContent(IReadOnlyList<FolderFile> Files, IReadOnlyList<string> Directories);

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
        public bool FullFolder { get; set; }
        public List<string> Directories { get; set; } = [];
        public List<SnapshotFileEntry> Files { get; set; } = [];
    }

    private sealed class BackupManifest
    {
        public string TargetFolderId { get; set; } = string.Empty;
        public string SourceFolderId { get; set; } = string.Empty;
        public DateTimeOffset CreatedAtUtc { get; set; }
        public bool FullFolder { get; set; }
        public List<string> Directories { get; set; } = [];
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

public sealed record CharacterSyncFilePreview(
    string RelativePath,
    long Length,
    int ExistingTargetCount,
    int AvailableTargetCount);

public sealed record CharacterSyncFilePreviewPlan(
    string SourceFolderId,
    IReadOnlyList<CharacterSyncFilePreview> Files,
    int AvailableTargetCount,
    int MissingTargetCount);

public sealed record CharacterSyncResult(
    string Location,
    int FileCount,
    IReadOnlyList<string> Files,
    string? BackupPath);
