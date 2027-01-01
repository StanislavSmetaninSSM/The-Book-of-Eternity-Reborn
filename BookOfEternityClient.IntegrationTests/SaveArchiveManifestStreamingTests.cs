using System.IO.Compression;
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BookOfEternityClient.Configuration;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BookOfEternityClient.Tests;

[Trait("Category", "ProcessIntegration")]
public sealed class SaveArchiveManifestStreamingTests : IDisposable
{
    private const long FormerManifestLimit = 4L * 1024 * 1024;
    private const string ManifestPath = "save_manifest.json";
    private const string FixturePath = "lore/manifest-stream-fixture.bin";
    private const string LiveOnly = "lore/manifest-live-only.bin";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "boe-manifest-stream-" + Guid.NewGuid().ToString("N"));
    private readonly FileSystemManager _files;
    private readonly SaveLoadService _service;
    private readonly PortableSaveFixture.CaptureLogger _logger = new();

    public SaveArchiveManifestStreamingTests()
    {
        Directory.CreateDirectory(_root);
        _files = new FileSystemManager(_root, NullLogger<FileSystemManager>.Instance);
        var state = PortableSaveFixture.Seed(_files);
        _service = new SaveLoadService(_files, state, _logger);
    }

    [Fact]
    public async Task ActualArchiveWithValidPaddedManifestAboveFormerLimitLoadsExactly()
    {
        var source = await MakeSourceAsync();
        var originalRows = ReadManifest(source);
        // This is deliberately a real writer archive with a subsequently
        // padded manifest, not proof that the writer naturally emits >4MiB.
        // Retain exactly its original manifested rows and bytes.
        await RewriteManifestAsync(source, originalRows.ToJsonString(), padded: true, bom: true);
        using (var archive = ZipFile.OpenRead(source))
        {
            var manifestEntry = archive.GetEntry(ManifestPath)!;
            Assert.True(manifestEntry.Length > FormerManifestLimit);
            using var input = manifestEntry.Open();
            using var reader = new StreamReader(input, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            var independent = JsonNode.Parse(await reader.ReadToEndAsync());
            Assert.True(JsonNode.DeepEquals(originalRows, independent));
            foreach (var row in originalRows["entries"]!.AsArray())
            {
                var name = row!["path"]!.GetValue<string>();
                var entry = Assert.IsType<ZipArchiveEntry>(archive.GetEntry(name));
                Assert.Equal(row["length"]!.GetValue<long>(), entry.Length);
                await using var bytes = entry.Open();
                Assert.Equal(row["sha256"]!.GetValue<string>(),
                    Convert.ToHexString(await SHA256.HashDataAsync(bytes)), ignoreCase: true);
            }
        }
        await VerifyLoadAsync(source, accepted: true, expectRawAdmission: true);
    }

    [Fact]
    public async Task ActualWriterManifestBytesMatchFormerSerializerFormat()
    {
        await _files.WriteFileAtomicAsync("lore/имя-файла.bin", "данные");
        var source = await MakeSourceAsync();
        byte[] actual;
        using (var zip = ZipFile.OpenRead(source))
        using (var input = zip.GetEntry(ManifestPath)!.Open())
        using (var result = new MemoryStream())
        {
            await input.CopyToAsync(result);
            actual = result.ToArray();
        }
        // Old writer path was Serialize(record, same options), followed by
        // Encoding.UTF8.GetBytes, including Unicode and indented row order.
        var options = new JsonSerializerOptions(SharedJsonOptions.PrettyCamelCaseUnsafeRelaxed)
            { PropertyNameCaseInsensitive = true };
        var decoded = Assert.IsType<ParityManifest>(JsonSerializer.Deserialize<ParityManifest>(actual, options));
        Assert.Contains(decoded.Entries, entry => entry.Path == "lore/имя-файла.bin");
        Assert.Equal(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(decoded, options)), actual);
        await VerifyLoadAsync(source, accepted: true, expectRawAdmission: true);
    }

    [Fact]
    public async Task InvalidUtf8InUnknownStringDoesNotBecomeAcceptedAuthority()
    {
        var source = await MakeSourceAsync();
        var text = ReadManifest(source).ToJsonString();
        using (var archive = ZipFile.Open(source, ZipArchiveMode.Update))
        {
            archive.GetEntry(ManifestPath)!.Delete();
            await using var target = archive.CreateEntry(ManifestPath).Open();
            await target.WriteAsync(Encoding.UTF8.GetBytes("{\"extra\":\""));
            await target.WriteAsync(new byte[] { 0xff });
            await target.WriteAsync(Encoding.UTF8.GetBytes("\"," + text[1..]));
        }
        await VerifyLoadAsync(source, accepted: false, expectRawAdmission: true);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public async Task ManifestActualDecompressedLengthMustMatchEvenAfterCompleteJson(int delta)
    {
        var source = await MakeSourceAsync();
        await RewriteManifestAsync(source, ReadManifest(source).ToJsonString() + " ", padded: false, bom: false);
        // Change only the ordinary central entry's declared expanded byte
        // value. The real payload is still the same complete JSON followed
        // by one whitespace byte, with actual compressed extent intact.
        ChangeManifestDeclaredLength(source, delta);
        await VerifyLoadAsync(source, accepted: false, expectRawAdmission: true,
            // The observed .NET deflate view clips a too-short central
            // length, concealing the final whitespace. Its original CRC
            // still witnesses the mismatch; too-long length reaches EOF.
            expectedFailureFragment: delta < 0 ? "declared ZIP CRC-32" : "did not match its advertised expanded length");
    }

    [Fact]
    public async Task ManifestCrcMismatchAfterCompleteJsonIsRefused()
    {
        var source = await MakeSourceAsync();
        ChangeManifestDeclaredLength(source, delta: 0, corruptCrc: true);
        await VerifyLoadAsync(source, accepted: false, expectRawAdmission: true,
            expectedFailureFragment: "declared ZIP CRC-32");
    }

    private static void ChangeManifestDeclaredLength(string source, int delta, bool corruptCrc = false)
    {
        var bytes = File.ReadAllBytes(source);
        var eocd = bytes.AsSpan(bytes.Length - 22);
        Assert.Equal(0x06054b50u, BinaryPrimitives.ReadUInt32LittleEndian(eocd));
        Assert.Equal((ushort)0, BinaryPrimitives.ReadUInt16LittleEndian(eocd[20..]));
        int cursor = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(eocd[16..]));
        int count = BinaryPrimitives.ReadUInt16LittleEndian(eocd[10..]);
        bool found = false;
        for (var i = 0; i < count; i++)
        {
            var central = bytes.AsSpan(cursor, 46);
            Assert.Equal(0x02014b50u, BinaryPrimitives.ReadUInt32LittleEndian(central));
            int nameLength = BinaryPrimitives.ReadUInt16LittleEndian(central[28..]);
            if (Encoding.UTF8.GetString(bytes.AsSpan(cursor + 46, nameLength)) == ManifestPath)
            {
                var actualLength = BinaryPrimitives.ReadUInt32LittleEndian(central[24..]);
                Assert.True(actualLength > 1 && actualLength < uint.MaxValue);
                BinaryPrimitives.WriteUInt32LittleEndian(central[24..], checked((uint)((long)actualLength + delta)));
                if (corruptCrc)
                    BinaryPrimitives.WriteUInt32LittleEndian(central[16..],
                        BinaryPrimitives.ReadUInt32LittleEndian(central[16..]) ^ 1u);
                found = true;
                break;
            }
            cursor += 46 + nameLength + BinaryPrimitives.ReadUInt16LittleEndian(central[30..]) +
                BinaryPrimitives.ReadUInt16LittleEndian(central[32..]);
        }
        Assert.True(found);
        File.WriteAllBytes(source, bytes);
    }

    private sealed record ParityManifest(int SchemaVersion, string Algorithm, IReadOnlyList<ParityManifestEntry> Entries);
    private sealed record ParityManifestEntry(string Path, long Length, string Sha256);

    [Theory]
    [InlineData("compatible-order-and-unknowns", true)]
    [InlineData("large-unknown-token-and-following-row", true)]
    [InlineData("root-case-duplicate", false)]
    [InlineData("root-escape-duplicate", false)]
    [InlineData("row-case-duplicate", false)]
    [InlineData("unknown-nested-duplicate", false)]
    [InlineData("large-token-nested-duplicate", false)]
    [InlineData("wrong-schema", false)]
    [InlineData("wrong-length", false)]
    [InlineData("wrong-length-type", false)]
    [InlineData("wrong-hash", false)]
    [InlineData("missing-claim", false)]
    [InlineData("extra-claim", false)]
    [InlineData("trailing-json", false)]
    [InlineData("truncated-json", false)]
    public async Task OriginalManifestCompatibilityAndStrictClaimsRemainExact(string scenario, bool accepted)
    {
        var source = await MakeSourceAsync();
        var manifest = ReadManifest(source);
        var rows = manifest["entries"]!.AsArray();
        var original = Assert.IsType<JsonObject>(rows[0]);
        var text = manifest.ToJsonString();
        switch (scenario)
        {
            case "compatible-order-and-unknowns":
                // Preserve original decoded keys, case-insensitive schema
                // matching, arbitrary property order and unknown nested values.
                var reversedRows = new JsonArray(rows.Select(row =>
                    (JsonNode?)new JsonObject(row!.AsObject().Reverse()
                        .Select(property => KeyValuePair.Create(property.Key.ToUpperInvariant(),
                            property.Value?.DeepClone())))).ToArray());
                text = new JsonObject
                {
                    ["ENTRIES"] = reversedRows,
                    ["extra"] = new JsonObject { ["outer"] = new JsonArray(new JsonObject { ["inner"] = 7 }) },
                    ["ALGORITHM"] = manifest["algorithm"]!.DeepClone(),
                    ["SCHEMAVERSION"] = manifest["schemaVersion"]!.DeepClone()
                }.ToJsonString();
                break;
            case "root-case-duplicate":
                text = text.Insert(1, "\"SCHEMAVERSION\":1,");
                break;
            case "large-unknown-token-and-following-row":
                // Cross several actual I/O blocks within a single string,
                // then parse the complete original fields from the tail.
                text = text.Insert(1, "\"extra\":" + JsonSerializer.Serialize(new string('Ж', 90_000)) + ",");
                break;
            case "root-escape-duplicate":
                text = text.Insert(1, "\"schema\\u0056ersion\":1,");
                break;
            case "row-case-duplicate":
                var index = text.IndexOf(original.ToJsonString(), StringComparison.Ordinal);
                Assert.True(index >= 0);
                text = text.Insert(index + 1, "\"PATH\":" + original["path"]!.ToJsonString() + ",");
                break;
            case "unknown-nested-duplicate":
                text = text.Insert(1, "\"extra\":{\"nested\":[{\"value\":1,\"VALUE\":1}]},");
                break;
            case "large-token-nested-duplicate":
                text = text.Insert(1, "\"extra\":{\"nested\":[{\"value\":" +
                    JsonSerializer.Serialize(new string('Ж', 90_000)) + ",\"VALUE\":1}]},");
                break;
            case "wrong-schema":
                manifest["schemaVersion"] = 2;
                text = manifest.ToJsonString();
                break;
            case "wrong-length":
                original["length"] = original["length"]!.GetValue<long>() + 1;
                text = manifest.ToJsonString();
                break;
            case "wrong-length-type":
                original["length"] = original["length"]!.GetValue<long>().ToString(System.Globalization.CultureInfo.InvariantCulture);
                text = manifest.ToJsonString();
                break;
            case "wrong-hash":
                original["sha256"] = new string('0', 64);
                text = manifest.ToJsonString();
                break;
            case "missing-claim":
                rows.RemoveAt(0);
                text = manifest.ToJsonString();
                break;
            case "extra-claim":
                rows.Add(new JsonObject { ["path"] = "lore/nonexistent.bin", ["length"] = 0, ["sha256"] = new string('0', 64) });
                text = manifest.ToJsonString();
                break;
            case "trailing-json":
                text += "{}";
                break;
            case "truncated-json":
                text = text[..^1];
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(scenario));
        }
        await RewriteManifestAsync(source, text, padded: false, bom: accepted);
        await VerifyLoadAsync(source, accepted, expectRawAdmission: true);
    }

    private async Task<string> MakeSourceAsync()
    {
        await _files.WriteFileAtomicAsync(FixturePath, "точные байты");
        Assert.True(await _service.SaveGameAsync("manifest-stream", "fixture"),
            string.Join(Environment.NewLine, _logger.Errors.Select(failure => failure.ToString())));
        return Assert.Single(Directory.GetFiles(_files.ResolvePath("saves/manual_saves"), "*.zip"));
    }

    private static JsonObject ReadManifest(string path)
    {
        using var archive = ZipFile.OpenRead(path);
        using var input = archive.GetEntry(ManifestPath)!.Open();
        return Assert.IsType<JsonObject>(JsonNode.Parse(input));
    }

    private static async Task RewriteManifestAsync(string source, string text, bool padded, bool bom)
    {
        using var archive = ZipFile.Open(source, ZipArchiveMode.Update);
        archive.GetEntry(ManifestPath)!.Delete();
        await using var target = archive.CreateEntry(ManifestPath, CompressionLevel.Optimal).Open();
        if (bom) await target.WriteAsync(new byte[] { 0xef, 0xbb, 0xbf });
        if (padded)
        {
            var block = Enumerable.Repeat((byte)' ', 64 * 1024).ToArray();
            for (long remaining = FormerManifestLimit; remaining > 0; remaining -= block.Length)
                await target.WriteAsync(block);
        }
        await target.WriteAsync(Encoding.UTF8.GetBytes(text));
    }

    private async Task VerifyLoadAsync(string source, bool accepted, bool expectRawAdmission,
        string? expectedFailureFragment = null)
    {
        var beforeGeneration = File.ReadAllBytes(_files.SessionGenerationPath);
        var fixtureHash = await HashAsync(_files.ResolvePath(FixturePath));
        var archiveHash = await HashAsync(source);
        Exception? rawFailure;
        using (var stream = File.OpenRead(source))
            rawFailure = Record.Exception(() => SaveLoadService.ValidateTrustedArchiveBeforeMaterialization(stream));
        var listing = await _service.GetAvailableSavesAsync("saves/manual_saves");
        _files.DeleteFile(FixturePath);
        await _files.WriteFileAtomicAsync(LiveOnly, "old live");
        var freshFiles = new FileSystemManager(_root, NullLogger<FileSystemManager>.Instance);
        var state = new StateManager(freshFiles, new(), NullLogger<StateManager>.Instance);
        var fresh = new SaveLoadService(freshFiles, state, _logger);
        var loaded = await fresh.LoadGameWithOutcomeAsync(source);
        Console.WriteLine($"MANIFEST_STREAM raw={rawFailure?.Message ?? "accepted"} listed={listing.Count} " +
            $"disposition={loaded.Disposition} failure={loaded.Failure?.Message}");
        // Real expected RED reaches all three operations before assertions.
        // Any pre-publication refusal must retain exact original generation.
        if (loaded.Disposition == LoadReplacementDisposition.NotLoaded)
        {
            Assert.Equal(beforeGeneration, File.ReadAllBytes(freshFiles.SessionGenerationPath));
            Assert.Equal("old live", await freshFiles.ReadFileAsync(LiveOnly));
            Assert.False(freshFiles.FileExists(FixturePath));
        }
        Assert.False(File.Exists(freshFiles.ActiveLoadTransactionJournalPath));
        Assert.Equal(archiveHash, await HashAsync(source));
        if (expectRawAdmission) Assert.Null(rawFailure);
        Assert.Single(listing); // list is metadata, not semantic Load verdict
        if (!accepted)
        {
            Assert.Equal(LoadReplacementDisposition.NotLoaded, loaded.Disposition);
            Assert.NotNull(loaded.Failure);
            if (expectedFailureFragment != null)
                Assert.Contains(expectedFailureFragment, loaded.Failure.ToString());
            Assert.False(loaded.ContinuationBlocked);
            return;
        }
        Assert.Equal(LoadReplacementDisposition.Committed, loaded.Disposition);
        Assert.Null(loaded.Failure);
        Assert.False(loaded.NeedsFollowUp);
        Assert.False(loaded.ContinuationBlocked);
        Assert.NotNull(loaded.EstablishedGeneration);
        Assert.False(beforeGeneration.AsSpan().SequenceEqual(File.ReadAllBytes(freshFiles.SessionGenerationPath)));
        Assert.False(freshFiles.FileExists(LiveOnly));
        Assert.Equal(fixtureHash, await HashAsync(freshFiles.ResolvePath(FixturePath)));
    }

    private static async Task<string> HashAsync(string path)
    {
        await using var stream = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }
}
