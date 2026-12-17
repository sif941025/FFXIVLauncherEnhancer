using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FFXIVLauncherEnhancer.Services;

/// <summary>
/// A font-table reference that targets a texture file the corresponding FFXIV
/// font family does not load.
/// </summary>
public sealed record FontTextureCompatibilityIssue(
    string ResourcePath,
    string FontType,
    int SupportedTextureFileCount,
    int HighestReferencedTextureFileIndex,
    int GlyphCountOutOfRange);

/// <summary>
/// Inspects post-decompression FFXIV FDT glyph texture references. This is
/// deliberately not an SQPack decoder: callers must obtain raw FDT bytes from
/// TexTools' Dat.ReadSqPackFile API before calling this class.
/// </summary>
public static class FdtTextureCompatibilityValidator
{
    private const int FdtHeaderSize = 0x20;
    private const int FontTableHeaderSize = 0x20;
    private const int KerningHeaderSize = 0x10;
    private const int GlyphEntrySize = 0x10;
    private const int KerningEntrySize = 0x10;
    private const int MaximumTextureDimension = 4096;
    private const int MaximumGlyphCount = 65535;
    private const int MaximumKerningCount = 65535;

    /// <summary>
    /// Returns an issue when a visible glyph references a texture page outside
    /// the page count loaded by the matching FFXIV font family.
    /// </summary>
    public static FontTextureCompatibilityIssue? Inspect(
        string resourcePath,
        ReadOnlySpan<byte> decompressedFdt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(resourcePath);

        var fontType = GetFontType(resourcePath);
        if (fontType is null)
            return null;

        var layout = ReadLayout(resourcePath, decompressedFdt);
        var outOfRangeGlyphCount = 0;
        var highestOutOfRangePage = -1;

        for (var index = 0; index < layout.GlyphCount; index++)
        {
            var offset = checked(layout.GlyphTableOffset + (index * GlyphEntrySize));
            var textureIndex = ReadUInt16(decompressedFdt, offset + 0x06);
            var width = decompressedFdt[offset + 0x0C];
            var height = decompressedFdt[offset + 0x0D];

            // Empty glyphs (for example whitespace) do not sample a texture.
            if (width == 0 || height == 0)
                continue;

            // This matches the FFXIV glyph layout: each texture file contains
            // four channel planes, so TextureIndex / 4 gives the TEX file index.
            var textureFileIndex = textureIndex / 4;
            if (textureFileIndex < fontType.Value.TextureFileCount)
                continue;

            outOfRangeGlyphCount++;
            highestOutOfRangePage = Math.Max(highestOutOfRangePage, textureFileIndex);
        }

        return outOfRangeGlyphCount == 0
            ? null
            : new FontTextureCompatibilityIssue(
                resourcePath,
                fontType.Value.Name,
                fontType.Value.TextureFileCount,
                highestOutOfRangePage,
                outOfRangeGlyphCount);
    }

    public static string FormatIssues(IReadOnlyList<FontTextureCompatibilityIssue> issues)
    {
        ArgumentNullException.ThrowIfNull(issues);
        if (issues.Count == 0)
            return string.Empty;

        var details = string.Join(
            Environment.NewLine,
            issues.Select(issue =>
                $"- {issue.ResourcePath}: {issue.GlyphCountOutOfRange:N0} visible glyph(s) reference texture file {issue.HighestReferencedTextureFileIndex + 1}, but the FFXIV {issue.FontType} font loads only {issue.SupportedTextureFileCount} texture file(s)."));

        return
            "This font package is incompatible with the texture-page limits used by FFXIV. " +
            "The operation was stopped before any game DAT/INDEX transaction was started." +
            Environment.NewLine + Environment.NewLine +
            details +
            Environment.NewLine + Environment.NewLine +
            "The font atlas must be rebuilt and the FDT glyph texture indexes remapped. " +
            "Do not simply remove the extra TEX files, because the FDT glyphs would still reference those pages. " +
            "Use Restore Default Fonts to return to the original game fonts.";
    }

