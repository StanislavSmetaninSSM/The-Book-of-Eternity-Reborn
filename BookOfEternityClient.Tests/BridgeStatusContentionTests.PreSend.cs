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

}
