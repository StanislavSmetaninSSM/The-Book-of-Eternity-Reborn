using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BookOfEternityClient.Configuration;
using BookOfEternityClient.Core;
using BookOfEternityClient.Models;
using BookOfEternityClient.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BookOfEternityClient.Tests;

[Trait("Category", "ProcessIntegration")]
public sealed class SaveArchiveMetadataStreamingTests : IDisposable
{
    private const int FormerLimit = 64 * 1024 * 1024;
    private const string MetadataPath = "save_metadata.json";
    private const string ManifestPath = "save_manifest.json";
    private const string LiveOnly = "lore/metadata-live-only.bin";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "boe-metadata-stream-" + Guid.NewGuid().ToString("N"));
    private readonly FileSystemManager _files;
    private readonly SaveLoadService _service;
    private readonly PortableSaveFixture.CaptureLogger _logger = new();

    public SaveArchiveMetadataStreamingTests()
    {
        Directory.CreateDirectory(_root);
        _files = new FileSystemManager(_root, NullLogger<FileSystemManager>.Instance);
        var state = PortableSaveFixture.Seed(_files);
        _service = new SaveLoadService(_files, state, _logger);
    }

    [Fact]
    public async Task ActualWriterArchiveWithPaddedMetadataAboveFormerLimitListsAndLoads()
    {
        const string description = "Точные метаданные";
        var source = await SaveAsync(description);
        byte[] originalMetadata;
        using (var zip = ZipFile.OpenRead(source))
        using (var input = zip.GetEntry(MetadataPath)!.Open())
        using (var bytes = new MemoryStream())
        {
            await input.CopyToAsync(bytes);
            originalMetadata = bytes.ToArray();
        }
        using (var parsed = JsonDocument.Parse(originalMetadata))
            Assert.Equal(description, parsed.RootElement.GetProperty("description").GetString());
        // Actual valid writer archive, then replace just metadata with the
        // same JSON plus real trailing whitespace and update its SHA claim.
        // This is a separate reader fixture, not writer-large evidence.
        await RewriteMetadataAsync(source, originalMetadata, FormerLimit);
        await VerifyAsync(source, description, large: true, accepted: true);
    }

    [Fact]
    public async Task ActualWriterAndListingPreserveLongDescriptionAboveFormerLimit()
    {
        // A single actual semantic string, not a declared size, padded
        // fixture or fake projection. Typed listing legitimately retains
        // its string; this does not qualify browser display of a huge string.
        var description = string.Create(FormerLimit + 1, 0, (span, _) =>
        {
            span.Fill('x');
            span[^1] = 'Ж';
        });
        var source = await SaveAsync(description);
        await VerifyAsync(source, description, large: true, accepted: true);
    }

    [Fact]
    public async Task ActualMetadataWriterKeepsFormerSerializerAndManifestedBytes()
    {
        var source = await SaveAsync("Метаданные: точный старый формат");
        byte[] actual;
        using (var zip = ZipFile.OpenRead(source))
        using (var input = zip.GetEntry(MetadataPath)!.Open())
        using (var data = new MemoryStream())
        {
            await input.CopyToAsync(data);
            actual = data.ToArray();
        }
        var decoded = Assert.IsType<SaveMetadata>(JsonSerializer.Deserialize<SaveMetadata>(
            actual, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }));
        Assert.Equal("Метаданные: точный старый формат", decoded.Description);
        Assert.Equal(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(decoded, SharedJsonOptions.PrettyCamelCaseUnsafeRelaxed)), actual);
        await VerifyAsync(source, decoded.Description, large: false, accepted: true);
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(1, false)]
    [InlineData(0, true)]
    public async Task MetadataListingRefusesInconsistentExpandedLengthOrCrc(int delta, bool corruptCrc)
    {
        var source = await SaveAsync("ordinary");
        byte[] raw;
        using (var zip = ZipFile.OpenRead(source))
        using (var input = zip.GetEntry(MetadataPath)!.Open())
        using (var data = new MemoryStream())
        {
            await input.CopyToAsync(data);
            raw = data.ToArray();
        }
        // Complete valid JSON plus one actual whitespace byte. Independent
        // writer-compatible manifested digest and CRC precede the deliberate
        // central claim mutation; the listing reader must not trust the
        // platform's clipped deflate view.
        await RewriteMetadataAsync(source, raw, trailingSpaces: 1);
        ChangeMetadataCentralClaim(source, delta, corruptCrc);
        Assert.Empty(await _service.GetAvailableSavesAsync("saves/manual_saves"));
        string expected = delta > 0 ? "advertised expanded length" : "declared ZIP CRC-32";
        Assert.Contains(_logger.Errors, error => error.ToString().Contains(expected, StringComparison.Ordinal));
    }

    private static void ChangeMetadataCentralClaim(string source, int delta, bool corruptCrc)
    {
        var bytes = File.ReadAllBytes(source);
        var eocd = bytes.AsSpan(bytes.Length - 22);
        Assert.Equal(0x06054b50u, BinaryPrimitives.ReadUInt32LittleEndian(eocd));
        Assert.Equal((ushort)0, BinaryPrimitives.ReadUInt16LittleEndian(eocd[20..]));
        int cursor = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(eocd[16..]));
        int count = BinaryPrimitives.ReadUInt16LittleEndian(eocd[10..]);
        for (var i = 0; i < count; i++)
        {
            var central = bytes.AsSpan(cursor, 46);
            Assert.Equal(0x02014b50u, BinaryPrimitives.ReadUInt32LittleEndian(central));
            int nameLength = BinaryPrimitives.ReadUInt16LittleEndian(central[28..]);
            if (Encoding.UTF8.GetString(bytes.AsSpan(cursor + 46, nameLength)) == MetadataPath)
            {
                uint length = BinaryPrimitives.ReadUInt32LittleEndian(central[24..]);
                BinaryPrimitives.WriteUInt32LittleEndian(central[24..], checked((uint)((long)length + delta)));
                if (corruptCrc)
                    BinaryPrimitives.WriteUInt32LittleEndian(central[16..],
                        BinaryPrimitives.ReadUInt32LittleEndian(central[16..]) ^ 1u);
                File.WriteAllBytes(source, bytes);
                return;
            }
            cursor += 46 + nameLength + BinaryPrimitives.ReadUInt16LittleEndian(central[30..]) +
                BinaryPrimitives.ReadUInt16LittleEndian(central[32..]);
        }
        throw new InvalidDataException("The actual metadata entry was not found.");
    }

    [Theory]
    [InlineData("compatible-bom-case-last-duplicate", true)]
    [InlineData("malformed", false)]
    [InlineData("trailing-json", false)]
    [InlineData("wrong-type", false)]
    public async Task MetadataListingRetainsExistingSerializerContract(string scenario, bool accepted)
    {
        var source = await SaveAsync("ordinary");
        string text = scenario switch
        {
            "compatible-bom-case-last-duplicate" =>
                "\uFEFF{\"unknown\":{\"rows\":[1,2]},\"saveName\":\"metadata-stream\"," +
                "\"DESCRIPTION\":\"first\",\"description\":\"Точно\",\"turnNumber\":17}",
            "malformed" => "{\"saveName\":",
            "trailing-json" => "{\"saveName\":\"metadata-stream\"}{}",
            "wrong-type" => "{\"saveName\":\"metadata-stream\",\"description\":17}",
            _ => throw new ArgumentOutOfRangeException(nameof(scenario))
        };
        await RewriteMetadataAsync(source, Encoding.UTF8.GetBytes(text), 0);
        if (accepted)
        {
            var listed = Assert.Single(await _service.GetAvailableSavesAsync("saves/manual_saves"));
            Assert.Equal(17, listed.Metadata!.TurnNumber);
            Assert.Equal("Точно", listed.Metadata.Description);
            await VerifyAsync(source, "Точно", large: false, accepted: true);
        }
        else
        {
            // Listing validates typed metadata; ordinary Load has always
            // treated manifested metadata as payload and does not use its
            // presentation fields as canonical state authority.
            Assert.Empty(await _service.GetAvailableSavesAsync("saves/manual_saves"));
        }
    }

    private async Task<string> SaveAsync(string description)
    {
        Assert.True(await _service.SaveGameAsync("metadata-stream", description),
            string.Join(Environment.NewLine, _logger.Errors.Select(error => error.ToString())));
        return Assert.Single(Directory.GetFiles(_files.ResolvePath("saves/manual_saves"), "*.zip"));
    }

    private static async Task RewriteMetadataAsync(string source, byte[] replacement, long trailingSpaces)
    {
        var temporary = source + ".owned-rewrite";
        using (var original = ZipFile.OpenRead(source))
        using (var output = ZipFile.Open(temporary, ZipArchiveMode.Create))
        {
            JsonObject manifest;
            await using (var manifestInput = original.GetEntry(ManifestPath)!.Open())
                manifest = Assert.IsType<JsonObject>(await JsonNode.ParseAsync(manifestInput));
            var row = Assert.Single(manifest["entries"]!.AsArray(), entry =>
                entry!["path"]!.GetValue<string>() == MetadataPath)!.AsObject();
            foreach (var entry in original.Entries)
            {
                if (entry.FullName is MetadataPath or ManifestPath) continue;
                await using var input = entry.Open();
                await using var target = output.CreateEntry(entry.FullName).Open();
                await input.CopyToAsync(target);
            }
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var target = output.CreateEntry(MetadataPath).Open())
            {
                await target.WriteAsync(replacement);
                hash.AppendData(replacement);
                var block = new byte[64 * 1024];
                Array.Fill(block, (byte)' ');
                for (var remaining = trailingSpaces; remaining > 0;)
                {
                    int count = (int)Math.Min(block.Length, remaining);
                    await target.WriteAsync(block.AsMemory(0, count));
                    hash.AppendData(block, 0, count);
                    remaining -= count;
                }
            }
            row["length"] = replacement.LongLength + trailingSpaces;
            row["sha256"] = Convert.ToHexString(hash.GetHashAndReset());
            await using (var target = output.CreateEntry(ManifestPath).Open())
                await target.WriteAsync(Encoding.UTF8.GetBytes(manifest.ToJsonString()));
        }
        // Both names are a single test-owned original/rewrite, never a
        // live player file or a fixture outside this test's root.
        File.Move(temporary, source, overwrite: true);
    }

    private async Task VerifyAsync(string source, string expectedDescription, bool large, bool accepted)
    {
        string metadataHash;
        long metadataLength;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        using (var zip = ZipFile.OpenRead(source))
        {
            var entry = Assert.IsType<ZipArchiveEntry>(zip.GetEntry(MetadataPath));
            metadataLength = entry.Length;
            if (large) Assert.True(metadataLength > FormerLimit);
            await using (var data = entry.Open())
                metadataHash = Convert.ToHexString(await SHA256.HashDataAsync(data));
            using var manifestInput = zip.GetEntry(ManifestPath)!.Open();
            using var manifest = await JsonDocument.ParseAsync(manifestInput);
            var row = Assert.Single(manifest.RootElement.GetProperty("entries").EnumerateArray(), entry =>
                entry.GetProperty("path").GetString() == MetadataPath);
            Assert.Equal(metadataLength, row.GetProperty("length").GetInt64());
            Assert.Equal(metadataHash, row.GetProperty("sha256").GetString(), ignoreCase: true);
        }
        var archiveHash = await HashFileAsync(source);
        Exception? rawFailure;
        using (var stream = File.OpenRead(source))
            rawFailure = Record.Exception(() => SaveLoadService.ValidateTrustedArchiveBeforeMaterialization(stream));
        var listing = await _service.GetAvailableSavesAsync("saves/manual_saves");
        Report("list");
        var generation = File.ReadAllBytes(_files.SessionGenerationPath);
        await _files.WriteFileAtomicAsync(LiveOnly, "old live");
        Assert.False(_files.FileExists(MetadataPath));
        var freshFiles = new FileSystemManager(_root, NullLogger<FileSystemManager>.Instance);
        var freshState = new StateManager(freshFiles, new(), NullLogger<StateManager>.Instance);
        var fresh = new SaveLoadService(freshFiles, freshState, _logger);
        var loaded = await fresh.LoadGameWithOutcomeAsync(source);
        Report("load");
        Console.WriteLine($"SAVE_METADATA_STREAM actualLength={metadataLength} raw={rawFailure?.Message ?? "accepted"} " +
            $"listed={listing.Count} disposition={loaded.Disposition} failure={loaded.Failure?.Message}");
        if (loaded.Disposition == LoadReplacementDisposition.NotLoaded)
        {
            Assert.Equal("old live", await freshFiles.ReadFileAsync(LiveOnly));
            Assert.Equal(generation, File.ReadAllBytes(freshFiles.SessionGenerationPath));
            Assert.False(freshFiles.FileExists(MetadataPath));
        }
        Assert.False(File.Exists(freshFiles.ActiveLoadTransactionJournalPath));
        Assert.Equal(archiveHash, await HashFileAsync(source));
        if (!accepted) return;
        Assert.Null(rawFailure);
        var info = Assert.Single(listing);
        Assert.Equal(source, Path.GetFullPath(info.FileName));
        Assert.Equal("metadata-stream", info.Metadata!.SaveName);
        Assert.True(string.Equals(expectedDescription, info.Metadata.Description, StringComparison.Ordinal),
            "The complete original metadata description was not preserved.");
        Assert.Equal(LoadReplacementDisposition.Committed, loaded.Disposition);
        Assert.Null(loaded.Failure);
        Assert.False(loaded.NeedsFollowUp);
        Assert.False(loaded.ContinuationBlocked);
        Assert.NotNull(loaded.EstablishedGeneration);
        Assert.False(generation.AsSpan().SequenceEqual(File.ReadAllBytes(freshFiles.SessionGenerationPath)));
        Assert.False(freshFiles.FileExists(LiveOnly));
        var restored = freshFiles.ResolvePath(MetadataPath);
        Assert.Equal(metadataLength, new FileInfo(restored).Length);
        Assert.Equal(metadataHash, await HashFileAsync(restored));
        Report("restored");

        void Report(string phase) =>
            Console.WriteLine($"SAVE_METADATA_STREAM phase={phase} elapsedMs={clock.ElapsedMilliseconds} " +
                $"sampledWorkingSet={Environment.WorkingSet}");
    }

    private static async Task<string> HashFileAsync(string path)
    {
        await using var input = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(input));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }
}
