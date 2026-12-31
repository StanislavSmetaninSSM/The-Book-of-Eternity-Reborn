namespace BookOfEternityClient.Core;

public partial class FileSystemManager
{
    private sealed class CanonicalLockContention : IOException
    {
        internal readonly FileSystemManager Manager;
        internal readonly object Occurrence;
        internal CanonicalLockContention(FileSystemManager manager, object occurrence, IOException original)
            : base(original.Message, original)
        {
            Manager = manager; Occurrence = occurrence; HResult = original.HResult;
        }
    }

    // Use only at an exact FileStream constructor catch. Linux flock EWOULDBLOCK
    // maps to raw errno 11 in the qualified .NET runtime, not a Win32 low-word code.
    internal static bool IsSupportedConstructorSharingFailure(IOException failure) =>
        OrdinaryContentionWait.IsSharingFailure(failure);

    internal bool IsOriginalCanonicalLockContention(Exception failure) =>
        failure is CanonicalLockContention contention && ReferenceEquals(contention.Manager, this);

    // A submitted exact replacement retains its one start. Only the lock
    // constructor may wait; no generation check, recovery or publish is retried.
    internal Task<CanonicalWriteLease> AcquireBoundLaunchWriteLeaseAsync(
        CanonicalWritePurpose purpose,Func<Task> onSharingWait,CancellationToken token) =>
        purpose is CanonicalWritePurpose.SessionMutation or CanonicalWritePurpose.MainMetadata
            ? AcquireCanonicalWriteLeaseWithAmbientAsync(purpose,token,onBoundLaunchSharing:onSharingWait)
            : throw new ArgumentOutOfRangeException(nameof(purpose));

    // Stop releases the one-shot physical scopes before each exact sharing
    // wait. Keep the two occupied identities with that occurrence, not with
    // a particular acquisition or a process-wide path/authority cache.
    private sealed class CanonicalStopWaitOccurrence
    {
        internal OrdinaryContentionWait.OriginalRead Opening { get; } = new();
        internal OrdinaryContentionWait.OriginalRead Physical { get; } = new();
    }

    // Stop already has the exact original coordinator, but not a physical
    // metadata lease. Never advance to native retirement on an exhausted
    // sharing retry, and never replay a failed write/close as an open.
    internal async Task<CanonicalWriteLease> AcquireStopMetadataLeaseAsync(
        Func<Task>? onSharingWait, CancellationToken beforeAcquisition = default)
    {
        var occurrence = new CanonicalStopWaitOccurrence();
        var contention=new OrdinaryContentionWait();
        while (true)
        {
            beforeAcquisition.ThrowIfCancellationRequested();
            try
            {
                return await AcquireCanonicalWriteLeaseWithAmbientAsync(CanonicalWritePurpose.MainMetadata,
                    beforeAcquisition, acquisitionOccurrence: occurrence, tryPhysicalLockOnce: true);
            }
            catch (CanonicalLockContention failure) when (
                ReferenceEquals(failure.Manager, this) && ReferenceEquals(failure.Occurrence, occurrence))
            {
                if (onSharingWait != null) await onSharingWait();
                await contention.WaitAsync(beforeAcquisition,onSharingWait);
            }
        }
    }

    // Eligible ordinary CLI bootstrap has already retained its original Main
    // admission. The exact canonical constructor can wait without changing the
    // grant. No generation, recovery, or command body is repeated.
    internal Task<CanonicalWriteLease> AcquireParticipatingBootstrapWaitLeaseAsync(Func<Task> onOriginalWait,
        CancellationToken cancellationToken) =>
        AcquireCanonicalWriteLeaseWithAmbientAsync(CanonicalWritePurpose.SessionMutation,cancellationToken,
            onBoundLaunchSharing:onOriginalWait);

