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
}
