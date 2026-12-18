using System.Windows;

namespace FFXIVLauncherEnhancer.Services;

/// <summary>
/// Owns runtime theme selection. Theme files are complete resource dictionaries;
/// controls bind to semantic Brush.* and Color.* tokens with DynamicResource.
/// </summary>
public static class ThemeService
{
    public const string Dark = "Dark";
    public const string Light = "Light";

    private static readonly string[] RequiredBrushTokens =
    [
        "Brush.Surface.Window", "Brush.Surface.WindowAlt", "Brush.Surface.Panel",
        "Brush.Surface.PanelAlt", "Brush.Surface.Raised", "Brush.Surface.Input",
        "Brush.Surface.Hover", "Brush.Surface.Selected",
        "Brush.Border.Subtle", "Brush.Border.Default", "Brush.Border.Strong", "Brush.Border.Focus",
        "Brush.Text.Primary", "Brush.Text.Secondary", "Brush.Text.Muted", "Brush.Text.Disabled",
        "Brush.Text.OnAccent", "Brush.Accent.Primary", "Brush.Accent.Hover",
        "Brush.Accent.Pressed", "Brush.Accent.Selected", "Brush.Accent.SelectedText",
        "Brush.Accent.Focus", "Brush.Status.Success", "Brush.Status.SuccessSurface",
        "Brush.Status.Warning", "Brush.Status.WarningSurface", "Brush.Status.Danger",
        "Brush.Status.DangerSurface", "Brush.Status.DangerBorder", "Brush.Status.Info",
        "Brush.Status.InfoSurface", "Brush.Overlay.Press",
        "Brush.Palette.Violet", "Brush.Palette.Blue", "Brush.Palette.Cyan",
        "Brush.Palette.Green", "Brush.Palette.Amber", "Brush.Palette.Red",
        "Brush.Palette.Teal", "Brush.Palette.TealBorder",
        "Brush.Button.Disabled.Background", "Brush.Button.Disabled.Border",
        "Brush.Button.Disabled.Foreground"
    ];

    private static readonly string[] RequiredColorTokens =
    [
        "Color.Accent.Glow", "Color.Overlay.HighlightTop", "Color.Overlay.HighlightBottom",
        "Color.Palette.Teal", "Color.Palette.TealBorder"
    ];

    public static IReadOnlyList<string> AvailableThemes { get; } = [Dark, Light];

    public static string CurrentTheme { get; private set; } = Dark;

    public static string Normalize(string? theme)
    {
        var match = AvailableThemes.FirstOrDefault(
            item => string.Equals(item, theme, StringComparison.OrdinalIgnoreCase));
        return match ?? Dark;
    }

    public static void Apply(string? theme)
    {
        var normalized = Normalize(theme);
        var application = Application.Current;
        if (application is null)
        {
            CurrentTheme = normalized;
            return;
        }

        var dictionary = new ResourceDictionary
        {
            Source = new Uri(
                $"/FFXIVLauncherEnhancer;component/Styles/Themes/Theme.{normalized}.xaml",
                UriKind.Relative)
        };

        var missing = RequiredBrushTokens
            .Concat(RequiredColorTokens)
            .Where(key => !dictionary.Contains(key))
            .ToArray();
        if (missing.Length > 0)
            throw new InvalidOperationException(
                $"The {normalized} theme is missing required semantic tokens: {string.Join(", ", missing)}");

        var merged = application.Resources.MergedDictionaries;
        var currentIndex = -1;
        for (var i = 0; i < merged.Count; i++)
        {
            if (merged[i].Contains("Brush.Surface.Window"))
            {
                currentIndex = i;
                break;
            }
        }

        if (currentIndex >= 0)
            merged[currentIndex] = dictionary;
        else
            merged.Insert(0, dictionary);

        CurrentTheme = normalized;
    }
}
