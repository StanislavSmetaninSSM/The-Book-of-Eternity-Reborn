using System.Text;
using BookOfEternityClient.Configuration;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class GmStateManagerStoryTurnSharingTests
{
    [Theory]
    [InlineData("jsonl")]
    [InlineData("json")]
    public async Task OriginalStateRefreshWaitsForHighestChapterWithoutProjectingFalseLowerTurn(string extension)
    {
        if(!OperatingSystem.IsLinux()&&!OperatingSystem.IsWindows())return;
        var root=Directory.CreateTempSubdirectory("boe-story-turn-sharing-");
        try
        {
            var path="stories/high."+extension;
            var seed=new FileSystemManager(root.FullName,NullLogger<FileSystemManager>.Instance);seed.EnsureDirectoryStructure();
            await seed.WriteFileAtomicBytesAsync("stories/low.jsonl","{\"turn\":2}\n"u8.ToArray());
            await seed.WriteFileAtomicBytesAsync(path,Encoding.UTF8.GetBytes(extension=="jsonl"?"{\"turn\":77}\n":"[{\"turnNumber\":77}]"));
            var reached=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var armed=false;
            var files=new FileSystemManager(root.FullName,NullLogger<FileSystemManager>.Instance,
                PhysicalLoadTransactionOperations.Instance,new FileSystemManagerHooks{
                    BeforeCanonicalReadOpenAsync=relative=>{
                        if(armed&&relative==path)reached.TrySetResult();
                        return Task.CompletedTask;
                    }
                });
            var manager=new StateManager(files,new GameSettings(),NullLogger<StateManager>.Instance);
            await manager.RefreshGameStateAsync();Assert.Equal(77,manager.CurrentState.TurnNumber);
            var next=Encoding.UTF8.GetBytes(extension=="jsonl"?"{\"turn\":91}\n":"[{\"turnNumber\":91}]");
            var full=files.ResolvePath(path);File.WriteAllBytes(full,next);armed=true;
            Task? pending=null;
            try
            {
            using(var holder=new FileStream(full,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
            {
                var failure=Assert.ThrowsAny<IOException>(()=>{using var other=new FileStream(full,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);});
                Assert.True(FileSystemManager.IsSupportedConstructorSharingFailure(failure));
                using(ExecutionContext.SuppressFlow())pending=Task.Run(manager.RefreshGameStateAsync);
                await reached.Task.WaitAsync(TimeSpan.FromSeconds(12));
                await Task.Delay(TimeSpan.FromSeconds(3));
                Assert.False(pending.IsCompleted);Assert.Equal(77,manager.CurrentState.TurnNumber);
                holder.Position=0;var copy=new byte[next.Length];holder.ReadExactly(copy);
                Assert.Equal(next,copy);Assert.Equal(-1,holder.ReadByte());
            }
            Assert.NotNull(pending);await pending!.WaitAsync(TimeSpan.FromSeconds(15));
            Assert.Equal(91,manager.CurrentState.TurnNumber);Assert.Equal(next,File.ReadAllBytes(full));
            }
            finally
            {
                if(pending!=null&&!pending.IsCompleted)
                    await Record.ExceptionAsync(()=>pending.WaitAsync(TimeSpan.FromSeconds(15)));
            }
        }
        finally{root.Delete(true);}
    }
}
