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
    public async Task GuardedIdleObservationPreservesStatusAndOriginalFailure(string scenario)
    {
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
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(12));
        Assert.True(process.ExitCode == 0, (await stdout) + (await stderr));
    }
}
