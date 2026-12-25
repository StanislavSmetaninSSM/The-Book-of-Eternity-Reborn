using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using Xunit.Abstractions;

namespace BookOfEternityClient.Tests;

[Collection(GameEngineTurnLifecycleCollection.CollectionName)]
public sealed class OrdinaryStoryAppendTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AppendTurn_PreservesExactPrefixAndBoundedMemoryOrRestoresOnCut(bool cut)
    {
        const string realm = "Mortal World";
        const string relativePath = "stories/mortal_life_1.jsonl";
        var root = Path.Combine(Path.GetTempPath(), "boe-story-append-" + Guid.NewGuid().ToString("N"));
        using var owned = new CleanupOwnedFixture(root, output.WriteLine);
        var armCut = false;
        var reachedCut = false;
        var files = new FileSystemManager(root, NullLogger<FileSystemManager>.Instance,
            PhysicalLoadTransactionOperations.Instance, new FileSystemManagerHooks
            {
                LocalPublicationObserver = (phase, _) =>
                {
                    if (armCut && phase == TrustedLocalPublicationPhase.MemberPublished)
                    {
                        armCut = false;
                        reachedCut = true;
                        throw new InvalidDataException("Test cut before append commit.");
                    }
                }
            });
        var story = new StoryService(files, NullLogger<StoryService>.Instance);
        await story.AppendTurnAsync(1, realm, 1, "Шаг", "Лес");
        var path = files.ResolvePath(relativePath);
        string? generation;
        await using (var lease = await files.AcquireCanonicalWriteLeaseAsync())
            generation = files.ReadExistingSessionGeneration(lease);
        Assert.NotNull(generation);
        var row = Encoding.UTF8.GetBytes("{\"turn\":1,\"narrative\":\"Лес " + new string('x', 4096) + "\"}\r\n");
        using (var stream = File.Open(path, FileMode.Append))
            for (var i = 0; i < (cut ? 2 : 4096); ++i)
                stream.Write(row);

        string before;
        long length;
        using (var stream = File.OpenRead(path))
        {
            length = stream.Length;
            before = Convert.ToHexString(SHA256.HashData(stream));
            stream.Position = 0;
            var bom = new byte[3];
            stream.ReadExactly(bom);
            Assert.Equal(Encoding.UTF8.GetPreamble(), bom);
        }

        armCut = cut;
        var start = GC.GetTotalAllocatedBytes(precise: true);
        await story.AppendTurnAsync(2, realm, 1, "Возвращаюсь", "Город 🌆");
        var allocated = GC.GetTotalAllocatedBytes(precise: true) - start;
        output.WriteLine($"prefix={length}, allocated={allocated}, reachedCut={reachedCut}");

        using (var stream = File.OpenRead(path))
        using (var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
        {
            var buffer = new byte[64 * 1024];
            for (var left = length; left != 0;)
            {
                var count = (int)Math.Min(buffer.Length, left);
                stream.ReadExactly(buffer.AsSpan(0, count));
                digest.AppendData(buffer, 0, count);
                left -= count;
            }
            Assert.Equal(before, Convert.ToHexString(digest.GetHashAndReset()));
            if (cut)
            {
                Assert.True(reachedCut);
                Assert.Equal(-1, stream.ReadByte());
            }
            else
            {
                using var reader = new StreamReader(stream, new UTF8Encoding(false, true), false);
                var tail = await reader.ReadToEndAsync();
                Assert.EndsWith("\n", tail);
                Assert.Equal(1, tail.Count(c => c == '\n'));
                using var doc = JsonDocument.Parse(tail);
                Assert.Equal(2, doc.RootElement.GetProperty("turn").GetInt32());
                Assert.Equal("Город 🌆", doc.RootElement.GetProperty("narrative").GetString());
                Assert.True(allocated < length, $"The append allocated {allocated} bytes for a {length}-byte prefix.");
            }
        }
        await using var reopened = await files.AcquireCanonicalWriteLeaseAsync();
        Assert.Equal(generation, files.ReadExistingSessionGeneration(reopened));
        Assert.DoesNotContain(Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories),
            p => Path.GetFileName(p).StartsWith(".boe-local-", StringComparison.Ordinal) ||
                 p.Contains(Path.DirectorySeparatorChar + "story-staging" + Path.DirectorySeparatorChar, StringComparison.Ordinal));
    }
}
