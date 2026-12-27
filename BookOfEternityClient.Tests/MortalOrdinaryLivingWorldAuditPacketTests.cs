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
    public void CurrentLocationEvidenceDistinguishesExactOriginalCandidateAndUnobserved()
    {
        const string path = MortalLocationMaterializationContract.CurrentLocationPath;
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
        Assert.DoesNotContain(missing.Documents, d => d.Id == "original.current-location");
        Assert.Equal("{\"locationId\":\"origin\"}", Assert.Single(complete.Documents, d => d.Id == "original.current-location").Text);
        Assert.Equal("{\"locationId\":\"destination\"}", Assert.Single(complete.Documents, d => d.Id == "readback.current-location").Text);
        var missingInventory = JsonNode.Parse(Assert.Single(missing.Documents, d => d.Id == MortalOrdinaryLivingWorldAuditPacket.InventoryId).Text)!;
        var completeInventory = JsonNode.Parse(Assert.Single(complete.Documents, d => d.Id == MortalOrdinaryLivingWorldAuditPacket.InventoryId).Text)!;
        Assert.Contains(path, missingInventory["unobservedPaths"]!.AsArray().Select(v => v!.GetValue<string>()));
        Assert.DoesNotContain(path, completeInventory["unobservedPaths"]!.AsArray().Select(v => v!.GetValue<string>()));
        Assert.True(completeInventory["files"]!["original.current-location"]!["present"]!.GetValue<bool>());
        Assert.True(completeInventory["files"]!["readback.current-location"]!["present"]!.GetValue<bool>());
    }

    private static MortalTurnAuditResult Reply(MortalTurnAuditPacket packet, bool includeInventory = true)
    {
        var result = new JsonObject
        {
            ["schemaVersion"] = 1, ["packetDigest"] = packet.Digest, ["verdict"] = "pass",
            ["reviewedDocuments"] = new JsonArray(packet.Documents
                .Where(x => includeInventory || x.Id != MortalOrdinaryLivingWorldAuditPacket.InventoryId)
                .Select(x => (JsonNode?)JsonValue.Create(x.Id)).ToArray()),
            ["findings"] = new JsonArray()
        };
        return MortalTurnAuditContract.Validate(packet, result.ToJsonString());
    }
}
