using System.Security.Cryptography;
using BookOfEternityClient.Core;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed partial class PortableDirectoryDeletionTests
{
    [Fact]
    public async Task OpaqueRollbackCleanupDoesNotLoadBeforeImageIntoMemory()
    {
        const string logical = "lore/scale.bin";
        const string rollback = logical + ".rollback.owned";
        const string neighbor = logical + ".rollback.unrelated";
        const long length = 64L * 1024 * 1024 + 1;
        var files = Manager();
        var generation = SeedGeneration(files);
        Seed(files, logical, [12]);
        Seed(files, neighbor, [42]);
        await using (var stream = File.Create(files.ResolvePath(rollback)))
        {
            stream.Position = length - 1;
            stream.WriteByte(151);
        }
        await using (var lease = await files.AcquireCanonicalWriteLeaseAsync())
        {
            Assert.False(await files.TryDeleteOrdinaryOpaqueRollbackImageAsync(lease, "lore/unrelated.bin", neighbor));
            var start = GC.GetTotalAllocatedBytes(precise: true);
            Assert.True(await files.TryDeleteOrdinaryOpaqueRollbackImageAsync(lease, logical, rollback));
            var allocated = GC.GetTotalAllocatedBytes(precise: true) - start;
            Assert.True(allocated < length, $"Allocated {allocated:N0} bytes for a {length:N0}-byte rollback sibling.");
        }
        Assert.False(File.Exists(files.ResolvePath(rollback)));
        Assert.Equal(new byte[] { 12 }, File.ReadAllBytes(files.ResolvePath(logical)));
        Assert.Equal(new byte[] { 42 }, File.ReadAllBytes(files.ResolvePath(neighbor)));
        Assert.Equal(generation, File.ReadAllBytes(files.SessionGenerationPath));
        Assert.False(File.Exists(Journal(files)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PendingSnapshotOpaqueImageKeepsBoundedPublicationAndRollback(bool interrupt)
    {
        const string directory = "game_state/control/pending_turn_snapshot";
        const string binary = directory + "/lore/scale.bin";
        const string control = directory + "/manifest-small.json";
        const string neighbor = "game_state/control/pending_turn_snapshot_other/keep.bin";
        const long length = 64L * 1024 * 1024 + 1;
        var reached = false;
        var intents = 0;
        var files = Manager(new FileSystemManagerHooks
        {
            LocalPublicationObserver = (phase, index) =>
            {
                if (phase == TrustedLocalPublicationPhase.IntentPublished) intents++;
                if (phase == TrustedLocalPublicationPhase.MemberPublished && index == 0)
                {
                    reached = true;
                    if (interrupt) throw new CutFailure();
                }
            }
        });
        var generation = SeedGeneration(files);
        var binaryPath = files.ResolvePath(binary);
        Directory.CreateDirectory(Path.GetDirectoryName(binaryPath)!);
        await using (var stream = File.Create(binaryPath))
        {
            stream.Position = length - 1;
            stream.WriteByte(151);
        }
        byte[] expected;
        await using (var stream = File.OpenRead(binaryPath)) expected = await SHA256.HashDataAsync(stream);
        Seed(files, control, [123, 125]);
        Seed(files, neighbor, [42]);

        await using (var lease = await files.AcquireCanonicalWriteLeaseAsync())
        {
            var start = GC.GetTotalAllocatedBytes(precise: true);
            if (interrupt)
                Assert.Throws<CutFailure>(() => files.DeleteDirectoryTree(lease, directory));
            else
                files.DeleteDirectoryTree(lease, directory);
            var allocated = GC.GetTotalAllocatedBytes(precise: true) - start;
            Assert.True(allocated < length, $"Allocated {allocated:N0} bytes for a {length:N0}-byte pending snapshot member.");
        }
        Assert.True(reached);
        Assert.Equal(1, intents);
        Assert.Equal(interrupt, Directory.Exists(files.ResolvePath(directory)));
        Assert.Equal(interrupt, File.Exists(binaryPath));
        Assert.Equal(interrupt, File.Exists(files.ResolvePath(control)));
        if (interrupt)
        {
            await using var retained = File.OpenRead(binaryPath);
            Assert.Equal(length, retained.Length);
            Assert.Equal(expected, await SHA256.HashDataAsync(retained));
            Assert.Equal(new byte[] { 123, 125 }, File.ReadAllBytes(files.ResolvePath(control)));
        }
        Assert.Equal(new byte[] { 42 }, File.ReadAllBytes(files.ResolvePath(neighbor)));
        Assert.Equal(generation, File.ReadAllBytes(files.SessionGenerationPath));
        Assert.False(File.Exists(Journal(files)));
    }
}
