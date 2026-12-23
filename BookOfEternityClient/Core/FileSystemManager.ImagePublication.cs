using System.Security.Cryptography;
using BookOfEternityClient.Services;

namespace BookOfEternityClient.Core;

internal sealed record CanonicalLocalImageChange(string RelativePath, TrustedLocalFileImage Before, TrustedLocalFileImage After);

public partial class FileSystemManager
{
    /// <summary>
    /// Captures one ordinary create-only rollback copy without buffering its input.
    /// Returns null to keep the existing writer for other routes or an existing destination.
    /// </summary>
    internal async Task<string?> TryCaptureOrdinaryRollbackImageAsync(
        CanonicalWriteLease lease, string relativePath, string backupPath)
    {
        var (handled, hash) = await TryCaptureOrdinaryCreateOnlyImageAsync(lease, relativePath, backupPath);
        return !handled ? null : hash ??
            throw new IOException($"Canonical file '{relativePath}' disappeared while its rollback baseline was captured.");
    }

    /// <summary>
    /// Copies a freshly observed ordinary file to an absent destination without buffering the image.
    /// A handled null hash denotes source absence; an unhandled result leaves the original route in charge.
    /// </summary>
    internal async Task<(bool Handled, string? Hash)> TryCaptureOrdinaryCreateOnlyImageAsync(
        CanonicalWriteLease lease, string relativePath, string destinationPath)
    {
        if (lease.BrowserLocalAccess != null || !UsesTrustedLocalWriter(lease, relativePath) ||
            !UsesTrustedLocalWriter(lease, destinationPath))
            return (false, null);
        EnsureWorkerGeneralMutationAllowed(lease);
        lease.EnsureNoPendingLocalDecision();
        if (FileExists(lease, destinationPath))
            return (false, null);

        var source = await CaptureOrdinaryPublicationImageAsync(lease, relativePath);
        if (source == null)
            return (true, null);

        var outcome = await PublishLocalImageFilesAsync(lease,
            [new(destinationPath, TrustedLocalFileImage.FromBytes(null), source)]);
        RequireCommittedLocalPublication(outcome);
        return (true, source.Sha256);
    }

    private async Task<TrustedLocalFileImage?> CaptureOrdinaryPublicationImageAsync(
        CanonicalWriteLease lease, string relativePath, bool readOnly = false)
    {
        var open = readOnly
            ? await OpenReadOnlyOrdinaryFileAsync(lease, relativePath)
            : await OpenOrdinaryReadFileAsync(lease,relativePath,retryTransientOpen:true,
                waitForExactSharing:lease.WorkerPurpose==null&&lease.BrowserLocalAccess==null&&!HasBrowserOriginalOperation);
        if (open == null) return null;
        string hash;
        long length;
        await using (open)
        {
            try
            {
                length = open.Length;
                hash = Convert.ToHexString(await SHA256.HashDataAsync(open.Stream));
                if (open.Stream.Position != length || open.Stream.Length != length)
                    throw new InvalidDataException("The ordinary image source changed length during capture.");
                open.Complete();
            }
            catch
            {
                open.Abandon();
                throw;
            }
        }
        return TrustedLocalFileImage.FromObservedFile(
            new TrustedLocalFileScope([GameSessionPath]), ResolvePath(relativePath), length, hash);
    }

    private bool CanPublishOrdinaryCleanupImages(CanonicalWriteLease lease, string relativePath) =>
        !HasBrowserOriginalOperation && lease.BrowserLocalAccess is null && lease.WorkerPurpose is null &&
        UsesTrustedLocalWriter(lease, relativePath);

    /// <summary>
    /// Removes only an enrolled opaque rollback sibling through the normal journal,
    /// with a file-backed before-image. Other cleanup uses its original writer.
    /// </summary>
    internal async Task<bool> TryDeleteOrdinaryOpaqueRollbackImageAsync(
        CanonicalWriteLease lease, string logicalPath, string backupPath)
    {
        if (!PendingTurnSnapshotAuthority.IsOpaqueLoreRollbackSibling(logicalPath, backupPath) ||
            !CanPublishOrdinaryCleanupImages(lease, backupPath))
            return false;
        using var mutation = BeginValidationMutation(lease);
        EnsureWorkerGeneralMutationAllowed(lease);
        lease.EnsureNoPendingLocalDecision();
        var before = await CaptureOrdinaryPublicationImageAsync(lease, backupPath, readOnly: true);
        if (before == null) return false;
        var outcome = await PublishLocalImageFilesAsync(lease,
            [new(backupPath, before, TrustedLocalFileImage.FromBytes(null))],
            validatePreparedNamespace: () => VerifyCurrentSessionOperation(lease));
        RequireCommittedLocalPublication(outcome);
        return true;
    }

