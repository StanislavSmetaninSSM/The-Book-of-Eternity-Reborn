using System.Text;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services;
using BookOfEternityClient.Services.GmRuntime;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class GmOrdinaryPublicationLateTargetWaitTests
{
    [Theory]
    [InlineData("IntentPublished",false)]
    [InlineData("MemberStaged",false)]
    [InlineData("MemberPublished",false)]
    [InlineData("MemberStaged",true)]
    [InlineData("MemberPublished",true)]
    public async Task ExactOriginalJournalCompareWaitsWithoutReplayOrAcceptingChangedImage(string phaseName,bool substitute)
    {
        if(!OperatingSystem.IsLinux()&&!OperatingSystem.IsWindows())return;
        var root=Path.Combine(Path.GetTempPath(),"boe-journal-target-wait-"+Guid.NewGuid().ToString("N"));
        const string path="game_state/journal-target-wait.txt",before="Исходное",desired="Изменение",foreign="Чужое изменение";
        try
        {
            var seed=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance);seed.EnsureDirectoryStructure();
            await seed.WriteFileAtomicAsync(path,before);
            var full=seed.ResolvePath(path);
            var active=Path.Combine(root,".boe_runtime/trusted-local-publication-v1/active.json");
            var reached=new TaskCompletionSource<FileStream>(TaskCreationOptions.RunContinuationsAsynchronously);
            var cut=Enum.Parse<TrustedLocalPublicationPhase>(phaseName);
            int plans=0,stages=0,members=0,commit=0,heldCount=0;
            var files=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance,
                PhysicalLoadTransactionOperations.Instance,new FileSystemManagerHooks {
                    LocalPublicationObserver=(phase,_)=>{
                        if(phase==TrustedLocalPublicationPhase.IntentPublished)Interlocked.Increment(ref plans);
                        if(phase==TrustedLocalPublicationPhase.MemberStaged)Interlocked.Increment(ref stages);
                        if(phase==TrustedLocalPublicationPhase.MemberPublished)Interlocked.Increment(ref members);
                        if(phase==TrustedLocalPublicationPhase.Committed)Interlocked.Increment(ref commit);
                        if(phase!=cut || Interlocked.Increment(ref heldCount)!=1)return;
                        var holder=new FileStream(full,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
                        if(!reached.TrySetResult(holder))holder.Dispose();
                    }
                });
            Task pending;
            using(ExecutionContext.SuppressFlow())pending=Task.Run(()=>files.WriteFileAtomicAsync(path,desired));
            var holder=await reached.Task.WaitAsync(TimeSpan.FromSeconds(10));
            byte[] originalJournal;
            try
            {
                var actualSharing=Assert.ThrowsAny<IOException>(()=>
                {using var other=new FileStream(full,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);});
                Assert.True(FileSystemManager.IsSupportedConstructorSharingFailure(actualSharing));
                Assert.True(File.Exists(active));
                originalJournal=File.ReadAllBytes(active);
                var original=new byte[holder.Length];holder.Position=0;holder.ReadExactly(original);
                var originalText=Encoding.UTF8.GetString(original).TrimStart('\uFEFF');
                Assert.Equal(cut==TrustedLocalPublicationPhase.MemberPublished?desired:before,originalText);
                await Task.Delay(TimeSpan.FromSeconds(3));
                Assert.False(pending.IsCompleted);
                Assert.Equal(1,Volatile.Read(ref plans));
                Assert.Equal(cut==TrustedLocalPublicationPhase.MemberPublished?1:0,Volatile.Read(ref members));
                Assert.Equal(0,Volatile.Read(ref commit));
                Assert.Equal(originalJournal,File.ReadAllBytes(active));
                if(substitute)
                {
                    var replacement=Encoding.UTF8.GetBytes(foreign);
                    holder.Position=0;holder.SetLength(0);holder.Write(replacement);holder.Flush(true);
                }
            }
            finally
            {
                holder.Dispose();
                if(!pending.IsCompleted)await Record.ExceptionAsync(()=>pending.WaitAsync(TimeSpan.FromSeconds(10)));
            }
            if(substitute)
            {
                await Assert.ThrowsAsync<CoordinatedStatePublicationUncertainException>(()=>pending.WaitAsync(TimeSpan.FromSeconds(10)));
                Assert.Equal(foreign,File.ReadAllText(full));
                Assert.Equal(originalJournal,File.ReadAllBytes(active));
                Assert.Equal(1,plans);Assert.Equal(0,commit);
            }
            else
            {
                await pending.WaitAsync(TimeSpan.FromSeconds(10));
                Assert.Equal(desired,File.ReadAllText(full));
                Assert.Equal(1,plans);Assert.Equal(1,stages);Assert.Equal(1,members);Assert.Equal(1,commit);
                Assert.False(File.Exists(active));
            }
            using var next=await GmMainOwnerGuard.AcquireAsync(files.BasePath,attempts:1);
            using var canonical=new FileStream(seed.CanonicalWriteLockPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
        }
        finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
}
