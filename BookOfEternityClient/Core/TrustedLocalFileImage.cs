using System.Buffers;
using System.Security.Cryptography;

namespace BookOfEternityClient.Core;

/// <summary>Internal exact image transport; file-backed images do not grant source mutation authority.</summary>
internal sealed record TrustedLocalFileImage
{
    public required bool Exists { get; init; }
    public required byte[]? Bytes { get; init; }
    public required string? Sha256 { get; init; }

    private TrustedLocalFileScope? FileScope { get; init; }
    private string? FilePath { get; init; }
    private long FileLength { get; init; }
    private bool IsRegion { get; init; }
    private long RegionOffset { get; init; }
    private long ContainerLength { get; init; }
    internal const int CopyBufferSize = 64 * 1024;
    internal long Length => IsFileBacked ? FileLength : Bytes?.LongLength ?? 0;
    internal bool IsFileBacked => FileScope != null;

    internal static TrustedLocalFileImage FromRegion(TrustedLocalFileScope scope, string path,
        long offset, long length, long containerLength, string sha256)
    {
        if (offset < 0 || length < 0 || offset > containerLength || length > containerLength - offset)
            throw new InvalidDataException("The image region lies outside its journal.");
        return new()
        {
            Exists = true, Bytes = null, Sha256 = sha256, FileScope = scope, FilePath = path,
            FileLength = length, IsRegion = true, RegionOffset = offset, ContainerLength = containerLength
        };
    }

    internal TrustedLocalFileImage RebindJournal(string path) => IsRegion ? this with { FilePath = path } : this;

    internal void Validate()
    {
        if (!Exists)
        {
            if (Bytes != null || IsFileBacked || Sha256 != null)
                throw new InvalidDataException("An absent publication image contains data.");
            return;
        }
        if (IsFileBacked == (Bytes != null) || Sha256 == null || Length < 0)
            throw new InvalidDataException("A present publication image has invalid storage.");
        CopyTo(Stream.Null);
    }

    internal bool MatchesFile(TrustedLocalFileScope scope,string path,Action? validateOriginalWaitScope=null,Action? onOriginalSharingWait=null) =>
        MatchesExactFile(scope,path,Exists,Length,Sha256,validateOriginalWaitScope,onOriginalSharingWait);

    internal static bool MatchesExactFile(TrustedLocalFileScope scope,string path,bool expectedExists,long expectedLength,
        string? expectedSha256,Action? validateOriginalWaitScope=null,Action? onOriginalSharingWait=null,
        bool retainOccupiedIdentity=false)
    {
        if(retainOccupiedIdentity&&validateOriginalWaitScope==null)
            throw new InvalidOperationException("An occupied-file witness requires its original wait scope.");
        // This optional wait is owned by the exact current journal operation.
        // Only the final FileStream constructor can defer; no hash, image
        // source, namespace, stage, publication or recovery phase is repeated.
        var waited=false;
        var contention=new OrdinaryContentionWait();
        var occupiedRead=retainOccupiedIdentity?new OrdinaryContentionWait.OriginalRead():null;
        while(true)
        {
            if(waited)validateOriginalWaitScope!();
            TrustedLocalFileScope.OriginalReadIdentity? observed=null;
            var normalized = occupiedRead!=null
                ? occupiedRead.Observe(scope,path,out observed):scope.ValidateFile(path);
            var exists = File.Exists(normalized);
            if (exists != expectedExists) return false;
            if (!exists) return true;
            var admitted=scope.ValidateFile(normalized,allowMissing:false);
            FileStream stream;
            try
            {
                stream=OrdinaryContentionWait.OpenPublicationFile(admitted,FileMode.Open,FileAccess.Read,
                    retainOccupiedIdentity?FileShare.Read:FileShare.Read|FileShare.Delete,
                    CopyBufferSize,FileOptions.SequentialScan);
            }
            catch(IOException failure) when(validateOriginalWaitScope!=null &&
                OrdinaryContentionWait.IsPublicationConstructorSharing(failure))
            {
                occupiedRead?.MarkBusy(observed);
                waited=true;
                validateOriginalWaitScope();
                onOriginalSharingWait?.Invoke();
                contention.Wait(keepAlive:onOriginalSharingWait);
                continue;
            }
            using(stream)
            {
                if(waited)validateOriginalWaitScope!();
                occupiedRead?.VerifyOpened(scope,admitted,stream.SafeFileHandle,requireCurrentMatch:true);
                if (stream.Length != expectedLength) return false;
                var hash = Convert.ToHexString(SHA256.HashData(stream));
                scope.ValidateFile(normalized, allowMissing: false);
                occupiedRead?.VerifyOpened(scope,admitted,stream.SafeFileHandle,requireCurrentMatch:true);
                if(waited)validateOriginalWaitScope!();
                return stream.Position == expectedLength && stream.Length == expectedLength && hash == expectedSha256;
            }
        }
    }