    /// <summary>
    /// Publishes declared before and after file images, retaining mutation admission across recovery, preparation and cleanup.
    /// </summary>
    /// <param name="lease">
    /// Original active canonical lease; ownership and disposal remain with its caller.
    /// </param>
    /// <param name="changes">
    /// Declared members and their original before and desired after states; the publication route validates the set.
    /// </param>
    /// <param name="cancellationToken">
    /// Cancellation observed by the existing operation; the default token does not request cancellation.
    /// </param>
    /// <param name="validatePreparedNamespace">
    /// Optional original namespace and generation fence, repeated before each publication attempt.
    /// </param>
    /// <returns>
    /// The original committed, rolled-back or uncertain publication outcome.
    /// </returns>
    internal async Task<TrustedLocalPublicationOutcome> PublishLocalImageFilesAsync(CanonicalWriteLease lease,
        IReadOnlyList<CanonicalLocalImageChange> changes, CancellationToken cancellationToken = default,
        Action? validatePreparedNamespace = null)
    {
        using var validationMutation = BeginValidationMutation(lease);
        // The established helper resolves retained B1 debt before its ordinary
        // generation fence. Its name reflects the first migrated consumer;
        // the recovery authority and typed uncertainty are shared B1 behavior.
        ResolveBackupPublicationRecovery(lease);
        if (changes.Count == 0 || changes.Any(change => !UsesTrustedLocalWriter(lease, change.RelativePath)))
            throw new InvalidOperationException("An image publication requires ordinary declared canonical members.");
        var generation = ReadLocalGenerationSnapshot(lease);
        var members = changes.Select(change => new TrustedLocalImageChange(
            ResolvePath(change.RelativePath), change.Before, change.After)).ToList();
        if (!generation.Binding.Exists)
        {
            var created = GenerationCreation(Guid.NewGuid().ToString("N"));
            members.Add(new(created.Path, TrustedLocalFileImage.FromBytes(null), TrustedLocalFileImage.FromBytes(created.After)));
        }
        var scope = new TrustedLocalFileScope([BasePath]);
        var registrations = new List<InProcessMutationRegistration>();
        void Revalidate()
        {
            ResolveBackupPublicationRecovery(lease);
            if (ReadLocalGenerationSnapshot(lease).Binding != generation.Binding)
                throw new InvalidDataException("The session generation changed during image preparation.");
            foreach (var member in members)
                if (!member.Before.MatchesFile(scope, member.Path))
                    throw new InvalidDataException("An image member changed before publication.");
        }
        try
        {
            foreach (var member in members)
            {
                scope.EnsureDirectory(Path.GetDirectoryName(member.Path)!);
                scope.ValidateFile(member.Path);
                registrations.Add(new InProcessMutationRegistration(member.Path));
            }
            foreach (var change in changes)
            {
                var canonicalPath = ResolvePath(change.RelativePath);
                await InvokeBeforeCanonicalMutationBoundaryAsync(change.RelativePath);
                EnsureCanonicalMutationBoundary(change.RelativePath, canonicalPath);
                await InvokeAfterCanonicalMutationBoundaryValidatedAsync(change.RelativePath);
            }
            cancellationToken.ThrowIfCancellationRequested();
            var publisher = new TrustedLocalFilePublication(this, scope);
            for (var attempt = 0; ; attempt++)
            {
                Revalidate();
                validatePreparedNamespace?.Invoke();
                var outcome = publisher.PublishImagesWithOutcome(lease, generation.Binding, members, _hooks?.LocalPublicationObserver);
                if (outcome.Disposition == TrustedLocalPublicationDisposition.Committed && !generation.Binding.Exists)
                    CanonicalRootAuthorityIdentity.AdvanceSessionGenerationRevision();
                if (outcome.Disposition != TrustedLocalPublicationDisposition.RolledBack ||
                    outcome.Failure is InvalidDataException || outcome.Failure == null ||
                    !IsTransientFileAccessException(outcome.Failure) || attempt >= TransientFileAccessRetryCount - 1)
                    return outcome;
                await Task.Delay(TransientFileAccessRetryDelay, cancellationToken);
            }
        }
        finally { foreach (var registration in registrations) registration.Dispose(); }
    }
}
