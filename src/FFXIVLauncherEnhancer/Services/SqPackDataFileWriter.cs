using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;

namespace FFXIVLauncherEnhancer.Services;

internal sealed record SqPackDataFileInfo(
    byte DataFileId,
    long Length,
    bool IsModded,
    bool HasDataDigest);

/// <summary>
/// Creates and validates writable SqPack DAT containers for font resources.
/// Only known modded DAT files are extended. Original game DAT files are never
/// selected as append targets.
/// </summary>
internal static class SqPackDataFileWriter
{
    internal const int MaximumDataFileCount = 8;
    internal const long MaximumDataFileLength = 2_000_000_000L;
    internal const int DataStart = 0x800;
    internal const int DataAlignment = 256;

    private const int SqPackHeaderSize = 1024;
    private const int DataHeaderSize = 1024;
    private const int ModMarkerOffset = 0x200;
    private const uint ModifiedFullMarker = 1337;
    private const uint ModifiedPartialMarker = 6969;

    public static string GetFileName(byte dataFileId) =>
        dataFileId < MaximumDataFileCount
            ? $"000000.win32.dat{dataFileId}"
            : throw new ArgumentOutOfRangeException(nameof(dataFileId));

    public static string GetPath(string sqPackDirectory, byte dataFileId) =>
        Path.Combine(sqPackDirectory, GetFileName(dataFileId));

    public static bool TryInspectWritable(
        string path,
        byte expectedDataFileId,
        out SqPackDataFileInfo? info)
    {
        info = null;
        try
        {
            var inspected = Inspect(path, expectedDataFileId);
            if (!inspected.IsModded ||
                inspected.Length < DataStart ||
                inspected.Length > MaximumDataFileLength ||
                inspected.Length % DataAlignment != 0)
                return false;

            info = inspected;
            return true;
        }
        catch (Exception ex) when (
            ex is IOException or UnauthorizedAccessException or InvalidDataException or
                ArgumentException or OverflowException)
        {
            return false;
        }
    }

