using System.Collections.ObjectModel;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BookOfEternityClient.Services;

/// <summary>Immutable copied DATA, never a filesystem access capability.</summary>
internal sealed record MortalTurnAuditDocument(string Id, string Role, string Path, string Text);

/// <summary>
/// A complete attempt-local model input. Capture authentication and final fresh
/// ownership are responsibilities of the caller, not of a digest or model verdict.
/// </summary>
internal sealed class MortalTurnAuditPacket
{
    internal IReadOnlyList<MortalTurnAuditDocument> Documents { get; }
    internal IReadOnlyList<ReviewerHistorySource> HistorySources { get; }
    internal string InputJson { get; }
    internal string Digest { get; }

    internal MortalTurnAuditPacket(string session, string generation, string request, int turn, int attempt,
        IEnumerable<MortalTurnAuditDocument> documents, IEnumerable<ReviewerHistorySource>? historySources = null)
    {
        if (new[] { session, generation, request }.Any(string.IsNullOrWhiteSpace) || turn < 0 || attempt < 1)
            throw new ArgumentException("Audit requires an exact session, generation, request, turn and attempt.");
        ArgumentNullException.ThrowIfNull(documents);
        var copies = documents.OrderBy(d => d.Id, StringComparer.Ordinal).ToArray();
        if (copies.Length == 0 || copies.Select(d => d.Id).Distinct(StringComparer.Ordinal).Count() != copies.Length ||
            copies.Any(d => string.IsNullOrWhiteSpace(d.Id) || string.IsNullOrWhiteSpace(d.Path) || d.Text is null ||
                d.Role is not ("original" or "candidate" or "narrative" or "rules")) ||
            new[] { "original", "candidate", "narrative" }.Any(role => !copies.Any(d => d.Role == role)))
            throw new ArgumentException("Audit requires unique documents and original, candidate and narrative coverage.");
        // System.Text.Json replaces isolated UTF-16 surrogates. Reject them
        // before serialization so different original input cannot share a digest.
        var strictUtf8 = new UTF8Encoding(false, true);
        try
        {
            foreach (var text in new[] { session, generation, request }.Concat(
                copies.SelectMany(d => new[] { d.Id, d.Role, d.Path, d.Text })))
                _ = strictUtf8.GetByteCount(text);
        }
        catch (EncoderFallbackException error)
        {
            throw new ArgumentException("Audit input must be well-formed Unicode.", nameof(documents), error);
        }
        Documents = new ReadOnlyCollection<MortalTurnAuditDocument>(copies);
        // Ordered document identities make collection order irrelevant, but preserve
        // every text byte represented by the .NET string, role and source coordinate.
        var sources = (historySources ?? []).OrderBy(source => source.Descriptor.Section, StringComparer.Ordinal).ToArray();
        if (sources.Any(source => source.Bytes.IsDefault || source.Bytes.Length != source.Descriptor.SourceBytes ||
                copies.Any(document => document.Id == source.Descriptor.Section)))
            throw new ArgumentException("Invalid detached history source.", nameof(historySources));
        HistorySources = Array.AsReadOnly(sources);
        InputJson = sources.Length == 0 ? JsonSerializer.Serialize(new
        {
            schemaVersion = 1, session, generation, request, turn, attempt,
            documents = copies.Select(d => new { id = d.Id, role = d.Role, path = d.Path, text = d.Text })
        }) : JsonSerializer.Serialize(new
        {
            schemaVersion = 2, session, generation, request, turn, attempt,
            documents = copies.Select(d => new { id = d.Id, role = d.Role, path = d.Path, text = d.Text }),
            historySources = sources.Select(source => source.Descriptor.ToWire())
        });
        if (sources.Length != 0)
        {
            using var parsed = JsonDocument.Parse(InputJson);
            if (!ReviewerHistoryWire.ReadDescriptors(parsed.RootElement).SequenceEqual(sources.Select(source => source.Descriptor)))
                throw new ArgumentException("Invalid detached history catalogue.", nameof(historySources));
        }
        Digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(InputJson))).ToLowerInvariant();
    }
}

