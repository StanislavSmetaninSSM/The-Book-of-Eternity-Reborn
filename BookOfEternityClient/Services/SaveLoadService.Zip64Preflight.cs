using System.Buffers.Binary;

namespace BookOfEternityClient.Services;

public partial class SaveLoadService
{
    private const uint Zip64EndRecordSignature = 0x06064b50;
    private const uint Zip64LocatorSignature = 0x07064b50;
    private const int Zip64LocatorLength = 20;
    private const int Zip64RecordMinimumLength = 56;
    private const int Zip64RecordSizePrefix = 12;

    private readonly record struct ArchiveCentralDirectory(
        long EntryCount, long Size, long Offset, long EndRecordOffset);

    /// <summary>
    /// Resolves a structurally supported single-disk classic or ZIP64
    /// end-record envelope without allocating an entry-count-sized buffer.
    /// This is byte framing, not archive member semantic validation.
    /// </summary>
    private static ArchiveCentralDirectory ReadCentralDirectoryEnvelope(
        Stream archiveStream, ReadOnlySpan<byte> classicRecord,
        ReadOnlySpan<byte> precedingTail, long classicOffset)
    {
        var disk = BinaryPrimitives.ReadUInt16LittleEndian(classicRecord[4..]);
        var directoryDisk = BinaryPrimitives.ReadUInt16LittleEndian(classicRecord[6..]);
        var diskEntries = BinaryPrimitives.ReadUInt16LittleEndian(classicRecord[8..]);
        var totalEntries = BinaryPrimitives.ReadUInt16LittleEndian(classicRecord[10..]);
        var classicSize = BinaryPrimitives.ReadUInt32LittleEndian(classicRecord[12..]);
        var classicDirectoryOffset = BinaryPrimitives.ReadUInt32LittleEndian(classicRecord[16..]);
        if (disk != 0 || directoryDisk != 0)
            throw new InvalidDataException("Multi-disk save archives are unsupported.");

        var requiresZip64 = diskEntries == ushort.MaxValue || totalEntries == ushort.MaxValue ||
            classicSize == uint.MaxValue || classicDirectoryOffset == uint.MaxValue;
        if (!requiresZip64 && diskEntries != totalEntries)
            throw new InvalidDataException("Save archive entry counts disagree.");

        var locatorOffset = classicOffset - Zip64LocatorLength;
        // A real locator follows the central directory and ZIP64 EOCD.
        // For a classic unsaturated envelope don't interpret coincidental
        // signature bytes inside the declared directory as a locator.
        var canHaveLocator = locatorOffset >= 0 && (requiresZip64 ||
            locatorOffset >= (long)classicDirectoryOffset + classicSize);
        Span<byte> locator = stackalloc byte[Zip64LocatorLength];
        var hasLocator = false;
        if (canHaveLocator)
        {
            if (precedingTail.Length >= Zip64LocatorLength)
                precedingTail[^Zip64LocatorLength..].CopyTo(locator);
            else
            {
                archiveStream.Position = locatorOffset;
                archiveStream.ReadExactly(locator);
            }
            hasLocator = BinaryPrimitives.ReadUInt32LittleEndian(locator) == Zip64LocatorSignature;
        }
        if (!hasLocator)
        {
            if (requiresZip64)
                throw new InvalidDataException("ZIP64 save archive lacks its required end-record locator.");
            return new(totalEntries, classicSize, classicDirectoryOffset, classicOffset);
        }

        if (BinaryPrimitives.ReadUInt32LittleEndian(locator[4..]) != 0 ||
            BinaryPrimitives.ReadUInt32LittleEndian(locator[16..]) != 1)
            throw new InvalidDataException("Multi-disk ZIP64 save archives are unsupported.");
        var recordOffset = ReadZip64NonnegativeLong(locator[8..], "end record offset");
        if (recordOffset > locatorOffset - Zip64RecordMinimumLength)
            throw new InvalidDataException("ZIP64 save archive end-record bounds are invalid.");

        archiveStream.Position = recordOffset;
        Span<byte> record = stackalloc byte[Zip64RecordMinimumLength];
        archiveStream.ReadExactly(record);
        if (BinaryPrimitives.ReadUInt32LittleEndian(record) != Zip64EndRecordSignature)
            throw new InvalidDataException("ZIP64 save archive has an invalid end-record signature.");
        var recordBodySize = ReadZip64NonnegativeLong(record[4..], "end record size");
        // The length field excludes the signature and length (12 bytes).
        // Compare to actual physical extent by subtraction; do not add an
        // untrusted unsigned length to the offset or allocate on that length.
        if (recordBodySize < Zip64RecordMinimumLength - Zip64RecordSizePrefix ||
            recordBodySize != locatorOffset - recordOffset - Zip64RecordSizePrefix)
            throw new InvalidDataException("ZIP64 save archive end-record span is invalid.");
        if (BinaryPrimitives.ReadUInt32LittleEndian(record[16..]) != 0 ||
            BinaryPrimitives.ReadUInt32LittleEndian(record[20..]) != 0)
            throw new InvalidDataException("Multi-disk ZIP64 save archives are unsupported.");

        var extendedDiskEntries = ReadZip64NonnegativeLong(record[24..], "disk entry count");
        var extendedTotalEntries = ReadZip64NonnegativeLong(record[32..], "total entry count");
        var extendedSize = ReadZip64NonnegativeLong(record[40..], "central-directory size");
        var extendedOffset = ReadZip64NonnegativeLong(record[48..], "central-directory offset");
        if (extendedDiskEntries != extendedTotalEntries ||
            (diskEntries != ushort.MaxValue && diskEntries != extendedDiskEntries) ||
            (totalEntries != ushort.MaxValue && totalEntries != extendedTotalEntries) ||
            (classicSize != uint.MaxValue && classicSize != extendedSize) ||
            (classicDirectoryOffset != uint.MaxValue && classicDirectoryOffset != extendedOffset))
            throw new InvalidDataException("ZIP64 save archive classic and extended directory metadata disagree.");

        // APPNOTE 4.3.14.3–4: every extensible data block has a six-byte
        // prefix (2-byte ID and 4-byte body length). Validate exact framing
        // only, skip opaque bytes, never grant semantics or allocate bodies.
        var remaining = recordBodySize - (Zip64RecordMinimumLength - Zip64RecordSizePrefix);
        Span<byte> extensionHeader = stackalloc byte[6];
        while (remaining != 0)
        {
            if (remaining < extensionHeader.Length)
                throw new InvalidDataException("ZIP64 save archive has a truncated extensible data header.");
            archiveStream.ReadExactly(extensionHeader);
            remaining -= extensionHeader.Length;
            var extensionLength = BinaryPrimitives.ReadUInt32LittleEndian(extensionHeader[2..]);
            if (extensionLength > remaining)
                throw new InvalidDataException("ZIP64 save archive extensible data exceeds its record.");
            archiveStream.Seek(extensionLength, SeekOrigin.Current);
            remaining -= extensionLength;
        }
        if (archiveStream.Position != locatorOffset)
            throw new InvalidDataException("ZIP64 save archive locator position disagrees with its record.");

        return new(extendedTotalEntries, extendedSize, extendedOffset, recordOffset);
    }

    private static long ReadZip64NonnegativeLong(ReadOnlySpan<byte> field, string name)
    {
        var value = BinaryPrimitives.ReadUInt64LittleEndian(field);
        if (value > long.MaxValue)
            throw new InvalidDataException($"ZIP64 save archive {name} is not representable by the seekable stream.");
        return (long)value;
    }
}
