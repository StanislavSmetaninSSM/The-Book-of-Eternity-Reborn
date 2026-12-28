using System.Diagnostics;
using System.Text.Json;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class GmOwnedTerminalLinuxTests
{
    [Fact]
    public async Task OwnedRoot_TwoUnicodeInputsResizeCanonicalEof_ExactScopedCleanup()
    { await RunAsync("terminal-own-root"); }

    [Fact]
    public async Task ActualBridge_PipeDispatchConsumesOriginalTerminalView() { await RunAsync("terminal-bridge"); }

    [Fact]
    public async Task ActualProgram_ForegroundConsoleInputsResizeEofAndScopedStop() { await RunAsync("terminal-foreground"); }

    [Theory]
    [InlineData("terminal-descendants")]
    [InlineData("terminal-root-first")]
    [InlineData("terminal-uncertain")]
    [InlineData("terminal-retirement")]
    [InlineData("terminal-late-fault")]
    [InlineData("terminal-gated-fds")]
    [InlineData("terminal-authority-loss")]
    [InlineData("terminal-partial-start")]
    [InlineData("terminal-root-exit-admission")]
    public async Task OriginalOwner_DescendantsRootExitOrUncertain(string mode) { await RunAsync(mode); }

    internal static async Task RunAsync(string mode,Action<string>? observeOwnFolder=null)
    {
        Assert.True(OperatingSystem.IsLinux(), "This category requires actual Linux native execution.");
        var root = TestRepoPaths.RepoRoot;
        var race = mode is "terminal-main-helper-current-case-baselines" or "terminal-main-helper-current-running-owner" or "terminal-main-helper-current-running-owner-held" or "terminal-main-bound-read-quiescence" or "terminal-main-status-during-held-read" or "terminal-main-bound-canonical-fairness" or "terminal-main-bound-opening-gate-fairness" or "terminal-main-bound-opening-gate-two-waiters" or "terminal-main-bound-opening-finalization" or "terminal-main-bound-opening-retirement-wake" or "terminal-main-bound-opening-retirement-fallback" or "terminal-main-daemon-heartbeat-active-record" or "terminal-main-bound-direct-validation" or "terminal-main-bound-direct-validation-replaced" or "terminal-main-bound-direct-validation-missing" or "terminal-main-idle-active-record" or "terminal-main-status-steady-cadence" or "terminal-main-status-slow-cadence" or "terminal-main-status-not-ready-cadence" or "terminal-main-prepared-stop-race" or "terminal-main-loss-prepared" or "terminal-main-loss-active" or "terminal-main-nested-heartbeat" or "terminal-main-held-ready" or "terminal-main-held-ready-success" or "terminal-main-held-ready-overlap" or "terminal-main-held-ready-eof" or "terminal-main-held-ready-premature" or "terminal-main-held-active-main-record" or "terminal-main-status-initial-contention" or "terminal-main-status-initial-cancelled" or "terminal-main-status-seal-contention"
            or "terminal-main-status-stop-stable" or "terminal-main-status-stop-restart" or "terminal-main-status-stop-abandoned"
            or "terminal-main-status-restart-load" or "terminal-main-status-restart-public"
            or "terminal-main-status-restart-load-lifecycle" or "terminal-main-status-restart-load-prepared" or "terminal-main-status-restart-load-readback"
            or "terminal-main-status-restart-load-predecessor" or "terminal-main-status-initial-prepared" or "terminal-main-prepared-cas-contention" or "terminal-main-running-cas-contention" or "terminal-main-stop-cas-release" or "terminal-main-stop-cas-legacy" or "terminal-main-stop-cas-cancel" or "terminal-main-stop-cas-status-overlap" or "terminal-main-settled-cas-release" or "terminal-main-settled-cas-abandoned" or "terminal-main-explorer-dispatch" or "terminal-main-explorer-stopping" || mode.StartsWith("terminal-main-late-cas-",StringComparison.Ordinal)|| mode.StartsWith("terminal-main-stop-lock-drift-",StringComparison.Ordinal);
        var heldReady = mode is "terminal-main-held-ready" or "terminal-main-held-ready-success" or "terminal-main-held-ready-overlap" or "terminal-main-held-ready-eof" or "terminal-main-held-ready-premature" or "terminal-main-held-active-main-record";
        var soak = mode == "terminal-main-consumer-pidfd-soak";
        var consumer = mode is "terminal-main-consumer-fifo" or "terminal-main-consumer-load-fifo" or "terminal-main-prepared-stop-race";
        var folder = Path.Combine(TestDiagnosticPaths.Root, "native-terminal", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        observeOwnFolder?.Invoke(folder);
        var build = new ProcessStartInfo("pwsh") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in new[] { "-NoProfile", "-File", Path.Combine(root, "scripts/build-linux-supervisor.ps1"),
            "-OutputDirectory", folder, "-IncludeHostGuardian", "-IncludeTerminalFixture" }) build.ArgumentList.Add(arg);
        if (consumer || soak || race) { build.ArgumentList.Add("-TerminalFixtureLifetimeSeconds"); build.ArgumentList.Add(soak ? "180" : mode=="terminal-main-status-during-held-read" ? "145" : mode=="terminal-main-bound-opening-finalization" ? "120" : mode=="terminal-main-held-ready-overlap" ? "105" : heldReady ? "60" : race ? "45" : "25"); }
        using (var compiler = Process.Start(build)!)
        {
            var log = await LinuxFallbackSupervisorTests.NativeRun.ObserveBuild(compiler, TimeSpan.FromSeconds(40), Path.Combine(folder, "build.log"));
            Assert.True(compiler.ExitCode == 0, "Preparation failure, not causal RED: " + log);
        }
        var foreground=mode=="terminal-foreground";
        var start = new ProcessStartInfo(foreground?"python3":Path.Combine(folder, "host-guardian")) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        var configuration=new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        var arguments=foreground ? new[] {Path.Combine(root,"tests/fixtures/LinuxTerminal/foreground.py"),root,folder,
            Path.Combine(Environment.GetEnvironmentVariable("DOTNET_ROOT")!,"dotnet"),Path.Combine(root,"BookOfEternityGMBridge/bin",configuration,"net8.0/BookOfEternityGMBridge.dll")} : new[] { Path.Combine(folder, "guardian.json"), soak ? "170000" : mode=="terminal-main-status-during-held-read" ? "135000" : mode=="terminal-main-bound-opening-finalization" ? "110000" : mode=="terminal-main-held-ready-overlap" ? "100000" : heldReady ? "65000" : race ? "50000" : consumer ? "30000" : "15000",
            Path.Combine(Environment.GetEnvironmentVariable("DOTNET_ROOT")!, "dotnet"),
            typeof(NativeHostScenarioDriver).Assembly.Location, mode, folder, folder };
        // Explicit guardian budget selector only: the soak contains no game or GM.
        if (soak || race) start.ArgumentList.Add("--live-turn");
        foreach (var arg in arguments) start.ArgumentList.Add(arg);
        using var guardian = Process.Start(start)!;
        await LinuxFallbackSupervisorTests.NativeRun.ObserveBuild(guardian, TimeSpan.FromSeconds(soak ? 175 : mode=="terminal-main-status-during-held-read" ? 140 : mode=="terminal-main-bound-opening-finalization" ? 115 : mode=="terminal-main-held-ready-overlap" ? 105 : heldReady ? 70 : race ? 55 : consumer ? 35 : 20), Path.Combine(folder, "guardian.log"));
        using var report = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(folder, "guardian.json")));
        Assert.True(report.RootElement.GetProperty("echild").GetBoolean());
        Assert.Equal(0, report.RootElement.GetProperty("emergencySignals").GetInt32());
        Assert.Equal(0, report.RootElement.GetProperty("failures").GetInt32());
        Assert.False(report.RootElement.GetProperty("deadline").GetBoolean());
        Assert.Equal(0, guardian.ExitCode);
        Assert.Equal(0, report.RootElement.GetProperty("driverExitCode").GetInt32());
        using var scenario = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(folder, "scenario.json")));
        if(mode.StartsWith("terminal-inherited-control-", StringComparison.Ordinal)) { Assert.True(scenario.RootElement.GetProperty("Success").GetBoolean()); return; }
        if(foreground) {
            foreach(var proof in new[]{"Success","TwoActualConsoleInputsOneSession","ActualConsoleResize","CanonicalEofRootAlive","ActualScopedStop","OuterInputModeRestored"})Assert.True(scenario.RootElement.GetProperty(proof).GetBoolean());return;
        }
        if(mode=="terminal-environment" || mode.StartsWith("terminal-main-",StringComparison.Ordinal) || mode.StartsWith("terminal-systemd-",StringComparison.Ordinal)){Assert.True(scenario.RootElement.GetProperty("Success").GetBoolean());return;}
        if (mode == "terminal-retirement") { Assert.True(scenario.RootElement.GetProperty("OwnerHeldBeforeEof").GetBoolean()); return; }
        if (mode == "terminal-late-fault") { Assert.True(scenario.RootElement.GetProperty("LateFaultUncertain").GetBoolean()); return; }
        if (mode == "terminal-gated-fds") Assert.True(scenario.RootElement.GetProperty("HeldRootHasNoHelperChannels").GetBoolean());
        if(mode=="terminal-partial-start") { Assert.True(scenario.RootElement.GetProperty("PartialExceptionOriginal").GetBoolean());Assert.True(scenario.RootElement.GetProperty("PartialOwnerRetained").GetBoolean());return; }
        if(mode=="terminal-root-exit-admission") { Assert.True(scenario.RootElement.GetProperty("RootExitAdmissionClosed").GetBoolean());Assert.True(scenario.RootElement.GetProperty("ScopedRetired").GetBoolean());return; }
        if (mode == "terminal-authority-loss") { Assert.True(scenario.RootElement.GetProperty("LiveAuthorityLossBlocked").GetBoolean()); return; }
        if (mode == "terminal-uncertain") { Assert.True(scenario.RootElement.GetProperty("UncertainRetained").GetBoolean()); return; }
        if (mode is "terminal-bridge" or "terminal-fence") {
            foreach(var proof in new[]{"ScopedRetired","TwoDispatchesOneSession","DraftPreserved","CancelledViaPipe","TakeoverViaPipe","ActualResizeViaPipe","ScopedStopViaPipe"}) Assert.True(scenario.RootElement.GetProperty(proof).GetBoolean()); return;
        }
        Assert.True(scenario.RootElement.GetProperty("TwoInputs").GetBoolean());
        Assert.True(scenario.RootElement.GetProperty("Resize").GetBoolean());
        Assert.True(scenario.RootElement.GetProperty("EofStillAlive").GetBoolean());
        if(mode is "terminal-descendants" or "terminal-root-first")Assert.True(scenario.RootElement.GetProperty("UnrelatedOwnSentinelSurvived").GetBoolean());
        Assert.Equal("StoppedWithinScope", scenario.RootElement.GetProperty("StopState").GetString());
    }
}
