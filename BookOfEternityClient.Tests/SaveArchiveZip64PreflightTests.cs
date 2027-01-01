using System.Buffers.Binary;
using System.IO.Compression;
using BookOfEternityClient.Services;
using Xunit;

namespace BookOfEternityClient.Tests;

/// <summary>
/// #1597 actual writer ZIP64 threshold and compact structural epilogue
/// fixtures. Tiny members do not claim a physical 4 GiB payload or full Load.
/// </summary>
public sealed class SaveArchiveZip64PreflightTests
{
    private const uint Eocd = 0x06054b50;
    private const uint Zip64Eocd = 0x06064b50;
    private const uint Locator = 0x07064b50;
    private const int EocdLength = 22;
    private const int LocatorLength = 20;
    private const int Zip64RecordMinimum = 56;

    [Theory]
    [InlineData(65534)]
    [InlineData(65535)]
    [InlineData(65536)]
    public void ActualWriterCountBoundaryPassesRawPreflight(int count)
    {
        using var archive = new MemoryStream();
        using (var writer = new ZipArchive(archive, ZipArchiveMode.Create, leaveOpen: true))
            for (var index = 0; index < count; index++)
                writer.CreateEntry($"lore/e-{index:D5}.bin");
        // Use the writer's actual epilogue, not a forged oversized count or
        // a multi-gigabyte buffer. MemoryStream retains only these ZIP records.
        var buffer = archive.GetBuffer().AsSpan(0, checked((int)archive.Length));
        var classic = buffer[^EocdLength..];
        Assert.Equal(Eocd, BinaryPrimitives.ReadUInt32LittleEndian(classic));
        Assert.Equal((ushort)Math.Min(count, ushort.MaxValue),
            BinaryPrimitives.ReadUInt16LittleEndian(classic[10..]));
        var locator = buffer.Slice(buffer.Length - EocdLength - LocatorLength, LocatorLength);
        if (count < ushort.MaxValue)
            Assert.NotEqual(Locator, BinaryPrimitives.ReadUInt32LittleEndian(locator));
        else
        {
            Assert.Equal(Locator, BinaryPrimitives.ReadUInt32LittleEndian(locator));
            var recordOffset = checked((int)BinaryPrimitives.ReadUInt64LittleEndian(locator[8..]));
            var record = buffer.Slice(recordOffset, Zip64RecordMinimum);
            Assert.Equal(Zip64Eocd, BinaryPrimitives.ReadUInt32LittleEndian(record));
            Assert.Equal((ulong)count, BinaryPrimitives.ReadUInt64LittleEndian(record[32..]));
        }

        archive.Position = 0;
        using (var independent = new ZipArchive(archive, ZipArchiveMode.Read, leaveOpen: true))
        {
            Assert.Equal(count, independent.Entries.Count);
            for (var index = 0; index < count; index++)
            {
                Assert.Equal($"lore/e-{index:D5}.bin", independent.Entries[index].FullName);
                Assert.Equal(0L, independent.Entries[index].Length);
            }
        }
        RequireRawAcceptance(archive);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    public void CompactReadableZip64EpiloguePassesRawPreflight(int extensibleBytes)
    {
        using var archive = MakeCompactZip64(extensibleBytes);
        using (var independent = new ZipArchive(archive, ZipArchiveMode.Read, leaveOpen: true))
        {
            Assert.Equal(new[] { "lore/a.bin", "lore/b.bin" }, independent.Entries.Select(entry => entry.FullName));
            using var first = independent.Entries[0].Open();
            Assert.Equal(0x61, first.ReadByte());
            Assert.Equal(-1, first.ReadByte());
            using var second = independent.Entries[1].Open();
            Assert.Equal(0x62, second.ReadByte());
            Assert.Equal(-1, second.ReadByte());
        }
        RequireRawAcceptance(archive);
    }

    [Fact]
    public void OptionalCoherentZip64LocatorWithOrdinaryClassicFieldsPasses()
    {
        using var extended = MakeCompactZip64(0);
        var bytes = extended.ToArray();
        var classic = bytes.AsSpan(bytes.Length - EocdLength);
        BinaryPrimitives.WriteUInt16LittleEndian(classic[8..], 2);
        BinaryPrimitives.WriteUInt16LittleEndian(classic[10..], 2);
        using var data = new MemoryStream(bytes, writable: false);
        RequireIndependentTinyReader(data);
        RequireRawAcceptance(data);
    }

    [Fact]
    public void CoincidentalLocatorSignatureInsideClassicDirectoryIsNotAnEpilogue()
    {
        var classic = MakeClassicWriterArchive();
        var eocd = classic.Length - EocdLength;
        // An ordinary framed central signature is exactly in the declared
        // directory, and its 20 opaque bytes happen to begin with a locator
        // signature. They are not an extended end record.
        byte[] signature = new byte[6 + LocatorLength];
        BinaryPrimitives.WriteUInt32LittleEndian(signature, 0x05054b50);
        BinaryPrimitives.WriteUInt16LittleEndian(signature.AsSpan(4), LocatorLength);
        BinaryPrimitives.WriteUInt32LittleEndian(signature.AsSpan(6), Locator);
        var bytes = new byte[classic.Length + signature.Length];
        classic.AsSpan(0, eocd).CopyTo(bytes);
        signature.CopyTo(bytes, eocd);
        classic.AsSpan(eocd).CopyTo(bytes.AsSpan(eocd + signature.Length));
        var end = bytes.AsSpan(bytes.Length - EocdLength);
        BinaryPrimitives.WriteUInt32LittleEndian(end[12..],
            checked(BinaryPrimitives.ReadUInt32LittleEndian(end[12..]) + (uint)signature.Length));
        using var data = new MemoryStream(bytes, writable: false);
        RequireIndependentTinyReader(data);
        RequireRawAcceptance(data);
    }

    [Fact]
    public void MaximumZipCommentPlacesRequiredLocatorOutsideCapturedTail()
    {
        using var extended = MakeCompactZip64(0);
        var original = extended.ToArray();
        var bytes = new byte[original.Length + ushort.MaxValue];
        original.CopyTo(bytes, 0);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(original.Length - 2), ushort.MaxValue);
        bytes.AsSpan(original.Length).Fill((byte)'x');
        using var data = new MemoryStream(bytes, writable: false);
        RequireIndependentTinyReader(data);
        RequireRawAcceptance(data);
    }

