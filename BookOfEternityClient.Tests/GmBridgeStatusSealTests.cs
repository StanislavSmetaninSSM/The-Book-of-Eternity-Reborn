using System.Text.Json;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class GmBridgeStatusSealTests
{
    [Theory]
    [InlineData("terminal-main-status-initial-contention")]
    [InlineData("terminal-main-status-initial-cancelled")]
    [InlineData("terminal-main-status-seal-contention")]
    [InlineData("terminal-main-status-stop-stable")]
    [InlineData("terminal-main-status-stop-restart")]
    [InlineData("terminal-main-status-stop-abandoned")]
    [InlineData("terminal-main-status-restart-load")]
    [InlineData("terminal-main-status-restart-public")]
    [InlineData("terminal-main-status-restart-load-lifecycle")]
    [InlineData("terminal-main-status-restart-load-prepared")]
    [InlineData("terminal-main-status-restart-load-readback")]
    [InlineData("terminal-main-status-restart-load-predecessor")]
    public async Task ActualOriginalPublisherContentionRespectsInitialAndSealBoundaries(string mode)
    {
        string? folder = null;
        try { await GmOwnedTerminalLinuxTests.RunAsync(mode, value => folder = value); }
        catch (Xunit.Sdk.XunitException ex) when (folder != null && File.Exists(Path.Combine(folder, "scenario.json")))
        {
            using var failure = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(folder!, "scenario.json")));
            if (failure.RootElement.TryGetProperty("Failure", out var detail))
                throw new Xunit.Sdk.XunitException(ex.Message + Environment.NewLine + detail.GetString());
            throw;
        }
        using var scenario = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(folder!, "scenario.json")));
        var data = scenario.RootElement;
        if (mode.StartsWith("terminal-main-status-stop-", StringComparison.Ordinal))
        {
            AssertScopedShutdown(mode, data);
            return;
        }
        if (mode.StartsWith("terminal-main-status-restart-", StringComparison.Ordinal))
        {
            AssertHeldFirstStatusRestart(mode, data);
            return;
        }
        var nonce = data.GetProperty("Nonce").GetString();
        var owner = data.GetProperty("Original").GetRawText();
        var records = new List<JsonElement>();
        foreach (var line in await File.ReadAllLinesAsync(Path.Combine(folder!, "guardian.log")))
        {
            const string prefix = "BOE_STATUS_PUBLICATION_DATA ";
            var offset = line.IndexOf(prefix, StringComparison.Ordinal);
            if (offset < 0) continue;
            using var doc = JsonDocument.Parse(line[(offset + prefix.Length)..]);
            var record = doc.RootElement;
            if (record.GetProperty("Nonce").GetString() != nonce) continue;
            Assert.Equal(owner, record.GetProperty("OriginalOwnerIdentity").GetRawText());
            records.Add(record.Clone());
        }
        Assert.True(data.GetProperty("HostCompleted").GetBoolean());
        if (mode == "terminal-main-status-initial-contention")
        {
            Assert.True(data.GetProperty("StayedPendingBeyondOldBudget").GetBoolean());
            Assert.True(data.GetProperty("PublishedAfterRelease").GetBoolean());
            Assert.Contains(records, record => record.GetProperty("Stage").GetString() == "Published" &&
                !record.GetProperty("PriorActualPublication").GetBoolean());
            Assert.Equal((int)BookOfEternityClient.Services.GmRuntime.GmSessionRunDisposition.Stopped,
                data.GetProperty("Stopped").GetProperty("Disposition").GetInt32());
        }
        else if (mode == "terminal-main-status-initial-cancelled")
        {
            Assert.True(data.GetProperty("CancelledBeforePublication").GetBoolean());
            Assert.DoesNotContain(records, record => record.GetProperty("Stage").GetString() == "Published");
            Assert.Equal((int)BookOfEternityClient.Services.GmRuntime.GmSessionRunDisposition.Stopped,
                data.GetProperty("Stopped").GetProperty("Disposition").GetInt32());
        }
        else
        {
            var initial = records.FindIndex(item => item.GetProperty("Stage").GetString() == "Published");
            var discarded = records.FindIndex(item => item.GetProperty("Stage").GetString() == "Deferred" &&
                item.GetProperty("Decision").GetString() == "DiscardSealed");
            Assert.True(initial >= 0 && discarded > initial);
            Assert.True(records[discarded].GetProperty("PriorActualPublication").GetBoolean());
            Assert.DoesNotContain(records.Skip(discarded + 1), item => item.GetProperty("Stage").GetString() == "Published");
            Assert.True(data.GetProperty("SealedSnapshotUnchanged").GetBoolean());
        }
    }
    private static void AssertScopedShutdown(string mode, JsonElement data)
    {
        Assert.True(data.GetProperty("NoNativeEffectBeforeRelease").GetBoolean());
        Assert.True(data.GetProperty("HoldSeconds").GetDouble() >= 11);
        if (mode != "terminal-main-status-stop-stable")
        {
            Assert.True(data.GetProperty("BlockedRestartOnOriginalEndpoint").GetBoolean());
            Assert.True(data.GetProperty("OriginalRestartSettled").GetBoolean());
        }
        if (mode == "terminal-main-status-stop-abandoned")
        {
            Assert.True(data.GetProperty("LegacyPeerTimedOut").GetBoolean());
            Assert.True(data.GetProperty("LegacyPeerDisposedBeforeRelease").GetBoolean());
            Assert.True(data.GetProperty("AbandonedPeerHadNoLateEffect").GetBoolean());
            Assert.False(data.TryGetProperty("PublicShutdown", out _));
        }
        else
        {
            Assert.True(data.GetProperty("OriginalPeerPendingBeforeRelease").GetBoolean());
            Assert.True(data.GetProperty("OnePublicScopedStop").GetBoolean());
            Assert.Equal(data.GetProperty("Original").GetRawText(), data.GetProperty("Stopped").GetProperty("Identity").GetRawText());
        }
        Assert.Equal(0, data.GetProperty("HostExit").GetInt32());
    }

    private static void AssertHeldFirstStatusRestart(string mode, JsonElement data)
    {
        var loadMode = mode != "terminal-main-status-restart-public";
        var readback = mode == "terminal-main-status-restart-load-readback";
        Assert.True(data.GetProperty("HoldSeconds").GetDouble() > (loadMode && !readback ? 15 : 5));
        if (readback)
        {
            Assert.True(data.GetProperty("ExactMainReadPhysicallyContended").GetBoolean());
            Assert.True(data.GetProperty("HeldSamePublishedOwnerAndOriginalReceipt").GetBoolean());
            var attempts=data.GetProperty("EstablishedStatusAttemptsWhileMainHeld").GetInt32();
            // An already in-flight original status operation may retain its
            // exact held-record wait without starting another publisher.
            // A fresh explicit attempt or that exact in-flight observation
            // plus the physical hold and postrelease publication is proof.
            Assert.InRange(attempts,0,5);
            Assert.True(attempts>0 || data.GetProperty("OriginalStatusInFlightWhileHeld").GetBoolean());
            Assert.True(data.GetProperty("EstablishedStatusPublishedAgainAfterRelease").GetBoolean());
        }
        else Assert.True(data.GetProperty("HeldOriginalCallerAndUnpublishedStatus").GetBoolean());
        var fresh = data.GetProperty("FreshOwner");
        var previous = data.GetProperty("PreviousOwner");
        Assert.NotEqual(previous.GetProperty("RunId").GetString(), fresh.GetProperty("RunId").GetString());
        Assert.Equal(previous.GetProperty("Epoch").GetInt64() + 1, fresh.GetProperty("Epoch").GetInt64());
        Assert.Equal(fresh.GetRawText(), data.GetProperty("ExactFreshOwnerStopped").GetProperty("Identity").GetRawText());
        Assert.Equal(2, data.GetProperty("NativeStarts").GetInt32());
        var predecessor = mode == "terminal-main-status-restart-load-predecessor";
        var lifecycle = mode == "terminal-main-status-restart-load-lifecycle";
        var prepared = mode == "terminal-main-status-restart-load-prepared";
        if (predecessor || lifecycle || prepared)
        {
            var atHold = data.GetProperty("RecordAtHold");
            if (predecessor) Assert.True(data.GetProperty("ExactMainReadPhysicallyContended").GetBoolean());
            else Assert.Equal(atHold.GetRawText(), data.GetProperty("RecordBeforeRelease").GetRawText());
            Assert.Equal(prepared ? 2 : 1, data.GetProperty("NativeStartsAtHold").GetInt32());
            Assert.Equal(prepared ? 2 : 1, data.GetProperty("NativeStartsBeforeRelease").GetInt32());
            Assert.Equal(prepared ? fresh.GetRawText() : previous.GetRawText(), atHold.GetProperty("Identity").GetRawText());
        }
        if (readback || predecessor || lifecycle || prepared)
            Assert.Equal(new[] { "Prepared", "Running", "Stopping", "Stopped" },
                data.GetProperty("ExactFreshDurableTransitionOrder").EnumerateArray().Select(item => item.GetString()).ToArray());
        if (loadMode)
        {
            Assert.True(data.GetProperty("OriginalLoadStopReceipt").GetBoolean());
            Assert.True(data.GetProperty("ActualLoadCommittedAndRefreshed").GetBoolean());
            Assert.True(data.GetProperty("ExactSamePeerLoadReceipts").GetBoolean());
            Assert.True(data.GetProperty("SelectedArchiveUnchanged").GetBoolean());
            Assert.NotEqual(previous.GetProperty("GenerationId").GetString(), fresh.GetProperty("GenerationId").GetString());
            Assert.Equal(data.GetProperty("InstalledGeneration").GetString(), fresh.GetProperty("GenerationId").GetString());
        }
        else
        {
            Assert.True(data.GetProperty("ExactPublicRestartReply").GetBoolean());
            Assert.Equal(previous.GetProperty("GenerationId").GetString(), fresh.GetProperty("GenerationId").GetString());
        }
        Assert.Equal(0, data.GetProperty("HostExit").GetInt32());
    }
}
