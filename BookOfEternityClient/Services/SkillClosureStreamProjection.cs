using System.Text;
using System.Text.Json;
using BookOfEternityClient.Core;

namespace BookOfEternityClient.Services;

/// <summary>
/// Selects exactly the DATA consulted by existing canonical player skill
/// closure admission. Original rows and ignored fields remain in the
/// archive; application validation of full skill profiles is separate.
/// Exact last-property lookup and shape semantics match JsonDocument.
/// </summary>
internal static class SkillClosureStreamProjection
{
    private static readonly string[] ActiveFields = ["skillName"];
    private static readonly string[] MasteryFields =
        ["skillName", "newMasteryLevel", "newCurrentMasteryProgress",
            "newMasteryProgressNeeded", "masteryLeveledUp"];

    internal sealed record Result(string Json, long Length, string? Sha256);

    internal static Result Read(Stream source, long length, bool mastery)
    {
        var name = mastery ? "Canonical skill mastery" : "Canonical active skills";
        var collection = mastery ? "skillMasteryChanges" : "activeSkillChanges";
        var fields = mastery ? MasteryFields : ActiveFields;
        try
        {
            using var reader = new CanonicalArchiveJsonReader(source, length, name);
            if (!reader.ReadToken(out var first, out _))
                return Invalid(length);
            if (first != JsonTokenType.StartObject)
            {
                reader.SkipRemainingValue(first);
                if (reader.ReadToken(out _, out _)) return Invalid(length);
                return new(ShapeLiteral(first), length, reader.CompletedSha256());
            }

            string? projected = null;
            while (true)
            {
                var token = reader.ReadRequired(out var property);
                if (token == JsonTokenType.EndObject) break;
                if (token != JsonTokenType.PropertyName || property is null)
                    throw new JsonException("Skill closure root is not a JSON property envelope.");
                var valueType = reader.PeekRequired();
                if (property != collection)
                {
                    reader.SkipRemainingValue(reader.ReadRequired(out _));
                    continue;
                }

                // JsonElement.TryGetProperty uses the LAST exact occurrence.
                // Every source value is still fully read for syntax/UTF8.
                // Reset only projected data for this exact collection.
                if (valueType != JsonTokenType.StartArray)
                {
                    reader.SkipRemainingValue(reader.ReadRequired(out _));
                    projected = ShapeLiteral(valueType);
                    continue;
                }
                reader.ReadRequired(out _);
                using var projection = new MemoryStream();
                using (var writer = new Utf8JsonWriter(projection))
                {
                    writer.WriteStartArray();
                    while (reader.ReadArrayElement() is { } row)
                    {
                        using (row)
                        {
                            var element = row.RootElement;
                            if (element.ValueKind != JsonValueKind.Object)
                            {
                                writer.WriteRawValue(ShapeLiteral(element.ValueKind));
                                continue;
                            }
                            writer.WriteStartObject();
                            foreach (var field in fields)
                            {
                                if (!element.TryGetProperty(field, out var selected)) continue;
                                writer.WritePropertyName(field);
                                selected.WriteTo(writer);
                            }
                            writer.WriteEndObject();
                        }
                    }
                    writer.WriteEndArray();
                }
                projected = Encoding.UTF8.GetString(projection.GetBuffer().AsSpan(0, checked((int)projection.Length)));
            }
            if (reader.ReadToken(out _, out _)) return Invalid(length);
            return new(projected == null ? "{}" : "{\"" + collection + "\":" + projected + "}",
                length, reader.CompletedSha256());
        }
        catch (JsonException)
        {
            // Existing closure parser owns the indexed invalid_json_file
            // diagnostic. No valid fingerprint is available from this source.
            return Invalid(length);
        }
        catch (DecoderFallbackException exception)
        {
            throw new InvalidDataException($"{name} is not valid UTF-8.", exception);
        }
    }

    private static Result Invalid(long length) => new("!", length, null);

    private static string ShapeLiteral(JsonTokenType type) => type switch
    {
        JsonTokenType.StartObject => "{}",
        JsonTokenType.StartArray => "[]",
        JsonTokenType.String => "\"\"",
        JsonTokenType.Number => "0",
        JsonTokenType.True => "true",
        JsonTokenType.False => "false",
        JsonTokenType.Null => "null",
        _ => throw new JsonException("Invalid skill-closure source value.")
    };

    private static string ShapeLiteral(JsonValueKind type) => type switch
    {
        JsonValueKind.Object => "{}",
        JsonValueKind.Array => "[]",
        JsonValueKind.String => "\"\"",
        JsonValueKind.Number => "0",
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Null => "null",
        _ => throw new JsonException("Invalid skill-closure source value.")
    };

    internal static async Task<Result?> ReadOrdinaryAsync(FileSystemManager fs,
        FileSystemManager.CanonicalWriteLease lease, string path, bool mastery)
    {
        var owner = await fs.OpenOrdinaryReadFileAsync(lease, path,
            retryTransientOpen: true, waitForExactSharing: true);
        if (owner == null) return null;
        await using (owner)
        {
            try
            {
                var result = Read(owner.Stream, owner.Length, mastery);
                if (result.Sha256 != null) owner.Complete();
                else owner.Abandon();
                return result;
            }
            catch
            {
                owner.Abandon();
                throw;
            }
        }
    }
}
