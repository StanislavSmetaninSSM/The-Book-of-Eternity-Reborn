using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BookOfEternityClient.Core;

namespace BookOfEternityClient.Services;

/// <summary>
/// Reads a strict current soul object completely but retains only the exact
/// fields consumed by ordinary archive owner checks, the player mirror and
/// the loaded runtime summary. Original bytes and authority are not changed.
/// </summary>
internal static class SoulStateStreamProjection
{
    internal const string Path = "game_state/meta/soul_state.json";

    internal sealed record Result(JsonObject Root, long Length, string Sha256);

    private sealed record Selection(IReadOnlyDictionary<string, Selection>? Children)
    {
        internal bool IncludesAll => Children == null;
        internal static readonly Selection All = new(Children: null);
    }

    private static Selection Select(params (string Name, Selection Value)[] children) =>
        new(children.ToDictionary(item => item.Name, item => item.Value, StringComparer.OrdinalIgnoreCase));

    private static readonly Selection RootSelection = Select(
        ("soulName", Selection.All),
        ("soulFormDescription", Selection.All),
        ("currentRealm", Selection.All),
        ("currentIncarnation", Selection.All),
        ("inkFeathers", Select(("current", Selection.All))),
        ("enlightenment", Select(("experience", Selection.All), ("level", Selection.All),
            ("currentTier", Selection.All))),
        ("soulProgression", Select(("totalExperience", Selection.All), ("progressPercent", Selection.All), ("tier", Selection.All))),
        ("afterlifeCombatProfile", Select(
            ("spiritFocusTier", Selection.All),
            // Only standard art tiers contribute to the existing mirror;
            // skipped unknown keys remain subject to strict original parsing.
            ("artTiers", Select(AfterlifeEntityProfileState.StandardArtIds
                .Select(id => (id, Selection.All)).ToArray())))));

    internal static Result Read(Stream source, long length)
    {
        using var fingerprint = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var reader = new TokenReader(source, length, fingerprint);
        var first = reader.ReadRequired();
        if (first.Type != JsonTokenType.StartObject)
            throw new InvalidDataException($"Canonical state '{Path}' must be a JSON object.");
        using var projected = new MemoryStream();
        using (var output = new Utf8JsonWriter(projected))
        {
            CopyValue(reader, first, output, RootSelection);
            output.Flush();
        }
        if (reader.Read(out _))
            throw new InvalidDataException("Canonical soul state contains trailing JSON.");
        var root = JsonNode.Parse(projected.GetBuffer().AsSpan(0, checked((int)projected.Length)))!.AsObject();
        // Strict original admission is case-insensitive, but the consumer
        // sees the original exact keys; do not normalize a property name.
        var hasRealm = root.Any(property =>
            property.Key.Equals("currentRealm", StringComparison.OrdinalIgnoreCase) &&
            property.Value is JsonValue value &&
            value.TryGetValue<string>(out var realm) && !string.IsNullOrWhiteSpace(realm));
        if (!hasRealm)
            throw new InvalidDataException($"Canonical state '{Path}' requires non-empty currentRealm.");
        return new(root, length, Convert.ToHexString(fingerprint.GetHashAndReset()));
    }

    internal static async Task<Result?> ReadOrdinaryAsync(FileSystemManager fs,
        FileSystemManager.CanonicalWriteLease lease)
    {
        var owner = await fs.OpenOrdinaryReadFileAsync(lease, Path,
            retryTransientOpen: true, waitForExactSharing: true);
        if (owner == null) return null;
        await using (owner)
        {
            try
            {
                var result = Read(owner.Stream, owner.Length);
                owner.Complete();
                return result;
            }
            catch
            {
                owner.Abandon();
                throw;
            }
        }
    }

    // Parse every token and check recursive decoded names even for skipped
    // subtrees. Only selected fields are encoded into the result. A selected
    // wrong-shaped value remains that actual JSON value, not silently
    // converted into a fabricated default.
    private static void CopyValue(TokenReader reader, Token token, Utf8JsonWriter? output, Selection? selection)
    {
        switch (token.Type)
        {
            case JsonTokenType.StartObject:
            {
                output?.WriteStartObject();
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                while (true)
                {
                    var property = reader.ReadRequired();
                    if (property.Type == JsonTokenType.EndObject) break;
                    if (property.Type != JsonTokenType.PropertyName)
                        throw InvalidValue();
                    var name = property.Text!;
                    if (!names.Add(name))
                        throw new InvalidDataException($"Canonical soul state contains duplicate JSON property '{name}'.");
                    Selection? next = null;
                    if (selection != null)
                    {
                        if (selection.IncludesAll) next = Selection.All;
                        else selection.Children!.TryGetValue(name, out next);
                    }
                    if (next != null) output?.WritePropertyName(name);
                    CopyValue(reader, reader.ReadRequired(), next == null ? null : output, next);
                }
                output?.WriteEndObject();
                break;
            }
            case JsonTokenType.StartArray:
                output?.WriteStartArray();
                while (true)
                {
                    var item = reader.ReadRequired();
                    if (item.Type == JsonTokenType.EndArray) break;
                    CopyValue(reader, item, output, output == null ? null : Selection.All);
                }
                output?.WriteEndArray();
                break;
            case JsonTokenType.String:
                output?.WriteStringValue(token.Text);
                break;
            case JsonTokenType.Number:
                // Utf8JsonReader already validated the exact numeric syntax.
                // Keep the original numeric form for the existing semantic
                // consumer, instead of picking a lossy intermediate type.
                output?.WriteRawValue(token.Text!, skipInputValidation: true);
                break;
            case JsonTokenType.True:
                output?.WriteBooleanValue(true);
                break;
            case JsonTokenType.False:
                output?.WriteBooleanValue(false);
                break;
            case JsonTokenType.Null:
                output?.WriteNullValue();
                break;
            default:
                throw InvalidValue();
        }
    }

