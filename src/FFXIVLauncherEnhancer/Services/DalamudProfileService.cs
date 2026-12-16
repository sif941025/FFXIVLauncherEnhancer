using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using FFXIVLauncherEnhancer.Models;

namespace FFXIVLauncherEnhancer.Services;

/// <summary>
/// Resolves and manages isolated Dalamud data directories without moving or rewriting
/// XIVLauncher's own live shared files.
/// </summary>
public sealed class DalamudProfileService
{
    public const string SharedProfileId = "";
    public const string SharedProfileName = "Shared Plugin Settings (Current Settings)";

    private static readonly HashSet<string> ExcludedDirectories =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "logs", "log", "temp", "tmp", "crashes", ".trash"
        };

    private readonly string _launcherRoot;
    private readonly string _profilesRoot;
    private readonly string _trashRoot;

    public DalamudProfileService(string? appDataRoot = null)
    {
        var appData = appDataRoot ?? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        _launcherRoot = Path.GetFullPath(Path.Combine(appData, "XIVLauncher"));
#if BETA_BUILD
        var appRoot = Path.Combine(appData, "SIF Shifts", "FFXIVLauncherEnhancer-Beta");
#else
        var appRoot = Path.Combine(appData, "SIF Shifts", "FFXIVLauncherEnhancer");
#endif
        _profilesRoot = Path.GetFullPath(Path.Combine(appRoot, "Profiles"));
        _trashRoot = Path.Combine(_profilesRoot, ".trash");
    }

    public IReadOnlyList<DalamudProfileOption> GetOptions(AppSettings settings)
    {
        NormalizeSettings(settings);
        var options = new List<DalamudProfileOption>
        {
            new(SharedProfileId, SharedProfileName)
        };

        options.AddRange(settings.DalamudProfiles
            .OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(x => new DalamudProfileOption(x.Id, x.Name)));

        return options;
    }

    public string GetAssignedProfileId(AppSettings settings, string accountId)
    {
        NormalizeSettings(settings);
        return settings.AccountDalamudProfileIds.TryGetValue(accountId, out var profileId)
            ? profileId
            : SharedProfileId;
    }

    public void SetAssignedProfileId(AppSettings settings, string accountId, string? profileId)
    {
        NormalizeSettings(settings);
        if (string.IsNullOrWhiteSpace(profileId))
        {
            settings.AccountDalamudProfileIds.Remove(accountId);
            return;
        }

        _ = GetRequiredProfile(settings, profileId);
        settings.AccountDalamudProfileIds[accountId] = profileId;
    }

    public DalamudProfile? FindProfile(AppSettings settings, string? profileId)
    {
        if (string.IsNullOrWhiteSpace(profileId))
            return null;

        return settings.DalamudProfiles.FirstOrDefault(x => x.Id == profileId);
    }

    public DalamudProfilePaths ResolvePaths(string? profileId)
    {
        if (string.IsNullOrWhiteSpace(profileId))
        {
            // Current XIVLauncher/Dalamud AppContainer builds redirect the config,
            // pluginConfigs, VFS and UI state into "dalamudUserData". Older installs
            // still keep these files directly in the XIVLauncher roaming root.
            // Prefer the migrated location whenever it contains real Dalamud state.
            var sharedConfigRoot = ResolveSharedConfigurationRoot();
            var userDataRoot = Path.Combine(_launcherRoot, "dalamudUserData");

            return new DalamudProfilePaths(
                Root: sharedConfigRoot,
                ConfigurationPath: Path.Combine(sharedConfigRoot, "dalamudConfig.json"),
                PluginDirectory: Path.Combine(_launcherRoot, "installedPlugins"),
                DevPluginDirectory: Path.Combine(_launcherRoot, "devPlugins"),
                PluginConfigsDirectory: Path.Combine(sharedConfigRoot, "pluginConfigs"),
                UiConfigurationPath: Path.Combine(sharedConfigRoot, "dalamudUI.ini"),
                VfsDatabasePath: Path.Combine(sharedConfigRoot, "dalamudVfs.db"),
                LogsDirectory: Directory.Exists(userDataRoot)
                    ? Path.Combine(userDataRoot, "logs")
                    : Path.Combine(_launcherRoot, "logs"),
                TempDirectory: Directory.Exists(userDataRoot)
                    ? Path.Combine(userDataRoot, "temp")
                    : Path.Combine(_launcherRoot, "temp"),
                IsShared: true);
        }

        EnsureValidProfileId(profileId);
        var profileRoot = GetProfileDalamudRoot(profileId);
        return new DalamudProfilePaths(
            Root: profileRoot,
            ConfigurationPath: Path.Combine(profileRoot, "dalamudConfig.json"),
            PluginDirectory: Path.Combine(profileRoot, "installedPlugins"),
            DevPluginDirectory: Path.Combine(profileRoot, "devPlugins"),
            PluginConfigsDirectory: Path.Combine(profileRoot, "pluginConfigs"),
            UiConfigurationPath: Path.Combine(profileRoot, "dalamudUI.ini"),
            VfsDatabasePath: Path.Combine(profileRoot, "dalamudVfs.db"),
            LogsDirectory: Path.Combine(profileRoot, "logs"),
            TempDirectory: Path.Combine(profileRoot, "temp"),
            IsShared: false);
    }

    public DalamudProfile Create(
        AppSettings settings,
        string name,
        string? description,
        string? copyFromProfileId)
    {
        NormalizeSettings(settings);
        name = NormalizeName(name);
        EnsureUniqueName(settings, name);

        var profile = new DalamudProfile
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = name,
            Description = description?.Trim() ?? string.Empty
        };

        var targetRoot = GetProfileDalamudRoot(profile.Id);
        try
        {
            var targetPaths = ResolvePaths(profile.Id);
            EnsureProfileDirectories(targetPaths);

            if (copyFromProfileId is not null)
            {
                var sourcePaths = ResolvePaths(copyFromProfileId);
                CopyProfileData(sourcePaths, targetPaths);
                RebaseDevPluginReferences(targetPaths, sourcePaths.DevPluginDirectory);
            }

            if (!File.Exists(targetPaths.ConfigurationPath))
                File.WriteAllText(targetPaths.ConfigurationPath, "{}");

            settings.DalamudProfiles.Add(profile);
            return profile;
        }
        catch
        {
            TryDeleteDirectory(targetRoot);
            throw;
        }
    }

    public void Update(AppSettings settings, string profileId, string name, string? description)
    {
        var profile = GetRequiredProfile(settings, profileId);
        name = NormalizeName(name);

        if (settings.DalamudProfiles.Any(x =>
                x.Id != profileId &&
                string.Equals(x.Name, name, StringComparison.CurrentCultureIgnoreCase)))
        {
            throw new InvalidOperationException($"A profile named \"{name}\" already exists.");
        }

        profile.Name = name;
        profile.Description = description?.Trim() ?? string.Empty;
    }

    public string Delete(AppSettings settings, string profileId)
    {
        var profile = GetRequiredProfile(settings, profileId);
        var profileRoot = GetProfileRoot(profile.Id);
        var trashedPath = string.Empty;

        if (Directory.Exists(profileRoot))
        {
            Directory.CreateDirectory(_trashRoot);
            trashedPath = Path.Combine(_trashRoot, $"{profile.Id}-{DateTime.UtcNow:yyyyMMddHHmmss}");
            Directory.Move(profileRoot, trashedPath);
        }

        foreach (var accountId in settings.AccountDalamudProfileIds
                     .Where(x => string.Equals(x.Value, profile.Id, StringComparison.Ordinal))
                     .Select(x => x.Key)
                     .ToList())
        {
            settings.AccountDalamudProfileIds.Remove(accountId);
        }

        settings.DalamudProfiles.Remove(profile);
        return trashedPath;
    }

    public int CountAssignedAccounts(AppSettings settings, string profileId)
    {
        return settings.AccountDalamudProfileIds.Count(x =>
            string.Equals(x.Value, profileId, StringComparison.Ordinal));
    }

    public void EnsureProfileDirectories(DalamudProfilePaths paths)
    {
        Directory.CreateDirectory(paths.Root);
        Directory.CreateDirectory(paths.PluginDirectory);
        Directory.CreateDirectory(paths.DevPluginDirectory);
        Directory.CreateDirectory(paths.PluginConfigsDirectory);
        Directory.CreateDirectory(paths.LogsDirectory);
        Directory.CreateDirectory(paths.TempDirectory);

        // An empty, valid Dalamud configuration lets the user build a clean setup.
        if (!paths.IsShared && !File.Exists(paths.ConfigurationPath))
            File.WriteAllText(paths.ConfigurationPath, "{}");
    }

    /// <summary>
    /// Returns whether Dalamud testing plugin builds are enabled for the selected profile.
    /// </summary>
    public bool IsPluginTestingEnabled(string? profileId)
    {
        var paths = ResolvePaths(profileId);
        if (!File.Exists(paths.ConfigurationPath))
            return false;

        var config = JsonNode.Parse(File.ReadAllText(paths.ConfigurationPath)) as JsonObject
            ?? throw new InvalidDataException("The Dalamud configuration is not a valid JSON object.");

        return TryGetProperty(config, "DoPluginTest", out var value) &&
               value is JsonValue jsonValue &&
               jsonValue.TryGetValue<bool>(out var enabled) && enabled;
    }

    /// <summary>
    /// Enables Dalamud's official testing-plugin catalog for one shared or isolated profile.
    /// The original configuration is backed up once before the first change.
    /// </summary>
    public void EnablePluginTesting(string? profileId)
    {
        if (IsAnyGameRunning())
            throw new InvalidOperationException("Close all FFXIV game processes before changing Dalamud plugin settings.");

        var paths = ResolvePaths(profileId);
        EnsureProfileDirectories(paths);

        JsonObject config;
        if (File.Exists(paths.ConfigurationPath))
        {
            config = JsonNode.Parse(File.ReadAllText(paths.ConfigurationPath)) as JsonObject
                ?? throw new InvalidDataException("The Dalamud configuration is not a valid JSON object.");
        }
        else
        {
            config = new JsonObject();
        }

        if (TryGetProperty(config, "DoPluginTest", out var currentValue) &&
            currentValue is JsonValue currentJsonValue &&
            currentJsonValue.TryGetValue<bool>(out var alreadyEnabled) && alreadyEnabled)
        {
            return;
        }

        if (File.Exists(paths.ConfigurationPath))
        {
            var backupPath = paths.ConfigurationPath + ".pre-fontchanger-testing.bak";
            if (!File.Exists(backupPath))
                File.Copy(paths.ConfigurationPath, backupPath, overwrite: false);
        }

        SetProperty(config, "DoPluginTest", JsonValue.Create(true));
        var temporaryPath = paths.ConfigurationPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(
                temporaryPath,
                config.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporaryPath, paths.ConfigurationPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
                File.Delete(temporaryPath);
        }
    }

    public void OpenProfileDirectory(string? profileId)
    {
        var paths = ResolvePaths(profileId);
        EnsureProfileDirectories(paths);

        Process.Start(new ProcessStartInfo
        {
            FileName = "explorer.exe",
            Arguments = $"\"{paths.Root}\"",
            UseShellExecute = true
        });
    }

    public void NormalizeSettings(AppSettings settings)
    {
        settings.DalamudProfiles ??= [];
        settings.AccountDalamudProfileIds ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        settings.DalamudProfiles = settings.DalamudProfiles
            .Where(x => IsValidProfileId(x.Id))
            .GroupBy(x => x.Id, StringComparer.Ordinal)
            .Select(x => x.First())
            .ToList();

        var validIds = settings.DalamudProfiles
            .Select(x => x.Id)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var accountId in settings.AccountDalamudProfileIds
                     .Where(x => string.IsNullOrWhiteSpace(x.Value) || !validIds.Contains(x.Value))
                     .Select(x => x.Key)
                     .ToList())
        {
            settings.AccountDalamudProfileIds.Remove(accountId);
        }
    }

    public static bool IsAnyGameRunning()
    {
        foreach (var processName in new[] { "ffxiv_dx11", "ffxiv" })
        {
            var processes = Process.GetProcessesByName(processName);
            try
            {
                if (processes.Length > 0)
                    return true;
            }
            finally
            {
                foreach (var process in processes)
                    process.Dispose();
            }
        }

        return false;
    }

    private string ResolveSharedConfigurationRoot()
    {
        var userDataRoot = Path.Combine(_launcherRoot, "dalamudUserData");
        var modernConfigurationExists =
            File.Exists(Path.Combine(userDataRoot, "dalamudConfig.json"));
        var legacyConfigurationExists =
            File.Exists(Path.Combine(_launcherRoot, "dalamudConfig.json"));

        // The configuration file is the authoritative marker. Do not let a stale
        // or partially-created modern folder (for example pluginConfigs only)
        // split the active configuration from the legacy VFS/UI data.
        if (modernConfigurationExists)
            return userDataRoot;

        if (legacyConfigurationExists)
            return _launcherRoot;

        // During migration the config file may not have been written yet. In that
        // case use modern state markers only when the legacy root has no config.
        var modernMigrationStateExists =
            File.Exists(Path.Combine(userDataRoot, "dalamudVfs.db")) ||
            File.Exists(Path.Combine(userDataRoot, "dalamudUI.ini"));

        return modernMigrationStateExists ? userDataRoot : _launcherRoot;
    }

    private void CopyProfileData(DalamudProfilePaths source, DalamudProfilePaths destination)
    {
        // The official XL AppContainer may have migrated its shared config state to
        // %AppData%\XIVLauncher\dalamudUserData. ResolvePaths already selects that
        // directory when it contains the live configuration file.
        if (File.Exists(source.ConfigurationPath))
            File.Copy(source.ConfigurationPath, destination.ConfigurationPath, overwrite: true);

        if (File.Exists(source.UiConfigurationPath))
            File.Copy(source.UiConfigurationPath, destination.UiConfigurationPath, overwrite: true);

        if (File.Exists(source.VfsDatabasePath))
            File.Copy(source.VfsDatabasePath, destination.VfsDatabasePath, overwrite: true);

        if (Directory.Exists(source.PluginDirectory))
            CopyDirectoryRecursive(source.PluginDirectory, destination.PluginDirectory);

        if (Directory.Exists(source.DevPluginDirectory))
            CopyDirectoryRecursive(source.DevPluginDirectory, destination.DevPluginDirectory);

        if (Directory.Exists(source.PluginConfigsDirectory))
            CopyDirectoryRecursive(source.PluginConfigsDirectory, destination.PluginConfigsDirectory);

    }

    /// <summary>
    /// Repoints dev-plugin locations and their per-DLL settings from the source profile
    /// to the copied profile. The official Injector has no devPlugins command-line
    /// switch; Dalamud reads these absolute locations from dalamudConfig.json.
    /// </summary>
    private static void RebaseDevPluginReferences(
        DalamudProfilePaths destination,
        string sourceDevPluginDirectory)
    {
        if (!File.Exists(destination.ConfigurationPath))
            return;

        var json = JsonNode.Parse(File.ReadAllText(destination.ConfigurationPath)) as JsonObject;
        if (json is null)
            return;

        if (TryGetProperty(json, "DevPluginLoadLocations", out var locationsNode) &&
            locationsNode is JsonArray locations)
        {
            foreach (var location in locations)
            {
                if (location is not JsonObject locationObject ||
                    !TryGetProperty(locationObject, "Path", out var pathNode) ||
                    pathNode is not JsonValue pathValue ||
                    !pathValue.TryGetValue<string>(out var sourcePath) ||
                    string.IsNullOrWhiteSpace(sourcePath))
                    continue;

                var mapped = MapProfilePath(
                    sourcePath,
                    sourceDevPluginDirectory,
                    destination.DevPluginDirectory);
                if (mapped is not null)
                    SetProperty(locationObject, "Path", JsonValue.Create(mapped));
            }
        }

        if (TryGetProperty(json, "DevPluginSettings", out var settingsNode) &&
            settingsNode is JsonObject settings)
        {
            var remapped = new JsonObject();
            foreach (var entry in settings)
            {
                var newKey = MapProfilePath(
                    entry.Key,
                    sourceDevPluginDirectory,
                    destination.DevPluginDirectory) ?? entry.Key;
                remapped[newKey] = entry.Value?.DeepClone();
            }

            SetProperty(json, "DevPluginSettings", remapped);
        }

        File.WriteAllText(
            destination.ConfigurationPath,
            json.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    private static string? MapProfilePath(
        string sourcePath,
        string sourceRoot,
        string destinationRoot)
    {
        try
        {
            var fullSourceRoot = Path.GetFullPath(sourceRoot)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var fullSourcePath = Path.GetFullPath(sourcePath);
            var prefix = fullSourceRoot + Path.DirectorySeparatorChar;

            if (string.Equals(fullSourcePath, fullSourceRoot, StringComparison.OrdinalIgnoreCase))
                return Path.GetFullPath(destinationRoot);

            if (!fullSourcePath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return null;

            var relative = Path.GetRelativePath(fullSourceRoot, fullSourcePath);
            return Path.GetFullPath(Path.Combine(destinationRoot, relative));
        }
        catch
        {
            return null;
        }
    }

    private static bool TryGetProperty(JsonObject obj, string name, out JsonNode? value)
    {
        foreach (var pair in obj)
        {
            if (string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase))
            {
                value = pair.Value;
                return true;
            }
        }

        value = null;
        return false;
    }

    private static void SetProperty(JsonObject obj, string name, JsonNode? value)
    {
        var existingKey = obj.Select(pair => pair.Key)
            .FirstOrDefault(key => string.Equals(key, name, StringComparison.OrdinalIgnoreCase));
        obj[existingKey ?? name] = value;
    }

    private string GetProfileRoot(string profileId)
    {
        EnsureValidProfileId(profileId);
        var path = Path.GetFullPath(Path.Combine(_profilesRoot, profileId));
        EnsureWithinRoot(path, _profilesRoot);
        return path;
    }

    private string GetProfileDalamudRoot(string profileId) =>
        Path.Combine(GetProfileRoot(profileId), "Dalamud");

    private static DalamudProfile GetRequiredProfile(AppSettings settings, string profileId) =>
        settings.DalamudProfiles.FirstOrDefault(x => x.Id == profileId)
        ?? throw new InvalidOperationException("The specified Dalamud profile could not be found.");

    private static string NormalizeName(string name)
    {
        name = name.Trim();
        if (string.IsNullOrWhiteSpace(name))
            throw new InvalidOperationException("The profile name cannot be empty.");
        if (name.Length > 60)
            throw new InvalidOperationException("The profile name cannot exceed 60 characters.");
        return name;
    }

    private static void EnsureUniqueName(AppSettings settings, string name)
    {
        if (settings.DalamudProfiles.Any(x =>
                string.Equals(x.Name, name, StringComparison.CurrentCultureIgnoreCase)))
        {
            throw new InvalidOperationException($"A profile named \"{name}\" already exists.");
        }
    }

    private static bool IsValidProfileId(string? id) =>
        id is { Length: 32 } && id.All(Uri.IsHexDigit);

    private static void EnsureValidProfileId(string id)
    {
        if (!IsValidProfileId(id))
            throw new InvalidOperationException("The Dalamud profile ID is invalid.");
    }

    private static void EnsureWithinRoot(string path, string root)
    {
        var normalizedRoot = Path.GetFullPath(root)
            .TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var normalizedPath = Path.GetFullPath(path);

        if (!normalizedPath.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(
                normalizedPath.TrimEnd(Path.DirectorySeparatorChar),
                normalizedRoot.TrimEnd(Path.DirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The profile path is outside the allowed directory.");
        }
    }

    private static void CopyDirectoryRecursive(string source, string destination)
    {
        Directory.CreateDirectory(destination);

        foreach (var file in Directory.EnumerateFiles(source))
        {
            if (File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint))
                continue;

            if (Path.GetExtension(file).Equals(".log", StringComparison.OrdinalIgnoreCase))
                continue;

            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), overwrite: true);
        }

        foreach (var directory in Directory.EnumerateDirectories(source))
        {
            var attributes = File.GetAttributes(directory);
            var name = Path.GetFileName(directory);
            if (attributes.HasFlag(FileAttributes.ReparsePoint) || ExcludedDirectories.Contains(name))
                continue;

            CopyDirectoryRecursive(directory, Path.Combine(destination, name));
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch
        {
            // Preserve the original creation failure.
        }
    }
}

public sealed record DalamudProfilePaths(
    string Root,
    string ConfigurationPath,
    string PluginDirectory,
    string DevPluginDirectory,
    string PluginConfigsDirectory,
    string UiConfigurationPath,
    string VfsDatabasePath,
    string LogsDirectory,
    string TempDirectory,
    bool IsShared);
