using System.Diagnostics;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class OrdinaryContentionWaitTests
{
    [Fact]
    public async Task CanonicalOpeningWaitDoesNotLetLaterReaderOvertakeOriginalWriter()
    {
        if (!OperatingSystem.IsLinux()) return;
        var folder = Directory.CreateTempSubdirectory("boe-canonical-opening-fairness-");
        try
        {
            var seed = new FileSystemManager(folder.FullName, NullLogger<FileSystemManager>.Instance);
            seed.EnsureDirectoryStructure();
            await using (var lease = await seed.AcquireCanonicalWriteLeaseAsync())
                _ = seed.GetOrCreateSessionGeneration(lease);
            var path = seed.CanonicalWriteLockPath;
            var start = new ProcessStartInfo("python3")
            {
                UseShellExecute = false, RedirectStandardInput = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            foreach (var arg in new[] { "-c",
                "import fcntl,sys; f=open(sys.argv[1],'r+b'); fcntl.flock(f,fcntl.LOCK_EX); print('held',flush=True); sys.stdin.readline(); f.close()",
                path }) start.ArgumentList.Add(arg);
            using var holder = Process.Start(start)!;
            var errors = holder.StandardError.ReadToEndAsync();
            var conflict = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var continueOriginalWait = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var readerStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var order = new System.Collections.Concurrent.ConcurrentQueue<string>();
            var writer = new FileSystemManager(folder.FullName, NullLogger<FileSystemManager>.Instance);
            var reader = new FileSystemManager(folder.FullName, NullLogger<FileSystemManager>.Instance);
            Task? writing = null, reading = null;
            try
            {
                Assert.Equal("held", await holder.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(4)));
                writing = Task.Run(async () =>
                {
                    await using var lease = await writer.AcquireBoundLaunchWriteLeaseAsync(
                        CanonicalWritePurpose.SessionMutation, () =>
                        {
                            conflict.TrySetResult();
                            return continueOriginalWait.Task;
                        }, cancellation.Token);
                    order.Enqueue("writer");
                    Assert.True(lease.IsActive);
                });
                await conflict.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.False(writing.IsCompleted);
                // Free the exact held lock after the original's real sharing
                // refusal. A later normal reader must not overtake the original
                // just because the original is waiting before its next open.
                await holder.StandardInput.WriteLineAsync("release");
                await holder.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(4));
                Assert.True(holder.ExitCode == 0, await errors);
                reading = Task.Run(async () =>
                {
                    readerStarted.TrySetResult();
                    await using var lease = await reader.AcquireCanonicalWriteLeaseAsync(
                        CanonicalWritePurpose.PublicationReadQuiescence, cancellation.Token);
                    order.Enqueue("reader");
                    Assert.True(lease.IsActive);
                });
                await readerStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));
                await Task.WhenAny(reading, Task.Delay(TimeSpan.FromSeconds(2)));
                continueOriginalWait.TrySetResult();
                await Task.WhenAll(writing, reading).WaitAsync(TimeSpan.FromSeconds(10));
                Assert.Equal(new[] { "writer", "reader" }, order.ToArray());
            }
            finally
            {
                continueOriginalWait.TrySetResult();
                cancellation.Cancel();
                if (!holder.HasExited)
                {
                    holder.StandardInput.Close();
                    await holder.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(4));
                }
                if (writing is { IsCompleted: false }) await Record.ExceptionAsync(() => writing.WaitAsync(TimeSpan.FromSeconds(4)));
                if (reading is { IsCompleted: false }) await Record.ExceptionAsync(() => reading.WaitAsync(TimeSpan.FromSeconds(4)));
            }
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public async Task CanonicalPhysicalWaitRefusesSameNameReplacementOfOccupiedOriginal()
    {
        Assert.True(OperatingSystem.IsLinux(), "Independent flock replacement control requires Linux.");
        var folder = Directory.CreateTempSubdirectory("boe-canonical-physical-identity-");
        try
        {
            var manager = new FileSystemManager(folder.FullName, NullLogger<FileSystemManager>.Instance);
            manager.EnsureDirectoryStructure();
            await using (var lease = await manager.AcquireCanonicalWriteLeaseAsync())
                _ = manager.GetOrCreateSessionGeneration(lease);
            var path = manager.CanonicalWriteLockPath;
            var displaced = path + ".fixture-displaced";
            var original = File.ReadAllBytes(path);
            var expectedIdentity = TrustedLocalFileScope.ProbeWithIdentity(path).Identity;
            Assert.NotNull(expectedIdentity);
            var start = new ProcessStartInfo("python3")
            {
                UseShellExecute = false, RedirectStandardInput = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            foreach (var arg in new[] { "-c",
                "import fcntl,sys; f=open(sys.argv[1],'r+b'); fcntl.flock(f,fcntl.LOCK_EX); print('held',flush=True); sys.stdin.readline(); f.close()",
                path }) start.ArgumentList.Add(arg);
            using var holder = Process.Start(start)!;
            var errors = holder.StandardError.ReadToEndAsync();
            var busy = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var proceed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            int admitted = 0;
            Task? waiting = null;
            try
            {
                Assert.Equal("held", await holder.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(4)));
                waiting = Task.Run(async () =>
                {
                    await using var lease = await manager.AcquireBoundLaunchWriteLeaseAsync(
                        CanonicalWritePurpose.SessionMutation, () =>
                        {
                            busy.TrySetResult();
                            return proceed.Task;
                        }, cancellation.Token);
                    Interlocked.Increment(ref admitted);
                    Assert.True(lease.IsActive);
                });
                await busy.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.False(waiting.IsCompleted);
                File.Move(path, displaced);
                File.WriteAllBytes(path, original);
                var replacementIdentity = TrustedLocalFileScope.ProbeWithIdentity(path).Identity;
                Assert.NotNull(replacementIdentity);
                Assert.NotEqual(expectedIdentity, replacementIdentity);
                Assert.Equal(expectedIdentity, TrustedLocalFileScope.ProbeWithIdentity(displaced).Identity);
                using (var replacement = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    Assert.True(replacement.CanRead);
                proceed.TrySetResult();
                var failure = await Record.ExceptionAsync(() => waiting.WaitAsync(TimeSpan.FromSeconds(7)));
                Assert.True(!holder.HasExited);
                Assert.Equal(0, admitted);
                Assert.IsType<InvalidDataException>(failure);
                Assert.Equal(original, File.ReadAllBytes(path));
                Assert.Equal(replacementIdentity, TrustedLocalFileScope.ProbeWithIdentity(path).Identity);
                Assert.Equal(expectedIdentity, TrustedLocalFileScope.ProbeWithIdentity(displaced).Identity);
            }
            finally
            {
                proceed.TrySetResult();
                cancellation.Cancel();
                if (!holder.HasExited) await holder.StandardInput.WriteLineAsync("release");
                await holder.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(4));
                Assert.True(holder.ExitCode == 0, await errors);
                if (waiting != null)
                {
                    try { await waiting.WaitAsync(TimeSpan.FromSeconds(4)); }
                    catch (Exception) { /* Test oracle above retains the outcome. */ }
                }
            }
            // A later independent operation can acquire the now-current file;
            // the dismissed original is not repeated or granted a replacement.
            await using var fresh = await manager.AcquireCanonicalWriteLeaseAsync();
            Assert.True(fresh.IsActive);
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public async Task CanonicalOpeningGateCancellationReleasesOnlyOriginalGate()
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsWindows()) return;
        var folder = Directory.CreateTempSubdirectory("boe-canonical-opening-cancel-");
        try
        {
            var files = new FileSystemManager(folder.FullName, NullLogger<FileSystemManager>.Instance);
            files.EnsureDirectoryStructure();
            await using (var lease = await files.AcquireCanonicalWriteLeaseAsync())
                _ = files.GetOrCreateSessionGeneration(lease);
            var sharing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            using (var originalHolder = new FileStream(files.CanonicalWriteLockPath,
                FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var pending = Task.Run(async () =>
                {
                    await using var lease = await files.AcquireBoundLaunchWriteLeaseAsync(
                        CanonicalWritePurpose.SessionMutation, () =>
                        { sharing.TrySetResult(); return Task.CompletedTask; }, cancellation.Token);
                });
                await sharing.Task.WaitAsync(TimeSpan.FromSeconds(3));
                var gateBusy = Assert.ThrowsAny<IOException>(() =>
                {
                    using var other = new FileStream(files.CanonicalOpeningLockPath,
                        FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                });
                Assert.True(OrdinaryContentionWait.IsSharingFailure(gateBusy));
                cancellation.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.WaitAsync(TimeSpan.FromSeconds(4)));
                // Cancellation retires only the original opening gate. The
                // independent already-held canonical descriptor remains valid.
                using var freeGate = new FileStream(files.CanonicalOpeningLockPath,
                    FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                var canonicalBusy = Assert.ThrowsAny<IOException>(() =>
                {
                    using var other = new FileStream(files.CanonicalWriteLockPath,
                        FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                });
                Assert.True(OrdinaryContentionWait.IsSharingFailure(canonicalBusy));
            }
            await using var later = await files.AcquireCanonicalWriteLeaseAsync();
            Assert.True(later.IsActive);
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public async Task CanonicalOpeningGateOneShotRefusesBeforePhysicalLease()
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsWindows()) return;
        var folder = Directory.CreateTempSubdirectory("boe-canonical-opening-one-shot-");
        try
        {
            var files = new FileSystemManager(folder.FullName, NullLogger<FileSystemManager>.Instance);
            files.EnsureDirectoryStructure();
            await using (var lease = await files.AcquireCanonicalWriteLeaseAsync())
                _ = files.GetOrCreateSessionGeneration(lease);
            using (var heldGate = new FileStream(files.CanonicalOpeningLockPath,
                FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                // The independent existing canonical lock is free. A gate
                // conflict is an acquisition deferral, not a granted physical lease.
                await Assert.ThrowsAsync<IdleDaemonBootstrapBusyException>(async () =>
                { await using var unintended = await files.AcquireIdleDaemonBootstrapLeaseAsync(); });
                using var otherwiseFreeCanonical = new FileStream(files.CanonicalWriteLockPath,
                    FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            }
            await using var later = await files.AcquireIdleDaemonBootstrapLeaseAsync();
            Assert.True(later.IsActive);
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public async Task CanonicalOpeningGateIndependentProcessExitDoesNotLeaveStaleIntent()
    {
        if (!OperatingSystem.IsLinux()) return;
        var folder = Directory.CreateTempSubdirectory("boe-canonical-opening-process-exit-");
        try
        {
            var files = new FileSystemManager(folder.FullName, NullLogger<FileSystemManager>.Instance);
            files.EnsureDirectoryStructure();
            await using (var lease = await files.AcquireCanonicalWriteLeaseAsync())
                _ = files.GetOrCreateSessionGeneration(lease);
            var start = new ProcessStartInfo("python3")
            {
                UseShellExecute = false, RedirectStandardInput = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            foreach (var arg in new[] { "-c",
                "import fcntl,sys,os; f=open(sys.argv[1],'r+b'); fcntl.flock(f,fcntl.LOCK_EX); print('held',flush=True); sys.stdin.readline(); os._exit(0)",
                files.CanonicalOpeningLockPath }) start.ArgumentList.Add(arg);
            using var holder = Process.Start(start)!;
            var errors = holder.StandardError.ReadToEndAsync();
            using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            var sharing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Task? pending = null;
            try
            {
                Assert.Equal("held", await holder.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(4)));
                pending = Task.Run(async () =>
                {
                    await using var lease = await files.AcquireBoundLaunchWriteLeaseAsync(
                        CanonicalWritePurpose.SessionMutation, () =>
                        { sharing.TrySetResult(); return Task.CompletedTask; }, cancellation.Token);
                    Assert.True(lease.IsActive);
                });
                await sharing.Task.WaitAsync(TimeSpan.FromSeconds(3));
                Assert.False(pending.IsCompleted);
                await holder.StandardInput.WriteLineAsync("exit");
                await holder.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(4));
                Assert.True(holder.ExitCode == 0, await errors);
                await pending.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.True(File.Exists(files.CanonicalOpeningLockPath));
                Assert.Equal(0, new FileInfo(files.CanonicalOpeningLockPath).Length);
            }
            finally
            {
                cancellation.Cancel();
                if (!holder.HasExited)
                {
                    holder.StandardInput.Close();
                    await holder.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(4));
                }
                if (pending is { IsCompleted: false })
                    await Record.ExceptionAsync(() => pending.WaitAsync(TimeSpan.FromSeconds(4)));
            }
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public async Task CanonicalOpeningQueuedOriginalCancellationRemovesOnlyItsTicket()
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsWindows()) return;
        var folder = Directory.CreateTempSubdirectory("boe-canonical-opening-ticket-cancel-");
        try
        {
            var files = new FileSystemManager(folder.FullName, NullLogger<FileSystemManager>.Instance);
            files.EnsureDirectoryStructure();
            await using (var seed = await files.AcquireCanonicalWriteLeaseAsync())
                _ = files.GetOrCreateSessionGeneration(seed);
            var parent = Path.GetDirectoryName(files.CanonicalOpeningLockPath)!;
            using var held = new FileStream(files.CanonicalOpeningLockPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            var sharing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            var pending = Task.Run(async () =>
            {
                await using var lease = await files.AcquireBoundLaunchWriteLeaseAsync(
                    CanonicalWritePurpose.SessionMutation,
                    () => { sharing.TrySetResult(); return Task.CompletedTask; }, cancel.Token);
            });
            await sharing.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var ready=Assert.Single(Directory.GetFiles(parent,"canonical-opening-wait-*.ready"));
            var owner=Path.ChangeExtension(ready,".owner");
            var actual=Assert.ThrowsAny<IOException>(()=>
            {using var probe=new FileStream(owner,FileMode.Open,FileAccess.ReadWrite,FileShare.None);});
            Assert.True(OrdinaryContentionWait.IsSharingFailure(actual));
            cancel.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>pending.WaitAsync(TimeSpan.FromSeconds(4)));
            Assert.Empty(Directory.GetFiles(parent,"canonical-opening-wait-*"));
            var gateStillHeld=Assert.ThrowsAny<IOException>(()=>
            {using var probe=new FileStream(files.CanonicalOpeningLockPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None);});
            Assert.True(OrdinaryContentionWait.IsSharingFailure(gateStillHeld));
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public async Task CanonicalOpeningOrphanTicketAfterIndependentProcessExitDoesNotBlockOneShot()
    {
        if (!OperatingSystem.IsLinux()) return;
        var folder=Directory.CreateTempSubdirectory("boe-canonical-opening-ticket-orphan-");
        try
        {
            var files=new FileSystemManager(folder.FullName,NullLogger<FileSystemManager>.Instance);
            files.EnsureDirectoryStructure();
            await using(var seed=await files.AcquireCanonicalWriteLeaseAsync())
                _=files.GetOrCreateSessionGeneration(seed);
            var parent=Path.GetDirectoryName(files.CanonicalOpeningLockPath)!;
            var stem=Path.Combine(parent,"canonical-opening-wait-"+Stopwatch.GetTimestamp().ToString("x16")+"-"+Guid.NewGuid().ToString("N"));
            var start=new ProcessStartInfo("python3")
            {UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
            foreach(var arg in new[]{"-c",
                "import fcntl,sys,os; p=sys.argv[1]; f=open(p+'.owner','x+b'); fcntl.flock(f,fcntl.LOCK_EX); open(p+'.ready','xb').close(); print('live',flush=True); sys.stdin.readline(); os._exit(0)",stem})
                start.ArgumentList.Add(arg);
            using var child=Process.Start(start)!;
            var errors=child.StandardError.ReadToEndAsync();
            try
            {
                Assert.Equal("live",await child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(4)));
                await Assert.ThrowsAsync<IdleDaemonBootstrapBusyException>(async ()=>
                {await using var unintended=await files.AcquireIdleDaemonBootstrapLeaseAsync();});
                // Only the ticket is busy; both canonical physical names are otherwise free.
                using(var opening=new FileStream(files.CanonicalOpeningLockPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
                using(var canonical=new FileStream(files.CanonicalWriteLockPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None)) {}
                await child.StandardInput.WriteLineAsync("exit");
                await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(4));
                Assert.True(child.ExitCode==0,await errors);
                Assert.True(File.Exists(stem+".ready")); // genuine orphan, not normal disposal
                await using(var later=await files.AcquireIdleDaemonBootstrapLeaseAsync())
                    Assert.True(later.IsActive);
                Assert.Empty(Directory.GetFiles(parent,"canonical-opening-wait-*"));
            }
            finally
            {
                if(!child.HasExited)
                {child.StandardInput.Close();await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(4));}
            }
        }
        finally {folder.Delete(true);}
    }

    [Fact]
    public async Task CanonicalOpeningRetirementNotificationCancellationRetiresOnlyWaitingOriginal()
    {
        if(!OperatingSystem.IsLinux())return;
        var folder=Directory.CreateTempSubdirectory("boe-canonical-opening-notification-cancel-");
        try
        {
            var reached=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var files=new FileSystemManager(folder.FullName,NullLogger<FileSystemManager>.Instance,
                PhysicalLoadTransactionOperations.Instance,new FileSystemManagerHooks
                {
                    CanonicalOpeningEarlierTicketWaitAsync=()=>{reached.TrySetResult();return Task.CompletedTask;}
                });
            files.EnsureDirectoryStructure();
            await using(var seed=await files.AcquireCanonicalWriteLeaseAsync())
                _=files.GetOrCreateSessionGeneration(seed);
            var parent=Path.GetDirectoryName(files.CanonicalOpeningLockPath)!;
            var stem=Path.Combine(parent,"canonical-opening-wait-"+Stopwatch.GetTimestamp().ToString("x16")+"-"+Guid.NewGuid().ToString("N"));
            var start=new ProcessStartInfo("python3")
            {UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
            foreach(var arg in new[]{"-c",
                "import fcntl,sys,os; p=sys.argv[1]; f=open(p+'.owner','x+b'); fcntl.flock(f,fcntl.LOCK_EX); open(p+'.ready','xb').close(); print('live',flush=True); sys.stdin.readline(); os._exit(0)",stem})
                start.ArgumentList.Add(arg);
            using var holder=Process.Start(start)!;
            var errors=holder.StandardError.ReadToEndAsync();
            using var cancel=new CancellationTokenSource(TimeSpan.FromSeconds(8));
            Task? pending=null;
            try
            {
                Assert.Equal("live",await holder.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(4)));
                var ownerIdentity=await LinuxFileIdentityAsync(stem+".owner");
                var readyIdentity=await LinuxFileIdentityAsync(stem+".ready");
                pending=Task.Run(async()=>
                {
                    await using var lease=await files.AcquireBoundLaunchWriteLeaseAsync(
                        CanonicalWritePurpose.SessionMutation,()=>Task.CompletedTask,cancel.Token);
                });
                await reached.Task.WaitAsync(TimeSpan.FromSeconds(4));
                Assert.Equal(2,Directory.GetFiles(parent,"canonical-opening-wait-*.ready").Length);
                cancel.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>pending.WaitAsync(TimeSpan.FromSeconds(4)));
                Assert.Equal(stem+".ready",Assert.Single(Directory.GetFiles(parent,"canonical-opening-wait-*.ready")));
                Assert.Equal(readyIdentity,await LinuxFileIdentityAsync(stem+".ready"));
                Assert.Equal(ownerIdentity,await LinuxFileIdentityAsync(stem+".owner"));
                await holder.StandardInput.WriteLineAsync("exit");
                await holder.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(4));
                Assert.True(holder.ExitCode==0,await errors);
                await using(var later=await files.AcquireIdleDaemonBootstrapLeaseAsync())Assert.True(later.IsActive);
                Assert.Empty(Directory.GetFiles(parent,"canonical-opening-wait-*"));
            }
            finally
            {
                cancel.Cancel();
                if(!holder.HasExited){holder.StandardInput.Close();await holder.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(4));}
                if(pending is {IsCompleted:false})await Record.ExceptionAsync(()=>pending.WaitAsync(TimeSpan.FromSeconds(4)));
            }
        }
        finally{folder.Delete(true);}
    }

    [Fact]
    public async Task CanonicalOpeningOriginalTicketReplacementDoesNotDeleteReplacement()
    {
        if(!OperatingSystem.IsLinux())return;
        var folder=Directory.CreateTempSubdirectory("boe-canonical-opening-ticket-replaced-");
        try
        {
            var files=new FileSystemManager(folder.FullName,NullLogger<FileSystemManager>.Instance);
            files.EnsureDirectoryStructure();
            await using(var seed=await files.AcquireCanonicalWriteLeaseAsync())
                _=files.GetOrCreateSessionGeneration(seed);
            var parent=Path.GetDirectoryName(files.CanonicalOpeningLockPath)!;
            using var held=new FileStream(files.CanonicalOpeningLockPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
            var sharing=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var proceed=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var cancel=new CancellationTokenSource(TimeSpan.FromSeconds(9));
            var pending=Task.Run(async()=>
            {
                await using var lease=await files.AcquireBoundLaunchWriteLeaseAsync(
                    CanonicalWritePurpose.SessionMutation,()=>{sharing.TrySetResult();return proceed.Task;},cancel.Token);
            });
            try
            {
                await sharing.Task.WaitAsync(TimeSpan.FromSeconds(4));
                var ready=Assert.Single(Directory.GetFiles(parent,"canonical-opening-wait-*.ready"));
                var retired=ready+".retired";
                File.Move(ready,retired);
                File.WriteAllText(ready,"replacement");
                var replacement=await LinuxFileIdentityAsync(ready);
                proceed.TrySetResult();
                await Assert.ThrowsAsync<InvalidDataException>(()=>pending.WaitAsync(TimeSpan.FromSeconds(5)));
                Assert.Equal(replacement,await LinuxFileIdentityAsync(ready));
                Assert.Equal("replacement",File.ReadAllText(ready));
                Assert.Equal(0,new FileInfo(retired).Length);
                Assert.False(File.Exists(Path.ChangeExtension(ready,".owner")));
            }
            finally
            {proceed.TrySetResult();cancel.Cancel();if(!pending.IsCompleted)await Record.ExceptionAsync(()=>pending.WaitAsync(TimeSpan.FromSeconds(4)));}
        }
        finally{folder.Delete(true);}
    }

    [Fact]
    public async Task CanonicalOpeningTicketOwnerAliasIsRefusedWithoutDeletingCanonicalLock()
    {
        if(!OperatingSystem.IsLinux())return;
        var folder=Directory.CreateTempSubdirectory("boe-canonical-opening-ticket-alias-");
        try
        {
            var files=new FileSystemManager(folder.FullName,NullLogger<FileSystemManager>.Instance);
            files.EnsureDirectoryStructure();
            await using(var seed=await files.AcquireCanonicalWriteLeaseAsync())
                _=files.GetOrCreateSessionGeneration(seed);
            var parent=Path.GetDirectoryName(files.CanonicalOpeningLockPath)!;
            var stem=Path.Combine(parent,"canonical-opening-wait-"+Stopwatch.GetTimestamp().ToString("x16")+"-"+Guid.NewGuid().ToString("N"));
            var original=await LinuxFileIdentityAsync(files.CanonicalWriteLockPath);
            var start=new ProcessStartInfo("ln"){UseShellExecute=false,RedirectStandardError=true};
            start.ArgumentList.Add(files.CanonicalWriteLockPath);start.ArgumentList.Add(stem+".owner");
            using(var link=Process.Start(start)!)
            {var error=link.StandardError.ReadToEndAsync();await link.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(4));Assert.True(link.ExitCode==0,await error);}
            File.WriteAllText(stem+".ready","");
            await Assert.ThrowsAsync<InvalidDataException>(async()=>
            {await using var unintended=await files.AcquireIdleDaemonBootstrapLeaseAsync();});
            Assert.Equal(original,await LinuxFileIdentityAsync(files.CanonicalWriteLockPath));
            Assert.Equal(original,await LinuxFileIdentityAsync(stem+".owner"));
            Assert.True(File.Exists(stem+".ready"));
        }
        finally{folder.Delete(true);}
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CanonicalOpeningGateReplacedIdentityRefusesBeforeCanonicalGrant(bool alreadyOwnsGate)
    {
        if (!OperatingSystem.IsLinux()) return;
        var folder = Directory.CreateTempSubdirectory("boe-canonical-opening-replaced-");
        try
        {
            var files = new FileSystemManager(folder.FullName, NullLogger<FileSystemManager>.Instance);
            files.EnsureDirectoryStructure();
            await using (var lease = await files.AcquireCanonicalWriteLeaseAsync())
                _ = files.GetOrCreateSessionGeneration(lease);
            var gatePath = files.CanonicalOpeningLockPath;
            var prior = await LinuxFileIdentityAsync(gatePath);
            var retired = gatePath + ".retired-fixture";
            var sharing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var proceed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var holder = new FileStream(alreadyOwnsGate ? files.CanonicalWriteLockPath : gatePath,
                FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            var actualGrants = 0;
            var pending = Task.Run(async () =>
            {
                await using var lease = await files.AcquireBoundLaunchWriteLeaseAsync(
                    CanonicalWritePurpose.SessionMutation, () =>
                    { sharing.TrySetResult(); return proceed.Task; }, cancellation.Token);
                Interlocked.Increment(ref actualGrants);
            });
            try
            {
                await sharing.Task.WaitAsync(TimeSpan.FromSeconds(4));
                var busy = Assert.ThrowsAny<IOException>(() =>
                { using var other = new FileStream(gatePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None); });
                Assert.True(OrdinaryContentionWait.IsSharingFailure(busy));
                // External test-only same-name replacement on Linux. Both
                // physical names survive; never transfer the old waiting identity.
                File.Move(gatePath, retired);
                await using (new FileStream(gatePath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None)) { }
                Assert.Equal(prior, await LinuxFileIdentityAsync(retired));
                var replacement = await LinuxFileIdentityAsync(gatePath);
                Assert.NotEqual(prior, replacement);
                if (alreadyOwnsGate) holder.Dispose();
                proceed.TrySetResult();
                await Assert.ThrowsAsync<InvalidDataException>(() => pending.WaitAsync(TimeSpan.FromSeconds(7)));
                Assert.Equal(0, actualGrants);
                Assert.Equal(prior, await LinuxFileIdentityAsync(retired));
                Assert.Equal(replacement, await LinuxFileIdentityAsync(gatePath));
                Assert.Equal(0, new FileInfo(retired).Length);
                Assert.Equal(0, new FileInfo(gatePath).Length);
                if (!alreadyOwnsGate) holder.Dispose();
                await using var current = await files.AcquireCanonicalWriteLeaseAsync();
                Assert.True(current.IsActive);
            }
            finally
            {
                proceed.TrySetResult(); cancellation.Cancel();
                if (!pending.IsCompleted) await Record.ExceptionAsync(() => pending.WaitAsync(TimeSpan.FromSeconds(4)));
            }
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public async Task CanonicalOpeningGateWithoutOriginalWaitKeepsLegacyFiniteAdmission()
    {
        if (!OperatingSystem.IsLinux()) return;
        var folder = Directory.CreateTempSubdirectory("boe-canonical-opening-legacy-");
        try
        {
            var files = new FileSystemManager(folder.FullName, NullLogger<FileSystemManager>.Instance);
            files.EnsureDirectoryStructure();
            await using (var lease = await files.AcquireCanonicalWriteLeaseAsync())
                _ = files.GetOrCreateSessionGeneration(lease);
            using var held = new FileStream(files.CanonicalOpeningLockPath,
                FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(22));
            var pending = Task.Run(async () =>
            {
                await using var lease = await files.AcquireCanonicalWriteLeaseAsync(
                    CanonicalWritePurpose.PublicationReadQuiescence, cancellation.Token);
            });
            try
            {
                var failure = await Assert.ThrowsAnyAsync<IOException>(() => pending.WaitAsync(TimeSpan.FromSeconds(18)));
                Assert.True(files.IsOriginalCanonicalLockContention(failure));
            }
            finally
            {
                cancellation.Cancel();
                if (!pending.IsCompleted) await Record.ExceptionAsync(() => pending.WaitAsync(TimeSpan.FromSeconds(4)));
            }
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public async Task CanonicalOpeningGateAliasRefusesBeforeWaitingOnItself()
    {
        if (!OperatingSystem.IsLinux()) return;
        var folder = Directory.CreateTempSubdirectory("boe-canonical-opening-alias-");
        try
        {
            var files = new FileSystemManager(folder.FullName, NullLogger<FileSystemManager>.Instance);
            files.EnsureDirectoryStructure();
            await using (var lease = await files.AcquireCanonicalWriteLeaseAsync())
                _ = files.GetOrCreateSessionGeneration(lease);
            File.Delete(files.CanonicalOpeningLockPath);
            var start = new ProcessStartInfo("ln")
            { UseShellExecute = false, RedirectStandardError = true };
            start.ArgumentList.Add(files.CanonicalWriteLockPath);
            start.ArgumentList.Add(files.CanonicalOpeningLockPath);
            using var link = Process.Start(start)!;
            var error = link.StandardError.ReadToEndAsync();
            await link.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(4));
            Assert.True(link.ExitCode == 0, await error);
            Assert.Equal(await LinuxFileIdentityAsync(files.CanonicalWriteLockPath),
                await LinuxFileIdentityAsync(files.CanonicalOpeningLockPath));
            var waits = 0;
            using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            await Assert.ThrowsAsync<InvalidDataException>(async () =>
            {
                await using var lease = await files.AcquireBoundLaunchWriteLeaseAsync(
                    CanonicalWritePurpose.SessionMutation,
                    () => { Interlocked.Increment(ref waits); return Task.CompletedTask; },
                    cancellation.Token);
            });
            Assert.Equal(0, waits);
            Assert.Equal(0, new FileInfo(files.CanonicalWriteLockPath).Length);
            File.Delete(files.CanonicalOpeningLockPath);
            await using var later = await files.AcquireCanonicalWriteLeaseAsync();
            Assert.True(later.IsActive);
            Assert.NotEqual(await LinuxFileIdentityAsync(files.CanonicalWriteLockPath),
                await LinuxFileIdentityAsync(files.CanonicalOpeningLockPath));
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public async Task CanonicalOpeningAndPhysicalLockShareOneLegacyFiniteAdmissionBudget()
    {
        if (!OperatingSystem.IsLinux()) return;
        var folder = Directory.CreateTempSubdirectory("boe-canonical-opening-combined-budget-");
        try
        {
            var files = new FileSystemManager(folder.FullName, NullLogger<FileSystemManager>.Instance);
            files.EnsureDirectoryStructure();
            await using (var lease = await files.AcquireCanonicalWriteLeaseAsync())
                _ = files.GetOrCreateSessionGeneration(lease);
            // Independent actual descriptors, distinct regular physical names.
            using var gateHolder = new FileStream(files.CanonicalOpeningLockPath,
                FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            using var canonicalHolder = new FileStream(files.CanonicalWriteLockPath,
                FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            Assert.NotEqual(await LinuxFileIdentityAsync(files.CanonicalOpeningLockPath),
                await LinuxFileIdentityAsync(files.CanonicalWriteLockPath));
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(22));
            var pending = Task.Run(async () =>
            {
                started.TrySetResult();
                await using var lease = await files.AcquireCanonicalWriteLeaseAsync(
                    CanonicalWritePurpose.PublicationReadQuiescence, cancellation.Token);
            });
            try
            {
                await started.Task.WaitAsync(TimeSpan.FromSeconds(3));
                // Spend most of the original ~10s finite no-callback budget
                // at the opening gate, then leave the different canonical
                // descriptor occupied. An additional full 10s is not allowed.
                await Task.Delay(TimeSpan.FromSeconds(7));
                Assert.False(pending.IsCompleted);
                gateHolder.Dispose();
                var failure = await Assert.ThrowsAnyAsync<IOException>(
                    () => pending.WaitAsync(TimeSpan.FromSeconds(7)));
                Assert.True(files.IsOriginalCanonicalLockContention(failure));
            }
            finally
            {
                cancellation.Cancel();
                if (!pending.IsCompleted)
                    await Record.ExceptionAsync(() => pending.WaitAsync(TimeSpan.FromSeconds(4)));
            }
            canonicalHolder.Dispose();
            await using var later = await files.AcquireCanonicalWriteLeaseAsync();
            Assert.True(later.IsActive);
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public void ScheduleIncreasesAndSaturatesPerOriginalWait()
    {
        var wait=new OrdinaryContentionWait();
        var expected=new[]{1000,2000,4000,8000,16000,32000,60000,60000};
        Assert.Equal(expected,expected.Select(_=>(int)wait.NextDelay().TotalMilliseconds));
        Assert.Equal(TimeSpan.FromSeconds(1),new OrdinaryContentionWait().NextDelay());
    }

    [Fact]
    public async Task ExactHeldFileWaitsPastOldBudgetAndReadsOnlyOnceWithoutReplay()
    {
        if(!OperatingSystem.IsLinux()&&!OperatingSystem.IsWindows())return;
        var folder=Directory.CreateTempSubdirectory("boe-common-contention-");
        try
        {
            var path=Path.Combine(folder.FullName,"owned.txt");
            const string source="неизменные данные";
            File.WriteAllText(path,source);
            using var holder=new FileStream(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
            var conflict=Assert.ThrowsAny<IOException>(()=>{using var other=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);});
            Assert.True(OrdinaryContentionWait.IsSharingFailure(conflict));
            // Real constructor provenance, not merely a numerically identical
            // exception from a later body, plus independently qualified rollback.
            var tagged=Assert.ThrowsAny<IOException>(()=>{using var other=OrdinaryContentionWait.OpenPublicationFile(path,FileMode.Open,FileAccess.Read,FileShare.Read);});
            Assert.True(OrdinaryContentionWait.IsPublicationConstructorSharing(tagged));
            // Strict current batches keep the exact sharing wait, even past
            // the old finite limit, but do not repeat unclassified body failures.
            Assert.True(OrdinaryContentionWait.CanRetryConfirmedRollback(
                new(TrustedLocalPublicationDisposition.RolledBack,null,tagged),100,20,
                allowLegacyUnclassifiedRetry:false));
            Assert.False(OrdinaryContentionWait.CanRetryConfirmedRollback(
                new(TrustedLocalPublicationDisposition.RolledBack,null,new IOException("permanent body failure")),0,20,
                allowLegacyUnclassifiedRetry:false));
            Assert.False(OrdinaryContentionWait.CanRetryConfirmedRollback(
                new(TrustedLocalPublicationDisposition.RolledBack,null,new UnauthorizedAccessException()),0,20,
                allowLegacyUnclassifiedRetry:false));
            Assert.False(OrdinaryContentionWait.CanRetryConfirmedRollback(
                new(TrustedLocalPublicationDisposition.Uncertain,null,tagged),0,20,
                allowLegacyUnclassifiedRetry:false));
            Assert.False(OrdinaryContentionWait.CanRetryConfirmedRollback(
                new(TrustedLocalPublicationDisposition.RolledBack,null,conflict),0,20));
            Assert.True(OrdinaryContentionWait.CanRetryConfirmedRollback(
                new(TrustedLocalPublicationDisposition.RolledBack,null,tagged),100,20));
            Assert.False(OrdinaryContentionWait.CanRetryConfirmedRollback(
                new(TrustedLocalPublicationDisposition.Committed,null,tagged),0,20));
            Assert.False(OrdinaryContentionWait.CanRetryConfirmedRollback(
                new(TrustedLocalPublicationDisposition.Uncertain,null,tagged),0,20));
            Assert.False(OrdinaryContentionWait.CanRetryConfirmedRollback(
                new(TrustedLocalPublicationDisposition.RolledBack,null,new UnauthorizedAccessException()),100,20));
            var attempts=0;var retries=0;var reads=0;var pulses=0;
            var wait=new OrdinaryContentionWait();
            var started=Stopwatch.StartNew();
            var pending=wait.OpenFileAsync(
                ()=>{Interlocked.Increment(ref attempts);return new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);},
                ()=>{Interlocked.Increment(ref retries);return Task.CompletedTask;},
                keepAlive:()=>{Interlocked.Increment(ref pulses);return Task.CompletedTask;});
            await Task.Delay(TimeSpan.FromSeconds(3.2));
            Assert.False(pending.IsCompleted);
            holder.Dispose();
            using var opened=await pending.WaitAsync(TimeSpan.FromSeconds(8));
            using var reader=new StreamReader(opened);
            Interlocked.Increment(ref reads);
            Assert.Equal(source,await reader.ReadToEndAsync());
            Assert.Equal(1,reads);
            Assert.Equal(attempts-1,retries);
            Assert.InRange(attempts,2,5);
            Assert.True(pulses>=1,"Original progress should continue during multi-second wait without another constructor.");
            Assert.True(started.Elapsed>=TimeSpan.FromSeconds(3));
        }
        finally{folder.Delete(true);}
    }

    [Fact]
    public async Task PermanentFailureAndCancellationDoNotIssueFurtherAttempts()
    {
        var wait=new OrdinaryContentionWait();
        var attempts=0;
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>wait.OpenFileAsync(
            ()=>{attempts++;throw new UnauthorizedAccessException("independent permanent access refusal");}));
        Assert.Equal(1,attempts);
        using var cts=new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>wait.OpenFileAsync(
            ()=>{attempts++;throw new InvalidOperationException("No access attempt after cancellation");},token:cts.Token));
        Assert.Equal(1,attempts);
        Assert.False(OrdinaryContentionWait.IsSharingFailure(new IOException("not a sharing error")));
    }

    [Theory]
    [InlineData(false,"release")]
    [InlineData(true,"release")]
    [InlineData(true,"cancel")]
    [InlineData(false,"disappeared")]
    [InlineData(false,"redirected")]
    [InlineData(false,"replaced-held")]
    [InlineData(true,"replaced-held")]
    public async Task OriginalEvidenceReadersWaitForIndependentHeldFile(bool profile,string mode)
    {
        if (!OperatingSystem.IsLinux()) return;
        var folder=Directory.CreateTempSubdirectory("boe-original-evidence-wait-");
        try
        {
            var files=new FileSystemManager(folder.FullName,NullLogger<FileSystemManager>.Instance);
            files.EnsureDirectoryStructure();
            // Acquire before introducing fixture-only evidence; otherwise
            // normal cold recovery rightly refuses the incomplete synthetic tree.
            await using var lease=await files.AcquireCanonicalWriteLeaseAsync();
            var generation=files.GetOrCreateSessionGeneration(lease);
            Assert.Throws<ArgumentNullException>(()=>files.ReadBrowserStorageEvidence(lease,null!));
            var relative=ExplorerLocalTurnRollbackArtifacts.Root+"/original/txn-"+Guid.NewGuid().ToString("N")+"/browser_write_manifest.json";
            var path=profile?Path.Combine(folder.FullName,DarenQteRewardProfileService.ProfileRelativePath):files.ResolvePath(relative);
            Assert.Null(profile?await files.ReadLocalDarenProfileAsync(lease):files.ReadBrowserStorageEvidence(lease,relative));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var bytes=System.Text.Encoding.UTF8.GetBytes("{\"evidence\":\"неизменно\"}");
            await File.WriteAllBytesAsync(path,bytes);
            var start=new ProcessStartInfo("python3"){UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
            foreach(var arg in new[]{"-c","import fcntl,sys; f=open(sys.argv[1],'rb'); fcntl.flock(f,fcntl.LOCK_EX); print('held',flush=True); sys.stdin.readline()",path})
                start.ArgumentList.Add(arg);
            using var holder=Process.Start(start)!;
            var errors=holder.StandardError.ReadToEndAsync();
            try
            {
                Assert.Equal("held",await holder.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5)));
                var conflict=Assert.ThrowsAny<IOException>(()=>{using var stream=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read);});
                Assert.True(OrdinaryContentionWait.IsSharingFailure(conflict));
                using var cancellation=new CancellationTokenSource();
                var read=Task.Run(async()=>profile?await files.ReadLocalDarenProfileAsync(lease,cancellation.Token):files.ReadBrowserStorageEvidence(lease,relative));
                await Task.Delay(TimeSpan.FromSeconds(3.2));
                if(read.IsCompleted)
                {
                    var failure=await Record.ExceptionAsync(async()=>{await read;});
                    Assert.Fail($"The exact original file is still held; reader completed prematurely: {failure}");
                }
                if(mode=="cancel")
                {
                    cancellation.Cancel();
                    await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>read.WaitAsync(TimeSpan.FromSeconds(2)));
                    Assert.False(holder.HasExited);
                }
                var replacement=Path.Combine(folder.FullName,"unrelated-evidence.json");
                if(mode=="replaced-held")
                {
                    var originalIdentity=await LinuxFileIdentityAsync(path);
                    await File.WriteAllBytesAsync(replacement,bytes);
                    var newIdentity=await LinuxFileIdentityAsync(replacement);
                    Assert.NotEqual(originalIdentity,newIdentity);
                    File.Move(replacement,path,overwrite:true);
                    Assert.Equal(newIdentity,await LinuxFileIdentityAsync(path));
                    var refused=await Record.ExceptionAsync(async()=>{await read.WaitAsync(TimeSpan.FromSeconds(8));});
                    Assert.True(refused is InvalidDataException,$"Original held inode {originalIdentity} was replaced by {newIdentity}; expected identity refusal before release, got: {refused}");
                    Assert.False(holder.HasExited);
                    Assert.Equal(bytes,await File.ReadAllBytesAsync(path));
                    return;
                }
                if(mode is "disappeared" or "redirected")
                {
                    File.Delete(path); // Linux test-only external namespace drift; original inode remains held.
                    if(mode=="redirected")
                    {
                        await File.WriteAllBytesAsync(replacement,bytes);
                        File.CreateSymbolicLink(path,replacement);
                    }
                }
                await holder.StandardInput.WriteLineAsync("release");
                await holder.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                Assert.True(holder.ExitCode==0,await errors);
                if(mode is "disappeared" or "redirected")
                    await Assert.ThrowsAsync<InvalidDataException>(()=>read.WaitAsync(TimeSpan.FromSeconds(8)));
                else if(mode=="release") Assert.Equal(bytes,await read.WaitAsync(TimeSpan.FromSeconds(8)));
                Assert.Equal(generation,files.ReadExistingSessionGeneration(lease));
                if(mode=="disappeared")Assert.False(File.Exists(path));
                else if(mode=="redirected")Assert.Equal(bytes,await File.ReadAllBytesAsync(replacement));
                else Assert.Equal(bytes,await File.ReadAllBytesAsync(path));
            }
            finally
            {
                if(!holder.HasExited){holder.StandardInput.Close();await holder.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));}
            }
        }
        finally{folder.Delete(true);}
    }

    [Theory]
    [InlineData("lease")]
    [InlineData("helper-seed")]
    [InlineData("lease-disappeared")]
    [InlineData("helper-disappeared")]
    [InlineData("lease-replaced-held")]
    public async Task OriginalGenerationObservationWaitsForIndependentHeldRecord(string mode)
    {
        if (!OperatingSystem.IsLinux()) return;
        var folder=Directory.CreateTempSubdirectory("boe-generation-observation-wait-");
        try
        {
            var files=new FileSystemManager(folder.FullName,NullLogger<FileSystemManager>.Instance);
            files.EnsureDirectoryStructure();
            string generation;
            await using(var initial=await files.AcquireCanonicalWriteLeaseAsync())
                generation=files.GetOrCreateSessionGeneration(initial);
            var path=files.SessionGenerationPath;
            var bytes=await File.ReadAllBytesAsync(path);
            var bound=mode.StartsWith("lease",StringComparison.Ordinal);
            await using var lease=bound?await files.AcquireCanonicalWriteLeaseAsync():null;
            using var originalReader=bound?null:files.BeginParticipatingRecordWaitScope();
            var pulses=0;var validations=0;
            if(lease!=null)
            {
                lease.OriginalCommandSharingWait=()=>{Interlocked.Increment(ref pulses);return Task.CompletedTask;};
                lease.ValidateOriginalCommandWait=()=>Interlocked.Increment(ref validations);
            }
            else originalReader!.Current=new FileSystemManager.ParticipatingRecordWait(
                ()=>Interlocked.Increment(ref pulses),()=>Interlocked.Increment(ref validations));
            var start=new ProcessStartInfo("python3"){UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
            foreach(var arg in new[]{"-c","import fcntl,sys; f=open(sys.argv[1],'rb'); fcntl.flock(f,fcntl.LOCK_EX); print('held',flush=True); sys.stdin.readline()",path})
                start.ArgumentList.Add(arg);
            using var holder=Process.Start(start)!;
            var errors=holder.StandardError.ReadToEndAsync();
            Task<string?>? pending=null;
            try
            {
                Assert.Equal("held",await holder.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5)));
                var conflict=Assert.ThrowsAny<IOException>(()=>{using var stream=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);});
                Assert.True(OrdinaryContentionWait.IsSharingFailure(conflict));
                var entering=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                pending=Task.Run(()=>{
                    entering.TrySetResult();
                    if(lease==null)return files.ObserveExistingHelperGeneration();
                    var observed=files.ReadLocalGenerationSnapshotBelowWorkerFence(lease);
                    Assert.Equal(bytes,observed.Bytes);
                    return observed.Binding.Id;
                });
                await entering.Task.WaitAsync(TimeSpan.FromSeconds(5));
                await Task.Delay(TimeSpan.FromSeconds(3.2));
                if(pending.IsCompleted)
                {
                    var failure=await Record.ExceptionAsync(async()=>{await pending;});
                    Assert.Fail($"Original generation record is still held; reader completed prematurely: {failure}");
                }
                Assert.True(Volatile.Read(ref pulses)>=2,"The original reader must report progress while occupied.");
                Assert.True(Volatile.Read(ref validations)>=2,"The original reader must retain its command validation.");
                if(mode=="lease-replaced-held")
                {
                    var originalIdentity=await LinuxFileIdentityAsync(path);
                    var replacement=path+".independent-replacement";
                    await File.WriteAllBytesAsync(replacement,bytes);
                    var newIdentity=await LinuxFileIdentityAsync(replacement);
                    Assert.NotEqual(originalIdentity,newIdentity);
                    File.Move(replacement,path,overwrite:true);
                    Assert.Equal(newIdentity,await LinuxFileIdentityAsync(path));
                    var refused=await Record.ExceptionAsync(async()=>{await pending.WaitAsync(TimeSpan.FromSeconds(8));});
                    Assert.True(refused is InvalidDataException,$"Original held inode {originalIdentity} was replaced by {newIdentity}; expected identity refusal before release, got: {refused}");
                    Assert.False(holder.HasExited);
                    Assert.Equal(bytes,await File.ReadAllBytesAsync(path));
                    return;
                }
                var disappeared=mode.EndsWith("disappeared",StringComparison.Ordinal);
                if(disappeared)File.Delete(path); // external test-only unlink while old inode remains held
                await holder.StandardInput.WriteLineAsync("release");
                await holder.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                Assert.True(holder.ExitCode==0,await errors);
                if(disappeared)
                {
                    await Assert.ThrowsAsync<InvalidDataException>(()=>pending.WaitAsync(TimeSpan.FromSeconds(8)));
                    Assert.False(File.Exists(path));
                }
                else
                {
                    Assert.Equal(generation,await pending.WaitAsync(TimeSpan.FromSeconds(8)));
                    Assert.Equal(bytes,await File.ReadAllBytesAsync(path));
                }
            }
            finally
            {
                if(!holder.HasExited){holder.StandardInput.Close();await holder.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));}
                if(pending is {IsCompleted:false})await Record.ExceptionAsync(async()=>{await pending.WaitAsync(TimeSpan.FromSeconds(8));});
            }
        }
        finally{folder.Delete(true);}
    }

    private static async Task<string> LinuxFileIdentityAsync(string path)
    {
        var start=new ProcessStartInfo("stat"){UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var arg in new[]{"--format=%d:%i","--",path})start.ArgumentList.Add(arg);
        using var process=Process.Start(start)!;
        var identity=await process.StandardOutput.ReadToEndAsync();
        var errors=await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(process.ExitCode==0,errors);
        Assert.Matches("^[0-9]+:[0-9]+$",identity);
        return identity;
    }

    [Fact]
    public async Task CancellationDuringExactRealHoldStopsWithoutOpeningAfterRelease()
    {
        if(!OperatingSystem.IsLinux()&&!OperatingSystem.IsWindows())return;
        var folder=Directory.CreateTempSubdirectory("boe-common-cancel-");
        try
        {
            var path=Path.Combine(folder.FullName,"owned.txt");File.WriteAllText(path,"current");
            using var holder=new FileStream(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
            using var cts=new CancellationTokenSource();
            var attempted=0;var firstBusy=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var wait=new OrdinaryContentionWait();
            var pending=wait.OpenFileAsync(()=>{Interlocked.Increment(ref attempted);return new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);},
                ()=>{firstBusy.TrySetResult();return Task.CompletedTask;},token:cts.Token);
            await firstBusy.Task.WaitAsync(TimeSpan.FromSeconds(2));
            cts.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>pending);
            var settled=Volatile.Read(ref attempted);
            holder.Dispose();
            Assert.Equal(settled,Volatile.Read(ref attempted));
            Assert.Equal("current",File.ReadAllText(path));
        }
        finally{folder.Delete(true);}
    }

    [Theory]
    [InlineData("before-async")]
    [InlineData("after-async")]
    [InlineData("after-sync")]
    public async Task OrdinarySnapshotDoesNotReplayAnUnrelatedSharingShapedBoundaryFailure(string mode)
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsWindows()) return;
        var folder = Directory.CreateTempSubdirectory("boe-ordinary-snapshot-provenance-");
        try
        {
            const string relative = "game_state/world/original_read.txt";
            const string source = "исходные данные";
            var seed = new FileSystemManager(folder.FullName, NullLogger<FileSystemManager>.Instance);
            seed.EnsureDirectoryStructure();
            await seed.WriteFileAtomicAsync(relative, source);
            var unrelated = Path.Combine(folder.FullName, "unrelated.bin");
            await File.WriteAllBytesAsync(unrelated, [1, 2, 3]);
            using var holder = File.Open(unrelated, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            var invocations = 0;
            Task ReadUnrelated(string path)
            {
                if (path != relative) return Task.CompletedTask;
                Interlocked.Increment(ref invocations);
                using var other = File.Open(unrelated, FileMode.Open, FileAccess.Read, FileShare.Read);
                return Task.CompletedTask;
            }
            var fs = new FileSystemManager(folder.FullName, NullLogger<FileSystemManager>.Instance,
                PhysicalLoadTransactionOperations.Instance, new FileSystemManagerHooks
                {
                    BeforeCanonicalReadOpenAsync = mode == "before-async" ? ReadUnrelated : null,
                    AfterCanonicalReadInitialValidationAsync = mode.StartsWith("after-", StringComparison.Ordinal) ? ReadUnrelated : null
                });
            Exception error;
            if (mode == "after-sync")
                error = Assert.ThrowsAny<IOException>(() => fs.ReadFileSync(relative));
            else
                error = await Assert.ThrowsAnyAsync<IOException>(() => fs.ReadFileAsync(relative));
            Assert.True(OrdinaryContentionWait.IsSharingFailure((IOException)error));
            Assert.Equal(1, Volatile.Read(ref invocations));
            Assert.Equal(source, await File.ReadAllTextAsync(seed.ResolvePath(relative)));
        }
        finally { folder.Delete(true); }
    }


    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LegacyDeletionDoesNotReplayAnUnrelatedSharingFailure(bool afterValidation)
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsWindows()) return;
        var folder = Directory.CreateTempSubdirectory("boe-legacy-delete-provenance-");
        try
        {
            const string relative = "game_state/world/retained.txt";
            const string source = "исходные данные";
            var seed = new FileSystemManager(folder.FullName, NullLogger<FileSystemManager>.Instance);
            seed.EnsureDirectoryStructure();
            await seed.WriteFileAtomicAsync(relative, source);
            var unrelated = Path.Combine(folder.FullName, "unrelated.bin");
            await File.WriteAllBytesAsync(unrelated, [1, 2, 3]);
            using var holder = File.Open(unrelated, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            var invocations = 0;
            Task ReadUnrelated(string path)
            {
                if (path != relative) return Task.CompletedTask;
                Interlocked.Increment(ref invocations);
                using var other = File.Open(unrelated, FileMode.Open, FileAccess.Read, FileShare.Read);
                return Task.CompletedTask;
            }
            var fs = new FileSystemManager(folder.FullName, NullLogger<FileSystemManager>.Instance,
                PhysicalLoadTransactionOperations.Instance, new FileSystemManagerHooks
                {
                    BeforeCanonicalMutationBoundaryAsync = afterValidation ? null : ReadUnrelated,
                    AfterCanonicalMutationBoundaryValidatedAsync = afterValidation ? ReadUnrelated : null
                });
            await using var lease = await fs.AcquireCanonicalWriteLeaseAsync();
            Assert.Null(lease.MutationIntentRecorder);
            var error = await Assert.ThrowsAnyAsync<IOException>(() => fs.RunLegacyStorageRecoveryAsync(lease, () =>
            {
                Assert.False(fs.UsesTrustedLocalWriter(lease, relative));
                fs.DeleteFile(lease, relative);
                return Task.CompletedTask;
            }));
            Assert.True(OrdinaryContentionWait.IsSharingFailure(error));
            Assert.Equal(1, Volatile.Read(ref invocations));
            Assert.Equal(source, await File.ReadAllTextAsync(seed.ResolvePath(relative)));
        }
        finally { folder.Delete(true); }
    }


    [Fact]
    public async Task LegacyDeletionWaitsForHeldOriginalTargetBeforeRemovingItOnce()
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsWindows()) return;
        var folder = Directory.CreateTempSubdirectory("boe-legacy-delete-held-target-");
        try
        {
            const string relative = "game_state/world/retained.txt";
            var seed = new FileSystemManager(folder.FullName, NullLogger<FileSystemManager>.Instance);
            seed.EnsureDirectoryStructure();
            await seed.WriteFileAtomicAsync(relative, "исходные данные");
            var target = seed.ResolvePath(relative);
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var calls = 0;
            var fs = new FileSystemManager(folder.FullName, NullLogger<FileSystemManager>.Instance,
                PhysicalLoadTransactionOperations.Instance, new FileSystemManagerHooks
                {
                    BeforeCanonicalMutationBoundaryAsync = path =>
                    {
                        if (path == relative)
                        {
                            Interlocked.Increment(ref calls);
                            entered.TrySetResult();
                        }
                        return Task.CompletedTask;
                    }
                });
            await using var lease = await fs.AcquireCanonicalWriteLeaseAsync();
            using var holder = File.Open(target, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            var pending = Task.Run(() => fs.RunLegacyStorageRecoveryAsync(lease, () =>
            {
                Assert.False(fs.UsesTrustedLocalWriter(lease, relative));
                Assert.Null(lease.MutationIntentRecorder);
                fs.DeleteFile(lease, relative);
                return Task.CompletedTask;
            }));
            bool completedBeforeRelease;
            bool targetStillPresent;
            try
            {
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                await Task.Delay(TimeSpan.FromMilliseconds(1500));
                completedBeforeRelease = pending.IsCompleted;
                targetStillPresent = File.Exists(target);
            }
            finally { holder.Dispose(); }
            await pending.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.False(completedBeforeRelease);
            Assert.True(targetStillPresent);
            Assert.False(File.Exists(target));
            Assert.Equal(1, Volatile.Read(ref calls));
        }
        finally { folder.Delete(true); }
    }


    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LegacyDeletionPreservesOriginalTargetAcrossIndependentProcessHold(bool replaceOriginal)
    {
        if (!OperatingSystem.IsLinux()) return;
        var folder = Directory.CreateTempSubdirectory("boe-legacy-delete-external-");
        try
        {
            const string relative = "game_state/world/retained.txt";
            var seed = new FileSystemManager(folder.FullName, NullLogger<FileSystemManager>.Instance);
            seed.EnsureDirectoryStructure();
            await seed.WriteFileAtomicAsync(relative, "исходные данные");
            var target = seed.ResolvePath(relative);
            var bytes = await File.ReadAllBytesAsync(target);
            var identity = await LinuxFileIdentityAsync(target);
            var expectedHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant();
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var before = 0;
            var after = 0;
            var fs = new FileSystemManager(folder.FullName, NullLogger<FileSystemManager>.Instance,
                PhysicalLoadTransactionOperations.Instance, new FileSystemManagerHooks
                {
                    BeforeCanonicalMutationBoundaryAsync = path =>
                    {
                        if (path == relative) Interlocked.Increment(ref before);
                        return Task.CompletedTask;
                    },
                    AfterCanonicalMutationBoundaryValidatedAsync = path =>
                    {
                        if (path == relative)
                        {
                            Interlocked.Increment(ref after);
                            entered.TrySetResult();
                        }
                        return Task.CompletedTask;
                    }
                });
            await using var lease = await fs.AcquireCanonicalWriteLeaseAsync();
            var start = new ProcessStartInfo("python3")
                { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var arg in new[] {"-c",
                "import fcntl,sys,hashlib; f=open(sys.argv[1],'rb'); fcntl.flock(f,fcntl.LOCK_EX); print('held',flush=True); sys.stdin.readline(); print(hashlib.sha256(f.read()).hexdigest(),flush=True)",
                target}) start.ArgumentList.Add(arg);
            using var holder = Process.Start(start)!;
            var errors = holder.StandardError.ReadToEndAsync();
            Task? deletion = null;
            try
            {
                Assert.Equal("held", await holder.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5)));
                var sharing = Assert.ThrowsAny<IOException>(() =>
                {
                    using var probe = File.Open(target, FileMode.Open, FileAccess.Read, FileShare.None);
                });
                Assert.True(OrdinaryContentionWait.IsSharingFailure(sharing));
                deletion = Task.Run(() => fs.RunLegacyStorageRecoveryAsync(lease, () =>
                {
                    Assert.False(fs.UsesTrustedLocalWriter(lease, relative));
                    fs.DeleteFile(lease, relative);
                    return Task.CompletedTask;
                }));
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                await Task.Delay(TimeSpan.FromSeconds(3.2));
                Assert.False(deletion.IsCompleted);
                Assert.Equal(identity, await LinuxFileIdentityAsync(target));
                if (replaceOriginal)
                {
                    var staged = Path.Combine(folder.FullName, "same-content-replacement.bin");
                    await File.WriteAllBytesAsync(staged, bytes);
                    var replacementIdentity = await LinuxFileIdentityAsync(staged);
                    Assert.NotEqual(identity, replacementIdentity);
                    File.Move(staged, target, overwrite: true);
                    await Assert.ThrowsAsync<InvalidDataException>(() => deletion.WaitAsync(TimeSpan.FromSeconds(8)));
                    Assert.False(holder.HasExited);
                    Assert.Equal(replacementIdentity, await LinuxFileIdentityAsync(target));
                    Assert.Equal(bytes, await File.ReadAllBytesAsync(target));
                }

                await holder.StandardInput.WriteLineAsync("release");
                Assert.Equal(expectedHash, await holder.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5)));
                await holder.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                Assert.True(holder.ExitCode == 0, await errors);
                if (!replaceOriginal)
                {
                    await deletion.WaitAsync(TimeSpan.FromSeconds(8));
                    Assert.False(File.Exists(target));
                }
                Assert.Equal(1, Volatile.Read(ref before));
                Assert.Equal(1, Volatile.Read(ref after));
            }
            finally
            {
                if (!holder.HasExited)
                {
                    holder.StandardInput.Close();
                    await holder.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                }
                if (deletion != null && !deletion.IsCompleted)
                    await Record.ExceptionAsync(() => deletion.WaitAsync(TimeSpan.FromSeconds(8)));
            }
        }
        finally { folder.Delete(true); }
    }

}
