using System.Security.Cryptography;
using System.Text;
using BookOfEternityClient.Services;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class CanonicalOwnerTextStreamTests
{
    private const string Path = "game_state/inventory/items.json";

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 1)]
    [InlineData(false, 31)]
    [InlineData(true, 31)]
    public async Task CompleteStrictTextAndRawDigestPreserveOriginalBomAndMultibyteReads(bool bom, int chunk)
    {
        var value = "{\"текст\":\"" + new string('Ж', 70_000) + "𐐷\"} \n";
        var raw = Encoding.UTF8.GetBytes(value);
        var sourceBytes = bom ? Encoding.UTF8.GetPreamble().Concat(raw).ToArray() : raw;
        using var source = new ChunkedStream(sourceBytes, chunk);
        var result = await CanonicalOwnerTextStream.ReadAsync(source, sourceBytes.LongLength, Path);
        Assert.Equal(value, result.Text);
        Assert.Equal(sourceBytes.LongLength, result.Length);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(sourceBytes)), result.Sha256);
        Assert.Equal(sourceBytes.LongLength, source.Position);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EmptyAndBomOnlyPreserveOldDecodedTextAndExactRawFingerprint(bool bom)
    {
        var sourceBytes = bom ? Encoding.UTF8.GetPreamble() : Array.Empty<byte>();
        using var source = new ChunkedStream(sourceBytes, 1);
        var result = await CanonicalOwnerTextStream.ReadAsync(source, sourceBytes.LongLength, Path);
        Assert.Equal("", result.Text);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(sourceBytes)), result.Sha256);
    }

    [Fact]
    public async Task OnlyFirstUtf8BomIsRemoved()
    {
        var body = "\uFEFF{}";
        var raw = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(body)).ToArray();
        using var source = new ChunkedStream(raw, 1);
        Assert.Equal(body, (await CanonicalOwnerTextStream.ReadAsync(source, raw.LongLength, Path)).Text);
    }

    [Theory]
    [InlineData("utf16")]
    [InlineData("utf32")]
    [InlineData("invalid")]
    [InlineData("truncated")]
    public async Task NonUtf8OrInvalidSequenceRefusedEvenWithPartialReads(string scenario)
    {
        var raw = scenario switch
        {
            "utf16" => Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes("{}")).ToArray(),
            "utf32" => Encoding.UTF32.GetPreamble().Concat(Encoding.UTF32.GetBytes("{}")).ToArray(),
            "invalid" => new byte[] { 0xef, 0xbb, 0xbf, 0xc3, 0x28 },
            _ => new byte[] { 0xef, 0xbb, 0xbf, 0xf0, 0x90 }
        };
        using var source = new ChunkedStream(raw, 1);
        var failure = await Assert.ThrowsAsync<InvalidDataException>(() =>
            CanonicalOwnerTextStream.ReadAsync(source, raw.LongLength, Path));
        Assert.Contains("not valid UTF-8", failure.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public async Task ActualRawExtentMustMatchAdvertisedLength(int difference)
    {
        var raw = Encoding.UTF8.GetBytes("{}");
        using var source = new ChunkedStream(raw, 1);
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            CanonicalOwnerTextStream.ReadAsync(source, raw.LongLength + difference, Path));
    }

    private sealed class ChunkedStream(byte[] bytes, int maximum) : MemoryStream(bytes)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            base.ReadAsync(buffer[..Math.Min(buffer.Length, maximum)], cancellationToken);
    }
}
