using System.Runtime.InteropServices;
using BookOfEternityClient.Services.GmRuntime;
using Microsoft.Win32.SafeHandles;

namespace BookOfEternityClient.Core;

internal enum MainRunIoStage { NamespaceCreated, BeforeNamespaceParentFlush, Staged, FileFlushed, Renamed, DirectoryFlushed, Readback, WindowsFileAcknowledged, BeforePreparedCas, BeforeOriginalPlannedCompare }

// One bounded schema1 metadata CAS, below canonical recovery. The original guard
// lives outside the initialization namespace and is never released on metadata debt.
internal sealed class GmSessionRunPersistence
{
    private readonly GmMainOwnerGuard _guard;
    private readonly Action<MainRunIoStage>? _observe;
    private Pending? _pending;
    private enum OriginalOpenWait { None, Compare, DurableReadback }
    private OriginalOpenWait _originalOpenWait;
    private bool _created;
    private sealed record Pending(byte[]? Before, byte[] After, string Stage);
    internal bool HasDebt => _pending != null;
    internal bool HasOriginalPublicationWait => _pending!=null && _originalOpenWait!=OriginalOpenWait.None;
    internal bool IsOriginalPublicationWait(byte[]? before,GmSessionRunRecord after) =>
        HasOriginalPublicationWait && Equal(_pending!.Before,before) &&
        Equal(_pending.After,GmSessionRunRecordCodec.Encode(after));
    internal string DirectoryPath => Path.Combine(_guard.Root,".boe_runtime","gm-runs");
    internal string RecordPath => Path.Combine(DirectoryPath,"main.json");
    internal GmSessionRunPersistence(GmMainOwnerGuard guard,Action<MainRunIoStage>? observe=null)
    {
        if(!OperatingSystem.IsWindows() && (!OperatingSystem.IsLinux() || RuntimeInformation.ProcessArchitecture!=Architecture.X64))
            throw new PlatformNotSupportedException("Main run durability adapter is not qualified on this platform.");
        _guard=guard;_observe=observe;
    }
    /// <summary>
    /// Reads bounded main-run metadata after fresh root, namespace and file admission.
    /// </summary>
    /// <param name="root">
    /// The absolute trusted-local root whose parent must exist as an ordinary directory.
    /// </param>
    /// <param name="ownStage">
    /// An optional caller-owned staging path permitted alongside main.json; <see langword="null"/> permits none.
    /// </param>
    /// <param name="observations">
    /// Optional directory DATA context for this synchronous admission; null preserves fresh independent helpers.
    /// Leaf classification, namespace enumeration and record bytes are never supplied by this context.
    /// </param>
    /// <returns>
    /// The complete bounded record bytes, or <see langword="null"/> when the admitted run namespace is absent.
    /// Invalid namespace contents and metadata read failures propagate.
    /// </returns>
    internal static byte[]? Read(string root,string? ownStage=null,AdmissionDirectoryObservations? observations=null) =>
        ReadCore(root,ownStage,observations,allowReselection:true)?.Bytes;

    private static (byte[] Bytes,GmSessionRunRecord Record)? ReadCore(string root,string? ownStage,AdmissionDirectoryObservations? observations,bool allowReselection,
        bool retryableFinalRecordOpen=false)
    {
        // Join tolerates null so construction retains the original invalid-root refusal before target admission.
        var dir=Path.Join(root,".boe_runtime","gm-runs");
        Func<string,TrustedLocalFileScope.EntryKind>? observeEntry=observations==null?null:observations.Observe;
        var scope=TrustedLocalFileScope.CreateAndObserveNamespace(root,dir,out var observed,observeEntry);
        if(observed.BlockingFileAncestor!=null)throw Invalid();
        if(observed.Kind==TrustedLocalNamespaceKind.Missing)return allowReselection?null:throw Invalid();
        dir=observeEntry==null?scope.ValidateDirectory(dir,false):scope.ValidateDirectory(dir,false,observeEntry);
        if(ownStage!=null)ownStage=observeEntry==null?scope.ValidateFile(ownStage):scope.ValidateFile(ownStage,true,observeEntry);
        var main=Path.Combine(dir,"main.json");
        string? foreign=null;
        foreach(var p in Directory.EnumerateFileSystemEntries(dir))
        {
            if(p==main || p==ownStage)continue;
            if(ownStage!=null || foreign!=null || !IsExactStageName(Path.GetFileName(p)))throw Invalid();
            foreign=p;
        }
        if(foreign!=null)
        {
            // A staging name is not evidence of authority. Only an exact
            // exclusive-open conflict, with the original root guard also held,
            // can be offered as a short read-only wait to pre-admission callers.
            var open=ProbeExclusiveOpen(scope,foreign);
            if(open==ExclusiveOpen.Busy &&
                ProbeExclusiveOpen(scope,Path.Combine(root,".boe_runtime","locks","gm-main-owner.lock"))==ExclusiveOpen.Busy)
                throw new MetadataPublicationBusy(foreign);
            if(open==ExclusiveOpen.Missing && allowReselection)
                return ReadCore(root,null,null,allowReselection:false,retryableFinalRecordOpen:retryableFinalRecordOpen);
            throw Invalid();
        }
        return ReadBoundedCore(scope,main,observations,retryableFinalRecordOpen);
    }

