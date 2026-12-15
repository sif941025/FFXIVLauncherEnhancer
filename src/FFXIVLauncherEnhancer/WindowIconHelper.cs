using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media.Imaging;

namespace FFXIVLauncherEnhancer;

/// <summary>
/// Loads the window icon from an embedded assembly resource.
/// Icon failures are logged and never prevent the application from starting.
/// </summary>
internal static class WindowIconHelper
{
    private const string ResourceName = "FFXIVLauncherEnhancer.Assets.FFXIVLauncherEnhancer.ico";

    public static void TryApply(Window window)
    {
        try
        {
            var assembly = typeof(WindowIconHelper).Assembly;
            using var stream = assembly.GetManifestResourceStream(ResourceName);

            if (stream is null)
            {
                WriteDiagnostic("Embedded icon resource was not found. Available resources: " +
                    string.Join(", ", assembly.GetManifestResourceNames()));
                return;
            }

            var decoder = BitmapDecoder.Create(
                stream,
                BitmapCreateOptions.PreservePixelFormat,
                BitmapCacheOption.OnLoad);

            var frame = decoder.Frames
                .OrderByDescending(x => x.PixelWidth * x.PixelHeight)
                .FirstOrDefault();

            if (frame is null)
            {
                WriteDiagnostic("The embedded ICO did not contain a decodable image frame.");
                return;
            }

            frame.Freeze();
            window.Icon = frame;
            WriteDiagnostic($"Applied embedded icon ({frame.PixelWidth}x{frame.PixelHeight}) to {window.GetType().Name}.");
        }
        catch (Exception ex)
        {
            WriteDiagnostic("Failed to apply embedded icon: " + ex);
        }
    }

    private static void WriteDiagnostic(string message)
    {
        try
        {
            var directory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "FFXIVLauncherEnhancer",
                "logs");
            Directory.CreateDirectory(directory);
            File.AppendAllText(
                Path.Combine(directory, "icon-debug.log"),
                $"[{DateTimeOffset.Now:O}] {message}{Environment.NewLine}");
        }
        catch
        {
            // Diagnostics must never interfere with application startup.
        }
    }
}
