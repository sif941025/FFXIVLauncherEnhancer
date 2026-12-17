using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FFXIVLauncherEnhancer.Services;

/// <summary>
/// Manages Enhancer-owned TTMP/TTMPL font mod packs in XivAlexander's user-level
/// TexToolsMods directory. It does not inject DLLs or modify game data files.
/// </summary>
public sealed class StandaloneFontModService
{
    private const string MetadataFileName = ".enhancer-font-profile.json";
    private const string DisableFileName = "disable";
    private const long MaximumArchiveBytes = 512L * 1024 * 1024;
    private const long MaximumExpandedBytes = 1024L * 1024 * 1024;
    private const int MaximumArchiveEntries = 20_000;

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

    /// <summary>
    /// Imports an official TTMP2/TTMPL archive into an Enhancer-owned folder.
    /// Imported profiles are disabled until the user explicitly enables them.
    /// </summary>
    public StandaloneFontProfile ImportModPack(string archivePath, string profileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(archivePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(profileName);

        var sourcePath = Path.GetFullPath(archivePath);
        if (!File.Exists(sourcePath))
            throw new FileNotFoundException("The selected font mod pack was not found.", sourcePath);

        var extension = Path.GetExtension(sourcePath);
        if (!extension.Equals(".ttmp2", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Choose a .ttmp2 font pack exported by the official FontChanger generator.");

        var archiveInfo = new FileInfo(sourcePath);
        if (archiveInfo.Length <= 0 || archiveInfo.Length > MaximumArchiveBytes)
            throw new InvalidDataException("The mod pack is empty or exceeds the 512 MB import limit.");

        var normalizedName = NormalizeProfileName(profileName);
        Directory.CreateDirectory(_texToolsModsDirectory);

        var profileId = Guid.NewGuid().ToString("N");
        var folderName = $"SIF_Enhancer_{DateTime.UtcNow:yyyyMMdd_HHmmss}_{profileId[..8]}";
        var destinationDirectory = Path.Combine(_texToolsModsDirectory, folderName);
        var stagingDirectory = Path.Combine(Path.GetTempPath(), "FFXIVLauncherEnhancer_FontImport", profileId);
        Directory.CreateDirectory(stagingDirectory);

        try
        {
            ExtractArchiveSafely(sourcePath, stagingDirectory);
            var packDirectory = FindModPackDirectory(stagingDirectory);

            Directory.CreateDirectory(destinationDirectory);

            // Create the disable marker before copying any mod files. XivAlexander
            // can scan this directory while the game is running, so it must never
            // see a partially imported profile as enabled.
            File.WriteAllText(Path.Combine(destinationDirectory, DisableFileName), "Disabled by FFXIV Launcher Enhancer.");
            CopyDirectoryContents(packDirectory, destinationDirectory);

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
        foreach (var directory in Directory.EnumerateDirectories(_texToolsModsDirectory, "SIF_Enhancer_*", SearchOption.TopDirectoryOnly))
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
                // Ignore incomplete or externally locked folders; do not prevent
                // the rest of the font profiles from being displayed.
            }
            catch (UnauthorizedAccessException)
            {
                // Ignore folders that this user cannot inspect.
            }
            catch (JsonException)
            {
                // Ignore invalid metadata rather than treating an arbitrary folder
                // in XivAlexander's directory as Enhancer-managed content.
            }
        }

        return profiles
            .OrderBy(profile => profile.ImportedAtUtc)
            .ThenBy(profile => profile.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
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
            throw new InvalidOperationException("The selected font profile is outside the managed TexToolsMods directory.");

        return directory;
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

            // Reject Unix symbolic-link entries. They are not needed in a font pack
            // and could redirect extraction outside the staging directory.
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

    private static void CopyDirectoryContents(string sourceDirectory, string destinationDirectory)
    {
        // XivAlexander only needs the TTMP manifest/data pair and optional choices.
        // Do not copy unrelated executables, scripts, or readme files from an archive.
        var allowedFiles = new[] { "TTMPL.mpl", "TTMPD.mpd", "choices.json" };
        foreach (var fileName in allowedFiles)
        {
            var source = Directory.EnumerateFiles(sourceDirectory, "*", SearchOption.TopDirectoryOnly)
                .FirstOrDefault(path => string.Equals(Path.GetFileName(path), fileName, StringComparison.OrdinalIgnoreCase));
            if (source is null)
            {
                if (fileName is "TTMPL.mpl" or "TTMPD.mpd")
                    throw new InvalidDataException($"The mod pack is missing {fileName}.");
                continue;
            }

            File.Copy(source, Path.Combine(destinationDirectory, fileName), overwrite: false);
        }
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
            // Best-effort cleanup; the original import/deletion exception is
            // more useful to surface than a secondary cleanup failure.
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
