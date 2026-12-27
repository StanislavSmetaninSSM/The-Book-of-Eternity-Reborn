using System.Diagnostics;
using System.Text.Json;
using Xunit;
namespace BookOfEternityClient.Tests;
public sealed class GmRelayTransportTests
{
    [Fact]
    public async Task ActualDriver_RetainsTurnReceiptAndRefusesUnclosedRollback()
    {
        var start=new ProcessStartInfo("/usr/bin/python3"){UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true};
        start.ArgumentList.Add(Path.Combine(TestRepoPaths.RepoRoot,"tests/fixtures/ProductionMain/relay-driver-checks.py"));
        using var p=Process.Start(start)!;var stdout=p.StandardOutput.ReadToEndAsync();var stderr=p.StandardError.ReadToEndAsync();
        await p.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8));Assert.True(p.ExitCode==0,(await stdout)+(await stderr));
    }
    [Theory]
    [InlineData("paste")]
    [InlineData("large-prompt")]
    [InlineData("long-session")]
    [InlineData("partial-apply")]
    [InlineData("once")]
    [InlineData("wrong-reply")]
    [InlineData("stale")]
    [InlineData("close-held-child")]
    [InlineData("close-before-snapshot")]
    [InlineData("started-metadata-failure")]
    [InlineData("guardian-budgets")]
    [InlineData("capture-witness-held")]
    [InlineData("capture-gate-held")]
    [InlineData("capture-gate-close")]
    [InlineData("capture-witness-close")]
    [InlineData("reply-witness-held")]
    [InlineData("reply-witness-replaced")]
    [InlineData("reply-witness-close")]
    [InlineData("worker-witness-held")]
    [InlineData("worker-witness-close")]
    public async Task RealRelay_IsolatedTransportAndClosure(string mode)
    {
        var repo=TestRepoPaths.RepoRoot;
        var own=Path.Combine("/tmp","rt-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(own);
        async Task<int> Run(string executable,string[] arguments,string log,int seconds=40)
        {
            var start=new ProcessStartInfo(executable){UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true};
            foreach(var a in arguments)start.ArgumentList.Add(a);
            using var p=Process.Start(start)!;
            await LinuxFallbackSupervisorTests.NativeRun.ObserveBuild(p,TimeSpan.FromSeconds(seconds),Path.Combine(own,log));return p.ExitCode;
        }
        Assert.Equal(0,await Run("pwsh",["-NoProfile","-File",Path.Combine(repo,"scripts/build-linux-supervisor.ps1"),"-OutputDirectory",own,"-IncludeHostGuardian"],"prepare.log"));
        var guardian=Path.Combine(own,"host-guardian");
        var longCapture=mode=="capture-gate-held";
        var arguments=new List<string>();
        // Hold the real queue gate beyond the bridge's 15s observation budget,
        // then allow the next common acquisition attempt; this is not gameplay.
        if(longCapture)arguments.Add("--live-turn");
        arguments.AddRange([Path.Combine(own,"guardian.json"),longCapture?"50000":"15000","/usr/bin/python3",Path.Combine(repo,"tests/fixtures/ProductionMain/relay-transport-checks.py"),mode,own,guardian]);
        var code=await Run(guardian,arguments.ToArray(),"scenario.log",longCapture?55:20);
        using var proof=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(own,"guardian.json")));
        Assert.True(proof.RootElement.GetProperty("echild").GetBoolean());
        Assert.Equal(0,proof.RootElement.GetProperty("emergencySignals").GetInt32());
        Assert.Equal(0,proof.RootElement.GetProperty("failures").GetInt32());
        Assert.False(proof.RootElement.GetProperty("deadline").GetBoolean());
        Assert.True(proof.RootElement.GetProperty("driverExitCode").GetInt32()==0,File.ReadAllText(Path.Combine(own,"scenario.log")));
        Assert.True(code==0,File.ReadAllText(Path.Combine(own,"scenario.log")));
    }
}
