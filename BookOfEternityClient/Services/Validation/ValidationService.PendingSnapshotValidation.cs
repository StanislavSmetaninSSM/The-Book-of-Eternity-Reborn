using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text.Json;
using BookOfEternityClient.Core;

namespace BookOfEternityClient.Services;

public partial class ValidationService
{
    private readonly AsyncLocal<PendingSnapshotValidationInvocation?> _pendingSnapshotInvocation = new();
    private PendingSnapshotValidationInvocation? _pendingSnapshotReservation;
    private static readonly string[] PendingSnapshotRequestPaths =
        ["game_state/control/validation_repair_request.json", "input/turn_request.json", "ready/turn_complete.json"];

    /// <summary>
    /// Validates one console post-materialization state using fresh, invocation-local source authority.
    /// Browser and retained-input callers keep their existing validation route.
    /// </summary>
    /// <returns>
    /// Ordered issues after final physical proof and owned lease teardown.
    /// </returns>
    internal Task<List<ValidationIssue>> ValidatePostMaterializedGameStateAsync()
    {
        if (_fs.HasBrowserOriginalOperation || _sameTurnOwnerInputs != null || _prevalidatedPendingTurnSnapshotOverride != null)
            return ValidateGameStateAsync();
        return RunPendingSnapshotValidationAsync(() => ValidateGameStateCoreAsync(
            GameStateValidationSelection.All, false, null, null));
    }

    /// <summary>
    /// Runs one read-only validation invocation using the caller's exact retained lease.
    /// </summary>
    /// <param name="writeLease">
    /// Original caller-owned lease, which remains owned and disposed by the caller.
    /// </param>
    /// <param name="validate">
    /// Validation consumers to execute under the caller's existing ownership.
    /// </param>
    /// <returns>
    /// The consumer's ordered issues or its original failure.
    /// </returns>
    private Task<List<ValidationIssue>> RunBorrowedPendingSnapshotValidationAsync(
        FileSystemManager.CanonicalWriteLease writeLease, Func<Task<List<ValidationIssue>>> validate)
    {
        ArgumentNullException.ThrowIfNull(writeLease);
        ArgumentNullException.ThrowIfNull(validate);
        return RunPendingSnapshotValidationCoreAsync(validate,
            () => _fs.BeginBorrowedPendingSnapshotValidationRead(writeLease));
    }

    /// <summary>
    /// Reserves one validator invocation, authenticates its source twice and closes before publication.
    /// </summary>
    /// <param name="validate">
    /// Read-only validation consumers whose issues are withheld until final proof succeeds.
    /// </param>
    /// <returns>
    /// The consumer's ordered issues after proof and close; failures retain their primary exception.
    /// </returns>
    private Task<List<ValidationIssue>> RunPendingSnapshotValidationAsync(Func<Task<List<ValidationIssue>>> validate) =>
        RunPendingSnapshotValidationCoreAsync(validate,
            () => _fs.BeginPendingSnapshotValidationRead(CancellationToken.None));

