using BookOfEternityClient.Services;
using BookOfEternityClient.Services.GmRuntime;
using BookOfEternityClient.Services.GmWorkers;

namespace BookOfEternityClient.Core;

public partial class FileSystemManager
{
    // Registration is installed synchronously in the caller, just like canonical
    // ambient leases. Lifecycle/nested consumers borrow the original access; they
    // never re-lock the main guard from beneath a canonical/lifecycle lock.
    private static readonly AsyncLocal<MainAdmission?> MainAdmissions=new();
    // The actual CLI helper serially owns one original participating input
    // flow. A per-flow scope, not a manager-wide phase slot, keeps concurrent
    // independent inputs from overwriting or clearing another observer.
    internal sealed record ParticipatingRecordWait(Action ObserveSharing,Action ValidateAfterSharing);
    private readonly AsyncLocal<ParticipatingRecordWaitScope?> _participatingRecordWait=new();
    internal sealed class ParticipatingRecordWaitScope(FileSystemManager files,ParticipatingRecordWaitScope? prior):IDisposable
    {
        internal bool Active {get;private set;}=true;
        internal ParticipatingRecordWait? Current {get;set;}
        public void Dispose()
        {
            Current=null;Active=false;
            if(ReferenceEquals(files._participatingRecordWait.Value,this))files._participatingRecordWait.Value=prior;
        }
    }
    internal ParticipatingRecordWaitScope BeginParticipatingRecordWaitScope()
    {
        var prior=_participatingRecordWait.Value;
        if(prior is {Active:true})throw new InvalidOperationException("A nested helper cannot replace an original record sharing observer.");
        var original=new ParticipatingRecordWaitScope(this,prior);
        _participatingRecordWait.Value=original;return original;
    }
    private ParticipatingRecordWaitScope? OriginalParticipatingRecordWaitScope =>
        _participatingRecordWait.Value is {Active:true} scope ? scope : null;
    internal void RequireLoadIpcOutsideFileScopes()
    {
        if(HasAmbientCanonicalLease() || SessionOperationContext.TryGetExpectedGeneration(BasePath,out _))
            throw new InvalidOperationException("Load IPC requires the original filesystem operation to close first.");
        for(var p=MainAdmissions.Value;p!=null;p=p.Parent)
            if(!p.Closed && p.RootIdentity==CanonicalRootAuthorityIdentity)throw new InvalidOperationException("Load IPC cannot borrow a filesystem admission.");
    }
    /// <summary>Checks the retained local quiescent Load admission without acquiring or adopting an owner.</summary>
    internal MainAdmission RequireLoadedCanonicalAdmission(string generation,
        MainAdmission? expectedOwner = null, MainAdmission? justClosedPhysical = null)
    {
        if (string.IsNullOrWhiteSpace(generation) || HasBrowserOriginalOperation ||
            !SessionOperationContext.TryGetExpectedGeneration(BasePath, out var bound) || bound != generation)
            throw new InvalidOperationException("Loaded canonical validation requires its exact bound generation.");
        for (var entry = MainAdmissions.Value; entry is not null; entry = entry.Parent)
        {
            if (ReferenceEquals(entry, justClosedPhysical) && entry.Closed && entry.PhysicalScope &&
                !entry.WasRemote && !entry.OwnsRemote && expectedOwner is not null)
                continue; // Only this read's captured physical frame may remain at the AsyncLocal head after disposal.
            if (entry.Closed || entry.RootIdentity != CanonicalRootAuthorityIdentity)
                throw new InvalidOperationException("Loaded canonical admission is closed or belongs to another root.");
            entry.RequireLocalQuiescentAccess();
            if (entry.QuiescentRequested)
            {
                if (expectedOwner is not null && !ReferenceEquals(entry, expectedOwner))
                    throw new InvalidOperationException("Loaded canonical validation lost its exact original owner.");
                return entry;
            }
        }
        throw new InvalidOperationException("Loaded canonical validation has no retained quiescent Load admission.");
    }
    internal MainAdmission BeginMainAdmission()=>BeginMainAdmission(false);
    internal MainAdmission BeginParticipatingMainAdmission(bool captureStagedDaemonIdleSelection=false)
    {
        var admission=BeginMainAdmission(true);
        if(captureStagedDaemonIdleSelection)admission.EnableStagedDaemonIdleSelection();
        return admission;
    }
    /// <summary>
    /// Registers main admission synchronously in the caller's execution flow.
    /// </summary>
    /// <param name="participating">
    /// True permits joining an existing remote operation through its ordinary protocol.
    /// </param>
    /// <param name="worldIssuance">
    /// Exact read reservation issuing recovery, or null for ordinary admission.
    /// </param>
    /// <param name="physicalScope">
    /// True marks a physical lease frame that conflicts with a new read reservation.
    /// </param>
    /// <returns>
    /// A frame that must be acquired and disposed by its owner.
    /// </returns>
    private MainAdmission BeginMainAdmission(bool participating, ValidationReadReservation? worldIssuance = null, bool physicalScope = false)
    {
        var parent=MainAdmissions.Value;
        for (var p = parent; p != null; p = p.Parent)
            if (!p.Closed && p.RootIdentity == CanonicalRootAuthorityIdentity) p.RequireNoWorldReadConflict(worldIssuance);
        for(var ancestor=parent;ancestor!=null;ancestor=ancestor.Parent)
            if(ancestor.Closed && ancestor.OwnsRemote && ancestor.RootIdentity==CanonicalRootAuthorityIdentity)throw GmSessionRunPersistence.Invalid();
        while(parent is { Closed:true })parent=parent.Parent;
        var frame=new MainAdmission(this,parent,GmSessionRunCoordinator.Current,participating,worldIssuance,physicalScope);
        MainAdmissions.Value=frame;return frame;
    }
    internal sealed partial class MainAdmission : IDisposable,IAsyncDisposable
    {
        private readonly FileSystemManager _files;
        private readonly MainAdmission? _parent;
        private readonly GmSessionRunCoordinator.Access? _requested;
        private MainAccess? _access, _worldReservedAccess;
        private bool _closed,_ownsRemote;
        internal bool QuiescentRequested { get; private set; }
        internal void RequireLocalQuiescentAccess()
        {
            if (_closed || _access is null || _access.Remote is not null || _access.Original?.Pin is not null ||
                Closing || BoundClosing || MetadataOnly) throw GmSessionRunPersistence.Invalid();
            Validate(null);
        }
        private GmMainOperationClient? _retainedRemote;
        private GmSessionRunCoordinator.Access? _retainedOriginal;
        private readonly bool _participating;
        private readonly ValidationReadReservation? _worldIssuance;
        internal readonly bool PhysicalScope;
        private GmWorkerCanonicalPurpose? _workerPurpose;
        private bool _retainOrdinaryGuardedRecord;
        private byte[]? _ordinaryGuardedRecord;
        private CancellationToken _ordinaryBeforeRecoveryWaitToken;
        private ParticipatingRecordWaitScope? _participatingRecordWaitScope;
        private bool _retainParticipatingGuardedRecord;
        private byte[]? _participatingGuardedRecord;
        // Only the original signed quiescent condition actually validated under
        // this top-level physical Main guard. Not a refreshed or caller-supplied grant.
        // Only the fixed idle observer can request this private scheduling
        // witness. It is not a Main or canonical grant, and is replaced on
        // each initial preflight retry rather than carried across selection.
        private bool _captureStagedDaemonIdleSelection;
        private StagedDaemonIdleSelection? _stagedDaemonIdleSelection;
        internal void EnableStagedDaemonIdleSelection()
        {
            if(_participating && _parent==null && !PhysicalScope && !Acquired && !_closed)
                _captureStagedDaemonIdleSelection=true;
        }
        internal void ResetStagedDaemonIdleSelection()
        {
            if(_captureStagedDaemonIdleSelection && !Acquired)_stagedDaemonIdleSelection=null;
        }
        internal void RecordStagedDaemonIdleSelection(PendingPlayerActionService.Staged staged,
            BrowserOriginalMainCondition condition)
        {
            if(_captureStagedDaemonIdleSelection && !Acquired && condition.ActiveIdentity!=null)
                _stagedDaemonIdleSelection=new(staged,condition);
        }
        internal StagedDaemonIdleSelection? PromotedStagedDaemonIdleSelection
        {
            get
            {
                var witness=_stagedDaemonIdleSelection;
                if(witness==null || !_captureStagedDaemonIdleSelection || _closed || !_ownsRemote ||
                    !WasRemote || PhysicalScope || MetadataOnly ||
                    _access?.Remote is not { } remote || remote.Identity!=witness.Condition.ActiveIdentity ||
                    ActiveGeneration!=witness.Condition.Generation)return null;
                return witness;
            }
        }

