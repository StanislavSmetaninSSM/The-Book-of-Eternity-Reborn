using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using BookOfEternityClient.Configuration;
using BookOfEternityClient.Services;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed partial class GameEngineTurnLifecycleTests
{
    [Theory]
    [InlineData("default", true)]
    [InlineData("bound", true)]
    [InlineData("malformed", false)]
    [InlineData("wrong-digest", false)]
    [InlineData("unavailable", false)]
    [InlineData("missing-reviewer", false)]
    [InlineData("loop-failure", false)]
    public async Task OrdinaryAuditPilot_RealTurnConsumesExplicitTransportWithoutDefaultActivation(string outcome, bool accepted)
    {
        using var owned = new CleanupOwnedFixture(_rootPath, line => _directGachaOutput?.WriteLine(line));
        if (outcome is "missing-reviewer" or "loop-failure")
        {
            await AssertOrdinaryAuditPilotStartupAsync(missingReviewer: outcome == "missing-reviewer");
            return;
        }

        const string prose = "Переправа открыта. Вы ждёте в покоях.";
        const string storyPath = "stories/mortal_life_2.jsonl";
        var authorCalls = 0;
        var runtime = await CreateMortalLivingWorldJourneyAsync(async request =>
        {
            authorCalls++;
            var time = JsonNode.Parse((await _fs.ReadFileAsync(MortalLivingWorldSource.WorldTimePath))!)!.AsObject();
            time["currentTimeInMinutes"] = time["currentTimeInMinutes"]!.GetValue<long>() + 5;
            time["timeOfDay"] = "08:05";
            await _fs.WriteFileAtomicAsync(MortalLivingWorldSource.WorldTimePath, time.ToJsonString());
            await WriteMortalLivingWorldJourneyOutputAsync(request, prose, [MortalLivingWorldSource.WorldTimePath],
                omitNoDueProgressionReport: true);
        });
        var handler = new OrdinaryPilotHandler(outcome, prose);
        var baselineClock = await _fs.ReadFileBytesAsync(MortalLivingWorldSource.WorldTimePath);
        var registrations = 0;
        OrdinaryConsoleAuditRegistration? registration = outcome == "default" ? null : () =>
        {
            registrations++;
            return CreateOrdinaryPilotTransport(handler);
        };
        await OrdinaryConsoleAuditSession.RunAsync(runtime.Engine,
            () => runtime.Engine.ProcessPlayerTurn("Подождать пять минут в покоях."), registration);

        var expectedCalls = outcome == "default" ? 0 : 1;
        Assert.Equal(expectedCalls, registrations);
        Assert.Equal(expectedCalls, handler.Sends);
        Assert.Equal(expectedCalls, handler.Disposals);
        Assert.Equal(1, authorCalls);
        Assert.Equal(accepted ? 42 : 41, runtime.GameLoop.TurnNumber);
        Assert.False(_fs.FileExists("game_state/control/validation_repair_request.json"));
        var story = await _fs.ReadFileAsync(storyPath);
        if (accepted)
        {
            Assert.Contains(prose, Assert.Single(story!.Split('\n', StringSplitOptions.RemoveEmptyEntries)));
            var clock = JsonNode.Parse((await _fs.ReadFileAsync(MortalLivingWorldSource.WorldTimePath))!)!;
            Assert.Equal(485, clock["currentTimeInMinutes"]!.GetValue<int>());
        }
        else
        {
            Assert.Null(story);
            Assert.Equal(baselineClock, await _fs.ReadFileBytesAsync(MortalLivingWorldSource.WorldTimePath));
        }
    }

    private async Task AssertOrdinaryAuditPilotStartupAsync(bool missingReviewer)
    {
        var runtime = await CreateMortalLivingWorldJourneyAsync(_ => throw new InvalidOperationException("Unexpected turn."));
        var handler = new OrdinaryPilotHandler("unavailable", "");
        var loopFailure = new InvalidOperationException("Loop failed.");
        var calls = 0;
        var loopStarted = false;

        Task Run() => OrdinaryConsoleAuditSession.RunAsync(runtime.Engine, () =>
        {
            loopStarted = true;
            Assert.Equal(0, handler.Disposals);
            return Task.FromException(loopFailure);
        }, () =>
        {
            calls++;
            return missingReviewer ? null : CreateOrdinaryPilotTransport(handler);
        });

        if (missingReviewer)
            await Assert.ThrowsAsync<OrdinaryConsoleAuditUnavailableException>(Run);
        else
            Assert.Same(loopFailure, await Assert.ThrowsAsync<InvalidOperationException>(Run));
        Assert.Equal(1, calls);
        Assert.Equal(!missingReviewer, loopStarted);
        Assert.Equal(missingReviewer ? 0 : 1, handler.Disposals);
        Assert.Equal(0, handler.Sends);
    }

    private static MortalTurnAuditResponsesTransport CreateOrdinaryPilotTransport(HttpMessageHandler handler) =>
        new("offline-pilot-model", "fake-local-test-key", 300, TimeSpan.FromSeconds(5), 1_000_000, 64_000, handler);

    private sealed class OrdinaryPilotHandler(string outcome, string prose) : HttpMessageHandler
    {
        internal int Sends { get; private set; }
        internal int Disposals { get; private set; }

        protected override void Dispose(bool disposing)
        {
            if (disposing) Disposals++;
            base.Dispose(disposing);
        }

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
            if (outcome == "malformed")
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") };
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
