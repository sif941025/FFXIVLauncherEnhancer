using System.IO;
using System.Text.Json;

namespace FFXIVLauncherEnhancer.Services;

public sealed record XivAlexanderClientFontRuntimeStatus(
    string ClientExecutablePath,
    bool ModdingEnabled,
    bool TexToolsSearchPathEnabled,
    bool FontReplacementEnabled);

public sealed record XivAlexanderFontRuntimeDiagnostics(
    string RuntimeConfigPath,
    bool ConfigFound,
    bool ConfigReadable,
    IReadOnlyList<XivAlexanderClientFontRuntimeStatus> ClientConfigurations,
    IReadOnlyList<string> ActiveExternalModPacks,
    string? ErrorMessage)
{
    public int ModdingEnabledClientCount => ClientConfigurations.Count(x => x.ModdingEnabled);
    public int TexToolsSearchPathEnabledClientCount => ClientConfigurations.Count(x => x.TexToolsSearchPathEnabled);
    public int FontReplacementEnabledClientCount => ClientConfigurations.Count(x => x.FontReplacementEnabled);
}

/// <summary>
/// Read-only diagnostics for the default XivAlexander config folder. This class
/// never changes XivAlexander settings or modifies third-party mod packs.
/// </summary>
public sealed class XivAlexanderFontRuntimeInspector
{
    private const string ConfigToken = "<config>";
    private const string RuntimeConfigFileName = "config.runtime.json";
    private const string DisableFileName = "disable";

    private readonly string _configurationDirectory;

    public XivAlexanderFontRuntimeInspector(string? configurationDirectory = null)
    {
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        _configurationDirectory = Path.GetFullPath(
            string.IsNullOrWhiteSpace(configurationDirectory)
                ? Path.Combine(roaming, "XivAlexander")
                : configurationDirectory);
    }

    public string ConfigurationDirectory => _configurationDirectory;

    public XivAlexanderFontRuntimeDiagnostics Inspect(string texToolsModsDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(texToolsModsDirectory);

        var modsDirectory = Path.GetFullPath(texToolsModsDirectory);
        var configPath = Path.Combine(_configurationDirectory, RuntimeConfigFileName);
        var clients = new List<XivAlexanderClientFontRuntimeStatus>();
        var configFound = File.Exists(configPath);
        var configReadable = false;
        string? errorMessage = null;

        if (configFound)
        {
            try
            {
                using var document = JsonDocument.Parse(File.ReadAllText(configPath));
                if (document.RootElement.ValueKind != JsonValueKind.Object)
                    throw new JsonException("The root value is not a JSON object.");

                foreach (var section in document.RootElement.EnumerateObject())
                {
                    if (section.Value.ValueKind != JsonValueKind.Object)
                        continue;

                    var moddingExists = TryGetProperty(section.Value, "Modding", out var modding);
                    if (!moddingExists && !LooksLikeGameExecutable(section.Name))
                        continue;

                    var moddingEnabled = moddingExists &&
                        TryGetBoolean(modding, "Enabled", defaultValue: false);
                    var fontReplacementEnabled =
                        TryGetProperty(section.Value, "FontReplacement", out var fontReplacement) &&
                        TryGetBoolean(fontReplacement, "Enabled", defaultValue: false);

                    // XivAlexander seeds <config>\\TexToolsMods as an enabled
                    // default when SearchDirectories has not been customized.
                    var searchPathEnabled = !moddingExists ||
                        IsManagedFolderSearchEnabled(modding, _configurationDirectory, modsDirectory);

                    clients.Add(new XivAlexanderClientFontRuntimeStatus(
                        section.Name,
                        moddingEnabled,
                        searchPathEnabled,
                        fontReplacementEnabled));
                }

                configReadable = true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                errorMessage = ex.Message;
            }
        }

        var externalPacks = FindActiveExternalModPacks(modsDirectory);
        return new XivAlexanderFontRuntimeDiagnostics(
            configPath,
            configFound,
            configReadable,
            clients,
            externalPacks,
            errorMessage);
    }

    private static bool LooksLikeGameExecutable(string sectionName)
    {
        var normalized = sectionName.Replace('/', '\\');
        var fileName = normalized[(normalized.LastIndexOf('\\') + 1)..];
        return fileName.Equals("ffxiv_dx11.exe", StringComparison.OrdinalIgnoreCase) ||
               fileName.Equals("ffxiv.exe", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsManagedFolderSearchEnabled(
        JsonElement modding,
        string configurationDirectory,
        string modsDirectory)
    {
        if (!TryGetProperty(modding, "Ttmp", out var ttmp) ||
            !TryGetProperty(ttmp, "SearchDirectories", out var searchDirectories))
            return true;

        if (searchDirectories.ValueKind != JsonValueKind.Array)
            return false;

        foreach (var entry in searchDirectories.EnumerateArray())
        {
            var enabled = true;
            string? configuredPath = null;

            if (entry.ValueKind == JsonValueKind.String)
            {
                configuredPath = entry.GetString();
            }
            else if (entry.ValueKind == JsonValueKind.Object)
            {
                enabled = TryGetBoolean(entry, "enabled", defaultValue: true);
                if (TryGetProperty(entry, "path", out var pathValue) &&
                    pathValue.ValueKind == JsonValueKind.String)
                    configuredPath = pathValue.GetString();
            }

            if (enabled && !string.IsNullOrWhiteSpace(configuredPath) &&
                PathsEqual(ResolveConfiguredPath(configuredPath!, configurationDirectory), modsDirectory))
                return true;
        }

        return false;
    }

    private static string ResolveConfiguredPath(string configuredPath, string configurationDirectory)
    {
        var path = configuredPath.Trim();
        if (path.StartsWith(ConfigToken, StringComparison.OrdinalIgnoreCase))
        {
            var suffix = path[ConfigToken.Length..].TrimStart('\\', '/');
            suffix = suffix.Replace('\\', Path.DirectorySeparatorChar)
                           .Replace('/', Path.DirectorySeparatorChar);
            return Path.GetFullPath(Path.Combine(configurationDirectory, suffix));
        }

        if (Path.IsPathRooted(path))
            return Path.GetFullPath(path);

        return path;
    }

    private static bool PathsEqual(string left, string right)
    {
        try
        {
            return string.Equals(
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(left)),
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(right)),
                StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static IReadOnlyList<string> FindActiveExternalModPacks(string modsDirectory)
    {
        if (!Directory.Exists(modsDirectory))
            return [];

        try
        {
            return Directory.EnumerateDirectories(modsDirectory, "*", SearchOption.TopDirectoryOnly)
                .Where(directory => !Path.GetFileName(directory).StartsWith("SIF_Enhancer_", StringComparison.OrdinalIgnoreCase))
                .Where(HasModPackFiles)
                .Where(directory => !File.Exists(Path.Combine(directory, DisableFileName)))
                .Select(Path.GetFileName)
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToArray()!;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static bool HasModPackFiles(string directory)
    {
        var files = Directory.EnumerateFiles(directory, "*", SearchOption.TopDirectoryOnly)
            .Select(Path.GetFileName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return files.Contains("TTMPL.mpl") && files.Contains("TTMPD.mpd");
    }

    private static bool TryGetBoolean(JsonElement element, string propertyName, bool defaultValue)
    {
        return TryGetProperty(element, propertyName, out var value) &&
               value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : defaultValue;
    }

    private static bool TryGetProperty(JsonElement element, string propertyName, out JsonElement value)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (property.Name.Equals(propertyName, StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    return true;
                }
            }
        }

        value = default;
        return false;
    }
}