        private BrowserOriginalMainCondition? _originalQuiescentBrowserCondition;
        private CancellationToken _originalQuiescentBrowserWaitToken;
        private ParticipatingRecordWait? OriginalParticipatingRecordWait =>
            _participatingRecordWaitScope is {Active:true} scope ? scope.Current : null;
        // A late retired repair may report only a refusal from its original
        // still-live remote command owner. This is not a new admission or a
        // diagnostic grant observation.
        internal GmSessionRunIdentity RequireLiveRepairRefusalIdentity(FileSystemManager files)
        {
            var access = _access;
            if (!IsIssuedBy(files) || !Acquired || !WasRemote ||
                PhysicalScope || MetadataOnly || Closing || BoundClosing ||
                access?.Remote is not { } remote)
                throw BrowserOriginalMainCondition.Invalid();
            // The bound generation frame borrows the original participating
            // admission. Follow that actual same-access chain, not a newly
            // selected owner or an observed diagnostic record.
            MainAdmission? owner = null;
            for (var frame = this; frame != null; frame = frame._parent)
            {
                if (!frame.IsIssuedBy(files) || frame.RootIdentity != RootIdentity ||
                    !frame.Acquired || frame.PhysicalScope || frame.MetadataOnly ||
                    frame.Closing || frame.BoundClosing ||
                    !ReferenceEquals(frame._access, access) ||
                    !ReferenceEquals(frame._retainedRemote, remote))
                    throw BrowserOriginalMainCondition.Invalid();
                if (frame._ownsRemote) { owner = frame; break; }
            }
            if (owner == null) throw BrowserOriginalMainCondition.Invalid();
            owner.Validate(null);
            if (!ReferenceEquals(_access, access) || !ReferenceEquals(owner._access, access) ||
                !ReferenceEquals(access.Remote, remote) || Closed || Closing || BoundClosing ||
                owner.Closed || owner.Closing || owner.BoundClosing)
                throw BrowserOriginalMainCondition.Invalid();
            return remote.Identity;
        }
        internal bool WasRemote {get;private set;}
        internal bool OwnsRemote=>_ownsRemote;
        // The original independent, quiescent Main guard may be borrowed
        // by a closing frame without a remote run or worker authority.
        // This predicate identifies the actual retained guard owner only.
        internal bool OwnsQuiescentLocalGuard => Acquired && _access is { Guard:not null, Remote:null, Original:null,
            Workers:null, WorkerObservationRequired:false } access && access.IsInitialOwner(this);
        internal MainOperationClose? TerminalClose=>_retainedRemote?.TerminalClose;
        internal bool CloseObserved=>_retainedRemote?.CloseObserved==true;
        internal MainOperationClose? DescribeClose(MainOperationOutcome outcome,bool closingFailed)=>_retainedRemote?.DescribeClose(outcome,closingFailed);
        internal MainOperationReply? ObservedPhysicalPin
        {
            get
            {
                // Local OperationPin has no protocol IDs. Absence is truthful; never synthesize or look up a tuple.
                try { return _access?.Remote?.ObservedOriginalGrant; }
                catch { return null; } // Observability absence cannot change admission.
            }
        }
        internal string Root=>_files.BasePath;
        internal CanonicalRootIdentity RootIdentity=>_files.CanonicalRootAuthorityIdentity;
        internal bool Closed=>_closed;
        internal MainAdmission? Parent=>_parent;
        /// <summary>
        /// Binds an admission frame to its actual manager, parent and requested access.
        /// </summary>
        /// <param name="files">
        /// Manager issuing this frame.
        /// </param>
        /// <param name="parent">
        /// Calling-flow parent, or null for a root admission.
        /// </param>
        /// <param name="requested">
        /// Existing coordinator access, or null to use ordinary owner admission.
        /// </param>
        /// <param name="participating">
        /// Whether the ordinary remote participation protocol is permitted.
        /// </param>
        /// <param name="worldIssuance">
        /// Exact read reservation opening recovery, or null outside reserved acquisition.
        /// </param>
        /// <param name="physicalScope">
        /// Whether this frame owns a physical filesystem lease.
        /// </param>
        internal MainAdmission(FileSystemManager files,MainAdmission? parent,GmSessionRunCoordinator.Access? requested,bool participating, ValidationReadReservation? worldIssuance, bool physicalScope)
        {_files=files;_parent=parent;_requested=requested;_participating=participating;_worldIssuance=worldIssuance;PhysicalScope=physicalScope;}
        /// <summary>
        /// Acquires or retains the original main access through its existing ownership route.
        /// </summary>
        /// <param name="token">
        /// Cancellation for physical guard or remote acquisition.
        /// </param>
        /// <param name="closing">
        /// Whether this frame must borrow an actual bound closing operation.
        /// </param>
        /// <param name="quiescentOnly">
        /// Whether active original pins and remote operations must be refused.
        /// </param>
        /// <param name="workerPurpose">
        /// Existing worker purpose to retain, or <see langword="null"/> for ordinary admission.
        /// </param>
        /// <returns>
        /// Completion after this frame has acquired or retained and validated its original access.
        /// </returns>
        internal async Task AcquireAsync(CancellationToken token=default,bool closing=false,bool quiescentOnly=false, GmWorkerCanonicalPurpose? workerPurpose=null,bool deferBrowserIntentSharing=false,Func<Task>? onPreSendWait=null,CancellationToken earlyCancellation=default,bool waitForQuiescentOwnerSharing=false,bool retainOrdinaryGuardedRecord=false)
        {
            using var early=earlyCancellation.CanBeCanceled?CancellationTokenSource.CreateLinkedTokenSource(token,earlyCancellation):null;
            var preSendToken=early?.Token??token;
            _workerPurpose=workerPurpose;
            QuiescentRequested = quiescentOnly;
            // Finalization borrows an actual original closing frame. The purpose
            // value alone cannot bypass admission or acquire recovery authority.
            if(closing && !BoundClosing)throw GmSessionRunPersistence.Invalid();
            var contention=new OrdinaryContentionWait();
            var waitedForMetadata=false;
            var waitedForPendingBrowserFile=false;
            string? pendingBeforeManifestWait=null;
            var retryingQuiescentValidation=false;
            byte[]? quiescentOriginal=null;
            var canDeferTopLevelMainRead=(_participating||waitForQuiescentOwnerSharing) &&
                !closing && CanWaitForBrowserIntentWithoutAdmission();
            var browserReadWait=canDeferTopLevelMainRead && !deferBrowserIntentSharing
                ? _files.CurrentBrowserReadAdmissionWait:null;
            using var browserReadCancellation=browserReadWait?.Cancellation.CanBeCanceled==true
                ? CancellationTokenSource.CreateLinkedTokenSource(preSendToken,browserReadWait.Cancellation):null;
            if(browserReadCancellation!=null)preSendToken=browserReadCancellation.Token;
        RetryBeforeAdmission:
            BrowserOriginalMainCondition? browserOriginal = null;
            while (!closing)
            {
                preSendToken.ThrowIfCancellationRequested();
                try
                {
                    // The wait was for G1, not permission to observe/recover
                    // G2 even when the pending action was removed entirely.
                    // This is a fresh seed checked before a new Main access;
                    // the subsequent bound lease verifies it before recovery.
                    if(browserReadWait?.Generation!=null)
                        browserReadWait.RequireGeneration(_files.ObserveExistingHelperGenerationForIndependentRead(browserReadWait.RequireActive));
                    browserOriginal = _files.PreflightBrowserOriginalAdmission(this, diagnosticOrigin: "main-admission-acquire",
                        cut: BrowserPhaseCut.InitialAdmission,tagFinalRecordOpenBeforeAdmission:canDeferTopLevelMainRead,
                        requirePendingAfterWait:waitedForPendingBrowserFile,pendingBeforeManifestWait:pendingBeforeManifestWait,
                        evidenceCancellation:preSendToken,evidencePulse:onPreSendWait);
                    // A quiescent witness cannot become a new active grant while opening.
                    browserOriginal?.RequireCurrent(_files,canDeferTopLevelMainRead);
                    if(browserReadWait?.Generation!=null && browserOriginal!=null)
                        browserReadWait.RequireGeneration(browserOriginal.Generation);
                    break;
                }
                catch (BrowserOriginalPhaseRefusal refusal) when (browserReadWait!=null &&
                    ReferenceEquals(refusal.Files,_files) && refusal.Cut==BrowserPhaseCut.InitialAdmission &&
                    refusal.Phase is "preparing" or "terminalProcessing")
                {
                    // Before this participant has acquired any Main/physical
                    // access. Wait for the exact original owner to release;
                    // never repeat a browser endpoint or already-admitted body.
                    await browserReadWait.WaitAsync(refusal,preSendToken);
                }
                catch (GmSessionRunPersistence.MetadataPublicationBusy busy) when (
                    canDeferTopLevelMainRead && !deferBrowserIntentSharing)
                {
                    waitedForMetadata=true;
                    await GmSessionRunPersistence.WaitForMetadataPublicationAsync(_files.BasePath,busy,preSendToken,onPreSendWait);
                }
                catch (GmSessionRunPersistence.MainRecordOpenBusy) when (canDeferTopLevelMainRead && !deferBrowserIntentSharing)
                {
                    waitedForMetadata=true;
                    if(onPreSendWait!=null)await onPreSendWait();
                    await contention.WaitAsync(preSendToken,onPreSendWait);
                }
                catch (BrowserPendingActionOpenBusy failure) when (
                    canDeferTopLevelMainRead && !deferBrowserIntentSharing && ReferenceEquals(failure.Files,_files))
                {
                    // No tuple, physical scope or operation has been admitted.
                    // Reselect the whole signed tuple; disappearance is not absence.
                    waitedForPendingBrowserFile=true;
                    if(onPreSendWait!=null)await onPreSendWait();
                    await contention.WaitAsync(preSendToken,onPreSendWait);
                }
                catch (BrowserManifestOpenBusy failure) when (
                    canDeferTopLevelMainRead && !deferBrowserIntentSharing && ReferenceEquals(failure.Files,_files))
                {
                    // The observed pending action is immutable for this wait.
                    // Re-select and validate its entire tuple before admission.
                    if(pendingBeforeManifestWait!=null && pendingBeforeManifestWait!=failure.PendingJson)
                        throw BrowserOriginalMainCondition.Invalid();
                    pendingBeforeManifestWait=failure.PendingJson;
                    if(onPreSendWait!=null)await onPreSendWait();
                    await contention.WaitAsync(preSendToken,onPreSendWait);
                }
                catch (TrustedLocalFilePublication.BrowserIntentProbeBusyException) when (
                    !deferBrowserIntentSharing && CanWaitForBrowserIntentWithoutAdmission())
                {
                    // No Main or physical admission is retained by this caller.
                    // Do not repeatedly read the browser tuple while this leaf is busy.
                    await _files.WaitForOriginalBrowserIntentAsync(preSendToken);
                }
            }
            if(browserOriginal!=null && _files._hooks?.AfterBrowserOriginalPreflightAsync is { } originalHook)
                await originalHook();
            if(quiescentOnly && _requested?.Pin!=null)throw GmSessionRunPersistence.Invalid();
            if(_requested?.Owner.RootIdentity==_files.CanonicalRootAuthorityIdentity)_requested.Owner.ValidateAccessAcquisition(_requested,closing);
            for(var p=_parent;p!=null;p=p._parent)
                if(!p._closed && p._files.CanonicalRootAuthorityIdentity==_files.CanonicalRootAuthorityIdentity && p._requested==_requested && p._access is { } borrowed)
                {
                    if(quiescentOnly && (borrowed.Remote!=null || borrowed.Original?.Pin!=null))throw GmSessionRunPersistence.Invalid();
                    borrowed.Remote?.Validate(_files,closing && borrowed.Remote.Closing,p.OriginalParticipatingRecordWait);
                    if(_files._hooks?.BeforeMainBorrowRetainAsync is { } hook)await hook();
                    _access=borrowed.Retain(this,_worldIssuance);WasRemote=_access.Remote!=null;_retainedRemote=_access.Remote;_retainedOriginal=_access.Original;
                    // The bytes are the private immutable observation of the
                    // same held guard; a nested frame cannot refresh/rebind it.
                    _participatingRecordWaitScope=p._participatingRecordWaitScope;
                    _retainParticipatingGuardedRecord=p._retainParticipatingGuardedRecord;
                    _participatingGuardedRecord=p._participatingGuardedRecord;
                    return;}
            if(_requested!=null && _requested.Owner.RootIdentity==_files.CanonicalRootAuthorityIdentity)
            {_requested.Pin?.Retain();_access=new(this,null,_requested);_retainedOriginal=_requested;return;}
            // This read can only refuse. Absent/Stopped still requires the original
            // physical guard and validation below, including a pending Stopped ACK.
            byte[]? observed;
            try { observed=(_participating||canDeferTopLevelMainRead) && !closing
                ? GmSessionRunPersistence.ReadWithTaggedFinalRecordOpen(_files.BasePath)
                : GmSessionRunPersistence.Read(_files.BasePath); }
            catch (GmSessionRunPersistence.MetadataPublicationBusy busy) when (
                canDeferTopLevelMainRead && !deferBrowserIntentSharing)
            {
                waitedForMetadata=true;
                await GmSessionRunPersistence.WaitForMetadataPublicationAsync(_files.BasePath,busy,preSendToken,onPreSendWait);
                goto RetryBeforeAdmission;
            }
            catch (GmSessionRunPersistence.MainRecordOpenBusy) when (
                canDeferTopLevelMainRead && !deferBrowserIntentSharing)
            {
                waitedForMetadata=true;
                if(onPreSendWait!=null)await onPreSendWait();
                await contention.WaitAsync(preSendToken,onPreSendWait);
                goto RetryBeforeAdmission;
            }
            if(waitedForMetadata && observed==null)throw GmSessionRunPersistence.Invalid();
            if(retryingQuiescentValidation && (quiescentOriginal==null ? observed!=null :
                observed==null || !observed.AsSpan().SequenceEqual(quiescentOriginal)))throw GmSessionRunPersistence.Invalid();
            var runRecord=observed==null?null:GmSessionRunRecordCodec.Decode(observed);
            if(runRecord!=null && runRecord.Disposition!=GmSessionRunDisposition.Stopped) {
                if(browserOriginal!=null && browserOriginal.ActiveIdentity==null)throw BrowserOriginalMainCondition.Invalid();
                if(!_participating || closing)throw GmSessionRunPersistence.Invalid();
                if(OperatingSystem.IsWindows())_files.RequireAbsentMainWorkerInventory();
                var knownWorkers=!OperatingSystem.IsWindows() && _files.HasKnownMainWorkerInventory();
                var originalIdentity=browserOriginal?.ActiveIdentity??runRecord.Identity;
                browserReadWait?.RequireGeneration(originalIdentity.GenerationId);
                preSendToken.ThrowIfCancellationRequested();
                var remote=await GmMainOperationClient.OpenAsync(_files,token,originalIdentity,
                    allowPreSendWait:!deferBrowserIntentSharing && CanWaitForBrowserIntentWithoutAdmission(),onPreSendWait:onPreSendWait,
                    earlyCancellation:browserReadCancellation?.Token??earlyCancellation);
                _access=new(this,null,null,remote,workerObservationRequired:knownWorkers);_retainedRemote=remote;_ownsRemote=true;WasRemote=true;
                // Remote Main-record sharing progress is DATA on the
                // already established original connection, not worker
                // admission. Retain the negotiated per-flow observer even
                // for a durable worker inventory. ValidateCore still checks
                // that inventory freshly after remote.Validate returns; a
                // progress/cancellation observation cannot waive that fence.
                if(_files.OriginalParticipatingRecordWaitScope is {Current:not null} recordWait&&browserOriginal==null&&_requested==null)
                    _participatingRecordWaitScope=recordWait;
                return;
            }
            var mainOwnerContended = _files._hooks?.MainOwnerLockContendedAsync;
            // An ordinary replacement may wait for its original quiescent
            // outer guard before acquiring either inner physical scope.
            // This is not permission to borrow another active Main run.
            var canWaitForOriginalOwner=(waitForQuiescentOwnerSharing ||
                _participating && browserOriginal is {Kind:"quiescentStopped"}) && !closing &&
                !deferBrowserIntentSharing && CanWaitForBrowserIntentWithoutAdmission();
            var waitedForOriginalOwner=false;
            Func<Task>? ownerWait=mainOwnerContended==null && !canWaitForOriginalOwner?null:async()=>{
                if(canWaitForOriginalOwner)waitedForOriginalOwner=true;
                if(mainOwnerContended!=null)await _files.InvokeRecoveryValidationCallbackAsync(mainOwnerContended);
            };
            _access=new(this,await GmMainOwnerGuard.AcquireAsync(_files.BasePath,canWaitForOriginalOwner?preSendToken:token,
                ownerWait,CanonicalWriteLockRetryCount,TransientFileAccessRetryDelay,
                waitForOriginalSharing:canWaitForOriginalOwner,keepAlive:onPreSendWait),null);
            try{
                // A known inventory requires its original durable coordinator,
                // even with disabled helpers, before canonical recovery/leases.
                if(OperatingSystem.IsWindows())_files.RequireAbsentMainWorkerInventory();
                else if(_files.HasKnownMainWorkerInventory()) {
                    var workers=GmWorkerRootContext.Attach(_files,true,null);
                    _access.Workers=workers;workers.ValidateMainAdmission(_files,_workerPurpose);
                }
                var retainGuardedRecord=retainOrdinaryGuardedRecord&&canWaitForOriginalOwner&&
                    _access.Workers==null&&!_access.WorkerObservationRequired&&_requested==null;
                var retainParticipatingGuard=canDeferTopLevelMainRead&&_participating&&browserOriginal==null&&
                    _files.OriginalParticipatingRecordWaitScope is {Current:not null}&&_access.Workers==null&&!_access.WorkerObservationRequired&&_requested==null;
                byte[]? guardedRecord=null;var guardedObserved=false;
                Action<byte[]?>? rememberGuardedRecord=waitedForOriginalOwner||retainGuardedRecord||retainParticipatingGuard
                    ? bytes=>{guardedRecord=bytes;guardedObserved=true;} : null;
                Validate(null,deferBusyGuardedMainRecord:canDeferTopLevelMainRead,
                    observeValidatedGuardedRecord:rememberGuardedRecord);
                // Compare the same exact freshly validated read, not a second
                // constructor which could race or duplicate parsing.
                if(waitedForOriginalOwner && (!guardedObserved||!ExactBytesEqual(observed,guardedRecord)))
                    throw GmSessionRunPersistence.Invalid();
                browserOriginal?.RequireCurrent(_files,canDeferTopLevelMainRead);
                if(canDeferTopLevelMainRead && _participating && browserOriginal is {Kind:"quiescentStopped"} &&
                    _access.Workers==null && !_access.WorkerObservationRequired && _requested==null)
                {
                    // This signed original has passed fresh preflight, guard
                    // validation and the exact current condition check.
                    _originalQuiescentBrowserCondition=browserOriginal;
                    _originalQuiescentBrowserWaitToken=token;
                }
                if(retainGuardedRecord)
                {
                    if(!guardedObserved)throw GmSessionRunPersistence.Invalid();
                    _ordinaryGuardedRecord=guardedRecord;
                    _ordinaryBeforeRecoveryWaitToken=token;
                    _retainOrdinaryGuardedRecord=true;
                }
                if(retainParticipatingGuard)
                {
                    if(!guardedObserved)throw GmSessionRunPersistence.Invalid();
                    _participatingRecordWaitScope=_files.OriginalParticipatingRecordWaitScope??throw GmSessionRunPersistence.Invalid();
                    _retainParticipatingGuardedRecord=true;
                    _participatingGuardedRecord=guardedRecord;
                }
            }
            catch(GmSessionRunPersistence.MainRecordOpenBusy) when(canDeferTopLevelMainRead && !deferBrowserIntentSharing)
            {
                // This provisional local guard/client has granted no command
                // authority to the caller. Drop it before notifying or waiting;
                // do not permanently close the not-yet-acquired frame.
                _access!.Release(this,PhysicalScope?_worldIssuance:null,()=>_access=null);
                if(!retryingQuiescentValidation)quiescentOriginal=observed;
                retryingQuiescentValidation=true;
                if(onPreSendWait!=null)await onPreSendWait();
                await contention.WaitAsync(preSendToken,onPreSendWait);
                goto RetryBeforeAdmission;
            }
            catch{Dispose();throw;}
        }
        private bool CanWaitForBrowserIntentWithoutAdmission()
        {
            if (_files.HasAmbientCanonicalLease() ||
                _requested?.Owner.RootIdentity == _files.CanonicalRootAuthorityIdentity)
                return false;
            for (var parent = _parent; parent != null; parent = parent._parent)
                if (parent.Acquired && ReferenceEquals(parent.RootIdentity, RootIdentity))
                    return false;
            return true;
        }

