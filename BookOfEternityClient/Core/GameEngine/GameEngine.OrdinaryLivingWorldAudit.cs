using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using BookOfEternityClient.Services;
using Microsoft.Extensions.Logging;

namespace BookOfEternityClient.Core;

public partial class GameEngine
{
    private const string OrdinaryAuditNarrativePath = "output/narrative_response.json";

    private const string OrdinaryAuditDisagreementCode = "mortal_living_world_audit_disagreement";

    private const string OrdinaryAuditInterfacePath = "output/interface_updates.json";
    private const string OrdinaryAuditDebugPath = "output/debug_logs.json";

    private Func<MortalTurnAuditPacket, Task<MortalTurnAuditResult?>>? _ordinaryLivingWorldPilotReviewer;

    private Func<MortalTurnAuditPacket, Task<MortalTurnAuditResult?>>? ExplicitOrdinaryLivingWorldReviewer =>
        Volatile.Read(ref _ordinaryLivingWorldPilotReviewer) ??
        _sessionFinalizationHooks?.ReviewOrdinaryLivingWorldAuditAsync;

    // Resolve once at the original accepted-turn admission, using the existing
    // local config file (the same persisted setting as both player menus).
    // A later toggle must not change the reviewer for an in-flight repair.
    private sealed record OrdinaryAuditReviewer(Func<MortalTurnAuditPacket,Task<MortalTurnAuditResult?>> Review, bool PagedHistory);

    private async Task<OrdinaryAuditReviewer?> ResolveOrdinaryLivingWorldReviewerAsync(
        FileSystemManager.CanonicalWriteLease lease,ValidatedPendingTurnSnapshotContext? context)
    {
        if(!RealmSemantics.IsMortalRealm(context?.ProgressionControl?.CurrentRealm))return null;
        if(ExplicitOrdinaryLivingWorldReviewer is { } explicitReviewer)return new(explicitReviewer,false);
        var settings=StateManager.PrepareLocalLoadSettings(await _fs.ReadLocalFileBytesAsync(lease,"config.json"));
        if(!settings.MortalIndependentReviewerEnabled)return null;
        var timeout=TimeSpan.FromSeconds(Math.Clamp(settings.GmTimeoutSeconds,1,int.MaxValue/1000));
        return new(async packet=>
        {
            using var reviewer=new MortalTurnAuditRelayTransport(new MortalAuditBridgeChannel(_fs),timeout,
                ReviewerBridgeWire.RequestBudget,ReviewerBridgeWire.VerdictBudget);
            var attempt=await reviewer.ReviewAsync(packet,CancellationToken.None);
            return attempt.Status==MortalAuditTransportStatus.Received?attempt.Verdict:null;
        },true);
    }

    /// <summary>
    /// Explicit isolated pilot only. The caller installs before the first turn and
    /// owns the transport lifetime. This injection remains separate from the
    /// persisted production player setting; neither path discovers credentials.
    /// </summary>
    internal void InstallOrdinaryLivingWorldPilotReviewer(MortalTurnAuditRelayTransport transport)
    {
        ArgumentNullException.ThrowIfNull(transport);
        if (Interlocked.CompareExchange(ref _ordinaryLivingWorldPilotReviewer, ReviewPilotAsync, null) is not null)
            throw new InvalidOperationException("An ordinary living-world pilot reviewer is already installed.");

        async Task<MortalTurnAuditResult?> ReviewPilotAsync(MortalTurnAuditPacket packet)
        {
            var attempt = await transport.ReviewAsync(packet, CancellationToken.None);
            return attempt.Status == MortalAuditTransportStatus.Received ? attempt.Verdict : null;
        }
    }

    private sealed record OrdinaryAuditPresentation(string Narrative, byte[] NarrativeBytes, byte[]? InterfaceBytes,
        MortalOrdinaryLivingWorldAuditSlice Slice, int Attempt, IReadOnlyDictionary<string, byte[]?> ApprovedFiles,
        OrdinaryAuditReviewer Reviewer,
        ProgressionScheduleService.AcceptedProgressionReadback? ProgressionReadback = null);

