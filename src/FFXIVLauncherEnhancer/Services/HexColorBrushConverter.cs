using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace FFXIVLauncherEnhancer.Services;

public sealed class HexColorBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var color = TryParse(value as string, out var parsed)
            ? parsed
            : Color.FromRgb(0x72, 0x56, 0xD8);

        if (string.Equals(parameter?.ToString(), "contrast", StringComparison.OrdinalIgnoreCase))
        {
            var luminance = GetRelativeLuminance(color);
            var contrastWithBlack = (luminance + 0.05) / 0.05;
            var contrastWithWhite = 1.05 / (luminance + 0.05);
            return contrastWithBlack >= contrastWithWhite ? Brushes.Black : Brushes.White;
        }

        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;

    private static double GetRelativeLuminance(Color color)
    {
        static double Linearize(byte channel)
        {
            var value = channel / 255.0;
            return value <= 0.04045
                ? value / 12.92
                : Math.Pow((value + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Linearize(color.R)
             + 0.7152 * Linearize(color.G)
             + 0.0722 * Linearize(color.B);
    }

    private static bool TryParse(string? value, out Color color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(value) || value[0] != '#')
            return false;

        var digits = value.AsSpan(1);
        if (digits.Length is not (6 or 8) || !uint.TryParse(digits, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var parsed))
            return false;

        if (digits.Length == 6)
            color = Color.FromRgb((byte)(parsed >> 16), (byte)(parsed >> 8), (byte)parsed);
        else
            color = Color.FromArgb((byte)(parsed >> 24), (byte)(parsed >> 16), (byte)(parsed >> 8), (byte)parsed);
        return true;
    }
}