    // Ordinary independent bound operations owe their original close.
    // Their body has already returned (or failed). A visible earlier opening
    // ticket cannot turn a known result into a continuation failure merely
    // because the legacy physical budget expired. Reuse the existing exact
    // closing admission wait; do not wait under a borrowed physical lease,
    // create a new owner, or borrow another generation's close.
    internal Task<CanonicalWriteLease> AcquireOriginalBoundFinalizationLeaseAsync(
        string expectedGeneration,Func<Task>? explicitOriginalWait)
    {
        if(explicitOriginalWait!=null)
            return AcquireParticipatingFinalizationWaitLeaseAsync(explicitOriginalWait);
        var closing=MainAdmissions.Value;
        // Async disposal can leave the caller's copied ambient head pointing
        // at a retired physical frame. It no longer owns access. Match the
        // admission's existing compaction without crossing a closed remote
        // owner (whose unresolved ownership must still fail closed).
        while(closing is {Closed:true,OwnsRemote:false})closing=closing.Parent;
        if(closing!=null && closing.IsIssuedBy(this) && closing.RootIdentity==CanonicalRootAuthorityIdentity &&
            closing.Acquired && closing.BoundClosing && !closing.PhysicalScope && !closing.MetadataOnly &&
            CanWaitForIndependentReplacementPhysicalScope(null))
        {
            for(var owner=closing;owner!=null;owner=owner.Parent)
            {
                if(owner.RootIdentity!=CanonicalRootAuthorityIdentity || !owner.Acquired ||
                    !closing.SharesAccess(owner))continue;
                var originalRemote=closing.WasRemote && owner.OwnsRemote &&
                    closing.ActiveGeneration==expectedGeneration && owner.ActiveGeneration==expectedGeneration;
                var originalQuiescent= !closing.WasRemote && closing.ActiveGeneration==null &&
                    owner.IsIssuedBy(this) && owner.OwnsQuiescentLocalGuard &&
                    Guid.TryParseExact(expectedGeneration,"N",out var generation) && generation.ToString("N")==expectedGeneration;
                if(!originalRemote && !originalQuiescent)continue;
                // The existing callback validates the acquired closing
                // physical frame (including its original guard or remote
                // grant) on each exact sharing wait. Local generation is
                // still checked under the actual finalization lease by
                // RunBoundBodyAsync. No new guard/grant, recovery, body
                // replay or cancellation of an established result.
                var registration = CanonicalRootAuthorityIdentity.WorkerContext;
                if (registration == null)
                    return AcquireParticipatingFinalizationWaitLeaseAsync(()=>Task.CompletedTask);
                // Local-to-remote readmission can intentionally retain a
                // retired durable registration. Only this existing exact
                // remote closing pair may wait; active/foreign or local
                // worker authority is not made eligible by a busy file.
                if (originalRemote && registration.IsRetired)
                {
                    var retained = closing.CaptureRetiredWorkerFinalizationWait(registration, owner, expectedGeneration);
                    return AcquireParticipatingFinalizationWaitLeaseAsync(()=>Task.CompletedTask, retained);
                }
            }
        }
#if DEBUG
        // The existing live nonce opts into a bounded, failure-only DATA
        // observation of this fallback. Capture the actual frame before
        // installing the physical acquisition. Never change its admission,
        // wait budget, cancellation, scope or exception.
        var diagnosticNonce=Services.GmRuntime.MainOperationFailureDiagnostic.ReadNonce();
        var fallbackEvidence=diagnosticNonce==null?null:CaptureOriginalFinalizationFallback(expectedGeneration);
        if(fallbackEvidence is { } captured)
        {
            // The extra nonce admits a single bounded selection observation
            // per fallback acquisition in the explicit local diagnostic run.
            // With only the existing nonce, report solely an actual failure.
            if(Environment.GetEnvironmentVariable("BOE_TEST_FINALIZATION_SELECTION_NONCE")==diagnosticNonce)
                ReportOriginalFinalizationFallback(diagnosticNonce!,"selected",captured,null);
            var acquisition=AcquireCanonicalWriteLeaseAsync(CanonicalWritePurpose.SessionFinalization);
            return ObserveOriginalFinalizationFallbackAsync(acquisition,diagnosticNonce!,captured);
        }
#endif
        return AcquireCanonicalWriteLeaseAsync(CanonicalWritePurpose.SessionFinalization);
    }

#if DEBUG
    private System.Text.Json.JsonElement? CaptureOriginalFinalizationFallback(string expectedGeneration)
    {
        try
        {
            var root=CanonicalRootAuthorityIdentity;
            var original=MainAdmissions.Value;
            var frames=new List<object>();
            var truncated=false;
            for(var frame=original;frame!=null;frame=frame.Parent)
            {
                if(frames.Count==16){truncated=true;break;}
                frames.Add(new { SameRoot=frame.RootIdentity==root, IssuedByCurrent=frame.IsIssuedBy(this),
                    frame.Acquired, frame.Closed, frame.BoundClosing, frame.PhysicalScope, frame.MetadataOnly,
                    frame.WasRemote, frame.OwnsRemote, frame.ActiveGeneration,
                    SharesHead=original!=null&&frame.SharesAccess(original), frame.ObservedPhysicalPin });
            }
            // Inspect raw ambient registration state, not the compaction or
            // admission predicate. This is observational; it cannot free,
            // acquire or authorize a scope for the caller.
            var ambient=new List<bool>();
            for(var scope=_ambientCanonicalLease.Value;scope!=null;scope=scope.Previous)
            {
                if(ambient.Count==16){truncated=true;break;}
                ambient.Add(scope.Active);
            }
            return System.Text.Json.JsonSerializer.SerializeToElement(new
            {
                ExpectedGeneration=expectedGeneration, WorkerContextPresent=root.WorkerContext!=null,
                Frames=frames, AmbientActive=ambient, Truncated=truncated,
                CaptureMonotonicTimestamp=System.Diagnostics.Stopwatch.GetTimestamp()
            });
        }
        catch { return null; }
    }

