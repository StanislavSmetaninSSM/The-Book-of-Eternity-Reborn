using BookOfEternityClient.Core;
using BookOfEternityClient.Services.GmWorkers;

namespace BookOfEternityClient.Services.GmRuntime;

// Live authority is the original coordinator/terminal/guard and admitted pin objects.
// Decoded identities, status, PID, EOF and caller-supplied stop records never mint it.
internal sealed partial class GmSessionRunCoordinator
{
    private readonly FileSystemManager _files;
    private readonly GmMainOwnerGuard _guard;
    private readonly GmSessionRunPersistence _persistence;
    private GmWorkerRootContext? _productionWorkers;
    private readonly bool _production;
    private readonly WindowsStartupObservation? _windowsStartupObservation;
    private readonly GmSessionRunBackend _backend = OperatingSystem.IsWindows()
        ? GmSessionRunBackend.WindowsJob : GmSessionRunBackend.LinuxSupervisor;
    private readonly object _sync=new();
    private readonly SemaphoreSlim _transitions=new(1,1);
    private GmSessionRunRecord? _record, _planned;
    private byte[]? _acknowledged;
    private IOwnedTerminalSession? _terminal;
    private bool _closed,_uncertain,_released,_retired;
    private int _pins;
    private TaskCompletionSource _drained=Completed();
    private TerminalStopEvidence? _settledStop;
    private FileSystemManager.SessionLifecycleLease? _stopLifecycle;
    private sealed record Retirement(IOwnedTerminalSession Session,Task[] Loops,Func<Task?> InputDrain);
    private Retirement? _retirement;
    internal void BindActualBridgeRetirement(IOwnedTerminalSession session,Task[] loops,Func<Task?> inputDrain)
    {
        // A partial original start also owns cleanup tasks. Registration does
        // not admit input, replay release, or mint successful launch evidence.
        if(!ReferenceEquals(session,_terminal) || _retirement!=null)throw GmSessionRunPersistence.Invalid();
        _retirement=new(session,loops.ToArray(),inputDrain);
    }
    private static TaskCompletionSource Completed(){var t=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);t.SetResult();return t;}
    private static readonly AsyncLocal<Access?> Ambient=new();
    internal static Access? Current=>Ambient.Value;
    internal CanonicalRootIdentity RootIdentity=>_files.CanonicalRootAuthorityIdentity;
    internal GmSessionRunIdentity Identity=>_record?.Identity??throw GmSessionRunPersistence.Invalid();
    internal bool AdmissionClosed {get{lock(_sync)return _closed;}}
    internal bool HasMetadataDebt=>_persistence.HasDebt;
    internal bool RetainsAuthority=>!_retired;
    internal bool IsUncertain {get{lock(_sync)return _uncertain;}}
    internal GmSessionRunRecord? Record=>_record;
    private GmSessionRunCoordinator(FileSystemManager files,GmMainOwnerGuard guard,bool production,
        WindowsStartupObservation? windowsStartupObservation,Action<MainRunIoStage>? observe)
    {_files=files;_guard=guard;_production=production;_windowsStartupObservation=windowsStartupObservation;_persistence=new(guard,observe);}
    internal static Task<GmSessionRunCoordinator> OpenNeutralAsync(FileSystemManager files,Action<MainRunIoStage>? observe=null,
        GmSessionRunIdentity? stoppedPredecessor=null,Func<Task>? onBoundLaunchSharing=null,CancellationToken token=default)=>
        OpenAsync(files,false,observe,stoppedPredecessor:stoppedPredecessor,onBoundLaunchSharing:onBoundLaunchSharing,token:token);
    internal static Task<GmSessionRunCoordinator> OpenProductionAsync(FileSystemManager files,Action<MainRunIoStage>? observe=null,Func<Task>? guardContended=null,
        GmSessionRunIdentity? stoppedPredecessor=null,Func<Task>? onBoundLaunchSharing=null,CancellationToken token=default)=>
        OpenAsync(files,true,observe,guardContended:guardContended,stoppedPredecessor:stoppedPredecessor,onBoundLaunchSharing:onBoundLaunchSharing,token:token);
    internal static Task<GmSessionRunCoordinator> OpenWindowsProductionAsync(FileSystemManager files,
        WindowsStartupObservation observation,Action<MainRunIoStage>? observe=null,GmSessionRunIdentity? stoppedPredecessor=null,
        Func<Task>? onBoundLaunchSharing=null,CancellationToken token=default)
    {
        if(!OperatingSystem.IsWindows())throw new PlatformNotSupportedException("Windows original main admission requires Windows.");
        ArgumentNullException.ThrowIfNull(observation);
        return OpenAsync(files,true,observe,observation,stoppedPredecessor:stoppedPredecessor,onBoundLaunchSharing:onBoundLaunchSharing,token:token);
    }
    private static async Task<GmSessionRunCoordinator> OpenAsync(FileSystemManager files,bool production,
        Action<MainRunIoStage>? observe,WindowsStartupObservation? windowsStartupObservation=null,Func<Task>? guardContended=null,
        GmSessionRunIdentity? stoppedPredecessor=null,Func<Task>? onBoundLaunchSharing=null,CancellationToken token=default)
    {
        if(OperatingSystem.IsWindows() && (!production || windowsStartupObservation==null))
            throw new PlatformNotSupportedException("Windows main admission requires its captured startup observation.");
        var guard=await GmMainOwnerGuard.AcquireAsync(files.BasePath,token,contended:guardContended);
        GmSessionRunCoordinator? owner=null;
        try
        {
            owner=new GmSessionRunCoordinator(files,guard,production,windowsStartupObservation,observe);
            var waitForInitialRecord=onBoundLaunchSharing!=null;
            byte[]? initialRecordBytes=null;
            // Both a bound restart and an ordinary cold bridge launch have
            // acquired the original physical Main guard. Do not retain the
            // in-process monitor or a canonical lease while its record is busy.
            if(waitForInitialRecord)
            {
                var witnessedExistingRecord=false;
                var contention=new OrdinaryContentionWait();
                while(true)
                {
                    token.ThrowIfCancellationRequested();
                    guard.Validate();
                    try
                    {
                        initialRecordBytes=GmSessionRunPersistence.ReadWithTaggedFinalRecordOpen(files.BasePath);
                        if(witnessedExistingRecord && initialRecordBytes==null)throw GmSessionRunPersistence.Invalid();
                        break;
                    }
                    catch(GmSessionRunPersistence.MainRecordOpenBusy)
                    {
                        witnessedExistingRecord=true;
                        await onBoundLaunchSharing!();
                        await contention.WaitAsync(token,onBoundLaunchSharing);
                    }
                }
            }
            lock(files.CanonicalRootAuthorityIdentity.WorkerContextGate)
            {
                if(files.CanonicalRootAuthorityIdentity.MainCoordinator!=null)throw GmSessionRunPersistence.Invalid();
                token.ThrowIfCancellationRequested();
                if(waitForInitialRecord)guard.Validate();
                var bytes=waitForInitialRecord?initialRecordBytes:GmSessionRunPersistence.Read(files.BasePath);
                if(bytes==null && stoppedPredecessor!=null)throw GmSessionRunPersistence.Invalid();
                if(bytes!=null) {
                    var r=GmSessionRunRecordCodec.Decode(bytes);
                    if(r.Disposition!=GmSessionRunDisposition.Stopped || r.Identity.Backend!=owner._backend ||
                        !GmSessionRunValidation.AdmissionRootMatches(r.Identity.RootKey,files.BasePath,owner._backend) || r.Identity.Epoch==long.MaxValue)throw GmSessionRunPersistence.Invalid();
                    if(stoppedPredecessor!=null && !GmSessionRunValidation.IdentityMatches(stoppedPredecessor,r.Identity))
                        throw GmSessionRunPersistence.Invalid();
                    owner._acknowledged=bytes;owner._record=r;
                }
                if(production) {
                    if(owner._backend==GmSessionRunBackend.WindowsJob) files.RequireAbsentMainWorkerInventory();
                    else { owner._productionWorkers=GmWorkerRootContext.Attach(files,true,null); owner._productionWorkers.RequireMainQuiescence(); }
                }
                files.CanonicalRootAuthorityIdentity.MainCoordinator=owner;
            }
            return owner;
        }
        catch
        {
            // Balance only this refused attempt's Attach. The original worker
            // context still owns nonquiescent/debt/uncertain cleanup authority.
            try { owner?._productionWorkers?.ReleaseClient(); }
            finally { guard.Dispose(); }
            throw;
        }
    }
    internal sealed record Access(GmSessionRunCoordinator Owner,OperationPin? Pin,bool MetadataOnly,bool WaitForStatusRecord=false);
    private sealed class Scope(Access value) : IDisposable
    {
        private readonly Access? _before=Ambient.Value;
        private bool _disposed;
        internal void Enter()=>Ambient.Value=value;
        public void Dispose(){if(!_disposed){_disposed=true;Ambient.Value=_before;}}
    }
    private IDisposable Enter(bool metadata,OperationPin? pin=null,bool waitForStatusRecord=false){var s=new Scope(new(this,pin,metadata,waitForStatusRecord));s.Enter();return s;}
    // Only an actually exhausted original pin grants cleanup's local-receipt
    // fallback. Metadata/guard failures and closed-but-live pins are distinct.
    private sealed class OriginalOperationPinExpiredException() : IOException("Original main operation pin has expired.");
    internal static bool IsOriginalOperationPinExpired(Exception failure)=>failure is OriginalOperationPinExpiredException;
    private void ValidateOriginalAccessPin(Access access)
    {
        if(!ReferenceEquals(access.Owner,this) || access.MetadataOnly && access.Pin!=null)throw GmSessionRunPersistence.Invalid();
        access.Pin?.Validate(this);
    }
    internal sealed class OperationPin : IDisposable
    {
        private readonly GmSessionRunCoordinator _owner;
        private int _references=1;
        internal OperationPin(GmSessionRunCoordinator owner){_owner=owner;}
        internal void Retain(){lock(_owner._sync){if(_references==0)throw new OriginalOperationPinExpiredException();_references++;}}
        internal void Validate(GmSessionRunCoordinator owner){lock(_owner._sync){
            if(!ReferenceEquals(_owner,owner))throw GmSessionRunPersistence.Invalid();
            if(_references==0)throw new OriginalOperationPinExpiredException();
        }}
        public void Dispose(){lock(_owner._sync){if(_references==0)return;if(--_references==0 && --_owner._pins==0)_owner._drained.TrySetResult();}}
    }
    internal Task<T> RunOperationAsync<T>(Func<Task<T>> operation) =>
        RunOperationCoreAsync(operation,waitForStatusRecord:false);

    // Only the actual status publisher owns this opt-in. A pre-recovery
    // diagnostic refusal still unwinds its pin and lease; subsequent checks
    // inside the admitted writer wait on the original record, not a retry of
    // the publication or an adoption of a different coordinator.
    internal Task<T> RunStatusPublicationAsync<T>(Func<Task<T>> operation) =>
        RunOperationCoreAsync(operation,waitForStatusRecord:true);

    private async Task<T> RunOperationCoreAsync<T>(Func<Task<T>> operation,bool waitForStatusRecord)
    {
        var pin=CreateOperationPin();
        using(pin)using(Enter(false,pin,waitForStatusRecord))return await operation();
    }
    internal void ValidateAccessAcquisition(Access access,bool closing=false)
    {
        // Check this exact retained pin before a retired guard can obscure its
        // exhaustion. A current pin still observes every guard/metadata failure.
        ValidateOriginalAccessPin(access);
        _guard.Validate();if(_retired)throw GmSessionRunPersistence.Invalid();
        if(access.Pin!=null && !access.MetadataOnly && AdmissionClosed && !closing)throw GmSessionRunPersistence.Invalid();
        if(!access.MetadataOnly && !(closing && (_backend==GmSessionRunBackend.WindowsJob || AdmissionClosed)))RequireProductionWorkerConjunction();
    }
    internal void ValidateAccess(Access access,bool finalization,bool deferBusyDiagnosticMainRecord=false)
    {
        ValidateOriginalAccessPin(access);
        _guard.Validate();if(_retired)throw GmSessionRunPersistence.Invalid();
        if(access.MetadataOnly)return; // actual internal scope; never ordinary mutation authority
        if(access.Pin==null)
        {
            // Original start's recovery admission is quiescent only, before Prepared.
            if(_record!=null && _record.Disposition!=GmSessionRunDisposition.Stopped || _persistence.HasDebt)throw GmSessionRunPersistence.Invalid();
            RequireProductionWorkerConjunction();return;
        }
        byte[]? bytes;
        var contention=new OrdinaryContentionWait();
        while(true)
        {
            try
            {
                bytes=deferBusyDiagnosticMainRecord||access.WaitForStatusRecord
                    ? GmSessionRunPersistence.ReadWithTaggedFinalRecordOpen(_files.BasePath)
                    : GmSessionRunPersistence.Read(_files.BasePath);
                break;
            }
            catch(GmSessionRunPersistence.MainRecordOpenBusy) when(access.WaitForStatusRecord&&!deferBusyDiagnosticMainRecord)
            {
                // The failed constructor has closed and no publication is replayed.
                // Preserve the original pin and physical write scope: dropping
                // that scope here could expose a prepared journal to another owner.
                ValidateOriginalAccessPin(access);
                _guard.Validate();
                if(_retired||_uncertain||_persistence.HasDebt||AdmissionClosed)throw GmSessionRunPersistence.Invalid();
                RequireProductionWorkerConjunction();
                RefuseOriginalRootExit();
                contention.Wait();
            }
        }
        if(bytes==null || _acknowledged==null || !bytes.AsSpan().SequenceEqual(_acknowledged))throw GmSessionRunPersistence.Invalid();
        if(finalization && _closed && _record?.Disposition is GmSessionRunDisposition.Stopping or GmSessionRunDisposition.Uncertain)return;
        if(!finalization || _backend!=GmSessionRunBackend.WindowsJob)RequireProductionWorkerConjunction();
        if(!_released || _uncertain || _persistence.HasDebt || _record?.Disposition!=GmSessionRunDisposition.Running ||
            _terminal?.AuthorityLost.IsCompleted==true)throw GmSessionRunPersistence.Invalid();
        RefuseOriginalRootExit();
    }
    private sealed class OriginalRootExitRefusal(GmSessionRunCoordinator owner,IOwnedTerminalSession terminal)
        : IOException("Original main root exited; ordinary operation admission is withdrawn.")
    {
        internal readonly GmSessionRunCoordinator Owner=owner;
        internal readonly IOwnedTerminalSession Terminal=terminal;
    }
    private void RefuseOriginalRootExit()
    {
        if(_terminal?.RootExited.IsCompletedSuccessfully==true)throw new OriginalRootExitRefusal(this,_terminal);
        if(_terminal?.RootExited.IsCompleted==true)throw GmSessionRunPersistence.Invalid();
    }
    internal bool IsOriginalRootExitRefusal(Exception failure)=>failure is OriginalRootExitRefusal exit &&
        ReferenceEquals(exit.Owner,this) && ReferenceEquals(exit.Terminal,_terminal) &&
        _terminal.RootExited.IsCompletedSuccessfully && !_terminal.AuthorityLost.IsCompleted && !_uncertain && !_persistence.HasDebt;
    internal Task<IOwnedTerminalSession> LaunchNeutralAsync(NeutralTerminalLaunch launch,CancellationToken token,Action<int>? held=null,
        string? expectedGeneration=null,Func<Task>? onBoundLaunchSharing=null)=>
        LaunchAsync(id=>OwnedTerminalSessionFactory.PrepareNeutralAsync(launch,id,token,held),token,expectedGeneration,
            onBoundLaunchSharing:onBoundLaunchSharing);
    internal Task<IOwnedTerminalSession> LaunchSystemdControlledAsync(NeutralTerminalLaunch launch,SystemdControlledFixture fixture,CancellationToken token,Action<int>? held=null,
        string? expectedGeneration=null,Func<Task>? onBoundLaunchSharing=null)
    {
        fixture.RequireAvailable();token.ThrowIfCancellationRequested();
        return LaunchAsync(id=>OwnedTerminalSessionFactory.PrepareSystemdControlledAsync(launch,fixture,id,token,held),token,expectedGeneration,
            onBoundLaunchSharing:onBoundLaunchSharing);
    }
    internal Task<IOwnedTerminalSession> LaunchProductionAsync(
        Func<FileSystemManager.CanonicalWriteLease,Task<ProductionMainConfiguration>> admitConfiguration,
        CancellationToken token,Action<int>? held=null,string? expectedGeneration=null,Func<Task>? onBoundLaunchSharing=null,
        Func<FileSystemManager.CanonicalWriteLease,Task>? revalidateAdmittedConfiguration=null,
        Func<ProductionMainConfiguration,GmSessionRunIdentity,ProductionMainConfiguration>? bindPreparedConfiguration=null)
    {
        ProductionMainConfiguration? admitted=null;
        return LaunchAsync(id=>{
            // LaunchAsync already bound the persisted exact Prepared identity;
            // the native factory's Consume validates it before child preparation.
            var configuration=admitted??throw GmSessionRunPersistence.Invalid();
            if(bindPreparedConfiguration!=null)configuration=bindPreparedConfiguration(configuration,Identity);
            return OwnedTerminalSessionFactory.PrepareProductionAsync(new(this,configuration),id,token,held);
        },token,expectedGeneration,
            async lease=>{admitted=await admitConfiguration(lease);},onBoundLaunchSharing,revalidateAdmittedConfiguration);
    }
    private void RequireProductionWorkerConjunction()
    {
        if(!_production)return;
        if(_backend==GmSessionRunBackend.WindowsJob)_files.RequireAbsentMainWorkerInventory();
        else (_productionWorkers??throw GmSessionRunPersistence.Invalid()).RequireMainQuiescence();
    }
    // Bridge supplies the same suspended ConPTY owner and one-use release in the
    // following consumer slice. This seam cannot admit a caller-selected backend.
    internal Task<IOwnedTerminalSession> LaunchWindowsPreparedAsync(
        Func<string,Task<OwnedTerminalSessionFactory.PreparedTerminal>> prepare,
        CancellationToken token,string? expectedGeneration=null,Func<FileSystemManager.CanonicalWriteLease,Task>? admitConfiguration=null,
        Func<Task>? onBoundLaunchSharing=null,Func<FileSystemManager.CanonicalWriteLease,Task>? revalidateAdmittedConfiguration=null)
    {
        if(!OperatingSystem.IsWindows() || _backend!=GmSessionRunBackend.WindowsJob || !_production || _windowsStartupObservation==null)
            throw GmSessionRunPersistence.Invalid();
        return LaunchAsync(id=>{ValidateProductionPrepared();return prepare(id);},token,expectedGeneration,
            admitConfiguration,onBoundLaunchSharing,revalidateAdmittedConfiguration);
    }
    internal void ValidateProductionPrepared()
    {
        _guard.Validate(); RequireProductionWorkerConjunction();
        if(!_production || _retired || _closed || _uncertain || _released || _terminal!=null || _persistence.HasDebt || _record?.Disposition!=GmSessionRunDisposition.Prepared)throw GmSessionRunPersistence.Invalid();
    }
    private async Task<IOwnedTerminalSession> LaunchAsync(Func<string,Task<OwnedTerminalSessionFactory.PreparedTerminal>> prepare,CancellationToken token,string? expectedGeneration=null,Func<FileSystemManager.CanonicalWriteLease,Task>? beforePrepared=null,
        Func<Task>? onBoundLaunchSharing=null,Func<FileSystemManager.CanonicalWriteLease,Task>? revalidateAdmittedConfiguration=null)
    {
        using var original=Enter(false);
        try
        {
        FileSystemManager.SessionLifecycleLease? launchLifecycle=null;
        async ValueTask ReleaseLaunchLifecycleAsync()
        {
            var lease=launchLifecycle;launchLifecycle=null;
            if(lease!=null)await lease.DisposeAsync();
        }
        try
        {
        GmSessionRunRecord? deferredPrepared=null;
        // Waiting is legal only for a known existing Stopped before-image.
        // A witnessed record after original absence is never initial absence.
        var allowPreparedCasWait=_acknowledged!=null && onBoundLaunchSharing!=null &&
            (beforePrepared==null || revalidateAdmittedConfiguration!=null);
        launchLifecycle=await (onBoundLaunchSharing==null?_files.AcquireSessionLifecycleLeaseAsync():
            _files.AcquireBoundLaunchLifecycleLeaseAsync(onBoundLaunchSharing,token));
        {
        var lease=await (onBoundLaunchSharing==null?_files.AcquireCanonicalWriteLeaseAsync(cancellationToken:token):
            _files.AcquireBoundLaunchWriteLeaseAsync(CanonicalWritePurpose.SessionMutation,onBoundLaunchSharing,token));
        CoordinatedStatePublicationUncertainException? owningPublicationUncertainty=null;
        try
        {
            var generation=expectedGeneration==null ? _files.GetOrCreateSessionGeneration(lease) : _files.ReadExistingSessionGeneration(lease);
            if(generation==null || (expectedGeneration!=null && generation!=expectedGeneration))throw GmSessionRunPersistence.Invalid();
            // Initial config preflight is not publication authority. Resolve the
            // admitted snapshot only after original recovery, without reopening
            // this owner/lease or moving any effect beyond Prepared/release.
            if(beforePrepared!=null) {
                await beforePrepared(lease);
                token.ThrowIfCancellationRequested();
                if(_files.ReadExistingSessionGeneration(lease)!=generation)throw GmSessionRunPersistence.Invalid();
            }
            var boot=_backend==GmSessionRunBackend.WindowsJob
                ? (_windowsStartupObservation??throw GmSessionRunPersistence.Invalid()).Value : ReadBootIdentity();
            var identity=new GmSessionRunIdentity(_files.BasePath,Guid.NewGuid().ToString("N"),generation,
                _record==null?1:checked(_record.Identity.Epoch+1),_backend,Guid.NewGuid().ToString("N"),boot);
            var next=new GmSessionRunRecord(1,identity,GmSessionRunDisposition.Prepared,null);
            if(allowPreparedCasWait && !TryPublishOriginalLaunchTransition(next))deferredPrepared=next;
            else
            {
                if(!allowPreparedCasWait)Publish(next);
                BindStopDiagnosticIdentity(identity);
            }
        }
        catch(CoordinatedStatePublicationUncertainException failure){owningPublicationUncertainty=failure;throw;}
        finally{await CoordinatedStateWriteHelper.ReleaseOwnedLeaseAsync(_files,lease,false,owningPublicationUncertainty);}
        }
            if(deferredPrepared!=null)
            {
                // The original recovery and configuration have already completed.
                // Both original physical scopes must have released before a wait,
                // and only the exact frozen Prepared plan can be admitted later.
                // Keep the successful lifecycle lease through native release as
                // in the original one-attempt launch.
                var preparedContention=new OrdinaryContentionWait();
                while(true)
                {
                    await ReleaseLaunchLifecycleAsync();
                    token.ThrowIfCancellationRequested();
                    await onBoundLaunchSharing!();
                    await preparedContention.WaitAsync(token,onBoundLaunchSharing);
                    // A recorded planned wait must never reacquire ordinary
                    // start/recovery authority while its exact metadata debt exists.
                    if(_persistence.HasOriginalPublicationWait)
                    {
                        if(!ReferenceEquals(_planned,deferredPrepared) ||
                            !_persistence.IsOriginalPublicationWait(_acknowledged,deferredPrepared))throw GmSessionRunPersistence.Invalid();
                        using(Enter(true))launchLifecycle=await _files.AcquireBoundLaunchLifecycleLeaseAsync(onBoundLaunchSharing!,token);
                    }
                    else launchLifecycle=await _files.AcquireBoundLaunchLifecycleLeaseAsync(onBoundLaunchSharing!,token);
                    bool published;
                    using(Enter(true))
                    await using(var lease=await _files.AcquireBoundLaunchWriteLeaseAsync(
                        CanonicalWritePurpose.MainMetadata,onBoundLaunchSharing!,token))
                    {
                        if(revalidateAdmittedConfiguration!=null)
                        {
                            RequireProductionWorkerConjunction();
                            await revalidateAdmittedConfiguration(lease);
                        }
                        token.ThrowIfCancellationRequested();
                        // The awaited configuration observation cannot make a
                        // stale pre-Prepared generation or worker proof fresh.
                        if(_files.ReadLocalGenerationSnapshotBelowWorkerFence(lease).Binding!=
                            TrustedLocalGeneration.Existing(deferredPrepared.Identity.GenerationId))
                            throw GmSessionRunPersistence.Invalid();
                        RequireProductionWorkerConjunction();
                        published=TryPublishOriginalLaunchTransition(deferredPrepared);
                        if(published)BindStopDiagnosticIdentity(deferredPrepared.Identity);
                    }
                    if(published)break;
                }
            }
            var frozenPrepared=_record??throw GmSessionRunPersistence.Invalid();
            var frozenPreparedBefore=_acknowledged?.ToArray()??throw GmSessionRunPersistence.Invalid();
            if(frozenPrepared.Disposition!=GmSessionRunDisposition.Prepared || _planned!=null || _persistence.HasDebt)
                throw GmSessionRunPersistence.Invalid();
            var prepared=await prepare(frozenPrepared.Identity.RunId);
            _terminal=prepared.Session;
            void RequireExactHeldTerminal()
            {
                _guard.Validate();
                lock(_sync)
                    if(_retired || _closed || _uncertain || _released)throw GmSessionRunPersistence.Invalid();
                if(!ReferenceEquals(_terminal,prepared.Session) || _terminal.Identity.RunId!=frozenPrepared.Identity.RunId ||
                    !(_backend==GmSessionRunBackend.WindowsJob ? _terminal.Identity.Backend=="windows-job"
                        : _terminal.Identity.Backend is "native-lineage" or "systemd-user") ||
                    _terminal.AuthorityLost.IsCompleted || _terminal.RootExited.IsCompleted)throw GmSessionRunPersistence.Invalid();
                prepared.OriginalNative?.RequireOriginalHeldTerminal();
            }
            var nextRunning=GmSessionRunTransitions.MarkRunning(frozenPrepared,frozenPrepared.Identity);
            void RequireOriginalPreparedTransition()
            {
                RequireExactHeldTerminal();
                var exactPending=ReferenceEquals(_planned,nextRunning) &&
                    _persistence.IsOriginalPublicationWait(frozenPreparedBefore,nextRunning);
                if(!ReferenceEquals(_record,frozenPrepared) || (!exactPending && (_planned!=null || _persistence.HasDebt)) ||
                    _acknowledged==null || !_acknowledged.AsSpan().SequenceEqual(frozenPreparedBefore))
                    throw GmSessionRunPersistence.Invalid();
            }
            async Task RenewOriginalPreparedHoldAsync()
            {
                token.ThrowIfCancellationRequested();
                // A released physical lock cannot revive an original
                // held process that exited or lost native authority.
                RequireOriginalPreparedTransition();
                if(prepared.OriginalNative!=null)await prepared.OriginalNative.RenewVerifiedTerminalHoldAsync(token);
                RequireOriginalPreparedTransition();
                await onBoundLaunchSharing!();
            }

            var runningContention=new OrdinaryContentionWait();
            while(true)
            {
                bool published;
                using(Enter(true))await using(var lease=await (onBoundLaunchSharing==null?_files.AcquireMainMetadataLeaseAsync():
                    _files.AcquireBoundLaunchWriteLeaseAsync(CanonicalWritePurpose.MainMetadata,RenewOriginalPreparedHoldAsync,token)))
                {
                    RequireOriginalPreparedTransition();
                    RequireOriginalLaunchGeneration(lease);
                    RequireProductionWorkerConjunction();
                    RequireOriginalPreparedTransition();
                    if(onBoundLaunchSharing==null){Publish(nextRunning);published=true;}
                    else published=TryPublishOriginalLaunchTransition(nextRunning);
                    if(published)
                    {
                        RequireOriginalLaunchGeneration(lease);
                        RequireProductionWorkerConjunction();
                    }
                }
                if(published)break;

                // Either the exact initial compare had no effect, or the
                // same immutable pending plan recorded its exact compare/readback
                // opening. Release both physical scopes while keeping and renewing
                // the same held terminal. Never release it before acknowledgment.
                await ReleaseLaunchLifecycleAsync();
                await RenewOriginalPreparedHoldAsync();
                await runningContention.WaitAsync(token,RenewOriginalPreparedHoldAsync);
                using(Enter(true))
                    launchLifecycle=await _files.AcquireBoundLaunchLifecycleLeaseAsync(RenewOriginalPreparedHoldAsync,token);
            }
            // No canonical/transition lock spans release. The original held adapter
            // checks pidfd/liveness and consumes its one release even if ACK is lost.
            RequireProductionWorkerConjunction();
            RequireExactHeldTerminal();
            if(!ReferenceEquals(_record,nextRunning) || _planned!=null || _persistence.HasDebt)throw GmSessionRunPersistence.Invalid();
            await prepared.ReleaseAsync(token);lock(_sync)_released=true;return _terminal;
        }
        finally{await ReleaseLaunchLifecycleAsync();}
        }
        catch(OwnedTerminalStartException ex){_terminal=ex.Owner;NotifyUncertain();throw;}
        catch(Exception ex)
        {
            if(_terminal==null && _planned==null && !_persistence.HasDebt && _record?.Disposition is null or GmSessionRunDisposition.Stopped) {
                // Failure before any Prepared publication/creation: release this
                // exact quiescent guard after actual leases have unwound.
                lock(RootIdentity.WorkerContextGate){if(RootIdentity.MainCoordinator!=this)throw GmSessionRunPersistence.Invalid();RootIdentity.MainCoordinator=null;}
                _retired=true;_productionWorkers?.ReleaseClient();_guard.Dispose();throw;
            }
            NotifyUncertain();if(_terminal!=null)throw new OwnedTerminalStartException(_terminal,ex);throw;
        }
    }
    private static string ReadBootIdentity()
    {
        using var file=File.OpenRead("/proc/sys/kernel/random/boot_id");
        // proc files may report zero length; bound the actual stream instead.
        var bytes=new byte[129];var n=0;while(n<bytes.Length){var count=file.Read(bytes,n,bytes.Length-n);if(count==0)break;n+=count;}
        if(n is <1 or >128)throw GmSessionRunPersistence.Invalid();
        var boot=System.Text.Encoding.ASCII.GetString(bytes,0,n).Trim();
        if(!Guid.TryParseExact(boot,"D",out _))throw GmSessionRunPersistence.Invalid();return boot;
    }
    private void RequireOriginalLaunchGeneration(FileSystemManager.CanonicalWriteLease lease)
    {
        if(_files.ReadLocalGenerationSnapshotBelowWorkerFence(lease).Binding!=TrustedLocalGeneration.Existing(Identity.GenerationId))
            throw GmSessionRunPersistence.Invalid();
    }
    private void Publish(GmSessionRunRecord next)
    {
        if(_planned!=null)throw GmSessionRunPersistence.Invalid();_planned=next;
        _persistence.Publish(_acknowledged,next);Acknowledge();
    }
    private bool TryPublishOriginalLaunchTransition(GmSessionRunRecord next)
    {
        if(_persistence.HasOriginalPublicationWait)
        {
            if(!ReferenceEquals(_planned,next) || !_persistence.IsOriginalPublicationWait(_acknowledged,next))
                throw GmSessionRunPersistence.Invalid();
            if(!_persistence.TryResumeOriginalPublication(_acknowledged,next))return false;
        }
        else
        {
            if(_planned!=null || _persistence.HasDebt)throw GmSessionRunPersistence.Invalid();
            if(!_persistence.TryPublishOriginalLaunchTransition(_acknowledged,next,()=>_planned=next))return false;
        }
        Acknowledge();return true;
    }
    private void Acknowledge(){_record=_planned??throw GmSessionRunPersistence.Invalid();_acknowledged=GmSessionRunRecordCodec.Encode(_record);_planned=null;}
    internal void NotifyUncertain(){lock(_sync){_uncertain=true;_closed=true;}}
    internal async Task BeginStopAsync(Action? metadataReady = null, Func<Task>? onSharingWait = null,
        CancellationToken beforeMetadata = default, Action? beginMetadata = null)
    {
        await _transitions.WaitAsync(beforeMetadata);
        try
        {
            var originalBeforeStop=_record;
            var frozenBeforeStop=_acknowledged?.ToArray();
            if(originalBeforeStop!=null &&
                originalBeforeStop.Disposition is (GmSessionRunDisposition.Prepared or GmSessionRunDisposition.Running) &&
                frozenBeforeStop!=null && _planned==null && !_persistence.HasDebt)
            {
                bool HasOriginalStopContinuation()
                {
                    lock(_sync)return _planned!=null && _closed &&
                        _planned.Identity==originalBeforeStop.Identity &&
                        _planned.Disposition is (GmSessionRunDisposition.Stopping or GmSessionRunDisposition.Uncertain) &&
                        _persistence.IsOriginalPublicationWait(frozenBeforeStop,_planned);
                }
                var stopContention=new OrdinaryContentionWait();
                while(true)
                {
                    bool published;
                    var alreadyCommitted=HasOriginalStopContinuation();
                    using(Enter(true))await using(var lease=await _files.AcquireStopMetadataLeaseAsync(onSharingWait,
                        alreadyCommitted?CancellationToken.None:beforeMetadata))
                    {
                        if(!alreadyCommitted)beforeMetadata.ThrowIfCancellationRequested();
                        RequireOriginalBeforeStop();
                        if(alreadyCommitted)
                            published=_persistence.TryResumeOriginalPublication(frozenBeforeStop,_planned!);
                        else published=_persistence.TryPublishOriginalStopTransition(frozenBeforeStop,()=>
                        {
                            // This is the first stop-effect/cancellation boundary:
                            // no original pin was closed while waiting to read.
                            beforeMetadata.ThrowIfCancellationRequested();
                            lock(_sync)RequireOriginalBeforeStop();
                            beginMetadata?.Invoke();
                            lock(_sync)
                            {
                                RequireOriginalBeforeStop();
                                var next=_uncertain?GmSessionRunTransitions.MarkUncertain(originalBeforeStop):
                                    GmSessionRunTransitions.MarkStopping(originalBeforeStop,originalBeforeStop.Identity);
                                CloseStopAdmissionUnderLock();
                                return next;
                            }
                        },next=>_planned=next);
                        if(published)Acknowledge();
                    }
                    if(published)break;
                    // Keep the same serialized stop and physical Main guard,
                    // but do not keep the physical canonical scope across a wait.
                    _guard.Validate();
                    alreadyCommitted=HasOriginalStopContinuation();
                    if(!alreadyCommitted)beforeMetadata.ThrowIfCancellationRequested();
                    if(onSharingWait!=null)await onSharingWait();
                    await stopContention.WaitAsync(
                        alreadyCommitted?CancellationToken.None:beforeMetadata,onSharingWait);
                }
                void RequireOriginalBeforeStop()
                {
                    if(_retired || !ReferenceEquals(_record,originalBeforeStop) ||
                        (!HasOriginalStopContinuation() && (_planned!=null || _persistence.HasDebt)) ||
                        _acknowledged==null ||
                        !_acknowledged.AsSpan().SequenceEqual(frozenBeforeStop))throw GmSessionRunPersistence.Invalid();
                }
            }
            else
            {
                // Existing debt/already-begun transitions and empty/stopped
                // owners retain their strict original stop path, not this retry.
                using(Enter(true))await using(var lease=await _files.AcquireStopMetadataLeaseAsync(onSharingWait,beforeMetadata))
                {
                    beforeMetadata.ThrowIfCancellationRequested();
                    beginMetadata?.Invoke();
                    lock(_sync)CloseStopAdmissionUnderLock();
                    if(_persistence.HasDebt){_persistence.Retry();Acknowledge();} // exact metadata only; never release replay
                    if(_record!=null && _record.Disposition!=GmSessionRunDisposition.Stopped)
                    {
                        var next=_uncertain?GmSessionRunTransitions.MarkUncertain(_record):
                            _record.Disposition==GmSessionRunDisposition.Stopping?_record:GmSessionRunTransitions.MarkStopping(_record,Identity);
                        if(next!=_record)Publish(next);
                    }
                }
            }
        }
        finally{_transitions.Release();}
        if(_record==null || _record.Disposition==GmSessionRunDisposition.Stopped)return;
        if(_terminal==null)throw GmSessionRunPersistence.Invalid(); // retained no-child uncertainty cannot claim retirement
        metadataReady?.Invoke();
        Task drain;lock(_sync)drain=_drained.Task;
        // Admission is already closed and the durable stop boundary committed.
        // The same live original pin can take longer than the old legacy
        // quiet budget; its completion event, not a retry, releases the wait.
        // Negotiated progress renews this original peer while no filesystem
        // lease is held. Lost pins keep their unresolved authority and cannot
        // be treated as ordinary contention or silently retired.
        if(onSharingWait==null)
        {
            try {await drain.WaitAsync(TimeSpan.FromSeconds(5));}
            catch(TimeoutException failure){RecordStopFailure(failure,"pin_drain_timeout");NotifyUncertain();throw;}
        }
        else
        {
            while(!drain.IsCompleted)
            {
                if(IsUncertain||_terminal.AuthorityLost.IsCompleted)
                {
                    var failure=new InvalidOperationException("Original active pin drain is unresolved.");
                    RecordStopFailure(failure,"pin_drain_unresolved");NotifyUncertain();throw failure;
                }
                try {await onSharingWait();}
                catch(Exception failure){RecordStopFailure(failure,"pin_drain_progress_failure");NotifyUncertain();throw;}
                // This wakes immediately on the original close. A quiet pulse
                // observes the same task, never attempts another acquisition.
                await Task.WhenAny(drain,Task.Delay(TimeSpan.FromSeconds(1)));
            }
            await drain;
        }
        using(Enter(true))if(_stopLifecycle==null)_stopLifecycle=await _files.AcquireStopLifecycleLeaseAsync(onSharingWait);
    }
    private void CloseStopAdmissionUnderLock()
    {
        _closed=true;
        // No activation can interleave. Active/lost pins retain their original close obligations.
        foreach(var pin in _remotePins.Values.ToArray())pin.RevokeBeforeActivationForStop();
    }
    internal async Task ConfirmSettledStopAsync(IOwnedTerminalSession original,TerminalStopEvidence proof,Func<Task>? onSharingWait=null)
    {
        var binding=_retirement;
        var drain=binding?.InputDrain();
        // Caller evidence alone cannot mint retirement. Require actual registered
        // original managed tasks, original adapter's proof object and disposal.
        if(!ReferenceEquals(original,_terminal))throw StopInvalid("original_terminal_mismatch",drain,firstGate:0);
        if(binding==null)throw StopInvalid("binding_missing",drain,firstGate:1);
        if(!ReferenceEquals(binding.Session,original))throw StopInvalid("binding_session_mismatch",drain,firstGate:2);
        if(drain?.IsCompleted!=true)throw StopInvalid("input_drain_incomplete",drain,firstGate:3);
        if(binding.Loops.Any(t=>!t.IsCompleted))throw StopInvalid("registered_loops_incomplete",drain,firstGate:4);
        if(_stopLifecycle?.IsActive!=true)throw StopInvalid("stop_lifecycle_inactive",drain,firstGate:5);
        var actual=await original.StopAndObserveAsync(CancellationToken.None);
        if(!ReferenceEquals(proof,actual))throw StopInvalid("proof_reference_mismatch",drain);
        try {await drain;await Task.WhenAll(binding.Loops);await original.DisposeAsync();}
        catch(Exception failure){NotifyUncertain();RecordStopFailure(failure,"managed_input_drain",inputDrain:drain,actualBridgeProof:actual);throw;}
        string? failed=null;
        if(actual.Identity!=original.Identity)failed="native_identity_mismatch";
        else if(actual.Identity.RunId!=Identity.RunId)failed="native_run_mismatch";
        else if(actual.State!=GmWorkerStopState.StoppedWithinScope)failed="native_stop_unconfirmed";
        else if(!actual.CleanupComplete)failed="native_cleanup_incomplete";
        else if(actual.AuthorityRetained)failed="native_authority_retained";
        else if(original.AuthorityLost.IsCompleted)failed="original_authority_lost";
        else if(!original.RootExited.IsCompletedSuccessfully)failed="original_root_incomplete";
        if(failed!=null){NotifyUncertain();throw StopInvalid(failed,drain,actual);}
        // The original proof and actual settlement survive metadata ACK debt.
        _settledStop??=proof;
        lock(_sync)failed=_uncertain?"owner_uncertain":_pins!=0?"active_pins":null;
        if(failed!=null)throw StopInvalid(failed,drain,actual);
        var frozenStopping=_record;
        var frozenStoppingBefore=_acknowledged?.ToArray();
        if(frozenStopping?.Disposition==GmSessionRunDisposition.Stopping && frozenStoppingBefore!=null &&
            _planned==null && !_persistence.HasDebt)
        {
            var nextStopped=GmSessionRunTransitions.ConfirmStopped(frozenStopping,
                new(frozenStopping.Identity,GmSessionRunStopKind.OwnedScopeEmpty,frozenStopping.Identity.BootId));
            void RequireFrozenRetirement(bool requireLifecycle)
            {
                _guard.Validate();
                lock(_sync)
                    if(_retired || !_closed || _uncertain || _pins!=0)
                        throw StopInvalid("retained_stop_owner_changed",drain,actual);
                if(!ReferenceEquals(_terminal,original) || !ReferenceEquals(_retirement,binding) ||
                    !ReferenceEquals(_settledStop,actual) || !ReferenceEquals(_record,frozenStopping) ||
                    (!(ReferenceEquals(_planned,nextStopped) &&
                        _persistence.IsOriginalPublicationWait(frozenStoppingBefore,nextStopped)) &&
                        (_planned!=null || _persistence.HasDebt)) || _acknowledged==null ||
                    !_acknowledged.AsSpan().SequenceEqual(frozenStoppingBefore) ||
                    actual.Identity!=original.Identity || actual.Identity.RunId!=frozenStopping.Identity.RunId ||
                    actual.State!=GmWorkerStopState.StoppedWithinScope || !actual.CleanupComplete || actual.AuthorityRetained ||
                    original.AuthorityLost.IsCompleted || !original.RootExited.IsCompletedSuccessfully ||
                    drain?.IsCompletedSuccessfully!=true || binding.Loops.Any(t=>!t.IsCompletedSuccessfully) ||
                    (requireLifecycle?_stopLifecycle?.IsActive!=true:_stopLifecycle!=null))
                    throw StopInvalid("retained_settled_stop_changed",drain,actual);
            }
            var settledContention=new OrdinaryContentionWait();
            while(true)
            {
                bool published;
                using(Enter(true))await using(var lease=await _files.AcquireStopMetadataLeaseAsync(onSharingWait))
                {
                    RequireFrozenRetirement(requireLifecycle:true);
                    published=_persistence.HasOriginalPublicationWait
                        ? _persistence.TryResumeOriginalPublication(frozenStoppingBefore,nextStopped)
                        : _persistence.TryPublishOriginalSettledStopTransition(frozenStoppingBefore,nextStopped,()=>_planned=nextStopped);
                    if(published)Acknowledge();
                }
                if(published)break;
                // Native stop, drain and actual disposal have already completed.
                // Neither physical scope may block the original record holder.
                // Retain the Main guard and exact proof; do not rerun retirement.
                var lifecycle=_stopLifecycle??throw StopInvalid("stop_lifecycle_inactive",drain,actual);
                _stopLifecycle=null;
                await lifecycle.DisposeAsync();
                RequireFrozenRetirement(requireLifecycle:false);
                if(onSharingWait!=null)await onSharingWait();
                // The first durable Stopping decision already committed. No
                // premetadata peer cancellation may abandon this completion.
                await settledContention.WaitAsync(keepAlive:onSharingWait);
                using(Enter(true))
                    _stopLifecycle=await _files.AcquireStopLifecycleLeaseAsync(onSharingWait);
            }
        }
        else
        {
            // Already planned/deferred debt and other original states retain
            // the strict existing publication recovery path.
            using(Enter(true))await using(var lease=await _files.AcquireStopMetadataLeaseAsync(onSharingWait))
            {
                if(_persistence.HasDebt){_persistence.Retry();Acknowledge();}
                if(_record?.Disposition is not (GmSessionRunDisposition.Stopping or GmSessionRunDisposition.Stopped))throw StopInvalid("record_disposition_invalid",drain,actual);
                if(_record?.Disposition!=GmSessionRunDisposition.Stopped)
                    Publish(GmSessionRunTransitions.ConfirmStopped(_record!,new(Identity,GmSessionRunStopKind.OwnedScopeEmpty,Identity.BootId)));
            }
        }
        failed=original.AuthorityLost.IsCompleted?"late_authority_lost":!original.RootExited.IsCompletedSuccessfully?"late_root_incomplete":null;
        if(failed!=null) {NotifyUncertain();throw StopInvalid(failed,drain,actual);}
        await _stopLifecycle.DisposeAsync();_stopLifecycle=null;
        lock(_sync){failed=_uncertain?"late_owner_uncertain":null;if(failed==null)_retired=true;}
        if(failed!=null)throw StopInvalid(failed,drain,actual);
        lock(RootIdentity.WorkerContextGate){failed=RootIdentity.MainCoordinator!=this?"late_coordinator_mismatch":null;if(failed==null)RootIdentity.MainCoordinator=null;}
        if(failed!=null)throw StopInvalid(failed,drain,actual);
        _productionWorkers?.ReleaseClient();
        _guard.Dispose();
    }
}
