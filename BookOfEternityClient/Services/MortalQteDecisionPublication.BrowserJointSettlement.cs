using System.Text.Json;
using System.Text.Json.Nodes;
using BookOfEternityClient.Configuration;
using BookOfEternityClient.Core;
using BookOfEternityClient.Models;

namespace BookOfEternityClient.Services;

internal static partial class MortalQteDecisionPublication
{
    // Detached post-retirement DATA verification, never original admission or
    // publication authority. The accepted receipt is created only by the live
    // full joint proof. The original header images are retained in the phase
    // marker, and must match the actual detached browser original exactly.
    internal static async Task RequireBrowserJointSettlementAsync(PendingPlayerActionService.Staged staged,
        GameEngine.PendingTurnSnapshotManifest manifest, string markerHash, string projectionHash,
        PendingPlayerActionService.StoryProof story, string originalSoulBase64, Func<string, Task<byte[]?>> read)
    {
        var bytes = await read(StatePath) ?? throw Invalid("browser_joint_marker_missing");
        if (Digest(bytes) != markerHash || manifest.BrowserActionId != staged.Binding.ActionId ||
            manifest.BrowserSessionGeneration != staged.Binding.Generation || staged.Binding.SpiritualSelfTreatment?.MortalTreatment is null)
            throw Invalid("browser_joint_marker_receipt_binding");
        var root = StrictJsonAuthority.Deserialize<JsonObject>(CanonicalJsonUtf8.DecodeOneOptionalBom(bytes),
            SharedJsonOptions.PrettyCamelCaseUnsafeRelaxed, "retired browser joint marker") ?? throw Invalid("browser_joint_marker_shape");
        var basis = MortalJointAcceptedOutputBasis.Read(root["outputBinding"]);
        var publication = basis.InterfacePublication;
        var fields = publication is null ? JointFields : JointFields.Append("niPublication").ToArray();
        var copy = root.DeepClone().AsObject(); copy.Remove("fingerprint");
        if (root.Count != fields.Length || root.Any(row => !fields.Contains(row.Key, StringComparer.Ordinal)) ||
            JointInteger(root,"schemaVersion") != 2 || Text(root,"fingerprint") != JointFingerprint(copy) ||
            Text(root,"generation") != staged.Binding.Generation || Text(root,"sessionId") != manifest.SessionId ||
            Text(root,"requestId") != manifest.RequestId || Text(root,"snapshotToken") != manifest.ManifestPayloadHash ||
            JointInteger(root,"turn") != manifest.TurnNumber || publication is null)
            throw Invalid("browser_joint_marker_shape_or_tuple");
        var progression = ClosedMap(root["progression"], JointProgressionFields);
        if (Text(progression,"phase") != "applied") throw Invalid("browser_joint_progression_not_applied");
        var guards = ClosedMap(progression["sourceGuards"], JointProgressionGuardFields);
        var headers = ClosedMap(guards["originalHeaders"], JointProgressionHeaderPaths);
        foreach (var (path, text, hash) in new[] {
            (LiveTurnPreparationService.PendingTurnSnapshotManifestPath, staged.ManifestJson, Text(root,"manifestHash")),
            (PendingTurnSnapshotAuthority.AuthorityPath, staged.AuthorityJson, Text(root,"authorityHash")) })
        {
            var original = ReadJointProgressionImage(headers[path]);
            if (original.Bytes is not { } header || Digest(header) != hash || CanonicalJsonUtf8.DecodeOneOptionalBom(header) != text)
                throw Invalid("browser_joint_detached_header_changed");
        }
        var originalManifest = StrictJsonAuthority.Deserialize<JsonObject>(staged.ManifestJson,
            SharedJsonOptions.PrettyCamelCaseUnsafeRelaxed,"retired browser joint original")!;
        if (originalManifest["progressionControl"] is not JsonObject control ||
            Text(progression,"controlFingerprint") != JointProgressionControlFingerprint(control))
            throw Invalid("browser_joint_progression_control_changed");
        var footage = ClosedMap(root["publishedFootprint"], JointFootprintPaths);
        byte[]? receiptsBytes = null, treatmentHistory = null;
        foreach (var path in JointFootprintPaths)
        {
            var current = await read(path);
            if (footage[path]?.GetValue<string>() != Digest(current)) throw Invalid("browser_joint_footprint_changed: " + path);
            if (path == MortalWoundOpportunityReceiptState.StatePath) receiptsBytes = current;
            if (path == WoundHistoryState.HistoryPath) treatmentHistory = current;
        }
        if (treatmentHistory is null) throw Invalid("browser_joint_treatment_history_missing");
        RequireBrowserJointSelectedTreatment(staged, manifest, root, treatmentHistory);
        if (receiptsBytes is null) throw Invalid("browser_joint_qte_receipt_missing");
        var receipts = MortalWoundOpportunityReceiptState.Parse(CanonicalJsonUtf8.DecodeOneOptionalBom(receiptsBytes),MortalWoundOpportunityReceiptState.StatePath);
        var matches = receipts.State?.Receipts.Where(receipt => receipt.SessionId == manifest.SessionId &&
            receipt.RequestId == manifest.RequestId && receipt.SnapshotToken == manifest.ManifestPayloadHash &&
            receipt.Turn == manifest.TurnNumber).ToArray();
        if (!receipts.IsValid || matches is not { Length: 1 } || matches[0] is not { } receipt ||
            receipt.Decision != "materialize" || receipt.WoundId != basis.WoundId || receipt.TransitionId != basis.TransitionId ||
            receipt.ReceiptId != Text(root,"receiptId") || receipt.ReceiptFingerprint != Text(root,"receiptFingerprint") ||
            receipt.DecisionFingerprint != Text(root,"decisionFingerprint") || receipt.OperationKey != Text(root,"operationKey"))
            throw Invalid("browser_joint_qte_receipt_changed");
        if (!Same(ReadJointProgressionImage(progression["scheduleAfter"]).Bytes, await read(ProgressionScheduleService.SchedulePath)) ||
            !Same(ReadJointProgressionImage(progression["reportAfter"]).Bytes, await read(ProgressionScheduleService.ReportPath)) ||
            Digest(await read(CharacteristicsService.JointDerivedProjectionPath)) != projectionHash || projectionHash == "absent" ||
            !Same(basis.NarrativeBytes, await read("output/narrative_response.json")) ||
            !Same(publication.AfterBytes, await read(MortalJointInterfacePublication.InterfacePath)))
            throw Invalid("browser_joint_progression_or_output_changed");
        foreach (var path in MechanicalCommandPaths.Append(MortalWoundOpportunityAdapter.DecisionPath))
            if (await read(path) is not null) throw Invalid("browser_joint_command_reappeared: " + path);
        await StoryService.RequireRetiredBrowserJointStoryAsync(staged,manifest,story,originalSoulBase64,
            Text(progression,"preparedAtUtc"),read);
        if (!Same(bytes, await read(StatePath))) throw Invalid("browser_joint_marker_changed_during_read");
    }
    // The actual joint owner has already verified the combined resource/history
    // prefix and its exact registered spends before retirement. Bind that same
    // retained history result to the independently authenticated browser choice.
    // Reuse the captured history DATA on live creation and detached verification;
    // neither path reconstructs a singleton resource identity or grants authority.
    internal static void RequireBrowserJointSelectedTreatment(PendingPlayerActionService.Staged staged,
        GameEngine.PendingTurnSnapshotManifest manifest, JsonObject marker, byte[] historyBytes)
    {
        var treatment = ClosedMap(marker["jointTreatment"], JointTreatmentFields);
        var original = StrictJsonAuthority.Deserialize<TurnRequest>(staged.RequestJson,
            SharedJsonOptions.PrettyCamelCaseUnsafeRelaxed, "retired browser joint request")!;
        var control = original.ProgressionControl ?? throw Invalid("browser_joint_treatment_control_missing");
        var selection = staged.Binding.SpiritualSelfTreatment ?? throw Invalid("browser_joint_treatment_selection_missing");
        var input = StrictJsonAuthority.Deserialize<JsonObject>(CanonicalJsonUtf8.DecodeOneOptionalBom(
            Convert.FromBase64String(staged.SpiritualWoundRequestBytesBase64 ?? throw Invalid("browser_joint_treatment_input_missing"))),
            SharedJsonOptions.PrettyCamelCaseUnsafeRelaxed, "retired browser joint treatment source")!;
        if (selection.MortalTreatment?.Mode != "guaranteed" || MortalWoundGuidedTreatmentInputCodec.Read(input).Selection != selection ||
            !MortalWoundGuidedTreatmentInputCodec.IsBound(input, new(manifest.SessionId, manifest.RequestId, manifest.TurnNumber, control)) ||
            !JsonNode.DeepEquals(original.MortalTreatment, MortalWoundGuidedTreatmentInputCodec.CreateGmContext(input)))
            throw Invalid("browser_joint_treatment_original_changed");

        var history = WoundHistoryState.Parse(CanonicalJsonUtf8.DecodeOneOptionalBom(historyBytes), WoundHistoryState.HistoryPath);
        var related = history.State?.Transitions.Where(row => row.OperationKey == Text(treatment, "operationKey") ||
            row.AttemptId == Text(treatment, "attemptId") || row.TreatmentResult?.Request.RequestFingerprint == Text(treatment, "requestFingerprint")).ToArray();
        if (!history.IsValid || related is not { Length: 1 } || related[0].TreatmentResult is not { HasGuidedPublicationWitness: true } retained)
            throw Invalid("browser_joint_treatment_history");
        var transition = related[0]; var request = retained.Request; var coordinates = request.Coordinates;
        if (transition.Kind != "treat" || transition.Ordinal != JointInteger(treatment,"treatmentHistoryOrdinal") ||
            transition.Turn != manifest.TurnNumber || transition.WoundId != coordinates.WoundId ||
            transition.OperationKey != coordinates.OperationKey || transition.AttemptId != coordinates.AttemptId ||
            coordinates.SessionId != manifest.SessionId || coordinates.RequestId != manifest.RequestId ||
            coordinates.SnapshotToken != manifest.ManifestPayloadHash || coordinates.Turn != manifest.TurnNumber ||
            coordinates.SessionGeneration != staged.Binding.Generation ||
            coordinates.OperationKey != Text(treatment,"operationKey") || coordinates.AttemptId != Text(treatment,"attemptId") ||
            coordinates.OperationKey != "mortal_treatment_operation_" + MortalWoundGuidedTreatmentInputCodec.Fingerprint(input)["sha256:".Length..] ||
            request.RequestFingerprint != Text(treatment,"requestFingerprint") ||
            PersistedFingerprint(retained) != Text(treatment,"persistedResultFingerprint") ||
            !ResourceMaterializationContract.IsAuthorityFingerprint(Text(treatment,"repairCheckpointFingerprint")))
            throw Invalid("browser_joint_treatment_binding_changed");
        MortalWoundGuidedTreatmentInputCodec.RequireRequestMatches(input, request);
        var finalization = MortalWoundTreatmentResourceComposer.RecomputePersistedGuaranteedFinalization(retained);
        if (finalization is null || finalization.Fingerprint != Text(treatment,"resourceFinalizationFingerprint"))
            throw Invalid("browser_joint_treatment_finalization_changed");

        var accepted = WoundAcceptedEventAuthorityComposer.ComposeDefaultAcceptedTurn(manifest.SessionId,
            manifest.RequestId, manifest.ManifestPayloadHash, manifest.TurnNumber);
        if (!accepted.Success) throw Invalid("browser_joint_treatment_events_invalid");
        var binding = new WoundAcceptedTurnBinding(manifest.SessionId, manifest.RequestId, manifest.ManifestPayloadHash,
            "mortal_world", manifest.TurnNumber, accepted.Events, accepted.EventsFingerprint);
        var comparison = retained.ReconstructGuidedPublication();
        if (comparison.BindingFingerprint != MortalWoundTreatmentAcceptedStateAuthority.HashBinding(binding) ||
            !WoundResponseInputComposer.MatchesAcceptedBinding(binding, coordinates) ||
            comparison.CurrentMinute != control.CurrentWorldTimeInMinutes)
            throw Invalid("browser_joint_treatment_witness_changed");
        if (!PendingTurnSnapshotAuthority.TryReadDetachedAuthorityPayload(staged.AuthorityJson, out var authority) || authority is null ||
            !manifest.Files.TryGetValue(ProgressionScheduleService.SchedulePath, out var schedulePath) ||
            !authority.Files.TryGetValue(ProgressionScheduleService.SchedulePath, out var signedSchedulePath) || schedulePath != signedSchedulePath ||
            !manifest.SnapshotFileHashes.TryGetValue(ProgressionScheduleService.SchedulePath, out var scheduleHash) ||
            !authority.SnapshotFileHashes.TryGetValue(ProgressionScheduleService.SchedulePath, out var signedScheduleHash) || scheduleHash != signedScheduleHash ||
            PendingTurnSnapshotAuthority.ComputeSnapshotFileHash(authority, retained.ReadGuidedOriginalScheduleBytes()) != scheduleHash)
            throw Invalid("browser_joint_treatment_schedule_changed");
    }

}
