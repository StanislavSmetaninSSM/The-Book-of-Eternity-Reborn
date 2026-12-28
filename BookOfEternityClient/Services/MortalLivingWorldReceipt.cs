using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BookOfEternityClient.Core;

namespace BookOfEternityClient.Services;

/// <summary>Independent receipt/history DATA, never source authentication or publication permission.</summary>
internal sealed record MortalLivingWorldReceiptData(string HistoryJson, byte[] HistoryBytes, JsonObject Receipt);

/// <summary>Deterministic private receipt declarations shared by ordinary and pre-seal owners.</summary>
internal static class MortalLivingWorldReceipt
{
    private const int Revision = 2;
    private const string DeclarationDomain = "book_of_eternity.mortal_living_world.assessment_declaration.v2";
    private const string ReceiptDomain = "book_of_eternity.mortal_living_world.receipt.v2";

    /// <summary>Validates and independently copies current revision history; it grants no replay authority.</summary>
    internal static JsonObject ValidateHistory(JsonObject? history)
    {
        try
        {
            var copy = history?.DeepClone().AsObject() ??
                new JsonObject { ["schemaVersion"] = Revision, ["entries"] = new JsonArray() };
            _ = ValidateOwnedHistory(copy);
            return copy;
        }
        catch (Exception error) when (error is JsonException or ArgumentException or InvalidOperationException)
        { throw new InvalidDataException("Malformed living-world receipt history DATA.", error); }
    }

    private sealed record HistoryIndex(HashSet<string> Snapshots, HashSet<string> Sources, int Count)
    {
        internal void RequireNew(string snapshot, MortalLivingWorldAssessmentContext context)
        {
            if (Snapshots.Contains(snapshot) || Sources.Contains(SourceKey(context.SessionId, context.RequestId, context.Turn)))
                throw new InvalidDataException("An assessment for this original source already exists; history grants no replay authority.");
        }
    }

