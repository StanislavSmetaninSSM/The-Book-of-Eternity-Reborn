using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using BookOfEternityClient.Services;
using BookOfEternityClient.Models;
using Microsoft.Extensions.Logging;

namespace BookOfEternityClient.Core;

public partial class GameEngine
{
    // Detached, immutable only within the one actual owner attempt. It is not
    // a publication receipt, nor a reusable authority for another response.
    private sealed record OrdinaryHeldAuditReadback(
        MortalTurnAuditPacket Packet,
        string Generation,
        PendingTurnSnapshotPathSelection Selection,
        IReadOnlyDictionary<string, byte[]?> Originals,
        IReadOnlyDictionary<string, byte[]?> Current,
        string Narrative, string StoryPath, BrowserAcceptedHistoryScan.Prefix? StoryPrefix);

    // Constructed only after the actual receipt owner returns Finalized.
    // This handoff cannot authorize a second settlement or generic repair.
    private sealed record OrdinaryHeldFinalizedPresentation(
        OrdinaryHeldAuditReadback Readback, ValidatedPendingTurnSnapshotContext Frame);

    private async Task<bool> IsFinalizedOrdinaryHeldPresentationCurrentAsync(OrdinaryHeldFinalizedPresentation? held)
    {
        if (held is null) return true;
        await using var lease = await _fs.AcquireCanonicalWriteLeaseAsync();
        return await RequireOrdinaryHeldAuditClosingFenceAsync(lease, held.Frame, held.Readback);
    }

    private async Task<GameResponse> BuildFinalizedOrdinaryHeldResponseAsync(OrdinaryHeldFinalizedPresentation held)
    {
        // Feed the actual previously approved bytes into the same response
        // parser; never substitute a later mutable player-facing output.
        var frozen = new[] { OrdinaryAuditNarrativePath, OrdinaryAuditInterfacePath, OrdinaryAuditDebugPath,
                "game_state/combat/combat_log.json" }
            .ToDictionary(path => path, path => held.Readback.Current[path] is { } raw
                ? CanonicalJsonUtf8.DecodeOneOptionalBom(raw) : null, StringComparer.Ordinal);
        return await SessionOperationContext.RunParticipatingCurrentSessionAsync(_fs,
            () => BuildGameResponseFromFilesCoreAsync(frozen));
    }

    // Run the held post-Complete validation before any accepted-only dice,
    // terminal or UI cleanup. The original receipt has already finalized;
    // ordinary errors can only hold, never invoke a destructive repair.
    private async Task<(bool Materialized, GameResponse? Response)> TryValidateFinalizedOrdinaryHeldPresentationAsync(
        OrdinaryHeldFinalizedPresentation held, SessionFinalizationCheckpoint checkpoint,
        ValidatedPendingTurnSnapshotContext? browserSnapshot = null)
    {
        try
        {
            await InvokeSessionFinalizationCheckpointAsync(checkpoint);
            if (!await IsFinalizedOrdinaryHeldPresentationCurrentAsync(held))
                return (false, null);
            var response = await BuildFinalizedOrdinaryHeldResponseAsync(held);
            var valid = await ValidatePostAcceptedMaterializedStateWithRepairLoopAsync(null, browserSnapshot,
                preserveFinalizedHeldOwner: true);
            return (valid, response);
        }
        catch (SessionReplacedException) { throw; }
        catch (CoordinatedStatePublicationUncertainException) { throw; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException or
            OperationCanceledException or JsonException or ArgumentException)
        {
            _logger.LogWarning(error, "Finalized held presentation remains held; materialization did not complete.");
            return (false, null);
        }
    }

    private async Task<bool> CompleteOrdinaryHeldAcceptedUiAsync(string? action)
    {
        try
        {
            CleanupAfterAcceptedChaosSeaMarkerTurn(action);
            await _pendingTurnState.RotateAfterAcceptedTurnAsync();
            await NormalizeRuntimeUiArtifactsAsync();
            return true;
        }
        catch (SessionReplacedException) { throw; }
        catch (CoordinatedStatePublicationUncertainException) { throw; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException or
            OperationCanceledException or JsonException or ArgumentException)
        {
            _logger.LogWarning(error, "The reviewed held story is committed but accepted UI cleanup is not verified.");
            return false;
        }
    }

