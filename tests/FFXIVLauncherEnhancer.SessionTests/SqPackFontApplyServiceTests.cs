using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using FFXIVLauncherEnhancer.Services;

public static class SqPackFontApplyServiceTests
{
    public static int Run()
    {
        var failures = 0;
        var assertions = 0;
        var root = Path.Combine(
            Path.GetTempPath(),
            "FFXIVLauncherEnhancer-SqPackApplyTests",
            Guid.NewGuid().ToString("N"));

        try
        {
            Directory.CreateDirectory(root);

            Check("FFXIV common/font CRC matches the known index hash",
                SqPackIndexEditor.ComputePathHash("common/font") == 1713442675u);
            Check("FFXIV FDT filename CRC matches the known index hash",
                SqPackIndexEditor.ComputePathHash("axis_12.fdt") == 2847388066u);

            var indexFixture = CreateFixture(Path.Combine(root, "index-editor"));
            var originalIndex = File.ReadAllBytes(indexFixture.Index1);
            var editor = SqPackIndexEditor.Load(indexFixture.Index1, isIndex2: false);
            Check("INDEX1 exposes its DAT file count",
                editor.GetDataFileCount() == 1);
            editor.SetDataFileCount(2);
            var datCountIndexPath = Path.Combine(indexFixture.Root, "dat-count.index");
            File.WriteAllBytes(datCountIndexPath, editor.ToArray());
            var datCountReloaded = SqPackIndexEditor.Load(datCountIndexPath, isIndex2: false);
            Check("INDEX1 DAT count changes survive header SHA-1 verification",
                datCountReloaded.GetDataFileCount() == 2);
            var invalidDatCountRejected = false;
            try { editor.SetDataFileCount(9); }
            catch (ArgumentOutOfRangeException) { invalidDatCountRejected = true; }
            Check("INDEX rejects a DAT count greater than eight", invalidDatCountRejected);

            Check("INDEX1 resolves an existing font resource",
                editor.GetDataOffset("common/font/axis_12.fdt") == 256u);
            Check("INDEX1 decodes DAT0 IDs and 8-byte absolute offsets",
                editor.GetDataFileId("common/font/axis_12.fdt") == 0 &&
                editor.GetDataByteOffset("common/font/axis_12.fdt") == 2048L);
            editor.SetDataOffset("common/font/axis_12.fdt", 512u, updatePrimaryEntry: false);
            var changedIndexPath = Path.Combine(indexFixture.Root, "changed.index");
            File.WriteAllBytes(changedIndexPath, editor.ToArray());
            var reloadedEditor = SqPackIndexEditor.Load(changedIndexPath, isIndex2: false);
            Check("INDEX1 offset changes survive SHA-1 verification and reload",
                reloadedEditor.GetDataOffset("common/font/axis_12.fdt") == 512u);

            var dat1Editor = SqPackIndexEditor.Load(indexFixture.Index1, isIndex2: false);
            dat1Editor.SetDataOffset(
                "common/font/axis_12.fdt",
                512u,
                dataFileId: 1,
                updatePrimaryEntry: true);
            var dat1IndexPath = Path.Combine(indexFixture.Root, "dat1.index");
            File.WriteAllBytes(dat1IndexPath, dat1Editor.ToArray());
            var dat1Reloaded = SqPackIndexEditor.Load(dat1IndexPath, isIndex2: false);
            Check("INDEX1 can move a resource to DAT1 and preserve its 8-byte offset",
                dat1Reloaded.GetDataFileId("common/font/axis_12.fdt") == 1 &&
                dat1Reloaded.GetDataByteOffset("common/font/axis_12.fdt") == 4096L &&
                dat1Reloaded.GetDataOffset("common/font/axis_12.fdt") == 514u);

            var invalidDatIdRejected = false;
            try
            {
                var invalidDatEditor = SqPackIndexEditor.Load(indexFixture.Index1, isIndex2: false);
                invalidDatEditor.SetDataOffset(
                    "common/font/axis_12.fdt",
                    512u,
                    dataFileId: 8,
                    updatePrimaryEntry: true);
            }
            catch (ArgumentOutOfRangeException)
            {
                invalidDatIdRejected = true;
            }
            Check("INDEX1 rejects DAT IDs outside the supported 0-7 range",
                invalidDatIdRejected);

            Check("INDEX1 edits do not modify the original input file",
                File.ReadAllBytes(indexFixture.Index1).AsSpan().SequenceEqual(originalIndex));

            var synonymIndexPath = Path.Combine(indexFixture.Root, "synonym.index2");
            File.WriteAllBytes(synonymIndexPath, BuildIndex2WithSynonym());
            var synonymEditor = SqPackIndexEditor.Load(synonymIndexPath, isIndex2: true);
            Check("INDEX2 resolves the exact resource path through the synonym table",
                synonymEditor.GetDataOffset("common/font/axis_12.fdt") == 384u);
            synonymEditor.SetDataOffset(
                "common/font/axis_12.fdt",
                768u,
                dataFileId: 1,
                updatePrimaryEntry: false);
            var synonymUpdated = synonymEditor.ToArray();
            var synonymUpdatedPath = Path.Combine(indexFixture.Root, "synonym-updated.index2");
            File.WriteAllBytes(synonymUpdatedPath, synonymUpdated);
            var synonymReloaded = SqPackIndexEditor.Load(synonymUpdatedPath, isIndex2: true);
            Check("INDEX2 updates the exact synonym entry and refreshes its digest",
                synonymReloaded.GetDataOffset("common/font/axis_12.fdt") == 770u);
            Check("INDEX2 synonym entries preserve DAT1 ID and byte offset",
                synonymReloaded.GetDataFileId("common/font/axis_12.fdt") == 1 &&
                synonymReloaded.GetDataByteOffset("common/font/axis_12.fdt") == 6144L);
            Check("INDEX2 synonym updates preserve the primary hash-collision entry",
                BinaryPrimitives.ReadUInt32LittleEndian(synonymUpdated.AsSpan(0x804, 4)) == 256u);

            const string newlyAddedFontPath = "common/font/axis_96_lobby.fdt";
            var addIndex1 = SqPackIndexEditor.Load(indexFixture.Index1, isIndex2: false)
                .WithAddedDataOffset(newlyAddedFontPath, 768u, dataFileId: 1);
            var addIndex2 = SqPackIndexEditor.Load(indexFixture.Index2, isIndex2: true)
                .WithAddedDataOffset(newlyAddedFontPath, 768u, dataFileId: 1);
            var addedIndex1Path = Path.Combine(indexFixture.Root, "added.index");
            var addedIndex2Path = Path.Combine(indexFixture.Root, "added.index2");
            File.WriteAllBytes(addedIndex1Path, addIndex1.ToArray());
            File.WriteAllBytes(addedIndex2Path, addIndex2.ToArray());
            var addedIndex1Reloaded = SqPackIndexEditor.Load(addedIndex1Path, isIndex2: false);
            var addedIndex2Reloaded = SqPackIndexEditor.Load(addedIndex2Path, isIndex2: true);
            Check("INDEX1 can add a previously missing font resource and rebuild the sorted folder table",
                addedIndex1Reloaded.GetDataOffset(newlyAddedFontPath) == 770u &&
                addedIndex1Reloaded.GetDataFileId(newlyAddedFontPath) == 1 &&
                addedIndex1Reloaded.GetDataByteOffset(newlyAddedFontPath) == 6144L);
            Check("INDEX2 can add the matching previously missing full-path hash entry",
                addedIndex2Reloaded.GetDataOffset(newlyAddedFontPath) == 770u &&
                addedIndex2Reloaded.GetDataFileId(newlyAddedFontPath) == 1);
            Check("adding an index resource preserves existing INDEX1 and INDEX2 font entries",
                addedIndex1Reloaded.GetDataOffset("common/font/axis_12.fdt") == 256u &&
                addedIndex1Reloaded.GetDataOffset("common/font/font1.tex") == 256u &&
                addedIndex2Reloaded.GetDataOffset("common/font/axis_12.fdt") == 256u &&
                addedIndex2Reloaded.GetDataOffset("common/font/font1.tex") == 256u);

            var badHashPath = Path.Combine(indexFixture.Root, "bad-hash.index");
            var badHash = (byte[])originalIndex.Clone();
            badHash[0x800] ^= 0x01;
            File.WriteAllBytes(badHashPath, badHash);
            var badHashRejected = false;
            try { _ = SqPackIndexEditor.Load(badHashPath, isIndex2: false); }
            catch (InvalidDataException) { badHashRejected = true; }
            Check("INDEX1 file-segment corruption is rejected before editing", badHashRejected);

            var service = new SqPackFontApplyService(() => false);

            // The live FFXIV common/font index can contain optional FDT
            // resources whose SqPack Type 2 header has zero decompressed bytes
            // and zero blocks. TexTools reads these as empty resources; the
            // writer must allow replacing them instead of treating them as
            // corrupt DAT pointers.
            const string emptyFontPath = "common/font/chnaxis_120.fdt";
            var emptyType2Fixture = CreateFixture(
                Path.Combine(root, "empty-type2-font"),
                includeIndex2FdtSynonym: false,
                markDat0Modded: true);
            var emptyIndex1 = SqPackIndexEditor.Load(emptyType2Fixture.Index1, isIndex2: false)
                .WithAddedDataOffset(emptyFontPath, 256u, dataFileId: 0);
            var emptyIndex2 = SqPackIndexEditor.Load(emptyType2Fixture.Index2, isIndex2: true)
                .WithAddedDataOffset(emptyFontPath, 256u, dataFileId: 0);
            File.WriteAllBytes(emptyType2Fixture.Index1, emptyIndex1.ToArray());
            File.WriteAllBytes(emptyType2Fixture.Index2, emptyIndex2.ToArray());

            var emptyDatBytes = File.ReadAllBytes(emptyType2Fixture.Data);
            Array.Clear(emptyDatBytes, 2048, 128);
            WriteUInt32(emptyDatBytes, 2048, 128u);
            WriteUInt32(emptyDatBytes, 2048 + 4, 2u);
            WriteUInt32(emptyDatBytes, 2048 + 8, 0u);
            WriteUInt32(emptyDatBytes, 2048 + 12, 0x4E4u);
            WriteUInt32(emptyDatBytes, 2048 + 16, 0u);
            WriteUInt32(emptyDatBytes, 2048 + 20, 0u);
            WriteDigest(emptyDatBytes, 1024 + 0x20, SHA1.HashData(emptyDatBytes.AsSpan(2048)));
            WriteHeaderDigest(emptyDatBytes, 1024);
            File.WriteAllBytes(emptyType2Fixture.Data, emptyDatBytes);

            var emptyType2Original = CaptureTargets(emptyType2Fixture);
            var emptyBasePlan = CreatePlan();
            var emptyPlan = emptyBasePlan with
            {
                Resources =
                [
                    new SqPackFontApplyPlanEntry(
                        "Chinese Axis Font",
                        emptyFontPath,
                        "000000",
                        0,
                        256,
                        true,
                        null,
                        null,
                        null)
                ]
            };
            var emptyPayloads = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
            {
                [emptyFontPath] = BuildFdtBlock()
            };
            var emptyApplied = service.Apply(
                emptyType2Fixture.GameDirectory,
                emptyPlan,
                emptyPayloads);
            var emptyAppliedIndex1 = SqPackIndexEditor.Load(emptyType2Fixture.Index1, isIndex2: false);
            var emptyAppliedIndex2 = SqPackIndexEditor.Load(emptyType2Fixture.Index2, isIndex2: true);
            Check("a valid empty Type 2 font resource (zero size and zero blocks) can be replaced",
                emptyApplied.Status == "Committed" &&
                emptyApplied.ResourceCount == 1 &&
                emptyAppliedIndex1.GetDataOffset(emptyFontPath) == emptyAppliedIndex2.GetDataOffset(emptyFontPath) &&
                emptyAppliedIndex1.GetDataOffset(emptyFontPath) > 256u);
            var emptyType2Restored = service.RestoreLatest(emptyType2Fixture.GameDirectory);
            Check("Restore Original returns the empty Type 2 resource and its indexes byte-identically",
                emptyType2Restored.Status == "Restored" &&
                FilesEqual(emptyType2Fixture, emptyType2Original));

            // The user's DAT0 contains Type 1 Empty Placeholder entries
            // for optional font textures. Match the captured 0x80-byte header:
            // type=1, size=0, unknown=0x2506, buffer=0, blocks=0.
            const string emptyTexturePath = "common/font/font_chn_1.tex";
            var emptyType1Fixture = CreateFixture(
                Path.Combine(root, "empty-type1-font"),
                includeIndex2FdtSynonym: false,
                markDat0Modded: true);
            var emptyType1Index1 = SqPackIndexEditor.Load(emptyType1Fixture.Index1, isIndex2: false)
                .WithAddedDataOffset(emptyTexturePath, 384u, dataFileId: 0);
            var emptyType1Index2 = SqPackIndexEditor.Load(emptyType1Fixture.Index2, isIndex2: true)
                .WithAddedDataOffset(emptyTexturePath, 384u, dataFileId: 0);
            File.WriteAllBytes(emptyType1Fixture.Index1, emptyType1Index1.ToArray());
            File.WriteAllBytes(emptyType1Fixture.Index2, emptyType1Index2.ToArray());

            var emptyType1Dat = File.ReadAllBytes(emptyType1Fixture.Data);
            Array.Clear(emptyType1Dat, 3072, 128);
            WriteUInt32(emptyType1Dat, 3072, 128u);
            WriteUInt32(emptyType1Dat, 3072 + 4, 1u);
            WriteUInt32(emptyType1Dat, 3072 + 8, 0u);
            WriteUInt32(emptyType1Dat, 3072 + 12, 0x2506u);
            WriteUInt32(emptyType1Dat, 3072 + 16, 0u);
            WriteUInt32(emptyType1Dat, 3072 + 20, 0u);
            WriteDigest(emptyType1Dat, 1024 + 0x20, SHA1.HashData(emptyType1Dat.AsSpan(2048)));
            WriteHeaderDigest(emptyType1Dat, 1024);
            File.WriteAllBytes(emptyType1Fixture.Data, emptyType1Dat);

            var emptyType1Original = CaptureTargets(emptyType1Fixture);
            var emptyType1BasePlan = CreatePlan();
            var emptyType1Plan = emptyType1BasePlan with
            {
                Resources =
                [
                    new SqPackFontApplyPlanEntry(
                        "Chinese Font Texture",
                        emptyTexturePath,
                        "000000",
                        0,
                        256,
                        true,
                        null,
                        null,
                        null)
                ]
            };
            var emptyType1Payloads = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
            {
                [emptyTexturePath] = BuildTexBlock()
            };
            var emptyType1Applied = service.Apply(
                emptyType1Fixture.GameDirectory,
                emptyType1Plan,
                emptyType1Payloads);
            var emptyType1AppliedIndex1 = SqPackIndexEditor.Load(emptyType1Fixture.Index1, isIndex2: false);
            var emptyType1AppliedIndex2 = SqPackIndexEditor.Load(emptyType1Fixture.Index2, isIndex2: true);
            Check("a valid Type 1 Empty Placeholder TEX resource can be replaced",
                emptyType1Applied.Status == "Committed" &&
                emptyType1Applied.ResourceCount == 1 &&
                emptyType1AppliedIndex1.TryGetDataOffset(emptyTexturePath, out var emptyType1Offset1) &&
                emptyType1AppliedIndex2.TryGetDataOffset(emptyTexturePath, out var emptyType1Offset2) &&
                emptyType1Offset1 == emptyType1Offset2 &&
                emptyType1Offset1 != 384u &&
                emptyType1AppliedIndex1.GetDataFileId(emptyTexturePath) == 0 &&
                emptyType1AppliedIndex2.GetDataFileId(emptyTexturePath) == 0);
            var emptyType1Restored = service.RestoreLatest(emptyType1Fixture.GameDirectory);
            Check("Restore Original returns the Type 1 Empty Placeholder TEX and indexes byte-identically",
                emptyType1Restored.Status == "Restored" &&
                FilesEqual(emptyType1Fixture, emptyType1Original));

            var successfulFixture = CreateFixture(Path.Combine(root, "success"), includeIndex2FdtSynonym: true, markDat0Modded: true);
            var originalFiles = CaptureTargets(successfulFixture);
            var plan = CreatePlan();
            var payloads = CreatePayloads();

            var applied = service.Apply(
                successfulFixture.GameDirectory,
                plan,
                payloads);

            Check("a verified font apply transaction reaches Committed",
                applied.Status == "Committed" && applied.ResourceCount == 2);

            Check("the transaction stores a verified backup for all three SqPack files",
                Directory.Exists(applied.BackupDirectory) &&
                File.Exists(Path.Combine(applied.BackupDirectory, "000000.win32.dat0.bak")) &&
                File.Exists(Path.Combine(applied.BackupDirectory, "000000.win32.index.bak")) &&
                File.Exists(Path.Combine(applied.BackupDirectory, "000000.win32.index2.bak")));

            var liveIndex1 = SqPackIndexEditor.Load(successfulFixture.Index1, isIndex2: false);
            var liveIndex2 = SqPackIndexEditor.Load(successfulFixture.Index2, isIndex2: true);
            var fdtOffset = liveIndex1.GetDataOffset("common/font/axis_12.fdt");
            var texOffset = liveIndex1.GetDataOffset("common/font/font1.tex");
            Check("INDEX1 primary and INDEX2 synonym point the FDT resource to the same new DAT0 offset",
                fdtOffset == liveIndex2.GetDataOffset("common/font/axis_12.fdt") &&
                fdtOffset > 384);
            Check("INDEX1 and INDEX2 primary entries point the non-synonym TEX resource to the same new DAT0 offset",
                texOffset == liveIndex2.GetDataOffset("common/font/font1.tex") &&
                texOffset > fdtOffset);

            var liveIndex2Bytes = File.ReadAllBytes(successfulFixture.Index2);
            Check("updating an INDEX2 synonym preserves its colliding primary hash entry",
                BinaryPrimitives.ReadUInt32LittleEndian(liveIndex2Bytes.AsSpan(0x804, 4)) == 256u);

            var liveData = File.ReadAllBytes(successfulFixture.Data);
            var fdtByteOffset = checked((int)((fdtOffset & 0xFFFFFFF0u) * 8L));
            var texByteOffset = checked((int)((texOffset & 0xFFFFFFF0u) * 8L));
            Check("FDT payload bytes are appended without re-encoding",
                liveData.AsSpan(fdtByteOffset, payloads["common/font/axis_12.fdt"].Length)
                    .SequenceEqual(payloads["common/font/axis_12.fdt"]));
            Check("TEX Type 4 payload bytes are appended without re-encoding",
                liveData.AsSpan(texByteOffset, payloads["common/font/font1.tex"].Length)
                    .SequenceEqual(payloads["common/font/font1.tex"]));

            // A TTMP2 package may include a valid FDT/TEX path that is not
            // present in this client's original INDEX. Both index variants
            // must gain the path atomically alongside the new DAT data.
            var newResourceFixture = CreateFixture(
                Path.Combine(root, "new-font-resource"),
                includeIndex2FdtSynonym: true,
                markDat0Modded: true);
            var newResourceOriginal = CaptureTargets(newResourceFixture);
            var newResourceBasePlan = CreatePlan();
            var newResourcePlan = newResourceBasePlan with
            {
                Resources = newResourceBasePlan.Resources.Append(
                    new SqPackFontApplyPlanEntry(
                        "Lobby Axis Font",
                        "common/font/axis_96_lobby.fdt",
                        "000000",
                        512,
                        256,
                        true,
                        null,
                        null,
                        null)).ToArray()
            };
            var newResourcePayloads = CreatePayloads().ToDictionary(
                x => x.Key,
                x => x.Value,
                StringComparer.OrdinalIgnoreCase);
            newResourcePayloads["common/font/axis_96_lobby.fdt"] = BuildFdtBlock();
            var newResourceApplied = service.Apply(
                newResourceFixture.GameDirectory,
                newResourcePlan,
                newResourcePayloads);
            var newResourceIndex1 = SqPackIndexEditor.Load(newResourceFixture.Index1, isIndex2: false);
            var newResourceIndex2 = SqPackIndexEditor.Load(newResourceFixture.Index2, isIndex2: true);
            Check("Apply Font adds a previously missing FDT path to INDEX1 and INDEX2",
                newResourceApplied.Status == "Committed" &&
                newResourceIndex1.TryGetDataOffset("common/font/axis_96_lobby.fdt", out var newResourceOffset1) &&
                newResourceIndex2.TryGetDataOffset("common/font/axis_96_lobby.fdt", out var newResourceOffset2) &&
                newResourceOffset1 == newResourceOffset2 &&
                newResourceIndex1.GetDataFileId("common/font/axis_96_lobby.fdt") == 0 &&
                newResourceIndex2.GetDataFileId("common/font/axis_96_lobby.fdt") == 0);
            var newResourceRestored = service.RestoreLatest(newResourceFixture.GameDirectory);
            Check("Restore Original removes newly added font index entries byte-identically",
                newResourceRestored.Status == "Restored" &&
                FilesEqual(newResourceFixture, newResourceOriginal));

            // Match the second uploaded TTMP2 package: four paths are absent
            // from both original indexes and must be inserted sequentially in
            // one transaction (FDT + three TEX files).
            var multiMissingFixture = CreateFixture(
                Path.Combine(root, "multiple-missing-font-resources"),
                includeIndex2FdtSynonym: true,
                markDat0Modded: true);
            var multiMissingOriginal = CaptureTargets(multiMissingFixture);
            var multiMissingBasePlan = CreatePlan();
            var multiMissingEntries = new[]
            {
                new SqPackFontApplyPlanEntry(
                    "Lobby Axis Font",
                    "common/font/axis_96_lobby.fdt",
                    "000000",
                    512,
                    256,
                    true,
                    null,
                    null,
                    null),
                new SqPackFontApplyPlanEntry(
                    "Font Page 8",
                    "common/font/font8.tex",
                    "000000",
                    512,
                    256,
                    true,
                    null,
                    null,
                    null),
                new SqPackFontApplyPlanEntry(
                    "Lobby Font Page 7",
                    "common/font/font_lobby7.tex",
                    "000000",
                    512,
                    256,
                    true,
                    null,
                    null,
                    null),
                new SqPackFontApplyPlanEntry(
                    "Lobby Font Page 8",
                    "common/font/font_lobby8.tex",
                    "000000",
                    512,
                    256,
                    true,
                    null,
                    null,
                    null)
            };
            var multiMissingPlan = multiMissingBasePlan with
            {
                Resources = multiMissingBasePlan.Resources.Concat(multiMissingEntries).ToArray()
            };
            var multiMissingPayloads = CreatePayloads().ToDictionary(
                x => x.Key,
                x => x.Value,
                StringComparer.OrdinalIgnoreCase);
            multiMissingPayloads["common/font/axis_96_lobby.fdt"] = BuildFdtBlock();
            multiMissingPayloads["common/font/font8.tex"] = BuildTexBlock();
            multiMissingPayloads["common/font/font_lobby7.tex"] = BuildTexBlock();
            multiMissingPayloads["common/font/font_lobby8.tex"] = BuildTexBlock();

            var multiMissingApplied = service.Apply(
                multiMissingFixture.GameDirectory,
                multiMissingPlan,
                multiMissingPayloads);
            var multiMissingIndex1 = SqPackIndexEditor.Load(multiMissingFixture.Index1, isIndex2: false);
            var multiMissingIndex2 = SqPackIndexEditor.Load(multiMissingFixture.Index2, isIndex2: true);
            var multiMissingPaths = multiMissingEntries.Select(x => x.FullPath).ToArray();
            Check("one transaction can add four previously absent FDT/TEX paths sequentially to INDEX1 and INDEX2",
                multiMissingApplied.Status == "Committed" &&
                multiMissingPaths.All(p =>
                    multiMissingIndex1.TryGetDataOffset(p, out var offset1) &&
                    multiMissingIndex2.TryGetDataOffset(p, out var offset2) &&
                    offset1 == offset2 &&
                    multiMissingIndex1.GetDataFileId(p) == 0 &&
                    multiMissingIndex2.GetDataFileId(p) == 0));
            var multiMissingRestored = service.RestoreLatest(multiMissingFixture.GameDirectory);
            Check("Restore Original removes all four newly inserted paths and restores DAT/index files byte-identically",
                multiMissingRestored.Status == "Restored" &&
                FilesEqual(multiMissingFixture, multiMissingOriginal));

            var restored = service.RestoreLatest(successfulFixture.GameDirectory);
            Check("Restore Original returns a Committed transaction to Restored",
                restored.Status == "Restored");
            Check("Restore Original reproduces byte-identical DAT0, INDEX and INDEX2 backups",
                FilesEqual(successfulFixture, originalFiles));

            // Legacy TexTools DATs have no 1337/6969 markers and use an all-zero
            // 64-byte data digest field. They remain reusable when all other
            // SqPack structure and length checks pass.
            var legacyTexToolsFixture = CreateFixture(
                Path.Combine(root, "legacy-tex-tools-dat"),
                markDat0Modded: false);
            var legacyTexToolsBytes = File.ReadAllBytes(legacyTexToolsFixture.Data);
            Array.Clear(legacyTexToolsBytes, 1024 + 0x20, 64);
            WriteHeaderDigest(legacyTexToolsBytes, 1024);
            File.WriteAllBytes(legacyTexToolsFixture.Data, legacyTexToolsBytes);
            var legacyTexToolsOriginal = CaptureTargets(legacyTexToolsFixture);
            var legacyTexToolsApplied = service.Apply(
                legacyTexToolsFixture.GameDirectory,
                CreatePlan(),
                CreatePayloads());
            var legacyTexToolsIndex = SqPackIndexEditor.Load(
                legacyTexToolsFixture.Index1,
                isIndex2: false);
            Check("legacy TexTools modded DATs without current markers are reused instead of consuming another DAT slot",
                legacyTexToolsApplied.Status == "Committed" &&
                !File.Exists(Path.Combine(
                    Path.GetDirectoryName(legacyTexToolsFixture.Data)!,
                    "000000.win32.dat1")) &&
                legacyTexToolsIndex.GetDataFileId("common/font/axis_12.fdt") == 0 &&
                BinaryPrimitives.ReadUInt32LittleEndian(
                    File.ReadAllBytes(legacyTexToolsFixture.Data).AsSpan(0x200, 4)) == 1337);
            var legacyTexToolsRestored = service.RestoreLatest(legacyTexToolsFixture.GameDirectory);
            Check("legacy TexTools DAT restore returns the original zero-digest DAT and indexes",
                legacyTexToolsRestored.Status == "Restored" &&
                FilesEqual(legacyTexToolsFixture, legacyTexToolsOriginal));

            // A vanilla DAT must not be extended. The transaction should create
            // DAT1, update both indexes, and remove DAT1 again on Restore Original.
            var vanillaFixture = CreateFixture(
                Path.Combine(root, "vanilla-dat0"),
                includeIndex2FdtSynonym: true,
                markDat0Modded: false);
            var vanillaOriginal = CaptureTargets(vanillaFixture);
            var vanillaDat0Original = File.ReadAllBytes(vanillaFixture.Data);
            var vanillaDat1 = Path.Combine(
                Path.GetDirectoryName(vanillaFixture.Data)!,
                "000000.win32.dat1");
            var vanillaApplied = service.Apply(
                vanillaFixture.GameDirectory,
                CreatePlan(),
                CreatePayloads());
            var vanillaIndex1 = SqPackIndexEditor.Load(vanillaFixture.Index1, isIndex2: false);
            var vanillaIndex2 = SqPackIndexEditor.Load(vanillaFixture.Index2, isIndex2: true);
            Check("vanilla DAT0 is preserved and a new modded DAT1 is created",
                vanillaApplied.Status == "Committed" &&
                File.Exists(vanillaDat1) &&
                File.ReadAllBytes(vanillaFixture.Data).AsSpan().SequenceEqual(vanillaDat0Original));
            Check("INDEX and INDEX2 both reference the new DAT1 and increment the DAT count",
                vanillaIndex1.GetDataFileCount() == 2 &&
                vanillaIndex2.GetDataFileCount() == 2 &&
                vanillaIndex1.GetDataFileId("common/font/axis_12.fdt") == 1 &&
                vanillaIndex2.GetDataFileId("common/font/axis_12.fdt") == 1 &&
                vanillaIndex1.GetDataFileId("common/font/font1.tex") == 1 &&
                vanillaIndex2.GetDataFileId("common/font/font1.tex") == 1);
            var vanillaDat1Bytes = File.ReadAllBytes(vanillaDat1);
            Check("new DAT1 has the expected identity and TexTools-compatible modded marker",
                BinaryPrimitives.ReadUInt32LittleEndian(vanillaDat1Bytes.AsSpan(1024 + 0x10, 4)) == 2 &&
                BinaryPrimitives.ReadUInt32LittleEndian(vanillaDat1Bytes.AsSpan(0x200, 4)) == 1337 &&
                BinaryPrimitives.ReadUInt32LittleEndian(vanillaDat1Bytes.AsSpan(0x204, 4)) == 1337);
            var vanillaFdtByteOffset = checked((int)vanillaIndex1.GetDataByteOffset("common/font/axis_12.fdt"));
            Check("DAT1 contains the original TTMP2 FDT payload bytes",
                vanillaDat1Bytes.AsSpan(vanillaFdtByteOffset, payloads["common/font/axis_12.fdt"].Length)
                    .SequenceEqual(payloads["common/font/axis_12.fdt"]));
            var vanillaRestored = service.RestoreLatest(vanillaFixture.GameDirectory);
            Check("Restore Original removes a newly created DAT1 and restores both indexes",
                vanillaRestored.Status == "Restored" &&
                !File.Exists(vanillaDat1) &&
                File.ReadAllBytes(vanillaFixture.Data).AsSpan().SequenceEqual(vanillaDat0Original) &&
                FilesEqual(vanillaFixture, vanillaOriginal));

            // Mixed source locations mirror real installations where font
            // resources are split between DAT0 and DAT1. A safe marked DAT1
            // should be reused without appending to the vanilla DAT0.
            var mixedSourceFixture = CreateFixture(
                Path.Combine(root, "mixed-source-dats"),
                includeIndex2FdtSynonym: false,
                markDat0Modded: false);
            var mixedDat1 = Path.Combine(
                Path.GetDirectoryName(mixedSourceFixture.Data)!,
                "000000.win32.dat1");
            var mixedDat1Original = File.ReadAllBytes(mixedSourceFixture.Data);
            WriteUInt32(mixedDat1Original, 1024 + 0x10, 2u);
            WriteUInt32(mixedDat1Original, 0x200, 1337u);
            WriteUInt32(mixedDat1Original, 0x204, 1337u);
            WriteDigest(mixedDat1Original, 960, SHA1.HashData(mixedDat1Original.AsSpan(0, 959)));
            WriteHeaderDigest(mixedDat1Original, 1024);
            File.WriteAllBytes(mixedDat1, mixedDat1Original);

            var mixedIndex1 = SqPackIndexEditor.Load(mixedSourceFixture.Index1, isIndex2: false);
            var mixedIndex2 = SqPackIndexEditor.Load(mixedSourceFixture.Index2, isIndex2: true);
            mixedIndex1.SetDataFileCount(2);
            mixedIndex2.SetDataFileCount(2);
            mixedIndex1.SetDataOffset("common/font/axis_12.fdt", 256u, dataFileId: 1, updatePrimaryEntry: true);
            mixedIndex2.SetDataOffset("common/font/axis_12.fdt", 256u, dataFileId: 1, updatePrimaryEntry: true);
            File.WriteAllBytes(mixedSourceFixture.Index1, mixedIndex1.ToArray());
            File.WriteAllBytes(mixedSourceFixture.Index2, mixedIndex2.ToArray());

            var mixedDat0Original = File.ReadAllBytes(mixedSourceFixture.Data);
            var mixedIndexesOriginal = CaptureTargets(mixedSourceFixture);
            var mixedApplied = service.Apply(
                mixedSourceFixture.GameDirectory,
                CreatePlan(),
                CreatePayloads());
            var mixedAppliedIndex1 = SqPackIndexEditor.Load(mixedSourceFixture.Index1, isIndex2: false);
            var mixedAppliedIndex2 = SqPackIndexEditor.Load(mixedSourceFixture.Index2, isIndex2: true);
            Check("mixed DAT0/DAT1 source font resources are resolved individually and appended to the existing modded DAT1",
                mixedApplied.Status == "Committed" &&
                File.ReadAllBytes(mixedSourceFixture.Data).AsSpan().SequenceEqual(mixedDat0Original) &&
                !File.Exists(Path.Combine(Path.GetDirectoryName(mixedDat1)!, "000000.win32.dat2")) &&
                File.ReadAllBytes(mixedDat1).Length > mixedDat1Original.Length &&
                mixedAppliedIndex1.GetDataFileId("common/font/axis_12.fdt") == 1 &&
                mixedAppliedIndex1.GetDataFileId("common/font/font1.tex") == 1 &&
                mixedAppliedIndex2.GetDataFileId("common/font/axis_12.fdt") == 1 &&
                mixedAppliedIndex2.GetDataFileId("common/font/font1.tex") == 1);
            var mixedRestored = service.RestoreLatest(mixedSourceFixture.GameDirectory);
            Check("mixed DAT0/DAT1 Restore Original preserves vanilla DAT0 and restores the pre-existing DAT1 and both indexes",
                mixedRestored.Status == "Restored" &&
                File.ReadAllBytes(mixedSourceFixture.Data).AsSpan().SequenceEqual(mixedDat0Original) &&
                File.ReadAllBytes(mixedDat1).AsSpan().SequenceEqual(mixedDat1Original) &&
                FilesEqual(mixedSourceFixture, mixedIndexesOriginal));

            var runningFixture = CreateFixture(Path.Combine(root, "game-running"));
            var runningOriginal = CaptureTargets(runningFixture);
            var runningService = new SqPackFontApplyService(() => true);
            var runningRejected = false;
            try
            {
                _ = runningService.Apply(runningFixture.GameDirectory, CreatePlan(), CreatePayloads());
            }
            catch (InvalidOperationException)
            {
                runningRejected = true;
            }
            Check("all live SqPack writes are blocked while any FFXIV client is running",
                runningRejected && FilesEqual(runningFixture, runningOriginal));

            var rollbackFixture = CreateFixture(Path.Combine(root, "commit-rollback"), includeIndex2FdtSynonym: true);
            var rollbackOriginal = CaptureTargets(rollbackFixture);
            var rollbackService = new SqPackFontApplyService(
                () => false,
                stage =>
                {
                    if (stage == "Index1Committed")
                        throw new IOException("Synthetic interruption after INDEX1 commit.");
                });
            var interrupted = false;
            try
            {
                _ = rollbackService.Apply(rollbackFixture.GameDirectory, CreatePlan(), CreatePayloads());
            }
            catch (IOException ex) when (ex.Message.Contains("Synthetic interruption", StringComparison.Ordinal))
            {
                interrupted = true;
            }
            Check("an interrupted commit automatically rolls DAT0 and INDEX1 back",
                interrupted && FilesEqual(rollbackFixture, rollbackOriginal));

            var restoreRollbackFixture = CreateFixture(Path.Combine(root, "restore-rollback"), includeIndex2FdtSynonym: true);
            var restoreRollbackOriginal = CaptureTargets(restoreRollbackFixture);
            var firstRestoreService = new SqPackFontApplyService(() => false);
            _ = firstRestoreService.Apply(
                restoreRollbackFixture.GameDirectory,
                CreatePlan(),
                CreatePayloads());

            var modifiedFiles = CaptureTargets(restoreRollbackFixture);
            var interruptRestoreService = new SqPackFontApplyService(
                () => false,
                stage =>
                {
                    if (stage == "Restored:000000.win32.dat0")
                        throw new IOException("Synthetic interruption during restore.");
                });
            var restoreInterrupted = false;
            try
            {
                _ = interruptRestoreService.RestoreLatest(restoreRollbackFixture.GameDirectory);
            }
            catch (IOException ex) when (ex.Message.Contains("Synthetic interruption", StringComparison.Ordinal))
            {
                restoreInterrupted = true;
            }
            Check("an interrupted restore rolls back to the previously applied state",
                restoreInterrupted && FilesEqual(restoreRollbackFixture, modifiedFiles));

            var retryRestore = new SqPackFontApplyService(() => false);
            Check("a rolled-back restore remains recoverable from the verified backup journal",
                retryRestore.GetLatestBackupDirectory(restoreRollbackFixture.GameDirectory) is not null);
            var retry = retryRestore.RestoreLatest(restoreRollbackFixture.GameDirectory);
            Check("a retried restore completes successfully",
                retry.Status == "Restored" && FilesEqual(restoreRollbackFixture, restoreRollbackOriginal));

            void VerifySourceDatIsRehomed(string scenario, TestFixture fixture)
            {
                var originalFiles = CaptureTargets(fixture);
                var originalData = originalFiles[Path.GetFileName(fixture.Data)];
                var newDat1 = Path.Combine(
                    Path.GetDirectoryName(fixture.Data)!,
                    "000000.win32.dat1");

                var applied = service.Apply(
                    fixture.GameDirectory,
                    CreatePlan(),
                    CreatePayloads());

                var appliedIndex1 = SqPackIndexEditor.Load(fixture.Index1, isIndex2: false);
                var appliedIndex2 = SqPackIndexEditor.Load(fixture.Index2, isIndex2: true);
                Check(
                    scenario + ": readable font resources are moved to a new DAT1 while the source DAT0 remains byte-identical",
                    applied.Status == "Committed" &&
                    File.Exists(newDat1) &&
                    File.ReadAllBytes(fixture.Data).AsSpan().SequenceEqual(originalData));

                Check(
                    scenario + ": INDEX and INDEX2 both resolve font resources to DAT1",
                    appliedIndex1.GetDataFileId("common/font/axis_12.fdt") == 1 &&
                    appliedIndex2.GetDataFileId("common/font/axis_12.fdt") == 1 &&
                    appliedIndex1.GetDataFileId("common/font/font1.tex") == 1 &&
                    appliedIndex2.GetDataFileId("common/font/font1.tex") == 1 &&
                    appliedIndex1.GetDataFileCount() == 2 &&
                    appliedIndex2.GetDataFileCount() == 2);

                var restored = service.RestoreLatest(fixture.GameDirectory);
                Check(
                    scenario + ": Restore Original removes DAT1 and returns DAT0/INDEX/INDEX2 byte-identically",
                    restored.Status == "Restored" &&
                    !File.Exists(newDat1) &&
                    FilesEqual(fixture, originalFiles));
            }

            var invalidDatDigestFixture = CreateFixture(Path.Combine(root, "invalid-dat-digest"));
            var invalidDatDigestBytes = File.ReadAllBytes(invalidDatDigestFixture.Data);
            invalidDatDigestBytes[2048 + 17] ^= 0x5A;
            File.WriteAllBytes(invalidDatDigestFixture.Data, invalidDatDigestBytes);
            VerifySourceDatIsRehomed("DAT0 data SHA-1 mismatch", invalidDatDigestFixture);

            var trailingDatFixture = CreateFixture(Path.Combine(root, "trailing-dat-bytes"));
            var trailingDatBytes = File.ReadAllBytes(trailingDatFixture.Data);
            var trailingData = Enumerable.Repeat((byte)0xA5, 256).ToArray();
            File.WriteAllBytes(trailingDatFixture.Data, trailingDatBytes.Concat(trailingData).ToArray());
            VerifySourceDatIsRehomed("DAT0 has unindexed trailing bytes and a stale size header", trailingDatFixture);

            var eightByteUnitFixture = CreateFixture(Path.Combine(root, "unsupported-8-byte-unit"));
            var eightByteUnitBytes = File.ReadAllBytes(eightByteUnitFixture.Data);
            WriteUInt32(
                eightByteUnitBytes,
                1024 + 0x0C,
                (uint)((eightByteUnitBytes.Length - 2048) / 8));
            WriteHeaderDigest(eightByteUnitBytes, 1024);
            File.WriteAllBytes(eightByteUnitFixture.Data, eightByteUnitBytes);
            VerifySourceDatIsRehomed("DAT0 uses a legacy 8-byte size interpretation", eightByteUnitFixture);

            var invalidDatSizeFixture = CreateFixture(Path.Combine(root, "invalid-dat-size"));
            var invalidDatBytes = File.ReadAllBytes(invalidDatSizeFixture.Data);
            WriteUInt32(invalidDatBytes, 1024 + 0x0C, 1u);
            WriteHeaderDigest(invalidDatBytes, 1024);
            File.WriteAllBytes(invalidDatSizeFixture.Data, invalidDatBytes);
            VerifySourceDatIsRehomed("DAT0 has an invalid declared size", invalidDatSizeFixture);

            var invalidDatCombinedFixture = CreateFixture(
                Path.Combine(root, "invalid-dat-size-and-digest"));
            var invalidDatCombinedBytes = File.ReadAllBytes(invalidDatCombinedFixture.Data);
            WriteUInt32(invalidDatCombinedBytes, 1024 + 0x0C, 1u);
            invalidDatCombinedBytes[2048 + 17] ^= 0x5A;
            WriteHeaderDigest(invalidDatCombinedBytes, 1024);
            File.WriteAllBytes(invalidDatCombinedFixture.Data, invalidDatCombinedBytes);
            VerifySourceDatIsRehomed("DAT0 has both size-header and data-digest mismatches", invalidDatCombinedFixture);

            var invalidPlanFixture = CreateFixture(Path.Combine(root, "invalid-plan"));
            var beforeInvalidPlan = CaptureTargets(invalidPlanFixture);
            var invalidPlanRejected = false;
            try
            {
                var invalid = CreatePlan() with
                {
                    Resources =
                    [
                        new SqPackFontApplyPlanEntry(
                            "Other DAT",
                            "common/font/axis_12.fdt",
                            "040000",
                            0,
                            256,
                            true,
                            null,
                            null,
                            null),
                        CreatePlan().Resources[1]
                    ]
                };
                _ = service.Apply(invalidPlanFixture.GameDirectory, invalid, CreatePayloads());
            }
            catch (InvalidDataException)
            {
                invalidPlanRejected = true;
            }
            Check("resources targeting a different repository DAT are rejected before backup or writes",
                invalidPlanRejected && FilesEqual(invalidPlanFixture, beforeInvalidPlan));

            Console.WriteLine();
            Console.WriteLine($"{assertions - failures}/{assertions} SqPack apply/rollback tests passed.");
            return failures;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"FAIL  SqPack apply test setup: {ex}");
            return failures + 1;
        }
        finally
        {
            try
            {
                if (Directory.Exists(root))
                    Directory.Delete(root, recursive: true);
            }
            catch
            {
                // Best-effort cleanup of isolated fixture files.
            }
        }

