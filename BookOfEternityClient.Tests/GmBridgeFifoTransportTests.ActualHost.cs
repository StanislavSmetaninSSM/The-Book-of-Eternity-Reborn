using Xunit;
namespace BookOfEternityClient.Tests;
public sealed partial class GmBridgeFifoTransportTests
{
    [Fact]
    public async Task ActualHost_MainOriginalCloseAndShippedLauncherDiagnosticsShutdown()
        => await GmOwnedTerminalLinuxTests.RunAsync("terminal-main-consumer-fifo");

    [Theory]
    [InlineData("terminal-main-status-steady-cadence")]
    [InlineData("terminal-main-status-slow-cadence")]
    [InlineData("terminal-main-status-not-ready-cadence")]
    public async Task ActualHost_SteadyReadyStatusDoesNotRepeatCanonicalPublicationEveryPoll(string scenario)
        => await GmOwnedTerminalLinuxTests.RunAsync(scenario);

    [Fact]
    public async Task ActualHost_IdleObservationWaitsOriginalMainRecordHoldAfterActive()
        => await GmOwnedTerminalLinuxTests.RunAsync("terminal-main-idle-active-record");

    [Fact]
    public async Task ActualHost_BoundPublicSyncReadWaitsForExactPublicationReadLock()
        => await GmOwnedTerminalLinuxTests.RunAsync("terminal-main-bound-read-quiescence");

    [Fact]
    public async Task ActualHost_BoundDirectResponseValidationWaitsForExactHeldInventory()
        => await GmOwnedTerminalLinuxTests.RunAsync("terminal-main-bound-direct-validation");

    [Fact]
    public async Task ActualHost_DaemonHeartbeatWaitsForExactActiveMainRecord()
        => await GmOwnedTerminalLinuxTests.RunAsync("terminal-main-daemon-heartbeat-active-record");

    [Fact]
    public async Task ActualHost_LoadStopAndNoReplacementFinishRetainOneOriginalStream()
        => await GmOwnedTerminalLinuxTests.RunAsync("terminal-main-consumer-load-fifo");

}
