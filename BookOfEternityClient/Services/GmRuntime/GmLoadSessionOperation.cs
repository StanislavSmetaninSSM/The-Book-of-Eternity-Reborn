using System.Runtime.CompilerServices;
using System.Text.Json;
using BookOfEternityClient.Core;

namespace BookOfEternityClient.Services.GmRuntime;

// One original live operation per root. This is not a durable journal or cold replay cache.
internal sealed class GmLoadSessionOperation : IAsyncDisposable
{
    private sealed class RootState
    {
        internal GmLoadSessionOperation? Active;
        internal bool Uncertain;
        internal readonly HashSet<string> Used=new(StringComparer.Ordinal);
    }
    private static readonly ConditionalWeakTable<CanonicalRootIdentity,RootState> Roots=new();
    private readonly FileSystemManager _files;
    private readonly RootState _root;
    private readonly Func<BridgeTransportEndpoint,CancellationToken,Task<Stream>> _connect;
    private Stream? _pipe;
    private MainOperationReader? _reader;
    private GmLoadSessionReply? _stop;
    private bool _finished;
#if DEBUG
    private string? _observationNonce;
    private GmLoadSessionObservation? _observation;
#endif
    internal string Id {get;}
    internal string SourceKey {get;}
    internal string? ExpectedGeneration {get;private set;}
    internal GmLoadMainState State {get;private set;}=GmLoadMainState.Refused;
    internal bool HadSession=>_stop?.State==GmLoadMainState.Stopped;

