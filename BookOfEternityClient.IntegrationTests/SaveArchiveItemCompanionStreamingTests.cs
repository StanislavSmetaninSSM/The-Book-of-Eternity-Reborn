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
public sealed class SaveArchiveItemCompanionStreamingTests : IDisposable
{
    private const string TextPath = "game_state/inventory/item_text_updates.json";
    private const string QuestPath = "game_state/quests/quest_history.json";
    private const string BondsPath = "game_state/inventory/item_bonds.json";
    private const string RecipesPath = "game_state/inventory/recipes.json";
    private const string Inventory = InventoryEquipmentService.ItemsPath;
    private const string Index = MortalItemIdentityState.StatePath;
    private const string ItemId = "itm_long_companion_fixture";
    private const string LiveOnly = "lore/companion-stream-old-live.bin";
    private const long FormerEntryLimit = 64L * 1024 * 1024;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "boe-save-item-companion-" + Guid.NewGuid().ToString("N"));
    private readonly FileSystemManager _files;
    private readonly StateManager _state;
    private readonly PortableSaveFixture.CaptureLogger _logger = new();

    public SaveArchiveItemCompanionStreamingTests()
    {
        Directory.CreateDirectory(_root);
        _files = new FileSystemManager(_root, NullLogger<FileSystemManager>.Instance);
        _state = PortableSaveFixture.Seed(_files);
    }


    [Theory]
    [InlineData(TextPath)]
    [InlineData(QuestPath)]
    public Task ActualWriterSmallCompanionLoadsWithExactOwner(string member) => VerifyAsync(member, 2, false);

    [Theory]
    [InlineData(TextPath)]
    [InlineData(QuestPath)]
    public Task ActualWriterLargeCompanionLoadsWithExactOwner(string member) => VerifyAsync(member, 5_000, true);

    [Theory]
    [InlineData(TextPath, true, true)]
    [InlineData(TextPath, false, false)]
    [InlineData(QuestPath, true, false)]
    [InlineData(QuestPath, false, true)]
    [InlineData(BondsPath, true, true)]
    [InlineData(BondsPath, false, false)]
    [InlineData(RecipesPath, true, false)]
    [InlineData(RecipesPath, false, true)]
    public async Task DetachedCompanionCannotChangeOrIntroduceOriginal(string member, bool present, bool manifested)
    {
        await SeedSmallMemberAsync(member);
        await AssertCurrentCanonicalAsync(_files, member);
        var memberText = (await _files.ReadFileAsync(member))!;
        if (!present) _files.DeleteFile(member);
        var oldMemberHash = present ? await HashFileAsync(_files.ResolvePath(member)) : null;
        var itemHash = await HashFileAsync(_files.ResolvePath(Inventory));
        var indexHash = await HashFileAsync(_files.ResolvePath(Index));
        var authorityHash = await HashFileAsync(_files.ResolvePath(CanonicalResourceOwnerAuthorityComposer.AuthorityPath));
        var service = new SaveLoadService(_files, _state, _logger);
        Assert.True(await service.SaveGameAsync("companion-drift", "Original companion"));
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
                // Valid shape and identical owner semantics; exact raw identity is not optional.
                File.WriteAllText(target, memberText + "\n", new UTF8Encoding(false));
                extracted++;
                return Task.CompletedTask;
            },
            BeforeLoadLeaseAcquisitionAsync = () => { prepared++; return Task.CompletedTask; }
        });
        var outcome = await loader.LoadGameWithOutcomeAsync(archivePath);
        Assert.Equal(1, extracted);
        Assert.Equal(0, prepared);
        Assert.Equal(LoadReplacementDisposition.NotLoaded, outcome.Disposition);
        Assert.Contains(present ? "Detached item companion state" : "Unexpected detached item companion state",
            outcome.Failure!.Message, StringComparison.Ordinal);
        Assert.Contains(member, outcome.Failure!.Message, StringComparison.Ordinal);
        Assert.Equal(generation, File.ReadAllBytes(_files.SessionGenerationPath));
        Assert.Equal(present, _files.FileExists(member));
        if (present) Assert.Equal(oldMemberHash, await HashFileAsync(_files.ResolvePath(member)));
        Assert.Equal(itemHash, await HashFileAsync(_files.ResolvePath(Inventory)));
        Assert.Equal(indexHash, await HashFileAsync(_files.ResolvePath(Index)));
        Assert.Equal(authorityHash, await HashFileAsync(_files.ResolvePath(CanonicalResourceOwnerAuthorityComposer.AuthorityPath)));
        Assert.Equal(sourceHash, await HashFileAsync(archivePath));
        Assert.Equal("old live", await _files.ReadFileAsync(LiveOnly));
        Assert.False(File.Exists(_files.ActiveLoadTransactionJournalPath));
    }

    [Theory]
    [InlineData(TextPath)]
    [InlineData(QuestPath)]
    [InlineData(BondsPath)]
    [InlineData(RecipesPath)]
    public async Task OrdinarySavePreservesUniqueCompanionCaseAlias(string member)
    {
        await SeedSmallMemberAsync(member);
        await AssertCurrentCanonicalAsync(_files, member);
        var directory = member[..member.LastIndexOf('/')];
        var aliasPath = directory + "/" + Path.GetFileName(member).ToUpperInvariant();
        var originalPath = _files.ResolvePath(member);
        var alias = _files.ResolvePath(aliasPath);
        var temporary = originalPath + ".case-move";
        File.Move(originalPath, temporary);
        File.Move(temporary, alias);
        var hash = await HashFileAsync(alias);
        var service = new SaveLoadService(_files, _state, _logger);
        Assert.True(await service.SaveGameAsync("companion-alias", "Original case alias"),
            string.Join(Environment.NewLine, _logger.Errors));
        Assert.Equal(hash, await HashFileAsync(alias));
        var archivePath = Assert.Single(Directory.GetFiles(_files.ResolvePath("saves/manual_saves"), "*.zip"));
        using (var archive = ZipFile.OpenRead(archivePath))
        {
            var entry = Assert.IsType<ZipArchiveEntry>(archive.GetEntry(aliasPath));
            await using var stream = entry.Open();
            Assert.Equal(hash, Convert.ToHexString(await SHA256.HashDataAsync(stream)));
        }
        Assert.Single(await service.GetAvailableSavesAsync("saves/manual_saves"));
        var outcome = await service.LoadGameWithOutcomeAsync(archivePath);
        Assert.Equal(LoadReplacementDisposition.Committed, outcome.Disposition);
        Assert.Equal(hash, await HashFileAsync(_files.ResolvePath(member)));
        if (OperatingSystem.IsLinux()) Assert.False(File.Exists(alias));
        Assert.False(File.Exists(_files.ActiveLoadTransactionJournalPath));
    }

    [Fact]
    public async Task OrdinaryQuestProjectionDoesNotSkipAvailableConfusableReward()
    {
        await SeedAsync(QuestPath, 2, false);
        var quest = JsonNode.Parse((await _files.ReadFileAsync(QuestPath))!)!.AsObject();
        var historical = quest["questRewards"]![0]!["itemsReceived"]![1]!.AsObject();
        // First CI matching property is now available; a later case alias is not an override.
        historical["itemId"] = ItemId.ToUpperInvariant();
        historical["authorityStatus"] = "Available";
        historical["AuthorityStatus"] = "PriorIncarnation";
        await _files.WriteFileAtomicAsync(QuestPath, quest.ToJsonString());
        var hash = await HashFileAsync(_files.ResolvePath(QuestPath));
        var service = new SaveLoadService(_files, _state, _logger);
        Assert.False(await service.SaveGameAsync("companion-quest-status", "Confusable current reward"));
        Assert.Contains(_logger.Errors, error => error.ToString().Contains(
            "mortal_item_materialization_identity_ambiguity", StringComparison.Ordinal));
        Assert.Equal(hash, await HashFileAsync(_files.ResolvePath(QuestPath)));
        Assert.Empty(await service.GetAvailableSavesAsync("saves/manual_saves"));
    }

    private async Task SeedSmallMemberAsync(string member)
    {
        if (member == QuestPath || member == TextPath)
        {
            await SeedAsync(member, 2, false);
            return;
        }
        await SeedAsync(TextPath, 2, false);
        _files.DeleteFile(TextPath);
        // Empty canonical carrier sidecars are legal optional roots.
        await _files.WriteFileAtomicAsync(member, member == BondsPath ? """{"entries":[]}""" : "{}");
    }

    private async Task VerifyAsync(string member, int entryCount, bool large)
    {
        var clock = Stopwatch.StartNew();
        await SeedAsync(member, entryCount, large);
        var memberFile = _files.ResolvePath(member);
        long length = new FileInfo(memberFile).Length;
        if (large) Assert.True(length > FormerEntryLimit, $"Actual companion byte length {length}");
        else Assert.True(length < FormerEntryLimit);
        await AssertCurrentCanonicalAsync(_files, member);
        Report("fixture");
        var before = new Dictionary<string, (long Length, string Hash)>(StringComparer.Ordinal);
        foreach (var path in new[] { member, Inventory, Index, CanonicalResourceOwnerAuthorityComposer.AuthorityPath })
        {
            var file = _files.ResolvePath(path);
            before.Add(path, (new FileInfo(file).Length, await HashFileAsync(file)));
        }

        var service = new SaveLoadService(_files, _state, _logger);
        Assert.True(await service.SaveGameAsync("item-companion-stream", "Canonical current item companion"),
            string.Join(Environment.NewLine, _logger.Errors));
        var archivePath = Assert.Single(Directory.GetFiles(_files.ResolvePath("saves/manual_saves"), "*.zip"));
        var sourceHash = await HashFileAsync(archivePath);
        using (var archive = ZipFile.OpenRead(archivePath))
        {
            using var manifestStream = archive.GetEntry("save_manifest.json")!.Open();
            using var manifest = JsonDocument.Parse(manifestStream);
            foreach (var pair in before)
            {
                var archiveMember = Assert.IsType<ZipArchiveEntry>(archive.GetEntry(pair.Key));
                Assert.Equal(pair.Value.Length, archiveMember.Length);
                await using (var input = archiveMember.Open())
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
        _files.DeleteFile(member);
        Assert.False(_files.FileExists(member));
        await _files.WriteFileAtomicAsync(LiveOnly, "old live");
        var receiver = new FileSystemManager(_root, NullLogger<FileSystemManager>.Instance);
        var receiverState = new StateManager(receiver, new(), NullLogger<StateManager>.Instance);
        var loader = new SaveLoadService(receiver, receiverState, _logger);
        var outcome = await loader.LoadGameWithOutcomeAsync(archivePath);
        Report("load");
        Console.WriteLine($"ITEM_COMPANION_STREAM member={member} entries={entryCount} bytes={length} raw={raw?.Message ?? "accepted"} listed={listing.Count} disposition={outcome.Disposition} failure={outcome.Failure?.Message}");
        if (outcome.Disposition == LoadReplacementDisposition.NotLoaded)
        {
            Assert.Equal(oldGeneration, File.ReadAllBytes(receiver.SessionGenerationPath));
            Assert.Equal("old live", await receiver.ReadFileAsync(LiveOnly));
            Assert.False(receiver.FileExists(member));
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
        await AssertCurrentCanonicalAsync(receiver, member);
        Report("canonical-readback");

        void Report(string phase) => Console.WriteLine(
            $"ITEM_COMPANION_STREAM phase={phase} elapsedMs={clock.ElapsedMilliseconds} sampledWorkingSet={Environment.WorkingSet}");
    }


    private async Task SeedAsync(string member, int entryCount, bool large)
    {
        var item = MortalItemTestFixture.CreateCanonicalRoot(ItemId);
        await _files.WriteFileAtomicAsync(Inventory,
            new JsonObject { ["items"] = new JsonArray(item.DeepClone()) }.ToJsonString());
        await _files.WriteFileAtomicAsync(Index, MortalItemTestFixture.CreateIndex(item).ToJsonString());
        Directory.CreateDirectory(Path.GetDirectoryName(_files.ResolvePath(member))!);
        using var output = new FileStream(_files.ResolvePath(member), FileMode.Create, FileAccess.Write);
        using var writer = new Utf8JsonWriter(output);
        writer.WriteStartObject();

        if (member == TextPath)
        {
            writer.WriteStartArray("entries");
            writer.WriteStartObject();
            writer.WriteString("itemId", ItemId);
            writer.WriteString("itemName", item["name"]!.GetValue<string>());
            writer.WriteStartArray("textContent");
            for (int i = 0; i < entryCount; i++)
                writer.WriteStringValue(Passage(i, large));
            writer.WriteEndArray();
            writer.WriteEndObject();
            writer.WriteEndArray();
        }
        else
        {
            writer.WriteStartArray("questHistory");
            for (int i = 0; i < entryCount; i++)
            {
                writer.WriteStartObject();
                writer.WriteString("questId", $"quest_companion_{i:D5}");
                writer.WriteString("title", $"Completed journey {i}");
                writer.WriteString("outcome", Passage(i, large));
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteStartArray("questRewards");
            writer.WriteStartObject();
            writer.WriteString("questId", "quest_companion_00000");
            writer.WriteStartArray("itemsReceived");
            writer.WriteStartObject();
            writer.WriteString("itemId", ItemId);
            writer.WriteString("displayName", item["name"]!.GetValue<string>());
            writer.WriteEndObject();
            writer.WriteStartObject();
            writer.WriteString("itemId", "itm_destroyed_prior_incarnation");
            writer.WriteString("displayName", "Lost relic");
            writer.WriteString("authorityStatus", "PriorIncarnation");
            writer.WriteString("reason", "This relic remained in a previous life.");
            writer.WriteEndObject();
            writer.WriteEndArray();
            writer.WriteEndObject();
            writer.WriteEndArray();
            writer.WriteStartArray("questChains");
            writer.WriteEndArray();
        }
        writer.WriteEndObject();
    }

    private static string Passage(int index, bool large)
    {
        var text = new StringBuilder($"Passage {index}. ");
        if (large)
        {
            while (text.Length < 14_200)
                text.Append("At dawn I gathered my things and listened to the wind outside the window. The path opened towards the hills and the day began quietly. ");
        }
        else text.Append("The morning was quiet and the traveler continued west.");
        return text.ToString();
    }

    private static async Task AssertCurrentCanonicalAsync(FileSystemManager files, string member)
    {
        var validator = new ValidationService(files, NullLogger<ValidationService>.Instance);
        var phase = member == QuestPath ? GameStateValidationPhase.WorldQuestCombatFactionStateFiles :
            GameStateValidationPhase.PlayerStateFiles;
        var source = await validator.ValidateGameStateAsync(
            new GameStateValidationSelection(phase, new[] { member }));
        Assert.True(source.All(issue => issue.Severity != IssueSeverity.Error),
            string.Join(Environment.NewLine, source));
        var item = await validator.ValidateAcceptedTurnCanonicalMortalItemMaterializationAsync();
        Assert.True(item.All(issue => issue.Severity != IssueSeverity.Error),
            string.Join(Environment.NewLine, item));
        if (member == QuestPath)
        {
            var inventory = JsonNode.Parse((await files.ReadFileAsync(Inventory))!);
            var quests = JsonNode.Parse((await files.ReadFileAsync(QuestPath))!);
            var context = QuestRewardAuthorityContext.CreatePlayerProjection(inventory, null, null, null, null);
            Assert.Empty(QuestRewardAuthority.ValidateQuestRewards(quests, context));
        }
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
