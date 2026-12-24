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
    internal static async Task<int> RunHeldRestartAsync(string mode, string package, string output)
    {
        var holdLifecycle = mode == "terminal-main-status-restart-load-lifecycle";
        var holdPrepared = mode == "terminal-main-status-restart-load-prepared";
        var holdReadback = mode == "terminal-main-status-restart-load-readback";
        var holdPredecessor = mode == "terminal-main-status-restart-load-predecessor";
        var beforePrepared = holdLifecycle || holdPredecessor;
        var holdMainRecord = holdReadback || holdPredecessor;
        var scopedLoadCut = beforePrepared || holdPrepared || holdReadback;
        var loadMode = mode != "terminal-main-status-restart-public";
        var launch = NeutralTerminalLaunch.Create(package, output);
        var root = Directory.GetParent(launch.Scratch)!.FullName;
        var files = new FileSystemManager(root, NullLogger<FileSystemManager>.Instance);
        var evidence = new Dictionary<string, object?> { ["Mode"] = mode };
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(41));
        var token = deadline.Token;
        using var launcherCancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        var lockAcquired = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blockedWriteRetried = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finishReceiptReached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var receipts = new ConcurrentQueue<(Stream Stream, GmLoadMainState State)>();
        var durableRestartOrder = new ConcurrentQueue<GmSessionRunRecord>();
        GmLoadSessionOperation? load = null;
        Task<GmLoadMainState>? finishing = null;
        Task<JsonElement>? publicRestart = null;
        Task<int>? running = null;
        BridgeHost? host = null;
        FileStream? held = null;
        GmSessionRunRecord? mainRecordBeforeHold = null;
        string? originalRun = null;
        int attempts = 0, rootPid = 0, nativeStarts = 0;
        int establishedAttemptsDuringReadback = 0, readbackReleased = 0;
        var exit = 1;
        const string archivedSoul = "Сохранённая душа";
        const string soulPath = "game_state/meta/soul_state.json";
        var mainRecordPath = Path.Combine(root, ".boe_runtime", "gm-runs", "main.json");

        GmSessionRunRecord ReadRun() =>
            GmSessionRunRecordCodec.Decode(GmSessionRunPersistence.Read(root) ?? throw new IOException("Missing durable main record."));

        void RequirePhysicalMainReadRefusal()
        {
            try { _ = ReadRun(); }
            catch (IOException failure) when (FileSystemManager.IsSupportedConstructorSharingFailure(failure)) { return; }
            throw new IOException("Fixture did not physically deny a fresh read of the exact Main record.");
        }

        async Task<string> ReadCurrentPublication(string? runId = null, string? differentFrom = null)
        {
            while (true)
            {
                token.ThrowIfCancellationRequested();
                if (running?.IsCompleted != false) throw new IOException("Bridge ended before required status publication.");
                var diskStatus = await files.ReadDiagnosticStatusAsync(ScopedStatusPath, token);
                if (diskStatus is not null && diskStatus != differentFrom &&
                    (runId is null || ScopedTerminalRun(diskStatus) == runId)) return diskStatus;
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
            void AcquirePhysicalHold(string path)
            {
                if (held is not null || lockAcquired.Task.IsCompleted)
                    throw new IOException("The hold hook was entered a second time.");
                held = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                lockAcquired.SetResult();
            }

            host.ObserveMainHeldRoot = pid =>
            {
                Volatile.Write(ref rootPid, pid);
                if (Interlocked.Increment(ref nativeStarts) == 2 && holdPrepared)
                {
                    if (ReadRun().Disposition != GmSessionRunDisposition.Prepared)
                        throw new IOException("Held native root did not follow a durable Prepared record.");
                    // Not a scheduling latch: the hook returns and the owner
                    // attempts its actual canonical metadata lock.
                    AcquirePhysicalHold(files.CanonicalWriteLockPath);
                }
            };
            if (beforePrepared)
                host.BeforeLoadRestart = () =>
                {
                    if (holdPredecessor)
                    {
                        mainRecordBeforeHold = ReadRun();
                        if (mainRecordBeforeHold.Disposition != GmSessionRunDisposition.Stopped)
                            throw new IOException("Predecessor hold did not follow the original durable Stopped receipt.");
                    }
                    // Return immediately. Only the actual constructor/read
                    // gate is held, not this fixture callback or the IPC.
                    AcquirePhysicalHold(holdPredecessor ? mainRecordPath : files.SessionLifecycleLockPath);
                    return Task.CompletedTask;
                };
            if (holdReadback)
            {
                host.BeforeLoadRestartReply = () =>
                {
                    mainRecordBeforeHold = ReadRun();
                    if (mainRecordBeforeHold.Disposition != GmSessionRunDisposition.Running)
                        throw new IOException("Main readback hold preceded the authenticated Running record.");
                    AcquirePhysicalHold(mainRecordPath);
                    // Queue one real explicit status refresh while held. A
                    // periodic coalescing boundary must not decide whether
                    // this fixture actually exercises the original publisher.
                    typeof(BridgeHost).GetMethod("WriteStatusFile",System.Reflection.BindingFlags.Instance|
                        System.Reflection.BindingFlags.NonPublic)!.Invoke(host,null);
                    return Task.CompletedTask;
                };
                host.BeforeStatusPublication = () =>
                {
                    if (lockAcquired.Task.IsCompletedSuccessfully && Volatile.Read(ref readbackReleased) == 0)
                        Interlocked.Increment(ref establishedAttemptsDuringReadback);
                    return Task.CompletedTask;
                };
            }
            if (scopedLoadCut)
                host.ObserveMainMetadata = stage =>
                {
                    var prior = Volatile.Read(ref originalRun);
                    if (stage != MainRunIoStage.Readback || prior is null) return;
                    var observed = ReadRun();
                    if (observed.Identity.RunId != prior) durableRestartOrder.Enqueue(observed);
                };
            else
                host.BeforeStatusPublication = () =>
                {
                    var prior = Volatile.Read(ref originalRun);
                    if (prior is null || ReadRun().Identity.RunId == prior) return Task.CompletedTask;
                    if (Interlocked.Increment(ref attempts) == 1) AcquirePhysicalHold(files.CanonicalWriteLockPath);
                    else blockedWriteRetried.TrySetResult();
                    return Task.CompletedTask;
                };
            if (loadMode) host.BeforeLoadReceipt = (stream, state) =>
            {
                receipts.Enqueue((stream, state));
                if (state == GmLoadMainState.Running) finishReceiptReached.TrySetResult();
            };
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
            if (!scopedLoadCut) await blockedWriteRetried.Task.WaitAsync(token);
            if (holdReadback) await finishReceiptReached.Task.WaitAsync(token);

            var observedAtHold = holdMainRecord ? mainRecordBeforeHold! : ReadRun();
            var startsAtHold = Volatile.Read(ref nativeStarts);
            var heldFreshPid = Volatile.Read(ref rootPid);
            using var physicallyObservedRoot = beforePrepared ? null : Process.GetProcessById(heldFreshPid);
            if (!priorRoot.HasExited)
                throw new IOException("Previous native owner still lives at the restart hold.");
            if (beforePrepared)
            {
                if (observedAtHold.Identity != priorOwner || observedAtHold.Disposition != GmSessionRunDisposition.Stopped ||
                    startsAtHold != 1 || !durableRestartOrder.IsEmpty)
                    throw new IOException("Pre-Prepared hold did not precede fresh durable and native construction.");
            }
            else
            {
                var expectedDisposition = holdPrepared ? GmSessionRunDisposition.Prepared : GmSessionRunDisposition.Running;
                if (observedAtHold.Disposition != expectedDisposition || observedAtHold.Identity.RunId == priorOwner.RunId ||
                    observedAtHold.Identity.Epoch != priorOwner.Epoch + 1 || observedAtHold.Identity.GenerationId != expectedGeneration ||
                    observedAtHold.Identity.HostInstanceId == priorOwner.HostInstanceId || startsAtHold != 2 ||
                    physicallyObservedRoot!.HasExited)
                    throw new IOException("The new native owner is not at the intended prepublication restart cut.");
                if (holdPrepared && !durableRestartOrder.ToArray().SequenceEqual(new[] { observedAtHold }))
                    throw new IOException("The held native root lacks exactly one prior authenticated Prepared transition.");
            }
            evidence["RecordAtHold"] = observedAtHold;
            evidence["NativeStartsAtHold"] = startsAtHold;
            if (holdMainRecord)
            {
                RequirePhysicalMainReadRefusal();
                evidence["ExactMainReadPhysicallyContended"] = true;
            }

            var remaining = TimeSpan.FromSeconds(holdReadback ? 6 : loadMode ? 17 : 7) - heldSince.Elapsed;
            if (remaining > TimeSpan.Zero) await Task.Delay(remaining, token);
            evidence["HoldSeconds"] = heldSince.Elapsed.TotalSeconds;
            evidence["SettledWhileHeld"] = finishing?.IsCompleted == true || publicRestart?.IsCompleted == true;
            GmSessionRunRecord? beforeRelease = null;
            if (holdMainRecord)
            {
                RequirePhysicalMainReadRefusal();
                if (holdReadback) evidence["EstablishedStatusAttemptsWhileMainHeld"] = Volatile.Read(ref establishedAttemptsDuringReadback);
            }
            else
            {
                beforeRelease = ReadRun();
                evidence["RecordBeforeRelease"] = beforeRelease;
            }
            evidence["NativeStartsBeforeRelease"] = Volatile.Read(ref nativeStarts);
            if (finishing?.IsCompleted == true || publicRestart?.IsCompleted == true)
                throw new IOException("Original restart caller completed while its physical lock remained held.",
                    finishing?.Exception?.GetBaseException() ?? publicRestart?.Exception?.GetBaseException());
            var blockedStatus = await files.ReadDiagnosticStatusAsync(ScopedStatusPath, token);
            if (holdReadback)
            {
                if (blockedStatus is null || ScopedTerminalRun(blockedStatus) != observedAtHold.Identity.RunId ||
                    BridgeTransportConnector.DecodeStatus(blockedStatus) != endpoint || receipts.Count != 2)
                    throw new IOException("Physical readback hold did not retain the one published fresh owner and original receipt.");
                var inFlight=(bool)typeof(BridgeHost).GetField("_statusPublicationInFlight",
                    System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.GetValue(host)!;
                var attemptsHeld=Volatile.Read(ref establishedAttemptsDuringReadback);
                evidence["OriginalStatusInFlightWhileHeld"]=inFlight;
                if(attemptsHeld<1&&!inFlight)
                    throw new IOException("The explicit original status refresh neither attempted nor retained its in-flight observation.");
                if(attemptsHeld>5)
                    throw new IOException("Established status publisher repeatedly opened the occupied resource despite the shared backoff.");
                evidence["HeldSamePublishedOwnerAndOriginalReceipt"] = true;
            }
            else if (blockedStatus is not null && ((!beforePrepared && ScopedTerminalRun(blockedStatus) == observedAtHold.Identity.RunId) ||
                BridgeTransportConnector.DecodeStatus(blockedStatus) != endpoint))
                throw new IOException("New status was published or transport was replaced under the lock.");
            if ((!holdMainRecord && beforeRelease != observedAtHold) || physicallyObservedRoot?.HasExited == true || nativeStarts != startsAtHold ||
                (beforePrepared && !durableRestartOrder.IsEmpty) ||
                (holdPrepared && !durableRestartOrder.ToArray().SequenceEqual(new[] { observedAtHold })))
                throw new IOException("Fresh lifecycle or native owner advanced while its exact acquisition remained held.");
            if (!holdReadback) evidence["HeldOriginalCallerAndUnpublishedStatus"] = true;
            Volatile.Write(ref readbackReleased, 1);
            held!.Dispose();
            held = null;

            if (loadMode && (await finishing!.WaitAsync(token) != GmLoadMainState.Running || load!.State != GmLoadMainState.Running))
                throw new IOException("Original retained FinishAsync did not acknowledge the running replacement.");
            var fresh = ReadRun();
            using var freshRoot = Process.GetProcessById(Volatile.Read(ref rootPid));
            if (fresh.Disposition != GmSessionRunDisposition.Running || fresh.Identity.RunId == priorOwner.RunId ||
                fresh.Identity.Epoch != priorOwner.Epoch + 1 || fresh.Identity.GenerationId != expectedGeneration ||
                fresh.Identity.HostInstanceId == priorOwner.HostInstanceId || nativeStarts != 2 || freshRoot.HasExited ||
                (!beforePrepared && (fresh.Identity != observedAtHold.Identity || freshRoot.Id != heldFreshPid)))
                throw new IOException("Restart did not confirm exactly one newly installed native owner after release.");
            evidence["FreshOwner"] = fresh.Identity;

            if (loadMode)
            {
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

            // For the settled-status case, a stale first image is not resumed publication.
            var published = await ReadCurrentPublication(fresh.Identity.RunId, holdReadback ? blockedStatus : null);
            if (holdReadback) evidence["EstablishedStatusPublishedAgainAfterRelease"] = true;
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
            if (scopedLoadCut)
            {
                var transitions = durableRestartOrder.ToArray();
                var expected = new[] { GmSessionRunDisposition.Prepared, GmSessionRunDisposition.Running,
                    GmSessionRunDisposition.Stopping, GmSessionRunDisposition.Stopped };
                if (transitions.Any(record => record.Identity != fresh.Identity) ||
                    !transitions.Select(record => record.Disposition).SequenceEqual(expected))
                    throw new IOException("Fresh retained Load did not publish the exact ordered four transitions once.");
                evidence["ExactFreshDurableTransitionOrder"] = transitions.Select(record => record.Disposition.ToString()).ToArray();
            }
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
            Volatile.Write(ref readbackReleased, 1);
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
