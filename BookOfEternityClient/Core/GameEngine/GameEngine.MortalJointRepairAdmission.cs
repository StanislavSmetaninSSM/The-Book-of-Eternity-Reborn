using System.Text.Json;
using System.Text.Json.Nodes;
using BookOfEternityClient.Services;

namespace BookOfEternityClient.Core;

public partial class GameEngine
{
    private static readonly object MortalJointRepairRawIssuer = new();
    private MortalJointRepairCheckpoint? _mortalJointRepairCheckpoint;
    private bool _mortalJointRepairCorrectionReady;
    private string _mortalJointRepairTerminalReason = "validation_failed";

    private bool MatchesMortalJointRepairFrame(ValidatedPendingTurnSnapshotContext? frame, int turn)
    {
        if (_mortalJointRepairCheckpoint is not { } checkpoint || frame is null) return false;
        var binding = checkpoint.ToJsonObject();
        return frame.TurnNumber == turn && binding["turnNumber"]!.GetValue<int>() == turn &&
            binding["sessionId"]!.GetValue<string>() == frame.SessionId &&
            binding["requestId"]!.GetValue<string>() == frame.RequestId &&
            binding["snapshotToken"]!.GetValue<string>() == frame.Payload.ManifestPayloadHash;
    }

    internal enum MortalJointRepairRawDisposition { NotApplicable, Rejected, Owned }

    // Read-only, lease-local intake only. It grants no plan take/publication. The
    // canonical owner must fully reconstruct under its own lease before planning.
    internal sealed class MortalJointRepairRawAdmission
    {
        private readonly FileSystemManager _files;
        private readonly FileSystemManager.CanonicalWriteLease _lease;
        private readonly MortalJointRepairCheckpoint.RejectedCapture? _capture;
        private readonly Dictionary<string, byte[]?> _guards;
        private readonly ValidationIssue[] _issues;
        internal MortalJointRepairRawAdmission(object issuer, FileSystemManager files, FileSystemManager.CanonicalWriteLease lease,
            MortalJointRepairRawDisposition disposition, MortalJointRepairCheckpoint.RejectedCapture? capture,
            IReadOnlyDictionary<string, byte[]?> guards, IReadOnlyList<ValidationIssue> issues)
        {
            if (!ReferenceEquals(issuer, MortalJointRepairRawIssuer)) throw new InvalidOperationException("Joint raw intake requires its actual engine issuer.");
            _files = files; _lease = lease; Disposition = disposition; _capture = capture;
            _guards = guards.ToDictionary(row => row.Key, row => row.Value?.ToArray(), StringComparer.Ordinal);
            _issues = issues.Select(WoundAcceptedTurnData.CloneIssue).ToArray();
        }
        internal MortalJointRepairRawDisposition Disposition { get; }
        internal IReadOnlyList<ValidationIssue> Issues => _issues.Select(WoundAcceptedTurnData.CloneIssue).ToArray();
        internal bool IsUninstalledGuidedFirst => Disposition == MortalJointRepairRawDisposition.Owned &&
            _capture?.Checkpoint.IsFirstAcceptedGuided == true &&
            _guards.TryGetValue(WoundAcceptedTurnSnapshotContract.PendingResolutionPath, out var bytes) &&
            bytes is not null && ReadOrdinaryTreatmentRoot(bytes, "first guided admission hold")["jointRepairCheckpoint"] is null;

        internal bool IsInstalledGuided => Disposition == MortalJointRepairRawDisposition.Owned &&
            _capture?.Checkpoint.UsesGuidedInput == true &&
            _guards.TryGetValue(WoundAcceptedTurnSnapshotContract.PendingResolutionPath, out var bytes) &&
            bytes is not null && ReadOrdinaryTreatmentRoot(bytes, "retained guided admission hold")["jointRepairCheckpoint"] is not null;

