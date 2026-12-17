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
                    x.ModOffset == 0 && x.ModSize == CreateOpaqueSqPackFontPayload().Length &&
                    x.DatFile.Equals("000000", StringComparison.OrdinalIgnoreCase)));

            var extracted = service.ReadResourcePayloads(imported.Id, simplePlan);
            Check("resource extraction returns the exact MPD byte ranges for FDT and TEX",
                extracted["common/font/sample.fdt"].SequenceEqual(CreateOpaqueSqPackFontPayload()) &&
                extracted["common/font/sample.tex"].SequenceEqual(Encoding.UTF8.GetBytes("4567")));

            var fdtOnly = service.ReadFdtResourcePayloads(imported.Id, simplePlan);
            Check("FDT-only range reads do not load unrelated TEX blobs",
                fdtOnly.Count == 1 &&
                fdtOnly.ContainsKey("common/font/sample.fdt") &&
                fdtOnly["common/font/sample.fdt"].SequenceEqual(CreateOpaqueSqPackFontPayload()));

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
                    .SequenceEqual(CreateOpaqueSqPackFontPayload()));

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

            var opaqueResourcePackage = Path.Combine(root, "opaque-sqpack-font.ttmp2");
            var opaquePayload = CreateOpaqueSqPackFontPayload();
            CreateSimplePackage(opaqueResourcePackage, fdtPayload: opaquePayload);
            var opaqueImported = service.ImportPackage(opaqueResourcePackage, "Opaque SqPack Font");
            var opaqueInspection = service.InspectProfile(opaqueImported.Id);
            var opaquePlan = service.BuildApplyPlan(opaqueImported.Id);
            var opaquePayloads = service.ReadResourcePayloads(opaqueImported.Id, opaquePlan);
            Check("SqPack-encoded FDT payloads are kept opaque and are not rejected for lacking a raw fcsv header",
                opaqueInspection.FdtResourceCount == 1 &&
                opaquePlan.Resources.Any(x => x.FullPath.EndsWith(".fdt", StringComparison.OrdinalIgnoreCase)) &&
                opaquePayloads["common/font/sample.fdt"].SequenceEqual(opaquePayload));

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
                service.GetProfiles().Count == 3 &&
                !Directory.Exists(Path.Combine(store, "SIF_SqPackFont_" + wizardImported.Id)) &&
                service.GetProfiles().Any(x => x.Id == imported.Id) &&
                service.GetProfiles().Any(x => x.Id == dat7Imported.Id) &&
                service.GetProfiles().Any(x => x.Id == opaqueImported.Id));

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
        var fdt = fdtPayload ?? CreateOpaqueSqPackFontPayload();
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
        var fdtA = CreateOpaqueSqPackFontPayload();
        var fdtB = CreateOpaqueSqPackFontPayload();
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

    private static byte[] CreateOpaqueSqPackFontPayload()
    {
        // MPD resources are SqPack-compressed blobs, not raw FDT files.
        // This opaque test payload intentionally does not begin with "fcsv":
        // only TexTools' decompression/resource pipeline may interpret it.
        return Encoding.ASCII.GetBytes("SQPACK-TYPE2-OPAQUE-FDT-RESOURCE");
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
