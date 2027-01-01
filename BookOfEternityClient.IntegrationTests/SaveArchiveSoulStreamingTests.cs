using System.IO.Compression;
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
public sealed class SaveArchiveSoulStreamingTests : IDisposable
{
    private const string SoulPath = "game_state/meta/soul_state.json";
    private const string ManifestPath = "save_manifest.json";
    private const string LiveOnly = "lore/soul-stream-old-live.bin";
    private const long FormerSoulLimit = 8L * 1024 * 1024;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "boe-soul-stream-" + Guid.NewGuid().ToString("N"));
    private readonly FileSystemManager _files;
    private readonly SaveLoadService _service;
    private readonly PortableSaveFixture.CaptureLogger _logger = new();

    public SaveArchiveSoulStreamingTests()
    {
        Directory.CreateDirectory(_root);
        _files = new FileSystemManager(_root, NullLogger<FileSystemManager>.Instance);
        var state = PortableSaveFixture.Seed(_files);
        _service = new SaveLoadService(_files, state, _logger);
    }

    [Fact]
    public Task ActualWriterSmallSoulWithPresentMirrorLoads() => VerifyActualSoulAsync(2, large: false);

    [Fact]
    public Task ActualWriterLargeLifeHistorySoulWithPresentMirrorLoads() => VerifyActualSoulAsync(5000, large: true);

    private async Task VerifyActualSoulAsync(int lives, bool large)
    {
        var canonicalSoul = await SeedProfileAndResourceAuthorityAsync(lives);
        WriteSoulWithLifeHistory(canonicalSoul, lives);
        var sourceSoul = _files.ResolvePath(SoulPath);
        var originalSoulHash = await HashFileAsync(sourceSoul);
        var originalSoulLength = new FileInfo(sourceSoul).Length;
        if (large) Assert.True(originalSoulLength > FormerSoulLimit);
        else Assert.True(originalSoulLength < FormerSoulLimit);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Assert.True(await _service.SaveGameAsync("soul-stream", "actual large life history and original player mirror"),
            string.Join(Environment.NewLine, _logger.Errors.Select(error => error.ToString())));
        var source = Assert.Single(Directory.GetFiles(_files.ResolvePath("saves/manual_saves"), "*.zip"));
        var originalArchiveHash = await HashFileAsync(source);
        JsonObject expectedMirror;
        string authorityHash;
        using (var zip = ZipFile.OpenRead(source))
        {
            var soulEntry = Assert.IsType<ZipArchiveEntry>(zip.GetEntry(SoulPath));
            Assert.Equal(originalSoulLength, soulEntry.Length);
            await using (var actual = soulEntry.Open())
                Assert.Equal(originalSoulHash, Convert.ToHexString(await SHA256.HashDataAsync(actual)));
            using (var input = zip.GetEntry(ManifestPath)!.Open())
            using (var manifest = await JsonDocument.ParseAsync(input))
            {
                var row = Assert.Single(manifest.RootElement.GetProperty("entries").EnumerateArray(),
                    item => item.GetProperty("path").GetString() == SoulPath);
                Assert.Equal(originalSoulLength, row.GetProperty("length").GetInt64());
                Assert.Equal(originalSoulHash, row.GetProperty("sha256").GetString(), ignoreCase: true);
            }
            using (var input = zip.GetEntry(AfterlifeEntityProfileState.StatePath)!.Open())
                expectedMirror = Assert.IsType<JsonObject>(JsonNode.Parse(input));
            await using (var input = zip.GetEntry(CanonicalResourceOwnerAuthorityComposer.AuthorityPath)!.Open())
                authorityHash = Convert.ToHexString(await SHA256.HashDataAsync(input));
        }
        var archivedPlayer = Assert.IsType<JsonObject>(Assert.Single(expectedMirror["profiles"]!.AsArray()));
        Assert.Equal(0, archivedPlayer["currencies"]!["inkFeathers"]!.GetValue<int>());
        Assert.Equal(0, archivedPlayer["standardArts"]!["guard"]!.GetValue<int>());
        // Existing exact small-input projection is the independent
        // compatibility oracle for the new selective streaming route.
        AfterlifeEntityProfileState.ApplyPlayerSoulProfileClientAuthority(expectedMirror, canonicalSoul, null);
        Assert.Equal(7, archivedPlayer["currencies"]!["inkFeathers"]!.GetValue<int>());
        Assert.Equal(2, archivedPlayer["standardArts"]!["guard"]!.GetValue<int>());
        Report("save-readback");

        Exception? rawFailure;
        using (var input = File.OpenRead(source))
            rawFailure = Record.Exception(() => SaveLoadService.ValidateTrustedArchiveBeforeMaterialization(input));
        var listing = await _service.GetAvailableSavesAsync("saves/manual_saves");
        var oldGeneration = File.ReadAllBytes(_files.SessionGenerationPath);
        var oldProfileHash = await HashFileAsync(_files.ResolvePath(AfterlifeEntityProfileState.StatePath));
        _files.DeleteFile(SoulPath);
        Assert.False(_files.FileExists(SoulPath));
        await _files.WriteFileAtomicAsync(LiveOnly, "old live");
        var freshFiles = new FileSystemManager(_root, NullLogger<FileSystemManager>.Instance);
        var freshState = new StateManager(freshFiles, new(), NullLogger<StateManager>.Instance);
        var fresh = new SaveLoadService(freshFiles, freshState, _logger);
        var loaded = await fresh.LoadGameWithOutcomeAsync(source);
        Report("load");
        Console.WriteLine($"SOUL_STREAM actualLength={originalSoulLength} lives={lives} raw={rawFailure?.Message ?? "accepted"} " +
            $"listed={listing.Count} disposition={loaded.Disposition} failure={loaded.Failure?.Message}");
        if (loaded.Disposition == LoadReplacementDisposition.NotLoaded)
        {
            Assert.Equal(oldGeneration, File.ReadAllBytes(freshFiles.SessionGenerationPath));
            Assert.Equal("old live", await freshFiles.ReadFileAsync(LiveOnly));
            Assert.False(freshFiles.FileExists(SoulPath));
            Assert.Equal(oldProfileHash, await HashFileAsync(freshFiles.ResolvePath(AfterlifeEntityProfileState.StatePath)));
        }
        Assert.False(File.Exists(freshFiles.ActiveLoadTransactionJournalPath));
        Assert.Equal(originalArchiveHash, await HashFileAsync(source));
        Assert.Null(rawFailure);
        Assert.Single(listing);
        Assert.Equal(LoadReplacementDisposition.Committed, loaded.Disposition);
        Assert.NotNull(loaded.EstablishedGeneration);
        Assert.Null(loaded.Failure);
        Assert.False(loaded.NeedsFollowUp);
        Assert.False(loaded.ContinuationBlocked);
        Assert.False(oldGeneration.AsSpan().SequenceEqual(File.ReadAllBytes(freshFiles.SessionGenerationPath)));
        Assert.False(freshFiles.FileExists(LiveOnly));
        Assert.Equal(originalSoulLength, new FileInfo(freshFiles.ResolvePath(SoulPath)).Length);
        Assert.Equal(originalSoulHash, await HashFileAsync(freshFiles.ResolvePath(SoulPath)));
        Assert.Equal(authorityHash, await HashFileAsync(freshFiles.ResolvePath(CanonicalResourceOwnerAuthorityComposer.AuthorityPath)));
        var actualMirror = JsonNode.Parse(await freshFiles.ReadFileAsync(AfterlifeEntityProfileState.StatePath) ?? "{}");
        Assert.True(JsonNode.DeepEquals(expectedMirror, actualMirror), "The detached and refreshed player mirror changed semantic projection.");
        Assert.Equal("Проверка потока", freshState.CurrentState.SoulName);
        Assert.Equal("Светлая искра", freshState.CurrentState.SoulFormDescription);
        Assert.Equal("Chaos Sea", freshState.CurrentState.CurrentRealm);
        Assert.Equal(lives, freshState.CurrentState.Incarnation);
        Assert.Equal(7, freshState.CurrentState.InkFeathers);
        Assert.Equal("Новичок", freshState.CurrentState.EnlightenmentTier);
        Report("restored");

        void Report(string phase) =>
            Console.WriteLine($"SOUL_STREAM phase={phase} elapsedMs={clock.ElapsedMilliseconds} sampledWorkingSet={Environment.WorkingSet}");
    }

    [Theory]
    [InlineData("unknown-case-duplicate")]
    [InlineData("wrong-realm")]
    [InlineData("trailing")]
    public async Task StrictOriginalSoulRejectsInvalidSkippedContentOnSaveAndLoad(string scenario)
    {
        var soul = await SeedProfileAndResourceAuthorityAsync(2);
        WriteSoulWithLifeHistory(soul, 2);
        Assert.True(await _service.SaveGameAsync("valid-source", "source before mutation"));
        var source = Assert.Single(Directory.GetFiles(_files.ResolvePath("saves/manual_saves"), "*.zip"));
        var invalidRoot = soul.DeepClone().AsObject();
        invalidRoot.Remove("livesHistory");
        string text = invalidRoot.ToJsonString();
        var originalText = text;
        text = scenario switch
        {
            "unknown-case-duplicate" => text.Insert(1, "\"livesHistory\":[{\"incarnation\":1,\"INCARNATION\":1}],"),
            "wrong-realm" => text.Replace("\"currentRealm\":\"Chaos Sea\"", "\"currentRealm\":false", StringComparison.Ordinal),
            "trailing" => text + "{}",
            _ => throw new ArgumentOutOfRangeException(nameof(scenario))
        };
        Assert.NotEqual(originalText, text);
        var invalid = Encoding.UTF8.GetBytes(text);
        File.WriteAllBytes(_files.ResolvePath(SoulPath), invalid);
        Assert.False(await _service.SaveGameAsync("invalid-soul", "must not publish"));
        Assert.Single(Directory.GetFiles(_files.ResolvePath("saves/manual_saves"), "*.zip"));
        WriteSoulWithLifeHistory(soul, 2);
        RewriteManifestedSoul(source, invalid);
        var oldSoul = await HashFileAsync(_files.ResolvePath(SoulPath));
        var oldProfile = await HashFileAsync(_files.ResolvePath(AfterlifeEntityProfileState.StatePath));
        var oldGeneration = File.ReadAllBytes(_files.SessionGenerationPath);
        var sourceHash = await HashFileAsync(source);
        var loaded = await _service.LoadGameWithOutcomeAsync(source);
        Assert.Equal(LoadReplacementDisposition.NotLoaded, loaded.Disposition);
        Assert.NotNull(loaded.Failure);
        Assert.Equal(oldSoul, await HashFileAsync(_files.ResolvePath(SoulPath)));
        Assert.Equal(oldProfile, await HashFileAsync(_files.ResolvePath(AfterlifeEntityProfileState.StatePath)));
        Assert.Equal(oldGeneration, File.ReadAllBytes(_files.SessionGenerationPath));
        Assert.Equal(sourceHash, await HashFileAsync(source));
        Assert.False(File.Exists(_files.ActiveLoadTransactionJournalPath));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AlteredDetachedSoulCannotBecomeOriginalAuthority(bool changeSelectedField)
    {
        var soul = await SeedProfileAndResourceAuthorityAsync(2);
        WriteSoulWithLifeHistory(soul, 2);
        Assert.True(await _service.SaveGameAsync("source-soul", "unaltered original soul"));
        var source = Assert.Single(Directory.GetFiles(_files.ResolvePath("saves/manual_saves"), "*.zip"));
        var archiveHash = await HashFileAsync(source);
        var liveSoul = await HashFileAsync(_files.ResolvePath(SoulPath));
        var liveProfile = await HashFileAsync(_files.ResolvePath(AfterlifeEntityProfileState.StatePath));
        var liveGeneration = File.ReadAllBytes(_files.SessionGenerationPath);
        await _files.WriteFileAtomicAsync(LiveOnly, "old live");
        int changed = 0, prepared = 0;
        var state = new StateManager(_files, new(), NullLogger<StateManager>.Instance);
        var loader = new SaveLoadService(_files, state, _logger, new SaveLoadServiceHooks
        {
            AfterLoadArchiveExtractedAsync = staging =>
            {
                var file = Path.Combine(staging, SoulPath);
                var original = File.ReadAllText(file);
                var root = JsonNode.Parse(original)!.AsObject();
                if (changeSelectedField)
                    root["soulName"] = "Detached substitute";
                else
                    root["livesHistory"]!.AsArray().Clear();
                File.WriteAllText(file, root.ToJsonString(), new UTF8Encoding(false));
                Assert.NotEqual(original, File.ReadAllText(file));
                changed++;
                return Task.CompletedTask;
            },
            BeforeLoadLeaseAcquisitionAsync = () => { prepared++; return Task.CompletedTask; }
        });
        var outcome = await loader.LoadGameWithOutcomeAsync(source);
        Assert.Equal(1, changed);
        Console.WriteLine($"SOUL_STAGING_DRIFT selected={changeSelectedField} result={outcome.Disposition} prepared={prepared}");
        Assert.Equal(LoadReplacementDisposition.NotLoaded, outcome.Disposition);
        Assert.Equal(0, prepared);
        Assert.Contains("soul", outcome.Failure!.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(liveGeneration, File.ReadAllBytes(_files.SessionGenerationPath));
        Assert.Equal(liveSoul, await HashFileAsync(_files.ResolvePath(SoulPath)));
        Assert.Equal(liveProfile, await HashFileAsync(_files.ResolvePath(AfterlifeEntityProfileState.StatePath)));
        Assert.Equal("old live", await _files.ReadFileAsync(LiveOnly));
        Assert.Equal(archiveHash, await HashFileAsync(source));
        Assert.False(File.Exists(_files.ActiveLoadTransactionJournalPath));
    }

    private async Task<JsonObject> SeedProfileAndResourceAuthorityAsync(int lives)
    {
        var soul = JsonNode.Parse("""
            {"soulName":"Проверка потока","soulFormDescription":"Светлая искра",
             "currentRealm":"Chaos Sea","currentIncarnation":1,
             "inkFeathers":{"current":7,"total":7},
             "enlightenment":{"currentTier":"Новичок","experience":7,"level":0},
             "afterlifeCombatProfile":{"spiritFocusTier":0,"artTiers":{"guard":2,"recover_spiritual_power":0}}}
            """)!.AsObject();
        soul["currentIncarnation"] = lives;
        var profile = JsonNode.Parse("""
            {"schemaVersion":1,"profiles":[{"actorType":"player_soul","actorId":"player_soul",
            "displayName":"Проверка потока","realm":"Chaos Sea",
            "currencies":{"inkFeathers":0,"lightSparks":0},
            "progression":{"enlightenment":{"experience":0,"tier":0},"radiance":{"experience":0,"tier":0}},
            "standardArts":{"guard":0,"recover_spiritual_power":0},
            "progressionStrategy":{"strategyId":"strategy_player","priorityOrder":["guard"],
            "lastAutoProgressionCycleKey":"chaos:14"},"progressionLedger":[]}]}
            """)!.AsObject();
        var bootstrap = ResourceBootstrapStateBuilder.BuildPristine();
        Assert.True(bootstrap.IsValid, string.Join(Environment.NewLine, bootstrap.Issues));
        var plan = await CanonicalResourceQuartetTransaction.ComposeExplicitBootstrapAsync(
            bootstrap.Definitions!, bootstrap.State!, bootstrap.History!,
            new AfterlifeOwnerResourceAcceptedState(Profiles: profile, SoulState: soul),
            static _ => Task.FromResult<string?>(null));
        Assert.True(plan.IsValid, string.Join(Environment.NewLine, plan.Issues));
        foreach (var (path, document) in plan.OwnerAfterImages)
            await _files.WriteFileAtomicAsync(path, document.ToJsonString());
        await _files.WriteFileAtomicAsync(ResourceMaterializationContract.DefinitionsPath, plan.Definitions.ToCanonicalJson());
        await _files.WriteFileAtomicAsync(ResourceMaterializationContract.StatePath, plan.StateAfterImage!.ToCanonicalJson());
        await _files.WriteFileAtomicAsync(ResourceMaterializationContract.HistoryPath, plan.HistoryAfterImage!.ToCanonicalJson());
        await _files.WriteFileAtomicAsync(CanonicalResourceOwnerAuthorityComposer.AuthorityPath, plan.CanonicalAuthorityJson!);
        // Explicitly retain the stale but structurally valid player mirror.
        // Currency and standard-art mirrors aren't the resource owner's
        // source authority. The genuine Load projection must repair them.
        var staleMirror = plan.OwnerAfterImages[AfterlifeEntityProfileState.StatePath].DeepClone().AsObject();
        var stalePlayer = Assert.IsType<JsonObject>(Assert.Single(staleMirror["profiles"]!.AsArray()));
        var rawPlayer = Assert.IsType<JsonObject>(Assert.Single(profile["profiles"]!.AsArray()));
        foreach (var field in new[] { "currencies", "progression", "standardArts", "progressionStrategy" })
            stalePlayer[field] = rawPlayer[field]!.DeepClone();
        // Retain the bootstrap's exact owner identity and resource bindings;
        // only the already client-owned mirror fields are deliberately stale.
        await _files.WriteFileAtomicAsync(AfterlifeEntityProfileState.StatePath, staleMirror.ToJsonString());
        return plan.OwnerAfterImages[SoulPath].DeepClone().AsObject();
    }

    private void WriteSoulWithLifeHistory(JsonObject smallSoul, int lives)
    {
        using var stream = new FileStream(_files.ResolvePath(SoulPath), FileMode.Create, FileAccess.Write);
        using var json = new Utf8JsonWriter(stream);
        json.WriteStartObject();
        foreach (var property in smallSoul)
        {
            if (property.Key == "livesHistory") continue;
            json.WritePropertyName(property.Key);
            if (property.Value == null) json.WriteNullValue();
            else property.Value.WriteTo(json);
        }
        json.WriteStartArray("livesHistory");
        var summary = new string('x', 1800);
        for (int i = 1; i <= lives; i++)
        {
            // Match the actual life-record producer's canonical shape,
            // with many small genuine records rather than one giant token.
            json.WriteStartObject();
            json.WriteNumber("incarnation", i);
            json.WriteString("summary", $"Life {i}: {summary}");
            json.WriteString("endedAt", DateTime.UnixEpoch.AddDays(i).ToString("o"));
            json.WriteNumber("turnsLived", 100);
            json.WriteEndObject();
        }
        json.WriteEndArray();
        json.WriteEndObject();
        json.Flush();
    }

    private static void RewriteManifestedSoul(string source, byte[] replacement)
    {
        using var zip = ZipFile.Open(source, ZipArchiveMode.Update);
        var soul = zip.GetEntry(SoulPath)!;
        soul.Delete();
        using (var output = zip.CreateEntry(SoulPath).Open()) output.Write(replacement);
        var manifestEntry = zip.GetEntry(ManifestPath)!;
        JsonObject manifest;
        using (var input = manifestEntry.Open()) manifest = Assert.IsType<JsonObject>(JsonNode.Parse(input));
        manifestEntry.Delete();
        var row = Assert.Single(manifest["entries"]!.AsArray(), item =>
            item!["path"]!.GetValue<string>() == SoulPath)!.AsObject();
        row["length"] = replacement.LongLength;
        row["sha256"] = Convert.ToHexString(SHA256.HashData(replacement));
        using var target = zip.CreateEntry(ManifestPath).Open();
        target.Write(Encoding.UTF8.GetBytes(manifest.ToJsonString()));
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