    private static InvalidDataException InvalidValue() =>
        new("Canonical soul state contains an invalid JSON value.");

    private readonly record struct Token(JsonTokenType Type, string? Text);

    // Consume the exact advertised byte extent and real exposed EOF, one
    // original fingerprint per stream. Caller owns ZIP CRC validation or
    // the actual local file/lease identity. Allocate from actual partial
    // input only; the platform still has a largest-token representation
    // cost and the selected semantic values may themselves be large.
    private sealed class TokenReader
    {
        private const int BufferSize = TrustedLocalFileImage.CopyBufferSize;
        private readonly Stream _source;
        private readonly IncrementalHash _fingerprint;
        private readonly byte[] _baseBuffer = new byte[BufferSize];
        private byte[] _buffer;
        private long _remaining;
        private int _start, _end;
        private JsonReaderState _state;
        private bool _finished;

        internal TokenReader(Stream source, long length, IncrementalHash fingerprint)
        {
            if (length < 0) throw InvalidValue();
            _source = source;
            _remaining = length;
            _fingerprint = fingerprint;
            _buffer = _baseBuffer;
            ReadExact((int)Math.Min(3, _remaining));
            if (_end == 3 && _buffer[0] == 0xef && _buffer[1] == 0xbb && _buffer[2] == 0xbf)
                _start = _end;
        }

        internal Token ReadRequired() => Read(out var value) ? value :
            throw new InvalidDataException("Canonical soul state ended before its JSON value was complete.");

        internal bool Read(out Token token)
        {
            if (_finished) { token = default; return false; }
            while (true)
            {
                var json = new Utf8JsonReader(_buffer.AsSpan(_start, _end - _start), _remaining == 0, _state);
                if (json.Read())
                {
                    string? text = null;
                    if (json.TokenType is JsonTokenType.String or JsonTokenType.PropertyName)
                    {
                        try { text = json.GetString(); }
                        catch (InvalidOperationException failure)
                        { throw new JsonException("Canonical soul state contains invalid UTF-8.", failure); }
                    }
                    else if (json.TokenType == JsonTokenType.Number)
                        text = Encoding.UTF8.GetString(json.ValueSpan);
                    token = new(json.TokenType, text);
                    _state = json.CurrentState;
                    _start += checked((int)json.BytesConsumed);
                    ReleaseLargeBuffer();
                    return true;
                }
                _state = json.CurrentState;
                _start += checked((int)json.BytesConsumed);
                if (_remaining == 0)
                {
                    if (_source.ReadByte() != -1)
                        throw new InvalidDataException("Canonical soul state exceeded its advertised length.");
                    _finished = true;
                    token = default;
                    return false;
                }
                ReleaseLargeBuffer();
                int retained = _end - _start;
                if (_start > 0) _buffer.AsSpan(_start, retained).CopyTo(_buffer);
                _start = 0;
                _end = retained;
                if (retained == _buffer.Length)
                {
                    long capacity = Math.Min(Math.Min((long)_buffer.Length * 2, retained + _remaining), Array.MaxLength);
                    if (capacity <= retained)
                        throw new OutOfMemoryException("An actual soul JSON token exceeds the managed parser's representable buffer.");
                    var grown = new byte[(int)capacity];
                    _buffer.AsSpan(0, retained).CopyTo(grown);
                    _buffer = grown;
                }
                ReadExact((int)Math.Min(_buffer.Length - _end, _remaining));
            }
        }

        private void ReleaseLargeBuffer()
        {
            if (ReferenceEquals(_buffer, _baseBuffer)) return;
            int retained = _end - _start;
            if (retained >= _baseBuffer.Length) return;
            _buffer.AsSpan(_start, retained).CopyTo(_baseBuffer);
            _buffer = _baseBuffer;
            _start = 0;
            _end = retained;
        }

        private void ReadExact(int count)
        {
            while (count > 0)
            {
                int read = _source.Read(_buffer.AsSpan(_end, Math.Min(count, BufferSize)));
                if (read == 0)
                    throw new InvalidDataException("Canonical soul state did not match its advertised length.");
                _fingerprint.AppendData(_buffer.AsSpan(_end, read));
                _end += read;
                _remaining -= read;
                count -= read;
            }
        }
    }
}