        internal async Task InstallFirstGuidedGraphAsync(FileSystemManager files, FileSystemManager.CanonicalWriteLease lease,
            Func<Task> afterCommittedBeforeReadback)
        {
            if (!IsUninstalledGuidedFirst || _capture is null || !ReferenceEquals(files, _files) || !ReferenceEquals(lease, _lease))
                throw new InvalidDataException("The initial guided graph can only be installed by its actual admitted source and lease.");
            var before = await MortalJointRepairCheckpoint.RequireUninstalledGuidedFirstAsync(files, lease, _capture);
            var after = JsonSerializer.SerializeToUtf8Bytes(_capture.Pending);
            files.RequireCommittedLocalPublication(await files.PublishLocalFilesAsync(lease,
                [new(WoundAcceptedTurnSnapshotContract.PendingResolutionPath, before, after)],
                validatePreparedNamespace: async () =>
                {
                    _ = await MortalJointRepairCheckpoint.RequireUninstalledGuidedFirstAsync(files, lease, _capture);
                }));
            try
            {
                await afterCommittedBeforeReadback();
                var binding = _capture.Accepted.Binding;
                var current = await MortalJointRepairCheckpoint.ReconstructAsync(files, lease, binding.SessionId, binding.RequestId,
                    binding.SnapshotToken, binding.Turn);
                if (!current.IsValid || current.Capture is not { } actual ||
                    !JsonNode.DeepEquals(actual.Checkpoint.ToJsonObject(), _capture.Checkpoint.ToJsonObject()))
                    throw new InvalidDataException("First guided graph readback did not reconstruct exactly.");
                _ = await MortalJointRepairCheckpoint.RevalidateCorrectionAsync(files, lease, actual);
            }
            catch (Exception failure) when (failure is not CoordinatedStatePublicationUncertainException)
            {
                // The exact private graph is already committed. No ordinary
                // failure after this boundary grants rollback or replay.
                throw new CoordinatedStatePublicationUncertainException(failure);
            }
        }

        internal async Task ValidateCurrentAsync(FileSystemManager files, FileSystemManager.CanonicalWriteLease lease,
            string sessionId, string requestId, string snapshotToken, int turn)
        {
            files.EnsureCanonicalWriteLeaseActive(lease);
            if (!ReferenceEquals(files, _files) || !ReferenceEquals(lease, _lease))
                throw new InvalidDataException("Joint raw intake cannot cross a root/lease boundary.");
            if (_capture is null)
            {
                if (Disposition == MortalJointRepairRawDisposition.Owned)
                    throw new InvalidDataException("Owned intake requires genuine source reconstruction.");
                return;
            }
            _capture.EnsureCurrent(files, lease);
            var binding = _capture.Accepted.Binding;
            if (binding.SessionId != sessionId || binding.RequestId != requestId || binding.SnapshotToken != snapshotToken || binding.Turn != turn)
                throw new InvalidDataException("Joint intake does not match the ordinary admitted original.");
            foreach (var (path, before) in _guards)
                if (!JointRestoreBytesEqual(await files.ReadFileBytesAsync(lease, path), before))
                    throw new InvalidDataException("Joint raw intake changed before its early return: " + path);
            if (Disposition == MortalJointRepairRawDisposition.Owned)
            {
                if (IsUninstalledGuidedFirst)
                    _ = await MortalJointRepairCheckpoint.RequireUninstalledGuidedFirstAsync(files, lease, _capture);
                else
                    _ = await MortalJointRepairCheckpoint.RevalidateCorrectionAsync(files, lease, _capture);
            }
        }
    }