    private void ReportOriginalFinalizationFallback(string nonce,string stage,
        System.Text.Json.JsonElement evidence,int? errorCode)
    {
        try
        {
            if(nonce==Services.GmRuntime.MainOperationFailureDiagnostic.ReadNonce())
                Console.Error.WriteLine("BOE_ORIGINAL_FINALIZATION_FALLBACK "+
                    System.Text.Json.JsonSerializer.Serialize(new
                    {
                        Nonce=nonce, Stage=stage, ProcessId=Environment.ProcessId, Root=BasePath,
                        CapturedAtUtc=DateTimeOffset.UtcNow, Evidence=evidence, ErrorCode=errorCode
                    }));
        }
        catch { /* The original acquisition outcome always wins. */ }
    }

    private async Task<CanonicalWriteLease> ObserveOriginalFinalizationFallbackAsync(
        Task<CanonicalWriteLease> acquisition,string nonce,System.Text.Json.JsonElement evidence)
    {
        try { return await acquisition; }
        catch(CanonicalLockContention failure) when(ReferenceEquals(failure.Manager,this))
        {
            ReportOriginalFinalizationFallback(nonce,"sharing-exhausted",evidence,failure.HResult);
            throw;
        }
    }
#endif

    // The explicit original close is already in its bound closing frame.
    // No new Ready, mutation, recovery or grant is issued during this wait.
    internal Task<CanonicalWriteLease> AcquireParticipatingFinalizationWaitLeaseAsync(Func<Task> onOriginalWait,
        RetiredWorkerFinalizationWait? retiredWorkerWait = null)
    {
        long last=0;
        return AcquireCanonicalWriteLeaseWithAmbientAsync(CanonicalWritePurpose.SessionFinalization,default,
            onBoundLaunchSharing:async()=>{
                // This local identity check is not an extra physical attempt.
                // Do not let the remote progress throttle accept a changed
                // registration, and bind the same one at actual acquisition.
                var original=MainAdmissions.Value;
                retiredWorkerWait?.RequirePhysicalFrame(original);
                var now=System.Diagnostics.Stopwatch.GetTimestamp();
                if(last!=0&&System.Diagnostics.Stopwatch.GetElapsedTime(last,now)<TimeSpan.FromSeconds(1))return;
                if(original==null||original.RootIdentity!=CanonicalRootAuthorityIdentity)
                    throw GmSessionRunPersistence.Invalid();
                original.ValidateOriginalFinalizationWait();
                last=now;
                await onOriginalWait();
            },retiredWorkerFinalizationWait:retiredWorkerWait);
    }

    // Only the physical open of this bootstrap occurrence may defer. Recovery,
    // original Main admission and disposal errors retain their original meaning.
    internal async Task<CanonicalWriteLease> AcquireIdleDaemonBootstrapLeaseAsync()
    {
        var occurrence = new object();
        try
        {
            return await AcquireCanonicalWriteLeaseWithAmbientAsync(
                CanonicalWritePurpose.SessionMutation, default, acquisitionOccurrence: occurrence, tryPhysicalLockOnce: true);
        }
        catch (CanonicalLockContention failure) when (
            ReferenceEquals(failure.Manager, this) && ReferenceEquals(failure.Occurrence, occurrence))
        {
            throw new IdleDaemonBootstrapBusyException(failure);
        }
        catch (TrustedLocalFilePublication.BrowserIntentProbeBusyException failure)
        {
            throw new IdleDaemonBootstrapBusyException(failure);
        }
    }

