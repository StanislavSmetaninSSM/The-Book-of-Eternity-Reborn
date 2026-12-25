using BookOfEternityClient.Core;
using BookOfEternityClient.Services.GmRuntime;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using BookOfEternityClient.Services;
using BookOfEternityClient.WebUi;

namespace BookOfEternityClient.Tests;

public sealed class GmMainRunFenceTests : IDisposable
{
    private readonly string _root=Path.Combine(Path.GetTempPath(),"main-fence-"+Guid.NewGuid().ToString("N"));
    private readonly FileSystemManager _files;
    public GmMainRunFenceTests(){_files=new(_root,NullLogger<FileSystemManager>.Instance);_files.EnsureDirectoryStructure();}
    private string RecordPath=>Path.Combine(_root,".boe_runtime/gm-runs/main.json");
    private GmSessionRunRecord Write(GmSessionRunDisposition state)
    {
        var id=new GmSessionRunIdentity(_files.BasePath,Guid.NewGuid().ToString("N"),Guid.Empty.ToString("N"),1,
            OperatingSystem.IsWindows()?GmSessionRunBackend.WindowsJob:GmSessionRunBackend.LinuxSupervisor,Guid.NewGuid().ToString("N"),"fixture-boot");
        var r=new GmSessionRunRecord(1,id,state,state==GmSessionRunDisposition.Stopped?new(id,GmSessionRunStopKind.OwnedScopeEmpty,id.BootId):null);
        Directory.CreateDirectory(Path.GetDirectoryName(RecordPath)!);File.WriteAllBytes(RecordPath,GmSessionRunRecordCodec.Encode(r));return r;
    }
    [Theory]
    [InlineData((int)GmSessionRunDisposition.Prepared)]
    [InlineData((int)GmSessionRunDisposition.Running)]
    [InlineData((int)GmSessionRunDisposition.Stopping)]
    [InlineData((int)GmSessionRunDisposition.Uncertain)]
    public async Task ColdNonterminal_RefusesBeforeRecoveryAndMutation(int disposition)
    {
        Write((GmSessionRunDisposition)disposition);var before=File.ReadAllBytes(RecordPath);
        var error=await Record.ExceptionAsync(async()=>{await using var lease=await _files.AcquireCanonicalWriteLeaseAsync();});
        Assert.NotNull(error);Assert.Equal(before,File.ReadAllBytes(RecordPath));
        Assert.False(File.Exists(_files.SessionGenerationPath));
        Assert.False(Directory.Exists(Path.Combine(_root,".boe_runtime/trusted-local-publication-v1")));
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task InitializedMissingOrInvalid_RefusesClearBeforeEffects(bool corrupt)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(RecordPath)!);if(corrupt)File.WriteAllText(RecordPath,"{");
        var marker=_files.ResolvePath("game_state/marker.txt");File.WriteAllText(marker,"original");
        var error=await Record.ExceptionAsync(()=>_files.ClearGameStateAsync());
        Assert.NotNull(error);Assert.Equal("original",File.ReadAllText(marker));Assert.False(File.Exists(_files.SessionGenerationPath));
    }
    [Fact]
    public async Task BoundedGeneration_RejectsOversizeBeforeAllocatingAuthority()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_files.SessionGenerationPath)!);
        var text="{\"schemaVersion\":1,\"generationId\":\""+Guid.NewGuid().ToString("N")+"\",\"extension\":\""+new string('x',65536)+"\"}";
        File.WriteAllText(_files.SessionGenerationPath,text);
        await using var lease=await _files.AcquireCanonicalWriteLeaseAsync();
        Assert.Throws<InvalidDataException>(()=>_files.ReadLocalGenerationSnapshot(lease));
        Assert.Equal(text,File.ReadAllText(_files.SessionGenerationPath));
    }
    [Theory]
    [InlineData("write-fence")]
    [InlineData("before-command-release")]
    [InlineData("before-command-cancel")]
    [InlineData("participating-release")]
    [InlineData("participating-cancel")]
    [InlineData("idle-defer")]
    [InlineData("replaced-stopped-predecessor")]
    [InlineData("guarded-second-read-release")]
    [InlineData("cold-main-release")]
    [InlineData("cold-main-cancel")]
    [InlineData("cold-main-disappear")]
    [InlineData("lifecycle-absent")]
    [InlineData("lifecycle-stopped")]
    [InlineData("lifecycle-try-current")]
    [InlineData("lifecycle-try-stale")]
    [InlineData("lifecycle-cancel")]
    public async Task HeldLease_RechecksMainRecordBeforeWrite(string boundary)
    {
        if(boundary.StartsWith("lifecycle-",StringComparison.Ordinal))
        {
            await AssertLifecycleOriginalAdmission(boundary);
            return;
        }
        if(boundary.StartsWith("cold-main-",StringComparison.Ordinal))
        {
            await AssertColdMainOpening(boundary);
            return;
        }
        if(boundary.StartsWith("before-command-",StringComparison.Ordinal))
        {
            await AssertExactMainRead(boundary=="before-command-cancel");
            return;
        }
        if(boundary!="write-fence")
        {
            if(boundary=="guarded-second-read-release")
            {
                await AssertExactGuardedSecondRead();
                return;
            }
            if(boundary=="replaced-stopped-predecessor")
            {
                if(!OperatingSystem.IsLinux())return;
                var original=Write(GmSessionRunDisposition.Stopped);
                var replacement=Write(GmSessionRunDisposition.Stopped);
                await Assert.ThrowsAsync<IOException>(()=>GmSessionRunCoordinator.OpenNeutralAsync(_files,
                    stoppedPredecessor:original.Identity,onBoundLaunchSharing:()=>Task.CompletedTask));
                using var released=await GmMainOwnerGuard.AcquireAsync(_files.BasePath);
                Assert.Equal(replacement,GmSessionRunRecordCodec.Decode(GmSessionRunPersistence.Read(_files.BasePath)!));
                return;
            }
            await AssertExactParticipatingRead(boundary);
            return;
        }
        await using var lease=await _files.AcquireCanonicalWriteLeaseAsync();Write(GmSessionRunDisposition.Running);
        var error=await Record.ExceptionAsync(()=>_files.WriteFileAtomicAsync(lease,"game_state/blocked.txt","blocked"));
        Assert.NotNull(error);Assert.False(File.Exists(_files.ResolvePath("game_state/blocked.txt")));
    }
    private async Task AssertLifecycleOriginalAdmission(string scenario)
    {
        if(!OperatingSystem.IsLinux() && !OperatingSystem.IsWindows())return;
        string generation;
        await using(var seed=await _files.AcquireCanonicalWriteLeaseAsync())
            generation=_files.GetOrCreateSessionGeneration(seed);
        if(scenario!="lifecycle-absent")Write(GmSessionRunDisposition.Stopped);
        var prior=File.Exists(RecordPath)?File.ReadAllBytes(RecordPath):null;

        if(scenario=="lifecycle-cancel")
        {
            using var cancelled=new CancellationTokenSource();cancelled.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>
                _files.AcquireBoundLaunchLifecycleLeaseAsync(()=>Task.CompletedTask,cancelled.Token));
        }
        else if(scenario=="lifecycle-try-stale")
        {
            Assert.Null(await _files.TryAcquireSessionLifecycleLeaseAsync(Guid.NewGuid().ToString("N")));
        }
        else
        {
            var acquired=scenario=="lifecycle-try-current"
                ? await _files.TryAcquireSessionLifecycleLeaseAsync(generation)
                : await _files.AcquireSessionLifecycleLeaseAsync();
            Assert.NotNull(acquired);
            await using(var lifecycle=acquired!)
            {
                var guardPath=Path.Combine(_root,".boe_runtime/locks/gm-main-owner.lock");
                var busy=Assert.ThrowsAny<IOException>(()=>
                {
                    using var independent=new FileStream(guardPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
                });
                Assert.True(FileSystemManager.IsSupportedConstructorSharingFailure(busy));
                // A successful child write lease must retain this same Main
                // admission, not release and reacquire the external guard.
                await using(var canonical=await _files.AcquireCanonicalWriteLeaseAsync())
                {
                    Assert.NotNull(canonical.MainAdmission);
                    Assert.NotNull(lifecycle.MainAdmission);
                    Assert.True(canonical.MainAdmission!.SharesAccess(lifecycle.MainAdmission!));
                    Assert.Equal(generation,_files.ReadExistingSessionGeneration(canonical));
                }
                Assert.True(lifecycle.IsActive);
                var still=Assert.ThrowsAny<IOException>(()=>
                {
                    using var independent=new FileStream(guardPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
                });
                Assert.True(FileSystemManager.IsSupportedConstructorSharingFailure(still));
            }
        }
        if(prior==null)Assert.False(File.Exists(RecordPath));else Assert.Equal(prior,File.ReadAllBytes(RecordPath));
        using var next=await GmMainOwnerGuard.AcquireAsync(_files.BasePath,attempts:1);
    }
    private async Task AssertColdMainOpening(string scenario)
    {
        if(!OperatingSystem.IsLinux())return; // production Windows has a separate startup seam
        var original=Write(GmSessionRunDisposition.Stopped);
        var before=File.ReadAllBytes(RecordPath);
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var witnessed=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var hold=new FileStream(RecordPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
        var sharing=Assert.ThrowsAny<IOException>(()=>
        {
            using var probe=new FileStream(RecordPath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        });
        Assert.True(FileSystemManager.IsSupportedConstructorSharingFailure(sharing));
        var open=GmSessionRunCoordinator.OpenNeutralAsync(_files,
            onBoundLaunchSharing:()=>{witnessed.TrySetResult();return Task.CompletedTask;},token:deadline.Token);
        await Task.WhenAny(witnessed.Task,open).WaitAsync(deadline.Token);
        Assert.True(witnessed.Task.IsCompletedSuccessfully);
        Assert.False(open.IsCompleted);
        Assert.Null(_files.CanonicalRootAuthorityIdentity.MainCoordinator);
        if(scenario=="cold-main-cancel")
        {
            deadline.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>open);
        }
        if(scenario=="cold-main-disappear")
        {
            File.Delete(RecordPath);
            Directory.Delete(Path.GetDirectoryName(RecordPath)!);
        }
        hold.Dispose();
        if(scenario=="cold-main-disappear")
        {
            await Assert.ThrowsAnyAsync<IOException>(()=>open);
            Assert.False(File.Exists(RecordPath));
        }
        if(scenario=="cold-main-release")
        {
            var owner=await open;
            Assert.Equal(original,owner.Record);
            Assert.Equal(before,File.ReadAllBytes(RecordPath));
            // Deliberately cancel before Prepared; the same original launch
            // cleanup must retire the quiescent owner without starting a child.
            using var cancelled=new CancellationTokenSource();
            cancelled.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>owner.LaunchNeutralAsync(null!,cancelled.Token,
                onBoundLaunchSharing:()=>Task.CompletedTask));
            Assert.False(owner.RetainsAuthority);
        }
        Assert.Null(_files.CanonicalRootAuthorityIdentity.MainCoordinator);
        using var later=await GmMainOwnerGuard.AcquireAsync(_files.BasePath);
        if(scenario!="cold-main-disappear")Assert.Equal(before,File.ReadAllBytes(RecordPath));
    }
    [Theory]
    [InlineData("cancel")]
    [InlineData("generation-changed")]
    [InlineData("configuration-changed")]
    [InlineData("generation-during-config")]
    public async Task PreparedCasWaitsWithoutBorrowedPhysicalScopes(string boundary)
    {
        if(!OperatingSystem.IsLinux())return;
        string generation;
        await using(var lease=await _files.AcquireCanonicalWriteLeaseAsync())
            generation=_files.GetOrCreateSessionGeneration(lease);
        var original=Write(GmSessionRunDisposition.Stopped);
        var before=File.ReadAllBytes(RecordPath);
        var generationBefore=File.ReadAllBytes(_files.SessionGenerationPath);
        var configPath=_files.ResolvePath("config.json");
        File.WriteAllText(configPath,"{}");
        var withConfig=boundary is "configuration-changed" or "generation-during-config";
        void ReplaceGeneration()
        {
            var replacement=System.Text.Json.Nodes.JsonNode.Parse(generationBefore)!.AsObject();
            var originalKey=replacement.Select(pair=>pair.Key)
                .Single(key=>string.Equals(key,"generationId",StringComparison.OrdinalIgnoreCase));
            Assert.Equal(generation,replacement[originalKey]!.GetValue<string>());
            replacement[originalKey]=Guid.NewGuid().ToString("N");
            File.WriteAllText(_files.SessionGenerationPath,replacement.ToJsonString());
        }
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var waiting=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var continueAfterWitness=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var admissions=0;var verifications=0;
        string? configSource=null;
        Func<Task> onWait=async()=>
        {
            waiting.TrySetResult();
            await continueAfterWitness.Task.WaitAsync(deadline.Token);
        };
        var owner=withConfig
            ? await GmSessionRunCoordinator.OpenProductionAsync(_files,onBoundLaunchSharing:onWait,token:deadline.Token)
            : await GmSessionRunCoordinator.OpenNeutralAsync(_files,onBoundLaunchSharing:onWait,token:deadline.Token);
        using var held=new FileStream(RecordPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
        var sharing=Assert.ThrowsAny<IOException>(()=>
        {
            using var probe=new FileStream(RecordPath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        });
        Assert.True(FileSystemManager.IsSupportedConstructorSharingFailure(sharing));
        var launching=withConfig
            ? owner.LaunchProductionAsync(async lease=>
            {
                admissions++;
                configSource=await _files.ReadFileAsync(lease,"config.json");
                // The negative case must never reach native preparation.
                return new ProductionMainConfiguration("unused","unused","unused",_root,new(80,25));
            },deadline.Token,expectedGeneration:generation,onBoundLaunchSharing:onWait,
            revalidateAdmittedConfiguration:async lease=>
            {
                verifications++;
                if(!string.Equals(configSource,await _files.ReadFileAsync(lease,"config.json"),StringComparison.Ordinal))
                    throw new InvalidDataException("Original config changed.");
                if(boundary=="generation-during-config")ReplaceGeneration();
            })
            : owner.LaunchNeutralAsync(null!,deadline.Token,expectedGeneration:generation,onBoundLaunchSharing:onWait);
        try
        {
            await Task.WhenAny(waiting.Task,launching).WaitAsync(deadline.Token);
            Assert.True(waiting.Task.IsCompletedSuccessfully);
            Assert.False(launching.IsCompleted);
            Assert.True(owner.RetainsAuthority);
            Assert.False(owner.IsUncertain);
            Assert.False(owner.HasMetadataDebt);
            Assert.Equal(original,owner.Record);
            Assert.Single(Directory.EnumerateFileSystemEntries(Path.GetDirectoryName(RecordPath)!));
            held.Position=0;
            var still=new byte[before.Length];held.ReadExactly(still);
            Assert.Equal(before,still);
            // Independent physical handles, while the original Main remains
            // retained. The onWait latch cannot run with either scope held.
            using(var lifecycle=new FileStream(_files.SessionLifecycleLockPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
            using(var canonical=new FileStream(_files.CanonicalWriteLockPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None)) { }
            if(boundary=="cancel")
            {
                deadline.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>launching);
            }
            else
            {
                if(boundary=="configuration-changed")File.WriteAllText(configPath,"{\"Language\":\"changed\"}");
                else if(boundary=="generation-changed")ReplaceGeneration();
                held.Dispose();continueAfterWitness.TrySetResult();
                var error=await Record.ExceptionAsync(()=>launching);
                Assert.NotNull(error);
                if(boundary=="configuration-changed")Assert.IsType<InvalidDataException>(error);
                else Assert.IsAssignableFrom<IOException>(error);
                Assert.Equal(withConfig?1:0,admissions);
                Assert.Equal(withConfig?1:0,verifications);
            }
            Assert.False(owner.RetainsAuthority);
            Assert.False(owner.IsUncertain);
            Assert.False(owner.HasMetadataDebt);
            Assert.Null(_files.CanonicalRootAuthorityIdentity.MainCoordinator);
            held.Dispose();
            Assert.Equal(before,File.ReadAllBytes(RecordPath));
            Assert.Single(Directory.EnumerateFileSystemEntries(Path.GetDirectoryName(RecordPath)!));
            using var next=await GmMainOwnerGuard.AcquireAsync(_files.BasePath);
        }
        finally
        {
            deadline.Cancel();continueAfterWitness.TrySetResult();held.Dispose();
            try{await launching.WaitAsync(TimeSpan.FromSeconds(5));}catch(Exception){/* original assertion retains the failure */}
        }
    }

    private async Task AssertExactMainRead(bool cancel)
    {
        if(!OperatingSystem.IsLinux() && !OperatingSystem.IsWindows())return;
        var original=Write(GmSessionRunDisposition.Running);
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var witnessed=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var hold=new FileStream(RecordPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
        var read=GmSessionRunPersistence.ReadBeforeSendAsync(_files.BasePath,deadline.Token,()=>
        { witnessed.TrySetResult();return Task.CompletedTask; });
        await Task.WhenAny(witnessed.Task,read).WaitAsync(deadline.Token);
        Assert.True(witnessed.Task.IsCompletedSuccessfully);
        Assert.False(read.IsCompleted);
        if(cancel)
        {
            deadline.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async()=> { await read; });
        }
        hold.Dispose();
        if(!cancel)
            Assert.Equal(original,GmSessionRunRecordCodec.Decode((await read)!));
    }
    private async Task AssertExactParticipatingRead(string scenario)
    {
        if(!OperatingSystem.IsLinux() && !OperatingSystem.IsWindows())return;
        var original=Write(GmSessionRunDisposition.Stopped);
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var hold=new FileStream(RecordPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
        using var main=_files.BeginParticipatingMainAdmission();
        var observed=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var idle=scenario=="idle-defer";
        var task=main.AcquireAsync(deadline.Token,deferBrowserIntentSharing:idle,onPreSendWait:()=>
        { observed.TrySetResult();return Task.CompletedTask; });
        if(idle)
        {
            await Assert.ThrowsAsync<GmSessionRunPersistence.MainRecordOpenBusy>(()=>task);
            Assert.False(observed.Task.IsCompleted);
            Assert.False(main.Acquired);
            return;
        }
        await Task.WhenAny(observed.Task,task).WaitAsync(deadline.Token);
        Assert.True(observed.Task.IsCompletedSuccessfully);
        Assert.False(task.IsCompleted);
        Assert.False(main.Acquired);
        Assert.False(main.OwnsRemote);
        if(scenario=="participating-cancel")
        {
            deadline.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>task);
        }
        hold.Dispose();
        if(!deadline.IsCancellationRequested)
        {
            await task;
            Assert.True(main.Acquired);
            Assert.False(main.OwnsRemote);
        }
        Assert.Equal(original,GmSessionRunRecordCodec.Decode(GmSessionRunPersistence.Read(_files.BasePath)!));
    }
    private async Task AssertExactGuardedSecondRead()
    {
        if(!OperatingSystem.IsLinux() && !OperatingSystem.IsWindows())return;
        var original=Write(GmSessionRunDisposition.Stopped);
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var independentGuard=await GmMainOwnerGuard.AcquireAsync(_files.BasePath,deadline.Token);
        FileStream? heldMain=null;
        var sawPhysicalSharing=false;
        var observed=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var contender=new FileSystemManager(_files.BasePath,NullLogger<FileSystemManager>.Instance,
            PhysicalLoadTransactionOperations.Instance,new FileSystemManagerHooks{MainOwnerLockContendedAsync=()=>
            {
                if(heldMain!=null)return Task.CompletedTask;
                heldMain=new FileStream(RecordPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
                var failure=Record.Exception(()=>GmSessionRunPersistence.Read(_files.BasePath));
                sawPhysicalSharing=failure is IOException io && FileSystemManager.IsSupportedConstructorSharingFailure(io);
                independentGuard.Dispose();
                return Task.CompletedTask;
            }});
        await using var main=contender.BeginParticipatingMainAdmission();
        Task? attempt=null;
        try
        {
            attempt=main.AcquireAsync(deadline.Token,onPreSendWait:()=>
            { observed.TrySetResult();return Task.CompletedTask; });
            await Task.WhenAny(observed.Task,attempt).WaitAsync(deadline.Token);
            Assert.True(sawPhysicalSharing);
            if(attempt.IsFaulted)await attempt;
            Assert.True(observed.Task.IsCompletedSuccessfully);
            Assert.False(main.Acquired);
            Assert.False(main.OwnsRemote);
            // The short speculative guard must be released before signalling
            // this wait, while the independent holder of main.json remains.
            using(await GmMainOwnerGuard.AcquireAsync(_files.BasePath,deadline.Token,attempts:1)) { }
        }
        finally
        {
            heldMain?.Dispose();
            if(attempt!=null)await attempt;
        }
        Assert.True(main.Acquired);
        Assert.False(main.OwnsRemote);
        Assert.Equal(original,GmSessionRunRecordCodec.Decode(GmSessionRunPersistence.Read(_files.BasePath)!));
    }
    [Fact]
    public async Task StoppedTombstone_ClearRetainsEpochOutsideReplacement()
    {
        Write(GmSessionRunDisposition.Stopped);var before=File.ReadAllBytes(RecordPath);
        await _files.ClearGameStateAsync();Assert.Equal(before,File.ReadAllBytes(RecordPath));
    }
    [Theory]
    [InlineData((int)MainRunIoStage.NamespaceCreated)]
    [InlineData((int)MainRunIoStage.Staged)]
    [InlineData((int)MainRunIoStage.FileFlushed)]
    [InlineData((int)MainRunIoStage.Renamed)]
    [InlineData((int)MainRunIoStage.DirectoryFlushed)]
    [InlineData((int)MainRunIoStage.Readback)]
    public async Task MetadataFault_RetainsFrozenPlanAndOriginalGuard(int stage)
    {
        using var guard=await GmMainOwnerGuard.AcquireAsync(_files.BasePath);
        var fired=false;var disk=new GmSessionRunPersistence(guard,s=>{if(!fired && (int)s==stage){fired=true;throw new IOException("owned metadata fault");}});
        var id=new GmSessionRunIdentity(_files.BasePath,Guid.NewGuid().ToString("N"),Guid.Empty.ToString("N"),1,
            GmSessionRunBackend.LinuxSupervisor,Guid.NewGuid().ToString("N"),"fixture-boot");
        var prepared=new GmSessionRunRecord(1,id,GmSessionRunDisposition.Prepared,null);
        Assert.Throws<IOException>(()=>disk.Publish(null,prepared));Assert.True(fired);Assert.True(disk.HasDebt);
        Assert.Throws<IOException>(()=>disk.Publish(null,prepared with{Disposition=GmSessionRunDisposition.Running}));
        Task<Exception?> contender;
        using(ExecutionContext.SuppressFlow())contender=Task.Run(()=>Record.ExceptionAsync(async()=>{await using var l=await _files.AcquireCanonicalWriteLeaseAsync();}));
        Assert.NotNull(await contender);
        disk.Retry();Assert.False(disk.HasDebt);Assert.Equal(GmSessionRunRecordCodec.Encode(prepared),File.ReadAllBytes(RecordPath));
    }
    [Fact]
    public async Task InitializationParentBarrier_IsReplayedBeforeRetryAck()
    {
        using var guard=await GmMainOwnerGuard.AcquireAsync(_files.BasePath);var calls=0;
        var disk=new GmSessionRunPersistence(guard,s=>{if(s==MainRunIoStage.BeforeNamespaceParentFlush && ++calls==1)throw new IOException("parent barrier unavailable");});
        var id=new GmSessionRunIdentity(_files.BasePath,Guid.NewGuid().ToString("N"),Guid.Empty.ToString("N"),1,GmSessionRunBackend.LinuxSupervisor,Guid.NewGuid().ToString("N"),"fixture-boot");
        Assert.Throws<IOException>(()=>disk.Publish(null,new(1,id,GmSessionRunDisposition.Prepared,null)));
        disk.Retry();Assert.Equal(2,calls);
    }
    [Fact]
    public async Task ActualBrowserLoad_GuardSpansCommittedMenuRefreshAndClosing()
    {
        var state=PortableSaveFixture.Seed(_files);
        var save=new SaveLoadService(_files,state,NullLogger<SaveLoadService>.Instance);
        Assert.True(await save.SaveGameAsync("main-fence","synthetic fixture"));
        var path=Assert.Single(Directory.GetFiles(_files.ResolvePath("saves/manual_saves"),"*.zip"));
        var writes=new BrowserLocalWriteCoordinator(_files,new LocalUiSessionLockService(_files));
        var session=new LocalWebUiSessionStatusService(_files,writes);
        var dashboard=new BrowserLifecycleDashboardService(_files,session,new ValidationService(_files,NullLogger<ValidationService>.Instance));
        var menu=new LocalWebUiMainMenuService(_files,dashboard,save,state,writes);var guarded=false;
        menu.BeforeCommittedMenuRefresh=async()=>{
            Task<bool> competitor;
            using(ExecutionContext.SuppressFlow())competitor=Task.Run(async()=>{try{using var g=await GmMainOwnerGuard.AcquireAsync(_files.BasePath);return false;}catch(IOException){return true;}});
            guarded=await competitor;
        };
        var result=await menu.LoadSaveAsync(new("manual:"+Path.GetFileName(path)));
        Assert.True(result.Success);Assert.False(result.ContinuationBlocked);Assert.True(guarded);
        using var after=await GmMainOwnerGuard.AcquireAsync(_files.BasePath);
    }
    public void Dispose(){if(Directory.Exists(_root))Directory.Delete(_root,true);}
}
