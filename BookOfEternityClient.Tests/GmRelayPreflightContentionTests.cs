using System.Diagnostics;
using System.Text.Json;
using BookOfEternityClient.Configuration;
using BookOfEternityClient.Core;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BookOfEternityClient.Tests;

// Real maintained fixed consumer, original dedicated helper and physical
// holder. This isolated local owner control is not a live accepted game turn.
public sealed class GmRelayPreflightContentionTests
{
    [Theory]
    [InlineData("target")]
    [InlineData("witness")]
    [InlineData("target-drift")]
    [InlineData("target-malformed")]
    public async Task ActualRelayPreflightWaitsOrRejectsChangedOriginalWitness(string mode)
    {
        Assert.True(OperatingSystem.IsLinux());
        var own=Path.Combine("/tmp","rp-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(own);
        var files=new FileSystemManager(own,NullLogger<FileSystemManager>.Instance);
        files.EnsureDirectoryStructure();
        var settings=new GameSettings{MusicEnabled=false,SoundEnabled=false,GmBridgeAutoStart=false};
        File.WriteAllText(Path.Combine(files.GameSessionPath,"config.json"),JsonSerializer.Serialize(settings));
        await new StateManager(files,settings,NullLogger<StateManager>.Instance).BootstrapLocalStorageAsync();
        var repo=TestRepoPaths.RepoRoot;
        async Task<int> Run(string exe,string[] args,string log,int seconds)
        {
            var start=new ProcessStartInfo(exe){UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true};
            foreach(var a in args)start.ArgumentList.Add(a);
            using var p=Process.Start(start)!;
            await LinuxFallbackSupervisorTests.NativeRun.ObserveBuild(p,TimeSpan.FromSeconds(seconds),Path.Combine(own,log));
            return p.ExitCode;
        }
        Assert.Equal(0,await Run("pwsh",["-NoProfile","-File",Path.Combine(repo,"scripts/build-linux-supervisor.ps1"),"-OutputDirectory",own,"-IncludeHostGuardian"],"prepare.log",40));
        var code=await Run(Path.Combine(own,"host-guardian"),["--live-turn",Path.Combine(own,"guardian.json"),"255000","/usr/bin/python3",Path.Combine(repo,"tests/fixtures/ProductionMain/relay-preflight-contention-checks.py"),mode,own],"scenario.log",260);
        using var guardian=JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(own,"guardian.json")));
        var g=guardian.RootElement;
        Assert.True(g.GetProperty("echild").GetBoolean());
        Assert.Equal(0,g.GetProperty("emergencySignals").GetInt32());
        Assert.Equal(0,g.GetProperty("failures").GetInt32());
        Assert.False(g.GetProperty("deadline").GetBoolean());
        var diagnostic=await File.ReadAllTextAsync(Path.Combine(own,"scenario.log"));
        Assert.True(code==0,diagnostic);
        Assert.True(g.GetProperty("driverExitCode").GetInt32()==0,diagnostic);
    }
}
