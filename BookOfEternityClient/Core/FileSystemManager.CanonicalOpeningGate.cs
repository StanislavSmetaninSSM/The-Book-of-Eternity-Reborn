namespace BookOfEternityClient.Core;

public partial class FileSystemManager
{
    // Persistent empty runtime lock name; the physical handle, never the name
    // or file contents, owns opening order. It conveys no canonical authority.
    internal string CanonicalOpeningLockPath =>
        Path.Combine(RuntimeRootPath, "locks", "canonical-opening.lock");

    private sealed class CanonicalOpeningGate(FileSystemManager files, string path,
        FileStream stream, PhysicalFileAuthority.StableDirectory parent,
        TrustedLocalFileScope scope, OrdinaryContentionWait.OriginalRead original, int legacyRetriesUsed) : IDisposable
    {
        private bool _closed;
        internal CanonicalOpeningTicket? Ticket {get;set;}

        // Both physical names are one original finite admission, rather than
        // granting the second constructor a fresh retry allowance.
        internal int LegacyRetriesUsed { get; } = legacyRetriesUsed;

        internal TrustedLocalFileScope.OriginalReadIdentity? RequireCurrent()
        {
            ObjectDisposedException.ThrowIf(_closed, this);
            Ticket?.RequireCurrent();
            files.EnsureRuntimePathIsSafe(path);
            PhysicalFileAuthority.EnsureHandleMatchesExpectedPath(stream.SafeFileHandle,
                path, "Canonical opening lock");
            // The Windows handle-name comparison alone is not an inode test
            // on Linux. A same-name replacement must never split an opening
            // handoff into two independently held physical descriptors.
            if (OperatingSystem.IsLinux() || OperatingSystem.IsWindows())
            {
                original.VerifyOpened(scope, path, stream.SafeFileHandle, requireCurrentMatch: true);
                // A damaged runtime namespace must not make the opening gate
                // itself own the canonical inode and wait on its own handle.
                _ = scope.ValidateFileWithIdentity(files.CanonicalWriteLockPath, out var canonical);
                if (canonical is not null &&
                    TrustedLocalFileScope.ReadOpenedIdentity(stream.SafeFileHandle) == canonical)
                    throw new InvalidDataException("The canonical opening lock aliases the physical canonical lock.");
                return canonical;
            }
            return null;
        }

        public void Dispose()
        {
            if (_closed) return;
            _closed = true;
            try { stream.Dispose(); }
            finally
            {
                try { Ticket?.Dispose(); }
                finally { parent.Dispose(); }
            }
        }
    }

