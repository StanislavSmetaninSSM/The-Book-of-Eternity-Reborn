using System.Collections.Concurrent;
using System.Diagnostics;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services.GmRuntime;
using Microsoft.Extensions.Logging.Abstractions;

namespace BookOfEternityClient.Tests;

internal static partial class GmBridgeConsumerScenarioDriver
{
    // Real running Main, independent physical holder, two separately admitted
    // original operations. Only record physical opening order under their
    // actual leases. Never touch game data, replay or adopt a different owner.
    private static async Task<bool> VerifyBoundCanonicalOpeningFairnessAsync(
        FileSystemManager files, GmSessionRunRecord original, Dictionary<string, object?> evidence,
        CancellationToken token, bool holdOpeningGate=false, bool twoWaiters=false)
    {
        var before = GmSessionRunPersistence.Read(files.BasePath) ?? throw new IOException("Original Main missing.");
        var start = new ProcessStartInfo("python3")
        {
            UseShellExecute = false, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var arg in new[] { "-c",
            "import fcntl,sys; f=open(sys.argv[1],'r+b'); fcntl.flock(f,fcntl.LOCK_EX); print('held',flush=True); sys.stdin.readline(); f.close()",
            holdOpeningGate ? files.CanonicalOpeningLockPath : files.CanonicalWriteLockPath }) start.ArgumentList.Add(arg);
        using var holder = Process.Start(start) ?? throw new IOException("Independent holder not started.");
        var errors = holder.StandardError.ReadToEndAsync();
        var sharing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var proceed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondSharing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var readerStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var order = new ConcurrentQueue<string>();
        MainOperationClose? writerClose = null, readerClose = null, secondClose=null;
        bool writerRemote = false, readerRemote = false, writerConfirmed = false, readerConfirmed = false, secondRemote=false,secondConfirmed=false;
        var writer = new FileSystemManager(files.BasePath, NullLogger<FileSystemManager>.Instance);
        var reader = new FileSystemManager(files.BasePath, NullLogger<FileSystemManager>.Instance);
        Task<bool>? writing = null, reading = null, secondWriting=null;
        try
        {
            if (await holder.StandardOutput.ReadLineAsync(token) != "held")
                throw new IOException("Independent holder readiness not established.");
            using (ExecutionContext.SuppressFlow())
                writing = Task.Run(() => SessionOperationContext.RunParticipatingCurrentSessionAsync(writer,
                    () => Task.FromResult(true),
                    observeOriginalClose: (close, confirmed, remote) =>
                    { writerClose = close; writerConfirmed = confirmed; writerRemote = remote; },
                    beforeCurrentGeneration: lease =>
                    {
                        if (!lease.IsActive || !ReferenceEquals(lease.Owner, writer))
                            throw new IOException("Writer did not obtain its original physical lease.");
                        order.Enqueue("writer");
                        return Task.CompletedTask;
                    },
                    earlyCancellation: token,
                    onCurrentGenerationWait: () =>
                    {
                        sharing.TrySetResult();
                        return proceed.Task;
                    }));
            await sharing.Task.WaitAsync(TimeSpan.FromSeconds(7), token);
            if (writing.IsCompleted) throw new IOException("Original writer did not wait.");
            if(twoWaiters)
            {
                var second=new FileSystemManager(files.BasePath,NullLogger<FileSystemManager>.Instance);
                using(ExecutionContext.SuppressFlow())
                    secondWriting=Task.Run(()=>SessionOperationContext.RunParticipatingCurrentSessionAsync(second,
                        ()=>Task.FromResult(true),
                        observeOriginalClose:(close,confirmed,remote)=>
                        {secondClose=close;secondConfirmed=confirmed;secondRemote=remote;},
                        beforeCurrentGeneration:lease=>
                        {
                            if(!lease.IsActive || !ReferenceEquals(lease.Owner,second))
                                throw new IOException("Second waiter did not obtain its original physical lease.");
                            order.Enqueue("second");
                            return Task.CompletedTask;
                        },
                        earlyCancellation:token,
                        onCurrentGenerationWait:()=>{secondSharing.TrySetResult();return Task.CompletedTask;}));
                await secondSharing.Task.WaitAsync(TimeSpan.FromSeconds(7),token);
                if(secondWriting.IsCompleted)throw new IOException("Second writer did not wait.");
            }
            await holder.StandardInput.WriteLineAsync("release");
            await holder.WaitForExitAsync(token);
            if (holder.ExitCode != 0) throw new IOException(await errors);
            using (ExecutionContext.SuppressFlow())
                reading = Task.Run(async () =>
                {
                    readerStarted.TrySetResult();
                    return await SessionOperationContext.RunParticipatingExpectedSessionAsync(reader,
                        original.Identity.GenerationId,
                        async () =>
                        {
                            await using var lease = await reader.AcquireCanonicalWriteLeaseAsync(
                                CanonicalWritePurpose.PublicationReadQuiescence, token);
                            if (!lease.IsActive || !ReferenceEquals(lease.Owner, reader))
                                throw new IOException("Reader did not obtain its original physical lease.");
                            order.Enqueue("reader");
                            return true;
                        }, observeOriginalClose: (close, confirmed, remote) =>
                        { readerClose = close; readerConfirmed = confirmed; readerRemote = remote; },
                        admissionCancellation: token);
                });
            await readerStarted.Task.WaitAsync(TimeSpan.FromSeconds(7), token);
            await Task.WhenAny(reading, Task.Delay(TimeSpan.FromSeconds(2), token));
            proceed.TrySetResult();
            await Task.WhenAll(writing, reading).WaitAsync(token);
            if(secondWriting!=null)await secondWriting.WaitAsync(token);
            var same = before.AsSpan().SequenceEqual(GmSessionRunPersistence.Read(files.BasePath));
            var closed = writerClose != null && readerClose != null &&
                writerClose.Identity == original.Identity && readerClose.Identity == original.Identity &&
                writerClose.Outcome == MainOperationOutcome.Completed && readerClose.Outcome == MainOperationOutcome.Completed &&
                !writerClose.ClosingFailed && !readerClose.ClosingFailed &&
                writerConfirmed && readerConfirmed && writerRemote && readerRemote &&
                (!twoWaiters || (secondClose!=null && secondClose.Identity==original.Identity &&
                    secondClose.Outcome==MainOperationOutcome.Completed && !secondClose.ClosingFailed &&
                    secondConfirmed && secondRemote));
            evidence["CanonicalOpeningHeldName"] = holdOpeningGate ? "opening-gate" : "canonical";
            evidence["CanonicalOpeningActualSharing"] = sharing.Task.IsCompletedSuccessfully;
            evidence["CanonicalOpeningOriginalCloseIdentities"] = closed;
            evidence["CanonicalOpeningOriginalMainUnchanged"] = same;
            evidence["CanonicalOpeningOrder"] = order.ToArray();
            return closed && same && writing.Result && reading.Result &&
                (secondWriting==null || secondWriting.Result) &&
                order.SequenceEqual(twoWaiters ? new[]{"writer","second","reader"} : new[]{"writer","reader"});
        }
        finally
        {
            proceed.TrySetResult();
            if (!holder.HasExited)
            {
                holder.StandardInput.Close();
                await holder.WaitForExitAsync();
            }
            if (writing != null && !writing.IsCompleted) try { await writing.WaitAsync(TimeSpan.FromSeconds(5)); } catch { }
            if (reading != null && !reading.IsCompleted) try { await reading.WaitAsync(TimeSpan.FromSeconds(5)); } catch { }
            if(secondWriting!=null && !secondWriting.IsCompleted)try{await secondWriting.WaitAsync(TimeSpan.FromSeconds(5));}catch{}
        }
    }
}
