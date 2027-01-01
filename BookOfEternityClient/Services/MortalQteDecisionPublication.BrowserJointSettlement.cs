using System.Text.Json;
using System.Text.Json.Nodes;
using BookOfEternityClient.Configuration;
using BookOfEternityClient.Core;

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
        byte[]? receiptsBytes = null;
        foreach (var path in JointFootprintPaths)
        {
            var current = await read(path);
            if (footage[path]?.GetValue<string>() != Digest(current)) throw Invalid("browser_joint_footprint_changed: " + path);
            if (path == MortalWoundOpportunityReceiptState.StatePath) receiptsBytes = current;
        }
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
}
