using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using BookOfEternityClient.Services;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class ResourceHistoryStreamingTests
{
    [Fact]
    public void StreamPreservesCanonicalRowsFingerprintAndExactRawBytesAcrossPartialRow()
    {
        var bootstrap = ResourceBootstrapStateBuilder.BuildMortalPlayer(2, 41, 20, 20, 20, 20, 20);
        Assert.True(bootstrap.IsValid);
        var root = JsonNode.Parse(bootstrap.History!.ToCanonicalJson())!.AsObject();
        var entries = root["entries"]!.AsArray();
        entries[0]!["sourceEvidence"]!["sourceId"] = "источник_é";
        var reordered = new JsonObject { ["entries"] = entries.DeepClone(), ["schemaVersion"] = 1 };
        var json = reordered.ToJsonString(new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        // Force one complete real row across multiple reads and buffer
        // expansion without modifying its typed meaning. This is a parser
        // carry control, not the physical large-history archive proof.
        int rowStart = json.IndexOf("[{", StringComparison.Ordinal) + 2;
        Assert.True(rowStart > 1);
        json = json.Insert(rowStart, new string(' ', 70_000));
        var expected = ResourceHistoryState.ParseCanonical(json, bootstrap.Definitions!, allowMissingPristine: false);
        Assert.True(expected.IsValid, string.Join(Environment.NewLine, expected.Issues));
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(json)).ToArray();
        using var source = new ChunkedStream(bytes, 37);
        var actual = ResourceHistoryState.ParseCanonicalStream(source, bytes.LongLength, bootstrap.Definitions!);
        Assert.True(actual.Result.IsValid, string.Join(Environment.NewLine, actual.Result.Issues));
        Assert.Equal(expected.History!.Transitions, actual.Result.History!.Transitions);
        Assert.Equal(expected.History.Fingerprint, actual.Result.History.Fingerprint);
        Assert.Equal(bytes.LongLength, actual.Length);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(bytes)), actual.Sha256);
        Assert.Equal(bytes.LongLength, source.Position);
        foreach (var transition in expected.History.Transitions)
        {
            var result = actual.Result.History.ResolveReplay(ResourceHistoryState.CreateReplayProbe(transition));
            Assert.Equal(ResourceReplayDisposition.Exact, result.Disposition);
            Assert.Equal(transition, result.Transition);
        }
    }

    [Theory]
    [InlineData("root-duplicate", "resource_history_duplicate_property")]
    [InlineData("escaped-row-duplicate", "resource_history_duplicate_property")]
    [InlineData("case-alias", "resource_history_unknown_field")]
    [InlineData("missing-schema", "resource_history_invalid_field")]
    [InlineData("invalid-entries", "resource_history_invalid_field")]
    [InlineData("trailing", "resource_history_invalid_json")]
    [InlineData("blank", "resource_history_invalid_root")]
    [InlineData("duplicate-transition", "resource_history_duplicate_transition_id")]
    public void InvalidSourceRefusedByBothParsers(string scenario, string issue)
    {
        var bootstrap = ResourceBootstrapStateBuilder.BuildMortalPlayer(2, 41, 20, 20, 20, 20, 20);
        var root = JsonNode.Parse(bootstrap.History!.ToCanonicalJson())!.AsObject();
        var json = root.ToJsonString();
        switch (scenario)
        {
            case "root-duplicate": json = json.Insert(1, "\"schemaVersion\":1,"); break;
            case "escaped-row-duplicate":
                json = json.Insert(json.IndexOf("[{", StringComparison.Ordinal) + 2, "\"\\u0074urn\":41,");
                break;
            case "case-alias":
                json = json.Insert(json.IndexOf("[{", StringComparison.Ordinal) + 2, "\"TURN\":41,");
                break;
            case "missing-schema": root.Remove("schemaVersion"); json = root.ToJsonString(); break;
            case "invalid-entries": root["entries"] = new JsonObject(); json = root.ToJsonString(); break;
            case "trailing": json += "{}"; break;
            case "blank": json = new string(' ', 72_000); break;
            case "duplicate-transition":
                var entries = root["entries"]!.AsArray();
                entries.Add(entries[0]!.DeepClone()); json = root.ToJsonString(); break;
            default: throw new ArgumentOutOfRangeException(nameof(scenario));
        }
        var expected = ResourceHistoryState.ParseCanonical(json, bootstrap.Definitions!, allowMissingPristine: false);
        Assert.False(expected.IsValid);
        Assert.Contains(expected.Issues, value => value.Code == issue);
        var bytes = Encoding.UTF8.GetBytes(json);
        using var input = new ChunkedStream(bytes, 113);
        var actual = ResourceHistoryState.ParseCanonicalStream(input, bytes.LongLength, bootstrap.Definitions!);
        Assert.False(actual.Result.IsValid);
        Assert.Null(actual.Sha256);
        Assert.Contains(actual.Result.Issues, value => value.Code == issue);
    }

    [Fact]
    public void StreamingReaderRefusesInvalidUtf8AndBothRawExtentMismatches()
    {
        var initial = ResourceBootstrapStateBuilder.BuildPristine();
        var json = Encoding.UTF8.GetBytes(initial.History!.ToCanonicalJson());
        var invalid = Encoding.UTF8.GetBytes("{\"schemaVersion\":1,\"entries\":[],\"ignored\":\"")
            .Concat(new byte[] { 0xc3, 0x28 })
            .Concat(Encoding.UTF8.GetBytes("\"}")).ToArray();
        using (var source = new ChunkedStream(invalid, 1))
        {
            var result = ResourceHistoryState.ParseCanonicalStream(source, invalid.LongLength, initial.Definitions!);
            Assert.False(result.Result.IsValid);
            Assert.Null(result.Sha256);
            Assert.Contains(result.Result.Issues, issue => issue.Code == "resource_history_invalid_json");
        }
        using (var source = new ChunkedStream(json, 11))
            Assert.Throws<InvalidDataException>(() =>
                ResourceHistoryState.ParseCanonicalStream(source, json.LongLength + 1, initial.Definitions!));
        using (var source = new ChunkedStream(json.Concat(new byte[] { (byte)' ' }).ToArray(), 11))
            Assert.Throws<InvalidDataException>(() =>
                ResourceHistoryState.ParseCanonicalStream(source, json.LongLength, initial.Definitions!));
    }

    private sealed class ChunkedStream(byte[] bytes, int maximum) : MemoryStream(bytes)
    {
        public override int Read(byte[] buffer, int offset, int count) =>
            base.Read(buffer, offset, Math.Min(count, maximum));
        public override int Read(Span<byte> buffer) =>
            base.Read(buffer[..Math.Min(buffer.Length, maximum)]);
    }
}
