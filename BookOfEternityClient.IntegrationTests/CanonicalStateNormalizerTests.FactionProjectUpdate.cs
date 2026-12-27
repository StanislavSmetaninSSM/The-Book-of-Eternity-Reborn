using System.Text.Json.Nodes;
using BookOfEternityClient.Services;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed partial class CanonicalStateNormalizerTests
{
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public async Task NormalizeAccumulatedStateAsync_FactionProjectPartialUpdatePreservesOmittedFields(bool explicitRename, bool includeFactionName)
    {
        var target = CreateFactionProjectCompletionActiveProject("project_completion_bridge", "Repair the crossing");
        target["timeSpentMinutes"] = 0;
        target["currentStep"] = 0;
        var sibling = CreateFactionProjectCompletionActiveProject("project_completion_supplies", "Restock the watch post");
        var otherOwner = target.DeepClone().AsObject();
        otherOwner["factionId"] = "faction_other_council";
        otherOwner["factionName"] = "Other Council";
        otherOwner["projectName"] = "Other owner's same project ID";
        var historical = CreateFactionProjectCompletionActiveProject("project_completion_survey", "Survey the river bank");
        historical.Remove("activeState");
        historical["finalState"] = "Completed";
        historical["completionTurn"] = 12;
        var original = new JsonObject
        {
            ["activeProjects"] = new JsonArray(target, sibling, otherOwner),
            ["completedProjects"] = new JsonArray(historical)
        };
        var patch = new JsonObject { ["projectId"] = "project_completion_bridge", ["timeSpentMinutes"] = 240, ["currentStep"] = 1 };
        if (explicitRename) patch["projectName"] = "Repair the northern crossing";
        var command = new JsonObject { ["factionId"] = "faction_completion_council", ["projectUpdate"] = patch };
        if (includeFactionName) command["factionName"] = "Crossing Council";
        var submitted = original.DeepClone().AsObject();
        submitted["factionProjectUpdates"] = new JsonArray(command);
        var backups = new Dictionary<string, string>(StringComparer.Ordinal);
        await AddFactionBackupAsync(backups, MortalFactionProjectsPath, original);
        await _fs.WriteFileAtomicAsync(MortalFactionProjectsPath, submitted.ToJsonString());
        await _fs.WriteFileAtomicAsync("game_state/meta/soul_state.json", """{"currentRealm":"Mortal World","currentIncarnation":1}""");
        // This fixture qualifies the component transform, not public command acceptance.
        // ValidateResponse requires an authenticated pre-turn index, independent of reducer backups.
        var originalBytes = await _fs.ReadFileBytesAsync(backups[MortalFactionProjectsPath]);
        var expected = original.DeepClone();
        expected["activeProjects"]![0]!["timeSpentMinutes"] = 240;
        expected["activeProjects"]![0]!["currentStep"] = 1;
        if (explicitRename) expected["activeProjects"]![0]!["projectName"] = "Repair the northern crossing";

        await CreateFactionNormalizer().NormalizeAccumulatedStateAsync(backups);

        var actual = await ReadFactionObjectAsync(MortalFactionProjectsPath);
        Assert.False(actual.ContainsKey("factionProjectUpdates"));
        Assert.True(JsonNode.DeepEquals(expected, actual), actual.ToJsonString());
        Assert.Equal(originalBytes, await _fs.ReadFileBytesAsync(backups[MortalFactionProjectsPath]));

        var validator = new ValidationService(_fs,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<ValidationService>.Instance);
        var issues = await validator.ValidateGameStateAsync(new GameStateValidationSelection(
            GameStateValidationPhase.WorldQuestCombatFactionStateFiles, [MortalFactionProjectsPath]));
        Assert.DoesNotContain(issues, issue => issue.Severity == IssueSeverity.Error);
    }
}
