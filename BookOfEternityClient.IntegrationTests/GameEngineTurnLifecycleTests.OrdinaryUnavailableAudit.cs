using System.Text.Json.Nodes;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed partial class GameEngineTurnLifecycleTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("{malformed")]
    public async Task OrdinaryAuditGate_UnavailableLateReviewRestoresOnceWithoutRedispatch(string? reply)
    {
        using var owned = new CleanupOwnedFixture(_rootPath, line => _directGachaOutput?.WriteLine(line));
        const string story = "stories/mortal_life_2.jsonl";
        const string ready = "ready/turn_complete.json";
        const string repair = "game_state/control/validation_repair_request.json";
        const string prose = "Свет фонаря погас, пока вы ждали.";
        var gmDispatches = 0;
        var reviewCalls = 0;
        var interrupted = new OperationCanceledException("Pause after the initial Ready for real idle completion.");
        var runtime = await CreateMortalLivingWorldJourneyAsync(async request =>
        {
            gmDispatches++;
            var time = JsonNode.Parse((await _fs.ReadFileAsync(MortalLivingWorldSource.WorldTimePath))!)!.AsObject();
            time["currentTimeInMinutes"] = time["currentTimeInMinutes"]!.GetValue<long>() + 5;
            time["timeOfDay"] = "08:05";
            await _fs.WriteFileAtomicAsync(MortalLivingWorldSource.WorldTimePath, time.ToJsonString());
            await WriteMortalLivingWorldJourneyOutputAsync(request, prose,
                [MortalLivingWorldSource.WorldTimePath], omitNoDueProgressionReport: true);
            throw interrupted;
        }, reviewAudit: packet =>
        {
            reviewCalls++;
            Assert.Equal(prose, Assert.Single(packet.Documents, doc => doc.Id == "narrative.response").Text);
            Assert.False(_fs.FileExists(story));
            Assert.False(_fs.FileExists(repair));
            return Task.FromResult(reply);
        }, beforeLateAcceptedMaterialization: () =>
            Task.FromException(new InvalidOperationException("Unreviewed late prose must not materialize.")));
        var originalClock = await _fs.ReadFileBytesAsync(MortalLivingWorldSource.WorldTimePath);

        Assert.Same(interrupted,
            await Record.ExceptionAsync(() => runtime.Engine.ProcessPlayerTurn("Подождать пять минут.")));
        Assert.True(_fs.FileExists(ready));
        Assert.True(_fs.FileExists(LiveTurnPreparationService.PendingTurnSnapshotManifestPath));
        Assert.Equal(0, reviewCalls);

        for (var tick = 0; tick < 3; tick++)
        {
            await runtime.Engine.ProcessLateTerminalAndIdleTransitionsForCurrentSessionAsync();
            Assert.Equal(1, reviewCalls);
            Assert.Equal(1, gmDispatches);
            Assert.Equal(41, runtime.GameLoop.TurnNumber);
            Assert.False(_fs.FileExists(story));
            Assert.False(_fs.FileExists(repair));
            Assert.False(_fs.FileExists(ready));
            Assert.False(_fs.FileExists(LiveTurnPreparationService.PendingTurnSnapshotManifestPath));
            Assert.Equal(originalClock, await _fs.ReadFileBytesAsync(MortalLivingWorldSource.WorldTimePath));
        }
    }
}
