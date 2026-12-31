using BookOfEternityClient.Services;

namespace BookOfEternityClient.Core;

public partial class GameEngine
{
    private static readonly object MortalJointRepairTerminalBatchIssuer = new();
    internal static bool IsMortalJointRepairTerminalBatchIssuer(object issuer) =>
        ReferenceEquals(issuer, MortalJointRepairTerminalBatchIssuer);

    // The repair-loop caller is connected separately. This boundary reconstructs
    // the owner under its acquired lease; it never carries a prior lease's token.
    // TerminalReleased follows physical readback AND exact prepared claim release.
    private async Task<MortalJointRepairPublicationSettlement> TerminateMortalJointRepairAsync(
        RollbackSnapshot? snapshot, MortalJointRepairCheckpoint expectedCheckpoint, string reason, bool retireSelectedOriginal = false)
    {
        var expected = expectedCheckpoint.ToJsonObject();
        var generation = expected["sessionGeneration"]!.GetValue<string>();
        var lease = await _fs.AcquireCanonicalWriteLeaseAsync();
        AcceptedTurnAuthorityRegistry.MortalJointRepairReleaseToken? token = null;
        CanonicalLocalFileChange[]? cohort = null;
        CanonicalLocalFileChange[] retirement = [];
        var attempted = false;
        var compensationAttempted = false;
        var wrote = false;
        Exception? operationFailure = null;
        try
        {
            ThrowIfRepairSessionReplaced(lease, generation);
            RequireOrdinaryJointRepairLease(lease);
            if (retireSelectedOriginal)
            {
                if (reason != "cancelled") throw new InvalidDataException("Only explicit cancellation retires its original.");
                var frame = await ReadAdmittedMortalPlayerCancellationAsync(lease, expected);
                snapshot = BuildValidatedRollbackSnapshot(frame) ??
                    throw new InvalidDataException("Joint cancellation requires the signed rollback baseline.");
                retirement = await ReadMortalCancellationRetirementAsync(lease, frame);
            }
            if (snapshot is null) throw new InvalidDataException("Joint terminal rollback requires its original baseline.");
            var capture = await ReadCurrentJointRejectedCaptureAsync(lease, expected);
            if (retireSelectedOriginal)
            {
                _ = await MortalJointRepairCheckpoint.RevalidateCorrectionAsync(_fs, lease, capture);
                if (AcceptedTurnAuthorityRegistry.ResetClosedProjectionCachesForRetainedJointInspection(_fs, lease, capture) is { } conflict)
                    throw new InvalidDataException("joint_cancel_live_owner: " + conflict);
            }
            if (!retireSelectedOriginal)
            {
                var prepared = await AcceptedTurnAuthorityRegistry.PrepareMortalJointRepairReleaseAsync(_fs, lease, capture, reason);
                if (prepared.Token is null)
                    return new(MortalJointRepairPublicationDisposition.PublicationUncertain, prepared.Issues);
                token = prepared.Token;
            }
            var baseline = await ReadValidatedRollbackBeforeImagesAsync(lease, snapshot);
            if (!snapshot.BaselineFiles.SetEquals(baseline.Keys))
                throw new InvalidDataException("Joint terminal rollback requires the complete validated original baseline.");
            // Full signed evidence was validated above. Only world members
            // may participate in restoration; the live daemon/bridge status
            // has its own owner and must never be overwritten by a turn.
            var desired = baseline.Where(pair => !IsRuntimeOwnerStatusOutsideTurnRollback(pair.Key))
                .ToDictionary(pair => pair.Key, pair => (byte[]?)pair.Value, StringComparer.OrdinalIgnoreCase);
            foreach (var path in EnumerateRollbackTrackedFiles(lease))
                if (!snapshot.BaselineFiles.Contains(path)) desired.Add(path, null);
            // The whole privately proved graph is removed; no request-row-only
            // quarantine, foreign sibling removal or independent cleanup writer.
            desired[AcceptedMechanicsPlan.WoundCommandPath] = null;
            desired[WoundAcceptedTurnSnapshotContract.PendingResolutionPath] = null;
            desired[MortalWoundOpportunityAdapter.DecisionPath] = null;
            (byte[]? Before, byte[]? After)? uiLease = null;
            if (retireSelectedOriginal)
            {
                uiLease = await ReadMortalCancellationUiLeaseAsync(lease, baseline, generation);
                desired[LocalUiSessionLockService.LockPath] = uiLease.Value.After;
            }
            var members = new List<CanonicalLocalFileChange>();
            foreach (var (path, after) in desired.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
            {
                if (!_fs.UsesTrustedLocalWriter(lease, path))
                    throw new InvalidDataException("Joint terminal removal requires one declared ordinary local batch: " + path);
                var before = await _fs.ReadFileBytesAsync(lease, path);
                if (uiLease is { } admittedUi && path == LocalUiSessionLockService.LockPath &&
                    !JointRestoreBytesEqual(before, admittedUi.Before))
                    throw new InvalidDataException("joint_cancel_ui_lease_drift");
                members.Add(new(path, before, after));
            }
            cohort = members.ToArray();
            if (retireSelectedOriginal)
            {
                // Complete the read-only source and UI-owner admission before
                // opening a one-shot prepared claim release.
                var prepared = await AcceptedTurnAuthorityRegistry.PrepareMortalJointRepairReleaseAsync(_fs, lease,
                    capture, reason, MortalJointRepairTerminalBatchIssuer);
                if (prepared.Token is null)
                    return new(MortalJointRepairPublicationDisposition.PublicationUncertain, prepared.Issues);
                token = prepared.Token;
            }
            await token!.ValidateBeforeRemovalAsync(_fs, lease);
            await RequireJointRestoreImagesAsync(lease, cohort, after: false);
            await RequireJointOriginalBytesAsync(lease, expected);
            await RequireMortalRetirementImagesAsync(lease, retirement, after: false);
            token.BindMembers(MortalJointRepairTerminalBatchIssuer, cohort, retirement);
            var changes = cohort.Concat(retirement).Where(member => !JointRestoreBytesEqual(member.Before, member.After)).ToArray();
            if (changes.Length == 0)
                throw new InvalidDataException("A genuine owned command/private wave cannot have an empty terminal removal.");
            if (retireSelectedOriginal)
            {
                await InvokeSessionFinalizationCheckpointAsync(SessionFinalizationCheckpoint.MortalJointPlayerCancellationPreparedBeforePublication);
                token.ObservePlayerCancellationAttempted(MortalJointRepairTerminalBatchIssuer);
            }
            attempted = true;
            var outcome = await _fs.PublishLocalFilesAsync(lease, changes, validatePreparedNamespace: async () =>
            {
                ThrowIfRepairSessionReplaced(lease, generation);
                await token.ValidateBeforeRemovalAsync(_fs, lease);
                await RequireJointRestoreImagesAsync(lease, cohort, after: false);
                await RequireJointOriginalBytesAsync(lease, expected);
                await RequireMortalRetirementImagesAsync(lease, retirement, after: false);
            }, allowLegacyUnclassifiedRetry: !retireSelectedOriginal);
            _fs.RequireCommittedLocalPublication(outcome);
            wrote = true;
            token.ObserveCommitted(MortalJointRepairTerminalBatchIssuer);
            if (retireSelectedOriginal)
                await InvokeSessionFinalizationCheckpointAsync(SessionFinalizationCheckpoint.MortalJointPlayerCancellationCommittedBeforeReadback);
            await RequireJointRestoreImagesAsync(lease, cohort, after: true);
            if (!retireSelectedOriginal)
                await RequireJointOriginalBytesAsync(lease, expected);
            await RequireMortalRetirementImagesAsync(lease, retirement, after: true);
            var readback = await token.ValidateRemovalReadbackAsync(_fs, lease);
            var settlement = AcceptedTurnAuthorityRegistry.CompleteMortalJointRepairRelease(_fs, lease, token, readback);
            if (settlement.Disposition != MortalJointRepairPublicationDisposition.TerminalReleased)
            {
                // This is not a successful release. Compensation may proceed only
                // while the token still proves its exact original confirmed claim.
                compensationAttempted = true;
                await token.CompensateRemovalAsync(_fs, lease);
                await RequireJointRestoreImagesAsync(lease, cohort, after: false);
                await RequireMortalRetirementImagesAsync(lease, retirement, after: false);
                if (retireSelectedOriginal)
                {
                    await RequireJointOriginalBytesAsync(lease, expected);
                    RequireAbandonPlayerCancellationRelease(lease, token);
                    return new(MortalJointRepairPublicationDisposition.RetryableHeld, settlement.Issues);
                }
                return new(MortalJointRepairPublicationDisposition.PublicationUncertain, settlement.Issues);
            }
            if (retireSelectedOriginal)
            {
                // The byte decision and the exact claim release are now final.
                // Directory cleanup is empty-only and cannot reauthorize rollback.
                try
                {
                    _fs.ResolveBackupPublicationRecovery(lease);
                    if (!_fs.TryRemoveEmptyCanonicalDirectory(lease, PendingTurnSnapshotDirectory))
                        return JointTerminalBlocked(new InvalidDataException("joint_cancel_unknown_snapshot_structure"));
                }
                catch (Exception error) when (error is InvalidDataException or IOException or InvalidOperationException)
                {
                    return JointTerminalBlocked(error);
                }
            }
            return settlement;
        }
        catch (CoordinatedStatePublicationUncertainException error)
        {
            operationFailure = error;
            // Recovery owns an uncertain batch. Do not run a second rollback or
            // reinterpret durable removal as proof that the claim was released.
            return JointTerminalBlocked(error);
        }
        catch (Exception error) when (error is InvalidDataException or IOException or InvalidOperationException or
            ArgumentException or System.Text.Json.JsonException or AggregateException)
        {
            operationFailure = error;
            if (token is not null && cohort is not null &&
                (attempted && (!retireSelectedOriginal || !compensationAttempted) || retireSelectedOriginal && !attempted))
            {
                try
                {
                    if (attempted)
                    {
                        compensationAttempted = true;
                        await token.CompensateRemovalAsync(_fs, lease);
                    }
                    else
                        await token.ValidateBeforeRemovalAsync(_fs, lease);
                    await RequireJointRestoreImagesAsync(lease, cohort, after: false);
                    await RequireJointOriginalBytesAsync(lease, expected);
                    await RequireMortalRetirementImagesAsync(lease, retirement, after: false);
                    if (retireSelectedOriginal)
                    {
                        RequireAbandonPlayerCancellationRelease(lease, token);
                        return new(MortalJointRepairPublicationDisposition.RetryableHeld, JointTerminalBlocked(error).Issues);
                    }
                }
                catch (Exception compensationError) when (compensationError is CoordinatedStatePublicationUncertainException or
                    InvalidDataException or IOException or InvalidOperationException or ArgumentException or System.Text.Json.JsonException)
                {
                    return new(MortalJointRepairPublicationDisposition.PublicationUncertain,
                        JointTerminalBlocked(error).Issues.Concat(JointTerminalBlocked(compensationError).Issues).ToArray());
                }
            }
            return JointTerminalBlocked(error);
        }
        finally
        {
            await CoordinatedStateWriteHelper.ReleaseOwnedLeaseAsync(_fs, lease, wrote, operationFailure);
        }
        // The actual lifecycle caller must refresh ordinary runtime projections
        // only after this lease is released, and preserve typed blocked evidence.
    }

    private void RequireAbandonPlayerCancellationRelease(FileSystemManager.CanonicalWriteLease lease,
        AcceptedTurnAuthorityRegistry.MortalJointRepairReleaseToken token)
    {
        if (!AcceptedTurnAuthorityRegistry.AbandonPlayerCancellationRelease(_fs, lease, token, MortalJointRepairTerminalBatchIssuer))
            throw new InvalidDataException("joint_cancel_prepared_release_cannot_be_safely_abandoned");
    }

    private async Task RequireMortalRetirementImagesAsync(FileSystemManager.CanonicalWriteLease lease,
        IReadOnlyList<CanonicalLocalFileChange> members, bool after)
    {
        if (members.Count == 0) return;
        foreach (var member in members)
            if (!JointRestoreBytesEqual(await _fs.ReadFileBytesAsync(lease, member.RelativePath), after ? member.After : member.Before))
                throw new InvalidDataException("Joint cancellation original artifact changed: " + member.RelativePath);
        var expected = members.Where(member => IsMortalCancellationRetirementArtifact(member.RelativePath) &&
            (after ? member.After : member.Before) is not null).Select(member => member.RelativePath).ToHashSet(StringComparer.Ordinal);
        if (!expected.SetEquals(_fs.EnumerateFiles(lease, "*").Where(IsMortalCancellationRetirementArtifact)))
            throw new InvalidDataException("Joint cancellation original artifact inventory changed.");
    }

    private static MortalJointRepairPublicationSettlement JointTerminalBlocked(Exception error) =>
        new(MortalJointRepairPublicationDisposition.PublicationUncertain,
            [MortalWoundOpportunityAdapter.PrivateSourceIssue(WoundAcceptedTurnPlannerCore.NewIssue(
                "mortal_joint_repair_terminal_uncertain", error.Message,
                "complete owned graph rollback/removal/readback followed by exact prepared agreement release", "blocked"))]);
}
