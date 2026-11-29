using System.Security.Cryptography;
using System.Text.Json.Nodes;
using BookOfEternityClient.Services;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed partial class GameEngineTurnLifecycleTests
{
    [Theory]
    [InlineData(true, 41)]
    [InlineData(false, 42)]
    public async Task MortalLivingWorldNarrativeOmission_BelowThresholdWithoutReportsStillDistinguishesActualEvent(
        bool describesDestroyedCrossing, int expectedTurn)
    {
        using var owned = new CleanupOwnedFixture(_rootPath, line => _directGachaOutput?.WriteLine(line));
        const string storyPath = "stories/mortal_life_2.jsonl";
        const string mapPath = "game_state/world/world_map.json";
        const int elapsed = 5;
        var dispatches = 0;
        long? candidateMinute = null;
        byte[]? scheduleAtDispatch = null;
        var runtime = await CreateMortalLivingWorldJourneyAsync(async request =>
        {
            dispatches++;
            scheduleAtDispatch = Assert.IsType<byte[]>(await _fs.ReadFileBytesAsync(ProgressionScheduleService.SchedulePath));
            var time = JsonNode.Parse((await _fs.ReadFileAsync(MortalLivingWorldSource.WorldTimePath))!)!.AsObject();
            var minute = time["currentTimeInMinutes"]!.GetValue<long>() + elapsed;
            candidateMinute = minute;
            var control = request.ProgressionControl!;
            Assert.InRange(minute - control.LastWorldSimulationTimeInMinutes, 0, control.WorldCycleMinutes - 1);
            Assert.InRange(minute - control.LastFactionSimulationTimeInMinutes, 0, control.FactionCycleMinutes - 1);
            time["currentTimeInMinutes"] = minute;
            time["timeOfDay"] = "08:05";
            await _fs.WriteFileAtomicAsync(MortalLivingWorldSource.WorldTimePath, time.ToJsonString());
            var narrative = describesDestroyedCrossing
                ? "За эти пять минут рухнули опоры ближайшей переправы. Переправа уничтожена и движение по ней закрыто."
                : "Вы спокойно ждёте пять минут в покоях; слух о разрушении переправы не подтвердился.";
            await WriteMortalLivingWorldJourneyOutputAsync(request, narrative,
                [MortalLivingWorldSource.WorldTimePath], omitNoDueProgressionReport: true);
            Assert.False(_fs.FileExists(MortalLivingWorldSource.ReportPath));
            Assert.False(_fs.FileExists(ProgressionScheduleService.ReportPath));
        });
        var baselineClock = await _fs.ReadFileBytesAsync(MortalLivingWorldSource.WorldTimePath);
        var baselineMap = await _fs.ReadFileBytesAsync(mapPath);
        var baselineHistory = await _fs.ReadFileBytesAsync(MortalLivingWorldSource.HistoryPath);
        Assert.False(_fs.FileExists(storyPath));

        await runtime.Engine.ProcessPlayerTurn("Подождать пять минут, пока проверяют слух о переправе.");

        Assert.Equal(1, dispatches);
        Assert.Equal(expectedTurn, runtime.GameLoop.TurnNumber);
        Assert.Equal(baselineMap, await _fs.ReadFileBytesAsync(mapPath));
        Assert.Equal(baselineHistory, await _fs.ReadFileBytesAsync(MortalLivingWorldSource.HistoryPath));
        Assert.False(_fs.FileExists(MortalLivingWorldSource.ReportPath));
        Assert.False(_fs.FileExists(ProgressionScheduleService.ReportPath));
        if (describesDestroyedCrossing)
        {
            Assert.Equal(baselineClock, await _fs.ReadFileBytesAsync(MortalLivingWorldSource.WorldTimePath));
            Assert.Equal(scheduleAtDispatch, await _fs.ReadFileBytesAsync(ProgressionScheduleService.SchedulePath));
            Assert.False(_fs.FileExists(storyPath));
        }
        else
        {
            var clock = JsonNode.Parse((await _fs.ReadFileAsync(MortalLivingWorldSource.WorldTimePath))!)!;
            Assert.Equal(candidateMinute!.Value, clock["currentTimeInMinutes"]!.GetValue<long>());
            var row = Assert.Single((await _fs.ReadFileAsync(storyPath))!.Split('\n', StringSplitOptions.RemoveEmptyEntries));
            Assert.Equal(expectedTurn, JsonNode.Parse(row)!["turn"]!.GetValue<int>());
        }
    }

    [Fact]
    public async Task MortalLivingWorldNarrativeOmission_ConcreteWorldEventWithoutDeclarationRefusesRealTurn()
    {
        using var owned = new CleanupOwnedFixture(_rootPath, line => _directGachaOutput?.WriteLine(line));
        const string storyPath = "stories/mortal_life_2.jsonl";
        const string mapPath = "game_state/world/world_map.json";
        const string narrative = "За эти четыре часа у ближайшей к усадьбе переправы рухнули опоры. " +
            "Переправа уничтожена и полностью закрыта для движения.";
        var dispatches = 0;
        string? requestId = null;
        byte[]? scheduleAtDispatch = null;
        byte[]? processingReportAtDispatch = null;
        byte[]? originalManifestAtDispatch = null;
        byte[]? originalAuthorityAtDispatch = null;
        byte[]? livingReportAtDispatch = null;
        var runtime = await CreateMortalLivingWorldJourneyAsync(async request =>
        {
            dispatches++;
            requestId = request.RequestId;
            scheduleAtDispatch = Assert.IsType<byte[]>(await _fs.ReadFileBytesAsync(ProgressionScheduleService.SchedulePath));
            originalManifestAtDispatch = Assert.IsType<byte[]>(await _fs.ReadFileBytesAsync(LiveTurnPreparationService.PendingTurnSnapshotManifestPath));
            originalAuthorityAtDispatch = Assert.IsType<byte[]>(await _fs.ReadFileBytesAsync(PendingTurnSnapshotAuthority.AuthorityPath));
            var time = JsonNode.Parse((await _fs.ReadFileAsync(MortalLivingWorldSource.WorldTimePath))!)!.AsObject();
            var from = time["currentTimeInMinutes"]!.GetValue<long>();
            var to = from + 240;
            var control = request.ProgressionControl!;
            var context = new MortalLivingWorldAssessmentContext(request.SessionId, request.RequestId,
                request.TurnNumber, from, to, control.LastWorldSimulationTimeInMinutes,
                control.LastFactionSimulationTimeInMinutes, control.WorldCycleMinutes, control.FactionCycleMinutes);
            var reportFrom = from;
            if (to - control.LastWorldSimulationTimeInMinutes >= control.WorldCycleMinutes)
                reportFrom = Math.Min(reportFrom, control.LastWorldSimulationTimeInMinutes);
            if (to - control.LastFactionSimulationTimeInMinutes >= control.FactionCycleMinutes)
                reportFrom = Math.Min(reportFrom, control.LastFactionSimulationTimeInMinutes);
            var audit = new JsonArray();
            foreach (var scope in new[] { "npcs", "factions", "locations", "projects", "world" })
                audit.Add(new JsonObject
                {
                    ["scope"] = scope,
                    ["reason"] = "Проверено текущее состояние за четыре часа: нет значимых автономных изменений в этой области."
                });
            var report = new JsonObject
            {
                ["schemaVersion"] = 1,
                ["sessionId"] = request.SessionId,
                ["requestId"] = request.RequestId,
                ["turn"] = request.TurnNumber,
                ["fromMinute"] = reportFrom,
                ["toMinute"] = to,
                ["resolution"] = "noSignificantChange",
                ["audit"] = audit,
                ["events"] = new JsonArray()
            };
            // Establish the negative's premise: this is a structurally valid,
            // correlated no-change declaration, not a missing or malformed report.
            // Detached validation supplies no source or publication authority.
            Assert.Empty(MortalLivingWorldAssessment.Validate(context, report));
            time["currentTimeInMinutes"] = to;
            time["timeOfDay"] = "12:00";
            await _fs.WriteFileAtomicAsync(MortalLivingWorldSource.WorldTimePath, time.ToJsonString());
            await _fs.WriteFileAtomicAsync(MortalLivingWorldSource.ReportPath, report.ToJsonString());
            // Only the elapsed clock and outputs are authored. There is no map,
            // NPC, faction or project command and no declared event/effect row.
            await WriteMortalLivingWorldJourneyOutputAsync(request, narrative,
                [MortalLivingWorldSource.WorldTimePath, MortalLivingWorldSource.ReportPath]);
            processingReportAtDispatch = Assert.IsType<byte[]>(await _fs.ReadFileBytesAsync(ProgressionScheduleService.ReportPath));
            livingReportAtDispatch = Assert.IsType<byte[]>(await _fs.ReadFileBytesAsync(MortalLivingWorldSource.ReportPath));
        });
        var storyBefore = await _fs.ReadFileBytesAsync(storyPath);
        var historyBefore = await _fs.ReadFileBytesAsync(MortalLivingWorldSource.HistoryPath);
        var mapBefore = await _fs.ReadFileBytesAsync(mapPath);
        var timeBefore = await _fs.ReadFileBytesAsync(MortalLivingWorldSource.WorldTimePath);
        var processingReportBefore = await _fs.ReadFileBytesAsync(ProgressionScheduleService.ReportPath);
        var livingReportBefore = await _fs.ReadFileBytesAsync(MortalLivingWorldSource.ReportPath);

        await runtime.Engine.ProcessPlayerTurn("Провести четыре часа в покоях, ожидая новостей.");

        Assert.Equal(1, dispatches);
        var clockAfter = await _fs.ReadFileBytesAsync(MortalLivingWorldSource.WorldTimePath);
        var scheduleAfter = await _fs.ReadFileBytesAsync(ProgressionScheduleService.SchedulePath);
        var processingReportAfter = await _fs.ReadFileBytesAsync(ProgressionScheduleService.ReportPath);
        var livingReportAfter = await _fs.ReadFileBytesAsync(MortalLivingWorldSource.ReportPath);
        var historyAfter = await _fs.ReadFileBytesAsync(MortalLivingWorldSource.HistoryPath);
        var storyAfter = await _fs.ReadFileBytesAsync(storyPath);
        var mapAfter = await _fs.ReadFileBytesAsync(mapPath);
        var originalManifestAfter = await _fs.ReadFileBytesAsync(LiveTurnPreparationService.PendingTurnSnapshotManifestPath);
        var originalAuthorityAfter = await _fs.ReadFileBytesAsync(PendingTurnSnapshotAuthority.AuthorityPath);
        WritePhysicalInjuryDiagnostic("mortal_living_world_omission_settlement", new
        {
            requestId, Turn = runtime.GameLoop.TurnNumber,
            Schedule = new { AtDispatch = Hash(scheduleAtDispatch), After = Hash(scheduleAfter) },
            Clock = new { Before = Hash(timeBefore), After = Hash(clockAfter) },
            ProcessingReport = new { Before = Hash(processingReportBefore), AtDispatch = Hash(processingReportAtDispatch), After = Hash(processingReportAfter) },
            LivingReport = new { Before = Hash(livingReportBefore), AtDispatch = Hash(livingReportAtDispatch), After = Hash(livingReportAfter) },
            History = new { Before = Hash(historyBefore), After = Hash(historyAfter) },
            Story = new { Before = Hash(storyBefore), After = Hash(storyAfter) },
            Map = new { Before = Hash(mapBefore), After = Hash(mapAfter) },
            OriginalManifest = new { AtDispatch = Hash(originalManifestAtDispatch), After = Hash(originalManifestAfter) },
            OriginalAuthority = new { AtDispatch = Hash(originalAuthorityAtDispatch), After = Hash(originalAuthorityAfter) }
        });
        // Desired refusal, deliberately distinct from declared-effect mismatch:
        // the concrete event exists ONLY in prose. The current explicit-report
        // validator excludes NLP, so acceptance here is the expected causal RED,
        // not permission to implement a new audit system inside this fixture.
        Assert.Equal(41, runtime.GameLoop.TurnNumber);
        Assert.Equal(storyBefore, storyAfter);
        Assert.Equal(historyBefore, historyAfter);
        Assert.Equal(mapBefore, mapAfter);
        Assert.Equal(timeBefore, clockAfter);
        Assert.Equal(scheduleAtDispatch, scheduleAfter);
        // For this terminal-refusal fixture, restoration may clear request-owned
        // submissions. If authority is retained for safe recovery instead, the
        // exact original/authority pair must stay present, never half-cleared.
        Assert.Equal(processingReportBefore, processingReportAfter);
        Assert.Equal(livingReportBefore, livingReportAfter);
        if (originalManifestAfter is not null || originalAuthorityAfter is not null)
        {
            Assert.Equal(originalManifestAtDispatch, originalManifestAfter);
            Assert.Equal(originalAuthorityAtDispatch, originalAuthorityAfter);
        }

        static string? Hash(byte[]? value) => value is null ? null : Convert.ToHexString(SHA256.HashData(value));
    }
}
