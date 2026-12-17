using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace FFXIVLauncherEnhancer.Services;

public sealed record XivAlexanderClientConfigStatus(
    string ConfigFilePath,
    string ClientExecutablePath,
    bool ModdingEnabled,
    bool TexToolsSearchPathEnabled,
    bool FontReplacementEnabled);

public sealed record XivAlexanderConfigMutationResult(
    bool ConfigFound,
    int ChangedClientCount,
    IReadOnlyList<string> BackupPaths);

/// <summary>
/// Reads and updates XivAlexander per-client settings, including the legacy
/// 1.14.9.3 game.*.json schema and newer config.runtime.json schemas.
/// </summary>
public sealed class XivAlexanderClientConfigStore
{
    private const string LegacyModdingKey = "UseModding";
    private const string LegacySearchDirectoriesKey = "AdditionalTexToolsModPackSearchDirectories";
    private const string DefaultTtmpPath = "<config>\\TexToolsMods";

    private readonly string _configurationDirectory;
    private readonly string? _explicitConfigFile;

    public XivAlexanderClientConfigStore(
        string? configurationDirectory = null,
        string? explicitConfigFile = null)
    {
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        _configurationDirectory = Path.GetFullPath(
            string.IsNullOrWhiteSpace(configurationDirectory)
                ? Path.Combine(roaming, "XivAlexander")
                : configurationDirectory);
        _explicitConfigFile = string.IsNullOrWhiteSpace(explicitConfigFile)
            ? null
            : Path.GetFullPath(explicitConfigFile);
    }

    public string ConfigurationDirectory => _configurationDirectory;