        internal bool Acquired=>_access!=null && !_closed;
        internal bool SharesAccess(MainAdmission other)=>_access!=null && ReferenceEquals(_access,other._access);
        internal bool IsIssuedBy(FileSystemManager manager)=>ReferenceEquals(_files,manager);
        /// <summary>
        /// Tests whether this exact ordinary entry can start a selected DATA read lifetime.
        /// The caller retains the root worker-context gate; this predicate grants no access.
        /// </summary>
        /// <returns>
        /// <see langword="true"/> for live unreserved ordinary access with only its current
        /// ancestors retained; otherwise, <see langword="false"/> preserves the original route.
        /// </returns>
        internal bool CanStartSourceDataRead()
        {
            var entry = MainAdmissions.Value;
            while (entry is { Closed: true, OwnsRemote: false }) entry = entry.Parent;
            if (!ReferenceEquals(entry, this) || _access == null) return false;
            var ancestors = new HashSet<MainAdmission>(ReferenceEqualityComparer.Instance);
            for (var current = MainAdmissions.Value; current != null; current = current.Parent)
            {
                if (current.Closed && current.OwnsRemote && ReferenceEquals(current.RootIdentity, RootIdentity))
                    return false;
                ancestors.Add(current);
            }
            return _access.CanStartSourceDataRead(this, ancestors);
        }
        /// <summary>
        /// Reserves this frame's actual shared access for one validation read lifetime.
        /// </summary>
        /// <param name="scope">
        /// New reservation checked against existing borrowers and owner ancestry.
        /// </param>
        internal void ReserveWorldRead(ValidationReadReservation scope)
        {
            var access = _access;
            if (_closed || access == null) throw BrowserOriginalMainCondition.Invalid();
            var ancestors = new HashSet<MainAdmission>();
            for (var p = this; p != null; p = p.Parent) ancestors.Add(p);
            access.ReserveWorldRead(scope, ancestors);
            _worldReservedAccess = access;
        }
        /// <summary>
        /// Atomically reserves available shared access without treating unsupported entry as a read failure.
        /// </summary>
        /// <param name="scope">
        /// New read identity retaining this frame's physical admission.
        /// </param>
        /// <param name="preparedWindow">
        /// Exact publisher DATA window, or <see langword="null"/> to require no active mutations.
        /// </param>
        /// <returns>
        /// <see langword="true"/> if reserved; otherwise, <see langword="false"/> without changing shared state.
        /// </returns>
        internal bool TryReserveWorldRead(ValidationReadReservation scope, CleanupProofReadWindow? preparedWindow = null)
        {
            var access = _access;
            if (_closed || access == null) return false;
            var ancestors = new HashSet<MainAdmission>();
            for (var p = this; p != null; p = p.Parent) ancestors.Add(p);
            if (!access.TryReserveWorldRead(scope, ancestors, preparedWindow)) return false;
            _worldReservedAccess = access;
            return true;
        }
        /// <summary>
        /// Releases this frame's original read reservation.
        /// </summary>
        /// <param name="scope">
        /// Original reservation to close; another identity cannot release shared access.
        /// </param>
        internal void ReleaseWorldRead(ValidationReadReservation scope)
        {
            var access = _worldReservedAccess;
            access?.ReleaseWorldRead(scope, () => _worldReservedAccess = null);
        }
        /// <summary>Borrows only this actual access's ready browser World reservation for nested Meta work.</summary>
        /// <param name="original">The same live browser original; DATA cannot identify a reservation.</param>
        /// <returns>The exclusively borrowed scope, or null when no World reservation exists.</returns>
        internal WorldValidationReadScope? BorrowWorldRead(BrowserOriginalOperationScope original)
        {
            if (_closed || Closing || BoundClosing || MetadataOnly || _access == null)
                throw BrowserOriginalMainCondition.Invalid();
            var ancestors = new HashSet<MainAdmission>();
            for (var p = MainAdmissions.Value; p != null; p = p.Parent) ancestors.Add(p);
            if (!ancestors.Contains(this)) throw BrowserOriginalMainCondition.Invalid();
            return _access.BorrowWorldRead(this, _files, original, ancestors);
        }
        /// <summary>
        /// Refuses a conflicting borrower of the reserved access.
        /// </summary>
        /// <param name="issuance">
        /// Exact opening reservation, or null to require unreserved access.
        /// </param>
        internal void RequireNoWorldReadConflict(ValidationReadReservation? issuance = null) => _access?.RequireNoWorldReadConflict(issuance);
        /// <summary>
        /// Original reservation during recovery acquisition, otherwise null.
        /// </summary>
        internal ValidationReadReservation? WorldRecoveryIssuance => _worldIssuance is { Opening: true } ? _worldIssuance : null;
        internal void RequireNoWorldMutation() => _access?.RequireNoWorldReadConflict(WorldRecoveryIssuance);
        /// <summary>
        /// Registers one mutation on this actual access before its first awaited or physical effect.
        /// </summary>
        /// <param name="expectedVersion">
        /// Exact verified root version required at registration, or no version for original independent authority.
        /// </param>
        /// <param name="expectedEntry">
        /// Exact entry that verified DATA, or no entry for independent original authority.
        /// </param>
        /// <returns>
        /// An independent token retained until the operation and its cleanup end.
        /// </returns>
        internal MainMutationReservation BeginMutation(object? expectedVersion = null, MainAdmission? expectedEntry = null) =>
            (_access ?? throw new InvalidOperationException("Mutation admission is no longer active."))
                .BeginMutation(this, WorldRecoveryIssuance, expectedVersion, expectedEntry);

