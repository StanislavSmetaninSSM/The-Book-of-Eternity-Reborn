namespace BookOfEternityClient.Core;

public partial class FileSystemManager
{
    /// <summary>
    /// Opens a validated ordinary canonical stream under the supplied participating-writer lease.
    /// </summary>
    /// <param name="lease">
    /// The active lease owned by this manager; this method never acquires another lease.
    /// </param>
    /// <param name="relativePath">
    /// The canonical file path relative to the current game session.
    /// </param>
    /// <param name="cancellationToken">
    /// Cancels preparation before the file is opened.
    /// </param>
    /// <param name="retryTransientOpen">
    /// Preserve the ordinary byte reader's sharing-conflict retries for the open
    /// only. Read, completion and publication are never retried here.
    /// </param>
    /// <returns>
    /// An opened ordinary file requiring completion or abandonment, or <see langword="null"/> when the validated name is absent.
    /// </returns>
    internal Task<OrdinaryReadFile?> OpenOrdinaryReadFileAsync(CanonicalWriteLease lease,
        string relativePath,CancellationToken cancellationToken=default,bool retryTransientOpen=false,
        bool waitForExactSharing=false) =>
        OpenOrdinaryReadFileCoreAsync(lease,relativePath,cancellationToken,retryTransientOpen,recoverBackup:true,
            waitForExactSharing:waitForExactSharing);

    /// <summary>
    /// Streams a participating local read without attempting backup publication recovery.
    /// Uses the caller's existing session lease and the local byte reader's open-only retry.
    /// </summary>
    internal Task<OrdinaryReadFile?> OpenReadOnlyOrdinaryFileAsync(CanonicalWriteLease lease,
        string relativePath, CancellationToken cancellationToken = default) =>
        OpenOrdinaryReadFileCoreAsync(lease,relativePath,cancellationToken,retryTransientOpen:true,recoverBackup:false,
            waitForExactSharing:true);

    private void VerifyOrdinaryStreamBoundary(CanonicalWriteLease lease, bool recoverBackup)
    {
        if (recoverBackup) ResolveBackupPublicationRecovery(lease);
        else VerifyCurrentSessionOperation(lease);
    }

    private async Task<OrdinaryReadFile?> OpenOrdinaryReadFileCoreAsync(CanonicalWriteLease lease,
        string relativePath,CancellationToken cancellationToken,bool retryTransientOpen,bool recoverBackup,bool waitForExactSharing)
    {
        EnsureValidCanonicalWriteLease(lease);
        cancellationToken.ThrowIfCancellationRequested();
        VerifyOrdinaryStreamBoundary(lease, recoverBackup);
        if (!UsesTrustedLocalWriter(lease, relativePath))
            throw new InvalidOperationException("An ordinary stream cannot replace an original transaction's physical authority.");
        var expectedPath = ResolvePath(relativePath);
        var scope = new TrustedLocalFileScope([GameSessionPath]);
        FileStream? stream;
        var waitedForOriginalSharing=false;
        var contention=new OrdinaryContentionWait();
        var originalRead = waitForExactSharing ? new OrdinaryContentionWait.OriginalRead() : null;
        var originalPulse = lease.OriginalCommandSharingWait;
        var originalValidate = lease.ValidateOriginalCommandWait;
        void CheckWaitBinding()
        {
            if (!ReferenceEquals(originalPulse, lease.OriginalCommandSharingWait) ||
                !ReferenceEquals(originalValidate, lease.ValidateOriginalCommandWait))
                throw new InvalidDataException("The original ordinary stream lost its command reader.");
        }
        void ValidateWait() { CheckWaitBinding(); originalValidate?.Invoke(); }
        for (var attempt = 0; ; attempt++)
        {
            if (attempt!=0||waitedForOriginalSharing)
            {
                cancellationToken.ThrowIfCancellationRequested();
                EnsureValidCanonicalWriteLease(lease);
                if(waitedForOriginalSharing)ValidateWait();
            }
            EnsureCanonicalPathStillSafe(relativePath, expectedPath);
            var admittedPath = waitedForOriginalSharing
                ? originalRead!.Observe(scope, expectedPath, out _) : scope.ValidateFile(expectedPath);
            if (!File.Exists(admittedPath))
            {
                if (waitedForOriginalSharing)
                    throw new InvalidDataException("The occupied original ordinary stream disappeared.");
                return null;
            }
            await InvokeBeforeCanonicalReadOpenAsync(relativePath);
            cancellationToken.ThrowIfCancellationRequested();
            if(waitedForOriginalSharing)
            {
                lease.EnsureNoPendingLocalDecision();
                VerifyCurrentSessionOperation(lease);
            }
            else VerifyOrdinaryStreamBoundary(lease,recoverBackup);
            EnsureCanonicalPathStillSafe(relativePath, expectedPath);
            // The common check rejects links and Linux special files before any open.
            try
            {
                stream = OpenValidatedOrdinaryFile(scope, expectedPath, asynchronous: true,
                    out var originalSharing, nullableDataFailure: false, retriesExhausted: false,
                    deferDiagnosticSharing:waitForExactSharing, originalRead:originalRead);
                if(originalSharing!=null)
                {
                    // No source, row or archive entry has been opened. The
                    // retained lease already admitted backup recovery; do not
                    // replay it on every exact sharing observation.
                    waitedForOriginalSharing=true;
                    CheckWaitBinding();
                    if(originalPulse!=null)await originalPulse();
                    await contention.WaitAsync(cancellationToken,originalPulse==null?null:async ()=>
                    {
                        CheckWaitBinding();
                        await originalPulse();
                    });
                    attempt--;
                    continue;
                }
                if(stream==null)
                {
                    if(waitedForOriginalSharing)
                        throw new InvalidDataException("The occupied original ordinary stream disappeared before admission.");
                    return null;
                }
                break;
            }
            catch (Exception ex) when (retryTransientOpen && !waitForExactSharing && IsTransientOrdinaryReadOpenException(ex) &&
                                       attempt < TransientFileAccessRetryCount)
            {
                await Task.Delay(TransientFileAccessRetryDelay, cancellationToken);
            }
        }
        try
        {
            if(waitedForOriginalSharing)ValidateWait();
            if (_hooks?.AfterCanonicalReadInitialValidationAsync != null)
                await _hooks.AfterCanonicalReadInitialValidationAsync(relativePath);
            ObserveCanonicalRead(relativePath);
            VerifyOrdinaryStreamBoundary(lease, recoverBackup);
            if (waitedForOriginalSharing)
            {
                ValidateWait();
                originalRead!.VerifyOpened(scope, expectedPath, stream);
            }
            return new OrdinaryReadFile(this, lease, scope, relativePath, expectedPath, stream, recoverBackup,
                waitedForOriginalSharing ? originalRead : null,
                waitedForOriginalSharing ? ValidateWait : null);
        }
        catch
        {
            await stream.DisposeAsync();
            throw;
        }
    }

