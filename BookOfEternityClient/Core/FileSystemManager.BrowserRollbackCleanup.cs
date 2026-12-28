using System.Security.Cryptography;

namespace BookOfEternityClient.Core;

public partial class FileSystemManager
{
    // A work/memory bound on this optional batching route, not a file or
    // save limit. Larger members and unsupported owners retain their original
    // individual cleanup path.
    private const long BrowserRollbackCleanupBatchBytes = 64L * 1024 * 1024;
    private const int BrowserRollbackCleanupBatchMembers = 256;

    /// <summary>
    /// Deletes an exact bounded subset of the original signed rollback members
    /// through one existing local publication. A null result means no batch was
    /// attempted; the caller retains its existing individual cleanup route.
    /// </summary>
    /// <param name="lease">The exact caller-owned cleanup lease.</param>
    /// <param name="backupFiles">Original rollback DATA, not authority.</param>
    /// <returns>Exact members completed by this batch, including proved absence.</returns>
    internal async Task<IReadOnlySet<string>?> TryDeleteOriginalBrowserRollbackBatchAsync(
        CanonicalWriteLease lease, IReadOnlyDictionary<string, string> backupFiles)
    {
        var original = CurrentBrowserOriginalScope();
        if (original is not { Cleanup: true, Processing: true, Staged: not null } ||
            !ReferenceEquals(original._files, this) || lease.WorkerPurpose != null ||
            lease.BrowserLocalAccess != null || backupFiles.Count < 2)
            return null;

        VerifyCurrentSessionOperation(lease);
        EnsureWorkerGeneralMutationAllowed(lease);
        lease.EnsureNoPendingLocalDecision();
        var admission = lease.MainAdmission ?? throw BrowserOriginalMainCondition.Invalid();
        original.ValidateOwner(admission);
        var manifest = GameEngine.ValidateDetachedBrowserBinding(original.Staged);
        // Do not infer a cleanup set from an arbitrary list or from a directory
        // scan. This optimization is only for the actual signed rollback map.
        if (!backupFiles.OrderBy(x => x.Key, StringComparer.Ordinal)
                .SequenceEqual(manifest.RollbackBackups.OrderBy(x => x.Key, StringComparer.Ordinal)))
            return null;

        var candidates = new List<string>();
        var scope = CreateOriginalBrowserFileScope(held: true);
        var remaining = BrowserRollbackCleanupBatchBytes;
        foreach (var backup in backupFiles.Values)
        {
            if (candidates.Count == BrowserRollbackCleanupBatchMembers) break;
            if (!UsesTrustedLocalWriter(lease, backup)) continue;
            _ = original.RequireCleanupMemberHash(admission, backup);

            // Size is only an eligibility observation. Each selected source is
            // freshly read and checked against its original hash below. An
            // oversized member remains with the normal original writer.
            long size;
            try
            {
                var path = scope.ValidateFile(ResolvePath(backup));
                size = File.Exists(path) ? new FileInfo(scope.ValidateFile(path, false)).Length : 0;
            }
            catch (IOException failure) when (OrdinaryContentionWait.IsSharingFailure(failure))
            {
                // No command or publication has begun. Preserve the existing
                // per-member admission/wait behavior for this member.
                continue;
            }
            if (size > remaining) continue;
            remaining -= size;
            candidates.Add(backup);
        }

        if (candidates.Count < 2) return null;
        var changes = new List<CanonicalLocalFileChange>(candidates.Count);
        remaining = BrowserRollbackCleanupBatchBytes;
        foreach (var path in candidates)
        {
            var expected = original.RequireCleanupMemberHash(admission, path);
            var before = await ReadLocalFileBytesAsync(lease, path,
                waitForOrdinaryMutationSharing: lease.WorkerPurpose == null);
            if (before is null) continue; // Proved already absent in this exact cleanup.
            if (!string.Equals(Convert.ToHexString(SHA256.HashData(before)), expected,
                    StringComparison.OrdinalIgnoreCase))
                throw BrowserOriginalMainCondition.Invalid();
            // The metadata bound never grants authority. A changed estimate
            // cannot lead to an oversized group or a replayed publication.
            if (before.LongLength > remaining) return null;
            remaining -= before.LongLength;
            changes.Add(new(path, before, null));
        }
        if (changes.Count < 2) return null;

        var outcome = await PublishLocalFilesAsync(lease, changes,
            validatePreparedNamespace: () =>
            {
                VerifyCurrentSessionOperation(lease);
                original.ValidateOwner(admission);
                return Task.CompletedTask;
            }, allowLegacyUnclassifiedRetry: false);
        // A failed/uncertain group is not a reason to replay individual
        // writes. Preserve the established outcome and failure classification.
        RequireCommittedLocalPublication(outcome);
        return candidates.ToHashSet(StringComparer.Ordinal);
    }
}