    private static bool IsExactStageName(string name) =>
        name.Length==41 && name.StartsWith("main-",StringComparison.Ordinal) &&
        name.EndsWith(".tmp",StringComparison.Ordinal) &&
        name.AsSpan(5,32).IndexOfAnyExcept("0123456789abcdef")<0;

    private enum ExclusiveOpen { Available, Missing, Busy }

    private static ExclusiveOpen ProbeExclusiveOpen(TrustedLocalFileScope scope,string path)
    {
        var admitted=scope.ValidateFile(path);
        FileStream stream;
        try { stream=new FileStream(admitted,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete,1); }
        catch(FileNotFoundException) { return ExclusiveOpen.Missing; }
        catch(DirectoryNotFoundException) { return ExclusiveOpen.Missing; }
        catch(IOException failure) when(FileSystemManager.IsSupportedConstructorSharingFailure(failure))
        { return ExclusiveOpen.Busy; }
        stream.Dispose();
        return ExclusiveOpen.Available;
    }

    internal sealed class MetadataPublicationBusy : IOException
    {
        internal readonly string Stage;
        internal MetadataPublicationBusy(string stage) : base("Original Main metadata publication is busy.")
        { Stage=stage; Data[RefusalMarker]=true; }
    }

    // The caller must not hold a physical lease, borrowed Main access, or
    // still owe the bridge a command frame. This tests only availability.
    internal static async Task WaitForMetadataPublicationAsync(string root,MetadataPublicationBusy busy,CancellationToken cancellation,Func<Task>? onPreSendWait=null)
    {
        var scope=new TrustedLocalFileScope([root]);
        var guard=Path.Combine(root,".boe_runtime","locks","gm-main-owner.lock");
        var contention=new OrdinaryContentionWait();
        while(true)
        {
            cancellation.ThrowIfCancellationRequested();
            if(ProbeExclusiveOpen(scope,busy.Stage)!=ExclusiveOpen.Busy)break;
            if(ProbeExclusiveOpen(scope,guard)!=ExclusiveOpen.Busy)throw Invalid();
            if(onPreSendWait!=null)await onPreSendWait();
            await contention.WaitAsync(cancellation,onPreSendWait);
        }
        // The real writer closes the stage handle before renaming. Give that
        // narrowly observed transition one opportunity to settle, then return
        // to full strict admission. An unlocked leftover is never accepted.
        await Task.Delay(50,cancellation);
    }

    internal sealed class MainRecordOpenBusy(IOException inner)
        : IOException("Original Main record is busy before it can be read.",inner);

    internal static byte[]? ReadWithTaggedFinalRecordOpen(string root,AdmissionDirectoryObservations? observations=null) =>
        ReadCore(root,null,observations,allowReselection:true,retryableFinalRecordOpen:true)?.Bytes;

    /// <summary>
    /// Returns the strict immutable interpretation computed by this exact fresh
    /// tagged record read, with the identical namespace, sharing and refusal path.
    /// No result or permission is retained across calls or retry attempts.
    /// </summary>
    internal static GmSessionRunRecord? ReadRecordWithTaggedFinalRecordOpen(string root,
        AdmissionDirectoryObservations? observations = null) =>
        ReadCore(root,null,observations,allowReselection:true,retryableFinalRecordOpen:true)?.Record;

