using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BookOfEternityClient.Core;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class BrowserAcceptedHistoryScanTests
{
    private const string Row = """{"requestId":"action","sessionGeneration":"current","player":"Лада","turn":2,"narrative":"Дорога ☀"}""";
    private const string Older = """{"requestId":"older","sessionGeneration":"current","player":"Лада","turn":1}""";

    [Theory]
    [InlineData(1, false, false)]
    [InlineData(3, true, false)]
    [InlineData(7, true, true)]
    [InlineData(65536, false, true)]
    public void AcceptedStory_OneForwardPassPreservesBothPrefixesAndExactRow(int block, bool bom, bool crlf)
    {
        var separator = crlf ? "\r\n" : "\n";
        var original = (bom ? "\uFEFF\uFEFF" : "") + Older + separator;
        var row = Row + (crlf ? "\r" : "");
        var committed = original + row + "\n";
        var current = committed + "\n" + Older + separator;
        using var file = new ShortReadStream(Encoding.UTF8.GetBytes(current), block);
        Assert.True(Verify(file, file.SourceLength, Prefix(original), Prefix(committed), row));
        Assert.Equal(file.SourceLength, file.Consumed);
    }

    [Theory]
    [InlineData("old-hash")]
    [InlineData("accepted-hash")]
    [InlineData("duplicate-row")]
    [InlineData("duplicate-action")]
    [InlineData("malformed")]
    [InlineData("duplicate-property")]
    [InlineData("wrong-row-boundary")]
    [InlineData("truncated")]
    [InlineData("grew")]
    public void AcceptedStory_RejectsCorruptionOrAmbiguousPublication(string fault)
    {
        var original = Older + "\n";
        var committed = original + Row + "\n";
        var current = committed;
        var old = Prefix(original);
        var accepted = Prefix(committed);
        if (fault == "old-hash") old = old with { Sha256 = new string('0', 64) };
        if (fault == "accepted-hash") accepted = accepted with { Sha256 = new string('0', 64) };
        if (fault == "duplicate-row") current += Row + "\n";
        if (fault == "duplicate-action") current += Row.Replace("Дорога", "Дубликат", StringComparison.Ordinal) + "\n";
        if (fault == "malformed") current += "{";
        if (fault == "duplicate-property") current += """{"nested":{"x":1,"x":2}}""";
        if (fault == "wrong-row-boundary") accepted = old;
        using var file = new ShortReadStream(Encoding.UTF8.GetBytes(current), 9);
        long expectedLength = file.SourceLength + (fault == "truncated" ? 1 : fault == "grew" ? -1 : 0);
        if (fault == "malformed")
            Assert.ThrowsAny<JsonException>(() => Verify(file, expectedLength, old, accepted, Row));
        else if (fault == "duplicate-property")
            Assert.Throws<InvalidDataException>(() => Verify(file, expectedLength, old, accepted, Row));
        else
            Assert.False(Verify(file, expectedLength, old, accepted, Row));
    }

    [Fact]
    public void AcceptedStory_ForeignGenerationDoesNotDuplicateAndFinalLfIsNotRequired()
    {
        var original = Older + "\n";
        var committed = original + Row;
        var current = committed + "\n" + Row.Replace("\"current\"", "\"other\"", StringComparison.Ordinal);
        using var file = new ShortReadStream(Encoding.UTF8.GetBytes(current), 5);
        Assert.True(Verify(file, file.SourceLength, Prefix(original), Prefix(committed), Row));
        Assert.Equal(file.SourceLength, file.Consumed);
    }

    [Fact]
    public void RetainedChapterPrefix_ReadsPhysicalExtentAndRejectsBadHashOrGrowth()
    {
        var original = Older + "\r\n";
        var bytes = Encoding.UTF8.GetBytes(original + "unwitnessed tail need not be JSON");
        using var valid = new ShortReadStream(bytes, 7);
        Assert.True(BrowserAcceptedHistoryScan.VerifyPrefix(valid, bytes.LongLength, Prefix(original)));
        Assert.Equal(bytes.LongLength, valid.Consumed);
        using var badHash = new ShortReadStream(bytes, 4);
        Assert.False(BrowserAcceptedHistoryScan.VerifyPrefix(badHash, bytes.LongLength,
            Prefix(original) with { Sha256 = new string('0', 64) }));
        using var grew = new ShortReadStream(bytes, 3);
        Assert.False(BrowserAcceptedHistoryScan.VerifyPrefix(grew, bytes.LongLength - 1, Prefix(original)));
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(7, true)]
    [InlineData(65536, true)]
    public void HeldUnpublishedStoryPrefix_CapturesExactRawBytesInOnePass(int block, bool bom)
    {
        var text = (bom ? "\uFEFF" : "") + Older + "\r\n" +
            """{"turn":-1,"player":"[marker]","narrative":"Переход"}""" + "\n";
        using var file = new ShortReadStream(Encoding.UTF8.GetBytes(text), block);
        var proof = BrowserAcceptedHistoryScan.CaptureUnpublishedHeldStoryPrefix(file, file.SourceLength,
            "action", "current", 2);
        Assert.Equal(Prefix(text), proof);
        Assert.Equal(file.SourceLength, file.Consumed);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("\uFEFF", false)]
    [InlineData(Older, true)]
    [InlineData("\uFEFF" + Older + "\r", true)]
    [InlineData(Older + "\n", false)]
    [InlineData(Older + "\r\n" + Older, true)]
    public void HeldUnpublishedStoryPrefix_BindsRequiredSeparatorWithoutAnExtraRead(string text, bool needsSeparator)
    {
        using var file = new ShortReadStream(Encoding.UTF8.GetBytes(text), 3);
        var proof = BrowserAcceptedHistoryScan.CaptureUnpublishedHeldStoryPrefix(file, file.SourceLength,
            "action", "current", 2);
        Assert.Equal(Prefix(text) with { RequiresSeparator = needsSeparator }, proof);
        Assert.Equal(file.SourceLength, file.Consumed);
    }

    [Theory]
    [InlineData("duplicate")]
    [InlineData("same-turn")]
    [InlineData("future-turn")]
    [InlineData("truncated")]
    [InlineData("grew")]
    public void HeldUnpublishedStoryPrefix_RefusesPriorPublicationOrExtentChange(string fault)
    {
        var text = Older + "\n";
        if (fault == "duplicate") text += Row.Replace("\"turn\":2", "\"turn\":1") + "\n";
        if (fault == "same-turn") text += Row.Replace("action", "different") + "\n";
        if (fault == "future-turn") text += Row.Replace("\"turn\":2", "\"turn\":3") + "\n";
        using var file = new ShortReadStream(Encoding.UTF8.GetBytes(text), 3);
        var length = file.SourceLength + (fault == "truncated" ? 1 : fault == "grew" ? -1 : 0);
        Assert.Throws<InvalidDataException>(() =>
            BrowserAcceptedHistoryScan.CaptureUnpublishedHeldStoryPrefix(file, length, "action", "current", 2));
    }

    private static bool Verify(Stream source, long length, BrowserAcceptedHistoryScan.Prefix old,
        BrowserAcceptedHistoryScan.Prefix accepted, string row) =>
        BrowserAcceptedHistoryScan.VerifyStory(source, length, old, accepted, row, "action", "current", "Лада", 2);

    private static BrowserAcceptedHistoryScan.Prefix Prefix(string s)
    {
        var bytes = Encoding.UTF8.GetBytes(s);
        return new(bytes.LongLength, Convert.ToHexString(SHA256.HashData(bytes)));
    }

    private sealed class ShortReadStream(byte[] bytes, int block) : Stream
    {
        private readonly MemoryStream _source = new(bytes, writable: false);
        public long SourceLength => bytes.LongLength;
        public long Consumed { get; private set; }
        public override int Read(Span<byte> buffer)
        {
            int n = _source.Read(buffer[..Math.Min(block, buffer.Length)]);
            Consumed += n;
            return n;
        }
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing)
        { if (disposing) _source.Dispose(); base.Dispose(disposing); }
    }
}
