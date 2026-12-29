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
        MortalTurnAuditPacket? reviewedPacket = null;
        await RunJointCompletionControlAsync(false, useLiveCaller: true,
            reviewAuditResult: async packet =>
            {
                reviewed++;
                reviewedPacket = packet;
                Assert.Equal(0, settled);
                var identity = JsonNode.Parse(packet.InputJson)!.AsObject();
                Assert.Equal(43, identity["turn"]!.GetValue<int>());
                Assert.Contains(packet.Documents, document => document.Role == "narrative");
                Assert.Contains(packet.Documents, document => document.Role == "original");
                Assert.Contains(packet.Documents, document => document.Role == "candidate");
                // The actual callback can acquire a new physical lease. The
                // old preview reservation has already closed.
                await using var lease = await _fs.AcquireCanonicalWriteLeaseAsync();
                var map = MortalLocationMaterializationContract.WorldMapPath;
                var clock = MortalLivingWorldSource.WorldTimePath;
                var read = PendingTurnSnapshotReader.ReadCurrent(_fs, lease, [map, clock]);
                Assert.True(read.Success);
                foreach (var path in new[] { map, clock })
                {
                    var original = Assert.Single(packet.Documents, doc => doc.Id == "original:" + path);
                    Assert.Equal(CanonicalJsonUtf8.DecodeOneOptionalBom(read.Snapshot!.ReadRequiredBytes(path)), original.Text);
                }
                return new MortalTurnAuditResult(MortalTurnAuditVerdict.Pass, packet.Digest, [], string.Empty);
            },
            observeSettledCommonPlan: plan =>
            {
                Assert.NotNull(plan);
                settled++;
                reviewedBeforeSettlement = reviewed == 1;
                var packet = Assert.IsType<MortalTurnAuditPacket>(reviewedPacket);
                var inventory = JsonNode.Parse(Assert.Single(packet.Documents, doc => doc.Id == "joint.presence").Text)!
                    ["files"]!.AsObject();
                foreach (var pair in inventory)
                {
                    if (pair.Value?["phase"]?.GetValue<string>() != "projected-common-publication") continue;
                    var path = pair.Value["path"]!.GetValue<string>();
                    var physical = _fs.ResolvePath(path);
                    var exists = File.Exists(physical);
                    Assert.Equal(pair.Value["present"]!.GetValue<bool>(), exists);
                    if (exists)
                        Assert.Equal(pair.Value["sha256"]!.GetValue<string>(),
                            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(physical))).ToLowerInvariant());
                }
            });
        Assert.Equal(1, settled);
        Assert.Equal(1, reviewed);
        Assert.True(reviewedBeforeSettlement);
    }

    [Fact]
    public Task GuaranteedTreatment_SelectedJointUnavailableReviewHoldsWithoutPublication() =>
        AssertSelectedJointUnapprovedReviewHoldsAsync("unavailable");

    [Fact]
    public Task GuaranteedTreatment_SelectedJointWrongDigestHoldsWithoutPublication() =>
        AssertSelectedJointUnapprovedReviewHoldsAsync("wrong-digest");

    [Fact]
    public Task GuaranteedTreatment_SelectedJointFailedReviewHoldsWithoutPublication() =>
        AssertSelectedJointUnapprovedReviewHoldsAsync("fail");

    [Fact]
    public Task GuaranteedTreatment_SelectedJointNarrativeDriftHoldsWithoutPublication() =>
        AssertSelectedJointUnapprovedReviewHoldsAsync("narrative-drift");

    private async Task AssertSelectedJointUnapprovedReviewHoldsAsync(string mode)
    {
        var reviewed = 0;
        var settled = 0;
        var held = false;
        var paths = new[] { QteStoryPath, ResourceMaterializationContract.StatePath,
            ResourceMaterializationContract.HistoryPath, WoundCarrierCatalog.PlayerPath,
            WoundIdentityState.StatePath, WoundHistoryState.HistoryPath, ProgressionScheduleService.SchedulePath,
            "input/turn_request.json", LiveTurnPreparationService.PendingTurnSnapshotManifestPath };
        byte[]? ReadPhysical(string path) => File.Exists(_fs.ResolvePath(path))
            ? File.ReadAllBytes(_fs.ResolvePath(path)) : null;
        Dictionary<string, byte[]?>? atReview = null;
        byte[]? changedNarrative = null;
        bool callbackReturned = false;
        await RunJointCompletionControlAsync(false, useLiveCaller: true,
            reviewAuditResult: async packet =>
            {
                reviewed++;
                Assert.Equal(0, settled);
                atReview = paths.ToDictionary(path => path, ReadPhysical, StringComparer.Ordinal);
                if (mode == "narrative-drift")
                {
                    await using var lease = await _fs.AcquireCanonicalWriteLeaseAsync();
                    var path = "output/narrative_response.json";
                    var original = Assert.IsType<byte[]>(await _fs.ReadFileBytesAsync(lease, path));
                    var body = JsonNode.Parse(CanonicalJsonUtf8.DecodeOneOptionalBom(original))!.AsObject();
                    body["response"] = body["response"]!.GetValue<string>() + " Переправа больше не проходима.";
                    await _fs.WriteFileAtomicAsync(lease, path, body.ToJsonString());
                    changedNarrative = Assert.IsType<byte[]>(await _fs.ReadFileBytesAsync(lease, path));
                    Assert.False(original.AsSpan().SequenceEqual(changedNarrative));
                }
                callbackReturned = true;
                return mode == "unavailable" ? null : new MortalTurnAuditResult(
                    mode == "fail" ? MortalTurnAuditVerdict.Fail : MortalTurnAuditVerdict.Pass,
                    mode == "wrong-digest" ? new string('0', 64) : packet.Digest, [], string.Empty);
            },
            observeSettledCommonPlan: _ => settled++,
            observeAuditHold: (engine, turn, failure) =>
            {
                Assert.Null(failure);
                Assert.Equal(42, turn);
                Assert.Equal(1, reviewed);
                Assert.True(callbackReturned);
                Assert.Equal(0, settled);
                Assert.NotNull(atReview);
                foreach (var pair in atReview) Assert.Equal(pair.Value, ReadPhysical(pair.Key));
                if (mode == "narrative-drift")
                {
                    Assert.NotNull(changedNarrative);
                    Assert.Equal(changedNarrative, ReadPhysical("output/narrative_response.json"));
                    var observation = engine.CaptureMortalJointRuntimeObservation();
                    Assert.Equal("PublicationUncertain", observation.CanonicalDisposition);
                    Assert.NotNull(observation.Issues);
                    Assert.DoesNotContain(observation.Issues, issue =>
                        issue.Message.Contains("joint_audit_review_not_approved", StringComparison.Ordinal));
                }
                held = true;
            });
        Assert.True(held);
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