        /// <summary>
        /// Applies the original mutation exclusion before fresh no-effect recovery inspection.
        /// </summary>
        internal void RequireMutationAvailable() =>
            (_access ?? throw new InvalidOperationException("Mutation admission is no longer active."))
                .RequireMutationAvailable(this, WorldRecoveryIssuance);

        /// <summary>
        /// Captures a root validation version through this frame's original physical access without filesystem checks.
        /// The caller retains the root worker-context gate for this capture.
        /// </summary>
        /// <param name="lease">
        /// Original ordinary lease whose manager and physical admission must remain unchanged and active.
        /// </param>
        /// <param name="compatibleRead">
        /// Exact healthy borrowed read reservation established by the caller, or <see langword="null"/> outside a read set.
        /// </param>
        /// <param name="version">
        /// Current root identity on success, or <see langword="null"/> when this access cannot support reuse.
        /// </param>
        /// <returns>
        /// <see langword="true"/> if this original access is eligible and no root mutation is active; otherwise, <see langword="false"/>.
        /// </returns>
        internal bool TryCaptureRecoveryValidationVersion(CanonicalWriteLease lease,
            ValidationReadReservation? compatibleRead, out object? version)
        {
            var access = _access;
            version = null;
            var found = false;
            for (var current = MainAdmissions.Value; current != null; current = current.Parent)
            {
                if (current.RootIdentity == RootIdentity && (current.Closed || current.Closing || current.BoundClosing))
                    return false;
                if (ReferenceEquals(current, this)) found = true;
            }
            return found && access != null &&
                access.TryCaptureRecoveryValidationVersion(this, _files, lease, compatibleRead, out version);
        }

        /// <summary>
        /// Captures a DATA version only when every live borrower belongs to this exact current ancestry.
        /// </summary>
        /// <param name="lease">
        /// Original physical lease still owned by this admission.
        /// </param>
        /// <param name="version">
        /// Current root token, or no reusable token for a conflicting sibling or retired ancestry.
        /// </param>
        /// <returns>
        /// Whether source DATA can participate without widening the existing borrower contract.
        /// </returns>
        internal bool TryCaptureSourceDataVersion(CanonicalWriteLease lease, out object? version)
        {
            var ancestors = new HashSet<MainAdmission>(ReferenceEqualityComparer.Instance);
            for (var current = MainAdmissions.Value; current != null; current = current.Parent)
                ancestors.Add(current);
            version = null;
            return ancestors.Contains(this) && _access != null &&
                _access.TryCaptureRecoveryValidationVersion(this, _files, lease, null, out version, ancestors);
        }

