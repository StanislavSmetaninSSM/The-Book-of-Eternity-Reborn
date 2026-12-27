using System.Text.Json;
using System.Text.Json.Nodes;
using BookOfEternityClient.Configuration;
using BookOfEternityClient.Models;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed partial class GameEngineTurnLifecycleTests
{
    [Fact]
    public async Task BrowserOriginalAdmission_RecognizesSameTurnPublishedLocationWithoutResealing()
    {
        var original = MortalLocationTestFixture.CreateCanonicalLocationWithIdentity("loc_browser_comparison_original", "Old room");
        var map = MortalLocationTestFixture.CreateWorldMap(original);
        var access = MortalStorageAccessProjection.Build(map, null);
        Assert.True(access.IsValid);
        await _fs.WriteFileAtomicAsync(MortalLocationMaterializationContract.WorldMapPath, map.ToJsonString());
        await _fs.WriteFileAtomicAsync(MortalLocationMaterializationContract.CurrentLocationPath,
            MortalLocationTestFixture.CreateCurrentProjection(original).ToJsonString());
        await _fs.WriteFileAtomicAsync(MortalLocationIdentityState.StatePath,
            MortalLocationTestFixture.CreateIdentityIndex(original).ToJsonString());
        await _fs.WriteFileAtomicAsync(MortalStorageAccessProjection.StatePath, access.Root!.ToJsonString());
        await _fs.WriteFileAtomicAsync(MortalItemIdentityState.StatePath, MortalItemIdentityState.CreateEmptyRoot().ToJsonString());
        await _fs.WriteFileAtomicAsync("game_state/meta/soul_state.json",
            "{\"soulName\":\"Scene witness\",\"sessionId\":\"browser-recovery-session\",\"currentRealm\":\"Mortal World\",\"currentIncarnation\":1}");
        await _fs.WriteFileAtomicAsync(MortalLivingWorldSource.WorldTimePath, "{\"currentTimeInMinutes\":0}");
        var resources = ResourceBootstrapStateBuilder.BuildMortalPlayer(1, 41, 10, 10, 10, 10, 10);
        Assert.True(resources.IsValid);
        await _fs.WriteFileAtomicAsync(ResourceMaterializationContract.DefinitionsPath, resources.Definitions!.ToCanonicalJson());
        await _fs.WriteFileAtomicAsync(ResourceMaterializationContract.StatePath, resources.State!.ToCanonicalJson());
        await _fs.WriteFileAtomicAsync(ResourceMaterializationContract.HistoryPath, resources.History!.ToCanonicalJson());
        var authority = await CanonicalResourceOwnerAuthorityComposer.ComposeAsync(resources.Definitions, _fs.ReadFileAsync,
            resources.State, resources.History, CanonicalResourceOwnerAuthorityPurpose.ExplicitBootstrap);
        Assert.True(authority.IsValid);
        await _fs.WriteFileAtomicAsync(CanonicalResourceOwnerAuthorityComposer.AuthorityPath, authority.CanonicalAuthorityJson!);
        var scheduler = new ProgressionScheduleService(_fs, NullLogger<ProgressionScheduleService>.Instance);
        var control = await scheduler.BuildControlForNextTurnAsync("Mortal World");
        var binding = await QueueBrowserInputAsync(_fs);
        var engine = CreateGameEngine(new QueuedConsoleInputSource([]), fileSystem: _fs);
        var staged = await SessionOperationContext.RunParticipatingExpectedSessionAsync(_fs, binding.Generation, async () =>
        {
            using var owner = _fs.BeginBrowserOriginalOperation(binding);
            await InvokePrivateTaskAsync(engine, "ClaimBrowserPreparationAsync", binding);
            var turn = new TurnRequest
            {
                SessionId = "browser-recovery-session", RequestId = binding.ActionId, TurnNumber = 42,
                PlayerAction = binding.Action, Timestamp = DateTime.UtcNow.ToString("O"),
                PreGeneratedDices1d20 = [7], ProgressionControl = control
            };
            var backup = await InvokePrivateTaskResultAsync(engine, "CreatePreTurnBackup", binding.ActionId);
            await InvokePrivateTaskAsync(engine, "CreateCanonicalBaselineSnapshotAsync", turn, backup, "обработки хода", binding);
            return await InvokePrivateAsync<PendingPlayerActionService.Staged>(engine, "PublishBrowserStagingAsync", binding,
                JsonSerializer.Serialize(turn, SharedJsonOptions.PrettyCamelCaseUnsafeRelaxed));
        });
        var manifest = GameEngine.ValidateDetachedBrowserBinding(staged);
        var originalMap = Assert.IsType<byte[]>(await _fs.ReadFileBytesAsync(manifest.Files[MortalLocationMaterializationContract.WorldMapPath]));
        var raw = MortalLocationTestFixture.CreateRawLocation("current_scene_creation");
        raw["materialization"]!["sourceTurn"] = manifest.TurnNumber;
        raw["materialization"]!["sourceAuthority"]!["authorityId"] = $"turn_{manifest.TurnNumber}";
        raw["coordinates"] = new JsonObject { ["x"] = 10, ["y"] = 0, ["z"] = 0 };
        await _fs.WriteFileAtomicAsync(MortalLocationMaterializationContract.CurrentLocationPath,
            new JsonObject { ["currentLocationData"] = raw }.ToJsonString());

        await SessionOperationContext.RunParticipatingExpectedSessionAsync(_fs, staged.Binding.Generation, async () =>
        {
            using var processing = _fs.BeginBrowserOriginalOperation(staged.Binding, staged);
            _fs.BeginBrowserOriginalProcessing(staged);
            var validator = new ValidationService(_fs, NullLogger<ValidationService>.Instance);
            var result = await AcceptedTurnCanonicalStateRefresh.NormalizeAndValidateWithPlanAsync(_fs,
                new CanonicalStateNormalizer(_fs, NullLogger<CanonicalStateNormalizer>.Instance), validator, manifest.Files);
            Assert.DoesNotContain(result.Issues, issue => issue.Severity == IssueSeverity.Error);
            var current = JsonNode.Parse((await _fs.ReadFileAsync(MortalLocationMaterializationContract.CurrentLocationPath))!)!;
            var allocated = current["locationId"]!.GetValue<string>();
            Assert.NotEqual("loc_browser_comparison_original", allocated);
            Assert.NotNull(current["materializationReceipt"]);
            var comparison = Assert.IsType<ValidationService.CompletedLocationComparison>(result.LocationComparison);
            // Use the browser's own authenticated snapshot override and existing reader scopes.
            using var bound = validator.UsePrevalidatedPendingTurnSnapshotScope(manifest);
            var selection = new GameStateValidationSelection(GameStateValidationPhase.CrossReferences);
            var accepted = await validator.ValidateCompletedLocationStateAsync(comparison, selection);
            Assert.DoesNotContain(accepted, issue => issue.Code == "current_location_unknown_location_id");
            Assert.Equal(originalMap, await _fs.ReadFileBytesAsync(manifest.Files[MortalLocationMaterializationContract.WorldMapPath]));
            var persistedMap = JsonNode.Parse((await _fs.ReadFileAsync(MortalLocationMaterializationContract.WorldMapPath))!)!;
            persistedMap["locations"]!.AsArray().Last()!["name"] = "Different after-image";
            await _fs.WriteFileAtomicAsync(MortalLocationMaterializationContract.WorldMapPath, persistedMap.ToJsonString());
            await Assert.ThrowsAsync<ValidationService.CompletedLocationComparisonRefusedException>(
                () => validator.ValidateCompletedLocationStateAsync(comparison, selection));
            _fs.DeleteFile(MortalLocationMaterializationContract.WorldMapPath);
            await Assert.ThrowsAsync<ValidationService.CompletedLocationComparisonRefusedException>(
                () => validator.ValidateCompletedLocationStateAsync(comparison, selection));
            Assert.Equal(originalMap, await _fs.ReadFileBytesAsync(manifest.Files[MortalLocationMaterializationContract.WorldMapPath]));
            return true;
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BrowserOriginalAdmission_PublishedOffscreenNpcDeltasRetainHistoricalCarriers(bool withActivity)
    {
        using var owned = new CleanupOwnedFixture(_rootPath, line => _directGachaOutput?.WriteLine(line));
        var runtime = await CreateMortalLivingWorldJourneyAsync(static _ => Task.CompletedTask,
            seed: MortalLiveSeedBuilder.SeedOffscreenActorsAsync);
        const string corePath = "game_state/npcs/npc_core.json";
        const string activitiesPath = "game_state/npcs/npc_activities.json";
        var originalCore = JsonNode.Parse((await _fs.ReadFileAsync(corePath))!)!.AsObject();
        var beforeCore = originalCore.DeepClone().AsObject();
        var binding = await QueueBrowserInputAsync(_fs);
        var scheduler = new ProgressionScheduleService(_fs, NullLogger<ProgressionScheduleService>.Instance);
        var staged = await runtime.Engine.StageBrowserOriginalForValidationAsync(binding, new TurnRequest
        {
            SessionId = runtime.GameLoop.SessionId, RequestId = binding.ActionId, TurnNumber = 42,
            PlayerAction = binding.Action, Timestamp = DateTime.UtcNow.ToString("O"), PreGeneratedDices1d20 = [7],
            ProgressionControl = await scheduler.BuildControlForNextTurnAsync("Mortal World")
        }, withRollback: true);
        var manifest = GameEngine.ValidateDetachedBrowserBinding(staged);
        var signedBeforeCore = Assert.IsType<byte[]>(await _fs.ReadFileBytesAsync(manifest.Files[corePath]));
        var raw = originalCore.DeepClone().AsObject();
        raw["NPCCoreChanges"] = new JsonArray(new JsonObject
        {
            ["NPCId"] = "npc_journey_courier",
            ["reason"] = "Follow the existing open trail to the forest.",
            ["location"] = new JsonObject { ["currentLocationId"] = "loc_journey_forest", ["initialLocationId"] = null }
        });
        await _fs.WriteFileAtomicAsync(corePath, raw.ToJsonString());
        if (withActivity)
            await _fs.WriteFileAtomicAsync(activitiesPath, new JsonObject
            {
                ["NPCActivityUpdates"] = new JsonArray(new JsonObject
                {
                    ["NPCId"] = "npc_journey_captain", ["NPCName"] = "Captain Irina",
                    ["activityUpdate"] = new JsonObject { ["timeSpentMinutes"] = 60, ["currentStepNumber"] = 1 }
                })
            }.ToJsonString());
        var clock = JsonNode.Parse((await _fs.ReadFileAsync(MortalLivingWorldSource.WorldTimePath))!)!.AsObject();
        clock["currentTimeInMinutes"] = 600;
        clock["timeOfDay"] = "10:00";
        await _fs.WriteFileAtomicAsync(MortalLivingWorldSource.WorldTimePath, clock.ToJsonString());

        await SessionOperationContext.RunParticipatingExpectedSessionAsync(_fs, binding.Generation, async () =>
        {
            using var processing = _fs.BeginBrowserOriginalOperation(binding, staged);
            var claimed = await InvokePrivateAsync<PendingPlayerActionService.Staged>(runtime.Engine,
                "ClaimBrowserTerminalAsync", staged);
            Assert.Equal("terminalProcessing", PendingPlayerActionService.Parse(claimed.Json, binding.Generation).Phase);
            var validator = new ValidationService(_fs, NullLogger<ValidationService>.Instance);
            var result = await AcceptedTurnCanonicalStateRefresh.NormalizeAndValidateWithPlanAsync(_fs,
                new CanonicalStateNormalizer(_fs, NullLogger<CanonicalStateNormalizer>.Instance), validator, manifest.Files);
            Assert.DoesNotContain(result.Issues, issue => issue.Severity == IssueSeverity.Error);
            var settled = JsonNode.Parse((await _fs.ReadFileAsync(corePath))!)!;
            Assert.Empty(settled["NPCsInScene"]!.AsArray());
            Assert.Null(settled["NPCCoreChanges"]);
            var expected = beforeCore.DeepClone();
            expected["UpdateNPCs"]![1]!["currentLocationId"] = "loc_journey_forest";
            expected["UpdateNPCs"]![1]!["currentLocationName"] = "Alderwood waystation";
            Assert.Equal("Alderwood waystation", settled["UpdateNPCs"]![1]!["currentLocationName"]!.GetValue<string>());
            if (withActivity)
            {
                expected["UpdateNPCs"]![0]!["currentActivity"]!["timeSpentMinutes"] = 60;
                expected["UpdateNPCs"]![0]!["currentActivity"]!["currentStepNumber"] = 1;
            }
            Assert.True(JsonNode.DeepEquals(expected, settled), settled.ToJsonString());
            // Only the genuine publication may issue the comparison. This
            // is the same browser-owned frame and signed before-image.
            var comparison = Assert.IsType<ValidationService.CompletedLocationComparison>(result.LocationComparison);
            Assert.NotNull(comparison.OffscreenNpcRows);
            using var bound = validator.UsePrevalidatedPendingTurnSnapshotScope(manifest);
            var selection = new GameStateValidationSelection(GameStateValidationPhase.AcceptedTurnActorMaterializationCompleteness |
                GameStateValidationPhase.NpcStateFiles);
            var issues = await validator.ValidateCompletedLocationStateAsync(comparison, selection);
            Assert.DoesNotContain(issues, issue => issue.Code is "actor_materialization_existing_resend_forbidden" or
                "actor_materialization_historical_envelope_changed" or "npc_existing_inventory_resend_forbidden");
            Assert.Equal(signedBeforeCore, await _fs.ReadFileBytesAsync(manifest.Files[corePath]));
            // The exact derived display name is part of the same moved
            // actor image; stale names cannot inherit the accepted proof.
            settled["UpdateNPCs"]![1]!["currentLocationName"] = "Eastgate";
            await _fs.WriteFileAtomicAsync(corePath, settled.ToJsonString());
            await Assert.ThrowsAsync<ValidationService.CompletedLocationComparisonRefusedException>(
                () => validator.ValidateCompletedLocationStateAsync(comparison, selection));
            settled["UpdateNPCs"]![1]!["currentLocationName"] = "Alderwood waystation";
            // A different post-publication image cannot inherit the proof.
            settled["UpdateNPCs"]![1]!["summary"] = "unrelated substituted profile";
            await _fs.WriteFileAtomicAsync(corePath, settled.ToJsonString());
            await Assert.ThrowsAsync<ValidationService.CompletedLocationComparisonRefusedException>(
                () => validator.ValidateCompletedLocationStateAsync(comparison, selection));
            await _fs.WriteFileAtomicAsync(corePath, expected.ToJsonString());
            Assert.Equal(signedBeforeCore, await _fs.ReadFileBytesAsync(manifest.Files[corePath]));
            return true;
        });
    }
}
