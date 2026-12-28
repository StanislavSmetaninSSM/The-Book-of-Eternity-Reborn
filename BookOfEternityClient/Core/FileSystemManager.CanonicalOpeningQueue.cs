using System.Diagnostics;
using System.Globalization;

namespace BookOfEternityClient.Core;

public partial class FileSystemManager
{
    // A scheduling-only advertisement for an original indefinitely waiting
    // admission. Publication is a separate closed marker after the unique
    // native exclusive owner is held. No PID/mtime or file contents grant
    // authority; an abandoned marker cannot keep a queue alive.
    private const string CanonicalOpeningTicketPrefix = "canonical-opening-wait-";
    private static bool SupportsCanonicalOpeningTickets => OperatingSystem.IsLinux() || OperatingSystem.IsWindows();

    private sealed class CanonicalOpeningTicket(
        FileSystemManager files, TrustedLocalFileScope scope, string ownerPath,
        string readyPath, FileStream owner,
        TrustedLocalFileScope.OriginalReadIdentity ownerIdentity,
        TrustedLocalFileScope.OriginalReadIdentity readyIdentity) : IDisposable
    {
        private bool closed;
        internal string ReadyName => Path.GetFileName(readyPath);

        internal void RequireCurrent()
        {
            ObjectDisposedException.ThrowIf(closed, this);
            files.EnsureRuntimePathIsSafe(ownerPath);
            files.EnsureRuntimePathIsSafe(readyPath);
            _ = scope.ValidateFileWithIdentity(ownerPath, out var namedOwner);
            _ = scope.ValidateFileWithIdentity(readyPath, out var namedReady);
            if (namedOwner != ownerIdentity || namedReady != readyIdentity ||
                TrustedLocalFileScope.ReadOpenedIdentity(owner.SafeFileHandle) != ownerIdentity)
                throw new InvalidDataException("The original canonical opening wait ticket changed identity.");
            files.RequireDistinctOpeningTicketFiles(scope,ownerIdentity,readyIdentity);
        }

        public void Dispose()
        {
            if (closed) return;
            closed = true;
            // Remove only our exact ready name while still owning its native
            // descriptor. Even if cleanup fails, close the owner: a stale
            // advertisement then has no live scheduling authority.
            try { files.DeleteRetiredOpeningTicketName(scope,readyPath,readyIdentity); }
            finally
            {
                try { owner.Dispose(); }
                finally { files.DeleteRetiredOpeningTicketName(scope,ownerPath,ownerIdentity); }
            }
        }
    }

    private CanonicalOpeningTicket PublishCanonicalOpeningTicket(string parentPath, TrustedLocalFileScope scope)
    {
        var stem=CanonicalOpeningTicketPrefix+Stopwatch.GetTimestamp().ToString("x16",CultureInfo.InvariantCulture)
            +"-"+Guid.NewGuid().ToString("N");
        var ownerPath=Path.Combine(parentPath,stem+".owner");
        var readyPath=Path.Combine(parentPath,stem+".ready");
        using var parent=EnsureStableRuntimeDirectory(parentPath);
        EnsureRuntimePathIsSafe(ownerPath);
        EnsureRuntimePathIsSafe(readyPath);
        var owner=new FileStream(ownerPath,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,1);
        TrustedLocalFileScope.OriginalReadIdentity? ownerIdentity=null,readyIdentity=null;
        try
        {
            ownerIdentity=TrustedLocalFileScope.ReadOpenedIdentity(owner.SafeFileHandle)
                ?? throw new InvalidDataException("The canonical opening waiter has no native file identity.");
            _=scope.ValidateFileWithIdentity(ownerPath,out var namedOwner);
            if(namedOwner!=ownerIdentity)throw new InvalidDataException("The original canonical opening waiter changed identity.");
            // Validate its actual root identity before advertising a live wait.
            RequireDistinctOpeningTicketFiles(scope,ownerIdentity.Value,null);
            using(var ready=new FileStream(readyPath,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,1))
            {
                readyIdentity=TrustedLocalFileScope.ReadOpenedIdentity(ready.SafeFileHandle)
                    ?? throw new InvalidDataException("The canonical opening ready marker has no native file identity.");
                _=scope.ValidateFileWithIdentity(readyPath,out var namedReady);
                if(namedReady!=readyIdentity)throw new InvalidDataException("The canonical opening ready marker changed identity.");
            }
            var ticket=new CanonicalOpeningTicket(this,scope,ownerPath,readyPath,owner,
                ownerIdentity.Value,readyIdentity.Value);
            ticket.RequireCurrent();
            return ticket;
        }
        catch(Exception original)
        {
            // Preserve the original refusal; remove only names we actually
            // created and identified. Failed cleanup is diagnostic, not a grant.
            try
            {
                if(readyIdentity is { } ready)DeleteRetiredOpeningTicketName(scope,readyPath,ready);
            }
            catch(Exception cleanup){original.Data["CanonicalOpeningReadyCleanupFailure"]=cleanup;}
            finally
            {
                owner.Dispose();
                if(ownerIdentity is { } id)
                    try {DeleteRetiredOpeningTicketName(scope,ownerPath,id);}
                    catch(Exception cleanup){original.Data["CanonicalOpeningOwnerCleanupFailure"]=cleanup;}
            }
            throw;
        }
    }

