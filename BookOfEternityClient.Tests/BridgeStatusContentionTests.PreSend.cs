using BookOfEternityClient.Core;
using BookOfEternityClient.Services.GmRuntime;
using BookOfEternityClient.WebUi;
using Xunit;
namespace BookOfEternityClient.Tests;

public sealed partial class BridgeStatusContentionTests
{
    private async Task RealMetadataPublication_LoadWaitsOrCancelsWithNoFrameAndCanReserveAgain(bool cancel)
    {
        var files = Create();
        files.EnsureDirectoryStructure();
        using var guard = await GmMainOwnerGuard.AcquireAsync(_root);
        var id = new GmSessionRunIdentity(guard.Root, Guid.NewGuid().ToString("N"), Guid.NewGuid().ToString("N"), 1,
            OperatingSystem.IsWindows() ? GmSessionRunBackend.WindowsJob : GmSessionRunBackend.LinuxSupervisor,
            Guid.NewGuid().ToString("N"), "fixture-boot");
        var prepared = new GmSessionRunRecord(1, id, GmSessionRunDisposition.Prepared, null);
        new GmSessionRunPersistence(guard).Publish(null, prepared);
        var staged = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var writer = new GmSessionRunPersistence(guard, phase =>
        {
            if (phase != MainRunIoStage.Staged) return;
            staged.SetResult();
            if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("Original fixture publisher was not released.");
        });
        var running = prepared with { Disposition = GmSessionRunDisposition.Running };
        var published = Task.Run(() => writer.Publish(GmSessionRunRecordCodec.Encode(prepared), running));
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        try
        {
            await staged.Task.WaitAsync(cancellation.Token);
            await using var load = GmLoadSessionOperation.Reserve(files, Guid.NewGuid().ToString("N"), "save", id.GenerationId);
            var stop = load.StopAsync(beforeSendCancellation: cancellation.Token);
            Assert.False(stop.IsCompleted, "Load refused rather than waiting for the original writer.");
            if (cancel)
            {
                cancellation.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stop.WaitAsync(TimeSpan.FromSeconds(2)));
                Assert.False(published.IsCompleted);
            }
            else
            {
                release.Set();
                // Fresh Running record with no bridge status must refuse, not
                // infer NoActiveSession from the former stage or send any IPC.
                var failure = await Assert.ThrowsAsync<IOException>(() => stop.WaitAsync(TimeSpan.FromSeconds(5)));
                Assert.Contains("endpoint is absent", failure.Message);
            }
            Assert.Equal(GmLoadMainState.Refused, load.State);
        }
        finally
        {
            release.Set();
            await published.WaitAsync(TimeSpan.FromSeconds(5));
        }
        await using var fresh = GmLoadSessionOperation.Reserve(files, Guid.NewGuid().ToString("N"), "save", id.GenerationId);
        Assert.Equal(running, GmSessionRunRecordCodec.Decode(GmSessionRunPersistence.Read(_root)!));
        Assert.False(writer.HasDebt);
    }

    private async Task OrphanedMetadataStageIsRejectedWithoutPoisoningLoad()
    {
        var files = Create();
        files.EnsureDirectoryStructure();
        var dir = Path.Combine(_root, ".boe_runtime", "gm-runs");
        Directory.CreateDirectory(dir);
        var orphan = Path.Combine(dir, $"main-{Guid.NewGuid():N}.tmp");
        File.WriteAllText(orphan, "{}");
        await using (var load = GmLoadSessionOperation.Reserve(files, Guid.NewGuid().ToString("N"), "save", Guid.NewGuid().ToString("N")))
        {
            await Assert.ThrowsAsync<IOException>(() => load.StopAsync().WaitAsync(TimeSpan.FromSeconds(2)));
            Assert.Equal(GmLoadMainState.Refused, load.State);
        }
        var menu = new LocalWebUiMainMenuService(files, null!, null!, null!, null!);
        var result = await menu.LoadSaveAsync(new BrowserLoadSaveRequest("save", Guid.NewGuid().ToString("N")))
            .WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(result.Success || result.ContinuationBlocked || result.NeedsFollowUp);
        Assert.Equal(GmLoadMainState.Refused, result.MainSessionState);
        await using var later = GmLoadSessionOperation.Reserve(files, Guid.NewGuid().ToString("N"), "save", Guid.NewGuid().ToString("N"));
        Assert.Equal("{}", File.ReadAllText(orphan));
    }

    private async Task PreSendStatusWaitKeepsOriginalDecision(bool load, bool replaceOwner)
    {
        var files=await SeedAsync();
        using var guard=await GmMainOwnerGuard.AcquireAsync(_root);
        var id=new GmSessionRunIdentity(guard.Root,Guid.NewGuid().ToString("N"),Guid.NewGuid().ToString("N"),1,
            OperatingSystem.IsWindows()?GmSessionRunBackend.WindowsJob:GmSessionRunBackend.LinuxSupervisor,
            Guid.NewGuid().ToString("N"),"fixture-boot");
        var running=new GmSessionRunRecord(1,id,GmSessionRunDisposition.Running,null);
        var writer=new GmSessionRunPersistence(guard);
        writer.Publish(null,running);
        // The long Load case releases just after the 15-second attempt.
        // Its next actual probe is at 31 seconds, beyond the former short
        // fixture deadline. Preserve the >15s hold and allow that one probe.
        using var cancellation=new CancellationTokenSource(TimeSpan.FromSeconds(load&&!replaceOwner?45:25));
        await using var operation=load?GmLoadSessionOperation.Reserve(files,Guid.NewGuid().ToString("N"),"save",id.GenerationId):null;
        async Task Attempt()
        {
            if(operation!=null) await operation.StopAsync(beforeSendCancellation:cancellation.Token);
            else await using (await GmMainOperationClient.OpenAsync(files,cancellation.Token)) { }
        }
        Task pending;
        using(var held=new FileStream(files.ResolvePath(Status),FileMode.Open,FileAccess.ReadWrite,FileShare.None))
        {
            pending=Attempt();
            Assert.Equal((null,true),await files.PollDiagnosticStatusAsync(Status));
            var duration=replaceOwner?120:load?15_600:3_600;
            var delay=Task.Delay(duration);
            Assert.Same(delay,await Task.WhenAny(pending,delay));
            if(replaceOwner)
            {
                var replacement=running with { Identity=id with { RunId=Guid.NewGuid().ToString("N"),GenerationId=Guid.NewGuid().ToString("N"),Epoch=2 } };
                writer.Publish(GmSessionRunRecordCodec.Encode(running),replacement);
            }
        }
        var failure=await Record.ExceptionAsync(()=>pending.WaitAsync(TimeSpan.FromSeconds(load&&!replaceOwner?20:5)));
        if(replaceOwner)
        {
            Assert.NotNull(failure);
            if(load) Assert.Contains("changed while Load waited", failure.Message);
            else Assert.True(GmSessionRunPersistence.IsAdmissionRefusal(failure));
        }
        else
        {
            // Deliberately invalid endpoint; reaching its own refusal proves
            // ordinary parsing resumed after release with no transport frame.
            Assert.Contains("Versioned bridge transport endpoint is absent",Assert.IsType<InvalidDataException>(failure).Message);
        }
        if(operation!=null)Assert.Equal(GmLoadMainState.Refused,operation.State);
        Assert.Equal(_before,File.ReadAllBytes(files.ResolvePath(Status)));
    }

}
