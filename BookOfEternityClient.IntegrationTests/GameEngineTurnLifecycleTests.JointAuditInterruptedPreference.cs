using System.Text.Json;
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

    private async Task AssertInterruptedSelectedJointPreferenceAsync(bool initiallyEnabled)
    {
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
                var logger = new SpiritualLifecycleTestLogger();
                var fresh = CreateGameEngineRuntime(files, new QueuedConsoleInputSource([]),
                    settings =>
                    {
                        InertRealmSettings(settings);
                        settings.AutosaveIntervalTurns = 0;
                        settings.MortalIndependentReviewerEnabled = false;
                    }, logger: logger, finalizationHooks: new GameEngineSessionFinalizationHooks
                    {
                        AtCheckpointAsync = checkpoint =>
                        {
                            if (checkpoint == SessionFinalizationCheckpoint.LateTerminalAndIdleOperationBound)
                                entered = true;
                            return Task.CompletedTask;
                        }
                    });
                await using var audio = fresh.AudioService;
                Assert.Equal(initiallyEnabled, StateManager.PrepareLocalLoadSettings(
                    await files.ReadFileBytesAsync("config.json")).MortalIndependentReviewerEnabled);
                foreach (var (path, bytes) in atCut)
                    Assert.Equal(bytes, await files.ReadFileBytesAsync(path));
                await fresh.StateManager.SaveSettingsAsync();
                Assert.False(StateManager.PrepareLocalLoadSettings(
                    await files.ReadFileBytesAsync("config.json")).MortalIndependentReviewerEnabled);
                fresh.GameLoop.SetSession(session, 42);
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
                var initial = fresh.Engine.CaptureMortalJointRuntimeObservation();
                Assert.False(initial.CheckpointPresent);
                Assert.False(initial.ReadyPresent);
                var handled = await fresh.Engine.ProcessLateTerminalAndIdleTransitionsForCurrentSessionAsync();
                var actualTurn = fresh.GameLoop.TurnNumber;
                var after = fresh.Engine.CaptureMortalJointRuntimeObservation();
                WritePhysicalInjuryDiagnostic("joint_review_preference_new_owner_actual_outcome",
                    new { initiallyEnabled, entered, handled, actualTurn, after.CheckpointPresent, after.CanonicalDisposition,
                        after.Issues, EngineDiagnostics = logger.Describe() });
                Assert.True(entered);
                // The late owner returns true only when held, not when it
                // successfully completes and normal interaction can resume.
                if (initiallyEnabled)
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