    // Caller already owns this tree. Validate declarations exactly once and
    // retain only the detached DATA needed to distinguish the next source.
    private static HistoryIndex ValidateOwnedHistory(JsonObject copy)
    {
        if (!Shape(copy, "schemaVersion", "entries") || !Integer(copy["schemaVersion"], out var revision) ||
            revision != Revision || copy["entries"] is not JsonArray entries)
            throw new InvalidDataException("Expected exact current living-world history schemaVersion=2 and entries.");
        var snapshots = new HashSet<string>(StringComparer.Ordinal);
        var sources = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in entries)
            ValidateOwnedEntry(node, snapshots, sources);
        return new(snapshots, sources, entries.Count);
    }

    // One exact semantic validator for both the generic owned tree and
    // ordinary bounded original preparation. Each entry must be validated
    // before advancing the source index.
    private static void ValidateOwnedEntry(JsonNode? node, HashSet<string> snapshots, HashSet<string> sources)
    {
        if (node is not JsonObject entry || !Shape(entry, "receiptRevision", "snapshotToken", "sessionId", "requestId", "turn",
                "fromMinute", "toMinute", "report", "declarationFingerprint", "receiptFingerprint") ||
            !Integer(entry["receiptRevision"], out var entryRevision) || entryRevision != Revision ||
            Text(entry["snapshotToken"]) is not { } snapshot || Text(entry["sessionId"]) is not { } session ||
            Text(entry["requestId"]) is not { } request || !Integer(entry["turn"], out var turn) || turn < 0 || turn > int.MaxValue ||
            !Integer(entry["fromMinute"], out var from) || !Integer(entry["toMinute"], out var to) || from < 0 || to < from ||
            entry["report"] is not JsonObject report || !snapshots.Add(snapshot) || !sources.Add(SourceKey(session, request, turn)))
            throw new InvalidDataException("Invalid or duplicate immutable living-world receipt source.");
        RequireStoredReport(report, session, request, turn, from, to);
        if (Text(entry["declarationFingerprint"]) != DeclarationFingerprint(snapshot, session, request, turn, from, to, report) ||
            Text(entry["receiptFingerprint"]) != ReceiptFingerprint(entry))
            throw new InvalidDataException("Living-world receipt declarations or fingerprint were changed.");
    }

    /// <summary>
    /// Prepared ordinary original DATA only: immutable original text and exact
    /// validated source identities. This does not authenticate the source,
    /// admit a publication or permit a later original to reuse this object.
    /// </summary>
    internal sealed class PreparedOriginalHistory
    {
        private readonly HistoryIndex _index;
        private readonly string _text;
        private readonly int _insertion;
        internal int? OriginalRecordCount { get; }

        private PreparedOriginalHistory(string text, int insertion, int? originalCount, HistoryIndex index)
        {
            _text = text; _insertion = insertion; OriginalRecordCount = originalCount; _index = index;
        }

        internal MortalLivingWorldReceiptData Append(string snapshotToken, MortalLivingWorldAssessmentContext context,
            JsonObject report)
        {
            try
            {
                var (from, to) = ValidateDeclaration(snapshotToken, context, report);
                _index.RequireNew(snapshotToken, context);
                var receipt = MakeReceipt(snapshotToken, context, report, from, to);
                var encodedReceipt = WoundAcceptedTurnFingerprintWriter.CanonicalJson(receipt)!;
                var separator = _index.Count == 0 ? "" : ",";
                // Prior lexical representation is immutable DATA. The closing
                // array token is the only insertion boundary; old property order,
                // escapes, spacing and all prior entry bytes remain the same.
                var json = string.Concat(_text.AsSpan(0, _insertion), separator.AsSpan(),
                    encodedReceipt.AsSpan(), _text.AsSpan(_insertion));
                return CreateData(json, receipt);
            }
            catch (Exception error) when (error is JsonException or ArgumentException or InvalidOperationException)
            { throw new InvalidDataException("Malformed living-world receipt declaration DATA.", error); }
        }

        internal static PreparedOriginalHistory Prepare(byte[]? priorBytes)
        {
            try
            {
                const string empty = "{\"entries\":[],\"schemaVersion\":2}";
                if (priorBytes is null)
                    return new(empty, empty.IndexOf(']'), null,
                        new(new(StringComparer.Ordinal), new(StringComparer.Ordinal), 0));
                // Preserve the existing strict optional BOM and UTF-8 contract.
                var text = CanonicalJsonUtf8.DecodeOneOptionalBom(priorBytes);
                var payload = priorBytes.AsMemory();
                var bom = Encoding.UTF8.GetPreamble();
                if (payload.Span.StartsWith(bom)) payload = payload[bom.Length..];
                // Parse the closed root in place, validating one exact receipt
                // at a time. A full history JsonDocument/JsonObject tree is
                // neither necessary nor retained. The outer reader enforces
                // the original root depth and syntax; the existing strict
                // deserializer checks every nested property of each receipt.
                var reader = new Utf8JsonReader(payload.Span);
                if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
                    throw new InvalidDataException("Expected original history root.");
                var snapshots = new HashSet<string>(StringComparer.Ordinal);
                var sources = new HashSet<string>(StringComparer.Ordinal);
                var options = new JsonSerializerOptions();
                var count = 0;
                var revisionSeen = false;
                int? insertion = null;
                while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                {
                    if (reader.TokenType != JsonTokenType.PropertyName)
                        throw new InvalidDataException("Expected history property.");
                    var entries = reader.ValueTextEquals("entries"u8);
                    var revision = reader.ValueTextEquals("schemaVersion"u8);
                    if (!reader.Read()) throw new InvalidDataException("Truncated original history.");
                    if (revision)
                    {
                        if (revisionSeen || reader.TokenType != JsonTokenType.Number ||
                            !reader.TryGetInt64(out var value) || value != Revision)
                            throw new InvalidDataException("Invalid or duplicate original history revision.");
                        revisionSeen = true;
                        continue;
                    }
                    if (!entries || insertion.HasValue || reader.TokenType != JsonTokenType.StartArray)
                        throw new InvalidDataException("Invalid or duplicate original history property.");
                    while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                    {
                        if (reader.TokenType != JsonTokenType.StartObject)
                            throw new InvalidDataException("Expected original history receipt object.");
                        var entryStart = checked((int)reader.TokenStartIndex);
                        reader.Skip();
                        var entryEnd = checked((int)reader.BytesConsumed);
                        var entry = StrictJsonAuthority.Deserialize<JsonObject>(
                            payload[entryStart..entryEnd], options, MortalLivingWorldSource.HistoryPath);
                        ValidateOwnedEntry(entry, snapshots, sources);
                        count = checked(count + 1);
                    }
                    if (reader.TokenType != JsonTokenType.EndArray)
                        throw new InvalidDataException("Truncated original history entries.");
                    insertion = Encoding.UTF8.GetCharCount(payload.Span[..checked((int)reader.TokenStartIndex)]);
                }
                if (!revisionSeen || insertion is null || reader.TokenType != JsonTokenType.EndObject ||
                    reader.Read() || text[insertion.Value] != ']')
                    throw new InvalidDataException("Incomplete original history root or closing token.");
                return new(text, insertion.Value, count, new HistoryIndex(snapshots, sources, count));
            }
            catch (Exception error) when (error is JsonException or ArgumentException or InvalidOperationException or OverflowException)
            { throw new InvalidDataException("Malformed living-world receipt history DATA.", error); }
        }
    }

    internal static PreparedOriginalHistory PrepareOriginalHistory(byte[]? priorBytes) =>
        PreparedOriginalHistory.Prepare(priorBytes);

    /// <summary>Appends exact source/report/window declarations without validating actual domain effects or retaining caller DATA.</summary>
    internal static MortalLivingWorldReceiptData Build(string snapshotToken, MortalLivingWorldAssessmentContext context,
        JsonObject report, JsonObject? priorHistory)
    {
        try
        {
            var (from, to) = ValidateDeclaration(snapshotToken, context, report);
            var history = priorHistory?.DeepClone().AsObject() ??
                new JsonObject { ["schemaVersion"] = Revision, ["entries"] = new JsonArray() };
            var index = ValidateOwnedHistory(history);
            index.RequireNew(snapshotToken, context);
            var receipt = MakeReceipt(snapshotToken, context, report, from, to);
            history["entries"]!.AsArray().Add(receipt);
            return CreateData(WoundAcceptedTurnFingerprintWriter.CanonicalJson(history)!, receipt);
        }
        catch (Exception error) when (error is JsonException or ArgumentException or InvalidOperationException)
        { throw new InvalidDataException("Malformed living-world receipt declaration DATA.", error); }
    }

    private static (long From, long To) ValidateDeclaration(string snapshotToken, MortalLivingWorldAssessmentContext context, JsonObject report)
    {
        if (!Exact(snapshotToken) || context is null || report is null || MortalLivingWorldAssessment.Validate(context, report).Count != 0)
            throw new InvalidDataException("Receipt declarations require an exact source and admitted numeric assessment window.");
        if (!Integer(report["fromMinute"], out var from) || !Integer(report["toMinute"], out var to))
            throw new InvalidDataException("Receipt assessment window must use exact integer minutes.");
        return (from, to);
    }

    private static JsonObject MakeReceipt(string snapshotToken, MortalLivingWorldAssessmentContext context,
        JsonObject report, long from, long to)
    {
        var receipt = new JsonObject
        {
            ["receiptRevision"] = Revision, ["snapshotToken"] = snapshotToken,
            ["sessionId"] = context.SessionId, ["requestId"] = context.RequestId, ["turn"] = context.Turn,
            ["fromMinute"] = from, ["toMinute"] = to, ["report"] = report.DeepClone(),
            ["declarationFingerprint"] = DeclarationFingerprint(snapshotToken, context.SessionId, context.RequestId, context.Turn, from, to, report)
        };
        receipt["receiptFingerprint"] = ReceiptFingerprint(receipt);
        return receipt;
    }

    private static MortalLivingWorldReceiptData CreateData(string historyJson, JsonObject receipt)
    {
        var bom = Encoding.UTF8.GetPreamble();
        var historyBytes = new byte[checked(bom.Length + Encoding.UTF8.GetByteCount(historyJson))];
        bom.CopyTo(historyBytes, 0);
        Encoding.UTF8.GetBytes(historyJson.AsSpan(), historyBytes.AsSpan(bom.Length));
        return new(historyJson, historyBytes, receipt.DeepClone().AsObject());
    }

    // Historical receipts retain their assessed window, not the original scheduler. Check stored admission
    // shape/correlation directly rather than inventing a clock/schedule or re-running historical effects.
    private static void RequireStoredReport(JsonObject report, string session, string request, long turn, long from, long to)
    {
        if (!Shape(report, "schemaVersion", "sessionId", "requestId", "turn", "fromMinute", "toMinute", "resolution", "audit", "events") ||
            !Integer(report["schemaVersion"], out var revision) || revision != 1 || Text(report["sessionId"]) != session ||
            Text(report["requestId"]) != request || !Integer(report["turn"], out var reportTurn) || reportTurn != turn ||
            !Integer(report["fromMinute"], out var reportFrom) || reportFrom != from || !Integer(report["toMinute"], out var reportTo) || reportTo != to ||
            Text(report["resolution"]) is not ("changes" or "noSignificantChange") || report["audit"] is not JsonArray audit || audit.Count != 5 ||
            report["events"] is not JsonArray events || (Text(report["resolution"]) == "changes"
                ? events.Count == 0 || events.Any(node => node is not JsonObject) : events.Count != 0))
            throw new InvalidDataException("Stored receipt report does not match its exact source, shape and numeric window.");
        var scopes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in audit)
            if (node is not JsonObject row || !Shape(row, "scope", "reason") || Text(row["scope"]) is not { } scope ||
                scope is not ("npcs" or "factions" or "locations" or "projects" or "world") || !scopes.Add(scope) ||
                row["reason"] is not JsonValue reason || !reason.TryGetValue<string>(out var text) || string.IsNullOrWhiteSpace(text))
                throw new InvalidDataException("Stored receipt report must retain all five exact audit scopes and reasons.");
    }

    private static string DeclarationFingerprint(string snapshot, string session, string request, long turn, long from, long to, JsonObject report) =>
        WoundAcceptedTurnFingerprintWriter.Compute([DeclarationDomain, snapshot, session, request,
            turn.ToString(CultureInfo.InvariantCulture), from.ToString(CultureInfo.InvariantCulture), to.ToString(CultureInfo.InvariantCulture),
            WoundAcceptedTurnFingerprintWriter.CanonicalJson(report)]);

    private static string ReceiptFingerprint(JsonObject entry)
    {
        var body = entry.DeepClone().AsObject();
        body.Remove("receiptFingerprint");
        return WoundAcceptedTurnFingerprintWriter.Compute([ReceiptDomain, WoundAcceptedTurnFingerprintWriter.CanonicalJson(body)]);
    }

    private static string SourceKey(string session, string request, long turn) => new JsonArray(session, request, turn).ToJsonString();
    private static bool Shape(JsonObject obj, params string[] keys) => obj.Count == keys.Length && keys.All(obj.ContainsKey);
    private static bool Exact(string value) => !string.IsNullOrWhiteSpace(value) && value == value.Trim();
    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) &&
        text is not null && Exact(text) ? text : null;
    private static bool Integer(JsonNode? node, out long number)
    {
        number = 0;
        return node is JsonValue value && (value.TryGetValue<long>(out number) || value.TryGetValue<int>(out var small) && (number = small) == small);
    }
}
