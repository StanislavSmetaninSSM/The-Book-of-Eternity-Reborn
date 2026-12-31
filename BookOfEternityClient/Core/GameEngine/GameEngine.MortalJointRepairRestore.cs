using System.Security.Cryptography;
using System.Text.Json.Nodes;
using BookOfEternityClient.Services;

namespace BookOfEternityClient.Core;

public partial class GameEngine
{
    // Foundation for the joint repair owner. This method is deliberately not a
    // dispatch/publication entry: its caller must hold the admitted joint family.
    // The durable value selects provenance to reconstruct; it grants no authority.
    private async Task RestoreMortalJointRepairBaselineAsync(
        RollbackSnapshot snapshot, MortalJointRepairCheckpoint expectedCheckpoint)
    {
        var expected = expectedCheckpoint.ToJsonObject();
        var generation = expected["sessionGeneration"]!.GetValue<string>();
        CanonicalLocalFileChange[]? installed = null;
        var writeLease = await _fs.AcquireCanonicalWriteLeaseAsync();
        Exception? operationFailure = null;
        try
        {
            ThrowIfRepairSessionReplaced(writeLease, generation);
            RequireOrdinaryJointRepairLease(writeLease);
            await RequireNoMortalJointInterfaceRestoreAsync(writeLease);
            var reconstructed = await ReadCurrentJointRejectedCaptureAsync(writeLease, expected);
            reconstructed.EnsureCurrent(_fs, writeLease);
            var baseline = await ReadValidatedRollbackBeforeImagesAsync(writeLease, snapshot);
            if (!snapshot.BaselineFiles.SetEquals(baseline.Keys))
                throw new InvalidDataException("The joint restore requires the complete original rollback inventory.");

            // Stage signs the prepared schedule after its pre-turn rollback backup.
            // Resume that exact authenticated prepared DATA with the held graph;
            // never replace the genuine earlier rollback maps or their hashes.
            var preparedOriginal = PendingTurnSnapshotReader.ReadObservedCurrent(_fs, writeLease,
                new PendingTurnSnapshotPathSelection(["game_state/meta/soul_state.json", ProgressionScheduleService.SchedulePath],
                    expectedCheckpoint.UsesGuidedInput ? [QteSceneService.QteRuntimePath] : []));
            if (!preparedOriginal.Success || preparedOriginal.Snapshot is not { } original ||
                preparedOriginal.Evidence is not { } originalEvidence || original.Realm != "mortal_world" ||
                original.SessionId != expected["sessionId"]!.GetValue<string>() ||
                original.RequestId != expected["requestId"]!.GetValue<string>() ||
                original.SnapshotToken != expected["snapshotToken"]!.GetValue<string>() ||
                original.TurnNumber != expected["turnNumber"]!.GetValue<int>())
                throw new InvalidDataException("Joint repair resume lacks the exact authenticated prepared schedule.");
            originalEvidence.RequireCurrent(_fs, writeLease, original);

            var desired = new Dictionary<string, byte[]?>(StringComparer.OrdinalIgnoreCase);
            foreach (var (path, bytes) in baseline)
                if (!IsRuntimeOwnerStatusOutsideTurnRollback(path)) desired.Add(path, bytes);
            foreach (var path in EnumerateRollbackTrackedFiles(writeLease))
                if (!snapshot.BaselineFiles.Contains(path)) desired.Add(path, null);
            // Resume overrides are the held homogeneous command, full private
            // wave and signed prepared schedule. No public mixed/accepted QTE
            // command, freshly sampled timestamp or new scheduler run is fabricated.
            desired[AcceptedMechanicsPlan.WoundCommandPath] = reconstructed.CommandBytes;
            desired[WoundAcceptedTurnSnapshotContract.PendingResolutionPath] =
                System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(reconstructed.Pending);
            desired[ProgressionScheduleService.SchedulePath] = original.ReadRequiredBytes(ProgressionScheduleService.SchedulePath);
            if (expectedCheckpoint.UsesGuidedInput)
            {
                // The signed prepared QTE state already delivered this prior
                // reminder in the same original request. A repair must never
                // resurrect it from pre-turn rollback bytes.
                var runtimePath = QteSceneService.QteRuntimePath;
                if (original.CoveredLogicalPaths.Contains(runtimePath, StringComparer.Ordinal))
                    desired[runtimePath] = original.ReadRequiredBytes(runtimePath);
                else if (original.AbsentLogicalPaths.Contains(runtimePath, StringComparer.Ordinal))
                    desired[runtimePath] = null;
                else throw new InvalidDataException("The guided repair lacks observed prepared QTE runtime presence/absence.");
            }

            var changes = new List<CanonicalLocalFileChange>();
            foreach (var (path, after) in desired.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
            {
                if (!_fs.UsesTrustedLocalWriter(writeLease, path))
                    throw new InvalidDataException("The joint restore requires one ordinary local batch: " + path);
                changes.Add(new(path, await _fs.ReadFileBytesAsync(writeLease, path), after));
            }
            var cohort = changes.ToArray();
            var changed = cohort.Where(change => !JointRestoreBytesEqual(change.Before, change.After)).ToArray();
            if (changed.Length != 0)
            {
                var outcome = await _fs.PublishLocalFilesAsync(writeLease, changed,
                    validatePreparedNamespace: async () =>
                    {
                        ThrowIfRepairSessionReplaced(writeLease, generation);
                        reconstructed.EnsureCurrent(_fs, writeLease);
                        originalEvidence.RequireCurrent(_fs, writeLease, original);
                        await RequireJointRestoreImagesAsync(writeLease, cohort, after: false);
                        await RequireJointOriginalBytesAsync(writeLease, expected);
                    });
                _fs.RequireCommittedLocalPublication(outcome);
            }
            installed = cohort;
            try
            {
                ThrowIfRepairSessionReplaced(writeLease, generation);
                await RequireJointRestoreImagesAsync(writeLease, cohort, after: true);
                await RequireJointOriginalBytesAsync(writeLease, expected);
                originalEvidence.RequireCurrent(_fs, writeLease, original);
                _ = await ReadCurrentJointRejectedCaptureAsync(writeLease, expected);
            }
            catch (Exception failure) when (failure is not CoordinatedStatePublicationUncertainException)
            {
                await CompensateJointRestoreAsync(writeLease, cohort, generation, failure);
                installed = null;
                throw;
            }
        }
        catch (Exception failure) { operationFailure = failure; throw; }
        finally
        {
            try
            {
                await CoordinatedStateWriteHelper.ReleaseOwnedLeaseAsync(_fs, writeLease,
                    installed is not null && !expectedCheckpoint.UsesInterfacePublication, operationFailure);
            }
            catch
            {
                if (expectedCheckpoint.UsesInterfacePublication) _mortalJointInterfacePreparationHeld = true;
                throw;
            }
        }

        // No repair dispatch can proceed until both physical readback and ordinary
        // runtime projection refresh succeeded. A known refresh failure compensates
        // the entire installed cohort under a freshly participating same-G lease.
        try
        {
            await RefreshRuntimeStateAfterExactRollbackAsync();
            ArmFirstMortalJointInterfacePreparation(expectedCheckpoint);
        }
        catch (Exception failure) when (failure is not CoordinatedStatePublicationUncertainException)
        {
            if (installed is null) throw;
            FileSystemManager.CanonicalWriteLease compensationLease;
            try { compensationLease = await _fs.AcquireCanonicalWriteLeaseAsync(); }
            catch (Exception error)
            {
                var uncertainty = error as CoordinatedStatePublicationUncertainException ?? new CoordinatedStatePublicationUncertainException(error);
                uncertainty.Data["JointRepairOwningFailure"] = failure;
                throw uncertainty;
            }
            Exception? compensationFailure = null;
            try { await CompensateJointRestoreAsync(compensationLease, installed, generation, failure); }
            catch (Exception error) { compensationFailure = error; throw; }
            finally { await CoordinatedStateWriteHelper.ReleaseOwnedLeaseAsync(_fs, compensationLease, false, compensationFailure); }
            throw;
        }
    }

    private async Task<MortalJointRepairCheckpoint.RejectedCapture> ReadCurrentJointRejectedCaptureAsync(
        FileSystemManager.CanonicalWriteLease lease, JsonObject expected)
    {
        var pending = await _fs.ReadFileBytesAsync(lease, WoundAcceptedTurnSnapshotContract.PendingResolutionPath);
        var isGuided = expected["schemaVersion"]!.GetValue<int>() == 3;
        var isInitialGuided = isGuided && pending is not null &&
            ReadOrdinaryTreatmentRoot(pending, "joint guided current hold")["jointRepairCheckpoint"] is null;
        var result = isInitialGuided
            ? await MortalJointRepairCheckpoint.CaptureGuidedFirstAsync(_fs, lease, expected["sessionId"]!.GetValue<string>(),
                expected["requestId"]!.GetValue<string>(), expected["snapshotToken"]!.GetValue<string>(), expected["turnNumber"]!.GetValue<int>())
            : pending is null && !isGuided
            ? expected["schemaVersion"]!.GetValue<int>() == 2
                ? await MortalJointRepairCheckpoint.CaptureInterfaceFirstAsync(_fs, lease, expected["sessionId"]!.GetValue<string>(),
                    expected["requestId"]!.GetValue<string>(), expected["snapshotToken"]!.GetValue<string>(), expected["turnNumber"]!.GetValue<int>())
                : await MortalJointRepairCheckpoint.CaptureAsync(_fs, lease, expected["sessionId"]!.GetValue<string>(),
                    expected["requestId"]!.GetValue<string>(), expected["snapshotToken"]!.GetValue<string>(), expected["turnNumber"]!.GetValue<int>())
            : await MortalJointRepairCheckpoint.ReconstructAsync(_fs, lease, expected["sessionId"]!.GetValue<string>(),
                expected["requestId"]!.GetValue<string>(), expected["snapshotToken"]!.GetValue<string>(), expected["turnNumber"]!.GetValue<int>());
        if (!result.IsValid || result.Capture is null || !JsonNode.DeepEquals(result.Checkpoint!.ToJsonObject(), expected))
            throw new InvalidDataException("The actual joint original/request/source graph did not reconstruct the retained checkpoint: " +
                string.Join("; ", result.Issues.Select(issue => issue.Code)));
        return result.Capture;
    }

    private static void RequireOrdinaryJointRepairLease(FileSystemManager.CanonicalWriteLease lease)
    {
        lease.EnsureNoPendingLocalDecision();
        if (lease.IsLegacyStorageRecovery || lease.MutationIntentRecorder is not null || lease.BrowserLocalAccess is not null)
            throw new InvalidDataException("The joint repair restore requires its ordinary participating canonical lease.");
    }

    private async Task RequireJointOriginalBytesAsync(FileSystemManager.CanonicalWriteLease lease, JsonObject checkpoint)
    {
        foreach (var (path, field) in new[]
        {
            (LiveTurnPreparationService.PendingTurnSnapshotManifestPath, "originalManifestHash"),
            (PendingTurnSnapshotAuthority.AuthorityPath, "originalAuthorityHash")
        })
        {
            var bytes = await _fs.ReadFileBytesAsync(lease, path);
            if (bytes is null || Convert.ToHexString(SHA256.HashData(bytes)) != checkpoint[field]!.GetValue<string>())
                throw new InvalidDataException("The joint repair original bytes changed: " + path);
        }
    }

    private async Task RequireJointRestoreImagesAsync(FileSystemManager.CanonicalWriteLease lease,
        IReadOnlyList<CanonicalLocalFileChange> cohort, bool after)
    {
        foreach (var member in cohort)
            if (!JointRestoreBytesEqual(await _fs.ReadFileBytesAsync(lease, member.RelativePath), after ? member.After : member.Before))
                throw new InvalidDataException("The joint repair batch readback changed: " + member.RelativePath);
        var expected = cohort.Where(member => (after ? member.After : member.Before) is not null)
            .Select(member => member.RelativePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!expected.SetEquals(EnumerateRollbackTrackedFiles(lease)))
            throw new InvalidDataException("The joint repair rollback-tracked inventory changed outside its declared cohort.");
    }

    private async Task CompensateJointRestoreAsync(FileSystemManager.CanonicalWriteLease lease,
        IReadOnlyList<CanonicalLocalFileChange> cohort, string generation, Exception owningFailure)
    {
        try
        {
            ThrowIfRepairSessionReplaced(lease, generation);
            RequireOrdinaryJointRepairLease(lease);
            var paths = cohort.Select(member => member.RelativePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (EnumerateRollbackTrackedFiles(lease).Any(path => !paths.Contains(path)))
                throw new InvalidDataException("Unknown joint repair member prevents compensation.");
            var compensation = new List<CanonicalLocalFileChange>();
            foreach (var member in cohort)
            {
                var current = await _fs.ReadFileBytesAsync(lease, member.RelativePath);
                if (!JointRestoreBytesEqual(current, member.Before) && !JointRestoreBytesEqual(current, member.After))
                    throw new InvalidDataException("Unknown joint repair bytes prevent compensation: " + member.RelativePath);
                if (!JointRestoreBytesEqual(current, member.Before)) compensation.Add(new(member.RelativePath, current, member.Before));
            }
            if (compensation.Count != 0)
                _fs.RequireCommittedLocalPublication(await _fs.PublishLocalFilesAsync(lease, compensation));
            await RequireJointRestoreImagesAsync(lease, cohort, after: false);
        }
        catch (Exception failure)
        {
            var uncertainty = failure as CoordinatedStatePublicationUncertainException ?? new CoordinatedStatePublicationUncertainException(failure);
            uncertainty.Data["JointRepairOwningFailure"] = owningFailure;
            throw uncertainty;
        }
    }

    private static bool JointRestoreBytesEqual(byte[]? left, byte[]? right) =>
        left is null ? right is null : right is not null && left.AsSpan().SequenceEqual(right);
}
