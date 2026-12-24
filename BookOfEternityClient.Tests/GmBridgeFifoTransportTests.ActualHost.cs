using Xunit;
namespace BookOfEternityClient.Tests;
public sealed partial class GmBridgeFifoTransportTests
{
    [Fact]
    public async Task ActualHost_MainOriginalCloseAndShippedLauncherDiagnosticsShutdown()
        => await GmOwnedTerminalLinuxTests.RunAsync("terminal-main-consumer-fifo");

    [Fact]
    public async Task ActualHost_SteadyReadyStatusDoesNotRepeatCanonicalPublicationEveryPoll()
        => await GmOwnedTerminalLinuxTests.RunAsync("terminal-main-status-steady-cadence");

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
