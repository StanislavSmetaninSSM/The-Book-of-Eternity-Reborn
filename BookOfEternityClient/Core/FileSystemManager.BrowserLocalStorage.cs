using BookOfEternityClient.Services;

namespace BookOfEternityClient.Core;

// Created only by the original browser handler under its live canonical lease.
// JSON describes recovery evidence; it never supplies a live main/worker pin.
internal sealed class BrowserLocalStorageAccess(FileSystemManager files,
    FileSystemManager.CanonicalWriteLease lease, string root, string generation, string? profilePath) : IDisposable
{
    internal string Root { get; } = root;
    internal string Generation { get; } = generation;
    internal string? ProfilePath { get; } = profilePath;
    internal Func<string, byte[]?, Task>? RecordIntent { get; set; }
    internal void Validate()
    {
        files.EnsureCanonicalWriteLeaseActive(lease);
        files.VerifyCurrentSessionOperation(lease);
        if (!ReferenceEquals(lease.BrowserLocalAccess, this) ||
            !string.Equals(files.ReadExistingSessionGeneration(lease), Generation, StringComparison.Ordinal))
            throw new InvalidDataException("Original browser storage scope no longer owns its generation.");
        lease.EnsureNoPendingLocalDecision();
    }
    internal bool OwnsArtifact(string path) => path.StartsWith(Root + "/", StringComparison.Ordinal);
    public void Dispose()
    {
        RecordIntent = null;
        if (ReferenceEquals(lease.BrowserLocalAccess, this)) lease.BrowserLocalAccess = null;
    }
}

