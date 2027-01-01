using System.IO.Compression;
using System.Text.Json;
using BookOfEternityClient.Core;

namespace BookOfEternityClient.Services;

public partial class SaveLoadService
{
    // Manifest is not itself a manifested payload. Preserve the existing
    // schema, property order, serializer options and ZIP entry format, but
    // write directly to the archive rather than forming two whole encodings.
    private static async Task WriteManifestAsync(ZipArchive archive, SaveIntegrityManifest manifest)
    {
        await using var output = archive.CreateEntry(SaveManifestArchivePath).Open();
        await JsonSerializer.SerializeAsync(output, manifest, SaveManifestJsonOptions);
    }

    // Read only relative to the caller's admitted original ZipArchive.
    // Rows populate the caller's provisional normalized inventory; no
    // payload or publication is authorized until the entire manifest has
    // been parsed, schema checked, and the existing exact hash join succeeds.
    private static void ReadManifestRows(ZipArchiveEntry entry, Action<SaveIntegrityManifestEntry> addRow)
    {
        using var input = entry.Open();
        var reader = new ManifestTokenReader(input, entry.Length, entry.Crc32);
        RequireManifestToken(reader.ReadRequired(), JsonTokenType.StartObject);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int schema = 0;
        string? algorithm = null;
        var entriesSeen = false;
        while (ReadManifestProperty(reader, seen, out var name))
        {
            var value = reader.ReadRequired();
            if (name.Equals("schemaVersion", StringComparison.OrdinalIgnoreCase))
            {
                RequireManifestToken(value, JsonTokenType.Number);
                if (!value.HasInteger || value.Integer is < int.MinValue or > int.MaxValue)
                    throw new InvalidDataException("Save integrity manifest schema version is not an integer.");
                schema = (int)value.Integer;
            }
            else if (name.Equals("algorithm", StringComparison.OrdinalIgnoreCase))
            {
                algorithm = ReadManifestString(value);
            }
            else if (name.Equals("entries", StringComparison.OrdinalIgnoreCase))
            {
                RequireManifestToken(value, JsonTokenType.StartArray);
                entriesSeen = true;
                while (true)
                {
                    var row = reader.ReadRequired();
                    if (row.Type == JsonTokenType.EndArray) break;
                    RequireManifestToken(row, JsonTokenType.StartObject);
                    addRow(ReadManifestRow(reader));
                }
            }
            else
            {
                // StrictJsonAuthority inspected even unknown object members.
                // Preserve recursive case-insensitive duplicate rejection,
                // not merely the recognized schema fields.
                ReadUnknownManifestValue(reader, value);
            }
        }
        if (reader.Read(out _))
            throw new InvalidDataException("Save integrity manifest contains trailing JSON.");
        if (schema != SaveManifestSchemaVersion ||
            !string.Equals(algorithm, SaveManifestHashAlgorithm, StringComparison.OrdinalIgnoreCase) ||
            !entriesSeen)
            throw new InvalidDataException("Save integrity manifest has an unsupported schema or hash algorithm.");
    }

