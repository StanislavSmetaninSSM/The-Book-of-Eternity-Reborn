using System.Text.Json;
using BookOfEternityClient.Services;

namespace BookOfEternityClient.Core;

/// <summary>Detached source coordinates identify actual observed leaves, never reader authority.</summary>
internal sealed record MortalJointDebugPrefixSource(long Ordinal, string Path, string Route, string State);
/// <summary>Detached actual prefix/phase counters; no pass, original, owner or mutable source buffer escapes.</summary>
internal sealed record MortalJointDebugPrefixObservation(string Phase, string Disposition, bool HistoricalCurrentOnly,
    int Evaluations, int SourceChecks, int TimestampCalls, string? Fault, IReadOnlyList<MortalJointDebugPrefixSource> Sources, bool DataDisposed, bool AttemptExpired);

public partial class GameEngine
{
    private MortalJointDebugPrefixObservation? _mortalJointReasoningPrefixObservation;

    /// <summary>Copies the last actual prefix observation without granting phase or publication authority.</summary>
    internal MortalJointDebugPrefixObservation? CaptureMortalJointReasoningPrefixObservation() =>
        _mortalJointReasoningPrefixObservation is { } value ? value with { Sources = Array.AsReadOnly(value.Sources.ToArray()) } : null;

    /// <summary>Reconsumes this engine's retained actual prefix through its owner; it cannot import or issue a first pass.</summary>
    /// <returns>Copied retained diagnostics, or the real consumer's owner/phase refusal.</returns>
    internal async Task<IReadOnlyList<ValidationIssue>> ReconsumeCurrentMortalJointReasoningPrefixAsync()
    {
        var attempt = _mortalJointPublicationAttempt
            ?? throw new InvalidDataException("debug_prefix_actual_attempt_missing");
        var issues = await attempt.ConsumeDebugPrefixAsync(JointAttemptIssuer, requireRetained: true);
        if (!ReferenceEquals(_mortalJointPublicationAttempt, attempt))
            throw new InvalidDataException("debug_prefix_actual_attempt_replaced");
        return issues;
    }

    private sealed class MortalJointDebugPrefixRejectedException(IReadOnlyList<ValidationIssue> issues)
        : Exception("Actual debug prefix refused common preparation.")
    {
        internal IReadOnlyList<ValidationIssue> Issues { get; } = Array.AsReadOnly(issues.Select(WoundAcceptedTurnData.CloneIssue).ToArray());
    }

    internal sealed partial class MortalJointPublicationAttempt
    {
        private readonly byte[]? _prefixGenerationBytes;
        private readonly FileSystemManager.MainAdmission? _prefixMain;
        private readonly long _prefixIteration;
        private readonly MortalJointInterfaceReady? _prefixReady;
        private readonly MortalJointFirstCompletion? _prefixFirstCompletion;
        private readonly HotOrdinaryOriginal? _prefixStage;
        private readonly string _prefixCheckpoint;
        private readonly bool _prefixResume, _prefixSelected;
        private readonly int _prefixProtocol;
        private readonly string _prefixManifestData, _prefixAuthorityData;
        private ValidationService.DebugPrefixPass? _prefix;
        private int _prefixEvaluations, _prefixChecks, _prefixConsuming;

        private bool RequireLegacyPrefixDispatch(bool capturing)
        {
            if (_prefixSelected) return false;
            RequireActualOwner(_files, _lease);
            if (capturing ? !_capturing || _phase != "Capturing" : _capturing || _phase != "PreparationStarted" || _stages.Count != 0)
                throw new InvalidDataException("debug_prefix_legacy_phase_changed");
            if (_delegated || _close is not null || _prefixProtocol != 1 ||
                _engine._mortalJointRepairCheckpoint is not { UsesInterfacePublication: false } checkpoint)
                throw new InvalidDataException("debug_prefix_legacy_dispatch_changed");
            var binding = checkpoint.ToJsonObject();
            if (binding["schemaVersion"]!.GetValue<int>() != _prefixProtocol ||
                binding["fingerprint"]!.GetValue<string>() != _prefixCheckpoint)
                throw new InvalidDataException("debug_prefix_legacy_checkpoint_changed");
            if (_prefix is not null || _prefixEvaluations != 0 || _prefixChecks != 0)
                throw new InvalidDataException("debug_prefix_legacy_cannot_retain_selected_data");
            _engine._mortalJointReasoningPrefixObservation = new(_phase, "UnavailableLegacyProtocol", false,
                _prefixEvaluations, _prefixChecks, 0, null, Array.Empty<MortalJointDebugPrefixSource>(), true, false);
            return true;
        }

