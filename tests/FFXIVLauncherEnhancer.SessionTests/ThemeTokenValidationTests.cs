using System.Text.RegularExpressions;
using System.Xml.Linq;

public static class ThemeTokenValidationTests
{
    private const string BrushPrefix = "Brush.";
    private const string ColorPrefix = "Color.";

    private static readonly string[] RequiredBrushes =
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

    private static readonly string[] RequiredColors =
    [
        "Color.Accent.Glow", "Color.Overlay.HighlightTop", "Color.Overlay.HighlightBottom",
        "Color.Palette.Teal", "Color.Palette.TealBorder"
    ];

    private static readonly (string Foreground, string Background, double Minimum, string Name)[] ContrastPairs =
    [
        ("Brush.Text.Primary", "Brush.Surface.Window", 4.5, "primary text on window"),
        ("Brush.Text.Primary", "Brush.Surface.Panel", 4.5, "primary text on panel"),
        ("Brush.Text.Primary", "Brush.Surface.Input", 4.5, "primary text on input"),
        ("Brush.Text.Secondary", "Brush.Surface.Window", 4.5, "secondary text on window"),
        ("Brush.Text.Secondary", "Brush.Surface.Panel", 4.5, "secondary text on panel"),
        ("Brush.Text.Secondary", "Brush.Surface.Input", 4.5, "secondary text on input"),
        ("Brush.Text.OnAccent", "Brush.Accent.Primary", 4.5, "text on primary button"),
        ("Brush.Text.OnAccent", "Brush.Accent.Hover", 4.5, "text on hovered primary button"),
        ("Brush.Accent.SelectedText", "Brush.Accent.Selected", 4.5, "text on selected item"),
        ("Brush.Status.Success", "Brush.Status.SuccessSurface", 4.5, "success status"),
        ("Brush.Status.Warning", "Brush.Status.WarningSurface", 4.5, "warning status"),
        ("Brush.Status.Danger", "Brush.Status.DangerSurface", 4.5, "danger status"),
        ("Brush.Status.Info", "Brush.Status.InfoSurface", 4.5, "info status")
    ];

    public static int Run()
    {
        var failures = 0;
        var root = FindRepositoryRoot();
        if (root is null)
        {
            Console.WriteLine("FAIL  Theme validation could not locate the repository root.");
            return 1;
        }

        var sourceRoot = Path.Combine(root, "src", "FFXIVLauncherEnhancer");
        var themeDirectory = Path.Combine(sourceRoot, "Styles", "Themes");
        var darkPath = Path.Combine(themeDirectory, "Theme.Dark.xaml");
        var lightPath = Path.Combine(themeDirectory, "Theme.Light.xaml");
        if (!File.Exists(darkPath) || !File.Exists(lightPath))
        {
            Console.WriteLine("FAIL  Dark and Light theme dictionaries must both exist.");
            return 1;
        }

        var themes = new[]
        {
            (Name: "Dark", Path: darkPath),
            (Name: "Light", Path: lightPath)
        };

        var dictionaries = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var theme in themes)
        {
            try
            {
                var document = XDocument.Load(theme.Path);
                var values = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var element in document.Root?.Elements() ?? Enumerable.Empty<XElement>())
                {
                    var key = (string?)element.Attribute(XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml"));
                    if (string.IsNullOrWhiteSpace(key))
                        continue;

                    var color = element.Name.LocalName switch
                    {
                        "SolidColorBrush" => (string?)element.Attribute("Color"),
                        "Color" => element.Value,
                        _ => null
                    };
                    if (!string.IsNullOrWhiteSpace(color))
                        values[key] = color.Trim();
                }

                foreach (var required in RequiredBrushes.Concat(RequiredColors))
                    Check(values.ContainsKey(required), $"{theme.Name} defines {required}");

                dictionaries[theme.Name] = values;
            }
            catch (Exception ex)
            {
                Check(false, $"{theme.Name} dictionary parses ({ex.Message})");
            }
        }

