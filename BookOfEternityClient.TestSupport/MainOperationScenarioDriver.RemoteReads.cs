using System.Diagnostics;
using System.Text.Json;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services.GmRuntime;
using Microsoft.Extensions.Logging.Abstractions;

namespace BookOfEternityClient.Tests;

internal static partial class MainOperationScenarioDriver
{
    private static async Task MeasureOriginalParticipatingReadsAsync(string root, string folder)
    {
        const string relativePath = "game_state/control/f2-child.txt";
        const string expected = "two 🌌 inputs";
        const int repeats = 24;
        var timing = new OperationTimingAccumulator();
        var files = new FileSystemManager(root, NullLogger<FileSystemManager>.Instance,
            PhysicalLoadTransactionOperations.Instance,
            new FileSystemManagerHooks { PassiveOperationTimings = timing });
        var mainPath = Path.Combine(root, ".boe_runtime/gm-runs/main.json");
        var generationPath = Path.Combine(root, ".boe_runtime/session-generation/current.json");
        var mainBytes = await File.ReadAllBytesAsync(mainPath);
        var generationBytes = await File.ReadAllBytesAsync(generationPath);
        var record = GmSessionRunRecordCodec.Decode(mainBytes);
        OperationTimingAccumulator.Snapshot? profile = null;
        var directoryPhases = new List<(AdmissionDirectoryStatistics Counts, long RemoteChecks, long PhysicalProbes)>();
        await SessionOperationContext.RunBoundAsync(files, record.Identity.GenerationId, async () =>
        {
            await files.WriteFileAtomicAsync(relativePath, expected);
            await using var lease = await files.AcquireCanonicalWriteLeaseAsync();
            using var window = timing.StartWindow();
            try
            {
                // Preserve the same 24 real reads, in three equal phases. No extra
                // original owner, fixture preparation, read or generation authority.
                for (var phase = 0; phase < 3; phase++)
                {
                    files.AdmissionDirectoryReuseEnabled = phase != 0;
                    var beforeDirectories = files.CaptureAdmissionDirectoryStatistics();
                    var beforeChecks = window.CaptureNamedCounts("MainAdmission.Validate.RemoteCheck").Completed;
                    var beforeProbes = window.CaptureNamedCounts("TrustedScope.Probe.GetAttributes").Completed;
                    for (var i = 0; i < repeats / 3; i++)
                        if (await files.ReadFileAsync(lease, relativePath) != expected)
                            throw new InvalidOperationException("Ordinary original sentinel read changed.");
                    directoryPhases.Add((files.CaptureAdmissionDirectoryStatistics() - beforeDirectories,
                        window.CaptureNamedCounts("MainAdmission.Validate.RemoteCheck").Completed - beforeChecks,
                        window.CaptureNamedCounts("TrustedScope.Probe.GetAttributes").Completed - beforeProbes));
                }
            }
            finally { files.AdmissionDirectoryReuseEnabled = true; }
            window.Dispose();
            profile = window.Capture();
            if (!profile.Complete ||
                profile.Rows.Single(r => r.Name == "MainAdmission.Validate.RemoteCheck").Completed < repeats ||
                profile.Rows.Single(r => r.Name == "MainAdmission.Validate.GenerationRead").Completed < repeats)
                throw new InvalidOperationException("Actual remote and generation read boundaries not measured.");
            if (!mainBytes.SequenceEqual(await File.ReadAllBytesAsync(mainPath)) ||
                !generationBytes.SequenceEqual(await File.ReadAllBytesAsync(generationPath)))
                throw new InvalidOperationException("Original Main or generation bytes changed during read control.");
            var remoteCount = profile.Rows.Single(r => r.Name == "MainAdmission.Validate.RemoteCheck").Completed;
            var decodeCount = profile.Rows.Single(r => r.Name == "MainRecord.StrictDecode").Completed;
            if (decodeCount != remoteCount)
                throw new InvalidOperationException($"Duplicate strict Main record decoding: {decodeCount} decodes for {remoteCount} actual remote admissions.");
            var uncached = directoryPhases[0];
            var cached = directoryPhases[1];
            var separate = directoryPhases[2];
            if (uncached.RemoteChecks == 0 || uncached.RemoteChecks != cached.RemoteChecks ||
                cached.RemoteChecks != separate.RemoteChecks ||
                uncached.Counts.Invocations != uncached.RemoteChecks ||
                cached.Counts.Invocations != cached.RemoteChecks ||
                separate.Counts.Invocations != separate.RemoteChecks ||
                uncached.Counts.Requests != cached.Counts.Requests ||
                uncached.Counts.Hits != 0 || cached.Counts.Hits <= 0 ||
                uncached.Counts.SourceQueries - cached.Counts.SourceQueries != cached.Counts.Hits ||
                cached.PhysicalProbes >= uncached.PhysicalProbes ||
                cached.Counts != separate.Counts || cached.PhysicalProbes != separate.PhysicalProbes)
                throw new InvalidOperationException($"Original remote directory DATA not reused within separate admissions: disabled={uncached}, enabled={cached}, next={separate}.");
        });
        if (profile == null) throw new InvalidOperationException("No retained read measurement.");
        // A separate pure computation calibration, not the measured duration
        // of actual remote calls. No game reads or authority granted here.
        var decode = Stopwatch.StartNew();
        for (var i = 0; i < repeats; i++)
            if (GmSessionRunRecordCodec.Decode(mainBytes) != record)
                throw new InvalidOperationException("Pure decode calibration changed record.");
        decode.Stop();
        await File.WriteAllTextAsync(Path.Combine(folder, "remote-read-profile.json"),
            JsonSerializer.Serialize(new { Repeats = repeats, MainBytes = mainBytes.Length,
                GenerationBytes = generationBytes.Length, DecodeCalibrationMilliseconds = decode.Elapsed.TotalMilliseconds,
                ActualReadWindow = profile, DirectoryPhases = directoryPhases.Select(phase => new
                { phase.Counts, phase.RemoteChecks, phase.PhysicalProbes }).ToArray() }));
    }
}