    /// <summary>
    /// Shares entry and final source proof across owned and borrowed read lifetimes.
    /// </summary>
    /// <param name="validate">
    /// Read-only consumers whose ordered issues are withheld until proof and close succeed.
    /// </param>
    /// <param name="beginRead">
    /// Synchronous factory that reserves the original access in this execution flow.
    /// </param>
    /// <returns>
    /// Ordered issues after proof and close, preserving the primary failure when either fails.
    /// </returns>
    private async Task<List<ValidationIssue>> RunPendingSnapshotValidationCoreAsync(
        Func<Task<List<ValidationIssue>>> validate, Func<FileSystemManager.PendingSnapshotValidationReadScope> beginRead,
        WorldValidationInvocation? existingAdmission = null, CompletedLocationComparison? completedLocation = null,
        bool ordinaryPreSend = false, bool ordinaryCanonical = false, string? loadedGeneration = null)
    {
        ArgumentNullException.ThrowIfNull(validate);
        _pendingSnapshotInvocation.Value?.RequireCurrent();
        var admitted = existingAdmission ?? new WorldValidationInvocation(false, false, pendingReserved: true);
        var invocation = new PendingSnapshotValidationInvocation(this, admitted);
        lock (_worldReadGate)
        {
            var completedAdmission = existingAdmission is not null && completedLocation is not null &&
                existingAdmission.CompletedLocationReserved && !existingAdmission.Closed &&
                ReferenceEquals(_worldReservation, existingAdmission) &&
                ReferenceEquals(_worldValidationInvocation.Value, existingAdmission) && _worldValidationCalls == 1;
            if ((!completedAdmission && (_worldReservation != null || _worldValidationCalls != 0 ||
                    _prevalidatedPendingTurnSnapshotOverride != null)) || _worldOverrideMutations != 0 ||
                _pendingSnapshotReservation != null || _sameTurnOwnerInputs != null ||
                (existingAdmission is not null && !completedAdmission))
                throw new InvalidOperationException("Pending snapshot validation conflicts with another validator consumer.");
            if (existingAdmission is null) _worldValidationCalls++;
            _worldReservation = admitted;
            _pendingSnapshotReservation = invocation;
        }
        var previous = _pendingSnapshotInvocation.Value;
        var previousWorld = _worldValidationInvocation.Value;
        _pendingSnapshotInvocation.Value = invocation;
        _worldValidationInvocation.Value = admitted;
        Exception? primary = null;
        List<ValidationIssue>? issues = null;
        FileSystemManager.MainAdmission? loadedOwner = null, loadedPhysical = null;
        try
        {
            // The synchronous issuer installs ambient ownership in this flow before OpenAsync yields.
            if (loadedGeneration is not null) loadedOwner = _fs.RequireLoadedCanonicalAdmission(loadedGeneration, loadedOwner);
            invocation.Physical = beginRead();
            await invocation.Physical.OpenAsync();
            if (loadedGeneration is not null) loadedPhysical = invocation.Physical.Lease!.MainAdmission;
            invocation.Evidence = CapturePendingSnapshotEvidence(invocation.Physical);
            invocation.Active = true;
            OrdinaryCanonicalRead? idleRead = null;
            if (ordinaryPreSend || loadedGeneration is not null)
            {
                if (invocation.Evidence.CreateLookup().Status != ValidatedPendingTurnSnapshotStatus.Missing)
                    throw new InvalidDataException("Ordinary pre-send requires a missing original.");
                idleRead = CaptureOrdinaryCanonicalRead(invocation.Physical, ordinaryCanonical);
                if (ordinaryCanonical)
                {
                    if (loadedGeneration is null) admitted.OrdinaryCanonical = idleRead;
                    else admitted.LoadedCanonical = idleRead;
                }
                if (loadedGeneration is not null)
                {
                    _fs.RequireLoadedCanonicalAdmission(loadedGeneration, loadedOwner);
                    if (_fs.ReadExistingSessionGeneration(invocation.Physical.Lease!) != loadedGeneration)
                        throw new InvalidDataException("Loaded canonical generation changed.");
                }
            }
            invocation.RequireCurrent();
            if (completedLocation is not null)
            {
                await completedLocation.RequireCurrentAsync(_fs, invocation.Physical.Lease!);
                admitted.LocationIds = completedLocation.CopyIds();
                admitted.OffscreenNpcRows = completedLocation.OffscreenNpcRows;
            }
            issues = await validate();
            await CompareCompletedTreatmentItemsAsync(invocation, issues);
            if (idleRead is not null)
                idleRead.RequireSame(CaptureOrdinaryCanonicalRead(invocation.Physical, ordinaryCanonical, interpret: false));
            invocation.RequireCurrent();
            invocation.Evidence.RequireSame(CapturePendingSnapshotEvidence(invocation.Physical));
            if (loadedGeneration is not null)
            {
                _fs.RequireLoadedCanonicalAdmission(loadedGeneration, loadedOwner);
                if (_fs.ReadExistingSessionGeneration(invocation.Physical.Lease!) != loadedGeneration)
                    throw new InvalidDataException("Loaded canonical generation changed while validating.");
            }
            if (completedLocation is not null)
                await completedLocation.RequireCurrentAsync(_fs, invocation.Physical.Lease!);
            invocation.RequireCurrent();
        }
        catch (Exception error) { primary = error; }
        finally
        {
            invocation.Closed = true;
            invocation.Active = false;
            admitted.LocationIds = null;
            admitted.OffscreenNpcRows = null;
            admitted.OrdinaryCanonical = null;
            admitted.LoadedCanonical = null;
            try { if (invocation.Physical != null) await invocation.Physical.DisposeAsync(); }
            catch (Exception close)
            {
                if (primary == null) primary = close;
                else try { primary.Data["PendingSnapshotValidation.CloseFailure"] = close; } catch { }
            }
            finally
            {
                lock (_worldReadGate)
                    if (ReferenceEquals(_pendingSnapshotReservation, invocation)) _pendingSnapshotReservation = null;
                if (existingAdmission is null) ReleaseWorldValidation(admitted);
                _pendingSnapshotInvocation.Value = previous;
                _worldValidationInvocation.Value = previousWorld;
            }
        }
        if (primary != null) ExceptionDispatchInfo.Capture(primary).Throw();
        invocation.Physical!.RequireOwnerAfterClose();
        if (loadedGeneration is not null) _fs.RequireLoadedCanonicalAdmission(loadedGeneration, loadedOwner, loadedPhysical);
        LogValidationErrors(issues!);
        return issues!;
    }

