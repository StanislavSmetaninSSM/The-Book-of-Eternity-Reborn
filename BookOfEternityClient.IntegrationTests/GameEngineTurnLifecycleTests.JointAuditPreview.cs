using System.Text.Json.Nodes;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed partial class GameEngineTurnLifecycleTests
{
    [Fact]
    public async Task GuaranteedTreatment_SelectedJointInvokesBoundReviewerBeforeCommonPublication()
    {
        var reviewed = 0;
        var settled = 0;
        var reviewedBeforeSettlement = false;
        await RunJointCompletionControlAsync(false, useLiveCaller: true,
            reviewAuditResult: packet =>
            {
                reviewed++;
                Assert.Equal(0, settled);
                var identity = JsonNode.Parse(packet.InputJson)!.AsObject();
                Assert.Equal(43, identity["turn"]!.GetValue<int>());
                Assert.Contains(packet.Documents, document => document.Role == "narrative");
                Assert.Contains(packet.Documents, document => document.Role == "original");
                Assert.Contains(packet.Documents, document => document.Role == "candidate");
                return Task.FromResult<MortalTurnAuditResult?>(
                    new MortalTurnAuditResult(MortalTurnAuditVerdict.Pass, packet.Digest, [], string.Empty));
            },
            observeSettledCommonPlan: plan =>
            {
                Assert.NotNull(plan);
                settled++;
                reviewedBeforeSettlement = reviewed == 1;
            });
        Assert.Equal(1, settled);
        Assert.Equal(1, reviewed);
        Assert.True(reviewedBeforeSettlement);
    }

    [Fact]
    public async Task GuaranteedTreatment_AuditPreviewClosesAndFreshRebuildPublishesOnce()
    {
        var previews = new List<GameEngine.MortalJointAuditPreview>();
        var checkpointCount = 0;
        await RunJointCompletionControlAsync(false, useLiveCaller: true,
            auditLifecycleObserver: async (engine, _) =>
            {
                checkpointCount++;
                previews.Add(await engine.CaptureCurrentMortalJointAuditPreviewAsync());
                try { previews.Add(await engine.CaptureCurrentMortalJointAuditPreviewAsync()); }
                catch (GameEngine.MortalJointAuditCandidateChangedException mismatch)
                {
                    WritePhysicalInjuryDiagnostic("joint_audit_exact_rebuild_mismatch",
                        new { mismatch.Expected, mismatch.Actual });
                    throw;
                }
                Assert.Equal(previews[0], previews[1]);
            },
            observeSettledCommonPlan: plan =>
            {
                Assert.NotNull(plan);
                Assert.Equal(2, previews.Count);
                Assert.Equal(previews[0].InputFingerprint, plan.InputFingerprint);
                Assert.Equal(previews[0].PreparedPlanFingerprint, plan.PreparedPlanFingerprint);
            });
        Assert.Equal(1, checkpointCount);
        Assert.Equal(2, previews.Count);
    }

    [Theory]
    [InlineData("narrative")]
    [InlineData("state")]
    public async Task GuaranteedTreatment_AuditSourceDriftHoldsWithoutPublishing(string changed)
    {
        const string narrativePath = "output/narrative_response.json";
        const string achievementsPath = "game_state/meta/achievements.json";
        var protectedPaths = new[] { QteStoryPath, ResourceMaterializationContract.StatePath,
            ResourceMaterializationContract.HistoryPath, WoundCarrierCatalog.PlayerPath,
            WoundIdentityState.StatePath, WoundHistoryState.HistoryPath, ProgressionScheduleService.SchedulePath,
            "input/turn_request.json", LiveTurnPreparationService.PendingTurnSnapshotManifestPath };
        Dictionary<string, byte[]?>? atCut = null;
        var mutationCount = 0;
        var settled = 0;
        bool held = false;
        byte[]? changedBytes = null;
        var path = _fs.ResolvePath(changed == "narrative" ? narrativePath : achievementsPath);
        await RunJointCompletionControlAsync(false, useLiveCaller: true,
            auditLifecycleObserver: async (engine, _) =>
            {
                var preview = await engine.CaptureCurrentMortalJointAuditPreviewAsync();
                Assert.Contains(changed == "narrative" ? narrativePath : achievementsPath,
                    preview.NarrativeSourcesJson, StringComparison.Ordinal);
                atCut = protectedPaths.ToDictionary(p => p, ReadPhysical, StringComparer.Ordinal);
                var before = File.Exists(path) ? File.ReadAllText(path) : "{}";
                if (changed == "narrative")
                {
                    var doc = JsonNode.Parse(before)!.AsObject();
                    var prior = doc["response"]!.GetValue<string>();
                    doc["response"] = prior + " Переправа больше не проходима.";
                    File.WriteAllText(path, doc.ToJsonString());
                }
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    var doc = JsonNode.Parse(before)!.AsObject();
                    doc["achievementCount"] = 99;
                    File.WriteAllText(path, doc.ToJsonString());
                }
                changedBytes = File.ReadAllBytes(path);
                mutationCount++;
            },
            observeSettledCommonPlan: _ => settled++,
            observeAuditHold: (engine, turn, failure) =>
            {
                Assert.NotNull(atCut);
                Assert.Equal(1, mutationCount);
                Assert.Equal(42, turn);
                Assert.Equal(0, settled);
                Assert.Equal(changedBytes, File.ReadAllBytes(path));
                foreach (var (key, value) in atCut)
                    Assert.Equal(value, ReadPhysical(key));
                Assert.Null(failure);
                var result = engine.CaptureMortalJointRuntimeObservation();
                Assert.Equal("PublicationUncertain", result.CanonicalDisposition);
                Assert.True(result.CheckpointPresent);
                Assert.True(result.CorrectionReady);
                var refusal = Assert.Single(result.Issues!, issue => issue.Code == "mortal_joint_repair_admission_refused");
                Assert.Equal(changed == "narrative"
                    ? "joint_interface_ready_submitted_source_changed: " + narrativePath
                    : "joint_audit_candidate_changed: narrative", refusal.Message);
                held = true;
            });
        Assert.True(held);

        byte[]? ReadPhysical(string key)
        {
            var target = _fs.ResolvePath(key);
            return File.Exists(target) ? File.ReadAllBytes(target) : null;
        }
    }
}
