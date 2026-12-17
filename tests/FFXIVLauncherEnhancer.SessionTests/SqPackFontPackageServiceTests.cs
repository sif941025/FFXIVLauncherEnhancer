using System.IO.Compression;
using System.Text;
using FFXIVLauncherEnhancer.Services;

public static class SqPackFontPackageServiceTests
{
    public static int Run()
    {
        var failures = 0;
        var assertions = 0;
        var root = Path.Combine(
            Path.GetTempPath(),
            "FFXIVLauncherEnhancer-SqPackFontTests",
            Guid.NewGuid().ToString("N"));
        var store = Path.Combine(root, "FontProfiles");
        var simplePackage = Path.Combine(root, "simple-font.ttmp2");
        var dat7Package = Path.Combine(root, "font-in-dat7.ttmp2");
        var wizardPackage = Path.Combine(root, "wizard-font.ttmp2");
        var unsafePackage = Path.Combine(root, "unsafe-font.ttmp2");
        var legacyPackage = Path.Combine(root, "legacy-font.ttmp");

        try
        {
            Directory.CreateDirectory(root);
            CreateSimplePackage(simplePackage);
            CreateSimplePackage(dat7Package, "000000.win32.dat7");
            CreateWizardPackage(wizardPackage);
            CreateUnsafePackage(unsafePackage);
            File.WriteAllText(legacyPackage, "legacy archive placeholder");

            var service = new SqPackFontPackageService(store);

            Check("the new font importer only accepts TTMP2 packages",
                SqPackFontPackageService.IsSupportedPackage(simplePackage) &&
                !SqPackFontPackageService.IsSupportedPackage(legacyPackage) &&
                !SqPackFontPackageService.IsSupportedPackage(Path.Combine(root, "TTMPL.mpl")));

            var legacyRejected = false;
            try
            {
                _ = service.ImportPackage(legacyPackage, "Legacy");
            }
            catch (FileNotFoundException)
            {
                legacyRejected = true;
            }
            catch (InvalidDataException)
            {
                legacyRejected = true;
            }
            Check("Legacy TTMP and loose MPL imports are rejected", legacyRejected);

            var imported = service.ImportPackage(simplePackage, "繁體中文字體");
            Check("a valid 1.3s TTMP2 font package imports into the Enhancer-owned store",
                imported.TtmpVersion == "1.3s" &&
                imported.FontResourceCount == 2 &&
                File.Exists(imported.PackagePath));

            var normalizedPackagePath = Path.GetFullPath(imported.PackagePath);
            var normalizedStorePath = Path.GetFullPath(store) + Path.DirectorySeparatorChar;
            Check("profile files are stored inside the configured Enhancer-owned package folder",
                normalizedPackagePath.StartsWith(normalizedStorePath, StringComparison.OrdinalIgnoreCase) &&
                Path.GetFileName(normalizedPackagePath) == "package.ttmp2" &&
                !normalizedPackagePath.Contains("TexToolsMods", StringComparison.OrdinalIgnoreCase));

            var listed = service.GetProfiles();
            Check("stored font profiles are listed as staged SqPack packages",
                listed.Count == 1 &&
                listed[0].Id == imported.Id &&
                listed[0].Name == "繁體中文字體" &&
                listed[0].PackageType == "Simple");

            var simpleInspection = service.InspectProfile(imported.Id);
            Check("the staged package retains the original TTMP2 resource manifest",
                simpleInspection.Resources.Count == 3 &&
                simpleInspection.DefaultResourceCount == 1);

            var simplePlan = service.BuildApplyPlan(imported.Id);
            Check("the simple apply plan includes only font FDT/TEX resources",
                simplePlan.Resources.Count == 2 &&
                simplePlan.Resources.All(x =>
                    x.FullPath.EndsWith(".fdt", StringComparison.OrdinalIgnoreCase) ||
                    x.FullPath.EndsWith(".tex", StringComparison.OrdinalIgnoreCase)));

            Check("the apply plan preserves IsDefault rather than silently dropping default entries",
                simplePlan.Resources.Count(x => x.IsDefault) == 1);

            Check("the apply plan preserves TTMPD offsets, sizes and DAT identities",
                simplePlan.Resources.Any(x =>
                    x.FullPath.EndsWith(".fdt", StringComparison.OrdinalIgnoreCase) &&
                    x.ModOffset == 0 && x.ModSize == CreateValidFdt().Length &&
                    x.DatFile.Equals("000000", StringComparison.OrdinalIgnoreCase)));

            var extracted = service.ReadResourcePayloads(imported.Id, simplePlan);
            Check("resource extraction returns the exact MPD byte ranges for FDT and TEX",
                extracted["common/font/sample.fdt"].SequenceEqual(CreateValidFdt()) &&
                extracted["common/font/sample.tex"].SequenceEqual(Encoding.UTF8.GetBytes("4567")));

            var stalePlanRejected = false;
            try
            {
                _ = service.ReadResourcePayloads(imported.Id, simplePlan with
                {
                    Resources =
                    [
                        simplePlan.Resources[0] with { ModOffset = 4 },
                        simplePlan.Resources[1]
                    ]
                });
            }
            catch (InvalidDataException)
            {
                stalePlanRejected = true;
            }
            Check("MPD extraction rejects a plan whose offsets no longer match the package manifest",
                stalePlanRejected);

            var dat7Imported = service.ImportPackage(dat7Package, "Font Package DAT7");
            var dat7Plan = service.BuildApplyPlan(dat7Imported.Id);
            Check("TTMP2 font packages referencing DAT7 are accepted and retain their source DAT identity",
                dat7Plan.Resources.Count == 2 &&
                dat7Plan.Resources.All(x => x.DatFile.Equals("000000.win32.dat7", StringComparison.OrdinalIgnoreCase)) &&
                service.ReadResourcePayloads(dat7Imported.Id, dat7Plan)["common/font/sample.fdt"]
                    .SequenceEqual(Encoding.UTF8.GetBytes("0123")));

            var wizardImported = service.ImportPackage(wizardPackage, "Wizard Font");
            var wizardInspection = service.InspectProfile(wizardImported.Id);
            Check("wizard TTMP2 options remain selectable metadata",
                wizardInspection.PackageType == "Wizard" &&
                wizardInspection.Options.Count == 2);

            var optionA = SqPackFontPackageService.CreateOptionKey(wizardInspection.Options[0]);
            var optionB = SqPackFontPackageService.CreateOptionKey(wizardInspection.Options[1]);

            var missingSelectionRejected = false;
            try
            {
                _ = service.BuildApplyPlan(wizardImported.Id);
            }
            catch (InvalidOperationException)
            {
                missingSelectionRejected = true;
            }
            Check("wizard font resources cannot be planned without an explicit option selection",
                missingSelectionRejected);

            var selectedPlan = service.BuildApplyPlan(wizardImported.Id, [optionA]);
            Check("a selected wizard option contributes only its font resources",
                selectedPlan.Resources.Count == 1 &&
                selectedPlan.Resources[0].OptionName == "Option A" &&
                selectedPlan.Resources[0].FullPath.EndsWith("option-a.fdt", StringComparison.OrdinalIgnoreCase));

            var singleSelectionRejected = false;
            try
            {
                _ = service.BuildApplyPlan(wizardImported.Id, [optionA, optionB]);
            }
            catch (InvalidOperationException)
            {
                singleSelectionRejected = true;
            }
            Check("single-selection wizard groups reject multiple checked options",
                singleSelectionRejected);

            var unknownOptionRejected = false;
            try
            {
                _ = service.BuildApplyPlan(wizardImported.Id, ["not-an-option"]);
            }
            catch (InvalidOperationException)
            {
                unknownOptionRejected = true;
            }
            Check("unknown wizard option identifiers are rejected",
                unknownOptionRejected);

            var unsafeRejected = false;
            try
            {
                _ = service.ImportPackage(unsafePackage, "Unsafe Font");
            }
            catch (InvalidDataException)
            {
                unsafeRejected = true;
            }
            Check("packages containing unsafe font paths are rejected before staging",
                unsafeRejected);

            var invalidFdtPackage = Path.Combine(root, "invalid-fdt.ttmp2");
            var invalidFdt = CreateValidFdt();
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(invalidFdt.AsSpan(0x24, 4), int.MaxValue);
            CreateSimplePackage(invalidFdtPackage, fdtPayload: invalidFdt);
            var invalidFdtRejected = false;
            try
            {
                _ = service.ImportPackage(invalidFdtPackage, "Malformed FDT");
            }
            catch (InvalidDataException ex)
            {
                invalidFdtRejected = ex.Message.Contains("FDT", StringComparison.OrdinalIgnoreCase) ||
                                     ex.Message.Contains("font", StringComparison.OrdinalIgnoreCase);
            }
            Check("malformed FDT table lengths are rejected before package staging",
                invalidFdtRejected && service.GetProfiles().Count == 3);

            var tamperPath = imported.PackagePath;
            File.AppendAllText(tamperPath, "tampered");
            var tamperRejected = false;
            try
            {
                _ = service.InspectProfile(imported.Id);
            }
            catch (InvalidDataException)
            {
                tamperRejected = true;
            }
            Check("stored TTMP2 content is SHA-256 verified before planning",
                tamperRejected);

            service.DeleteProfile(wizardImported.Id);
            Check("a staged package can be safely removed without touching game files",
                service.GetProfiles().Count == 2 &&
                !Directory.Exists(Path.Combine(store, "SIF_SqPackFont_" + wizardImported.Id)) &&
                service.GetProfiles().Any(x => x.Id == imported.Id) &&
                service.GetProfiles().Any(x => x.Id == dat7Imported.Id));

            Console.WriteLine();
            Console.WriteLine($"{assertions - failures}/{assertions} SqPack font package tests passed.");
            return failures;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"FAIL  SqPack font package test setup: {ex}");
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
                // Best-effort cleanup of isolated test data.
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

    private static void CreateSimplePackage(
        string path,
        string datFile = "000000",
        byte[]? fdtPayload = null)
    {
        var fdt = fdtPayload ?? CreateValidFdt();
        var texture = Encoding.UTF8.GetBytes("4567");
        var unrelated = Encoding.UTF8.GetBytes("89ab");
        var manifest = """
        {
          "TTMPVersion": "1.3s",
          "Name": "Sample Font",
          "Author": "Test",
          "Version": "1.0",
          "SimpleModsList": [
            {
              "Name": "Font FDT",
              "Category": "Font",
              "FullPath": "common/font/sample.fdt",
              "ModOffset": 0,
              "ModSize": __FDT_SIZE__,
              "DatFile": "000000",
              "IsDefault": true
            },
            {
              "Name": "Font TEX",
              "Category": "Font",
              "FullPath": "common/font/sample.tex",
              "ModOffset": __TEX_OFFSET__,
              "ModSize": 4,
              "DatFile": "000000",
              "IsDefault": false
            },
            {
              "Name": "Unrelated model",
              "Category": "Model",
              "FullPath": "chara/human/c0101/obj/body/b0001/model.mdl",
              "ModOffset": __MODEL_OFFSET__,
              "ModSize": 4,
              "DatFile": "000000",
              "IsDefault": false
            }
          ]
        }
        """;
        manifest = manifest
            .Replace("__FDT_SIZE__", fdt.Length.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("__TEX_OFFSET__", fdt.Length.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("__MODEL_OFFSET__", (fdt.Length + texture.Length).ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
        if (!datFile.Equals("000000", StringComparison.OrdinalIgnoreCase))
            manifest = manifest.Replace("\"DatFile\": \"000000\"", $"\"DatFile\": \"{datFile}\"", StringComparison.Ordinal);
        CreateArchive(path, manifest, fdt.Concat(texture).Concat(unrelated).ToArray());
    }

    private static void CreateWizardPackage(string path)
    {
        var fdtA = CreateValidFdt();
        var fdtB = CreateValidFdt();
        var manifest = """
        {
          "TTMPVersion": "1.3w",
          "Name": "Wizard Font",
          "Author": "Test",
          "Version": "1.0",
          "ModPackPages": [
            {
              "PageIndex": 0,
              "ModGroups": [
                {
                  "GroupName": "Font Style",
                  "SelectionType": "SingleSelection",
                  "OptionList": [
                    {
                      "Name": "Option A",
                      "Description": "First font style",
                      "ModsJsons": [
                        {
                          "Name": "Option A Font",
                          "Category": "Font",
                          "FullPath": "common/font/option-a.fdt",
                          "ModOffset": 0,
                          "ModSize": __FDT_SIZE__,
                          "DatFile": "000000",
                          "IsDefault": false
                        }
                      ]
                    },
                    {
                      "Name": "Option B",
                      "Description": "Second font style",
                      "ModsJsons": [
                        {
                          "Name": "Option B Font",
                          "Category": "Font",
                          "FullPath": "common/font/option-b.fdt",
                          "ModOffset": __SECOND_FDT_OFFSET__,
                          "ModSize": __FDT_SIZE__,
                          "DatFile": "000000",
                          "IsDefault": false
                        }
                      ]
                    }
                  ]
                }
              ]
            }
          ]
        }
        """;
        manifest = manifest
            .Replace("__FDT_SIZE__", fdtA.Length.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("__SECOND_FDT_OFFSET__", fdtA.Length.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
        CreateArchive(path, manifest, fdtA.Concat(fdtB).ToArray());
    }

    private static void CreateUnsafePackage(string path)
    {
        var manifest = """
        {
          "TTMPVersion": "1.3s",
          "Name": "Unsafe Font",
          "SimpleModsList": [
            {
              "Name": "Unsafe Font",
              "FullPath": "../escape.fdt",
              "ModOffset": 0,
              "ModSize": 4,
              "DatFile": "000000",
              "IsDefault": false
            }
          ]
        }
        """;
        CreateArchive(path, manifest, new byte[4]);
    }

    private static byte[] CreateValidFdt()
    {
        const int fontHeaderOffset = 0x20;
        const int kerningHeaderOffset = 0x50;
        var data = new byte[0x60];

        Encoding.ASCII.GetBytes("fcsv").CopyTo(data, 0);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(0x08, 4), fontHeaderOffset);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(0x0C, 4), kerningHeaderOffset);

        Encoding.ASCII.GetBytes("fthd").CopyTo(data, fontHeaderOffset);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(fontHeaderOffset + 0x04, 4), 1);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(fontHeaderOffset + 0x08, 4), 0);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(fontHeaderOffset + 0x10, 2), 256);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(fontHeaderOffset + 0x12, 2), 256);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(
            data.AsSpan(fontHeaderOffset + 0x14, 4),
            BitConverter.SingleToInt32Bits(12.0f));
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(fontHeaderOffset + 0x18, 4), 16);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(fontHeaderOffset + 0x1C, 4), 12);

        // One visible '?' glyph. Each glyph record is 16 bytes.
        var glyphOffset = fontHeaderOffset + 0x20;
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(glyphOffset, 4), 0x3F);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(glyphOffset + 0x04, 2), 0x3F);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(glyphOffset + 0x06, 2), 0);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(glyphOffset + 0x08, 2), 0);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(glyphOffset + 0x0A, 2), 0);
        data[glyphOffset + 0x0C] = 1;
        data[glyphOffset + 0x0D] = 1;

        Encoding.ASCII.GetBytes("knhd").CopyTo(data, kerningHeaderOffset);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(kerningHeaderOffset + 0x04, 4), 0);
        return data;
    }

    private static void CreateArchive(string path, string manifest, byte[] mpdData)
    {
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        var mpl = archive.CreateEntry("ExportedFont/TTMPL.mpl");
        using (var writer = new StreamWriter(mpl.Open(), Encoding.UTF8))
            writer.Write(manifest);

        var mpd = archive.CreateEntry("ExportedFont/TTMPD.mpd");
        using (var stream = mpd.Open())
            stream.Write(mpdData);
    }
}