    private void RequireDistinctOpeningTicketFiles(TrustedLocalFileScope scope,
        TrustedLocalFileScope.OriginalReadIdentity owner,TrustedLocalFileScope.OriginalReadIdentity? ready)
    {
        _=scope.ValidateFileWithIdentity(CanonicalOpeningLockPath,out var opening);
        _=scope.ValidateFileWithIdentity(CanonicalWriteLockPath,out var canonical);
        if(owner==opening || owner==canonical || ready==owner ||
            ready!=null && (ready==opening || ready==canonical))
            throw new InvalidDataException("A canonical opening wait ticket aliases an admission lock.");
    }

    private void DeleteExactOpeningTicketName(TrustedLocalFileScope scope,string path,
        TrustedLocalFileScope.OriginalReadIdentity identity)
    {
        EnsureRuntimePathIsSafe(path);
        _=scope.ValidateFileWithIdentity(path,out var observed);
        if(observed==null)return;
        if(observed!=identity)throw new InvalidDataException("A retired canonical opening ticket changed identity.");
        File.Delete(path);
    }

    private void DeleteRetiredOpeningTicketName(TrustedLocalFileScope scope,string path,
        TrustedLocalFileScope.OriginalReadIdentity identity)
    {
        try {DeleteExactOpeningTicketName(scope,path,identity);}
        catch(IOException busy) when(OperatingSystem.IsWindows() && (busy.HResult&0xffff) is 32 or 33)
        {
            // A metadata observer can briefly prevent Windows deletion.
            // The exact original is retiring or has already been proved
            // abandoned. Cleanup sharing cannot turn it into a live
            // waiter; future scans reobserve it without caching this fact.
        }
    }

    private static bool IsCanonicalOpeningReadyName(string name)
    {
        if(!name.StartsWith(CanonicalOpeningTicketPrefix,StringComparison.Ordinal) ||
            !name.EndsWith(".ready",StringComparison.Ordinal))return false;
        var id=name.AsSpan(CanonicalOpeningTicketPrefix.Length,
            name.Length-CanonicalOpeningTicketPrefix.Length-".ready".Length);
        return id.Length==49 && id[16]=='-' &&
            ulong.TryParse(id[..16],NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out _) &&
            Guid.TryParseExact(id[17..],"N",out _);
    }

    // A fast unoccupied path enumerates the small private runtime lock
    // directory only, without retaining a listing across calls or recovery.
    // The gate entrant repeats the observation under that gate to close the
    // publication race. Ordering starts at the visible ticket, not at an
    // unpublished concurrent arrival.
    private sealed record EarlierCanonicalOpeningTicket(IOException Sharing,string ReadyPath,
        TrustedLocalFileScope.OriginalReadIdentity ReadyIdentity);

    private EarlierCanonicalOpeningTicket? ObserveEarlierCanonicalOpeningTicket(string parentPath,TrustedLocalFileScope scope,
        CanonicalOpeningTicket? own)
    {
        if(!SupportsCanonicalOpeningTickets)return null;
        own?.RequireCurrent();
        var earlier=Directory.EnumerateFiles(parentPath,CanonicalOpeningTicketPrefix+"*.ready")
            .Where(path=>IsCanonicalOpeningReadyName(Path.GetFileName(path)))
            .Where(path=>own==null || StringComparer.Ordinal.Compare(Path.GetFileName(path),own.ReadyName)<0)
            .OrderBy(path=>path,StringComparer.Ordinal);
        foreach(var readyPath in earlier)
        {
            EnsureRuntimePathIsSafe(readyPath);
            _=scope.ValidateFileWithIdentity(readyPath,out var ready);
            if(ready==null)continue; // normal retirement raced enumeration
            var ownerPath=Path.ChangeExtension(readyPath,".owner");
            EnsureRuntimePathIsSafe(ownerPath);
            _=scope.ValidateFileWithIdentity(ownerPath,out var owner);
            if(owner==null)
            {
                DeleteRetiredOpeningTicketName(scope,readyPath,ready.Value);
                continue;
            }
            RequireDistinctOpeningTicketFiles(scope,owner.Value,ready);
            FileStream probe;
            try {probe=new FileStream(ownerPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None,1);}
            catch(IOException sharing) when(IsSupportedConstructorSharingFailure(sharing))
            {
                _=scope.ValidateFileWithIdentity(readyPath,out var currentReady);
                if(currentReady==null)continue;
                _=scope.ValidateFileWithIdentity(ownerPath,out var currentOwner);
                // Retirement can remove both names between the observations.
                // The marker's disappearance ends the scheduling claim.
                _=scope.ValidateFileWithIdentity(readyPath,out var currentReadyAgain);
                if(currentReadyAgain==null)continue;
                if(currentReady!=ready || currentReadyAgain!=ready || currentOwner!=null && currentOwner!=owner)
                    throw new InvalidDataException("The visible original canonical opening waiter changed identity.");
                if(currentOwner==null)
                {
                    // The original may have retired while its optional marker
                    // deletion was refused. No live native name remains.
                    DeleteRetiredOpeningTicketName(scope,readyPath,ready.Value);
                    continue;
                }
                return new EarlierCanonicalOpeningTicket(sharing,readyPath,ready.Value); // exact live native refusal
            }
            catch(FileNotFoundException)
            {
                // A normal owner removes its ready marker before closing and
                // unlinking its unique native owner name.
                _=scope.ValidateFileWithIdentity(readyPath,out var currentReady);
                if(currentReady==null)continue;
                if(currentReady!=ready)throw new InvalidDataException("The original opening marker changed identity.");
                _=scope.ValidateFileWithIdentity(ownerPath,out var currentOwner);
                if(currentOwner!=null)throw new InvalidDataException("The original opening owner was replaced.");
                DeleteRetiredOpeningTicketName(scope,readyPath,ready.Value);
                continue;
            }
            using(probe)
            {
                _=scope.ValidateFileWithIdentity(ownerPath,out var currentOwner);
                _=scope.ValidateFileWithIdentity(readyPath,out var currentReady);
                if(currentReady==null)continue;
                if(currentReady!=ready || currentOwner!=owner ||
                    TrustedLocalFileScope.ReadOpenedIdentity(probe.SafeFileHandle)!=owner)
                    throw new InvalidDataException("The retired canonical opening owner changed identity.");
                // Process exit/cancellation has released the original lock.
                // No new operation ever reuses this unique nonce.
                DeleteRetiredOpeningTicketName(scope,readyPath,ready.Value);
            }
            DeleteRetiredOpeningTicketName(scope,ownerPath,owner.Value);
        }
        return null;
    }

