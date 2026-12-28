using BookOfEternityClient.Core;
using BookOfEternityClient.Configuration;
using BookOfEternityClient.Services;
using Microsoft.Extensions.Logging.Abstractions;
using System.Reflection;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class SessionOperationContextTests : IDisposable
{
    private readonly string _rootPath;
    private readonly FileSystemManager _fs;

    public SessionOperationContextTests()
    {
        _rootPath = Path.Combine(
            Path.GetTempPath(),
            "boe-session-operation-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_rootPath);
        _fs = new FileSystemManager(_rootPath, NullLogger<FileSystemManager>.Instance);
        _fs.EnsureDirectoryStructure();
    }

    [Fact]
    public async Task BoundWriter_ExternalGenerationChange_ThrowsBeforeReplacementMutation()
    {
        const string sentinelPath = "game_state/world/replacement.json";
        var generation = await GetOrCreateSessionGenerationAsync(_fs);
        await _fs.WriteFileAtomicAsync(sentinelPath, "{\"owner\":\"before\"}");
        var originalGeneration = File.ReadAllBytes(_fs.SessionGenerationPath);
        var originalSentinel = File.ReadAllBytes(_fs.ResolvePath(sentinelPath));
        var operationStarted = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseOldOperation = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var oldOperation = Task.Run(() => SessionOperationContext.RunBoundAsync(
            _fs,
            generation,
            async () =>
            {
                operationStarted.TrySetResult();
                await releaseOldOperation.Task;
                await _fs.WriteFileAtomicAsync(sentinelPath, "{\"owner\":\"old\"}");
            }));

        Exception? failure = null;
        try
        {
            await operationStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            // The independently admitted replacement must wait for the
            // original owner. Cancellation, not lock expiry, ends this
            // deliberately blocked acquisition; no mutation was attempted.
            using var cancellation=new CancellationTokenSource();
            var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var contender=new FileSystemManager(_rootPath,NullLogger<FileSystemManager>.Instance,
                PhysicalLoadTransactionOperations.Instance,new FileSystemManagerHooks {
                    MainOwnerLockContendedAsync=()=>{entered.TrySetResult();return Task.CompletedTask;}
                });
            var waiting=Task.Run(async()=>{await using var lifecycle=await contender.AcquireReplacementLifecycleLeaseAsync(cancellation.Token);});
            try
            {
                if(await Task.WhenAny(waiting,entered.Task).WaitAsync(TimeSpan.FromSeconds(5))==waiting)await waiting;
                Assert.True(entered.Task.IsCompletedSuccessfully);Assert.False(waiting.IsCompleted);
                cancellation.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>waiting.WaitAsync(TimeSpan.FromSeconds(5)));
            }
            finally
            {
                cancellation.Cancel();
                if(!waiting.IsCompleted)await Record.ExceptionAsync(()=>waiting.WaitAsync(TimeSpan.FromSeconds(5)));
            }
            Assert.Equal(originalGeneration, File.ReadAllBytes(_fs.SessionGenerationPath));
            Assert.Equal(originalSentinel, File.ReadAllBytes(_fs.ResolvePath(sentinelPath)));
            // Explicit fault injection in this owned fixture only, not an admitted
            // replacement API or protection from the player.
            InjectExternalGenerationChange();
            File.WriteAllText(_fs.ResolvePath(sentinelPath), "{\"owner\":\"replacement\"}");
        }
        finally
        {
            releaseOldOperation.TrySetResult();
            failure = await Record.ExceptionAsync(() => oldOperation).WaitAsync(TimeSpan.FromSeconds(5));
        }
        Assert.IsType<SessionReplacedException>(failure);
        Assert.Equal(
            "{\"owner\":\"replacement\"}",
            await _fs.ReadFileAsync(sentinelPath));
    }

    [Fact]
    public async Task BoundWriter_CurrentGeneration_UsesOrdinaryCanonicalWriter()
    {
        const string targetPath = "game_state/world/current.json";
        var generation = await GetOrCreateSessionGenerationAsync(_fs);

        await SessionOperationContext.RunBoundAsync(
            _fs,
            generation,
            () => _fs.WriteFileAtomicAsync(targetPath, "{\"owner\":\"current\"}"));

        Assert.Equal("{\"owner\":\"current\"}", await _fs.ReadFileAsync(targetPath));
    }

    [Fact]
    public async Task BoundWriter_FenceAppliesAcrossFileSystemManagerInstancesForSameRoot()
    {
        const string sentinelPath = "game_state/world/cross-instance.json";
        var secondFs = new FileSystemManager(
            _rootPath,
            NullLogger<FileSystemManager>.Instance);
        secondFs.EnsureDirectoryStructure();
        var generation = await GetOrCreateSessionGenerationAsync(_fs);
        var operationStarted = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseOldOperation = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var oldOperation = Task.Run(() => SessionOperationContext.RunBoundAsync(
            _fs,
            generation,
            async () =>
            {
                operationStarted.TrySetResult();
                await releaseOldOperation.Task;
                await secondFs.WriteFileAtomicAsync(sentinelPath, "{\"owner\":\"old\"}");
            }));

        try
        {
            await operationStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            InjectExternalGenerationChange();
            File.WriteAllText(_fs.ResolvePath(sentinelPath), "{\"owner\":\"replacement\"}");
        }
        finally{releaseOldOperation.TrySetResult();}
        await Assert.ThrowsAsync<SessionReplacedException>(()=>oldOperation.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(
            "{\"owner\":\"replacement\"}",
            await _fs.ReadFileAsync(sentinelPath));
    }

    [Fact]
    public async Task BoundOperation_LeafSwallowsWriteFailure_OuterBoundaryStillThrows()
    {
        var generation = await GetOrCreateSessionGenerationAsync(_fs);
        var operationStarted = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseOldOperation = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var oldOperation = Task.Run(() => SessionOperationContext.RunBoundAsync(
            _fs,
            generation,
            async () =>
            {
                operationStarted.TrySetResult();
                await releaseOldOperation.Task;
                try
                {
                    await _fs.WriteFileAtomicAsync(
                        "game_state/world/swallowed.json",
                        "{\"owner\":\"old\"}");
                }
                catch (SessionReplacedException)
                {
                    // Simulates a legacy leaf service that logs and suppresses writer failures.
                }
            }));

        try
        {
            await operationStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            // Real API replacement cannot run across the held Main owner.
            // Inject only the unadmitted process-side generation fault.
            InjectExternalGenerationChange();
        }
        finally{releaseOldOperation.TrySetResult();}
        await Assert.ThrowsAsync<SessionReplacedException>(()=>oldOperation.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.False(_fs.FileExists("game_state/world/swallowed.json"));
    }

    [Fact]
    public async Task BoundOperation_ReplacementWithoutLaterWrite_FinalCheckStillThrows()
    {
        var generation = await GetOrCreateSessionGenerationAsync(_fs);
        var operationStarted = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseOldOperation = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var oldOperation = Task.Run(() => SessionOperationContext.RunBoundAsync(
            _fs,
            generation,
            async () =>
            {
                operationStarted.TrySetResult();
                await releaseOldOperation.Task;
            }));

        try
        {
            await operationStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            // Real API replacement cannot run across the held Main owner.
            // Inject only the unadmitted process-side generation fault.
            InjectExternalGenerationChange();
        }
        finally{releaseOldOperation.TrySetResult();}
        await Assert.ThrowsAsync<SessionReplacedException>(()=>oldOperation.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task BoundWriter_LoadRotatesGeneration_ThrowsBeforeReplacementMutation()
    {
        const string targetPath = "game_state/world/load-owner.json";
        await _fs.WriteFileAtomicAsync(
            "game_state/meta/soul_state.json",
            """{"currentRealm":"Mortal World"}""");
        await SeedPristineResourceStateAsync(_fs);
        await _fs.WriteFileAtomicAsync(targetPath, "{\"owner\":\"saved\"}");
        var stateManager = new StateManager(
            _fs,
            new GameSettings(),
            NullLogger<StateManager>.Instance);
        await stateManager.RefreshGameStateAsync();
        var saveLoad = new SaveLoadService(
            _fs,
            stateManager,
            NullLogger<SaveLoadService>.Instance);
        Assert.True(await saveLoad.SaveGameAsync("session_fence", "session fence regression"));
        var savePath = Directory.GetFiles(
            _fs.ResolvePath("saves/manual_saves"),
            "*.zip").Single();
        await _fs.WriteFileAtomicAsync(targetPath, "{\"owner\":\"old-live\"}");

        var generation = await GetOrCreateSessionGenerationAsync(_fs);
        var originalGeneration=File.ReadAllBytes(_fs.SessionGenerationPath);
        var operationStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseOldOperation = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseEscapedWriter = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var loadContended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var loadingFiles=new FileSystemManager(_rootPath,NullLogger<FileSystemManager>.Instance,
            PhysicalLoadTransactionOperations.Instance,new FileSystemManagerHooks {
                MainOwnerLockContendedAsync=()=>{loadContended.TrySetResult();return Task.CompletedTask;}
            });
        var loadingState=new StateManager(loadingFiles,new GameSettings(),NullLogger<StateManager>.Instance);
        var loadingService=new SaveLoadService(loadingFiles,loadingState,NullLogger<SaveLoadService>.Instance);
        Task? escapedWriter=null;
        Task<bool>? replacement=null;
        var oldOperation = Task.Run(() => SessionOperationContext.RunBoundAsync(
            _fs,generation,async () =>
            {
                escapedWriter=Task.Run(async()=>{
                    await releaseEscapedWriter.Task;
                    await _fs.WriteFileAtomicAsync(targetPath,"{\"owner\":\"stale\"}");
                });
                operationStarted.TrySetResult();
                await releaseOldOperation.Task;
                await _fs.WriteFileAtomicAsync(targetPath,"{\"owner\":\"old-completed\"}");
            }));
        try
        {
            await operationStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            replacement=loadingService.LoadGameAsync(savePath);
            if(await Task.WhenAny(replacement,loadContended.Task).WaitAsync(TimeSpan.FromSeconds(10))==replacement)
                Assert.Fail("Load did not reach physical contention before replacement.");
            Assert.True(loadContended.Task.IsCompletedSuccessfully);
            Assert.False(replacement.IsCompleted);
            Assert.Equal(originalGeneration,File.ReadAllBytes(_fs.SessionGenerationPath));
            Assert.Equal("{\"owner\":\"old-live\"}",File.ReadAllText(_fs.ResolvePath(targetPath)));
            releaseOldOperation.TrySetResult();
            await oldOperation.WaitAsync(TimeSpan.FromSeconds(8));
            Assert.True(await replacement.WaitAsync(TimeSpan.FromSeconds(12)));
            Assert.Equal("{\"owner\":\"saved\"}",await _fs.ReadFileAsync(targetPath));
            Assert.NotEqual(generation,await GetOrCreateSessionGenerationAsync(_fs));
            releaseEscapedWriter.TrySetResult();
            Assert.NotNull(escapedWriter);
            await Assert.ThrowsAsync<SessionReplacedException>(()=>escapedWriter!.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.Equal("{\"owner\":\"saved\"}",await _fs.ReadFileAsync(targetPath));
        }
        finally
        {
            releaseOldOperation.TrySetResult();releaseEscapedWriter.TrySetResult();
            await Record.ExceptionAsync(()=>oldOperation.WaitAsync(TimeSpan.FromSeconds(8)));
            if(replacement!=null)await Record.ExceptionAsync(()=>replacement.WaitAsync(TimeSpan.FromSeconds(12)));
            if(escapedWriter!=null)await Record.ExceptionAsync(()=>escapedWriter.WaitAsync(TimeSpan.FromSeconds(5)));
        }
    }

    [Fact]
    public async Task BoundOperation_EscapedTaskCannotWriteAfterOwningScopeCloses()
    {
        var generation = await GetOrCreateSessionGenerationAsync(_fs);
        var releaseEscapedTask = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        Task? escapedTask = null;

        await SessionOperationContext.RunBoundAsync(
            _fs,
            generation,
            () =>
            {
                escapedTask = Task.Run(async () =>
                {
                    await releaseEscapedTask.Task;
                    await _fs.WriteFileAtomicAsync(
                        "game_state/world/escaped.json",
                        "{\"owner\":\"escaped\"}");
                });
                return Task.CompletedTask;
            });

        Assert.NotNull(escapedTask);
        releaseEscapedTask.TrySetResult();
        await Assert.ThrowsAsync<SessionReplacedException>(() => escapedTask!);
        Assert.False(_fs.FileExists("game_state/world/escaped.json"));
    }

    [Fact]
    public async Task BoundOperation_ClosingStartsBeforeFinalLeaseAndRejectsEscapedWriter()
    {
        var closingStarted = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseClosing = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var hooks = new FileSystemManagerHooks();
        var closingHook = typeof(FileSystemManagerHooks).GetProperty(
            "SessionOperationClosingAsync",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(closingHook);
        closingHook!.SetValue(
            hooks,
            (Func<Task>)(async () =>
            {
                closingStarted.TrySetResult();
                await releaseClosing.Task;
            }));

        var hookedFs = new FileSystemManager(
            _rootPath,
            NullLogger<FileSystemManager>.Instance,
            PhysicalLoadTransactionOperations.Instance,
            hooks);
        var generation = await GetOrCreateSessionGenerationAsync(hookedFs);
        var releaseEscapedWriter = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        Task? escapedWriter = null;

        var owner = SessionOperationContext.RunBoundAsync(
            hookedFs,
            generation,
            () =>
            {
                escapedWriter = Task.Run(async () =>
                {
                    await releaseEscapedWriter.Task;
                    await hookedFs.WriteFileAtomicAsync(
                        "game_state/world/closing-race.json",
                        "{\"owner\":\"escaped\"}");
                });
                return Task.CompletedTask;
            });

        await closingStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.NotNull(escapedWriter);
        releaseEscapedWriter.TrySetResult();
        await Assert.ThrowsAsync<SessionReplacedException>(
            () => escapedWriter!.WaitAsync(TimeSpan.FromSeconds(5)));
        releaseClosing.TrySetResult();
        await owner.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(hookedFs.FileExists("game_state/world/closing-race.json"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BoundQuiescentOperation_EstablishedResultWaitsForIndependentCanonicalHolder(bool replaceGeneration)
    {
        Assert.True(OperatingSystem.IsLinux(), "Actual independent flock control requires Linux.");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var bodyCount = 0;
        var closeCount = 0;
        var attemptsWhileHeld = 0;
        var prematureOpens = 0;
        var released = false;
        System.Diagnostics.Process? holder = null;
        Task<string>? holderError = null;
        FileSystemManager? files = null;
        var hooks = new FileSystemManagerHooks
        {
            SessionOperationClosingAsync = async () =>
            {
                Assert.Equal(1, Interlocked.Increment(ref closeCount));
                var start = new System.Diagnostics.ProcessStartInfo("python3")
                { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
                foreach (var arg in new[] { "-c",
                    "import fcntl,sys; f=open(sys.argv[1],'r+b'); fcntl.flock(f,fcntl.LOCK_EX); print('held',flush=True); sys.stdin.readline(); f.close()",
                    files!.CanonicalWriteLockPath }) start.ArgumentList.Add(arg);
                holder = System.Diagnostics.Process.Start(start) ?? throw new IOException("Independent holder did not start.");
                holderError = holder.StandardError.ReadToEndAsync();
                Assert.Equal("held", await holder.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(8)));
                entered.TrySetResult();
            },
            BeforeCanonicalWriteLockOpenAsync = () =>
            {
                if (entered.Task.IsCompletedSuccessfully && !Volatile.Read(ref released))
                    Interlocked.Increment(ref attemptsWhileHeld);
                return Task.CompletedTask;
            },
            AfterCanonicalWriteLockOpenedAsync = () =>
            {
                if (entered.Task.IsCompletedSuccessfully && !Volatile.Read(ref released))
                    Interlocked.Increment(ref prematureOpens);
                return Task.CompletedTask;
            }
        };
        files = new FileSystemManager(_rootPath, NullLogger<FileSystemManager>.Instance,
            PhysicalLoadTransactionOperations.Instance, hooks);
        var generation = await GetOrCreateSessionGenerationAsync(_fs);
        const string sentinel = "game_state/world/finalization-witness.json";
        await _fs.WriteFileAtomicAsync(sentinel, "{\"owner\":\"original\"}");
        var original = File.ReadAllBytes(_fs.ResolvePath(sentinel));
        var generationBytes = File.ReadAllBytes(_fs.SessionGenerationPath);
        byte[] expectedGenerationBytes = generationBytes;
        var operation = SessionOperationContext.RunBoundAsync(files, generation, () =>
        {
            Interlocked.Increment(ref bodyCount);
            return Task.FromResult(71);
        });
        bool early = false;
        double heldSeconds = 0;
        Exception? failure = null;
        int? result = null;
        try
        {
            Assert.Same(entered.Task, await Task.WhenAny(entered.Task, operation).WaitAsync(TimeSpan.FromSeconds(10)));
            var timer = System.Diagnostics.Stopwatch.StartNew();
            await Task.WhenAny(operation, Task.Delay(TimeSpan.FromSeconds(14)));
            heldSeconds = timer.Elapsed.TotalSeconds;
            early = operation.IsCompleted;
            if (replaceGeneration && !early)
            {
                // Fixture-only external generation replacement while the
                // independent original canonical holder is still active.
                var replacement = System.Text.Json.Nodes.JsonNode.Parse(generationBytes)!.AsObject();
                replacement["GenerationId"] = Guid.NewGuid().ToString("N");
                expectedGenerationBytes = System.Text.Encoding.UTF8.GetBytes(replacement.ToJsonString());
                var temporary = _fs.SessionGenerationPath + ".fixture-replacement";
                File.WriteAllBytes(temporary, expectedGenerationBytes);
                File.Move(temporary, _fs.SessionGenerationPath, true);
            }
        }
        finally
        {
            Volatile.Write(ref released, true);
            if (holder is { HasExited: false }) await holder.StandardInput.WriteLineAsync("release");
            if (holder != null)
            {
                await holder.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                Assert.True(holder.ExitCode == 0, await holderError!);
                holder.Dispose();
            }
            try { result = await operation.WaitAsync(TimeSpan.FromSeconds(25)); }
            catch (Exception error) { failure = error; }
        }
        Assert.Equal(original, File.ReadAllBytes(_fs.ResolvePath(sentinel)));
        Assert.Equal(expectedGenerationBytes, File.ReadAllBytes(_fs.SessionGenerationPath));
        Assert.Equal(1, bodyCount);
        Assert.Equal(1, closeCount);
        Assert.True(attemptsWhileHeld >= 2);
        Assert.Equal(0, prematureOpens);
        Assert.True(!early && heldSeconds >= 13.8,
            $"Established local close ended before release={early}, held {heldSeconds:F3}s, attempts {attemptsWhileHeld}; {failure}");
        if (replaceGeneration)
        {
            Assert.IsType<SessionReplacedException>(failure);
            Assert.Null(result);
        }
        else
        {
            Assert.Null(failure);
            Assert.Equal(71, result);
        }
        await using var fresh = await _fs.AcquireCanonicalWriteLeaseAsync();
        Assert.True(fresh.IsActive);
    }

    [Fact]
    public async Task BoundQuiescentFinalization_DisposedPhysicalHeadRetainsOriginalClosingOwner()
    {
        Assert.True(OperatingSystem.IsLinux(), "Actual independent flock control requires Linux.");
        var generation = await GetOrCreateSessionGenerationAsync(_fs);
        var generationBytes = File.ReadAllBytes(_fs.SessionGenerationPath);
        await using var original = _fs.BeginParticipatingMainAdmission();
        await original.AcquireAsync();
        Assert.True(original.OwnsQuiescentLocalGuard);
        await using var closing = _fs.BeginParticipatingMainAdmission();
        await closing.AcquireAsync();
        Assert.True(closing.SharesAccess(original));
        // Use an actual async disposal, not a reflection-written ambient
        // token. The caller's AsyncLocal may still name the closed frame.
        await using (var priorPhysical = await _fs.AcquireCanonicalWriteLeaseAsync())
            Assert.True(priorPhysical.IsActive);
        var stack = (AsyncLocal<FileSystemManager.MainAdmission?>)typeof(FileSystemManager)
            .GetField("MainAdmissions", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        var disposed = Assert.IsType<FileSystemManager.MainAdmission>(stack.Value);
        Assert.True(disposed.Closed && disposed.PhysicalScope && !disposed.OwnsRemote);
        Assert.Same(closing, disposed.Parent);
        _fs.BeginMainOperationClosing();
        Assert.True(closing.BoundClosing && closing.Acquired);
        var start = new System.Diagnostics.ProcessStartInfo("python3")
        { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in new[] { "-c",
            "import fcntl,sys; f=open(sys.argv[1],'r+b'); fcntl.flock(f,fcntl.LOCK_EX); print('held',flush=True); sys.stdin.readline(); f.close()",
            _fs.CanonicalWriteLockPath }) start.ArgumentList.Add(arg);
        using var holder = System.Diagnostics.Process.Start(start)!;
        var errors = holder.StandardError.ReadToEndAsync();
        Assert.Equal("held", await holder.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(8)));
        var finalization = _fs.AcquireOriginalBoundFinalizationLeaseAsync(generation, null);
        var timer = System.Diagnostics.Stopwatch.StartNew();
        bool endedBeforeRelease = false;
        Exception? failure = null;
        try
        {
            await Task.WhenAny(finalization, Task.Delay(TimeSpan.FromSeconds(14)));
            endedBeforeRelease = finalization.IsCompleted;
        }
        finally
        {
            if (!holder.HasExited) await holder.StandardInput.WriteLineAsync("release");
            await holder.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(holder.ExitCode == 0, await errors);
            try
            {
                await using var lease = await finalization.WaitAsync(TimeSpan.FromSeconds(25));
                Assert.True(lease.IsActive && _fs.IsCurrentSessionGeneration(lease, generation));
                Assert.True(lease.MainAdmission!.SharesAccess(original));
            }
            catch (Exception error) { failure = error; }
        }
        Assert.Equal(generationBytes, File.ReadAllBytes(_fs.SessionGenerationPath));
        Assert.True(!endedBeforeRelease && timer.Elapsed.TotalSeconds >= 13.8 && failure == null,
            $"Disposed-head finalization ended before release={endedBeforeRelease}: {failure}");
    }

    private static async Task<string> GetOrCreateSessionGenerationAsync(FileSystemManager fs)
    {
        await using var writeLease = await fs.AcquireCanonicalWriteLeaseAsync();
        return fs.GetOrCreateSessionGeneration(writeLease);
    }

    private static async Task SeedPristineResourceStateAsync(FileSystemManager fs)
    {
        var resources = ResourceBootstrapStateBuilder.BuildPristine();
        Assert.True(resources.IsValid, string.Join("; ", resources.Issues.Select(issue => issue.Code)));

        await fs.WriteFileAtomicAsync(
            ResourceMaterializationContract.DefinitionsPath,
            resources.Definitions!.ToCanonicalJson());
        await fs.WriteFileAtomicAsync(
            ResourceMaterializationContract.StatePath,
            resources.State!.ToCanonicalJson());
        await fs.WriteFileAtomicAsync(
            ResourceMaterializationContract.HistoryPath,
            resources.History!.ToCanonicalJson());
        var authority = await CanonicalResourceOwnerAuthorityComposer.ComposeAsync(
            resources.Definitions,
            fs.ReadFileAsync,
            resources.State,
            resources.History,
            CanonicalResourceOwnerAuthorityPurpose.FinalAfterImage);
        Assert.True(
            authority.IsValid,
            string.Join("; ", authority.Issues.Select(issue => issue.Code)));
        await fs.WriteFileAtomicAsync(
            CanonicalResourceOwnerAuthorityComposer.AuthorityPath,
            authority.CanonicalAuthorityJson!);
    }

    // Explicit out-of-band change in an owned fixture only; this does not
    // authorize mutation of a running game's data in production.
    private void InjectExternalGenerationChange() =>
        File.WriteAllText(_fs.SessionGenerationPath,
            System.Text.Json.JsonSerializer.Serialize(new { schemaVersion=1,generationId=Guid.NewGuid().ToString("N") }));

    public void Dispose()
    {
        if (Directory.Exists(_rootPath))
            Directory.Delete(_rootPath, recursive: true);
    }
}
