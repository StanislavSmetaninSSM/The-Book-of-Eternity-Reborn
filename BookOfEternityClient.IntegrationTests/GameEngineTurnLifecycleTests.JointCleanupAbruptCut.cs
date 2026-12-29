using System.Text;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using BookOfEternityClient.Configuration;
using BookOfEternityClient.Core;
using BookOfEternityClient.Models;
using BookOfEternityClient.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed partial class GameEngineTurnLifecycleTests
{
    [Fact]
    public Task GuaranteedTreatment_JointCleanupAbruptExitBeforePruneAllowsFreshOrdinaryTurn() =>
        RunJointCompletionControlAsync(false, pauseAppliedForCold: true,
            refusalScenario: "cleanup_after_commit_before_prune");

    [Fact]
    public Task GuaranteedTreatment_JointCleanupAbruptExitAfterPruneAllowsFreshOrdinaryTurn() =>
        RunJointCompletionControlAsync(false, pauseAppliedForCold: true,
            refusalScenario: "cleanup_after_prune_before_receipt_retire");

    [Fact]
    public Task GuaranteedTreatment_JointCleanupAbruptExitBeforePruneColdAdoptionThenDirectStage() =>
        RunJointCompletionControlAsync(false, pauseAppliedForCold: true,
            refusalScenario: "cleanup_before_prune_direct_stage");

    [Fact]
    public Task GuaranteedTreatment_JointCleanupColdReceiptRefusesChangedGenerationInventoryAndForeignFile() =>
        RunJointCompletionControlAsync(false, pauseAppliedForCold: true,
            refusalScenario: "cleanup_before_prune_negative_controls");

    [Fact]
    public Task GuaranteedTreatment_JointCleanupAbruptExitBeforeCommitRollsBackReceiptAndResumesOnce() =>
        RunJointCompletionControlAsync(false, pauseAppliedForCold: true,
            refusalScenario: "cleanup_before_commit_receipt_rollback");

    [Fact]
    public Task GuaranteedTreatment_JointCleanupColdSaveRetiresReceiptAndFreshLoadRestoresExactTurn() =>
        RunJointCompletionControlAsync(false, pauseAppliedForCold: true,
            refusalScenario: "cleanup_before_prune_save_then_cold_load");

    private static readonly string[] JointCleanupCutRetainedPaths =
    [
        QteStoryPath, MortalQteDecisionPublication.StatePath, ResourceMaterializationContract.StatePath,
        ResourceMaterializationContract.HistoryPath, WoundCarrierCatalog.PlayerPath,
        WoundIdentityState.StatePath, WoundHistoryState.HistoryPath, CharacteristicsService.JointDerivedProjectionPath
    ];

    private async Task RunJointCleanupAbruptCutAsync(string root, Dictionary<string, byte[]?> paused,
        JsonObject context, string contextPath, string output, bool afterPrune = false, bool directStage = false, bool negativeControls = false, bool precommit = false, bool saveLoad = false)
    {
        var manifest = ParseJsonObjectBytes(Assert.IsType<byte[]>(paused[LiveTurnPreparationService.PendingTurnSnapshotManifestPath]));
        var cleanupPaths = manifest["files"]!.AsObject().Select(pair => pair.Value!.GetValue<string>())
            .Concat(manifest["rollbackBackups"]!.AsObject().Select(pair => pair.Value!.GetValue<string>()))
            .Concat(new[] { LiveTurnPreparationService.PendingTurnSnapshotManifestPath, PendingTurnSnapshotAuthority.AuthorityPath,
                "input/turn_request.json", "ready/turn_complete.json", "ready/turn_error.json",
                "game_state/control/validation_repair_request.json", "game_state/control/validation_repair_ready.json",
                MortalWoundOpportunityAdapter.DecisionPath }).Distinct(StringComparer.Ordinal).ToArray();
        context["cutNonce"] = Guid.NewGuid().ToString("N");
        context["afterPrune"] = afterPrune;
        context["directStage"] = directStage;
        context["negativeControls"] = negativeControls;
        context["precommit"] = precommit;
        context["saveLoad"] = saveLoad;
        context["cleanupCutPaths"] = JsonSerializer.SerializeToNode(cleanupPaths);
        context["retainedCutHashes"] = JsonSerializer.SerializeToNode(JointCleanupCutRetainedPaths
            .Where(path => path != QteStoryPath).ToDictionary(path => path,
                path => paused.TryGetValue(path, out var bytes) && bytes is not null ? MortalArchiveHash(bytes) : null,
                StringComparer.Ordinal));
        await File.WriteAllTextAsync(contextPath, context.ToJsonString(SharedJsonOptions.PrettyCamelCaseUnsafeRelaxed));
        var childTemp = Path.Combine(_rootPath, "joint-cleanup-cut-temp");
        Directory.CreateDirectory(childTemp);
        using var tempOwner = new CleanupOwnedFixture(childTemp, line => _directGachaOutput?.WriteLine(line));
        try
        {
            await RunMortalArchiveChildAsync("engine-mortal-joint-applied-cold", root, output, precommit ? 14 : afterPrune ? 13 : 11, contextPath, 73, childTemp, childDeadlineSeconds: 90);
        }
        finally
        {
            WritePhysicalInjuryDiagnostic("joint_cleanup_cut_first_process", new
            {
                Witness = File.Exists(output) ? await File.ReadAllTextAsync(output) : null,
                Native = File.Exists(output + ".log") ? await File.ReadAllTextAsync(output + ".log") : null
            });
        }
        var cut = ParseJsonObjectBytes(await File.ReadAllBytesAsync(output));
        Assert.Equal(context["cutNonce"]!.GetValue<string>(), cut["nonce"]!.GetValue<string>());
        Assert.Equal(Environment.ProcessId, cut["parentPid"]!.GetValue<int>());
        Assert.NotEqual(Environment.ProcessId, cut["childPid"]!.GetValue<int>());
        Assert.True(cut["entered"]!.GetValue<bool>());
        AssertJointCleanupCutPhysicalState(_fs, context, cut["storyHash"]!.GetValue<string>());
        if (precommit) Assert.True(JsonNode.DeepEquals(cut["precommitJournal"], CaptureJointCleanupPrecommitJournal(_fs)));
        context["firstCut"] = cut.DeepClone();
        var resumeContext = contextPath + ".fresh";
        var resumeOutput = output + ".fresh";
        await File.WriteAllTextAsync(resumeContext, context.ToJsonString(SharedJsonOptions.PrettyCamelCaseUnsafeRelaxed));
        try
        {
            await RunMortalArchiveChildAsync("engine-mortal-joint-applied-cold", root, resumeOutput, 12, resumeContext, 0, childTemp, childDeadlineSeconds: 90);
        }
        finally
        {
            WritePhysicalInjuryDiagnostic("joint_cleanup_cut_fresh_process", new
            {
                Result = File.Exists(resumeOutput) ? await File.ReadAllTextAsync(resumeOutput) : null,
                Native = File.Exists(resumeOutput + ".log") ? await File.ReadAllTextAsync(resumeOutput + ".log") : null
            });
        }
        var fresh = ParseJsonObjectBytes(await File.ReadAllBytesAsync(resumeOutput));
        Assert.NotEqual(cut["childPid"]!.GetValue<int>(), fresh["pid"]!.GetValue<int>());
        if (saveLoad)
        {
            Assert.True(fresh["saved"]!.GetValue<bool>());
            Assert.Equal(cut["storyHash"]!.GetValue<string>(), fresh["storyHash"]!.GetValue<string>());
            context["saveCut"] = fresh.DeepClone();
            var loadContext = contextPath + ".load";
            var loadOutput = output + ".load";
            await File.WriteAllTextAsync(loadContext, context.ToJsonString(SharedJsonOptions.PrettyCamelCaseUnsafeRelaxed));
            try
            {
                await RunMortalArchiveChildAsync("engine-mortal-joint-applied-cold", root, loadOutput, 15,
                    loadContext, 0, childTemp, childDeadlineSeconds: 90);
            }
            finally
            {
                WritePhysicalInjuryDiagnostic("joint_cleanup_cut_cold_load_process", new
                {
                    Result = File.Exists(loadOutput) ? await File.ReadAllTextAsync(loadOutput) : null,
                    Native = File.Exists(loadOutput + ".log") ? await File.ReadAllTextAsync(loadOutput + ".log") : null
                });
            }
            var loaded = ParseJsonObjectBytes(await File.ReadAllBytesAsync(loadOutput));
            Assert.NotEqual(fresh["pid"]!.GetValue<int>(), loaded["pid"]!.GetValue<int>());
            Assert.NotEqual(cut["childPid"]!.GetValue<int>(), loaded["pid"]!.GetValue<int>());
            Assert.NotEqual(fresh["generation"]!.GetValue<string>(), loaded["generation"]!.GetValue<string>());
            Assert.Equal(44, loaded["stagedTurn"]!.GetValue<int>());
        }
        else Assert.Equal(44, fresh["stagedTurn"]!.GetValue<int>());
    }

    private static string? JointCleanupRawHash(FileSystemManager files, string relativePath)
    {
        var path = files.ResolvePath(relativePath);
        return File.Exists(path) ? MortalArchiveHash(File.ReadAllBytes(path)) : null;
    }

    private static string AssertJointCleanupCutPhysicalState(FileSystemManager files, JsonObject context,
        string? expectedStoryHash = null)
    {
        foreach (var row in context["cleanupCutPaths"]!.AsArray())
            Assert.Null(JointCleanupRawHash(files, row!.GetValue<string>()));
        Assert.Equal(context["generationSha256"]!.GetValue<string>(), MortalArchiveHash(File.ReadAllBytes(files.SessionGenerationPath)));
        foreach (var row in context["retainedCutHashes"]!.AsObject())
            Assert.Equal(row.Value?.GetValue<string>(), JointCleanupRawHash(files, row.Key));
        var root = files.ResolvePath(LiveTurnPreparationService.PendingTurnSnapshotDirectory);
        var afterPrune = context["afterPrune"]?.GetValue<bool>() == true;
        Assert.Equal(!afterPrune, Directory.Exists(root));
        if (!afterPrune) Assert.Empty(Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories));
        var precommit = context["precommit"]?.GetValue<bool>() == true;
        Assert.Equal(precommit, File.Exists(Path.Combine(files.RuntimeRootPath, "trusted-local-publication-v1", "active.json")));
        Assert.Equal(precommit, File.Exists(Path.Combine(files.RuntimeRootPath, "trusted-local-publication-v1", "commit.tmp")));
        var receipt = ParseJsonObjectBytes(File.ReadAllBytes(files.MortalJointCleanupReceiptPath));
        Assert.Equal(context["sessionId"]!.GetValue<string>(), receipt["SessionId"]!.GetValue<string>());
        Assert.Equal(context["requestId"]!.GetValue<string>(), receipt["RequestId"]!.GetValue<string>());
        Assert.Equal(43, receipt["Turn"]!.GetValue<int>());
        var story = File.ReadAllBytes(files.ResolvePath(QteStoryPath));
        var prefixLength = context["originalStoryLength"]!.GetValue<int>();
        Assert.Equal(context["originalStorySha256"]!.GetValue<string>(), MortalArchiveHash(story[..prefixLength]));
        var suffix = Encoding.UTF8.GetString(story.AsSpan(prefixLength)).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var row43 = StrictJsonAuthority.Deserialize<StoryEntry>(Assert.Single(suffix),
            SharedJsonOptions.PrettyCamelCaseUnsafeRelaxed, "joint cleanup abrupt settled story");
        Assert.NotNull(row43); Assert.Equal(43, row43!.Turn);
        Assert.Equal(context["scene"]!.GetValue<string>(), row43.Narrative);
        var actualHash = MortalArchiveHash(story);
        if (expectedStoryHash is not null) Assert.Equal(expectedStoryHash, actualHash);
        return actualHash;
    }

    private static JsonNode CaptureJointCleanupPrecommitJournal(FileSystemManager files)
    {
        var journalRoot = Path.Combine(files.RuntimeRootPath, "trusted-local-publication-v1");
        var originalBytes = File.ReadAllBytes(Path.Combine(journalRoot, "active.json"));
        var stagedBytes = File.ReadAllBytes(Path.Combine(journalRoot, "commit.tmp"));
        using var originalDoc = CleanupPublicationCut.Metadata(originalBytes);
        using var stagedDoc = CleanupPublicationCut.Metadata(stagedBytes);
        var original = originalDoc.RootElement;
        var staged = stagedDoc.RootElement;
        Assert.False(original.GetProperty("Committed").GetBoolean());
        Assert.True(staged.GetProperty("Committed").GetBoolean());
        Assert.Equal(original.GetProperty("TransactionId").GetString(), staged.GetProperty("TransactionId").GetString());

        var receiptBytes = File.ReadAllBytes(files.MortalJointCleanupReceiptPath);
        var receipt = Assert.IsType<MortalJointCleanupReceipt>(JsonSerializer.Deserialize<MortalJointCleanupReceipt>(receiptBytes));
        var expected = receipt.MissingPaths.ToDictionary(files.ResolvePath, path => path, StringComparer.Ordinal);
        expected.Add(files.MortalJointCleanupReceiptPath, "$receipt");
        var beforeHashes = new Dictionary<string, string?>(StringComparer.Ordinal);
        var stagedMembers = staged.GetProperty("Members").EnumerateArray().ToArray();
        var originalMembers = original.GetProperty("Members").EnumerateArray().ToArray();
        Assert.Equal(expected.Count, originalMembers.Length);
        Assert.Equal(originalMembers.Length, stagedMembers.Length);
        for (var i = 0; i < originalMembers.Length; i++)
        {
            var member = originalMembers[i];
            var path = member.GetProperty("Path").GetString()!;
            Assert.True(expected.TryGetValue(path, out var relative), "Unexpected member in actual cleanup journal.");
            Assert.Equal(path, stagedMembers[i].GetProperty("Path").GetString());
            var before = member.GetProperty("Before");
            var after = member.GetProperty("After");
            string? Hash(JsonElement image, string field) =>
                image.GetProperty(field).GetBoolean() ? image.GetProperty("Sha256").GetString() : null;
            var beforeHash = Hash(before, "Exists");
            var afterHash = Hash(after, "Exists");
            Assert.Equal(beforeHash, Hash(stagedMembers[i].GetProperty("Before"), "Exists"));
            Assert.Equal(afterHash, Hash(stagedMembers[i].GetProperty("After"), "Exists"));
            Assert.Equal(afterHash, File.Exists(path) ? MortalArchiveHash(File.ReadAllBytes(path)) : null);
            Assert.True(beforeHashes.TryAdd(relative!, beforeHash));
            if (relative == "$receipt") { Assert.Null(beforeHash); Assert.Equal(MortalArchiveHash(receiptBytes), afterHash); }
            else Assert.Null(afterHash);
        }
        return JsonSerializer.SerializeToNode(new
        {
            activeSha256 = MortalArchiveHash(originalBytes),
            stagedSha256 = MortalArchiveHash(stagedBytes),
            beforeHashes
        })!;
    }

    private static void WriteJointCleanupAbruptWitnessAndExit(FileSystemManager files, string output, JsonObject context, bool entered)
    {
        Assert.True(entered);
        Assert.Equal(Path.GetFullPath(context["expectedRoot"]!.GetValue<string>()), Path.GetFullPath(files.BasePath));
        var storyHash = AssertJointCleanupCutPhysicalState(files, context);
        File.WriteAllText(output, JsonSerializer.Serialize(new
        {
            nonce = context["cutNonce"]!.GetValue<string>(), parentPid = context["parentProcessId"]!.GetValue<int>(),
            childPid = Environment.ProcessId, entered, storyHash, root = files.BasePath, afterPrune = context["afterPrune"]?.GetValue<bool>() == true,
            precommitJournal = context["precommit"]?.GetValue<bool>() == true ? CaptureJointCleanupPrecommitJournal(files) : null,
            BinaryPins = MortalArchiveBinaryPins()
        }));
        Console.Out.Flush(); Console.Error.Flush();
        Environment.Exit(73);
    }

    private static async Task AssertJointCleanupColdRefusalsAsync(FileSystemManager files, JsonObject context, string storyHash)
    {
        var receiptPath = files.MortalJointCleanupReceiptPath;
        var original = File.ReadAllBytes(receiptPath);
        var receipt = Assert.IsType<MortalJointCleanupReceipt>(JsonSerializer.Deserialize<MortalJointCleanupReceipt>(original));
        var snapshotRoot = files.ResolvePath(LiveTurnPreparationService.PendingTurnSnapshotDirectory);

        async Task RefusedAsync(string name, string expected, byte[] expectedReceipt)
        {
            var failure = await Record.ExceptionAsync(async () =>
            {
                await using var lease = await files.AcquireCanonicalWriteLeaseAsync();
            });
            Assert.NotNull(failure);
            Assert.Contains(expected, failure!.ToString());
            Assert.Equal(expectedReceipt, File.ReadAllBytes(receiptPath));
            Assert.True(Directory.Exists(snapshotRoot));
            Assert.False(File.Exists(Path.Combine(files.RuntimeRootPath, "trusted-local-publication-v1", "active.json")));
            foreach (var path in context["cleanupCutPaths"]!.AsArray())
                Assert.Null(JointCleanupRawHash(files, path!.GetValue<string>()));
            foreach (var row in context["retainedCutHashes"]!.AsObject())
                Assert.Equal(row.Value?.GetValue<string>(), JointCleanupRawHash(files, row.Key));
            Assert.Equal(storyHash, JointCleanupRawHash(files, QteStoryPath));
            Assert.Equal(context["generationSha256"]!.GetValue<string>(), MortalArchiveHash(File.ReadAllBytes(files.SessionGenerationPath)));
            Console.WriteLine(JsonSerializer.Serialize(new { Boundary = "joint_cleanup_cold_refusal", Observation = new
            { name, failure = failure.ToString(), receiptSha256 = MortalArchiveHash(expectedReceipt), storyHash } }));
        }

        // Test-owned mutations occur only in this disposable native fixture,
        // between separate real acquisition attempts. Never restore on failure
        // or delete unknown files; verify exact refusal before each restoration.
        var foreignPath = Path.Combine(snapshotRoot, "foreign-joint-cleanup.test");
        var foreignBytes = Encoding.UTF8.GetBytes("not in the retired signed cohort");
        Assert.False(File.Exists(foreignPath));
        await File.WriteAllBytesAsync(foreignPath, foreignBytes);
        await RefusedAsync("foreign_file", "Private joint cleanup contains new or unknown snapshot content.", original);
        Assert.Equal(foreignBytes, File.ReadAllBytes(foreignPath));
        File.Delete(foreignPath);
        AssertJointCleanupCutPhysicalState(files, context, storyHash);

        var wrongGeneration = FileSystemManager.SerializeJointCleanupReceipt(receipt with { Generation = Guid.NewGuid().ToString("N") });
        await File.WriteAllBytesAsync(receiptPath, wrongGeneration);
        await RefusedAsync("changed_generation", "Private joint cleanup receipt belongs to another generation.", wrongGeneration);
        await File.WriteAllBytesAsync(receiptPath, original);
        AssertJointCleanupCutPhysicalState(files, context, storyHash);

        var malformed = FileSystemManager.SerializeJointCleanupReceipt(receipt with
        {
            MissingPaths = receipt.MissingPaths.Where(path => path != LiveTurnPreparationService.PendingTurnSnapshotManifestPath).ToArray()
        });
        await File.WriteAllBytesAsync(receiptPath, malformed);
        await RefusedAsync("malformed_inventory", "Invalid private joint cleanup inventory.", malformed);
        await File.WriteAllBytesAsync(receiptPath, original);
        AssertJointCleanupCutPhysicalState(files, context, storyHash);
    }

    private static async Task WriteJointCleanupFreshOwnerProbeAsync(string root, string output, JsonObject context)
    {
        var files = new FileSystemManager(root, NullLogger<FileSystemManager>.Instance);
        var first = context["firstCut"]!.AsObject();
        var storyHash = first["storyHash"]!.GetValue<string>();
        AssertJointCleanupCutPhysicalState(files, context, storyHash);
        var precommit = context["precommit"]?.GetValue<bool>() == true;
        if (precommit)
        {
            var actualJournal = CaptureJointCleanupPrecommitJournal(files);
            Assert.True(JsonNode.DeepEquals(first["precommitJournal"], actualJournal));
            // First real ordinary mutable acquisition must recover the existing
            // uncommitted journal; never synthesize or replay its members.
            await using (var recoveryLease = await files.AcquireCanonicalWriteLeaseAsync())
            {
                foreach (var row in actualJournal["beforeHashes"]!.AsObject())
                {
                    var path = row.Key == "$receipt" ? files.MortalJointCleanupReceiptPath : files.ResolvePath(row.Key);
                    Assert.Equal(row.Value?.GetValue<string>(), File.Exists(path) ? MortalArchiveHash(File.ReadAllBytes(path)) : null);
                }
                Assert.False(File.Exists(files.MortalJointCleanupReceiptPath));
                Assert.False(File.Exists(Path.Combine(files.RuntimeRootPath, "trusted-local-publication-v1", "active.json")));
                Assert.False(File.Exists(Path.Combine(files.RuntimeRootPath, "trusted-local-publication-v1", "commit.tmp")));
                Assert.True(Directory.Exists(files.ResolvePath(LiveTurnPreparationService.PendingTurnSnapshotDirectory)));
                Assert.Equal(storyHash, JointCleanupRawHash(files, QteStoryPath));
                Assert.Equal(context["generationSha256"]!.GetValue<string>(), MortalArchiveHash(File.ReadAllBytes(files.SessionGenerationPath)));
                foreach (var row in context["retainedCutHashes"]!.AsObject())
                    Assert.Equal(row.Value?.GetValue<string>(), JointCleanupRawHash(files, row.Key));
                Console.WriteLine(JsonSerializer.Serialize(new { Boundary = "joint_cleanup_precommit_rollback_exact", Observation = new
                { receiptAbsent = true, exactBeforeMembers = actualJournal["beforeHashes"]!.AsObject().Count, storyHash } }));
            }
        }
        else
        {
            // Public cold read observes the already committed bytes without granting
            // authority to prune or accidentally blocking on structural debt.
            Assert.Equal(storyHash, MortalArchiveHash(Assert.IsType<byte[]>(await files.ReadFileBytesAsync(QteStoryPath))));
            AssertJointCleanupCutPhysicalState(files, context, storyHash);
            if (context["negativeControls"]?.GetValue<bool>() == true)
                await AssertJointCleanupColdRefusalsAsync(files, context, storyHash);
        }
        var logger = new SpiritualLifecycleTestLogger();
        var runtime = CreateGameEngineRuntime(files, new QueuedConsoleInputSource([]),
            settings => { InertRealmSettings(settings); settings.AutosaveIntervalTurns = 0; }, logger: logger);
        await using var audio = runtime.AudioService;
        if (context["saveLoad"]?.GetValue<bool>() == true)
        {
            await WriteJointCleanupSaveProbeAsync(files, runtime, output, context, storyHash);
            return;
        }
        var directStage = context["directStage"]?.GetValue<bool>() == true;
        string generation;
        await using (var lease = await files.AcquireCanonicalWriteLeaseAsync(directStage
            ? CanonicalWritePurpose.PublicationReadQuiescence : CanonicalWritePurpose.SessionMutation))
        {
            generation = files.ReadLocalGenerationSnapshot(lease).Binding.Id!;
        }
        bool? handled = null;
        if (directStage)
        {
            // Refresh actual state through read quiescence. Production story
            // adoption (ReadLatestTurnAsync) takes its own ordinary lease, so
            // prove recovery there, then Stage directly without late-idle.
            await SessionOperationContext.RunParticipatingExpectedSessionAsync(files, generation, async () =>
            {
                await using (var readLease = await files.AcquireCanonicalWriteLeaseAsync(CanonicalWritePurpose.PublicationReadQuiescence))
                    await runtime.StateManager.RefreshGameStateReadOnlyAsync(readLease);
                Assert.False(string.IsNullOrWhiteSpace(runtime.StateManager.CurrentState.SessionId));
                AssertJointCleanupCutPhysicalState(files, context, storyHash);
                await runtime.Engine.BindCurrentSessionRuntimeFromRefreshedStateAsync();
                Assert.False(File.Exists(files.MortalJointCleanupReceiptPath));
                Assert.False(Directory.Exists(files.ResolvePath(LiveTurnPreparationService.PendingTurnSnapshotDirectory)));
                return true;
            });
        }
        else
        {
            await JointLateTerminalFixture.RefreshAndAdoptAsync(runtime, files, generation);
            handled = await runtime.Engine.ProcessLateTerminalAndIdleTransitionsForCurrentSessionAsync();
            Assert.False(handled);
            Assert.False(File.Exists(files.MortalJointCleanupReceiptPath));
            Assert.False(Directory.Exists(files.ResolvePath(LiveTurnPreparationService.PendingTurnSnapshotDirectory)));
        }
        Assert.Equal(context["sessionId"]!.GetValue<string>(), runtime.GameLoop.SessionId);
        Assert.Equal(43, runtime.GameLoop.TurnNumber);
        Assert.Equal(storyHash, JointCleanupRawHash(files, QteStoryPath));
        foreach (var row in context["retainedCutHashes"]!.AsObject())
            Assert.Equal(row.Value?.GetValue<string>(), JointCleanupRawHash(files, row.Key));
        Exception? failure = null;
        int? stagedTurn = null;
        try
        {
            await SessionOperationContext.RunParticipatingExpectedSessionAsync(files, generation, async () =>
            {
                if (directStage)
                {
                    Assert.False(File.Exists(files.MortalJointCleanupReceiptPath));
                    Assert.False(Directory.Exists(files.ResolvePath(LiveTurnPreparationService.PendingTurnSnapshotDirectory)));
                }
                Assert.NotNull(await InvokePrivateTaskNullableResultAsync(runtime.Engine, "StagePlayerTurnAsync", "Продолжить разговор.", null, null));
                Assert.False(File.Exists(files.MortalJointCleanupReceiptPath)); // before any observer's mutable acquisition
                await using var lease = await files.AcquireCanonicalWriteLeaseAsync();
                var read = PendingTurnSnapshotReader.ReadCurrent(files, lease,
                    new PendingTurnSnapshotPathSelection(["game_state/meta/soul_state.json"], [MortalQteDecisionPublication.StatePath]));
                Assert.True(read.Success, DescribeValidationIssues(read.Issues));
                stagedTurn = read.Snapshot!.TurnNumber;
                Assert.Equal(44, stagedTurn);
                Assert.NotEqual(context["requestId"]!.GetValue<string>(), read.Snapshot.RequestId);
                Assert.Equal(context["retainedCutHashes"]![MortalQteDecisionPublication.StatePath]!.GetValue<string>(),
                    MortalArchiveHash(read.Snapshot.ReadRequiredBytes(MortalQteDecisionPublication.StatePath)));
                return true;
            });
        }
        catch (Exception error) { failure = error; throw; }
        finally
        {
            File.WriteAllText(output, JsonSerializer.Serialize(new
            {
                pid = Environment.ProcessId, stagedTurn, handled, directStage, failure = failure?.ToString(),
                EngineDiagnostics = logger.Describe(), storyHash = JointCleanupRawHash(files, QteStoryPath)
            }));
        }
        Assert.Equal(storyHash, JointCleanupRawHash(files, QteStoryPath));
        foreach (var row in context["retainedCutHashes"]!.AsObject())
            Assert.Equal(row.Value?.GetValue<string>(), JointCleanupRawHash(files, row.Key));
    }

    private static async Task WriteJointCleanupSaveProbeAsync(FileSystemManager files, GameEngineTestRuntime runtime,
        string output, JsonObject context, string storyHash)
    {
        string generation;
        await using (var readLease = await files.AcquireCanonicalWriteLeaseAsync(CanonicalWritePurpose.PublicationReadQuiescence))
        {
            generation = files.ReadLocalGenerationSnapshot(readLease).Binding.Id!;
            await runtime.StateManager.RefreshGameStateReadOnlyAsync(readLease);
        }
        AssertJointCleanupCutPhysicalState(files, context, storyHash);
        Assert.Equal(context["sessionId"]!.GetValue<string>(), runtime.StateManager.CurrentState.SessionId);
        var saveDirectory = files.ResolvePath("saves/manual_saves");
        var before = Directory.GetFiles(saveDirectory, "*.zip").ToDictionary(path => path,
            path => MortalArchiveHash(File.ReadAllBytes(path)), StringComparer.Ordinal);
        var save = GetPrivateField<SaveLoadService>(runtime.Engine, "_saveLoad");
        // Save itself is the first ordinary mutable consumer; no pre-save Bind,
        // catalog, explicit recovery API, or idle operation can settle debt.
        Assert.True(await save.SaveGameAsync("joint_cleanup_after_crash", "Recovered exact joint turn", turnNumber: 43));
        Assert.False(File.Exists(files.MortalJointCleanupReceiptPath));
        Assert.False(Directory.Exists(files.ResolvePath(LiveTurnPreparationService.PendingTurnSnapshotDirectory)));
        Assert.Equal(context["generationSha256"]!.GetValue<string>(), MortalArchiveHash(File.ReadAllBytes(files.SessionGenerationPath)));
        Assert.Equal(storyHash, JointCleanupRawHash(files, QteStoryPath));
        foreach (var row in context["retainedCutHashes"]!.AsObject())
            Assert.Equal(row.Value?.GetValue<string>(), JointCleanupRawHash(files, row.Key));
        foreach (var pair in before) Assert.Equal(pair.Value, MortalArchiveHash(File.ReadAllBytes(pair.Key)));
        var archivePath = Assert.Single(Directory.GetFiles(saveDirectory, "*.zip").Except(before.Keys, StringComparer.Ordinal));
        using (var archive = ZipFile.OpenRead(archivePath))
        {
            Assert.DoesNotContain(archive.Entries, entry => entry.FullName.Contains(".boe_runtime", StringComparison.Ordinal) ||
                entry.FullName.Contains("mortal-joint-terminal-cleanup", StringComparison.Ordinal) ||
                entry.FullName.Contains("pending_turn_snapshot", StringComparison.Ordinal));
            Assert.Equal(storyHash, MortalArchiveHash(Assert.IsType<byte[]>(MortalArchiveEntryBytes(archive, QteStoryPath))));
            foreach (var row in context["retainedCutHashes"]!.AsObject())
            {
                var bytes = MortalArchiveEntryBytes(archive, row.Key);
                Assert.Equal(row.Value?.GetValue<string>(), bytes is null ? null : MortalArchiveHash(bytes));
            }
        }
        File.WriteAllText(output, JsonSerializer.Serialize(new
        {
            pid = Environment.ProcessId, saved = true, generation, archivePath,
            archiveSha256 = MortalArchiveHash(File.ReadAllBytes(archivePath)), storyHash
        }));
    }

    private static async Task WriteJointCleanupColdLoadProbeAsync(string root, string output, JsonObject context)
    {
        var files = new FileSystemManager(root, NullLogger<FileSystemManager>.Instance);
        var cut = context["saveCut"]!.AsObject();
        var archive = cut["archivePath"]!.GetValue<string>();
        var storyHash = cut["storyHash"]!.GetValue<string>();
        Assert.Equal(cut["archiveSha256"]!.GetValue<string>(), MortalArchiveHash(File.ReadAllBytes(archive)));
        Assert.False(File.Exists(files.MortalJointCleanupReceiptPath));
        var runtime = CreateGameEngineRuntime(files, new QueuedConsoleInputSource([]),
            settings => { InertRealmSettings(settings); settings.AutosaveIntervalTurns = 0; });
        await using var audio = runtime.AudioService;
        var load = await InvokePrivateAsync<LoadReplacementResult>(runtime.Engine, "LoadSelectedSaveAndRebindRuntimeAsync", archive);
        Assert.Equal(LoadReplacementDisposition.Committed, load.Disposition);
        Assert.Null(load.Failure);
        Assert.False(load.ContinuationBlocked);
        Assert.NotEqual(cut["generation"]!.GetValue<string>(), load.EstablishedGeneration);
        Assert.Equal(context["sessionId"]!.GetValue<string>(), runtime.GameLoop.SessionId);
        Assert.Equal(43, runtime.GameLoop.TurnNumber);
        Assert.Equal(storyHash, JointCleanupRawHash(files, QteStoryPath));
        foreach (var row in context["retainedCutHashes"]!.AsObject())
            Assert.Equal(row.Value?.GetValue<string>(), JointCleanupRawHash(files, row.Key));
        Assert.False(File.Exists(files.MortalJointCleanupReceiptPath));
        Assert.False(Directory.Exists(files.ResolvePath(LiveTurnPreparationService.PendingTurnSnapshotDirectory)));
        int? stagedTurn = null;
        await SessionOperationContext.RunParticipatingExpectedSessionAsync(files, load.EstablishedGeneration!, async () =>
        {
            Assert.NotNull(await InvokePrivateTaskNullableResultAsync(runtime.Engine, "StagePlayerTurnAsync", "Продолжить разговор.", null, null));
            await using var lease = await files.AcquireCanonicalWriteLeaseAsync();
            var read = PendingTurnSnapshotReader.ReadCurrent(files, lease,
                new PendingTurnSnapshotPathSelection(["game_state/meta/soul_state.json"], [MortalQteDecisionPublication.StatePath]));
            Assert.True(read.Success, DescribeValidationIssues(read.Issues));
            stagedTurn = read.Snapshot!.TurnNumber;
            Assert.Equal(44, stagedTurn);
            Assert.NotEqual(context["requestId"]!.GetValue<string>(), read.Snapshot.RequestId);
            return true;
        });
        Assert.Equal(storyHash, JointCleanupRawHash(files, QteStoryPath));
        File.WriteAllText(output, JsonSerializer.Serialize(new
        { pid = Environment.ProcessId, generation = load.EstablishedGeneration, stagedTurn, storyHash, loaded = true }));
    }
}