    internal static Task<byte[]?> ReadBeforeSendAsync(string root,CancellationToken cancellation,Func<Task>? onPreSendWait=null)
        => ReadWithPublicationWaitAsync(root,cancellation,onPreSendWait);

    // A completed, bound receipt is already retained. Waiting on this
    // consistency check cannot send, retry, or authorize any command.
    internal static Task<byte[]?> ReadForReceiptVerificationAsync(string root)
        => ReadWithPublicationWaitAsync(root,CancellationToken.None,null);

    private static async Task<byte[]?> ReadWithPublicationWaitAsync(string root,CancellationToken cancellation,Func<Task>? onWait)
    {
        var witnessedExistingRecordOrStage=false;
        var contention=new OrdinaryContentionWait();
        while(true)
        {
            cancellation.ThrowIfCancellationRequested();
            try
            {
                var result=ReadCore(root,null,null,allowReselection:true,retryableFinalRecordOpen:true)?.Bytes;
                return witnessedExistingRecordOrStage && result==null?throw Invalid():result;
            }
            catch(MetadataPublicationBusy busy)
            {
                witnessedExistingRecordOrStage=true;
                await WaitForMetadataPublicationAsync(root,busy,cancellation,onWait);
            }
            catch(MainRecordOpenBusy)
            {
                witnessedExistingRecordOrStage=true;
                if(onWait!=null)await onWait();
                await contention.WaitAsync(cancellation,onWait);
            }
        }
    }
    /// <summary>
    /// Reads and decodes the original bounded file after ordinary file admission.
    /// </summary>
    /// <param name="scope">
    /// Original grants used to validate the requested file.
    /// </param>
    /// <param name="path">
    /// Fully qualified required main record or owned staging file.
    /// </param>
    /// <param name="observations">
    /// Optional invocation-local directory DATA; null keeps independent fresh checks.
    /// </param>
    /// <returns>
    /// Fresh complete bytes after length, exact EOF and schema validation.
    /// </returns>
    internal static byte[] ReadBounded(TrustedLocalFileScope scope,string path,AdmissionDirectoryObservations? observations=null,
        bool retryableFinalRecordOpen=false) => ReadBoundedCore(scope,path,observations,retryableFinalRecordOpen).Bytes;

    // Standalone launcher has already observed a Main name and must obtain
    // exactly that occupied source before any IPC stop/restart. It owns no
    // Main/canonical lease and neither recovers a stage nor grants authority.
    internal static async Task<GmSessionRunIdentity> ReadOriginalStopExpectationAsync(string root,
        CancellationToken cancellation,Func<Task>? onWait=null)
    {
        var scope=new TrustedLocalFileScope([root]);
        var path=Path.Combine(root,".boe_runtime","gm-runs","main.json");
        var originalRead=new OrdinaryContentionWait.OriginalRead();
        var contention=new OrdinaryContentionWait();
        while(true)
        {
            cancellation.ThrowIfCancellationRequested();
            try{return ReadBoundedCore(scope,path,null,true,originalRead).Record.Identity;}
            catch(MainRecordOpenBusy)
            {
                if(onWait!=null)await onWait();
                await contention.WaitAsync(cancellation,onWait);
            }
        }
    }

    private static (byte[] Bytes,GmSessionRunRecord Record) ReadBoundedCore(TrustedLocalFileScope scope,string path,
        AdmissionDirectoryObservations? observations,bool retryableFinalRecordOpen,OrdinaryContentionWait.OriginalRead? originalRead=null)
    {
        TrustedLocalFileScope.OriginalReadIdentity? observed=null;
        var admitted=originalRead!=null?originalRead.Observe(scope,path,out observed)
            :observations==null?scope.ValidateFile(path,false):scope.ValidateFile(path,false,observations.Observe);
        FileStream stream;
        try { stream=new FileStream(admitted,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete); }
        catch(IOException failure) when(retryableFinalRecordOpen && FileSystemManager.IsSupportedConstructorSharingFailure(failure))
        { originalRead?.MarkBusy(observed);throw new MainRecordOpenBusy(failure); }
        using var f=stream;
        originalRead?.VerifyOpened(scope,path,f.SafeFileHandle,requireCurrentMatch:true);
        var length=f.Length;if(length is <1 or >GmSessionRunRecordCodec.MaximumBytes)throw Invalid();
        var bytes=new byte[(int)length];f.ReadExactly(bytes);if(f.ReadByte()!=-1)throw Invalid();
        var record=GmSessionRunRecordCodec.Decode(bytes);
        originalRead?.VerifyOpened(scope,path,f.SafeFileHandle,requireCurrentMatch:true);
        return (bytes,record);
    }
    internal void Publish(byte[]? before,GmSessionRunRecord after)
    {
        _pending=PlanPublication(before,after,tagInitialRead:false);
        _=Execute(allowOriginalOpenWait:false);
    }