    /// <summary>
    /// Serializes only the open of the original canonical lease. The first
    /// opened turnstile owner keeps it through physical constructor contention;
    /// later contenders cannot win the canonical free interval before it.
    /// </summary>
    private async Task<CanonicalOpeningGate> AcquireCanonicalOpeningGateAsync(
        string lockParentPath, object occurrence, bool tryOnce,
        Func<Task>? onOriginalWait, Func<Task>? keepAlive, CancellationToken token)
    {
        var path = CanonicalOpeningLockPath;
        var physicalContention = new OrdinaryContentionWait();
        var schedulingContention = new OrdinaryContentionWait();
        var scope = new TrustedLocalFileScope([lockParentPath]);
        var original = (occurrence as CanonicalStopWaitOccurrence)?.Opening
            ?? new OrdinaryContentionWait.OriginalRead();
        CanonicalOpeningTicket? ticket=null;
        async Task WaitForOpeningAsync(int attempt,IOException contentionFailure,
            TrustedLocalFileScope.OriginalReadIdentity? originalIdentity,EarlierCanonicalOpeningTicket? earlierTicket=null)
        {
            if(tryOnce || onOriginalWait==null && attempt>=CanonicalWriteLockRetryCount-1)
                throw new CanonicalLockContention(this,occurrence,contentionFailure);
            // An actual sharing or live earlier-ticket refusal has occurred.
            // Register only existing indefinite callback-authorized originals.
            if(originalIdentity!=null)original.MarkBusy(originalIdentity);
            if(onOriginalWait!=null)
            {
                if(SupportsCanonicalOpeningTickets)
                    ticket??=PublishCanonicalOpeningTicket(lockParentPath,scope);
                // Subscribe before the original progress callback; a ready
                // marker can retire while that callback itself is waiting.
                // Real gate sharing retains its separate ordinary cadence.
                using var notification=earlierTicket!=null &&
                    _hooks?.DisableCanonicalOpeningRetirementNotification!=true
                    ? OpeningTicketRetirementNotification.TryCreate(this,scope,earlierTicket):null;
                await onOriginalWait();
                if(earlierTicket!=null && _hooks?.CanonicalOpeningEarlierTicketWaitAsync is { } observe)
                    await observe();
                if(notification!=null)
                    await schedulingContention.WaitForSchedulingNotificationAsync(notification.Signal,
                        notification.OriginalMarkerRetired,token,keepAlive);
                else
                    await (earlierTicket!=null?schedulingContention:physicalContention).WaitAsync(token,keepAlive);
            }
            else
                await Task.Delay(TransientFileAccessRetryDelay,token);
        }

        try
        {
            for (var attempt = 0; ; attempt++)
            {
                token.ThrowIfCancellationRequested();
                EnsureRuntimePathIsSafe(path);
                _ = original.Observe(scope, path, out var before);
                if(ObserveEarlierCanonicalOpeningTicket(lockParentPath,scope,ticket) is { } earlier)
                {
                    await WaitForOpeningAsync(attempt,earlier.Sharing,before,earlierTicket:earlier);
                    continue;
                }
                var parent = EnsureStableRuntimeDirectory(lockParentPath);
                FileStream stream;
                try
                {
                    stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite,
                        FileShare.None, bufferSize: 1, FileOptions.Asynchronous);
                }
                catch (IOException failure) when (IsSupportedConstructorSharingFailure(failure))
                {
                    parent.Dispose();
                    var oneShotOrExhausted=tryOnce || onOriginalWait==null && attempt>=CanonicalWriteLockRetryCount-1;
                    if(oneShotOrExhausted && occurrence is not CanonicalStopWaitOccurrence)
                        throw new CanonicalLockContention(this,occurrence,failure);
                    // The original gate itself really is held. Stop's original
                    // occurrence retains this evidence even across one-shot
                    // refusals; advisory one-shots still make no retained claim.
                    _ = original.Observe(scope,path,out var occupied);
                    if(before!=null && occupied!=before)
                        throw new InvalidDataException("The occupied canonical opening lock changed identity.");
                    original.MarkBusy(occupied);
                    if(oneShotOrExhausted)
                        throw new CanonicalLockContention(this,occurrence,failure);
                    await WaitForOpeningAsync(attempt,failure,occupied);
                    continue;
                }
                catch { parent.Dispose(); throw; }

                var gate = new CanonicalOpeningGate(this, path, stream, parent, scope, original,
                    onOriginalWait == null ? attempt : 0);
                try
                {
                    if (before is not null && TrustedLocalFileScope.ReadOpenedIdentity(stream.SafeFileHandle) != before)
                        throw new InvalidDataException("The opened canonical opening lock changed identity.");
                    gate.RequireCurrent();
                    if(ObserveEarlierCanonicalOpeningTicket(lockParentPath,scope,ticket) is { } overtook)
                    {
                        // A ticket was published between the first scan and
                        // actual native open. Yield the gate before waiting.
                        var opened=TrustedLocalFileScope.ReadOpenedIdentity(stream.SafeFileHandle);
                        gate.Dispose();
                        await WaitForOpeningAsync(attempt,overtook.Sharing,opened,earlierTicket:overtook);
                        continue;
                    }
                    // The ticket belongs to this original gate until the
                    // canonical descriptor opens. Clear before any recovery.
                    gate.Ticket=ticket;
                    ticket=null;
                    return gate;
                }
                catch { gate.Dispose(); throw; }
            }
        }
        catch(Exception failure)
        {
            try {ticket?.Dispose();}
            catch(Exception cleanup){failure.Data["CanonicalOpeningTicketCleanupFailure"]=cleanup;}
            throw;
        }
    }
}
