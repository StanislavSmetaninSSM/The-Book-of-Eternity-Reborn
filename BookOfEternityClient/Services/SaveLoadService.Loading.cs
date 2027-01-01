using BookOfEternityClient.Services.GmRuntime;
using System.Buffers;
using System.Collections.Frozen;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using BookOfEternityClient.Configuration;
using BookOfEternityClient.Core;
using Microsoft.Extensions.Logging;

namespace BookOfEternityClient.Services;

/// <summary>Distinguishes load admission from a committed, restored or unresolved replacement.</summary>
public enum LoadReplacementDisposition { NotLoaded, Committed, RolledBack, Uncertain }

/// <summary>Retains selected source and generation authority through replacement follow-up.</summary>
/// <param name="Disposition">The established decision, which follow-up errors never overwrite.</param>
/// <param name="SelectedSourcePath">The admitted archive path, or null when source admission did not complete.</param>
/// <param name="EstablishedGeneration">The committed or restored generation, or null when none is established.</param>
/// <param name="NeedsFollowUp">Whether retained failure or cleanup evidence requires attention.</param>
/// <param name="Failure">The original and any additional failures; null for ordinary success.</param>
/// <param name="ContinuationBlocked">Whether canonical continuation must stop until evidence is resolved.</param>
public sealed record LoadReplacementResult(LoadReplacementDisposition Disposition,
    string? SelectedSourcePath, string? EstablishedGeneration, bool NeedsFollowUp,
    Exception? Failure, bool ContinuationBlocked = false)
{
    internal LoadReplacementResult WithFollowUp(Exception failure, bool blocksContinuation = false) => this with
    {
        NeedsFollowUp = true,
        ContinuationBlocked = ContinuationBlocked || blocksContinuation,
        Failure = Failure == null ? failure : new AggregateException(Failure, failure)
    };
}

/// <summary>
/// Retains the two failures and the owned private residue when load preparation cannot clean up.
/// This exception does not itself represent a canonical publication decision.
/// </summary>
internal sealed class LoadPreparationCleanupException : InvalidOperationException
{
    /// <summary>
    /// Records the admitted source, owned staging directory and both preparation failures.
    /// </summary>
    /// <param name="sourcePath">
    /// The exact admitted read-only archive path.
    /// </param>
    /// <param name="stagingRoot">
    /// The owned private staging directory that could not be cleaned up.
    /// </param>
    /// <param name="preparationFailure">
    /// The primary failure before publication authority was acquired.
    /// </param>
    /// <param name="cleanupFailure">
    /// The additional failure while cleaning the private staging directory.
    /// </param>
    internal LoadPreparationCleanupException(string sourcePath, string stagingRoot,
        Exception preparationFailure, Exception cleanupFailure)
        : base("Load preparation failed and its private staging directory requires follow-up.",
            new AggregateException(preparationFailure, cleanupFailure))
    {
        SourcePath = sourcePath;
        StagingRoot = stagingRoot;
    }

    /// <summary>
    /// Gets the admitted archive path, which remains read-only during preparation.
    /// </summary>
    internal string SourcePath { get; }

    /// <summary>
    /// Gets the owned private directory retained after its cleanup failed.
    /// </summary>
    internal string StagingRoot { get; }
}

/// <summary>Owns closed incoming images and the exact selected read-only archive until one decision.</summary>
internal sealed class PreparedLoadArchive : IAsyncDisposable
{
    private readonly string _stagingRoot;
    private readonly TrustedLocalFileScope _sourceScope;
    private readonly TrustedLocalFileImage _sourceImage;
    private readonly TrustedLocalFileScope _scratchScope;
    private readonly HashSet<string> _directories;
    private bool _disposed;
    private string? _derivedConfigurationName;
    private TrustedLocalFileImage? _derivedConfiguration;

    internal PreparedLoadArchive(string sourcePath, TrustedLocalFileScope sourceScope,
        TrustedLocalFileImage sourceImage, string stagingRoot, IReadOnlyDictionary<string, TrustedLocalFileImage> images,
        GameSettings? archiveSettings)
    {
        SourcePath = sourcePath;
        _sourceScope = sourceScope;
        _sourceImage = sourceImage;
        _stagingRoot = stagingRoot;
        _scratchScope = new TrustedLocalFileScope([stagingRoot]);
        Images = images;
        ArchiveSettings = archiveSettings;
        _directories = EnumerateScratch().Directories;
    }

