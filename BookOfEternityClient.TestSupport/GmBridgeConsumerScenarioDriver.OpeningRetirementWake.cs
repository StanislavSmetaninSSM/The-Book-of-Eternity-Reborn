using System.Diagnostics;
using System.Collections.Concurrent;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services.GmRuntime;
using Microsoft.Extensions.Logging.Abstractions;

namespace BookOfEternityClient.Tests;

internal static partial class GmBridgeConsumerScenarioDriver
{
    private static async Task<bool> VerifyBoundOpeningRetirementWakeAsync(
        FileSystemManager files,GmSessionRunRecord original,
        Dictionary<string,object?> evidence,CancellationToken token,bool disableNotification=false)
    {
        var before=GmSessionRunPersistence.Read(files.BasePath)??throw new IOException("Original Main missing.");
        var firstWait=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstRelease=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var fourthWait=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstRetired=new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
        var nextGate=new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
        var order=new ConcurrentQueue<string>();
        var actualEarlierWaits=0;
        var first=new FileSystemManager(files.BasePath,NullLogger<FileSystemManager>.Instance,
            PhysicalLoadTransactionOperations.Instance,new FileSystemManagerHooks
            {
                // CanonicalOpeningGate has already disposed its physical
                // gate and retired the ticket before this exact hook.
                AfterCanonicalWriteLockOpenedAsync=()=>
                {firstRetired.TrySetResult(Stopwatch.GetTimestamp());return Task.CompletedTask;}
            });
        var next=new FileSystemManager(files.BasePath,NullLogger<FileSystemManager>.Instance,
            PhysicalLoadTransactionOperations.Instance,new FileSystemManagerHooks
            {
                DisableCanonicalOpeningRetirementNotification=disableNotification,
                CanonicalOpeningEarlierTicketWaitAsync=()=>
                {
                    if(Interlocked.Increment(ref actualEarlierWaits)==4)fourthWait.TrySetResult();
                    return Task.CompletedTask;
                },
                // Opening gate is owned. The canonical descriptor may
                // legitimately still be occupied by the prior original.
                BeforeCanonicalWriteLockOpenAsync=()=>
                {nextGate.TrySetResult(Stopwatch.GetTimestamp());return Task.CompletedTask;}
            });
        MainOperationClose? firstClose=null,nextClose=null;
        bool firstObserved=false,nextObserved=false,firstRemote=false,nextRemote=false;
        Task<bool>? firstTask=null,nextTask=null;
        Process? holder=null;
        try
        {
            var start=new ProcessStartInfo("python3")
            {UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
            foreach(var arg in new[]{"-c",
                "import fcntl,sys; f=open(sys.argv[1],'r+b'); fcntl.flock(f,fcntl.LOCK_EX); print('held',flush=True); sys.stdin.readline(); f.close()",
                files.CanonicalOpeningLockPath})
                start.ArgumentList.Add(arg);
            holder=Process.Start(start)??throw new IOException("Independent opening gate holder not started.");
            var errors=holder.StandardError.ReadToEndAsync();
            if(await holder.StandardOutput.ReadLineAsync(token)!="held")throw new IOException("Independent opening gate not held.");
            using(ExecutionContext.SuppressFlow())
                firstTask=Task.Run(()=>SessionOperationContext.RunParticipatingCurrentSessionAsync(first,
                    ()=>Task.FromResult(true),
                    observeOriginalClose:(close,observed,remote)=>{firstClose=close;firstObserved=observed;firstRemote=remote;},
                    beforeCurrentGeneration:lease=>
                    {
                        if(!lease.IsActive || !ReferenceEquals(lease.Owner,first))throw new IOException("First actual lease missing.");
                        order.Enqueue("first");return Task.CompletedTask;
                    },
                    earlyCancellation:token,onCurrentGenerationWait:()=>
                    {firstWait.TrySetResult();return firstRelease.Task;}));
            await firstWait.Task.WaitAsync(TimeSpan.FromSeconds(7),token);
            using(ExecutionContext.SuppressFlow())
                nextTask=Task.Run(()=>SessionOperationContext.RunParticipatingCurrentSessionAsync(next,
                    ()=>Task.FromResult(true),
                    observeOriginalClose:(close,observed,remote)=>{nextClose=close;nextObserved=observed;nextRemote=remote;},
                    beforeCurrentGeneration:lease=>
                    {
                        if(!lease.IsActive || !ReferenceEquals(lease.Owner,next))throw new IOException("Next actual lease missing.");
                        order.Enqueue("next");return Task.CompletedTask;
                    },
                    earlyCancellation:token,onCurrentGenerationWait:()=>Task.CompletedTask));
            await holder.StandardInput.WriteLineAsync("release");
            await holder.WaitForExitAsync(token);
            if(holder.ExitCode!=0)throw new IOException(await errors);
            // Four actual earlier-ticket refusals => next scheduled delay 8s.
            // KeepAlive heartbeats do not increment this test-only counter.
            await fourthWait.Task.WaitAsync(TimeSpan.FromSeconds(15),token);
            if(firstTask.IsCompleted || nextTask.IsCompleted || nextGate.Task.IsCompleted)
                throw new IOException("A later participant overtook the retained original.");
            var parent=Path.GetDirectoryName(files.CanonicalOpeningLockPath)!;
            var tickets=Directory.GetFiles(parent,"canonical-opening-wait-*.ready");
            if(tickets.Length!=2)throw new IOException("The two actual tickets were not simultaneously visible.");
            evidence["BothTicketsVisible"]=true;
            // An unrelated directory event while the exact earlier marker
            // remains live must not trigger a new scheduling attempt.
            var unrelated=Path.Combine(parent,"unrelated-notification-"+Guid.NewGuid().ToString("N"));
            File.WriteAllText(unrelated,"");File.Delete(unrelated);
            await Task.Delay(TimeSpan.FromMilliseconds(500),token);
            var ignoredUnrelated=Volatile.Read(ref actualEarlierWaits)==4 && !nextGate.Task.IsCompleted;
            evidence["UnrelatedDeletionDidNotWake"]=ignoredUnrelated;
            evidence["NotificationDisabled"]=disableNotification;
            firstRelease.TrySetResult();
            var t0=await firstRetired.Task.WaitAsync(token);
            var t1=await nextGate.Task.WaitAsync(token);
            var gap=(t1-t0)/(double)Stopwatch.Frequency;
            await Task.WhenAll(firstTask,nextTask).WaitAsync(token);
            bool Closed(MainOperationClose? close,bool observed,bool remote)=>
                close!=null && close.Identity==original.Identity && close.Outcome==MainOperationOutcome.Completed &&
                !close.ClosingFailed && observed && remote;
            var closes=Closed(firstClose,firstObserved,firstRemote)&&Closed(nextClose,nextObserved,nextRemote);
            var clean=!Directory.EnumerateFiles(parent,"canonical-opening-wait-*").Any();
            var same=before.AsSpan().SequenceEqual(GmSessionRunPersistence.Read(files.BasePath));
            evidence["ActualEarlierWaits"]=actualEarlierWaits;
            evidence["RetirementToNextGateSeconds"]=gap;
            evidence["PhysicalOrder"]=order.ToArray();
            evidence["ExactOriginalCloses"]=closes;
            evidence["OriginalMainUnchanged"]=same;
            evidence["NoLiveTicketAfterClose"]=clean;
            return (disableNotification ? gap>=3 && gap<12 : gap<3) && ignoredUnrelated && closes && clean && same && firstTask.Result && nextTask.Result && order.SequenceEqual(new[]{"first","next"});
        }
        finally
        {
            firstRelease.TrySetResult();
            if(holder!=null)
            {
                if(!holder.HasExited){holder.StandardInput.Close();await holder.WaitForExitAsync();}
                holder.Dispose();
            }
            if(firstTask is {IsCompleted:false})try{await firstTask.WaitAsync(TimeSpan.FromSeconds(5));}catch{}
            if(nextTask is {IsCompleted:false})try{await nextTask.WaitAsync(TimeSpan.FromSeconds(5));}catch{}
        }
    }
}