    private static SaveIntegrityManifestEntry ReadManifestRow(ManifestTokenReader reader)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? path = null, sha256 = null;
        long length = 0;
        while (ReadManifestProperty(reader, seen, out var name))
        {
            var value = reader.ReadRequired();
            if (name.Equals("path", StringComparison.OrdinalIgnoreCase))
                path = ReadManifestString(value);
            else if (name.Equals("length", StringComparison.OrdinalIgnoreCase))
            {
                RequireManifestToken(value, JsonTokenType.Number);
                if (!value.HasInteger)
                    throw new InvalidDataException("Save integrity manifest entry length is not an integer.");
                length = value.Integer;
            }
            else if (name.Equals("sha256", StringComparison.OrdinalIgnoreCase))
                sha256 = ReadManifestString(value);
            else
                ReadUnknownManifestValue(reader, value);
        }
        if (path is null || sha256 is null)
            throw new InvalidDataException("Save integrity manifest entry is missing its path or SHA-256 digest.");
        return new(path, length, sha256);
    }

    private static bool ReadManifestProperty(ManifestTokenReader reader, HashSet<string> seen, out string name)
    {
        var token = reader.ReadRequired();
        if (token.Type == JsonTokenType.EndObject)
        {
            name = string.Empty;
            return false;
        }
        RequireManifestToken(token, JsonTokenType.PropertyName);
        name = token.Text!;
        if (!seen.Add(name))
            throw new InvalidDataException($"Save integrity manifest contains duplicate JSON property '{name}'.");
        return true;
    }

    private static void ReadUnknownManifestValue(ManifestTokenReader reader, ManifestToken value)
    {
        if (value.Type == JsonTokenType.StartObject)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            while (ReadManifestProperty(reader, seen, out _))
                ReadUnknownManifestValue(reader, reader.ReadRequired());
        }
        else if (value.Type == JsonTokenType.StartArray)
        {
            while (true)
            {
                var item = reader.ReadRequired();
                if (item.Type == JsonTokenType.EndArray) break;
                ReadUnknownManifestValue(reader, item);
            }
        }
        else if (value.Type is not (JsonTokenType.String or JsonTokenType.Number or JsonTokenType.True or
                     JsonTokenType.False or JsonTokenType.Null))
            throw new InvalidDataException("Save integrity manifest contains an invalid JSON value.");
    }

    private static string? ReadManifestString(ManifestToken value)
    {
        if (value.Type == JsonTokenType.Null) return null;
        RequireManifestToken(value, JsonTokenType.String);
        return value.Text;
    }

    private static void RequireManifestToken(ManifestToken token, JsonTokenType type)
    {
        if (token.Type != type)
            throw new InvalidDataException($"Save integrity manifest expected {type}, received {token.Type}.");
    }

    private readonly record struct ManifestToken(JsonTokenType Type, string? Text, long Integer, bool HasInteger);

    // Unlike the frame metadata reader, a ZIP entry is an owned,
    // nonseekable decompression stream with optional UTF-8 BOM. Bound reads
    // by its advertised expanded length AND verify actual stream EOF.
    // Retain only real incomplete token bytes; never allocate using the
    // claimed file length. The managed parser still needs the largest
    // actual incomplete token/whitespace run to fit its buffer.
    private sealed class ManifestTokenReader
    {
        private const int BufferSize = TrustedLocalFileImage.CopyBufferSize;
        private readonly Stream _input;
        private readonly uint _expectedCrc32;
        private readonly ZipPayloadCrc32 _crc32 = new();
        private readonly byte[] _baseBuffer = new byte[BufferSize];
        private byte[] _buffer;
        private JsonReaderState _state;
        private long _remaining;
        private int _start, _end;
        private bool _finished;

        internal ManifestTokenReader(Stream input, long length, uint expectedCrc32)
        {
            if (length < 0) throw new InvalidDataException("Save integrity manifest has a negative length.");
            _input = input;
            _expectedCrc32 = expectedCrc32;
            _remaining = length;
            _buffer = _baseBuffer;
            _state = new(new JsonReaderOptions
            {
                AllowTrailingCommas = SaveManifestJsonOptions.AllowTrailingCommas,
                CommentHandling = SaveManifestJsonOptions.ReadCommentHandling,
                MaxDepth = SaveManifestJsonOptions.MaxDepth
            });

            // Read at most the BOM prefix; preserve every original byte
            // unless it is the exact three-byte UTF-8 BOM.
            int prefix = (int)Math.Min(3, _remaining);
            if (prefix > 0)
            {
                ReadExact(prefix);
                if (_end == 3 && _buffer[0] == 0xef && _buffer[1] == 0xbb && _buffer[2] == 0xbf)
                    _start = _end;
            }
        }

        internal ManifestToken ReadRequired() => Read(out var token) ? token :
            throw new InvalidDataException("Save integrity manifest ended before its JSON value was complete.");

        internal bool Read(out ManifestToken token)
        {
            if (_finished)
            {
                token = default;
                return false;
            }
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
                        { throw new JsonException("Save integrity manifest contains invalid UTF-8.", failure); }
                    }
                    long integer = 0;
                    var hasInteger = json.TokenType == JsonTokenType.Number && json.TryGetInt64(out integer);
                    token = new(json.TokenType, text, integer, hasInteger);
                    _state = json.CurrentState;
                    _start += checked((int)json.BytesConsumed);
                    ReleaseLargeBufferWhenPossible();
                    return true;
                }
                _state = json.CurrentState;
                _start += checked((int)json.BytesConsumed);
                if (_remaining == 0)
                {
                    if (_input.ReadByte() != -1)
                        throw new InvalidDataException("Save integrity manifest exceeded its advertised expanded length.");
                    // Some runtime ZIP readers limit the exposed deflate
                    // stream to the central directory's advertised length.
                    // A shortened complete JSON prefix can otherwise appear
                    // as EOF. Check its actual CRC against the original ZIP
                    // claim as an additional structural integrity witness.
                    if (_crc32.Value != _expectedCrc32)
                        throw new InvalidDataException("Save integrity manifest does not match its declared ZIP CRC-32.");
                    _finished = true;
                    token = default;
                    return false;
                }

                ReleaseLargeBufferWhenPossible();
                var retained = _end - _start;
                if (_start > 0) _buffer.AsSpan(_start, retained).CopyTo(_buffer);
                _start = 0;
                _end = retained;
                if (retained == _buffer.Length)
                {
                    // This growth is caused by bytes actually read, not
                    // claimed size. Fill geometrically before another scan
                    // so an incomplete large token isn't rescanned per byte.
                    var capacity = Math.Min((long)_buffer.Length * 2, retained + _remaining);
                    capacity = Math.Min(capacity, Array.MaxLength);
                    if (capacity <= retained)
                        throw new OutOfMemoryException("An actual JSON token exceeds the managed parser's representable buffer.");
                    var grown = new byte[(int)capacity];
                    _buffer.AsSpan(0, retained).CopyTo(grown);
                    _buffer = grown;
                }
                ReadExact((int)Math.Min(_buffer.Length - _end, _remaining));
            }
        }

        private void ReleaseLargeBufferWhenPossible()
        {
            if (ReferenceEquals(_buffer, _baseBuffer)) return;
            var retained = _end - _start;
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
                var read = _input.Read(_buffer.AsSpan(_end, Math.Min(count, BufferSize)));
                if (read == 0)
                    throw new InvalidDataException("Save integrity manifest did not match its advertised expanded length.");
                _crc32.Append(_buffer.AsSpan(_end, read));
                _end += read;
                _remaining -= read;
                count -= read;
            }
        }
    }

    // Standard ZIP IEEE CRC-32 (PKZIP reflected polynomial 0xedb88320).
    // Static table is algorithm data, not a cache of source evidence; each
    // accumulator belongs to one actual opened payload stream.
    internal sealed class ZipPayloadCrc32
    {
        private static readonly uint[] Table = CreateTable();
        private uint _value = uint.MaxValue;
        internal uint Value => ~_value;

        internal void Append(ReadOnlySpan<byte> bytes)
        {
            var value = _value;
            foreach (var next in bytes)
                value = Table[(value ^ next) & 0xff] ^ (value >> 8);
            _value = value;
        }

        private static uint[] CreateTable()
        {
            var table = new uint[256];
            for (uint i = 0; i < table.Length; i++)
            {
                var value = i;
                for (int bit = 0; bit < 8; bit++)
                    value = (value & 1) != 0 ? 0xedb88320u ^ (value >> 1) : value >> 1;
                table[i] = value;
            }
            return table;
        }
    }
}
