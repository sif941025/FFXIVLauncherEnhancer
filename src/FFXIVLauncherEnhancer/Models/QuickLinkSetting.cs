namespace FFXIVLauncherEnhancer.Models;

public sealed class QuickLinkSetting
{
    public string Name { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;

    public QuickLinkSetting Clone() => new()
    {
        Name = Name,
        Url = Url
    };
}