        /// <summary>
        /// Starts physical teardown atomically with read reservation, before detaching any lease resource.
        /// </summary>
        internal void BeginPhysicalLeaseClose() => _access?.BeginPhysicalLeaseClose(this, _worldIssuance);
        internal BrowserOriginalMainCondition CaptureBrowserCondition(string generation)
        {
            if(_originalQuiescentBrowserCondition is { } retained && _access?.Guard!=null &&
                !MetadataOnly && !PhysicalScope && !BoundClosing && !_files.HasAmbientCanonicalLease())
                return CaptureRetainedQuiescentBrowserCondition(generation,retained);
            Validate(null);
            if(MetadataOnly)throw BrowserOriginalMainCondition.Invalid();
            var active=_access?.Remote?.Identity ?? (_access?.Original?.Pin!=null?_access.Original.Owner.Identity:null);
            BrowserOriginalMainCondition condition;
            if(active!=null)condition=new("active",_files.BasePath,generation,active);
            else {
                if(_access?.Guard==null)throw BrowserOriginalMainCondition.Invalid();
                _access.Guard.Validate();
                var bytes=GmSessionRunPersistence.Read(_files.BasePath);
                var stopped=bytes==null?null:GmSessionRunRecordCodec.Decode(bytes);
                condition=stopped==null?new("quiescentAbsent",_files.BasePath,generation):new("quiescentStopped",_files.BasePath,generation,StoppedRecord:stopped);
            }
            condition.RequireCurrent(_files);return condition;
        }
        // An already authenticated independent browser direct reader needs
        // one fresh generation and one fresh exact Main observation. Do not
        // call RequireCurrent's second raw Main open after validating the owner.
        internal void ValidateIndependentBrowserCondition(BrowserOriginalMainCondition condition,
            Action requireOriginalScope)
        {
            var contention=new OrdinaryContentionWait();
            var originalWait=OriginalParticipatingRecordWait;
            void RequireWaitBinding()
            {
                requireOriginalScope();
                if(!ReferenceEquals(OriginalParticipatingRecordWait,originalWait))
                    throw BrowserOriginalMainCondition.Invalid();
            }
            while(true)
            {
                RequireWaitBinding();
                if(Closed||Closing||BoundClosing||MetadataOnly||PhysicalScope||!Acquired||
                    _files.HasAmbientCanonicalLease())
                    throw BrowserOriginalMainCondition.Invalid();
                condition.Validate(_files.BasePath,_files.ObserveExistingHelperGenerationForIndependentRead(RequireWaitBinding));
                RequireWaitBinding();
                try
                {
                    var active=_access?.Remote?.Identity ??
                        (_access?.Original?.Pin!=null?_access.Original.Owner.Identity:null);
                    if(active!=null)
                    {
                        if(condition.ActiveIdentity==null||condition.Kind!="active"||
                            !GmSessionRunValidation.IdentityMatches(condition.ActiveIdentity,active))
                            throw BrowserOriginalMainCondition.Invalid();
                        // Remote.Validate and the local original pin check
                        // already read/compare the exact current Running record.
                        // Tag only the local final record constructor here.
                        Validate(null,deferBusyDiagnosticMainRecord:true,deferIndependentMainRecord:true);
                    }
                    else
                    {
                        if(condition.Kind=="active"||_access?.Guard==null)
                            throw BrowserOriginalMainCondition.Invalid();
                        var observed=false;
                        byte[]? bytes=null;
                        Validate(null,deferBusyGuardedMainRecord:true,
                            observeValidatedGuardedRecord:value=>{bytes=value;observed=true;});
                        if(!observed)throw BrowserOriginalMainCondition.Invalid();
                        condition.RequireObservedRecord(bytes);
                    }
                    RequireWaitBinding();
                    return;
                }
                catch(GmSessionRunPersistence.MainRecordOpenBusy)
                {
                    // The exact final-record constructor, before any source
                    // data/effect. Retain this owner; no new recovery, pin or
                    // operation is admitted by the wait.
                    RequireWaitBinding();
                    originalWait?.ObserveSharing();
                    contention.Wait(keepAlive:()=>{
                        RequireWaitBinding();
                        originalWait?.ObserveSharing();
                        originalWait?.ValidateAfterSharing();
                    });
                    RequireWaitBinding();
                    originalWait?.ValidateAfterSharing();
                }
            }
        }
        private BrowserOriginalMainCondition CaptureRetainedQuiescentBrowserCondition(string generation,
            BrowserOriginalMainCondition retained)
        {
            var contention=new OrdinaryContentionWait();
            while(true)
            {
                _originalQuiescentBrowserWaitToken.ThrowIfCancellationRequested();
                try
                {
                    byte[]? bytes=null;var verified=false;
                    // Revalidate the live guard and exact final Main record in
                    // a fresh observation. No raw duplicate record open or
                    // physical mutation is replayed on the constructor wait.
                    Validate(null,deferBusyGuardedMainRecord:true,
                        observeValidatedGuardedRecord:value=>{bytes=value;verified=true;});
                    if(!verified||bytes==null||GmSessionRunRecordCodec.Decode(bytes)!=retained.StoppedRecord)
                        throw BrowserOriginalMainCondition.Invalid();
                    retained.Validate(_files.BasePath,generation);
                    retained.Validate(_files.BasePath,_files.ObserveExistingHelperGeneration());
                    return retained;
                }
                catch(GmSessionRunPersistence.MainRecordOpenBusy)
                {
                    // Its exact original guarded scope stays retained; the
                    // failed validation observations have already unwound.
                    contention.Wait(_originalQuiescentBrowserWaitToken);
                }
            }
        }
        internal GmSessionRunCoordinator.Access? Original=>_access?.Original;
        internal bool MetadataOnly=>_requested?.MetadataOnly==true;
        internal bool Closing=>(_requested?.Pin!=null && _requested.Owner.AdmissionClosed) || _access?.Remote?.Closing==true;
        internal string? ActiveGeneration=>_access?.Remote?.Identity.GenerationId ?? (_access?.Original?.Pin!=null?_access.Original.Owner.Identity.GenerationId:null);
        internal void MarkUnresolved(){_retainedRemote?.Abort();_retainedOriginal?.Owner.NotifyUncertain();}
        private bool _boundClosing;
        internal bool BoundClosing => _boundClosing ||
            _parent is { Closed: false } && _parent.RootIdentity == RootIdentity && _parent.BoundClosing;
        /// <summary>
        /// Starts original operation close only after its pending-snapshot read reservation has ended.
        /// </summary>
        internal void BeginClosing()
        {
            if (_access is { } access) access.BeginOwnerClosing(this, () => _boundClosing = true);
            else _boundClosing = true;
            _access?.Remote?.BeginClosing();
        }
        internal async Task CompleteAsync(MainOperationOutcome outcome,bool closingFailed)
        {
            if(!_ownsRemote)return;
            if(_access==null)throw GmSessionRunPersistence.Invalid();
            _access.FreezeForTerminalClose();
            await _access.Remote!.CompleteAsync(outcome,closingFailed);
        }
        /// <summary>
        /// Checks this main admission's existing remote, original-owner or guarded persisted-state route.
        /// </summary>
        /// <param name="lease">
        /// The current lease, or <see langword="null"/> for the existing lease-free checks; lease-specific generation checks remain conditional.
        /// </param>
        /// <param name="readPathPhase">
        /// Optional same-manager bounded read observations; only positive directory DATA can be
        /// shared. Guard-file, native handle, worker and persistence checks remain fresh.
        /// </param>
        internal void CompleteOrdinaryRecordWaitAdmission()
        {
            _ordinaryBeforeRecoveryWaitToken.ThrowIfCancellationRequested();
            _ordinaryBeforeRecoveryWaitToken=default;
        }

        internal void Validate(CanonicalWriteLease? lease, IReadPathObservations? readPathPhase = null,
            bool deferBusyDiagnosticMainRecord = false,bool deferBusyGuardedMainRecord=false,
            Action<byte[]?>? observeValidatedGuardedRecord=null,bool finalizationWait=false,
            bool deferIndependentMainRecord=false)
        {
            var originalWait=_retainParticipatingGuardedRecord?OriginalParticipatingRecordWait:null;
            if(!_retainOrdinaryGuardedRecord&&originalWait==null)
            {
                ValidateCore(lease,readPathPhase,deferBusyDiagnosticMainRecord,deferBusyGuardedMainRecord,observeValidatedGuardedRecord,finalizationWait,deferIndependentMainRecord);
                return;
            }
            // This exact original local guard was admitted by the independent
            // ordinary caller. Every validation retains its exact stopped/absent
            // record. Existing explicitly tagged callers still receive their
            // original typed constructor observation, not an implicit wait.
            if(deferBusyGuardedMainRecord||deferBusyDiagnosticMainRecord)
            {
                ValidateCore(lease,readPathPhase,deferBusyDiagnosticMainRecord,true,observeValidatedGuardedRecord,finalizationWait,deferIndependentMainRecord);
                return;
            }
            var waited=false;
            var contention=new OrdinaryContentionWait();
            while(true)
            {
                try
                {
                    ValidateCore(lease,readPathPhase,false,true,observeValidatedGuardedRecord,finalizationWait,deferIndependentMainRecord);
                    if(waited)originalWait?.ValidateAfterSharing();
                    return;
                }
                catch(GmSessionRunPersistence.MainRecordOpenBusy)
                {
                    _ordinaryBeforeRecoveryWaitToken.ThrowIfCancellationRequested();
                    // The prior validation's observation scope has unwound.
                    // Retain the exact physical owner and retry no DATA or effect.
                    readPathPhase=null;
                    waited=true;
                    originalWait?.ObserveSharing();
                    contention.Wait(_ordinaryBeforeRecoveryWaitToken,originalWait==null?null:()=>{
                        originalWait.ObserveSharing();
                        originalWait.ValidateAfterSharing();
                    });
                    _ordinaryBeforeRecoveryWaitToken.ThrowIfCancellationRequested();
                    originalWait?.ValidateAfterSharing();
                }
            }
        }

        // Only the retained, already closing participating frame may
        // observe an exact canonical constructor wait without a lease.
        internal void ValidateOriginalFinalizationWait()
        {
            if(!PhysicalScope||!BoundClosing||_workerPurpose!=null||!Acquired)
                throw GmSessionRunPersistence.Invalid();
            Validate(null,finalizationWait:true);
        }

