using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using BookOfEternityClient.Services;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class MortalItemJournalOwnerStreamProjectionTests
{
    private const string Journal = MortalItemCompanionOwnerStreamProjection.JournalPath;

    [Theory]
    [InlineData("""{"entries":[{"itemId":"book_1","journalEntries":["Plain text",{"description":"Page","sourceItemId":"book_2"}]},null,false]}""")]
    [InlineData("""{"equippedItems":{"mainHand":"book_1","nested":["book_2",["book_3"],{"ordinary":"ignored","itemId":"book_4"}]},"equipmentSlots":"book_5"}""")]
    [InlineData("""{"itemIds":["book_a",{"itemRef":"nested"},"BOOK_A",["ignored"],null,123],"ordinary":["words",{"ITEMID":"book_b"}]}""")]
    [InlineData("""{"itemId":"A","sourceItemID":"a","equippedItems":{"slot":" A "},"unknown":{"unrelated":"B","text":null,"count":42}}""")]
    [InlineData("""{"\u0069temId":"book_1","sourceItemIds":["escaped\u005fref"],"journalEntries":["note",true,false,{},[],null]}""")]
    [InlineData("{}")]
    public void ProjectionPreservesExistingReferenceOrderPathsFindingsAndVisitShape(string original)
    {
        var bytes = Encoding.UTF8.GetBytes(original);
        using var input = new MemoryStream(bytes);
        var result = MortalItemCompanionOwnerStreamProjection.Read(input, bytes.Length, Journal);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(bytes)), result.Sha256);
        Assert.Equal(bytes.Length, input.Position);
        var expected = Build(original);
        var actual = Build(result.Json);
        Assert.Equal(expected.ByCompanionReference.Keys.OrderBy(key => key, StringComparer.Ordinal),
            actual.ByCompanionReference.Keys.OrderBy(key => key, StringComparer.Ordinal));
        foreach (var key in expected.ByCompanionReference.Keys)
            Assert.Equal(expected.ByCompanionReference[key].ToArray(), actual.ByCompanionReference[key].ToArray());
        Assert.Equal(expected.Issues.ToArray(), actual.Issues.ToArray());
        Assert.Equal(expected.Metrics, actual.Metrics);
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("""{"entries":[],"entries":[]}""")]
    [InlineData("""{"ignored":{"duplicate":"one","duplicate":"two"}}""")]
    [InlineData("""{"ignored":{"itemId":"first","\u0069temId":"second"}}""")]
    [InlineData("""{"entries":[{"journalEntries":["not finished"]}""")]
    [InlineData("""{"entries":[]} {}""")]
    public void MalformedOrDuplicateSourceNeverAcquiresFingerprint(string original)
    {
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(original));
        var result = MortalItemCompanionOwnerStreamProjection.Read(input, input.Length, Journal);
        Assert.Null(result.Sha256);
        Assert.Equal("!", result.Json);
    }

    [Fact]
    public void LargeNarrativeWithBomIsNotRetainedButFullOriginalHashAndReferencesSurvive()
    {
        var text = new string('Ж', 200_000);
        var original = "{\"entries\":[{\"itemId\":\"book_1\",\"journalEntries\":[\"" + text + "\",{\"sourceItemId\":\"book_2\"}]}]}";
        var bytes = new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes(original)).ToArray();
        using var input = new MemoryStream(bytes);
        var result = MortalItemCompanionOwnerStreamProjection.Read(input, bytes.LongLength, Journal);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(bytes)), result.Sha256);
        Assert.Equal(bytes.LongLength, input.Position);
        Assert.DoesNotContain(text, result.Json);
        Assert.Equal(Build(original).ByCompanionReference.Keys.ToArray(), Build(result.Json).ByCompanionReference.Keys.ToArray());
    }

    [Fact]
    public void InvalidUtf8InUnselectedNarrativeIsRefused()
    {
        var bytes = Encoding.UTF8.GetBytes("""{"entries":[{"itemId":"book","journalEntries":["good"]}]}""");
        var index = Array.IndexOf(bytes, (byte)'g');
        bytes[index] = 0xff;
        using var input = new MemoryStream(bytes);
        Assert.Throws<InvalidDataException>(() => MortalItemCompanionOwnerStreamProjection.Read(input, bytes.LongLength, Journal));
    }

    private static MortalItemCarrierCatalog Build(string json) =>
        MortalItemCarrierCatalog.Build(new MortalItemCarrierCatalogInput(null, null, null, null, null,
            new Dictionary<string, JsonObject>(StringComparer.Ordinal)
            {
                [Journal] = JsonNode.Parse(json)!.AsObject()
            }));
}
