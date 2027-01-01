using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BookOfEternityClient.Tests;

[Trait("Category", "ProcessIntegration")]
public sealed class SaveArchiveRemainingOwnerStreamingTests : IDisposable
{
    private const string Inventory = InventoryEquipmentService.ItemsPath;
    private const string Index = MortalItemIdentityState.StatePath;
    private const string Authority = CanonicalResourceOwnerAuthorityComposer.AuthorityPath;
    private const string Profiles = AfterlifeEntityProfileState.StatePath;
    private const string Abode = ShiningAbodeState.StatePath;
    private const string NpcCore = NpcCoreChangesContract.NpcCorePath;
    private const string ItemId = "itm_long_inventory_fixture";
    private const string LiveOnly = "lore/inventory-stream-old-live.bin";
    private const long FormerEntryLimit = 64L * 1024 * 1024;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "boe-save-inventory-" + Guid.NewGuid().ToString("N"));
    private readonly FileSystemManager _files;
    private readonly StateManager _state;
    private readonly PortableSaveFixture.CaptureLogger _logger = new();

    public SaveArchiveRemainingOwnerStreamingTests()
    {
        Directory.CreateDirectory(_root);
        _files = new FileSystemManager(_root, NullLogger<FileSystemManager>.Instance);
        _state = PortableSaveFixture.Seed(_files);
    }

    [Fact]
    public Task ActualWriterSmallInlineReadableItemLoadsWithExactOwner() => VerifyAsync(2, false);

    [Fact]
    public Task ActualWriterLargeInlineReadableItemLoadsWithExactOwner() => VerifyAsync(5_000, true);

    [Fact]
    public async Task ActualWriterArchiveWithLargeEquivalentOwnerAuthorityLayoutLoads()
    {
        await SeedAsync(2, false);
        await AssertCurrentCanonicalAsync(_files);
        var service = new SaveLoadService(_files, _state, _logger);
        Assert.True(await service.SaveGameAsync("authority-layout", "Canonical resource owner authority"));
        var path = CanonicalResourceOwnerAuthorityComposer.AuthorityPath;
        var archivePath = Assert.Single(Directory.GetFiles(_files.ResolvePath("saves/manual_saves"), "*.zip"));
        var liveAuthorityHash = await HashFileAsync(_files.ResolvePath(path));
        var inventoryHash = await HashFileAsync(_files.ResolvePath(Inventory));
        var indexHash = await HashFileAsync(_files.ResolvePath(Index));
        string authorityHash;
        long authorityLength;
        using (var archive = ZipFile.Open(archivePath, ZipArchiveMode.Update))
        {
            var original = archive.GetEntry(path)!;
            string text;
            using (var input = original.Open())
            using (var reader = new StreamReader(input, new UTF8Encoding(false, true)))
                text = reader.ReadToEnd();
            Assert.True(JsonNode.DeepEquals(JsonNode.Parse(text), JsonNode.Parse((await _files.ReadFileAsync(path))!)));
            var manifestEntry = archive.GetEntry("save_manifest.json")!;
            JsonObject manifest;
            using (var input = manifestEntry.Open())
                manifest = JsonNode.Parse(input)!.AsObject();
            original.Delete();
            manifestEntry.Delete();

            // Ordinary Save intentionally recomposes authority. This is an
            // externally valid layout stress of the genuine writer archive,
            // not a claim that Save generated 70MiB of authority rows.
            var originalBytes = Encoding.UTF8.GetBytes(text);
            var block = Enumerable.Repeat((byte)' ', 64 * 1024).ToArray();
            const int blocks = 70 * 1024 * 1024 / (64 * 1024);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            using (var writer = archive.CreateEntry(path, CompressionLevel.Fastest).Open())
            {
                writer.Write(originalBytes);
                hash.AppendData(originalBytes);
                for (int i = 0; i < blocks; i++)
                {
                    writer.Write(block);
                    hash.AppendData(block);
                }
            }
            authorityLength = originalBytes.LongLength + (long)block.Length * blocks;
            authorityHash = Convert.ToHexString(hash.GetHashAndReset());
            Assert.True(authorityLength > FormerEntryLimit);
            var row = Assert.Single(manifest["entries"]!.AsArray(),
                item => item!["path"]!.GetValue<string>() == path)!;
            row["length"] = authorityLength;
            row["sha256"] = authorityHash;
            using var manifestWriter = archive.CreateEntry("save_manifest.json").Open();
            JsonSerializer.Serialize(manifestWriter, manifest);
        }
        var sourceHash = await HashFileAsync(archivePath);
        using (var archive = ZipFile.OpenRead(archivePath))
        {
            var entry = archive.GetEntry(path)!;
            Assert.Equal(authorityLength, entry.Length);
            using (var stream = entry.Open())
                Assert.Equal(authorityHash, Convert.ToHexString(await SHA256.HashDataAsync(stream)));
            using var manifestStream = archive.GetEntry("save_manifest.json")!.Open();
            using var manifest = JsonDocument.Parse(manifestStream);
            var row = Assert.Single(manifest.RootElement.GetProperty("entries").EnumerateArray(),
                item => item.GetProperty("path").GetString() == path);
            Assert.Equal(authorityLength, row.GetProperty("length").GetInt64());
            Assert.Equal(authorityHash, row.GetProperty("sha256").GetString(), ignoreCase: true);
        }
        var generation = File.ReadAllBytes(_files.SessionGenerationPath);
        await _files.WriteFileAtomicAsync(LiveOnly, "old live");
        Exception? raw;
        using (var source = File.OpenRead(archivePath))
            raw = Record.Exception(() => SaveLoadService.ValidateTrustedArchiveBeforeMaterialization(source));
        var listed = await service.GetAvailableSavesAsync("saves/manual_saves");
        var outcome = await service.LoadGameWithOutcomeAsync(archivePath);
        Console.WriteLine($"OWNER_AUTHORITY_LAYOUT bytes={authorityLength} raw={raw?.Message ?? "accepted"} listed={listed.Count} disposition={outcome.Disposition} failure={outcome.Failure?.Message}");
        if (outcome.Disposition == LoadReplacementDisposition.NotLoaded)
        {
            Assert.Equal(generation, File.ReadAllBytes(_files.SessionGenerationPath));
            Assert.Equal(liveAuthorityHash, await HashFileAsync(_files.ResolvePath(path)));
            Assert.Equal("old live", await _files.ReadFileAsync(LiveOnly));
        }
        Assert.Equal(sourceHash, await HashFileAsync(archivePath));
        Assert.Equal(inventoryHash, await HashFileAsync(_files.ResolvePath(Inventory)));
        Assert.Equal(indexHash, await HashFileAsync(_files.ResolvePath(Index)));
        Assert.False(File.Exists(_files.ActiveLoadTransactionJournalPath));
        Assert.Null(raw);
        Assert.Single(listed);
        Assert.Equal(LoadReplacementDisposition.Committed, outcome.Disposition);
        Assert.NotNull(outcome.EstablishedGeneration);
        Assert.Null(outcome.Failure);
        Assert.False(outcome.NeedsFollowUp);
        Assert.False(outcome.ContinuationBlocked);
        Assert.False(generation.AsSpan().SequenceEqual(File.ReadAllBytes(_files.SessionGenerationPath)));
        Assert.False(_files.FileExists(LiveOnly));
        Assert.Equal(authorityLength, new FileInfo(_files.ResolvePath(path)).Length);
        Assert.Equal(authorityHash, await HashFileAsync(_files.ResolvePath(path)));
        await AssertCurrentCanonicalAsync(_files);
    }

    [Theory]
    [InlineData(Inventory, true, true)]
    [InlineData(Inventory, true, false)]
    [InlineData(Index, true, true)]
    [InlineData(Authority, true, false)]
    [InlineData(Authority, true, true)]
    [InlineData(Profiles, true, true)]
    [InlineData(Profiles, false, false)]
    [InlineData(Abode, true, false)]
    [InlineData(NpcCore, false, true)]
    public async Task DetachedRemainingOwnerCannotChangeOrIntroduceOriginal(string member, bool present, bool manifested)
    {
        await SeedAsync(2, false);
        await AssertCurrentCanonicalAsync(_files);
        if (member == Profiles && present)
            await _files.WriteFileAtomicAsync(member, AfterlifeEntityProfileState.CreateDefaultRoot().ToJsonString());
        if (member == Abode && present)
            await _files.WriteFileAtomicAsync(member, ShiningAbodeState.CreateDefaultState().ToJsonString());
        Assert.Equal(present, _files.FileExists(member));
        var memberText = present ? (await _files.ReadFileAsync(member))! :
            member == Profiles ? AfterlifeEntityProfileState.CreateDefaultRoot().ToJsonString() : """{"NPCsInScene":[]}""";
        var roots = new[] { Inventory, Index, Authority, member }.Distinct(StringComparer.Ordinal).ToArray();
        var before = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var root in roots)
            before.Add(root, _files.FileExists(root) ? await HashFileAsync(_files.ResolvePath(root)) : null);
        var service = new SaveLoadService(_files, _state, _logger);
        Assert.True(await service.SaveGameAsync("owner-drift", "Exact original resource owner"),
            string.Join(Environment.NewLine, _logger.Errors));
        var archivePath = Assert.Single(Directory.GetFiles(_files.ResolvePath("saves/manual_saves"), "*.zip"));
        if (!manifested)
        {
            using var archive = ZipFile.Open(archivePath, ZipArchiveMode.Update);
            archive.GetEntry("save_manifest.json")!.Delete();
        }
        var sourceHash = await HashFileAsync(archivePath);
        var generation = File.ReadAllBytes(_files.SessionGenerationPath);
        await _files.WriteFileAtomicAsync(LiveOnly, "old live");
        int extracted = 0, prepared = 0;
        var loader = new SaveLoadService(_files, _state, _logger, new SaveLoadServiceHooks
        {
            AfterLoadArchiveExtractedAsync = staging =>
            {
                var target = Path.Combine(staging, member);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                // Existing current semantics unchanged; this is unauthorized original raw drift.
                File.WriteAllText(target, memberText + "\n", new UTF8Encoding(false));
                extracted++;
                return Task.CompletedTask;
            },
            BeforeLoadLeaseAcquisitionAsync = () => { prepared++; return Task.CompletedTask; }
        });
        var result = await loader.LoadGameWithOutcomeAsync(archivePath);
        Assert.Equal(1, extracted);
        Assert.Equal(0, prepared);
        Assert.Equal(LoadReplacementDisposition.NotLoaded, result.Disposition);
        Assert.Contains(present ? "Detached resource owner state" : "Unexpected detached resource owner state",
            result.Failure!.Message, StringComparison.Ordinal);
        Assert.Contains(member, result.Failure!.Message, StringComparison.Ordinal);
        Assert.Equal(generation, File.ReadAllBytes(_files.SessionGenerationPath));
        Assert.Equal(sourceHash, await HashFileAsync(archivePath));
        foreach (var pair in before)
        {
            Assert.Equal(pair.Value != null, _files.FileExists(pair.Key));
            if (pair.Value != null)
                Assert.Equal(pair.Value, await HashFileAsync(_files.ResolvePath(pair.Key)));
        }
        Assert.Equal("old live", await _files.ReadFileAsync(LiveOnly));
        Assert.False(File.Exists(_files.ActiveLoadTransactionJournalPath));
    }

    [Fact]
    public async Task OrdinaryInventoryCaseAliasJoinsExactPhysicalOriginal()
    {
        await SeedAsync(2, false);
        await AssertCurrentCanonicalAsync(_files);
        const string aliasPath = "game_state/inventory/ITEMS.JSON";
        var path = _files.ResolvePath(Inventory);
        var alias = _files.ResolvePath(aliasPath);
        var temp = path + ".case-move";
        File.Move(path, temp);
        File.Move(temp, alias);
        var originalHash = await HashFileAsync(alias);
        var service = new SaveLoadService(_files, _state, _logger);
        Assert.True(await service.SaveGameAsync("owner-case-alias", "Exact original inventory alias"),
            string.Join(Environment.NewLine, _logger.Errors));
        Assert.Equal(originalHash, await HashFileAsync(alias));
        var archivePath = Assert.Single(Directory.GetFiles(_files.ResolvePath("saves/manual_saves"), "*.zip"));
        using (var archive = ZipFile.OpenRead(archivePath))
        {
            var entry = Assert.IsType<ZipArchiveEntry>(archive.GetEntry(aliasPath));
            using var stream = entry.Open();
            Assert.Equal(originalHash, Convert.ToHexString(await SHA256.HashDataAsync(stream)));
        }
        Assert.Single(await service.GetAvailableSavesAsync("saves/manual_saves"));
        var outcome = await service.LoadGameWithOutcomeAsync(archivePath);
        Assert.Equal(LoadReplacementDisposition.Committed, outcome.Disposition);
        Assert.Equal(originalHash, await HashFileAsync(_files.ResolvePath(Inventory)));
        if (OperatingSystem.IsLinux()) Assert.False(File.Exists(alias));
        Assert.False(File.Exists(_files.ActiveLoadTransactionJournalPath));
    }

    [Fact]
    public async Task SaveRecomposesEqualPersistedOwnerAuthorityWithoutRewritingLiveRawSource()
    {
        await SeedAsync(2, false);
        var source = _files.ResolvePath(Authority);
        var original = (await _files.ReadFileAsync(Authority))!;
        File.WriteAllText(source, "\n " + original + " \n", new UTF8Encoding(true));
        var liveHash = await HashFileAsync(source);
        var service = new SaveLoadService(_files, _state, _logger);
        Assert.True(await service.SaveGameAsync("authority-generated", "Equivalent source owner layout"),
            string.Join(Environment.NewLine, _logger.Errors));
        Assert.Equal(liveHash, await HashFileAsync(source));
        var archivePath = Assert.Single(Directory.GetFiles(_files.ResolvePath("saves/manual_saves"), "*.zip"));
        string archiveHash;
        using (var archive = ZipFile.OpenRead(archivePath))
        {
            var entry = archive.GetEntry(Authority)!;
            byte[] bytes;
            using (var stream = entry.Open())
            using (var copy = new MemoryStream())
            {
                await stream.CopyToAsync(copy);
                bytes = copy.ToArray();
            }
            archiveHash = Convert.ToHexString(SHA256.HashData(bytes));
            Assert.NotEqual(liveHash, archiveHash);
            Assert.True(JsonNode.DeepEquals(JsonNode.Parse(original), JsonNode.Parse(bytes)));
            using var manifestStream = archive.GetEntry("save_manifest.json")!.Open();
            using var manifest = JsonDocument.Parse(manifestStream);
            var row = Assert.Single(manifest.RootElement.GetProperty("entries").EnumerateArray(),
                item => item.GetProperty("path").GetString() == Authority);
            Assert.Equal(bytes.LongLength, row.GetProperty("length").GetInt64());
            Assert.Equal(archiveHash, row.GetProperty("sha256").GetString(), ignoreCase: true);
        }
        var outcome = await service.LoadGameWithOutcomeAsync(archivePath);
        Assert.Equal(LoadReplacementDisposition.Committed, outcome.Disposition);
        Assert.Equal(archiveHash, await HashFileAsync(_files.ResolvePath(Authority)));
    }

    private async Task VerifyAsync(int entryCount, bool large)
    {
        var clock = Stopwatch.StartNew();
        await SeedAsync(entryCount, large);
        var inventoryFile = _files.ResolvePath(Inventory);
        long length = new FileInfo(inventoryFile).Length;
        if (large) Assert.True(length > FormerEntryLimit, $"Actual inventory byte length {length}");
        else Assert.True(length < FormerEntryLimit);
        await AssertCurrentCanonicalAsync(_files);
        Report("fixture");
        var before = new Dictionary<string, (long Length, string Hash)>(StringComparer.Ordinal);
        foreach (var path in new[] { Inventory, Index, CanonicalResourceOwnerAuthorityComposer.AuthorityPath })
        {
            var file = _files.ResolvePath(path);
            before.Add(path, (new FileInfo(file).Length, await HashFileAsync(file)));
        }

        var service = new SaveLoadService(_files, _state, _logger);
        Assert.True(await service.SaveGameAsync("item-inventory-stream", "Canonical current inline readable item"),
            string.Join(Environment.NewLine, _logger.Errors));
        var archivePath = Assert.Single(Directory.GetFiles(_files.ResolvePath("saves/manual_saves"), "*.zip"));
        var sourceHash = await HashFileAsync(archivePath);
        using (var archive = ZipFile.OpenRead(archivePath))
        {
            using var manifestStream = archive.GetEntry("save_manifest.json")!.Open();
            using var manifest = JsonDocument.Parse(manifestStream);
            foreach (var pair in before)
            {
                var member = Assert.IsType<ZipArchiveEntry>(archive.GetEntry(pair.Key));
                Assert.Equal(pair.Value.Length, member.Length);
                await using (var input = member.Open())
                    Assert.Equal(pair.Value.Hash, Convert.ToHexString(await SHA256.HashDataAsync(input)));
                var row = Assert.Single(manifest.RootElement.GetProperty("entries").EnumerateArray(),
                    entry => entry.GetProperty("path").GetString() == pair.Key);
                Assert.Equal(pair.Value.Length, row.GetProperty("length").GetInt64());
                Assert.Equal(pair.Value.Hash, row.GetProperty("sha256").GetString(), ignoreCase: true);
            }
        }
        Report("saved");
        Exception? raw;
        using (var source = File.OpenRead(archivePath))
            raw = Record.Exception(() => SaveLoadService.ValidateTrustedArchiveBeforeMaterialization(source));
        var listing = await service.GetAvailableSavesAsync("saves/manual_saves");
        var oldGeneration = File.ReadAllBytes(_files.SessionGenerationPath);
        _files.DeleteFile(Inventory);
        Assert.False(_files.FileExists(Inventory));
        await _files.WriteFileAtomicAsync(LiveOnly, "old live");
        var receiver = new FileSystemManager(_root, NullLogger<FileSystemManager>.Instance);
        var receiverState = new StateManager(receiver, new(), NullLogger<StateManager>.Instance);
        var loader = new SaveLoadService(receiver, receiverState, _logger);
        var outcome = await loader.LoadGameWithOutcomeAsync(archivePath);
        Report("load");
        Console.WriteLine($"ITEM_INVENTORY_STREAM entries={entryCount} bytes={length} raw={raw?.Message ?? "accepted"} listed={listing.Count} disposition={outcome.Disposition} failure={outcome.Failure?.Message}");
        if (outcome.Disposition == LoadReplacementDisposition.NotLoaded)
        {
            Assert.Equal(oldGeneration, File.ReadAllBytes(receiver.SessionGenerationPath));
            Assert.Equal("old live", await receiver.ReadFileAsync(LiveOnly));
            Assert.False(receiver.FileExists(Inventory));
            foreach (var path in new[] { Index, CanonicalResourceOwnerAuthorityComposer.AuthorityPath })
                Assert.Equal(before[path].Hash, await HashFileAsync(receiver.ResolvePath(path)));
        }
        Assert.False(File.Exists(receiver.ActiveLoadTransactionJournalPath));
        Assert.Equal(sourceHash, await HashFileAsync(archivePath));
        Assert.Null(raw);
        Assert.Single(listing);
        Assert.Equal(LoadReplacementDisposition.Committed, outcome.Disposition);
        Assert.NotNull(outcome.EstablishedGeneration);
        Assert.Null(outcome.Failure);
        Assert.False(outcome.NeedsFollowUp);
        Assert.False(outcome.ContinuationBlocked);
        Assert.False(oldGeneration.AsSpan().SequenceEqual(File.ReadAllBytes(receiver.SessionGenerationPath)));
        Assert.False(receiver.FileExists(LiveOnly));
        foreach (var pair in before)
        {
            var file = receiver.ResolvePath(pair.Key);
            Assert.Equal(pair.Value.Length, new FileInfo(file).Length);
            Assert.Equal(pair.Value.Hash, await HashFileAsync(file));
        }
        Report("restored");
        await AssertCurrentCanonicalAsync(receiver);
        Report("canonical-readback");

        void Report(string phase) => Console.WriteLine(
            $"ITEM_INVENTORY_STREAM phase={phase} elapsedMs={clock.ElapsedMilliseconds} sampledWorkingSet={Environment.WorkingSet}");
    }


    private async Task SeedAsync(int entryCount, bool large)
    {
        var item = MortalItemTestFixture.CreateCanonicalRoot(ItemId);
        item["name"] = "Дорожные записки";
        item["type"] = "Book";
        item["textContent"] = new JsonArray();
        item["materialization"]!["sections"]!["readableOrSentient"] = new JsonObject
        {
            ["state"] = "populated",
            ["reason"] = null
        };
        MortalItemTestFixture.ResealCanonical(item);
        await _files.WriteFileAtomicAsync(Index, MortalItemTestFixture.CreateIndex(item).ToJsonString());

        Directory.CreateDirectory(Path.GetDirectoryName(_files.ResolvePath(Inventory))!);
        using var output = new FileStream(_files.ResolvePath(Inventory), FileMode.Create, FileAccess.Write);
        using var writer = new Utf8JsonWriter(output);
        writer.WriteStartObject();
        writer.WriteStartArray("items");
        writer.WriteStartObject();
        foreach (var property in item)
        {
            writer.WritePropertyName(property.Key);
            if (property.Key == "textContent")
            {
                writer.WriteStartArray();
                for (int i = 0; i < entryCount; i++)
                {
                    var text = new StringBuilder($"Passage {i}. ");
                    if (large)
                    {
                        while (text.Length < 14_200)
                            text.Append("At dawn I gathered my things and listened to the wind outside the window. The path opened towards the hills and the day began quietly. ");
                    }
                    else text.Append("The morning was quiet and the traveler continued west.");
                    writer.WriteStringValue(text.ToString());
                }
                writer.WriteEndArray();
            }
            else if (property.Value is null) writer.WriteNullValue();
            else property.Value.WriteTo(writer);
        }
        writer.WriteEndObject();
        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private static async Task AssertCurrentCanonicalAsync(FileSystemManager files)
    {
        var validator = new ValidationService(files, NullLogger<ValidationService>.Instance);
        var inventory = await validator.ValidateGameStateAsync(
            new GameStateValidationSelection(GameStateValidationPhase.PlayerStateFiles, new[] { Inventory }));
        Assert.True(inventory.All(issue => issue.Severity != IssueSeverity.Error),
            string.Join(Environment.NewLine, inventory));
        var item = await validator.ValidateAcceptedTurnCanonicalMortalItemMaterializationAsync();
        Assert.True(item.All(issue => issue.Severity != IssueSeverity.Error),
            string.Join(Environment.NewLine, item));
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
