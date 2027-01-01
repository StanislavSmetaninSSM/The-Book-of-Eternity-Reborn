using System.IO.Compression;
using System.Linq;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BookOfEternityClient.Configuration;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BookOfEternityClient.Tests;

[Trait("Category", "ProcessIntegration")]
public sealed class SaveLoadServiceTests : IDisposable
{
    private readonly string _rootPath;
    private readonly FileSystemManager _fs;
    private readonly SaveLoadService _service;
    private readonly PortableSaveFixture.CaptureLogger _serviceLogger = new();

    public SaveLoadServiceTests()
    {
        _rootPath = Path.Combine(Path.GetTempPath(), "boe-save-load-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_rootPath);

        _fs = new FileSystemManager(_rootPath, NullLogger<FileSystemManager>.Instance);
        _fs.EnsureDirectoryStructure();
        _fs.WriteFileAtomicAsync(
                "game_state/meta/soul_state.json",
                """
                {
                  "soulName": "Тестовая Душа",
                  "currentRealm": "Mortal World",
                  "currentIncarnation": 1
                }
                """)
            .GetAwaiter()
            .GetResult();
        _fs.WriteFileAtomicAsync(
                "game_state/world/test_fixture_state.json",
                """{ "state": "test-fixture" }""")
            .GetAwaiter()
            .GetResult();
        var resourceBootstrap = ResourceBootstrapStateBuilder.BuildPristine();
        _fs.WriteFileAtomicAsync(
                ResourceMaterializationContract.DefinitionsPath,
                resourceBootstrap.Definitions!.ToCanonicalJson())
            .GetAwaiter()
            .GetResult();
        _fs.WriteFileAtomicAsync(
                ResourceMaterializationContract.StatePath,
                resourceBootstrap.State!.ToCanonicalJson())
            .GetAwaiter()
            .GetResult();
        _fs.WriteFileAtomicAsync(
                ResourceMaterializationContract.HistoryPath,
                resourceBootstrap.History!.ToCanonicalJson())
            .GetAwaiter()
            .GetResult();
        _fs.WriteFileAtomicAsync(
                CanonicalResourceOwnerAuthorityComposer.AuthorityPath,
                "{\"schemaVersion\":1,\"historicalOwners\":[],\"capacityDrafts\":[]}")
            .GetAwaiter()
            .GetResult();

        var settings = new GameSettings();
        var stateManager = new StateManager(_fs, settings, NullLogger<StateManager>.Instance);
        stateManager.RefreshGameStateAsync().GetAwaiter().GetResult();
        _service = new SaveLoadService(_fs, stateManager, _serviceLogger);
    }

    private const string DaemonArchiveStatus = "game_state/control/gm_daemon_status.json";
    private const string ArchivedDaemonStatus = """{"status":"running","pid":123,"daemonGuardVersion":1,"terminalSettled":false}""";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SaveGameAsync_OmitsDaemonStatusWithoutTouchingLiveStatus(bool autosave)
    {
        await _fs.WriteFileAtomicAsync(DaemonArchiveStatus, ArchivedDaemonStatus);
        if (autosave)
            Assert.True(await _service.AutosaveAsync(1));
        else
            Assert.True(await _service.SaveGameAsync("daemon-status", "runtime-only status"));
        var directory = autosave ? "saves/autosaves" : "saves/manual_saves";
        var save = Assert.Single(await _service.GetAvailableSavesAsync(directory));
        using var archive = ZipFile.OpenRead(save.FileName);
        Assert.Null(archive.GetEntry(DaemonArchiveStatus));
        await using var manifestStream = archive.GetEntry("save_manifest.json")!.Open();
        using var manifest = await JsonDocument.ParseAsync(manifestStream);
        Assert.DoesNotContain(manifest.RootElement.GetProperty("entries").EnumerateArray(),
            row => row.GetProperty("path").GetString() == DaemonArchiveStatus);
        Assert.Equal(ArchivedDaemonStatus, await _fs.ReadFileAsync(DaemonArchiveStatus));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LoadGameAsync_VerifiesButNeverInstallsLegacyDaemonStatus(bool corrupt)
    {
        const string durable = "game_state/world/test_fixture_state.json";
        var originalDurable = await _fs.ReadFileAsync(durable);
        Assert.True(await _service.SaveGameAsync("legacy-daemon-status", "legacy fixture base"));
        var source = Assert.Single(await _service.GetAvailableSavesAsync("saves/manual_saves")).FileName;
        using (var archive = ZipFile.Open(source, ZipArchiveMode.Update))
        {
            var entry = archive.GetEntry("save_manifest.json")!;
            JsonNode manifest;
            await using (var stream = entry.Open())
                manifest = (await JsonNode.ParseAsync(stream))!;
            entry.Delete();
            var bytes = Encoding.UTF8.GetBytes(ArchivedDaemonStatus);
            manifest["entries"]!.AsArray().Add(new JsonObject
            {
                ["path"] = DaemonArchiveStatus,
                ["length"] = bytes.LongLength,
                ["sha256"] = Convert.ToHexString(SHA256.HashData(bytes))
            });
            await WriteArchiveEntryAsync(archive, "save_manifest.json", manifest.ToJsonString());
            await WriteArchiveEntryAsync(archive, DaemonArchiveStatus, corrupt
                ? ArchivedDaemonStatus.Replace("123", "124", StringComparison.Ordinal)
                : ArchivedDaemonStatus);
        }
        byte[] sourceHash;
        await using (var stream = File.OpenRead(source))
            sourceHash = await SHA256.HashDataAsync(stream);
        const string newer = """{"state":"live after the save"}""";
        await _fs.WriteFileAtomicAsync(durable, newer);
        var listed = await _service.GetAvailableSavesAsync("saves/manual_saves");
        Assert.Single(listed); // Listing must not rehash the archive payload.
        Assert.Equal(!corrupt, await _service.LoadGameAsync(source));
        Assert.False(_fs.FileExists(DaemonArchiveStatus));
        Assert.Equal(corrupt ? newer : originalDurable, await _fs.ReadFileAsync(durable));
        await using (var stream = File.OpenRead(source))
            Assert.Equal(sourceHash, await SHA256.HashDataAsync(stream));
    }

    // The signed payload belongs to the live pending operation, not a save.
    // Opaque fixture bytes suffice for the archive path classifier; the real
    // signed sidecar was independently witnessed in an actual autosave.
    private const string ArchivedPendingAuthority = """{"formatVersion":4,"payloadJsonBase64":"dGVzdC10dXJuLWF1dGhvcml0eQ=="}""";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SaveGameAsync_OmitsPendingAuthorityWithoutTouchingLiveSidecar(bool autosave)
    {
        const string path = PendingTurnSnapshotAuthority.AuthorityPath;
        await _fs.WriteFileAtomicAsync(path, ArchivedPendingAuthority);
        if (autosave)
            Assert.True(await _service.AutosaveAsync(1));
        else
            Assert.True(await _service.SaveGameAsync("pending-authority", "runtime sidecar"));
        var directory = autosave ? "saves/autosaves" : "saves/manual_saves";
        var save = Assert.Single(await _service.GetAvailableSavesAsync(directory));
        using var archive = ZipFile.OpenRead(save.FileName);
        Assert.Null(archive.GetEntry(path));
        await using var manifestStream = archive.GetEntry("save_manifest.json")!.Open();
        using var manifest = await JsonDocument.ParseAsync(manifestStream);
        Assert.DoesNotContain(manifest.RootElement.GetProperty("entries").EnumerateArray(),
            row => row.GetProperty("path").GetString() == path);
        Assert.Equal(ArchivedPendingAuthority, await _fs.ReadFileAsync(path));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LoadGameAsync_VerifiesButNeverInstallsManifestedPendingAuthority(bool corrupt)
    {
        const string path = PendingTurnSnapshotAuthority.AuthorityPath;
        const string durable = "game_state/world/test_fixture_state.json";
        var originalDurable = await _fs.ReadFileAsync(durable);
        Assert.True(await _service.SaveGameAsync("manifested-pending-authority", "actual older runtime member shape"));
        var source = Assert.Single(await _service.GetAvailableSavesAsync("saves/manual_saves")).FileName;
        using (var archive = ZipFile.Open(source, ZipArchiveMode.Update))
        {
            var entry = archive.GetEntry("save_manifest.json")!;
            JsonNode manifest;
            await using (var stream = entry.Open())
                manifest = (await JsonNode.ParseAsync(stream))!;
            entry.Delete();
            var bytes = Encoding.UTF8.GetBytes(ArchivedPendingAuthority);
            manifest["entries"]!.AsArray().Add(new JsonObject
            {
                ["path"] = path,
                ["length"] = bytes.LongLength,
                ["sha256"] = Convert.ToHexString(SHA256.HashData(bytes))
            });
            await WriteArchiveEntryAsync(archive, "save_manifest.json", manifest.ToJsonString());
            await WriteArchiveEntryAsync(archive, path, corrupt
                ? ArchivedPendingAuthority.Replace("dGVz", "eGVz", StringComparison.Ordinal)
                : ArchivedPendingAuthority);
        }
        byte[] sourceHash;
        await using (var stream = File.OpenRead(source))
            sourceHash = await SHA256.HashDataAsync(stream);
        const string newer = """{"state":"live after the save"}""";
        await _fs.WriteFileAtomicAsync(durable, newer);
        Assert.Single(await _service.GetAvailableSavesAsync("saves/manual_saves"));
        Assert.Equal(!corrupt, await _service.LoadGameAsync(source));
        Assert.False(_fs.FileExists(path));
        Assert.Equal(corrupt ? newer : originalDurable, await _fs.ReadFileAsync(durable));
        await using (var stream = File.OpenRead(source))
            Assert.Equal(sourceHash, await SHA256.HashDataAsync(stream));
    }

    [Fact]
    public async Task SaveGameAsync_DoesNotWaitForOccupiedExcludedPendingAuthority()
    {
        const string path = PendingTurnSnapshotAuthority.AuthorityPath;
        await _fs.WriteFileAtomicAsync(path, ArchivedPendingAuthority);
        var target = _fs.ResolvePath(path);
        Task<bool> save;
        bool completedDuringHold;
        using (var holder = new FileStream(target, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var busy = Assert.ThrowsAny<IOException>(() =>
            {
                using var probe = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.Read);
            });
            Assert.True(FileSystemManager.IsSupportedConstructorSharingFailure(busy));
            // Save is the actual method. Release the fixture on timeout and
            // settle that same invocation; never create another save.
            save = _service.SaveGameAsync("occupied-pending-authority", "excluded runtime sidecar");
            completedDuringHold = await Task.WhenAny(save, Task.Delay(TimeSpan.FromSeconds(20))) == save;
        }
        Assert.True(await save.WaitAsync(TimeSpan.FromSeconds(90)));
        var archivePath = Assert.Single(await _service.GetAvailableSavesAsync("saves/manual_saves")).FileName;
        using var archive = ZipFile.OpenRead(archivePath);
        Assert.True(completedDuringHold, "Save unnecessarily waited on the occupied runtime-only authority sidecar.");
        Assert.Null(archive.GetEntry(path));
        Assert.Equal(ArchivedPendingAuthority, await _fs.ReadFileAsync(path));
    }

    [Fact]
    public async Task PendingTurnReader_LargeUnselectedRollbackUsesBoundedMemoryAndChecksFreshBytes()
    {
        const string lore = "lore/authority-mechanics.bin";
        const string soul = "game_state/meta/soul_state.json";
        const long length = 64L * 1024 * 1024 + 1;
        await _fs.WriteFileAtomicAsync(soul,
            """{"currentRealm":"Chaos Sea","soulName":"Проверочная душа","currentIncarnation":0}""");
        await using (var file = File.Create(_fs.ResolvePath(lore)))
        {
            file.Position = length - 1;
            file.WriteByte(151);
        }
        const string encoded = "lore/authority-encoded.bin";
        const string blank = "lore/authority-blank.bin";
        const string late = "lore/authority-late.bin";
        var utf32 = new UTF32Encoding(bigEndian: false, byteOrderMark: true);
        await File.WriteAllBytesAsync(_fs.ResolvePath(encoded),
            utf32.GetPreamble().Concat(utf32.GetBytes("Элиара")).ToArray());
        await File.WriteAllBytesAsync(_fs.ResolvePath(blank),
            utf32.GetPreamble().Concat(utf32.GetBytes(" \t\u2003\r\n")).ToArray());
        await File.WriteAllBytesAsync(_fs.ResolvePath(late), Encoding.UTF8.GetBytes(new string(' ', 4500) + "x"));
        const string story = "stories/mortal_life_1.jsonl";
        const string bomOnlyStory = "stories/mortal_life_2.jsonl";
        var storyText = "{\"turn\":1,\"narrative\":\"" + new string('я', 8191) + "🐦\"}\r\n{\"turn\":2}";
        await File.WriteAllBytesAsync(_fs.ResolvePath(story), utf32.GetPreamble().Concat(utf32.GetBytes(storyText)).ToArray());
        await File.WriteAllBytesAsync(_fs.ResolvePath(bomOnlyStory), Encoding.UTF8.GetPreamble());
        var engine = ProductionLoadGameEngine.Create(_fs, new GameSettings { GmBridgeEnabled = false });
        var request = new BookOfEternityClient.Models.TurnRequest
        {
            SessionId = Guid.NewGuid().ToString("N"), TurnNumber = 2, PlayerAction = "Осматриваю берег.",
            ProgressionControl = new() { CurrentRealm = "Chaos Sea" }
        };
        var backup = await engine.CaptureOriginalRollbackAsync("mechanics-scale");
        var physical = _fs.ResolvePath(backup.BackupFiles[lore]);
        Assert.Equal(length, new FileInfo(physical).Length);
        var originals = await engine.CaptureOriginalValidationSnapshotAsync(request, backup, "обработки хода");
        var expected = File.ReadAllBytes(_fs.ResolvePath(originals[soul]));
        var storyManifest = JsonSerializer.Deserialize<LiveTurnPendingSnapshotManifest>(
            (await _fs.ReadFileAsync(LiveTurnPreparationService.PendingTurnSnapshotManifestPath))!,
            LiveTurnPreparationService.ManifestJsonOptions)!;
        var continuity = storyManifest.ClientOwnedValidationHashes;
        Assert.Equal(PendingTurnSnapshotAuthority.ComputeSha256(storyText), continuity[story]);
        Assert.Equal(PendingTurnSnapshotAuthority.ComputeSha256(string.Empty), continuity[bomOnlyStory]);
        Assert.DoesNotContain("stories/mortal_life_3.jsonl", continuity.Keys);
        await _fs.WriteFileAtomicAsync("input/turn_request.json",
            JsonSerializer.Serialize(request, SharedJsonOptions.PrettyCamelCaseUnsafeRelaxed));

        // Use a genuine exact-hash manifest through the same predicate as RealmSegregation.
        var manifestType = typeof(ValidationService).GetNestedType("ValidationPendingTurnSnapshotManifest",
            System.Reflection.BindingFlags.NonPublic)!;
        var manifest = JsonSerializer.Deserialize(
            (await _fs.ReadFileAsync(LiveTurnPreparationService.PendingTurnSnapshotManifestPath))!,
            manifestType, LiveTurnPreparationService.ManifestJsonOptions)!;
        var validator = new ValidationService(_fs, NullLogger<ValidationService>.Instance);
        var comparison = typeof(ValidationService).GetMethod("DescribeTrackedFileChangeAgainstManifestAsync",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        async Task<string> Describe(string path)
        {
            var compared = (Task)comparison.Invoke(validator, [manifest, path])!;
            await compared;
            return compared.GetType().GetProperty("Result")!.GetValue(compared)!.ToString()!;
        }
        var comparisonStart = GC.GetTotalAllocatedBytes(precise: true);
        Assert.Equal("Unchanged", await Describe(lore));
        var comparisonAllocated = GC.GetTotalAllocatedBytes(precise: true) - comparisonStart;
        Assert.True(comparisonAllocated < length,
            $"Equality comparison allocated {comparisonAllocated:N0} bytes for a {length:N0}-byte lore member.");
        Assert.Equal("Unchanged", await Describe(encoded));
        Assert.Equal("Unchanged", await Describe(late));
        Assert.Equal("MissingValidatedBaseline", await Describe(blank));
        await File.WriteAllBytesAsync(_fs.ResolvePath(encoded), Encoding.UTF8.GetBytes("Элиара"));
        Assert.Equal("Unchanged", await Describe(encoded)); // Different valid encodings, same text.
        await File.WriteAllBytesAsync(_fs.ResolvePath(encoded), Encoding.UTF8.GetBytes("Зерно"));
        Assert.Equal("Changed", await Describe(encoded));
        File.Delete(_fs.ResolvePath(encoded));
        Assert.Equal("Changed", await Describe(encoded));
        using (var file = File.OpenWrite(_fs.ResolvePath(originals[encoded])))
        {
            file.Position = file.Length - 1;
            file.WriteByte(1);
        }
        Assert.Equal("MissingValidatedBaseline", await Describe(encoded));
        File.Delete(_fs.ResolvePath(originals[encoded]));
        Assert.Equal("MissingValidatedBaseline", await Describe(encoded));
        var restoredEncoding = utf32.GetPreamble().Concat(utf32.GetBytes("Элиара")).ToArray();
        await File.WriteAllBytesAsync(_fs.ResolvePath(encoded), restoredEncoding);
        await File.WriteAllBytesAsync(_fs.ResolvePath(originals[encoded]), restoredEncoding);
        var authorityPath = _fs.ResolvePath(PendingTurnSnapshotAuthority.AuthorityPath);
        var authorityBytes = await File.ReadAllBytesAsync(authorityPath);
        File.Delete(authorityPath);
        Assert.Equal("MissingValidatedBaseline", await Describe(encoded));
        await File.WriteAllBytesAsync(authorityPath, authorityBytes);

        using (var main = _fs.BeginMainAdmission())
        {
            await main.AcquireAsync();
            await using (var generationLease = await _fs.AcquireCanonicalWriteLeaseAsync())
                _fs.GetOrCreateSessionGeneration(generationLease);
            var scopeRunner = typeof(ValidationService).GetMethod("RunPendingSnapshotValidationAsync",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            var lookup = typeof(ValidationService).GetMethod("CurrentPendingSnapshotLookup",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            Task<List<ValidationIssue>> RunWithLookup(Action? mutation = null)
            {
                Func<Task<List<ValidationIssue>>> consume = () =>
                {
                    var result = lookup.Invoke(validator, [null])!;
                    Assert.Equal("Usable", result.GetType().GetProperty("Status")!.GetValue(result)!.ToString());
                    mutation?.Invoke();
                    return Task.FromResult(new List<ValidationIssue>());
                };
                return (Task<List<ValidationIssue>>)scopeRunner.Invoke(validator, [consume])!;
            }
            var scopeStart = GC.GetTotalAllocatedBytes(precise: true);
            Assert.Empty(await RunWithLookup());
            var scopeAllocated = GC.GetTotalAllocatedBytes(precise: true) - scopeStart;
            Assert.True(scopeAllocated < length,
                $"Reserved physical evidence allocated {scopeAllocated:N0} bytes for a {length:N0}-byte rollback.");
            var scopeDrift = await Assert.ThrowsAsync<InvalidDataException>(() => RunWithLookup(() =>
            {
                using var file = File.OpenWrite(physical);
                file.Position = length - 1;
                file.WriteByte(153);
            }));
            Assert.Contains("Pending snapshot dependencies changed", scopeDrift.Message);
            using (var restore = File.OpenWrite(physical))
            {
                restore.Position = length - 1;
                restore.WriteByte(151);
            }
        }

        await using var lease = await _fs.AcquireCanonicalWriteLeaseAsync();
        _fs.GetOrCreateSessionGeneration(lease);
        using var owner = _fs.BeginSourceDataOperationIfNeeded();
        Assert.NotNull(owner);
        var allocationStart = GC.GetTotalAllocatedBytes(precise: true);
        var valid = PendingTurnSnapshotReader.ReadCurrent(_fs, lease, [soul]);
        var allocated = GC.GetTotalAllocatedBytes(precise: true) - allocationStart;
        Assert.True(valid.Success, string.Join("; ", valid.Issues.Select(x => x.Code + ": " + x.Message)));
        Assert.Equal(new[] { soul }, valid.Snapshot!.CoveredLogicalPaths);
        Assert.Equal(expected, valid.Snapshot.ReadRequiredBytes(soul));
        Assert.True(allocated < length, $"Allocated {allocated:N0} bytes for an unselected {length:N0}-byte rollback.");

        allocationStart = GC.GetTotalAllocatedBytes(precise: true);
        var observed = PendingTurnSnapshotReader.ReadObservedNaturalCurrent(_fs, lease, [soul]);
        Assert.True(observed.Success, string.Join("; ", observed.Issues.Select(x => x.Code + ": " + x.Message)));
        var observedSnapshot = observed.Snapshot!;
        var evidence = observed.Evidence!;
        evidence.RequireCurrent(_fs, lease, observedSnapshot);
        var observedAllocated = GC.GetTotalAllocatedBytes(precise: true) - allocationStart;
        Assert.True(observedAllocated < length,
            $"Natural evidence allocated {observedAllocated:N0} bytes for an unselected {length:N0}-byte rollback.");
        Assert.Equal(expected, observedSnapshot.ReadRequiredBytes(soul));
        var row = Assert.Single(evidence.ExportDiagnosticData()["operations"]!.AsArray(),
            operation => operation!["logicalPath"]?.GetValue<string>() == lore);
        Assert.True(row!["digestOnly"]!.GetValue<bool>());
        Assert.Null(row["bytesBase64"]);
        Assert.Equal(backup.BackupHashes[lore], row["rawHash"]!.GetValue<string>(), ignoreCase: true);

        using (var file = File.OpenWrite(physical))
        {
            file.Position = length - 1;
            file.WriteByte(152);
        }
        Assert.Equal(length, new FileInfo(physical).Length);
        var drift = Assert.Throws<InvalidDataException>(() => evidence.RequireCurrent(_fs, lease, observedSnapshot));
        Assert.Contains("pending_turn_snapshot_reader_source_changed", drift.Message);
        Assert.Contains(PendingTurnSnapshotReader.ReadCurrent(_fs, lease, [soul]).Issues,
            issue => issue.Code == "pending_turn_snapshot_reader_authority_invalid");
        File.Delete(physical);
        var absence = Assert.Throws<InvalidDataException>(() => evidence.RequireCurrent(_fs, lease, observedSnapshot));
        Assert.Contains("pending_turn_snapshot_reader_source_changed", absence.Message);
        Assert.Contains(PendingTurnSnapshotReader.ReadCurrent(_fs, lease, [soul]).Issues,
            issue => issue.Code == "pending_turn_snapshot_reader_authority_invalid");
        await owner.CompleteAsync();
    }

    [Fact]
    public async Task AutosaveAsync_LargeAcceptedTurnExcludesOnlyCurrentRollbackCopies()
    {
        const string lore = "lore/scale.bin";
        // Current T016 reserves rollback filenames in lore/game_state/output.
        // An identical marker in player-authored mods is durable, and ordinary
        // un-enrolled lore without that reserved marker remains durable too.
        const string unrelated = "lore/scale.bin.unenrolled";
        const string reserved = "lore/scale.bin.rollback.unenrolled";
        const string modLookalike = "mods/scale.bin.rollback.unenrolled";
        const string autosaves = "saves/autosaves";
        const long length = 64L * 1024 * 1024 + 1;
        var settings = new GameSettings { GmBridgeEnabled = false };
        string generation;
        await using (var lease = await _fs.AcquireCanonicalWriteLeaseAsync())
            generation = _fs.GetOrCreateSessionGeneration(lease);
        await using (var file = File.Create(_fs.ResolvePath(lore)))
        {
            file.Position = length - 1;
            file.WriteByte(147);
        }
        await _fs.WriteFileAtomicAsync(unrelated, "Не копия отката.");
        await _fs.WriteFileAtomicAsync(reserved, "Зарезервированное имя живого восстановления.");
        await _fs.WriteFileAtomicAsync(modLookalike, "Файл игрока вне служебной области.");
        var loreHash = await HashAsync(File.OpenRead(_fs.ResolvePath(lore)));
        var unrelatedHash = await HashAsync(File.OpenRead(_fs.ResolvePath(unrelated)));
        var reservedHash = await HashAsync(File.OpenRead(_fs.ResolvePath(reserved)));
        var modHash = await HashAsync(File.OpenRead(_fs.ResolvePath(modLookalike)));
        var engine = ProductionLoadGameEngine.Create(_fs, settings);
        var backup = await engine.CaptureOriginalRollbackAsync("autosave-scale");
        var backupPaths = backup.BackupFiles.Values.ToArray();
        Assert.DoesNotContain(unrelated, backupPaths);
        Assert.DoesNotContain(reserved, backupPaths);
        Assert.DoesNotContain(modLookalike, backupPaths);
        var stale = await _service.CreateAutosaveAsync(40,
            new TurnAutosaveRollbackScope("stale-generation", backupPaths));
        Assert.Equal(SaveCreationDisposition.NotCreated, stale.Disposition);
        Assert.IsType<SessionReplacedException>(stale.Failure);
        Assert.True(stale.ContinuationBlocked);
        Assert.Empty(await _service.GetAvailableSavesAsync(autosaves));
        var saveDirectory = _fs.ResolvePath(autosaves);
        if (Directory.Exists(saveDirectory)) Assert.Empty(Directory.GetFiles(saveDirectory, "*.zip"));

        var result = await _service.CreateAutosaveAsync(41,
            new TurnAutosaveRollbackScope(generation, backupPaths));
        Assert.Equal(SaveCreationDisposition.Committed, result.Disposition);
        Assert.Null(result.Failure);
        Assert.False(result.NeedsFollowUp);
        Assert.All(backupPaths, path => Assert.True(_fs.FileExists(path)));
        Assert.Equal(loreHash, await HashAsync(File.OpenRead(_fs.ResolvePath(backup.BackupFiles[lore]))));

        var listed = Assert.Single(await _service.GetAvailableSavesAsync(autosaves));
        Assert.Equal(_fs.ResolvePath(result.DestinationRelativePath!), listed.FileName);
        using (var zip = ZipFile.OpenRead(listed.FileName))
        {
            await using var stream = zip.GetEntry("save_manifest.json")!.Open();
            using var manifest = await JsonDocument.ParseAsync(stream);
            var rows = manifest.RootElement.GetProperty("entries").EnumerateArray().ToArray();
            var excluded = backupPaths.ToHashSet(StringComparer.Ordinal);
            Assert.DoesNotContain(zip.Entries, entry => excluded.Contains(entry.FullName));
            Assert.DoesNotContain(rows, row => excluded.Contains(row.GetProperty("path").GetString()!));
            Assert.DoesNotContain(zip.Entries, entry => entry.FullName == reserved);
            Assert.DoesNotContain(rows, row => row.GetProperty("path").GetString() == reserved);
            Assert.Equal(reservedHash, await HashAsync(File.OpenRead(_fs.ResolvePath(reserved))));
            foreach (var (path, hash) in new[] { (lore, loreHash), (unrelated, unrelatedHash), (modLookalike, modHash) })
            {
                var member = Assert.Single(zip.Entries, entry => entry.FullName == path);
                var row = Assert.Single(rows, entry => entry.GetProperty("path").GetString() == path);
                Assert.Equal(member.Length, row.GetProperty("length").GetInt64());
                Assert.Equal(hash, row.GetProperty("sha256").GetString(), ignoreCase: true);
                Assert.Equal(hash, await HashAsync(member.Open()));
                if (path == lore) Assert.Equal(length, member.Length);
            }
        }

        foreach (var path in backupPaths) _fs.DeleteFile(path);
        var freshFiles = new FileSystemManager(_rootPath, NullLogger<FileSystemManager>.Instance);
        var freshState = new StateManager(freshFiles, settings, NullLogger<StateManager>.Instance);
        var fresh = new SaveLoadService(freshFiles, freshState, _serviceLogger);
        var loaded = await fresh.LoadGameWithOutcomeAsync(listed.FileName);
        Assert.Equal(LoadReplacementDisposition.Committed, loaded.Disposition);
        Assert.Null(loaded.Failure);
        Assert.Equal(loreHash, await HashAsync(File.OpenRead(freshFiles.ResolvePath(lore))));
        Assert.Equal(unrelatedHash, await HashAsync(File.OpenRead(freshFiles.ResolvePath(unrelated))));
        Assert.Equal(modHash, await HashAsync(File.OpenRead(freshFiles.ResolvePath(modLookalike))));
        Assert.False(freshFiles.FileExists(reserved));
        Assert.All(backupPaths, path => Assert.False(freshFiles.FileExists(path)));

        static async Task<string> HashAsync(Stream stream)
        {
            await using (stream) return Convert.ToHexString(await SHA256.HashDataAsync(stream));
        }
    }

    [Fact]
    public Task SaveListLoad_ValidWriterInventoryAboveFormerCountAndNameLimits() =>
        SaveListLoadLargeWriterInventory(requireLargeManifest: false);

    [Fact]
    public Task SaveListLoad_WriterNaturallyProducesManifestAboveFormerByteLimit() =>
        SaveListLoadLargeWriterInventory(requireLargeManifest: true);

    private async Task SaveListLoadLargeWriterInventory(bool requireLargeManifest)
    {
        int count = requireLargeManifest ? 5000 : 8193;
        const long formerNameBytes = 2L * 1024 * 1024;
        // Fewer members but naturally longer valid nested names isolate
        // manifest byte length from the previous 8192-entry count test.
        var ownPrefix = "lore/inventory-" + new string('a', requireLargeManifest ? 190 : 112);
        var nestedPrefix = requireLargeManifest
            ? ownPrefix + "/" + new string('b', 200) + "/" + new string('c', 200) + "/" + new string('d', 200)
            : ownPrefix + "/" + new string('b', 120);
        var paths = Enumerable.Range(0, count).Select(i => $"{nestedPrefix}/entry-{i:D5}.bin").ToArray();
        Assert.True(paths.Sum(path => (long)Encoding.UTF8.GetByteCount(path)) > formerNameBytes);
        Assert.True(paths.All(path => path.Split('/').All(component => component.Length <= 255)));
        var unique = new HashSet<string>(paths, StringComparer.Ordinal);
        Assert.Equal(count, unique.Count);
        var emptyHash = Convert.ToHexString(SHA256.HashData(Array.Empty<byte>()));
        var clock = Stopwatch.StartNew();
        var allocatedBefore = GC.GetTotalAllocatedBytes(precise: true);
        Directory.CreateDirectory(_fs.ResolvePath(nestedPrefix));
        foreach (var path in paths)
        {
            // This test owns the fixture namespace. Zero-length data has an
            // exact hash and proves inventory transport without large payload
            // buffers or manufactured canonical semantic changes.
            using var file = new FileStream(_fs.ResolvePath(path), FileMode.CreateNew, FileAccess.Write, FileShare.None);
        }
        Report("fixture");
        Assert.True(await _service.SaveGameAsync("many-ordinary-members", "former inventory quotas"),
            string.Join(Environment.NewLine, _serviceLogger.Errors.Select(error => error.ToString())));
        Report("save");

        var listed = Assert.Single(await _service.GetAvailableSavesAsync("saves/manual_saves"));
        var archivePath = Path.GetFullPath(listed.FileName);
        Assert.True(File.Exists(archivePath));
        Report("list");
        using (var archive = ZipFile.OpenRead(archivePath))
        {
            if (!requireLargeManifest) Assert.True(archive.Entries.Count > 8192);
            Assert.True(archive.Entries.Sum(entry => (long)Encoding.UTF8.GetByteCount(entry.FullName)) > formerNameBytes);
            var actual = archive.Entries.Where(entry => entry.FullName.StartsWith(nestedPrefix + "/", StringComparison.Ordinal))
                .ToDictionary(entry => entry.FullName, StringComparer.Ordinal);
            Assert.Equal(count, actual.Count);
            Assert.All(paths, path => Assert.Equal(0, actual[path].Length));
            var manifestEntry = Assert.IsType<ZipArchiveEntry>(archive.GetEntry("save_manifest.json"));
            Console.WriteLine($"SAVE_ARCHIVE_REAL_MANIFEST count={count} length={manifestEntry.Length}");
            if (requireLargeManifest)
                Assert.True(manifestEntry.Length > 4L * 1024 * 1024);
            else
                Assert.True(manifestEntry.Length <= 4L * 1024 * 1024);
            using var manifestStream = manifestEntry.Open();
            using var manifest = await JsonDocument.ParseAsync(manifestStream);
            var rows = manifest.RootElement.GetProperty("entries").EnumerateArray()
                .Where(row => unique.Contains(row.GetProperty("path").GetString()!))
                .ToDictionary(row => row.GetProperty("path").GetString()!, StringComparer.Ordinal);
            Assert.Equal(count, rows.Count);
            foreach (var path in paths)
            {
                Assert.Equal(0, rows[path].GetProperty("length").GetInt64());
                Assert.Equal(emptyHash, rows[path].GetProperty("sha256").GetString(), ignoreCase: true);
            }
        }
        var archiveHash = await HashFileAsync(archivePath);
        var initialGeneration = File.ReadAllBytes(_fs.SessionGenerationPath);
        Report("archive-readback");

        // Never reuse the original data as readback. The actual normal Load
        // must restore every exact name to the verified test-owned namespace.
        Directory.Delete(_fs.ResolvePath(ownPrefix), recursive: true);
        Assert.False(Directory.Exists(_fs.ResolvePath(ownPrefix)));
        const string liveOnly = "lore/inventory-live-only.bin";
        await _fs.WriteFileAtomicAsync(liveOnly, "old live state");
        var freshFiles = new FileSystemManager(_rootPath, NullLogger<FileSystemManager>.Instance);
        var freshState = new StateManager(freshFiles, new GameSettings(), NullLogger<StateManager>.Instance);
        var fresh = new SaveLoadService(freshFiles, freshState, _serviceLogger);
        var loaded = await fresh.LoadGameWithOutcomeAsync(archivePath);
        Assert.Equal(LoadReplacementDisposition.Committed, loaded.Disposition);
        Assert.Equal(archivePath, loaded.SelectedSourcePath);
        Assert.NotNull(loaded.EstablishedGeneration);
        Assert.Null(loaded.Failure);
        Assert.False(loaded.NeedsFollowUp);
        Assert.False(loaded.ContinuationBlocked);
        Assert.False(initialGeneration.AsSpan().SequenceEqual(File.ReadAllBytes(freshFiles.SessionGenerationPath)));
        Assert.False(freshFiles.FileExists(liveOnly));
        Assert.False(File.Exists(freshFiles.ActiveLoadTransactionJournalPath));
        Report("load");

        var restored = Directory.EnumerateFiles(freshFiles.ResolvePath(ownPrefix), "*", SearchOption.AllDirectories)
            .ToDictionary(path => Path.GetRelativePath(freshFiles.GameSessionPath, path).Replace('\\', '/'), StringComparer.Ordinal);
        Assert.Equal(count, restored.Count);
        Assert.True(unique.SetEquals(restored.Keys));
        Assert.All(restored.Values, path => Assert.Equal(0, new FileInfo(path).Length));
        Assert.Equal(archiveHash, await HashFileAsync(archivePath));
        Assert.Equal(1, Directory.GetFiles(freshFiles.ResolvePath("saves/manual_saves"), "*.zip").Length);
        Report("restored-readback");

        void Report(string phase) =>
            Console.WriteLine($"SAVE_ARCHIVE_MANY_MEMBERS phase={phase} elapsedMs={clock.ElapsedMilliseconds} " +
                $"allocatedBytes={GC.GetTotalAllocatedBytes(precise: true) - allocatedBefore} " +
                $"workingSet={Environment.WorkingSet}");

        static async Task<string> HashFileAsync(string path)
        {
            await using var stream = File.OpenRead(path);
            return Convert.ToHexString(await SHA256.HashDataAsync(stream));
        }
    }

    [Fact]
    public async Task SaveGameAsync_StreamsLargeOrdinaryPayloadAndRecordsItsExactManifest()
    {
        const string relative = "lore/large-world.bin";
        const long expectedLength = (72L * 1024 * 1024) + 1;
        var path = _fs.ResolvePath(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using (var stream = File.Create(path))
        {
            stream.SetLength(expectedLength - 1);
            stream.Seek(0, SeekOrigin.End);
            stream.WriteByte(0x71);
        }
        string expectedDigest;
        using (var stream = File.OpenRead(path))
            expectedDigest = Convert.ToHexString(await SHA256.HashDataAsync(stream));

        // This category executes one isolated test. Start after source preparation
        // so a whole-member allocation in the ordinary producer fails causally.
        var before = GC.GetTotalAllocatedBytes(precise: true);
        Assert.True(await _service.SaveGameAsync("large_world", "bounded producer test"));
        var allocated = GC.GetTotalAllocatedBytes(precise: true) - before;
        Assert.True(allocated < expectedLength,
            $"Ordinary save allocated {allocated} bytes for a {expectedLength}-byte streamed payload.");

        using var archive = ZipFile.OpenRead(
            Directory.GetFiles(_fs.ResolvePath("saves/manual_saves"), "*.zip").Single());
        var entry = Assert.Single(archive.Entries, item => item.FullName == relative);
        Assert.Equal(expectedLength, entry.Length);
        await using (var source = entry.Open())
            Assert.Equal(expectedDigest, Convert.ToHexString(await SHA256.HashDataAsync(source)));
        var manifestEntry = Assert.Single(archive.Entries, item => item.FullName == "save_manifest.json");
        await using var manifestStream = manifestEntry.Open();
        using var manifest = await JsonDocument.ParseAsync(manifestStream);
        var claim = Assert.Single(manifest.RootElement.GetProperty("entries").EnumerateArray(),
            item => item.GetProperty("path").GetString() == relative);
        Assert.Equal(expectedLength, claim.GetProperty("length").GetInt64());
        Assert.Equal(expectedDigest, claim.GetProperty("sha256").GetString());
    }

    [Fact]
    public Task SaveListLoad_OrdinaryNestedBinaryAboveFormerMemberLimit() =>
        SaveListLoadOrdinaryNestedBinary(1, 64L * 1024 * 1024 + 1);

    [Fact]
    public Task SaveListLoad_OrdinaryNestedBinariesAboveFormerAggregateLimit() =>
        SaveListLoadOrdinaryNestedBinary(9, 57L * 1024 * 1024);

    [Fact]
    public Task SaveListLoad_OrdinaryNestedTextAboveFormerMemberLimit() =>
        SaveListLoadOrdinaryNestedBinary(1, 64L * 1024 * 1024 + 1, text: true);

    [Fact]
    public Task SaveListLoad_OrdinaryNestedTextsAboveFormerAggregateLimit() =>
        SaveListLoadOrdinaryNestedBinary(9, 57L * 1024 * 1024, text: true);

    private async Task SaveListLoadOrdinaryNestedBinary(int count, long memberLength, bool text = false)
    {
        var ownPrefix = text ? "lore/passive-text-load-fixture" : "lore/passive-binary-load-fixture";
        var clock = Stopwatch.StartNew();
        var allocatedBefore = GC.GetTotalAllocatedBytes(precise: true);
        var expected = new Dictionary<string, string>(StringComparer.Ordinal);
        var drive = DriveInfo.GetDrives().Where(candidate =>
                Path.GetFullPath(_rootPath).StartsWith(
                    candidate.RootDirectory.FullName.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar,
                    OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            .OrderByDescending(candidate => candidate.RootDirectory.FullName.Length).First();
        // The physical fixture is deliberately run on a disk-backed owned
        // TMPDIR. Report real space, not a virtual declared length.
        Directory.CreateDirectory(_fs.ResolvePath(ownPrefix));
        for (var i = 0; i < count; i++)
        {
            var relative = $"{ownPrefix}/group-{i:D2}/payload.{(text ? "txt" : "bin")}";
            var path = _fs.ResolvePath(relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await using (var source = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                // Actual sparse file read in full by the normal writer; the
                // distinct nonzero leading and trailing markers pin identity.
                if (text)
                {
                    // Legal real UTF-8/ASCII narrative lines, not sparse
                    // NUL bytes. Distinct member index and trailing marker.
                    var line = Encoding.UTF8.GetBytes($"Lore volume {i:D2}: the road crosses hills and river.\n");
                    var block = new byte[64 * 1024];
                    for (var j = 0; j < block.Length; j++)
                        block[j] = line[j % line.Length];
                    long remaining = memberLength - 1;
                    while (remaining > 0)
                    {
                        int write = (int)Math.Min(block.Length, remaining);
                        await source.WriteAsync(block.AsMemory(0, write));
                        remaining -= write;
                    }
                    source.WriteByte((byte)'\n');
                }
                else
                {
                    source.WriteByte((byte)(0x30 + i));
                    source.SetLength(memberLength - 1);
                    source.Position = memberLength - 1;
                    source.WriteByte((byte)(0x70 + i));
                }
            }
            Assert.Equal(memberLength, new FileInfo(path).Length);
            expected.Add(relative, await HashFileAsync(path));
        }
        Report("fixture");
        Assert.True(await _service.SaveGameAsync(text ? "real-large-text" : "real-large-binary", "former archive size ceilings"),
            string.Join(Environment.NewLine, _serviceLogger.Errors.Select(error => error.ToString())));
        var archivePath = Assert.Single(Directory.GetFiles(_fs.ResolvePath("saves/manual_saves"), "*.zip"));
        var archiveHash = await HashFileAsync(archivePath);
        Report("save");
        using (var archive = ZipFile.OpenRead(archivePath))
        {
            using var manifestStream = archive.GetEntry("save_manifest.json")!.Open();
            using var manifest = await JsonDocument.ParseAsync(manifestStream);
            foreach (var (path, hash) in expected)
            {
                var entry = Assert.Single(archive.Entries, member => member.FullName == path);
                Assert.Equal(memberLength, entry.Length);
                var row = Assert.Single(manifest.RootElement.GetProperty("entries").EnumerateArray(),
                    member => member.GetProperty("path").GetString() == path);
                Assert.Equal(memberLength, row.GetProperty("length").GetInt64());
                Assert.Equal(hash, row.GetProperty("sha256").GetString(), ignoreCase: true);
                await using var input = entry.Open();
                Assert.Equal(hash, Convert.ToHexString(await SHA256.HashDataAsync(input)));
            }
        }
        Exception? rawFailure;
        using (var rawArchive = File.OpenRead(archivePath))
            rawFailure = Record.Exception(() => SaveLoadService.ValidateTrustedArchiveBeforeMaterialization(rawArchive));
        var listed = await _service.GetAvailableSavesAsync("saves/manual_saves");
        Report("archive-readback-list");
        var initialGeneration = File.ReadAllBytes(_fs.SessionGenerationPath);
        Directory.Delete(_fs.ResolvePath(ownPrefix), recursive: true);
        Assert.False(Directory.Exists(_fs.ResolvePath(ownPrefix)));
        var liveOnly = text ? "lore/passive-text-live-only.txt" : "lore/passive-binary-live-only.bin";
        await _fs.WriteFileAtomicAsync(liveOnly, "old live state");
        var freshFiles = new FileSystemManager(_rootPath, NullLogger<FileSystemManager>.Instance);
        var freshState = new StateManager(freshFiles, new GameSettings(), NullLogger<StateManager>.Instance);
        var fresh = new SaveLoadService(freshFiles, freshState, _serviceLogger);
        var loaded = await fresh.LoadGameWithOutcomeAsync(archivePath);
        Report("load");
        Console.WriteLine($"SAVE_ARCHIVE_PHYSICAL_BYTES raw={rawFailure?.Message ?? "accepted"} " +
            $"listed={listed.Count} disposition={loaded.Disposition} failure={loaded.Failure?.Message}");

        // Causal RED still reaches the genuine listing and actual Load.
        // Their independent verification output distinguishes size refusal
        // from fixture/build/resource errors. On that refusal preserve live.
        if (loaded.Disposition == LoadReplacementDisposition.NotLoaded)
        {
            Assert.True(freshFiles.FileExists(liveOnly));
            Assert.Equal(initialGeneration, File.ReadAllBytes(freshFiles.SessionGenerationPath));
            Assert.False(Directory.Exists(freshFiles.ResolvePath(ownPrefix)));
            Assert.False(File.Exists(freshFiles.ActiveLoadTransactionJournalPath));
        }
        if (text) Assert.Equal(archiveHash, await HashFileAsync(archivePath));
        Assert.Null(rawFailure);
        Assert.Equal(archivePath, Path.GetFullPath(Assert.Single(listed).FileName));
        Assert.Equal(LoadReplacementDisposition.Committed, loaded.Disposition);
        Assert.Equal(archivePath, loaded.SelectedSourcePath);
        Assert.NotNull(loaded.EstablishedGeneration);
        Assert.Null(loaded.Failure);
        Assert.False(loaded.NeedsFollowUp);
        Assert.False(loaded.ContinuationBlocked);
        Assert.False(initialGeneration.AsSpan().SequenceEqual(File.ReadAllBytes(freshFiles.SessionGenerationPath)));
        Assert.False(freshFiles.FileExists(liveOnly));
        Assert.False(File.Exists(freshFiles.ActiveLoadTransactionJournalPath));
        var restored = Directory.EnumerateFiles(freshFiles.ResolvePath(ownPrefix), "*", SearchOption.AllDirectories)
            .ToDictionary(path => Path.GetRelativePath(freshFiles.GameSessionPath, path).Replace('\\', '/'), StringComparer.Ordinal);
        Assert.Equal(expected.Count, restored.Count);
        foreach (var (path, hash) in expected)
        {
            Assert.Equal(memberLength, new FileInfo(restored[path]).Length);
            Assert.Equal(hash, await HashFileAsync(restored[path]));
        }
        Assert.Equal(archiveHash, await HashFileAsync(archivePath));
        Report("restored-readback");

        void Report(string phase) =>
            Console.WriteLine($"SAVE_ARCHIVE_PHYSICAL_BYTES count={count} memberLength={memberLength} text={text} phase={phase} " +
                $"elapsedMs={clock.ElapsedMilliseconds} allocatedBytes={GC.GetTotalAllocatedBytes(precise: true) - allocatedBefore} " +
                $"workingSet={Environment.WorkingSet} freeBytes={drive.AvailableFreeSpace}");

        static async Task<string> HashFileAsync(string path)
        {
            await using var stream = File.OpenRead(path);
            return Convert.ToHexString(await SHA256.HashDataAsync(stream));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SaveGameAsync_TransientOrdinaryMemberSharingPreservesSaveOutcome(bool releaseOnRetry)
    {
        const string relative = "lore/temporarily-locked.bin";
        var path = _fs.ResolvePath(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var content = Encoding.UTF8.GetBytes("Точные байты после временной блокировки.");
        await File.WriteAllBytesAsync(path, content);
        var displaced = path + ".occupied-original";
        Assert.False(File.Exists(displaced));
        var identity = TrustedLocalFileScope.ProbeWithIdentity(path).Identity;
        FileStream? blocker = null;
        var opens = 0;
        var raceFs = new FileSystemManager(
            _rootPath, NullLogger<FileSystemManager>.Instance,
            PhysicalLoadTransactionOperations.Instance, new FileSystemManagerHooks
            {
                BeforeCanonicalReadOpenAsync = current =>
                {
                    if (string.Equals(current, relative, StringComparison.Ordinal))
                    {
                        if (++opens == 1)
                            blocker = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None);
                        else if (opens == 2)
                        {
                            // Current exact-sharing policy waits until the
                            // original is free; it does not exhaust a finite
                            // retry budget. The negative case displaces it
                            // instead of leaving a deliberately eternal lock.
                            blocker!.Dispose();
                            if (!releaseOnRetry)
                            {
                                File.Move(path, displaced);
                                File.WriteAllBytes(path, content);
                            }
                        }
                    }
                    return Task.CompletedTask;
                }
            });
        var save = new SaveLoadService(raceFs,
            new StateManager(raceFs, new GameSettings(), NullLogger<StateManager>.Instance),
            _serviceLogger);
        try
        {
            var saved = await save.SaveGameAsync("transient_member_share", "open retry");
            Assert.Equal(2, opens);
            Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(raceFs.RuntimeRootPath, "save-staging")));
            var saveRoot = _fs.ResolvePath("saves/manual_saves");
            var archives = Directory.Exists(saveRoot) ? Directory.GetFiles(saveRoot, "*.zip") : [];
            Assert.Equal(releaseOnRetry, saved);
            if (!releaseOnRetry)
            {
                Assert.Empty(archives);
                Assert.Equal(content, File.ReadAllBytes(path));
                Assert.Equal(content, File.ReadAllBytes(displaced));
                if (identity != null)
                {
                    Assert.Equal(identity, TrustedLocalFileScope.ProbeWithIdentity(displaced).Identity);
                    Assert.NotEqual(identity, TrustedLocalFileScope.ProbeWithIdentity(path).Identity);
                }
                return;
            }
            Assert.Equal(content, File.ReadAllBytes(path));
            Assert.False(File.Exists(displaced));
            if (identity != null) Assert.Equal(identity, TrustedLocalFileScope.ProbeWithIdentity(path).Identity);
            var zip = Assert.Single(archives);
            using var archive = ZipFile.OpenRead(zip);
            var entry = Assert.Single(archive.Entries, member => member.FullName == relative);
            await using var stream = entry.Open();
            Assert.Equal(Convert.ToHexString(SHA256.HashData(content)),
                Convert.ToHexString(await SHA256.HashDataAsync(stream)));
        }
        finally { blocker?.Dispose(); }
    }

    [Fact]
    public async Task SaveAndLoad_ConsolePreparationArtifactsRemainEphemeral()
    {
        var state = new StateManager(_fs, new GameSettings(), NullLogger<StateManager>.Instance);
        var explorer = new BookOfEternityClient.UI.ExplorerMode(state, _fs, new BookOfEternityClient.UI.LocalizationManager());
        await explorer.StagePendingLocalTurnRollbackSnapshotAsync("game_state/world/test_fixture_state.json");
        Assert.True(Directory.Exists(_fs.ResolvePath(ConsoleLocalTurnRollbackArtifacts.Root)));
        Assert.True(await _service.SaveGameAsync("console_preparation", "console preparation exclusion"));
        var savePath = Directory.GetFiles(_fs.ResolvePath("saves/manual_saves"), "*.zip").Single();
        using (var archive = ZipFile.OpenRead(savePath))
            Assert.DoesNotContain(archive.Entries, entry =>
                entry.FullName.StartsWith(ConsoleLocalTurnRollbackArtifacts.Root, StringComparison.Ordinal));
        await explorer.RestoreStagedLocalTurnRollbackSnapshotAsync();
        using (var archive = ZipFile.Open(savePath, ZipArchiveMode.Update))
        {
            var entry = archive.CreateEntry(ConsoleLocalTurnRollbackArtifacts.Root + "/unowned/marker");
            await using var stream = entry.Open();
            await stream.WriteAsync(new byte[] { 0x41 });
        }
        Assert.True(await _service.LoadGameAsync(savePath));
        Assert.False(Directory.Exists(_fs.ResolvePath(ConsoleLocalTurnRollbackArtifacts.Root)));
    }

    [Fact]
    public async Task SaveGameAsync_FailureBeforeCommitLeavesNoPartialSaveOrTemporaryFile()
    {
        var settings = new GameSettings();
        var stateManager = new StateManager(_fs, settings, NullLogger<StateManager>.Instance);
        await stateManager.RefreshGameStateAsync();
        var service = new SaveLoadService(
            _fs,
            stateManager,
            NullLogger<SaveLoadService>.Instance,
            new SaveLoadServiceHooks
            {
                BeforeSaveCommitAsync = () =>
                    throw new InvalidOperationException("simulated save commit failure")
            });

        var saved = await service.SaveGameAsync(
            "atomic_failure",
            "must not publish a partial archive");

        Assert.False(saved);
        var saveDirectory = _fs.ResolvePath("saves/manual_saves");
        Assert.Empty(Directory.GetFiles(saveDirectory, "*.zip"));
        Assert.Empty(Directory.GetFiles(saveDirectory, "*.tmp.*"));
    }

    [Fact]
    public async Task SaveGameAsync_SaveDirectoryReplacedAtCommitCannotPublishOutsideSession()
    {
        if (!OperatingSystem.IsWindows())
            return;

        var saveDirectory = _fs.ResolvePath("saves/manual_saves");
        var displacedSaveDirectory = _fs.ResolvePath("saves/manual_saves-original");
        var outsideDirectory = Path.Combine(
            Path.GetTempPath(),
            "boe-save-publish-outside-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(outsideDirectory);
        var swapped = false;
        var service = new SaveLoadService(
            _fs,
            new StateManager(
                _fs,
                new GameSettings(),
                NullLogger<StateManager>.Instance),
            NullLogger<SaveLoadService>.Instance,
            new SaveLoadServiceHooks
            {
                BeforeSaveCommitAsync = () =>
                {
                    Directory.Move(saveDirectory, displacedSaveDirectory);
                    CreateDirectoryJunction(saveDirectory, outsideDirectory);
                    swapped = true;
                    var stagedSave = Directory
                        .GetFiles(displacedSaveDirectory, "*.tmp.*")
                        .SingleOrDefault();
                    if (stagedSave != null)
                    {
                        File.Copy(
                            stagedSave,
                            Path.Combine(outsideDirectory, Path.GetFileName(stagedSave)));
                    }
                    return Task.CompletedTask;
                }
            });

        try
        {
            Assert.False(await service.SaveGameAsync(
                "save_destination_race",
                "save destination race regression"));
            Assert.True(swapped);
            Assert.Empty(Directory.GetFiles(outsideDirectory, "*.zip"));
        }
        finally
        {
            if (Directory.Exists(saveDirectory) && FileSystemManager.IsReparsePoint(saveDirectory))
                Directory.Delete(saveDirectory, recursive: false);
            if (Directory.Exists(displacedSaveDirectory))
                Directory.Move(displacedSaveDirectory, saveDirectory);
            if (Directory.Exists(outsideDirectory))
                Directory.Delete(outsideDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task SaveGameAsync_RuntimeStagingParentSwapCannotCreateExternalArchive()
    {
        if (!OperatingSystem.IsWindows())
            return;

        var outsideDirectory = Path.Combine(
            Path.GetTempPath(),
            "boe-save-staging-outside-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(outsideDirectory);
        var outsideArchive = Path.Combine(outsideDirectory, "save.zip");
        var outsideSentinel = new byte[] { 0x31, 0x42, 0x53, 0x64 };
        await File.WriteAllBytesAsync(outsideArchive, outsideSentinel);

        var stagingRoot = string.Empty;
        var displacedStagingRoot = string.Empty;
        var swapAttempted = false;
        var swapBlocked = false;
        var swapped = false;
        var raceFs = new FileSystemManager(
            _rootPath,
            NullLogger<FileSystemManager>.Instance,
            PhysicalLoadTransactionOperations.Instance,
            new FileSystemManagerHooks
            {
                BeforeRuntimeFileCreateAsync = path =>
                {
                    if (swapAttempted ||
                        !path.EndsWith(
                            $"{Path.DirectorySeparatorChar}save.zip",
                            StringComparison.OrdinalIgnoreCase))
                    {
                        return Task.CompletedTask;
                    }

                    swapAttempted = true;
                    stagingRoot = Path.GetDirectoryName(path)!;
                    displacedStagingRoot = stagingRoot + "-displaced";
                    try
                    {
                        Directory.Move(stagingRoot, displacedStagingRoot);
                        CreateDirectoryJunction(stagingRoot, outsideDirectory);
                        swapped = true;
                    }
                    catch (Exception ex) when (
                        ex is IOException or UnauthorizedAccessException)
                    {
                        swapBlocked = true;
                    }

                    return Task.CompletedTask;
                }
            });
        var service = new SaveLoadService(
            raceFs,
            new StateManager(
                raceFs,
                new GameSettings(),
                NullLogger<StateManager>.Instance),
            NullLogger<SaveLoadService>.Instance);

        try
        {
            Assert.True(await service.SaveGameAsync(
                "runtime_staging_authority",
                "runtime staging authority regression"));
            Assert.True(swapAttempted);
            Assert.True(swapBlocked);
            Assert.False(swapped);
            Assert.Equal(
                outsideSentinel,
                await File.ReadAllBytesAsync(outsideArchive));
        }
        finally
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(stagingRoot) &&
                    Directory.Exists(stagingRoot) &&
                    FileSystemManager.IsReparsePoint(stagingRoot))
                {
                    Directory.Delete(stagingRoot, recursive: false);
                }

                if (!string.IsNullOrWhiteSpace(displacedStagingRoot) &&
                    Directory.Exists(displacedStagingRoot) &&
                    !Directory.Exists(stagingRoot))
                {
                    Directory.Move(displacedStagingRoot, stagingRoot);
                }
            }
            catch
            {
                // Best effort cleanup for the intentionally raced staging tree.
            }

            if (Directory.Exists(outsideDirectory))
                Directory.Delete(outsideDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task AutosaveAsync_DirectoryReplacedAfterEnumerationCannotDeleteOutsideFile()
    {
        if (!OperatingSystem.IsWindows())
            return;

        const string oldAutosaveRelativePath = "saves/autosaves/old.zip";
        await _fs.WriteFileAtomicBytesAsync(oldAutosaveRelativePath, [1, 2, 3]);
        var oldAutosavePath = _fs.ResolvePath(oldAutosaveRelativePath);
        File.SetCreationTimeUtc(oldAutosavePath, DateTime.UtcNow.AddDays(-2));

        var autosaveDirectory = _fs.ResolvePath("saves/autosaves");
        var displacedAutosaveDirectory = _fs.ResolvePath("saves/autosaves-original");
        var outsideDirectory = Path.Combine(
            Path.GetTempPath(),
            "boe-autosave-delete-outside-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(outsideDirectory);
        var outsideOldAutosave = Path.Combine(outsideDirectory, "old.zip");
        await File.WriteAllBytesAsync(outsideOldAutosave, [9, 8, 7]);
        var swapped = false;
        var service = new SaveLoadService(
            _fs,
            new StateManager(
                _fs,
                new GameSettings { MaxAutosaves = 1 },
                NullLogger<StateManager>.Instance),
            NullLogger<SaveLoadService>.Instance,
            new SaveLoadServiceHooks
            {
                BeforeAutosaveDeletionAsync = () =>
                {
                    Directory.Move(autosaveDirectory, displacedAutosaveDirectory);
                    CreateDirectoryJunction(autosaveDirectory, outsideDirectory);
                    swapped = true;
                    return Task.CompletedTask;
                }
            });

        try
        {
            Assert.True(await service.AutosaveAsync(12));
            Assert.True(swapped);
            Assert.True(File.Exists(outsideOldAutosave));
            Assert.Equal(new byte[] { 9, 8, 7 }, await File.ReadAllBytesAsync(outsideOldAutosave));
        }
        finally
        {
            if (Directory.Exists(autosaveDirectory) &&
                FileSystemManager.IsReparsePoint(autosaveDirectory))
            {
                Directory.Delete(autosaveDirectory, recursive: false);
            }
            if (Directory.Exists(displacedAutosaveDirectory))
                Directory.Move(displacedAutosaveDirectory, autosaveDirectory);
            if (Directory.Exists(outsideDirectory))
                Directory.Delete(outsideDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task SaveAndLoad_TreatsProgressionReportAsEphemeralControlFile()
    {
        await _fs.WriteFileAtomicAsync("game_state/meta/soul_state.json", """
        {
          "soulName": "Тестовая Душа",
          "currentRealm": "Chaos Sea",
          "currentIncarnation": 3
        }
        """);
        await _fs.WriteFileAtomicAsync(ProgressionScheduleService.ReportPath, """
        {
          "progressionProcessingReport": {
            "chaosSeaCyclesProcessed": 1,
            "guardianProjectCyclesProcessed": 1,
            "newLastChaosSeaSimulationOrdinal": 4,
            "newLastGuardianProjectCycleOrdinal": 4
          }
        }
        """);

        Assert.True(await _service.SaveGameAsync("ephemeral_progression_report", "save/load ephemeral regression"));

        var savePath = Directory.GetFiles(_fs.ResolvePath("saves/manual_saves"), "*.zip").Single();
        using (var archive = ZipFile.OpenRead(savePath))
            Assert.Null(archive.GetEntry(ProgressionScheduleService.ReportPath));

        Assert.True(await _service.LoadGameAsync(savePath));
        Assert.False(_fs.FileExists(ProgressionScheduleService.ReportPath));
    }

    [Fact]
    public async Task SaveAndLoad_PreservesUnifiedResourceRootsAndExcludesTransientCommand()
    {
        var definitions = await _fs.ReadFileAsync(
            ResourceMaterializationContract.DefinitionsPath);
        var state = await _fs.ReadFileAsync(
            ResourceMaterializationContract.StatePath);
        var history = await _fs.ReadFileAsync(
            ResourceMaterializationContract.HistoryPath);
        await _fs.WriteFileAtomicAsync(
            ResourceMaterializationContract.CommandPath,
            """{ "resourceChanges": [] }""");

        Assert.True(await _service.SaveGameAsync(
            "unified_resources",
            "resource authority round-trip"));

        var savePath = Directory
            .GetFiles(_fs.ResolvePath("saves/manual_saves"), "*.zip")
            .Single();
        using (var archive = ZipFile.OpenRead(savePath))
        {
            Assert.NotNull(archive.GetEntry(
                ResourceMaterializationContract.DefinitionsPath));
            Assert.NotNull(archive.GetEntry(
                ResourceMaterializationContract.StatePath));
            Assert.NotNull(archive.GetEntry(
                ResourceMaterializationContract.HistoryPath));
            Assert.Null(archive.GetEntry(
                ResourceMaterializationContract.CommandPath));
        }

        await _fs.WriteFileAtomicAsync(
            ResourceMaterializationContract.StatePath,
            """{ "invalid": true }""");

        Assert.True(await _service.LoadGameAsync(savePath));
        Assert.Equal(definitions, await _fs.ReadFileAsync(
            ResourceMaterializationContract.DefinitionsPath));
        Assert.Equal(state, await _fs.ReadFileAsync(
            ResourceMaterializationContract.StatePath));
        Assert.Equal(history, await _fs.ReadFileAsync(
            ResourceMaterializationContract.HistoryPath));
        Assert.False(_fs.FileExists(ResourceMaterializationContract.CommandPath));
    }

    [Fact]
    public async Task SaveGameAsync_SelfConsistentUnknownResourceOwnerIsRejected()
    {
        var roots = CreateUnknownOwnerResourceRoots();
        await _fs.WriteFileAtomicAsync(
            ResourceMaterializationContract.DefinitionsPath,
            roots.Definitions);
        await _fs.WriteFileAtomicAsync(
            ResourceMaterializationContract.StatePath,
            roots.State);
        await _fs.WriteFileAtomicAsync(
            ResourceMaterializationContract.HistoryPath,
            roots.History);

        Assert.False(await _service.SaveGameAsync(
            "forged_resource_owner",
            "must not archive an unknown resource owner"));
        Assert.Empty(Directory.GetFiles(
            _fs.ResolvePath("saves/manual_saves"),
            "*.zip"));
    }

    [Fact]
    public async Task SaveGameAsync_InvalidUtf8CanonicalResourceInputFailsClosed()
    {
        await File.WriteAllBytesAsync(
            _fs.ResolvePath(InventoryEquipmentService.ItemsPath),
            Encoding.ASCII.GetBytes("{\"items\":[],\"note\":\"")
                .Concat(new byte[] { 0xC3, 0x28 })
                .Concat(Encoding.ASCII.GetBytes("\"}"))
                .ToArray());

        Assert.False(await _service.SaveGameAsync(
            "invalid_utf8_resource",
            "must reject replacement decoding"));
        Assert.Empty(Directory.GetFiles(
            _fs.ResolvePath("saves/manual_saves"),
            "*.zip"));
    }

    [Fact]
    public async Task LoadGameAsync_SelfConsistentUnknownResourceOwnerIsRejected()
    {
        var roots = CreateUnknownOwnerResourceRoots();
        var archivePath = Path.Combine(_rootPath, "forged-resource-owner.zip");
        using (var archive = ZipFile.Open(archivePath, ZipArchiveMode.Create))
        {
            await WriteArchiveEntryAsync(
                archive,
                "game_state/meta/soul_state.json",
                """{ "soulName": "Поддельный владелец", "currentRealm": "Mortal World" }""");
            await WriteArchiveEntryAsync(
                archive,
                ResourceMaterializationContract.DefinitionsPath,
                roots.Definitions);
            await WriteArchiveEntryAsync(
                archive,
                ResourceMaterializationContract.StatePath,
                roots.State);
            await WriteArchiveEntryAsync(
                archive,
                ResourceMaterializationContract.HistoryPath,
                roots.History);
        }
        var liveState = await _fs.ReadFileAsync(
            ResourceMaterializationContract.StatePath);

        Assert.False(await _service.LoadGameAsync(archivePath));
        Assert.Equal(liveState, await _fs.ReadFileAsync(
            ResourceMaterializationContract.StatePath));
    }

    [Fact]
    public async Task SaveAndLoad_TreatsLatestWorkerRepairTaskAsEphemeralControlFile()
    {
        const string path = "game_state/control/gm_worker_latest_validation_repair_task.json";
        await _fs.WriteFileAtomicAsync("game_state/meta/soul_state.json", "{\"currentRealm\":\"Chaos Sea\"}");
        await _fs.WriteFileAtomicAsync(path, "{\"taskId\":\"stale_worker_task\"}");

        Assert.True(await _service.SaveGameAsync("ephemeral_worker_task", "worker task save/load regression"));

        var savePath = Directory.GetFiles(_fs.ResolvePath("saves/manual_saves"), "*.zip").Single();
        using (var archive = ZipFile.OpenRead(savePath))
            Assert.Null(archive.GetEntry(path));

        Assert.True(await _service.LoadGameAsync(savePath));
        Assert.False(_fs.FileExists(path));
    }

    [Fact]
    public async Task SaveAndLoad_TreatsLocalUiSessionLockAsEphemeralControlFile()
    {
        await _fs.WriteFileAtomicAsync(
            "game_state/meta/soul_state.json",
            "{\"currentRealm\":\"Chaos Sea\"}");
        await _fs.WriteFileAtomicAsync(
            LocalUiSessionLockService.LockPath,
            """
            {
              "schemaVersion": 1,
              "ownerId": "stale-browser-owner",
              "ownerKind": "browser",
              "ownerLabel": "Stale browser",
              "acquiredAtUtc": "2026-07-29T00:00:00.0000000Z",
              "heartbeatAtUtc": "2026-07-29T00:00:00.0000000Z",
              "leaseSeconds": 120,
              "lastOperation": "stale form"
            }
            """);

        Assert.True(await _service.SaveGameAsync(
            "ephemeral_local_ui_lock",
            "local UI lock save/load regression"));

        var savePath = Directory
            .GetFiles(_fs.ResolvePath("saves/manual_saves"), "*.zip")
            .Single();
        using (var archive = ZipFile.OpenRead(savePath))
            Assert.Null(archive.GetEntry(LocalUiSessionLockService.LockPath));

        using (var archive = ZipFile.Open(savePath, ZipArchiveMode.Update))
        {
            var entry = archive.CreateEntry(LocalUiSessionLockService.LockPath);
            await using var stream = entry.Open();
            await stream.WriteAsync(
                System.Text.Encoding.UTF8.GetBytes(
                    """{ "ownerId": "crafted-restored-owner" }"""));
        }

        Assert.True(await _service.LoadGameAsync(savePath));
        Assert.False(_fs.FileExists(LocalUiSessionLockService.LockPath));
    }

    [Fact]
    public async Task SaveGameAsync_ExcludesLocalUiLockNamespaceDescendants()
    {
        const string craftedDescendant =
            "game_state/control/local_ui_session_lock.json/nested/lock.json";
        await _fs.WriteFileAtomicAsync(
            "game_state/meta/soul_state.json",
            "{\"currentRealm\":\"Chaos Sea\"}");
        Directory.CreateDirectory(
            Path.GetDirectoryName(_fs.ResolvePath(craftedDescendant))!);
        await File.WriteAllTextAsync(
            _fs.ResolvePath(craftedDescendant),
            "{\"crafted\":true}");

        Assert.True(await _service.SaveGameAsync(
            "ephemeral_local_ui_lock_descendant",
            "local UI lock namespace save regression"));

        var savePath = Directory
            .GetFiles(_fs.ResolvePath("saves/manual_saves"), "*.zip")
            .Single();
        using var archive = ZipFile.OpenRead(savePath);
        Assert.Null(archive.GetEntry(craftedDescendant));
    }

    [Fact]
    public async Task LoadGameAsync_StripsCraftedLocalUiLockNamespaceDescendants()
    {
        await _fs.WriteFileAtomicAsync(
            "game_state/meta/soul_state.json",
            "{\"currentRealm\":\"Chaos Sea\"}");
        Assert.True(await _service.SaveGameAsync(
            "crafted_local_ui_lock_descendant",
            "local UI lock namespace load regression"));
        var savePath = Directory
            .GetFiles(_fs.ResolvePath("saves/manual_saves"), "*.zip")
            .Single();
        const string craftedDescendant =
            "game_state/control/local_ui_session_lock.json/nested/lock.json";
        using (var archive = ZipFile.Open(savePath, ZipArchiveMode.Update))
        {
            var entry = archive.CreateEntry(craftedDescendant);
            await using var stream = entry.Open();
            await stream.WriteAsync(
                System.Text.Encoding.UTF8.GetBytes("{\"crafted\":true}"));
        }

        Assert.True(await _service.LoadGameAsync(savePath));

        var lockNode = _fs.ResolvePath(LocalUiSessionLockService.LockPath);
        Assert.False(File.Exists(lockNode));
        Assert.False(Directory.Exists(lockNode));
    }

    [Fact]
    public async Task SaveGameAsync_RetainedBrowserRollbackEvidenceBlocksOrdinaryAdmission()
    {
        var stalePath =
            $"{ExplorerLocalTurnRollbackArtifacts.Root}/browser_write/stale_evidence/marker.json";
        await _fs.WriteFileAtomicAsync("game_state/meta/soul_state.json", "{\"currentRealm\":\"Chaos Sea\"}");
        // Retained legacy evidence predates ordinary admission; seeding it is not a new legacy publication.
        var staleFullPath = _fs.ResolvePath(stalePath);
        Directory.CreateDirectory(Path.GetDirectoryName(staleFullPath)!);
        await File.WriteAllTextAsync(staleFullPath, "{\"stale\":true}", System.Text.Encoding.UTF8);

        var evidence = File.ReadAllBytes(_fs.ResolvePath(stalePath));
        var before = CaptureSessionSnapshot(_fs.GameSessionPath);
        var failure = await Assert.ThrowsAsync<CoordinatedStatePublicationUncertainException>(() => _service.SaveGameAsync(
            "ephemeral_browser_rollback",
            "browser rollback save regression"));
        var admissionFailure = Assert.IsType<InvalidDataException>(failure.GetBaseException());
        Assert.Equal("Unresolved legacy storage evidence requires its original supported recovery handler: " +
            _fs.ResolvePath(ExplorerLocalTurnRollbackArtifacts.Root), admissionFailure.Message);
        Assert.Equal(evidence, File.ReadAllBytes(_fs.ResolvePath(stalePath)));
        Assert.Equal(before, CaptureSessionSnapshot(_fs.GameSessionPath));
        Assert.Empty(Directory.GetFiles(_fs.ResolvePath("saves/manual_saves"), "*.zip"));
    }

    [Fact]
    public async Task LoadGameAsync_StripsBrowserRollbackTransactionsFromLegacyArchive()
    {
        var stalePath =
            $"{ExplorerLocalTurnRollbackArtifacts.Root}/browser_write/legacy_evidence/marker.json";
        await _fs.WriteFileAtomicAsync("game_state/meta/soul_state.json", "{\"currentRealm\":\"Chaos Sea\"}");
        Assert.True(await _service.SaveGameAsync(
            "legacy_browser_rollback",
            "legacy browser rollback load regression"));

        var savePath = Directory.GetFiles(_fs.ResolvePath("saves/manual_saves"), "*.zip").Single();
        using (var archive = ZipFile.Open(savePath, ZipArchiveMode.Update))
        {
            var entry = archive.CreateEntry(stalePath);
            await using var stream = entry.Open();
            await stream.WriteAsync(System.Text.Encoding.UTF8.GetBytes("{\"stale\":true}"));
        }

        Assert.True(await _service.LoadGameAsync(savePath));
        Assert.False(Directory.Exists(_fs.ResolvePath(ExplorerLocalTurnRollbackArtifacts.Root)));
    }

    [Fact]
    public async Task LoadGameAsync_StripsExactBrowserRollbackRootFileFromCraftedArchive()
    {
        await _fs.WriteFileAtomicAsync(
            "game_state/meta/soul_state.json",
            "{\"currentRealm\":\"Chaos Sea\"}");
        Assert.True(await _service.SaveGameAsync(
            "exact_browser_rollback_file",
            "exact browser rollback root load regression"));

        var savePath = Directory
            .GetFiles(_fs.ResolvePath("saves/manual_saves"), "*.zip")
            .Single();
        using (var archive = ZipFile.Open(savePath, ZipArchiveMode.Update))
        {
            var entry = archive.CreateEntry(
                ExplorerLocalTurnRollbackArtifacts.Root);
            await using var stream = entry.Open();
            await stream.WriteAsync(
                System.Text.Encoding.UTF8.GetBytes("{\"stale\":true}"));
        }

        Assert.True(await _service.LoadGameAsync(savePath));
        var rollbackRoot = _fs.ResolvePath(
            ExplorerLocalTurnRollbackArtifacts.Root);
        Assert.False(File.Exists(rollbackRoot));
        Assert.False(Directory.Exists(rollbackRoot));
    }

    [Fact]
    public async Task GetAvailableSavesAsync_RetriesWhenSaveMetadataIsTemporarilyLocked()
    {
        await _fs.WriteFileAtomicAsync("game_state/meta/soul_state.json", """
        {
          "soulName": "Тестовая Душа",
          "currentRealm": "Mortal World",
          "currentIncarnation": 1
        }
        """);
        Assert.True(await _service.SaveGameAsync("temporarily_locked_metadata", "save list transient lock regression"));

        var savePath = Directory.GetFiles(_fs.ResolvePath("saves/manual_saves"), "*.zip").Single();
        await using var lockStream = new FileStream(savePath, FileMode.Open, FileAccess.Read, FileShare.None);
        var readTask = _service.GetAvailableSavesAsync("saves/manual_saves");

        await Task.Delay(75);
        await lockStream.DisposeAsync();
        var saves = await readTask;

        var save = Assert.Single(saves);
        Assert.Equal(savePath, save.FileName);
        Assert.Equal("temporarily_locked_metadata", save.Metadata?.SaveName);
    }

    [Theory]
    [InlineData(2L * 1024 * 1024, false)]
    [InlineData(64L * 1024 * 1024 + 1, false)]
    [InlineData(512L * 1024 * 1024 + 1, false)]
    [InlineData(64L * 1024 * 1024, true)]
    [InlineData(64L * 1024 * 1024 + 1, true)]
    public async Task GetAvailableSavesAsync_ListsNormalSaveWithHighlyCompressibleMember(long expandedLength, bool story)
    {
        var relative = story ? StoryService.GetStoryPath("Mortal World", 1) : "lore/compressible-history-fixture.bin";
        const string saveName = "compressible_campaign";
        const string description = "ordinary save list regression";
        var payloadPath = _fs.ResolvePath(relative);
        using (var payload = File.Create(payloadPath))
        {
            if (story)
            {
                const string prefix = "{\"turn\":42,\"narrative\":\"";
                const string suffix = "\"}\n";
                var row = Encoding.UTF8.GetBytes(prefix + new string('я', 1024) + suffix);
                while (expandedLength - payload.Length >= 2 * row.Length)
                    await payload.WriteAsync(row);
                var last = prefix + new string('x', (int)(expandedLength - payload.Length) -
                    prefix.Length - suffix.Length) + suffix;
                await payload.WriteAsync(Encoding.UTF8.GetBytes(last));
            }
            else
                payload.SetLength(expandedLength);
        }
        byte[] expectedHash;
        await using (var payload = File.OpenRead(payloadPath))
            expectedHash = await SHA256.HashDataAsync(payload);

        Assert.True(await _service.SaveGameAsync(saveName, description));
        var path = Assert.Single(Directory.GetFiles(_fs.ResolvePath("saves/manual_saves"), "*.zip"));
        using (var archive = ZipFile.OpenRead(path))
        {
            var member = Assert.Single(archive.Entries, entry => entry.FullName == relative);
            Assert.Equal(expandedLength, member.Length);
            // Isolate crossing the old aggregate threshold to the opaque payload.
            Assert.Equal(expandedLength > 512L * 1024 * 1024,
                archive.Entries.Sum(entry => entry.Length) > 512L * 1024 * 1024);
            Assert.DoesNotContain(archive.Entries, entry =>
                entry.FullName != relative && entry.Length >= 2L * 1024 * 1024);
            Assert.True(member.CompressedLength * 200 < member.Length);
        }

        var listed = Assert.Single(await _service.GetAvailableSavesAsync());
        Assert.Equal(path, listed.FileName);
        Assert.Equal(new FileInfo(path).Length, listed.FileSize);
        Assert.Equal(saveName, listed.Metadata?.SaveName);
        Assert.Equal(description, listed.Metadata?.Description);

        await File.WriteAllTextAsync(payloadPath, "post-save active state");
        var freshFiles = new FileSystemManager(_rootPath, NullLogger<FileSystemManager>.Instance);
        var freshState = new StateManager(freshFiles, new GameSettings(), NullLogger<StateManager>.Instance);
        var freshService = new SaveLoadService(freshFiles, freshState, _serviceLogger);
        var outcome = await freshService.LoadGameWithOutcomeAsync(listed.FileName);
        Assert.Equal(LoadReplacementDisposition.Committed, outcome.Disposition);
        Assert.Null(outcome.Failure);
        Assert.False(outcome.NeedsFollowUp);
        Assert.False(outcome.ContinuationBlocked);
        await using (var restored = File.OpenRead(payloadPath))
        {
            Assert.Equal(expandedLength, restored.Length);
            Assert.Equal(expectedHash, await SHA256.HashDataAsync(restored));
        }
        if (story)
        {
            await freshState.RefreshGameStateAsync();
            Assert.Equal(42, freshState.CurrentState.TurnNumber);
        }
    }

    [Theory]
    [InlineData(false, 64L * 1024 * 1024 - 1)]
    [InlineData(false, 64L * 1024 * 1024 + 1)]
    [InlineData(true, 64L * 1024 * 1024 + 1)]
    public async Task SaveAndLoad_ValidMortalHistoryCrossesOrdinaryMemberBoundary(bool story, long targetBytes)
    {
        var relative = story ? StoryService.GetStoryPath("Mortal World", 1) : MortalLivingWorldSource.HistoryPath;
        var payloadPath = _fs.ResolvePath(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(payloadPath)!);
        var expectedRecords = 0;
        await using (var payload = new FileStream(payloadPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536))
        {
            if (story)
            {
                const string prefix = "{\"turn\":42,\"narrative\":\"";
                const string suffix = "\"}\n";
                var row = Encoding.UTF8.GetBytes(prefix + new string('я', 1024) + suffix);
                while (targetBytes - payload.Length >= 2 * row.Length)
                    await payload.WriteAsync(row);
                var last = prefix + new string('x', checked((int)(targetBytes - payload.Length)) -
                    prefix.Length - suffix.Length) + suffix;
                await payload.WriteAsync(Encoding.UTF8.GetBytes(last));
            }
            else
            {
                await payload.WriteAsync("{\"schemaVersion\":2,\"entries\":["u8.ToArray());
                var options = new JsonSerializerOptions
                {
                    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                };
                var reason = string.Concat(Enumerable.Repeat("Лес, дороги, караваны: значимых изменений нет. ", 10)).Trim();
                while (true)
                {
                    var ordinal = expectedRecords;
                    var requestId = $"prior-{ordinal:D8}";
                    var context = new MortalLivingWorldAssessmentContext("prior-session", requestId, ordinal + 1,
                        ordinal * 240L, (ordinal + 1L) * 240, ordinal * 240L, ordinal * 240L, 240, 1440);
                    var report = JsonSerializer.SerializeToNode(new
                    {
                        schemaVersion = 1, sessionId = context.SessionId, requestId, turn = context.Turn,
                        fromMinute = context.OriginalMinute, toMinute = context.ResultMinute, resolution = "noSignificantChange",
                        audit = new[] { "npcs", "factions", "locations", "projects", "world" }.Select(scope => new { scope, reason }),
                        events = Array.Empty<object>()
                    })!.AsObject();
                    var receipt = MortalLivingWorldReceipt.Build($"prior-snapshot-{ordinal:D8}", context, report, null).Receipt;
                    var bytes = Encoding.UTF8.GetBytes(receipt.ToJsonString(options));
                    var separatorBytes = expectedRecords == 0 ? 0 : 1;
                    if (payload.Length + separatorBytes + bytes.Length + 2 > targetBytes) break;
                    if (separatorBytes != 0) await payload.WriteAsync(","u8.ToArray());
                    await payload.WriteAsync(bytes);
                    expectedRecords++;
                }
                Assert.True(expectedRecords > 1_000);
                // Exact one-byte boundary, with legal lexical whitespace and
                // no invented receipt or authority; all written receipts use
                // the actual current deterministic declaration builder.
                var pad = new byte[65536]; Array.Fill(pad, (byte)' ');
                while (targetBytes - payload.Length > 2)
                    await payload.WriteAsync(pad.AsMemory(0, (int)Math.Min(pad.Length, targetBytes - payload.Length - 2)));
                await payload.WriteAsync("]}"u8.ToArray());
            }
            Assert.Equal(targetBytes, payload.Length);
        }
        byte[] expectedHash;
        await using (var source = File.OpenRead(payloadPath))
            expectedHash = await SHA256.HashDataAsync(source);
        Assert.True(await _service.SaveGameAsync("history_boundary", "real ordinary producer"));
        var save = Assert.Single(Directory.GetFiles(_fs.ResolvePath("saves/manual_saves"), "*.zip"));
        byte[] saveHash;
        await using (var source = File.OpenRead(save)) saveHash = await SHA256.HashDataAsync(source);
        using (var archive = ZipFile.OpenRead(save))
        {
            var member = Assert.Single(archive.Entries, entry => entry.FullName == relative);
            Assert.Equal(targetBytes, member.Length);
            await using (var entry = member.Open())
                Assert.Equal(expectedHash, await SHA256.HashDataAsync(entry));
            await using var manifestStream = archive.GetEntry("save_manifest.json")!.Open();
            using var manifest = await JsonDocument.ParseAsync(manifestStream);
            var claim = Assert.Single(manifest.RootElement.GetProperty("entries").EnumerateArray(),
                item => item.GetProperty("path").GetString() == relative);
            Assert.Equal(targetBytes, claim.GetProperty("length").GetInt64());
            Assert.Equal(Convert.ToHexString(expectedHash), claim.GetProperty("sha256").GetString());
        }
        var listed = await _service.GetAvailableSavesAsync();
        await File.WriteAllTextAsync(payloadPath, "post-save active state");
        var generation = File.ReadAllBytes(_fs.SessionGenerationPath);
        var before = CaptureSessionSnapshot(_fs.GameSessionPath);
        var freshFiles = new FileSystemManager(_rootPath, NullLogger<FileSystemManager>.Instance);
        var freshState = new StateManager(freshFiles, new GameSettings(), NullLogger<StateManager>.Instance);
        var freshService = new SaveLoadService(freshFiles, freshState, _serviceLogger);
        var outcome = await freshService.LoadGameWithOutcomeAsync(save);
        if (outcome.Disposition != LoadReplacementDisposition.Committed)
        {
            Assert.Equal(before, CaptureSessionSnapshot(_fs.GameSessionPath));
            Assert.Equal(generation, File.ReadAllBytes(_fs.SessionGenerationPath));
        }
        await using (var original = File.OpenRead(save)) Assert.Equal(saveHash, await SHA256.HashDataAsync(original));
        Assert.True(listed.Count == 1 && listed[0].FileName == save &&
            outcome.Disposition == LoadReplacementDisposition.Committed,
            $"Actual ordinary archive was listed {listed.Count} times; Load outcome {outcome.Disposition}; " +
            $"history={!story}, length={targetBytes}, records={expectedRecords}. Errors: " +
            string.Join(Environment.NewLine, _serviceLogger.Errors.Select(error => error.ToString())));
        Assert.Null(outcome.Failure);
        Assert.False(outcome.NeedsFollowUp);
        Assert.False(outcome.ContinuationBlocked);
        await using (var restored = File.OpenRead(payloadPath))
        {
            Assert.Equal(targetBytes, restored.Length);
            Assert.Equal(expectedHash, await SHA256.HashDataAsync(restored));
        }
        if (story)
        {
            await freshState.RefreshGameStateAsync();
            Assert.Equal(42, freshState.CurrentState.TurnNumber);
        }
    }

    [Theory]
    [InlineData(false, 43)]
    [InlineData(true, 42)]
    public async Task RefreshGameStateAsync_StoryTurnPreservesMixedLineEndingsAndFinalRecord(
        bool trailingRealmMarker, int expectedTurn)
    {
        var path = _fs.ResolvePath("stories/mortal_life_streaming.jsonl");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        const string prefix = "{\"turn\":40,\"content\":\"Лес\"}\n{\"Turn\":999}\r\n" +
            "{\"turnNumber\":42,\"content\":\"Путь\"}\n";
        var last = trailingRealmMarker
            ? """{"turn":-1,"content":"Переход"}"""
            : """{"turn":43,"content":"Город"}""";
        await File.WriteAllTextAsync(path, prefix + last, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        // Preserve existing per-file failure semantics even if a valid prefix has a larger turn.
        await File.WriteAllTextAsync(_fs.ResolvePath("stories/malformed_streaming.jsonl"),
            "{\"turn\":1000}\n{\"turn\":", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        var state = new StateManager(_fs, new GameSettings(), NullLogger<StateManager>.Instance);
        await state.RefreshGameStateAsync();

        Assert.Equal(expectedTurn, state.CurrentState.TurnNumber);
    }

    [Fact]
    public async Task GetAvailableSavesAsync_ListsValidMetadataAboveFormerByteBudget()
    {
        var savePath = Path.Combine(
            _fs.ResolvePath("saves/manual_saves"),
            "oversized-metadata.zip");
        using (var archive = ZipFile.Open(
                   savePath,
                   ZipArchiveMode.Create))
        {
            await WritePaddedSaveMetadataAsync(
                archive,
                SaveLoadService
                    .TrustedArchiveBudget
                    .MaxEntryExpandedBytes + 1);
        }

        var listed = Assert.Single(await _service.GetAvailableSavesAsync("saves/manual_saves"));
        Assert.Equal("valid-but-oversized", listed.Metadata!.SaveName);
        Assert.Equal(savePath, Path.GetFullPath(listed.FileName));
    }

    [Fact]
    public async Task SaveGameAsync_WaitsForCanonicalWriteLeaseBeforeReadingSessionSnapshot()
    {
        await _fs.WriteFileAtomicAsync("game_state/world/weather.json", "{\"state\":\"stable\"}");
        Task<bool> saveTask;

        var writeLease = await _fs.AcquireCanonicalWriteLeaseAsync();
        try
        {
            saveTask = _service.SaveGameAsync("leased_save", "canonical save snapshot regression");
            await Task.Delay(200);
            Assert.False(saveTask.IsCompleted);
        }
        finally
        {
            await writeLease.DisposeAsync();
        }

        Assert.True(await saveTask);
    }

    [Fact]
    public async Task SaveGameAsync_DoesNotArchiveDirectoryJunctionTarget()
    {
        if (!OperatingSystem.IsWindows())
            return;

        var outsideRoot = Path.Combine(
            Path.GetTempPath(),
            "boe-save-load-outside-" + Guid.NewGuid().ToString("N"));
        var outsideFile = Path.Combine(outsideRoot, "external-secret.txt");
        var junctionPath = _fs.ResolvePath("game_state/world/external-link");
        Directory.CreateDirectory(outsideRoot);
        await File.WriteAllTextAsync(outsideFile, "must-not-enter-save");
        try
        {
            CreateDirectoryJunction(junctionPath, outsideRoot);

            Assert.True(await _service.SaveGameAsync("no_reparse_traversal", "junction regression"));

            var savePath = Directory.GetFiles(_fs.ResolvePath("saves/manual_saves"), "*.zip").Single();
            using var archive = ZipFile.OpenRead(savePath);
            Assert.DoesNotContain(
                archive.Entries,
                entry => entry.FullName.Contains("external-secret", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            if (Directory.Exists(junctionPath))
                Directory.Delete(junctionPath, recursive: false);
            if (Directory.Exists(outsideRoot))
                Directory.Delete(outsideRoot, recursive: true);
        }
    }

    [Fact]
    public async Task SaveGameAsync_MissingMandatoryGameStateRootFailsClosed()
    {
        var gameStateRoot = Path.Combine(
            _rootPath,
            "game_session",
            "game_state");
        Directory.Delete(gameStateRoot, recursive: true);

        Assert.False(await _service.SaveGameAsync(
            "missing_game_state",
            "mandatory game-state root regression"));
        Assert.Empty(Directory.GetFiles(
            _fs.ResolvePath("saves/manual_saves"),
            "*.zip"));
    }

    [Fact]
    public async Task SaveGameAsync_EmptyMandatoryGameStateRootFailsClosed()
    {
        var gameStateRoot = Path.Combine(
            _rootPath,
            "game_session",
            "game_state");
        Directory.Delete(gameStateRoot, recursive: true);
        Directory.CreateDirectory(gameStateRoot);

        Assert.False(await _service.SaveGameAsync(
            "empty_game_state",
            "empty mandatory game-state root regression"));
        Assert.Empty(Directory.GetFiles(
            _fs.ResolvePath("saves/manual_saves"),
            "*.zip"));
    }

    [Fact]
    public async Task SaveGameAsync_RegularFileAtMandatoryGameStateRootFailsClosed()
    {
        var gameStateRoot = Path.Combine(
            _rootPath,
            "game_session",
            "game_state");
        Directory.Delete(gameStateRoot, recursive: true);
        await File.WriteAllTextAsync(gameStateRoot, "not-a-directory");

        await Assert.ThrowsAsync<CoordinatedStatePublicationUncertainException>(() => _service.SaveGameAsync(
            "file_game_state",
            "wrong-kind game-state root regression"));
        Assert.Equal("not-a-directory", await File.ReadAllTextAsync(gameStateRoot));
        Assert.Empty(Directory.GetFiles(
            _fs.ResolvePath("saves/manual_saves"),
            "*.zip"));
    }

    [Fact]
    public async Task SaveGameAsync_ReparsePointAtMandatoryGameStateRootFailsClosed()
    {
        if (!OperatingSystem.IsWindows())
            return;

        var gameStateRoot = Path.Combine(
            _rootPath,
            "game_session",
            "game_state");
        var outsideRoot = Path.Combine(
            Path.GetTempPath(),
            "boe-save-game-state-outside-" + Guid.NewGuid().ToString("N"));
        Directory.Delete(gameStateRoot, recursive: true);
        Directory.CreateDirectory(outsideRoot);
        await File.WriteAllTextAsync(
            Path.Combine(outsideRoot, "external-state.json"),
            """{ "mustNotArchive": true }""");

        try
        {
            CreateDirectoryJunction(gameStateRoot, outsideRoot);

            await Assert.ThrowsAsync<CoordinatedStatePublicationUncertainException>(() => _service.SaveGameAsync(
                "reparse_game_state",
                "reparse game-state root regression"));
            Assert.Equal("""{ "mustNotArchive": true }""", await File.ReadAllTextAsync(Path.Combine(outsideRoot, "external-state.json")));
            Assert.Empty(Directory.GetFiles(
                _fs.ResolvePath("saves/manual_saves"),
                "*.zip"));
        }
        finally
        {
            if (Directory.Exists(gameStateRoot) &&
                FileSystemManager.IsReparsePoint(gameStateRoot))
            {
                Directory.Delete(gameStateRoot, recursive: false);
            }
            if (Directory.Exists(outsideRoot))
                Directory.Delete(outsideRoot, recursive: true);
        }
    }

    [Fact]
    public async Task SaveGameAsync_ParentReplacedByJunctionBeforeReadFailsClosed()
    {
        if (!OperatingSystem.IsWindows())
            return;

        const string relativePath = "game_state/world/save-race/state.json";
        var parentPath = _fs.ResolvePath("game_state/world/save-race");
        var displacedParentPath = _fs.ResolvePath("game_state/world/save-race-original");
        var outsideRoot = Path.Combine(
            Path.GetTempPath(),
            "boe-save-load-race-outside-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(outsideRoot);
        await _fs.WriteFileAtomicAsync(relativePath, "{\"canonical\":true}");
        await File.WriteAllTextAsync(
            Path.Combine(outsideRoot, "state.json"),
            "{\"externalSecret\":true}");

        var swapped = false;
        var raceFs = new FileSystemManager(
            _rootPath,
            NullLogger<FileSystemManager>.Instance,
            PhysicalLoadTransactionOperations.Instance,
            new FileSystemManagerHooks
            {
                BeforeCanonicalReadOpenAsync = path =>
                {
                    if (swapped || !path.Equals(relativePath, StringComparison.OrdinalIgnoreCase))
                        return Task.CompletedTask;

                    swapped = true;
                    Directory.Move(parentPath, displacedParentPath);
                    CreateDirectoryJunction(parentPath, outsideRoot);
                    return Task.CompletedTask;
                }
            });
        var raceStateManager = new StateManager(
            raceFs,
            new GameSettings(),
            NullLogger<StateManager>.Instance);
        var raceService = new SaveLoadService(
            raceFs,
            raceStateManager,
            NullLogger<SaveLoadService>.Instance);

        try
        {
            Assert.False(await raceService.SaveGameAsync(
                "save_read_race",
                "canonical read race regression"));
            Assert.True(swapped);
            var saveDirectory = raceFs.ResolvePath("saves/manual_saves");
            Assert.True(
                !Directory.Exists(saveDirectory) ||
                Directory.GetFiles(saveDirectory, "*.zip").Length == 0);
        }
        finally
        {
            if (Directory.Exists(parentPath) && FileSystemManager.IsReparsePoint(parentPath))
                Directory.Delete(parentPath, recursive: false);
            if (Directory.Exists(displacedParentPath))
                Directory.Move(displacedParentPath, parentPath);
            if (Directory.Exists(outsideRoot))
                Directory.Delete(outsideRoot, recursive: true);
        }
    }

    [Fact]
    public async Task AutosaveAsync_CleanupWaitsForCanonicalWriteLeaseAfterSavePublication()
    {
        var cleanupReached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseCleanup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var settings = new GameSettings { MaxAutosaves = 1 };
        var stateManager = new StateManager(_fs, settings, NullLogger<StateManager>.Instance);
        await stateManager.RefreshGameStateAsync();
        var service = new SaveLoadService(
            _fs,
            stateManager,
            NullLogger<SaveLoadService>.Instance,
            new SaveLoadServiceHooks
            {
                BeforeAutosaveCleanupLeaseAcquisitionAsync = async () =>
                {
                    cleanupReached.TrySetResult();
                    await releaseCleanup.Task;
                }
            });

        var autosaveTask = service.AutosaveAsync(1);
        await cleanupReached.Task.WaitAsync(TimeSpan.FromSeconds(5));

        var writeLease = await _fs.AcquireCanonicalWriteLeaseAsync();
        try
        {
            releaseCleanup.TrySetResult();
            await Task.Delay(200);
            Assert.False(autosaveTask.IsCompleted);
        }
        finally
        {
            await writeLease.DisposeAsync();
        }

        Assert.True(await autosaveTask.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Single(Directory.GetFiles(_fs.ResolvePath("saves/autosaves"), "*.zip"));
    }

    [Fact]
    public async Task LoadGameAsync_WaitsForCanonicalWriteLeaseBeforeReplacingLiveSession()
    {
        const string weatherPath = "game_state/world/weather.json";
        await _fs.WriteFileAtomicAsync(weatherPath, "{\"state\":\"saved\"}");
        Assert.True(await _service.SaveGameAsync("leased_load", "canonical load swap regression"));
        var savePath = Directory.GetFiles(_fs.ResolvePath("saves/manual_saves"), "*.zip").Single();
        await _fs.WriteFileAtomicAsync(weatherPath, "{\"state\":\"live\"}");
        Task<bool> loadTask;

        var writeLease = await _fs.AcquireCanonicalWriteLeaseAsync();
        try
        {
            loadTask = _service.LoadGameAsync(savePath);
            await Task.Delay(250);
            Assert.False(loadTask.IsCompleted);
            Assert.Equal("{\"state\":\"live\"}", await _fs.ReadFileAsync(weatherPath));
        }
        finally
        {
            await writeLease.DisposeAsync();
        }

        Assert.True(await loadTask);
        Assert.Equal("{\"state\":\"saved\"}", await _fs.ReadFileAsync(weatherPath));
    }

    [Fact]
    public async Task LoadGameAsync_WaitsForSessionLifecycleLeaseBeforeReplacingLiveSession()
    {
        const string weatherPath = "game_state/world/weather.json";
        await _fs.WriteFileAtomicAsync(weatherPath, "{\"state\":\"saved\"}");
        Assert.True(await _service.SaveGameAsync("lifecycle_load", "session lifecycle regression"));
        var savePath = Directory.GetFiles(_fs.ResolvePath("saves/manual_saves"), "*.zip").Single();
        await _fs.WriteFileAtomicAsync(weatherPath, "{\"state\":\"live\"}");

        var lifecycleContended = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var competingFs = new FileSystemManager(
            _rootPath,
            NullLogger<FileSystemManager>.Instance,
            PhysicalLoadTransactionOperations.Instance,
            new FileSystemManagerHooks
            {
                SessionLifecycleLockContendedAsync = () =>
                {
                    lifecycleContended.TrySetResult(true);
                    return Task.CompletedTask;
                }
            });
        competingFs.EnsureDirectoryStructure();
        var settings = new GameSettings();
        var stateManager = new StateManager(
            competingFs,
            settings,
            NullLogger<StateManager>.Instance);
        await stateManager.RefreshGameStateAsync();
        var service = new SaveLoadService(
            competingFs,
            stateManager,
            NullLogger<SaveLoadService>.Instance);

        var lifecycleLease = await _fs.AcquireSessionLifecycleLeaseAsync();
        Task<bool> loadTask;
        try
        {
            loadTask = service.LoadGameAsync(savePath);
            await lifecycleContended.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(loadTask.IsCompleted);
            Assert.Equal("{\"state\":\"live\"}", await _fs.ReadFileAsync(weatherPath));
        }
        finally
        {
            await lifecycleLease.DisposeAsync();
        }

        Assert.True(await loadTask);
        Assert.Equal("{\"state\":\"saved\"}", await _fs.ReadFileAsync(weatherPath));
    }

    [Fact]
    public async Task SaveAndLoad_PreservesLivePendingContracts()
    {
        await _fs.WriteFileAtomicAsync("game_state/meta/soul_state.json", """
        {
          "soulName": "Тестовая Душа",
          "currentRealm": "Chaos Sea",
          "currentIncarnation": 3
        }
        """);
        await _fs.WriteFileAtomicAsync(GuardianAbodeResidentRequestState.PendingResidentsRequestPath, """
        {
          "requests": [
            {
              "requestId": "abode_roster_req_1",
              "guardianId": "guardian_test",
              "guardianName": "Тестовый Хранитель",
              "abodeId": "abode_test",
              "abodeName": "Тестовая Обитель",
              "currentReputation": 10,
              "requestMode": "standard_roster",
              "createdAtTurn": 3,
              "createdAtUtc": "2026-04-22T00:00:00Z"
            }
          ]
        }
        """);
        await _fs.WriteFileAtomicAsync(ActorSocialInteractionRequestState.PendingGuardianRequestPath, """
        {
          "requests": [
            {
              "requestId": "guardian_social_req_1",
              "guardianId": "guardian_test",
              "guardianName": "Тестовый Хранитель",
              "interactionType": "talk",
              "createdAtTurn": 3,
              "createdAtUtc": "2026-04-22T00:00:00Z"
            }
          ]
        }
        """);
        await _fs.WriteFileAtomicAsync(SystemGuardianLibraryService.AttractionRequestPath, """
        {
          "mode": "system_guardian_attraction",
          "targetPresetId": "preset_test",
          "targetPresetDisplayName": "Тестовый Хранитель",
          "targetPresetVersion": "1.0",
          "sourceLibrary": "built_in",
          "targetSummary": "summary",
          "renderedPromptPackage": "dossier",
          "lastUpdated": "2026-04-22T00:00:00Z"
        }
        """);
        await _fs.WriteFileAtomicAsync(ShiningTradeRequestState.PendingRequestsPath, """
        {
          "requests": [
            {
              "requestId": "shining_trade_req_1",
              "factionId": "faction_test",
              "factionName": "Хор Теста",
              "tradeCycleId": "shining_return_3",
              "derivedTradeTier": 2,
              "derivedTradeSlotCount": 6,
              "derivedRarityCeiling": "rare",
              "derivedServiceMultiplier": 1.25,
              "merchantProfile": "shining_faction",
              "createdAtTurn": 3,
              "createdAtUtc": "2026-04-22T00:00:00Z"
            }
          ]
        }
        """);
        await _fs.WriteFileAtomicAsync(AfterlifeArchiveActionState.ConsultationRequestPath, """
        {
          "requestId": "archive_consult_1",
          "archiveId": "archive_entry_1",
          "archiveTitle": "Запись Памяти",
          "requestedMode": "consultation",
          "createdAtTurn": 3,
          "createdAtUtc": "2026-04-22T00:00:00Z"
        }
        """);

        Assert.True(await _service.SaveGameAsync("ephemeral_chaos_pending", "save/load chaos pending regression"));

        var savePath = Directory.GetFiles(_fs.ResolvePath("saves/manual_saves"), "*.zip").Single();
        using (var archive = ZipFile.OpenRead(savePath))
        {
            Assert.NotNull(archive.GetEntry(GuardianAbodeResidentRequestState.PendingResidentsRequestPath));
            Assert.NotNull(archive.GetEntry(ActorSocialInteractionRequestState.PendingGuardianRequestPath));
            Assert.NotNull(archive.GetEntry(SystemGuardianLibraryService.AttractionRequestPath));
            Assert.NotNull(archive.GetEntry(ShiningTradeRequestState.PendingRequestsPath));
            Assert.NotNull(archive.GetEntry(AfterlifeArchiveActionState.ConsultationRequestPath));
        }

        Assert.True(await _service.LoadGameAsync(savePath));
        Assert.True(_fs.FileExists(GuardianAbodeResidentRequestState.PendingResidentsRequestPath));
        Assert.True(_fs.FileExists(ActorSocialInteractionRequestState.PendingGuardianRequestPath));
        Assert.True(_fs.FileExists(SystemGuardianLibraryService.AttractionRequestPath));
        Assert.True(_fs.FileExists(ShiningTradeRequestState.PendingRequestsPath));
        Assert.True(_fs.FileExists(AfterlifeArchiveActionState.ConsultationRequestPath));
    }

    [Fact]
    public async Task LoadGameAsync_RejectsZipSlipEntriesAndPreservesLiveSession()
    {
        const string soulStatePath = "game_state/meta/soul_state.json";
        await _fs.WriteFileAtomicAsync(soulStatePath, """
        {
          "soulName": "Живая Душа",
          "currentRealm": "Chaos Sea",
          "currentIncarnation": 7
        }
        """);

        var outsidePath = Path.Combine(_rootPath, "outside.txt");
        var maliciousZip = Path.Combine(_rootPath, "zip_slip.zip");
        using (var archive = ZipFile.Open(maliciousZip, ZipArchiveMode.Create))
        {
            using var entryWriter = new StreamWriter(archive.CreateEntry("../../outside.txt").Open());
            await entryWriter.WriteAsync("owned");
        }

        Assert.False(await _service.LoadGameAsync(maliciousZip));
        Assert.False(File.Exists(outsidePath));

        var soulState = await _fs.ReadFileAsync(soulStatePath);
        Assert.NotNull(soulState);
        Assert.Contains("Живая Душа", soulState);
    }

    [Fact]
    public async Task LoadGameAsync_CorruptArchiveDoesNotDestroyLiveSession()
    {
        const string soulStatePath = "game_state/meta/soul_state.json";
        await _fs.WriteFileAtomicAsync(soulStatePath, """
        {
          "soulName": "Неприкосновенная Душа",
          "currentRealm": "Shining Abode",
          "currentIncarnation": 2
        }
        """);
        await _fs.WriteFileAtomicAsync("mods/custom_rule.json", """
        { "enabled": true }
        """);

        var corruptZip = Path.Combine(_rootPath, "corrupt.zip");
        await File.WriteAllTextAsync(corruptZip, "this is not a zip archive");

        Assert.False(await _service.LoadGameAsync(corruptZip));
        Assert.True(_fs.FileExists(soulStatePath));
        Assert.True(_fs.FileExists("mods/custom_rule.json"));

        var soulState = await _fs.ReadFileAsync(soulStatePath);
        Assert.NotNull(soulState);
        Assert.Contains("Неприкосновенная Душа", soulState);
    }

    [Fact]
    public void TrustedArchiveBudgets_AcceptExactLimitsAndRejectOverByOne()
    {
        var budget = SaveLoadService.TrustedArchiveBudget;

        // Count and cumulative valid name sizes are now structural rather
        // than arbitrary archive quotas (#1597). The dedicated unit fixture
        // exercises real above-former-quota ZIPs and malformed framing.
        // This integration control still pins transitional byte constraints.
        Assert.Throws<InvalidDataException>(() =>
            SaveLoadService.ValidateTrustedArchiveBudget(
                [
                    new SaveLoadService.SaveArchiveEntryDescriptor(
                        "game_state/world/state.json:foreign",
                        IsDirectory: false,
                        Length: 1,
                        CompressedLength: 1)
                ]));

        // Streaming manifest semantics are now checked separately from
        // the remaining buffered input budgets, including >64MiB structure.
        SaveLoadService.ValidateTrustedArchiveBudget(
            [new("save_manifest.json", IsDirectory: false,
                Length: budget.MaxEntryExpandedBytes + 1, CompressedLength: 1)]);
        SaveLoadService.ValidateTrustedArchiveBudget(
            [new("save_metadata.json", IsDirectory: false,
                Length: budget.MaxEntryExpandedBytes + 1, CompressedLength: 1)]);
        SaveLoadService.ValidateTrustedArchiveBudget(
            [new("game_state/meta/soul_state.json", IsDirectory: false,
                Length: budget.MaxEntryExpandedBytes + 1, CompressedLength: 1)]);
        SaveLoadService.ValidateTrustedArchiveBudget(
            [new(ResourceMaterializationContract.HistoryPath, IsDirectory: false,
                Length: budget.MaxEntryExpandedBytes + 1, CompressedLength: 1)]);
        foreach (var path in new[] { ResourceMaterializationContract.DefinitionsPath, ResourceMaterializationContract.StatePath })
            SaveLoadService.ValidateTrustedArchiveBudget(
                [new(path, IsDirectory: false, Length: budget.MaxEntryExpandedBytes + 1, CompressedLength: 1)]);
        foreach (var path in new[] { ValidationService.CanonicalActiveSkillsPath, ValidationService.CanonicalSkillMasteryPath })
            SaveLoadService.ValidateTrustedArchiveBudget(
                [new(path, IsDirectory: false, Length: budget.MaxEntryExpandedBytes + 1, CompressedLength: 1)]);
        SaveLoadService.ValidateTrustedArchiveBudget(
            [new(MortalItemCompanionOwnerStreamProjection.JournalPath, IsDirectory: false,
                Length: budget.MaxEntryExpandedBytes + 1, CompressedLength: 1)]);
        foreach (var path in CanonicalResourceOwnerAuthorityComposer.SourceAuthorityPaths
                     .Append(CanonicalResourceOwnerAuthorityComposer.AuthorityPath))
            SaveLoadService.ValidateTrustedArchiveBudget(
                [new(path, IsDirectory: false, Length: budget.MaxEntryExpandedBytes + 1, CompressedLength: 1)]);
        foreach (var path in new[] { "config.json", "CONFIG.JSON" })
            SaveLoadService.ValidateTrustedArchiveBudget(
                [new(path, IsDirectory: false, Length: budget.MaxEntryExpandedBytes + 1, CompressedLength: 1)]);
        var aggregateExact = Enumerable
            .Range(
                0,
                checked((int)(
                    budget.MaxTotalExpandedBytes /
                    budget.MaxEntryExpandedBytes)))
            .Select(index =>
                new SaveLoadService.SaveArchiveEntryDescriptor(
                    $"game_state/world/exact-{index:D2}.bin",
                    IsDirectory: false,
                    Length: budget.MaxEntryExpandedBytes,
                    CompressedLength: 1024 * 1024))
            .ToList();
        SaveLoadService.ValidateTrustedArchiveBudget(aggregateExact);
        // The full aggregate can now be one qualified opaque binary member.
        // Keep eager-document and unresolved-path inputs at their old ceiling.
        foreach (var path in new[]
                 {
                     "./CONFIG.JSON", "stories/current.jsonl",
                     "game_state/player/sub/skills_active.json", "game_state/player/skill_mastery.json.bak",
                     "SAVE_METADATA.JSON", "./save_metadata.json", "lore/save_metadata.json",
                     "stories/mortal_life_0.jsonl", "stories/mortal_life_01.jsonl",
                     "stories/mortal_life_2147483648.jsonl", "stories/nested/chaos_sea.jsonl",
                     "stories/mortal_life_1.json", "stories/CHAOS_SEA.jsonl",
                     "lore/document.json", "lore/subdir/document.json", "lore/../large.bin",
                     "lore/subdir/../large.bin", "lore//large.bin", "lore/./large.bin",
                     "lore/ subdir/large.bin", "lore/subdir /large.bin",
                     "lore/subdir/large.BIN", "lore/subdir/.bin",
                     "game_state/world/MORTAL_LIVING_WORLD_HISTORY.JSON",
                     "game_state/world/nested/mortal_living_world_history.json",
                     "game_state/world/mortal_living_world_history.json.bak"
                 })
        {
            AssertEntryLimitBoundary(path, budget.MaxEntryExpandedBytes);
        }
        SaveLoadService.ValidateTrustedArchiveBudget(
            [
                new("lore/large.bin", IsDirectory: false,
                    Length: budget.MaxTotalExpandedBytes, CompressedLength: 1)
            ]);
        // Opaque streamed files do not consume the allowance for eager inputs.
        aggregateExact.Add(new("lore/large.bin", IsDirectory: false,
            Length: budget.MaxTotalExpandedBytes + 1, CompressedLength: 1));
        aggregateExact.Add(new("lore/subdir/large.bin", IsDirectory: false,
            Length: budget.MaxTotalExpandedBytes + 1, CompressedLength: 1));
        aggregateExact.Add(new("lore/a/b/another.bin", IsDirectory: false,
            Length: budget.MaxTotalExpandedBytes + 1, CompressedLength: 1));
        aggregateExact.Add(new("save_metadata.json", IsDirectory: false,
            Length: budget.MaxTotalExpandedBytes + 1, CompressedLength: 1));
        aggregateExact.Add(new("game_state/meta/soul_state.json", IsDirectory: false,
            Length: budget.MaxTotalExpandedBytes + 1, CompressedLength: 1));
        aggregateExact.Add(new(ResourceMaterializationContract.HistoryPath, IsDirectory: false,
            Length: budget.MaxTotalExpandedBytes + 1, CompressedLength: 1));
        foreach (var path in new[] { ResourceMaterializationContract.DefinitionsPath, ResourceMaterializationContract.StatePath })
            aggregateExact.Add(new(path, IsDirectory: false,
                Length: budget.MaxTotalExpandedBytes + 1, CompressedLength: 1));
        foreach (var path in new[] { ValidationService.CanonicalActiveSkillsPath, ValidationService.CanonicalSkillMasteryPath })
            aggregateExact.Add(new(path, IsDirectory: false,
                Length: budget.MaxTotalExpandedBytes + 1, CompressedLength: 1));
        aggregateExact.Add(new(MortalItemCompanionOwnerStreamProjection.JournalPath, IsDirectory: false,
            Length: budget.MaxTotalExpandedBytes + 1, CompressedLength: 1));
        foreach (var path in CanonicalResourceOwnerAuthorityComposer.SourceAuthorityPaths
                     .Append(CanonicalResourceOwnerAuthorityComposer.AuthorityPath)
                     .Where(path => !aggregateExact.Any(entry => entry.Path.Equals(path, StringComparison.OrdinalIgnoreCase))))
            aggregateExact.Add(new(path, IsDirectory: false,
                Length: budget.MaxTotalExpandedBytes + 1, CompressedLength: 1));
        aggregateExact.Add(new("config.json", IsDirectory: false,
            Length: budget.MaxTotalExpandedBytes + 1, CompressedLength: 1));
        // Archive transport does not enlarge the global turn-snapshot
        // opaque "original member" exception.
        Assert.False(SaveLoadService.IsOpaqueLoreBinary("lore/subdir/large.bin"));
        foreach (var story in new[]
                 {
                     StoryService.GetStoryPath("Mortal World", 1),
                     StoryService.GetStoryPath("Chaos Sea", 0),
                     StoryService.GetStoryPath("Shining Abode", 0)
                 })
        {
            aggregateExact.Add(new(story, IsDirectory: false,
                Length: budget.MaxTotalExpandedBytes + 1, CompressedLength: 1));
        }
        aggregateExact.Add(new(MortalLivingWorldSource.HistoryPath, IsDirectory: false,
            Length: budget.MaxTotalExpandedBytes + 1, CompressedLength: 1));
        SaveLoadService.ValidateTrustedArchiveBudget(aggregateExact);

        aggregateExact.Add(
            new SaveLoadService.SaveArchiveEntryDescriptor(
                "game_state/world/over-by-one.bin",
                IsDirectory: false,
                Length: 1,
                CompressedLength: 1));
        Assert.Throws<InvalidDataException>(() =>
            SaveLoadService.ValidateTrustedArchiveBudget(aggregateExact));
    }

    [Fact]
    public async Task TrustedArchivePreflight_AcceptsBoundedArchiveAndRestoresStreamPosition()
    {
        var archivePath = Path.Combine(
            _rootPath,
            "raw-preflight-valid.zip");
        using (var archive = ZipFile.Open(
                   archivePath,
                   ZipArchiveMode.Create))
        {
            await WriteArchiveEntryAsync(
                archive,
                "game_state/world/state.json",
                """{"state":"valid"}""");
        }

        await using var stream = new FileStream(
            archivePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read);
        stream.Position = 1;

        SaveLoadService
            .ValidateTrustedArchiveBeforeMaterialization(
                stream);

        Assert.Equal(1, stream.Position);
    }

    [Theory]
    [InlineData("mortal_world_command_display_fixture.zip")]
    [InlineData("chaos_sea_command_display_fixture.zip")]
    [InlineData("shining_abode_command_display_fixture.zip")]
    public async Task LoadGameAsync_ReusableRealmFixturesPreserveExactCanonicalOwnerAuthority(
        string fixtureName)
    {
        var fixturePath = Path.Combine(
            TestRepoPaths.BaseSessionRoot,
            "saves",
            "manual_saves",
            fixtureName);

        string expectedAuthority;
        using (var archive = ZipFile.OpenRead(fixturePath))
        {
            var entry = Assert.Single(
                archive.Entries,
                candidate => candidate.FullName ==
                             CanonicalResourceOwnerAuthorityComposer.AuthorityPath);
            using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
            expectedAuthority = await reader.ReadToEndAsync();
        }

        Assert.True(await _service.LoadGameAsync(fixturePath));
        Assert.Equal(
            expectedAuthority,
            await _fs.ReadFileAsync(
                CanonicalResourceOwnerAuthorityComposer.AuthorityPath));
    }

    [Theory]
    [InlineData("manifest-malformed")]
    [InlineData("soul-state-malformed")]
    [InlineData("aggregate-expanded")]
    [InlineData("alternate-data-stream")]
    public async Task LoadGameAsync_ArchiveBudgetRejectionPrecedesLifecycleAndPreservesSession(
        string attack)
    {
        var archivePath = Path.Combine(
            _rootPath,
            $"budget-{attack}.zip");
        await CreateBudgetAttackArchiveAsync(archivePath, attack);
        var before = CaptureSessionSnapshot(_fs.GameSessionPath);
        var lifecycleReached = false;
        var stateManager = new StateManager(
            _fs,
            new GameSettings(),
            NullLogger<StateManager>.Instance);
        await stateManager.RefreshGameStateAsync();
        var service = new SaveLoadService(
            _fs,
            stateManager,
            NullLogger<SaveLoadService>.Instance,
            new SaveLoadServiceHooks
            {
                BeforeLoadLeaseAcquisitionAsync = () =>
                {
                    lifecycleReached = true;
                    return Task.CompletedTask;
                }
            });

        Assert.False(await service.LoadGameAsync(archivePath));
        Assert.False(lifecycleReached);
        Assert.Equal(before, CaptureSessionSnapshot(_fs.GameSessionPath));
        Assert.False(File.Exists(_fs.ActiveLoadTransactionJournalPath));
    }






    [Fact]
    public async Task LoadGameAsync_MetadataOnlyArchiveIsRejectedBeforeLifecycleLease()
    {
        const string liveStatePath = "game_state/world/live_state.json";
        const string liveState = """{ "state": "live" }""";
        await _fs.WriteFileAtomicAsync(liveStatePath, liveState);
        var archivePath = Path.Combine(_rootPath, "metadata-only.zip");
        using (var archive = ZipFile.Open(archivePath, ZipArchiveMode.Create))
        {
            await WriteArchiveEntryAsync(
                archive,
                "save_metadata.json",
                """
                {
                  "saveName": "metadata only",
                  "description": "must not replace a live session",
                  "timestamp": "2026-07-30T00:00:00Z",
                  "turnNumber": 7
                }
                """);
        }

        var lifecycleBoundaryReached = false;
        var stateManager = new StateManager(
            _fs,
            new GameSettings(),
            NullLogger<StateManager>.Instance);
        await stateManager.RefreshGameStateAsync();
        var service = new SaveLoadService(
            _fs,
            stateManager,
            NullLogger<SaveLoadService>.Instance,
            new SaveLoadServiceHooks
            {
                BeforeLoadLeaseAcquisitionAsync = () =>
                {
                    lifecycleBoundaryReached = true;
                    return Task.CompletedTask;
                }
            });

        Assert.False(await service.LoadGameAsync(archivePath));
        Assert.False(lifecycleBoundaryReached);
        Assert.Equal(liveState, await _fs.ReadFileAsync(liveStatePath));
    }

    [Fact]
    public async Task LoadGameAsync_ArchiveWithOnlyOptionalContentIsRejectedBeforeLifecycleLease()
    {
        const string liveStatePath = "game_state/world/live_state.json";
        const string liveState = """{ "state": "live" }""";
        await _fs.WriteFileAtomicAsync(liveStatePath, liveState);
        var archivePath = Path.Combine(_rootPath, "optional-content-only.zip");
        using (var archive = ZipFile.Open(archivePath, ZipArchiveMode.Create))
        {
            await WriteArchiveEntryAsync(
                archive,
                "save_metadata.json",
                """{ "saveName": "crafted optional-only archive" }""");
            await WriteArchiveEntryAsync(
                archive,
                "lore/current_world/setting.json",
                """{ "setting": "crafted" }""");
        }

        var lifecycleBoundaryReached = false;
        var stateManager = new StateManager(
            _fs,
            new GameSettings(),
            NullLogger<StateManager>.Instance);
        await stateManager.RefreshGameStateAsync();
        var service = new SaveLoadService(
            _fs,
            stateManager,
            NullLogger<SaveLoadService>.Instance,
            new SaveLoadServiceHooks
            {
                BeforeLoadLeaseAcquisitionAsync = () =>
                {
                    lifecycleBoundaryReached = true;
                    return Task.CompletedTask;
                }
            });

        Assert.False(await service.LoadGameAsync(archivePath));
        Assert.False(lifecycleBoundaryReached);
        Assert.Equal(liveState, await _fs.ReadFileAsync(liveStatePath));
    }

    [Fact]
    public async Task SaveGameAsync_WritesIntegrityManifestCoveringEveryPayloadEntry()
    {
        Assert.True(await _service.SaveGameAsync(
            "manifested-save",
            "integrity manifest regression"));

        var savePath = Directory
            .GetFiles(_fs.ResolvePath("saves/manual_saves"), "*.zip")
            .Single();
        using var archive = ZipFile.OpenRead(savePath);
        var manifestEntry = archive.GetEntry("save_manifest.json");
        Assert.NotNull(manifestEntry);

        using var manifestDocument = await JsonDocument.ParseAsync(
            manifestEntry.Open());
        var root = manifestDocument.RootElement;
        Assert.Equal(1, root.GetProperty("schemaVersion").GetInt32());
        Assert.Equal("SHA-256", root.GetProperty("algorithm").GetString());
        var manifested = root
            .GetProperty("entries")
            .EnumerateArray()
            .ToDictionary(
                item => item.GetProperty("path").GetString()!,
                item => (
                    Length: item.GetProperty("length").GetInt64(),
                    Sha256: item.GetProperty("sha256").GetString()!),
                StringComparer.OrdinalIgnoreCase);

        var payloadEntries = archive.Entries
            .Where(entry =>
                !string.IsNullOrEmpty(entry.Name) &&
                !entry.FullName.Equals(
                    "save_manifest.json",
                    StringComparison.OrdinalIgnoreCase))
            .ToArray();
        Assert.Equal(payloadEntries.Length, manifested.Count);
        Assert.Contains(
            "game_state/meta/soul_state.json",
            manifested.Keys,
            StringComparer.OrdinalIgnoreCase);

        foreach (var entry in payloadEntries)
        {
            await using var stream = entry.Open();
            var digest = Convert.ToHexString(
                await SHA256.HashDataAsync(stream));
            var expected = manifested[entry.FullName];
            Assert.Equal(entry.Length, expected.Length);
            Assert.Equal(expected.Sha256, digest, ignoreCase: true);
        }
    }

    [Fact]
    public async Task LoadGameAsync_UsesIntegrityManifestWithoutAddingItToCanonicalSession()
    {
        Assert.True(await _service.SaveGameAsync(
            "manifest-is-archive-metadata",
            "manifest extraction regression"));
        var savePath = Directory
            .GetFiles(_fs.ResolvePath("saves/manual_saves"), "*.zip")
            .Single();

        Assert.True(await _service.LoadGameAsync(savePath));
        Assert.False(_fs.FileExists("save_manifest.json"));
    }

    [Fact]
    public async Task SaveGameAsync_InvalidSoulStateRootDoesNotPublishArchive()
    {
        await _fs.WriteFileAtomicAsync(
            "game_state/meta/soul_state.json",
            """[{"not":"a canonical soul object"}]""");

        Assert.False(await _service.SaveGameAsync(
            "invalid-soul-state",
            "must not publish an invalid canonical save"));
        Assert.Empty(
            Directory.GetFiles(
                _fs.ResolvePath("saves/manual_saves"),
                "*.zip"));
    }

    [Fact]
    public async Task LoadGameAsync_LegacySoulStateWithoutRealmIsRejectedBeforeLifecycleLease()
    {
        const string liveStatePath = "game_state/world/live_state.json";
        const string liveState = """{ "state": "live" }""";
        await _fs.WriteFileAtomicAsync(liveStatePath, liveState);
        var archivePath = Path.Combine(
            _rootPath,
            "legacy-soul-without-realm.zip");
        using (var archive = ZipFile.Open(
                   archivePath,
                   ZipArchiveMode.Create))
        {
            await WriteArchiveEntryAsync(
                archive,
                "game_state/meta/soul_state.json",
                """{ "soulName": "Неполная Душа" }""");
        }

        var lifecycleBoundaryReached = false;
        var stateManager = new StateManager(
            _fs,
            new GameSettings(),
            NullLogger<StateManager>.Instance);
        await stateManager.RefreshGameStateAsync();
        var service = new SaveLoadService(
            _fs,
            stateManager,
            NullLogger<SaveLoadService>.Instance,
            new SaveLoadServiceHooks
            {
                BeforeLoadLeaseAcquisitionAsync = () =>
                {
                    lifecycleBoundaryReached = true;
                    return Task.CompletedTask;
                }
            });

        Assert.False(await service.LoadGameAsync(archivePath));
        Assert.False(lifecycleBoundaryReached);
        Assert.Equal(liveState, await _fs.ReadFileAsync(liveStatePath));
    }

    [Fact]
    public async Task LoadGameAsync_LegacyArchiveWithoutUnifiedResourceRootsIsRejected()
    {
        const string legacyStatePath = "game_state/meta/soul_state.json";
        const string legacyState =
            """
            {
              "soulName": "Наследуемая Душа",
              "currentRealm": "Chaos Sea",
              "currentIncarnation": 3
            }
            """;
        var archivePath = Path.Combine(
            _rootPath,
            "legacy-with-soul-state.zip");
        using (var archive = ZipFile.Open(archivePath, ZipArchiveMode.Create))
        {
            await WriteArchiveEntryAsync(
                archive,
                legacyStatePath,
                legacyState);
        }

        var liveState = await _fs.ReadFileAsync(legacyStatePath);

        Assert.False(await _service.LoadGameAsync(archivePath));
        Assert.Equal(liveState, await _fs.ReadFileAsync(legacyStatePath));
    }

    [Fact]
    public async Task LoadGameAsync_LegacyArchiveWithArbitraryGameStateIsRejectedBeforeLifecycleLease()
    {
        const string liveStatePath = "game_state/world/live_state.json";
        const string liveState = """{ "state": "live" }""";
        await _fs.WriteFileAtomicAsync(liveStatePath, liveState);
        var archivePath = Path.Combine(
            _rootPath,
            "legacy-with-arbitrary-state.zip");
        using (var archive = ZipFile.Open(archivePath, ZipArchiveMode.Create))
        {
            await WriteArchiveEntryAsync(
                archive,
                "game_state/world/fabricated.json",
                """{ "state": "not-a-session" }""");
        }

        var lifecycleBoundaryReached = false;
        var stateManager = new StateManager(
            _fs,
            new GameSettings(),
            NullLogger<StateManager>.Instance);
        await stateManager.RefreshGameStateAsync();
        var service = new SaveLoadService(
            _fs,
            stateManager,
            NullLogger<SaveLoadService>.Instance,
            new SaveLoadServiceHooks
            {
                BeforeLoadLeaseAcquisitionAsync = () =>
                {
                    lifecycleBoundaryReached = true;
                    return Task.CompletedTask;
                }
            });

        Assert.False(await service.LoadGameAsync(archivePath));
        Assert.False(lifecycleBoundaryReached);
        Assert.Equal(liveState, await _fs.ReadFileAsync(liveStatePath));
    }

    [Fact]
    public async Task LoadGameAsync_ManifestedArchiveWithTamperedPayloadIsRejectedBeforeLifecycleLease()
    {
        const string liveStatePath = "game_state/world/live_state.json";
        const string liveState = """{ "state": "live" }""";
        await _fs.WriteFileAtomicAsync(liveStatePath, liveState);
        var archivePath = Path.Combine(_rootPath, "tampered-manifested-save.zip");
        await WriteManifestedArchiveAsync(
            archivePath,
            new Dictionary<string, string>
            {
                ["game_state/meta/soul_state.json"] =
                    """
                    {
                      "soulName": "Архивная Душа",
                      "currentRealm": "Chaos Sea",
                      "currentIncarnation": 2
                    }
                    """,
                ["game_state/world/marker.json"] = """{ "state": "expected" }"""
            });
        using (var archive = ZipFile.Open(archivePath, ZipArchiveMode.Update))
        {
            archive.GetEntry("game_state/world/marker.json")!.Delete();
            await WriteArchiveEntryAsync(
                archive,
                "game_state/world/marker.json",
                """{ "state": "tampered" }""");
        }

        var lifecycleBoundaryReached = false;
        var stateManager = new StateManager(
            _fs,
            new GameSettings(),
            NullLogger<StateManager>.Instance);
        await stateManager.RefreshGameStateAsync();
        var service = new SaveLoadService(
            _fs,
            stateManager,
            NullLogger<SaveLoadService>.Instance,
            new SaveLoadServiceHooks
            {
                BeforeLoadLeaseAcquisitionAsync = () =>
                {
                    lifecycleBoundaryReached = true;
                    return Task.CompletedTask;
                }
            });

        Assert.False(await service.LoadGameAsync(archivePath));
        Assert.False(lifecycleBoundaryReached);
        Assert.Equal(liveState, await _fs.ReadFileAsync(liveStatePath));
    }

    [Fact]
    public async Task LoadGameAsync_ManifestedArchiveWithTruncatedPayloadIsRejectedBeforeLifecycleLease()
    {
        const string liveStatePath = "game_state/world/live_state.json";
        const string liveState = """{ "state": "live" }""";
        await _fs.WriteFileAtomicAsync(liveStatePath, liveState);
        var archivePath = Path.Combine(
            _rootPath,
            "truncated-manifested-save.zip");
        await WriteManifestedArchiveAsync(
            archivePath,
            new Dictionary<string, string>
            {
                ["game_state/meta/soul_state.json"] =
                    """
                    {
                      "soulName": "Архивная Душа",
                      "currentRealm": "Chaos Sea",
                      "currentIncarnation": 2
                    }
                    """,
                ["game_state/world/marker.json"] =
                    """{ "state": "complete-payload" }"""
            });
        using (var archive = ZipFile.Open(archivePath, ZipArchiveMode.Update))
        {
            archive.GetEntry("game_state/world/marker.json")!.Delete();
            await WriteArchiveEntryAsync(
                archive,
                "game_state/world/marker.json",
                "{}");
        }

        var lifecycleBoundaryReached = false;
        var stateManager = new StateManager(
            _fs,
            new GameSettings(),
            NullLogger<StateManager>.Instance);
        await stateManager.RefreshGameStateAsync();
        var service = new SaveLoadService(
            _fs,
            stateManager,
            NullLogger<SaveLoadService>.Instance,
            new SaveLoadServiceHooks
            {
                BeforeLoadLeaseAcquisitionAsync = () =>
                {
                    lifecycleBoundaryReached = true;
                    return Task.CompletedTask;
                }
            });

        Assert.False(await service.LoadGameAsync(archivePath));
        Assert.False(lifecycleBoundaryReached);
        Assert.Equal(liveState, await _fs.ReadFileAsync(liveStatePath));
    }

    [Fact]
    public async Task LoadGameAsync_ManifestedArchiveWithCaseCollidingPayloadIsRejectedBeforeLifecycleLease()
    {
        const string liveStatePath = "game_state/world/live_state.json";
        const string liveState = """{ "state": "live" }""";
        await _fs.WriteFileAtomicAsync(liveStatePath, liveState);
        var archivePath = Path.Combine(
            _rootPath,
            "case-colliding-manifested-save.zip");
        await WriteManifestedArchiveAsync(
            archivePath,
            new Dictionary<string, string>
            {
                ["game_state/meta/soul_state.json"] =
                    """
                    {
                      "soulName": "Архивная Душа",
                      "currentRealm": "Chaos Sea",
                      "currentIncarnation": 2
                    }
                    """
            });
        using (var archive = ZipFile.Open(archivePath, ZipArchiveMode.Update))
        {
            await WriteArchiveEntryAsync(
                archive,
                "GAME_STATE/META/SOUL_STATE.JSON",
                """{ "soulName": "Другая Душа" }""");
        }

        var lifecycleBoundaryReached = false;
        var stateManager = new StateManager(
            _fs,
            new GameSettings(),
            NullLogger<StateManager>.Instance);
        await stateManager.RefreshGameStateAsync();
        var service = new SaveLoadService(
            _fs,
            stateManager,
            NullLogger<SaveLoadService>.Instance,
            new SaveLoadServiceHooks
            {
                BeforeLoadLeaseAcquisitionAsync = () =>
                {
                    lifecycleBoundaryReached = true;
                    return Task.CompletedTask;
                }
            });

        Assert.False(await service.LoadGameAsync(archivePath));
        Assert.False(lifecycleBoundaryReached);
        Assert.Equal(liveState, await _fs.ReadFileAsync(liveStatePath));
    }


    /// <summary>
    /// Preserves ordinary by-name read semantics when a hard-link alias is added during metadata consumption.
    /// </summary>
    /// <returns>
    /// Completion after the original archive metadata and both exact file images remain unchanged.
    /// </returns>
    [Fact]
    public async Task GetAvailableSavesAsync_OrdinaryMetadataAcceptsHardLinkWithoutRetry()
    {
        if (!OperatingSystem.IsWindows())
            return;

        var saveDirectory = _fs.ResolvePath("saves/manual_saves");
        var archivePath = Path.Combine(
            saveDirectory,
            "metadata-completion-race.zip");
        using (var archive = ZipFile.Open(archivePath, ZipArchiveMode.Create))
        {
            await WriteArchiveEntryAsync(
                archive,
                "save_metadata.json",
                """
                {
                  "saveName": "metadata completion race",
                  "description": "ordinary hard-link input remains readable",
                  "timestamp": "2026-07-29T00:00:00Z",
                  "turnNumber": 12
                }
                """);
        }

        var aliasPath = Path.Combine(
            _rootPath,
            "metadata-completion-race-alias.zip");
        var openCount = 0;
        var before = File.ReadAllBytes(archivePath);
        var hooks = FileSystemManagerHookTestHelper.WithPathHook(
            "AfterCanonicalReadInitialValidationAsync",
            path =>
            {
                if (path.Replace('\\', '/').Equals("saves/manual_saves/metadata-completion-race.zip", StringComparison.OrdinalIgnoreCase))
                {
                    openCount++;
                    if (openCount == 1)
                    {
                        WindowsHardLinkTestHelper.Create(aliasPath, archivePath);
                    }
                }

                return Task.CompletedTask;
            });
        var raceFs = new FileSystemManager(
            _rootPath,
            NullLogger<FileSystemManager>.Instance,
            PhysicalLoadTransactionOperations.Instance,
            hooks);
        var stateManager = new StateManager(
            raceFs,
            new GameSettings(),
            NullLogger<StateManager>.Instance);
        await stateManager.RefreshGameStateAsync();
        var service = new SaveLoadService(
            raceFs,
            stateManager,
            NullLogger<SaveLoadService>.Instance);

        var save = Assert.Single(await service.GetAvailableSavesAsync());
        Assert.Equal("metadata completion race", save.Metadata!.SaveName);
        Assert.Equal(before.LongLength, save.FileSize);
        Assert.Equal(before, File.ReadAllBytes(archivePath));
        Assert.Equal(before, File.ReadAllBytes(aliasPath));
        Assert.Equal(1, openCount);
    }

    /// <summary>
    /// Verifies that detached load preparation repairs the client-owned player profile before publication.
    /// </summary>
    /// <returns>
    /// A task completing after the load decision, repaired profile and bounded completion time are verified.
    /// </returns>
    [Fact]
    public async Task LoadGameAsync_RepairsClientOwnedProfileMirrorWithoutReacquiringCanonicalLease()
    {
        var archivePath = Path.Combine(_rootPath, "stale_player_soul_mirror.zip");
        using (var archive = ZipFile.Open(archivePath, ZipArchiveMode.Create))
            await WriteStalePlayerSoulProfileArchiveAsync(archive);

        var stopwatch = Stopwatch.StartNew();
        var loaded = await _service.LoadGameAsync(archivePath);
        stopwatch.Stop();
        Assert.True(loaded,
            $"LoadGameAsync returned {loaded} after {stopwatch.Elapsed}." + Environment.NewLine +
            string.Join(Environment.NewLine, _serviceLogger.Errors.Select(error => error.ToString())));

        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(5), $"Load took {stopwatch.Elapsed}.");
        using var doc = JsonDocument.Parse(
            await _fs.ReadFileAsync("game_state/meta/afterlife_entity_profiles.json") ?? "{}");
        var player = doc.RootElement.GetProperty("profiles").EnumerateArray().Single();
        Assert.Equal(0, player.GetProperty("currencies").GetProperty("inkFeathers").GetInt32());
        Assert.Equal(0, player.GetProperty("standardArts").GetProperty("guard").GetInt32());
        Assert.False(player.GetProperty("progressionStrategy").TryGetProperty("lastAutoProgressionCycleKey", out _));
        Assert.Empty(
            Directory.EnumerateFiles(
                _rootPath,
                ".boe-prior-*.quarantine",
                SearchOption.AllDirectories));
    }

    [Fact]
    public async Task LoadGameWithOutcomeAsync_ProfilePreparationRefusesChangedLiveBytesBeforePublication()
    {
        var archivePath = Path.Combine(_rootPath, "stale-player-soul-mirror-conflict.zip");
        using (var archive = ZipFile.Open(archivePath, ZipArchiveMode.Create))
            await WriteStalePlayerSoulProfileArchiveAsync(archive);
        var generation = File.ReadAllBytes(_fs.SessionGenerationPath);
        var before = CaptureSessionSnapshot(_fs.GameSessionPath);
        const string foreignProfile = """{"schemaVersion":1,"profiles":[],"marker":"foreign-live"}""";
        var changed = 0;
        var publications = 0;
        var raceFs = new FileSystemManager(_rootPath, NullLogger<FileSystemManager>.Instance,
            PhysicalLoadTransactionOperations.Instance, new FileSystemManagerHooks
            {
                BeforeCanonicalMutationBoundaryAsync = relativePath =>
                {
                    if (changed == 0 && relativePath == AfterlifeEntityProfileState.StatePath)
                    {
                        File.WriteAllText(_fs.ResolvePath(relativePath), foreignProfile);
                        changed++;
                    }
                    return Task.CompletedTask;
                },
                LocalPublicationObserver = (_, _) => publications++
            });
        var stateManager = new StateManager(raceFs, new GameSettings(), NullLogger<StateManager>.Instance);
        await stateManager.RefreshGameStateAsync();
        var oldSoul = stateManager.CurrentState.SoulName;
        var service = new SaveLoadService(raceFs, stateManager, NullLogger<SaveLoadService>.Instance);

        var result = await service.LoadGameWithOutcomeAsync(archivePath);

        Assert.Equal(LoadReplacementDisposition.NotLoaded, result.Disposition);
        Assert.Equal(1, changed);
        Assert.Equal(0, publications);
        Assert.Null(result.EstablishedGeneration);
        Assert.NotNull(result.Failure);
        Assert.Equal(generation, File.ReadAllBytes(_fs.SessionGenerationPath));
        Assert.Equal(oldSoul, stateManager.CurrentState.SoulName);
        Assert.Equal(foreignProfile, File.ReadAllText(_fs.ResolvePath(AfterlifeEntityProfileState.StatePath)));
        var profilePrefix = AfterlifeEntityProfileState.StatePath + ":";
        Assert.Equal(before.Where(line => !line.StartsWith(profilePrefix, StringComparison.Ordinal)),
            CaptureSessionSnapshot(_fs.GameSessionPath).Where(line => !line.StartsWith(profilePrefix, StringComparison.Ordinal)));
        Assert.False(File.Exists(Path.Combine(raceFs.RuntimeRootPath, "trusted-local-publication-v1", "active.json")));
    }




    [Fact]
    public async Task SaveGameAsync_ExcludesLifecycleTriggers_AndLoadRemovesLegacyTriggerFiles()
    {
        await _fs.WriteFileAtomicAsync("game_state/meta/soul_state.json", """
        {
          "soulName": "Тестовая Душа",
          "currentRealm": "Chaos Sea",
          "currentIncarnation": 5
        }
        """);
        await _fs.WriteFileAtomicAsync("game_state/control/life_transitions.json", """
        { "transitions": [{ "transitionId": "life_transition_1" }] }
        """);
        await _fs.WriteFileAtomicAsync("game_state/control/incarnation_trigger.json", """
        { "triggeredAtTurn": 10 }
        """);
        await _fs.WriteFileAtomicAsync("game_state/control/ascension.json", """
        { "triggeredAtTurn": 11 }
        """);

        Assert.True(await _service.SaveGameAsync("no_lifecycle_triggers", "save/load lifecycle regression"));

        var savePath = Directory.GetFiles(_fs.ResolvePath("saves/manual_saves"), "*.zip").Single();
        using (var archive = ZipFile.OpenRead(savePath))
        {
            Assert.Null(archive.GetEntry("game_state/control/life_transitions.json"));
            Assert.Null(archive.GetEntry("game_state/control/incarnation_trigger.json"));
            Assert.Null(archive.GetEntry("game_state/control/ascension.json"));
        }

        var legacyZip = Path.Combine(_rootPath, "legacy_with_triggers.zip");
        using (var archive = ZipFile.Open(legacyZip, ZipArchiveMode.Create))
        {
            var soulEntry = archive.CreateEntry("game_state/meta/soul_state.json");
            await using (var soulStream = soulEntry.Open())
            await using (var writer = new StreamWriter(soulStream))
            {
                await writer.WriteAsync("""
                {
                  "soulName": "Загруженная Душа",
                  "currentRealm": "Chaos Sea",
                  "currentIncarnation": 6
                }
                """);
            }

            var transitionsEntry = archive.CreateEntry("game_state/control/life_transitions.json");
            await using (var transitionStream = transitionsEntry.Open())
            await using (var writer = new StreamWriter(transitionStream))
            {
                await writer.WriteAsync("""{ "transitions": [{ "transitionId": "stale" }] }""");
            }

            var incarnationEntry = archive.CreateEntry("game_state/control/incarnation_trigger.json");
            await using (var incarnationStream = incarnationEntry.Open())
            await using (var writer = new StreamWriter(incarnationStream))
            {
                await writer.WriteAsync("""{ "triggeredAtTurn": 42 }""");
            }

            var ascensionEntry = archive.CreateEntry("game_state/control/ascension.json");
            await using (var ascensionStream = ascensionEntry.Open())
            await using (var writer = new StreamWriter(ascensionStream))
            {
                await writer.WriteAsync("""{ "triggeredAtTurn": 43 }""");
            }

            await WriteRequiredResourceRootsAsync(archive);
        }

        Assert.True(await _service.LoadGameAsync(legacyZip));
        Assert.False(_fs.FileExists("game_state/control/life_transitions.json"));
        Assert.False(_fs.FileExists("game_state/control/incarnation_trigger.json"));
        Assert.False(_fs.FileExists("game_state/control/ascension.json"));
    }

    private static void AssertEntryLimitBoundary(
        string path,
        long exactLength)
    {
        SaveLoadService.ValidateTrustedArchiveBudget(
            [
                new SaveLoadService.SaveArchiveEntryDescriptor(
                    path,
                    IsDirectory: false,
                    Length: exactLength,
                    CompressedLength: exactLength)
            ]);
        Assert.Throws<InvalidDataException>(() =>
            SaveLoadService.ValidateTrustedArchiveBudget(
                [
                    new SaveLoadService.SaveArchiveEntryDescriptor(
                        path,
                        IsDirectory: false,
                        Length: exactLength + 1,
                        CompressedLength: exactLength + 1)
                ]));
    }

    private static async Task CreateBudgetAttackArchiveAsync(
        string archivePath,
        string attack)
    {
        var budget = SaveLoadService.TrustedArchiveBudget;
        using var archive = ZipFile.Open(
            archivePath,
            ZipArchiveMode.Create);
        switch (attack)
        {
            case "manifest-malformed":
                // The former arbitrary manifest-size quota is gone. A
                // malformed actual manifest is still refused independently
                // of its size after the required canonical roots are present.
                await WriteLegacySoulStateAsync(archive);
                await WriteArchiveEntryAsync(archive, "save_manifest.json", "{");
                break;

            case "soul-state-malformed":
                await WriteArchiveEntryAsync(archive, "game_state/meta/soul_state.json", "{");
                break;

            case "aggregate-expanded":
                const long aggregateMemberLength = 1024L * 1024;
                var entryCount = checked((int)(
                    budget.MaxTotalExpandedBytes /
                    aggregateMemberLength + 1));
                for (var index = 0; index < entryCount; index++)
                {
                    await WriteRepeatedArchiveBytesAsync(
                        archive,
                        $"game_state/world/aggregate-{index:D3}.bin",
                        aggregateMemberLength);
                }

                break;

            case "alternate-data-stream":
                await WriteRepeatedArchiveBytesAsync(
                    archive,
                    "game_state/world/state.json:foreign",
                    1);
                break;

            default:
                throw new ArgumentOutOfRangeException(
                    nameof(attack),
                    attack,
                    "Unknown archive-budget attack fixture.");
        }
    }

    private static async Task WriteRepeatedArchiveBytesAsync(
        ZipArchive archive,
        string path,
        long length)
    {
        var entry = archive.CreateEntry(
            path,
            CompressionLevel.Optimal);
        await using var stream = entry.Open();
        var buffer = new byte[64 * 1024];
        long written = 0;
        while (written < length)
        {
            var count = checked((int)Math.Min(
                buffer.LongLength,
                length - written));
            await stream.WriteAsync(buffer.AsMemory(0, count));
            written += count;
        }
    }

    private static async Task WritePaddedSaveMetadataAsync(
        ZipArchive archive,
        long length)
    {
        var entry = archive.CreateEntry(
            "save_metadata.json",
            CompressionLevel.Optimal);
        await using var stream = entry.Open();
        var prefix = Encoding.UTF8.GetBytes(
            """{"saveName":"valid-but-oversized"}""");
        if (length < prefix.LongLength)
            throw new ArgumentOutOfRangeException(nameof(length));

        await stream.WriteAsync(prefix);
        var padding = new byte[64 * 1024];
        Array.Fill(padding, (byte)' ');
        var written = prefix.LongLength;
        while (written < length)
        {
            var count = checked((int)Math.Min(
                padding.LongLength,
                length - written));
            await stream.WriteAsync(padding.AsMemory(0, count));
            written += count;
        }
    }

    private static string[] CaptureSessionSnapshot(string sessionRoot) =>
        Directory
            .EnumerateFiles(
                sessionRoot,
                "*",
                SearchOption.AllDirectories)
            .Select(path =>
                $"{Path.GetRelativePath(sessionRoot, path).Replace('\\', '/')}:" +
                Convert.ToHexString(
                    SHA256.HashData(File.ReadAllBytes(path))))
            .Order(StringComparer.Ordinal)
            .ToArray();

    private static void CreateDirectoryJunction(string junctionPath, string targetPath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(junctionPath)!);
        using var process = Process.Start(new ProcessStartInfo
        {
            FileName = "cmd.exe",
            UseShellExecute = false,
            CreateNoWindow = true,
            Arguments = $"/d /c mklink /J \"{junctionPath}\" \"{targetPath}\""
        });
        if (process == null)
            throw new InvalidOperationException("Failed to start junction helper.");
        process.WaitForExit();
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"Failed to create test junction: exit code {process.ExitCode}.");
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_rootPath))
                Directory.Delete(_rootPath, recursive: true);
        }
        catch
        {
            // ignore temp cleanup failures
        }
    }

    private static async Task WriteArchiveEntryAsync(ZipArchive archive, string path, string content)
    {
        var entry = archive.CreateEntry(path);
        await using var stream = entry.Open();
        await using var writer = new StreamWriter(stream);
        await writer.WriteAsync(content);
    }

    private static async Task WriteLegacySoulStateAsync(ZipArchive archive)
    {
        await WriteArchiveEntryAsync(
            archive,
            "game_state/meta/soul_state.json",
            """
            {
              "soulName": "Наследуемая Душа",
              "currentRealm": "Mortal World",
              "currentIncarnation": 1
            }
            """);
        await WriteRequiredResourceRootsAsync(archive);
    }

    private static async Task WriteRequiredResourceRootsAsync(ZipArchive archive)
    {
        var bootstrap = ResourceBootstrapStateBuilder.BuildPristine();
        await WriteArchiveEntryAsync(
            archive,
            ResourceMaterializationContract.DefinitionsPath,
            bootstrap.Definitions!.ToCanonicalJson());
        await WriteArchiveEntryAsync(
            archive,
            ResourceMaterializationContract.StatePath,
            bootstrap.State!.ToCanonicalJson());
        await WriteArchiveEntryAsync(
            archive,
            ResourceMaterializationContract.HistoryPath,
            bootstrap.History!.ToCanonicalJson());
        await WriteArchiveEntryAsync(
            archive,
            CanonicalResourceOwnerAuthorityComposer.AuthorityPath,
            "{\"schemaVersion\":1,\"historicalOwners\":[],\"capacityDrafts\":[]}");
    }

    private static (string Definitions, string State, string History)
        CreateUnknownOwnerResourceRoots()
    {
        var bootstrap = ResourceBootstrapStateBuilder.BuildMortalPlayer(
            incarnationNumber: 3,
            turn: 42,
            permanentStrength: 10,
            permanentConstitution: 20,
            permanentIntelligence: 30,
            permanentWisdom: 40,
            permanentFaith: 50);
        Assert.True(bootstrap.IsValid, string.Join(Environment.NewLine, bootstrap.Issues));
        var state = JsonNode.Parse(bootstrap.State!.ToCanonicalJson())!.AsObject();
        var history = JsonNode.Parse(bootstrap.History!.ToCanonicalJson())!.AsObject();
        foreach (var entry in state["entries"]!.AsArray())
            entry!["resourceOwnerId"] = "player_forged";
        foreach (var transition in history["entries"]!.AsArray())
            transition!["coordinate"]!["resourceOwnerId"] = "player_forged";
        return (
            bootstrap.Definitions!.ToCanonicalJson(),
            state.ToJsonString(),
            history.ToJsonString());
    }

    private static async Task WriteStalePlayerSoulProfileArchiveAsync(
        ZipArchive archive)
    {
        var soulState = JsonNode.Parse(
            """
            {
              "soulName": "Пепельная Искра",
              "currentRealm": "Chaos Sea",
              "currentIncarnation": 7,
              "inkFeathers": { "current": 0, "total": 0 },
              "enlightenment": { "experience": 0, "level": 0 },
              "afterlifeCombatProfile": {
                "spiritFocusTier": 0,
                "artTiers": { "guard": 0, "recover_spiritual_power": 0 }
              }
            }
            """)!.AsObject();
        var profiles = JsonNode.Parse(
            """
            {
              "schemaVersion": 1,
              "profiles": [
                {
                  "actorType": "player_soul",
                  "actorId": "player_soul",
                  "displayName": "Пепельная Искра",
                  "realm": "Chaos Sea",
                  "currencies": { "inkFeathers": 4, "lightSparks": 0 },
                  "progression": {
                    "enlightenment": { "experience": 0, "tier": 0 },
                    "radiance": { "experience": 0, "tier": 0 }
                  },
                  "standardArts": {
                    "guard": 1,
                    "recover_spiritual_power": 1
                  },
                  "progressionStrategy": {
                    "strategyId": "strategy_player",
                    "priorityOrder": [ "guard" ],
                    "lastAutoProgressionCycleKey": "chaos:14"
                  },
                  "progressionLedger": []
                }
              ]
            }
            """)!.AsObject();
        var bootstrap = ResourceBootstrapStateBuilder.BuildPristine();
        Assert.True(
            bootstrap.IsValid,
            string.Join(Environment.NewLine, bootstrap.Issues));
        var plan = await CanonicalResourceQuartetTransaction.ComposeExplicitBootstrapAsync(
            bootstrap.Definitions!,
            bootstrap.State!,
            bootstrap.History!,
            new AfterlifeOwnerResourceAcceptedState(
                Profiles: profiles,
                SoulState: soulState),
            static _ => Task.FromResult<string?>(null));
        Assert.True(plan.IsValid, string.Join(Environment.NewLine, plan.Issues));

        await WriteArchiveEntryAsync(
            archive,
            "game_state/meta/soul_state.json",
            plan.OwnerAfterImages["game_state/meta/soul_state.json"].ToJsonString());
        await WriteArchiveEntryAsync(
            archive,
            AfterlifeEntityProfileState.StatePath,
            plan.OwnerAfterImages[AfterlifeEntityProfileState.StatePath].ToJsonString());
        await WriteArchiveEntryAsync(
            archive,
            ResourceMaterializationContract.DefinitionsPath,
            plan.Definitions.ToCanonicalJson());
        await WriteArchiveEntryAsync(
            archive,
            ResourceMaterializationContract.StatePath,
            plan.StateAfterImage!.ToCanonicalJson());
        await WriteArchiveEntryAsync(
            archive,
            ResourceMaterializationContract.HistoryPath,
            plan.HistoryAfterImage!.ToCanonicalJson());
        await WriteArchiveEntryAsync(
            archive,
            CanonicalResourceOwnerAuthorityComposer.AuthorityPath,
            plan.CanonicalAuthorityJson!);
    }

    private static async Task WriteManifestedArchiveAsync(
        string archivePath,
        IReadOnlyDictionary<string, string> payloads)
    {
        using var archive = ZipFile.Open(archivePath, ZipArchiveMode.Create);
        var manifestEntries = new List<object>();
        foreach (var (path, content) in payloads)
        {
            var bytes = Encoding.UTF8.GetBytes(content);
            var entry = archive.CreateEntry(path);
            await using (var stream = entry.Open())
                await stream.WriteAsync(bytes);
            manifestEntries.Add(new
            {
                path,
                length = bytes.LongLength,
                sha256 = Convert.ToHexString(SHA256.HashData(bytes))
            });
        }

        await WriteArchiveEntryAsync(
            archive,
            "save_manifest.json",
            JsonSerializer.Serialize(
                new
                {
                    schemaVersion = 1,
                    algorithm = "SHA-256",
                    entries = manifestEntries
                }));
    }

}
