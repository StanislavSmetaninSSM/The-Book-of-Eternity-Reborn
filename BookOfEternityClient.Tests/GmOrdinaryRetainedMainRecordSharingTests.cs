using BookOfEternityClient.Core;
using BookOfEternityClient.Services.GmRuntime;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class GmOrdinaryRetainedMainRecordSharingTests
{
    [Theory]
    [InlineData("after-lock",false,false)]
    [InlineData("before-image",false,false)]
    [InlineData("intent-published",false,false)]
    [InlineData("before-image",true,false)]
    [InlineData("after-lock",false,true)]
    [InlineData("after-lock-release",false,true)]
    public async Task OrdinaryRetainedMainRecordWaitsAtExactValidationWithoutReplayingOriginalCommand(
        string cut,bool substitute,bool cancel)
    {
        if(!OperatingSystem.IsLinux()&&!OperatingSystem.IsWindows())return;
        var root=Path.Combine(Path.GetTempPath(),"boe-main-record-retained-"+Guid.NewGuid().ToString("N"));
        const string path="game_state/main-record-ordinary.txt";
        try
        {
            var seed=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance);seed.EnsureDirectoryStructure();
            await seed.WriteFileAtomicAsync(path,"original");var target=seed.ResolvePath(path);
            var identity=new GmSessionRunIdentity(seed.BasePath,Guid.NewGuid().ToString("N"),Guid.Empty.ToString("N"),1,
                OperatingSystem.IsWindows()?GmSessionRunBackend.WindowsJob:GmSessionRunBackend.LinuxSupervisor,
                Guid.NewGuid().ToString("N"),"fixture-boot");
            var stopped=new GmSessionRunRecord(1,identity,GmSessionRunDisposition.Stopped,
                new(identity,GmSessionRunStopKind.OwnedScopeEmpty,identity.BootId));
            var foreignIdentity=identity with{Epoch=2,RunId=Guid.NewGuid().ToString("N")};
            var foreign=new GmSessionRunRecord(1,foreignIdentity,GmSessionRunDisposition.Stopped,
                new(foreignIdentity,GmSessionRunStopKind.OwnedScopeEmpty,foreignIdentity.BootId));
            var record=Path.Combine(root,".boe_runtime/gm-runs/main.json");
            Directory.CreateDirectory(Path.GetDirectoryName(record)!);
            var raw=GmSessionRunRecordCodec.Encode(stopped);var changed=GmSessionRunRecordCodec.Encode(foreign);
            File.WriteAllBytes(record,raw);
            var reached=new TaskCompletionSource<FileStream>(TaskCreationOptions.RunContinuationsAsynchronously);
            int plans=0,commits=0;
            void Hold()
            {
                if(reached.Task.IsCompleted)return;
                var holder=new FileStream(record,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
                if(!reached.TrySetResult(holder))holder.Dispose();
            }
            var files=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance,PhysicalLoadTransactionOperations.Instance,
                new FileSystemManagerHooks{
                    AfterCanonicalWriteLockOpenedAsync=()=>{if(cut.StartsWith("after-lock",StringComparison.Ordinal))Hold();return Task.CompletedTask;},
                    BeforeCanonicalReadOpenAsync=p=>{if(cut=="before-image"&&p==path)Hold();return Task.CompletedTask;},
                    LocalPublicationObserver=(phase,_)=>{
                        if(phase==TrustedLocalPublicationPhase.IntentPublished)
                        {Interlocked.Increment(ref plans);if(cut=="intent-published")Hold();}
                        if(phase==TrustedLocalPublicationPhase.Committed)Interlocked.Increment(ref commits);
                    }
                });
            using var token=new CancellationTokenSource();
            Task pending;
            using(ExecutionContext.SuppressFlow())pending=Task.Run(async()=>{
                if(cancel){await using var lease=await files.AcquireCanonicalWriteLeaseAsync(cancellationToken:token.Token);}
                else await files.WriteFileAtomicAsync(path,"desired");
            });
            var holder=await reached.Task.WaitAsync(TimeSpan.FromSeconds(15));
            try
            {
                var conflict=Assert.ThrowsAny<IOException>(()=>
                {using var independent=new FileStream(record,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);});
                Assert.True(FileSystemManager.IsSupportedConstructorSharingFailure(conflict));
                await Task.Delay(TimeSpan.FromSeconds(3));Assert.False(pending.IsCompleted);
                Assert.Equal(cut=="intent-published"?1:0,plans);Assert.Equal(0,commits);
                Assert.Equal("original",File.ReadAllText(target));
                holder.Position=0;var observed=new byte[raw.Length];holder.ReadExactly(observed);Assert.Equal(raw,observed);
                if(substitute)
                {
                    holder.Position=0;holder.SetLength(0);holder.Write(changed);holder.Flush(true);
                }
                if(cancel)
                {
                    token.Cancel();
                    if(cut=="after-lock-release")holder.Dispose();
                    await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>pending.WaitAsync(TimeSpan.FromSeconds(8)));
                }
            }
            finally
            {
                holder.Dispose();
                if(!pending.IsCompleted)await Record.ExceptionAsync(()=>pending.WaitAsync(TimeSpan.FromSeconds(15)));
            }
            if(substitute)
            {
                await Assert.ThrowsAnyAsync<IOException>(()=>pending.WaitAsync(TimeSpan.FromSeconds(10)));
                Assert.Equal(changed,File.ReadAllBytes(record));Assert.Equal("original",File.ReadAllText(target));
                Assert.Equal(0,plans);Assert.Equal(0,commits);
            }
            else if(cancel)
            {
                Assert.Equal(raw,File.ReadAllBytes(record));Assert.Equal("original",File.ReadAllText(target));
                Assert.Equal(0,plans);Assert.Equal(0,commits);
            }
            else
            {
                await pending.WaitAsync(TimeSpan.FromSeconds(15));Assert.Equal(raw,File.ReadAllBytes(record));
                Assert.Equal("desired",File.ReadAllText(target));Assert.Equal(1,plans);Assert.Equal(1,commits);
            }
            Assert.False(File.Exists(Path.Combine(seed.RuntimeRootPath,"trusted-local-publication-v1/active.json")));
        }
        finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
}
