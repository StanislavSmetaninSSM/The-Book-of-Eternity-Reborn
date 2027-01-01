using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using Xunit.Abstractions;

namespace BookOfEternityClient.Tests;

/// <summary>
/// Measures real phase/story owners using independent copies of actual observed DATA.
/// </summary>
public sealed class JointAppliedStoryComponentTests
{
    private readonly ITestOutputHelper _output;

    /// <summary>
    /// Selects the uncapped per-case diagnostic output.
    /// </summary>
    /// <param name="output">
    /// The current case's output writer; all timing records are retained even when assertions fail.
    /// </param>
    public JointAppliedStoryComponentTests(ITestOutputHelper output) => _output = output;

    /// <summary>
    /// Appends through the real story owner, verifies exact repeat, then rejects changed story bytes.
    /// </summary>
    /// <returns>
    /// Completion after current original/phase/story proofs and refusal, without full game setup.
    /// </returns>
    [Fact]
    public Task ActualAppliedData_AppendsOnceThenRefusesStoryDrift() => RunAsync(false);

    /// <summary>
    /// Refuses changed accepted narrative without appending or mutating other game data.
    /// </summary>
    /// <returns>
    /// Completion after genuine initial phase proof and changed-source refusal on an independent root.
    /// </returns>
    [Fact]
    public Task ActualAppliedData_RefusesChangedNarrativeWithoutAppend() => RunAsync(true);

    /// <summary>
    /// Refuses a changed source during the retained post-append readback without returning a proof.
    /// </summary>
    /// <returns>
    /// Completion after publication uncertainty and preservation of the deliberately changed game images.
    /// </returns>
    [Fact]
    public Task ActualAppliedData_RefusesDriftDuringRetainedReadback() => RunAsync(false, true);

    /// <summary>
    /// Reuses only progression DATA between the real completed proof and phase reader on an independent file copy.
    /// </summary>
    /// <returns>
    /// Completion after one source body, one reuse, unchanged files and owned scope closure.
    /// </returns>
    [Fact]
    public Task ActualAppliedData_PhaseReaderReusesProgressionBody() => RunAsync(false, phaseOnly: true);

