using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using FFXIVLauncherEnhancer.Models;

namespace FFXIVLauncherEnhancer.Services;

/// <summary>
/// Read-only TTMP2 inspection. This class never extracts MPD payloads and never writes game files.
/// </summary>
public sealed class Ttmp2Inspector
{
    private const long MaximumManifestBytes = 8 * 1024 * 1024;
    private const int MaximumArchiveEntries = 100_000;

    public Ttmp2InspectionResult Inspect(string packagePath)
    {
        var errors = new List<string>();
        var warnings = new List<string>();
        var resources = new List<Ttmp2ResourceEntry>();
        var options = new List<Ttmp2OptionSummary>();

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(packagePath);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return Empty(packagePath, $"The package path is invalid: {ex.Message}");
        }

        if (!string.Equals(Path.GetExtension(fullPath), ".ttmp2", StringComparison.OrdinalIgnoreCase))
            return Empty(fullPath, "Only .ttmp2 packages are supported.");

        if (!File.Exists(fullPath))
            return Empty(fullPath, "The selected TTMP2 file does not exist.");

        try
        {
            using var file = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var archive = new ZipArchive(file, ZipArchiveMode.Read, leaveOpen: false);

            if (archive.Entries.Count > MaximumArchiveEntries)
                return Empty(fullPath, $"The archive contains too many entries ({archive.Entries.Count}).");

            var manifestEntries = archive.Entries
                .Where(x => string.Equals(Path.GetExtension(x.FullName), ".mpl", StringComparison.OrdinalIgnoreCase))
                .ToList();
            var dataEntries = archive.Entries
                .Where(x => string.Equals(Path.GetExtension(x.FullName), ".mpd", StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (manifestEntries.Count != 1)
                return Empty(fullPath, $"Expected exactly one .mpl manifest; found {manifestEntries.Count}.");

            if (dataEntries.Count != 1)
                return Empty(fullPath, $"Expected exactly one .mpd data entry; found {dataEntries.Count}.");

            var manifestEntry = manifestEntries[0];
            var dataEntry = dataEntries[0];

            if (manifestEntry.Length <= 0 || manifestEntry.Length > MaximumManifestBytes)
                return Empty(fullPath, $"The .mpl manifest size is invalid ({manifestEntry.Length} bytes).");

            string manifestJson;
            using (var stream = manifestEntry.Open())
            using (var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
            {
                manifestJson = reader.ReadToEnd();
            }

            using var document = JsonDocument.Parse(manifestJson, new JsonDocumentOptions
            {
                AllowTrailingCommas = false,
                CommentHandling = JsonCommentHandling.Disallow,
                MaxDepth = 64
            });

            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return Empty(fullPath, "The .mpl manifest root must be a JSON object.");

            var packageName = ReadString(root, "Name");
            var author = ReadString(root, "Author");
            var packageVersion = ReadString(root, "Version");
            var ttmpVersion = ReadString(root, "TTMPVersion");
            var minimumFrameworkVersion = ReadString(root, "MinimumFrameworkVersion");
            var packageType = GetPackageType(ttmpVersion);

            if (string.IsNullOrWhiteSpace(ttmpVersion))
                errors.Add("The manifest does not contain TTMPVersion.");
            else if (packageType == "Unknown")
                warnings.Add($"Unrecognized TTMP package type suffix in '{ttmpVersion}'.");

            var mpdLength = dataEntry.Length;

            if (TryGetProperty(root, "SimpleModsList", out var simpleList))
            {
                if (simpleList.ValueKind == JsonValueKind.Array)
                {
                    AddResources(
                        simpleList,
                        mpdLength,
                        resources,
                        errors,
                        pageIndex: null,
                        groupName: null,
                        optionName: null);
                }
                else
                {
                    errors.Add("SimpleModsList exists but is not an array.");
                }
            }

            if (TryGetProperty(root, "ModPackPages", out var pagesElement))
            {
                if (pagesElement.ValueKind == JsonValueKind.Array)
                {
                    var fallbackPageIndex = 0;

                    foreach (var page in pagesElement.EnumerateArray())
                    {
                        if (page.ValueKind != JsonValueKind.Object)
                        {
                            errors.Add("A ModPackPages entry is not an object.");
                            continue;
                        }

                        var pageIndex = ReadInt32(page, "PageIndex") ?? fallbackPageIndex;
                        fallbackPageIndex++;

                        if (!TryGetProperty(page, "ModGroups", out var groups) ||
                            groups.ValueKind != JsonValueKind.Array)
                        {
                            continue;
                        }

                        foreach (var group in groups.EnumerateArray())
                        {
                            if (group.ValueKind != JsonValueKind.Object)
                                continue;

                            var groupName = ReadString(group, "GroupName");
                            var selectionType = ReadString(group, "SelectionType");

                            if (!TryGetProperty(group, "OptionList", out var optionList) ||
                                optionList.ValueKind != JsonValueKind.Array)
                            {
                                continue;
                            }

                            foreach (var option in optionList.EnumerateArray())
                            {
                                if (option.ValueKind != JsonValueKind.Object)
                                    continue;

                                var optionName = ReadString(option, "Name");
                                var description = ReadString(option, "Description");
                                var resourceStart = resources.Count;

                                if (TryGetProperty(option, "ModsJsons", out var optionResources))
                                {
                                    if (optionResources.ValueKind == JsonValueKind.Array)
                                    {
                                        AddResources(
                                            optionResources,
                                            mpdLength,
                                            resources,
                                            errors,
                                            pageIndex,
                                            groupName,
                                            optionName);
                                    }
                                    else
                                    {
                                        errors.Add($"Option '{optionName}' has a ModsJsons value that is not an array.");
                                    }
                                }

                                var optionResourceCount = resources.Count - resourceStart;
                                options.Add(new Ttmp2OptionSummary(
                                    pageIndex,
                                    groupName,
                                    optionName,
                                    description,
                                    selectionType,
                                    optionResourceCount,
                                    resources.Skip(resourceStart).Count(x => x.IsFontRelated)));
                            }
                        }
                    }
                }
                else
                {
                    errors.Add("ModPackPages exists but is not an array.");
                }
            }

            if (resources.Count == 0)
                errors.Add("The manifest does not contain any resource entries.");

            foreach (var duplicate in resources
                         .GroupBy(x => x.FullPath, StringComparer.OrdinalIgnoreCase)
                         .Where(x => x.Count() > 1))
            {
                warnings.Add(
                    $"The manifest contains {duplicate.Count()} entries for '{duplicate.Key}'. " +
                    "The package may rely on option selection or last-entry precedence.");
            }

            var unsupportedCount = resources.Count(x => x.ResourceType == "OTHER");
            if (unsupportedCount > 0)
            {
                warnings.Add(
                    $"{unsupportedCount} resource(s) are not FDT/TEX files. " +
                    "The first implementation is intended for font resources only.");
            }

            if (dataEntry.Length <= 0)
                errors.Add("The .mpd data entry is empty.");

            return new Ttmp2InspectionResult(
                fullPath,
                packageName,
                author,
                packageVersion,
                ttmpVersion,
                packageType,
                minimumFrameworkVersion,
                manifestEntry.FullName,
                dataEntry.FullName,
                mpdLength,
                resources,
                options,
                warnings,
                errors);
        }
        catch (Exception ex) when (
            ex is InvalidDataException or IOException or UnauthorizedAccessException or
            JsonException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            return Empty(fullPath, $"Unable to inspect the TTMP2 package: {ex.Message}");
        }
    }

    private static void AddResources(
        JsonElement array,
        long mpdLength,
        List<Ttmp2ResourceEntry> resources,
        List<string> errors,
        int? pageIndex,
        string? groupName,
        string? optionName)
    {
        var entryIndex = 0;

        foreach (var element in array.EnumerateArray())
        {
            entryIndex++;

            if (element.ValueKind != JsonValueKind.Object)
            {
                errors.Add($"Resource entry {entryIndex} is not an object.");
                continue;
            }

            var name = ReadString(element, "Name");
            var category = ReadString(element, "Category");
            var fullPath = ReadString(element, "FullPath");
            var datFile = ReadString(element, "DatFile");
            var modOffset = ReadInt64(element, "ModOffset");
            var modSize = ReadInt64(element, "ModSize");
            var isDefault = ReadBoolean(element, "IsDefault");

            var pathSafe = IsSafeInternalPath(fullPath);
            var rangeValid =
                modOffset.HasValue &&
                modSize.HasValue &&
                modOffset.Value >= 0 &&
                modSize.Value > 0 &&
                modOffset.Value <= mpdLength &&
                modSize.Value <= mpdLength - modOffset.Value;

            var resourceType = GetResourceType(fullPath);

            if (!pathSafe)
                errors.Add($"Resource entry {entryIndex} has an unsafe or empty internal path.");

            if (!rangeValid)
                errors.Add($"Resource entry '{fullPath}' has an invalid MPD offset/size range.");

            resources.Add(new Ttmp2ResourceEntry(
                name,
                category,
                fullPath,
                modOffset ?? -1,
                modSize ?? -1,
                datFile,
                isDefault,
                resourceType,
                pathSafe,
                rangeValid,
                pageIndex,
                groupName,
                optionName));
        }
    }

    private static string GetPackageType(string version)
    {
        if (version.EndsWith("s", StringComparison.OrdinalIgnoreCase))
            return "Simple";
        if (version.EndsWith("w", StringComparison.OrdinalIgnoreCase))
            return "Wizard";
        if (version.EndsWith("b", StringComparison.OrdinalIgnoreCase))
            return "Backup";
        return "Unknown";
    }

    private static string GetResourceType(string path)
    {
        var extension = Path.GetExtension(path);

        if (extension.Equals(".fdt", StringComparison.OrdinalIgnoreCase))
            return "FDT";

        if (extension.Equals(".tex", StringComparison.OrdinalIgnoreCase))
            return "TEX";

        return "OTHER";
    }

    private static bool IsSafeInternalPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) ||
            path.StartsWith("/", StringComparison.Ordinal) ||
            path.StartsWith("\\", StringComparison.Ordinal) ||
            path.Contains(':') ||
            path.Any(char.IsControl))
        {
            return false;
        }

