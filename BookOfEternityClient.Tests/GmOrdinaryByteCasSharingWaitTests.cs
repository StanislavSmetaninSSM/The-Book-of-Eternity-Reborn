using BookOfEternityClient.Core;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class GmOrdinaryByteCasSharingWaitTests
{
    [Theory]
    [InlineData("replace")]
    [InlineData("delete")]
    [InlineData("wrong-expected")]
    public async Task OriginalPublicByteCasComparesOnlyAfterActualHeldFileRelease(string mode)
    {
        if(!OperatingSystem.IsLinux()&&!OperatingSystem.IsWindows())return;
        var root=Path.Combine(Path.GetTempPath(),"boe-byte-cas-wait-"+Guid.NewGuid().ToString("N"));
        const string path="game_state/ordinary-cas.bin";
        byte[] original=[1,2,3],desired=[4,5,6],wrong=[8];
        try
        {
            var seed=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance);seed.EnsureDirectoryStructure();
            await seed.WriteFileAtomicBytesAsync(path,original);
            var full=seed.ResolvePath(path);
            var reached=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            int reads=0,plans=0,commits=0;
            var files=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance,
                PhysicalLoadTransactionOperations.Instance,new FileSystemManagerHooks {
                    BeforeCanonicalReadOpenAsync=relative=>{
                        if(relative==path&&Interlocked.Increment(ref reads)>=2)reached.TrySetResult();
                        return Task.CompletedTask;
                    },
                    LocalPublicationObserver=(phase,_)=>{
                        if(phase==TrustedLocalPublicationPhase.IntentPublished)Interlocked.Increment(ref plans);
                        if(phase==TrustedLocalPublicationPhase.Committed)Interlocked.Increment(ref commits);
                    }
                });
            using var holder=new FileStream(full,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
            var conflict=Assert.ThrowsAny<IOException>(()=>
            {using var independent=new FileStream(full,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);});
            Assert.True(FileSystemManager.IsSupportedConstructorSharingFailure(conflict));
            Task<CanonicalFileMutationResult> pending;
            using(ExecutionContext.SuppressFlow())pending=Task.Run(()=>files.CompareExchangeFileBytesAsync(path,
                mode=="wrong-expected"?wrong:original,mode=="delete"?null:desired));
            try
            {
                await reached.Task.WaitAsync(TimeSpan.FromSeconds(8));
                await Task.Delay(TimeSpan.FromSeconds(3));
                Assert.False(pending.IsCompleted);Assert.Equal(0,plans);Assert.Equal(0,commits);
                holder.Position=0;var held=new byte[original.Length];holder.ReadExactly(held);
                Assert.Equal(original,held);Assert.Equal(-1,holder.ReadByte());
            }
            finally
            {
                holder.Dispose();
                if(!pending.IsCompleted)await Record.ExceptionAsync(()=>pending.WaitAsync(TimeSpan.FromSeconds(10)));
            }
            var result=await pending.WaitAsync(TimeSpan.FromSeconds(10));
            if(mode=="wrong-expected")
            {
                Assert.Equal(CanonicalFileMutationResult.Conflict,result);Assert.Equal(0,plans);Assert.Equal(0,commits);
                Assert.Equal(original,File.ReadAllBytes(full));
            }
            else
            {
                Assert.Equal(CanonicalFileMutationResult.Applied,result);Assert.Equal(1,plans);Assert.Equal(1,commits);
                if(mode=="delete")Assert.False(File.Exists(full));else Assert.Equal(desired,File.ReadAllBytes(full));
            }
        }
        finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
}
