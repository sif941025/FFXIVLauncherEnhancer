using System.IO;

namespace FFXIVLauncherEnhancer.Services;

public sealed record XivAlexanderClientFontRuntimeStatus(
    string ConfigFilePath,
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
/// Reads the per-client XivAlexander settings. In particular, supports the
/// legacy UseModding field in game.JP.*.json used by XivAlexander 1.14.9.3.
/// </summary>
public sealed class XivAlexanderFontRuntimeInspector
{
    private const string DisableFileName = "disable";
    private readonly XivAlexanderClientConfigStore _configStore;

    public XivAlexanderFontRuntimeInspector(string? configurationDirectory = null)
    {
        _configStore = new XivAlexanderClientConfigStore(configurationDirectory);
    }

    public string ConfigurationDirectory => _configStore.ConfigurationDirectory;

    public XivAlexanderFontRuntimeDiagnostics Inspect(string texToolsModsDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(texToolsModsDirectory);

        var files = _configStore.FindConfigFiles();
        var (clients, errorMessage) = _configStore.Inspect();
        var externalPacks = FindActiveExternalModPacks(Path.GetFullPath(texToolsModsDirectory));

        return new XivAlexanderFontRuntimeDiagnostics(
            files.FirstOrDefault() ?? _configStore.ConfigurationDirectory,
            files.Count > 0,
            errorMessage is null,
            clients.Select(client => new XivAlexanderClientFontRuntimeStatus(
                client.ConfigFilePath,
                client.ClientExecutablePath,
                client.ModdingEnabled,
                client.TexToolsSearchPathEnabled,
                client.FontReplacementEnabled)).ToArray(),
            externalPacks,
            errorMessage);
    }

    private static IReadOnlyList<string> FindActiveExternalModPacks(string modsDirectory)
    {
        if (!Directory.Exists(modsDirectory))
            return [];

        try
        {
            return Directory.EnumerateDirectories(modsDirectory, "*", SearchOption.TopDirectoryOnly)
                .Where(directory => !Path.GetFileName(directory).StartsWith(
                    "SIF_Enhancer_", StringComparison.OrdinalIgnoreCase))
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
}
