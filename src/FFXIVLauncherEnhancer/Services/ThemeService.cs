using System.Windows;
using System.Windows.Media;

namespace FFXIVLauncherEnhancer.Services;

public static class ThemeService
{
    public const string Dark = "Dark";
    public const string Light = "Light";
    private const string BrushPrefix = "ThemeBrush_";

    private static readonly IReadOnlyDictionary<string, string> LightPalette = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["#0B1019"] = "#E2E8F0",
        ["#10131B"] = "#F3F4F6",
        ["#111722"] = "#FFFFFF",
        ["#191F2B"] = "#FFFFFF",
        ["#202938"] = "#F1F5F9",
        ["#211922"] = "#FEF2F2",
        ["#252D3C"] = "#F8FAFC",
        ["#26070A12"] = "#26000000",
        ["#2C3545"] = "#D7DEE8",
        ["#293244"] = "#E2E8F0",
        ["#29334A"] = "#E9E4FF",
        ["#512D38"] = "#FFF1F2",
        ["#A34B5C"] = "#FCA5A5",
        ["#303744"] = "#E5E7EB",
        ["#30394A"] = "#CBD5E1",
        ["#3A252E"] = "#FFF1F2",
        ["#38304F"] = "#E9E4FF",
        ["#374151"] = "#CBD5E1",
        ["#3B465B"] = "#CBD5E1",
        ["#34425B"] = "#CBD5E1",
        ["#354158"] = "#CBD5E1",
        ["#46536B"] = "#94A3B8",
        ["#4A5670"] = "#CBD5E1",
        ["#4B5563"] = "#CBD5E1",
        ["#637083"] = "#94A3B8",
        ["#65404C"] = "#FECACA",
        ["#88505E"] = "#FCA5A5",
        ["#8E4652"] = "#B91C1C",
        ["#5B3038"] = "#FECACA",
        ["#687386"] = "#64748B",
        ["#8792A6"] = "#64748B",
        ["#8994A6"] = "#64748B",
        ["#8F9AAF"] = "#64748B",
        ["#9CA3AF"] = "#64748B",
        ["#AAB4C4"] = "#475569",
        ["#AAB4C5"] = "#475569",
        ["#A9B8D0"] = "#475569",
        ["#CBD5E1"] = "#475569",
        ["#DCE3F0"] = "#334155",
        ["#D1D5DB"] = "#475569",
        ["#E5E7EB"] = "#1F2937",
        ["#F3F4F6"] = "#111827",
        ["#F9FAFB"] = "#1F2937",
        ["#F0C2CC"] = "#9F1239",
        ["#A997A1"] = "#6B4A55",
        ["#F5C86B"] = "#92400E",
        ["#D8B56D"] = "#854D0E",
        ["#70C6A2"] = "#15803D",
        ["#9B8CE8"] = "#6D28D9"
    };

    public static string CurrentTheme { get; private set; } = Dark;

    public static string Normalize(string? theme) =>
        string.Equals(theme, Light, StringComparison.OrdinalIgnoreCase) ? Light : Dark;

    public static void Apply(string? theme)
    {
        var normalized = Normalize(theme);
        CurrentTheme = normalized;
        var resources = Application.Current?.Resources;
        if (resources is null)
            return;

        var isLight = normalized == Light;
        foreach (var key in resources.Keys.OfType<string>()
                     .Where(key => key.StartsWith(BrushPrefix, StringComparison.Ordinal))
                     .ToArray())
        {
            var originalColor = "#" + key[BrushPrefix.Length..];
            var colorValue = isLight && LightPalette.TryGetValue(originalColor, out var lightColor)
                ? lightColor
                : originalColor;
            var color = (Color)ColorConverter.ConvertFromString(colorValue)!;
            resources[key] = new SolidColorBrush(color);
        }

        // Keep disabled controls intentionally muted, but readable in both themes.
        resources["DisabledButtonBackgroundBrush"] = new SolidColorBrush(
            (Color)ColorConverter.ConvertFromString(isLight ? "#EDE9FE" : "#38304F")!);
        resources["DisabledButtonBorderBrush"] = new SolidColorBrush(
            (Color)ColorConverter.ConvertFromString(isLight ? "#C4B5FD" : "#5A4D86")!);
        resources["DisabledButtonForegroundBrush"] = new SolidColorBrush(
            (Color)ColorConverter.ConvertFromString(isLight ? "#4C1D95" : "#C4B5FD")!);
    }
}