using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using BookOfEternityClient.Models;

namespace BookOfEternityClient.Services;

public partial class SaveLoadService
{
    private static async Task AddManifestedMetadataAsync(ZipArchive archive, SaveMetadata metadata,
        List<SaveIntegrityManifestEntry> manifestEntries)
    {
        var path = RequireUnclaimedArchivePath(SaveMetadataArchivePath, manifestEntries);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long length;
        // The writer owns one newly created archive member. Only record its
        // hash claim after the original serializer and member close have
        // completed. Failure abandons the caller's private archive, never
        // retries a partially processed ZIP entry.
        await using (var output = archive.CreateEntry(path).Open())
        {
            using var manifested = new ManifestedMetadataWriteStream(output, hash);
            await JsonSerializer.SerializeAsync(manifested, metadata, JsonOpts);
            length = manifested.WrittenLength;
        }
        manifestEntries.Add(new(path, length, Convert.ToHexString(hash.GetHashAndReset())));
    }

    /// <summary>
    /// Validates the decoded stream's actual bytes against the opened ZIP
    /// member's length and CRC. The original entry stream is caller-owned.
    /// No seek, whole-file buffer or limit derived from a claimed length:
    /// only a physical read extent. CRC also witnesses the runtime's
    /// length-clipped view, not uncapped raw deflate for jointly forged
    /// length and CRC metadata.
    /// </summary>
    private sealed class ZipEntryExactReadStream : Stream
    {
        private readonly Stream _input;
        private readonly string _name;
        private readonly uint _expectedCrc;
        private readonly ZipPayloadCrc32 _crc = new();
        private readonly byte[] _probe = new byte[1];
        private long _remaining;
        private bool _completed;

        internal ZipEntryExactReadStream(Stream input, long length, uint expectedCrc, string name)
        {
            if (length < 0) throw new InvalidDataException($"{name} has a negative expanded length.");
            _input = input;
            _remaining = length;
            _expectedCrc = expectedCrc;
            _name = name;
        }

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
                ConfirmCompletion(_input.ReadByte() < 0);
                return 0;
            }
            int read = _input.Read(buffer[..(int)Math.Min(buffer.Length, _remaining)]);
            AcceptBytes(buffer[..read]);
            return read;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (buffer.IsEmpty || _completed) return 0;
            if (_remaining == 0)
            {
                await CompleteAsync(cancellationToken);
                return 0;
            }
            int read = await _input.ReadAsync(buffer[..(int)Math.Min(buffer.Length, _remaining)], cancellationToken);
            AcceptBytes(buffer.Span[..read]);
            return read;
        }

        internal async ValueTask CompleteAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_completed) return;
            if (_remaining != 0)
                throw new InvalidDataException($"{_name} did not consume its complete advertised expanded length.");
            var read = await _input.ReadAsync(_probe, cancellationToken);
            ConfirmCompletion(read == 0);
        }

        private void AcceptBytes(ReadOnlySpan<byte> bytes)
        {
            if (bytes.IsEmpty)
                throw new InvalidDataException($"{_name} did not match its advertised expanded length.");
            _crc.Append(bytes);
            _remaining -= bytes.Length;
        }

        private void ConfirmCompletion(bool atEof)
        {
            if (!atEof)
                throw new InvalidDataException($"{_name} exceeded its advertised expanded length.");
            if (_crc.Value != _expectedCrc)
                throw new InvalidDataException($"{_name} does not match its declared ZIP CRC-32.");
            _completed = true;
        }

        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    // Forward the original UTF-8 serializer output bytes while counting
    // and hashing only successful writes. Neither the underlying ZIP
    // entry nor the hash accumulator is owned by this wrapper.
    private sealed class ManifestedMetadataWriteStream : Stream
    {
        private readonly Stream _output;
        private readonly IncrementalHash _hash;
        internal long WrittenLength { get; private set; }

        internal ManifestedMetadataWriteStream(Stream output, IncrementalHash hash)
        {
            _output = output;
            _hash = hash;
        }

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => _output.Flush();
        public override Task FlushAsync(CancellationToken cancellationToken) => _output.FlushAsync(cancellationToken);

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
        public override void Write(ReadOnlySpan<byte> buffer)
        {
            _output.Write(buffer);
            RecordWrite(buffer);
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await _output.WriteAsync(buffer, cancellationToken);
            RecordWrite(buffer.Span);
        }

        private void RecordWrite(ReadOnlySpan<byte> bytes)
        {
            WrittenLength = checked(WrittenLength + bytes.Length);
            _hash.AppendData(bytes);
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
