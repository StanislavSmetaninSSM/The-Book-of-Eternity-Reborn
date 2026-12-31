using System.Text.Json;
using System.Text.Json.Nodes;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed partial class GameEngineTurnLifecycleTests
{
    [Fact]
    public async Task GuaranteedTreatment_OrdinaryHeldActualGenerationReplacementNeverRestoresOldOwnerBytes()
    {
        await using var held = await CreateOrdinaryHeldAuditFixtureAsync();
        using var owned = new CleanupOwnedFixture(held.Root, line => _directGachaOutput?.WriteLine(line));
        var fs = held.FileSystem;
        var original = PendingTurnSnapshotReader.ReadCurrent(fs, held.Lease,
            [MortalLivingWorldSource.WorldTimePath, ProgressionScheduleService.SchedulePath]);
        Assert.True(original.Success, DescribeValidationIssues(original.Issues));
        var control = original.Snapshot!.ReadOriginalControl()!.Deserialize<BookOfEternityClient.Models.ProgressionControl>()!;
        var generation = Assert.IsType<string>(fs.ReadExistingSessionGeneration(held.Lease));
        var revision = fs.CanonicalRootAuthorityIdentity.SessionGenerationRevision;
        var sourceResource = Assert.IsType<byte[]>(await held.ReadFileBytesAsync(ResourceMaterializationContract.StatePath));
        Dictionary<string, byte[]?>? replacementImages = null;
        string? replacementGeneration = null;
        var calls = 0;
        await held.ReleaseLeaseAsync();
        var runtime = CreateGameEngineRuntime(fs, new QueuedConsoleInputSource([]),
            settings => { settings.GmBridgeAutoStart = false; settings.MortalIndependentReviewerEnabled = true; },
            new GameEngineSessionFinalizationHooks
            {
                ReviewOrdinaryLivingWorldAuditAsync = async packet =>
                {
                    calls++;
                    await using (var check = await fs.AcquireCanonicalWriteLeaseAsync())
                    {
                        Assert.Equal(generation, fs.ReadExistingSessionGeneration(check));
                        var current = Assert.IsType<byte[]>(await fs.ReadFileBytesAsync(check, ResourceMaterializationContract.StatePath));
                        Assert.False(sourceResource.AsSpan().SequenceEqual(current));
                    }
                    await using (var lifecycle = await fs.AcquireSessionLifecycleLeaseAsync())
                    await using (var replacement = await fs.AcquireSessionReplacementWriteLeaseAsync(lifecycle))
                        replacementGeneration = fs.RotateSessionGeneration(replacement);
                    await using (var check = await fs.AcquireCanonicalWriteLeaseAsync())
                    {
                        Assert.NotEqual(generation, replacementGeneration);
                        Assert.NotEqual(revision, fs.CanonicalRootAuthorityIdentity.SessionGenerationRevision);
                        Assert.Equal(replacementGeneration, fs.ReadExistingSessionGeneration(check));
                        replacementImages = await CaptureConfirmedClaimReadImagesAsync(fs, check);
                    }
                    return new MortalTurnAuditResult(MortalTurnAuditVerdict.Pass, packet.Digest, [], string.Empty);
                }
            });
        try
        {
            var engine = runtime.Engine;
            var manifest = await InvokePrivateTaskResultAsync(engine, "LoadPendingTurnSnapshotManifestAsync");
            var snapshot = await InvokePrivateTaskResultAsync(engine, "LoadValidatedPendingTurnSnapshotContextAsync", manifest, true);
            Assert.Empty(await InvokePrivateAsync<IReadOnlyList<ValidationIssue>>(engine,
                "ValidateResourceAndMortalGuaranteedTreatmentAsync", true, snapshot, 42));
            var failure = await Record.ExceptionAsync(async () =>
            {
                _ = await InvokePrivateAsync<AcceptedTurnValidationDisposition>(engine,
                    "ValidateAcceptedTurnOutcomeWithRepairLoopAsync", "ordinary held generation replacement", snapshot, null, 42, control);
            });
            Assert.Equal(1, calls);
            Assert.IsAssignableFrom<SessionReplacedException>(failure);
            var actual = Assert.IsType<Dictionary<string, byte[]?>>(replacementImages);
            await held.AcquireLeaseAsync();
            Assert.Equal(replacementGeneration, fs.ReadExistingSessionGeneration(held.Lease));
            await AssertConfirmedClaimReadImagesAsync(fs, held.Lease, actual);
            WritePhysicalInjuryDiagnostic("ordinary_held_audit_actual_replacement_preserved",
                new { calls, failure = failure!.GetType().Name, EqualReplacementBytes = true, FileCount = actual.Count });
        }
        finally
        {
            await held.ReleaseLeaseAsync();
            await runtime.AudioService.DisposeAsync();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GuaranteedTreatment_OrdinaryHeldFinalizedReviewerPresentationDoesNotAcceptChangedNarrative(bool lateDrift)
    {
        await using var held = await CreateOrdinaryHeldAuditFixtureAsync();
        using var owned = new CleanupOwnedFixture(held.Root, line => _directGachaOutput?.WriteLine(line));
        var fs = held.FileSystem;
        const string narrativePath = "output/narrative_response.json";
        const string readyPath = "ready/turn_complete.json";
        const string inputPath = "input/turn_request.json";
        const string originalPath = LiveTurnPreparationService.PendingTurnSnapshotManifestPath;
        const string unexpectedProse = "Unreviewed late claim: the patient lost an additional resource.";
        var readyText = new JsonObject
        {
            ["sessionId"] = "session_t070b3_game_engine",
            ["requestId"] = "request_t070b3_game_engine",
            ["turnNumber"] = 42,
            ["timestamp"] = DateTime.UtcNow.ToString("o"),
            ["status"] = "success",
            ["filesModified"] = new JsonArray(narrativePath, AcceptedMechanicsPlan.WoundCommandPath)
        }.ToJsonString();
        var originalRequest = Assert.IsType<byte[]>(await held.ReadFileBytesAsync(inputPath));
        var originalManifest = Assert.IsType<byte[]>(await held.ReadFileBytesAsync(originalPath));
        var expectedNarrative = ParseJsonObjectBytes(Assert.IsType<byte[]>(
            await held.ReadFileBytesAsync(narrativePath)))["response"]!.GetValue<string>();
        await held.ReleaseLeaseAsync();
        await fs.WriteFileAtomicAsync(readyPath, readyText);
        var readyBytes = Assert.IsType<byte[]>(await fs.ReadFileBytesAsync(readyPath));
        var reviews = 0;
        var checkpoints = 0;
        byte[]? finalizedResources = null;
        byte[]? finalizedHistory = null;
        byte[]? finalizedWounds = null;
        var logger = new SpiritualLifecycleTestLogger();
        var runtime = CreateGameEngineRuntime(fs, new NpcTreatmentRepairDiagnosticInput(fs),
            settings => { InertRealmSettings(settings); settings.AutosaveIntervalTurns = 0; settings.MortalIndependentReviewerEnabled = true; },
            new GameEngineSessionFinalizationHooks
            {
                ReviewOrdinaryLivingWorldAuditAsync = packet =>
                {
                    reviews++;
                    Assert.Equal(expectedNarrative, Assert.Single(packet.Documents,
                        document => document.Role == "narrative" && document.Path == narrativePath + "#/response").Text);
                    return Task.FromResult<MortalTurnAuditResult?>(new(MortalTurnAuditVerdict.Pass, packet.Digest, [], string.Empty));
                },
                AtCheckpointAsync = async point =>
                {
                    if (point != SessionFinalizationCheckpoint.AcceptedOutcomeValidatedBeforeMaterialization) return;
                    checkpoints++;
                    Assert.Equal(1, reviews);
                    await AssertOrdinaryTreatmentOwnerPublishedAsync(held);
                    finalizedResources = Assert.IsType<byte[]>(await fs.ReadFileBytesAsync(ResourceMaterializationContract.StatePath));
                    finalizedHistory = Assert.IsType<byte[]>(await fs.ReadFileBytesAsync(WoundHistoryState.HistoryPath));
                    finalizedWounds = Assert.IsType<byte[]>(await fs.ReadFileBytesAsync(WoundCarrierCatalog.PlayerPath));
                    if (!lateDrift) return;
                    var narrative = ParseJsonObjectBytes(Assert.IsType<byte[]>(await fs.ReadFileBytesAsync(narrativePath)));
                    narrative["response"] = unexpectedProse;
                    await fs.WriteFileAtomicAsync(narrativePath, narrative.ToJsonString());
                }
            }, logger: logger);
        try
        {
            runtime.GameLoop.SetSession("session_t070b3_game_engine", 41);
            await runtime.Engine.RefreshRuntimeStateAsync();
            var state = runtime.StateManager.CurrentState;
            Assert.True(RealmSemantics.IsMortalRealm(state.CurrentRealm));
            var storyPath = StoryService.GetStoryPath(state.CurrentRealm!, state.Incarnation);
            var beforeStory = await fs.ReadFileBytesAsync(storyPath);
            var accepted = await runtime.Engine.WaitForGmResponse();
            WritePhysicalInjuryDiagnostic("ordinary_held_finalized_presentation_boundary",
                new { lateDrift, reviews, checkpoints, accepted, turn = runtime.GameLoop.TurnNumber, Diagnostics = logger.Describe() });
            Assert.Equal(1, reviews);
            Assert.Equal(1, checkpoints);
            await AssertOrdinaryTreatmentOwnerPublishedAsync(held);
            Assert.Equal(finalizedResources, await fs.ReadFileBytesAsync(ResourceMaterializationContract.StatePath));
            Assert.Equal(finalizedHistory, await fs.ReadFileBytesAsync(WoundHistoryState.HistoryPath));
            Assert.Equal(finalizedWounds, await fs.ReadFileBytesAsync(WoundCarrierCatalog.PlayerPath));
            if (lateDrift)
            {
                Assert.False(accepted);
                Assert.Equal(41, runtime.GameLoop.TurnNumber);
                Assert.Equal(beforeStory, await fs.ReadFileBytesAsync(storyPath));
                Assert.Equal(originalRequest, await fs.ReadFileBytesAsync(inputPath));
                Assert.Equal(originalManifest, await fs.ReadFileBytesAsync(originalPath));
                Assert.Equal(readyBytes, await fs.ReadFileBytesAsync(readyPath));
            }
            else
            {
                Assert.True(accepted);
                Assert.Equal(42, runtime.GameLoop.TurnNumber);
                var story = Assert.IsType<string>(await fs.ReadFileAsync(storyPath));
                Assert.Contains(expectedNarrative, story);
                Assert.DoesNotContain(unexpectedProse, story);
                Assert.Null(await fs.ReadFileBytesAsync(readyPath));
            }
        }
        finally
        {
            await held.ReleaseLeaseAsync();
            await runtime.AudioService.DisposeAsync();
        }
    }
}
