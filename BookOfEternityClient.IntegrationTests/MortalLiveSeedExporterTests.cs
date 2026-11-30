using System.Security.Cryptography;
using System.Text.Json.Nodes;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class MortalLiveSeedExporterTests
{
    [Fact]
    public async Task InitialExportIsValidatedCoherentSetupOnlyAndCannotOverwrite()
    {
        var root = Path.Combine(TestDiagnosticPaths.Root, "mortal-live-seed", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var basePath = Path.Combine(root, "play");
            var manifest = Path.Combine(root, "seed-manifest.json");
            await MortalLiveSeedExporter.ExportAsync(basePath, TestRepoPaths.BaseSessionRoot, manifest);
            var fs = new FileSystemManager(basePath, NullLogger<FileSystemManager>.Instance);
            var requiredLore = new[] { "lore/codex_entries.json", "lore/current_world/world_setting.json",
                "lore/current_world/geography.json", "lore/current_world/history.json",
                "lore/current_world/cultures.json", "lore/current_world/threats.json" };
            Assert.Equal(requiredLore.OrderBy(p => p, StringComparer.Ordinal),
                Directory.GetFiles(Path.Combine(fs.GameSessionPath, "lore"), "*", SearchOption.AllDirectories)
                    .Select(p => Path.GetRelativePath(fs.GameSessionPath, p).Replace('\\', '/')).OrderBy(p => p, StringComparer.Ordinal));
            foreach (var relative in requiredLore)
                Assert.Equal(await File.ReadAllBytesAsync(Path.Combine(TestRepoPaths.BaseSessionRoot, relative)),
                    await File.ReadAllBytesAsync(Path.Combine(fs.GameSessionPath, relative)));
            var validator = new ValidationService(fs, NullLogger<ValidationService>.Instance);
            Assert.Empty(await validator.ValidateGameStateAsync());
            var receipt = JsonNode.Parse(await File.ReadAllTextAsync(manifest))!;
            Assert.Equal("seeded-live-mortal", receipt["kind"]!.GetValue<string>());
            Assert.Equal(41, receipt["setupTurn"]!.GetValue<int>());
            Assert.False(receipt["acceptedGmTurn"]!.GetValue<bool>());
            var chat = JsonNode.Parse((await fs.ReadFileAsync("game_state/history/chat_log.json"))!)!;
            Assert.Equal(receipt["sessionId"]!.GetValue<string>(), chat["sessionId"]!.GetValue<string>());
            var story = (await fs.ReadFileAsync(MortalLiveSeedExporter.StoryPath))!;
            var entry = JsonNode.Parse(Assert.Single(story.Split('\n', StringSplitOptions.RemoveEmptyEntries)))!;
            Assert.Equal(41, entry["turn"]!.GetValue<int>());
            Assert.Equal("[TEST SETUP ONLY]", entry["player"]!.GetValue<string>());
            Assert.Null(entry["requestId"]);
            var rawStory = await File.ReadAllBytesAsync(Path.Combine(fs.GameSessionPath, MortalLiveSeedExporter.StoryPath));
            Assert.Equal(new byte[] { 0xef, 0xbb, 0xbf }, rawStory[..3]);
            Assert.Equal((byte)'\n', rawStory[^1]);
            Assert.Equal(Convert.ToHexString(SHA256.HashData(rawStory.AsSpan(0, rawStory.Length - 1))).ToLowerInvariant(),
                receipt["setupStoryEntrySha256"]!.GetValue<string>());
            var allStories = Directory.GetFiles(Path.Combine(fs.GameSessionPath, "stories"), "*", SearchOption.AllDirectories);
            Assert.Single(allStories);
            var allTurns = allStories.SelectMany(path => File.ReadAllLines(path)).Where(line => !string.IsNullOrWhiteSpace(line))
                .Select(line => JsonNode.Parse(line)!["turn"]!.GetValue<int>()).ToArray();
            Assert.Equal(41, allTurns.Max());
            Assert.False(Directory.Exists(Path.Combine(basePath, ".boe_runtime/gm-runs")));
            Assert.False(Directory.Exists(Path.Combine(fs.GameSessionPath, "queue")));
            foreach (var directory in new[] { "ready", "input", "output" })
            {
                var path = Path.Combine(fs.GameSessionPath, directory);
                Assert.False(File.Exists(path));
                if (Directory.Exists(path)) Assert.Empty(Directory.EnumerateFileSystemEntries(path));
            }

            var soul = JsonNode.Parse((await fs.ReadFileAsync("game_state/meta/soul_state.json"))!)!;
            Assert.Equal("Mortal World", soul["currentRealm"]!.GetValue<string>());
            Assert.Equal(2, soul["currentIncarnation"]!.GetValue<int>());
            foreach (var path in new[] { "input/turn_request.json", "game_state/control/pending_turn_snapshot.json",
                "game_state/control/pending_turn_snapshot.authority.json", "ready/turn_complete.json",
                "game_state/control/gm_bridge_status.json" }) Assert.False(fs.FileExists(path), path);
            var before = Inventory();
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                MortalLiveSeedExporter.ExportAsync(basePath, TestRepoPaths.BaseSessionRoot, manifest));
            Assert.Equal(before, Inventory());
            string[] Inventory() => Directory.GetFiles(root, "*", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal)
                .Select(p => Path.GetRelativePath(root, p) + ":" + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p)))).ToArray();
        }
        finally { Directory.Delete(root, recursive: true); }
    }
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OccupiedBaseOrManifestRefusesBeforeAnyCopy(bool occupiedBase)
    {
        var root = Path.Combine(TestDiagnosticPaths.Root, "mortal-live-seed-refusal", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var basePath = Path.Combine(root, "play");
            var manifest = Path.Combine(root, "seed-manifest.json");
            if (occupiedBase) Directory.CreateDirectory(basePath);
            var sentinel = occupiedBase ? Path.Combine(basePath, "sentinel.bin") : manifest;
            await File.WriteAllBytesAsync(sentinel, [0, 255, 9, 10]);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                MortalLiveSeedExporter.ExportAsync(basePath, TestRepoPaths.BaseSessionRoot, manifest));
            Assert.Equal(new byte[] { 0, 255, 9, 10 }, await File.ReadAllBytesAsync(sentinel));
            Assert.Single(Directory.GetFiles(root, "*", SearchOption.AllDirectories));
            if (occupiedBase) Assert.False(File.Exists(manifest));
            else Assert.False(Directory.Exists(basePath));
        }
        finally { Directory.Delete(root, true); }
    }
    [Theory]
    [InlineData("mortal-live-offscreen-seed-export", false)]
    [InlineData("mortal-live-offscreen-dual-due-seed-export", true)]
    public async Task OffscreenExportCreatesConnectedMortalBaselineWithoutAnAcceptedTurn(string command, bool dualDue)
    {
        var root = Path.Combine(TestDiagnosticPaths.Root, "mortal-live-offscreen-seed", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var basePath = Path.Combine(root, "play");
            var manifest = Path.Combine(root, "seed.json");
            Assert.Equal(0, await NativeHostScenarioDriver.Main(
                [command, basePath, TestRepoPaths.BaseSessionRoot, manifest]));
            var fs = new FileSystemManager(basePath, NullLogger<FileSystemManager>.Instance);
            async Task<JsonNode> Read(string path) => JsonNode.Parse((await fs.ReadFileAsync(path))!)!;
            var clock = await Read(MortalLivingWorldSource.WorldTimePath);
            Assert.Equal(dualDue ? 1921 : 480, clock["currentTimeInMinutes"]!.GetValue<int>());
            Assert.Equal(dualDue, fs.FileExists(ProgressionScheduleService.SchedulePath));
            if (dualDue)
            {
                var schedule = await Read(ProgressionScheduleService.SchedulePath);
                Assert.Equal("Mortal World", schedule["currentRealm"]!.GetValue<string>());
                Assert.True(schedule["hasAuthoritativeWorldTimeBaseline"]!.GetValue<bool>());
                Assert.Equal(1921, schedule["currentWorldTimeInMinutes"]!.GetValue<int>());
                Assert.Equal(1680, schedule["lastWorldSimulationTimeInMinutes"]!.GetValue<int>());
                Assert.Equal(480, schedule["lastFactionSimulationTimeInMinutes"]!.GetValue<int>());
                Assert.Equal(0, schedule["pendingWorldCycles"]!.GetValue<int>());
                Assert.Equal(0, schedule["pendingFactionCycles"]!.GetValue<int>());
            }
            var map = await Read("game_state/world/world_map.json");
            var playerLocation = (await Read("game_state/world/current_location.json"))["locationId"]!.GetValue<string>();
            var roads = map["links"]!.AsArray();
            var route = Assert.Single(roads.Where(row =>
                row!["sourceLocationId"]!.GetValue<string>() == "loc_journey_town" &&
                row["targetLocationId"]!.GetValue<string>() == "loc_journey_forest"));
            Assert.Equal("open", route!["access"]!["state"]!.GetValue<string>());
            Assert.NotEqual("loc_journey_town", playerLocation);
            var index = await Read(MortalLocationIdentityState.StatePath);
            var linkIndex = Assert.Single(index["linkEntries"]!.AsArray())!;
            Assert.True(JsonNode.DeepEquals(route["linkId"], linkIndex["linkId"]));
            Assert.True(JsonNode.DeepEquals(route["sourceLocationId"], linkIndex["sourceLocationId"]));
            Assert.True(JsonNode.DeepEquals(route["targetLocationId"], linkIndex["targetLocationId"]));
            Assert.Equal(40, linkIndex["sourceTurn"]!.GetValue<int>());
            foreach (var id in new[] { "loc_journey_town", "loc_journey_forest" })
            {
                var placeIndex = Assert.Single(index["locationEntries"]!.AsArray(),
                    row => row!["locationId"]!.GetValue<string>() == id)!;
                Assert.Equal(40, placeIndex["sourceTurn"]!.GetValue<int>());
            }
            Assert.Equal(3, map["locations"]!.AsArray().Count);
            var forest = Assert.Single(map["locations"]!.AsArray().Where(row =>
                row!["locationId"]!.GetValue<string>() == "loc_journey_forest"))!;
            Assert.NotEqual(playerLocation, forest["locationId"]!.GetValue<string>());
            var spores = Assert.Single(forest["activeThreats"]!.AsArray())!;
            Assert.Equal("threat_journey_spores", spores["threatId"]!.GetValue<string>());
            Assert.Equal(0, spores["currentActivity"]!["timeSpentMinutes"]!.GetValue<int>());
            var forestState = Assert.Single(forest["customStates"]!.AsArray())!;
            Assert.Equal(0, forestState["infectionStage"]!.GetValue<int>());

            var npcs = await Read("game_state/npcs/npc_core.json");
            Assert.Empty(npcs["NPCsInScene"]!.AsArray());
            var actors = npcs["UpdateNPCs"]!.AsArray();
            Assert.Equal(2, actors.Count);
            foreach (var id in new[] { "npc_journey_captain", "npc_journey_courier" })
            {
                var actor = Assert.Single(actors.Where(row => row!["NPCId"]!.GetValue<string>() == id))!;
                Assert.Equal("loc_journey_town", actor["currentLocationId"]!.GetValue<string>());
                Assert.Equal(0, actor["currentActivity"]!["timeSpentMinutes"]!.GetValue<int>());
                Assert.Empty(actor["inventory"]!.AsArray());
            }
            var faction = Assert.Single((await Read("game_state/factions/faction_core.json"))["factions"]!.AsArray())!;
            Assert.Equal("faction_journey_guild", faction["factionId"]!.GetValue<string>());
            var project = Assert.Single((await Read("game_state/factions/faction_projects.json"))["activeProjects"]!.AsArray())!;
            Assert.Equal("faction_journey_guild", project["factionId"]!.GetValue<string>());
            Assert.Equal("project_journey_road", project["projectId"]!.GetValue<string>());
            Assert.Equal(0, project["timeSpentMinutes"]!.GetValue<int>());
            var validator = new ValidationService(fs, NullLogger<ValidationService>.Instance);
            Assert.Empty(await SessionOperationContext.RunParticipatingCurrentSessionAsync(fs,
                validator.ValidateOrdinaryPreSendGameStateAsync));
            var seed = JsonNode.Parse(await File.ReadAllTextAsync(manifest))!;
            Assert.Equal(41, seed["setupTurn"]!.GetValue<int>());
            Assert.False(seed["acceptedGmTurn"]!.GetValue<bool>());
            Assert.False(fs.FileExists("input/turn_request.json"));
            Assert.False(fs.FileExists(MortalLivingWorldSource.HistoryPath));
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
