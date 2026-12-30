using System.Text.Json;
using System.Text.Json.Nodes;
using BookOfEternityClient.Configuration;
using BookOfEternityClient.Core;
using BookOfEternityClient.Models;
using BookOfEternityClient.Services;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed partial class GameEngineTurnLifecycleTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task GuidedGuaranteedTreatmentAndIndependentQteBothSettleOnce(bool repairFirst) =>
        RunGuidedJointTreatmentAsync(repairFirst, cutAfterFirstGraph: false);

    [Fact]
    public Task GuidedFirstGraphPostCommitFaultRetainsExactHoldWithoutSettlement() =>
        RunGuidedJointTreatmentAsync(repairFirst: false, cutAfterFirstGraph: true);

    [Fact]
    public Task GuidedFirstValidJointInvokesSelectedReviewerBeforeSettlement() =>
        RunGuidedJointTreatmentAsync(repairFirst: false, cutAfterFirstGraph: false, selectedReviewer: true);

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public Task GuidedJointSelectedReviewerRepairAndWrongDigest(bool repairFirst, bool wrongDigest) =>
        RunGuidedJointTreatmentAsync(repairFirst, cutAfterFirstGraph: false,
            selectedReviewer: true, wrongDigest: wrongDigest);

    [Fact]
    public async Task GuidedFirstSelectedReviewerCommonColdCompletionProfile()
    {
        // One ordinary real fixture both measures the named nested common
        // stages and produces the genuine published/unapplied cold boundary.
        var timings = new System.Collections.Concurrent.ConcurrentDictionary<string,
            (int Begin, int End, long Ticks)>(StringComparer.Ordinal);
        using var fixture = new GameEngineTurnLifecycleTests(_directGachaOutput, null,
            operationTimingObserver: (name, boundary, elapsed) =>
            {
                if (!name.StartsWith("Joint", StringComparison.Ordinal) &&
                    !name.StartsWith("MortalJointAudit.", StringComparison.Ordinal) &&
                    !name.StartsWith("GameEngine.", StringComparison.Ordinal) &&
                    !name.StartsWith("ValidationReadSet.", StringComparison.Ordinal)) return;
                var begin = boundary == "begin" ? 1 : 0;
                var end = boundary == "end" ? 1 : 0;
                timings.AddOrUpdate(name, (begin, end, elapsed.Ticks), (_, prior) =>
                    (prior.Begin + begin, prior.End + end, prior.Ticks + elapsed.Ticks));
            });
        try
        {
            await fixture.RunGuidedJointTreatmentAsync(repairFirst: false, cutAfterFirstGraph: false,
                selectedReviewer: true, pauseCommonForCold: true);
        }
        finally
        {
            var rows = timings.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => new
            {
                Name = pair.Key, pair.Value.Begin, pair.Value.End,
                Seconds = TimeSpan.FromTicks(pair.Value.Ticks).TotalSeconds
            }).ToArray();
            _directGachaOutput?.WriteLine("GUIDED_JOINT_COMMON_PROFILE " + JsonSerializer.Serialize(rows));
            Console.WriteLine("GUIDED_JOINT_COMMON_PROFILE " + JsonSerializer.Serialize(rows));
        }
        foreach (var name in new[] { "GameEngine.CreateJointRepairCommonPlanAsync",
            "GameEngine.PrevalidateJointRepairPublicationTransactionAsync", "JointResources.RecomputeQteAsync",
            "JointCommonAuthority.ValidateCurrentAsync" })
        {
            Assert.True(timings.TryGetValue(name, out var row), "Missing phase: " + name);
            Assert.True(row.Begin > 0);
            Assert.Equal(row.Begin, row.End);
        }
    }

    private async Task RunGuidedJointTreatmentAsync(bool repairFirst, bool cutAfterFirstGraph,
        bool selectedReviewer = false, bool wrongDigest = false, bool pauseCommonForCold = false)
    {
        using var owned = new CleanupOwnedFixture(_rootPath, line => _directGachaOutput?.WriteLine(line));
        IDisposable? predecessorInput = null;
        QteStoryRun source;
        try
        {
            source = await RunActualQteStorySourceAsync(physicalDeclaration: true, physicalMaximum: 2,
                retainLiveInput: input => predecessorInput = input,
                configureBeforePreparation: ConfigureJointCompletionWorldBeforeOriginalAsync);
        }
        finally { predecessorInput?.Dispose(); }
        Assert.Null(source.Failure);
        Assert.True(source.ActionObserved);
        await AssertGenuinePendingQteSourceAsync(source);
        var occurrence = await AssertActualPhysicalOccurrenceAsync(source, 2);
        await AssertJointPriorLifecycleInactiveBaselineAsync(source);
        await source.Runtime!.AudioService.DisposeAsync();

        var storyBefore = Assert.IsType<byte[]>(await _fs.ReadFileBytesAsync(QteStoryPath));
        var historyBefore = ReadCurrentTreatmentHistory(_fs);
        Assert.True(historyBefore.IsValid, DescribeValidationIssues(historyBefore.Issues));
        var input = new QueuedConsoleInputSource([]);
        var console = new TestExplorerConsole();
        var log = new SpiritualLifecycleTestLogger();
        TurnRequest? turn = null;
        PendingTurnSnapshotReadAuthority? original = null;
        MortalWoundTreatmentAttemptRequest? held = null;
        JsonObject? decision = null;
        JsonNode? guidedHold = null;
        Dictionary<string, byte[]?>? before = null;
        Dictionary<string, byte[]?>? coldBefore = null;
        string? coldScene = null;
        Dictionary<string, byte[]?>? gmOutputs = null;
        var codes = new List<string>();
        var repairs = 0;
        var graphCut = 0;
        var reviewCalls = 0;
        var settledCalls = 0;
        Exception? repairFailure = null;
        const string repairPath = "game_state/control/validation_repair_request.json";
        const string readyPath = "game_state/control/validation_repair_ready.json";
        var runtime = CreateGameEngineRuntime(_fs, input, settings =>
        {
            InertRealmSettings(settings); settings.GmBridgeAutoStart = false;
            settings.AutosaveIntervalTurns = 0;
            settings.MortalIndependentReviewerEnabled = selectedReviewer;
        }, finalizationHooks: new GameEngineSessionFinalizationHooks
        {
            ReviewOrdinaryLivingWorldAuditAsync = selectedReviewer ? async packet =>
            {
                reviewCalls++;
                Assert.Equal(0, settledCalls);
                Assert.Equal(43, JsonNode.Parse(packet.InputJson)!["turn"]!.GetValue<int>());
                var originalWound = Assert.Single(packet.Documents,
                    doc => doc.Id == "original:" + WoundCarrierCatalog.PlayerPath);
                var candidateWound = Assert.Single(packet.Documents,
                    doc => doc.Id == "projected:" + WoundCarrierCatalog.PlayerPath);
                Assert.Equal("original", originalWound.Role);
                Assert.Equal("candidate", candidateWound.Role);
                Assert.NotEqual(originalWound.Text, candidateWound.Text);
                await using var reviewLease = await _fs.AcquireCanonicalWriteLeaseAsync();
                Assert.Equal(before![WoundCarrierCatalog.PlayerPath],
                    await _fs.ReadFileBytesAsync(reviewLease, WoundCarrierCatalog.PlayerPath));
                Assert.Equal(storyBefore, await _fs.ReadFileBytesAsync(reviewLease, QteStoryPath));
                return new MortalTurnAuditResult(MortalTurnAuditVerdict.Pass,
                    wrongDigest ? new string('0', 64) : packet.Digest, [], string.Empty);
            } : null,
            AtCheckpointAsync = async checkpoint =>
            {
                if (checkpoint == SessionFinalizationCheckpoint.MortalJointCommonReadbackSettledBeforeProgression)
                {
                    settledCalls++;
                    if (selectedReviewer) Assert.Equal(1, reviewCalls);
                    if (pauseCommonForCold)
                        throw new InvalidDataException("guided-known-common-unapplied test pause");
                }
                if (cutAfterFirstGraph && checkpoint == SessionFinalizationCheckpoint.MortalGuidedFirstGraphCommittedBeforeReadback)
                {
                    graphCut++;
                    throw new InvalidOperationException("guided-first-graph-post-commit-cut");
                }
                if (checkpoint != SessionFinalizationCheckpoint.TerminalWaitStarted || turn is not null) return;
                await using var lease = await _fs.AcquireCanonicalWriteLeaseAsync();
                turn = JsonSerializer.Deserialize<TurnRequest>(
                    Assert.IsType<string>(await _fs.ReadFileAsync(lease, LiveTurnPreparationService.TurnRequestPath)),
                    SharedJsonOptions.PrettyCamelCaseUnsafeRelaxed)!;
                Assert.NotNull(turn.MortalTreatment);
                Assert.Equal(43, turn.TurnNumber);
                original = MortalQteWoundOpportunityProjection.ReadSnapshot(_fs, lease);
                // The prior summary is delivered in this actual request and
                // the current prepared source must not resurrect it on repair.
                Assert.Contains("QTE SUMMARY FROM PREVIOUS LOCAL SCENE:", turn.SystemReminder);
                var prepared = PendingTurnSnapshotReader.ReadCurrent(_fs, lease,
                    new PendingTurnSnapshotPathSelection(["game_state/meta/soul_state.json", QteSceneService.QteRuntimePath], []));
                Assert.True(prepared.Success, DescribeValidationIssues(prepared.Issues));
                var preparedRuntime = Assert.IsType<byte[]>(prepared.Snapshot!.ReadRequiredBytes(QteSceneService.QteRuntimePath));
                Assert.Equal(preparedRuntime, await _fs.ReadFileBytesAsync(lease, QteSceneService.QteRuntimePath));
                Assert.Null(JsonNode.Parse(CanonicalJsonUtf8.DecodeOneOptionalBom(preparedRuntime))!["lastResolvedQteSummaryPendingReminder"]);
                var offer = Assert.Single(MortalQteWoundOpportunityProjection.Project(original));
                Assert.Equal(occurrence.OpportunityRef, offer["opportunityRef"]!.GetValue<string>());
                Assert.Equal("II", offer["maximumSeverity"]!.GetValue<string>());
                var context = new SpiritualSelfTreatmentStageContext(turn.SessionId, turn.RequestId, turn.TurnNumber, turn.ProgressionControl!);
                var admission = await WoundApplicationService.ResolveMortalTreatmentInputAsync(_fs, lease, context, requireRetained: true);
                held = admission.Request;
                Assert.Equal("guaranteed", held.Mode);
                Assert.Equal("field_medic_01", held.Coordinates.ProviderId);
                admission.Owner.RequireOriginalGuidedTreatmentRequest(held);
                guidedHold = JsonNode.Parse(Assert.IsType<string>(await _fs.ReadFileAsync(lease,
                    WoundAcceptedTurnSnapshotContract.PendingResolutionPath)))!["guidedTreatmentRequest"]!.DeepClone();
                Assert.Equal(held.RequestFingerprint, guidedHold["requestFingerprint"]!.GetValue<string>());
                var proposal = CreateMortalComponentProposal();
                proposal["severity"] = repairFirst ? "III" : "II";
                decision = new JsonObject { ["opportunityRef"] = occurrence.OpportunityRef, ["decision"] = "materialize",
                    ["woundRef"] = "guided_joint_fresh_cut", ["proposal"] = proposal };
                before = await CaptureConfirmedClaimReadImagesAsync(_fs, lease);
                await ExplorerWoundSelfTreatmentTests.WriteMortalTreatmentJourneyResponseAsync(_fs, lease, turn, null,
                    decision, MortalComponentAcquisition);
                if (repairFirst)
                {
                    // Read-only diagnostic of the actual authored public draft. This
                    // never allocates a hold or installs a repair packet.
                    var narrativeRoot = JsonNode.Parse(Assert.IsType<string>(await _fs.ReadFileAsync(lease,
                        "output/narrative_response.json")))!;
                    var adapter = MortalWoundOpportunityAdapter.ComposeQteAcceptedResponse(_fs, lease,
                        Assert.IsType<string>(await _fs.ReadFileAsync(lease, MortalWoundOpportunityAdapter.DecisionPath)),
                        narrativeRoot["response"]!.GetValue<string>());
                    Console.WriteLine("GUIDED_SOURCE_DRAFT_CODES " + string.Join("; ",
                        adapter?.Issues.Select(issue => issue.Code + "/" + (issue.WoundRepairContext is not null)) ?? []));
                }
                gmOutputs = new(StringComparer.Ordinal);
                foreach (var path in new[] { "game_state/npcs/npc_journals.json", "output/narrative_response.json",
                    "output/interface_updates.json", "output/debug_logs.json" })
                    gmOutputs[path] = Assert.IsType<byte[]>(await _fs.ReadFileBytesAsync(lease, path));
                if (pauseCommonForCold)
                {
                    coldBefore = await CaptureConfirmedClaimReadImagesAsync(_fs, lease);
                    coldScene = JsonNode.Parse(Assert.IsType<string>(await _fs.ReadFileAsync(lease,
                        "output/narrative_response.json")))!["response"]!.GetValue<string>();
                }
            }
        }, logger: log, explorerConsole: console);
        try
        {
            runtime.GameLoop.SetSession(source.Source!.SessionId, 42);
            await runtime.StateManager.RefreshGameStateAsync();
            var opened = await WoundApplicationService.OpenAsync(_fs, "/лечить", treatment: true);
            var menu = Assert.IsType<WoundCommandState>(opened.WoundCommandState);
            var available = menu.Targets.Where(target => target.Available).ToArray();
            var selected = menu.IsTargetSelection ? menu.ForTarget(Assert.Single(available, target => target.Owner.OwnerKind == "player")) : menu;
            var choices = selected.Choices.Where(candidate => candidate.Available).ToArray();
            var choice = Assert.Single(choices, candidate => candidate.Selection.MortalTreatment?.Mode == "guaranteed" &&
                candidate.Selection.MortalTreatment.Provider.OwnerId == "field_medic_01");
            var selections = new List<string>();
            if (menu.IsTargetSelection)
            {
                var self = Assert.Single(available, target => target.Owner.OwnerKind == "player");
                selections.Add((Array.IndexOf(available, self) + 1) + ". " + self.Label);
            }
            selections.Add((Array.IndexOf(choices, choice) + 1) + ". " + choice.Name + " — " + choice.Severity);
            console.QueueAnySelection(selections.ToArray());
            console.QueueAnyConfirmResponse(true);
            var action = await runtime.Explorer.TryProcessCommand("/лечить");
            Assert.Equal(WoundApplicationService.MortalTreatmentActionText, action);
            Assert.Single(console.ConfirmPrompts);

            _consolePublicationObserver = ObserveRepair;
            await runtime.Engine.ProcessPlayerTurn(action);
            Assert.NotNull(held);
            if (cutAfterFirstGraph)
            {
                Assert.Equal(1, graphCut);
                Assert.Equal(0, repairs);
                Assert.Equal(42, runtime.GameLoop.TurnNumber);
                Assert.Contains("guided-first-graph-post-commit-cut", log.Describe());
                Assert.Contains(nameof(CoordinatedStatePublicationUncertainException), log.Describe());
                await using var heldLease = await _fs.AcquireCanonicalWriteLeaseAsync();
                var pending = JsonNode.Parse(Assert.IsType<string>(await _fs.ReadFileAsync(heldLease,
                    WoundAcceptedTurnSnapshotContract.PendingResolutionPath)))!.AsObject();
                Assert.True(JsonNode.DeepEquals(guidedHold, pending["guidedTreatmentRequest"]));
                var checkpoint = MortalJointRepairCheckpoint.Parse(JsonSerializer.SerializeToElement(pending["jointRepairCheckpoint"]));
                Assert.True(checkpoint.IsValid, DescribeValidationIssues(checkpoint.Issues));
                Assert.True(checkpoint.Checkpoint!.IsFirstAcceptedGuided);
                Assert.Empty(pending["repairPackets"]!.AsArray());
                Assert.Empty(pending["repairReceipts"]!.AsArray());
                Assert.Null(pending[MortalJointInterfacePublication.PendingField]);
                Assert.Empty(MortalJointRepairCheckpoint.ValidatePendingEnvelope(JsonSerializer.SerializeToElement(pending)));
                Assert.Null(await _fs.ReadFileBytesAsync(heldLease, MortalQteDecisionPublication.StatePath));
                foreach (var path in new[] { LiveTurnPreparationService.TurnRequestPath,
                    LiveTurnPreparationService.PendingTurnSnapshotManifestPath, PendingTurnSnapshotAuthority.AuthorityPath,
                    AcceptedMechanicsPlan.WoundCommandPath, WoundHistoryState.HistoryPath,
                    ResourceMaterializationContract.HistoryPath, ResourceMaterializationContract.StatePath,
                    WoundCarrierCatalog.PlayerPath, MortalWoundOccurrenceState.StatePath,
                    MortalWoundOpportunityReceiptState.StatePath, QteSceneService.QteRuntimePath })
                {
                    before!.TryGetValue(path, out var prior);
                    Assert.Equal(prior, await _fs.ReadFileBytesAsync(heldLease, path));
                }
                Assert.Equal(storyBefore, await _fs.ReadFileBytesAsync(heldLease, QteStoryPath));
                return;
            }
            Assert.True(reviewCalls == (selectedReviewer ? 1 : 0),
                "Selected audit callback count mismatch. " + log.Describe());
            Assert.True(repairFailure is null, repairFailure?.ToString() + "\n" + log.Describe());
            Assert.Equal(repairFirst ? 1 : 0, repairs);
            if (pauseCommonForCold)
            {
                Assert.Equal(1, settledCalls);
                Assert.Equal(42, runtime.GameLoop.TurnNumber);
                Assert.Contains("guided-known-common-unapplied test pause", log.Describe());
                Assert.NotNull(coldBefore);
                Assert.False(string.IsNullOrWhiteSpace(coldScene));
                await RunJointAppliedBeforeStoryColdAsync(runtime.Engine, original!, held!.RequestFingerprint,
                    coldBefore!, coldScene!, expectedPhase: "unapplied");
                return;
            }
            if (wrongDigest)
            {
                Assert.Equal(42, runtime.GameLoop.TurnNumber);
                Assert.Equal(0, settledCalls);
                await using var heldLease = await _fs.AcquireCanonicalWriteLeaseAsync();
                var pending = JsonNode.Parse(Assert.IsType<string>(await _fs.ReadFileAsync(heldLease,
                    WoundAcceptedTurnSnapshotContract.PendingResolutionPath)))!.AsObject();
                Assert.True(JsonNode.DeepEquals(guidedHold, pending["guidedTreatmentRequest"]));
                var joint = MortalJointRepairCheckpoint.Parse(JsonSerializer.SerializeToElement(pending["jointRepairCheckpoint"]));
                Assert.True(joint.IsValid, DescribeValidationIssues(joint.Issues));
                Assert.True(joint.Checkpoint!.IsFirstAcceptedGuided);
                var published = MortalJointInterfacePublication.Read(JsonSerializer.SerializeToElement(
                    pending[MortalJointInterfacePublication.PendingField]));
                Assert.Equal("Published", published.State);
                Assert.True(published.ReviewRequired);
                Assert.Empty(pending["repairPackets"]!.AsArray());
                Assert.Empty(pending["repairReceipts"]!.AsArray());
                Assert.Null(await _fs.ReadFileBytesAsync(heldLease, MortalQteDecisionPublication.StatePath));
                foreach (var path in new[] { LiveTurnPreparationService.TurnRequestPath,
                    LiveTurnPreparationService.PendingTurnSnapshotManifestPath, PendingTurnSnapshotAuthority.AuthorityPath,
                    AcceptedMechanicsPlan.WoundCommandPath, WoundHistoryState.HistoryPath,
                    ResourceMaterializationContract.HistoryPath, ResourceMaterializationContract.StatePath,
                    WoundCarrierCatalog.PlayerPath, MortalWoundOccurrenceState.StatePath,
                    MortalWoundOpportunityReceiptState.StatePath, QteSceneService.QteRuntimePath })
                {
                    // CaptureConfirmedClaimReadImagesAsync enumerates the complete
                    // original tree; an unlisted path must still be absent.
                    before!.TryGetValue(path, out var prior);
                    Assert.Equal(prior, await _fs.ReadFileBytesAsync(heldLease, path));
                }
                Assert.Equal(storyBefore, await _fs.ReadFileBytesAsync(heldLease, QteStoryPath));
                return;
            }
            if (selectedReviewer) Assert.Equal(1, settledCalls);
            Assert.True(runtime.GameLoop.TurnNumber == 43, "Expected accepted turn 43, actual " + runtime.GameLoop.TurnNumber + "\n" + log.Describe());

            await using var lease = await _fs.AcquireCanonicalWriteLeaseAsync();
            var receipt = MortalWoundOpportunityReceiptState.Parse(await _fs.ReadFileAsync(lease, MortalWoundOpportunityReceiptState.StatePath),
                MortalWoundOpportunityReceiptState.StatePath);
            Assert.True(receipt.IsValid, DescribeValidationIssues(receipt.Issues));
            var created = Assert.Single(receipt.State!.Receipts, row => row.OpportunityId == occurrence.OccurrenceId);
            Assert.Equal("materialize", created.Decision);
            Assert.Equal(turn!.SessionId, created.SessionId);
            Assert.Equal(turn.RequestId, created.RequestId);
            Assert.Equal(original!.SnapshotToken, created.SnapshotToken);
            Assert.Equal(43, created.Turn);
            Assert.NotEqual(held!.Coordinates.WoundId, created.WoundId);
            var currentOccurrences = MortalWoundOccurrenceState.Parse(await _fs.ReadFileAsync(lease, MortalWoundOccurrenceState.StatePath),
                MortalWoundOccurrenceState.StatePath);
            Assert.True(currentOccurrences.IsValid, DescribeValidationIssues(currentOccurrences.Issues));
            Assert.DoesNotContain(currentOccurrences.State!.Occurrences, row => row.OccurrenceId == occurrence.OccurrenceId);
            var history = WoundHistoryState.Parse(await _fs.ReadFileAsync(lease, WoundHistoryState.HistoryPath), WoundHistoryState.HistoryPath);
            Assert.True(history.IsValid, DescribeValidationIssues(history.Issues));
            Assert.Equal(historyBefore.State!.Transitions.Select(row => JsonSerializer.Serialize(row, SharedJsonOptions.PrettyCamelCaseUnsafeRelaxed)),
                history.State!.Transitions.Take(historyBefore.State.Transitions.Count).Select(row =>
                    JsonSerializer.Serialize(row, SharedJsonOptions.PrettyCamelCaseUnsafeRelaxed)));
            var newRows = history.State.Transitions.Skip(historyBefore.State.Transitions.Count).ToArray();
            Assert.Equal(2, newRows.Length);
            Assert.All(newRows, row => Assert.Equal(43, row.Turn));
            var acquisition = Assert.Single(newRows, row => row.Kind == "create" && row.WoundId == created.WoundId);
            var treatment = Assert.IsType<MortalWoundTreatmentPersistedResult>(Assert.Single(newRows,
                row => row.Kind == "treat" && row.WoundId == held.Coordinates.WoundId).TransitionResult);
            Assert.True(treatment.HasGuidedPublicationWitness);
            Assert.Equal(held.RequestFingerprint, treatment.Request.RequestFingerprint);
            var wounds = JsonNode.Parse(Assert.IsType<string>(await _fs.ReadFileAsync(lease,
                WoundCarrierCatalog.PlayerPath)))!["activeWounds"]!.AsArray();
            Assert.Equal(2, wounds.Count);
            var treated = Assert.Single(wounds.OfType<JsonObject>(),
                wound => wound["woundId"]!.GetValue<string>() == held.Coordinates.WoundId);
            Assert.Equal("stabilized", treated["care"]!["state"]!.GetValue<string>());
            var acquired = Assert.Single(wounds.OfType<JsonObject>(),
                wound => wound["woundId"]!.GetValue<string>() == created.WoundId);
            Assert.Equal("II", acquired["severity"]!["value"]!.GetValue<string>());
            Assert.Equal(2, acquired["severity"]!["rank"]!.GetValue<int>());
            Assert.Equal(acquisition.EventRef, acquired["severity"]!["lastChangeEventRef"]!.GetValue<string>());
            var definitions = ResourceDefinitionCatalog.ParseCanonical(await _fs.ReadFileAsync(lease, ResourceMaterializationContract.DefinitionsPath), false);
            Assert.True(definitions.IsValid, DescribeValidationIssues(definitions.Issues));
            var resourceHistory = ResourceHistoryState.ParseCanonical(await _fs.ReadFileAsync(lease, ResourceMaterializationContract.HistoryPath), definitions.Catalog!, false);
            Assert.True(resourceHistory.IsValid, DescribeValidationIssues(resourceHistory.Issues));
            var resources = ResourceStateContract.ParseCanonical(await _fs.ReadFileAsync(lease,
                ResourceMaterializationContract.StatePath), definitions.Catalog!, false);
            Assert.True(resources.IsValid, DescribeValidationIssues(resources.Issues));
            Assert.Empty(resourceHistory.History!.ValidateStateAgreement(resources.Ledger!));
            var spend = Assert.Single(resourceHistory.History!.Transitions, row => row.Turn == 43 &&
                row.Coordinate.ResourceKey == "energy" && row.Operation == ResourceTransitionOperation.Spend);
            Assert.Equal(ResourceMutationPhase.RegisteredSystemOutcome, spend.Phase);
            Assert.Equal(2m, spend.RequestedAmount);
            Assert.Equal(2m, spend.AppliedAmount);
            Assert.Equal(spend.AfterState!.Current, Assert.Single(resources.Ledger!.Entries,
                row => row.Coordinate.ResourceKey == "energy").Current);
            var story = Assert.IsType<byte[]>(await _fs.ReadFileBytesAsync(lease, QteStoryPath));
            Assert.True(story.AsSpan().StartsWith(storyBefore));
            Assert.Single(CanonicalJsonUtf8.DecodeOneOptionalBom(story[storyBefore.Length..]).Split('\n', StringSplitOptions.RemoveEmptyEntries));
            Assert.Null(await _fs.ReadFileBytesAsync(lease, AcceptedMechanicsPlan.WoundCommandPath));
            Assert.Null(await _fs.ReadFileBytesAsync(lease, WoundAcceptedTurnSnapshotContract.PendingResolutionPath));
            var currentRuntime = JsonNode.Parse(Assert.IsType<string>(await _fs.ReadFileAsync(lease, QteSceneService.QteRuntimePath)));
            Assert.Null(currentRuntime!["lastResolvedQteSummaryPendingReminder"]);
        }
        finally
        {
            _consolePublicationObserver = null;
            await runtime.AudioService.DisposeAsync();
        }

        void ObserveRepair(TrustedLocalPublicationPhase phase, int _)
        {
            if (phase != TrustedLocalPublicationPhase.Committed || turn is null || repairFailure is not null) return;
            try
            {
                using var journal = CleanupPublicationCut.Metadata(File.ReadAllBytes(Path.Combine(_fs.RuntimeRootPath, "trusted-local-publication-v1", "active.json")));
                var members = journal.RootElement.GetProperty("Members").EnumerateArray();
                if (!members.Any(row => row.GetProperty("Path").GetString() == _fs.ResolvePath(repairPath) &&
                    row.GetProperty("After").GetProperty("Exists").GetBoolean())) return;
                repairs++;
                var raw = File.ReadAllText(_fs.ResolvePath(repairPath));
                var packet = JsonNode.Parse(raw)!.AsObject();
                codes.AddRange(packet["errors"]!.AsArray().Select(row => row!["code"]!.GetValue<string>()));
                Assert.True(repairFirst && repairs == 1 && codes.Contains("wound_severity_above_opportunity"),
                    "Unexpected repair: " + string.Join(", ", codes));
                Assert.Equal(turn.SessionId, packet["sessionId"]!.GetValue<string>());
                Assert.Equal(turn.RequestId, packet["requestId"]!.GetValue<string>());
                Assert.Equal(43, packet["turnNumber"]!.GetValue<int>());
                Assert.True(packet["fullTurnResubmissionRequired"]!.GetValue<bool>());
                Assert.False(packet["metadataDiagnosticOnly"]!.GetValue<bool>());
                var injuryPacket = Assert.Single(packet["harnessRepairPackets"]!.AsArray());
                Assert.Equal("construct_wound", injuryPacket!["candidateKind"]!.GetValue<string>());
                Assert.Equal(original!.SnapshotToken, injuryPacket["snapshotToken"]!.GetValue<string>());
                var retainedHold = JsonNode.Parse(File.ReadAllText(_fs.ResolvePath(
                    WoundAcceptedTurnSnapshotContract.PendingResolutionPath)))!["guidedTreatmentRequest"];
                Assert.True(JsonNode.DeepEquals(guidedHold, retainedHold));
                foreach (var path in new[] { "input/turn_request.json", LiveTurnPreparationService.PendingTurnSnapshotManifestPath,
                    PendingTurnSnapshotAuthority.AuthorityPath, WoundHistoryState.HistoryPath, ResourceMaterializationContract.HistoryPath,
                    MortalWoundOccurrenceState.StatePath, WoundCarrierCatalog.PlayerPath,
                    ResourceMaterializationContract.StatePath, MortalWoundOpportunityReceiptState.StatePath })
                {
                    before!.TryGetValue(path, out var prior);
                    var physical = _fs.ResolvePath(path);
                    Assert.Equal(prior, File.Exists(physical) ? File.ReadAllBytes(physical) : null);
                }
                Assert.Equal(storyBefore, File.ReadAllBytes(_fs.ResolvePath(QteStoryPath)));
                var corrected = decision!.DeepClone().AsObject();
                corrected["proposal"]!["severity"] = "II";
                File.WriteAllText(_fs.ResolvePath(MortalWoundOpportunityAdapter.DecisionPath), corrected.ToJsonString());
                foreach (var pair in gmOutputs!) File.WriteAllBytes(_fs.ResolvePath(pair.Key), pair.Value!);
                File.WriteAllText(_fs.ResolvePath(readyPath), JsonSerializer.Serialize(new
                { sessionId = turn.SessionId, requestId = turn.RequestId, turnNumber = 43,
                    status = "success", updatedAtUtc = DateTime.UtcNow.ToString("O") }));
            }
            catch (Exception error) { repairFailure = error; input.Enqueue(Key(ConsoleKey.Escape)); }
        }
    }
}
