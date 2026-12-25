using BookOfEternityClient.Core;
using BookOfEternityClient.Services.GmRuntime;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class GmOrdinaryMutationSharingWaitTests
{
    [Theory]
    [InlineData("main","write")]
    [InlineData("main","append")]
    [InlineData("main","delete")]
    [InlineData("canonical","write")]
    [InlineData("canonical","append")]
    [InlineData("canonical","delete")]
    [InlineData("target","write")]
    [InlineData("target","append")]
    [InlineData("target","delete")]
    public async Task ExactOriginalOrdinaryMutationWaitsAndCommitsOnce(string scope,string operation)
    {
        if(!OperatingSystem.IsLinux()&&!OperatingSystem.IsWindows())return;
        var root=Path.Combine(Path.GetTempPath(),"boe-mutation-wait-"+Guid.NewGuid().ToString("N"));
        const string path="game_state/mutation-wait.txt",beforeText="Исходные данные",delta=" + изменение";
        try
        {
            var seed=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance);
            seed.EnsureDirectoryStructure();
            await seed.WriteFileAtomicAsync(path,beforeText);
            var full=seed.ResolvePath(path);
            var before=File.ReadAllBytes(full);
            var reached=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            int reads=0,plans=0,members=0,commits=0;
            var files=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance,
                PhysicalLoadTransactionOperations.Instance,new FileSystemManagerHooks {
                    MainOwnerLockContendedAsync=()=>{if(scope=="main")reached.TrySetResult();return Task.CompletedTask;},
                    CanonicalWriteLockContendedAsync=()=>{if(scope=="canonical")reached.TrySetResult();return Task.CompletedTask;},
                    BeforeCanonicalReadOpenAsync=relative=>{
                        if(scope=="target"&&relative==path&&Interlocked.Increment(ref reads)>=2)reached.TrySetResult();
                        return Task.CompletedTask;},
                    LocalPublicationObserver=(phase,_)=>{
                        if(phase==TrustedLocalPublicationPhase.IntentPublished)Interlocked.Increment(ref plans);
                        if(phase==TrustedLocalPublicationPhase.MemberPublished)Interlocked.Increment(ref members);
                        if(phase==TrustedLocalPublicationPhase.Committed)Interlocked.Increment(ref commits);
                    }
                });
            var lockPath=scope switch {
                "main"=>Path.Combine(root,".boe_runtime/locks/gm-main-owner.lock"),
                "canonical"=>seed.CanonicalWriteLockPath,
                _=>full
            };
            FileStream? heldTarget=scope=="target"?new FileStream(full,FileMode.Open,FileAccess.ReadWrite,FileShare.None):null;
            IDisposable holder=scope switch {
                "main"=>await GmMainOwnerGuard.AcquireAsync(seed.BasePath,attempts:1),
                "canonical"=>new FileStream(lockPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None),
                _=>heldTarget!
            };
            Task? pending=null;
            try
            {
                var sharing=Assert.ThrowsAny<IOException>(()=>
                {using var independent=new FileStream(lockPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None);});
                Assert.True(FileSystemManager.IsSupportedConstructorSharingFailure(sharing));
                using(ExecutionContext.SuppressFlow())
                    pending=Task.Run(async()=>{
                        if(operation=="write")await files.WriteFileAtomicAsync(path,delta);
                        else if(operation=="append")await files.AppendFileAtomicAsync(path,delta);
                        else files.DeleteFile(path);
                    });
                await reached.Task.WaitAsync(TimeSpan.FromSeconds(8));
                await Task.Delay(TimeSpan.FromSeconds(scope=="target"?3:18));
                Assert.False(pending.IsCompleted);
                Assert.Equal(0,Volatile.Read(ref plans));
                Assert.Equal(0,Volatile.Read(ref members));
                Assert.Equal(0,Volatile.Read(ref commits));
                if(heldTarget!=null)
                {
                    heldTarget.Position=0;var copy=new byte[before.Length];heldTarget.ReadExactly(copy);
                    Assert.Equal(before,copy);Assert.Equal(-1,heldTarget.ReadByte());
                }
                else Assert.Equal(before,File.ReadAllBytes(full));
            }
            finally
            {
                holder.Dispose();
                if(pending!=null&&!pending.IsCompleted)
                    await Record.ExceptionAsync(()=>pending.WaitAsync(TimeSpan.FromSeconds(10)));
            }
            Assert.NotNull(pending);
            await pending!.WaitAsync(TimeSpan.FromSeconds(10));
            if(operation=="delete")Assert.False(File.Exists(full));
            else Assert.Equal(operation=="write"?delta:beforeText+delta,File.ReadAllText(full));
            Assert.Equal(1,plans);Assert.Equal(1,members);Assert.Equal(1,commits);
            using var next=await GmMainOwnerGuard.AcquireAsync(files.BasePath,attempts:1);
            using var canonical=new FileStream(seed.CanonicalWriteLockPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
        }
        finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }

    [Fact]
    public async Task OriginalOrdinaryWriteWaitsAcrossOverlappingCanonicalAndMainRecordHolders()
    {
        if(!OperatingSystem.IsLinux()&&!OperatingSystem.IsWindows())return;
        var root=Path.Combine(Path.GetTempPath(),"boe-ordinary-overlapping-wait-"+Guid.NewGuid().ToString("N"));
        const string path="game_state/overlapping-ordinary-write.txt";
        try
        {
            var seed=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance);seed.EnsureDirectoryStructure();
            await seed.WriteFileAtomicAsync(path,"original");
            var identity=new GmSessionRunIdentity(seed.BasePath,Guid.NewGuid().ToString("N"),Guid.Empty.ToString("N"),1,
                OperatingSystem.IsWindows()?GmSessionRunBackend.WindowsJob:GmSessionRunBackend.LinuxSupervisor,
                Guid.NewGuid().ToString("N"),"fixture-boot");
            var stopped=new GmSessionRunRecord(1,identity,GmSessionRunDisposition.Stopped,
                new(identity,GmSessionRunStopKind.OwnedScopeEmpty,identity.BootId));
            var record=Path.Combine(root,".boe_runtime/gm-runs/main.json");
            Directory.CreateDirectory(Path.GetDirectoryName(record)!);
            var original=GmSessionRunRecordCodec.Encode(stopped);File.WriteAllBytes(record,original);
            var reached=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var secondHolderReady=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            int callbacks=0,commits=0;
            var files=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance,
                PhysicalLoadTransactionOperations.Instance,new FileSystemManagerHooks{
                    CanonicalWriteLockContendedAsync=async()=>{
                        if(Interlocked.Increment(ref callbacks)==1){reached.TrySetResult();await secondHolderReady.Task;}
                    },
                    LocalPublicationObserver=(phase,_)=>{if(phase==TrustedLocalPublicationPhase.Committed)Interlocked.Increment(ref commits);}
                });
            using var canonicalHolder=new FileStream(seed.CanonicalWriteLockPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
            Task pending;
            using(ExecutionContext.SuppressFlow())pending=Task.Run(()=>files.WriteFileAtomicAsync(path,"desired"));
            FileStream? rawHolder=null;
            try
            {
                await reached.Task.WaitAsync(TimeSpan.FromSeconds(8));
                rawHolder=new FileStream(record,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
                var conflict=Assert.ThrowsAny<IOException>(()=>
                {using var other=new FileStream(record,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);});
                Assert.True(FileSystemManager.IsSupportedConstructorSharingFailure(conflict));
                secondHolderReady.TrySetResult();
                await Task.Delay(TimeSpan.FromSeconds(3));Assert.False(pending.IsCompleted);
                Assert.Equal(0,commits);Assert.Equal("original",File.ReadAllText(seed.ResolvePath(path)));
                rawHolder.Dispose();rawHolder=null;
                await Task.Delay(TimeSpan.FromMilliseconds(250));Assert.False(pending.IsCompleted);
            }
            finally
            {
                secondHolderReady.TrySetResult();rawHolder?.Dispose();canonicalHolder.Dispose();
                if(!pending.IsCompleted)await Record.ExceptionAsync(()=>pending.WaitAsync(TimeSpan.FromSeconds(10)));
            }
            await pending.WaitAsync(TimeSpan.FromSeconds(10));Assert.Equal("desired",File.ReadAllText(seed.ResolvePath(path)));
            Assert.Equal(1,commits);Assert.Equal(original,File.ReadAllBytes(record));
        }
        finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }

    [Fact]
    public async Task OrdinaryPublicWriteWaitsForOriginalStoppedRecordBeforeAdmission()
    {
        if(!OperatingSystem.IsLinux()&&!OperatingSystem.IsWindows())return;
        var root=Path.Combine(Path.GetTempPath(),"boe-ordinary-record-wait-"+Guid.NewGuid().ToString("N"));
        const string path="game_state/stopped-record-mutation.txt";
        try
        {
            var seed=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance);seed.EnsureDirectoryStructure();
            await seed.WriteFileAtomicAsync(path,"original");
            var identity=new GmSessionRunIdentity(seed.BasePath,Guid.NewGuid().ToString("N"),Guid.Empty.ToString("N"),1,
                OperatingSystem.IsWindows()?GmSessionRunBackend.WindowsJob:GmSessionRunBackend.LinuxSupervisor,
                Guid.NewGuid().ToString("N"),"fixture-boot");
            var stopped=new GmSessionRunRecord(1,identity,GmSessionRunDisposition.Stopped,
                new(identity,GmSessionRunStopKind.OwnedScopeEmpty,identity.BootId));
            var record=Path.Combine(root,".boe_runtime/gm-runs/main.json");
            Directory.CreateDirectory(Path.GetDirectoryName(record)!);
            var original=GmSessionRunRecordCodec.Encode(stopped);File.WriteAllBytes(record,original);
            var files=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance);
            using var holder=new FileStream(record,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
            var sharing=Assert.ThrowsAny<IOException>(()=>
            {using var other=new FileStream(record,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);});
            Assert.True(FileSystemManager.IsSupportedConstructorSharingFailure(sharing));
            var started=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Task pending;
            using(ExecutionContext.SuppressFlow())pending=Task.Run(async()=>{started.TrySetResult();await files.WriteFileAtomicAsync(path,"desired");});
            try
            {
                await started.Task.WaitAsync(TimeSpan.FromSeconds(5));await Task.Delay(TimeSpan.FromSeconds(3));
                Assert.False(pending.IsCompleted);Assert.Equal("original",File.ReadAllText(seed.ResolvePath(path)));
                using var next=await GmMainOwnerGuard.AcquireAsync(files.BasePath,attempts:1);
            }
            finally
            {
                holder.Dispose();
                if(!pending.IsCompleted)await Record.ExceptionAsync(()=>pending.WaitAsync(TimeSpan.FromSeconds(10)));
            }
            await pending.WaitAsync(TimeSpan.FromSeconds(10));Assert.Equal("desired",File.ReadAllText(seed.ResolvePath(path)));
            Assert.Equal(original,File.ReadAllBytes(record));
        }
        finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }

    [Theory]
    [InlineData("main")]
    [InlineData("canonical")]
    [InlineData("target")]
    public async Task OrdinaryExactPhysicalWaitCancelsWithoutMutation(string scope)
    {
        if(!OperatingSystem.IsLinux()&&!OperatingSystem.IsWindows())return;
        var root=Path.Combine(Path.GetTempPath(),"boe-mutation-cancel-"+Guid.NewGuid().ToString("N"));
        const string path="game_state/mutation-cancel.txt",data="Исходные данные";
        try
        {
            var seed=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance);seed.EnsureDirectoryStructure();
            await seed.WriteFileAtomicAsync(path,data);
            var full=seed.ResolvePath(path);var before=File.ReadAllBytes(full);
            var reached=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);int reads=0;
            var files=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance,
                PhysicalLoadTransactionOperations.Instance,new FileSystemManagerHooks {
                    MainOwnerLockContendedAsync=()=>{if(scope=="main")reached.TrySetResult();return Task.CompletedTask;},
                    CanonicalWriteLockContendedAsync=()=>{if(scope=="canonical")reached.TrySetResult();return Task.CompletedTask;},
                    BeforeCanonicalReadOpenAsync=relative=>{
                        if(scope=="target"&&relative==path&&Interlocked.Increment(ref reads)>=2)reached.TrySetResult();
                        return Task.CompletedTask;}
                });
            using var token=new CancellationTokenSource();
            var lease=scope=="target"?await files.AcquireCanonicalWriteLeaseAsync():null;
            var holder=scope switch {
                "main"=>(IDisposable)await GmMainOwnerGuard.AcquireAsync(seed.BasePath,attempts:1),
                "canonical"=>new FileStream(seed.CanonicalWriteLockPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None),
                _=>new FileStream(full,FileMode.Open,FileAccess.ReadWrite,FileShare.None)
            };
            try
            {
                Task operation;
                if(scope=="target")operation=files.ReadLocalFileBytesAsync(lease!,path,token.Token,waitForOrdinaryMutationSharing:true);
                else
                {
                    using(ExecutionContext.SuppressFlow())
                        operation=Task.Run(async()=>{await using var acquired=await files.AcquireCanonicalWriteLeaseAsync(cancellationToken:token.Token);});
                }
                await reached.Task.WaitAsync(TimeSpan.FromSeconds(8));
                Assert.False(operation.IsCompleted);token.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>operation.WaitAsync(TimeSpan.FromSeconds(8)));
            }
            finally{holder.Dispose();if(lease!=null)await lease.DisposeAsync();}
            Assert.Equal(before,File.ReadAllBytes(full));
            using var next=await GmMainOwnerGuard.AcquireAsync(files.BasePath,attempts:1);
            using var canonical=new FileStream(seed.CanonicalWriteLockPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
        }
        finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
}
