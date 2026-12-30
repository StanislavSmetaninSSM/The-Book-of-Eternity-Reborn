using System.Text.Json;
using System.Text.Json.Nodes;
using BookOfEternityClient.Services;

namespace BookOfEternityClient.Core;

public partial class GameEngine
{
    // These values come from the actual current prefix and effect input. They
    // are detached DATA, not a retained frame, reservation, factory, or lease.
    internal sealed record MortalJointAuditOwnerBinding(string SessionId, string RequestId,
        string ManifestHash, int Turn, string Generation, string GenerationBytes,
        string Checkpoint, long Iteration, long? ReadyOrdinal, string? ResumedInterfaceFingerprint = null);
    internal sealed record MortalJointAuditEffectData(MortalJointAuditOwnerBinding Owner,
        string EffectInputFingerprint, string AllocationsJson);

    // Detached comparison DATA only. Never grants publication authority.
    internal sealed record MortalJointAuditPreview(string InputFingerprint,
        string PreparedPlanFingerprint, string InventoryFingerprint,
        string SemanticCandidateJson, string NarrativeSourcesJson,
        string ProgressionBasisJson, string ProgressionInputFingerprint,
        MortalJointAuditEffectData EffectAllocations,
        string? ReviewDigest = null, int ReviewAttempt = 0, bool PagedHistory = false);

    internal sealed class MortalJointAuditCandidateChangedException(
        MortalJointAuditPreview expected, MortalJointAuditPreview actual)
        : IOException("joint_audit_candidate_changed: " + string.Join(",", new[]
        {
            expected.InputFingerprint == actual.InputFingerprint ? null : "input",
            expected.PreparedPlanFingerprint == actual.PreparedPlanFingerprint ? null : "prepared",
            expected.InventoryFingerprint == actual.InventoryFingerprint ? null : "inventory",
            expected.SemanticCandidateJson == actual.SemanticCandidateJson ? null : "semantic",
            expected.NarrativeSourcesJson == actual.NarrativeSourcesJson ? null : "narrative",
            expected.ProgressionBasisJson == actual.ProgressionBasisJson ? null : "progressionBasis",
            expected.ProgressionInputFingerprint == actual.ProgressionInputFingerprint ? null : "progressionIdentity",
            expected.EffectAllocations == actual.EffectAllocations ? null : "effectAllocations",
            expected.ReviewDigest == actual.ReviewDigest && expected.ReviewAttempt == actual.ReviewAttempt &&
                expected.PagedHistory == actual.PagedHistory ? null : "reviewPacket"
        }.Where(field => field is not null)))
    {
        internal MortalJointAuditPreview Expected { get; } = expected;
        internal MortalJointAuditPreview Actual { get; } = actual;
    }

    private MortalJointAuditPreview? _mortalJointAuditExpected;
    private string? _mortalJointAuditApprovedDigest;

    /// <summary>Captures the real candidate and releases every attempt capability before returning DATA.</summary>
    internal async Task<MortalJointAuditPreview> CaptureCurrentMortalJointAuditPreviewAsync() =>
        (await CaptureCurrentMortalJointAuditPreviewCoreAsync()).Preview;

