using System.Diagnostics;
using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services;
using BookOfEternityClient.Services.GmRuntime;
using Microsoft.Extensions.Logging.Abstractions;

namespace BookOfEternityClient.Tests;

internal static partial class OwnedTerminalScenarioDriver
{
    // Shipped bridge, real production NativeLineage/FIFO terminal, maintained
    // relay and separate verdict-only worker. No real model or game mutation.
    private static async Task RunDetachedReviewerAsync(string folder,Func<object,Task<JsonElement>> rpc,Dictionary<string,object?> result,bool replyLoss)
    {
        void Require(bool condition,string message){if(!condition)throw new InvalidOperationException(message);}
        var files=new FileSystemManager(Path.Combine(folder,"root"),NullLogger<FileSystemManager>.Instance);
        var queue=Path.Combine(folder,"queue");var tools=Path.Combine(folder,"ship/gm-relay");
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(65));var token=deadline.Token;
        var record=GmSessionRunRecordCodec.Decode(await GmSessionRunPersistence.ReadBeforeSendAsync(files.BasePath,token)
            ??throw new InvalidDataException("Original Main missing."));
        using var channel=new MortalAuditBridgeChannel(files);
        MortalAuditRelayRequest NewRequest(int attempt)
        {
            var packet=new MortalTurnAuditPacket("controlled-mortal",record.Identity.GenerationId,"game-request",42,attempt,
                new MortalTurnAuditDocument[]{new("original","original","location","{\"roadOpen\":false}"),
                    new("candidate","candidate","location","{\"roadOpen\":false}"),
                    new("narrative","narrative","story","Гильдия только планирует дорогу.")});
            return new(Guid.NewGuid().ToString("N"),packet.Digest,packet.InputJson,MortalTurnAuditRelayTransport.Instructions);
        }
        MortalAuditRelayRequest NewPagedRequest(int attempt)
        {
            var rows=Enumerable.Range(0,4).Select(i=>new {turn=i+39,sessionId="controlled-mortal",
                requestId="history-request-"+i,note=new string('я',11500)}).ToArray();
            var bytes=JsonSerializer.SerializeToUtf8Bytes(new {schemaVersion=2,entries=rows},
                new JsonSerializerOptions {Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping});
            var sources=new[] {"original.history","readback.history"}.Select(section=>
                new ReviewerHistorySource(new(section,ReviewerBridgeWire.Sha(bytes),bytes.LongLength,rows.Length,3),
                    bytes.ToImmutableArray())).ToArray();
            var packet=JsonSerializer.SerializeToUtf8Bytes(new {schemaVersion=2,session="controlled-mortal",
                generation=record.Identity.GenerationId,request="game-request",turn=42,attempt,
                documents=Array.Empty<object>(),historySources=sources.Select(x=>x.Descriptor.ToWire())});
            return new(Guid.NewGuid().ToString("N"),ReviewerBridgeWire.Sha(packet),
                Encoding.UTF8.GetString(packet),MortalTurnAuditRelayTransport.PagedInstructions){HistorySources=sources};
        }
        async Task AwaitFile(string path)
        {while(!File.Exists(path))await Task.Delay(100,token);}
        async Task<(int Exit,string Output)> Worker(params string[] args)
        {
            var start=new ProcessStartInfo("/usr/bin/python3"){UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true};
            foreach(var a in new[]{Path.Combine(tools,"relay_worker.py")}.Concat(args))start.ArgumentList.Add(a);
            using var process=Process.Start(start)!;var stdout=process.StandardOutput.ReadToEndAsync();var stderr=process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync(token);var text=await stdout;var error=await stderr;
            await File.AppendAllTextAsync(Path.Combine(folder,"review-worker.log"),text+error,CancellationToken.None);
            return(process.ExitCode,text);
        }
        try
        {
            if(replyLoss)
            {
                var interrupted=NewRequest(1);var bytes=Encoding.UTF8.GetBytes(interrupted.PacketJson);
                var status=await files.ReadDiagnosticStatusAsync("game_state/control/gm_bridge_status.json",token)
                    ??throw new InvalidDataException("Original FIFO status missing.");
                var endpoint=BridgeTransportConnector.DecodeStatus(status);
                Require(endpoint.Kind=="linux-fifo-v1","Expected actual Linux FIFO.");
                async Task<(Stream Peer,MainOperationReader Reader)> Begin(MortalAuditRelayRequest request,int length)
                {
                    var peer=await BridgeTransportConnector.ConnectAsync(endpoint,token);
                    try {
                        var reader=new MainOperationReader(peer);
                        await MainOperationReader.WriteAsync(peer,new {command="reviewerExchange",rootKey=files.BasePath,
                            expectedMainIdentity=record.Identity,reviewerExchange=new ReviewerBridgeBegin(request.RequestId,request.PacketDigest,length)},token);
                        var grant=await reader.ReadAsync<ReviewerBridgeReply>(token);
                        Require(grant==new ReviewerBridgeReply("grant",request.RequestId,request.PacketDigest,record.Identity.RunId),"Original role grant absent.");
                        return(peer,reader);
                    }catch{await peer.DisposeAsync();throw;}
                }

                // First cut: a peer disappears halfway through declared input.
                // No review role request may be admitted from incomplete bytes.
                var truncated=await Begin(interrupted,bytes.Length);
                await truncated.Peer.WriteAsync(bytes.AsMemory(0,bytes.Length/2),token);
                await truncated.Peer.DisposeAsync();
                Require(!Directory.Exists(Path.Combine(queue,"review-"+interrupted.RequestId)),"Truncated input produced a review request.");
                // Compact v2 packet complete, but its first streamed source
                // is only partially sent. The original role header must
                // still be absent when the actual FIFO peer disappears.
                var cutHistory=NewPagedRequest(5);
                var compact=Encoding.UTF8.GetBytes(cutHistory.PacketJson);
                var partial=await Begin(cutHistory,compact.Length);
                await partial.Peer.WriteAsync(compact,token);
                var firstSource=cutHistory.HistorySources[0].Bytes.AsMemory();
                await partial.Peer.WriteAsync(firstSource[..(firstSource.Length/2)],token);
                await partial.Peer.DisposeAsync();
                Require(!Directory.Exists(Path.Combine(queue,"review-"+cutHistory.RequestId)),
                    "Incomplete streamed history produced a review request.");
                result["TruncatedHistoryNotAdmitted"]=true;


                // Second cut: the reviewer has completed a genuinely large
                // reply. Read the header (and at most one reader buffer); leave
                // the multi-megabyte raw FIFO body undrained and disconnect.
                var lost=NewRequest(2);var lostDir=Path.Combine(queue,"review-"+lost.RequestId);
                var live=await Begin(lost,Encoding.UTF8.GetByteCount(lost.PacketJson));
                try
                {
                    await live.Peer.WriteAsync(Encoding.UTF8.GetBytes(lost.PacketJson),token);
                    await AwaitFile(Path.Combine(lostDir,"review-request.json"));
                    // Multi-megabyte raw ASCII payload, larger than a normal FIFO buffer.
                    var big=Encoding.UTF8.GetBytes("{\"raw\":\""+new string('X',2*1024*1024)+"\"}");
                    var answerPath=Path.Combine(folder,"review-large-answer.json");File.WriteAllBytes(answerPath,big);
                    Require((await Worker("review-answer",lostDir,answerPath,"--adapter","independent-large")).Exit==0,"Large verdict failed.");
                    var header=await live.Reader.ReadAsync<ReviewerBridgeReply>(token);
                    Require(header?.State=="reply"&&header.RequestId==lost.RequestId&&header.VerdictBytes==big.Length&&header.VerdictSHA256==ReviewerBridgeWire.Sha(big),"Large reply header not observed.");
                    // No raw-body reads. The FIFO cannot drain this full reply
                    // while the peer is idle; actual peer disposal must unblock.
                    await Task.Delay(1000,token);
                    Require(File.Exists(Path.Combine(lostDir,"review-received.json")),"Original verdict never consumed.");
                }
                finally {await live.Peer.DisposeAsync();}
                using var duplicate=CancellationTokenSource.CreateLinkedTokenSource(token);
                duplicate.CancelAfter(TimeSpan.FromSeconds(5));
                var repeated=await channel.ExchangeAsync(lost,duplicate.Token);
                Require(repeated==null,"Lost original verdict was replayed.");
                Require(Directory.GetDirectories(queue,"review-*").Length==1,"Lost/truncated peer created another role request.");
                result["TruncatedInputNotAdmitted"]=true;result["ReplyBodyPeerLossNotReplayed"]=true;
            }
            var request=NewRequest(replyLoss?3:1);var pending=channel.ExchangeAsync(request,token);
            var dir=Path.Combine(queue,"review-"+request.RequestId);
            await AwaitFile(Path.Combine(dir,"review-request.json"));
            var inspected=await Worker("review-inspect",dir);
            using(var received=JsonDocument.Parse(inspected.Output))
            {
                Require(inspected.Exit==0&&received.RootElement.GetProperty("Packet").GetString()==request.PacketJson,"Separate worker did not receive exact packet.");
                Require(received.RootElement.GetProperty("Request").GetProperty("Role").GetString()=="reviewer","Incorrect role.");
                Require(!received.RootElement.TryGetProperty("GameRequest",out _),"Reviewer received GM command capability.");
            }
            var verdict=Encoding.UTF8.GetBytes("{\"raw\":\"Проверено\"}");var answer=Path.Combine(folder,"review-answer.json");File.WriteAllBytes(answer,verdict);
            Require((await Worker("review-answer",dir,answer,"--adapter","independent-fixture")).Exit==0,"Role answer publication failed.");
            var reply=await pending;
            Require(reply!=null&&reply.RequestId==request.RequestId&&reply.PacketDigest==request.PacketDigest,"Original bridge reply not bound.");
            using(var body=reply!.Body)using(var output=new MemoryStream())
            {await body.CopyToAsync(output,token);Require(output.ToArray().SequenceEqual(verdict),"Raw verdict bytes changed.");}
            Require(File.Exists(Path.Combine(dir,"review-received.json")),"Relay did not consume exactly once.");

            var next=NewRequest(replyLoss?4:2);var nextDir=Path.Combine(queue,"review-"+next.RequestId);
            using(var cancel=CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                var cancelled=channel.ExchangeAsync(next,cancel.Token);
                await AwaitFile(Path.Combine(nextDir,"review-request.json"));
                cancel.Cancel();bool cancellationObserved=false;
                try {var late=await cancelled;late?.Body.Dispose();}
                catch(OperationCanceledException){cancellationObserved=true;}
                Require(cancellationObserved,"Peer cancellation unexpectedly returned a verdict.");
            }
            await AwaitFile(Path.Combine(nextDir,"review-cancelled.json"));
            Require((await Worker("review-answer",nextDir,answer,"--adapter","late-fixture")).Exit!=0,"Late answer entered a cancelled role.");
            Require(!File.Exists(Path.Combine(nextDir,"review-received.json")),"Cancelled role acquired a received receipt.");
            if(!replyLoss)
            {
                // Use the same actual retained owner, separate v2 role,
                // actual production channel and worker commands.
                var paged=NewPagedRequest(3);
                var pagedDir=Path.Combine(queue,"review-"+paged.RequestId);
                var streamed=channel.ExchangeAsync(paged,token);
                await AwaitFile(Path.Combine(pagedDir,"review-request.json"));
                var viewed=await Worker("review-inspect",pagedDir);
                using(var compact=JsonDocument.Parse(viewed.Output))
                    Require(viewed.Exit==0&&compact.RootElement.GetProperty("Packet").GetString()==paged.PacketJson
                        &&paged.PacketJson.Length<4096,"Paged model packet was not compact or exact.");
                var commandPath=Path.Combine(folder,"review-page-command.json");
                async Task<JsonElement> Page(string section,object body)
                {
                    await File.WriteAllTextAsync(commandPath,JsonSerializer.Serialize(body),token);
                    var read=await Worker("review-page",pagedDir,section,commandPath);
                    Require(read.Exit==0,"Actual reviewer page worker failed.");
                    using var envelope=JsonDocument.Parse(read.Output);
                    Require(envelope.RootElement.GetProperty("Status").GetString()=="ok","Actual reviewer page refused.");
                    var text=envelope.RootElement.GetProperty("Page").GetString()!;
                    Require(ReviewerBridgeWire.Sha(Encoding.UTF8.GetBytes(text))==envelope.RootElement.GetProperty("PageSHA256").GetString(),
                        "Page digest differs.");
                    using var page=JsonDocument.Parse(text);return page.RootElement.Clone();
                }
                var first=await Page("original.history",new {command="open",section="original.history",ordinal=2});
                Require(first.GetProperty("firstOrdinal").GetInt32()==2&&first.GetProperty("records").GetArrayLength()==1,
                    "Late page did not preserve exact ordinal.");
                var nextCursor=first.GetProperty("next").GetString();
                Require(!string.IsNullOrEmpty(nextCursor),"Actual page continuation missing.");
                var second=await Page("original.history",new {command="next",cursor=nextCursor});
                Require(second.GetProperty("firstOrdinal").GetInt32()==3,"Next page did not return required original history.");
                var candidate=await Page("readback.history",new {command="open",section="readback.history",ordinal=3});
                Require(candidate.GetProperty("firstOrdinal").GetInt32()==3&&
                    candidate.GetProperty("records")[0].GetProperty("requestId").GetString()=="history-request-3",
                    "Required readback record differs.");
                Require((await Worker("review-answer",pagedDir,answer,"--adapter","independent-paged-fixture")).Exit==0,
                    "Actual paged role answer failed.");
                var returned=await streamed;
                Require(returned!=null&&returned.RequestId==paged.RequestId&&returned.PacketDigest==paged.PacketDigest&&returned.HistoryCoverage,
                    "Original paged role reply not bound.");
                using(var body=returned!.Body)using(var resultBytes=new MemoryStream())
                {await body.CopyToAsync(resultBytes,token);Require(resultBytes.ToArray().SequenceEqual(verdict),"Paged raw verdict differs.");}
                Require(File.Exists(Path.Combine(pagedDir,"review-received.json")),"Paged role did not consume once.");
                result["StreamedOriginalReviewerPages"]=true;
            }
            Require(Directory.GetDirectories(queue,"review-*").Length==3,"Reviewer exchange was replayed.");
            Require(Directory.GetDirectories(queue,"request-*").Length==0,"Reviewer submitted a GM command.");
            Require(!File.Exists(files.ResolvePath("ready/turn_complete.json"))&&!File.Exists(files.ResolvePath("output/response.json")),"Review mutated gameplay.");
            result["ExactReviewerReply"]=true;result["OriginalPeerCancelled"]=true;result["NoGmMutation"]=true;
        }
        finally
        {
            Require((await Worker("close",queue)).Exit==0,"Role queue could not close.");
            await AwaitFile(Path.Combine(queue,"closed.json"));
        }
        var stopped=await rpc(new {command="shutdown",rootKey=record.Identity.RootKey,expectedMainIdentity=record.Identity});
        Require(stopped.GetProperty("ok").GetBoolean(),"Original terminal stop refused.");
        var after=GmSessionRunRecordCodec.Decode(await GmSessionRunPersistence.ReadBeforeSendAsync(files.BasePath,token)
            ??throw new InvalidDataException("Original stop record missing."));
        Require(after.Identity==record.Identity&&after.Disposition==GmSessionRunDisposition.Stopped,"Original owner not retired.");
        result["ScopedStopViaPipe"]=true;
    }
}