        private void ValidateCore(CanonicalWriteLease? lease,IReadPathObservations? readPathPhase,
            bool deferBusyDiagnosticMainRecord,bool deferBusyGuardedMainRecord,Action<byte[]?>? observeValidatedGuardedRecord,
            bool finalizationWait=false,bool deferIndependentMainRecord=false)
        {
            if(_closed || _access==null)throw GmSessionRunPersistence.Invalid();
            lease?.RetiredWorkerAdmission?.RequireLocalPair(_files, lease);
            if(lease!=null && !ReferenceEquals(lease.WorkerPurpose,_workerPurpose))throw GmSessionRunPersistence.Invalid();
            var finalization=finalizationWait||lease?.Purpose==CanonicalWritePurpose.SessionFinalization;
            if(finalization && !BoundClosing)
                throw GmSessionRunPersistence.Invalid();
            if(_access.Remote is { } remote) {
                using var remoteTiming = _files.MeasureOperation("MainAdmission.Validate.Remote");
                if(lease?.Purpose==CanonicalWritePurpose.SessionReplacement)throw GmSessionRunPersistence.Invalid();
                using (_files.MeasureOperation("MainAdmission.Validate.RemoteCheck"))
                    remote.Validate(_files,finalization,OriginalParticipatingRecordWait,deferIndependentMainRecord,
                        allowDirectoryObservations: _access.Workers == null && !_access.WorkerObservationRequired);
                if(OperatingSystem.IsWindows() && !(Closing && finalization))
                    using (_files.MeasureOperation("MainAdmission.Validate.WorkerInventory"))
                        _files.RequireAbsentMainWorkerInventory();
                if(_access.WorkerObservationRequired && !(Closing && finalization)) {
                    // This observation can only withdraw an already granted
                    // original connection. It cannot grant/replace inventory authority.
                    using var observationTiming = _files.MeasureOperation("MainAdmission.Validate.WorkerObservation");
                    var observed=GmWorkerRunLedger.ObserveAsync(new(_files.BasePath)).GetAwaiter().GetResult();
                    if(observed.Kind!=WorkerRunObservationKind.Quiescent)throw GmSessionRunPersistence.Invalid();
                }
                if(lease!=null)
                    using (_files.MeasureOperation("MainAdmission.Validate.GenerationRead"))
                        if(_files.ReadLocalGenerationSnapshotBelowWorkerFence(lease).Binding.Id!=remote.Identity.GenerationId)throw GmSessionRunPersistence.Invalid();
                lease?.RetiredWorkerAdmission?.RequireLocalPair(_files, lease);
                return;
            }
            if(_access.Original is { } a)
            {
                using var originalTiming = _files.MeasureOperation("MainAdmission.Validate.OriginalOwner");
                if(a.Pin!=null && lease?.Purpose==CanonicalWritePurpose.SessionReplacement)throw GmSessionRunPersistence.Invalid();
                using (_files.MeasureOperation("MainAdmission.Validate.OriginalOwnerCheck"))
                    a.Owner.ValidateAccess(a,finalization,deferBusyDiagnosticMainRecord);
                if(a.Pin!=null && lease!=null)
                    using (_files.MeasureOperation("MainAdmission.Validate.GenerationRead"))
                        if(_files.ReadLocalGenerationSnapshotBelowWorkerFence(lease).Binding.Id!=a.Owner.Identity.GenerationId)
                            throw GmSessionRunPersistence.Invalid();
                return;
            }
            var observations = _access.Workers == null && !_access.WorkerObservationRequired
                ? _files.BeginAdmissionDirectoryObservations(readPathPhase) : null;
            try
            {
                using var guardTiming = _files.MeasureOperation("MainAdmission.Validate.Guard");
                using (_files.MeasureOperation("MainAdmission.Validate.GuardCheck"))
                    _access.Guard!.Validate(observations);
                if(OperatingSystem.IsWindows())
                    using (_files.MeasureOperation("MainAdmission.Validate.WorkerInventory"))
                        _files.RequireAbsentMainWorkerInventory(observations);
                if(_access.Workers is { } workers)
                    using (_files.MeasureOperation("MainAdmission.Validate.WorkerObservation"))
                        workers.ValidateMainAdmission(_files,_workerPurpose);
                byte[]? bytes;
                using (_files.MeasureOperation("MainAdmission.Validate.PersistenceRead"))
                    bytes=deferBusyGuardedMainRecord
                        ? GmSessionRunPersistence.ReadWithTaggedFinalRecordOpen(_files.BasePath,
                            (_retainOrdinaryGuardedRecord||_retainParticipatingGuardedRecord)?observations:null)
                        : GmSessionRunPersistence.Read(_files.BasePath,observations:observations);
                if((_retainOrdinaryGuardedRecord&&!ExactBytesEqual(_ordinaryGuardedRecord,bytes))||
                    (_retainParticipatingGuardedRecord&&!ExactBytesEqual(_participatingGuardedRecord,bytes)))
                    throw GmSessionRunPersistence.Invalid();
                if(bytes==null){observeValidatedGuardedRecord?.Invoke(null);return;}
                GmSessionRunRecord r;
                using (_files.MeasureOperation("MainAdmission.Validate.DecodePersistence"))
                    r=GmSessionRunRecordCodec.Decode(bytes);
                var backend=OperatingSystem.IsWindows()?GmSessionRunBackend.WindowsJob:GmSessionRunBackend.LinuxSupervisor;
                if(r.Disposition!=GmSessionRunDisposition.Stopped || r.Identity.Backend!=backend ||
                    !GmSessionRunValidation.AdmissionRootMatches(r.Identity.RootKey,_files.BasePath,backend))throw GmSessionRunPersistence.Invalid();
                observeValidatedGuardedRecord?.Invoke(bytes);
            }
            finally { _files.EndAdmissionDirectoryObservations(observations); }
        }
        public async ValueTask DisposeAsync()
        {
            var remote=_ownsRemote?_access?.Remote:null;
            Dispose();if(remote!=null)await remote.DisposeAsync();
        }
        /// <summary>
        /// Releases this frame, refusing disposal of an original owner with an active pending-snapshot reservation.
        /// </summary>
        public void Dispose()
        {
            if(_closed)return;
            try
            {
                if (_access == null) _closed = true;
                else _access.Release(this, PhysicalScope ? _worldIssuance : null, () => _closed = true);
            }
            finally
            {
                if (_closed)
                {
                    _access = null;
                    if (MainAdmissions.Value == this) MainAdmissions.Value = _parent;
                }
            }
        }
    }
    private sealed partial class MainAccess(MainAdmission owner, GmMainOwnerGuard? guard,GmSessionRunCoordinator.Access? original,GmMainOperationClient? remote=null,bool workerObservationRequired=false)
    {
        private readonly object _state = new();
        private int _references=1;
        private bool _frozen;
        private readonly HashSet<MainAdmission> _admissions = [owner];
        private readonly HashSet<MainAdmission> _physicalClosing = [];
        private readonly HashSet<MainMutationReservation> _mutations = [];
        private ValidationReadReservation? _worldRead;
        /// <summary>
        /// Selects ordinary DATA eligibility before acquiring any new physical lease.
        /// The caller retains the root worker-context gate before this state lock.
        /// </summary>
        /// <param name="entry">
        /// Exact current acquired entry whose existing access will be retained.
        /// </param>
        /// <param name="ancestors">
        /// Exact calling ancestry; siblings and already held physical frames are ineligible.
        /// </param>
        /// <returns>
        /// <see langword="true"/> only for an active normal unreserved session access;
        /// otherwise, <see langword="false"/> without creating or recovering anything.
        /// </returns>
        internal bool CanStartSourceDataRead(MainAdmission entry, HashSet<MainAdmission> ancestors)
        {
            lock (_state)
                return !_frozen && _references != 0 && !owner.Closed && _admissions.Contains(entry) &&
                    remote == null && Workers == null && !workerObservationRequired &&
                    original?.MetadataOnly != true && original?.Owner.AdmissionClosed != true &&
                    owner.RootIdentity.WorkerContext == null && _worldRead == null &&
                    _mutations.Count == 0 && _physicalClosing.Count == 0 &&
                    !_admissions.Any(p => p.Closed || p.Closing || p.BoundClosing || p.MetadataOnly ||
                        p.PhysicalScope || !ancestors.Contains(p));
        }
        /// <summary>
        /// Checks the exact ordinary physical admission and captures its root version under shared access state.
        /// The caller retains the root worker-context gate before entering this state lock.
        /// </summary>
        /// <param name="admission">
        /// Original physical frame belonging to this shared access.
        /// </param>
        /// <param name="files">
        /// Manager that issued <paramref name="admission"/> and must own <paramref name="lease"/>.
        /// </param>
        /// <param name="lease">
        /// Original active ordinary lease; special authority and pending decision routes are ineligible.
        /// </param>
        /// <param name="compatibleRead">
        /// Exact healthy borrowed read reservation, or <see langword="null"/> to require unreserved access.
        /// </param>
        /// <param name="version">
        /// Current root version on success, or <see langword="null"/> when reuse is unsupported.
        /// </param>
        /// <param name="ancestors">
        /// Exact allowed borrower ancestry for file DATA, or no extra restriction for the original fact adapter.
        /// </param>
        /// <returns>
        /// <see langword="true"/> if the original access remains eligible and its root has no active mutation; otherwise, <see langword="false"/>.
        /// </returns>
        internal bool TryCaptureRecoveryValidationVersion(MainAdmission admission, FileSystemManager files,
            CanonicalWriteLease lease, ValidationReadReservation? compatibleRead, out object? version,
            HashSet<MainAdmission>? ancestors = null)
        {
            lock (_state)
            {
                version = null;
                if (_frozen || _references == 0 || owner.Closed || !_admissions.Contains(admission) || !admission.PhysicalScope ||
                    !ReferenceEquals(lease.Owner, files) || !ReferenceEquals(lease.MainAdmission, admission) ||
                    !lease.IsActive || lease.Purpose != CanonicalWritePurpose.SessionMutation ||
                    lease.WorkerPurpose != null || lease.WorkerRootPin != null || lease.PendingLocalDecision != null ||
                    lease.MutationIntentRecorder != null || lease.IsLegacyStorageRecovery || lease.BrowserLocalAccess != null ||
                    files.HasBrowserOriginalOperation || remote != null || Workers != null || workerObservationRequired ||
                    original?.MetadataOnly == true || original?.Owner.AdmissionClosed == true ||
                    owner.RootIdentity.WorkerContext != null || _mutations.Count != 0 || _physicalClosing.Count != 0 ||
                    (_worldRead != null && (!ReferenceEquals(_worldRead, compatibleRead) || compatibleRead!.Closed ||
                        !ReferenceEquals(compatibleRead.RetainedPhysicalAdmission, admission))) ||
                    _admissions.Any(p => p.Closed || p.Closing || p.BoundClosing || p.MetadataOnly ||
                        ancestors != null && !ancestors.Contains(p) ||
                        (p.PhysicalScope && !ReferenceEquals(p, admission))))
                    return false;
                return owner.RootIdentity.ValidationEpoch.TryCapture(out version);
            }
        }

