using System.Text.Json;
using System.Text.Json.Nodes;
using BookOfEternityClient.Configuration;
using BookOfEternityClient.Services;
using Microsoft.Extensions.Logging;
using Spectre.Console;

namespace BookOfEternityClient.Core;

public partial class GameEngine
{
    // The menu retains only the selected original's immutable coordinates. A
    // rendered option or an old checkpoint is never cancellation authority.
    private async Task<MortalJointRepairCheckpoint?> ReadHeldMortalCancellationMenuCandidateAsync()
    {
        if (_inGame || _mortalJointPublicationAttempt is { Live: true } || _mortalJointResumedAuditOwner is not null)
            return null;
        try
        {
            return await SessionOperationContext.RunParticipatingCurrentSessionAsync(_fs, async () =>
            {
                await using var lease = await _fs.AcquireCanonicalWriteLeaseAsync();
                return (await ReadHeldMortalCancellationCandidateAsync(lease))?.Checkpoint;
            });
        }
        catch (Exception error) when (error is not SessionReplacedException &&
            error is InvalidDataException or IOException or InvalidOperationException or JsonException or ArgumentException)
        {
            _logger.LogDebug(error, "Cannot offer cancellation of a held Mortal turn.");
            return null;
        }
    }

    private async Task<(MortalJointRepairCheckpoint Checkpoint, MortalJointInterfacePublication.Record Record, byte[] Pending)?>
        ReadHeldMortalCancellationCandidateAsync(FileSystemManager.CanonicalWriteLease lease)
    {
        var bytes = await _fs.ReadFileBytesAsync(lease, WoundAcceptedTurnSnapshotContract.PendingResolutionPath);
        if (bytes is null) return null;
        var pending = ReadOrdinaryTreatmentRoot(bytes, "current held cancellation source");
        if (pending["jointRepairCheckpoint"] is not { } node ||
            pending[MortalJointInterfacePublication.PendingField] is not { } data)
            return null;
        var parsed = MortalJointRepairCheckpoint.Parse(JsonSerializer.SerializeToElement(node));
        // Initial bounded player choice: actual guided first accepted source,
        // never uninstalled or legacy repair waves.
        if (!parsed.IsValid || parsed.Checkpoint is not { IsFirstAcceptedGuided: true, UsesGuidedInput: true } checkpoint)
            return null;
        var record = MortalJointInterfacePublication.Read(JsonSerializer.SerializeToElement(data));
        record.RequireLegacyPending(pending);
        return record.State == "Published" && record.ReviewRequired == true && !record.HasErrors
            ? (checkpoint, record, bytes) : null;
    }

    private async Task CancelHeldMortalTurnFlowAsync(MortalJointRepairCheckpoint? selected)
    {
        if (selected is null)
            return;
        await SessionOperationContext.RunParticipatingCurrentSessionAsync(_fs, async () =>
        {
            var settlement = await TerminateMortalJointRepairAsync(null, selected, "cancelled", retireSelectedOriginal: true);
            if (settlement.Disposition != MortalJointRepairPublicationDisposition.TerminalReleased)
            {
                ReportMortalJointInterfaceFrozenIssues(settlement.Issues);
                AnsiConsole.MarkupLine(settlement.Disposition == MortalJointRepairPublicationDisposition.RetryableHeld
                    ? "[yellow]Отмена не завершилась; исходный непринятый ход сохранён. Можно повторить отмену.[/]"
                    : "[yellow]Не удалось завершить безопасную отмену хода; требуется восстановление сессии.[/]");
                return;
            }

            // No failure after verified release may start another rollback.
            _inGame = false;
            _mortalJointRepairCanonicalRefresh = null;
            _mortalJointAuditExpected = null;
            _mortalJointAuditApprovedDigest = null;
            _mortalJointRepairCheckpoint = null;
            _mortalJointInitialGraphAwaitingInterface = null;
            _mortalJointFirstCompletion = null;
            _mortalJointRepairCorrectionReady = false;
            _mortalJointRepairTerminalReason = "validation_failed";
            EndHotOrdinaryOriginal("VerifiedJointPlayerCancellation");
            ClearMortalQteRepairState();
            try
            {
                await RefreshRuntimeStateAfterExactRollbackAsync();
                await BindCurrentSessionRuntimeFromRefreshedStateAsync();
                _lastResponse = null;
            }
            catch (Exception error) when (error is InvalidDataException or IOException or InvalidOperationException)
            {
                _logger.LogError(error, "Cancelled Mortal original is settled; refresh requires ordinary session reentry.");
            }
            AnsiConsole.MarkupLine("[yellow]Ход отменён. Состояние перед этим ходом восстановлено.[/]");
        });
    }

