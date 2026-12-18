using FFXIVLauncherEnhancer.Models;

namespace FFXIVLauncherEnhancer.Services;

/// <summary>
/// Creates one fresh full-folder snapshot from the selected master character, then applies it
/// independently to each explicit target. Each target receives its own complete backup and
/// rollback boundary; a failed target does not prevent later targets from being attempted.
/// </summary>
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
        IEnumerable<CharacterSyncTarget> targets) =>
        SyncTargets(dataDirectory, sourceFolderId, targets.Where(target => target.AutoSyncEnabled));

    public CharacterSyncBatchResult SyncTargets(
        string dataDirectory,
        string sourceFolderId,
        IEnumerable<CharacterSyncTarget> targets)
    {
        ArgumentNullException.ThrowIfNull(targets);

        var selectedTargets = targets
            .Where(target => target is not null)
            .GroupBy(target => target.FolderId?.Trim() ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToList();

        if (selectedTargets.Count == 0)
            throw new InvalidOperationException("No character sync targets were selected.");

        var source = _characterSync.FindCharacterFolder(dataDirectory, sourceFolderId);
        var snapshot = _characterSync.CreateFullFolderSnapshot(dataDirectory, source.Id);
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

            if (string.Equals(source.Id, targetId, StringComparison.OrdinalIgnoreCase))
            {
                results.Add(new CharacterSyncTargetResult(targetId, false, 0, null,
                    "The master character cannot also be a sync target."));
                continue;
            }

            try
            {
                var applied = _characterSync.ApplyFullFolderSnapshot(snapshot.Location, dataDirectory, targetId);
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

        return new CharacterSyncBatchResult(source.Id, snapshot.Location, results);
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