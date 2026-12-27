using System.Diagnostics;
using System.Text.Json;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Spectre.Console;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed partial class GameEngineTurnLifecycleTests
{
    [Theory]
    [InlineData("prolonged-release")]
    [InlineData("released")]
    [InlineData("post-open-integrity")]
    public async Task TerminalWaitDistinguishesPhysicalContentionFromPostOpenIntegrityFailure(string mode)
    {
        // Diagnostic qualification of the existing local waiter, not remote-owner admission,
        // a prescription to suppress contention, or identification of the mm5 exception.
        Assert.True(OperatingSystem.IsLinux());
        var armed = false;
        var contentions = 0;
        var opened = 0;
        var inspections = 0;
        var physicalStart = 0;
        FileStream? held = null;
        long holderOpenedAt = 0, holderReleasedAt = 0;
        using var releaseTimerCancellation = new CancellationTokenSource();
        Task? plannedRelease = null;
        void ReleaseRawHolder()
        {
            var original = Interlocked.Exchange(ref held, null);
            if (original == null) return;
            original.Dispose();
            holderReleasedAt = Stopwatch.GetTimestamp(); // Test-owned physical fact, not a production event.
        }
        var originalError = Console.Error;
        var oldRoute = Environment.GetEnvironmentVariable("BOE_TEST_CANONICAL_LEASE_TRACE_ROUTE");
        var oldPath = Environment.GetEnvironmentVariable("BOE_TEST_CANONICAL_LEASE_TRACE_DIR");
        var oldNonce = Environment.GetEnvironmentVariable("BOE_MAIN_STOP_DIAGNOSTIC_NONCE");
        var nonce = Guid.NewGuid().ToString("N");
        using var physicalOutput = new StringWriter();
        var integrityFailure = new InvalidDataException("terminal inspection post-open integrity sentinel");
        var files = new FileSystemManager(_rootPath, NullLogger<FileSystemManager>.Instance,
            PhysicalLoadTransactionOperations.Instance, new FileSystemManagerHooks
            {
                CanonicalWriteLockContendedAsync = () =>
                {
                    if (armed)
                    {
                        Interlocked.Increment(ref contentions);
                        if (mode == "released") ReleaseRawHolder();
                    }
                    return Task.CompletedTask;
                },
                AfterCanonicalWriteLockOpenedAsync = () =>
                {
                    if (armed)
                    {
                        Interlocked.Increment(ref opened);
                        if (mode == "post-open-integrity") return Task.FromException(integrityFailure);
                    }
                    return Task.CompletedTask;
                }
            });
        var input = new QueuedConsoleInputSource([]);
        var engine = CreateGameEngine(input, settings =>
        {
            InertRealmSettings(settings);
            settings.GmTimeoutSeconds = 900;
        }, new GameEngineSessionFinalizationHooks
        {
            AtCheckpointAsync = checkpoint =>
            {
                if (checkpoint == SessionFinalizationCheckpoint.TerminalWaitStarted)
                {
                    physicalStart = physicalOutput.GetStringBuilder().Length;
                    // Timeout/status inspection has finished. The next real polling lease,
                    // not a preparation write or diagnostic read, meets this independent handle.
                    if (mode != "post-open-integrity")
                    {
                        held = new FileStream(files.CanonicalWriteLockPath, FileMode.Open,
                            FileAccess.ReadWrite, FileShare.None);
                        holderOpenedAt = Stopwatch.GetTimestamp();
                        if (mode == "prolonged-release")
                        {
                            // Independent lived holder; release only after the
                            // former 25-second test boundary, not on an access attempt.
                            plannedRelease = Task.Run(async () =>
                            {
                                await Task.Delay(TimeSpan.FromSeconds(26), releaseTimerCancellation.Token);
                                ReleaseRawHolder();
                            });
                        }
                    }
                    armed = true;
                }
                if (checkpoint == SessionFinalizationCheckpoint.TerminalSignalInspectionLeaseAcquired)
                    Interlocked.Increment(ref inspections);
                return Task.CompletedTask;
            }
        }, files);
        var paths = new[] { "input/turn_request.json", "ready/turn_complete.json", "game_state/world/weather.json" };
        await files.WriteFileAtomicAsync(paths[0], "{\"sessionId\":\"terminal-contention\",\"requestId\":\"original\",\"turnNumber\":42}");
        await files.WriteFileAtomicAsync(paths[1], "{\"status\":\"success\",\"requestId\":\"original\"}");
        await files.WriteFileAtomicAsync(paths[2], "{\"description\":\"unchanged\"}");
        var before = paths.ToDictionary(path => path, path => File.ReadAllBytes(files.ResolvePath(path)));
        var originalConsole = AnsiConsole.Console;
        using var output = new StringWriter();
        Task<GameEngine.TerminalSignalWaitOutcome>? operation = null;
        GameEngine.TerminalSignalWaitOutcome? outcome = null;
        Exception? failure = null;
        Exception? cleanupFailure = null;
        var elapsed = Stopwatch.StartNew();
        try
        {
            Environment.SetEnvironmentVariable("BOE_TEST_CANONICAL_LEASE_TRACE_ROUTE", "stderr");
            Environment.SetEnvironmentVariable("BOE_TEST_CANONICAL_LEASE_TRACE_DIR", null);
            Environment.SetEnvironmentVariable("BOE_MAIN_STOP_DIAGNOSTIC_NONCE", nonce);
            Console.SetError(TextWriter.Synchronized(physicalOutput));
            AnsiConsole.Console = AnsiConsole.Create(new AnsiConsoleSettings
            {
                Ansi = AnsiSupport.No, Interactive = InteractionSupport.No,
                Out = new AnsiConsoleOutput(output)
            });
            operation = engine.WaitForTerminalSignalAsync();
            try { outcome = await operation.WaitAsync(TimeSpan.FromSeconds(mode == "prolonged-release" ? 100 : 25)); }
            catch (Exception error) { failure = error; }
        }
        finally
        {
            armed = false;
            releaseTimerCancellation.Cancel();
            if (plannedRelease != null)
            {
                try { await plannedRelease; }
                catch (OperationCanceledException) when (releaseTimerCancellation.IsCancellationRequested) { }
                catch (Exception error) { cleanupFailure = error; }
            }
            try { ReleaseRawHolder(); }
            catch (Exception error) { cleanupFailure = error; }
            // A failed assertion/observation does not abandon the original waiter or its tasks.
            // The original ready signal remains available after release; Escape is only teardown.
            input.Enqueue(Key(ConsoleKey.Escape));
            if (operation != null)
            {
                try { await operation.WaitAsync(TimeSpan.FromSeconds(mode == "prolonged-release" ? 65 : 5)); }
                catch (Exception error)
                {
                    if (!ReferenceEquals(error, failure))
                        cleanupFailure = cleanupFailure == null ? error : new AggregateException(cleanupFailure, error);
                }
            }
            AnsiConsole.Console = originalConsole;
            Console.SetError(originalError);
            Environment.SetEnvironmentVariable("BOE_MAIN_STOP_DIAGNOSTIC_NONCE", oldNonce);
            Environment.SetEnvironmentVariable("BOE_TEST_CANONICAL_LEASE_TRACE_ROUTE", oldRoute);
            Environment.SetEnvironmentVariable("BOE_TEST_CANONICAL_LEASE_TRACE_DIR", oldPath);
        }
        var observedContentions = contentions;
        var observedOpened = opened;
        var observedInspections = inspections;
        await using (var fresh = await files.AcquireCanonicalWriteLeaseAsync()) Assert.True(fresh.IsActive);
        _directGachaOutput?.WriteLine(JsonSerializer.Serialize(new
        {
            mode, outcome, Failure = failure?.ToString(), CleanupFailure = cleanupFailure?.ToString(),
            observedContentions, observedOpened, observedInspections,
            RawPhysicalHolderOpenedAt = holderOpenedAt, RawPhysicalHolderReleasedAt = holderReleasedAt,
            OriginalTaskCompleted = operation?.IsCompleted == true,
            OriginalTaskStatus = operation?.Status.ToString(), FreshLeaseAcquired = true,
            ElapsedSeconds = elapsed.Elapsed.TotalSeconds
        }));
        Assert.Null(cleanupFailure);
        Assert.True(operation?.IsCompleted == true);
        foreach (var pair in before) Assert.Equal(pair.Value, File.ReadAllBytes(files.ResolvePath(pair.Key)));
        Assert.False(File.Exists(files.ResolvePath("ready/turn_error.json")));
        if (mode is "released" or "prolonged-release")
        {
            Assert.Null(failure);
            Assert.Equal(GameEngine.TerminalSignalWaitOutcome.Completed, outcome);
            if (mode == "released") Assert.Equal(1, observedContentions);
            else Assert.True(observedContentions >= 5);
            Assert.Equal(1, observedOpened);
            Assert.Equal(1, observedInspections);
        }
        else
        {
            Assert.Null(outcome);
            Assert.Same(integrityFailure, failure);
            Assert.False(files.IsOriginalCanonicalLockContention(failure!));
            Assert.Equal(0, observedContentions);
            Assert.Equal(0, observedInspections);
            Assert.Equal(1, observedOpened);
        }
        var observations = ReadPhysicalLeaseEvents(physicalOutput.ToString()[physicalStart..]);
        _directGachaOutput?.WriteLine(physicalOutput.ToString());
        Assert.NotEmpty(observations); // Initial RED: actual physical intervals are not emitted yet.
        Assert.All(observations, row =>
        {
            Assert.Equal(nonce, row.GetProperty("Nonce").GetString());
            Assert.Equal(Environment.ProcessId, row.GetProperty("ProcessId").GetInt32());
            Assert.Equal(files.BasePath, row.GetProperty("Root").GetString());
            Assert.Equal("SessionMutation", row.GetProperty("Purpose").GetString());
            Assert.True(row.GetProperty("Occurrence").GetInt64() > 0);
            Assert.Equal(JsonValueKind.Null, row.GetProperty("OriginalPin").ValueKind);
            Assert.True(row.GetProperty("CaptureMonotonicTimestamp").GetInt64() > 0);
            Assert.True(row.GetProperty("CapturedAtUtc").TryGetDateTimeOffset(out _));
        });
        var openedRows = observations.Where(x => PhysicalStage(x) == "physical-opened").ToArray();
        var grants = observations.Where(x => PhysicalStage(x) == "lease-granted").ToArray();
        var closes = observations.Where(x => PhysicalStage(x) == "physical-dispose-completed").ToArray();
        Assert.Single(openedRows);
        Assert.Equal(openedRows.Length, closes.Length);
        foreach (var openedRow in openedRows)
        {
            var id = openedRow.GetProperty("Occurrence").GetInt64();
            var close = Assert.Single(closes.Where(x => x.GetProperty("Occurrence").GetInt64() == id));
            Assert.True(close.GetProperty("CaptureMonotonicTimestamp").GetInt64() >= openedRow.GetProperty("CaptureMonotonicTimestamp").GetInt64());
        }
        Assert.Equal(mode is "released" or "prolonged-release" ? 1 : 0, grants.Length);
        foreach (var grant in grants)
        {
            var id = grant.GetProperty("Occurrence").GetInt64();
            var openedRow = Assert.Single(openedRows.Where(x => x.GetProperty("Occurrence").GetInt64() == id));
            var close = Assert.Single(closes.Where(x => x.GetProperty("Occurrence").GetInt64() == id));
            Assert.True(openedRow.GetProperty("CaptureMonotonicTimestamp").GetInt64() <= grant.GetProperty("CaptureMonotonicTimestamp").GetInt64());
            Assert.True(grant.GetProperty("CaptureMonotonicTimestamp").GetInt64() <= close.GetProperty("CaptureMonotonicTimestamp").GetInt64());
        }
        Assert.DoesNotContain(observations, row => PhysicalStage(row) == "contention-exhausted");
        if (mode is "released" or "prolonged-release")
        {
            // Raw-holder timestamps are separate test facts, not manufactured BOE events.
            Assert.True(holderOpenedAt > 0 && holderReleasedAt >= holderOpenedAt);
            Assert.True(holderReleasedAt <= openedRows[0].GetProperty("CaptureMonotonicTimestamp").GetInt64());
            if (mode == "prolonged-release")
                Assert.True(Stopwatch.GetElapsedTime(holderOpenedAt, holderReleasedAt) >= TimeSpan.FromSeconds(25));
        }
    }

    private static string? PhysicalStage(JsonElement row) => row.GetProperty("Stage").GetString();
    private static JsonElement[] ReadPhysicalLeaseEvents(string text) => text.Split('\n')
        .Where(line => line.StartsWith("BOE_CANONICAL_LEASE_OBSERVATION ", StringComparison.Ordinal))
        .Select(line => JsonDocument.Parse(line["BOE_CANONICAL_LEASE_OBSERVATION ".Length..]).RootElement.Clone()).ToArray();
}
