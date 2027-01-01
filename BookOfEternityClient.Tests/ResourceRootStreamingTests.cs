using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using BookOfEternityClient.Services;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class ResourceRootStreamingTests
{
    private static readonly JsonSerializerOptions Readable = new()
    { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RealTypedRowsPreserveCanonicalDataAndRawFingerprintAcrossChunkedInput(bool definitions)
    {
        var bootstrap = ResourceBootstrapStateBuilder.BuildMortalPlayer(2, 41, 20, 20, 20, 20, 20);
        Assert.True(bootstrap.IsValid);
        var key = definitions ? "definitions" : "entries";
        var root = JsonNode.Parse(definitions ? bootstrap.Definitions!.ToCanonicalJson() : bootstrap.State!.ToCanonicalJson())!.AsObject();
        var reordered = new JsonObject { [key] = root[key]!.DeepClone(), ["schemaVersion"] = 1 };
        var json = reordered.ToJsonString(Readable);
        int start = json.IndexOf("[{", StringComparison.Ordinal) + 2;
        Assert.True(start > 1);
        // A complete legal row spans multiple actual byte reads, without changing its meaning.
        json = json.Insert(start, new string(' ', 70_000));
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(json)).ToArray();
        using var source = new ChunkedStream(bytes, 251);
        if (definitions)
        {
            var expected = ResourceDefinitionCatalog.ParseCanonical(json, false);
            var actual = ResourceDefinitionCatalog.ParseCanonicalStream(source, bytes.LongLength);
            Assert.NotNull(expected.Catalog);
            Assert.NotNull(actual.Result.Catalog);
            Assert.Empty(actual.Result.Issues);
            Assert.Equal(expected.Catalog!.ToCanonicalJson(), actual.Result.Catalog!.ToCanonicalJson());
            Assert.Equal(bytes.LongLength, actual.Length);
            Assert.Equal(Convert.ToHexString(SHA256.HashData(bytes)), actual.Sha256);
        }
        else
        {
            var expected = ResourceStateContract.ParseCanonical(json, bootstrap.Definitions!, false);
            var actual = ResourceStateContract.ParseCanonicalStream(source, bytes.LongLength, bootstrap.Definitions!);
            Assert.True(expected.IsValid);
            Assert.True(actual.Result.IsValid);
            Assert.Equal(expected.Ledger!.ToCanonicalJson(), actual.Result.Ledger!.ToCanonicalJson());
            Assert.Equal(expected.Ledger.Fingerprint, actual.Result.Ledger.Fingerprint);
            Assert.Equal(bytes.LongLength, actual.Length);
            Assert.Equal(Convert.ToHexString(SHA256.HashData(bytes)), actual.Sha256);
        }
        Assert.Equal(bytes.LongLength, source.Position);
    }

    [Theory]
    [InlineData(true, "duplicate-root")]
    [InlineData(false, "duplicate-root")]
    [InlineData(true, "duplicate-final-array")]
    [InlineData(false, "duplicate-final-array")]
    [InlineData(true, "escaped-row-duplicate")]
    [InlineData(false, "escaped-row-duplicate")]
    [InlineData(true, "unknown-field")]
    [InlineData(false, "unknown-field")]
    [InlineData(true, "missing-schema")]
    [InlineData(false, "missing-schema")]
    [InlineData(true, "wrong-array")]
    [InlineData(false, "wrong-array")]
    [InlineData(true, "root-and-row-issues")]
    [InlineData(false, "root-and-row-issues")]
    [InlineData(true, "trailing")]
    [InlineData(false, "trailing")]
    [InlineData(true, "blank")]
    [InlineData(false, "blank")]
    [InlineData(true, "array-root")]
    [InlineData(false, "array-root")]
    [InlineData(true, "malformed-array-root")]
    [InlineData(false, "malformed-array-root")]
    [InlineData(true, "scalar-trailing")]
    [InlineData(false, "scalar-trailing")]
    [InlineData(true, "duplicate-identity")]
    [InlineData(false, "duplicate-identity")]
    [InlineData(true, "confusable-identity")]
    [InlineData(false, "confusable-identity")]
    [InlineData(true, "bad-number")]
    [InlineData(false, "bad-number")]
    [InlineData(true, "domain-overrun")]
    [InlineData(false, "domain-overrun")]
    public void OldAndStreamedRootsRefuseTheSameExactDiagnostics(bool definitions, string scenario)
    {
        var bootstrap = ResourceBootstrapStateBuilder.BuildMortalPlayer(2, 41, 20, 20, 20, 20, 20);
        var key = definitions ? "definitions" : "entries";
        var identity = definitions ? "resourceKey" : "resourceOwnerId";
        var root = JsonNode.Parse(definitions ? bootstrap.Definitions!.ToCanonicalJson() : bootstrap.State!.ToCanonicalJson())!.AsObject();
        var json = root.ToJsonString();
        switch (scenario)
        {
            case "duplicate-root":
                json = json.Insert(1, "\"schemaVersion\":1,"); break;
            case "duplicate-final-array":
                json = json.Insert(1, $"\"{key}\":[null],"); break;
            case "escaped-row-duplicate":
                string existing = definitions ? "\"\\u0072esourceKey\":\"first\"," : "\"\\u0072esourceKey\":\"first\",";
                json = json.Insert(json.IndexOf("[{", StringComparison.Ordinal) + 2, existing);
                break;
            case "unknown-field":
                root["SchemaVersion"] = 1; json = root.ToJsonString(); break;
            case "missing-schema":
                root.Remove("schemaVersion"); json = root.ToJsonString(); break;
            case "wrong-array":
                root[key] = new JsonObject(); json = root.ToJsonString(); break;
            case "root-and-row-issues":
                root["other"] = 1;
                root[key]!.AsArray().Add(null); json = root.ToJsonString(); break;
            case "trailing": json += "{}"; break;
            case "blank": json = new string(' ', 70_000); break;
            case "array-root": json = "[]"; break;
            case "malformed-array-root": json = "[1,]"; break;
            case "scalar-trailing": json = "true {}"; break;
            case "duplicate-identity":
                root[key]!.AsArray().Add(root[key]![0]!.DeepClone()); json = root.ToJsonString(); break;
            case "confusable-identity":
                var copy = root[key]![0]!.DeepClone().AsObject();
                copy[identity] = copy[identity]!.GetValue<string>().ToUpperInvariant();
                root[key]!.AsArray().Add(copy); json = root.ToJsonString(); break;
            case "bad-number":
                var field = definitions ? "quantum" : "current";
                using (var bad = JsonDocument.Parse("1.00000000000000000000000000000001"))
                    root[key]![0]![field] = JsonNode.Parse(bad.RootElement.GetRawText());
                json = root.ToJsonString(); break;
            case "domain-overrun":
                int limit = definitions ? ResourceMaterializationContract.MaxDefinitions : ResourceMaterializationContract.MaxLiveEntries;
                json = $"{{\"schemaVersion\":1,\"{key}\":[" + string.Join(',', Enumerable.Repeat("null", limit + 1)) + "]}";
                break;
            default: throw new ArgumentOutOfRangeException(nameof(scenario));
        }
        var bytes = Encoding.UTF8.GetBytes(json);
        using var source = new ChunkedStream(bytes, 137);
        if (definitions)
        {
            var expected = ResourceDefinitionCatalog.ParseCanonical(json, false);
            var actual = ResourceDefinitionCatalog.ParseCanonicalStream(source, bytes.LongLength);
            Assert.Null(expected.Catalog);
            Assert.Null(actual.Result.Catalog);
            Assert.Null(actual.Sha256);
            Assert.Equal(Signatures(expected.Issues), Signatures(actual.Result.Issues));
        }
        else
        {
            var expected = ResourceStateContract.ParseCanonical(json, bootstrap.Definitions!, false);
            var actual = ResourceStateContract.ParseCanonicalStream(source, bytes.LongLength, bootstrap.Definitions!);
            Assert.False(expected.IsValid);
            Assert.False(actual.Result.IsValid);
            Assert.Null(actual.Sha256);
            Assert.Equal(Signatures(expected.Issues), Signatures(actual.Result.Issues));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void InvalidUtf8AndRawExtentsCannotAcquireOriginalFingerprint(bool definitions)
    {
        var bootstrap = ResourceBootstrapStateBuilder.BuildMortalPlayer(2, 41, 20, 20, 20, 20, 20);
        var value = Encoding.UTF8.GetBytes(definitions ? bootstrap.Definitions!.ToCanonicalJson() : bootstrap.State!.ToCanonicalJson());
        var malformed = new byte[] { (byte)'{', (byte)'"', 0xc3, 0x28, (byte)'"', (byte)':' , (byte)'0', (byte)'}' };
        using (var input = new ChunkedStream(malformed, 1))
            Assert.Throws<InvalidDataException>(() => Read(input, malformed.LongLength));
        using (var input = new ChunkedStream(value, 13))
            Assert.Throws<InvalidDataException>(() => Read(input, value.LongLength + 1));
        using (var input = new ChunkedStream(value.Concat(new byte[] { (byte)' ' }).ToArray(), 13))
            Assert.Throws<InvalidDataException>(() => Read(input, value.LongLength));

        void Read(Stream input, long length)
        {
            if (definitions) _ = ResourceDefinitionCatalog.ParseCanonicalStream(input, length);
            else _ = ResourceStateContract.ParseCanonicalStream(input, length, bootstrap.Definitions!);
        }
    }

    private static (string? Code, string File, string? Expected, string? Actual)[] Signatures(
        IReadOnlyList<ValidationIssue> issues) => issues.Select(issue =>
            (issue.Code, issue.FilePath, issue.Expected, issue.Actual)).ToArray();

    private sealed class ChunkedStream(byte[] bytes, int maximum) : MemoryStream(bytes)
    {
        public override int Read(byte[] buffer, int offset, int count) =>
            base.Read(buffer, offset, Math.Min(count, maximum));
        public override int Read(Span<byte> buffer) => base.Read(buffer[..Math.Min(buffer.Length, maximum)]);
    }
}
