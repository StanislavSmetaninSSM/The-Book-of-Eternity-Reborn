using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text.Json;
using BookOfEternityClient.Core;
using BookOfEternityClient.IO;
using BookOfEternityClient.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed partial class GameEngineTurnLifecycleTests
{
    [Fact]
    public async Task BrowserOriginalAdmission_StagedRecoveryWithoutJournalDoesNotWalkPhysicalInventory()
    {
        var (_, staged) = await PrepareBrowserInputStagingAsync(withRollback: true);
        var original = OriginalAdmissionTree();
        var journalRoot = Path.Combine(_fs.RuntimeRootPath, "trusted-local-publication-v1");
        Assert.False(Directory.Exists(journalRoot) && Directory.EnumerateFileSystemEntries(journalRoot).Any());
        var physicalWalks = 0;
        var selectedJournals = 0;
        var cold = new FileSystemManager(_fs.BasePath, NullLogger<FileSystemManager>.Instance,
            PhysicalLoadTransactionOperations.Instance, new FileSystemManagerHooks
            {
                BrowserOriginalAdmissionTimingObserver = (stage, _) =>
                {
                    if (stage == "physical-inventory-walk") physicalWalks++;
                },
                BrowserRecoveryJournalSelectedObserver = _ => selectedJournals++
            });
        await using (var lease = await cold.AcquireCanonicalWriteLeaseAsync())
        {
            cold.EnsureCanonicalWriteLeaseActive(lease);
            Assert.Equal(staged.Binding.Generation, cold.ReadExistingSessionGeneration(lease));
            Assert.Equal(staged.RequestJson, await cold.ReadFileAsync(lease, "input/turn_request.json"));
        }
        AssertOriginalAdmissionTree(original);
        Assert.Equal(0, selectedJournals);
        Assert.Equal(0, physicalWalks);
    }

    [Theory]
    [InlineData("protected-v2")]
    [InlineData("generation")]
    [InlineData("namespace")]
    [InlineData("commit-only")]
    [InlineData("second-disappearance")]
    [InlineData("leaf-directory")]
    [InlineData("root-file")]
    public async Task BrowserOriginalAdmission_JournalReselectionRetainsStrictRefusals(string damage)
    {
        var (_, staged) = await PrepareBrowserInputStagingAsync(withRollback: true);
        var originalBefore = OriginalAdmissionTree();
        var request = _fs.ResolvePath("input/turn_request.json");
        var requestBefore = File.ReadAllBytes(request);
        var journalRoot = Path.Combine(_fs.RuntimeRootPath, "trusted-local-publication-v1");
        var intent = Path.Combine(journalRoot, "intent.tmp");
        var active = Path.Combine(journalRoot, "active.json");
        var commit = Path.Combine(journalRoot, "commit.tmp");
        byte[]? journalBytes = null;
        var scope = new TrustedLocalFileScope([_fs.BasePath]);
        await using (var lease = await _fs.AcquireCanonicalWriteLeaseAsync())
        {
            var publication = new TrustedLocalFilePublication(_fs, scope);
            void Capture(TrustedLocalPublicationPhase phase, int _)
            {
                if (phase != TrustedLocalPublicationPhase.IntentStaged) return;
                journalBytes = File.ReadAllBytes(intent);
                if (damage != "protected-v2") throw new C5RecoveryInterruption();
            }
            var generation = TrustedLocalGeneration.Existing(staged.Binding.Generation);
            var outcome = damage == "protected-v2"
                ? publication.PublishImagesWithOutcome(lease, generation,
                    [new(request,
                        TrustedLocalFileImage.CaptureFile(scope, request),
                        TrustedLocalFileImage.FromBytes([1, 2, 3]))], Capture)
                : publication.PublishWithOutcome(lease, generation,
                    [new(_fs.ResolvePath("game_state/control/c5_recovery_probe.json"), null, [1, 2, 3])], Capture);
            if (damage == "protected-v2")
            {
                Assert.True(outcome.Disposition == TrustedLocalPublicationDisposition.Committed && outcome.Failure == null,
                    "Completed v2 fixture publication failed: " + outcome);
                Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(request));
                File.WriteAllBytes(request, requestBefore);
            }
            else
            {
                Assert.Equal(TrustedLocalPublicationDisposition.RolledBack, outcome.Disposition);
                Assert.IsType<C5RecoveryInterruption>(outcome.Failure);
            }
            AssertOriginalAdmissionTree(originalBefore);
        }
        Assert.NotNull(journalBytes);
        Assert.Empty(Directory.EnumerateFileSystemEntries(journalRoot));
        // These are owned negative fixtures made from a real encoded journal,
        // not evidence about the historical publisher or a new causal race.
        if (damage == "generation")
        {
            var json = System.Text.Json.Nodes.JsonNode.Parse(journalBytes!)!;
            var other = Guid.NewGuid().ToString("N");
            json["GenerationBefore"]!["Id"] = other;
            json["GenerationAfter"]!["Id"] = other;
            journalBytes = System.Text.Encoding.UTF8.GetBytes(json.ToJsonString());
        }
        File.WriteAllBytes(intent, journalBytes!);
        var selections = 0;
        var physicalLocks = 0;
        var recoveries = 0;
        var physicalWalks = 0;
        Dictionary<string, byte[]>? retained = null;
        var cold = new FileSystemManager(_fs.BasePath, NullLogger<FileSystemManager>.Instance,
            PhysicalLoadTransactionOperations.Instance, new FileSystemManagerHooks
            {
                BrowserRecoveryJournalSelectedObserver = path =>
                {
                    selections++;
                    Assert.InRange(selections, 1, 2);
                    Assert.Equal(selections == 1 ? intent : active, path);
                    if (selections == 2)
                    {
                        if (damage == "second-disappearance") File.Delete(active);
                    }
                    else if (damage == "root-file")
                    {
                        File.Delete(intent);
                        Directory.Delete(journalRoot);
                        File.WriteAllText(journalRoot, "An owned wrong-type journal root.");
                    }
                    else
                    {
                        File.Move(intent, damage == "commit-only" ? commit : active);
                        if (damage == "namespace") File.WriteAllBytes(active, "BOELP3\r\n"u8.ToArray());
                        if (damage == "leaf-directory")
                        {
                            File.Delete(active);
                            Directory.CreateDirectory(active);
                        }
                    }
                    retained = OriginalAdmissionTree();
                },
                AfterCanonicalWriteLockOpenedAsync = () => { physicalLocks++; return Task.CompletedTask; },
                LocalPublicationRecoveryObserver = (_, _) => recoveries++,
                BrowserOriginalAdmissionTimingObserver = (stage, _) =>
                {
                    if (stage == "physical-inventory-walk") physicalWalks++;
                }
            });
        var failure = await Record.ExceptionAsync(async () => { await using var lease = await cold.AcquireCanonicalWriteLeaseAsync(); });
        if (damage == "second-disappearance")
        {
            Assert.Equal(active, Assert.IsType<FileNotFoundException>(failure).FileName);
            Assert.Equal(2, selections);
        }
        else
        {
            Assert.IsType<InvalidDataException>(failure);
            var reason = damage switch
            {
                "protected-v2" => "Uncommitted publication would alter original browser evidence",
                "generation" => "Original browser publication belongs to a different generation",
                "namespace" => "Original browser session has pending namespace publication",
                "commit-only" => "Original browser publication has unresolved commit evidence",
                "leaf-directory" => "The local file path is not a regular file",
                "root-file" => "A local storage ancestor is missing, linked or not a directory",
                _ => throw new InvalidOperationException("Unknown journal refusal fixture.")
            };
            Assert.Contains(reason, failure!.Message, StringComparison.Ordinal);
            Assert.Equal(damage is "protected-v2" or "generation" or "namespace" ? 2 : 1, selections);
        }
        Assert.Equal(0, physicalLocks);
        Assert.Equal(0, recoveries);
        // The exact signed member set and story-path predicate refuse even the
        // protected v2 case before acquiring a physical lock. Do not enumerate
        // the changing whole session at that pre-lock cut; the distinct held
        // uncommitted-journal control retains the inventory-safety oracle.
        Assert.Equal(0, physicalWalks);
        Assert.NotNull(retained);
        AssertOriginalAdmissionTree(retained!);
        if (damage == "leaf-directory") Assert.True(Directory.Exists(active));
        if (damage == "root-file") Assert.True(File.Exists(journalRoot));
        _directGachaOutput?.WriteLine(JsonSerializer.Serialize(new { damage, selections, physicalLocks, recoveries,
            failure = failure!.GetType().FullName, failure.Message, retained = retained!.ToDictionary(pair => pair.Key,
                pair => Convert.ToHexString(SHA256.HashData(pair.Value))) }));
    }

    [Fact]
    public async Task BrowserOriginalAdmission_ExclusiveIntentStageReselectsAfterOwnedPublication()
    {
        if (!OperatingSystem.IsLinux()) return;

        var (_, staged) = await PrepareBrowserInputStagingAsync(withRollback: true);
        var intent = Path.Combine(_fs.RuntimeRootPath, "trusted-local-publication-v1", "intent.tmp");
        var probe = _fs.ResolvePath("game_state/control/c5_sharing_probe.json");
        var before = OriginalAdmissionTree();
        using var advance = new ManualResetEventSlim();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var selections = 0;

        var publisher = Task.Run(async () =>
        {
            await using var lease = await _fs.AcquireCanonicalWriteLeaseAsync(cancellationToken: deadline.Token);
            new TrustedLocalFilePublication(_fs, new TrustedLocalFileScope([_fs.BasePath])).Publish(
                lease, TrustedLocalGeneration.Existing(staged.Binding.Generation), [new(probe, null, [1, 2, 3])],
                (phase, _) =>
                {
                    if (phase != TrustedLocalPublicationPhase.IntentStaged) return;
                    // Reopen the actual writer-owned temporary journal on the same
                    // physical lease with the same exclusive mode as its encoder.
                    using var exclusive = new FileStream(intent, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                    held.TrySetResult();
                    Assert.True(advance.Wait(TimeSpan.FromSeconds(10)), "Intent holder timed out.");
                });
        });
        try
        {
            await held.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var cold = new FileSystemManager(_fs.BasePath, NullLogger<FileSystemManager>.Instance,
                PhysicalLoadTransactionOperations.Instance, new FileSystemManagerHooks
                {
                    BrowserRecoveryJournalSelectedObserver = path =>
                    {
                        if (++selections == 1)
                        {
                            Assert.Equal(intent, path);
                            var busy = Assert.Throws<IOException>(() =>
                            {
                                using var read = new FileStream(intent, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                            });
                            Assert.Equal(11, busy.HResult);
                            return;
                        }
                        Assert.Equal(2, selections);
                        Assert.Equal(intent, path);
                        advance.Set();
                        publisher.WaitAsync(TimeSpan.FromSeconds(8)).GetAwaiter().GetResult();
                    }
                });
            await using var fresh = await cold.AcquireCanonicalWriteLeaseAsync(cancellationToken: deadline.Token);
            cold.EnsureCanonicalWriteLeaseActive(fresh);
            Assert.Equal(2, selections);
            Assert.Equal(staged.Binding.Generation, cold.ReadExistingSessionGeneration(fresh));
            Assert.Equal(staged.RequestJson, await cold.ReadFileAsync(fresh, "input/turn_request.json"));
            Assert.Equal(staged.Json, await cold.ReadFileAsync(fresh, PendingPlayerActionService.PendingPath));
            var after = OriginalAdmissionTree();
            foreach (var pair in before) Assert.Equal(pair.Value, after[pair.Key]);
            Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(probe));
        }
        finally
        {
            advance.Set();
            await publisher.WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    [Fact]
    public async Task BrowserOriginalAdmission_ValidatesWholeInventoryOnlyWithPhysicalLease()
    {
        if (!OperatingSystem.IsLinux()) return;
        var (_, staged) = await PrepareBrowserInputStagingAsync(withRollback: true);
        var target = _fs.ResolvePath("game_state/control/c5_sharing_probe.json");
        var link = _fs.ResolvePath("game_state/control/c5_unexpected_link.json");
        var intent = Path.Combine(_fs.RuntimeRootPath, "trusted-local-publication-v1", "intent.tmp");
        byte[]? journal = null;
        // A real encoded uncommitted intent is the boundary that requires
        // inventory inspection. Journal-free admission intentionally does not
        // walk unrelated paths (covered by the separate zero-walk control).
        await using (var lease = await _fs.AcquireCanonicalWriteLeaseAsync())
        {
            var outcome = new TrustedLocalFilePublication(_fs, new TrustedLocalFileScope([_fs.BasePath]))
                .PublishWithOutcome(lease, TrustedLocalGeneration.Existing(staged.Binding.Generation),
                    [new(target, null, [1, 2, 3])], (phase, _) =>
                    {
                        if (phase != TrustedLocalPublicationPhase.IntentStaged) return;
                        journal = File.ReadAllBytes(intent);
                        throw new C5RecoveryInterruption();
                    });
            Assert.Equal(TrustedLocalPublicationDisposition.RolledBack, outcome.Disposition);
            Assert.IsType<C5RecoveryInterruption>(outcome.Failure);
        }
        Assert.NotNull(journal);
        Assert.False(File.Exists(target));
        File.WriteAllBytes(intent, journal!);
        File.CreateSymbolicLink(link, target);
        var prelockProved = 0;
        var physicalLocks = 0;
        var recovery = 0;
        var cold = new FileSystemManager(_fs.BasePath, NullLogger<FileSystemManager>.Instance,
            PhysicalLoadTransactionOperations.Instance, new FileSystemManagerHooks
            {
                AfterBrowserOriginalPreflightAsync = () => { prelockProved++; return Task.CompletedTask; },
                AfterCanonicalWriteLockOpenedAsync = () => { physicalLocks++; return Task.CompletedTask; },
                LocalPublicationRecoveryObserver = (_, _) => recovery++
            });

        try
        {
            var failure = await Record.ExceptionAsync(async () =>
            {
                await using var lease = await cold.AcquireCanonicalWriteLeaseAsync();
            });
            Assert.IsType<InvalidDataException>(failure);
            Assert.Equal(1, prelockProved); // Only the held, pre-recovery scan refuses the unrelated leaf.
            Assert.Equal(1, physicalLocks);
            Assert.Equal(0, recovery);
            Assert.Equal(journal, File.ReadAllBytes(intent));
            Assert.Equal(target, new FileInfo(link).LinkTarget);
            Assert.False(File.Exists(target));
        }
        finally { File.Delete(link); File.Delete(intent); }
    }

    [Theory]
    [InlineData("intent-rename")]
    [InlineData("committed-cleanup")]
    [InlineData("intent-sharing")]
    [InlineData("intent-sharing-cancelled")]
    [InlineData("intent-sharing-nested")]
    public async Task BrowserOriginalAdmission_SelectedJournalSurvivesOwnedPublicationTransition(string transition)
    {
        var (_, staged) = await PrepareBrowserInputStagingAsync(withRollback: true);
        var before = OriginalAdmissionTree();
        var evidence = Path.Combine(TestRepoPaths.RepoRoot, "TestResults/journal-selection-race", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(evidence);
        var rows = new ConcurrentQueue<object>();
        var paused = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var advance = new ManualResetEventSlim();
        using var transitioned = new ManualResetEventSlim();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var journalRoot = Path.Combine(_fs.RuntimeRootPath, "trusted-local-publication-v1");
        var intent = Path.Combine(journalRoot, "intent.tmp");
        var active = Path.Combine(journalRoot, "active.json");
        var probe = _fs.ResolvePath("game_state/control/c5_recovery_probe.json");
        var cancelSharing = transition == "intent-sharing-cancelled";
        var nestedSharing = transition == "intent-sharing-nested";
        var sharing = transition == "intent-sharing" || cancelSharing || nestedSharing;
        using var readCancellation = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
        var selectsIntent = transition != "committed-cleanup";
        var pausePhase = selectsIntent ? TrustedLocalPublicationPhase.IntentStaged : TrustedLocalPublicationPhase.Committed;
        var witnessPhase = selectsIntent ? TrustedLocalPublicationPhase.IntentPublished : TrustedLocalPublicationPhase.CleanupComplete;
        FileSystemManager.CanonicalWriteLease? publisherLease = null;
        TrustedLocalPublicationResult? publication = null;
        string? selectedPath = null;
        string? selectedTransaction = null;
        var selectedCount = 0;
        var joined = false;
        Exception? primary = null;
        Exception? joinFailure = null;
        Exception? cancellationFailure = null;
        var freshPhysicalProof = false;

        void Record(string kind, object detail) => rows.Enqueue(new { kind, ticks = Stopwatch.GetTimestamp(), frequency = Stopwatch.Frequency, detail });
        object JournalImage(string path, out string? transactionId)
        {
            var bytes = File.ReadAllBytes(path);
            Assert.InRange(bytes.Length, 1, 65536);
            using var json = JsonDocument.Parse(bytes);
            transactionId = json.RootElement.GetProperty("TransactionId").GetString();
            return new { path = Path.GetRelativePath(_fs.BasePath, path), transactionId,
                sha256 = Convert.ToHexString(SHA256.HashData(bytes)), bytes = Convert.ToBase64String(bytes) };
        }
        void SaveTree(string name, Dictionary<string, byte[]> tree)
        {
            foreach (var pair in tree)
            {
                var path = Path.Combine(evidence, name, pair.Key);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, pair.Value);
            }
        }
        SaveTree("before", before);

        // A caller already retaining Main must not park that authority in the
        // pre-lock waiter. The nested variant borrows this real local admission.
        using var enclosingMain = nestedSharing ? _fs.BeginMainAdmission() : null;
        if (enclosingMain != null) await enclosingMain.AcquireAsync(deadline.Token);

        // The publisher obtains its own real lease in this independent task.
        // The browser participant has no ambient publisher lease to borrow.
        var publisher = Task.Run(async () =>
        {
            publisherLease = await _fs.AcquireCanonicalWriteLeaseAsync(cancellationToken: deadline.Token);
            try
            {
                _fs.EnsureCanonicalWriteLeaseActive(publisherLease);
                Record("publisher-lease", new { publisherLease.IsActive, generation = _fs.ReadExistingSessionGeneration(publisherLease) });
                var result = new TrustedLocalFilePublication(_fs, new TrustedLocalFileScope([_fs.BasePath])).Publish(
                    publisherLease, TrustedLocalGeneration.Existing(staged.Binding.Generation), [new(probe, null, [1, 2, 3])],
                    (phase, _) =>
                    {
                        if (phase == pausePhase)
                        {
                            _fs.EnsureCanonicalWriteLeaseActive(publisherLease);
                            var image = JournalImage(selectsIntent ? intent : active, out var transactionId);
                            Record("publisher-paused", new { phase, publisherLease.IsActive, image });
                            // The real publisher owns this exact staged name and
                            // physical lease. Retain its sharing denial through
                            // the browser's first attempt without altering bytes.
                            using var stagedWriter = sharing
                                ? new FileStream(intent, FileMode.Open, FileAccess.ReadWrite, FileShare.None)
                                : null;
                            if (sharing)
                            {
                                selectedTransaction = transactionId;
                                Record("publisher-intent-exclusively-open", new { path = "intent.tmp", publisherLease.IsActive });
                            }
                            paused.TrySetResult();
                            Assert.True(advance.Wait(TimeSpan.FromSeconds(10)), "Publisher release latch timed out; causal observation incomplete.");
                        }
                        if (phase == witnessPhase)
                        {
                            _fs.EnsureCanonicalWriteLeaseActive(publisherLease);
                            Assert.False(File.Exists(intent));
                            if (selectsIntent)
                            {
                                Assert.True(File.Exists(active));
                                Record("actual-intent-moved", new { phase, publisherLease.IsActive, intentAbsent = true, active = JournalImage(active, out var activeTransaction) });
                            }
                            else
                            {
                                Assert.False(File.Exists(active));
                                Record("actual-committed-cleanup", new { phase, publisherLease.IsActive, intentAbsent = true, activeAbsent = true });
                            }
                            transitioned.Set();
                        }
                    });
                Record("publisher-committed", new { result.TransactionId, result.Generation });
                return result;
            }
            finally
            {
                await publisherLease.DisposeAsync();
                Record("publisher-lease-disposed", new { publisherLease.IsActive });
            }
        });

        try
        {
            var cold = new FileSystemManager(_fs.BasePath, NullLogger<FileSystemManager>.Instance,
                PhysicalLoadTransactionOperations.Instance, new FileSystemManagerHooks
                {
                    BrowserRecoveryJournalSelectedObserver = path =>
                    {
                    var callbackStarted = Stopwatch.GetTimestamp();
                    TimeSpan Remaining()
                    {
                        var remaining = TimeSpan.FromSeconds(10) - Stopwatch.GetElapsedTime(callbackStarted);
                        if (remaining <= TimeSpan.Zero)
                            throw new TimeoutException("Shared selected-path observation deadline expired; causal observation incomplete.");
                        return remaining;
                    }
                        var attempt = Interlocked.Increment(ref selectedCount);
                        Assert.InRange(attempt, 1, sharing ? 3 : 1);
                        selectedPath = path;
                        Assert.Equal(selectsIntent ? intent : active, path);
                        if (sharing)
                        {
                            Record("browser-selected-under-owned-sharing", new { attempt, publisherLease!.IsActive });
                            // Hold through both old prefix attempts. Only the
                            // new cancellable wait reaches the third selection.
                            if (attempt == 2 && cancelSharing) readCancellation.Cancel();
                            if (attempt <= 2) return;
                        }
                        else
                        {
                            var image = JournalImage(path, out selectedTransaction);
                            Record("browser-selected-before-fresh-validation", image);
                        }
                        advance.Set();
                    Assert.True(transitioned.Wait(Remaining()), "Actual publication transition was not observed; causal observation incomplete.");
                        // Observe full success and actual lease disposal, not merely
                        // a phase callback, before original preflight resumes.
                    publication = publisher.WaitAsync(Remaining()).GetAwaiter().GetResult();
                        Assert.NotNull(publisherLease);
                        Assert.False(publisherLease!.IsActive);
                        Assert.Equal(selectedTransaction, publication.TransactionId);
                        Assert.False(File.Exists(path));
                    Record("browser-resumes-after-publisher-disposal", new { selectedPath, selectedTransaction, publication.TransactionId, publisherLease.IsActive,
                        callbackSeconds = Stopwatch.GetElapsedTime(callbackStarted).TotalSeconds });
                    }
                });
            await paused.Task.WaitAsync(TimeSpan.FromSeconds(10));
            if (cancelSharing)
            {
                await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
                {
                    await using var refused = await cold.AcquireCanonicalWriteLeaseAsync(cancellationToken: readCancellation.Token);
                });
                Assert.Equal(2, selectedCount);
                Assert.False(publisher.IsCompleted);
                advance.Set();
                publication = await publisher.WaitAsync(TimeSpan.FromSeconds(10));
            }
            if (nestedSharing)
            {
                var refusal = await Xunit.Record.ExceptionAsync(async () =>
                {
                    await using var heldByReader = await cold.AcquireCanonicalWriteLeaseAsync(cancellationToken: deadline.Token);
                }).WaitAsync(TimeSpan.FromSeconds(2));
                Assert.IsType<TrustedLocalFilePublication.BrowserIntentProbeBusyException>(refusal);
                Assert.Equal(1, selectedCount);
                Assert.True(enclosingMain!.Acquired);
                Assert.False(publisher.IsCompleted);
                advance.Set();
                publication = await publisher.WaitAsync(TimeSpan.FromSeconds(10));
            }
            await using var fresh = await cold.AcquireCanonicalWriteLeaseAsync(cancellationToken: deadline.Token);
            cold.EnsureCanonicalWriteLeaseActive(fresh);
            Assert.True(fresh.IsActive);
            Assert.Equal(staged.Binding.Generation, cold.ReadExistingSessionGeneration(fresh));
            Assert.Equal(staged.RequestJson, await cold.ReadFileAsync(fresh, "input/turn_request.json"));
            Assert.Equal(staged.Json, await cold.ReadFileAsync(fresh, PendingPlayerActionService.PendingPath));
            Assert.Equal(staged.ManifestJson, File.ReadAllText(_fs.ResolvePath("game_state/control/pending_turn_snapshot.json")));
            Assert.Equal(staged.AuthorityJson, File.ReadAllText(_fs.ResolvePath(PendingTurnSnapshotAuthority.AuthorityPath)));
            var after = OriginalAdmissionTree();
            foreach (var pair in before) Assert.Equal(pair.Value, after[pair.Key]);
            Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(probe));
            freshPhysicalProof = true;
            Record("fresh-held-original-proof", new { fresh.IsActive, generation = staged.Binding.Generation });
        }
        catch (Exception failure)
        {
            primary = failure;
            throw;
        }
        finally
        {
            advance.Set();
            // A failed constructor/admission must not leave a still-waiting
            // publisher acquisition behind when the deadline source is disposed.
            try { deadline.Cancel(); }
            catch (Exception failure)
            {
                cancellationFailure = failure;
                if (primary != null) primary.Data["JournalRaceCancellationFailure"] = failure;
            }
            try
            {
                publication = await publisher.WaitAsync(TimeSpan.FromSeconds(10));
                joined = true;
            }
            catch (Exception failure)
            {
                joinFailure = failure;
                joined = publisher.IsCompleted;
                if (primary != null) primary.Data["JournalRacePublisherJoinFailure"] = failure;
            }
            var report = new
            {
                transition, selectedPath, selectedTransaction, selectedCount, publication, publisherJoined = joined,
                publisherSuccessful = publisher.IsCompletedSuccessfully,
                publisherCanceled = publisher.IsCanceled, publisherStatus = publisher.Status.ToString(),
                publisherLeaseDisposed = publisherLease != null && !publisherLease.IsActive, freshPhysicalProof,
                primary = primary == null ? null : new { type = primary.GetType().FullName, primary.Message, primary.StackTrace,
                    fileName = (primary as FileNotFoundException)?.FileName },
                joinFailure = joinFailure == null ? null : new { type = joinFailure.GetType().FullName, joinFailure.Message },
                cancellationFailure = cancellationFailure == null ? null : new { type = cancellationFailure.GetType().FullName, cancellationFailure.Message },
                rows = rows.ToArray(), limits = new { latchSeconds = 10, caseCancellationSeconds = 30 },
                attribution = "Owned deterministic interleaving only; historical actor/transaction and helper refusal relation remain unknown."
            };
            try
            {
                SaveTree("after", OriginalAdmissionTree());
                File.WriteAllText(Path.Combine(evidence, "observation.json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
                _directGachaOutput?.WriteLine(JsonSerializer.Serialize(report));
                _directGachaOutput?.WriteLine("Journal race evidence: " + evidence);
            }
            catch (Exception failure)
            {
                if (primary != null) primary.Data["JournalRaceEvidenceFailure"] = failure;
                else throw;
            }
            if (primary == null && joinFailure != null) ExceptionDispatchInfo.Capture(joinFailure).Throw();
            if (primary == null && cancellationFailure != null) ExceptionDispatchInfo.Capture(cancellationFailure).Throw();
        }
    }
}
