using System.Text;
using System.Text.Json;

namespace BookOfEternityClient.Core;

/// <summary>
/// Syntax-only JSON validation over the original decoded text stream. The caller
/// owns acquisition, final original checks and I/O failures. No parsed document
/// or file-sized text buffer is retained; only incomplete encoded tokens carry.
/// </summary>
internal static class JsonSyntaxStream
{
    private const int CharBlock = 4096;
    private const int ByteBlock = 32768;

    internal static async Task<JsonException?> ReadToEndAsync(TextReader reader,
        CancellationToken cancellationToken = default, Action<int>? observeEncodedScan = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var chars = new char[CharBlock];
        var baseBytes = new byte[ByteBlock];
        var bytes = baseBytes;
        var utf8 = new UTF8Encoding(false, true);
        var encoder = utf8.GetEncoder();
        var state = new JsonReaderState();
        var retained = 0;
        var nextParseAt = 0;
        var nonWhitespace = false;
        JsonException? invalid = null;
        while (true)
        {
            var count = await reader.ReadAsync(chars.AsMemory(), cancellationToken);
            if (!nonWhitespace)
                for (var i = 0; i < count; ++i)
                    if (!char.IsWhiteSpace(chars[i])) { nonWhitespace = true; break; }
            var final = count == 0;
            if (invalid is null)
            {
                try
                {
                    // The encoder may carry a high surrogate. Reserve space only
                    // for this actual text chunk plus its single carried char.
                    var reserve = utf8.GetMaxByteCount(count);
                    var required = checked(retained + reserve);
                    if (bytes.Length < required)
                    {
                        var capacity = (int)Math.Min(Array.MaxLength, Math.Max((long)required, (long)bytes.Length * 2));
                        if (capacity < required) throw new OutOfMemoryException("A JSON token cannot fit in the managed reader buffer.");
                        var grown = new byte[capacity];
                        bytes.AsSpan(0, retained).CopyTo(grown);
                        bytes = grown;
                    }
                    var encoded = encoder.GetBytes(chars.AsSpan(0, count), bytes.AsSpan(retained), final);
                    var available = checked(retained + encoded);
                    // A partial string/number must be offered as a whole to Utf8JsonReader.
                    // Accumulate geometrically rather than rescanning the same growing
                    // prefix after every 4 KiB read. EOF always qualifies carried bytes.
                    if (final || available >= nextParseAt)
                    {
                        observeEncodedScan?.Invoke(available);
                        var consumed = Consume(bytes, available, final, ref state);
                        retained = available - consumed;
                        // Small tails routinely straddle a text chunk. Parse the
                        // next chunk normally rather than growing/releasing a
                        // spill buffer for every ordinary small-record batch.
                        nextParseAt = retained < ByteBlock / 2 ? 0 : (int)Math.Min(Array.MaxLength,
                            Math.Max((long)retained * 2, (long)retained + ByteBlock));
                        if (!ReferenceEquals(bytes, baseBytes) && retained <= baseBytes.Length - utf8.GetMaxByteCount(CharBlock))
                        {
                            bytes.AsSpan(consumed, retained).CopyTo(baseBytes);
                            bytes = baseBytes;
                        }
                        else bytes.AsSpan(consumed, retained).CopyTo(bytes);
                    }
                    else retained = available;
                }
                catch (JsonException failure)
                {
                    invalid = failure;
                    bytes = baseBytes;
                }
            }
            // Even after invalid syntax, drain the same text source to EOF. A
            // later I/O/cancellation failure and the caller's final path/owner
            // checks retain precedence over the preliminary parse diagnosis.
            if (final) return nonWhitespace ? invalid : null;
        }
    }

    private static int Consume(byte[] bytes, int available, bool final, ref JsonReaderState state)
    {
        var reader = new Utf8JsonReader(bytes.AsSpan(0, available), final, state);
        while (reader.Read()) { }
        state = reader.CurrentState;
        return checked((int)reader.BytesConsumed);
    }
}
