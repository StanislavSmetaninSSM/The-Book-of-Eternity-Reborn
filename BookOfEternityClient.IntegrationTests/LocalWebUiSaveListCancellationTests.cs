using System.Diagnostics;
using System.Text.Json.Nodes;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services;
using BookOfEternityClient.WebUi;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class LocalWebUiSaveListCancellationTests
{
    [Fact]
    public async Task AbortedMainMenuListingReleasesOriginalRequestWhileArchiveRemainsHeld()
    {
        if (!OperatingSystem.IsLinux()) return;
        var root = Directory.CreateTempSubdirectory("boe-menu-list-cancel-");
        try
        {
            var files = new FileSystemManager(root.FullName, NullLogger<FileSystemManager>.Instance);
            var state = PortableSaveFixture.Seed(files);
            var save = new SaveLoadService(files, state, NullLogger<SaveLoadService>.Instance);
            Assert.True(await save.SaveGameAsync("cancel-list", "original browser archive"));
            var archive = Assert.Single(Directory.GetFiles(files.ResolvePath("saves/manual_saves"), "*.zip"));
            var bytes = await File.ReadAllBytesAsync(archive);
            var id = "manual:" + Path.GetFileName(archive);
            var assets = Path.Combine(TestRepoPaths.RepoRoot, "BookOfEternityClient.WebFrontend", "public");
            await using var app = LocalWebUiHost.Build([], new(root.FullName, "http://127.0.0.1:0", assets));
            await app.StartAsync();
            using var firstClient = new HttpClient { BaseAddress = new Uri(app.Urls.Single()), Timeout = TimeSpan.FromSeconds(60) };
            using var otherClient = new HttpClient { BaseAddress = firstClient.BaseAddress, Timeout = TimeSpan.FromSeconds(60) };
            var menu = JsonNode.Parse(await firstClient.GetStringAsync("/api/main-menu"))!.AsObject();
            Assert.Contains(menu["saves"]!.AsArray(), entry => entry?["saveId"]?.GetValue<string>() == id);
            var start = new ProcessStartInfo("python3")
            {
                UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            foreach (var arg in new[] { "-c",
                "import fcntl,sys; f=open(sys.argv[1],'rb'); fcntl.flock(f,fcntl.LOCK_EX); print('held',flush=True); sys.stdin.readline()", archive })
                start.ArgumentList.Add(arg);
            using var holder = Process.Start(start)!;
            var holderErrors = holder.StandardError.ReadToEndAsync();
            using var cancellation = new CancellationTokenSource();
            Task<HttpResponseMessage>? pending = null;
            Task<HttpResponseMessage>? successor = null;
            try
            {
                Assert.Equal("held", await holder.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5)));
                var busy = Assert.ThrowsAny<IOException>(() =>
                {
                    using var original = File.Open(archive, FileMode.Open, FileAccess.Read, FileShare.Read);
                });
                Assert.True(OrdinaryContentionWait.IsSharingFailure(busy));
                pending = firstClient.GetAsync("/api/main-menu", cancellation.Token);
                await Task.Delay(TimeSpan.FromSeconds(3.2));
                Assert.False(pending.IsCompleted, "The original menu must wait for the occupied archive.");
                successor = otherClient.GetAsync("/api/health");
                await Task.Delay(TimeSpan.FromMilliseconds(300));
                Assert.False(successor.IsCompleted, "The sibling request must remain behind the original state admission.");
                cancellation.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.WaitAsync(TimeSpan.FromSeconds(5)));
                // Client-side cancellation alone proves nothing. A different
                // request must pass the server's original state-handler gate
                // while the independent archive holder is still alive.
                using var health = await successor.WaitAsync(TimeSpan.FromSeconds(5));
                health.EnsureSuccessStatusCode();
                Assert.False(holder.HasExited, "The cancellation must not require the file-holder's release.");
                var stillBusy = Assert.ThrowsAny<IOException>(() =>
                {
                    using var original = File.Open(archive, FileMode.Open, FileAccess.Read, FileShare.Read);
                });
                Assert.True(OrdinaryContentionWait.IsSharingFailure(stillBusy));
            }
            finally
            {
                cancellation.Cancel();
                if (!holder.HasExited)
                {
                    holder.StandardInput.Close();
                    await holder.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
                }
                Assert.True(holder.ExitCode == 0, await holderErrors);
                if (pending != null)
                    await Record.ExceptionAsync(async () => { using var response = await pending.WaitAsync(TimeSpan.FromSeconds(20)); });
                if (successor != null)
                    await Record.ExceptionAsync(async () => { using var response = await successor.WaitAsync(TimeSpan.FromSeconds(20)); });
            }
            Assert.Equal(bytes, await File.ReadAllBytesAsync(archive));
            var resumed = JsonNode.Parse(await firstClient.GetStringAsync("/api/main-menu"))!.AsObject();
            Assert.Contains(resumed["saves"]!.AsArray(), entry => entry?["saveId"]?.GetValue<string>() == id);
        }
        finally { root.Delete(true); }
    }
}
