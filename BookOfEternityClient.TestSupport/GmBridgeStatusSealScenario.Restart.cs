using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services;
using BookOfEternityClient.Services.GmRuntime;
using BookOfEternityGMBridge;
using Microsoft.Extensions.Logging.Abstractions;

namespace BookOfEternityClient.Tests;

internal static partial class GmBridgeStatusSealScenario
{
    internal static async Task<int> RunHeldFirstStatusRestartAsync(string mode, string package, string output)
    {
        var loadMode = mode == "terminal-main-status-restart-load";
        var launch = NeutralTerminalLaunch.Create(package, output);
        var root = Directory.GetParent(launch.Scratch)!.FullName;
        var files = new FileSystemManager(root, NullLogger<FileSystemManager>.Instance);
        var evidence = new Dictionary<string, object?> { ["Mode"] = mode };
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(41));
        var token = deadline.Token;
        using var launcherCancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        var lockAcquired = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blockedWriteRetried = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var receipts = new ConcurrentQueue<(Stream Stream, GmLoadMainState State)>();
        GmLoadSessionOperation? load = null;
        Task<GmLoadMainState>? finishing = null;
        Task<JsonElement>? publicRestart = null;
        Task<int>? running = null;
        BridgeHost? host = null;
        FileStream? held = null;
        string? originalRun = null;
        int attempts = 0, rootPid = 0, nativeStarts = 0;
        var exit = 1;
        const string archivedSoul = "Сохранённая душа";
        const string soulPath = "game_state/meta/soul_state.json";

        GmSessionRunRecord ReadRun() =>
            GmSessionRunRecordCodec.Decode(GmSessionRunPersistence.Read(root) ?? throw new IOException("Missing durable main record."));

        async Task<string> ReadCurrentPublication(string? runId = null)
        {
            while (true)
            {
                token.ThrowIfCancellationRequested();
                if (running?.IsCompleted != false) throw new IOException("Bridge ended before required status publication.");
                var diskStatus = await files.ReadDiagnosticStatusAsync(ScopedStatusPath, token);
                if (diskStatus is not null && (runId is null || ScopedTerminalRun(diskStatus) == runId)) return diskStatus;
                await Task.Delay(20, token);
            }
        }

