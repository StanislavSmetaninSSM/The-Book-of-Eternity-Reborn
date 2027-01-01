using BookOfEternityClient.Services;
using Xunit;
namespace BookOfEternityClient.Tests;

public sealed class ResourceRuntimeAdmissionParityTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task InvalidDefinitionsKeepIssueOrderAndDoNotParseRemainingRoots(bool hasState, bool hasHistory)
    {
        await using var context = await ResourceMaterializationTestContext.CreateAsync();
        const string invalid = "{";
        await context.WriteExactJsonAsync(ResourceMaterializationContract.DefinitionsPath, invalid);
        if (hasState) await context.WriteExactJsonAsync(ResourceMaterializationContract.StatePath, invalid);
        else await context.DeleteAsync(ResourceMaterializationContract.StatePath);
        if (hasHistory) await context.WriteExactJsonAsync(ResourceMaterializationContract.HistoryPath, invalid);
        else await context.DeleteAsync(ResourceMaterializationContract.HistoryPath);
        await context.WriteExactJsonAsync(ResourceMaterializationContract.CommandPath, "{}");
        var expected = ResourceDefinitionCatalog.ParseCanonical(invalid, false).Issues.Select(i => i.Code).ToList();
        if (!hasState) expected.Add("resource_state_root_missing");
        if (!hasHistory) expected.Add("resource_history_root_missing");
        var before = await context.CaptureAsync(ResourceMaterializationTestContext.AllResourcePaths);
        var ordinary = await context.Validator.ValidateAcceptedTurnCanonicalResourceMaterializationAsync();
        Assert.Equal(expected, ordinary.Select(i => i.Code));
        await using (var lease = await context.FileSystem.AcquireCanonicalWriteLeaseAsync())
        {
            var borrowed = await context.Validator.ValidateAcceptedTurnCanonicalResourceMaterializationAsync(lease);
            Assert.Equal(ordinary.Select(Identity), borrowed.Select(Identity));
        }
        await context.AssertUnchangedAsync(before);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ValidDefinitionsReportStateThenHistoryThenUnconsumedCommand(bool hasState, bool hasHistory)
    {
        await using var context = await ResourceMaterializationTestContext.CreateAsync();
        var bootstrap = ResourceBootstrapStateBuilder.BuildPristine();
        Assert.True(bootstrap.IsValid);
        var definitions = bootstrap.Definitions!;
        await context.WriteExactJsonAsync(ResourceMaterializationContract.DefinitionsPath, definitions.ToCanonicalJson());
        const string invalid = "{";
        if (hasState) await context.WriteExactJsonAsync(ResourceMaterializationContract.StatePath, invalid);
        else await context.DeleteAsync(ResourceMaterializationContract.StatePath);
        if (hasHistory) await context.WriteExactJsonAsync(ResourceMaterializationContract.HistoryPath, invalid);
        else await context.DeleteAsync(ResourceMaterializationContract.HistoryPath);
        await context.WriteExactJsonAsync(ResourceMaterializationContract.CommandPath, "{}");
        var expected = ResourceStateContract.ParseCanonical(hasState ? invalid : null, definitions, false).Issues.Select(i => i.Code)
            .Concat(ResourceHistoryState.ParseCanonical(hasHistory ? invalid : null, definitions, false).Issues.Select(i => i.Code))
            .Append("resource_materialization_command_not_consumed").ToArray();
        var before = await context.CaptureAsync(ResourceMaterializationTestContext.AllResourcePaths);
        var ordinary = await context.Validator.ValidateAcceptedTurnCanonicalResourceMaterializationAsync();
        Assert.Equal(expected, ordinary.Select(i => i.Code));
        await using (var lease = await context.FileSystem.AcquireCanonicalWriteLeaseAsync())
        {
            var borrowed = await context.Validator.ValidateAcceptedTurnCanonicalResourceMaterializationAsync(lease);
            Assert.Equal(ordinary.Select(Identity), borrowed.Select(Identity));
        }
        await context.AssertUnchangedAsync(before);
    }

    private static object Identity(ValidationIssue i) =>
        new { i.Code, i.FilePath, i.Severity, i.Category, i.Message, i.Expected, i.Actual };
}
