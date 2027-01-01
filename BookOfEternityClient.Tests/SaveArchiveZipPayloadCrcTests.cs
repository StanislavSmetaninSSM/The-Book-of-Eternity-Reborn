using System.Text;
using BookOfEternityClient.Services;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class SaveArchiveZipPayloadCrcTests
{
    [Theory]
    [InlineData("", 0u)]
    [InlineData("123456789", 0xcbf43926u)]
    [InlineData("\uFEFFПривет ", 0x4a6becbeu)]
    public void ExactZipIeeeCrcMatchesKnownBytesAcrossChunkBoundaries(string text, uint expected)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var whole = new SaveLoadService.ZipPayloadCrc32();
        whole.Append(bytes);
        Assert.Equal(expected, whole.Value);
        var split = new SaveLoadService.ZipPayloadCrc32();
        foreach (var value in bytes)
            split.Append(new byte[] { value });
        Assert.Equal(expected, split.Value);
    }

    [Fact]
    public void AllByteValuesRetainExactCrc()
    {
        var bytes = Enumerable.Range(0, 256).Select(value => (byte)value).ToArray();
        var crc = new SaveLoadService.ZipPayloadCrc32();
        crc.Append(bytes.AsSpan(0, 71));
        crc.Append(bytes.AsSpan(71));
        Assert.Equal(0x29058c73u, crc.Value);
    }
}
