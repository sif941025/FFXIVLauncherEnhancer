using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using FFXIVLauncherEnhancer.Models;

namespace FFXIVLauncherEnhancer.Services;

/// <summary>
/// Stores and validates TTMP2 font packages for the SqPack workflow.
/// This class never writes to the live FFXIV installation.
/// </summary>
public sealed class SqPackFontPackageService
{
    private const string ProfilePrefix = "SIF_SqPackFont_";
    private const string MetadataFileName = "profile.json";
    private const string PackageFileName = "package.ttmp2";
    private const long MaximumPackageBytes = 512L * 1024 * 1024;
    private const long MaximumMpdBytes = 512L * 1024 * 1024;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private static readonly Regex DatFilePattern = new(
        @"^[0-9A-Fa-f]{6}(?:\.win32\.dat[0-7])?$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly string _profilesDirectory;
    private readonly Ttmp2Inspector _inspector;

    public SqPackFontPackageService(string? profilesDirectory = null, Ttmp2Inspector? inspector = null)
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        _profilesDirectory = Path.GetFullPath(
            string.IsNullOrWhiteSpace(profilesDirectory)
                ? Path.Combine(appData, "FFXIVLauncherEnhancer", "FontProfiles")
                : profilesDirectory);
        _inspector = inspector ?? new Ttmp2Inspector();
    }

    public string ProfilesDirectory => _profilesDirectory;

    public static bool IsSupportedPackage(string path) =>
        Path.GetExtension(path).Equals(".ttmp2", StringComparison.OrdinalIgnoreCase);

    public SqPackFontProfile ImportPackage(string packagePath, string? displayName = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packagePath);
        var sourcePath = Path.GetFullPath(packagePath);

        if (!File.Exists(sourcePath))
            throw new FileNotFoundException("The selected TTMP2 package was not found.", sourcePath);
        if (!IsSupportedPackage(sourcePath))
            throw new InvalidDataException("Only .ttmp2 packages are supported. Legacy .ttmp and loose .mpl imports have been removed.");

        var sourceInfo = new FileInfo(sourcePath);
        if (sourceInfo.Length <= 0 || sourceInfo.Length > MaximumPackageBytes)
            throw new InvalidDataException("The TTMP2 package is empty or exceeds the 512 MB import limit.");

        var inspection = _inspector.Inspect(sourcePath);
        ValidateFontPackage(inspection);
        ValidateFdtPayloads(sourcePath, inspection);

        var suggestedName = string.IsNullOrWhiteSpace(inspection.PackageName)
            ? Path.GetFileNameWithoutExtension(sourcePath)
            : inspection.PackageName;
        var packageName = NormalizeProfileName(
            string.IsNullOrWhiteSpace(displayName) ? suggestedName : displayName);
        var profileId = Guid.NewGuid().ToString("N");
        var finalDirectory = Path.Combine(_profilesDirectory, ProfilePrefix + profileId);
        var stagingDirectory = Path.Combine(_profilesDirectory, ".import-" + profileId);

        Directory.CreateDirectory(_profilesDirectory);
        Directory.CreateDirectory(stagingDirectory);

