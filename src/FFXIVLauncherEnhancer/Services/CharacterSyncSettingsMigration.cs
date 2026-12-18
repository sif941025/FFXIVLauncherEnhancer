using FFXIVLauncherEnhancer.Models;

namespace FFXIVLauncherEnhancer.Services;

/// <summary>
/// Migrates the previous per-XIVLauncher-account mappings to explicit character-folder targets.
/// The new system deliberately no longer depends on launcher account or remembered character identity.
/// </summary>
public static class CharacterSyncSettingsMigration
{
    public static bool MigrateLegacyAccountMappings(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        settings.CharacterSyncTargets ??= [];
        settings.CharacterSyncAccountMappings ??= [];
        settings.CharacterFolderLabels ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (settings.CharacterSyncAccountMappings.Count == 0)
            return false;

        var hadConfiguredTargets = settings.CharacterSyncTargets.Count > 0;
        var addedAny = false;

        foreach (var mapping in settings.CharacterSyncAccountMappings)
        {
            var folderId = mapping.TargetFolderId?.Trim();
            if (string.IsNullOrWhiteSpace(folderId) ||
                string.Equals(folderId, settings.CharacterSyncSourceFolderId, StringComparison.OrdinalIgnoreCase))
                continue;

            if (settings.CharacterSyncTargets.Any(target =>
                    string.Equals(target.FolderId, folderId, StringComparison.OrdinalIgnoreCase)))
                continue;

            settings.CharacterSyncTargets.Add(new CharacterSyncTarget
            {
                FolderId = folderId,
                AutoSyncEnabled = true
            });
            addedAny = true;
        }

        // Previous account mappings opted users into automatic sync. Preserve that intent only
        // when this is their first migration to the target-list model.
        if (!hadConfiguredTargets && addedAny)
            settings.CharacterSyncAutoSyncBeforeLaunch = true;

        settings.CharacterSyncAccountMappings.Clear();
        return true;
    }
}