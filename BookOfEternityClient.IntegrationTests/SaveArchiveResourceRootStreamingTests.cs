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
public sealed class SaveArchiveResourceRootStreamingTests : IDisposable
{
    private const string Definitions = ResourceMaterializationContract.DefinitionsPath;
    private const string State = ResourceMaterializationContract.StatePath;
    private const string History = ResourceMaterializationContract.HistoryPath;
    private const string Authority = CanonicalResourceOwnerAuthorityComposer.AuthorityPath;
    private const long FormerEntryLimit = 64L * 1024 * 1024;
    private const string LiveOnly = "lore/resource-root-stream-old-live.bin";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "boe-resource-root-stream-" + Guid.NewGuid().ToString("N"));
    private readonly FileSystemManager _files;
    private readonly PortableSaveFixture.CaptureLogger _logger = new();

    public SaveArchiveResourceRootStreamingTests()
    {
        Directory.CreateDirectory(_root);
        _files = new FileSystemManager(_root, NullLogger<FileSystemManager>.Instance);
        _files.EnsureDirectoryStructure();
        Directory.CreateDirectory(Path.GetDirectoryName(_files.SessionGenerationPath)!);
        File.WriteAllBytes(_files.SessionGenerationPath, JsonSerializer.SerializeToUtf8Bytes(
            new { schemaVersion = 1, generationId = Guid.NewGuid().ToString("N") }));
    }

    [Theory]
    [InlineData(Definitions)]
    [InlineData(State)]
    public Task ActualWriterSmallCanonicalResourceRootLoads(string member) => RoundTripAsync(member, false);

    [Theory]
    [InlineData(Definitions)]
    [InlineData(State)]
    public Task ActualWriterLargeValidResourceRootLoads(string member) => RoundTripAsync(member, true);

    [Theory]
    [InlineData(Definitions, true)]
    [InlineData(Definitions, false)]
    [InlineData(State, true)]
    [InlineData(State, false)]
    public async Task DetachedRequiredRootCannotChangeOriginalRawIdentity(string member, bool manifested)
    {
        await MortalLiveSeedBuilder.PrepareAsync(_files, TestRepoPaths.BaseSessionRoot, seed: null, stateOnly: true);
        var before = await ReadAndVerifyAsync(_files);
        var roots = new[] { Definitions, State, History, Authority };
        var hashes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var path in roots)
            hashes.Add(path, await HashFileAsync(_files.ResolvePath(path)));
        var service = new SaveLoadService(_files,
            new StateManager(_files, new(), NullLogger<StateManager>.Instance), _logger);
        Assert.True(await service.SaveGameAsync("resource-root-drift", "Original canonical resource roots"),
            string.Join(Environment.NewLine, _logger.Errors));
        var archivePath = Assert.Single(Directory.GetFiles(_files.ResolvePath("saves/manual_saves"), "*.zip"));
        if (!manifested)
        {
            using var archive = ZipFile.Open(archivePath, ZipArchiveMode.Update);
            archive.GetEntry("save_manifest.json")!.Delete();
        }
        var sourceHash = await HashFileAsync(archivePath);
        var generation = File.ReadAllBytes(_files.SessionGenerationPath);
        await _files.WriteFileAtomicAsync(LiveOnly, "old live");
        int extracted = 0, prepared = 0;
        var loader = new SaveLoadService(_files,
            new StateManager(_files, new(), NullLogger<StateManager>.Instance), _logger, new SaveLoadServiceHooks
        {
            AfterLoadArchiveExtractedAsync = staging =>
            {
                // Valid JSON formatting drift with unchanged domain semantics.
                File.AppendAllText(Path.Combine(staging, member), "\n", new UTF8Encoding(false));
                extracted++;
                return Task.CompletedTask;
            },
            BeforeLoadLeaseAcquisitionAsync = () => { prepared++; return Task.CompletedTask; }
        });
        var outcome = await loader.LoadGameWithOutcomeAsync(archivePath);
        Assert.Equal(1, extracted);
        Assert.Equal(0, prepared);
        Assert.Equal(LoadReplacementDisposition.NotLoaded, outcome.Disposition);
        Assert.Contains(member == Definitions ? "Detached resource definitions" : "Detached resource state",
            outcome.Failure!.Message, StringComparison.Ordinal);
        Assert.Contains(member, outcome.Failure!.Message, StringComparison.Ordinal);
        Assert.Equal(generation, File.ReadAllBytes(_files.SessionGenerationPath));
        Assert.Equal(sourceHash, await HashFileAsync(archivePath));
        foreach (var path in roots)
            Assert.Equal(hashes[path], await HashFileAsync(_files.ResolvePath(path)));
        Assert.Equal("old live", await _files.ReadFileAsync(LiveOnly));
        Assert.False(File.Exists(_files.ActiveLoadTransactionJournalPath));
        Assert.Equal(before, await ReadAndVerifyAsync(_files));
    }

    private async Task RoundTripAsync(string member, bool large)
    {
        var clock = Stopwatch.StartNew();
        await MortalLiveSeedBuilder.PrepareAsync(_files, TestRepoPaths.BaseSessionRoot, seed: null, stateOnly: true);
        var baseline = await ReadAndVerifyAsync(_files);
        var count = await WriteLayoutStressAsync(member, large);
        var length = new FileInfo(_files.ResolvePath(member)).Length;
        Assert.Equal(large, length > FormerEntryLimit);
        Assert.Equal(baseline, await ReadAndVerifyAsync(_files));
        Report("fixture");

        var original = new Dictionary<string, (long Length, string Hash)>(StringComparer.Ordinal);
        foreach (var path in new[] { Definitions, State, History, Authority })
        {
            var file = _files.ResolvePath(path);
            original.Add(path, (new FileInfo(file).Length, await HashFileAsync(file)));
        }

        var service = new SaveLoadService(_files,
            new StateManager(_files, new(), NullLogger<StateManager>.Instance), _logger);
        Assert.True(await service.SaveGameAsync("resource-root-stream", "Current canonical resource roots"),
            string.Join(Environment.NewLine, _logger.Errors));
        var archivePath = Assert.Single(Directory.GetFiles(_files.ResolvePath("saves/manual_saves"), "*.zip"));
        var sourceHash = await HashFileAsync(archivePath);
        string archivedAuthority;
        using (var archive = ZipFile.OpenRead(archivePath))
        {
            using var manifestStream = archive.GetEntry("save_manifest.json")!.Open();
            using var manifest = JsonDocument.Parse(manifestStream);
            foreach (var path in new[] { Definitions, State, History })
            {
                var entry = Assert.IsType<ZipArchiveEntry>(archive.GetEntry(path));
                Assert.Equal(original[path].Length, entry.Length);
                await using var stream = entry.Open();
                Assert.Equal(original[path].Hash, Convert.ToHexString(await SHA256.HashDataAsync(stream)));
                var row = Assert.Single(manifest.RootElement.GetProperty("entries").EnumerateArray(),
                    item => item.GetProperty("path").GetString() == path);
                Assert.Equal(original[path].Length, row.GetProperty("length").GetInt64());
                Assert.Equal(original[path].Hash, row.GetProperty("sha256").GetString(), ignoreCase: true);
            }
            var authorityEntry = Assert.IsType<ZipArchiveEntry>(archive.GetEntry(Authority));
            using var authorityStream = authorityEntry.Open();
            using var authorityMemory = new MemoryStream();
            await authorityStream.CopyToAsync(authorityMemory);
            var authorityBytes = authorityMemory.ToArray();
            archivedAuthority = Convert.ToHexString(SHA256.HashData(authorityBytes));
            var authorityRow = Assert.Single(manifest.RootElement.GetProperty("entries").EnumerateArray(),
                item => item.GetProperty("path").GetString() == Authority);
            Assert.Equal(authorityBytes.LongLength, authorityRow.GetProperty("length").GetInt64());
            Assert.Equal(archivedAuthority, authorityRow.GetProperty("sha256").GetString(), ignoreCase: true);
            Assert.True(JsonNode.DeepEquals(JsonNode.Parse((await _files.ReadFileAsync(Authority))!),
                JsonNode.Parse(authorityBytes)));
        }
        Report("saved");

        Exception? raw;
        using (var source = File.OpenRead(archivePath))
            raw = Record.Exception(() => SaveLoadService.ValidateTrustedArchiveBeforeMaterialization(source));
        var listed = await service.GetAvailableSavesAsync("saves/manual_saves");
        var oldGeneration = File.ReadAllBytes(_files.SessionGenerationPath);
        _files.DeleteFile(member);
        Assert.False(_files.FileExists(member));
        await _files.WriteFileAtomicAsync(LiveOnly, "old live");
        var receiver = new FileSystemManager(_root, NullLogger<FileSystemManager>.Instance);
        var receiverState = new StateManager(receiver, new(), NullLogger<StateManager>.Instance);
        var loader = new SaveLoadService(receiver, receiverState, _logger);
        var outcome = await loader.LoadGameWithOutcomeAsync(archivePath);
        Report("load");
        Console.WriteLine($"RESOURCE_ROOT_STREAM member={member} rows={count} bytes={length} raw={raw?.Message ?? "accepted"} listed={listed.Count} disposition={outcome.Disposition} failure={outcome.Failure?.Message}");
        if (outcome.Disposition == LoadReplacementDisposition.NotLoaded)
        {
            Assert.Equal(oldGeneration, File.ReadAllBytes(receiver.SessionGenerationPath));
            Assert.Equal("old live", await receiver.ReadFileAsync(LiveOnly));
            Assert.False(receiver.FileExists(member));
            foreach (var path in original.Keys.Where(path => path != member))
                Assert.Equal(original[path].Hash, await HashFileAsync(receiver.ResolvePath(path)));
        }
        Assert.False(File.Exists(receiver.ActiveLoadTransactionJournalPath));
        Assert.Equal(sourceHash, await HashFileAsync(archivePath));
        Assert.Null(raw);
        Assert.Single(listed);
        Assert.Equal(LoadReplacementDisposition.Committed, outcome.Disposition);
        Assert.NotNull(outcome.EstablishedGeneration);
        Assert.Null(outcome.Failure);
        Assert.False(outcome.NeedsFollowUp);
        Assert.False(outcome.ContinuationBlocked);
        Assert.False(oldGeneration.AsSpan().SequenceEqual(File.ReadAllBytes(receiver.SessionGenerationPath)));
        Assert.False(receiver.FileExists(LiveOnly));
        foreach (var path in new[] { Definitions, State, History })
        {
            var file = receiver.ResolvePath(path);
            Assert.Equal(original[path].Length, new FileInfo(file).Length);
            Assert.Equal(original[path].Hash, await HashFileAsync(file));
        }
        Assert.Equal(archivedAuthority, await HashFileAsync(receiver.ResolvePath(Authority)));
        Assert.True(receiverState.CurrentState.PlayerStatus.ResourceProjectionAvailable);
        var energy = Assert.Single(receiverState.CurrentState.PlayerStatus.Resources, resource => resource.ResourceKey == "energy");
        Assert.Equal(baseline.EnergyCurrent, energy.Current);
        Assert.Equal(baseline.EnergyMaximum, energy.Maximum);
        Assert.Equal(3, receiverState.CurrentState.PlayerStatus.Resources.Count);
        Report("restored");
        Assert.Equal(baseline, await ReadAndVerifyAsync(receiver));
        Report("canonical-readback");

        void Report(string phase) => Console.WriteLine(
            $"RESOURCE_ROOT_STREAM phase={phase} elapsedMs={clock.ElapsedMilliseconds} sampledWorkingSet={Environment.WorkingSet}");
    }

    // Actual valid resource rows and unchanged content. This deliberately
    // stresses legal JSON layout/expanded byte size, not an organic game
    // with implausibly huge resource identifiers or display labels.
    private async Task<int> WriteLayoutStressAsync(string path, bool large)
    {
        var arrayName = path == Definitions ? "definitions" : "entries";
        using var document = JsonDocument.Parse((await _files.ReadFileAsync(path))!);
        var root = document.RootElement;
        var rows = root.GetProperty(arrayName);
        int count = rows.GetArrayLength();
        Assert.True(count > 0);
        using var output = new FileStream(_files.ResolvePath(path), FileMode.Create, FileAccess.Write);
        using var writer = new StreamWriter(output, new UTF8Encoding(false));
        writer.Write("{\"schemaVersion\":");
        writer.Write(root.GetProperty("schemaVersion").GetRawText());
        writer.Write(",\""); writer.Write(arrayName); writer.Write("\":[");
        var spaces = new string(' ', 64 * 1024);
        int blocks = large ? (70 * 1024 * 1024) / spaces.Length : 0;
        int index = 0;
        foreach (var row in rows.EnumerateArray())
        {
            if (index > 0) writer.Write(',');
            int blocksForRow = blocks / count + (index < blocks % count ? 1 : 0);
            for (int block = 0; block < blocksForRow; block++) { writer.Write(spaces); writer.Write('\n'); }
            writer.Write(row.GetRawText());
            index++;
        }
        writer.Write("]}");
        return count;
    }

    private sealed record ResourceProof(string Definitions, string State, string History, int Count, decimal EnergyCurrent, decimal EnergyMaximum);

    private static async Task<ResourceProof> ReadAndVerifyAsync(FileSystemManager files)
    {
        var definitions = ResourceDefinitionCatalog.ParseCanonical(await files.ReadFileAsync(Definitions), false);
        Assert.True(definitions.Catalog != null && definitions.Issues.Count == 0, string.Join(Environment.NewLine, definitions.Issues));
        var state = ResourceStateContract.ParseCanonical(await files.ReadFileAsync(State), definitions.Catalog!, false);
        Assert.True(state.IsValid, string.Join(Environment.NewLine, state.Issues));
        var history = ResourceHistoryState.ParseCanonical(await files.ReadFileAsync(History), definitions.Catalog!, false);
        Assert.True(history.IsValid, string.Join(Environment.NewLine, history.Issues));
        Assert.Empty(history.History!.ValidateStateAgreement(state.Ledger!));
        var owner = await CanonicalResourceOwnerAuthorityComposer.ComposeAsync(definitions.Catalog!,
            path => files.ReadFileAsync(path), state.Ledger, history.History,
            CanonicalResourceOwnerAuthorityPurpose.ExistingSessionValidation);
        Assert.True(owner.IsValid, string.Join(Environment.NewLine, owner.Issues));
        Assert.Empty(owner.Authority!.ValidateCanonicalAgreement(state.Ledger!, history.History));
        var energy = Assert.Single(state.Ledger!.Entries, entry => entry.Coordinate.ResourceKey == "energy");
        return new(definitions.Catalog!.ToCanonicalJson(), state.Ledger.Fingerprint,
            history.History.Fingerprint, state.Ledger.Entries.Count, energy.Current, energy.Maximum);
    }

    private static async Task<string> HashFileAsync(string path)
    {
        await using var input = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(input));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }
}
