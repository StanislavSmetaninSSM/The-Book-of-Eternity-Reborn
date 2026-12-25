using BookOfEternityClient.Configuration;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services;
using BookOfEternityClient.Services.GmRuntime;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class GmNamespacePublicationSharingWaitTests
{
    [Theory]
    [InlineData("target-before",false)]
    [InlineData("target-after",false)]
    [InlineData("source-boundary",false)]
    [InlineData("active-journal",false)]
    [InlineData("source-boundary",true)]
    public async Task PublicLoadV3WaitsInOriginalExactPublicationPhase(string mode,bool substitute)
    {
        if(!OperatingSystem.IsLinux()&&!OperatingSystem.IsWindows())return;
        var root=Path.Combine(Path.GetTempPath(),"boe-load-v3-sharing-"+Guid.NewGuid().ToString("N"));
        const string marker="lore/held-namespace.txt";
        try
        {
            var seed=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance);var state=PortableSaveFixture.Seed(seed);
            await seed.WriteFileAtomicAsync(marker,"saved");
            var producer=new SaveLoadService(seed,state,NullLogger<SaveLoadService>.Instance);
            Assert.True(await producer.SaveGameAsync("held-v3","exact publication scope"));
            var archive=Assert.Single(Directory.GetFiles(seed.ResolvePath("saves/manual_saves"),"*.zip"));
            var archiveBefore=File.ReadAllBytes(archive);
            await seed.WriteFileAtomicAsync(marker,"current");
            var full=seed.ResolvePath(marker);var active=Path.Combine(seed.RuntimeRootPath,"trusted-local-publication-v1/active.json");
            var beforeGeneration=File.ReadAllBytes(seed.SessionGenerationPath);
            var heldName=mode switch{"source-boundary"=>archive,"active-journal"=>active,_=>full};
            var cut=mode=="target-after"?TrustedLocalPublicationPhase.CommitStaged:TrustedLocalPublicationPhase.IntentPublished;
            var reached=new TaskCompletionSource<FileStream>(TaskCreationOptions.RunContinuationsAsynchronously);
            bool v3=false;int plans=0,commits=0,heldCount=0;
            var members=new List<int>();
            var files=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance,
                PhysicalLoadTransactionOperations.Instance,new FileSystemManagerHooks {
                    LocalPublicationObserver=(phase,index)=>{
                        if(phase==TrustedLocalPublicationPhase.IntentPublished)
                        {
                            using var current=File.OpenRead(active);Span<byte> magic=stackalloc byte[8];current.ReadExactly(magic);
                            v3=magic.SequenceEqual("BOELP3\r\n"u8);if(v3)plans++;
                        }
                        if(!v3)return;
                        if(phase==TrustedLocalPublicationPhase.MemberPublished)members.Add(index);
                        if(phase==TrustedLocalPublicationPhase.Committed)commits++;
                        if(phase!=cut||Interlocked.Increment(ref heldCount)!=1)return;
                        var holder=new FileStream(heldName,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
                        if(!reached.TrySetResult(holder))holder.Dispose();
                    }
                });
            // The original issued replacement lease must be consumed by
            // the same manager in the real post-commit refresh.
            var loaderState=new StateManager(files,new GameSettings(),NullLogger<StateManager>.Instance);
            var loader=new SaveLoadService(files,loaderState,NullLogger<SaveLoadService>.Instance);
            Task<LoadReplacementResult> pending;
            using(ExecutionContext.SuppressFlow())pending=Task.Run(()=>loader.LoadGameWithOutcomeAsync(archive));
            var holder=await reached.Task.WaitAsync(TimeSpan.FromSeconds(15));
            byte[] originalJournal,originalHeld;
            int memberCount;
            try
            {
                var conflict=Assert.ThrowsAny<IOException>(()=>
                {using var independent=new FileStream(heldName,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);});
                Assert.True(FileSystemManager.IsSupportedConstructorSharingFailure(conflict));
                originalHeld=new byte[holder.Length];holder.Position=0;holder.ReadExactly(originalHeld);
                originalJournal=mode=="active-journal"?originalHeld:File.ReadAllBytes(active);
                memberCount=members.Count;
                await Task.Delay(TimeSpan.FromSeconds(3));
                Assert.False(pending.IsCompleted);Assert.True(v3);Assert.Equal(1,plans);Assert.Equal(0,commits);
                Assert.Equal(memberCount,members.Count);
                if(mode!="active-journal")Assert.Equal(originalJournal,File.ReadAllBytes(active));
                holder.Position=0;var copy=new byte[originalHeld.Length];holder.ReadExactly(copy);Assert.Equal(originalHeld,copy);
                if(substitute)
                {
                    holder.Position=0;holder.WriteByte((byte)(originalHeld[0]^1));holder.Flush(true);
                }
            }
            finally
            {
                holder.Dispose();
                if(!pending.IsCompleted)await Record.ExceptionAsync(()=>pending.WaitAsync(TimeSpan.FromSeconds(15)));
            }
            var result=await pending.WaitAsync(TimeSpan.FromSeconds(15));
            Assert.Equal(1,plans);
            if(substitute)
            {
                Assert.Equal(LoadReplacementDisposition.Uncertain,result.Disposition);Assert.True(result.ContinuationBlocked);
                Assert.Equal(0,commits);Assert.Equal("current",File.ReadAllText(full));
                Assert.Equal(beforeGeneration,File.ReadAllBytes(seed.SessionGenerationPath));
                Assert.Equal(originalJournal,File.ReadAllBytes(active));
                var changed=File.ReadAllBytes(archive);Assert.Equal((byte)(archiveBefore[0]^1),changed[0]);Assert.Equal(archiveBefore[1..],changed[1..]);
            }
            else
            {
                Assert.Equal(LoadReplacementDisposition.Committed,result.Disposition);Assert.False(result.ContinuationBlocked);
                Assert.Equal(1,commits);Assert.NotEmpty(members);Assert.Equal(members.Count,members.Distinct().Count());
                Assert.False(File.Exists(active));Assert.Equal("saved",File.ReadAllText(full));
                Assert.False(beforeGeneration.SequenceEqual(File.ReadAllBytes(seed.SessionGenerationPath)));
                Assert.Equal(archiveBefore,File.ReadAllBytes(archive));
            }
            using var next=await GmMainOwnerGuard.AcquireAsync(files.BasePath,attempts:1);
            using var canonical=new FileStream(seed.CanonicalWriteLockPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
        }
        finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
}
