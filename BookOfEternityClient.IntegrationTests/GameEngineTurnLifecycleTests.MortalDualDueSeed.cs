using System.Text.Json;
using System.Text.Json.Nodes;
using BookOfEternityClient.Models;
using BookOfEternityClient.Services;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed partial class GameEngineTurnLifecycleTests
{
    [Fact]
    public async Task MortalLiveSeed_FirstOrdinaryRequestCarriesExactlyOneWorldAndFactionCycle()
    {
        using var owned = new CleanupOwnedFixture(_rootPath, line => _directGachaOutput?.WriteLine(line));
        var authorCalls = 0;
        var runtime = await CreateMortalLivingWorldJourneyAsync(async request =>
        {
            authorCalls++;
            var control = Assert.IsType<ProgressionControl>(request.ProgressionControl);
            Assert.Equal(1, control.WorldCyclesAlreadyPendingBeforeTurn);
            Assert.Equal(1, control.FactionCyclesAlreadyPendingBeforeTurn);
            Assert.Equal(1921, control.CurrentWorldTimeInMinutes);
            Assert.Equal(1680, control.LastWorldSimulationTimeInMinutes);
            Assert.Equal(480, control.LastFactionSimulationTimeInMinutes);
            Assert.True(control.MustEvaluateWorldProgression);
            Assert.True(control.MustEvaluateFactionProgression);
            await using (var lease = await _fs.AcquireCanonicalWriteLeaseAsync())
            {
                var signed = PendingTurnSnapshotReader.ReadCurrent(_fs, lease,
                    [MortalLivingWorldSource.WorldTimePath, ProgressionScheduleService.SchedulePath,
                        "game_state/npcs/npc_core.json", "game_state/world/world_map.json",
                        "game_state/factions/faction_projects.json"]);
                Assert.True(signed.Success, JsonSerializer.Serialize(signed.Issues));
            }
            var audit = new JsonArray();
            foreach (var scope in new[] { "npcs", "factions", "locations", "projects", "world" })
                audit.Add(new JsonObject { ["scope"] = scope, ["reason"] = "Проверено исходное состояние; значимых изменений нет." });
            await _fs.WriteFileAtomicAsync(MortalLivingWorldSource.ReportPath, new JsonObject
            {
                ["schemaVersion"] = 1, ["sessionId"] = request.SessionId, ["requestId"] = request.RequestId,
                ["turn"] = request.TurnNumber, ["fromMinute"] = 480, ["toMinute"] = 1921,
                ["resolution"] = "noSignificantChange", ["audit"] = audit, ["events"] = new JsonArray()
            }.ToJsonString());
            await WriteMortalLivingWorldJourneyOutputAsync(request, "В покоях тихо.", [MortalLivingWorldSource.ReportPath]);
        }, MortalLiveSeedBuilder.SeedOffscreenDualDueAsync);
        await runtime.Engine.ProcessPlayerTurn("Прислушаться в покоях.");
        Assert.Equal(1, authorCalls);
        Assert.True(runtime.GameLoop.TurnNumber == 42, _journeyLogger.Describe());
        Assert.False(_fs.FileExists(MortalLivingWorldSource.ReportPath));
        var after = JsonNode.Parse((await _fs.ReadFileAsync(ProgressionScheduleService.SchedulePath))!)!;
        Assert.Equal(1920, after["lastWorldSimulationTimeInMinutes"]!.GetValue<int>());
        Assert.Equal(1920, after["lastFactionSimulationTimeInMinutes"]!.GetValue<int>());
    }
}
