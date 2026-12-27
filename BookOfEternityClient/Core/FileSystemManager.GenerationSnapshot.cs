using System.Text;
using System.Text.Json;

namespace BookOfEternityClient.Core;

internal sealed record LocalSessionGenerationSnapshot(TrustedLocalGeneration Binding, byte[]? Bytes);

public partial class FileSystemManager
{
    // This reader is below the generation fence: it must not verify that fence
    // or enter the ordinary canonical byte reader, which calls it in turn.
    internal LocalSessionGenerationSnapshot ReadLocalGenerationSnapshot(CanonicalWriteLease lease)
    {
        EnsureCanonicalWriteLeaseActive(lease);
        return ReadLocalGenerationSnapshotBelowWorkerFence(lease);
    }

    internal LocalSessionGenerationSnapshot ReadLocalGenerationSnapshotBelowWorkerFence(CanonicalWriteLease lease)
    {
        EnsurePhysicalCanonicalWriteLease(lease);
        return ObserveLocalGenerationSnapshotWithWait(lease);
    }

    // Read-only seed for an Init-bound helper. This observation grants no lease
    // or recovery authority; the caller must bind and revalidate it on admission.
    internal string ObserveExistingHelperGeneration() =>
        ObserveLocalGenerationSnapshotWithWait(null).Binding.Id
        ?? throw new InvalidDataException("An existing initialized session generation is required.");

    // Unlike an Init seed, this observation is already bound to one
    // authenticated independent browser original. Retain the occupied name
    // and recheck its live scope while the existing generation reader waits.
    internal string ObserveExistingHelperGenerationForIndependentRead(Action requireOriginalReadScope) =>
        ObserveLocalGenerationSnapshotWithWait(null,requireOriginalReadScope).Binding.Id
        ?? throw new InvalidDataException("An existing initialized session generation is required.");

    private sealed class GenerationRecordOpenBusy(IOException inner,
        TrustedLocalFileScope.OriginalReadIdentity? identity) : IOException("Original generation record is busy.",inner)
    {
        internal TrustedLocalFileScope.OriginalReadIdentity? Identity { get; } = identity;
    }

    // Generation is itself used to validate Main/worker authority. Never
    // re-enter the full owner fence here. The original physical lease (if
    // supplied) already excludes a cooperating writer. A seed is only an
    // untrusted observation that its caller subsequently binds and validates.
    // Both modes wait on the exact record constructor, not on the read body.
    private LocalSessionGenerationSnapshot ObserveLocalGenerationSnapshotWithWait(CanonicalWriteLease? lease,
        Action? requireOriginalReadScope=null)
    {
        // The common case is still one ordinary observation, with no new
        // progress closures, wait state or extra file/owner reads.
        requireOriginalReadScope?.Invoke();
        var captureOriginal=lease!=null||requireOriginalReadScope!=null;
        try { return ObserveLocalGenerationSnapshot(tagOrdinarySharing: true, captureOriginal: captureOriginal); }
        catch (GenerationRecordOpenBusy busy)
        {
            var originalRead = captureOriginal ? new OrdinaryContentionWait.OriginalRead() : null;
            originalRead?.MarkBusy(busy.Identity);
            return WaitForOriginalGenerationRecord(lease, originalRead,requireOriginalReadScope);
        }
    }

    private LocalSessionGenerationSnapshot WaitForOriginalGenerationRecord(CanonicalWriteLease? lease,
        OrdinaryContentionWait.OriginalRead? originalRead,Action? requireOriginalReadScope)
    {
        var contention = new OrdinaryContentionWait();
        var originalScope = OriginalParticipatingRecordWaitScope;
        var originalRecordWait = originalScope?.Current;
        var originalCommandPulse = lease?.OriginalCommandSharingWait;
        var originalCommandValidate = lease?.ValidateOriginalCommandWait;

        void ValidateOriginal()
        {
            requireOriginalReadScope?.Invoke();
            if (lease != null) EnsurePhysicalCanonicalWriteLease(lease);
            if (originalRecordWait != null)
            {
                if (originalScope is not { Active:true } || !ReferenceEquals(originalScope.Current, originalRecordWait))
                    throw new InvalidDataException("Original generation observation lost its participating reader.");
                originalRecordWait.ValidateAfterSharing();
            }
            else
            {
                if (lease != null && (!ReferenceEquals(lease.OriginalCommandSharingWait, originalCommandPulse) ||
                    !ReferenceEquals(lease.ValidateOriginalCommandWait, originalCommandValidate)))
                    throw new InvalidDataException("Original generation observation lost its command reader.");
                originalCommandValidate?.Invoke();
            }
        }

        Action? pulse = originalRecordWait != null ? originalRecordWait.ObserveSharing :
            originalCommandPulse != null ? () => originalCommandPulse().GetAwaiter().GetResult() : null;
        while (true)
        {
            ValidateOriginal();
            pulse?.Invoke();
            contention.Wait(keepAlive: pulse==null&&requireOriginalReadScope==null?null:()=>{pulse?.Invoke();ValidateOriginal();});
            ValidateOriginal();
            LocalSessionGenerationSnapshot snapshot;
            try { snapshot = ObserveLocalGenerationSnapshot(tagOrdinarySharing: true, originalRead: originalRead); }
            catch (GenerationRecordOpenBusy) { continue; }
            ValidateOriginal();
            if (!snapshot.Binding.Exists)
                throw new InvalidDataException("Original generation disappeared while observation waited.");
            return snapshot;
        }
    }