    private async Task<(MortalJointAuditPreview Preview, MortalTurnAuditPacket? Packet)>
        CaptureCurrentMortalJointAuditPreviewCoreAsync(int reviewAttempt = 0, bool pagedHistory = false)
    {
        using var timing = _fs.MeasureOperation("MortalJointAudit.PreviewAndClose");
        if (_mortalJointPublicationAttempt is { Live: true } ||
            _mortalJointRepairCanonicalRefresh is not null || !_mortalJointRepairCorrectionReady ||
            _mortalJointRepairCheckpoint is not { UsesInterfacePublication: true } checkpoint)
            throw new InvalidDataException("joint_audit_preview_requires_current_live_unattempted_owner");
        // Each route uses its own actual owner; do not reconstruct live Ready
        // from an admitted resume or switch a live invocation to resume DATA.
        ValidatedPendingTurnSnapshotContext frame;
        if (IsCurrentMortalJointNarrativeResume(checkpoint))
            frame = _mortalJointResumedAuditOwner?.Frame ??
                throw new InvalidDataException("joint_audit_resumed_owner_missing");
        else
        {
            if (_mortalJointResumedAuditOwner is not null)
                throw new InvalidDataException("joint_audit_preview_requires_current_live_unattempted_owner");
            // Legal first guided delivery retains its actual ordinary completion;
            // only a repaired response has a consumed repair-ready observation.
            var actualFrame = checkpoint.IsFirstAcceptedGuided
                ? _mortalJointFirstCompletion?.Frame
                : _mortalJointInterfaceReady?.Frame;
            if (actualFrame is null)
                throw new InvalidDataException("joint_audit_preview_requires_current_live_unattempted_owner");
            frame = _mortalJointNarrativeInvocation?.GetActualFrame(JointNarrativeIssuer)
                as ValidatedPendingTurnSnapshotContext ?? actualFrame;
            if (!SameMortalJointOriginalFrame(actualFrame, frame, frame.TurnNumber))
                throw new InvalidDataException("joint_audit_preview_current_live_frame_changed");
        }
        MortalJointPublicationAttempt? attempt = null;
        MortalJointAuditPreview? data = null;
        MortalTurnAuditPacket? packet = null;
        try
        {
            using (var narrativeTiming = _fs.MeasureOperation("MortalJointAudit.RefreshNarrative"))
                await RefreshCurrentMortalJointAuditNarrativeAsync(frame);
            using var acquireTiming = _fs.MeasureOperation("MortalJointAudit.AcquirePreviewLease");
            await using (var lease = await _fs.AcquireCanonicalWriteLeaseAsync())
            {
                acquireTiming?.Dispose();
                RequireOrdinaryJointRepairLease(lease);
                using var sourceOperation = _fs.BeginSourceDataOperationIfNeeded();
                using var recoveryValidation = _fs.BeginRecoveryValidation(lease);
                using var intakeTiming = _fs.MeasureOperation("MortalJointAudit.InspectIntake");
                var intake = await InspectOrdinaryMortalJointRepairAsync(lease, frame, frame.TurnNumber);
                intakeTiming?.Dispose();
                if (intake.Disposition != MortalJointRepairRawDisposition.Owned)
                    throw new MortalJointPreparationRejectedException(intake.Issues);
                using (var currentTiming = _fs.MeasureOperation("MortalJointAudit.ValidateIntake"))
                    await intake.ValidateCurrentAsync(_fs, lease, frame.SessionId, frame.RequestId,
                        frame.Payload.ManifestPayloadHash, frame.TurnNumber);
                using var captureTiming = _fs.MeasureOperation("MortalJointAudit.ReadCapture");
                var capture = await ReadCurrentJointRejectedCaptureAsync(lease, checkpoint.ToJsonObject());
                captureTiming?.Dispose();
                attempt = BeginCurrentJointAttempt(lease, frame, capture);
                try
                {
                    var (preflight, effectAllocations) = await BuildCurrentMortalJointPreflightAsync(
                        lease, frame, capture, attempt, _normalizer.BindTo(lease), requestAuditEffectData: true);
                    using (var candidateTiming = _fs.MeasureOperation("MortalJointAudit.DetachCandidate"))
                        data = CaptureMortalJointAuditCandidate(preflight, effectAllocations);
                    if (reviewAttempt > 0)
                    {
                        using var packetTiming = _fs.MeasureOperation("MortalJointAudit.ProjectPacket");
                        packet = await CaptureProjectedJointAuditPacketAsync(lease, frame, preflight, reviewAttempt, pagedHistory);
                        data = data with { ReviewDigest = packet.Digest, ReviewAttempt = reviewAttempt, PagedHistory = pagedHistory };
                    }
                    if (_mortalJointAuditExpected is { } expected && data != expected)
                        throw new MortalJointAuditCandidateChangedException(expected, data);
                    using var recheckTiming = _fs.MeasureOperation("MortalJointAudit.FinalRechecks");
                    await preflight.Preparation.ValidateInventoryCurrentAsync(_fs, lease);
                    await RecheckMortalJointNarrativeBeforePreparationAsync(attempt, lease, frame);
                    await attempt.RecheckPreflightDebugPrefixAsync(JointAttemptIssuer, preflight);
                    recheckTiming?.Dispose();
                    // Closing the unattempted reservation performs fresh source reads.
                    // Complete the source operation only after that owner has closed.
                    using var closeTiming = _fs.MeasureOperation("MortalJointAudit.CloseAndSourceComplete");
                    CloseCurrentJointAttempt(attempt, lease);
                    if (attempt.CloseDisposition != "ClosedNoNativeAttempt" || attempt.Delegated)
                        throw new InvalidDataException("joint_audit_preview_unattempted_close_unavailable: " + attempt.CloseDisposition);
                    if (sourceOperation is not null) await sourceOperation.CompleteAsync();
                    lease.EnsureNoPendingLocalDecision();
                }
                catch
                {
                    CloseCurrentJointAttempt(attempt, lease);
                    throw;
                }
            }
        }
        catch (Exception error) when (error is not SessionReplacedException)
        {
            _mortalJointRepairCanonicalRefresh = new(MortalJointRepairPublicationDisposition.PublicationUncertain,
                null, error is MortalJointPreparationRejectedException rejected ? rejected.Issues : JointRepairAdmissionIssue(error.Message),
                Frame: frame);
            throw;
        }
        finally { attempt?.Expire(JointAttemptIssuer); _mortalJointResumedAuditOwner?.ReleasePass(); }
        // Both the real await-using release and expiry have returned successfully.
        _mortalJointAuditExpected = data ?? throw new InvalidDataException("joint_audit_preview_data_missing");
        return (_mortalJointAuditExpected, packet);
    }

