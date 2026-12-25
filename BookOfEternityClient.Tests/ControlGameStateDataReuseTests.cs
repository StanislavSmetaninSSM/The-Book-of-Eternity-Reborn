using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using Xunit.Abstractions;
using Fixture = BookOfEternityClient.Tests.GameStateDataReuseTests.Fixture;
using static BookOfEternityClient.Tests.GameStateDataReuseTests;

namespace BookOfEternityClient.Tests;

/// <summary>
/// Exercises control and realm phase DATA reuse with independent genuine file cohorts.
/// </summary>
/// <param name="output">
/// Receives complete per-fixture sources, timings and scalar phase counts without quotas.
/// </param>
public sealed class ControlGameStateDataReuseTests(ITestOutputHelper output)
{
    /// <summary>
    /// Runs the actual control or realm phase against a tiny genuine snapshot and fresh fallback.
    /// </summary>
    /// <param name="realm">
    /// Whether to select RealmSegregation instead of ClientOwnedControlFiles.
    /// </param>
    /// <param name="invalidAuthority">
    /// Whether to replace the detached authority with malformed bytes before validation.
    /// </param>
    /// <returns>
    /// Completion after ordered issue parity, actual DATA reuse and changed-source detection.
    /// </returns>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task SelectedControlPhasePreservesSourcesAndOrderedIssues(
        bool realm, bool invalidAuthority)
    {
        var phase = realm ? GameStateValidationPhase.RealmSegregation : GameStateValidationPhase.ClientOwnedControlFiles;
        using var cached = new Fixture(output);
        using var fresh = new Fixture(output);
        foreach (var fixture in new[] { cached, fresh })
        {
            await fixture.InitializeGenerationAsync();
            await PrepareControlSnapshotAsync(fixture);
            if (invalidAuthority) fixture.WriteRaw(PendingTurnSnapshotAuthority.AuthorityPath, "{broken");
            fixture.Recording = true;
        }
        fresh.Files.ControlGameStateDataReuseEnabled = false;
        var actual = await ValidateControlAsync(cached, phase);
        var expected = await ValidateControlAsync(fresh, phase);
        output.WriteLine(JsonSerializer.Serialize(new { Phase = phase.ToString(), Cached = cached.Files.CaptureControlGameStateStatistics(), Fresh = fresh.Files.CaptureControlGameStateStatistics() }));
        Assert.Equal(IssueImages(expected), IssueImages(actual));
        Assert.Equal(1, cached.TimingBegins("GameStateData.Phase"));
        Assert.Equal(0, fresh.TimingBegins("GameStateData.Phase"));
        var counts = cached.Files.CaptureControlGameStateStatistics();
        var observed = realm ? counts.RealmSegregation : counts.ClientOwnedControlFiles;
        Assert.Equal(1, observed.Calls);
        Assert.True(observed.ElapsedMilliseconds > 0);
        if (!invalidAuthority)
        {
            Assert.DoesNotContain(actual, issue => issue.Code?.Contains("missing_validated") == true ||
                issue.Code == "client_owned_pending_snapshot_manifest_modified");
            Assert.True(cached.Reads(PendingTurnSnapshotAuthority.AuthorityPath) <
                fresh.Reads(PendingTurnSnapshotAuthority.AuthorityPath));
            Assert.True(observed.SourceHits > 0);
            Assert.True(observed.FastSourceHits > 0);
        }
        else Assert.NotEmpty(actual);

        cached.WriteRaw(PendingTurnSnapshotAuthority.AuthorityPath, "{changed");
        var changed = await ValidateControlAsync(cached, phase);
        Assert.NotEmpty(changed);
        Assert.Equal(2, cached.TimingBegins("GameStateData.Phase"));
    }

    /// <summary>
    /// Refuses changed tracked or snapshot bytes at the actual phase exit despite unchanged timestamps.
    /// </summary>
    /// <param name="realm">
    /// Whether to change a current RealmSegregation source rather than a client-owned snapshot source.
    /// </param>
    /// <returns>
    /// Completion after a real source-fence failure and a subsequent fresh uncached comparison.
    /// </returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SelectedControlPhaseRejectsSameTimeSourceDrift(bool realm)
    {
        using var fixture = new Fixture(output);
        await fixture.InitializeGenerationAsync();
        await PrepareControlSnapshotAsync(fixture);
        var path = realm ? "game_state/meta/guardians.json"
            : "game_state/control/pending_turn_snapshot/soul_state.json";
        var timestamp = File.GetLastWriteTimeUtc(fixture.RawPath(path));
        var changed = false;
        fixture.OnTiming = (name, boundary) =>
        {
            if (changed || name != "GameStateData.ValidateSources" || boundary != "begin") return;
            fixture.WriteRaw(path, "{\"changed\":true}");
            File.SetLastWriteTimeUtc(fixture.RawPath(path), timestamp);
            changed = true;
        };
        var phase = realm ? GameStateValidationPhase.RealmSegregation : GameStateValidationPhase.ClientOwnedControlFiles;
        var failure = await Record.ExceptionAsync(() => ValidateControlAsync(fixture, phase));
        Assert.True(changed);
        Assert.IsType<InvalidDataException>(failure);
        fixture.OnTiming = null;
        fixture.Files.ControlGameStateDataReuseEnabled = false;
        Assert.Contains(await ValidateControlAsync(fixture, phase), issue =>
            realm ? issue.Code == "realm_segregation_violation" : issue.Code == "client_owned_pending_snapshot_file_modified");
    }

    /// <summary>
    /// Preserves exact current-request, control-file and realm refusals with reuse explicitly disabled as a control.
    /// </summary>
    /// <param name="realm">
    /// Whether to select RealmSegregation instead of ClientOwnedControlFiles.
    /// </param>
    /// <param name="fault">
    /// Missing or foreign request context, or a changed phase-owned canonical source.
    /// </param>
    /// <returns>
    /// Completion after both original validators produce identical ordered issues and the specific expected refusal.
    /// </returns>
    [Theory]
    [InlineData(false, "missing-request")]
    [InlineData(true, "missing-request")]
    [InlineData(false, "foreign-request")]
    [InlineData(true, "foreign-request")]
    [InlineData(false, "modified-source")]
    [InlineData(true, "modified-source")]
    public async Task SelectedControlPhasePreservesNegativeContracts(bool realm, string fault)
    {
        using var cached = new Fixture(output);
        using var fresh = new Fixture(output);
        foreach (var fixture in new[] { cached, fresh })
        {
            await fixture.InitializeGenerationAsync();
            await PrepareControlSnapshotAsync(fixture);
            switch (fault)
            {
                case "missing-request":
                    File.Delete(fixture.RawPath("input/turn_request.json"));
                    break;
                case "foreign-request":
                    fixture.WriteRaw("input/turn_request.json", "{\"sessionId\":\"foreign\",\"requestId\":\"request\",\"turnNumber\":42}");
                    break;
                case "modified-source":
                    fixture.WriteRaw(realm ? "game_state/meta/guardians.json" : GuardianTradeRequestState.PendingRequestPath,
                        "{\"guardians\":[{\"guardianId\":\"changed\"}],\"changed\":true}");
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(fault));
            }
        }
        fresh.Files.ControlGameStateDataReuseEnabled = false;
        var phase = realm ? GameStateValidationPhase.RealmSegregation : GameStateValidationPhase.ClientOwnedControlFiles;
        var actual = await ValidateControlAsync(cached, phase);
        var expected = await ValidateControlAsync(fresh, phase);
        Assert.Equal(IssueImages(expected), IssueImages(actual));
        Assert.Contains(actual, issue => fault == "modified-source"
            ? realm ? issue.Code == "realm_segregation_violation"
                : issue.FilePath == GuardianTradeRequestState.PendingRequestPath && issue.Code?.EndsWith("_modified") == true
            : realm ? issue.Code == "realm_segregation_missing_validated_snapshot_context"
                : issue.Code == "client_owned_pending_snapshot_manifest_modified");
        Assert.Equal(1, cached.TimingBegins("GameStateData.Phase"));
        Assert.Equal(0, fresh.TimingBegins("GameStateData.Phase"));
    }

    /// <summary>
    /// Keeps a nested original lease outside the additional source lease used by eligible control phases.
    /// </summary>
    /// <returns>
    /// Completion after the original nested lease reads normally and no selected source phase is entered.
    /// </returns>
    [Fact]
    public async Task OriginalOnlyControlBodyRetainsItsLeaseRoute()
    {
        using var fixture = new Fixture(output);
        await fixture.InitializeGenerationAsync();
        await SessionOperationContext.RunParticipatingCurrentSessionAsync(fixture.Files, () =>
            fixture.Files.ReadControlGameStateDataAsync(realm: false, originalOnly: true, async () =>
            {
                await using var lease = await fixture.Files.AcquireCanonicalWriteLeaseAsync();
                Assert.Equal("original", await fixture.Files.ReadFileAsync(lease, "present.txt"));
            }));
        Assert.Equal(0, fixture.TimingBegins("GameStateData.Phase"));
        Assert.Equal(0, fixture.Files.CaptureControlGameStateStatistics().ClientOwnedControlFiles.FastSourceHits);
    }

    /// <summary>
    /// Counts actual declared-lease DATA hits separately from the selected implicit GameState route.
    /// </summary>
    /// <returns>
    /// Completion after seven genuine hits and a fresh exit proof contribute exactly seven general hits.
    /// </returns>
    [Fact]
    public async Task OriginalOnlyControlCountsDeclaredHitsWithoutCountingFreshExit()
    {
        using var fixture = new Fixture(output);
        await fixture.InitializeGenerationAsync();
        await SessionOperationContext.RunParticipatingCurrentSessionAsync(fixture.Files, () =>
            fixture.Files.ReadControlGameStateDataAsync(realm: false, originalOnly: true, async () =>
            {
                await using var lease = await fixture.Files.AcquireCanonicalWriteLeaseAsync();
                using var source = fixture.Files.BeginSourceDataOperationIfNeeded();
                Assert.NotNull(source);
                source.Observe(lease);
                for (var index = 0; index < 8; index++)
                    Assert.Equal("original", await fixture.Files.ReadFileAsync(lease, "present.txt"));
                await source.CompleteAsync();
            }));
        var counts = fixture.Files.CaptureControlGameStateStatistics().ClientOwnedControlFiles;
        Assert.Equal(7, counts.SourceHits);
        Assert.Equal(0, counts.FastSourceHits);
    }

    /// <summary>
    /// Measures the actual signed ordinary control phase, including its fresh
    /// fence, for a history whose contents the verdict never needs to retain.
    /// </summary>
    [Fact]
    public async Task SignedStoryDigestDoesNotAllocateTheHistory()
    {
        const string path = "stories/chaos_sea.jsonl";
        var row = Encoding.UTF8.GetBytes("{\"text\":\"" + new string('я', 8187) + "😀\"}\n");
        using var small = new Fixture(output);
        using var large = new Fixture(output);
        var smallExtent = await PrepareHistoryFixtureAsync(small, path, row, 16);
        var largeExtent = await PrepareHistoryFixtureAsync(large, path, row, 1024);

        // Warm the actual phase before comparing separate fixture cohorts.
        await CheckAsync(small);
        var smallAllocated = await CheckAsync(small);
        var largeAllocated = await CheckAsync(large);
        output.WriteLine($"History bytes small/large: {smallExtent}/{largeExtent}; " +
            $"phase allocated bytes: {smallAllocated}/{largeAllocated}");
        Assert.True(largeAllocated < largeExtent,
            $"Large control phase allocated {largeAllocated} for {largeExtent} history bytes.");
        Assert.True(largeAllocated - smallAllocated < (largeExtent - smallExtent) / 4,
            $"Large history added {largeAllocated - smallAllocated} managed bytes to the control phase.");

        async Task<long> CheckAsync(Fixture fixture)
        {
            var phase = fixture.TimingBegins("GameStateData.Phase");
            var fence = fixture.TimingBegins("GameStateData.ValidateSources");
            var opens = fixture.Reads(path);
            var before = GC.GetTotalAllocatedBytes(precise: true);
            var issues = await ValidateControlAsync(fixture, GameStateValidationPhase.ClientOwnedControlFiles);
            var allocated = GC.GetTotalAllocatedBytes(precise: true) - before;
            Assert.Equal(phase + 1, fixture.TimingBegins("GameStateData.Phase"));
            Assert.Equal(fence + 1, fixture.TimingBegins("GameStateData.ValidateSources"));
            Assert.Equal(opens + 2, fixture.Reads(path));
            Assert.DoesNotContain(issues, issue => issue.Code is "client_owned_history_surface_modified" or
                "client_owned_pending_snapshot_manifest_modified");
            return allocated;
        }
    }

    private static async Task<long> PrepareHistoryFixtureAsync(Fixture fixture, string path, byte[] row, int rows)
    {
        await fixture.InitializeGenerationAsync();
        var file = fixture.RawPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        using var hash = System.Security.Cryptography.IncrementalHash.CreateHash(
            System.Security.Cryptography.HashAlgorithmName.SHA256);
        using (var stream = File.Create(file))
        {
            stream.Write(Encoding.UTF8.GetPreamble());
            for (var index = 0; index < rows; index++)
            {
                hash.AppendData(row);
                stream.Write(row);
            }
        }
        await PrepareControlSnapshotAsync(fixture,
            new JsonObject { [path] = Convert.ToHexString(hash.GetHashAndReset()) });
        fixture.Recording = true;
        return new FileInfo(file).Length;
    }

    /// <summary>
    /// Proves bounded history growth both without a phase lease and under
    /// the distinct original post-materialization pending-snapshot proof.
    /// </summary>
    [Fact]
    public async Task SignedHistoryDigestIsBoundedAcrossOriginalValidationRoutes()
    {
        const string path = "stories/chaos_sea.jsonl";
        var row = Encoding.UTF8.GetBytes("{\"text\":\"" + new string('я', 8187) + "😀\"}\n");
        var growth = new List<(bool Post, long Small, long Large, long FileDelta)>();
        foreach (var post in new[] { false, true })
        {
            using var small = new Fixture(output, captureOperationTiming: false);
            using var large = new Fixture(output, captureOperationTiming: false);
            var smallExtent = await PrepareHistoryFixtureAsync(small, path, row, 16);
            var largeExtent = await PrepareHistoryFixtureAsync(large, path, row, 1024);
            if (!post)
            {
                small.Files.ControlGameStateDataReuseEnabled = false;
                large.Files.ControlGameStateDataReuseEnabled = false;
            }
            await MeasureAsync(small, post);
            var a = await MeasureAsync(small, post);
            var b = await MeasureAsync(large, post);
            output.WriteLine($"Post-materialized={post}; story bytes={smallExtent}/{largeExtent}; allocations={a}/{b}.");
            growth.Add((post, a, b, largeExtent - smallExtent));
        }
        Assert.All(growth, observed => Assert.True(observed.Large - observed.Small < observed.FileDelta / 2,
            $"Post-materialized={observed.Post}; history allocations grew by {observed.Large - observed.Small} " +
            $"for {observed.FileDelta} new file bytes."));

        static async Task<long> MeasureAsync(Fixture fixture, bool post)
        {
            var openings = fixture.Reads(path);
            var control = fixture.Files.CaptureControlGameStateStatistics().ClientOwnedControlFiles;
            var before = GC.GetTotalAllocatedBytes(precise: true);
            var issues = await SessionOperationContext.RunParticipatingCurrentSessionAsync(fixture.Files, () =>
            {
                var validator = new ValidationService(fixture.Files, NullLogger<ValidationService>.Instance);
                return post ? validator.ValidatePostMaterializedGameStateAsync() :
                    validator.ValidateGameStateAsync(GameStateValidationPhase.ClientOwnedControlFiles);
            });
            var allocation = GC.GetTotalAllocatedBytes(precise: true) - before;
            var final = fixture.Files.CaptureControlGameStateStatistics().ClientOwnedControlFiles;
            Assert.Equal(control.Calls + 1, final.Calls);
            Assert.Equal(control.FastSourceHits, final.FastSourceHits);
            Assert.InRange(fixture.Reads(path) - openings, 1, 2);
            Assert.DoesNotContain(issues, issue => issue.Code is "client_owned_history_surface_modified" or
                "client_owned_pending_snapshot_manifest_modified");
            return allocation;
        }
    }

    /// <summary>
    /// The signed checksum describes decoded text, but the existing phase
    /// fence must still catch a different exact image with identical text.
    /// </summary>
    [Fact]
    public async Task SignedHistorySameTimeByteDriftWithSameDecodedTextIsRefused()
    {
        const string path = "stories/chaos_sea.jsonl";
        using var fixture = new Fixture(output);
        await fixture.InitializeGenerationAsync();
        fixture.WriteRaw(path, "");
        var file = fixture.RawPath(path);
        byte[] original = [0xA0, 0x0A];
        byte[] rewritten = [0xA1, 0x0A];
        Assert.Equal(Encoding.UTF8.GetString(original), Encoding.UTF8.GetString(rewritten));
        await File.WriteAllBytesAsync(file, original);
        await PrepareControlSnapshotAsync(fixture, new JsonObject
        {
            [path] = PendingTurnSnapshotAuthority.ComputeSha256(Encoding.UTF8.GetString(original))
        });
        var timestamp = File.GetLastWriteTimeUtc(file);
        var changed = false;
        fixture.OnTiming = (name, boundary) =>
        {
            if (changed || name != "GameStateData.ValidateSources" || boundary != "begin") return;
            File.WriteAllBytes(file, rewritten);
            File.SetLastWriteTimeUtc(file, timestamp);
            changed = true;
        };
        var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
            ValidateControlAsync(fixture, GameStateValidationPhase.ClientOwnedControlFiles));
        Assert.True(changed);
        Assert.Equal("Operation source changed: " + path, error.Message);
        Assert.Equal(timestamp, File.GetLastWriteTimeUtc(file));
    }

    /// <summary>Retains the original public follow-up after a missing initial history is published.</summary>
    [Fact]
    public async Task OriginalHistoryDigestFollowsMissingInitialObservation()
    {
        const string path = "stories/chaos_sea.jsonl";
        const string text = "{\"text\":\"сохранено 🦉\"}\n";
        Fixture? current = null;
        var attempts = 0;
        using var fixture = new Fixture(output, afterCanonicalReadAttempt: observed =>
        {
            if (observed != path) return Task.CompletedTask;
            Assert.Equal(1, ++attempts);
            Assert.False(File.Exists(current!.RawPath(path)));
            current.WriteRaw(path, text);
            return Task.CompletedTask;
        });
        current = fixture;
        await fixture.InitializeGenerationAsync();
        await PrepareControlSnapshotAsync(fixture, new JsonObject
        {
            [path] = PendingTurnSnapshotAuthority.ComputeSha256(text)
        });
        fixture.Recording = true;
        var issues = await ValidateControlAsync(fixture, GameStateValidationPhase.ClientOwnedControlFiles);
        Assert.Equal(0, fixture.TimingBegins("GameStateData.Phase"));
        Assert.Equal(1, attempts);
        Assert.Equal(1, fixture.Reads(path));
        Assert.DoesNotContain(issues, issue => issue.Code is "client_owned_history_surface_modified" or
            "client_owned_pending_snapshot_manifest_modified");
    }

    /// <summary>Distinguishes absence from a present empty history under the actual signed phase.</summary>
    [Fact]
    public async Task SignedEmptyHistoryHasDigestButMissingHistoryDoesNot()
    {
        const string path = "stories/chaos_sea.jsonl";
        using var fixture = new Fixture(output);
        await fixture.InitializeGenerationAsync();
        fixture.WriteRaw(path, "");
        await PrepareControlSnapshotAsync(fixture, new JsonObject
        {
            [path] = PendingTurnSnapshotAuthority.ComputeSha256("")
        });
        var phase = GameStateValidationPhase.ClientOwnedControlFiles;
        Assert.DoesNotContain(await ValidateControlAsync(fixture, phase), IsHistoryIssue);

        fixture.WriteRaw(path, "я");
        var drift = Assert.Single(await ValidateControlAsync(fixture, phase), IsHistoryIssue);
        Assert.Equal(PendingTurnSnapshotAuthority.ComputeSha256("я"), drift.Actual);

        File.Delete(fixture.RawPath(path));
        var missing = Assert.Single(await ValidateControlAsync(fixture, phase), IsHistoryIssue);
        Assert.Equal("", missing.Actual);
        Assert.Equal(3, fixture.TimingBegins("GameStateData.Phase"));

        static bool IsHistoryIssue(ValidationIssue issue) =>
            issue.Code == "client_owned_history_surface_modified" && issue.FilePath == path;
    }

    /// <summary>
    /// Executes the ordinary participating phase without constructing a game or granting a verdict.
    /// </summary>
    /// <param name="fixture">
    /// Independent real files and their passive source observations.
    /// </param>
    /// <param name="phase">
    /// The exact production phase to execute.
    /// </param>
    /// <returns>
    /// Original ordered issues after the actual validation entrypoint completes.
    /// </returns>
    private static Task<List<ValidationIssue>> ValidateControlAsync(Fixture fixture, GameStateValidationPhase phase) =>
        SessionOperationContext.RunParticipatingCurrentSessionAsync(fixture.Files,
            () => new ValidationService(fixture.Files, NullLogger<ValidationService>.Instance).ValidateGameStateAsync(phase));

    /// <summary>
    /// Creates a small snapshot with genuine hashes, current request and detached authority.
    /// </summary>
    /// <param name="fixture">
    /// The exclusively owned file fixture receiving the immutable before-images.
    /// </param>
    /// <returns>
    /// Completion after constructing the real authority envelope and admitting the finalized fixture cohort.
    /// </returns>
    /// <param name="historyHashes">Original signed decoded-history digests, when needed.</param>
    private static async Task PrepareControlSnapshotAsync(Fixture fixture, JsonObject? historyHashes = null)
    {
        var files = new JsonObject();
        var hashes = new JsonObject();
        var backups = new JsonObject();
        var baseline = new JsonArray();
        var cohort = ConsoleLocalTurnRollbackArtifacts.CreateRoot();
        var marker = cohort + "/" + ConsoleLocalTurnRollbackArtifacts.MarkerName;
        string generation;
        await using (var lease = await fixture.Files.AcquireCanonicalWriteLeaseAsync())
            generation = fixture.Files.GetOrCreateSessionGeneration(lease);
        fixture.WriteRaw(marker, Encoding.UTF8.GetString(ConsoleLocalTurnRollbackArtifacts.CreateMarker(cohort, generation)));
        files[marker] = marker;
        hashes[marker] = PendingTurnSnapshotAuthority.ComputeSha256(File.ReadAllBytes(fixture.RawPath(marker)));
        foreach (var (path, content) in new[]
        {
            ("game_state/meta/soul_state.json", "{\"currentRealm\":\"Mortal World\"}"),
            ("game_state/meta/guardians.json", "{\"guardians\":[]}"),
            (GuardianTradeRequestState.PendingRequestPath, "{}")
        })
        {
            var snapshot = "game_state/control/pending_turn_snapshot/" + Path.GetFileName(path);
            var backup = cohort + "/" + Path.GetFileName(path) + ".rollback.json";
            fixture.WriteRaw(path, content);
            fixture.WriteRaw(snapshot, content);
            fixture.WriteRaw(backup, content);
            files[path] = snapshot;
            hashes[path] = PendingTurnSnapshotAuthority.ComputeSha256(Encoding.UTF8.GetBytes(content));
            backups[path] = backup;
            baseline.Add(path);
        }
        var manifest = new JsonObject
        {
            ["sessionId"] = "session", ["requestId"] = "request", ["turnNumber"] = 42,
            ["requestTimestamp"] = "time", ["playerAction"] = "action",
            ["files"] = files, ["snapshotFileHashes"] = hashes,
            ["clientOwnedValidationHashes"] = historyHashes ?? new JsonObject(), ["rollbackBackups"] = backups,
            ["rollbackBaselineFiles"] = baseline, ["sourceLabel"] = "control source fixture", ["manifestPayloadHash"] = ""
        };
        manifest["manifestPayloadHash"] = PendingTurnSnapshotTestAuthority.ComputeManifestPayloadHash(manifest);
        fixture.WriteRaw("game_state/control/pending_turn_snapshot.json", manifest.ToJsonString());
        fixture.WriteRaw("input/turn_request.json",
            "{\"sessionId\":\"session\",\"requestId\":\"request\",\"turnNumber\":42,\"timestamp\":\"time\",\"playerAction\":\"action\"}");
        var options = new JsonSerializerOptions
        {
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };
        static Dictionary<string, string> Map(JsonObject value, string key) => value[key]!.AsObject()
            .ToDictionary(pair => pair.Key, pair => pair.Value!.GetValue<string>());
        var authority = PendingTurnSnapshotAuthority.CreateDetachedAuthorityJson(manifest, options,
            m => m["manifestPayloadHash"]!.GetValue<string>(), (m, h) => m["manifestPayloadHash"] = h,
            m => m["sessionId"]!.GetValue<string>(), m => m["requestId"]!.GetValue<string>(), m => m["turnNumber"]!.GetValue<int>(),
            m => Map(m, "files"), m => Map(m, "snapshotFileHashes"), m => Map(m, "clientOwnedValidationHashes"),
            m => m["rollbackBaselineFiles"]!.AsArray().Select(n => n!.GetValue<string>()),
            m => m["sourceLabel"]!.GetValue<string>(), m => Map(m, "rollbackBackups"),
            p => File.ReadAllBytes(fixture.RawPath(p)), hashSnapshotBytesExactly: true);
        fixture.WriteRaw(PendingTurnSnapshotAuthority.AuthorityPath, authority);
        fixture.WriteRaw("game_state/meta/guardians.json", "{ \"guardians\" : [] }");
        await using var admitted = await fixture.Files.AcquireCanonicalWriteLeaseAsync();
    }
}
