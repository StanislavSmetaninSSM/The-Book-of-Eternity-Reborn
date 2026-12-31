using Xunit;
namespace BookOfEternityClient.Tests;
public sealed class GmConsoleRuntimeAdmissionTests
{
    [Fact]
    public Task ActualConsoleContinue_RealPtyPlayerAndExitRetainOriginalOwner()=>
        ProductionMainLinuxFixture.RunAsync("production-main-console-continue-pty");
    [Fact]
    public Task SameClient_LocalMenuAdmissionThenRemoteOwner_ReentersCurrentSession()=>
        ProductionMainLinuxFixture.RunAsync("production-main-local-remote-consumer");
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task SameClient_RetiredWorkerOriginalBoundCloseWaitsPhysicalHolder(bool ready)=>
        ProductionMainLinuxFixture.RunAsync(ready?"production-main-local-remote-consumer-held-ready":"production-main-local-remote-consumer-held-idle");
    [Fact]
    public Task ActualHasCurrentSession_DeferredPublicationRetainsOriginalAdmission()=>
        ProductionMainLinuxFixture.RunAsync("production-main-console-pending-availability");
    [Fact]
    public Task ActualConsoleNormalizationAndRefresh_CloseOriginalPinsAndRefuseStopping()=>
        ProductionMainLinuxFixture.RunAsync("production-main-console-runtime");
    [Fact]
    public Task ActualConsoleContinue_MissingOutputReadReachesPlayerAndReturnsToMenu()=>
        ProductionMainLinuxFixture.RunAsync("production-main-console-continue");
}
