using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BookOfEternityClient.Core;

namespace BookOfEternityClient.Services;

/// <summary>
/// Selects the source DATA consumed by the existing standalone item journal
/// companion reference scanner, never the actual canonical journal or text
/// used by full gameplay validators. Preserve the shape and ordering that
/// determine original reference paths and existing identity diagnostics.
/// </summary>
internal static class MortalItemJournalOwnerStreamProjection
{
    internal const string Path = "game_state/npcs/item_journals.json";
    internal sealed record Result(string Json, long Length, string? Sha256);

    internal static Result Read(Stream source, long length)
    {
        try
        {
            using var reader = new CanonicalArchiveJsonReader(source, length, "Canonical item journal owner");
            var root = reader.ReadRequired(out var text);
            if (root != JsonTokenType.StartObject)
                return Invalid(length);
            var projection = ReadValue(reader, root, text, preserveString: false, valuesAreReferences: false,
                preserveArrayStrings: false);
            if (reader.ReadToken(out _, out _))
                return Invalid(length);
            return new(projection!.ToJsonString(), length, reader.CompletedSha256());
        }
        catch (JsonException)
        {
            // Existing strict owner composer emits the canonical invalid-root
            // diagnostic for malformed, non-object or duplicate-property input.
            return Invalid(length);
        }
        catch (DecoderFallbackException failure)
        {
            throw new InvalidDataException($"Canonical resource state '{Path}' is not valid UTF-8.", failure);
        }
    }

    private static JsonNode? ReadValue(CanonicalArchiveJsonReader reader, JsonTokenType token, string? text,
        bool preserveString, bool valuesAreReferences, bool preserveArrayStrings)
    {
        switch (token)
        {
            case JsonTokenType.StartObject:
                var obj = new JsonObject();
                var seen = new HashSet<string>(StringComparer.Ordinal);
                while (true)
                {
                    var keyToken = reader.ReadRequired(out var key);
                    if (keyToken == JsonTokenType.EndObject) return obj;
                    if (keyToken != JsonTokenType.PropertyName || key is null || !seen.Add(key))
                        throw new JsonException("Invalid or duplicate canonical item journal owner property.");
                    var childMap = MortalItemCarrierCatalog.IsCompanionReferenceMapProperty(key);
                    var childDirect = MortalItemCarrierCatalog.IsDirectCompanionReferenceProperty(key);
                    var childArray = MortalItemCarrierCatalog.IsCompanionReferenceArrayProperty(key);
                    bool keep = valuesAreReferences || childDirect || childMap;
                    var valueToken = reader.ReadRequired(out var valueText, includeStringValue: keep);
                    obj.Add(key, ReadValue(reader, valueToken, valueText, preserveString: keep,
                        valuesAreReferences: childMap, preserveArrayStrings: childArray));
                }
            case JsonTokenType.StartArray:
                var arr = new JsonArray();
                bool keepArrayValue = preserveArrayStrings || valuesAreReferences;
                while (true)
                {
                    var valueToken = reader.ReadRequired(out var valueText, includeStringValue: keepArrayValue);
                    if (valueToken == JsonTokenType.EndArray) return arr;
                    arr.Add(ReadValue(reader, valueToken, valueText, preserveString: keepArrayValue,
                        valuesAreReferences: valuesAreReferences, preserveArrayStrings: false));
                }
            case JsonTokenType.String when preserveString || valuesAreReferences:
                return JsonValue.Create(text);
            case JsonTokenType.Null:
                return null;
            case JsonTokenType.String:
            case JsonTokenType.Number:
            case JsonTokenType.True:
            case JsonTokenType.False:
                // Non-reference scalar contents cannot affect this scanner;
                // retain the nonnull value node and path without retaining text.
                return JsonValue.Create(false);
            default:
                throw new JsonException("Invalid item journal owner value.");
        }
    }

    private static Result Invalid(long length) => new("!", length, null);

    internal static async Task<Result?> ReadOrdinaryAsync(FileSystemManager files,
        FileSystemManager.CanonicalWriteLease lease, string path)
    {
        var owner = await files.OpenOrdinaryReadFileAsync(lease, path,
            retryTransientOpen: true, waitForExactSharing: true);
        if (owner == null) return null;
        await using (owner)
        {
            try
            {
                var result = Read(owner.Stream, owner.Length);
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
