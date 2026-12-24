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

    // Stop already has the exact original coordinator, but not a physical
    // metadata lease. Never advance to native retirement on an exhausted
    // sharing retry, and never replay a failed write/close as an open.
    internal async Task<CanonicalWriteLease> AcquireStopMetadataLeaseAsync(
        Func<Task>? onSharingWait, CancellationToken beforeAcquisition = default)
    {
        var occurrence = new object();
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

    // The explicit original close is already in its bound closing frame.
    // No new Ready, mutation, recovery or grant is issued during this wait.
    internal Task<CanonicalWriteLease> AcquireParticipatingFinalizationWaitLeaseAsync(Func<Task> onOriginalWait)
    {
        long last=0;
        return AcquireCanonicalWriteLeaseWithAmbientAsync(CanonicalWritePurpose.SessionFinalization,default,
            onBoundLaunchSharing:async()=>{
                var now=System.Diagnostics.Stopwatch.GetTimestamp();
                if(last!=0&&System.Diagnostics.Stopwatch.GetElapsedTime(last,now)<TimeSpan.FromSeconds(1))return;
                var original=MainAdmissions.Value;
                if(original==null||original.RootIdentity!=CanonicalRootAuthorityIdentity)
                    throw GmSessionRunPersistence.Invalid();
                original.ValidateOriginalFinalizationWait();
                last=now;
                await onOriginalWait();
            });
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
