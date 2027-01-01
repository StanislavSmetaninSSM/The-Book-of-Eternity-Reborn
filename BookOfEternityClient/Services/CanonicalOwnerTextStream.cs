using System.Security.Cryptography;
using System.Text;
using BookOfEternityClient.Core;

namespace BookOfEternityClient.Services;

// Raw byte identity is separate from the typed semantic owner check.
// The existing owner contracts still consume a complete actual text value;
// this removes a whole expanded byte buffer and arbitrary size cap, not
// managed string/JSON memory requirements.
internal sealed record CanonicalOwnerTextAdmission(string Text, long Length, string Sha256);

internal static class CanonicalOwnerTextStream
{
    internal static async Task<CanonicalOwnerTextAdmission> ReadAsync(Stream source, long length,
        string canonicalPath, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (length < 0)
            throw new InvalidDataException($"Canonical state '{canonicalPath}' has a negative expanded length.");

        var encoding = new UTF8Encoding(false, true);
        var decoder = encoding.GetDecoder();
        var bytes = new byte[TrustedLocalFileImage.CopyBufferSize];
        var chars = new char[encoding.GetMaxCharCount(bytes.Length)];
        var text = new StringBuilder();
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long remaining = length;
        try
        {
            int prefixLength = (int)Math.Min(3L, remaining);
            int prefixRead = 0;
            while (prefixRead < prefixLength)
            {
                int read = await source.ReadAsync(bytes.AsMemory(prefixRead, prefixLength - prefixRead), cancellationToken);
                if (read == 0) throw ExtentFailure();
                prefixRead += read;
            }
            hash.AppendData(bytes.AsSpan(0, prefixLength));
            remaining -= prefixLength;
            bool bom = prefixLength == 3 && bytes[0] == 0xef && bytes[1] == 0xbb && bytes[2] == 0xbf;
            Decode(decoder, bytes, bom ? 3 : 0, bom ? 0 : prefixLength, chars, text, remaining == 0);

            while (remaining > 0)
            {
                int wanted = (int)Math.Min(bytes.Length, remaining);
                int read = await source.ReadAsync(bytes.AsMemory(0, wanted), cancellationToken);
                if (read == 0) throw ExtentFailure();
                hash.AppendData(bytes.AsSpan(0, read));
                remaining -= read;
                Decode(decoder, bytes, 0, read, chars, text, remaining == 0);
            }
            if (await source.ReadAsync(bytes.AsMemory(0, 1), cancellationToken) != 0)
                throw new InvalidDataException($"Canonical state '{canonicalPath}' exceeded its advertised expanded length.");
            return new(text.ToString(), length, Convert.ToHexString(hash.GetHashAndReset()));
        }
        catch (DecoderFallbackException failure)
        {
            throw new InvalidDataException($"Canonical resource state '{canonicalPath}' is not valid UTF-8.", failure);
        }

        InvalidDataException ExtentFailure() =>
            new($"Canonical state '{canonicalPath}' did not match its advertised expanded length.");
    }

    private static void Decode(Decoder decoder, byte[] bytes, int start, int count,
        char[] chars, StringBuilder text, bool complete)
    {
        var input = bytes.AsSpan(start, count);
        bool done;
        do
        {
            decoder.Convert(input, chars, complete, out int consumed, out int produced, out done);
            text.Append(chars, 0, produced);
            input = input[consumed..];
        } while (!done);
    }

    internal static async Task<CanonicalOwnerTextAdmission?> ReadOrdinaryAsync(FileSystemManager files,
        FileSystemManager.CanonicalWriteLease lease, string path)
    {
        var source = await files.OpenOrdinaryReadFileAsync(lease, path,
            retryTransientOpen: true, waitForExactSharing: true);
        if (source == null) return null;
        await using (source)
        {
            try
            {
                var result = await ReadAsync(source.Stream, source.Length, path);
                source.Complete();
                return result;
            }
            catch
            {
                source.Abandon();
                throw;
            }
        }
    }
}
