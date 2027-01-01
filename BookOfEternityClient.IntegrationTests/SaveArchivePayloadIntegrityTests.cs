using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BookOfEternityClient.Tests;

[Trait("Category", "ProcessIntegration")]
public sealed class SaveArchivePayloadIntegrityTests : IDisposable
{
    private const string SoulPath = "game_state/meta/soul_state.json";
    private const string BinaryPath = "lore/payload-integrity-fixture.bin";
    private const string ManifestPath = "save_manifest.json";
    private const string LiveOnly = "lore/payload-integrity-live-only.bin";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "boe-payload-integrity-" + Guid.NewGuid().ToString("N"));
    private readonly FileSystemManager _files;
    private readonly SaveLoadService _service;
    private readonly PortableSaveFixture.CaptureLogger _logger = new();

    public SaveArchivePayloadIntegrityTests()
    {
        Directory.CreateDirectory(_root);
        _files = new FileSystemManager(_root, NullLogger<FileSystemManager>.Instance);
        var state = PortableSaveFixture.Seed(_files);
        _service = new SaveLoadService(_files, state, _logger);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task OriginalManifestedPayloadCannotHideChangedZipLengthOrCrc(bool soul, bool crcOnly)
    {
        var target = soul ? SoulPath : BinaryPath;
        byte[] original;
        if (soul)
        {
            // A valid canonical soul JSON with real trailing whitespace. A
            // clipped single space still leaves a valid original root.
            original = Encoding.UTF8.GetBytes(
                "{\"soulName\":\"Проверка\",\"currentRealm\":\"Mortal World\",\"currentIncarnation\":1}" +
                new string(' ', 4096));
        }
        else
        {
            original = Enumerable.Repeat((byte)'x', 4097).ToArray();
            original[^1] = 0x7f;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(_files.ResolvePath(target))!);
        File.WriteAllBytes(_files.ResolvePath(target), original);
        Assert.True(await _service.SaveGameAsync("payload-integrity", "fixture"),
            string.Join(Environment.NewLine, _logger.Errors.Select(failure => failure.ToString())));
        var source = Assert.Single(Directory.GetFiles(_files.ResolvePath("saves/manual_saves"), "*.zip"));
        var originalCrc = await ConfirmActualEntryAsync(source, target, original);
        byte[] visible = crcOnly ? original : original[..^1];
        if (!crcOnly)
        {
            // Match the manifest's SHA and length to the short visible
            // prefix, leaving the actual payload and original CRC intact.
            // This isolates stored ZIP integrity independently of the
            // SHA check on the exposed decompression stream.
            using var archive = ZipFile.Open(source, ZipArchiveMode.Update);
            var entry = Assert.IsType<ZipArchiveEntry>(archive.GetEntry(ManifestPath));
            JsonObject manifest;
            using (var input = entry.Open())
                manifest = Assert.IsType<JsonObject>(JsonNode.Parse(input));
            var claim = Assert.Single(manifest["entries"]!.AsArray(), row =>
                row!["path"]!.GetValue<string>() == target)!.AsObject();
            claim["length"] = visible.LongLength;
            claim["sha256"] = Convert.ToHexString(SHA256.HashData(visible));
            entry.Delete();
            using var output = archive.CreateEntry(ManifestPath).Open();
            output.Write(Encoding.UTF8.GetBytes(manifest.ToJsonString()));
        }
        Assert.Equal(originalCrc, await ConfirmActualEntryAsync(source, target, original));
        MutateCentralClaim(source, target, crcOnly);
        using (var archive = ZipFile.OpenRead(source))
        {
            var entry = Assert.IsType<ZipArchiveEntry>(archive.GetEntry(target));
            Assert.Equal(visible.LongLength, entry.Length);
            Assert.Equal(crcOnly ? originalCrc ^ 1u : originalCrc, entry.Crc32);
            using var result = new MemoryStream();
            await using (var data = entry.Open()) await data.CopyToAsync(result);
            // Demonstrate the actual platform-exposed bytes, not a guessed
            // declaration: the short entry view is the visible prefix.
            Assert.Equal(visible, result.ToArray());
            using var manifestInput = archive.GetEntry(ManifestPath)!.Open();
            var manifest = Assert.IsType<JsonObject>(JsonNode.Parse(manifestInput));
            var row = Assert.Single(manifest["entries"]!.AsArray(), item =>
                item!["path"]!.GetValue<string>() == target)!.AsObject();
            Assert.Equal(visible.LongLength, row["length"]!.GetValue<long>());
            Assert.Equal(Convert.ToHexString(SHA256.HashData(visible)), row["sha256"]!.GetValue<string>(), ignoreCase: true);
        }

        var archiveHash = await HashFileAsync(source);
        var generation = File.ReadAllBytes(_files.SessionGenerationPath);
        await _files.WriteFileAtomicAsync(LiveOnly, "old live");
        var before = await HashFileAsync(_files.ResolvePath(target));
        using (var stream = File.OpenRead(source))
            SaveLoadService.ValidateTrustedArchiveBeforeMaterialization(stream);
        Assert.Single(await _service.GetAvailableSavesAsync("saves/manual_saves"));
        var freshFiles = new FileSystemManager(_root, NullLogger<FileSystemManager>.Instance);
        var state = new StateManager(freshFiles, new(), NullLogger<StateManager>.Instance);
        var fresh = new SaveLoadService(freshFiles, state, _logger);
        var loaded = await fresh.LoadGameWithOutcomeAsync(source);
        Console.WriteLine($"PAYLOAD_CRC soul={soul} crcOnly={crcOnly} disposition={loaded.Disposition} failure={loaded.Failure?.Message}");
        Assert.Equal(archiveHash, await HashFileAsync(source));
        Assert.Equal(LoadReplacementDisposition.NotLoaded, loaded.Disposition);
        Assert.NotNull(loaded.Failure);
        Assert.Contains("declared ZIP CRC-32", loaded.Failure.ToString(), StringComparison.Ordinal);
        Assert.Equal(generation, File.ReadAllBytes(freshFiles.SessionGenerationPath));
        Assert.Equal("old live", await freshFiles.ReadFileAsync(LiveOnly));
        Assert.Equal(before, await HashFileAsync(freshFiles.ResolvePath(target)));
        Assert.False(File.Exists(freshFiles.ActiveLoadTransactionJournalPath));
        Assert.False(loaded.ContinuationBlocked);
    }

    private static async Task<uint> ConfirmActualEntryAsync(string source, string target, byte[] original)
    {
        using var archive = ZipFile.OpenRead(source);
        var entry = Assert.IsType<ZipArchiveEntry>(archive.GetEntry(target));
        Assert.Equal(original.LongLength, entry.Length);
        Assert.True(entry.CompressedLength < entry.Length);
        using var result = new MemoryStream();
        await using (var input = entry.Open()) await input.CopyToAsync(result);
        Assert.Equal(original, result.ToArray());
        return entry.Crc32;
    }

    private static void MutateCentralClaim(string source, string target, bool crcOnly)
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
            if (Encoding.UTF8.GetString(bytes.AsSpan(cursor + 46, nameLength)) == target)
            {
                if (crcOnly)
                    BinaryPrimitives.WriteUInt32LittleEndian(central[16..],
                        BinaryPrimitives.ReadUInt32LittleEndian(central[16..]) ^ 1u);
                else
                    BinaryPrimitives.WriteUInt32LittleEndian(central[24..],
                        BinaryPrimitives.ReadUInt32LittleEndian(central[24..]) - 1);
                File.WriteAllBytes(source, bytes);
                return;
            }
            cursor += 46 + nameLength + BinaryPrimitives.ReadUInt16LittleEndian(central[30..]) +
                BinaryPrimitives.ReadUInt16LittleEndian(central[32..]);
        }
        throw new InvalidDataException("The actual target central entry was not found.");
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