    private async Task<(bool Accepted, bool RefreshBirthAfterRepair)> PrepareFinalAcceptedAuditPresentationAsync(
        bool materialized, OrdinaryAuditPresentation? ordinary, OrdinaryHeldFinalizedPresentation? held,
        GameResponse? response, bool repairedAfterResponse, ProgressionControl? progression)
    {
        if (held is null)
            return await PrepareFinalOrdinaryAuditPresentationAsync(materialized, ordinary,
                response, repairedAfterResponse, progression);
        if (ordinary is not null || !materialized || repairedAfterResponse || response is null ||
            response.HasMortalBirthConfirmation ||
            !string.Equals(response.Response, held.Readback.Narrative, StringComparison.Ordinal))
            return (false, false);
        try
        {
            return (await IsFinalizedOrdinaryHeldPresentationCurrentAsync(held), false);
        }
        catch (SessionReplacedException) { throw; }
        catch (CoordinatedStatePublicationUncertainException) { throw; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException or
            OperationCanceledException or JsonException or ArgumentException)
        {
            _logger.LogWarning(error, "The finalized held presentation could not be verified.");
            return (false, false);
        }
    }

    private async Task<bool> TryAppendFinalizedOrdinaryHeldConsoleStoryAsync(
        OrdinaryHeldFinalizedPresentation held, string action, GameResponse? response)
    {
        try
        {
            var refs = await ExtractStoryEntityRefsAsync(action);
            await InvokeSessionFinalizationCheckpointAsync(
                SessionFinalizationCheckpoint.OrdinaryHeldFinalizedPresentationBeforeStoryPublication);
            await using var lease = await _fs.AcquireCanonicalWriteLeaseAsync();
            if (!await RequireOrdinaryHeldAuditClosingFenceAsync(lease, held.Frame, held.Readback, verifyStoryPrefix: true) ||
                !MatchesHeldStoryRuntime(held, action, response))
                return false;
            var state = _stateManager.CurrentState;
            await _storyService.AppendFinalizedOrdinaryHeldStoryAsync(lease,
                held.Readback.Generation, held.Frame.RequestId, held.Frame.TurnNumber,
                state.CurrentRealm!, state.Incarnation, action, held.Readback.Narrative,
                state.CurrentLocation, refs, held.Readback.StoryPrefix?.RequiresSeparator == true);
            return true;
        }
        catch (SessionReplacedException) { throw; }
        catch (CoordinatedStatePublicationUncertainException) { throw; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException or
            OperationCanceledException or JsonException or ArgumentException)
        {
            _logger.LogWarning(error, "Reviewed held story was not verified; preserve its finalized original.");
            return false;
        }
    }

    private bool MatchesHeldStoryRuntime(OrdinaryHeldFinalizedPresentation held,
        string action, GameResponse? response) =>
        _gameLoop.SessionId == held.Frame.SessionId && _gameLoop.TurnNumber == held.Frame.TurnNumber - 1 &&
        RealmSemantics.IsMortalRealm(_stateManager.CurrentState.CurrentRealm) &&
        string.Equals(StoryService.GetStoryPath(_stateManager.CurrentState.CurrentRealm!, _stateManager.CurrentState.Incarnation),
            held.Readback.StoryPath, StringComparison.Ordinal) &&
        string.Equals(action, held.Frame.PlayerAction, StringComparison.Ordinal) &&
        string.Equals(response?.Response, held.Readback.Narrative, StringComparison.Ordinal);

