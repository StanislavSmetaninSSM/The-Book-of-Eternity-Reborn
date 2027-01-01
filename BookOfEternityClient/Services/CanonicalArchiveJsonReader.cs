using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BookOfEternityClient.Core;

namespace BookOfEternityClient.Services;

/// <summary>
/// Bounded-at-an-actual-value reader for canonical JSON object envelopes.
/// Retains unconsumed bytes only; a row can grow to the platform's actual
/// representable buffer rather than an archive-size threshold. The whole
/// original input is strict UTF-8, fingerprinted, and checked to exposed EOF.
/// </summary>
internal sealed class CanonicalArchiveJsonReader : IDisposable
{
    private const int BufferSize = TrustedLocalFileImage.CopyBufferSize;
    private readonly Stream _source;
    private readonly string _authorityName;
    private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    private readonly Decoder _utf8 = new UTF8Encoding(false, true).GetDecoder();
    private readonly char[] _characters = new char[8192];
    private readonly byte[] _baseBuffer = new byte[BufferSize];
    private byte[] _buffer;
    private long _remaining;
    private int _start, _end;
    private JsonReaderState _state;
    private bool _finished;
    private bool _prefixExamined, _hasNonWhitespace;

    internal CanonicalArchiveJsonReader(Stream source, long length, string authorityName = "Resource history")
    {
        ArgumentNullException.ThrowIfNull(source);
        if (length < 0) throw new InvalidDataException($"{authorityName} has a negative byte length.");
        _source = source;
        _authorityName = authorityName;
        _remaining = length;
        _buffer = _baseBuffer;
        try
        {
            Fill((int)Math.Min(3L, _remaining));
            if (_end == 3 && _buffer[0] == 0xef && _buffer[1] == 0xbb && _buffer[2] == 0xbf)
                _start = _end;
            _hasNonWhitespace = ContainsNonWhitespace(_buffer.AsSpan(_start, _end - _start));
            _prefixExamined = true;
        }
        catch
        {
            _hash.Dispose();
            throw;
        }
    }

    internal JsonTokenType ReadRequired(out string? name, bool includeStringValue = false) =>
        ReadToken(out var type, out name, includeStringValue) ? type :
        throw new JsonException($"{_authorityName} ended before its JSON value was complete.");

    internal bool ReadToken(out JsonTokenType type, out string? name, bool includeStringValue = false)
    {
        if (_finished) { type = default; name = null; return false; }
        while (true)
        {
            if (_remaining == 0 && !_hasNonWhitespace)
            {
                Finish();
                type = default;
                name = null;
                return false;
            }
            var json = NewReader();
            if (json.Read())
            {
                type = json.TokenType;
                name = type == JsonTokenType.PropertyName || (includeStringValue && type == JsonTokenType.String)
                    ? json.GetString() : null;
                Commit(ref json);
                return true;
            }
            Commit(ref json);
            if (_remaining == 0)
            {
                Finish();
                type = default;
                name = null;
                return false;
            }
            CarryAndFill();
        }
    }

    // Read the next actual array element or its EndArray. No committed
    // reader state is advanced on partial JsonDocument.TryParseValue.
    // This preserves all per-row JSON data, decoded duplicate semantics
    // and exact number lexemes for the old typed parser.
    internal JsonDocument? ReadArrayElement()
    {
        while (true)
        {
            var reader = NewReader();
            if (!reader.Read())
            {
                Commit(ref reader);
                if (_remaining == 0) throw new JsonException($"{_authorityName} array ended early.");
                CarryAndFill();
                continue;
            }
            if (reader.TokenType == JsonTokenType.EndArray)
            {
                Commit(ref reader);
                return null;
            }
            if (JsonDocument.TryParseValue(ref reader, out var value))
            {
                Commit(ref reader);
                return value!;
            }
            if (_remaining == 0) throw new JsonException($"{_authorityName} transition ended early.");
            CarryAndFill();
        }
    }

    // The root is a property-oriented envelope. A complete non-array
    // value is read just like a row, retaining its exact original shape.
    internal JsonDocument ReadPropertyValue()
    {
        while (true)
        {
            var reader = NewReader();
            if (!reader.Read())
            {
                Commit(ref reader);
                if (_remaining == 0) throw new JsonException($"{_authorityName} property ended early.");
                CarryAndFill();
                continue;
            }
            if (JsonDocument.TryParseValue(ref reader, out var value))
            {
                Commit(ref reader);
                return value!;
            }
            if (_remaining == 0) throw new JsonException($"{_authorityName} property ended early.");
            CarryAndFill();
        }
    }

