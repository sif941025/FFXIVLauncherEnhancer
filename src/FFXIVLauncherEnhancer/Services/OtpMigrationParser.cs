using System.IO;
using System.Text;

namespace FFXIVLauncherEnhancer.Services;

/// <summary>
/// One OTP entry carried by a Google Authenticator migration export.
/// The secret is kept out of display strings and is only copied into the
/// existing password-box flow after the user selects a supported entry.
/// </summary>
public sealed record OtpMigrationEntry(
    string Name,
    string Issuer,
    string SecretBase32,
    int Algorithm,
    int Digits,
    int Type,
    long Counter,
    int PeriodSeconds,
    int SecretByteLength)
{
    public bool IsSupported =>
        Type == 2 &&
        Algorithm == 1 &&
        Digits == 1 &&
        PeriodSeconds == 30 &&
        SecretByteLength >= 10 &&
        SecretBase32.Length <= 128;

    public string AlgorithmName => Algorithm switch
    {
        1 => "SHA-1",
        2 => "SHA-256",
        3 => "SHA-512",
        4 => "MD5",
        _ => "Unspecified"
    };

    public string TypeName => Type switch
    {
        1 => "HOTP",
        2 => "TOTP",
        _ => "Unspecified"
    };

    public string GetUnsupportedReason()
    {
        if (string.IsNullOrEmpty(SecretBase32) || SecretByteLength < 10 || SecretBase32.Length > 128)
            return "The OTP secret is shorter or longer than the key size supported by Enhancer.";
        if (Type == 1)
            return "This entry uses HOTP. Enhancer currently supports time-based TOTP only.";
        if (Type != 2)
            return "This entry has an unspecified OTP type. Enhancer currently supports TOTP only.";
        if (Algorithm != 1)
            return "This entry uses " + AlgorithmName + ". Enhancer currently supports SHA-1 only.";
        if (Digits == 2)
            return "This entry uses 8-digit codes. Enhancer currently supports 6-digit codes only.";
        if (Digits != 1)
            return "This entry does not specify a supported digit count. Enhancer currently supports 6-digit codes only.";
        if (PeriodSeconds != 30)
            return "This entry uses a " + PeriodSeconds + "-second period. Enhancer currently supports 30-second codes only.";
        return string.Empty;
    }
}

public sealed record OtpMigrationBatch(
    int Version,
    int BatchSize,
    int BatchIndex,
    int BatchId,
    IReadOnlyList<OtpMigrationEntry> Entries);

