using System.Text.Json;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services.GmRuntime;
using Microsoft.Extensions.Logging.Abstractions;

namespace BookOfEternityGMBridge;
internal sealed partial class BridgeHost
{
    // Reference + retained connection are authority. IDs only reject stale requests.
    private sealed class LoadSession(string id,IOwnedTerminalSession? terminal,GmSessionRunCoordinator? owner)
    {
        internal readonly string Id=id;
        internal readonly IOwnedTerminalSession? Terminal=terminal;
        internal readonly GmSessionRunCoordinator? Owner=owner;
        internal bool Cancelled,Restarting,Closed;
    }
    private LoadSession? _loadSession;
    private readonly HashSet<string> _loadSessionIds=new(StringComparer.Ordinal);
    internal Func<Task>? BeforeLoadStopReply;
    internal Func<Task>? BeforeLoadRestart;
    internal Func<Task>? BeforeLoadRestartReply;
    internal Action<Stream,GmLoadMainState>? BeforeLoadReceipt;

    private BridgeResponse CancelLoadSession(BridgeRequest request)
    {
        lock(_sync) {
            if(_loadSession==null || _loadSession.Id!=request.OperationId || _loadSession.Restarting || _loadSession.Closed)
                return BridgeResponse.Failure("This original Load is absent or its restart decision is already settled.",SnapshotStatus());
            _loadSession.Cancelled=true;
            return BridgeResponse.Success(SnapshotStatus());
        }
    }

