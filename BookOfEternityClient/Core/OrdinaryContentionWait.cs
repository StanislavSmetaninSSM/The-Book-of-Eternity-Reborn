namespace BookOfEternityClient.Core;

/// <summary>
/// Waits for a verified transient acquisition conflict in one original operation.
/// The object holds only its progress through a bounded backoff schedule; it
/// grants no file, session, or command authority. Callers keep their exact
/// owner/path checks, cancellation and immutable command outcome contract.
/// </summary>
internal sealed class OrdinaryContentionWait
{
    private const int InitialMilliseconds=50;
    private const int MaximumMilliseconds=1000;
    private int nextMilliseconds=InitialMilliseconds;

    /// <summary>
    /// Classifies only an IOException from an exact supported FileStream
    /// constructor. Never use this to retry a read/write/body or permission
    /// failure. Linux .NET's flock EWOULDBLOCK is raw errno 11.
    /// </summary>
    internal static bool IsSharingFailure(IOException failure) =>
        OperatingSystem.IsLinux() ? failure.HResult==11 :
        OperatingSystem.IsWindows() && (failure.HResult&0xffff) is 32 or 33;

    internal TimeSpan NextDelay()
    {
        var delay=nextMilliseconds;
        nextMilliseconds=Math.Min(MaximumMilliseconds,delay*2);
        return TimeSpan.FromMilliseconds(delay);
    }

    internal Task WaitAsync(CancellationToken token=default)
    {
        token.ThrowIfCancellationRequested();
        return Task.Delay(NextDelay(),token);
    }

    internal void Wait(CancellationToken token=default)
    {
        token.ThrowIfCancellationRequested();
        var delay=NextDelay();
        if(token.CanBeCanceled)
        {
            if(token.WaitHandle.WaitOne(delay))token.ThrowIfCancellationRequested();
        }
        else Thread.Sleep(delay);
        token.ThrowIfCancellationRequested();
    }

    /// <summary>
    /// Repeats only the supplied FileStream constructor on exact sharing.
    /// No read, write or operation body belongs in the constructor function.
    /// Fresh pre-open validations may be supplied separately; their errors or
    /// progress callback errors are never classified as constructor contention.
    /// </summary>
    internal async Task<FileStream> OpenFileAsync(Func<FileStream> open,
        Func<Task>? onSharing=null,Action? validateBeforeOpen=null,CancellationToken token=default)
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
                await WaitAsync(token);
            }
        }
    }
}
