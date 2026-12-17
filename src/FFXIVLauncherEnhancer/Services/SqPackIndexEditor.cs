using System.Buffers.Binary;
using System.Security.Cryptography;
using System.IO;
using System.Text;

namespace FFXIVLauncherEnhancer.Services;

/// <summary>
/// In-place editor for an existing FFXIV SqPack INDEX or INDEX2 file.
/// It changes only an existing resource's DAT offset and refreshes the
/// affected segment and index-header SHA-1 digests.
/// </summary>
public sealed class SqPackIndexEditor
{
    private const int SqPackHeaderSize = 0x400;
    private const int IndexHeaderSize = 0x400;
    private const int IndexHeaderOffset = SqPackHeaderSize;
    private const int FileSegmentOffsetField = IndexHeaderOffset + 0x08;
    private const int FileSegmentSizeField = IndexHeaderOffset + 0x0C;
    private const int FileSegmentHashOffset = IndexHeaderOffset + 0x10;
    private const int DataFileCountField = IndexHeaderOffset + 0x50;
    private const int SynonymSegmentOffsetField = IndexHeaderOffset + 0x54;
    private const int SynonymSegmentSizeField = IndexHeaderOffset + 0x58;
    private const int SynonymSegmentHashOffset = IndexHeaderOffset + 0x5C;
    private const int SynonymEntrySize = 256;
    private const int EmptySegmentOffsetField = IndexHeaderOffset + 0x9C;
    private const int EmptySegmentSizeField = IndexHeaderOffset + 0xA0;
    private const int EmptySegmentHashOffset = IndexHeaderOffset + 0xA4;
    private const int FolderSegmentOffsetField = IndexHeaderOffset + 0xE4;
    private const int FolderSegmentSizeField = IndexHeaderOffset + 0xE8;
    private const int FolderSegmentHashOffset = IndexHeaderOffset + 0xEC;
    private const int IndexTypeField = IndexHeaderOffset + 0x12C;
    private const int HeaderDigestOffset = IndexHeaderOffset + IndexHeaderSize - 64;
    private const int DigestStorageLength = 64;
    private const uint SqPackIndexType = 2;

    private readonly byte[] _bytes;
    private readonly bool _isIndex2;
    private readonly int _fileSegmentOffset;
    private readonly int _fileSegmentSize;
    private readonly int _synonymSegmentOffset;
    private readonly int _synonymSegmentSize;
    private readonly int _emptySegmentOffset;
    private readonly int _emptySegmentSize;
    private readonly int _folderSegmentOffset;
    private readonly int _folderSegmentSize;

    private SqPackIndexEditor(byte[] bytes, bool isIndex2)
    {
        _bytes = bytes;
        _isIndex2 = isIndex2;
        ValidateSqPackHeader();

        _fileSegmentOffset = CheckedInt(ReadUInt32(FileSegmentOffsetField), "file segment offset");
        _fileSegmentSize = CheckedInt(ReadUInt32(FileSegmentSizeField), "file segment size");
        var entrySize = _isIndex2 ? 8 : 16;

        ValidateRange(_fileSegmentOffset, _fileSegmentSize, "file segment");
        if (_fileSegmentSize == 0 || _fileSegmentSize % entrySize != 0)
            throw new InvalidDataException("The SqPack index file segment has an invalid size.");

        VerifyDigest(_fileSegmentOffset, _fileSegmentSize, FileSegmentHashOffset, "file segment");
        _synonymSegmentOffset = CheckedInt(ReadUInt32(SynonymSegmentOffsetField), "synonym segment offset");
        _synonymSegmentSize = CheckedInt(ReadUInt32(SynonymSegmentSizeField), "synonym segment size");
        _emptySegmentOffset = CheckedInt(ReadUInt32(EmptySegmentOffsetField), "empty segment offset");
        _emptySegmentSize = CheckedInt(ReadUInt32(EmptySegmentSizeField), "empty segment size");
        _folderSegmentOffset = CheckedInt(ReadUInt32(FolderSegmentOffsetField), "folder segment offset");
        _folderSegmentSize = CheckedInt(ReadUInt32(FolderSegmentSizeField), "folder segment size");

        if (_emptySegmentSize > 0)
        {
            if (_emptySegmentOffset <= 0)
                throw new InvalidDataException("The SqPack empty segment has a size but no offset.");
            ValidateRange(_emptySegmentOffset, _emptySegmentSize, "empty segment");
        }
        if (_synonymSegmentSize > 0)
        {
            if (_synonymSegmentOffset <= 0 || _synonymSegmentSize % SynonymEntrySize != 0)
                throw new InvalidDataException("The SqPack synonym table has an invalid offset or size.");

            ValidateRange(_synonymSegmentOffset, _synonymSegmentSize, "synonym segment");
            VerifyDigest(_synonymSegmentOffset, _synonymSegmentSize, SynonymSegmentHashOffset, "synonym segment");
        }
        else if (_synonymSegmentOffset != 0)
        {
            throw new InvalidDataException("The SqPack synonym table has an offset but no entries.");
        }

        VerifyHeaderDigest();
        if (_isIndex2)
        {
            if (ReadUInt32(IndexTypeField) != 2)
                throw new InvalidDataException("The selected file is not an INDEX2 resource index.");
        }
        else
        {
            if (ReadUInt32(IndexTypeField) != 0)
                throw new InvalidDataException("The selected file is not an INDEX1 resource index.");

            var folderOffset = CheckedInt(ReadUInt32(FolderSegmentOffsetField), "folder segment offset");
            var folderSize = CheckedInt(ReadUInt32(FolderSegmentSizeField), "folder segment size");
            if (folderOffset <= 0 || folderSize <= 0 || folderSize % 16 != 0)
                throw new InvalidDataException("The INDEX1 folder table is missing or malformed.");

            ValidateRange(folderOffset, folderSize, "folder segment");
            VerifyDigest(folderOffset, folderSize, FolderSegmentHashOffset, "folder segment");
        }
    }

