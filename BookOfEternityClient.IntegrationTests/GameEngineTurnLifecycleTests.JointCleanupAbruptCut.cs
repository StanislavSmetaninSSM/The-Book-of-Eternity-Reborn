using System.Text;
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

    private static readonly string[] JointCleanupCutRetainedPaths =
    [
        QteStoryPath, MortalQteDecisionPublication.StatePath, ResourceMaterializationContract.StatePath,
        ResourceMaterializationContract.HistoryPath, WoundCarrierCatalog.PlayerPath,
        WoundIdentityState.StatePath, WoundHistoryState.HistoryPath, CharacteristicsService.JointDerivedProjectionPath
    ];

    private async Task RunJointCleanupAbruptCutAsync(string root, Dictionary<string, byte[]?> paused,
        JsonObject context, string contextPath, string output, bool afterPrune = false, bool directStage = false, bool negativeControls = false)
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
            await RunMortalArchiveChildAsync("engine-mortal-joint-applied-cold", root, output, afterPrune ? 13 : 11, contextPath, 73, childTemp, childDeadlineSeconds: 90);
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
        Assert.Equal(44, fresh["stagedTurn"]!.GetValue<int>());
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
        Assert.False(File.Exists(Path.Combine(files.RuntimeRootPath, "trusted-local-publication-v1", "active.json")));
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

    private static void WriteJointCleanupAbruptWitnessAndExit(FileSystemManager files, string output, JsonObject context, bool entered)
    {
        Assert.True(entered);
        Assert.Equal(Path.GetFullPath(context["expectedRoot"]!.GetValue<string>()), Path.GetFullPath(files.BasePath));
        var storyHash = AssertJointCleanupCutPhysicalState(files, context);
        File.WriteAllText(output, JsonSerializer.Serialize(new
        {
            nonce = context["cutNonce"]!.GetValue<string>(), parentPid = context["parentProcessId"]!.GetValue<int>(),
            childPid = Environment.ProcessId, entered, storyHash, root = files.BasePath, afterPrune = context["afterPrune"]?.GetValue<bool>() == true,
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
        // Public cold read observes the already committed bytes without granting
        // authority to prune or accidentally blocking on structural debt.
        Assert.Equal(storyHash, MortalArchiveHash(Assert.IsType<byte[]>(await files.ReadFileBytesAsync(QteStoryPath))));
        AssertJointCleanupCutPhysicalState(files, context, storyHash);
        if (context["negativeControls"]?.GetValue<bool>() == true)
            await AssertJointCleanupColdRefusalsAsync(files, context, storyHash);
        var logger = new SpiritualLifecycleTestLogger();
        var runtime = CreateGameEngineRuntime(files, new QueuedConsoleInputSource([]),
            settings => { InertRealmSettings(settings); settings.AutosaveIntervalTurns = 0; }, logger: logger);
        await using var audio = runtime.AudioService;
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
}
