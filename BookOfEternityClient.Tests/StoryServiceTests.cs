using System.Text;
using System.Text.Json.Nodes;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class StoryServiceTests : IDisposable
{
    private readonly string _rootPath;
    private readonly FileSystemManager _fs;
    private readonly StoryService _storyService;

    public StoryServiceTests()
    {
        _rootPath = Path.Combine(
            Path.GetTempPath(),
            "boe-story-service-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_rootPath);
        _fs = new FileSystemManager(_rootPath, NullLogger<FileSystemManager>.Instance);
        _fs.EnsureDirectoryStructure();
        _storyService = new StoryService(_fs, NullLogger<StoryService>.Instance);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StoryAppend_WaitsForCanonicalWriteLease(bool marker)
    {
        Task appendTask;
        var writeLease = await _fs.AcquireCanonicalWriteLeaseAsync();
        try
        {
            appendTask = marker
                ? _storyService.AppendMarkerAsync(
                    "Mortal World",
                    1,
                    "transition",
                    "marker narrative")
                : _storyService.AppendTurnAsync(
                    7,
                    "Mortal World",
                    1,
                    "player action",
                    "turn narrative");
            await Task.Delay(150);
            Assert.False(appendTask.IsCompleted);
        }
        finally
        {
            await writeLease.DisposeAsync();
        }

        await appendTask;
        var story = await _fs.ReadFileAsync("stories/mortal_life_1.jsonl");
        Assert.Contains(marker ? "marker narrative" : "turn narrative", story, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StoryAppend_EscapedClosedSession_PropagatesSessionReplaced(bool marker)
    {
        string generation;
        await using (var lease = await _fs.AcquireCanonicalWriteLeaseAsync())
            generation = _fs.GetOrCreateSessionGeneration(lease);

        var releaseEscapedAppend = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        Task? escapedAppend = null;
        await SessionOperationContext.RunBoundAsync(
            _fs,
            generation,
            () =>
            {
                escapedAppend = Task.Run(async () =>
                {
                    await releaseEscapedAppend.Task;
                    if (marker)
                    {
                        await _storyService.AppendMarkerAsync(
                            "Mortal World",
                            1,
                            "transition",
                            "must not be swallowed");
                    }
                    else
                    {
                        await _storyService.AppendTurnAsync(
                            7,
                            "Mortal World",
                            1,
                            "player action",
                            "must not be swallowed");
                    }
                });
                return Task.CompletedTask;
            });

        Assert.NotNull(escapedAppend);
        releaseEscapedAppend.TrySetResult();
        await Assert.ThrowsAsync<SessionReplacedException>(
            () => escapedAppend!.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.False(_fs.FileExists("stories/mortal_life_1.jsonl"));
    }

    [Theory]
    [InlineData("absent")]
    [InlineData("empty")]
    [InlineData("bom")]
    [InlineData("no-lf")]
    [InlineData("cr")]
    [InlineData("lf")]
    [InlineData("drift")]
    [InlineData("appeared")]
    [InlineData("disappeared")]
    public async Task ReviewedHeldBrowserAppend_PreservesExactPrefixAndSingleRow(string mode)
    {
        const string path = "stories/mortal_life_1.jsonl";
        const string oldRow = """{"turn":1,"player":"Прежний ход","narrative":"Предыстория"}""";
        string? original = mode switch
        {
            "absent" or "appeared" => null,
            "empty" => "",
            "bom" => "\uFEFF",
            "cr" => oldRow + "\r",
            "lf" => oldRow + "\n",
            _ => "\uFEFF" + oldRow
        };
        byte[]? before = original is null ? null : Encoding.UTF8.GetBytes(original);
        await using var lease = await _fs.AcquireCanonicalWriteLeaseAsync();
        var generation = _fs.GetOrCreateSessionGeneration(lease);
        var request = Guid.NewGuid().ToString("N");
        BrowserAcceptedHistoryScan.Prefix? prefix = null;
        if (before is not null)
        {
            await _fs.WriteFileAtomicBytesAsync(lease, path, before);
            using var source = new MemoryStream(before, writable: false);
            prefix = BrowserAcceptedHistoryScan.CaptureUnpublishedHeldStoryPrefix(source, before.LongLength, request, generation, 2);
        }
        var binding = new PendingPlayerActionService.Binding(request, generation, "Действие", "browser-composer", "{}");
        var expectation = new BrowserAcceptedHistoryScan.HeldStoryAppendExpectation(prefix);
        if (mode is "drift" or "appeared" or "disappeared")
        {
            var changed = mode == "disappeared" ? null : Encoding.UTF8.GetBytes(mode == "appeared" ? oldRow :
                original!.Replace("Предыстория", "Предысторию", StringComparison.Ordinal));
            if (mode == "drift") Assert.Equal(before!.Length, changed!.Length);
            if (changed is null) _fs.DeleteFile(lease, path);
            else await _fs.WriteFileAtomicBytesAsync(lease, path, changed);
            await Assert.ThrowsAsync<InvalidDataException>(() => _storyService.AppendOriginalBrowserTurnAsync(lease,
                binding, 2, "Mortal World", 1, "Повествование", null, null, expectation));
            Assert.Equal(changed, await _fs.ReadFileBytesAsync(lease, path));
            return;
        }
        var proof = await _storyService.AppendOriginalBrowserTurnAsync(lease, binding, 2, "Mortal World", 1,
            "Повествование", null, null, expectation);
        var actual = Assert.IsType<byte[]>(await _fs.ReadFileBytesAsync(lease, path));
        var initial = before ?? Encoding.UTF8.GetPreamble();
        var needsSeparator = mode is "no-lf" or "cr";
        Assert.Equal(initial.Concat(Encoding.UTF8.GetBytes((needsSeparator ? "\n" : "") + proof.RowJson + "\n")).ToArray(), actual);
        Assert.Equal(actual.Length, proof.PrefixBytes);
        Assert.Equal(PendingPlayerActionService.Hash(actual), proof.PrefixHash);
        Assert.Null(proof.QteStoryAppend);
        var rows = CanonicalJsonUtf8.DecodeOneOptionalBom(actual).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(mode is "no-lf" or "cr" or "lf" ? 2 : 1, rows.Length);
        Assert.Equal(request, JsonNode.Parse(rows[^1])!["requestId"]!.GetValue<string>());
        using var readback = new MemoryStream(actual, writable: false);
        Assert.True(BrowserAcceptedHistoryScan.VerifyStory(readback, actual.LongLength, prefix,
            new(proof.PrefixBytes, proof.PrefixHash), proof.RowJson, request, generation, binding.Action, 2));
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_rootPath))
                Directory.Delete(_rootPath, recursive: true);
        }
        catch
        {
            // Best effort cleanup for temp test data.
        }
    }
}