    // Only these original launch transitions can report a zero-effect
    // busy observation, before their initial exact record comparison.
    // No stage/_pending/_planned exists until that comparison succeeds.
    internal bool TryPublishOriginalLaunchTransition(byte[]? before,GmSessionRunRecord after,Action admitPlan)
    {
        if(before==null || after.Disposition is not (GmSessionRunDisposition.Prepared or GmSessionRunDisposition.Running))
            throw Invalid();
        var prior=GmSessionRunRecordCodec.Decode(before);
        if(after.Disposition==GmSessionRunDisposition.Prepared)
        {
            if(prior.Disposition!=GmSessionRunDisposition.Stopped)throw Invalid();
            _observe?.Invoke(MainRunIoStage.BeforePreparedCas);
        }
        else if(prior.Disposition!=GmSessionRunDisposition.Prepared ||
                !GmSessionRunValidation.IdentityMatches(prior.Identity,after.Identity))throw Invalid();
        Pending plan;
        try { plan=PlanPublication(before,after,tagInitialRead:true); }
        catch(MainRecordOpenBusy) { return false; }
        _pending=plan;
        admitPlan();
        return Execute(allowOriginalOpenWait:true);
    }
    // Before-effects stop admission is distinct from a started publication.
    // In particular, the original scoped peer may cancel at beginStop, and
    // that must leave both persistence and coordinator plans unassigned.
    internal bool TryPublishOriginalStopTransition(byte[] before,Func<GmSessionRunRecord> beginStop,
        Action<GmSessionRunRecord> admitPlan)
    {
        var prior=GmSessionRunRecordCodec.Decode(before);
        if(prior.Disposition is not (GmSessionRunDisposition.Prepared or GmSessionRunDisposition.Running))
            throw Invalid();
        RequirePublicationAvailable();
        try { RequirePublicationBeforeImage(before,tagInitialRead:true); }
        catch(MainRecordOpenBusy) {return false;}
        var after=beginStop();
        if(after.Disposition is not (GmSessionRunDisposition.Stopping or GmSessionRunDisposition.Uncertain) ||
            !GmSessionRunValidation.IdentityMatches(prior.Identity,after.Identity))throw Invalid();
        _pending=MakePending(before,GmSessionRunRecordCodec.Encode(after));
        admitPlan(after);
        return Execute(allowOriginalOpenWait:true);
    }
    // Physical retirement already completed. Wait only on the initial
    // exact known Stopping CAS, never on debt or a late write/readback error.
    internal bool TryPublishOriginalSettledStopTransition(byte[] before,GmSessionRunRecord after,Action admitPlan)
    {
        var prior=GmSessionRunRecordCodec.Decode(before);
        if(prior.Disposition!=GmSessionRunDisposition.Stopping || after.Disposition!=GmSessionRunDisposition.Stopped ||
            !GmSessionRunValidation.IdentityMatches(prior.Identity,after.Identity))throw Invalid();
        Pending plan;
        try {plan=PlanPublication(before,after,tagInitialRead:true);}
        catch(MainRecordOpenBusy){return false;}
        _pending=plan;admitPlan();return Execute(allowOriginalOpenWait:true);
    }
    private void RequirePublicationAvailable()
    {
        if(_pending!=null)throw Invalid();_guard.Validate();
    }
    private void RequirePublicationBeforeImage(byte[]? before,bool tagInitialRead)
    {
        var actual=tagInitialRead?ReadWithTaggedFinalRecordOpen(_guard.Root):Read(_guard.Root);
        if(!Equal(actual,before))throw Invalid();
    }
    private Pending MakePending(byte[]? before,byte[] bytes) =>
        new(before?.ToArray(),bytes,Path.Combine(DirectoryPath,"main-"+Guid.NewGuid().ToString("N")+".tmp"));
    private Pending PlanPublication(byte[]? before,GmSessionRunRecord after,bool tagInitialRead)
    {
        RequirePublicationAvailable();
        var bytes=GmSessionRunRecordCodec.Encode(after);
        RequirePublicationBeforeImage(before,tagInitialRead);
        return MakePending(before,bytes);
    }
    // Only an exact original pending plan interrupted at one of the two
    // positively observed constructor boundaries can resume this wait.
    // No observer/plan callback, native action or generic debt is replayed.
    internal bool TryResumeOriginalPublication(byte[]? before,GmSessionRunRecord after)
    {
        if(!IsOriginalPublicationWait(before,after))throw Invalid();
        return Execute(allowOriginalOpenWait:true,resume:_originalOpenWait);
    }

