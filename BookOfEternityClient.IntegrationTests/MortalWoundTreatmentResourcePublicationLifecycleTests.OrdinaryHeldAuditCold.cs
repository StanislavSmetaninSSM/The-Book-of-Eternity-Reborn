using System.Text.Json;
using System.Text.Json.Nodes;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed partial class GameEngineTurnLifecycleTests
{
    [Fact]
    public Task GuaranteedTreatment_SelectedOrdinaryHeldColdOriginalNeverReplaysOrRollsBack() =>
        AssertOrdinaryHeldFinalizedPresentationAsync(true, false, false, true, false, verifyColdHold: true);

    [Fact]
    public Task GuaranteedTreatment_PristineMortalWaitCancellationRestoresOriginalWithoutPublishing() =>
        AssertPristineMortalWaitRestoresOriginalAsync("cancel");

    [Theory]
    [InlineData("wait-error")]
    [InlineData("wait-dual")]
    public Task GuaranteedTreatment_PristineMortalTerminalFailureRestoresOriginalWithoutPublishing(string mode) =>
        AssertPristineMortalWaitRestoresOriginalAsync(mode);

    [Theory]
    [InlineData("wait-foreign")]
    [InlineData("wait-malformed")]
    public Task GuaranteedTreatment_PristineMortalChangedReadyAfterBindingRestoresOriginalWithoutPublishing(string mode) =>
        AssertPristineMortalWaitRestoresOriginalAsync(mode);

    [Fact]
    public Task GuaranteedTreatment_PristineMortalDisappearedReadyAfterObservationRestoresOriginalWithoutPublishing() =>
        AssertPristineMortalWaitRestoresOriginalAsync("wait-missing");

    [Theory]
    [InlineData("wait-mixed-matching-error")]
    [InlineData("wait-single-foreign-error")]
    [InlineData("wait-single-malformed-error")]
    [InlineData("wait-dual-foreign")]
    [InlineData("wait-dual-invalid-matching-error")]
    public Task GuaranteedTreatment_PristineMortalDestructiveTerminalMatrixRestoresOriginalWithoutPublishing(string mode) =>
        AssertPristineMortalWaitRestoresOriginalAsync(mode);

    private static byte[] BuildChangedReadyBytes(PendingTurnSnapshotReadAuthority original, string mode) =>
        mode == "wait-malformed" ? System.Text.Encoding.UTF8.GetBytes("{invalid-ready") :
        JsonSerializer.SerializeToUtf8Bytes(new
        {
            sessionId = original.SessionId, requestId = "foreign_ready_request", turnNumber = original.TurnNumber,
            timestamp = "2026-12-31T00:00:00Z", status = "success", filesModified = Array.Empty<string>()
        });

    private async Task AssertPristineMortalWaitRestoresOriginalAsync(string mode)
    {
        var cancel = mode == "cancel";
        var missingReady = mode == "wait-missing";
        var matrixMode = IsDestructiveTerminalMatrixMode(mode);
        var changedReady = mode is "wait-foreign" or "wait-malformed" || missingReady || matrixMode;
        var errorDialog = mode is "wait-error" or "wait-mixed-matching-error";
        await using var held = await CreateOrdinaryHeldAuditFixtureAsync();
        using var owned = new CleanupOwnedFixture(held.Root, line => _directGachaOutput?.WriteLine(line));
        var files = held.FileSystem;
        var source = PendingTurnSnapshotReader.ReadCurrent(files, held.Lease, GuaranteedNativeSnapshotPaths);
        Assert.True(source.Success, DescribeValidationIssues(source.Issues));
        var original = Assert.IsType<PendingTurnSnapshotReadAuthority>(source.Snapshot);
        Assert.Equal("mortal_world", original.Realm);
        Assert.Equal(42, original.TurnNumber);
        Assert.Equal(2, await ReadCurrentTreatmentEnergyAsync(held));
        Assert.Single(ReadCurrentTreatmentHistory(files).State!.Transitions);
        var paths = new[] { ResourceMaterializationContract.StatePath, ResourceMaterializationContract.HistoryPath,
            WoundCarrierCatalog.PlayerPath, WoundHistoryState.HistoryPath };
        var originalImages = paths.ToDictionary(path => path, original.ReadRequiredBytes, StringComparer.Ordinal);
        foreach (var (path, bytes) in originalImages) Assert.Equal(bytes, await held.ReadFileBytesAsync(path));
        if (!cancel)
        {
            if (!changedReady)
                await files.WriteFileAtomicAsync(held.Lease, "ready/turn_error.json", JsonSerializer.Serialize(new
                {
                    sessionId = original.SessionId, requestId = original.RequestId, turnNumber = original.TurnNumber,
                    timestamp = DateTime.UtcNow.ToString("O"), status = "error", error = "Ordinary uncommitted turn failed."
                }));
            if (mode == "wait-error") files.DeleteFile(held.Lease, "ready/turn_complete.json");
            else
            {
                await files.WriteFileAtomicAsync(held.Lease, "ready/turn_complete.json", JsonSerializer.Serialize(new
                {
                    sessionId = original.SessionId, requestId = original.RequestId, turnNumber = original.TurnNumber,
                    timestamp = DateTime.UtcNow.ToString("O"), status = "success", filesModified = Array.Empty<string>()
                }));
                Assert.NotNull(await held.ReadFileBytesAsync("ready/turn_complete.json"));
            }
            Assert.True(PendingTurnSnapshotReader.ReadCurrent(files, held.Lease, GuaranteedNativeSnapshotPaths).Success);
        }
        await held.ReleaseLeaseAsync();
        var input = new ColdWaitEscapeInput();
        var logger = new SpiritualLifecycleTestLogger();
        var waitEntries = 0;
        var terminalEntries = 0;
        var readyChanged = false;
        var runtime = CreateGameEngineRuntime(files, input,
            settings => { InertRealmSettings(settings); settings.GmBridgeAutoStart = false; settings.AutosaveIntervalTurns = 0; },
            new GameEngineSessionFinalizationHooks
            {
                BeforeBoundTerminalSignalCaptureAsync = missingReady ? async () =>
                {
                    Assert.False(readyChanged);
                    await using var lease = await files.AcquireCanonicalWriteLeaseAsync();
                    Assert.True(PendingTurnSnapshotReader.ReadCurrent(files, lease, GuaranteedNativeSnapshotPaths).Success);
                    Assert.NotNull(await files.ReadFileBytesAsync(lease, "ready/turn_complete.json"));
                    files.DeleteFile(lease, "ready/turn_complete.json");
                    Assert.Null(await files.ReadFileBytesAsync(lease, "ready/turn_complete.json"));
                    readyChanged = true;
                } : null,
                AtCheckpointAsync = async checkpoint =>
                {
                    if (checkpoint == SessionFinalizationCheckpoint.TerminalWaitStarted)
                    {
                        waitEntries++;
                        if (changedReady && !missingReady)
                        {
                            Assert.False(readyChanged);
                            await using var lease = await files.AcquireCanonicalWriteLeaseAsync();
                            Assert.True(PendingTurnSnapshotReader.ReadCurrent(files, lease, GuaranteedNativeSnapshotPaths).Success);
                            foreach (var (path, bytes) in BuildColdReadyChanges(original, mode))
                            {
                                if (bytes is null) files.DeleteFile(lease, path);
                                else await files.WriteFileAtomicBytesAsync(lease, path, bytes);
                            }
                            readyChanged = true;
                        }
                    }
                    if (cancel && checkpoint == SessionFinalizationCheckpoint.TerminalSignalInspectionLeaseAcquired)
                        await input.EscapeRead.WaitAsync(TimeSpan.FromSeconds(5));
                    if (checkpoint == SessionFinalizationCheckpoint.TerminalSignalSnapshotCapturedBeforeResolution)
                    {
                        terminalEntries++;
                        // The ordinary error dialog explicitly asks for a key.
                        // A dual conflict should not need input; arm Escape to
                        // bound an unexpected downstream repair only.
                        if (!cancel) input.Arm(errorDialog ? ConsoleKey.Enter : ConsoleKey.Escape);
                    }
                }
            }, logger: logger);
        try
        {
            runtime.GameLoop.SetSession(original.SessionId, 41);
            await runtime.Engine.RefreshRuntimeStateAsync();
            SetPrivateField(runtime.Engine, "_inGame", true);
            if (cancel) input.Arm();
            Assert.False(await runtime.Engine.WaitForGmResponse());
            if (cancel || errorDialog) input.AssertCompleted();
            else
            {
                Assert.False(input.EscapeRead.IsCompleted);
                input.Disarm();
            }
            Assert.Equal(1, waitEntries);
            Assert.Equal(cancel ? 0 : 1, terminalEntries);
            Assert.Equal(changedReady, readyChanged);
            Assert.Equal(41, runtime.GameLoop.TurnNumber);
            Assert.DoesNotContain("Mortal completed publication retained before", logger.Describe(), StringComparison.Ordinal);
            if (mode == "wait-dual" || changedReady && !errorDialog)
            {
                var protocol = Assert.IsType<byte[]>(await files.ReadFileBytesAsync("game_state/control/terminal_protocol_failure_request.json"));
                var expected = mode switch
                {
                    "wait-dual" or "wait-dual-foreign" => "dual_terminal_ready_signals",
                    "wait-foreign" or "wait-single-foreign-error" => "mismatched_terminal_ready_context",
                    "wait-missing" or "wait-dual-invalid-matching-error" => "missing_correlated_terminal_signal_after_wait",
                    _ => "invalid_terminal_ready_json"
                };
                Assert.Contains(expected, System.Text.Encoding.UTF8.GetString(protocol), StringComparison.Ordinal);
            }
            foreach (var path in new[] { "input/turn_request.json", "ready/turn_complete.json", "ready/turn_error.json",
                         LiveTurnPreparationService.PendingTurnSnapshotManifestPath, PendingTurnSnapshotAuthority.AuthorityPath })
                Assert.Null(await files.ReadFileBytesAsync(path));
            foreach (var (path, bytes) in originalImages) Assert.Equal(bytes, await files.ReadFileBytesAsync(path));
            Assert.Equal(2m, await ReadGuaranteedNativeEnergyAsync(files));
            Assert.Equal(0, CountHeldTreatmentEnergySpends(await ReadTreatmentResourceHistoryAsync(files)));
            Assert.Single(ReadCurrentTreatmentHistory(files).State!.Transitions);
        }
        finally { await runtime.AudioService.DisposeAsync(); await held.ReleaseLeaseAsync(); }
    }

    [Theory]
    [InlineData("wait-error")]
    [InlineData("wait-dual")]
    public Task GuaranteedTreatment_SelectedOrdinaryHeldColdTerminalSignalsNeverDiscardPublishedState(string mode) =>
        AssertOrdinaryHeldFinalizedPresentationAsync(true, false, false, true, false,
            verifyColdHold: true, coldModes: [mode]);

    [Theory]
    [InlineData("wait-foreign")]
    [InlineData("wait-malformed")]
    public Task GuaranteedTreatment_SelectedOrdinaryHeldColdChangedReadyAfterBindingNeverDiscardsPublishedState(string mode) =>
        AssertOrdinaryHeldFinalizedPresentationAsync(true, false, false, true, false,
            verifyColdHold: true, coldModes: [mode]);

    [Fact]
    public Task GuaranteedTreatment_SelectedOrdinaryHeldColdInvalidReadyReadFailurePreservesPublishedState() =>
        AssertOrdinaryHeldFinalizedPresentationAsync(true, false, false, true, false,
            verifyColdHold: true, coldModes: ["wait-foreign-storage-uncertain"]);

    [Fact]
    public Task GuaranteedTreatment_SelectedOrdinaryHeldColdDisappearedReadyNeverDiscardsPublishedState() =>
        AssertOrdinaryHeldFinalizedPresentationAsync(true, false, false, true, false,
            verifyColdHold: true, coldModes: ["wait-missing"]);

    [Theory]
    [InlineData("wait-mixed-matching-error")]
    [InlineData("wait-single-foreign-error")]
    [InlineData("wait-single-malformed-error")]
    [InlineData("wait-dual-foreign")]
    [InlineData("wait-dual-invalid-matching-error")]
    public Task GuaranteedTreatment_SelectedOrdinaryHeldColdDestructiveTerminalMatrixNeverDiscardsPublishedState(string mode) =>
        AssertOrdinaryHeldFinalizedPresentationAsync(true, false, false, true, false,
            verifyColdHold: true, coldModes: [mode]);

    [Fact]
    public Task GuaranteedTreatment_SelectedOrdinaryHeldColdActualContinueDoesNotReplayOrExposeUnreviewedNarrative()
    {
        var initialStory = System.Text.Encoding.UTF8.GetBytes(
            "{\"turn\":41,\"player\":\"Прежний ход\",\"narrative\":\"Существующая история\"}\n");
        return AssertOrdinaryHeldFinalizedPresentationAsync(true, false, false, true, false,
            initialStory: initialStory, verifyColdHold: true, coldModes: ["continue-actual"]);
    }

    [Fact]
    public Task GuaranteedTreatment_SelectedOrdinaryHeldColdContinueAfterStoryBeforeDiceRotation()
    {
        var initialStory = System.Text.Encoding.UTF8.GetBytes(
            "{\"turn\":41,\"player\":\"Прежний ход\",\"narrative\":\"Существующая история\"}\n");
        return AssertOrdinaryHeldFinalizedPresentationAsync(false, false, false, true, false,
            initialStory: initialStory, verifyColdHold: true, coldModes: ["continue-post-story"]);
    }

    private static bool IsActualColdContinueMode(string mode) =>
        mode is "continue-actual" or "continue-post-story";

    private static bool IsDestructiveTerminalMatrixMode(string mode) =>
        mode is "wait-mixed-matching-error" or "wait-single-foreign-error" or "wait-single-malformed-error" or
            "wait-dual-foreign" or "wait-dual-invalid-matching-error";

    private static bool IsInjectedColdReadyMode(string mode) =>
        mode is "wait-foreign" or "wait-malformed" or "wait-foreign-storage-uncertain" or "wait-missing" ||
        IsDestructiveTerminalMatrixMode(mode);

    private static Dictionary<string, byte[]?> BuildColdReadyChanges(PendingTurnSnapshotReadAuthority original, string mode)
    {
        const string success = "ready/turn_complete.json";
        const string error = "ready/turn_error.json";
        byte[] Error(bool matching, bool valid = true) => JsonSerializer.SerializeToUtf8Bytes(new
        {
            sessionId = original.SessionId, requestId = matching ? original.RequestId : "foreign_error_request",
            turnNumber = original.TurnNumber, timestamp = "2026-12-31T00:00:01Z",
            status = valid ? "error" : "invalid", error = "A terminal signal was issued."
        });
        byte[] ForeignSuccess() => BuildChangedReadyBytes(original, "wait-foreign");
        return mode switch
        {
            "wait-missing" => new(StringComparer.Ordinal) { [success] = null },
            "wait-mixed-matching-error" => new(StringComparer.Ordinal) { [success] = ForeignSuccess(), [error] = Error(true) },
            "wait-single-foreign-error" => new(StringComparer.Ordinal) { [success] = null, [error] = Error(false) },
            "wait-single-malformed-error" => new(StringComparer.Ordinal) { [success] = null, [error] = System.Text.Encoding.UTF8.GetBytes("{invalid-error") },
            "wait-dual-foreign" => new(StringComparer.Ordinal) { [success] = ForeignSuccess(), [error] = Error(false) },
            "wait-dual-invalid-matching-error" => new(StringComparer.Ordinal) { [error] = Error(true, false) },
            _ => new(StringComparer.Ordinal) { [success] = BuildChangedReadyBytes(original, mode) }
        };
    }

    private async Task AssertSelectedOrdinaryHeldColdOriginalAsync(HeldTreatmentPipelineContext held,
        PendingTurnSnapshotReadAuthority original, string generation, string[]? coldModes)
    {
        // The real parent already proved: reviewer1 PASS, finalized owner,
        // and either a pre-story hold or a proven durable story followed by
        // accepted-only dice rotation failure, with the original controls retained.
        var files = held.FileSystem;
        await AssertOrdinaryTreatmentOwnerPublishedAsync(held);
        Dictionary<string, byte[]?> before;
        await using (var lease = await files.AcquireCanonicalWriteLeaseAsync())
        {
            Assert.Equal(generation, files.ReadExistingSessionGeneration(lease));
            before = await CaptureConfirmedClaimReadImagesAsync(files, lease);
            Assert.False(before.ContainsKey(AcceptedMechanicsPlan.WoundCommandPath));
            Assert.NotNull(before["ready/turn_complete.json"]);
            Assert.NotNull(before["input/turn_request.json"]);
            Assert.NotNull(before[LiveTurnPreparationService.PendingTurnSnapshotManifestPath]);
        }
        var context = new JsonObject
        {
            ["parentProcessId"] = Environment.ProcessId, ["generation"] = generation,
            ["sessionId"] = original.SessionId, ["requestId"] = original.RequestId,
            ["snapshotToken"] = original.SnapshotToken, ["fingerprint"] = held.Request.RequestFingerprint,
            ["beforeDigests"] = JsonSerializer.SerializeToNode(MortalArchiveDigests(before)),
            ["binaryPins"] = JsonSerializer.SerializeToNode(MortalArchiveBinaryPins()),
            ["dependencyContext"] = MortalArchiveDependencyContext()
        };
        // Each native child starts independently from the same certified
        // materialized original. Proceed only if the previous one preserved it.
        foreach (var mode in coldModes ?? ["late-enabled", "late-disabled", "wait-enabled", "wait-cancel", "raw-cancel"])
        {
            // Settings are a deliberate player-controlled change, physically
            // inside this fixture's session. Publish and pin them before the
            // child exists; no other current bytes may change between modes.
            var actualContinue = IsActualColdContinueMode(mode);
            var settings = StateManager.PrepareLocalLoadSettings(before.GetValueOrDefault("config.json"));
            InertRealmSettings(settings);
            settings.GmBridgeAutoStart = false;
            settings.AutosaveIntervalTurns = 0;
            settings.MortalIndependentReviewerEnabled = mode != "late-disabled";
            if (!actualContinue)
                await new StateManager(files, settings, NullLogger<StateManager>.Instance).SaveSettingsAsync();
            // Model a late GM signal disagreement only; the original accepted
            // handoff and its previously published canonical bytes stay exact.
            var allowedModeChanges = new HashSet<string>(StringComparer.Ordinal) { "config.json" };
            const string completionPath = "ready/turn_complete.json";
            const string errorPath = "ready/turn_error.json";
            Dictionary<string, byte[]?> modeBefore;
            await using (var lease = await files.AcquireCanonicalWriteLeaseAsync())
            {
                if (mode is "wait-error" or "wait-dual")
                {
                    await files.WriteFileAtomicAsync(lease, errorPath, JsonSerializer.Serialize(new
                    {
                        sessionId = original.SessionId, requestId = original.RequestId, turnNumber = original.TurnNumber,
                        timestamp = DateTime.UtcNow.ToString("O"), status = "error", error = "A later correlated terminal error."
                    }));
                    allowedModeChanges.Add(errorPath);
                    if (mode == "wait-error") { files.DeleteFile(lease, completionPath); allowedModeChanges.Add(completionPath); }
                }
                modeBefore = await CaptureConfirmedClaimReadImagesAsync(files, lease);
            }
            Assert.All(CompareColdImages(before, modeBefore), path => Assert.Contains(path, allowedModeChanges));
            if (mode is "wait-error" or "wait-dual") Assert.NotNull(modeBefore[errorPath]);
            if (mode == "wait-error") Assert.False(modeBefore.ContainsKey(completionPath));
            if (mode == "wait-dual") Assert.Equal(before[completionPath], modeBefore[completionPath]);
            Assert.Equal(settings.MortalIndependentReviewerEnabled,
                StateManager.PrepareLocalLoadSettings(modeBefore["config.json"]).MortalIndependentReviewerEnabled);
            if (actualContinue)
                Assert.Empty(CompareColdImages(before, modeBefore));
            var injectChangedReady = IsInjectedColdReadyMode(mode);
            var storageFault = mode == "wait-foreign-storage-uncertain";
            var expectedAfter = new Dictionary<string, byte[]?>(modeBefore, StringComparer.Ordinal);
            if (injectChangedReady)
            {
                // Keep genuine Ready through authentication in the child; only
                // the actual waiter boundary publishes the intentional change.
                var changes = new JsonObject();
                foreach (var (path, bytes) in BuildColdReadyChanges(original, mode))
                {
                    changes[path] = bytes is null ? null : Convert.ToBase64String(bytes);
                    if (bytes is null) Assert.True(expectedAfter.Remove(path));
                    else expectedAfter[path] = bytes;
                }
                context["injectedReadyChanges"] = changes;
            }
            else context.Remove("injectedReadyChanges");
            if (storageFault)
            {
                var manifest = ParseJsonObjectBytes(Assert.IsType<byte[]>(modeBefore[LiveTurnPreparationService.PendingTurnSnapshotManifestPath]));
                var artifact = manifest["rollbackBackups"]![WoundHistoryState.HistoryPath]!.GetValue<string>();
                Assert.StartsWith(WoundHistoryState.HistoryPath + ".rollback.", artifact, StringComparison.Ordinal);
                Assert.NotNull(modeBefore[artifact]);
                context["faultArtifact"] = artifact;
            }
            else context.Remove("faultArtifact");
            context["resumeMode"] = mode;
            context["beforeDigests"] = JsonSerializer.SerializeToNode(MortalArchiveDigests(modeBefore));
            var contextPath = Path.Combine(held.Root, $"ordinary-held-cold-{mode}-context.json");
            var output = Path.Combine(held.Root, $"ordinary-held-cold-{mode}-result.json");
            await File.WriteAllTextAsync(contextPath, context.ToJsonString());
            var failure = await Record.ExceptionAsync(() => RunMortalArchiveChildAsync(
                "engine-mortal-guaranteed-treatment-cold", held.Root, output, 1, contextPath,
                childDeadlineSeconds: 90));
            var resultText = File.Exists(output) ? await File.ReadAllTextAsync(output) : null;
            var log = File.Exists(output + ".log") ? await File.ReadAllTextAsync(output + ".log") : null;
            Dictionary<string, byte[]?> after;
            await using (var lease = await files.AcquireCanonicalWriteLeaseAsync())
                after = await CaptureConfirmedClaimReadImagesAsync(files, lease);
            WritePhysicalInjuryDiagnostic("ordinary_held_cold_parent_outcome", new
            {
                Mode = mode, Failure = failure?.ToString(), Result = resultText, FullChildLog = log,
                Context = context, After = MortalArchiveDigests(after), Changed = CompareColdImages(expectedAfter, after),
                ChildCleanup = MortalArchiveChildCleanup(output + ".log")
            });
            Assert.NotNull(resultText);
            var result = JsonNode.Parse(resultText!)!.AsObject();
            Assert.True(result["prerequisitesValidated"]!.GetValue<bool>(), resultText);
            Assert.True(result["actualCallerEntered"]!.GetValue<bool>(), resultText);
            Assert.Null(failure);
            Assert.Null(result["failure"]);
            if (injectChangedReady) Assert.True(result["injectionObserved"]!.GetValue<bool>(), resultText);
            Assert.Empty(CompareColdImages(expectedAfter, after));
            Assert.Equal(mode == "continue-post-story" ? 42 : 41, result["actualTurn"]!.GetValue<int>());
            Assert.Equal(0, result["reviews"]!.GetValue<int>());
            Assert.Equal(0, result["acceptedCheckpoints"]!.GetValue<int>());
            Assert.Equal(0, result["committedPublications"]!.GetValue<int>());
            Assert.Equal(injectChangedReady || actualContinue ? 1 : 2, result["terminalEntries"]!.GetValue<int>());
            var diagnostics = result["diagnostics"]!.GetValue<string>().Split('\n');
            if (storageFault)
            {
                Assert.True(result["faultPropagatedSameInstance"]!.GetValue<bool>(), resultText);
                Assert.Equal(1, result["faultHits"]!.GetValue<int>());
            }
            else if (actualContinue)
            {
                Assert.Single(diagnostics.Where(line => line.Contains("mortal_qte_completed_publication_invalid: missing", StringComparison.Ordinal)));
                Assert.Equal(original.SessionId, result["actualSession"]!.GetValue<string>());
                Assert.False(result["unreviewedProseRendered"]!.GetValue<bool>());
                Assert.Equal(0, result["menuInputReads"]!.GetValue<int>());
            }
            else if (mode == "wait-missing")
                Assert.Single(diagnostics.Where(line => line.Contains(
                    "Mortal completed publication retained before missing terminal Ready after observation: exact_same_frame_guaranteed_treatment", StringComparison.Ordinal)));
            else if (IsDestructiveTerminalMatrixMode(mode))
                Assert.Single(diagnostics.Where(line => line.Contains(
                    "Mortal completed publication retained before rejected terminal Ready combination: exact_same_frame_guaranteed_treatment",
                    StringComparison.Ordinal)));
            else if (injectChangedReady)
                Assert.Single(diagnostics.Where(line => line.Contains(
                    "Mortal completed publication retained before invalid terminal Ready resolution: exact_same_frame_guaranteed_treatment",
                    StringComparison.Ordinal)));
            else
                Assert.Equal(2, diagnostics.Count(line =>
                    line.Contains("mortal_qte_completed_publication_invalid: missing", StringComparison.Ordinal)));
            if (mode.EndsWith("-cancel", StringComparison.Ordinal))
                Assert.Equal(2, diagnostics.Count(line => line.Contains(
                    "Mortal completed publication retained before wait cancellation:", StringComparison.Ordinal)));
            if (mode is "wait-error" or "wait-dual")
                Assert.Equal(2, diagnostics.Count(line => line.Contains(
                    "Mortal completed publication retained before terminal error resolution:", StringComparison.Ordinal)));
            if (!storageFault)
            {
                Assert.True(result["firstHeld"]?.GetValue<bool>() == true, resultText);
                Assert.True(result["firstStopped"]?.GetValue<bool>() == true, resultText);
            }
            else Assert.Null(result["firstHeld"]); // direct waiter propagated, not a game-loop UI stop
            Assert.Empty(Assert.IsType<JsonArray>(result["changedFirst"]));
            if (injectChangedReady || actualContinue)
            {
                Assert.Null(result["secondHeld"]); // the altered Ready no longer authenticates a fresh frame
                Assert.Null(result["secondStopped"]);
                Assert.Null(result["changedSecond"]);
            }
            else
            {
                Assert.True(result["secondHeld"]?.GetValue<bool>() == true, resultText);
                Assert.True(result["secondStopped"]?.GetValue<bool>() == true, resultText);
                Assert.Empty(Assert.IsType<JsonArray>(result["changedSecond"]));
            }
            await AssertOrdinaryTreatmentOwnerPublishedAsync(held);
            var childCleanup = Assert.Single(MortalArchiveChildCleanup(output + ".log"));
            Assert.True(childCleanup["OwnedFixtureRemoved"]!.GetValue<bool>());
            Assert.Null(childCleanup["CleanupFailure"]);
        }
    }

    private static async Task WriteSelectedOrdinaryHeldColdOriginalProbeAsync(string root, string output, string contextPath)
    {
        var context = JsonNode.Parse(await File.ReadAllTextAsync(contextPath))!.AsObject();
        using var factory = new GameEngineTurnLifecycleTests();
        using var factoryOwned = new CleanupOwnedFixture(factory._rootPath, Console.WriteLine);
        var countPublications = false;
        var committedPublications = 0;
        var reviews = 0;
        var acceptedCheckpoints = 0;
        var terminalEntries = 0;
        var mode = context["resumeMode"]!.GetValue<string>();
        var resumeEnabled = mode != "late-disabled";
        var useRawWait = mode == "raw-cancel";
        var actualContinue = IsActualColdContinueMode(mode);
        var useWait = mode.StartsWith("wait-", StringComparison.Ordinal) || useRawWait;
        var cancelWait = mode.EndsWith("-cancel", StringComparison.Ordinal);
        var injectChangedReady = IsInjectedColdReadyMode(mode);
        var storageFault = mode == "wait-foreign-storage-uncertain";
        var missingReady = mode == "wait-missing";
        var fault = new CoordinatedStatePublicationUncertainException(new IOException("injected exact signed rollback read failure"));
        var faultHits = 0;
        var faultArmed = false;
        var faultPropagatedSameInstance = false;
        var terminalDisagreement = mode is "wait-error" or "wait-dual" || injectChangedReady;
        bool injectionObserved = false;
        Dictionary<string, byte[]?>? before = null, expectedAfterInjection = null, afterFirst = null, afterSecond = null;
        var cancelInput = new ColdWaitEscapeInput();
        var menuInput = new NoMenuGameplayInput();
        var menuOutput = string.Empty;
        var menuConsoleReads = 0;
        var logger = new SpiritualLifecycleTestLogger();
        var files = new FileSystemManager(root, NullLogger<FileSystemManager>.Instance,
            PhysicalLoadTransactionOperations.Instance, new FileSystemManagerHooks
            {
                LocalPublicationObserver = (phase, _) =>
                {
                    if (countPublications && phase == TrustedLocalPublicationPhase.Committed) committedPublications++;
                },
                BeforeCanonicalReadOpenAsync = path =>
                {
                    if (faultArmed && path == context["faultArtifact"]?.GetValue<string>())
                    {
                        faultHits++;
                        throw fault;
                    }
                    return Task.CompletedTask;
                }
            });
        var runtime = CreateGameEngineRuntime(files, actualContinue ? menuInput : cancelWait || terminalDisagreement ? cancelInput : new QueuedConsoleInputSource([]),
            settings => { InertRealmSettings(settings); settings.GmBridgeAutoStart = false;
                settings.AutosaveIntervalTurns = 0; settings.MortalIndependentReviewerEnabled = resumeEnabled; },
            new GameEngineSessionFinalizationHooks
            {
                ReviewOrdinaryLivingWorldAuditAsync = resumeEnabled ? packet =>
                {
                    reviews++;
                    return Task.FromResult<MortalTurnAuditResult?>(new(MortalTurnAuditVerdict.Fail, packet.Digest, [], "Cold owner must not re-review published mechanics."));
                } : null,
                BeforeBoundTerminalSignalCaptureAsync = missingReady ? InjectReadyChangeAsync : null,
                AtCheckpointAsync = async checkpoint =>
                {
                    if (checkpoint is SessionFinalizationCheckpoint.AcceptedOutcomeValidatedBeforeMaterialization or
                        SessionFinalizationCheckpoint.LateOutcomeValidatedBeforeMaterialization or
                        SessionFinalizationCheckpoint.OrdinaryHeldFinalizedPresentationBeforeStoryPublication)
                        acceptedCheckpoints++;
                    if (checkpoint == (cancelWait ? SessionFinalizationCheckpoint.TerminalWaitStarted : useWait ?
                            SessionFinalizationCheckpoint.TerminalSignalSnapshotCapturedBeforeResolution :
                            SessionFinalizationCheckpoint.LateTerminalAndIdleOperationBound)) terminalEntries++;
                    if (cancelWait && checkpoint == SessionFinalizationCheckpoint.TerminalSignalInspectionLeaseAcquired)
                        await cancelInput.EscapeRead.WaitAsync(TimeSpan.FromSeconds(5));
                    if (injectChangedReady && !missingReady && checkpoint == SessionFinalizationCheckpoint.TerminalWaitStarted)
                        await InjectReadyChangeAsync();
                    if (terminalDisagreement && checkpoint == SessionFinalizationCheckpoint.TerminalSignalSnapshotCapturedBeforeResolution)
                    {
                        if (storageFault) faultArmed = true;
                        cancelInput.Arm(); // only a downstream repair wait, never the original ready wait
                    }
                }
            }, logger: logger);
        bool prerequisitesValidated = false, actualCallerEntered = false;
        bool? firstHeld = null, secondHeld = null, firstStopped = null, secondStopped = null;
        Exception? failure = null;
        try
        {
            Assert.NotEqual(Environment.ProcessId, context["parentProcessId"]!.GetValue<int>());
            AssertMortalArchiveChildBinaries(context);
            PendingTurnSnapshotReadAuthority original;
            await using (var lease = await files.AcquireCanonicalWriteLeaseAsync())
            {
                var generation = Assert.IsType<string>(files.ReadExistingSessionGeneration(lease));
                Assert.Equal(context["generation"]!.GetValue<string>(), generation);
                var read = PendingTurnSnapshotReader.ReadCurrent(files, lease, GuaranteedNativeSnapshotPaths);
                Assert.True(read.Success, DescribeValidationIssues(read.Issues));
                original = Assert.IsType<PendingTurnSnapshotReadAuthority>(read.Snapshot);
                Assert.Equal(context["sessionId"]!.GetValue<string>(), original.SessionId);
                Assert.Equal(context["requestId"]!.GetValue<string>(), original.RequestId);
                Assert.Equal(context["snapshotToken"]!.GetValue<string>(), original.SnapshotToken);
                Assert.Equal(42, original.TurnNumber);
                Assert.Equal("mortal_world", original.Realm);
                Assert.False(AcceptedMechanicsPlanAuthority.HasValidated(files, lease));
                before = await CaptureConfirmedClaimReadImagesAsync(files, lease);
                Assert.True(JsonNode.DeepEquals(context["beforeDigests"], JsonSerializer.SerializeToNode(MortalArchiveDigests(before))));
                Assert.False(before.ContainsKey(AcceptedMechanicsPlan.WoundCommandPath));
                var historyPath = WoundHistoryState.HistoryPath;
                var old = WoundHistoryState.Parse(CanonicalJsonUtf8.DecodeOneOptionalBom(original.ReadRequiredBytes(historyPath)), historyPath);
                var current = WoundHistoryState.Parse(CanonicalJsonUtf8.DecodeOneOptionalBom(Assert.IsType<byte[]>(before[historyPath])), historyPath);
                Assert.True(old.IsValid); Assert.True(current.IsValid);
                Assert.Single(old.State!.Transitions);
                Assert.Equal(2, current.State!.Transitions.Count);
                var treatment = Assert.Single(current.State.Transitions, row => row.TreatmentResult is not null);
                var request = treatment.TreatmentResult!.Request;
                Assert.Equal(context["fingerprint"]!.GetValue<string>(), request.RequestFingerprint);
                Assert.Equal("guaranteed", request.Mode);
                Assert.Equal(original.SessionId, request.Coordinates.SessionId);
                Assert.Equal(generation, request.Coordinates.SessionGeneration);
                Assert.Equal(original.RequestId, request.Coordinates.RequestId);
                Assert.Equal(original.SnapshotToken, request.Coordinates.SnapshotToken);
                Assert.Equal(original.TurnNumber, request.Coordinates.Turn);
                Assert.DoesNotContain(old.State.Transitions, row => row.OperationKey == treatment.OperationKey);
            }
            Assert.Equal(0m, await ReadGuaranteedNativeEnergyAsync(files));
            Assert.Equal(1, CountHeldTreatmentEnergySpends(await ReadTreatmentResourceHistoryAsync(files)));
            Assert.Equal(resumeEnabled, StateManager.PrepareLocalLoadSettings(await files.ReadFileBytesAsync("config.json")).MortalIndependentReviewerEnabled);
            if (!actualContinue)
            {
                await runtime.StateManager.RefreshGameStateAsync();
                runtime.GameLoop.SetSession(original.SessionId, 41);
            }
            await using (var lease = await files.AcquireCanonicalWriteLeaseAsync())
                await AssertConfirmedClaimReadImagesAsync(files, lease, before);
            prerequisitesValidated = true;
            countPublications = true;
            actualCallerEntered = true;
            if (!actualContinue) SetPrivateField(runtime.Engine, "_inGame", true);
            if (storageFault)
            {
                try
                {
                    var observed = await Record.ExceptionAsync(async () => { await RunActualAsync(); });
                    faultPropagatedSameInstance = ReferenceEquals(fault, observed);
                }
                finally { faultArmed = false; cancelInput.Disarm(); }
            }
            else firstHeld = await RunActualAsync();
            firstStopped = !GetPrivateFieldValue<bool>(runtime.Engine, "_inGame");
            await using (var lease = await files.AcquireCanonicalWriteLeaseAsync())
                afterFirst = await CaptureConfirmedClaimReadImagesAsync(files, lease);
            // Never deliberately invoke the terminal a second time on already
            // destroyed evidence: GREEN must reach both on identical original bytes.
            if (!injectChangedReady && !actualContinue && CompareColdImages(before, afterFirst).Length == 0 && runtime.GameLoop.TurnNumber == 41)
            {
                SetPrivateField(runtime.Engine, "_inGame", true);
                secondHeld = await RunActualAsync();
                secondStopped = !GetPrivateFieldValue<bool>(runtime.Engine, "_inGame");
                await using var lease = await files.AcquireCanonicalWriteLeaseAsync();
                afterSecond = await CaptureConfirmedClaimReadImagesAsync(files, lease);
            }
        }
        catch (Exception error) { failure = error; }
        finally
        {
            countPublications = false;
            await runtime.AudioService.DisposeAsync();
            await File.WriteAllTextAsync(output, JsonSerializer.Serialize(new
            {
                processId = Environment.ProcessId, mode, prerequisitesValidated, actualCallerEntered, injectionObserved,
                faultHits, faultPropagatedSameInstance, firstHeld, secondHeld,
                menuInputReads = menuInput.Reads + menuConsoleReads,
                unreviewedProseRendered = menuOutput.Contains("Unreviewed late claim", StringComparison.Ordinal),
                firstStopped, secondStopped, terminalEntries, diagnostics = logger.Describe(),
                actualTurn = runtime.GameLoop.TurnNumber, actualSession = runtime.GameLoop.SessionId, reviews, acceptedCheckpoints, committedPublications,
                failure = failure?.ToString(), changedFirst = before is null || afterFirst is null ? null :
                    CompareColdImages(expectedAfterInjection ?? before, afterFirst),
                changedSecond = before is null || afterSecond is null ? null : CompareColdImages(before, afterSecond),
                BinaryPins = MortalArchiveBinaryPins(), LoadedDependencies = MortalArchiveLoadedDependencyBindings()
            }));
        }

        async Task InjectReadyChangeAsync()
        {
            Assert.False(injectionObserved);
            await using var lease = await files.AcquireCanonicalWriteLeaseAsync();
            var beforeInjection = Assert.IsType<Dictionary<string, byte[]?>>(before);
            await AssertConfirmedClaimReadImagesAsync(files, lease, beforeInjection);
            expectedAfterInjection = new Dictionary<string, byte[]?>(beforeInjection, StringComparer.Ordinal);
            countPublications = false; // only the intentional external Ready change
            try
            {
                foreach (var (path, value) in context["injectedReadyChanges"]!.AsObject())
                {
                    Assert.Contains(path, new[] { "ready/turn_complete.json", "ready/turn_error.json" });
                    if (value is null)
                    {
                        Assert.True(expectedAfterInjection.Remove(path));
                        files.DeleteFile(lease, path);
                    }
                    else
                    {
                        var altered = Convert.FromBase64String(value.GetValue<string>());
                        await files.WriteFileAtomicBytesAsync(lease, path, altered);
                        expectedAfterInjection[path] = altered;
                    }
                }
            }
            finally { countPublications = true; }
            await AssertConfirmedClaimReadImagesAsync(files, lease, expectedAfterInjection);
            injectionObserved = true;
        }

        async Task<bool> RunActualAsync()
        {
            if (actualContinue)
            {
                var previousConsole = Spectre.Console.AnsiConsole.Console;
                using var console = new LoadMenuAnsiConsole(_ =>
                    throw new InvalidOperationException("Actual Continue unexpectedly requested rendered UI input."));
                Spectre.Console.AnsiConsole.Console = console;
                try
                {
                    await InvokePrivateTaskAsync(runtime.Engine, "ContinueCurrentSessionFlow");
                    return !GetPrivateFieldValue<bool>(runtime.Engine, "_inGame");
                }
                finally
                {
                    menuOutput = console.Output;
                    menuConsoleReads = console.Reads;
                    Spectre.Console.AnsiConsole.Console = previousConsole;
                }
            }
            if (cancelWait) cancelInput.Arm();
            var held = useRawWait ? !await InvokePrivateAsync<bool>(runtime.Engine, "WaitForGmResponseRaw") :
                useWait ? !await runtime.Engine.WaitForGmResponse() :
                await InvokePrivateAsync<bool>(runtime.Engine, "ProcessLateTerminalAndIdleTransitionsForCurrentSessionAsync");
            if (cancelWait) cancelInput.AssertCompleted();
            if (terminalDisagreement) cancelInput.Disarm();
            return held;
        }
    }

    private sealed class NoMenuGameplayInput : IConsoleInputSource
    {
        public int Reads { get; private set; }
        public bool IsScripted => true;
        public bool KeyAvailable => false;
        public ConsoleKeyInfo ReadKey(bool intercept = true)
        {
            Reads++;
            throw new InvalidOperationException("Actual Continue unexpectedly requested a key.");
        }
        public string? ReadLine()
        {
            Reads++;
            throw new InvalidOperationException("Actual Continue unexpectedly requested a player action.");
        }
        public void AssertCompleted() => Assert.Equal(0, Reads);
    }

    private sealed class ColdWaitEscapeInput : IConsoleInputSource
    {
        private int _armed;
        private ConsoleKey _key = ConsoleKey.Escape;
        private TaskCompletionSource _escape = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool IsScripted => true;
        public bool KeyAvailable => Volatile.Read(ref _armed) != 0;
        public Task EscapeRead => _escape.Task;
        public void Arm(ConsoleKey key = ConsoleKey.Escape)
        {
            _key = key;
            _escape = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Volatile.Write(ref _armed, 1);
        }
        public void Disarm() => Volatile.Write(ref _armed, 0);
        public ConsoleKeyInfo ReadKey(bool intercept = true)
        {
            Assert.Equal(1, Interlocked.Exchange(ref _armed, 0));
            _escape.TrySetResult();
            return Key(_key);
        }
        public string? ReadLine() => throw new InvalidOperationException("A held cold wait must not ask for a new action.");
        public void AssertCompleted()
        {
            Assert.Equal(0, Volatile.Read(ref _armed));
            Assert.True(EscapeRead.IsCompletedSuccessfully);
        }
    }

    private static string[] CompareColdImages(IReadOnlyDictionary<string, byte[]?> before, IReadOnlyDictionary<string, byte[]?> after) =>
        before.Keys.Union(after.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal)
            .Where(path => !before.TryGetValue(path, out var left) || !after.TryGetValue(path, out var right) ||
                (left is null) != (right is null) || left is not null && !left.AsSpan().SequenceEqual(right))
            .ToArray();
}
