using System.Text.Json;
using BookOfEternityClient.Services;

namespace BookOfEternityClient.Core;

public partial class GameEngine
{
    // Current-only comparison DATA for an actually re-admitted Published I.
    // It is not the historical N invocation and cannot manufacture Ready, a
    // stage, an iteration, or the old reviewer's verdict.
    private sealed record ResumedJointAuditOwner(ValidatedPendingTurnSnapshotContext Frame,
        MortalJointInterfacePublication.Record Published, FileSystemManager.MainAdmission Main,
        string Generation, byte[] GenerationBytes)
    {
        internal ValidationService.NarrativePolicyPass? Pass { get; set; }
        internal void ReleasePass()
        {
            Pass?.Dispose();
            Pass = null;
        }
    }

    private ResumedJointAuditOwner? _mortalJointResumedAuditOwner;

    private async Task<ResumedJointAuditOwner> BeginResumedJointAuditOwnerAsync(ValidatedPendingTurnSnapshotContext frame,
        MortalJointInterfacePublication.Record published)
    {
        if (_mortalJointResumedAuditOwner is not null)
            throw new InvalidDataException("joint_audit_resumed_owner_already_active");
        await using var lease = await _fs.AcquireCanonicalWriteLeaseAsync();
        RequireOrdinaryJointRepairLease(lease);
        if (_mortalJointRepairCheckpoint is not { UsesInterfacePublication: true } checkpoint ||
            !IsCurrentMortalJointNarrativeResume(checkpoint) || !ReferenceEquals(published, _mortalJointInterfaceData) ||
            published.ReviewRequired != true || _mortalJointInterfaceReady is not null)
            throw new InvalidDataException("joint_audit_requires_current_selected_resume");
        await RequireMortalJointInterfacePendingAsync(lease, published, frame);
        var generation = _fs.ReadLocalGenerationSnapshot(lease);
        var main = lease.MainAdmission?.Parent ?? throw new InvalidDataException("joint_audit_resume_main_missing");
        return new(frame, published, main,
            generation.Binding.Id ?? throw new InvalidDataException("joint_audit_resume_generation_missing"),
            generation.Bytes?.ToArray() ?? throw new InvalidDataException("joint_audit_resume_generation_bytes_missing"));
    }

    private async Task RequireResumedJointAuditOwnerAsync(FileSystemManager.CanonicalWriteLease lease,
        ValidatedPendingTurnSnapshotContext frame, bool requirePass)
    {
        var owner = _mortalJointResumedAuditOwner ?? throw new InvalidDataException("joint_audit_resumed_owner_missing");
        RequireOrdinaryJointRepairLease(lease);
        var main = lease.MainAdmission ?? throw new InvalidDataException("joint_audit_resume_main_missing");
        main.Validate(lease);
        if (!ReferenceEquals(frame, owner.Frame) || owner.Main is not { Acquired: true, Closed: false } ||
            !main.SharesAccess(owner.Main) || _mortalJointRepairCheckpoint is not { UsesInterfacePublication: true } checkpoint ||
            !IsCurrentMortalJointNarrativeResume(checkpoint) || _mortalJointInterfaceReady is not null ||
            !ReferenceEquals(owner.Published, _mortalJointInterfaceData) || owner.Published.ReviewRequired != true)
            throw new InvalidDataException("joint_audit_resumed_owner_changed");
        using (FileSystemManager.SuppressValidationReuse())
        {
            var generation = _fs.ReadLocalGenerationSnapshot(lease);
            if (generation.Binding.Id != owner.Generation || generation.Bytes is null ||
                !generation.Bytes.AsSpan().SequenceEqual(owner.GenerationBytes))
                throw new InvalidDataException("joint_audit_resumed_generation_changed");
        }
        await RequireMortalJointInterfacePendingAsync(lease, owner.Published, frame);
        if (requirePass)
        {
            var pass = owner.Pass ?? throw new InvalidDataException("joint_audit_resumed_readonly_n_missing");
            pass.RequireIssuer(_validator);
            pass.RequireOriginalContext(frame.SessionId, frame.RequestId, frame.Payload.ManifestPayloadHash, frame.TurnNumber);
            // This pass actually read the already Published bytes; no historical
            // interface transition or old Ready ownership is consumed.
            await pass.RequireCurrentAsync(_fs, lease);
        }
        lease.EnsureNoPendingLocalDecision();
    }

    private async Task RefreshResumedJointAuditNarrativeAsync(ValidatedPendingTurnSnapshotContext frame)
    {
        var owner = _mortalJointResumedAuditOwner ?? throw new InvalidDataException("joint_audit_resumed_owner_missing");
        owner.ReleasePass();
        await using (var lease = await _fs.AcquireCanonicalWriteLeaseAsync())
            await RequireResumedJointAuditOwnerAsync(lease, frame, requirePass: false);
        var pass = await _validator.ValidateMortalJointNarrativeReadOnlyPolicyPassAsync();
        try
        {
            if (!ReferenceEquals(owner, _mortalJointResumedAuditOwner))
                throw new InvalidDataException("joint_audit_resumed_owner_changed");
            pass.RequireIssuer(_validator);
            if (pass.Issues.Any(issue => issue.Severity == IssueSeverity.Error))
                throw new MortalJointPreparationRejectedException(pass.Issues);
            owner.Pass = pass;
            await using var lease = await _fs.AcquireCanonicalWriteLeaseAsync();
            await RequireResumedJointAuditOwnerAsync(lease, frame, requirePass: true);
        }
        catch { owner.Pass = null; pass.Dispose(); throw; }
    }

    private string CaptureResumedJointAuditNarrativeData()
    {
        var pass = _mortalJointResumedAuditOwner?.Pass ??
            throw new InvalidDataException("joint_audit_resumed_readonly_n_missing");
        pass.RequireIssuer(_validator);
        var source = pass.CaptureDiagnostic();
        if (!source.Completed || source.Disposed || source.Fault is not null || source.WritesStarted != 0 ||
            source.WritesReturned != 0 || source.ProjectionChanged)
            throw new InvalidDataException("joint_audit_resume_requires_completed_readonly_narrative");
        return JsonSerializer.Serialize(source.Occurrences.Select(row => new
        {
            row.Role, row.Path, row.Route, row.State,
            Bytes = row.Bytes is null ? null : Convert.ToBase64String(row.Bytes)
        }));
    }
}
