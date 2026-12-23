using System.Text.Json;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class GmReadyWaitTests
{
    [Theory]
    [InlineData("terminal-main-held-ready-success")]
    [InlineData("terminal-main-held-ready-eof")]
    [InlineData("terminal-main-held-ready-premature")]
    public async Task OriginalActiveHelperWaitsForCurrentGenerationOrRetiresOnEof(string mode)
    {
        string? folder=null;
        await GmOwnedTerminalLinuxTests.RunAsync(mode,value=>folder=value);
        Assert.NotNull(folder);
        using var doc=JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(folder!,"scenario.json")));
        var actual=doc.RootElement;
        if(mode.EndsWith("-success",StringComparison.Ordinal))
        {
            Assert.True(actual.GetProperty("OriginalReadyWaitProgress").GetInt32()>=2);
            Assert.True(actual.GetProperty("HeldPastOriginalBudgets").GetDouble()>=12);
            Assert.True(actual.GetProperty("OneOriginalReadyBodyAndClose").GetBoolean());
            Assert.True(actual.GetProperty("HolderCloseObserved").GetBoolean());
        }
        else
        {
            Assert.True(actual.GetProperty(mode.EndsWith("-premature",StringComparison.Ordinal)?
                "PrematureCommandRefusedBeforeReady":"OriginalEofRetiredBeforeHolderRelease").GetBoolean());
            Assert.True(actual.GetProperty("FreshOriginalPinAfterEof").GetBoolean());
        }
        Assert.True(actual.GetProperty("Success").GetBoolean());
    }
}
