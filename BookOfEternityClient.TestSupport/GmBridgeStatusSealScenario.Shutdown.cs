using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services.GmRuntime;
using BookOfEternityGMBridge;
using Microsoft.Extensions.Logging.Abstractions;

namespace BookOfEternityClient.Tests;

internal static partial class GmBridgeStatusSealScenario
{
    private const string ScopedStatusPath = "game_state/control/gm_bridge_status.json";

    internal static async Task<int> RunScopedShutdownAsync(string mode, string package, string output)
    {
        var restart = mode is "terminal-main-status-stop-restart" or "terminal-main-status-stop-abandoned";
        var abandoned = mode == "terminal-main-status-stop-abandoned";
        var evidence = new Dictionary<string, object?> { ["Mode"] = mode };
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(36));
        var token = deadline.Token;
        var launch = NeutralTerminalLaunch.Create(package, output);
        var root = Directory.GetParent(launch.Scratch)!.FullName;
        var files = new FileSystemManager(root, NullLogger<FileSystemManager>.Instance);
        using var processCancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        var lockAcquired = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blockedWriteRetried = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        BridgeHost? host = null;
        FileStream? held = null;
        Task<int>? running = null;
        Task<JsonElement>? restarting = null;
        Task<JsonElement>? publicShutdown = null;
        string? originalRun = null;
        var rootPid = 0;
        var restartStatusAttempts = 0;
        GmSessionRunIdentity? monitoredOwner = null;
        var durableStops = new ConcurrentQueue<GmSessionRunDisposition>();
        var exit = 1;

        GmSessionRunRecord ReadRun() =>
            GmSessionRunRecordCodec.Decode(GmSessionRunPersistence.Read(root) ?? throw new IOException("Missing durable main record."));

        async Task RequireStillRunning(string endpointStatus, GmSessionRunIdentity identity, Process terminal)
        {
            var record = ReadRun();
            var current = (await ScopedRpcAsync(endpointStatus, new { command = "status" }, 2500, token)).GetProperty("status");
            // A restart can retain the previous epoch's stop proof in this host's
            // status. Only a stop proof for the observed current owner disqualifies it.
            var currentHasStop = current.TryGetProperty("terminalStop", out var proof) &&
                proof.ValueKind == JsonValueKind.Object &&
                proof.GetProperty("identity").GetProperty("runId").GetString() == identity.RunId;
            if (record.Identity != identity || record.Disposition != GmSessionRunDisposition.Running ||
                current.GetProperty("terminalRunId").GetString() != identity.RunId ||
                current.GetProperty("shellPid").ValueKind != JsonValueKind.Number ||
                current.GetProperty("shellPid").GetInt32() != terminal.Id ||
                currentHasStop || terminal.HasExited || running?.IsCompleted != false)
                throw new IOException("Original durable or native owner changed before the admitted stop.");
        }

