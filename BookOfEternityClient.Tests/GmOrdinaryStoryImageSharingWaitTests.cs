using System.Text.Json;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class GmOrdinaryStoryImageSharingWaitTests
{
    [Theory]
    [InlineData("story")]
    [InlineData("image")]
    public async Task OriginalOrdinaryStoryAppendAndCreateOnlySnapshotWaitOnHeldSource(string mode)
    {
        if(!OperatingSystem.IsLinux()&&!OperatingSystem.IsWindows())return;
        var root=Path.Combine(Path.GetTempPath(),"boe-story-image-wait-"+Guid.NewGuid().ToString("N"));
        var relative=mode=="story"?"stories/chaos_sea.jsonl":"lore/held-image.bin";
        const string destination="lore/snapshot-held-image.bin";
        try
        {
            var seed=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance);seed.EnsureDirectoryStructure();
            if(mode=="story")await new StoryService(seed,NullLogger<StoryService>.Instance).AppendTurnAsync(1,"Chaos Sea",0,"first","first narrative");
            else await seed.WriteFileAtomicBytesAsync(relative,[1,2,3,4]);
            var full=seed.ResolvePath(relative);var before=File.ReadAllBytes(full);
            var reached=new TaskCompletionSource<FileStream>(TaskCreationOptions.RunContinuationsAsynchronously);
            int plans=0,commits=0;
            var files=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance,PhysicalLoadTransactionOperations.Instance,
                new FileSystemManagerHooks{
                    BeforeCanonicalReadOpenAsync=path=>{
                        if(path!=relative||reached.Task.IsCompleted)return Task.CompletedTask;
                        var holder=new FileStream(full,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
                        if(!reached.TrySetResult(holder))holder.Dispose();
                        return Task.CompletedTask;
                    },
                    LocalPublicationObserver=(phase,_)=>{
                        if(phase==TrustedLocalPublicationPhase.IntentPublished)Interlocked.Increment(ref plans);
                        if(phase==TrustedLocalPublicationPhase.Committed)Interlocked.Increment(ref commits);
                    }
                });
            string? hash=null;bool handled=false;
            Task pending;
            using(ExecutionContext.SuppressFlow())pending=Task.Run(async()=>{
                if(mode=="story")await new StoryService(files,NullLogger<StoryService>.Instance).AppendTurnAsync(2,"Chaos Sea",0,"second","second narrative");
                else
                {
                    await using var lease=await files.AcquireCanonicalWriteLeaseAsync();
                    var result=await files.TryCaptureOrdinaryCreateOnlyImageAsync(lease,relative,destination);
                    handled=result.Handled;hash=result.Hash;
                }
            });
            var holder=await reached.Task.WaitAsync(TimeSpan.FromSeconds(20));
            try
            {
                var conflict=Assert.ThrowsAny<IOException>(()=>
                {using var independent=new FileStream(full,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);});
                Assert.True(FileSystemManager.IsSupportedConstructorSharingFailure(conflict));
                await Task.Delay(TimeSpan.FromSeconds(3));Assert.False(pending.IsCompleted);
                Assert.Equal(0,plans);Assert.Equal(0,commits);
                holder.Position=0;var observed=new byte[before.Length];holder.ReadExactly(observed);Assert.Equal(before,observed);
                Assert.Equal(-1,holder.ReadByte());
                Assert.False(File.Exists(files.ResolvePath(destination)));
            }
            finally
            {
                holder.Dispose();
                if(!pending.IsCompleted)await Record.ExceptionAsync(()=>pending.WaitAsync(TimeSpan.FromSeconds(20)));
            }
            await pending.WaitAsync(TimeSpan.FromSeconds(20));
            Assert.Equal(1,plans);Assert.Equal(1,commits);
            if(mode=="story")
            {
                var after=File.ReadAllBytes(full);
                Assert.True(after.Length>before.Length&&before.SequenceEqual(after.Take(before.Length)));
                var rows=File.ReadAllLines(full);Assert.Equal(2,rows.Length);
                using var row=JsonDocument.Parse(rows[1]);
                Assert.Equal(2,row.RootElement.GetProperty("turn").GetInt32());
                Assert.Equal("second narrative",row.RootElement.GetProperty("narrative").GetString());
            }
            else
            {
                Assert.True(handled);Assert.NotNull(hash);
                Assert.Equal(before,File.ReadAllBytes(full));
                Assert.Equal(before,File.ReadAllBytes(files.ResolvePath(destination)));
                Assert.Equal(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(before)),hash);
            }
        }
        finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
}
