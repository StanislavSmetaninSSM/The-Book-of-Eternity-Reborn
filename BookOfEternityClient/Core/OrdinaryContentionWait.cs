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

    // Original identity is retained only after the real data constructor
    // reports sharing. Mere observation of a name does not bind a fresh seed.
    internal sealed class OriginalRead
    {
        private TrustedLocalFileScope.OriginalReadIdentity? occupiedIdentity;
        private bool occupied;

        internal string Observe(TrustedLocalFileScope scope, string path,
            out TrustedLocalFileScope.OriginalReadIdentity? observed,
            Func<string, TrustedLocalFileScope.EntryKind>? observeParent = null,
            Func<string, (TrustedLocalFileScope.EntryKind Kind, TrustedLocalFileScope.OriginalReadIdentity? Identity)>? observeLeaf = null)
        {
            var admitted = scope.ValidateFileWithIdentity(path, out observed, observeParent, observeLeaf);
            RequireOriginal(observed);
            return admitted;
        }

        internal void MarkBusy(TrustedLocalFileScope.OriginalReadIdentity? observed)
        {
            if (occupied) { RequireOriginal(observed); return; }
            if (observed == null && (OperatingSystem.IsLinux() || OperatingSystem.IsWindows()))
                throw new InvalidDataException("The occupied original has no observed file identity.");
            occupiedIdentity = observed;
            occupied = true;
        }

        // Bind only after a real classified constructor refusal. The
        // pre-open name and fresh occupied name must agree; this is shared
        // by physical scopes which do not have a canonical opening gate.
        internal void MarkBusy(TrustedLocalFileScope scope, string path,
            TrustedLocalFileScope.OriginalReadIdentity? before)
        {
            _ = Observe(scope, path, out var occupiedIdentity);
            if (before != null && before != occupiedIdentity)
                throw new InvalidDataException("The occupied original file identity changed during acquisition.");
            MarkBusy(occupiedIdentity);
        }

        internal void RequireOriginal(TrustedLocalFileScope.OriginalReadIdentity? observed)
        {
            if (occupied && occupiedIdentity != observed)
                throw new InvalidDataException("The occupied original file identity changed while waiting.");
        }

        internal void VerifyOpened(TrustedLocalFileScope scope, string path, FileStream stream) =>
            VerifyOpened(scope, path, stream.SafeFileHandle);

        internal void VerifyOpened(TrustedLocalFileScope scope, string path,
            Microsoft.Win32.SafeHandles.SafeFileHandle handle, bool requireCurrentMatch = false,
            TrustedLocalFileScope.OriginalReadIdentity? before = null)
        {
            if ((!occupied || occupiedIdentity == null) && !requireCurrentMatch && before == null) return;
            var opened = TrustedLocalFileScope.ReadOpenedIdentity(handle);
            if (before != null && opened != before)
                throw new InvalidDataException("The opened original file identity changed during acquisition.");
            RequireOriginal(opened);
            _ = Observe(scope, path, out var named);
            if (requireCurrentMatch && (opened == null || opened != named))
                throw new InvalidDataException("The opened original does not match the current file name.");
        }
    }

    /// <summary>
    /// Classifies only an IOException from an exact supported FileStream
    /// constructor. Never use this to retry a read/write/body or permission
    /// failure. Linux .NET's flock EWOULDBLOCK is raw errno 11.
    /// </summary>
    internal static bool IsSharingFailure(IOException failure) =>
        OperatingSystem.IsLinux() ? failure.HResult==11 :
        OperatingSystem.IsWindows() && (failure.HResult&0xffff) is 32 or 33;

    // Exception provenance matters after a publication body has run. A
    // callback or later IO may have the same numeric code without occupying
    // the original constructor. Only this exact open boundary can tag it.
    private sealed class PublicationConstructorSharing : IOException
    {
        internal PublicationConstructorSharing(IOException original):base(original.Message,original)
        { HResult=original.HResult; }
    }

    internal static FileStream OpenPublicationFile(string path,FileMode mode,FileAccess access,FileShare share,
        int bufferSize=4096,FileOptions options=FileOptions.None)
    {
        try {return new FileStream(path,mode,access,share,bufferSize,options);}
        catch(IOException failure) when(IsSharingFailure(failure))
        {throw new PublicationConstructorSharing(failure);}
    }

    internal static bool IsPublicationConstructorSharing(Exception? failure) =>
        failure is PublicationConstructorSharing;

    // The actual native CreateFile call knows its Win32 error independently
    // of the managed wrapper's generic IOException HResult. Only that call
    // may carry this provenance forward; later disposition failures must not.
    internal static Exception TagNativePublicationOpenFailure(Exception failure, int nativeError) =>
        failure is IOException io && nativeError is 32 or 33
            ? new PublicationConstructorSharing(io) : failure;

    /// <summary>
    /// A transaction may be attempted again only after its publisher has
    /// independently established RolledBack. Unknown or committed effects are
    /// never retryable. Exact sharing does not exhaust the former legacy
    /// short retry budget; other preexisting legacy transient outcomes retain
    /// their finite limit until their originating boundary can be classified.
    /// </summary>
    internal static bool CanRetryConfirmedRollback(TrustedLocalPublicationOutcome outcome,
        int priorAttempts,int legacyAttemptLimit,bool allowLegacyUnclassifiedRetry=true)
    {
        if(outcome.Disposition!=TrustedLocalPublicationDisposition.RolledBack||
            outcome.Failure==null||outcome.Failure is InvalidDataException)return false;
        if(IsPublicationConstructorSharing(outcome.Failure))return true;
        // A sharing-shaped failure from the operation body is not an
        // acquisition conflict. Do not hold a command indefinitely on it.
        if(outcome.Failure is IOException io&&IsSharingFailure(io))return false;
        return allowLegacyUnclassifiedRetry && priorAttempts<legacyAttemptLimit-1 &&
            (outcome.Failure is IOException or UnauthorizedAccessException);
    }

    internal async Task WaitAfterConfirmedRollbackAsync(TrustedLocalPublicationOutcome outcome,
        CancellationToken token=default,Func<Task>? keepAlive=null)
    {
        if(outcome.Disposition!=TrustedLocalPublicationDisposition.RolledBack)
            throw new InvalidOperationException("An unconfirmed or committed publication cannot be retried.");
        if(IsPublicationConstructorSharing(outcome.Failure))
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

    // An exact logical queue retirement is a scheduling notification, not a
    // physical sharing observation. Keep the existing timer and progress
    // slices as fallback, but permit a verified retired-marker notification
    // to end this scheduling sleep. Other physical waits never use this path.
    internal async Task WaitForSchedulingNotificationAsync(Task notification,
        Func<bool> originalMarkerRetired,CancellationToken token=default,Func<Task>? keepAlive=null)
    {
        token.ThrowIfCancellationRequested();
        var delay=NextDelay();
        var clock=System.Diagnostics.Stopwatch.StartNew();
        var observeNotification=true;
        while(true)
        {
            token.ThrowIfCancellationRequested();
            if(observeNotification && notification.IsCompleted)
            {
                observeNotification=false;
                if(originalMarkerRetired())
                {
                    token.ThrowIfCancellationRequested();
                    return;
                }
                // A spurious/unchanged marker event is not a new access
                // attempt. Finish the same timer without using that signal.
            }
            var remaining=delay-clock.Elapsed;
            if(remaining<=TimeSpan.Zero)break;
            var slice=keepAlive!=null && remaining>TimeSpan.FromSeconds(1)
                ? TimeSpan.FromSeconds(1):remaining;
            if(observeNotification)
            {
                try
                {
                    await notification.WaitAsync(slice,token);
                    continue; // validate the exact marker at the loop head
                }
                catch(TimeoutException) { } // this original progress slice elapsed
            }
            else await Task.Delay(slice,token);
            token.ThrowIfCancellationRequested();
            if(clock.Elapsed<delay && keepAlive!=null)await keepAlive();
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
    internal FileStream OpenFile(Func<FileStream> open,Action? validateBeforeOpen=null,
        CancellationToken token=default,Action? onSharing=null,Action? keepAlive=null)
    {
        ArgumentNullException.ThrowIfNull(open);
        while(true)
        {
            token.ThrowIfCancellationRequested();
            validateBeforeOpen?.Invoke();
            try{return open();}
            catch(IOException failure) when(IsSharingFailure(failure))
            {
                onSharing?.Invoke();
                Wait(token,keepAlive);
            }
        }
    }

    // Direct text sources used to call File.ReadAllText[Async] independently.
    // The common wrapper preserves their sharing mode and BOM decoding. It
    // retries only the exact constructor, not a callback, decode, or read body.
    internal static async Task<string> ReadTextAsync(string physicalPath,Action? validateOriginal=null,
        CancellationToken token=default)
    {
        await using var stream=await new OrdinaryContentionWait().OpenFileAsync(
            ()=>new FileStream(physicalPath,FileMode.Open,FileAccess.Read,FileShare.Read,4096,
                FileOptions.Asynchronous|FileOptions.SequentialScan),
            validateBeforeOpen:validateOriginal,token:token);
        using var reader=new StreamReader(stream,System.Text.Encoding.UTF8,detectEncodingFromByteOrderMarks:true,
            bufferSize:1024,leaveOpen:true);
        var content=await reader.ReadToEndAsync(token);
        validateOriginal?.Invoke();
        return content;
    }

    internal static string ReadText(string physicalPath,Action? validateOriginal=null,
        CancellationToken token=default)
    {
        using var stream=new OrdinaryContentionWait().OpenFile(
            ()=>new FileStream(physicalPath,FileMode.Open,FileAccess.Read,FileShare.Read,4096,
                FileOptions.SequentialScan),validateBeforeOpen:validateOriginal,token:token);
        using var reader=new StreamReader(stream,System.Text.Encoding.UTF8,detectEncodingFromByteOrderMarks:true,
            bufferSize:1024,leaveOpen:true);
        var content=reader.ReadToEnd();
        validateOriginal?.Invoke();
        return content;
    }

}
