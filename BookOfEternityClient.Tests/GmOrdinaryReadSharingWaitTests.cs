using System.Text;
using BookOfEternityClient.Core;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class GmOrdinaryReadSharingWaitTests
{
    [Theory]
    [InlineData("async-text")]
    [InlineData("sync-text")]
    [InlineData("bound-text")]
    [InlineData("stream")]
    [InlineData("cancel-bytes")]
    [InlineData("cancel-stream")]
    [InlineData("default-off-stream")]
    public async Task OriginalReadWaitsForRealOrdinaryConstructorSharing(string mode)
    {
        if(!OperatingSystem.IsLinux() && !OperatingSystem.IsWindows())return;
        var root=Path.Combine(Path.GetTempPath(),"boe-read-wait-"+Guid.NewGuid().ToString("N"));
        const string path="game_state/read-sharing.txt",data="Тишина ничего не требует.\n";
        try
        {
            var files=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance);
            files.EnsureDirectoryStructure();
            await files.WriteFileAtomicAsync(path,data);
            var full=files.ResolvePath(path);
            var before=File.ReadAllBytes(full);
            var bound=mode is "bound-text" or "stream" or "cancel-stream" or "default-off-stream";
            var lease=bound?await files.AcquireCanonicalWriteLeaseAsync():null;
            try
            {
                using var cancellation=new CancellationTokenSource();
                async Task<string?> StreamRead()
                {
                    await using var current=await files.OpenReadOnlyOrdinaryFileAsync(lease!,path,
                        cancellation.Token);
                    Assert.NotNull(current);
                    using var buffer=new MemoryStream();
                    try {await current!.Stream.CopyToAsync(buffer,cancellation.Token);current.Complete();}
                    catch{current!.Abandon();throw;}
                    return Encoding.UTF8.GetString(buffer.ToArray()).TrimStart('\uFEFF');
                }
                Task<string?> pending;
                var synchronousStarted=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                using(var held=new FileStream(full,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
                {
                    var sharing=Assert.ThrowsAny<IOException>(()=>
                    {using var other=new FileStream(full,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);});
                    Assert.True(FileSystemManager.IsSupportedConstructorSharingFailure(sharing));
                    if(mode=="default-off-stream")
                    {
                        var refusal=await Assert.ThrowsAnyAsync<IOException>(async()=>
                        {
                            await using var unexpected=await files.OpenOrdinaryReadFileAsync(lease!,path,
                                cancellation.Token,retryTransientOpen:false).WaitAsync(TimeSpan.FromSeconds(5));
                            unexpected?.Abandon();
                        });
                        Assert.True(FileSystemManager.IsSupportedConstructorSharingFailure(refusal));
                        return;
                    }
                    pending=mode switch {
                        "sync-text"=>Task.Run(()=>{synchronousStarted.TrySetResult();return files.ReadFileSync(path);}),
                        "bound-text"=>files.ReadFileAsync(lease!,path),
                        "stream" or "cancel-stream"=>StreamRead(),
                        "cancel-bytes"=>ReadBytes(),
                        _=>files.ReadFileAsync(path)
                    };
                    async Task<string?> ReadBytes()
                    {
                        var bytes=await files.ReadFileBytesAsync(path,cancellation.Token);
                        return bytes==null?null:Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');
                    }
                    if(mode=="sync-text")await synchronousStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    // Exceeds the old 20 x 50 ms budget while the actual name
                    // is exclusively held. Delay is a test hold, not a retry.
                    await Task.Delay(TimeSpan.FromSeconds(2.5));
                    Assert.False(pending.IsCompleted);
                    if(mode.StartsWith("cancel-",StringComparison.Ordinal))
                    {
                        cancellation.Cancel();
                        await Assert.ThrowsAnyAsync<OperationCanceledException>(async()=>await pending.WaitAsync(TimeSpan.FromSeconds(5)));
                    }
                    held.Position=0;var still=new byte[before.Length];held.ReadExactly(still);
                    Assert.Equal(before,still);Assert.Equal(-1,held.ReadByte());
                }
                if(!mode.StartsWith("cancel-",StringComparison.Ordinal))Assert.Equal(data,await pending.WaitAsync(TimeSpan.FromSeconds(5)));
                Assert.Equal(before,File.ReadAllBytes(full));
                if(lease!=null)Assert.Equal(data,await files.ReadFileAsync(lease,path));
                else Assert.Equal(data,await files.ReadFileAsync(path));
            }
            finally {if(lease!=null)await lease.DisposeAsync();}
        }
        finally {if(Directory.Exists(root))Directory.Delete(root,true);}
    }

    [Theory]
    [InlineData("bootstrap")]
    [InlineData("settings-snapshot")]
    public async Task OriginalLocalSettingsWaitsForIndependentConfigHolder(string mode)
    {
        if(!OperatingSystem.IsLinux()&&!OperatingSystem.IsWindows())return;
        var root=Directory.CreateTempSubdirectory("boe-settings-read-wait-");
        try
        {
            var files=new FileSystemManager(root.FullName,NullLogger<FileSystemManager>.Instance);
            var manager=new StateManager(files,new BookOfEternityClient.Configuration.GameSettings(),
                NullLogger<StateManager>.Instance);
            var generation=await manager.BootstrapLocalStorageAsync();
            var path=files.ResolvePath("config.json");
            var original=File.ReadAllBytes(path);
            var lease=mode=="settings-snapshot"?await files.AcquireCanonicalWriteLeaseAsync():null;
            try
            {
                async Task VerifyRead()
                {
                    if(lease==null)Assert.Equal(generation,await manager.BootstrapLocalStorageAsync());
                    else Assert.Equal(original,(await manager.ReadLocalSettingsAsync(lease)).Bytes);
                }
                Task pending;
                using(var holder=new FileStream(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
                {
                    var sharing=Assert.ThrowsAny<IOException>(()=>{
                        using var independent=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
                    });
                    Assert.True(FileSystemManager.IsSupportedConstructorSharingFailure(sharing));
                    pending=VerifyRead();
                    await Task.Delay(TimeSpan.FromSeconds(3.6));
                    Assert.False(pending.IsCompleted,"Local settings treated a real held file as a failed read.");
                    holder.Position=0;var still=new byte[original.Length];holder.ReadExactly(still);
                    Assert.Equal(original,still);Assert.Equal(-1,holder.ReadByte());
                }
                await pending.WaitAsync(TimeSpan.FromSeconds(10));
                Assert.Equal(original,File.ReadAllBytes(path));
                Assert.Equal(generation,files.ObserveExistingHelperGeneration());
            }
            finally{if(lease!=null)await lease.DisposeAsync();}
        }
        finally{root.Delete(true);}
    }

}