    /// <summary>
    /// Retrieves a fresh DTO copy from the current source proof, refusing foreign or retired contexts.
    /// </summary>
    /// <param name="writeLease">
    /// Optional explicit lease; only the invocation's exact original lease is accepted.
    /// </param>
    /// <returns>
    /// The invocation lookup, or null when no pending-snapshot invocation exists.
    /// </returns>
    private ValidatedPendingTurnSnapshotLookup? CurrentPendingSnapshotLookup(FileSystemManager.CanonicalWriteLease? writeLease = null)
    {
        var current = _pendingSnapshotInvocation.Value;
        lock (_worldReadGate)
            if (_pendingSnapshotReservation != null && !ReferenceEquals(current, _pendingSnapshotReservation))
                throw new InvalidOperationException("Foreign validation cannot consume reserved pending snapshot evidence.");
        if (current == null) return null;
        current.RequireCurrent();
        if (writeLease != null && !ReferenceEquals(writeLease, current.Physical!.Lease))
        {
            current.Invalidated = true;
            throw new InvalidOperationException("Pending snapshot lookup supplied a foreign lease.");
        }
        return current.Evidence!.CreateLookup();
    }

    /// <summary>
    /// Authenticates physical source bytes with the unchanged authority checker and captures its actual reads.
    /// </summary>
    /// <param name="physical">
    /// The original active read-only scope; no new lease or owner is acquired.
    /// </param>
    /// <returns>
    /// Immutable serialized manifest, original status and exact physical dependency bytes.
    /// </returns>
    private PendingSnapshotEvidence CapturePendingSnapshotEvidence(FileSystemManager.PendingSnapshotValidationReadScope physical)
    {
        physical.RequireCurrent();
        var reads = new Dictionary<string, byte[]?>(StringComparer.Ordinal);
        byte[]? Read(string path)
        {
            if (!PendingTurnSnapshotAuthority.IsSafeRelativePath(path)) return null;
            if (reads.TryGetValue(path, out var existing)) return existing;
            var bytes = _fs.ReadFileBytesSync(physical.Lease!, path);
            reads.Add(path, bytes);
            return bytes;
        }
        string? Text(string path) => Read(path) is { } bytes ? DecodePendingSnapshotText(bytes) : null;
        var manifestJson = Text(PendingTurnSnapshotManifestPath);
        var manifest = ParseValidationPendingTurnSnapshotManifest(manifestJson);
        var authority = Text(PendingTurnSnapshotAuthority.AuthorityPath);
        var digests = new Dictionary<string, string?>(StringComparer.Ordinal);
        var opaque = manifest is { BrowserActionId: null, BrowserSessionGeneration: null, BrowserOriginalMainCondition: null } &&
                     physical.Lease!.BrowserLocalAccess is null &&
                     PendingTurnSnapshotAuthority.TryReadDetachedAuthorityPayload(authority, out var declared) &&
                     declared?.RollbackHashMode == PendingTurnSnapshotAuthority.ExactRollbackHashMode
            ? PendingTurnSnapshotAuthority.CopyNormalizedRollbackCoordinates(manifest.RollbackBackups)
                .GroupBy(static row => row.Value, StringComparer.OrdinalIgnoreCase)
                .Where(group => group.All(row =>
                    string.Equals(row.Value, group.Key, StringComparison.Ordinal) &&
                    PendingTurnSnapshotAuthority.IsOpaqueLoreRollbackSibling(row.Key, row.Value)) &&
                    _fs.UsesTrustedLocalWriter(physical.Lease!, group.Key))
                .Select(static group => group.Key)
                .ToHashSet(StringComparer.Ordinal)
            : null;

        string? ExactRollbackHash(string path)
        {
            if (opaque?.Contains(path) != true)
                return Read(path) is { } bytes ? Convert.ToHexString(SHA256.HashData(bytes)) : null;
            if (digests.TryGetValue(path, out var existing)) return existing;
            physical.RequireCurrent();
            using var bypass = FileSystemManager.SuppressValidationReuse();
            var digest = _fs.ReadExactOrdinarySha256Async(physical.Lease!, path).GetAwaiter().GetResult();
            physical.RequireCurrent();
            digests.Add(path, digest);
            return digest;
        }

        // Include absent alternatives even when the first request matches and the old checker short-circuits.
        foreach (var path in PendingSnapshotRequestPaths) _ = Read(path);
        var status = manifest == null
            ? manifestJson == null ? ValidatedPendingTurnSnapshotStatus.Missing : ValidatedPendingTurnSnapshotStatus.Unusable
            : IsValidatedPendingTurnSnapshotManifestUsable(manifest, authority, physical.Lease, Read, Text,
                opaque?.Count > 0 ? ExactRollbackHash : null)
                ? ValidatedPendingTurnSnapshotStatus.Usable : ValidatedPendingTurnSnapshotStatus.Unusable;
        // An unusable manifest may make the checker stop before reading its whole rollback map.
        // Retain those safe declared dependencies too, without rereading anything the checker consumed.
        if (manifest?.RollbackBackups is { } backups)
            foreach (var path in backups.Values)
            {
                if (opaque?.Contains(path) == true) _ = ExactRollbackHash(path);
                else _ = Read(path);
            }
        physical.RequireCurrent();
        return new(status, manifest == null ? null : JsonSerializer.Serialize(manifest, ManifestHashJsonOpts), reads, digests);
    }

