using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using BookOfEternityClient.Services;

namespace BookOfEternityClient.Core;

public partial class GameEngine
{
    // Projection DATA only. Rebuilt under the actual current preflight lease
    // and compared by digest; neither packet nor verdict is a publication take.
    private async Task<MortalTurnAuditPacket> CaptureProjectedJointAuditPacketAsync(
        FileSystemManager.CanonicalWriteLease lease, ValidatedPendingTurnSnapshotContext frame,
        CanonicalStateNormalizer.JointRepairPublicationPreflight preflight,
        int attempt, bool pagedHistory)
    {
        using var fresh = FileSystemManager.SuppressValidationReuse();
        var projected = await _normalizer.BindTo(lease).ComposeProjectedJointAuditMembersAsync(preflight);
        var before = preflight.Preparation.BeforeImages;
        var living = preflight.Preparation.Authority.LivingWorld;
        var sharedPaths = MortalLivingWorldSource.DomainPaths.Concat(
            [MortalLivingWorldSource.HistoryPath, MortalLivingWorldSource.WorldTimePath, ProgressionScheduleService.SchedulePath])
            .ToHashSet(StringComparer.Ordinal);
        var paths = sharedPaths.Concat(MortalLivingWorldSource.TransportAuditPaths)
            .Concat([MortalLocationMaterializationContract.CurrentLocationPath, MortalItemIdentityState.StatePath,
                "game_state/meta/soul_state.json"])
            .Concat(projected.Keys.Where(path => path.StartsWith("game_state/", StringComparison.Ordinal) &&
                !path.StartsWith("game_state/control/", StringComparison.Ordinal) &&
                path.EndsWith(".json", StringComparison.Ordinal)))
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        // Existing living-world contribution already owns these originals.
        // Other relevant roots use the signed manifest only to choose reads;
        // exact bytes or closed observed absence come from the current reader.
        var extra = paths.Where(path => !sharedPaths.Contains(path)).ToArray();
        var required = extra.Where(frame.Manifest.Files.ContainsKey).ToArray();
        var observed = extra.Where(path => !frame.Manifest.Files.ContainsKey(path) &&
            frame.Manifest.OriginalPathPresenceV1?.TryGetValue(path, out var present) == true && !present).ToArray();
        var signed = PendingTurnSnapshotReader.ReadCurrent(_fs, lease,
            PendingTurnSnapshotPathSelection.CreateWithObservedOptionalPaths(required, observed));
        if (!signed.Success || signed.Snapshot is not { } original ||
            original.SnapshotToken != frame.Payload.ManifestPayloadHash ||
            original.SessionId != frame.SessionId || original.RequestId != frame.RequestId ||
            original.TurnNumber != frame.TurnNumber)
            throw new InvalidDataException("joint_audit_original_packet_source_changed");
        var documents = new List<MortalTurnAuditDocument>();
        var sources = new List<ReviewerHistorySource>();
        var inventory = new SortedDictionary<string, object>(StringComparer.Ordinal);
        var unobserved = new List<string>();

        foreach (var path in paths)
        {
            byte[]? originalBytes = null;
            var known = true;
            if (sharedPaths.Contains(path))
                originalBytes = living.ReadOriginalAuditEvidence(path)?.ToArray();
            else if (original.CoveredLogicalPaths.Contains(path, StringComparer.Ordinal))
                originalBytes = original.ReadRequiredBytes(path);
            else if (!original.AbsentLogicalPaths.Contains(path, StringComparer.Ordinal))
                known = false;

            // For untouched members the common publisher verifies the exact
            // sealed prepublication image, not the signed pre-turn original.
            // Audit-only roots outside that inventory are freshly read here
            // and bound by this packet's exact recheck under the rebuild lease.
            var candidate = projected.TryGetValue(path, out var after) ? after :
                before.TryGetValue(path, out var opening) ? opening.Bytes :
                await _fs.ReadFileBytesAsync(lease, path);
            var history = path == MortalLivingWorldSource.HistoryPath;
            var originalId = history ? "original.history" : "original:" + path;
            // Existing history wire supports this named section. The inventory
            // explicitly identifies its joint meaning as projected, not readback.
            var projectedId = history && pagedHistory ? "readback.history" :
                history ? "projected.history" : "projected:" + path;
            if (known)
                Add(originalId, "original", "authenticated-original", path, originalBytes,
                    history && pagedHistory ? living.OriginalHistoryCount : null, history && pagedHistory);
            else
                unobserved.Add(path);
            Add(projectedId, "candidate", "projected-common-publication", path, candidate,
                history && pagedHistory ? living.ProjectedHistoryCount : null, history && pagedHistory);
        }

        foreach (var path in new[] { MortalLivingWorldSource.ReportPath, ProgressionScheduleService.ReportPath })
        {
            var submitted = before.TryGetValue(path, out var image) ? image.Bytes :
                await _fs.ReadFileBytesAsync(lease, path);
            Add("submitted:" + path, "candidate", "submitted-report", path, submitted);
        }
        var progression = preflight.Preparation.Authority.Progression.Inputs.ToDiagnosticJson();
        var scheduleAfter = Convert.FromBase64String(progression["scheduleAfterBase64"]!.GetValue<string>());
        Add("planned.progression-schedule", "candidate", "planned-after-common-progression",
            ProgressionScheduleService.SchedulePath, scheduleAfter);
        var reportAfter = progression["reportAfterBase64"] is JsonValue reportValue
            ? Convert.FromBase64String(reportValue.GetValue<string>()) : null;
        Add("planned.progression-report", "candidate", "planned-after-common-progression",
            ProgressionScheduleService.ReportPath, reportAfter);
        var narrativeBytes = await _fs.ReadFileBytesAsync(lease, OrdinaryAuditNarrativePath)
            ?? throw new InvalidDataException("joint_audit_narrative_missing");
        var response = JsonNode.Parse(CanonicalJsonUtf8.DecodeOneOptionalBom(narrativeBytes))?["response"]?.GetValue<string>();
        var narrative = PlayerFacingTextNormalizer.NormalizeEscapedLineBreakArtifacts(response);
        if (string.IsNullOrWhiteSpace(narrative))
            throw new InvalidDataException("joint_audit_narrative_response_missing");
        documents.Add(new("narrative.response", "narrative", OrdinaryAuditNarrativePath + "#/response", narrative));
        AddOrdinaryDialoguePresentation(documents, await _fs.ReadFileBytesAsync(lease, OrdinaryAuditInterfacePath));
        documents.Add(new("joint.presence", "candidate", "audit://joint-projected/presence",
            JsonSerializer.Serialize(new
            {
                schemaVersion = 1, scope = "joint-projected-common-publication",
                snapshotToken = original.SnapshotToken,
                historyWireNote = "readback.history, if paged, is the projected successor, not a committed readback.",
                semantics = "The common projection precedes separate progression; planned progression entries show the frozen later outcome. Unobserved original paths are unavailable, not absent. If an asserted comparison requires missing evidence, be uncertain.",
                unobservedOriginalPaths = unobserved,
                commonMemberImages = projected.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => new
                {
                    path = pair.Key, present = pair.Value is not null,
                    sha256 = pair.Value is null ? null : Convert.ToHexString(SHA256.HashData(pair.Value)).ToLowerInvariant()
                }),
                files = inventory
            })));
        return new(frame.SessionId, preflight.Preparation.Generation, frame.RequestId, frame.TurnNumber,
            attempt, documents, sources);

        void Add(string id, string role, string phase, string path, byte[]? bytes, int? count = null, bool paged = false)
        {
            var hash = bytes is null ? null : Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            if (paged)
            {
                if ((bytes is null) != (count is null) || count < 0)
                    throw new InvalidDataException("joint_audit_history_presence_disagrees");
                if (bytes is not null)
                    sources.Add(new(new(id, hash!, bytes.Length, count!.Value, count.Value > 0 ? count.Value - 1 : null),
                        bytes.ToImmutableArray()));
            }
            else if (bytes is not null)
                documents.Add(new(id, role, path, CanonicalJsonUtf8.DecodeOneOptionalBom(bytes)));
            inventory.Add(id, new { path, phase, present = bytes is not null, sha256 = hash });
        }
    }
}