    private GmLoadSessionOperation(FileSystemManager files,RootState root,string id,string source,string? generation,
        Func<BridgeTransportEndpoint,CancellationToken,Task<Stream>>? connect)
    {
        _connect=connect??BridgeTransportConnector.ConnectAsync;
        _files=files;_root=root;Id=id;SourceKey=source;ExpectedGeneration=generation;
#if DEBUG
        try { _observationNonce=Environment.GetEnvironmentVariable(GmLoadSessionObservationWriter.NonceVariable); }
        catch { /* Opt-in diagnostics cannot change reservation. */ }
#endif
    }
    /// <summary>Reserves the existing original Load operation; the optional connector substitutes transport only, never receipt validation or ownership.</summary>
    internal static GmLoadSessionOperation Reserve(FileSystemManager files,string id,string source,string? generation,
        Func<BridgeTransportEndpoint,CancellationToken,Task<Stream>>? connect=null)
    {
        if(!Guid.TryParseExact(id,"N",out _) || string.IsNullOrWhiteSpace(source))throw new InvalidDataException("Immutable Load identity is incomplete.");
        var root=Roots.GetValue(files.CanonicalRootAuthorityIdentity,_=>new());
        lock(root) {
            if(root.Active!=null || root.Uncertain || root.Used.Count>=128 || !root.Used.Add(id))
                throw new InvalidOperationException("Load is already active, unresolved or this operation was used.");
            return root.Active=new(files,root,id,source,generation,connect);
        }
    }
    internal async Task StopAsync(CancellationToken token = default, CancellationToken beforeSendCancellation = default)
    {
        _files.RequireLoadIpcOutsideFileScopes();
        var mayHaveSent = false;
        try {
            using var preSend=CancellationTokenSource.CreateLinkedTokenSource(token,beforeSendCancellation);
            var bytes=await GmSessionRunPersistence.ReadBeforeSendAsync(_files.BasePath,preSend.Token);
            var expected=bytes==null?null:GmSessionRunRecordCodec.Decode(bytes);
            if(expected!=null && expected.Disposition is not (GmSessionRunDisposition.Running or GmSessionRunDisposition.Stopped))
                throw new InvalidOperationException("Original main is not stoppable from this Load.");
            if(ExpectedGeneration==null)
            {
                if(expected?.Disposition==GmSessionRunDisposition.Running)ExpectedGeneration=expected.Identity.GenerationId;
                else
                {
                    var observed=await _files.ReadColdLoadGenerationExpectationAsync(preSend.Token);
                    if(observed.Waited)
                    {
                        var current=await GmSessionRunPersistence.ReadBeforeSendAsync(_files.BasePath,preSend.Token);
                        if((current==null?null:GmSessionRunRecordCodec.Decode(current))!=expected)
                            throw new InvalidDataException("Original Main changed while Load waited for its generation.");
                    }
                    ExpectedGeneration=observed.Generation;
                }
            }
            var waited=false;
            var status=await _files.ReadDiagnosticStatusAsync("game_state/control/gm_bridge_status.json",preSend.Token,() =>
            { waited=true; return Task.CompletedTask; });
            if(waited)
            {
                var current=await GmSessionRunPersistence.ReadBeforeSendAsync(_files.BasePath,preSend.Token);
                if((current==null?null:GmSessionRunRecordCodec.Decode(current))!=expected || string.IsNullOrWhiteSpace(status))
                    throw new InvalidDataException("Original Main changed while Load waited for status.");
            }
            preSend.Token.ThrowIfCancellationRequested();
            if(string.IsNullOrWhiteSpace(status)) {
                if(expected?.Disposition==GmSessionRunDisposition.Running)throw new IOException("Original running bridge endpoint is absent.");
                State=GmLoadMainState.NoActiveSession;_stop=new(true,Id,State);return;
            }
            using var doc=JsonDocument.Parse(status);
            var endpoint=BridgeTransportConnector.DecodeStatus(doc.RootElement);
            var terminal=doc.RootElement.TryGetProperty("terminalRunId",out var run)?run.GetString():null;
            // Give the original stop its normal full reply budget after waiting for status.
            using var bounded=CancellationTokenSource.CreateLinkedTokenSource(token);bounded.CancelAfter(TimeSpan.FromSeconds(15));
            using (var connect = CancellationTokenSource.CreateLinkedTokenSource(bounded.Token, beforeSendCancellation))
                _pipe=await _connect(endpoint,connect.Token);
            _reader=new(_pipe);
            bounded.Token.ThrowIfCancellationRequested();
            beforeSendCancellation.ThrowIfCancellationRequested();
            // From here the original frame may commit. Explicit UI cancellation no
            // longer cancels its receipt; caller/transport uncertainty still applies.
            mayHaveSent = true;
            await MainOperationReader.WriteAsync(_pipe,new {command="beginLoadSession",operationId=Id,rootKey=_files.BasePath,
                loadSourceKey=SourceKey,expectedGeneration=ExpectedGeneration,expectedTerminalRunId=terminal,
                expectedMainIdentity=expected?.Disposition==GmSessionRunDisposition.Running?expected.Identity:null,
                waitForContention=true},bounded.Token);
            _stop=await ReadOriginalReceiptAsync(token,"stop");
            if(!_stop.Ok && _stop.OperationId==Id && _stop.State==GmLoadMainState.Refused)
            {
                // A bound stop-phase refusal establishes no first stop transition.
                _stop=null;
                mayHaveSent=false;
                throw new IOException("Original stop was refused before execution.");
            }
            if(!_stop.Ok || _stop.OperationId!=Id || _stop.State is not (GmLoadMainState.Stopped or GmLoadMainState.NoActiveSession))
                throw new IOException("Original stop/disposal receipt is unconfirmed.");
            if(expected?.Disposition==GmSessionRunDisposition.Running &&
                (_stop.State!=GmLoadMainState.Stopped || !GmSessionRunValidation.IdentityMatches(expected.Identity,_stop.MainIdentity!)))
                throw new InvalidDataException("Stop receipt belongs to another original main.");
            if(_stop.State==GmLoadMainState.Stopped && (_stop.TerminalIdentity==null || _stop.TerminalIdentity.RunId!=terminal))
                throw new InvalidDataException("Stop receipt belongs to another original terminal.");
            State=_stop.State;
        }
        catch (Exception) when (!mayHaveSent)
        {
            // Even a non-cancellation failure here never acquired stop/publication authority.
            State = GmLoadMainState.Refused;
            throw;
        }
        catch {State=GmLoadMainState.Uncertain;throw;}
    }
    private async Task<GmLoadSessionReply> ReadOriginalReceiptAsync(CancellationToken token,string phase)
    {
        var reply=await _reader!.ReadOriginalWithWaitAsync(Id,TimeSpan.FromSeconds(15),token,phase:phase)
            ??throw new IOException("Original Load receipt lost.");
        var receipt=reply.Deserialize<GmLoadSessionReply>(MainOperationReader.Json);
        if(receipt==null || receipt.ReceiptPhase!=phase)
            throw new InvalidDataException("Original Load receipt is from another phase.");
        return receipt;
    }
    internal async Task ValidateLoadGenerationAsync()
    {
        await using var lease=await _files.AcquireCanonicalWriteLeaseAsync();
        if(ExpectedGeneration!=null && _files.ReadExistingSessionGeneration(lease)!=ExpectedGeneration)
            throw new InvalidDataException("The selected view generation is stale.");
    }
    internal async Task<GmLoadMainState> FinishAsync(bool committed,bool refreshConfirmed,string? generation)
    {
        _files.RequireLoadIpcOutsideFileScopes();
        if(_finished || _stop==null)throw new InvalidOperationException("Original Load finish is absent or already consumed.");
        _finished=true;
        if(_pipe==null)return State=GmLoadMainState.NoActiveSession;
        try {
            using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await MainOperationReader.WriteAsync(_pipe,new GmLoadSessionFrame("finishLoadSession",Id,committed,refreshConfirmed,generation),deadline.Token);
            var reply=await ReadOriginalReceiptAsync(CancellationToken.None,"finish");
            var expectsRestart=committed && refreshConfirmed && HadSession;
            var acceptedState=reply.State==GmLoadMainState.Cancelled ||
                (expectsRestart ? reply.State is GmLoadMainState.Running or GmLoadMainState.StartedNotReady :
                 reply.State==(HadSession?GmLoadMainState.Stopped:GmLoadMainState.NoActiveSession));
            if(!reply.Ok || reply.OperationId!=Id || !acceptedState)throw new IOException("Original Load completion is unconfirmed.");
            if(reply.State is GmLoadMainState.Running or GmLoadMainState.StartedNotReady) {
                GmSessionRunValidation.ValidateIdentity(reply.MainIdentity);
                var trustedBackend=OperatingSystem.IsWindows()?GmSessionRunBackend.WindowsJob:GmSessionRunBackend.LinuxSupervisor;
                var currentBytes=await GmSessionRunPersistence.ReadForReceiptVerificationAsync(_files.BasePath);
                var current=currentBytes==null?null:GmSessionRunRecordCodec.Decode(currentBytes);
                // Current metadata is a refusal/consistency check paired with this
                // retained original connection, never authority to adopt a run.
                if(!committed || !refreshConfirmed || !HadSession || current?.Disposition!=GmSessionRunDisposition.Running ||
                    current.Identity.Backend!=trustedBackend ||
                    !GmSessionRunValidation.AdmissionRootMatches(current.Identity.RootKey,_files.BasePath,trustedBackend) ||
                    !GmSessionRunValidation.IdentityMatches(current.Identity,reply.MainIdentity!) ||
                    reply.MainIdentity!.GenerationId!=generation || reply.MainIdentity.RunId==_stop.MainIdentity?.RunId ||
                    reply.TerminalIdentity?.RunId!=reply.MainIdentity.RunId)
                    throw new InvalidDataException("Fresh launch receipt is not bound to the installed replacement.");
            }
#if DEBUG
            try { _observation=new(Id,SourceKey,_files.BasePath,ExpectedGeneration,_stop,reply,
                committed,refreshConfirmed,generation); }
            catch { /* Receipt observation cannot change validated completion. */ }
#endif
            return State=reply.State;
        } catch {State=GmLoadMainState.Uncertain;throw;}
    }
    public ValueTask DisposeAsync()
    {
#if DEBUG
        // Consume the observation before close so a failed close can never be retried
        // into a success witness. The original disposal failure still propagates.
        var observation=_observation;_observation=null;
#endif
        _pipe?.Dispose();
        lock(_root) {
            if(State==GmLoadMainState.Uncertain || (_stop!=null && !_finished))_root.Uncertain=true;
            if(ReferenceEquals(_root.Active,this))_root.Active=null;
        }
#if DEBUG
        // Only after successful owned connection disposal AND original root release.
        // Consume once even when the observer fails; no output replay or status adoption.
        if(observation!=null) {
            try { GmLoadSessionObservationWriter.Write(_observationNonce,Console.Error,observation); }
            catch { /* Diagnostics cannot change the completed Load. */ }
        }
#endif
        return ValueTask.CompletedTask;
    }
}