    /// <summary>
    /// Owns an ordinary seekable read stream while retaining its lease and completion-validation contract.
    /// </summary>
    internal sealed class OrdinaryReadFile : IAsyncDisposable
    {
        private readonly FileSystemManager _owner;
        private readonly CanonicalWriteLease _lease;
        private readonly TrustedLocalFileScope _scope;
        private readonly string _relativePath;
        private readonly string _expectedPath;
        private readonly bool _recoverBackup;
        private readonly OrdinaryContentionWait.OriginalRead? _originalRead;
        private readonly Action? _validateOriginalWait;
        private FileStream? _stream;
        private bool _completionResolved;

        /// <summary>
        /// Retains the opened ordinary file and its caller-owned validation context.
        /// </summary>
        /// <param name="owner">
        /// The manager responsible for the canonical namespace.
        /// </param>
        /// <param name="lease">
        /// The caller's active canonical lease, which this object never releases.
        /// </param>
        /// <param name="scope">
        /// The validated ordinary game-session scope.
        /// </param>
        /// <param name="relativePath">
        /// The canonical member's relative path.
        /// </param>
        /// <param name="expectedPath">
        /// The full path validated before opening.
        /// </param>
        /// <param name="stream">
        /// The opened seekable file stream whose disposal this object owns.
        /// </param>
        /// <param name="recoverBackup">
        /// Whether the existing save or backup route requires recovery at the boundary.
        /// </param>
        internal OrdinaryReadFile(FileSystemManager owner, CanonicalWriteLease lease, TrustedLocalFileScope scope,
            string relativePath, string expectedPath, FileStream stream, bool recoverBackup,
            OrdinaryContentionWait.OriginalRead? originalRead = null, Action? validateOriginalWait = null)
        {
            _owner = owner; _lease = lease; _scope = scope; _relativePath = relativePath; _expectedPath = expectedPath;
            _stream = stream; Length = stream.Length;
            _recoverBackup = recoverBackup;
            _originalRead = originalRead;
            _validateOriginalWait = validateOriginalWait;
        }

        /// <summary>
        /// Exposes the opened file stream for raw preflight and bounded archive reads.
        /// </summary>
        internal FileStream Stream => _stream ?? throw new ObjectDisposedException(nameof(OrdinaryReadFile));

        /// <summary>
        /// Returns the length of the opened file used for metadata inspection.
        /// </summary>
        internal long Length { get; }

        /// <summary>
        /// Validates the ordinary path, type and current lease after successful consumption.
        /// </summary>
        internal void Complete()
        {
            _ = Stream;
            _owner.VerifyOrdinaryStreamBoundary(_lease, _recoverBackup);
            _owner.CompleteOrdinaryRead(_scope, _relativePath, _expectedPath);
            _validateOriginalWait?.Invoke();
            _originalRead?.VerifyOpened(_scope, _expectedPath, Stream);
            if (Stream.Length != Length)
                throw new InvalidDataException("The ordinary file length changed during stream consumption.");
            _completionResolved = true;
        }

        /// <summary>
        /// Explicitly abandons a failed read without asserting successful completion.
        /// </summary>
        internal void Abandon() { _ = Stream; _completionResolved = true; }

        /// <summary>
        /// Closes the owned stream without releasing its caller's lease.
        /// </summary>
        /// <returns>
        /// Completion of stream disposal, rejecting an unresolved read lifetime.
        /// </returns>
        public async ValueTask DisposeAsync()
        {
            var stream = _stream; _stream = null;
            if (stream != null) await stream.DisposeAsync();
            if (stream != null && !_completionResolved)
                throw new InvalidOperationException("The ordinary file was disposed without completion validation or explicit abandonment.");
        }
    }
}
