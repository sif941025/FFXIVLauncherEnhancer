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
            Console.WriteLine($"Character Sync checks: {18 - failures}/18 passed.");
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