    // Non-authoritative, one-original-ready-name notification. A normal
    // retirement can end a logical queue sleep while the next physical
    // attempt must still perform all live identity and sharing checks.
    // Directory notification failure never changes the actual wait policy.
    private sealed class OpeningTicketRetirementNotification : IDisposable
    {
        private readonly FileSystemManager files;
        private readonly TrustedLocalFileScope scope;
        private readonly EarlierCanonicalOpeningTicket original;
        private readonly FileSystemWatcher watcher;
        private readonly TaskCompletionSource signal=new(TaskCreationOptions.RunContinuationsAsynchronously);

        private OpeningTicketRetirementNotification(FileSystemManager files,TrustedLocalFileScope scope,
            EarlierCanonicalOpeningTicket original,FileSystemWatcher watcher)
        {
            this.files=files;this.scope=scope;this.original=original;this.watcher=watcher;
            watcher.Deleted+=OnDeleted;
            watcher.Renamed+=OnRenamed;
            // Errors/overflow do not signal retirement. The original common
            // timer remains the authoritative fallback for missed events.
        }

        private void OnDeleted(object sender,FileSystemEventArgs args)
        {
            if(StringComparer.Ordinal.Equals(args.Name,Path.GetFileName(original.ReadyPath)))
                signal.TrySetResult();
        }

        private void OnRenamed(object sender,RenamedEventArgs args)
        {
            if(StringComparer.Ordinal.Equals(args.OldName,Path.GetFileName(original.ReadyPath)))
                signal.TrySetResult();
        }

        internal Task Signal=>signal.Task;

        internal bool OriginalMarkerRetired()
        {
            files.EnsureRuntimePathIsSafe(original.ReadyPath);
            _=scope.ValidateFileWithIdentity(original.ReadyPath,out var observed);
            if(observed==null)return true;
            if(observed!=original.ReadyIdentity)
                throw new InvalidDataException("The notified original canonical opening marker changed identity.");
            return false;
        }

        internal static OpeningTicketRetirementNotification? TryCreate(
            FileSystemManager files,TrustedLocalFileScope scope,EarlierCanonicalOpeningTicket original)
        {
            FileSystemWatcher? watcher=null;
            OpeningTicketRetirementNotification? subscription=null;
            try
            {
                watcher=new FileSystemWatcher(Path.GetDirectoryName(original.ReadyPath)!,
                    Path.GetFileName(original.ReadyPath))
                {IncludeSubdirectories=false,NotifyFilter=NotifyFilters.FileName};
                subscription=new(files,scope,original,watcher);
                watcher.EnableRaisingEvents=true;
            }
            catch(Exception unavailable) when(unavailable is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
                // Optional notification only: unsupported/limited native
                // watchers must not prevent the ordinary timer-based wait.
                if(subscription!=null)subscription.Dispose();else watcher?.Dispose();
                return null;
            }
            catch
            {
                if(subscription!=null)subscription.Dispose();else watcher?.Dispose();
                throw;
            }
            try
            {
                // Cover a deletion between the original busy probe and
                // subscription. A same-name replacement is never adopted.
                if(subscription.OriginalMarkerRetired())subscription.signal.TrySetResult();
                return subscription;
            }
            catch {subscription.Dispose();throw;}
        }

        public void Dispose()
        {
            watcher.Deleted-=OnDeleted;
            watcher.Renamed-=OnRenamed;
            watcher.Dispose();
        }
    }

}