/// <summary>
/// Parses the Google Authenticator otpauth-migration URI and its protobuf
/// payload. Unknown protobuf fields are skipped so newer exports remain
/// forward-compatible.
/// </summary>
public static class OtpMigrationParser
{
    private const int MaximumPayloadBytes = 2 * 1024 * 1024;
    private const int MaximumEntriesPerPayload = 100;
    private const int MaximumBatchSize = 64;
    private const int MaximumSecretBytes = 512;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public static OtpMigrationBatch ParseMigrationUri(string migrationUri)
    {
        if (string.IsNullOrWhiteSpace(migrationUri) ||
            !migrationUri.TrimStart().StartsWith("otpauth-migration://", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("The clipboard does not contain an otpauth-migration link.");
        }

        string? encodedData = null;
        var questionMark = migrationUri.IndexOf('?');
        if (questionMark >= 0 && questionMark + 1 < migrationUri.Length)
        {
            foreach (var pair in migrationUri[(questionMark + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var separator = pair.IndexOf('=');
                if (separator <= 0)
                    continue;

                var key = Uri.UnescapeDataString(pair[..separator]);
                if (!string.Equals(key, "data", StringComparison.OrdinalIgnoreCase))
                    continue;

                encodedData = Uri.UnescapeDataString(pair[(separator + 1)..]);
                break;
            }
        }

        if (string.IsNullOrWhiteSpace(encodedData))
            throw new InvalidDataException("The migration link does not contain the required data parameter.");

        byte[] payloadBytes;
        try
        {
            var normalized = encodedData.Trim()
                .Replace('-', '+')
                .Replace('_', '/');

            if (normalized.Length % 4 == 1 ||
                normalized.Any(character =>
                    !(char.IsAsciiLetterOrDigit(character) ||
                      character is '+' or '/' or '=')))
            {
                throw new FormatException("Invalid Base64URL characters.");
            }

            normalized = normalized.TrimEnd('=');
            normalized += new string('=', (4 - normalized.Length % 4) % 4);
            payloadBytes = Convert.FromBase64String(normalized);
        }
        catch (FormatException ex)
        {
            throw new InvalidDataException("The migration link contains invalid Base64URL data.", ex);
        }

        if (payloadBytes.Length == 0 || payloadBytes.Length > MaximumPayloadBytes)
            throw new InvalidDataException("The migration payload is empty or exceeds the safe size limit.");

        return ParsePayload(payloadBytes);
    }

    public static IReadOnlyList<OtpMigrationEntry> CombineBatches(IEnumerable<OtpMigrationBatch> source)
    {
        var batches = source?.ToList() ?? [];
        if (batches.Count == 0)
            throw new InvalidDataException("No Google Authenticator migration QR codes were found.");
        if (batches.Count > MaximumBatchSize)
            throw new InvalidDataException("Too many QR images were selected. Select one Google Authenticator export at a time.");

        if (batches.All(batch => batch.BatchSize == 1))
        {
            var independentEntries = new List<OtpMigrationEntry>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in batches.SelectMany(batch => batch.Entries))
            {
                var identity = entry.Issuer + "\0" + entry.Name + "\0" + entry.SecretBase32;
                if (seen.Add(identity))
                    independentEntries.Add(entry);
            }

            if (independentEntries.Count == 0)
                throw new InvalidDataException("The selected QR images do not contain any OTP entries.");
            if (independentEntries.Count > MaximumEntriesPerPayload * MaximumBatchSize)
                throw new InvalidDataException("The QR export contains too many OTP entries.");
            return independentEntries;
        }

        if (batches.Any(batch => batch.BatchSize == 1))
            throw new InvalidDataException("QR images from different multi-part exports cannot be combined. Import one export at a time.");

        var expectedBatch = batches[0].BatchSize;
        var expectedId = batches[0].BatchId;
        if (batches.Any(batch => batch.BatchSize != expectedBatch || batch.BatchId != expectedId))
            throw new InvalidDataException("QR images from different multi-part exports cannot be combined. Import one export at a time.");

        if (batches.Count != expectedBatch)
            throw new InvalidDataException(string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "This QR export is incomplete. Found {0} of {1} QR codes.",
                batches.Count,
                expectedBatch));

        var ordered = new OtpMigrationBatch[expectedBatch];
        foreach (var batch in batches)
        {
            if (ordered[batch.BatchIndex] is not null)
                throw new InvalidDataException("A QR batch segment was selected more than once. Remove duplicate images.");
            ordered[batch.BatchIndex] = batch;
        }

        if (ordered.Any(batch => batch is null))
            throw new InvalidDataException(string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "This QR export is incomplete. Found {0} of {1} QR codes.",
                ordered.Count(batch => batch is not null),
                expectedBatch));

        var entries = ordered.SelectMany(batch => batch!.Entries).ToList();
        if (entries.Count == 0)
            throw new InvalidDataException("The selected QR images do not contain any OTP entries.");
        if (entries.Count > MaximumEntriesPerPayload * MaximumBatchSize)
            throw new InvalidDataException("The QR export contains too many OTP entries.");
        return entries;
    }

    public static string Base32Encode(ReadOnlySpan<byte> bytes)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var output = new StringBuilder((bytes.Length * 8 + 4) / 5);
        var buffer = 0;
        var bits = 0;

        foreach (var value in bytes)
        {
            buffer = (buffer << 8) | value;
            bits += 8;
            while (bits >= 5)
            {
                bits -= 5;
                output.Append(alphabet[(buffer >> bits) & 31]);
                buffer &= (1 << bits) - 1;
            }
        }

        if (bits > 0)
            output.Append(alphabet[(buffer << (5 - bits)) & 31]);