    public static SqPackDataFileInfo Inspect(string path, byte expectedDataFileId)
    {
        if (expectedDataFileId >= MaximumDataFileCount)
            throw new ArgumentOutOfRangeException(nameof(expectedDataFileId));

        var info = new FileInfo(path);
        if (!info.Exists)
            throw new FileNotFoundException("The SqPack DAT file does not exist.", path);
        if (info.Length < DataStart ||
            info.Length > MaximumDataFileLength ||
            info.Length % DataAlignment != 0)
            throw new InvalidDataException("The SqPack DAT file has an invalid size or alignment.");

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var sqPackHeader = new byte[SqPackHeaderSize];
        stream.ReadExactly(sqPackHeader);

        if (!sqPackHeader.AsSpan(0, 6).SequenceEqual("SqPack"u8) ||
            BinaryPrimitives.ReadUInt32LittleEndian(sqPackHeader.AsSpan(0x0C, 4)) != SqPackHeaderSize ||
            BinaryPrimitives.ReadUInt32LittleEndian(sqPackHeader.AsSpan(0x10, 4)) != 1 ||
            BinaryPrimitives.ReadUInt32LittleEndian(sqPackHeader.AsSpan(0x14, 4)) != 1)
            throw new InvalidDataException("The selected file is not a supported FFXIV SqPack DAT file.");

        VerifyOptionalDigest(
            sqPackHeader.AsSpan(960, 20),
            SHA1.HashData(sqPackHeader.AsSpan(0, 960)),
            SHA1.HashData(sqPackHeader.AsSpan(0, 959)),
            "SqPack header");

        var markerA = BinaryPrimitives.ReadUInt32LittleEndian(sqPackHeader.AsSpan(ModMarkerOffset, 4));
        var markerB = BinaryPrimitives.ReadUInt32LittleEndian(sqPackHeader.AsSpan(ModMarkerOffset + 4, 4));
        var hasKnownModMarker =
            markerA == ModifiedFullMarker && markerB == ModifiedFullMarker ||
            markerA == ModifiedPartialMarker && markerB == ModifiedPartialMarker;

        var dataHeader = new byte[DataHeaderSize];
        stream.Position = SqPackHeaderSize;
        stream.ReadExactly(dataHeader);

        if (BinaryPrimitives.ReadUInt32LittleEndian(dataHeader.AsSpan(0, 4)) != DataHeaderSize ||
            BinaryPrimitives.ReadUInt32LittleEndian(dataHeader.AsSpan(0x08, 4)) != 16 ||
            BinaryPrimitives.ReadUInt32LittleEndian(dataHeader.AsSpan(0x10, 4)) != checked((uint)expectedDataFileId + 1u))
            throw new InvalidDataException("The DAT header identity does not match its filename.");

        var declaredDataBytes = checked((long)BinaryPrimitives.ReadUInt32LittleEndian(dataHeader.AsSpan(0x0C, 4)) * 128L);
        var actualDataBytes = info.Length - DataStart;
        if (declaredDataBytes != actualDataBytes)
            throw new InvalidDataException(
                $"DAT{expectedDataFileId} header length mismatch: declared {declaredDataBytes} bytes, actual {actualDataBytes} bytes.");

        VerifyOptionalDigest(
            dataHeader.AsSpan(960, 20),
            SHA1.HashData(dataHeader.AsSpan(0, 960)),
            null,
            "DAT header");

        var dataDigestField = dataHeader.AsSpan(0x20, 64);
        var hasDataDigest = dataDigestField.IndexOfAnyExcept((byte)0) >= 0;
        if (hasDataDigest)
        {
            var storedDataDigest = dataDigestField[..20];
            stream.Position = DataStart;
            var calculatedDataDigest = SHA1.HashData(stream);
            if (!CryptographicOperations.FixedTimeEquals(storedDataDigest, calculatedDataDigest))
                throw new InvalidDataException($"DAT{expectedDataFileId} data SHA-1 does not match its physical contents.");
        }

        // TexTools marks current modded DATs with 1337/6969 in the SqPack
        // header. Its legacy format predates those markers and is identified
        // by an all-zero DAT data-hash field. Match that compatibility rule,
        // but only after validating the repository header, DAT number, size,
        // alignment and both optional header digests above.
        var isLegacyTexToolsDat =
            markerA == 0 && markerB == 0 && !hasDataDigest;
        var isModded = hasKnownModMarker || isLegacyTexToolsDat;

        return new SqPackDataFileInfo(expectedDataFileId, info.Length, isModded, hasDataDigest);
    }

