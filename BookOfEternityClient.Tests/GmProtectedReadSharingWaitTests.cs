using System.Reflection;
using BookOfEternityClient.Core;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class GmProtectedReadSharingWaitTests
{
    [Theory]
    [InlineData("async-release")]
    [InlineData("sync-release")]
    [InlineData("async-cancel")]
    [InlineData("async-disposed-lease")]
    public async Task ProtectedReaderWaitsOnlyOnRealOpenWithOriginalDeclaredLease(string mode)
    {
        if(!OperatingSystem.IsLinux()&&!OperatingSystem.IsWindows())return;
        var root=Path.Combine(Path.GetTempPath(),"boe-protected-file-wait-"+Guid.NewGuid().ToString("N"));
        const string path="game_state/protected-read.txt",data="Original protected data";
        try
        {
            var files=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance);
            files.EnsureDirectoryStructure();
            await files.WriteFileAtomicAsync(path,data);
            var full=files.ResolvePath(path);var original=File.ReadAllBytes(full);
            var lease=await files.AcquireCanonicalWriteLeaseAsync();
            using var cancellation=new CancellationTokenSource();
            var started=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Task<byte[]?>? pending=null;
            try
            {
                using(var held=new FileStream(full,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
                {
                    var error=Assert.ThrowsAny<IOException>(()=>
                    {using var independent=new FileStream(full,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);});
                    Assert.True(FileSystemManager.IsSupportedConstructorSharingFailure(error));
                    if(mode=="sync-release")
                    {
                        // Directly exercise the existing protected synchronous
                        // physical leaf, not the ordinary/cached public router.
                        var sync=typeof(FileSystemManager).GetMethod("ReadFileSnapshotUncachedT607Original",
                            BindingFlags.Instance|BindingFlags.NonPublic);
                        Assert.NotNull(sync);
                        pending=Task.Run(()=>{
                            started.TrySetResult();
                            return ((FileSystemManager.CanonicalFileReadSnapshot?)sync!.Invoke(files,new object?[]{path,null,lease}))?.Content;
                        });
                        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    }
                    else pending=files.ReadOriginalFileBytesAsync(lease,path,cancellation.Token);
                    await Task.Delay(TimeSpan.FromSeconds(2.5));
                    Assert.False(pending.IsCompleted);
                    held.Position=0;var copy=new byte[original.Length];held.ReadExactly(copy);
                    Assert.Equal(original,copy);Assert.Equal(-1,held.ReadByte());
                    if(mode=="async-cancel")
                    {
                        cancellation.Cancel();
                        await Assert.ThrowsAnyAsync<OperationCanceledException>(async()=>await pending.WaitAsync(TimeSpan.FromSeconds(5)));
                    }
                    if(mode=="async-disposed-lease")
                    {
                        await lease.DisposeAsync();
                        await Assert.ThrowsAsync<InvalidOperationException>(async()=>await pending.WaitAsync(TimeSpan.FromSeconds(5)));
                    }
                }
                if(mode.EndsWith("-release",StringComparison.Ordinal))
                    Assert.Equal(original,await pending!.WaitAsync(TimeSpan.FromSeconds(5)));
                Assert.Equal(original,File.ReadAllBytes(full));
                if(lease.IsActive)Assert.Equal(original,await files.ReadOriginalFileBytesAsync(lease,path));
            }
            finally
            {
                cancellation.Cancel();
                if(pending!=null&&!pending.IsCompleted)await Record.ExceptionAsync(()=>pending.WaitAsync(TimeSpan.FromSeconds(10)));
                await lease.DisposeAsync();
            }
            await using var fresh=await files.AcquireCanonicalWriteLeaseAsync();
            Assert.Equal(original,await files.ReadOriginalFileBytesAsync(fresh,path));
        }
        finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
    [Fact]
    public async Task DeferredProtectedReadCannotReturnMissingUnderDisposedDeclaredLease()
    {
        if(!OperatingSystem.IsLinux()&&!OperatingSystem.IsWindows())return;
        var root=Path.Combine(Path.GetTempPath(),"boe-protected-read-stale-null-"+Guid.NewGuid().ToString("N"));
        const string path="game_state/protected-read.txt";
        try
        {
            var seed=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance);
            seed.EnsureDirectoryStructure();
            await seed.WriteFileAtomicAsync(path,"original");
            var full=seed.ResolvePath(path);
            var retryEntered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var proceed=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            int opens=0,armed=0;
            var files=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance,
                PhysicalLoadTransactionOperations.Instance,new FileSystemManagerHooks {
                    BeforeCanonicalReadOpenAsync=relative=>{
                        if(relative==path && Volatile.Read(ref armed)!=0 && Interlocked.Increment(ref opens)==2)
                        {retryEntered.TrySetResult();return proceed.Task;}
                        return Task.CompletedTask;
                    }
                });
            var lease=await files.AcquireCanonicalWriteLeaseAsync();
            var holder=new FileStream(full,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
            Task<byte[]?>? waiting=null;
            try
            {
                Volatile.Write(ref armed,1);
                waiting=files.ReadOriginalFileBytesAsync(lease,path);
                if(await Task.WhenAny(retryEntered.Task,waiting).WaitAsync(TimeSpan.FromSeconds(5))==waiting)
                    Assert.Fail("The actual protected open did not reach its deferred retry.");
                Assert.True(retryEntered.Task.IsCompletedSuccessfully);
                await lease.DisposeAsync();
                holder.Dispose();File.Delete(full);
                proceed.TrySetResult();
                await Assert.ThrowsAsync<InvalidOperationException>(async()=>await waiting.WaitAsync(TimeSpan.FromSeconds(5)));
            }
            finally
            {
                holder.Dispose();proceed.TrySetResult();
                if(waiting!=null&&!waiting.IsCompleted)await Record.ExceptionAsync(()=>waiting.WaitAsync(TimeSpan.FromSeconds(5)));
                await lease.DisposeAsync();
            }
        }
        finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
}