        private ValidatedPendingTurnSnapshotContext RequirePrefixBinding(bool capturing)
        {
            RequireActualOwner(_files, _lease);
            RequireOrdinaryJointRepairLease(_lease);
            if (capturing ? !_capturing || _phase != "Capturing" : _capturing || _phase != "PreparationStarted" || _stages.Count != 0)
                throw new InvalidDataException("debug_prefix_attempt_phase_unavailable");
            return RequirePrefixContextBinding();
        }

        private ValidatedPendingTurnSnapshotContext RequirePrefixContextBinding()
        {
            if (_delegated || _close is not null || _frame is not ValidatedPendingTurnSnapshotContext frame ||
                _engine._mortalJointRepairCheckpoint is not { } checkpoint ||
                checkpoint.ToJsonObject()["fingerprint"]!.GetValue<string>() != _prefixCheckpoint ||
                checkpoint.ToJsonObject()["schemaVersion"]!.GetValue<int>() != _prefixProtocol ||
                checkpoint.UsesInterfacePublication != _prefixSelected ||
                _engine._mortalJointInterfaceValidationIteration != _prefixIteration)
                throw new InvalidDataException("debug_prefix_attempt_binding_changed");
            if (_engine._validator.CaptureAcceptedTurnReasoningOriginalData(frame.Manifest) != _prefixManifestData ||
                JsonSerializer.Serialize(frame.Payload) != _prefixAuthorityData)
                throw new InvalidDataException("debug_prefix_actual_frame_data_changed");
            var main = _lease.MainAdmission ?? throw new InvalidDataException("debug_prefix_main_missing");
            main.Validate(_lease);
            if (!ReferenceEquals(main, _prefixMain) || _prefixMain is not { Acquired: true, Closed: false })
                throw new InvalidDataException("debug_prefix_main_replaced");
            using var fresh = FileSystemManager.SuppressValidationReuse();
            var generation = _files.ReadLocalGenerationSnapshot(_lease);
            if (generation.Binding.Id != _generation || _prefixGenerationBytes is null || generation.Bytes is null ||
                !generation.Bytes.AsSpan().SequenceEqual(_prefixGenerationBytes))
                throw new InvalidDataException("debug_prefix_physical_generation_changed");
            if (_prefixResume)
            {
                // The existing I dispatcher/graph authenticated this current-only
                // continuation. No fresh Stage/Ready memory or old prefix is invented.
                if (!_engine.IsCurrentMortalJointNarrativeResume(checkpoint))
                    throw new InvalidDataException("debug_prefix_current_resume_changed");
            }
            else
            {
                var actualSourceAgrees = checkpoint.IsFirstAcceptedGuided
                    ? _prefixFirstCompletion is { } first && ReferenceEquals(first, _engine._mortalJointFirstCompletion) &&
                        ReferenceEquals(first.Stage, _prefixStage) && !first.Owner.Closed && first.Owner.Acquired &&
                        main.SharesAccess(first.Owner) && SameMortalJointOriginalFrame(first.Frame, frame, frame.TurnNumber)
                    : _prefixReady is { Faulted: false, DeleteReturned: true, ReleaseReturned: true } &&
                        ReferenceEquals(_prefixReady, _engine._mortalJointInterfaceReady) &&
                        ReferenceEquals(_prefixReady.Stage, _prefixStage) && !_prefixReady.Owner.Closed &&
                        _prefixReady.Owner.Acquired && main.SharesAccess(_prefixReady.Owner) &&
                        SameMortalJointOriginalFrame(_prefixReady.Frame, frame, frame.TurnNumber);
                if (_prefixIteration <= 0 || !actualSourceAgrees ||
                    !ReferenceEquals(_prefixStage, _engine._hotOrdinaryOriginal) ||
                    _prefixStage is not { Preparation: not null, Ordinal: > 0 } || _prefixStage.Generation != _generation)
                    throw new InvalidDataException("debug_prefix_fresh_stage_ready_changed");
            }
            _lease.EnsureNoPendingLocalDecision();
            return frame;
        }