        void Check(string name, bool passed)
        {
            assertions++;
            Console.WriteLine($"{(passed ? "PASS" : "FAIL")}  {name}");
            if (!passed)
                failures++;
        }
    }

    private static TestFixture CreateFixture(
        string root,
        bool includeIndex2FdtSynonym = false,
        bool markDat0Modded = true)
    {
        var game = Path.Combine(root, "game");
        var sqPack = Path.Combine(game, "sqpack", "ffxiv");
        Directory.CreateDirectory(sqPack);

        File.WriteAllText(Path.Combine(game, "ffxiv_dx11.exe"), "synthetic game executable");
        File.WriteAllText(Path.Combine(game, "ffxivgame.ver"), "2026.12.17.0000.0000");

        var data = Path.Combine(sqPack, "000000.win32.dat0");
        var index1 = Path.Combine(sqPack, "000000.win32.index");
        var index2 = Path.Combine(sqPack, "000000.win32.index2");
        File.WriteAllBytes(data, BuildDat0(markDat0Modded));
        File.WriteAllBytes(index1, BuildIndex1(fdtOffset: includeIndex2FdtSynonym ? 384u : 256u));
        File.WriteAllBytes(index2, includeIndex2FdtSynonym ? BuildIndex2WithSynonym() : BuildIndex2());

        return new TestFixture(root, game, data, index1, index2);
    }

    private static byte[] BuildDat0(bool markAsModded = true)
    {
        var bytes = new byte[4096];
        "SqPack"u8.CopyTo(bytes);
        WriteUInt32(bytes, 0x0C, 1024);
        WriteUInt32(bytes, 0x10, 1);
        WriteUInt32(bytes, 0x14, 1);

        // Place valid synthetic Type 2 resource headers at the two offsets
        // used by the INDEX/INDEX2 fixtures.
        for (var i = 2048; i < bytes.Length; i++)
            bytes[i] = (byte)(i % 251);
        foreach (var resourceOffset in new[] { 2048, 3072 })
        {
            WriteUInt32(bytes, resourceOffset, 128);
            WriteUInt32(bytes, resourceOffset + 4, 2);
            WriteUInt32(bytes, resourceOffset + 8, 1);
            WriteUInt32(bytes, resourceOffset + 20, 1);
        }

        if (markAsModded)
        {
            WriteUInt32(bytes, 0x200, 1337);
            WriteUInt32(bytes, 0x204, 1337);
        }

        WriteDigest(bytes, 960, SHA1.HashData(bytes.AsSpan(0, 959)));
        WriteUInt32(bytes, 1024, 1024);
        WriteUInt32(bytes, 1024 + 0x08, 16);
        WriteUInt32(bytes, 1024 + 0x0C, (uint)((bytes.Length - 2048) / 128));
        WriteUInt32(bytes, 1024 + 0x10, 1);
        WriteUInt32(bytes, 1024 + 0x18, 2_000_000_000);
        WriteDigest(bytes, 1024 + 0x20, SHA1.HashData(bytes.AsSpan(2048)));
        WriteHeaderDigest(bytes, 1024);
        return bytes;
    }

    private static byte[] BuildIndex1(uint fdtOffset = 256u)
    {
        const int fileSegmentOffset = 0x800;
        const int folderSegmentOffset = 0x820;
        const int fileSegmentSize = 32;
        var bytes = BuildIndexHeader(
            isIndex2: false,
            length: 0x830,
            fileSegmentOffset,
            fileSegmentSize,
            folderSegmentOffset,
            16);

        var folderHash = SqPackIndexEditor.ComputePathHash("common/font");
        var fdtHash = SqPackIndexEditor.ComputePathHash("axis_12.fdt");
        var texHash = SqPackIndexEditor.ComputePathHash("font1.tex");

        // INDEX1 file entries store FileNameHash first, then FolderPathHash.
        WriteUInt32(bytes, fileSegmentOffset, fdtHash);
        WriteUInt32(bytes, fileSegmentOffset + 4, folderHash);
        WriteUInt32(bytes, fileSegmentOffset + 8, fdtOffset);
        WriteUInt32(bytes, fileSegmentOffset + 12, 0);

        WriteUInt32(bytes, fileSegmentOffset + 16, texHash);
        WriteUInt32(bytes, fileSegmentOffset + 20, folderHash);
        WriteUInt32(bytes, fileSegmentOffset + 24, 256);
        WriteUInt32(bytes, fileSegmentOffset + 28, 0);

        WriteUInt32(bytes, folderSegmentOffset, folderHash);
        WriteUInt32(bytes, folderSegmentOffset + 4, fileSegmentOffset);
        WriteUInt32(bytes, folderSegmentOffset + 8, fileSegmentSize);
        WriteUInt32(bytes, folderSegmentOffset + 12, 0);

        WriteSegmentDigest(bytes, 0x410, fileSegmentOffset, fileSegmentSize);
        WriteSegmentDigest(bytes, 0x4EC, folderSegmentOffset, 16);
        WriteIndexHeaderDigest(bytes);
        return bytes;
    }

    private static byte[] BuildIndex2()
    {
        const int fileSegmentOffset = 0x800;
        const int fileSegmentSize = 16;
        var bytes = BuildIndexHeader(
            isIndex2: true,
            length: 0x810,
            fileSegmentOffset,
            fileSegmentSize,
            0,
            0);

        var fdtHash = SqPackIndexEditor.ComputePathHash("common/font/axis_12.fdt");
        var texHash = SqPackIndexEditor.ComputePathHash("common/font/font1.tex");

        WriteUInt32(bytes, fileSegmentOffset, fdtHash);
        WriteUInt32(bytes, fileSegmentOffset + 4, 256);
        WriteUInt32(bytes, fileSegmentOffset + 8, texHash);
        WriteUInt32(bytes, fileSegmentOffset + 12, 256);

        WriteSegmentDigest(bytes, 0x410, fileSegmentOffset, fileSegmentSize);
        WriteIndexHeaderDigest(bytes);
        return bytes;
    }

    private static byte[] BuildIndex2WithSynonym()
    {
        const int fileSegmentOffset = 0x800;
        const int fileSegmentSize = 16;
        const int synonymSegmentOffset = fileSegmentOffset + fileSegmentSize;
        const int synonymSegmentSize = 256;
        var bytes = BuildIndexHeader(
            isIndex2: true,
            length: synonymSegmentOffset + synonymSegmentSize,
            fileSegmentOffset,
            fileSegmentSize,
            0,
            0);

        var fdtHash = SqPackIndexEditor.ComputePathHash("common/font/axis_12.fdt");
        var texHash = SqPackIndexEditor.ComputePathHash("common/font/font1.tex");

        // The primary FDT hash entry belongs to a colliding path at offset 256.
        // The exact FDT path is represented by its INDEX2 synonym at offset 384.
        WriteUInt32(bytes, fileSegmentOffset, fdtHash);
        WriteUInt32(bytes, fileSegmentOffset + 4, 256);
        WriteUInt32(bytes, fileSegmentOffset + 8, texHash);
        WriteUInt32(bytes, fileSegmentOffset + 12, 256);

        WriteUInt32(bytes, synonymSegmentOffset, fdtHash);
        WriteUInt32(bytes, synonymSegmentOffset + 4, 0);
        WriteUInt32(bytes, synonymSegmentOffset + 8, 384);
        WriteUInt32(bytes, synonymSegmentOffset + 12, 0);
        Encoding.UTF8.GetBytes("common/font/axis_12.fdt")
            .CopyTo(bytes, synonymSegmentOffset + 16);

        WriteUInt32(bytes, 0x454, synonymSegmentOffset);
        WriteUInt32(bytes, 0x458, synonymSegmentSize);
        WriteSegmentDigest(bytes, 0x410, fileSegmentOffset, fileSegmentSize);
        WriteSegmentDigest(bytes, 0x45C, synonymSegmentOffset, synonymSegmentSize);
        WriteIndexHeaderDigest(bytes);
        return bytes;
    }

    private static byte[] BuildIndexHeader(
        bool isIndex2,
        int length,
        int fileSegmentOffset,
        int fileSegmentSize,
        int folderSegmentOffset,
        int folderSegmentSize)
    {
        var bytes = new byte[length];
        "SqPack"u8.CopyTo(bytes);
        WriteUInt32(bytes, 0x0C, 1024);
        WriteUInt32(bytes, 0x14, 2);

        WriteUInt32(bytes, 0x400, 1024);
        WriteUInt32(bytes, 0x404, 1);
        WriteUInt32(bytes, 0x408, (uint)fileSegmentOffset);
        WriteUInt32(bytes, 0x40C, (uint)fileSegmentSize);
        WriteUInt32(bytes, 0x450, 1);
        WriteUInt32(bytes, 0x454, 0);
        WriteUInt32(bytes, 0x458, 0);
        WriteEmptySegmentDigest(bytes, 0x45C);

        WriteUInt32(bytes, 0x49C, 0);
        WriteUInt32(bytes, 0x4A0, 0);
        WriteEmptySegmentDigest(bytes, 0x4A4);

        WriteUInt32(bytes, 0x4E4, (uint)folderSegmentOffset);
        WriteUInt32(bytes, 0x4E8, (uint)folderSegmentSize);
        if (isIndex2)
        {
            WriteEmptySegmentDigest(bytes, 0x4EC);
        }

        WriteUInt32(bytes, 0x52C, isIndex2 ? 2u : 0u);
        return bytes;
    }

    private static void WriteSegmentDigest(byte[] bytes, int digestOffset, int segmentOffset, int segmentSize)
    {
        WriteDigest(bytes, digestOffset, SHA1.HashData(bytes.AsSpan(segmentOffset, segmentSize)));
    }

    private static void WriteEmptySegmentDigest(byte[] bytes, int digestOffset) =>
        WriteDigest(bytes, digestOffset, SHA1.HashData([]));

    private static void WriteIndexHeaderDigest(byte[] bytes)
    {
        WriteDigest(bytes, 0x7C0, SHA1.HashData(bytes.AsSpan(0x400, 0x400 - 64)));
    }

    private static void WriteHeaderDigest(byte[] bytes, int offset)
    {
        var digest = SHA1.HashData(bytes.AsSpan(offset, 960));
        WriteDigest(bytes, offset + 960, digest);
    }

    private static void WriteDigest(byte[] bytes, int offset, byte[] digest)
    {
        Array.Clear(bytes, offset, 64);
        digest.CopyTo(bytes, offset);
    }

    private static void WriteUInt32(byte[] bytes, int offset, uint value) =>
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset, 4), value);

    private static SqPackFontApplyPlan CreatePlan() =>
        new(
            "0123456789abcdef0123456789abcdef",
            "Synthetic FFXIV Font",
            "1.3s",
            new string('A', 64),
            [],
            [
                new SqPackFontApplyPlanEntry(
                    "Axis Font",
                    "common/font/axis_12.fdt",
                    "000000",
                    0,
                    256,
                    true,
                    null,
                    null,
                    null),
                new SqPackFontApplyPlanEntry(
                    "Font Texture",
                    "common/font/font1.tex",
                    "000000",
                    256,
                    256,
                    true,
                    null,
                    null,
                    null)
            ],
            []);

    private static IReadOnlyDictionary<string, byte[]> CreatePayloads() =>
        new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["common/font/axis_12.fdt"] = BuildFdtBlock(),
            ["common/font/font1.tex"] = BuildTexBlock()
        };

    private static byte[] BuildFdtBlock()
    {
        var bytes = new byte[256];
        WriteUInt32(bytes, 0, 128);
        WriteUInt32(bytes, 4, 2);
        WriteUInt32(bytes, 8, 32000);
        WriteUInt32(bytes, 20, 2);

        // Type 2 file block table stores the relative offset to each block.
        WriteUInt32(bytes, 24, 0);
        WriteUInt32(bytes, 32, 32);

        // Each Type 2 data block has a 16-byte header followed by compressed data.
        WriteUInt32(bytes, 128, 16);
        WriteUInt32(bytes, 132, 0);
        WriteUInt32(bytes, 136, 4);
        WriteUInt32(bytes, 140, 16000);
        Encoding.ASCII.GetBytes("FDT1").CopyTo(bytes, 144);

        WriteUInt32(bytes, 160, 16);
        WriteUInt32(bytes, 164, 0);
        WriteUInt32(bytes, 168, 4);
        WriteUInt32(bytes, 172, 16000);
        Encoding.ASCII.GetBytes("FDT2").CopyTo(bytes, 176);
        return bytes;
    }

    private static byte[] BuildTexBlock()
    {
        var bytes = new byte[256];
        WriteUInt32(bytes, 0, 128);
        WriteUInt32(bytes, 4, 4);
        WriteUInt32(bytes, 8, 84);
        WriteUInt32(bytes, 20, 1);
        WriteUInt32(bytes, 24, 80);
        WriteUInt32(bytes, 28, 4);
        WriteUInt32(bytes, 32, 4);
        WriteUInt32(bytes, 36, 0);
        WriteUInt32(bytes, 40, 1);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(44, 2), 4);
        Encoding.ASCII.GetBytes("TEX!").CopyTo(bytes, 208);
        return bytes;
    }

    private static Dictionary<string, byte[]> CaptureTargets(TestFixture fixture) =>
        new(StringComparer.OrdinalIgnoreCase)
        {
            [Path.GetFileName(fixture.Data)] = File.ReadAllBytes(fixture.Data),
            [Path.GetFileName(fixture.Index1)] = File.ReadAllBytes(fixture.Index1),
            [Path.GetFileName(fixture.Index2)] = File.ReadAllBytes(fixture.Index2)
        };

    private static bool FilesEqual(TestFixture fixture, IReadOnlyDictionary<string, byte[]> originals) =>
        File.ReadAllBytes(fixture.Data).AsSpan().SequenceEqual(originals[Path.GetFileName(fixture.Data)]) &&
        File.ReadAllBytes(fixture.Index1).AsSpan().SequenceEqual(originals[Path.GetFileName(fixture.Index1)]) &&
        File.ReadAllBytes(fixture.Index2).AsSpan().SequenceEqual(originals[Path.GetFileName(fixture.Index2)]);

    private sealed record TestFixture(
        string Root,
        string GameDirectory,
        string Data,
        string Index1,
        string Index2);
}