        return output.ToString();
    }

    private static OtpMigrationBatch ParsePayload(ReadOnlySpan<byte> data)
    {
        var offset = 0;
        var entries = new List<OtpMigrationEntry>();
        var version = 0;
        var batchSize = 1;
        var batchIndex = 0;
        var batchId = 0;

        while (offset < data.Length)
        {
            var (field, wireType) = ReadTag(data, ref offset);
            switch (field)
            {
                case 1 when wireType == 2:
                    entries.Add(ParseOtpParameters(ReadLengthDelimited(data, ref offset)));
                    if (entries.Count > MaximumEntriesPerPayload)
                        throw new InvalidDataException("The QR export contains too many OTP entries.");
                    break;
                case 2 when wireType == 0:
                    version = ReadInt32(data, ref offset);
                    break;
                case 3 when wireType == 0:
                    batchSize = ReadInt32(data, ref offset);
                    break;
                case 4 when wireType == 0:
                    batchIndex = ReadInt32(data, ref offset);
                    break;
                case 5 when wireType == 0:
                    batchId = ReadInt32(data, ref offset);
                    break;
                default:
                    SkipField(data, ref offset, wireType);
                    break;
            }
        }

        if (entries.Count == 0)
            throw new InvalidDataException("The migration QR code does not contain any OTP entries.");
        if (batchSize < 1 || batchSize > MaximumBatchSize || batchIndex < 0 || batchIndex >= batchSize)
            throw new InvalidDataException("The migration QR code contains invalid batch information.");

        return new OtpMigrationBatch(version, batchSize, batchIndex, batchId, entries);
    }

    private static OtpMigrationEntry ParseOtpParameters(ReadOnlySpan<byte> data)
    {
        var offset = 0;
        byte[]? secret = null;
        var name = string.Empty;
        var issuer = string.Empty;
        var algorithm = 0;
        var digits = 0;
        var type = 0;
        long counter = 0;
        var periodSeconds = 30;

        while (offset < data.Length)
        {
            var (field, wireType) = ReadTag(data, ref offset);
            switch (field)
            {
                case 1 when wireType == 2:
                    secret = ReadLengthDelimited(data, ref offset).ToArray();
                    if (secret.Length > MaximumSecretBytes)
                        throw new InvalidDataException("An OTP secret in the migration QR exceeds the safe size limit.");
                    break;
                case 2 when wireType == 2:
                    name = ReadUtf8(data, ref offset);
                    break;
                case 3 when wireType == 2:
                    issuer = ReadUtf8(data, ref offset);
                    break;
                case 4 when wireType == 0:
                    algorithm = ReadInt32(data, ref offset);
                    break;
                case 5 when wireType == 0:
                    digits = ReadInt32(data, ref offset);
                    break;
                case 6 when wireType == 0:
                    type = ReadInt32(data, ref offset);
                    break;
                case 7 when wireType == 0:
                    counter = unchecked((long)ReadVarint(data, ref offset));
                    break;
                case 8 when wireType == 0:
                    var period = ReadInt32(data, ref offset);
                    if (period > 0)
                        periodSeconds = period;
                    break;
                default:
                    SkipField(data, ref offset, wireType);
                    break;
            }
        }

        if (secret is null || secret.Length == 0)
            throw new InvalidDataException("An OTP entry in the migration QR code does not contain a secret.");
        var base32 = Base32Encode(secret);

        return new OtpMigrationEntry(
            name,
            issuer,
            base32,
            algorithm,
            digits,
            type,
            counter,
            periodSeconds,
            secret.Length);
    }

    private static string ReadUtf8(ReadOnlySpan<byte> data, ref int offset)
    {
        try
        {
            return StrictUtf8.GetString(ReadLengthDelimited(data, ref offset));
        }
        catch (DecoderFallbackException ex)
        {
            throw new InvalidDataException("The migration QR code contains invalid UTF-8 text.", ex);
        }
    }

    private static (int Field, int WireType) ReadTag(ReadOnlySpan<byte> data, ref int offset)
    {
        var tag = ReadVarint(data, ref offset);
        var field = (int)(tag >> 3);
        var wireType = (int)(tag & 7);
        if (field <= 0)
            throw new InvalidDataException("The migration QR code contains an invalid protobuf field tag.");
        return (field, wireType);
    }

    private static int ReadInt32(ReadOnlySpan<byte> data, ref int offset)
    {
        var value = ReadVarint(data, ref offset);
        if (value > int.MaxValue)
            throw new InvalidDataException("The migration QR code contains an integer outside the supported range.");
        return (int)value;
    }

    private static ulong ReadVarint(ReadOnlySpan<byte> data, ref int offset)
    {
        ulong result = 0;
        var shift = 0;
        while (true)
        {
            if (offset >= data.Length || shift >= 64)
                throw new InvalidDataException("The migration QR code contains a truncated protobuf value.");

            var value = data[offset++];
            if (shift == 63 && (value & 0xFE) != 0)
                throw new InvalidDataException("The migration QR code contains an overflowing protobuf value.");

            result |= (ulong)(value & 0x7F) << shift;
            if ((value & 0x80) == 0)
                return result;

            shift += 7;
        }
    }

    private static ReadOnlySpan<byte> ReadLengthDelimited(ReadOnlySpan<byte> data, ref int offset)
    {
        var length = ReadVarint(data, ref offset);
        if (length > int.MaxValue || length > (ulong)(data.Length - offset))
            throw new InvalidDataException("The migration QR code contains a truncated protobuf field.");

        var result = data.Slice(offset, (int)length);
        offset += (int)length;
        return result;
    }

    private static void SkipField(ReadOnlySpan<byte> data, ref int offset, int wireType)
    {
        switch (wireType)
        {
            case 0:
                _ = ReadVarint(data, ref offset);
                break;
            case 1:
                SkipBytes(data, ref offset, 8);
                break;
            case 2:
                _ = ReadLengthDelimited(data, ref offset);
                break;
            case 5:
                SkipBytes(data, ref offset, 4);
                break;
            default:
                throw new InvalidDataException("The migration QR code contains an unsupported protobuf wire type.");
        }
    }

    private static void SkipBytes(ReadOnlySpan<byte> data, ref int offset, int count)
    {
        if (data.Length - offset < count)
            throw new InvalidDataException("The migration QR code contains a truncated protobuf field.");
        offset += count;
    }
}
