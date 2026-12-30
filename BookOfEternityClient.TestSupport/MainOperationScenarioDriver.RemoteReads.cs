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
        await SessionOperationContext.RunBoundAsync(files, record.Identity.GenerationId, async () =>
        {
            await files.WriteFileAtomicAsync(relativePath, expected);
            await using var lease = await files.AcquireCanonicalWriteLeaseAsync();
            using var window = timing.StartWindow();
            for (var i = 0; i < repeats; i++)
                if (await files.ReadFileAsync(lease, relativePath) != expected)
                    throw new InvalidOperationException("Ordinary original sentinel read changed.");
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
                ActualReadWindow = profile }));
    }
}
