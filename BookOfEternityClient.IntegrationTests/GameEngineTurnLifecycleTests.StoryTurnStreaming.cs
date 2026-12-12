using System.Text;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed partial class GameEngineTurnLifecycleTests
{
    [Fact]
    public async Task ContinueAndRuntimeBind_ReadEachTopLevelTypedStoryOnce()
    {
        const string first = "stories/mortal_life_1.jsonl";
        const string second = "stories/mortal_life_2.jsonl";
        const string nested = "stories/nested/higher.jsonl";
        const string legacy = "stories/legacy.json";
        Directory.CreateDirectory(Path.GetDirectoryName(_fs.ResolvePath(nested))!);

        await File.WriteAllTextAsync(_fs.ResolvePath(first),
            "{\"turn\":40,\"narrative\":\"Лес\"}\r\n{\"turn\":1000,\"player\":[]}\n{\"TURN\":42}",
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        await File.WriteAllTextAsync(_fs.ResolvePath(second), "{\"turn\":41}\n{\"turn\":-1}");
        await File.WriteAllTextAsync(_fs.ResolvePath(nested), "{\"turn\":850}");
        await File.WriteAllTextAsync(_fs.ResolvePath(legacy), """[{"turn":1100}]""");

        var runtime = CreateGameEngineRuntime(_fs);
        var observed = new List<string>();
        _consoleCanonicalReadObserver = path =>
        {
            if (path.StartsWith("stories/", StringComparison.Ordinal)) observed.Add(path);
            return Task.CompletedTask;
        };
        try
        {
            var menu = await InvokePrivateAsync<string>(runtime.Engine, "BuildContinueDescriptionAsync");
            Assert.Contains(" 42", menu);
            Assert.Equal(1100, runtime.StateManager.CurrentState.TurnNumber);
            Assert.Equal(new[] { first, second }, observed);

            observed.Clear();
            await runtime.Engine.BindCurrentSessionRuntimeFromRefreshedStateAsync();
            Assert.Equal(42, runtime.GameLoop.TurnNumber);
            Assert.Equal(new[] { first, second }, observed);

            // The existing story discovery scope also feeds the GM reminder and
            // player catalogue, but only the latter should open the files.
            var stories = new StoryService(_fs, NullLogger<StoryService>.Instance);
            observed.Clear();
            var context = stories.BuildStoryContext();
            Assert.Contains(first, context);
            Assert.Contains(second, context);
            Assert.Contains("Tools/Search-GmMemory.ps1", context);
            Assert.DoesNotContain(nested, context);
            Assert.DoesNotContain(legacy, context);
            Assert.DoesNotContain(" entries)", context);
            Assert.Empty(observed);

            var catalogue = stories.GetAvailableStories();
            Assert.Collection(catalogue,
                entry => { Assert.Equal(first, entry.RelativePath); Assert.Equal(3, entry.EntryCount); },
                entry => { Assert.Equal(second, entry.RelativePath); Assert.Equal(2, entry.EntryCount); });
            Assert.Equal(new[] { first, second }, observed);
        }
        finally
        {
            _consoleCanonicalReadObserver = null;
        }
    }
}
