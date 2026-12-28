using System.Diagnostics;
using System.Collections.Concurrent;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services.GmRuntime;
using Microsoft.Extensions.Logging.Abstractions;

namespace BookOfEternityClient.Tests;

internal static partial class GmBridgeConsumerScenarioDriver
{
    // Independent real Main participants. The first callback body completes
    // once before closing. A different original writer has actually
    // published a live opening ticket, but has not opened the free gate.
    // No game data or model is involved.
    private static async Task<bool> VerifyBoundOpeningFinalizationAsync(
        FileSystemManager files, GmSessionRunRecord original, Dictionary<string,object?> evidence,
        CancellationToken token)
    {
        var before=GmSessionRunPersistence.Read(files.BasePath)??throw new IOException("Original Main missing.");
        var bodyEntered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowBodyReturn=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var closingStarted=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writerWaiting=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowWriter=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var order=new ConcurrentQueue<string>();
        var closingFiles=new FileSystemManager(files.BasePath,NullLogger<FileSystemManager>.Instance,
            PhysicalLoadTransactionOperations.Instance,new FileSystemManagerHooks
            {
                SessionOperationClosingAsync=()=>{closingStarted.TrySetResult();return Task.CompletedTask;},
                AfterCanonicalWriteLockOpenedAsync=()=>{order.Enqueue("closing");return Task.CompletedTask;}
            });
        var writerFiles=new FileSystemManager(files.BasePath,NullLogger<FileSystemManager>.Instance);
        MainOperationClose? closingClose=null,writerClose=null;
        bool closingObserved=false,writerObserved=false,closingRemote=false,writerRemote=false;
        var bodyCount=0;
        Task<bool>? closing=null,writer=null;
        Exception? closingFailure=null,writerFailure=null;
        Process? holder=null;
        try
        {
            using(ExecutionContext.SuppressFlow())
                closing=Task.Run(()=>SessionOperationContext.RunParticipatingExpectedSessionAsync(
                    closingFiles,original.Identity.GenerationId,async ()=>
                    {
                        Interlocked.Increment(ref bodyCount);bodyEntered.TrySetResult();
                        await allowBodyReturn.Task;return true;
                    },
                    observeOriginalClose:(close,observed,remote)=>
                    {closingClose=close;closingObserved=observed;closingRemote=remote;},
                    admissionCancellation:token));
            await bodyEntered.Task.WaitAsync(TimeSpan.FromSeconds(7),token);
            var start=new ProcessStartInfo("python3")
            {UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
            foreach(var arg in new[]{"-c",
                "import fcntl,sys; f=open(sys.argv[1],'r+b'); fcntl.flock(f,fcntl.LOCK_EX); print('held',flush=True); sys.stdin.readline(); f.close()",
                files.CanonicalOpeningLockPath})
                start.ArgumentList.Add(arg);
            holder=Process.Start(start)??throw new IOException("Independent opening gate holder not started.");
            var errors=holder.StandardError.ReadToEndAsync();
            if(await holder.StandardOutput.ReadLineAsync(token)!="held")throw new IOException("Opening holder not confirmed.");
            using(ExecutionContext.SuppressFlow())
                writer=Task.Run(()=>SessionOperationContext.RunParticipatingCurrentSessionAsync(writerFiles,
                    ()=>Task.FromResult(true),
                    observeOriginalClose:(close,observed,remote)=>
                    {writerClose=close;writerObserved=observed;writerRemote=remote;},
                    beforeCurrentGeneration:lease=>
                    {
                        if(!lease.IsActive || !ReferenceEquals(lease.Owner,writerFiles))
                            throw new IOException("Waiting writer did not acquire its actual physical lease.");
                        order.Enqueue("writer");return Task.CompletedTask;
                    },
                    earlyCancellation:token,onCurrentGenerationWait:()=>
                    {writerWaiting.TrySetResult();return allowWriter.Task;}));
            await writerWaiting.Task.WaitAsync(TimeSpan.FromSeconds(7),token);
            var parent=Path.GetDirectoryName(files.CanonicalOpeningLockPath)!;
            var tickets=Directory.GetFiles(parent,"canonical-opening-wait-*.ready");
            if(tickets.Length!=1)throw new IOException("The actual writer has not published exactly one ticket.");
            evidence["VisibleOriginalTicket"]=true;
            await holder.StandardInput.WriteLineAsync("release");
            await holder.WaitForExitAsync(token);
            if(holder.ExitCode!=0)throw new IOException(await errors);
            // Gate and canonical are both free, but the earlier original is
            // still waiting on its actual ticket rather than being replayed.
            using(var gate=new FileStream(files.CanonicalOpeningLockPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
            using(var canonical=new FileStream(files.CanonicalWriteLockPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){}
            allowBodyReturn.TrySetResult();
            await closingStarted.Task.WaitAsync(TimeSpan.FromSeconds(7),token);
            var clock=Stopwatch.StartNew();
            await Task.WhenAny(closing,Task.Delay(TimeSpan.FromSeconds(14),token));
            var heldSeconds=clock.Elapsed.TotalSeconds;
            var closedBeforeRelease=closing.IsCompleted;
            var earlierPending=!writer.IsCompleted;
            evidence["HeldOriginalTicketDuringClosingSeconds"]=heldSeconds;
            evidence["ClosingCompletedBeforeTicketRelease"]=closedBeforeRelease;
            evidence["EarlierWriterStillPending"]=earlierPending;
            allowWriter.TrySetResult();
            try {await closing.WaitAsync(token);}catch(Exception failure){closingFailure=failure;}
            try {await writer.WaitAsync(token);}catch(Exception failure){writerFailure=failure;}
            evidence["ClosingFailureType"]=closingFailure?.GetType().FullName;
            evidence["ClosingFailure"]=closingFailure?.ToString();
            evidence["WriterFailure"]=writerFailure?.ToString();
            evidence["EstablishedBodyCount"]=bodyCount;
            evidence["OriginalMainUnchanged"]=before.AsSpan().SequenceEqual(GmSessionRunPersistence.Read(files.BasePath));
            bool Closed(MainOperationClose? close,bool observed,bool remote)=>
                close!=null && close.Identity==original.Identity && close.Outcome==MainOperationOutcome.Completed &&
                !close.ClosingFailed && observed && remote;
            var exactCloses=Closed(closingClose,closingObserved,closingRemote)&&Closed(writerClose,writerObserved,writerRemote);
            evidence["ExactOriginalCloses"]=exactCloses;
            evidence["ClosingOriginalCloseObserved"]=closingObserved;
            evidence["ClosingOriginalCloseOutcome"]=closingClose?.Outcome.ToString();
            evidence["ClosingOriginalClosingFailed"]=closingClose?.ClosingFailed;
            evidence["NoLiveTicketAfterClose"]=!Directory.EnumerateFiles(parent,"canonical-opening-wait-*").Any();
            evidence["OriginalPhysicalOrder"]=order.ToArray();
            return closingFailure==null && writerFailure==null && closing.Result && writer.Result && bodyCount==1 &&
                heldSeconds>=13.8 && !closedBeforeRelease && earlierPending &&
                order.SequenceEqual(new[]{"writer","closing"}) && exactCloses && before.AsSpan().SequenceEqual(GmSessionRunPersistence.Read(files.BasePath)) &&
                !Directory.EnumerateFiles(parent,"canonical-opening-wait-*").Any();
        }
        finally
        {
            allowBodyReturn.TrySetResult();allowWriter.TrySetResult();
            if(holder!=null)
            {
                if(!holder.HasExited){holder.StandardInput.Close();await holder.WaitForExitAsync();}
                holder.Dispose();
            }
            if(closing is {IsCompleted:false})try{await closing.WaitAsync(TimeSpan.FromSeconds(5));}catch{}
            if(writer is {IsCompleted:false})try{await writer.WaitAsync(TimeSpan.FromSeconds(5));}catch{}
        }
    }
}
