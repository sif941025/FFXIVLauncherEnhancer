using System.IO.Compression;
using System.Text;
using FFXIVLauncherEnhancer.Services;

public static class Ttmp2InspectorTests
{
    public static int Run()
    {
        var failures = 0;
        var assertions = 0;
        var root = Path.Combine(Path.GetTempPath(), "FFXIVLauncherEnhancer-TTMP2Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            var inspector = new Ttmp2Inspector();

            var simplePackage = Path.Combine(root, "simple-fonts.ttmp2");
            CreatePackage(simplePackage,
                """
                {
                  "TTMPVersion": "1.3s",
                  "Name": "Font Test",
                  "Author": "Test Author",
                  "Version": "1.0",
                  "MinimumFrameworkVersion": "1.3.0.0",
                  "SimpleModsList": [
                    {
                      "Name": "Font A",
                      "Category": "Raw File Imports",
                      "FullPath": "common/font/axis_12.fdt",
                      "ModOffset": 0,
                      "ModSize": 8,
                      "DatFile": "000000",
                      "IsDefault": true
                    },
                    {
                      "Name": "Font Texture",
                      "Category": "Raw File Imports",
                      "FullPath": "common/font/axis_12.tex",
                      "ModOffset": 8,
                      "ModSize": 8,
                      "DatFile": "000000",
                      "IsDefault": true
                    }
                  ]
                }
                """,
                new byte[16]);

            var simple = inspector.Inspect(simplePackage);
            Check("legacy TTMP 1.3 simple package is recognized", simple.IsValid && simple.PackageType == "Simple");
            Check("simple package metadata is read", simple.PackageName == "Font Test" && simple.Author == "Test Author");
            Check("FDT and TEX font files are classified", simple.FdtResourceCount == 1 && simple.TexResourceCount == 1 && simple.FontResourceCount == 2);
            Check("IsDefault entries are retained as real resource entries", simple.DefaultResourceCount == 2 && simple.Resources.Count == 2);
            Check("valid MPD offset and size ranges are accepted", simple.Resources.All(x => x.IsPayloadRangeValid));
            Check("MPD size is read from the archive entry", simple.MpdLength == 16);

            var wizardPackage = Path.Combine(root, "wizard.ttmp2");
            CreatePackage(wizardPackage,
                """
                {
                  "TTMPVersion": "2.1w",
                  "Name": "Wizard Test",
                  "ModPackPages": [
                    {
                      "PageIndex": 0,
                      "ModGroups": [
                        {
                          "GroupName": "Font Style",
                          "SelectionType": "Single",
                          "OptionList": [
                            {
                              "Name": "Round",
                              "Description": "Rounded typeface",
                              "ModsJsons": [
                                {
                                  "Name": "Round Font",
                                  "FullPath": "common/font/round.fdt",
                                  "ModOffset": 0,
                                  "ModSize": 16,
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
                """,
                new byte[16]);

            var wizard = inspector.Inspect(wizardPackage);
            Check("wizard package selection hierarchy is parsed", wizard.IsValid && wizard.PackageType == "Wizard");
            Check("wizard option metadata and resource count are preserved",
                wizard.Options.Count == 1 &&
                wizard.Options[0].GroupName == "Font Style" &&
                wizard.Options[0].Name == "Round" &&
                wizard.Options[0].FontResourceCount == 1);

            var invalidRangePackage = Path.Combine(root, "invalid-range.ttmp2");
            CreatePackage(invalidRangePackage,
                """
                {
                  "TTMPVersion": "1.3s",
                  "SimpleModsList": [
                    {
                      "Name": "Out of range",
                      "FullPath": "common/font/bad.fdt",
                      "ModOffset": 12,
                      "ModSize": 8,
                      "IsDefault": false
                    }
                  ]
                }
                """,
                new byte[16]);
            var invalidRange = inspector.Inspect(invalidRangePackage);
            Check("out-of-range MPD payload is rejected", !invalidRange.IsValid && invalidRange.UnsafeResourceCount == 1);

            var traversalPackage = Path.Combine(root, "traversal.ttmp2");
            CreatePackage(traversalPackage,
                """
                {
                  "TTMPVersion": "1.3s",
                  "SimpleModsList": [
                    {
                      "Name": "Traversal",
                      "FullPath": "../outside.fdt",
                      "ModOffset": 0,
                      "ModSize": 8,
                      "IsDefault": false
                    }
                  ]
                }
                """,
                new byte[16]);
            var traversal = inspector.Inspect(traversalPackage);
            Check("path traversal entries are rejected", !traversal.IsValid && traversal.UnsafeResourceCount == 1);

            var missingDataPackage = Path.Combine(root, "missing-data.ttmp2");
            using (var file = File.Create(missingDataPackage))
            using (var archive = new ZipArchive(file, ZipArchiveMode.Create))
            {
                var manifest = archive.CreateEntry("TTMPL.mpl");
                using var writer = new StreamWriter(manifest.Open(), new UTF8Encoding(false));
                writer.Write("""{"TTMPVersion":"1.3s","SimpleModsList":[]}""");
            }
            var missingData = inspector.Inspect(missingDataPackage);
            Check("archives without an MPD data entry are rejected", !missingData.IsValid);

            var corruptPackage = Path.Combine(root, "corrupt.ttmp2");
            File.WriteAllText(corruptPackage, "not a zip archive");
            var corrupt = inspector.Inspect(corruptPackage);
            Check("corrupted ZIP archives return a validation error", !corrupt.IsValid);

            var wrongExtension = Path.Combine(root, "not-a-pack.zip");
            File.WriteAllBytes(wrongExtension, File.ReadAllBytes(simplePackage));
            Check("non-TTMP2 extensions are rejected", !inspector.Inspect(wrongExtension).IsValid);

            Console.WriteLine();
            Console.WriteLine($"{assertions - failures}/{assertions} TTMP2 inspector tests passed.");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"FAIL  TTMP2 inspector test setup: {ex}");
            failures++;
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
                // Test cleanup is best-effort.
            }
        }

        return failures;

        void Check(string name, bool passed)
        {
            assertions++;
            Console.WriteLine($"{(passed ? "PASS" : "FAIL")}  {name}");
            if (!passed)
                failures++;
        }
    }

    private static void CreatePackage(string path, string manifest, byte[] mpd)
    {
        using var file = File.Create(path);
        using var archive = new ZipArchive(file, ZipArchiveMode.Create);

        var manifestEntry = archive.CreateEntry("TTMPL.mpl", CompressionLevel.Optimal);
        using (var writer = new StreamWriter(manifestEntry.Open(), new UTF8Encoding(false)))
            writer.Write(manifest);

        var dataEntry = archive.CreateEntry("TTMPD.mpd", CompressionLevel.NoCompression);
        using var stream = dataEntry.Open();
        stream.Write(mpd);
    }
}