    private sealed record OrdinaryAuditDecision(bool Accepted, List<ValidationIssue>? Disagreements = null,
        Func<FileSystemManager.CanonicalWriteLease, Task<bool>>? StillCurrent = null,
        OrdinaryAuditPresentation? Presentation = null);

    private async Task<bool> IsOrdinaryAuditPresentationCurrentAsync(OrdinaryAuditPresentation? review)
    {
        if (review is null)
            return true;
        await using var lease = await _fs.AcquireCanonicalWriteLeaseAsync();
        using var fresh = FileSystemManager.SuppressValidationReuse();
        return AuditBytesEqual(review.NarrativeBytes, await _fs.ReadFileBytesAsync(lease, OrdinaryAuditNarrativePath)) &&
            AuditBytesEqual(review.InterfaceBytes, await _fs.ReadFileBytesAsync(lease, "output/interface_updates.json"));
    }

    private async Task<(bool Accepted, bool RefreshBirthAfterRepair)> PrepareFinalOrdinaryAuditPresentationAsync(
        bool materialized, OrdinaryAuditPresentation? review, Models.GameResponse? response,
        bool repairedAfterResponse, Models.ProgressionControl? progression)
    {
        if (!materialized)
            return (false, false);
        if (review is null)
            return (true, repairedAfterResponse); // Leave the opt-out path unchanged.

        if (repairedAfterResponse)
        {
            if (response is null || progression is null ||
                await TryReauditOrdinaryClockRepairAsync(review, response, progression) is not { } replacement)
                return (false, false);
            response.Response = replacement.Narrative;
            // The fresh replacement has no birth claim. Discard any prior
            // flag and ensure the legacy fallback cannot reread this text.
            response.HasMortalBirthConfirmation = false;
            review = replacement;
        }

        return (string.Equals(review.Narrative, response?.Response, StringComparison.Ordinal) &&
            await IsOrdinaryAuditPresentationCurrentAsync(review), false);
    }

