using System.Text.Json;
using Xunit;
namespace BookOfEternityClient.Tests;
public sealed class GmHeldReadyDiagnosticTests
{
    [Fact]
    public async Task OriginalPreparedRecordCasHold_RenewsSameNativeOwnerBeforeRunning()
    {
        string? folder=null;
        await GmOwnedTerminalLinuxTests.RunAsync("terminal-main-running-cas-contention",value=>folder=value);
        Assert.NotNull(folder);
        using var doc=JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(folder!,"scenario.json")));
        var actual=doc.RootElement;
        foreach(var proof in new[]{"PhysicalScopesReleasedWhileRunningCasWait","ExactColdPreparedStayedHeld","ExactColdNativeRelease"})
            Assert.True(actual.GetProperty(proof).GetBoolean());
        Assert.Equal(0,actual.GetProperty("HostExit").GetInt32());
    }

    [Fact]
    public async Task InitialStoppedRecordCasHold_ReleasesScopesBeforeSingleNativeLaunch()
    {
        string? folder=null;
        await GmOwnedTerminalLinuxTests.RunAsync("terminal-main-prepared-cas-contention",value=>folder=value);
        Assert.NotNull(folder);
        using var doc=JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(folder!,"scenario.json")));
        var actual=doc.RootElement;
        foreach(var proof in new[]{"PhysicalScopesReleasedWhileWaiting","PriorStoppedRetainedBeforeRelease","ExactNextNativePublished"})
            Assert.True(actual.GetProperty(proof).GetBoolean());
        Assert.Equal(0,actual.GetProperty("HostExit").GetInt32());
    }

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