        try
        {
            files.EnsureDirectoryStructure();
            host = new BridgeHost(launch.Scratch, "scoped-shutdown-" + Guid.NewGuid().ToString("N"));
            host.ConfigureNeutral(launch);
            host.ObserveMainHeldRoot = pid => Volatile.Write(ref rootPid, pid);
            host.ObserveMainMetadata = stage =>
            {
                var expected = Volatile.Read(ref monitoredOwner);
                if (stage != MainRunIoStage.Readback || expected is null) return;
                var observation = ReadRun();
                if (observation.Identity == expected &&
                    observation.Disposition is GmSessionRunDisposition.Stopping or GmSessionRunDisposition.Stopped)
                    durableStops.Enqueue(observation.Disposition);
            };
            if (restart)
            {
                host.BeforeStatusPublication = () =>
                {
                    var previous = Volatile.Read(ref originalRun);
                    if (previous is null || ReadRun().Identity.RunId == previous) return Task.CompletedTask;
                    if (Interlocked.Increment(ref restartStatusAttempts) == 1)
                    {
                        held = new FileStream(files.CanonicalWriteLockPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                        lockAcquired.TrySetResult();
                    }
                    else blockedWriteRetried.TrySetResult();
                    return Task.CompletedTask;
                };
            }
            running = host.RunAsync();
            string? status;
            while ((status = await files.ReadDiagnosticStatusAsync(ScopedStatusPath, token)) is null)
            {
                if (running.IsCompleted) throw new IOException("Bridge ended before first publication.");
                await Task.Delay(20, token);
            }
            var initialRun = ReadRun();
            var endpoint = BridgeTransportConnector.DecodeStatus(status);
            if (endpoint.Kind != "linux-fifo-v1" || initialRun.Disposition != GmSessionRunDisposition.Running ||
                ScopedTerminalRun(status) != initialRun.Identity.RunId)
                throw new IOException("Initial published status is not the original Running Linux FIFO owner.");

            GmSessionRunRecord target;
            if (restart)
            {
                using var previousTerminal = Process.GetProcessById(Volatile.Read(ref rootPid));
                Volatile.Write(ref originalRun, initialRun.Identity.RunId);
                restarting = ScopedRpcAsync(status, new { command = "restartshell" }, 30000, token);
                await lockAcquired.Task.WaitAsync(token);
                await blockedWriteRetried.Task.WaitAsync(token);
                target = ReadRun();
                var heldStatus = await files.ReadDiagnosticStatusAsync(ScopedStatusPath, token);
                if (target.Disposition != GmSessionRunDisposition.Running || target.Identity.RunId == initialRun.Identity.RunId ||
                    target.Identity.Epoch <= initialRun.Identity.Epoch || target.Identity.GenerationId != initialRun.Identity.GenerationId ||
                    target.Identity.HostInstanceId == initialRun.Identity.HostInstanceId ||
                    heldStatus is null || ScopedTerminalRun(heldStatus) != initialRun.Identity.RunId ||
                    BridgeTransportConnector.DecodeStatus(heldStatus) != endpoint || restarting.IsCompleted ||
                    !previousTerminal.HasExited)
                    throw new IOException("Restart did not reach a new owner with first publication blocked on the same FIFO.");
                status = heldStatus;
                evidence["BlockedRestartOnOriginalEndpoint"] = true;
                evidence["PreviousOwner"] = initialRun.Identity;
            }
            else
            {
                target = initialRun;
                // Seeing status on disk can precede disposal of the publishing
                // lease. The fixture must obtain its independent hold before
                // the actual stop clock starts; wait only on constructor sharing.
                while (held == null)
                {
                    token.ThrowIfCancellationRequested();
                    try { held = new FileStream(files.CanonicalWriteLockPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None); }
                    catch (IOException error) when (FileSystemManager.IsSupportedConstructorSharingFailure(error))
                    { await Task.Delay(FileSystemManager.TransientFileAccessRetryDelay, token); }
                }
            }

            var targetIdentity = target.Identity;
            Volatile.Write(ref monitoredOwner, targetIdentity);
            using var terminal = Process.GetProcessById(Volatile.Read(ref rootPid));
            evidence["Original"] = targetIdentity;
            evidence["OriginalRootPid"] = terminal.Id;
            await RequireStillRunning(status, targetIdentity, terminal);
            var afterSend = Stopwatch.StartNew();

            if (abandoned)
            {
                using var peerBudget = CancellationTokenSource.CreateLinkedTokenSource(token);
                var request = new { command = "shutdown", rootKey = targetIdentity.RootKey, expectedMainIdentity = targetIdentity };
                // Legacy one-reply request, not the progress-capable public path.
                // Transport write completes first; timeout is on the original
                // reply reader. Dispose the same peer before releasing the lock.
                await using (var stream = await BridgeTransportConnector.ConnectAsync(endpoint, token))
                {
                    await MainOperationReader.WriteAsync(stream, request, token, int.MaxValue);
                    peerBudget.CancelAfter(TimeSpan.FromSeconds(5));
                    afterSend.Restart();
                    try
                    {
                        var reply = await new MainOperationReader(stream).ReadAsync<JsonElement?>(peerBudget.Token, int.MaxValue);
                        throw new IOException("Legacy peer completed while original shutdown was blocked: " + reply);
                    }
                    catch (OperationCanceledException) when (peerBudget.IsCancellationRequested && !token.IsCancellationRequested)
                    {
                        evidence["LegacyPeerTimedOut"] = true;
                    }
                }
                evidence["LegacyPeerDisposedBeforeRelease"] = held is not null && !restarting!.IsCompleted;
            }
            else
            {
                publicShutdown = RunPublicBridgeCommandAsync("shutdown-bridge", launch.Scratch, output, processCancellation.Token);
            }

            var holdRemaining = TimeSpan.FromSeconds(12) - afterSend.Elapsed;
            if (holdRemaining > TimeSpan.Zero) await Task.Delay(holdRemaining, token);
            evidence["HoldSeconds"] = afterSend.Elapsed.TotalSeconds;
            evidence["OriginalPeerPendingBeforeRelease"] = publicShutdown?.IsCompleted == false;
            if (publicShutdown?.IsCompleted == true)
            {
                // Preserve the actual old reply on RED before checking the
                // independent physical observation (it may already have stopped).
                evidence["PrematurePublicReply"] = await publicShutdown;
            }
            await RequireStillRunning(status, targetIdentity, terminal);
            if (publicShutdown?.IsCompleted == true || restarting?.IsCompleted == true)
                throw new IOException("Original shutdown caller or first restart publication completed before lock release.");
            if (!durableStops.IsEmpty)
                throw new IOException("Original durable stop transition was observed before lock release.");
            evidence["NoNativeEffectBeforeRelease"] = true;
            held!.Dispose();
            held = null;

            if (restarting is not null)
            {
                var response = await restarting;
                if (!response.GetProperty("ok").GetBoolean() ||
                    response.GetProperty("status").GetProperty("terminalRunId").GetString() != targetIdentity.RunId)
                    throw new IOException("First publication did not settle its restarted owner.");
                evidence["OriginalRestartSettled"] = true;
            }

            if (abandoned)
            {
                // The restart released its lifecycle gate. The old deferred
                // shutdown would now retire this exact owner without a second RPC.
                await Task.Delay(TimeSpan.FromSeconds(2), token);
                await RequireStillRunning(status, targetIdentity, terminal);
                if (!durableStops.IsEmpty)
                    throw new IOException("Abandoned peer published stop metadata after release.");
                evidence["AbandonedPeerHadNoLateEffect"] = true;
                Volatile.Write(ref monitoredOwner, null);
                // The scenario's own finally performs distinct local disposal.
            }
            else
            {
                var reply = await publicShutdown!;
                evidence["PublicShutdown"] = reply;
                if (!reply.GetProperty("ok").GetBoolean() || reply.GetProperty("fallbackUsed").GetBoolean() ||
                    reply.GetProperty("status").GetString() != "original-scoped-stopped")
                    throw new IOException("Public launcher did not acknowledge the original scoped stop.");
                var wire = reply.GetProperty("bridgeResponse");
                var finalStatus = wire.GetProperty("status");
                var proof = finalStatus.GetProperty("terminalStop");
                var physicalIdentity = proof.GetProperty("identity");
                if (!wire.GetProperty("ok").GetBoolean() ||
                    finalStatus.GetProperty("terminalRunId").GetString() != targetIdentity.RunId ||
                    physicalIdentity.GetProperty("runId").GetString() != targetIdentity.RunId ||
                    physicalIdentity.GetProperty("rootPid").GetInt32() != terminal.Id ||
                    proof.GetProperty("state").GetString() != "stopped-within-scope" ||
                    !proof.GetProperty("cleanupComplete").GetBoolean() || proof.GetProperty("authorityRetained").GetBoolean())
                    throw new IOException("Public stop ACK lacks the exact original physical terminal/root proof.");
                await terminal.WaitForExitAsync(token);
                if (await running.WaitAsync(token) != 0) throw new IOException("Original shutdown left the bridge host unresolved.");
                var stopped = ReadRun();
                if (stopped.Identity != targetIdentity || stopped.Disposition != GmSessionRunDisposition.Stopped ||
                    stopped.StopEvidence?.Identity != targetIdentity || stopped.StopEvidence.Kind != GmSessionRunStopKind.OwnedScopeEmpty)
                    throw new IOException("Original durable stop did not settle the same owner.");
                var transitions = durableStops.ToArray();
                if (!transitions.SequenceEqual(new[] { GmSessionRunDisposition.Stopping, GmSessionRunDisposition.Stopped }))
                    throw new IOException("Expected exactly one ordered durable stop for the monitored original owner.");
                evidence["OwnerStopTransitions"] = transitions;
                evidence["Stopped"] = stopped;
                evidence["OnePublicScopedStop"] = true;
            }

            exit = 0;
        }
        catch (Exception failure)
        {
            evidence["Failure"] = failure.ToString();
            Console.Error.WriteLine(failure);
        }
        finally
        {
            try { held?.Dispose(); }
            catch (Exception failure) { evidence["HolderDisposeFailure"] = failure.ToString(); exit = 1; }
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(9));
            if (exit != 0) processCancellation.Cancel();
            if (publicShutdown is not null)
                try { await publicShutdown.WaitAsync(cleanup.Token); }
                catch (Exception failure) { evidence["PublicLauncherJoinFailure"] = failure.ToString(); exit = 1; }
            if (host is not null)
                try { await Task.Run(host.Dispose).WaitAsync(cleanup.Token); }
                catch (Exception failure) { evidence["DisposeFailure"] = failure.ToString(); exit = 1; }
            if (restarting is not null)
                try { await restarting.WaitAsync(cleanup.Token); }
                catch (Exception failure) { evidence["RestartJoinFailure"] = failure.ToString(); exit = 1; }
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

    private static string? ScopedTerminalRun(string status)
    {
        using var json = JsonDocument.Parse(status);
        return json.RootElement.GetProperty("terminalRunId").GetString();
    }

    private static async Task<JsonElement> ScopedRpcAsync(string status, object command, int timeout, CancellationToken token)
    {
        var response = await BridgeTransportConnector.RequestAsync(status, JsonSerializer.Serialize(command), timeout, token);
        using var json = JsonDocument.Parse(response);
        return json.RootElement.Clone();
    }

    private static async Task<JsonElement> RunPublicBridgeCommandAsync(string command, string session, string output, CancellationToken token)
    {
        var repo = TestRepoPaths.RepoRoot;
        var start = new ProcessStartInfo("pwsh")
        {
            UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true,
            RedirectStandardError = true, WorkingDirectory = repo
        };
        foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-File",
            Path.Combine(repo, "BookOfEternityClient/Launcher/bookofeternity.ps1"), command, "-SessionPath", session })
            start.ArgumentList.Add(argument);
        using var child = Process.Start(start) ?? throw new IOException($"Public bridge launcher {command} did not start.");
        var label = command == "shutdown-bridge" ? "public-shutdown" : "public-restart";
        child.StandardInput.Close();
        var stdout = child.StandardOutput.ReadToEndAsync();
        var stderr = child.StandardError.ReadToEndAsync();
        try { await child.WaitForExitAsync(token); }
        finally
        {
            if (!child.HasExited)
            {
                child.Kill(entireProcessTree: true);
                await child.WaitForExitAsync();
            }
            await File.WriteAllTextAsync(Path.Combine(output, label + ".stdout.log"), await stdout);
            await File.WriteAllTextAsync(Path.Combine(output, label + ".stderr.log"), await stderr);
        }
        if (child.ExitCode != 0) throw new IOException($"Public bridge launcher {command} exit {child.ExitCode}: {await stderr}");
        using var json = JsonDocument.Parse(await stdout);
        return json.RootElement.Clone();
    }
}
