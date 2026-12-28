using System.Diagnostics;
using System.Text.Json;
using Xunit;
using Xunit.Abstractions;

namespace BookOfEternityClient.Tests;

public sealed class LinuxGameChainTests(ITestOutputHelper output)
{
    [Fact]
    public Task Console_ActualRelayTurnColdRestartContinuesExactlyOnce() => RunAsync("console");

    [Fact]
    public Task Console_AddMusingsActualOriginalTurnColdRestartPreservesPrefixAndMirror() => RunAsync("console-musings");

    [Fact]
    public Task Browser_ActualRelayPlayerActionColdRestartContinuesExactlyOnce() => RunAsync("browser-relay");

    [Fact]
    public Task Browser_StagedIdleCrash_BoundedDurationDiagnostic() => RunAsync("browser-relay", durationDiagnostic: true);

    [Fact]
    public Task Browser_ContinueClick_ProtocolDiagnostic() => RunAsync("browser-relay", continueDiagnostic: true);

    [Fact]
    public Task Browser_StartupReadyContinue_ProtocolDiagnostic() => RunAsync("browser-relay", startupDiagnostic: true);

    [Fact]
    public Task Browser_QueuedColdDefaultReadHelper_AdmissionDiagnostic() => RunAsync("browser-relay", helperAdmissionDiagnostic: true);

