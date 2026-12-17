using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FFXIVLauncherEnhancer.Services;

/// <summary>
/// Manages Enhancer-owned TTMP font mod packs in XivAlexander's default
/// user-level TexToolsMods directory. Supports .ttmp/.ttmp2 archives and
/// standalone TTMPL.mpl files with their companion TTMPD.mpd.
/// </summary>
public sealed class StandaloneFontModService
{
    private const string MetadataFileName = ".enhancer-font-profile.json";
    private const string DisableFileName = "disable";
    private const long MaximumArchiveBytes = 512L * 1024 * 1024;
    private const long MaximumExpandedBytes = 1024L * 1024 * 1024;
    private const int MaximumArchiveEntries = 20_000;
    private const long MaximumManifestBytes = 16L * 1024 * 1024;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly string _texToolsModsDirectory;

    public StandaloneFontModService(string? texToolsModsDirectory = null)
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var defaultDirectory = Path.Combine(appData, "XivAlexander", "TexToolsMods");
        _texToolsModsDirectory = Path.GetFullPath(
            string.IsNullOrWhiteSpace(texToolsModsDirectory) ? defaultDirectory : texToolsModsDirectory);
    }

    public string TexToolsModsDirectory => _texToolsModsDirectory;

    public static bool IsSupportedImportFile(string path)
    {
        var extension = Path.GetExtension(path);
        return extension.Equals(".ttmp", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".ttmp2", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".mpl", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Imports a TTMP/TTMP2 archive or a standalone TTMPL manifest. Imported
    /// profiles are disabled until the user explicitly enables them.
    /// </summary>
    public StandaloneFontProfile ImportModPack(string archivePath, string profileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(archivePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(profileName);

        var sourcePath = Path.GetFullPath(archivePath);
        if (!File.Exists(sourcePath))
            throw new FileNotFoundException("The selected font mod pack was not found.", sourcePath);

        if (!IsSupportedImportFile(sourcePath))
            throw new InvalidDataException("Choose a .ttmp, .ttmp2, or .mpl font pack.");

        var sourceInfo = new FileInfo(sourcePath);
        if (sourceInfo.Length <= 0 || sourceInfo.Length > MaximumArchiveBytes)
            throw new InvalidDataException("The selected font file is empty or exceeds the 512 MB import limit.");

        var normalizedName = NormalizeProfileName(profileName);
        Directory.CreateDirectory(_texToolsModsDirectory);

        var profileId = Guid.NewGuid().ToString("N");
        var folderName = $"SIF_Enhancer_{DateTime.UtcNow:yyyyMMdd_HHmmss}_{profileId[..8]}";
        var destinationDirectory = Path.Combine(_texToolsModsDirectory, folderName);
        var stagingDirectory = Path.Combine(Path.GetTempPath(), "FFXIVLauncherEnhancer_FontImport", profileId);
        Directory.CreateDirectory(stagingDirectory);

        try
        {
            string manifestPath;
            string dataPath;
            string? choicesPath;

            if (Path.GetExtension(sourcePath).Equals(".mpl", StringComparison.OrdinalIgnoreCase))
            {
                manifestPath = sourcePath;
                dataPath = FindSiblingFile(Path.GetDirectoryName(sourcePath)!, "TTMPD.mpd")
                    ?? throw new InvalidDataException(
                        "The selected TTMPL manifest has no matching TTMPD.mpd in the same folder.");
                choicesPath = FindSiblingFile(Path.GetDirectoryName(sourcePath)!, "choices.json");
            }
            else
            {
                ExtractArchiveSafely(sourcePath, stagingDirectory);
                var packDirectory = FindModPackDirectory(stagingDirectory);
                manifestPath = FindSiblingFile(packDirectory, "TTMPL.mpl")
                    ?? throw new InvalidDataException("The TTMP archive is missing TTMPL.mpl.");
                dataPath = FindSiblingFile(packDirectory, "TTMPD.mpd")
                    ?? throw new InvalidDataException("The TTMP archive is missing TTMPD.mpd.");
                choicesPath = FindSiblingFile(packDirectory, "choices.json");
            }

            ValidateModPackFiles(manifestPath, dataPath, choicesPath);

            Directory.CreateDirectory(destinationDirectory);

            // Create the disable marker before copying any mod files so the game
            // can never observe a partially imported profile as enabled.
            File.WriteAllText(Path.Combine(destinationDirectory, DisableFileName),
                "Disabled by FFXIV Launcher Enhancer.");

            File.Copy(manifestPath, Path.Combine(destinationDirectory, "TTMPL.mpl"), overwrite: false);
            File.Copy(dataPath, Path.Combine(destinationDirectory, "TTMPD.mpd"), overwrite: false);
            if (choicesPath is not null)
                File.Copy(choicesPath, Path.Combine(destinationDirectory, "choices.json"), overwrite: false);

            var metadata = new FontProfileMetadata(
                profileId,
                normalizedName,
                Path.GetFileName(sourcePath),
                DateTimeOffset.UtcNow,
                1);

            WriteMetadata(destinationDirectory, metadata);
            return ToProfile(destinationDirectory, metadata);
        }
        catch
        {
            TryDeleteDirectory(destinationDirectory);
            throw;
        }
        finally
        {
            TryDeleteDirectory(stagingDirectory);
        }
    }

    public IReadOnlyList<StandaloneFontProfile> GetProfiles()
    {
        if (!Directory.Exists(_texToolsModsDirectory))
            return [];

        var profiles = new List<StandaloneFontProfile>();
        foreach (var directory in Directory.EnumerateDirectories(
                     _texToolsModsDirectory, "SIF_Enhancer_*", SearchOption.TopDirectoryOnly))
        {
            try
            {
                var metadata = ReadMetadata(directory);
                if (metadata is null || !HasModPackFiles(directory))
                    continue;

                profiles.Add(ToProfile(directory, metadata));
            }
            catch (IOException)
            {
                // Ignore incomplete or externally locked folders.
            }
            catch (UnauthorizedAccessException)
            {
                // Ignore folders that this user cannot inspect.
            }
            catch (JsonException)
            {
                // Do not treat an arbitrary folder as Enhancer-owned content.
            }
        }

        return profiles
            .OrderBy(profile => profile.ImportedAtUtc)
            .ThenBy(profile => profile.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    /// <summary>
    /// Lists every valid TTMP mod-pack folder in XivAlexander's search directory.
    /// Enhancer-owned packs are manageable; packs installed by other tools are
    /// displayed read-only so users can see what XivAlexander may load.
    /// </summary>
    public IReadOnlyList<StandaloneFontModPack> GetAllModPacks()
    {
        if (!Directory.Exists(_texToolsModsDirectory))
            return [];

        var packs = new List<StandaloneFontModPack>();
        var managedProfiles = GetProfiles();
        var managedDirectories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var profile in managedProfiles)
        {
            var directory = Path.GetFullPath(profile.DirectoryPath);
            managedDirectories.Add(directory);
            packs.Add(new StandaloneFontModPack(
                profile.Id,
                profile.Name,
                profile.SourceFileName,
                profile.ImportedAtUtc,
                profile.IsEnabled,
                directory,
                IsManagedByEnhancer: true));
        }

        try
        {
            foreach (var directory in Directory.EnumerateDirectories(
                         _texToolsModsDirectory, "*", SearchOption.TopDirectoryOnly))
            {
                var fullDirectory = Path.GetFullPath(directory);
                if (managedDirectories.Contains(fullDirectory) || !HasModPackFiles(fullDirectory))
                    continue;

                var isEnabled = !File.Exists(Path.Combine(fullDirectory, DisableFileName));
                var directoryName = Path.GetFileName(fullDirectory);
                packs.Add(new StandaloneFontModPack(
                    Id: directoryName,
                    Name: ReadModPackName(fullDirectory) ?? directoryName,
                    SourceFileName: directoryName,
                    ImportedAtUtc: new DateTimeOffset(Directory.GetCreationTimeUtc(fullDirectory), TimeSpan.Zero),
                    IsEnabled: isEnabled,
                    DirectoryPath: fullDirectory,
                    IsManagedByEnhancer: false));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Preserve any Enhancer-owned entries already discovered; external
            // folders that cannot be inspected are simply omitted.
        }

        return packs
            .OrderBy(pack => pack.ImportedAtUtc)
            .ThenBy(pack => pack.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static string? ReadModPackName(string directory)
    {
        var manifestPath = FindSiblingFile(directory, "TTMPL.mpl");
        if (manifestPath is null)
            return null;

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(manifestPath));
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return null;

            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (property.Name.Equals("Name", StringComparison.OrdinalIgnoreCase) &&
                    property.Value.ValueKind == JsonValueKind.String)
                {
                    var name = property.Value.GetString()?.Trim();
                    return string.IsNullOrWhiteSpace(name) ? null : name;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // External packs may have a non-JSON manifest from an older tool.
        }

        return null;
    }

    public StandaloneFontProfile SetEnabled(string profileId, bool enabled)
    {
        var directory = GetOwnedProfileDirectory(profileId);
        var disablePath = Path.Combine(directory, DisableFileName);

        if (enabled)
        {
            if (File.Exists(disablePath))
                File.Delete(disablePath);
        }
        else if (!File.Exists(disablePath))
        {
            File.WriteAllText(disablePath, "Disabled by FFXIV Launcher Enhancer.");
        }

        var metadata = ReadMetadata(directory)
            ?? throw new InvalidDataException("The font profile metadata is missing or invalid.");
        return ToProfile(directory, metadata);
    }

    public void DeleteProfile(string profileId)
    {
        var directory = GetOwnedProfileDirectory(profileId);
        Directory.Delete(directory, recursive: true);
    }

    private string GetOwnedProfileDirectory(string profileId)
    {
        if (!Guid.TryParseExact(profileId, "N", out _))
            throw new ArgumentException("The font profile ID is invalid.", nameof(profileId));

        var profile = GetProfiles().FirstOrDefault(x =>
            string.Equals(x.Id, profileId, StringComparison.OrdinalIgnoreCase));

        if (profile is null)
            throw new DirectoryNotFoundException("The selected Enhancer font profile could not be found.");

        var directory = Path.GetFullPath(profile.DirectoryPath);
        var rootPrefix = Path.EndsInDirectorySeparator(_texToolsModsDirectory)
            ? _texToolsModsDirectory
            : _texToolsModsDirectory + Path.DirectorySeparatorChar;

        if (!directory.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                "The selected font profile is outside the managed TexToolsMods directory.");

        return directory;
    }

    private static void ValidateModPackFiles(string manifestPath, string dataPath, string? choicesPath)
    {
        var manifestInfo = new FileInfo(manifestPath);
        var dataInfo = new FileInfo(dataPath);

        if (!manifestInfo.Exists || manifestInfo.Length <= 0 || manifestInfo.Length > MaximumManifestBytes)
            throw new InvalidDataException("TTMPL.mpl is missing, empty, or too large.");
        if (!dataInfo.Exists || dataInfo.Length <= 0 || dataInfo.Length > MaximumExpandedBytes)
            throw new InvalidDataException("TTMPD.mpd is missing, empty, or exceeds the 1 GB safety limit.");

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(manifestPath));
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("TTMPL.mpl does not contain a valid TexTools manifest object.");

            var hasSimpleMods = document.RootElement.TryGetProperty("SimpleModsList", out var simpleMods) &&
                                simpleMods.ValueKind == JsonValueKind.Array;
            var hasModPackPages = document.RootElement.TryGetProperty("ModPackPages", out var pages) &&
                                  pages.ValueKind == JsonValueKind.Array;
            if (!hasSimpleMods && !hasModPackPages)
                throw new InvalidDataException(
                    "TTMPL.mpl is missing the TexTools SimpleModsList and ModPackPages fields.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException(
                "TTMPL.mpl is not valid JSON. The selected file may not be a FontChanger/TTMP manifest.", ex);
        }

    }

    private static string? FindSiblingFile(string directory, string fileName)
    {
        if (!Directory.Exists(directory))
            return null;

        return Directory.EnumerateFiles(directory, "*", SearchOption.TopDirectoryOnly)
            .FirstOrDefault(path => string.Equals(
                Path.GetFileName(path), fileName, StringComparison.OrdinalIgnoreCase));
    }

    private static void ExtractArchiveSafely(string archivePath, string stagingDirectory)
    {
        using var archive = ZipFile.OpenRead(archivePath);
        if (archive.Entries.Count == 0 || archive.Entries.Count > MaximumArchiveEntries)
            throw new InvalidDataException("The mod pack contains an invalid number of entries.");

        long expandedBytes = 0;
        var root = Path.GetFullPath(stagingDirectory);
        var rootPrefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;

        foreach (var entry in archive.Entries)
        {
            expandedBytes = checked(expandedBytes + entry.Length);
            if (expandedBytes > MaximumExpandedBytes)
                throw new InvalidDataException("The expanded mod pack exceeds the 1 GB safety limit.");

            // Reject Unix symbolic-link entries; they are not required in a font pack.
            var unixFileType = (entry.ExternalAttributes >> 16) & 0xF000;
            if (unixFileType == 0xA000)
                throw new InvalidDataException("The mod pack contains a symbolic link.");

            var destinationPath = Path.GetFullPath(Path.Combine(root, entry.FullName));
            var isRoot = string.Equals(destinationPath, root, StringComparison.OrdinalIgnoreCase);
            if (!isRoot && !destinationPath.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The mod pack contains an unsafe archive path.");

            if (string.IsNullOrEmpty(entry.Name))
            {
                Directory.CreateDirectory(destinationPath);
                continue;
            }

            var parent = Path.GetDirectoryName(destinationPath)
                ?? throw new InvalidDataException("The mod pack contains an invalid archive path.");
            Directory.CreateDirectory(parent);
            entry.ExtractToFile(destinationPath, overwrite: false);
        }
    }

    private static string FindModPackDirectory(string stagingDirectory)
    {
        var candidates = Directory
            .EnumerateFiles(stagingDirectory, "*", SearchOption.AllDirectories)
            .Select(Path.GetDirectoryName)
            .Where(path => path is not null)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(path => HasModPackFiles(path!))
            .Cast<string>()
            .ToArray();

        if (candidates.Length != 1)
            throw new InvalidDataException(
                candidates.Length == 0
                    ? "The archive does not contain a valid TTMP mod pack (TTMPL.mpl and TTMPD.mpd)."
                    : "The archive contains multiple mod packs. Import one font pack at a time.");

        return candidates[0];
    }

    private static bool HasModPackFiles(string directory)
    {
        if (!Directory.Exists(directory))
            return false;

        var files = Directory.EnumerateFiles(directory, "*", SearchOption.TopDirectoryOnly)
            .Select(Path.GetFileName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return files.Contains("TTMPL.mpl") && files.Contains("TTMPD.mpd");
    }

    private static string NormalizeProfileName(string name)
    {
        var normalized = Regex.Replace(name.Trim(), @"[\\/:*?""<>|\p{C}]", "_");
        normalized = Regex.Replace(normalized, @"\s+", " ");
        if (normalized.Length > 48)
            normalized = normalized[..48].Trim();

        if (string.IsNullOrWhiteSpace(normalized))
            throw new ArgumentException("The font profile name is empty or invalid.", nameof(name));

        return normalized;
    }

    private static void WriteMetadata(string profileDirectory, FontProfileMetadata metadata)
    {
        var metadataPath = Path.Combine(profileDirectory, MetadataFileName);
        var temporaryPath = metadataPath + ".tmp";
        File.WriteAllText(temporaryPath, JsonSerializer.Serialize(metadata, JsonOptions));
        File.Move(temporaryPath, metadataPath, overwrite: true);
    }

    private static FontProfileMetadata? ReadMetadata(string profileDirectory)
    {
        var metadataPath = Path.Combine(profileDirectory, MetadataFileName);
        if (!File.Exists(metadataPath))
            return null;

        return JsonSerializer.Deserialize<FontProfileMetadata>(
            File.ReadAllText(metadataPath), JsonOptions);
    }

    private static StandaloneFontProfile ToProfile(string directory, FontProfileMetadata metadata) =>
        new(
            metadata.Id,
            metadata.Name,
            metadata.SourceFileName,
            metadata.ImportedAtUtc,
            !File.Exists(Path.Combine(directory, DisableFileName)),
            directory);

    private static void TryDeleteDirectory(string directory)
    {
        if (!Directory.Exists(directory))
            return;

        try
        {
            Directory.Delete(directory, recursive: true);
        }
        catch
        {
            // Best-effort cleanup; preserve the original import exception.
        }
    }

    private sealed record FontProfileMetadata(
        string Id,
        string Name,
        string SourceFileName,
        DateTimeOffset ImportedAtUtc,
        int FormatVersion);
}

public sealed record StandaloneFontProfile(
    string Id,
    string Name,
    string SourceFileName,
    DateTimeOffset ImportedAtUtc,
    bool IsEnabled,
    string DirectoryPath);

public sealed record StandaloneFontModPack(
    string Id,
    string Name,
    string SourceFileName,
    DateTimeOffset ImportedAtUtc,
    bool IsEnabled,
    string DirectoryPath,
    bool IsManagedByEnhancer);
