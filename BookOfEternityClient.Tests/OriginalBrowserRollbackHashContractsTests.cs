using System.Reflection;
using System.Security.Cryptography;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class OriginalBrowserRollbackHashContractsTests
{
    [Fact]
    public async Task StrictRollbackHash_ActualReaderAndChunkCorePreserveRefusals()
    {
        var root = Path.Combine(Path.GetTempPath(), "boe-rollback-hash-contract-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "game_session"));
        try
        {
            var files = new FileSystemManager(root, NullLogger<FileSystemManager>.Instance);
            typeof(FileSystemManager).GetField("_browserAdmissionDiagnostic", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(files, null);
            Assert.Null(typeof(FileSystemManager).GetField("_hooks", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(files));
            var read = typeof(FileSystemManager).GetMethod("HashOriginalBrowserRollback", BindingFlags.NonPublic | BindingFlags.Instance)!
                .CreateDelegate<Func<string, TrustedLocalFileScope?, bool, byte[], string?>>(files);
            var bytes = typeof(FileSystemManager).GetMethod("ReadOriginalBrowserBytes", BindingFlags.NonPublic | BindingFlags.Instance,
                null, [typeof(string), typeof(TrustedLocalFileScope), typeof(bool?), typeof(bool), typeof(string)], null)!
                .CreateDelegate<Func<string, TrustedLocalFileScope?, bool?, bool, string?, byte[]?>>(files);
            var append = typeof(FileSystemManager).GetMethod("AppendOriginalBrowserInitialBytes", BindingFlags.NonPublic | BindingFlags.Static)!
                .CreateDelegate<Action<Stream, long, byte[], HashAlgorithm>>();
            await using var lease = await files.AcquireCanonicalWriteLeaseAsync();
            Assert.True(lease.IsActive);
            var scope = new TrustedLocalFileScope([files.BasePath]); var scratch = new byte[65536];
            const string relative = "controls/member.rollback.test";
            var path = files.ResolvePath(relative); Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            foreach (var (content, expected) in new (byte[], string)[]
            {
                ([], "E3B0C44298FC1C149AFBF4C8996FB92427AE41E4649B934CA495991B7852B855"),
                ([0, 1, 127, 128, 255, 16, 32], "1804B084980780FD19D518D8BFF867E69CFACC4F14F98D4CD757ADE9ABBFAEB8"),
                ([239, 187, 191, 97, 98], "E54DD095F92262CBAF1EF453DE08896FEE09647D82BE9433CC344752E643E43D"),
                ([240, 40, 140, 188, 192, 175, 0], "B0092EB2C379028748E10D9111849ACEEFE413135CAFADFCB497DE08A96BE290")
            })
            {
                File.WriteAllBytes(path, content);
                Assert.Equal(expected, read(relative, scope, true, scratch));
                Assert.Equal(expected, read(relative, null, false, scratch)); // Unsupplied per-read scope branch; no unheld admission claim.
                Assert.Equal(content, File.ReadAllBytes(path));
            }
            foreach (var length in new[] { 65535, 65536, 65537 })
            {
                var content = Enumerable.Range(0, length).Select(x => (byte)(x * 131 + 17)).ToArray();
                File.WriteAllBytes(path, content);
                Assert.Equal(PendingTurnSnapshotAuthority.ComputeSha256(content), read(relative, scope, true, scratch));
                Assert.Equal(content, File.ReadAllBytes(path));
            }
            Assert.Null(read("controls/missing.rollback.test", scope, true, scratch));
            using (var sparse = File.Open(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
                sparse.SetLength((long)Array.MaxLength + 1);
            Assert.Equal(Assert.Throws<IOException>(() => bytes(relative, scope, true, false, null)).Message,
                Assert.Throws<IOException>(() => read(relative, scope, true, scratch)).Message);
            Assert.Throws<InvalidDataException>(() => read("../outside", scope, true, scratch));
            File.Delete(path); Directory.CreateDirectory(path);
            Assert.Throws<InvalidDataException>(() => read(relative, scope, true, scratch));
            Directory.Delete(path);
            var target = Path.Combine(root, "target"); File.WriteAllBytes(target, [1, 2, 3]);
            File.CreateSymbolicLink(path, target);
            Assert.Throws<InvalidDataException>(() => read(relative, scope, true, scratch)); File.Delete(path);
            var block = files.ResolvePath("controls/block"); File.WriteAllBytes(block, [1]);
            Assert.Throws<InvalidDataException>(() => read("controls/block/member.rollback.test", scope, true, scratch));
            File.Delete(block); Directory.CreateSymbolicLink(block, Path.GetDirectoryName(target)!);
            Assert.Throws<InvalidDataException>(() => read("controls/block/target", scope, true, scratch));
            Directory.Delete(block);

            // These exercise the ACTUAL production chunk primitive at a captured
            // initial length, not the frozen source-sequence filter reference.
            foreach (var changedLength in new[] { 2, 4 })
            {
                using var stream = new MemoryStream(new byte[changedLength]);
                using var hash = new FinalizationWitnessHash();
                var failure = Record.Exception(() => append(stream, 3, scratch, hash));
                if (changedLength == 2) Assert.IsType<EndOfStreamException>(failure);
                else Assert.IsType<InvalidDataException>(failure);
                Assert.Equal(0, hash.Finalizations);
            }
            var original = new IOException("original chunk read failure");
            using var broken = new FailingReadStream(original);
            using var brokenHash = new FinalizationWitnessHash();
            Assert.Same(original, Assert.Throws<IOException>(() => append(broken, 3, scratch, brokenHash)));
            Assert.Equal(0, brokenHash.Finalizations);
            Assert.True(lease.IsActive);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Theory]
    [InlineData("rollback", false)]
    [InlineData("snapshot", false)]
    [InlineData("bytes", false)]
    [InlineData("rollback", true)]
    [InlineData("snapshot", true)]
    [InlineData("bytes", true)]
    public async Task OriginalBrowserProofWaitsForExactOccupiedSource(string readerKind, bool replace)
    {
        Assert.True(OperatingSystem.IsLinux());
        var root = Directory.CreateTempSubdirectory("boe-browser-occupied-proof-");
        try
        {
            Directory.CreateDirectory(Path.Combine(root.FullName, "game_session"));
            var files = new FileSystemManager(root.FullName, NullLogger<FileSystemManager>.Instance);
            var type = typeof(FileSystemManager);
            var hash = type.GetMethod("HashOriginalBrowserRollback", BindingFlags.NonPublic | BindingFlags.Instance)!
                .CreateDelegate<Func<string, TrustedLocalFileScope?, bool, byte[], string?>>(files);
            var bytes = type.GetMethod("ReadOriginalBrowserBytes", BindingFlags.NonPublic | BindingFlags.Instance,
                null, [typeof(string), typeof(TrustedLocalFileScope), typeof(bool?), typeof(bool), typeof(string)], null)!
                .CreateDelegate<Func<string, TrustedLocalFileScope?, bool?, bool, string?, byte[]?>>(files);
            var snapshot = type.GetMethod("RequireOriginalSnapshotHash", BindingFlags.NonPublic | BindingFlags.Instance)!
                .CreateDelegate<Action<string, string, TrustedLocalFileScope?, bool>>(files);
            await using var lease = await files.AcquireCanonicalWriteLeaseAsync();
            var scope = new TrustedLocalFileScope([files.BasePath]);
            var relative = readerKind == "snapshot" ? "game_state/control/pending_turn_snapshot/member.json" : "controls/member.rollback.test";
            var path = files.ResolvePath(relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var content = new byte[] { 7, 4, 1, 3 };
            File.WriteAllBytes(path, content);
            var identity = TrustedLocalFileScope.ProbeWithIdentity(path).Identity;
            Assert.NotNull(identity);
            var held = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            var displaced = path + ".test-original";
            Task? release = null;
            long releasedAt = 0;
            try
            {
                var conflict = Assert.ThrowsAny<IOException>(() =>
                {
                    using var competing = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                });
                Assert.True(OrdinaryContentionWait.IsSharingFailure(conflict));
                using (ExecutionContext.SuppressFlow())
                    release = Task.Run(async () =>
                    {
                        try
                        {
                            await Task.Delay(TimeSpan.FromMilliseconds(1600));
                            if (replace)
                            {
                                File.Move(path, displaced);
                                File.WriteAllBytes(path, content);
                            }
                        }
                        finally
                        {
                            held.Dispose();
                            Interlocked.Exchange(ref releasedAt, System.Diagnostics.Stopwatch.GetTimestamp());
                        }
                    });
                var expected = Convert.ToHexString(SHA256.HashData(content));
                string? actual = null;
                var failure = Record.Exception(() =>
                {
                    if (readerKind == "snapshot") { snapshot(relative, expected, scope, true); actual = expected; }
                    else if (readerKind == "bytes") actual = Convert.ToHexString(SHA256.HashData(bytes(relative, scope, true, false, null)!));
                    else actual = hash(relative, scope, true, new byte[65536]);
                });
                var finishedAt = System.Diagnostics.Stopwatch.GetTimestamp();
                await release;
                if (!replace)
                {
                    Assert.Null(failure);
                    Assert.Equal(expected, actual);
                    Assert.Equal(identity, TrustedLocalFileScope.ProbeWithIdentity(path).Identity);
                    Assert.True(releasedAt != 0 && finishedAt >= releasedAt);
                }
                else
                {
                    Assert.IsType<InvalidDataException>(failure);
                    Assert.Null(actual);
                    Assert.Equal(identity, TrustedLocalFileScope.ProbeWithIdentity(displaced).Identity);
                    Assert.NotEqual(identity, TrustedLocalFileScope.ProbeWithIdentity(path).Identity);
                }
                Assert.Equal(content, File.ReadAllBytes(path));
                Assert.True(lease.IsActive);
            }
            finally
            {
                held.Dispose();
                if (release != null) await release;
            }
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task OriginalBrowserHistoryWaitedReaderRejectsReplacementDuringVerification()
    {
        Assert.True(OperatingSystem.IsLinux());
        var root = Directory.CreateTempSubdirectory("boe-browser-proof-completion-");
        try
        {
            Directory.CreateDirectory(Path.Combine(root.FullName, "game_session"));
            var files = new FileSystemManager(root.FullName, NullLogger<FileSystemManager>.Instance);
            var inspect = typeof(FileSystemManager).GetMethod("InspectOriginalBrowserHistoryCore",
                BindingFlags.NonPublic | BindingFlags.Instance)!;
            await using var lease = await files.AcquireCanonicalWriteLeaseAsync();
            const string relative = "stories/test.jsonl";
            var path = files.ResolvePath(relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var content = new byte[] { 5, 1, 4 };
            File.WriteAllBytes(path, content);
            var identity = TrustedLocalFileScope.ProbeWithIdentity(path).Identity;
            Assert.NotNull(identity);
            var displaced = path + ".test-original";
            var held = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            Task? release = null;
            long releasedAt = 0;
            var reached = 0;
            try
            {
                Assert.True(OrdinaryContentionWait.IsSharingFailure(Assert.ThrowsAny<IOException>(() =>
                {
                    using var competing = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                })));
                using (ExecutionContext.SuppressFlow())
                    release = Task.Run(async () =>
                    {
                        try { await Task.Delay(TimeSpan.FromMilliseconds(1500)); }
                        finally
                        {
                            held.Dispose();
                            Interlocked.Exchange(ref releasedAt, System.Diagnostics.Stopwatch.GetTimestamp());
                        }
                    });
                Func<Stream, long, bool> verify = (stream, length) =>
                {
                    reached++;
                    Assert.True(releasedAt != 0);
                    Assert.Equal(content.LongLength, length);
                    var readback = new byte[content.Length];
                    stream.ReadExactly(readback);
                    Assert.Equal(content, readback);
                    File.Move(path, displaced);
                    File.WriteAllBytes(path, content);
                    return true;
                };
                object? result = null;
                var failure = Record.Exception(() => result = inspect.Invoke(files, [relative, verify, null]));
                await release;
                Assert.Equal(1, reached);
                Assert.Equal(identity, TrustedLocalFileScope.ProbeWithIdentity(displaced).Identity);
                Assert.NotEqual(identity, TrustedLocalFileScope.ProbeWithIdentity(path).Identity);
                Assert.Equal(content, File.ReadAllBytes(path));
                Assert.IsType<InvalidDataException>(Assert.IsType<TargetInvocationException>(failure).InnerException);
                Assert.Null(result);
                Assert.True(lease.IsActive);
            }
            finally
            {
                held.Dispose();
                if (release != null) await release;
            }
        }
        finally { root.Delete(true); }
    }

    private sealed class FinalizationWitnessHash : HashAlgorithm
    {
        internal int Finalizations { get; private set; }
        internal FinalizationWitnessHash() { HashSizeValue = 256; }
        public override void Initialize() { }
        protected override void HashCore(byte[] array, int offset, int count) { }
        protected override byte[] HashFinal() { Finalizations++; return new byte[32]; }
    }
    private sealed class FailingReadStream(IOException original) : MemoryStream(new byte[3])
    {
        public override int Read(Span<byte> buffer) => throw original;
        public override int Read(byte[] buffer, int offset, int count) => throw original;
    }
}
