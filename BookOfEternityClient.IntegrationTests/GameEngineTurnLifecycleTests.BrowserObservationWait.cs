using System.Net;
using System.Text.Json;
using BookOfEternityClient.Configuration;
using BookOfEternityClient.Core;
using BookOfEternityClient.Models;
using BookOfEternityClient.Services;
using BookOfEternityClient.WebUi;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed partial class GameEngineTurnLifecycleTests
{
    [Theory]
    [InlineData("/api/session", "wait")]
    [InlineData("/api/client/settings", "wait")]
    [InlineData("/api/audio/settings", "wait")]
    [InlineData("/api/startup-presentation", "wait")]
    [InlineData("/api/session", "cancel")]
    [InlineData("/api/session", "replacement")]
    [InlineData("/api/session", "late")]
    public async Task BrowserObservationWaitsForExactTerminalProcessingOwner(string route, string mode)
    {
        using var owned = new CleanupOwnedFixture(_rootPath, line => _directGachaOutput?.WriteLine(line));
        var deferred = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowRetry = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stagedPreflight = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseStaged = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var armed = false;
        var stagedCut = 0;
        var physicalOpens = 0;
        var hooks = new FileSystemManagerHooks
        {
            BrowserReadPhaseWaitAsync = async token =>
            {
                deferred.TrySetResult();
                if (mode == "replacement") await allowRetry.Task.WaitAsync(token);
            },
            AfterBrowserOriginalPreflightAsync = async () =>
            {
                if (mode != "late" || !armed || Interlocked.Exchange(ref stagedCut, 1) != 0) return;
                stagedPreflight.TrySetResult();
                await releaseStaged.Task;
            },
            AfterCanonicalWriteLockOpenedAsync = () =>
            {
                if (armed) Interlocked.Increment(ref physicalOpens);
                return Task.CompletedTask;
            }
        };
        // Boot real HTTP host before the actual original becomes terminalProcessing.
        var assets = Path.Combine(TestRepoPaths.RepoRoot, "BookOfEternityClient.WebFrontend", "public");
        await using var app = LocalWebUiHost.Build([], new(_rootPath, "http://127.0.0.1:0", assets), hooks);
        await app.StartAsync();
        var (engine, staged) = await PrepareBrowserInputStagingAsync(withRollback: true);
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()), Timeout = TimeSpan.FromSeconds(30) };
        using var cancellation = new CancellationTokenSource();
        Task<HttpResponseMessage>? pending = null;
        var observedPending = false;
        var actualDeferral = false;
        try
        {
            armed = true;
            if (mode == "late")
            {
                pending = client.GetAsync(route, cancellation.Token);
                await stagedPreflight.Task.WaitAsync(TimeSpan.FromSeconds(8));
            }
            await SessionOperationContext.RunParticipatingExpectedSessionAsync(_fs, staged.Binding.Generation, async () =>
            {
                using var owner = _fs.BeginBrowserOriginalOperation(staged.Binding, staged);
                staged = await InvokePrivateAsync<PendingPlayerActionService.Staged>(engine, "ClaimBrowserTerminalAsync", staged);
                Assert.Equal("terminalProcessing", PendingPlayerActionService.Parse(staged.Json, staged.Binding.Generation).Phase);
                var phasePath = _fs.ResolvePath(PendingPlayerActionService.PendingPath);
                var phaseBytes = await File.ReadAllBytesAsync(phasePath);
                if (mode == "late") releaseStaged.TrySetResult();
                else pending = client.GetAsync(route, cancellation.Token);
                await Task.WhenAny(pending!, deferred.Task, Task.Delay(TimeSpan.FromSeconds(4)));
                observedPending = !pending!.IsCompleted;
                actualDeferral = deferred.Task.IsCompletedSuccessfully;
                if (pending.IsCompletedSuccessfully)
                    _directGachaOutput?.WriteLine("HTTP during exact terminal phase: " + (int)pending.Result.StatusCode);
                if (mode == "cancel" && observedPending && actualDeferral)
                {
                    Assert.Equal(0, Volatile.Read(ref physicalOpens));
                    cancellation.Cancel();
                    await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
                    // This sibling is deliberately unmarked/no state lease; it
                    // must run while the actual original is still held.
                    using var sibling = await client.GetAsync("/api/explorer/command-coverage").WaitAsync(TimeSpan.FromSeconds(5));
                    Assert.Equal(HttpStatusCode.OK, sibling.StatusCode);
                    Assert.Equal(0, Volatile.Read(ref physicalOpens));
                    pending = client.GetAsync(route);
                }
                Assert.Equal(phaseBytes, await File.ReadAllBytesAsync(phasePath));

                // Only the original owner restores the existing signed before-image.
                var manifest = await InvokePrivateTaskResultAsync(engine, "LoadPendingTurnSnapshotManifestAsync");
                var snapshot = await InvokePrivateTaskResultAsync(engine, "GetValidatedRollbackSnapshotAsync", manifest);
                await InvokePrivateTaskAsync(engine, "RestorePreTurnBackup", snapshot);
                InvokePrivate(engine, "CleanupBackup", snapshot);
                _fs.AllowBrowserOriginalCleanup();
                _fs.DeleteFile("input/turn_request.json");
                await InvokePrivateTaskAsync(engine, "CleanupPendingTurnSnapshotAsync");
                var turn = JsonSerializer.Deserialize<TurnRequest>(staged.RequestJson, SharedJsonOptions.PrettyCamelCaseUnsafeRelaxed)!;
                var signal = JsonSerializer.Serialize(new
                {
                    sessionId = turn.SessionId, requestId = turn.RequestId, turnNumber = turn.TurnNumber,
                    timestamp = DateTime.UtcNow.ToString("O"), status = "error", error = "Original controlled terminal error."
                });
                await InvokePrivateTaskAsync(engine, "FinishRestoredBrowserActionAsync", staged, "originalTerminalErrorRestored", signal);
                return true;
            });

            string? replacement = null;
            byte[]? replacementSoul = null;
            if (mode == "replacement" && observedPending && actualDeferral)
            {
                await using var lifecycle = await _fs.AcquireSessionLifecycleLeaseAsync();
                await using var lease = await _fs.AcquireSessionReplacementWriteLeaseAsync(lifecycle);
                replacement = _fs.RotateSessionGeneration(lease);
                Assert.NotEqual(staged.Binding.Generation, replacement);
                replacementSoul = await _fs.ReadFileBytesAsync(lease, "game_state/meta/soul_state.json");
            }
            allowRetry.TrySetResult();
            using var response = await pending!.WaitAsync(TimeSpan.FromSeconds(20));
            Assert.True(observedPending, "Browser GET returned before the exact owned terminal phase released: HTTP " + (int)response.StatusCode);
            // At this local late-preflight cut, the ordinary physical Main
            // guard itself may serialize with the original owner, with no
            // typed phase refusal. Never claim a remote late refusal from it.
            if (mode != "late")
                Assert.True(actualDeferral, "The actual original phase wait was not reached: HTTP " + (int)response.StatusCode);
            if (replacement != null)
            {
                _directGachaOutput?.WriteLine("Replacement wait returned HTTP " + (int)response.StatusCode + "; host physical opens " + Volatile.Read(ref physicalOpens));
                Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
                Assert.Equal(0, Volatile.Read(ref physicalOpens)); // no G2 admission/recovery
                Assert.Equal(replacementSoul, await _fs.ReadFileBytesAsync("game_state/meta/soul_state.json"));
                Assert.Equal(replacement, _fs.ObserveExistingHelperGeneration());
            }
            else
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                if (route == "/api/session") Assert.Equal("ok", json.RootElement.GetProperty("status").GetString());
                Assert.False(File.Exists(_fs.ResolvePath("input/turn_request.json")));
                Assert.False(File.Exists(_fs.ResolvePath(LiveTurnPreparationService.PendingTurnSnapshotManifestPath)));
            }
        }
        finally
        {
            releaseStaged.TrySetResult();
            allowRetry.TrySetResult();
            cancellation.Cancel();
            if(pending!=null) try { using var _=await pending; }catch(OperationCanceledException){}
            await app.StopAsync();
        }
    }
}