/// <summary>Semantic consistency DATA only; never permission to publish or mutate.</summary>
internal enum MortalTurnAuditVerdict { Invalid, Pass, Fail, Uncertain }
internal enum MortalTurnAuditDirection { NarrativeToState, StateToNarrative }
internal enum MortalTurnAuditAssessment { Supported, Nonasserted, Missing, Contradicted, Uncertain }
internal sealed record MortalTurnAuditEvidence(string DocumentId, string Pointer, JsonElement Value);
internal sealed record MortalTurnAuditFinding(MortalTurnAuditDirection Direction,
    string QuoteDocumentId, string Quote, MortalTurnAuditAssessment Assessment,
    string Reason, IReadOnlyList<MortalTurnAuditEvidence> Evidence);
internal sealed record MortalTurnAuditResult(
    MortalTurnAuditVerdict Verdict, string? PacketDigest,
    IReadOnlyList<MortalTurnAuditFinding> Findings, string Error)
{
    internal bool IsConsistent => Verdict == MortalTurnAuditVerdict.Pass;
}

internal static class MortalTurnAuditContract
{
    internal static MortalTurnAuditResult Validate(MortalTurnAuditPacket packet, string response)
    {
        try
        {
            using var parsed = JsonDocument.Parse(response);
            var root = parsed.RootElement;
            NoDuplicates(root);
            Shape(root, "schemaVersion", "packetDigest", "verdict", "reviewedDocuments", "findings");
            if (root.GetProperty("schemaVersion").GetInt32() != 1 ||
                Text(root, "packetDigest") != packet.Digest)
                return Hold("Audit response belongs to a different packet or protocol.");
            var verdict = Text(root, "verdict");
            if (verdict is not ("pass" or "fail" or "uncertain"))
                return Hold("Unknown audit verdict.");
            var reviewed = root.GetProperty("reviewedDocuments").EnumerateArray().Select(x => x.GetString()).ToArray();
            var expectedIds = packet.Documents.Select(d => d.Id).Concat(packet.HistorySources.Select(s => s.Descriptor.Section)).ToArray();
            if (reviewed.Length != expectedIds.Length ||
                reviewed.Distinct(StringComparer.Ordinal).Count() != reviewed.Length ||
                expectedIds.Any(id => !reviewed.Contains(id, StringComparer.Ordinal)))
                return Hold("Audit did not review the complete packet.");

            // Parse each supplied state document once per response. This is a local
            // DATA index, not a permission cache; it never reads a path from the reply.
            var state = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var document in packet.Documents.Where(d => d.Role is "original" or "candidate"))
            {
                using var json = JsonDocument.Parse(document.Text);
                NoDuplicates(json.RootElement);
                state.Add(document.Id, json.RootElement.Clone());
            }
            var history = new Dictionary<string, Dictionary<int, JsonElement>>(StringComparer.Ordinal);
            foreach (var source in packet.HistorySources)
            {
                var ordinals = new HashSet<int>();
                foreach (var finding in root.GetProperty("findings").EnumerateArray())
                {
                    Shape(finding, "direction", "quoteDocumentId", "quote", "assessment", "reason", "evidence");
                    foreach (var evidence in finding.GetProperty("evidence").EnumerateArray())
                    {
                        Shape(evidence, "documentId", "pointer", "value");
                        if (Text(evidence, "documentId") == source.Descriptor.Section)
                        {
                            if (!TryHistoryPointer(evidence.GetProperty("pointer").GetString(), out var ordinal, out _) ||
                                ordinal >= source.Descriptor.RecordCount)
                                return Hold("History evidence must name an exact record.");
                            ordinals.Add(ordinal);
                        }
                    }
                }
                if (ordinals.Count != 0)
                    history.Add(source.Descriptor.Section, ReadHistoryRecords(source, ordinals));
            }
            var findings = new List<MortalTurnAuditFinding>();
            foreach (var finding in root.GetProperty("findings").EnumerateArray())
            {
                Shape(finding, "direction", "quoteDocumentId", "quote", "assessment", "reason", "evidence");
                var quoteId = Text(finding, "quoteDocumentId");
                var direction = Text(finding, "direction");
                if (direction is not ("narrativeToState" or "stateToNarrative")) return Hold("Unknown finding direction.");
                var quote = finding.GetProperty("quote").GetString();
                var narrative = packet.Documents.SingleOrDefault(d => d.Id == quoteId && d.Role == "narrative");
                if (narrative is null || quote is null ||
                    (quote.Length != 0 && !narrative.Text.Contains(quote, StringComparison.Ordinal)))
                    return Hold("Audit quote is not present in the bound narrative.");
                var reason = Text(finding, "reason");
                var assessment = Text(finding, "assessment");
                if (assessment is not ("supported" or "nonasserted" or "missing" or "contradicted" or "uncertain"))
                    return Hold("Unknown claim assessment.");
                if (string.IsNullOrWhiteSpace(quote) &&
                    (direction != "stateToNarrative" || assessment is not ("missing" or "uncertain")))
                    return Hold("A prose-origin finding requires an exact nonempty quote.");
                var evidenceData = new List<MortalTurnAuditEvidence>();
                foreach (var evidence in finding.GetProperty("evidence").EnumerateArray())
                {
                    Shape(evidence, "documentId", "pointer", "value");
                    var id = Text(evidence, "documentId");
                    var pointer = evidence.GetProperty("pointer").GetString();
                    if (pointer is null || !TryResolveEvidence(id, pointer, state, history, out var actual) ||
                        !JsonNode.DeepEquals(JsonNode.Parse(actual.GetRawText()), JsonNode.Parse(evidence.GetProperty("value").GetRawText())))
                        return Hold("Audit evidence does not resolve to the exact packet state.");
                    evidenceData.Add(new(id, pointer, evidence.GetProperty("value").Clone()));
                }
                if ((assessment == "supported" || direction == "stateToNarrative") && evidenceData.Count == 0)
                    return Hold("Supported mechanical claim requires canonical evidence.");
                findings.Add(new(
                    direction == "narrativeToState" ? MortalTurnAuditDirection.NarrativeToState : MortalTurnAuditDirection.StateToNarrative,
                    quoteId, quote, assessment switch
                    {
                        "supported" => MortalTurnAuditAssessment.Supported,
                        "nonasserted" => MortalTurnAuditAssessment.Nonasserted,
                        "missing" => MortalTurnAuditAssessment.Missing,
                        "contradicted" => MortalTurnAuditAssessment.Contradicted,
                        _ => MortalTurnAuditAssessment.Uncertain
                    }, reason, evidenceData.AsReadOnly()));
            }
            // Only return the complete validated response. A malformed later
            // finding must never expose an earlier partial repair instruction.
            var effective = verdict == "fail" || findings.Any(f =>
                    f.Assessment is MortalTurnAuditAssessment.Missing or MortalTurnAuditAssessment.Contradicted)
                ? MortalTurnAuditVerdict.Fail
                : verdict == "uncertain" || findings.Any(f => f.Assessment == MortalTurnAuditAssessment.Uncertain)
                    ? MortalTurnAuditVerdict.Uncertain : MortalTurnAuditVerdict.Pass;
            return new(effective, packet.Digest, findings.AsReadOnly(),
                effective == MortalTurnAuditVerdict.Pass ? "" :
                "Independent audit found a discrepancy or could not determine consistency.");
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or OverflowException or ArgumentException)
        {
            return Hold("Malformed independent audit response or packet state.");
        }
    }

    private static MortalTurnAuditResult Hold(string reason) =>
        new(MortalTurnAuditVerdict.Invalid, null, Array.Empty<MortalTurnAuditFinding>(), reason);

    private static string Text(JsonElement value, string property)
    {
        var text = value.GetProperty(property).GetString();
        if (string.IsNullOrWhiteSpace(text)) throw new JsonException("Required nonempty text.");
        return text;
    }

    private static void Shape(JsonElement value, params string[] names)
    {
        if (value.ValueKind != JsonValueKind.Object) throw new JsonException("Expected object.");
        var actual = value.EnumerateObject().Select(p => p.Name).ToArray();
        if (actual.Length != names.Length || actual.Distinct(StringComparer.Ordinal).Count() != actual.Length ||
            names.Any(n => !actual.Contains(n, StringComparer.Ordinal)))
            throw new JsonException("Unexpected, missing or duplicate property.");
    }

    private static void NoDuplicates(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in value.EnumerateObject())
            {
                if (!names.Add(property.Name)) throw new JsonException("Duplicate property.");
                NoDuplicates(property.Value);
            }
        }
        else if (value.ValueKind == JsonValueKind.Array)
            foreach (var child in value.EnumerateArray()) NoDuplicates(child);
    }

    private static bool TryHistoryPointer(string? pointer, out int ordinal, out string rest)
    {
        ordinal = -1;
        rest = "";
        const string prefix = "/entries/";
        if (pointer is null || !pointer.StartsWith(prefix, StringComparison.Ordinal)) return false;
        var tail = pointer[prefix.Length..];
        var slash = tail.IndexOf('/');
        var number = slash < 0 ? tail : tail[..slash];
        if (number.Length == 0 || number.Length > 1 && number[0] == '0' ||
            !int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out ordinal) || ordinal < 0)
            return false;
        rest = slash < 0 ? "" : tail[slash..];
        return true;
    }

    private static bool TryResolveEvidence(string id, string pointer,
        Dictionary<string, JsonElement> state, Dictionary<string, Dictionary<int, JsonElement>> history,
        out JsonElement actual)
    {
        actual = default;
        if (state.TryGetValue(id, out var document)) return TryResolve(document, pointer, out actual);
        return history.TryGetValue(id, out var records) && TryHistoryPointer(pointer, out var ordinal, out var tail) &&
            records.TryGetValue(ordinal, out var record) && TryResolve(record, tail, out actual);
    }

    private static Dictionary<int, JsonElement> ReadHistoryRecords(ReviewerHistorySource source, HashSet<int> ordinals)
    {
        var bytes = source.Bytes.AsSpan();
        if (bytes.StartsWith(new byte[] { 0xef, 0xbb, 0xbf })) bytes = bytes[3..];
        var reader = new Utf8JsonReader(bytes);
        var records = new Dictionary<int, JsonElement>();
        bool found = false;
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) throw new JsonException("Invalid history root.");
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            if (reader.TokenType != JsonTokenType.PropertyName) throw new JsonException("Invalid history member.");
            var entries = reader.ValueTextEquals("entries"u8);
            if (!reader.Read()) throw new JsonException("Truncated history.");
            if (!entries) { reader.Skip(); continue; }
            if (found || reader.TokenType != JsonTokenType.StartArray) throw new JsonException("Invalid history array.");
            found = true;
            int index = 0;
            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
            {
                if (ordinals.Contains(index))
                {
                    using var selected = JsonDocument.ParseValue(ref reader);
                    NoDuplicates(selected.RootElement);
                    records.Add(index, selected.RootElement.Clone());
                }
                else reader.Skip();
                index++;
            }
            if (reader.TokenType != JsonTokenType.EndArray || index != source.Descriptor.RecordCount)
                throw new JsonException("History count changed.");
        }
        if (!found || reader.TokenType != JsonTokenType.EndObject || reader.Read() || records.Count != ordinals.Count)
            throw new JsonException("Incomplete history evidence.");
        return records;
    }

    private static bool TryResolve(JsonElement root, string pointer, out JsonElement value)
    {
        value = root;
        if (pointer.Length == 0) return true;
        if (pointer[0] != '/') return false;
        foreach (var encoded in pointer[1..].Split('/'))
        {
            var token = new StringBuilder();
            for (var i = 0; i < encoded.Length; i++)
            {
                if (encoded[i] != '~') { token.Append(encoded[i]); continue; }
                if (++i >= encoded.Length || encoded[i] is not ('0' or '1')) return false;
                token.Append(encoded[i] == '0' ? '~' : '/');
            }
            var key = token.ToString();
            if (value.ValueKind == JsonValueKind.Object)
            {
                if (!value.TryGetProperty(key, out value)) return false;
            }
            else if (value.ValueKind == JsonValueKind.Array)
            {
                if (key.Length == 0 || (key.Length > 1 && key[0] == '0') ||
                    !int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var index) ||
                    index >= value.GetArrayLength()) return false;
                value = value[index];
            }
            else return false;
        }
        return true;
    }
}