        /// <summary>
        /// Reserves shared access without mutations, closing or unrelated physical or sibling borrowers.
        /// </summary>
        /// <param name="scope">
        /// Read reservation to install.
        /// </param>
        /// <param name="ancestors">
        /// Existing owner ancestry permitted to remain while the reservation is active.
        /// </param>
        internal void ReserveWorldRead(ValidationReadReservation scope, HashSet<MainAdmission> ancestors)
        {
            if (!TryReserveWorldRead(scope, ancestors))
                throw new InvalidOperationException("World read phase conflicts with an existing original admission.");
        }
        /// <summary>
        /// Checks availability and installs one read reservation under the same shared state lock.
        /// </summary>
        /// <param name="scope">
        /// New read reservation, never a request to nest an existing one.
        /// </param>
        /// <param name="ancestors">
        /// The exact retained owner ancestry allowed to remain active.
        /// </param>
        /// <param name="preparedWindow">
        /// Publisher-issued exact mutation window, or <see langword="null"/> for the original mutation-free reservation.
        /// </param>
        /// <returns>
        /// <see langword="true"/> if reserved; otherwise, <see langword="false"/> with no reservation installed.
        /// </returns>
        internal bool TryReserveWorldRead(ValidationReadReservation scope, HashSet<MainAdmission> ancestors,
            CleanupProofReadWindow? preparedWindow = null)
        {
            lock (_state)
            {
                var retained = scope.RetainedPhysicalAdmission;
                if (_frozen || _worldRead != null || _references == 0 ||
                    (preparedWindow == null ? _mutations.Count != 0 : !preparedWindow.MatchesMutations(_mutations)) ||
                    _physicalClosing.Count != 0 ||
                    (retained != null && (!retained.PhysicalScope || !_admissions.Contains(retained))) ||
                    _admissions.Any(p => p.Closed || p.Closing || p.BoundClosing || !ancestors.Contains(p) ||
                        (p.PhysicalScope && !ReferenceEquals(p, retained))))
                    return false;
                _worldRead = scope;
                return true;
            }
        }
        /// <summary>
        /// Withdraws only the matching shared-access read reservation.
        /// </summary>
        /// <param name="scope">
        /// Original reservation to withdraw.
        /// </param>
        /// <param name="markReleased">
        /// Clears the owning frame's release pointer before another reservation can enter.
        /// </param>
        internal void ReleaseWorldRead(ValidationReadReservation scope, Action markReleased)
        {
            lock (_state)
            {
                if (!ReferenceEquals(_worldRead, scope)) return;
                markReleased();
                _worldRead = null;
            }
        }
        /// <summary>Checks exact reservation, manager, active physical frame and ancestry before one nested borrow.</summary>
        /// <param name="entry">Actual current Main access frame.</param>
        /// <param name="files">Original manager; a same-root foreign manager is not interchangeable.</param>
        /// <param name="original">Actual processing original already bound to the reservation.</param>
        /// <param name="ancestors">Calling ancestry; unrelated or parallel borrowers refuse.</param>
        /// <returns>The existing scope with one Meta borrow, or null outside a World reservation.</returns>
        internal WorldValidationReadScope? BorrowWorldRead(MainAdmission entry, FileSystemManager files,
            BrowserOriginalOperationScope original, HashSet<MainAdmission> ancestors)
        {
            lock (_state)
            {
                if (_worldRead == null) return null;
                if (_worldRead is not WorldValidationReadScope scope ||
                    _frozen || _references == 0 || owner.Closed || !_admissions.Contains(entry) ||
                    _mutations.Count != 0 || _physicalClosing.Count != 0 ||
                    scope.Lease is not { IsActive: true } lease ||
                    !ReferenceEquals(lease.Owner, files) || lease.Purpose != CanonicalWritePurpose.PublicationReadQuiescence ||
                    lease.MainAdmission is not { PhysicalScope: true } physical || !_admissions.Contains(physical) ||
                    _admissions.Any(p => p.Closed || p.Closing || p.BoundClosing || p.MetadataOnly ||
                        !ancestors.Contains(p) && !ReferenceEquals(p, physical)))
                    throw BrowserOriginalMainCondition.Invalid();
                scope.BorrowMeta(files, original);
                return scope;
            }
        }
        /// <summary>
        /// Refuses access unless unreserved or borrowed by the exact opening reservation.
        /// </summary>
        /// <param name="issuance">
        /// Opening read reservation, or null for ordinary borrowing or mutation.
        /// </param>
        internal void RequireNoWorldReadConflict(ValidationReadReservation? issuance)
        { lock (_state) { if (_worldRead != null && !ReferenceEquals(_worldRead, issuance))
            throw new InvalidOperationException("Original access is reserved by a World read phase."); } }
        /// <summary>
        /// Starts console lifecycle closing atomically with pending-snapshot read reservation.
        /// Browser World/Meta close behavior remains governed by its existing proof contract.
        /// </summary>
        /// <param name="admission">
        /// Original live frame beginning close.
        /// </param>
        /// <param name="markClosing">
        /// Marks that frame closing under the same lock after the read check succeeds.
        /// </param>
        internal void BeginOwnerClosing(MainAdmission admission, Action markClosing)
        {
            lock (_state)
            {
                if (_worldRead is PendingSnapshotValidationReadScope)
                    throw new InvalidOperationException("Pending snapshot validation must close before its original operation.");
                if (!_admissions.Contains(admission) || admission.Closed)
                    throw new InvalidOperationException("The original admission is no longer active.");
                markClosing();
            }
        }

        /// <summary>
        /// Starts physical close before the lease can detach resources, excluding new read reservations.
        /// </summary>
        /// <param name="admission">
        /// Exact physical frame being closed.
        /// </param>
        /// <param name="issuance">
        /// Original owned read acquisition, or <see langword="null"/> for an ordinary lease.
        /// </param>
        internal void BeginPhysicalLeaseClose(MainAdmission admission, ValidationReadReservation? issuance)
        {
            lock (_state)
            {
                RequirePendingSnapshotRelease(issuance);
                if (_admissions.Contains(admission)) _physicalClosing.Add(admission);
            }
        }

        /// <summary>
        /// Atomically registers a local and root mutation outside a reserved read, except its exact owned opening recovery.
        /// </summary>
        /// <param name="admission">
        /// Original live admission performing the mutation.
        /// </param>
        /// <param name="recoveryIssuance">
        /// Exact opening recovery identity, or <see langword="null"/> for ordinary mutation.
        /// </param>
        /// <param name="expectedVersion">
        /// Exact fresh fence version checked atomically by the root, or no version for independent authority.
        /// </param>
        /// <param name="expectedEntry">
        /// Exact source-verifying entry whose current ancestry must remain exclusive through registration.
        /// </param>
        /// <returns>
        /// A separately tracked token; nested tokens cannot release each other.
        /// </returns>
        internal MainMutationReservation BeginMutation(MainAdmission admission, ValidationReadReservation? recoveryIssuance,
            object? expectedVersion = null, MainAdmission? expectedEntry = null)
        {
            lock (_state)
            {
                RequireMutationAvailable(admission, recoveryIssuance);
                if (expectedVersion != null)
                {
                    var ancestors = new HashSet<MainAdmission>(ReferenceEqualityComparer.Instance);
                    for (var current = MainAdmissions.Value; current != null; current = current.Parent) ancestors.Add(current);
                    if (!ReferenceEquals(MainAdmissions.Value, expectedEntry) || !ancestors.Contains(admission) ||
                        _admissions.Any(p => p.Closed || p.Closing || p.BoundClosing || p.MetadataOnly || !ancestors.Contains(p)))
                        throw new InvalidOperationException("The verified source entry changed before mutation admission.");
                }
                var token = new MainMutationReservation(ReleaseMutation);
                _mutations.Add(token);
                try { owner.RootIdentity.ValidationEpoch.Begin(token, expectedVersion); }
                catch
                {
                    _mutations.Remove(token);
                    throw;
                }
                return token;
            }
        }