    // Ordinary narrative normalization owns its existing separately leased write.
    // Do it before FIRST capture (and every correction), outside the intake lease.
    // This read-only candidate check grants no treatment or publication authority.
    private async Task<IReadOnlyList<ValidationIssue>> NormalizeMortalJointNarrativeBeforeIntakeAsync(
        ValidatedPendingTurnSnapshotContext frame, int turn)
    {
        ExpireCurrentMortalJointNarrativeInvocation();
        _mortalJointNarrativeDisposition = "UnavailableSkipped";
        MortalJointNarrativeInvocation? invocation = null;
        await using (var lease = await _fs.AcquireCanonicalWriteLeaseAsync())
        {
            var command = await _fs.ReadFileBytesAsync(lease, AcceptedMechanicsPlan.WoundCommandPath);
            if (command is null || await _fs.ReadFileBytesAsync(lease, MortalWoundOpportunityAdapter.DecisionPath) is null)
                return Array.Empty<ValidationIssue>();
            try
            {
                var root = ReadOrdinaryTreatmentRoot(command, "potential joint pre-intake command");
                if (!MortalWoundGuidedTreatmentInputCodec.IsKind(root))
                {
                    var parsed = WoundResponseInputComposer.ParseCommandRoot(JsonSerializer.SerializeToElement(root));
                    if (!parsed.Success || parsed.TreatmentCommands.Count != 1 || parsed.Commands.Count != 0 || parsed.AcceptedTransitionCommands.Count != 0)
                        return Array.Empty<ValidationIssue>(); // ordinary strict intake owns its refusal
                }
            }
            catch (Exception error) when (error is InvalidDataException or InvalidOperationException or JsonException or ArgumentException)
            { return Array.Empty<ValidationIssue>(); }
            var publication = await MortalQteDecisionPublication.InspectCurrentAsync(_fs, lease,
                frame.SessionId, frame.RequestId, frame.Payload.ManifestPayloadHash, turn);
            if (publication.State != MortalQteDecisionPublication.CurrentPublicationState.NotCommitted)
                return JointRepairAdmissionIssue("A completed or conflicted publication cannot normalize its public output.");
            lease.EnsureNoPendingLocalDecision();
            if (_mortalJointRepairCheckpoint is { UsesInterfacePublication: true } checkpoint)
            {
                RequireNoKnownMortalJointNarrativeHold(checkpoint);
                var generation = _fs.ReadLocalGenerationSnapshot(lease);
                invocation = new(JointNarrativeIssuer, this, frame, lease.MainAdmission?.Parent,
                    generation.Binding.Id ?? string.Empty, generation.Bytes);
                _mortalJointNarrativeInvocation = invocation;
            }
        }
        // The first ordinary capture and subsequent correction re-read the actual
        // normalized bytes under their own lease and require a projector fixed point.
        if (invocation is null) return await _validator.ValidateAcceptedTurnNarrativePayloadAsync();
        try
        {
            var pass = await _validator.ValidateAcceptedTurnNarrativePolicyPassAsync();
            invocation.Complete(JointNarrativeIssuer, pass);
            var issues = pass.Issues;
            if (issues.Any(issue => issue.Severity == IssueSeverity.Error))
            {
                ExpireCurrentMortalJointNarrativeInvocation();
                _mortalJointNarrativeDisposition = "UnavailableNarrativeErrors";
            }
            return issues;
        }
        catch
        {
            ExpireCurrentMortalJointNarrativeInvocation();
            _mortalJointNarrativeDisposition = "UnavailableInvocationFault";
            throw;
        }
    }