    private async Task<OrdinaryHeldAuditReadback?> ReviewOrdinaryHeldTreatmentAsync(
        MortalWoundTreatmentResourcePublicationTransaction transaction,
        ValidatedPendingTurnSnapshotContext frame, OrdinaryAuditReviewer reviewer, int attempt)
    {
        OrdinaryHeldAuditReadback capture;
        try
        {
            await using var lease = await _fs.AcquireCanonicalWriteLeaseAsync();
            var ownerPaths = await transaction.ReadOrdinaryHeldAuditPathsAsync(_fs, lease);
            capture = await CaptureOrdinaryHeldAuditReadbackAsync(lease, frame, ownerPaths, attempt,
                reviewer.PagedHistory);
        }
        catch (SessionReplacedException) { throw; }
        catch (CoordinatedStatePublicationUncertainException) { throw; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException or
            OperationCanceledException or JsonException or ArgumentException)
        {
            _logger.LogWarning(error, "The actual ordinary held audit readback could not be established.");
            return null;
        }

        // Always outside the owner lease. The reviewer is a semantic source,
        // not a trusted storage or generation authority. Even a typed storage
        // exception originating here cannot by itself suppress compensation.
        try
        {
            var verdict = await reviewer.Review(capture.Packet);
            return verdict is { IsConsistent: true } &&
                string.Equals(verdict.PacketDigest, capture.Packet.Digest, StringComparison.Ordinal)
                ? capture : null;
        }
        catch (Exception error) when (error is SessionReplacedException or IOException or UnauthorizedAccessException or InvalidDataException or
            InvalidOperationException or OperationCanceledException or JsonException or ArgumentException)
        {
            // Ask the actual transaction/lease again. A real replacement
            // throws from this trusted probe and forbids old-session disposal;
            // a claimed replacement or uncertainty in the same session is a
            // review refusal, to be compensated by the actual owner.
            await transaction.VerifyOrdinaryHeldAuditGenerationAsync(_fs);
            _logger.LogWarning(error, "The detached ordinary held treatment reviewer did not establish consistency.");
            return null;
        }
    }

