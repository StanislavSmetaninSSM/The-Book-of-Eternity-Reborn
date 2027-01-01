using System.Text.Json;
using System.Text.Json.Nodes;
using BookOfEternityClient.Configuration;
using BookOfEternityClient.CommandProtocol;
using BookOfEternityClient.WebUi;
using BookOfEternityClient.UI;
using BookOfEternityClient.Core;
using BookOfEternityClient.Models;
using BookOfEternityClient.Services;
using BookOfEternityClient.Services.GmRuntime;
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
    public Task GuidedFirstSelectedReviewerRefusalColdContinueReevaluatesOriginal() =>
        RunGuidedJointTreatmentAsync(repairFirst: false, cutAfterFirstGraph: false,
            selectedReviewer: true, coldReviewAfterRefusal: true);

    [Fact]
    public Task GuidedFirstSelectedReviewerRefusalFreshMenuCanCancelOriginal() =>
        RunGuidedJointTreatmentAsync(repairFirst: false, cutAfterFirstGraph: false,
            selectedReviewer: true, coldCancelAfterRefusal: true);

    [Fact]
    public Task BrowserGuidedJointSelectedReviewerRefusalRetainsExactTerminalOriginal() =>
        RunGuidedJointTreatmentAsync(repairFirst: false, cutAfterFirstGraph: false,
            selectedReviewer: true, browserJointReview: false);

    [Fact]
    public async Task BrowserGuidedJointSelectedReviewerPassSettlesExactOriginal()
    {
        // Positive browser completion is long enough that the fixture must
        // retain the production-eligible source DATA policy. Arbitrary read
        // forwarding intentionally disables reuse even without a callback.
        var timings = new OperationTimingAccumulator();
        using var fixture = new GameEngineTurnLifecycleTests(_directGachaOutput, null,
            readObservers: LifecycleFixtureReadObservers.CreateForSealedSourceObservation(),
            passiveOperationTimings: timings);
        Assert.False(fixture.DiagnosticReadObservers.ForwardingEnabled);
        Assert.True(fixture.DiagnosticFiles.CanReuseCurrentSourceData);
        using var window = timings.StartWindow();
        using var stop = new CancellationTokenSource();
        // Optional external test evidence survives a runner deadline. The
        // sampler never calls a game reader, takes a game lock, or owns DATA.
        var profilePath = Environment.GetEnvironmentVariable("BOE_TEST_BROWSER_JOINT_PROFILE_PATH");
        async Task SampleAsync(string path)
        {
            await using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            await using var writer = new StreamWriter(stream) { AutoFlush = true };
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
            try
            {
                do { await writer.WriteLineAsync(JsonSerializer.Serialize(window.Capture())); }
                while (await timer.WaitForNextTickAsync(stop.Token));
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            await writer.WriteLineAsync(JsonSerializer.Serialize(window.Capture()));
        }
        // A companion sparse event stream records actual checkpoint/error
        // observations before the outer session-close await can stall. It is
        // independent of the timed aggregate and never reads the game root.
        using var events = string.IsNullOrWhiteSpace(profilePath) ? null : new StreamWriter(
            new FileStream(profilePath + ".events.jsonl", FileMode.CreateNew, FileAccess.Write, FileShare.Read)) { AutoFlush = true };
        void Report(string message)
        {
            if (events is null) return;
            try { lock (events) events.WriteLine(JsonSerializer.Serialize(new { Utc = DateTime.UtcNow, Message = message })); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            { /* Diagnostic transport is not game authority. */ }
        }
        var sample = string.IsNullOrWhiteSpace(profilePath) ? Task.CompletedTask : SampleAsync(profilePath);
        try
        {
            await fixture.RunGuidedJointTreatmentAsync(repairFirst: false, cutAfterFirstGraph: false,
                selectedReviewer: true, browserJointReview: true, browserProfileEvent: events is null ? null : Report);
        }
        finally
        {
            window.Dispose();
            stop.Cancel();
            await sample;
            var observed = window.Capture();
            _directGachaOutput?.WriteLine("BROWSER_GUIDED_JOINT_PROFILE " + JsonSerializer.Serialize(observed));
        }
    }

    [Fact]
    public Task GuidedSelectedCancellationPreservesFreshDaemonOwner() =>
        RunGuidedJointTreatmentAsync(repairFirst: false, cutAfterFirstGraph: false,
            selectedReviewer: true, coldCancelAfterRefusal: true, cancelDaemonOwner: true);

    [Fact]
    public Task GuidedSelectedCancellationRetriesExactOriginalAfterKnownFailures() =>
        RunGuidedJointTreatmentAsync(repairFirst: false, cutAfterFirstGraph: false,
            selectedReviewer: true, coldCancelAfterRefusal: true, cancelRetryFaults: true);

    [Fact]
    public Task GuidedSelectedCancellationRefusesChangedOriginalHistory() =>
        RunGuidedJointTreatmentAsync(repairFirst: false, cutAfterFirstGraph: false,
            selectedReviewer: true, coldCancelAfterRefusal: true, cancelHistoryRefusal: true);

    [Fact]
    public async Task RetainedGuidedJointInspectionRefusesMissingAndForeignOwnersBeforePreparation()
    {
        var validator = new ValidationService(_fs,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<ValidationService>.Instance);
        const string foreign = "{\"foreignCheckpoint\":true}";
        var inspectorCalls = 0;
        Task<GameEngine.MortalJointRepairRawAdmission> RefuseUnexpectedInspector(FileSystemManager.CanonicalWriteLease current)
        {
            inspectorCalls++;
            throw new InvalidOperationException("A foreign owner must be refused before the inspector.");
        }

        await using (var missingCaptureLease = await _fs.AcquireCanonicalWriteLeaseAsync())
        {
            var missingCapture = await validator.ValidateAcceptedTurnRawResourceMaterializationAsync(missingCaptureLease,
                inspectMortalJointRepair: RefuseUnexpectedInspector, inspectRetainedGuidedJointOnly: true);
            Assert.Contains(missingCapture, issue => issue.Code == "mortal_guided_joint_retained_concurrent_owner" &&
                issue.Actual == "actual retained guided joint capture is missing");
        }
        await _fs.WriteFileAtomicAsync(SpiritualWoundCaptureCheckpointState.StatePath, foreign);
        await using var lease = await _fs.AcquireCanonicalWriteLeaseAsync();
        var bytes = await _fs.ReadFileBytesAsync(lease, SpiritualWoundCaptureCheckpointState.StatePath);
        Assert.NotNull(bytes);

        await Assert.ThrowsAsync<InvalidOperationException>(() => validator.ValidateAcceptedTurnRawResourceMaterializationAsync(
            lease, inspectRetainedGuidedJointOnly: true));
        await Assert.ThrowsAsync<InvalidOperationException>(() => validator.ValidateAcceptedTurnRawResourceMaterializationAsync(
            lease, inspectMortalJointRepair: RefuseUnexpectedInspector, inspectRetainedGuidedJointOnly: true,
            prepareMortalGuidedTreatment: (_, _) => throw new InvalidOperationException("No initial preparation on retained inspection.")));

        var issues = await validator.ValidateAcceptedTurnRawResourceMaterializationAsync(lease,
            inspectMortalJointRepair: RefuseUnexpectedInspector, inspectRetainedGuidedJointOnly: true);
        Assert.Contains(issues, issue => issue.Code == "mortal_guided_joint_retained_concurrent_owner");
        Assert.Equal(0, inspectorCalls);
        Assert.Equal(bytes, await _fs.ReadFileBytesAsync(lease, SpiritualWoundCaptureCheckpointState.StatePath));
        Assert.False(AcceptedMechanicsPlanAuthority.HasValidated(_fs, lease));
        Assert.False(EffectAcceptedTurnPlanAuthority.TryPeekValidated(_fs, lease, out _));
    }

    [Fact]
    public async Task GuidedFirstSelectedReviewerCommonColdCompletionProfile()
    {
        // The original profile at 150346e8 installed arbitrary read forwarders.
        // They deliberately disable source DATA reuse, even with no attached
        // delegate. Use the existing sealed positive policy for the comparable
        // production-eligible journey; no functional read callback is allowed.
        var timings = new OperationTimingAccumulator();
        using var fixture = new GameEngineTurnLifecycleTests(_directGachaOutput, null,
            readObservers: LifecycleFixtureReadObservers.CreateForSealedSourceObservation(),
            passiveOperationTimings: timings);
        Assert.False(fixture.DiagnosticReadObservers.ForwardingEnabled);
        Assert.True(fixture.DiagnosticFiles.CanReuseCurrentSourceData);
        using var window = timings.StartWindow();
        try
        {
            await fixture.RunGuidedJointTreatmentAsync(repairFirst: false, cutAfterFirstGraph: false,
                selectedReviewer: true, pauseCommonForCold: true);
        }
        finally
        {
            window.Dispose();
            var observed = window.Capture();
            var payload = JsonSerializer.Serialize(observed);
            _directGachaOutput?.WriteLine("GUIDED_JOINT_SEALED_COMMON_PROFILE " + payload);
            Console.WriteLine("GUIDED_JOINT_SEALED_COMMON_PROFILE " + payload);
        }
        var snapshot = window.Capture();
        Assert.True(snapshot.Complete);
        foreach (var name in new[] { "GameEngine.CreateJointRepairCommonPlanAsync",
            "GameEngine.PrevalidateJointRepairPublicationTransactionAsync", "JointResources.RecomputeQteAsync",
            "JointCommonAuthority.ValidateCurrentAsync" })
        {
            var row = Assert.Single(snapshot.Rows, row => row.Name == name);
            Assert.True(row.Started > 0);
            Assert.Equal(row.Started, row.Completed);
        }
    }

    private async Task AssertGuidedColdContinueAfterRefusalAsync(Dictionary<string, byte[]?> images,
        string session, string request, string token, byte[] storyBefore)
    {
        // No call to the old runtime, no replacement of the pending source and no setting change.
        var files = new FileSystemManager(_rootPath, Microsoft.Extensions.Logging.Abstractions.NullLogger<FileSystemManager>.Instance,
            PhysicalLoadTransactionOperations.Instance);
        var logger = new SpiritualLifecycleTestLogger();
        var freshReviews = 0;
        var freshSettled = 0;
        var entered = false;
        var fresh = CreateGameEngineRuntime(files, new QueuedConsoleInputSource([]), settings =>
        {
            InertRealmSettings(settings); settings.GmBridgeAutoStart = false; settings.AutosaveIntervalTurns = 0;
            settings.MortalIndependentReviewerEnabled = true;
        }, logger: logger, finalizationHooks: new GameEngineSessionFinalizationHooks
        {
            AtCheckpointAsync = checkpoint =>
            {
                if (checkpoint == SessionFinalizationCheckpoint.LateTerminalAndIdleOperationBound) entered = true;
                if (checkpoint == SessionFinalizationCheckpoint.MortalJointCommonReadbackSettledBeforeProgression) freshSettled++;
                return Task.CompletedTask;
            },
            ReviewOrdinaryLivingWorldAuditAsync = async packet =>
            {
                freshReviews++;
                Assert.Equal(0, freshSettled);
                var identity = JsonNode.Parse(packet.InputJson)!.AsObject();
                Assert.Equal(session, identity["session"]!.GetValue<string>());
                Assert.Equal(request, identity["request"]!.GetValue<string>());
                Assert.Equal(43, identity["turn"]!.GetValue<int>());
                Assert.Contains(packet.Documents, doc => doc.Id == "joint.presence");
                await using var reviewLease = await files.AcquireCanonicalWriteLeaseAsync();
                var read = MortalQteWoundOpportunityProjection.ReadSnapshot(files, reviewLease);
                Assert.Equal(token, read.SnapshotToken);
                Assert.Equal(storyBefore, await files.ReadFileBytesAsync(reviewLease, QteStoryPath));
                return new MortalTurnAuditResult(MortalTurnAuditVerdict.Uncertain, packet.Digest, [], string.Empty);
            }
        });
        await using var audio = fresh.AudioService;
        Assert.True(StateManager.PrepareLocalLoadSettings(await files.ReadFileBytesAsync("config.json")).MortalIndependentReviewerEnabled);
        // A fresh runtime object in this process shares the root registry. Record
        // the old closed preview's generic cache state without taking or clearing it.
        await using (var cacheObservation = await files.AcquireCanonicalWriteLeaseAsync())
        {
            WritePhysicalInjuryDiagnostic("guided_first_refused_before_cold_continue_cache", new
            {
                Common = AcceptedMechanicsPlanAuthority.HasValidated(files, cacheObservation),
                Effect = EffectAcceptedTurnPlanAuthority.TryPeekValidated(files, cacheObservation, out _),
                Diagnosis = AcceptedTurnAuthorityRegistry.HasMortalDiagnosisOuterRollbackCheckpoint(files, cacheObservation),
                SpiritualCapture = await files.ReadFileBytesAsync(cacheObservation, SpiritualWoundCaptureCheckpointState.StatePath) is not null,
                SpiritualPending = await files.ReadFileBytesAsync(cacheObservation, SpiritualWoundDecisionPendingState.StatePath) is not null
            });
        }
        var previousConsole = Spectre.Console.AnsiConsole.Console;
        using var console = new LoadMenuAnsiConsole(_ => throw new InvalidOperationException("Held Continue unexpectedly requested gameplay/menu input."));
        Spectre.Console.AnsiConsole.Console = console;
        try
        {
            await InvokePrivateTaskAsync(fresh.Engine, "ContinueCurrentSessionFlow");
            WritePhysicalInjuryDiagnostic("guided_first_refused_actual_cold_continue", new
            { entered, freshReviews, freshSettled, fresh.GameLoop.SessionId, fresh.GameLoop.TurnNumber, EngineDiagnostics = logger.Describe(), ConsoleReads = console.Reads });
        }
        finally { Spectre.Console.AnsiConsole.Console = previousConsole; }
        Assert.True(entered, logger.Describe());
        Assert.Equal(session, fresh.GameLoop.SessionId);
        Assert.Equal(42, fresh.GameLoop.TurnNumber);
        Assert.True(freshReviews == 1, "Expected new reviewer on actual held Continue. " + logger.Describe());
        Assert.Equal(0, freshSettled);
        Assert.Equal(0, console.Reads);
        Assert.False(GetPrivateFieldValue<bool>(fresh.Engine, "_inGame"));
        await using var lease = await files.AcquireCanonicalWriteLeaseAsync();
        foreach (var path in new[] { QteStoryPath, LiveTurnPreparationService.TurnRequestPath,
                     LiveTurnPreparationService.PendingTurnSnapshotManifestPath, PendingTurnSnapshotAuthority.AuthorityPath,
                     WoundAcceptedTurnSnapshotContract.PendingResolutionPath, MortalJointInterfacePublication.InterfacePath,
                     ResourceMaterializationContract.StatePath, WoundCarrierCatalog.PlayerPath, WoundHistoryState.HistoryPath })
        {
            images.TryGetValue(path, out var before);
            Assert.Equal(before, await files.ReadFileBytesAsync(lease, path));
        }
    }

    private async Task AssertGuidedFreshMenuCancellationAsync(byte[] storyBefore, bool cancelRetryFaults, bool cancelHistoryRefusal, byte[]? freshDaemonStatus = null)
    {
        var files = new FileSystemManager(_rootPath,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<FileSystemManager>.Instance,
            PhysicalLoadTransactionOperations.Instance);
        var input = new QueuedConsoleInputSource([]);
        var explorer = new TestExplorerConsole();
        var logger = new SpiritualLifecycleTestLogger();
        var freshReviews = 0;
        var freshSettled = 0;
        var terminalWaits = 0;
        var beforePublicationFaults = 0;
        var afterCommitFaults = 0;
        var cancellationPrepares = 0;
        string? cancelledRequest = null;
        TurnRequest? successor = null;
        MortalWoundTreatmentAttemptRequest? successorHold = null;
        string? successorOpportunity = null;
        string? successorOccurrenceId = null;
        var fresh = CreateGameEngineRuntime(files, input, settings =>
        {
            InertRealmSettings(settings); settings.GmBridgeAutoStart = false; settings.AutosaveIntervalTurns = 0;
            settings.MortalIndependentReviewerEnabled = true;
        }, logger: logger, finalizationHooks: new GameEngineSessionFinalizationHooks
        {
            AtCheckpointAsync = async checkpoint =>
            {
                if (checkpoint == SessionFinalizationCheckpoint.MortalJointCommonReadbackSettledBeforeProgression) freshSettled++;
                if (checkpoint == SessionFinalizationCheckpoint.MortalJointPlayerCancellationPreparedBeforePublication)
                    cancellationPrepares++;
                if (cancelRetryFaults && checkpoint == SessionFinalizationCheckpoint.MortalJointPlayerCancellationPreparedBeforePublication && beforePublicationFaults == 0)
                {
                    beforePublicationFaults++;
                    throw new InvalidOperationException("test cancellation prepared, publication not attempted");
                }
                if (cancelRetryFaults && checkpoint == SessionFinalizationCheckpoint.MortalJointPlayerCancellationCommittedBeforeReadback && afterCommitFaults == 0)
                {
                    afterCommitFaults++;
                    throw new InvalidOperationException("test cancellation known committed before claim release");
                }
                if (checkpoint != SessionFinalizationCheckpoint.TerminalWaitStarted) return;
                terminalWaits++;
                Assert.Equal(1, terminalWaits);
                await using var lease = await files.AcquireCanonicalWriteLeaseAsync();
                successor = JsonSerializer.Deserialize<TurnRequest>(
                    Assert.IsType<string>(await files.ReadFileAsync(lease, LiveTurnPreparationService.TurnRequestPath)),
                    SharedJsonOptions.PrettyCamelCaseUnsafeRelaxed)!;
                Assert.Equal(43, successor.TurnNumber);
                Assert.NotEqual(cancelledRequest, successor.RequestId);
                Assert.NotNull(successor.MortalTreatment);
                Assert.Contains("QTE SUMMARY FROM PREVIOUS LOCAL SCENE:", successor.SystemReminder);
                var source = MortalQteWoundOpportunityProjection.ReadSnapshot(files, lease);
                var offer = Assert.Single(MortalQteWoundOpportunityProjection.Project(source));
                successorOpportunity = offer["opportunityRef"]!.GetValue<string>();
                // The public offer ref is not the persisted occurrence ID.
                // Bind the receipt oracle to the actual signed occurrence
                // corresponding to that offer, rather than guessing its id.
                var occurrence = MortalWoundOccurrenceState.Parse(
                    MortalQteWoundOpportunityProjection.ReadObservedRoot(source, MortalWoundOccurrenceState.StatePath),
                    MortalWoundOccurrenceState.StatePath);
                Assert.True(occurrence.IsValid, DescribeValidationIssues(occurrence.Issues));
                successorOccurrenceId = Assert.Single(occurrence.State!.Occurrences,
                    row => row.OpportunityRef == successorOpportunity).OccurrenceId;
                var context = new SpiritualSelfTreatmentStageContext(successor.SessionId, successor.RequestId,
                    successor.TurnNumber, successor.ProgressionControl!);
                var admission = await WoundApplicationService.ResolveMortalTreatmentInputAsync(files, lease, context, requireRetained: true);
                successorHold = admission.Request;
                Assert.Equal("guaranteed", successorHold.Mode);
                Assert.Equal("field_medic_01", successorHold.Coordinates.ProviderId);
                admission.Owner.RequireOriginalGuidedTreatmentRequest(successorHold);
                var proposal = CreateMortalComponentProposal();
                proposal["severity"] = "II";
                var decision = new JsonObject { ["opportunityRef"] = successorOpportunity, ["decision"] = "materialize",
                    ["woundRef"] = "guided_joint_successor_cut", ["proposal"] = proposal };
                await ExplorerWoundSelfTreatmentTests.WriteMortalTreatmentJourneyResponseAsync(files, lease, successor, null,
                    decision, MortalComponentAcquisition);
            },
            ReviewOrdinaryLivingWorldAuditAsync = packet =>
            {
                freshReviews++;
                Assert.NotNull(successor);
                Assert.Equal(43, JsonNode.Parse(packet.InputJson)!["turn"]!.GetValue<int>());
                Assert.Equal(0, freshSettled);
                return Task.FromResult(new MortalTurnAuditResult(MortalTurnAuditVerdict.Pass, packet.Digest, [], string.Empty));
            }
        }, explorerConsole: explorer);
        await using var audio = fresh.AudioService;
        var baseline = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        string[] retired;
        byte[] generation;
        await using (var before = await files.AcquireCanonicalWriteLeaseAsync())
        {
            var manifest = JsonNode.Parse(Assert.IsType<string>(await files.ReadFileAsync(before,
                LiveTurnPreparationService.PendingTurnSnapshotManifestPath)))!.AsObject();
            Assert.Equal(43, manifest["turnNumber"]!.GetValue<int>());
            cancelledRequest = manifest["requestId"]!.GetValue<string>();
            Assert.False(string.IsNullOrWhiteSpace(cancelledRequest));
            foreach (var (path, backup) in manifest["rollbackBackups"]!.AsObject())
                baseline.Add(path, Assert.IsType<byte[]>(await files.ReadFileBytesAsync(before, backup!.GetValue<string>())));
            Assert.NotEmpty(baseline);
            Assert.True(baseline.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(
                manifest["rollbackBaselineFiles"]!.AsArray().Select(item => item!.GetValue<string>())));
            retired = manifest["files"]!.AsObject().Select(pair => pair.Value!.GetValue<string>())
                .Concat(manifest["rollbackBackups"]!.AsObject().Select(pair => pair.Value!.GetValue<string>()))
                .Concat(new[] { LiveTurnPreparationService.PendingTurnSnapshotManifestPath, PendingTurnSnapshotAuthority.AuthorityPath,
                    LiveTurnPreparationService.TurnRequestPath, "ready/turn_complete.json",
                    WoundAcceptedTurnSnapshotContract.PendingResolutionPath, AcceptedMechanicsPlan.WoundCommandPath,
                    MortalWoundOpportunityAdapter.DecisionPath }).Distinct(StringComparer.Ordinal).ToArray();
            Assert.Equal(storyBefore, await files.ReadFileBytesAsync(before, QteStoryPath));
            generation = File.ReadAllBytes(files.SessionGenerationPath);
        }
        var previousConsole = Spectre.Console.AnsiConsole.Console;
        using var console = new LoadMenuAnsiConsole(_ => throw new InvalidOperationException("Cancellation unexpectedly requested another input."));
        Spectre.Console.AnsiConsole.Console = console;
        try
        {
            var menu = Assert.IsAssignableFrom<System.Collections.IEnumerable>(
                await InvokePrivateTaskResultAsync(fresh.Engine, "BuildMainMenuOptionsAsync"));
            var keys = menu.Cast<object>().Select(option => (string)option.GetType().GetProperty("Key")!.GetValue(option)!).ToArray();
            // Causal RED: retained owner is lawful and the existing Continue is
            // available, but there is no player cancellation in the real menu.
            Assert.Contains("continue_game", keys);
            var cancelIndex = Array.IndexOf(keys, "cancel_held_mortal_turn");
            Assert.True(cancelIndex >= 0, "An unaccepted selected guided joint must expose explicit cancellation.");
            async Task SelectCancellationAsync()
            {
                for (var i = 0; i < cancelIndex; i++) input.Enqueue(Key(ConsoleKey.DownArrow));
                input.Enqueue(Key(ConsoleKey.Enter));
                SetPrivateField(fresh.Engine, "_isRunning", true);
                await InvokePrivateTaskAsync(fresh.Engine, "ShowMainMenu");
            }
            if (cancelHistoryRefusal)
            {
                // The original before-image of story is signed as client-owned
                // history, not part of the mutable world rollback inventory.
                // Only changing the last-turn number is not a sufficient oracle.
                async Task RefuseChangedHistoryAsync(byte[] changed)
                {
                    await files.WriteFileAtomicBytesAsync(QteStoryPath, changed);
                    Dictionary<string, byte[]?> heldBefore;
                    await using (var heldLease = await files.AcquireCanonicalWriteLeaseAsync())
                        heldBefore = await CaptureConfirmedClaimReadImagesAsync(files, heldLease);
                    var current = Assert.IsAssignableFrom<System.Collections.IEnumerable>(
                        await InvokePrivateTaskResultAsync(fresh.Engine, "BuildMainMenuOptionsAsync"));
                    var currentKeys = current.Cast<object>().Select(option => (string)option.GetType().GetProperty("Key")!.GetValue(option)!).ToArray();
                    Assert.Equal(cancelIndex, Array.IndexOf(currentKeys, "cancel_held_mortal_turn"));
                    await SelectCancellationAsync();
                    Assert.True(cancellationPrepares == 0,
                        "Changed original story must refuse before cancellation release preparation. " + logger.Describe());
                    Assert.Equal(0, freshReviews);
                    Assert.Equal(0, freshSettled);
                    Assert.Equal(0, terminalWaits);
                    await using (var heldLease = await files.AcquireCanonicalWriteLeaseAsync())
                        await AssertConfirmedClaimReadImagesAsync(files, heldLease, heldBefore);
                    await files.WriteFileAtomicBytesAsync(QteStoryPath, storyBefore);
                }

                var malformed = storyBefore.Concat(System.Text.Encoding.UTF8.GetBytes("{\"turn\":43\n")).ToArray();
                await RefuseChangedHistoryAsync(malformed);
                var prior = JsonNode.Parse(Assert.Single(CanonicalJsonUtf8.DecodeOneOptionalBom(storyBefore)
                    .Split('\n', StringSplitOptions.RemoveEmptyEntries)))!.AsObject();
                Assert.Equal(42, prior["turn"]!.GetValue<int>());
                prior["player"] = prior["player"]!.GetValue<string>() + " test changed prior action";
                var changed = System.Text.Encoding.UTF8.GetBytes(prior.ToJsonString() + "\n");
                if (storyBefore.AsSpan().StartsWith(System.Text.Encoding.UTF8.GetPreamble()))
                    changed = System.Text.Encoding.UTF8.GetPreamble().Concat(changed).ToArray();
                await RefuseChangedHistoryAsync(changed);
                return;
            }
            if (cancelRetryFaults)
            {
                Dictionary<string, byte[]?> heldBefore;
                await using (var heldLease = await files.AcquireCanonicalWriteLeaseAsync())
                    heldBefore = await CaptureConfirmedClaimReadImagesAsync(files, heldLease);
                await SelectCancellationAsync();
                Assert.Equal(1, beforePublicationFaults);
                Assert.Equal(0, afterCommitFaults);
                Assert.Equal(0, freshReviews);
                Assert.Equal(0, freshSettled);
                Assert.Equal(0, terminalWaits);
                await using (var heldLease = await files.AcquireCanonicalWriteLeaseAsync())
                    await AssertConfirmedClaimReadImagesAsync(files, heldLease, heldBefore);
                await SelectCancellationAsync();
                Assert.True(afterCommitFaults == 1,
                    "Retry after an unattempted prepared release must reach the same actual commit, without stale open token. " + logger.Describe());
                Assert.Equal(0, freshReviews);
                Assert.Equal(0, freshSettled);
                Assert.Equal(0, terminalWaits);
                await using (var heldLease = await files.AcquireCanonicalWriteLeaseAsync())
                    await AssertConfirmedClaimReadImagesAsync(files, heldLease, heldBefore);
            }
            // The third actual user selection after the two known refusals
            // must finish cancellation, not replay either abandoned token.
            await SelectCancellationAsync();
            Assert.Equal(0, freshReviews);
            Assert.Equal(0, freshSettled);
            Assert.Equal(0, terminalWaits);
            Assert.False(GetPrivateFieldValue<bool>(fresh.Engine, "_inGame"));
            Assert.Equal(0, console.Reads);

            await using (var after = await files.AcquireCanonicalWriteLeaseAsync())
            {
                var inventory = GameEngine.EnumerateOriginalBrowserRollbackTrackedFiles(files.EnumerateFiles(after, "*").ToArray())
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                // The old signed UI lease is technical custody rather than
                // world state; its exact retirement is what makes the new
                // current console usable without waiting for the old timeout.
                Assert.True(baseline.ContainsKey(LocalUiSessionLockService.LockPath));
                Assert.Null(await files.ReadFileBytesAsync(after, LocalUiSessionLockService.LockPath));
                Assert.True(inventory.Where(path => freshDaemonStatus is null || path != FileSystemManager.DaemonStatusRelativePath)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(baseline.Keys.Where(path =>
                    path != LocalUiSessionLockService.LockPath && (freshDaemonStatus is null || path != FileSystemManager.DaemonStatusRelativePath))));
                foreach (var (path, value) in baseline.Where(pair => pair.Key != LocalUiSessionLockService.LockPath &&
                             (freshDaemonStatus is null || pair.Key != FileSystemManager.DaemonStatusRelativePath)))
                    Assert.Equal(value, await files.ReadFileBytesAsync(after, path));
                foreach (var path in retired)
                    Assert.Null(await files.ReadFileBytesAsync(after, path));
                Assert.Equal(storyBefore, await files.ReadFileBytesAsync(after, QteStoryPath));
                Assert.Equal(generation, File.ReadAllBytes(files.SessionGenerationPath));
                if (freshDaemonStatus is not null)
                {
                    // Causal native RED: every ordinary before-image and all
                    // retired members are already checked. The current daemon
                    // status is owned by a different live guard, not world DATA.
                    Assert.Equal(freshDaemonStatus, await files.ReadFileBytesAsync(after, FileSystemManager.DaemonStatusRelativePath));
                    var guard = LinuxDaemonInstanceGuard.ObserveLoadGuard(files.BasePath);
                    LinuxDaemonInstanceGuard.ValidateLocalLoadPair(files.GameSessionPath, guard, TrustedLocalFileImage.FromBytes(freshDaemonStatus));
                }
            }
            var next = Assert.IsAssignableFrom<System.Collections.IEnumerable>(
                await InvokePrivateTaskResultAsync(fresh.Engine, "BuildMainMenuOptionsAsync"));
            var nextKeys = next.Cast<object>().Select(option => (string)option.GetType().GetProperty("Key")!.GetValue(option)!).ToArray();
            Assert.Contains("continue_game", nextKeys);
            Assert.DoesNotContain("cancel_held_mortal_turn", nextKeys);
            if (cancelRetryFaults || freshDaemonStatus is not null) return;

            // The same in-process root registry must admit a fresh guided
            // request after cancellation; a restarted process would hide
            // a stale in-memory held owner. Exercise the genuine treatment
            // menu/Explorer handoff and real turn pipeline again.
            Assert.Equal(42, fresh.GameLoop.TurnNumber);
            var historyBefore = ReadCurrentTreatmentHistory(files);
            Assert.True(historyBefore.IsValid, DescribeValidationIssues(historyBefore.Issues));
            var opened = await WoundApplicationService.OpenAsync(files, "/лечить", treatment: true);
            var treatmentMenu = Assert.IsType<WoundCommandState>(opened.WoundCommandState);
            var available = treatmentMenu.Targets.Where(target => target.Available).ToArray();
            var selected = treatmentMenu.IsTargetSelection
                ? treatmentMenu.ForTarget(Assert.Single(available, target => target.Owner.OwnerKind == "player"))
                : treatmentMenu;
            var choices = selected.Choices.Where(candidate => candidate.Available).ToArray();
            var choice = Assert.Single(choices, candidate => candidate.Selection.MortalTreatment?.Mode == "guaranteed" &&
                candidate.Selection.MortalTreatment.Provider.OwnerId == "field_medic_01");
            var selections = new List<string>();
            if (treatmentMenu.IsTargetSelection)
            {
                var self = Assert.Single(available, target => target.Owner.OwnerKind == "player");
                selections.Add((Array.IndexOf(available, self) + 1) + ". " + self.Label);
            }
            selections.Add((Array.IndexOf(choices, choice) + 1) + ". " + choice.Name + " — " + choice.Severity);
            explorer.QueueAnySelection(selections.ToArray());
            explorer.QueueAnyConfirmResponse(true);
            var uiLock = await new LocalUiSessionLockService(files).InspectAsync();
            var action = await fresh.Explorer.TryProcessCommand("/лечить");
            Assert.True(action == WoundApplicationService.MortalTreatmentActionText,
                $"Successor command refusal: {string.Join(" | ", explorer.MarkupLines)}; " +
                $"selection prompts={explorer.SelectionTitles.Count}; confirmations={explorer.ConfirmPrompts.Count}; " +
                $"baseline lock={baseline.ContainsKey(LocalUiSessionLockService.LockPath)}; " +
                $"current UI lock kind={uiLock?.OwnerKind}; readable={uiLock?.IsReadable}; stale={uiLock?.IsStale}; " +
                $"same owner={uiLock?.OwnerId == GetPrivateFieldValue<LocalUiSessionLockOwner>(fresh.Explorer, "_localUiSessionLockOwner").OwnerId}; " +
                $"fresh lease exists={GetPrivateFieldValue<LocalUiSessionLockLease?>(fresh.Explorer, "_localUiSessionLockLease") is not null}; " +
                logger.Describe());
            Assert.Single(explorer.ConfirmPrompts);
            await fresh.Engine.ProcessPlayerTurn(action);
            Assert.NotNull(successor);
            Assert.NotNull(successorHold);
            Assert.Equal(1, terminalWaits);
            Assert.Equal(1, freshReviews);
            Assert.Equal(1, freshSettled);
            Assert.True(fresh.GameLoop.TurnNumber == 43, "Fresh guided successor did not settle. " + logger.Describe());

            await using var successorLease = await files.AcquireCanonicalWriteLeaseAsync();
            var receipt = MortalWoundOpportunityReceiptState.Parse(await files.ReadFileAsync(successorLease,
                MortalWoundOpportunityReceiptState.StatePath), MortalWoundOpportunityReceiptState.StatePath);
            Assert.True(receipt.IsValid, DescribeValidationIssues(receipt.Issues));
            Assert.False(string.IsNullOrWhiteSpace(successorOccurrenceId));
            var created = Assert.Single(receipt.State!.Receipts, row => row.OpportunityId == successorOccurrenceId);
            Assert.Equal(successor!.RequestId, created.RequestId);
            Assert.Equal(42, created.SourceTurn);
            Assert.Equal(43, created.Turn);
            var history = WoundHistoryState.Parse(await files.ReadFileAsync(successorLease, WoundHistoryState.HistoryPath), WoundHistoryState.HistoryPath);
            Assert.True(history.IsValid, DescribeValidationIssues(history.Issues));
            var newRows = history.State!.Transitions.Skip(historyBefore.State!.Transitions.Count).ToArray();
            Assert.Equal(2, newRows.Length);
            Assert.All(newRows, row => Assert.Equal(43, row.Turn));
            Assert.Single(newRows, row => row.Kind == "create" && row.WoundId == created.WoundId);
            var treatment = Assert.IsType<MortalWoundTreatmentPersistedResult>(Assert.Single(newRows,
                row => row.Kind == "treat" && row.WoundId == successorHold!.Coordinates.WoundId).TransitionResult);
            Assert.True(treatment.HasGuidedPublicationWitness);
            Assert.Equal(successorHold!.RequestFingerprint, treatment.Request.RequestFingerprint);
            var definitions = ResourceDefinitionCatalog.ParseCanonical(await files.ReadFileAsync(successorLease, ResourceMaterializationContract.DefinitionsPath), false);
            Assert.True(definitions.IsValid, DescribeValidationIssues(definitions.Issues));
            var resourceHistory = ResourceHistoryState.ParseCanonical(await files.ReadFileAsync(successorLease, ResourceMaterializationContract.HistoryPath), definitions.Catalog!, false);
            Assert.True(resourceHistory.IsValid, DescribeValidationIssues(resourceHistory.Issues));
            var spend = Assert.Single(resourceHistory.History!.Transitions, row => row.Turn == 43 &&
                row.Coordinate.ResourceKey == "energy" && row.Operation == ResourceTransitionOperation.Spend);
            Assert.Equal(2m, spend.AppliedAmount);
            var story = Assert.IsType<byte[]>(await files.ReadFileBytesAsync(successorLease, QteStoryPath));
            Assert.True(story.AsSpan().StartsWith(storyBefore));
            Assert.Single(CanonicalJsonUtf8.DecodeOneOptionalBom(story[storyBefore.Length..]).Split('\n', StringSplitOptions.RemoveEmptyEntries));
            Assert.Null(await files.ReadFileBytesAsync(successorLease, AcceptedMechanicsPlan.WoundCommandPath));
            Assert.Null(await files.ReadFileBytesAsync(successorLease, WoundAcceptedTurnSnapshotContract.PendingResolutionPath));
            Assert.Equal(generation, File.ReadAllBytes(files.SessionGenerationPath));
        }
        finally { Spectre.Console.AnsiConsole.Console = previousConsole; }
    }

    private async Task RunGuidedJointTreatmentAsync(bool repairFirst, bool cutAfterFirstGraph,
        bool selectedReviewer = false, bool wrongDigest = false, bool pauseCommonForCold = false,
        bool coldReviewAfterRefusal = false, bool coldCancelAfterRefusal = false, bool cancelRetryFaults = false,
        bool cancelHistoryRefusal = false, bool cancelDaemonOwner = false, bool? browserJointReview = null,
        Action<string>? browserProfileEvent = null,
        Func<SessionFinalizationCheckpoint, Task>? captureBrowserCleanupCut = null)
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
        // Two genuine local guard generations in this dedicated fixture, with
        // no background daemon and no claim of native relay lifecycle.
        var daemonPath = FileSystemManager.DaemonStatusRelativePath;
        byte[] Status(LinuxDaemonInstanceGuard guard, string state) =>
            JsonSerializer.SerializeToUtf8Bytes(new { status = state, pid = Environment.ProcessId,
                sessionPath = guard.SessionPath, daemonGuardVersion = 1, daemonGuardOwnerId = guard.OwnerId,
                terminalSettled = state == "stopped", turnCount = 0, errorCount = 0,
                heartbeatAtUtc = DateTime.UtcNow.ToString("o"), turnTimeoutSeconds = 600 });
        if (cancelDaemonOwner)
        {
            Assert.True(LinuxDaemonInstanceGuard.HasLocalStatusBoundary);
            Assert.False(_fs.FileExists(daemonPath));
        }
        using var originalDaemon = cancelDaemonOwner ? LinuxDaemonInstanceGuard.Acquire(_rootPath, null) : null;
        if (originalDaemon is not null)
        {
            await _fs.WriteFileAtomicBytesAsync(daemonPath, Status(originalDaemon, "running"));
            originalDaemon.Validate();
        }

        var storyBefore = Assert.IsType<byte[]>(await _fs.ReadFileBytesAsync(QteStoryPath));
        var historyBefore = ReadCurrentTreatmentHistory(_fs);
        Assert.True(historyBefore.IsValid, DescribeValidationIssues(historyBefore.Issues));
        var input = new QueuedConsoleInputSource([]);
        var console = new TestExplorerConsole();
        var log = new SpiritualLifecycleTestLogger(onError: browserProfileEvent);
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
        var browserCleanupCommits = 0;
        var browserCleanupPrunes = 0;
        byte[]? acceptedBrowserPhase = null;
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
                return new MortalTurnAuditResult((coldReviewAfterRefusal || coldCancelAfterRefusal || browserJointReview == false) ? MortalTurnAuditVerdict.Uncertain : MortalTurnAuditVerdict.Pass,
                    wrongDigest ? new string('0', 64) : packet.Digest, [], string.Empty);
            } : null,
            AtCheckpointAsync = async checkpoint =>
            {
                browserProfileEvent?.Invoke("Checkpoint: " + checkpoint);
                if (browserJointReview == true && checkpoint == SessionFinalizationCheckpoint.MortalJointCleanupCommittedBeforeSnapshotPrune)
                {
                    browserCleanupCommits++;
                    // The actual owning cleanup lease is held at this boundary.
                    // Observe its physical committed images; never take a second lease.
                    var receipt = Assert.IsType<MortalJointCleanupReceipt>(JsonSerializer.Deserialize<MortalJointCleanupReceipt>(
                        File.ReadAllBytes(_fs.MortalJointCleanupReceiptPath)));
                    Assert.Equal(2, receipt.SchemaVersion);
                    Assert.Equal(turn!.RequestId, receipt.RequestId);
                    Assert.Equal(43, receipt.Turn);
                    acceptedBrowserPhase = File.ReadAllBytes(_fs.ResolvePath(PendingPlayerActionService.PendingPath));
                    var phase = PendingPlayerActionService.Parse(CanonicalJsonUtf8.DecodeOneOptionalBom(acceptedBrowserPhase),receipt.Generation);
                    Assert.Equal("accepted",phase.Phase);
                    Assert.Equal(turn.RequestId,phase.Binding.ActionId);
                    Assert.Equal("mortalJointAcceptedAndCleanupComplete",JsonNode.Parse(phase.ProofJson!)!["terminalDisposition"]!.GetValue<string>());
                    Assert.Equal(PendingPlayerActionService.Hash(acceptedBrowserPhase),receipt.RetainedHashes[PendingPlayerActionService.PendingPath]);
                    Assert.Equal(QteStoryPath,receipt.StoryPath);
                    var story = File.ReadAllBytes(_fs.ResolvePath(QteStoryPath));
                    Assert.True(story.AsSpan().StartsWith(storyBefore));
                    Assert.Single(CanonicalJsonUtf8.DecodeOneOptionalBom(story[storyBefore.Length..]).Split('\n',StringSplitOptions.RemoveEmptyEntries));
                    foreach (var path in receipt.MissingPaths)
                        Assert.False(File.Exists(_fs.ResolvePath(path)),"Original member remains: " + path);
                    foreach (var (path, hash) in receipt.RetainedHashes)
                        Assert.Equal(hash,File.Exists(_fs.ResolvePath(path)) ? PendingPlayerActionService.Hash(File.ReadAllBytes(_fs.ResolvePath(path))) : null);
                    // Same-rehashed edited row cannot replace the deterministic
                    // joint result once its original snapshot is retired. Use
                    // a detached read projection only; never rewrite live history.
                    var manifest = GameEngine.ValidateDetachedBrowserBinding(PendingPlayerActionService.ReadStaged(phase));
                    var physicalInventory = Directory.EnumerateFiles(_fs.GameSessionPath,"*",SearchOption.AllDirectories)
                        .Select(path=>Path.GetRelativePath(_fs.GameSessionPath,path).Replace('\\','/')).ToArray();
                    byte[]? Current(string path) => File.Exists(_fs.ResolvePath(path)) ? File.ReadAllBytes(_fs.ResolvePath(path)) : null;
                    bool Exists(string path) => File.Exists(_fs.ResolvePath(path));
                    GameEngine.ValidateCompletedBrowserReceipt(phase,manifest,Current,Exists,physicalInventory);
                    // A coherently rehashed joint release must still bind the
                    // actual selected treatment row, not just the marker digest.
                    var wrongMarker = JsonNode.Parse(CanonicalJsonUtf8.DecodeOneOptionalBom(
                        Assert.IsType<byte[]>(Current(MortalQteDecisionPublication.StatePath))))!.AsObject();
                    var wrongTreatment = wrongMarker["jointTreatment"]!.AsObject();
                    wrongTreatment["treatmentHistoryOrdinal"] = wrongTreatment["treatmentHistoryOrdinal"]!.GetValue<int>() + 1;
                    wrongMarker.Remove("fingerprint");
                    wrongMarker["fingerprint"] = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                        System.Text.Encoding.UTF8.GetBytes("T070-MORTAL-QTE-JOINT-COMMON-PUBLICATION-V2\n" +
                            WoundAcceptedTurnFingerprintWriter.CanonicalJson(wrongMarker))));
                    var wrongMarkerBytes = MortalQteDecisionPublication.SerializePublicationRoot(wrongMarker);
                    var wrongProof = JsonNode.Parse(phase.ProofJson!)!.AsObject();
                    wrongProof["jointMarkerHash"] = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(wrongMarkerBytes));
                    var wrongPhase = PendingPlayerActionService.Parse(PendingPlayerActionService.CreatePhase(phase,"accepted",wrongProof),receipt.Generation);
                    var wrongBinding = Assert.Throws<InvalidDataException>(()=>GameEngine.ValidateCompletedBrowserReceipt(wrongPhase,manifest,
                        path=>path==MortalQteDecisionPublication.StatePath ? wrongMarkerBytes : Current(path),Exists,physicalInventory));
                    Assert.Contains("browser_joint_treatment_binding_changed",wrongBinding.Message);
                    var proof = JsonNode.Parse(phase.ProofJson!)!.AsObject();
                    var storyProof = proof["story"]!.AsObject();
                    var changedRow = JsonNode.Parse(storyProof["rowJson"]!.GetValue<string>())!.AsObject();
                    changedRow["narrative"] = changedRow["narrative"]!.GetValue<string>() + " Edited detached row.";
                    // Preserve the actual ordinary one-line story encoding.
                    var changedJson = JsonSerializer.Serialize(changedRow,new JsonSerializerOptions { WriteIndented = false });
                    var changedStory = storyBefore.Concat(System.Text.Encoding.UTF8.GetBytes(changedJson + "\n")).ToArray();
                    storyProof["rowJson"]=changedJson;
                    storyProof["prefixBytes"]=changedStory.Length;
                    storyProof["prefixHash"]=PendingPlayerActionService.Hash(changedStory);
                    var changed = PendingPlayerActionService.Parse(PendingPlayerActionService.CreatePhase(phase,"accepted",proof),receipt.Generation);
                    var refusal = Assert.Throws<InvalidDataException>(()=>GameEngine.ValidateCompletedBrowserReceipt(changed,manifest,
                        path=>path==QteStoryPath ? changedStory : Current(path),Exists,physicalInventory));
                    Assert.Contains("joint_browser_story_deterministic_row_changed",refusal.Message);
                    if (captureBrowserCleanupCut is not null) await captureBrowserCleanupCut(checkpoint);
                }
                if (browserJointReview == true && checkpoint == SessionFinalizationCheckpoint.MortalJointCleanupSnapshotPrunedBeforeReceiptRetirement)
                {
                    browserCleanupPrunes++;
                    Assert.False(Directory.Exists(_fs.ResolvePath("game_state/control/pending_turn_snapshot")));
                    Assert.True(File.Exists(_fs.MortalJointCleanupReceiptPath));
                    Assert.Equal(acceptedBrowserPhase,File.ReadAllBytes(_fs.ResolvePath(PendingPlayerActionService.PendingPath)));
                    if (captureBrowserCleanupCut is not null) await captureBrowserCleanupCut(checkpoint);
                }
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
            if (coldReviewAfterRefusal || coldCancelAfterRefusal)
            {
                // The real console synchronizes the local/GM settings projection before admitting an original.
                // A later held Continue must be a no-write synchronized read, not a settings repair.
                await runtime.StateManager.BootstrapLocalStorageAsync();
                await runtime.StateManager.SaveSettingsAsync();
                Assert.True(await InvokePrivateAsync<bool>(runtime.Engine, "WriteGameSettingsForGm"));
                Assert.True(StateManager.PrepareLocalLoadSettings(await _fs.ReadFileBytesAsync("config.json")).MortalIndependentReviewerEnabled);
            }
            var opened = await WoundApplicationService.OpenAsync(_fs, "/лечить", treatment: true);
            var menu = Assert.IsType<WoundCommandState>(opened.WoundCommandState);
            var available = menu.Targets.Where(target => target.Available).ToArray();
            var selected = menu.IsTargetSelection ? menu.ForTarget(Assert.Single(available, target => target.Owner.OwnerKind == "player")) : menu;
            var choices = selected.Choices.Where(candidate => candidate.Available).ToArray();
            var choice = Assert.Single(choices, candidate => candidate.Selection.MortalTreatment?.Mode == "guaranteed" &&
                candidate.Selection.MortalTreatment.Provider.OwnerId == "field_medic_01");
            string? action;
            PendingPlayerActionService.Binding? browserBinding = null;
            if (browserJointReview.HasValue)
            {
                var service = new ExplorerWebCommandService(_fs, runtime.StateManager, new LocalizationManager(),
                    new ValidationService(_fs, Microsoft.Extensions.Logging.Abstractions.NullLogger<ValidationService>.Instance));
                const string owner = "browser-guided-joint-fixture";
                var promptResult = await service.ExecuteAsync(new("/лечить", owner));
                Assert.Equal(CommandExecutionState.RequiresInput, promptResult.State);
                if (promptResult.Prompts.OfType<UiSelectionPrompt>().SingleOrDefault(prompt => prompt.Id == "wound_target") is { } targets)
                {
                    var self = Assert.Single(targets.Options, option => !option.Disabled && option.Label == "Себя");
                    promptResult = await service.SubmitPromptSessionAsync(new(promptResult.InteractiveSession!.SessionId,
                        new() { ["wound_target"] = JsonValue.Create(self.Value) }, owner));
                }
                var prompt = Assert.IsType<UiSelectionPrompt>(Assert.Single(promptResult.Prompts, value => value.Id == "wound_selection"));
                var option = Assert.Single(prompt.Options, value => !value.Disabled && value.Label.Contains(choice.Name, StringComparison.Ordinal));
                var submitted = await service.SubmitPromptSessionAsync(new(promptResult.InteractiveSession!.SessionId,
                    new() { ["wound_selection"] = JsonValue.Create(option.Value), ["confirm_wound_treatment"] = JsonValue.Create(true) }, owner));
                Assert.DoesNotContain(submitted.Notifications, notification => notification.Severity == UiNotificationSeverity.Error);
                await using var queuedLease = await _fs.AcquireCanonicalWriteLeaseAsync();
                var queued = Assert.IsType<PendingPlayerActionService.State>(await PendingPlayerActionService.ReadAsync(_fs, queuedLease));
                Assert.Equal("queued", queued.Phase);
                Assert.Equal(choice.Selection, queued.Binding.SpiritualSelfTreatment);
                Assert.Equal("browser-wound-action", JsonNode.Parse(queued.Json)!["source"]!.GetValue<string>());
                browserBinding = queued.Binding;
                action = browserBinding.Action;
                Assert.Empty(console.ConfirmPrompts);
            }
            else
            {
                var selections = new List<string>();
                if (menu.IsTargetSelection)
                {
                    var self = Assert.Single(available, target => target.Owner.OwnerKind == "player");
                    selections.Add((Array.IndexOf(available, self) + 1) + ". " + self.Label);
                }
                selections.Add((Array.IndexOf(choices, choice) + 1) + ". " + choice.Name + " — " + choice.Severity);
                console.QueueAnySelection(selections.ToArray());
                console.QueueAnyConfirmResponse(true);
                action = await runtime.Explorer.TryProcessCommand("/лечить");
                Assert.Single(console.ConfirmPrompts);
            }
            Assert.Equal(WoundApplicationService.MortalTreatmentActionText, action);

            _consolePublicationObserver = ObserveRepair;
            browserProfileEvent?.Invoke("ProcessPlayerTurn enter");
            try { await runtime.Engine.ProcessPlayerTurn(action!, browserAction: browserBinding); }
            catch (Exception error)
            {
                browserProfileEvent?.Invoke("ProcessPlayerTurn failed: " + error);
                throw;
            }
            browserProfileEvent?.Invoke("ProcessPlayerTurn returned, runtime turn: " + runtime.GameLoop.TurnNumber);
            if (browserJointReview.HasValue)
            {
                Assert.True(held is not null, "Actual selected guided source was not reached. " + log.Describe());
                Assert.Equal(browserBinding!.ActionId, turn!.RequestId);
                Assert.Equal(1, reviewCalls);
                Assert.True(repairFailure is null, repairFailure?.ToString() + "\n" + log.Describe());
                Assert.Equal(0, repairs);
                if (browserJointReview == false)
                {
                    Assert.Equal(42, runtime.GameLoop.TurnNumber);
                    Assert.Equal(0, settledCalls);
                    // Test-only physical observation: once the original browser
                    // operation closes, unscoped terminalProcessing is not a
                    // recovery authority. Do not reacquire or mutate it here.
                    byte[]? Physical(string relative)
                    {
                        var physical = _fs.ResolvePath(relative);
                        return File.Exists(physical) ? File.ReadAllBytes(physical) : null;
                    }
                    var state = PendingPlayerActionService.Parse(CanonicalJsonUtf8.DecodeOneOptionalBom(
                        Assert.IsType<byte[]>(Physical(PendingPlayerActionService.PendingPath))), browserBinding.Generation);
                    Assert.Equal("terminalProcessing", state.Phase);
                    var staged = PendingPlayerActionService.ReadStaged(state);
                    var manifest = GameEngine.ValidateDetachedBrowserBinding(staged);
                    Assert.Equal(browserBinding.ActionId, manifest.RequestId);
                    Assert.Equal(browserBinding.Generation, manifest.BrowserSessionGeneration);
                    Assert.Equal(staged.RequestJson, CanonicalJsonUtf8.DecodeOneOptionalBom(Assert.IsType<byte[]>(Physical(LiveTurnPreparationService.TurnRequestPath))));
                    Assert.Equal(staged.ManifestJson, CanonicalJsonUtf8.DecodeOneOptionalBom(Assert.IsType<byte[]>(Physical(LiveTurnPreparationService.PendingTurnSnapshotManifestPath))));
                    Assert.Equal(staged.AuthorityJson, CanonicalJsonUtf8.DecodeOneOptionalBom(Assert.IsType<byte[]>(Physical(PendingTurnSnapshotAuthority.AuthorityPath))));
                    var pending = JsonNode.Parse(CanonicalJsonUtf8.DecodeOneOptionalBom(Assert.IsType<byte[]>(Physical(
                        WoundAcceptedTurnSnapshotContract.PendingResolutionPath))))!.AsObject();
                    Assert.True(JsonNode.DeepEquals(guidedHold, pending["guidedTreatmentRequest"]));
                    var joint = MortalJointRepairCheckpoint.Parse(JsonSerializer.SerializeToElement(pending["jointRepairCheckpoint"]));
                    Assert.True(joint.IsValid, DescribeValidationIssues(joint.Issues));
                    Assert.True(joint.Checkpoint!.IsFirstAcceptedGuided);
                    var published = MortalJointInterfacePublication.Read(JsonSerializer.SerializeToElement(pending[MortalJointInterfacePublication.PendingField]));
                    Assert.Equal("Published", published.State);
                    Assert.True(published.ReviewRequired);
                    Assert.False(published.HasErrors);
                    Assert.Empty(pending["repairPackets"]!.AsArray());
                    Assert.Empty(pending["repairReceipts"]!.AsArray());
                    Assert.Null(Physical(MortalQteDecisionPublication.StatePath));
                    Assert.Equal(storyBefore, Physical(QteStoryPath));
                    foreach (var path in new[] { LiveTurnPreparationService.TurnRequestPath,
                        LiveTurnPreparationService.PendingTurnSnapshotManifestPath, PendingTurnSnapshotAuthority.AuthorityPath,
                        AcceptedMechanicsPlan.WoundCommandPath, WoundHistoryState.HistoryPath, ResourceMaterializationContract.HistoryPath,
                        ResourceMaterializationContract.StatePath, WoundCarrierCatalog.PlayerPath, MortalWoundOccurrenceState.StatePath,
                        MortalWoundOpportunityReceiptState.StatePath, QteSceneService.QteRuntimePath })
                    {
                        before!.TryGetValue(path, out var prior);
                        Assert.Equal(prior, Physical(path));
                    }
                    return;
                }
                Assert.True(runtime.GameLoop.TurnNumber == 43 && !_fs.FileExists(PendingPlayerActionService.PendingPath),
                    "Selected browser joint must settle the exact original and return the ordinary player state. " + log.Describe());
                Assert.Equal(1,browserCleanupCommits);
                Assert.Equal(1,browserCleanupPrunes);
                Assert.False(File.Exists(_fs.MortalJointCleanupReceiptPath));
                var browserStory = Assert.IsType<byte[]>(await _fs.ReadFileBytesAsync(QteStoryPath));
                Assert.True(browserStory.AsSpan().StartsWith(storyBefore));
                var row = JsonNode.Parse(Assert.Single(CanonicalJsonUtf8.DecodeOneOptionalBom(browserStory[storyBefore.Length..])
                    .Split('\n', StringSplitOptions.RemoveEmptyEntries)))!.AsObject();
                Assert.Equal(browserBinding.ActionId, row["requestId"]!.GetValue<string>());
                Assert.Equal(browserBinding.Generation, row["sessionGeneration"]!.GetValue<string>());
                Assert.Equal(43, row["turn"]!.GetValue<int>());
                var originalManifest = JsonNode.Parse(CanonicalJsonUtf8.DecodeOneOptionalBom(
                    Assert.IsType<byte[]>(before![LiveTurnPreparationService.PendingTurnSnapshotManifestPath])))!.AsObject();
                var retired = originalManifest["files"]!.AsObject().Select(pair => pair.Value!.GetValue<string>())
                    .Concat(originalManifest["rollbackBackups"]!.AsObject().Select(pair => pair.Value!.GetValue<string>()))
                    .Concat(new[] { LiveTurnPreparationService.TurnRequestPath, LiveTurnPreparationService.PendingTurnSnapshotManifestPath,
                        PendingTurnSnapshotAuthority.AuthorityPath, "ready/turn_complete.json", "ready/turn_error.json" });
                foreach (var path in retired.Distinct(StringComparer.Ordinal))
                    Assert.False(File.Exists(_fs.ResolvePath(path)), "Retired browser artifact remains: " + path);
                Assert.False(Directory.Exists(_fs.ResolvePath("game_state/control/pending_turn_snapshot")));
            }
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
            if (wrongDigest || coldReviewAfterRefusal || coldCancelAfterRefusal)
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
                if (coldCancelAfterRefusal)
                {
                    await heldLease.DisposeAsync();
                    if (originalDaemon is not null)
                    {
                        var stopped = Status(originalDaemon, "stopped");
                        await _fs.WriteFileAtomicBytesAsync(daemonPath, stopped);
                        originalDaemon.MarkSettled(System.Text.Encoding.UTF8.GetString(stopped));
                        originalDaemon.Dispose();
                        using var replacement = LinuxDaemonInstanceGuard.Acquire(_rootPath, System.Text.Encoding.UTF8.GetString(stopped));
                        Assert.NotEqual(originalDaemon.OwnerId, replacement.OwnerId);
                        var current = Status(replacement, "running");
                        await _fs.WriteFileAtomicBytesAsync(daemonPath, current);
                        replacement.Validate();
                        await AssertGuidedFreshMenuCancellationAsync(storyBefore, cancelRetryFaults, cancelHistoryRefusal, current);
                        replacement.Validate();
                        var replacementStop = Status(replacement, "stopped");
                        await _fs.WriteFileAtomicBytesAsync(daemonPath, replacementStop);
                        replacement.MarkSettled(System.Text.Encoding.UTF8.GetString(replacementStop));
                    }
                    else
                        await AssertGuidedFreshMenuCancellationAsync(storyBefore, cancelRetryFaults, cancelHistoryRefusal);
                }
                else if (coldReviewAfterRefusal)
                {
                    var images = await CaptureConfirmedClaimReadImagesAsync(_fs, heldLease);
                    var expectedSession = original!.SessionId;
                    var expectedRequest = original.RequestId;
                    var token = original.SnapshotToken;
                    await heldLease.DisposeAsync();
                    await AssertGuidedColdContinueAfterRefusalAsync(images, expectedSession, expectedRequest, token, storyBefore);
                }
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
