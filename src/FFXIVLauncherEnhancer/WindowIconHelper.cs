using System.Buffers.Binary;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media.Imaging;

namespace FFXIVLauncherEnhancer;

/// <summary>
/// Reads the PNG image payload embedded inside the ICO container.
/// WPF's BitmapDecoder does not reliably decode this project's PNG-backed ICO directly.
/// All failures are diagnostic-only and never prevent application startup.
/// </summary>
internal static class WindowIconHelper
{
    private const string ResourceName = "FFXIVLauncherEnhancer.Assets.FFXIVLauncherEnhancer.ico";
    private static readonly byte[] PngSignature = [137, 80, 78, 71, 13, 10, 26, 10];

    public static void TryApply(Window window)
    {
        try
        {
            var assembly = typeof(WindowIconHelper).Assembly;
            using var resource = assembly.GetManifestResourceStream(ResourceName);

            if (resource is null)
            {
                WriteDiagnostic("Embedded icon resource was not found. Available resources: " +
                    string.Join(", ", assembly.GetManifestResourceNames()));
                return;
            }

            using var buffer = new MemoryStream();
            resource.CopyTo(buffer);
            var icoBytes = buffer.ToArray();

            var pngBytes = ExtractLargestPngFrame(icoBytes);
            if (pngBytes is null)
            {
                WriteDiagnostic("ICO resource was found, but no valid PNG-backed icon frame was present.");
                return;
            }

            using var pngStream = new MemoryStream(pngBytes, writable: false);
            var decoder = BitmapDecoder.Create(
                pngStream,
                BitmapCreateOptions.PreservePixelFormat,
                BitmapCacheOption.OnLoad);

            var frame = decoder.Frames.FirstOrDefault();
            if (frame is null)
            {
                WriteDiagnostic("The extracted PNG icon frame could not be decoded.");
                return;
            }

            frame.Freeze();
            window.Icon = frame;
            WriteDiagnostic($"Applied embedded PNG icon ({frame.PixelWidth}x{frame.PixelHeight}) to {window.GetType().Name}.");
        }
        catch (Exception ex)
        {
            WriteDiagnostic("Failed to apply embedded icon: " + ex);
        }
    }

    private static byte[]? ExtractLargestPngFrame(byte[] ico)
    {
        // ICONDIR: reserved (2), type (2), count (2), followed by 16-byte entries.
        if (ico.Length < 6 ||
            BinaryPrimitives.ReadUInt16LittleEndian(ico.AsSpan(0, 2)) != 0 ||
            BinaryPrimitives.ReadUInt16LittleEndian(ico.AsSpan(2, 2)) != 1)
            return null;

        var count = BinaryPrimitives.ReadUInt16LittleEndian(ico.AsSpan(4, 2));
        if (count == 0 || 6L + count * 16L > ico.Length)
            return null;

        byte[]? bestFrame = null;
        var bestArea = -1;

        for (var i = 0; i < count; i++)
        {
            var entryOffset = 6 + i * 16;
            var width = ico[entryOffset] == 0 ? 256 : ico[entryOffset];
            var height = ico[entryOffset + 1] == 0 ? 256 : ico[entryOffset + 1];
            var byteCount = BinaryPrimitives.ReadUInt32LittleEndian(ico.AsSpan(entryOffset + 8, 4));
            var imageOffset = BinaryPrimitives.ReadUInt32LittleEndian(ico.AsSpan(entryOffset + 12, 4));

            if (byteCount < PngSignature.Length ||
                imageOffset > ico.Length ||
                byteCount > ico.Length - imageOffset)
                continue;

            var start = checked((int)imageOffset);
            var length = checked((int)byteCount);
            if (!ico.AsSpan(start, PngSignature.Length).SequenceEqual(PngSignature))
                continue;

            var area = width * height;
            if (area <= bestArea)
                continue;

            bestArea = area;
            bestFrame = ico.AsSpan(start, length).ToArray();
        }

        return bestFrame;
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
