using System;
using System.Buffers.Binary;
using System.IO;

namespace FFXIVLauncherEnhancer.Services;

/// <summary>
/// Performs bounds and consistency checks on FFXIV FDT font-table files before
/// they are passed to TexTools or written into a live game installation.
/// </summary>
internal static class FdtFontFileValidator
{
    private const int FileHeaderSize = 0x20;
    private const int FontTableHeaderSize = 0x20;
    private const int KerningTableHeaderSize = 0x10;
    private const int FontTableEntrySize = 0x10;
    private const int KerningTableEntrySize = 0x10;
    private const int MaximumTextureDimension = 8192;
    private const int MaximumTextureFiles = 20;
    private const int TextureChannelsPerFile = 4;

    public static void Validate(string resourcePath, ReadOnlySpan<byte> data)
    {
        if (data.Length < FileHeaderSize)
            Fail(resourcePath, $"file is only {data.Length} bytes; the FDT header requires {FileHeaderSize} bytes");

        RequireSignature(resourcePath, data, 0, "fcsv", "file");
        var fontHeaderOffset = ReadInt32(data, 0x08);
        var kerningHeaderOffset = ReadInt32(data, 0x0C);

        RequireRange(resourcePath, fontHeaderOffset, FontTableHeaderSize, data.Length, "font-table header");
        RequireRange(resourcePath, kerningHeaderOffset, KerningTableHeaderSize, data.Length, "kerning-table header");
        if (fontHeaderOffset < FileHeaderSize || kerningHeaderOffset < FileHeaderSize)
            Fail(resourcePath, "a table header overlaps the FDT file header");

        RequireSignature(resourcePath, data, fontHeaderOffset, "fthd", "font-table header");
        RequireSignature(resourcePath, data, kerningHeaderOffset, "knhd", "kerning-table header");

        var glyphCount = ReadInt32(data, fontHeaderOffset + 0x04);
        var declaredKerningCount = ReadInt32(data, fontHeaderOffset + 0x08);
        var textureWidth = ReadUInt16(data, fontHeaderOffset + 0x10);
        var textureHeight = ReadUInt16(data, fontHeaderOffset + 0x12);
        var kerningHeaderCount = ReadInt32(data, kerningHeaderOffset + 0x04);

        if (glyphCount <= 0)
            Fail(resourcePath, $"font-table entry count is invalid ({glyphCount})");
        if (declaredKerningCount < 0 || kerningHeaderCount < 0)
            Fail(resourcePath, "a kerning-table entry count is negative");
        if (textureWidth == 0 || textureHeight == 0 ||
            textureWidth > MaximumTextureDimension || textureHeight > MaximumTextureDimension)
        {
            Fail(resourcePath, $"font texture dimensions are invalid ({textureWidth} x {textureHeight})");
        }

        // Dalamud's FDT reader uses the smaller of these two independently
        // stored counts when reading kerning records. Mirror that behavior so
        // valid packages with inconsistent redundant counts are not rejected.
        var effectiveKerningCount = Math.Min(declaredKerningCount, kerningHeaderCount);

        var glyphBytes = checked((long)glyphCount * FontTableEntrySize);
        var fontTableEnd = checked((long)fontHeaderOffset + FontTableHeaderSize + glyphBytes);
        if (fontTableEnd > data.Length)
            Fail(resourcePath,
                $"glyph table extends beyond the FDT payload (count {glyphCount}, payload size {data.Length})");

        var kerningBytes = checked((long)effectiveKerningCount * KerningTableEntrySize);
        var kerningTableEnd = checked((long)kerningHeaderOffset + KerningTableHeaderSize + kerningBytes);
        if (kerningTableEnd > data.Length)
            Fail(resourcePath,
                $"kerning table extends beyond the FDT payload (count {declaredKerningCount}, payload size {data.Length})");

        var fontTableStart = (long)fontHeaderOffset;
        var kerningTableStart = (long)kerningHeaderOffset;
        if (RangesOverlap(fontTableStart, fontTableEnd, kerningTableStart, kerningTableEnd))
            Fail(resourcePath, "the glyph and kerning tables overlap");

        var glyphStart = fontHeaderOffset + FontTableHeaderSize;
        var maximumTextureIndex = (MaximumTextureFiles * TextureChannelsPerFile) - 1;
        for (var index = 0; index < glyphCount; index++)
        {
            var entryOffset = checked(glyphStart + (index * FontTableEntrySize));
            var textureIndex = ReadUInt16(data, entryOffset + 0x06);
            var x = ReadUInt16(data, entryOffset + 0x08);
            var y = ReadUInt16(data, entryOffset + 0x0A);
            var width = data[entryOffset + 0x0C];
            var height = data[entryOffset + 0x0D];

            // Empty glyphs such as whitespace need no backing texture rectangle.
            if (width == 0 || height == 0)
                continue;

            if (textureIndex > maximumTextureIndex)
            {
                Fail(resourcePath,
                    $"glyph {index} references texture channel {textureIndex}; the supported FFXIV font limit is {maximumTextureIndex}");
            }

            if ((uint)x + width > textureWidth || (uint)y + height > textureHeight)
            {
                Fail(resourcePath,
                    $"glyph {index} rectangle ({x}, {y}, {width}, {height}) exceeds the declared texture dimensions ({textureWidth} x {textureHeight})");
            }
        }
    }

    private static int ReadInt32(ReadOnlySpan<byte> data, int offset) =>
        BinaryPrimitives.ReadInt32LittleEndian(data.Slice(offset, sizeof(int)));

    private static ushort ReadUInt16(ReadOnlySpan<byte> data, int offset) =>
        BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset, sizeof(ushort)));

    private static void RequireSignature(
        string resourcePath,
        ReadOnlySpan<byte> data,
        int offset,
        string expected,
        string description)
    {
        var bytes = System.Text.Encoding.ASCII.GetBytes(expected);
        if (offset < 0 || offset > data.Length - bytes.Length ||
            !data.Slice(offset, bytes.Length).SequenceEqual(bytes))
        {
            Fail(resourcePath, $"{description} signature is not '{expected}'");
        }
    }

    private static void RequireRange(
        string resourcePath,
        int offset,
        int length,
        int dataLength,
        string description)
    {
        if (offset < 0 || length < 0 || offset > dataLength || length > dataLength - offset)
            Fail(resourcePath, $"{description} points outside the FDT payload");
    }

    private static bool RangesOverlap(long firstStart, long firstEnd, long secondStart, long secondEnd) =>
        firstStart < secondEnd && secondStart < firstEnd;

    private static void Fail(string resourcePath, string reason) =>
        throw new InvalidDataException($"Unsafe FFXIV FDT font resource '{resourcePath}': {reason}.");
}