    public static SqPackIndexEditor Load(string path, bool isIndex2)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!File.Exists(path))
            throw new FileNotFoundException("The SqPack index file was not found.", path);

        var info = new FileInfo(path);
        if (info.Length < SqPackHeaderSize + IndexHeaderSize || info.Length > int.MaxValue)
            throw new InvalidDataException("The SqPack index file has an unsupported size.");

        return new SqPackIndexEditor(File.ReadAllBytes(path), isIndex2);
    }

    public static uint ComputePathHash(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var normalized = path.Replace('\\', '/').Trim('/');
        return ComputeCrc32(Encoding.UTF8.GetBytes(normalized.ToLowerInvariant()));
    }

    public static uint ComputeCrc32(ReadOnlySpan<byte> data)
    {
        uint crc = 0xFFFFFFFF;
        foreach (var value in data)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++)
                crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0u : 0xEDB88320u);
        }

        // FFXIV stores the uncomplemented CRC state used by HashGenerator.GetHash.
        return crc;
    }

    /// <summary>
    /// Returns the packed INDEX location value, including the DAT file ID in bits 1-3.
    /// </summary>
    public uint GetDataOffset(string internalPath)
    {
        var normalizedPath = NormalizeResourcePath(internalPath);
        var synonymOffsetField = FindSynonymOffsetField(normalizedPath);
        if (synonymOffsetField is int synonymPosition)
            return ReadUInt32(synonymPosition);

        if (TryFindPrimaryEntryOffsetField(normalizedPath, out var primaryPosition))
            return ReadUInt32(primaryPosition);

        throw new FileNotFoundException(
            $"The FFXIV {(_isIndex2 ? "INDEX2" : "INDEX1")} does not contain the font resource '{normalizedPath}'.");
    }

    /// <summary>
    /// Returns whether this index contains the path in either its primary segment
    /// or exact-path synonym table. A zero offset is still an existing entry.
    /// </summary>
    public bool TryGetDataOffset(string internalPath, out uint rawOffset)
    {
        var normalizedPath = NormalizeResourcePath(internalPath);
        var synonymOffsetField = FindSynonymOffsetField(normalizedPath);
        if (synonymOffsetField is int synonymPosition)
        {
            rawOffset = ReadUInt32(synonymPosition);
            return true;
        }

        if (TryFindPrimaryEntryOffsetField(normalizedPath, out var primaryPosition))
        {
            rawOffset = ReadUInt32(primaryPosition);
            return true;
        }

        rawOffset = 0;
        return false;
    }

    /// <summary>
    /// Creates a rebuilt INDEX/INDEX2 instance with a new non-colliding resource
    /// entry. Existing entries, synonym table, empty segment and SqPack header
    /// are preserved; file and folder segments are re-sorted and re-hashed.
    /// </summary>
    public SqPackIndexEditor WithAddedDataOffset(
        string internalPath,
        uint rawOffset,
        byte dataFileId)
    {
        if ((rawOffset & 0x0F) != 0 || rawOffset > 0x0FFFFFF0u)
            throw new ArgumentOutOfRangeException(
                nameof(rawOffset), "The SqPack resource offset must fit the 28-bit, 8-byte-aligned INDEX field.");
        if (dataFileId > 7)
            throw new ArgumentOutOfRangeException(nameof(dataFileId), "SqPack supports DAT file IDs from 0 through 7.");

        var normalizedPath = NormalizeResourcePath(internalPath);
        if (TryGetDataOffset(normalizedPath, out _))
            throw new InvalidOperationException($"The SqPack index already contains '{normalizedPath}'.");

        var packedOffset = rawOffset | ((uint)dataFileId << 1);
        var rebuilt = RebuildWithAddedEntry(normalizedPath, packedOffset);
        return new SqPackIndexEditor(rebuilt, _isIndex2);
    }

    /// <summary>
    /// Gets the DAT file ID encoded in bits 1-3 of an INDEX location value.
    /// DAT IDs 0-7 map to the corresponding .dat0-.dat7 file.
    /// </summary>
    public byte GetDataFileId(string internalPath)
    {
        var raw = GetDataOffset(internalPath);
        return (byte)((raw & 0x0Eu) >> 1);
    }

    /// <summary>
    /// Gets the byte offset encoded by an INDEX location value.
    /// The low four bits are flags / DAT ID and are not part of the offset.
    /// </summary>
    public long GetDataByteOffset(string internalPath)
    {
        var raw = GetDataOffset(internalPath);
        return checked((long)(raw & 0xFFFFFFF0u) * 8L);
    }

    /// <summary>
    /// Returns the count of data files declared by this index header.
    /// This is the highest DAT ID plus one, not the number of files currently present on disk.
    /// </summary>
    public uint GetDataFileCount() => ReadUInt32(DataFileCountField);

    /// <summary>
    /// Updates the data-file count in this index and refreshes its header digest.
    /// </summary>
    public void SetDataFileCount(uint count)
    {
        if (count is < 1 or > 8)
            throw new ArgumentOutOfRangeException(nameof(count), "SqPack data-file count must be between 1 and 8.");
        WriteUInt32(DataFileCountField, count);
        RefreshHeaderDigest();
    }

    public bool HasSynonymEntry(string internalPath)
    {
        var normalizedPath = NormalizeResourcePath(internalPath);
        return FindSynonymOffsetField(normalizedPath) is not null;
    }

    /// <param name="updatePrimaryEntry">
    /// True when the matching resource also needs the primary entry updated in this index.
    /// This value is determined from the synonym state of the paired INDEX/INDEX2 file.
    /// </param>
    public void SetDataOffset(string internalPath, uint rawOffset, bool updatePrimaryEntry) =>
        SetDataOffset(internalPath, rawOffset, dataFileId: 0, updatePrimaryEntry);

    /// <summary>
    /// Updates a resource's packed INDEX location while selecting its target DAT file.
    /// rawOffset is the offset component in 8-byte units with its low four bits clear.
    /// </summary>
    public void SetDataOffset(
        string internalPath,
        uint rawOffset,
        byte dataFileId,
        bool updatePrimaryEntry)
    {
        if ((rawOffset & 0x0F) != 0 || rawOffset > 0x0FFFFFF0u)
            throw new ArgumentOutOfRangeException(
                nameof(rawOffset), "The SqPack resource offset must fit the 28-bit, 8-byte-aligned INDEX field.");
        if (dataFileId > 7)
            throw new ArgumentOutOfRangeException(
                nameof(dataFileId), "SqPack supports DAT file IDs from 0 through 7.");

        // Bits 1-3 identify the data file; bit 0 remains reserved.
        var packedOffset = rawOffset | ((uint)dataFileId << 1);
        var normalizedPath = NormalizeResourcePath(internalPath);
        var synonymOffsetField = FindSynonymOffsetField(normalizedPath);
        var updatedFileSegment = false;
        var updatedSynonymSegment = false;

        if (synonymOffsetField is int synonymPosition)
        {
            WriteUInt32(synonymPosition, packedOffset);
            updatedSynonymSegment = true;
        }

        // A synonym in the paired index requires updating this index's primary
        // entry as well. When only this index has a synonym, that primary entry
        // belongs to the colliding path and must be left untouched.
        if (updatePrimaryEntry || synonymOffsetField is null)
        {
            var primaryPosition = FindPrimaryEntryOffsetField(normalizedPath);
            WriteUInt32(primaryPosition, packedOffset);
            updatedFileSegment = true;
        }

        if (updatedFileSegment)
            RefreshFileSegmentDigest();
        if (updatedSynonymSegment)
            RefreshSynonymSegmentDigest();

        RefreshHeaderDigest();
    }

    public byte[] ToArray() => (byte[])_bytes.Clone();

    private int FindPrimaryEntryOffsetField(string normalizedPath)
    {
        if (TryFindPrimaryEntryOffsetField(normalizedPath, out var position))
            return position;

        throw new FileNotFoundException(
            $"The FFXIV {(_isIndex2 ? "INDEX2" : "INDEX1")} does not contain the font resource '{normalizedPath}'.");
    }

    private bool TryFindPrimaryEntryOffsetField(string normalizedPath, out int position)
    {
        if (_isIndex2)
            return TryFindIndex2Entry(normalizedPath, out position);

        return TryFindIndex1Entry(normalizedPath, out position);
    }

    private int? FindSynonymOffsetField(string normalizedPath)
    {
        if (_synonymSegmentSize == 0)
            return null;

        int? match = null;
        for (var cursor = _synonymSegmentOffset;
             cursor < _synonymSegmentOffset + _synonymSegmentSize;
             cursor += SynonymEntrySize)
        {
            var fileHash = ReadUInt32(cursor);
            var folderHash = ReadUInt32(cursor + 4);
            if (fileHash == uint.MaxValue && folderHash == uint.MaxValue)
                continue;

            var storedPath = ReadNullTerminatedUtf8(cursor + 16, SynonymEntrySize - 16);
            if (storedPath.Length == 0)
                continue;

            var normalizedStoredPath = storedPath.Replace('\\', '/').Trim('/').ToLowerInvariant();
            if (!string.Equals(normalizedStoredPath, normalizedPath, StringComparison.Ordinal))
                continue;

            if (match is not null)
                throw new InvalidDataException($"The SqPack synonym table contains duplicate entries for '{normalizedPath}'.");

            match = cursor + 8;
        }

        return match;
    }

    private string ReadNullTerminatedUtf8(int offset, int maximumLength)
    {
        var span = _bytes.AsSpan(offset, maximumLength);
        var terminator = span.IndexOf((byte)0);
        if (terminator < 0)
            throw new InvalidDataException("The SqPack synonym table contains an unterminated path.");

        return Encoding.UTF8.GetString(span[..terminator]);
    }

    private bool TryFindIndex1Entry(string normalizedPath, out int position)
    {
        var slash = normalizedPath.LastIndexOf('/');
        if (slash <= 0 || slash == normalizedPath.Length - 1)
            throw new InvalidDataException($"The SqPack resource path is invalid: '{normalizedPath}'.");

        var folderHash = ComputePathHash(normalizedPath[..slash]);
        var fileHash = ComputePathHash(normalizedPath[(slash + 1)..]);
        var folderOffset = _folderSegmentOffset;
        var folderSize = _folderSegmentSize;
        var matches = new List<int>();

        for (var cursor = folderOffset; cursor < folderOffset + folderSize; cursor += 16)
        {
            if (ReadUInt32(cursor) != folderHash)
                continue;

            var entriesOffset = CheckedInt(ReadUInt32(cursor + 4), "folder entry offset");
            var entriesSize = CheckedInt(ReadUInt32(cursor + 8), "folder entry size");
            if (entriesSize == 0 || entriesSize % 16 != 0)
                throw new InvalidDataException($"The INDEX1 folder table for '{normalizedPath}' is malformed.");

            if (entriesOffset < _fileSegmentOffset ||
                (long)entriesOffset + entriesSize > (long)_fileSegmentOffset + _fileSegmentSize)
            {
                throw new InvalidDataException(
                    $"The INDEX1 file entries for '{normalizedPath}' point outside the file segment.");
            }

            for (var entry = entriesOffset; entry < entriesOffset + entriesSize; entry += 16)
            {
                if (ReadUInt32(entry) == fileHash)
                    matches.Add(entry + 8);
            }
        }

        if (matches.Count > 1)
            throw new InvalidDataException($"The FFXIV INDEX1 contains an ambiguous hash collision for '{normalizedPath}'.");

        position = matches.Count == 1 ? matches[0] : -1;
        return matches.Count == 1;
    }

    private bool TryFindIndex2Entry(string normalizedPath, out int position)
    {
        var pathHash = ComputePathHash(normalizedPath);
        var matches = new List<int>();

        for (var entry = _fileSegmentOffset; entry < _fileSegmentOffset + _fileSegmentSize; entry += 8)
        {
            if (ReadUInt32(entry) == pathHash)
                matches.Add(entry + 4);
        }

        if (matches.Count > 1)
            throw new InvalidDataException($"The FFXIV INDEX2 contains an ambiguous hash collision for '{normalizedPath}'.");

        position = matches.Count == 1 ? matches[0] : -1;
        return matches.Count == 1;
    }

    private byte[] RebuildWithAddedEntry(string normalizedPath, uint packedOffset)
    {
        var slash = normalizedPath.LastIndexOf('/');
        var folderHash = ComputePathHash(normalizedPath[..slash]);
        var fileHash = ComputePathHash(normalizedPath[(slash + 1)..]);
        var pathHash = ComputePathHash(normalizedPath);

        var originalFileSegment = _bytes.AsSpan(_fileSegmentOffset, _fileSegmentSize);
        byte[] fileSegment;
        byte[] folderSegment;

        if (_isIndex2)
        {
            var entries = new List<(uint Hash, byte[] Bytes)>();
            for (var cursor = 0; cursor < originalFileSegment.Length; cursor += 8)
            {
                var entry = originalFileSegment.Slice(cursor, 8).ToArray();
                entries.Add((BinaryPrimitives.ReadUInt32LittleEndian(entry), entry));
            }

            if (entries.Any(x => x.Hash == pathHash))
                throw new InvalidDataException(
                    $"Cannot add '{normalizedPath}' because its INDEX2 hash collides with an existing resource.");

            var added = new byte[8];
            BinaryPrimitives.WriteUInt32LittleEndian(added, pathHash);
            BinaryPrimitives.WriteUInt32LittleEndian(added.AsSpan(4), packedOffset);
            entries.Add((pathHash, added));

            using var fileStream = new MemoryStream(entries.Count * 8);
            foreach (var entry in entries.OrderBy(x => x.Hash))
                fileStream.Write(entry.Bytes);
            fileSegment = fileStream.ToArray();
            folderSegment = [];
        }
        else
        {
            var entries = new List<(uint FolderHash, uint FileHash, byte[] Bytes)>();
            for (var cursor = 0; cursor < originalFileSegment.Length; cursor += 16)
            {
                var entry = originalFileSegment.Slice(cursor, 16).ToArray();
                entries.Add((
                    BinaryPrimitives.ReadUInt32LittleEndian(entry.AsSpan(4)),
                    BinaryPrimitives.ReadUInt32LittleEndian(entry),
                    entry));
            }

            if (entries.Any(x => x.FolderHash == folderHash && x.FileHash == fileHash))
                throw new InvalidDataException(
                    $"Cannot add '{normalizedPath}' because its INDEX1 folder/file hash collides with an existing resource.");

            var added = new byte[16];
            BinaryPrimitives.WriteUInt32LittleEndian(added, fileHash);
            BinaryPrimitives.WriteUInt32LittleEndian(added.AsSpan(4), folderHash);
            BinaryPrimitives.WriteUInt32LittleEndian(added.AsSpan(8), packedOffset);
            entries.Add((folderHash, fileHash, added));

            var ordered = entries
                .OrderBy(x => x.FolderHash)
                .ThenBy(x => x.FileHash)
                .ToArray();

            using var fileStream = new MemoryStream(ordered.Length * 16);
            foreach (var entry in ordered)
                fileStream.Write(entry.Bytes);
            fileSegment = fileStream.ToArray();

            var folderRows = new List<byte[]>();
            var absoluteEntryOffset = SqPackHeaderSize + IndexHeaderSize;
            foreach (var group in ordered.GroupBy(x => x.FolderHash).OrderBy(x => x.Key))
            {
                var folderEntry = new byte[16];
                BinaryPrimitives.WriteUInt32LittleEndian(folderEntry, group.Key);
                BinaryPrimitives.WriteUInt32LittleEndian(folderEntry.AsSpan(4), checked((uint)absoluteEntryOffset));
                var groupSize = checked(group.Count() * 16);
                BinaryPrimitives.WriteUInt32LittleEndian(folderEntry.AsSpan(8), checked((uint)groupSize));
                folderRows.Add(folderEntry);
                absoluteEntryOffset += groupSize;
            }

            folderSegment = new byte[folderRows.Count * 16];
            for (var index = 0; index < folderRows.Count; index++)
                folderRows[index].CopyTo(folderSegment, index * 16);
        }

        var synonymSegment = _synonymSegmentSize == 0
            ? Array.Empty<byte>()
            : _bytes.AsSpan(_synonymSegmentOffset, _synonymSegmentSize).ToArray();
        var emptySegment = _emptySegmentSize == 0
            ? Array.Empty<byte>()
            : _bytes.AsSpan(_emptySegmentOffset, _emptySegmentSize).ToArray();

        var newFileOffset = SqPackHeaderSize + IndexHeaderSize;
        var newSynonymOffset = newFileOffset + fileSegment.Length;
        var newEmptyOffset = newSynonymOffset + synonymSegment.Length;
        var newFolderOffset = newEmptyOffset + emptySegment.Length;
        var totalLength = newFolderOffset + folderSegment.Length;
        var rebuilt = new byte[totalLength];

        _bytes.AsSpan(0, SqPackHeaderSize + IndexHeaderSize).CopyTo(rebuilt);
        fileSegment.CopyTo(rebuilt, newFileOffset);
        synonymSegment.CopyTo(rebuilt, newSynonymOffset);
        emptySegment.CopyTo(rebuilt, newEmptyOffset);
        folderSegment.CopyTo(rebuilt, newFolderOffset);

        WriteUInt32(rebuilt, FileSegmentOffsetField, checked((uint)newFileOffset));
        WriteUInt32(rebuilt, FileSegmentSizeField, checked((uint)fileSegment.Length));
        WriteDigest(rebuilt, FileSegmentHashOffset, SHA1.HashData(fileSegment));

        WriteUInt32(rebuilt, SynonymSegmentOffsetField,
            synonymSegment.Length == 0 ? 0u : checked((uint)newSynonymOffset));
        WriteUInt32(rebuilt, SynonymSegmentSizeField, checked((uint)synonymSegment.Length));
        WriteDigest(rebuilt, SynonymSegmentHashOffset, SHA1.HashData(synonymSegment));

        WriteUInt32(rebuilt, EmptySegmentOffsetField,
            emptySegment.Length == 0 ? 0u : checked((uint)newEmptyOffset));
        WriteUInt32(rebuilt, EmptySegmentSizeField, checked((uint)emptySegment.Length));
        WriteDigest(rebuilt, EmptySegmentHashOffset, SHA1.HashData(emptySegment));

        WriteUInt32(rebuilt, FolderSegmentOffsetField,
            folderSegment.Length == 0 ? 0u : checked((uint)newFolderOffset));
        WriteUInt32(rebuilt, FolderSegmentSizeField, checked((uint)folderSegment.Length));
        WriteDigest(rebuilt, FolderSegmentHashOffset, SHA1.HashData(folderSegment));

        var headerDigest = SHA1.HashData(
            rebuilt.AsSpan(IndexHeaderOffset, IndexHeaderSize - DigestStorageLength));
        WriteDigest(rebuilt, HeaderDigestOffset, headerDigest);
        return rebuilt;
    }

    private static void WriteUInt32(byte[] target, int offset, uint value) =>
        BinaryPrimitives.WriteUInt32LittleEndian(target.AsSpan(offset, sizeof(uint)), value);

    private static void WriteDigest(byte[] target, int offset, ReadOnlySpan<byte> digest)
    {
        target.AsSpan(offset, DigestStorageLength).Clear();
        digest.CopyTo(target.AsSpan(offset, digest.Length));
    }

    private static int RequireUniqueEntry(IReadOnlyCollection<int> matches, string path, string indexName)
    {
        return matches.Count switch
        {
            1 => matches.First(),
            0 => throw new FileNotFoundException(
                $"The FFXIV {indexName} does not contain the font resource '{path}'."),
            _ => throw new InvalidDataException(
                $"The FFXIV {indexName} contains an ambiguous hash collision for '{path}'.")
        };
    }

    private static string NormalizeResourcePath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var normalized = path.Replace('\\', '/').Trim('/');
        if (normalized.Contains("..", StringComparison.Ordinal) ||
            normalized.StartsWith("/", StringComparison.Ordinal) ||
            !normalized.StartsWith("common/font/", StringComparison.OrdinalIgnoreCase) ||
            normalized.Any(char.IsControl))
        {
            throw new InvalidDataException(
                $"Only safe common/font resources can be written by this font writer: '{path}'.");
        }

        return normalized.ToLowerInvariant();
    }

    private void ValidateSqPackHeader()
    {
        if (_bytes.Length < SqPackHeaderSize + IndexHeaderSize ||
            !_bytes.AsSpan(0, 6).SequenceEqual("SqPack"u8))
        {
            throw new InvalidDataException("The selected file is not a valid SqPack index.");
        }

        if (ReadUInt32(0x0C) != SqPackHeaderSize ||
            ReadUInt32(0x14) != SqPackIndexType ||
            ReadUInt32(IndexHeaderOffset) != IndexHeaderSize)
        {
            throw new InvalidDataException("The SqPack index header version or type is unsupported.");
        }
    }

    private void VerifyHeaderDigest()
    {
        var actual = SHA1.HashData(_bytes.AsSpan(IndexHeaderOffset, IndexHeaderSize - DigestStorageLength));
        VerifyStoredDigest(actual, HeaderDigestOffset, "index header");
    }

    private void VerifyDigest(int segmentOffset, int segmentSize, int digestOffset, string name)
    {
        var actual = SHA1.HashData(_bytes.AsSpan(segmentOffset, segmentSize));
        VerifyStoredDigest(actual, digestOffset, name);
    }

    private void VerifyStoredDigest(ReadOnlySpan<byte> actual, int storedOffset, string name)
    {
        var stored = _bytes.AsSpan(storedOffset, DigestStorageLength);
        var isZero = stored.IndexOfAnyExcept((byte)0) < 0;
        if (isZero)
            return;

        if (!CryptographicOperations.FixedTimeEquals(actual, stored[..actual.Length]))
            throw new InvalidDataException($"The SqPack {name} SHA-1 digest is invalid.");
    }

    private void RefreshFileSegmentDigest()
    {
        var digest = SHA1.HashData(_bytes.AsSpan(_fileSegmentOffset, _fileSegmentSize));
        WriteDigest(FileSegmentHashOffset, digest);
    }

    private void RefreshSynonymSegmentDigest()
    {
        if (_synonymSegmentSize == 0)
            throw new InvalidOperationException("The SqPack synonym table is empty.");

        var digest = SHA1.HashData(_bytes.AsSpan(_synonymSegmentOffset, _synonymSegmentSize));
        WriteDigest(SynonymSegmentHashOffset, digest);
    }

    private void RefreshHeaderDigest()
    {
        var digest = SHA1.HashData(_bytes.AsSpan(IndexHeaderOffset, IndexHeaderSize - DigestStorageLength));
        WriteDigest(HeaderDigestOffset, digest);
    }

    private void WriteDigest(int offset, ReadOnlySpan<byte> digest)
    {
        _bytes.AsSpan(offset, DigestStorageLength).Clear();
        digest.CopyTo(_bytes.AsSpan(offset, digest.Length));
    }

    private uint ReadUInt32(int offset)
    {
        if (offset < 0 || offset > _bytes.Length - sizeof(uint))
            throw new InvalidDataException("The SqPack index contains an out-of-range field.");
        return BinaryPrimitives.ReadUInt32LittleEndian(_bytes.AsSpan(offset, sizeof(uint)));
    }

    private void WriteUInt32(int offset, uint value)
    {
        if (offset < 0 || offset > _bytes.Length - sizeof(uint))
            throw new InvalidDataException("The SqPack index contains an out-of-range entry.");
        BinaryPrimitives.WriteUInt32LittleEndian(_bytes.AsSpan(offset, sizeof(uint)), value);
    }

    private static int CheckedInt(uint value, string description)
    {
        if (value > int.MaxValue)
            throw new InvalidDataException($"The SqPack {description} is too large.");
        return (int)value;
    }

    private void ValidateRange(int offset, int size, string description)
    {
        if (offset < 0 || size < 0 || (long)offset + size > _bytes.Length)
            throw new InvalidDataException($"The SqPack {description} is outside the index file.");
    }
}
