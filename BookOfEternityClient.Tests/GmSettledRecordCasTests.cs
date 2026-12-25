using System.Text.Json;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class GmSettledRecordCasTests
{
    [Theory]
    [InlineData("terminal-main-settled-cas-release")]
    [InlineData("terminal-main-settled-cas-abandoned")]
    public async Task OriginalCommittedStop_WaitsForSettledRecordWithoutNativeReplay(string mode)
    {
        string? folder=null;
        await GmOwnedTerminalLinuxTests.RunAsync(mode,value=>folder=value);
        Assert.NotNull(folder);
        using var doc=JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(folder!,"scenario.json")));
        var x=doc.RootElement;
        foreach(var key in new[]{"ExactConstructorSharing","ExactPostcommitPulseAndNativeExit","BothPhysicalScopesReleased","ExactStoppingRetained","SameOriginalSettled"})
            Assert.True(x.GetProperty(key).GetBoolean());
        Assert.True(x.GetProperty(mode=="terminal-main-settled-cas-abandoned"
            ?"AbandonedCommittedPeerSettledWithoutReplay":"SamePeerExactReceipt").GetBoolean());
        Assert.Equal(0,x.GetProperty("HostExit").GetInt32());
    }
}
