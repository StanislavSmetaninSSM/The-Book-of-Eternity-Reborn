using System.Text;
using System.Text.Json;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using Xunit.Abstractions;

namespace BookOfEternityClient.Tests;

public sealed class JsonIntegrityStreamingTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "boe-json-integrity-" + Guid.NewGuid().ToString("N"));
    private readonly FileSystemManager _files;
    private readonly ValidationService _validator;
    private readonly ITestOutputHelper _output;

    public JsonIntegrityStreamingTests(ITestOutputHelper output)
    {
        _output = output;
        Directory.CreateDirectory(_root);
        _files = new FileSystemManager(_root, NullLogger<FileSystemManager>.Instance);
        _files.EnsureDirectoryStructure();
        _validator = new ValidationService(_files, NullLogger<ValidationService>.Instance);
    }

    [Fact]
    public async Task JsonIntegrity_LargeHistorySyntaxDoesNotAllocateWholeDocument()
    {
        var path = MortalLivingWorldSource.HistoryPath;
        var full = _files.ResolvePath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var row = Encoding.UTF8.GetBytes("{\"message\":\"" + new string('я', 80) + "\",\"numbers\":[1,2,3],\"active\":true}");
        const int records = 170_000;
        long length;
        using (var stream = new FileStream(full, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            stream.Write("{\"schemaVersion\":2,\"entries\":["u8);
            for (var i = 0; i < records; ++i)
            {
                if (i != 0) stream.WriteByte((byte)',');
                stream.Write(row);
            }
            stream.Write("]}"u8);
            length = stream.Length;
        }
        Assert.InRange(length, 32L * 1024 * 1024, 40L * 1024 * 1024);
        // The setup above is excluded, and this dedicated category runs exclusively.
        // The bound is a test allocation budget, not a limit on files or tokens.
        var before = GC.GetTotalAllocatedBytes(precise: true);
        var issues = await _validator.ValidateGameStateAsync(GameStateValidationPhase.JsonIntegrity);
        var allocated = GC.GetTotalAllocatedBytes(precise: true) - before;
        _output.WriteLine($"Actual syntax-only scan allocated {allocated} bytes for {length} source bytes.");
        Assert.DoesNotContain(issues, issue => issue.Code == "invalid_json_file");
        Assert.True(allocated < length / 2, $"Actual syntax-only scan allocated {allocated} bytes for {length} source bytes.");
    }

    [Theory]
    [InlineData("utf8", "{\"x\":[true,null,1.25e-4,\"Я🌿\"]}", true)]
    [InlineData("utf8-bom", " \t\r\n", true)]
    [InlineData("utf16", "\u2003\u00a0\t", true)]
    [InlineData("utf16be", "{\"я\":\"🌿\"}", true)]
    [InlineData("utf32", "[0,\"Я\"]", true)]
    [InlineData("utf8", "\u00a0{}", false)]
    [InlineData("utf8", "{}{}", false)]
    [InlineData("utf8", "[1,]", false)]
    [InlineData("utf8", "{/*comment*/\"a\":1}", false)]
    [InlineData("utf8", "{\"a\":1,\"a\":2}", true)]
    public async Task JsonIntegrity_StreamingPreservesTextDecodingAndSyntax(string encoding, string text, bool valid)
    {
        Encoding codec = encoding switch
        {
            "utf8" => new UTF8Encoding(false),
            "utf8-bom" => new UTF8Encoding(true),
            "utf16" => new UnicodeEncoding(false, true),
            "utf16be" => new UnicodeEncoding(true, true),
            "utf32" => new UTF32Encoding(false, true),
            _ => throw new ArgumentException(nameof(encoding))
        };
        const string path = "game_state/misc/streaming-syntax.json";
        var full = _files.ResolvePath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        await File.WriteAllBytesAsync(full, codec.GetPreamble().Concat(codec.GetBytes(text)).ToArray());
        await RequireSyntax(path, valid);
    }

    [Fact]
    public async Task JsonIntegrity_PartialTokenAndLateInvalidityRetainExactFile()
    {
        const string path = "lore/long-token.json";
        var full = _files.ResolvePath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var content = "[\"" + new string('я', 150_000) + "🌿\",{\"ok\":true}]";
        await File.WriteAllTextAsync(full, content, new UTF8Encoding(true));
        var good = await File.ReadAllBytesAsync(full);
        await RequireSyntax(path, true);
        Assert.Equal(good, await File.ReadAllBytesAsync(full));
        await File.WriteAllTextAsync(full, content + "[", new UTF8Encoding(true));
        var malformed = await File.ReadAllBytesAsync(full);
        var issues = await _validator.ValidateGameStateAsync(GameStateValidationPhase.JsonIntegrity);
        var issue = Assert.Single(issues, i => i.Code == "invalid_json_file" && i.FilePath == path);
        var baseline = Assert.ThrowsAny<JsonException>(() => JsonDocument.Parse(content + "[").Dispose());
        Assert.Equal($"Невалидный JSON: {baseline.Message}", issue.Message);
        Assert.Equal(malformed, await File.ReadAllBytesAsync(full));
    }

    [Fact]
    public async Task JsonIntegrity_OneLargeTokenDoesNotRescanQuadratically()
    {
        const int body = 8 * 1024 * 1024;
        using var reader = new StringReader("\"" + new string('x', body) + "\"");
        long offered = 0;
        int calls = 0;
        var error = await JsonSyntaxStream.ReadToEndAsync(reader,
            observeEncodedScan: count => { offered += count; calls++; });
        _output.WriteLine($"One token: {body + 2} bytes, offered {offered}, parser calls {calls}.");
        Assert.Null(error);
        Assert.True(offered < (body + 2) * 4L, "Incomplete token was re-scanned instead of accumulated geometrically.");
    }

    [Theory]
    [InlineData("1e+")]
    [InlineData("\"abc\\u12")]
    [InlineData("{\"a\":}")]
    [InlineData("true false]")]
    [InlineData("{\"a\" 1}")]
    [InlineData("\"truncated\\")]
    [InlineData("[1,]")]
    public async Task JsonIntegrity_SplitErrorsMatchExistingDocumentCoordinates(string suffix)
    {
        var text = "[\r\n\"" + new string('я', 5000) + "🌿\",\r\n" + suffix;
        var expected = Assert.ThrowsAny<JsonException>(() => JsonDocument.Parse(text).Dispose());
        using var reader = new StringReader(text);
        var actual = await JsonSyntaxStream.ReadToEndAsync(reader);
        Assert.NotNull(actual);
        Assert.Equal(expected.LineNumber, actual.LineNumber);
        Assert.Equal(expected.BytePositionInLine, actual.BytePositionInLine);
        Assert.Equal(expected.Message, actual.Message);
    }

    [Fact]
    public async Task JsonIntegrity_DrainingAfterInvalidSyntaxDoesNotHideLaterIoFailure()
    {
        using var reader = new FaultAfterMalformedReader();
        var failure = await Assert.ThrowsAsync<IOException>(() => JsonSyntaxStream.ReadToEndAsync(reader));
        Assert.Equal("late original read failure", failure.Message);
        Assert.Equal(2, reader.Calls);
    }

    private sealed class FaultAfterMalformedReader : TextReader
    {
        internal int Calls { get; private set; }
        public override ValueTask<int> ReadAsync(Memory<char> buffer, CancellationToken cancellationToken = default)
        {
            if (++Calls == 1) { buffer.Span[0] = '!'; return new ValueTask<int>(1); }
            return ValueTask.FromException<int>(new IOException("late original read failure"));
        }
    }

    [Fact]
    public async Task JsonIntegrity_RefusesSameNameReplacementOfOccupiedOriginal()
    {
        if (!OperatingSystem.IsLinux()) return;
        const string path = "game_state/misc/original-syntax.json";
        var full = _files.ResolvePath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        await File.WriteAllTextAsync(full, "{");
        var displaced = full + ".held-original";
        Task<List<ValidationIssue>> pending;
        using (var holder = new FileStream(full, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var held = Assert.ThrowsAny<IOException>(() => { using var ignored = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read); });
            Assert.True(OrdinaryContentionWait.IsSharingFailure(held));
            pending = _validator.ValidateGameStateAsync(GameStateValidationPhase.JsonIntegrity);
            await Task.Delay(TimeSpan.FromSeconds(3.6));
            Assert.False(pending.IsCompleted);
            File.Move(full, displaced);
            await File.WriteAllTextAsync(full, "{}");
            holder.Position = 0;
            Assert.Equal((int)'{', holder.ReadByte());
            Assert.Equal(-1, holder.ReadByte());
        }
        await Assert.ThrowsAsync<InvalidDataException>(() => pending.WaitAsync(TimeSpan.FromSeconds(15)));
        Assert.Equal("{}", await File.ReadAllTextAsync(full));
        Assert.Equal("{", await File.ReadAllTextAsync(displaced));
    }

    private async Task RequireSyntax(string path, bool valid)
    {
        var issues = await _validator.ValidateGameStateAsync(GameStateValidationPhase.JsonIntegrity);
        var exact = issues.Where(i => i.Code == "invalid_json_file" && i.FilePath == path).ToArray();
        if (valid) Assert.Empty(exact);
        else Assert.Single(exact);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }
}
