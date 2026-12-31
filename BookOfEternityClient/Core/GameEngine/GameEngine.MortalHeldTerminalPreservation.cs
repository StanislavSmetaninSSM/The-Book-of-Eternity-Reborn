using System.Text.Json;
using System.Text.Json.Nodes;
using BookOfEternityClient.Services;
using Microsoft.Extensions.Logging;

namespace BookOfEternityClient.Core;

public partial class GameEngine
{
    // This branch is not a general reader mode: it cannot accept a turn or
    // return detached authority. A genuine live original was already bound
    // before Ready changed or disappeared. Require the exact current input
    // and freshly authenticated same original independently of that signal.
    private async Task<bool> TryHoldBoundOrdinaryMortalTreatmentBeforeTerminalRefusalAsync(
        ValidatedPendingTurnSnapshotContext frame, string outcome)
    {
        if (!RealmSemantics.IsMortalRealm(frame.ProgressionControl?.CurrentRealm) ||
            frame.Manifest.BrowserActionId is not null) return false;
        string? reason;
        await using (var lease = await _fs.AcquireCanonicalWriteLeaseAsync())
        {
            using var freshReads = FileSystemManager.SuppressValidationReuse();
            var generation = _fs.ReadExistingSessionGeneration(lease);
            if (generation is null) return false;
            var manifest = await LoadPendingTurnSnapshotManifestCoreAsync(lease);
            var fresh = await LoadValidatedPendingTurnSnapshotContextCoreAsync(manifest, requireCurrentContext: false, writeLease: lease, preserveStorageFailure: true);
            if (fresh is null || fresh.Payload.ManifestPayloadHash != frame.Payload.ManifestPayloadHash ||
                fresh.SessionId != frame.SessionId || fresh.RequestId != frame.RequestId || fresh.TurnNumber != frame.TurnNumber ||
                !RealmSemantics.IsMortalRealm(fresh.ProgressionControl?.CurrentRealm) ||
                fresh.Payload.SnapshotHashMode != PendingTurnSnapshotAuthority.ExactSnapshotHashMode) return false;
            var requestText = await _fs.ReadFileAsync(lease, LiveTurnPreparationService.TurnRequestPath);
            if (requestText is null) return false;
            JsonObject? request;
            try { request = StrictJsonAuthority.Deserialize<JsonObject>(requestText, JsonOpts, "bound terminal original request"); }
            catch (Exception error) when (error is JsonException or InvalidDataException) { return false; }
            if (request?["sessionId"] is not JsonValue session || !session.TryGetValue<string>(out var sessionId) || sessionId != frame.SessionId ||
                request["requestId"] is not JsonValue requestValue || !requestValue.TryGetValue<string>(out var requestId) || requestId != frame.RequestId ||
                request["turnNumber"] is not JsonValue turnValue || !turnValue.TryGetValue<int>(out var turn) || turn != frame.TurnNumber ||
                request["playerAction"] is not JsonValue action || !action.TryGetValue<string>(out var playerAction) || playerAction != fresh.Manifest.PlayerAction ||
                request["timestamp"] is not JsonValue timestamp || !timestamp.TryGetValue<string>(out var requestTimestamp) || requestTimestamp != fresh.Manifest.RequestTimestamp ||
                !JsonNode.DeepEquals(request["progressionControl"], JsonSerializer.SerializeToNode(fresh.Manifest.ProgressionControl, JsonOpts))) return false;

            var wounds = await ReadSignedMemberAsync(WoundHistoryState.HistoryPath);
            var resources = await ReadSignedMemberAsync(ResourceMaterializationContract.HistoryPath);
            if (wounds is null || resources is null) return false;
            reason = await MortalQteDecisionPublication.InspectBoundOrdinaryHeldTerminalAsync(_fs, lease,
                wounds, resources, generation, frame.SessionId, frame.RequestId, frame.Payload.ManifestPayloadHash, frame.TurnNumber);
            ThrowIfRepairSessionReplaced(lease, generation);

            async Task<byte[]?> ReadSignedMemberAsync(string logicalPath)
            {
                if (!fresh.Payload.Files.Keys.Contains(logicalPath, StringComparer.Ordinal) ||
                    !fresh.Payload.SnapshotFileHashes.Keys.Contains(logicalPath, StringComparer.Ordinal) ||
                    !fresh.Payload.Files.TryGetValue(logicalPath, out var path) ||
                    !fresh.Payload.SnapshotFileHashes.TryGetValue(logicalPath, out var hash)) return null;
                var bytes = await _fs.ReadFileBytesAsync(lease, path);
                return bytes is not null &&
                    string.Equals(PendingTurnSnapshotAuthority.ComputeSnapshotFileHash(fresh.Payload, bytes), hash, StringComparison.OrdinalIgnoreCase)
                    ? bytes : null;
            }
        }
        if (reason is null) return false;
        _logger.LogWarning("Mortal completed publication retained before {Outcome}: {Reason}", outcome, reason);
        return PreserveAcceptedTurnForTreatmentPublicationRetry(AcceptedTurnValidationDisposition.MortalCompletedPublicationHeldBlocked);
    }
}