    internal string SourcePath { get; }
    internal IReadOnlyDictionary<string, TrustedLocalFileImage> Images { get; }
    internal GameSettings? ArchiveSettings { get; }

    internal void Revalidate()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_sourceImage.MatchesFile(_sourceScope, SourcePath))
            throw new InvalidDataException("The selected archive changed after admission.");
        var actual = EnumerateScratch();
        var expectedFiles = _derivedConfigurationName == null ? Images.Keys : Images.Keys.Append(_derivedConfigurationName);
        if (!_directories.SetEquals(actual.Directories) || !actual.Files.SetEquals(expectedFiles))
            throw new InvalidDataException("The complete load staging namespace changed after preparation.");
        foreach (var (relative, image) in Images)
            if (!image.MatchesFile(_scratchScope, Path.Combine(_stagingRoot, relative.Replace('/', Path.DirectorySeparatorChar))))
                throw new InvalidDataException("A load staging image changed after preparation.");
        if (_derivedConfigurationName != null &&
            !(_derivedConfiguration?.MatchesFile(_scratchScope, Path.Combine(_stagingRoot, _derivedConfigurationName)) ?? false))
            throw new InvalidDataException("The derived configuration image changed after preparation.");
    }

    internal TrustedLocalFileImage PrepareReviewerConfiguration(bool enabled)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_derivedConfigurationName != null)
            throw new InvalidOperationException("Derived configuration is already prepared.");
        var original = Images["config.json"];
        var name = ".derived-config-" + Guid.NewGuid().ToString("N");
        if (Images.ContainsKey(name))
            throw new InvalidDataException("The derived configuration path collides with the original archive.");
        var path = _scratchScope.ValidateFile(Path.Combine(_stagingRoot, name));
        var derived = StateManager.CreateReviewerPreferenceImage(original, _scratchScope, path, enabled);
        _derivedConfigurationName = name;
        _derivedConfiguration = derived;
        return derived;
    }

    private (HashSet<string> Files, HashSet<string> Directories) EnumerateScratch()
    {
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var files = new HashSet<string>(comparer);
        var directories = new HashSet<string>(comparer);
        var pending = new Queue<string>();
        pending.Enqueue(_stagingRoot);
        while (pending.TryDequeue(out var directory))
        {
            directory = _scratchScope.ValidateDirectory(directory, allowMissing: false);
            directories.Add(directory);
            foreach (var entry in Directory.EnumerateFileSystemEntries(directory))
            {
                if ((File.GetAttributes(entry) & FileAttributes.Directory) != 0)
                    pending.Enqueue(_scratchScope.ValidateDirectory(entry, allowMissing: false));
                else
                    files.Add(FileSystemManager.GetLocalRelativePath(_stagingRoot,
                        _scratchScope.ValidateFile(entry, allowMissing: false), OperatingSystem.IsWindows()));
            }
        }
        return (files, directories);
    }

    public ValueTask DisposeAsync()
    {
        if (_disposed) return ValueTask.CompletedTask;
        _scratchScope.DeleteOwnedTree(_stagingRoot);
        _disposed = true;
        return ValueTask.CompletedTask;
    }
}

public partial class SaveLoadService
{
    /// <summary>
    /// Prepares and publishes an ordinary portable load while retaining its decision and follow-up failures.
    /// Callers must preserve the decision and check continuation before using the refreshed session.
    /// </summary>
    /// <param name="saveFilePath">
    /// The selected archive's absolute path or session-relative file path.
    /// </param>
    /// <param name="cancellationToken">
    /// Cancels preparation or authority acquisition before an established publication decision.
    /// The default token does not request cancellation.
    /// </param>
    /// <returns>
    /// The confirmed committed or rolled-back generation, or an admission refusal or uncertain decision.
    /// Follow-up failures retain any decision already established; uncertainty blocks continuation.
    /// </returns>
    /// <exception cref="SessionReplacedException">
    /// The ambient session-operation binding is stale or closing; its fence propagates before preparation.
    /// </exception>
    public Task<LoadReplacementResult> LoadGameWithOutcomeAsync(string saveFilePath,
        CancellationToken cancellationToken = default) =>
        LoadGameWithAdmissionAsync(saveFilePath, null, cancellationToken);

