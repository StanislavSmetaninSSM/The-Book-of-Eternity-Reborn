using System.Text.Json;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class GmLateCasNativeTests
{
    [Theory]
    [InlineData("terminal-main-late-cas-prepared-compare")]
    [InlineData("terminal-main-late-cas-prepared-readback")]
    [InlineData("terminal-main-late-cas-running-compare")]
    [InlineData("terminal-main-late-cas-running-readback")]
    [InlineData("terminal-main-late-cas-stopping-compare")]
    [InlineData("terminal-main-late-cas-stopping-readback")]
    [InlineData("terminal-main-late-cas-settled-compare")]
    [InlineData("terminal-main-late-cas-settled-readback")]
    [InlineData("terminal-main-late-cas-stopping-compare-abandoned")]
    [InlineData("terminal-main-late-cas-settled-readback-abandoned")]
    public async Task OriginalLateRecordCasResumesOnlyExactPhaseWithoutDuplicatingNativeEffect(string mode)
    {
        string? folder=null;
        await GmOwnedTerminalLinuxTests.RunAsync(mode,value=>folder=value);
        Assert.NotNull(folder);
        using var doc=JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(folder!,"scenario.json")));
        var x=doc.RootElement;
        foreach(var key in new[]{"ExactConstructorSharing","BothPhysicalScopesReleased","ExactFrozenPhaseBeforeRelease","SingleExactPublicationAndNativeOwner"})
            Assert.True(x.GetProperty(key).GetBoolean());
        if(mode.Contains("-prepared-",StringComparison.Ordinal)||mode.Contains("-running-",StringComparison.Ordinal))
            Assert.True(x.GetProperty("ExactLaunchRelease").GetBoolean());
        else
        {
            Assert.True(x.GetProperty("ExactOriginalWaitPulse").GetBoolean());
            if(mode.EndsWith("-abandoned",StringComparison.Ordinal))
                Assert.True(x.GetProperty("AbandonedPeerSettledWithoutReplay").GetBoolean());
            else Assert.True(x.GetProperty("SamePeerStopReceipt").GetBoolean());
        }
        Assert.Equal(0,x.GetProperty("HostExit").GetInt32());
    }
}
