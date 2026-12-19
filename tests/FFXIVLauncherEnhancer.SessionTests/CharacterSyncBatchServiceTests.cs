using FFXIVLauncherEnhancer.Models;
using FFXIVLauncherEnhancer.Services;

public static class CharacterSyncBatchServiceTests
{
    public static int Run()
    {
        var failures = 0;
        var root = Path.Combine(Path.GetTempPath(), "EnhancerCharacterSyncBatchTests-" + Guid.NewGuid().ToString("N"));
        var data = Path.Combine(root, "data");
        var storage = Path.Combine(root, "storage");
        var sourceId = "FFXIV_CHR" + new string('A', 32);
        var targetAId = "FFXIV_CHR" + new string('B', 32);
        var targetBId = "FFXIV_CHR" + new string('C', 32);
        var targetCId = "FFXIV_CHR" + new string('D', 32);

        try
        {
            var source = Path.Combine(data, sourceId);
            var targetA = Path.Combine(data, targetAId);
            var targetB = Path.Combine(data, targetBId);
            Directory.CreateDirectory(source);
            Directory.CreateDirectory(targetA);
            Directory.CreateDirectory(targetB);
            Directory.CreateDirectory(Path.Combine(source, "log"));
            File.WriteAllText(Path.Combine(source, "ADDON.DAT"), "master-v1");
            File.WriteAllText(Path.Combine(source, "HOTBAR.DAT"), "master-hotbars");
            File.WriteAllText(Path.Combine(source, "log", "chat.txt"), "master-chat");
            File.WriteAllText(Path.Combine(targetA, "ADDON.DAT"), "old-a");
            File.WriteAllText(Path.Combine(targetB, "ADDON.DAT"), "old-b");

            var targetAConfig = new CharacterSyncTarget { FolderId = targetAId, AutoSyncEnabled = true };
            var targetBConfig = new CharacterSyncTarget { FolderId = targetBId, AutoSyncEnabled = false };
            var missingTargetConfig = new CharacterSyncTarget { FolderId = targetCId, AutoSyncEnabled = true };
            var batch = new CharacterSyncBatchService(new CharacterSyncService(storage));

            var partial = batch.SyncEnabledTargets(data, sourceId,
                [targetAConfig, targetBConfig, missingTargetConfig]);

            Check("enabled targets are attempted even when a later target is missing",
                partial.Targets.Count == 2 && partial.SuccessCount == 1 && partial.FailureCount == 1, ref failures);
            Check("the disabled target is not part of automatic synchronization",
                partial.Targets.All(x => !string.Equals(x.FolderId, targetBId, StringComparison.OrdinalIgnoreCase)), ref failures);
            Check("the first enabled target receives the master files",
                File.ReadAllText(Path.Combine(targetA, "ADDON.DAT")) == "master-v1" &&
                File.ReadAllText(Path.Combine(targetA, "log", "chat.txt")) == "master-chat", ref failures);
            Check("each successful target receives its own full backup",
                partial.Targets.First(x => x.FolderId == targetAId).BackupPath is { } backup && Directory.Exists(backup), ref failures);
            Check("successful targets record their last-sync timestamp",
                targetAConfig.LastSyncedUtc is not null, ref failures);
            Check("failed targets do not record a successful sync timestamp",
                missingTargetConfig.LastSyncedUtc is null, ref failures);

            Directory.CreateDirectory(Path.Combine(data, targetCId));
            File.WriteAllText(Path.Combine(data, targetCId, "ADDON.DAT"), "old-c");
            File.WriteAllText(Path.Combine(source, "ADDON.DAT"), "master-v2");
            var complete = batch.SyncEnabledTargets(data, sourceId,
                [targetAConfig, targetBConfig, missingTargetConfig]);

            Check("a new batch captures current master data instead of reusing an old snapshot",
                File.ReadAllText(Path.Combine(targetA, "ADDON.DAT")) == "master-v2" &&
                File.ReadAllText(Path.Combine(data, targetCId, "ADDON.DAT")) == "master-v2", ref failures);
            Check("all enabled targets can be synchronized in one operation",
                complete.Success && complete.SuccessCount == 2 && complete.TotalFilesCopied >= 4, ref failures);
            Check("disabled targets remain untouched by batch synchronization",
                File.ReadAllText(Path.Combine(targetB, "ADDON.DAT")) == "old-b", ref failures);

            File.WriteAllText(Path.Combine(targetA, "HOTBAR.DAT"), "target-local-hotbars");
            File.WriteAllText(Path.Combine(targetA, "log", "chat.txt"), "target-local-chat");
            File.WriteAllText(Path.Combine(source, "ADDON.DAT"), "master-v3");
            var selective = batch.SyncEnabledTargets(
                data, sourceId, [targetAConfig, targetBConfig], ["ADDON.DAT"]);
            Check("batch sync copies only the saved selected file list",
                selective.Success && selective.TotalFilesCopied == 1 &&
                File.ReadAllText(Path.Combine(targetA, "ADDON.DAT")) == "master-v3",
                ref failures);
            Check("batch sync leaves unchecked hotbars and chat history untouched",
                File.ReadAllText(Path.Combine(targetA, "HOTBAR.DAT")) == "target-local-hotbars" &&
                File.ReadAllText(Path.Combine(targetA, "log", "chat.txt")) == "target-local-chat",
                ref failures);

            var beforeInvalidSelection = File.ReadAllText(Path.Combine(targetA, "ADDON.DAT"));
            var invalidSelectionRejected = false;
            try
            {
                batch.SyncTargets(data, sourceId, [targetAConfig], ["missing/not-in-source.dat"]);
            }
            catch (InvalidOperationException)
            {
                invalidSelectionRejected = true;
            }
            Check("a selection with no files in the source is rejected before target changes",
                invalidSelectionRejected &&
                File.ReadAllText(Path.Combine(targetA, "ADDON.DAT")) == beforeInvalidSelection,
                ref failures);

            var sourceAsTarget = new CharacterSyncTarget { FolderId = sourceId, AutoSyncEnabled = true };
            var sameSourceBatch = batch.SyncTargets(data, sourceId, [sourceAsTarget, targetAConfig]);
            Check("the master folder cannot overwrite itself and other targets still run",
                sameSourceBatch.FailureCount == 1 && sameSourceBatch.SuccessCount == 1, ref failures);

            Console.WriteLine();
            Console.WriteLine($"Character Sync batch checks: {13 - failures}/13 passed.");
            return failures;
        }
        catch (Exception ex)
        {
            Console.WriteLine("FAIL  Character Sync batch test setup: " + ex);
            return failures + 1;
        }
        finally
        {
            try { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
            catch { }
        }
    }

    private static void Check(string name, bool passed, ref int failures)
    {
        Console.WriteLine($"{(passed ? "PASS" : "FAIL")}  {name}");
        if (!passed)
            failures++;
    }
}