    private static void RequireIndependentTinyReader(Stream data)
    {
        data.Position = 0;
        using var reader = new ZipArchive(data, ZipArchiveMode.Read, leaveOpen: true);
        Assert.Equal(new[] { "lore/a.bin", "lore/b.bin" }, reader.Entries.Select(entry => entry.FullName));
        using var first = reader.Entries[0].Open();
        Assert.Equal(0x61, first.ReadByte());
        Assert.Equal(-1, first.ReadByte());
        using var second = reader.Entries[1].Open();
        Assert.Equal(0x62, second.ReadByte());
        Assert.Equal(-1, second.ReadByte());
    }

    [Theory]
    [InlineData("missing-locator")]
    [InlineData("locator-disk")]
    [InlineData("locator-multidisk")]
    [InlineData("record-offset-outside")]
    [InlineData("record-too-short")]
    [InlineData("record-span-overlap")]
    [InlineData("record-size-unrepresentable")]
    [InlineData("record-disk")]
    [InlineData("record-count-mismatch")]
    [InlineData("classic-count-conflict")]
    [InlineData("classic-size-conflict")]
    [InlineData("classic-offset-conflict")]
    [InlineData("extended-range-overrun")]
    [InlineData("extended-count-under")]
    [InlineData("extensible-header-short")]
    [InlineData("extensible-size-too-large")]
    [InlineData("extensible-size-too-small")]
    public void CompactZip64RejectsMalformedEpilogueBeforeMaterialization(string kind)
    {
        using var valid = MakeCompactZip64(kind == "extensible-header-short" ? 4 :
            kind.StartsWith("extensible-", StringComparison.Ordinal) ? 10 : 0);
        var bytes = valid.ToArray();
        var classic = bytes.AsSpan(bytes.Length - EocdLength, EocdLength);
        var locator = bytes.AsSpan(bytes.Length - EocdLength - LocatorLength, LocatorLength);
        int recordStart = checked((int)BinaryPrimitives.ReadUInt64LittleEndian(locator[8..]));
        var record = bytes.AsSpan(recordStart, Zip64RecordMinimum);
        Assert.Equal(Locator, BinaryPrimitives.ReadUInt32LittleEndian(locator));
        Assert.Equal(Zip64Eocd, BinaryPrimitives.ReadUInt32LittleEndian(record));
        switch (kind)
        {
            case "missing-locator":
                BinaryPrimitives.WriteUInt32LittleEndian(locator, 0);
                break;
            case "locator-disk":
                BinaryPrimitives.WriteUInt32LittleEndian(locator[4..], 1);
                break;
            case "locator-multidisk":
                BinaryPrimitives.WriteUInt32LittleEndian(locator[16..], 2);
                break;
            case "record-offset-outside":
                BinaryPrimitives.WriteUInt64LittleEndian(locator[8..], (ulong)bytes.Length + 1);
                break;
            case "record-too-short":
                BinaryPrimitives.WriteUInt64LittleEndian(record[4..], 43);
                break;
            case "record-span-overlap":
                BinaryPrimitives.WriteUInt64LittleEndian(record[4..], 45);
                break;
            case "record-size-unrepresentable":
                BinaryPrimitives.WriteUInt64LittleEndian(record[4..], ulong.MaxValue);
                break;
            case "record-disk":
                BinaryPrimitives.WriteUInt32LittleEndian(record[16..], 1);
                break;
            case "record-count-mismatch":
                BinaryPrimitives.WriteUInt64LittleEndian(record[24..], 1);
                break;
            case "classic-count-conflict":
                BinaryPrimitives.WriteUInt16LittleEndian(classic[8..], 1);
                BinaryPrimitives.WriteUInt16LittleEndian(classic[10..], 1);
                break;
            case "classic-size-conflict":
                BinaryPrimitives.WriteUInt32LittleEndian(classic[12..],
                    checked(BinaryPrimitives.ReadUInt32LittleEndian(classic[12..]) + 1));
                break;
            case "classic-offset-conflict":
                BinaryPrimitives.WriteUInt32LittleEndian(classic[16..],
                    checked(BinaryPrimitives.ReadUInt32LittleEndian(classic[16..]) + 1));
                break;
            case "extended-range-overrun":
                BinaryPrimitives.WriteUInt32LittleEndian(classic[12..], uint.MaxValue);
                BinaryPrimitives.WriteUInt64LittleEndian(record[40..],
                    checked(BinaryPrimitives.ReadUInt64LittleEndian(record[40..]) + 1));
                break;
            case "extended-count-under":
                BinaryPrimitives.WriteUInt64LittleEndian(record[24..], 1);
                BinaryPrimitives.WriteUInt64LittleEndian(record[32..], 1);
                break;
            case "extensible-header-short":
                // The compact fixture contains only four bytes of the required
                // six-byte extension header; record length itself is accurate.
                break;
            case "extensible-size-too-large":
            case "extensible-size-too-small":
                BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(recordStart + Zip64RecordMinimum + 2),
                    kind == "extensible-size-too-large" ? 5u : 3u);
                break;
            default: throw new ArgumentOutOfRangeException(nameof(kind));
        }