    // Recheck bounded clock/prose repair or unchanged already-settled dual
    // reports with new prose. Do not consume one-use response data again.
    private async Task<OrdinaryAuditPresentation?> TryReauditOrdinaryClockRepairAsync(
        OrdinaryAuditPresentation prior, Models.GameResponse response, Models.ProgressionControl progression)
    {
        var review=prior.Reviewer;
        var hadReports = prior.Slice.SubmittedLivingWorldReport is not null ||
            prior.Slice.SubmittedProgressionReport is not null;
        if (hadReports && (prior.Slice.SubmittedLivingWorldReport is null ||
                prior.Slice.SubmittedProgressionReport is null || response.HasMortalBirthConfirmation))
            return null;

        try
        {
            var current = await ReadOrdinaryLivingWorldAuditFenceAsync(prior.Slice);
            if (hadReports)
                return await TryReauditSettledReportsAsync(prior, current, review);
            var previousDebug = prior.ApprovedFiles[OrdinaryAuditDebugPath];
            var previousClaims = previousDebug is not null &&
                ReadAuditObject(previousDebug).ContainsKey(MortalBirthConfirmation.Property);
            var currentClaims = current[OrdinaryAuditDebugPath] is { } nextDebug &&
                ReadAuditObject(nextDebug).ContainsKey(MortalBirthConfirmation.Property);
            if (previousClaims != response.HasMortalBirthConfirmation || currentClaims)
                return null;
            if (previousClaims)
            {
                using var priorReasoning = JsonDocument.Parse(CanonicalJsonUtf8.DecodeOneOptionalBom(previousDebug!));
                var claims = MortalBirthConfirmation.ReadClaims(priorReasoning.RootElement);
                if (claims.Length != 1 || claims[0].Kind != MortalBirthConfirmation.VehicleOwnership)
                    return null;
            }
            if (current[MortalLivingWorldSource.ReportPath] is not null ||
                current[ProgressionScheduleService.ReportPath] is not null ||
                current[QteSceneService.QteOfferPath] is not null ||
                !prior.ApprovedFiles.All(pair => pair.Key switch
                {
                    OrdinaryAuditNarrativePath or MortalLivingWorldSource.WorldTimePath => true,
                    OrdinaryAuditInterfacePath => SameAuditJsonExcept(pair.Value, current[pair.Key], "timestamp"),
                    OrdinaryAuditDebugPath => previousClaims
                        ? SameAuditJsonExcept(pair.Value, current[pair.Key], "timestamp", MortalBirthConfirmation.Property)
                        : SameAuditJsonExcept(pair.Value, current[pair.Key], "timestamp"),
                    ProgressionScheduleService.SchedulePath => SameAuditJsonExcept(pair.Value, current[pair.Key],
                        "currentWorldTimeInMinutes", "lastUpdatedUtc"),
                    _ => AuditBytesEqual(pair.Value, current[pair.Key])
                }))
                return null;

            if (current[MortalLivingWorldSource.WorldTimePath] is not { } clockBytes ||
                current[ProgressionScheduleService.SchedulePath] is not { } scheduleBytes)
                return null;
            var clock = ReadAuditObject(clockBytes);
            if (clock.ContainsKey("timeChange") || clock.ContainsKey("setWorldTime") ||
                clock["currentTimeInMinutes"] is not JsonValue value || !value.TryGetValue<long>(out var minute))
                return null;
            var schedule = ReadAuditObject(scheduleBytes);
            var scheduledMinute = schedule["currentWorldTimeInMinutes"]?.GetValue<long>();
            if ((scheduledMinute != minute && scheduledMinute != prior.Slice.Context.ResultMinute) ||
                schedule["pendingWorldCycles"]?.GetValue<long>() != 0 ||
                schedule["pendingFactionCycles"]?.GetValue<long>() != 0)
                return null;
            var context = prior.Slice.Context with { ResultMinute = minute };
            if (MortalLivingWorldAssessment.Validate(context, null).Count != 0)
                return null;
            var replacement = prior.Slice with { Context = context, CandidateClock = clockBytes.ToImmutableArray() };
            var decision = await CheckOrdinaryLivingWorldAuditAsync(replacement, review, checked(prior.Attempt + 1), current);
            if (!decision.Accepted || decision.Presentation is not { } approved)
                return null;
            return await ReconcileReviewedClockCursorAsync(approved, progression) ? approved : null;
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or InvalidOperationException or ArgumentException)
        {
            _logger.LogWarning(ex, "The bounded post-materialization clock replacement could not be rechecked.");
            return null;
        }
    }

