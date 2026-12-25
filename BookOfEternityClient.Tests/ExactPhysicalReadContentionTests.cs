using System.Diagnostics;
using BookOfEternityClient.Core;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class ExactPhysicalReadContentionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProtectedReadRetainsOriginalAcrossIndependentHold(bool replace)
    {
        if (!OperatingSystem.IsLinux()) return;
        var root = Directory.CreateTempSubdirectory("boe-protected-read-wait-");
        try
        {
            var file = Path.Combine(root.FullName, "original.bin");
            byte[] source = [0x55, 0x42, 0x45];
            await File.WriteAllBytesAsync(file, source);
            var opened = 0;
            var fs = new FileSystemManager(root.FullName, NullLogger<FileSystemManager>.Instance,
                PhysicalLoadTransactionOperations.Instance, new FileSystemManagerHooks
                {
                    AfterExactPhysicalReadInitialValidationAsync = path =>
                    {
                        Assert.Equal(file, path);
                        Interlocked.Increment(ref opened);
                        return Task.CompletedTask;
                    }
                });
            var start = new ProcessStartInfo("python3")
            {
                UseShellExecute = false, RedirectStandardInput = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            foreach (var arg in new[] { "-c",
                "import fcntl,sys; f=open(sys.argv[1],'rb'); fcntl.flock(f,fcntl.LOCK_EX); print('held',flush=True); sys.stdin.readline()", file })
                start.ArgumentList.Add(arg);
            using var holder = Process.Start(start)!;
            var holderErrors = holder.StandardError.ReadToEndAsync();
            Task<byte[]>? pending = null;
            try
            {
                Assert.Equal("held", await holder.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5)));
                var conflict = Assert.ThrowsAny<IOException>(() =>
                {
                    using var other = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read);
                });
                Assert.True(OrdinaryContentionWait.IsSharingFailure(conflict));
                pending = Task.Run(async () =>
                {
                    var read = fs.OpenExactPhysicalReadFile(file, "Original protected read fixture")
                        ?? throw new InvalidDataException("The original read was absent.");
                    await using (read)
                    {
                        try
                        {
                            using var buffer = new MemoryStream();
                            await read.Stream.CopyToAsync(buffer);
                            read.Complete();
                            return buffer.ToArray();
                        }
                        catch { read.Abandon(); throw; }
                    }
                });
                await Task.Delay(TimeSpan.FromSeconds(3.2));
                if (pending.IsCompleted)
                {
                    var error = await Record.ExceptionAsync(async () => { await pending; });
                    Assert.Fail($"The verified independent hold is still active but the protected read completed: {error}");
                }
                Assert.Equal(0, Volatile.Read(ref opened));
                if (replace)
                {
                    var replacement = file + ".replacement";
                    await File.WriteAllBytesAsync(replacement, source);
                    File.Move(replacement, file, overwrite: true);
                    await Assert.ThrowsAsync<InvalidDataException>(() => pending.WaitAsync(TimeSpan.FromSeconds(8)));
                    Assert.Equal(0, Volatile.Read(ref opened));
                    Assert.False(holder.HasExited);
                }
                else
                {
                    await holder.StandardInput.WriteLineAsync("release");
                    await holder.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                    Assert.True(holder.ExitCode == 0, await holderErrors);
                    Assert.Equal(source, await pending.WaitAsync(TimeSpan.FromSeconds(8)));
                    Assert.Equal(1, Volatile.Read(ref opened));
                }
                Assert.Equal(source, await File.ReadAllBytesAsync(file));
            }
            finally
            {
                if (!holder.HasExited)
                {
                    holder.StandardInput.Close();
                    await holder.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                }
                if (pending != null)
                    await Record.ExceptionAsync(async () => { await pending.WaitAsync(TimeSpan.FromSeconds(8)); });
            }
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task ProtectedReadDoesNotReplayARealSharingShapedPostOpenFailure()
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsWindows()) return;
        var root = Directory.CreateTempSubdirectory("boe-protected-read-post-open-");
        try
        {
            var file = Path.Combine(root.FullName, "original.bin");
            var other = Path.Combine(root.FullName, "other.bin");
            await File.WriteAllBytesAsync(file, [1, 2]);
            await File.WriteAllBytesAsync(other, [3, 4]);
            using var hold = File.Open(other, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            var callbackCount = 0;
            var fs = new FileSystemManager(root.FullName, NullLogger<FileSystemManager>.Instance,
                PhysicalLoadTransactionOperations.Instance, new FileSystemManagerHooks
                {
                    AfterExactPhysicalReadInitialValidationAsync = _ =>
                    {
                        Interlocked.Increment(ref callbackCount);
                        using var unrelated = File.Open(other, FileMode.Open, FileAccess.Read, FileShare.Read);
                        return Task.CompletedTask;
                    }
                });
            var error = Assert.ThrowsAny<IOException>(() => fs.OpenExactPhysicalReadFile(file, "Post-open original"));
            Assert.True(OrdinaryContentionWait.IsSharingFailure(error));
            Assert.Equal(1, callbackCount);
            Assert.Equal(new byte[] { 1, 2 }, await File.ReadAllBytesAsync(file));
        }
        finally { root.Delete(true); }
    }
}
