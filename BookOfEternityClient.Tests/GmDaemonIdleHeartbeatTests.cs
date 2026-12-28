using System.Diagnostics;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class GmDaemonIdleHeartbeatTests
{
    [Theory]
    [InlineData("busy")]
    [InlineData("lost")]
    [InlineData("missing")]
    [InlineData("recent")]
    [InlineData("due")]
    [InlineData("receipt")]
    [InlineData("held-active-status")]
    [InlineData("active-status-prebody-deferral")]
    [InlineData("idle-record-wait-progress")]
    public async Task GuardedIdleObservationPreservesStatusAndOriginalFailure(string scenario)
    {
        if (scenario == "held-active-status" && !OperatingSystem.IsLinux()) return;
        var root = TestRepoPaths.RepoRoot;
        var start = new ProcessStartInfo("pwsh")
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var argument in new[] { "-NoProfile", "-File",
            Path.Combine(root, "tests/fixtures/ProductionMain/daemon-idle-heartbeat.ps1"),
            "-RepoRoot", root, "-Scenario", scenario })
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(scenario=="held-active-status"?35:12)); }
        finally
        {
            if (!process.HasExited) { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(); }
        }
        Assert.True(process.ExitCode == 0, (await stdout) + (await stderr));
    }

    [Theory]
    [InlineData("late-idle")]
    [InlineData("late-effectful")]
    [InlineData("eof")]
    [InlineData("bad-late-idle")]
    public async Task IdleObservationRetainsSameLateReplyWithoutRelaxingEffectfulTimeout(string scenario)
    {
        var root = TestRepoPaths.RepoRoot;
        var start = new ProcessStartInfo("pwsh")
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var argument in new[] { "-NoProfile", "-File",
            Path.Combine(root, "tests/fixtures/ProductionMain/daemon-idle-original-reply-wait.ps1"),
            "-RepoRoot", root, "-Scenario", scenario })
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30)); }
        finally
        {
            if (!process.HasExited) { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(); }
        }
        Assert.True(process.ExitCode == 0, (await stdout) + (await stderr));
    }

    [Fact]
    public async Task RepeatedTypedIdleDeferralPacesOneEarlyHintAndPreservesFailure()
    {
        var root = TestRepoPaths.RepoRoot;
        var start = new ProcessStartInfo("pwsh")
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var argument in new[] { "-NoProfile", "-File",
            Path.Combine(root, "tests/fixtures/ProductionMain/daemon-idle-deferred-pacing.ps1"),
            "-RepoRoot", root })
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15)); }
        finally
        {
            if (!process.HasExited) { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(); }
        }
        Assert.True(process.ExitCode == 0, (await stdout) + (await stderr));
    }

    [Theory]
    [InlineData("selected")]
    [InlineData("replacement")]
    [InlineData("unkeyed")]
    [InlineData("deferred")]
    [InlineData("unknown")]
    [InlineData("source-drift")]
    [InlineData("source-absent")]
    public async Task SelectedPendingTurnUsesOriginalWaitWithoutAdoptingAnotherOwner(string scenario)
    {
        var root = TestRepoPaths.RepoRoot;
        var start = new ProcessStartInfo("pwsh")
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var argument in new[] { "-NoProfile", "-File",
            Path.Combine(root, "tests/fixtures/ProductionMain/daemon-pending-turn-wait.ps1"),
            "-RepoRoot", root, "-Scenario", scenario })
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15)); }
        finally
        {
            if (!process.HasExited) { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(); }
        }
        Assert.True(process.ExitCode == 0, (await stdout) + (await stderr));
    }

    [Theory]
    [InlineData("pending")]
    [InlineData("ready")]
    [InlineData("conflict")]
    [InlineData("stale")]
    [InlineData("source-drift")]
    [InlineData("source-absent")]
    [InlineData("post-signal-drift")]
    [InlineData("malformed-retry")]
    [InlineData("ready-between")]
    [InlineData("consumed-after-signal")]
    [InlineData("paced60")]
    [InlineData("paced17")]
    public async Task TerminalWaitCohortRetainsOriginalAuthorityWithoutRedundantReads(string scenario)
    {
        var root = TestRepoPaths.RepoRoot;
        var start = new ProcessStartInfo("pwsh")
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var argument in new[] { "-NoProfile", "-File",
            Path.Combine(root, "tests/fixtures/ProductionMain/daemon-terminal-wait-cohort.ps1"),
            "-RepoRoot", root, "-Scenario", scenario })
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15)); }
        finally
        {
            if (!process.HasExited) { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(); }
        }
        Assert.True(process.ExitCode == 0, (await stdout) + (await stderr));
    }

}
