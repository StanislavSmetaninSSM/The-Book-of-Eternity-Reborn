using System.Collections.Immutable;
using System.Text;
using System.Text.Json.Nodes;
using BookOfEternityClient.Services;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class MortalOrdinaryLivingWorldAuditPacketTests
{
    private static ImmutableArray<byte> Bytes(string text) => Encoding.UTF8.GetBytes(text).ToImmutableArray();

    private static MortalTurnAuditPacket Make(ImmutableArray<byte>? living, int attempt = 1) =>
        MortalOrdinaryLivingWorldAuditPacket.Create(new("generation", "snapshot",
            new("s", "request", 42, 480, 485, 480, 480, 240, 1440),
            Bytes("{ \"locations\": [] }"), Bytes("{ \"locations\": [] }"),
            Bytes("{\"currentTimeInMinutes\":480}"), Bytes("{\"currentTimeInMinutes\":485}"),
            null, null, living, null), attempt,
            [new("rendered", "narrative", "output/narrative_response.json#/response", "Слух не подтвердился.")]);

    [Fact]
    public void MissingJsonNullAndEmptyBytesRemainDistinctAndCoverageIncludesInventory()
    {
        var absent = Make(null);
        var literalNull = Make(Bytes("null"));
        var empty = Make([]);
        var bom = Make(Bytes("\uFEFFnull"));
        Assert.NotEqual(absent.Digest, literalNull.Digest);
        Assert.NotEqual(absent.Digest, empty.Digest);
        Assert.NotEqual(empty.Digest, literalNull.Digest);
        Assert.NotEqual(bom.Digest, literalNull.Digest);
        Assert.NotEqual(Make(null, 2).Digest, absent.Digest);
        Assert.Equal(absent.Digest, Make(null).Digest);

        foreach (var pair in new[] { (absent, false), (literalNull, true), (empty, true), (bom, true) })
        {
            var doc = Assert.Single(pair.Item1.Documents, x => x.Id == MortalOrdinaryLivingWorldAuditPacket.InventoryId);
            var rows = JsonNode.Parse(doc.Text)!["files"]!;
            Assert.Equal(pair.Item2, rows["submitted.living-report"]!["present"]!.GetValue<bool>());
            Assert.Equal("submitted", rows["submitted.living-report"]!["phase"]!.GetValue<string>());
            Assert.False(rows["readback.living-report"]!["present"]!.GetValue<bool>());
            Assert.Equal("canonical-readback", rows["readback.living-report"]!["phase"]!.GetValue<string>());
            Assert.Equal(pair.Item2, pair.Item1.Documents.Any(x => x.Id == "submitted.living-report"));
        }

        Assert.Equal("{ \"locations\": [] }", Assert.Single(absent.Documents, x => x.Id == "original.map").Text);
        Assert.Equal("null", Assert.Single(literalNull.Documents, x => x.Id == "submitted.living-report").Text);
        Assert.Equal(MortalTurnAuditVerdict.Pass, Reply(absent).Verdict);
        Assert.Equal(MortalTurnAuditVerdict.Pass, Reply(literalNull).Verdict);
        Assert.Equal(MortalTurnAuditVerdict.Invalid, Reply(empty).Verdict);
        Assert.Equal(MortalTurnAuditVerdict.Invalid, Reply(absent, includeInventory: false).Verdict);
    }

    [Fact]
    public void PagedHistoryModeDoesNotSerializeEntireCanonicalHistory()
    {
        var longNote = new string('z', 100000);
        var prior = Bytes("{\"schemaVersion\":2,\"entries\":[{\"turn\":41,\"note\":\"" + longNote + "\"}]}");
        var next = Bytes("{\"schemaVersion\":2,\"entries\":[{\"turn\":41,\"note\":\"" + longNote + "\"},{\"turn\":42,\"report\":{\"result\":7}}]}");
        var slice = new MortalOrdinaryLivingWorldAuditSlice("generation", "snapshot",
            new("s", "request", 42, 480, 485, 480, 480, 240, 1440),
            Bytes("{}"), Bytes("{}"), Bytes("{}"), Bytes("{}"), prior, next, null, null,
            OriginalHistoryRecordCount: 1, CandidateHistoryRecordCount: 2);
        var prose = new[] { new MortalTurnAuditDocument("rendered", "narrative", "output", "Событие произошло.") };
        var packet = MortalOrdinaryLivingWorldAuditPacket.Create(slice, 1, prose, pagedHistory: true);
        Assert.DoesNotContain(longNote, packet.InputJson);
        Assert.DoesNotContain(packet.Documents, d => d.Id.EndsWith(".history"));
        Assert.Equal(2, JsonNode.Parse(packet.InputJson)!["schemaVersion"]!.GetValue<int>());
        Assert.Equal(new[] { "original.history", "readback.history" }, packet.HistorySources.Select(s => s.Descriptor.Section));
        var original = packet.HistorySources[0];
        var candidate = packet.HistorySources[1];
        Assert.Equal(prior, original.Bytes);
        Assert.Equal(next, candidate.Bytes);
        Assert.Equal(prior.Length, original.Descriptor.SourceBytes);
        Assert.Equal(0, original.Descriptor.RequiredOrdinal);
        Assert.Equal(1, candidate.Descriptor.RequiredOrdinal);
        Assert.Equal(ReviewerBridgeWire.Sha(next.ToArray()), candidate.Descriptor.SourceSHA256);
        Assert.Equal(MortalTurnAuditVerdict.Pass, Reply(packet).Verdict);
        Assert.Equal(MortalTurnAuditVerdict.Pass, Cite("/entries/1/report/result", 7).Verdict);
        Assert.Equal(MortalTurnAuditVerdict.Invalid, Cite("/entries/1/report/result", 8).Verdict);
        Assert.Equal(MortalTurnAuditVerdict.Invalid, Cite("/entries/01/report/result", 7).Verdict);
        Assert.Equal(MortalTurnAuditVerdict.Invalid, Cite("/entries", 7).Verdict);
        Assert.Equal(MortalTurnAuditVerdict.Invalid, Cite("/entries/2/report/result", 7).Verdict);
        var malformed = System.Text.Json.JsonSerializer.Serialize(new
        {
            schemaVersion = 1, packetDigest = packet.Digest, verdict = "pass",
            reviewedDocuments = packet.Documents.Select(d => d.Id).Concat(packet.HistorySources.Select(x => x.Descriptor.Section)),
            findings = new[] { new { direction = "narrativeToState" } }
        });
        Assert.Equal(MortalTurnAuditVerdict.Invalid, MortalTurnAuditContract.Validate(packet, malformed).Verdict);
        var legacy = MortalOrdinaryLivingWorldAuditPacket.Create(slice, 1, prose);
        Assert.Contains(longNote, legacy.InputJson);
        Assert.Empty(legacy.HistorySources);
        Assert.Throws<ArgumentException>(() => MortalOrdinaryLivingWorldAuditPacket.Create(
            slice with { OriginalHistoryRecordCount = null }, 1, prose, pagedHistory: true));

        MortalTurnAuditResult Cite(string pointer, int value)
        {
            var finding = new { direction = "narrativeToState", quoteDocumentId = "rendered", quote = "Событие произошло.",
                assessment = "supported", reason = "report evidence", evidence = new[] {
                    new { documentId = "readback.history", pointer, value } } };
            return MortalTurnAuditContract.Validate(packet, System.Text.Json.JsonSerializer.Serialize(new
            {
                schemaVersion = 1, packetDigest = packet.Digest, verdict = "pass",
                reviewedDocuments = packet.Documents.Select(d => d.Id).Concat(packet.HistorySources.Select(x => x.Descriptor.Section)),
                findings = new[] { finding }
            }));
        }
    }

    [Theory]
    [InlineData(MortalLocationMaterializationContract.CurrentLocationPath, "current-location")]
    [InlineData(StorageTransportMoveService.VehiclesPath, "vehicles")]
    [InlineData(MortalStorageAccessProjection.StatePath, "storage-access")]
    public void CurrentLocationEvidenceDistinguishesExactOriginalCandidateAndUnobserved(string path, string suffix)
    {
        var original = Bytes("{\"locationId\":\"origin\"}");
        var candidate = Bytes("{\"locationId\":\"destination\"}");
        var slice = new MortalOrdinaryLivingWorldAuditSlice("generation", "snapshot",
            new("s", "request", 42, 480, 485, 480, 480, 240, 1440),
            Bytes("{}"), Bytes("{}"), Bytes("{\"currentTimeInMinutes\":480}"),
            Bytes("{\"currentTimeInMinutes\":485}"), null, null, null, null);
        var prose = new[] { new MortalTurnAuditDocument("narrative", "narrative",
            "output/narrative_response.json#/response", "Вы пришли в новое место.") };
        var missing = MortalOrdinaryLivingWorldAuditPacket.Create(slice, 1, prose);
        var complete = MortalOrdinaryLivingWorldAuditPacket.Create(slice with
        {
            DomainImages = [new OrdinaryAuditDomainImage(path, original, candidate)]
        }, 1, prose);
        Assert.NotEqual(missing.Digest, complete.Digest);
        Assert.DoesNotContain(missing.Documents, d => d.Id == "original." + suffix);
        Assert.Equal("{\"locationId\":\"origin\"}", Assert.Single(complete.Documents, d => d.Id == "original." + suffix).Text);
        Assert.Equal("{\"locationId\":\"destination\"}", Assert.Single(complete.Documents, d => d.Id == "readback." + suffix).Text);
        var missingInventory = JsonNode.Parse(Assert.Single(missing.Documents, d => d.Id == MortalOrdinaryLivingWorldAuditPacket.InventoryId).Text)!;
        var completeInventory = JsonNode.Parse(Assert.Single(complete.Documents, d => d.Id == MortalOrdinaryLivingWorldAuditPacket.InventoryId).Text)!;
        Assert.Contains(path, missingInventory["unobservedPaths"]!.AsArray().Select(v => v!.GetValue<string>()));
        Assert.DoesNotContain(path, completeInventory["unobservedPaths"]!.AsArray().Select(v => v!.GetValue<string>()));
        Assert.True(completeInventory["files"]!["original." + suffix]!["present"]!.GetValue<bool>());
        Assert.True(completeInventory["files"]!["readback." + suffix]!["present"]!.GetValue<bool>());
        var absent = MortalOrdinaryLivingWorldAuditPacket.Create(slice with
        {
            DomainImages = [new OrdinaryAuditDomainImage(path, null, candidate)]
        }, 1, prose);
        var absentInventory = JsonNode.Parse(Assert.Single(absent.Documents, d => d.Id == MortalOrdinaryLivingWorldAuditPacket.InventoryId).Text)!;
        Assert.DoesNotContain(path, absentInventory["unobservedPaths"]!.AsArray().Select(v => v!.GetValue<string>()));
        Assert.False(absentInventory["files"]!["original." + suffix]!["present"]!.GetValue<bool>());
        Assert.DoesNotContain(absent.Documents, d => d.Id == "original." + suffix);
        Assert.NotEqual(missing.Digest, absent.Digest);
        Assert.Equal(MortalTurnAuditVerdict.Pass, Reply(complete).Verdict);
        Assert.Equal(MortalTurnAuditVerdict.Pass, Reply(absent).Verdict);
    }

    private static MortalTurnAuditResult Reply(MortalTurnAuditPacket packet, bool includeInventory = true)
    {
        var result = new JsonObject
        {
            ["schemaVersion"] = 1, ["packetDigest"] = packet.Digest, ["verdict"] = "pass",
            ["reviewedDocuments"] = new JsonArray(packet.Documents
                .Where(x => includeInventory || x.Id != MortalOrdinaryLivingWorldAuditPacket.InventoryId)
                .Select(x => x.Id).Concat(packet.HistorySources.Select(x => x.Descriptor.Section))
                .Select(x => (JsonNode?)JsonValue.Create(x)).ToArray()),
            ["findings"] = new JsonArray()
        };
        return MortalTurnAuditContract.Validate(packet, result.ToJsonString());
    }
}
