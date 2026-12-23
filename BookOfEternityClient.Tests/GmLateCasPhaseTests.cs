using BookOfEternityClient.Core;
using BookOfEternityClient.Services.GmRuntime;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class GmLateCasPhaseTests
{
    [Theory]
    [InlineData(false,false)]
    [InlineData(true,false)]
    [InlineData(false,true)]
    [InlineData(true,true)]
    public async Task OriginalPlannedCasWaitResumesExactCompareOrDurableReadback(bool afterDurability,bool substitute)
    {
        if(!OperatingSystem.IsLinux()&&!OperatingSystem.IsWindows())return;
        var root=Path.Combine(Path.GetTempPath(),"boe-late-cas-phase-"+Guid.NewGuid().ToString("N"));
        try
        {
            var files=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance);
            files.EnsureDirectoryStructure();
            using var guard=await GmMainOwnerGuard.AcquireAsync(files.BasePath,attempts:1);
            var identity=new GmSessionRunIdentity(files.BasePath,Guid.NewGuid().ToString("N"),Guid.NewGuid().ToString("N"),1,
                OperatingSystem.IsWindows()?GmSessionRunBackend.WindowsJob:GmSessionRunBackend.LinuxSupervisor,
                Guid.NewGuid().ToString("N"),"fixture-boot");
            var previous=new GmSessionRunRecord(1,identity,GmSessionRunDisposition.Prepared,null);
            var next=GmSessionRunTransitions.MarkRunning(previous,identity);
            var before=GmSessionRunRecordCodec.Encode(previous);
            var after=GmSessionRunRecordCodec.Encode(next);
            var stages=new List<MainRunIoStage>();
            FileStream? holder=null;
            var plans=0;
            var fence=OperatingSystem.IsWindows()?MainRunIoStage.WindowsFileAcknowledged:MainRunIoStage.DirectoryFlushed;
            var path=Path.Combine(root,".boe_runtime/gm-runs/main.json");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path,before);
            var disk=new GmSessionRunPersistence(guard,stage=>{
                stages.Add(stage);
                if(afterDurability && stage==fence)holder=new FileStream(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
            });
            try
            {
                Assert.False(disk.TryPublishOriginalLaunchTransition(before,next,()=>{
                    plans++;
                    if(!afterDurability)holder=new FileStream(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
                }));
                Assert.NotNull(holder);
                Assert.True(disk.HasDebt);
                Assert.True(disk.IsOriginalPublicationWait(before,next));
                Assert.ThrowsAny<IOException>(()=>GmSessionRunPersistence.Read(root));
                Assert.False(disk.TryResumeOriginalPublication(before,next));
                Assert.True(disk.IsOriginalPublicationWait(before,next));
                Assert.Throws<IOException>(()=>disk.TryResumeOriginalPublication(after,next));
                Assert.True(disk.IsOriginalPublicationWait(before,next));
                Assert.Equal(1,plans);
                Assert.Equal(afterDurability?1:0,stages.Count(x=>x==MainRunIoStage.Renamed));
                Assert.Equal(afterDurability?1:0,stages.Count(x=>x==fence));
                Assert.Empty(stages.Where(x=>x==MainRunIoStage.Readback));
                Assert.Single(Directory.EnumerateFileSystemEntries(Path.GetDirectoryName(path)!));
                holder!.Position=0;
                var still=new byte[checked((int)holder.Length)];
                holder.ReadExactly(still);Assert.Equal(-1,holder.ReadByte());
                Assert.Equal(afterDurability?after:before,still);
                holder.Dispose();holder=null;

                if(substitute)
                {
                    // This owned fixture intentionally substitutes a different
                    // image at the exact cut, without participating in our plan.
                    var changed=afterDurability?before:after;
                    File.WriteAllBytes(path,changed);
                    Assert.Throws<IOException>(()=>disk.TryResumeOriginalPublication(before,next));
                    Assert.True(disk.HasDebt);
                    // Explicit strict debt retry must not forget the original
                    // observed phase and accept/restage a substituted image.
                    Assert.True(disk.IsOriginalPublicationWait(before,next));
                    Assert.Throws<IOException>(()=>disk.Retry());
                    Assert.True(disk.IsOriginalPublicationWait(before,next));
                    Assert.Equal(changed,File.ReadAllBytes(path));
                    Assert.Equal(afterDurability?1:0,stages.Count(x=>x==MainRunIoStage.Renamed));
                    Assert.Equal(afterDurability?1:0,stages.Count(x=>x==fence));
                    Assert.Equal(afterDurability?1:0,stages.Count(x=>x==MainRunIoStage.Staged));
                    Assert.Empty(stages.Where(x=>x==MainRunIoStage.Readback));
                    Assert.Single(Directory.EnumerateFileSystemEntries(Path.GetDirectoryName(path)!));
                }
                else
                {
                    Assert.True(disk.TryResumeOriginalPublication(before,next));
                    Assert.False(disk.HasDebt);
                    Assert.False(disk.HasOriginalPublicationWait);
                    Assert.Equal(1,plans);
                    Assert.Equal(after,File.ReadAllBytes(path));
                    Assert.Equal(1,stages.Count(x=>x==MainRunIoStage.Renamed));
                    Assert.Equal(1,stages.Count(x=>x==fence));
                    Assert.Equal(1,stages.Count(x=>x==MainRunIoStage.Readback));
                    Assert.Single(Directory.EnumerateFileSystemEntries(Path.GetDirectoryName(path)!));
                }
            }
            finally{holder?.Dispose();}
        }
        finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
}
