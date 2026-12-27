using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;

namespace BookOfEternityClient.Services;

/// <summary>Bounded living-world packet preparation; not a whole-turn reviewer or acceptance gate.</summary>
internal static class MortalOrdinaryLivingWorldAuditPacket
{
    internal const string InventoryId = "living-world.presence";

    internal static MortalTurnAuditPacket Create(MortalOrdinaryLivingWorldAuditSlice slice,
        int attempt, IEnumerable<MortalTurnAuditDocument> presentation,
        ImmutableArray<byte>? settledProgressionSchedule = null)
    {
        ArgumentNullException.ThrowIfNull(slice);
        ArgumentNullException.ThrowIfNull(presentation);
        var documents = presentation.ToList();
        if (!documents.Any(x => x.Role == "narrative") ||
            documents.Any(x => x.Role is not ("narrative" or "rules")))
            throw new ArgumentException("Only bound narrative and rules supplement the living-world slice.", nameof(presentation));

        var entries = new SortedDictionary<string, object>(StringComparer.Ordinal);
        const string map = MortalLocationMaterializationContract.WorldMapPath;
        Add("original.map", "original", "authenticated-original", map, slice.OriginalMap);
        Add("readback.map", "candidate", "canonical-readback", map, slice.CandidateMap);
        Add("original.clock", "original", "authenticated-original", MortalLivingWorldSource.WorldTimePath, slice.OriginalClock);
        Add("readback.clock", "candidate", "canonical-readback", MortalLivingWorldSource.WorldTimePath, slice.CandidateClock);
        Add("original.history", "original", "authenticated-original", MortalLivingWorldSource.HistoryPath, slice.OriginalHistory);
        Add("readback.history", "candidate", "canonical-readback", MortalLivingWorldSource.HistoryPath, slice.CandidateHistory);
        if (!slice.DomainImages.IsDefault)
            foreach (var domain in slice.DomainImages)
            {
                var suffix = domain.Path switch
                {
                    "game_state/npcs/npc_core.json" => "npcs",
                    "game_state/factions/faction_core.json" => "factions",
                    "game_state/factions/faction_projects.json" => "projects",
                    "game_state/world/world_flags.json" => "world-flags",
                    "game_state/world/world_events.json" => "world-events",
                    MortalItemIdentityState.StatePath => "item-identity",
                    MortalLocationMaterializationContract.CurrentLocationPath => "current-location",
                    _ => throw new ArgumentException("Unknown ordinary audit domain.", nameof(slice))
                };
                Add("original." + suffix, "original", "authenticated-original", domain.Path, domain.Original);
                Add("readback." + suffix, "candidate", "canonical-readback", domain.Path, domain.Candidate);
            }
        Add("submitted.living-report", "candidate", "submitted", MortalLivingWorldSource.ReportPath, slice.SubmittedLivingWorldReport);
        Add("submitted.progression-report", "candidate", "submitted", ProgressionScheduleService.ReportPath, slice.SubmittedProgressionReport);
        // The issuing publisher verifies this absence on both the consumption
        // and no-submission routes. Progression has not been settled here.
        Add("readback.living-report", "candidate", "canonical-readback", MortalLivingWorldSource.ReportPath, null);
        if (settledProgressionSchedule is { } settlement)
        {
            Add("readback.progression-schedule", "candidate", "settlement-readback", ProgressionScheduleService.SchedulePath, settlement);
            Add("readback.progression-report", "candidate", "settlement-readback", ProgressionScheduleService.ReportPath, null);
        }
        documents.Add(new(InventoryId, "candidate", "audit://ordinary-living-world/presence",
            JsonSerializer.Serialize(new
            {
                schemaVersion = 1,
                scope = "ordinary-living-world-slice",
                snapshotToken = slice.SnapshotToken,
                // Missing coverage is not proof of absence. An independent
                // reviewer must not infer a player location from other domains.
                unobservedPaths = new[] { MortalItemIdentityState.StatePath, MortalLocationMaterializationContract.CurrentLocationPath }
                    .Where(path => slice.DomainImages.IsDefault ||
                        !slice.DomainImages.Any(domain => domain.Path == path)).ToArray(),
                files = entries
            })));
        var context = slice.Context;
        return new(context.SessionId, slice.Generation, context.RequestId, context.Turn, attempt, documents);

        void Add(string id, string role, string phase, string path, ImmutableArray<byte>? bytes)
        {
            var present = bytes.HasValue;
            string? sha256 = null;
            if (bytes is { } raw)
            {
                sha256 = Convert.ToHexString(SHA256.HashData(raw.AsSpan())).ToLowerInvariant();
                // The inventory preserves physical byte identity including a BOM;
                // JSON evidence retains its original text and parses without a BOM.
                documents.Add(new(id, role, path, CanonicalJsonUtf8.DecodeOneOptionalBom(raw.ToArray())));
            }
            entries.Add(id, new { path, phase, present, sha256 });
        }
    }
}
