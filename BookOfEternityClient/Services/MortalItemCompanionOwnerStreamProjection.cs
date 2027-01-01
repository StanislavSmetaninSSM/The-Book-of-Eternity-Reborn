using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BookOfEternityClient.Core;

namespace BookOfEternityClient.Services;

/// <summary>
/// Selects the source DATA consumed by the existing standalone item
/// companion reference scanner, never the actual canonical journal, quest history or text
/// used by full gameplay validators. Preserve the shape and ordering that
/// determine original reference paths and existing identity diagnostics.
/// </summary>
internal static class MortalItemCompanionOwnerStreamProjection
{
    internal const string JournalPath = "game_state/npcs/item_journals.json";
    internal sealed record Result(string Json, long Length, string? Sha256);

    internal static Result Read(Stream source, long length, string canonicalPath)
    {
        if (!CanonicalResourceOwnerAuthorityComposer.MortalItemCompanionPaths.Contains(canonicalPath, StringComparer.Ordinal))
            throw new ArgumentException("Unsupported item companion source.", nameof(canonicalPath));
        bool preserveQuestStatuses = canonicalPath.Equals(QuestRewardAuthority.QuestHistoryPath, StringComparison.Ordinal);
        try
        {
            using var reader = new CanonicalArchiveJsonReader(source, length,
                canonicalPath.Equals(JournalPath, StringComparison.Ordinal) ? "Canonical item journal owner" :
                    $"Canonical item companion owner '{canonicalPath}'");
            var root = reader.ReadRequired(out var text);
            if (root != JsonTokenType.StartObject)
                return Invalid(length);
            var projection = ReadValue(reader, root, text, preserveString: false, valuesAreReferences: false,
                preserveArrayStrings: false, preserveQuestStatuses: preserveQuestStatuses);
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
            throw new InvalidDataException($"Canonical resource state '{canonicalPath}' is not valid UTF-8.", failure);
        }
    }

    private static JsonNode? ReadValue(CanonicalArchiveJsonReader reader, JsonTokenType token, string? text,
        bool preserveString, bool valuesAreReferences, bool preserveArrayStrings, bool preserveQuestStatuses)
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
                        throw new JsonException("Invalid or duplicate canonical item companion owner property.");
                    var childMap = MortalItemCarrierCatalog.IsCompanionReferenceMapProperty(key);
                    var childDirect = MortalItemCarrierCatalog.IsDirectCompanionReferenceProperty(key);
                    var childArray = MortalItemCarrierCatalog.IsCompanionReferenceArrayProperty(key);
                    // The original quest scanner decides which objects are unavailable,
                    // including case aliases and first-property order. Retain only its
                    // exact status-string inputs in this root, not its full history.
                    bool keep = valuesAreReferences || childDirect || childMap ||
                        (preserveQuestStatuses && QuestRewardAuthority.IsUnavailableStatusProperty(key));
                    var valueToken = reader.ReadRequired(out var valueText, includeStringValue: keep);
                    obj.Add(key, ReadValue(reader, valueToken, valueText, preserveString: keep,
                        valuesAreReferences: childMap, preserveArrayStrings: childArray,
                        preserveQuestStatuses: preserveQuestStatuses));
                }
            case JsonTokenType.StartArray:
                var arr = new JsonArray();
                bool keepArrayValue = preserveArrayStrings || valuesAreReferences;
                while (true)
                {
                    var valueToken = reader.ReadRequired(out var valueText, includeStringValue: keepArrayValue);
                    if (valueToken == JsonTokenType.EndArray) return arr;
                    arr.Add(ReadValue(reader, valueToken, valueText, preserveString: keepArrayValue,
                        valuesAreReferences: valuesAreReferences, preserveArrayStrings: false,
                        preserveQuestStatuses: preserveQuestStatuses));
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
                throw new JsonException("Invalid item companion owner value.");
        }
    }

    private static Result Invalid(long length) => new("!", length, null);

    internal static async Task<Result?> ReadOrdinaryAsync(FileSystemManager files,
        FileSystemManager.CanonicalWriteLease lease, string sourcePath, string canonicalPath)
    {
        var owner = await files.OpenOrdinaryReadFileAsync(lease, sourcePath,
            retryTransientOpen: true, waitForExactSharing: true);
        if (owner == null) return null;
        await using (owner)
        {
            try
            {
                var result = Read(owner.Stream, owner.Length, canonicalPath);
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