    private static (string Name, int TextureFileCount)? GetFontType(string resourcePath)
    {
        var normalized = resourcePath.Replace('\\', '/').TrimStart('/');
        if (!normalized.StartsWith("common/font/", StringComparison.OrdinalIgnoreCase) ||
            !Path.GetExtension(normalized).Equals(".fdt", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var fileName = Path.GetFileName(normalized);
        if (fileName.EndsWith("_lobby.fdt", StringComparison.OrdinalIgnoreCase))
            return ("Lobby", 6);

        if (fileName.StartsWith("chnaxis_", StringComparison.OrdinalIgnoreCase))
            return ("Chinese", 20);

        if (fileName.StartsWith("krnaxis_", StringComparison.OrdinalIgnoreCase))
            return ("Korean", 9);

        if (fileName.StartsWith("tcaxis_", StringComparison.OrdinalIgnoreCase))
            return ("Traditional Chinese", 20);

        // The standard FFXIV font atlas loads font1.tex through font7.tex.
        return ("standard", 7);
    }

    private static (int GlyphTableOffset, int GlyphCount) ReadLayout(
        string resourcePath,
        ReadOnlySpan<byte> data)
    {
        if (data.Length < FdtHeaderSize)
            throw InvalidFdt(resourcePath, "the decompressed FDT is shorter than its 0x20-byte header");

        if (!data[..8].SequenceEqual("fcsv0100"u8))
            throw InvalidFdt(resourcePath, "the decompressed FDT signature is not 'fcsv0100'");

        var fontHeaderOffset = ReadInt32(data, 0x08);
        var kerningHeaderOffset = ReadInt32(data, 0x0C);

        // The canonical FFXIV FDT layout starts the font-table header at 0x20.
        if (fontHeaderOffset != FdtHeaderSize)
            throw InvalidFdt(resourcePath, $"font-table header offset is {fontHeaderOffset}, expected {FdtHeaderSize}");

        EnsureRange(resourcePath, fontHeaderOffset, FontTableHeaderSize, data.Length, "font-table header");
        if (!data.Slice(fontHeaderOffset, 4).SequenceEqual("fthd"u8))
            throw InvalidFdt(resourcePath, "font-table header signature is not 'fthd'");

        var glyphCountValue = ReadUInt32(data, fontHeaderOffset + 0x04);
        var fontKerningCount = ReadUInt32(data, fontHeaderOffset + 0x08);
        var textureWidth = ReadUInt16(data, fontHeaderOffset + 0x10);
        var textureHeight = ReadUInt16(data, fontHeaderOffset + 0x12);

        if (glyphCountValue > MaximumGlyphCount)
            throw InvalidFdt(resourcePath, $"glyph count {glyphCountValue} exceeds the FFXIV limit of {MaximumGlyphCount}");
        if (fontKerningCount > MaximumKerningCount)
            throw InvalidFdt(resourcePath, $"kerning count {fontKerningCount} exceeds the FFXIV limit of {MaximumKerningCount}");
        if (textureWidth == 0 || textureHeight == 0 ||
            textureWidth > MaximumTextureDimension || textureHeight > MaximumTextureDimension)
        {
            throw InvalidFdt(resourcePath, $"texture dimensions {textureWidth}x{textureHeight} are outside the supported range");
        }

        var glyphCount = checked((int)glyphCountValue);
        var glyphTableOffset = checked(fontHeaderOffset + FontTableHeaderSize);
        var glyphTableEnd = checked((long)glyphTableOffset + ((long)glyphCount * GlyphEntrySize));
        if (glyphTableEnd > data.Length)
            throw InvalidFdt(resourcePath, "glyph table extends beyond the decompressed FDT payload");

        if (kerningHeaderOffset < glyphTableEnd)
            throw InvalidFdt(resourcePath, "kerning-table header overlaps the glyph table");

        EnsureRange(resourcePath, kerningHeaderOffset, KerningHeaderSize, data.Length, "kerning-table header");
        if (!data.Slice(kerningHeaderOffset, 4).SequenceEqual("knhd"u8))
            throw InvalidFdt(resourcePath, "kerning-table header signature is not 'knhd'");

        var tableKerningCount = ReadUInt32(data, kerningHeaderOffset + 0x04);
        if (tableKerningCount > MaximumKerningCount)
            throw InvalidFdt(resourcePath, $"kerning-table count {tableKerningCount} exceeds the FFXIV limit of {MaximumKerningCount}");

        // Match the upstream FFXIV font readers: use the smaller of the two
        // independently stored kerning counts.
        var effectiveKerningCount = Math.Min(fontKerningCount, tableKerningCount);
        var kerningTableEnd = checked((long)kerningHeaderOffset + KerningHeaderSize +
                                      ((long)effectiveKerningCount * KerningEntrySize));
        if (kerningTableEnd > data.Length)
            throw InvalidFdt(resourcePath, "kerning table extends beyond the decompressed FDT payload");

        return (glyphTableOffset, glyphCount);
    }

    private static int ReadInt32(ReadOnlySpan<byte> data, int offset) =>
        BinaryPrimitives.ReadInt32LittleEndian(data.Slice(offset, sizeof(int)));

    private static uint ReadUInt32(ReadOnlySpan<byte> data, int offset) =>
        BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(offset, sizeof(uint)));

    private static ushort ReadUInt16(ReadOnlySpan<byte> data, int offset) =>
        BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset, sizeof(ushort)));

    private static void EnsureRange(
        string resourcePath,
        int offset,
        int length,
        int dataLength,
        string description)
    {
        if (offset < 0 || length < 0 || offset > dataLength || length > dataLength - offset)
            throw InvalidFdt(resourcePath, $"{description} points outside the decompressed FDT payload");
    }

    private static InvalidDataException InvalidFdt(string resourcePath, string reason) =>
        new($"Invalid decompressed FFXIV FDT resource '{resourcePath}': {reason}.");
}