    private async Task ServeLoadSessionAsync(Stream stream,MainOperationReader reader,BridgeRequest request,CancellationToken token)
    {
        LoadSession? operation=null;
        if(request.WaitForContention && !Guid.TryParseExact(request.OperationId,"N",out _))
            throw new InvalidDataException("Original Load wait lacks an operation identity.");
        using var stopWatchLifetime=CancellationTokenSource.CreateLinkedTokenSource(token);
        using var beforeStop=CancellationTokenSource.CreateLinkedTokenSource(token);
        var stopGate=new object();
        var stopBegun=false;
        var phase="stop";
        var pulse=request.WaitForContention?MainOperationReader.CreateBridgeWaitPulse(stream,request.OperationId!,token,phase):null;
        // Up to the first original stop transition, EOF revokes the queued
        // request. Join this reader before writing the stop receipt: the next
        // legitimate input is the original finish frame, not an EOF probe.
        async Task WatchAbandonedStopAsync()
        {
            try { _=await reader.ReadAsync<JsonElement?>(stopWatchLifetime.Token); }
            catch(OperationCanceledException) when(stopWatchLifetime.IsCancellationRequested) { return; }
            catch(Exception failure) when(failure is IOException or InvalidDataException or JsonException or ObjectDisposedException) { }
            lock(stopGate)
                if(!stopBegun && !stopWatchLifetime.IsCancellationRequested)beforeStop.Cancel();
        }
        var stopWatch=WatchAbandonedStopAsync();
        void BeginStopMetadata()
        {
            lock(stopGate)
            {
                beforeStop.Token.ThrowIfCancellationRequested();
                stopBegun=true;
            }
        }
        async Task ReportWaitAsync()
        {
            if(pulse==null)return;
            try {await pulse();}
            catch(Exception failure) when(failure is IOException or OperationCanceledException or ObjectDisposedException)
            {
                if(phase=="stop")
                    lock(stopGate)if(!stopBegun)beforeStop.Cancel();
                // After the first transition (or submitted finish), loss of
                // progress cannot settle or authorize reissuing the effect.
                pulse=null;
            }
        }
        async Task EnterLifecycleAsync(CancellationToken phaseToken)
        {
            if(pulse==null)await _shellLifecycleLock.WaitAsync(phaseToken);
            else while(!await _shellLifecycleLock.WaitAsync(TimeSpan.FromMilliseconds(100),phaseToken))await ReportWaitAsync();
        }
        GmLoadSessionReply Reply(GmLoadMainState state,bool ok=true,string? error=null)=>new(ok,request.OperationId??"",state,
            (_mainRun??operation?.Owner??_lastMainRun)?.Record?.Identity,_pty?.Identity??operation?.Terminal?.Identity,error,phase);
        try {
            await EnterLifecycleAsync(beforeStop.Token);
            try {
                if(!GmSessionRunValidation.AdmissionRootMatches(request.RootKey??"",_clientRoot,
                        OperatingSystem.IsWindows()?GmSessionRunBackend.WindowsJob:GmSessionRunBackend.LinuxSupervisor) || !Guid.TryParseExact(request.OperationId,"N",out _) ||
                    string.IsNullOrWhiteSpace(request.LoadSourceKey) || string.IsNullOrWhiteSpace(request.ExpectedGeneration))
                    throw new InvalidDataException("Incomplete immutable Load identity.");
                var terminal=_pty;var owner=_mainRun;
                if(owner!=null) {
                    if(request.ExpectedMainIdentity==null || request.ExpectedGeneration!=owner.Identity.GenerationId)
                        throw new InvalidDataException("Original main/generation mismatch.");
                    owner.ValidateStopExpectation(request.ExpectedMainIdentity);
                }
                else if(request.ExpectedMainIdentity!=null &&
                    (_lastMainRun?.Record?.Disposition!=GmSessionRunDisposition.Stopped ||
                    !GmSessionRunValidation.IdentityMatches(_lastMainRun.Identity,request.ExpectedMainIdentity)))
                    throw new InvalidDataException("Original main is no longer active.");
                if(terminal!=null && request.ExpectedTerminalRunId!=terminal.Identity.RunId)
                    throw new InvalidDataException("Original terminal mismatch.");
                if(terminal!=null && owner==null)
                    throw new InvalidOperationException("Original terminal has no admitted main owner.");
                _neutralFiles??=new FileSystemManager(_clientRoot,NullLogger<FileSystemManager>.Instance);
                if(owner==null) {
                    using var admission=_neutralFiles.BeginMainAdmission();await admission.AcquireAsync(beforeStop.Token,quiescentOnly:true);
                    await using var lease=await _neutralFiles.AcquireCanonicalWriteLeaseAsync(cancellationToken:beforeStop.Token);
                    if(_neutralFiles.ReadExistingSessionGeneration(lease)!=request.ExpectedGeneration)
                        throw new InvalidDataException("Original installed generation changed.");
                }
                lock(_sync) {
                    if(_loadSession!=null || _loadSessionIds.Count>=128 || !_loadSessionIds.Add(request.OperationId!))
                        throw new InvalidOperationException("Original Load reservation is retained or already used.");
                    operation=new(request.OperationId!,terminal,owner);_loadSession=operation;
                }
                await StopShellCoreAsync(request.WaitForContention?ReportWaitAsync:null,
                    beforeStop.Token,BeginStopMetadata); // no prepare lease spans original stop
                if(terminal!=null && (_pty!=null || (owner!=null && (owner.RetainsAuthority || owner.Record?.Disposition!=GmSessionRunDisposition.Stopped))))
                    throw new InvalidOperationException("Original stop/disposal/Stopped ACK remains unconfirmed.");
            } finally {_shellLifecycleLock.Release();}
            stopWatchLifetime.Cancel();
            await stopWatch;
            if(BeforeLoadStopReply!=null)await BeforeLoadStopReply();
            BeforeLoadReceipt?.Invoke(stream,operation!.Terminal==null?GmLoadMainState.NoActiveSession:GmLoadMainState.Stopped);
            using(var response=CancellationTokenSource.CreateLinkedTokenSource(token)) {
                response.CancelAfter(TimeSpan.FromSeconds(3));
                await MainOperationReader.WriteAsync(stream,Reply(operation!.Terminal==null?GmLoadMainState.NoActiveSession:GmLoadMainState.Stopped),response.Token);
            }
            phase="finish";
            pulse=request.WaitForContention?MainOperationReader.CreateBridgeWaitPulse(stream,request.OperationId!,token,phase):null;
            using var wait=CancellationTokenSource.CreateLinkedTokenSource(token);wait.CancelAfter(TimeSpan.FromSeconds(60));
            var finish=await reader.ReadAsync<GmLoadSessionFrame>(wait.Token)??throw new IOException("Original Load connection lost.");
            if(finish.Command!="finishLoadSession" || finish.OperationId!=operation!.Id)
                throw new InvalidDataException("Original immutable Load finish mismatch.");
            await EnterLifecycleAsync(token);
            GmLoadMainState result;
            try {
                if(BeforeLoadRestart!=null)await BeforeLoadRestart();
                lock(_sync) {
                    if(!ReferenceEquals(_loadSession,operation) || operation.Closed)throw new InvalidOperationException("Original Load authority lost.");
                    if(operation.Cancelled || !finish.Committed || !finish.RefreshConfirmed || operation.Terminal==null) {
                        result=operation.Cancelled?GmLoadMainState.Cancelled:operation.Terminal==null?GmLoadMainState.NoActiveSession:GmLoadMainState.Stopped;
                        operation.Closed=true;
                    } else {
                        if(string.IsNullOrWhiteSpace(finish.EstablishedGeneration))throw new InvalidDataException("Installed Load generation is missing.");
                        operation.Restarting=true;result=GmLoadMainState.Uncertain;
                    }
                }
                if(operation.Restarting) {
                    await StartShellCoreAsync(finish.EstablishedGeneration,request.WaitForContention?ReportWaitAsync:null,
                        oldTerminalSettled:true,stoppedPredecessor:operation.Owner!.Identity);
                    var freshOwner=_mainRun??throw new InvalidOperationException("Fresh original main is absent.");
                    result=await freshOwner.RunOperationAsync(()=> {
                        lock(_sync) {
                            if(!ReferenceEquals(_mainRun,freshOwner) || _pty==null ||
                                _pty.Identity.RunId!=freshOwner.Identity.RunId || _pty.RootExited.IsCompleted || _pty.AuthorityLost.IsCompleted ||
                                freshOwner.Identity.GenerationId!=finish.EstablishedGeneration || freshOwner.Identity.RunId==operation.Owner?.Identity.RunId)
                                throw new InvalidOperationException("Fresh original launch is unconfirmed.");
                            return Task.FromResult(OperatingSystem.IsWindows() && !_status.Ready
                                ?GmLoadMainState.StartedNotReady:GmLoadMainState.Running);
                        }
                    });
                    lock(_sync)operation.Closed=true; // original decision survives a lost reply; never replay
                }
            } finally {_shellLifecycleLock.Release();}
            if(BeforeLoadRestartReply!=null)await BeforeLoadRestartReply();
            BeforeLoadReceipt?.Invoke(stream,result);
            using var reply=CancellationTokenSource.CreateLinkedTokenSource(token);reply.CancelAfter(TimeSpan.FromSeconds(3));
            await MainOperationReader.WriteAsync(stream,Reply(result),reply.Token);
        } catch {
            // A known pre-metadata refusal is not an unresolved stop. Once
            // started, a lost receipt still retains the original reservation.
            try {using var refused=new CancellationTokenSource(TimeSpan.FromSeconds(1));
                await MainOperationReader.WriteAsync(stream,Reply(!stopBegun?GmLoadMainState.Refused:GmLoadMainState.Uncertain,false,
                    !stopBegun?"Load stopped before its first original metadata transition.":"Load session completion is unconfirmed; do not repeat."),refused.Token);
            } catch { }
        } finally {
            stopWatchLifetime.Cancel();
            await stopWatch;
            lock(_sync)if((!stopBegun || operation?.Closed==true) && ReferenceEquals(_loadSession,operation))_loadSession=null;
        }
    }
}
