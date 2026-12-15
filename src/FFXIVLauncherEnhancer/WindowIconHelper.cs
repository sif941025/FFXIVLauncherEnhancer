using System.Buffers.Binary;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media.Imaging;

namespace FFXIVLauncherEnhancer;

/// <summary>
/// Loads a PNG frame from the embedded ICO. Frames are tried from largest to smallest:
/// a malformed high-resolution frame must not prevent a valid smaller frame from being used.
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
            var frames = ExtractPngFrames(icoBytes);

            if (frames.Count == 0)
            {
                WriteDiagnostic("ICO resource was found, but it contains no structurally valid PNG frames.");
                return;
            }

            foreach (var candidate in frames)
            {
                try
                {
                    using var pngStream = new MemoryStream(candidate.Data, writable: false);
                    var decoder = BitmapDecoder.Create(
                        pngStream,
                        BitmapCreateOptions.PreservePixelFormat,
                        BitmapCacheOption.OnLoad);

                    var frame = decoder.Frames.FirstOrDefault();
                    if (frame is null)
                    {
                        WriteDiagnostic($"PNG frame {candidate.Width}x{candidate.Height} decoded without an image frame; trying smaller frame.");
                        continue;
                    }

                    frame.Freeze();
                    window.Icon = frame;
                    WriteDiagnostic($"Applied embedded PNG icon ({frame.PixelWidth}x{frame.PixelHeight}) to {window.GetType().Name}.");
                    return;
                }
                catch (Exception ex)
                {
                    WriteDiagnostic($"PNG frame {candidate.Width}x{candidate.Height} failed to decode; trying smaller frame. {ex.GetType().Name}: {ex.Message}");
                }
            }

            WriteDiagnostic("All embedded PNG icon frames failed to decode.");
        }
        catch (Exception ex)
        {
            WriteDiagnostic("Failed to apply embedded icon: " + ex);
        }
    }

    private static List<(int Width, int Height, byte[] Data)> ExtractPngFrames(byte[] ico)
    {
        var frames = new List<(int Width, int Height, byte[] Data)>();

        // ICONDIR: reserved (2), type (2), count (2), followed by 16-byte entries.
        if (ico.Length < 6 ||
            BinaryPrimitives.ReadUInt16LittleEndian(ico.AsSpan(0, 2)) != 0 ||
            BinaryPrimitives.ReadUInt16LittleEndian(ico.AsSpan(2, 2)) != 1)
            return frames;

        var count = BinaryPrimitives.ReadUInt16LittleEndian(ico.AsSpan(4, 2));
        if (count == 0 || 6L + count * 16L > ico.Length)
            return frames;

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
            {
                WriteDiagnostic($"Skipping invalid ICO directory entry {i} ({width}x{height}): payload is out of bounds.");
                continue;
            }

            var start = checked((int)imageOffset);
            var length = checked((int)byteCount);
            if (!ico.AsSpan(start, PngSignature.Length).SequenceEqual(PngSignature))
            {
                WriteDiagnostic($"Skipping ICO directory entry {i} ({width}x{height}): payload is not PNG-backed.");
                continue;
            }

            var png = ico.AsSpan(start, length).ToArray();
            if (!HasCompletePngChunks(png))
            {
                WriteDiagnostic($"Skipping ICO directory entry {i} ({width}x{height}): PNG chunk data is incomplete.");
                continue;
            }

            frames.Add((width, height, png));
        }

        return frames
            .OrderByDescending(x => x.Width * x.Height)
            .ToList();
    }

    private static bool HasCompletePngChunks(byte[] png)
    {
        if (png.Length < PngSignature.Length + 12 ||
            !png.AsSpan(0, PngSignature.Length).SequenceEqual(PngSignature))
            return false;

        var offset = PngSignature.Length;
        var foundHeader = false;
        var foundImageData = false;

        while (offset <= png.Length - 12)
        {
            var chunkLength = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(offset, 4));
            if (chunkLength > int.MaxValue)
                return false;

            var totalLength = 12L + chunkLength;
            if (totalLength > png.Length - offset)
                return false;

            var chunkType = System.Text.Encoding.ASCII.GetString(png, offset + 4, 4);
            if (chunkType == "IHDR")
                foundHeader = true;
            else if (chunkType == "IDAT")
                foundImageData = true;
            else if (chunkType == "IEND")
                return foundHeader && foundImageData && chunkLength == 0 &&
                    offset + totalLength == png.Length;

            offset += checked((int)totalLength);
        }

        return false;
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
