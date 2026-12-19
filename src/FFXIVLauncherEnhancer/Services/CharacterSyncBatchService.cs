using FFXIVLauncherEnhancer.Models;

namespace FFXIVLauncherEnhancer.Services;

public sealed class CharacterSyncBatchService
{
    private readonly CharacterSyncService _characterSync;

    public CharacterSyncBatchService(CharacterSyncService? characterSync = null)
    {
        _characterSync = characterSync ?? new CharacterSyncService();
    }

    public CharacterSyncBatchResult SyncEnabledTargets(
        string dataDirectory,
        string sourceFolderId,
        IEnumerable<CharacterSyncTarget> targets,
        IEnumerable<string>? selectedFileNames = null) =>
        SyncTargets(
            dataDirectory,
            sourceFolderId,
            targets.Where(target => target.AutoSyncEnabled),
            selectedFileNames);

    public CharacterSyncBatchResult SyncTargets(
        string dataDirectory,
        string sourceFolderId,
        IEnumerable<CharacterSyncTarget> targets,
        IEnumerable<string>? selectedFileNames = null)
    {
        var selectedTargets = NormalizeTargets(targets);
        if (selectedTargets.Count == 0)
            throw new InvalidOperationException("No character sync targets were selected.");

        var source = _characterSync.FindCharacterFolder(dataDirectory, sourceFolderId);
        var snapshot = _characterSync.CreateFullFolderSnapshot(dataDirectory, source.Id);
        return SyncSnapshotTargets(snapshot.Location, dataDirectory, selectedTargets, selectedFileNames);
    }

    public CharacterSyncBatchResult SyncSnapshotTargets(
        string snapshotDirectory,
        string dataDirectory,
        IEnumerable<CharacterSyncTarget> targets,
        IEnumerable<string>? selectedFileNames = null)
    {
        var selectedTargets = NormalizeTargets(targets);
        if (selectedTargets.Count == 0)
            throw new InvalidOperationException("No character sync targets were selected.");

        var sourceId = _characterSync.GetFullFolderSnapshotSourceFolderId(snapshotDirectory);
        var availableFiles = _characterSync.GetSnapshotFileNames(snapshotDirectory);
        var availableFileSet = new HashSet<string>(availableFiles, StringComparer.OrdinalIgnoreCase);

        // An automatic-sync preference can outlive a source file. Ignore stale
        // saved paths, but fail before touching any target if none remain.
        var filesToCopy = selectedFileNames is null
            ? availableFiles
            : selectedFileNames
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Select(name => name.Trim().Replace('\\', '/'))
                .Where(availableFileSet.Contains)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToList();

        if (filesToCopy.Count == 0)
            throw new InvalidOperationException(
                "None of the saved selected files exist in the current master character snapshot. Open Character Sync and choose the files to copy.");

        var results = new List<CharacterSyncTargetResult>(selectedTargets.Count);

        foreach (var target in selectedTargets)
        {
            var targetId = target.FolderId?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(targetId))
            {
                results.Add(new CharacterSyncTargetResult(targetId, false, 0, null,
                    "The target character folder ID is empty."));
                continue;
            }

            if (string.Equals(sourceId, targetId, StringComparison.OrdinalIgnoreCase))
            {
                results.Add(new CharacterSyncTargetResult(targetId, false, 0, null,
                    "The master character cannot also be a sync target."));
                continue;
            }

            try
            {
                var applied = _characterSync.ApplyFullFolderSnapshot(
                    snapshotDirectory,
                    dataDirectory,
                    targetId,
                    filesToCopy);
                target.LastSyncedUtc = DateTimeOffset.UtcNow;
                results.Add(new CharacterSyncTargetResult(
                    targetId,
                    true,
                    applied.FileCount,
                    applied.BackupPath,
                    null));
            }
            catch (Exception ex)
            {
                results.Add(new CharacterSyncTargetResult(targetId, false, 0, null, ex.Message));
            }
        }

        return new CharacterSyncBatchResult(sourceId, snapshotDirectory, results);
    }

    private static List<CharacterSyncTarget> NormalizeTargets(IEnumerable<CharacterSyncTarget> targets)
    {
        ArgumentNullException.ThrowIfNull(targets);
        return targets
            .Where(target => target is not null)
            .GroupBy(target => target.FolderId?.Trim() ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToList();
    }
}

public sealed record CharacterSyncTargetResult(
    string FolderId,
    bool Success,
    int FileCount,
    string? BackupPath,
    string? Error);

public sealed record CharacterSyncBatchResult(
    string SourceFolderId,
    string SnapshotDirectory,
    IReadOnlyList<CharacterSyncTargetResult> Targets)
{
    public int SuccessCount => Targets.Count(target => target.Success);
    public int FailureCount => Targets.Count(target => !target.Success);
    public int TotalFilesCopied => Targets.Sum(target => target.FileCount);
    public bool Success => Targets.Count > 0 && FailureCount == 0;
}
