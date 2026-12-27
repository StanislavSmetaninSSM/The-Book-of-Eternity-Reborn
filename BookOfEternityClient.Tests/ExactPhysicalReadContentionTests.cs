using System.Diagnostics;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services;
using BookOfEternityClient.Models;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class ExactPhysicalReadContentionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProtectedReadRetainsOriginalAcrossIndependentHold(bool replace)
    {
        if (!OperatingSystem.IsLinux()) return;
        var root = Directory.CreateTempSubdirectory("boe-protected-read-wait-");
        try
        {
            var file = Path.Combine(root.FullName, "original.bin");
            byte[] source = [0x55, 0x42, 0x45];
            await File.WriteAllBytesAsync(file, source);
            var opened = 0;
            var fs = new FileSystemManager(root.FullName, NullLogger<FileSystemManager>.Instance,
                PhysicalLoadTransactionOperations.Instance, new FileSystemManagerHooks
                {
                    AfterExactPhysicalReadInitialValidationAsync = path =>
                    {
                        Assert.Equal(file, path);
                        Interlocked.Increment(ref opened);
                        return Task.CompletedTask;
                    }
                });
            var start = new ProcessStartInfo("python3")
            {
                UseShellExecute = false, RedirectStandardInput = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            foreach (var arg in new[] { "-c",
                "import fcntl,sys; f=open(sys.argv[1],'rb'); fcntl.flock(f,fcntl.LOCK_EX); print('held',flush=True); sys.stdin.readline()", file })
                start.ArgumentList.Add(arg);
            using var holder = Process.Start(start)!;
            var holderErrors = holder.StandardError.ReadToEndAsync();
            Task<byte[]>? pending = null;
            try
            {
                Assert.Equal("held", await holder.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5)));
                var conflict = Assert.ThrowsAny<IOException>(() =>
                {
                    using var other = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read);
                });
                Assert.True(OrdinaryContentionWait.IsSharingFailure(conflict));
                pending = Task.Run(async () =>
                {
                    var read = fs.OpenExactPhysicalReadFile(file, "Original protected read fixture")
                        ?? throw new InvalidDataException("The original read was absent.");
                    await using (read)
                    {
                        try
                        {
                            using var buffer = new MemoryStream();
                            await read.Stream.CopyToAsync(buffer);
                            read.Complete();
                            return buffer.ToArray();
                        }
                        catch { read.Abandon(); throw; }
                    }
                });
                await Task.Delay(TimeSpan.FromSeconds(3.2));
                if (pending.IsCompleted)
                {
                    var error = await Record.ExceptionAsync(async () => { await pending; });
                    Assert.Fail($"The verified independent hold is still active but the protected read completed: {error}");
                }
                Assert.Equal(0, Volatile.Read(ref opened));
                if (replace)
                {
                    var replacement = file + ".replacement";
                    await File.WriteAllBytesAsync(replacement, source);
                    File.Move(replacement, file, overwrite: true);
                    await Assert.ThrowsAsync<InvalidDataException>(() => pending.WaitAsync(TimeSpan.FromSeconds(8)));
                    Assert.Equal(0, Volatile.Read(ref opened));
                    Assert.False(holder.HasExited);
                }
                else
                {
                    await holder.StandardInput.WriteLineAsync("release");
                    await holder.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                    Assert.True(holder.ExitCode == 0, await holderErrors);
                    Assert.Equal(source, await pending.WaitAsync(TimeSpan.FromSeconds(8)));
                    Assert.Equal(1, Volatile.Read(ref opened));
                }
                Assert.Equal(source, await File.ReadAllBytesAsync(file));
            }
            finally
            {
                if (!holder.HasExited)
                {
                    holder.StandardInput.Close();
                    await holder.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                }
                if (pending != null)
                    await Record.ExceptionAsync(async () => { await pending.WaitAsync(TimeSpan.FromSeconds(8)); });
            }
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task ProtectedReadDoesNotReplayARealSharingShapedPostOpenFailure()
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsWindows()) return;
        var root = Directory.CreateTempSubdirectory("boe-protected-read-post-open-");
        try
        {
            var file = Path.Combine(root.FullName, "original.bin");
            var other = Path.Combine(root.FullName, "other.bin");
            await File.WriteAllBytesAsync(file, [1, 2]);
            await File.WriteAllBytesAsync(other, [3, 4]);
            using var hold = File.Open(other, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            var callbackCount = 0;
            var fs = new FileSystemManager(root.FullName, NullLogger<FileSystemManager>.Instance,
                PhysicalLoadTransactionOperations.Instance, new FileSystemManagerHooks
                {
                    AfterExactPhysicalReadInitialValidationAsync = _ =>
                    {
                        Interlocked.Increment(ref callbackCount);
                        using var unrelated = File.Open(other, FileMode.Open, FileAccess.Read, FileShare.Read);
                        return Task.CompletedTask;
                    }
                });
            var error = Assert.ThrowsAny<IOException>(() => fs.OpenExactPhysicalReadFile(file, "Post-open original"));
            Assert.True(OrdinaryContentionWait.IsSharingFailure(error));
            Assert.Equal(1, callbackCount);
            Assert.Equal(new byte[] { 1, 2 }, await File.ReadAllBytesAsync(file));
        }
        finally { root.Delete(true); }
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task ActualSaveListingUsesOriginalReadAndDoesNotReplayPostOpen(bool legacy, bool postOpenFailure)
    {
        if (!OperatingSystem.IsLinux()) return;
        var root = Directory.CreateTempSubdirectory("boe-protected-list-wait-");
        try
        {
            var seed = new FileSystemManager(root.FullName, NullLogger<FileSystemManager>.Instance);
            var state = PortableSaveFixture.Seed(seed);
            var producer = new SaveLoadService(seed, state, NullLogger<SaveLoadService>.Instance);
            Assert.True(await producer.SaveGameAsync("protected-list", "exact read"));
            var archive = Assert.Single(Directory.GetFiles(seed.ResolvePath("saves/manual_saves"), "*.zip"));
            var relative = Path.GetRelativePath(seed.GameSessionPath, archive).Replace('\\', '/');
            var before = await File.ReadAllBytesAsync(archive);
            var unrelated = Path.Combine(root.FullName, "other.bin");
            await File.WriteAllBytesAsync(unrelated, [3, 4]);
            var opened = 0;
            Task OnOpened()
            {
                Interlocked.Increment(ref opened);
                if (postOpenFailure)
                {
                    using var other = File.Open(unrelated, FileMode.Open, FileAccess.Read, FileShare.Read);
                }
                return Task.CompletedTask;
            }
            var fs = new FileSystemManager(root.FullName, NullLogger<FileSystemManager>.Instance,
                PhysicalLoadTransactionOperations.Instance, new FileSystemManagerHooks
                {
                    AfterExactPhysicalReadInitialValidationAsync = path => path == archive ? OnOpened() : Task.CompletedTask,
                    AfterCanonicalReadInitialValidationAsync = path => path == relative ? OnOpened() : Task.CompletedTask
                });
            var reader = new SaveLoadService(fs, state, NullLogger<SaveLoadService>.Instance);
            using var holder = File.Open(postOpenFailure ? unrelated : archive,
                FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            List<SaveInfo>? listed = null;
            await using var lease = await fs.AcquireCanonicalWriteLeaseAsync();
            var pulses = 0;
            var validations = 0;
            lease.OriginalCommandSharingWait = () => { Interlocked.Increment(ref pulses); return Task.CompletedTask; };
            lease.ValidateOriginalCommandWait = () => Interlocked.Increment(ref validations);
            async Task List()
            {
                Assert.Equal(!legacy, fs.UsesTrustedLocalWriter(lease, "saves/manual_saves"));
                listed = await reader.GetAvailableSavesAsync(lease);
            }
            var pending = legacy ? fs.RunLegacyStorageRecoveryAsync(lease, List) : List();
            if (!postOpenFailure)
            {
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(3.2));
                    Assert.False(pending.IsCompleted);
                    Assert.Equal(0, Volatile.Read(ref opened));
                    Assert.True(Volatile.Read(ref pulses) >= 2);
                    Assert.True(Volatile.Read(ref validations) >= 2);
                }
                finally { holder.Dispose(); }
            }
            await pending.WaitAsync(TimeSpan.FromSeconds(25));
            Assert.NotNull(listed);
            Assert.Equal(1, Volatile.Read(ref opened));
            if (postOpenFailure) Assert.Empty(listed!);
            else Assert.Equal("protected-list", Assert.Single(listed!).Metadata?.SaveName);
            Assert.Equal(before, await File.ReadAllBytesAsync(archive));
        }
        finally { root.Delete(true); }
    }


    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ActualSaveListingCancellationDoesNotSkipArchiveOrRetainLease(bool legacy)
    {
        if (!OperatingSystem.IsLinux()) return;
        var root = Directory.CreateTempSubdirectory("boe-protected-list-cancel-");
        try
        {
            var seed = new FileSystemManager(root.FullName, NullLogger<FileSystemManager>.Instance);
            var state = PortableSaveFixture.Seed(seed);
            var producer = new SaveLoadService(seed, state, NullLogger<SaveLoadService>.Instance);
            Assert.True(await producer.SaveGameAsync("cancel-list", "original archive"));
            var archive = Assert.Single(Directory.GetFiles(seed.ResolvePath("saves/manual_saves"), "*.zip"));
            var relative = Path.GetRelativePath(seed.GameSessionPath, archive).Replace('\\', '/');
            var before = await File.ReadAllBytesAsync(archive);
            var opened = 0;
            var fs = new FileSystemManager(root.FullName, NullLogger<FileSystemManager>.Instance,
                PhysicalLoadTransactionOperations.Instance, new FileSystemManagerHooks
                {
                    AfterExactPhysicalReadInitialValidationAsync = path =>
                    {
                        if (path == archive) Interlocked.Increment(ref opened);
                        return Task.CompletedTask;
                    },
                    AfterCanonicalReadInitialValidationAsync = path =>
                    {
                        if (path == relative) Interlocked.Increment(ref opened);
                        return Task.CompletedTask;
                    }
                });
            var logger = new PortableSaveFixture.CaptureLogger();
            var reader = new SaveLoadService(fs, state, logger);
            using var cancellation = new CancellationTokenSource();
            using var holder = File.Open(archive, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            await using (var lease = await fs.AcquireCanonicalWriteLeaseAsync())
            {
                var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                lease.OriginalCommandSharingWait = () => { reached.TrySetResult(); return Task.CompletedTask; };
                async Task List()
                {
                    Assert.Equal(!legacy, fs.UsesTrustedLocalWriter(lease, "saves/manual_saves"));
                    _ = await reader.GetAvailableSavesAsync(lease, cancellationToken: cancellation.Token);
                }
                var pending = legacy ? fs.RunLegacyStorageRecoveryAsync(lease, List) : List();
                try
                {
                    await reached.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    cancellation.Cancel();
                    await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.WaitAsync(TimeSpan.FromSeconds(3)));
                    Assert.Equal(0, Volatile.Read(ref opened));
                    Assert.Empty(logger.Errors);
                    var busy = Assert.ThrowsAny<IOException>(() =>
                    {
                        using var other = File.Open(archive, FileMode.Open, FileAccess.Read, FileShare.Read);
                    });
                    Assert.True(OrdinaryContentionWait.IsSharingFailure(busy));
                }
                finally
                {
                    cancellation.Cancel();
                    if (!pending.IsCompleted)
                    {
                        holder.Dispose();
                        await Record.ExceptionAsync(() => pending.WaitAsync(TimeSpan.FromSeconds(15)));
                    }
                }
            }
            using (var admissionBudget = new CancellationTokenSource(TimeSpan.FromSeconds(5)))
            await using (var another = await fs.AcquireCanonicalWriteLeaseAsync(cancellationToken: admissionBudget.Token))
            {
                Assert.Equal(0, Volatile.Read(ref opened));
                Assert.False(holder.SafeFileHandle.IsClosed);
            }
            holder.Dispose();
            Assert.Equal(before, await File.ReadAllBytesAsync(archive));
            Assert.Equal("cancel-list", Assert.Single(await reader.GetAvailableSavesAsync()).Metadata?.SaveName);
            Assert.Equal(1, Volatile.Read(ref opened));
            Assert.Empty(logger.Errors);
        }
        finally { root.Delete(true); }
    }


    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OrdinaryCanonicalStreamRefusesOriginalNameLossDuringVerifiedHold(bool replace)
    {
        if (!OperatingSystem.IsLinux()) return;
        var root = Directory.CreateTempSubdirectory("boe-ordinary-stream-identity-");
        try
        {
            const string relative = "game_state/world/original_stream.bin";
            byte[] bytes = [0x41, 0x42, 0x43];
            var fs = new FileSystemManager(root.FullName, NullLogger<FileSystemManager>.Instance);
            fs.EnsureDirectoryStructure();
            await fs.WriteFileAtomicBytesAsync(relative, bytes);
            var path = fs.ResolvePath(relative);
            var displaced = Path.Combine(root.FullName, "retained-held-original.bin");
            await using var lease = await fs.AcquireCanonicalWriteLeaseAsync();
            var start = new ProcessStartInfo("python3")
            {
                UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            foreach (var arg in new[] { "-c",
                "import fcntl,sys; f=open(sys.argv[1],'rb'); fcntl.flock(f,fcntl.LOCK_EX); print('held',flush=True); sys.stdin.readline()", path })
                start.ArgumentList.Add(arg);
            using var holder = Process.Start(start)!;
            var holderErrors = holder.StandardError.ReadToEndAsync();
            var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            lease.OriginalCommandSharingWait = () => { reached.TrySetResult(); return Task.CompletedTask; };
            Task<byte[]?>? pending = null;
            try
            {
                Assert.Equal("held", await holder.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5)));
                var busy = Assert.ThrowsAny<IOException>(() =>
                {
                    using var original = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                });
                Assert.True(OrdinaryContentionWait.IsSharingFailure(busy));
                pending = Task.Run(async () =>
                {
                    var opened = await fs.OpenOrdinaryReadFileAsync(lease, relative, waitForExactSharing: true);
                    if (opened == null) return null;
                    await using (opened)
                    {
                        try
                        {
                            using var buffer = new MemoryStream();
                            await opened.Stream.CopyToAsync(buffer);
                            opened.Complete();
                            return buffer.ToArray();
                        }
                        catch { opened.Abandon(); throw; }
                    }
                });
                await reached.Task.WaitAsync(TimeSpan.FromSeconds(5));
                await Task.Delay(TimeSpan.FromSeconds(3.2));
                Assert.False(pending.IsCompleted);
                File.Move(path, displaced);
                if (replace)
                {
                    // The held object remains named at displaced; these same
                    // bytes inhabit a new, demonstrably unoccupied file.
                    await File.WriteAllBytesAsync(path, bytes);
                    Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
                }
                else Assert.False(File.Exists(path));
                var oldBusy = Assert.ThrowsAny<IOException>(() =>
                {
                    using var original = File.Open(displaced, FileMode.Open, FileAccess.Read, FileShare.Read);
                });
                Assert.True(OrdinaryContentionWait.IsSharingFailure(oldBusy));
                await Assert.ThrowsAsync<InvalidDataException>(() => pending.WaitAsync(TimeSpan.FromSeconds(8)));
                Assert.False(holder.HasExited);
            }
            finally
            {
                if (!holder.HasExited)
                {
                    holder.StandardInput.Close();
                    await holder.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                }
                Assert.True(holder.ExitCode == 0, await holderErrors);
                if (pending != null)
                    await Record.ExceptionAsync(async () => { await pending.WaitAsync(TimeSpan.FromSeconds(8)); });
            }
            Assert.Equal(bytes, await File.ReadAllBytesAsync(displaced));
            if (replace) Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
            else Assert.False(File.Exists(path));
        }
        finally { root.Delete(true); }
    }


    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task LeasedMaterializedSnapshotRefusesOriginalNameLossAfterActualConstructorFault(bool synchronous, bool replace) =>
        MaterializedSnapshotRefusesOriginalNameLoss(synchronous, replace, legacy: false);

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task LegacyProtectedMaterializedSnapshotRefusesOriginalNameLossAfterActualConstructorFault(bool synchronous, bool replace) =>
        MaterializedSnapshotRefusesOriginalNameLoss(synchronous, replace, legacy: true);

    private async Task MaterializedSnapshotRefusesOriginalNameLoss(bool synchronous, bool replace, bool legacy)
    {
        if (!OperatingSystem.IsLinux()) return;
        var root = Directory.CreateTempSubdirectory("boe-materialized-snapshot-identity-");
        try
        {
            const string relative = "game_state/world/original_snapshot.bin";
            byte[] bytes = [0x51, 0x52, 0x53];
            var reads = new CanonicalReadActivityAccumulator();
            var timings = new OperationTimingAccumulator();
            var fs = new FileSystemManager(root.FullName, NullLogger<FileSystemManager>.Instance,
                PhysicalLoadTransactionOperations.Instance, new FileSystemManagerHooks
                { PassiveCanonicalReads = reads, PassiveOperationTimings = timings });
            fs.EnsureDirectoryStructure();
            await fs.WriteFileAtomicBytesAsync(relative, bytes);
            var path = fs.ResolvePath(relative);
            var displaced = Path.Combine(root.FullName, "retained-held-snapshot.bin");
            await using var lease = await fs.AcquireCanonicalWriteLeaseAsync();
            fs.GetOrCreateSessionGeneration(lease);
            using var window = timings.StartWindow();
            using var observed = reads.BeginObservation(fs, window);
            var start = new ProcessStartInfo("python3")
            {
                UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            foreach (var arg in new[] { "-c",
                "import fcntl,sys; f=open(sys.argv[1],'rb'); fcntl.flock(f,fcntl.LOCK_EX); print('held',flush=True); sys.stdin.readline()", path })
                start.ArgumentList.Add(arg);
            using var holder = Process.Start(start)!;
            var holderErrors = holder.StandardError.ReadToEndAsync();
            Task<byte[]?>? pending = null;
            try
            {
                Assert.Equal("held", await holder.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5)));
                var busy = Assert.ThrowsAny<IOException>(() =>
                {
                    using var original = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                });
                Assert.True(OrdinaryContentionWait.IsSharingFailure(busy));
                pending = Task.Run(async () =>
                {
                    if (!legacy)
                    {
                        Assert.True(fs.UsesTrustedLocalWriter(lease, relative));
                        return synchronous ? fs.ReadFileBytesSync(lease, relative) : await fs.ReadFileBytesAsync(lease, relative);
                    }
                    byte[]? content = null;
                    await fs.RunLegacyStorageRecoveryAsync(lease, async () =>
                    {
                        Assert.False(fs.UsesTrustedLocalWriter(lease, relative));
                        content = synchronous ? fs.ReadFileBytesSync(lease, relative) : await fs.ReadFileBytesAsync(lease, relative);
                    });
                    return content;
                });
                // Use existing passive per-source fault evidence, not a new
                // game hook or an assumption based only on the holder's age.
                var deadline = Stopwatch.StartNew();
                while (!observed.Capture().Events.Any(row => row.Path == relative &&
                    row.Kind == CanonicalReadEventKind.Fault && row.Fault?.StartsWith("IOException:", StringComparison.Ordinal) == true))
                {
                    Assert.False(pending.IsCompleted, "Original snapshot returned before actual constructor contention was observed.");
                    Assert.True(deadline.Elapsed < TimeSpan.FromSeconds(5), "No actual original constructor fault recorded.");
                    await Task.Delay(50);
                }
                Assert.False(pending.IsCompleted);
                File.Move(path, displaced);
                if (replace)
                {
                    await File.WriteAllBytesAsync(path, bytes);
                    Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
                }
                else Assert.False(File.Exists(path));
                var oldBusy = Assert.ThrowsAny<IOException>(() =>
                {
                    using var original = File.Open(displaced, FileMode.Open, FileAccess.Read, FileShare.Read);
                });
                Assert.True(OrdinaryContentionWait.IsSharingFailure(oldBusy));
                await Assert.ThrowsAsync<InvalidDataException>(() => pending.WaitAsync(TimeSpan.FromSeconds(8)));
                Assert.False(holder.HasExited);
                observed.CloseCapture();
                var evidence = observed.Capture();
                Assert.True(evidence.Available, evidence.Fault);
                Assert.DoesNotContain(evidence.Events, row => row.Path == relative &&
                    row.Kind is CanonicalReadEventKind.PhysicalAbsence or CanonicalReadEventKind.PhysicalSnapshot);
            }
            finally
            {
                if (!holder.HasExited)
                {
                    holder.StandardInput.Close();
                    await holder.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                }
                Assert.True(holder.ExitCode == 0, await holderErrors);
                if (pending != null)
                    await Record.ExceptionAsync(async () => { await pending.WaitAsync(TimeSpan.FromSeconds(8)); });
            }
            Assert.Equal(bytes, await File.ReadAllBytesAsync(displaced));
            if (replace) Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
            else Assert.False(File.Exists(path));
        }
        finally { root.Delete(true); }
    }


    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OrdinaryMutationCannotUseAbsentOrReplacedHeldBeforeImage(bool replace)
    {
        if (!OperatingSystem.IsLinux()) return;
        var root = Directory.CreateTempSubdirectory("boe-before-image-original-hold-");
        try
        {
            const string relative = "game_state/world/original_mutation.txt";
            var seed = new FileSystemManager(root.FullName, NullLogger<FileSystemManager>.Instance);
            seed.EnsureDirectoryStructure();
            await seed.WriteFileAtomicAsync(relative, "исходные данные");
            var target = seed.ResolvePath(relative);
            var before = await File.ReadAllBytesAsync(target);
            var displaced = Path.Combine(root.FullName, "displaced-original.txt");
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var proceed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            int reads = 0, intents = 0, effects = 0;
            var fs = new FileSystemManager(root.FullName, NullLogger<FileSystemManager>.Instance,
                PhysicalLoadTransactionOperations.Instance, new FileSystemManagerHooks
                {
                    BeforeCanonicalReadOpenAsync = path =>
                    {
                        if (path == relative && Interlocked.Increment(ref reads) == 2)
                        {
                            entered.TrySetResult();
                            return proceed.Task;
                        }
                        return Task.CompletedTask;
                    },
                    LocalPublicationObserver = (phase, _) =>
                    {
                        if (phase == TrustedLocalPublicationPhase.IntentPublished) Interlocked.Increment(ref intents);
                        if (phase is TrustedLocalPublicationPhase.MemberPublished or TrustedLocalPublicationPhase.Committed)
                            Interlocked.Increment(ref effects);
                    }
                });
            var start = new ProcessStartInfo("python3")
                { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var arg in new[] { "-c",
                "import fcntl,sys; f=open(sys.argv[1],'rb'); fcntl.flock(f,fcntl.LOCK_EX); print('held',flush=True); sys.stdin.readline()", target })
                start.ArgumentList.Add(arg);
            using var holder = Process.Start(start)!;
            Task? mutation = null;
            try
            {
                Assert.Equal("held", await holder.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5)));
                var busy = Assert.ThrowsAny<IOException>(() =>
                {
                    using var other = File.Open(target, FileMode.Open, FileAccess.Read, FileShare.Read);
                });
                Assert.True(OrdinaryContentionWait.IsSharingFailure(busy));
                mutation = Task.Run(() => fs.WriteFileAtomicAsync(relative, "новые данные"));
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(8));
                Assert.False(mutation.IsCompleted);
                Assert.Equal(0, Volatile.Read(ref intents));
                Assert.Equal(0, Volatile.Read(ref effects));
                File.Move(target, displaced);
                if (replace) await File.WriteAllBytesAsync(target, before);
                var displacedBusy = Assert.ThrowsAny<IOException>(() =>
                {
                    using var other = File.Open(displaced, FileMode.Open, FileAccess.Read, FileShare.Read);
                });
                Assert.True(OrdinaryContentionWait.IsSharingFailure(displacedBusy));
                proceed.TrySetResult();
                await Assert.ThrowsAsync<InvalidDataException>(() => mutation.WaitAsync(TimeSpan.FromSeconds(8)));
                Assert.False(holder.HasExited);
                Assert.Equal(0, Volatile.Read(ref intents));
                Assert.Equal(0, Volatile.Read(ref effects));
                if (replace) Assert.Equal(before, await File.ReadAllBytesAsync(target));
                else Assert.False(File.Exists(target));
                await holder.StandardInput.WriteLineAsync("release");
                await holder.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                Assert.Equal(0, holder.ExitCode);
                Assert.Equal(before, await File.ReadAllBytesAsync(displaced));
            }
            finally
            {
                proceed.TrySetResult();
                if (!holder.HasExited)
                {
                    holder.StandardInput.Close();
                    await holder.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                }
                if (mutation != null) await Record.ExceptionAsync(() => mutation.WaitAsync(TimeSpan.FromSeconds(8)));
            }
        }
        finally { root.Delete(true); }
    }

}
