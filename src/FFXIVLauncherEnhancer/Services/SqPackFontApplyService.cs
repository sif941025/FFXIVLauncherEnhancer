using System.Buffers.Binary;
using System.IO.Compression;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FFXIVLauncherEnhancer.Services;

public sealed record SqPackFontWriteProgress(double Percent, string Stage, string Message);

public sealed record SqPackFontTransactionResult(
    string TransactionId,
    string GameDirectory,
    string BackupDirectory,
    string GameVersion,
    int ResourceCount,
    long AppendedBytes,
    string Status);

/// <summary>
/// Applies pre-encoded FDT/TEX SqPack blocks to the International client's
/// common/font repository. Every write is staged, backed up, verified and
/// journaled before the live INDEX/DAT files are replaced.
/// </summary>
public sealed class SqPackFontApplyService
{
    private const string DataFileBase = "000000";
    private const string Index1FileName = DataFileBase + ".win32.index";
    private const string Index2FileName = DataFileBase + ".win32.index2";
    private const string BackupFolderName = ".ffxiv-launcher-enhancer-backups";
    private const long SqPackDataStart = 2048;
    private const int SqPackAlignment = 128;
    private const long MaximumSingleResourceBytes = 256L * 1024 * 1024;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly Func<bool> _isGameRunning;
    private readonly Action<string>? _checkpoint;

    public SqPackFontApplyService(
        Func<bool>? isGameRunning = null,
        Action<string>? checkpoint = null)
    {
        _isGameRunning = isGameRunning ?? IsAnyGameClientRunning;
        _checkpoint = checkpoint;
    }