    private async Task<OrdinaryAuditPresentation?> TryReauditSettledReportsAsync(
        OrdinaryAuditPresentation prior, IReadOnlyDictionary<string, byte[]?> current,
        OrdinaryAuditReviewer review)
    {
        if (prior.ProgressionReadback is not { } settled ||
            settled.ReportAfter.Existed ||
            !EvidenceEquals(settled.ReportBefore.Bytes, prior.Slice.SubmittedProgressionReport) ||
            settled.ScheduleAfter.Bytes is not { } scheduleAfter ||
            !SameAuditJsonExcept(prior.ApprovedFiles[ProgressionScheduleService.SchedulePath],
                settled.ScheduleBefore.Bytes, "currentWorldTimeInMinutes", "lastUpdatedUtc") ||
            ReadAuditObject(scheduleAfter)["currentWorldTimeInMinutes"]?.GetValue<long>() != prior.Slice.Context.ResultMinute ||
            current[MortalLivingWorldSource.ReportPath] is not null ||
            current[ProgressionScheduleService.ReportPath] is not null ||
            current[QteSceneService.QteOfferPath] is not null ||
            current[OrdinaryAuditDebugPath] is { } debug && ReadAuditObject(debug).ContainsKey(MortalBirthConfirmation.Property) ||
            !prior.ApprovedFiles.All(pair => pair.Key switch
            {
                OrdinaryAuditNarrativePath => true,
                OrdinaryAuditInterfacePath or OrdinaryAuditDebugPath => SameAuditJsonExcept(pair.Value, current[pair.Key], "timestamp"),
                ProgressionScheduleService.ReportPath => current[pair.Key] is null,
                ProgressionScheduleService.SchedulePath => AuditBytesEqual(scheduleAfter, current[pair.Key]),
                _ => AuditBytesEqual(pair.Value, current[pair.Key])
            }))
            return null;

        // The living-world publisher already sealed the exact history in the
        // slice. Validate its correlated receipt without substituting the
        // normalized JSON for the actual submitted document.
        if (current[MortalLivingWorldSource.HistoryPath] is not { } historyBytes ||
            ReadAuditObject(historyBytes)["entries"] is not JsonArray rows ||
            prior.Slice.SubmittedLivingWorldReport is not { } livingReport)
            return null;
        var context = prior.Slice.Context;
        var matching = rows.OfType<JsonObject>().Where(row =>
            row["sessionId"]?.GetValue<string>() == context.SessionId &&
            row["requestId"]?.GetValue<string>() == context.RequestId &&
            row["turn"]?.GetValue<int>() == context.Turn &&
            row["snapshotToken"]?.GetValue<string>() == prior.Slice.SnapshotToken).Take(2).ToArray();
        if (matching.Length != 1 || !JsonNode.DeepEquals(matching[0]["report"], ReadAuditObject(livingReport.ToArray())))
            return null;

        var decision = await CheckOrdinaryLivingWorldAuditAsync(prior.Slice, review, checked(prior.Attempt + 1),
            current, scheduleAfter);
        // No schedule write and no report replay on this route.
        return decision.Accepted ? decision.Presentation : null;
    }

    private async Task<bool> ReconcileReviewedClockCursorAsync(OrdinaryAuditPresentation approved,
        Models.ProgressionControl progression)
    {
        var lease = await _fs.AcquireCanonicalWriteLeaseAsync();
        CoordinatedStatePublicationUncertainException? uncertainty = null;
        try
        {
            var current = await ReadOrdinaryLivingWorldAuditFenceAsync(approved.Slice, lease);
            if (!approved.ApprovedFiles.All(pair => AuditBytesEqual(pair.Value, current[pair.Key])) ||
                current[ProgressionScheduleService.SchedulePath] is not { } scheduleBefore)
                return false;
            if (ReadAuditObject(scheduleBefore)["currentWorldTimeInMinutes"]?.GetValue<long>() == approved.Slice.Context.ResultMinute)
                return true;

            // The report-free outcome was already applied. Allow only a
            // guarded absolute-time cursor correction, never another cycle.
            var plan = await _progressionSchedule.PrepareAcceptedTurnOutcomeMutationAsync(lease, progression);
            if (plan.ReportBefore.Existed || plan.ReportAfter.Existed ||
                !AuditBytesEqual(scheduleBefore, plan.ScheduleBefore.Bytes) ||
                plan.ScheduleAfter.Bytes is not { } scheduleAfter ||
                !SameAuditJsonExcept(scheduleBefore, scheduleAfter, "currentWorldTimeInMinutes", "lastUpdatedUtc") ||
                ReadAuditObject(scheduleAfter)["currentWorldTimeInMinutes"]?.GetValue<long>() != approved.Slice.Context.ResultMinute)
                return false;
            return await _progressionSchedule.TryCommitAcceptedTurnOutcomeMutationAsync(lease, plan);
        }
        catch (CoordinatedStatePublicationUncertainException ex) { uncertainty = ex; throw; }
        finally { await CoordinatedStateWriteHelper.ReleaseOwnedLeaseAsync(_fs, lease, false, uncertainty); }
    }