    private async Task<ValidatedPendingTurnSnapshotContext> ReadAdmittedMortalPlayerCancellationAsync(
        FileSystemManager.CanonicalWriteLease lease, JsonObject expected)
    {
        if (_inGame || _mortalJointPublicationAttempt is { Live: true } || _mortalJointResumedAuditOwner is not null ||
            _mortalJointAuditApprovedDigest is not null)
            throw new InvalidDataException("joint_cancel_active_owner");
        var selected = await ReadHeldMortalCancellationCandidateAsync(lease);
        if (selected is null || !JsonNode.DeepEquals(selected.Value.Checkpoint.ToJsonObject(), expected))
            throw new InvalidDataException("joint_cancel_selected_original_changed");
        await MortalJointInterfacePublication.RequireImagesAsync(_fs, lease, selected.Value.Pending, selected.Value.Record.AfterBytes);
        var manifest = await LoadPendingTurnSnapshotManifestCoreAsync(lease);
        var frame = await LoadValidatedPendingTurnSnapshotContextCoreAsync(manifest, true, lease, preserveStorageFailure: true)
            ?? throw new InvalidDataException("joint_cancel_original_unusable");
        if (frame.SessionId != expected["sessionId"]!.GetValue<string>() ||
            frame.RequestId != expected["requestId"]!.GetValue<string>() ||
            frame.TurnNumber != expected["turnNumber"]!.GetValue<int>() ||
            frame.Payload.ManifestPayloadHash != expected["snapshotToken"]!.GetValue<string>() ||
            !RealmSemantics.IsMortalRealm(frame.ProgressionControl?.CurrentRealm) ||
            frame.Manifest.BrowserActionId is not null)
            throw new InvalidDataException("joint_cancel_original_coordinates");
        await VerifyMortalJointTerminalSignalAsync(_fs, lease, frame.SessionId, frame.RequestId, frame.TurnNumber, _logger);
        var inspection = await MortalQteDecisionPublication.InspectCurrentAsync(_fs, lease,
            frame.SessionId, frame.RequestId, frame.Payload.ManifestPayloadHash, frame.TurnNumber);
        if (inspection.State != MortalQteDecisionPublication.CurrentPublicationState.NotCommitted ||
            inspection.Reason != "original_baseline")
            throw new InvalidDataException("joint_cancel_common_publication_not_original");
        if (await _storyService.ReadLatestTurnStrictAsync(lease) != frame.TurnNumber - 1)
            throw new InvalidDataException("joint_cancel_prior_story_turn_changed");
        return frame;
    }