    public Task<SqPackFontTransactionResult> ApplyAsync(
        string gamePath,
        SqPackFontApplyPlan plan,
        IReadOnlyDictionary<string, byte[]> payloads,
        IProgress<SqPackFontWriteProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        Task.Run(
            () => Apply(gamePath, plan, payloads, progress, cancellationToken),
            cancellationToken);

    public Task<SqPackFontTransactionResult> RestoreLatestAsync(
        string gamePath,
        IProgress<SqPackFontWriteProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        Task.Run(
            () => RestoreLatest(gamePath, progress, cancellationToken),
            cancellationToken);

    public SqPackFontTransactionResult Apply(
        string gamePath,
        SqPackFontApplyPlan plan,
        IReadOnlyDictionary<string, byte[]> payloads,
        IProgress<SqPackFontWriteProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(payloads);
        ValidatePlanAndPayloads(plan, payloads);

        var gameDirectory = ResolveGameDirectory(gamePath);
        var version = ReadGameVersion(gameDirectory);
        var sqPackDirectory = Path.Combine(gameDirectory, "sqpack", "ffxiv");
        ValidateSqPackDirectory(sqPackDirectory);
        EnsureNoGameClientInstance();

        using var mutex = AcquireWriterMutex(sqPackDirectory);
        EnsureNoGameClientInstance();

        var activeBackup = GetLatestBackupDirectory(gameDirectory);
        if (activeBackup is not null)
        {
            throw new InvalidOperationException(
                "A previous font transaction is still active. Use Restore Original and verify the original SqPack files before applying another font package. Backup: " +
                activeBackup);
        }

        cancellationToken.ThrowIfCancellationRequested();

        var indexPaths = GetIndexTargetPaths(sqPackDirectory);
        ValidateIndexTargetFiles(indexPaths);
        var index1 = SqPackIndexEditor.Load(indexPaths.Index1, isIndex2: false);
        var index2 = SqPackIndexEditor.Load(indexPaths.Index2, isIndex2: true);

        var indexDatCount = index1.GetDataFileCount();
        if (indexDatCount != index2.GetDataFileCount() ||
            indexDatCount is < 1 or > SqPackDataFileWriter.MaximumDataFileCount)
            throw new InvalidDataException("INDEX and INDEX2 disagree about the number of DAT files in this repository.");

        foreach (var entry in plan.Resources)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var index1HasResource = index1.TryGetDataOffset(entry.FullPath, out var index1Offset);
            var index2HasResource = index2.TryGetDataOffset(entry.FullPath, out var index2Offset);

            if (index1HasResource != index2HasResource)
                throw new InvalidDataException(
                    $"INDEX1 and INDEX2 are inconsistent for '{entry.FullPath}'. The resource exists in only one index; automatic repair is blocked.");

            // A path absent from both indexes is a new font resource. It will be
            // added to both indexes during staging. A zero offset is an existing
            // placeholder and can be replaced without validating an old DAT block.
            if (!index1HasResource || (index1Offset == 0 && index2Offset == 0))
                continue;

            if (index1Offset != index2Offset)
                throw new InvalidDataException(
                    $"INDEX and INDEX2 disagree about the current location of '{entry.FullPath}'.");

            var sourceDatId = index1.GetDataFileId(entry.FullPath);
            var sourceByteOffset = index1.GetDataByteOffset(entry.FullPath);
            ValidateOriginalResourceLocation(
                sqPackDirectory,
                sourceDatId,
                sourceByteOffset,
                entry.FullPath);
        }

        var dataTarget = SelectWritableDataFile(
            sqPackDirectory,
            indexDatCount,
            plan,
            payloads);
        var targets = GetTargetFiles(sqPackDirectory, dataTarget.DataFileId, dataTarget.DataFileCount);
        var appendedBytesEstimate = EstimateAppendedBytes(plan, payloads, dataTarget.Length);
        EnsureFreeSpace(sqPackDirectory, targets, appendedBytesEstimate);

        var transactionId = Guid.NewGuid().ToString("N");
        var backupDirectory = Path.Combine(sqPackDirectory, BackupFolderName, transactionId);
        Directory.CreateDirectory(backupDirectory);

        var manifest = CreateManifest(
            transactionId,
            gameDirectory,
            version,
            plan,
            backupDirectory,
            targets);

        var stagingPaths = CreateStagingPaths(targets, transactionId);
        var replaced = new List<string>();

        try
        {
            Report(progress, 0.02, "Backup", "Creating and verifying backups of DAT0, INDEX and INDEX2.");
            CreateVerifiedBackups(manifest, targets);
            manifest.Status = "Prepared";
            SaveManifest(manifest);

            cancellationToken.ThrowIfCancellationRequested();
            EnsureNoGameClientInstance();

            Report(
                progress,
                0.12,
                "Stage DAT",
                $"Appending font resources to DAT{dataTarget.DataFileId} without modifying original game DAT files.");
            var newOffsets = StageDataFile(
                targets.Data,
                stagingPaths.Data,
                dataTarget.DataFileId,
                dataTarget.Exists,
                plan,
                payloads,
                cancellationToken,
                progress);
            _ = SqPackDataFileWriter.Inspect(stagingPaths.Data, dataTarget.DataFileId);
            manifest.Status = "DataStaged";
            SaveManifest(manifest);

            Report(progress, 0.58, "Stage INDEX", "Updating DAT IDs, resource pointers, repository DAT count and SHA-1 digests.");
            var stagedIndex1 = SqPackIndexEditor.Load(targets.Index1, isIndex2: false);
            var stagedIndex2 = SqPackIndexEditor.Load(targets.Index2, isIndex2: true);
            stagedIndex1.SetDataFileCount(dataTarget.DataFileCount);
            stagedIndex2.SetDataFileCount(dataTarget.DataFileCount);
            foreach (var entry in plan.Resources)
            {
                var rawOffset = newOffsets[entry.FullPath];
                var index1HasResource = stagedIndex1.TryGetDataOffset(entry.FullPath, out _);
                var index2HasResource = stagedIndex2.TryGetDataOffset(entry.FullPath, out _);

                if (index1HasResource != index2HasResource)
                    throw new InvalidDataException(
                        $"INDEX1 and INDEX2 became inconsistent while staging '{entry.FullPath}'.");

                if (!index1HasResource)
                {
                    // New font resource: rebuild both sorted index segments and
                    // folder table, preserving their existing synonym/empty data.
                    stagedIndex1 = stagedIndex1.WithAddedDataOffset(
                        entry.FullPath,
                        rawOffset,
                        dataTarget.DataFileId);
                    stagedIndex2 = stagedIndex2.WithAddedDataOffset(
                        entry.FullPath,
                        rawOffset,
                        dataTarget.DataFileId);
                    continue;
                }

                var index1HasSynonym = stagedIndex1.HasSynonymEntry(entry.FullPath);
                var index2HasSynonym = stagedIndex2.HasSynonymEntry(entry.FullPath);

                // Keep INDEX1 and INDEX2 synonym updates paired, while writing
                // the physical DAT ID into the packed location bits 1-3.
                stagedIndex1.SetDataOffset(
                    entry.FullPath,
                    rawOffset,
                    dataTarget.DataFileId,
                    updatePrimaryEntry: !index1HasSynonym || index2HasSynonym);
                stagedIndex2.SetDataOffset(
                    entry.FullPath,
                    rawOffset,
                    dataTarget.DataFileId,
                    updatePrimaryEntry: !index2HasSynonym || index1HasSynonym);
            }

            WriteDurableFile(stagingPaths.Index1, stagedIndex1.ToArray());
            WriteDurableFile(stagingPaths.Index2, stagedIndex2.ToArray());

            manifest.Status = "Staged";
            foreach (var file in manifest.Files)
                file.StagedSha256 = ComputeSha256(stagingPaths.ForName(file.Name));
            SaveManifest(manifest);

            Report(progress, 0.72, "Verify staging", "Reading back every changed index pointer and DAT block.");
            VerifyStagedFiles(
                stagingPaths,
                targets,
                plan,
                payloads,
                newOffsets,
                dataTarget.DataFileId,
                cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();
            EnsureNoGameClientInstance();
            manifest.Status = "Applying";
            SaveManifest(manifest);

            Report(progress, 0.82, "Commit DAT", $"Replacing DAT{dataTarget.DataFileId} with the verified staging copy.");
            ReplaceFileAtomically(stagingPaths.Data, targets.Data);
            replaced.Add(targets.Data);
            manifest.Status = "DataCommitted";
            SaveManifest(manifest);
            _checkpoint?.Invoke("DataCommitted");

            cancellationToken.ThrowIfCancellationRequested();
            EnsureNoGameClientInstance();

            Report(progress, 0.89, "Commit INDEX", "Replacing INDEX and INDEX2 with their verified staging copies.");
            ReplaceFileAtomically(stagingPaths.Index1, targets.Index1);
            replaced.Add(targets.Index1);
            manifest.Status = "Index1Committed";
            SaveManifest(manifest);
            _checkpoint?.Invoke("Index1Committed");

            cancellationToken.ThrowIfCancellationRequested();
            EnsureNoGameClientInstance();

            ReplaceFileAtomically(stagingPaths.Index2, targets.Index2);
            replaced.Add(targets.Index2);
            manifest.Status = "Index2Committed";
            SaveManifest(manifest);
            _checkpoint?.Invoke("Index2Committed");

            Report(progress, 0.96, "Verify live files", "Verifying the live SqPack files against their staged SHA-256 values.");
            VerifyLiveHashes(manifest);
            VerifyLiveResourceOffsets(
                targets,
                plan,
                newOffsets,
                dataTarget.DataFileId,
                new FileInfo(targets.Data).Length);

            manifest.Status = "Committed";
            manifest.CompletedAtUtc = DateTimeOffset.UtcNow;
            SaveManifest(manifest);

            CleanupStaging(stagingPaths);
            Report(progress, 1.0, "Complete", "Font resources were applied. Restart FFXIV to load the updated resources.");

            return new SqPackFontTransactionResult(
                transactionId,
                gameDirectory,
                backupDirectory,
                version,
                plan.Resources.Count,
                new FileInfo(targets.Data).Length - dataTarget.Length,
                manifest.Status);
        }
        catch (Exception applyError)
        {
            if (replaced.Count > 0)
            {
                try
                {
                    manifest.Status = "RollingBack";
                    manifest.LastError = applyError.ToString();
                    SaveManifest(manifest);
                    RollbackReplacedFiles(manifest, replaced, progress);
                    manifest.Status = "RolledBack";
                    manifest.CompletedAtUtc = DateTimeOffset.UtcNow;
                    SaveManifest(manifest);
                }
                catch (Exception rollbackError)
                {
                    manifest.Status = "RollbackFailed";
                    manifest.LastError = applyError + Environment.NewLine + rollbackError;
                    SaveManifestBestEffort(manifest);
                    throw new AggregateException(
                        "SqPack writing failed and automatic rollback also failed. Keep the backup folder and do not launch FFXIV until recovery is completed.",
                        applyError,
                        rollbackError);
                }
            }
            else
            {
                manifest.Status = "StagingFailed";
                manifest.LastError = applyError.ToString();
                SaveManifestBestEffort(manifest);
            }

            CleanupStaging(stagingPaths);
            throw;
        }
    }

    public SqPackFontTransactionResult RestoreLatest(
        string gamePath,
        IProgress<SqPackFontWriteProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var gameDirectory = ResolveGameDirectory(gamePath);
        var currentVersion = ReadGameVersion(gameDirectory);
        var sqPackDirectory = Path.Combine(gameDirectory, "sqpack", "ffxiv");
        ValidateSqPackDirectory(sqPackDirectory);
        EnsureNoGameClientInstance();

        using var mutex = AcquireWriterMutex(sqPackDirectory);
        EnsureNoGameClientInstance();

        var backupRoot = Path.Combine(sqPackDirectory, BackupFolderName);
        if (!Directory.Exists(backupRoot))
            throw new DirectoryNotFoundException("No SqPack font backup exists for this game installation.");

        var manifests = Directory.EnumerateFiles(backupRoot, "transaction.json", SearchOption.AllDirectories)
            .Select(TryReadManifest)
            .Where(x => x is not null)
            .Cast<SqPackFontTransactionManifest>()
            .Where(x => string.Equals(x.GameDirectory, gameDirectory, StringComparison.OrdinalIgnoreCase))
            .Where(x => IsRestorableStatus(x.Status))
            .OrderByDescending(x => x.CreatedAtUtc)
            .ToArray();

        var manifest = manifests.FirstOrDefault()
            ?? throw new InvalidOperationException("There is no committed or recoverable SqPack font transaction to restore.");

        if (!string.Equals(manifest.GameVersion, currentVersion, StringComparison.Ordinal))
            throw new InvalidOperationException(
                $"The backup belongs to FFXIV version {manifest.GameVersion}, but this installation is now {currentVersion}. Restore was blocked to protect the updated game files.");

        var targets = GetTargetFilesForManifest(sqPackDirectory, manifest);
        ValidateIndexTargetFiles(new IndexTargets(targets.Index1, targets.Index2));
        ValidateManifestPaths(manifest, sqPackDirectory, targets);
        VerifyBackups(manifest);
        EnsureNoGameClientInstance();

        // Capture the complete pre-restore state, including whether a DAT file
        // existed before restoration. This makes a failed restore reversible
        // even when the transaction originally created a brand-new DAT.
        var rollbackFiles = new List<SqPackManifestFile>();
        foreach (var file in manifest.Files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var currentExists = File.Exists(file.TargetPath);
            var currentCopy = Path.Combine(manifest.BackupDirectory, file.Name + ".pre-restore");
            if (currentExists)
                File.Copy(file.TargetPath, currentCopy, overwrite: true);

            rollbackFiles.Add(new SqPackManifestFile
            {
                Name = file.Name + ".pre-restore",
                TargetPath = file.TargetPath,
                BackupPath = currentCopy,
                OriginalExists = currentExists,
                OriginalSha256 = currentExists ? ComputeSha256(file.TargetPath) : "",
                OriginalLength = currentExists ? new FileInfo(file.TargetPath).Length : 0,
                StagedSha256 = file.OriginalSha256
            });
        }

        var restored = new List<string>();
        var preservePreRestoreSnapshots = true;
        try
        {
            manifest.Status = "Restoring";
            SaveManifest(manifest);
            Report(progress, 0.1, "Restore", "Restoring the selected DAT file and both indexes.");

            foreach (var file in manifest.Files.OrderBy(x => RestoreOrder(x.Name)))
            {
                cancellationToken.ThrowIfCancellationRequested();
                EnsureNoGameClientInstance();

                if (file.OriginalExists)
                {
                    var stagedRestore = file.TargetPath + "." + manifest.TransactionId + ".restore";
                    File.Copy(file.BackupPath, stagedRestore, overwrite: true);
                    ReplaceFileAtomically(stagedRestore, file.TargetPath);
                }
                else
                {
                    TryDeleteFile(file.TargetPath);
                }

                restored.Add(file.TargetPath);
                manifest.Status = "RestoreProgress";
                SaveManifest(manifest);
                Report(
                    progress,
                    0.1 + (0.75 * restored.Count / manifest.Files.Count),
                    "Restore",
                    "Restored " + file.Name);
                _checkpoint?.Invoke("Restored:" + file.Name);
            }

            foreach (var file in manifest.Files)
            {
                if (file.OriginalExists)
                {
                    if (!File.Exists(file.TargetPath) ||
                        !string.Equals(ComputeSha256(file.TargetPath), file.OriginalSha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException($"Restored file hash does not match the verified backup: {file.Name}");
                }
                else if (File.Exists(file.TargetPath))
                {
                    throw new InvalidDataException($"Newly created DAT file was not removed during restore: {file.Name}");
                }
            }

            manifest.Status = "Restored";
            manifest.RestoredAtUtc = DateTimeOffset.UtcNow;
            SaveManifest(manifest);
            preservePreRestoreSnapshots = false;
            Report(progress, 1.0, "Complete", "Original SqPack files have been restored. Restart FFXIV.");
            return new SqPackFontTransactionResult(
                manifest.TransactionId,
                gameDirectory,
                manifest.BackupDirectory,
                manifest.GameVersion,
                manifest.Files.Count,
                0,
                manifest.Status);
        }
        catch (Exception restoreError)
        {
            if (restored.Count > 0)
            {
                try
                {
                    // Restore the full state captured immediately before this
                    // attempt, recreating or removing the selected DAT as needed.
                    foreach (var rollback in rollbackFiles)
                    {
                        if (rollback.OriginalExists)
                        {
                            var temp = rollback.TargetPath + "." + manifest.TransactionId + ".rollback";
                            File.Copy(rollback.BackupPath, temp, overwrite: true);
                            ReplaceFileAtomically(temp, rollback.TargetPath);
                        }
                        else
                        {
                            TryDeleteFile(rollback.TargetPath);
                        }
                    }

                    manifest.Status = "RestoreRolledBack";
                    manifest.LastError = restoreError.ToString();
                    SaveManifest(manifest);
                    preservePreRestoreSnapshots = false;
                }
                catch (Exception rollbackError)
                {
                    manifest.Status = "RestoreRollbackFailed";
                    manifest.LastError = restoreError + Environment.NewLine + rollbackError;
                    SaveManifestBestEffort(manifest);
                    throw new AggregateException(
                        "Font restore failed and could not return all files to their previous state. Keep the transaction folder and do not launch FFXIV.",
                        restoreError,
                        rollbackError);
                }
            }
            else
            {
                manifest.Status = "RestoreFailed";
                manifest.LastError = restoreError.ToString();
                SaveManifestBestEffort(manifest);
                preservePreRestoreSnapshots = false;
            }

            throw;
        }
        finally
        {
            if (!preservePreRestoreSnapshots)
            {
                foreach (var rollback in rollbackFiles)
                {
                    if (rollback.OriginalExists)
                        TryDeleteFile(rollback.BackupPath);
                }
            }
        }
    }

    public string? GetLatestBackupDirectory(string gamePath)
    {
        var gameDirectory = ResolveGameDirectory(gamePath);
        var sqPackDirectory = Path.Combine(gameDirectory, "sqpack", "ffxiv");
        var backupRoot = Path.Combine(sqPackDirectory, BackupFolderName);
        if (!Directory.Exists(backupRoot))
            return null;

        var manifests = Directory.EnumerateFiles(backupRoot, "transaction.json", SearchOption.AllDirectories)
            .Select(TryReadManifest)
            .Where(x => x is not null &&
                        string.Equals(x.GameDirectory, gameDirectory, StringComparison.OrdinalIgnoreCase) &&
                        IsRestorableStatus(x.Status))
            .Cast<SqPackFontTransactionManifest>()
            .OrderByDescending(x => x.CreatedAtUtc);

        foreach (var manifest in manifests)
        {
            var targets = GetTargetFilesForManifest(sqPackDirectory, manifest);
            ValidateManifestPaths(manifest, sqPackDirectory, targets);
            return manifest.BackupDirectory;
        }

        return null;
    }

    private SqPackFontTransactionManifest CreateManifest(
        string transactionId,
        string gameDirectory,
        string gameVersion,
        SqPackFontApplyPlan plan,
        string backupDirectory,
        TargetFiles targets)
    {
        var files = new[]
        {
            CreateManifestFile(targets.DataName, targets.Data, backupDirectory, targets.DataExists),
            CreateManifestFile(Index1FileName, targets.Index1, backupDirectory, originalExists: true),
            CreateManifestFile(Index2FileName, targets.Index2, backupDirectory, originalExists: true)
        }.ToList();

        return new SqPackFontTransactionManifest
        {
            TransactionId = transactionId,
            GameDirectory = gameDirectory,
            GameVersion = gameVersion,
            ProfileName = plan.ProfileName,
            PackageSha256 = plan.PackageSha256,
            CreatedAtUtc = DateTimeOffset.UtcNow,
            Status = "CreatingBackup",
            BackupDirectory = backupDirectory,
            Files = files
        };
    }

    private static SqPackManifestFile CreateManifestFile(
        string name,
        string target,
        string backupDirectory,
        bool originalExists) =>
        new()
        {
            Name = name,
            TargetPath = target,
            BackupPath = Path.Combine(backupDirectory, name + ".bak"),
            OriginalExists = originalExists
        };

    private static void CreateVerifiedBackups(SqPackFontTransactionManifest manifest, TargetFiles targets)
    {
        foreach (var file in manifest.Files)
        {
            if (!file.OriginalExists)
            {
                if (File.Exists(file.TargetPath))
                    throw new IOException($"{file.Name} appeared after target selection. Re-scan the SqPack repository and retry.");
                file.OriginalLength = 0;
                file.OriginalSha256 = "";
                continue;
            }

            if (!File.Exists(file.TargetPath))
                throw new FileNotFoundException("A required SqPack file is missing.", file.TargetPath);

            File.Copy(file.TargetPath, file.BackupPath, overwrite: false);
            file.OriginalLength = new FileInfo(file.TargetPath).Length;
            file.OriginalSha256 = ComputeSha256(file.TargetPath);
            var backupHash = ComputeSha256(file.BackupPath);
            if (!string.Equals(file.OriginalSha256, backupHash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Backup verification failed for {file.Name}.");

            if (new FileInfo(file.BackupPath).Length != file.OriginalLength)
                throw new InvalidDataException($"Backup size verification failed for {file.Name}.");
        }
    }

    private Dictionary<string, uint> StageDataFile(
        string originalDataPath,
        string stagedDataPath,
        byte dataFileId,
        bool originalExists,
        SqPackFontApplyPlan plan,
        IReadOnlyDictionary<string, byte[]> payloads,
        CancellationToken cancellationToken,
        IProgress<SqPackFontWriteProgress>? progress)
    {
        if (dataFileId >= SqPackDataFileWriter.MaximumDataFileCount)
            throw new ArgumentOutOfRangeException(nameof(dataFileId));

        if (originalExists)
        {
            if (!SqPackDataFileWriter.TryInspectWritable(originalDataPath, dataFileId, out _))
                throw new InvalidDataException(
                    $"DAT{dataFileId} is not a verified writable modded DAT. Original game DAT files are never extended.");
            File.Copy(originalDataPath, stagedDataPath, overwrite: false);
        }
        else
        {
            if (File.Exists(originalDataPath))
                throw new IOException($"DAT{dataFileId} appeared after target selection. Re-scan the SqPack repository and retry.");
            SqPackDataFileWriter.CreateNew(stagedDataPath, dataFileId);
        }

        var result = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
        var contentOffsets = new Dictionary<string, (byte[] Data, uint Offset)>(StringComparer.Ordinal);

        using var stream = new FileStream(
            stagedDataPath,
            FileMode.Open,
            FileAccess.ReadWrite,
            FileShare.None,
            bufferSize: 1024 * 1024,
            FileOptions.SequentialScan);

        stream.Position = stream.Length;
        var total = plan.Resources.Count;
        for (var index = 0; index < total; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var entry = plan.Resources[index];
            var payload = payloads[entry.FullPath];
            var payloadHash = Convert.ToHexString(SHA256.HashData(payload));
            if (contentOffsets.TryGetValue(payloadHash, out var existing))
            {
                if (!payload.AsSpan().SequenceEqual(existing.Data))
                    throw new InvalidDataException("A SHA-256 collision was detected between font resources.");
                result.Add(entry.FullPath, existing.Offset);
                continue;
            }

            var alignedStart = Align(stream.Position, SqPackDataFileWriter.DataAlignment);
            if (alignedStart != stream.Position)
                stream.Write(new byte[checked((int)(alignedStart - stream.Position))]);

            var start = stream.Position;
            if (start < SqPackDataFileWriter.DataStart || start % SqPackDataFileWriter.DataAlignment != 0)
                throw new InvalidDataException("The appended SqPack resource is not correctly aligned.");

            var rawOffset64 = checked((ulong)start / 8UL);
            if (rawOffset64 > 0x0FFFFFF0UL)
                throw new InvalidDataException($"DAT{dataFileId} has reached the maximum addressable SqPack resource offset.");

            var rawOffset = checked((uint)rawOffset64);
            stream.Write(payload);

            var paddedEnd = Align(stream.Position, SqPackDataFileWriter.DataAlignment);
            if (paddedEnd != stream.Position)
                stream.Write(new byte[checked((int)(paddedEnd - stream.Position))]);

            if (stream.Length > SqPackDataFileWriter.MaximumDataFileLength)
                throw new IOException($"DAT{dataFileId} would exceed the supported 2,000,000,000-byte data-file limit.");

            contentOffsets.Add(payloadHash, (payload, rawOffset));
            result.Add(entry.FullPath, rawOffset);
            Report(
                progress,
                0.12 + (0.36 * (index + 1) / total),
                "Stage DAT",
                $"Prepared {index + 1}/{total} in DAT{dataFileId}: {Path.GetFileName(entry.FullPath)}");
        }

        SqPackDataFileWriter.UpdateHeader(stream, dataFileId);
        return result;
    }

    private static void VerifyStagedFiles(
        StagingPaths staged,
        TargetFiles targets,
        SqPackFontApplyPlan plan,
        IReadOnlyDictionary<string, byte[]> payloads,
        IReadOnlyDictionary<string, uint> newOffsets,
        byte dataFileId,
        CancellationToken cancellationToken)
    {
        var index1 = SqPackIndexEditor.Load(staged.Index1, isIndex2: false);
        var index2 = SqPackIndexEditor.Load(staged.Index2, isIndex2: true);
        if (index1.GetDataFileCount() != targets.DataFileCount ||
            index2.GetDataFileCount() != targets.DataFileCount)
            throw new InvalidDataException("The staged INDEX/INDEX2 DAT file count does not match the repository.");

        var info = SqPackDataFileWriter.Inspect(staged.Data, dataFileId);
        if (info.DataFileId != dataFileId)
            throw new InvalidDataException("The staged DAT file identity changed unexpectedly.");

        using var data = new FileStream(staged.Data, FileMode.Open, FileAccess.Read, FileShare.Read);
        foreach (var entry in plan.Resources)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var actual1 = index1.GetDataOffset(entry.FullPath);
            var actual2 = index2.GetDataOffset(entry.FullPath);
            var expectedOffset = newOffsets[entry.FullPath];
            var expectedPacked = expectedOffset | ((uint)dataFileId << 1);

            if (actual1 != expectedPacked || actual2 != expectedPacked ||
                index1.GetDataFileId(entry.FullPath) != dataFileId ||
                index2.GetDataFileId(entry.FullPath) != dataFileId)
                throw new InvalidDataException(
                    $"The staged indexes do not resolve '{entry.FullPath}' to DAT{dataFileId}.");

            var dataOffset = index1.GetDataByteOffset(entry.FullPath);
            var payload = payloads[entry.FullPath];
            if (dataOffset < SqPackDataFileWriter.DataStart ||
                dataOffset > info.Length - payload.Length)
                throw new InvalidDataException(
                    $"The staged resource offset is outside DAT{dataFileId}: {entry.FullPath}.");

            data.Position = dataOffset;
            var actual = new byte[payload.Length];
            data.ReadExactly(actual);
            if (!actual.AsSpan().SequenceEqual(payload))
                throw new InvalidDataException(
                    $"The staged DAT{dataFileId} resource did not match its TTMP2 payload: {entry.FullPath}.");
        }
    }

    private static void VerifyLiveHashes(SqPackFontTransactionManifest manifest)
    {
        foreach (var file in manifest.Files)
        {
            if (!string.Equals(ComputeSha256(file.TargetPath), file.StagedSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"The live SqPack file failed SHA-256 verification: {file.Name}");
        }
    }

    private static void VerifyLiveResourceOffsets(
        TargetFiles targets,
        SqPackFontApplyPlan plan,
        IReadOnlyDictionary<string, uint> offsets,
        byte dataFileId,
        long dataLength)
    {
        var index1 = SqPackIndexEditor.Load(targets.Index1, isIndex2: false);
        var index2 = SqPackIndexEditor.Load(targets.Index2, isIndex2: true);

        foreach (var entry in plan.Resources)
        {
            var expectedPacked = offsets[entry.FullPath] | ((uint)dataFileId << 1);
            var offset1 = index1.GetDataOffset(entry.FullPath);
            var offset2 = index2.GetDataOffset(entry.FullPath);
            var byteOffset = index1.GetDataByteOffset(entry.FullPath);

            if (offset1 != expectedPacked || offset2 != expectedPacked ||
                index1.GetDataFileId(entry.FullPath) != dataFileId ||
                index2.GetDataFileId(entry.FullPath) != dataFileId ||
                byteOffset < SqPackDataFileWriter.DataStart ||
                byteOffset >= dataLength)
            {
                throw new InvalidDataException(
                    $"The live SqPack indexes do not resolve '{entry.FullPath}' to DAT{dataFileId}.");
            }
        }
    }

    private static void RollbackReplacedFiles(
        SqPackFontTransactionManifest manifest,
        IReadOnlyCollection<string> replaced,
        IProgress<SqPackFontWriteProgress>? progress)
    {
        foreach (var file in manifest.Files.Where(x => replaced.Contains(x.TargetPath, StringComparer.OrdinalIgnoreCase)))
        {
            if (file.OriginalExists)
            {
                if (!File.Exists(file.BackupPath) ||
                    !string.Equals(ComputeSha256(file.BackupPath), file.OriginalSha256, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException($"Cannot rollback because the verified backup is missing or corrupted: {file.Name}");
                }

                var rollbackPath = file.TargetPath + "." + manifest.TransactionId + ".rollback";
                File.Copy(file.BackupPath, rollbackPath, overwrite: true);
                ReplaceFileAtomically(rollbackPath, file.TargetPath);
            }
            else
            {
                TryDeleteFile(file.TargetPath);
            }

            Report(progress, 0.95, "Rollback", "Restored original state for " + file.Name);
        }

        foreach (var file in manifest.Files)
        {
            if (file.OriginalExists)
            {
                if (!File.Exists(file.TargetPath) ||
                    !string.Equals(ComputeSha256(file.TargetPath), file.OriginalSha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"Rollback verification failed for {file.Name}.");
            }
            else if (File.Exists(file.TargetPath))
            {
                throw new InvalidDataException($"Rollback did not remove newly created file {file.Name}.");
            }
        }
    }

    private static void ValidatePlanAndPayloads(
        SqPackFontApplyPlan plan,
        IReadOnlyDictionary<string, byte[]> payloads)
    {
        if (string.IsNullOrWhiteSpace(plan.ProfileId) ||
            string.IsNullOrWhiteSpace(plan.ProfileName) ||
            !Regex.IsMatch(plan.PackageSha256, "^[0-9A-Fa-f]{64}$"))
        {
            throw new InvalidDataException("The TTMP2 font apply plan metadata is invalid.");
        }

        if (plan.Resources.Count == 0 || plan.Resources.Count > 512)
            throw new InvalidDataException("The font apply plan contains an unsupported number of resources.");

        if (payloads.Count != plan.Resources.Count)
            throw new InvalidDataException("The font payload set does not match the selected apply plan.");

        var duplicatePaths = plan.Resources
            .GroupBy(x => x.FullPath, StringComparer.OrdinalIgnoreCase)
            .Where(x => x.Count() != 1)
            .Select(x => x.Key)
            .ToArray();
        if (duplicatePaths.Length > 0)
            throw new InvalidDataException("The apply plan contains duplicate resource targets.");

        foreach (var entry in plan.Resources)
        {
            var path = NormalizeFontPath(entry.FullPath);
            if (!string.Equals(path, entry.FullPath.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"The resource path is not canonical: {entry.FullPath}.");

            var datBase = ParseDatFileBase(entry.DatFile);
            if (!datBase.Equals(DataFileBase, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(
                    $"This SqPack font writer only supports the common/font repository {DataFileBase}. The package requests {entry.DatFile}.");

            if (!payloads.TryGetValue(entry.FullPath, out var payload) || payload is null)
                throw new InvalidDataException($"The payload for '{entry.FullPath}' is missing.");
            if (payload.Length <= 0 || payload.LongLength > MaximumSingleResourceBytes ||
                payload.LongLength != entry.ModSize)
            {
                throw new InvalidDataException($"The TTMP2 payload size is invalid for '{entry.FullPath}'.");
            }

            ValidateSqPackResourceBlock(entry.FullPath, payload);
        }
    }

    private static string NormalizeFontPath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var normalized = path.Replace('\\', '/').Trim('/');
        if (normalized.Contains("..", StringComparison.Ordinal) ||
            normalized.StartsWith("/", StringComparison.Ordinal) ||
            !normalized.StartsWith("common/font/", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"Only safe common/font resources can be applied: '{path}'.");
        }

        var extension = Path.GetExtension(normalized);
        if (!extension.Equals(".fdt", StringComparison.OrdinalIgnoreCase) &&
            !extension.Equals(".tex", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"The font writer only accepts FDT and TEX resources: '{path}'.");
        }

        return normalized.ToLowerInvariant();
    }

    private static string ParseDatFileBase(string datFile)
    {
        if (string.IsNullOrWhiteSpace(datFile))
            throw new InvalidDataException("The TTMP2 resource has no DAT identity.");

        var value = datFile.Trim();
        var match = Regex.Match(
            value,
            "^(?<base>[0-9A-Fa-f]{6})(?:\\.win32\\.dat(?<number>[0-7]))?$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!match.Success)
            throw new InvalidDataException($"The TTMP2 DAT identifier is invalid: '{datFile}'.");

        // The TTMP2 DAT suffix identifies the source container, not the
        // destination. The apply transaction resolves the live INDEX DAT ID
        // and chooses a safe writable DAT independently.
        return match.Groups["base"].Value.ToLowerInvariant();
    }

    private static void ValidateSqPackResourceBlock(string path, byte[] payload)
    {
        if (payload.Length < 128 || payload.Length % SqPackAlignment != 0)
            throw new InvalidDataException($"The SqPack payload for '{path}' is not 128-byte aligned.");

        var headerLength = ReadUInt32(payload, 0);
        var contentType = ReadUInt32(payload, 4);
        var uncompressedSize = ReadUInt32(payload, 8);
        if (headerLength < 24 || headerLength > payload.Length || headerLength % SqPackAlignment != 0 ||
            uncompressedSize == 0)
        {
            throw new InvalidDataException($"The SqPack payload header is invalid for '{path}'.");
        }

        // Reuse one bounded buffer for every block in this resource. TEX files
        // can contain hundreds of thousands of small parts; allocating a large
        // buffer for each part would create severe GC pressure during import.
        var inflateBuffer = new byte[8192];

        if (path.EndsWith(".fdt", StringComparison.OrdinalIgnoreCase))
        {
            if (contentType != 2)
                throw new InvalidDataException($"The FDT payload is not a SqPack Type 2 block: '{path}'.");

            var blockCount = ReadUInt32(payload, 20);
            if (blockCount == 0 || blockCount > 100_000 || 24L + blockCount * 8L > headerLength)
                throw new InvalidDataException($"The FDT block table is invalid: '{path}'.");

            long decompressedTotal = 0;
            var seenOffsets = new HashSet<uint>();
            for (var i = 0; i < blockCount; i++)
            {
                var tableEntry = checked(24 + (int)i * 8);
                var relativeOffset = ReadUInt32(payload, tableEntry);
                if (!seenOffsets.Add(relativeOffset))
                    throw new InvalidDataException($"The FDT block table contains duplicate offsets: '{path}'.");

                var blockOffset64 = (long)headerLength + relativeOffset;
                if (blockOffset64 < headerLength || blockOffset64 > payload.Length - 16)
                    throw new InvalidDataException($"An FDT block header is outside the payload: '{path}'.");

                var blockOffset = checked((int)blockOffset64);
                var blockHeaderSize = ReadUInt32(payload, blockOffset);
                var compressedSize = ReadUInt32(payload, blockOffset + 8);
                var blockSize = ReadUInt32(payload, blockOffset + 12);

                if (blockHeaderSize < 16 || blockHeaderSize % 8 != 0 ||
                    compressedSize == 0 || blockSize == 0 ||
                    blockSize > MaximumUncompressedBlockBytes)
                {
                    throw new InvalidDataException($"An FDT compressed block header is invalid: '{path}'.");
                }

                var storedSize = compressedSize == 32000 ? blockSize : compressedSize;
                var dataOffset64 = blockOffset64 + blockHeaderSize;
                if (dataOffset64 + storedSize > payload.LongLength)
                    throw new InvalidDataException($"An FDT compressed block is outside the payload: '{path}'.");

                ValidateSqPackBlockPayload(
                    payload,
                    checked((int)dataOffset64),
                    compressedSize,
                    blockSize,
                    inflateBuffer,
                    path,
                    "FDT");

                decompressedTotal += blockSize;
            }

            if (decompressedTotal != uncompressedSize)
                throw new InvalidDataException($"The FDT block sizes do not match the declared file size: '{path}'.");
            return;
        }

        if (contentType != 4)
            throw new InvalidDataException($"The TEX payload is not a SqPack Type 4 block: '{path}'.");

        var mipCount = ReadUInt32(payload, 20);
        if (mipCount == 0 || mipCount > 32 || 24L + mipCount * 20L > headerLength)
            throw new InvalidDataException($"The TEX mipmap table is invalid: '{path}'.");

        var mipInfosOffset = 24;
        var sizeTableOffset = checked(24 + (int)mipCount * 20);
        var totalParts = 0L;
        var mipRecords = new List<(uint Offset, uint CompressedSize, uint UncompressedSize, uint FirstPart, uint PartCount)>();

        for (var i = 0; i < mipCount; i++)
        {
            var offset = checked(mipInfosOffset + (int)i * 20);
            var record = (
                Offset: ReadUInt32(payload, offset),
                CompressedSize: ReadUInt32(payload, offset + 4),
                UncompressedSize: ReadUInt32(payload, offset + 8),
                FirstPart: ReadUInt32(payload, offset + 12),
                PartCount: ReadUInt32(payload, offset + 16));
            if (record.Offset < 80 || record.CompressedSize == 0 ||
                record.UncompressedSize == 0 || record.PartCount == 0)
            {
                throw new InvalidDataException($"A TEX mipmap descriptor is invalid: '{path}'.");
            }

            totalParts += record.PartCount;
            if (totalParts > 100_000)
                throw new InvalidDataException($"The TEX block table is unreasonably large: '{path}'.");
            mipRecords.Add(record);
        }

        if ((long)sizeTableOffset + totalParts * 2 > headerLength)
            throw new InvalidDataException($"The TEX compressed-size table exceeds its header: '{path}'.");

        foreach (var mip in mipRecords)
        {
            if ((long)mip.FirstPart + mip.PartCount > totalParts ||
                (long)headerLength + mip.Offset + mip.CompressedSize > payload.Length)
            {
                throw new InvalidDataException($"A TEX mipmap data range is outside its payload: '{path}'.");
            }

            long compressedTotal = 0;
            long decompressedTotal = 0;
            var partOffset64 = (long)headerLength + mip.Offset;
            for (var i = 0; i < mip.PartCount; i++)
            {
                var sizeTableEntry = checked(sizeTableOffset + ((int)mip.FirstPart + (int)i) * 2);
                var paddedPartSize = ReadUInt16(payload, sizeTableEntry);
                if (paddedPartSize < 16 || partOffset64 + paddedPartSize > payload.LongLength)
                    throw new InvalidDataException($"A TEX compressed part is outside the payload: '{path}'.");

                var partOffset = checked((int)partOffset64);
                var blockHeaderSize = ReadUInt32(payload, partOffset);
                var compressedSize = ReadUInt32(payload, partOffset + 8);
                var blockSize = ReadUInt32(payload, partOffset + 12);
                if (blockHeaderSize < 16 || blockHeaderSize > paddedPartSize ||
                    blockHeaderSize % 8 != 0 || compressedSize == 0 || blockSize == 0 ||
                    blockSize > MaximumUncompressedBlockBytes)
                {
                    throw new InvalidDataException($"A TEX compressed part header is invalid: '{path}'.");
                }

                var storedSize = compressedSize == 32000 ? blockSize : compressedSize;
                if ((long)blockHeaderSize + storedSize > paddedPartSize)
                    throw new InvalidDataException($"A TEX compressed part payload exceeds its padded part: '{path}'.");

                ValidateSqPackBlockPayload(
                    payload,
                    checked(partOffset + (int)blockHeaderSize),
                    compressedSize,
                    blockSize,
                    inflateBuffer,
                    path,
                    "TEX");

                compressedTotal += paddedPartSize;
                decompressedTotal += blockSize;
                partOffset64 += paddedPartSize;
            }

            if (compressedTotal != mip.CompressedSize)
                throw new InvalidDataException($"The TEX mipmap block lengths do not match the declared size: '{path}'.");
            if (decompressedTotal != mip.UncompressedSize)
                throw new InvalidDataException($"The TEX decompressed part sizes do not match the declared mipmap size: '{path}'.");
        }
    }

    private const uint MaximumUncompressedBlockBytes = 64 * 1024 * 1024;

    private static void ValidateSqPackBlockPayload(
        byte[] payload,
        int dataOffset,
        uint compressedSize,
        uint expectedUncompressedSize,
        byte[] inflateBuffer,
        string path,
        string resourceKind)
    {
        if (compressedSize == 32000)
        {
            // SqPack uses 32000 as the marker for an uncompressed block.
            // The block data is copied as-is and its stored size equals the
            // declared uncompressed size.
            if ((long)dataOffset + expectedUncompressedSize > payload.LongLength)
                throw new InvalidDataException(
                    $"The uncompressed {resourceKind} block is outside the payload: '{path}'.");
            return;
        }

        if (compressedSize == 0 || compressedSize > int.MaxValue ||
            dataOffset < 0 || (long)dataOffset + compressedSize > payload.LongLength)
        {
            throw new InvalidDataException(
                $"The compressed {resourceKind} block range is invalid: '{path}'.");
        }

        try
        {
            // The compressed size in a SqPack block header excludes the
            // padding recorded by the enclosing FDT/TEX table.
            using var compressedStream = new MemoryStream(
                payload,
                dataOffset,
                checked((int)compressedSize),
                writable: false,
                publiclyVisible: true);
            using var decompressor = new DeflateStream(
                compressedStream,
                CompressionMode.Decompress,
                leaveOpen: false);

            long decompressedLength = 0;
            int read;
            while ((read = decompressor.Read(inflateBuffer, 0, inflateBuffer.Length)) > 0)
            {
                decompressedLength += read;
                if (decompressedLength > expectedUncompressedSize)
                {
                    throw new InvalidDataException(
                        $"The {resourceKind} block expands beyond its declared size: '{path}'.");
                }
            }

            if (decompressedLength != expectedUncompressedSize)
            {
                throw new InvalidDataException(
                    $"The {resourceKind} block expands to {decompressedLength} bytes; " +
                    $"its header declares {expectedUncompressedSize}: '{path}'.");
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException)
        {
            throw new InvalidDataException(
                $"The compressed {resourceKind} block is not a valid raw DEFLATE stream: '{path}'.",
                ex);
        }
    }

    private static long EstimateAppendedBytes(
        SqPackFontApplyPlan plan,
        IReadOnlyDictionary<string, byte[]> payloads,
        long dataLength)
    {
        var uniqueHashes = new HashSet<string>(StringComparer.Ordinal);
        long cursor = dataLength;
        foreach (var entry in plan.Resources)
        {
            var payload = payloads[entry.FullPath];
            var hash = Convert.ToHexString(SHA256.HashData(payload));
            if (!uniqueHashes.Add(hash))
                continue;

            cursor = Align(cursor, SqPackDataFileWriter.DataAlignment);
            cursor = Align(checked(cursor + payload.LongLength), SqPackDataFileWriter.DataAlignment);
        }

        return cursor - dataLength;
    }

    private static void EnsureFreeSpace(string sqPackDirectory, TargetFiles targets, long appendedBytes)
    {
        var dataBytes = targets.DataExists ? new FileInfo(targets.Data).Length : SqPackDataFileWriter.DataStart;
        var originalBytes = dataBytes +
                            new FileInfo(targets.Index1).Length +
                            new FileInfo(targets.Index2).Length;
        // One verified backup set, one complete staging set, appended data,
        // plus a reserve for the transaction journal and filesystem metadata.
        var required = checked(originalBytes * 2 + appendedBytes + 128L * 1024 * 1024);
        var driveRoot = Path.GetPathRoot(sqPackDirectory)
            ?? throw new InvalidOperationException("Unable to determine the FFXIV installation volume.");
        var freeSpace = new DriveInfo(driveRoot).AvailableFreeSpace;

        if (freeSpace < required)
            throw new IOException(
                $"There is not enough free space for a verified multi-DAT transaction. Required approximately {required / (1024 * 1024)} MB, available {freeSpace / (1024 * 1024)} MB.");
    }

    private static void ValidateSqPackDirectory(string path)
    {
        if (!Directory.Exists(path))
            throw new DirectoryNotFoundException(
                "The selected FFXIV installation does not contain game/sqpack/ffxiv.");
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidOperationException("The FFXIV SqPack directory cannot be a symbolic link or reparse point.");
    }

    private static IndexTargets GetIndexTargetPaths(string sqPackDirectory) =>
        new(
            Path.Combine(sqPackDirectory, Index1FileName),
            Path.Combine(sqPackDirectory, Index2FileName));

    private static void ValidateIndexTargetFiles(IndexTargets targets)
    {
        foreach (var path in new[] { targets.Index1, targets.Index2 })
        {
            if (!File.Exists(path))
                throw new FileNotFoundException("A required FFXIV SqPack index file is missing.", path);
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("SqPack index files cannot be symbolic links or reparse points.");
        }
    }

    private static TargetFiles GetTargetFiles(
        string sqPackDirectory,
        byte dataFileId,
        uint dataFileCount)
    {
        if (dataFileId >= SqPackDataFileWriter.MaximumDataFileCount)
            throw new ArgumentOutOfRangeException(nameof(dataFileId));
        if (dataFileCount is < 1 or > SqPackDataFileWriter.MaximumDataFileCount ||
            dataFileCount <= dataFileId)
            throw new ArgumentOutOfRangeException(nameof(dataFileCount));

        var dataPath = SqPackDataFileWriter.GetPath(sqPackDirectory, dataFileId);
        var indexes = GetIndexTargetPaths(sqPackDirectory);
        return new TargetFiles(
            dataPath,
            dataFileId,
            File.Exists(dataPath),
            dataFileCount,
            indexes.Index1,
            indexes.Index2);
    }

    private static TargetFiles GetTargetFilesForManifest(
        string sqPackDirectory,
        SqPackFontTransactionManifest manifest)
    {
        var dataFiles = manifest.Files
            .Where(x => Regex.IsMatch(x.Name, "^000000\\.win32\\.dat[0-7]$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            .ToArray();
        if (dataFiles.Length != 1)
            throw new InvalidDataException("The SqPack backup journal must contain exactly one valid DAT target.");

        var id = checked((byte)(dataFiles[0].Name[^1] - '0'));
        var indexes = GetIndexTargetPaths(sqPackDirectory);
        var dataPath = SqPackDataFileWriter.GetPath(sqPackDirectory, id);
        return new TargetFiles(
            dataPath,
            id,
            File.Exists(dataPath),
            1,
            indexes.Index1,
            indexes.Index2);
    }

    private static DataTarget SelectWritableDataFile(
        string sqPackDirectory,
        uint indexDataFileCount,
        SqPackFontApplyPlan plan,
        IReadOnlyDictionary<string, byte[]> payloads)
    {
        if (indexDataFileCount is < 1 or > SqPackDataFileWriter.MaximumDataFileCount)
            throw new InvalidDataException("The SqPack index contains an unsupported DAT file count.");

        var candidates = new List<DataTarget>();
        var highestExisting = -1;
        for (byte id = 0; id < SqPackDataFileWriter.MaximumDataFileCount; id++)
        {
            var path = SqPackDataFileWriter.GetPath(sqPackDirectory, id);
            if (!File.Exists(path))
                continue;

            highestExisting = id;
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                continue;

            if (!SqPackDataFileWriter.TryInspectWritable(path, id, out var info) || info is null)
                continue;

            var estimated = EstimateAppendedBytes(plan, payloads, info.Length);
            if (info.Length + estimated > SqPackDataFileWriter.MaximumDataFileLength)
                continue;

            candidates.Add(new DataTarget(
                id,
                path,
                Exists: true,
                info.Length,
                Math.Max(indexDataFileCount, (uint)id + 1u)));
        }

        // Prefer the first suitable marked modded DAT. Never append to a
        // vanilla or unknown-format DAT file.
        var existingModded = candidates.OrderBy(x => x.DataFileId).FirstOrDefault();
        if (existingModded is not null)
            return existingModded;

        // Match TexTools' strategy: create a fresh DAT after the highest
        // existing DAT number, while respecting the INDEX DAT-count field.
        var nextId = Math.Max((int)indexDataFileCount, highestExisting + 1);
        while (nextId < SqPackDataFileWriter.MaximumDataFileCount &&
               File.Exists(SqPackDataFileWriter.GetPath(sqPackDirectory, (byte)nextId)))
            nextId++;

        if (nextId >= SqPackDataFileWriter.MaximumDataFileCount)
            throw new IOException("All eight SqPack DAT slots are occupied and no verified modded DAT has enough free space.");

        var targetId = checked((byte)nextId);
        var targetPath = SqPackDataFileWriter.GetPath(sqPackDirectory, targetId);
        var required = EstimateAppendedBytes(plan, payloads, SqPackDataFileWriter.DataStart);
        if (SqPackDataFileWriter.DataStart + required > SqPackDataFileWriter.MaximumDataFileLength)
            throw new IOException($"The selected font package does not fit in a single new DAT{targetId} file.");

        return new DataTarget(
            targetId,
            targetPath,
            Exists: false,
            SqPackDataFileWriter.DataStart,
            Math.Max(indexDataFileCount, (uint)targetId + 1u));
    }

    private static void ValidateOriginalResourceLocation(
        string sqPackDirectory,
        byte dataFileId,
        long byteOffset,
        string resourcePath)
    {
        if (dataFileId >= SqPackDataFileWriter.MaximumDataFileCount)
            throw new InvalidDataException($"The resource '{resourcePath}' refers to an unsupported DAT ID {dataFileId}.");

        var path = SqPackDataFileWriter.GetPath(sqPackDirectory, dataFileId);
        if (!File.Exists(path))
            throw new FileNotFoundException(
                $"The INDEX entry for '{resourcePath}' points to missing DAT{dataFileId}.", path);
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidOperationException($"DAT{dataFileId} cannot be a symbolic link or reparse point.");

        var length = new FileInfo(path).Length;
        if (byteOffset < SqPackDataFileWriter.DataStart ||
            byteOffset % 8 != 0 ||
            byteOffset > length - 24)
            throw new InvalidDataException(
                $"The INDEX entry for '{resourcePath}' points outside DAT{dataFileId}.");

        using var stream = File.OpenRead(path);
        stream.Position = byteOffset;
        Span<byte> resourceHeader = stackalloc byte[24];
        stream.ReadExactly(resourceHeader);

        var headerSize = BinaryPrimitives.ReadUInt32LittleEndian(resourceHeader[..4]);
        var resourceType = BinaryPrimitives.ReadUInt32LittleEndian(resourceHeader.Slice(4, 4));
        var uncompressedSize = BinaryPrimitives.ReadUInt32LittleEndian(resourceHeader.Slice(8, 4));
        var blockCount = BinaryPrimitives.ReadUInt32LittleEndian(resourceHeader.Slice(20, 4));

        var blockTableBytes = resourceType switch
        {
            // Type 1 has no block table. It is a placeholder entry, not a
            // compressed resource. The live client DAT uses a 0x80-byte header.
            1u => 24L,
            2u => 24L + (long)blockCount * 8L,
            4u => 24L + (long)blockCount * 20L,
            _ => long.MaxValue
        };

        // SqPack Type 1 is the documented Empty Placeholder storage type.
        // In retail DAT files it is represented by a 0x80-byte header, zero
        // uncompressed bytes and zero data blocks. The 0x0C field is unknown
        // for this type and must not be interpreted as a block size.
        var validEmptyType1 = resourceType == 1u &&
                              headerSize >= 0x80 &&
                              uncompressedSize == 0 &&
                              blockCount == 0;

        // Type 2 also has a valid empty form for optional, unpopulated assets.
        var validEmptyType2 = resourceType == 2u &&
                              uncompressedSize == 0 &&
                              blockCount == 0;

        var validEmptyResource = validEmptyType1 || validEmptyType2;
        var invalidBlockTable =
            blockTableBytes > headerSize ||
            (resourceType == 2u && blockCount > 8192) ||
            (!validEmptyResource && blockCount == 0);

        if (headerSize is < 0x80 or > 64 * 1024 ||
            headerSize % 8 != 0 ||
            resourceType is not (1u or 2u or 4u) ||
            (uncompressedSize == 0 && !validEmptyResource) ||
            byteOffset > length - headerSize ||
            invalidBlockTable)
        {
            throw new InvalidDataException(
                $"The resource header for '{resourcePath}' is invalid at DAT{dataFileId}+0x{byteOffset:X} " +
                $"(type={resourceType}, header=0x{headerSize:X}, size={uncompressedSize}, blocks={blockCount}).");
        }
    }

    private static bool IsAnyGameClientRunning()
    {
        try
        {
            foreach (var name in new[] { "ffxiv_dx11", "ffxiv" })
            {
                var processes = Process.GetProcessesByName(name);
                try
                {
                    if (processes.Length > 0)
                        return true;
                }
                finally
                {
                    foreach (var process in processes)
                        process.Dispose();
                }
            }

            return false;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                "Unable to verify whether FFXIV is running. SqPack writes are blocked for safety.", ex);
        }
    }

    private void EnsureNoGameClientInstance()
    {
        try
        {
            if (_isGameRunning())
                throw new InvalidOperationException("Close every FFXIV client before applying or restoring font resources.");
        }
        catch (InvalidOperationException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                "Unable to verify the FFXIV process state. SqPack writes are blocked for safety.", ex);
        }
    }

    private static string ResolveGameDirectory(string gamePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gamePath);
        var fullPath = Path.GetFullPath(gamePath.Trim().Trim('"'));

        if (File.Exists(Path.Combine(fullPath, "ffxiv_dx11.exe")))
            return fullPath;

        var nestedGame = Path.Combine(fullPath, "game");
        if (File.Exists(Path.Combine(nestedGame, "ffxiv_dx11.exe")))
            return nestedGame;

        throw new DirectoryNotFoundException(
            "Select the FFXIV game folder or its parent installation folder. The folder must contain ffxiv_dx11.exe.");
    }

    private static string ReadGameVersion(string gameDirectory)
    {
        var path = Path.Combine(gameDirectory, "ffxivgame.ver");
        if (!File.Exists(path))
            throw new FileNotFoundException("The FFXIV game version file is missing.", path);

        var value = File.ReadAllText(path).Trim();
        if (value.Length is < 4 or > 128 || value.Any(char.IsControl))
            throw new InvalidDataException("The FFXIV game version file is malformed.");
        return value;
    }

    private static WriterMutexLease AcquireWriterMutex(string sqPackDirectory)
    {
        var nameHash = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(
            Path.GetFullPath(sqPackDirectory).ToLowerInvariant())))[..24];
        var mutex = new Mutex(initiallyOwned: false, "Local\\FFXIVLauncherEnhancer.SqPack." + nameHash);
        try
        {
            if (!mutex.WaitOne(TimeSpan.Zero))
            {
                mutex.Dispose();
                throw new InvalidOperationException("Another SqPack transaction is already running for this FFXIV installation.");
            }

            return new WriterMutexLease(mutex);
        }
        catch (AbandonedMutexException)
        {
            // WaitOne throws after granting ownership of an abandoned mutex.
            try { mutex.ReleaseMutex(); }
            finally { mutex.Dispose(); }

            throw new InvalidOperationException(
                "A previous SqPack transaction ended unexpectedly. Do not apply more fonts until the backup journal has been reviewed.");
        }
    }

    private sealed class WriterMutexLease : IDisposable
    {
        private Mutex? _mutex;

        public WriterMutexLease(Mutex mutex) => _mutex = mutex;

        public void Dispose()
        {
            var mutex = Interlocked.Exchange(ref _mutex, null);
            if (mutex is null)
                return;

            try { mutex.ReleaseMutex(); }
            finally { mutex.Dispose(); }
        }
    }

    private static StagingPaths CreateStagingPaths(TargetFiles targets, string id) =>
        new(
            targets.Data + "." + id + ".stage",
            targets.DataName,
            targets.Index1 + "." + id + ".stage",
            targets.Index2 + "." + id + ".stage");

    private static void ReplaceFileAtomically(string stagedPath, string targetPath)
    {
        if (!File.Exists(stagedPath))
            throw new FileNotFoundException("The staged SqPack file is missing.", stagedPath);

        if (File.Exists(targetPath))
            File.Replace(stagedPath, targetPath, destinationBackupFileName: null, ignoreMetadataErrors: true);
        else
            File.Move(stagedPath, targetPath);
    }

    private static void WriteDurableFile(string path, byte[] bytes)
    {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        stream.Write(bytes);
        stream.Flush(flushToDisk: true);
    }

    private static void CreateStagedIndexFile(string path, SqPackIndexEditor editor) =>
        WriteDurableFile(path, editor.ToArray());

    private static void SaveManifest(SqPackFontTransactionManifest manifest)
    {
        var path = Path.Combine(manifest.BackupDirectory, "transaction.json");
        var temporary = path + ".tmp";
        var bytes = JsonSerializer.SerializeToUtf8Bytes(manifest, JsonOptions);
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            stream.Write(bytes);
            stream.Flush(flushToDisk: true);
        }
        File.Move(temporary, path, overwrite: true);
    }

    private static void SaveManifestBestEffort(SqPackFontTransactionManifest manifest)
    {
        try { SaveManifest(manifest); }
        catch { /* Preserve the original transaction failure. */ }
    }

    private static SqPackFontTransactionManifest? TryReadManifest(string path)
    {
        try
        {
            return JsonSerializer.Deserialize<SqPackFontTransactionManifest>(
                File.ReadAllText(path), JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    private static void ValidateManifestPaths(
        SqPackFontTransactionManifest manifest,
        string sqPackDirectory,
        TargetFiles targets)
    {
        if (!Guid.TryParseExact(manifest.TransactionId, "N", out _))
            throw new InvalidDataException("The SqPack backup journal has an invalid transaction ID.");

        var expectedBackupDirectory = Path.GetFullPath(Path.Combine(
            sqPackDirectory, BackupFolderName, manifest.TransactionId));
        if (!string.Equals(
                Path.GetFullPath(manifest.BackupDirectory),
                expectedBackupDirectory,
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("The SqPack backup journal points outside its transaction directory.");
        }

        var expectedTargets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [targets.DataName] = Path.GetFullPath(targets.Data),
            [Index1FileName] = Path.GetFullPath(targets.Index1),
            [Index2FileName] = Path.GetFullPath(targets.Index2)
        };

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in manifest.Files)
        {
            if (!expectedTargets.TryGetValue(file.Name, out var expectedTarget) ||
                !seen.Add(file.Name) ||
                !string.Equals(Path.GetFullPath(file.TargetPath), expectedTarget, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("The SqPack backup journal contains an unexpected or duplicate target path.");
            }

            var expectedBackup = Path.GetFullPath(Path.Combine(
                expectedBackupDirectory, file.Name + ".bak"));
            if (!string.Equals(
                    Path.GetFullPath(file.BackupPath),
                    expectedBackup,
                    StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("The SqPack backup journal contains an unsafe backup path.");
            }
        }

        if (seen.Count != expectedTargets.Count)
            throw new InvalidDataException("The SqPack backup journal does not contain the selected DAT file and both indexes.");
    }

    private static void VerifyBackups(SqPackFontTransactionManifest manifest)
    {
        if (manifest.Files.Count != 3)
            throw new InvalidDataException("The SqPack backup journal does not contain the selected DAT file and both indexes.");

        foreach (var file in manifest.Files)
        {
            if (!file.OriginalExists)
            {
                if (File.Exists(file.BackupPath))
                    throw new InvalidDataException($"The journal marks {file.Name} as newly created but a backup unexpectedly exists.");
                continue;
            }

            if (!File.Exists(file.BackupPath) ||
                new FileInfo(file.BackupPath).Length != file.OriginalLength ||
                !string.Equals(ComputeSha256(file.BackupPath), file.OriginalSha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"The backup for {file.Name} is missing, incomplete or corrupted.");
            }
        }
    }

    private static string ComputeSha256(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static long Align(long value, int alignment)
    {
        var remainder = value % alignment;
        return remainder == 0 ? value : checked(value + alignment - remainder);
    }

    private static uint ReadUInt32(byte[] data, int offset) =>
        BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset, 4));

    private static ushort ReadUInt16(byte[] data, int offset) =>
        BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset, 2));

    private static bool IsRestorableStatus(string status) =>
        status is "Committed" or
            "RollbackFailed" or
            "RollingBack" or
            "Applying" or
            "DataCommitted" or
            "Index1Committed" or
            "Index2Committed" or
            "RestoreFailed" or
            "Restoring" or
            "RestoreProgress" or
            "RestoreRolledBack" or
            "RestoreRollbackFailed";

    private static int RestoreOrder(string name) =>
        Regex.IsMatch(name, "^000000\\.win32\\.dat[0-7]$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) ? 0 :
        name.Equals(Index1FileName, StringComparison.OrdinalIgnoreCase) ? 1 : 2;

    private static void CleanupStaging(StagingPaths paths)
    {
        TryDeleteFile(paths.Data);
        TryDeleteFile(paths.Index1);
        TryDeleteFile(paths.Index2);
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch { /* Best effort cleanup. */ }
    }

    private static void Report(
        IProgress<SqPackFontWriteProgress>? progress,
        double percent,
        string stage,
        string message) =>
        progress?.Report(new SqPackFontWriteProgress(
            Math.Clamp(percent, 0, 1), stage, message));

    private sealed record IndexTargets(string Index1, string Index2);

    private sealed record DataTarget(
        byte DataFileId,
        string Path,
        bool Exists,
        long Length,
        uint DataFileCount);

    private sealed record TargetFiles(
        string Data,
        byte DataFileId,
        bool DataExists,
        uint DataFileCount,
        string Index1,
        string Index2)
    {
        public string DataName => Path.GetFileName(Data);
    }

    private sealed record StagingPaths(
        string Data,
        string DataName,
        string Index1,
        string Index2)
    {
        public string ForName(string name) => name.Equals(DataName, StringComparison.OrdinalIgnoreCase)
            ? Data
            : name.Equals(Index1FileName, StringComparison.OrdinalIgnoreCase) ? Index1
            : name.Equals(Index2FileName, StringComparison.OrdinalIgnoreCase) ? Index2
            : throw new InvalidDataException("Unknown staged SqPack filename.");
    }
}

public sealed class SqPackFontTransactionManifest
{
    public string TransactionId { get; set; } = "";
    public string GameDirectory { get; set; } = "";
    public string GameVersion { get; set; } = "";
    public string ProfileName { get; set; } = "";
    public string PackageSha256 { get; set; } = "";
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset? CompletedAtUtc { get; set; }
    public DateTimeOffset? RestoredAtUtc { get; set; }
    public string Status { get; set; } = "";
    public string BackupDirectory { get; set; } = "";
    public string? LastError { get; set; }
    public List<SqPackManifestFile> Files { get; set; } = [];
}

public sealed class SqPackManifestFile
{
    public string Name { get; set; } = "";
    public string TargetPath { get; set; } = "";
    public string BackupPath { get; set; } = "";
    public bool OriginalExists { get; set; } = true;
    public long OriginalLength { get; set; }
    public string OriginalSha256 { get; set; } = "";
    public string StagedSha256 { get; set; } = "";
}