        internal async Task<IReadOnlyList<ValidationIssue>> ConsumeDebugPrefixAsync(object issuer, bool requireRetained = false)
        {
            RequireIssuer(issuer);
            // The engine-owned reentry surface cannot overlap an in-flight
            // producer/recheck or replace its retained result after an await.
            if (Interlocked.CompareExchange(ref _prefixConsuming, 1, 0) != 0)
                throw new InvalidOperationException("debug_prefix_consumption_already_active");
            try { return await ConsumeDebugPrefixCoreAsync(requireRetained); }
            finally { Volatile.Write(ref _prefixConsuming, 0); }
        }

        private async Task<IReadOnlyList<ValidationIssue>> ConsumeDebugPrefixCoreAsync(bool requireRetained)
        {
            if (RequireLegacyPrefixDispatch(capturing: true)) return Array.Empty<ValidationIssue>();
            var frame = RequirePrefixBinding(capturing: true);
            // This restriction follows the SAME owner/phase guard, so late or
            // expired calls must exercise that guard rather than a probe copy.
            if (requireRetained && _prefix is null)
                throw new InvalidDataException("debug_prefix_actual_retained_data_missing");
            if (_prefix is { } retained)
            {
                await retained.RequireCurrentAsync(_files, _lease);
                RequirePrefixBinding(capturing: true); _prefixChecks++;
                ObservePrefix(retained); return retained.Issues;
            }
            ValidationService.DebugPrefixPass? produced = null;
            try
            {
                produced = await _engine._validator.EvaluateObservedDebugPrefixAsync(_lease);
                _prefixEvaluations++;
                if (!ReferenceEquals(frame, RequirePrefixBinding(capturing: true)))
                    throw new InvalidDataException("debug_prefix_actual_frame_replaced");
                produced.RequireIssuer(_engine._validator);
                // Full private-validator DTO equality joins scoped/supplied DATA
                // to this actual physically authenticated engine frame. No caller
                // result can be imported through this method.
                produced.RequireOriginalContext(frame.Manifest);
                await produced.RequireCurrentAsync(_files, _lease);
                RequirePrefixBinding(capturing: true); _prefixChecks++;
                _prefix = produced; produced = null;
                ObservePrefix(_prefix); return _prefix.Issues;
            }
            catch (Exception error)
            {
                ObservePrefix(produced, error.Message);
                throw;
            }
            finally { produced?.Dispose(); }
        }

