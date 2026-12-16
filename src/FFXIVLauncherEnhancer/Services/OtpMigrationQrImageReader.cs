using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ZXing;
using ZXing.Common;

namespace FFXIVLauncherEnhancer.Services;

/// <summary>
/// Decodes Google Authenticator migration QR images entirely on the local PC.
/// No image or OTP secret is sent to a remote service.
/// </summary>
public static class OtpMigrationQrImageReader
{
    private const long MaximumImageFileBytes = 25L * 1024 * 1024;
    private const long MaximumImagePixels = 36L * 1024 * 1024;

    public static IReadOnlyList<OtpMigrationBatch> DecodeFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            throw new ArgumentException("An image file path is required.", nameof(filePath));

        var file = new FileInfo(filePath);
        if (!file.Exists)
            throw new FileNotFoundException("The selected QR image file could not be found.", filePath);
        if (file.Length <= 0 || file.Length > MaximumImageFileBytes)
            throw new InvalidDataException("The QR image is too large to process safely.");

        using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.Read);
        var decoder = BitmapDecoder.Create(
            stream,
            BitmapCreateOptions.PreservePixelFormat,
            BitmapCacheOption.OnLoad);

        if (decoder.Frames.Count == 0)
            throw new InvalidDataException("The selected QR image does not contain a readable image frame.");

        var frame = decoder.Frames[0];
        var width = frame.PixelWidth;
        var height = frame.PixelHeight;
        if (width <= 0 || height <= 0 || (long)width * height > MaximumImagePixels)
            throw new InvalidDataException("The QR image is too large to process safely.");

        var grayscale = new FormatConvertedBitmap(frame, PixelFormats.Gray8, null, 0);
        var stride = grayscale.PixelWidth;
        var pixels = new byte[checked(stride * grayscale.PixelHeight)];
        grayscale.CopyPixels(pixels, stride, 0);

        var reader = new BarcodeReaderGeneric
        {
            AutoRotate = true,
            Options = new DecodingOptions
            {
                PossibleFormats = new List<BarcodeFormat> { BarcodeFormat.QR_CODE },
                TryHarder = true,
                TryInverted = true
            }
        };

        var results = reader.DecodeMultiple(
            pixels,
            grayscale.PixelWidth,
            grayscale.PixelHeight,
            RGBLuminanceSource.BitmapFormat.Gray8);

        if (results is null || results.Length == 0)
            throw new InvalidDataException("No Google Authenticator migration QR code was found in the selected image.");

        return results
            .Select(result => OtpMigrationParser.ParseMigrationUri(result.Text))
            .ToArray();
    }
}
