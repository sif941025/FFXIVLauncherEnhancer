using FFXIVLauncherEnhancer.Services;

public static class CharacterSyncServiceTests
{
    public static int Run()
    {
        var failures = 0;
        var root = Path.Combine(Path.GetTempPath(), "EnhancerCharacterSyncTests-" + Guid.NewGuid().ToString("N"));
        var storage = Path.Combine(root, "storage");
        var data = Path.Combine(root, "data");
        var sourceId = "FFXIV_CHR" + new string('A', 32);
        var targetId = "FFXIV_CHR" + new string('B', 32);
        var source = Path.Combine(data, sourceId);
        var target = Path.Combine(data, targetId);

        try
        {
            Directory.CreateDirectory(source);
            Directory.CreateDirectory(target);
            File.WriteAllText(Path.Combine(source, "ADDON.DAT"), "source-hud");
            File.WriteAllText(Path.Combine(source, "HOTBAR.DAT"), "source-hotbars");
            File.WriteAllText(Path.Combine(source, "KEYBIND.DAT"), "source-keys");
            File.WriteAllText(Path.Combine(target, "ADDON.DAT"), "target-hud");
            File.WriteAllText(Path.Combine(target, "KEYBIND.DAT"), "target-keys");

            var service = new CharacterSyncService(storage);
            var snapshot = service.CreateSnapshot(data, sourceId,
                ["ADDON.DAT", "HOTBAR.DAT", "KEYBIND.DAT", "NOT_ALLOWED.DAT"]);
            Assert(snapshot.FileCount == 3, "snapshot only captures supported files", ref failures);
            Assert(File.Exists(Path.Combine(snapshot.Location, "manifest.json")), "snapshot writes a manifest", ref failures);
            var snapshotFiles = service.GetSnapshotFileNames(snapshot.Location);
            Assert(snapshotFiles.Count == 3 && snapshotFiles.Contains("ADDON.DAT") &&
                   snapshotFiles.Contains("HOTBAR.DAT") && snapshotFiles.Contains("KEYBIND.DAT"),
                "snapshot API returns exact captured files", ref failures);

            var missingSourceRejected = false;
            try
            {
                service.CreateSnapshot(data, sourceId, ["ADDON.DAT", "COMMON.DAT"]);
            }
            catch (FileNotFoundException)
            {
                missingSourceRejected = true;
            }
            Assert(missingSourceRejected, "snapshot creation rejects missing selected source files", ref failures);
            Assert(service.GetLatestSnapshotDirectory(sourceId) == snapshot.Location,
                "failed snapshot creation preserves the previous valid snapshot", ref failures);

            var mismatchRejected = false;
            try
            {
                service.ApplySnapshot(snapshot.Location, data, targetId, ["ADDON.DAT", "MACRO.DAT"]);
            }
            catch (InvalidOperationException)
            {
                mismatchRejected = true;
            }
            Assert(mismatchRejected, "apply rejects selected files missing from source snapshot", ref failures);
            Assert(File.ReadAllText(Path.Combine(target, "ADDON.DAT")) == "target-hud", "incomplete selection does not partially modify target", ref failures);

            var applied = service.ApplySnapshot(snapshot.Location, data, targetId,
                ["ADDON.DAT", "HOTBAR.DAT", "KEYBIND.DAT"]);
            Assert(applied.FileCount == 3, "apply copies all selected snapshot files", ref failures);
            Assert(File.ReadAllText(Path.Combine(target, "ADDON.DAT")) == "source-hud", "apply overwrites target HUD", ref failures);
            Assert(File.ReadAllText(Path.Combine(target, "HOTBAR.DAT")) == "source-hotbars", "apply creates missing target hotbar data", ref failures);
            Assert(File.ReadAllText(Path.Combine(target, "KEYBIND.DAT")) == "source-keys", "apply overwrites target keybinds", ref failures);
            Assert(Directory.Exists(applied.BackupPath), "apply creates a target backup", ref failures);

            var restored = service.RestoreLatestBackup(data, targetId);
            Assert(restored.FileCount == 3, "restore reports restored and removed files", ref failures);
            Assert(File.ReadAllText(Path.Combine(target, "ADDON.DAT")) == "target-hud", "restore returns original target HUD", ref failures);
            Assert(!File.Exists(Path.Combine(target, "HOTBAR.DAT")), "restore removes files that did not exist before apply", ref failures);
            Assert(File.ReadAllText(Path.Combine(target, "KEYBIND.DAT")) == "target-keys", "restore returns original target keybinds", ref failures);

            var nestedSource = Path.Combine(source, "log");
            Directory.CreateDirectory(nestedSource);
            File.WriteAllText(Path.Combine(nestedSource, "chat-history.txt"), "source-chat-history");
            File.WriteAllText(Path.Combine(source, "GS.DAT"), "source-unknown-data");
            File.WriteAllText(Path.Combine(target, "target-only.txt"), "preserve-me");

            var fullSnapshot = service.CreateFullFolderSnapshot(data, sourceId);
            Assert(service.IsFullFolderSnapshot(fullSnapshot.Location), "full-folder snapshot is marked as a complete folder snapshot", ref failures);
            var fullFiles = service.GetSnapshotFileNames(fullSnapshot.Location);
            Assert(fullFiles.Contains("log/chat-history.txt") && fullFiles.Contains("GS.DAT"),
                "full-folder snapshot includes nested and unknown files", ref failures);
            Assert(service.GetSnapshotDirectoryNames(fullSnapshot.Location).Contains("log"),
                "full-folder snapshot records subdirectories", ref failures);

            var preview = service.GetFullFolderSnapshotPreview(fullSnapshot.Location, data, [targetId]);
            var addonPreview = preview.Files.Single(file => file.RelativePath == "ADDON.DAT");
            var goldSaucerPreview = preview.Files.Single(file => file.RelativePath == "GS.DAT");
            Assert(preview.Files.Count == fullFiles.Count && preview.AvailableTargetCount == 1,
                "file preview lists every source file and counts available target folders", ref failures);
            Assert(addonPreview.ExistingTargetCount == 1 && goldSaucerPreview.ExistingTargetCount == 0,
                "file preview distinguishes files to overwrite from files to create", ref failures);

            File.WriteAllText(Path.Combine(target, "ADDON.DAT"), "target-hud-before-full-sync");
            var fullApplied = service.ApplyFullFolderSnapshot(fullSnapshot.Location, data, targetId);
            Assert(File.ReadAllText(Path.Combine(target, "ADDON.DAT")) == "source-hud",
                "full-folder sync overwrites matching target files", ref failures);
            Assert(File.ReadAllText(Path.Combine(target, "log", "chat-history.txt")) == "source-chat-history",
                "full-folder sync copies nested folders including chat history", ref failures);
            Assert(File.ReadAllText(Path.Combine(target, "GS.DAT")) == "source-unknown-data",
                "full-folder sync copies unknown DAT files", ref failures);
            Assert(File.ReadAllText(Path.Combine(target, "target-only.txt")) == "preserve-me",
                "full-folder sync preserves target-only files like Explorer folder copy", ref failures);
            Assert(Directory.Exists(fullApplied.BackupPath), "full-folder sync creates a complete target backup", ref failures);

            File.WriteAllText(Path.Combine(target, "post-sync.txt"), "remove-on-restore");
            var fullRestored = service.RestoreLatestBackup(data, targetId);
            Assert(File.ReadAllText(Path.Combine(target, "ADDON.DAT")) == "target-hud-before-full-sync",
                "full-folder restore returns overwritten target files", ref failures);
            Assert(!File.Exists(Path.Combine(target, "GS.DAT")) && !File.Exists(Path.Combine(target, "post-sync.txt")),
                "full-folder restore removes files introduced after the backup", ref failures);
            Assert(File.ReadAllText(Path.Combine(target, "target-only.txt")) == "preserve-me",
                "full-folder restore preserves original target-only files", ref failures);

            Directory.CreateDirectory(Path.Combine(target, "log"));
            File.WriteAllText(Path.Combine(target, "GS.DAT"), "target-gold-saucer");
            File.WriteAllText(Path.Combine(target, "log", "chat-history.txt"), "target-chat-history");
            var selectiveApplied = service.ApplyFullFolderSnapshot(
                fullSnapshot.Location, data, targetId, ["ADDON.DAT"]);
            Assert(File.ReadAllText(Path.Combine(target, "ADDON.DAT")) == "source-hud",
                "selective full-folder apply copies the checked file", ref failures);
            Assert(File.ReadAllText(Path.Combine(target, "GS.DAT")) == "target-gold-saucer" &&
                   File.ReadAllText(Path.Combine(target, "log", "chat-history.txt")) == "target-chat-history",
                "unchecked root and nested files remain unchanged on the target", ref failures);
            Assert(Directory.Exists(selectiveApplied.BackupPath),
                "selective file sync still creates a complete target backup", ref failures);

            _ = service.RestoreLatestBackup(data, targetId);
            Assert(File.ReadAllText(Path.Combine(target, "ADDON.DAT")) == "target-hud-before-full-sync" &&
                   File.ReadAllText(Path.Combine(target, "GS.DAT")) == "target-gold-saucer" &&
                   File.ReadAllText(Path.Combine(target, "log", "chat-history.txt")) == "target-chat-history",
                "restore returns every file to its exact pre-selective-sync state", ref failures);

            var sameCharacterRejected = false;
            try
            {
                service.ApplySnapshot(snapshot.Location, data, sourceId, ["KEYBIND.DAT"]);
            }
            catch (InvalidOperationException)
            {
                sameCharacterRejected = true;
            }
            Assert(sameCharacterRejected, "apply rejects source and target being the same character", ref failures);

            var outsideRootRejected = false;
            try
            {
                service.ApplySnapshot(Path.Combine(root, "outside"), data, targetId, ["KEYBIND.DAT"]);
            }
            catch (Exception)
            {
                outsideRootRejected = true;
            }
            Assert(outsideRootRejected, "apply rejects snapshots outside managed storage", ref failures);

            Console.WriteLine();
            Console.WriteLine($"Character Sync checks: {35 - failures}/35 passed.");
            return failures;
        }
        catch (Exception ex)
        {
            Console.WriteLine("FAIL  Character Sync test setup: " + ex);
            return failures + 1;
        }
        finally
        {
            try { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
            catch { }
        }
    }

    private static void Assert(bool condition, string name, ref int failures)
    {
        Console.WriteLine($"{(condition ? "PASS" : "FAIL")}  {name}");
        if (!condition)
            failures++;
    }
}
