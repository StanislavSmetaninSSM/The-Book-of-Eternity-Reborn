using BookOfEternityClient.Core;
using BookOfEternityClient.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class GmSaveStreamSharingWaitTests
{
    [Theory]
    [InlineData("save")]
    [InlineData("list")]
    public async Task OrdinarySaveAndMetadataListWaitOnActualHeldOriginalStream(string mode)
    {
        if(!OperatingSystem.IsLinux()&&!OperatingSystem.IsWindows())return;
        var root=Path.Combine(Path.GetTempPath(),"boe-save-stream-wait-"+Guid.NewGuid().ToString("N"));
        const string path="lore/held-save-payload.txt",original="Точное начальное состояние";
        try
        {
            var seed=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance);var state=PortableSaveFixture.Seed(seed);
            await seed.WriteFileAtomicAsync(path,original);
            var producer=new SaveLoadService(seed,state,NullLogger<SaveLoadService>.Instance);
            var name=seed.ResolvePath(path);
            if(mode=="list")
            {
                Assert.True(await producer.SaveGameAsync("existing","scope"));
                name=Assert.Single(Directory.GetFiles(seed.ResolvePath("saves/manual_saves"),"*.zip"));
            }
            var before=File.ReadAllBytes(name);
            var relative=Path.GetRelativePath(seed.GameSessionPath,name).Replace('\\','/');
            var reached=new TaskCompletionSource<FileStream>(TaskCreationOptions.RunContinuationsAsynchronously);
            var files=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance,PhysicalLoadTransactionOperations.Instance,
                new FileSystemManagerHooks{
                    BeforeCanonicalReadOpenAsync=actual=>{
                        if(actual!=relative||reached.Task.IsCompleted)return Task.CompletedTask;
                        var holder=new FileStream(name,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
                        if(!reached.TrySetResult(holder))holder.Dispose();
                        return Task.CompletedTask;
                    }
                });
            var save=new SaveLoadService(files,state,NullLogger<SaveLoadService>.Instance);
            bool saved=false;int count=-1;
            Task pending;
            using(ExecutionContext.SuppressFlow())pending=Task.Run(async()=>{
                if(mode=="save")saved=await save.SaveGameAsync("held","scope");
                else count=(await save.GetAvailableSavesAsync()).Count;
            });
            var holder=await reached.Task.WaitAsync(TimeSpan.FromSeconds(40));
            try
            {
                var conflict=Assert.ThrowsAny<IOException>(()=>
                {using var other=new FileStream(name,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);});
                Assert.True(FileSystemManager.IsSupportedConstructorSharingFailure(conflict));
                await Task.Delay(TimeSpan.FromSeconds(3));Assert.False(pending.IsCompleted);
                holder.Position=0;var still=new byte[holder.Length];holder.ReadExactly(still);Assert.Equal(before,still);
            }
            finally
            {
                holder.Dispose();
                if(!pending.IsCompleted)await Record.ExceptionAsync(()=>pending.WaitAsync(TimeSpan.FromSeconds(25)));
            }
            await pending.WaitAsync(TimeSpan.FromSeconds(25));
            Assert.Equal(before,File.ReadAllBytes(name));
            if(mode=="list")Assert.Equal(1,count);
            else
            {
                Assert.True(saved);
                var archive=Assert.Single(Directory.GetFiles(files.ResolvePath("saves/manual_saves"),"*.zip"));
                var archiveBefore=File.ReadAllBytes(archive);
                await seed.WriteFileAtomicAsync(path,"temporary change");
                var result=await producer.LoadGameWithOutcomeAsync(archive);
                Assert.Equal(LoadReplacementDisposition.Committed,result.Disposition);
                Assert.Equal(original,File.ReadAllText(seed.ResolvePath(path)));
                Assert.Equal(archiveBefore,File.ReadAllBytes(archive));
            }
        }
        finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
}