public partial class FileSystemManager
{
    private string RegisteredDarenProfilePath => TrustedLocalFilePublication.NormalizeAuthorityPath(
        Path.Combine(BasePath, DarenQteRewardProfileService.ProfileRelativePath.Replace('/', Path.DirectorySeparatorChar)),
        OperatingSystem.IsWindows());
    internal IReadOnlyList<string> ReadPendingBrowserPublicationScratch(CanonicalWriteLease lease)
    {
        var windows = OperatingSystem.IsWindows();
        var root = TrustedLocalFilePublication.NormalizeAuthorityPath(ResolvePath(ExplorerLocalTurnRollbackArtifacts.Root), windows);
        return new TrustedLocalFilePublication(this, new TrustedLocalFileScope([BasePath])).ReadBrowserRecoveryScratch(lease)
            .Select(path => TrustedLocalFilePublication.NormalizeAuthorityPath(path, windows))
            // External profile scratch is outside GameSession. Filter before relative conversion.
            .Where(path => path.StartsWith(root + Path.DirectorySeparatorChar,
                windows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            .Select(path => GetLocalRelativePath(GameSessionPath, path, windows)).ToArray();
    }

    // Reads need the active original lease but do not grant an external mutation.
    // Used by actual browser state refresh after its transaction scope has closed.
    internal Task<byte[]?> ReadLocalDarenProfileAsync(CanonicalWriteLease lease, CancellationToken token = default) =>
        ReadOriginalLocalEvidenceAsync(lease, asynchronous: true, relativeEvidencePath: null, token);

    // Both exact locally authorized readers use the same constructor admission,
    // sharing policy and original lease. The canonical lease excludes another
    // participating writer; only an independent physical holder can delay this
    // opened-name read. Do not acquire another canonical scope or retry copying,
    // callbacks, or completion checks. The synchronous branch never awaits.
    private async Task<byte[]?> ReadOriginalLocalEvidenceAsync(CanonicalWriteLease lease,
        bool asynchronous, string? relativeEvidencePath, CancellationToken token = default)
    {
        // Preserve the original order: owner admission precedes even scope construction.
        EnsureCanonicalWriteLeaseActive(lease);
        VerifyCurrentSessionOperation(lease);
        var scope = new TrustedLocalFileScope([relativeEvidencePath == null ? BasePath : GameSessionPath]);
        var path = relativeEvidencePath == null ? RegisteredDarenProfilePath : ResolvePath(relativeEvidencePath);
        var contention = new OrdinaryContentionWait();
        var originalRead = new OrdinaryContentionWait.OriginalRead();
        var waited = false;
        var progress = lease.OriginalCommandSharingWait;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            if (waited)
            {
                EnsureCanonicalWriteLeaseActive(lease);
                VerifyCurrentSessionOperation(lease);
                lease.ValidateOriginalCommandWait?.Invoke();
            }

            using var stream = OpenValidatedOrdinaryFile(scope, path, asynchronous, out var sharing,
                nullableDataFailure: false, retriesExhausted: false,
                deferDiagnosticSharing: true, share: FileShare.Read, originalRead: originalRead);
            if (sharing != null)
            {
                waited = true;
                // The exact file constructor refused before the first byte.
                // Keep the original progress protocol, not a new command.
                if (asynchronous)
                {
                    if (progress != null) await progress();
                    await contention.WaitAsync(token, progress);
                }
                else
                {
                    Action? pulse = progress == null ? null : () => progress().GetAwaiter().GetResult();
                    pulse?.Invoke();
                    contention.Wait(token, pulse);
                }
                continue;
            }
            if (waited) lease.ValidateOriginalCommandWait?.Invoke();
            if (stream == null)
            {
                if (waited) throw new InvalidDataException("Original occupied evidence disappeared before admission.");
                VerifyCurrentSessionOperation(lease);
                return null;
            }

            originalRead.VerifyOpened(scope, path, stream);
            // These existing APIs return a byte array; allocate it once from
            // the admitted handle, not an additional full-sized intermediate.
            var length = stream.Length;
            if (length > Array.MaxLength) throw new IOException("Local evidence exceeds byte-array capacity.");
            var bytes = new byte[(int)length];
            if (asynchronous) await stream.ReadExactlyAsync(bytes, token);
            else stream.ReadExactly(bytes);
            if (stream.Length != length) throw new InvalidDataException("Original local evidence length changed during read.");
#if DEBUG
            if (relativeEvidencePath != null) _hooks?.AfterSnapshotEvidenceRead?.Invoke(relativeEvidencePath);
#endif
            scope.ValidateFile(path, allowMissing: false);
            originalRead.VerifyOpened(scope, path, stream);
            VerifyCurrentSessionOperation(lease);
            return bytes;
        }
    }
    internal void RequireDeclaredDarenProfile(CanonicalWriteLease lease)
    {
        EnsureWorkerGeneralMutationAllowed(lease);
        var access = lease.BrowserLocalAccess ?? throw new InvalidOperationException("Original declared browser scope is missing.");
        access.Validate();
        if (access.ProfilePath != RegisteredDarenProfilePath)
            throw new InvalidOperationException("Daren profile is not a declared member of the original browser transaction.");
        new TrustedLocalFileScope([BasePath]).ValidateFile(RegisteredDarenProfilePath);
    }
    internal async Task PublishLocalDarenProfileAsync(CanonicalWriteLease lease, byte[]? content, CancellationToken token = default)
    {
        RequireDeclaredDarenProfile(lease);
        var before = await ReadLocalDarenProfileAsync(lease, token);
        RequireCommittedLocalPublication(await PublishLocalCoreAsync(lease,
            TrustedLocalGeneration.Existing(lease.BrowserLocalAccess!.Generation),
            [new(RegisteredDarenProfilePath, before, content)], token));
    }

    internal IReadOnlyList<string> ListBrowserStorageEvidence(CanonicalWriteLease lease)
    {
        EnsureCanonicalWriteLeaseActive(lease);
        VerifyCurrentSessionOperation(lease);
        return EnumerateLocalTreeFiles(new TrustedLocalFileScope([GameSessionPath]), ResolvePath(ExplorerLocalTurnRollbackArtifacts.Root))
            .Select(path => GetLocalRelativePath(GameSessionPath, path, OperatingSystem.IsWindows())).ToArray();
    }

    /// <summary>
    /// Reads exact physical evidence under the original lease and validates its local namespace before and after the read.
    /// </summary>
    /// <param name="lease">
    /// Active original canonical lease for the current session operation.
    /// </param>
    /// <param name="relativePath">
    /// Session-relative evidence path validated by the existing trusted local scope.
    /// </param>
    /// <returns>
    /// Exact file bytes, or null when the evidence file is absent.
    /// </returns>
    internal byte[]? ReadBrowserStorageEvidence(CanonicalWriteLease lease, string relativePath)
    {
        ArgumentNullException.ThrowIfNull(relativePath);
        return ReadOriginalLocalEvidenceAsync(lease, asynchronous: false,
            relativeEvidencePath: relativePath).GetAwaiter().GetResult();
    }

    internal BrowserLocalStorageAccess BeginBrowserLocalStorage(CanonicalWriteLease lease, string root, string generation, bool includeDaren = false)
    {
        EnsureCanonicalWriteLeaseActive(lease);
        VerifyCurrentSessionOperation(lease);
        if (lease.BrowserLocalAccess != null || lease.MutationIntentRecorder != null ||
            lease.IsLegacyStorageRecovery || !root.StartsWith(ExplorerLocalTurnRollbackArtifacts.Root + "/", StringComparison.Ordinal) ||
            !string.Equals(ReadExistingSessionGeneration(lease), generation, StringComparison.Ordinal))
            throw new InvalidOperationException("Browser storage requires its original supported lease and generation.");
        var access = new BrowserLocalStorageAccess(this, lease, root, generation, includeDaren ? RegisteredDarenProfilePath : null);
        lease.BrowserLocalAccess = access;
        access.Validate();
        return access;
    }
}
