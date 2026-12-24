namespace BookOfEternityClient.Core;

/// <summary>
/// Waits for a verified transient acquisition conflict in one original operation.
/// The object holds only its progress through a bounded backoff schedule; it
/// grants no file, session, or command authority. Callers keep their exact
/// owner/path checks, cancellation and immutable command outcome contract.
/// </summary>
internal sealed class OrdinaryContentionWait
{
    private const int InitialMilliseconds=1000;
    private const int MaximumMilliseconds=60000;
    private int nextMilliseconds=InitialMilliseconds;

    /// <summary>
    /// Classifies only an IOException from an exact supported FileStream
    /// constructor. Never use this to retry a read/write/body or permission
    /// failure. Linux .NET's flock EWOULDBLOCK is raw errno 11.
    /// </summary>
    internal static bool IsSharingFailure(IOException failure) =>
        OperatingSystem.IsLinux() ? failure.HResult==11 :
        OperatingSystem.IsWindows() && (failure.HResult&0xffff) is 32 or 33;

    /// <summary>
    /// A transaction may be attempted again only after its publisher has
    /// independently established RolledBack. Unknown or committed effects are
    /// never retryable. Exact sharing does not exhaust the former legacy
    /// short retry budget; other preexisting legacy transient outcomes retain
    /// their finite limit until their originating boundary can be classified.
    /// </summary>
    internal static bool CanRetryConfirmedRollback(TrustedLocalPublicationOutcome outcome,
        int priorAttempts,int legacyAttemptLimit)
    {
        if(outcome.Disposition!=TrustedLocalPublicationDisposition.RolledBack||
            outcome.Failure==null||outcome.Failure is InvalidDataException)return false;
        if(outcome.Failure is IOException io&&IsSharingFailure(io))return true;
        return priorAttempts<legacyAttemptLimit-1 &&
            (outcome.Failure is IOException or UnauthorizedAccessException);
    }

    internal async Task WaitAfterConfirmedRollbackAsync(TrustedLocalPublicationOutcome outcome,
        CancellationToken token=default,Func<Task>? keepAlive=null)
    {
        if(outcome.Disposition!=TrustedLocalPublicationDisposition.RolledBack)
            throw new InvalidOperationException("An unconfirmed or committed publication cannot be retried.");
        if(outcome.Failure is IOException failure&&IsSharingFailure(failure))
        {
            if(keepAlive!=null)await keepAlive();
            await WaitAsync(token,keepAlive);
        }
        else await Task.Delay(TimeSpan.FromMilliseconds(50),token);
    }

    internal TimeSpan NextDelay()
    {
        var delay=nextMilliseconds;
        nextMilliseconds=Math.Min(MaximumMilliseconds,delay*2);
        return TimeSpan.FromMilliseconds(delay);
    }

    // A progress pulse or native watchdog renewal is NOT a new access
    // attempt. It may run at the existing original protocol cadence while
    // the physical constructor remains untouched for the full backoff.
    internal async Task WaitAsync(CancellationToken token=default,Func<Task>? keepAlive=null)
    {
        token.ThrowIfCancellationRequested();
        var delay=NextDelay();
        if(keepAlive==null)
        {
            await Task.Delay(delay,token);
            return;
        }
        var clock=System.Diagnostics.Stopwatch.StartNew();
        while(clock.Elapsed<delay)
        {
            var remaining=delay-clock.Elapsed;
            if(remaining<=TimeSpan.Zero)break;
            await Task.Delay(remaining<TimeSpan.FromSeconds(1)?remaining:TimeSpan.FromSeconds(1),token);
            if(clock.Elapsed<delay)await keepAlive();
        }
        token.ThrowIfCancellationRequested();
    }

    internal void Wait(CancellationToken token=default,Action? keepAlive=null)
    {
        token.ThrowIfCancellationRequested();
        void Pause(TimeSpan delay)
        {
            if(token.CanBeCanceled)
            {
                if(token.WaitHandle.WaitOne(delay))token.ThrowIfCancellationRequested();
            }
            else Thread.Sleep(delay);
            token.ThrowIfCancellationRequested();
        }
        var delay=NextDelay();
        if(keepAlive==null){Pause(delay);return;}
        var clock=System.Diagnostics.Stopwatch.StartNew();
        while(clock.Elapsed<delay)
        {
            var remaining=delay-clock.Elapsed;
            if(remaining<=TimeSpan.Zero)break;
            Pause(remaining<TimeSpan.FromSeconds(1)?remaining:TimeSpan.FromSeconds(1));
            if(clock.Elapsed<delay)keepAlive();
        }
    }

    /// <summary>
    /// Repeats only the supplied FileStream constructor on exact sharing.
    /// No read, write or operation body belongs in the constructor function.
    /// Fresh pre-open validations may be supplied separately; their errors or
    /// progress callback errors are never classified as constructor contention.
    /// </summary>
    internal async Task<FileStream> OpenFileAsync(Func<FileStream> open,
        Func<Task>? onSharing=null,Action? validateBeforeOpen=null,CancellationToken token=default,Func<Task>? keepAlive=null)
    {
        ArgumentNullException.ThrowIfNull(open);
        while(true)
        {
            token.ThrowIfCancellationRequested();
            validateBeforeOpen?.Invoke();
            try{return open();}
            catch(IOException failure) when(IsSharingFailure(failure))
            {
                if(onSharing!=null)await onSharing();
                await WaitAsync(token,keepAlive);
            }
        }
    }
}
