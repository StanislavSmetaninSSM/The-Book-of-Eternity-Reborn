using System.Text.Json;
using System.Text.Json.Nodes;
using BookOfEternityClient.Core;

namespace BookOfEternityClient.Services;

internal static partial class MortalQteDecisionPublication
{
    // Only a no-write preservation reason is returned. The original byte
    // arguments must be freshly authenticated by the caller under this lease.
    internal static async Task<string?> InspectBoundOrdinaryHeldTerminalAsync(FileSystemManager fs,
        FileSystemManager.CanonicalWriteLease lease, byte[] originalWounds, byte[] originalResources,
        string generation, string sessionId, string requestId, string snapshotToken, int turn)
    {
        fs.EnsureCanonicalWriteLeaseActive(lease);
        var currentBytes = await fs.ReadFileBytesAsync(lease, WoundHistoryState.HistoryPath);
        if (currentBytes is null || currentBytes.AsSpan().SequenceEqual(originalWounds)) return null;
        var original = WoundHistoryState.Parse(CanonicalJsonUtf8.DecodeOneOptionalBom(originalWounds), WoundHistoryState.HistoryPath);
        var current = WoundHistoryState.Parse(CanonicalJsonUtf8.DecodeOneOptionalBom(currentBytes), WoundHistoryState.HistoryPath);
        if (!original.IsValid || !current.IsValid || original.State is not { } prior || current.State is not { } after ||
            after.Transitions.Count != prior.Transitions.Count + 1) return null;
        var priorRows = JsonNode.Parse(WoundHistoryState.SerializeCanonical(prior))!.AsObject()["transitions"]!.AsArray();
        var currentRows = JsonNode.Parse(WoundHistoryState.SerializeCanonical(after))!.AsObject()["transitions"]!.AsArray();
        if (priorRows.Where((row, index) => !JsonNode.DeepEquals(row, currentRows[index])).Any()) return null;
        var appended = after.Transitions[^1];
        if (appended.TreatmentResult is not { } result || appended.Kind != "treat" ||
            appended.Ordinal != prior.NextOrdinal || appended.Turn != turn ||
            !prior.Transitions.Any(row => row.WoundId == appended.WoundId)) return null;
        var request = result.Request;
        var coordinate = request.Coordinates;
        if (request.Mode != "guaranteed" || request.ResourceAuthority.ReservationDisposition != "held" ||
            coordinate.Purpose != "treatment" || coordinate.Realm != "mortal_world" ||
            coordinate.SessionGeneration != generation || coordinate.SessionId != sessionId ||
            coordinate.RequestId != requestId || coordinate.SnapshotToken != snapshotToken || coordinate.Turn != turn ||
            coordinate.WoundId != appended.WoundId || coordinate.OperationKey != appended.OperationKey ||
            coordinate.AttemptId != appended.AttemptId ||
            await fs.ReadFileBytesAsync(lease, AcceptedMechanicsPlan.WoundCommandPath) is not null) return null;
        var finalization = MortalWoundTreatmentResourceComposer.RecomputePersistedGuaranteedFinalization(result);
        if (finalization is null || finalization.Consumptions.Count == 0 ||
            finalization.Consumptions.Any(intent => intent.Kind != "resource_quantity")) return null;

        // Exact newly appended same-frame terminal result is already durable.
        // An inconsistent debit readback must not authorize destruction of that
        // row; distinguish its integrity conflict from a fully verified debit.
        try
        {
            await ValidatePublishedTreatmentResourcesAsync(fs, lease, () => originalResources, turn, result, finalization,
                requireNewReceiptSuffix: true);
        }
        catch (Exception error) when (error is not CoordinatedStatePublicationUncertainException &&
            error is (InvalidDataException or JsonException or InvalidOperationException or FormatException))
        {
            return "same_frame_guaranteed_treatment_resource_integrity_conflict: " + error.Message;
        }
        return "exact_same_frame_guaranteed_treatment";
    }
}
