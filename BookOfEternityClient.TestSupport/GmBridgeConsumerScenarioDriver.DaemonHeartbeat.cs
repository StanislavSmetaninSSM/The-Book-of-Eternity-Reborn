using System.Diagnostics;
using System.Text.Json;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services.GmRuntime;
using Microsoft.Extensions.Logging.Abstractions;

namespace BookOfEternityClient.Tests;

internal static partial class GmBridgeConsumerScenarioDriver
{
    // Actual guarded heartbeat, not the separate ordinary idle observer. The
    // same-root hook owns no claim and holds only the real fixture Main file.
    private static async Task<bool> VerifyDaemonHeartbeatActiveRecordAsync(
        FileSystemManager files,GmSessionRunRecord original,Dictionary<string,object?> evidence,CancellationToken token)
    {
        var statusPath=files.ResolvePath(FileSystemManager.DaemonStatusRelativePath);
        var recordPath=Path.Combine(files.BasePath,".boe_runtime","gm-runs","main.json");
        var beforeMain=GmSessionRunPersistence.Read(files.BasePath)!;
        using var guard=LinuxDaemonInstanceGuard.Acquire(files.BasePath,null);
        string Status(int count)=>JsonSerializer.Serialize(new {
            status="running",pid=Environment.ProcessId,sessionPath=guard.SessionPath,
            startedAtUtc="2026-12-23T00:00:00Z",heartbeatAtUtc=DateTimeOffset.UtcNow.ToString("o"),
            turnTimeoutSeconds=600,turnCount=count,errorCount=0,
            daemonGuardVersion=1,daemonGuardOwnerId=guard.OwnerId,terminalSettled=false});
        var baseline=Status(0);
        var until=DateTime.UtcNow.AddSeconds(7);
        while(!guard.TryRefreshRunningStatus(baseline,original.Identity.GenerationId))
        {
            token.ThrowIfCancellationRequested();
            if(DateTime.UtcNow>=until)throw new IOException("Fixture baseline heartbeat never admitted.");
            await Task.Delay(30,token);
        }
        var beforeStatus=File.ReadAllBytes(statusPath);
        if(!beforeStatus.AsSpan().SequenceEqual(System.Text.Encoding.UTF8.GetBytes(baseline+Environment.NewLine)))
            throw new IOException("Baseline actual heartbeat status not exact.");
        var entered=0;var released=0;var held=false;
        long started=0; Task? release=null;
        var observed=new FileSystemManager(files.BasePath,NullLogger<FileSystemManager>.Instance,
            PhysicalLoadTransactionOperations.Instance,new FileSystemManagerHooks{
                AfterCanonicalWriteLockOpenedAsync=()=>{
                    if(Interlocked.Exchange(ref entered,1)!=0)return Task.CompletedTask;
                    var holder=new FileStream(recordPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
                    try
                    {
                        try{using var other=new FileStream(recordPath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);}
                        catch(IOException failure) when(FileSystemManager.IsSupportedConstructorSharingFailure(failure)){held=true;}
                        if(!held)throw new IOException("Exact Main record is not physically held.");
                        started=Stopwatch.GetTimestamp();
                        using(ExecutionContext.SuppressFlow())
                            release=Task.Run(async()=>{
                                try{await Task.Delay(TimeSpan.FromSeconds(3));}
                                finally{Interlocked.Exchange(ref released,1);holder.Dispose();}
                            });
                    }
                    catch{holder.Dispose();throw;}
                    return Task.CompletedTask;
                }
            });
        var next=Status(1);bool? refreshed=null;bool waited=false;Exception? failure=null;
        until=DateTime.UtcNow.AddSeconds(7);
        try
        {
            do
            {
                refreshed=guard.TryRefreshRunningStatus(next,original.Identity.GenerationId,observed);
                if(Volatile.Read(ref entered)!=0)
                {
                    waited=Volatile.Read(ref released)==1&&Stopwatch.GetElapsedTime(started)>=TimeSpan.FromSeconds(2.8);
                    break;
                }
                if(refreshed==true)throw new IOException("Heartbeat published without reaching exact target boundary.");
                token.ThrowIfCancellationRequested();
                await Task.Delay(30,token);
            }while(DateTime.UtcNow<until);
        }
        catch(Exception error){failure=error;}
        finally{if(release!=null)await release;}
        guard.Validate();
        var sameMain=beforeMain.AsSpan().SequenceEqual(GmSessionRunPersistence.Read(files.BasePath));
        var currentStatus=File.ReadAllBytes(statusPath);
        var exactNext=currentStatus.AsSpan().SequenceEqual(System.Text.Encoding.UTF8.GetBytes(next+Environment.NewLine));
        evidence["ActualHeartbeatBaselinePublished"]=true;
        evidence["HeartbeatAfterCanonicalOpenReached"]=entered!=0;
        evidence["ExactHeartbeatMainRecordHeld"]=held;
        evidence["OriginalHeartbeatWaitedForRelease"]=waited;
        evidence["OriginalHeartbeatReturned"]=refreshed;
        evidence["OriginalHeartbeatStatusUnchanged"]=currentStatus.AsSpan().SequenceEqual(beforeStatus);
        evidence["OriginalHeartbeatExactNextStatus"]=exactNext;
        evidence["OriginalMainBytesUnchanged"]=sameMain;
        if(failure!=null)evidence["OriginalHeartbeatFailure"]=failure.ToString();
        var matched=entered!=0&&held&&waited&&refreshed==true&&exactNext&&sameMain&&failure==null;
        evidence["OriginalHeartbeatSameOwnerAndExactPublication"]=matched;
        return matched;
    }
}