    private async Task<OrdinaryHeldAuditReadback> CaptureOrdinaryHeldAuditReadbackAsync(
        FileSystemManager.CanonicalWriteLease lease, ValidatedPendingTurnSnapshotContext frame,
        IReadOnlyList<string> ownerPaths, int attempt, bool pagedHistory)
    {
        using var fresh = FileSystemManager.SuppressValidationReuse();
        var generation = _fs.ReadLocalGenerationSnapshot(lease).Binding.Id
            ?? throw new InvalidDataException("Held audit has no current session.");
        var critical = ownerPaths.Where(path => path.StartsWith("game_state/", StringComparison.Ordinal) &&
                !path.StartsWith("game_state/control/", StringComparison.Ordinal) &&
                path.EndsWith(".json", StringComparison.Ordinal))
            .Concat([MortalLivingWorldSource.WorldTimePath, ProgressionScheduleService.SchedulePath,
                WoundIdentityState.StatePath, WoundHistoryState.HistoryPath, EffectIdentityState.StatePath,
                ResourceMaterializationContract.DefinitionsPath, ResourceMaterializationContract.StatePath,
                ResourceMaterializationContract.HistoryPath, CanonicalResourceOwnerAuthorityComposer.AuthorityPath])
            .Distinct(StringComparer.Ordinal).ToArray();
        var paths = MortalLivingWorldSource.ObservedPaths.Concat(MortalLivingWorldSource.TransportAuditPaths)
            .Concat([MortalLocationMaterializationContract.CurrentLocationPath, MortalItemIdentityState.StatePath,
                "game_state/meta/soul_state.json", ProgressionScheduleService.ReportPath,
                "game_state/combat/combat_log.json"])
            .Concat(critical)
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        // Use the manifest only to choose what the authenticated original
        // reader can observe. An unobserved original is not absent evidence.
        var required = paths.Where(frame.Manifest.Files.ContainsKey).ToArray();
        var observed = paths.Where(path => !frame.Manifest.Files.ContainsKey(path) &&
            frame.Manifest.OriginalPathPresenceV1?.TryGetValue(path, out var present) == true && !present).ToArray();
        var selection = PendingTurnSnapshotPathSelection.CreateWithObservedOptionalPaths(required, observed);
        var originals = ReadOrdinaryHeldAuditOriginals(lease, frame, selection);
        foreach (var path in critical)
            if (!originals.ContainsKey(path))
                throw new InvalidDataException("Held audit lacks required signed presence or absence: " + path);
        foreach (var requiredPath in new[] { ResourceMaterializationContract.StatePath,
                     WoundHistoryState.HistoryPath, MortalLivingWorldSource.WorldTimePath,
                     ProgressionScheduleService.SchedulePath })
            if (!originals.TryGetValue(requiredPath, out var bytes) || bytes is null)
                throw new InvalidDataException("Held audit lacks required signed bytes: " + requiredPath);

        var current = new Dictionary<string, byte[]?>(StringComparer.Ordinal);
        foreach (var path in paths.Concat([OrdinaryAuditNarrativePath, OrdinaryAuditInterfacePath, OrdinaryAuditDebugPath,
                     LiveTurnPreparationService.PendingTurnSnapshotManifestPath, PendingTurnSnapshotAuthority.AuthorityPath,
                     LiveTurnPreparationService.TurnRequestPath, "ready/turn_complete.json", "ready/turn_error.json",
                     PendingTurnStateService.PendingDiceStatePath, "game_state/control/validation_repair_request.json",
                     "game_state/control/validation_repair_ready.json", "game_state/control/terminal_protocol_failure_request.json",
                     QteSceneService.QteOfferPath]))
            if (!current.ContainsKey(path)) current.Add(path, await _fs.ReadFileBytesAsync(lease, path));
        if (current[MortalLivingWorldSource.ReportPath] is not null ||
            current[ProgressionScheduleService.ReportPath] is not null ||
            current[QteSceneService.QteOfferPath] is not null ||
            !originals.TryGetValue(MortalLivingWorldSource.HistoryPath, out var originalHistory) ||
            !AuditBytesEqual(originalHistory, current[MortalLivingWorldSource.HistoryPath]))
            throw new InvalidDataException("Ordinary held review requires its supported no-cycle, no-new-QTE-offer outcome.");

        var state = _stateManager.CurrentState;
        if (!RealmSemantics.IsMortalRealm(state.CurrentRealm))
            throw new InvalidDataException("Held review story realm is unsupported.");
        var storyPath = StoryService.GetStoryPath(state.CurrentRealm!, state.Incarnation);
        BrowserAcceptedHistoryScan.Prefix? storyPrefix = null;
        var storyObserved = await _fs.InspectAcceptedBrowserHistoryAsync(lease, storyPath, (stream, length) =>
        {
            storyPrefix = BrowserAcceptedHistoryScan.CaptureUnpublishedHeldStoryPrefix(stream, length,
                frame.RequestId, generation, frame.TurnNumber);
            return true;
        });
        if (storyObserved == false || storyObserved.HasValue != (storyPrefix is not null))
            throw new InvalidDataException("Held narrative story prefix was not verified.");

        var documents = new List<MortalTurnAuditDocument>();
        var sources = new List<ReviewerHistorySource>();
        var inventory = new SortedDictionary<string, object>(StringComparer.Ordinal);
        var unobserved = new List<string>();
        var historyCount = pagedHistory
            ? MortalLivingWorldReceipt.PrepareOriginalHistory(originalHistory).OriginalRecordCount : null;
        foreach (var path in paths)
        {
            var history = path == MortalLivingWorldSource.HistoryPath;
            if (originals.TryGetValue(path, out var original))
                Add(history ? "original.history" : "original:" + path, "original", "authenticated-original",
                    path, original, pagedHistory && history);
            else
                unobserved.Add(path);
            Add(history ? "readback.history" : "readback:" + path, "candidate", "provisional-owner-readback",
                path, current[path], pagedHistory && history);
        }

        var narrativeBytes = current[OrdinaryAuditNarrativePath]
            ?? throw new InvalidDataException("Held audit narrative missing.");
        var rawText = JsonNode.Parse(CanonicalJsonUtf8.DecodeOneOptionalBom(narrativeBytes))?["response"]?.GetValue<string>();
        var narrative = PlayerFacingTextNormalizer.NormalizeEscapedLineBreakArtifacts(rawText);
        if (string.IsNullOrWhiteSpace(narrative))
            throw new InvalidDataException("Held audit response missing.");
        documents.Add(new("narrative.response", "narrative", OrdinaryAuditNarrativePath + "#/response", narrative));
        AddOrdinaryDialoguePresentation(documents, current[OrdinaryAuditInterfacePath]);
        documents.Add(new("held.presence", "candidate", "audit://ordinary-held-treatment/presence",
            JsonSerializer.Serialize(new
            {
                schemaVersion = 1, scope = "ordinary-held-treatment-provisional-readback",
                snapshotToken = frame.Payload.ManifestPayloadHash,
                storyPrefix = new { path = storyPath, bytes = storyPrefix?.Bytes, sha256 = storyPrefix?.Sha256,
                    requiresSeparator = storyPrefix?.RequiresSeparator ?? false },
                semantics = "Candidate documents are exact actual still-reversible held-owner readback, including advanced progression. Not an irreversible settlement. Unobserved original paths are unavailable, not absent.",
                unobservedOriginalPaths = unobserved, files = inventory
            })));

        var packet = new MortalTurnAuditPacket(frame.SessionId, generation, frame.RequestId, frame.TurnNumber,
            attempt, documents, sources);
        return new(packet, generation, selection, originals, current, narrative, storyPath, storyPrefix);

        void Add(string id, string role, string phase, string path, byte[]? bytes, bool paged)
        {
            var sha = bytes is null ? null : Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            if (paged)
            {
                if ((bytes is null) != (historyCount is null) || historyCount < 0)
                    throw new InvalidDataException("Held audit history evidence count disagrees.");
                if (bytes is not null)
                    sources.Add(new(new(id, sha!, bytes.Length, historyCount!.Value,
                        historyCount.Value > 0 ? historyCount.Value - 1 : null), bytes.ToImmutableArray()));
            }
            else if (bytes is not null)
                documents.Add(new(id, role, path, CanonicalJsonUtf8.DecodeOneOptionalBom(bytes)));
            inventory.Add(id, new { path, phase, present = bytes is not null, sha256 = sha });
        }
    }

