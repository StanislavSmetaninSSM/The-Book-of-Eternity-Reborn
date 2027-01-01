using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using BookOfEternityClient.Services;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class MortalItemCompanionOwnerStreamProjectionTests
{
    private const string Bonds = "game_state/inventory/item_bonds.json";
    private const string Text = "game_state/inventory/item_text_updates.json";
    private const string Recipes = "game_state/inventory/recipes.json";
    private const string Quest = QuestRewardAuthority.QuestHistoryPath;

    [Theory]
    [InlineData(Bonds, """{"entries":[{"itemId":"kept","status":"HistoricalOnly","ownerBondLevelCurrent":1,"fateCards":[{"description":"Words","sourceItemId":"nested"}]}]}""", "kept", null)]
    [InlineData(Text, """{"entries":[{"itemId":"kept","textContent":["Words","Story"],"status":"HistoricalOnly","sourceItemIds":["nested",["not-a-reference"]]}]}""", "kept", "not-a-reference")]
    [InlineData(Recipes, """{"recipes":[{"resultItemId":"kept","description":"Words","ingredients":[{"itemId":"nested"}],"equipmentSlots":{"slot":"nested"}}]}""", "kept", null)]
    [InlineData(Quest, """{"questRewards":[{"itemsReceived":[{"itemId":"gone","Status":"HistoricalOnly","status":"Available"},{"itemId":"kept","status":"Available","Status":"HistoricalOnly"}]}]}""", "kept", "gone")]
    [InlineData(Quest, """{"questRewards":[{"itemsReceived":[{"itemId":"gone","availabilityStatus":" prior-incarnation ","nested":{"itemId":"also-gone"}},{"itemId":"kept","status":123}]}]}""", "kept", "also-gone")]
    [InlineData(Quest, """{"arbitrary":{"nested":[{"authorityState":"No Longer Available","sourceItemId":"gone"},{"itemId":"kept","availability":{"status":"available"}}]}}""", "kept", "gone")]
    [InlineData(Quest, """{"questRewards":[{"itemsReceived":[{"itemId":"kept","AuthorityStatus":null,"authorityStatus":"historical"},{"itemId":"gone","availability":"SOLD","authorityStatus":"Available"}]}]}""", "kept", "gone")]
    [InlineData(Quest, """{"questRewards":[{"itemIds":["kept",{"status":"lost","itemId":"gone"}],"status":"current"}],"description":"Words"}""", "kept", "gone")]
    [InlineData(Quest, """{"first":{"\u0073tatus":"consumed","itemId":"gone"},"second":{"state":true,"itemId":"kept"}}""", "kept", "gone")]
    public void CompanionProjectionRetainsExactExistingScannerResults(string path, string json,
        string present, string? absent)
    {
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(json));
        var result = MortalItemCompanionOwnerStreamProjection.Read(input, input.Length, path);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(input.ToArray())), result.Sha256);
        Assert.Equal(input.Length, input.Position);
        var expected = Build(path, json);
        var actual = Build(path, result.Json);
        Assert.Contains(present, actual.ByCompanionReference.Keys);
        if (absent != null) Assert.DoesNotContain(absent, actual.ByCompanionReference.Keys);
        Assert.Equal(expected.ByCompanionReference.Keys.OrderBy(key => key, StringComparer.Ordinal),
            actual.ByCompanionReference.Keys.OrderBy(key => key, StringComparer.Ordinal));
        foreach (var key in expected.ByCompanionReference.Keys)
            Assert.Equal(expected.ByCompanionReference[key].ToArray(), actual.ByCompanionReference[key].ToArray());
        Assert.Equal(expected.Issues.ToArray(), actual.Issues.ToArray());
        Assert.Equal(expected.Metrics, actual.Metrics);
    }

    [Theory]
    [InlineData(Bonds)]
    [InlineData(Text)]
    [InlineData(Recipes)]
    [InlineData(Quest)]
    public void DuplicateNestedPropertyAndInvalidUtf8NeverAcquireFingerprint(string path)
    {
        using var duplicate = new MemoryStream(Encoding.UTF8.GetBytes(
            """{"ignored":{"description":"first","\u0064escription":"second"}}"""));
        Assert.Null(MortalItemCompanionOwnerStreamProjection.Read(duplicate, duplicate.Length, path).Sha256);
        var malformed = Encoding.UTF8.GetBytes("""{"ignored":"invalid"}""");
        malformed[Array.IndexOf(malformed, (byte)'v')] = 0xff;
        using var input = new MemoryStream(malformed);
        Assert.Throws<InvalidDataException>(() => MortalItemCompanionOwnerStreamProjection.Read(input, input.Length, path));
    }

    private static MortalItemCarrierCatalog Build(string path, string json) =>
        MortalItemCarrierCatalog.Build(new MortalItemCarrierCatalogInput(null, null, null, null, null,
            new Dictionary<string, JsonObject>(StringComparer.Ordinal)
            {
                [path] = JsonNode.Parse(json)!.AsObject()
            }));
}