    /// <summary>Repeats client admission on the actual replacement lease before capturing or changing live state.</summary>
    /// <param name="saveFilePath">The exact selected archive.</param>
    /// <param name="ensureAdmissionAsync">Optional client guard; throwing refuses replacement before publication.</param>
    /// <param name="cancellationToken">Cancels before an established publication decision.</param>
    /// <returns>The unchanged four-state load decision, including subsequent failures.</returns>
    internal async Task<LoadReplacementResult> LoadGameWithAdmissionAsync(string saveFilePath,
        Func<FileSystemManager.CanonicalWriteLease, Task>? ensureAdmissionAsync,
        CancellationToken cancellationToken = default)
    {
        // Invalid/closing contexts retain their thrown fence. A valid binding is a known admission refusal.
        if (SessionOperationContext.TryGetExpectedGeneration(_fs.BasePath, out _))
            return new(LoadReplacementDisposition.NotLoaded, null, null, false,
                new InvalidOperationException("Load cannot run inside a generation-bound session operation."));

        PreparedLoadArchive? candidate = null;
        FileSystemManager.SessionLifecycleLease? lifecycleLease = null;
        FileSystemManager.CanonicalWriteLease? writeLease = null;
        LoadReplacementResult? result = null;
        try
        {
            candidate = await PrepareLoadArchiveAsync(saveFilePath, cancellationToken);
            if (_hooks?.BeforeLoadLeaseAcquisitionAsync != null)
                await _hooks.BeforeLoadLeaseAcquisitionAsync();
            _fs.ObserveLoadOperation("PreparedRevalidationBeforeLeaseStarted");
            candidate.Revalidate();
            _fs.ObserveLoadOperation("PreparedRevalidationBeforeLeaseCompleted");
            _fs.ObserveLoadOperation("LeaseAcquisitionStarted");
            lifecycleLease = await _fs.AcquireReplacementLifecycleLeaseAsync(cancellationToken);
            writeLease = await _fs.AcquireSessionReplacementWriteLeaseAsync(lifecycleLease, cancellationToken);
            _fs.ObserveLoadOperation("LeaseAcquisitionCompleted");
            _fs.ResolveBackupPublicationRecovery(writeLease);
            if (ensureAdmissionAsync != null) await ensureAdmissionAsync(writeLease);
            _fs.ObserveLoadOperation("PreparedRevalidationAfterLeaseStarted");
            candidate.Revalidate();
            _fs.ObserveLoadOperation("PreparedRevalidationAfterLeaseCompleted");
            var generation = _fs.ReadLocalGenerationSnapshot(writeLease);
            _fs.ObserveLoadOperation("LiveCaptureStarted");
            var live = _fs.CaptureLoadReplacementNamespace(writeLease, candidate.SourcePath);
            _fs.ObserveLoadOperation("LiveCaptureCompleted");
            // This Boolean is the current player's local preference, not
            // archived game-state authority. Read the already captured exact
            // live image, retaining immutable archive/staging revalidation.
            var liveConfig=live.Nodes.GetValueOrDefault("config.json")?.FileImage;
            GameSettings liveSettings;
            // Read and attest the image outside the invalid-content repair
            // branch: source drift is never repairable malformed JSON.
            var liveText = liveConfig is null ? null : StateManager.ReadLocalSettingsImage(liveConfig).Text;
            try {liveSettings=StateManager.PrepareLocalLoadSettingsFromText(liveText);}
            catch(InvalidDataException) when(candidate.ArchiveSettings!=null)
            {
                // A valid archive may repair invalid current configuration.
                // There is no verified current preference in that case.
                _logger.LogWarning("Current local configuration is invalid; restoring archived settings with reviewer disabled.");
                liveSettings=new GameSettings();
            }
            var settings=candidate.ArchiveSettings??liveSettings;
            IReadOnlyDictionary<string,TrustedLocalFileImage> incoming=candidate.Images;
            if(candidate.ArchiveSettings is { } archive &&
                archive.MortalIndependentReviewerEnabled!=liveSettings.MortalIndependentReviewerEnabled)
            {
                var mergedImage=candidate.PrepareReviewerConfiguration(liveSettings.MortalIndependentReviewerEnabled);
                settings=StateManager.PrepareLocalLoadSettingsFromText(StateManager.ReadLocalSettingsImage(mergedImage).Text);
                if(settings.MortalIndependentReviewerEnabled!=liveSettings.MortalIndependentReviewerEnabled)
                    throw new InvalidDataException("Derived reviewer preference did not survive config preparation.");
                var derived=new Dictionary<string,TrustedLocalFileImage>(candidate.Images,
                    OperatingSystem.IsWindows()?StringComparer.OrdinalIgnoreCase:StringComparer.Ordinal)
                    {["config.json"]=mergedImage};
                incoming=derived;
            }
            _fs.ObserveLoadOperation("PlanCreationStarted");
            var namespacePlan = _fs.CreateLoadReplacementNamespacePlan(live, incoming,
                preserveConfiguration: candidate.ArchiveSettings == null);
            _fs.ObserveLoadOperation("PlanCreationCompleted");

            var replacement = Guid.NewGuid().ToString("N");
            var outcome = await _fs.PublishLoadReplacementNamespaceAsync(writeLease, generation, namespacePlan, replacement,
                () =>
                {
                    candidate.Revalidate();
                    _fs.RevalidateLoadDaemonEvidence(live);
                }, cancellationToken);
            result = new(outcome.Disposition switch
            {
                TrustedLocalPublicationDisposition.Committed => LoadReplacementDisposition.Committed,
                TrustedLocalPublicationDisposition.RolledBack => LoadReplacementDisposition.RolledBack,
                _ => LoadReplacementDisposition.Uncertain
            }, candidate.SourcePath,
                outcome.Disposition switch
                {
                    TrustedLocalPublicationDisposition.Committed => replacement,
                    TrustedLocalPublicationDisposition.RolledBack => generation.Binding.Id,
                    _ => null
                },
                outcome.Failure != null || outcome.Disposition == TrustedLocalPublicationDisposition.Uncertain,
                outcome.Failure,
                outcome.Disposition == TrustedLocalPublicationDisposition.Uncertain);

            if (result.Disposition == LoadReplacementDisposition.Committed)
            {
                // From this point every failure is follow-up to the established replacement.
                _fs.ResolveBackupPublicationRecovery(writeLease);
                if (_hooks?.AfterLoadPublicationValidatedAsync != null)
                    await _hooks.AfterLoadPublicationValidatedAsync();
                await _stateManager.RefreshLoadedGameStateAsync(writeLease);
                _stateManager.Settings.ApplyLoadedValues(settings);
            }
        }
        catch (Exception failure)
        {
            if (result != null) result = result.WithFollowUp(failure, blocksContinuation: true);
            else
            {
                var uncertain = failure is CoordinatedStatePublicationUncertainException;
                var preparationDebt = failure as LoadPreparationCleanupException;
                result = new(uncertain ? LoadReplacementDisposition.Uncertain : LoadReplacementDisposition.NotLoaded,
                    candidate?.SourcePath ?? preparationDebt?.SourcePath, null,
                    uncertain || preparationDebt != null, failure, uncertain || failure is SessionReplacedException);
            }
        }
        finally
        {
            // Unresolved decisions retain their private source as well as authoritative B1 evidence.
            if (candidate != null && result?.Disposition != LoadReplacementDisposition.Uncertain)
            {
                try { await candidate.DisposeAsync(); }
                catch (Exception failure) { result = result!.WithFollowUp(failure); }
            }
            if (writeLease != null)
            {
                try { await writeLease.DisposeAsync(); }
                catch (Exception failure) { result = result!.WithFollowUp(failure, blocksContinuation: true); }
            }
            if (lifecycleLease != null)
            {
                try { await lifecycleLease.DisposeAsync(); }
                catch (Exception failure) { result = result!.WithFollowUp(failure, blocksContinuation: true); }
            }
        }
        try
        {
            if (result!.Disposition == LoadReplacementDisposition.Committed)
                _logger.LogInformation("Игра загружена: {Path}", result.SelectedSourcePath);
            else _logger.LogError(result.Failure, "Ошибка загрузки: {Path}", saveFilePath);
        }
        catch (Exception failure) { result = result!.WithFollowUp(failure); }
        return result!;
    }

