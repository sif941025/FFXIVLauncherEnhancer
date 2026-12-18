using FFXIVLauncherEnhancer.Models;
using FFXIVLauncherEnhancer.Services;

public static class CharacterSyncSettingsMigrationTests
{
    public static int Run()
    {
        var failures = 0;

        var legacy = new AppSettings
        {
            CharacterSyncSourceFolderId = "FFXIV_CHR_MASTER",
            CharacterFolderLabels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["FFXIV_CHR_ALT_A"] = "Alt A",
                ["FFXIV_CHR_ALT_B"] = "Alt B"
            },
            CharacterSyncAccountMappings =
            [
                new() { AccountId = "account-one", TargetFolderId = "FFXIV_CHR_ALT_A" },
                new() { AccountId = "account-two", TargetFolderId = "FFXIV_CHR_ALT_A" },
                new() { AccountId = "account-three", TargetFolderId = "FFXIV_CHR_ALT_B" },
                new() { AccountId = "account-four", TargetFolderId = "FFXIV_CHR_MASTER" }
            ]
        };

        var migrated = CharacterSyncSettingsMigration.MigrateLegacyAccountMappings(legacy);
        Check("legacy account mappings migrate to a unique target-folder list", migrated &&
            legacy.CharacterSyncTargets.Count == 2, ref failures);
        Check("legacy automatic-sync intent is preserved for the migrated target list",
            legacy.CharacterSyncAutoSyncBeforeLaunch, ref failures);
        Check("migrated targets are enabled for automatic sync",
            legacy.CharacterSyncTargets.All(target => target.AutoSyncEnabled), ref failures);
        Check("the master character is not imported as its own target",
            legacy.CharacterSyncTargets.All(target => target.FolderId != legacy.CharacterSyncSourceFolderId), ref failures);
        Check("legacy account mappings are cleared after migration",
            legacy.CharacterSyncAccountMappings.Count == 0, ref failures);
        Check("friendly folder labels remain independent and unchanged",
            legacy.CharacterFolderLabels["FFXIV_CHR_ALT_A"] == "Alt A" &&
            legacy.CharacterFolderLabels["FFXIV_CHR_ALT_B"] == "Alt B", ref failures);
        Check("migration is idempotent",
            !CharacterSyncSettingsMigration.MigrateLegacyAccountMappings(legacy) &&
            legacy.CharacterSyncTargets.Count == 2, ref failures);

        var configured = new AppSettings
        {
            CharacterSyncAutoSyncBeforeLaunch = false,
            CharacterSyncTargets =
            [
                new CharacterSyncTarget { FolderId = "FFXIV_CHR_EXISTING", AutoSyncEnabled = false }
            ],
            CharacterSyncAccountMappings =
            [
                new() { AccountId = "old-account", TargetFolderId = "FFXIV_CHR_MIGRATED" },
                new() { AccountId = "old-account-2", TargetFolderId = "FFXIV_CHR_EXISTING" }
            ]
        };
        CharacterSyncSettingsMigration.MigrateLegacyAccountMappings(configured);
        Check("migration merges missing legacy targets without duplicating configured targets",
            configured.CharacterSyncTargets.Count == 2, ref failures);
        Check("migration preserves a previously disabled target",
            configured.CharacterSyncTargets.Single(x => x.FolderId == "FFXIV_CHR_EXISTING").AutoSyncEnabled == false, ref failures);
        Check("migration does not override a user's existing global opt-out",
            !configured.CharacterSyncAutoSyncBeforeLaunch, ref failures);

        var fresh = new AppSettings();
        Check("fresh settings do not opt into launch-time sync",
            !CharacterSyncSettingsMigration.MigrateLegacyAccountMappings(fresh) &&
            !fresh.CharacterSyncAutoSyncBeforeLaunch, ref failures);

        Console.WriteLine();
        Console.WriteLine($"Character Sync settings migration checks: {11 - failures}/11 passed.");
        return failures;

        void Check(string name, bool passed)
        {
            Console.WriteLine($"{(passed ? "PASS" : "FAIL")}  {name}");
            if (!passed)
                failures++;
        }
    }
}