        internal async Task<MortalJointAuditOwnerBinding?> RecheckClosedDebugPrefixAsync(object issuer,
            bool captureAuditEffectBinding)
        {
            RequireIssuer(issuer);
            if (RequireLegacyPrefixDispatch(capturing: false)) return null;
            var frame = RequirePrefixBinding(capturing: false);
            var retained = _prefix ?? throw new InvalidDataException("debug_prefix_closed_source_missing");
            try
            {
                // This is only a fresh refusal fence over detached source DATA;
                // it cannot evaluate, reenter Capturing or attach new evidence.
                await retained.RequireCurrentAsync(_files, _lease);
                if (!ReferenceEquals(frame, RequirePrefixBinding(capturing: false)))
                    throw new InvalidDataException("debug_prefix_closed_frame_changed");
                _prefixChecks++; ObservePrefix(retained);
                if (!captureAuditEffectBinding) return null;
                if (_prefixResume)
                {
                    await _engine.RequireResumedJointAuditOwnerAsync(_lease, frame, requirePass: true);
                    var resumed = _engine._mortalJointResumedAuditOwner!;
                    return new(frame.SessionId, frame.RequestId, frame.Payload.ManifestPayloadHash,
                        frame.TurnNumber, _generation, Convert.ToBase64String(_prefixGenerationBytes!),
                        _prefixCheckpoint, _prefixIteration, null, resumed.Published.Fingerprint);
                }
                var observationOrdinal = _prefixFirstCompletion?.ObservationOrdinal ?? _prefixReady?.ReadyOrdinal;
                if (observationOrdinal is null || _prefixGenerationBytes is null)
                    throw new InvalidDataException("joint_audit_effect_binding_unavailable");
                // The checks above already authenticated the real frame, current
                // Main and Ready, checkpoint, and both fresh generation reads.
                return new(frame.SessionId, frame.RequestId, frame.Payload.ManifestPayloadHash,
                    frame.TurnNumber, _generation, Convert.ToBase64String(_prefixGenerationBytes),
                    _prefixCheckpoint, _prefixIteration, observationOrdinal);
            }
            catch (Exception error)
            {
                ObservePrefix(retained, error.Message); retained.Dispose(); _prefix = null;
                MarkPrefixDataDisposed(); throw;
            }
        }

        // A separate terminal refusal fence, not permission to reuse the early
        // PreparationStarted API after stages have been built.
        internal async Task RecheckPreflightDebugPrefixAsync(object issuer,
            CanonicalStateNormalizer.JointRepairPublicationPreflight actualPreflight)
        {
            RequireIssuer(issuer);
            ValidatedPendingTurnSnapshotContext RequirePreflight()
            {
                RequireActualOwner(_files, _lease);
                RequireOrdinaryJointRepairLease(_lease);
                var frame = RequirePrefixContextBinding();
                if (!_prefixSelected || _capturing || _phase != "V2CommonSealed" ||
                    _stages.Count != 6 || !_stages.TryGetValue(JointAttemptStage.Preflight, out var retainedStage) ||
                    !ReferenceEquals(retainedStage, actualPreflight))
                    throw new InvalidDataException("debug_prefix_actual_preflight_unavailable");
                return frame;
            }
            var frame = RequirePreflight();
            var retained = _prefix ?? throw new InvalidDataException("debug_prefix_closed_source_missing");
            try
            {
                await retained.RequireCurrentAsync(_files, _lease);
                if (!ReferenceEquals(frame, RequirePreflight()))
                    throw new InvalidDataException("debug_prefix_closed_frame_changed");
                _prefixChecks++; ObservePrefix(retained);
            }
            catch (Exception error)
            {
                ObservePrefix(retained, error.Message); retained.Dispose(); _prefix = null;
                MarkPrefixDataDisposed(); throw;
            }
        }

        private void ObservePrefix(ValidationService.DebugPrefixPass? value, string? fault = null)
        {
            var data = value?.CaptureDiagnostic();
            _engine._mortalJointReasoningPrefixObservation = new(_phase, value?.Disposition ?? "Unavailable",
                _prefixResume, _prefixEvaluations, _prefixChecks, data?.TimestampCalls ?? 0, fault ?? data?.Fault,
                Array.AsReadOnly(data?.Occurrences.Select(row => new MortalJointDebugPrefixSource(row.Ordinal, row.Path, row.Route, row.State)).ToArray() ?? []), false, false);
        }
        private void MarkPrefixDataDisposed()
        {
            if (_engine._mortalJointReasoningPrefixObservation is { } observation)
                _engine._mortalJointReasoningPrefixObservation = observation with { DataDisposed = true };
        }
        private void ReleaseDebugPrefix()
        {
            if (_prefix is { } retained) { ObservePrefix(retained); retained.Dispose(); _prefix = null; }
            MarkPrefixDataDisposed();
            if (_prefixGenerationBytes is not null) Array.Clear(_prefixGenerationBytes);
        }
    }
}