    public IReadOnlyList<string> FindConfigFiles()
    {
        if (_explicitConfigFile is not null)
            return File.Exists(_explicitConfigFile) ? [_explicitConfigFile] : [];

        if (!Directory.Exists(_configurationDirectory))
            return [];

        try
        {
            return Directory.EnumerateFiles(_configurationDirectory, "*.json", SearchOption.TopDirectoryOnly)
                .Where(path =>
                {
                    var name = Path.GetFileName(path);
                    return name.StartsWith("game.", StringComparison.OrdinalIgnoreCase) ||
                           name.Equals("config.runtime.json", StringComparison.OrdinalIgnoreCase);
                })
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    public (IReadOnlyList<XivAlexanderClientConfigStatus> Clients, string? ErrorMessage) Inspect()
    {
        var clients = new List<XivAlexanderClientConfigStatus>();
        string? firstError = null;

        foreach (var path in FindConfigFiles())
        {
            try
            {
                var root = JsonNode.Parse(File.ReadAllText(path)) as JsonObject
                    ?? throw new JsonException("The configuration root is not a JSON object.");

                foreach (var pair in root)
                {
                    if (!LooksLikeGameExecutable(pair.Key) || pair.Value is not JsonObject settings)
                        continue;

                    clients.Add(new XivAlexanderClientConfigStatus(
                        path,
                        pair.Key,
                        ReadModdingEnabled(settings),
                        ReadTtmpSearchPathEnabled(settings),
                        ReadFontReplacementEnabled(settings)));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                firstError ??= $"{Path.GetFileName(path)}: {ex.Message}";
            }
        }

        return (clients, firstError);
    }

    /// <summary>
    /// Enable Modding for all saved FFXIV clients, retaining every unrelated
    /// setting. Legacy UseModding is supported for XivAlexander 1.14.9.3.
    /// Each changed file is backed up before being replaced.
    /// </summary>
    public XivAlexanderConfigMutationResult EnsureModdingEnabled()
    {
        var files = FindConfigFiles();
        if (files.Count == 0)
            return new XivAlexanderConfigMutationResult(false, 0, []);

        var changedFiles = new List<(string Path, JsonObject Root, int ChangedClients)>();
        var totalChangedClients = 0;

        // Validate every file before writing any of them.
        foreach (var path in files)
        {
            var root = JsonNode.Parse(File.ReadAllText(path)) as JsonObject
                ?? throw new JsonException($"{Path.GetFileName(path)} does not contain a JSON object.");

            var changedInFile = 0;
            foreach (var pair in root)
            {
                if (!LooksLikeGameExecutable(pair.Key) || pair.Value is not JsonObject settings)
                    continue;

                var clientChanged = SetModdingEnabled(settings);
                if (EnsureNestedTtmpSearchPath(settings))
                    clientChanged = true;

                if (!clientChanged)
                    continue;

                changedInFile++;
                totalChangedClients++;
            }

            if (changedInFile > 0)
                changedFiles.Add((path, root, changedInFile));
        }

        var backups = SaveChangedFiles(changedFiles, "font-modding");
        return new XivAlexanderConfigMutationResult(true, totalChangedClients, backups);
    }

    /// <summary>
    /// Disables only native FontReplacement. Modding, TTMP paths, latency
    /// settings, and other XivAlexander features are left unchanged.
    /// </summary>
    public XivAlexanderConfigMutationResult DisableNativeFontReplacement()
    {
        var files = FindConfigFiles();
        if (files.Count == 0)
            return new XivAlexanderConfigMutationResult(false, 0, []);

        var changedFiles = new List<(string Path, JsonObject Root, int ChangedClients)>();
        var totalChangedClients = 0;

        foreach (var path in files)
        {
            var root = JsonNode.Parse(File.ReadAllText(path)) as JsonObject
                ?? throw new JsonException($"{Path.GetFileName(path)} does not contain a JSON object.");

            var changedInFile = 0;
            foreach (var pair in root)
            {
                if (!LooksLikeGameExecutable(pair.Key) || pair.Value is not JsonObject settings)
                    continue;

                if (!SetNativeFontReplacementEnabled(settings, enabled: false))
                    continue;

                changedInFile++;
                totalChangedClients++;
            }

            if (changedInFile > 0)
                changedFiles.Add((path, root, changedInFile));
        }

        var backups = SaveChangedFiles(changedFiles, "font-reset");
        return new XivAlexanderConfigMutationResult(true, totalChangedClients, backups);
    }

    private static IReadOnlyList<string> SaveChangedFiles(
        IReadOnlyList<(string Path, JsonObject Root, int ChangedClients)> changedFiles,
        string backupLabel)
    {
        var backups = new List<string>();
        foreach (var changed in changedFiles)
        {
            var backupPath = changed.Path +
                $".{backupLabel}-{DateTime.UtcNow:yyyyMMdd-HHmmssfff}-{Guid.NewGuid():N}.bak";
            File.Copy(changed.Path, backupPath, overwrite: false);
            backups.Add(backupPath);

            var temporaryPath = changed.Path + $".{backupLabel}.tmp";
            try
            {
                File.WriteAllText(temporaryPath, changed.Root.ToJsonString(new JsonSerializerOptions
                {
                    WriteIndented = true
                }));
                File.Move(temporaryPath, changed.Path, overwrite: true);
            }
            finally
            {
                if (File.Exists(temporaryPath))
                    File.Delete(temporaryPath);
            }
        }

        return backups;
    }

    private static bool SetModdingEnabled(JsonObject settings)
    {
        var legacy = FindProperty(settings, LegacyModdingKey);
        if (legacy is not null)
        {
            if (legacy.Value.Value is JsonValue legacyValue &&
                legacyValue.TryGetValue<bool>(out var enabled) && enabled)
                return false;

            settings[legacy.Value.Key] = true;
            return true;
        }

        var modding = FindObject(settings, "Modding");
        if (modding is not null)
        {
            var enabledProperty = FindProperty(modding, "Enabled");
            if (enabledProperty is not null &&
                enabledProperty.Value.Value is JsonValue enabledValue &&
                enabledValue.TryGetValue<bool>(out var enabled) && enabled)
                return false;

            modding["Enabled"] = true;
            return true;
        }

        // The 1.14.9.3 schema uses this top-level key; newer builds migrate it.
        settings[LegacyModdingKey] = true;
        return true;
    }

    private static bool EnsureNestedTtmpSearchPath(JsonObject settings)
    {
        var modding = FindObject(settings, "Modding");
        var ttmp = modding is null ? null : FindObject(modding, "Ttmp");
        var directoriesProperty = ttmp is null ? null : FindProperty(ttmp, "SearchDirectories");

        // An absent list inherits XivAlexander's default <config>\TexToolsMods path.
        if (directoriesProperty is null || directoriesProperty.Value.Value is not JsonArray directories)
            return false;

        if (directories.Any(IsDefaultTtmpPath))
            return false;

        directories.Add(new JsonObject
        {
            ["path"] = DefaultTtmpPath,
            ["enabled"] = true
        });
        return true;
    }

    private static bool IsDefaultTtmpPath(JsonNode? entry)
    {
        if (entry is JsonValue value && value.TryGetValue<string>(out var plainPath))
            return IsConfigTtmpPath(plainPath);

        if (entry is JsonObject obj)
        {
            var enabled = ReadBoolean(obj, "enabled", defaultValue: true);
            var path = FindProperty(obj, "path");
            return enabled && path is not null &&
                   path.Value.Value is JsonValue pathValue &&
                   pathValue.TryGetValue<string>(out var configuredPath) &&
                   IsConfigTtmpPath(configuredPath);
        }

        return false;
    }

    private static bool IsConfigTtmpPath(string path)
    {
        var normalized = path.Replace('/', '\\').TrimEnd('\\');
        return normalized.Equals(DefaultTtmpPath, StringComparison.OrdinalIgnoreCase);
    }

    private static bool SetNativeFontReplacementEnabled(JsonObject settings, bool enabled)
    {
        var fontReplacement = FindObject(settings, "FontReplacement");
        if (fontReplacement is null)
            return false;

        var enabledProperty = FindProperty(fontReplacement, "Enabled");
        if (enabledProperty is null)
        {
            fontReplacement["Enabled"] = enabled;
            return true;
        }

        if (enabledProperty.Value.Value is JsonValue value &&
            value.TryGetValue<bool>(out var current) && current == enabled)
            return false;

        fontReplacement[enabledProperty.Value.Key] = enabled;
        return true;
    }

    private static bool ReadModdingEnabled(JsonObject settings)
    {
        var legacy = FindProperty(settings, LegacyModdingKey);
        if (legacy is not null &&
            legacy.Value.Value is JsonValue legacyValue &&
            legacyValue.TryGetValue<bool>(out var legacyEnabled))
            return legacyEnabled;

        var modding = FindObject(settings, "Modding");
        return modding is not null && ReadBoolean(modding, "Enabled", defaultValue: false);
    }

    private static bool ReadTtmpSearchPathEnabled(JsonObject settings)
    {
        var modding = FindObject(settings, "Modding");
        var ttmp = modding is null ? null : FindObject(modding, "Ttmp");
        var directories = ttmp is null ? null : FindProperty(ttmp, "SearchDirectories");

        if (directories is not null && directories.Value.Value is JsonArray modernList)
            return modernList.Any(IsDefaultTtmpPath);

        // XivAlexander 1.14.9.3 prepends its defaults to the legacy list, so
        // even an empty Additional... array retains <config>\TexToolsMods.
        var legacy = FindProperty(settings, LegacySearchDirectoriesKey);
        if (legacy is not null && legacy.Value.Value is JsonArray)
            return true;

        // Both schemas seed the default directory when no override is present.
        return true;
    }

    private static bool ReadFontReplacementEnabled(JsonObject settings)
    {
        var fontReplacement = FindObject(settings, "FontReplacement");
        return fontReplacement is not null && ReadBoolean(fontReplacement, "Enabled", false);
    }

    private static bool LooksLikeGameExecutable(string path)
    {
        var normalized = path.Replace('/', '\\');
        var fileName = normalized[(normalized.LastIndexOf('\\') + 1)..];
        return fileName.Equals("ffxiv_dx11.exe", StringComparison.OrdinalIgnoreCase) ||
               fileName.Equals("ffxiv.exe", StringComparison.OrdinalIgnoreCase);
    }

    private static bool ReadBoolean(JsonObject parent, string name, bool defaultValue)
    {
        var property = FindProperty(parent, name);
        return property is not null &&
               property.Value.Value is JsonValue value &&
               value.TryGetValue<bool>(out var result)
            ? result
            : defaultValue;
    }

    private static JsonObject? FindObject(JsonObject parent, string name)
    {
        var property = FindProperty(parent, name);
        return property is not null ? property.Value.Value as JsonObject : null;
    }

    private static KeyValuePair<string, JsonNode?>? FindProperty(JsonObject parent, string name)
    {
        foreach (var property in parent)
        {
            if (property.Key.Equals(name, StringComparison.OrdinalIgnoreCase))
                return property;
        }

        return null;
    }
}