        using var malformed = new MemoryStream(bytes, writable: false);
        malformed.Position = 1;
        var refusal = Record.Exception(() => SaveLoadService.ValidateTrustedArchiveBeforeMaterialization(malformed));
        Assert.Equal(1, malformed.Position);
        Assert.IsType<InvalidDataException>(refusal);
    }

    private static void RequireRawAcceptance(Stream stream)
    {
        stream.Position = 1;
        var failure = Record.Exception(() => SaveLoadService.ValidateTrustedArchiveBeforeMaterialization(stream));
        Assert.Equal(1, stream.Position);
        Assert.Null(failure);
    }

    private static byte[] MakeClassicWriterArchive()
    {
        using var small = new MemoryStream();
        using (var writer = new ZipArchive(small, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, content) in new[] { ("lore/a.bin", (byte)0x61), ("lore/b.bin", (byte)0x62) })
            {
                using var target = writer.CreateEntry(name).Open();
                target.WriteByte(content);
            }
        return small.ToArray();
    }

    private static MemoryStream MakeCompactZip64(int extensibleBytes)
    {
        var writerBytes = MakeClassicWriterArchive();
        var classicOffset = writerBytes.Length - EocdLength;
        var originalClassic = writerBytes.AsSpan(classicOffset, EocdLength);
        Assert.Equal(Eocd, BinaryPrimitives.ReadUInt32LittleEndian(originalClassic));
        Assert.Equal((ushort)2, BinaryPrimitives.ReadUInt16LittleEndian(originalClassic[10..]));
        var centralSize = BinaryPrimitives.ReadUInt32LittleEndian(originalClassic[12..]);
        var centralOffset = BinaryPrimitives.ReadUInt32LittleEndian(originalClassic[16..]);

        // Explicit valid structural representation of the exact same tiny
        // writer entries, with ZIP64 count sentinels, ordinary coherent
        // size/offset and an optional bounded extensible sector.
        var bytes = new byte[writerBytes.Length + Zip64RecordMinimum + extensibleBytes + LocatorLength];
        writerBytes.AsSpan(0, classicOffset).CopyTo(bytes);
        var record = bytes.AsSpan(classicOffset, Zip64RecordMinimum + extensibleBytes);
        BinaryPrimitives.WriteUInt32LittleEndian(record, Zip64Eocd);
        BinaryPrimitives.WriteUInt64LittleEndian(record[4..], (ulong)(44 + extensibleBytes));
        BinaryPrimitives.WriteUInt16LittleEndian(record[12..], 45);
        BinaryPrimitives.WriteUInt16LittleEndian(record[14..], 45);
        BinaryPrimitives.WriteUInt64LittleEndian(record[24..], 2);
        BinaryPrimitives.WriteUInt64LittleEndian(record[32..], 2);
        BinaryPrimitives.WriteUInt64LittleEndian(record[40..], centralSize);
        BinaryPrimitives.WriteUInt64LittleEndian(record[48..], centralOffset);
        if (extensibleBytes >= 6)
        {
            // APPNOTE 4.3.14.3–4: each extensible data block has a
            // two-byte identifier and a four-byte following body length.
            // We verify framing of opaque extension data, never its authority.
            var extension = record[Zip64RecordMinimum..];
            BinaryPrimitives.WriteUInt16LittleEndian(extension, 0xcafe);
            BinaryPrimitives.WriteUInt32LittleEndian(extension[2..], (uint)(extensibleBytes - 6));
            extension[6..].Fill(0x4c);
        }
        var locator = bytes.AsSpan(classicOffset + record.Length, LocatorLength);
        BinaryPrimitives.WriteUInt32LittleEndian(locator, Locator);
        BinaryPrimitives.WriteUInt64LittleEndian(locator[8..], (ulong)classicOffset);
        BinaryPrimitives.WriteUInt32LittleEndian(locator[16..], 1);
        var classic = bytes.AsSpan(bytes.Length - EocdLength);
        originalClassic.CopyTo(classic);
        BinaryPrimitives.WriteUInt16LittleEndian(classic[8..], ushort.MaxValue);
        BinaryPrimitives.WriteUInt16LittleEndian(classic[10..], ushort.MaxValue);
        return new MemoryStream(bytes, writable: false);
    }
}
