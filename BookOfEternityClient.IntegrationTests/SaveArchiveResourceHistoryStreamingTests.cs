using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BookOfEternityClient.Tests;

[Trait("Category", "ProcessIntegration")]
public sealed class SaveArchiveResourceHistoryStreamingTests : IDisposable
{
    private const long FormerEntryLimit = 64L * 1024 * 1024;
    private const string LiveOnly = "lore/resource-history-stream-old-live.bin";
    private const string Manifest = "save_manifest.json";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "boe-resource-history-stream-" + Guid.NewGuid().ToString("N"));
    private readonly FileSystemManager _files;
    private readonly PortableSaveFixture.CaptureLogger _logger = new();

    public SaveArchiveResourceHistoryStreamingTests()
    {
        Directory.CreateDirectory(_root);
        _files = new FileSystemManager(_root, NullLogger<FileSystemManager>.Instance);
        _files.EnsureDirectoryStructure();
        Directory.CreateDirectory(Path.GetDirectoryName(_files.SessionGenerationPath)!);
        File.WriteAllBytes(_files.SessionGenerationPath, JsonSerializer.SerializeToUtf8Bytes(
            new { schemaVersion = 1, generationId = Guid.NewGuid().ToString("N") }));
    }

    [Fact]
    public Task ActualWriterSmallMortalResourceHistoryLoadsWithRuntimeProjection() =>
        RoundTripAsync(3, expectLarge: false);

    [Fact]
    public Task ActualWriterLargeMortalResourceHistoryLoadsWithRuntimeProjection() =>
        RoundTripAsync(75_001, expectLarge: true);

    [Fact]
    public Task ActualSmallResourceHistoryThroughRequiredFields() => ValidateRequiredAsync(3, false);

    [Fact]
    public Task ActualLargeResourceHistoryThroughRequiredFields() => ValidateRequiredAsync(75_001, true);

    private async Task ValidateRequiredAsync(int mutationCount, bool expectLarge)
    {
        var proof = await SeedHistoryAsync(mutationCount);
        var paths = new[] { ResourceMaterializationContract.DefinitionsPath,
            ResourceMaterializationContract.StatePath, ResourceMaterializationContract.HistoryPath,
            CanonicalResourceOwnerAuthorityComposer.AuthorityPath };
        var before = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var path in paths) before.Add(path, await HashFileAsync(_files.ResolvePath(path)));
        var length = new FileInfo(_files.ResolvePath(ResourceMaterializationContract.HistoryPath)).Length;
        Assert.Equal(expectLarge, length > FormerEntryLimit);
        var generation = File.ReadAllBytes(_files.SessionGenerationPath);
        Assert.False(_files.FileExists(ResourceMaterializationContract.CommandPath));
        var validator = new ValidationService(_files, NullLogger<ValidationService>.Instance);
        // Measure the actual selected RequiredFields path, including ordinary
        // JSON integrity. Fixture construction and raw hash probes are excluded.
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var beforeAllocated = GC.GetTotalAllocatedBytes(precise: true);
        var beforeWorkingSet = Environment.WorkingSet;
        var clock = Stopwatch.StartNew();
        var issues = await validator.ValidateGameStateAsync(
            GameStateValidationPhase.JsonIntegrity | GameStateValidationPhase.RequiredFields);
        clock.Stop();
        var allocated = GC.GetTotalAllocatedBytes(precise: true) - beforeAllocated;
        Console.WriteLine($"RESOURCE_REQUIRED_FIELDS rows={proof.Count} bytes={length} elapsedMs={clock.ElapsedMilliseconds} allocatedBytes={allocated} workingSetBefore={beforeWorkingSet} sampledWorkingSetAfter={Environment.WorkingSet} errors={issues.Count(i => i.Severity == IssueSeverity.Error)}");
        // This fixture is a valid canonical state. Focus on resource errors
        // and report other selected-phase diagnostics without hiding them.
        foreach (var issue in issues)
            Console.WriteLine($"RESOURCE_REQUIRED_FIELDS_ISSUE {issue.FilePath} {issue.Code} {issue.Severity}");
        Assert.DoesNotContain(issues, i => i.Severity == IssueSeverity.Error &&
            (paths.Contains(i.FilePath, StringComparer.Ordinal) ||
             (i.Code?.StartsWith("resource_", StringComparison.Ordinal) ?? false)));
        foreach (var pair in before) Assert.Equal(pair.Value, await HashFileAsync(_files.ResolvePath(pair.Key)));
        Assert.Equal(generation, File.ReadAllBytes(_files.SessionGenerationPath));
        Assert.False(_files.FileExists(ResourceMaterializationContract.CommandPath));
    }

    private async Task RoundTripAsync(int mutationCount, bool expectLarge)
    {
        var clock = Stopwatch.StartNew();
        var proof = await SeedHistoryAsync(mutationCount);
        var originalHistory = _files.ResolvePath(ResourceMaterializationContract.HistoryPath);
        var length = new FileInfo(originalHistory).Length;
        if (expectLarge) Assert.True(length > FormerEntryLimit, $"Actual history bytes: {length}");
        else Assert.True(length < FormerEntryLimit);
        var historyHash = await HashFileAsync(originalHistory);
        var stateHash = await HashFileAsync(_files.ResolvePath(ResourceMaterializationContract.StatePath));
        var definitionsHash = await HashFileAsync(_files.ResolvePath(ResourceMaterializationContract.DefinitionsPath));
        var authorityHash = await HashFileAsync(_files.ResolvePath(CanonicalResourceOwnerAuthorityComposer.AuthorityPath));
        Report("fixture", length);

        var state = new StateManager(_files, new(), NullLogger<StateManager>.Instance);
        var service = new SaveLoadService(_files, state, _logger);
        Assert.True(await service.SaveGameAsync("resource-history-stream", "coherent Mortal resource history",
            turnNumber: proof.Last.Turn), string.Join(Environment.NewLine, _logger.Errors));
        var source = Assert.Single(Directory.GetFiles(_files.ResolvePath("saves/manual_saves"), "*.zip"));
        var sourceHash = await HashFileAsync(source);
        string archivedAuthorityHash;
        using (var archive = ZipFile.OpenRead(source))
        {
            var historyEntry = Assert.IsType<ZipArchiveEntry>(archive.GetEntry(ResourceMaterializationContract.HistoryPath));
            Assert.Equal(length, historyEntry.Length);
            await using (var stream = historyEntry.Open())
                Assert.Equal(historyHash, Convert.ToHexString(await SHA256.HashDataAsync(stream)));
            using var manifestStream = archive.GetEntry(Manifest)!.Open();
            using var manifest = JsonDocument.Parse(manifestStream);
            var manifestRow = Assert.Single(manifest.RootElement.GetProperty("entries").EnumerateArray(),
                item => item.GetProperty("path").GetString() == ResourceMaterializationContract.HistoryPath);
            Assert.Equal(length, manifestRow.GetProperty("length").GetInt64());
            Assert.Equal(historyHash, manifestRow.GetProperty("sha256").GetString(), ignoreCase: true);
            // Save deliberately recomposes this authority document and serializes
            // it as canonical UTF-8 (the live writer may have added a BOM).
            // Verify semantic equality to the live original and exact archive
            // payload identity for subsequent Load.
            var authorityEntry = Assert.IsType<ZipArchiveEntry>(archive.GetEntry(CanonicalResourceOwnerAuthorityComposer.AuthorityPath));
            using var authorityStream = authorityEntry.Open();
            using var authorityBytes = new MemoryStream();
            await authorityStream.CopyToAsync(authorityBytes);
            var authorityPayload = authorityBytes.ToArray();
            archivedAuthorityHash = Convert.ToHexString(SHA256.HashData(authorityPayload));
            var liveAuthority = JsonNode.Parse(await _files.ReadFileAsync(CanonicalResourceOwnerAuthorityComposer.AuthorityPath) ?? "");
            Assert.True(JsonNode.DeepEquals(liveAuthority, JsonNode.Parse(authorityPayload)));
            var authorityRow = Assert.Single(manifest.RootElement.GetProperty("entries").EnumerateArray(),
                item => item.GetProperty("path").GetString() == CanonicalResourceOwnerAuthorityComposer.AuthorityPath);
            Assert.Equal(authorityPayload.LongLength, authorityRow.GetProperty("length").GetInt64());
            Assert.Equal(archivedAuthorityHash, authorityRow.GetProperty("sha256").GetString(), ignoreCase: true);
        }
        Report("saved", length);

        Exception? originalAdmission;
        using (var stream = File.OpenRead(source))
            originalAdmission = Record.Exception(() => SaveLoadService.ValidateTrustedArchiveBeforeMaterialization(stream));
        var listing = await service.GetAvailableSavesAsync("saves/manual_saves");
        var oldGeneration = File.ReadAllBytes(_files.SessionGenerationPath);
        _files.DeleteFile(ResourceMaterializationContract.HistoryPath);
        Assert.False(_files.FileExists(ResourceMaterializationContract.HistoryPath));
        await _files.WriteFileAtomicAsync(LiveOnly, "old live");
        var receiver = new FileSystemManager(_root, NullLogger<FileSystemManager>.Instance);
        var receiverState = new StateManager(receiver, new(), NullLogger<StateManager>.Instance);
        var load = new SaveLoadService(receiver, receiverState, _logger);
        var outcome = await load.LoadGameWithOutcomeAsync(source);
        Report("load", length);
        Console.WriteLine($"RESOURCE_HISTORY_STREAM rows={proof.Count} length={length} raw={originalAdmission?.Message ?? "accepted"} listed={listing.Count} disposition={outcome.Disposition} failure={outcome.Failure?.Message}");
        if (outcome.Disposition == LoadReplacementDisposition.NotLoaded)
        {
            Assert.Equal(oldGeneration, File.ReadAllBytes(receiver.SessionGenerationPath));
            Assert.Equal("old live", await receiver.ReadFileAsync(LiveOnly));
            Assert.False(receiver.FileExists(ResourceMaterializationContract.HistoryPath));
            Assert.Equal(stateHash, await HashFileAsync(receiver.ResolvePath(ResourceMaterializationContract.StatePath)));
            Assert.Equal(authorityHash, await HashFileAsync(receiver.ResolvePath(CanonicalResourceOwnerAuthorityComposer.AuthorityPath)));
        }
        Assert.Equal(sourceHash, await HashFileAsync(source));
        Assert.False(File.Exists(receiver.ActiveLoadTransactionJournalPath));
        Assert.Null(originalAdmission);
        Assert.Single(listing);
        Assert.Equal(LoadReplacementDisposition.Committed, outcome.Disposition);
        Assert.NotNull(outcome.EstablishedGeneration);
        Assert.Null(outcome.Failure);
        Assert.False(outcome.NeedsFollowUp);
        Assert.False(outcome.ContinuationBlocked);
        Assert.False(oldGeneration.AsSpan().SequenceEqual(File.ReadAllBytes(receiver.SessionGenerationPath)));
        Assert.False(receiver.FileExists(LiveOnly));
        Assert.Equal(length, new FileInfo(receiver.ResolvePath(ResourceMaterializationContract.HistoryPath)).Length);
        Assert.Equal(historyHash, await HashFileAsync(receiver.ResolvePath(ResourceMaterializationContract.HistoryPath)));
        Assert.Equal(stateHash, await HashFileAsync(receiver.ResolvePath(ResourceMaterializationContract.StatePath)));
        Assert.Equal(definitionsHash, await HashFileAsync(receiver.ResolvePath(ResourceMaterializationContract.DefinitionsPath)));
        Assert.Equal(archivedAuthorityHash, await HashFileAsync(receiver.ResolvePath(CanonicalResourceOwnerAuthorityComposer.AuthorityPath)));
        Assert.True(receiverState.CurrentState.PlayerStatus.ResourceProjectionAvailable);
        var row = Assert.Single(receiverState.CurrentState.PlayerStatus.Resources, resource => resource.ResourceKey == "energy");
        Assert.Equal(proof.Last.AfterState!.Current, row.Current);
        Assert.Equal(proof.Last.AfterState.Maximum, row.Maximum);
        Assert.Equal(-1m, row.RecentVisibleDelta);
        Assert.Equal(3, receiverState.CurrentState.PlayerStatus.Resources.Count);
        Report("restored", length);

        // The exact same original bytes are available to all replay consumers.
        // A separate post-load parse uses the existing typed independent oracle.
        var definitions = ResourceDefinitionCatalog.ParseCanonical(
            await receiver.ReadFileAsync(ResourceMaterializationContract.DefinitionsPath), allowMissingPristine: false);
        Assert.True(definitions.IsValid);
        var history = ResourceHistoryState.ParseCanonical(
            await receiver.ReadFileAsync(ResourceMaterializationContract.HistoryPath), definitions.Catalog!,
            allowMissingPristine: false);
        Assert.True(history.IsValid, string.Join(Environment.NewLine, history.Issues));
        Assert.Equal(proof.Count, history.History!.Transitions.Count);
        Assert.Equal(proof.Fingerprint, history.History.Fingerprint);
        foreach (var expected in new[] { proof.First, proof.Middle, proof.Last })
        {
            Assert.True(history.History.TryResolveExactTransition(expected.TransitionId, out var found));
            Assert.Equal(expected, found);
            var probe = ResourceHistoryState.CreateReplayProbe(expected);
            var replay = history.History.ResolveReplay(probe);
            Assert.Equal(ResourceReplayDisposition.Exact, replay.Disposition);
            Assert.Equal(expected, replay.Transition);
            var conflict = history.History.ResolveReplay(probe with { RequestedAmount = probe.RequestedAmount + 1m });
            Assert.Equal(ResourceReplayDisposition.Conflict, conflict.Disposition);
            Assert.Equal(expected, conflict.Transition);
        }
        Report("replay-readback", length);

        void Report(string phase, long bytes) => Console.WriteLine(
            $"RESOURCE_HISTORY_STREAM phase={phase} bytes={bytes} elapsedMs={clock.ElapsedMilliseconds} sampledWorkingSet={Environment.WorkingSet}");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DetachedResourceHistoryCannotReplaceAdmittedOriginal(bool manifested)
    {
        await SeedHistoryAsync(3);
        var state = new StateManager(_files, new(), NullLogger<StateManager>.Instance);
        var service = new SaveLoadService(_files, state, _logger);
        Assert.True(await service.SaveGameAsync("history-before-drift", "resource history source"));
        var source = Assert.Single(Directory.GetFiles(_files.ResolvePath("saves/manual_saves"), "*.zip"));
        if (!manifested)
        {
            using var archive = ZipFile.Open(source, ZipArchiveMode.Update);
            archive.GetEntry(Manifest)!.Delete();
        }
        var sourceHash = await HashFileAsync(source);
        var originalHistory = await HashFileAsync(_files.ResolvePath(ResourceMaterializationContract.HistoryPath));
        var originalState = await HashFileAsync(_files.ResolvePath(ResourceMaterializationContract.StatePath));
        var originalAuthority = await HashFileAsync(_files.ResolvePath(CanonicalResourceOwnerAuthorityComposer.AuthorityPath));
        var originalGeneration = File.ReadAllBytes(_files.SessionGenerationPath);
        await _files.WriteFileAtomicAsync(LiveOnly, "old live");
        int changes = 0, prepared = 0;
        var loader = new SaveLoadService(_files, state, _logger, new SaveLoadServiceHooks
        {
            AfterLoadArchiveExtractedAsync = staging =>
            {
                var target = Path.Combine(staging, ResourceMaterializationContract.HistoryPath);
                var original = File.ReadAllText(target);
                var root = JsonNode.Parse(original)!.AsObject();
                var rows = root["entries"]!.AsArray();
                var middle = Assert.Single(rows, row => row!["transitionId"]!.GetValue<string>() ==
                    "transition_save_history_000002")!;
                middle["sourceEvidence"]!["sourceId"] = "detached_altered_source";
                var changed = root.ToJsonString();
                Assert.NotEqual(original, changed);
                var definitions = ResourceDefinitionCatalog.ParseCanonical(File.ReadAllText(Path.Combine(staging,
                    ResourceMaterializationContract.DefinitionsPath)), allowMissingPristine: false);
                Assert.True(definitions.IsValid);
                var parsed = ResourceHistoryState.ParseCanonical(changed, definitions.Catalog!, allowMissingPristine: false);
                Assert.True(parsed.IsValid, string.Join(Environment.NewLine, parsed.Issues));
                var ledger = ResourceStateContract.ParseCanonical(File.ReadAllText(Path.Combine(staging,
                    ResourceMaterializationContract.StatePath)), definitions.Catalog!, allowMissingPristine: false);
                Assert.True(ledger.IsValid);
                Assert.Empty(parsed.History!.ValidateStateAgreement(ledger.Ledger!));
                File.WriteAllText(target, changed, new UTF8Encoding(false));
                changes++;
                return Task.CompletedTask;
            },
            BeforeLoadLeaseAcquisitionAsync = () => { prepared++; return Task.CompletedTask; }
        });
        var result = await loader.LoadGameWithOutcomeAsync(source);
        Assert.Equal(1, changes);
        Console.WriteLine($"RESOURCE_HISTORY_STAGE_DRIFT manifested={manifested} disposition={result.Disposition} prepared={prepared}");
        Assert.Equal(LoadReplacementDisposition.NotLoaded, result.Disposition);
        Assert.Equal(0, prepared);
        Assert.Contains("Detached resource history", result.Failure!.Message, StringComparison.Ordinal);
        Assert.Equal(originalGeneration, File.ReadAllBytes(_files.SessionGenerationPath));
        Assert.Equal(originalHistory, await HashFileAsync(_files.ResolvePath(ResourceMaterializationContract.HistoryPath)));
        Assert.Equal(originalState, await HashFileAsync(_files.ResolvePath(ResourceMaterializationContract.StatePath)));
        Assert.Equal(originalAuthority, await HashFileAsync(_files.ResolvePath(CanonicalResourceOwnerAuthorityComposer.AuthorityPath)));
        Assert.Equal(sourceHash, await HashFileAsync(source));
        Assert.Equal("old live", await _files.ReadFileAsync(LiveOnly));
        Assert.False(File.Exists(_files.ActiveLoadTransactionJournalPath));
    }

    private sealed record HistoryProof(int Count, string Fingerprint,
        ResourceTransition First, ResourceTransition Middle, ResourceTransition Last);

    private async Task<HistoryProof> SeedHistoryAsync(int mutationCount)
    {
        // Reuse the actual canonical Mortal resource owner and initial
        // materialized world, not a static/unbound synthetic owner.
        await MortalLiveSeedBuilder.PrepareAsync(_files, TestRepoPaths.BaseSessionRoot, seed: null, stateOnly: true);
        var definitions = ResourceDefinitionCatalog.ParseCanonical(
            await _files.ReadFileAsync(ResourceMaterializationContract.DefinitionsPath), allowMissingPristine: false);
        Assert.True(definitions.IsValid);
        var ledger = ResourceStateContract.ParseCanonical(
            await _files.ReadFileAsync(ResourceMaterializationContract.StatePath), definitions.Catalog!,
            allowMissingPristine: false);
        Assert.True(ledger.IsValid);
        var history = ResourceHistoryState.ParseCanonical(
            await _files.ReadFileAsync(ResourceMaterializationContract.HistoryPath), definitions.Catalog!,
            allowMissingPristine: false);
        Assert.True(history.IsValid);
        var initial = Assert.Single(ledger.Ledger!.Entries, e => e.Coordinate.ResourceKey == "energy");
        var initialTransition = Assert.Single(history.History!.Transitions,
            e => e.Coordinate == initial.Coordinate);
        var transitions = new List<ResourceTransition>(mutationCount + history.History.Transitions.Count);
        transitions.AddRange(history.History.Transitions);
        var before = initial.Snapshot;
        Assert.True(before.Current >= 1m && before.Current == before.Maximum);
        for (int index = 1; index <= mutationCount; index++)
        {
            bool spend = index % 2 != 0;
            var turn = initialTransition.Turn + index;
            var id = $"save_history_{index:D6}";
            var after = before with { Current = before.Current + (spend ? -1m : 1m) };
            transitions.Add(new ResourceTransition(
                $"transition_{id}", $"operation_{id}", $"turn_{turn}:resource_history:1",
                "ordinary_action", id, ResourceMutationPhase.DirectOutcome, 100, 0,
                initial.Coordinate, spend ? ResourceTransitionOperation.Spend : ResourceTransitionOperation.Gain,
                1m, 1m, ResourceTransitionOutcome.Applied, null, before, after,
                new ResourceSourceEvidence("ordinary_action", id, initialTransition.SourceEvidence.AuthorityFingerprint),
                initialTransition.PolicyFingerprint, null, turn));
            before = after;
        }
        var last = transitions[^1];
        var extended = ResourceHistoryState.CreateValidated(transitions, definitions.Catalog!);
        Assert.True(extended.IsValid, string.Join(Environment.NewLine, extended.Issues));
        var extendedState = new ResourceStateLedger(ledger.Ledger.Entries.Select(entry =>
            entry.Coordinate != initial.Coordinate ? entry : entry with
            {
                Current = last.AfterState!.Current,
                Chronology = entry.Chronology with
                {
                    LastTransitionId = last.TransitionId,
                    LastEventRef = last.EventRef,
                    LastTransitionTurn = last.Turn
                }
            }));
        Assert.Empty(extended.History!.ValidateStateAgreement(extendedState));
        var authority = await CanonicalResourceOwnerAuthorityComposer.ComposeAsync(definitions.Catalog!,
            path => _files.ReadFileAsync(path), extendedState, extended.History,
            CanonicalResourceOwnerAuthorityPurpose.ExistingSessionValidation);
        Assert.True(authority.IsValid, string.Join(Environment.NewLine, authority.Issues));
        Assert.Empty(authority.Authority!.ValidateCanonicalAgreement(extendedState, extended.History));
        // Fixture generation uses the existing exact canonical writer, not
        // inflated padding or a ZIP declared-size attack. Save itself is ordinary.
        File.WriteAllText(_files.ResolvePath(ResourceMaterializationContract.HistoryPath),
            extended.History.ToCanonicalJson(), new UTF8Encoding(false));
        await _files.WriteFileAtomicAsync(ResourceMaterializationContract.StatePath, extendedState.ToCanonicalJson());
        return new HistoryProof(extended.History.Transitions.Count, extended.History.Fingerprint,
            initialTransition, transitions[transitions.Count / 2], last);
    }

    private static async Task<string> HashFileAsync(string path)
    {
        await using var stream = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }
}
