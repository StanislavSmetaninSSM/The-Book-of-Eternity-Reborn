using System.Text.Json;
using Xunit;
namespace BookOfEternityClient.Tests;
public sealed class GmHeldReadyDiagnosticTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OriginalCanonicalHoldReleasedByActualHelperStdinClose(bool coldPrepared)
    {
        if(coldPrepared)
        {
            string? coldFolder=null;
            await GmOwnedTerminalLinuxTests.RunAsync("terminal-main-status-initial-prepared",value=>coldFolder=value);
            Assert.NotNull(coldFolder);
            using var proofDoc=JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(coldFolder!,"scenario.json")));
            var actual=proofDoc.RootElement;
            Assert.True(actual.GetProperty("ExactColdPreparedStayedHeld").GetBoolean());
            Assert.True(actual.GetProperty("ExactColdNativeRelease").GetBoolean());
            Assert.Equal(0,actual.GetProperty("HostExit").GetInt32());
            return;
        }
        // Historical category identity retained; acceptance now requires actual
        // cancellation plus the original serialized publication-loop provenance.
        string? folder=null;
        await GmOwnedTerminalLinuxTests.RunAsync("terminal-main-held-ready",value=>folder=value);
        Assert.NotNull(folder);
        var proof=GmHeldReadyStatusOracle.Verify(
            await File.ReadAllTextAsync(Path.Combine(folder!,"scenario.json")),
            await File.ReadAllTextAsync(Path.Combine(folder!,"guardian.log")));
        await File.WriteAllTextAsync(Path.Combine(folder!,"held-ready-status-provenance.json"),proof);
    }
}