    /// <summary>
    /// Validates the original archive and captures closed private images without changing the live session.
    /// </summary>
    /// <param name="saveFilePath">
    /// The selected archive's absolute path or session-relative file path, which must identify an existing file.
    /// </param>
    /// <param name="cancellationToken">
    /// Cancels preparation; the default token does not request cancellation.
    /// </param>
    /// <returns>
    /// The admitted source, detached settings and captured images. The caller owns disposal of the private
    /// extraction directory and must revalidate the candidate before publication.
    /// </returns>
    internal async Task<PreparedLoadArchive> PrepareLoadArchiveAsync(string saveFilePath,
        CancellationToken cancellationToken = default)
    {
        if (SessionOperationContext.TryGetExpectedGeneration(_fs.BasePath, out _))
            throw new InvalidOperationException("Load cannot run inside a generation-bound session operation.");
        cancellationToken.ThrowIfCancellationRequested();
        var fullPath = Path.IsPathRooted(saveFilePath) ? saveFilePath : _fs.ResolvePath(saveFilePath);
        fullPath = Path.GetFullPath(fullPath);
        var sourceScope = new TrustedLocalFileScope([], [fullPath]);
        fullPath = sourceScope.ValidateFile(fullPath, allowMissing: false);
        var sourceImage = TrustedLocalFileImage.CaptureFile(sourceScope, fullPath);
        string? stagingRoot = null;
        try
        {
            stagingRoot = _fs.CreateRuntimeLoadStagingRoot();
            var scratch = new TrustedLocalFileScope([stagingRoot]);
            var entries = new Dictionary<string, ZipArchiveEntry>(OperatingSystem.IsWindows()
                ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
            ArchiveSemanticAdmission admitted;
            using (var source = sourceImage.OpenRead())
            {
                ValidateTrustedArchiveBeforeMaterialization(source);
                using var archive = new ZipArchive(source, ZipArchiveMode.Read, leaveOpen: true);
                admitted = await ValidateArchiveStructureAsync(archive, stagingRoot, preserveNativePayloadNames: true);
                foreach (var entry in archive.Entries)
                {
                    if (IsArchiveDirectoryPath(entry.FullName))
                    {
                        if (LinuxDaemonInstanceGuard.HasLocalStatusBoundary &&
                            TryResolveArchiveEntryTargetPath(stagingRoot, entry.FullName, out var directoryTarget))
                        {
                            var directory = Path.GetRelativePath(stagingRoot, directoryTarget).TrimEnd('/');
                            if (LinuxDaemonInstanceGuard.IsLocalStatusPath(directory) ||
                                LinuxDaemonInstanceGuard.IsBelowLocalStatusPath(directory))
                                throw new InvalidDataException($"Archive directory occupies reserved daemon status path '{directory}'.");
                        }
                        continue;
                    }
                    // Windows GetFullPath can erase trailing spaces. Check original
                    // spelling after original manifest/hash admission, before resolution.
                    if (!entry.FullName.Equals(entry.FullName.Trim(), StringComparison.Ordinal))
                        throw new InvalidDataException($"Load payload '{entry.FullName}' does not use canonical spelling.");
                    var relative = NormalizeArchiveEntryPath(stagingRoot, entry.FullName);
                    if (!relative.Equals(relative.Trim(), StringComparison.Ordinal))
                        throw new InvalidDataException($"Load payload '{relative}' does not use canonical spelling.");
                    relative = CanonicalizeFixedLoadStatePath(relative);
                    if (LinuxDaemonInstanceGuard.IsBelowLocalStatusPath(relative))
                        throw new InvalidDataException($"Archive payload occupies reserved daemon status path '{relative}'.");
                    // Historical images remain hash-verified above but are not portable state.
                    if (LinuxDaemonInstanceGuard.IsLocalStatusPath(relative)) continue;
                    if (relative.Equals("saves", StringComparison.OrdinalIgnoreCase) ||
                        relative.StartsWith("saves/", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("A save archive cannot replace the live saves library.");
                    // ValidateArchiveStructureAsync above verifies even a historically
                    // manifested runtime-only member. Neither daemon status nor an
                    // original pending-turn authority belongs to the loaded session.
                    if (relative.Equals(SaveManifestArchivePath, StringComparison.OrdinalIgnoreCase) ||
                        IsEphemeralArchivePath(relative) || IsRuntimeOnlyArchivePath(relative))
                        continue;
                    ValidateLoadSourceCollision(_fs.ResolvePath(relative), fullPath);
                    if (!entries.TryAdd(relative, entry))
                        throw new InvalidDataException($"Load payload '{relative}' collides with a canonical fixed-state path.");
                }
                // Validate every destination topology before creating any extraction file.
                foreach (var relative in entries.Keys)
                {
                    var parent = Path.GetDirectoryName(relative.Replace('/', Path.DirectorySeparatorChar));
                    while (!string.IsNullOrEmpty(parent))
                    {
                        if (entries.ContainsKey(parent.Replace(Path.DirectorySeparatorChar, '/')))
                            throw new InvalidDataException("A save archive contains conflicting file and directory payloads.");
                        parent = Path.GetDirectoryName(parent);
                    }
                }
                foreach (var (relative, entry) in entries)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var target = Path.Combine(stagingRoot, relative.Replace('/', Path.DirectorySeparatorChar));
                    scratch.EnsureDirectory(Path.GetDirectoryName(target)!);
                    using var input = entry.Open();
                    using var output = new FileStream(scratch.ValidateFile(target), FileMode.CreateNew,
                        FileAccess.Write, FileShare.None, TrustedLocalFileImage.CopyBufferSize, FileOptions.SequentialScan);
                    var buffer = ArrayPool<byte>.Shared.Rent(TrustedLocalFileImage.CopyBufferSize);
                    try
                    {
                        long count = 0;
                        int read;
                        while ((read = await input.ReadAsync(buffer.AsMemory(0, TrustedLocalFileImage.CopyBufferSize), cancellationToken)) != 0)
                        {
                            if (read > entry.Length - count) throw new InvalidDataException("A load entry exceeded its declared size.");
                            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                            count += read;
                        }
                        if (count != entry.Length) throw new InvalidDataException("A load entry was truncated.");
                        output.Flush(flushToDisk: true);
                    }
                    finally { ArrayPool<byte>.Shared.Return(buffer, clearArray: true); }
                }
            }
            if (!sourceImage.MatchesFile(sourceScope, fullPath))
                throw new InvalidDataException("The selected archive changed during preparation.");
            if (_hooks?.AfterLoadArchiveExtractedAsync != null)
                await _hooks.AfterLoadArchiveExtractedAsync(stagingRoot);
            // Bind the original validated archive member to the actual detached
            // file before the source projection can influence any profile data.
            // This mandatory join does not depend on an optional profile mirror.
            if (!entries.ContainsKey(SoulStateArchivePath))
                throw new InvalidDataException("Prepared archive is missing its canonical soul state.");
            var soulImage = TrustedLocalFileImage.CaptureFile(scratch, Path.Combine(stagingRoot,
                SoulStateArchivePath.Replace('/', Path.DirectorySeparatorChar)));
            if (soulImage.Length != admitted.Soul.Length ||
                !string.Equals(soulImage.Sha256, admitted.Soul.Sha256, StringComparison.Ordinal))
                throw new InvalidDataException("Detached soul state differs from the validated original archive member.");
            if (!entries.ContainsKey(ResourceMaterializationContract.HistoryPath))
                throw new InvalidDataException("Prepared archive is missing its canonical resource history.");
            var historyImage = TrustedLocalFileImage.CaptureFile(scratch, Path.Combine(stagingRoot,
                ResourceMaterializationContract.HistoryPath.Replace('/', Path.DirectorySeparatorChar)));
            if (historyImage.Length != admitted.History.Length ||
                !string.Equals(historyImage.Sha256, admitted.History.Sha256, StringComparison.Ordinal))
                throw new InvalidDataException("Detached resource history differs from the validated original archive member.");
            var definitionImage = BindOriginalOptionalArchiveStage(ResourceMaterializationContract.DefinitionsPath,
                admitted.Definitions, entries.ContainsKey(ResourceMaterializationContract.DefinitionsPath),
                scratch, stagingRoot, "resource definitions")!;
            var stateImage = BindOriginalOptionalArchiveStage(ResourceMaterializationContract.StatePath,
                admitted.State, entries.ContainsKey(ResourceMaterializationContract.StatePath),
                scratch, stagingRoot, "resource state")!;
            var activeSkillImage = BindOriginalSkillStage(ValidationService.CanonicalActiveSkillsPath,
                admitted.Skills.Active, entries.ContainsKey(ValidationService.CanonicalActiveSkillsPath), scratch, stagingRoot);
            var skillMasteryImage = BindOriginalSkillStage(ValidationService.CanonicalSkillMasteryPath,
                admitted.Skills.Mastery, entries.ContainsKey(ValidationService.CanonicalSkillMasteryPath), scratch, stagingRoot);
            var companionImages = admitted.Companions.ToDictionary(pair => pair.Key,
                pair => BindOriginalOptionalArchiveStage(pair.Key, pair.Value, entries.ContainsKey(pair.Key),
                    scratch, stagingRoot, ItemCompanionStageLabel(pair.Key)), StringComparer.Ordinal);
            var ownerImages = admitted.Owners.ToDictionary(pair => pair.Key,
                pair => BindOriginalOptionalArchiveStage(pair.Key, pair.Value, entries.ContainsKey(pair.Key),
                    scratch, stagingRoot, "resource owner state"), StringComparer.Ordinal);
            var configImage = BindOriginalOptionalArchiveStage("config.json", admitted.Configuration,
                entries.ContainsKey("config.json"), scratch, stagingRoot, "configuration");
            var profilePostImage = await PrepareDetachedLoadProfileAsync(stagingRoot, scratch, ownerImages, admitted.Soul.Root);
            // Keep the exact original-bound image, not a recapture after
            // projection. Candidate revalidation and publication verify it again.
            var images = entries.Keys.ToDictionary(relative => relative,
                relative => relative.Equals("config.json", StringComparison.Ordinal) ? configImage! :
                    relative.Equals(SoulStateArchivePath, StringComparison.Ordinal) ? soulImage :
                    relative.Equals(ResourceMaterializationContract.HistoryPath, StringComparison.Ordinal) ? historyImage :
                    relative.Equals(ResourceMaterializationContract.DefinitionsPath, StringComparison.Ordinal) ? definitionImage :
                    relative.Equals(ResourceMaterializationContract.StatePath, StringComparison.Ordinal) ? stateImage :
                    relative.Equals(ValidationService.CanonicalActiveSkillsPath, StringComparison.Ordinal) ? activeSkillImage! :
                    relative.Equals(ValidationService.CanonicalSkillMasteryPath, StringComparison.Ordinal) ? skillMasteryImage! :
                    companionImages.TryGetValue(relative, out var companionImage) ? companionImage! :
                    profilePostImage != null && relative.Equals(AfterlifeEntityProfileState.StatePath, StringComparison.Ordinal)
                        ? profilePostImage :
                    ownerImages.TryGetValue(relative, out var ownerImage) ? ownerImage! :
                    TrustedLocalFileImage.CaptureFile(scratch,
                        Path.Combine(stagingRoot, relative.Replace('/', Path.DirectorySeparatorChar))),
                OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
            var settings = configImage == null ? null : StateManager.PrepareLocalLoadSettingsFromText(
                StateManager.ReadLocalSettingsImage(configImage).Text);
            var candidate = new PreparedLoadArchive(fullPath, sourceScope, sourceImage, stagingRoot, images, settings);
            candidate.Revalidate();
            stagingRoot = null;
            return candidate;
        }
        catch (Exception failure)
        {
            if (stagingRoot != null)
            {
                try
                {
                    if (_hooks?.BeforeLoadPreparationCleanupAsync != null)
                        await _hooks.BeforeLoadPreparationCleanupAsync(stagingRoot);
                    new TrustedLocalFileScope([stagingRoot]).DeleteOwnedTree(stagingRoot);
                }
                catch (Exception cleanup)
                {
                    throw new LoadPreparationCleanupException(fullPath, stagingRoot, failure, cleanup);
                }
            }
            throw;
        }
    }

    /// <summary>
    /// Maps only the fixed runtime-consumed state paths after original archive validation.
    /// </summary>
    /// <param name="relative">
    /// The normalized, canonically spaced relative payload path.
    /// </param>
    /// <returns>
    /// The fixed canonical path when matched ignoring case; otherwise the unchanged payload path.
    /// </returns>
    private static string CanonicalizeFixedLoadStatePath(string relative)
        => FixedLoadStatePaths.TryGetValue(relative, out var canonical) ? canonical : relative;

    private static readonly FrozenDictionary<string, string> FixedLoadStatePaths = CreateFixedLoadStatePaths();

    /// <summary>
    /// Captures existing explicit runtime path authorities without granting import or write authority.
    /// </summary>
    /// <returns>
    /// An immutable lookup from case aliases to each declared whole-file spelling.
    /// Contradictory declarations fail rather than choosing a spelling implicitly.
    /// </returns>
    private static FrozenDictionary<string, string> CreateFixedLoadStatePaths()
    {
        string[] supplements =
        [
            SoulStateArchivePath,
            ResourceMaterializationContract.DefinitionsPath,
            ResourceMaterializationContract.StatePath,
            ResourceMaterializationContract.HistoryPath,
            ValidationService.CanonicalActiveSkillsPath,
            ValidationService.CanonicalSkillMasteryPath,
            CanonicalResourceOwnerAuthorityComposer.AuthorityPath,
            "config.json",
            "game_state/history/chat_log.json",
            AfterlifeEntityProfileState.StatePath,
            ShiningAbodeState.StatePath,
            WorldDirectiveService.ActiveDirectivesPath,
            AfterlifeSpiritualConflictState.DifficultySettingsPath,
            PendingTurnStateService.PendingDiceStatePath,
            ResourcePendingResolutionState.PendingPath
        ];
        var declarations = FileMapping.FieldToFile.Values.Concat(FileMapping.OutputFiles.Values)
            .Concat(CanonicalStateNormalizer.NormalizerRollbackTrackedFiles)
            .Concat(AfterlifeContractRegistry.All.Select(surface => surface.Path))
            .Concat(QteSceneService.BrowserTransactionRollbackPaths)
            .Concat(supplements)
            .Concat(CanonicalResourceOwnerAuthorityComposer.SourceAuthorityPaths);
        var paths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in declarations)
        {
            if (paths.TryGetValue(path, out var existing) && !existing.Equals(path, StringComparison.Ordinal))
                throw new InvalidOperationException($"Conflicting fixed load path declarations: '{existing}' and '{path}'.");
            paths[path] = path;
        }
        return paths.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    private static void ValidateLoadSourceCollision(string destination, string source)
    {
        var windows = OperatingSystem.IsWindows();
        var comparison = windows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        destination = TrustedLocalFilePublication.NormalizeAuthorityPath(destination, windows);
        source = TrustedLocalFilePublication.NormalizeAuthorityPath(source, windows);
        if (destination.Equals(source, comparison) || destination.StartsWith(source + Path.DirectorySeparatorChar, comparison) ||
            source.StartsWith(destination + Path.DirectorySeparatorChar, comparison))
            throw new InvalidDataException("Incoming payload collides with the selected archive or its topology.");
    }

    private static async Task<TrustedLocalFileImage?> PrepareDetachedLoadProfileAsync(string stagingRoot, TrustedLocalFileScope scratch,
        IReadOnlyDictionary<string, TrustedLocalFileImage?> ownerImages, JsonObject admittedSoul)
    {
        var profilePath = AfterlifeEntityProfileState.StatePath;
        var profileImage = ownerImages.GetValueOrDefault(profilePath);
        var original = AfterlifeEntityProfileState.DecodeMirrorText(await ReadBoundOwnerTextAsync(profilePath, profileImage));
        if (original == null) return null;
        var projected = original.DeepClone().AsObject();
        var abodePath = ShiningAbodeState.StatePath;
        AfterlifeEntityProfileState.ApplyPlayerSoulProfileClientAuthority(projected,
            admittedSoul,
            AfterlifeEntityProfileState.DecodeMirrorText(await ReadBoundOwnerTextAsync(
                abodePath, ownerImages.GetValueOrDefault(abodePath))));
        if (JsonNode.DeepEquals(original, projected)) return null;

        // The mirror is the one deliberate transformation after original
        // admission. Revalidate the exact preimage under the same exclusive
        // handle before changing any bytes; retain its actual postimage.
        var path = scratch.ValidateFile(Path.Combine(stagingRoot,
            profilePath.Replace('/', Path.DirectorySeparatorChar)), allowMissing: false);
        using (var output = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            if (profileImage == null || output.Length != profileImage.Length ||
                !string.Equals(Convert.ToHexString(SHA256.HashData(output)), profileImage.Sha256, StringComparison.Ordinal))
                throw new InvalidDataException("Detached entity profile changed before its authorized mirror update.");
            output.Position = 0;
            output.SetLength(0);
            using (var writer = new StreamWriter(output, new UTF8Encoding(true), leaveOpen: true))
                writer.Write(projected.ToJsonString(SharedJsonOptions.PrettyCamelCaseUnsafeRelaxed));
            output.Flush(flushToDisk: true);
            output.Position = 0;
            var length = output.Length;
            var sha = Convert.ToHexString(SHA256.HashData(output));
            if (output.Position != length || output.Length != length)
                throw new InvalidDataException("Detached entity profile postimage changed during its authorized mirror update.");
            // Bind the actual authorized output while the exclusive handle is
            // still held; later candidate revalidation checks the same digest.
            return TrustedLocalFileImage.FromObservedFile(scratch, path, length, sha);
        }
    }

    private static async Task<string?> ReadBoundOwnerTextAsync(string path, TrustedLocalFileImage? image)
    {
        if (image == null) return null;
        using var input = image.OpenRead();
        var read = await CanonicalOwnerTextStream.ReadAsync(input, image.Length, path);
        if (!string.Equals(read.Sha256, image.Sha256, StringComparison.Ordinal))
            throw new InvalidDataException($"Detached resource owner changed before mirror projection: '{path}'.");
        return read.Text;
    }
}