        try
        {
            var stagedPackage = Path.Combine(stagingDirectory, PackageFileName);
            File.Copy(sourcePath, stagedPackage, overwrite: false);
            var sha256 = ComputeSha256(stagedPackage);

            var metadata = new ProfileMetadata(
                profileId,
                packageName,
                Path.GetFileName(sourcePath),
                inspection.TtmpVersion,
                inspection.PackageType,
                DateTimeOffset.UtcNow,
                sha256,
                inspection.Resources.Count,
                inspection.FontResourceCount,
                1);

            File.WriteAllText(
                Path.Combine(stagingDirectory, MetadataFileName),
                JsonSerializer.Serialize(metadata, JsonOptions));

            Directory.Move(stagingDirectory, finalDirectory);
            return ToProfile(finalDirectory, metadata);
        }
        catch
        {
            TryDeleteDirectory(stagingDirectory);
            TryDeleteDirectory(finalDirectory);
            throw;
        }
    }

    public IReadOnlyList<SqPackFontProfile> GetProfiles()
    {
        if (!Directory.Exists(_profilesDirectory))
            return [];

        var profiles = new List<SqPackFontProfile>();
        foreach (var directory in Directory.EnumerateDirectories(
                     _profilesDirectory, ProfilePrefix + "*", SearchOption.TopDirectoryOnly))
        {
            try
            {
                var metadata = ReadMetadata(directory);
                var packagePath = Path.Combine(directory, PackageFileName);
                if (metadata is null || !Guid.TryParseExact(metadata.Id, "N", out _) ||
                    !File.Exists(packagePath))
                {
                    continue;
                }

                profiles.Add(ToProfile(directory, metadata));
            }
            catch (Exception ex) when (
                ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
            {
                // An incomplete profile must not prevent other profiles from loading.
            }
        }

        return profiles
            .OrderBy(x => x.ImportedAtUtc)
            .ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public Ttmp2InspectionResult InspectProfile(string profileId)
    {
        var profileDirectory = GetOwnedProfileDirectory(profileId);
        var metadata = ReadMetadata(profileDirectory)
            ?? throw new InvalidDataException("The font package profile metadata is missing or invalid.");
        var packagePath = Path.Combine(profileDirectory, PackageFileName);

        var actualHash = ComputeSha256(packagePath);
        if (!string.Equals(actualHash, metadata.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The stored TTMP2 package failed its SHA-256 integrity check.");

        var result = _inspector.Inspect(packagePath);
        ValidateFontPackage(result);
        ValidateFdtPayloads(packagePath, result);
        return result;
    }

    public SqPackFontApplyPlan BuildApplyPlan(
        string profileId,
        IEnumerable<string>? selectedOptionKeys = null)
    {
        var profileDirectory = GetOwnedProfileDirectory(profileId);
        var metadata = ReadMetadata(profileDirectory)
            ?? throw new InvalidDataException("The font package profile metadata is missing or invalid.");
        var inspection = InspectProfile(profileId);

        var selected = new HashSet<string>(
            selectedOptionKeys ?? [],
            StringComparer.OrdinalIgnoreCase);

        var optionKeys = inspection.Options
            .Select(CreateOptionKey)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var unknownOptions = selected.Where(x => !optionKeys.Contains(x)).ToArray();
        if (unknownOptions.Length > 0)
            throw new InvalidOperationException(
                "The selection contains an option that is not present in this package.");

        ValidateSingleSelectionGroups(inspection.Options, selected);

        var resources = inspection.Resources
            .Where(x => x.IsFontRelated && x.IsSafeCandidate)
            .Where(x => x.OptionName is null ||
                        selected.Contains(CreateOptionKey(x.PageIndex ?? 0, x.GroupName ?? "", x.OptionName)))
            .ToArray();

        if (resources.Length == 0)
            throw new InvalidOperationException(
                inspection.Options.Count > 0
                    ? "Select at least one wizard option that contains font resources."
                    : "This package does not contain any applicable FDT/TEX font resources.");

        var invalidDatFiles = resources
            .Where(x => !DatFilePattern.IsMatch(x.DatFile))
            .Select(x => x.DatFile)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (invalidDatFiles.Length > 0)
            throw new InvalidDataException(
                "The package contains unsupported or invalid SqPack DAT identifiers: " +
                string.Join(", ", invalidDatFiles));

        // TTMP2 records the source DAT file identity. A font package may
        // reference any DAT0-DAT7 container in the same 000000 repository;
        // the apply transaction resolves current INDEX locations and selects
        // a safe writable destination independently.
        var dataFileBases = resources
            .Select(x => x.DatFile[..6])
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (dataFileBases.Length != 1 || !dataFileBases[0].Equals("000000", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(
                "The font package contains resources outside the common/font 000000 repository.");

        var duplicateTargets = resources
            .GroupBy(x => x.FullPath, StringComparer.OrdinalIgnoreCase)
            .Where(x => x.Count() > 1)
            .Select(x => x.Key)
            .ToArray();
        if (duplicateTargets.Length > 0)
            throw new InvalidOperationException(
                "The selected wizard options contain conflicting resources for: " +
                string.Join(", ", duplicateTargets));

        var planEntries = resources
            .Select(x => new SqPackFontApplyPlanEntry(
                x.Name,
                x.FullPath,
                x.DatFile,
                x.ModOffset,
                x.ModSize,
                x.IsDefault,
                x.PageIndex,
                x.GroupName,
                x.OptionName))
            .ToArray();

        return new SqPackFontApplyPlan(
            metadata.Id,
            metadata.Name,
            metadata.TtmpVersion,
            metadata.Sha256,
            selected.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray(),
            planEntries,
            inspection.Warnings);
    }

    public IReadOnlyDictionary<string, byte[]> ReadResourcePayloads(
        string profileId,
        SqPackFontApplyPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (!string.Equals(plan.ProfileId, profileId, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The selected apply plan belongs to a different font package.");

        var profileDirectory = GetOwnedProfileDirectory(profileId);
        var metadata = ReadMetadata(profileDirectory)
            ?? throw new InvalidDataException("The font package profile metadata is missing or invalid.");
        var packagePath = Path.Combine(profileDirectory, PackageFileName);
        var actualHash = ComputeSha256(packagePath);

        if (!string.Equals(actualHash, metadata.Sha256, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(actualHash, plan.PackageSha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("The TTMP2 package changed after the SqPack plan was created. Preview the plan again.");
        }

        var inspection = _inspector.Inspect(packagePath);
        ValidateFontPackage(inspection);

        var expectedPlan = BuildApplyPlan(profileId, plan.SelectedOptionKeys);
        if (!string.Equals(expectedPlan.PackageSha256, plan.PackageSha256, StringComparison.OrdinalIgnoreCase) ||
            !expectedPlan.Resources.SequenceEqual(plan.Resources))
        {
            throw new InvalidDataException(
                "The SqPack apply plan no longer matches the currently validated TTMP2 package and selected options. Preview the plan again.");
        }

        var manifestResources = inspection.Resources
            .Where(x => x.IsFontRelated && x.IsSafeCandidate)
            .ToDictionary(x => x.FullPath, StringComparer.OrdinalIgnoreCase);

        using var archive = ZipFile.OpenRead(packagePath);
        var dataEntries = archive.Entries
            .Where(x => string.Equals(Path.GetFileName(x.FullName), "TTMPD.mpd", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (dataEntries.Length != 1)
            throw new InvalidDataException("The TTMP2 package must contain exactly one TTMPD.mpd data entry.");

        var mpdEntry = dataEntries[0];
        if (mpdEntry.Length <= 0 || mpdEntry.Length > MaximumMpdBytes || mpdEntry.Length > int.MaxValue)
            throw new InvalidDataException("The TTMP2 MPD data entry exceeds the supported size.");

        var mpd = new byte[(int)mpdEntry.Length];
        using (var stream = mpdEntry.Open())
            stream.ReadExactly(mpd);

        var payloads = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        var ranges = new Dictionary<(long Offset, long Size), byte[]>();

        foreach (var item in plan.Resources)
        {
            if (!manifestResources.TryGetValue(item.FullPath, out var manifestResource) ||
                manifestResource.ModOffset != item.ModOffset ||
                manifestResource.ModSize != item.ModSize ||
                !string.Equals(manifestResource.DatFile, item.DatFile, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException(
                    $"The resource plan no longer matches the TTMP2 manifest entry '{item.FullPath}'. Preview the plan again.");
            }

            if (item.ModOffset < 0 || item.ModSize <= 0 ||
                item.ModOffset > mpd.LongLength ||
                item.ModSize > mpd.LongLength - item.ModOffset ||
                item.ModSize > int.MaxValue)
            {
                throw new InvalidDataException($"The MPD payload range is invalid for '{item.FullPath}'.");
            }

            var range = (item.ModOffset, item.ModSize);
            if (!ranges.TryGetValue(range, out var payload))
            {
                payload = mpd.AsSpan(
                    checked((int)item.ModOffset),
                    checked((int)item.ModSize)).ToArray();
                ranges.Add(range, payload);
            }

            payloads.Add(item.FullPath, payload);
        }

        foreach (var item in payloads.Where(x =>
                     Path.GetExtension(x.Key).Equals(".fdt", StringComparison.OrdinalIgnoreCase)))
        {
            FdtFontFileValidator.Validate(item.Key, item.Value);
        }

        return payloads;
    }

    public void DeleteProfile(string profileId)
    {
        var directory = GetOwnedProfileDirectory(profileId);
        Directory.Delete(directory, recursive: true);
    }

    public static string CreateOptionKey(Ttmp2OptionSummary option) =>
        CreateOptionKey(option.PageIndex, option.GroupName, option.Name);

    public static string CreateOptionKey(int pageIndex, string groupName, string optionName) =>
        $"{pageIndex}::{groupName}::{optionName}";

    private static void ValidateSingleSelectionGroups(
        IReadOnlyList<Ttmp2OptionSummary> options,
        HashSet<string> selected)
    {
        foreach (var group in options.GroupBy(
                     x => (x.PageIndex, x.GroupName), StringTupleComparer.Instance))
        {
            var selectionType = group.First().SelectionType;
            if (string.IsNullOrWhiteSpace(selectionType) ||
                !selectionType.Contains("single", StringComparison.OrdinalIgnoreCase))
                continue;

            var selectedCount = group.Count(option => selected.Contains(CreateOptionKey(option)));
            if (selectedCount > 1)
                throw new InvalidOperationException(
                    $"Only one option can be selected in the '{group.Key.GroupName}' group.");
        }
    }

    private static void ValidateFdtPayloads(
        string packagePath,
        Ttmp2InspectionResult inspection)
    {
        var fontTables = inspection.Resources
            .Where(x => x.ResourceType == "FDT")
            .ToArray();
        if (fontTables.Length == 0)
            return;

        using var archive = ZipFile.OpenRead(packagePath);
        var dataEntries = archive.Entries
            .Where(x => string.Equals(
                x.FullName,
                inspection.MpdEntryName,
                StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (dataEntries.Length != 1)
            throw new InvalidDataException(
                "The TTMP2 package must contain exactly one validated MPD data entry.");

        var entry = dataEntries[0];
        if (entry.Length != inspection.MpdLength ||
            entry.Length <= 0 ||
            entry.Length > MaximumMpdBytes ||
            entry.Length > int.MaxValue)
        {
            throw new InvalidDataException(
                "The TTMP2 MPD data entry changed or exceeds the supported size.");
        }

        var mpd = new byte[(int)entry.Length];
        using (var stream = entry.Open())
            stream.ReadExactly(mpd);

        foreach (var resource in fontTables)
        {
            if (!resource.IsSafeCandidate ||
                resource.ModOffset < 0 ||
                resource.ModSize <= 0 ||
                resource.ModOffset > mpd.LongLength ||
                resource.ModSize > mpd.LongLength - resource.ModOffset ||
                resource.ModSize > int.MaxValue)
            {
                throw new InvalidDataException(
                    $"The FDT payload range is invalid for '{resource.FullPath}'.");
            }

            var payload = mpd.AsSpan(
                checked((int)resource.ModOffset),
                checked((int)resource.ModSize));
            FdtFontFileValidator.Validate(resource.FullPath, payload);
        }
    }

    private static void ValidateFontPackage(Ttmp2InspectionResult inspection)
    {
        if (!inspection.IsValid)
            throw new InvalidDataException(
                "TTMP2 validation failed: " + string.Join(" | ", inspection.Errors));
        if (inspection.FontResourceCount <= 0)
            throw new InvalidDataException("The TTMP2 package does not contain FDT or font TEX resources.");

        var invalidFonts = inspection.Resources
            .Where(x => x.IsFontRelated && !x.IsSafeCandidate)
            .ToArray();
        if (invalidFonts.Length > 0)
            throw new InvalidDataException(
                $"{invalidFonts.Length} font resource(s) have an unsafe path or invalid MPD payload range.");
    }

    private string GetOwnedProfileDirectory(string profileId)
    {
        if (!Guid.TryParseExact(profileId, "N", out _))
            throw new ArgumentException("The font profile ID is invalid.", nameof(profileId));

        var profile = GetProfiles().FirstOrDefault(x =>
            string.Equals(x.Id, profileId, StringComparison.OrdinalIgnoreCase));
        if (profile is null)
            throw new DirectoryNotFoundException("The selected SqPack font package profile was not found.");

        var directory = Path.GetFullPath(Path.GetDirectoryName(profile.PackagePath)
            ?? throw new InvalidOperationException("The managed font package directory is unavailable."));
        var rootPrefix = Path.EndsInDirectorySeparator(_profilesDirectory)
            ? _profilesDirectory
            : _profilesDirectory + Path.DirectorySeparatorChar;

        if (!directory.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The selected font profile is outside the managed profile directory.");

        return directory;
    }

    private static ProfileMetadata? ReadMetadata(string profileDirectory)
    {
        var path = Path.Combine(profileDirectory, MetadataFileName);
        if (!File.Exists(path))
            return null;
        return JsonSerializer.Deserialize<ProfileMetadata>(File.ReadAllText(path), JsonOptions);
    }

    private static string ComputeSha256(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static string NormalizeProfileName(string name)
    {
        var normalized = Regex.Replace(name.Trim(), @"[\\/:*?""<>|\p{C}]", "_");
        normalized = Regex.Replace(normalized, @"\s+", " ");
        if (normalized.Length > 64)
            normalized = normalized[..64].Trim();
        if (string.IsNullOrWhiteSpace(normalized))
            throw new ArgumentException("The font profile name is empty or invalid.", nameof(name));
        return normalized;
    }

    private static SqPackFontProfile ToProfile(string directory, ProfileMetadata metadata) =>
        new(
            metadata.Id,
            metadata.Name,
            metadata.SourceFileName,
            metadata.TtmpVersion,
            metadata.PackageType,
            metadata.ImportedAtUtc,
            metadata.ResourceCount,
            metadata.FontResourceCount,
            Path.Combine(directory, PackageFileName));

    private static void TryDeleteDirectory(string path)
    {
        if (!Directory.Exists(path))
            return;
        try
        {
            Directory.Delete(path, recursive: true);
        }
        catch
        {
            // Best-effort cleanup that does not hide the original import failure.
        }
    }

    private sealed record ProfileMetadata(
        string Id,
        string Name,
        string SourceFileName,
        string TtmpVersion,
        string PackageType,
        DateTimeOffset ImportedAtUtc,
        string Sha256,
        int ResourceCount,
        int FontResourceCount,
        int FormatVersion);

    private sealed class StringTupleComparer : IEqualityComparer<(int PageIndex, string GroupName)>
    {
        public static readonly StringTupleComparer Instance = new();

        public bool Equals((int PageIndex, string GroupName) x, (int PageIndex, string GroupName) y) =>
            x.PageIndex == y.PageIndex &&
            string.Equals(x.GroupName, y.GroupName, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode((int PageIndex, string GroupName) value) =>
            HashCode.Combine(value.PageIndex, StringComparer.OrdinalIgnoreCase.GetHashCode(value.GroupName));
    }
}

public sealed record SqPackFontProfile(
    string Id,
    string Name,
    string SourceFileName,
    string TtmpVersion,
    string PackageType,
    DateTimeOffset ImportedAtUtc,
    int ResourceCount,
    int FontResourceCount,
    string PackagePath);

public sealed record SqPackFontApplyPlan(
    string ProfileId,
    string ProfileName,
    string TtmpVersion,
    string PackageSha256,
    IReadOnlyList<string> SelectedOptionKeys,
    IReadOnlyList<SqPackFontApplyPlanEntry> Resources,
    IReadOnlyList<string> Warnings);

public sealed record SqPackFontApplyPlanEntry(
    string Name,
    string FullPath,
    string DatFile,
    long ModOffset,
    long ModSize,
    bool IsDefault,
    int? PageIndex,
    string? GroupName,
    string? OptionName);
