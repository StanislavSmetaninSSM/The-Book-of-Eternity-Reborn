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
public sealed class SaveArchiveSkillClosureStreamingTests : IDisposable
{
    private const string ActivePath = ValidationService.CanonicalActiveSkillsPath;
    private const string MasteryPath = ValidationService.CanonicalSkillMasteryPath;
    private const string LiveOnly = "lore/skill-closure-stream-old-live.bin";
    private const long FormerEntryLimit = 64L * 1024 * 1024;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "boe-skill-closure-stream-" + Guid.NewGuid().ToString("N"));
    private readonly FileSystemManager _files;
    private readonly StateManager _state;
    private readonly PortableSaveFixture.CaptureLogger _logger = new();

    public SaveArchiveSkillClosureStreamingTests()
    {
        Directory.CreateDirectory(_root);
        _files = new FileSystemManager(_root, NullLogger<FileSystemManager>.Instance);
        _state = PortableSaveFixture.Seed(_files);
    }

    [Fact]
    public Task ActualWriterSmallSkillPairLoadsWithExactClosure() => VerifyAsync(2, false);

    [Fact]
    public Task ActualWriterLargeValidSkillDescriptionsLoadWithExactClosure() => VerifyAsync(64, true);

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public async Task DetachedSkillPairCannotReplaceAdmittedOriginal(bool manifested, bool changeActive)
    {
        await WriteSkillPairAsync(2, false);
        var service = new SaveLoadService(_files, _state, _logger);
        Assert.True(await service.SaveGameAsync("skill-stage-drift", "Canonical source"));
        var source = Assert.Single(Directory.GetFiles(_files.ResolvePath("saves/manual_saves"), "*.zip"));
        if (!manifested)
        {
            using var archive = ZipFile.Open(source, ZipArchiveMode.Update);
            archive.GetEntry("save_manifest.json")!.Delete();
        }

        var sourceHash = await HashFileAsync(source);
        var activeHash = await HashFileAsync(_files.ResolvePath(ActivePath));
        var masteryHash = await HashFileAsync(_files.ResolvePath(MasteryPath));
        var generation = File.ReadAllBytes(_files.SessionGenerationPath);
        await _files.WriteFileAtomicAsync(LiveOnly, "old live");
        int changes = 0, prepared = 0;
        var loader = new SaveLoadService(_files, _state, _logger, new SaveLoadServiceHooks
        {
            AfterLoadArchiveExtractedAsync = staging =>
            {
                var activeFile = Path.Combine(staging, ActivePath);
                var masteryFile = Path.Combine(staging, MasteryPath);
                var path = changeActive ? activeFile : masteryFile;
                var original = File.ReadAllText(path);
                var root = JsonNode.Parse(original)!.AsObject();
                if (changeActive)
                    root["activeSkillChanges"]![0]!["skillDescription"] = "Detached altered but legal notes.";
                else
                    root["skillMasteryChanges"]![0]!["newCurrentMasteryProgress"] = 8;
                var changed = root.ToJsonString();
                Assert.NotEqual(original, changed);
                File.WriteAllText(path, changed, new UTF8Encoding(false));
                Assert.Empty(ValidationService.ValidateCanonicalPlayerSkillMastery(
                    File.ReadAllText(activeFile), File.ReadAllText(masteryFile)));
                changes++;
                return Task.CompletedTask;
            },
            BeforeLoadLeaseAcquisitionAsync = () => { prepared++; return Task.CompletedTask; }
        });
        var result = await loader.LoadGameWithOutcomeAsync(source);
        Assert.Equal(1, changes);
        Assert.Equal(LoadReplacementDisposition.NotLoaded, result.Disposition);
        Assert.Equal(0, prepared);
        Assert.Contains("Detached skill state", result.Failure!.Message, StringComparison.Ordinal);
        Assert.Equal(generation, File.ReadAllBytes(_files.SessionGenerationPath));
        Assert.Equal(activeHash, await HashFileAsync(_files.ResolvePath(ActivePath)));
        Assert.Equal(masteryHash, await HashFileAsync(_files.ResolvePath(MasteryPath)));
        Assert.Equal(sourceHash, await HashFileAsync(source));
        Assert.Equal("old live", await _files.ReadFileAsync(LiveOnly));
        Assert.False(File.Exists(_files.ActiveLoadTransactionJournalPath));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OrdinarySaveResolvesUniqueSkillCaseAliasBeforeCopy(bool valid)
    {
        await WriteSkillPairAsync(2, false);
        var active = _files.ResolvePath(ActivePath);
        var aliasPath = ActivePath[..(ActivePath.LastIndexOf('/') + 1)] + "SKILLS_ACTIVE.JSON";
        var alias = _files.ResolvePath(aliasPath);
        var temporary = active + ".case-move";
        File.Move(active, temporary);
        File.Move(temporary, alias);
        if (!valid)
        {
            var root = JsonNode.Parse(File.ReadAllText(alias))!.AsObject();
            root["activeSkillChanges"]![0]!["skillName"] = "Unrelated Practice";
            File.WriteAllText(alias, root.ToJsonString(), new UTF8Encoding(false));
        }
        var activeHash = await HashFileAsync(alias);
        var masteryHash = await HashFileAsync(_files.ResolvePath(MasteryPath));
        var service = new SaveLoadService(_files, _state, _logger);
        var saved = await service.SaveGameAsync("skill-case-alias", "Canonical skill alias");
        Assert.Equal(valid, saved);
        Assert.Equal(activeHash, await HashFileAsync(alias));
        Assert.Equal(masteryHash, await HashFileAsync(_files.ResolvePath(MasteryPath)));
        if (!valid)
        {
            Assert.Contains(_logger.Errors, error => error.ToString().Contains("skill_mastery_unknown_active_skill", StringComparison.Ordinal));
            Assert.Empty(await service.GetAvailableSavesAsync("saves/manual_saves"));
            return;
        }
        Assert.Single(await service.GetAvailableSavesAsync("saves/manual_saves"));
        var archivePath = Assert.Single(Directory.GetFiles(_files.ResolvePath("saves/manual_saves"), "*.zip"));
        using (var archive = ZipFile.OpenRead(archivePath))
        {
            var entry = Assert.IsType<ZipArchiveEntry>(archive.GetEntry(aliasPath));
            await using var source = entry.Open();
            Assert.Equal(activeHash, Convert.ToHexString(await SHA256.HashDataAsync(source)));
        }
        var outcome = await service.LoadGameWithOutcomeAsync(archivePath);
        Assert.Equal(LoadReplacementDisposition.Committed, outcome.Disposition);
        Assert.Equal(activeHash, await HashFileAsync(_files.ResolvePath(ActivePath)));
        Assert.Equal(masteryHash, await HashFileAsync(_files.ResolvePath(MasteryPath)));
        if (OperatingSystem.IsLinux()) Assert.False(File.Exists(alias));
        Assert.False(File.Exists(_files.ActiveLoadTransactionJournalPath));
    }

    private async Task VerifyAsync(int skillCount, bool large)
    {
        var clock = Stopwatch.StartNew();
        await WriteSkillPairAsync(skillCount, large);
        var activeFile = _files.ResolvePath(ActivePath);
        var activeLength = new FileInfo(activeFile).Length;
        if (large) Assert.True(activeLength > FormerEntryLimit, $"Actual skill bytes: {activeLength}");
        else Assert.True(activeLength < FormerEntryLimit);
        var before = new Dictionary<string, (long Length, string Hash)>(StringComparer.Ordinal);
        foreach (var path in new[] { ActivePath, MasteryPath })
        {
            var file = _files.ResolvePath(path);
            before.Add(path, (new FileInfo(file).Length, await HashFileAsync(file)));
        }
        Assert.Empty(ValidationService.ValidateCanonicalPlayerSkillMastery(
            await _files.ReadFileAsync(ActivePath), await _files.ReadFileAsync(MasteryPath)));
        Report("fixture");

        var service = new SaveLoadService(_files, _state, _logger);
        Assert.True(await service.SaveGameAsync("skill-closure-stream", "Current canonical skill closure"),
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
                await using (var source = member.Open())
                    Assert.Equal(pair.Value.Hash, Convert.ToHexString(await SHA256.HashDataAsync(source)));
                var row = Assert.Single(manifest.RootElement.GetProperty("entries").EnumerateArray(),
                    item => item.GetProperty("path").GetString() == pair.Key);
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
        _files.DeleteFile(ActivePath);
        Assert.False(_files.FileExists(ActivePath));
        await _files.WriteFileAtomicAsync(LiveOnly, "old live");
        var receiver = new FileSystemManager(_root, NullLogger<FileSystemManager>.Instance);
        var receiverState = new StateManager(receiver, new(), NullLogger<StateManager>.Instance);
        var load = new SaveLoadService(receiver, receiverState, _logger);
        var outcome = await load.LoadGameWithOutcomeAsync(archivePath);
        Report("load");
        Console.WriteLine($"SKILL_CLOSURE_STREAM count={skillCount} bytes={activeLength} raw={raw?.Message ?? "accepted"} listed={listing.Count} disposition={outcome.Disposition} failure={outcome.Failure?.Message}");
        if (outcome.Disposition == LoadReplacementDisposition.NotLoaded)
        {
            Assert.Equal(oldGeneration, File.ReadAllBytes(receiver.SessionGenerationPath));
            Assert.Equal("old live", await receiver.ReadFileAsync(LiveOnly));
            Assert.False(receiver.FileExists(ActivePath));
            Assert.Equal(before[MasteryPath].Hash, await HashFileAsync(receiver.ResolvePath(MasteryPath)));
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
        // Independent existing full-string current-pair closure check after
        // exact restored bytes. This is a bounded test oracle, not a claim
        // that all later gameplay readers have been migrated.
        Assert.Empty(ValidationService.ValidateCanonicalPlayerSkillMastery(
            await receiver.ReadFileAsync(ActivePath), await receiver.ReadFileAsync(MasteryPath)));
        Report("closure-readback");

        void Report(string phase) => Console.WriteLine(
            $"SKILL_CLOSURE_STREAM phase={phase} elapsedMs={clock.ElapsedMilliseconds} sampledWorkingSet={Environment.WorkingSet}");
    }

    private async Task WriteSkillPairAsync(int count, bool large)
    {
        var examplePath = Path.Combine(TestRepoPaths.RepoRoot, "FileSystemExample", "validator_fixtures",
            "skill_mastery_semantics", "fixed", "skills_active.json");
        var template = JsonNode.Parse(await File.ReadAllTextAsync(examplePath))!
            ["activeSkillChanges"]!.AsArray()[0]!.AsObject();
        Directory.CreateDirectory(Path.GetDirectoryName(_files.ResolvePath(ActivePath))!);
        Directory.CreateDirectory(Path.GetDirectoryName(_files.ResolvePath(MasteryPath))!);
        using (var output = new FileStream(_files.ResolvePath(ActivePath), FileMode.Create, FileAccess.Write))
        using (var writer = new Utf8JsonWriter(output))
        {
            writer.WriteStartObject();
            writer.WriteStartArray("activeSkillChanges");
            for (int index = 0; index < count; index++)
            {
                var skill = template.DeepClone().AsObject();
                var name = Name(index);
                skill["skillName"] = name;
                skill["combatEffect"]!["actionName"] = name;
                // The older mastery fixture predates the required Damage poise field.
                skill["combatEffect"]!["effects"]![0]!["poiseDamage"] = "10%";
                skill["skillDescription"] = large ? LongSkillNotes(index) : $"Practice notes for {name}.";
                // This is a schema-valid boundary stress of a legal skill
                // description, not a claim about 64 actually played skills.
                using var row = JsonDocument.Parse(skill.ToJsonString());
                var issues = new List<ValidationIssue>();
                MortalSkillProfileContract.ValidateActiveSkillObject(row.RootElement, $"activeSkillChanges[{index}]", issues);
                Assert.True(issues.All(issue => issue.Severity != IssueSeverity.Error),
                    string.Join(Environment.NewLine, issues));
                skill.WriteTo(writer);
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        using var masteryOutput = new FileStream(_files.ResolvePath(MasteryPath), FileMode.Create, FileAccess.Write);
        using var masteryWriter = new Utf8JsonWriter(masteryOutput);
        masteryWriter.WriteStartObject();
        masteryWriter.WriteStartArray("skillMasteryChanges");
        for (int index = 0; index < count; index++)
        {
            masteryWriter.WriteStartObject();
            masteryWriter.WriteString("skillName", Name(index));
            masteryWriter.WriteNumber("newMasteryLevel", 2);
            masteryWriter.WriteNumber("newCurrentMasteryProgress", 7);
            masteryWriter.WriteNumber("newMasteryProgressNeeded", 100);
            masteryWriter.WriteBoolean("masteryLeveledUp", false);
            masteryWriter.WriteEndObject();
        }
        masteryWriter.WriteEndArray();
        masteryWriter.WriteEndObject();
    }

    private static string Name(int index) => $"Mortal Practice {index:D3}";

    private static string LongSkillNotes(int skill)
    {
        var text = new StringBuilder(1_100_000);
        int section = 0;
        while (text.Length < 1_100_000)
        {
            text.Append("Practice archive for skill ").Append(skill).Append(", passage ").Append(section++)
                .Append(": observe the weather and the terrain, note the movements, adjust the treatment of the instrument, ")
                .Append("record the results of the exercise and compare the next attempt to the previous experience. ");
        }
        return text.ToString();
    }

    private static async Task<string> HashFileAsync(string path)
    {
        await using var source = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(source));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }
}
