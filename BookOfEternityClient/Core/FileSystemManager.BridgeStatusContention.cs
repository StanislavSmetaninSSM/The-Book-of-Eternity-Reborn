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
        OperatingSystem.IsLinux() ? failure.HResult == 11 :
        OperatingSystem.IsWindows() && (failure.HResult & 0xffff) is 32 or 33;

    internal bool IsOriginalCanonicalLockContention(Exception failure) =>
        failure is CanonicalLockContention contention && ReferenceEquals(contention.Manager, this);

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

    internal Task<bool> TryPublishGmBridgeStatusAsync(byte[] content) =>
        WriteOrdinaryFileAtomicBytesAsync("game_state/control/gm_bridge_status.json", content, null,
            deferOriginalContention: true);
}

internal sealed class IdleDaemonBootstrapBusyException(IOException inner)
    : OperationCanceledException("Idle daemon bootstrap found the original canonical lock busy.", inner);
