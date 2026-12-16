using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using BookOfEternityClient.Configuration;
using BookOfEternityClient.Services;

namespace BookOfEternityClient.Core;

/// <summary>Checks detached browser history evidence against a single forward read of a caller-owned source.</summary>
/// <remarks>The caller validates the path/owner and completes or abandons the source. Neither a matching
/// digest nor this scanner authorizes publication, cleanup, or reuse under another owner.</remarks>
internal static class BrowserAcceptedHistoryScan
{
    internal sealed record Prefix(long Bytes, string Sha256);

    /// <summary>Checks raw prefix bytes without retaining the chapter or its unwitnessed tail.</summary>
    internal static bool VerifyPrefix(Stream source, long length, Prefix expected)
    {
        if (expected.Bytes < 0 || expected.Bytes > length) return false;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        const int chunkSize = 64 * 1024;
        var buffer = ArrayPool<byte>.Shared.Rent(chunkSize);
        try
        {
            long offset = 0;
            while (offset < length)
            {
                int read = source.Read(buffer.AsSpan(0, (int)Math.Min(chunkSize, length - offset)));
                if (read == 0) return false;
                if (offset < expected.Bytes)
                    hash.AppendData(buffer.AsSpan(0, (int)Math.Min(read, expected.Bytes - offset)));
                offset += read;
            }
            return source.ReadByte() == -1 && Convert.ToHexString(hash.GetHashAndReset()) == expected.Sha256;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
        }
    }

    /// <summary>Verifies the witnessed prefixes, the accepted boundary row, and uniqueness across the entire chapter.</summary>
    internal static bool VerifyStory(Stream source, long length, Prefix? original, Prefix accepted, string rowJson,
        string actionId, string generation, string action, int turn)
    {
        if (accepted.Bytes <= 0 || accepted.Bytes > length ||
            original is { } prior && (prior.Bytes < 0 || prior.Bytes > length))
            return false;

        var options = SharedJsonOptions.PrettyCamelCaseUnsafeRelaxed;
        var acceptedRow = StrictJsonAuthority.Deserialize<StoryEntry>(rowJson, options, "accepted browser row");
        if (acceptedRow is null || acceptedRow.RequestId != actionId || acceptedRow.SessionGeneration != generation ||
            acceptedRow.Player != action || acceptedRow.Turn != turn)
            return false;

        using var originalHash = original is null ? null : IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var acceptedHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        const int chunkSize = 64 * 1024;
        var buffer = ArrayPool<byte>.Shared.Rent(chunkSize);
        try
        {
            var line = new ArrayBufferWriter<byte>();
            long lineStart = 0;
            string? acceptedLastLine = null;
            int textMatches = 0;
            int identityMatches = 0;

            string Decode(ReadOnlySpan<byte> bytes) => lineStart == 0
                ? Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF')
                : Encoding.UTF8.GetString(bytes);

            void ObserveLine(long delimiter)
            {
                var text = Decode(line.WrittenSpan);
                if (lineStart < accepted.Bytes)
                {
                    // The stored prefix may end before LF, even inside a UTF-8
                    // sequence. Decode its own final bytes as the former prefix
                    // read did. CR belongs to the line; only LF is a separator.
                    var prefixLine = accepted.Bytes < delimiter
                        ? Decode(line.WrittenSpan[..checked((int)(accepted.Bytes - lineStart))])
                        : text;
                    if (prefixLine.Length != 0) acceptedLastLine = prefixLine;
                }
                if (text.Length != 0)
                {
                    if (textMatches < 2 && text == rowJson) textMatches++;
                    var entry = StrictJsonAuthority.Deserialize<StoryEntry>(text, options, "browser story history")
                        ?? throw new InvalidDataException("Browser story history contains a null row.");
                    if (identityMatches < 2 && entry.RequestId == actionId && entry.SessionGeneration == generation)
                        identityMatches++;
                }
                line.ResetWrittenCount();
                lineStart = delimiter + 1;
            }

            long offset = 0;
            while (offset < length)
            {
                int read = source.Read(buffer.AsSpan(0, (int)Math.Min(chunkSize, length - offset)));
                if (read == 0) return false;
                var bytes = buffer.AsSpan(0, read);
                if (original is { } witness && offset < witness.Bytes)
                    originalHash!.AppendData(bytes[..(int)Math.Min(read, witness.Bytes - offset)]);
                if (offset < accepted.Bytes)
                    acceptedHash.AppendData(bytes[..(int)Math.Min(read, accepted.Bytes - offset)]);

                int start = 0;
                while (start < read)
                {
                    int lf = bytes[start..].IndexOf((byte)'\n');
                    if (lf < 0)
                    {
                        line.Write(bytes[start..]);
                        break;
                    }
                    line.Write(bytes.Slice(start, lf));
                    ObserveLine(offset + start + lf);
                    start += lf + 1;
                }
                offset += read;
            }

            if (line.WrittenCount != 0) ObserveLine(offset);
            if (source.ReadByte() != -1) return false;
            return (original is null || Convert.ToHexString(originalHash!.GetHashAndReset()) == original.Sha256) &&
                Convert.ToHexString(acceptedHash.GetHashAndReset()) == accepted.Sha256 &&
                acceptedLastLine == rowJson && textMatches == 1 && identityMatches == 1;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
        }
    }
}
