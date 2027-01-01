using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed partial class GameEngineTurnLifecycleTests
{
    [Fact]
    public async Task BrowserGuidedJointCommittedCleanupCutsRecoverWithoutReplaying()
    {
        var own = Path.Combine(Path.GetTempPath(), "bjc-" + Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(own);
        _directGachaOutput?.WriteLine("Owned browser joint cold evidence: " + own);
        using var owned = new CleanupOwnedFixture(own, line => _directGachaOutput?.WriteLine(line));
        using var fixture = new GameEngineTurnLifecycleTests(_directGachaOutput, null,
            readObservers: LifecycleFixtureReadObservers.CreateForSealedSourceObservation(),
            passiveOperationTimings: new OperationTimingAccumulator());
        Assert.True(fixture.DiagnosticFiles.CanReuseCurrentSourceData);
        var originalRoot = fixture._fs.BasePath;
        Assert.Equal(fixture._rootPath, originalRoot);
        var cuts = new List<(string Root, Dictionary<string, string> Game, byte[] Generation,
            byte[] Receipt, string Pending, string SnapshotRelative)>();

        // Copy exact committed DATA at the actual production checkpoints while
        // the owning lease is held. Never copy any active runtime owner, lock or
        // lease. Fresh independent children then recover the durable images.
        Task Capture(SessionFinalizationCheckpoint cut)
        {
            var source = fixture._fs;
            var committed = cut == SessionFinalizationCheckpoint.MortalJointCleanupCommittedBeforeSnapshotPrune;
            Assert.True(committed || cut == SessionFinalizationCheckpoint.MortalJointCleanupSnapshotPrunedBeforeReceiptRetirement);
            Assert.Equal(committed ? 0 : 1, cuts.Count);
            var dest = Path.Combine(own, committed ? "committed" : "pruned");
            Directory.CreateDirectory(dest);
            var sourceScope = new TrustedLocalFileScope([source.BasePath]);
            var destScope = new TrustedLocalFileScope([dest]);
            string Relative(string path) => Path.GetRelativePath(source.BasePath, path).Replace('\\', '/');
            string Target(string path) => Path.Combine(dest, Relative(path).Replace('/', Path.DirectorySeparatorChar));
            string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
            var game = new Dictionary<string, string>(StringComparer.Ordinal);
            byte[] Copy(string path)
            {
                var bytes = File.ReadAllBytes(sourceScope.ValidateFile(path, allowMissing: false));
                var target = Target(path);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.WriteAllBytes(destScope.ValidateFile(target), bytes);
                Assert.Equal(bytes, File.ReadAllBytes(destScope.ValidateFile(target, allowMissing: false)));
                return bytes;
            }
            void CopyGameDirectory(string directory)
            {
                sourceScope.ValidateDirectory(directory, allowMissing: false);
                Directory.CreateDirectory(Target(directory));
                foreach (var entry in Directory.EnumerateFileSystemEntries(directory).Order(StringComparer.Ordinal))
                {
                    Assert.False((File.GetAttributes(entry) & FileAttributes.ReparsePoint) != 0);
                    if (Directory.Exists(entry)) CopyGameDirectory(entry);
                    else
                    {
                        var bytes = Copy(entry);
                        var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
                        Assert.Equal(hash, Hash(sourceScope.ValidateFile(entry, allowMissing: false)));
                        game.Add(Relative(entry), hash);
                    }
                }
            }

            CopyGameDirectory(source.GameSessionPath);
            var generation = Copy(source.SessionGenerationPath);
            var receipt = Copy(source.MortalJointCleanupReceiptPath);
            var pending = Relative(source.ResolvePath(PendingPlayerActionService.PendingPath));
            var snapshotRelative = Relative(source.ResolvePath(LiveTurnPreparationService.PendingTurnSnapshotDirectory));
            var snapshot = Path.Combine(dest, snapshotRelative);
            var accepted = PendingPlayerActionService.Parse(CanonicalJsonUtf8.DecodeOneOptionalBom(
                File.ReadAllBytes(Path.Combine(dest, pending))),
                JsonSerializer.Deserialize<MortalJointCleanupReceipt>(receipt)!.Generation);
            var manifest = GameEngine.ValidateDetachedBrowserBinding(PendingPlayerActionService.ReadStaged(accepted));
            Assert.Equal("quiescentAbsent", manifest.BrowserOriginalMainCondition!.Kind);
            Assert.Equal(originalRoot, manifest.BrowserOriginalMainCondition.RootKey);
            manifest.BrowserOriginalMainCondition.Validate(originalRoot, accepted.Binding.Generation);
            Assert.Contains(pending, game.Keys);
            Assert.True(File.Exists(Target(source.MortalJointCleanupReceiptPath)));
            Assert.Equal(committed, Directory.Exists(snapshot));
            cuts.Add((dest, game, generation, receipt, pending, snapshotRelative));
            return Task.CompletedTask;
        }

        await fixture.RunGuidedJointTreatmentAsync(repairFirst: false, cutAfterFirstGraph: false,
            selectedReviewer: true, browserJointReview: true, captureBrowserCleanupCut: Capture);
        Assert.Equal(2, cuts.Count);
        // RunGuidedJointTreatmentAsync's owned cleanup must already have
        // removed the genuine original fixture. No owner or current runtime is
        // carried forward; only the detached committed DATA may be restored.
        Assert.False(Directory.Exists(originalRoot));
        fixture.Dispose();
        Assert.False(Directory.Exists(originalRoot));
        // Optional test-owned diagnostics preserve the exact immutable pre-child
        // images after the actual owning fixture has stopped. Never write live
        // game data or carry active coordination state into another process.
        var diagnosticRoot = Environment.GetEnvironmentVariable("BOE_TEST_BROWSER_JOINT_COLD_CUT_DIAGNOSTIC_ROOT");
        if (!string.IsNullOrWhiteSpace(diagnosticRoot))
        {
            Assert.True(Path.IsPathFullyQualified(diagnosticRoot));
            Assert.True(Directory.Exists(diagnosticRoot));
            var diagnostics = new TrustedLocalFileScope([diagnosticRoot]);
            foreach (var cut in cuts)
            {
                var archive = diagnostics.ValidateFile(Path.Combine(diagnosticRoot, Path.GetFileName(cut.Root) + ".zip"));
                Assert.False(File.Exists(archive));
                ZipFile.CreateFromDirectory(cut.Root, archive, CompressionLevel.Fastest, includeBaseDirectory: false);
            }
        }
        Assert.Equal(cuts[0].Receipt, cuts[1].Receipt);
        Assert.Equal(cuts[0].Generation, cuts[1].Generation);
        Assert.Equal(cuts[0].Game.OrderBy(pair => pair.Key, StringComparer.Ordinal),
            cuts[1].Game.OrderBy(pair => pair.Key, StringComparer.Ordinal));

        var package = Path.Combine(own, "package");
        await RunBrowserColdChildAsync("pwsh", ["-NoLogo", "-NoProfile", "-File",
            Path.Combine(TestRepoPaths.RepoRoot, "scripts/build-linux-supervisor.ps1"),
            "-OutputDirectory", package, "-IncludeHostGuardian"], Path.Combine(own, "native.log"), 25);
        var dotnet = Path.Combine(Environment.GetEnvironmentVariable("DOTNET_ROOT") ??
            throw new InvalidOperationException("DOTNET_ROOT required"), "dotnet");
        var assembly = typeof(GameEngineTurnLifecycleTests).Assembly.Location;
        var support = Path.Combine(Path.GetDirectoryName(assembly)!, "BookOfEternityClient.TestSupport.dll");
        const string generationPath = ".boe_runtime/session-generation/current.json";
        const string receiptPath = ".boe_runtime/mortal-joint-terminal-cleanup/receipt.json";
        static Dictionary<string, string> GameHashes(string root) =>
            Directory.EnumerateFiles(Path.Combine(root, "game_session"), "*", SearchOption.AllDirectories)
                .ToDictionary(path => Path.GetRelativePath(root, path).Replace('\\', '/'),
                    path => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant(), StringComparer.Ordinal);
        static void EqualHashes(Dictionary<string, string> expected, Dictionary<string, string> actual) =>
            Assert.Equal(expected.OrderBy(pair => pair.Key, StringComparer.Ordinal),
                actual.OrderBy(pair => pair.Key, StringComparer.Ordinal));
        static Dictionary<string, string> ReadHashes(JsonElement r, string name) =>
            r.GetProperty(name).Deserialize<Dictionary<string, string>>()!;

        async Task<JsonDocument> ProbeAsync(string root, string evidence, string label)
        {
            Directory.CreateDirectory(evidence);
            var probePath = Path.Combine(evidence, $"{label}.json");
            var guardianPath = Path.Combine(evidence, $"{label}-guardian.json");
            await RunBrowserColdChildAsync(Path.Combine(package, "host-guardian"),
                ["--live-turn", guardianPath, "15000", dotnet, support, "engine-browser-recovery-cold",
                    assembly, root, probePath], Path.Combine(evidence, $"{label}.log"), 20);
            using var guardian = JsonDocument.Parse(File.ReadAllBytes(guardianPath));
            var g = guardian.RootElement;
            Assert.True(g.GetProperty("echild").GetBoolean());
            Assert.Equal(0, g.GetProperty("driverExitCode").GetInt32());
            Assert.Equal(0, g.GetProperty("failures").GetInt32());
            Assert.Equal(0, g.GetProperty("emergencySignals").GetInt32());
            Assert.False(g.GetProperty("deadline").GetBoolean());
            var probe = JsonDocument.Parse(File.ReadAllBytes(probePath));
            Assert.NotEqual(Environment.ProcessId, probe.RootElement.GetProperty("ProcessId").GetInt32());
            return probe;
        }

        // A copied accepted record belongs to the original absolute root.
        // This distinct foreign control must fail closed BEFORE retiring receipt
        // or pruning the original snapshot; it is never adopted for recovery.
        var foreign = Path.Combine(own, "foreign");
        CopyDirectory(cuts[0].Root, foreign);
        var foreignCut = cuts[0];
        EqualHashes(foreignCut.Game, GameHashes(foreign));
        Assert.Equal(foreignCut.Generation, File.ReadAllBytes(Path.Combine(foreign, generationPath)));
        Assert.Equal(foreignCut.Receipt, File.ReadAllBytes(Path.Combine(foreign, receiptPath)));
        Assert.True(Directory.Exists(Path.Combine(foreign, foreignCut.SnapshotRelative)));
        using (var probe = await ProbeAsync(foreign, Path.Combine(own, "foreign-evidence"), "foreign"))
        {
            var r = probe.RootElement;
            Assert.True(r.GetProperty("Blocked").GetBoolean());
            Assert.Equal(typeof(InvalidDataException).FullName, r.GetProperty("ErrorType").GetString());
            Assert.Equal(BrowserOriginalMainCondition.Invalid().Message, r.GetProperty("ErrorMessage").GetString());
            Assert.Contains(nameof(BrowserOriginalMainCondition), r.GetProperty("ErrorStack").GetString());
            Assert.Null(r.GetProperty("ClassifiedPhase").GetString());
            Assert.False(r.GetProperty("OriginalBrowserPhaseRefusal").GetBoolean());
            Assert.True(r.GetProperty("JointReceiptRemains").GetBoolean());
            Assert.True(r.GetProperty("JointSnapshotRemains").GetBoolean());
            EqualHashes(foreignCut.Game, ReadHashes(r, "Before"));
            EqualHashes(foreignCut.Game, ReadHashes(r, "After"));
            EqualHashes(foreignCut.Game, GameHashes(foreign));
            Assert.Equal(foreignCut.Generation, File.ReadAllBytes(Path.Combine(foreign, generationPath)));
            Assert.Equal(foreignCut.Receipt, File.ReadAllBytes(Path.Combine(foreign, receiptPath)));
            Assert.True(Directory.Exists(Path.Combine(foreign, foreignCut.SnapshotRelative)));
        }
        _directGachaOutput?.WriteLine("BROWSER_JOINT_COLD_CUT foreign root refused; retained exact DATA");

        foreach (var cut in cuts)
        {
            var label = Path.GetFileName(cut.Root);
            var evidence = Path.Combine(own, label + "-evidence");
            var before = new Dictionary<string, string>(cut.Game, StringComparer.Ordinal);
            var settled = new Dictionary<string, string>(before, StringComparer.Ordinal);
            Assert.True(settled.Remove(cut.Pending));
            Assert.False(Directory.Exists(originalRoot));
            // Preserve exact signed absolute root; never rebind manifest or
            // alter generation/authentication. Move only this untouched image.
            Directory.Move(cut.Root, originalRoot);
            using var restored = new CleanupOwnedFixture(originalRoot, line => _directGachaOutput?.WriteLine(line));
            EqualHashes(before, GameHashes(originalRoot));
            Assert.Equal(cut.Generation, File.ReadAllBytes(Path.Combine(originalRoot, generationPath)));
            Assert.Equal(cut.Receipt, File.ReadAllBytes(Path.Combine(originalRoot, receiptPath)));
            Assert.Equal(label == "committed", Directory.Exists(Path.Combine(originalRoot, cut.SnapshotRelative)));
            for (var attempt = 0; attempt < 2; attempt++)
            {
                using var probe = await ProbeAsync(originalRoot, evidence, $"cold-{attempt}");
                var r = probe.RootElement;
                Assert.False(r.GetProperty("Blocked").GetBoolean(),
                    r.GetProperty("ErrorMessage").GetString() + Environment.NewLine +
                    r.GetProperty("ErrorStack").GetString() + Environment.NewLine +
                    "Receipt remains=" + r.GetProperty("JointReceiptRemains").GetBoolean() +
                    "; snapshot remains=" + r.GetProperty("JointSnapshotRemains").GetBoolean());
                Assert.Null(r.GetProperty("ErrorType").GetString());
                Assert.Null(r.GetProperty("ClassifiedPhase").GetString());
                Assert.False(r.GetProperty("OriginalBrowserPhaseRefusal").GetBoolean());
                Assert.False(r.GetProperty("JointReceiptRemains").GetBoolean());
                Assert.False(r.GetProperty("JointSnapshotRemains").GetBoolean());
                EqualHashes(attempt == 0 ? before : settled, ReadHashes(r, "Before"));
                EqualHashes(settled, ReadHashes(r, "After"));
                EqualHashes(settled, GameHashes(originalRoot));
                Assert.Equal(cut.Generation, File.ReadAllBytes(Path.Combine(originalRoot, generationPath)));
                Assert.False(File.Exists(Path.Combine(originalRoot, receiptPath)));
                Assert.False(Directory.Exists(Path.Combine(originalRoot, cut.SnapshotRelative)));
                _directGachaOutput?.WriteLine($"BROWSER_JOINT_COLD_CUT {label} pass={attempt + 1} retained={settled.Count}");
            }
        }
        Assert.False(Directory.Exists(originalRoot));
    }
}
