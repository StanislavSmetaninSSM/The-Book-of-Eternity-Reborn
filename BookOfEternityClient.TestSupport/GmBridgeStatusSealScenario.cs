using System.Security.Cryptography;
using System.Diagnostics;
using System.Text.Json;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services.GmRuntime;
using BookOfEternityClient.Services.GmWorkers;
using BookOfEternityGMBridge;
using Microsoft.Extensions.Logging.Abstractions;

namespace BookOfEternityClient.Tests;

internal static partial class GmBridgeStatusSealScenario
{
    internal static async Task<int> RunAsync(string mode, string package, string output)
    {
        var cancelling = mode == "terminal-main-status-initial-cancelled";
        var coldPrepared = mode == "terminal-main-status-initial-prepared";
        var runningCas = mode == "terminal-main-running-cas-contention";
        var nativeHeld = coldPrepared || runningCas;
        var beforePreparedCas = mode == "terminal-main-prepared-cas-contention";
        var initial = mode == "terminal-main-status-initial-contention" || cancelling || nativeHeld || beforePreparedCas;
        var evidence = new Dictionary<string, object?> { ["Mode"] = mode };
        var priorNonce = Environment.GetEnvironmentVariable(GmSessionRunCoordinator.StopDiagnosticNonceVariable);
        var nonce = Guid.NewGuid().ToString("N");
        Environment.SetEnvironmentVariable(GmSessionRunCoordinator.StopDiagnosticNonceVariable, nonce);
        evidence["Nonce"] = nonce;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var proceed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var busyReobserved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = 0;
        var nativeStarts = 0;
        var preparedPid = 0;
        BridgeHost? host = null; Task<int>? running = null; FileStream? held = null; Task? disposing = null;
        var exit = 1;
        try
        {
            var launch = NeutralTerminalLaunch.Create(package, output);
            var root = Directory.GetParent(launch.Scratch)!.FullName;
            var files = new FileSystemManager(root, NullLogger<FileSystemManager>.Instance);
            files.EnsureDirectoryStructure();
            var statusPath = files.ResolvePath("game_state/control/gm_bridge_status.json");
            GmSessionRunRecord? priorStopped=null;byte[]? priorBytes=null;
            var mainPath=Path.Combine(root,".boe_runtime/gm-runs/main.json");
            if(beforePreparedCas)
            {
                string generation;
                await using(var lease=await files.AcquireCanonicalWriteLeaseAsync())
                    generation=files.GetOrCreateSessionGeneration(lease);
                var identity=new GmSessionRunIdentity(files.BasePath,Guid.NewGuid().ToString("N"),generation,1,
                    GmSessionRunBackend.LinuxSupervisor,Guid.NewGuid().ToString("N"),"fixture-boot");
                priorStopped=new(1,identity,GmSessionRunDisposition.Stopped,
                    new(identity,GmSessionRunStopKind.OwnedScopeEmpty,identity.BootId));
                priorBytes=GmSessionRunRecordCodec.Encode(priorStopped);
                Directory.CreateDirectory(Path.GetDirectoryName(mainPath)!);File.WriteAllBytes(mainPath,priorBytes);
            }
            var armed = initial ? 1 : 0;
            host = new BridgeHost(launch.Scratch, "status-seal-" + Guid.NewGuid().ToString("N"));
            host.ConfigureNeutral(launch);
            if(beforePreparedCas)
            {
                host.ObserveMainMetadata=stage=>
                {
                    if(stage!=MainRunIoStage.BeforePreparedCas || Interlocked.Exchange(ref armed,0)==0)return;
                    held=new FileStream(mainPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
                    try
                    {
                        using var probe=new FileStream(mainPath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
                        throw new InvalidOperationException("Exact initial CAS constructor did not contend.");
                    }
                    catch(IOException error)when(FileSystemManager.IsSupportedConstructorSharingFailure(error)){ }
                    entered.TrySetResult();
                };
                host.ObserveMainHeldRoot=pid=>
                {
                    if(Interlocked.Increment(ref nativeStarts)!=1)throw new IOException("CAS wait created a second native process.");
                    preparedPid=pid;
                };
            }
            else if(nativeHeld)
            {
                host.ObserveMainHeldRoot=pid=>
                {
                    if(Interlocked.Increment(ref nativeStarts)!=1)throw new IOException("Cold start created a second native process.");
                    preparedPid=pid;
                    var holdPath=runningCas?mainPath:files.CanonicalWriteLockPath;
                    held=new FileStream(holdPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
                    if(runningCas)
                    {
                        try
                        {
                            using var probe=new FileStream(mainPath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
                            throw new InvalidOperationException("Exact Running CAS constructor did not contend.");
                        }
                        catch(IOException error)when(FileSystemManager.IsSupportedConstructorSharingFailure(error)){ }
                    }
                    entered.TrySetResult();
                };
            }
            else host.BeforeStatusPublication = async () =>
            {
                if (initial && Interlocked.Increment(ref attempts) == 2) busyReobserved.TrySetResult();
                if (Interlocked.Exchange(ref armed, 0) == 0) return;
                held = new FileStream(files.CanonicalWriteLockPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                entered.TrySetResult();
                await proceed.Task.WaitAsync(deadline.Token);
            };
            running = host.RunAsync();
            string? status = null; byte[]? before = null;
            GmSessionRunRecord? original = null;
            if (!initial)
            {
                while (status == null)
                {
                    deadline.Token.ThrowIfCancellationRequested();
                    if (running.IsCompleted) throw new IOException("Host ended before original publication.");
                    var raw = await files.ReadDiagnosticStatusAsync("game_state/control/gm_bridge_status.json");
                    if (raw != null)
                    {
                        using var json = JsonDocument.Parse(raw);
                        if (json.RootElement.TryGetProperty("terminalRunId", out var id) && !string.IsNullOrEmpty(id.GetString())) status = raw;
                    }
                    if (status == null) await Task.Delay(10, deadline.Token);
                }
                if (BridgeTransportConnector.DecodeStatus(status).Kind != "linux-fifo-v1") throw new IOException("Requires genuine FIFO transport.");
                original = GmSessionRunRecordCodec.Decode(GmSessionRunPersistence.Read(root)!);
                evidence["Original"] = original.Identity;
                Volatile.Write(ref armed, 1);
                var reply = await BridgeTransportConnector.RequestAsync(status, "{\"command\":\"setready\",\"ready\":false}", 12000, deadline.Token);
                using var ack = JsonDocument.Parse(reply);
                if (!ack.RootElement.GetProperty("ok").GetBoolean()) throw new IOException("Original status update refused.");
            }
            await entered.Task.WaitAsync(deadline.Token);
            if(beforePreparedCas)
            {
                // Do not use an ordinary metadata reader while the original file
                // is deliberately exclusive: the holder verifies its own bytes.
                var available=false;
                while(!available)
                {
                    deadline.Token.ThrowIfCancellationRequested();
                    if(running.IsCompleted)throw new IOException("Host refused before initial CAS retry.");
                    try
                    {
                        using var lifecycle=new FileStream(files.SessionLifecycleLockPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
                        using var canonical=new FileStream(files.CanonicalWriteLockPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
                        available=true;
                    }
                    catch(IOException error)when(FileSystemManager.IsSupportedConstructorSharingFailure(error))
                    {await Task.Delay(10,deadline.Token);}
                }
                evidence["PhysicalScopesReleasedWhileWaiting"]=true;
                await Task.Delay(500,deadline.Token);
                held!.Position=0;
                var unchanged=new byte[priorBytes!.Length];held.ReadExactly(unchanged);
                if(!unchanged.AsSpan().SequenceEqual(priorBytes) || held.ReadByte()!=-1 ||
                    Directory.EnumerateFileSystemEntries(Path.GetDirectoryName(mainPath)!).Count()!=1 ||
                    File.Exists(statusPath) || Volatile.Read(ref nativeStarts)!=0 || running.IsCompleted)
                    throw new IOException("CAS wait advanced original Stopped before release.");
                evidence["PriorStoppedRetainedBeforeRelease"]=true;
                held.Dispose();held=null;
                while(status==null)
                {
                    deadline.Token.ThrowIfCancellationRequested();
                    if(running.IsCompleted)throw new IOException("Released original CAS failed before first publication.");
                    status=await files.ReadDiagnosticStatusAsync("game_state/control/gm_bridge_status.json",deadline.Token);
                    if(status==null)await Task.Delay(10,deadline.Token);
                }
                if(BridgeTransportConnector.DecodeStatus(status).Kind!="linux-fifo-v1")
                    throw new IOException("Released CAS did not publish genuine FIFO.");
                original=GmSessionRunRecordCodec.Decode(GmSessionRunPersistence.Read(root)!);
                using var published=JsonDocument.Parse(status);
                if(original.Disposition!=GmSessionRunDisposition.Running ||
                    original.Identity.GenerationId!=priorStopped!.Identity.GenerationId ||
                    original.Identity.RunId==priorStopped.Identity.RunId ||
                    original.Identity.Epoch!=priorStopped.Identity.Epoch+1 ||
                    Volatile.Read(ref nativeStarts)!=1 ||
                    published.RootElement.GetProperty("shellPid").GetInt32()!=preparedPid)
                    throw new IOException("Released CAS did not start exactly one next original native owner.");
                evidence["ExactNextNativePublished"]=true;evidence["Original"]=original.Identity;
            }
            else if (initial)
            {
                byte[]? runningBefore=null;
                if(runningCas)
                {
                    held!.Position=0;runningBefore=new byte[checked((int)held.Length)];held.ReadExactly(runningBefore);
                    original=GmSessionRunRecordCodec.Decode(runningBefore);
                    // Actual initial Running CAS wait must relinquish both scopes
                    // while the original native child remains held and renewed.
                    while(true)
                    {
                        deadline.Token.ThrowIfCancellationRequested();
                        if(running.IsCompleted)throw new IOException("Original host ended before Running CAS wait.");
                        try
                        {
                            using var lifecycle=new FileStream(files.SessionLifecycleLockPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
                            using var canonical=new FileStream(files.CanonicalWriteLockPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
                            break;
                        }
                        catch(IOException error)when(FileSystemManager.IsSupportedConstructorSharingFailure(error))
                        {await Task.Delay(10,deadline.Token);}
                    }
                    evidence["PhysicalScopesReleasedWhileRunningCasWait"]=true;
                }
                else original = GmSessionRunRecordCodec.Decode(GmSessionRunPersistence.Read(root)!);
                evidence["Original"] = original.Identity;
                proceed.TrySetResult();
                if (cancelling)
                {
                    await busyReobserved.Task.WaitAsync(deadline.Token);
                    disposing = Task.Run(host.Dispose);
                    try
                    {
                        await host.FirstStatusPublication.WaitAsync(deadline.Token);
                        throw new IOException("Cancelled startup falsely reported first status ready.");
                    }
                    catch (OperationCanceledException) when (host.FirstStatusPublication.IsCanceled)
                    {
                        if (File.Exists(statusPath)) throw new IOException("Cancelled startup published while held.");
                        evidence["CancelledBeforePublication"] = true;
                    }
                    held!.Dispose();
                    held = null;
                    await disposing.WaitAsync(deadline.Token);
                }
                else
                {
                    using var heldRoot=nativeHeld?Process.GetProcessById(preparedPid):null;
                    // Distinguish the native five-second held gate from the
                    // separate former 200-attempt first-status lock budget.
                    await Task.Delay(TimeSpan.FromSeconds(nativeHeld?7:11), deadline.Token);
                    if (running.IsCompleted || File.Exists(statusPath))
                        throw new IOException("Initial publication completed or host exited before the held lock was released.");
                    if(nativeHeld)
                    {
                        GmSessionRunRecord still;
                        if(runningCas)
                        {
                            held!.Position=0;var unchanged=new byte[runningBefore!.Length];held.ReadExactly(unchanged);
                            if(!unchanged.AsSpan().SequenceEqual(runningBefore) || held.ReadByte()!=-1 ||
                                Directory.EnumerateFileSystemEntries(Path.GetDirectoryName(mainPath)!).Count()!=1)
                                throw new IOException("Running CAS waiting changed the exact Prepared bytes or staged a write.");
                            still=GmSessionRunRecordCodec.Decode(unchanged);
                        }
                        else still=GmSessionRunRecordCodec.Decode(GmSessionRunPersistence.Read(root)!);
                        if(original.Disposition!=GmSessionRunDisposition.Prepared || still!=original ||
                            heldRoot!.HasExited || nativeStarts!=1)
                            throw new IOException("Cold native Prepared did not retain the original live unreleased child.");
                        evidence["ExactColdPreparedStayedHeld"]=true;
                    }
                    evidence["StayedPendingBeyondOldBudget"] = true;
                    held!.Dispose();
                    held = null;
                    while (status == null)
                    {
                        deadline.Token.ThrowIfCancellationRequested();
                        if (running.IsCompleted) throw new IOException("Host failed before first publication.");
                        status = await files.ReadDiagnosticStatusAsync("game_state/control/gm_bridge_status.json", deadline.Token);
                        if (status == null) await Task.Delay(10, deadline.Token);
                    }
                    if (BridgeTransportConnector.DecodeStatus(status).Kind != "linux-fifo-v1")
                        throw new IOException("Released first status does not identify the original FIFO.");
                    var publishedOwner = GmSessionRunRecordCodec.Decode(GmSessionRunPersistence.Read(root)!);
                    if (publishedOwner.Identity != original.Identity || publishedOwner.Disposition != GmSessionRunDisposition.Running)
                        throw new IOException("First publication rebound the owner.");
                    if(nativeHeld)
                    {
                        using var published=JsonDocument.Parse(status);
                        if(heldRoot!.HasExited || nativeStarts!=1 || published.RootElement.GetProperty("shellPid").GetInt32()!=preparedPid)
                            throw new IOException("Cold native release acknowledged a different child.");
                        evidence["ExactColdNativeRelease"]=true;
                    }
                    evidence["PublishedAfterRelease"] = true;
                }
            }
            else
            {
                // Baseline AFTER the latch has the exact in-flight writer paused.
                // Earlier startup/status snapshots may legitimately have been published.
                before = File.ReadAllBytes(statusPath);
                evidence["BeforeSHA256"] = Convert.ToHexString(SHA256.HashData(before)).ToLowerInvariant();
                var sealing = host.SealOriginalStatusPublicationAsync();
                proceed.TrySetResult();
                await sealing.WaitAsync(deadline.Token);
                if (!before.AsSpan().SequenceEqual(File.ReadAllBytes(statusPath)))
                    throw new IOException("Sealed snapshot changed canonical status.");
                evidence["SealedSnapshotUnchanged"] = true;
                held!.Dispose();
                held = null;
            }
            if (!cancelling)
            {
                var stopReply = await BridgeTransportConnector.RequestAsync(status!, JsonSerializer.Serialize(new {
                    command = "shutdown", rootKey = original!.Identity.RootKey, expectedMainIdentity = original.Identity
                }), 12000, deadline.Token);
                using var stopAck = JsonDocument.Parse(stopReply);
                evidence["OriginalShutdown"] = stopAck.RootElement.Clone();
                if (!stopAck.RootElement.GetProperty("ok").GetBoolean()) throw new IOException("Original shutdown refused.");
            }
            if (await running.WaitAsync(deadline.Token) != 0) throw new IOException("Original host failed after shutdown.");
            if (cancelling && File.Exists(statusPath)) throw new IOException("Retired startup published after cancellation.");
            var stopped = GmSessionRunRecordCodec.Decode(GmSessionRunPersistence.Read(root)!);
            if (stopped.Identity != original.Identity || stopped.Disposition != GmSessionRunDisposition.Stopped ||
                stopped.StopEvidence?.Kind != GmSessionRunStopKind.OwnedScopeEmpty || stopped.StopEvidence.Identity != original.Identity)
                throw new IOException("Original stop unconfirmed.");
            evidence["Stopped"] = stopped;
            exit = 0;
        }
        catch (Exception failure) { evidence["Failure"] = failure.ToString(); }
        finally
        {
            proceed.TrySetResult();
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            try { held?.Dispose(); }
            catch (Exception failure) { evidence["HolderDisposeFailure"] = failure.ToString(); exit = 1; }
            disposing ??= host == null ? null : Task.Run(host.Dispose);
            if (disposing != null) try { await disposing.WaitAsync(cleanup.Token); }
            catch (Exception failure) { evidence["DisposeFailure"] = failure.ToString(); exit = 1; }
            if (running != null) try { evidence["HostExit"] = await running.WaitAsync(cleanup.Token); }
            catch (Exception failure) { evidence["HostFailure"] = failure.ToString(); exit = 1; }
            evidence["DisposeTaskCompleted"] = disposing?.IsCompleted == true;
            evidence["HostCompleted"] = running?.IsCompleted == true;
            evidence["Success"] = exit == 0;
            Environment.SetEnvironmentVariable(GmSessionRunCoordinator.StopDiagnosticNonceVariable, priorNonce);
            await File.WriteAllTextAsync(Path.Combine(output, "scenario.json"), JsonSerializer.Serialize(evidence));
        }
        return exit;
    }
}