    internal void Retry()
    {
        if(_pending==null)throw Invalid();
        // Preserve explicit strict metadata-debt recovery. A recorded durable
        // readback wait already crossed its original durability fences.
        _=Execute(allowOriginalOpenWait:false,resume:_originalOpenWait);
    }
    private bool Execute(bool allowOriginalOpenWait,OriginalOpenWait resume=OriginalOpenWait.None)
    {
        var p=_pending??throw Invalid();_guard.Validate();
        if(resume!=_originalOpenWait || (resume!=OriginalOpenWait.None && p.Before==null))throw Invalid();
        // Keep the positively observed wait phase until its exact image
        // check succeeds. A strict refusal cannot fall through to a generic
        // debt retry which might accept a foreign after-image or restage.
        if(resume==OriginalOpenWait.DurableReadback)
            return CompleteOriginalReadback(p,allowOriginalOpenWait,trackOriginalWait:true);
        var exactBeforeOnly=p.Before!=null && (allowOriginalOpenWait || resume==OriginalOpenWait.Compare);
        var scope=new TrustedLocalFileScope([_guard.Root]);
        if(resume==OriginalOpenWait.None)
        {
            if(!Directory.Exists(DirectoryPath))
            {
                // Only this live plan that observed the whole namespace absent can initialize.
                if(p.Before!=null || _created)throw Invalid();
                CreateMetadataDirectory(scope.ValidateDirectory(DirectoryPath));
                _created=true;_observe?.Invoke(MainRunIoStage.NamespaceCreated);
            }
            if(_created && !OperatingSystem.IsWindows()) {
                Sync(DirectoryPath);_observe?.Invoke(MainRunIoStage.BeforeNamespaceParentFlush);
                Sync(Path.GetDirectoryName(DirectoryPath)!);Sync(_guard.Root);
            }
        }
        scope.ValidateDirectory(DirectoryPath,false);
        if(exactBeforeOnly && resume==OriginalOpenWait.None)_observe?.Invoke(MainRunIoStage.BeforeOriginalPlannedCompare);
        byte[]? actual;
        if(!File.Exists(RecordPath))
        {
            if(!_created || p.Before!=null)throw Invalid();
            foreach(var file in Directory.EnumerateFileSystemEntries(DirectoryPath))if(file!=p.Stage)throw Invalid();
            actual=null;
        }
        else
        {
            try {actual=exactBeforeOnly
                ? ReadCore(_guard.Root,p.Stage,null,allowReselection:true,retryableFinalRecordOpen:true)?.Bytes
                : Read(_guard.Root,p.Stage);}
            catch(MainRecordOpenBusy) when(exactBeforeOnly)
            {
                _originalOpenWait=OriginalOpenWait.Compare;
                if(!allowOriginalOpenWait)throw;
                return false;
            }
        }
        // No stage/rename has been performed for this original live plan.
        // A raw foreign substitution of the desired after-image or even an
        // apparently matching stage is not our completed publication.
        if(exactBeforeOnly && (!Equal(actual,p.Before) || File.Exists(p.Stage)))throw Invalid();
        if(!Equal(actual,p.Before) && !Equal(actual,p.After))throw Invalid();
        if(resume==OriginalOpenWait.Compare)_originalOpenWait=OriginalOpenWait.None;
        if(!Equal(actual,p.After))
        {
            var stage=scope.ValidateFile(p.Stage);var exists=File.Exists(stage);
            if(exists && !ReadBounded(scope,stage).AsSpan().SequenceEqual(p.After))throw Invalid();
            using(var f=new FileStream(stage,exists?FileMode.Open:FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None))
            {if(!exists)f.Write(p.After);_observe?.Invoke(MainRunIoStage.Staged);f.Flush(true);_observe?.Invoke(MainRunIoStage.FileFlushed);}
            _guard.Validate();MoveMetadataFile(scope.ValidateFile(stage,false),scope.ValidateFile(RecordPath),p.Before!=null);
            _observe?.Invoke(MainRunIoStage.Renamed);
        }
        else
        {
            if(File.Exists(p.Stage))throw Invalid();
            using var f=new FileStream(scope.ValidateFile(RecordPath,false),FileMode.Open,FileAccess.ReadWrite,FileShare.None);f.Flush(true);
        }
        if(OperatingSystem.IsWindows())
        {
            // The native rename requested WRITE_THROUGH. Reopen and flush the
            // actual destination before readback/ACK; do not claim directory fsync.
            using(var final=new FileStream(scope.ValidateFile(RecordPath,false),FileMode.Open,FileAccess.ReadWrite,FileShare.None))
                final.Flush(true);
            _observe?.Invoke(MainRunIoStage.WindowsFileAcknowledged);
        }
        else { Sync(DirectoryPath);_observe?.Invoke(MainRunIoStage.DirectoryFlushed); }
        return CompleteOriginalReadback(p,allowOriginalOpenWait,trackOriginalWait:exactBeforeOnly);
    }
    private bool CompleteOriginalReadback(Pending p,bool allowOriginalOpenWait,bool trackOriginalWait)
    {
        _guard.Validate();byte[]? actual;
        try {actual=trackOriginalWait ? ReadWithTaggedFinalRecordOpen(_guard.Root):Read(_guard.Root);}
        catch(MainRecordOpenBusy) when(trackOriginalWait)
        {
            _originalOpenWait=OriginalOpenWait.DurableReadback;
            if(!allowOriginalOpenWait)throw;
            return false;
        }
        if(!Equal(actual,p.After))throw Invalid();
        _observe?.Invoke(MainRunIoStage.Readback);_guard.Validate();_pending=null;
        _originalOpenWait=OriginalOpenWait.None;return true;
    }
    private static bool Equal(byte[]? a,byte[]? b)=>a==null?b==null:b!=null && a.AsSpan().SequenceEqual(b);
    private static void CreateMetadataDirectory(string path)
    {
        if(OperatingSystem.IsWindows())
        {
            if(!CreateDirectoryW(PhysicalFileAuthority.ToWindowsExtendedPath(path),IntPtr.Zero))
                throw new IOException("Could not exclusively create the main metadata namespace.",new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()));
        }
        else if(Mkdir(path,0x1c0)!=0)throw Invalid();
    }
    private static void MoveMetadataFile(string source,string destination,bool replace)
    {
        if(!OperatingSystem.IsWindows()) { File.Move(source,destination,replace);return; }
        // Both names were validated in the same directory. Never allow a
        // copy/delete fallback, delayed reboot move, or destination replacement
        // when this frozen plan observed prior absence.
        if(!string.Equals(Path.GetDirectoryName(source),Path.GetDirectoryName(destination),StringComparison.Ordinal))throw Invalid();
        const uint writeThrough=0x8,replaceExisting=0x1;
        if(!MoveFileExW(PhysicalFileAuthority.ToWindowsExtendedPath(source),PhysicalFileAuthority.ToWindowsExtendedPath(destination),
            writeThrough|(replace?replaceExisting:0)))
            throw new IOException("Main metadata rename was not acknowledged.",new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()));
    }
    private static void Sync(string path)
    {
        var fd=Open(path,0x10000|0x80000|0x20000);if(fd<0)throw Invalid();
        using var handle=new SafeFileHandle((IntPtr)fd,true);if(Fsync(handle)!=0)throw Invalid();
    }
    private static readonly object RefusalMarker = new();
    internal static bool IsAdmissionRefusal(Exception failure) => failure.Data.Contains(RefusalMarker);
    internal static IOException Invalid()
    {
        var failure = new IOException("Main run metadata or original owner admission is unavailable.");
        failure.Data[RefusalMarker] = true;
        return failure;
    }
    [DllImport("libc",EntryPoint="open",SetLastError=true)]private static extern int Open(string path,int flags);
    [DllImport("libc",EntryPoint="fsync",SetLastError=true)]private static extern int Fsync(SafeFileHandle handle);
    [DllImport("libc",EntryPoint="mkdir",SetLastError=true)]private static extern int Mkdir(string path,uint mode);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true,ExactSpelling=true)]
    [return:MarshalAs(UnmanagedType.Bool)]private static extern bool CreateDirectoryW(string path,IntPtr securityAttributes);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true,ExactSpelling=true)]
    [return:MarshalAs(UnmanagedType.Bool)]private static extern bool MoveFileExW(string source,string destination,uint flags);
}

