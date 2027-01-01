using System.Buffers.Binary;
using System.IO.Compression;
using BookOfEternityClient.Services;
using Xunit;

namespace BookOfEternityClient.Tests;

/// <summary>
/// #1597 entry-level ZIP64 is independent of the archive EOCD. Actual
/// readable tiny data, no fabricated physical large payload claim.
/// </summary>
public sealed class SaveArchiveZip64EntryPreflightTests
{
    private const int Expanded = 1;
    private const int Compressed = 2;
    private const int Offset = 4;
    private const int Disk = 8;
    private const int CentralHeaderLength = 46;
    private const int EocdLength = 22;

    [Theory]
    [InlineData(Expanded, false)]
    [InlineData(Compressed, false)]
    [InlineData(Expanded | Compressed, false)]
    [InlineData(Offset, false)]
    [InlineData(Expanded | Compressed | Offset | Disk, false)]
    [InlineData(Expanded | Compressed, true)]
    [InlineData(0, true)]
    public void ReadableZip64EntryWithOrdinaryArchiveEocdPassesRawPreflight(int mask, bool unknownExtras)
    {
        using var data = MakeEntryArchive(mask, unknownExtras, null);
        using (var zip = new ZipArchive(data, ZipArchiveMode.Read, leaveOpen: true))
        {
            var entry = Assert.Single(zip.Entries);
            Assert.Equal("lore/a.bin", entry.FullName);
            Assert.Equal(3L, entry.Length);
            using var stream = entry.Open();
            Assert.Equal(0x61, stream.ReadByte());
            Assert.Equal(0x62, stream.ReadByte());
            Assert.Equal(0x63, stream.ReadByte());
            Assert.Equal(-1, stream.ReadByte());
        }
        data.Position = 1;
        var refusal = Record.Exception(() => SaveLoadService.ValidateTrustedArchiveBeforeMaterialization(data));
        Assert.Equal(1, data.Position);
        Assert.Null(refusal);
    }

    [Fact]
    public void DiskOnlyExtendedEntryHasValidRawSingleDiskFramingButCurrentReaderCannotOpen()
    {
        using var data = MakeEntryArchive(Disk, false, null);
        using (var zip = new ZipArchive(data, ZipArchiveMode.Read, leaveOpen: true))
        {
            // Current .NET reader does not resolve a disk-only sentinel when
            // no size or offset requires ZIP64; combined conditional fields
            // above do open and read the data. Keep this limitation visible,
            // not mislabeled as a readable-save positive.
            var entry = Assert.Single(zip.Entries);
            var failure = Assert.Throws<InvalidDataException>(() => { using var stream = entry.Open(); });
            Assert.Contains("Split or spanned", failure.Message);
        }
        // Raw framing itself should resolve its correctly specified disk 0.
        // This is not a claim to ordinary Load of this reader-unsupported form.
        data.Position = 1;
        var refusal = Record.Exception(() => SaveLoadService.ValidateTrustedArchiveBeforeMaterialization(data));
        Assert.Equal(1, data.Position);
        Assert.Null(refusal);
    }

    [Theory]
    [InlineData(Expanded, "missing")]
    [InlineData(Expanded, "truncated-header")]
    [InlineData(Expanded, "truncated-body")]
    [InlineData(Expanded, "body-overrun")]
    [InlineData(Expanded, "duplicate")]
    [InlineData(Expanded, "unexpected-field")]
    [InlineData(Disk, "nonzero-disk")]
    [InlineData(Expanded, "unrepresentable-expanded")]
    [InlineData(Offset, "offset-outside")]
    [InlineData(Compressed, "compressed-past-directory")]
    [InlineData(0, "zip64-without-sentinel")]
    [InlineData(0, "classic-offset-outside")]
    [InlineData(0, "classic-compressed-past-directory")]
    public void MalformedCentralEntryIsRefusedWithPositionPreserved(int mask, string damage)
    {
        using var data = MakeEntryArchive(mask, false, damage);
        data.Position = 1;
        var refusal = Record.Exception(() => SaveLoadService.ValidateTrustedArchiveBeforeMaterialization(data));
        Assert.Equal(1, data.Position);
        Assert.IsType<InvalidDataException>(refusal);
    }

