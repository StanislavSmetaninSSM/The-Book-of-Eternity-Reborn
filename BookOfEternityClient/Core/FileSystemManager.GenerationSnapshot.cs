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
        return ObserveLocalGenerationSnapshot();
    }

    // Read-only seed for an Init-bound helper. This observation grants no lease
    // or recovery authority; the caller must bind and revalidate it on admission.
    internal string ObserveExistingHelperGeneration() =>
        ObserveLocalGenerationSnapshot().Binding.Id
        ?? throw new InvalidDataException("An existing initialized session generation is required.");

    private sealed class ColdLoadGenerationOpenBusy(IOException inner) : IOException("Original generation record is busy.",inner);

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
            catch(ColdLoadGenerationOpenBusy)
            {
                waited=true;
                if(onOriginalSharing!=null)await onOriginalSharing();
                await contention.WaitAsync(token,onOriginalSharing);
            }
        }
    }

    private LocalSessionGenerationSnapshot ObserveLocalGenerationSnapshot(bool tagColdLoadSharing=false)
    {
        var scope = new TrustedLocalFileScope([RuntimeRootPath]);
        var path = scope.ValidateFile(SessionGenerationPath);
        if (!File.Exists(path)) return new(TrustedLocalGeneration.Absent, null);

        FileStream streamHandle;
        try
        {
            streamHandle=new FileStream(path,FileMode.Open,FileAccess.Read,
                tagColdLoadSharing?FileShare.Read:FileShare.ReadWrite|FileShare.Delete);
        }
        catch(IOException failure) when(tagColdLoadSharing && IsSupportedConstructorSharingFailure(failure))
        {
            throw new ColdLoadGenerationOpenBusy(failure);
        }
        using var authority=streamHandle;
        var length=authority.Length;
        if(length is <1 or >65536)throw new InvalidDataException("Session generation authority exceeds its bounded record.");
        var bytes=new byte[(int)length];authority.ReadExactly(bytes);
        if(authority.ReadByte()!=-1)throw new InvalidDataException("Session generation authority changed while reading.");
        scope.ValidateFile(path, allowMissing: false);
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