    // A cancellation retires the exact authenticated control artifacts in the
    // same byte decision as the complete rollback, not a subsequent wildcard.
    private async Task<CanonicalLocalFileChange[]> ReadMortalCancellationRetirementAsync(
        FileSystemManager.CanonicalWriteLease lease, ValidatedPendingTurnSnapshotContext frame)
    {
        var payload = frame.Payload;
        foreach (var path in payload.Files.Values)
            if (!IsValidatedPendingSnapshotArtifactPath(path))
                throw new InvalidDataException("joint_cancel_foreign_snapshot_path");
        foreach (var path in payload.RollbackBackups.Values)
            if (!IsValidatedRollbackBackupArtifactPath(path) || IsExplorerLocalTurnRollbackArtifactPath(path))
                throw new InvalidDataException("joint_cancel_foreign_backup_path");
        // This first-guided path has no external repair or terminal failure
        // handoff. Their existence is a refusal, never cleanup authority.
        foreach (var path in new[] { ValidationRepairRequestPath, ValidationRepairReadyPath,
            ValidationRepairArtifactStallReportPath, TerminalProtocolFailureRequestPath, "ready/turn_error.json" })
            if (await _fs.ReadFileBytesAsync(lease, path) is not null)
                throw new InvalidDataException("joint_cancel_unresolved_control: " + path);
        var markerPaths = payload.Files.Keys.Where(ConsoleLocalTurnRollbackArtifacts.IsMarker).ToArray();
        var originalArtifacts = payload.Files.Values.Concat(payload.RollbackBackups.Values)
            .Concat(markerPaths).Distinct(StringComparer.Ordinal).ToArray();
        var actualSnapshot = _fs.EnumerateFiles(lease, "*").Where(path =>
            IsMortalCancellationRetirementArtifact(path))
            .ToHashSet(StringComparer.Ordinal);
        if (!actualSnapshot.SetEquals(originalArtifacts))
            throw new InvalidDataException("joint_cancel_original_artifact_inventory_changed");
        var paths = originalArtifacts.Concat(new[] { PendingTurnSnapshotManifestPath, PendingTurnSnapshotAuthority.AuthorityPath,
            LiveTurnPreparationService.TurnRequestPath, "ready/turn_complete.json" }).Distinct(StringComparer.Ordinal).ToArray();
        PendingTurnSnapshotAuthority.RequireExactSignedPaths(paths);
        var members = new List<CanonicalLocalFileChange>();
        foreach (var path in paths)
        {
            if (!_fs.UsesTrustedLocalWriter(lease, path))
                throw new InvalidDataException("joint_cancel_unsupported_retirement: " + path);
            var bytes = await _fs.ReadFileBytesAsync(lease, path) ??
                throw new InvalidDataException("joint_cancel_missing_retirement: " + path);
            if (path == LiveTurnPreparationService.TurnRequestPath)
                RequireMortalJointCleanupControl(bytes, frame, path);
            if (ConsoleLocalTurnRollbackArtifacts.IsMarker(path))
            {
                var generation = _fs.ReadLocalGenerationSnapshot(lease).Binding.Id ??
                    throw new InvalidDataException("joint_cancel_generation_missing");
                ConsoleLocalTurnRollbackArtifacts.ValidateMarker(ConsoleLocalTurnRollbackArtifacts.GetCohortRoot(path), bytes, generation);
                if (!payload.SnapshotFileHashes.TryGetValue(path, out var hash) ||
                    !string.Equals(ComputeSha256(bytes), hash, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("joint_cancel_marker_changed");
            }
            members.Add(new(path, bytes, null));
        }
        return members.ToArray();
    }

    // The UI lease is runtime custody, not world state. Restoring the old
    // signed technical before-image can strand a lawful fresh console
    // (which does not own that old in-memory lease token) until timeout.
    // Only the exact old signed console lease may be retired here, as part
    // of the same cancellation publication. Never recreate an absent lease
    // or replace/retire unrelated current ownership.
    private async Task<(byte[]? Before, byte[]? After)> ReadMortalCancellationUiLeaseAsync(
        FileSystemManager.CanonicalWriteLease lease, IReadOnlyDictionary<string, byte[]> baseline, string generation)
    {
        var file = await _fs.ReadFileBytesAsync(lease, LocalUiSessionLockService.LockPath);
        if (file is null) return (null, null);
        var current = await new LocalUiSessionLockService(_fs).InspectForSessionReplacementAsync(lease);
        if (current is not { IsReadable: true })
            throw new InvalidDataException("joint_cancel_unknown_ui_lease");
        var exactOriginal = baseline.TryGetValue(LocalUiSessionLockService.LockPath, out var original) &&
            JointRestoreBytesEqual(file, original);
        if (exactOriginal && current.SessionGeneration == generation && current.OwnerKind == "console" &&
            (current.IsStale || _explorer.IsCurrentConsoleUiLockOwner(current)))
            return (file, null);
        // A different stale lease is not part of this cancellation and may
        // be handled later by ordinary UI admission. A new proven current
        // console lease is likewise preserved, not rolled back.
        if (current.IsStale || _explorer.HasExactCurrentUiLockLease(current))
            return (file, file);
        throw new InvalidDataException("joint_cancel_other_active_ui_lease");
    }

    private static bool IsMortalCancellationRetirementArtifact(string path) =>
        path.StartsWith(PendingTurnSnapshotDirectory + "/", StringComparison.Ordinal) ||
        ConsoleLocalTurnRollbackArtifacts.IsMarker(path) ||
        path.Contains(".rollback.", StringComparison.OrdinalIgnoreCase) && !IsExplorerLocalTurnRollbackArtifactPath(path);
}
