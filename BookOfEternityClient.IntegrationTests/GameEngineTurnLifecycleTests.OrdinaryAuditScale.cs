using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed partial class GameEngineTurnLifecycleTests
{
    // Isolate the actual client-side browser original/canonical/review fences
    // from the native external bridge. The explicit reviewer is fixture DATA,
    // not independent or production detached-role qualification.
    [Fact]
    public Task OrdinaryAuditGate_BrowserOriginalLargeHistoryReachesReviewerWithoutHoldingFence() =>
        ProfileOrdinaryAuditFenceAsync(8000, 32L * 1024 * 1024, 64L * 1024 * 1024);

    [Fact]
    public Task OrdinaryAuditGate_BrowserOriginalModerateHistoryProfilesFence() =>
        ProfileOrdinaryAuditFenceAsync(2000, 8L * 1024 * 1024, 16L * 1024 * 1024);

    [Fact]
    public Task OrdinaryAuditGate_BrowserOriginalModerateHistoryProfilesProductionReaders() =>
        ProfileOrdinaryAuditFenceAsync(2000, 8L * 1024 * 1024, 16L * 1024 * 1024, productionReaders: true);

    [Fact]
    public Task OrdinaryAuditGate_BrowserOriginalLargeHistoryProfilesProductionReaders() =>
        ProfileOrdinaryAuditFenceAsync(8000, 32L * 1024 * 1024, 64L * 1024 * 1024, productionReaders: true);

    // Live AE and AC reached an autosave but not original owner retirement.
    // Isolate that additional actual production-client cost with the same
    // standard reader and exact history, not with a mocked save.
    [Fact]
    public Task OrdinaryAuditGate_BrowserOriginalLargeHistoryProfilesActualAutosave() =>
        ProfileOrdinaryAuditFenceAsync(8000, 32L * 1024 * 1024, 64L * 1024 * 1024,
            productionReaders: true, autosave: true);

    [Fact]
    public async Task OrdinaryAuditGate_BrowserOriginalUpstreamRawReadPrefixAvoidsRepeatedProofs()
    {
        const string directoryVariable = "BOE_TEST_BROWSER_ADMISSION_PROFILE_DIR";
        const string nonceVariable = "BOE_TEST_BROWSER_ADMISSION_PROFILE_NONCE";
        var oldDirectory = Environment.GetEnvironmentVariable(directoryVariable);
        var oldNonce = Environment.GetEnvironmentVariable(nonceVariable);
        var ownDirectory = oldDirectory is null || oldNonce is null
            ? Path.Combine(Path.GetTempPath(), "boe-upstream-raw-profile-" + Guid.NewGuid().ToString("N")) : null;
        try
        {
            if (ownDirectory is not null)
            {
                Directory.CreateDirectory(ownDirectory);
                var nonce = Guid.NewGuid().ToString("N");
                File.WriteAllText(Path.Combine(ownDirectory, "owner-nonce"), nonce);
                Environment.SetEnvironmentVariable(directoryVariable, ownDirectory);
                Environment.SetEnvironmentVariable(nonceVariable, nonce);
            }
            await ProfileOrdinaryAuditFenceAsync(2000, 8L * 1024 * 1024, 16L * 1024 * 1024,
                productionReaders: true, maximumUpstreamPhysicalVerifications: 70);
        }
        finally
        {
            Environment.SetEnvironmentVariable(directoryVariable, oldDirectory);
            Environment.SetEnvironmentVariable(nonceVariable, oldNonce);
            if (ownDirectory is not null && Directory.Exists(ownDirectory)) Directory.Delete(ownDirectory, recursive: true);
        }
    }

    private async Task ProfileOrdinaryAuditFenceAsync(int priorCount, long minimumLength, long maximumLength,
        bool productionReaders = false, int? maximumUpstreamPhysicalVerifications = null, bool autosave = false)
    {
        using var owned = new CleanupOwnedFixture(_rootPath, line => _directGachaOutput?.WriteLine(line));
        // Mutable read hooks intentionally require the fresh fallback. For the
        // paired production-reader profile, use exactly the standard manager
        // instead of disabling its guard or treating hooks as passive.
        var files = productionReaders
            ? new FileSystemManager(_rootPath, Microsoft.Extensions.Logging.Abstractions.NullLogger<FileSystemManager>.Instance)
            : _fs;
        const string storyPath = "stories/mortal_life_2.jsonl";
        const string narrative = "Прошло четыре часа. В покоях ничего не изменилось.";
        int gmCalls = 0, captures = 0, reviews = 0;
        string? requestId = null, historyHash = null;
        long captureMs = -1, reviewerMs = -1;
        var clock = Stopwatch.StartNew();
        var runtime = await CreateMortalLivingWorldJourneyAsync(async request =>
        {
            gmCalls++; requestId = request.RequestId;
            var time = JsonNode.Parse((await files.ReadFileAsync(MortalLivingWorldSource.WorldTimePath))!)!.AsObject();
            var start = time["currentTimeInMinutes"]!.GetValue<long>();
            const int elapsed = 240;
            time["currentTimeInMinutes"] = start + elapsed;
            time["timeOfDay"] = "12:00";
            await files.WriteFileAtomicAsync(MortalLivingWorldSource.WorldTimePath, time.ToJsonString());
            var control = request.ProgressionControl!;
            var from = start;
            if (start + elapsed - control.LastWorldSimulationTimeInMinutes >= control.WorldCycleMinutes)
                from = Math.Min(from, control.LastWorldSimulationTimeInMinutes);
            if (start + elapsed - control.LastFactionSimulationTimeInMinutes >= control.FactionCycleMinutes)
                from = Math.Min(from, control.LastFactionSimulationTimeInMinutes);
            await files.WriteFileAtomicAsync(MortalLivingWorldSource.ReportPath, JsonSerializer.Serialize(new
            {
                schemaVersion = 1, sessionId = request.SessionId, requestId = request.RequestId, turn = request.TurnNumber,
                fromMinute = from, toMinute = start + elapsed, resolution = "noSignificantChange",
                audit = new[] { "npcs", "factions", "locations", "projects", "world" }.Select(scope => new { scope, reason = "Проверено: значимых изменений нет." }),
                events = Array.Empty<object>()
            }, BookOfEternityClient.Configuration.SharedJsonOptions.PrettyCamelCaseUnsafeRelaxed));
            await WriteMortalLivingWorldJourneyOutputAsync(request, narrative,
                [MortalLivingWorldSource.WorldTimePath, MortalLivingWorldSource.ReportPath], filesOverride: files);
        }, seed: MortalLiveSeedBuilder.SeedOffscreenActorsAsync, observeAuditSlice: slice =>
        {
            captures++; captureMs = clock.ElapsedMilliseconds;
            Assert.NotNull(slice);
            Assert.Equal(requestId, slice.Context.RequestId);
            Assert.Equal(priorCount, slice.OriginalHistoryRecordCount);
            Assert.Equal(priorCount + 1, slice.CandidateHistoryRecordCount);
            Assert.NotNull(slice.OriginalHistory);
            Assert.NotNull(slice.CandidateHistory);
            Assert.Equal(historyHash, Convert.ToHexString(SHA256.HashData(slice.OriginalHistory.Value.AsSpan())));
            return Task.CompletedTask;
        }, reviewAuditResult: async packet =>
        {
            reviews++; reviewerMs = clock.ElapsedMilliseconds;
            Assert.False(files.FileExists(storyPath));
            // Actual production fence reader must close its original lease
            // before requesting independent work; prove that a new read
            // lease can be acquired and disposed here, not merely mocked.
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await using (var lease = await files.AcquireCanonicalWriteLeaseAsync(cancellationToken: timeout.Token))
            {
                var observed = await files.ReadFileBytesAsync(lease, MortalLivingWorldSource.HistoryPath);
                Assert.NotNull(observed);
                Assert.Equal(priorCount + 1,
                    MortalLivingWorldReceipt.PrepareOriginalHistory(observed).OriginalRecordCount);
            }
            Assert.NotNull(Assert.Single(packet.Documents, d => d.Id == "original.history"));
            Assert.NotNull(Assert.Single(packet.Documents, d => d.Id == "readback.history"));
            return new MortalTurnAuditResult(MortalTurnAuditVerdict.Pass, packet.Digest, [], string.Empty);
        }, filesOverride: files, autosaveIntervalTurns: autosave ? 1 : 0);
        var historyPath = files.ResolvePath(MortalLivingWorldSource.HistoryPath);
        Directory.CreateDirectory(Path.GetDirectoryName(historyPath)!);
        var options = new JsonSerializerOptions
        {
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };
        await using (var stream = new FileStream(historyPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536))
        {
            await stream.WriteAsync("{\"schemaVersion\":2,\"entries\":["u8.ToArray());
            for (var ordinal = 0; ordinal < priorCount; ordinal++)
            {
                var req = $"prior-{ordinal:D8}";
                var original = ordinal * 240L;
                var context = new MortalLivingWorldAssessmentContext("prior-session", req, ordinal + 1,
                    original, original + 240, original, original, 240, 1440);
                var reason = string.Concat(Enumerable.Repeat("Проверено движение караванов и слухи о лесных дорогах. Значимых изменений нет. ",
                    ordinal == priorCount - 1 ? 80 : 5)).Trim();
                var report = JsonSerializer.SerializeToNode(new
                {
                    schemaVersion = 1, sessionId = context.SessionId, requestId = req, turn = context.Turn,
                    fromMinute = original, toMinute = original + 240, resolution = "noSignificantChange",
                    audit = new[] { "npcs", "factions", "locations", "projects", "world" }.Select(scope => new { scope, reason }),
                    events = Array.Empty<object>()
                })!.AsObject();
                var receipt = MortalLivingWorldReceipt.Build($"prior-snapshot-{ordinal:D8}", context, report, null).Receipt;
                if (ordinal > 0) await stream.WriteAsync(","u8.ToArray());
                await stream.WriteAsync(Encoding.UTF8.GetBytes(receipt.ToJsonString(options)));
            }
            await stream.WriteAsync("]}\n"u8.ToArray());
            Assert.InRange(stream.Length, minimumLength, maximumLength);
        }
        await using (var stream = File.OpenRead(historyPath))
            historyHash = Convert.ToHexString(await SHA256.HashDataAsync(stream));
        clock.Restart();
        var binding = await QueueBrowserInputAsync(files);
        await runtime.Engine.ProcessPlayerTurn(binding.Action, browserAction: binding);
        Assert.Equal(1, gmCalls);
        Assert.Equal(1, captures);
        Assert.Equal(1, reviews);
        Assert.Equal(42, runtime.GameLoop.TurnNumber);
        Assert.True(captureMs >= 0 && reviewerMs >= captureMs);
        Assert.False(files.FileExists(PendingPlayerActionService.PendingPath));
        Assert.False(files.FileExists(MortalLivingWorldSource.ReportPath));
        var story = await files.ReadFileAsync(storyPath);
        Assert.Contains(narrative, Assert.Single(story!.Split('\n', StringSplitOptions.RemoveEmptyEntries)));
        if (autosave)
        {
            Assert.False(files.FileExists("input/turn_request.json"));
            Assert.False(files.FileExists("ready/turn_complete.json"));
            Assert.False(files.FileExists("game_state/control/pending_turn_snapshot.json"));
            Assert.False(files.FileExists(PendingTurnSnapshotAuthority.AuthorityPath));
            var archivePath = Assert.Single(Directory.GetFiles(files.ResolvePath("saves/autosaves"), "*.zip"));
            Assert.StartsWith("autosave_turn42_", Path.GetFileName(archivePath));
            using var archive = ZipFile.OpenRead(archivePath);
            foreach (var path in new[] { storyPath, MortalLivingWorldSource.HistoryPath })
            {
                var entry = archive.GetEntry(path);
                Assert.NotNull(entry);
                await using var entryStream = entry!.Open();
                await using var currentStream = File.OpenRead(files.ResolvePath(path));
                Assert.Equal(currentStream.Length, entry.Length);
                Assert.Equal(await SHA256.HashDataAsync(currentStream), await SHA256.HashDataAsync(entryStream));
            }
            Assert.Null(archive.GetEntry(PendingTurnSnapshotAuthority.AuthorityPath));
        }
        _directGachaOutput?.WriteLine($"Large browser fence: capture={captureMs}ms reviewer={reviewerMs}ms elapsed={clock.ElapsedMilliseconds}ms");
#if DEBUG
        // The official runner can terminate a testhost during its process-exit
        // export. Check the completed actual window and export synchronously
        // when an explicitly owned diagnostic destination was configured.
        if ((priorCount == 2000 || productionReaders) &&
            Environment.GetEnvironmentVariable("BOE_TEST_BROWSER_ADMISSION_PROFILE_DIR") is not null)
        {
            var collectorField = typeof(FileSystemManager).GetField("_browserAdmissionDiagnostic",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            var collector = collectorField.GetValue(files);
            Assert.NotNull(collector);
            var type = collector.GetType();
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            using var profile = JsonDocument.Parse((string)type.GetMethod("SnapshotJson", flags)!.Invoke(collector, null)!);
            var matching = profile.RootElement.GetProperty("Windows").EnumerateArray()
                .Where(window => window.GetProperty("RequestId").GetString() == requestId);
            var window = Assert.Single(matching);
            var markers = window.GetProperty("Markers");
            string[] expected = ["ordinary-audit-slice-captured", "ordinary-audit-original-fence-begun",
                "ordinary-audit-original-fence-finished", "ordinary-audit-packet-begun",
                "ordinary-audit-reviewer-begun", "ordinary-audit-reviewer-finished",
                "ordinary-audit-closing-fence-finished",
                "ordinary-audit-validation-gate-returned",
                "ordinary-audit-repair-cleanup-finished", "ordinary-audit-progression-applied",
                "ordinary-audit-command-cleanup-finished", "ordinary-audit-runtime-refresh-finished",
                "ordinary-audit-validation-disposition-returned", "ordinary-audit-presentation-fence-finished",
                "ordinary-audit-response-built", "ordinary-audit-materialization-begun",
                "ordinary-audit-materialization-finished", "ordinary-audit-presentation-accepted",
                "ordinary-audit-story-append-begun", "story-published"];
            var missingAudit = expected.Where(marker => !markers.TryGetProperty(marker, out _)).ToArray();
            Assert.True(missingAudit.Length == 0, "Missing original audit cuts: " + string.Join(", ", missingAudit));
            var times = expected.Select(marker => markers.GetProperty(marker).GetInt64()).ToArray();
            Assert.Equal(times.OrderBy(tick => tick), times);
            type.GetMethod("Export", flags)!.Invoke(collector, null);
            if (autosave)
            {
                // Verify the real exact original rollback cleanup after accepted
                // story/archive/absent-artifact assertions, not an isolated mock.
                string[] rollbackCuts = [
                    "accepted-artifact-cleanup-begun", "rollback-cleanup-allow-begun",
                    "rollback-cleanup-original-proof-finished", "rollback-cleanup-authority-proof-finished",
                    "rollback-cleanup-inventory-proof-finished", "rollback-cleanup-allow-finished",
                    "rollback-cleanup-lease-acquired", "rollback-cleanup-batch-begun",
                    "rollback-cleanup-batch-returned", "rollback-cleanup-body-returned",
                    "rollback-cleanup-lease-released", "backup-cleanup-finished"];
                var absent = rollbackCuts.Where(cut => !markers.TryGetProperty(cut, out _)).ToArray();
                Assert.True(absent.Length == 0, "Original rollback cleanup cuts were not captured: " + string.Join(", ", absent));
                var timesAtCuts = rollbackCuts.Select(cut => markers.GetProperty(cut).GetInt64()).ToArray();
                Assert.Equal(timesAtCuts.OrderBy(tick => tick), timesAtCuts);
            }
            if (maximumUpstreamPhysicalVerifications is int maximum)
            {
                var windowId = window.GetProperty("WindowId").GetString();
                var actual = profile.RootElement.GetProperty("Rows").EnumerateArray()
                    .Where(row => row.GetProperty("WindowId").GetString() == windowId &&
                        row.GetProperty("EngineCaller").GetString() == "accepted-upstream-raw" &&
                        row.GetProperty("Stage").GetString() == "physical-verification")
                    .Sum(row => row.GetProperty("Count").GetInt64());
                _directGachaOutput?.WriteLine($"Upstream raw exact original physical proofs={actual}, budget={maximum}");
                Assert.True(actual > 0 && actual <= maximum,
                    $"Repeated full original upstream proofs: {actual} > {maximum}.");
            }
        }
#endif
    }
}