    /// <summary>
    /// Profiles actual story-source stages on current native Linux DATA without a game engine,
    /// arbitrary timing callback or reduced authority checks. The archive is never a grant.
    /// </summary>
    [Fact]
    public async Task LinuxAppliedData_ProfilesCurrentStorySourcesPassively()
    {
        Assert.True(OperatingSystem.IsLinux());
        var input = JointAppliedDataTemplate.ResolveCurrent();
        var archiveHash = input.ArchiveSha256;
        var owned = Path.Combine(Path.GetTempPath(), "boe-linux-story-profile-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(owned);
        using var cleanup = new CleanupOwnedFixture(owned, _output.WriteLine);
        var root = Path.Combine(owned, "copy");
        var manifest = JointAppliedDataTemplate.Materialize(input, root);
        var timings = new OperationTimingAccumulator();
        var files = new FileSystemManager(root, NullLogger<FileSystemManager>.Instance,
            PhysicalLoadTransactionOperations.Instance, new FileSystemManagerHooks { PassiveOperationTimings = timings });
        Assert.True(files.CanReuseCurrentSourceData);
        Assert.False(files.HasOperationTimingObserver);
        var projectionCounts = new List<(string Stage, long Proofs, long Recompositions, long ExpectedFreshProofs)>();
        var historyParseCounts = new List<(string Stage, long Proofs, long SecondParses, long Reuses)>();

        async Task<T> Observe<T>(string stage, Func<Task<T>> execute, int expectedStoryReads)
        {
            using var window = timings.StartWindow();
            T result;
            try { result = await execute(); }
            finally
            {
                window.Dispose();
                var observed = window.Capture();
                _output.WriteLine("JOINT_LINUX_STORY_PHASE_PROFILE " +
                    JsonSerializer.Serialize(new { Stage = stage, Timing = observed }));
            }
            var completed = window.Capture();
            Assert.True(completed.Complete);
            var source = completed.Rows.SingleOrDefault(row => row.Name == "JointStorySource.VerifyCurrentSessionOperation");
            Assert.Equal(expectedStoryReads, source?.Started ?? 0);
            Assert.Equal(source?.Started ?? 0, source?.Completed ?? 0);
            // Each story read must have two independently fresh complete
            // proofs: entry and exit. The inner presentation consumes the
            // entry proof's detached receipt/output DATA, not two extra
            // complete proofs within the same already-bracketed read. The
            // separate observer route below keeps all original boundaries.
            var proofs = Assert.Single(completed.Rows, row => row.Name == "JointProof.RecoverStableMarkerAsync");
            var recompositions = Assert.Single(completed.Rows, row => row.Name == "JointProof.ProjectOriginalQteData");
            var expectedFreshProofs = expectedStoryReads == 0 ? 1L : expectedStoryReads * 2L;
            Assert.Equal(proofs.Started, proofs.Completed);
            Assert.Equal(recompositions.Started, recompositions.Completed);
            foreach (var historyScope in new[]
            {
                "JointProof.ReadCurrentTreatmentHistoryAsync", "JointProof.ParseCurrentTreatmentHistory",
                "JointProof.ParseSignedTreatmentHistory", "JointQteProjection.ParseSignedWoundHistory",
                "JointReceiptPartition.ParseSignedHistory", "JointReceiptPartition.ReadCurrentHistory",
                "JointReceiptPartition.CompareHistoryPrefix"
            })
            {
                var metric = Assert.Single(completed.Rows, row => row.Name == historyScope);
                Assert.Equal(proofs.Started, metric.Started);
                Assert.Equal(metric.Started, metric.Completed);
            }
            projectionCounts.Add((stage, proofs.Started, recompositions.Started, expectedFreshProofs));
            var secondParse = completed.Rows.SingleOrDefault(row => row.Name == "JointReceiptPartition.ParseCurrentHistory");
            var reuse = completed.Rows.SingleOrDefault(row => row.Name == "JointReceiptPartition.ReuseCurrentHistoryParse");
            Assert.Equal(secondParse?.Started ?? 0, secondParse?.Completed ?? 0);
            Assert.Equal(reuse?.Started ?? 0, reuse?.Completed ?? 0);
            historyParseCounts.Add((stage, proofs.Started, secondParse?.Started ?? 0, reuse?.Started ?? 0));
            return result;
        }

        try
        {
            await using var lease = await files.AcquireCanonicalWriteLeaseAsync();
            var generation = files.ReadExistingSessionGeneration(lease);
            Assert.False(string.IsNullOrWhiteSpace(generation));
            var generationBefore = File.ReadAllBytes(files.SessionGenerationPath);
            var before = CaptureImages(root);
            await SessionOperationContext.RunBoundAsync(files, generation!, lease, async () =>
            {
                var tuple = manifest["Provenance"]!["Original"]!.AsObject();
                var phase = await Observe("Phase", () => MortalQteDecisionPublication.ReadJointProgressionPhaseAsync(
                    files, lease, tuple["SessionId"]!.GetValue<string>(), tuple["RequestId"]!.GetValue<string>(),
                    tuple["SnapshotToken"]!.GetValue<string>(), tuple["TurnNumber"]!.GetValue<int>()), 0);
                Assert.Equal("applied", phase.Phase);
                var story = new StoryService(files, NullLogger<StoryService>.Instance);
                var original = await Observe("OriginalRead", () => story.ReadMortalJointStoryAsync(lease, phase), 1);
                Assert.Equal(StoryService.MortalJointStoryDisposition.OriginalUnappended, original.Disposition);
                Assert.Null(original.Proof);
                Assert.Equal(before.OrderBy(row => row.Key), CaptureImages(root).OrderBy(row => row.Key));

                var append = await Observe("Append", () => story.AppendMortalJointStoryAsync(lease, phase), 3);
                Assert.True(append.Disposition == StoryService.MortalJointStoryDisposition.AppendedAndVerified, append.Failure);
                var proof = Assert.IsType<StoryService.MortalJointStoryProof>(append.Proof);
                var after = CaptureImages(root);
                var storyRelative = Path.GetRelativePath(root, files.ResolvePath(proof.StoryPath));
                Assert.Equal(before.Where(row => row.Key != storyRelative).OrderBy(row => row.Key),
                    after.Where(row => row.Key != storyRelative).OrderBy(row => row.Key));
                Assert.Equal(proof.AfterBytes, File.ReadAllBytes(files.ResolvePath(proof.StoryPath)));
                Assert.NotEqual(before.GetValueOrDefault(storyRelative), after[storyRelative]);

                await Observe("ValidateProof", async () =>
                { await proof.ValidateCurrentAsync(files, lease); return true; }, 1);
                var repeated = await Observe("RetainedRead", () => story.ReadMortalJointStoryAsync(lease, phase), 2);
                Assert.True(repeated.Disposition == StoryService.MortalJointStoryDisposition.AlreadyAppended, repeated.Failure);
                Assert.Equal(proof.RowJson, Assert.IsType<StoryService.MortalJointStoryProof>(repeated.Proof).RowJson);
                Assert.Equal(proof.AfterBytes, repeated.Proof!.AfterBytes);
                Assert.Equal(after.OrderBy(row => row.Key), CaptureImages(root).OrderBy(row => row.Key));
                Assert.Equal(generationBefore, File.ReadAllBytes(files.SessionGenerationPath));
                Assert.Equal(generation, files.ReadExistingSessionGeneration(lease));

                // An actual signed original and current receipt/wound, not a
                // manufactured projection. Parity reads remain outside the
                // measured production windows.
                var signed = MortalQteWoundOpportunityProjection.ReadSnapshot(files, lease);
                var freshSigned = MortalQteWoundOpportunityProjection.ReadSnapshot(files, lease);
                var currentHistoryText = await files.ReadFileAsync(lease, WoundHistoryState.HistoryPath);
                Assert.NotNull(currentHistoryText);
                var (parsedCurrent, currentComparison) = MortalQteDecisionPublication.CurrentHistoryComparison.Parse(signed, currentHistoryText);
                Assert.True(parsedCurrent.IsValid);
                Assert.NotNull(currentComparison);
                Assert.Same(parsedCurrent, currentComparison.TryReuse(signed,
                    files.ReadFileSync(lease, WoundHistoryState.HistoryPath)));
                Assert.Null(currentComparison.TryReuse(freshSigned, currentHistoryText));
                Assert.Null(currentComparison.TryReuse(signed, currentHistoryText + " "));
                Assert.Null(currentComparison.TryReuse(signed, null));
                var missing = MortalQteDecisionPublication.CurrentHistoryComparison.Parse(signed, null);
                var malformed = MortalQteDecisionPublication.CurrentHistoryComparison.Parse(signed, "{");
                Assert.False(missing.Parsed.IsValid);
                Assert.Null(missing.Comparison);
                Assert.False(malformed.Parsed.IsValid);
                Assert.Null(malformed.Comparison);
                var signedHistory = WoundHistoryState.Parse(MortalQteWoundOpportunityProjection.ReadObservedRoot(
                    signed, WoundHistoryState.HistoryPath), WoundHistoryState.HistoryPath);
                Assert.True(signedHistory.IsValid);
                _output.WriteLine("JOINT_LINUX_SIGNED_HISTORY_SHAPE " + JsonSerializer.Serialize(new
                {
                    Rows = signedHistory.State!.Transitions.Count,
                    ResultRows = signedHistory.State.Transitions.Count(row => row.TransitionResult is not null)
                }));
                var (offered, comparison) = MortalQteWoundOpportunityProjection.CompletedOriginalComparison.Capture(signed);
                Assert.True(JsonNode.DeepEquals(MortalQteWoundOpportunityProjection.Project(signed), offered));
                var marker = JsonNode.Parse((await files.ReadFileAsync(lease, MortalQteDecisionPublication.StatePath))!)!.AsObject();
                var basis = MortalJointAcceptedOutputBasis.Read(marker["outputBinding"]);
                var receiptState = MortalWoundOpportunityReceiptState.Parse(
                    await files.ReadFileAsync(lease, MortalWoundOpportunityReceiptState.StatePath),
                    MortalWoundOpportunityReceiptState.StatePath);
                Assert.True(receiptState.IsValid, JsonSerializer.Serialize(receiptState.Issues));
                var receipt = Assert.Single(receiptState.State!.Receipts,
                    item => item.ReceiptId == marker["receiptId"]!.GetValue<string>());
                async Task<JsonObject?> Carrier(string path)
                {
                    var text = await files.ReadFileAsync(lease, path);
                    return text is null ? null : JsonNode.Parse(text)!.AsObject();
                }
                var carriers = WoundCarrierCatalog.Build(new(
                    await Carrier(WoundCarrierCatalog.PlayerPath), await Carrier(WoundCarrierCatalog.NpcPath),
                    await Carrier(WoundCarrierCatalog.EnemiesPath), await Carrier(WoundCarrierCatalog.AlliesPath),
                    await Carrier(WoundCarrierCatalog.AfterlifeProfilesPath)));
                Assert.Empty(carriers.Issues);
                Assert.True(carriers.TryResolveOne(basis.WoundId, out var acquired));
                Assert.True(MortalQteWoundOpportunityProjection.MatchesMaterializedOutputReference(
                    signed, receipt, acquired.Wound, basis.LocalWoundRef));
                Assert.True(comparison.Matches(signed, receipt, acquired.Wound, basis.LocalWoundRef));
                Assert.False(comparison.Matches(freshSigned, receipt, acquired.Wound, basis.LocalWoundRef));
                Assert.False(comparison.Matches(signed, receipt, acquired.Wound, basis.LocalWoundRef + "_foreign"));
                Assert.False(comparison.Matches(signed, receipt with { OperationKey = receipt.OperationKey + "_foreign" },
                    acquired.Wound, basis.LocalWoundRef));
                // The exported array is detached from the comparison fields.
                offered.Clear();
                Assert.True(comparison.Matches(signed, receipt, acquired.Wound, basis.LocalWoundRef));
                Assert.Equal(after.OrderBy(row => row.Key), CaptureImages(root).OrderBy(row => row.Key));
                return true;
            });
            // Complete the real append/proof/repeat assertions before checking
            // the performance oracle, so a causal RED is not a setup-only hit.
            Assert.Equal(5, projectionCounts.Count);
            Assert.All(projectionCounts, counts => Assert.True(counts.Proofs == counts.ExpectedFreshProofs &&
                counts.Proofs == counts.Recompositions,
                $"{counts.Stage}: expected {counts.ExpectedFreshProofs} fresh complete bracket proofs, observed {counts.Proofs} completed proofs, {counts.Recompositions} original QTE recompositions"));
            Assert.Equal(5, historyParseCounts.Count);
            Assert.All(historyParseCounts, counts => Assert.True(counts.SecondParses == 0 && counts.Reuses == counts.Proofs,
                $"{counts.Stage}: {counts.Proofs} complete proofs/fresh later reads, {counts.SecondParses} second parses, {counts.Reuses} exact-data reuses"));
        }
        finally
        {
            using var savedArchive = File.OpenRead(input.ArchivePath);
            Assert.Equal(archiveHash, Convert.ToHexString(SHA256.HashData(savedArchive)));
        }

        // Separately owned current DATA with an arbitrary observer. Count only
        // existing coarse boundaries, not a second lossless multi-million-row
        // trace. New passive history measurements must not call the observer.
        var observerRoot = Path.Combine(owned, "observer");
        var observerManifest = JointAppliedDataTemplate.Materialize(input, observerRoot);
        var observerProofs = 0;
        var observerProjections = 0;
        var newObserverCallbacks = 0;
        var observerFiles = new FileSystemManager(observerRoot, NullLogger<FileSystemManager>.Instance,
            PhysicalLoadTransactionOperations.Instance, new FileSystemManagerHooks
            {
                OperationTimingObserver = (name, boundary, _) =>
                {
                    if (boundary != "begin") return;
                    if (name == "JointProof.RecoverStableMarkerAsync") observerProofs++;
                    if (name == "JointProof.ProjectOriginalQteData") observerProjections++;
                    if (name.StartsWith("JointReceiptPartition.", StringComparison.Ordinal) ||
                        name is "JointProof.ReadCurrentTreatmentHistoryAsync" or "JointProof.ParseCurrentTreatmentHistory" or
                            "JointProof.ParseSignedTreatmentHistory" or "JointQteProjection.ParseSignedWoundHistory")
                        newObserverCallbacks++;
                }
            });
        try
        {
            await using var observerLease = await observerFiles.AcquireCanonicalWriteLeaseAsync();
            var observerGeneration = observerFiles.ReadExistingSessionGeneration(observerLease);
            Assert.False(string.IsNullOrWhiteSpace(observerGeneration));
            var observerBefore = CaptureImages(observerRoot);
            var observerGenerationBytes = File.ReadAllBytes(observerFiles.SessionGenerationPath);
            await SessionOperationContext.RunBoundAsync(observerFiles, observerGeneration!, observerLease, async () =>
            {
                var tuple = observerManifest["Provenance"]!["Original"]!.AsObject();
                var phase = await MortalQteDecisionPublication.ReadJointProgressionPhaseAsync(observerFiles, observerLease,
                    tuple["SessionId"]!.GetValue<string>(), tuple["RequestId"]!.GetValue<string>(),
                    tuple["SnapshotToken"]!.GetValue<string>(), tuple["TurnNumber"]!.GetValue<int>());
                Assert.Equal("applied", phase.Phase);
                var story = new StoryService(observerFiles, NullLogger<StoryService>.Instance);
                var observed = await story.ReadMortalJointStoryAsync(observerLease, phase);
                Assert.Equal(StoryService.MortalJointStoryDisposition.OriginalUnappended, observed.Disposition);
                Assert.Null(observed.Proof);
                Assert.Equal(5, observerProofs);
                Assert.Equal(10, observerProjections);
                Assert.Equal(0, newObserverCallbacks);
                Assert.Equal(observerBefore.OrderBy(row => row.Key), CaptureImages(observerRoot).OrderBy(row => row.Key));
                Assert.Equal(observerGenerationBytes, File.ReadAllBytes(observerFiles.SessionGenerationPath));
                _output.WriteLine("JOINT_LINUX_STORY_OBSERVER_FALLBACK " +
                    JsonSerializer.Serialize(new { Proofs = observerProofs, Projections = observerProjections, NewHistoryCallbacks = newObserverCallbacks }));
                return true;
            });
        }
        finally
        {
            using var savedArchive = File.OpenRead(input.ArchivePath);
            Assert.Equal(archiveHash, Convert.ToHexString(SHA256.HashData(savedArchive)));
        }
    }

    /// <summary>
    /// Runs one actual service case on a new physical root and a freshly issued participating lease.
    /// </summary>
    /// <param name="changeNarrativeBeforeStory">
    /// <see langword="true"/> tests narrative refusal; <see langword="false"/> tests append/repeat/story drift.
    /// </param>
    /// <param name="changeDuringReadback">
    /// Whether the existing canonical read hook changes narrative at the first post-append readback read.
    /// The default <see langword="false"/> leaves that readback unchanged.
    /// </param>
    /// <param name="phaseOnly">
    /// Whether to qualify the real phase DATA pair without installing an arbitrary read hook or running story setup.
    /// </param>
    /// <returns>
    /// Completion after real assertions, complete timing output and disposal of only this case's root.
    /// </returns>
    private async Task RunAsync(bool changeNarrativeBeforeStory, bool changeDuringReadback = false, bool phaseOnly = false)
    {
        var diagnostics = Path.Combine(Path.GetDirectoryName(JointChildOutputCapture.ResolveDefaultArtifactParent())!, "joint-story-components");
        Directory.CreateDirectory(diagnostics);
        var diagnosticsPath = Path.Combine(diagnostics, Guid.NewGuid().ToString("N") + ".jsonl");
        using var raw = new StreamWriter(new FileStream(diagnosticsPath, FileMode.CreateNew, FileAccess.Write, FileShare.Read)) { AutoFlush = true };
        var timings = new GameEngineTurnLifecycleTests.JointOperationTimings(raw);
        var owned = Path.Combine(Path.GetTempPath(), "boe-applied-story-component-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(owned);
        using var cleanup = new CleanupOwnedFixture(owned, _output.WriteLine);
        var appliedSource = JointAppliedDataTemplate.ResolveCurrent();
        var archive = appliedSource.ArchivePath;
        var archiveBefore = File.ReadAllBytes(archive);
        try
        {
            var setup = Stopwatch.StartNew();
            var root = Path.Combine(owned, "copy");
            var manifest = JointAppliedDataTemplate.Materialize(appliedSource, root);
            var sourceReads = 0;
            var readbackStarted = false;
            var injectedReadbackDrift = false;
            var progressionBodies = 0;
            var validationMetrics = new List<RecoveryValidationMetrics>();
            Dictionary<string, string>? readbackDamagedImages = null;
            var files = new FileSystemManager(root, NullLogger<FileSystemManager>.Instance,
                PhysicalLoadTransactionOperations.Instance, new FileSystemManagerHooks
                {
                    OperationTimingObserver = (name, boundary, elapsed) =>
                    {
                        if (name == "JointStorySource.VerifyCurrentSessionOperation" && boundary == "begin")
                            sourceReads++;
                        if (name == "JointStoryComplete.ReadBackSourceAsync" && boundary == "begin")
                            readbackStarted = true;
                        if (name == "JointProgression.ValidateDataBodyAsync" && boundary == "begin")
                            Interlocked.Increment(ref progressionBodies);
                        timings.Observe(name, boundary, elapsed);
                    },
                    RecoveryValidationObserver = metrics => validationMetrics.Add(metrics),
                    BeforeCanonicalReadOpenAsync = !changeDuringReadback ? null : _ =>
                    {
                        if (changeDuringReadback && readbackStarted && !injectedReadbackDrift)
                        {
                            injectedReadbackDrift = true;
                            var path = Path.Combine(root, "game_session", "output", "narrative_response.json");
                            var narrative = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
                            narrative["response"] = "Deliberate source drift during the retained post-append readback.";
                            File.WriteAllText(path, narrative.ToJsonString());
                            readbackDamagedImages = CaptureImages(root);
                            raw.WriteLine(JsonSerializer.Serialize(new { Boundary = "joint_component_readback_drift", Injected = true }));
                        }
                        return Task.CompletedTask;
                    }
                });
            await using var lease = await files.AcquireCanonicalWriteLeaseAsync();
            var generation = files.GetOrCreateSessionGeneration(lease);
            raw.WriteLine(JsonSerializer.Serialize(new { Boundary = "joint_component_setup", Operation = "Component.MaterializeAndAcquireLease",
                Milliseconds = setup.Elapsed.TotalMilliseconds, Root = root, SourceArchiveSha256 = appliedSource.ArchiveSha256,
                CopiedFiles = manifest["Files"]!.AsArray().Count, GameEngineConstructed = false }));
            await SessionOperationContext.RunBoundAsync(files, generation, lease, async () =>
            {
                using var originalTimer = files.MeasureOperation("Component.ReadCurrentOriginal");
                var original = MortalQteWoundOpportunityProjection.ReadSnapshot(files, lease);
                originalTimer?.Dispose();
                var tuple = manifest["Provenance"]!["Original"]!.AsObject();
                Assert.Equal(tuple["SessionId"]!.GetValue<string>(), original.SessionId);
                Assert.Equal(tuple["RequestId"]!.GetValue<string>(), original.RequestId);
                Assert.Equal(tuple["SnapshotToken"]!.GetValue<string>(), original.SnapshotToken);
                Assert.Equal(tuple["TurnNumber"]!.GetValue<int>(), original.TurnNumber);
                var phaseBefore = phaseOnly ? CaptureImages(root) : null;
                using var phaseTimer = files.MeasureOperation("Component.ReadAppliedPhaseAsync");
                var applied = await MortalQteDecisionPublication.ReadJointProgressionPhaseAsync(files, lease,
                    original.SessionId, original.RequestId, original.SnapshotToken, original.TurnNumber);
                phaseTimer?.Dispose();
                Assert.Equal("applied", applied.Phase);
                if (phaseOnly)
                {
                    raw.WriteLine(JsonSerializer.Serialize(new { Boundary = "progression_data_pair", Bodies = progressionBodies,
                        Metrics = validationMetrics }));
                    Assert.Equal(phaseBefore!.OrderBy(pair => pair.Key), CaptureImages(root).OrderBy(pair => pair.Key));
                    Assert.Equal(1, progressionBodies);
                    var metrics = Assert.Single(validationMetrics);
                    Assert.Equal(2, metrics.Requests);
                    Assert.Equal(1, metrics.Sources);
                    Assert.Equal(1, metrics.Reuses);
                    Assert.True(metrics.Closed);
                    Assert.Equal(new ValidationOperationState(0, 0, true), metrics.State);
                    return true;
                }
                var story = new StoryService(files, NullLogger<StoryService>.Instance);
                if (changeNarrativeBeforeStory)
                {
                    var path = files.ResolvePath("output/narrative_response.json");
                    var narrative = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
                    narrative["response"] = "Deliberately changed accepted narrative for the independent refusal control.";
                    File.WriteAllText(path, narrative.ToJsonString());
                    var before = CaptureImages(root);
                    using var refusalTimer = files.MeasureOperation("Component.ReadStoryAfterNarrativeDriftAsync");
                    var refused = await story.ReadMortalJointStoryAsync(lease, applied);
                    refusalTimer?.Dispose();
                    Assert.Equal(StoryService.MortalJointStoryDisposition.Refused, refused.Disposition);
                    Assert.Null(refused.Proof); Assert.False(string.IsNullOrWhiteSpace(refused.Failure));
                    Assert.Equal(before.OrderBy(pair => pair.Key), CaptureImages(root).OrderBy(pair => pair.Key));
                    return true;
                }
                using var initialTimer = files.MeasureOperation("Component.ReadUnappendedStoryAsync");
                var initial = await story.ReadMortalJointStoryAsync(lease, applied);
                initialTimer?.Dispose();
                Assert.Equal(StoryService.MortalJointStoryDisposition.OriginalUnappended, initial.Disposition);
                Assert.Null(initial.Proof);
                var beforeAppendReads = sourceReads;
                using var appendTimer = files.MeasureOperation("Component.AppendStoryAsync");
                var appended = await story.AppendMortalJointStoryAsync(lease, applied);
                appendTimer?.Dispose();
                if (changeDuringReadback)
                {
                    Assert.True(injectedReadbackDrift);
                    Assert.Equal(StoryService.MortalJointStoryDisposition.PublicationUncertain, appended.Disposition);
                    Assert.Null(appended.Proof);
                    Assert.False(string.IsNullOrWhiteSpace(appended.Failure));
                    Assert.NotNull(readbackDamagedImages);
                    Assert.Equal(readbackDamagedImages.OrderBy(pair => pair.Key), CaptureImages(root).OrderBy(pair => pair.Key));
                    return true;
                }
                Assert.Equal(StoryService.MortalJointStoryDisposition.AppendedAndVerified, appended.Disposition);
                var proof = Assert.IsType<StoryService.MortalJointStoryProof>(appended.Proof);
                Assert.Equal(proof.AfterBytes, File.ReadAllBytes(files.ResolvePath(proof.StoryPath)));
                raw.WriteLine(JsonSerializer.Serialize(new { Boundary = "joint_component_source_count", Operation = "Append", Reads = sourceReads - beforeAppendReads }));
                Assert.Equal(3, sourceReads - beforeAppendReads);
                using var proofTimer = files.MeasureOperation("Component.ValidateCurrentStoryProofAsync");
                await proof.ValidateCurrentAsync(files, lease);
                proofTimer?.Dispose();
                var foreignFiles = new FileSystemManager(Path.Combine(owned, "foreign"), NullLogger<FileSystemManager>.Instance);
                await Assert.ThrowsAsync<InvalidDataException>(() => proof.ValidateCurrentAsync(foreignFiles, lease));
                var beforeRepeatReads = sourceReads;
                using var repeatTimer = files.MeasureOperation("Component.RepeatAppendStoryAsync");
                var repeat = await story.AppendMortalJointStoryAsync(lease, applied);
                repeatTimer?.Dispose();
                Assert.Equal(StoryService.MortalJointStoryDisposition.AlreadyAppended, repeat.Disposition);
                Assert.Equal(proof.RowJson, Assert.IsType<StoryService.MortalJointStoryProof>(repeat.Proof).RowJson);
                Assert.Equal(proof.AfterBytes, File.ReadAllBytes(files.ResolvePath(proof.StoryPath)));
                raw.WriteLine(JsonSerializer.Serialize(new { Boundary = "joint_component_source_count", Operation = "Repeat", Reads = sourceReads - beforeRepeatReads }));
                Assert.Equal(2, sourceReads - beforeRepeatReads);
                File.AppendAllText(files.ResolvePath(proof.StoryPath), "deliberately changed suffix");
                var damaged = CaptureImages(root);
                using var driftTimer = files.MeasureOperation("Component.ValidateStoryProofAfterDriftAsync");
                await Assert.ThrowsAsync<InvalidDataException>(() => proof.ValidateCurrentAsync(files, lease));
                driftTimer?.Dispose();
                Assert.Equal(damaged.OrderBy(pair => pair.Key), CaptureImages(root).OrderBy(pair => pair.Key));
                return true;
            });
        }
        finally
        {
            raw.Dispose();
            using var diagnosticInput = File.OpenRead(diagnosticsPath);
            _output.WriteLine(JsonSerializer.Serialize(new { Boundary = "joint_component_diagnostics", Path = diagnosticsPath,
                Bytes = diagnosticInput.Length, Sha256 = Convert.ToHexString(SHA256.HashData(diagnosticInput)),
                Complete = true, Representation = "complete-utf8-jsonl-file" }));
            Assert.Equal(archiveBefore, File.ReadAllBytes(archive));
        }
    }

    /// <summary>
    /// Captures exact game-file hashes for a read/refusal oracle, excluding runtime coordination data.
    /// </summary>
    /// <param name="root">
    /// The current case's ordinary private root.
    /// </param>
    /// <returns>
    /// Every game-session relative file name and its current exact SHA-256.
    /// </returns>
    private static Dictionary<string, string> CaptureImages(string root) =>
        Directory.EnumerateFiles(Path.Combine(root, "game_session"), "*", SearchOption.AllDirectories)
            .ToDictionary(path => Path.GetRelativePath(root, path),
                path => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))), StringComparer.Ordinal);
}
