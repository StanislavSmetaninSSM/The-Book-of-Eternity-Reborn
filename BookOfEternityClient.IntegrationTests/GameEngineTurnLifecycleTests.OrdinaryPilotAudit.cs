using System.Net;
using System.Text.Json;
using BookOfEternityClient.Services;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed partial class GameEngineTurnLifecycleTests
{
    [Theory]
    [InlineData("bound", true)]
    [InlineData("wrong-digest", false)]
    [InlineData("unavailable", false)]
    public async Task OrdinaryAuditPilot_RealTurnConsumesExplicitTransportWithoutDefaultActivation(string outcome, bool accepted)
    {
        using var owned = new CleanupOwnedFixture(_rootPath, line => _directGachaOutput?.WriteLine(line));
        const string prose = "Переправа открыта. Вы ждёте в покоях.";
        const string storyPath = "stories/mortal_life_2.jsonl";
        var authorCalls = 0;
        var runtime = await CreateMortalLivingWorldJourneyAsync(async request =>
        {
            authorCalls++;
            await WriteMortalLivingWorldJourneyOutputAsync(request, prose, [], omitNoDueProgressionReport: true);
        });
        var handler = new OrdinaryPilotHandler(outcome, prose);
        using var transport = new MortalTurnAuditResponsesTransport("offline-pilot-model", "fake-local-test-key",
            300, TimeSpan.FromSeconds(5), 1_000_000, 64_000, handler);
        runtime.Engine.InstallOrdinaryLivingWorldPilotReviewer(transport);

        await runtime.Engine.ProcessPlayerTurn("Подождать в покоях.");

        Assert.Equal(1, handler.Sends);
        Assert.Equal(1, authorCalls);
        Assert.Equal(accepted ? 42 : 41, runtime.GameLoop.TurnNumber);
        Assert.False(_fs.FileExists("game_state/control/validation_repair_request.json"));
        var story = await _fs.ReadFileAsync(storyPath);
        if (accepted)
            Assert.Contains(prose, Assert.Single(story!.Split('\n', StringSplitOptions.RemoveEmptyEntries)));
        else
            Assert.Null(story);
    }

    private sealed class OrdinaryPilotHandler(string outcome, string prose) : HttpMessageHandler
    {
        internal int Sends { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Sends++;
            Assert.Equal(new Uri("https://api.openai.com/v1/responses"), request.RequestUri);
            using var requestJson = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            using var input = JsonDocument.Parse(requestJson.RootElement.GetProperty("input").GetString()!);
            var docs = input.RootElement.GetProperty("packet").GetProperty("documents").EnumerateArray().ToArray();
            Assert.Equal(prose, Assert.Single(docs, doc => doc.GetProperty("id").GetString() == "narrative.response")
                .GetProperty("text").GetString());
            Assert.Contains(docs, doc => doc.GetProperty("id").GetString() == "original.map");
            Assert.Contains(docs, doc => doc.GetProperty("id").GetString() == "readback.map");
            // The engine fences current_location independently. A reviewer that
            // receives no such document cannot act as the off-screen oracle.
            Assert.DoesNotContain(docs, doc =>
                doc.GetProperty("path").GetString() == StorageTransportMoveService.CurrentLocationPath);
            if (outcome == "unavailable")
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            var reply = JsonSerializer.Serialize(new
            {
                schemaVersion = 1,
                packetDigest = outcome == "bound" ? input.RootElement.GetProperty("packetDigest").GetString() : new string('0', 64),
                verdict = "pass",
                reviewedDocuments = docs.Select(doc => doc.GetProperty("id").GetString()).ToArray(),
                findings = Array.Empty<object>()
            });
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new
                {
                    @object = "response", status = "completed",
                    output = new[]
                    {
                        new { type = "message", status = "completed", role = "assistant",
                            content = new[] { new { type = "output_text", text = reply } } }
                    }
                }))
            };
        }
    }
}
