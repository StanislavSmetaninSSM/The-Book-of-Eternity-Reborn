using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BookOfEternityClient.Configuration;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed partial class GameEngineTurnLifecycleTests
{
    private const string RuntimeRollbackWorldPath = "game_state/world/rollback_runtime_owner_probe.json";
    private const string RuntimeRollbackBridgePath = "game_state/control/gm_bridge_status.json";
    private static readonly string[] RuntimeRollbackStatusPaths =
        [FileSystemManager.DaemonStatusRelativePath, RuntimeRollbackBridgePath];

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RuntimeOwnerStatusesAreNeverCapturedDeletedOrDemandedFromGm(bool presentAtCapture)
    {
        using var owned = new CleanupOwnedFixture(_rootPath, line => _directGachaOutput?.WriteLine(line));
        var before = Encoding.UTF8.GetBytes("""{"probe":"original"}""");
        var current = Encoding.UTF8.GetBytes("""{"probe":"fresh runtime owner only"}""");
        await _fs.WriteFileAtomicBytesAsync(RuntimeRollbackWorldPath, before);
        foreach (var path in RuntimeRollbackStatusPaths)
            if (presentAtCapture) await _fs.WriteFileAtomicBytesAsync(path, before);
        var engine = CreateGameEngine();
        var generation = await GetOrCreateSessionGenerationAsync();
        var snapshot = await engine.CaptureOriginalRollbackAsync("runtime-owner-fresh-capture");
        foreach (var path in RuntimeRollbackStatusPaths)
        {
            Assert.DoesNotContain(path, snapshot.BaselineFiles);
            Assert.DoesNotContain(path, snapshot.BackupFiles.Keys);
            Assert.DoesNotContain(path, snapshot.BackupHashes.Keys);
            Assert.Null(await _fs.ReadFileBytesAsync(path + ".rollback.runtime-owner-fresh-capture"));
            await _fs.WriteFileAtomicBytesAsync(path, current);
        }
        await _fs.WriteFileAtomicBytesAsync(RuntimeRollbackWorldPath, current);
        var obligations = await engine.CaptureChangedRollbackTrackedPathsForRepairSessionAsync(snapshot, generation);
        Assert.Contains(obligations, row => row.Path == RuntimeRollbackWorldPath && row.RejectedExists);
        Assert.DoesNotContain(obligations, row => RuntimeRollbackStatusPaths.Contains(row.Path, StringComparer.OrdinalIgnoreCase));
        await engine.RestoreOriginalForRepairAsync(snapshot, generation);
        Assert.Equal(before, await _fs.ReadFileBytesAsync(RuntimeRollbackWorldPath));
        foreach (var path in RuntimeRollbackStatusPaths)
            Assert.Equal(current, await _fs.ReadFileBytesAsync(path));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task LegacySignedRuntimeStatusBackupsAreAuthenticatedButNeverApplied(bool currentPresent, bool corrupt)
    {
        using var owned = new CleanupOwnedFixture(_rootPath, line => _directGachaOutput?.WriteLine(line));
        var old = Encoding.UTF8.GetBytes("""{"probe":"prior guarded owner"}""");
        var current = Encoding.UTF8.GetBytes("""{"probe":"current guarded owner"}""");
        const string id = "runtime-owner-legacy";
        await _fs.WriteFileAtomicBytesAsync(RuntimeRollbackWorldPath, old);
        foreach (var path in RuntimeRollbackStatusPaths)
            await _fs.WriteFileAtomicBytesAsync(path, old);
        var engine = CreateGameEngine();
        var generation = await GetOrCreateSessionGenerationAsync();
        var snapshot = await engine.CaptureOriginalRollbackAsync(id);
        // Construct the former producer's exact historical member coordinates,
        // then use the genuine engine signer and destructive-authority reader.
        foreach (var path in RuntimeRollbackStatusPaths)
        {
            var member = path + ".rollback." + id;
            await _fs.WriteFileAtomicBytesAsync(member, old);
            snapshot.BaselineFiles.Add(path);
            snapshot.BackupFiles[path] = member;
            snapshot.BackupHashes[path] = Convert.ToHexString(SHA256.HashData(old));
        }
        var request = CreateSnapshotByteContractRequest(id);
        await engine.CaptureOriginalValidationSnapshotAsync(request, snapshot, id);
        await _fs.WriteFileAtomicAsync(LiveTurnPreparationService.TurnRequestPath,
            JsonSerializer.Serialize(request, SharedJsonOptions.PrettyCamelCaseUnsafeRelaxed));
        var manifest = await InvokePrivateTaskResultAsync(engine, "LoadPendingTurnSnapshotManifestAsync");
        var validated = Assert.IsType<GameEngine.RollbackSnapshot>(await InvokePrivateTaskResultAsync(
            engine, "GetValidatedRollbackSnapshotAsync", manifest));
        foreach (var path in RuntimeRollbackStatusPaths)
        {
            Assert.Contains(path, validated.BaselineFiles);
            Assert.Equal(old, await _fs.ReadFileBytesAsync(validated.BackupFiles[path]));
            if (currentPresent) await _fs.WriteFileAtomicBytesAsync(path, current);
            else _fs.DeleteFile(path);
        }
        await _fs.WriteFileAtomicBytesAsync(RuntimeRollbackWorldPath, current);
        var obligations = await engine.CaptureChangedRollbackTrackedPathsForRepairSessionAsync(validated, generation);
        Assert.Contains(obligations, row => row.Path == RuntimeRollbackWorldPath);
        Assert.DoesNotContain(obligations, row => RuntimeRollbackStatusPaths.Contains(row.Path, StringComparer.OrdinalIgnoreCase));
        if (corrupt)
        {
            await _fs.WriteFileAtomicBytesAsync(validated.BackupFiles[RuntimeRollbackStatusPaths[0]], current);
            await Assert.ThrowsAsync<InvalidDataException>(() => engine.RestoreOriginalForRepairAsync(validated, generation));
            Assert.Equal(current, await _fs.ReadFileBytesAsync(RuntimeRollbackWorldPath));
            Assert.Equal(current, await _fs.ReadFileBytesAsync(validated.BackupFiles[RuntimeRollbackStatusPaths[0]]));
        }
        else
        {
            await engine.RestoreOriginalForRepairAsync(validated, generation);
            Assert.Equal(old, await _fs.ReadFileBytesAsync(RuntimeRollbackWorldPath));
            foreach (var path in RuntimeRollbackStatusPaths)
                Assert.Equal(old, await _fs.ReadFileBytesAsync(validated.BackupFiles[path]));
            InvokePrivate(engine, "CleanupBackup", validated);
            foreach (var path in RuntimeRollbackStatusPaths)
                Assert.Null(await _fs.ReadFileBytesAsync(validated.BackupFiles[path]));
        }
        foreach (var path in RuntimeRollbackStatusPaths)
            Assert.Equal(currentPresent ? current : null, await _fs.ReadFileBytesAsync(path));
    }
}