    private async Task RunAsync(string mode, bool durationDiagnostic = false, bool continueDiagnostic = false, bool startupDiagnostic = false, bool helperAdmissionDiagnostic = false)
    {
        var observeContinue = continueDiagnostic || startupDiagnostic;
        var ordinaryHelperCapture = mode == "browser-relay" && !durationDiagnostic && !observeContinue &&
            !helperAdmissionDiagnostic && Environment.GetEnvironmentVariable("BOE_TEST_C5_ORDINARY_HELPER_CAPTURE") == "1";
        Assert.True(OperatingSystem.IsLinux(), "This scenario requires real Linux execution; Windows is not qualified.");
        var repo = TestRepoPaths.RepoRoot;
        var own = Path.Combine("/tmp", "gc-" + Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(own);
        output.WriteLine("Owned chain evidence: " + own);
        var package = Path.Combine(own, "package");
        var ship = Path.Combine(own, "ship");
        async Task Run(string executable, string[] arguments, string logName, int seconds)
        {
            var info = new ProcessStartInfo(executable)
            {
                UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
                WorkingDirectory = repo
            };
            info.Environment.Remove("BOE_TEST_C5_DURATION_DIAGNOSTIC");
            info.Environment.Remove("BOE_TEST_C5_CONTINUE_DIAGNOSTIC");
            info.Environment.Remove("BOE_TEST_C5_STARTUP_DIAGNOSTIC");
            info.Environment.Remove("BOE_TEST_C5_HELPER_ADMISSION_DIAGNOSTIC");
            info.Environment.Remove("BOE_TEST_C5_ORDINARY_HELPER_CAPTURE");
            info.Environment.Remove("BOE_TEST_HELPER_ADMISSION_OBSERVER_DIR");
            info.Environment.Remove("BOE_TEST_HELPER_TARGET_CONSUMER_SCRIPT");
            info.Environment.Remove("BOE_TEST_HELPER_TARGET_FIRST_QUEUE");
            if (helperAdmissionDiagnostic || ordinaryHelperCapture)
                info.Environment.Remove("BOE_TEST_HELPER_FAILURE_NONCE");
            info.Environment.Remove("BOE_TEST_BROWSER_ADMISSION_PROFILE_DIR");
            info.Environment.Remove("BOE_TEST_BROWSER_ADMISSION_PROFILE_NONCE");
            info.Environment.Remove("BOE_TEST_C5_ADMISSION_PROFILE");
            if (durationDiagnostic && logName == "chain.log")
                info.Environment["BOE_TEST_C5_DURATION_DIAGNOSTIC"] = "1";
            if (durationDiagnostic && logName == "chain.log" && Environment.GetEnvironmentVariable("BOE_TEST_C5_ADMISSION_PROFILE") == "1")
                info.Environment["BOE_TEST_C5_ADMISSION_PROFILE"] = "1";
            if (continueDiagnostic && logName == "chain.log")
                info.Environment["BOE_TEST_C5_CONTINUE_DIAGNOSTIC"] = "1";
            if (startupDiagnostic && logName == "chain.log")
                info.Environment["BOE_TEST_C5_STARTUP_DIAGNOSTIC"] = "1";
            if (helperAdmissionDiagnostic && logName == "chain.log")
                info.Environment["BOE_TEST_C5_HELPER_ADMISSION_DIAGNOSTIC"] = "1";
            if (ordinaryHelperCapture && logName == "chain.log")
                info.Environment["BOE_TEST_C5_ORDINARY_HELPER_CAPTURE"] = "1";
            foreach (var argument in arguments) info.ArgumentList.Add(argument);
            using var process = Process.Start(info)!;
            var text = await LinuxFallbackSupervisorTests.NativeRun.ObserveBuild(
                process, TimeSpan.FromSeconds(seconds), Path.Combine(own, logName));
            Assert.True(process.ExitCode == 0, "Chain/preparation failure; evidence " + own + Environment.NewLine + text);
        }
        await Run("pwsh", ["-NoLogo", "-NoProfile", "-File", Path.Combine(repo, "scripts/build-linux-supervisor.ps1"),
            "-OutputDirectory", package, "-IncludeHostGuardian"], "native-preparation.log", 20);
#if DEBUG
        const string configuration = "Debug";
#else
        const string configuration = "Release";
#endif
        foreach (var project in new[] { "BookOfEternityClient", "BookOfEternityGMBridge" })
            await Run("dotnet", ["publish", Path.Combine(repo, project, project + ".csproj"), "--no-build", "--no-restore",
                "-c", configuration, "-o", Path.Combine(ship, project), "-p:BoeNativePackageDirectory=" + package,
                "-p:BoeRequireNativePackage=true"], "publish-" + project + ".log", 20);
        if (observeContinue)
            await Run("dotnet", ["publish", Path.Combine(repo, "BookOfEternityClient.TestSupport/BookOfEternityClient.TestSupport.csproj"),
                "--no-build", "--no-restore", "-c", configuration, "-o", Path.Combine(ship, "BookOfEternityClient.TestSupport"),
                "-p:BoeNativePackageDirectory=" + package, "-p:BoeRequireNativePackage=true"], "publish-observer.log", 20);
        var python = mode == "browser-relay" ? Environment.GetEnvironmentVariable("BOE_GAME_CHAIN_BROWSER_PYTHON") : "/usr/bin/python3";
        Assert.False(string.IsNullOrWhiteSpace(python), "Browser relay chain requires existing Python with Playwright.");
        await Run(Path.Combine(package, "host-guardian"), [durationDiagnostic || helperAdmissionDiagnostic ? "--relay-turn" : "--live-turn", Path.Combine(own, "guardian.json"), durationDiagnostic ? "750000" : helperAdmissionDiagnostic ? "240000" : observeContinue ? "180000" : "300000",
            python!, Path.Combine(repo, "tests/fixtures/LinuxGameChains/console_chain.py"), repo, own, ship, mode],
            "chain.log", durationDiagnostic ? 755 : helperAdmissionDiagnostic ? 250 : observeContinue ? 190 : 310);
        using var result = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(own, "result.json")));
        Assert.True(result.RootElement.GetProperty("PASS").GetBoolean(), result.RootElement.ToString());
        Assert.Equal(0, result.RootElement.GetProperty("ModelCalls").GetInt32());
        if (helperAdmissionDiagnostic)
        {
            Assert.True(result.RootElement.GetProperty("HelperAdmissionOnly").GetBoolean());
            var observation = result.RootElement.GetProperty("HelperAdmissionObservation");
            Assert.True(observation.GetProperty("ObservationComplete").GetBoolean());
            Assert.True(observation.GetProperty("Summary").GetProperty("NonceConfigured").GetBoolean());
            Assert.Equal("parsed-json", observation.GetProperty("RetainedFrameParse").GetProperty("Outcome").GetString());
            Assert.False(observation.GetProperty("ReadOutcome").GetProperty("IsNull").GetBoolean());
            Assert.True(observation.GetProperty("ReadOutcome").GetProperty("Utf8Bytes").GetInt32() <= 65536);
            Assert.Empty(observation.GetProperty("IdentityGuardObservation").GetProperty("FailedPredicates").EnumerateArray());
            Assert.Equal(0, observation.GetProperty("Summary").GetProperty("ExitCode").GetInt32());
            Assert.Single(result.RootElement.GetProperty("BrowserStartupPrerequisites").EnumerateArray());
            Assert.Single(result.RootElement.GetProperty("InterruptedColdCuts").EnumerateArray());
            Assert.Equal("queued", result.RootElement.GetProperty("InterruptedColdCuts")[0].GetProperty("Phase").GetString());
            Assert.True(result.RootElement.TryGetProperty("HelperAdmissionStopState", out _));
            // This fact records no acceptance; canonical stop observations retain any race.
            Assert.Empty(result.RootElement.GetProperty("AcceptedTurns").EnumerateArray());
        }
        else if (observeContinue)
        {
            if (startupDiagnostic)
            {
                Assert.True(result.RootElement.GetProperty("StartupOnly").GetBoolean());
                Assert.True(result.RootElement.GetProperty("StartupObservationPassed").GetBoolean());
                var startup = result.RootElement.GetProperty("StartupObservation");
                Assert.True(startup.GetProperty("ReadyLauncher").GetBoolean());
                Assert.True(startup.GetProperty("ContinueVisible").GetBoolean());
                Assert.True(startup.GetProperty("ContinueEnabled").GetBoolean());
                Assert.Equal(5, startup.GetProperty("InitialGETs").GetArrayLength());
                Assert.True(startup.GetProperty("PairedPresentationComplete").GetBoolean());
                Assert.True(startup.GetProperty("StartupElapsedSeconds").GetDouble() <= 60);
            }
            Assert.True(result.RootElement.GetProperty("ContinueOnly").GetBoolean());
            Assert.True(result.RootElement.GetProperty("ContinueDiagnosticAssertionsPassed").GetBoolean());
            Assert.True(result.RootElement.GetProperty("ContinueClickObservation").GetProperty("NormalClickAPIReturned").GetBoolean());
            Assert.Equal(1, result.RootElement.GetProperty("ContinueClickObservation").GetProperty("TrustedContinueClicks").GetInt32());
            Assert.True(result.RootElement.GetProperty("ContinueClickObservation").GetProperty("PairedPresentationComplete").GetBoolean());
            Assert.Empty(result.RootElement.GetProperty("AcceptedTurns").EnumerateArray());
            Assert.False(result.RootElement.TryGetProperty("BrowserSubmissions", out _));
            Assert.False(result.RootElement.GetProperty("ClientColdRestart").GetBoolean());
        }
        else
        {
            Assert.True(result.RootElement.GetProperty("ClientColdRestart").GetBoolean());
            Assert.True(result.RootElement.TryGetProperty("WholeChainColdRestart", out _));
            Assert.Equal(3, result.RootElement.GetProperty("AcceptedTurns").GetArrayLength());
            if (mode == "browser-relay")
            {
                if (durationDiagnostic)
                {
                    Assert.True(result.RootElement.GetProperty("DiagnosticOnly").GetBoolean());
                    var startups = result.RootElement.GetProperty("BrowserStartupPrerequisites").EnumerateArray().ToArray();
                    Assert.Equal(new[] { 1, 2, 3 }, startups.Select(startup => startup.GetProperty("Ordinal").GetInt32()));
                    Assert.All(startups, startup =>
                    {
                        Assert.True(startup.GetProperty("ReadyLauncher").GetBoolean());
                        Assert.True(startup.GetProperty("ContinueVisible").GetBoolean());
                        Assert.True(startup.GetProperty("ContinueEnabled").GetBoolean());
                        Assert.True(startup.GetProperty("StartupElapsedSeconds").GetDouble() <= 60);
                        Assert.True(startup.GetProperty("NormalClickAPIReturned").GetBoolean());
                        Assert.Equal(1, startup.GetProperty("TrustedContinueClicks").GetInt32());
                        Assert.True(startup.GetProperty("ComposerVisible").GetBoolean());
                        var gets = startup.GetProperty("InitialGETs").EnumerateArray().ToArray();
                        Assert.Equal(5, gets.Length);
                        Assert.True(startup.GetProperty("PairedPresentationComplete").GetBoolean());
                        Assert.Equal(new[] { "/api/audio/settings", "/api/client/settings",
                            "/api/explorer/command-coverage", "/api/session", "/api/startup-presentation" },
                            gets.Select(row => row.GetProperty("Path").GetString()).OrderBy(path => path, StringComparer.Ordinal));
                        Assert.All(gets, get =>
                        {
                            Assert.Equal("requestfinished", get.GetProperty("Terminal").GetString());
                            Assert.Equal(200, get.GetProperty("Status").GetInt32());
                        });
                    });
                    Assert.Equal(3, result.RootElement.GetProperty("TurnDurations").GetArrayLength());
                    Assert.All(result.RootElement.GetProperty("TurnDurations").EnumerateArray(), turn =>
                    {
                        Assert.True(turn.TryGetProperty("HelperCompleteObservedAtSeconds", out _));
                        Assert.True(turn.TryGetProperty("AcceptanceObservedAtSeconds", out _));
                        Assert.True(turn.GetProperty("HelperToAcceptanceSeconds").GetDouble() <= 180);
                    });
                }
                var cuts = result.RootElement.GetProperty("InterruptedColdCuts").EnumerateArray().ToArray();
                Assert.Equal(new[] { "queued", "staged" }, cuts.Select(cut => cut.GetProperty("Phase").GetString()));
                Assert.All(cuts, cut =>
                {
                    Assert.NotEqual(cut.GetProperty("OriginalPid").GetInt32(), cut.GetProperty("ColdPid").GetInt32());
                    Assert.Equal(-9, cut.GetProperty("OriginalExitCode").GetInt32());
                    Assert.True(cut.GetProperty("OriginalEOF").GetBoolean());
                    Assert.True(cut.GetProperty("OriginalIdentityConsumedOnce").GetBoolean());
                    if (cut.GetProperty("Phase").GetString() == "staged")
                    {
                        var witness = cut.GetProperty("IdleCloseWitness");
                        Assert.True(witness.GetProperty("topLevelStagingAwaitReturned").GetBoolean());
                        Assert.True(witness.GetProperty("outsideParticipation").GetBoolean());
                        Assert.True(witness.GetProperty("observed").GetBoolean());
                        Assert.True(witness.GetProperty("remote").GetBoolean());
                        Assert.Equal(0, witness.GetProperty("close").GetProperty("outcome").GetInt32());
                        Assert.False(witness.GetProperty("close").GetProperty("closingFailed").GetBoolean());
                        Assert.Equal(cut.GetProperty("OriginalPid").GetInt32(), witness.GetProperty("pid").GetInt32());
                        Assert.Equal(cut.GetProperty("ActionId").GetString(), witness.GetProperty("requestId").GetString());
                        Assert.Equal(cut.GetProperty("Generation").GetString(), witness.GetProperty("generation").GetString());
                    }
                });
            }
        }
        using var guardian = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(own, "guardian.json")));
        Assert.True(guardian.RootElement.GetProperty("echild").GetBoolean());
        Assert.Equal(0, guardian.RootElement.GetProperty("emergencySignals").GetInt32());
        Assert.Equal(0, guardian.RootElement.GetProperty("failures").GetInt32());
        Assert.False(guardian.RootElement.GetProperty("deadline").GetBoolean());
    }
}
