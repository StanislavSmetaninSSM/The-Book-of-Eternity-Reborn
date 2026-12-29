using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text;
using BookOfEternityClient.Core;
using BookOfEternityClient.IO;
using BookOfEternityClient.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed partial class GameEngineTurnLifecycleTests
{
    [Fact]
    public Task GuaranteedTreatment_SelectedJointInterruptedBeforeReviewCannotOptOutOnNewOwner() =>
        AssertInterruptedSelectedJointPreferenceAsync(true);

    [Fact]
    public Task GuaranteedTreatment_AlwaysDisabledJointInterruptedBeforeReviewResumes() =>
        AssertInterruptedSelectedJointPreferenceAsync(false);

    [Fact]
    public Task GuaranteedTreatment_SelectedJointInterruptedBeforeReviewFreshEnabledOwnerReviewsAndResumes() =>
        AssertInterruptedSelectedJointPreferenceAsync(true, resumeEnabled: true);

    [Fact]
    public Task GuaranteedTreatment_ResumedSelectedJointFailedReviewPreservesPublishedOriginal() =>
        AssertInterruptedSelectedJointPreferenceAsync(true, resumeEnabled: true, resumeMode: "fail");

    [Fact]
    public Task GuaranteedTreatment_ResumedSelectedJointNarrativeDriftPreservesPublishedOriginal() =>
        AssertInterruptedSelectedJointPreferenceAsync(true, resumeEnabled: true, resumeMode: "narrative-drift");

    private async Task AssertInterruptedSelectedJointPreferenceAsync(bool initiallyEnabled, bool resumeEnabled = false,
        string resumeMode = "pass")
    {
        Assert.False(resumeEnabled && !initiallyEnabled);
        var cuts = 0;
        var originalSettlements = 0;
        string? session = null;
        string? request = null;
        string? snapshotToken = null;
        Dictionary<string, byte[]?>? atCut = null;
        var protectedPaths = new[] { QteStoryPath, ResourceMaterializationContract.StatePath,
            ResourceMaterializationContract.HistoryPath, WoundCarrierCatalog.PlayerPath,
            WoundIdentityState.StatePath, WoundHistoryState.HistoryPath, ProgressionScheduleService.SchedulePath,
            "input/turn_request.json", LiveTurnPreparationService.PendingTurnSnapshotManifestPath,
            WoundAcceptedTurnSnapshotContract.PendingResolutionPath, MortalJointInterfacePublication.InterfacePath,
            MortalQteDecisionPublication.StatePath };
        bool recovered = false;
        var stop = new InvalidDataException("test cut after actual interface publication before review preview");
        await RunJointCompletionControlAsync(false, useLiveCaller: true,
            actualReviewerPreference: initiallyEnabled,
            auditLifecycleObserver: async (engine, _) =>
            {
                cuts++;
                Assert.Equal(0, originalSettlements);
                await using var lease = await _fs.AcquireCanonicalWriteLeaseAsync();
                var original = MortalQteWoundOpportunityProjection.ReadSnapshot(_fs, lease);
                Assert.Equal(43, original.TurnNumber);
                session = original.SessionId;
                request = original.RequestId;
                snapshotToken = original.SnapshotToken;
                atCut = new(StringComparer.Ordinal);
                foreach (var path in protectedPaths) atCut[path] = await _fs.ReadFileBytesAsync(lease, path);
                var pending = ParseJsonObjectBytes(Assert.IsType<byte[]>(atCut[WoundAcceptedTurnSnapshotContract.PendingResolutionPath]));
                var record = MortalJointInterfacePublication.Read(JsonSerializer.SerializeToElement(
                    pending[MortalJointInterfacePublication.PendingField]));
                Assert.Equal("Published", record.State);
                Assert.Equal(initiallyEnabled, record.ReviewRequired);
                Assert.False(record.HasErrors);
                Assert.Equal(record.AfterBytes, atCut[MortalJointInterfacePublication.InterfacePath]);
                throw stop; // before any projected digest/reviewer invocation
            },
            observeSettledCommonPlan: _ => originalSettlements++,
            observeInterruptedAuditAsync: async (_, turn, failure) =>
            {
                Assert.Equal(1, cuts);
                Assert.Equal(0, originalSettlements);
                Assert.Equal(42, turn);
                Assert.NotNull(atCut);
                Assert.NotNull(session);
                if (failure is not null) Assert.Same(stop, failure);
                // No reused engine/lease/delegate. Save the opposite local
                // setting separately; the exact pending original stays put.
                var files = new FileSystemManager(_rootPath, NullLogger<FileSystemManager>.Instance,
                    PhysicalLoadTransactionOperations.Instance);
                var entered = false;
                var reviewed = 0;
                var freshSettled = 0;
                MortalTurnAuditPacket? reviewedPacket = null;
                byte[]? changedNarrative = null;
                bool callbackReturned = false;
                var logger = new SpiritualLifecycleTestLogger();
                var fresh = CreateGameEngineRuntime(files, new QueuedConsoleInputSource([]),
                    settings =>
                    {
                        InertRealmSettings(settings);
                        settings.AutosaveIntervalTurns = 0;
                        settings.MortalIndependentReviewerEnabled = resumeEnabled;
                    }, logger: logger, finalizationHooks: new GameEngineSessionFinalizationHooks
                    {
                        AtCheckpointAsync = checkpoint =>
                        {
                            if (checkpoint == SessionFinalizationCheckpoint.LateTerminalAndIdleOperationBound)
                                entered = true;
                            if (resumeEnabled && checkpoint == SessionFinalizationCheckpoint.MortalJointCommonReadbackSettledBeforeProgression)
                            {
                                freshSettled++;
                                Assert.Equal(1, reviewed);
                                var packet = Assert.IsType<MortalTurnAuditPacket>(reviewedPacket);
                                var inventory = JsonNode.Parse(Assert.Single(packet.Documents, doc => doc.Id == "joint.presence").Text)!
                                    ["files"]!.AsObject();
                                foreach (var pair in inventory)
                                {
                                    if (pair.Value?["phase"]?.GetValue<string>() != "projected-common-publication") continue;
                                    var physical = files.ResolvePath(pair.Value["path"]!.GetValue<string>());
                                    var exists = File.Exists(physical);
                                    Assert.Equal(pair.Value["present"]!.GetValue<bool>(), exists);
                                    if (exists) Assert.Equal(pair.Value["sha256"]!.GetValue<string>(),
                                        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(physical))).ToLowerInvariant());
                                }
                            }
                            return Task.CompletedTask;
                        },
                        ReviewOrdinaryLivingWorldAuditAsync = resumeEnabled ? async packet =>
                        {
                            reviewed++;
                            Assert.Equal(0, freshSettled);
                            reviewedPacket = packet;
                            var identity = JsonNode.Parse(packet.InputJson)!.AsObject();
                            Assert.Equal(43, identity["turn"]!.GetValue<int>());
                            Assert.Contains(packet.Documents, document => document.Role == "narrative");
                            Assert.Contains(packet.Documents, document => document.Role == "original");
                            Assert.Contains(packet.Documents, document => document.Role == "candidate");
                            await using var reviewLease = await files.AcquireCanonicalWriteLeaseAsync();
                            var map = MortalLocationMaterializationContract.WorldMapPath;
                            var clock = MortalLivingWorldSource.WorldTimePath;
                            var read = PendingTurnSnapshotReader.ReadCurrent(files, reviewLease, [map, clock]);
                            Assert.True(read.Success);
                            Assert.Equal(session, read.Snapshot!.SessionId);
                            Assert.Equal(request, read.Snapshot.RequestId);
                            Assert.Equal(snapshotToken, read.Snapshot.SnapshotToken);
                            foreach (var path in new[] { map, clock })
                            {
                                var original = Assert.Single(packet.Documents, doc => doc.Id == "original:" + path);
                                Assert.Equal(CanonicalJsonUtf8.DecodeOneOptionalBom(read.Snapshot.ReadRequiredBytes(path)), original.Text);
                            }
                            foreach (var path in protectedPaths.Take(7))
                                Assert.Equal(atCut[path], await files.ReadFileBytesAsync(reviewLease, path));
                            if (resumeMode == "narrative-drift")
                            {
                                const string path = "output/narrative_response.json";
                                var originalBytes = Assert.IsType<byte[]>(await files.ReadFileBytesAsync(reviewLease, path));
                                var body = JsonNode.Parse(CanonicalJsonUtf8.DecodeOneOptionalBom(originalBytes))!.AsObject();
                                body["response"] = body["response"]!.GetValue<string>() + " Переправа больше не проходима.";
                                await files.WriteFileAtomicAsync(reviewLease, path, body.ToJsonString());
                                changedNarrative = Assert.IsType<byte[]>(await files.ReadFileBytesAsync(reviewLease, path));
                                Assert.False(originalBytes.AsSpan().SequenceEqual(changedNarrative));
                            }
                            callbackReturned = true;
                            return new MortalTurnAuditResult(resumeMode == "fail" ? MortalTurnAuditVerdict.Fail : MortalTurnAuditVerdict.Pass,
                                packet.Digest, [], string.Empty);
                        } : null
                    });
                await using var audio = fresh.AudioService;
                Assert.Equal(initiallyEnabled, StateManager.PrepareLocalLoadSettings(
                    await files.ReadFileBytesAsync("config.json")).MortalIndependentReviewerEnabled);
                foreach (var (path, bytes) in atCut)
                    Assert.Equal(bytes, await files.ReadFileBytesAsync(path));
                await fresh.StateManager.SaveSettingsAsync();
                Assert.Equal(resumeEnabled, StateManager.PrepareLocalLoadSettings(
                    await files.ReadFileBytesAsync("config.json")).MortalIndependentReviewerEnabled);
                if (!resumeEnabled) fresh.GameLoop.SetSession(session, 42);
                await using (var lease = await files.AcquireCanonicalWriteLeaseAsync())
                {
                    var reopened = MortalQteWoundOpportunityProjection.ReadSnapshot(files, lease);
                    Assert.Equal(session, reopened.SessionId);
                    Assert.Equal(request, reopened.RequestId);
                    Assert.Equal(snapshotToken, reopened.SnapshotToken);
                    Assert.Equal(43, reopened.TurnNumber);
                    await fresh.StateManager.RefreshGameStateReadOnlyAsync(lease);
                }
                Assert.Equal(42, fresh.StateManager.CurrentState.TurnNumber);
                if (resumeEnabled)
                {
                    await fresh.Engine.BindCurrentSessionRuntimeFromRefreshedStateAsync();
                    Assert.Equal(session, fresh.GameLoop.SessionId);
                    Assert.Equal(42, fresh.GameLoop.TurnNumber);
                }
                var initial = fresh.Engine.CaptureMortalJointRuntimeObservation();
                Assert.False(initial.CheckpointPresent);
                Assert.False(initial.ReadyPresent);
                var handled = await fresh.Engine.ProcessLateTerminalAndIdleTransitionsForCurrentSessionAsync();
                var actualTurn = fresh.GameLoop.TurnNumber;
                var after = fresh.Engine.CaptureMortalJointRuntimeObservation();
                WritePhysicalInjuryDiagnostic("joint_review_preference_new_owner_actual_outcome",
                    new { initiallyEnabled, resumeEnabled, resumeMode, entered, handled, actualTurn, reviewed, freshSettled, after.CheckpointPresent, after.CanonicalDisposition,
                        after.Issues, EngineDiagnostics = logger.Describe() });
                Assert.True(entered);
                // The late owner returns true only when held, not when it
                // successfully completes and normal interaction can resume.
                if (resumeEnabled && resumeMode != "pass")
                {
                    Assert.Equal(1, reviewed);
                    Assert.True(callbackReturned);
                    Assert.Equal(0, freshSettled);
                    Assert.Equal(42, actualTurn);
                    Assert.True(handled);
                    foreach (var (path, bytes) in atCut)
                        Assert.Equal(bytes, await files.ReadFileBytesAsync(path));
                    Assert.False(File.Exists(files.MortalJointCleanupReceiptPath));
                    if (resumeMode == "fail")
                        Assert.Contains("joint_audit_review_not_approved", logger.Describe(), StringComparison.Ordinal);
                    else
                    {
                        Assert.NotNull(changedNarrative);
                        Assert.Equal(changedNarrative, await files.ReadFileBytesAsync("output/narrative_response.json"));
                        Assert.Equal("PublicationUncertain", after.CanonicalDisposition);
                        // Existing exact scene/correction admission catches this
                        // changed scene BEFORE any projected candidate can be
                        // rebuilt. It is not an unapproved verdict or a bypass.
                        Assert.NotNull(after.Issues);
                        Assert.Contains(after.Issues, issue => issue.Code == "mortal_joint_repair_admission_refused" &&
                            issue.Message == "Only the packet-authorized severity leaf may change; the scene remains exact except timestamp.");
                    }
                }
                else if (resumeEnabled)
                {
                    Assert.Equal(1, reviewed);
                    Assert.True(callbackReturned);
                    Assert.Equal(1, freshSettled);
                    Assert.Equal(43, actualTurn);
                    Assert.False(handled);
                    Assert.Contains("Joint story and runtime turn 43 completed once", logger.Describe(), StringComparison.Ordinal);
                    var story = Assert.IsType<byte[]>(await files.ReadFileBytesAsync(QteStoryPath));
                    var prefix = atCut[QteStoryPath] ?? [];
                    Assert.True(story.AsSpan().StartsWith(prefix));
                    var suffix = Encoding.UTF8.GetString(story[prefix.Length..]).Split('\n', StringSplitOptions.RemoveEmptyEntries);
                    Assert.Equal(43, JsonNode.Parse(Assert.Single(suffix))!["turn"]!.GetValue<int>());
                    Assert.Null(await files.ReadFileBytesAsync("input/turn_request.json"));
                    Assert.False(File.Exists(files.MortalJointCleanupReceiptPath));
                }
                else if (initiallyEnabled)
                {
                    Assert.Equal(42, actualTurn);
                    Assert.True(handled);
                    Assert.Contains("joint_audit_selected_resume_requires_current_review", logger.Describe(), StringComparison.Ordinal);
                    foreach (var (path, bytes) in atCut)
                        Assert.Equal(bytes, await files.ReadFileBytesAsync(path));
                }
                else
                {
                    Assert.Equal(43, actualTurn);
                    Assert.False(handled);
                    Assert.Contains("Joint story and runtime turn 43 completed once", logger.Describe(), StringComparison.Ordinal);
                    var story = await files.ReadFileBytesAsync(QteStoryPath);
                    Assert.NotNull(story);
                    Assert.False((atCut[QteStoryPath] ?? []).AsSpan().SequenceEqual(story));
                    Assert.Null(await files.ReadFileBytesAsync("input/turn_request.json"));
                }
                recovered = true;
            });
        Assert.True(recovered);
    }
}
