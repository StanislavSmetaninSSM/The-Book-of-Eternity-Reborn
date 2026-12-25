using System.Text.Json;
using System.Text.Json.Nodes;
using BookOfEternityClient.Services;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class MortalTurnAuditRelayProtocolTests
{
    private const string Assertion = "The crossing was destroyed.";
    private const string Candidate = """{"crossing":{"open":true,"supports":["north","south"]}}""";

    private static MortalTurnAuditPacket Packet(string prose = Assertion) =>
        new("fixture", "generation", "request", 42, 1,
        [
            new("before", "original", "world/map", Candidate),
            new("after", "candidate", "world/map", Candidate),
            new("story", "narrative", "output/text", prose)
        ]);

    private static JsonObject Reply(MortalTurnAuditPacket packet, string assessment = "contradicted") => new()
    {
        ["schemaVersion"] = 1, ["packetDigest"] = packet.Digest, ["verdict"] = "pass",
        ["reviewedDocuments"] = new JsonArray("before", "after", "story"),
        ["findings"] = new JsonArray(new JsonObject
        {
            ["direction"] = "narrativeToState", ["quoteDocumentId"] = "story",
            ["quote"] = packet.Documents.Single(x => x.Id == "story").Text,
            ["assessment"] = assessment, ["reason"] = "The canonical crossing remains open.",
            ["evidence"] = new JsonArray(
                new JsonObject { ["documentId"] = "after", ["pointer"] = "/crossing", ["value"] = JsonNode.Parse(Candidate)!["crossing"]!.DeepClone() },
                new JsonObject { ["documentId"] = "after", ["pointer"] = "/crossing/supports", ["value"] = new JsonArray("north", "south") },
                new JsonObject { ["documentId"] = "after", ["pointer"] = "/crossing/open", ["value"] = true })
        })
    };

    [Fact]
    public void GameReviewerHasNoHistoricalProviderRegistrationOrWireTransport()
    {
        var root=TestRepoPaths.RepoRoot;
        Assert.False(File.Exists(Path.Combine(root,"BookOfEternityClient/Services/MortalTurnAuditResponsesTransport.cs")));
        Assert.False(File.Exists(Path.Combine(root,"BookOfEternityClient/Services/MortalTurnAuditResponsesProtocol.cs")));
        foreach(var relative in new[]{"BookOfEternityClient/Configuration/OrdinaryConsoleAuditSession.cs","BookOfEternityClient/Core/GameEngine/GameEngine.OrdinaryLivingWorldAudit.cs","BookOfEternityClient/Services/MortalTurnAuditRelayTransport.cs"})
        {
            var source=File.ReadAllText(Path.Combine(root,relative));
            Assert.DoesNotContain("MortalTurnAuditResponsesTransport",source,StringComparison.Ordinal);
            Assert.DoesNotContain("api.openai.com",source,StringComparison.Ordinal);
            Assert.DoesNotContain("HttpClient",source,StringComparison.Ordinal);
        }
    }

    [Fact]
    public void RawContradictionRetainsExactNativeJsonEvidenceAndOverridesClaimedPass()
    {
        var packet=Packet();var result=MortalTurnAuditContract.Validate(packet,Reply(packet).ToJsonString());
        Assert.Equal(MortalTurnAuditVerdict.Fail,result.Verdict);Assert.Equal(packet.Digest,result.PacketDigest);
        var finding=Assert.Single(result.Findings);Assert.Equal(Assertion,finding.Quote);
        Assert.Equal(JsonValueKind.Object,finding.Evidence[0].Value.ValueKind);Assert.Equal(JsonValueKind.Array,finding.Evidence[1].Value.ValueKind);Assert.True(finding.Evidence[2].Value.GetBoolean());
    }
    [Fact]
    public void NonassertedControlPassesWithoutInventingAWorldChange()
    {
        var packet=Packet("Someone dreams of the crossing being destroyed.");var reply=Reply(packet,"nonasserted");reply["findings"]![0]!["evidence"]=new JsonArray();
        Assert.True(MortalTurnAuditContract.Validate(packet,reply.ToJsonString()).IsConsistent);
    }
    [Theory]
    [InlineData("wrong-digest")][InlineData("wrong-structured-value")][InlineData("malformed-json")][InlineData("extra-command")][InlineData("duplicate-verdict")][InlineData("missing-review")][InlineData("extra-review")][InlineData("second-verdict")]
    public void RawBindingOrShapeFailureHoldsWithoutPartialFindings(string fault)
    {
        var packet=Packet();var reply=Reply(packet);
        switch(fault)
        {
            case "wrong-digest":reply["packetDigest"]=Packet("Different attempt").Digest;break;
            case "wrong-structured-value":reply["findings"]![0]!["evidence"]![0]!["value"]=new JsonObject{["open"]=true};break;
            case "extra-command":reply["command"]="apply";break;
            case "missing-review":reply["reviewedDocuments"]!.AsArray().RemoveAt(0);break;
            case "extra-review":reply["reviewedDocuments"]!.AsArray().Add("unserved");break;
        }
        var raw=reply.ToJsonString();if(fault=="malformed-json")raw="not JSON";if(fault=="duplicate-verdict")raw=raw.Insert(1,"\"verdict\":\"pass\",");if(fault=="second-verdict")raw+=raw;
        var result=MortalTurnAuditContract.Validate(packet,raw);Assert.Equal(MortalTurnAuditVerdict.Invalid,result.Verdict);Assert.Null(result.PacketDigest);Assert.Empty(result.Findings);Assert.False(result.IsConsistent);
    }
}
