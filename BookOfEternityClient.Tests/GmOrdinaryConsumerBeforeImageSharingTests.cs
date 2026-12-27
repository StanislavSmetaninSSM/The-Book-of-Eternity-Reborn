using BookOfEternityClient.Core;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class GmOrdinaryConsumerBeforeImageSharingTests
{
    [Theory]
    [InlineData("clear")]
    [InlineData("directory")]
    [InlineData("backup-create")]
    [InlineData("backup-restore-source")]
    [InlineData("backup-restore-target")]
    [InlineData("backup-cleanup")]
    [InlineData("backup-create-guard")]
    [InlineData("backup-restore-source-guard")]
    [InlineData("backup-restore-target-guard")]
    [InlineData("backup-cleanup-guard")]
    public async Task OriginalOrdinaryConsumerWaitsForActualHeldBeforeImage(string mode)
    {
        if(!OperatingSystem.IsLinux()&&!OperatingSystem.IsWindows())return;
        var duringPreparedGuard=mode.EndsWith("-guard",StringComparison.Ordinal);
        if(duringPreparedGuard)mode=mode[..^"-guard".Length];
        var root=Path.Combine(Path.GetTempPath(),"boe-consumer-held-"+Guid.NewGuid().ToString("N"));
        const string path="game_state/core/held-consumer.bin";
        byte[] old=[1,2,3],changed=[4,5,6];
        try
        {
            var seed=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance);seed.EnsureDirectoryStructure();
            await seed.WriteFileAtomicBytesAsync(path,old);
            var target=seed.ResolvePath(path);
            string? backup=null;
            if(mode.StartsWith("backup-restore",StringComparison.Ordinal)||mode=="backup-cleanup")
            {
                backup=await seed.CreateBackupAsync(path);Assert.NotNull(backup);
                if(mode.StartsWith("backup-restore",StringComparison.Ordinal))await seed.WriteFileAtomicBytesAsync(path,changed);
            }
            var heldName=mode is "backup-restore-source" or "backup-cleanup"?backup!:target;
            var before=File.ReadAllBytes(heldName);
            var generationBefore=File.ReadAllBytes(seed.SessionGenerationPath);
            var relative=Path.GetRelativePath(seed.GameSessionPath,heldName).Replace('\\','/');
            var reached=new TaskCompletionSource<FileStream>(TaskCreationOptions.RunContinuationsAsynchronously);
            int plans=0,commits=0;
            Task CaptureHolder()
            {
                if(reached.Task.IsCompleted)return Task.CompletedTask;
                var holder=new FileStream(heldName,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
                if(!reached.TrySetResult(holder))holder.Dispose();
                return Task.CompletedTask;
            }
            var files=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance,PhysicalLoadTransactionOperations.Instance,
                new FileSystemManagerHooks{
                    BeforeCanonicalReadOpenAsync= p=>!duringPreparedGuard&&p==relative?CaptureHolder():Task.CompletedTask,
                    // Initial before-images and their first guard completed. The
                    // existing prepared-member hook precedes the second guard,
                    // and precedes intent issuance; no synthetic I/O failure.
                    BeforeCanonicalMutationBoundaryAsync=p=>duringPreparedGuard&&
                        (p==path||p==relative||p.StartsWith(path+".backup.",StringComparison.Ordinal))
                        ?CaptureHolder():Task.CompletedTask,
                    LocalPublicationObserver=(phase,_)=>{
                        if(phase==TrustedLocalPublicationPhase.IntentPublished)Interlocked.Increment(ref plans);
                        if(phase==TrustedLocalPublicationPhase.Committed)Interlocked.Increment(ref commits);
                    }
                });
            string? created=null;Task pending;
            using(ExecutionContext.SuppressFlow())pending=Task.Run(async()=>{
                switch(mode)
                {
                    case "clear":await files.ClearGameStateAsync();break;
                    case "directory":await using(var lease=await files.AcquireCanonicalWriteLeaseAsync())files.DeleteDirectoryTree(lease,"game_state/core");break;
                    case "backup-create":created=await files.CreateBackupAsync(path);break;
                    case "backup-cleanup":await files.CleanupBackupAsync(backup!);break;
                    default:await files.RestoreBackupAsync(backup!,path);break;
                }
            });
            var holder=await reached.Task.WaitAsync(TimeSpan.FromSeconds(15));
            try
            {
                var conflict=Assert.ThrowsAny<IOException>(()=>
                {using var other=new FileStream(heldName,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);});
                Assert.True(FileSystemManager.IsSupportedConstructorSharingFailure(conflict));
                await Task.Delay(TimeSpan.FromSeconds(3));Assert.False(pending.IsCompleted);
                Assert.Equal(0,plans);Assert.Equal(0,commits);
                holder.Position=0;var observed=new byte[before.Length];holder.ReadExactly(observed);Assert.Equal(before,observed);
                Assert.Equal(generationBefore,File.ReadAllBytes(seed.SessionGenerationPath));
            }
            finally
            {
                holder.Dispose();
                if(!pending.IsCompleted)await Record.ExceptionAsync(()=>pending.WaitAsync(TimeSpan.FromSeconds(15)));
            }
            await pending.WaitAsync(TimeSpan.FromSeconds(15));
            Assert.Equal(1,plans);Assert.Equal(1,commits);
            if(mode=="clear"||mode=="directory")
            {
                Assert.False(File.Exists(target));
                if(mode=="clear")Assert.False(generationBefore.SequenceEqual(File.ReadAllBytes(seed.SessionGenerationPath)));
                else Assert.Equal(generationBefore,File.ReadAllBytes(seed.SessionGenerationPath));
            }
            else
            {
                Assert.Equal(old,File.ReadAllBytes(target));Assert.Equal(generationBefore,File.ReadAllBytes(seed.SessionGenerationPath));
                if(mode=="backup-create"){Assert.NotNull(created);Assert.Equal(old,File.ReadAllBytes(created!));}
                else Assert.False(File.Exists(backup));
            }
        }
        finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
}
