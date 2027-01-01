using System.Text.Json;
using System.Text.Json.Nodes;
using System.Diagnostics;
using System.Security.Cryptography;
using BookOfEternityClient.Configuration;
using BookOfEternityClient.Core;
using BookOfEternityClient.Models;
using BookOfEternityClient.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed partial class GameEngineTurnLifecycleTests
{
    [Theory]
    [InlineData(false, "recoverable")]
    [InlineData(false, "dual")]
    [InlineData(true, "synthetic")]
    [InlineData(true, "dual")]
    public async Task BrowserInput_OriginalTerminalProvenanceRefusesBeforeMutatingWarmOrLateResolver(bool late, string signalKind)
    {
        Dictionary<string, byte[]>? original = null;
        async Task WriteSignalsAsync(TurnRequest request)
        {
            var timestamp = DateTime.UtcNow.ToString("O");
            if (signalKind == "recoverable")
            {
                await _fs.WriteFileAtomicAsync("output/narrative_response.json", JsonSerializer.Serialize(new { response = "Fresh recoverable original output", timestamp }));
                await _fs.WriteFileAtomicAsync("output/debug_logs.json", JsonSerializer.Serialize(new { gm_thoughts_markdown = "Fresh recoverable original debug", timestamp }));
            }
            await _fs.WriteFileAtomicAsync("ready/turn_error.json", JsonSerializer.Serialize(new
            {
                sessionId = request.SessionId, requestId = request.RequestId, turnNumber = request.TurnNumber, timestamp,
                status = "error", error = "Original retained signal",
                harnessSource = signalKind == "dual" ? null : signalKind == "recoverable" ? "gm_output_without_terminal_signal" : "gm_runtime_unavailable"
            }));
            if (signalKind == "dual")
                await _fs.WriteFileAtomicAsync("ready/turn_complete.json", JsonSerializer.Serialize(new
                {
                    sessionId = request.SessionId, requestId = request.RequestId, turnNumber = request.TurnNumber,
                    timestamp, status = "success", filesModified = new[] { "output/narrative_response.json" }
                }));
            original = BrowserRecoveryTree();
            original.Remove(Path.GetRelativePath(_fs.BasePath, _fs.ResolvePath(PendingPlayerActionService.PendingPath)).Replace('\\', '/'));
        }
        if (late)
        {
            var (engine, staged) = await PrepareBrowserInputStagingAsync(withRollback: true);
            await WriteSignalsAsync(JsonSerializer.Deserialize<TurnRequest>(staged.RequestJson, SharedJsonOptions.PrettyCamelCaseUnsafeRelaxed)!);
            await InvokePrivateTaskAsync(engine, "ProcessLateTerminalAndIdleTransitionsForCurrentSessionAsync");
        }
        else
        {
            CopyDirectory(TestRepoPaths.BaseSessionRoot, _fs.GameSessionPath);
            var binding = await QueueBrowserInputAsync();
            var engine = CreateGameEngine(new QueuedConsoleInputSource([Key(ConsoleKey.Enter)]), finalizationHooks: new GameEngineSessionFinalizationHooks
            {
                AtCheckpointAsync = async checkpoint =>
                {
                    if (checkpoint == SessionFinalizationCheckpoint.TerminalWaitStarted) await WriteSignalsAsync(await WaitForTurnRequestAsync());
                }
            });
            await InvokePrivateTaskAsync(engine, "ProcessPlayerTurn", binding.Action, null, null, null, true, binding);
        }
        Assert.NotNull(original);
        var after = BrowserRecoveryTree();
        var pendingKey = Path.GetRelativePath(_fs.BasePath, _fs.ResolvePath(PendingPlayerActionService.PendingPath)).Replace('\\', '/');
        Assert.Equal("terminalProcessing", JsonNode.Parse(File.ReadAllText(_fs.ResolvePath(PendingPlayerActionService.PendingPath)))!["status"]!.GetValue<string>());
        after.Remove(pendingKey);
        Assert.Equal(original.Keys.Order(), after.Keys.Order());
        foreach (var entry in original) Assert.Equal(entry.Value, after[entry.Key]);
    }

    [Theory]
    [InlineData("state")]
    [InlineData("history")]
    [InlineData("generation")]
    [InlineData("repair-work")]
    [InlineData("original-artifact")]
    public async Task BrowserInput_DamagedSettledReceiptRefusesAndPreservesEvidence(string damage)
    {
        await PrepareSettledBrowserRecordAsync();
        switch (damage)
        {
            case "state": await _fs.WriteFileAtomicAsync("game_state/meta/soul_state.json", "{\"changed\":true}"); break;
            case "history": await _fs.WriteFileAtomicAsync("stories/competing.jsonl", "{\"late\":true}\n"); break;
            case "generation":
                var root = JsonNode.Parse(File.ReadAllText(_fs.ResolvePath(PendingPlayerActionService.PendingPath)))!;
                root["sessionGeneration"] = Guid.NewGuid().ToString("N");
                await _fs.WriteFileAtomicAsync(PendingPlayerActionService.PendingPath, root.ToJsonString()); break;
            case "repair-work": await _fs.WriteFileAtomicAsync("game_state/control/validation_repair_request.json", "{\"remaining\":true}"); break;
            case "original-artifact": await _fs.WriteFileAtomicAsync("input/turn_request.json", "{\"late\":true}"); break;
        }
        var before = BrowserRecoveryTree();
        await Assert.ThrowsAsync<InvalidDataException>(() => InvokePrivateTaskAsync(CreateGameEngine(), "ClassifyBrowserRecoveryAsync"));
        AssertBrowserRecoveryTree(before);
    }

    [Fact]
    public async Task BrowserInput_FailedOriginalRollbackRetainsSnapshotAndBlocksContinuation()
    {
        var (engine, staged) = await PrepareBrowserInputStagingAsync(withRollback: true);
        await SessionOperationContext.RunParticipatingExpectedSessionAsync(_fs, staged.Binding.Generation, async () =>
        {
            using var originalOwner = _fs.BeginBrowserOriginalOperation(staged.Binding, staged);
            await InvokePrivateTaskAsync(engine, "ClaimBrowserTerminalAsync", staged);
            var originalManifest = await InvokePrivateTaskResultAsync(engine, "LoadPendingTurnSnapshotManifestAsync");
            var snapshot = await InvokePrivateTaskResultAsync(engine, "GetValidatedRollbackSnapshotAsync", originalManifest);
            var authority = File.ReadAllText(_fs.ResolvePath(PendingTurnSnapshotAuthority.AuthorityPath));
            // Damage happens under the actual finalization owner; diagnostics read
            // raw retained bytes because a subsequent canonical read must refuse.
            var manifest = JsonNode.Parse(staged.ManifestJson)!;
            var backup = manifest["rollbackBackups"]!.AsObject().First().Value!.GetValue<string>();
            await _fs.WriteFileAtomicAsync(backup, "damaged original rollback evidence");
            Assert.False(await InvokePrivateAsync<bool>(engine, "RollbackRejectedAcceptedTurnAsync", snapshot, ""));
            Assert.Equal(authority, File.ReadAllText(_fs.ResolvePath(PendingTurnSnapshotAuthority.AuthorityPath)));
            Assert.True(File.Exists(_fs.ResolvePath(backup)));
            return true;
        });
        var before = BrowserRecoveryTree();
        var refusal = await Assert.ThrowsAnyAsync<InvalidOperationException>(() => InvokePrivateTaskAsync(CreateGameEngine(), "ClassifyBrowserRecoveryAsync"));
        Assert.True(_fs.IsOriginalBrowserPhaseRefusal(refusal));
        AssertBrowserRecoveryTree(before);
    }

    [Theory]
    [InlineData("queued")]
    [InlineData("staged")]
    [InlineData("terminalProcessing")]
    [InlineData("accepted")]
    [InlineData("settled")]
    [InlineData("stale-generation")]
    public async Task BrowserInput_SeparateProcessColdClassificationPreservesOrDequeuesOnlyOriginalSlot(string phase)
    {
        if (phase == "queued") await QueueBrowserInputAsync();
        else if (phase == "accepted") await PrepareAcceptedBrowserRecordAsync();
        else if (phase == "settled") await PrepareSettledBrowserRecordAsync();
        else
        {
            var (engine, staged) = await PrepareBrowserInputStagingAsync();
            if (phase == "terminalProcessing") await InvokePrivateTaskAsync(engine, "ClaimBrowserTerminalAsync", staged);
            if (phase == "stale-generation")
            {
                var root = JsonNode.Parse(File.ReadAllText(_fs.ResolvePath(PendingPlayerActionService.PendingPath)))!;
                root["sessionGeneration"] = Guid.NewGuid().ToString("N");
                await _fs.WriteFileAtomicAsync(PendingPlayerActionService.PendingPath, root.ToJsonString());
            }
        }
        var before = BrowserRecoveryTree();
        var own = Path.Combine("/tmp", "gc-" + Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(own);
        _directGachaOutput?.WriteLine("Owned browser cold evidence: " + own);
        var package = Path.Combine(own, "package");
        var repo = TestRepoPaths.RepoRoot;
        await RunBrowserColdChildAsync("pwsh", ["-NoLogo", "-NoProfile", "-File", Path.Combine(repo, "scripts/build-linux-supervisor.ps1"),
            "-OutputDirectory", package, "-IncludeHostGuardian"], Path.Combine(own, "native.log"), 25);
        var probePath = Path.Combine(own, "cold.json");
        var guardianPath = Path.Combine(own, "guardian.json");
        var dotnet = Path.Combine(Environment.GetEnvironmentVariable("DOTNET_ROOT") ?? throw new InvalidOperationException("DOTNET_ROOT required"), "dotnet");
        // Use the freshly copied support binary plus its runtime config from the selected build.
        var support = Path.Combine(Path.GetDirectoryName(typeof(GameEngineTurnLifecycleTests).Assembly.Location)!, "BookOfEternityClient.TestSupport.dll");
        await RunBrowserColdChildAsync(Path.Combine(package, "host-guardian"), ["--live-turn", guardianPath, "15000", dotnet,
            support, "engine-browser-recovery-cold", typeof(GameEngineTurnLifecycleTests).Assembly.Location, _fs.BasePath, probePath],
            Path.Combine(own, "cold.log"), 20);
        using var guardian = JsonDocument.Parse(File.ReadAllBytes(guardianPath));
        Assert.True(guardian.RootElement.GetProperty("echild").GetBoolean());
        Assert.Equal(0, guardian.RootElement.GetProperty("driverExitCode").GetInt32());
        Assert.Equal(0, guardian.RootElement.GetProperty("failures").GetInt32());
        Assert.Equal(0, guardian.RootElement.GetProperty("emergencySignals").GetInt32());
        Assert.False(guardian.RootElement.GetProperty("deadline").GetBoolean());
        using var probe = JsonDocument.Parse(File.ReadAllBytes(probePath));
        Assert.NotEqual(Environment.ProcessId, probe.RootElement.GetProperty("ProcessId").GetInt32());
        Assert.Equal(phase is "terminalProcessing" or "stale-generation", probe.RootElement.GetProperty("Blocked").GetBoolean());
        Assert.Equal(phase is "queued" or "staged" ? phase : null, probe.RootElement.GetProperty("ClassifiedPhase").GetString());
        Assert.Equal(phase == "terminalProcessing", probe.RootElement.GetProperty("OriginalBrowserPhaseRefusal").GetBoolean());
        if (phase != "terminalProcessing")
            Assert.Equal(phase == "stale-generation" ? typeof(InvalidDataException).FullName : null,
                probe.RootElement.GetProperty("ErrorType").GetString());
        else Assert.NotNull(probe.RootElement.GetProperty("ErrorType").GetString());
        if (phase is "accepted" or "settled")
            Assert.True(before.Remove(Path.GetRelativePath(_fs.BasePath, _fs.ResolvePath(PendingPlayerActionService.PendingPath)).Replace('\\', '/')));
        AssertBrowserRecoveryTree(before);
    }

    // Called only in an independently owned process by NativeHostScenarioDriver.
    // This qualifies actual GameEngine recovery classification, not Program/relay gameplay.
    public static async Task WriteBrowserRecoveryColdProbeAsync(string root, string output)
    {
        using var factory = new GameEngineTurnLifecycleTests();
        var files = new FileSystemManager(root, NullLogger<FileSystemManager>.Instance);
        Dictionary<string, string> Snapshot() => Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Where(path => !Path.GetRelativePath(root, path).StartsWith(".boe_runtime", StringComparison.Ordinal))
            .ToDictionary(path => Path.GetRelativePath(root, path).Replace('\\', '/'),
                path => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant(), StringComparer.Ordinal);
        var before = Snapshot();
        Exception? refusal = null;
        PendingPlayerActionService.State? classified = null;
        try { classified = await InvokePrivateAsync<PendingPlayerActionService.State?>(factory.CreateGameEngine(fileSystem: files), "ClassifyBrowserRecoveryAsync"); }
        catch (Exception exception) when (exception is InvalidOperationException or InvalidDataException) { refusal = exception; }
        await File.WriteAllTextAsync(output, JsonSerializer.Serialize(new
        {
            ProcessId = Environment.ProcessId, Blocked = refusal != null, ErrorType = refusal?.GetType().FullName,
            ErrorMessage = refusal?.Message, ErrorStack = refusal?.StackTrace,
            JointReceiptRemains = File.Exists(files.MortalJointCleanupReceiptPath),
            JointSnapshotRemains = Directory.Exists(files.ResolvePath(LiveTurnPreparationService.PendingTurnSnapshotDirectory)),
            ClassifiedPhase = classified?.Phase, OriginalBrowserPhaseRefusal = refusal != null && files.IsOriginalBrowserPhaseRefusal(refusal),
            Before = before, After = Snapshot(), Scope = "actual GameEngine classification factory; no gameplay/relay/model"
        }));
    }

    private static async Task RunBrowserColdChildAsync(string executable, string[] args, string log, int seconds,
        int expectedExitCode = 0, string? ownedTempRoot = null)
    {
        var info = new ProcessStartInfo(executable)
        { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = TestRepoPaths.RepoRoot };
        if (ownedTempRoot is not null)
        {
            Assert.True(Path.IsPathFullyQualified(ownedTempRoot));
            Assert.True(Directory.Exists(ownedTempRoot));
            if (OperatingSystem.IsWindows())
            {
                info.Environment["TEMP"] = ownedTempRoot;
                info.Environment["TMP"] = ownedTempRoot;
            }
            else info.Environment["TMPDIR"] = ownedTempRoot;
        }
        foreach (var arg in args) info.ArgumentList.Add(arg);
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        using var process = Process.Start(info)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        try
        {
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(seconds));
            await Task.WhenAll(stdout, stderr).WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (Exception failure)
        {
            try
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                await Task.WhenAll(stdout, stderr).WaitAsync(TimeSpan.FromSeconds(5));
            }
            finally
            {
                await WriteActualNativeLogAsync(failure);
            }
            throw;
        }
        var text = await stdout + await stderr;
        await WriteActualNativeLogAsync(null);
        Assert.True(process.ExitCode == expectedExitCode, log + Environment.NewLine + text);

        Task WriteActualNativeLogAsync(Exception? failure)
        {
            var exited = process.HasExited;
            var witness = JsonSerializer.Serialize(new
            {
                Boundary = "cold_child_native_result",
                Observation = new
                {
                    ChildProcessId = process.Id, ParentProcessId = Environment.ProcessId,
                    HasExited = exited, ExitCode = exited ? (int?)process.ExitCode : null,
                    TimedOut = failure is TimeoutException, Failure = failure?.ToString(),
                    DeadlineSeconds = seconds, ElapsedSeconds = elapsed.Elapsed.TotalSeconds,
                    StdoutEofObserved = stdout.IsCompletedSuccessfully, StderrEofObserved = stderr.IsCompletedSuccessfully
                }
            });
            return File.WriteAllTextAsync(log, witness + Environment.NewLine +
                (failure is null ? string.Empty : failure + Environment.NewLine) +
                (stdout.IsCompletedSuccessfully ? stdout.Result : "stdout EOF unobserved") + Environment.NewLine +
                (stderr.IsCompletedSuccessfully ? stderr.Result : "stderr EOF unobserved"));
        }
    }

    [Fact]
    public async Task BrowserOriginalBackupCleanupUsesFewerPublicationsThanSignedMembers()
    {
        foreach (var path in new[] { "game_state/world/world_map.json", "game_state/factions/faction_core.json",
                     "game_state/npcs/npc_core.json", "game_state/player/status_changes.json" })
            await _fs.WriteFileAtomicAsync(path, """{"original":true}""");
        var (engine, staged) = await PrepareBrowserInputStagingAsync(withRollback: true);
        var signed = JsonSerializer.Deserialize<GameEngine.PendingTurnSnapshotManifest>(
            staged.ManifestJson, SharedJsonOptions.PrettyCamelCaseUnsafeRelaxed)!;
        Assert.True(signed.RollbackBackups.Count >= 4);
        var publications = 0;
        await SessionOperationContext.RunParticipatingExpectedSessionAsync(_fs, staged.Binding.Generation, async () =>
        {
            using var original = _fs.BeginBrowserOriginalOperation(staged.Binding, staged);
            staged = await InvokePrivateAsync<PendingPlayerActionService.Staged>(engine, "ClaimBrowserTerminalAsync", staged);
            var originalManifest = await InvokePrivateTaskResultAsync(engine, "LoadPendingTurnSnapshotManifestAsync");
            var snapshot = await InvokePrivateTaskResultAsync(engine, "GetValidatedRollbackSnapshotAsync", originalManifest);
            await InvokePrivateTaskAsync(engine, "RestorePreTurnBackup", snapshot);
            var current = signed.RollbackBackups.Keys.ToDictionary(path => path,
                path => File.ReadAllBytes(_fs.ResolvePath(path)), StringComparer.Ordinal);
            var signedSnapshots = signed.Files.Values.ToDictionary(path => path,
                path => File.ReadAllBytes(_fs.ResolvePath(path)), StringComparer.Ordinal);
            Assert.All(signed.RollbackBackups.Values, path => Assert.True(File.Exists(_fs.ResolvePath(path))));
            _consolePublicationObserver = (phase, _) =>
            {
                if (phase == TrustedLocalPublicationPhase.IntentPublished) publications++;
            };
            try { InvokePrivate(engine, "CleanupBackup", snapshot); }
            finally { _consolePublicationObserver = null; }
            Assert.All(signed.RollbackBackups.Values, path => Assert.False(File.Exists(_fs.ResolvePath(path))));
            foreach (var (path, bytes) in current) Assert.Equal(bytes, File.ReadAllBytes(_fs.ResolvePath(path)));
            foreach (var (path, bytes) in signedSnapshots) Assert.Equal(bytes, File.ReadAllBytes(_fs.ResolvePath(path)));
            _fs.AllowBrowserOriginalCleanup();
            _fs.DeleteFile("input/turn_request.json");
            await InvokePrivateTaskAsync(engine, "CleanupPendingTurnSnapshotAsync");
            var request = JsonSerializer.Deserialize<TurnRequest>(staged.RequestJson, SharedJsonOptions.PrettyCamelCaseUnsafeRelaxed)!;
            var signal = JsonSerializer.Serialize(new { sessionId = request.SessionId, requestId = request.RequestId,
                turnNumber = request.TurnNumber, timestamp = DateTime.UtcNow.ToString("O"), status = "error", error = "Original controlled terminal error." });
            await InvokePrivateTaskAsync(engine, "FinishRestoredBrowserActionAsync", staged, "originalTerminalErrorRestored", signal);
            return true;
        });
        _directGachaOutput?.WriteLine($"signed backup members={signed.RollbackBackups.Count}; cleanup intent publications={publications}");
        Assert.InRange(publications, 1, signed.RollbackBackups.Count - 1);
    }

    [Fact]
    public async Task BrowserOriginalBackupBatchRestoresAllMembersWhenSecondDeletionFails()
    {
        foreach (var path in new[] { "game_state/world/world_map.json", "game_state/factions/faction_core.json",
                     "game_state/npcs/npc_core.json", "game_state/player/status_changes.json" })
            await _fs.WriteFileAtomicAsync(path, """{"original":true}""");
        var (engine, staged) = await PrepareBrowserInputStagingAsync(withRollback: true);
        var signed = JsonSerializer.Deserialize<GameEngine.PendingTurnSnapshotManifest>(
            staged.ManifestJson, SharedJsonOptions.PrettyCamelCaseUnsafeRelaxed)!;
        Assert.True(signed.RollbackBackups.Count >= 4);
        await SessionOperationContext.RunParticipatingExpectedSessionAsync(_fs, staged.Binding.Generation, async () =>
        {
            using var original = _fs.BeginBrowserOriginalOperation(staged.Binding, staged);
            staged = await InvokePrivateAsync<PendingPlayerActionService.Staged>(engine, "ClaimBrowserTerminalAsync", staged);
            var originalManifest = await InvokePrivateTaskResultAsync(engine, "LoadPendingTurnSnapshotManifestAsync");
            var snapshot = await InvokePrivateTaskResultAsync(engine, "GetValidatedRollbackSnapshotAsync", originalManifest);
            await InvokePrivateTaskAsync(engine, "RestorePreTurnBackup", snapshot);
            var backups = signed.RollbackBackups.Values.ToDictionary(path => path,
                path => File.ReadAllBytes(_fs.ResolvePath(path)), StringComparer.Ordinal);
            var canonical = signed.RollbackBackups.Keys.ToDictionary(path => path,
                path => File.ReadAllBytes(_fs.ResolvePath(path)), StringComparer.Ordinal);
            var reached = 0;
            var intents = 0;
            var primary = new IOException("controlled permanent failure after second rollback-cleanup member");
            _consolePublicationObserver = (phase, index) =>
            {
                if (phase == TrustedLocalPublicationPhase.IntentPublished) intents++;
                if (phase != TrustedLocalPublicationPhase.MemberPublished || index != 1) return;
                reached++;
                throw primary;
            };
            try { InvokePrivate(engine, "CleanupBackup", snapshot); }
            finally { _consolePublicationObserver = null; }
            Assert.Equal(1, reached);
            Assert.Equal(1, intents); // No automatic single-member replay after the failed group.
            foreach (var (path, bytes) in backups) Assert.Equal(bytes, File.ReadAllBytes(_fs.ResolvePath(path)));
            foreach (var (path, bytes) in canonical) Assert.Equal(bytes, File.ReadAllBytes(_fs.ResolvePath(path)));
            Assert.False(File.Exists(Path.Combine(_fs.RuntimeRootPath, "trusted-local-publication-v1", "active.json")));
            Assert.Equal(staged.Json, File.ReadAllText(_fs.ResolvePath(PendingPlayerActionService.PendingPath)));
            return true;
        });
    }

    [Fact]
    public async Task BrowserOriginalBackupBatchKeepsOversizeMemberOnOriginalWriter()
    {
        const string largePath = "game_state/world/world_map.json";
        foreach (var path in new[] { "game_state/factions/faction_core.json",
                     "game_state/npcs/npc_core.json", "game_state/player/status_changes.json" })
            await _fs.WriteFileAtomicAsync(path, """{"original":true}""");
        var full = _fs.ResolvePath(largePath);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        // Real valid JSON larger than the optional inline batch eligibility.
        // This technical bound must never reject the original file.
        using (var stream = new FileStream(full, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            stream.Write("{\"padding\":\""u8);
            var block = new byte[1024 * 1024];
            Array.Fill(block, (byte)'x');
            for (var i = 0; i < 65; i++) stream.Write(block);
            stream.Write("\"}"u8);
        }
        static string Digest(string path)
        {
            using var stream = File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(stream));
        }
        var before = Digest(full);
        var (engine, staged) = await PrepareBrowserInputStagingAsync(withRollback: true);
        var signed = JsonSerializer.Deserialize<GameEngine.PendingTurnSnapshotManifest>(
            staged.ManifestJson, SharedJsonOptions.PrettyCamelCaseUnsafeRelaxed)!;
        var largeBackup = _fs.ResolvePath(signed.RollbackBackups[largePath]);
        Assert.True(new FileInfo(largeBackup).Length > 64L * 1024 * 1024);
        var intents = new List<string[]>();
        await SessionOperationContext.RunParticipatingExpectedSessionAsync(_fs, staged.Binding.Generation, async () =>
        {
            using var original = _fs.BeginBrowserOriginalOperation(staged.Binding, staged);
            staged = await InvokePrivateAsync<PendingPlayerActionService.Staged>(engine, "ClaimBrowserTerminalAsync", staged);
            var originalManifest = await InvokePrivateTaskResultAsync(engine, "LoadPendingTurnSnapshotManifestAsync");
            var snapshot = await InvokePrivateTaskResultAsync(engine, "GetValidatedRollbackSnapshotAsync", originalManifest);
            await InvokePrivateTaskAsync(engine, "RestorePreTurnBackup", snapshot);
            _consolePublicationObserver = (phase, _) =>
            {
                if (phase != TrustedLocalPublicationPhase.IntentPublished) return;
                var journalPath = Path.Combine(_fs.RuntimeRootPath, "trusted-local-publication-v1", "active.json");
                using var journal = JsonDocument.Parse(File.ReadAllBytes(journalPath));
                intents.Add(journal.RootElement.GetProperty("Members").EnumerateArray()
                    .Select(member => member.GetProperty("Path").GetString()!).ToArray());
            };
            try { InvokePrivate(engine, "CleanupBackup", snapshot); }
            finally { _consolePublicationObserver = null; }
            Assert.All(signed.RollbackBackups.Values, path => Assert.False(File.Exists(_fs.ResolvePath(path))));
            Assert.Equal(before, Digest(full));
            Assert.Contains(intents, members => members.Length > 1 && !members.Contains(largeBackup));
            Assert.Single(intents.Where(members => members.Length == 1 && members[0] == largeBackup));
            Assert.Equal(1, intents.Sum(members => members.Count(path => path == largeBackup)));
            _fs.AllowBrowserOriginalCleanup();
            _fs.DeleteFile("input/turn_request.json");
            await InvokePrivateTaskAsync(engine, "CleanupPendingTurnSnapshotAsync");
            var request = JsonSerializer.Deserialize<TurnRequest>(staged.RequestJson, SharedJsonOptions.PrettyCamelCaseUnsafeRelaxed)!;
            var signal = JsonSerializer.Serialize(new { sessionId = request.SessionId, requestId = request.RequestId,
                turnNumber = request.TurnNumber, timestamp = DateTime.UtcNow.ToString("O"), status = "error", error = "Original controlled terminal error." });
            await InvokePrivateTaskAsync(engine, "FinishRestoredBrowserActionAsync", staged, "originalTerminalErrorRestored", signal);
            return true;
        });
        Assert.Equal(before, Digest(full));
    }

    private async Task PrepareSettledBrowserRecordAsync()
    {
        var (engine, staged) = await PrepareBrowserInputStagingAsync(withRollback: true);
        await SessionOperationContext.RunParticipatingExpectedSessionAsync(_fs, staged.Binding.Generation, async () =>
        {
            using var originalOwner = _fs.BeginBrowserOriginalOperation(staged.Binding, staged);
            staged = await InvokePrivateAsync<PendingPlayerActionService.Staged>(engine, "ClaimBrowserTerminalAsync", staged);
            var originalManifest = await InvokePrivateTaskResultAsync(engine, "LoadPendingTurnSnapshotManifestAsync");
            var snapshot = await InvokePrivateTaskResultAsync(engine, "GetValidatedRollbackSnapshotAsync", originalManifest);
            await InvokePrivateTaskAsync(engine, "RestorePreTurnBackup", snapshot);
            InvokePrivate(engine, "CleanupBackup", snapshot);
            _fs.AllowBrowserOriginalCleanup();
            _fs.DeleteFile("input/turn_request.json");
            await InvokePrivateTaskAsync(engine, "CleanupPendingTurnSnapshotAsync");
            var request = JsonSerializer.Deserialize<TurnRequest>(staged.RequestJson, SharedJsonOptions.PrettyCamelCaseUnsafeRelaxed)!;
            var signal = JsonSerializer.Serialize(new { sessionId = request.SessionId, requestId = request.RequestId, turnNumber = request.TurnNumber,
                timestamp = DateTime.UtcNow.ToString("O"), status = "error", error = "Original controlled terminal error." });
            await InvokePrivateTaskAsync(engine, "FinishRestoredBrowserActionAsync", staged, "originalTerminalErrorRestored", signal);
            return true;
        });
    }
    [Fact]
    public async Task BrowserInput_ConflictBeforePublicationPreservesCompetingRequestAndOriginalSlot()
    {
        CopyDirectory(TestRepoPaths.BaseSessionRoot, _fs.GameSessionPath);
        // This checked-in example predates the client-owned effective storage
        // access projection. Restore only that derived baseline before queueing
        // so the test reaches its actual competing-publication cut.
        var map = JsonNode.Parse((await _fs.ReadFileAsync(MortalLocationMaterializationContract.WorldMapPath))!)!.AsObject();
        var previousAccess = await _fs.ReadFileAsync(MortalStorageAccessProjection.StatePath);
        var priorAccess = previousAccess is null ? null : JsonNode.Parse(previousAccess)!.AsObject();
        var baselineIssues = MortalStorageAccessProjection.ValidateCanonical(map, priorAccess);
        _directGachaOutput?.WriteLine("Original example storage projection issues: " + JsonSerializer.Serialize(baselineIssues));
        var access = MortalStorageAccessProjection.Build(map, priorAccess);
        Assert.True(access.IsValid, JsonSerializer.Serialize(access.Issues));
        await _fs.WriteFileAtomicAsync(MortalStorageAccessProjection.StatePath, access.Root!.ToJsonString());
        Assert.Empty(MortalStorageAccessProjection.ValidateCanonical(map, access.Root));
        var binding = await QueueBrowserInputAsync();
        const string other = "{\"requestId\":\"competing-at-staging-publication\"}";
        var injected = false;
        _consoleMutationObserver = path =>
        {
            if (injected || path != PendingTurnSnapshotAuthority.AuthorityPath) return;
            injected = true;
            File.WriteAllText(_fs.ResolvePath("input/turn_request.json"), other);
        };
        var logger = new SpiritualLifecycleTestLogger();
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => InvokePrivateTaskAsync(CreateGameEngine(
            new QueuedConsoleInputSource([Key(ConsoleKey.Enter)]), logger: logger),
            "ProcessPlayerTurn", binding.Action, null, null, null, true, binding));
        Assert.True(injected, "Competing request cut not reached: " + failure + "\n" + logger.Describe());
        Assert.Equal(other, File.ReadAllText(_fs.ResolvePath("input/turn_request.json")));
        Assert.Equal("preparing", JsonNode.Parse(File.ReadAllText(_fs.ResolvePath(PendingPlayerActionService.PendingPath)))!["status"]!.GetValue<string>());
        Assert.True(File.Exists(_fs.ResolvePath(PendingTurnSnapshotAuthority.AuthorityPath)));
    }

    [Theory]
    [InlineData("cancel")]
    [InlineData("error")]
    [InlineData("gm_terminal_wait_timeout")]
    [InlineData("gm_runtime_unavailable")]
    public async Task BrowserInput_TerminalDispositionSettlesOrBlocksBeforeContinuation(string disposition)
    {
        CopyDirectory(TestRepoPaths.BaseSessionRoot, _fs.GameSessionPath);
        var binding = await QueueBrowserInputAsync();
        var input = new QueuedConsoleInputSource([Key(ConsoleKey.Enter)]);
        GameEngine? engine = null;
        engine = CreateGameEngine(input, finalizationHooks: new GameEngineSessionFinalizationHooks
        {
            AtCheckpointAsync = async checkpoint =>
            {
                if (checkpoint != SessionFinalizationCheckpoint.TerminalWaitStarted) return;
                if (disposition == "cancel") { input.Enqueue(Key(ConsoleKey.Escape)); return; }
                if (disposition != "error")
                {
                    Assert.True(await InvokePrivateAsync<bool>(engine!, "TryWriteHarnessTerminalErrorAsync", disposition, "Controlled synthetic GM diagnostic."));
                    return;
                }
                var request = await WaitForTurnRequestAsync();
                await _fs.WriteFileAtomicAsync("ready/turn_error.json", JsonSerializer.Serialize(new
                {
                    sessionId = request.SessionId, requestId = request.RequestId, turnNumber = request.TurnNumber,
                    timestamp = DateTime.UtcNow.ToString("O"), status = "error", error = "Controlled original GM terminal error."
                }, SharedJsonOptions.PrettyCamelCaseUnsafeRelaxed));
            }
        });
        await InvokePrivateTaskAsync(engine, "ProcessPlayerTurn", binding.Action, null, null, null, true, binding);
        if (disposition != "error")
        {
            // Local waiter completion proves no external worker stop or late-output fence.
            Assert.True(File.Exists(_fs.ResolvePath(PendingPlayerActionService.PendingPath)));
            Assert.Equal("terminalProcessing", JsonNode.Parse(File.ReadAllText(_fs.ResolvePath(PendingPlayerActionService.PendingPath)))!["status"]!.GetValue<string>());
            var before = BrowserRecoveryTree();
            var refusal = await Assert.ThrowsAnyAsync<InvalidOperationException>(() => InvokePrivateTaskAsync(CreateGameEngine(), "ClassifyBrowserRecoveryAsync"));
            Assert.True(_fs.IsOriginalBrowserPhaseRefusal(refusal));
            AssertBrowserRecoveryTree(before);
        }
        else Assert.False(_fs.FileExists(PendingPlayerActionService.PendingPath));
        if (disposition == "error")
        {
            Assert.False(File.Exists(_fs.ResolvePath("input/turn_request.json")));
            Assert.False(File.Exists(_fs.ResolvePath(PendingTurnSnapshotAuthority.AuthorityPath)));
        }
        else
        {
            Assert.True(File.Exists(_fs.ResolvePath("input/turn_request.json")));
            Assert.Equal(disposition != "cancel", File.Exists(_fs.ResolvePath("ready/turn_error.json")));
            Assert.True(File.Exists(_fs.ResolvePath(PendingTurnSnapshotAuthority.AuthorityPath)));
        }
        Assert.Equal(0, GetPrivateField<GameLoop>(engine, "_gameLoop").TurnNumber);
    }

    [Fact]
    public async Task BrowserInput_OriginalIdleInspectionsBackOffBeforeExactTerminalError()
    {
        CopyDirectory(TestRepoPaths.BaseSessionRoot, _fs.GameSessionPath);
        // The checked-in example predates effective storage access. Use the
        // existing client-owned projection builder before the original turn.
        var map = JsonNode.Parse((await _fs.ReadFileAsync(MortalLocationMaterializationContract.WorldMapPath))!)!.AsObject();
        var access = MortalStorageAccessProjection.Build(map, null);
        Assert.True(access.IsValid, JsonSerializer.Serialize(access.Issues));
        await _fs.WriteFileAtomicAsync(MortalStorageAccessProjection.StatePath, access.Root!.ToJsonString());
        Assert.Empty(MortalStorageAccessProjection.ValidateCanonical(map, access.Root));
        var binding = await QueueBrowserInputAsync();
        var input = new QueuedConsoleInputSource([Key(ConsoleKey.Enter)]);
        var inspections = new List<long>();
        var observedBindings = new List<(bool Original, bool Bound, string? Generation)>();
        var logger = new SpiritualLifecycleTestLogger();
        TurnRequest? original = null;
        var engine = CreateGameEngine(input, configureSettings: settings => { InertRealmSettings(settings); settings.GmTimeoutSeconds = 120; },
            finalizationHooks: new GameEngineSessionFinalizationHooks
            {
                AtCheckpointAsync = async checkpoint =>
                {
                    if (checkpoint == SessionFinalizationCheckpoint.TerminalWaitStarted)
                    {
                        original = await WaitForTurnRequestAsync();
                        return;
                    }
                    if (checkpoint != SessionFinalizationCheckpoint.TerminalSignalInspectionLeaseAcquired) return;
                    inspections.Add(Stopwatch.GetTimestamp());
                    observedBindings.Add((_fs.HasBrowserOriginalOperation, SessionOperationContext.TryGetExpectedGeneration(_fs.BasePath, out var generation), generation));
                    if (inspections.Count != 4) return;
                    Assert.NotNull(original);
                    // Test-owned exact terminal publication at actual inspection; no replay,
                    // no independent external worker or runtime-timeout qualification.
                    var error = JsonSerializer.Serialize(new
                    {
                        sessionId = original.SessionId, requestId = original.RequestId, turnNumber = original.TurnNumber,
                        timestamp = DateTime.UtcNow.ToString("O"), status = "error", error = "Controlled paced original GM error."
                    }, SharedJsonOptions.PrettyCamelCaseUnsafeRelaxed);
                    File.WriteAllText(_fs.ResolvePath("ready/turn_error.json"), error);
                }
            }, logger: logger);
        await InvokePrivateTaskAsync(engine, "ProcessPlayerTurn", binding.Action, null, null, null, true, binding);
        Assert.True(inspections.Count == 4, $"Inspection count {inspections.Count}; original {original?.RequestId}; binding {binding.ActionId}; {logger.Describe()}");
        Assert.NotNull(original);
        Assert.Equal(binding.ActionId, original.RequestId);
        Assert.All(observedBindings, row => { Assert.True(row.Original); Assert.True(row.Bound); Assert.Equal(binding.Generation, row.Generation); });
        var gaps = inspections.Zip(inspections.Skip(1), (a,b) => Stopwatch.GetElapsedTime(a,b).TotalSeconds).ToArray();
        _directGachaOutput?.WriteLine("Actual original idle inspection gaps: " + JsonSerializer.Serialize(gaps));
        Assert.False(_fs.FileExists(PendingPlayerActionService.PendingPath));
        Assert.False(_fs.FileExists("input/turn_request.json"));
        Assert.False(_fs.FileExists(PendingTurnSnapshotAuthority.AuthorityPath));
        Assert.Equal(0, GetPrivateField<GameLoop>(engine, "_gameLoop").TurnNumber);
        Assert.True(gaps.Sum() < 20, "Actual idle inspection fixture exceeded an uncontended timing bound: " + JsonSerializer.Serialize(gaps));
        Assert.True(gaps[0] >= 0.9 && gaps[1] >= 1.8 && gaps[2] >= 3.5,
            "Actual idle inspections must increase the delay (1,2,4 seconds): " + JsonSerializer.Serialize(gaps));
    }

    [Theory]
    [InlineData(1, 1000, 15000, 120, 1000)]
    [InlineData(2, 1000, 15000, 120, 2000)]
    [InlineData(4, 1000, 15000, 120, 4000)]
    [InlineData(8, 1000, 15000, 120, 4000)]
    [InlineData(4, 14500, 15000, 120, 500)]
    [InlineData(4, 19500, 20000, 120, 500)]
    [InlineData(4, 16000, 15000, 120, 0)]
    [InlineData(4, 119750, 130000, 120, 250)]
    [InlineData(4, 120000, 130000, 120, 0)]
    [InlineData(4, 120100, 130000, 120, 0)]
    [InlineData(4, 1000, 15000, int.MaxValue, 4000)]
    public void BrowserInput_OriginalIdleInspectionDelayClampsToExistingDeadlines(int nominal,
        int nowMilliseconds, int healthMilliseconds, int timeoutSeconds, int expectedMilliseconds)
    {
        var start = DateTime.UnixEpoch;
        Assert.Equal(TimeSpan.FromMilliseconds(expectedMilliseconds),
            GameEngine.BrowserOriginalIdleInspectionDelay(nominal, start.AddMilliseconds(nowMilliseconds),
                start, start.AddMilliseconds(healthMilliseconds), timeoutSeconds));
    }

    [Fact]
    public async Task BrowserInput_ProcessRefusesCompetingRequestBeforeMutatingValidation()
    {
        var binding = await QueueBrowserInputAsync();
        await _fs.WriteFileAtomicAsync("input/turn_request.json", "{\"requestId\":\"competing-before-validation\"}");
        var before = BrowserRecoveryTree();
        await Assert.ThrowsAsync<InvalidOperationException>(() => InvokePrivateTaskAsync(CreateGameEngine(),
            "ProcessPlayerTurn", binding.Action, null, null, null, true, binding));
        AssertBrowserRecoveryTree(before);
    }

    [Fact]
    public async Task BrowserInput_CompetingRequestAfterSelectionCannotBeOverwrittenByClaim()
    {
        var binding = await QueueBrowserInputAsync();
        var pending = File.ReadAllBytes(_fs.ResolvePath(PendingPlayerActionService.PendingPath));
        await _fs.WriteFileAtomicAsync("input/turn_request.json", "{\"requestId\":\"other-original-request\"}");
        var competing = File.ReadAllBytes(_fs.ResolvePath("input/turn_request.json"));
        var engine = CreateGameEngine();
        await Assert.ThrowsAsync<InvalidOperationException>(() => InvokePrivateTaskAsync(engine, "ClaimBrowserPreparationAsync", binding));
        Assert.Equal(pending, File.ReadAllBytes(_fs.ResolvePath(PendingPlayerActionService.PendingPath)));
        Assert.Equal(competing, File.ReadAllBytes(_fs.ResolvePath("input/turn_request.json")));
    }

    [Fact]
    public async Task BrowserInput_PreparingMenuRefusesBeforeHealthMutationAndPreservesEvidence()
    {
        var binding = await QueueBrowserInputAsync();
        var engine = CreateGameEngine();
        await InvokePrivateTaskAsync(engine, "ClaimBrowserPreparationAsync", binding);
        var before = BrowserRecoveryTree();
        Assert.False(await InvokePrivateAsync<bool>(engine, "HasCurrentSessionCoreAsync"));
        AssertBrowserRecoveryTree(before);
    }

    [Fact]
    public async Task BrowserInput_StagedMenuDescriptionDoesNotInitializeOrRepairCanonicalState()
    {
        var (engine, _) = await PrepareBrowserInputStagingAsync();
        const string story = "stories/staged_menu.jsonl";
        Directory.CreateDirectory(Path.GetDirectoryName(_fs.ResolvePath(story))!);
        await File.WriteAllTextAsync(_fs.ResolvePath(story), """{"turn":42}""");
        var before = BrowserRecoveryTree();
        var reads = 0;
        _consoleCanonicalReadObserver = path =>
        {
            if (path == story) reads++;
            return Task.CompletedTask;
        };
        try
        {
            await InvokePrivateTaskAsync(engine, "BuildContinueDescriptionAsync");
            Assert.Equal(1, reads);
            AssertBrowserRecoveryTree(before);
        }
        finally
        {
            _consoleCanonicalReadObserver = null;
        }
    }

    [Fact]
    public async Task BrowserInput_ProcessingReentryRefusesBeforeReplayOrEvidenceCleanup()
    {
        var (engine, staged) = await PrepareBrowserInputStagingAsync();
        await InvokePrivateTaskAsync(engine, "ClaimBrowserTerminalAsync", staged);
        var before = BrowserRecoveryTree();
        var restarted = CreateGameEngine();
        var refusal = await Assert.ThrowsAnyAsync<InvalidOperationException>(() => InvokePrivateTaskAsync(restarted, "ClassifyBrowserRecoveryAsync"));
        Assert.True(_fs.IsOriginalBrowserPhaseRefusal(refusal));
        AssertBrowserRecoveryTree(before);
    }

    [Fact]
    public async Task BrowserInput_AcceptedRecordReentryOnlyDequeuesOriginalSlotAndKeepsHistory()
    {
        await PrepareAcceptedBrowserRecordAsync();
        var before = BrowserRecoveryTree();
        await InvokePrivateTaskAsync(CreateGameEngine(), "ClassifyBrowserRecoveryAsync");
        Assert.False(File.Exists(_fs.ResolvePath(PendingPlayerActionService.PendingPath)));
        Assert.True(before.Remove(Path.GetRelativePath(_fs.BasePath,
            _fs.ResolvePath(PendingPlayerActionService.PendingPath)).Replace('\\', '/')));
        AssertBrowserRecoveryTree(before);
        await InvokePrivateTaskAsync(CreateGameEngine(), "ClassifyBrowserRecoveryAsync");
        AssertBrowserRecoveryTree(before);
    }

    [Theory]
    [InlineData("history")]
    [InlineData("proof")]
    [InlineData("new-request")]
    [InlineData("generation")]
    public async Task BrowserInput_DamagedAcceptedRecordRefusesAndPreservesAllRemainingEvidence(string damage)
    {
        await PrepareAcceptedBrowserRecordAsync();
        var pendingPath = _fs.ResolvePath(PendingPlayerActionService.PendingPath);
        var pending = JsonNode.Parse(File.ReadAllText(pendingPath))!.AsObject();
        if (damage == "new-request")
            await _fs.WriteFileAtomicAsync("input/turn_request.json", "{\"requestId\":\"newer-original-request\"}");
        else if (damage == "history")
        {
            var proof = JsonNode.Parse(pending["phaseProof"]!.GetValue<string>())!.AsObject();
            var path = proof["story"]!["path"]!.GetValue<string>();
            File.AppendAllText(_fs.ResolvePath(path), proof["story"]!["rowJson"]!.GetValue<string>() + "\n");
        }
        else
        {
            pending[damage == "proof" ? "phaseProofHash" : "sessionGeneration"] = "damaged-original-binding";
            await _fs.WriteFileAtomicAsync(PendingPlayerActionService.PendingPath, pending.ToJsonString());
        }
        var before = BrowserRecoveryTree();
        await Assert.ThrowsAsync<InvalidDataException>(() => InvokePrivateTaskAsync(CreateGameEngine(), "ClassifyBrowserRecoveryAsync"));
        AssertBrowserRecoveryTree(before);
    }

    private Task<PendingPlayerActionService.Binding> QueueBrowserInputAsync(FileSystemManager? files = null) =>
        SessionOperationContext.RunParticipatingCurrentSessionAsync(files ?? _fs, async () =>
        {
            files ??= _fs;
            await using var lease = await files.AcquireCanonicalWriteLeaseAsync();
            var root = PendingPlayerActionService.PrepareQueued(files, lease, "Я читаю исходное письмо.", "browser-composer", DateTime.UtcNow.ToString("O"));
            var json = root.ToJsonString();
            await files.WriteFileAtomicAsync(lease, PendingPlayerActionService.PendingPath, json);
            return PendingPlayerActionService.Parse(json, files.GetOrCreateSessionGeneration(lease)).Binding;
        });

    private async Task<(GameEngine Engine, PendingPlayerActionService.Staged Staged)> PrepareBrowserInputStagingAsync(bool withRollback = false, FileSystemManager? files = null)
    {
        files ??= _fs;
        await files.WriteFileAtomicAsync("game_state/meta/soul_state.json",
            "{\"soulName\":\"Проверочная душа\",\"sessionId\":\"browser-recovery-session\",\"currentRealm\":\"Mortal World\",\"currentIncarnation\":1}");
        var binding = await QueueBrowserInputAsync(files);
        var engine = CreateGameEngine(new QueuedConsoleInputSource([Key(ConsoleKey.Enter)]), fileSystem: files);
        GetPrivateField<GameLoop>(engine, "_gameLoop").SetSession("browser-recovery-session", 0);
        return await SessionOperationContext.RunParticipatingExpectedSessionAsync(files, binding.Generation, async () =>
        {
            using var original = files.BeginBrowserOriginalOperation(binding);
        await InvokePrivateTaskAsync(engine, "ClaimBrowserPreparationAsync", binding);
        var request = new TurnRequest
        {
            SessionId = "browser-recovery-session", RequestId = binding.ActionId, TurnNumber = 1,
            PlayerAction = binding.Action, Timestamp = DateTime.UtcNow.ToString("O"), PreGeneratedDices1d20 = [3, 17],
            ProgressionControl = new ProgressionControl { CurrentRealm = "Mortal World" }
        };
        var rollback = withRollback ? await InvokePrivateTaskResultAsync(engine, "CreatePreTurnBackup", binding.ActionId) : null;
        await InvokePrivateTaskAsync(engine, "CreateCanonicalBaselineSnapshotAsync", request, rollback, "обработки хода", binding);
        var staged = await InvokePrivateAsync<PendingPlayerActionService.Staged>(engine, "PublishBrowserStagingAsync", binding,
            JsonSerializer.Serialize(request, SharedJsonOptions.PrettyCamelCaseUnsafeRelaxed));
            return (engine, staged);
        });
    }

    [Fact]
    public async Task BrowserInput_ActiveAcceptedCleanupUsesPhysicalHistoryStream()
    {
        await PrepareAcceptedBrowserRecordAsync(async story =>
        {
            Assert.True(_fs.HasBrowserOriginalOperation);
            await using var lease = await _fs.AcquireCanonicalWriteLeaseAsync();
            int inspected = 0;
            var verified = await _fs.InspectAcceptedBrowserHistoryAsync(lease, story.Path, (source, length) =>
            {
                Assert.IsType<FileStream>(source);
                Assert.Equal((long)story.PrefixBytes, length);
                inspected++;
                return BrowserAcceptedHistoryScan.VerifyPrefix(source, length,
                    new BrowserAcceptedHistoryScan.Prefix(story.PrefixBytes, story.PrefixHash));
            });
            Assert.True(verified);
            Assert.Equal(1, inspected);
        });
    }

    private async Task PrepareAcceptedBrowserRecordAsync(Func<PendingPlayerActionService.StoryProof, Task>? observeOwned = null)
    {
        var (engine, staged) = await PrepareBrowserInputStagingAsync();
        await SessionOperationContext.RunParticipatingExpectedSessionAsync(_fs, staged.Binding.Generation, async () =>
        {
            using var originalOwner = _fs.BeginBrowserOriginalOperation(staged.Binding, staged);
            staged = await InvokePrivateAsync<PendingPlayerActionService.Staged>(engine, "ClaimBrowserTerminalAsync", staged);
            var story = await InvokePrivateAsync<PendingPlayerActionService.StoryProof>(engine, "AppendBrowserStoryAsync", staged,
                new GameResponse { Response = "Исходное письмо прочитано." }, "Берег", null);
            // Component fixture establishes completed original artifact inventory explicitly;
            // it does not qualify gameplay's terminal branch, which has its own actual C5 chain.
            _fs.AllowBrowserOriginalCleanup();
            _fs.DeleteFile("input/turn_request.json");
            await InvokePrivateTaskAsync(engine, "CleanupPendingTurnSnapshotAsync");
            await InvokePrivateTaskAsync(engine, "FinishAcceptedBrowserActionAsync", staged, story);
            if (observeOwned is not null) await observeOwned(story);
            return true;
        });
    }
    private Dictionary<string, byte[]> BrowserRecoveryTree() => Directory.EnumerateFiles(_fs.BasePath, "*", SearchOption.AllDirectories)
        .Where(path => !Path.GetRelativePath(_fs.BasePath, path).StartsWith(".boe_runtime", StringComparison.Ordinal))
        .ToDictionary(path => Path.GetRelativePath(_fs.BasePath, path).Replace('\\', '/'), File.ReadAllBytes, StringComparer.Ordinal);

    private void AssertBrowserRecoveryTree(Dictionary<string, byte[]> before)
    {
        var after = BrowserRecoveryTree();
        Assert.Equal(before.Keys.Order(), after.Keys.Order());
        foreach (var pair in before) Assert.Equal(pair.Value, after[pair.Key]);
    }
}
