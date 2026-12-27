using System.Buffers;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text;
using BookOfEternityClient.Services;

namespace BookOfEternityClient.Core;

public partial class FileSystemManager
{
    // Endpoint/status discovery is diagnostic only. It must neither recover a
    // canonical journal nor acquire a write lease or infer authority from a PID.
    internal async Task<string?> ReadDiagnosticStatusAsync(string relativePath, CancellationToken cancellationToken = default, Func<Task>? onSharingWait = null) =>
        (await ReadDiagnosticStatusCoreAsync(relativePath, waitForSharing: true, cancellationToken, onSharingWait)).Content;

    internal Task<(string? Content, bool Busy)> PollDiagnosticStatusAsync(string relativePath, CancellationToken cancellationToken = default) =>
        ReadDiagnosticStatusCoreAsync(relativePath, waitForSharing: false, cancellationToken);

    private async Task<(string? Content, bool Busy)> ReadDiagnosticStatusCoreAsync(
        string relativePath, bool waitForSharing, CancellationToken cancellationToken, Func<Task>? onSharingWait = null)
    {
        if(relativePath is not ("game_state/control/gm_bridge_status.json" or "game_state/control/gm_daemon_status.json"))
            throw new InvalidDataException("Unsupported diagnostic status path.");
        var path=ResolvePath(relativePath);
        var scope=new TrustedLocalFileScope([GameSessionPath]);
        FileStream? opened;
        var contention=new OrdinaryContentionWait();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!File.Exists(scope.ValidateFile(path))) return (null, false);
            opened = OpenValidatedOrdinaryFile(scope, path, asynchronous: true, out var busy,
                nullableDataFailure: false, retriesExhausted: false, deferDiagnosticSharing: true);
            if (busy == null) break;
            // Diagnostic-only pollers can try again without delaying their authoritative work.
            if (!waitForSharing) return (null, true);
            if (onSharingWait != null) await onSharingWait();
            await contention.WaitAsync(cancellationToken,onSharingWait);
        }
        await using var stream = opened;
        if (stream == null) return (null, false);
        if(stream.Length>65536)throw new InvalidDataException("Diagnostic status exceeds its bound.");
        var bytes=new byte[65537];var count=0;
        while(count<bytes.Length){var n=await stream.ReadAsync(bytes.AsMemory(count), cancellationToken);if(n==0)break;count+=n;}
        if(count>65536)throw new InvalidDataException("Diagnostic status exceeds its bound.");
        return (new System.Text.UTF8Encoding(false,true).GetString(bytes,0,count).TrimStart('\uFEFF'), false);
    }

    // The unadmitted response-validation fallback was a direct text read,
    // not a recovery/publication or cached owner read. Reuse the validated
    // ordinary constructor and exact sharing refusal without introducing a
    // canonical lease, implicit DATA reuse, or a second full payload buffer.
    internal string? ReadDirectCurrentValidationTextSync(string relativePath)
    {
        var expectedPath=ResolvePath(relativePath);
        // Never wait under ambiguous inherited physical or worker authority.
        // A bound independent caller may use only its exact original remote
        // Main, or its already authenticated, processing browser original.
        // The browser branch borrows no new physical/recovery scope.
        var browser=CurrentBrowserOriginalScope();
        var browserIndependent=browser is {Processing:true,Cleanup:false,Staged:not null} &&
            ReferenceEquals(browser._files,this);
        if(!CanWaitForIndependentReplacementPhysicalScope(null)||
            (browser!=null&&!browserIndependent)||CanonicalRootAuthorityIdentity.WorkerContext!=null)
            return File.Exists(expectedPath)?File.ReadAllText(expectedPath):null;
        var browserStaged=browser?.Staged;
        var browserPending=browser?.ExpectedPendingJson;
        MainAdmission? original=null;
        MainAdmission? admittedDirectRead=null;
        // Async disposal of an earlier physical lease can leave its closed
        // frame in this caller's AsyncLocal chain. It owns no access. Select
        // only the first remaining frame; never skip a live foreign or
        // unacquired frame to reach an earlier grant.
        static MainAdmission? CurrentLiveAdmission()
        {
            var current=MainAdmissions.Value;
            while(current is {Closed:true})current=current.Parent;
            return current;
        }
        var bound=SessionOperationContext.TryGetExpectedGeneration(BasePath,out var generation);
        if(browserIndependent)
        {
            admittedDirectRead=CurrentLiveAdmission();
            if(!bound||browser!.Binding.Generation!=generation||admittedDirectRead==null||
                !admittedDirectRead.Acquired||admittedDirectRead.RootIdentity!=CanonicalRootAuthorityIdentity||
                admittedDirectRead.ActiveGeneration!=browser.Condition.ActiveIdentity?.GenerationId)
                throw BrowserOriginalMainCondition.Invalid();
            // Reuse the exact original authenticated owner observation,
            // not a second raw Main record open or a new recovery lease.
            browser.ValidateIndependentDirectReadOwner(admittedDirectRead,RequireBrowserFrame);
        }
        else if(bound)
        {
            admittedDirectRead=CurrentLiveAdmission();
            if(admittedDirectRead==null||!admittedDirectRead.Acquired||
                admittedDirectRead.RootIdentity!=CanonicalRootAuthorityIdentity||
                !admittedDirectRead.WasRemote||admittedDirectRead.ActiveGeneration!=generation)
                return File.Exists(expectedPath)?File.ReadAllText(expectedPath):null;
            for(var candidate=admittedDirectRead;candidate!=null;candidate=candidate.Parent)
            {
                if(candidate.RootIdentity!=CanonicalRootAuthorityIdentity||candidate.Closed||!candidate.Acquired)continue;
                if(!candidate.WasRemote||candidate.ActiveGeneration!=generation)break;
                if(candidate.OwnsRemote){original=candidate;break;}
            }
            if(original==null||!admittedDirectRead.SharesAccess(original))
                return File.Exists(expectedPath)?File.ReadAllText(expectedPath):null;
        }
        void RequireBrowserFrame()
        {
            for(var p=MainAdmissions.Value;p!=null;p=p.Parent)
                if(p.Closed&&p.OwnsRemote&&p.RootIdentity==CanonicalRootAuthorityIdentity)
                    throw BrowserOriginalMainCondition.Invalid();
            var browserCurrent=CurrentLiveAdmission();
            if(!ReferenceEquals(CurrentBrowserOriginalScope(),browser)||
                browser is not {Processing:true,Cleanup:false,Staged:not null}||
                !ReferenceEquals(browser.Staged,browserStaged)||browser.ExpectedPendingJson!=browserPending||
                browserCurrent==null||!ReferenceEquals(browserCurrent,admittedDirectRead)||
                !browserCurrent.Acquired||browserCurrent.Closing||browserCurrent.BoundClosing||browserCurrent.MetadataOnly||
                browserCurrent.RootIdentity!=CanonicalRootAuthorityIdentity||
                browserCurrent.ActiveGeneration!=browser.Condition.ActiveIdentity?.GenerationId||
                !CanWaitForIndependentReplacementPhysicalScope(null)||CanonicalRootAuthorityIdentity.WorkerContext!=null||
                !SessionOperationContext.TryGetExpectedGeneration(BasePath,out var browserGeneration)||
                browserGeneration!=generation)
                throw BrowserOriginalMainCondition.Invalid();
        }
        void ValidateOriginalAfterSharing()
        {
            if(browserIndependent)
            {
                browser!.ValidateIndependentDirectReadOwner(admittedDirectRead!,RequireBrowserFrame);
                return;
            }
            if(original==null)return;
            var current=CurrentLiveAdmission();
            if(original.Closed||!original.Acquired||!original.OwnsRemote||
                current==null||!ReferenceEquals(current,admittedDirectRead)||!current.Acquired||
                current.RootIdentity!=CanonicalRootAuthorityIdentity||
                !current.SharesAccess(original)||current.ActiveGeneration!=generation||
                !CanWaitForIndependentReplacementPhysicalScope(null)||HasBrowserOriginalOperation||
                CanonicalRootAuthorityIdentity.WorkerContext!=null||
                !SessionOperationContext.TryGetExpectedGeneration(BasePath,out var currentGeneration)||
                currentGeneration!=generation)
                throw GmSessionRunPersistence.Invalid();
            current.Validate(null);
        }
        var scope=new TrustedLocalFileScope([GameSessionPath]);
        var waited=false;
        var contention=new OrdinaryContentionWait();
        // Independent bound remote/browser reads retain their original
        // physically occupied leaf through the existing witness; unbound
        // current-data observations retain their old route.
        var originalRead=original==null&&!browserIndependent?null:new OrdinaryContentionWait.OriginalRead();
        while(true)
        {
            if(waited)ValidateOriginalAfterSharing();
            // A holder may release after the current name changed. No cached
            // path or earlier extracted text can authorize the fresh read.
            EnsureCanonicalPathStillSafe(relativePath,expectedPath);
            // The existing test-only original open boundary; no effect or
            // owner admission is issued before this read.
            if(_hooks?.BeforeCanonicalReadOpenAsync!=null)
                InvokeBeforeCanonicalReadOpenAsync(relativePath).GetAwaiter().GetResult();
            using var stream=OpenValidatedOrdinaryFile(scope,expectedPath,asynchronous:false,
                out var sharing,nullableDataFailure:false,retriesExhausted:false,deferDiagnosticSharing:true,
                share:FileShare.Read,originalRead:originalRead);
            if(sharing!=null)
            {
                waited=true;
                contention.Wait();
                continue;
            }
            if(stream==null)
            {
                if(waited)
                {
                    ValidateOriginalAfterSharing();
                    if(originalRead!=null)
                        throw new InvalidDataException("The occupied original file identity changed while waiting.");
                }
                return null;
            }
            using var reader=new StreamReader(stream,Encoding.UTF8,detectEncodingFromByteOrderMarks:true,
                bufferSize:1024,leaveOpen:true);
            var result=reader.ReadToEnd();
            CompleteOrdinaryRead(scope,relativePath,expectedPath);
            originalRead?.VerifyOpened(scope,expectedPath,stream);
            if(waited)ValidateOriginalAfterSharing();
            return result;
        }
    }

    // The caller has independently enumerated this exact name and owns the
    // validation invocation. This remains a direct, non-cached text scan,
    // not a second canonical acquisition or an implicit source-DATA read.
    internal async Task<string> ReadEnumeratedOrdinaryTextAsync(string relativePath,
        Action validateOriginal, CancellationToken cancellationToken=default)
    {
        ArgumentNullException.ThrowIfNull(validateOriginal);
        var expectedPath=ResolvePath(relativePath);
        var scope=new TrustedLocalFileScope([GameSessionPath]);
        void Validate()
        {
            validateOriginal();
            EnsureCanonicalPathStillSafe(relativePath,expectedPath);
            scope.ValidateFile(expectedPath,allowMissing:false);
        }
        // Preserve enumeration semantics: missing after selection is an
        // observed error, not fabricated empty text or another chosen name.
        return await OrdinaryContentionWait.ReadTextAsync(expectedPath,Validate,cancellationToken);
    }

    // .NET's Linux FileStream reports an existing sharing lock as raw errno 11
    // (EWOULDBLOCK), rather than the Windows sharing/lock HRESULTs.
    private static bool IsTransientOrdinaryReadOpenException(Exception exception) =>
        IsTransientReadOpenException(exception) ||
        (OperatingSystem.IsLinux() && exception is IOException && exception.HResult == 11);

    // These entrypoints are deliberately explicit. Browser v6 rollback reads
    // tracked before-images before attaching its physical mutation recorder.
    /// <summary>
    /// Reads original protected bytes without publication recovery while retaining the caller's declared lease identity.
    /// </summary>
    /// <param name="lease">
    /// Active original lease validated before reading.
    /// </param>
    /// <param name="relativePath">
    /// Original session-relative spelling passed unchanged to the protected reader.
    /// </param>
    /// <returns>
    /// Original content or <see langword="null"/> for observed absence.
    /// </returns>
    internal Task<byte[]?> ReadOriginalFileBytesAsync(CanonicalWriteLease lease, string relativePath,
        CancellationToken cancellationToken=default)
    {
        EnsureValidCanonicalWriteLease(lease);
        return ReadFileBytesCoreAsync(relativePath,cancellationToken,lease);
    }

    internal bool OriginalFileExists(CanonicalWriteLease lease, string relativePath)
    {
        EnsureValidCanonicalWriteLease(lease);
        return FileExistsCore(relativePath);
    }

    private async Task<string?> ReadOrdinaryFileCoreAsync(string relativePath, CanonicalWriteLease? lease = null,
        FileReadObservation? observation = null) =>
        DecodeFileSnapshot(await ReadOrdinaryFileSnapshotCoreAsync(relativePath, CancellationToken.None, lease, observation));

    private async Task<byte[]?> ReadOrdinaryFileBytesCoreAsync(string relativePath,
        CancellationToken cancellationToken, CanonicalWriteLease? lease = null, FileReadObservation? observation = null) =>
        (await ReadOrdinaryFileSnapshotCoreAsync(relativePath, cancellationToken, lease, observation))?.Content;

    /// <summary>
    /// Classifies ordinary file presence through the existing path and local-scope checks.
    /// </summary>
    /// <param name="relativePath">
    /// Session-relative file path passed unchanged to the canonical resolver and safety check.
    /// </param>
    /// <returns>
    /// <see langword="true"/> for an existing regular file; otherwise, <see langword="false"/> for absence.
    /// Invalid file authority retains its existing exception.
    /// </returns>
    private bool OrdinaryFileExistsCore(string relativePath)
    {
        using var t351Total = MeasureOperation("OrdinaryExists.Total");
        using var t351Resolve = MeasureOperation("OrdinaryExists.ResolvePath");
        var expectedPath = ResolvePath(relativePath);
        t351Resolve?.Dispose();
        using var t351Safety = MeasureOperation("OrdinaryExists.CanonicalSafety");
        EnsureCanonicalPathStillSafe(relativePath, expectedPath);
        t351Safety?.Dispose();
        using var t351Scope = MeasureOperation("OrdinaryExists.PrepareScope");
        TrustedLocalFileScope scope;
        using (EnterOperationTimingContext())
            scope = new TrustedLocalFileScope([GameSessionPath]);
        t351Scope?.Dispose();
        using var t351Presence = MeasureOperation("OrdinaryExists.ValidateFileAndPresence");
        // ValidateFile is the non-following type/permission check. File.Exists
        // supplies presence only after invalid/unreadable entries have failed.
        using (EnterOperationTimingContext())
            return File.Exists(scope.ValidateFile(expectedPath));
    }

    /// <summary>
    /// Reads one ordinary snapshot through the existing fresh admission, opened-handle and completion checks.
    /// </summary>
    /// <param name="relativePath">
    /// The session-relative file name passed unchanged to the canonical resolver.
    /// </param>
    /// <param name="cancellationToken">
    /// Cancellation observed by the existing admission, open, copy and retry path.
    /// </param>
    /// <param name="lease">
    /// Optional original active lease revalidated at the existing boundaries; <see langword="null"/> selects the lease-free path.
    /// </param>
    /// <param name="batch">
    /// Explicit bounded source directory DATA, or <see langword="null"/> for original fresh boundary classifiers.
    /// </param>
    /// <returns>
    /// The opened file's content and timestamp, or <see langword="null"/> for observed absence; original validation and data errors propagate.
    /// </returns>
    /// <param name="observation">Sealed explicit source or writer sink; null preserves existing behavior.</param>
    private Task<CanonicalFileReadSnapshot?> ReadOrdinaryFileSnapshotUncachedAsync(
        string relativePath, CancellationToken cancellationToken, CanonicalWriteLease? lease = null,
        SourceValidationBatch? batch = null, FileReadObservation? observation = null)
    {
        observation = AttachCanonicalReadActivity(relativePath, "physical-async", observation, out var ownsActivity);
        if (observation?.HasActivity != true) return ReadOrdinaryFileSnapshotUncachedAsyncT607Original(relativePath, cancellationToken, lease, batch, observation);
        return ObserveAsync(this, relativePath, cancellationToken, lease, batch, observation, ownsActivity);

        static async Task<CanonicalFileReadSnapshot?> ObserveAsync(FileSystemManager files, string relativePath, CancellationToken cancellationToken, CanonicalWriteLease? lease, SourceValidationBatch? batch, FileReadObservation observation, bool ownsActivity)
        {
            try
            {
                var result = await files.ReadOrdinaryFileSnapshotUncachedAsyncT607Original(relativePath, cancellationToken, lease, batch, observation);
                observation.Activity(CanonicalReadEventKind.ReaderReturned);
                return result;
            }
            catch (Exception error) { observation.ActivityFault(error); throw; }
            finally { if (ownsActivity) observation.CompleteActivity(); }
        }
    }

    private Task<CanonicalFileReadSnapshot?> ReadOrdinaryFileSnapshotUncachedAsyncT607Original(
        string relativePath, CancellationToken cancellationToken, CanonicalWriteLease? lease = null,
        SourceValidationBatch? batch = null, FileReadObservation? observation = null) =>
        ReadOrdinaryFileProjectionUncachedAsync(
            relativePath, cancellationToken, lease, batch, observation,
            static async (owner, stream, scope, path, expectedPath, token, readBatch) =>
            {
                var snapshot = await owner.ReadOpenedOrdinarySnapshotAsync(
                    stream, scope, path, expectedPath, token, readBatch);
                return (snapshot, snapshot.Content.Length);
            },
            static snapshot => snapshot.Content);

    /// <summary>
    /// Reads a freshly admitted ordinary handle once and returns a typed projection
    /// only after that projection's completion checks and this reader's lease check.
    /// Byte observation is available only for a projection that returns actual bytes.
    /// </summary>
    private async Task<T?> ReadOrdinaryFileProjectionUncachedAsync<T>(
        string relativePath, CancellationToken cancellationToken, CanonicalWriteLease? lease,
        SourceValidationBatch? batch, FileReadObservation? observation,
        Func<FileSystemManager, FileStream, TrustedLocalFileScope, string, string, CancellationToken,
            SourceValidationBatch?, Task<(T Value, long Bytes)>> project,
        Func<T, byte[]>? observeBytes = null)
        where T : class
    {
#if DEBUG
        var diagnosticOutcome = "fault";
        long diagnosticBytes = 0;
        try
        {
#endif
        using var t326Async0 = this.MeasureOperation("OrdinaryRead.Async.Total");
        cancellationToken.ThrowIfCancellationRequested();
        using var pathPhase = batch == null ? BeginOrdinaryReadPathPhase() : null;
        IReadPathObservations? observations = batch ?? (IReadPathObservations?)pathPhase;
        using var t326Async1 = this.MeasureOperation("OrdinaryRead.Async.PrepareScope");
        using var resolveTiming = MeasureOperation("OrdinaryRead.Async.ResolvePath");
        var expectedPath = ResolvePathForOrdinaryPreparation(relativePath, observations);
        resolveTiming?.Dispose();
        using var scopeTiming = MeasureOperation("OrdinaryRead.Async.CreateScope");
        TrustedLocalFileScope scope;
        using (EnterOperationTimingContext())
            scope = TrustedLocalFileScope.CreateForOrdinaryRead(GameSessionPath, observations);
        scopeTiming?.Dispose();
        t326Async1?.Dispose();
        FileStream? stream;
        var contention=new OrdinaryContentionWait();
        var waitedForOriginalSharing=false;
        var originalRead = lease == null ? null : new OrdinaryContentionWait.OriginalRead();
        while (true)
        {
            if(waitedForOriginalSharing)lease?.ValidateOriginalCommandWait?.Invoke();
#if DEBUG
            BrowserDiagnosticContent(relativePath, "ordinary-async", "physical-attempt", "started");
#endif
            cancellationToken.ThrowIfCancellationRequested();
            if (lease != null)
            {
                using var leaseTiming = MeasureOperation("OrdinaryRead.Async.LeaseAdmission");
                EnsureValidCanonicalWriteLease(lease, observations);
            }
            stream = null;
            try
            {
                using var t326AsyncAdmission = MeasureOperation("OrdinaryRead.Async.Admission");
                using (MeasureOperation("OrdinaryRead.Async.Admission.CanonicalSafety"))
                    EnsureCanonicalPathStillSafe(relativePath, expectedPath, observations);
                string admittedPath;
                using (MeasureOperation("OrdinaryRead.Async.Admission.ValidateFile"))
                using (EnterOperationTimingContext())
                    admittedPath = waitedForOriginalSharing && originalRead != null
                        ? originalRead.Observe(scope, expectedPath, out _)
                        : observations?.Active is { } data
                        ? scope.ValidateFile(expectedPath, allowMissing: true, data.ObserveTrusted) : scope.ValidateFile(expectedPath);
                bool exists;
                using (MeasureOperation("OrdinaryRead.Async.Admission.FileExists"))
                    exists = File.Exists(admittedPath);
                if (!exists)
                {
                    if (waitedForOriginalSharing && originalRead != null)
                        throw new InvalidDataException("The occupied original ordinary snapshot disappeared.");
#if DEBUG
                    diagnosticOutcome = "missing";
#endif
                    observation?.Snapshot(null);
                    return null;
                }
                t326AsyncAdmission?.Dispose();
                pathPhase?.Dispose();
                using var t326AsyncHook = MeasureOperation("OrdinaryRead.Async.BeforeOpenHookAsync");
                await InvokeBeforeCanonicalReadOpenAsync(relativePath);
                t326AsyncHook?.Dispose();
                using var t326AsyncOpen = MeasureOperation("OrdinaryRead.Async.ValidateAndOpen");
                cancellationToken.ThrowIfCancellationRequested();
                if (lease != null) EnsureValidCanonicalWriteLease(lease, batch);
                using (MeasureOperation("OrdinaryRead.Async.Open.CanonicalSafety"))
                    EnsureCanonicalPathStillSafe(relativePath, expectedPath, batch);
                stream = OpenValidatedOrdinaryFile(scope, expectedPath, asynchronous: true,
                    out var originalSharing, nullableDataFailure: false, retriesExhausted: false,
                    batch: batch, deferDiagnosticSharing: true, originalRead: originalRead);
                if (originalSharing != null)
                {
                    // Only the actual opened-name constructor may wait beyond the
                    // original short budget. Retire prepared directory DATA; the
                    // next attempt revalidates the same path and active lease.
                    observation?.Fault(originalSharing.SourceException);
                    pathPhase?.Dispose();
                    batch?.Dispose();
                    waitedForOriginalSharing=true;
                    if(lease?.OriginalCommandSharingWait is { } notify)await notify();
                    await contention.WaitAsync(cancellationToken,lease?.OriginalCommandSharingWait);
                    continue;
                }
                if(waitedForOriginalSharing)lease?.ValidateOriginalCommandWait?.Invoke();
                if (stream == null)
                {
                    if (waitedForOriginalSharing && originalRead != null)
                        throw new InvalidDataException("The occupied original ordinary snapshot disappeared before admission.");
#if DEBUG
                    diagnosticOutcome = "missing";
#endif
                    observation?.Snapshot(null);
                    return null;
                }
                t326AsyncOpen?.Dispose();
                using var t326AsyncAfterHook = MeasureOperation("OrdinaryRead.Async.AfterOpenHookAsync");
                if (_hooks?.AfterCanonicalReadInitialValidationAsync != null)
                    await _hooks.AfterCanonicalReadInitialValidationAsync(relativePath);
                originalRead?.VerifyOpened(scope, expectedPath, stream);
                ObserveCanonicalRead(relativePath, observation);
                t326AsyncAfterHook?.Dispose();
                break;
            }
            catch (Exception failure)
            {
                // An actual sharing constructor returned originalSharing above.
                // An exception from a hook, validation, or an already-opened
                // source is not permission to re-enter this ordinary read.
                if (IsTransientOrdinaryReadOpenException(failure)) observation?.Fault(failure);
                pathPhase?.Dispose();
                batch?.Dispose();
                if (stream != null) await stream.DisposeAsync();
                throw;
            }
        }

        IDisposable? disposalTiming = null;
        try
        {
            await using (stream)
            {
                try
                {
                    using var t326AsyncRead = MeasureOperation("OrdinaryRead.Async.ReadOpenedSnapshotAsync");
                    var projection = await project(this, stream, scope, relativePath, expectedPath, cancellationToken, batch);
                    originalRead?.VerifyOpened(scope, expectedPath, stream);
                    if (observeBytes != null) observation?.Snapshot(observeBytes(projection.Value));
                    if (lease != null) EnsureValidCanonicalWriteLease(lease, batch);
                    t326AsyncRead?.Dispose();
#if DEBUG
                    diagnosticOutcome = "present"; diagnosticBytes = projection.Bytes;
#endif
                    return projection.Value;
                }
                finally
                {
                    disposalTiming = MeasureOperation("OrdinaryRead.Async.DisposeStream");
                }
            }
        }
        finally
        {
            disposalTiming?.Dispose();
        }

#if DEBUG
        }
        catch { diagnosticOutcome = "fault"; throw; }
        finally { BrowserDiagnosticContent(relativePath, "ordinary-async", "physical-result", diagnosticOutcome, diagnosticBytes); }
#endif
    }

    /// <summary>
    /// Returns the fresh exact-byte SHA-256 of an ordinary file, or null
    /// for absence. The caller supplies an already selected canonical path.
    /// Existing scoped DATA and protected leases use their original byte reader.
    /// A suppressed read with an explicit lease is already an independent fresh
    /// observation, so it does not enter or settle the surrounding DATA scope.
    /// With no declared lease, retain public recovery and the same follow-up rule.
    /// </summary>
    internal async Task<string?> ReadExactOrdinarySha256Async(CanonicalWriteLease? lease, string relativePath, Func<int,Task>? digestProgress = null)
    {
        if (lease != null) EnsureValidCanonicalWriteLease(lease);
        if (((lease == null || ValidationReuseSuppression.Value == 0) &&
             (_validationReadSet.Value != null || _sourceDataOperation.Value != null)) ||
            (lease != null && (lease.BrowserLocalAccess != null || !UsesTrustedLocalWriter(lease, relativePath))))
        {
            var bytes = lease == null
                ? await ReadFileBytesAsync(relativePath)
                : await ReadFileBytesAsync(lease, relativePath);
            return bytes == null ? null : Convert.ToHexString(SHA256.HashData(bytes));
        }

        var token = CancellationToken.None;
        if (lease != null)
            return await ReadFreshOrdinarySha256Async(lease, relativePath, token, digestProgress);

        return await ReadPublicOrdinaryProjectionAsync(relativePath, token,
            () => ReadFreshOrdinarySha256Async(null, relativePath, token, digestProgress));
    }

    /// <summary>
    /// Hashes the original BOM-aware decoded text as UTF-8, or returns null for
    /// an absent file. Preserve the existing reader for scoped or protected data.
    /// </summary>
    internal async Task<string?> ReadDecodedTextSha256Async(CanonicalWriteLease lease, string relativePath)
    {
        if (CanProjectOrdinaryTrackedComparison && lease.BrowserLocalAccess is null)
        {
            EnsureValidCanonicalWriteLease(lease);
            if (UsesTrustedLocalWriter(lease, relativePath))
                return await ReadOrdinaryDecodedTextSha256Async(lease, relativePath);
        }

        var content = await ReadFileAsync(lease, relativePath);
        return content is null ? null : PendingTurnSnapshotAuthority.ComputeSha256(content);
    }

    private sealed record BrowserHistoryInspection(bool Matches);

    /// <summary>Checks one accepted-history witness through its original leased reader family.</summary>
    internal async Task<bool?> InspectAcceptedBrowserHistoryAsync(CanonicalWriteLease lease, string relativePath,
        Func<Stream, long, bool> verify)
    {
        EnsureValidCanonicalWriteLease(lease);
        // Immediate native/browser finalization still owns its original scope.
        // Only its already published accepted cleanup may project the existing
        // ordinary reader; preparing, processing and other scoped DATA cannot.
        var original = CurrentBrowserOriginalScope();
        var acceptedCleanup = original is { Cleanup: true, ExpectedState.Phase: "accepted" };
        if (acceptedCleanup) original!.ValidateOwner(lease.MainAdmission);
        var canProject = CanProjectOrdinaryTrackedComparison ||
            acceptedCleanup && _validationReadSet.Value is null && _sourceDataOperation.Value is null &&
            _gameStateDataReadLease.Value is null;
        if (!canProject || lease.BrowserLocalAccess is not null || !UsesTrustedLocalWriter(lease, relativePath))
        {
            var bytes = await ReadFileBytesAsync(lease, relativePath);
            if (bytes is null) return null;
            using var input = new MemoryStream(bytes, writable: false);
            return verify(input, bytes.LongLength);
        }

        var projection = await ReadOrdinaryFileProjectionUncachedAsync(relativePath, CancellationToken.None, lease,
            batch: null, observation: null, (owner, stream, scope, path, expectedPath, _, batch) =>
            {
                var length = stream.Length;
                var matches = verify(stream, length);
                if (stream.Length != length)
                    throw new InvalidDataException("Accepted browser history changed length during verification.");
                owner.CompleteOrdinaryRead(scope, path, expectedPath, batch);
                return Task.FromResult((new BrowserHistoryInspection(matches), stream.Position));
            });
        if (acceptedCleanup) original!.ValidateOwner(lease.MainAdmission);
        return projection?.Matches;
    }

    private const int ClientOwnedHistoryReadBufferSize = 64 * 1024;

    private Task<string?> ReadOrdinaryDecodedTextSha256Async(CanonicalWriteLease? lease, string relativePath,
        int bufferSize = 1024) =>
        ReadOrdinaryFileProjectionUncachedAsync(
            relativePath, CancellationToken.None, lease, batch: null, observation: null,
            async (owner, stream, scope, path, expectedPath, token, batch) =>
            {
                var length = stream.Length;
                var digest = await HashDecodedTextAsync(stream, token, bufferSize);
                if (stream.Position != length || stream.Length != length)
                    throw new InvalidDataException("Ordinary file extent changed during text hashing.");
                owner.CompleteOrdinaryRead(scope, path, expectedPath, batch);
                return (digest, length);
            });

    private static async Task<string> HashDecodedTextAsync(Stream stream, CancellationToken token, int bufferSize = 1024)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8,
            detectEncodingFromByteOrderMarks: true, bufferSize: bufferSize, leaveOpen: true);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var encoder = Encoding.UTF8.GetEncoder();
        var chars = new char[8192];
        var bytes = new byte[Encoding.UTF8.GetMaxByteCount(chars.Length)];
        int count;
        while ((count = await reader.ReadAsync(chars.AsMemory(), token)) != 0)
            hash.AppendData(bytes, 0, encoder.GetBytes(chars.AsSpan(0, count), bytes, flush: false));

        // A surrogate pair may straddle char buffers; flush only at EOF.
        hash.AppendData(bytes, 0, encoder.GetBytes(ReadOnlySpan<char>.Empty, bytes, flush: true));
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    // The validation verdict uses decoded text; the original phase's fresh
    // source fence still witnesses the full byte image and timestamp.
    internal sealed record OrdinaryHistoryFingerprint(string RawHash, DateTime LastWriteTimeUtc, long Length, string? DecodedHash);

    private Task<OrdinaryHistoryFingerprint?> ReadOrdinaryHistoryFingerprintAsync(string relativePath,
        CancellationToken token, SourceValidationBatch? batch, bool decode) =>
        ReadOrdinaryFileProjectionUncachedAsync(
            relativePath, token, lease: null, batch, observation: null,
            async (owner, stream, scope, path, expectedPath, cancellationToken, readBatch) =>
            {
                var timestamp = File.GetLastWriteTimeUtc(stream.SafeFileHandle);
                var length = stream.Length;
                string raw;
                string? decoded = null;
                if (decode)
                {
                    // Hash the exact opened bytes before BOM detection/decoding, without a second open.
                    using var hash = SHA256.Create();
                    using var hashingStream = new CryptoStream(stream, hash, CryptoStreamMode.Read, leaveOpen: true);
                    // The signed history may be large; amortize asynchronous stream work.
                    decoded = await HashDecodedTextAsync(hashingStream, cancellationToken, ClientOwnedHistoryReadBufferSize);
                    raw = Convert.ToHexString(hash.Hash!);
                }
                else
                    raw = Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken));

                if (stream.Position != length || stream.Length != length)
                    throw new InvalidDataException("Ordinary file extent changed during history hashing.");
                owner.CompleteOrdinaryRead(scope, path, expectedPath, readBatch);
                return (new OrdinaryHistoryFingerprint(raw, timestamp, length, decoded), length);
            });

    /// <summary>
    /// Reads a signed history digest through the active ordinary control phase
    /// or through an original fresh public read with no byte-data dependency.
    /// Unsupported scopes and explicit observation retain the text reader.
    /// </summary>
    internal async Task<string?> ReadClientOwnedHistoryDigestAsync(string relativePath)
    {
        if (ValidationReuseSuppression.Value == 0 && _validationReadSet.Value == null &&
            !HasBrowserOriginalOperation && _gameStateDataReadLease.Value != null &&
            _sourceDataOperation.Value is { IsSuspended: false } operation)
        {
            return (await ReadPublicOrdinaryProjectionAsync(relativePath, CancellationToken.None,
                () => operation.ReadHistoryFingerprintAsync(relativePath, CancellationToken.None)))?.DecodedHash;
        }

        // Original console validation also runs outside the optional DATA scope,
        // both unleased and inside its existing post-materialization proof. Keep
        // the original public recovery/follow-up in either case; do not acquire
        // another lease or substitute a digest for a retained full-byte witness.
        if (ValidationReuseSuppression.Value == 0 && CanProjectOrdinaryTrackedComparison &&
            !HasCanonicalReadObservation)
        {
            return await ReadPublicOrdinaryProjectionAsync(relativePath, CancellationToken.None,
                () => ReadOrdinaryDecodedTextSha256Async(null, relativePath, ClientOwnedHistoryReadBufferSize));
        }

        var text = await ReadFileAsync(relativePath);
        return text is null ? null : PendingTurnSnapshotAuthority.ComputeSha256(text);
    }

    private async Task<T?> ReadPublicOrdinaryProjectionAsync<T>(
        string relativePath, CancellationToken token, Func<Task<T?>> read) where T : class
    {
        await RecoverPendingFilePublicationsBeforeCanonicalReadAsync(token);
        var result = await read();
        await InvokeAfterCanonicalReadAttemptAsync(relativePath);
        if (!HasAmbientCanonicalLease() && (result == null || HasPendingFilePublications()))
        {
            await using var recovery = await AcquirePublicationReadQuiescenceLeaseAsync(token);
            result = await read();
        }
        return result;
    }

    // A projection must not replace an existing scoped DATA snapshot or browser read.
    internal bool CanProjectOrdinaryTrackedComparison =>
        !HasBrowserOriginalOperation && _validationReadSet.Value == null &&
        _sourceDataOperation.Value == null && _gameStateDataReadLease.Value == null;

    internal sealed record OrdinarySnapshotTextWitness(string Hash, bool NonblankPrefix);

    internal Task<OrdinarySnapshotTextWitness?> ReadOrdinarySnapshotTextWitnessAsync(string relativePath)
    {
        if (!CanProjectOrdinaryTrackedComparison)
            throw new InvalidOperationException("Tracked ordinary projection cannot substitute a scoped read.");

        var token = CancellationToken.None;
        return ReadPublicOrdinaryProjectionAsync(relativePath, token, () =>
            ReadOrdinaryFileProjectionUncachedAsync(
                relativePath, token, lease: null, batch: null, observation: null,
                async (owner, stream, scope, path, expectedPath, cancellationToken, batch) =>
                {
                    const int PrefixBytes = 4096;
                    const int WitnessCharacters = 256;
                    var length = stream.Length;
                    var prefix = new byte[(int)Math.Min(length, PrefixBytes)];
                    await stream.ReadExactlyAsync(prefix, cancellationToken);
                    using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    hash.AppendData(prefix);

                    // Only a positive witness is used. A full prefix has enough lookahead
                    // for every supported BOM and 256 decoded chars, even at four bytes per
                    // character. The witness bytes are included in this exact same digest.
                    using var reader = new StreamReader(new MemoryStream(prefix, writable: false),
                        System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                    var nonblank = false;
                    for (var i = 0; i < WitnessCharacters; i++)
                    {
                        var ch = reader.Read();
                        if (ch < 0) break;
                        if (char.IsWhiteSpace((char)ch)) continue;
                        nonblank = true;
                        break;
                    }

                    var buffer = ArrayPool<byte>.Shared.Rent(128 * 1024);
                    try
                    {
                        while (true)
                        {
                            var count = await stream.ReadAsync(buffer.AsMemory(0, 128 * 1024), cancellationToken);
                            if (count == 0) break;
                            hash.AppendData(buffer, 0, count);
                        }
                    }
                    finally { ArrayPool<byte>.Shared.Return(buffer); }
                    if (stream.Position != length || stream.Length != length)
                        throw new InvalidDataException("Ordinary file extent changed during hashing.");
                    owner.CompleteOrdinaryRead(scope, path, expectedPath, batch);
                    return (new OrdinarySnapshotTextWitness(Convert.ToHexString(hash.GetHashAndReset()), nonblank), length);
                }));
    }

    /// <summary>
    /// Hashes an opened ordinary image without retaining its content; checks the
    /// complete extent and performs the regular canonical completion fence.
    /// </summary>
    private Task<string?> ReadFreshOrdinarySha256Async(CanonicalWriteLease? lease, string relativePath, CancellationToken token, Func<int,Task>? digestProgress) =>
        ReadOrdinaryFileProjectionUncachedAsync(
            relativePath, token, lease, batch: null, observation: null,
            async (owner, stream, scope, path, expectedPath, cancellationToken, batch) =>
            {
                var length = stream.Length;
                var digest = digestProgress == null
                    ? await SHA256.HashDataAsync(stream, cancellationToken)
                    : await HashOrdinaryWithProgressAsync(stream, digestProgress, cancellationToken);
                if (stream.Position != length || stream.Length != length)
                    throw new InvalidDataException("Ordinary file extent changed during hashing.");
                owner.CompleteOrdinaryRead(scope, path, expectedPath, batch);
                return (Convert.ToHexString(digest), length);
            });

    // Report bytes once, only after feeding them into the original digest.
    // An observer exception aborts this read under the original extent/lease owner.
    internal static async Task<byte[]> HashOrdinaryWithProgressAsync(Stream stream, Func<int,Task> progress, CancellationToken token)
    {
        const int BlockBytes = 256 * 1024;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = ArrayPool<byte>.Shared.Rent(BlockBytes);
        try
        {
            while (true)
            {
                var count = await stream.ReadAsync(buffer.AsMemory(0,BlockBytes), token);
                if (count == 0) return hash.GetHashAndReset();
                hash.AppendData(buffer,0,count);
                await progress(count);
            }
        }
        finally { ArrayPool<byte>.Shared.Return(buffer,clearArray:true); }
    }

    /// <summary>
    /// Dispatches an ordinary synchronous snapshot through an eligible reserved read set or its original fresh reader.
    /// </summary>
    /// <param name="relativePath">
    /// Original session-relative spelling, unchanged for identity and physical resolution.
    /// </param>
    /// <param name="lease">
    /// Declared ordinary lease, or <see langword="null"/> for the original lease-free path.
    /// </param>
    /// <returns>
    /// Detached source content and timestamp, or <see langword="null"/> for observed absence.
    /// </returns>
    /// <param name="observation">Sealed explicit source or writer sink; null preserves existing behavior.</param>
    private CanonicalFileReadSnapshot? ReadOrdinaryFileSnapshotCore(
        string relativePath, CanonicalWriteLease? lease = null, FileReadObservation? observation = null)
    {
        try
        {
            var reused = ValidationReuseSuppression.Value == 0 && (_validationReadSet.Value is not null || _sourceDataOperation.Value is not null);
            var result =
        _validationReadSet.Value is { } phase && ValidationReuseSuppression.Value == 0
            ? phase.Read(relativePath, ValidationSnapshotFamily.OrdinarySync, lease)
            : _sourceDataOperation.Value is { } operation && ValidationReuseSuppression.Value == 0
                ? operation.Read(relativePath, ValidationSnapshotFamily.OrdinarySync, lease)
                : ReadOrdinaryFileSnapshotCore(relativePath, lease, out _, nullableDataFailure: false, observation: observation);
            if (reused) observation?.Snapshot(result?.Content, physical: false);
            return result;
        }
        catch (Exception error) { observation?.Fault(error); throw; }
    }

    /// <summary>
    /// Dispatches an ordinary asynchronous snapshot through an eligible reserved read set or its original fresh reader.
    /// </summary>
    /// <param name="relativePath">
    /// Original session-relative spelling used by the existing reader.
    /// </param>
    /// <param name="cancellationToken">
    /// Cancellation observed by fresh reads and before reused results.
    /// </param>
    /// <param name="lease">
    /// Original declared lease, or <see langword="null"/> for lease-free semantics.
    /// </param>
    /// <returns>
    /// Detached content/timestamp or absence, preserving original source errors.
    /// </returns>
    /// <param name="observation">Sealed explicit source or writer sink; null preserves existing behavior.</param>
    private Task<CanonicalFileReadSnapshot?> ReadOrdinaryFileSnapshotCoreAsync(
        string relativePath, CancellationToken cancellationToken, CanonicalWriteLease? lease = null,
        FileReadObservation? observation = null)
    {
        if (observation is null)
            return _validationReadSet.Value is { } phase && ValidationReuseSuppression.Value == 0
                ? phase.ReadAsync(relativePath, ValidationSnapshotFamily.OrdinaryAsync, lease, cancellationToken)
                : _sourceDataOperation.Value is { } operation && ValidationReuseSuppression.Value == 0
                    ? operation.ReadAsync(relativePath, ValidationSnapshotFamily.OrdinaryAsync, lease, cancellationToken)
                    : ReadOrdinaryFileSnapshotUncachedAsync(relativePath, cancellationToken, lease);
        return ReadObservedAsync(this, relativePath, cancellationToken, lease, observation);

        static async Task<CanonicalFileReadSnapshot?> ReadObservedAsync(FileSystemManager files, string relativePath, CancellationToken cancellationToken, CanonicalWriteLease? lease, FileReadObservation observation)
        {
            try
            {
                var reused = ValidationReuseSuppression.Value == 0 && (files._validationReadSet.Value is not null || files._sourceDataOperation.Value is not null);
                var result = await (
            files._validationReadSet.Value is { } phase && ValidationReuseSuppression.Value == 0
                ? phase.ReadAsync(relativePath, ValidationSnapshotFamily.OrdinaryAsync, lease, cancellationToken)
                : files._sourceDataOperation.Value is { } operation && ValidationReuseSuppression.Value == 0
                    ? operation.ReadAsync(relativePath, ValidationSnapshotFamily.OrdinaryAsync, lease, cancellationToken)
                    : files.ReadOrdinaryFileSnapshotUncachedAsync(relativePath, cancellationToken, lease, observation: observation));
                if (reused) observation?.Snapshot(result?.Content, physical: false);
                return result;
            }
            catch (Exception error) { observation?.Fault(error); throw; }
        }
    }

    /// <summary>
    /// Reads the original synchronous ordinary snapshot while keeping optional data failures distinct from path authority.
    /// </summary>
    /// <param name="relativePath">
    /// The session-relative file name passed unchanged to the existing resolver and hooks.
    /// </param>
    /// <param name="lease">
    /// Optional original active lease; <see langword="null"/> retains the lease-free ordinary path.
    /// </param>
    /// <param name="dataFailure">
    /// The original captured optional data error, or <see langword="null"/> when no qualifying data error occurred.
    /// </param>
    /// <param name="nullableDataFailure">
    /// Whether the existing World nullable adapter captures qualifying data failures; path and authority checks remain outside those catches.
    /// </param>
    /// <param name="batch">
    /// Explicit bounded source directory DATA, or <see langword="null"/> for original fresh boundary classifiers.
    /// </param>
    /// <returns>
    /// The opened snapshot, or <see langword="null"/> for absence or a captured optional data failure.
    /// </returns>
    /// <param name="observation">Sealed explicit source or writer sink; null preserves existing behavior.</param>
    private CanonicalFileReadSnapshot? ReadOrdinaryFileSnapshotCore(string relativePath,
        CanonicalWriteLease? lease, out ExceptionDispatchInfo? dataFailure, bool nullableDataFailure,
        SourceValidationBatch? batch = null, FileReadObservation? observation = null)
    {
        observation = AttachCanonicalReadActivity(relativePath, "physical-sync", observation, out var ownsActivity);
        if (observation?.HasActivity != true) return ReadOrdinaryFileSnapshotCoreT607Original(relativePath, lease, out dataFailure, nullableDataFailure, batch, observation);
        try
        {
            var result = ReadOrdinaryFileSnapshotCoreT607Original(relativePath, lease, out dataFailure, nullableDataFailure, batch, observation);
            if (dataFailure is not null) observation.ActivityFault(dataFailure.SourceException);
            else observation.Activity(CanonicalReadEventKind.ReaderReturned);
            return result;
        }
        catch (Exception error) { observation.ActivityFault(error); throw; }
        finally { if (ownsActivity) observation.CompleteActivity(); }
    }

    private CanonicalFileReadSnapshot? ReadOrdinaryFileSnapshotCoreT607Original(string relativePath,
        CanonicalWriteLease? lease, out ExceptionDispatchInfo? dataFailure, bool nullableDataFailure,
        SourceValidationBatch? batch = null, FileReadObservation? observation = null)
    {
#if DEBUG
        var diagnosticOutcome = "fault";
        long diagnosticBytes = 0;
        try
        {
#endif
        using var t326Sync0 = this.MeasureOperation("OrdinaryRead.Sync.Total");
        using var pathPhase = batch == null ? BeginOrdinaryReadPathPhase() : null;
        IReadPathObservations? observations = batch ?? (IReadPathObservations?)pathPhase;
        dataFailure = null;
        using var t326Sync1 = this.MeasureOperation("OrdinaryRead.Sync.PrepareScope");
        using var resolveTiming = MeasureOperation("OrdinaryRead.Sync.ResolvePath");
        var expectedPath = ResolvePathForOrdinaryPreparation(relativePath, observations);
        resolveTiming?.Dispose();
        using var scopeTiming = MeasureOperation("OrdinaryRead.Sync.CreateScope");
        TrustedLocalFileScope scope;
        using (EnterOperationTimingContext())
            scope = TrustedLocalFileScope.CreateForOrdinaryRead(GameSessionPath, observations);
        scopeTiming?.Dispose();
        t326Sync1?.Dispose();
        var contention=new OrdinaryContentionWait();
        var originalRead = lease == null ? null : new OrdinaryContentionWait.OriginalRead();
        var waitedForOriginalSharing = false;
        while (true)
        {
#if DEBUG
            BrowserDiagnosticContent(relativePath, "ordinary-sync", "physical-attempt", "started");
#endif
            try
            {
                using var t326SyncAdmission = MeasureOperation("OrdinaryRead.Sync.Admission");
                if (lease != null)
                {
                    using var leaseTiming = MeasureOperation("OrdinaryRead.Sync.Admission.Lease");
                    EnsureValidCanonicalWriteLease(lease, observations);
                }
                using (MeasureOperation("OrdinaryRead.Sync.Admission.CanonicalSafety"))
                    EnsureCanonicalPathStillSafe(relativePath, expectedPath, observations);
                string admittedPath;
                using (MeasureOperation("OrdinaryRead.Sync.Admission.ValidateFile"))
                using (EnterOperationTimingContext())
                    admittedPath = waitedForOriginalSharing && originalRead != null
                        ? originalRead.Observe(scope, expectedPath, out _)
                        : observations?.Active is { } data
                        ? scope.ValidateFile(expectedPath, allowMissing: true, data.ObserveTrusted) : scope.ValidateFile(expectedPath);
                bool exists;
                using (MeasureOperation("OrdinaryRead.Sync.Admission.FileExists"))
                    exists = File.Exists(admittedPath);
                if (!exists)
                {
                    if (waitedForOriginalSharing && originalRead != null)
                        throw new InvalidDataException("The occupied original ordinary snapshot disappeared.");
#if DEBUG
                    diagnosticOutcome = "missing";
#endif
                    observation?.Snapshot(null);
                    return null;
                }
                t326SyncAdmission?.Dispose();
                pathPhase?.Dispose();
                using var t326SyncOpen = MeasureOperation("OrdinaryRead.Sync.ValidateAndOpen");
                using var stream = OpenValidatedOrdinaryFile(scope, expectedPath, asynchronous: false,
                    out dataFailure, nullableDataFailure, retriesExhausted: true, batch,
                    deferDiagnosticSharing: true, originalRead: originalRead);
                if (stream == null && dataFailure?.SourceException is IOException constructorSharing &&
                    IsSupportedConstructorSharingFailure(constructorSharing))
                {
                    // Ordinary contention is not an absent file or a nullable
                    // data failure. No read/copy/completion effect occurred.
                    observation?.Fault(constructorSharing);
                    dataFailure = null;
                    pathPhase?.Dispose();
                    batch?.Dispose();
                    waitedForOriginalSharing = true;
                    contention.Wait();
                    continue;
                }
                if (stream == null)
                {
                    if (waitedForOriginalSharing && originalRead != null && dataFailure == null)
                        throw new InvalidDataException("The occupied original ordinary snapshot disappeared before admission.");
                    // Open failures still prove neither data nor absence. Recheck
                    // authority and namespace outside the FileStream-only catch.
                    if (dataFailure != null)
                    {
                        if (lease != null) EnsureValidCanonicalWriteLease(lease, batch);
                        CompleteOrdinaryRead(scope, relativePath, expectedPath, batch);
                    }
#if DEBUG
                    diagnosticOutcome = dataFailure == null ? "missing" : "data-fault";
#endif
                    if (dataFailure is not null) observation?.Fault(dataFailure.SourceException);
                    else observation?.Snapshot(null);
                    return null;
                }
                t326SyncOpen?.Dispose();
                if (!nullableDataFailure)
                {
                    using var t326SyncCopy = MeasureOperation("OrdinaryRead.Sync.HookAndCopy");
                    // Preserve the default reader's original data/check/materialization order.
                    _hooks?.AfterCanonicalReadInitialValidationAsync?.Invoke(relativePath).GetAwaiter().GetResult();
                    originalRead?.VerifyOpened(scope, expectedPath, stream);
                    ObserveCanonicalRead(relativePath, observation);
                    var timestamp = File.GetLastWriteTimeUtc(stream.SafeFileHandle);
                    using var buffer = CreateOrdinaryReadBuffer(stream);
                    stream.CopyTo(buffer);
                    t326SyncCopy?.Dispose();
                    using var t326SyncComplete = MeasureOperation("OrdinaryRead.Sync.Complete");
                    CompleteOrdinaryRead(scope, relativePath, expectedPath, batch);
                    if (lease != null) EnsureValidCanonicalWriteLease(lease, batch);
                    originalRead?.VerifyOpened(scope, expectedPath, stream);
                    t326SyncComplete?.Dispose();
                    var result = new CanonicalFileReadSnapshot(buffer.ToArray(), timestamp);
                    observation?.Snapshot(result.Content);
#if DEBUG
                    diagnosticOutcome = "present"; diagnosticBytes = result.Content.Length;
#endif
                    return result;
                }
                CanonicalFileReadSnapshot snapshot;
                try
                {
                    using var t326SyncNullableCopy = MeasureOperation("OrdinaryRead.Sync.NullableHookAndCopy");
                    // The existing synchronous reader has only the post-open hook.
                    _hooks?.AfterCanonicalReadInitialValidationAsync?.Invoke(relativePath).GetAwaiter().GetResult();
                    originalRead?.VerifyOpened(scope, expectedPath, stream);
                    ObserveCanonicalRead(relativePath, observation);
                    var timestamp = File.GetLastWriteTimeUtc(stream.SafeFileHandle);
                    using var buffer = CreateOrdinaryReadBuffer(stream);
                    stream.CopyTo(buffer);
                    snapshot = new(buffer.ToArray(), timestamp);
                    if (!waitedForOriginalSharing || originalRead == null)
                        observation?.Snapshot(snapshot.Content);
                }
                catch (Exception error) when (nullableDataFailure &&
                    (error is IOException or UnauthorizedAccessException))
                {
                    observation?.Fault(error);
                    dataFailure = ExceptionDispatchInfo.Capture(error);
#if DEBUG
                    diagnosticOutcome = "data-fault";
#endif
                    return null;
                }
                using var t326SyncNullableComplete = MeasureOperation("OrdinaryRead.Sync.NullableComplete");
                CompleteOrdinaryRead(scope, relativePath, expectedPath, batch);
                if (lease != null) EnsureValidCanonicalWriteLease(lease, batch);
                originalRead?.VerifyOpened(scope, expectedPath, stream);
                if (waitedForOriginalSharing && originalRead != null)
                    observation?.Snapshot(snapshot.Content);
#if DEBUG
                diagnosticOutcome = "present"; diagnosticBytes = snapshot.Content.Length;
#endif
                return snapshot;
            }
            catch (Exception failure)
            {
                // Use the constructor's exact sharing response above, not a
                // numeric resemblance from later validation or another file.
                if (IsTransientOrdinaryReadOpenException(failure)) observation?.Fault(failure);
                pathPhase?.Dispose();
                batch?.Dispose();
                throw;
            }
        }

#if DEBUG
        }
        catch { diagnosticOutcome = "fault"; throw; }
        finally { BrowserDiagnosticContent(relativePath, "ordinary-sync", "physical-result", diagnosticOutcome, diagnosticBytes); }
#endif
    }

    /// <summary>
    /// Opens an ordinary read stream after the shared fresh type check, including after caller boundary hooks.
    /// </summary>
    /// <param name="scope">
    /// The existing namespace grants used for fresh file validation and missing-open revalidation.
    /// </param>
    /// <param name="expectedPath">
    /// The exact absolute file name selected by the caller.
    /// </param>
    /// <param name="asynchronous">
    /// Whether to add <see cref="FileOptions.Asynchronous"/> to the unchanged sequential read options.
    /// </param>
    /// <param name="batch">
    /// Explicit bounded source directory DATA, or <see langword="null"/> for original fresh boundary classifiers.
    /// </param>
    /// <returns>
    /// The stream owned by the caller, or <see langword="null"/> after freshly revalidated absence; other errors propagate.
    /// </returns>
    private FileStream? OpenValidatedOrdinaryFile(
        TrustedLocalFileScope scope, string expectedPath, bool asynchronous, SourceValidationBatch? batch = null) =>
        OpenValidatedOrdinaryFile(scope, expectedPath, asynchronous, out _, false, false, batch);

    /// <summary>
    /// Performs the shared ordinary open while preserving the original FileStream-only optional data-error catch.
    /// </summary>
    /// <param name="scope">
    /// Existing grants used before opening and again after a missing-name open failure.
    /// </param>
    /// <param name="expectedPath">
    /// The caller's exact absolute target name.
    /// </param>
    /// <param name="asynchronous">
    /// Whether the existing FileStream options include asynchronous access.
    /// </param>
    /// <param name="dataFailure">
    /// The captured qualifying open error, or <see langword="null"/> for success, absence or a propagated error.
    /// </param>
    /// <param name="nullableDataFailure">
    /// Whether qualifying FileStream errors are captured for the existing nullable reader instead of propagated.
    /// </param>
    /// <param name="retriesExhausted">
    /// Whether the caller's original retry budget permits capturing a transient open error in nullable mode.
    /// </param>
    /// <param name="batch">
    /// Explicit bounded source directory DATA, or <see langword="null"/> for original fresh boundary classifiers.
    /// </param>
    /// <returns>
    /// The caller-owned stream, or <see langword="null"/> for revalidated absence or a captured optional data failure.
    /// </returns>
    private FileStream? OpenValidatedOrdinaryFile(TrustedLocalFileScope scope,
        string expectedPath, bool asynchronous, out ExceptionDispatchInfo? dataFailure,
        bool nullableDataFailure, bool retriesExhausted, SourceValidationBatch? batch = null,
        bool deferDiagnosticSharing = false,FileShare share=FileShare.Read|FileShare.Delete,
        OrdinaryContentionWait.OriginalRead? originalRead = null)
    {
        dataFailure = null;
        TrustedLocalFileScope.OriginalReadIdentity? observed = null;
        string path;
        using (MeasureOperation("OrdinaryRead.Open.ValidateFile"))
        using (EnterOperationTimingContext())
        {
            var data = batch?.Active;
            path = originalRead != null
                ? originalRead.Observe(scope, expectedPath, out observed,
                    data == null ? null : data.ObserveTrusted,
                    data == null ? null : batch!.ObserveFreshOriginalLeaf)
                : data != null
                    ? scope.ValidateFile(expectedPath, allowMissing: true, data.ObserveTrusted)
                    : scope.ValidateFile(expectedPath);
        }
        FileStream stream;
        try
        {
            using var streamTiming = MeasureOperation("OrdinaryRead.Open.FileStream");
            stream = new FileStream(path, FileMode.Open, FileAccess.Read, share,
                bufferSize: 4096, FileOptions.SequentialScan | (asynchronous ? FileOptions.Asynchronous : FileOptions.None));
        }
        catch (FileNotFoundException)
        {
            batch?.Dispose();
            using (MeasureOperation("OrdinaryRead.Open.RevalidateMissing"))
            using (EnterOperationTimingContext())
                scope.ValidateFile(path);
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            batch?.Dispose();
            using (MeasureOperation("OrdinaryRead.Open.RevalidateMissing"))
            using (EnterOperationTimingContext())
                scope.ValidateFile(path);
            return null;
        }
        catch (IOException failure) when (deferDiagnosticSharing && IsSupportedConstructorSharingFailure(failure))
        {
            // Exact FileStream open only: path admission, read and close never defer.
            originalRead?.MarkBusy(observed);
            dataFailure = ExceptionDispatchInfo.Capture(failure);
            return null;
        }
        catch (Exception error) when (nullableDataFailure &&
            (error is IOException or UnauthorizedAccessException) &&
            (retriesExhausted || !IsTransientOrdinaryReadOpenException(error)))
        {
            dataFailure = ExceptionDispatchInfo.Capture(error);
            return null;
        }

        // The resumed descriptor must be the original admitted leaf, before
        // any caller hook can consume it. This is outside the constructor
        // classifier: an identity/namespace failure is not another busy open.
        try
        {
            originalRead?.VerifyOpened(scope, path, stream);
            return stream;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Copies the opened source and completes its original file and namespace checks.
    /// </summary>
    /// <param name="stream">
    /// Original opened file stream retained through copying and completion.
    /// </param>
    /// <param name="scope">
    /// Original namespace grants; directory DATA never changes these grants.
    /// </param>
    /// <param name="relativePath">
    /// Original session-relative spelling.
    /// </param>
    /// <param name="expectedPath">
    /// Exact absolute file selected before opening.
    /// </param>
    /// <param name="cancellationToken">
    /// Original cancellation token for copying the stream.
    /// </param>
    /// <param name="batch">
    /// Explicit bounded directory DATA, or <see langword="null"/> for original fresh classifiers.
    /// </param>
    /// <returns>
    /// Freshly copied bytes and opened-handle timestamp after completion checks succeed.
    /// </returns>
    private async Task<CanonicalFileReadSnapshot> ReadOpenedOrdinarySnapshotAsync(FileStream stream,
        TrustedLocalFileScope scope, string relativePath, string expectedPath, CancellationToken cancellationToken, SourceValidationBatch? batch = null)
    {
        using var t326Opened0 = this.MeasureOperation("OrdinaryRead.OpenedSnapshot.PrepareBuffer");
        var timestamp = File.GetLastWriteTimeUtc(stream.SafeFileHandle);
        using var buffer = CreateOrdinaryReadBuffer(stream);
        t326Opened0?.Dispose();
        using var t326Opened1 = this.MeasureOperation("OrdinaryRead.OpenedSnapshot.CopyAsync");
        await stream.CopyToAsync(buffer, cancellationToken);
        t326Opened1?.Dispose();
        using var t326Opened2 = this.MeasureOperation("OrdinaryRead.OpenedSnapshot.Complete");
        CompleteOrdinaryRead(scope, relativePath, expectedPath, batch);
        t326Opened2?.Dispose();
        return new(buffer.ToArray(), timestamp);
    }

    private static MemoryStream CreateOrdinaryReadBuffer(FileStream stream) =>
        stream.Length is > 0 and <= int.MaxValue ? new MemoryStream((int)stream.Length) : new MemoryStream();

    /// <summary>
    /// Performs the existing required-file and canonical-safety checks after an ordinary read.
    /// </summary>
    /// <param name="scope">
    /// The read's existing namespace grants, freshly checked at completion.
    /// </param>
    /// <param name="relativePath">
    /// The unchanged session-relative name used by canonical safety validation.
    /// </param>
    /// <param name="expectedPath">
    /// The exact absolute target selected before opening the stream.
    /// </param>
    /// <param name="batch">
    /// Explicit bounded source directory DATA, or <see langword="null"/> for original fresh boundary classifiers.
    /// </param>
    private void CompleteOrdinaryRead(TrustedLocalFileScope scope, string relativePath, string expectedPath,
        SourceValidationBatch? batch = null)
    {
        using (MeasureOperation("OrdinaryRead.Complete.ValidateFile"))
        using (EnterOperationTimingContext())
            if (batch?.Active is { } data) scope.ValidateFile(expectedPath, allowMissing: false, data.ObserveTrusted);
            else scope.ValidateFile(expectedPath, allowMissing: false);
        using (MeasureOperation("OrdinaryRead.Complete.CanonicalSafety"))
            EnsureCanonicalPathStillSafe(relativePath, expectedPath, batch);
    }
}
