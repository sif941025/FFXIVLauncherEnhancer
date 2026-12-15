namespace FFXIVLauncherEnhancer.Models;

public sealed class QuickLinkSetting
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public string DefaultUrl { get; set; } = string.Empty;
    public string UrlMode { get; set; } = "Default";

    public QuickLinkSetting Clone() => new()
    {
        Id = Id,
        Name = Name,
        Url = Url,
        DefaultUrl = DefaultUrl,
        UrlMode = UrlMode
    };

    public static List<QuickLinkSetting> CreateBuiltInDefaults() =>
    [
        new()
        {
            Id = "mogstation",
            Name = "Mog Station",
            DefaultUrl = "https://www.mogstation.com",
            Url = "https://www.mogstation.com",
            UrlMode = "Default"
        },
        new()
        {
            Id = "crystal-store",
            Name = "FFXIV Online Store",
            DefaultUrl = "https://store.finalfantasyxiv.com/ffxivstore/en-gb/",
            Url = "https://store.finalfantasyxiv.com/ffxivstore/en-gb/",
            UrlMode = "Default"
        },
        new()
        {
            Id = "xivlauncher",
            Name = "Open XIVLauncher (No Login)",
            DefaultUrl = string.Empty,
            Url = string.Empty,
            UrlMode = "Default"
        },
        new()
        {
            Id = "huijiwiki",
            Name = "Huiji Wiki",
            DefaultUrl = "https://ff14.huijiwiki.com/wiki/首页",
            Url = "https://ff14.huijiwiki.com/wiki/首页",
            UrlMode = "Default"
        },
        new()
        {
            Id = "fflogs",
            Name = "FFLogs",
            DefaultUrl = "https://www.fflogs.com/",
            Url = "https://www.fflogs.com/",
            UrlMode = "Default"
        }
    ];
}