    private async Task<MortalJointRepairRawAdmission> InspectOrdinaryMortalJointRepairAsync(
        FileSystemManager.CanonicalWriteLease lease, ValidatedPendingTurnSnapshotContext frame, int expectedTurn)
    {
        _fs.EnsureCanonicalWriteLeaseActive(lease);
        var guards = new Dictionary<string, byte[]?>(StringComparer.Ordinal);
        MortalJointRepairRawAdmission Result(MortalJointRepairRawDisposition disposition,
            MortalJointRepairCheckpoint.RejectedCapture? capture, IReadOnlyList<ValidationIssue> issues) =>
            new(MortalJointRepairRawIssuer, _fs, lease, disposition, capture, guards, issues);
        try
        {
            var commandBytes = await _fs.ReadFileBytesAsync(lease, AcceptedMechanicsPlan.WoundCommandPath);
            var pendingBytes = await _fs.ReadFileBytesAsync(lease, WoundAcceptedTurnSnapshotContract.PendingResolutionPath);
            var draftBytes = await _fs.ReadFileBytesAsync(lease, MortalWoundOpportunityAdapter.DecisionPath);
            var hasCheckpoint = _mortalJointRepairCheckpoint is not null;
            var pending = pendingBytes is null ? null : ReadOrdinaryTreatmentRoot(pendingBytes, "joint intake private wave");
            hasCheckpoint |= pending?["jointRepairCheckpoint"] is not null;
            if (!hasCheckpoint && (commandBytes is null || draftBytes is null))
                return Result(MortalJointRepairRawDisposition.NotApplicable, null, Array.Empty<ValidationIssue>());
            if (commandBytes is null)
                return Result(MortalJointRepairRawDisposition.Rejected, null, JointRepairAdmissionIssue("The exact held treatment command is missing."));
            var command = ReadOrdinaryTreatmentRoot(commandBytes, "joint intake command");
            var guided = MortalWoundGuidedTreatmentInputCodec.IsKind(command);
            if (!guided)
            {
                var parsed = WoundResponseInputComposer.ParseCommandRoot(JsonSerializer.SerializeToElement(command));
                if (!hasCheckpoint && parsed.TreatmentCommands.Count == 0)
                    return Result(MortalJointRepairRawDisposition.NotApplicable, null, Array.Empty<ValidationIssue>());
                if (!parsed.Success || parsed.TreatmentCommands.Count != 1 || parsed.Commands.Count != 0 || parsed.AcceptedTransitionCommands.Count != 0)
                    return Result(MortalJointRepairRawDisposition.Rejected, null, JointRepairAdmissionIssue("One exact homogeneous guaranteed treatment command is required."));
            }
            var captured = pending?["jointRepairCheckpoint"] is not null
                ? await MortalJointRepairCheckpoint.ReconstructAsync(_fs, lease, frame.SessionId, frame.RequestId, frame.Payload.ManifestPayloadHash, expectedTurn)
                : guided
                    ? await MortalJointRepairCheckpoint.CaptureGuidedFirstAsync(_fs, lease, frame.SessionId, frame.RequestId, frame.Payload.ManifestPayloadHash, expectedTurn)
                    : await MortalJointRepairCheckpoint.CaptureInterfaceFirstAsync(_fs, lease, frame.SessionId, frame.RequestId, frame.Payload.ManifestPayloadHash, expectedTurn);
            if (!captured.IsValid || captured.Capture is not { } capture)
                return Result(MortalJointRepairRawDisposition.Rejected, null,
                    captured.Issues.Select(MortalWoundOpportunityAdapter.PrivateSourceIssue).ToArray());
            if (guided != capture.Checkpoint.UsesGuidedInput)
                return Result(MortalJointRepairRawDisposition.Rejected, null, JointRepairAdmissionIssue("The actual input family differs from its source checkpoint."));
            if (frame.TurnNumber != expectedTurn || _mortalJointRepairCheckpoint is { } retained &&
                !JsonNode.DeepEquals(retained.ToJsonObject(), capture.Checkpoint.ToJsonObject()))
                return Result(MortalJointRepairRawDisposition.Rejected, null, JointRepairAdmissionIssue("The original source/request/checkpoint cannot change during this repair."));
            _mortalJointRepairCheckpoint ??= capture.Checkpoint;
            foreach (var path in new[] { AcceptedMechanicsPlan.WoundCommandPath, WoundAcceptedTurnSnapshotContract.PendingResolutionPath,
                MortalWoundOpportunityAdapter.DecisionPath, WoundNarrativeOutputPath,
                LiveTurnPreparationService.PendingTurnSnapshotManifestPath, PendingTurnSnapshotAuthority.AuthorityPath })
                guards[path] = await _fs.ReadFileBytesAsync(lease, path);
            if (pending?["jointRepairCheckpoint"] is null || draftBytes is null)
                return capture.Checkpoint.IsFirstAcceptedGuided && draftBytes is not null
                    ? Result(MortalJointRepairRawDisposition.Owned, capture, Array.Empty<ValidationIssue>())
                    : Result(MortalJointRepairRawDisposition.Rejected, capture, capture.RejectedIssues.Select(BindMortalQteDraftRepairTarget).ToArray());
            var current = ReadOrdinaryTreatmentRoot(draftBytes, "joint public correction");
            if (!capture.HasRejectedPacket)
            {
                _ = await MortalJointRepairCheckpoint.RevalidateCorrectionAsync(_fs, lease, capture);
                return Result(MortalJointRepairRawDisposition.Owned, capture, Array.Empty<ValidationIssue>());
            }
            var draftField = capture.Checkpoint.UsesGuidedInput ? "sourceDraftBase64" : "rejectedDraftBase64";
            var rejected = ReadOrdinaryTreatmentRoot(Convert.FromBase64String(capture.Checkpoint.ToJsonObject()[draftField]!.GetValue<string>()), "joint retained rejected draft");
            var normalized = current.DeepClone().AsObject();
            if (normalized["proposal"] is JsonObject proposal && rejected["proposal"] is JsonObject rejectedProposal)
                proposal["severity"] = rejectedProposal["severity"]?.DeepClone();
            if (!JsonNode.DeepEquals(normalized, rejected))
                return Result(MortalJointRepairRawDisposition.Rejected, capture, JointRepairAdmissionIssue("Only the packet-owned severity leaf may be resubmitted."));
            if (capture.Packet.MatchesRejectedDecision(current))
                return Result(MortalJointRepairRawDisposition.Rejected, capture, capture.RejectedIssues.Select(BindMortalQteDraftRepairTarget).ToArray());
            var scene = guards[WoundNarrativeOutputPath] is { } sceneBytes ? ReadOrdinaryTreatmentRoot(sceneBytes, "joint resubmitted scene") : null;
            if (!capture.Packet.MatchesCorrectedDecision(current, scene?["response"]?.GetValue<string>()))
                // Preserve the original source-bound packet and hold across a still
                // invalid severity attempt; never replace it with a looser wave.
                return Result(MortalJointRepairRawDisposition.Rejected, capture, capture.RejectedIssues.Select(BindMortalQteDraftRepairTarget).ToArray());
            // Packet matching limits field ownership; it does not establish the
            // actual severity range. A still-invalid bounded leaf retains the
            // FIRST packet/checkpoint instead of minting a different repair wave.
            var attempted = MortalWoundOpportunityAdapter.ComposeQteAcceptedResponse(_fs, lease,
                CanonicalJsonUtf8.DecodeOneOptionalBom(draftBytes), scene!["response"]!.GetValue<string>(),
                out var replay, out var opportunity);
            if (attempted is { Success: false } && replay is null && opportunity is not null &&
                capture.Packet.MatchesOpportunity(opportunity) && attempted.Issues.Count > 0 &&
                attempted.Issues.All(issue => issue.Code == "wound_severity_above_opportunity"))
                return Result(MortalJointRepairRawDisposition.Rejected, capture, capture.RejectedIssues.Select(BindMortalQteDraftRepairTarget).ToArray());
            _ = await MortalJointRepairCheckpoint.RevalidateCorrectionAsync(_fs, lease, capture);
            return Result(MortalJointRepairRawDisposition.Owned, capture, Array.Empty<ValidationIssue>());
        }
        catch (Exception error) when (error is InvalidDataException or IOException or InvalidOperationException or ArgumentException or JsonException)
        { return Result(MortalJointRepairRawDisposition.Rejected, null, JointRepairAdmissionIssue(error.Message)); }
    }

