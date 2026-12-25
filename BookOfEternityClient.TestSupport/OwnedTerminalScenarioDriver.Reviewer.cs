using System.Diagnostics;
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
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(35));var token=deadline.Token;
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
            Require(Directory.GetDirectories(queue,"review-*").Length==(replyLoss?3:2),"Reviewer exchange was replayed.");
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
