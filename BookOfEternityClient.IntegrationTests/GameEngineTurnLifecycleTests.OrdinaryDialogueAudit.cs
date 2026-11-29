using System.Text.Json;
using System.Text.Json.Nodes;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services;
using BookOfEternityClient.WebUi;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed partial class GameEngineTurnLifecycleTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OrdinaryAuditGate_ReviewsExactVisibleDialogueChoice(bool assertsFalseCollapse)
    {
        using var owned = new CleanupOwnedFixture(_rootPath, line => _directGachaOutput?.WriteLine(line));
        const string storyPath = "stories/mortal_life_2.jsonl";
        const string uiPath = "output/interface_updates.json";
        const string repairPath = "game_state/control/validation_repair_request.json";
        const string scene = "Вы подходите к переправе.";
        const string controlTag = "[ROUTE_CONTROL: TEST_ONLY]";
        var choice = assertsFalseCollapse ? "Переправа разрушена. Искать обход." : "Стоит ли поискать обход?";
        var input = new DialogueAuditRepairCancelInput(_fs, repairPath);
        var reviews = 0;
        var runtime = await CreateMortalLivingWorldJourneyAsync(async request =>
        {
            await WriteMortalLivingWorldJourneyOutputAsync(request, scene, [],
                omitNoDueProgressionReport: true, repair: true);
            await WriteJsonAsync(uiPath, new
            {
                dialogueOptions = new[] { new { text = controlTag + " " + choice, inputValue = "inspect_crossing" } },
                timestamp = DateTime.UtcNow.ToString("O")
            });
            await WriteJsonAsync("ready/turn_complete.json", new
            {
                sessionId = request.SessionId, requestId = request.RequestId, turnNumber = request.TurnNumber,
                status = "success", timestamp = DateTime.UtcNow.ToString("O"),
                filesModified = new[] { "output/narrative_response.json", uiPath, "output/debug_logs.json" }
            });
        }, inputOverride: input, reviewAudit: packet =>
        {
            Assert.Equal(1, ++reviews);
            Assert.False(_fs.FileExists(storyPath));
            Assert.Equal(scene, Assert.Single(packet.Documents, x => x.Id == "narrative.response").Text);
            var option = Assert.Single(packet.Documents, x => x.Path == uiPath + "#/dialogueOptions/0/text");
            Assert.Equal("narrative", option.Role);
            Assert.Equal(choice, option.Text);
            Assert.DoesNotContain(controlTag, option.Text);
            var findings = assertsFalseCollapse ? new object[] { new
            {
                direction = "narrativeToState", quoteDocumentId = option.Id, quote = "Переправа разрушена.",
                assessment = "missing", reason = "No accepted damage to the crossing.", evidence = Array.Empty<object>()
            }} : Array.Empty<object>();
            return Task.FromResult<string?>(JsonSerializer.Serialize(new
            {
                schemaVersion = 1, packetDigest = packet.Digest, verdict = assertsFalseCollapse ? "fail" : "pass",
                reviewedDocuments = packet.Documents.Select(x => x.Id), findings
            }));
        });

        await runtime.Engine.ProcessPlayerTurn("Осмотреть переправу.");

        Assert.Equal(1, reviews);
        Assert.Equal(assertsFalseCollapse ? 41 : 42, runtime.GameLoop.TurnNumber);
        await using var app = LocalWebUiHost.Build(
            Array.Empty<string>(), new LocalWebUiHostOptions(_rootPath, "http://127.0.0.1:18787"));
        var browser = app.Services.GetRequiredService<BrowserGameScreenService>();
        var screen = await browser.BuildAsync();
        if (assertsFalseCollapse)
        {
            Assert.False(_fs.FileExists(storyPath));
            Assert.NotNull(input.Repair);
            Assert.True(input.Repair["fullTurnResubmissionRequired"]!.GetValue<bool>());
            Assert.Contains(input.Repair["errors"]!.AsArray(), x =>
                x?["code"]?.GetValue<string>() == "mortal_living_world_audit_disagreement" &&
                x["filePath"]?.GetValue<string>() == uiPath);
            Assert.DoesNotContain(screen.Narrative.DialogueOptions, x => x.Text == choice);
        }
        else
        {
            Assert.Null(input.Repair);
            Assert.Equal(choice, Assert.Single(screen.Narrative.DialogueOptions).Text);
            Assert.Single((await _fs.ReadFileAsync(storyPath))!.Split('\n', StringSplitOptions.RemoveEmptyEntries));
        }
    }

    private sealed class DialogueAuditRepairCancelInput(FileSystemManager files, string repairPath) : IConsoleInputSource
    {
        public JsonObject? Repair { get; private set; }
        public bool IsScripted => true;
        public bool KeyAvailable => files.FileExists(repairPath);
        public ConsoleKeyInfo ReadKey(bool intercept = true)
        {
            if (!KeyAvailable) return new ConsoleKeyInfo('\r', ConsoleKey.Enter, false, false, false);
            Repair = JsonNode.Parse(File.ReadAllText(files.ResolvePath(repairPath)))!.AsObject();
            return new ConsoleKeyInfo('\u001b', ConsoleKey.Escape, false, false, false);
        }
        public string? ReadLine() => string.Empty;
        public void AssertCompleted() { }
    }
}