    public static void CreateNew(string path, byte dataFileId)
    {
        if (dataFileId >= MaximumDataFileCount)
            throw new ArgumentOutOfRangeException(nameof(dataFileId));

        var sqPackHeader = new byte[SqPackHeaderSize];
        "SqPack"u8.CopyTo(sqPackHeader);
        BinaryPrimitives.WriteUInt32LittleEndian(sqPackHeader.AsSpan(0x0C, 4), SqPackHeaderSize);
        BinaryPrimitives.WriteUInt32LittleEndian(sqPackHeader.AsSpan(0x10, 4), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(sqPackHeader.AsSpan(0x14, 4), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(sqPackHeader.AsSpan(0x20, 4), uint.MaxValue);
        BinaryPrimitives.WriteUInt32LittleEndian(sqPackHeader.AsSpan(ModMarkerOffset, 4), ModifiedFullMarker);
        BinaryPrimitives.WriteUInt32LittleEndian(sqPackHeader.AsSpan(ModMarkerOffset + 4, 4), ModifiedFullMarker);
        WriteDigest(sqPackHeader, 960, SHA1.HashData(sqPackHeader.AsSpan(0, 959)));

        var dataHeader = new byte[DataHeaderSize];
        BinaryPrimitives.WriteUInt32LittleEndian(dataHeader.AsSpan(0, 4), DataHeaderSize);
        BinaryPrimitives.WriteUInt32LittleEndian(dataHeader.AsSpan(0x08, 4), 16);
        BinaryPrimitives.WriteUInt32LittleEndian(dataHeader.AsSpan(0x10, 4), checked((uint)dataFileId + 1u));
        BinaryPrimitives.WriteUInt32LittleEndian(dataHeader.AsSpan(0x18, 4), 2_000_000_000);
        WriteDigest(dataHeader, 960, SHA1.HashData(dataHeader.AsSpan(0, 960)));

        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        stream.Write(sqPackHeader);
        stream.Write(dataHeader);
        stream.Flush(flushToDisk: true);
    }

    public static void UpdateHeader(FileStream stream, byte dataFileId)
    {
        if (!stream.CanRead || !stream.CanWrite || !stream.CanSeek)
            throw new ArgumentException("The DAT stream must be readable, writable and seekable.", nameof(stream));
        if (dataFileId >= MaximumDataFileCount)
            throw new ArgumentOutOfRangeException(nameof(dataFileId));
        if (stream.Length < DataStart ||
            stream.Length > MaximumDataFileLength ||
            stream.Length % DataAlignment != 0 ||
            (stream.Length - DataStart) % 128 != 0)
            throw new InvalidDataException("The staged DAT length is not a valid SqPack data-file length.");

        var sqPackHeader = new byte[SqPackHeaderSize];
        stream.Position = 0;
        stream.ReadExactly(sqPackHeader);
        if (!sqPackHeader.AsSpan(0, 6).SequenceEqual("SqPack"u8))
            throw new InvalidDataException("The staged DAT lost its SqPack header.");

        var dataHeader = new byte[DataHeaderSize];
        stream.Position = SqPackHeaderSize;
        stream.ReadExactly(dataHeader);
        if (BinaryPrimitives.ReadUInt32LittleEndian(dataHeader.AsSpan(0, 4)) != DataHeaderSize)
            throw new InvalidDataException("The staged DAT header size is invalid.");

        BinaryPrimitives.WriteUInt32LittleEndian(
            dataHeader.AsSpan(0x0C, 4),
            checked((uint)((stream.Length - DataStart) / 128)));
        BinaryPrimitives.WriteUInt32LittleEndian(dataHeader.AsSpan(0x10, 4), checked((uint)dataFileId + 1u));
        BinaryPrimitives.WriteUInt32LittleEndian(dataHeader.AsSpan(0x18, 4), 2_000_000_000);

        stream.Position = DataStart;
        var dataDigest = SHA1.HashData(stream);
        dataHeader.AsSpan(0x20, 64).Clear();
        dataDigest.CopyTo(dataHeader.AsSpan(0x20, dataDigest.Length));

        var dataHeaderDigest = SHA1.HashData(dataHeader.AsSpan(0, 960));
        dataHeader.AsSpan(960, 64).Clear();
        dataHeaderDigest.CopyTo(dataHeader.AsSpan(960, dataHeaderDigest.Length));

        BinaryPrimitives.WriteUInt32LittleEndian(sqPackHeader.AsSpan(ModMarkerOffset, 4), ModifiedFullMarker);
        BinaryPrimitives.WriteUInt32LittleEndian(sqPackHeader.AsSpan(ModMarkerOffset + 4, 4), ModifiedFullMarker);
        var sqPackDigest = SHA1.HashData(sqPackHeader.AsSpan(0, 959));
        sqPackHeader.AsSpan(960, 64).Clear();
        sqPackDigest.CopyTo(sqPackHeader.AsSpan(960, sqPackDigest.Length));

        stream.Position = 0;
        stream.Write(sqPackHeader);
        stream.Write(dataHeader);
        stream.Flush(flushToDisk: true);
    }

    private static void VerifyOptionalDigest(
        ReadOnlySpan<byte> stored,
        ReadOnlySpan<byte> calculatedPrimary,
        byte[]? calculatedLegacy,
        string description)
    {
        if (stored.IndexOfAnyExcept((byte)0) < 0)
            return;

        var matches = CryptographicOperations.FixedTimeEquals(stored, calculatedPrimary);
        if (!matches && calculatedLegacy is not null)
            matches = CryptographicOperations.FixedTimeEquals(stored, calculatedLegacy);

        if (!matches)
            throw new InvalidDataException($"The {description} SHA-1 digest is invalid.");
    }

    private static void WriteDigest(byte[] data, int offset, byte[] digest)
    {
        data.AsSpan(offset, 64).Clear();
        digest.CopyTo(data, offset);
    }
}
