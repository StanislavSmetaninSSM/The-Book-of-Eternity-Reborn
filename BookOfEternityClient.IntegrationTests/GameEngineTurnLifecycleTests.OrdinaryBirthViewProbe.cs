using System.Text.Json;
using System.Text.Json.Nodes;
using BookOfEternityClient.Core;
using BookOfEternityClient.Models;
using BookOfEternityClient.Services;
using BookOfEternityClient.WebUi;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed partial class GameEngineTurnLifecycleTests
{
    [Fact]
    public async Task OrdinaryAuditGate_AcceptedVehicleBirthKeepsOneBoundCaptionInStoryAndBrowser()
    {
        using var owned = new CleanupOwnedFixture(_rootPath, line => _directGachaOutput?.WriteLine(line));
        const string storyPath = "stories/mortal_life_2.jsonl";
        const string narrativePath = "output/narrative_response.json";
        const string debugPath = "output/debug_logs.json";
        const string scene = "Во дворе стоит синяя повозка. Вы осматриваете её.";
        const string caption = "Теперь вам принадлежит транспорт «Синяя повозка».";
        var reviews = new List<MortalTurnAuditPacket>();
        var runtime = await CreateMortalLivingWorldJourneyAsync(async request =>
        {
            const string vehiclePath = StorageTransportMoveService.VehiclesPath;
            await WriteBlueCartBirthProbeAsync();
            await WriteMortalLivingWorldJourneyOutputAsync(request, scene, [vehiclePath],
                omitNoDueProgressionReport: true, repair: true);
            var debug = JsonNode.Parse((await _fs.ReadFileAsync(debugPath))!)!.AsObject();
            debug["mortalBirthConfirmations"] = new JsonArray(new JsonObject
                { ["kind"] = "vehicleOwnership", ["ref"] = "new_blue_cart" });
            await _fs.WriteFileAtomicAsync(debugPath, debug.ToJsonString());
            await WriteJsonAsync("ready/turn_complete.json", new
            {
                sessionId = request.SessionId, requestId = request.RequestId, turnNumber = request.TurnNumber,
                status = "success", timestamp = DateTime.UtcNow.ToString("O"),
                filesModified = new[] { vehiclePath, narrativePath, "output/interface_updates.json", debugPath }
            });
        }, reviewAudit: packet =>
        {
            Assert.False(_fs.FileExists(storyPath));
            reviews.Add(packet);
            Assert.Equal(scene, Assert.Single(packet.Documents, doc => doc.Path == narrativePath + "#/response").Text);
            return Task.FromResult<string?>(JsonSerializer.Serialize(new
            {
                schemaVersion = 1, packetDigest = packet.Digest, verdict = "pass",
                reviewedDocuments = packet.Documents.Select(doc => doc.Id), findings = Array.Empty<object>()
            }));
        });

        var originalVehicles = await _fs.ReadFileAsync(StorageTransportMoveService.VehiclesPath);
        var originalStorageAccess = await _fs.ReadFileAsync(MortalStorageAccessProjection.StatePath);
        Assert.False(string.IsNullOrWhiteSpace(originalVehicles));
        Assert.False(string.IsNullOrWhiteSpace(originalStorageAccess));
        await runtime.Engine.ProcessPlayerTurn("Принять повозку и осмотреть её.");

        Assert.True(runtime.GameLoop.TurnNumber == 42, _journeyLogger.Describe());
        var reviewed = Assert.Single(reviews);
        Assert.Equal(originalVehicles, Assert.Single(reviewed.Documents, d => d.Id == "original.vehicles").Text);
        Assert.Equal(await _fs.ReadFileAsync(StorageTransportMoveService.VehiclesPath),
            Assert.Single(reviewed.Documents, d => d.Id == "readback.vehicles").Text);
        Assert.Equal(originalStorageAccess, Assert.Single(reviewed.Documents, d => d.Id == "original.storage-access").Text);
        Assert.Equal(await _fs.ReadFileAsync(MortalStorageAccessProjection.StatePath),
            Assert.Single(reviewed.Documents, d => d.Id == "readback.storage-access").Text);
        Assert.NotEqual(originalVehicles, Assert.Single(reviewed.Documents, d => d.Id == "readback.vehicles").Text);
        var expected = scene + "\n\n" + caption;
        var row = JsonNode.Parse(Assert.Single(
            (await _fs.ReadFileAsync(storyPath))!.Split('\n', StringSplitOptions.RemoveEmptyEntries)))!;
        Assert.Equal(expected, row["narrative"]!.GetValue<string>());
        var receipts = JsonNode.Parse((await _fs.ReadFileAsync(StorageTransportMoveService.VehiclesPath))!)!["birthReceipts"]!.AsArray();
        var receipt = Assert.Single(receipts)!;
        Assert.Equal(42, receipt["sourceTurn"]!.GetValue<int>());
        Assert.Equal("new_blue_cart", receipt["vehicleRef"]!.GetValue<string>());
        await using var app = LocalWebUiHost.Build(
            Array.Empty<string>(), new LocalWebUiHostOptions(_rootPath, "http://127.0.0.1:18787"));
        var browser = app.Services.GetRequiredService<BrowserGameScreenService>();
        Assert.Equal(expected, (await browser.BuildAsync()).Narrative.Text);
    }
    [Fact]
    public async Task OrdinaryAuditGate_RepairedTurnWithdrawsUnpublishedVehicleCaption()
    {
        using var owned = new CleanupOwnedFixture(_rootPath, line => _directGachaOutput?.WriteLine(line));
        const string storyPath = "stories/mortal_life_2.jsonl";
        const string narrativePath = "output/narrative_response.json";
        const string repairPath = "game_state/control/validation_repair_request.json";
        const string repairedReadyPath = "game_state/control/validation_repair_ready.json";
        const string debugPath = "output/debug_logs.json";
        const string initial = "Вы осматриваете синюю повозку пять минут.";
        const string corrected = "Вы осматриваете синюю повозку шесть минут.";
        const string caption = "Теперь вам принадлежит транспорт «Синяя повозка».";
        const string issue = "world_time_direct_state_negative_minutes";
        TurnRequest? original = null;
        JsonObject? validClock = null;
        string? sentRepair = null;
        var reviews = new List<MortalTurnAuditPacket>();
        var reachedPostValidation = false;
        var input = new LivingWorldRepairInput(() => _fs.FileExists(repairPath), () =>
        {
            var disk = File.ReadAllText(_fs.ResolvePath(repairPath));
            if (sentRepair == disk) return;
            Assert.Null(sentRepair);
            sentRepair = disk;
            Assert.True(reachedPostValidation);
            Assert.NotNull(original);
            Assert.NotNull(validClock);
            Assert.False(_fs.FileExists(storyPath));
            var repair = JsonNode.Parse(disk)!;
            Assert.Equal(original.RequestId, repair["requestId"]!.GetValue<string>());
            Assert.Equal(original.SessionId, repair["sessionId"]!.GetValue<string>());
            Assert.Equal(original.TurnNumber, repair["turnNumber"]!.GetValue<int>());
            Assert.Contains(repair["errors"]!.AsArray(), error => error?["code"]?.GetValue<string>() == issue);
            var clock = validClock.DeepClone().AsObject();
            clock["currentTimeInMinutes"] = clock["currentTimeInMinutes"]!.GetValue<long>() + 1;
            clock["timeOfDay"] = "08:06";
            _fs.WriteFileAtomicAsync(MortalLivingWorldSource.WorldTimePath, clock.ToJsonString()).GetAwaiter().GetResult();
            // The corrected GM response intentionally contains no birth claim. Do not
            // change the real vehicle or manufacture a receipt during this repair.
            WriteMortalLivingWorldJourneyOutputAsync(original, corrected, [MortalLivingWorldSource.WorldTimePath],
                omitNoDueProgressionReport: true, repair: true).GetAwaiter().GetResult();
            File.WriteAllText(_fs.ResolvePath(repairedReadyPath), JsonSerializer.Serialize(new
            {
                sessionId = original.SessionId, requestId = original.RequestId, turnNumber = original.TurnNumber,
                updatedAtUtc = DateTime.UtcNow.ToString("O"), status = "success"
            }));
        });

        var runtime = await CreateMortalLivingWorldJourneyAsync(async request =>
        {
            original = request;
            validClock = JsonNode.Parse((await _fs.ReadFileAsync(MortalLivingWorldSource.WorldTimePath))!)!.AsObject();
            validClock["currentTimeInMinutes"] = validClock["currentTimeInMinutes"]!.GetValue<long>() + 5;
            validClock["timeOfDay"] = "08:05";
            await _fs.WriteFileAtomicAsync(MortalLivingWorldSource.WorldTimePath, validClock.ToJsonString());
            await WriteBlueCartBirthProbeAsync();
            await WriteMortalLivingWorldJourneyOutputAsync(request, initial, [StorageTransportMoveService.VehiclesPath, MortalLivingWorldSource.WorldTimePath],
                omitNoDueProgressionReport: true, repair: true);
            var debug = JsonNode.Parse((await _fs.ReadFileAsync(debugPath))!)!.AsObject();
            debug["mortalBirthConfirmations"] = new JsonArray(new JsonObject
                { ["kind"] = "vehicleOwnership", ["ref"] = "new_blue_cart" });
            await _fs.WriteFileAtomicAsync(debugPath, debug.ToJsonString());
            await WriteJsonAsync("ready/turn_complete.json", new
            {
                sessionId = request.SessionId, requestId = request.RequestId, turnNumber = request.TurnNumber,
                status = "success", timestamp = DateTime.UtcNow.ToString("O"),
                filesModified = new[] { StorageTransportMoveService.VehiclesPath, MortalLivingWorldSource.WorldTimePath, narrativePath, "output/interface_updates.json", debugPath }
            });
        }, inputOverride: input, reviewAudit: packet =>
        {
            reviews.Add(packet);
            Assert.InRange(reviews.Count, 1, 2);
            Assert.Equal(reviews.Count == 1 ? initial : corrected,
                Assert.Single(packet.Documents, doc => doc.Path == narrativePath + "#/response").Text);
            Assert.False(_fs.FileExists(storyPath));
            return Task.FromResult<string?>(JsonSerializer.Serialize(new
            {
                schemaVersion = 1, packetDigest = packet.Digest, verdict = "pass",
                reviewedDocuments = packet.Documents.Select(doc => doc.Id), findings = Array.Empty<object>()
            }));
        }, beforePostAcceptedValidation: async () =>
        {
            Assert.Single(reviews);
            Assert.False(reachedPostValidation);
            Assert.NotNull(validClock);
            reachedPostValidation = true;
            var invalid = validClock.DeepClone().AsObject();
            invalid["currentTimeInMinutes"] = -1;
            await _fs.WriteFileAtomicAsync(MortalLivingWorldSource.WorldTimePath, invalid.ToJsonString());
        });

        await runtime.Engine.ProcessPlayerTurn("Принять повозку и осмотреть её.");

        Assert.True(reachedPostValidation, _journeyLogger.Describe());
        Assert.NotNull(sentRepair);
        var ledger = await _fs.ReadFileAsync("game_state/control/gm_trajectory_ledger.jsonl");
        Assert.Contains((ledger ?? string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => JsonNode.Parse(line)),
            entry => entry?["validation"]?["fullCanonicalStateAccepted"]?.GetValue<bool>() == true &&
                entry["validation"]!["source"]?.GetValue<string>() == "пост-материализации принятого хода");
        Assert.Equal(2, reviews.Count);
        Assert.NotEqual(reviews[0].Digest, reviews[1].Digest);
        Assert.Equal(42, runtime.GameLoop.TurnNumber);
        var story = JsonNode.Parse(Assert.Single((await _fs.ReadFileAsync(storyPath))!.Split('\n', StringSplitOptions.RemoveEmptyEntries)))!;
        Assert.Equal(corrected, story["narrative"]!.GetValue<string>());
        Assert.DoesNotContain(caption, story["narrative"]!.GetValue<string>());
        var vehicle = JsonNode.Parse((await _fs.ReadFileAsync(StorageTransportMoveService.VehiclesPath))!)!;
        Assert.Equal("new_blue_cart", Assert.Single(vehicle["birthReceipts"]!.AsArray())!["vehicleRef"]!.GetValue<string>());
        await using var app = LocalWebUiHost.Build(
            Array.Empty<string>(), new LocalWebUiHostOptions(_rootPath, "http://127.0.0.1:18787"));
        var browser = app.Services.GetRequiredService<BrowserGameScreenService>();
        Assert.Equal(corrected, (await browser.BuildAsync()).Narrative.Text);
    }

    private async Task WriteBlueCartBirthProbeAsync()
    {
        const string vehiclePath = StorageTransportMoveService.VehiclesPath;
        var vehicleRoot = JsonNode.Parse((await _fs.ReadFileAsync(vehiclePath))!)!.AsObject();
        vehicleRoot["activeVehicleChange"] = "new_blue_cart";
        vehicleRoot["UpdateVehicles"] = JsonNode.Parse("""
            [{
              "vehicleRef": "new_blue_cart",
              "name": "Синяя повозка",
              "description": "Деревянная двухколёсная повозка.",
              "image_prompt": "Blue wooden two-wheeled cart",
              "type": "Vehicle", "isSentient": false, "availability": "Active",
              "currentLocationId": null, "speedBonus": 0,
              "actions": [], "resistances": [], "inventory": [],
              "capacity": 12, "volume": 100.0,
              "owner": { "ownerType": "Player", "ownerId": "player_current", "ownerName": "Current player" },
              "controller": { "actorType": "player", "actorId": "player_current" },
              "authorizedUsers": [], "hasFullAccess": true,
              "resourceMaterialization": { "resources": [{ "resourceKey": "health", "maximum": 100 }] }
            }]
            """);
        await _fs.WriteFileAtomicAsync(vehiclePath, vehicleRoot.ToJsonString());
    }

}