    private Dictionary<string, byte[]?> ReadOrdinaryHeldAuditOriginals(
        FileSystemManager.CanonicalWriteLease lease, ValidatedPendingTurnSnapshotContext frame,
        PendingTurnSnapshotPathSelection selection)
    {
        PendingTurnSnapshotReadResult read;
        using (_fs.ForceFreshRecoveryValidation())
            read = PendingTurnSnapshotReader.ReadCurrent(_fs, lease, selection);
        if (!read.Success || read.Snapshot is not { } original ||
            original.SnapshotToken != frame.Payload.ManifestPayloadHash ||
            original.SessionId != frame.SessionId || original.RequestId != frame.RequestId ||
            original.TurnNumber != frame.TurnNumber || original.Realm != "mortal_world")
            throw new InvalidDataException("Held audit signed original is not current.");
        var result = new Dictionary<string, byte[]?>(StringComparer.Ordinal);
        foreach (var path in selection)
        {
            if (original.CoveredLogicalPaths.Contains(path, StringComparer.Ordinal))
                result.Add(path, original.ReadRequiredBytes(path));
            else if (original.AbsentLogicalPaths.Contains(path, StringComparer.Ordinal))
                result.Add(path, null);
            else
                throw new InvalidDataException("Held audit original observation missing: " + path);
        }
        return result;
    }

    // Called within the SAME lease that will finalize the exact held receipt.
    // Do not acquire another lease; compare all actual source bytes freshly.
    private async Task<bool> RequireOrdinaryHeldAuditClosingFenceAsync(
        FileSystemManager.CanonicalWriteLease lease, ValidatedPendingTurnSnapshotContext frame,
        OrdinaryHeldAuditReadback reviewed, bool verifyStoryPrefix = false)
    {
        try
        {
            using var fresh = FileSystemManager.SuppressValidationReuse();
            ThrowIfRepairSessionReplaced(lease, reviewed.Generation);
            var original = ReadOrdinaryHeldAuditOriginals(lease, frame, reviewed.Selection);
            if (original.Count != reviewed.Originals.Count ||
                reviewed.Originals.Any(pair => !original.TryGetValue(pair.Key, out var actual) ||
                    !AuditBytesEqual(pair.Value, actual)))
                return false;
            foreach (var pair in reviewed.Current)
                if (!AuditBytesEqual(pair.Value, await _fs.ReadFileBytesAsync(lease, pair.Key)))
                    return false;
            if (verifyStoryPrefix)
            {
                var matches = await _fs.InspectAcceptedBrowserHistoryAsync(lease, reviewed.StoryPath,
                    (stream, length) => reviewed.StoryPrefix is { } prefix &&
                        length == prefix.Bytes && BrowserAcceptedHistoryScan.VerifyPrefix(stream, length, prefix));
                if (reviewed.StoryPrefix is null ? matches.HasValue : matches != true)
                    return false;
            }
            ThrowIfRepairSessionReplaced(lease, reviewed.Generation);
            return true;
        }
        catch (SessionReplacedException) { throw; }
        catch (CoordinatedStatePublicationUncertainException) { throw; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException or
            JsonException or ArgumentException)
        {
            _logger.LogWarning(error, "The selected held treatment audit fence no longer agrees.");
            return false;
        }
    }
}
