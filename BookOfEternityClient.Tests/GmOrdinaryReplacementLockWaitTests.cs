using BookOfEternityClient.Core;
using BookOfEternityClient.Services.GmRuntime;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class GmOrdinaryReplacementLockWaitTests
{
    [Theory]
    [InlineData("main",false)]
    [InlineData("lifecycle",false)]
    [InlineData("canonical",false)]
    [InlineData("main",true)]
    [InlineData("lifecycle",true)]
    [InlineData("canonical",true)]
    public async Task ReplacementWaitsForExactHeldPhysicalScopeOrExplicitCancellation(string scope,bool cancel)
    {
        if(!OperatingSystem.IsLinux() && !OperatingSystem.IsWindows())return;
        var root=Path.Combine(Path.GetTempPath(),"boe-ordinary-replacement-wait-"+Guid.NewGuid().ToString("N"));
        const string path="game_state/old-owner.json";
        try
        {
            var seed=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance);
            seed.EnsureDirectoryStructure();
            await seed.WriteFileAtomicAsync(path,"{\"old\":true}");
            var full=seed.ResolvePath(path);
            var before=File.ReadAllBytes(full);
            await using(var initial=await seed.AcquireSessionLifecycleLeaseAsync()){}
            using var cancellation=new CancellationTokenSource();
            var files=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance);
            var started=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var lockPath=scope switch {
                "main"=>Path.Combine(root,".boe_runtime/locks/gm-main-owner.lock"),
                "lifecycle"=>seed.SessionLifecycleLockPath,
                _=>seed.CanonicalWriteLockPath
            };
            IDisposable holder=scope=="main"?await GmMainOwnerGuard.AcquireAsync(seed.BasePath,attempts:1):
                new FileStream(lockPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
            Task? operation=null;
            try
            {
                var sharing=Assert.ThrowsAny<IOException>(()=>
                {using var independent=new FileStream(lockPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None);});
                Assert.True(FileSystemManager.IsSupportedConstructorSharingFailure(sharing));
                using(ExecutionContext.SuppressFlow())
                    operation=Task.Run(async()=>{
                        started.TrySetResult();
                        if(!cancel){await files.ClearGameStateAsync();return;}
                        await using var lifecycle=await files.AcquireReplacementLifecycleLeaseAsync(cancellation.Token);
                        await using var replacement=await files.AcquireSessionReplacementWriteLeaseAsync(lifecycle,cancellation.Token);
                        // This row requests only acquisition; neither cancellation
                        // nor successful lease materialization may clear old data.
                    });
                await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
                // The positive row outlives the real old 200x50ms lock
                // budget in the predecessor, not an artificial shorter one.
                await Task.Delay(cancel?TimeSpan.FromSeconds(1):TimeSpan.FromSeconds(18));
                Assert.False(operation.IsCompleted);
                Assert.Equal(before,File.ReadAllBytes(full));
                if(cancel)
                {
                    cancellation.Cancel();
                    await Assert.ThrowsAnyAsync<OperationCanceledException>(async()=>
                        await operation.WaitAsync(TimeSpan.FromSeconds(8)));
                    Assert.Equal(before,File.ReadAllBytes(full));
                }
            }
            finally
            {
                holder.Dispose();
                if(operation!=null&&!operation.IsCompleted)
                    await Record.ExceptionAsync(()=>operation.WaitAsync(TimeSpan.FromSeconds(10)));
            }
            Assert.NotNull(operation);
            if(!cancel)
            {
                await operation!.WaitAsync(TimeSpan.FromSeconds(10));
                Assert.False(File.Exists(full));
            }
            else Assert.Equal(before,File.ReadAllBytes(full));
            using var next=await GmMainOwnerGuard.AcquireAsync(files.BasePath,attempts:1);
        }
        finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }

    [Theory]
    [InlineData("main",false)]
    [InlineData("main",true)]
    [InlineData("lifecycle",false)]
    [InlineData("lifecycle",true)]
    public async Task OriginalPhysicalScopeRejectsChangedOccupiedIdentity(string kind,bool independent)
    {
        Assert.True(OperatingSystem.IsLinux(),"Actual independent flock control requires Linux.");
        var root=Path.Combine(Path.GetTempPath(),"boe-original-physical-lock-identity-"+Guid.NewGuid().ToString("N"));
        const string sentinel="game_state/old-owner.json";
        try
        {
            var seed=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance);
            seed.EnsureDirectoryStructure();
            await seed.WriteFileAtomicAsync(sentinel,"{\"original\":true}");
            var bytes=File.ReadAllBytes(seed.ResolvePath(sentinel));
            await using(var initial=await seed.AcquireSessionLifecycleLeaseAsync()){}
            var path=kind=="main"?Path.Combine(root,".boe_runtime/locks/gm-main-owner.lock"):seed.SessionLifecycleLockPath;
            var displaced=path+".fixture-displaced";
            var lockBytes=File.ReadAllBytes(path);
            var oldIdentity=TrustedLocalFileScope.ProbeWithIdentity(path).Identity;
            Assert.NotNull(oldIdentity);
            var start=new System.Diagnostics.ProcessStartInfo("python3")
            {UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
            foreach(var arg in new[]{"-c",
                "import fcntl,sys; f=open(sys.argv[1],'r+b'); fcntl.flock(f,fcntl.LOCK_EX); print('held',flush=True); sys.stdin.readline(); f.close()",
                path})start.ArgumentList.Add(arg);
            using var holder=System.Diagnostics.Process.Start(start)!;
            var errors=holder.StandardError.ReadToEndAsync();
            var waiting=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var proceed=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(15));
            Task? operation=null;
            var grants=0;
            async Task WaitAtSharing()
            {waiting.TrySetResult();await proceed.Task.WaitAsync(deadline.Token);}
            var fs=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance,
                PhysicalLoadTransactionOperations.Instance,new FileSystemManagerHooks {
                    SessionLifecycleLockContendedAsync=WaitAtSharing
                });
            async Task AcquireOriginal()
            {
                if(kind=="main")
                {
                    using var original=await GmMainOwnerGuard.AcquireAsync(root,deadline.Token,
                        contended:WaitAtSharing,waitForOriginalSharing:independent);
                    Interlocked.Increment(ref grants);
                    original.Validate();
                }
                else
                {
                    await using var original=independent
                        ?await fs.AcquireReplacementLifecycleLeaseAsync(deadline.Token)
                        :await fs.AcquireSessionLifecycleLeaseAsync();
                    Interlocked.Increment(ref grants);
                }
            }
            try
            {
                Assert.Equal("held",await holder.StandardOutput.ReadLineAsync().WaitAsync(deadline.Token));
                var exact=Assert.ThrowsAny<IOException>(()=>
                {using var probe=new FileStream(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None);});
                Assert.True(FileSystemManager.IsSupportedConstructorSharingFailure(exact));
                using(ExecutionContext.SuppressFlow())operation=Task.Run(AcquireOriginal);
                await waiting.Task.WaitAsync(deadline.Token);
                Assert.False(operation.IsCompleted);
                File.Move(path,displaced);
                File.WriteAllBytes(path,lockBytes);
                var newIdentity=TrustedLocalFileScope.ProbeWithIdentity(path).Identity;
                Assert.NotNull(newIdentity);Assert.NotEqual(oldIdentity,newIdentity);
                Assert.Equal(oldIdentity,TrustedLocalFileScope.ProbeWithIdentity(displaced).Identity);
                proceed.TrySetResult();
                var error=await Record.ExceptionAsync(()=>operation.WaitAsync(TimeSpan.FromSeconds(7)));
                Assert.False(holder.HasExited);
                Assert.Equal(0,grants);
                Assert.IsType<InvalidDataException>(error);
                Assert.Equal(oldIdentity,TrustedLocalFileScope.ProbeWithIdentity(displaced).Identity);
                Assert.Equal(newIdentity,TrustedLocalFileScope.ProbeWithIdentity(path).Identity);
                Assert.Equal(lockBytes,File.ReadAllBytes(path));
                Assert.Equal(bytes,File.ReadAllBytes(seed.ResolvePath(sentinel)));
            }
            finally
            {
                proceed.TrySetResult();deadline.Cancel();
                if(!holder.HasExited)await holder.StandardInput.WriteLineAsync("release");
                await holder.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(4));
                Assert.True(holder.ExitCode==0,await errors);
                if(operation!=null)await Record.ExceptionAsync(()=>operation.WaitAsync(TimeSpan.FromSeconds(4)));
            }
            // A new independent acquisition can now open the current identity.
            using(var fresh=await GmMainOwnerGuard.AcquireAsync(root,attempts:1))fresh.Validate();
            await using(var fresh=await seed.AcquireReplacementLifecycleLeaseAsync()){}
        }
        finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }

    [Fact]
    public async Task OriginalQuiescentRecordChangedDuringOwnerWaitIsNotAdopted()
    {
        if(!OperatingSystem.IsLinux()&&!OperatingSystem.IsWindows())return;
        var root=Path.Combine(Path.GetTempPath(),"boe-ordinary-replacement-identity-"+Guid.NewGuid().ToString("N"));
        const string path="game_state/old-owner.json";
        try
        {
            var seed=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance);
            seed.EnsureDirectoryStructure();
            await seed.WriteFileAtomicAsync(path,"{\"old\":true}");
            var full=seed.ResolvePath(path);
            var before=File.ReadAllBytes(full);
            var recordPath=Path.Combine(root,".boe_runtime/gm-runs/main.json");
            var first=Stopped(seed.BasePath,1);
            Directory.CreateDirectory(Path.GetDirectoryName(recordPath)!);
            File.WriteAllBytes(recordPath,GmSessionRunRecordCodec.Encode(first));
            using var owner=await GmMainOwnerGuard.AcquireAsync(seed.BasePath,attempts:1);
            var contended=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var files=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance,
                PhysicalLoadTransactionOperations.Instance,new FileSystemManagerHooks {
                    MainOwnerLockContendedAsync=()=>{contended.TrySetResult();return Task.CompletedTask;}
                });
            var operation=files.ClearGameStateAsync();
            try
            {
                await contended.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.False(operation.IsCompleted);
                var changed=Stopped(seed.BasePath,first.Identity.Epoch+1);
                var changedBytes=GmSessionRunRecordCodec.Encode(changed);
                // Explicit owned-fixture record replacement while the other
                // original guard is held; no game data mutation is allowed.
                File.WriteAllBytes(recordPath,changedBytes);
                owner.Dispose();
                await Assert.ThrowsAsync<IOException>(()=>operation.WaitAsync(TimeSpan.FromSeconds(10)));
                Assert.Equal(before,File.ReadAllBytes(full));
                Assert.Equal(changedBytes,File.ReadAllBytes(recordPath));
            }
            finally
            {
                owner.Dispose();
                if(!operation.IsCompleted)await Record.ExceptionAsync(()=>operation.WaitAsync(TimeSpan.FromSeconds(10)));
            }
        }
        finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }

    [Theory]
    [InlineData("lifecycle")]
    [InlineData("canonical")]
    [InlineData("replacement")]
    public async Task SameFlowOwnedPhysicalScopeIsNotIndefiniteContention(string scope)
    {
        var root=Path.Combine(Path.GetTempPath(),"boe-replacement-self-wait-"+Guid.NewGuid().ToString("N"));
        try
        {
            var files=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance);
            files.EnsureDirectoryStructure();
            var other=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance);
            using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(25));
            if(scope=="canonical")
            {
                await using var canonical=await files.AcquireCanonicalWriteLeaseAsync();
                await Assert.ThrowsAnyAsync<IOException>(async()=>{
                    await using var nested=await other.AcquireReplacementLifecycleLeaseAsync(deadline.Token);
                    await using var refused=await other.AcquireSessionReplacementWriteLeaseAsync(nested,deadline.Token);
                });
            }
            else
            {
                await using var lifecycle=await files.AcquireReplacementLifecycleLeaseAsync();
                if(scope=="lifecycle")
                    await Assert.ThrowsAnyAsync<IOException>(async()=>
                    {await using var refused=await other.AcquireReplacementLifecycleLeaseAsync(deadline.Token);});
                else
                {
                    await using var original=await files.AcquireSessionReplacementWriteLeaseAsync(lifecycle);
                    await Assert.ThrowsAnyAsync<IOException>(async()=>
                    {await using var refused=await files.AcquireSessionReplacementWriteLeaseAsync(lifecycle,deadline.Token);});
                }
            }
            using var next=await GmMainOwnerGuard.AcquireAsync(files.BasePath,attempts:1);
        }
        finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }

    [Theory]
    [InlineData(false,false)]
    [InlineData(false,true)]
    [InlineData(true,false)]
    public async Task OrdinaryReplacementWaitsOnOriginalStoppedRecordWithoutRetainingProvisionalGuard(bool guarded,bool cancel)
    {
        if(!OperatingSystem.IsLinux()&&!OperatingSystem.IsWindows())return;
        var root=Path.Combine(Path.GetTempPath(),"boe-replacement-record-wait-"+Guid.NewGuid().ToString("N"));
        const string path="game_state/stopped-record-wait.txt";
        try
        {
            var seed=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance);seed.EnsureDirectoryStructure();
            await seed.WriteFileAtomicAsync(path,"original");
            var full=seed.ResolvePath(path);var before=File.ReadAllBytes(full);
            var record=Path.Combine(root,".boe_runtime/gm-runs/main.json");
            Directory.CreateDirectory(Path.GetDirectoryName(record)!);
            var original=GmSessionRunRecordCodec.Encode(Stopped(seed.BasePath,1));File.WriteAllBytes(record,original);
            var reached=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var files=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance,
                PhysicalLoadTransactionOperations.Instance,new FileSystemManagerHooks {
                    MainOwnerLockContendedAsync=()=>{reached.TrySetResult();return Task.CompletedTask;}
                });
            using var token=new CancellationTokenSource();
            var mainHolder=guarded?await GmMainOwnerGuard.AcquireAsync(seed.BasePath,attempts:1):null;
            FileStream? holder=guarded?null:new FileStream(record,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
            Task? pending=null;
            try
            {
                using(ExecutionContext.SuppressFlow())pending=Task.Run(async()=>{
                    if(cancel){await using var acquired=await files.AcquireReplacementLifecycleLeaseAsync(token.Token);}
                    else await files.ClearGameStateAsync();
                });
                if(guarded)
                {
                    await reached.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    holder=new FileStream(record,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
                    mainHolder!.Dispose();mainHolder=null;
                }
                var sharing=Assert.ThrowsAny<IOException>(()=>
                {using var other=new FileStream(record,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);});
                Assert.True(FileSystemManager.IsSupportedConstructorSharingFailure(sharing));
                await Task.Delay(TimeSpan.FromSeconds(3));Assert.False(pending.IsCompleted);
                Assert.Equal(before,File.ReadAllBytes(full));
                // Exact guarded metadata retry must unwind the provisional guard
                // rather than holding it while waiting on the original record.
                var limit=DateTime.UtcNow+TimeSpan.FromSeconds(5);GmMainOwnerGuard? otherGuard=null;
                while(otherGuard==null&&DateTime.UtcNow<limit)
                {
                    try{otherGuard=await GmMainOwnerGuard.AcquireAsync(seed.BasePath,attempts:1);}
                    catch(IOException error)when(FileSystemManager.IsSupportedConstructorSharingFailure(error)){await Task.Delay(50);}
                }
                Assert.NotNull(otherGuard);otherGuard!.Dispose();
                if(cancel)
                {
                    token.Cancel();
                    await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>pending.WaitAsync(TimeSpan.FromSeconds(8)));
                }
            }
            finally
            {
                holder?.Dispose();mainHolder?.Dispose();
                if(pending!=null&&!pending.IsCompleted)await Record.ExceptionAsync(()=>pending.WaitAsync(TimeSpan.FromSeconds(10)));
            }
            Assert.NotNull(pending);
            if(!cancel)
            {
                await pending!.WaitAsync(TimeSpan.FromSeconds(10));Assert.False(File.Exists(full));
            }
            else Assert.Equal(before,File.ReadAllBytes(full));
            Assert.Equal(original,File.ReadAllBytes(record));
            using var available=await GmMainOwnerGuard.AcquireAsync(files.BasePath,attempts:1);
        }
        finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }

    private static GmSessionRunRecord Stopped(string root,long epoch)
    {
        var id=new GmSessionRunIdentity(root,Guid.NewGuid().ToString("N"),Guid.Empty.ToString("N"),epoch,
            OperatingSystem.IsWindows()?GmSessionRunBackend.WindowsJob:GmSessionRunBackend.LinuxSupervisor,
            Guid.NewGuid().ToString("N"),"fixture-boot");
        return new GmSessionRunRecord(1,id,GmSessionRunDisposition.Stopped,
            new(id,GmSessionRunStopKind.OwnedScopeEmpty,id.BootId));
    }
}
