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

    private readonly record struct ArchiveCentralEntry(
        long ExpandedLength, long CompressedLength, long LocalHeaderOffset);

    /// <summary>
    /// Resolves the conditional ZIP64 central-entry fields independently of
    /// the archive epilogue. Walk the declared extra TLV range once; never
    /// buffer an unrelated extra field or consume the central comment.
    /// </summary>
    private static ArchiveCentralEntry ReadCentralEntryEnvelope(Stream archiveStream,
        ushort extraLength, uint classicExpanded, uint classicCompressed,
        uint classicLocalOffset, ushort classicDisk)
    {
        var needsExpanded = classicExpanded == uint.MaxValue;
        var needsCompressed = classicCompressed == uint.MaxValue;
        var needsOffset = classicLocalOffset == uint.MaxValue;
        var needsDisk = classicDisk == ushort.MaxValue;
        var expectedWidth = (needsExpanded ? 8 : 0) + (needsCompressed ? 8 : 0) +
            (needsOffset ? 8 : 0) + (needsDisk ? 4 : 0);

        long expanded = classicExpanded;
        long compressed = classicCompressed;
        long offset = classicLocalOffset;
        uint disk = classicDisk;
        var remaining = (int)extraLength;
        var seen = false;
        Span<byte> header = stackalloc byte[4];
        Span<byte> data = stackalloc byte[28]; // four conditional ZIP64 fields, not a quota
        while (remaining != 0)
        {
            if (remaining < header.Length)
                throw new InvalidDataException("Save archive has a truncated central entry extra-field header.");
            archiveStream.ReadExactly(header);
            remaining -= header.Length;
            var field = BinaryPrimitives.ReadUInt16LittleEndian(header);
            var width = BinaryPrimitives.ReadUInt16LittleEndian(header[2..]);
            if (width > remaining)
                throw new InvalidDataException("Save archive central entry extra field exceeds its declared range.");
            if (field != 0x0001)
                archiveStream.Seek(width, SeekOrigin.Current);
            else
            {
                // APPNOTE 4.5.3: only the fields whose classical value is
                // saturated are included, in this fixed order. No duplicate
                // or surplus alternate representation is admitted.
                if (seen || expectedWidth == 0 || width != expectedWidth)
                    throw new InvalidDataException("ZIP64 save entry has duplicate or inconsistent extended fields.");
                seen = true;
                archiveStream.ReadExactly(data[..width]);
                var cursor = 0;
                if (needsExpanded)
                {
                    expanded = ReadZip64NonnegativeLong(data[cursor..], "entry expanded length");
                    cursor += 8;
                }
                if (needsCompressed)
                {
                    compressed = ReadZip64NonnegativeLong(data[cursor..], "entry compressed length");
                    cursor += 8;
                }
                if (needsOffset)
                {
                    offset = ReadZip64NonnegativeLong(data[cursor..], "entry local header offset");
                    cursor += 8;
                }
                if (needsDisk)
                    disk = BinaryPrimitives.ReadUInt32LittleEndian(data[cursor..]);
            }
            remaining -= width;
        }

        if (expectedWidth != 0 && !seen)
            throw new InvalidDataException("ZIP64 save entry lacks its required extended fields.");
        if (disk != 0)
            throw new InvalidDataException("Multi-disk save archive entries are unsupported.");
        return new(expanded, compressed, offset);
    }

    /// <summary>
    /// Check the resolved local record's actual header and compressed byte
    /// extent before the central directory. This does not infer payload
    /// integrity or demand local sizes equal to central sizes (e.g. data
    /// descriptor writers). The existing archive reader and manifested
    /// length/hash checks remain the full payload validation. Reuse only
    /// the initial preflight tail DATA when its header lies in that range.
    /// </summary>
    private static void ValidateRawLocalEntryBounds(Stream archiveStream,
        ArchiveCentralEntry entry, long centralDirectoryOffset,
        ReadOnlySpan<byte> tail, long tailOffset)
    {
        const uint localHeaderSignature = 0x04034b50;
        const int localHeaderLength = 30;
        if (entry.LocalHeaderOffset > centralDirectoryOffset - localHeaderLength)
            throw new InvalidDataException("Save archive local entry offset exceeds its physical range.");
        var available = centralDirectoryOffset - entry.LocalHeaderOffset - localHeaderLength;
        if (entry.CompressedLength > available)
            throw new InvalidDataException("Save archive compressed entry exceeds its physical range.");

        Span<byte> header = stackalloc byte[localHeaderLength];
        if (entry.LocalHeaderOffset >= tailOffset &&
            entry.LocalHeaderOffset - tailOffset <= tail.Length - localHeaderLength)
        {
            tail.Slice((int)(entry.LocalHeaderOffset - tailOffset), localHeaderLength).CopyTo(header);
        }
        else
        {
            var centralCursor = archiveStream.Position;
            try
            {
                archiveStream.Position = entry.LocalHeaderOffset;
                archiveStream.ReadExactly(header);
            }
            finally { archiveStream.Position = centralCursor; }
        }
        if (BinaryPrimitives.ReadUInt32LittleEndian(header) != localHeaderSignature)
            throw new InvalidDataException("Save archive local entry header signature is invalid.");
        var localMetadataLength = (long)BinaryPrimitives.ReadUInt16LittleEndian(header[26..]) +
            BinaryPrimitives.ReadUInt16LittleEndian(header[28..]);
        if (localMetadataLength > available ||
            entry.CompressedLength > available - localMetadataLength)
            throw new InvalidDataException("Save archive local entry data exceeds its physical range.");
    }

    private static long ReadZip64NonnegativeLong(ReadOnlySpan<byte> field, string name)
    {
        var value = BinaryPrimitives.ReadUInt64LittleEndian(field);
        if (value > long.MaxValue)
            throw new InvalidDataException($"ZIP64 save archive {name} is not representable by the seekable stream.");
        return (long)value;
    }
}
