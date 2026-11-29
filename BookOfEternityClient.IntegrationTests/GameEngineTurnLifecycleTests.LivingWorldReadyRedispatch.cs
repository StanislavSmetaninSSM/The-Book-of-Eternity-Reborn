using System.Text.Json.Nodes;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed partial class GameEngineTurnLifecycleTests
{
    [Theory]
    [InlineData(false, "invalid_repair_ready_json")]
    [InlineData(true, "mismatched_repair_ready_context")]
    public async Task LivingWorldReadyRedispatch_PreservesRestoredFullTurnRepair(
        bool wrongRequest, string readyError)
    {
        using var owned = new CleanupOwnedFixture(_rootPath, line => _directGachaOutput?.WriteLine(line));
        const string sessionId = "session-living-world-ready";
        const string requestId = "request-living-world-ready";
        const int turnNumber = 42;
        const string soulPath = "game_state/meta/soul_state.json";
        const string readyPath = "game_state/control/validation_repair_ready.json";
        const string reportPath = MortalLivingWorldSource.ReportPath;
        const string issueCode = "mortal_living_world_late_test_discrepancy";

        await WriteJsonAsync(soulPath, new { currentRealm = "Mortal World", currentIncarnation = 2 });
        await WriteJsonAsync($"game_state/control/pending_turn_snapshot/{soulPath}",
            new { currentRealm = "Mortal World", currentIncarnation = 2 });
        await WritePendingTurnSnapshotManifestAsync(sessionId, requestId, turnNumber, soulPath);
        await WriteJsonAsync("input/turn_request.json", new { sessionId, requestId, turnNumber });
        var manifest = await _fs.ReadFileBytesAsync(LiveTurnPreparationService.PendingTurnSnapshotManifestPath);
        var authority = await _fs.ReadFileBytesAsync(PendingTurnSnapshotAuthority.AuthorityPath);
        Assert.NotNull(manifest);
        Assert.NotNull(authority);
        var engine = CreateGameEngine(new QueuedConsoleInputSource([]));
        var rollback = await InvokePrivateTaskResultAsync(engine, "CreatePreTurnBackup", "living_world_ready");
        var generation = await GetOrCreateSessionGenerationAsync();
        // Repair dispatch owns restoring this rejected submission. Semantic validation
        // of the GM's before/after turns is not part of this transport-boundary test.
        await _fs.WriteFileAtomicAsync(reportPath, "{}");

        var issue = new ValidationIssue(reportPath, IssueSeverity.Error,
            "The assessed reply conflicts with the settled map.", code: issueCode);
        var repairTask = InvokePrivateAsync<bool>(engine, "WaitForContractRepairAsync",
            "assessed mortal turn", new List<ValidationIssue> { issue }, 1, rollback, generation,
            null, null, null, null, null, null, null, null, false, null,
            new[] { new GameEngine.RepairResubmissionPathObligation(reportPath, RejectedExists: true) });

        var initial = JsonNode.Parse(await WaitForValidationRepairRequestContainingAsync(issueCode,
            TimeSpan.FromSeconds(6)))!;
        var restoredBeforeFirstSignal = !_fs.FileExists(reportPath);
        if (wrongRequest)
            await WriteJsonAsync(readyPath, new { sessionId, requestId = "other-request", turnNumber });
        else
            await _fs.WriteFileAtomicAsync(readyPath, "{");

        var retried = JsonNode.Parse(await WaitForValidationRepairRequestContainingAsync(readyError,
            TimeSpan.FromSeconds(6)))!;
        var stillWaiting = !repairTask.IsCompleted;
        var restoredAtRedispatch = !_fs.FileExists(reportPath);
        using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5)))
            while (_fs.FileExists(readyPath))
                await Task.Delay(25, timeout.Token);
        await WriteJsonAsync(readyPath, new { sessionId, requestId, turnNumber, updatedAtUtc = DateTime.UtcNow.ToString("O") });

        Assert.True(await repairTask.WaitAsync(TimeSpan.FromSeconds(7)));
        Assert.True(restoredBeforeFirstSignal);
        Assert.True(restoredAtRedispatch);
        Assert.True(stillWaiting);
        Assert.Equal(manifest, await _fs.ReadFileBytesAsync(LiveTurnPreparationService.PendingTurnSnapshotManifestPath));
        Assert.Equal(authority, await _fs.ReadFileBytesAsync(PendingTurnSnapshotAuthority.AuthorityPath));
        foreach (var packet in new[] { initial, retried })
        {
            Assert.Equal(sessionId, packet["sessionId"]!.GetValue<string>());
            Assert.Equal(requestId, packet["requestId"]!.GetValue<string>());
            Assert.Equal(turnNumber, packet["turnNumber"]!.GetValue<int>());
            Assert.False(packet["metadataDiagnosticOnly"]!.GetValue<bool>());
            Assert.True(packet["fullTurnResubmissionRequired"]!.GetValue<bool>());
            Assert.Equal(reportPath, Assert.Single(packet["requiredResubmissionPaths"]!.AsArray())!.GetValue<string>());
            Assert.Contains(packet["errors"]!.AsArray(), error => error!["code"]!.GetValue<string>() == issueCode);
        }
        Assert.Contains(retried["errors"]!.AsArray(), error => error!["code"]!.GetValue<string>() == readyError);
        Assert.False(_fs.FileExists(readyPath));
    }
}