    private async Task<IReadOnlyList<WoundRepairRetryObligation>> CaptureMortalJointRepairRetryAsync(IReadOnlyList<WoundRepairPacket> packets)
    {
        if (_mortalJointRepairCheckpoint is not { } checkpoint || packets.Count != 1) return Array.Empty<WoundRepairRetryObligation>();
        await using var lease = await _fs.AcquireCanonicalWriteLeaseAsync();
        try
        {
            var capture = await ReadCurrentJointRejectedCaptureAsync(lease, checkpoint.ToJsonObject());
            if (!capture.HasRejectedPacket || packets[0].SemanticFingerprint != capture.Packet.SemanticFingerprint || !packets[0].MatchesOpportunity(capture.Opportunity))
                return Array.Empty<WoundRepairRetryObligation>();
            return [new WoundRepairRetryObligation(0, packets[0], null, JointCheckpoint: checkpoint)];
        }
        catch (Exception error) when (error is InvalidDataException or IOException or InvalidOperationException or ArgumentException or JsonException)
        { return Array.Empty<WoundRepairRetryObligation>(); }
    }
    private async Task<bool> HasExactMortalJointRepairResubmissionAsync(MortalJointRepairCheckpoint checkpoint)
    {
        await using var lease = await _fs.AcquireCanonicalWriteLeaseAsync();
        try
        {
            var capture = await ReadCurrentJointRejectedCaptureAsync(lease, checkpoint.ToJsonObject());
            _ = await MortalJointRepairCheckpoint.RevalidateCorrectionAsync(_fs, lease, capture);
            return true;
        }
        catch (Exception error) when (error is InvalidDataException or IOException or InvalidOperationException or ArgumentException or JsonException)
        { return false; }
    }
    private static IReadOnlyList<ValidationIssue> JointRepairAdmissionIssue(string reason) =>
        [MortalWoundOpportunityAdapter.PrivateSourceIssue(WoundAcceptedTurnPlannerCore.NewIssue(
            "mortal_joint_repair_admission_refused", reason, "one actual same-original source-bound joint repair wave and held request", "blocked"))];
}