    private static JsonObject ReadAuditObject(byte[] bytes) =>
        StrictJsonAuthority.Deserialize<JsonObject>(CanonicalJsonUtf8.DecodeOneOptionalBom(bytes),
            new JsonSerializerOptions(), "ordinary audit readback")
        ?? throw new InvalidDataException("Expected an object for an ordinary audit readback.");

    private static bool SameAuditJsonExcept(byte[]? previous, byte[]? current, params string[] allowedProperties)
    {
        if (previous is null || current is null)
            return previous is null && current is null;
        var left = ReadAuditObject(previous);
        var right = ReadAuditObject(current);
        foreach (var property in allowedProperties)
        {
            left.Remove(property);
            right.Remove(property);
        }
        return JsonNode.DeepEquals(left, right);
    }

    // Test-configured bounded acceptance probe. No provider or full presentation/rules inventory.
    private async Task<OrdinaryAuditDecision> CheckOrdinaryLivingWorldAuditAsync(MortalOrdinaryLivingWorldAuditSlice? slice,
        OrdinaryAuditReviewer review, int attempt,
        IReadOnlyDictionary<string, byte[]?>? expectedFence = null, byte[]? settledProgressionSchedule = null)
    {
        if (slice is null)
            return new(false);
        try
        {
#if DEBUG
            _fs.BrowserDiagnosticMark("ordinary-audit-original-fence-begun");
#endif
            var original = await ReadOrdinaryLivingWorldAuditFenceAsync(slice);
#if DEBUG
            _fs.BrowserDiagnosticMark("ordinary-audit-original-fence-finished");
#endif
            if ((expectedFence is not null &&
                    !expectedFence.All(pair => AuditBytesEqual(pair.Value, original[pair.Key]))) ||
                !MatchesOrdinaryLivingWorldAuditSlice(original, slice, settledProgressionSchedule) ||
                original[OrdinaryAuditNarrativePath] is not { } narrativeBytes)
                return new(false);
            var text = JsonNode.Parse(CanonicalJsonUtf8.DecodeOneOptionalBom(narrativeBytes))?["response"]?.GetValue<string>();
            var rendering = PlayerFacingTextNormalizer.NormalizeEscapedLineBreakArtifacts(text);
            if (string.IsNullOrWhiteSpace(rendering))
                return new(false);
            var presentation = new List<MortalTurnAuditDocument>
            {
                new("narrative.response", "narrative", OrdinaryAuditNarrativePath + "#/response", rendering)
            };
            AddOrdinaryDialoguePresentation(presentation, original[OrdinaryAuditInterfacePath]);
#if DEBUG
            _fs.BrowserDiagnosticMark("ordinary-audit-packet-begun");
#endif
            var packet = MortalOrdinaryLivingWorldAuditPacket.Create(slice, attempt, presentation,
                settledProgressionSchedule?.ToImmutableArray(), pagedHistory: review.PagedHistory);
            // The capture lease is closed before invoking the reviewer.
#if DEBUG
            _fs.BrowserDiagnosticMark("ordinary-audit-reviewer-begun");
#endif
            var validation = await review.Review(packet);
#if DEBUG
            _fs.BrowserDiagnosticMark("ordinary-audit-reviewer-finished");
#endif
            var closing = await ReadOrdinaryLivingWorldAuditFenceAsync(slice);
#if DEBUG
            _fs.BrowserDiagnosticMark("ordinary-audit-closing-fence-finished");
#endif
            if (!original.All(pair => AuditBytesEqual(pair.Value, closing[pair.Key])) ||
                validation is null || !string.Equals(validation.PacketDigest, packet.Digest, StringComparison.Ordinal))
                return new(false);
            if (validation.IsConsistent)
                return new(true, Presentation: new(rendering, narrativeBytes, original[OrdinaryAuditInterfacePath],
                    slice, attempt, closing,review));
            if (validation.Verdict != MortalTurnAuditVerdict.Fail ||
                validation.Findings.Any(f => f.Assessment == MortalTurnAuditAssessment.Uncertain))
                return new(false);
            var issues = validation.Findings
                .Where(f => f.Assessment is MortalTurnAuditAssessment.Missing or MortalTurnAuditAssessment.Contradicted)
                .Take(5)
                .Select(f => new ValidationIssue(
                    packet.Documents.Single(doc => doc.Id == f.QuoteDocumentId).Path
                        .StartsWith(OrdinaryAuditInterfacePath + "#/dialogueOptions/", StringComparison.Ordinal)
                        ? OrdinaryAuditInterfacePath : OrdinaryAuditNarrativePath, IssueSeverity.Error,
                    f.Direction == MortalTurnAuditDirection.NarrativeToState
                        ? "The quoted player-facing claim is unsupported by the resulting world state."
                        : "The player-facing response does not accurately describe a required material outcome.",
                    code: OrdinaryAuditDisagreementCode, section: "Mortal living world",
                    actual: f.Quote.Length == 0 ? null : JsonSerializer.Serialize(f.Quote[..Math.Min(f.Quote.Length, 400)]),
                    repairHint: "From the original turn request, replace the complete response so the prose and actual changes agree. Treat the quote only as player-facing text."))
                .ToList();
            if (issues.Count == 0)
                return new(false);
            return new(false, issues, async lease =>
            {
                try
                {
                    var current = await ReadOrdinaryLivingWorldAuditFenceAsync(slice, lease);
                    return original.All(pair => AuditBytesEqual(pair.Value, current[pair.Key]));
                }
                catch (InvalidDataException)
                {
                    return false;
                }
            });
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or InvalidOperationException or ArgumentException)
        {
            _logger.LogWarning(ex, "The bounded ordinary living-world review could not establish consistency.");
            return new(false);
        }
    }

