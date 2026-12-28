using System.Text;
using System.Text.Json;
using BookOfEternityClient.Services;
using BookOfEternityClient.Services.GmRuntime;

namespace BookOfEternityGMBridge;

internal sealed partial class BridgeHost
{
    private Task ServeReviewerExchangeAsync(Stream stream,MainOperationReader reader,BridgeRequest request,CancellationToken peerToken)
    {
        lock(_sync)
        {
            var owner=_mainRun;var link=_reviewerLink;var input=_inputLifetime;var terminal=_pty;
            var begin=request.ReviewerExchange;
            if(begin==null||!ReviewerBridgeWire.IsHex(begin.RequestId,32)||!ReviewerBridgeWire.IsHex(begin.PacketDigest,64)||
                begin.PacketBytes<=0||begin.PacketBytes>ReviewerBridgeWire.RequestBudget||
                owner==null||link==null||input==null||terminal==null||input.Revoked||_terminalUncertain||
                owner.Record?.Disposition!=GmSessionRunDisposition.Running||!owner.RetainsAuthority||
                request.ExpectedMainIdentity==null||!GmSessionRunValidation.IdentityMatches(owner.Identity,request.ExpectedMainIdentity)||
                !GmSessionRunValidation.IdentityMatches(owner.Identity,link.Identity)||
                !GmSessionRunValidation.AdmissionRootMatches(request.RootKey??"",owner.Identity.RootKey,owner.Identity.Backend))
                return RefuseReviewerAsync(stream,begin,link?.Identity.RunId,peerToken);
            // Register before the original Stop can revoke the input and join.
            var task=Task.Run(()=>RunReviewerExchangeAsync(stream,reader,begin,owner,link,input,terminal,peerToken));
            input.PromptTasks.Add(task);
            return task;
        }
    }

    private static async Task RefuseReviewerAsync(Stream stream,ReviewerBridgeBegin? begin,string? run,CancellationToken token)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        await MainOperationReader.WriteAsync(stream,new ReviewerBridgeReply("refused",begin?.RequestId??"",begin?.PacketDigest??"",run??""),timeout.Token);
    }

    private async Task RunReviewerExchangeAsync(Stream stream,MainOperationReader reader,ReviewerBridgeBegin begin,
        GmSessionRunCoordinator owner,ReviewerLinkLaunch link,InputLifetime input,IOwnedTerminalSession terminal,CancellationToken peerToken)
    {
        using var lifetime=CancellationTokenSource.CreateLinkedTokenSource(peerToken,input.Token,_cts.Token);
        var token=lifetime.Token;
        var replyStarted=false;var peerAbandoned=0;
        void RequireOriginal()
        {
            token.ThrowIfCancellationRequested();
            lock(_sync)
            {
                if(_inputClosed||_terminalUncertain||input.Revoked||owner.AdmissionClosed||owner.IsUncertain||
                    !owner.RetainsAuthority||owner.HasMetadataDebt||owner.Record?.Disposition!=GmSessionRunDisposition.Running||
                    !ReferenceEquals(_mainRun,owner)||!ReferenceEquals(_reviewerLink,link)||
                    !ReferenceEquals(_inputLifetime,input)||!ReferenceEquals(_pty,terminal)||
                    terminal.RootExited.IsCompleted||terminal.AuthorityLost.IsCompleted)
                    throw new InvalidDataException("Original reviewer owner is no longer live.");
            }
        }
        try
        {
            await owner.RunOperationAsync(async()=>
            {
                RequireOriginal();
                if(!link.IsReady(token))throw new InvalidDataException("Original reviewer capability unavailable.");
                using(var transfer=CancellationTokenSource.CreateLinkedTokenSource(token))
                {
                    transfer.CancelAfter(TimeSpan.FromMinutes(2));
                    await MainOperationReader.WriteAsync(stream,new ReviewerBridgeReply("grant",begin.RequestId,begin.PacketDigest,link.Identity.RunId),transfer.Token);
                    var packet=await reader.ReadPayloadAsync(begin.PacketBytes,ReviewerBridgeWire.RequestBudget,transfer.Token);
                    var text=new UTF8Encoding(false,true).GetString(packet);
                    bool paged;
                    using(var parsed=JsonDocument.Parse(packet))
                        paged=ReviewerHistoryWire.ReadDescriptors(parsed.RootElement).Count!=0;
                    var request=new MortalAuditRelayRequest(begin.RequestId,begin.PacketDigest,text,MortalTurnAuditRelayTransport.InstructionsFor(paged));
                    // The original reader must complete the compact body and
                    // any exact streamed sources before observing EOF. A
                    // disconnect is role cancellation, never a replay.
                    using var observe=CancellationTokenSource.CreateLinkedTokenSource(token);
                    using var exchange=CancellationTokenSource.CreateLinkedTokenSource(token);
                    Task watch=Task.CompletedTask;
                    try
                    {
                        var raw=await link.ExchangeAsync(request,RequireOriginal,exchange.Token,
                            (history,destination,readToken)=>reader.CopyPayloadAsync(history.SourceBytes,destination,readToken),
                            ()=>watch=WatchPeerAsync());
                        RequireOriginal();exchange.Token.ThrowIfCancellationRequested();
                        using var replyBudget=CancellationTokenSource.CreateLinkedTokenSource(exchange.Token);
                        replyBudget.CancelAfter(TimeSpan.FromSeconds(30));
                        replyStarted=true;
                        await MainOperationReader.WriteAsync(stream,new ReviewerBridgeReply("reply",begin.RequestId,begin.PacketDigest,
                            link.Identity.RunId,raw.Length,ReviewerBridgeWire.Sha(raw),paged),replyBudget.Token);
                        await stream.WriteAsync(raw,replyBudget.Token);await stream.FlushAsync(replyBudget.Token);
                    }
                    finally
                    {
                        observe.Cancel();await watch;
                    }
                    async Task WatchPeerAsync()
                    {
                        try { _=await reader.ReadAsync<JsonElement?>(observe.Token); }
                        catch(OperationCanceledException) when(observe.IsCancellationRequested){return;}
                        catch(Exception){/* Any unexpected frame/read failure closes this role exchange. */}
                        Interlocked.Exchange(ref peerAbandoned,1);exchange.Cancel();
                    }
                }
                return true;
            });
        }
        catch(Exception failure) when(failure is IOException or InvalidDataException or OperationCanceledException or UnauthorizedAccessException or JsonException or DecoderFallbackException)
        {
            // An original peer may have already closed. A bounded refusal is
            // informational only; it can never be a second verdict.
            if(!replyStarted && Volatile.Read(ref peerAbandoned)==0 && !token.IsCancellationRequested)
                try { await RefuseReviewerAsync(stream,begin,link.Identity.RunId,token); } catch { }
        }
    }
}