    // An unadmitted cold Load or dedicated Init seed. No scope/IPC/admission
    // is retained while observing it; later validation still checks the exact
    // generation under the original acquired lease.
    internal async Task<(string? Generation,bool Waited)> ReadColdLoadGenerationExpectationAsync(CancellationToken token,
        Func<Task>? onOriginalSharing=null)
    {
        var waited=false;
        var contention=new OrdinaryContentionWait();
        while(true)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                // A new cold root may not yet have a runtime directory. Preserve
                // the original absence semantics, but not after a witnessed hold.
                var generation=File.Exists(SessionGenerationPath)
                    ? ObserveLocalGenerationSnapshot(tagColdLoadSharing:true).Binding.Id:null;
                if(waited && generation==null)
                    throw new InvalidDataException("Original generation disappeared while Load waited.");
                return (generation,waited);
            }
            catch(GenerationRecordOpenBusy)
            {
                waited=true;
                if(onOriginalSharing!=null)await onOriginalSharing();
                await contention.WaitAsync(token,onOriginalSharing);
            }
        }
    }

    private LocalSessionGenerationSnapshot ObserveLocalGenerationSnapshot(bool tagColdLoadSharing=false,
        bool tagOrdinarySharing=false, bool captureOriginal=false,
        OrdinaryContentionWait.OriginalRead? originalRead=null)
    {
        var scope = new TrustedLocalFileScope([RuntimeRootPath]);
        TrustedLocalFileScope.OriginalReadIdentity? observed = null;
        var path = originalRead != null ? originalRead.Observe(scope, SessionGenerationPath, out observed)
            : captureOriginal ? scope.ValidateFileWithIdentity(SessionGenerationPath, out observed)
            : scope.ValidateFile(SessionGenerationPath);
        if (!File.Exists(path)) return new(TrustedLocalGeneration.Absent, null);

        FileStream streamHandle;
        try
        {
            streamHandle=new FileStream(path,FileMode.Open,FileAccess.Read,
                tagColdLoadSharing?FileShare.Read:FileShare.ReadWrite|FileShare.Delete);
        }
        catch(IOException failure) when((tagColdLoadSharing || tagOrdinarySharing) && IsSupportedConstructorSharingFailure(failure))
        {
            originalRead?.MarkBusy(observed);
            throw new GenerationRecordOpenBusy(failure, observed);
        }
        using var authority=streamHandle;
        originalRead?.VerifyOpened(scope, path, authority);
        var length=authority.Length;
        if(length is <1 or >65536)throw new InvalidDataException("Session generation authority exceeds its bounded record.");
        var bytes=new byte[(int)length];authority.ReadExactly(bytes);
        if(authority.ReadByte()!=-1)throw new InvalidDataException("Session generation authority changed while reading.");
        scope.ValidateFile(path, allowMissing: false);
        originalRead?.VerifyOpened(scope, path, authority);
        using var stream = new MemoryStream(bytes, writable: false);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var generation = ParseSessionGenerationText(reader.ReadToEnd());
        return new(TrustedLocalGeneration.Existing(generation), bytes);
    }

    // The original load reader keeps its physical open/completion contract and
    // shares only this existing BOM-decoded schema interpretation.
    internal static string ParseSessionGenerationText(string json)
    {
        try
        {
            var document = StrictJsonAuthority.Deserialize<SessionGenerationDocument>(
                json, RecoveryJsonOptions, "Session generation authority");
            if (document is null || document.SchemaVersion != 1 ||
                !Guid.TryParseExact(document.GenerationId, "N", out var parsedGeneration) ||
                !string.Equals(document.GenerationId, parsedGeneration.ToString("N"), StringComparison.Ordinal))
                throw new InvalidDataException("Session generation authority is invalid.");
            return document.GenerationId;
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Session generation authority is invalid.", ex);
        }
    }
}
