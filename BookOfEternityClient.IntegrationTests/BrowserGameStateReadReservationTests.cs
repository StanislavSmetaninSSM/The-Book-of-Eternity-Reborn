using System.Text.Json;
using BookOfEternityClient.Configuration;
using BookOfEternityClient.Core;
using BookOfEternityClient.Models;
using BookOfEternityClient.Services;
using BookOfEternityClient.Services.GmRuntime;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using Xunit.Abstractions;

namespace BookOfEternityClient.Tests;

/// <summary>Actual browser originals; the manual reservation is an independent equal-work control.</summary>
public sealed class BrowserGameStateReadReservationTests(ITestOutputHelper output)
{
    [Fact]
    public async Task BrowserTurnAutosavePreparationDoesNotRepeatFullProofPerArchiveMember()
    {
        async Task<(int Verifications, int ManifestEntries)> ObserveAsync(int loreCount)
        {
            await using var fixture = await Fixture.CreateAsync(saveSourceFileCount: loreCount);
            int verifications = 0, manifestEntries = 0;
            await fixture.WithOriginalAsync(async manifest =>
            {
                var before = fixture.Tree();
                await using var lease = await fixture.Files.AcquireCanonicalWriteLeaseAsync();
                var rollback = new TurnAutosaveRollbackScope(
                    fixture.Files.ReadLocalGenerationSnapshot(lease).Binding.Id,
                    manifest.RollbackBackups.Values.ToArray());
                fixture.Arm();
                try
                {
                    await using var candidate = await fixture.Runtime.SaveLoad.PrepareSaveArchiveAsync(
                        lease, "browser-source-test", "Original held autosave fixture",
                        "saves/autosaves", turnNumber: 1, rollbackScope: rollback);
                    var change = candidate.Admit(fixture.Files, lease);
                    Assert.True(change.After.Exists);
                    using var source = change.After.OpenRead();
                    using var archive = new System.IO.Compression.ZipArchive(source,
                        System.IO.Compression.ZipArchiveMode.Read);
                    var inventoryEntry = Assert.IsType<System.IO.Compression.ZipArchiveEntry>(
                        archive.GetEntry("save_manifest.json"));
                    using var inventoryStream = inventoryEntry.Open();
                    using var inventory = await JsonDocument.ParseAsync(inventoryStream);
                    var entries = inventory.RootElement.GetProperty("entries").EnumerateArray().ToArray();
                    manifestEntries = entries.Length;
                    Assert.Equal(entries.Length + 1, archive.Entries.Count);
                    foreach (var member in entries)
                    {
                        var path = member.GetProperty("path").GetString()!;
                        var entry = Assert.IsType<System.IO.Compression.ZipArchiveEntry>(archive.GetEntry(path));
                        using var bytes = entry.Open();
                        using var copy = new MemoryStream();
                        await bytes.CopyToAsync(copy);
                        Assert.Equal(member.GetProperty("length").GetInt64(), copy.Length);
                        Assert.Equal(member.GetProperty("sha256").GetString(),
                            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(copy.ToArray())));
                    }
                    for (var i = 0; i < loreCount; i++)
                    {
                        var relative = $"lore/fixture/part-{i:D2}.txt";
                        var entry = Assert.IsType<System.IO.Compression.ZipArchiveEntry>(archive.GetEntry(relative));
                        using var content = entry.Open();
                        using var copy = new MemoryStream();
                        await content.CopyToAsync(copy);
                        Assert.Equal(File.ReadAllBytes(fixture.Files.ResolvePath(relative)), copy.ToArray());
                    }
                    Assert.False(File.Exists(fixture.Files.ResolvePath(candidate.DestinationRelativePath)));
                }
                finally
                {
                    verifications = fixture.PhysicalVerifications;
                    fixture.Disarm();
                }
                Assert.Equal(before, fixture.Tree());
            });
            return (verifications, manifestEntries);
        }
        var small = await ObserveAsync(2);
        var large = await ObserveAsync(14);
        output.WriteLine($"small={small}, large={large}");
        Assert.Equal(12, large.ManifestEntries - small.ManifestEntries);
        Assert.True(small.Verifications > 0 && large.Verifications > 0);
        Assert.True(large.Verifications <= small.Verifications + 2,
            $"Repeated full proof per archive member: small={small.Verifications}, large={large.Verifications}.");
    }

    [Fact]
    public async Task BrowserAutosaveSourceScopePreservesOrdinaryArchiveBytesAndFallback()
    {
        await using var fixture = await Fixture.CreateAsync(saveSourceFileCount: 6);
        await fixture.WithOriginalAsync(async manifest =>
        {
            var before = fixture.Tree();
            await using var lease = await fixture.Files.AcquireCanonicalWriteLeaseAsync();
            var generation = fixture.Files.ReadLocalGenerationSnapshot(lease).Binding;
            var rollback = new TurnAutosaveRollbackScope(generation.Id, manifest.RollbackBackups.Values.ToArray());
            async Task<(string[] Members, int Verifications)> Capture(bool enabled)
            {
                fixture.Files.BrowserSaveArchiveSourceReadReuseEnabled = enabled;
                fixture.Arm();
                try
                {
                    await using var candidate = await fixture.Runtime.SaveLoad.PrepareSaveArchiveAsync(
                        lease, "same-archive", "same snapshot", "saves/autosaves", 1, rollback);
                    using var source = candidate.Admit(fixture.Files, lease).After.OpenRead();
                    using var archive = new System.IO.Compression.ZipArchive(source, System.IO.Compression.ZipArchiveMode.Read);
                    var members = new List<string>();
                    foreach (var entry in archive.Entries.Where(e =>
                        e.FullName is not ("save_metadata.json" or "save_manifest.json")))
                    {
                        using var content = entry.Open();
                        using var bytes = new MemoryStream();
                        await content.CopyToAsync(bytes);
                        members.Add(entry.FullName + ":" + Convert.ToBase64String(bytes.ToArray()));
                    }
                    return (members.OrderBy(p => p, StringComparer.Ordinal).ToArray(), fixture.PhysicalVerifications);
                }
                finally
                {
                    fixture.Disarm();
                    fixture.Files.BrowserSaveArchiveSourceReadReuseEnabled = true;
                }
            }
            var optimized = await Capture(true);
            var ordinary = await Capture(false);
            Assert.Equal(ordinary.Members, optimized.Members);
            Assert.True(optimized.Verifications < ordinary.Verifications,
                $"No proof reduction: optimized={optimized.Verifications}, ordinary={ordinary.Verifications}");
            Assert.Equal(before, fixture.Tree());
            output.WriteLine($"optimized={optimized.Verifications}, ordinary={ordinary.Verifications}");
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BrowserAutosaveSourceScopeRefusesNewPublicationDebtWithoutRecovery(bool legacy)
    {
        await using var fixture = await Fixture.CreateAsync(saveSourceFileCount: 2);
        await fixture.WithOriginalAsync(async _ =>
        {
            var before = fixture.Tree();
            await using var lease = await fixture.Files.AcquireCanonicalWriteLeaseAsync();
            var generation = fixture.Files.ReadLocalGenerationSnapshot(lease).Binding;
            using var scope = Assert.IsType<FileSystemManager.SaveArchiveSourceReadScope>(
                fixture.Files.BeginBrowserSaveArchiveSourceRead(lease, generation));
            // Reach and complete an ordinary member before introducing the
            // new evidence. The real original remains continuously held.
            await using (var source = Assert.IsType<FileSystemManager.OrdinaryReadFile>(
                await scope.OpenAsync("lore/fixture/part-00.txt")))
            {
                using var bytes = new MemoryStream();
                await source.Stream.CopyToAsync(bytes);
                source.Complete();
                Assert.Equal(File.ReadAllBytes(fixture.Files.ResolvePath("lore/fixture/part-00.txt")), bytes.ToArray());
            }
            var root = legacy ? fixture.Files.PhysicalPublicationTransactionsRootPath :
                Path.Combine(fixture.Files.RuntimeRootPath, "trusted-local-publication-v1");
            Directory.CreateDirectory(root);
            var evidence = Path.Combine(root, "test-new-evidence");
            Assert.False(File.Exists(evidence));
            var exact = System.Text.Encoding.UTF8.GetBytes("retained new evidence");
            File.WriteAllBytes(evidence, exact);
            try
            {
                if (legacy) Assert.Throws<InvalidDataException>(scope.Complete);
                else Assert.Throws<CoordinatedStatePublicationUncertainException>(scope.Complete);
                Assert.Equal(exact, File.ReadAllBytes(evidence));
                Assert.Equal(before, fixture.Tree());
            }
            finally { File.Delete(evidence); }
        });
    }

    [Fact]
    public async Task BrowserAutosaveSourceScopeWaitsForIndependentOccupiedMember()
    {
        Assert.True(OperatingSystem.IsLinux());
        await using var fixture = await Fixture.CreateAsync(saveSourceFileCount: 2);
        await fixture.WithOriginalAsync(async _ =>
        {
            var before = fixture.Tree();
            await using var lease = await fixture.Files.AcquireCanonicalWriteLeaseAsync();
            var generation = fixture.Files.ReadLocalGenerationSnapshot(lease).Binding;
            using var scope = Assert.IsType<FileSystemManager.SaveArchiveSourceReadScope>(
                fixture.Files.BeginBrowserSaveArchiveSourceRead(lease, generation));
            const string relative = "lore/fixture/part-00.txt";
            var path = fixture.Files.ResolvePath(relative);
            var exact = File.ReadAllBytes(path);
            var identity = TrustedLocalFileScope.ProbeWithIdentity(path).Identity;
            Assert.NotNull(identity);
            var start = new System.Diagnostics.ProcessStartInfo("python3")
            {
                UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true
            };
            start.ArgumentList.Add("-c");
            start.ArgumentList.Add("import fcntl,sys,time\nwith open(sys.argv[1],'rb+') as f:\n fcntl.flock(f.fileno(),fcntl.LOCK_EX)\n print('ready',flush=True)\n time.sleep(5)\n");
            start.ArgumentList.Add(path);
            using var holder = System.Diagnostics.Process.Start(start)!;
            try
            {
                Assert.Equal("ready", await holder.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)));
                Assert.True(OrdinaryContentionWait.IsSharingFailure(Assert.Throws<IOException>(() =>
                {
                    using var refused = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                })));
                var timer = System.Diagnostics.Stopwatch.StartNew();
                await using (var source = Assert.IsType<FileSystemManager.OrdinaryReadFile>(await scope.OpenAsync(relative)))
                {
                    scope.RequireCurrent();
                    using var bytes = new MemoryStream();
                    await source.Stream.CopyToAsync(bytes);
                    source.Complete();
                    scope.RequireCurrent();
                    Assert.Equal(exact, bytes.ToArray());
                }
                Assert.True(holder.HasExited, "Ordinary archive reader returned before the independent holder released.");
                Assert.True(timer.Elapsed >= TimeSpan.FromSeconds(4));
                Assert.Equal(0, holder.ExitCode);
                Assert.Equal(identity, TrustedLocalFileScope.ProbeWithIdentity(path).Identity);
                scope.Complete();
                Assert.Equal(before, fixture.Tree());
                output.WriteLine($"Independent holder PID {holder.Id}, source seconds {timer.Elapsed.TotalSeconds:F3}");
            }
            finally
            {
                if (!holder.HasExited) holder.Kill(entireProcessTree: true);
                await holder.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BrowserAutosaveSourceScopeRefusesDisplacedOccupiedMember(bool replace)
    {
        Assert.True(OperatingSystem.IsLinux());
        await using var fixture = await Fixture.CreateAsync(saveSourceFileCount: 2);
        await fixture.WithOriginalAsync(async _ =>
        {
            var before = fixture.Tree();
            await using var lease = await fixture.Files.AcquireCanonicalWriteLeaseAsync();
            var generation = fixture.Files.ReadLocalGenerationSnapshot(lease).Binding;
            using var scope = Assert.IsType<FileSystemManager.SaveArchiveSourceReadScope>(
                fixture.Files.BeginBrowserSaveArchiveSourceRead(lease, generation));
            const string relative = "lore/fixture/part-00.txt";
            var path = fixture.Files.ResolvePath(relative);
            var displaced = path + ".occupied-archive-original";
            Assert.False(File.Exists(displaced));
            var exact = File.ReadAllBytes(path);
            var identity = TrustedLocalFileScope.ProbeWithIdentity(path).Identity;
            Assert.NotNull(identity);
            var start = new System.Diagnostics.ProcessStartInfo("python3")
            {
                UseShellExecute = false, RedirectStandardInput = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            start.ArgumentList.Add("-c");
            start.ArgumentList.Add("import fcntl,os,sys\np=sys.argv[1]\nwith open(p,'rb+') as f:\n fcntl.flock(f.fileno(),fcntl.LOCK_EX)\n data=f.read()\n print('ready',flush=True)\n assert sys.stdin.readline().strip()=='displace'\n os.rename(p,sys.argv[2])\n if sys.argv[3]=='replace':\n  with open(p,'xb') as replacement: replacement.write(data)\n print('displaced',flush=True)\n");
            start.ArgumentList.Add(path);
            start.ArgumentList.Add(displaced);
            start.ArgumentList.Add(replace ? "replace" : "missing");
            using var holder = System.Diagnostics.Process.Start(start)!;
            Task<FileSystemManager.OrdinaryReadFile?>? pending = null;
            try
            {
                Assert.Equal("ready", await holder.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)));
                // OpenAsync runs synchronously through the first actual
                // constructor attempt until the exact sharing delay. Do not
                // replace the name until that attempt is observed pending.
                pending = scope.OpenAsync(relative);
                Assert.False(pending.IsCompleted);
                await holder.StandardInput.WriteLineAsync("displace");
                await holder.StandardInput.FlushAsync();
                Assert.Equal("displaced", await holder.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)));
                await holder.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
                var failure = await Assert.ThrowsAsync<InvalidDataException>(async () => await pending);
                Assert.Contains("occupied original", failure.Message, StringComparison.OrdinalIgnoreCase);
                Assert.Equal(0, holder.ExitCode);
                Assert.Equal(exact, File.ReadAllBytes(displaced));
                Assert.Equal(identity, TrustedLocalFileScope.ProbeWithIdentity(displaced).Identity);
                if (replace)
                {
                    Assert.Equal(exact, File.ReadAllBytes(path));
                    Assert.NotEqual(identity, TrustedLocalFileScope.ProbeWithIdentity(path).Identity);
                    File.Delete(path);
                }
                else Assert.False(File.Exists(path));
                File.Move(displaced, path);
                Assert.Equal(identity, TrustedLocalFileScope.ProbeWithIdentity(path).Identity);
                Assert.Equal(before, fixture.Tree());
            }
            finally
            {
                if (!holder.HasExited) holder.Kill(entireProcessTree: true);
                await holder.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
                if (pending != null && !pending.IsCompleted)
                    try { await pending.WaitAsync(TimeSpan.FromSeconds(10)); } catch { }
                if (pending?.Status == TaskStatus.RanToCompletion && pending.Result is { } unexpected)
                {
                    unexpected.Abandon();
                    await unexpected.DisposeAsync();
                }
                if (File.Exists(displaced))
                {
                    if (File.Exists(path)) File.Delete(path);
                    File.Move(displaced, path);
                }
            }
        });
    }

    [Fact]
    public async Task BrowserAutosaveSourceScopeKeepsMutableSourceHookOnOriginalRoute()
    {
        await using var fixture = await Fixture.CreateAsync(initialReadScheduling: true, saveSourceFileCount: 2);
        await fixture.WithOriginalAsync(async manifest =>
        {
            var before = fixture.Tree();
            await using var lease = await fixture.Files.AcquireCanonicalWriteLeaseAsync();
            var generation = fixture.Files.ReadLocalGenerationSnapshot(lease).Binding;
            Assert.Null(fixture.Files.BeginBrowserSaveArchiveSourceRead(lease, generation));
            fixture.Arm();
            try
            {
                var rollback = new TurnAutosaveRollbackScope(generation.Id, manifest.RollbackBackups.Values.ToArray());
                await using var archive = await fixture.Runtime.SaveLoad.PrepareSaveArchiveAsync(
                    lease, "mutable-source", "original route", "saves/autosaves", 1, rollback);
                Assert.True(archive.Admit(fixture.Files, lease).After.Exists);
                Assert.True(fixture.PhysicalVerifications > 4);
            }
            finally { fixture.Disarm(); }
            Assert.Equal(before, fixture.Tree());
        });
    }

    [Fact]
    public async Task CompletedLocationComparisonCannotEnterActualBrowserOriginal()
    {
        var published = await MortalLivingWorldPublicationTests.PublishLocationComparisonFixtureAsync();
        await using var publishedContext = published.Context;
        await using var fixture = await Fixture.CreateAsync();
        await fixture.WithOriginalAsync(async manifest =>
        {
            var validator = new ValidationService(fixture.Files, NullLogger<ValidationService>.Instance);
            using var snapshot = validator.UsePrevalidatedPendingTurnSnapshotScope(manifest);
            var selection = new GameStateValidationSelection(GameStateValidationPhase.CrossReferences);
            var before = await validator.ValidateGameStateAsync(selection);
            var refusal = Assert.Throws<InvalidOperationException>(() =>
            { _ = validator.ValidateCompletedLocationStateAsync(published.Result, selection); });
            Assert.Equal("Completed location comparison is ordinary state validation only.", refusal.Message);
            var after = await validator.ValidateGameStateAsync(selection);
            Assert.Equal(before.Select(issue => (issue.Code, issue.FilePath, issue.Message)),
                after.Select(issue => (issue.Code, issue.FilePath, issue.Message)));
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task RequiredFieldsRequiresOnePhaseReadReservation(bool controlFirst, bool missingMoney)
    {
        const string playerPath = "game_state/core/player_status.json";
        await using var fixture = await Fixture.CreateAsync(actorSource: true, saveSourceFileCount: 1);
        await fixture.WithOriginalAsync(async manifest =>
        {
            Assert.Contains(playerPath, manifest.Files.Keys);
            Assert.Contains(ResourceMaterializationContract.StatePath, manifest.Files.Keys);
            if (missingMoney)
                File.WriteAllText(fixture.Files.ResolvePath(playerPath), """{"currentCondition":"healthy"}""");
            var before = fixture.Tree();
            Observation subject, control;
            if (controlFirst)
            {
                control = await fixture.ValidateAsync(manifest, GameStateValidationPhase.RequiredFields, reserved: true);
                subject = await fixture.ValidateAsync(manifest, GameStateValidationPhase.RequiredFields, reserved: false);
            }
            else
            {
                subject = await fixture.ValidateAsync(manifest, GameStateValidationPhase.RequiredFields, reserved: false);
                control = await fixture.ValidateAsync(manifest, GameStateValidationPhase.RequiredFields, reserved: true);
            }
            Assert.Equal(before, fixture.Tree());
            Assert.Equal(control.OrderedIssues, subject.OrderedIssues);
            Assert.Equal(missingMoney, subject.OrderedIssues.Contains("missing_required_top_level_field", StringComparison.Ordinal));
            Assert.Contains(playerPath, subject.SourceReads);
            Assert.Contains(ResourceMaterializationContract.DefinitionsPath, subject.SourceReads);
            Assert.Contains(ResourceMaterializationContract.StatePath, subject.SourceReads);
            Assert.Contains(ResourceMaterializationContract.HistoryPath, subject.SourceReads);
            Assert.Equal(control.SourceReads, subject.SourceReads);
            Assert.True(subject.PhysicalVerifications > 0 && control.PhysicalVerifications > 0);
            Assert.Null(fixture.Files.BorrowWorldValidationRead());
            output.WriteLine(JsonSerializer.Serialize(new { controlFirst, missingMoney, Subject = subject, Control = control }));
            Assert.True(subject.PhysicalVerifications <= control.PhysicalVerifications,
                $"RequiredFields repeated full proof: subject={subject.PhysicalVerifications}, control={control.PhysicalVerifications}.");
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task UpstreamRawReadPrefixPreservesIssuesAndFreshFallback(bool reservedFirst, bool mutableHook)
    {
        await using var fixture = await Fixture.CreateAsync(actorSource: true, mutableMetaReadset: mutableHook);
        await fixture.WithOriginalAsync(async manifest =>
        {
            // A malformed candidate cannot be normalized away or accepted by
            // the grouped read. It is deliberately present before either arm.
            File.WriteAllText(fixture.Files.ResolvePath("game_state/npcs/npc_activities.json"),
                "{\"NPCActivityUpdates\":[{}]}");
            var before = fixture.Tree();
            using var snapshot = fixture.Runtime.ValidationService.UsePrevalidatedPendingTurnSnapshotScope(manifest);
            async Task<(string Issues, int Proofs, string[] Reads)> Observe(bool reserve)
            {
                fixture.Arm();
                try
                {
                    var issues = await fixture.Runtime.Engine.CollectAcceptedTurnUpstreamRawReadPrefixAsync(reserve);
                    return (JsonSerializer.Serialize(issues), fixture.PhysicalVerifications,
                        fixture.ObservedReads.OrderBy(path => path, StringComparer.Ordinal).ToArray());
                }
                finally { fixture.Disarm(); }
            }
            var first = await Observe(reservedFirst);
            var second = await Observe(!reservedFirst);
            var reserved = reservedFirst ? first : second;
            var scalar = reservedFirst ? second : first;
            Assert.Equal(scalar.Issues, reserved.Issues);
            Assert.Contains("npc_activity_update_missing_payload", reserved.Issues, StringComparison.Ordinal);
            Assert.Equal(scalar.Reads, reserved.Reads);
            Assert.Equal(before, fixture.Tree());
            Assert.Null(fixture.Files.BorrowWorldValidationRead());
            output.WriteLine(JsonSerializer.Serialize(new { reservedFirst, mutableHook, Reserved = reserved.Proofs, Scalar = scalar.Proofs }));
            if (mutableHook) Assert.Equal(scalar.Proofs, reserved.Proofs);
            else Assert.True(reserved.Proofs < scalar.Proofs,
                $"Upstream source prefix repeated proofs: {reserved.Proofs} vs {scalar.Proofs}.");
        });
    }

    [Fact]
    public async Task UpstreamRawReadPrefixSnapshotReservationBlocksWithdrawalAndRejectsIssuePublication()
    {
        await using var fixture = await Fixture.CreateAsync(actorSource: true);
        await fixture.WithOriginalAsync(manifest =>
        {
            var validator = fixture.Runtime.ValidationService;
            using var snapshot = validator.UsePrevalidatedPendingTurnSnapshotScope(manifest);
            using (var successful = Assert.IsType<ValidationService.UpstreamRawSourceValidationReservation>(
                validator.TryReserveUpstreamRawSourceValidation()))
            {
                successful.RequireCurrent();
                Assert.Throws<InvalidOperationException>(() => validator.TryReserveUpstreamRawSourceValidation());
                successful.Complete();
                Assert.Throws<IOException>(() => successful.RequireCurrent());
            }
            using (var scope = Assert.IsType<ValidationService.UpstreamRawSourceValidationReservation>(
                validator.TryReserveUpstreamRawSourceValidation()))
            {
                scope.RequireCurrent();
                Assert.Throws<InvalidOperationException>(() => validator.UsePrevalidatedPendingTurnSnapshotScope(null));
                scope.RequireCurrent(); // refused replacement does not alter the original DATA
                Assert.Throws<InvalidOperationException>(() => snapshot.Dispose());
                Assert.Throws<IOException>(() => scope.RequireCurrent());
                Assert.Throws<IOException>(() => scope.Complete());
            }
            snapshot.Dispose();
            Assert.Null(validator.TryReserveUpstreamRawSourceValidation());
            Assert.Null(fixture.Files.BorrowWorldValidationRead());
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task RequiredFieldsMutableReadHookKeepsFreshOriginalRoute()
    {
        await using var fixture = await Fixture.CreateAsync(actorSource: true, saveSourceFileCount: 1, mutableMetaReadset: true);
        Assert.False(fixture.Files.CanReuseCurrentSourceData);
        await fixture.WithOriginalAsync(async manifest =>
        {
            var before = fixture.Tree();
            var subject = await fixture.ValidateAsync(manifest, GameStateValidationPhase.RequiredFields, reserved: false);
            var control = await fixture.ValidateAsync(manifest, GameStateValidationPhase.RequiredFields, reserved: true);
            Assert.Equal(before, fixture.Tree());
            Assert.Equal(control.OrderedIssues, subject.OrderedIssues);
            Assert.Equal("[]", subject.OrderedIssues);
            Assert.Equal(control.SourceReads, subject.SourceReads);
            Assert.True(subject.PhysicalVerifications > control.PhysicalVerifications,
                $"Mutable callback unexpectedly reused a phase: subject={subject.PhysicalVerifications}, control={control.PhysicalVerifications}.");
            Assert.Null(fixture.Files.BorrowWorldValidationRead());
            output.WriteLine(JsonSerializer.Serialize(new { Subject = subject, Control = control }));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task CrossReferencesRequiresOnePhaseReadReservation(bool controlFirst) =>
        ComparePhaseAsync(GameStateValidationPhase.CrossReferences, controlFirst);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task MetaMiscRequiresOnePhaseReadReservation(bool controlFirst) =>
        ComparePhaseAsync(GameStateValidationPhase.MetaMiscStateFiles, controlFirst);

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(true, true, true)]
    public async Task ActorSourceBlockRequiresOneReadReservation(bool controlFirst, bool invalidCandidate, bool includeSkillsAndTraining)
    {
        const string playerPath = "game_state/core/player_status.json";
        const string npcPath = "game_state/npcs/npc_core.json";
        var phase = GameStateValidationPhase.PlayerStateFiles | GameStateValidationPhase.NpcStateFiles;
        if (includeSkillsAndTraining)
            phase |= GameStateValidationPhase.SkillContractConsistency | GameStateValidationPhase.TrainingShowcases;
        await using var fixture = await Fixture.CreateAsync(actorSource: true);
        await fixture.WithOriginalAsync(async manifest =>
        {
            Assert.Contains(playerPath, manifest.Files.Keys);
            Assert.Contains(npcPath, manifest.Files.Keys);
            if (invalidCandidate)
            {
                File.WriteAllText(fixture.Files.ResolvePath(playerPath), """{"currentCondition":"healthy","money":-5}""");
                File.WriteAllText(fixture.Files.ResolvePath(npcPath), """{"UpdateNPCs":"invalid"}""");
            }
            var before = fixture.Tree();
            Observation subject, control;
            if (controlFirst)
            {
                control = await fixture.ValidateAsync(manifest, phase, reserved: true);
                subject = await fixture.ValidateAsync(manifest, phase, reserved: false);
            }
            else
            {
                subject = await fixture.ValidateAsync(manifest, phase, reserved: false);
                control = await fixture.ValidateAsync(manifest, phase, reserved: true);
            }
            Assert.Equal(before, fixture.Tree());
            Assert.Equal(control.OrderedIssues, subject.OrderedIssues);
            Assert.Equal(control.SourceReads, subject.SourceReads);
            Assert.Contains(playerPath, subject.SourceReads);
            Assert.Contains(npcPath, subject.SourceReads);
            if (includeSkillsAndTraining)
            {
                Assert.Contains("game_state/player/skills_active.json", subject.SourceReads);
                Assert.Contains(TrainingRequestState.PendingRequestPath, subject.SourceReads);
            }
            if (invalidCandidate)
            {
                Assert.Contains(playerPath, subject.OrderedIssues, StringComparison.Ordinal);
                Assert.Contains(npcPath, subject.OrderedIssues, StringComparison.Ordinal);
            }
            Assert.True(subject.PhysicalVerifications > 0 && control.PhysicalVerifications > 0);
            Assert.Null(fixture.Files.BorrowWorldValidationRead());
            output.WriteLine(JsonSerializer.Serialize(new { controlFirst, invalidCandidate, includeSkillsAndTraining, Subject = subject, Control = control }));
            Assert.True(subject.PhysicalVerifications <= control.PhysicalVerifications,
                $"Missing closed actor-source block reservation: subject={subject.PhysicalVerifications}, control={control.PhysicalVerifications}.");
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ActorSourceBlockDisabledOrMutableReadRoutePreservesOrderedMixedValidation(bool mutableSourceHook)
    {
        var phase = GameStateValidationPhase.CrossReferences |
            GameStateValidationPhase.PlayerStateFiles | GameStateValidationPhase.NpcStateFiles |
            GameStateValidationPhase.SkillContractConsistency | GameStateValidationPhase.TrainingShowcases |
            GameStateValidationPhase.RealmSegregation;
        await using var fixture = await Fixture.CreateAsync(realmSource: true, actorSource: true,
            mutableMetaReadset: mutableSourceHook);
        await fixture.WithOriginalAsync(async manifest =>
        {
            var before = fixture.Tree();
            File.WriteAllText(fixture.Files.ResolvePath("game_state/core/player_status.json"),
                """{"currentCondition":"healthy","money":-5}""");
            var candidate = fixture.Tree();
            var enabled = await fixture.ValidateAsync(manifest, phase, reserved: false);
            fixture.Files.ActorGameStateSourceReadReuseEnabled = false;
            try
            {
                var disabled = await fixture.ValidateAsync(manifest, phase, reserved: false);
                Assert.Equal(enabled.OrderedIssues, disabled.OrderedIssues);
                Assert.Equal(enabled.SourceReads, disabled.SourceReads);
                Assert.Equal(candidate, fixture.Tree());
                Assert.NotEqual(before, candidate);
                Assert.Contains("faction_relation_unknown_target", enabled.OrderedIssues);
                Assert.Contains("game_state/core/player_status.json", enabled.OrderedIssues);
                Assert.Null(fixture.Files.BorrowWorldValidationRead());
                if (mutableSourceHook)
                    Assert.Equal(disabled.PhysicalVerifications, enabled.PhysicalVerifications);
                else
                    Assert.True(disabled.PhysicalVerifications > enabled.PhysicalVerifications);
                output.WriteLine(JsonSerializer.Serialize(new { mutableSourceHook, Enabled = enabled, Disabled = disabled }));
            }
            finally { fixture.Files.ActorGameStateSourceReadReuseEnabled = true; }
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task AcceptedMaterializationReadBlockRequiresOneReservation(bool controlFirst, bool unconsumedCommands)
    {
        var phase = GameStateValidationPhase.AcceptedTurnActorMaterializationCompleteness |
            GameStateValidationPhase.AcceptedTurnFactionMaterializationCompleteness |
            GameStateValidationPhase.AcceptedTurnLocationMaterializationCompleteness |
            GameStateValidationPhase.AcceptedTurnItemMaterializationCompleteness |
            GameStateValidationPhase.AcceptedTurnEffectMaterializationCompleteness |
            GameStateValidationPhase.AcceptedTurnWoundMaterializationCompleteness;
        await using var fixture = await Fixture.CreateAsync(actorSource: true, realmSource: true, materializationSource: true);
        await fixture.WithOriginalAsync(async manifest =>
        {
            Assert.Contains("game_state/npcs/npc_core.json", manifest.Files.Keys);
            Assert.Contains("game_state/inventory/items.json", manifest.Files.Keys);
            Assert.Contains("game_state/world/world_map.json", manifest.Files.Keys);
            if (unconsumedCommands)
            {
                foreach (var command in new[] { EffectAcceptedTurnPlan.CommandPath, AcceptedMechanicsPlan.WoundCommandPath })
                {
                    var path = fixture.Files.ResolvePath(command);
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    File.WriteAllText(path, "{}");
                }
            }
            var before = fixture.Tree();
            Observation subject, control;
            if (controlFirst)
            {
                control = await fixture.ValidateAsync(manifest, phase, reserved: true);
                subject = await fixture.ValidateAsync(manifest, phase, reserved: false);
            }
            else
            {
                subject = await fixture.ValidateAsync(manifest, phase, reserved: false);
                control = await fixture.ValidateAsync(manifest, phase, reserved: true);
            }
            Assert.Equal(before, fixture.Tree());
            Assert.Equal(control.OrderedIssues, subject.OrderedIssues);
            Assert.Equal(control.SourceReads, subject.SourceReads);
            Assert.Contains("game_state/npcs/npc_core.json", subject.SourceReads);
            Assert.Contains("game_state/factions/faction_core.json", subject.SourceReads);
            Assert.Contains("game_state/inventory/items.json", subject.SourceReads);
            Assert.Contains("game_state/world/world_map.json", subject.SourceReads);
            Assert.Equal(unconsumedCommands, subject.OrderedIssues.Contains("effect_materialization_command_not_consumed", StringComparison.Ordinal));
            Assert.Equal(unconsumedCommands, subject.OrderedIssues.Contains("wound_materialization_command_unconsumed", StringComparison.Ordinal));
            Assert.True(subject.PhysicalVerifications > 0 && control.PhysicalVerifications > 0);
            Assert.Null(fixture.Files.BorrowWorldValidationRead());
            output.WriteLine(JsonSerializer.Serialize(new { controlFirst, unconsumedCommands, Subject = subject, Control = control }));
            Assert.True(subject.PhysicalVerifications <= control.PhysicalVerifications,
                $"Missing closed accepted-materialization source reservation: subject={subject.PhysicalVerifications}, control={control.PhysicalVerifications}.");
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AcceptedMaterializationDisabledOrMutableReadRoutePreservesMixedValidation(bool mutableSourceHook)
    {
        var phase = GameStateValidationPhase.CrossReferences | GameStateValidationPhase.PlayerStateFiles |
            GameStateValidationPhase.NpcStateFiles | GameStateValidationPhase.RealmSegregation |
            GameStateValidationPhase.AcceptedTurnActorMaterializationCompleteness |
            GameStateValidationPhase.AcceptedTurnFactionMaterializationCompleteness |
            GameStateValidationPhase.AcceptedTurnLocationMaterializationCompleteness |
            GameStateValidationPhase.AcceptedTurnItemMaterializationCompleteness |
            GameStateValidationPhase.AcceptedTurnEffectMaterializationCompleteness |
            GameStateValidationPhase.AcceptedTurnWoundMaterializationCompleteness;
        await using var fixture = await Fixture.CreateAsync(actorSource: true, realmSource: true,
            materializationSource: true, mutableMetaReadset: mutableSourceHook);
        await fixture.WithOriginalAsync(async manifest =>
        {
            var command = fixture.Files.ResolvePath(EffectAcceptedTurnPlan.CommandPath);
            Directory.CreateDirectory(Path.GetDirectoryName(command)!);
            File.WriteAllText(command, "{}");
            var before = fixture.Tree();
            var enabled = await fixture.ValidateAsync(manifest, phase, reserved: false);
            fixture.Files.MaterializationGameStateSourceReadReuseEnabled = false;
            try
            {
                var disabled = await fixture.ValidateAsync(manifest, phase, reserved: false);
                Assert.Equal(enabled.OrderedIssues, disabled.OrderedIssues);
                Assert.Equal(enabled.SourceReads, disabled.SourceReads);
                Assert.Equal(before, fixture.Tree());
                Assert.Contains("effect_materialization_command_not_consumed", enabled.OrderedIssues);
                Assert.Contains("faction_relation_unknown_target", enabled.OrderedIssues);
                Assert.Null(fixture.Files.BorrowWorldValidationRead());
                if (mutableSourceHook)
                    Assert.Equal(disabled.PhysicalVerifications, enabled.PhysicalVerifications);
                else
                    Assert.True(disabled.PhysicalVerifications > enabled.PhysicalVerifications);
                output.WriteLine(JsonSerializer.Serialize(new { mutableSourceHook, Enabled = enabled, Disabled = disabled }));
            }
            finally { fixture.Files.MaterializationGameStateSourceReadReuseEnabled = true; }
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task RealmSegregationRequiresOnePhaseReadReservation(bool controlFirst, bool forbiddenChange)
    {
        const string guardianPath = "game_state/meta/guardians.json";
        await using var fixture = await Fixture.CreateAsync(realmSource: true);
        await fixture.WithOriginalAsync(async manifest =>
        {
            Assert.Contains(guardianPath, manifest.Files.Keys);
            if (forbiddenChange)
                File.WriteAllText(fixture.Files.ResolvePath(guardianPath), """{"guardians":[{"id":"foreign"}]}""");
            var before = fixture.Tree();
            Observation subject, control;
            if (controlFirst)
            {
                control = await fixture.ValidateAsync(manifest, GameStateValidationPhase.RealmSegregation, reserved: true);
                subject = await fixture.ValidateAsync(manifest, GameStateValidationPhase.RealmSegregation, reserved: false);
            }
            else
            {
                subject = await fixture.ValidateAsync(manifest, GameStateValidationPhase.RealmSegregation, reserved: false);
                control = await fixture.ValidateAsync(manifest, GameStateValidationPhase.RealmSegregation, reserved: true);
            }
            Assert.Equal(before, fixture.Tree());
            Assert.Equal(control.OrderedIssues, subject.OrderedIssues);
            Assert.Equal(forbiddenChange, subject.OrderedIssues.Contains("realm_segregation_violation", StringComparison.Ordinal));
            Assert.DoesNotContain("realm_segregation_missing_validated", subject.OrderedIssues);
            Assert.Contains("game_state/meta/soul_state.json", subject.SourceReads);
            Assert.Contains(guardianPath, subject.SourceReads);
            Assert.Equal(control.SourceReads, subject.SourceReads);
            Assert.True(subject.PhysicalVerifications > 0 && control.PhysicalVerifications > 0);
            Assert.Null(fixture.Files.BorrowWorldValidationRead());
            output.WriteLine(JsonSerializer.Serialize(new { controlFirst, forbiddenChange, Subject = subject, Control = control }));
            Assert.True(subject.PhysicalVerifications <= control.PhysicalVerifications,
                $"Missing RealmSegregation phase reservation: subject={subject.PhysicalVerifications}, control={control.PhysicalVerifications}.");
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task ClientOwnedControlFilesRequiresOnePhaseReadReservation(bool controlFirst, bool foreignStory)
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.WithOriginalAsync(async manifest =>
        {
            if (foreignStory)
            {
                var path = fixture.Files.ResolvePath("stories/foreign-gm.jsonl");
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, """{"test":"unauthorized new history"}""" + "\n");
            }
            var before = fixture.Tree();
            Observation subject, control;
            if (controlFirst)
            {
                control = await fixture.ValidateAsync(manifest, GameStateValidationPhase.ClientOwnedControlFiles, reserved: true);
                subject = await fixture.ValidateAsync(manifest, GameStateValidationPhase.ClientOwnedControlFiles, reserved: false);
            }
            else
            {
                subject = await fixture.ValidateAsync(manifest, GameStateValidationPhase.ClientOwnedControlFiles, reserved: false);
                control = await fixture.ValidateAsync(manifest, GameStateValidationPhase.ClientOwnedControlFiles, reserved: true);
            }
            Assert.Equal(before, fixture.Tree());
            Assert.Equal(control.OrderedIssues, subject.OrderedIssues);
            Assert.Equal(foreignStory, subject.OrderedIssues.Contains("client_owned_story_continuity_created_by_gm", StringComparison.Ordinal));
            Assert.DoesNotContain("client_owned_pending_snapshot_manifest_modified", subject.OrderedIssues);
            Assert.Contains(PendingTurnSnapshotAuthority.AuthorityPath, subject.SourceReads);
            Assert.Equal(control.SourceReads, subject.SourceReads);
            Assert.True(subject.PhysicalVerifications > 0 && control.PhysicalVerifications > 0);
            Assert.Null(fixture.Files.BorrowWorldValidationRead());
            output.WriteLine(JsonSerializer.Serialize(new { controlFirst, foreignStory, Subject = subject, Control = control }));
            Assert.True(subject.PhysicalVerifications <= control.PhysicalVerifications,
                $"Missing ClientOwnedControlFiles phase reservation: subject={subject.PhysicalVerifications}, control={control.PhysicalVerifications}.");
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BrowserControlSourceReservationDisabledPreservesOriginalRoute(bool clientOwned)
    {
        var phase = clientOwned ? GameStateValidationPhase.ClientOwnedControlFiles : GameStateValidationPhase.RealmSegregation;
        await using var fixture = await Fixture.CreateAsync(realmSource: !clientOwned);
        await fixture.WithOriginalAsync(async manifest =>
        {
            var before = fixture.Tree();
            var enabled = await fixture.ValidateAsync(manifest, phase, reserved: false);
            fixture.Files.ControlGameStateDataReuseEnabled = false;
            try
            {
                var disabled = await fixture.ValidateAsync(manifest, phase, reserved: false);
                Assert.Equal(enabled.OrderedIssues, disabled.OrderedIssues);
                Assert.Equal(enabled.SourceReads, disabled.SourceReads);
                Assert.Equal(before, fixture.Tree());
                Assert.Null(fixture.Files.BorrowWorldValidationRead());
                Assert.True(disabled.PhysicalVerifications > enabled.PhysicalVerifications);
                output.WriteLine(JsonSerializer.Serialize(new { phase, Enabled = enabled, Disabled = disabled }));
            }
            finally { fixture.Files.ControlGameStateDataReuseEnabled = true; }
        });
    }

    [Fact]
    public async Task BrowserOriginalRealmProofWaitsForIndependentSnapshotHolder()
    {
        Assert.True(OperatingSystem.IsLinux());
        await using var fixture = await Fixture.CreateAsync(realmSource: true);
        await fixture.WithOriginalAsync(async manifest =>
        {
            async Task<List<ValidationIssue>> Validate()
            {
                var validator = new ValidationService(fixture.Files, NullLogger<ValidationService>.Instance);
                using var originalData = validator.UsePrevalidatedPendingTurnSnapshotScope(manifest);
                return await validator.ValidateGameStateAsync(GameStateValidationPhase.RealmSegregation);
            }
            var expected = await Validate();
            var before = fixture.Tree();
            var path = fixture.Files.ResolvePath(manifest.Files["game_state/meta/soul_state.json"]);
            var identity = TrustedLocalFileScope.ProbeWithIdentity(path).Identity;
            Assert.NotNull(identity);
            var start = new System.Diagnostics.ProcessStartInfo("python3")
            {
                UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true
            };
            start.ArgumentList.Add("-c");
            start.ArgumentList.Add("import fcntl,sys,time\nwith open(sys.argv[1],'rb+') as f:\n fcntl.flock(f.fileno(),fcntl.LOCK_EX)\n print('ready',flush=True)\n time.sleep(5)\n");
            start.ArgumentList.Add(path);
            using var holder = System.Diagnostics.Process.Start(start)!;
            try
            {
                Assert.Equal("ready", await holder.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)));
                Assert.True(OrdinaryContentionWait.IsSharingFailure(Assert.ThrowsAny<IOException>(() =>
                {
                    using var competing = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                })));
                var started = System.Diagnostics.Stopwatch.StartNew();
                var actual = await Validate();
                Assert.True(holder.HasExited, "The validation escaped while the independent process still held the signed snapshot.");
                Assert.True(started.Elapsed >= TimeSpan.FromSeconds(4));
                Assert.Equal(0, holder.ExitCode);
                Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(actual));
                Assert.Equal(before, fixture.Tree());
                Assert.Equal(identity, TrustedLocalFileScope.ProbeWithIdentity(path).Identity);
                Assert.Null(fixture.Files.BorrowWorldValidationRead());
                output.WriteLine($"actual independent snapshot holder PID {holder.Id}, validator seconds {started.Elapsed.TotalSeconds:F3}");
            }
            finally
            {
                if (!holder.HasExited) holder.Kill(entireProcessTree: true);
                await holder.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            }
        });
    }

    private async Task ComparePhaseAsync(GameStateValidationPhase phase, bool controlFirst)
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.WithOriginalAsync(async manifest =>
        {
            var before = fixture.Tree();
            Observation subject, control;
            if (controlFirst)
            {
                control = await fixture.ValidateAsync(manifest, phase, reserved: true);
                subject = await fixture.ValidateAsync(manifest, phase, reserved: false);
            }
            else
            {
                subject = await fixture.ValidateAsync(manifest, phase, reserved: false);
                control = await fixture.ValidateAsync(manifest, phase, reserved: true);
            }
            Assert.Equal(before, fixture.Tree());
            Assert.Equal(subject.OrderedIssues, control.OrderedIssues);
            Assert.NotEmpty(subject.SourceReads);
            Assert.Equal(subject.SourceReads, control.SourceReads);
            Assert.True(subject.PhysicalVerifications > 0);
            Assert.True(control.PhysicalVerifications > 0);
            if (phase == GameStateValidationPhase.CrossReferences)
                Assert.Contains("faction_relation_unknown_target", subject.OrderedIssues);
            else
            {
                // Both arms must execute the nested flexible/strict pair AND its fresh end comparison.
                Assert.True(subject.SourceReads.Count(path => path == Fixture.MetaPath) >= 3);
                Assert.Contains("game_state/meta/soul_state.json", subject.SourceReads);
            }
            output.WriteLine(JsonSerializer.Serialize(new { phase, controlFirst, Subject = subject, Control = control }));
            // Causal RED belongs here, after every DATA/issue/original/absence premise.
            // No universal admission count or stopwatch saving is assumed.
            Assert.True(subject.PhysicalVerifications <= control.PhysicalVerifications,
                $"Missing phase read reservation: actual physical-verification work subject={subject.PhysicalVerifications}, control={control.PhysicalVerifications} (opening/end/close included).");
        });
    }

    [Fact]
    public async Task MetaCurrentReadsetStillRefusesDriftUnderOuterReservation()
    {
        await using var fixture = await Fixture.CreateAsync(mutableMetaReadset: true);
        await fixture.WithOriginalAsync(async manifest =>
        {
            var before = fixture.Tree();
            var path = fixture.Files.ResolvePath(Fixture.MetaPath);
            var original = File.ReadAllBytes(path);
            using var snapshot = fixture.Runtime.ValidationService.UsePrevalidatedPendingTurnSnapshotScope(manifest);
            var outer = Assert.IsType<FileSystemManager.WorldValidationReadScope>(fixture.Files.BeginWorldValidationRead());
            try
            {
                await outer.OpenAsync();
                outer.RequireCurrent();
                fixture.Arm();
                fixture.AfterMetaRead = count =>
                {
                    // Both initial reads return the old DATA; only the preserved final readset can refuse.
                    if (count == 2) File.WriteAllText(path, "{\"reason\":\"Voluntary\",\"summary\":\"changed after capture\"}");
                };
                List<ValidationIssue>? escaped = null;
                Exception? failure;
                try
                {
                    failure = await Record.ExceptionAsync(async () => escaped =
                        await fixture.Runtime.ValidationService.ValidateGameStateAsync(GameStateValidationPhase.MetaMiscStateFiles));
                }
                finally
                {
                    fixture.Disarm();
                    File.WriteAllBytes(path, original);
                }
                Assert.Null(escaped);
                var refusal = Assert.IsAssignableFrom<IOException>(failure);
                Assert.Equal("Meta shape input changed before issue publication.", refusal.Message);
                Assert.Contains("RequireUnchangedReadsAsync", refusal.StackTrace);
                Assert.True(fixture.MetaAttempts >= 2);
                // Borrowed inner failure releases only its borrow; the outer remains authentic and open.
                Assert.True(outer.Lease!.IsActive);
                outer.RequireCurrent();
                outer.RequireFullEndProof();
            }
            finally { await outer.DisposeAsync(); }
            outer.RequireOwnerAfterClose();
            Assert.Equal(before, fixture.Tree());
        });
    }

    [Fact]
    public async Task BorrowUsesExistingScopeAndRefusesOverlapAndPrematureOuterClose()
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.WithOriginalAsync(async manifest =>
        {
            var before = fixture.Tree();
            var validator = new ValidationService(fixture.Files, NullLogger<ValidationService>.Instance);
            using var snapshot = validator.UsePrevalidatedPendingTurnSnapshotScope(manifest);
            // The normal inner path owns and closes its own physical reservation.
            var ownedIssues = await validator.ValidateGameStateAsync(GameStateValidationPhase.MetaMiscStateFiles);
            Assert.Null(fixture.Files.BorrowWorldValidationRead());
            var outer = Assert.IsType<FileSystemManager.WorldValidationReadScope>(fixture.Files.BeginWorldValidationRead());
            try
            {
                await outer.OpenAsync();
                var borrow = Assert.IsType<FileSystemManager.WorldValidationReadScope>(fixture.Files.BorrowWorldValidationRead());
                Assert.Same(outer, borrow);
                try
                {
                    Assert.Throws<InvalidDataException>(() => fixture.Files.BorrowWorldValidationRead());
                    await Assert.ThrowsAsync<InvalidOperationException>(() => outer.DisposeAsync().AsTask());
                    Assert.True(outer.Lease!.IsActive);
                    outer.RequireCurrent();
                }
                finally { borrow.ReleaseMetaBorrow(); }
                // Actual nested Meta success must borrow/release without closing the outer lease.
                var borrowedIssues = await validator.ValidateGameStateAsync(GameStateValidationPhase.MetaMiscStateFiles);
                Assert.Equal(JsonSerializer.Serialize(ownedIssues), JsonSerializer.Serialize(borrowedIssues));
                Assert.True(outer.Lease!.IsActive);
                outer.RequireCurrent();
                outer.RequireFullEndProof();
            }
            finally { await outer.DisposeAsync(); }
            outer.RequireOwnerAfterClose();
            Assert.Null(fixture.Files.BorrowWorldValidationRead());
            Assert.Equal(before, fixture.Tree());
        });
    }

    [Theory]
    [InlineData("same-root-foreign-manager")]
    [InlineData("different-live-original")]
    [InlineData("disposed-original")]
    public async Task BorrowRefusesForeignOrRetiredOriginal(string boundary)
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.WithOriginalAsync(async _ =>
        {
            var before = fixture.Tree();
            var outer = Assert.IsType<FileSystemManager.WorldValidationReadScope>(fixture.Files.BeginWorldValidationRead());
            try
            {
                await outer.OpenAsync();
                if (boundary == "same-root-foreign-manager")
                {
                    var foreign = new FileSystemManager(fixture.Files.BasePath, NullLogger<FileSystemManager>.Instance);
                    Assert.Throws<InvalidDataException>(() => foreign.BorrowWorldValidationRead());
                }
                else if (boundary == "different-live-original")
                {
                    using (fixture.BeginAnotherActualOriginal())
                        Assert.Throws<InvalidDataException>(() => fixture.Files.BorrowWorldValidationRead());
                }
                else
                {
                    fixture.Original.Dispose();
                    Assert.Null(fixture.Files.BorrowWorldValidationRead());
                    Assert.Throws<InvalidDataException>(() => outer.RequireCurrent());
                }
                if (boundary != "disposed-original")
                {
                    outer.RequireCurrent();
                    outer.RequireFullEndProof();
                }
            }
            finally { await outer.DisposeAsync(); }
            if (boundary == "disposed-original")
                Assert.Throws<InvalidDataException>(() => outer.RequireOwnerAfterClose());
            else outer.RequireOwnerAfterClose();
            Assert.True(outer.Closed);
            Assert.Equal(before, fixture.Tree());
        });
    }

    // These are primitive World-scope controls: mutation occurs by direct typed test steps,
    // never by a passive observer or by relaxing production selector eligibility.
    [Theory]
    [InlineData("trusted")]
    [InlineData("legacy")]
    public async Task WorldScopeRefusesAndRetainsLatePublicationDebt(string rootKind)
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.WithOriginalAsync(async manifest =>
        {
            var before = fixture.Tree();
            using var snapshot = fixture.Runtime.ValidationService.UsePrevalidatedPendingTurnSnapshotScope(manifest);
            var scope = Assert.IsType<FileSystemManager.WorldValidationReadScope>(fixture.Files.BeginGameStateSourceReadReservation());
            var evidenceRoot = rootKind == "trusted"
                ? Path.Combine(fixture.Files.RuntimeRootPath, "trusted-local-publication-v1")
                : fixture.Files.PhysicalPublicationTransactionsRootPath;
            var evidence = Path.Combine(evidenceRoot, "late-owned-evidence.json");
            byte[] bytes = [0x7b, 0x7d, 0x0a];
            try
            {
                await scope.OpenAsync();
                Assert.Contains(await fixture.Runtime.ValidationService.ValidateGameStateAsync(GameStateValidationPhase.CrossReferences),
                    issue => issue.Code == "faction_relation_unknown_target");
                scope.RequireFullEndProof();
                Directory.CreateDirectory(evidenceRoot);
                File.WriteAllBytes(evidence, bytes);
                var refusal = Assert.Throws<IOException>(() => scope.RequireNoPublicationDebt());
                Assert.Equal("Publication debt appeared during game-state source validation.", refusal.Message);
                Assert.Equal(bytes, File.ReadAllBytes(evidence));
                Assert.True(scope.Lease!.IsActive);
            }
            finally { await scope.DisposeAsync(); }
            scope.RequireOwnerAfterClose();
            Assert.Equal(bytes, File.ReadAllBytes(evidence)); // Refusal/close never recover or delete evidence.
            Assert.Equal(before, fixture.Tree());
        });
    }

    [Theory]
    [InlineData("snapshot-bytes")]
    [InlineData("staged-history")]
    public async Task WorldScopeFullEndRefusesChangedOriginalOrStagedHistory(string boundary)
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.WithOriginalAsync(async manifest =>
        {
            var before = fixture.Tree();
            var path = fixture.Files.ResolvePath(boundary == "snapshot-bytes"
                ? manifest.Files["game_state/factions/faction_core.json"] : PendingPlayerActionService.PendingPath);
            var bytes = File.ReadAllBytes(path);
            var scope = Assert.IsType<FileSystemManager.WorldValidationReadScope>(fixture.Files.BeginGameStateSourceReadReservation());
            try
            {
                await scope.OpenAsync();
                if (boundary == "snapshot-bytes") File.WriteAllText(path, "{}");
                else
                {
                    // Valid phase-proof hashing; only the genuine retained original/History identity differs.
                    var state = PendingPlayerActionService.Parse(fixture.Original.Staged!.Json, fixture.Original.Binding.Generation);
                    var proof = PendingPlayerActionService.StagingProof(fixture.Original.Staged!);
                    proof["historyBeforeJson"] = "{\"History/foreign.json\":null}";
                    File.WriteAllText(path, PendingPlayerActionService.CreatePhase(state, "staged", proof));
                }
                Assert.Throws<InvalidDataException>(() => scope.RequireFullEndProof());
            }
            finally { File.WriteAllBytes(path, bytes); await scope.DisposeAsync(); }
            scope.RequireOwnerAfterClose();
            Assert.Equal(before, fixture.Tree());
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WorldScopeRefusesRetiredOwnerBeforeEndOrAfterClose(bool retireAfterClose)
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.WithOriginalAsync(async _ =>
        {
            var before = fixture.Tree();
            var scope = Assert.IsType<FileSystemManager.WorldValidationReadScope>(fixture.Files.BeginGameStateSourceReadReservation());
            try
            {
                await scope.OpenAsync();
                if (!retireAfterClose)
                {
                    fixture.Original.Dispose();
                    Assert.Throws<InvalidDataException>(() => scope.RequireFullEndProof());
                }
                else { scope.RequireFullEndProof(); scope.RequireNoPublicationDebt(); }
            }
            finally { await scope.DisposeAsync(); }
            if (retireAfterClose) fixture.Original.Dispose();
            Assert.Throws<InvalidDataException>(() => scope.RequireOwnerAfterClose());
            Assert.True(scope.Closed);
            Assert.False(scope.Lease!.IsActive);
            Assert.Equal(before, fixture.Tree());
        });
    }

    [Theory]
    [InlineData("write")]
    [InlineData("acquire")]
    public async Task WorldScopeRefusesCanonicalMutation(string boundary)
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.WithOriginalAsync(async _ =>
        {
            var before = fixture.Tree();
            var scope = Assert.IsType<FileSystemManager.WorldValidationReadScope>(fixture.Files.BeginGameStateSourceReadReservation());
            try
            {
                await scope.OpenAsync();
                if (boundary == "write")
                    await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Files.WriteFileAtomicAsync(scope.Lease!, Fixture.MetaPath, "17"));
                else await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Files.AcquireCanonicalWriteLeaseAsync());
                Assert.Equal(before, fixture.Tree());
                scope.RequireFullEndProof();
                scope.RequireNoPublicationDebt();
            }
            finally { await scope.DisposeAsync(); }
            scope.RequireOwnerAfterClose();
            Assert.Equal(before, fixture.Tree());
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AutomaticPhaseRefusesInstanceReentryAndOverlap(bool meta, bool overlap)
    {
        var phase = meta ? GameStateValidationPhase.MetaMiscStateFiles : GameStateValidationPhase.CrossReferences;
        await using var fixture = await Fixture.CreateAsync(admissionScheduling: true);
        await fixture.WithOriginalAsync(async manifest =>
        {
            var before = fixture.Tree();
            var validator = fixture.Runtime.ValidationService;
            using var snapshot = validator.UsePrevalidatedPendingTurnSnapshotScope(manifest);
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var calls = 0;
            fixture.BeforeBorrow = async () =>
            {
                if (Interlocked.Increment(ref calls) != 1) return;
                if (overlap) { entered.TrySetResult(); await release.Task; }
                else
                {
                    await Assert.ThrowsAsync<InvalidOperationException>(() => validator.ValidateGameStateAsync(GameStateValidationPhase.RequiredFiles));
                    Assert.Throws<InvalidOperationException>(() => validator.UsePrevalidatedPendingTurnSnapshotScope(null));
                }
            };
            fixture.Arm();
            var admitted = validator.ValidateGameStateAsync(phase);
            List<ValidationIssue>? admittedIssues = null;
            try
            {
                if (overlap)
                {
                    await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                    await Assert.ThrowsAsync<InvalidOperationException>(() => validator.ValidateGameStateAsync(GameStateValidationPhase.RequiredFiles));
                    Assert.Throws<InvalidOperationException>(() => validator.UsePrevalidatedPendingTurnSnapshotScope(null));
                    Assert.False(admitted.IsCompleted);
                }
            }
            finally
            {
                release.TrySetResult();
                try { admittedIssues = await admitted; }
                finally { fixture.Disarm(); }
            }
            Assert.NotNull(admittedIssues);
            Assert.True(calls > 0); // Existing actual admission scheduling hook executed.
            Assert.Null(fixture.Files.BorrowWorldValidationRead());
            Assert.Equal(before, fixture.Tree());
            Assert.NotNull(await validator.ValidateGameStateAsync(phase));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AutomaticSnapshotWithdrawalInvalidatesSourceReservation(bool meta)
    {
        var phase = meta ? GameStateValidationPhase.MetaMiscStateFiles : GameStateValidationPhase.CrossReferences;
        await using var fixture = await Fixture.CreateAsync(admissionScheduling: true);
        await fixture.WithOriginalAsync(async manifest =>
        {
            var before = fixture.Tree();
            var validator = fixture.Runtime.ValidationService;
            using var snapshot = validator.UsePrevalidatedPendingTurnSnapshotScope(manifest);
            var reached = 0;
            fixture.BeforeBorrow = () =>
            {
                if (++reached == 1) Assert.Throws<InvalidOperationException>(() => snapshot.Dispose());
                return Task.CompletedTask;
            };
            fixture.Arm();
            List<ValidationIssue>? escaped = null;
            Exception? failure;
            try { failure = await Record.ExceptionAsync(async () => escaped = await validator.ValidateGameStateAsync(phase)); }
            finally { fixture.Disarm(); }
            Assert.True(reached > 0);
            Assert.Null(escaped);
            var refusal = Assert.IsType<IOException>(failure);
            Assert.Equal("Original game-state source snapshot changed before issue publication.", refusal.Message);
            Assert.Null(fixture.Files.BorrowWorldValidationRead());
            Assert.Equal(before, fixture.Tree());
            // Failed withdrawal has not replaced the override; normal disposal and a new call remain possible.
            snapshot.Dispose();
            using var next = validator.UsePrevalidatedPendingTurnSnapshotScope(manifest);
            Assert.NotNull(await validator.ValidateGameStateAsync(phase));
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AutomaticPhaseObservesChangedCurrentSourcesOnNextCall(bool meta)
    {
        var phase = meta ? GameStateValidationPhase.MetaMiscStateFiles : GameStateValidationPhase.CrossReferences;
        await using var fixture = await Fixture.CreateAsync();
        await fixture.WithOriginalAsync(async manifest =>
        {
            var validator = fixture.Runtime.ValidationService;
            using var snapshot = validator.UsePrevalidatedPendingTurnSnapshotScope(manifest);
            var first = await validator.ValidateGameStateAsync(phase);
            var path = fixture.Files.ResolvePath(phase == GameStateValidationPhase.CrossReferences
                ? "game_state/factions/faction_core.json" : Fixture.MetaPath);
            var bytes = File.ReadAllBytes(path);
            try
            {
                File.WriteAllText(path, phase == GameStateValidationPhase.CrossReferences ? "{\"factions\":[]}" : "17");
                fixture.Arm();
                var second = await validator.ValidateGameStateAsync(phase);
                Assert.NotEmpty(fixture.ObservedReads);
                if (phase == GameStateValidationPhase.CrossReferences)
                {
                    Assert.Contains(first, issue => issue.Code == "faction_relation_unknown_target");
                    Assert.DoesNotContain(second, issue => issue.Code == "faction_relation_unknown_target");
                }
                else
                {
                    Assert.DoesNotContain(first, issue => issue.FilePath == Fixture.MetaPath && issue.Code == "strict_state_invalid_root");
                    Assert.Contains(second, issue => issue.FilePath == Fixture.MetaPath && issue.Code == "strict_state_invalid_root");
                    Assert.True(fixture.ObservedReads.Count(path => path == Fixture.MetaPath) >= 3);
                }
                Assert.Null(fixture.Files.BorrowWorldValidationRead());
            }
            finally { fixture.Disarm(); File.WriteAllBytes(path, bytes); }
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AutomaticOpeningFailureKeepsPrimaryClosesAndNextPhaseReadsFresh(bool meta, bool cancel)
    {
        var phase = meta ? GameStateValidationPhase.MetaMiscStateFiles : GameStateValidationPhase.CrossReferences;
        await using var fixture = await Fixture.CreateAsync(admissionScheduling: true);
        await fixture.WithOriginalAsync(async manifest =>
        {
            var before = fixture.Tree();
            var validator = fixture.Runtime.ValidationService;
            using var snapshot = validator.UsePrevalidatedPendingTurnSnapshotScope(manifest);
            Exception primary = cancel ? new OperationCanceledException("actual source opening cancelled", new CancellationToken(true))
                : new IOException("actual source opening failed");
            var reached = 0;
            fixture.BeforeBorrow = () => { reached++; return Task.FromException(primary); };
            fixture.Arm();
            List<ValidationIssue>? escaped = null;
            var failure = await Record.ExceptionAsync(async () => escaped = await validator.ValidateGameStateAsync(phase));
            fixture.Disarm();
            Assert.Equal(1, reached);
            Assert.Same(primary, failure);
            Assert.Null(escaped);
            Assert.Null(fixture.Files.BorrowWorldValidationRead());
            Assert.Equal(before, fixture.Tree());
            var path = fixture.Files.ResolvePath(phase == GameStateValidationPhase.CrossReferences
                ? "game_state/factions/faction_core.json" : Fixture.MetaPath);
            var bytes = File.ReadAllBytes(path);
            try
            {
                File.WriteAllText(path, phase == GameStateValidationPhase.CrossReferences ? "{\"factions\":[]}" : "17");
                fixture.Arm();
                var next = await validator.ValidateGameStateAsync(phase);
                Assert.NotEmpty(fixture.ObservedReads);
                if (phase == GameStateValidationPhase.CrossReferences)
                    Assert.DoesNotContain(next, issue => issue.Code == "faction_relation_unknown_target");
                else Assert.Contains(next, issue => issue.FilePath == Fixture.MetaPath && issue.Code == "strict_state_invalid_root");
            }
            finally { fixture.Disarm(); File.WriteAllBytes(path, bytes); }
        });
    }

    [Fact]
    public async Task WorldScopeCloseFailureStillReleasesItsActualReservation()
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.WithOriginalAsync(async _ =>
        {
            var before = fixture.Tree();
            await using var scope = Assert.IsType<FileSystemManager.WorldValidationReadScope>(fixture.Files.BeginGameStateSourceReadReservation());
            var close = new IOException("actual source scope close failed");
            var probe = new CloseFailure(close);
            await scope.OpenAsync();
            scope.Lease!.ExternalPublicationContext = probe;
            scope.RequireFullEndProof();
            scope.RequireNoPublicationDebt();
            Assert.Same(close, await Record.ExceptionAsync(() => scope.DisposeAsync().AsTask()));
            Assert.Equal(1, probe.Calls);
            Assert.True(scope.Closed);
            Assert.False(scope.Lease.IsActive);
            Assert.Null(fixture.Files.BorrowWorldValidationRead());
            Assert.Equal(before, fixture.Tree());
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WorldScopeClosesWithAmbientOrdinarySourceOperation(bool primeOrdinarySource)
    {
        await using var fixture = await Fixture.CreateAsync(actorSource: true, saveSourceFileCount: 1);
        await fixture.WithOriginalAsync(async manifest =>
        {
            var before = fixture.Tree();
            using var operation = Assert.IsType<FileSystemManager.SourceDataOperation>(
                fixture.Files.BeginSourceDataOperationIfNeeded());
            if (primeOrdinarySource)
            {
                await using var ordinary = await fixture.Files.AcquireCanonicalWriteLeaseAsync();
                Assert.NotNull(await fixture.Files.ReadFileAsync(ordinary, ResourceMaterializationContract.StatePath));
                await operation.VerifyAsync(ordinary);
            }
            var scope = Assert.IsType<FileSystemManager.WorldValidationReadScope>(fixture.Files.BeginGameStateSourceReadReservation());
            Exception? setupFailure = null, closeFailure = null, salvageFailure = null;
            bool retainedPhysical = false;
            try
            {
                await scope.OpenAsync();
                var physical = Assert.IsType<FileSystemManager.CanonicalWriteLease>(scope.Lease);
                Assert.Equal(CanonicalWritePurpose.PublicationReadQuiescence, physical.Purpose);
                scope.RequireFullEndProof();
                scope.RequireNoPublicationDebt();
            }
            catch (Exception error) { setupFailure = error; }
            finally
            {
                closeFailure = await Record.ExceptionAsync(() => scope.DisposeAsync().AsTask());
                retainedPhysical = scope.Lease is { IsActive: true };
                if (retainedPhysical)
                {
                    // Test-only owned cleanup after the actual scope has withdrawn
                    // its reservation. Do not leave any RED blocked on finalization.
                    operation.Dispose();
                    salvageFailure = await Record.ExceptionAsync(() => scope.Lease!.DisposeAsync().AsTask());
                }
            }
            Assert.Null(setupFailure);
            Assert.Null(salvageFailure);
            Assert.Null(closeFailure);
            Assert.False(retainedPhysical);
            Assert.True(scope.Closed);
            scope.RequireOwnerAfterClose();
            Assert.Null(fixture.Files.BorrowWorldValidationRead());
            // Real RequiredFields under the same original and still-live DATA
            // operation is the downstream path seen in the browser joint turn.
            using (fixture.Runtime.ValidationService.UsePrevalidatedPendingTurnSnapshotScope(manifest))
                _ = await fixture.Runtime.ValidationService.ValidateGameStateAsync(GameStateValidationPhase.RequiredFields);
            Assert.Null(fixture.Files.BorrowWorldValidationRead());
            await using (var successor = await fixture.Files.AcquireCanonicalWriteLeaseAsync())
            {
                Assert.NotNull(await fixture.Files.ReadFileAsync(successor, ResourceMaterializationContract.StatePath));
                await operation.CompleteAsync();
            }
            Assert.Equal(before, fixture.Tree());
        });
    }

    private sealed class CloseFailure(Exception failure) : IDisposable
    {
        internal int Calls;
        public void Dispose() { Calls++; System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw(); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SelectorKeepsMutableSourceHookAndFreshOnlyFallback(bool freshOnly)
    {
        await using var fixture = await Fixture.CreateAsync(mutableMetaReadset: !freshOnly);
        await fixture.WithOriginalAsync(async manifest =>
        {
            using var operation = freshOnly ? fixture.Files.BeginSourceDataOperationIfNeeded() : null;
            using var fresh = freshOnly ? FileSystemManager.SuppressValidationReuse() : null;
            Assert.False(fixture.Files.CanReuseCurrentSourceData);
            Assert.Null(fixture.Files.BeginGameStateSourceReadReservation());
            using var snapshot = fixture.Runtime.ValidationService.UsePrevalidatedPendingTurnSnapshotScope(manifest);
            Assert.Contains(await fixture.Runtime.ValidationService.ValidateGameStateAsync(GameStateValidationPhase.CrossReferences),
                issue => issue.Code == "faction_relation_unknown_target");
        });
    }

    [Fact]
    public async Task PlayerItemBondValidation_WaitsForOriginalSameTurnInventoryRead()
    {
        const string inventory = "game_state/inventory/items.json";
        const string bonds = "game_state/inventory/item_bonds.json";
        const string itemJson = """
            {"items":[{"itemId":"known_sword","name":"Sword","description":"Test item","image_prompt":"Test sword","quality":"Common","contentsPath":null,"price":1,"count":1,"weight":1,"volume":1,"isContainer":false,"isConsumption":false,"requiresTwoHands":false,"equipmentSlot":"MainHand"}],"equippedItems":{}}
            """;
        const string bondJson = """
            {"entries":[{"itemId":"known_sword","itemName":"Sword","ownerBondLevelCurrent":1}]}
            """;
        await using var fixture = await Fixture.CreateAsync(initialReadScheduling: true);
        await fixture.WithOriginalAsync(async manifest =>
        {
            Assert.Contains(inventory, manifest.Files.Keys);
            Assert.Contains(bonds, manifest.Files.Keys);
            Assert.DoesNotContain("known_sword", File.ReadAllText(fixture.Files.ResolvePath(manifest.Files[inventory])));
            // These are current GM-produced state files, not edits to the signed snapshot.
            File.WriteAllText(fixture.Files.ResolvePath(inventory), itemJson);
            File.WriteAllText(fixture.Files.ResolvePath(bonds), bondJson);
            var before = fixture.Tree();
            var selection = new GameStateValidationSelection(GameStateValidationPhase.PlayerStateFiles, [inventory, bonds]);
            static bool BondIssue(ValidationIssue issue) =>
                issue.Code == "item_bond_level_forbidden_for_non_rare_quality" &&
                issue.FilePath == "game_state/inventory/item_bonds.json.entries[0].ownerBondLevelCurrent" &&
                issue.Actual == "Common";
            async Task<List<ValidationIssue>> Validate()
            {
                var validator = new ValidationService(fixture.Files, NullLogger<ValidationService>.Instance);
                using var snapshot = validator.UsePrevalidatedPendingTurnSnapshotScope(manifest);
                return await validator.ValidateGameStateAsync(selection);
            }
            Assert.Contains(await Validate(), BondIssue);
            Assert.Equal(before, fixture.Tree());
            Task? release = null;
            long releaseTimestamp = 0;
            TrustedLocalFileScope.OriginalReadIdentity? occupiedIdentity = null;
            var heldPath = fixture.Files.ResolvePath(inventory);
            fixture.AfterInitialRead = path =>
            {
                if (path != bonds || release != null) return Task.CompletedTask;
                Assert.Contains(inventory, fixture.ObservedReads);
                var holder = new FileStream(heldPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                try
                {
                    occupiedIdentity = TrustedLocalFileScope.ReadOpenedIdentity(holder.SafeFileHandle);
                    Assert.NotNull(occupiedIdentity);
                    Assert.Equal(occupiedIdentity, TrustedLocalFileScope.ProbeWithIdentity(heldPath).Identity);
                    var sharing = Assert.Throws<IOException>(() =>
                    {
                        using var incompatible = new FileStream(heldPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                    });
                    Assert.True(OrdinaryContentionWait.IsSharingFailure(sharing));
                    using (ExecutionContext.SuppressFlow())
                        release = Task.Run(async () =>
                        {
                            try { await Task.Delay(TimeSpan.FromSeconds(5)); }
                            finally
                            {
                                holder.Dispose();
                                Interlocked.Exchange(ref releaseTimestamp, System.Diagnostics.Stopwatch.GetTimestamp());
                            }
                        });
                }
                catch { holder.Dispose(); throw; }
                return Task.CompletedTask;
            };
            fixture.Arm();
            List<ValidationIssue> subject;
            long finishedAt;
            try
            {
                subject = await Validate();
                Assert.NotNull(release);
                finishedAt = System.Diagnostics.Stopwatch.GetTimestamp();
            }
            finally
            {
                if (release != null) await release;
                fixture.Disarm();
            }
            Assert.Equal(before, fixture.Tree());
            Assert.NotNull(occupiedIdentity);
            Assert.Equal(occupiedIdentity, TrustedLocalFileScope.ProbeWithIdentity(heldPath).Identity);
            Assert.Contains(subject, BondIssue);
            Assert.True(finishedAt >= Volatile.Read(ref releaseTimestamp) && releaseTimestamp != 0,
                "Validation completed while the original source was still occupied.");
        });
    }

    [Theory]
    [InlineData("release")]
    [InlineData("same-bytes")]
    [InlineData("missing")]
    public async Task BrowserDirectValidationRead_RetainsOccupiedOriginalLeaf(string mode)
    {
        Assert.True(OperatingSystem.IsLinux());
        await using var fixture = await Fixture.CreateAsync(initialReadScheduling: true);
        await fixture.WithOriginalAsync(async _ =>
        {
            var before = fixture.Tree();
            var path = fixture.Files.ResolvePath(Fixture.MetaPath);
            var originalBytes = File.ReadAllBytes(path);
            var originalText = File.ReadAllText(path);
            var originalIdentity = TrustedLocalFileScope.ProbeWithIdentity(path).Identity;
            Assert.NotNull(originalIdentity);
            var displaced = path + ".occupied-original-test";
            Assert.False(File.Exists(displaced));
            var holder = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            int attempts = 0;
            long releaseAt = 0;
            string? content = null;
            Exception? failure = null;
            try
            {
                Assert.Equal(originalIdentity, TrustedLocalFileScope.ReadOpenedIdentity(holder.SafeFileHandle));
                var sharing = Assert.Throws<IOException>(() =>
                {
                    using var incompatible = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                });
                Assert.True(OrdinaryContentionWait.IsSharingFailure(sharing));
                fixture.BeforeDirectOpen = source =>
                {
                    if (source != Fixture.MetaPath || Interlocked.Increment(ref attempts) != 2)
                        return Task.CompletedTask;
                    // The second callback is reached only after the first
                    // actual constructor observed the occupied original.
                    using (ExecutionContext.SuppressFlow())
                        return Task.Run(() =>
                        {
                            try
                            {
                                if (mode != "release")
                                {
                                    File.Move(path, displaced);
                                    if (mode == "same-bytes")
                                    {
                                        File.WriteAllBytes(path, originalBytes);
                                        Assert.NotEqual(originalIdentity, TrustedLocalFileScope.ProbeWithIdentity(path).Identity);
                                    }
                                }
                            }
                            finally
                            {
                                holder.Dispose();
                                Interlocked.Exchange(ref releaseAt, System.Diagnostics.Stopwatch.GetTimestamp());
                            }
                        });
                };
                fixture.Arm();
                try { content = fixture.Files.ReadDirectCurrentValidationTextSync(Fixture.MetaPath); }
                catch (Exception ex) { failure = ex; }
                var returnedAt = System.Diagnostics.Stopwatch.GetTimestamp();
                Assert.Equal(2, attempts);
                if (mode == "release")
                {
                    Assert.Null(failure);
                    Assert.Equal(originalText, content);
                    Assert.True(returnedAt >= Volatile.Read(ref releaseAt) && releaseAt != 0);
                }
                else
                {
                    Assert.IsType<InvalidDataException>(failure);
                    Assert.Null(content);
                    Assert.Equal(originalIdentity, TrustedLocalFileScope.ProbeWithIdentity(displaced).Identity);
                    Assert.Equal(originalBytes, File.ReadAllBytes(displaced));
                    if (mode == "same-bytes") Assert.Equal(originalBytes, File.ReadAllBytes(path));
                    else Assert.False(File.Exists(path));
                }
            }
            finally
            {
                fixture.Disarm();
                holder.Dispose();
                if (File.Exists(displaced))
                {
                    if (File.Exists(path)) File.Delete(path);
                    File.Move(displaced, path);
                }
            }
            Assert.Equal(originalIdentity, TrustedLocalFileScope.ProbeWithIdentity(path).Identity);
            Assert.Equal(before, fixture.Tree());
        });
    }

    [Theory]
    [InlineData(false,false)]
    [InlineData(true,false)]
    [InlineData(false,true)]
    public async Task BrowserDirectValidationRead_WaitsForMainOccupiedDuringGenerationObservation(bool replaceGeneration,bool worldReservation)
    {
        Assert.True(OperatingSystem.IsLinux());
        await using var fixture = await Fixture.CreateAsync(stoppedBrowserMain: true);
        await fixture.WithOriginalAsync(async manifest =>
        {
            Assert.Equal("quiescentStopped", fixture.Original.Condition.Kind);
            var before = fixture.Tree();
            var target = fixture.Files.ResolvePath(Fixture.MetaPath);
            var expected = File.ReadAllText(target);
            var generationPath = fixture.Files.SessionGenerationPath;
            var mainPath = Path.Combine(fixture.Files.RuntimeRootPath, "gm-runs", "main.json");
            var generationBefore = File.ReadAllBytes(generationPath);
            var generationIdentity = TrustedLocalFileScope.ProbeWithIdentity(generationPath).Identity;
            Assert.NotNull(generationIdentity);
            var displacedGeneration = generationPath+".occupied-original-test";
            Assert.False(File.Exists(displacedGeneration));
            var recordBefore = File.ReadAllBytes(mainPath);
            var identity = TrustedLocalFileScope.ProbeWithIdentity(mainPath).Identity;
            var generationHolder = new FileStream(generationPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            FileStream? mainHolder = null;
            Task? release = null, watchdog = null;
            long releasedAt = 0;
            int observedGenerationSharing = 0;
            using var watchdogCancellation = new CancellationTokenSource();
            using var observer = fixture.Files.BeginParticipatingRecordWaitScope();
            try
            {
                static void RequireActualSharing(string path)
                {
                    var conflict = Assert.Throws<IOException>(() =>
                    { using var other = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read); });
                    Assert.True(OrdinaryContentionWait.IsSharingFailure(conflict));
                }
                RequireActualSharing(generationPath);
                using (ExecutionContext.SuppressFlow())
                    watchdog = Task.Run(async () =>
                    {
                        try { await Task.Delay(TimeSpan.FromSeconds(12), watchdogCancellation.Token); generationHolder.Dispose(); }
                        catch (OperationCanceledException) { }
                    });
                observer.Current = new FileSystemManager.ParticipatingRecordWait(() =>
                {
                    if (Interlocked.Increment(ref observedGenerationSharing) != 1) return;
                    if(replaceGeneration)
                    {
                        // The newly admitted browser seed must retain its
                        // occupied original, not accept a second same-byte name.
                        File.Move(generationPath,displacedGeneration);
                        File.WriteAllBytes(generationPath,generationBefore);
                        Assert.NotEqual(generationIdentity,TrustedLocalFileScope.ProbeWithIdentity(generationPath).Identity);
                        watchdogCancellation.Cancel();
                        generationHolder.Dispose();
                        return;
                    }
                    // Real generation constructor has reported contention.
                    // Main was previously available. Occupy that exact record
                    // before releasing generation so the next observation
                    // must not treat the second physical wait as absent DATA.
                    mainHolder = new FileStream(mainPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                    Assert.Equal(identity, TrustedLocalFileScope.ReadOpenedIdentity(mainHolder.SafeFileHandle));
                    RequireActualSharing(mainPath);
                    using (ExecutionContext.SuppressFlow())
                        release = Task.Run(async () =>
                        {
                            try { await Task.Delay(TimeSpan.FromSeconds(4)); }
                            finally { mainHolder.Dispose(); Interlocked.Exchange(ref releasedAt, System.Diagnostics.Stopwatch.GetTimestamp()); }
                        });
                    watchdogCancellation.Cancel();
                    generationHolder.Dispose();
                }, () =>
                {
                    // This observer records progress only. The production
                    // original, not the callback, grants browser admission.
                    Assert.True(fixture.Original.Processing);
                    Assert.Equal(manifest.BrowserSessionGeneration, fixture.Original.Binding.Generation);
                });
                if(replaceGeneration)
                {
                    Assert.Throws<InvalidDataException>(()=>fixture.Files.ReadDirectCurrentValidationTextSync(Fixture.MetaPath));
                    Assert.True(observedGenerationSharing>0);
                    Assert.Equal(generationIdentity,TrustedLocalFileScope.ProbeWithIdentity(displacedGeneration).Identity);
                    Assert.Equal(generationBefore,File.ReadAllBytes(displacedGeneration));
                    Assert.Equal(generationBefore,File.ReadAllBytes(generationPath));
                }
                else
                {
                    string? actual;
                    if(worldReservation)
                    {
                        // An actual independent processing-browser entry to
                        // the regular physical World source reservation.
                        var physical=Assert.IsType<FileSystemManager.WorldValidationReadScope>(fixture.Files.BeginWorldValidationRead());
                        try
                        {
                            await physical.OpenAsync();
                            Assert.True(physical.MatchesOriginalFrame(manifest.SessionId,manifest.RequestId,
                                manifest.TurnNumber,manifest.ManifestPayloadHash));
                            var observed=await fixture.Files.ReadWorldValidationTextAsync(physical.Lease!,Fixture.MetaPath);
                            actual=observed.Text;
                            physical.RequireFullEndProof();
                            physical.RequireNoPublicationDebt();
                        }
                        finally{await physical.DisposeAsync();}
                        physical.RequireOwnerAfterClose();
                    }
                    else actual = fixture.Files.ReadDirectCurrentValidationTextSync(Fixture.MetaPath);
                    var returnedAt = System.Diagnostics.Stopwatch.GetTimestamp();
                    Assert.NotNull(release);
                    await release;
                    Assert.Equal(expected, actual);
                    Assert.True(returnedAt >= Volatile.Read(ref releasedAt) && releasedAt != 0);
                }
            }
            finally
            {
                observer.Current = null;
                watchdogCancellation.Cancel();
                generationHolder.Dispose();
                if (watchdog != null) await watchdog;
                if (release != null) await release;
                mainHolder?.Dispose();
                if(File.Exists(displacedGeneration))
                {
                    File.Delete(generationPath);
                    File.Move(displacedGeneration,generationPath);
                }
            }
            Assert.Equal(identity, TrustedLocalFileScope.ProbeWithIdentity(mainPath).Identity);
            Assert.Equal(generationIdentity,TrustedLocalFileScope.ProbeWithIdentity(generationPath).Identity);
            Assert.Equal(generationBefore, File.ReadAllBytes(generationPath));
            Assert.Equal(recordBefore, File.ReadAllBytes(mainPath));
            Assert.Equal(before, fixture.Tree());
        });
    }

    private sealed record Observation(string OrderedIssues, string[] SourceReads, int PhysicalVerifications);

    private sealed class Fixture : IAsyncDisposable
    {
        internal const string MetaPath = "game_state/control/life_transitions.json";
        private readonly string _root = Path.Combine(Path.GetTempPath(), "boe-browser-source-reservation-" + Guid.NewGuid().ToString("N"));
        private readonly List<string> _reads = [];
        private int _physicalVerifications;
        private bool _armed;
        private readonly bool _initialReadScheduling;
        private readonly bool _stoppedBrowserMain;
        private readonly bool _realmSource;
        private readonly bool _actorSource;
        private readonly bool _materializationSource;
        private readonly int _saveSourceFileCount;
        internal int MetaAttempts { get; private set; }
        internal int PhysicalVerifications => _physicalVerifications;
        internal Action<int>? AfterMetaRead;
        internal Func<Task>? BeforeBorrow;
        internal Func<string, Task>? AfterInitialRead;
        internal Func<string, Task>? BeforeDirectOpen;
        internal IReadOnlyList<string> ObservedReads => _reads;
        internal FileSystemManager Files { get; }
        internal GameEngineTestRuntime Runtime { get; private set; } = null!;
        internal FileSystemManager.BrowserOriginalOperationScope Original { get; private set; } = null!;
        private PendingPlayerActionService.Staged _staged = null!;

        private Fixture(bool mutableMetaReadset, bool admissionScheduling, bool initialReadScheduling, bool stoppedBrowserMain, bool realmSource, bool actorSource, bool materializationSource, int saveSourceFileCount)
        {
            _initialReadScheduling = initialReadScheduling;
            _stoppedBrowserMain = stoppedBrowserMain;
            _realmSource = realmSource;
            _actorSource = actorSource;
            _materializationSource = materializationSource;
            _saveSourceFileCount = saveSourceFileCount;
            Files = new FileSystemManager(_root, NullLogger<FileSystemManager>.Instance,
                PhysicalLoadTransactionOperations.Instance, new FileSystemManagerHooks
                {
                    BrowserOriginalAdmissionTimingObserver = (stage, _) =>
                    { if (_armed && stage == "physical-verification") _physicalVerifications++; },
                    CanonicalReadActivityObserver = path => { if (_armed) _reads.Add(path); },
                    BeforeMainBorrowRetainAsync = !admissionScheduling ? null : () =>
                        _armed && BeforeBorrow != null ? BeforeBorrow() : Task.CompletedTask,
                    BeforeCanonicalReadOpenAsync = !initialReadScheduling ? null : path =>
                        _armed && BeforeDirectOpen != null ? BeforeDirectOpen(path) : Task.CompletedTask,
                    AfterCanonicalReadInitialValidationAsync = !initialReadScheduling ? null : path =>
                        _armed && AfterInitialRead != null ? AfterInitialRead(path) : Task.CompletedTask,
                    // A mutable callback disables production reuse eligibility. Install it ONLY for drift.
                    AfterCanonicalReadAttemptAsync = !mutableMetaReadset ? null : path =>
                    {
                        if (_armed && path == MetaPath)
                        {
                            MetaAttempts++;
                            AfterMetaRead?.Invoke(MetaAttempts);
                        }
                        return Task.CompletedTask;
                    }
                });
            Assert.Equal(!mutableMetaReadset && !initialReadScheduling, Files.CanReuseCurrentSourceData);
        }

        internal static async Task<Fixture> CreateAsync(bool mutableMetaReadset = false, bool admissionScheduling = false, bool initialReadScheduling = false, bool stoppedBrowserMain = false, bool realmSource = false, bool actorSource = false, bool materializationSource = false, int saveSourceFileCount = 0)
        {
            var fixture = new Fixture(mutableMetaReadset, admissionScheduling, initialReadScheduling, stoppedBrowserMain, realmSource, actorSource, materializationSource, saveSourceFileCount);
            try { await fixture.PrepareAsync(); return fixture; }
            catch { await fixture.DisposeAsync(); throw; }
        }

        private async Task PrepareAsync()
        {
            Files.EnsureDirectoryStructure();
            if (_initialReadScheduling)
            {
                await Files.WriteFileAtomicAsync("game_state/inventory/items.json", """{"items":[],"equippedItems":{}}""");
                await Files.WriteFileAtomicAsync("game_state/inventory/item_bonds.json", """{"entries":[]}""");
            }
            await Files.WriteFileAtomicAsync("game_state/meta/soul_state.json",
                "{\"soulName\":\"Проверочная душа\",\"sessionId\":\"browser-source-session\",\"currentRealm\":\"Mortal World\",\"currentIncarnation\":1}");
            await Files.WriteFileAtomicAsync("game_state/factions/faction_core.json",
                "{\"factions\":[{\"factionId\":\"faction_present\",\"name\":\"Present faction\",\"relations\":[{\"targetFactionId\":\"faction_missing\"}]}]}");
            if (_saveSourceFileCount > 0)
            {
                var resources = ResourceBootstrapStateBuilder.BuildPristine();
                Assert.True(resources.IsValid);
                await Files.WriteFileAtomicAsync(ResourceMaterializationContract.DefinitionsPath, resources.Definitions!.ToCanonicalJson());
                await Files.WriteFileAtomicAsync(ResourceMaterializationContract.StatePath, resources.State!.ToCanonicalJson());
                await Files.WriteFileAtomicAsync(ResourceMaterializationContract.HistoryPath, resources.History!.ToCanonicalJson());
                await Files.WriteFileAtomicAsync(CanonicalResourceOwnerAuthorityComposer.AuthorityPath,
                    """{"schemaVersion":1,"historicalOwners":[],"capacityDrafts":[]}""");
                for (var i = 0; i < _saveSourceFileCount; i++)
                    await Files.WriteFileAtomicAsync($"lore/fixture/part-{i:D2}.txt", $"Точная запись источника {i:D2}.");
            }
            if (_realmSource)
                await Files.WriteFileAtomicAsync("game_state/meta/guardians.json", """{"guardians":[]}""");
            if (_actorSource)
            {
                await Files.WriteFileAtomicAsync("game_state/core/player_status.json", """{"currentCondition":"healthy","money":0}""");
                await Files.WriteFileAtomicAsync("game_state/npcs/npc_core.json", """{"UpdateNPCs":[]}""");
                await Files.WriteFileAtomicAsync("game_state/npcs/npc_activities.json", """{}""");
                await Files.WriteFileAtomicAsync("game_state/player/skills_active.json", """{"activeSkillChanges":[]}""");
                await Files.WriteFileAtomicAsync("game_state/player/skills_passive.json", """{"passiveSkillChanges":[]}""");
                await Files.WriteFileAtomicAsync("game_state/player/skill_mastery.json", """{"skillMasteryChanges":[]}""");
                await Files.WriteFileAtomicAsync("game_state/npcs/npc_skills.json", "{}");
                await Files.WriteFileAtomicAsync(TrainingRequestState.PendingRequestPath, """{"requests":[]}""");
            }
            if (_materializationSource)
            {
                await Files.WriteFileAtomicAsync("game_state/inventory/items.json", """{"items":[],"equippedItems":{}}""");
                await Files.WriteFileAtomicAsync("game_state/inventory/item_bonds.json", """{"entries":[]}""");
                await Files.WriteFileAtomicAsync("game_state/player/effects.json", """{"schemaVersion":1,"entries":[]}""");
                await Files.WriteFileAtomicAsync("game_state/player/wounds.json", """{"schemaVersion":1,"owner":{"realm":"mortal_world","ownerKind":"player","ownerId":"player_current"},"activeWounds":[]}""");
                await Files.WriteFileAtomicAsync("game_state/world/world_map.json", """{}""");
            }
            await Files.WriteFileAtomicAsync(MetaPath, "{\"reason\":\"Voluntary\",\"summary\":\"original current shape\"}");
            if (_stoppedBrowserMain)
            {
                var generation = Files.ObserveExistingHelperGeneration();
                var owner = new GmSessionRunIdentity(Files.BasePath, Guid.NewGuid().ToString("N"), generation,
                    1, GmSessionRunBackend.LinuxSupervisor, Guid.NewGuid().ToString("N"), "fixture-boot");
                var stopped = new GmSessionRunRecord(1, owner, GmSessionRunDisposition.Stopped,
                    new(owner, GmSessionRunStopKind.OwnedScopeEmpty, owner.BootId));
                var path = Path.Combine(Files.RuntimeRootPath, "gm-runs", "main.json");
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, GmSessionRunRecordCodec.Encode(stopped));
            }
            var binding = await SessionOperationContext.RunParticipatingCurrentSessionAsync(Files, async () =>
            {
                await using var lease = await Files.AcquireCanonicalWriteLeaseAsync();
                var queued = PendingPlayerActionService.PrepareQueued(Files, lease,
                    "Я читаю исходное письмо.", "browser-composer", DateTime.UtcNow.ToString("O"));
                var json = queued.ToJsonString();
                await Files.WriteFileAtomicAsync(lease, PendingPlayerActionService.PendingPath, json);
                return PendingPlayerActionService.Parse(json, Files.GetOrCreateSessionGeneration(lease)).Binding;
            });
            Runtime = GameEngineTurnLifecycleTests.CreateGameEngineRuntime(Files);
            Runtime.GameLoop.SetSession("browser-source-session", 0);
            _staged = await Runtime.Engine.StageBrowserOriginalForValidationAsync(binding, new TurnRequest
            {
                SessionId = Runtime.GameLoop.SessionId, RequestId = binding.ActionId, TurnNumber = 1,
                PlayerAction = binding.Action, Timestamp = DateTime.UtcNow.ToString("O"), PreGeneratedDices1d20 = [3, 17],
                ProgressionControl = new ProgressionControl { CurrentRealm = "Mortal World" }
            }, withRollback: true);
            Assert.Equal("staged", PendingPlayerActionService.Parse(_staged.Json, binding.Generation).Phase);
        }

        internal Task WithOriginalAsync(Func<GameEngine.PendingTurnSnapshotManifest, Task> body) =>
            SessionOperationContext.RunParticipatingExpectedSessionAsync(Files, _staged.Binding.Generation, async () =>
            {
                using var original = Files.BeginBrowserOriginalOperation(_staged.Binding, _staged);
                Original = original;
                Files.BeginBrowserOriginalProcessing(_staged);
                if (_saveSourceFileCount > 0)
                {
                    // The actual autosave producer runs after the real terminal
                    // processing phase publication; validation-only fixtures
                    // intentionally retain their previous staged phase.
                    await using var lease = await Files.AcquireCanonicalWriteLeaseAsync();
                    var state = await PendingPlayerActionService.ReadAsync(Files, lease);
                    Assert.NotNull(state);
                    Assert.Equal("staged", state.Phase);
                    Assert.Equal(_staged.Json, state.Json);
                    var processing = PendingPlayerActionService.CreatePhase(state, "terminalProcessing",
                        PendingPlayerActionService.StagingProof(_staged));
                    await PendingPlayerActionService.PublishAsync(Files, lease, state.Json, processing);
                    Assert.Equal("terminalProcessing", (await PendingPlayerActionService.ReadAsync(Files, lease))?.Phase);
                }
                // Produced manifest is DATA only. Both arms authenticate with the actual original/World scope.
                var manifest = JsonSerializer.Deserialize<GameEngine.PendingTurnSnapshotManifest>(
                    _staged.ManifestJson, LiveTurnPreparationService.ManifestJsonOptions)!;
                Assert.Equal(_staged.Binding.ActionId, manifest.RequestId);
                Assert.Equal(_staged.Binding.Generation, manifest.BrowserSessionGeneration);
                Assert.NotEmpty(manifest.Files);
                Assert.NotEmpty(manifest.RollbackBackups);
                Assert.Contains("game_state/factions/faction_core.json", manifest.Files.Keys);
                // Setup authenticity is proved by actual physical admission, never by the parsed override.
                var preflight = Assert.IsType<FileSystemManager.WorldValidationReadScope>(Files.BeginWorldValidationRead());
                try
                {
                    await preflight.OpenAsync();
                    Assert.True(preflight.MatchesOriginalFrame(manifest.SessionId, manifest.RequestId,
                        manifest.TurnNumber, manifest.ManifestPayloadHash));
                    preflight.RequireFullEndProof();
                }
                finally { await preflight.DisposeAsync(); }
                preflight.RequireOwnerAfterClose();
                Assert.False(File.Exists(Files.ResolvePath("game_state/control/pending_npc_trade_inventory_requests.json")));
                await body(manifest);
                return true;
            });

        internal FileSystemManager.BrowserOriginalOperationScope BeginAnotherActualOriginal()
        {
            var original = Files.BeginBrowserOriginalOperation(_staged.Binding, _staged);
            Files.BeginBrowserOriginalProcessing(_staged);
            return original;
        }

        internal async Task<Observation> ValidateAsync(GameEngine.PendingTurnSnapshotManifest manifest,
            GameStateValidationPhase phase, bool reserved)
        {
            // Independent per-arm services isolate all faction/Guardian context caches; neither arm primes the other.
            var validator = new ValidationService(Files, NullLogger<ValidationService>.Instance);
            using var snapshot = validator.UsePrevalidatedPendingTurnSnapshotScope(manifest);
            var before = Tree();
            Arm();
            List<ValidationIssue> issues;
            FileSystemManager.WorldValidationReadScope? physical = null;
            try
            {
                if (reserved)
                {
                    physical = Assert.IsType<FileSystemManager.WorldValidationReadScope>(Files.BeginWorldValidationRead());
                    await physical.OpenAsync();
                    Assert.True(physical.MatchesOriginalFrame(manifest.SessionId, manifest.RequestId,
                        manifest.TurnNumber, manifest.ManifestPayloadHash));
                }
                issues = await validator.ValidateGameStateAsync(phase);
                if (physical != null)
                {
                    physical.RequireFullEndProof();
                    physical.RequireNoPublicationDebt();
                }
            }
            finally
            {
                try
                {
                    if (physical != null)
                    {
                        await physical.DisposeAsync();
                        physical.RequireOwnerAfterClose();
                    }
                }
                finally { Disarm(); }
            }
            Assert.Equal(before, Tree());
            return new Observation(JsonSerializer.Serialize(issues), _reads.OrderBy(p => p, StringComparer.Ordinal).ToArray(),
                _physicalVerifications);
        }

        internal void Arm() { _reads.Clear(); MetaAttempts = _physicalVerifications = 0; _armed = true; }
        internal void Disarm() { _armed = false; AfterMetaRead = null; BeforeBorrow = null; AfterInitialRead = null; BeforeDirectOpen = null; }
        internal string[] Tree() => Directory.EnumerateFiles(Files.GameSessionPath, "*", SearchOption.AllDirectories)
            .OrderBy(p => p, StringComparer.Ordinal).Select(p =>
                Path.GetRelativePath(Files.GameSessionPath, p).Replace('\\', '/') + ":" + Convert.ToBase64String(File.ReadAllBytes(p))).ToArray();

        public async ValueTask DisposeAsync()
        {
            if (Runtime != null) await Runtime.AudioService.DisposeAsync();
            if (Path.GetDirectoryName(_root) != Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar) ||
                !Path.GetFileName(_root).StartsWith("boe-browser-source-reservation-", StringComparison.Ordinal))
                throw new InvalidOperationException("Cannot clean a foreign read-reservation fixture.");
            if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
        }
    }
}
