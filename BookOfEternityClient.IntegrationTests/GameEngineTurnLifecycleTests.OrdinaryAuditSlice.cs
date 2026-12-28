using System.Text.Json.Nodes;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed partial class GameEngineTurnLifecycleTests
{
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, true)]
    public async Task OrdinaryAuditSlice_ObservesActualClockAndReportsBeforeProgression(bool withReports, bool claimsCollapse, bool withPrior)
    {
        using var owned = new CleanupOwnedFixture(_rootPath, line => _directGachaOutput?.WriteLine(line));
        const string mapPath = "game_state/world/world_map.json";
        const string storyPath = "stories/mortal_life_2.jsonl";
        var elapsed = withReports ? 240 : 5;
        const string narrativePath = "output/narrative_response.json";
        var prose = claimsCollapse
            ? "Переправа уничтожена и движение закрыто."
            : "Вы спокойно ждёте в покоях. Слух о разрушении переправы не подтвердился.";
        string? requestId = null, sessionId = null, generation = null;
        byte[]? authoredLiving = null, authoredProcessing = null, scheduleBefore = null;
        long start = -1;
        MortalOrdinaryLivingWorldAuditSlice? captured = null;
        var observations = 0;
        MortalTurnAuditResult? checkedReply = null;
        Func<int> readTurn = () => throw new InvalidOperationException("Fixture runtime not initialized.");
        var runtime = await CreateMortalLivingWorldJourneyAsync(async request =>
        {
            requestId = request.RequestId;
            sessionId = request.SessionId;
            generation = await GetOrCreateSessionGenerationAsync();
            scheduleBefore = await _fs.ReadFileBytesAsync(ProgressionScheduleService.SchedulePath);
            var clock = JsonNode.Parse((await _fs.ReadFileAsync(MortalLivingWorldSource.WorldTimePath))!)!.AsObject();
            start = clock["currentTimeInMinutes"]!.GetValue<long>();
            clock["currentTimeInMinutes"] = start + elapsed;
            clock["timeOfDay"] = withReports ? "12:00" : "08:05";
            await _fs.WriteFileAtomicAsync(MortalLivingWorldSource.WorldTimePath, clock.ToJsonString());
            string[] changed = [MortalLivingWorldSource.WorldTimePath];
            if (withReports)
            {
                var control = request.ProgressionControl!;
                var from = start;
                if (start + elapsed - control.LastWorldSimulationTimeInMinutes >= control.WorldCycleMinutes)
                    from = Math.Min(from, control.LastWorldSimulationTimeInMinutes);
                if (start + elapsed - control.LastFactionSimulationTimeInMinutes >= control.FactionCycleMinutes)
                    from = Math.Min(from, control.LastFactionSimulationTimeInMinutes);
                var audit = new[] { "npcs", "factions", "locations", "projects", "world" }
                    .Select(scope => new { scope, reason = "Проверено: значимых изменений нет." });
                await WriteJsonAsync(MortalLivingWorldSource.ReportPath, new
                {
                    schemaVersion = 1, sessionId, requestId, turn = request.TurnNumber,
                    fromMinute = from, toMinute = start + elapsed, resolution = "noSignificantChange",
                    audit, events = Array.Empty<object>()
                });
                changed = [.. changed, MortalLivingWorldSource.ReportPath];
            }
            await WriteMortalLivingWorldJourneyOutputAsync(request, prose,
                changed, omitNoDueProgressionReport: !withReports);
            authoredLiving = await _fs.ReadFileBytesAsync(MortalLivingWorldSource.ReportPath);
            authoredProcessing = await _fs.ReadFileBytesAsync(ProgressionScheduleService.ReportPath);
            Assert.Equal(withReports, authoredLiving is not null);
            Assert.Equal(withReports, authoredProcessing is not null);
        }, observeAuditSlice: async slice =>
        {
            observations++;
            captured = slice;
            // A fresh acquiring read proves the issuing lease has already closed.
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await using var lease = await _fs.AcquireCanonicalWriteLeaseAsync(cancellationToken: timeout.Token);
            Assert.Equal(41, readTurn());
            Assert.Equal(scheduleBefore, await _fs.ReadFileBytesAsync(lease, ProgressionScheduleService.SchedulePath));
            Assert.Null(await _fs.ReadFileBytesAsync(lease, storyPath));
            var narrativeBytes = Assert.IsType<byte[]>(await _fs.ReadFileBytesAsync(lease, narrativePath));
            var narrative = JsonNode.Parse(CanonicalJsonUtf8.DecodeOneOptionalBom(narrativeBytes))!["response"]!.GetValue<string>();
            Assert.Equal(prose, narrative);
            var packet = MortalOrdinaryLivingWorldAuditPacket.Create(slice!, 1,
                [new("rendered", "narrative", narrativePath + "#/response", narrative)]);
            var files = JsonNode.Parse(packet.Documents.Single(x => x.Id == MortalOrdinaryLivingWorldAuditPacket.InventoryId).Text)!["files"]!;
            Assert.Equal(withReports, files["submitted.living-report"]!["present"]!.GetValue<bool>());
            Assert.Equal(withReports, files["submitted.progression-report"]!["present"]!.GetValue<bool>());
            Assert.False(files["readback.living-report"]!["present"]!.GetValue<bool>());
            var reply = new JsonObject
            {
                ["schemaVersion"] = 1, ["packetDigest"] = packet.Digest, ["verdict"] = "pass",
                ["reviewedDocuments"] = new JsonArray(packet.Documents.Select(x => (JsonNode?)JsonValue.Create(x.Id)).ToArray()),
                ["findings"] = new JsonArray(new JsonObject
                {
                    ["direction"] = "narrativeToState", ["quoteDocumentId"] = "rendered", ["quote"] = narrative,
                    ["assessment"] = claimsCollapse ? "missing" : "nonasserted",
                    ["reason"] = claimsCollapse ? "No materialized crossing change or declared report." : "An unconfirmed rumor is not a change.",
                    ["evidence"] = new JsonArray(new JsonObject
                    {
                        ["documentId"] = MortalOrdinaryLivingWorldAuditPacket.InventoryId,
                        ["pointer"] = "/files/readback.living-report/present", ["value"] = false
                    })
                })
            };
            checkedReply = MortalTurnAuditContract.Validate(packet, reply.ToJsonString());
        });
        if (withPrior)
        {
            var priorContext = new MortalLivingWorldAssessmentContext("historical-session", "historical-request", 7,
                0, 240, 0, 0, 240, 1440);
            var priorReport = System.Text.Json.JsonSerializer.SerializeToNode(new
            {
                schemaVersion = 1, sessionId = priorContext.SessionId, requestId = priorContext.RequestId,
                turn = priorContext.Turn, fromMinute = 0, toMinute = 240, resolution = "noSignificantChange",
                audit = new[] { "npcs", "factions", "locations", "projects", "world" }.Select(scope => new
                {
                    scope, reason = string.Concat(Enumerable.Repeat("Лес и дорога в прежней хронике. ", 80)).Trim()
                }),
                events = Array.Empty<object>()
            })!.AsObject();
            var prior = MortalLivingWorldReceipt.Build("historical-snapshot", priorContext, priorReport, null);
            var priorText = new JsonObject { ["schemaVersion"] = 2, ["entries"] = new JsonArray(prior.Receipt.DeepClone()) }
                .ToJsonString(new System.Text.Json.JsonSerializerOptions
                {
                    WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                }) + "\n";
            await _fs.WriteFileAtomicAsync(MortalLivingWorldSource.HistoryPath, priorText);
        }
        var mapBefore = await _fs.ReadFileBytesAsync(mapPath);
        var clockBefore = await _fs.ReadFileBytesAsync(MortalLivingWorldSource.WorldTimePath);
        var historyBefore = await _fs.ReadFileBytesAsync(MortalLivingWorldSource.HistoryPath);
        readTurn = () => runtime.GameLoop.TurnNumber;

        await runtime.Engine.ProcessPlayerTurn("Подождать в покоях.");

        Assert.Equal(1, observations);
        Assert.NotNull(checkedReply);
        Assert.Equal(claimsCollapse ? MortalTurnAuditVerdict.Fail : MortalTurnAuditVerdict.Pass, checkedReply.Verdict);
        Assert.NotNull(captured);
        Assert.Equal(requestId, captured.Context.RequestId);
        Assert.Equal(sessionId, captured.Context.SessionId);
        Assert.Equal(generation, captured.Generation);
        Assert.False(string.IsNullOrWhiteSpace(captured.SnapshotToken));
        Assert.Equal(42, captured.Context.Turn);
        Assert.Equal(start, captured.Context.OriginalMinute);
        Assert.Equal(start + elapsed, captured.Context.ResultMinute);
        Assert.Equal(mapBefore, captured.OriginalMap?.ToArray());
        Assert.Equal(await _fs.ReadFileBytesAsync(mapPath), captured.CandidateMap?.ToArray());
        Assert.Equal(clockBefore, captured.OriginalClock.ToArray());
        Assert.Equal(await _fs.ReadFileBytesAsync(MortalLivingWorldSource.WorldTimePath), captured.CandidateClock.ToArray());
        Assert.Equal(historyBefore, captured.OriginalHistory?.ToArray());
        Assert.Equal(await _fs.ReadFileBytesAsync(MortalLivingWorldSource.HistoryPath), captured.CandidateHistory?.ToArray());
        // Counts used by the compact production reviewer must come from the
        // real publisher, not a filename or a caller-supplied model catalogue.
        static int? RecordCount(byte[]? bytes) => bytes is null ? null :
            JsonNode.Parse(CanonicalJsonUtf8.DecodeOneOptionalBom(bytes))!["entries"]!.AsArray().Count;
        Assert.Equal(RecordCount(historyBefore), captured.OriginalHistoryRecordCount);
        Assert.Equal(RecordCount(captured.CandidateHistory?.ToArray()), captured.CandidateHistoryRecordCount);
        if (withPrior)
        {
            Assert.Equal(1, captured.OriginalHistoryRecordCount);
            Assert.Equal(2, captured.CandidateHistoryRecordCount);
            var oldText = CanonicalJsonUtf8.DecodeOneOptionalBom(historyBefore!);
            var newText = CanonicalJsonUtf8.DecodeOneOptionalBom(captured.CandidateHistory!.Value.ToArray());
            var insertion = oldText.LastIndexOf(']');
            Assert.StartsWith(oldText[..insertion] + ",", newText);
            Assert.EndsWith(oldText[insertion..], newText);
        }
        var compact = MortalOrdinaryLivingWorldAuditPacket.Create(captured, 1,
            [new("rendered", "narrative", narrativePath, prose)], pagedHistory: true);
        Assert.Equal(new[] { captured.OriginalHistory, captured.CandidateHistory }.Count(bytes => bytes.HasValue), compact.HistorySources.Count);
        Assert.DoesNotContain(compact.Documents, d => d.Id is "original.history" or "readback.history");
        Assert.Equal(authoredLiving, captured.SubmittedLivingWorldReport?.ToArray());
        Assert.Equal(authoredProcessing, captured.SubmittedProgressionReport?.ToArray());
        Assert.False(_fs.FileExists(MortalLivingWorldSource.ReportPath));
        Assert.False(_fs.FileExists(ProgressionScheduleService.ReportPath));
        // The observer validates fixture response DATA only. It cannot affect
        // engine acceptance, so even the current causal collapse RED advances.
        Assert.Equal(42, runtime.GameLoop.TurnNumber);
    }
}
