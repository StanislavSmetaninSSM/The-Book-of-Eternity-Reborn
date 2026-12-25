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
    private static async Task RunDetachedReviewerAsync(string folder,Func<object,Task<JsonElement>> rpc,Dictionary<string,object?> result)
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
            var request=NewRequest(1);var pending=channel.ExchangeAsync(request,token);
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

            var next=NewRequest(2);var nextDir=Path.Combine(queue,"review-"+next.RequestId);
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
            Require(Directory.GetDirectories(queue,"review-*").Length==2,"Reviewer exchange was replayed.");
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
