using System.ComponentModel;

namespace FFXIVLauncherEnhancer.Models;

public sealed class QuickLinkSetting : INotifyPropertyChanged
{
    private string _color = "#7256D8";

    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public string DefaultUrl { get; set; } = string.Empty;
    public string UrlMode { get; set; } = "Default";
    public string TargetType { get; set; } = "Web";
    public bool LaunchOnGameStart { get; set; }

    public string Color
    {
        get => _color;
        set
        {
            if (string.Equals(_color, value, StringComparison.Ordinal))
                return;

            _color = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Color)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public QuickLinkSetting Clone() => new()
    {
        Id = Id,
        Name = Name,
        Url = Url,
        DefaultUrl = DefaultUrl,
        UrlMode = UrlMode,
        TargetType = TargetType,
        LaunchOnGameStart = LaunchOnGameStart,
        Color = Color
    };

    public static List<QuickLinkSetting> CreateBuiltInDefaults() =>
    [
        new()
        {
            Id = "mogstation",
            Name = "Mog Station",
            DefaultUrl = "https://www.mogstation.com",
            Url = "https://www.mogstation.com",
            UrlMode = "Default",
            Color = "#8B5CF6"
        },
        new()
        {
            Id = "crystal-store",
            Name = "FFXIV Online Store",
            DefaultUrl = "https://store.finalfantasyxiv.com/ffxivstore/en-gb/",
            Url = "https://store.finalfantasyxiv.com/ffxivstore/en-gb/",
            UrlMode = "Default",
            Color = "#2563EB"
        },
        new()
        {
            Id = "xivlauncher",
            Name = "Open XIVLauncher (No Login)",
            DefaultUrl = string.Empty,
            Url = string.Empty,
            UrlMode = "Default",
            Color = "#059669"
        },
        new()
        {
            Id = "huijiwiki",
            Name = "Huiji Wiki",
            DefaultUrl = "https://ff14.huijiwiki.com/wiki/首页",
            Url = "https://ff14.huijiwiki.com/wiki/首页",
            UrlMode = "Default",
            Color = "#DB2777"
        },
        new()
        {
            Id = "fflogs",
            Name = "FFLogs",
            DefaultUrl = "https://www.fflogs.com/",
            Url = "https://www.fflogs.com/",
            UrlMode = "Default",
            Color = "#D97706"
        }
    ];
}