        var xamlFiles = Directory.EnumerateFiles(sourceRoot, "*.xaml", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}Themes{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        foreach (var path in xamlFiles)
        {
            var relative = Path.GetRelativePath(root, path);
            var content = File.ReadAllText(path);

            foreach (Match match in Regex.Matches(content, @"\{(?:DynamicResource|StaticResource)\s+([^}\s]+)\s*\}"))
            {
                var key = match.Groups[1].Value;
                if (key.StartsWith(BrushPrefix, StringComparison.Ordinal) ||
                    key.StartsWith(ColorPrefix, StringComparison.Ordinal))
                {
                    foreach (var theme in themes)
                        Check(dictionaries.TryGetValue(theme.Name, out var values) && values.ContainsKey(key),
                            $"{relative} references {key}, which exists in {theme.Name}");
                }
            }

            Check(!content.Contains("ThemeBrush_", StringComparison.Ordinal),
                $"{relative} uses semantic tokens instead of legacy HEX brush names");

            var literalColor = Regex.Match(
                content,
                @"\b(?:Background|Foreground|BorderBrush|Fill|Stroke|Color|SelectionBrush|CaretBrush)\s*=\s*""#[0-9A-Fa-f]{6,8}""");
            Check(!literalColor.Success,
                $"{relative} does not hard-code visual HEX colors in XAML");
        }

        foreach (var theme in themes)
        {
            if (!dictionaries.TryGetValue(theme.Name, out var values))
                continue;

            foreach (var pair in ContrastPairs)
            {
                if (!TryGetColor(values, pair.Foreground, out var foreground) ||
                    !TryGetColor(values, pair.Background, out var background))
                {
                    Check(false, $"{theme.Name} contrast colors exist for {pair.Name}");
                    continue;
                }

                var contrast = ContrastRatio(foreground, background);
                Check(contrast >= pair.Minimum,
                    $"{theme.Name} {pair.Name} contrast is {contrast:F2}:1 (minimum {pair.Minimum:F1}:1)");
            }
        }

        Console.WriteLine($"Theme token and contrast checks: {failures} failure(s).");
        return failures;

        void Check(bool passed, string description)
        {
            Console.WriteLine($"{(passed ? "PASS" : "FAIL")}  {description}");
            if (!passed)
                failures++;
        }
    }

    private static string? FindRepositoryRoot()
    {
        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            DirectoryInfo? current = new DirectoryInfo(start);
            while (current is not null)
            {
                if (Directory.Exists(Path.Combine(current.FullName, "src", "FFXIVLauncherEnhancer", "Styles", "Themes")))
                    return current.FullName;
                current = current.Parent;
            }
        }

        return null;
    }

    private static bool TryGetColor(
        IReadOnlyDictionary<string, string> values,
        string key,
        out (double R, double G, double B) color)
    {
        color = default;
        if (!values.TryGetValue(key, out var value))
            return false;

        var hex = value.TrimStart('#');
        if (hex.Length == 8)
            hex = hex[2..];
        if (hex.Length != 6)
            return false;

        try
        {
            color = (
                Convert.ToInt32(hex[..2], 16) / 255d,
                Convert.ToInt32(hex.Substring(2, 2), 16) / 255d,
                Convert.ToInt32(hex.Substring(4, 2), 16) / 255d);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static double ContrastRatio(
        (double R, double G, double B) foreground,
        (double R, double G, double B) background)
    {
        var first = RelativeLuminance(foreground);
        var second = RelativeLuminance(background);
        var lighter = Math.Max(first, second);
        var darker = Math.Min(first, second);
        return (lighter + 0.05) / (darker + 0.05);
    }

    private static double RelativeLuminance((double R, double G, double B) color)
    {
        static double Linearize(double channel) =>
            channel <= 0.04045
                ? channel / 12.92
                : Math.Pow((channel + 0.055) / 1.055, 2.4);

        return 0.2126 * Linearize(color.R) +
               0.7152 * Linearize(color.G) +
               0.0722 * Linearize(color.B);
    }
}
