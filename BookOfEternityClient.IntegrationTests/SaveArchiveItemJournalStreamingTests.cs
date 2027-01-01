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
public sealed class SaveArchiveItemJournalStreamingTests : IDisposable
{
    private const string Journal = "game_state/npcs/item_journals.json";
    private const string Inventory = InventoryEquipmentService.ItemsPath;
    private const string Index = MortalItemIdentityState.StatePath;
    private const string ItemId = "itm_long_journal_fixture";
    private const string LiveOnly = "lore/journal-stream-old-live.bin";
    private const long FormerEntryLimit = 64L * 1024 * 1024;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "boe-save-item-journal-" + Guid.NewGuid().ToString("N"));
    private readonly FileSystemManager _files;
    private readonly StateManager _state;
    private readonly PortableSaveFixture.CaptureLogger _logger = new();

    public SaveArchiveItemJournalStreamingTests()
    {
        Directory.CreateDirectory(_root);
        _files = new FileSystemManager(_root, NullLogger<FileSystemManager>.Instance);
        _state = PortableSaveFixture.Seed(_files);
    }

    [Fact]
    public Task ActualWriterSmallItemJournalLoadsWithExactOwner() => VerifyAsync(2, false);

    [Fact]
    public Task ActualWriterLargeItemJournalLoadsWithExactOwner() => VerifyAsync(5_000, true);

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public async Task DetachedJournalCannotReplaceAdmittedOriginal(bool manifested, bool changeNarrative)
    {
        await SeedAsync(2, false);
        var service = new SaveLoadService(_files, _state, _logger);
        Assert.True(await service.SaveGameAsync("journal-drift", "Original item journal"));
        var archivePath = Assert.Single(Directory.GetFiles(_files.ResolvePath("saves/manual_saves"), "*.zip"));
        if (!manifested)
        {
            using var archive = ZipFile.Open(archivePath, ZipArchiveMode.Update);
            archive.GetEntry("save_manifest.json")!.Delete();
        }
        var sourceHash = await HashFileAsync(archivePath);
        var before = await HashFileAsync(_files.ResolvePath(Journal));
        var itemBefore = await HashFileAsync(_files.ResolvePath(Inventory));
        var indexBefore = await HashFileAsync(_files.ResolvePath(Index));
        var generation = File.ReadAllBytes(_files.SessionGenerationPath);
        await _files.WriteFileAtomicAsync(LiveOnly, "old live");
        int changes = 0, prepared = 0;
        var loader = new SaveLoadService(_files, _state, _logger, new SaveLoadServiceHooks
        {
            AfterLoadArchiveExtractedAsync = staging =>
            {
                var path = System.IO.Path.Combine(staging, Journal);
                var root = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
                var row = root["entries"]![0]!.AsObject();
                if (changeNarrative)
                    row["journalEntries"]![0] = "Changed but valid narrative.";
                else
                {
                    // The other existing reference field names the same exact item.
                    row["existedId"] = row["itemId"]!.DeepClone();
                    row.Remove("itemId");
                }
                File.WriteAllText(path, root.ToJsonString(), new UTF8Encoding(false));
                changes++;
                return Task.CompletedTask;
            },
            BeforeLoadLeaseAcquisitionAsync = () => { prepared++; return Task.CompletedTask; }
        });
        var result = await loader.LoadGameWithOutcomeAsync(archivePath);
        Assert.Equal(1, changes);
        Assert.Equal(0, prepared);
        Assert.Equal(LoadReplacementDisposition.NotLoaded, result.Disposition);
        Assert.Contains("Detached item journal state", result.Failure!.Message, StringComparison.Ordinal);
        Assert.Equal(generation, File.ReadAllBytes(_files.SessionGenerationPath));
        Assert.Equal(before, await HashFileAsync(_files.ResolvePath(Journal)));
        Assert.Equal(itemBefore, await HashFileAsync(_files.ResolvePath(Inventory)));
        Assert.Equal(indexBefore, await HashFileAsync(_files.ResolvePath(Index)));
        Assert.Equal(sourceHash, await HashFileAsync(archivePath));
        Assert.Equal("old live", await _files.ReadFileAsync(LiveOnly));
        Assert.False(File.Exists(_files.ActiveLoadTransactionJournalPath));
    }

    [Fact]
    public async Task DetachedJournalCannotIntroduceAnAbsentOriginal()
    {
        var service = new SaveLoadService(_files, _state, _logger);
        Assert.False(_files.FileExists(Journal));
        Assert.True(await service.SaveGameAsync("journal-absence", "No original journal"));
        var archivePath = Assert.Single(Directory.GetFiles(_files.ResolvePath("saves/manual_saves"), "*.zip"));
        var sourceHash = await HashFileAsync(archivePath);
        var generation = File.ReadAllBytes(_files.SessionGenerationPath);
        await _files.WriteFileAtomicAsync(LiveOnly, "old live");
        int prepared = 0;
        var loader = new SaveLoadService(_files, _state, _logger, new SaveLoadServiceHooks
        {
            AfterLoadArchiveExtractedAsync = staging =>
            {
                var path = System.IO.Path.Combine(staging, Journal);
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
                File.WriteAllText(path, """{"entries":[]}""", new UTF8Encoding(false));
                return Task.CompletedTask;
            },
            BeforeLoadLeaseAcquisitionAsync = () => { prepared++; return Task.CompletedTask; }
        });
        var result = await loader.LoadGameWithOutcomeAsync(archivePath);
        Assert.Equal(LoadReplacementDisposition.NotLoaded, result.Disposition);
        Assert.Equal(0, prepared);
        Assert.Contains("Unexpected detached item journal state", result.Failure!.Message, StringComparison.Ordinal);
        Assert.False(_files.FileExists(Journal));
        Assert.Equal(generation, File.ReadAllBytes(_files.SessionGenerationPath));
        Assert.Equal(sourceHash, await HashFileAsync(archivePath));
        Assert.Equal("old live", await _files.ReadFileAsync(LiveOnly));
        Assert.False(File.Exists(_files.ActiveLoadTransactionJournalPath));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OrdinarySaveResolvesUniqueJournalCaseAliasBeforeCopy(bool valid)
    {
        await SeedAsync(2, false);
        const string aliasPath = "game_state/npcs/ITEM_JOURNALS.JSON";
        var source = _files.ResolvePath(Journal);
        var alias = _files.ResolvePath(aliasPath);
        var temporary = source + ".case-move";
        File.Move(source, temporary);
        File.Move(temporary, alias);
        if (!valid)
        {
            var root = JsonNode.Parse(File.ReadAllText(alias))!.AsObject();
            root["entries"]![0]!["sourceItemId"] = ItemId.ToUpperInvariant();
            File.WriteAllText(alias, root.ToJsonString(), new UTF8Encoding(false));
        }
        var original = await HashFileAsync(alias);
        var service = new SaveLoadService(_files, _state, _logger);
        Assert.Equal(valid, await service.SaveGameAsync("journal-case-alias", "Exact journal alias"));
        Assert.Equal(original, await HashFileAsync(alias));
        if (!valid)
        {
            Assert.Contains(_logger.Errors, error => error.ToString().Contains(
                "mortal_item_materialization_identity_ambiguity", StringComparison.Ordinal));
            Assert.Empty(await service.GetAvailableSavesAsync("saves/manual_saves"));
            return;
        }
        Assert.Single(await service.GetAvailableSavesAsync("saves/manual_saves"));
        var archivePath = Assert.Single(Directory.GetFiles(_files.ResolvePath("saves/manual_saves"), "*.zip"));
        using (var archive = ZipFile.OpenRead(archivePath))
        {
            var entry = Assert.IsType<ZipArchiveEntry>(archive.GetEntry(aliasPath));
            await using var stream = entry.Open();
            Assert.Equal(original, Convert.ToHexString(await SHA256.HashDataAsync(stream)));
        }
        var result = await service.LoadGameWithOutcomeAsync(archivePath);
        Assert.Equal(LoadReplacementDisposition.Committed, result.Disposition);
        Assert.Equal(original, await HashFileAsync(_files.ResolvePath(Journal)));
        if (OperatingSystem.IsLinux()) Assert.False(File.Exists(alias));
        Assert.False(File.Exists(_files.ActiveLoadTransactionJournalPath));
    }

    private async Task VerifyAsync(int entryCount, bool large)
    {
        var clock = Stopwatch.StartNew();
        await SeedAsync(entryCount, large);
        var journalFile = _files.ResolvePath(Journal);
        long length = new FileInfo(journalFile).Length;
        if (large) Assert.True(length > FormerEntryLimit, $"Actual journal byte length {length}");
        else Assert.True(length < FormerEntryLimit);
        await AssertCurrentCanonicalAsync(_files);
        Report("fixture");
        var before = new Dictionary<string, (long Length, string Hash)>(StringComparer.Ordinal);
        foreach (var path in new[] { Journal, Inventory, Index, CanonicalResourceOwnerAuthorityComposer.AuthorityPath })
        {
            var file = _files.ResolvePath(path);
            before.Add(path, (new FileInfo(file).Length, await HashFileAsync(file)));
        }

        var service = new SaveLoadService(_files, _state, _logger);
        Assert.True(await service.SaveGameAsync("item-journal-stream", "Canonical current item journal"),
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
        _files.DeleteFile(Journal);
        Assert.False(_files.FileExists(Journal));
        await _files.WriteFileAtomicAsync(LiveOnly, "old live");
        var receiver = new FileSystemManager(_root, NullLogger<FileSystemManager>.Instance);
        var receiverState = new StateManager(receiver, new(), NullLogger<StateManager>.Instance);
        var loader = new SaveLoadService(receiver, receiverState, _logger);
        var outcome = await loader.LoadGameWithOutcomeAsync(archivePath);
        Report("load");
        Console.WriteLine($"ITEM_JOURNAL_STREAM entries={entryCount} bytes={length} raw={raw?.Message ?? "accepted"} listed={listing.Count} disposition={outcome.Disposition} failure={outcome.Failure?.Message}");
        if (outcome.Disposition == LoadReplacementDisposition.NotLoaded)
        {
            Assert.Equal(oldGeneration, File.ReadAllBytes(receiver.SessionGenerationPath));
            Assert.Equal("old live", await receiver.ReadFileAsync(LiveOnly));
            Assert.False(receiver.FileExists(Journal));
            foreach (var path in new[] { Inventory, Index, CanonicalResourceOwnerAuthorityComposer.AuthorityPath })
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
            $"ITEM_JOURNAL_STREAM phase={phase} elapsedMs={clock.ElapsedMilliseconds} sampledWorkingSet={Environment.WorkingSet}");
    }

    private async Task SeedAsync(int entryCount, bool large)
    {
        var item = MortalItemTestFixture.CreateCanonicalRoot(ItemId);
        await _files.WriteFileAtomicAsync(Inventory,
            new JsonObject { ["items"] = new JsonArray(item.DeepClone()) }.ToJsonString());
        await _files.WriteFileAtomicAsync(Index, MortalItemTestFixture.CreateIndex(item).ToJsonString());
        Directory.CreateDirectory(Path.GetDirectoryName(_files.ResolvePath(Journal))!);
        using var output = new FileStream(_files.ResolvePath(Journal), FileMode.Create, FileAccess.Write);
        using var writer = new Utf8JsonWriter(output);
        writer.WriteStartObject();
        writer.WriteStartArray("entries");
        writer.WriteStartObject();
        writer.WriteString("itemId", ItemId);
        writer.WriteString("itemName", item["name"]!.GetValue<string>());
        writer.WriteStartArray("journalEntries");
        for (int i = 0; i < entryCount; i++)
        {
            // Legal narrative strings at a practical boundary stress size;
            // not a claim that 5,000 events were actually played.
            var text = new StringBuilder($"Journal passage {i}. ");
            if (large)
            {
                while (text.Length < 14_200)
                    text.Append("At dawn I gathered my things and listened to the wind outside the window. The path opened towards the hills and the day began quietly. ");
            }
            else text.Append("The morning was quiet and the traveler continued west.");
            writer.WriteStringValue(text.ToString());
        }
        writer.WriteEndArray();
        writer.WriteEndObject();
        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private static async Task AssertCurrentCanonicalAsync(FileSystemManager files)
    {
        var validator = new ValidationService(files, NullLogger<ValidationService>.Instance);
        var journal = await validator.ValidateGameStateAsync(
            new GameStateValidationSelection(GameStateValidationPhase.NpcStateFiles, new[] { Journal }));
        Assert.True(journal.All(issue => issue.Severity != IssueSeverity.Error),
            string.Join(Environment.NewLine, journal));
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