    // Look at the next token without changing committed state. Used to
    // distinguish the entries array from an invalid non-array value.
    internal JsonTokenType PeekRequired()
    {
        while (true)
        {
            var reader = NewReader();
            if (reader.Read()) return reader.TokenType;
            Commit(ref reader);
            if (_remaining == 0) throw new JsonException($"{_authorityName} property ended early.");
            CarryAndFill();
        }
    }

    // Consume ignored source values token by token, not as one JsonDocument.
    // The first token is already committed by the caller.
    internal void SkipRemainingValue(JsonTokenType first)
    {
        if (first is JsonTokenType.StartObject or JsonTokenType.StartArray)
        {
            int depth = 1;
            while (depth > 0)
            {
                var token = ReadRequired(out _);
                if (token is JsonTokenType.StartObject or JsonTokenType.StartArray) depth++;
                else if (token is JsonTokenType.EndObject or JsonTokenType.EndArray) depth--;
            }
        }
        else if (first is not (JsonTokenType.String or JsonTokenType.Number or
            JsonTokenType.True or JsonTokenType.False or JsonTokenType.Null))
            throw new JsonException($"{_authorityName} expected a JSON value.");
    }

    internal string CompletedSha256()
    {
        if (!_finished || _remaining != 0)
            throw new InvalidOperationException($"Cannot fingerprint incomplete {_authorityName}.");
        return Convert.ToHexString(_hash.GetHashAndReset());
    }

    private Utf8JsonReader NewReader() => new(_buffer.AsSpan(_start, _end - _start),
        isFinalBlock: _remaining == 0, _state);

    private void Commit(ref Utf8JsonReader reader)
    {
        _state = reader.CurrentState;
        _start += checked((int)reader.BytesConsumed);
        if (ReferenceEquals(_buffer, _baseBuffer)) return;
        int retained = _end - _start;
        if (retained > _baseBuffer.Length) return;
        _buffer.AsSpan(_start, retained).CopyTo(_baseBuffer);
        _buffer = _baseBuffer;
        _start = 0;
        _end = retained;
    }

    private void CarryAndFill()
    {
        int retained = _end - _start;
        if (_start != 0) _buffer.AsSpan(_start, retained).CopyTo(_buffer);
        _start = 0;
        _end = retained;
        if (retained == _buffer.Length)
        {
            long capacity = Math.Min(Math.Min((long)_buffer.Length * 2L,
                retained + _remaining), Array.MaxLength);
            if (capacity <= retained)
                throw new OutOfMemoryException("An actual resource history value exceeds the managed parser's representable buffer.");
            var expanded = new byte[(int)capacity];
            _buffer.AsSpan(0, retained).CopyTo(expanded);
            _buffer = expanded;
        }
        Fill((int)Math.Min(_buffer.Length - _end, _remaining));
    }

    private void Fill(int count)
    {
        while (count > 0)
        {
            int read = _source.Read(_buffer, _end, count);
            if (read == 0) throw new InvalidDataException($"{_authorityName} was truncated before its advertised byte length.");
            var bytes = _buffer.AsSpan(_end, read);
            _hash.AppendData(bytes);
            if (_prefixExamined && !_hasNonWhitespace)
                _hasNonWhitespace = ContainsNonWhitespace(bytes);
            _remaining -= read;
            ValidateUtf8(bytes, flush: _remaining == 0);
            _end += read;
            count -= read;
        }
    }

    private static bool ContainsNonWhitespace(ReadOnlySpan<byte> bytes)
    {
        foreach (byte value in bytes)
            if (value != (byte)' ' && value != (byte)'\t' && value != (byte)'\r' && value != (byte)'\n')
                return true;
        return false;
    }

    private void ValidateUtf8(ReadOnlySpan<byte> bytes, bool flush)
    {
        bool completed;
        do
        {
            _utf8.Convert(bytes, _characters.AsSpan(), flush,
                out var consumed, out _, out completed);
            bytes = bytes[consumed..];
        } while (!completed);
    }

    private void Finish()
    {
        if (_source.ReadByte() != -1)
            throw new InvalidDataException($"{_authorityName} exceeded its advertised byte length.");
        _finished = true;
    }

    public void Dispose() => _hash.Dispose();
}
