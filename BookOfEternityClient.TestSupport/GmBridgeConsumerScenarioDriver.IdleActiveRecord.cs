using System.Text.Json;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services.GmRuntime;
using Microsoft.Extensions.Logging.Abstractions;

namespace BookOfEternityClient.Tests;

internal static partial class GmBridgeConsumerScenarioDriver
{
    // Actual native original Main grant and real idle observation. The
    // independent holder begins after the physical canonical lease constructor,
    // before the admitted observation's original record validation.
    private static async Task<bool> VerifyIdleActiveMainRecordAsync(
        FileSystemManager files,GmSessionRunRecord original,string expectedKey,
        Dictionary<string,object?> evidence,CancellationToken token)
    {
        var recordPath=Path.Combine(files.BasePath,".boe_runtime","gm-runs","main.json");
        var pendingPath=files.ResolvePath("input/turn_request.json");
        var before=File.ReadAllBytes(recordPath);
        var pending=File.ReadAllBytes(pendingPath);
        var entered=0;
        var releaseStarted=0;
        var waited=false;
        long holdStarted=0;
        Task? release=null;
        var heldPhysical=false;
        var observed=new FileSystemManager(files.BasePath,NullLogger<FileSystemManager>.Instance,
            PhysicalLoadTransactionOperations.Instance,new FileSystemManagerHooks
            {
                AfterCanonicalWriteLockOpenedAsync=()=>
                {
                    if(Interlocked.Exchange(ref entered,1)!=0)return Task.CompletedTask;
                    var holder=new FileStream(recordPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
                    try
                    {
                        try{using var extra=new FileStream(recordPath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);}
                        catch(IOException failure) when(FileSystemManager.IsSupportedConstructorSharingFailure(failure)){heldPhysical=true;}
                        if(!heldPhysical)throw new IOException("Fixture did not physically deny the exact Main constructor.");
                        holdStarted=System.Diagnostics.Stopwatch.GetTimestamp();
                        using(ExecutionContext.SuppressFlow())
                            release=Task.Run(async()=>{
                                try{await Task.Delay(TimeSpan.FromSeconds(3));}
                                finally{Interlocked.Exchange(ref releaseStarted,1);holder.Dispose();}
                            });
                    }
                    catch{holder.Dispose();throw;}
                    return Task.CompletedTask;
                }
            });
        var waitProgressCount=0;
        async Task<JsonElement> ObserveAsync(FileSystemManager manager)
        {
            using var stream=new MemoryStream();
            if(await GmMainParticipatingControl.RunIdleObservationAsync(manager,stream,
                MainOperationReader.CreatePreAdmissionWaitPulse(stream))!=0)
                throw new IOException("Actual original idle observer did not finish.");
            stream.Position=0;
            using var reader=new StreamReader(stream);
            JsonElement? final=null;
            while(await reader.ReadLineAsync() is { } line)
            {
                using var doc=JsonDocument.Parse(line);
                var row=doc.RootElement;
                if(final!=null)throw new IOException("Unexpected second idle reply.");
                if(row.TryGetProperty("sequence",out var sequence) &&
                    row.GetProperty("state").GetString()=="current-generation-wait" &&
                    sequence.GetInt32()==0 && row.EnumerateObject().Count()==2)
                {
                    waitProgressCount++;continue;
                }
                final=row.Clone();
            }
            return final??throw new IOException("Idle reply missing.");
        }
        JsonElement? deferred=null;
        Exception? actualFailure=null;
        try
        {
            // Optional observations can be legitimately deferred before the
            // exact physical cut. Retry only a read-only confirmed deferral.
            var until=DateTime.UtcNow.AddSeconds(7);
            do
            {
                var reply=await ObserveAsync(observed);
                if(Volatile.Read(ref entered)!=0)
                {
                    waited=Volatile.Read(ref releaseStarted)==1 &&
                        System.Diagnostics.Stopwatch.GetElapsedTime(holdStarted)>=TimeSpan.FromSeconds(2);
                    deferred=reply;break;
                }
                if(reply.GetProperty("state").GetString()!="idle-deferred" &&
                   reply.GetProperty("state").GetString()!="idle-deferred-before-admission")
                    throw new IOException("Idle observation skipped the intended physical cut.");
                await Task.Delay(30,token);
            } while(DateTime.UtcNow<until);
        }
        catch(Exception failure){actualFailure=failure;}
        finally {if(release!=null)await release;}
        evidence["IdleAfterCanonicalOpenReached"]=entered!=0;
        evidence["ExactMainReadPhysicallyContended"]=heldPhysical;
        evidence["IdleObservedOnlyAfterHolderRelease"]=waited;
        evidence["OriginalIdlePostActiveWaitProgressCount"]=waitProgressCount;
        evidence["OriginalRecordAndPendingBytesPreserved"]=before.AsSpan().SequenceEqual(File.ReadAllBytes(recordPath)) &&
            pending.AsSpan().SequenceEqual(File.ReadAllBytes(pendingPath));
        if(actualFailure!=null){evidence["IdleOriginalFailure"]=actualFailure.ToString();return false;}
        if(deferred==null)return false;
        evidence["WaitedOriginalReply"]=deferred.Value;
        var d=deferred.Value;
        var close=JsonSerializer.Deserialize<MainOperationClose>(d.GetProperty("terminalClose"),MainOperationReader.Json);
        if(d.GetProperty("state").GetString()!="idle-observed" || !waited || waitProgressCount<1 ||
           !d.GetProperty("ok").GetBoolean() || !d.GetProperty("closeObserved").GetBoolean() ||
           d.GetProperty("localScopeCompleted").GetBoolean() || close==null || close.Identity!=original.Identity ||
           close.Outcome!=MainOperationOutcome.Completed || close.ClosingFailed || !heldPhysical ||
           !d.GetProperty("observation").GetProperty("hasPending").GetBoolean() ||
           d.GetProperty("observation").GetProperty("turnKey").GetString()!=expectedKey ||
           d.GetProperty("observation").GetProperty("generation").GetString()!=original.Identity.GenerationId ||
           !before.AsSpan().SequenceEqual(File.ReadAllBytes(recordPath)) ||
           !pending.AsSpan().SequenceEqual(File.ReadAllBytes(pendingPath))) return false;
        JsonElement fresh;
        var freshDeadline=DateTime.UtcNow.AddSeconds(7);
        while(true)
        {
            fresh=await ObserveAsync(files);
            var state=fresh.GetProperty("state").GetString();
            if(state=="idle-observed")break;
            if(state!="idle-deferred" && state!="idle-deferred-before-admission")return false;
            if(state=="idle-deferred")
            {
                var cancelled=JsonSerializer.Deserialize<MainOperationClose>(fresh.GetProperty("terminalClose"),MainOperationReader.Json);
                if(!fresh.GetProperty("closeObserved").GetBoolean() || cancelled==null ||
                   cancelled.Identity!=original.Identity || cancelled.Outcome!=MainOperationOutcome.Cancelled ||
                   cancelled.ClosingFailed)return false;
            }
            if(DateTime.UtcNow>=freshDeadline)return false;
            await Task.Delay(30,token);
        }
        var freshClose=JsonSerializer.Deserialize<MainOperationClose>(fresh.GetProperty("terminalClose"),MainOperationReader.Json);
        var data=fresh.GetProperty("observation");
        var matched=fresh.GetProperty("state").GetString()=="idle-observed" && fresh.GetProperty("closeObserved").GetBoolean() &&
            freshClose!=null && freshClose.Identity==original.Identity && freshClose.PinId!=close.PinId &&
            freshClose.Outcome==MainOperationOutcome.Completed && !freshClose.ClosingFailed &&
            data.GetProperty("generation").GetString()==original.Identity.GenerationId &&
            data.GetProperty("hasPending").GetBoolean() && data.GetProperty("turnKey").GetString()==expectedKey &&
            before.AsSpan().SequenceEqual(File.ReadAllBytes(recordPath)) && pending.AsSpan().SequenceEqual(File.ReadAllBytes(pendingPath));
        evidence["FreshOriginalObservationReply"]=fresh;
        evidence["IdleOriginalWaitAndFreshObservation"]=matched;
        return matched;
    }
}
