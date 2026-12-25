using System.Text.Json.Nodes;
using BookOfEternityClient.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed partial class GuardianSystemRegressionTests
{
    [Theory]
    [InlineData("defaults-only", true)]
    [InlineData("no-new-entry", false)]
    [InlineData("old-summary-rewrite", false)]
    [InlineData("old-default-content-change", false)]
    [InlineData("old-extra-field-change", false)]
    [InlineData("old-entry-deleted", false)]
    public async Task AcceptedTurnReasoning_GuardianRepairEntryDefaultsAreNotHistoryRewrite(
        string scenario, bool shouldAccept)
    {
        await PrepareGuardianDialogueActorBrainFixtureAsync("[]", "[]");
        const string baseline = """
        { "entries": [
          { "entryId": "repair_11", "guardianId": "guard_freeform_guardian_001",
            "turn": 11, "timestamp": "2026-07-09T00:00:00Z", "title": "Первый ответ",
            "summary": "Я не стану лишать душу её выбора.", "sourceNote": "retained" }
        ] }
        """;
        await WritePreTurnTrackedFileAsync(GuardianThoughtJournalState.StatePath,
            "test_backups/preturn_actor_brain_guardian_thought_journal.json", baseline);
        var current = JsonNode.Parse(baseline)!.AsObject();
        var newEntry = new JsonObject
        {
            ["entryId"] = "thought_12",
            ["guardianId"] = "guard_freeform_guardian_001",
            ["turn"] = 12,
            ["timestamp"] = "2026-07-10T00:00:00Z",
            ["title"] = "Ответственность памяти",
            ["summary"] = "Я дам душе возможность самой выбрать следующий шаг."
        };
        // Same production journal normalization used by the accumulated-state normalizer.
        GuardianThoughtJournalState.ApplyUpdates(current,
            scenario == "no-new-entry" ? new JsonArray() : new JsonArray(newEntry));
        var entries = current["entries"]!.AsArray();
        Assert.Equal("", entries[0]!["eventType"]!.GetValue<string>());
        Assert.Empty(entries[0]!["tags"]!.AsArray());
        if (scenario == "old-summary-rewrite") entries[0]!["summary"] = "Я изменила прежнее решение.";
        if (scenario == "old-default-content-change") entries[0]!["eventType"] = "invented";
        if (scenario == "old-extra-field-change") entries[0]!["sourceNote"] = "rewritten";
        if (scenario == "old-entry-deleted") entries.RemoveAt(0);
        await WriteRawAsync(GuardianThoughtJournalState.StatePath, current.ToJsonString());
        await WriteFullActorBrainDebugLogAsync("Хранительница Элиара Карт Невозвращения", "Архив Элиары");
        var validator = new ValidationService(_fs, NullLogger<ValidationService>.Instance);
        var issues = await validator.ValidateAcceptedTurnReasoningAsync(GuardianReasoningProfiles.Guardian);
        if (shouldAccept)
        {
            AssertDoesNotContainIssueCodes(issues, "guardian_relevant_actor_missing_thought_journal_delta", "actor_thought_journal_not_first_person");
        }
        else
        {
            AssertContainsIssueCodes(issues, "guardian_relevant_actor_missing_thought_journal_delta");
        }
    }
}