    // Fixed daemon observations may decline only on this exact physical
    // constructor's contention before any read.
    internal async Task<CanonicalWriteLease?> TryAcquireDaemonObservationLeaseAsync()
    {
        var occurrence = new object();
        try
        {
            return await AcquireCanonicalWriteLeaseWithAmbientAsync(
                CanonicalWritePurpose.PublicationReadQuiescence, default,
                acquisitionOccurrence: occurrence, tryPhysicalLockOnce: true);
        }
        catch (CanonicalLockContention failure) when (
            ReferenceEquals(failure.Manager, this) && ReferenceEquals(failure.Occurrence, occurrence))
        {
            return null;
        }
        catch (TrustedLocalFilePublication.BrowserIntentProbeBusyException)
        {
            return null;
        }
    }

    // A selected, exact staged request is no longer an optional idle poll:
    // keep the same admitted Main across the common independent physical wait.
    // The existing physical preflight checks the captured staged tuple freshly
    // before recovery (and again after it), so this is not another authority.
    internal async Task<CanonicalWriteLease?> AcquireStagedOrOptionalDaemonObservationAsync(
        MainAdmission original,Func<Task>? onOriginalWait,CancellationToken cancellationToken)
    {
        var selection=original.PromotedStagedDaemonIdleSelection;
        if(selection==null || !original.IsIssuedBy(this) || original.RootIdentity!=CanonicalRootAuthorityIdentity ||
            !ReferenceEquals(MainAdmissions.Value,original) || HasBrowserOriginalOperation ||
            CanonicalRootAuthorityIdentity.WorkerContext!=null || !CanWaitForIndependentReplacementPhysicalScope(null))
            return await TryAcquireDaemonObservationLeaseAsync();

        void RequireOriginalWaitOwner()
        {
            cancellationToken.ThrowIfCancellationRequested();
            var current=MainAdmissions.Value;
            if(original.Closed || !original.Acquired || !original.OwnsRemote ||
                !ReferenceEquals(original.PromotedStagedDaemonIdleSelection,selection) ||
                current==null || !current.Acquired || !current.PhysicalScope ||
                current.RootIdentity!=CanonicalRootAuthorityIdentity || !current.SharesAccess(original) ||
                current.ActiveGeneration!=selection.Condition.Generation || HasBrowserOriginalOperation ||
                CanonicalRootAuthorityIdentity.WorkerContext!=null)
                throw GmSessionRunPersistence.Invalid();
            current.Validate(null);
        }
        try
        {
            return await AcquireCanonicalWriteLeaseWithAmbientAsync(
                CanonicalWritePurpose.PublicationReadQuiescence,cancellationToken,
                onBoundLaunchSharing:async()=>{
                    RequireOriginalWaitOwner();
                    if(onOriginalWait!=null)await onOriginalWait();
                },onOriginalCommandSharing:onOriginalWait,validateOriginalCommandWait:RequireOriginalWaitOwner);
        }
        catch (TrustedLocalFilePublication.BrowserIntentProbeBusyException)
        {
            // A distinct exact initial journal-constructor probe, not the
            // selected physical opening wait or a failed/replayed body.
            return null;
        }
    }

    internal Task<bool> TryPublishInitialGmBridgeStatusAsync(byte[] content) =>
        WriteOrdinaryFileAtomicBytesAsync("game_state/control/gm_bridge_status.json", content, null,
            deferOriginalContention: true, tryPhysicalLockOnce: true);

    // The established publisher owns the common progressive retry schedule.
    // An optional status must never retain its admission for hidden short
    // constructor retries while foreground work is trying to acquire it.
    internal Task<bool> TryPublishGmBridgeStatusAsync(byte[] content) =>
        WriteOrdinaryFileAtomicBytesAsync("game_state/control/gm_bridge_status.json", content, null,
            deferOriginalContention: true, tryPhysicalLockOnce: true);
}

internal sealed class IdleDaemonBootstrapBusyException(IOException inner)
    : OperationCanceledException("Idle daemon bootstrap found the original canonical lock busy.", inner);
