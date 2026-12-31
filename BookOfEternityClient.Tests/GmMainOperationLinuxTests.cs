using Xunit;
namespace BookOfEternityClient.Tests;
public sealed class GmMainOperationLinuxTests
{
    [Theory]
    [InlineData("consumer")]
    [InlineData("dispose")]
    public async Task ActualDaemonReturnObservation_RequiresCompletedConsumer(string mode)
    {
        var start=new System.Diagnostics.ProcessStartInfo("pwsh"){UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var arg in new[]{"-NoProfile","-File",Path.Combine(TestRepoPaths.RepoRoot,"tests/fixtures/GmMainOperation/daemon-return.ps1"),"-RepoRoot",TestRepoPaths.RepoRoot,"-Mode",mode})start.ArgumentList.Add(arg);
        using var process=System.Diagnostics.Process.Start(start)!;
        var output=process.StandardOutput.ReadToEndAsync();var error=process.StandardError.ReadToEndAsync();
        try {await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));}
        finally {if(!process.HasExited){process.Kill(true);await process.WaitForExitAsync();}await Task.WhenAll(output,error);}
        Assert.True(process.ExitCode==0,(await output)+(await error));
    }

    [Fact]
    public async Task ActualRepairWatch_ExactPreEffectHandoffDefersOnlyAfterOriginalClose()
    {
        var start = new System.Diagnostics.ProcessStartInfo("pwsh")
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var arg in new[] { "-NoProfile", "-File", Path.Combine(TestRepoPaths.RepoRoot,
                     "tests/fixtures/GmMainOperation/repair-watch-deferral.ps1"), "-RepoRoot", TestRepoPaths.RepoRoot })
            start.ArgumentList.Add(arg);
        using var process = System.Diagnostics.Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15)); }
        finally
        {
            if (!process.HasExited) { process.Kill(true); await process.WaitForExitAsync(); }
            await Task.WhenAll(output, error);
        }
        Assert.True(process.ExitCode == 0, (await output) + (await error));
    }

    [Fact]
    public Task ActualDaemonSnapshotAfterStop_RefusesEndAndClosesOriginal()=>
        GmOwnedTerminalLinuxTests.RunAsync("terminal-main-operation-helper-snapshot-stopping");

    [Theory]
    [InlineData("Process-TurnCore")]
    [InlineData("Process-QteEffectResolutionRequestCore")]
    public async Task ActualDaemonFinally_PreservesPrimaryAndResetsLocalState(string function)
    {
        var start=new System.Diagnostics.ProcessStartInfo("pwsh"){UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var arg in new[]{"-NoProfile","-File",Path.Combine(TestRepoPaths.RepoRoot,"tests/fixtures/GmMainOperation/daemon-finally.ps1"),"-RepoRoot",TestRepoPaths.RepoRoot,"-FunctionName",function})start.ArgumentList.Add(arg);
        using var process=System.Diagnostics.Process.Start(start)!;
        var output=process.StandardOutput.ReadToEndAsync();var error=process.StandardError.ReadToEndAsync();
        try {await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));}
        finally {if(!process.HasExited){process.Kill(true);await process.WaitForExitAsync();}await Task.WhenAll(output,error);}
        Assert.True(process.ExitCode==0,(await output)+(await error));
    }

    [Theory]
    [InlineData("same")]
    [InlineData("run")]
    [InlineData("generation")]
    [InlineData("epoch")]
    [InlineData("host")]
    [InlineData("boot")]
    [InlineData("backend")]
    [InlineData("root")]
    public Task OriginalClient_ExpectedRunIdentityRefusesBeforeConnecting(string coordinate) =>
        GmOwnedTerminalLinuxTests.RunAsync("terminal-main-operation-expected-client-" + coordinate);
    [Theory]
    [InlineData("same")]
    [InlineData("run")]
    [InlineData("generation")]
    [InlineData("epoch")]
    [InlineData("host")]
    [InlineData("boot")]
    [InlineData("backend")]
    [InlineData("root")]
    public Task OriginalOwner_ExpectedRunIdentityRefusesBeforeMint(string coordinate) =>
        GmOwnedTerminalLinuxTests.RunAsync("terminal-main-operation-expected-run-" + coordinate);

    [Theory]
    [InlineData("terminal-main-operation-explicit-failed-finalization")]
    [InlineData("terminal-main-operation-explicit-cancelled-finalization")]
    public async Task ActualAdapter_ExplicitOutcomeSurvivesFinalization(string mode)=>await GmOwnedTerminalLinuxTests.RunAsync(mode);
    [Fact]
    public async Task OriginalOwner_ActualPipeRetainsParticipatingOperation()=>await GmOwnedTerminalLinuxTests.RunAsync("terminal-main-operation-positive");
    [Theory]
    [InlineData("terminal-main-operation-retain-race")]
    [InlineData("terminal-main-operation-cancel-closing")]
    [InlineData("terminal-main-operation-failed-clean-closing")]
    public async Task OriginalClient_FinalizationBoundary(string mode)=>await GmOwnedTerminalLinuxTests.RunAsync(mode);
    [Theory]
    [InlineData("terminal-main-operation-close-reply-loss")]
    [InlineData("terminal-main-operation-escaped-borrow")]
    public async Task OriginalClient_ContinuationBoundary(string mode)=>await GmOwnedTerminalLinuxTests.RunAsync(mode);
    [Theory]
    [InlineData("terminal-main-operation-successful-finalization")]
    [InlineData("terminal-main-operation-shutdown-identity")]
    public async Task OriginalClient_ReviewClosingBoundary(string mode)=>await GmOwnedTerminalLinuxTests.RunAsync(mode);
    [Theory]
    [InlineData("terminal-main-operation-helper-timeout")]
    [InlineData("terminal-main-operation-helper-stall")]
    [InlineData("terminal-main-operation-helper-stopping")]
    public async Task ActualHelper_ControlledLiveBoundary(string mode)=>await GmOwnedTerminalLinuxTests.RunAsync(mode);
    [Theory]
    [InlineData("terminal-main-operation-helper-caught-loss")]
    [InlineData("terminal-main-operation-helper-timeout-reply-loss")]
    public Task ActualHelper_OriginalConnectionLossBoundary(string mode)=>GmOwnedTerminalLinuxTests.RunAsync(mode);
    [Fact]
    public async Task OriginalHelper_UnsentOversizedCommandCanClose()=>await GmOwnedTerminalLinuxTests.RunAsync("terminal-main-operation-helper-oversized");
    [Theory]
    [InlineData("terminal-main-operation-status-fault")]
    [InlineData("terminal-main-operation-status-stall")]
    public async Task OriginalOwner_StatusRetirementFaultBoundary(string mode)=>await GmOwnedTerminalLinuxTests.RunAsync(mode);
    [Theory]
    [InlineData("terminal-main-operation-omitted-close")]
    [InlineData("terminal-main-operation-activation-exit")]
    [InlineData("terminal-main-operation-client-positive")]
    [InlineData("terminal-main-operation-query")]
    [InlineData("terminal-main-operation-shutdown")]
    public async Task OriginalOwner_ActualParticipatingBoundary(string mode)=>await GmOwnedTerminalLinuxTests.RunAsync(mode);
    [Fact]
    public Task OriginalOwner_StatusAdmission()=>GmOwnedTerminalLinuxTests.RunAsync("terminal-main-operation-status-admission");
}
