using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using BookOfEternityClient.Configuration;
using BookOfEternityClient.Core;
using BookOfEternityClient.Models;

namespace BookOfEternityClient.Services;

internal sealed partial class MortalJointRepairCheckpoint
{
    private const string GuidedAcceptedKind = "mortal_qte_guided_guaranteed_first_accepted";
    private const string GuidedRejectedKind = "mortal_qte_guided_guaranteed_severity_repair";
    private static readonly string[] GuidedFields = Fields
        .Select(name => name switch { "rejectedDraftBase64" => "sourceDraftBase64", "rejectedDraftHash" => "sourceDraftHash", _ => name })
        .Concat(new[] { "interfaceObservationProtocolVersion", "guidedInputFingerprint", "guidedHoldBase64", "guidedHoldHash" }).ToArray();

    // The two source kinds intentionally use different packet cardinality. A legal
    // first response is not a rejected response and never mints a repair receipt.
    private static ReadResult ParseGuided(JsonElement root)
    {
        if (!root.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal)
                .SequenceEqual(GuidedFields.Order(StringComparer.Ordinal)) ||
            root.GetProperty("interfaceObservationProtocolVersion").GetInt32() != 1 ||
            root.GetProperty("turnNumber").GetInt32() < 0)
            return Refuse("guided_shape", "One complete closed guided joint checkpoint is required.");
        var kind = root.GetProperty("kind").GetString();
        if (kind is not (GuidedAcceptedKind or GuidedRejectedKind))
            return Refuse("guided_kind", "The guided joint source must be first accepted or genuinely rejected.");
        foreach (var name in GuidedFields.Except(["schemaVersion", "turnNumber", "interfaceObservationProtocolVersion",
                     "packetFingerprints", "receiptFingerprints"]))
        {
            var value = root.GetProperty(name).GetString();
            if (string.IsNullOrWhiteSpace(value) ||
                name.EndsWith("Hash", StringComparison.Ordinal) && !IsContentHash(value) ||
                (name.EndsWith("Fingerprint", StringComparison.Ordinal) || name == "fingerprint") &&
                !ResourceMaterializationContract.IsAuthorityFingerprint(value))
                return Refuse("guided_field", "Invalid guided joint checkpoint field: " + name);
        }
        int count = kind == GuidedAcceptedKind ? 0 : 1;
        foreach (var name in new[] { "packetFingerprints", "receiptFingerprints" })
        {
            var values = root.GetProperty(name);
            if (values.ValueKind != JsonValueKind.Array || values.GetArrayLength() != count ||
                values.EnumerateArray().Any(value => !ResourceMaterializationContract.IsAuthorityFingerprint(value.GetString())))
                return Refuse("guided_wave", "Guided source kind and actual repair wave cardinality disagree.");
        }
        foreach (var (blob, hash) in new[] { ("sourceDraftBase64", "sourceDraftHash"), ("narrativeBase64", "narrativeHash"), ("guidedHoldBase64", "guidedHoldHash") })
        {
            var encoded = root.GetProperty(blob).GetString()!;
            if (encoded.Length > MaximumBlobBytes * 2) return Refuse("blob", "Checkpoint blob limit exceeded.");
            var bytes = Convert.FromBase64String(encoded);
            if (bytes.Length is 0 or > MaximumBlobBytes || Hash(bytes) != root.GetProperty(hash).GetString())
                return Refuse("blob", "Retained guided source blob differs from its digest.");
            _ = Root(bytes, blob);
        }
        if (GuidedFingerprint(root) != root.GetProperty("fingerprint").GetString())
            return Refuse("guided_fingerprint", "The closed guided checkpoint fingerprint differs.");
        return new(new MortalJointRepairCheckpoint(JsonNode.Parse(root.GetRawText())!.AsObject()), Array.Empty<ValidationIssue>());
    }

    private static string GuidedFingerprint(JsonElement root)
    {
        var values = new List<string?> { "book_of_eternity.mortal_joint_repair_checkpoint.v3" };
        foreach (var name in GuidedFields.Where(name => name != "fingerprint"))
        {
            var value = root.GetProperty(name);
            values.Add(name);
            if (value.ValueKind == JsonValueKind.Array) values.AddRange(value.EnumerateArray().Select(item => item.GetString()));
            else values.Add(value.ValueKind == JsonValueKind.Number ? value.GetInt32().ToString(CultureInfo.InvariantCulture) : value.GetString());
        }
        return WoundAcceptedTurnFingerprintWriter.Compute(values);
    }

    // This stage is read-only. The caller must subsequently install/reconstruct
    // the exact graph with the existing common publication owner. No caching of
    // a lease, held claim, adapter verdict or mutable pending bytes is permitted.
    internal static async Task<ReadResult> CaptureGuidedFirstAsync(FileSystemManager files,
        FileSystemManager.CanonicalWriteLease lease, string sessionId, string requestId, string snapshotToken, int expectedTurn)
    {
        files.EnsureCanonicalWriteLeaseActive(lease);
        try
        {
            var source = MortalQteWoundOpportunityProjection.ReadSnapshot(files, lease);
            var generation = files.ReadLocalGenerationSnapshot(lease).Binding.Id;
            if (source.Realm != "mortal_world" || source.SessionId != sessionId || source.RequestId != requestId ||
                source.SnapshotToken != snapshotToken || source.TurnNumber != expectedTurn || string.IsNullOrWhiteSpace(generation))
                return Refuse("guided_binding", "The actual guided original and physical generation must match the current frame.");
            var command = await files.ReadFileBytesAsync(lease, AcceptedMechanicsPlan.WoundCommandPath);
            var holdBytes = await files.ReadFileBytesAsync(lease, WoundAcceptedTurnSnapshotContract.PendingResolutionPath);
            var draftBytes = await files.ReadFileBytesAsync(lease, MortalWoundOpportunityAdapter.DecisionPath);
            var sceneBytes = await files.ReadFileBytesAsync(lease, "output/narrative_response.json");
            if (command is null || holdBytes is null || draftBytes is null || sceneBytes is null)
                return Refuse("guided_input_missing", "Exact guided command, pre-GM hold, decision and narrative are required.");
            var input = Root(command, "guided joint command");
            var hold = Root(holdBytes, "guided joint initial hold");
            if (!MortalWoundGuidedTreatmentInputCodec.IsKind(input) ||
                hold.Count != 7 || hold["guidedTreatmentRequest"] is not JsonObject heldRow ||
                hold["repairPackets"] is not JsonArray { Count: 0 } || hold["repairReceipts"] is not JsonArray { Count: 0 })
                return Refuse("guided_hold_shape", "The first guided joint admission requires its original retained hold, not a legacy submission or wave.");
            var control = source.ReadOriginalControl()?.Deserialize<ProgressionControl>()
                ?? throw new InvalidDataException("The original has no actual progression control.");
            var admitted = await WoundApplicationService.ResolveMortalTreatmentInputAsync(files, lease,
                new(sessionId, requestId, expectedTurn, control), requireRetained: true);
            var owner = admitted.Owner;
            var request = admitted.Request;
            var coordinates = request.Coordinates;
            owner.RequireOriginalGuidedTreatmentRequest(request);
            if (request.Mode != "guaranteed" || coordinates.TargetKind != "player" || coordinates.TargetId != "player_current" ||
                coordinates.SessionGeneration != generation || coordinates.SnapshotToken != snapshotToken ||
                heldRow["requestFingerprint"]?.GetValue<string>() != request.RequestFingerprint)
                return Refuse("guided_hold_binding", "The exact retained player guaranteed request must belong to the actual current original.");
            var history = new WoundHistoryParseResult(owner.History, Array.Empty<ValidationIssue>());
            var resolved = MortalWoundTreatmentPlanner.CreateGuaranteedAttempt(request, history, owner.CurrentWound, owner);
            if (resolved.Disposition != "Resolved" || resolved.Resolution is not { } resolution)
                return new(null, resolved.Issues.Count == 0 ? Refuse("guided_resolution", "The exact retained guided request cannot resolve.").Issues : resolved.Issues);
            var finalization = MortalWoundTreatmentResourceComposer.Finalize(resolution);
            if (!finalization.IsValid) return new(null, finalization.Issues);
            MortalJointAcceptedOutputBasis.RequireNormalizedNarrative(sceneBytes);
            var scene = Root(sceneBytes, "guided joint narrative");
            var draft = Root(draftBytes, "guided joint source decision");
            var text = scene["response"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(text) || draft["decision"]?.GetValue<string>() != "materialize")
                return Refuse("guided_decision_kind", "Only one actual nonempty materialize decision and scene participate.");
            var composed = MortalWoundOpportunityAdapter.ComposeQteAcceptedResponse(files, lease, Text(draftBytes), text,
                out var replay, out var opportunity);
            if (composed is null || replay is not null || opportunity is null || opportunity.WorseningTarget is not null)
                return Refuse("guided_source", "One real unconsumed independent CREATE opportunity is required.", sourceResult: composed);
            WoundRepairPacket? packet = null;
            IReadOnlyList<ValidationIssue> issues = Array.Empty<ValidationIssue>();
            if (composed.Success)
            {
                if (composed.Transitions.Count != 1 || composed.Transitions[0].Kind != "create" ||
                    composed.MaterializedOpportunities.Count != 1 || composed.CommandRoot is null)
                    return Refuse("guided_create", "The ordinary adapter must admit exactly one independent CREATE.");
            }
            else
            {
                issues = composed.Issues;
                if (issues.Count == 0 || issues.Any(issue => issue.Code != "wound_severity_above_opportunity" ||
                    issue.WoundRepairContext is null || !WoundRepairPacketBuilder.IsRepairableIssue(issue)))
                    return Refuse("guided_severity_only", "Only the actual bounded severity rejection may mint this wave.", sourceResult: composed);
                var packets = WoundRepairPacketBuilder.Build(issues);
                if (packets.Count != 1 || !packets[0].MatchesOpportunity(opportunity) || !packets[0].MatchesRejectedDecision(draft))
                    return Refuse("guided_packet", "The rejected draft must yield one genuine source-bound packet.");
                packet = packets[0];
            }
            var occurrences = MortalWoundOccurrenceState.Parse(Text(source.ReadRequiredBytes(MortalWoundOccurrenceState.StatePath)),
                MortalWoundOccurrenceState.StatePath);
            if (!occurrences.IsValid || occurrences.State is null || occurrences.State.Occurrences.Count != 1 ||
                occurrences.State.Occurrences[0].OpportunityRef != opportunity.PublicRef)
                return Refuse("guided_occurrence", "Exactly one actual signed occurrence must bind this opportunity.");
            var occurrence = occurrences.State.Occurrences[0];
            if (occurrence.AcceptedEvents.Count(value => value.EventRef == opportunity.EventRef) != 1)
                return Refuse("guided_event", "The actual event must be unique in its signed source vector.");
            var manifest = await files.ReadFileBytesAsync(lease, LiveTurnPreparationService.PendingTurnSnapshotManifestPath);
            var authority = await files.ReadFileBytesAsync(lease, PendingTurnSnapshotAuthority.AuthorityPath);
            if (manifest is null || authority is null) return Refuse("guided_original", "The actual original manifest and authority are required.");
            var pending = hold.DeepClone().AsObject();
            var receipts = new JsonArray(); var packetsJson = new JsonArray();
            if (packet is not null)
            {
                packetsJson.Add(packet.ToJsonObject());
                var receipt = packet.CreateReceipt();
                receipts.Add(new JsonObject { ["sessionId"] = receipt.SessionId, ["requestId"] = receipt.RequestId,
                    ["snapshotToken"] = receipt.SnapshotToken, ["candidateRef"] = receipt.CandidateRef,
                    ["semanticFingerprint"] = receipt.SemanticFingerprint });
                if (!WoundRepairPacketBuilder.IsValidPersistedRepairWave(JsonSerializer.SerializeToElement(packetsJson),
                    JsonSerializer.SerializeToElement(receipts), sessionId, requestId, snapshotToken))
                    return Refuse("guided_wave", "The guided source's real packet and receipt disagree.");
            }
            pending["repairPackets"] = packetsJson;
            pending["repairReceipts"] = receipts;
            var root = new JsonObject
            {
                ["schemaVersion"] = 3, ["kind"] = packet is null ? GuidedAcceptedKind : GuidedRejectedKind,
                ["interfaceObservationProtocolVersion"] = 1, ["sessionGeneration"] = generation,
                ["sessionId"] = sessionId, ["requestId"] = requestId, ["snapshotToken"] = snapshotToken, ["turnNumber"] = expectedTurn,
                ["originalManifestHash"] = Hash(manifest), ["originalAuthorityHash"] = Hash(authority),
                ["opportunityRef"] = opportunity.PublicRef, ["sourceOperationKey"] = occurrence.ProducerOperationKey,
                ["sourceEventRef"] = opportunity.EventRef, ["sourceFingerprint"] = MortalWoundOccurrenceState.ComputeOccurrenceFingerprint(occurrence),
                ["opportunityFingerprint"] = WoundOpportunityAuthority.RecomputeAuthorityFingerprint(opportunity),
                ["operationKey"] = coordinates.OperationKey, ["attemptId"] = coordinates.AttemptId, ["requestFingerprint"] = request.RequestFingerprint,
                ["commandHash"] = Hash(command), ["guidedInputFingerprint"] = MortalWoundGuidedTreatmentInputCodec.Fingerprint(input),
                ["guidedHoldBase64"] = Convert.ToBase64String(holdBytes), ["guidedHoldHash"] = Hash(holdBytes),
                ["sourceDraftBase64"] = Convert.ToBase64String(draftBytes), ["sourceDraftHash"] = Hash(draftBytes),
                ["narrativeBase64"] = Convert.ToBase64String(sceneBytes), ["narrativeHash"] = Hash(sceneBytes),
                ["packetFingerprints"] = new JsonArray(packet is null ? Array.Empty<JsonNode?>() : new JsonNode?[] { JsonValue.Create(packet.SemanticFingerprint) }),
                ["receiptFingerprints"] = new JsonArray(receipts.Select(receipt => (JsonNode?)JsonValue.Create(receipt!["semanticFingerprint"]!.GetValue<string>())).ToArray())
            };
            root["fingerprint"] = GuidedFingerprint(JsonSerializer.SerializeToElement(root));
            var parsed = Parse(JsonSerializer.SerializeToElement(root));
            if (!parsed.IsValid || parsed.Checkpoint is null) return parsed;
            pending["jointRepairCheckpoint"] = root.DeepClone();
            return new(parsed.Checkpoint, Array.Empty<ValidationIssue>(), new RejectedCapture(CaptureIssuer, files, lease,
                parsed.Checkpoint, source, owner, request, resolution, opportunity, packet, command, pending, issues));
        }
        catch (Exception error) when (error is JsonException or InvalidDataException or InvalidOperationException or ArgumentException or IOException)
        { return Refuse("guided_input_invalid", error.Message, caughtException: error); }
    }
}
