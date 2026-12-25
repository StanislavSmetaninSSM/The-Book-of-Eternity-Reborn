using System.Diagnostics;
using System.Text.Json;
using BookOfEternityClient.Core;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class PortableLegacyGenerationTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "boe-legacy-generation-" + Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData("fault")]
    [InlineData("held-generation")]
    [InlineData("held-journal")]
    public async Task CommitLoadTransaction_UsesOriginalGenerationReadBoundaryBeforeCommittingJournal(string mode)
    {
        if(mode!="fault" && !OperatingSystem.IsLinux())return;
        Directory.CreateDirectory(_root);
        var generationPath = Path.Combine(_root, ".boe_runtime", "session-generation", "current.json");
        var armed = false;
        var generationReads = 0;
        var originalEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        string? heldPath = null;
        var heldReadCompletions=0;
        var files = new FileSystemManager(_root, NullLogger<FileSystemManager>.Instance,
            PhysicalLoadTransactionOperations.Instance, new FileSystemManagerHooks
            {
                BeforeRuntimeFileReadOpenAsync = path =>
                {
                    if (armed && path == generationPath)
                    {
                        generationReads++;
                        if(mode=="fault")throw new IOException("Owned original generation read fault.");
                    }
                    if(armed && path==heldPath)originalEntered.TrySetResult();
                    return Task.CompletedTask;
                },
                AfterRuntimeFileReadInitialValidationAsync=path=>
                {
                    if(armed && path==heldPath)Interlocked.Increment(ref heldReadCompletions);
                    return Task.CompletedTask;
                }
            });
        files.EnsureDirectoryStructure();
        string generation;
        await using (var setupLease = await files.AcquireCanonicalWriteLeaseAsync())
            generation = files.GetOrCreateSessionGeneration(setupLease);
        var generationBytes = File.ReadAllBytes(generationPath);

        await using var lifecycleLease = await files.AcquireSessionLifecycleLeaseAsync();
        await using var replacementLease = await files.AcquireSessionReplacementWriteLeaseAsync(lifecycleLease);
        var transactionId = Guid.NewGuid().ToString("N");
        var previousGeneration = Guid.NewGuid().ToString("N");
        Assert.NotEqual(generation, previousGeneration);
        var journalBytes = JsonSerializer.SerializeToUtf8Bytes(new
        {
            SchemaVersion = 2, TransactionId = transactionId, Committed = false,
            PreviousGenerationId = previousGeneration, ReplacementGenerationId = generation
        });
        // Seed current-schema evidence only after admission under this owned
        // lease. We test the read gate before any legacy replacement publication.
        Directory.CreateDirectory(Path.GetDirectoryName(files.ActiveLoadTransactionJournalPath)!);
        File.WriteAllBytes(files.ActiveLoadTransactionJournalPath, journalBytes);
        armed = true;

        if(mode=="fault")
        {
            var failure = Record.Exception(() => files.CommitLoadTransaction(replacementLease, transactionId));
            Assert.True(generationReads == 1, "The original generation read boundary was bypassed. Observed: " + failure);
            Assert.Equal("Owned original generation read fault.", Assert.IsType<IOException>(failure).Message);
            Assert.Equal(journalBytes, File.ReadAllBytes(files.ActiveLoadTransactionJournalPath));
            Assert.Equal(generationBytes, File.ReadAllBytes(generationPath));
            return;
        }

        heldPath=mode=="held-generation"?generationPath:files.ActiveLoadTransactionJournalPath;
        var start=new ProcessStartInfo("python3"){UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var arg in new[]{"-c","import fcntl,sys; f=open(sys.argv[1],'rb'); fcntl.flock(f,fcntl.LOCK_EX); print('held',flush=True); sys.stdin.readline()",heldPath})
            start.ArgumentList.Add(arg);
        using var holder=Process.Start(start)!;
        var errors=holder.StandardError.ReadToEndAsync();
        Task? commit=null;
        try
        {
            Assert.Equal("held",await holder.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5)));
            var sharing=Assert.ThrowsAny<IOException>(()=>{using var stream=File.Open(heldPath,FileMode.Open,FileAccess.Read,FileShare.Read);});
            Assert.True(OrdinaryContentionWait.IsSharingFailure(sharing));
            commit=Task.Run(()=>files.CommitLoadTransaction(replacementLease,transactionId));
            await originalEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await Task.Delay(TimeSpan.FromSeconds(3.2));
            if(commit.IsCompleted)
            {
                var failure=await Record.ExceptionAsync(async()=>await commit);
                Assert.Fail($"Legacy commit returned before the actual original file was released: {failure}");
            }
            Assert.Equal(0,Volatile.Read(ref heldReadCompletions));
            if(mode=="held-generation")Assert.Equal(journalBytes,File.ReadAllBytes(files.ActiveLoadTransactionJournalPath));
            else Assert.Equal(generationBytes,File.ReadAllBytes(generationPath));
            await holder.StandardInput.WriteLineAsync("release");
            await holder.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(holder.ExitCode==0,await errors);
            // This fixture intentionally exercises the unmigrated Linux
            // legacy read boundary, not Windows-only reversible publication.
            // After release the original read must finish once and reach the
            // existing exact backend refusal before any mutation.
            var unsupported=await Assert.ThrowsAsync<PlatformNotSupportedException>(
                ()=>commit.WaitAsync(TimeSpan.FromSeconds(8)));
            Assert.Equal("Runtime authority overwrite requires a reversible opened-handle replacement backend.",unsupported.Message);
            Assert.Equal(1,Volatile.Read(ref heldReadCompletions));
            Assert.Equal(journalBytes,File.ReadAllBytes(files.ActiveLoadTransactionJournalPath));
            Assert.Equal(generationBytes,File.ReadAllBytes(generationPath));
        }
        finally
        {
            if(!holder.HasExited){holder.StandardInput.Close();await holder.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));}
            if(commit is {IsCompleted:false})await Record.ExceptionAsync(async()=>await commit.WaitAsync(TimeSpan.FromSeconds(8)));
        }
    }

    public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }
}
