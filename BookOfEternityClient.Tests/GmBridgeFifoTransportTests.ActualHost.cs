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
    public async Task ActualHost_BoundCanonicalOpeningDoesNotLetLaterReaderOvertake()
        => await GmOwnedTerminalLinuxTests.RunAsync("terminal-main-bound-canonical-fairness");

    [Fact]
    public async Task ActualHost_BoundOpeningGateWaitDoesNotLetLaterReaderOvertake()
        => await GmOwnedTerminalLinuxTests.RunAsync("terminal-main-bound-opening-gate-fairness");

    [Fact]
    public async Task ActualHost_TwoBoundOpeningWaitersRetainVisibleOrder()
        => await GmOwnedTerminalLinuxTests.RunAsync("terminal-main-bound-opening-gate-two-waiters");

    [Fact]
    public async Task ActualHost_AlreadyEstablishedFinalizationSurvivesVisibleOpeningWaiter()
        => await GmOwnedTerminalLinuxTests.RunAsync("terminal-main-bound-opening-finalization");

    [Fact]
    public async Task ActualHost_OpeningTicketRetirementWakesNextOriginalWithoutTimerGap()
        => await GmOwnedTerminalLinuxTests.RunAsync("terminal-main-bound-opening-retirement-wake");

    [Fact]
    public async Task ActualHost_OpeningTicketRetirementWithNotificationUnavailableKeepsTimerFallback()
        => await GmOwnedTerminalLinuxTests.RunAsync("terminal-main-bound-opening-retirement-fallback");

    [Fact]
    public async Task ActualHost_StatusAndDiagnosticsRemainResponsiveDuringPreGrantOriginalRead()
        => await GmOwnedTerminalLinuxTests.RunAsync("terminal-main-status-during-held-read");

    [Fact]
    public async Task ActualHost_BoundPublicSyncReadWaitsForExactPublicationReadLock()
        => await GmOwnedTerminalLinuxTests.RunAsync("terminal-main-bound-read-quiescence");

    [Theory]
    [InlineData("terminal-main-bound-direct-validation")]
    [InlineData("terminal-main-bound-direct-validation-replaced")]
    [InlineData("terminal-main-bound-direct-validation-missing")]
    public async Task ActualHost_BoundDirectResponseValidationWaitsForExactHeldInventory(string mode)
        => await GmOwnedTerminalLinuxTests.RunAsync(mode);

    [Fact]
    public async Task ActualHost_DaemonHeartbeatWaitsForExactActiveMainRecord()
        => await GmOwnedTerminalLinuxTests.RunAsync("terminal-main-daemon-heartbeat-active-record");

    [Fact]
    public async Task ActualHost_LoadStopAndNoReplacementFinishRetainOneOriginalStream()
        => await GmOwnedTerminalLinuxTests.RunAsync("terminal-main-consumer-load-fifo");

}
