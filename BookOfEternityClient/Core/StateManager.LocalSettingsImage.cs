using System.Security.Cryptography;
using System.Text;

namespace BookOfEternityClient.Core;

public partial class StateManager
{
    internal sealed record LocalSettingsImageText(string Text, Encoding Encoding, bool HasPreamble);

    // Same encoding detection as the existing byte[] settings decoder.
    // Bind all decoded text to the entire exact source, without allocating a
    // second expanded byte[] or inferring a new encoding restriction.
    internal static LocalSettingsImageText ReadLocalSettingsImage(TrustedLocalFileImage image)
    {
        using var source = image.OpenRead();
        using var exact = new ConfigImageReadStream(source, image);
        using var reader = new StreamReader(exact, Encoding.UTF8, detectEncodingFromByteOrderMarks: true,
            bufferSize: TrustedLocalFileImage.CopyBufferSize, leaveOpen: true);
        var text = reader.ReadToEnd();
        exact.Complete();
        var encoding = reader.CurrentEncoding;
        var preamble = encoding.GetPreamble();
        return new(text, encoding, preamble.Length != 0 && exact.HasPrefix(preamble));
    }

    // Prepare only the intentional local preference change. Keep original
    // archive source immutable and preserve every non-target byte, including
    // BOM, escape spelling, unknown properties, layout and line endings.
    internal static TrustedLocalFileImage CreateReviewerPreferenceImage(TrustedLocalFileImage original,
        TrustedLocalFileScope scope, string destination, bool enabled)
    {
        var decoded = ReadLocalSettingsImage(original);
        var (startChar, endChar, replacement) = FindReviewerPreferencePatch(decoded.Text, enabled);
        var encoding = decoded.Encoding;
        var preamble = decoded.HasPreamble ? encoding.GetPreamble() : Array.Empty<byte>();
        long start, end;
        // The legacy edit requires reversible encoding even when the
        // decoder can substitute malformed characters. Validate that same
        // requirement in chunks, with a full raw digest/extent join.
        using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
        {
            hash.AppendData(preamble);
            start = checked(preamble.LongLength +
                HashEncodedSegment(decoded.Text.AsSpan(0, startChar), encoding, hash));
            end = checked(start + HashEncodedSegment(decoded.Text.AsSpan(startChar, endChar - startChar), encoding, hash));
            var length = checked(end + HashEncodedSegment(decoded.Text.AsSpan(endChar), encoding, hash));
            if (length != original.Length || Convert.ToHexString(hash.GetHashAndReset()) != original.Sha256)
                throw new InvalidDataException("Archived config encoding is not reversible.");
        }
        var bytes = encoding.GetBytes(replacement);
        var path = scope.ValidateFile(destination);
        using var output = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
            TrustedLocalFileImage.CopyBufferSize, FileOptions.SequentialScan);
        using (var splice = new ConfigSpliceStream(output, start, end, bytes))
        {
            original.CopyTo(splice);
            splice.Complete(original.Length);
        }
        output.Flush(flushToDisk: true);
        var expectedLength = checked(original.Length - (end - start) + bytes.LongLength);
        if (output.Length != expectedLength)
            throw new InvalidDataException("Derived config did not match the authorized edit extent.");
        output.Position = 0;
        var actualHash = Convert.ToHexString(SHA256.HashData(output));
        return TrustedLocalFileImage.FromObservedFile(scope, path, output.Length, actualHash);
    }

    private static long HashEncodedSegment(ReadOnlySpan<char> characters, Encoding encoding, IncrementalHash hash)
    {
        // These segments meet at ASCII Boolean or closing-brace token
        // boundaries; no surrogate pair can straddle a segment boundary.
        var encoder = encoding.GetEncoder();
        var buffer = new byte[TrustedLocalFileImage.CopyBufferSize];
        long count = 0;
        bool completed;
        do
        {
            encoder.Convert(characters, buffer.AsSpan(), flush: true, out var charsUsed, out var bytesUsed, out completed);
            hash.AppendData(buffer.AsSpan(0, bytesUsed));
            count = checked(count + bytesUsed);
            characters = characters[charsUsed..];
        } while (!completed);
        return count;
    }

    private sealed class ConfigImageReadStream(Stream source, TrustedLocalFileImage image) : Stream
    {
        private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        private readonly byte[] _prefix = new byte[4];
        private long _remaining = image.Length;
        private int _prefixCount;
        private bool _completed;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override int Read(Span<byte> buffer)
        {
            if (buffer.IsEmpty || _completed) return 0;
            if (_remaining == 0)
            {
                Complete();
                return 0;
            }
            var count = source.Read(buffer[..(int)Math.Min(buffer.Length, _remaining)]);
            if (count == 0)
                throw new InvalidDataException("config.json image was truncated.");
            var prefix = Math.Min(count, _prefix.Length - _prefixCount);
            buffer[..prefix].CopyTo(_prefix.AsSpan(_prefixCount));
            _prefixCount += prefix;
            _hash.AppendData(buffer[..count]);
            _remaining -= count;
            return count;
        }
        internal bool HasPrefix(ReadOnlySpan<byte> prefix) => _prefix.AsSpan(0, _prefixCount).StartsWith(prefix);
        internal void Complete()
        {
            if (_completed) return;
            if (_remaining != 0 || source.ReadByte() != -1 ||
                Convert.ToHexString(_hash.GetHashAndReset()) != image.Sha256)
                throw new InvalidDataException("config.json image differs from its captured bytes.");
            _completed = true;
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) _hash.Dispose();
            base.Dispose(disposing);
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Flush() => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class ConfigSpliceStream(Stream output, long start, long end, byte[] replacement) : Stream
    {
        private long _position;
        private bool _inserted;
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
        public override void Write(ReadOnlySpan<byte> buffer)
        {
            var count = buffer.Length;
            var prefix = (int)Math.Clamp(start - _position, 0, count);
            output.Write(buffer[..prefix]);
            if (!_inserted && checked(_position + count) >= start)
            {
                output.Write(replacement);
                _inserted = true;
            }
            var suffix = (int)Math.Clamp(end - _position, 0, count);
            output.Write(buffer[suffix..]);
            _position = checked(_position + count);
        }
        internal void Complete(long expectedLength)
        {
            if (!_inserted || _position != expectedLength || start < 0 || end < start || end > _position)
                throw new InvalidDataException("Unable to apply exact reviewer preference splice.");
        }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Flush() => output.Flush();
    }
}