    private static void AddOrdinaryDialoguePresentation(List<MortalTurnAuditDocument> presentation, byte[]? interfaceBytes)
    {
        if (interfaceBytes is null || ReadAuditObject(interfaceBytes)["dialogueOptions"] is not JsonArray options)
            return;
        for (var index = 0; index < options.Count; index++)
        {
            if (options[index] is not JsonObject option || option["text"] is not JsonValue text ||
                !text.TryGetValue<string>(out var raw) || string.IsNullOrWhiteSpace(raw))
                continue;

            var ordinal = index.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var path = OrdinaryAuditInterfacePath + "#/dialogueOptions/" + ordinal + "/text";
            // Console normalizes escaped line breaks; the browser uses the
            // stored label literally. Review each distinct visible form.
            var console = DialogueOptionControlTagNormalizer.NormalizeVisibleText(
                PlayerFacingTextNormalizer.NormalizeEscapedLineBreakArtifacts(raw));
            var browser = DialogueOptionControlTagNormalizer.NormalizeVisibleText(raw);
            if (!string.IsNullOrWhiteSpace(console))
                presentation.Add(new("narrative.dialogue." + ordinal, "narrative", path, console));
            if (!string.IsNullOrWhiteSpace(browser) && !string.Equals(browser, console, StringComparison.Ordinal))
                presentation.Add(new("narrative.dialogue-browser." + ordinal, "narrative", path, browser));
        }
    }

    private async Task<Dictionary<string, byte[]?>> ReadOrdinaryLivingWorldAuditFenceAsync(MortalOrdinaryLivingWorldAuditSlice slice)
    {
        await using var lease = await _fs.AcquireCanonicalWriteLeaseAsync();
        return await ReadOrdinaryLivingWorldAuditFenceAsync(slice, lease);
    }