        var segments = path.Split(['/', '\\'], StringSplitOptions.None);
        return segments.Length > 0 &&
               segments.All(x => !string.IsNullOrWhiteSpace(x) && x != "." && x != "..");
    }

    private static bool TryGetProperty(JsonElement element, string name, out JsonElement value)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    return true;
                }
            }
        }

        value = default;
        return false;
    }

    private static string ReadString(JsonElement element, string name)
    {
        return TryGetProperty(element, name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;
    }

    private static long? ReadInt64(JsonElement element, string name)
    {
        return TryGetProperty(element, name, out var value) &&
               value.ValueKind == JsonValueKind.Number &&
               value.TryGetInt64(out var number)
            ? number
            : null;
    }

    private static int? ReadInt32(JsonElement element, string name)
    {
        var value = ReadInt64(element, name);
        return value is >= int.MinValue and <= int.MaxValue ? (int)value.Value : null;
    }

    private static bool ReadBoolean(JsonElement element, string name)
    {
        return TryGetProperty(element, name, out var value) &&
               value.ValueKind == JsonValueKind.True;
    }

    private static Ttmp2InspectionResult Empty(string packagePath, string error)
    {
        return new Ttmp2InspectionResult(
            packagePath,
            string.Empty,
            string.Empty,
            string.Empty,
            string.Empty,
            "Unknown",
            string.Empty,
            string.Empty,
            string.Empty,
            0,
            [],
            [],
            [],
            [error]);
    }
}
