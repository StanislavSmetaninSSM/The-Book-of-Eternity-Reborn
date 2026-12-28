using BookOfEternityClient.Services;

namespace BookOfEternityClient.Core;

public partial class FileSystemManager
{
    // Diagnostic control for the one held browser autosave source window.
    internal bool BrowserSaveArchiveSourceReadReuseEnabled { get; set; } = true;

    /// <summary>
    /// Selects the already-held browser original for one private autosave archive
    /// source copy. Other save producers and unsupported access modes retain
    /// their independently recovering ordinary readers.
    /// </summary>
    internal SaveArchiveSourceReadScope? BeginBrowserSaveArchiveSourceRead(
        CanonicalWriteLease lease, TrustedLocalGeneration generation)
    {
        if (!BrowserSaveArchiveSourceReadReuseEnabled || !CanReuseCurrentSourceData ||
            lease.Purpose != CanonicalWritePurpose.SessionMutation ||
            lease.WorkerPurpose != null || lease.RetiredWorkerAdmission != null ||
            lease.ExternalPublicationContext != null || lease.MutationIntentRecorder != null ||
            lease.IsLegacyStorageRecovery || lease.BrowserLocalAccess != null)
            return null;
        var original = CurrentBrowserOriginalScope();
        if (original is not { Processing: true, Cleanup: false, Staged: not null } ||
            original.ExpectedState?.Phase != "terminalProcessing")
            return null;
        EnsureWorkerGeneralMutationAllowed(lease);
        // The producer has already resolved existing recovery before reading the
        // snapshot. Authenticate the actual proposed read window independently.
        var scope = new SaveArchiveSourceReadScope(this, lease, original, generation);
        try
        {
            scope.RequireCurrent();
            EnsureWorkerRecoveryAdmission(lease, "browser-autosave-source-begin");
            scope.RequireCurrent();
            return scope;
        }
        catch { scope.Dispose(); throw; }
    }

    /// <summary>
    /// Explicit lexical source lifetime: no new admission, lease, stored read
    /// result, recovery authority or persistent cache. Each member retains the
    /// original ordinary exact-sharing stream and fresh owner/debt checks.
    /// </summary>
    internal sealed class SaveArchiveSourceReadScope : IDisposable
    {
        private readonly FileSystemManager _files;
        private readonly CanonicalWriteLease _lease;
        private readonly BrowserOriginalOperationScope _original;
        private readonly MainAdmission _owner;
        private readonly PendingPlayerActionService.Staged _staged;
        private readonly string _pending;
        private readonly TrustedLocalGeneration _generation;
        private bool _closed;

        internal SaveArchiveSourceReadScope(FileSystemManager files, CanonicalWriteLease lease,
            BrowserOriginalOperationScope original, TrustedLocalGeneration generation)
        {
            _files = files;
            _lease = lease;
            _original = original;
            _owner = lease.MainAdmission ?? throw BrowserOriginalMainCondition.Invalid();
            _staged = original.Staged ?? throw BrowserOriginalMainCondition.Invalid();
            _pending = original.ExpectedPendingJson ?? throw BrowserOriginalMainCondition.Invalid();
            _generation = generation;
        }

        internal void RequireCurrent()
        {
            if (_closed || !ReferenceEquals(_files.CurrentBrowserOriginalScope(), _original) ||
                !ReferenceEquals(_lease.MainAdmission, _owner) || !ReferenceEquals(_original._files, _files) ||
                !ReferenceEquals(_original.Staged, _staged) ||
                !_original.Processing || _original.Cleanup ||
                _original.ExpectedState?.Phase != "terminalProcessing" ||
                _original.ExpectedPendingJson != _pending ||
                _lease.Purpose != CanonicalWritePurpose.SessionMutation ||
                _lease.WorkerPurpose != null || _lease.RetiredWorkerAdmission != null ||
                _lease.ExternalPublicationContext != null || _lease.MutationIntentRecorder != null ||
                _lease.IsLegacyStorageRecovery || _lease.BrowserLocalAccess != null)
                throw BrowserOriginalMainCondition.Invalid();

            _files.EnsureWorkerGeneralMutationAllowed(_lease);
            _owner.RequireMutationAvailable();
            _lease.EnsureNoPendingLocalDecision();
            _original.ValidateOwner(_owner);

            // Every member boundary freshly checks the exact phase tuple with
            // the existing original-reader sharing/identity mechanism. The full
            // signed snapshot and rollback inventory is checked at both ends.
            var scope = _files.CreateOriginalBrowserFileScope(held: true);
            var wait = new BrowserOriginalEvidenceWait(_lease, CancellationToken.None, null);
            if (_files.ReadOriginalBrowserText(PendingPlayerActionService.PendingPath, scope, true, waitContext: wait) != _pending ||
                _files.ReadOriginalBrowserText("input/turn_request.json", scope, true, waitContext: wait) != _staged.RequestJson ||
                _files.ReadOriginalBrowserText(BrowserManifestPath, scope, true, waitContext: wait) != _staged.ManifestJson ||
                _files.ReadOriginalBrowserText(PendingTurnSnapshotAuthority.AuthorityPath, scope, true, waitContext: wait) != _staged.AuthorityJson)
                throw BrowserOriginalMainCondition.Invalid();

            // A read-only source window must never recover newly appeared debt:
            // preserve its original recovery evidence and refuse the candidate.
            _files.EnsureNoLegacyStorageEvidence(_lease);
            try
            {
                if (_files.HasStorageEvidence(_files.LocalPublicationRoot))
                    throw new IOException("Publication evidence appeared during autosave archive source reading.");
            }
            catch (Exception failure)
            {
                throw new CoordinatedStatePublicationUncertainException(failure);
            }
            _files.VerifyCurrentSessionOperation(_lease);
            if (_files.ReadLocalGenerationSnapshot(_lease).Binding != _generation)
                throw BrowserOriginalMainCondition.Invalid();
            _original.ValidateOwner(_owner);
            _lease.EnsureNoPendingLocalDecision();
        }

        internal Task<OrdinaryReadFile?> OpenAsync(string relativePath)
        {
            RequireCurrent();
            return _files.OpenReadOnlyOrdinaryFileAsync(_lease, relativePath);
        }

        internal void Complete()
        {
            RequireCurrent();
            _files.EnsureWorkerRecoveryAdmission(_lease, "browser-autosave-source-final");
            RequireCurrent();
            _closed = true;
        }

        public void Dispose() => _closed = true;
    }
}