    private async Task<Dictionary<string, byte[]?>> ReadOrdinaryLivingWorldAuditFenceAsync(
        MortalOrdinaryLivingWorldAuditSlice slice, FileSystemManager.CanonicalWriteLease lease)
    {
#if DEBUG
        using var auditFenceDiagnostic = _fs.BrowserDiagnosticLogical(null, "ordinary-audit-fence");
#endif
        using var fresh = FileSystemManager.SuppressValidationReuse();
        ThrowIfRepairSessionReplaced(lease, slice.Generation);
        PendingTurnSnapshotReadResult signed;
        using (_fs.ForceFreshRecoveryValidation())
            signed = PendingTurnSnapshotReader.ReadCurrent(_fs, lease,
                ["game_state/meta/soul_state.json", MortalLivingWorldSource.WorldTimePath]);
        if (!signed.Success || signed.Snapshot is not { } actual || actual.SnapshotToken != slice.SnapshotToken ||
            actual.SessionId != slice.Context.SessionId || actual.RequestId != slice.Context.RequestId ||
            actual.TurnNumber != slice.Context.Turn)
            throw new InvalidDataException("The original changed during ordinary living-world review.");
        var result = new Dictionary<string, byte[]?>(StringComparer.Ordinal);
        foreach (var path in MortalLivingWorldSource.ObservedPaths.Concat(new[]
                 {
                     ProgressionScheduleService.ReportPath, OrdinaryAuditNarrativePath,
                     OrdinaryAuditInterfacePath, OrdinaryAuditDebugPath, QteSceneService.QteOfferPath,
                     "game_state/combat/combat_log.json", StorageTransportMoveService.VehiclesPath,
                     StorageTransportMoveService.CurrentLocationPath, MortalLocationIdentityState.StatePath,
                     MortalStorageAccessProjection.StatePath, "ready/turn_complete.json",
                     LiveTurnPreparationService.TurnRequestPath,
                     LiveTurnPreparationService.PendingTurnSnapshotManifestPath, PendingTurnSnapshotAuthority.AuthorityPath
                 }).Concat(slice.DomainImages.IsDefault ? Array.Empty<string>() : slice.DomainImages.Select(domain => domain.Path))
                 .Distinct(StringComparer.Ordinal))
            result.Add(path, await _fs.ReadFileBytesAsync(lease, path));
        ThrowIfRepairSessionReplaced(lease, slice.Generation);
        return result;
    }

    private static bool MatchesOrdinaryLivingWorldAuditSlice(
        IReadOnlyDictionary<string, byte[]?> current, MortalOrdinaryLivingWorldAuditSlice slice,
        byte[]? settledProgressionSchedule) =>
        current[LiveTurnPreparationService.PendingTurnSnapshotManifestPath] is not null &&
        current[PendingTurnSnapshotAuthority.AuthorityPath] is not null &&
        current[MortalLivingWorldSource.ReportPath] is null &&
        EvidenceEquals(current[MortalLocationMaterializationContract.WorldMapPath], slice.CandidateMap) &&
        EvidenceEquals(current[MortalLivingWorldSource.WorldTimePath], slice.CandidateClock) &&
        EvidenceEquals(current[MortalLivingWorldSource.HistoryPath], slice.CandidateHistory) &&
        (slice.DomainImages.IsDefault || slice.DomainImages.All(domain =>
            EvidenceEquals(current[domain.Path], domain.Candidate))) &&
        (settledProgressionSchedule is null
            ? EvidenceEquals(current[ProgressionScheduleService.ReportPath], slice.SubmittedProgressionReport)
            : current[ProgressionScheduleService.ReportPath] is null &&
                AuditBytesEqual(current[ProgressionScheduleService.SchedulePath], settledProgressionSchedule));

    private static bool EvidenceEquals(byte[]? current, ImmutableArray<byte>? expected) =>
        expected is { } present ? current is not null && current.AsSpan().SequenceEqual(present.AsSpan()) : current is null;

    private static bool AuditBytesEqual(byte[]? first, byte[]? second) =>
        first is null ? second is null : second is not null && first.AsSpan().SequenceEqual(second);
}
