using System.Security.Cryptography;
using System.Text;
using BookOfEternityClient.Services;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed class SkillClosureStreamProjectionTests
{
    private const string Skill = """{"activeSkillChanges":[{"skillName":"Fireball"}]}""";
    private const string Mastery = """{"skillMasteryChanges":[{"skillName":"Fireball","newMasteryLevel":2,"newCurrentMasteryProgress":7,"newMasteryProgressNeeded":100,"masteryLeveledUp":false}]}""";

    public static IEnumerable<object?[]> Cases()
    {
        yield return [null, null];
        yield return [Skill, Mastery];
        yield return [null, Mastery];
        yield return [Skill, null];
        yield return ["bad", "{}"];
        yield return [Skill, "bad"];
        yield return ["[]", "{}"];
        yield return ["null", "[]"];
        yield return ["{\"activeSkillChanges\":null}", "{}"];
        yield return ["{}", "{\"skillMasteryChanges\":null}"];
        yield return ["{\"activeSkillChanges\":[null,42,\"bad\",[]]}", Mastery];
        yield return [Skill, "{\"skillMasteryChanges\":[null,false,42]}"];
        yield return [Skill, Mastery.Replace("Fireball", "fireball")];
        yield return [Skill, Mastery.Replace("Fireball", "Firеball")];
        yield return [Skill, Mastery.Replace("\"newMasteryLevel\":2", "\"newMasteryLevel\":0")];
        yield return [Skill, Mastery.Replace("\"newMasteryLevel\":2", "\"newMasteryLevel\":2.1")];
        yield return [Skill, Mastery.Replace("\"newMasteryLevel\":2", "\"newMasteryLevel\":\"2\"")];
        yield return [Skill, Mastery.Replace("\"masteryLeveledUp\":false", "\"masteryLeveledUp\":1")];
        yield return [Skill, Mastery.Replace("\"Fireball\"", "\"Fireball\",\"skillName\":\"other\"")];
        yield return ["{\"activeSkillChanges\":42,\"activeSkillChanges\":[{\"skillName\":\"Fireball\"}]}", Mastery];
        yield return ["{\"activeSkillChanges\":[{\"skillName\":\"Fireball\"}],\"activeSkillChanges\":42}", Mastery];
        yield return ["{\"activeSkillChanges\":[{\"skillName\":\"Wrong\",\"skillName\":\"Fireball\"}]}", Mastery];
        yield return [Skill, Mastery.Replace("\"skillMasteryChanges\":", "\"skillMasteryChanges\":{},\"skillMasteryChanges\":")];
        yield return [Skill, Mastery[..^1] + ",\"ignored\":[3,]}"];
        yield return [Skill + " {}", Mastery];
        yield return [Skill.Replace("Fireball", "  Fireball  "), Mastery];
        yield return [Skill.Replace("skillName", "skillＮame"), Mastery];
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void SelectedClosureHasExactlyTheOriginalFindings(string? active, string? mastery)
    {
        Assert.Equal(Findings(active,mastery), Findings(Project(active,false), Project(mastery,true)));
    }

    [Fact]
    public void LargeIgnoredValueIsReadToEofWithOriginalFingerprint()
    {
        var ignored = new string('а', 100_000);
        var active = Skill[..^1] + ",\"unrelated\":[{\"value\":\"" + ignored + "\"}]}";
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(active)).ToArray();
        // Encoding.UTF8 emits a BOM; ensure the original transport is checked regardless.
        using var input = new MemoryStream(bytes);
        var result = SkillClosureStreamProjection.Read(input, bytes.LongLength, false);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(bytes)), result.Sha256);
        Assert.Equal(bytes.LongLength, input.Position);
        Assert.DoesNotContain(ignored, result.Json);
        Assert.Equal(Findings(active, Mastery), Findings(result.Json, Mastery));
    }

    [Fact]
    public void InvalidUtf8InIgnoredValueDoesNotAcquireACompleteFingerprint()
    {
        var source = Encoding.UTF8.GetBytes(Skill[..^1] + ",\"ignored\":\"bad\"}");
        source[^5] = 0xff;
        using var stream = new MemoryStream(source);
        Assert.Throws<InvalidDataException>(() => SkillClosureStreamProjection.Read(stream, source.LongLength, false));
    }

    private static string? Project(string? value, bool mastery)
    {
        if (value == null) return null;
        var bytes = Encoding.UTF8.GetBytes(value);
        using var stream = new MemoryStream(bytes);
        var result = SkillClosureStreamProjection.Read(stream, bytes.LongLength, mastery);
        if (result.Sha256 != null)
            Assert.Equal(Convert.ToHexString(SHA256.HashData(bytes)), result.Sha256);
        return result.Json;
    }

    private static object[] Findings(string? active, string? mastery) =>
        ValidationService.ValidateCanonicalPlayerSkillMastery(active, mastery)
            .Select(issue => (object)new {issue.Code, issue.FilePath, issue.Severity, issue.Actual, issue.Expected}).ToArray();
}