    [Fact]
    public void ActualNonSeekableWriterDataDescriptorRemainsReadableAndAdmitted()
    {
        using var destination = new NonSeekableDestination();
        using (var writer = new ZipArchive(destination, ZipArchiveMode.Create, leaveOpen: true))
        using (var target = writer.CreateEntry("lore/a.bin", CompressionLevel.NoCompression).Open())
            target.Write(new byte[] { 0x61, 0x62, 0x63 });
        var bytes = destination.ToArray();
        Assert.Equal(0x04034b50u, BinaryPrimitives.ReadUInt32LittleEndian(bytes));
        Assert.NotEqual(0, BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(6)) & 8);
        using var data = new MemoryStream(bytes, writable: false);
        using (var zip = new ZipArchive(data, ZipArchiveMode.Read, leaveOpen: true))
        using (var entry = Assert.Single(zip.Entries).Open())
        {
            Assert.Equal(0x61, entry.ReadByte());
            Assert.Equal(0x62, entry.ReadByte());
            Assert.Equal(0x63, entry.ReadByte());
            Assert.Equal(-1, entry.ReadByte());
        }
        data.Position = 1;
        SaveLoadService.ValidateTrustedArchiveBeforeMaterialization(data);
        Assert.Equal(1, data.Position);
    }

    [Theory]
    [InlineData("signature", "header signature")]
    [InlineData("metadata-overrun", "local entry data")]
    [InlineData("compressed-overrun-after-metadata", "local entry data")]
    public void ActualLocalHeaderAndDataBoundsAreRequired(string damage, string expected)
    {
        using var original = MakeEntryArchive(0, false, null);
        var bytes = original.ToArray();
        var directory = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(
            bytes.AsSpan(bytes.Length - EocdLength + 16)));
        Assert.Equal(0x04034b50u, BinaryPrimitives.ReadUInt32LittleEndian(bytes));
        var localMetadata = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(26)) +
            BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(28));
        var available = directory - 30;
        Assert.True(localMetadata > 0 && available >= localMetadata);
        switch (damage)
        {
            case "signature":
                bytes[0] = 0;
                break;
            case "metadata-overrun":
                BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(28), ushort.MaxValue);
                break;
            case "compressed-overrun-after-metadata":
                // Fits the coarse local-header bound but exceeds the data
                // range after the actual variable-length metadata.
                BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(directory + 20),
                    checked((uint)(available - localMetadata + 1)));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(damage));
        }
        using var data = new MemoryStream(bytes, writable: false);
        data.Position = 1;
        var failure = Assert.Throws<InvalidDataException>(
            () => SaveLoadService.ValidateTrustedArchiveBeforeMaterialization(data));
        Assert.Contains(expected, failure.Message);
        Assert.Equal(1, data.Position);
    }

    private sealed class NonSeekableDestination : MemoryStream
    {
        public override bool CanSeek => false;
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }
        public override long Seek(long offset, SeekOrigin loc) => throw new NotSupportedException();
    }

    private static MemoryStream MakeEntryArchive(int mask, bool unknownExtras, string? damage)
    {
        using var original = new MemoryStream();
        using (var writer = new ZipArchive(original, ZipArchiveMode.Create, leaveOpen: true))
        using (var target = writer.CreateEntry("lore/a.bin", CompressionLevel.NoCompression).Open())
            target.Write(new byte[] { 0x61, 0x62, 0x63 });
        var plain = original.ToArray();
        var classic = plain.AsSpan(plain.Length - EocdLength);
        Assert.Equal(0x06054b50u, BinaryPrimitives.ReadUInt32LittleEndian(classic));
        Assert.Equal((ushort)1, BinaryPrimitives.ReadUInt16LittleEndian(classic[10..]));
        Assert.Equal((ushort)0, BinaryPrimitives.ReadUInt16LittleEndian(classic[20..]));
        var directory = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(classic[16..]));
        var entry = plain.AsSpan(directory, CentralHeaderLength);
        Assert.Equal(0x02014b50u, BinaryPrimitives.ReadUInt32LittleEndian(entry));
        var originalCompressed = BinaryPrimitives.ReadUInt32LittleEndian(entry[20..]);
        var originalExpanded = BinaryPrimitives.ReadUInt32LittleEndian(entry[24..]);
        var nameLength = BinaryPrimitives.ReadUInt16LittleEndian(entry[28..]);
        var originalOffset = BinaryPrimitives.ReadUInt32LittleEndian(entry[42..]);
        Assert.Equal(3u, originalExpanded);
        Assert.Equal((ushort)0, BinaryPrimitives.ReadUInt16LittleEndian(entry[30..]));
        Assert.Equal((ushort)0, BinaryPrimitives.ReadUInt16LittleEndian(entry[32..]));
        Assert.Equal((ushort)0, BinaryPrimitives.ReadUInt16LittleEndian(entry[34..]));
        Assert.Equal((uint)(CentralHeaderLength + nameLength), BinaryPrimitives.ReadUInt32LittleEndian(classic[12..]));

        // Conditional ZIP64 central extra field; ordinary archive epilogue
        // stays unsaturated. Values come from the real writer except for each
        // explicitly isolated malformed fixture.
        using var payload = new MemoryStream();
        using (var fields = new BinaryWriter(payload, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            if ((mask & Expanded) != 0)
                fields.Write(damage == "unrepresentable-expanded" ? ulong.MaxValue : (ulong)originalExpanded);
            if ((mask & Compressed) != 0)
                fields.Write(damage == "compressed-past-directory" ? (ulong)directory + 1 : (ulong)originalCompressed);
            if ((mask & Offset) != 0)
                fields.Write(damage == "offset-outside" ? (ulong)directory + 1 : (ulong)originalOffset);
            if ((mask & Disk) != 0)
                fields.Write(damage == "nonzero-disk" ? 1u : 0u);
            if (damage == "unexpected-field") fields.Write((ulong)originalCompressed);
            if (damage == "zip64-without-sentinel") fields.Write((ulong)originalExpanded);
        }
        var valueBytes = payload.ToArray();
        byte[] zip64 = mask == 0 && damage != "zip64-without-sentinel"
            ? Array.Empty<byte>() : Field(0x0001, valueBytes);
        zip64 = damage switch
        {
            "missing" => Array.Empty<byte>(),
            "truncated-header" => [0x01, 0x00, 0x08],
            "truncated-body" => Field(0x0001, valueBytes[..^1]),
            "body-overrun" => zip64[..^1],
            "duplicate" => zip64.Concat(zip64).ToArray(),
            _ => zip64
        };
        byte[] extra = unknownExtras ? Field(0xcafe, [0x31, 0x32, 0x33])
            .Concat(zip64).Concat(Field(0xcaff, [0x34])).ToArray() : zip64;
        int insertion = directory + CentralHeaderLength + nameLength;
        var modified = new byte[plain.Length + extra.Length];
        plain.AsSpan(0, insertion).CopyTo(modified);
        extra.CopyTo(modified, insertion);
        plain.AsSpan(insertion).CopyTo(modified.AsSpan(insertion + extra.Length));

        var header = modified.AsSpan(directory, CentralHeaderLength);
        if (mask != 0) BinaryPrimitives.WriteUInt16LittleEndian(header[6..], 45);
        if ((mask & Expanded) != 0) BinaryPrimitives.WriteUInt32LittleEndian(header[24..], uint.MaxValue);
        if ((mask & Compressed) != 0) BinaryPrimitives.WriteUInt32LittleEndian(header[20..], uint.MaxValue);
        if ((mask & Offset) != 0) BinaryPrimitives.WriteUInt32LittleEndian(header[42..], uint.MaxValue);
        if ((mask & Disk) != 0) BinaryPrimitives.WriteUInt16LittleEndian(header[34..], ushort.MaxValue);
        if (damage == "classic-offset-outside") BinaryPrimitives.WriteUInt32LittleEndian(header[42..], checked((uint)directory + 1));
        if (damage == "classic-compressed-past-directory") BinaryPrimitives.WriteUInt32LittleEndian(header[20..], checked((uint)directory + 1));
        BinaryPrimitives.WriteUInt16LittleEndian(header[30..], checked((ushort)extra.Length));
        var end = modified.AsSpan(modified.Length - EocdLength);
        BinaryPrimitives.WriteUInt32LittleEndian(end[12..],
            checked(BinaryPrimitives.ReadUInt32LittleEndian(end[12..]) + (uint)extra.Length));
        Assert.Equal((ushort)1, BinaryPrimitives.ReadUInt16LittleEndian(end[10..]));
        return new MemoryStream(modified, writable: false);
    }

    private static byte[] Field(ushort id, byte[] body)
    {
        var result = new byte[4 + body.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(result, id);
        BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(2), checked((ushort)body.Length));
        body.CopyTo(result, 4);
        return result;
    }
}
