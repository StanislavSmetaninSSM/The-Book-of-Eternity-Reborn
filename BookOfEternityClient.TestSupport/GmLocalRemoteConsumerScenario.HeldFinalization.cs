using System.Diagnostics;
using System.Text.Json;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services.GmRuntime;
using BookOfEternityClient.Services.GmWorkers;
using Microsoft.Extensions.Logging.Abstractions;

namespace BookOfEternityClient.Tests;

internal sealed partial class GmLocalRemoteConsumerScenario
{
    // Test-only native remote consumer in a separate process from the Main
    // owner. Model an established nullable read result (idle / Ready) without
    // claiming a game signal, browser turn, or mutation. The real common
    // bound close is contended by another process's exact canonical flock.
    private static async Task<int> RunHeldFinalizationChildAsync(string root,bool ready)
    {
        FileSystemManager? files=null;
        GmWorkerRootContext? originalRegistration=null;
        Process? holder=null;
        Task<string>? holderErrors=null;
        var closingCut=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool armed=false,released=false,retiredAtCut=false,closed=false,remote=false,early=false,unchanged=false;
        int bodyCount=0,closeCount=0,attempts=0,prematureOpens=0;
        double heldSeconds=0;
        MainOperationClose? originalClose=null;
        GmSessionRunRecord? originalMain=null;
        int? established=null;
        Exception? failure=null;
        Task<int?>? operation=null;
        var verified=false;
        try
        {
            files=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance,
                PhysicalLoadTransactionOperations.Instance,new FileSystemManagerHooks
                {
                    BeforeCanonicalWriteLockOpenAsync=()=>{
                        if(closingCut.Task.IsCompletedSuccessfully&&!Volatile.Read(ref released))
                            Interlocked.Increment(ref attempts);
                        return Task.CompletedTask;
                    },
                    AfterCanonicalWriteLockOpenedAsync=()=>{
                        if(closingCut.Task.IsCompletedSuccessfully&&!Volatile.Read(ref released))
                            Interlocked.Increment(ref prematureOpens);
                        return Task.CompletedTask;
                    },
                    SessionOperationClosingAsync=async()=>{
                        if(!Volatile.Read(ref armed)||Interlocked.Increment(ref closeCount)!=1)return;
                        if(bodyCount!=1 || !ReferenceEquals(originalRegistration,files!.CanonicalRootAuthorityIdentity.WorkerContext))
                            throw new InvalidOperationException("Original retired close premise changed.");
                        originalRegistration!.RequireRetiredRemoteCandidate(files!);
                        retiredAtCut=true;
                        // The Python process is a test holder, not part of the
                        // installed player CLI. It opens exactly the canonical
                        // lock and releases only on this owned stdin handshake.
                        var start=new ProcessStartInfo("/usr/bin/python3")
                        { UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true };
                        foreach(var arg in new[]{ "-c",
                            "import fcntl,sys; f=open(sys.argv[1],'r+b'); fcntl.flock(f,fcntl.LOCK_EX); print('held',flush=True); sys.stdin.readline(); f.close()",
                            files!.CanonicalWriteLockPath })start.ArgumentList.Add(arg);
                        holder=Process.Start(start)??throw new IOException("Cannot start independent holder.");
                        holderErrors=holder.StandardError.ReadToEndAsync();
                        if(await holder.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(8))!="held")
                            throw new IOException("Canonical holder did not acknowledge exact lock.");
                        closingCut.TrySetResult();
                    }
                });
            await using(var inventory=await GmWorkerRunLedger.OpenCoordinatorAsync(new(root)))
            {
                if(inventory==null||await inventory.InitializeAsync() is not
                    (WorkerLedgerMutationKind.Applied or WorkerLedgerMutationKind.AlreadyExact))
                    throw new InvalidOperationException("Fresh empty worker inventory unavailable.");
            }
            bool localRemote=true;
            await SessionOperationContext.RunParticipatingCurrentSessionAsync(files,()=>Task.FromResult(true),
                observeOriginalClose:(_,_,wasRemote)=>localRemote=wasRemote);
            originalRegistration=files.CanonicalRootAuthorityIdentity.WorkerContext;
            if(localRemote||originalRegistration is null||!originalRegistration.IsRetired)
                throw new InvalidOperationException("The prior local worker registration did not retire.");
            originalRegistration.RequireRetiredRemoteCandidate(files);
            Console.WriteLine("LOCAL_CLOSED");Console.Out.Flush();
            if(await Console.In.ReadLineAsync()!="REMOTE")throw new InvalidOperationException("Missing separate external Main continuation.");
            originalMain=GmSessionRunRecordCodec.Decode(GmSessionRunPersistence.Read(root)??throw new IOException("Original Main missing."));
            if(originalMain.Disposition!=GmSessionRunDisposition.Running)throw new IOException("Original Main not Running.");
            var mainBytes=GmSessionRunPersistence.Read(root)!;
            var configBytes=File.ReadAllBytes(files.ResolvePath("config.json"));
            var generationBytes=File.ReadAllBytes(files.SessionGenerationPath);
            Volatile.Write(ref armed,true);
            operation=SessionOperationContext.RunParticipatingExpectedSessionAsync<int?>(files,originalMain.Identity.GenerationId,async()=>{
                Interlocked.Increment(ref bodyCount);
                await using var lease=await files.AcquireCanonicalWriteLeaseAsync();
                if(!files.IsCurrentSessionGeneration(lease,originalMain.Identity.GenerationId) ||
                    !configBytes.AsSpan().SequenceEqual(files.ReadFileBytesSync(lease,"config.json")))
                    throw new InvalidOperationException("Original admitted read differs.");
                return ready?(int?)71:null;
            },observeOriginalClose:(reply,observed,wasRemote)=>{originalClose=reply;closed=observed;remote=wasRemote;});
            try
            {
                if(await Task.WhenAny(closingCut.Task,operation).WaitAsync(TimeSpan.FromSeconds(15))!=closingCut.Task)
                    throw new InvalidOperationException("Did not reach original established close cut.",operation.Exception);
                var watch=Stopwatch.StartNew();
                await Task.Delay(TimeSpan.FromSeconds(14));
                heldSeconds=watch.Elapsed.TotalSeconds;
                early=operation.IsCompleted;
            }
            finally
            {
                Volatile.Write(ref released,true);
                if(holder is { HasExited:false })await holder.StandardInput.WriteLineAsync("release");
                if(holder!=null)
                {
                    await holder.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                    if(holder.ExitCode!=0)throw new IOException(await holderErrors!);
                }
            }
            try { established=await operation.WaitAsync(TimeSpan.FromSeconds(20)); }
            catch(Exception error){ failure=error; }
            unchanged=configBytes.AsSpan().SequenceEqual(File.ReadAllBytes(files.ResolvePath("config.json"))) &&
                generationBytes.AsSpan().SequenceEqual(File.ReadAllBytes(files.SessionGenerationPath)) &&
                mainBytes.AsSpan().SequenceEqual(GmSessionRunPersistence.Read(root));
            verified=failure==null && established==(ready?(int?)71:null) && !early && heldSeconds>=13.8 &&
                bodyCount==1 && closeCount==1 && retiredAtCut && attempts>=2 && prematureOpens==0 &&
                ReferenceEquals(originalRegistration,files.CanonicalRootAuthorityIdentity.WorkerContext) && originalRegistration.IsRetired &&
                unchanged && remote && closed && originalClose is { Outcome:MainOperationOutcome.Completed,ClosingFailed:false } &&
                originalClose.Identity==originalMain.Identity;
        }
        catch(Exception error){failure??=error;}
        finally
        {
            if(holder is { HasExited:false })
            {
                holder.StandardInput.Close();
                try{await holder.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));}catch{}
            }
            if(operation is { IsCompleted:false })try{await operation.WaitAsync(TimeSpan.FromSeconds(5));}catch{}
            holder?.Dispose();
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                remote,closed,close=originalClose,heldFinalizationVerified=verified,ready,established,bodyCount,closeCount,
                retiredAtCut,attempts,prematureOpens,heldSeconds,completedBeforeRelease=early,originalConfigGenerationMainUnchanged=unchanged,
                failureType=failure?.GetType().FullName,failure=failure?.ToString()
            }));
            if(failure!=null)Console.Error.WriteLine(failure);
        }
        return verified?0:2;
    }
}
