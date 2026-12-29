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
    public async Task GuidedGuaranteedTreatmentAndIndependentQteBothSettleOnce(bool repairFirst)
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
        TurnRequest? turn = null;
        PendingTurnSnapshotReadAuthority? original = null;
        MortalWoundTreatmentAttemptRequest? held = null;
        JsonObject? decision = null;
        Dictionary<string, byte[]?>? before = null;
        Dictionary<string, byte[]?>? gmOutputs = null;
        var codes = new List<string>();
        var repairs = 0;
        Exception? repairFailure = null;
        const string repairPath = "game_state/control/validation_repair_request.json";
        const string readyPath = "game_state/control/validation_repair_ready.json";
        var runtime = CreateGameEngineRuntime(_fs, input, settings =>
        {
            InertRealmSettings(settings); settings.GmBridgeAutoStart = false;
            settings.AutosaveIntervalTurns = 0;
        }, finalizationHooks: new GameEngineSessionFinalizationHooks
        {
            AtCheckpointAsync = async checkpoint =>
            {
                if (checkpoint != SessionFinalizationCheckpoint.TerminalWaitStarted || turn is not null) return;
                await using var lease = await _fs.AcquireCanonicalWriteLeaseAsync();
                turn = JsonSerializer.Deserialize<TurnRequest>(
                    Assert.IsType<string>(await _fs.ReadFileAsync(lease, LiveTurnPreparationService.TurnRequestPath)),
                    SharedJsonOptions.PrettyCamelCaseUnsafeRelaxed)!;
                Assert.NotNull(turn.MortalTreatment);
                Assert.Equal(43, turn.TurnNumber);
                original = MortalQteWoundOpportunityProjection.ReadSnapshot(_fs, lease);
                var offer = Assert.Single(MortalQteWoundOpportunityProjection.Project(original));
                Assert.Equal(occurrence.OpportunityRef, offer["opportunityRef"]!.GetValue<string>());
                Assert.Equal("II", offer["maximumSeverity"]!.GetValue<string>());
                var context = new SpiritualSelfTreatmentStageContext(turn.SessionId, turn.RequestId, turn.TurnNumber, turn.ProgressionControl!);
                var admission = await WoundApplicationService.ResolveMortalTreatmentInputAsync(_fs, lease, context, requireRetained: true);
                held = admission.Request;
                Assert.Equal("guaranteed", held.Mode);
                Assert.Equal("field_medic_01", held.Coordinates.ProviderId);
                admission.Owner.RequireOriginalGuidedTreatmentRequest(held);
                var proposal = CreateMortalComponentProposal();
                proposal["severity"] = repairFirst ? "III" : "II";
                decision = new JsonObject { ["opportunityRef"] = occurrence.OpportunityRef, ["decision"] = "materialize",
                    ["woundRef"] = "guided_joint_fresh_cut", ["proposal"] = proposal };
                before = await CaptureConfirmedClaimReadImagesAsync(_fs, lease);
                await ExplorerWoundSelfTreatmentTests.WriteMortalTreatmentJourneyResponseAsync(_fs, lease, turn, null,
                    decision, MortalComponentAcquisition);
                gmOutputs = new(StringComparer.Ordinal);
                foreach (var path in new[] { "game_state/npcs/npc_journals.json", "output/narrative_response.json",
                    "output/interface_updates.json", "output/debug_logs.json" })
                    gmOutputs[path] = Assert.IsType<byte[]>(await _fs.ReadFileBytesAsync(lease, path));
            }
        }, explorerConsole: console);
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
            Assert.True(repairFailure is null, repairFailure?.ToString());
            Assert.Equal(repairFirst ? 1 : 0, repairs);
            Assert.Equal(43, runtime.GameLoop.TurnNumber);

            await using var lease = await _fs.AcquireCanonicalWriteLeaseAsync();
            var receipt = MortalWoundOpportunityReceiptState.Parse(await _fs.ReadFileAsync(lease, MortalWoundOpportunityReceiptState.StatePath),
                MortalWoundOpportunityReceiptState.StatePath);
            Assert.True(receipt.IsValid, DescribeValidationIssues(receipt.Issues));
            var created = Assert.Single(receipt.State!.Receipts, row => row.OpportunityId == occurrence.OccurrenceId);
            Assert.Equal("materialize", created.Decision);
            Assert.Equal(turn!.RequestId, created.RequestId);
            Assert.NotEqual(held!.Coordinates.WoundId, created.WoundId);
            var currentOccurrences = MortalWoundOccurrenceState.Parse(await _fs.ReadFileAsync(lease, MortalWoundOccurrenceState.StatePath),
                MortalWoundOccurrenceState.StatePath);
            Assert.True(currentOccurrences.IsValid, DescribeValidationIssues(currentOccurrences.Issues));
            Assert.DoesNotContain(currentOccurrences.State!.Occurrences, row => row.OccurrenceId == occurrence.OccurrenceId);
            var history = WoundHistoryState.Parse(await _fs.ReadFileAsync(lease, WoundHistoryState.HistoryPath), WoundHistoryState.HistoryPath);
            Assert.True(history.IsValid, DescribeValidationIssues(history.Issues));
            Assert.Equal(historyBefore.State!.Transitions.Select(row => row.TransitionId),
                history.State!.Transitions.Take(historyBefore.State.Transitions.Count).Select(row => row.TransitionId));
            var newRows = history.State.Transitions.Where(row => row.Turn == 43).ToArray();
            Assert.Single(newRows, row => row.Kind == "create" && row.WoundId == created.WoundId);
            var treatment = Assert.IsType<MortalWoundTreatmentPersistedResult>(Assert.Single(newRows,
                row => row.Kind == "treat" && row.WoundId == held.Coordinates.WoundId).TransitionResult);
            Assert.True(treatment.HasGuidedPublicationWitness);
            Assert.Equal(held.RequestFingerprint, treatment.Request.RequestFingerprint);
            var definitions = ResourceDefinitionCatalog.ParseCanonical(await _fs.ReadFileAsync(lease, ResourceMaterializationContract.DefinitionsPath), false);
            Assert.True(definitions.IsValid, DescribeValidationIssues(definitions.Issues));
            var resourceHistory = ResourceHistoryState.ParseCanonical(await _fs.ReadFileAsync(lease, ResourceMaterializationContract.HistoryPath), definitions.Catalog!, false);
            Assert.True(resourceHistory.IsValid, DescribeValidationIssues(resourceHistory.Issues));
            var spend = Assert.Single(resourceHistory.History!.Transitions, row => row.Turn == 43 &&
                row.Coordinate.ResourceKey == "energy" && row.Operation == ResourceTransitionOperation.Spend);
            Assert.Equal(2m, spend.AppliedAmount);
            var story = Assert.IsType<byte[]>(await _fs.ReadFileBytesAsync(lease, QteStoryPath));
            Assert.True(story.AsSpan().StartsWith(storyBefore));
            Assert.Single(CanonicalJsonUtf8.DecodeOneOptionalBom(story[storyBefore.Length..]).Split('\n', StringSplitOptions.RemoveEmptyEntries));
            Assert.Null(await _fs.ReadFileBytesAsync(lease, AcceptedMechanicsPlan.WoundCommandPath));
            Assert.Null(await _fs.ReadFileBytesAsync(lease, WoundAcceptedTurnSnapshotContract.PendingResolutionPath));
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
                Assert.Equal(turn.RequestId, packet["requestId"]!.GetValue<string>());
                Assert.Single(packet["harnessRepairPackets"]!.AsArray());
                foreach (var path in new[] { "input/turn_request.json", LiveTurnPreparationService.PendingTurnSnapshotManifestPath,
                    PendingTurnSnapshotAuthority.AuthorityPath, WoundHistoryState.HistoryPath, ResourceMaterializationContract.HistoryPath,
                    MortalWoundOccurrenceState.StatePath })
                    Assert.Equal(before![path], File.ReadAllBytes(_fs.ResolvePath(path)));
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
