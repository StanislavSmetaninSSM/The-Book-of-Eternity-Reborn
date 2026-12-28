using System.Text.Json;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class GmStopRecordCasTests
{
    [Theory]
    [InlineData("terminal-main-stop-lock-drift-physical")]
    [InlineData("terminal-main-stop-lock-drift-opening")]
    public async Task OriginalStop_RefusesReplacementOfOccupiedCanonicalFile(string mode)
    {
        string? folder=null;
        await GmOwnedTerminalLinuxTests.RunAsync(mode,value=>folder=value);
        Assert.NotNull(folder);
        using var doc=JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(folder!,"scenario.json")));
        var x=doc.RootElement;
        foreach(var key in new[]{"ExactConstructorSharing","ExactWaitPulse","DistinctPhysicalIdentities",
            "HolderStillAlive","ExactIdentityRefusal","OriginalRunningPreserved","DistinctCleanupStop"})
            Assert.True(x.GetProperty(key).GetBoolean());
        Assert.False(x.GetProperty("OriginalAdvancedWhileHeld").GetBoolean());
        Assert.Equal(0,x.GetProperty("HostExit").GetInt32());
    }

    [Theory]
    [InlineData("terminal-main-stop-cas-release")]
    [InlineData("terminal-main-stop-cas-legacy")]
    [InlineData("terminal-main-stop-cas-cancel")]
    [InlineData("terminal-main-stop-cas-status-overlap")]
    public async Task OriginalStop_WaitsBeforeFirstMetadataBoundaryAndDoesNotReplay(string mode)
    {
        string? folder=null;
        await GmOwnedTerminalLinuxTests.RunAsync(mode,value=>folder=value);
        Assert.NotNull(folder);
        using var doc=JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(folder!,"scenario.json")));
        var x=doc.RootElement;
        foreach(var proof in new[]{"ExactConstructorSharing","OriginalStatusAtGate","OriginalRunningUnchangedWhileHeld","SingleExactStop"})
            Assert.True(x.GetProperty(proof).GetBoolean());
        if(mode=="terminal-main-stop-cas-status-overlap")
        {
            Assert.True(x.GetProperty("OriginalStatusOwnsCanonical").GetBoolean());
            Assert.True(x.GetProperty("StopWaitedOriginalStatusCanonical").GetBoolean());
        }
        else Assert.True(x.GetProperty("PhysicalCanonicalReleasedWhileWaiting").GetBoolean());
        if(mode!="terminal-main-stop-cas-legacy")Assert.True(x.GetProperty("ExactWaitPulse").GetBoolean());
        if(mode=="terminal-main-stop-cas-cancel")
        {
            Assert.True(x.GetProperty("AbandonedPeerHadNoLateEffect").GetBoolean());
            Assert.True(x.GetProperty("FreshExactPinAfterCancellation").GetBoolean());
        }
        Assert.Equal(0,x.GetProperty("HostExit").GetInt32());
    }
}