    /// <summary>
    /// Keeps one invocation's source immutable while allowing independent consumer DTOs.
    /// </summary>
    /// <param name="status">
    /// Actual reader authentication status, including Missing and Unusable.
    /// </param>
    /// <param name="manifestJson">
    /// Private manifest serialization, or null when parsing produced no manifest.
    /// </param>
    /// <param name="reads">
    /// Exact bytes and absences observed by this authentication pass.
    /// </param>
    /// <param name="digests">
    /// Same-pass exact hash or absence for trusted, opaque rollback siblings only.
    /// </param>
    private sealed class PendingSnapshotEvidence(ValidatedPendingTurnSnapshotStatus status, string? manifestJson,
        Dictionary<string, byte[]?> reads, Dictionary<string, string?> digests)
    {
        /// <summary>
        /// Creates an independent DTO without sharing mutable entry authority.
        /// </summary>
        /// <returns>
        /// Original status and a freshly deserialized manifest, when present.
        /// </returns>
        internal ValidatedPendingTurnSnapshotLookup CreateLookup() => new(status,
            manifestJson == null ? null : JsonSerializer.Deserialize<ValidationPendingTurnSnapshotManifest>(manifestJson, ManifestJsonOpts));

        /// <summary>
        /// Rejects any changed dependency, absence, status or serialized source before issue publication.
        /// </summary>
        /// <param name="fresh">
        /// A separate physical authentication pass under the same held lease.
        /// </param>
        internal void RequireSame(PendingSnapshotEvidence fresh)
        {
            if (status != fresh.Status || manifestJson != fresh.ManifestJson || reads.Count != fresh.Reads.Count ||
                reads.Any(pair => !fresh.Reads.TryGetValue(pair.Key, out var bytes) ||
                    (pair.Value == null ? bytes != null : bytes == null || !pair.Value.AsSpan().SequenceEqual(bytes))) ||
                digests.Count != fresh.Digests.Count ||
                digests.Any(pair => !fresh.Digests.TryGetValue(pair.Key, out var digest) ||
                    !string.Equals(pair.Value, digest, StringComparison.Ordinal)))
                throw new InvalidDataException("Pending snapshot dependencies changed during validation.");
        }
        /// <summary>
        /// Reader status observed by this authentication pass.
        /// </summary>
        private ValidatedPendingTurnSnapshotStatus Status => status;
        /// <summary>
        /// Immutable source serialization, or null when no manifest parsed.
        /// </summary>
        private string? ManifestJson => manifestJson;
        /// <summary>
        /// Private dependency bytes and absences retained by this pass.
        /// </summary>
        private Dictionary<string, byte[]?> Reads => reads;
        private Dictionary<string, string?> Digests => digests;
    }

    /// <summary>
    /// Binds one validator reservation to its original flow, lease and immutable source evidence.
    /// </summary>
    /// <param name="service">
    /// Validator instance exclusively reserved by this invocation.
    /// </param>
    /// <param name="admitted">
    /// Shared instance-admission identity used by existing World and Meta cache guards.
    /// </param>
    private sealed class PendingSnapshotValidationInvocation(ValidationService service, WorldValidationInvocation admitted)
    {
        internal FileSystemManager.PendingSnapshotValidationReadScope? Physical;
        internal PendingSnapshotEvidence? Evidence;
        internal bool Active, Closed, Invalidated;

        /// <summary>
        /// Requires the exact active invocation and preserves invalidation irreversibly.
        /// </summary>
        internal void RequireCurrent()
        {
            try
            {
                lock (service._worldReadGate)
                    if (!Active || Closed || Invalidated || admitted.Closed ||
                        !ReferenceEquals(service._pendingSnapshotInvocation.Value, this) ||
                        !ReferenceEquals(service._pendingSnapshotReservation, this) ||
                        !ReferenceEquals(service._worldValidationInvocation.Value, admitted) ||
                        !ReferenceEquals(service._worldReservation, admitted))
                        throw new InvalidOperationException("Pending snapshot invocation is no longer current.");
                Physical!.RequireCurrent();
            }
            catch { Invalidated = true; throw; }
        }
    }
}
