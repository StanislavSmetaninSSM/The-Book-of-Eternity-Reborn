using System.Diagnostics;
using System.Text.Json;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services.GmRuntime;
using Microsoft.Extensions.Logging.Abstractions;

namespace BookOfEternityClient.Tests;

internal static partial class GmBridgeConsumerScenarioDriver
{
    // Isolate the actual native FIFO status transport while the original
    // publication reader has opened its canonical descriptor but not received
    // its lease. No GM action, no replay and no fixture timeout change in product.
    private static async Task<bool> VerifyStatusDuringHeldOriginalReadAsync(FileSystemManager files,
        string status, string session, string output, GmSessionRunRecord original,
        Dictionary<string,object?> evidence,CancellationToken token)
    {
        const string relative="input/held-read-status-fixture.json";
        const string expected="{\"fixture\":\"original-public-read\"}";
        await SessionOperationContext.RunParticipatingCurrentSessionAsync(files,async()=>
        {
            await files.WriteFileAtomicAsync(relative,expected);
            return true;
        });
        var before=GmSessionRunPersistence.Read(files.BasePath)??throw new IOException("Main missing.");
        var reached=new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var armed=0;var intercepted=0;var bodyReturned=0;var purposeMatched=false;
        var observer=new FileSystemManager(files.BasePath,NullLogger<FileSystemManager>.Instance,
            PhysicalLoadTransactionOperations.Instance,new FileSystemManagerHooks
            {
                AfterCanonicalWriteLockOpenedAsync=()=>
                {
                    if(Volatile.Read(ref armed)==0 || Interlocked.Exchange(ref intercepted,1)!=0)
                        return Task.CompletedTask;
                    reached.TrySetResult(Stopwatch.GetTimestamp());
                    return release.Task;
                }
            });
        MainOperationClose? close=null;bool closeObserved=false,remote=false;
        Task<string?> originalRead;
        using(ExecutionContext.SuppressFlow())
            originalRead=Task.Run(()=>SessionOperationContext.RunParticipatingCurrentSessionAsync(observer,async()=>
            {
                Volatile.Write(ref armed,1);
                try
                {
                    await using var lease=await observer.AcquireCanonicalWriteLeaseAsync(CanonicalWritePurpose.PublicationReadQuiescence);
                    purposeMatched=lease.Purpose==CanonicalWritePurpose.PublicationReadQuiescence;
                    Volatile.Write(ref armed,0);
                    return await observer.ReadFileAsync(lease,relative);
                }
                finally { Volatile.Write(ref armed,0); Volatile.Write(ref bodyReturned,1); }
            },observeOriginalClose:(settled,confirmed,isRemote)=>
                {close=settled;closeObserved=confirmed;remote=isRemote;},earlyCancellation:token));
        var probes=new List<double>();bool diagnostics=false,physical=false;
        long heldAt=0,releasedAt=0;
        try
        {
            heldAt=await reached.Task.WaitAsync(TimeSpan.FromSeconds(15),token);
            try {using var independent=new FileStream(files.CanonicalWriteLockPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None);}
            catch(IOException error) when(FileSystemManager.IsSupportedConstructorSharingFailure(error)){physical=true;}
            if(!physical||originalRead.IsCompleted||Volatile.Read(ref bodyReturned)!=0)throw new IOException("Original pre-grant hold absent.");
            bool Matches(JsonElement reply)=>reply.GetProperty("ok").GetBoolean() &&
                reply.GetProperty("status").GetProperty("terminalRunId").GetString()==original.Identity.RunId &&
                !originalRead.IsCompleted && Volatile.Read(ref bodyReturned)==0;
            async Task AtAsync(int seconds)
            {
                var remaining=TimeSpan.FromSeconds(seconds)-Stopwatch.GetElapsedTime(heldAt);
                if(remaining>TimeSpan.Zero)await Task.Delay(remaining,token);
            }
            foreach(var at in new[]{0,25,55,70})
            {
                await AtAsync(at);
                var watch=Stopwatch.StartNew();
                var raw=await BridgeTransportConnector.RequestAsync(status,
                    JsonSerializer.Serialize(new{command="status"}),5000,token);
                using var reply=JsonDocument.Parse(raw);
                if(!Matches(reply.RootElement))throw new IOException("Actual status lost held original.");
                probes.Add(watch.Elapsed.TotalSeconds);
                if(at==0)
                {
                    using var launcher=await LauncherAsync("diagnostics",session,output,token);
                    diagnostics=Matches(launcher.RootElement);
                    if(!diagnostics)throw new IOException("Shipped diagnostics lost held original.");
                }
            }
            await AtAsync(75);
        }
        finally
        {
            releasedAt=Stopwatch.GetTimestamp();release.TrySetResult();
            try{await originalRead.WaitAsync(TimeSpan.FromSeconds(15));}
            catch when(token.IsCancellationRequested){}
            evidence["ReadStatusActualPhysicalHold"]=physical;
            evidence["ReadStatusHeldSeconds"]=heldAt==0?0:(releasedAt-heldAt)/(double)Stopwatch.Frequency;
            evidence["ReadStatusFourProbeSeconds"]=probes;
            evidence["ReadStatusShippedDiagnosticsWhileHeld"]=diagnostics;
        }
        var exact=originalRead.IsCompletedSuccessfully&&originalRead.Result==expected&&
            closeObserved&&remote&&close is not null&&close.Identity==original.Identity&&
            close.Outcome==MainOperationOutcome.Completed&&!close.ClosingFailed&&
            before.AsSpan().SequenceEqual(GmSessionRunPersistence.Read(files.BasePath))&&
            File.ReadAllText(files.ResolvePath(relative))==expected;
        evidence["ReadStatusExactOriginalClose"]=exact;
        evidence["ReadStatusReadPurposeMatched"]=purposeMatched;
        return physical&&purposeMatched&&diagnostics&&probes.Count==4&&probes.All(s=>s<5)&&
            (releasedAt-heldAt)/(double)Stopwatch.Frequency>=74.9&&exact;
    }
}