    private async Task RefreshCurrentMortalJointAuditNarrativeAsync(ValidatedPendingTurnSnapshotContext frame)
    {
        if (_mortalJointResumedAuditOwner is not null)
        {
            await RefreshResumedJointAuditNarrativeAsync(frame);
            return;
        }
        MortalJointNarrativeInvocation invocation;
        await using (var lease = await _fs.AcquireCanonicalWriteLeaseAsync())
        {
            RequireOrdinaryJointRepairLease(lease);
            if (_mortalJointPublicationAttempt is { Live: true } ||
                _mortalJointRepairCheckpoint is not { UsesInterfacePublication: true } checkpoint ||
                IsCurrentMortalJointNarrativeResume(checkpoint) ||
                _mortalJointInterfacePreparationHeld ||
                _mortalJointInterfaceData is not { State: "Published", HasErrors: false } published)
                throw new InvalidDataException("joint_audit_fresh_n_requires_current_published_live_owner");
            RequireNoKnownMortalJointNarrativeHold(checkpoint);
            await RequireMortalJointInterfacePendingAsync(lease, published, frame);
            await RequirePublishedMortalJointLiveCompletionAsync(lease, checkpoint, frame, published);
            if (_mortalJointNarrativeInvocation is { } previous)
            {
                var previousFrame = (ValidatedPendingTurnSnapshotContext)previous.GetActualFrame(JointNarrativeIssuer);
                await RequireCurrentMortalJointNarrativeAsync(lease, previousFrame, null, beforeInterfacePreparation: false);
            }
            ExpireCurrentMortalJointNarrativeInvocation();
            var generation = _fs.ReadLocalGenerationSnapshot(lease);
            invocation = new(JointNarrativeIssuer, this, frame, lease.MainAdmission?.Parent,
                generation.Binding.Id ?? string.Empty, generation.Bytes);
            _mortalJointNarrativeInvocation = invocation;
            lease.EnsureNoPendingLocalDecision();
        }
        try
        {
            var pass = await _validator.ValidateMortalJointNarrativeReadOnlyPolicyPassAsync();
            invocation.Complete(JointNarrativeIssuer, pass);
            if (pass.Issues.Any(issue => issue.Severity == IssueSeverity.Error))
                throw new MortalJointPreparationRejectedException(pass.Issues);
        }
        catch
        {
            ExpireCurrentMortalJointNarrativeInvocation();
            _mortalJointNarrativeDisposition = "UnavailableAuditReadOnlyInvocationFault";
            throw;
        }
    }

    private async Task RequireCurrentMortalJointAuditCandidateAsync(
        FileSystemManager.CanonicalWriteLease lease, ValidatedPendingTurnSnapshotContext frame,
        CanonicalStateNormalizer.JointRepairPublicationPreflight preflight, MortalJointAuditEffectData? effectAllocations)
    {
        if (_mortalJointAuditExpected is not { } expected) return;
        var actual = CaptureMortalJointAuditCandidate(preflight, effectAllocations);
        if (expected.ReviewDigest is not null)
        {
            var packet = await CaptureProjectedJointAuditPacketAsync(lease, frame, preflight,
                expected.ReviewAttempt, expected.PagedHistory);
            actual = actual with { ReviewDigest = packet.Digest, ReviewAttempt = expected.ReviewAttempt, PagedHistory = expected.PagedHistory };
        }
        if (actual != expected) throw new MortalJointAuditCandidateChangedException(expected, actual);
    }

    private MortalJointAuditPreview CaptureMortalJointAuditCandidate(CanonicalStateNormalizer.JointRepairPublicationPreflight preflight,
        MortalJointAuditEffectData? effectAllocations)
    {
        ArgumentNullException.ThrowIfNull(effectAllocations);
        var plan = preflight.Validated.Plan;
        var semantic = new JsonObject
        {
            ["definitions"] = plan.DefinitionAfterImage, ["state"] = plan.StateAfterImage,
            ["history"] = plan.HistoryAfterImage, ["effectIdentity"] = plan.EffectIdentityAfterImage,
            ["woundIdentity"] = plan.WoundIdentityAfterImage, ["woundHistory"] = plan.WoundHistoryAfterImage,
            ["effects"] = JsonSerializer.SerializeToNode(plan.EffectCarrierAfterImages),
            ["owners"] = JsonSerializer.SerializeToNode(plan.OwnerCompanionAfterImages),
            ["wounds"] = JsonSerializer.SerializeToNode(plan.WoundCarrierAfterImages),
            ["pending"] = JsonSerializer.SerializeToNode(plan.PendingAfterImages),
            ["consumed"] = JsonSerializer.SerializeToNode(plan.ConsumedPaths.OrderBy(path => path, StringComparer.Ordinal))
        };
        return new(plan.InputFingerprint, plan.PreparedPlanFingerprint, preflight.Preparation.InventoryFingerprint,
            WoundAcceptedTurnFingerprintWriter.CanonicalJson(semantic),
            _mortalJointResumedAuditOwner is not null ? CaptureResumedJointAuditNarrativeData() :
                (_mortalJointNarrativeInvocation ?? throw new InvalidDataException("joint_audit_actual_n_missing"))
                    .CaptureAuditSourceData(JointNarrativeIssuer),
            WoundAcceptedTurnFingerprintWriter.CanonicalJson(plan.JointRepairCommonAuthority!.Progression.Inputs.ToDiagnosticJson()),
            plan.JointRepairCommonAuthority.Progression.Inputs.Fingerprint, effectAllocations);
    }
}
