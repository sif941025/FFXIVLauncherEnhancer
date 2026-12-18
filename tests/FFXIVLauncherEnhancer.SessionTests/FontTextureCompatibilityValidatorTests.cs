using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;
using FFXIVLauncherEnhancer.Services;

public static class FontTextureCompatibilityValidatorTests
{
    public static int Run()
    {
        var failures = 0;

        Check("standard font accepts its seventh texture file",
            FdtTextureCompatibilityValidator.Inspect(
                "common/font/axis_96.fdt",
                CreateFdt(6)) is null);

        var standardOverflow = FdtTextureCompatibilityValidator.Inspect(
            "common/font/axis_96.fdt",
            CreateFdt(7));
        Check("standard font rejects an eighth texture-file reference",
            standardOverflow is
            {
                FontType: "standard",
                SupportedTextureFileCount: 7,
                HighestReferencedTextureFileIndex: 7,
                GlyphCountOutOfRange: 1
            });

        Check("lobby font accepts its sixth texture file",
            FdtTextureCompatibilityValidator.Inspect(
                "common/font/axis_96_lobby.fdt",
                CreateFdt(5)) is null);

        var lobbyOverflow = FdtTextureCompatibilityValidator.Inspect(
            "common/font/axis_96_lobby.fdt",
            CreateFdt(6));
        Check("lobby font rejects a seventh texture-file reference",
            lobbyOverflow is
            {
                FontType: "Lobby",
                SupportedTextureFileCount: 6,
                HighestReferencedTextureFileIndex: 6,
                GlyphCountOutOfRange: 1
            });

        Check("Chinese font accepts texture file 8",
            FdtTextureCompatibilityValidator.Inspect(
                "common/font/chnaxis_120.fdt",
                CreateFdt(7)) is null);

        var chineseOverflow = FdtTextureCompatibilityValidator.Inspect(
            "common/font/chnaxis_120.fdt",
            CreateFdt(20));
        Check("Chinese font rejects texture file 21",
            chineseOverflow is
            {
                FontType: "Chinese",
                SupportedTextureFileCount: 20,
                HighestReferencedTextureFileIndex: 20,
                GlyphCountOutOfRange: 1
            });

        Check("Korean font accepts texture file 9",
            FdtTextureCompatibilityValidator.Inspect(
                "common/font/krnaxis_120.fdt",
                CreateFdt(8)) is null);

        var koreanOverflow = FdtTextureCompatibilityValidator.Inspect(
            "common/font/krnaxis_120.fdt",
            CreateFdt(9));
        Check("Korean font rejects texture file 10",
            koreanOverflow is
            {
                FontType: "Korean",
                SupportedTextureFileCount: 9,
                HighestReferencedTextureFileIndex: 9,
                GlyphCountOutOfRange: 1
            });

        Check("Traditional Chinese font accepts texture file 20",
            FdtTextureCompatibilityValidator.Inspect(
                "common/font/tcaxis_120.fdt",
                CreateFdt(19)) is null);

        var malformedRejected = false;
        try
        {
            var malformed = CreateFdt(0);
            malformed[0] = (byte)'X';
            _ = FdtTextureCompatibilityValidator.Inspect("common/font/axis_96.fdt", malformed);
        }
        catch (InvalidDataException)
        {
            malformedRejected = true;
        }

        Check("malformed decompressed FDT headers are rejected safely", malformedRejected);

        Console.WriteLine();
        Console.WriteLine($"{10 - failures}/10 font texture compatibility tests passed.");
        return failures;

        void Check(string name, bool passed)
        {
            Console.WriteLine($"{(passed ? "PASS" : "FAIL")}  {name}");
            if (!passed)
                failures++;
        }
    }

    private static byte[] CreateFdt(params ushort[] textureFileIndexes)
    {
        const int fontHeaderOffset = 0x20;
        const int fontTableHeaderSize = 0x20;
        const int glyphEntrySize = 0x10;
        const int kerningHeaderSize = 0x10;

        var kerningHeaderOffset = fontHeaderOffset + fontTableHeaderSize +
                                 (textureFileIndexes.Length * glyphEntrySize);
        var data = new byte[kerningHeaderOffset + kerningHeaderSize];

        Encoding.ASCII.GetBytes("fcsv0100").CopyTo(data, 0);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(0x08, 4), fontHeaderOffset);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(0x0C, 4), kerningHeaderOffset);

        Encoding.ASCII.GetBytes("fthd").CopyTo(data, fontHeaderOffset);
        BinaryPrimitives.WriteUInt32LittleEndian(
            data.AsSpan(fontHeaderOffset + 0x04, 4),
            (uint)textureFileIndexes.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(fontHeaderOffset + 0x08, 4), 0);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(fontHeaderOffset + 0x10, 2), 4096);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(fontHeaderOffset + 0x12, 2), 4096);
        BinaryPrimitives.WriteInt32LittleEndian(
            data.AsSpan(fontHeaderOffset + 0x14, 4),
            BitConverter.SingleToInt32Bits(12.0f));
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(fontHeaderOffset + 0x18, 4), 16);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(fontHeaderOffset + 0x1C, 4), 12);

        for (var index = 0; index < textureFileIndexes.Length; index++)
        {
            var entryOffset = fontHeaderOffset + fontTableHeaderSize + (index * glyphEntrySize);
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(entryOffset, 4), 0x41 + index);
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(entryOffset + 0x04, 2), (ushort)(0x41 + index));
            BinaryPrimitives.WriteUInt16LittleEndian(
                data.AsSpan(entryOffset + 0x06, 2),
                checked((ushort)(textureFileIndexes[index] * 4)));
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(entryOffset + 0x08, 2), 0);
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(entryOffset + 0x0A, 2), 0);
            data[entryOffset + 0x0C] = 1;
            data[entryOffset + 0x0D] = 1;
        }

        Encoding.ASCII.GetBytes("knhd").CopyTo(data, kerningHeaderOffset);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(kerningHeaderOffset + 0x04, 4), 0);
        return data;
    }
}