        /// <summary>
        /// Checks the identical mutation predicate without registering a no-effect inspection as a write.
        /// </summary>
        /// <param name="admission">
        /// Original live admission performing the inspection or mutation.
        /// </param>
        /// <param name="recoveryIssuance">
        /// Exact opening reservation, or no special recovery issuance.
        /// </param>
        internal void RequireMutationAvailable(MainAdmission admission, ValidationReadReservation? recoveryIssuance)
        {
            lock (_state)
            {
                if (_frozen || admission.Closed || !_admissions.Contains(admission) || _physicalClosing.Contains(admission) ||
                    (_worldRead != null && !(ReferenceEquals(_worldRead, recoveryIssuance) && recoveryIssuance!.Opening)))
                    throw new InvalidOperationException("Mutation conflicts with reserved or closing original access.");
            }
        }

        /// <summary>
        /// Removes the supplied local mutation identity, then retires its root identity last under shared state.
        /// </summary>
        /// <param name="token">
        /// Token issued by this access; a foreign or retired token has no effect.
        /// </param>
        private void ReleaseMutation(MainMutationReservation token)
        {
            lock (_state)
            {
                if (_mutations.Remove(token)) owner.RootIdentity.ValidationEpoch.End(token);
            }
        }

        /// <summary>
        /// Checks pending-snapshot teardown while the caller holds the shared state lock.
        /// </summary>
        /// <param name="physicalIssuance">
        /// Exact owned physical acquisition identity, or <see langword="null"/> for another frame.
        /// </param>
        private void RequirePendingSnapshotRelease(ValidationReadReservation? physicalIssuance)
        {
            if (_worldRead is PendingSnapshotValidationReadScope pending &&
                !(ReferenceEquals(pending, physicalIssuance) && (pending.Opening || pending.Closed)))
                throw new InvalidOperationException("Pending snapshot validation must close before its original operation.");
        }
        internal GmWorkerRootContext? Workers;
        internal bool WorkerObservationRequired=>workerObservationRequired;
        internal bool IsInitialOwner(MainAdmission admission)=>ReferenceEquals(owner,admission);
        internal GmMainOperationClient? Remote=>remote;
        internal GmMainOwnerGuard? Guard=>guard;
        internal GmSessionRunCoordinator.Access? Original=>original;
        /// <summary>
        /// Retains this actual access for one compatible live borrower.
        /// </summary>
        /// <param name="admission">
        /// New admission frame to retain exactly once.
        /// </param>
        /// <param name="issuance">
        /// Exact read reservation opening recovery, or null outside that acquisition.
        /// </param>
        /// <returns>
        /// This same shared access after successful retention.
        /// </returns>
        internal MainAccess Retain(MainAdmission admission, ValidationReadReservation? issuance)
        {
            lock(_state)
            {
                if(_frozen || _references==0)throw GmSessionRunPersistence.Invalid();
                if (_worldRead != null && !ReferenceEquals(_worldRead, issuance)) throw new InvalidOperationException("Original access is reserved by a World read phase.");
                if (!_admissions.Add(admission)) throw GmSessionRunPersistence.Invalid();
                _references++;return this;
            }
        }
        /// <summary>
        /// Freezes terminal ownership after rejecting an active pending-snapshot read without changing state.
        /// </summary>
        internal void FreezeForTerminalClose()
        {
            lock(_state)
            {
                RequirePendingSnapshotRelease(null);
                _frozen=true;
                if(_references!=1)throw new IOException("Original operation still owns filesystem leases; close is unconfirmed.");
            }
        }
        /// <summary>
        /// Atomically closes and removes an admission only when its retained read reservation permits it.
        /// </summary>
        /// <param name="admission">
        /// The original admission being disposed.
        /// </param>
        /// <param name="physicalIssuance">
        /// Exact physical acquisition identity, or null for a nonphysical original owner.
        /// </param>
        /// <param name="markClosed">
        /// Marks that admission closed after the reservation check and before removal under the same lock.
        /// </param>
        public void Release(MainAdmission admission, ValidationReadReservation? physicalIssuance, Action markClosed)
        {
            bool release;
            lock (_state)
            {
                RequirePendingSnapshotRelease(physicalIssuance);
                markClosed();
                if (!_admissions.Remove(admission)) return;
                _physicalClosing.Remove(admission);
                release = --_references == 0;
            }
            if(release){Workers?.ReleaseClient();guard?.Dispose();original?.Pin?.Dispose();}
        }
    }
    // Negative admission is observed without creating or adopting a worker
    // ledger. The Windows main route cannot reinterpret a Linux-only inventory.
    /// <summary>
    /// Requires worker inventory absence under the original root gate without creating or adopting an inventory.
    /// </summary>
    internal void RequireAbsentMainWorkerInventory() => RequireAbsentMainWorkerInventory(null);

    /// <summary>
    /// Requires fresh inventory absence while optionally sharing this invocation's positive directory DATA.
    /// </summary>
    /// <param name="observations">
    /// Optional directory DATA shared only within this synchronous admission; null keeps independent fresh helpers.
    /// Inventory absence is always freshly observed.
    /// </param>
    internal void RequireAbsentMainWorkerInventory(AdmissionDirectoryObservations? observations)
    {
        using var operationTiming = MeasureOperation("MainAdmission.WorkerInventory.GateAndBody");
        var root=CanonicalRootAuthorityIdentity;
        lock(root.WorkerContextGate) {
            using var bodyTiming = MeasureOperation("MainAdmission.WorkerInventory.Body");
            if(root.WorkerContext!=null)throw GmSessionRunPersistence.Invalid();
            TrustedLocalFileScope.CreateAndObserveNamespace(BasePath,
                new WorkerLedgerTarget(BasePath).DirectoryPath,out var observed,
                observeEntry:observations==null?null:observations.Observe,timingOwner:this,
                constructionOperationName:"MainAdmission.WorkerInventory.ScopeConstruction",
                observationOperationName:"MainAdmission.WorkerInventory.ObserveNamespace");
            if(observed.BlockingFileAncestor!=null || observed.Kind!=TrustedLocalNamespaceKind.Missing)
                throw GmSessionRunPersistence.Invalid();
        }
    }
    private bool HasKnownMainWorkerInventory()
    {
        var observed=new TrustedLocalFileScope([BasePath]).ObserveNamespace(new WorkerLedgerTarget(BasePath).DirectoryPath);
        if(observed.BlockingFileAncestor!=null || observed.Kind==TrustedLocalNamespaceKind.File)
            throw GmSessionRunPersistence.Invalid();
        return observed.Kind!=TrustedLocalNamespaceKind.Missing;
    }
    private void EnsureMainMutationAllowed(CanonicalWriteLease lease)
    {
        if(lease.MainAdmission==null)throw GmSessionRunPersistence.Invalid();
        lease.MainAdmission.RequireNoWorldMutation();
        if(lease.MainAdmission.MetadataOnly || lease.Purpose==CanonicalWritePurpose.SessionFinalization)
            throw GmSessionRunPersistence.Invalid();
        lease.MainAdmission.Validate(lease);
        if(CurrentBrowserOriginalScope() is { Cleanup:true } cleanup)
        {
            cleanup.ValidateOwner(lease.MainAdmission);
            cleanup.ValidateCleanupInventory();
        }
    }
    internal MainOperationClose? DescribeMainOperationClose(MainOperationOutcome outcome,bool closingFailed)
    {
        for(var p=MainAdmissions.Value;p!=null;p=p.Parent)if(p.RootIdentity==CanonicalRootAuthorityIdentity && p.DescribeClose(outcome,closingFailed) is { } close)return close;
        return null;
    }
    internal void MarkMainOperationUnresolved()
    {
        for(var p=MainAdmissions.Value;p!=null;p=p.Parent)if(p.RootIdentity==CanonicalRootAuthorityIdentity){p.MarkUnresolved();return;}
    }
    internal void BeginMainOperationClosing()
    {
        for(var p=MainAdmissions.Value;p!=null;p=p.Parent)if(!p.Closed && p.RootIdentity==CanonicalRootAuthorityIdentity){p.BeginClosing();return;}
    }
    internal Task<CanonicalWriteLease> AcquireMainMetadataLeaseAsync()=>
        AcquireCanonicalWriteLeaseWithAmbientAsync(CanonicalWritePurpose.MainMetadata,CancellationToken.None);
    private void EnsureMainBeforeRecovery(CanonicalWriteLease lease,string diagnosticOrigin="other",BrowserPhaseCut cut=BrowserPhaseCut.Other,
        bool deferBusyDiagnosticMainRecord=false,CancellationToken evidenceCancellation=default)
    {
        lease.MainAdmission!.Validate(lease,deferBusyDiagnosticMainRecord:deferBusyDiagnosticMainRecord);
        if(lease.MainAdmission.MetadataOnly)throw GmSessionRunPersistence.Invalid();
        _ = PreflightBrowserOriginalAdmission(lease.MainAdmission,lease,diagnosticOrigin,cut,
            evidenceCancellation:evidenceCancellation);
        // Original active recovery must inspect generation-changing intent before
        // effects. The typed trusted-local reader handles in-generation journals.
        if(lease.MainAdmission.ActiveGeneration!=null)
            new TrustedLocalFilePublication(this,new TrustedLocalFileScope([BasePath])).ValidateMainRecoveryGeneration(lease);
    }
    internal void EnsureMainRecoveryGeneration(CanonicalWriteLease lease,TrustedLocalGeneration before,TrustedLocalGeneration after)
    {
        if(lease.MainAdmission?.ActiveGeneration is { } expected &&
            (before!=TrustedLocalGeneration.Existing(expected) || after!=before))
            throw GmSessionRunPersistence.Invalid();
    }
}