    internal static TrustedLocalFileImage FromBytes(byte[]? bytes)
    {
        var snapshot = bytes?.ToArray();
        return new()
        {
            Exists = snapshot != null, Bytes = snapshot,
            Sha256 = snapshot == null ? null : Convert.ToHexString(SHA256.HashData(snapshot))
        };
    }

    internal static TrustedLocalFileImage CaptureFile(TrustedLocalFileScope scope, string path)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var normalized = scope.ValidateFile(path, allowMissing: false);
        using var source = OpenFile(scope, normalized);
        var length = source.Length;
        var hash = Convert.ToHexString(SHA256.HashData(source));
        if (source.Position != length || source.Length != length)
            throw new InvalidDataException("The image source length changed during capture.");
        scope.ValidateFile(normalized, allowMissing: false);
        return new()
        {
            Exists = true, Bytes = null, Sha256 = hash,
            FileScope = scope, FilePath = normalized, FileLength = length
        };
    }

    // A closed, lease-observed source is not assumed immutable. Every later
    // image read still checks complete length and digest before publication.
    internal static TrustedLocalFileImage FromObservedFile(TrustedLocalFileScope scope, string path,
        long length, string sha256) => new()
    {
        Exists = true, Bytes = null, Sha256 = sha256,
        FileScope = scope, FilePath = scope.ValidateFile(path, allowMissing: false), FileLength = length
    };

    internal void CopyTo(Stream destination,Action? validateOriginalSourceWait=null)
    {
        ArgumentNullException.ThrowIfNull(destination);
        if (!Exists) throw new InvalidOperationException("An absent image has no stream.");
        using var source = OpenRead(validateOriginalSourceWait);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = ArrayPool<byte>.Shared.Rent(CopyBufferSize);
        try
        {
            var remaining = Length;
            while (remaining > 0)
            {
                var count = source.Read(buffer, 0, (int)Math.Min(CopyBufferSize, remaining));
                if (count == 0) throw new InvalidDataException("The image source was truncated.");
                hash.AppendData(buffer, 0, count);
                destination.Write(buffer, 0, count);
                remaining -= count;
            }
            if (source.ReadByte() != -1 || Convert.ToHexString(hash.GetHashAndReset()) != Sha256)
                throw new InvalidDataException("The image source no longer matches its captured bytes.");
            FileScope?.ValidateFile(FilePath!, allowMissing: false);
        }
        finally { ArrayPool<byte>.Shared.Return(buffer, clearArray: true); }
    }

    internal Stream OpenRead(Action? validateOriginalSourceWait=null)
    {
        if (!Exists) throw new InvalidOperationException("An absent image has no stream.");
        if (!IsFileBacked)
            return new MemoryStream(Bytes ?? throw new InvalidDataException("The present image has no bytes."), writable: false);
        var stream = OpenFile(FileScope!, FilePath!,validateOriginalSourceWait);
        if (stream.Length != (IsRegion ? ContainerLength : FileLength))
        {
            stream.Dispose();
            throw new InvalidDataException("The image source length changed after capture.");
        }
        if (!IsRegion) return stream;
        stream.Position = RegionOffset;
        return new RegionReadStream(stream, FileLength);
    }

    private static FileStream OpenFile(TrustedLocalFileScope scope, string path,Action? validateOriginalSourceWait=null)
    {
        var waited=false;
        var contention=new OrdinaryContentionWait();
        while(true)
        {
            if(waited)validateOriginalSourceWait!();
            var exact=scope.ValidateFile(path,allowMissing:false);
            FileStream source;
            try{source=OrdinaryContentionWait.OpenPublicationFile(exact,FileMode.Open,FileAccess.Read,
                FileShare.Read|FileShare.Delete,CopyBufferSize,FileOptions.SequentialScan);}
            catch(IOException failure) when(validateOriginalSourceWait!=null &&
                OrdinaryContentionWait.IsPublicationConstructorSharing(failure))
            {
                waited=true;validateOriginalSourceWait();contention.Wait();continue;
            }
            try{if(waited)validateOriginalSourceWait!();return source;}
            catch{source.Dispose();throw;}
        }
    }

    private sealed class RegionReadStream(Stream source, long length) : Stream
    {
        private long _position;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position { get => _position; set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override int Read(Span<byte> buffer)
        {
            var read = source.Read(buffer[..(int)Math.Min(buffer.Length, length - _position)]);
            _position += read;
            return read;
        }
        protected override void Dispose(bool disposing) { if (disposing) source.Dispose(); base.Dispose(disposing); }
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
