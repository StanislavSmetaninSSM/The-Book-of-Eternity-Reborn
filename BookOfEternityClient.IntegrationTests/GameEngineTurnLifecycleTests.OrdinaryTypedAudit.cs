using BookOfEternityClient.Services;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed partial class GameEngineTurnLifecycleTests
{
    [Theory]
    [InlineData("not-configured", true)]
    [InlineData("unavailable", false)]
    [InlineData("wrong-packet", false)]
    [InlineData("approved", true)]
    public async Task OrdinaryAuditGate_ConsumesOnlyCurrentTypedReviewerResult(string mode, bool accepted)
    {
        using var owned = new CleanupOwnedFixture(_rootPath, line => _directGachaOutput?.WriteLine(line));
        const string prose = "Переправа открыта. Вы ждёте в покоях.";
        const string storyPath = "stories/mortal_life_2.jsonl";
        var authored = 0;
        var reviewed = 0;
        var runtime = await CreateMortalLivingWorldJourneyAsync(async request =>
        {
            authored++;
            await WriteMortalLivingWorldJourneyOutputAsync(request, prose, [], omitNoDueProgressionReport: true);
        }, reviewAuditResult: mode == "not-configured" ? null : packet =>
        {
            reviewed++;
            Assert.Equal(prose, Assert.Single(packet.Documents, doc => doc.Id == "narrative.response").Text);
            Assert.False(_fs.FileExists(storyPath));
            var result = mode switch
            {
                "unavailable" => null,
                "approved" => new MortalTurnAuditResult(MortalTurnAuditVerdict.Pass, packet.Digest, [], string.Empty),
                _ => new MortalTurnAuditResult(MortalTurnAuditVerdict.Pass, new string('0', 64), [], string.Empty)
            };
            return Task.FromResult(result);
        });

        await runtime.Engine.ProcessPlayerTurn("Подождать в покоях.");

        Assert.Equal(1, authored);
        Assert.Equal(mode == "not-configured" ? 0 : 1, reviewed);
        Assert.Equal(accepted ? 42 : 41, runtime.GameLoop.TurnNumber);
        Assert.False(_fs.FileExists("game_state/control/validation_repair_request.json"));
        var story = await _fs.ReadFileAsync(storyPath);
        if (accepted)
            Assert.Contains(prose, Assert.Single(story!.Split('\n', StringSplitOptions.RemoveEmptyEntries)));
        else
            Assert.Null(story);
    }
}
