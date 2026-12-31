using System.Diagnostics;
using System.Text.Json;
using System.Reflection;
using System.Runtime.Loader;
using System.IO.Pipes;
using BookOfEternityClient.Services.GmWorkers;
using Microsoft.Win32.SafeHandles;

namespace BookOfEternityClient.Tests;

// Executed only beneath the independent C guardian. The production launcher remains
// the actual Process.Start caller, so SO_PEERCRED is checked against the right Process.
internal static class NativeHostScenarioDriver
{
    /// <summary>
    /// Dispatches isolated test fixture roles to their original scenario implementations.
    /// </summary>
    /// <param name="args">
    /// The exact role and role-specific paths supplied by the owning test.
    /// </param>
    /// <returns>
    /// The selected fixture exit code, or64 when no role matches.
    /// </returns>
    internal static async Task<int> Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "terminal-cursor-probe")
            return TerminalCursorProbe.Run(args[1]);
        if (args.Length == 3 && args[0] == "mortal-fullroute-smoke")
            return await MortalFullRouteSmoke.RunAsync(args[1], args[2]);
        if (args.Length == 4 && args[0] == "mortal-state-diagnostic")
            return await MortalStateDiagnostic.RunAsync(args[1], args[2], args[3]);
        if (args.Length == 3 && args[0] == "spectre-inventory-cleanup-smoke")
            return SpectreSelectionSmoke.Run(args[1], args[2], inventory: true, cleanup: true);
        if (args.Length == 3 && args[0] == "spectre-load-geometry-smoke")
            return SpectreSelectionSmoke.Run(args[1], args[2], load: true, longLoad: true);
        if (args.Length == 3 && args[0] == "spectre-load-smoke")
            return SpectreSelectionSmoke.Run(args[1], args[2], load: true);
        if (args.Length == 3 && args[0] == "spectre-inventory-smoke")
            return SpectreSelectionSmoke.Run(args[1], args[2], inventory: true);
        if (args.Length == 3 && args[0] == "spectre-selection-smoke")
            return SpectreSelectionSmoke.Run(args[1], args[2]);
        if(args.Length==3 && args[0]=="local-remote-consumer" && args[2] is "warm" or "fresh" or "warm-held-ready" or "warm-held-idle") return await GmLocalRemoteConsumerScenario.RunChildAsync(args[1],args[2]=="fresh",args[2] switch { "warm-held-ready"=>true,"warm-held-idle"=>false,_=>(bool?)null });
        if (args.Length == 4 && args[0] == "mortal-live-evidence")
            return await MortalLiveEvidenceValidator.RunAsync(args[1], args[2], args[3]);
        if (args.Length == 4 && args[0] is "mortal-live-seed-export" or "mortal-live-offscreen-seed-export"
            or "mortal-live-offscreen-dual-due-seed-export")
        {
            await MortalLiveSeedExporter.ExportAsync(args[1], args[2], args[3],
                offscreen: args[0] != "mortal-live-seed-export",
                dualDue: args[0] == "mortal-live-offscreen-dual-due-seed-export");
            return 0;
        }
        if (args.Length == 3 && args[0].StartsWith("finite-pipe-", StringComparison.Ordinal))
            return await NativeFinitePipeScenarioDriver.RunAsync(args[0]["finite-pipe-".Length..], args[1], args[2]);
        if (args.Length == 3 && args[0] == "engine-rollback-cold-read")
            return await EngineRollbackColdProbe.RunAsync(args[1], args[2]);
        if ((args.Length == 4 && args[0] is "engine-browser-recovery-cold" or "engine-qte-story-resume") ||
            (args.Length == 6 && args[0] is "engine-joint-interface-source-probe" or "engine-joint-interface-original-crash" or "engine-joint-interface-resume" or "engine-mortal-joint-applied-cold" or "engine-mortal-guaranteed-treatment-cold" or "engine-mortal-guided-treatment-cold" or "engine-qte-wound-archive" or "engine-qte-wound-durable" or "engine-browser-staging-cut" or "engine-browser-staging-publisher" or "engine-browser-quiescent-admission" or "engine-browser-status-phase" or "engine-browser-consumer-profile" or "engine-musings-repair" or "engine-musings-cut" or "engine-musings-original-cut" or "engine-musings-cold" or "engine-browser-active-poll-original" or "engine-manual-save-active" or "engine-active-load-catalog" or "engine-active-load-daemon-handoff"))
        {
            // The integration fixture supplies the real lifecycle service factory.
            // Resolve its test-only dependencies in this isolated child, without a project cycle.
            var resolver = new AssemblyDependencyResolver(args[1]);
            AssemblyLoadContext.Default.Resolving += (_, name) =>
            {
                var path = resolver.ResolveAssemblyToPath(name);
                return path == null ? null : AssemblyLoadContext.Default.LoadFromAssemblyPath(path);
            };
            var assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(args[1]);
            var name = args[0] switch
            {
                "engine-joint-interface-source-probe" => "WriteJointInterfaceSourceProbeAsync",
                "engine-joint-interface-original-crash" => "WriteJointInterfaceOriginalCrashAsync",
                "engine-joint-interface-resume" => "WriteJointInterfaceCurrentResumeAsync",
                "engine-mortal-joint-applied-cold" => "WriteMortalJointAppliedColdProbeAsync",
                "engine-mortal-guaranteed-treatment-cold" => "WriteMortalGuaranteedTreatmentColdProbeAsync",
                "engine-mortal-guided-treatment-cold" => "WriteMortalGuidedTreatmentColdProbeAsync",
                "engine-qte-story-resume" => "WriteQteStoryResumeProbeAsync",
                "engine-qte-wound-archive" => "WriteMortalQteArchiveProbeAsync",
                "engine-qte-wound-durable" => "WriteMortalQteDurableProbeAsync",
                "engine-browser-staging-cut" => "WriteBrowserStagingCutProbeAsync",
                "engine-browser-staging-publisher" => "RunOriginalBrowserStagingPublisherAsync",
                "engine-browser-quiescent-admission" => "WriteBrowserQuiescentAdmissionProbeAsync",
                "engine-manual-save-active" => "WriteManualSaveActiveMainProbeAsync",
                "engine-active-load-catalog" => "WriteActiveLoadCatalogProbeAsync",
                "engine-active-load-daemon-handoff" => "WriteActiveLoadDaemonGuardHandoffProbeAsync",
                "engine-browser-status-phase" => "WriteBrowserStatusPhaseProbeAsync",
                "engine-musings-repair" => "WriteMusingsRepairProbeAsync",
                "engine-musings-cut" => "WriteMusingsCutProbeAsync",
                "engine-musings-original-cut" => "RunOriginalMusingsCutAsync",
                "engine-browser-active-poll-original" => "RunOriginalBrowserActivePollAsync",
                "engine-musings-cold" => "WriteMusingsColdProbeAsync",
                "engine-browser-consumer-profile" => "WriteBrowserConsumerProfileProbeAsync",
                _ => "WriteBrowserRecoveryColdProbeAsync"
            };
            var method = assembly.GetType("BookOfEternityClient.Tests.GameEngineTurnLifecycleTests", true)!
                .GetMethod(name, BindingFlags.Public | BindingFlags.Static)!;
            object[] values = args.Length == 4 ? [args[2], args[3]] : [args[2], args[3], int.Parse(args[4]), args[5]];
            await (Task)method.Invoke(null, values)!;
            return 0;
        }
        if(args.Length==5 && args[0]=="browser-game-fault-host")return await BrowserGameFaultHost.RunAsync(args[1],args[2],args[3],args[4]);
        if(args.Length==3 && args[0]=="inventory-read-cold")return await InventoryReadContextColdProbe.RunAsync(args[1],args[2]);
        if(args.Length==3 && args[0]=="daemon-storage-bootstrap")return await GmDaemonStorageScenario.RunChildAsync(args[1],args[2]);
        if(args.Length==3 && args[0]=="terminal-main-helper-contract")return await GmHelperContractScenario.RunDriverAsync(args[2]);
        if(args.Length==5 && args[0]=="helper-current-bootstrap")return await GmHelperCurrentScenario.RunChildAsync(args[1],args[2],args[3],args[4]);
        if(args.Length==3 && args[0].StartsWith("terminal-main-helper-current-",StringComparison.Ordinal) && args[0] is not ("terminal-main-helper-current-running-owner" or "terminal-main-helper-current-running-owner-held" or "terminal-main-helper-current-admission-cancel"))return await GmHelperCurrentScenario.RunAsync(args[0]["terminal-main-helper-current-".Length..],args[2]);
        if(args.Length==4 && args[0]=="helper-storage-bootstrap")return await GmTurnHelperStorageScenario.RunHelperChildAsync(args[1],args[2],args[3]);
        if(args.Length==3 && args[0].StartsWith("terminal-main-helper-storage-",StringComparison.Ordinal))return await GmTurnHelperStorageScenario.RunAsync(args[0],args[2]);
        if(args.Length==3 && args[0].StartsWith("control-outcome-bootstrap-",StringComparison.Ordinal))return await ParticipatingControlOutcomeScenario.RunChildAsync(args[0]["control-outcome-bootstrap-".Length..],args[1],args[2]);
        if(args.Length==3 && args[0].StartsWith("terminal-systemd-",StringComparison.Ordinal))return await SystemdControlledScenarioDriver.RunAsync(args[0],args[1],args[2]);
        if(args.Length==3 && args[0].StartsWith("production-main-",StringComparison.Ordinal))return await OwnedTerminalScenarioDriver.RunAsync(args[0],args[1],args[2]);
        if(args.Length==3 && args[0].StartsWith("terminal-main-crash-",StringComparison.Ordinal))return await MainRunCrashScenarioDriver.RunAsync(args[0],args[1],args[2]);
        if(args.Length==3 && args[0].StartsWith("terminal-main-operation-",StringComparison.Ordinal))return await MainOperationScenarioDriver.RunAsync(args[0],args[1],args[2]);
        if(args.Length==3 && args[0] is "terminal-main-status-restart-load" or "terminal-main-status-restart-public" or "terminal-main-status-restart-load-lifecycle" or "terminal-main-status-restart-load-prepared" or "terminal-main-status-restart-load-readback" or "terminal-main-status-restart-load-predecessor")return await GmBridgeStatusSealScenario.RunHeldRestartAsync(args[0],args[1],args[2]);
        if(args.Length==3 && args[0].StartsWith("terminal-main-late-cas-",StringComparison.Ordinal))return await GmBridgeLateCasPhaseScenario.RunAsync(args[0],args[1],args[2]);
        if(args.Length==3 && args[0] is "terminal-main-settled-cas-release" or "terminal-main-settled-cas-abandoned")return await GmBridgeSettledRecordCasScenario.RunAsync(args[0],args[1],args[2]);
        if(args.Length==3 && args[0] is "terminal-main-stop-lock-drift-physical" or "terminal-main-stop-lock-drift-opening")return await GmBridgeStopLockDriftScenario.RunAsync(args[0],args[1],args[2]);
        if(args.Length==3 && args[0] is "terminal-main-stop-cas-release" or "terminal-main-stop-cas-legacy" or "terminal-main-stop-cas-cancel" or "terminal-main-stop-cas-status-overlap")return await GmBridgeStopRecordCasScenario.RunAsync(args[0],args[1],args[2]);
        if(args.Length==3 && args[0] is "terminal-main-status-stop-stable" or "terminal-main-status-stop-restart" or "terminal-main-status-stop-abandoned")return await GmBridgeStatusSealScenario.RunScopedShutdownAsync(args[0],args[1],args[2]);
        if(args.Length==3 && args[0] is "terminal-main-status-initial-contention" or "terminal-main-status-initial-cancelled" or "terminal-main-status-initial-prepared" or "terminal-main-prepared-cas-contention" or "terminal-main-running-cas-contention" or "terminal-main-status-seal-contention")return await GmBridgeStatusSealScenario.RunAsync(args[0],args[1],args[2]);
        if(args.Length==3 && args[0] is "terminal-main-consumer-fifo" or "terminal-main-consumer-load-fifo" or "terminal-main-consumer-pidfd-soak" or "terminal-main-prepared-stop-race" or "terminal-main-loss-prepared" or "terminal-main-loss-active" or "terminal-main-nested-heartbeat" or "terminal-main-held-ready" or "terminal-main-held-ready-success" or "terminal-main-held-ready-overlap" or "terminal-main-held-ready-eof" or "terminal-main-held-ready-premature" or "terminal-main-held-active-main-record" or "terminal-main-status-steady-cadence" or "terminal-main-status-slow-cadence" or "terminal-main-status-not-ready-cadence" or "terminal-main-idle-active-record" or "terminal-main-bound-read-quiescence" or "terminal-main-status-during-held-read" or "terminal-main-bound-canonical-fairness" or "terminal-main-bound-opening-gate-fairness" or "terminal-main-bound-opening-gate-two-waiters" or "terminal-main-bound-opening-finalization" or "terminal-main-bound-opening-retirement-wake" or "terminal-main-bound-opening-retirement-fallback" or "terminal-main-bound-direct-validation" or "terminal-main-bound-direct-validation-replaced" or "terminal-main-bound-direct-validation-missing" or "terminal-main-daemon-heartbeat-active-record" or "terminal-main-explorer-dispatch" or "terminal-main-explorer-stopping")return await GmBridgeConsumerScenarioDriver.RunAsync(args[0],args[1],args[2]);
        if(args.Length==3 && args[0].StartsWith("terminal-main-",StringComparison.Ordinal))return await MainRunFenceScenarioDriver.RunAsync(args[0],args[1],args[2]);
        if (args.Length == 3 && args[0].StartsWith("terminal-", StringComparison.Ordinal))
            return await OwnedTerminalScenarioDriver.RunAsync(args[0], args[1], args[2]);
        if (args.Length == 3 && args[0].StartsWith("restart-", StringComparison.Ordinal))
            return await NativePoolScenarioDriver.RunRestart(args[0], args[1], args[2]);
        if (args.Length == 3 && args[0].StartsWith("ledger-", StringComparison.Ordinal))
            return await WorkerRunLedgerScenarioDriver.Run(args[0], args[1], args[2]);
        if (args.Length == 3 && args[0].StartsWith("pool-", StringComparison.Ordinal))
            return await NativePoolScenarioDriver.Run(args[0], args[1], args[2]);
        if (args.Length == 3 && args[0] is "bootstrap-close" or "bootstrap-wrong-ack")
            return await NativeBootstrapScenario.Run(args[0], args[1], args[2]);
        if (args.Length != 3 || args[0] is not ("neutral-ready" or "constructor-path" or "helper-loss-closed-output" or
            "foreign-control" or "foreign-status" or "cancel-before-ready" or "exec-failure" or "owner-eof" or "status-loss" or "release-denied" or "published-ready" or "pre-canceled" or "output-audit")) return 64;
        var mode = args[0];
        var output = args[2];
        var marker = Path.Combine(output, "worker-released");
        var fixture = Path.Combine(args[1], "host-guardian");
        var worker = new ProcessStartInfo(fixture) { WorkingDirectory = output, UseShellExecute = false };
        worker.ArgumentList.Add("--worker-marker"); worker.ArgumentList.Add(marker);
        await using var host = GmWorkerProcessHostLaunch.Create(worker, output);
        // Secondary finite same-PID exec wrapper; the outer guardian owns cleanup.
        var executable = host.StartInfo.FileName;
        var hostArguments = host.StartInfo.ArgumentList.ToArray();
        host.StartInfo.FileName = fixture;
        host.StartInfo.ArgumentList.Clear();
        host.StartInfo.ArgumentList.Add(mode switch
        {
            "helper-loss-closed-output" => "--expire-closed-output-exec",
            "cancel-before-ready" => "--expire-delayed-exec",
            "output-audit" => "--expire-audit-exec",
            _ => "--expire-exec"
        });
        if (mode == "cancel-before-ready") host.StartInfo.ArgumentList.Add(Path.Combine(output, "host-held"));
        if (mode == "output-audit") host.StartInfo.ArgumentList.Add(Path.Combine(output, "fd-audit.json"));
        host.StartInfo.ArgumentList.Add(executable);
        foreach (var arg in hostArguments) host.StartInfo.ArgumentList.Add(arg);
        if (mode == "exec-failure") host.StartInfo.FileName = Path.Combine(output, "absent-neutral-host");
        GmWorkerOwnedLaunch? owner = null;
        GmWorkerStopEvidence? stop = null;
        var ready = false; string? failure = null; int? hostPid = null, supervisorPid = null;
        var originalTemp = Environment.GetEnvironmentVariable("TMPDIR");
        var longTemp = Path.Combine(output, new string('t', 100));
        var disposeAllowed = false; var hostAliveBeforeDispose = false; var pidfdClosedAfterDispose = false;
        var releaseDenied = false; var canceled = false; GmWorkerStopEvidence? laterStop = null;
        GmWorkerStopEvidence? outputAuditStopBeforeProtocolClose = null;
        string? hostStdout = null, hostStderr = null; JsonElement? fdAudit = null;
        NamedPipeClientStream? foreign = null;
        if (mode == "constructor-path")
        {
            Directory.CreateDirectory(longTemp);
            Environment.SetEnvironmentVariable("TMPDIR", longTemp); // This isolated scenario process only.
        }
        try
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            if (mode == "pre-canceled") deadline.Cancel();
            if (mode is "foreign-control" or "foreign-status")
            {
                foreign = new NamedPipeClientStream(".", hostArguments[mode == "foreign-control" ? ^3 : ^2],
                    mode == "foreign-control" ? PipeDirection.In : PipeDirection.Out, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await foreign.ConnectAsync(deadline.Token);
            }
            var launcher = new ObserveReturnedOwner(new GmWorkerNativeLineageLauncher(mode == "published-ready" ? null : args[1]));
            var preparation = host.PrepareOwnedAsync(launcher,
                GmWorkerBackendRequest.NativeLineage, GmWorkerRequiredCapability.NeutralHost, deadline.Token);
            if (mode == "cancel-before-ready")
            {
                // Exact lifecycle anchor: actual native StartAsync has completed
                // binding/ACK/Started; shared named-channel Ready is still blocked.
                _ = await launcher.Started.Task.WaitAsync(deadline.Token);
                while (!File.Exists(Path.Combine(output, "host-held"))) await Task.Delay(10, deadline.Token);
                deadline.Cancel();
            }
            owner = await preparation;
            ready = true; hostPid = owner.HostProcessId; supervisorPid = owner.SupervisorProcessId;
            if (mode == "release-denied")
            {
                try { await host.ReleaseAsync(deadline.Token); }
                catch (InvalidOperationException) { releaseDenied = true; }
            }
            if (mode is "owner-eof" or "status-loss")
            {
                var original = (Process)typeof(GmWorkerNativeLineageLaunch).GetField("_supervisor", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;
                if (mode == "owner-eof") original.StandardInput.Close();
                else original.StandardOutput.Close();
            }
            if (mode == "helper-loss-closed-output")
            {
                var original = (Process)typeof(GmWorkerNativeLineageLaunch).GetField("_supervisor", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;
                original.Kill(); // Original Process only; independent guardian retains the host.
                await original.WaitForExitAsync();
                stop = await owner.StopAndObserveAsync();
                var pidfd = (SafeFileHandle)typeof(GmWorkerNativeLineageLaunch).GetField("_hostPidfd", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;
                hostAliveBeforeDispose = !GmWorkerHostIdentity.IsReadable(pidfd);
                try { await owner.DisposeAsync(); disposeAllowed = true; }
                catch (InvalidOperationException) { }
                pidfdClosedAfterDispose = pidfd.IsClosed;
            }
        }
        catch (GmWorkerOwnedLaunchException ex)
        {
            owner = ex.Owner; failure = ex.InnerException?.Message ?? ex.Message;
            canceled = ex.InnerException is OperationCanceledException;
        }
        catch (Exception ex) { failure = ex.Message; canceled = ex is OperationCanceledException; }
        finally
        {
            Environment.SetEnvironmentVariable("TMPDIR", originalTemp);
            // Output auditing keeps its protocol intact until the original native
            // stop; owner-close/EOF scenarios below retain their original ordering.
            if (mode == "output-audit" && owner is not null)
                outputAuditStopBeforeProtocolClose = await owner.StopAndObserveAsync();
            await host.DisposeAsync(); // Named-channel owner-close, not helper control EOF.
            foreign?.Dispose();
            if (owner != null && mode != "helper-loss-closed-output")
            {
                stop = await owner.StopAndObserveAsync();
                if (stop.State == GmWorkerStopState.StoppedWithinScope) await owner.SettleOutputsAsync();
                if (mode == "output-audit")
                {
                    hostStdout = await ((GmWorkerNativeLineageLaunch)owner).HostStandardOutput;
                    hostStderr = await ((GmWorkerNativeLineageLaunch)owner).HostStandardError;
                    using var audit = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(output, "fd-audit.json")));
                    fdAudit = audit.RootElement.Clone();
                }
                if (mode is "owner-eof" or "status-loss" or "exec-failure") laterStop = await owner.StopAndObserveAsync();
                try { await owner.DisposeAsync(); disposeAllowed = true; }
                catch (InvalidOperationException) when (stop.State == GmWorkerStopState.Uncertain) { }
                var pidfd = (SafeFileHandle?)typeof(GmWorkerNativeLineageLaunch).GetField("_hostPidfd", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner);
                pidfdClosedAfterDispose = pidfd?.IsClosed ?? false;
            }
            await File.WriteAllTextAsync(Path.Combine(output, "scenario.json"), JsonSerializer.Serialize(new
            {
                ready, failure, hostPid, supervisorPid, stop, workerReleased = File.Exists(marker),
                bootstrapDirectoriesAfter = mode == "constructor-path" ? Directory.GetDirectories(longTemp).Length : 0,
                disposeAllowed, hostAliveBeforeDispose, pidfdClosedAfterDispose, releaseDenied, canceled, laterStop,
                hostStdout, hostStderr, fdAudit, outputAuditStopBeforeProtocolClose
            }));
        }
        return 0; // Assertions live outside the independently reaped scenario driver.
    }

    private sealed class ObserveReturnedOwner(IGmWorkerOwnedLauncher actual) : IGmWorkerOwnedLauncher
    {
        internal TaskCompletionSource<GmWorkerOwnedLaunch> Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<GmWorkerOwnedLaunch> StartAsync(GmWorkerProcessHostLaunch host, GmWorkerBackendSelection selection, CancellationToken token)
        {
            try { var owner = await actual.StartAsync(host, selection, token); Started.TrySetResult(owner); return owner; }
            catch (Exception ex) { Started.TrySetException(ex); throw; }
        }
    }
}
