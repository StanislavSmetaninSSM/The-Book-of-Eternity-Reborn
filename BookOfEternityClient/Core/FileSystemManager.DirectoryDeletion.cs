using BookOfEternityClient.Services;
using Microsoft.Extensions.Logging;

namespace BookOfEternityClient.Core;

public partial class FileSystemManager
{
    /// <summary>
    /// Recovers pending publication, deletes declared tree members and prunes their empty structure under one mutation reservation.
    /// </summary>
    /// <param name="lease">
    /// Original active canonical lease; ownership and disposal remain with its caller.
    /// </param>
    /// <param name="relativePath">
    /// Canonical session-relative member or subtree to operate on.
    /// </param>
    /// <returns>
    /// Completion after the operation and its required cleanup finish.
    /// </returns>
    private async Task DeleteTrustedLocalDirectoryTreeAsync(CanonicalWriteLease lease, string relativePath)
    {
        using var validationMutation = BeginValidationMutation(lease);
        VerifyCurrentSessionOperation(lease);
        EnsureSafeCanonicalRelativePath(relativePath);
        EnsureNoLegacyStorageEvidence(lease);
        // A previous call can commit and retain cleanup debt on this same lease.
        // Resolve it before even empty-tree pruning can remove its scratch parents.
        RecoverTrustedLocalStorage(lease);
        var scope = new TrustedLocalFileScope([GameSessionPath]);
        var fullPath = ResolvePath(relativePath);
        var generation = ReadLocalGenerationSnapshot(lease);
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var selected = EnumerateLocalTreeFiles(scope, fullPath).OrderBy(path => path, StringComparer.Ordinal).ToArray();
        const string snapshotRoot = "game_state/control/pending_turn_snapshot";
        const string snapshotPrefix = snapshotRoot + "/";
        static bool IsOpaqueSnapshotMember(string member) =>
            member.StartsWith(snapshotPrefix, StringComparison.Ordinal) &&
            SaveLoadService.IsOpaqueLoreBinary(member[snapshotPrefix.Length..]);
        var relatives = selected.Select(path => GetLocalRelativePath(GameSessionPath, path, OperatingSystem.IsWindows())).ToArray();
        var images = string.Equals(relativePath, snapshotRoot, StringComparison.Ordinal) &&
                     CanPublishOrdinaryCleanupImages(lease, relativePath) &&
                     relatives.All(path => UsesTrustedLocalWriter(lease, path)) &&
                     relatives.Any(IsOpaqueSnapshotMember)
            ? new List<CanonicalLocalImageChange>(selected.Length)
            : null;
        var changes = images is null ? new List<TrustedLocalFileChange>(selected.Length + 1) : null;
        foreach (var relative in relatives)
        {
            if (images != null && IsOpaqueSnapshotMember(relative))
            {
                var before = await CaptureOrdinaryPublicationImageAsync(lease, relative, readOnly: true)
                    ?? throw new InvalidDataException("A selected directory member disappeared before deletion.");
                images.Add(new(relative, before, TrustedLocalFileImage.FromBytes(null)));
            }
            else
            {
                var bytes = await ReadLocalFileBytesAsync(lease, relative,
                waitForOrdinaryMutationSharing:lease.WorkerPurpose==null&&lease.BrowserLocalAccess==null&&!HasBrowserOriginalOperation)
                    ?? throw new InvalidDataException("A selected directory member disappeared before deletion.");
                if (images != null)
                    images.Add(new(relative, TrustedLocalFileImage.FromBytes(bytes), TrustedLocalFileImage.FromBytes(null)));
                else
                    changes!.Add(new(ResolvePath(relative), bytes, null));
            }
        }

        void RevalidateTree()
        {
            VerifyCurrentSessionOperation(lease);
            EnsureCanonicalMutationBoundary(relativePath, fullPath);
            if (!selected.ToHashSet(comparer).SetEquals(EnumerateLocalTreeFiles(scope, fullPath)))
                throw new InvalidDataException("The directory member set changed before deletion.");
            if (ReadLocalGenerationSnapshot(lease).Binding != generation.Binding)
                throw new InvalidDataException("The session generation changed before directory deletion.");
        }

        await InvokeBeforeCanonicalMutationBoundaryAsync(relativePath);
        EnsureCanonicalMutationBoundary(relativePath, fullPath);
        scope.ValidateDirectory(fullPath);
        await InvokeAfterCanonicalMutationBoundaryValidatedAsync(relativePath);
        RevalidateTree();
        if (selected.Length == 0)
        {
            // Structure has no byte decision to journal, and must not invent a generation.
            TryRemoveEmptyCanonicalDirectory(lease, relativePath);
            return;
        }

        // A fresh root establishes its generation in this same complete decision.
        TrustedLocalPublicationOutcome outcome;
        if (images != null)
            outcome = await PublishLocalImageFilesAsync(lease, images, validatePreparedNamespace: RevalidateTree);
        else
        {
            if (!generation.Binding.Exists)
                changes!.Add(GenerationCreation(Guid.NewGuid().ToString("N")));
            outcome = await PublishLocalCoreAsync(lease, generation.Binding, changes!,
                CancellationToken.None, () => { RevalidateTree(); return Task.CompletedTask; });
        }
        if (outcome.Disposition != TrustedLocalPublicationDisposition.Committed)
        {
            RequireCommittedLocalPublication(outcome);
            return;
        }
        if (images == null && !generation.Binding.Exists)
            CanonicalRootAuthorityIdentity.AdvanceSessionGenerationRevision();

        // ScratchScope requires the existing member parents, even for absent
        // scratch files. Leave all structure until retained journal cleanup finishes.
        if (outcome.Failure != null)
        {
            LogCommittedDirectoryCleanupFailure(outcome.Failure);
            return;
        }
        try
        {
            // Nonrecursive deletion preserves a new/unknown file instead of
            // treating structural cleanup as a second unjournaled publication.
            if (!TryRemoveEmptyCanonicalDirectory(lease, relativePath))
                LogCommittedDirectoryCleanupFailure(new InvalidDataException("Directory cleanup retained new content."));
        }
        catch (Exception failure) { LogCommittedDirectoryCleanupFailure(failure); }
    }

    private void LogCommittedDirectoryCleanupFailure(Exception failure)
    {
        try { _logger.LogWarning(failure, "Directory member deletion committed; structural or journal cleanup remains pending."); }
        catch { /* Diagnostics cannot reverse the durable byte decision. */ }
    }
}
