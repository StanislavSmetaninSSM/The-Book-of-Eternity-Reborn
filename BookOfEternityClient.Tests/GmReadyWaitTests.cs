using System.Text.Json;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class GmReadyWaitTests
{
    [Fact]
    public async Task OriginalActiveReadyWaitSurvivesOverlappingMainRecordAndCanonicalHolder()
    {
        string? folder=null;
        await GmOwnedTerminalLinuxTests.RunAsync("terminal-main-held-ready-overlap",value=>folder=value);
        Assert.NotNull(folder);
        using var doc=JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(folder!,"scenario.json")));
        var actual=doc.RootElement;
        Assert.True(actual.GetProperty("OverlappingMainRecordHeld").GetBoolean());
        // The nominal 13 s Task.Delay sum may complete milliseconds early.
        // Require an observed hold well beyond the production 10 s quiet bound.
        Assert.True(actual.GetProperty("MainRecordOverlapSeconds").GetDouble()>=12.5);
        Assert.True(actual.GetProperty("OriginalReadyWaitProgress").GetInt32()>=2);
        Assert.True(actual.GetProperty("OneOriginalReadyBodyAndClose").GetBoolean());
        Assert.True(actual.GetProperty("HolderCloseObserved").GetBoolean());
        Assert.True(actual.GetProperty("Success").GetBoolean());
        // Diagnostic DATA must join the original helper's actual ordered
        // boundaries and never stand in for the existing behavioral proof.
        using var helper=JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(folder!,"held-ready-success.stdout.json")));
        const string prefix="BOE_MAIN_OPERATION_MARKER ";
        var allMarkers=helper.RootElement.GetProperty("managedDiagnostic").GetString()!
            .Split('\n',StringSplitOptions.RemoveEmptyEntries)
            .Where(line=>line.StartsWith(prefix,StringComparison.Ordinal))
            .Select(line=>JsonSerializer.Deserialize<JsonElement>(line[prefix.Length..]))
            .ToArray();
        // This same debug channel may observe later command acquisition.
        // The Ready diagnostic concerns only the original prefix, including
        // the one actual Ready written marker.
        var readyIndex=Array.FindIndex(allMarkers,row=>row.GetProperty("Stage").GetString()=="helper-ready-written");
        Assert.True(readyIndex>=0);
        var markers=allMarkers.Take(readyIndex+1).ToArray();
        var stages=new[]{"ready-main-acquire-enter","active-received","ready-main-acquire-return",
            "ready-generation-lease-enter","ready-canonical-physical-opened",
            "ready-canonical-before-recovery-check-enter","ready-canonical-before-recovery-check-return",
            "ready-canonical-local-recovery-enter","ready-canonical-local-recovery-return",
            "ready-canonical-after-recovery-check-enter","ready-canonical-after-recovery-check-return",
            "ready-generation-lease-return","ready-generation-read-enter","ready-generation-read-return",
            "ready-generation-release-enter","ready-generation-release-return",
            "ready-bound-core-enter","ready-original-body-enter","helper-before-ready","helper-ready-written"};
        var last=-1;
        var active=Assert.Single(markers,row=>row.GetProperty("Stage").GetString()=="active-received");
        foreach(var stage in stages)
        {
            var marker=Assert.Single(markers,row=>row.GetProperty("Stage").GetString()==stage);
            Assert.Equal(active.GetProperty("Nonce").GetString(),marker.GetProperty("Nonce").GetString());
            Assert.Equal(active.GetProperty("ProcessId").GetInt32(),marker.GetProperty("ProcessId").GetInt32());
            var index=Array.FindIndex(markers,row=>row.GetProperty("Stage").GetString()==stage);
            Assert.True(index>last,"Original diagnostic phase order changed: "+stage);
            last=index;
        }
    }

    [Fact]
    public Task ProductionOriginalReadyWaitSurvivesActualQuiescentWorkerLedgerAndMainRecordOverlap() =>
        ProductionMainLinuxFixture.RunAsync("production-main-ready-worker-ledger-overlap");

    [Fact]
    public Task ProductionOriginalReadyCancellationDuringActualWorkerLedgerAndMainRecordOverlapDoesNotApplyBody() =>
        ProductionMainLinuxFixture.RunAsync("production-main-ready-worker-ledger-cancel");

    [Theory]
    [InlineData("production-main-ready-worker-ledger-stress-overlap")]
    [InlineData("production-main-ready-worker-ledger-stress-cancel")]
    public Task ProductionOriginalReadySurvivesProlongedRecordContentionOrCancelsWithoutBody(string mode) =>
        ProductionMainLinuxFixture.RunAsync(mode);

    [Theory]
    [InlineData("production-main-stop-pin-drain-wait")]
    [InlineData("production-main-stop-pin-drain-loss")]
    public Task ProductionOriginalScopedStopWaitsForActivePinOrRefusesLoss(string mode) =>
        ProductionMainLinuxFixture.RunAsync(mode);

    [Theory]
    [InlineData("terminal-main-held-ready-success")]
    [InlineData("terminal-main-held-ready-eof")]
    [InlineData("terminal-main-held-ready-premature")]
    public async Task OriginalActiveHelperWaitsForCurrentGenerationOrRetiresOnEof(string mode)
    {
        string? folder=null;
        await GmOwnedTerminalLinuxTests.RunAsync(mode,value=>folder=value);
        Assert.NotNull(folder);
        using var doc=JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(folder!,"scenario.json")));
        var actual=doc.RootElement;
        if(mode.EndsWith("-success",StringComparison.Ordinal))
        {
            Assert.True(actual.GetProperty("OriginalReadyWaitProgress").GetInt32()>=2);
            Assert.True(actual.GetProperty("HeldPastOriginalBudgets").GetDouble()>=12);
            Assert.True(actual.GetProperty("OneOriginalReadyBodyAndClose").GetBoolean());
            Assert.True(actual.GetProperty("HolderCloseObserved").GetBoolean());
        }
        else
        {
            Assert.True(actual.GetProperty(mode.EndsWith("-premature",StringComparison.Ordinal)?
                "PrematureCommandRefusedBeforeReady":"OriginalEofRetiredBeforeHolderRelease").GetBoolean());
            Assert.True(actual.GetProperty("FreshOriginalPinAfterEof").GetBoolean());
        }
        Assert.True(actual.GetProperty("Success").GetBoolean());
    }
}
