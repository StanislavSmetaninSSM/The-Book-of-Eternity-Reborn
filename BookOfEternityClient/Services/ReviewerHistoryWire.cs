using System.Collections.Immutable;
using System.Text.Json;

namespace BookOfEternityClient.Services;

/// <summary>Fixed detached source DATA, not a path or owner admission.</summary>
internal sealed record ReviewerHistoryDescriptor(string Section, string SourceSHA256, long SourceBytes,
    int RecordCount, int? RequiredOrdinal)
{
    internal const string Format = "canonical-history-v2";
    internal string FileName => Section + ".json";
    internal object ToWire() => new { section = Section, sourceFormat = Format,
        sourceSHA256 = SourceSHA256, sourceBytes = SourceBytes, recordCount = RecordCount,
        requiredOrdinal = RequiredOrdinal };
}

/// <summary>Immutable attempt-local bytes and their already computed catalogue.</summary>
internal sealed record ReviewerHistorySource(ReviewerHistoryDescriptor Descriptor, ImmutableArray<byte> Bytes);

/// <summary>Closed compact descriptor schema shared by the original bridge and client.</summary>
internal static class ReviewerHistoryWire
{
    internal static IReadOnlyList<ReviewerHistoryDescriptor> ReadDescriptors(JsonElement packet)
    {
        if (packet.ValueKind != JsonValueKind.Object ||
            packet.EnumerateObject().Select(p => p.Name).Distinct(StringComparer.Ordinal).Count() != packet.EnumerateObject().Count() ||
            !packet.TryGetProperty("schemaVersion", out var schema) || schema.ValueKind != JsonValueKind.Number ||
            !schema.TryGetInt32(out var version))
            throw new InvalidDataException("Invalid detached reviewer packet version.");
        if (version == 1 && !packet.TryGetProperty("historySources", out _)) return [];
        if (version != 2 || !packet.TryGetProperty("historySources", out var sources) ||
            sources.ValueKind != JsonValueKind.Array || sources.GetArrayLength() is < 1 or > 2)
            throw new InvalidDataException("Invalid detached reviewer history catalogue.");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<ReviewerHistoryDescriptor>();
        foreach (var source in sources.EnumerateArray())
        {
            if (source.ValueKind != JsonValueKind.Object ||
                !source.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal).SequenceEqual(
                    new[] { "recordCount", "requiredOrdinal", "section", "sourceBytes", "sourceFormat", "sourceSHA256" },
                    StringComparer.Ordinal))
                throw new InvalidDataException("Invalid detached reviewer history descriptor shape.");
            var section = Text(source, "section");
            var digest = Text(source, "sourceSHA256");
            if (section is not ("original.history" or "readback.history") || !seen.Add(section) ||
                Text(source, "sourceFormat") != ReviewerHistoryDescriptor.Format ||
                !ReviewerBridgeWire.IsHex(digest, 64) ||
                source.GetProperty("sourceBytes").ValueKind != JsonValueKind.Number ||
                !source.GetProperty("sourceBytes").TryGetInt64(out var bytes) || bytes <= 0 ||
                source.GetProperty("recordCount").ValueKind != JsonValueKind.Number ||
                !source.GetProperty("recordCount").TryGetInt32(out var count) || count < 0)
                throw new InvalidDataException("Invalid detached reviewer history descriptor.");
            var required = source.GetProperty("requiredOrdinal");
            int? ordinal = null;
            if (required.ValueKind != JsonValueKind.Null)
            {
                if (required.ValueKind != JsonValueKind.Number ||
                    !required.TryGetInt32(out var number) || number < 0 || number >= count)
                    throw new InvalidDataException("Invalid required history ordinal.");
                ordinal = number;
            }
            result.Add(new(section, digest, bytes, count, ordinal));
        }
        return result.AsReadOnly();
    }

    private static string Text(JsonElement source, string key)
    {
        var value = source.GetProperty(key);
        return value.ValueKind == JsonValueKind.String ? value.GetString()! : throw new InvalidDataException("Invalid history text field.");
    }
}