internal sealed class GmMainOwnerGuard : IDisposable
{
    private FileStream? _stream;
    private readonly string _path;
    internal string Root {get;}
    /// <summary>
    /// Wraps a caller-owned stream for validation without acquiring or granting main admission.
    /// </summary>
    /// <param name="root">
    /// The absolute trusted-local root to check on every validation.
    /// </param>
    /// <param name="path">
    /// The expected ordinary guard name; the stream must resolve to this name to pass validation.
    /// </param>
    /// <param name="stream">
    /// Open stream transferred to this wrapper for disposal; construction alone does not authenticate it.
    /// </param>
    internal GmMainOwnerGuard(string root,string path,FileStream stream){Root=root;_path=path;_stream=stream;}
    internal static async Task<GmMainOwnerGuard> AcquireAsync(string root,CancellationToken token=default,
        Func<Task>? contended=null,int attempts=40,TimeSpan? retryDelay=null,bool waitForOriginalSharing=false,Func<Task>? keepAlive=null)
    {
        var scope=new TrustedLocalFileScope([root]);root=scope.ValidateDirectory(root,false);
        var dir=scope.EnsureDirectory(Path.Combine(root,".boe_runtime","locks"));
        var path=scope.ValidateFile(Path.Combine(dir,"gm-main-owner.lock"));
        FileStream Open()=>new(path,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None,1,FileOptions.Asynchronous);
        var original = new OrdinaryContentionWait.OriginalRead();
        var contention = new OrdinaryContentionWait();
        for(var i=0;;i++)
        {
            token.ThrowIfCancellationRequested();
            _ = original.Observe(scope,path,out var before);
            FileStream stream;
            try{stream=Open();}
            catch(IOException failure) when(OrdinaryContentionWait.IsSharingFailure(failure) &&
                (waitForOriginalSharing || i<attempts-1))
            {
                original.MarkBusy(scope,path,before);
                if(contended!=null)await contended();
                if(waitForOriginalSharing)
                {
                    await contention.WaitAsync(token,keepAlive);
                    i=-1;
                }
                else await Task.Delay(retryDelay??TimeSpan.FromMilliseconds(25),token);
                continue;
            }
            var guard=new GmMainOwnerGuard(root,path,stream);
            try
            {
                original.VerifyOpened(scope,path,stream.SafeFileHandle,
                    requireCurrentMatch:OperatingSystem.IsLinux()||OperatingSystem.IsWindows(),before:before);
                guard.Validate();return guard;
            }
            catch{guard.Dispose();throw;}
        }
    }
    /// <summary>
    /// Checks the retained guard's namespace and authenticates its real open handle on every call.
    /// </summary>
    internal void Validate() => Validate(null);

    /// <summary>
    /// Authenticates the retained handle while optionally sharing this invocation's directory DATA.
    /// </summary>
    /// <param name="observations">
    /// Optional DATA for shared ordinary directories in this synchronous admission; null keeps independent checks.
    /// Required guard-file and native handle/path authentication remain fresh.
    /// </param>
    internal void Validate(AdmissionDirectoryObservations? observations)
    {
        var stream=_stream??throw GmSessionRunPersistence.Invalid();
        TrustedLocalFileScope.ValidateRootAndRequiredFile(Root,_path,observations==null?null:observations.Observe);
        PhysicalFileAuthority.EnsureHandleMatchesExpectedPath(stream.SafeFileHandle,_path,"Main original owner guard");
    }
    public void Dispose()=>Interlocked.Exchange(ref _stream,null)?.Dispose();
}
