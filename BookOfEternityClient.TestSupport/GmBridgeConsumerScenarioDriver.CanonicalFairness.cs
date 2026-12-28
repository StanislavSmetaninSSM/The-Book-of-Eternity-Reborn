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
        CancellationToken token)
    {
        var before = GmSessionRunPersistence.Read(files.BasePath) ?? throw new IOException("Original Main missing.");
        var start = new ProcessStartInfo("python3")
        {
            UseShellExecute = false, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var arg in new[] { "-c",
            "import fcntl,sys; f=open(sys.argv[1],'r+b'); fcntl.flock(f,fcntl.LOCK_EX); print('held',flush=True); sys.stdin.readline(); f.close()",
            files.CanonicalWriteLockPath }) start.ArgumentList.Add(arg);
        using var holder = Process.Start(start) ?? throw new IOException("Independent holder not started.");
        var errors = holder.StandardError.ReadToEndAsync();
        var sharing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var proceed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var readerStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var order = new ConcurrentQueue<string>();
        MainOperationClose? writerClose = null, readerClose = null;
        bool writerRemote = false, readerRemote = false, writerConfirmed = false, readerConfirmed = false;
        var writer = new FileSystemManager(files.BasePath, NullLogger<FileSystemManager>.Instance);
        var reader = new FileSystemManager(files.BasePath, NullLogger<FileSystemManager>.Instance);
        Task<bool>? writing = null, reading = null;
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
            var same = before.AsSpan().SequenceEqual(GmSessionRunPersistence.Read(files.BasePath));
            var closed = writerClose != null && readerClose != null &&
                writerClose.Identity == original.Identity && readerClose.Identity == original.Identity &&
                writerClose.Outcome == MainOperationOutcome.Completed && readerClose.Outcome == MainOperationOutcome.Completed &&
                !writerClose.ClosingFailed && !readerClose.ClosingFailed &&
                writerConfirmed && readerConfirmed && writerRemote && readerRemote;
            evidence["CanonicalOpeningActualSharing"] = sharing.Task.IsCompletedSuccessfully;
            evidence["CanonicalOpeningOriginalCloseIdentities"] = closed;
            evidence["CanonicalOpeningOriginalMainUnchanged"] = same;
            evidence["CanonicalOpeningOrder"] = order.ToArray();
            return closed && same && writing.Result && reading.Result &&
                order.SequenceEqual(new[] { "writer", "reader" });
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
        }
    }
}
