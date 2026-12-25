using System.Diagnostics;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class GmRelayReusableTests
{
    [Theory]
    [InlineData("read")]
    [InlineData("incomplete")]
    [InlineData("changed-prompt")]
    [InlineData("wrong-queue")]
    [InlineData("changed-request")]
    [InlineData("closed")]
    [InlineData("duplicate")]
    [InlineData("packet-bound")]
    [InlineData("large-packet")]
    [InlineData("missing-adapter")]
    [InlineData("atomic-no-replace")]
    [InlineData("partial-publication")]
    [InlineData("close-unconfirmed")]
    [InlineData("malformed-packet")]
    [InlineData("wrong-turn")]
    [InlineData("changed-authority")]
    [InlineData("repair-read")]
    [InlineData("close-gate-waits")]
    [InlineData("close-gate-cancel")]
    [InlineData("gate-backoff")]
    public async Task WorkerContract_ExactBytesIdentityPublicationAndClose(string scenario)
    {
        var own=Path.Combine(TestRepoPaths.RepoRoot,"TestResults/relay-reusable",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(own);
        var start=new ProcessStartInfo(OperatingSystem.IsWindows()?"python":"python3"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var arg in new[]{Path.Combine(TestRepoPaths.RepoRoot,"tests/fixtures/ProductionMain/relay-reusable-checks.py"),scenario,own})start.ArgumentList.Add(arg);
        using var process=Process.Start(start)!;
        var output=process.StandardOutput.ReadToEndAsync();var error=process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8));
        var log=(await output)+(await error);await File.WriteAllTextAsync(Path.Combine(own,"contract.log"),log);
        Assert.True(process.ExitCode==0,log);
    }

    [Fact]
    public Task ProductionBridge_DetachedReviewerVerdictAndPeerCancel()=>ProductionMainLinuxFixture.RunAsync("production-main-relay-reviewer");

    [Fact]
    public Task ProductionBridge_ConsoleSettingsRetainOriginalOwner()=>ProductionMainLinuxFixture.RunAsync("production-main-relay-reviewer-settings");

    [Fact]
    public Task ProductionBridge_ReviewerReplyBodyPeerLossAndFreshExchange()=>ProductionMainLinuxFixture.RunAsync("production-main-relay-reviewer-reply-loss");

    [Theory]
    [InlineData("production-main-relay-reusable")]
    [InlineData("production-main-relay-consumer-error")]
    [InlineData("production-main-relay-multiline")]
    public Task ProductionBridge_RelocatedWorkerConsumerAndOriginalRetirement(string mode)=>ProductionMainLinuxFixture.RunAsync(mode);
}
