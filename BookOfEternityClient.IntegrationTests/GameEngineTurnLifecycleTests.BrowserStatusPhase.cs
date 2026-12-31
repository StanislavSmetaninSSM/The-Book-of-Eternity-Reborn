using System.Diagnostics;
using System.Net;
using BookOfEternityClient.WebUi;
using Microsoft.AspNetCore.Builder;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BookOfEternityClient.Configuration;
using BookOfEternityClient.Core;
using BookOfEternityClient.Models;
using BookOfEternityClient.Services;
using BookOfEternityClient.Services.GmRuntime;
using Microsoft.Extensions.Logging.Abstractions;
using Spectre.Console;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed partial class GameEngineTurnLifecycleTests
{
    [Fact]
    public async Task BrowserOriginalAdmission_ParticipatingReadyRefusalIsNonFatalBeforeAnyCommand()
    {
        if (!OperatingSystem.IsLinux()) return;
        var binding = await QueueBrowserInputAsync(_fs);
        var engine = CreateGameEngine(new QueuedConsoleInputSource([]), fileSystem: _fs);
        await SessionOperationContext.RunParticipatingExpectedSessionAsync(_fs, binding.Generation, async () =>
        {
            using var original = _fs.BeginBrowserOriginalOperation(binding);
            await InvokePrivateTaskAsync(engine, "ClaimBrowserPreparationAsync", binding);
            var before = OriginalAdmissionTree();

            Task<(int Exit, string Frame, long InputPosition)> Attempt()
            {
                using var _ = ExecutionContext.SuppressFlow();
                return Task.Run(async () =>
                {
                    var fresh = new FileSystemManager(_fs.BasePath, NullLogger<FileSystemManager>.Instance);
                    using var input = new MemoryStream("{\"action\":\"close\",\"outcome\":0,\"sequence\":1}\n"u8.ToArray());
                    using var output = new MemoryStream();
                    var exit = await GmMainParticipatingControl.RunAsync(fresh, input, output);
                    return (exit, System.Text.Encoding.UTF8.GetString(output.ToArray()), input.Position);
                });
            }

            var result = await Attempt().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(0, result.Exit);
            Assert.Equal(0L, result.InputPosition);
            using var frame = JsonDocument.Parse(result.Frame);
            Assert.False(frame.RootElement.GetProperty("ok").GetBoolean());
            Assert.Equal("browser-phase-deferred", frame.RootElement.GetProperty("state").GetString());
            Assert.Equal(0, frame.RootElement.GetProperty("sequence").GetInt32());
            Assert.Equal(3, frame.RootElement.EnumerateObject().Count()); // No active grant or close authority.
            AssertOriginalAdmissionTree(before);
            return true;
        });
    }

    [Fact]
    public Task BrowserOriginalAdmission_StatusPreparingRefusalDefersWithoutLosingOriginalOwner() =>
        CheckBrowserStatusPhaseAsync(mode: 0);

    [Fact]
    public Task BrowserOriginalAdmission_DaemonHeartbeatRefusesBeforeEffectAtBothAdmissionCuts() =>
        CheckBrowserStatusPhaseAsync(mode: 1);

    [Fact]
    public Task BrowserOriginalAdmission_IdleDaemonHeartbeatDefersAtRealPreparing() =>
        CheckBrowserStatusPhaseAsync(mode: 2);

    [Fact]
    public Task BrowserOriginalAdmission_StagedDaemonObservationWaitsOriginalPhysicalHolder() =>
        CheckBrowserStatusPhaseAsync(mode: 8);

    [Fact]
    public Task BrowserOriginalAdmission_StagedDaemonObservationRetiresExactTerminalTransition() =>
        CheckBrowserStatusPhaseAsync(mode: 9);

    [Fact]
    public Task BrowserOriginalAdmission_StagedDaemonObservationCancelsOriginalPhysicalWait() =>
        CheckBrowserStatusPhaseAsync(mode: 10);

    [Fact]
    public Task BrowserOriginalAdmission_StagedDaemonObservationRefusesForeignSlot() =>
        CheckBrowserStatusPhaseAsync(mode: 11);

    [Fact]
    public Task BrowserOriginalAdmission_DaemonReadsAndStatusRefuseAfterActualTerminalClaim() =>
        CheckBrowserStatusPhaseAsync(mode: 3);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task BrowserOriginalAdmission_StagedSignalInspectionEstablishedCloseWaitsOriginalPhysicalHolder(bool ready) =>
        CheckBrowserStatusPhaseAsync(mode: ready ? 12 : 13);

    [Fact]
    public Task BrowserOriginalAdmission_RemoteBrowserReadDefersLateTerminalPhase() =>
        CheckBrowserStatusPhaseAsync(mode: 7);

    [Fact]
    public Task BrowserOriginalAdmission_CurrentValidationRepairWaitAdmitsExactDaemonObservation() =>
        CheckBrowserStatusPhaseAsync(mode: 4);

    [Fact]
    public Task BrowserOriginalAdmission_CurrentValidationRepairWaitSurvivesOccupiedRepairSource() =>
        CheckBrowserStatusPhaseAsync(mode: 5);

    [Fact]
    public Task BrowserOriginalAdmission_RepairObservationDefersWhenExactWaitRetiresBeforeReady() =>
        CheckBrowserStatusPhaseAsync(mode: 6);

    [Fact]
    public Task BrowserOriginalAdmission_RepairWatcherReadRefusalAfterExactWaitRetires() =>
        CheckBrowserStatusPhaseAsync(mode: 14);

    [Fact]
    public Task BrowserOriginalAdmission_ThreePacedDispatchesRefuseBeforeBodyAtRealPreparing() =>
        CheckBrowserStatusPhaseAsync(mode: 15);

    private async Task CheckBrowserStatusPhaseAsync(int mode)
    {
        var own = Path.Combine("/tmp", "gc-" + Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(own);
        _directGachaOutput?.WriteLine("Owned actual staging cut evidence: " + own);
        var package = Path.Combine(own, "package");
        await RunBrowserColdChildAsync("pwsh", ["-NoLogo", "-NoProfile", "-File",
            Path.Combine(TestRepoPaths.RepoRoot, "scripts/build-linux-supervisor.ps1"), "-OutputDirectory", package,
            "-IncludeHostGuardian", "-IncludeTerminalFixture", "-TerminalFixtureLifetimeSeconds", mode == 5 ? "180" : mode is 12 or 13 ? "120" : mode is 2 or 6 or 14 or 15 ? "90" : "30"],
            Path.Combine(own, "native.log"), 25);
        var support = Path.Combine(Path.GetDirectoryName(typeof(GameEngineTurnLifecycleTests).Assembly.Location)!, "BookOfEternityClient.TestSupport.dll");
        await RunBrowserColdChildAsync(Path.Combine(package, "host-guardian"), ["--live-turn", Path.Combine(own, "guardian.json"), mode == 5 ? "165000" : mode is 12 or 13 ? "110000" : mode is 2 or 6 or 7 or 8 or 9 or 10 or 11 or 14 or 15 ? "85000" : mode != 0 ? "50000" : "25000",
            Path.Combine(Environment.GetEnvironmentVariable("DOTNET_ROOT")!, "dotnet"), support, "engine-browser-status-phase",
            typeof(GameEngineTurnLifecycleTests).Assembly.Location, package, Path.Combine(own, "result.json"), mode.ToString(System.Globalization.CultureInfo.InvariantCulture), own],
            Path.Combine(own, "probe.log"), mode == 5 ? 170 : mode is 12 or 13 ? 115 : mode is 2 or 6 or 7 or 8 or 9 or 10 or 11 or 14 or 15 ? 90 : mode != 0 ? 55 : 30);
        var guardian = JsonNode.Parse(File.ReadAllText(Path.Combine(own, "guardian.json")))!;
        Assert.True(guardian["echild"]!.GetValue<bool>());
        Assert.Equal(0, guardian["driverExitCode"]!.GetValue<int>());
        Assert.Equal(0, guardian["failures"]!.GetValue<int>());
        Assert.Equal(0, guardian["emergencySignals"]!.GetValue<int>());
        Assert.False(guardian["deadline"]!.GetValue<bool>());
        var result = JsonNode.Parse(File.ReadAllText(Path.Combine(own, "result.json")))!;
        if (mode == 1) Assert.True(result["DaemonBothCuts"]!.GetValue<bool>(), result.ToJsonString());
        if (mode == 3) Assert.True(result["TerminalHandoffCharacterized"]!.GetValue<bool>(), result.ToJsonString());
        if (mode == 7) Assert.True(result["RemoteHttpLateCharacterized"]!.GetValue<bool>(), result.ToJsonString());
        if (mode is 4 or 5 or 6 or 14) Assert.True(result["RepairWaitAdmitted"]!.GetValue<bool>(), result.ToJsonString());
        if (mode == 15) Assert.True(result["PacedDispatchNativeDeferredVerified"]!.GetValue<bool>(), result.ToJsonString());
        if (mode is 2 or 8)
        {
            Assert.True(result["OptionalDaemonDeferred"]!.GetValue<bool>(), result.ToJsonString());
            Assert.True(result["OriginalStagedObserved"]!.GetValue<bool>(), result.ToJsonString());
            Assert.Equal(mode == 8 ? 4 : 3, result["IdleActualDeferredProbeCalls"]!.GetValue<int>());
            if (mode == 8)
            {
                Assert.True(result["StagedPhysicalHolderConfirmed"]!.GetValue<bool>(), result.ToJsonString());
                Assert.True(result["StagedOpeningGateHeldAcrossProbes"]!.GetValue<bool>(), result.ToJsonString());
                Assert.False(result["StagedFirstObservationDeferred"]!.GetValue<bool>(), result.ToJsonString());
                Assert.True(result["StagedFirstObservationMilliseconds"]!.GetValue<double>() >= 10000, result.ToJsonString());
            }
            Assert.Equal(mode == 8 ? 5 : 4, result["IdleActualProbeCallsAfterFreshHint"]!.GetValue<int>());
        }
        if (mode == 9) Assert.True(result["StagedRetirementVerified"]!.GetValue<bool>(), result.ToJsonString());
        if (mode == 10) Assert.True(result["StagedCancellationVerified"]!.GetValue<bool>(), result.ToJsonString());
        if (mode == 11) Assert.True(result["StagedForeignRefused"]!.GetValue<bool>(), result.ToJsonString());
        if (mode is 12 or 13) Assert.True(result["OriginalInspectionCloseWaitVerified"]!.GetValue<bool>(), result.ToJsonString());
        Assert.True(result["Deferred"]!.GetValue<bool>(), result.ToJsonString());
        Assert.True(result["EvidenceRetained"]!.GetValue<bool>(), result.ToJsonString());
        Assert.True(result["RepublishedAfterStage"]!.GetValue<bool>(), result.ToJsonString());
        Assert.True(result["OriginalStopped"]!.GetValue<bool>(), result.ToJsonString());
        Assert.True(result["PhysicalCleanup"]!.GetValue<bool>(), result.ToJsonString());
    }

    public static async Task WriteBrowserStatusPhaseProbeAsync(string package, string output, int mode, string own)
    {
        using var factory = new GameEngineTurnLifecycleTests();
        var launch = NeutralTerminalLaunch.Create(package, own);
        var root = Directory.GetParent(launch.Scratch)!.FullName;
        var finalizationCloseEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var closingFrames = new List<object>();
        FileSystemManager.MainAdmission? inspectedRemoteOwner = null;
        Process? finalizationHolder = null;
        Task<string>? finalizationHolderErrors = null;
        var inspectionCount = 0;
        var finalizationCloseCount = 0;
        var finalizationHeldOpenAttempts = 0;
        var finalizationPrematureOpens = 0;
        var finalizationHolderWasReleased = false;
        var exactClosingFrame = false;
        bool originalInspectionCloseWaitVerified = false;
        bool inspectionArmed = false;
        bool inspectionCompletedBeforeRelease = false;
        double finalizationHeldSeconds = 0;
        string? finalizationInspectionFailure = null;
        FileSystemManager? hookedFiles = null;
        var files = mode is 12 or 13 ? new FileSystemManager(root, NullLogger<FileSystemManager>.Instance,
            PhysicalLoadTransactionOperations.Instance, new FileSystemManagerHooks
            {
                BeforeCanonicalWriteLockOpenAsync = () =>
                {
                    if (finalizationCloseEntered.Task.IsCompletedSuccessfully && !Volatile.Read(ref finalizationHolderWasReleased))
                        Interlocked.Increment(ref finalizationHeldOpenAttempts);
                    return Task.CompletedTask;
                },
                AfterCanonicalWriteLockOpenedAsync = () =>
                {
                    if (finalizationCloseEntered.Task.IsCompletedSuccessfully && !Volatile.Read(ref finalizationHolderWasReleased))
                        Interlocked.Increment(ref finalizationPrematureOpens);
                    return Task.CompletedTask;
                },
                SessionOperationClosingAsync = async () =>
                {
                    if (mode is not (12 or 13) || !inspectionArmed || Volatile.Read(ref inspectionCount) != 1 ||
                        Interlocked.Increment(ref finalizationCloseCount) != 1) return;
                    var admissions = (AsyncLocal<FileSystemManager.MainAdmission?>)typeof(FileSystemManager)
                        .GetField("MainAdmissions", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
                    var head = admissions.Value;
                    for (var frame = head; frame != null; frame = frame.Parent)
                    {
                        closingFrames.Add(new { frame.Acquired, frame.Closed, frame.PhysicalScope, frame.BoundClosing,
                            frame.WasRemote, frame.OwnsRemote, frame.MetadataOnly, frame.ActiveGeneration,
                            IssuedByCurrent = frame.IsIssuedBy(hookedFiles!), SharesHead = head != null && frame.SharesAccess(head) });
                        if (inspectedRemoteOwner == null && frame.OwnsRemote && head != null && frame.SharesAccess(head))
                            inspectedRemoteOwner = frame;
                    }
                    exactClosingFrame = head != null && head.Acquired && head.BoundClosing && !head.PhysicalScope &&
                        !head.MetadataOnly && head.WasRemote && head.IsIssuedBy(hookedFiles!) &&
                        inspectedRemoteOwner != null && inspectedRemoteOwner.Acquired && inspectedRemoteOwner.OwnsRemote &&
                        inspectedRemoteOwner.ActiveGeneration == head.ActiveGeneration && head.SharesAccess(inspectedRemoteOwner);
                    var holderStart = new ProcessStartInfo("python3")
                    { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
                    foreach (var arg in new[] { "-c",
                        "import fcntl,sys; f=open(sys.argv[1],'r+b'); fcntl.flock(f,fcntl.LOCK_EX); print('held',flush=True); sys.stdin.readline(); f.close()",
                        hookedFiles!.CanonicalWriteLockPath }) holderStart.ArgumentList.Add(arg);
                    finalizationHolder = Process.Start(holderStart) ?? throw new IOException("Independent finalization holder did not start.");
                    finalizationHolderErrors = finalizationHolder.StandardError.ReadToEndAsync();
                    Assert.Equal("held", await finalizationHolder.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(8)));
                    finalizationCloseEntered.TrySetResult();
                }
            }) : new FileSystemManager(root, NullLogger<FileSystemManager>.Instance);
        hookedFiles = files;
        files.EnsureDirectoryStructure();
        var sessionId = mode is 2 or 8 or 15 ? Guid.NewGuid().ToString("D") : "browser-recovery-session";
        await files.WriteFileAtomicAsync("game_state/meta/soul_state.json", JsonSerializer.Serialize(new
        {
            soulName = "Проверочная душа", sessionId, currentRealm = "Mortal World", currentIncarnation = 1
        }));
        var configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        var type = Assembly.LoadFrom(Path.Combine(TestRepoPaths.RepoRoot, "BookOfEternityGMBridge/bin", configuration, "net8.0/BookOfEternityGMBridge.dll"))
            .GetType("BookOfEternityGMBridge.BridgeHost", true)!;
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var host = Activator.CreateInstance(type, [launch.Scratch, "c5-status-" + Guid.NewGuid().ToString("N")])!;
        type.GetMethod("ConfigureNeutral", flags)!.Invoke(host, [launch]);
        async Task Call(string name) => await (Task)type.GetMethod(name, flags)!.Invoke(host, null)!;
        using var control = new CancellationTokenSource();
        var server = (Task)type.GetMethod("RunServerLoopAsync", flags)!.Invoke(host, [control.Token])!;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = 0;
        var deferred = false;
        var retained = false;
        var republished = false;
        var stopped = false;
        var physical = false;
        Exception? publisherFailure = null;
        Exception? operationFailure = null;
        Exception? cleanupFailure = null;
        GmSessionRunCoordinator? owner = null;
        var daemonBothCuts = false;
        var optionalDaemonDeferred = false;
        var pacedDispatchNativeDeferredVerified = false;
        var originalStagedObserved = false;
        var idleActualDeferredProbeCalls = -1;
        var idleActualProbeCallsAfterFreshHint = -1;
        var stagedPhysicalHolderConfirmed = false;
        var stagedOpeningGateHeldAcrossProbes = false;
        var stagedFirstObservationDeferred = true;
        var stagedFirstObservationMilliseconds = -1.0;
        var stagedRetirementVerified = false;
        var stagedCancellationVerified = false;
        var stagedForeignRefused = false;
        var terminalHandoffCharacterized = false;
        var repairWaitAdmitted = false;
        var remoteHttpLateCharacterized = false;
        var httpArmed = false;
        var httpCut = 0;
        var httpBeforePhysical = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var httpReleasePhysical = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var httpDeferred = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        WebApplication? webApp = null;
        HttpClient? webClient = null;
        Task<HttpResponseMessage>? webRead = null;
        var webPendingAtPhase = false;
        try
        {
            await Call("StartShellAsync");
            await ((TaskCompletionSource)type.GetField("_firstStatus", flags)!.GetValue(host)!).Task.WaitAsync(TimeSpan.FromSeconds(3));
            owner = (GmSessionRunCoordinator)type.GetField("_mainRun", flags)!.GetValue(host)!;
            if(mode==7)
            {
                var webHooks=new FileSystemManagerHooks
                {
                    BeforeCanonicalOpeningGateAsync=async()=>
                    {
                        if(!httpArmed || Interlocked.Exchange(ref httpCut,1)!=0)return;
                        httpBeforePhysical.TrySetResult();
                        await httpReleasePhysical.Task;
                    },
                    BrowserReadPhaseWaitAsync=_=>
                    {
                        httpDeferred.TrySetResult();
                        return Task.CompletedTask;
                    }
                };
                var assets=Path.Combine(TestRepoPaths.RepoRoot,"BookOfEternityClient.WebFrontend","public");
                webApp=LocalWebUiHost.Build([],new(root,"http://127.0.0.1:0",assets),webHooks);
                await webApp.StartAsync();
                webClient=new HttpClient{BaseAddress=new Uri(webApp.Urls.Single()),Timeout=TimeSpan.FromSeconds(30)};
            }
            var binding = await factory.QueueBrowserInputAsync(files);
            var engineInput = new QueuedConsoleInputSource([]);
            var engine = mode is 12 or 13 ? factory.CreateGameEngine(engineInput, fileSystem: files,
                finalizationHooks: new GameEngineSessionFinalizationHooks
                {
                    AtCheckpointAsync = checkpoint =>
                    {
                        if (mode is 12 or 13 && inspectionArmed && checkpoint == SessionFinalizationCheckpoint.TerminalSignalInspectionLeaseAcquired)
                            Interlocked.Increment(ref inspectionCount);
                        return Task.CompletedTask;
                    }
                }) : factory.CreateGameEngine(engineInput, fileSystem: files);
            // A separate shipping helper avoids inheriting the engine's original
            // operation scope. Ready must be obtained before the real phase claim.
            using var heartbeat = mode == 1 ? StartBrowserHeartbeatHelper(root, configuration) : null;
            using var helperBudget = new CancellationTokenSource(TimeSpan.FromSeconds(mode is 12 or 13 ? 85 : mode is 2 or 6 or 7 or 8 or 9 or 10 or 11 or 14 or 15 ? 50 : 18));
            var heartbeatErrors = heartbeat?.StandardError.ReadToEndAsync();
            var ready = heartbeat == null ? null : await ReadHeartbeatReplyAsync(heartbeat, helperBudget.Token);
            if (ready != null)
            {
                Assert.True(ready["ok"]!.GetValue<bool>() && ready["sequence"]!.GetValue<long>() == 0);
                Assert.NotNull(ready["originalClose"]);
                var committed = await WriteBrowserHeartbeatFrameAsync(heartbeat!, 1, PriorBrowserDaemonStatus, helperBudget.Token);
                Assert.True(committed["ok"]!.GetValue<bool>());
                Assert.Equal("Committed", committed["publicationDisposition"]!.GetValue<string>());
                Assert.Equal(PriorBrowserDaemonStatus, await File.ReadAllBytesAsync(
                    files.ResolvePath(BrowserDaemonStatusPath), helperBudget.Token));
            }
            using var daemon = mode is 2 or 8 ? StartIdleDaemonProbe(root, configuration, own, mode == 8) : null;
            var daemonErrors = daemon?.StandardError.ReadToEndAsync();
            byte[]? priorHeartbeat = null;
            if (daemon != null)
            {
                var startup = await daemon.StandardOutput.ReadLineAsync(helperBudget.Token);
                Assert.True(startup == "startup", $"No guarded startup marker: {startup}; {(startup == null ? await daemonErrors! : "")}");
                priorHeartbeat = File.ReadAllBytes(files.ResolvePath(BrowserDaemonStatusPath));
                Assert.Equal(17, JsonNode.Parse(priorHeartbeat)!["turnCount"]!.GetValue<int>());
            }
            using var pacedDispatch = mode == 15 ? StartPacedDispatchProbe(root, configuration, own) : null;
            var pacedDispatchErrors = pacedDispatch?.StandardError.ReadToEndAsync();
            byte[]? priorDispatchHeartbeat = null;
            if (pacedDispatch != null)
            {
                var startup = await pacedDispatch.StandardOutput.ReadLineAsync(helperBudget.Token);
                Assert.True(startup == "startup", $"No paced dispatch guarded startup: {startup}; {(startup == null ? await pacedDispatchErrors! : "")}");
                priorDispatchHeartbeat = File.ReadAllBytes(files.ResolvePath(BrowserDaemonStatusPath));
            }
            PendingPlayerActionService.Staged? stagedForFinalization = null;
            async Task<bool> AtPreparingAsync()
            {
                using var original = files.BeginBrowserOriginalOperation(binding);
                await InvokePrivateTaskAsync(engine, "ClaimBrowserPreparationAsync", binding);
                var pendingPath = files.ResolvePath(PendingPlayerActionService.PendingPath);
                var pending = File.ReadAllBytes(pendingPath);
                await File.WriteAllBytesAsync(Path.Combine(own, "actual-preparing.json"), pending);
                if (heartbeat != null)
                {
                    await CheckDaemonBrowserPhaseCutsAsync(root, configuration, files, heartbeat, heartbeatErrors!,
                        ready!["originalClose"]!, pending, helperBudget.Token);
                    daemonBothCuts = true;
                }
                if (daemon != null)
                {
                    await daemon.StandardInput.WriteLineAsync("preparing");
                    var outcome = await daemon.StandardOutput.ReadLineAsync(helperBudget.Token);
                    Assert.True(outcome == "continued-after-deferral",
                        $"Idle daemon cut result {outcome}; {(outcome == null ? await daemonErrors! : "")}");
                    Assert.Equal(priorHeartbeat, File.ReadAllBytes(files.ResolvePath(BrowserDaemonStatusPath)));
                    Assert.Equal(pending, File.ReadAllBytes(pendingPath));
                    Assert.False(File.Exists(files.ResolvePath("input/turn_request.json")));
                    optionalDaemonDeferred = true;
                }
                if (pacedDispatch != null)
                {
                    var exactMain = GmSessionRunPersistence.Read(files.BasePath)!;
                    await pacedDispatch.StandardInput.WriteLineAsync("preparing");
                    pacedDispatch.StandardInput.Close();
                    var line = await pacedDispatch.StandardOutput.ReadLineAsync(helperBudget.Token);
                    await pacedDispatch.WaitForExitAsync(helperBudget.Token);
                    Assert.True(pacedDispatch.ExitCode == 0 && line != null, $"Native paced dispatch probe failed: {await pacedDispatchErrors!}");
                    await File.WriteAllTextAsync(Path.Combine(own, "paced-dispatch-observation.json"), line!);
                    var observation = JsonNode.Parse(line!)!;
                    Assert.Equal(9, observation["opens"]!.GetValue<int>());
                    Assert.Equal(9, observation["typedRefusals"]!.GetValue<int>());
                    Assert.Equal(0, observation["bodyCalls"]!.GetValue<int>());
                    Assert.Equal(3, observation["routes"]!.GetValue<int>());
                    Assert.Equal(priorDispatchHeartbeat, File.ReadAllBytes(files.ResolvePath(BrowserDaemonStatusPath)));
                    Assert.Equal(pending, File.ReadAllBytes(pendingPath));
                    Assert.Equal(exactMain, GmSessionRunPersistence.Read(files.BasePath));
                    Assert.False(File.Exists(files.ResolvePath("input/turn_request.json")));
                    pacedDispatchNativeDeferredVerified = true;
                }
                type.GetField("BeforeStatusPublication", flags)!.SetValue(host, (Func<Task>)(async () =>
                {
                    Interlocked.Increment(ref attempts);
                    entered.TrySetResult();
                    await release.Task;
                }));
                type.GetMethod("WriteStatusFile", flags)!.Invoke(host, null);
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
                var publisher = (Task)type.GetField("_statusPublisher", flags)!.GetValue(host)!;
                var beforeStatus = File.ReadAllBytes(files.ResolvePath("game_state/control/gm_bridge_status.json"));
                release.TrySetResult();
                var pinField = typeof(GmSessionRunCoordinator).GetField("_pins", flags)!;
                var watch = System.Diagnostics.Stopwatch.StartNew();
                while (!publisher.IsCompleted && (int)pinField.GetValue(owner)! != 1 && watch.Elapsed < TimeSpan.FromSeconds(3))
                    await Task.Delay(10);
                if (publisher.IsFaulted) publisherFailure = publisher.Exception!.GetBaseException();
                deferred = !publisher.IsCompleted && !owner.IsUncertain && (int)pinField.GetValue(owner)! == 1;
                retained = File.ReadAllBytes(pendingPath).SequenceEqual(pending) &&
                    File.ReadAllBytes(files.ResolvePath("game_state/control/gm_bridge_status.json")).SequenceEqual(beforeStatus) &&
                    !File.Exists(files.ResolvePath("input/turn_request.json"));
                if (!deferred) return false;
                var request = new TurnRequest
                {
                    SessionId = sessionId, RequestId = binding.ActionId, TurnNumber = 1,
                    PlayerAction = binding.Action, Timestamp = DateTime.UtcNow.ToString("O"), PreGeneratedDices1d20 = [3, 17],
                    ProgressionControl = new ProgressionControl { CurrentRealm = "Mortal World" }
                };
                var rollback=mode is 7 or 12 or 13?await InvokePrivateTaskResultAsync(engine,"CreatePreTurnBackup",binding.ActionId):null;
                await InvokePrivateTaskAsync(engine, "CreateCanonicalBaselineSnapshotAsync", request, rollback, "обработки хода", binding);
                var staged = await InvokePrivateAsync<PendingPlayerActionService.Staged>(engine, "PublishBrowserStagingAsync", binding,
                    JsonSerializer.Serialize(request, SharedJsonOptions.PrettyCamelCaseUnsafeRelaxed));
                if (mode is 12 or 13) stagedForFinalization = staged;
                type.GetMethod("WriteStatusFile", flags)!.Invoke(host, null);
                // The production status source periodically presents fresh DATA.
                // The fixture has no running Program timer; drive precisely that
                // source again after the original one-second backoff instead of
                // expecting the publisher to self-signal an early queued write.
                watch.Restart();
                while (!publisher.IsCompleted && (Volatile.Read(ref attempts) < 2 || (int)pinField.GetValue(owner)! != 1) &&
                    watch.Elapsed < TimeSpan.FromSeconds(5))
                {
                    await Task.Delay(TimeSpan.FromSeconds(1));
                    type.GetMethod("TryWritePeriodicStatus", flags)!.Invoke(host, null);
                }
                republished = !publisher.IsCompleted && !owner.IsUncertain && attempts >= 2 &&
                    !File.ReadAllBytes(files.ResolvePath("game_state/control/gm_bridge_status.json")).SequenceEqual(beforeStatus);
                if (daemon != null)
                {
                    var exactStaged = File.ReadAllBytes(pendingPath);
                    var exactRequest = File.ReadAllBytes(files.ResolvePath("input/turn_request.json"));
                    if (mode == 8)
                    {
                        // Independent physical holder in the fixture parent,
                        // not the native daemon/helper process or its Main scope.
                        FileStream? holder = null;
                        var acquire = Stopwatch.StartNew();
                        while (holder == null && acquire.Elapsed < TimeSpan.FromSeconds(4))
                        {
                            try { holder = new FileStream(files.CanonicalWriteLockPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None); }
                            catch (IOException ex) when (FileSystemManager.IsSupportedConstructorSharingFailure(ex))
                            { await Task.Delay(100, helperBudget.Token); }
                        }
                        Assert.NotNull(holder);
                        using (holder)
                        {
                            try { using var second = new FileStream(files.CanonicalWriteLockPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None); }
                            catch (IOException ex) when (FileSystemManager.IsSupportedConstructorSharingFailure(ex))
                            { stagedPhysicalHolderConfirmed = true; }
                            Assert.True(stagedPhysicalHolderConfirmed);
                            await daemon.StandardInput.WriteLineAsync("staged");
                            // The selected helper may own the opening gate
                            // directly or briefly queue behind another opener.
                            // Prove the native gate remains occupied across
                            // several separated observations before release.
                            var clock = Stopwatch.StartNew();
                            var consecutive = 0;
                            while (clock.Elapsed < TimeSpan.FromSeconds(12))
                            {
                                var remaining = TimeSpan.FromSeconds(12) - clock.Elapsed;
                                if (remaining <= TimeSpan.Zero) break;
                                await Task.Delay(remaining < TimeSpan.FromSeconds(1) ? remaining : TimeSpan.FromSeconds(1), helperBudget.Token);
                                if (clock.Elapsed >= TimeSpan.FromSeconds(12)) break;
                                try
                                {
                                    using var probe = new FileStream(files.CanonicalOpeningLockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                                    consecutive = 0;
                                }
                                catch (IOException ex) when (FileSystemManager.IsSupportedConstructorSharingFailure(ex))
                                {
                                    if (++consecutive >= 3) stagedOpeningGateHeldAcrossProbes = true;
                                }
                            }
                        }
                        await daemon.StandardInput.WriteLineAsync("released");
                    }
                    else await daemon.StandardInput.WriteLineAsync("staged");
                    daemon.StandardInput.Close();
                    var receiptLine = await daemon.StandardOutput.ReadLineAsync(helperBudget.Token);
                    await daemon.WaitForExitAsync(helperBudget.Token);
                    Assert.True(daemon.ExitCode == 0 && receiptLine != null,
                        $"Staged observer exit {daemon.ExitCode}; {await daemonErrors!}");
                    var receipt = JsonNode.Parse(receiptLine!)!;
                    Assert.Equal(binding.Generation, receipt["generation"]!.GetValue<string>());
                    Assert.Equal($"{sessionId}|{binding.ActionId}|1", receipt["turnKey"]!.GetValue<string>());
                    idleActualDeferredProbeCalls = receipt["deferredProbeCalls"]!.GetValue<int>();
                    idleActualProbeCallsAfterFreshHint = receipt["probeCallsAfterFreshHint"]!.GetValue<int>();
                    if (mode == 8)
                    {
                        stagedFirstObservationDeferred = receipt["firstObservationDeferred"]!.GetValue<bool>();
                        stagedFirstObservationMilliseconds = receipt["firstObservationMilliseconds"]!.GetValue<double>();
                    }
                    Assert.Equal(priorHeartbeat, File.ReadAllBytes(files.ResolvePath(BrowserDaemonStatusPath)));
                    Assert.Equal(exactStaged, File.ReadAllBytes(pendingPath));
                    Assert.Equal(exactRequest, File.ReadAllBytes(files.ResolvePath("input/turn_request.json")));
                    originalStagedObserved = true;
                }
                if (mode is 9 or 10 or 11)
                {
                    await factory.CheckStagedDaemonOriginalBoundaryAsync(files, engine, staged, owner!, mode, helperBudget.Token);
                    stagedRetirementVerified = mode == 9;
                    stagedCancellationVerified = mode == 10;
                    stagedForeignRefused = mode == 11;
                }
                if (mode == 3)
                {
                    await CheckDaemonTerminalHandoffAsync(root, configuration, files, engine, request, staged, helperBudget.Token);
                    terminalHandoffCharacterized = true;
                }
                if(mode==7)
                {
                    // Real host obtained its original remote Main access when
                    // staged was lawful. Pause before the opening turnstile
                    // (not while holding it), claim terminalProcessing with existing owner,
                    // then let that same GET reach the actual held preflight.
                    httpArmed=true;
                    webRead=webClient!.GetAsync("/api/session");
                    await httpBeforePhysical.Task.WaitAsync(helperBudget.Token);
                    var processing=await InvokePrivateAsync<PendingPlayerActionService.Staged>(engine,"ClaimBrowserTerminalAsync",staged);
                    var exactPhase=File.ReadAllBytes(pendingPath);
                    httpReleasePhysical.TrySetResult();
                    await Task.WhenAny(webRead,httpDeferred.Task,Task.Delay(4000,helperBudget.Token));
                    webPendingAtPhase=!webRead.IsCompleted;
                    Assert.Equal(exactPhase,File.ReadAllBytes(pendingPath));
                    var pendingManifest=await InvokePrivateTaskResultAsync(engine,"LoadPendingTurnSnapshotManifestAsync");
                    var originalSnapshot=await InvokePrivateTaskResultAsync(engine,"GetValidatedRollbackSnapshotAsync",pendingManifest);
                    await InvokePrivateTaskAsync(engine,"RestorePreTurnBackup",originalSnapshot);
                    InvokePrivate(engine,"CleanupBackup",originalSnapshot);
                    files.AllowBrowserOriginalCleanup();
                    files.DeleteFile("input/turn_request.json");
                    await InvokePrivateTaskAsync(engine,"CleanupPendingTurnSnapshotAsync");
                    var restoredSignal=JsonSerializer.Serialize(new
                    {
                        sessionId=request.SessionId,requestId=request.RequestId,turnNumber=request.TurnNumber,
                        timestamp=DateTime.UtcNow.ToString("O"),status="error",error="Original controlled terminal error."
                    });
                    await InvokePrivateTaskAsync(engine,"FinishRestoredBrowserActionAsync",processing,"originalTerminalErrorRestored",restoredSignal);
                }
                if (mode is 4 or 5 or 6 or 14)
                {
                    await CheckBrowserRepairWaitAsync(root, configuration, files, engine, engineInput, request, staged,
                        occupyRepairSource: mode == 5, retireBeforeReady: mode == 6, retireAfterRead: mode == 14);
                    repairWaitAdmitted = true;
                }
                return true;
            }

            try
            {
                await SessionOperationContext.RunParticipatingExpectedSessionAsync(files,binding.Generation,AtPreparingAsync);
                if (mode is 12 or 13)
                {
                    Assert.NotNull(stagedForFinalization);
                    var actual = stagedForFinalization!;
                    var originalPaths = new[] { PendingPlayerActionService.PendingPath, "input/turn_request.json",
                        "game_state/control/pending_turn_snapshot.json", PendingTurnSnapshotAuthority.AuthorityPath };
                    var before = originalPaths.ToDictionary(path => path, path => File.ReadAllBytes(files.ResolvePath(path)));
                    var savedMain = GmSessionRunPersistence.Read(files.BasePath)!;
                    var savedRequest = JsonSerializer.Deserialize<TurnRequest>(actual.RequestJson, SharedJsonOptions.PrettyCamelCaseUnsafeRelaxed)!;
                    var signal = JsonSerializer.Serialize(new { sessionId = savedRequest.SessionId, requestId = savedRequest.RequestId,
                        turnNumber = savedRequest.TurnNumber, timestamp = DateTime.UtcNow.ToString("O"), status = "success" });
                    var readyPath = files.ResolvePath("ready/turn_complete.json");
                    // Synthetic fixture terminal marker only. No game response or
                    // acceptance: the actual waiter owns the resulting inspection.
                    if (mode == 12) File.WriteAllText(readyPath, signal);
                    var originalConsole = AnsiConsole.Console;
                    using var consoleOutput = new StringWriter();
                    AnsiConsole.Console = AnsiConsole.Create(new AnsiConsoleSettings
                    { Ansi = AnsiSupport.No, Interactive = InteractionSupport.No, Out = new AnsiConsoleOutput(consoleOutput) });
                    Task<GameEngine.TerminalSignalWaitOutcome>? polling = null;
                    try
                    {
                        inspectionArmed = true;
                        using (ExecutionContext.SuppressFlow())
                            polling = Task.Run(() => InvokePrivateAsync<GameEngine.TerminalSignalWaitOutcome>(
                                engine, "WaitForTerminalSignalWithParticipationAsync", actual));
                        try
                        {
                            var cut = await Task.WhenAny(finalizationCloseEntered.Task, polling).WaitAsync(TimeSpan.FromSeconds(20));
                            Assert.Same(finalizationCloseEntered.Task, cut);
                            var clock = Stopwatch.StartNew();
                            await Task.WhenAny(polling, Task.Delay(TimeSpan.FromSeconds(14), helperBudget.Token));
                            finalizationHeldSeconds = clock.Elapsed.TotalSeconds;
                            inspectionCompletedBeforeRelease = polling.IsCompleted;
                        }
                        finally
                        {
                            // Freeze the observed first inspection at the
                            // held cut, before the external owner can release.
                            inspectionArmed = false;
                            if (finalizationHolder is { HasExited: false })
                            {
                                Volatile.Write(ref finalizationHolderWasReleased, true);
                                await finalizationHolder.StandardInput.WriteLineAsync("release");
                                await finalizationHolder.WaitForExitAsync(helperBudget.Token);
                                Assert.True(finalizationHolder.ExitCode == 0, await finalizationHolderErrors!);
                            }
                            // Actual render/waiter now observes a fresh Ready
                            // after the already established idle result closes.
                            if (mode == 13) File.WriteAllText(readyPath, signal);
                        }
                        GameEngine.TerminalSignalWaitOutcome? result = null;
                        try { result = await polling.WaitAsync(helperBudget.Token); }
                        catch (Exception failure) { finalizationInspectionFailure = failure.ToString(); }
                        var close = inspectedRemoteOwner?.TerminalClose;
                        originalInspectionCloseWaitVerified = result == GameEngine.TerminalSignalWaitOutcome.Completed &&
                            finalizationInspectionFailure == null && !inspectionCompletedBeforeRelease &&
                            finalizationHeldSeconds >= 13.8 && inspectionCount == 1 && finalizationCloseCount == 1 &&
                            exactClosingFrame && finalizationHeldOpenAttempts >= 2 && finalizationPrematureOpens == 0 &&
                            inspectedRemoteOwner?.CloseObserved == true && close is { Outcome: MainOperationOutcome.Completed, ClosingFailed: false } &&
                            close.Identity == owner!.Record!.Identity && originalPaths.All(path => before[path].AsSpan().SequenceEqual(File.ReadAllBytes(files.ResolvePath(path)))) &&
                            savedMain.AsSpan().SequenceEqual(GmSessionRunPersistence.Read(files.BasePath)) &&
                            File.ReadAllText(readyPath) == signal;
                    }
                    finally
                    {
                        if (polling is { IsCompleted: false })
                        {
                            engineInput.Enqueue(Key(ConsoleKey.Escape));
                            try { await polling.WaitAsync(TimeSpan.FromSeconds(10)); } catch { }
                        }
                        AnsiConsole.Console = originalConsole;
                    }
                }
                if(mode==7)
                {
                    using var response=await webRead!.WaitAsync(helperBudget.Token);
                    if(!webPendingAtPhase || !httpDeferred.Task.IsCompletedSuccessfully || response.StatusCode!=HttpStatusCode.OK)
                        throw new InvalidOperationException($"Remote late observation: pending={webPendingAtPhase}; deferral={httpDeferred.Task.IsCompletedSuccessfully}; HTTP {(int)response.StatusCode}.");
                    remoteHttpLateCharacterized=true;
                }
            }
            finally
            {
                if (daemon is { HasExited: false }) daemon.StandardInput.Close();
                if (pacedDispatch is { HasExited: false }) pacedDispatch.StandardInput.Close();
            }
        }
        catch (Exception failure) { operationFailure = failure; }
        finally
        {
            release.TrySetResult();
            httpReleasePhysical.TrySetResult();
            if (finalizationHolder != null)
            {
                if (!finalizationHolder.HasExited) { finalizationHolder.StandardInput.Close(); await finalizationHolder.WaitForExitAsync(); }
                finalizationHolder.Dispose();
            }
            if(webApp!=null)
            {
                webClient?.Dispose();
                try { await webApp.StopAsync(); await webApp.DisposeAsync(); }
                catch(Exception failure){cleanupFailure??=failure;}
            }
            // Fixture cleanup only: withhold original browser markers during original
            // native Stop, then restore exact bytes. This does not qualify game recovery.
            var paths = new[] { PendingPlayerActionService.PendingPath, "game_state/control/pending_turn_snapshot.json" };
            var saved = paths.Where(p => File.Exists(files.ResolvePath(p))).ToDictionary(p => p, p => File.ReadAllBytes(files.ResolvePath(p)));
            foreach (var path in saved.Keys) File.Delete(files.ResolvePath(path));
            try
            {
                await Call("StopShellAsync");
                stopped = owner?.Record?.Disposition == GmSessionRunDisposition.Stopped;
            }
            catch (Exception failure) { cleanupFailure = failure; }
            finally { foreach (var pair in saved) File.WriteAllBytes(files.ResolvePath(pair.Key), pair.Value); }
            if (type.GetField("_pty", flags)!.GetValue(host) is IOwnedTerminalSession terminal)
                physical = (await terminal.StopAndObserveAsync(CancellationToken.None)).CleanupComplete;
            else physical = stopped;
            await control.CancelAsync();
            await server.WaitAsync(TimeSpan.FromSeconds(5));
            try { ((IDisposable)host).Dispose(); }
            catch (Exception failure) { cleanupFailure ??= failure; }
            var settledPublisher = (Task)type.GetField("_statusPublisher", flags)!.GetValue(host)!;
            if (settledPublisher.IsFaulted) publisherFailure = settledPublisher.Exception!.GetBaseException();
            await File.WriteAllTextAsync(output, JsonSerializer.Serialize(new
            {
                Deferred = deferred, EvidenceRetained = retained, RepublishedAfterStage = republished, OriginalStopped = stopped,
                PhysicalCleanup = physical, DaemonBothCuts = daemonBothCuts, OptionalDaemonDeferred = optionalDaemonDeferred, OriginalStagedObserved = originalStagedObserved, IdleActualDeferredProbeCalls = idleActualDeferredProbeCalls,
                IdleActualProbeCallsAfterFreshHint = idleActualProbeCallsAfterFreshHint,
                PacedDispatchNativeDeferredVerified = pacedDispatchNativeDeferredVerified,
                StagedPhysicalHolderConfirmed = stagedPhysicalHolderConfirmed, StagedOpeningGateHeldAcrossProbes = stagedOpeningGateHeldAcrossProbes,
                StagedFirstObservationDeferred = stagedFirstObservationDeferred,
                StagedFirstObservationMilliseconds = stagedFirstObservationMilliseconds,
                StagedRetirementVerified = stagedRetirementVerified, StagedCancellationVerified = stagedCancellationVerified,
                StagedForeignRefused = stagedForeignRefused, TerminalHandoffCharacterized = terminalHandoffCharacterized, RepairWaitAdmitted = repairWaitAdmitted, RemoteHttpLateCharacterized = remoteHttpLateCharacterized, OriginalUncertain = owner?.IsUncertain, PublisherFailure = publisherFailure?.ToString(),
                OperationFailure = operationFailure?.ToString(), CleanupFailure = cleanupFailure?.ToString(), Attempts = attempts,
                OriginalInspectionCloseWaitVerified = originalInspectionCloseWaitVerified,
                InspectionCount = inspectionCount, FinalizationCloseCount = finalizationCloseCount,
                InspectionCompletedBeforeRelease = inspectionCompletedBeforeRelease, FinalizationHeldSeconds = finalizationHeldSeconds,
                FinalizationInspectionFailure = finalizationInspectionFailure, ClosingFrames = closingFrames,
                ExactClosingFrame = exactClosingFrame, FinalizationHeldOpenAttempts = finalizationHeldOpenAttempts,
                FinalizationPrematureOpens = finalizationPrematureOpens,
                Scope = "Actual GameEngine preparing claim and original NativeLineage Bridge status publisher; controlled pause, no Program/relay/model"
            }));
        }
    }

    // Independent real native helper, not a mocked Main grant or an
    // injected recovery authority. The only raw mutation is the explicit
    // test-owned foreign-slot case; it is restored after no-adoption proof.
    private async Task CheckStagedDaemonOriginalBoundaryAsync(FileSystemManager files, GameEngine engine,
        PendingPlayerActionService.Staged staged, GmSessionRunCoordinator owner, int mode, CancellationToken token)
    {
        var originalPending = File.ReadAllBytes(files.ResolvePath(PendingPlayerActionService.PendingPath));
        var originalRequest = File.ReadAllBytes(files.ResolvePath("input/turn_request.json"));
        var originalManifest = File.ReadAllBytes(files.ResolvePath("game_state/control/pending_turn_snapshot.json"));
        var originalAuthority = File.ReadAllBytes(files.ResolvePath(PendingTurnSnapshotAuthority.AuthorityPath));
        var originalMain = GmSessionRunPersistence.Read(files.BasePath)!;
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var sync = typeof(GmSessionRunCoordinator).GetField("_sync",flags)!.GetValue(owner)!;
        GmSessionRunCoordinator.RemotePin[] Pins()
        {
            lock(sync)
                return ((Dictionary<string,GmSessionRunCoordinator.RemotePin>)typeof(GmSessionRunCoordinator)
                    .GetField("_remotePins",flags)!.GetValue(owner)!).Values.ToArray();
        }
        var originalPins = Pins().Select(pin=>pin.PinId).ToHashSet(StringComparer.Ordinal);
        var beforeGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gateHookCalls = 0;
        var independent = new FileSystemManager(files.BasePath,NullLogger<FileSystemManager>.Instance,
            PhysicalLoadTransactionOperations.Instance,new FileSystemManagerHooks
            {
                BeforeCanonicalOpeningGateAsync=async()=>{
                    if(Interlocked.Increment(ref gateHookCalls)!=1)return;
                    beforeGate.TrySetResult();
                    if(mode!=10)await allowGate.Task.WaitAsync(token);
                }
            });
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        using var output = new MemoryStream();
        FileStream? holder = null;
        Task<int>? observer = null;
        byte[]? foreign = null;
        try
        {
            if(mode==10)
            {
                var clock=Stopwatch.StartNew();
                while(holder==null && clock.Elapsed<TimeSpan.FromSeconds(4))
                {
                    try { holder=new FileStream(files.CanonicalWriteLockPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None); }
                    catch(IOException ex) when(FileSystemManager.IsSupportedConstructorSharingFailure(ex))
                    { await Task.Delay(100,token); }
                }
                Assert.NotNull(holder);
                var sharing=Assert.ThrowsAny<IOException>(()=>{using var denied=new FileStream(files.CanonicalWriteLockPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None);});
                Assert.True(FileSystemManager.IsSupportedConstructorSharingFailure(sharing));
            }
            using(ExecutionContext.SuppressFlow())
                observer=Task.Run(()=>GmMainParticipatingControl.RunIdleObservationAsync(independent,output,
                    MainOperationReader.CreatePreAdmissionWaitPulse(output),cancellation.Token));
            await beforeGate.Task.WaitAsync(TimeSpan.FromSeconds(8),token);
            // Only the separately started helper has a new Active remote
            // original at the before-opening-gate cut.
            var pin=Assert.Single(Pins().Where(pin=>!originalPins.Contains(pin.PinId) && pin.State==MainOperationState.Active));
            Assert.Equal(staged.Binding.Generation,pin.Identity.GenerationId);
            var expectedPending=originalPending;
            if(mode==9)
            {
                var processing=await InvokePrivateAsync<PendingPlayerActionService.Staged>(engine,"ClaimBrowserTerminalAsync",staged);
                expectedPending=File.ReadAllBytes(files.ResolvePath(PendingPlayerActionService.PendingPath));
                Assert.Equal(processing.Json,Encoding.UTF8.GetString(expectedPending).TrimStart('\uFEFF'));
            }
            else if(mode==11)
            {
                // A valid queued shape belonging to another input, not the
                // selected original's staged tuple. It must never be adopted.
                var replacement=new JsonObject
                {
                    ["schemaVersion"]=1,["actionId"]=Guid.NewGuid().ToString("N"),
                    ["sessionGeneration"]=staged.Binding.Generation,["status"]="queued",
                    ["playerAction"]="Another test-owned action.",["source"]="browser-composer",
                    ["submittedAtUtc"]=DateTime.UtcNow.ToString("O")
                };
                foreign=Encoding.UTF8.GetBytes(replacement.ToJsonString());
                File.WriteAllBytes(files.ResolvePath(PendingPlayerActionService.PendingPath),foreign);
                expectedPending=foreign;
            }
            else
            {
                // Confirm the actual required original owns the turnstile
                // while the distinct canonical descriptor is still held.
                var waiting=Stopwatch.StartNew();var consecutive=0;
                while(waiting.Elapsed<TimeSpan.FromSeconds(8) && consecutive<2)
                {
                    await Task.Delay(500,token);
                    try {using var gate=new FileStream(files.CanonicalOpeningLockPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None);consecutive=0;}
                    catch(IOException e) when(FileSystemManager.IsSupportedConstructorSharingFailure(e)){consecutive++;}
                }
                Assert.True(consecutive>=2 && !observer.IsCompleted,"Selected helper did not reach the real original physical wait.");
                cancellation.Cancel();
            }
            allowGate.TrySetResult();
            Exception? failure=null;int? exit=null;
            try{exit=await observer.WaitAsync(TimeSpan.FromSeconds(12),token);}
            catch(Exception ex){failure=ex;}
            Assert.True(observer.IsCompleted);
            var retired=Assert.Single(Pins().Where(value=>value.PinId==pin.PinId));
            Assert.Equal(MainOperationState.ClosedObserved,retired.State);
            var close=Assert.IsType<MainOperationClose>(typeof(GmSessionRunCoordinator.RemotePin)
                .GetField("_close",flags)!.GetValue(retired));
            Assert.Equal(pin.PinId,close.PinId);Assert.Equal(pin.CloseId,close.CloseId);
            Assert.Equal(pin.OperationId,close.OperationId);Assert.Equal(pin.Identity,close.Identity);
            Assert.False(close.ClosingFailed);Assert.False(owner.IsUncertain);
            var rows=Encoding.UTF8.GetString(output.ToArray()).Split('\n',StringSplitOptions.RemoveEmptyEntries)
                .Select(line=>JsonNode.Parse(line)!.AsObject()).ToArray();
            if(mode==9)
            {
                Assert.Null(failure);Assert.Equal(0,exit);
                Assert.Equal(MainOperationOutcome.Cancelled,close.Outcome);
                var final=Assert.Single(rows.Where(row=>row["state"]?.GetValue<string>()=="idle-deferred"));
                Assert.True(final["closeObserved"]!.GetValue<bool>());Assert.Null(final["observation"]);
                var returnedClose=JsonSerializer.Deserialize<MainOperationClose>(final["terminalClose"]!.ToJsonString(),MainOperationReader.Json);
                Assert.Equal(close,returnedClose);
                Assert.All(rows.Where(row=>!ReferenceEquals(row,final)),row=>
                    Assert.Contains(row["state"]!.GetValue<string>(),new[]{"current-generation-wait","pre-admission-wait"}));
            }
            else
            {
                if(mode==10)Assert.IsAssignableFrom<OperationCanceledException>(failure);
                else Assert.IsType<InvalidDataException>(failure);
                Assert.False(failure!.Data.Contains("MainOperationCloseFailure"));
                Assert.Equal(MainOperationOutcome.Failed,close.Outcome);
                Assert.All(rows,row=>Assert.Contains(row["state"]!.GetValue<string>(),new[]{"current-generation-wait","pre-admission-wait"}));
                if(mode==10)
                {
                    // Cancellation must release the original waiter before
                    // the unrelated holder is released, not kill that holder.
                    using var releasedGate=new FileStream(files.CanonicalOpeningLockPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
                    var sharing=Assert.ThrowsAny<IOException>(()=>{using var denied=new FileStream(files.CanonicalWriteLockPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None);});
                Assert.True(FileSystemManager.IsSupportedConstructorSharingFailure(sharing));
                }
            }
            Assert.Equal(expectedPending,File.ReadAllBytes(files.ResolvePath(PendingPlayerActionService.PendingPath)));
            Assert.Equal(originalRequest,File.ReadAllBytes(files.ResolvePath("input/turn_request.json")));
            Assert.Equal(originalManifest,File.ReadAllBytes(files.ResolvePath("game_state/control/pending_turn_snapshot.json")));
            Assert.Equal(originalAuthority,File.ReadAllBytes(files.ResolvePath(PendingTurnSnapshotAuthority.AuthorityPath)));
            Assert.Equal(originalMain,GmSessionRunPersistence.Read(files.BasePath));
            _directGachaOutput?.WriteLine($"Actual staged boundary {mode}: exact close {close.Outcome}, data rows {rows.Length}.");
        }
        finally
        {
            allowGate.TrySetResult();
            cancellation.Cancel();
            holder?.Dispose();
            if(observer is { IsCompleted:false })
                try {await observer.WaitAsync(TimeSpan.FromSeconds(5));} catch { /* preserve original test failure */ }
            if(foreign!=null && observer is { IsCompleted:true })
                File.WriteAllBytes(files.ResolvePath(PendingPlayerActionService.PendingPath),originalPending);
        }
    }

    private const string BrowserDaemonStatusPath = "game_state/control/gm_daemon_status.json";
    private static byte[] PriorBrowserDaemonStatus => "{\"status\":\"running\",\"heartbeat\":1}\n"u8.ToArray();

    private static Process StartPacedDispatchProbe(string root, string configuration, string own)
    {
        // Actual Linux guard, original native Main and shipping helper. Only
        // the monotonic clock and forbidden core leaves are deterministic.
        var script = Path.Combine(own, "paced-dispatch-probe.ps1");
        File.WriteAllText(script, """
            param([string]$ClientRoot,[string]$AssemblyPath,[string]$Root)
            $ErrorActionPreference = 'Stop'
            . (Join-Path $ClientRoot 'Launcher/gm_main_operation.ps1')
            . (Join-Path $ClientRoot 'Launcher/gm_daemon_instance.ps1')
            function Get-GmParticipatingAssembly { return $AssemblyPath }
            $GameSessionPath = Join-Path $Root 'game_session'
            $ControlDir = Join-Path $GameSessionPath 'game_state/control'
            $DaemonStatusFile = Join-Path $ControlDir 'gm_daemon_status.json'
            $TurnTimeout = 60
            $script:StartTime = [DateTime]::UtcNow
            $script:LinuxDaemonGuard = $null
            $script:GmRepairDispatchDeferredWait = $null
            $script:GmQteDispatchDeferredWait = $null
            $script:GmTerminalDispatchDeferredWait = $null
            $script:ActiveValidationRepairWatch = $null
            $path = Join-Path $ClientRoot 'game_master_daemon.ps1'
            $tokens = $null; $parseErrors = $null
            $ast = [System.Management.Automation.Language.Parser]::ParseFile($path,[ref]$tokens,[ref]$parseErrors)
            if ($parseErrors.Count) { throw 'Daemon source cannot be parsed.' }
            foreach ($name in @('Process-QteEffectResolutionRequest','Process-TerminalProtocolFailureRequest','Process-RepairRequest')) {
                $definition = $ast.Find({param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -ceq $name}, $false)
                if (!$definition) { throw "Missing daemon dispatch function: $name" }
                . ([scriptblock]::Create($definition.Extent.Text))
            }
            function Process-QteEffectResolutionRequestCore { param($RequestPath); $script:bodyCalls++; throw 'QTE body admitted during real preparing.' }
            function Process-TerminalProtocolFailureRequestCore { param($FailurePath); $script:bodyCalls++; throw 'Terminal body admitted during real preparing.' }
            function Process-RepairRequestCore { param($RepairPath); $script:bodyCalls++; throw 'Repair body admitted during real preparing.' }
            try {
                Start-LinuxGmDaemonInstance
                [Console]::WriteLine('startup')
                if ([Console]::ReadLine() -cne 'preparing') { throw 'Real preparing signal missing.' }
                $script:actualOpen = (Get-Command Open-GmParticipatingOperation -CommandType Function).ScriptBlock
                $script:clock = 0L
                $script:bodyCalls = 0
                $script:opens = @{qte=0;terminal=0;repair=0}
                $script:typed = @{qte=0;terminal=0;repair=0}
                function Get-GmContentionClockMilliseconds { return $script:clock }
                function Open-GmParticipatingOperation {
                    param([string]$SessionPath,[switch]$IdleHeartbeat,[switch]$LegacyReadiness,[switch]$RepairWait)
                    if ($IdleHeartbeat -or $LegacyReadiness -or ($RepairWait.IsPresent -ne ($script:route -ceq 'repair'))) { throw 'Dispatch requested wrong participating role.' }
                    $script:opens[$script:route]++
                    try {
                        & $script:actualOpen -SessionPath $SessionPath -RepairWait:$RepairWait
                    } catch {
                        if (Test-GmBrowserPhaseDeferral $_) { $script:typed[$script:route]++ }
                        throw
                    }
                }
                foreach ($tick in @(0L,500L,999L,1000L,1001L,2999L,3000L)) {
                    $script:clock = $tick
                    foreach ($route in @('qte','terminal','repair')) {
                        $script:route = $route
                        switch ($route) {
                            'qte' { Process-QteEffectResolutionRequest -RequestPath (Join-Path $GameSessionPath 'input/qte_effect_resolution_request.json') }
                            'terminal' { Process-TerminalProtocolFailureRequest -FailurePath (Join-Path $ControlDir 'terminal_protocol_failure_request.json') }
                            'repair' { Process-RepairRequest -RepairPath (Join-Path $ControlDir 'validation_repair_request.json') }
                        }
                        $count = if ($tick -lt 1000L) { 1 } elseif ($tick -lt 3000L) { 2 } else { 3 }
                        if ($script:opens[$route] -ne $count -or $script:typed[$route] -ne $count -or $script:bodyCalls -ne 0) {
                            throw "Wrong actual paced no-body opening: $route at $tick."
                        }
                    }
                }
                $script:LinuxDaemonGuard.Validate()
                [Console]::WriteLine((@{opens=[int](($script:opens.Values | Measure-Object -Sum).Sum);typedRefusals=[int](($script:typed.Values | Measure-Object -Sum).Sum);bodyCalls=$script:bodyCalls;routes=$script:opens.Count;byRoute=$script:opens;typedByRoute=$script:typed} | ConvertTo-Json -Compress))
            } finally {
                if ($script:LinuxDaemonGuard) { $script:LinuxDaemonGuard.Dispose() }
            }
            """);
        var clientRoot = Path.Combine(TestRepoPaths.RepoRoot, "BookOfEternityClient");
        var assembly = Path.Combine(clientRoot, "bin", configuration, "net8.0", "BookOfEternityClient.dll");
        var start = new ProcessStartInfo("pwsh")
        {
            UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var arg in new[] { "-NoLogo", "-NoProfile", "-File", script, clientRoot, assembly, root })
            start.ArgumentList.Add(arg);
        return Process.Start(start)!;
    }

    private static Process StartIdleDaemonProbe(string root, string configuration, string own, bool heldMode = false)
    {
        // Invoke the shipping PowerShell functions, including the singleton
        // bootstrap. Feed the same prior idle result the daemon loop already
        // received on queued, then signal only once preparing actually exists.
        var script = Path.Combine(own, "idle-daemon-probe.ps1");
        File.WriteAllText(script, """
            param([string]$ClientRoot,[string]$AssemblyPath,[string]$Root,[string]$HeldMode)
            $ErrorActionPreference = 'Stop'
            . (Join-Path $ClientRoot 'Launcher/gm_main_operation.ps1')
            . (Join-Path $ClientRoot 'Launcher/gm_daemon_instance.ps1')
            function Get-GmParticipatingAssembly { return $AssemblyPath }
            $GameSessionPath = Join-Path $Root 'game_session'
            $ControlDir = Join-Path $GameSessionPath 'game_state/control'
            $DaemonStatusFile = Join-Path $ControlDir 'gm_daemon_status.json'
            $TurnTimeout = 60
            $script:StartTime = [DateTime]::UtcNow
            $script:DaemonLastHeartbeatUtc = [DateTime]::MinValue
            $script:TurnCount = 0
            $script:ErrorCount = 0
            $script:LinuxDaemonGuard = $null
            $path = Join-Path $ClientRoot 'game_master_daemon.ps1'
            $tokens = $null; $parseErrors = $null
            $ast = [System.Management.Automation.Language.Parser]::ParseFile($path,[ref]$tokens,[ref]$parseErrors)
            if ($parseErrors.Count -ne 0) { throw 'Daemon source cannot be parsed.' }
            foreach ($name in @('Write-DaemonStatus','Update-DaemonHeartbeat')) {
                $definition = $ast.Find({param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -ceq $name}, $false)
                if (!$definition) { throw "Missing daemon function: $name" }
                . ([scriptblock]::Create($definition.Extent.Text))
            }
            # Extract the actual idle-poll assignment from the shipping main
            # loop, not a parallel implementation of its wait policy.
            $polls = @($ast.FindAll({param($n) $n -is [System.Management.Automation.Language.AssignmentStatementAst] -and
                $n.Left.Extent.Text -ceq '$idleObservation' -and $n.Right.Extent.Text -match 'Read-Gm.*IdleObservation'}, $true))
            if ($polls.Count -ne 1) { throw 'Original daemon idle poll assignment is not unique.' }
            $idlePoll = [scriptblock]::Create($polls[0].Extent.Text)
            try {
                Start-LinuxGmDaemonInstance
                $prior = Read-GmIdleObservation -SessionPath $GameSessionPath
                if ($prior.deferred -or !$prior.statusExists -or $prior.hasPending) { throw 'Queued observation not reached.' }
                $script:TurnCount = 17
                Update-DaemonHeartbeat $prior
                if ($script:DaemonLastHeartbeatUtc -eq [DateTime]::MinValue) { throw 'Queued heartbeat did not publish.' }
                $script:DaemonLastHeartbeatUtc = [DateTime]::MinValue
                [Console]::WriteLine('startup')
                if ([Console]::ReadLine() -cne 'preparing') { throw 'Preparing signal unavailable.' }
                $script:TurnCount = 18
                Update-DaemonHeartbeat $prior
                if ($script:DaemonLastHeartbeatUtc -ne [DateTime]::MinValue) { throw 'Deferred heartbeat marked as published.' }
                # The actual original C# helper still performs its native
                # before-Main refusal each time called. Only the clock is
                # deterministic so the complete pacing schedule is cheap.
                $script:originalIdleProbe = ${function:Read-GmIdleObservation}
                $script:actualProbeCalls = 0
                $script:testIdleClock = 0L
                $script:GmIdleDeferredWait = $null
                function Get-GmContentionClockMilliseconds { return $script:testIdleClock }
                function Read-GmIdleObservation {
                    param([string]$SessionPath)
                    $script:actualProbeCalls++
                    & $script:originalIdleProbe -SessionPath $SessionPath
                }
                $daemonWorkHint = $false
                $pendingPathHint = $false
                foreach ($tick in @(0L,500L,999L,1000L,1001L,2999L,3000L)) {
                    $script:testIdleClock = $tick
                    . $idlePoll
                    if (!$idleObservation.deferred -or @($idleObservation.PSObject.Properties).Count -ne 1) {
                        throw 'Preparing poll did not defer before observation.'
                    }
                }
                if ($HeldMode -ceq 'true') {
                    # Spend the sole generic hint in the still-preparing phase.
                    # A later actual pending-path edge must not be delayed by it.
                    $script:testIdleClock = 3001L
                    $daemonWorkHint = $true
                    . $idlePoll
                    if (!$idleObservation.deferred -or @($idleObservation.PSObject.Properties).Count -ne 1) {
                        throw 'Early generic hint did not reach the exact real preparing deferral.'
                    }
                }
                $deferredProbeCalls = $script:actualProbeCalls
                $stale = [pscustomobject]@{deferred=$false;statusExists=$true;generation=[guid]::NewGuid().ToString('N')}
                $staleFailure = $null
                try { Update-DaemonHeartbeat $stale } catch { $staleFailure = $_.Exception }
                if (!$staleFailure -or $staleFailure.InnerException.GetType().Name -cne 'BrowserOriginalPhaseRefusal') {
                    throw 'A stale observed generation was mistaken for an optional deferral.'
                }
                $script:LinuxDaemonGuard.Validate()
                [Console]::WriteLine('continued-after-deferral')
                if ([Console]::ReadLine() -cne 'staged') { throw 'Staged signal unavailable.' }
                $script:testIdleClock = if ($HeldMode -ceq 'true') { 3002L } else { 3001L }
                $daemonWorkHint = $HeldMode -cne 'true'
                $pendingPathHint = $HeldMode -ceq 'true'
                $firstClock = [Diagnostics.Stopwatch]::StartNew()
                . $idlePoll
                $firstDeferred = $idleObservation.deferred
                $firstMilliseconds = $firstClock.Elapsed.TotalMilliseconds
                $firstCalls = $script:actualProbeCalls
                $staged = $idleObservation
                if ($HeldMode -ceq 'true') {
                    if ([Console]::ReadLine() -cne 'released') { throw 'Fixture holder release unavailable.' }
                    # RED can still settle the test owner normally with a
                    # separately labelled post-release read. It never changes
                    # the measured first result or executes the turn.
                    if ($firstDeferred) {
                        $settleUntil = [DateTime]::UtcNow.AddSeconds(5)
                        do {
                            $staged = Read-GmIdleObservation -SessionPath $GameSessionPath
                            if (!$staged.deferred) { break }
                            Start-Sleep -Milliseconds 200
                        } while ([DateTime]::UtcNow -lt $settleUntil)
                    }
                }
                if ($staged.deferred -or !$staged.hasPending -or !$staged.statusExists) { throw 'Staged request observation unavailable.' }
                # The exact selected pending turn is real work, not an idle
                # heartbeat. Mirror normal Process-Turn's owner revalidation.
                if (!$staged.turnKey -or !$staged.ownerIdentity -or $staged.generation -cne $staged.ownerIdentity.generationId) {
                    throw 'Staged original identity is missing.'
                }
                Invoke-GmParticipatingConsumer $GameSessionPath {
                    foreach ($key in @('rootKey','runId','epoch','hostInstanceId','backend','bootId','generationId')) {
                        if ($global:BoeMainOperationContext.originalClose.identity.$key -cne $staged.ownerIdentity.$key) {
                            throw 'Staged original owner changed.'
                        }
                    }
                    if (!(Test-GmDaemonPath (Join-Path $GameSessionPath 'input/turn_request.json'))) { throw 'Staged turn bootstrap did not reach an admitted request.' }
                }
                $staged | Add-Member -NotePropertyName deferredProbeCalls -NotePropertyValue $deferredProbeCalls
                $staged | Add-Member -NotePropertyName probeCallsAfterFreshHint -NotePropertyValue $firstCalls
                $staged | Add-Member -NotePropertyName firstObservationDeferred -NotePropertyValue $firstDeferred
                $staged | Add-Member -NotePropertyName firstObservationMilliseconds -NotePropertyValue $firstMilliseconds
                [Console]::WriteLine(($staged | ConvertTo-Json -Compress))
            } finally {
                if ($script:LinuxDaemonGuard) { $script:LinuxDaemonGuard.Dispose() }
            }
            """);
        var clientRoot = Path.Combine(TestRepoPaths.RepoRoot, "BookOfEternityClient");
        var assembly = Path.Combine(clientRoot, "bin", configuration, "net8.0", "BookOfEternityClient.dll");
        var start = new ProcessStartInfo("pwsh")
        {
            UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var arg in new[] { "-NoLogo", "-NoProfile", "-File", script, clientRoot, assembly, root, heldMode ? "true" : "false" })
            start.ArgumentList.Add(arg);
        return Process.Start(start)!;
    }

    private static Process StartBrowserHeartbeatHelper(string root, string configuration, bool repairWait = false)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.GetEnvironmentVariable("DOTNET_ROOT")!, "dotnet"))
        {
            UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var arg in new[] { Path.Combine(TestRepoPaths.RepoRoot,
                     "BookOfEternityClient/bin", configuration, "net8.0", "BookOfEternityClient.dll"),
                     "--gm-main-operation", "--root", root })
            start.ArgumentList.Add(arg);
        if (repairWait) start.ArgumentList.Add("--repair-wait");
        // Diagnostics are test evidence, never a production classification.
        var nonce = Guid.NewGuid().ToString("N");
        start.Environment["BOE_MAIN_STOP_DIAGNOSTIC_NONCE"] = nonce;
        // A genuine helper has its own nonce. Preserve its external trace
        // separately when the owned fixture requested external diagnostics.
        // Otherwise the parent's nonce marker correctly rejects its records.
        if (repairWait && OperatingSystem.IsLinux() &&
            Environment.GetEnvironmentVariable("BOE_TEST_CANONICAL_LEASE_TRACE_ROUTE") == "external" &&
            Environment.GetEnvironmentVariable("BOE_TEST_CANONICAL_LEASE_TRACE_DIR") is { } trace &&
            Path.IsPathFullyQualified(trace) &&
            Environment.GetEnvironmentVariable("BOE_MAIN_STOP_DIAGNOSTIC_NONCE") is { } parentNonce &&
            Guid.TryParseExact(parentNonce, "N", out _) &&
            File.ReadAllText(Path.Combine(trace, "owner-nonce")) == parentNonce)
        {
            var helperTrace = Path.Combine(trace, "repair-helper-" + nonce);
            Directory.CreateDirectory(helperTrace, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            var ownerNonce = Path.Combine(helperTrace, "owner-nonce");
            File.WriteAllText(ownerNonce, nonce);
            File.SetUnixFileMode(ownerNonce, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            start.Environment["BOE_TEST_CANONICAL_LEASE_TRACE_DIR"] = helperTrace;
        }
        return Process.Start(start)!;
    }

    private static async Task<JsonNode> ReadHeartbeatReplyAsync(Process process, CancellationToken token) =>
        JsonNode.Parse(await process.StandardOutput.ReadLineAsync(token) ??
            throw new IOException("Participating helper reached EOF before reply."))!;

    private static async Task CheckDaemonBrowserPhaseCutsAsync(string root, string configuration, FileSystemManager files,
        Process alreadyAdmitted, Task<string> errors, JsonNode original, byte[] pending, CancellationToken token)
    {
        var canonical = files.ResolvePath(BrowserDaemonStatusPath);
        Assert.Equal(PriorBrowserDaemonStatus, await File.ReadAllBytesAsync(canonical, token));
        Assert.Equal("preparing", JsonNode.Parse(Encoding.UTF8.GetString(pending).TrimStart('\uFEFF'))!["status"]!.GetValue<string>());
        var refusal = await WriteBrowserHeartbeatFrameAsync(alreadyAdmitted, 2,
            "{\"status\":\"running\",\"heartbeat\":2}\n"u8.ToArray(), token);
        Assert.False(refusal["ok"]!.GetValue<bool>());
        Assert.Null(refusal["publicationDisposition"]);
        Assert.Equal(PriorBrowserDaemonStatus, await File.ReadAllBytesAsync(canonical, token));

        // The precise same action/generation is still not terminalProcessing
        // at this cut. A scoped fixed metadata read must refuse without handoff.
        var preparing = JsonNode.Parse(Encoding.UTF8.GetString(pending).TrimStart('\uFEFF'))!;
        var progressBytes = JsonSerializer.SerializeToUtf8Bytes(new
        {
            action = "terminal-progress",
            terminalWait = new
            {
                actionId = preparing["actionId"]!.GetValue<string>(),
                generation = preparing["sessionGeneration"]!.GetValue<string>()
            }
        });
        var progressTransfer = Guid.NewGuid().ToString("N");
        await alreadyAdmitted.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new
        {
            sequence = 3, action = "daemon-request-begin", transfer = progressTransfer,
            length = progressBytes.Length, hash = Convert.ToHexString(SHA256.HashData(progressBytes)).ToLowerInvariant()
        }));
        await alreadyAdmitted.StandardInput.FlushAsync(token);
        Assert.True((await ReadHeartbeatReplyAsync(alreadyAdmitted, token))["ok"]!.GetValue<bool>());
        await alreadyAdmitted.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new
        {
            sequence = 4, action = "daemon-request-chunk", transfer = progressTransfer, offset = 0,
            bytes = Convert.ToBase64String(progressBytes)
        }));
        await alreadyAdmitted.StandardInput.FlushAsync(token);
        Assert.True((await ReadHeartbeatReplyAsync(alreadyAdmitted, token))["ok"]!.GetValue<bool>());
        await alreadyAdmitted.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new
        {
            sequence = 5, action = "daemon-request-end", transfer = progressTransfer
        }));
        await alreadyAdmitted.StandardInput.FlushAsync(token);
        var progressRefusal = await ReadHeartbeatReplyAsync(alreadyAdmitted, token);
        Assert.False(progressRefusal["ok"]!.GetValue<bool>());
        Assert.True(progressRefusal["daemonReadRefused"]!.GetValue<bool>());
        Assert.Null(progressRefusal["terminalProcessingHandoff"]);
        Assert.Null(progressRefusal["publicationDisposition"]);
        Assert.Null(progressRefusal["length"]);

        await alreadyAdmitted.StandardInput.WriteLineAsync("""{"sequence":6,"action":"close","outcome":1}""");
        await alreadyAdmitted.StandardInput.FlushAsync(token);
        var reply = await ReadHeartbeatReplyAsync(alreadyAdmitted, token);
        var close = reply["terminalClose"]!;
        Assert.True(reply["closeObserved"]!.GetValue<bool>());
        Assert.False(reply["continuationFailed"]!.GetValue<bool>());
        Assert.Equal(1, close["outcome"]!.GetValue<int>());
        Assert.False(close["closingFailed"]!.GetValue<bool>());
        foreach (var field in new[] { "pinId", "closeId", "operationId", "identity" })
            Assert.True(JsonNode.DeepEquals(original[field], close[field]), "Mismatched original close " + field);
        alreadyAdmitted.StandardInput.Close();
        await alreadyAdmitted.WaitForExitAsync(token);
        Assert.Equal(0, alreadyAdmitted.ExitCode);
        var priorDiagnostics=await errors.WaitAsync(token);
        AssertTypedDaemonRefusal(priorDiagnostics, stage: "command", sequence: 2);
        AssertTypedDaemonRefusal(priorDiagnostics, stage: "command", sequence: 5);

        using var newHelper = StartBrowserHeartbeatHelper(root, configuration);
        newHelper.StandardInput.Close();
        var earlyError = newHelper.StandardError.ReadToEndAsync(token);
        var earlyOutput = newHelper.StandardOutput.ReadToEndAsync(token);
        await newHelper.WaitForExitAsync(token);
        // The current pre-effect admission protocol reports a positively
        // settled deferral, not a failed/admitted command. Keep the typed
        // refusal diagnostic and demand exactly the three-field frame (no
        // Ready grant, operation projection, or mutation authority).
        var earlyFrame = (await earlyOutput).TrimEnd('\r', '\n');
        Assert.Equal(0, newHelper.ExitCode);
        using (var early = JsonDocument.Parse(earlyFrame))
        {
            Assert.False(early.RootElement.GetProperty("ok").GetBoolean());
            Assert.Equal("browser-phase-deferred", early.RootElement.GetProperty("state").GetString());
            Assert.Equal(0, early.RootElement.GetProperty("sequence").GetInt32());
            Assert.Equal(3, early.RootElement.EnumerateObject().Count());
        }
        AssertTypedDaemonRefusal(await earlyError, stage: "participating-body-or-finalization", sequence: 0);

        Assert.Equal(PriorBrowserDaemonStatus, await File.ReadAllBytesAsync(canonical, token));
        Assert.Equal(pending, await File.ReadAllBytesAsync(files.ResolvePath(PendingPlayerActionService.PendingPath), token));
        Assert.False(File.Exists(files.ResolvePath("input/turn_request.json")));
    }

    private static async Task CheckDaemonTerminalHandoffAsync(string root, string configuration, FileSystemManager files,
        GameEngine engine, TurnRequest request, PendingPlayerActionService.Staged staged, CancellationToken token)
    {
        const string readyPath = "ready/turn_complete.json";
        const string requestPath = "input/turn_request.json";
        var signal = JsonSerializer.Serialize(new { request.SessionId, request.RequestId, request.TurnNumber, status = "success" },
            SharedJsonOptions.PrettyCamelCaseUnsafeRelaxed);
        await files.WriteFileAtomicAsync(readyPath, signal);
        var originalSignal = await File.ReadAllBytesAsync(files.ResolvePath(readyPath), token);
        var originalRequest = await File.ReadAllBytesAsync(files.ResolvePath(requestPath), token);
        var statusPath = files.ResolvePath(BrowserDaemonStatusPath);
        var originalStatus = File.Exists(statusPath) ? await File.ReadAllBytesAsync(statusPath, token) : null;
        using var daemon = StartBrowserHeartbeatHelper(root, configuration);
        var errors = daemon.StandardError.ReadToEndAsync();
        var readiness = await ReadHeartbeatReplyAsync(daemon, token);
        Assert.True(readiness["ok"]!.GetValue<bool>());
        var projection = readiness["originalClose"]!;
        long sequence = 0;
        async Task<JsonNode> FrameAsync(Dictionary<string, object?> frame)
        {
            frame.Add("sequence", ++sequence);
            await daemon.StandardInput.WriteLineAsync(JsonSerializer.Serialize(frame));
            await daemon.StandardInput.FlushAsync(token);
            var reply = await ReadHeartbeatReplyAsync(daemon, token);
            Assert.Equal(sequence, reply["sequence"]!.GetValue<long>());
            return reply;
        }
        async Task<(JsonNode Reply, string Transfer)> SnapshotAsync(string relative, object? batch = null)
        {
            var transfer = Guid.NewGuid().ToString("N");
            var bytes = JsonSerializer.SerializeToUtf8Bytes(batch ?? new { action = "snapshot", paths = new[] { relative } });
            var begin = await FrameAsync(new() { ["action"] = "daemon-request-begin", ["transfer"] = transfer,
                ["length"] = bytes.Length, ["hash"] = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant() });
            Assert.True(begin["ok"]!.GetValue<bool>(), begin.ToJsonString());
            var chunk = await FrameAsync(new() { ["action"] = "daemon-request-chunk", ["transfer"] = transfer,
                ["offset"] = 0, ["bytes"] = Convert.ToBase64String(bytes) });
            Assert.True(chunk["ok"]!.GetValue<bool>(), chunk.ToJsonString());
            return (await FrameAsync(new() { ["action"] = "daemon-request-end", ["transfer"] = transfer }), transfer);
        }
        var (header, transfer) = await SnapshotAsync(readyPath);
        Assert.True(header["ok"]!.GetValue<bool>(), header.ToJsonString());
        var chunkReply = await FrameAsync(new() { ["action"] = "daemon-response-chunk", ["transfer"] = transfer, ["offset"] = 0 });
        Assert.True(chunkReply["ok"]!.GetValue<bool>() && chunkReply["complete"]!.GetValue<bool>());
        var snapshot = JsonNode.Parse(Convert.FromBase64String(chunkReply["bytes"]!.GetValue<string>()))!;
        Assert.Equal(originalSignal, Convert.FromBase64String(snapshot["files"]!.AsArray().Single()!["bytes"]!.GetValue<string>()));

        var processing = await InvokePrivateAsync<PendingPlayerActionService.Staged>(engine, "ClaimBrowserTerminalAsync", staged);
        Assert.Equal("terminalProcessing", JsonNode.Parse(processing.Json)!["status"]!.GetValue<string>());
        var (refusal, _) = await SnapshotAsync(requestPath);
        var readSequence = sequence;
        Assert.False(refusal["ok"]!.GetValue<bool>());
        Assert.True(refusal["daemonReadRefused"]!.GetValue<bool>());
        var marker = refusal["terminalProcessingHandoff"]!;
        Assert.Equal(staged.Binding.ActionId, marker["actionId"]!.GetValue<string>());
        Assert.Equal(staged.Binding.Generation, marker["generation"]!.GetValue<string>());
        Assert.Null(refusal["publicationDisposition"]);
        Assert.Equal(requestPath, marker["memberPath"]!.GetValue<string>());
        var owner = refusal["initialOwnerContention"]!;
        Assert.Equal(staged.Binding.ActionId, owner["actionId"]!.GetValue<string>());
        Assert.Equal(staged.Binding.Generation, owner["generation"]!.GetValue<string>());
        Assert.Equal("terminalProcessing", owner["phase"]!.GetValue<string>());
        Assert.Equal(requestPath, owner["memberPath"]!.GetValue<string>());
        Assert.Null(refusal["bytes"]);
        Assert.Null(refusal["length"]);
        var (readyRefusal, _) = await SnapshotAsync(readyPath);
        var readySequence = sequence;
        Assert.False(readyRefusal["ok"]!.GetValue<bool>());
        Assert.True(readyRefusal["daemonReadRefused"]!.GetValue<bool>());
        Assert.Null(readyRefusal["publicationDisposition"]);
        Assert.Null(readyRefusal["initialOwnerContention"]);
        var readyMarker = readyRefusal["terminalProcessingHandoff"]!;
        Assert.Equal(staged.Binding.ActionId, readyMarker["actionId"]!.GetValue<string>());
        Assert.Equal(staged.Binding.Generation, readyMarker["generation"]!.GetValue<string>());
        Assert.Equal(readyPath, readyMarker["memberPath"]!.GetValue<string>());

        var digest = Convert.ToHexString(SHA256.HashData(originalRequest)).ToLowerInvariant();
        var witnesses = new Dictionary<string, string> { [requestPath] = digest };
        var batchSequences = new List<long>();
        foreach (var (actionId, generation, scoped) in new (string?, string?, bool)[]
        {
            (null, null, false),
            (Guid.Empty.ToString("N"), staged.Binding.Generation, false),
            (staged.Binding.ActionId, Guid.Empty.ToString("N"), false),
            (staged.Binding.ActionId, staged.Binding.Generation, true)
        })
        {
            var (batchReply, _) = await SnapshotAsync(requestPath, new
            {
                action = "snapshot", paths = new[] { requestPath, readyPath },
                digestPaths = new[] { PendingPlayerActionService.PendingPath },
                expected = witnesses, generation = staged.Binding.Generation,
                terminalWait = actionId == null ? null : new { actionId, generation }
            });
            batchSequences.Add(sequence);
            Assert.False(batchReply["ok"]!.GetValue<bool>());
            Assert.True(batchReply["daemonReadRefused"]!.GetValue<bool>());
            Assert.Null(batchReply["publicationDisposition"]);
            Assert.Null(batchReply["bytes"]);
            Assert.Null(batchReply["length"]);
            Assert.Null(batchReply["initialOwnerContention"]);
            if (!scoped)
                Assert.Null(batchReply["terminalProcessingHandoff"]);
            else
            {
                var batchMarker = batchReply["terminalProcessingHandoff"]!;
                Assert.Equal("post-dispatch-snapshot", batchMarker["scope"]!.GetValue<string>());
                Assert.Equal(staged.Binding.ActionId, batchMarker["actionId"]!.GetValue<string>());
                Assert.Equal(staged.Binding.Generation, batchMarker["generation"]!.GetValue<string>());
            }
        }

        // Exact diagnostic read observed during live terminalProcessing. Absent DATA
        // is not an absence result, and only the already dispatched scope may yield it.
        const string rollbackReport = "game_state/control/validation_auto_rollback_report.json";
        foreach (var scoped in new[] { false, true })
        {
            var (diagnosticReply, _) = await SnapshotAsync(rollbackReport, new
            {
                action = "snapshot", paths = new[] { rollbackReport },
                generation = staged.Binding.Generation,
                terminalWait = scoped ? new { actionId = staged.Binding.ActionId, generation = staged.Binding.Generation } : null
            });
            batchSequences.Add(sequence);
            Assert.False(diagnosticReply["ok"]!.GetValue<bool>());
            Assert.True(diagnosticReply["daemonReadRefused"]!.GetValue<bool>());
            Assert.Null(diagnosticReply["publicationDisposition"]);
            Assert.Null(diagnosticReply["bytes"]);
            Assert.Null(diagnosticReply["length"]);
            if (!scoped) Assert.Null(diagnosticReply["terminalProcessingHandoff"]);
            else
            {
                var handoff = diagnosticReply["terminalProcessingHandoff"]!;
                Assert.Equal("post-dispatch-snapshot", handoff["scope"]!.GetValue<string>());
                Assert.Equal(staged.Binding.ActionId, handoff["actionId"]!.GetValue<string>());
                Assert.Equal(staged.Binding.Generation, handoff["generation"]!.GetValue<string>());
            }
        }
        // The fixed progress observer is used before the watchdog's config
        // snapshot. During real terminalProcessing it must return no DATA and
        // annotate only the exact sent original, just like the bounded read cohort.
        foreach (var (actionId, generation, scoped) in new (string?, string?, bool)[]
        {
            (null, null, false),
            (Guid.Empty.ToString("N"), staged.Binding.Generation, false),
            (staged.Binding.ActionId, Guid.Empty.ToString("N"), false),
            (staged.Binding.ActionId, staged.Binding.Generation, true)
        })
        {
            object progressRequest = actionId == null
                ? new { action = "terminal-progress" }
                : new { action = "terminal-progress", terminalWait = new { actionId, generation } };
            var (progressReply, _) = await SnapshotAsync(requestPath, progressRequest);
            batchSequences.Add(sequence);
            Assert.False(progressReply["ok"]!.GetValue<bool>());
            Assert.True(progressReply["daemonReadRefused"]!.GetValue<bool>());
            Assert.Null(progressReply["publicationDisposition"]);
            Assert.Null(progressReply["bytes"]);
            Assert.Null(progressReply["length"]);
            Assert.Null(progressReply["initialOwnerContention"]);
            if (!scoped) Assert.Null(progressReply["terminalProcessingHandoff"]);
            else
            {
                var markerProgress = progressReply["terminalProcessingHandoff"];
                Assert.NotNull(markerProgress);
                Assert.Equal("post-dispatch-snapshot", markerProgress!["scope"]!.GetValue<string>());
                Assert.Equal(staged.Binding.ActionId, markerProgress["actionId"]!.GetValue<string>());
                Assert.Equal(staged.Binding.Generation, markerProgress["generation"]!.GetValue<string>());
            }
        }
        var write = await WriteBrowserHeartbeatFrameAsync(daemon, ++sequence, PriorBrowserDaemonStatus, token);
        var writeSequence = sequence;
        Assert.False(write["ok"]!.GetValue<bool>());
        Assert.Null(write["terminalProcessingHandoff"]);
        Assert.Null(write["initialOwnerContention"]);
        Assert.Null(write["publicationDisposition"]);
        var closed = await FrameAsync(new() { ["action"] = "close", ["outcome"] = 1 });
        Assert.True(closed["closeObserved"]!.GetValue<bool>());
        Assert.False(closed["continuationFailed"]!.GetValue<bool>());
        var close = closed["terminalClose"]!;
        Assert.Equal(1, close["outcome"]!.GetValue<int>());
        foreach (var field in new[] { "pinId", "closeId", "operationId", "identity" })
            Assert.True(JsonNode.DeepEquals(projection[field], close[field]));
        daemon.StandardInput.Close();
        await daemon.WaitForExitAsync(token);
        Assert.Equal(0, daemon.ExitCode);
        var diagnostic = await errors.WaitAsync(token);
        AssertTypedDaemonRefusal(diagnostic, "command", readSequence);
        AssertTypedDaemonRefusal(diagnostic, "command", readySequence);
        foreach (var batchSequence in batchSequences) AssertTypedDaemonRefusal(diagnostic, "command", batchSequence);
        AssertTypedDaemonRefusal(diagnostic, "command", writeSequence);
        Assert.Equal(originalSignal, await File.ReadAllBytesAsync(files.ResolvePath(readyPath), token));
        Assert.Equal(originalRequest, await File.ReadAllBytesAsync(files.ResolvePath(requestPath), token));
        Assert.Equal(processing.Json, await File.ReadAllTextAsync(files.ResolvePath(PendingPlayerActionService.PendingPath), token));
        Assert.Equal(originalStatus, File.Exists(statusPath) ? await File.ReadAllBytesAsync(statusPath, token) : null);
    }

    private static async Task CheckBrowserRepairWaitAsync(string root, string configuration, FileSystemManager files,
        GameEngine engine, QueuedConsoleInputSource input, TurnRequest request, PendingPlayerActionService.Staged staged,
        bool occupyRepairSource, bool retireBeforeReady, bool retireAfterRead = false)
    {
        const string repairPath = "game_state/control/validation_repair_request.json";
        const string readyPath = "ready/turn_complete.json";
        var signal = JsonSerializer.Serialize(new { request.SessionId, request.RequestId, request.TurnNumber, status = "success" },
            SharedJsonOptions.PrettyCamelCaseUnsafeRelaxed);
        await files.WriteFileAtomicAsync(readyPath, signal);
        var processing = await InvokePrivateAsync<PendingPlayerActionService.Staged>(engine, "ClaimBrowserTerminalAsync", staged);
        Assert.Equal("terminalProcessing", PendingPlayerActionService.Parse(processing.Json, staged.Binding.Generation).Phase);
        var actualRequest = await File.ReadAllBytesAsync(files.ResolvePath("input/turn_request.json"));
        // Real GameEngine repair dispatch and wait, not a hand-written marker.
        var issues = new List<ValidationIssue> { new("output/narrative_response.json", IssueSeverity.Error,
            "Controlled ordinary validation repair request.", code: "validation_error") };
        var wait = InvokePrivateAsync<bool>(engine, "WaitForContractRepairAsync", "browser original repair wait probe",
            issues, 1, null, staged.Binding.Generation);
        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(occupyRepairSource ? 58 : retireBeforeReady || retireAfterRead ? 30 : 12));
        var fixtureClock = Stopwatch.StartNew();
        void Observe(string stage) => Console.Error.WriteLine($"repair-fixture {fixtureClock.Elapsed.TotalSeconds:F3}s {stage}");
        Exception? primaryFailure = null;
        try
        {
            var repairAbsolute = files.ResolvePath(repairPath);
            while (!File.Exists(repairAbsolute) && !wait.IsCompleted)
                await Task.Delay(60, budget.Token);
            Assert.False(wait.IsCompleted, "Client must be waiting for its actual repair.");
            Observe("request-created");
            var originalRepair = await File.ReadAllBytesAsync(repairAbsolute, budget.Token);
            var repair = JsonNode.Parse(Encoding.UTF8.GetString(originalRepair).TrimStart('\uFEFF'))!;
            Assert.Equal(request.RequestId, repair["requestId"]!.GetValue<string>());
            Assert.Equal(request.SessionId, repair["sessionId"]!.GetValue<string>());
            Assert.Equal(request.TurnNumber, repair["turnNumber"]!.GetValue<int>());
            Assert.False(repair["metadataDiagnosticOnly"]!.GetValue<bool>());
            while (PendingPlayerActionService.ReadRepairWait(PendingPlayerActionService.Parse(
                await File.ReadAllTextAsync(files.ResolvePath(PendingPlayerActionService.PendingPath), budget.Token),
                staged.Binding.Generation)) == null)
                await Task.Delay(60, budget.Token);
            Observe("wait-phase-current");
            using (var ordinary = StartBrowserHeartbeatHelper(root, configuration))
            {
                var refusal = await ReadHeartbeatReplyAsync(ordinary, budget.Token);
                Assert.False(refusal["ok"]!.GetValue<bool>());
                Assert.Equal("browser-phase-deferred", refusal["state"]!.GetValue<string>());
                ordinary.StandardInput.Close();
                await ordinary.WaitForExitAsync(budget.Token);
            }
            Observe("ordinary-refusal-closed");
            if (retireBeforeReady)
            {
                // Pause the actual separate helper after its original phase
                // observation, before its first canonical lease. The real client
                // retires the wait in this window; no forged Ready or pending bytes.
                var selected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var preGateCut = 0;
                Task<(int Exit, string Output, long InputPosition)> RunObserver()
                {
                    using var flow = ExecutionContext.SuppressFlow();
                    return Task.Run(async () =>
                    {
                        var fresh = new FileSystemManager(root, NullLogger<FileSystemManager>.Instance,
                            PhysicalLoadTransactionOperations.Instance, new FileSystemManagerHooks
                            {
                                BeforeCanonicalOpeningGateAsync = async () =>
                                {
                                    if (Interlocked.Increment(ref preGateCut) != 1) return;
                                    selected.TrySetResult();
                                    await resume.Task.WaitAsync(budget.Token);
                                }
                            });
                        using var role = fresh.BeginBrowserRepairParticipation();
                        using var command = new MemoryStream("{\"action\":\"close\",\"outcome\":0,\"sequence\":1}\n"u8.ToArray());
                        using var output = new MemoryStream();
                        var exit = await GmMainParticipatingControl.RunAsync(fresh, command, output);
                        return (exit, Encoding.UTF8.GetString(output.ToArray()), command.Position);
                    });
                }
                var observer = RunObserver();
                try
                {
                    await selected.Task.WaitAsync(budget.Token);
                    Observe("pre-gate-cut");
                    input.Enqueue(Key(ConsoleKey.Escape));
                    Assert.False(await wait.WaitAsync(TimeSpan.FromSeconds(8)));
                    var retired = PendingPlayerActionService.Parse(await File.ReadAllTextAsync(
                        files.ResolvePath(PendingPlayerActionService.PendingPath), budget.Token), staged.Binding.Generation);
                    Assert.Equal("terminalProcessing", retired.Phase);
                    Assert.Null(PendingPlayerActionService.ReadRepairWait(retired));
                }
                finally { resume.TrySetResult(); }
                var result = await observer.WaitAsync(budget.Token);
                Assert.Equal(0, result.Exit);
                Assert.Equal(0L, result.InputPosition);
                using var frame = JsonDocument.Parse(result.Output);
                Assert.Equal("browser-phase-deferred", frame.RootElement.GetProperty("state").GetString());
                Assert.Equal(0, frame.RootElement.GetProperty("sequence").GetInt32());
                Assert.False(frame.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal(3, frame.RootElement.EnumerateObject().Count());
                Assert.Equal(actualRequest, await File.ReadAllBytesAsync(files.ResolvePath("input/turn_request.json"), budget.Token));
                Assert.False(File.Exists(files.ResolvePath("game_state/control/validation_repair_ready.json")));
                return;
            }
            using var held = occupyRepairSource
                ? new FileStream(repairAbsolute, FileMode.Open, FileAccess.Read, FileShare.None) : null;
            using var daemon = StartBrowserHeartbeatHelper(root, configuration, repairWait: true);
            var errors = daemon.StandardError.ReadToEndAsync(budget.Token);
            var pulses = new System.Collections.Concurrent.ConcurrentQueue<long>();
            var start = System.Diagnostics.Stopwatch.GetTimestamp();
            async Task<JsonNode> ReadOriginalReady()
            {
                while (true)
                {
                    var frame = await ReadHeartbeatReplyAsync(daemon, budget.Token);
                    if (frame["state"]?.GetValue<string>() is not ("pre-admission-wait" or "current-generation-wait"))
                        return frame;
                    Assert.Equal(0L, frame["sequence"]!.GetValue<long>());
                    pulses.Enqueue(System.Diagnostics.Stopwatch.GetTimestamp());
                }
            }
            Observe(held == null ? "repair-helper-started" : "repair-helper-started-source-held");
            try
            {
                var originalReady = ReadOriginalReady();
                if (held != null)
                {
                    // More than two actual daemon read deadlines, not a short poll.
                    // One original helper must stay alive and report wait progress.
                    await Task.Delay(TimeSpan.FromSeconds(26), budget.Token);
                    Assert.False(daemon.HasExited, "Repair helper exited while its original source was occupied.");
                    Assert.False(originalReady.IsCompleted, "No admission/changing original while the source is held.");
                    var observed = pulses.ToArray();
                    Assert.True(observed.Length >= 3, "The negotiated readiness channel starved during contention.");
                    var cuts = new[] { start }.Concat(observed).Append(System.Diagnostics.Stopwatch.GetTimestamp()).ToArray();
                    for (var i = 1; i < cuts.Length; i++)
                        Assert.True(System.Diagnostics.Stopwatch.GetElapsedTime(cuts[i - 1], cuts[i]) <
                            TimeSpan.FromSeconds(10), "Actual daemon readiness deadline would expire.");
                    held.Dispose();
                    Observe($"source-released-pulses-{observed.Length}");
                }
                var ready = await originalReady;
                Observe("original-ready-received");
                if (ready["ok"]!.GetValue<bool>() == false)
                {
                    daemon.StandardInput.Close();
                    await daemon.WaitForExitAsync(budget.Token);
                    Assert.True(false, $"Actual repair still waiting while real helper refused: {ready.ToJsonString()}; {await errors}");
                }
                // The held-source probe previously reached Ready at 33.6 s,
                // while an original client canonical waiter did not acquire
                // until about 64 s. The old 58 s combined watchdog ended
                // before the existing 1..60 s retry schedule could finish.
                // Start a separate bounded post-Ready observation window and
                // negotiate the same exact command progress as the daemon.
                // This is fixture-only; no game/readiness/command limit changes.
                if (occupyRepairSource) budget.CancelAfter(TimeSpan.FromSeconds(75));
                var projection = ready["originalClose"]!;
                long sequence = 0;
                async Task<JsonNode> FrameAsync(Dictionary<string, object?> frame)
                {
                    frame.Add("sequence", ++sequence);
                    var action = (string)frame["action"]!;
                    var negotiate = occupyRepairSource && action is ("daemon-request-end" or "close");
                    if (negotiate) frame.Add("contentionProgress", true);
                    Observe($"command-{sequence}-{action}-sent");
                    await daemon.StandardInput.WriteLineAsync(JsonSerializer.Serialize(frame));
                    await daemon.StandardInput.FlushAsync(budget.Token);
                    var progressCount = 0;
                    while (true)
                    {
                        // The actual daemon permits ten seconds of quiet for
                        // each original reply; authenticated progress renews
                        // only that interval, never sends another command.
                        using var quiet = CancellationTokenSource.CreateLinkedTokenSource(budget.Token);
                        if (negotiate) quiet.CancelAfter(TimeSpan.FromSeconds(10));
                        var reply = await ReadHeartbeatReplyAsync(daemon, quiet.Token);
                        Assert.Equal(sequence, reply["sequence"]!.GetValue<long>());
                        if (reply["state"]?.GetValue<string>() == "command-sharing-wait")
                        {
                            Assert.True(negotiate);
                            Assert.Equal(3, reply.AsObject().Count);
                            Assert.Equal(action, reply["action"]!.GetValue<string>());
                            progressCount++;
                            continue;
                        }
                        Observe($"command-{sequence}-{action}-reply-pulses-{progressCount}");
                        return reply;
                    }
                }
                // Same real participating daemon snapshot protocol used to
                // inspect current repair metadata before an actual relay dispatch.
                var transfer = Guid.NewGuid().ToString("N");
                var payload = JsonSerializer.SerializeToUtf8Bytes(new { action = "snapshot", paths = new[] { repairPath } });
                var begin = await FrameAsync(new() { ["action"] = "daemon-request-begin", ["transfer"] = transfer,
                    ["length"] = payload.Length, ["hash"] = Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant() });
                Assert.True(begin["ok"]!.GetValue<bool>(), begin.ToJsonString());
                Assert.True((await FrameAsync(new() { ["action"] = "daemon-request-chunk", ["transfer"] = transfer,
                    ["offset"] = 0, ["bytes"] = Convert.ToBase64String(payload) }))["ok"]!.GetValue<bool>());
                var end = await FrameAsync(new() { ["action"] = "daemon-request-end", ["transfer"] = transfer });
                Assert.True(end["ok"]!.GetValue<bool>(), end.ToJsonString());
                var chunk = await FrameAsync(new() { ["action"] = "daemon-response-chunk", ["transfer"] = transfer, ["offset"] = 0 });
                Assert.True(chunk["ok"]!.GetValue<bool>() && chunk["complete"]!.GetValue<bool>());
                var snapshot = JsonNode.Parse(Convert.FromBase64String(chunk["bytes"]!.GetValue<string>()))!;
                Assert.Equal(originalRepair, Convert.FromBase64String(snapshot["files"]!.AsArray().Single()!["bytes"]!.GetValue<string>()));
                byte[]? expectedRepairAfter = originalRepair;
                if (retireAfterRead)
                {
                    // Same original remote helper already completed a real
                    // admitted repair-marker read. The actual client cancels
                    // its wait; do not forge a marker or write another turn.
                    input.Enqueue(Key(ConsoleKey.Escape));
                    Assert.False(await wait.WaitAsync(TimeSpan.FromSeconds(8)));
                    var retired = PendingPlayerActionService.Parse(await File.ReadAllTextAsync(
                        files.ResolvePath(PendingPlayerActionService.PendingPath), budget.Token), staged.Binding.Generation);
                    Assert.Equal("terminalProcessing", retired.Phase);
                    Assert.Null(PendingPlayerActionService.ReadRepairWait(retired));
                    // The real client may already have retired its repair
                    // marker; observe that post-cancellation state and require
                    // the refused reads/old close to preserve it exactly.
                    expectedRepairAfter = File.Exists(repairAbsolute)
                        ? await File.ReadAllBytesAsync(repairAbsolute, budget.Token) : null;

                    foreach (var (actionId, generation, expected, drift) in new (string, string, bool, bool)[]
                    {
                        (staged.Binding.ActionId, staged.Binding.Generation, true, false),
                        (Guid.Empty.ToString("N"), staged.Binding.Generation, false, false),
                        (staged.Binding.ActionId, Guid.Empty.ToString("N"), false, false),
                        (staged.Binding.ActionId, staged.Binding.Generation, false, true)
                    })
                    {
                        // Deliberate fixture-only source drift is not a genuine
                        // retirement handoff even with the exact action/generation.
                        var requestPath = files.ResolvePath("input/turn_request.json");
                        try
                        {
                            if (drift) await File.WriteAllBytesAsync(requestPath, [.. actualRequest, (byte)' '], budget.Token);
                            var candidate = JsonSerializer.SerializeToUtf8Bytes(new
                            {
                                action = "snapshot", paths = new[] { repairPath },
                                terminalWait = new { actionId, generation }
                            });
                            var candidateTransfer = Guid.NewGuid().ToString("N");
                            Assert.True((await FrameAsync(new() { ["action"] = "daemon-request-begin",
                                ["transfer"] = candidateTransfer, ["length"] = candidate.Length,
                                ["hash"] = Convert.ToHexString(SHA256.HashData(candidate)).ToLowerInvariant() }))["ok"]!.GetValue<bool>());
                            Assert.True((await FrameAsync(new() { ["action"] = "daemon-request-chunk",
                                ["transfer"] = candidateTransfer, ["offset"] = 0,
                                ["bytes"] = Convert.ToBase64String(candidate) }))["ok"]!.GetValue<bool>());
                            var refused = await FrameAsync(new() { ["action"] = "daemon-request-end", ["transfer"] = candidateTransfer });
                            Assert.False(refused["ok"]!.GetValue<bool>());
                            Assert.True(refused["daemonReadRefused"]!.GetValue<bool>());
                            Assert.Null(refused["publicationDisposition"]);
                            Assert.Null(refused["initialOwnerContention"]);
                            Assert.Null(refused["bytes"]);
                            Assert.Null(refused["length"]);
                            if (expected)
                            {
                                var handoff = refused["terminalProcessingHandoff"];
                                Assert.True(handoff != null, refused.ToJsonString());
                                Assert.Equal("post-dispatch-snapshot", handoff!["scope"]!.GetValue<string>());
                                Assert.Equal(staged.Binding.ActionId, handoff["actionId"]!.GetValue<string>());
                                Assert.Equal(staged.Binding.Generation, handoff["generation"]!.GetValue<string>());
                            }
                            else Assert.Null(refused["terminalProcessingHandoff"]);
                        }
                        finally
                        {
                            if (drift) await File.WriteAllBytesAsync(requestPath, actualRequest);
                        }
                    }
                }
                var closed = await FrameAsync(new() { ["action"] = "close", ["outcome"] = retireAfterRead ? 1 : 0 });
                Assert.True(closed["closeObserved"]!.GetValue<bool>());
                Assert.False(closed["continuationFailed"]!.GetValue<bool>());
                if (retireAfterRead)
                {
                    Assert.Equal(1, closed["terminalClose"]!["outcome"]!.GetValue<int>());
                    Assert.False(closed["terminalClose"]!["closingFailed"]!.GetValue<bool>());
                }
                foreach (var field in new[] { "pinId", "closeId", "operationId", "identity" })
                    Assert.True(JsonNode.DeepEquals(projection[field], closed["terminalClose"]![field]));
                daemon.StandardInput.Close();
                await daemon.WaitForExitAsync(budget.Token);
                Assert.Equal(0, daemon.ExitCode);
                if (expectedRepairAfter == null) Assert.False(File.Exists(repairAbsolute));
                else Assert.Equal(expectedRepairAfter, await File.ReadAllBytesAsync(repairAbsolute, budget.Token));
                Assert.Equal(actualRequest, await File.ReadAllBytesAsync(files.ResolvePath("input/turn_request.json"), budget.Token));
                Assert.False(File.Exists(files.ResolvePath("game_state/control/validation_repair_ready.json")));
            }
            finally
            {
                // Release the fixture's physical hold before joining the real
                // helper on every path, including failure before Ready.
                held?.Dispose();
                if (!daemon.HasExited)
                {
                    daemon.StandardInput.Close();
                    try { await daemon.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10)); }
                    catch (TimeoutException) { Observe("helper-join-timeout"); }
                }
                if (daemon.HasExited)
                    Observe($"helper-exited-{daemon.ExitCode}");
                if (errors.IsCompletedSuccessfully && errors.Result.Length != 0)
                    Console.Error.WriteLine(errors.Result);
            }
        }
        catch (Exception failure)
        {
            primaryFailure = failure;
            Observe($"primary-failure-{failure.GetType().Name}");
            Console.Error.WriteLine(failure);
            throw;
        }
        finally
        {
            // Escape is test-owned cancellation, never a second game action or
            // synthetic Ready. Let the actual original client settle its wait.
            // If an earlier assertion failed, preserve both failures in the
            // diagnostic instead of replacing the first with a cleanup timeout.
            try
            {
                if (!wait.IsCompleted) input.Enqueue(Key(ConsoleKey.Escape));
                Assert.False(await wait.WaitAsync(TimeSpan.FromSeconds(8)));
                var final = PendingPlayerActionService.Parse(await File.ReadAllTextAsync(
                    files.ResolvePath(PendingPlayerActionService.PendingPath)), staged.Binding.Generation);
                Assert.Equal("terminalProcessing", final.Phase);
                Assert.Null(PendingPlayerActionService.ReadRepairWait(final));
                Observe("client-wait-retired");
            }
            catch (Exception cleanup) when (primaryFailure != null)
            {
                Observe("client-cleanup-failure");
                Console.Error.WriteLine(cleanup);
            }
        }
    }

    private static async Task<JsonNode> WriteBrowserHeartbeatFrameAsync(Process process, long sequence, byte[] bytes, CancellationToken token)
    {
        await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new
        {
            sequence, action = "write", path = BrowserDaemonStatusPath, bytes = Convert.ToBase64String(bytes)
        }));
        await process.StandardInput.FlushAsync(token);
        var reply = await ReadHeartbeatReplyAsync(process, token);
        Assert.Equal(sequence, reply["sequence"]!.GetValue<long>());
        return reply;
    }

    private static void AssertTypedDaemonRefusal(string errors, string stage, long sequence)
    {
        const string prefix = "BOE_MAIN_OPERATION_FAILURE ";
        var proof = errors.Split('\n').Where(x => x.StartsWith(prefix, StringComparison.Ordinal))
            .Select(x => JsonNode.Parse(x[prefix.Length..])!)
            .Single(x => x["Stage"]!.GetValue<string>() == stage && x["Sequence"]!.GetValue<long>() == sequence);
        Assert.EndsWith("+BrowserOriginalPhaseRefusal", proof["ExceptionType"]!.GetValue<string>(), StringComparison.Ordinal);
        if (sequence == 0)
        {
            Assert.Null(proof["OriginalCloseProjection"]);
            Assert.Null(proof["TerminalClose"]);
        }
    }
}
