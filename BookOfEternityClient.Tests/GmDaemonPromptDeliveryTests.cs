using System.Diagnostics;
using System.Text.Json;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class GmDaemonPromptDeliveryTests
{
    [Fact]
    public async Task ActualRetry_TransportAmbiguityDoesNotRepeat() =>
        await Run("transport-ambiguity", result =>
        {
            Assert.Equal(1, result.GetProperty("calls").GetInt32());
            Assert.Equal("bridge-unknown-outcome", result.GetProperty("status").GetString());
        });

    [Fact]
    public async Task DormantAllowNotReady_UsesOneImmutableOperation() =>
        await Run("allow-not-ready", result =>
        {
            var commands = result.GetProperty("commands").EnumerateArray().Select(x => x.GetString()).ToArray();
            Assert.Equal(new[] { "dispatch-operation" }, commands);
        });

    [Theory]
    [InlineData("typed-retry")]
    [InlineData("terminal-busy")]
    [InlineData("terminal-deferral")]
    [InlineData("terminal-close-unconfirmed")]
    [InlineData("ordinary-busy")]
    [InlineData("ordinary-close-unconfirmed")]
    [InlineData("bridge-disabled-during-dispatch")]
    [InlineData("retained-route-change")]
    [InlineData("repair-busy")]
    [InlineData("qte-busy")]
    [InlineData("repair-close-unconfirmed")]
    [InlineData("qte-close-unconfirmed")]
    [InlineData("qte-retained-route-change")]
    [InlineData("qte-malformed-busy")]
    [InlineData("qte-malformed-busy-replaced")]
    public async Task ProvenBusy_RetriesIdenticalFrozenOperation(string scenario) => await Run(scenario, result =>
    {
        var commands = result.GetProperty("commands").EnumerateArray().ToArray();
        switch (scenario)
        {
            case "repair-busy":
            case "qte-busy":
                AssertAdjacentBusyRetry(result, scenario == "repair-busy" ? "repair" : "qte");
                return;
            case "repair-close-unconfirmed":
            case "qte-close-unconfirmed":
                AssertAdjacentBusyUnconfirmedClose(result);
                return;
            case "qte-retained-route-change":
                Assert.Single(commands);
                Assert.Equal(1, result.GetProperty("qteMessageBuilds").GetInt32());
                Assert.Equal(0, result.GetProperty("errorCount").GetInt32());
                Assert.False(result.GetProperty("processing").GetBoolean());
                return;
            case "qte-malformed-busy":
                Assert.Single(commands);
                Assert.True(result.GetProperty("paused").GetBoolean());
                Assert.Equal(0, result.GetProperty("errorCount").GetInt32());
                Assert.False(result.GetProperty("processing").GetBoolean());
                return;
            case "qte-malformed-busy-replaced":
                Assert.Equal(new[] { "dispatchPrompt", "cancelPrompt" }, commands.Select(c => c.GetProperty("command").GetString()));
                Assert.Equal(commands[0].GetProperty("operationId").GetString(), commands[1].GetProperty("operationId").GetString());
                Assert.True(result.GetProperty("paused").GetBoolean());
                Assert.Equal(0, result.GetProperty("errorCount").GetInt32());
                Assert.False(result.GetProperty("processing").GetBoolean());
                return;
        }
        if (scenario == "retained-route-change")
        {
            Assert.Single(commands);
            Assert.Equal(new[] { "sent", "sent", "sent" },
                result.GetProperty("routeChangeStatuses").EnumerateArray().Select(x => x.GetString()).ToArray());
            return;
        }
        if (scenario == "bridge-disabled-during-dispatch")
        {
            Assert.Empty(commands);
            Assert.Equal("bridge-not-written", result.GetProperty("status").GetString());
            Assert.Equal(0, result.GetProperty("readyFiles").GetInt32());
            return;
        }
        if (scenario == "ordinary-close-unconfirmed")
        {
            Assert.Equal("Controlled original consumer close unconfirmed.", result.GetProperty("terminalCloseFailure").GetString());
            Assert.Equal(1, result.GetProperty("deferredFirstTick").GetInt32()); // no replay of old source
            Assert.Equal(0, result.GetProperty("firstBusyReadyFiles").GetInt32());
            Assert.Equal(2, commands.Length);
            Assert.NotEqual(commands[0].GetProperty("operationId").GetString(), commands[1].GetProperty("operationId").GetString());
            Assert.Equal("new-request", Assert.Single(result.GetProperty("observed").EnumerateArray()).GetString());
            Assert.Equal(1, result.GetProperty("readyFiles").GetInt32());
            return;
        }
        if (scenario == "terminal-close-unconfirmed")
        {
            Assert.Single(commands);
            Assert.Equal("Controlled original consumer close unconfirmed.", result.GetProperty("terminalCloseFailure").GetString());
            Assert.True(result.GetProperty("pending").GetBoolean());
            Assert.Equal(0, result.GetProperty("readyFiles").GetInt32());
            return;
        }
        Assert.Equal(2, commands.Length);
        Assert.Equal(commands[0].GetRawText(), commands[1].GetRawText());
        Assert.Equal("sent", result.GetProperty(scenario == "typed-retry" ? "status" : "trajectory").GetString());
        if (scenario == "ordinary-busy")
        {
            Assert.Equal(1, result.GetProperty("deferredFirstTick").GetInt32());
            Assert.Equal(0, result.GetProperty("firstBusyReadyFiles").GetInt32());
            Assert.Equal(0, result.GetProperty("firstBusyErrors").GetInt32());
            Assert.Equal(0, result.GetProperty("firstBusyObserved").GetInt32());
            Assert.Equal(1, result.GetProperty("turnCount").GetInt32());
            Assert.Equal(1, result.GetProperty("lessonCalls").GetInt32());
            Assert.Single(result.GetProperty("observed").EnumerateArray());
            Assert.Equal(1, result.GetProperty("readyFiles").GetInt32());
            return;
        }
        if (scenario != "typed-retry")
        {
            Assert.True(result.GetProperty("pending").GetBoolean());
            Assert.Equal(0, result.GetProperty("readyFiles").GetInt32());
            if (scenario == "terminal-deferral") Assert.Equal(1, result.GetProperty("deferredFirstTick").GetInt32());
        }
    });

    [Fact]
    public async Task PendingReplacedDuringRemoteCall_CannotReturnSent() => await Run("callback-replaced", result =>
    {
        Assert.Equal("bridge-unknown-outcome", result.GetProperty("status").GetString());
        Assert.True(result.GetProperty("pending").GetBoolean());
        Assert.True(result.GetProperty("paused").GetBoolean());
        Assert.Equal(0, result.GetProperty("readyFiles").GetInt32());
    });

    [Fact]
    public async Task CallerSnapshotReplacedBeforeAllocation_CannotSendOldMessage() => await Run("turn-packet-replaced", result =>
    {
        Assert.Empty(result.GetProperty("commands").EnumerateArray());
        Assert.Equal(0, result.GetProperty("readyFiles").GetInt32());
        Assert.True(result.GetProperty("pending").GetBoolean());
        Assert.Empty(result.GetProperty("errors").EnumerateArray());
    });

    [Fact]
    public async Task FirstAutostart_CapturesOnlyActualStartedBinding() => await Run("autostart-binding", result =>
    {
        var command = Assert.Single(result.GetProperty("commands").EnumerateArray());
        Assert.Equal("started-binding", command.GetProperty("inputBindingId").GetString());
    });

    [Theory]
    [InlineData("wait", 0)]
    [InlineData("idle", 0)]
    [InlineData("payload", 0)]
    [InlineData("artifact", 0)]
    [InlineData("stop-timeout", 1)]
    [InlineData("stop-payload", 1)]
    [InlineData("stop-artifact", 1)]
    public async Task RealTurn_LateReplacementCannotPublishOldTerminal(string boundary, int allowedStops) =>
        await Run("late-" + boundary, result =>
        {
            Assert.Single(result.GetProperty("commands").EnumerateArray());
            Assert.Equal(allowedStops, result.GetProperty("stops").GetInt32());
            Assert.Equal(allowedStops, result.GetProperty("errorCount").GetInt32());
            Assert.Equal(0, result.GetProperty("readyFiles").GetInt32());
            Assert.Empty(result.GetProperty("observed").EnumerateArray());
            Assert.True(result.GetProperty("pending").GetBoolean());
            Assert.False(result.GetProperty("processing").GetBoolean());
        });

    [Theory]
    [InlineData("normal-complete", 1, 0, "accepted", true)]
    [InlineData("normal-timeout", 1, 1, "rejected", true)]
    [InlineData("consumed-preexisting", 0, 0, "accepted", false)]
    [InlineData("consumed-after-dispatch", 1, 0, "accepted", false)]
    public async Task RealTurn_OriginalTerminalRetainsCompletionAndTimeoutBehavior(
        string scenario, int dispatches, int stops, string validation, bool pending) => await Run(scenario, result =>
        {
            Assert.Equal(dispatches, result.GetProperty("commands").GetArrayLength());
            Assert.Equal(stops, result.GetProperty("stops").GetInt32());
            Assert.Equal(stops, result.GetProperty("errorCount").GetInt32());
            Assert.Equal(validation, result.GetProperty("validation").GetString());
            Assert.Equal(new[] { "controlled-turn" }, result.GetProperty("observed").EnumerateArray().Select(x => x.GetString()));
            Assert.Equal(pending, result.GetProperty("pending").GetBoolean());
            Assert.Equal(1, result.GetProperty("readyFiles").GetInt32());
            Assert.Equal("fixture", result.GetProperty("terminal").GetProperty("sessionId").GetString());
            Assert.Equal("request", result.GetProperty("terminal").GetProperty("requestId").GetString());
            Assert.Equal(1, result.GetProperty("terminal").GetProperty("turnNumber").GetInt32());
            Assert.False(result.GetProperty("processing").GetBoolean());
        });

    [Theory]
    [InlineData("turn")]
    [InlineData("qte")]
    [InlineData("repair")]
    [InlineData("terminal")]
    [InlineData("qte-status-fault")]
    [InlineData("qte-read-and-status-fault")]
    public async Task RealConsumers_AmbiguityPreservesAuthorityAndCreatesNoTerminal(string kind) => await Run(
        kind.EndsWith("-fault", StringComparison.Ordinal) ? kind : "consumer-" + kind, result =>
    {
        if (kind == "qte-status-fault")
        {
            AssertQteStatusFault(result, "Controlled QTE status publication was refused.", null);
            return;
        }
        if (kind == "qte-read-and-status-fault")
        {
            AssertQteStatusFault(result, "Controlled original QTE read was refused.", "Controlled QTE status publication was refused.");
            return;
        }
        var commands = result.GetProperty("commands").EnumerateArray().ToArray();
        Assert.Single(commands);
        Assert.Equal(kind == "terminal" ? "terminal-repair" : kind == "qte" ? "qte-effect" : kind,
            commands[0].GetProperty("operationKind").GetString());
        Assert.True(result.GetProperty("pending").GetBoolean());
        Assert.True(result.GetProperty("paused").GetBoolean());
        Assert.Equal(0, result.GetProperty("readyFiles").GetInt32());
        Assert.Equal(0, result.GetProperty("errorCount").GetInt32());
        Assert.Empty(result.GetProperty("errors").EnumerateArray());
        Assert.False(result.GetProperty("processing").GetBoolean());
    });

    [Fact]
    public async Task QteIdle_QueriesOriginalWithoutRepaste() => await Run("qte-idle", result =>
    {
        var commands = result.GetProperty("commands").EnumerateArray().ToArray();
        Assert.Equal(new[] { "dispatchPrompt", "promptStatus" }, commands.Select(c => c.GetProperty("command").GetString()));
        Assert.Equal(commands[0].GetProperty("operationId").GetString(), commands[1].GetProperty("operationId").GetString());
        Assert.True(result.GetProperty("pending").GetBoolean());
        Assert.Equal(0, result.GetProperty("readyFiles").GetInt32());
    });

    private static void AssertAdjacentBusyRetry(JsonElement result, string kind)
    {
        Assert.Equal(1, result.GetProperty("deferredFirstTick").GetInt32());
        Assert.Equal(0, result.GetProperty("firstBusyErrors").GetInt32());
        Assert.False(result.GetProperty("firstBusyStall").GetBoolean());
        Assert.False(result.GetProperty("firstBusyWatch").GetBoolean());
        var commands = result.GetProperty("commands").EnumerateArray().ToArray();
        Assert.Equal(2, commands.Length);
        Assert.Equal(commands[0].GetRawText(), commands[1].GetRawText());
        Assert.Equal(kind == "repair" ? "repair" : "qte-effect", commands[1].GetProperty("operationKind").GetString());
        Assert.Equal(1, result.GetProperty(kind == "repair" ? "lessonCalls" : "qteMessageBuilds").GetInt32());
        Assert.Equal(0, result.GetProperty("errorCount").GetInt32());
        Assert.Equal(0, result.GetProperty("readyFiles").GetInt32());
        Assert.True(result.GetProperty("pending").GetBoolean());
        Assert.False(result.GetProperty("processing").GetBoolean());
        if (kind == "repair") Assert.Equal("sent", result.GetProperty("trajectory").GetString());
    }

    private static void AssertAdjacentBusyUnconfirmedClose(JsonElement result)
    {
        Assert.Equal("Controlled original consumer close unconfirmed.", result.GetProperty("terminalCloseFailure").GetString());
        Assert.Equal(1, result.GetProperty("afterOldSource").GetInt32());
        Assert.Equal(0, result.GetProperty("firstBusyErrors").GetInt32());
        Assert.False(result.GetProperty("firstBusyStall").GetBoolean());
        var commands = result.GetProperty("commands").EnumerateArray().ToArray();
        Assert.Equal(2, commands.Length);
        Assert.NotEqual(commands[0].GetProperty("operationId").GetString(), commands[1].GetProperty("operationId").GetString());
        Assert.Contains("new-request", commands[1].GetProperty("text").GetString());
        Assert.Equal(0, result.GetProperty("errorCount").GetInt32());
        Assert.False(result.GetProperty("processing").GetBoolean());
    }

    private static void AssertQteStatusFault(JsonElement result, string failure, string? secondary)
    {
        Assert.Equal(failure, result.GetProperty("statusFailure").GetString());
        Assert.Equal(secondary, result.GetProperty("secondaryStatusFailure").GetString());
        Assert.False(result.GetProperty("processing").GetBoolean());
        Assert.Equal(new[] { "qte-effect", "turn" },
            result.GetProperty("commands").EnumerateArray().Select(c => c.GetProperty("operationKind").GetString()));
        Assert.Equal("accepted", result.GetProperty("validation").GetString());
    }

    [Fact]
    public async Task LauncherLostResponse_OnlyQueriesSameOperation() => await Run("launcher-lost-response", result =>
    {
        Assert.Equal(new[] { "dispatchPrompt", "promptStatus" }, result.GetProperty("commands").EnumerateArray().Select(c => c.GetString()));
        Assert.Equal("submission-observed", result.GetProperty("disposition").GetString());
    });

    [Fact]
    public async Task RealDaemonLauncherRpc_RetainsOneOperationAndOneSubmit()
    {
        await using var host = new GmBridgePromptOperationTests.PromptHostFixture();
        host.Input.Written = bytes => host.Observe(bytes == "<submit>" ? "WORKING" : "CONTROLLED CLI\n› connected prompt");
        await PublishInputFixtureStatusAsync(host); // Explicit inert fixture descriptor; no main-owner admission claim.
        await Run("connected-pipe", result =>
        {
            Assert.Equal("sent", result.GetProperty("first").GetString());
            Assert.Equal("sent", result.GetProperty("second").GetString());
            Assert.Equal(result.GetProperty("firstId").GetString(), result.GetProperty("secondId").GetString());
        }, host.Root);
        Assert.Equal("<paste>connected prompt</paste><submit>", System.Text.Encoding.UTF8.GetString(host.Input.Bytes));
    }

    [Fact]
    public async Task ReplacedAfterProvenZeroWrite_CancelsWithoutReplaying() => await Run("source-replaced", result =>
    {
        Assert.Single(result.GetProperty("commands").EnumerateArray());
        Assert.Equal("cancelled",result.GetProperty("status").GetString());
        Assert.Equal(0,result.GetProperty("readyFiles").GetInt32());
    });

    [Fact]
    public async Task RealRepairConsumers_DistinctRevisionsKeepDistinctIdentities() => await Run("repair-revisions", result =>
    {
        var commands=result.GetProperty("commands").EnumerateArray().ToArray();
        Assert.Equal(2,commands.Length);
        Assert.Equal(new[] {"1","2"},commands.Select(c=>c.GetProperty("operationRevision").GetString()));
        Assert.NotEqual(commands[0].GetProperty("operationId").GetString(),commands[1].GetProperty("operationId").GetString());
        Assert.Empty(result.GetProperty("errors").EnumerateArray());
    });

    [Fact]
    public async Task RealLauncherTimeout_HeldInputReturnsUnknownWithoutReplay()
    {
        await using var host=new GmBridgePromptOperationTests.PromptHostFixture();
        host.Input.Hold=true;
        await PublishInputFixtureStatusAsync(host);
        await Run("connected-held-pipe",result=>
        {
            Assert.Equal("bridge-unknown-outcome",result.GetProperty("first").GetString());
            Assert.Equal("bridge-unknown-outcome",result.GetProperty("second").GetString());
            Assert.Equal(result.GetProperty("firstId").GetString(),result.GetProperty("secondId").GetString());
        },host.Root);
        Assert.Equal("<paste>connected prompt</paste>",System.Text.Encoding.UTF8.GetString(host.Input.Bytes));
        host.Invoke("RevokeInputLifetime",host.Binding);
        host.Input.Release.TrySetResult(true);
    }

    private static async Task PublishInputFixtureStatusAsync(GmBridgePromptOperationTests.PromptHostFixture host)
    {
        var status=(await host.Rpc(new {command="status"})).GetProperty("status");
        var control=Path.Combine(host.Root,"game_state/control");
        Directory.CreateDirectory(control);
        await File.WriteAllTextAsync(Path.Combine(control,"gm_bridge_status.json"),status.GetRawText());
    }

    internal static async Task Run(string scenario, Action<JsonElement> assert, string sessionRoot = "")
    {
        var root = GmBridgePromptOperationTests.PromptHostFixture.Repo;
        var start = new ProcessStartInfo("pwsh") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-File", Path.Combine(root, "tests/fixtures/GmPromptDelivery/daemon-functions.ps1"), "-RepoRoot", root, "-Scenario", scenario }) start.ArgumentList.Add(arg);
        var owned = Path.Combine(Path.GetTempPath(), "boe-prompt-ps-owner-" + Guid.NewGuid().ToString("N"));
        start.ArgumentList.Add("-OwnedRoot"); start.ArgumentList.Add(owned);
        start.ArgumentList.Add("-SessionRoot"); start.ArgumentList.Add(sessionRoot);
        using var process = Process.Start(start) ?? throw new IOException("Inert PowerShell fixture did not start.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15)); }
        finally
        {
            if (!process.HasExited) { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(); }
            if (Directory.Exists(owned)) Directory.Delete(owned, true);
            Assert.False(Directory.Exists(owned));
        }
        var stderr = await error;
        Assert.True(process.ExitCode == 0, $"Fixture exit {process.ExitCode}: {stderr}");
        Assert.True(string.IsNullOrWhiteSpace(stderr), stderr);
        using var json = JsonDocument.Parse((await output).Trim());
        assert(json.RootElement);
    }
}
