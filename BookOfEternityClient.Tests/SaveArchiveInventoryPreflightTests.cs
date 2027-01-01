using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using BookOfEternityClient.Services;
using Xunit;

namespace BookOfEternityClient.Tests;

/// <summary>
/// #1597: small real ZIP metadata fixtures, not a physical large game.
/// These distinguish valid archive inventory from the old quota policy.
/// </summary>
public sealed class SaveArchiveInventoryPreflightTests
{
    private const int FormerEntryCount = 8192;
    private const long FormerNameBytes = 2L * 1024 * 1024;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RealWriterInventoryAboveFormerMetadataLimitPassesRawPreflight(bool longNames)
    {
        var paths = MakePaths(longNames);
        RequireFormerPolicyExceeded(paths, longNames);
        using var data = CreateArchive(paths);
        // Check the actual generated archive independently through the real
        // platform ZIP reader, including exact spelling and zero lengths.
        using (var zip = new ZipArchive(data, ZipArchiveMode.Read, leaveOpen: true))
        {
            Assert.Equal(paths, zip.Entries.Select(entry => entry.FullName));
            Assert.All(zip.Entries, entry => Assert.Equal(0, entry.Length));
        }
        data.Position = 1;
        var failure = Record.Exception(() => SaveLoadService.ValidateTrustedArchiveBeforeMaterialization(data));
        Assert.Equal(1, data.Position);
        Assert.Null(failure);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ValidInventoryAboveFormerMetadataLimitPassesDescriptorAdmission(bool longNames)
    {
        var paths = MakePaths(longNames);
        RequireFormerPolicyExceeded(paths, longNames);
        var descriptors = paths.Select(path =>
            new SaveLoadService.SaveArchiveEntryDescriptor(path, IsDirectory: false, Length: 0, CompressedLength: 0))
            .ToArray();
        SaveLoadService.ValidateTrustedArchiveBudget(descriptors);
    }

    [Theory]
    [InlineData("count-under")]
    [InlineData("count-over")]
    [InlineData("directory-past-end")]
    [InlineData("multi-disk")]
    public void RawPreflightRejectsContradictoryCentralDirectoryAndRestoresPosition(string damage)
    {
        using var valid = CreateArchive(["lore/a.bin", "lore/b.bin"]);
        var bytes = valid.ToArray();
        // The platform writer generated an ordinary no-comment EOCD.
        var end = bytes.AsSpan(bytes.Length - 22, 22);
        Assert.Equal(0x06054b50u, BinaryPrimitives.ReadUInt32LittleEndian(end));
        Assert.Equal((ushort)2, BinaryPrimitives.ReadUInt16LittleEndian(end[10..]));
        Assert.Equal((ushort)0, BinaryPrimitives.ReadUInt16LittleEndian(end[20..]));
        switch (damage)
        {
            case "count-under":
            case "count-over":
                var count = damage == "count-under" ? (ushort)1 : (ushort)3;
                BinaryPrimitives.WriteUInt16LittleEndian(end[8..], count);
                BinaryPrimitives.WriteUInt16LittleEndian(end[10..], count);
                break;
            case "directory-past-end":
                BinaryPrimitives.WriteUInt32LittleEndian(end[12..],
                    checked(BinaryPrimitives.ReadUInt32LittleEndian(end[12..]) + 1));
                break;
            case "multi-disk":
                BinaryPrimitives.WriteUInt16LittleEndian(end[4..], 1);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(damage));
        }
        using var malformed = new MemoryStream(bytes, writable: false);
        malformed.Position = 1;
        var refusal = Record.Exception(() => SaveLoadService.ValidateTrustedArchiveBeforeMaterialization(malformed));
        Assert.Equal(1, malformed.Position);
        Assert.IsType<InvalidDataException>(refusal);
    }

    private static string[] MakePaths(bool longNames)
    {
        // Each path segment is safely below a common filesystem component
        // limit; the long path fixture crosses the aggregate only.
        var prefix = longNames
            ? "lore/" + string.Join('/', Enumerable.Repeat(new string('n', 120), 7)) + "/"
            : "lore/";
        var count = longNames ? 3000 : FormerEntryCount + 1;
        return Enumerable.Range(0, count).Select(i => $"{prefix}entry-{i:D5}.bin").ToArray();
    }

    private static void RequireFormerPolicyExceeded(string[] paths, bool longNames)
    {
        var totalBytes = paths.Sum(path => (long)Encoding.UTF8.GetByteCount(path));
        Assert.Equal(!longNames, paths.Length > FormerEntryCount);
        Assert.Equal(longNames, totalBytes > FormerNameBytes);
        Assert.Equal(paths.Length, paths.Distinct(StringComparer.Ordinal).Count());
        Assert.All(paths, path => Assert.All(path.Split('/'), component => Assert.InRange(component.Length, 1, 255)));
    }

    private static MemoryStream CreateArchive(IEnumerable<string> paths)
    {
        // This fixture is only a few MiB of ZIP headers; never construct
        // large expanded test payloads in memory to test these metadata gates.
        var data = new MemoryStream();
        using (var zip = new ZipArchive(data, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var path in paths)
                zip.CreateEntry(path);
        data.Position = 0;
        return data;
    }
}
