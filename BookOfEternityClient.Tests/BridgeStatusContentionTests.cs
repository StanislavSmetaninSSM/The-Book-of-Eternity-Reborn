using BookOfEternityClient.Core;
using BookOfEternityClient.Services;
using BookOfEternityClient.Services.GmRuntime;
using BookOfEternityClient.WebUi;
using BookOfEternityGMBridge;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed partial class BridgeStatusContentionTests : IDisposable
{
    private const string Status = "game_state/control/gm_bridge_status.json";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "boe-status-contention-" + Guid.NewGuid().ToString("N"));
    private readonly byte[] _before = "{\"ready\":true,\"marker\":\"before\"}"u8.ToArray();
    private readonly byte[] _after = "{\"ready\":false,\"marker\":\"after\"}"u8.ToArray();
    private FileSystemManager Create(FileSystemManagerHooks? hooks = null) =>
        new(_root, NullLogger<FileSystemManager>.Instance, PhysicalLoadTransactionOperations.Instance, hooks);

    private async Task<FileSystemManager> SeedAsync(FileSystemManagerHooks? hooks = null)
    {
        var files = Create(hooks); files.EnsureDirectoryStructure();
        await files.WriteFileAtomicBytesAsync(Status, _before);
        return files;
    }

    [Fact]
    public async Task DiagnosticStatusRead_WaitsForHeldStatusFileAndReturnsExactBytes()
    {
        var files = await SeedAsync();
        Task<string?> read;
        using (var held = new FileStream(files.ResolvePath(Status), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            read = files.ReadDiagnosticStatusAsync(Status);
            Assert.Equal((null, true), await files.PollDiagnosticStatusAsync(Status)
                .WaitAsync(TimeSpan.FromSeconds(4)));
            var duringHold = await Task.WhenAny(read, Task.Delay(300));
            if (ReferenceEquals(duringHold, read))
                Assert.True(false, $"Status read ended while the original file was still held: {await Record.ExceptionAsync(() => read)}");
        }
        Assert.Equal(System.Text.Encoding.UTF8.GetString(_before), await read.WaitAsync(TimeSpan.FromSeconds(4)));
    }

    [Fact]
    public async Task DiagnosticStatusRead_CancellationDoesNotWaitForRelease()
    {
        var files = await SeedAsync();
        using var cancellation = new CancellationTokenSource();
        using (var held = new FileStream(files.ResolvePath(Status), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var read = files.ReadDiagnosticStatusAsync(Status, cancellation.Token);
            Assert.False(read.IsCompleted);
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read.WaitAsync(TimeSpan.FromSeconds(4)));
        }
        Assert.Equal(System.Text.Encoding.UTF8.GetString(_before), await files.ReadDiagnosticStatusAsync(Status));
    }

    [Fact]
    public async Task DiagnosticStatusRead_MissingStaysAbsentAndOversizeDoesNotLookBusy()
    {
        var files = Create();
        files.EnsureDirectoryStructure();
        Assert.Null(await files.ReadDiagnosticStatusAsync(Status));
        File.WriteAllBytes(files.ResolvePath(Status), new byte[65_537]);
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            files.ReadDiagnosticStatusAsync(Status).WaitAsync(TimeSpan.FromSeconds(4)));
    }

    [Theory]
    [InlineData("status-cancellation")]
    [InlineData("metadata-release")]
    [InlineData("metadata-cancellation")]
    [InlineData("metadata-orphan")]
    [InlineData("status-long-main")]
    [InlineData("status-long-load")]
    [InlineData("status-replaced-main")]
    [InlineData("status-replaced-load")]
    public async Task LoadStatusWait_CancelBeforeSendingDoesNotPoisonOriginalRoot(string scenario)
    {
        if (scenario.StartsWith("status-long-", StringComparison.Ordinal) || scenario.StartsWith("status-replaced-", StringComparison.Ordinal))
        {
            await PreSendStatusWaitKeepsOriginalDecision(scenario.EndsWith("-load", StringComparison.Ordinal), scenario.StartsWith("status-replaced-", StringComparison.Ordinal));
            return;
        }
        if (scenario == "metadata-orphan") { await OrphanedMetadataStageIsRejectedWithoutPoisoningLoad(); return; }
        if (scenario != "status-cancellation")
        {
            await RealMetadataPublication_LoadWaitsOrCancelsWithNoFrameAndCanReserveAgain(scenario == "metadata-cancellation");
            return;
        }
        var files = await SeedAsync();
        using var cancellation = new CancellationTokenSource();
        using (var held = new FileStream(files.ResolvePath(Status), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        await using (var operation = GmLoadSessionOperation.Reserve(files, Guid.NewGuid().ToString("N"), "save", null))
        {
            var stop = operation.StopAsync(cancellation.Token);
            Assert.False(stop.IsCompleted);
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stop.WaitAsync(TimeSpan.FromSeconds(4)));
            Assert.Equal(GmLoadMainState.Refused, operation.State);
        }
        await using var later = GmLoadSessionOperation.Reserve(files, Guid.NewGuid().ToString("N"), "save", null);
        Assert.Equal(GmLoadMainState.Refused, later.State);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BrowserLoadStatusWait_KnownPreSendCancellationLeavesContinuationAvailable(bool explicitCancel)
    {
        var files = await SeedAsync();
        // These dependencies belong to post-admission work and must not be reached.
        var menu = new LocalWebUiMainMenuService(files, null!, null!, null!, null!);
        using var cancellation = new CancellationTokenSource();
        using (var held = new FileStream(files.ResolvePath(Status), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var operationId = Guid.NewGuid().ToString("N");
            var load = menu.LoadSaveAsync(new BrowserLoadSaveRequest("save", operationId), cancelled: cancellation.Token);
            Assert.False(load.IsCompleted);
            Task<BrowserLoadSaveResultDto>? cancel = null;
            if (explicitCancel) cancel = menu.CancelLoadAsync(new BrowserLoadCompletionRequest(operationId, null, false));
            else cancellation.Cancel();
            var result = await load.WaitAsync(TimeSpan.FromSeconds(4));
            if (cancel != null) Assert.Equal(result, await cancel.WaitAsync(TimeSpan.FromSeconds(4)));
            Assert.Equal(LoadReplacementDisposition.NotLoaded, result.Disposition);
            Assert.Equal(GmLoadMainState.Refused, result.MainSessionState);
            Assert.False(result.Success || result.ContinuationBlocked || result.NeedsFollowUp);
        }
        await using var later = GmLoadSessionOperation.Reserve(files, Guid.NewGuid().ToString("N"), "save", null);
        Assert.Equal(GmLoadMainState.Refused, later.State);
    }

    [Fact]
    public async Task RealHeldLockRefusal_IsOriginBoundAndCannotBeReusedAfterAcquisition()
    {
        Exception? lateFailure = null;
        var files = await SeedAsync(new FileSystemManagerHooks {
            AfterCanonicalWriteLockOpenedAsync = () => lateFailure == null ? Task.CompletedTask : Task.FromException(lateFailure)
        });
        Exception failure;
        using (var held = new FileStream(files.CanonicalWriteLockPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            // A genuine one-shot optional probe, not an ordinary command
            // whose new contract is to wait for this independently held lock.
            var deferred=await Assert.ThrowsAsync<IdleDaemonBootstrapBusyException>(async ()=>
            {
                await using var lease=await files.AcquireIdleDaemonBootstrapLeaseAsync();
            });
            failure=Assert.IsAssignableFrom<IOException>(deferred.InnerException);
            // The genuine constructor control establishes the supported platform sharing code.
            var constructorFailure = failure.InnerException ?? failure;
            if (OperatingSystem.IsLinux()) Assert.Equal(11, constructorFailure.HResult);
            else
            {
                Assert.True(OperatingSystem.IsWindows(), "Sharing classification is qualified only for Linux and Windows.");
                Assert.Contains(constructorFailure.HResult & 0xFFFF, new[] { 32, 33 });
            }
            Assert.Equal(_before, File.ReadAllBytes(files.ResolvePath(Status)));
        }
        // Later code surfacing the original failure must not be treated as an acquisition deferral.
        lateFailure = failure;
        Assert.Same(failure, await Record.ExceptionAsync(() => files.TryPublishGmBridgeStatusAsync(_after)));
        lateFailure = null;
        await using (var fresh = await files.AcquireCanonicalWriteLeaseAsync()) Assert.True(fresh.IsActive);
        Assert.True(files.IsOriginalCanonicalLockContention(failure));
        Assert.False(Create().IsOriginalCanonicalLockContention(failure));
        Assert.False(files.IsOriginalCanonicalLockContention(new IOException("wrapped", failure)));
        Assert.Equal(_before, File.ReadAllBytes(files.ResolvePath(Status)));
    }

    [Fact]
    public async Task RealHeldLock_StatusWriterReturnsNoWriteOnlyAfterOriginalAcquisitionUnwinds()
    {
        var attempts=0;
        var files = await SeedAsync(new FileSystemManagerHooks {
            BeforeCanonicalWriteLockOpenAsync=()=>{Interlocked.Increment(ref attempts);return Task.CompletedTask;}
        });
        var before=Volatile.Read(ref attempts);
        using (var held = new FileStream(files.CanonicalWriteLockPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.False(await files.TryPublishGmBridgeStatusAsync(_after));
            Assert.Equal(before+1,Volatile.Read(ref attempts));
            Assert.Equal(_before, File.ReadAllBytes(files.ResolvePath(Status)));
        }
        Assert.True(await files.TryPublishGmBridgeStatusAsync(_after));
        Assert.Equal(before+2,Volatile.Read(ref attempts));
        Assert.Equal(_after, File.ReadAllBytes(files.ResolvePath(Status)));
    }

    [Theory]
    [InlineData("before-open")]
    [InlineData("after-open")]
    [InlineData("publication")]
    [InlineData("close")]
    public async Task OtherBoundaryFailures_AreNeverReportedAsNoWriteContention(string stage)
    {
        var armed = false;
        var publicationFailures=0;
        var sentinel = new SharingShapedFailure();
        var closer = new ThrowingClose(sentinel);
        var files = await SeedAsync(new FileSystemManagerHooks {
            BeforeCanonicalWriteLockOpenAsync = () => armed && stage == "before-open" ? Task.FromException(sentinel) : Task.CompletedTask,
            AfterCanonicalWriteLockOpenedAsync = () => armed && stage == "after-open" ? Task.FromException(sentinel) : Task.CompletedTask,
            LocalPublicationObserver = (phase, _) => { if (armed && stage == "publication" && phase == TrustedLocalPublicationPhase.MemberPublished) { Interlocked.Increment(ref publicationFailures);throw sentinel; } },
            OrdinaryWriteLeaseCloseContextFactory = () => armed && stage == "close" ? closer : null
        });
        armed = true;
        var failure = await Record.ExceptionAsync(() => files.TryPublishGmBridgeStatusAsync(_after));
        Assert.NotNull(failure);
        Assert.True(ContainsOriginal(failure, sentinel));
        Assert.False(files.IsOriginalCanonicalLockContention(failure));
        if (stage == "before-open" || stage == "after-open") Assert.Equal(_before, File.ReadAllBytes(files.ResolvePath(Status)));
        if (stage == "publication") { Assert.Equal(1,publicationFailures);Assert.Equal(_before,File.ReadAllBytes(files.ResolvePath(Status))); }
        if (stage == "close") { Assert.Equal(1, closer.Calls); Assert.Equal(_after, File.ReadAllBytes(files.ResolvePath(Status))); }
    }

    [Fact]
    public async Task CancelledAcquisition_IsNotContentionAndLeavesOriginalBytes()
    {
        var files = await SeedAsync();
        using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        var failure = await Record.ExceptionAsync(async () => {
            await using var lease = await files.AcquireCanonicalWriteLeaseAsync(cancellationToken: cancellation.Token);
        });
        Assert.IsAssignableFrom<OperationCanceledException>(failure);
        Assert.False(files.IsOriginalCanonicalLockContention(failure!));
        Assert.Equal(_before, File.ReadAllBytes(files.ResolvePath(Status)));
    }

    [Theory]
    [InlineData(false, false, false, (int)BridgeHost.StatusBackpressureDecision.Refuse)]
    [InlineData(false, false, true, (int)BridgeHost.StatusBackpressureDecision.Refuse)]
    [InlineData(true, true, false, (int)BridgeHost.StatusBackpressureDecision.DiscardSealed)]
    [InlineData(true, true, true, (int)BridgeHost.StatusBackpressureDecision.DiscardSealed)]
    [InlineData(true, false, true, (int)BridgeHost.StatusBackpressureDecision.KeepNewer)]
    [InlineData(true, false, false, (int)BridgeHost.StatusBackpressureDecision.RestoreRefused)]
    public void DeferredSnapshotDecision_IsOnlyBookkeeping(bool succeeded, bool sealedPublication, bool pending,
        int expected) =>
        Assert.Equal((BridgeHost.StatusBackpressureDecision)expected, BridgeHost.DecideStatusBackpressure(succeeded, sealedPublication, pending));

    private static bool ContainsOriginal(Exception? error, Exception original) =>
        ReferenceEquals(error, original) || error is AggregateException aggregate && aggregate.InnerExceptions.Any(item => ContainsOriginal(item, original)) ||
        error?.InnerException != null && ContainsOriginal(error.InnerException, original);
    private sealed class SharingShapedFailure : IOException { internal SharingShapedFailure() : base("non-acquisition sentinel") { HResult = OperatingSystem.IsLinux() ? 11 : unchecked((int)0x80070020); } }
    private sealed class ThrowingClose(Exception failure) : IDisposable { internal int Calls; public void Dispose() { Calls++; throw failure; } }
    public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }
}
