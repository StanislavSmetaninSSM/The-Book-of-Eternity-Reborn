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
    [InlineData(false, false, false, false, false)]
    [InlineData(true, false, false, false, false)]
    [InlineData(true, true, false, false, false)]
    [InlineData(true, true, true, false, false)]
    [InlineData(true, false, false, true, false)]
    [InlineData(true, false, false, true, true)]
    public Task GuaranteedTreatment_OrdinaryHeldFinalizedReviewerPresentationDoesNotAcceptChangedNarrative(
        bool lateDrift, bool afterResponse, bool materializationError, bool storyCut, bool historyDrift) =>
        AssertOrdinaryHeldFinalizedPresentationAsync(lateDrift, afterResponse, materializationError, storyCut, historyDrift);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task GuaranteedTreatment_OrdinaryHeldAppendsValidExistingStoryWithoutCorruption(bool bomOnly)
    {
        const string oldRow = """{"turn":41,"player":"Прежний ход","narrative":"Существующая история"}""";
        var bytes = System.Text.Encoding.UTF8.GetBytes("\uFEFF" + (bomOnly ? string.Empty : oldRow));
        return AssertOrdinaryHeldFinalizedPresentationAsync(false, false, false, false, false, bytes);
    }

    private async Task AssertOrdinaryHeldFinalizedPresentationAsync(bool lateDrift, bool afterResponse,
        bool materializationError, bool storyCut, bool historyDrift, byte[]? initialStory = null,
        bool verifyColdHold = false, string[]? coldModes = null)
    {
        var postStoryCut = coldModes?.Contains("continue-post-story", StringComparer.Ordinal) == true;
        var cutArmed = false;
        var postStoryFaults = 0;
        const string postStoryFault = "controlled accepted dice rotation after durable held story";
        await using var held = await CreateOrdinaryHeldAuditFixtureAsync(initialStory,
            continueIdentity: coldModes?.Any(IsActualColdContinueMode) == true,
            hooks: postStoryCut ? new FileSystemManagerHooks
            {
                BeforeCanonicalMutationBoundaryAsync = path =>
                {
                    if (cutArmed && path == PendingTurnStateService.PendingDiceStatePath)
                    {
                        cutArmed = false;
                        postStoryFaults++;
                        throw new InvalidDataException(postStoryFault);
                    }
                    return Task.CompletedTask;
                }
            } : null);
        using var owned = new CleanupOwnedFixture(held.Root, line => _directGachaOutput?.WriteLine(line));
        var fs = held.FileSystem;
        const string narrativePath = "output/narrative_response.json";
        const string readyPath = "ready/turn_complete.json";
        const string inputPath = "input/turn_request.json";
        const string originalPath = LiveTurnPreparationService.PendingTurnSnapshotManifestPath;
        const string unexpectedProse = "Unreviewed late claim: the patient lost an additional resource.";
        var originalRead = PendingTurnSnapshotReader.ReadCurrent(fs, held.Lease,
            [MortalLivingWorldSource.WorldTimePath, ProgressionScheduleService.SchedulePath]);
        Assert.True(originalRead.Success, DescribeValidationIssues(originalRead.Issues));
        var original = originalRead.Snapshot!;
        var originalGeneration = Assert.IsType<string>(fs.ReadExistingSessionGeneration(held.Lease));
        var originalRequest = Assert.IsType<byte[]>(await held.ReadFileBytesAsync(inputPath));
        var originalManifest = Assert.IsType<byte[]>(await held.ReadFileBytesAsync(originalPath));
        await held.ReleaseLeaseAsync();
        await WriteGuaranteedNativeOrdinaryOutputsAsync(fs, original);
        const string debugPath = "output/debug_logs.json";
        var debug = ParseJsonObjectBytes(Assert.IsType<byte[]>(await fs.ReadFileBytesAsync(debugPath)));
        debug["npcSkillClaims"] = new JsonArray();
        await fs.WriteFileAtomicAsync(debugPath, debug.ToJsonString());
        var expectedNarrative = ParseJsonObjectBytes(Assert.IsType<byte[]>(
            await fs.ReadFileBytesAsync(narrativePath)))["response"]!.GetValue<string>();
        var readyBytes = Assert.IsType<byte[]>(await fs.ReadFileBytesAsync(readyPath));
        var reviews = 0;
        var checkpoints = 0;
        var driftCount = 0;
        byte[]? finalizedResources = null;
        byte[]? finalizedHistory = null;
        byte[]? finalizedWounds = null;
        var preservedControl = new Dictionary<string, byte[]?>(StringComparer.Ordinal);
        string? activeStoryPath = null;
        byte[]? injectedStory = null;
        var logger = new SpiritualLifecycleTestLogger();
        var runtime = CreateGameEngineRuntime(fs, new MortalLivingWorldJourneyInput(fs),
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
                    if (point == SessionFinalizationCheckpoint.AcceptedOutcomeValidatedBeforeMaterialization)
                    {
                        checkpoints++;
                        Assert.Equal(1, reviews);
                        await AssertOrdinaryTreatmentOwnerPublishedAsync(held);
                        finalizedResources = Assert.IsType<byte[]>(await fs.ReadFileBytesAsync(ResourceMaterializationContract.StatePath));
                        finalizedHistory = Assert.IsType<byte[]>(await fs.ReadFileBytesAsync(WoundHistoryState.HistoryPath));
                        finalizedWounds = Assert.IsType<byte[]>(await fs.ReadFileBytesAsync(WoundCarrierCatalog.PlayerPath));
                        foreach (var path in new[] { PendingTurnStateService.PendingDiceStatePath,
                                     "game_state/control/validation_repair_request.json",
                                     "game_state/control/validation_repair_ready.json",
                                     "game_state/control/terminal_protocol_failure_request.json",
                                     "ready/turn_error.json", QteSceneService.QteOfferPath })
                            preservedControl.Add(path, await fs.ReadFileBytesAsync(path));
                    }
                    var cut = storyCut ? SessionFinalizationCheckpoint.OrdinaryHeldFinalizedPresentationBeforeStoryPublication
                        : afterResponse ? SessionFinalizationCheckpoint.PostAcceptedMaterializedStateBeforeValidation
                            : SessionFinalizationCheckpoint.AcceptedOutcomeValidatedBeforeMaterialization;
                    if (postStoryCut && point == SessionFinalizationCheckpoint.OrdinaryHeldFinalizedPresentationBeforeStoryPublication)
                        cutArmed = true;
                    if (!lateDrift || point != cut) return;
                    Assert.Equal(1, checkpoints);
                    driftCount++;
                    if (materializationError)
                        throw new IOException("Controlled post-finalization materialization read failed.");
                    if (historyDrift)
                    {
                        var path = Assert.IsType<string>(activeStoryPath);
                        // Independent current-prefix mutation, not a game
                        // action. The actual reviewed writer may not extend it.
                        await fs.AppendFileAtomicAsync(path, JsonSerializer.Serialize(new StoryEntry
                        {
                            Turn = -1, Player = "[Controlled history drift]", Narrative = "Different story prefix."
                        }) + "\n");
                        injectedStory = Assert.IsType<byte[]>(await fs.ReadFileBytesAsync(path));
                        return;
                    }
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
            activeStoryPath = storyPath;
            var beforeStory = await fs.ReadFileBytesAsync(storyPath);
            if (initialStory is not null)
                Assert.Equal(initialStory, beforeStory);
            var accepted = await runtime.Engine.WaitForGmResponse();
            preservedControl.TryGetValue(PendingTurnStateService.PendingDiceStatePath, out var diceBefore);
            var diceAfter = await fs.ReadFileBytesAsync(PendingTurnStateService.PendingDiceStatePath);
            var diceUnchanged = diceBefore is null ? diceAfter is null : diceAfter is not null && diceBefore.AsSpan().SequenceEqual(diceAfter);
            WritePhysicalInjuryDiagnostic("ordinary_held_finalized_presentation_boundary",
                new { lateDrift, afterResponse, materializationError, storyCut, historyDrift, reviews, checkpoints, driftCount, accepted,
                    turn = runtime.GameLoop.TurnNumber, PendingDiceUnchanged = diceUnchanged, postStoryCut, postStoryFaults, Diagnostics = logger.Describe() });
            Assert.Equal(1, reviews);
            Assert.Equal(1, checkpoints);
            Assert.Equal(6, preservedControl.Count);
            Assert.Equal(lateDrift ? 1 : 0, driftCount);
            await AssertOrdinaryTreatmentOwnerPublishedAsync(held);
            Assert.Equal(finalizedResources, await fs.ReadFileBytesAsync(ResourceMaterializationContract.StatePath));
            Assert.Equal(finalizedHistory, await fs.ReadFileBytesAsync(WoundHistoryState.HistoryPath));
            Assert.Equal(finalizedWounds, await fs.ReadFileBytesAsync(WoundCarrierCatalog.PlayerPath));
            if (lateDrift)
            {
                Assert.False(accepted);
                Assert.Equal(41, runtime.GameLoop.TurnNumber);
                Assert.Equal(historyDrift ? Assert.IsType<byte[]>(injectedStory) : beforeStory,
                    await fs.ReadFileBytesAsync(storyPath));
                Assert.Equal(originalRequest, await fs.ReadFileBytesAsync(inputPath));
                Assert.Equal(originalManifest, await fs.ReadFileBytesAsync(originalPath));
                Assert.Equal(readyBytes, await fs.ReadFileBytesAsync(readyPath));
                foreach (var pair in preservedControl)
                    Assert.Equal(pair.Value, await fs.ReadFileBytesAsync(pair.Key));
            }
            else
            {
                Assert.Equal(!postStoryCut, accepted);
                Assert.Equal(42, runtime.GameLoop.TurnNumber);
                Assert.Equal(postStoryCut ? 1 : 0, postStoryFaults);
                if (postStoryCut)
                {
                    Assert.Contains(postStoryFault, logger.Describe(), StringComparison.Ordinal);
                    Assert.True(diceUnchanged);
                    Assert.Equal(originalRequest, await fs.ReadFileBytesAsync(inputPath));
                    Assert.Equal(originalManifest, await fs.ReadFileBytesAsync(originalPath));
                    foreach (var pair in preservedControl)
                        Assert.Equal(pair.Value, await fs.ReadFileBytesAsync(pair.Key));
                }
                var afterStory = Assert.IsType<byte[]>(await fs.ReadFileBytesAsync(storyPath));
                var prefix = beforeStory ?? System.Text.Encoding.UTF8.GetPreamble();
                Assert.True(afterStory.Length > prefix.Length && afterStory.AsSpan(0, prefix.Length).SequenceEqual(prefix));
                var appended = CanonicalJsonUtf8.DecodeOneOptionalBom(afterStory.AsSpan(prefix.Length).ToArray());
                if (initialStory is not null)
                {
                    var bomOnly = initialStory.AsSpan().SequenceEqual(System.Text.Encoding.UTF8.GetPreamble());
                    var rawStory = CanonicalJsonUtf8.DecodeOneOptionalBom(afterStory);
                    var storyRows = rawStory.Split('\n', StringSplitOptions.RemoveEmptyEntries);
                    Assert.Equal(bomOnly ? 1 : 2, storyRows.Length);
                    Assert.Equal(!bomOnly && initialStory.Length > 0 && initialStory[^1] != (byte)'\n',
                        appended.StartsWith('\n'));
                    if (!bomOnly)
                        Assert.Equal(41, JsonNode.Parse(storyRows[0])!["turn"]!.GetValue<int>());
                    Assert.Equal(42, JsonNode.Parse(storyRows[^1])!["turn"]!.GetValue<int>());
                }
                var row = JsonNode.Parse(Assert.Single(appended.Split('\n', StringSplitOptions.RemoveEmptyEntries)))!.AsObject();
                Assert.Equal(42, row["turn"]!.GetValue<int>());
                Assert.Equal("Stabilize the accepted wound with the exact held energy resource.", row["player"]!.GetValue<string>());
                Assert.Equal(expectedNarrative, row["narrative"]!.GetValue<string>());
                Assert.Equal(original.RequestId, row["requestId"]!.GetValue<string>());
                Assert.Equal(originalGeneration, row["sessionGeneration"]!.GetValue<string>());
                Assert.DoesNotContain(unexpectedProse, appended);
                if (postStoryCut)
                    Assert.Equal(readyBytes, await fs.ReadFileBytesAsync(readyPath));
                else Assert.Null(await fs.ReadFileBytesAsync(readyPath));
            }
        }
        finally
        {
            await held.ReleaseLeaseAsync();
            await runtime.AudioService.DisposeAsync();
        }
        if (verifyColdHold)
            await AssertSelectedOrdinaryHeldColdOriginalAsync(held, original, originalGeneration, coldModes);
    }
}