        try
        {
            SaveLoadService? saves = null;
            StateManager? runtime = null;
            string? source = null;
            byte[]? sourceDigest = null;
            if (loadMode)
            {
                runtime = PortableSaveFixture.Seed(files);
                saves = new SaveLoadService(files, runtime, NullLogger<SaveLoadService>.Instance);
                await files.WriteFileAtomicAsync(soulPath, JsonSerializer.Serialize(new
                {
                    soulName = archivedSoul, currentRealm = "Mortal World", currentIncarnation = 1
                }));
                if (!await saves.SaveGameAsync("held-status-source", "owned current Load restart fixture"))
                    throw new IOException("Current save producer refused the selected archive.");
                source = Directory.GetFiles(files.ResolvePath("saves/manual_saves"), "*.zip").Single();
                sourceDigest = SHA256.HashData(await File.ReadAllBytesAsync(source, token));
                await files.WriteFileAtomicAsync(soulPath, """{"soulName":"Исходная душа","currentRealm":"Mortal World","currentIncarnation":1}""");
                // Measure the post-Load refresh against an actually observed different state.
                await runtime.RefreshGameStateAsync();
                if (runtime.CurrentState.SoulName != "Исходная душа")
                    throw new IOException("Original live state was not distinct from the selected archive.");
            }
            else files.EnsureDirectoryStructure();

            host = new BridgeHost(launch.Scratch, "held-restart-" + Guid.NewGuid().ToString("N"));
            host.ConfigureNeutral(launch);
            host.ObserveMainHeldRoot = pid =>
            {
                Volatile.Write(ref rootPid, pid);
                Interlocked.Increment(ref nativeStarts);
            };
            host.BeforeStatusPublication = () =>
            {
                var prior = Volatile.Read(ref originalRun);
                if (prior is null || ReadRun().Identity.RunId == prior) return Task.CompletedTask;
                if (Interlocked.Increment(ref attempts) == 1)
                {
                    held = new FileStream(files.CanonicalWriteLockPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                    lockAcquired.TrySetResult();
                }
                else blockedWriteRetried.TrySetResult();
                return Task.CompletedTask;
            };
            if (loadMode) host.BeforeLoadReceipt = (stream, state) => receipts.Enqueue((stream, state));
            running = host.RunAsync();
            var initialStatus = await ReadCurrentPublication();
            var endpoint = BridgeTransportConnector.DecodeStatus(initialStatus);
            var priorOwner = ReadRun().Identity;
            if (endpoint.Kind != "linux-fifo-v1" || ScopedTerminalRun(initialStatus) != priorOwner.RunId ||
                ReadRun().Disposition != GmSessionRunDisposition.Running || nativeStarts != 1)
                throw new IOException("Initial status lacks its current original Running Linux FIFO owner.");

            using var priorRoot = Process.GetProcessById(Volatile.Read(ref rootPid));
            evidence["PreviousOwner"] = priorOwner;
            var expectedGeneration = priorOwner.GenerationId;
            if (loadMode)
            {
                load = GmLoadSessionOperation.Reserve(files, Guid.NewGuid().ToString("N"), source!, priorOwner.GenerationId);
                await load.StopAsync(token);
                var stopped = ReadRun();
                if (!load.HadSession || load.State != GmLoadMainState.Stopped || stopped.Identity != priorOwner ||
                    stopped.Disposition != GmSessionRunDisposition.Stopped || stopped.StopEvidence?.Identity != priorOwner ||
                    stopped.StopEvidence.Kind != GmSessionRunStopKind.OwnedScopeEmpty || !priorRoot.HasExited ||
                    !receipts.TryPeek(out var stopReceipt) || stopReceipt.State != GmLoadMainState.Stopped)
                    throw new IOException("Typed Load lacks an original matching native and durable stop receipt.");
                evidence["OriginalLoadStopReceipt"] = true;
                using (var admission = files.BeginMainAdmission())
                {
                    await admission.AcquireAsync(quiescentOnly: true);
                    await load.ValidateLoadGenerationAsync();
                    var replacement = await saves!.LoadGameWithOutcomeAsync(source!, token);
                    if (replacement.Disposition != LoadReplacementDisposition.Committed || replacement.NeedsFollowUp ||
                        replacement.ContinuationBlocked || string.IsNullOrWhiteSpace(replacement.EstablishedGeneration) ||
                        replacement.EstablishedGeneration == priorOwner.GenerationId || replacement.SelectedSourcePath != source)
                        throw new IOException("Actual selected save did not commit a fresh generation.", replacement.Failure);
                    expectedGeneration = replacement.EstablishedGeneration;
                    await runtime!.RefreshGameStateAsync();
                    var installed = FileSystemManager.ParseSessionGenerationText(await File.ReadAllTextAsync(files.SessionGenerationPath, token));
                    var loadedArchiveDigest = SHA256.HashData(await File.ReadAllBytesAsync(source!, token));
                    if (runtime.CurrentState.SoulName != archivedSoul || installed != expectedGeneration ||
                        !sourceDigest!.AsSpan().SequenceEqual(loadedArchiveDigest))
                        throw new IOException("Refreshed state, installed generation, or original archive did not retain the committed result.");
                }
                evidence["ActualLoadCommittedAndRefreshed"] = true;
                evidence["InstalledGeneration"] = expectedGeneration;
                Volatile.Write(ref originalRun, priorOwner.RunId);
                finishing = load.FinishAsync(committed: true, refreshConfirmed: true, generation: expectedGeneration);
            }
            else
            {
                Volatile.Write(ref originalRun, priorOwner.RunId);
                publicRestart = RunPublicBridgeCommandAsync("restart-shell", launch.Scratch, output, launcherCancellation.Token);
            }

            await lockAcquired.Task.WaitAsync(token);
            var heldSince = Stopwatch.StartNew();
            await blockedWriteRetried.Task.WaitAsync(token);
            var fresh = ReadRun();
            using var freshRoot = Process.GetProcessById(Volatile.Read(ref rootPid));
            if (fresh.Disposition != GmSessionRunDisposition.Running || fresh.Identity.RunId == priorOwner.RunId ||
                fresh.Identity.Epoch != priorOwner.Epoch + 1 || fresh.Identity.GenerationId != expectedGeneration ||
                fresh.Identity.HostInstanceId == priorOwner.HostInstanceId || nativeStarts != 2 ||
                !priorRoot.HasExited || freshRoot.HasExited)
                throw new IOException("Expected exactly one new native owner and epoch before first publication.");
            evidence["FreshOwnerBeforePublication"] = fresh.Identity;

            var remaining = TimeSpan.FromSeconds(loadMode ? 17 : 7) - heldSince.Elapsed;
            if (remaining > TimeSpan.Zero) await Task.Delay(remaining, token);
            evidence["HoldSeconds"] = heldSince.Elapsed.TotalSeconds;
            if (finishing?.IsCompleted == true || publicRestart?.IsCompleted == true)
                throw new IOException("Original restart caller completed while the actual first status was blocked.",
                    finishing?.Exception?.GetBaseException() ?? publicRestart?.Exception?.GetBaseException());
            var blockedStatus = await files.ReadDiagnosticStatusAsync(ScopedStatusPath, token);
            if (blockedStatus is not null && (ScopedTerminalRun(blockedStatus) == fresh.Identity.RunId ||
                BridgeTransportConnector.DecodeStatus(blockedStatus) != endpoint))
                throw new IOException("New status was published or transport was replaced under the lock.");
            if (ReadRun() != fresh || freshRoot.HasExited || nativeStarts != 2)
                throw new IOException("Fresh owner changed while its first status remained pending.");
            evidence["HeldOriginalCallerAndUnpublishedStatus"] = true;
            held!.Dispose();
            held = null;

            if (loadMode)
            {
                if (await finishing!.WaitAsync(token) != GmLoadMainState.Running || load!.State != GmLoadMainState.Running)
                    throw new IOException("Original retained FinishAsync did not acknowledge the running replacement.");
                var samePeer = receipts.ToArray();
                if (samePeer.Length != 2 || samePeer[0].State != GmLoadMainState.Stopped ||
                    samePeer[1].State != GmLoadMainState.Running || !ReferenceEquals(samePeer[0].Stream, samePeer[1].Stream))
                    throw new IOException("Stop and finish did not acknowledge exactly one retained typed Load peer.");
                evidence["ExactSamePeerLoadReceipts"] = true;
                var retainedArchiveDigest = SHA256.HashData(await File.ReadAllBytesAsync(source!, token));
                if (!sourceDigest!.AsSpan().SequenceEqual(retainedArchiveDigest))
                    throw new IOException("Finishing the original Load changed its selected archive.");
                evidence["SelectedArchiveUnchanged"] = true;
            }
            else
            {
                var reply = await publicRestart!.WaitAsync(token);
                if (!reply.GetProperty("ok").GetBoolean() ||
                    reply.GetProperty("status").GetProperty("terminalRunId").GetString() != fresh.Identity.RunId)
                    throw new IOException("Public original restart did not acknowledge the observed fresh owner.");
                evidence["ExactPublicRestartReply"] = true;
            }

            var published = await ReadCurrentPublication(fresh.Identity.RunId);
            if (BridgeTransportConnector.DecodeStatus(published) != endpoint || ReadRun() != fresh ||
                freshRoot.HasExited || nativeStarts != 2)
                throw new IOException("Restart confirmation changed current owner or same-host endpoint.");
            var shutdown = await RunPublicBridgeCommandAsync("shutdown-bridge", launch.Scratch, output, launcherCancellation.Token);
            if (!shutdown.GetProperty("ok").GetBoolean() || shutdown.GetProperty("fallbackUsed").GetBoolean() ||
                shutdown.GetProperty("status").GetString() != "original-scoped-stopped")
                throw new IOException("Public shutdown did not confirm the fresh original.");
            var proof = shutdown.GetProperty("bridgeResponse").GetProperty("status").GetProperty("terminalStop");
            if (proof.GetProperty("identity").GetProperty("runId").GetString() != fresh.Identity.RunId ||
                proof.GetProperty("identity").GetProperty("rootPid").GetInt32() != freshRoot.Id ||
                proof.GetProperty("state").GetString() != "stopped-within-scope" ||
                !proof.GetProperty("cleanupComplete").GetBoolean() || proof.GetProperty("authorityRetained").GetBoolean())
                throw new IOException("Fresh shutdown lost exact native terminal scope proof.");
            await freshRoot.WaitForExitAsync(token);
            var finalExit = await running.WaitAsync(token);
            var final = ReadRun();
            if (finalExit != 0 || final.Identity != fresh.Identity || final.Disposition != GmSessionRunDisposition.Stopped ||
                final.StopEvidence?.Identity != fresh.Identity || final.StopEvidence.Kind != GmSessionRunStopKind.OwnedScopeEmpty ||
                nativeStarts != 2)
                throw new IOException("Original fresh terminal did not durably settle without replay.");
            evidence["ExactFreshOwnerStopped"] = final;
            evidence["NativeStarts"] = nativeStarts;
            exit = 0;
        }
        catch (Exception failure)
        {
            evidence["Failure"] = failure.ToString();
            Console.Error.WriteLine(failure);
        }
        finally
        {
            held?.Dispose();
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(7));
            if (exit != 0) launcherCancellation.Cancel();
            if (publicRestart is not null)
                try { await publicRestart.WaitAsync(cleanup.Token); }
                catch (Exception failure) { evidence["PublicRestartJoinFailure"] = failure.ToString(); exit = 1; }
            if (load is not null)
                try { await load.DisposeAsync(); }
                catch (Exception failure) { evidence["LoadDisposeFailure"] = failure.ToString(); exit = 1; }
            if (finishing is not null)
                try { await finishing.WaitAsync(cleanup.Token); }
                catch (Exception failure) { evidence["LoadFinishJoinFailure"] = failure.ToString(); exit = 1; }
            if (host is not null)
                try { await Task.Run(host.Dispose).WaitAsync(cleanup.Token); }
                catch (Exception failure) { evidence["DisposeFailure"] = failure.ToString(); exit = 1; }
            if (running is not null)
                try
                {
                    var hostExit = await running.WaitAsync(cleanup.Token);
                    evidence["HostExit"] = hostExit;
                    if (hostExit != 0) exit = 1;
                }
                catch (Exception failure) { evidence["HostJoinFailure"] = failure.ToString(); exit = 1; }
            evidence["Success"] = exit == 0;
            await File.WriteAllTextAsync(Path.Combine(output, "scenario.json"), JsonSerializer.Serialize(evidence));
        }
        return exit;
    }
}
