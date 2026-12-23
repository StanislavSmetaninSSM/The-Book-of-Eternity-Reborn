using System.Text.Json;
using System.Text.Json.Nodes;
using BookOfEternityClient.Services.GmRuntime;
using BookOfEternityClient.Core;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
namespace BookOfEternityClient.Tests;
public sealed class GmLoadSessionProtocolTests
{
    [Theory]
    [InlineData("ok")]
    [InlineData("operationId")]
    [InlineData("state")]
    public void OriginalReplyRequiresExplicitReceiptFields(string missing)
    {
        var json=new JsonObject{["ok"]=true,["operationId"]=Guid.NewGuid().ToString("N"),["state"]="NoActiveSession"};json.Remove(missing);
        Assert.Throws<JsonException>(()=>JsonSerializer.Deserialize<GmLoadSessionReply>(json.ToJsonString(),MainOperationReader.Json));
    }
    [Theory]
    [InlineData("bound-operation")]
    [InlineData("main-admission")]
    public async Task LoadIpcRefusesOriginalFilesystemScopeBeforeSideEffects(string scope)
    {
        var root=Path.Combine(Path.GetTempPath(),"boe-load-ipc-"+Guid.NewGuid().ToString("N"));
        try {
            var files=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance);PortableSaveFixture.Seed(files);
            var bytes=File.ReadAllBytes(files.SessionGenerationPath);
            await using var operation=GmLoadSessionOperation.Reserve(files,Guid.NewGuid().ToString("N"),"inert-selection",null);
            async Task Refuse()=>await Assert.ThrowsAsync<InvalidOperationException>(()=>operation.StopAsync());
            if(scope=="bound-operation") {
                var generation=JsonNode.Parse(bytes)!["generationId"]!.GetValue<string>();
                await SessionOperationContext.RunBoundAsync(files,generation,Refuse);
            } else {using var admission=files.BeginMainAdmission();await admission.AcquireAsync(quiescentOnly:true);await Refuse();}
            Assert.Equal(bytes,File.ReadAllBytes(files.SessionGenerationPath));Assert.Null(GmSessionRunPersistence.Read(root));
        } finally {if(Directory.Exists(root))Directory.Delete(root,true);}
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ColdLoadWaitsForGenerationFileOrCancelsBeforeAnyStop(bool cancel)
    {
        var root=Path.Combine(Path.GetTempPath(),"boe-load-generation-"+Guid.NewGuid().ToString("N"));
        try {
            var files=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance);
            files.EnsureDirectoryStructure();
            string generation;
            await using(var lease=await files.AcquireCanonicalWriteLeaseAsync())
                generation=files.GetOrCreateSessionGeneration(lease);
            var bytes=File.ReadAllBytes(files.SessionGenerationPath);
            using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(8));
            await using(var original=GmLoadSessionOperation.Reserve(files,Guid.NewGuid().ToString("N"),"cold-save",null))
            {
                using var held=new FileStream(files.SessionGenerationPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
                var stop=original.StopAsync(deadline.Token);
                if(ReferenceEquals(await Task.WhenAny(stop,Task.Delay(300)),stop))
                    Assert.Fail($"Cold stop ended with the original generation still held: {await Record.ExceptionAsync(()=>stop)}");
                Assert.Null(original.ExpectedGeneration);
                if(cancel)
                {
                    deadline.Cancel();
                    await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>stop.WaitAsync(TimeSpan.FromSeconds(4)));
                    Assert.Equal(GmLoadMainState.Refused,original.State);
                }
                held.Dispose();
                if(!cancel)
                {
                    await stop.WaitAsync(TimeSpan.FromSeconds(4));
                    Assert.Equal(generation,original.ExpectedGeneration);
                    Assert.Equal(GmLoadMainState.NoActiveSession,original.State);
                    await original.FinishAsync(false,false,null);
                }
            }
            Assert.Null(GmSessionRunPersistence.Read(root));
            Assert.Equal(bytes,File.ReadAllBytes(files.SessionGenerationPath));
            await using var later=GmLoadSessionOperation.Reserve(files,Guid.NewGuid().ToString("N"),"cold-save",null);
            await later.StopAsync();
            Assert.Equal(GmLoadMainState.NoActiveSession,later.State);
            Assert.Equal(generation,later.ExpectedGeneration);
            await later.FinishAsync(false,false,null);
        } finally {if(Directory.Exists(root))Directory.Delete(root,true);}
    }
    [Theory]
    [InlineData("main-changed")]
    [InlineData("generation-disappeared")]
    public async Task ColdLoadWaitDoesNotAdoptChangedOriginal(string boundary)
    {
        if(!OperatingSystem.IsLinux())return; // Linux actual held-file unlink; Windows native proof is separate
        var root=Path.Combine(Path.GetTempPath(),"boe-load-identity-"+Guid.NewGuid().ToString("N"));
        try
        {
            var files=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance);
            files.EnsureDirectoryStructure();
            string generation;
            await using(var lease=await files.AcquireCanonicalWriteLeaseAsync())
                generation=files.GetOrCreateSessionGeneration(lease);
            var before=File.ReadAllBytes(files.SessionGenerationPath);
            var mainPath=Path.Combine(root,".boe_runtime/gm-runs/main.json");
            byte[]? changedMain=null;
            using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await using(var original=GmLoadSessionOperation.Reserve(files,Guid.NewGuid().ToString("N"),"cold-save",null))
            {
                using var held=new FileStream(files.SessionGenerationPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
                var sharing=Assert.ThrowsAny<IOException>(()=>
                {
                    using var probe=new FileStream(files.SessionGenerationPath,FileMode.Open,FileAccess.Read,FileShare.Read);
                });
                Assert.True(FileSystemManager.IsSupportedConstructorSharingFailure(sharing));
                var stop=original.StopAsync(deadline.Token);
                Assert.NotSame(stop,await Task.WhenAny(stop,Task.Delay(300,deadline.Token)));
                Assert.Null(original.ExpectedGeneration);
                if(boundary=="main-changed")
                {
                    var id=new GmSessionRunIdentity(files.BasePath,Guid.NewGuid().ToString("N"),generation,1,
                        GmSessionRunBackend.LinuxSupervisor,Guid.NewGuid().ToString("N"),"fixture-boot");
                    changedMain=GmSessionRunRecordCodec.Encode(new(1,id,GmSessionRunDisposition.Stopped,
                        new(id,GmSessionRunStopKind.OwnedScopeEmpty,id.BootId)));
                    Directory.CreateDirectory(Path.GetDirectoryName(mainPath)!);
                    File.WriteAllBytes(mainPath,changedMain);
                }
                else File.Delete(files.SessionGenerationPath);
                held.Dispose();
                await Assert.ThrowsAsync<InvalidDataException>(()=>stop.WaitAsync(TimeSpan.FromSeconds(5)));
                Assert.Equal(GmLoadMainState.Refused,original.State);
                Assert.Null(original.ExpectedGeneration);
            }
            if(changedMain!=null)
            {
                Assert.Equal(before,File.ReadAllBytes(files.SessionGenerationPath));
                Assert.Equal(changedMain,File.ReadAllBytes(mainPath));
            }
            else
            {
                Assert.False(File.Exists(files.SessionGenerationPath));
                Assert.False(File.Exists(mainPath));
            }
            await using var later=GmLoadSessionOperation.Reserve(files,Guid.NewGuid().ToString("N"),"cold-save",null);
            await later.StopAsync(deadline.Token);
            Assert.Equal(GmLoadMainState.NoActiveSession,later.State);
            Assert.Equal(changedMain!=null?generation:null,later.ExpectedGeneration);
            await later.FinishAsync(false,false,null);
        }
        finally {if(Directory.Exists(root))Directory.Delete(root,true);}
    }
    [Fact]
    public async Task ColdLoadWithoutGenerationRemainsQuiescent()
    {
        var root=Path.Combine(Path.GetTempPath(),"boe-load-missing-generation-"+Guid.NewGuid().ToString("N"));
        try {
            var files=new FileSystemManager(root,NullLogger<FileSystemManager>.Instance);
            files.EnsureDirectoryStructure();
            Assert.False(File.Exists(files.SessionGenerationPath));
            await using var original=GmLoadSessionOperation.Reserve(files,Guid.NewGuid().ToString("N"),"cold-save",null);
            await original.StopAsync();
            Assert.Null(original.ExpectedGeneration);
            Assert.Equal(GmLoadMainState.NoActiveSession,original.State);
            await original.FinishAsync(false,false,null);
            Assert.False(File.Exists(files.SessionGenerationPath));
        } finally {if(Directory.Exists(root))Directory.Delete(root,true);}
    }
}
