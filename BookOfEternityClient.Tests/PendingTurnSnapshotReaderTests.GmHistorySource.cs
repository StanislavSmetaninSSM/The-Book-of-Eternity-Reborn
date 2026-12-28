using System.Security.Cryptography;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed partial class PendingTurnSnapshotReaderTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GmHistorySourceCoordinateUsesSignedPresenceAndHashWithoutSelectingHistory(bool present)
    {
        await _fs.WriteFileAtomicAsync(RequiredPath, "{\"schemaVersion\":1,\"occurrences\":[]}");
        await _fs.WriteFileAtomicAsync("game_state/meta/soul_state.json", "{\"currentRealm\":\"Mortal World\"}");
        var path = MortalLivingWorldSource.HistoryPath;
        if (present)
            await _fs.WriteFileAtomicAsync(path, """
                {"schemaVersion":2,"entries":[{"turn":42,"sessionId":"s","requestId":"r","note":"Лес"}]}
                """);
        await PrepareAsync();
        var before = SnapshotTree();
        await using (var lease = await _fs.AcquireCanonicalWriteLeaseAsync())
        {
            var result = PendingTurnSnapshotReader.ReadCurrent(_fs, lease, [RequiredPath]);
            Assert.True(result.Success, Describe(result.Issues));
            var snapshot = result.Snapshot!;
            Assert.DoesNotContain(path, snapshot.CoveredLogicalPaths);
            // This is metadata from the authenticated manifest, not a new
            // admission to the canonical source's actual bytes.
            var descriptor = Assert.IsType<MortalHistorySnapshotCoordinate>(snapshot.MortalHistorySource);
            Assert.Equal(present, descriptor.Present);
            if (present)
            {
                var raw = await _fs.ReadFileBytesAsync(lease, LiveTurnPreparationService.PendingTurnSnapshotDirectory + "/" + path);
                Assert.Equal(Convert.ToHexString(SHA256.HashData(raw!)).ToLowerInvariant(), descriptor.SourceSHA256);
            }
            else Assert.Null(descriptor.SourceSHA256);
            var helper = new GmHelperCanonicalScope(_fs, lease, canWrite: false).ReadMortalHistorySource();
            Assert.Equal(snapshot.SessionId, helper.SessionId);
            Assert.Equal(snapshot.RequestId, helper.RequestId);
            Assert.Equal(snapshot.TurnNumber, helper.TurnNumber);
            Assert.Equal(descriptor, helper.MortalHistorySource);
            Assert.DoesNotContain(path, helper.CoveredLogicalPaths);
        }
        // Reading a raw lock file while owning its lease would self-deadlock.
        // Only inspect the complete filesystem after the admitted scope ends.
        AssertTreeEqual(before, SnapshotTree());
    }
}
