using BookOfEternityClient.Services.GmRuntime;
using System.Buffers;
using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using BookOfEternityClient.Configuration;
using BookOfEternityClient.Core;
using BookOfEternityClient.Models;
using Microsoft.Extensions.Logging;

namespace BookOfEternityClient.Services;

internal sealed class SaveLoadServiceHooks
{
    internal Func<Task>? BeforeLoadLeaseAcquisitionAsync { get; init; }
    internal Func<string, Task>? AfterLoadArchiveExtractedAsync { get; init; }
    internal Func<string, Task>? BeforeLoadPreparationCleanupAsync { get; init; }
    internal Func<Task>? AfterLoadPublicationValidatedAsync { get; init; }
    internal Func<Task>? BeforeAutosaveCleanupLeaseAcquisitionAsync { get; init; }
    internal Func<Task>? BeforeAutosaveDeletionAsync { get; init; }
    /// <summary>
    /// Observes the held retention lease before deletion; null leaves production behavior unchanged.
    /// </summary>
    internal Func<FileSystemManager.CanonicalWriteLease, Task>? BeforeAutosaveRetentionAsync { get; init; }
    internal Func<Task>? BeforeSaveCommitAsync { get; init; }
}

/// <summary>
/// Manages save/load with ZIP archives, autosaves, and metadata.
/// </summary>
public partial class SaveLoadService
{
    internal sealed record SaveArchiveBudget(
        long MaxEntryExpandedBytes,
        long MaxTotalExpandedBytes);

    internal sealed record SaveArchiveEntryDescriptor(
        string Path,
        bool IsDirectory,
        long Length,
        long CompressedLength);

    internal static SaveArchiveBudget TrustedArchiveBudget { get; } =
        new(
            MaxEntryExpandedBytes: 64L * 1024 * 1024,
            MaxTotalExpandedBytes: 512L * 1024 * 1024);

    private const string GameStateDirectory = "game_state";
    private const string GameStateArchivePrefix = GameStateDirectory + "/";
    private const string SoulStateArchivePath =
        "game_state/meta/soul_state.json";
    private const string SaveManifestArchivePath = "save_manifest.json";
    private const string SaveMetadataArchivePath = "save_metadata.json";
    private const string GmDaemonRuntimeStatusArchivePath = "game_state/control/gm_daemon_status.json";
    private const int SaveManifestSchemaVersion = 1;
    private const string SaveManifestHashAlgorithm = "SHA-256";

    private static readonly HashSet<string> EphemeralControlFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "game_state/control/pending_turn_snapshot.json",
        "game_state/control/validation_repair_request.json",
        "game_state/control/validation_repair_ready.json",
        GmWorkers.GmWorkerValidationRepairDelegator.LatestValidationRepairTaskPath,
        RealmSegregationAutoRollbackService.ReportPath,
        "game_state/control/terminal_protocol_failure_request.json",
        "game_state/control/life_transitions.json",
        "game_state/control/incarnation_trigger.json",
        "game_state/control/ascension.json",
        ProgressionScheduleService.ReportPath,
        "game_state/control/gm_cli_window_binding.json",
        "game_state/control/gm_bridge_status.json",
        LocalUiSessionLockService.LockPath,
        ResourceMaterializationContract.CommandPath,
        MortalWoundOpportunityAdapter.DecisionPath,
        "output/ink_feather_action_result.json",
        ExplorerLocalTurnRollbackArtifacts.Root,
        ConsoleLocalTurnRollbackArtifacts.Root
    };

    private static readonly string[] EphemeralPathPrefixes =
    {
        "game_state/control/pending_turn_snapshot/",
        LocalUiSessionLockService.LockPath + "/",
        ExplorerLocalTurnRollbackArtifacts.Root + "/",
        ConsoleLocalTurnRollbackArtifacts.Root + "/",
        QteSceneService.QteNormalizerBackupDirectory + "/",
        "worker_tasks/",
        "worker_proposals/"
    };

    private readonly FileSystemManager _fs;
    private readonly StateManager _stateManager;
    private readonly ILogger<SaveLoadService> _logger;
    private readonly SaveLoadServiceHooks? _hooks;

    private static readonly JsonSerializerOptions JsonOpts = SharedJsonOptions.PrettyCamelCaseUnsafeRelaxed;
    private static readonly JsonSerializerOptions SaveManifestJsonOptions =
        new(JsonOpts)
        {
            PropertyNameCaseInsensitive = true
        };
    private static readonly JsonSerializerOptions SaveMetadataJsonOptions =
        new()
        {
            PropertyNameCaseInsensitive = true
        };
    public SaveLoadService(FileSystemManager fs, StateManager stateManager, ILogger<SaveLoadService> logger)
        : this(fs, stateManager, logger, hooks: null)
    {
    }

    internal SaveLoadService(
        FileSystemManager fs,
        StateManager stateManager,
        ILogger<SaveLoadService> logger,
        SaveLoadServiceHooks? hooks)
    {
        _fs = fs;
        _stateManager = stateManager;
        _logger = logger;
        _hooks = hooks;
    }

    /// <summary>
    /// Prepares one complete closed archive under the caller's snapshot lease without publishing it.
    /// </summary>
    /// <param name="canonicalSnapshotLease">
    /// The active canonical lease retained throughout preparation and the later publication decision.
    /// </param>
    /// <param name="saveName">
    /// The player-visible name used in metadata and the sanitized destination filename.
    /// </param>
    /// <param name="description">
    /// The player-visible description stored unchanged in metadata.
    /// </param>
    /// <param name="saveDir">
    /// The canonical relative destination directory, defaulting to manual saves.
    /// </param>
    /// <param name="turnNumber">
    /// A positive explicit turn number, or zero to use the current aggregated state.
    /// </param>
    /// <param name="rollbackScope">The accepted turn's exact session-bound backup exclusions, if any.</param>
    /// <returns>
    /// An owned closed candidate whose caller must dispose after publication or abandonment.
    /// </returns>
    internal async Task<PreparedSaveArchive> PrepareSaveArchiveAsync(
        FileSystemManager.CanonicalWriteLease canonicalSnapshotLease,
        string saveName,
        string description,
        string saveDir = "saves/manual_saves",
        int turnNumber = 0,
        TurnAutosaveRollbackScope? rollbackScope = null)
    {
        string? stagingRoot = null;
        string? temporaryPath = null;
        FileSystemManager.RuntimeStagedFile? stagedFile = null;
        Exception? preparationFailure = null;
        try
        {
            _fs.ResolveBackupPublicationRecovery(canonicalSnapshotLease);
            var generation = _fs.ReadLocalGenerationSnapshot(canonicalSnapshotLease).Binding;
            // Rollback exclusions belong to this save producer, not to archive admission.
            if (rollbackScope != null &&
                !string.Equals(generation.Id, rollbackScope.Generation, StringComparison.Ordinal))
                throw new SessionReplacedException(
                    "Autosave rollback scope belongs to a replaced session.", rollbackScope.Generation, generation.Id);
            var rollbackPaths = rollbackScope?.BackupPaths.ToHashSet(
                OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

            if (!_fs.DirectoryExists(
                    canonicalSnapshotLease,
                    GameStateDirectory))
            {
                throw new InvalidDataException(
                    "The mandatory canonical game_state root is missing.");
            }

            var admittedSoul = rollbackScope == null &&
                _fs.UsesTrustedLocalWriter(canonicalSnapshotLease, SoulStateArchivePath)
                ? await SoulStateStreamProjection.ReadOrdinaryAsync(_fs, canonicalSnapshotLease) : null;
            var resourceAdmission = await ValidateCanonicalResourceStateForSaveAsync(
                canonicalSnapshotLease, admittedSoul,
                streamOrdinaryHistory: rollbackScope == null &&
                    _fs.UsesTrustedLocalWriter(canonicalSnapshotLease, ResourceMaterializationContract.HistoryPath),
                streamOrdinaryOwnerDocuments: rollbackScope == null);
            var skillAdmission = await ValidateCanonicalSkillMasteryForSaveAsync(canonicalSnapshotLease,
                streamOrdinary: rollbackScope == null &&
                    _fs.UsesTrustedLocalWriter(canonicalSnapshotLease, ValidationService.CanonicalActiveSkillsPath) &&
                    _fs.UsesTrustedLocalWriter(canonicalSnapshotLease, ValidationService.CanonicalSkillMasteryPath));

            var state = _stateManager.CurrentState;
            var timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            var fileName = SanitizeFileName($"{saveName}_{timestamp}.zip");
            var destinationRelativePath = Path.Combine(saveDir, fileName)
                .Replace('\\', '/');
            var destination = _fs.ResolvePath(destinationRelativePath);
            if (!_fs.UsesTrustedLocalWriter(canonicalSnapshotLease, destinationRelativePath))
                throw new InvalidOperationException("Ordinary save preparation cannot run inside an original physical publication recorder.");
            var destinationScope = new TrustedLocalFileScope([_fs.GameSessionPath]);
            if (File.Exists(destinationScope.ValidateFile(destination)))
                throw new IOException("The save destination already exists; create-only save cannot replace it.");
            stagingRoot = _fs.CreateRuntimeSaveStagingRoot();
            temporaryPath = Path.Combine(stagingRoot, "save.zip");
            stagedFile = await _fs.CreateRuntimeStagedFileAsync(temporaryPath);
            using var archiveSources = rollbackScope == null ? null :
                _fs.BeginBrowserSaveArchiveSourceRead(canonicalSnapshotLease, generation);

            using (var archive = new ZipArchive(
                       stagedFile.Stream,
                       ZipArchiveMode.Create,
                       leaveOpen: true))
            {
                var manifestEntries =
                    new List<SaveIntegrityManifestEntry>();

                // Add game_state directory
                var gameStateEntryCount = await AddDirectoryToArchive(
                    canonicalSnapshotLease,
                    archive,
                    _fs.ResolvePath(GameStateDirectory),
                    GameStateDirectory,
                    manifestEntries, rollbackPaths, archiveSources, admittedSoul);
                if (gameStateEntryCount == 0)
                {
                    throw new InvalidDataException(
                        "The mandatory canonical game_state root contains no durable state.");
                }
                if (!manifestEntries.Any(entry => entry.Path.Equals(
                        CanonicalResourceOwnerAuthorityComposer.AuthorityPath,
                        StringComparison.OrdinalIgnoreCase)))
                {
                    await AddManifestedBytesToArchiveAsync(
                        archive,
                        CanonicalResourceOwnerAuthorityComposer.AuthorityPath,
                        Encoding.UTF8.GetBytes(resourceAdmission.AuthorityJson),
                        manifestEntries);
                }
                ValidateArchivedSoulState(manifestEntries);
                if (admittedSoul != null && !manifestEntries.Any(claim =>
                    claim.Path.Equals(SoulStateArchivePath, OperatingSystem.IsWindows()
                        ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) &&
                    claim.Length == admittedSoul.Length &&
                    claim.Sha256.Equals(admittedSoul.Sha256, StringComparison.Ordinal)))
                    throw new InvalidDataException("Canonical soul admission has no matching original archive payload.");
                if (resourceAdmission.History != null && !manifestEntries.Any(claim =>
                    claim.Path.Equals(ResourceMaterializationContract.HistoryPath, OperatingSystem.IsWindows()
                        ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) &&
                    claim.Length == resourceAdmission.History.Length &&
                    claim.Sha256.Equals(resourceAdmission.History.Sha256, StringComparison.Ordinal)))
                    throw new InvalidDataException("Canonical resource history admission has no matching original archive payload.");

                if (resourceAdmission.Definitions != null)
                    RequireOptionalArchivePayload(ResourceMaterializationContract.DefinitionsPath,
                        resourceAdmission.Definitions, ResourceMaterializationContract.DefinitionsPath,
                        manifestEntries, "Canonical resource definition admission");
                if (resourceAdmission.State != null)
                    RequireOptionalArchivePayload(ResourceMaterializationContract.StatePath,
                        resourceAdmission.State, ResourceMaterializationContract.StatePath,
                        manifestEntries, "Canonical resource state admission");
                foreach (var (path, owner) in resourceAdmission.Owners)
                {
                    // The authority member is intentionally generated from the
                    // exact validated semantic equality, not copied raw.
                    if (path.Equals(CanonicalResourceOwnerAuthorityComposer.AuthorityPath, StringComparison.Ordinal))
                        continue;
                    RequireOptionalArchivePayload(path, owner.Identity, owner.SourcePath,
                        manifestEntries, "Canonical resource owner admission");
                }
                foreach (var (path, companion) in resourceAdmission.Companions)
                    RequireOptionalArchivePayload(path, companion.Identity, companion.SourcePath,
                        manifestEntries, ItemCompanionAdmissionLabel(path));

                if (skillAdmission != null)
                    RequireSkillArchivePayloads(skillAdmission, manifestEntries);

                // Add lore directory
                await AddDirectoryToArchive(
                    canonicalSnapshotLease,
                    archive,
                    _fs.ResolvePath("lore"),
                    "lore",
                    manifestEntries, rollbackPaths, archiveSources);

                // Add player-authored source layers that affect rules/world setup
                await AddDirectoryToArchive(
                    canonicalSnapshotLease,
                    archive,
                    _fs.ResolvePath("mods"),
                    "mods",
                    manifestEntries, archiveSources: archiveSources);
                await AddDirectoryToArchive(
                    canonicalSnapshotLease,
                    archive,
                    _fs.ResolvePath("world_profiles"),
                    "world_profiles",
                    manifestEntries, archiveSources: archiveSources);

                // Add stories (persistent conversation history)
                await AddDirectoryToArchive(
                    canonicalSnapshotLease,
                    archive,
                    _fs.ResolvePath("stories"),
                    "stories",
                    manifestEntries, archiveSources: archiveSources);

                // Add entity images (NPCs, items, locations, player — NOT scenes)
                var imagesPath = Path.Combine(_fs.GameSessionPath, "images");
                if (Directory.Exists(imagesPath) && !FileSystemManager.IsReparsePoint(imagesPath))
                {
                    imagesPath = _fs.ResolvePath("images");
                    foreach (var subDir in Directory.GetDirectories(imagesPath))
                    {
                        var dirName = Path.GetFileName(subDir);
                        if (dirName == "scenes") continue; // Scene images are ephemeral, skip
                        await AddDirectoryToArchive(
                            canonicalSnapshotLease,
                            archive,
                            subDir,
                            $"images/{dirName}",
                            manifestEntries, archiveSources: archiveSources);
                    }
                }

                // Add output
                await AddDirectoryToArchive(
                    canonicalSnapshotLease,
                    archive,
                    _fs.ResolvePath("output"),
                    "output",
                    manifestEntries, rollbackPaths, archiveSources);

                // Add config
                if (!_fs.UsesTrustedLocalWriter(canonicalSnapshotLease, "config.json"))
                    throw new InvalidOperationException("Ordinary configuration save requires its original local writer.");
                await AddOrdinaryFileToArchiveAsync(canonicalSnapshotLease, archive,
                    "config.json", "config.json", manifestEntries, archiveSources, optional: true);

                // Add metadata
                var metadata = new SaveMetadata
                {
                    SaveName = saveName,
                    Description = description,
                    Timestamp = DateTime.UtcNow,
                    GameVersion = _stateManager.Settings.GameVersion,
                    TurnNumber = turnNumber > 0 ? turnNumber : state.TurnNumber,
                    CurrentLocation = state.CurrentLocation,
                    WorldName = "",
                    Incarnation = state.Incarnation,
                    InkFeathers = state.InkFeathers,
                    CharacterName = state.CharacterName,
                };

                await AddManifestedMetadataAsync(archive, metadata, manifestEntries);

                var manifest = new SaveIntegrityManifest(
                    SaveManifestSchemaVersion,
                    SaveManifestHashAlgorithm,
                    manifestEntries
                        .OrderBy(
                            entry => entry.Path,
                            StringComparer.Ordinal)
                        .ToArray());
                await WriteManifestAsync(archive, manifest);
            }
            archiveSources?.Complete();
            await stagedFile.Stream.FlushAsync();
            stagedFile.Stream.Flush(flushToDisk: true);
            await stagedFile.DisposeAsync();
            stagedFile = null;
            if (_hooks?.BeforeSaveCommitAsync != null)
                await _hooks.BeforeSaveCommitAsync();
            var candidate = new PreparedSaveArchive(_fs, canonicalSnapshotLease, destinationRelativePath, stagingRoot,
                TrustedLocalFileImage.CaptureFile(new TrustedLocalFileScope([stagingRoot]), temporaryPath), generation);
            stagingRoot = null;
            temporaryPath = null;
            return candidate;
        }
        catch (Exception ex)
        {
            preparationFailure = ex;
            throw;
        }
        finally
        {
            await ReleaseFailedSavePreparationAsync(stagedFile, stagingRoot, preparationFailure);
        }
    }

    /// <summary>
    /// Loads through the portable typed operation and reports only whether replacement committed.
    /// Player-facing callers must use <see cref="LoadGameWithOutcomeAsync"/> instead.
    /// </summary>
    /// <param name="saveFilePath">
    /// The selected archive's absolute path or canonical session-relative path.
    /// </param>
    /// <returns>
    /// True only for a confirmed commit, including a commit whose follow-up blocks continuation.
    /// False combines admission refusal, confirmed rollback and unresolved uncertainty; it is not
    /// permission to retry. This compatibility result does not establish safe continuation.
    /// </returns>
    public async Task<bool> LoadGameAsync(string saveFilePath) =>
        (await LoadGameWithOutcomeAsync(saveFilePath)).Disposition == LoadReplacementDisposition.Committed;

    /// <summary>
    /// Lists readable save metadata while holding one ordinary canonical lease.
    /// </summary>
    /// <param name="saveDir">
    /// The session-relative save directory; defaults to manual saves.
    /// </param>
    /// <returns>
    /// Valid bounded archives ordered by descending metadata timestamp.
    /// </returns>
    public async Task<List<SaveInfo>> GetAvailableSavesAsync(string saveDir = "saves/manual_saves",
        CancellationToken cancellationToken = default)
    {
        await using var lease = await _fs.AcquireCanonicalWriteLeaseAsync(cancellationToken: cancellationToken);
        return await GetAvailableSavesAsync(lease, saveDir, cancellationToken);
    }

    /// <summary>
    /// Reads metadata on the caller's existing lease without loading complete ZIP images into memory.
    /// </summary>
    /// <param name="lease">
    /// The active lease held across listing and stream completion.
    /// </param>
    /// <param name="saveDir">
    /// The session-relative directory containing save archives.
    /// </param>
    /// <returns>
    /// Successfully validated metadata and opened file lengths, ordered by descending timestamp.
    /// </returns>
    internal async Task<List<SaveInfo>> GetAvailableSavesAsync(FileSystemManager.CanonicalWriteLease lease,
        string saveDir = "saves/manual_saves", CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _fs.ResolveBackupPublicationRecovery(lease);
        var saves = new List<SaveInfo>();
        var fullDir = _fs.ResolvePath(saveDir);
        var ordinary = _fs.UsesTrustedLocalWriter(lease, saveDir);
        if (ordinary) new TrustedLocalFileScope([_fs.GameSessionPath]).ValidateDirectory(fullDir);

        if (!Directory.Exists(fullDir))
            return saves;

        var selected = ordinary
            ? _fs.EnumerateCanonicalLocalDirectoryFiles(lease, saveDir, "*.zip")
                .Select(path => (FullPath: _fs.ResolvePath(path), RelativePath: path)).ToArray()
            : Directory.GetFiles(fullDir, "*.zip")
                .Select(path => (FullPath: path, RelativePath: Path.GetRelativePath(_fs.GameSessionPath, path).Replace('\\', '/'))).ToArray();
        foreach (var (saveFile, relativePath) in selected)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var info = ordinary
                    ? await ReadOrdinarySaveMetadataAsync(lease, relativePath, cancellationToken)
                    : await ReadOriginalSaveMetadataAsync(lease, saveFile, cancellationToken);
                if (info?.Metadata == null)
                    continue;

                saves.Add(info);
            }
            catch (Exception ex) when (ex is not OperationCanceledException && ex is not CoordinatedStatePublicationUncertainException && ex is not SessionReplacedException)
            {
                _logger.LogWarning(ex, "Повреждённое сохранение: {File}", Path.GetFileName(saveFile));
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        _fs.ResolveBackupPublicationRecovery(lease);
        return saves.OrderByDescending(s => s.Metadata?.Timestamp).ToList();
    }

    /// <summary>
    /// Retries only transient open failures and completes a validated ordinary archive stream.
    /// </summary>
    /// <param name="lease">
    /// The lease retained by the enclosing listing operation.
    /// </param>
    /// <param name="relativePath">
    /// The session-relative ZIP path.
    /// </param>
    /// <returns>
    /// Its metadata and opened length, or null when the validated file is absent.
    /// </returns>
    private async Task<SaveInfo?> ReadOrdinarySaveMetadataAsync(FileSystemManager.CanonicalWriteLease lease, string relativePath,
        CancellationToken cancellationToken)
    {
        // The lower-level original stream owns the verified constructor wait.
        // Do not classify an exception from the opened callback or later
        // validation as permission to acquire and process the same source again.
        var openedFile = await _fs.OpenOrdinaryReadFileAsync(lease, relativePath, cancellationToken, waitForExactSharing: true);
        if (openedFile == null) return null;
        await using (openedFile)
        {
            try
            {
                var metadata = await ReadSaveMetadataStreamAsync(openedFile.Stream, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                openedFile.Complete();
                return new SaveInfo { FileName = _fs.ResolvePath(relativePath), Metadata = metadata, FileSize = openedFile.Length };
            }
            catch { openedFile.Abandon(); throw; }
        }
    }

    /// <summary>
    /// Retains original physical read authority for explicit original transaction callers.
    /// </summary>
    /// <param name="saveFile">
    /// The original route's exact archive path.
    /// </param>
    /// <returns>
    /// Its metadata and opened length, or null for absence.
    /// </returns>
    private async Task<SaveInfo?> ReadOriginalSaveMetadataAsync(FileSystemManager.CanonicalWriteLease lease, string saveFile,
        CancellationToken cancellationToken)
    {
        var openedFile = await _fs.OpenExactPhysicalReadFileAsync(saveFile, "Save metadata archive", lease, cancellationToken);

        if (openedFile == null) return null;
        await using (openedFile)
        {
            try
            {
                var metadata = await ReadSaveMetadataStreamAsync(openedFile.Stream, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                var length = openedFile.Stream.Length;
                openedFile.Complete();
                return new SaveInfo { FileName = saveFile, Metadata = metadata, FileSize = length };
            }
            catch
            {
                openedFile.Abandon();
                throw;
            }
        }
    }

    /// <summary>
    /// Validates raw ZIP structure and remaining semantic budgets before streaming the metadata entry.
    /// </summary>
    /// <param name="stream">
    /// The readable seekable archive stream, retained by its owning read wrapper.
    /// </param>
    /// <returns>
    /// The decoded metadata, or null when the archive has no metadata entry.
    /// </returns>
    private static async Task<SaveMetadata?> ReadSaveMetadataStreamAsync(Stream stream, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateTrustedArchiveBeforeMaterialization(stream);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        ValidateTrustedArchiveBudget(archive);
        cancellationToken.ThrowIfCancellationRequested();
        var entry = archive.GetEntry(SaveMetadataArchivePath);
        if (entry == null) return null;
        await using var input = entry.Open();
        using var exact = new ZipEntryExactReadStream(input, entry.Length, entry.Crc32, "Save metadata");
        var metadata = await JsonSerializer.DeserializeAsync<SaveMetadata>(exact, SaveMetadataJsonOptions, cancellationToken);
        await exact.CompleteAsync(cancellationToken);
        return metadata;
    }

    private async Task<int> AddDirectoryToArchive(
        FileSystemManager.CanonicalWriteLease canonicalSnapshotLease,
        ZipArchive archive,
        string sourceDir,
        string entryPrefix,
        List<SaveIntegrityManifestEntry> manifestEntries,
        IReadOnlySet<string>? excludedRollbackPaths = null,
        FileSystemManager.SaveArchiveSourceReadScope? archiveSources = null,
        SoulStateStreamProjection.Result? admittedSoul = null)
    {
        if (!Directory.Exists(sourceDir) || FileSystemManager.IsReparsePoint(sourceDir))
            return 0;

        var archivedFileCount = 0;
        foreach (var file in FileSystemManager.EnumerateFilesWithoutFollowingReparsePoints(sourceDir, "*"))
        {
            var relativePath = Path.GetRelativePath(sourceDir, file);
            var entryPath = NormalizeHostArchiveSeparators(Path.Combine(entryPrefix, relativePath));
            if (IsEphemeralArchivePath(entryPath) || IsRuntimeOnlyArchivePath(entryPath) ||
                IsLiveTurnRecoverySaveSource(entryPrefix, entryPath) || LinuxDaemonInstanceGuard.IsLocalStatusPath(entryPath) ||
                entryPath.Equals(
                    CanonicalResourceOwnerAuthorityComposer.AuthorityPath,
                    StringComparison.OrdinalIgnoreCase))
                continue;

            var canonicalRelativePath = FileSystemManager.GetLocalRelativePath(
                _fs.GameSessionPath, file, OperatingSystem.IsWindows());
            if (excludedRollbackPaths?.Contains(canonicalRelativePath) == true) continue;
            var isSoulState = entryPath.Equals(SoulStateArchivePath, StringComparison.OrdinalIgnoreCase);
            var useAdmittedSoul = admittedSoul != null &&
                entryPath.Equals(SoulStateArchivePath, OperatingSystem.IsWindows()
                    ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
            if ((!isSoulState || useAdmittedSoul) &&
                _fs.UsesTrustedLocalWriter(canonicalSnapshotLease, canonicalRelativePath))
            {
                await AddOrdinaryFileToArchiveAsync(
                    canonicalSnapshotLease, archive, canonicalRelativePath, entryPath, manifestEntries, archiveSources);
                if (useAdmittedSoul && (manifestEntries[^1].Length != admittedSoul!.Length ||
                    !manifestEntries[^1].Sha256.Equals(admittedSoul.Sha256, StringComparison.Ordinal)))
                    throw new InvalidDataException("Canonical soul state changed between authority admission and archive copy.");
            }
            else
            {
                // Soul validation consumes a whole JSON document. Any explicitly
                // original physical route must retain its original owner/reader.
                var content = await _fs.ReadFileBytesAsync(canonicalSnapshotLease, canonicalRelativePath);
                if (content == null)
                    throw new FileNotFoundException(
                        "Canonical save-snapshot file disappeared before verified read.", file);
                if (isSoulState)
                    ValidateSoulStateBytes(content);
                await AddManifestedBytesToArchiveAsync(archive, entryPath, content, manifestEntries);
            }
            archivedFileCount++;
        }

        return archivedFileCount;
    }

    private async Task AddOrdinaryFileToArchiveAsync(
        FileSystemManager.CanonicalWriteLease canonicalSnapshotLease,
        ZipArchive archive,
        string canonicalRelativePath,
        string entryPath,
        List<SaveIntegrityManifestEntry> manifestEntries,
        FileSystemManager.SaveArchiveSourceReadScope? archiveSources, bool optional = false)
    {
        var normalizedPath = RequireUnclaimedArchivePath(entryPath, manifestEntries);
        await using var source = archiveSources != null
            ? await archiveSources.OpenAsync(canonicalRelativePath)
            : await _fs.OpenOrdinaryReadFileAsync(
                canonicalSnapshotLease,canonicalRelativePath,retryTransientOpen:true,waitForExactSharing:true);
        if (source == null)
        {
            archiveSources?.RequireCurrent();
            if (optional) return;
            throw new FileNotFoundException(
                "Canonical save-snapshot file disappeared before verified read.", canonicalRelativePath);
        }
        try
        {
            archiveSources?.RequireCurrent();
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = ArrayPool<byte>.Shared.Rent(TrustedLocalFileImage.CopyBufferSize);
            long count = 0;
            try
            {
                var entry = archive.CreateEntry(normalizedPath);
                await using var target = entry.Open();
                int read;
                while ((read = await source.Stream.ReadAsync(buffer.AsMemory(0, TrustedLocalFileImage.CopyBufferSize))) != 0)
                {
                    if (read > source.Length - count)
                        throw new InvalidDataException($"Save payload '{normalizedPath}' exceeded its opened length.");
                    await target.WriteAsync(buffer.AsMemory(0, read));
                    hash.AppendData(buffer, 0, read);
                    count += read;
                }

                if (count != source.Length)
                    throw new InvalidDataException($"Save payload '{normalizedPath}' did not match its opened length.");
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
            }
            source.Complete();
            archiveSources?.RequireCurrent();
            manifestEntries.Add(new(normalizedPath, count, Convert.ToHexString(hash.GetHashAndReset())));
        }
        catch
        {
            source.Abandon();
            throw;
        }
    }

    private static async Task AddBytesToArchiveAsync(
        ZipArchive archive,
        string entryPath,
        byte[] content)
    {
        var entry = archive.CreateEntry(entryPath);
        await using var stream = entry.Open();
        await stream.WriteAsync(content);
    }

    private static async Task AddManifestedBytesToArchiveAsync(
        ZipArchive archive,
        string entryPath,
        byte[] content,
        List<SaveIntegrityManifestEntry> manifestEntries)
    {
        var normalizedPath = RequireUnclaimedArchivePath(entryPath, manifestEntries);
        await AddBytesToArchiveAsync(
            archive,
            normalizedPath,
            content);
        manifestEntries.Add(
            new SaveIntegrityManifestEntry(
                normalizedPath,
                content.LongLength,
                Convert.ToHexString(SHA256.HashData(content))));
    }

    private static string RequireUnclaimedArchivePath(string entryPath, List<SaveIntegrityManifestEntry> manifestEntries)
    {
        var normalizedPath = NormalizeHostArchiveSeparators(entryPath);
        // Arbitrary Linux payloads retain native identity, while fixed whole-file
        // authorities must remain unambiguous under the loader's declared mapping.
        var nameComparison = OperatingSystem.IsLinux() && !FixedLoadStatePaths.ContainsKey(normalizedPath)
            ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        if (manifestEntries.Any(entry =>
                entry.Path.Equals(
                    normalizedPath,
                    nameComparison)))
        {
            throw new InvalidDataException(
                $"Save payload contains duplicate archive path '{normalizedPath}'.");
        }

        return normalizedPath;
    }

    // Compression ratio is not validity: an ordinary Save can legitimately
    // compress beyond 200:1. Load still checks exact expanded lengths and
    // manifest hashes before publication.
    internal static void ValidateTrustedArchiveBudget(
        IEnumerable<SaveArchiveEntryDescriptor> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        long totalExpandedBytes = 0;
        foreach (var entry in entries)
            ValidateTrustedArchiveEntryBudget(entry, ref totalExpandedBytes);
    }

    // The metadata inventory is checked against structural ZIP framing, not
    // an artificial total count or name-byte quota. The remaining expanded
    // payload budget is transitional until the actual consuming semantic
    // readers are made stream-safe (#1597).
    private static void ValidateTrustedArchiveEntryBudget(
        SaveArchiveEntryDescriptor entry, ref long totalExpandedBytes)
    {
        var budget = TrustedArchiveBudget;
        if (string.IsNullOrEmpty(entry.Path) ||
            entry.Path.Contains(':'))
        {
            throw new InvalidDataException(
                "Save archive contains an empty path or alternate-data-stream syntax.");
        }

        if (entry.Length < 0 || entry.CompressedLength < 0)
        {
            throw new InvalidDataException(
                $"Save archive entry '{entry.Path}' has a negative length.");
        }

        if (entry.IsDirectory)
        {
            if (entry.Length != 0)
            {
                throw new InvalidDataException(
                    $"Save archive directory '{entry.Path}' contains payload bytes.");
            }

            return;
        }

        var normalizedPath = NormalizeHostArchiveSeparators(entry.Path);
        // Save, detached extraction and staged publication stream passive binary lore,
        // writer-named story JSONL and the exact durable Mortal receipt history.
        // The semantic soul and resource history have their own complete
        // source-owned streamed admission. Keep the existing generic budget
        // for other semantic documents and unqualified paths.
        long expandedLimit = budget.MaxEntryExpandedBytes;
        var streamedMember = normalizedPath.Equals(SaveManifestArchivePath, StringComparison.OrdinalIgnoreCase) ||
            normalizedPath.Equals(SoulStateArchivePath, StringComparison.OrdinalIgnoreCase) ||
            normalizedPath.Equals(ResourceMaterializationContract.HistoryPath, StringComparison.OrdinalIgnoreCase) ||
            normalizedPath.Equals(ResourceMaterializationContract.DefinitionsPath, StringComparison.OrdinalIgnoreCase) ||
            normalizedPath.Equals(ResourceMaterializationContract.StatePath, StringComparison.OrdinalIgnoreCase) ||
            normalizedPath.Equals(ValidationService.CanonicalActiveSkillsPath, StringComparison.OrdinalIgnoreCase) ||
            normalizedPath.Equals(ValidationService.CanonicalSkillMasteryPath, StringComparison.OrdinalIgnoreCase) ||
            CanonicalResourceOwnerAuthorityComposer.SourceAuthorityPaths.Contains(normalizedPath, StringComparer.OrdinalIgnoreCase) ||
            normalizedPath.Equals(CanonicalResourceOwnerAuthorityComposer.AuthorityPath, StringComparison.OrdinalIgnoreCase) ||
            normalizedPath.Equals("config.json", StringComparison.OrdinalIgnoreCase) ||
            normalizedPath.Equals(SaveMetadataArchivePath, StringComparison.Ordinal) ||
            IsPassiveLoreBinaryArchiveMember(normalizedPath) ||
            IsCanonicalStoryArchiveMember(normalizedPath) ||
            normalizedPath.Equals(MortalLivingWorldSource.HistoryPath, StringComparison.Ordinal);
        if (entry.Length > expandedLimit && !streamedMember)
        {
            throw new InvalidDataException(
                $"Save archive entry '{entry.Path}' exceeds its trusted expanded-size budget.");
        }

        // These payloads are streamed through Save, extraction and staged
        // publication, and are not decoded by the Load profile. The total
        // here protects only the remaining unqualified durable namespace.
        if (!streamedMember && !normalizedPath.Equals(
                SaveManifestArchivePath,
                StringComparison.OrdinalIgnoreCase) &&
            !IsEphemeralArchivePath(normalizedPath))
        {
            if (entry.Length > budget.MaxTotalExpandedBytes - totalExpandedBytes)
            {
                throw new InvalidDataException(
                    "Save archive exceeds the trusted aggregate durable expanded-size budget.");
            }
            totalExpandedBytes += entry.Length;
        }
    }

    private static bool IsCanonicalStoryArchiveMember(string path)
    {
        if (path is "stories/chaos_sea.jsonl" or "stories/shining_abode.jsonl")
            return true;

        const string prefix = "stories/mortal_life_";
        const string suffix = ".jsonl";
        if (path.Length <= prefix.Length + suffix.Length ||
            !path.StartsWith(prefix, StringComparison.Ordinal) ||
            !path.EndsWith(suffix, StringComparison.Ordinal))
            return false;

        var digits = path.AsSpan(prefix.Length, path.Length - prefix.Length - suffix.Length);
        foreach (var digit in digits)
            if (digit is < '0' or > '9') return false;
        return digits[0] != '0' &&
            int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var incarnation) &&
            incarnation > 0;
    }

    internal static bool IsOpaqueLoreBinary(string path)
    {
        const string prefix = "lore/";
        const string suffix = ".bin";
        return path.Length > prefix.Length + suffix.Length &&
            path.StartsWith(prefix, StringComparison.Ordinal) &&
            path.EndsWith(suffix, StringComparison.Ordinal) &&
            path.AsSpan(prefix.Length).IndexOfAny('/', '\\') < 0;
    }

    // Archive transport can stream the ordinary passive binary lore class at
    // any canonical nesting depth. Unlike the turn/snapshot contract above,
    // this grants no special authority to original/candidate turn data. The
    // ordinary Load profile, state refresh and generic JSON validation do not
    // materialize these .bin members. Retain the old exact top-level class;
    // require canonical lexical components for the newly admitted nested ones.
    private static bool IsPassiveLoreBinaryArchiveMember(string path)
    {
        if (IsOpaqueLoreBinary(path)) return true;
        const string prefix = "lore/";
        const string suffix = ".bin";
        if (!path.StartsWith(prefix, StringComparison.Ordinal) ||
            !path.EndsWith(suffix, StringComparison.Ordinal))
            return false;

        var remaining = path.AsSpan(prefix.Length);
        if (remaining.IndexOf('\\') >= 0) return false;
        while (true)
        {
            var separator = remaining.IndexOf('/');
            var component = separator < 0 ? remaining : remaining[..separator];
            if (component.IsEmpty || component.SequenceEqual(".") ||
                component.SequenceEqual("..") || component.Length != component.Trim().Length)
                return false;
            if (separator < 0) return component.Length > suffix.Length;
            remaining = remaining[(separator + 1)..];
        }
    }

    internal static void ValidateTrustedArchiveBeforeMaterialization(
        Stream archiveStream)
    {
        ArgumentNullException.ThrowIfNull(archiveStream);
        if (!archiveStream.CanRead ||
            !archiveStream.CanSeek)
        {
            throw new InvalidDataException(
                "Save archive preflight requires a seekable readable stream.");
        }

        const uint endOfCentralDirectorySignature =
            0x06054b50;
        const uint centralDirectoryHeaderSignature =
            0x02014b50;
        const int endOfCentralDirectoryLength = 22;
        const int maximumZipCommentLength = ushort.MaxValue;
        const int centralDirectoryHeaderLength = 46;
        const ushort utf8NameFlag = 0x0800;
        var originalPosition = archiveStream.Position;
        try
        {
            var archiveLength = archiveStream.Length;
            if (archiveLength <
                endOfCentralDirectoryLength)
            {
                throw new InvalidDataException(
                    "Save archive is missing its end-of-central-directory record.");
            }

            var tailLength = checked((int)Math.Min(
                archiveLength,
                endOfCentralDirectoryLength +
                maximumZipCommentLength));
            var tail = new byte[tailLength];
            archiveStream.Position =
                archiveLength - tailLength;
            archiveStream.ReadExactly(tail);

            var endRecordOffset = -1;
            for (var offset =
                     tailLength -
                     endOfCentralDirectoryLength;
                 offset >= 0;
                 offset--)
            {
                var candidate = tail.AsSpan(offset);
                if (BinaryPrimitives
                        .ReadUInt32LittleEndian(candidate) !=
                    endOfCentralDirectorySignature)
                {
                    continue;
                }

                var commentLength = BinaryPrimitives
                    .ReadUInt16LittleEndian(
                        candidate.Slice(20, 2));
                if (offset +
                    endOfCentralDirectoryLength +
                    commentLength ==
                    tailLength)
                {
                    endRecordOffset = offset;
                    break;
                }
            }

            if (endRecordOffset < 0)
            {
                throw new InvalidDataException(
                    "Save archive has no bounded end-of-central-directory record.");
            }

            var endRecord =
                tail.AsSpan(
                    endRecordOffset,
                    endOfCentralDirectoryLength);
            var absoluteEndRecordOffset =
                checked(archiveLength - tailLength + endRecordOffset);
            var directory = ReadCentralDirectoryEnvelope(archiveStream, endRecord,
                tail.AsSpan(0, endRecordOffset), absoluteEndRecordOffset);
            var totalEntryCount = directory.EntryCount;
            var centralDirectorySize = directory.Size;
            var centralDirectoryOffset = directory.Offset;
            // Check actual seekable extent before arithmetic or the header
            // loop. The minimum record width structurally bounds count.
            if (centralDirectoryOffset > directory.EndRecordOffset ||
                centralDirectorySize > directory.EndRecordOffset - centralDirectoryOffset ||
                totalEntryCount > centralDirectorySize / centralDirectoryHeaderLength)
            {
                throw new InvalidDataException(
                    "Save archive central-directory bounds are invalid.");
            }
            var centralDirectoryEnd = centralDirectoryOffset + centralDirectorySize;

            archiveStream.Position =
                centralDirectoryOffset;
            long consumedCentralDirectoryBytes = 0;
            long totalExpandedBytes = 0;
            var header =
                new byte[centralDirectoryHeaderLength];
            var strictUtf8 =
                new UTF8Encoding(
                    encoderShouldEmitUTF8Identifier: false,
                    throwOnInvalidBytes: true);
            for (long index = 0;
                 index < totalEntryCount;
                 index++)
            {
                if (centralDirectoryHeaderLength >
                    centralDirectorySize - consumedCentralDirectoryBytes)
                {
                    throw new InvalidDataException(
                        "Save archive central directory ended before its declared entry count.");
                }

                archiveStream.ReadExactly(header);
                var headerSpan = header.AsSpan();
                if (BinaryPrimitives
                        .ReadUInt32LittleEndian(headerSpan) !=
                    centralDirectoryHeaderSignature)
                {
                    throw new InvalidDataException(
                        "Save archive central directory contains an invalid entry header.");
                }

                var flags = BinaryPrimitives
                    .ReadUInt16LittleEndian(
                        headerSpan.Slice(8, 2));
                var compressedLength = BinaryPrimitives
                    .ReadUInt32LittleEndian(
                        headerSpan.Slice(20, 4));
                var expandedLength = BinaryPrimitives
                    .ReadUInt32LittleEndian(
                        headerSpan.Slice(24, 4));
                var nameLength = BinaryPrimitives
                    .ReadUInt16LittleEndian(
                        headerSpan.Slice(28, 2));
                var extraLength = BinaryPrimitives
                    .ReadUInt16LittleEndian(
                        headerSpan.Slice(30, 2));
                var commentLength = BinaryPrimitives
                    .ReadUInt16LittleEndian(
                        headerSpan.Slice(32, 2));
                var entryDisk = BinaryPrimitives
                    .ReadUInt16LittleEndian(
                        headerSpan.Slice(34, 2));
                var localHeaderOffset = BinaryPrimitives
                    .ReadUInt32LittleEndian(
                        headerSpan.Slice(42, 4));
                var recordLength = checked(
                    (long)centralDirectoryHeaderLength +
                    nameLength +
                    extraLength +
                    commentLength);
                if (recordLength >
                    centralDirectorySize - consumedCentralDirectoryBytes)
                {
                    throw new InvalidDataException(
                        "Save archive central-directory entry exceeds its declared bounds.");
                }

                var nameBytes = new byte[nameLength];
                archiveStream.ReadExactly(nameBytes);
                string path;
                try
                {
                    path = (flags & utf8NameFlag) != 0
                        ? strictUtf8.GetString(nameBytes)
                        : Encoding.UTF8.GetString(nameBytes);
                }
                catch (DecoderFallbackException ex)
                {
                    throw new InvalidDataException(
                        "Save archive entry name is not valid UTF-8.",
                        ex);
                }

                var resolved = ReadCentralEntryEnvelope(archiveStream,
                    extraLength, expandedLength, compressedLength, localHeaderOffset, entryDisk);
                archiveStream.Seek(commentLength, SeekOrigin.Current);
                consumedCentralDirectoryBytes += recordLength;
                ValidateRawLocalEntryBounds(archiveStream, resolved, centralDirectoryOffset,
                    tail, archiveLength - tailLength);
                ValidateTrustedArchiveEntryBudget(
                    new SaveArchiveEntryDescriptor(
                        path,
                        IsArchiveDirectoryPath(path),
                        resolved.ExpandedLength,
                        resolved.CompressedLength), ref totalExpandedBytes);
            }

            // A declared count must consume exactly its central directory.
            // ZIP permits one optional digital-signature record after the
            // entries. Validate its framing only; it does not authenticate
            // our save or grant permission. Arbitrary remaining bytes (e.g.
            // an extra central file header when count is understated) refuse.
            var remaining = centralDirectorySize - consumedCentralDirectoryBytes;
            if (remaining != 0)
            {
                const int signatureHeaderLength = 6;
                const uint centralDirectorySignature = 0x05054b50;
                if (remaining < signatureHeaderLength)
                    throw new InvalidDataException("Save archive central-directory remainder is invalid.");
                Span<byte> signature = stackalloc byte[signatureHeaderLength];
                archiveStream.ReadExactly(signature);
                if (BinaryPrimitives.ReadUInt32LittleEndian(signature) != centralDirectorySignature ||
                    signatureHeaderLength + BinaryPrimitives.ReadUInt16LittleEndian(signature[4..]) != remaining)
                    throw new InvalidDataException("Save archive central-directory remainder is invalid.");
                archiveStream.Seek(remaining - signatureHeaderLength, SeekOrigin.Current);
            }
            if (archiveStream.Position != centralDirectoryEnd)
                throw new InvalidDataException("Save archive central-directory position is inconsistent.");
        }
        finally
        {
            archiveStream.Position =
                originalPosition;
        }
    }

    private static bool TryResolveArchiveEntryTargetPath(string sessionRoot, string archiveEntryPath, out string targetPath)
    {
        targetPath = string.Empty;
        if (string.IsNullOrWhiteSpace(archiveEntryPath) ||
            archiveEntryPath.Contains(':'))
            return false;

        var normalizedRelativePath = NormalizeHostArchiveSeparators(archiveEntryPath)
            .Replace('/', Path.DirectorySeparatorChar);

        if (Path.IsPathRooted(normalizedRelativePath))
            return false;

        var rootFullPath = Path.GetFullPath(sessionRoot);
        var candidateFullPath = Path.GetFullPath(Path.Combine(rootFullPath, normalizedRelativePath));
        var rootPrefix = rootFullPath.EndsWith(Path.DirectorySeparatorChar)
            ? rootFullPath
            : rootFullPath + Path.DirectorySeparatorChar;

        if (!candidateFullPath.StartsWith(rootPrefix, OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            return false;

        targetPath = candidateFullPath;
        return true;
    }

    /// <summary>
    /// Validates original archive schema, inventory and hashes before portable fixed-path materialization.
    /// </summary>
    /// <param name="archive">
    /// The admitted original ZIP, whose entry keys and payload bytes remain unchanged during validation.
    /// </param>
    /// <param name="stagingSessionRoot">
    /// The owned future extraction root used only for normalized path admission.
    /// </param>
    /// <param name="preserveNativePayloadNames">
    /// Enables distinct original Linux payload names for typed load while retaining the original public reader contract.
    /// </param>
    /// <returns>
    /// Original canonical soul data and soul/history fingerprints, only after each
    /// original durable payload has a unique validated manifest claim when a manifest exists.
    /// </returns>
    private static async Task<ArchiveSemanticAdmission> ValidateArchiveStructureAsync(
        ZipArchive archive,
        string stagingSessionRoot,
        bool preserveNativePayloadNames = false)
    {
        ValidateTrustedArchiveBudget(archive);

        var originalNameComparer = preserveNativePayloadNames && OperatingSystem.IsLinux()
            ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;
        var payloadEntries =
            new Dictionary<string, ZipArchiveEntry>(originalNameComparer);
        foreach (var entry in archive.Entries)
        {
            if (IsArchiveDirectoryPath(entry.FullName))
                continue;

            var normalizedPath = NormalizeArchiveEntryPath(
                stagingSessionRoot,
                entry.FullName);
            if (!payloadEntries.TryAdd(normalizedPath, entry))
            {
                throw new InvalidDataException(
                    $"Save archive contains duplicate normalized path '{normalizedPath}'.");
            }
        }

        if (payloadEntries.Keys.Count(path => path.Equals(SaveManifestArchivePath, StringComparison.OrdinalIgnoreCase)) > 1)
            throw new InvalidDataException("Save archive contains duplicate integrity manifests.");

        var soulStateEntry = FindOriginalArchiveEntry(payloadEntries, SoulStateArchivePath);
        if (soulStateEntry == null)
        {
            throw new InvalidDataException(
                $"Save archive is missing mandatory canonical state '{SoulStateArchivePath}'.");
        }

        var soulProjection = await ValidateSoulStateEntryAsync(soulStateEntry);
        var resourceIdentities = await ValidateArchivedResourceStateAsync(payloadEntries, soulProjection);
        var skills = await ValidateArchivedSkillMasteryAsync(payloadEntries);
        var admitted = new ArchiveSemanticAdmission(soulProjection, resourceIdentities.History, skills,
            resourceIdentities.Companions, resourceIdentities.Definitions, resourceIdentities.State, resourceIdentities.Owners, null);
        var configEntry = FindOriginalArchiveEntry(payloadEntries, "config.json");
        var manifestEntry = FindOriginalArchiveEntry(payloadEntries, SaveManifestArchivePath);
        if (manifestEntry == null)
        {
            var config = configEntry == null ? null : new ArchiveMemberIdentity(configEntry.Length,
                await ComputeArchiveEntrySha256Async(configEntry, configEntry.Length));
            return admitted with { Configuration = config };
        }

        var expectedEntries =
            new Dictionary<string, SaveIntegrityManifestEntry>(originalNameComparer);
        ReadManifestRows(manifestEntry, manifestPayload =>
        {
            var normalizedPath = NormalizeArchiveEntryPath(
                stagingSessionRoot,
                manifestPayload.Path);
            if (normalizedPath.Equals(
                    SaveManifestArchivePath,
                    StringComparison.OrdinalIgnoreCase) ||
                IsEphemeralArchivePath(normalizedPath) ||
                manifestPayload.Length < 0 ||
                !IsSha256(manifestPayload.Sha256) ||
                !expectedEntries.TryAdd(
                    normalizedPath,
                    manifestPayload with { Path = normalizedPath }))
            {
                throw new InvalidDataException(
                    $"Save integrity manifest contains invalid or duplicate entry '{manifestPayload.Path}'.");
            }
        });

        var durablePayloadEntries = payloadEntries
            .Where(pair =>
                !pair.Key.Equals(
                    SaveManifestArchivePath,
                    StringComparison.OrdinalIgnoreCase) &&
                !IsEphemeralArchivePath(pair.Key))
            .ToDictionary(
                pair => pair.Key,
                pair => pair.Value,
                originalNameComparer);
        if (expectedEntries.Count != durablePayloadEntries.Count)
        {
            throw new InvalidDataException(
                "Save integrity manifest does not cover every archive payload.");
        }

        var claimedPayloads = new HashSet<ZipArchiveEntry>(ReferenceEqualityComparer.Instance);
        ArchiveMemberIdentity? configuration = null;
        foreach (var (path, expected) in expectedEntries)
        {
            var actualEntry = FindOriginalArchiveEntry(durablePayloadEntries, path);
            if (actualEntry == null || actualEntry.Length != expected.Length)
            {
                throw new InvalidDataException(
                    $"Save payload '{path}' does not match its manifested length.");
            }

            if (!claimedPayloads.Add(actualEntry))
                throw new InvalidDataException("Save integrity manifest claims one original payload more than once.");

            var digest = await ComputeArchiveEntrySha256Async(
                actualEntry,
                expected.Length);
            if (!digest.Equals(
                    expected.Sha256,
                    StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException(
                    $"Save payload '{path}' does not match its manifested SHA-256 digest.");
            }
            if (ReferenceEquals(actualEntry, configEntry))
                configuration = new(actualEntry.Length, digest);
        }
        if ((configEntry != null) != (configuration != null))
            throw new InvalidDataException("The original configuration is not covered by the validated manifest.");
        return admitted with { Configuration = configuration };
    }

    private static void ValidateTrustedArchiveBudget(
        ZipArchive archive)
    {
        ValidateTrustedArchiveBudget(
            archive.Entries.Select(entry =>
                new SaveArchiveEntryDescriptor(
                    entry.FullName,
                    IsArchiveDirectoryPath(entry.FullName),
                    entry.Length,
                    entry.CompressedLength)));
    }

    private static string NormalizeArchiveEntryPath(
        string stagingSessionRoot,
        string archiveEntryPath)
    {
        if (!TryResolveArchiveEntryTargetPath(
                stagingSessionRoot,
                archiveEntryPath,
                out var targetPath))
        {
            throw new InvalidDataException(
                $"Save archive entry escapes the session sandbox: {archiveEntryPath}");
        }

        return NormalizeHostArchiveSeparators(Path.GetRelativePath(stagingSessionRoot, targetPath));
    }

    // ZIP hierarchy uses '/', while a Linux backslash remains part of the exact
    // payload name. Windows retains its existing alternate-separator semantics.
    private static string NormalizeHostArchiveSeparators(string path) =>
        OperatingSystem.IsWindows() ? path.Replace('\\', '/') : path;

    private static bool IsArchiveDirectoryPath(string path) =>
        path.EndsWith('/') || (OperatingSystem.IsWindows() && path.EndsWith('\\'));

    private static async Task<SoulStateStreamProjection.Result> ValidateSoulStateEntryAsync(
        ZipArchiveEntry soulStateEntry)
    {
        await using var input = soulStateEntry.Open();
        using var exact = new ZipEntryExactReadStream(input, soulStateEntry.Length,
            soulStateEntry.Crc32, "Canonical soul state");
        var result = SoulStateStreamProjection.Read(exact, soulStateEntry.Length);
        await exact.CompleteAsync(CancellationToken.None);
        return result;
    }

    private sealed record ArchiveMemberIdentity(long Length, string Sha256);
    private sealed record ArchiveSemanticAdmission(SoulStateStreamProjection.Result Soul,
        ArchiveMemberIdentity History, SkillArchiveAdmission Skills,
        IReadOnlyDictionary<string, ArchiveMemberIdentity?> Companions,
        ArchiveMemberIdentity Definitions, ArchiveMemberIdentity State,
        IReadOnlyDictionary<string, ArchiveMemberIdentity?> Owners, ArchiveMemberIdentity? Configuration);
    private sealed record OptionalSaveMemberAdmission(ArchiveMemberIdentity? Identity, string? SourcePath);
    private sealed record SaveResourceAdmission(string AuthorityJson, ArchiveMemberIdentity? History,
        IReadOnlyDictionary<string, OptionalSaveMemberAdmission> Companions,
        ArchiveMemberIdentity? Definitions, ArchiveMemberIdentity? State,
        IReadOnlyDictionary<string, OptionalSaveMemberAdmission> Owners);
    private sealed record ResourceArchiveAdmission(ArchiveMemberIdentity History,
        IReadOnlyDictionary<string, ArchiveMemberIdentity?> Companions,
        ArchiveMemberIdentity Definitions, ArchiveMemberIdentity State,
        IReadOnlyDictionary<string, ArchiveMemberIdentity?> Owners);

    private static ArchiveMemberIdentity? OwnerTextIdentity(CanonicalOwnerTextAdmission? result) =>
        result == null ? null : new(result.Length, result.Sha256);

    private static ArchiveMemberIdentity RequiredResourceRootIdentity<TResult>(
        CanonicalResourceRootAdmission<TResult> source, string path) =>
        new(source.Length, source.Sha256 ?? throw new InvalidDataException(
            $"Canonical resource root '{path}' has no complete original fingerprint."));

    private static string ItemCompanionAdmissionLabel(string path) =>
        path.Equals(MortalItemCompanionOwnerStreamProjection.JournalPath, StringComparison.Ordinal)
            ? "Canonical item journal admission" : "Canonical item companion admission";
    private static string ItemCompanionSourceLabel(string path) =>
        path.Equals(MortalItemCompanionOwnerStreamProjection.JournalPath, StringComparison.Ordinal)
            ? "Canonical item journal source" : "Canonical item companion source";
    private static string ItemCompanionStageLabel(string path) =>
        path.Equals(MortalItemCompanionOwnerStreamProjection.JournalPath, StringComparison.Ordinal)
            ? "item journal state" : "item companion state";

    private static ArchiveMemberIdentity? ItemCompanionIdentity(string path,
        MortalItemCompanionOwnerStreamProjection.Result? result) =>
        result == null ? null : new ArchiveMemberIdentity(result.Length, result.Sha256 ??
            throw new InvalidDataException($"{ItemCompanionAdmissionLabel(path)} has no complete original fingerprint: '{path}'."));

    private async Task<SaveResourceAdmission> ValidateCanonicalResourceStateForSaveAsync(
        FileSystemManager.CanonicalWriteLease canonicalSnapshotLease,
        SoulStateStreamProjection.Result? admittedSoul,
        bool streamOrdinaryHistory, bool streamOrdinaryOwnerDocuments)
    {
        ArchiveMemberIdentity? definitionIdentity = null, stateIdentity = null, historyIdentity = null;
        ResourceDefinitionCatalogResult definitionsResult;
        if (streamOrdinaryOwnerDocuments &&
            _fs.UsesTrustedLocalWriter(canonicalSnapshotLease, ResourceMaterializationContract.DefinitionsPath))
        {
            var streamed = await ResourceDefinitionCatalog.ReadOrdinaryStreamAsync(_fs, canonicalSnapshotLease);
            definitionsResult = streamed.Result;
            if (definitionsResult.Catalog != null && definitionsResult.Issues.Count == 0)
                definitionIdentity = RequiredResourceRootIdentity(streamed, ResourceMaterializationContract.DefinitionsPath);
        }
        else
            definitionsResult = ResourceDefinitionCatalog.ParseCanonical(await ReadCanonicalStateForSaveAsync(
                canonicalSnapshotLease, ResourceMaterializationContract.DefinitionsPath), allowMissingPristine: false);
        var companions = new Dictionary<string, (MortalItemCompanionOwnerStreamProjection.Result? Result,
            string? SourcePath)>(StringComparer.Ordinal);
        if (streamOrdinaryOwnerDocuments)
        {
            foreach (var path in CanonicalResourceOwnerAuthorityComposer.MortalItemCompanionPaths)
            {
                if (!_fs.UsesTrustedLocalWriter(canonicalSnapshotLease, path)) continue;
                companions.Add(path, await ReadOrdinaryOptionalArchiveMemberAsync(path,
                    candidate => MortalItemCompanionOwnerStreamProjection.ReadOrdinaryAsync(
                        _fs, canonicalSnapshotLease, candidate, path),
                    ItemCompanionSourceLabel(path)));
            }
        }
        var ownerDocuments = new Dictionary<string, OptionalSaveMemberAdmission>(StringComparer.Ordinal);
        var authorityJson = await ValidateResourceDocumentsAsync(
            definitionsResult,
            async definitions =>
            {
                if (!streamOrdinaryOwnerDocuments ||
                    !_fs.UsesTrustedLocalWriter(canonicalSnapshotLease, ResourceMaterializationContract.StatePath))
                    return ResourceStateContract.ParseCanonical(await ReadCanonicalStateForSaveAsync(
                        canonicalSnapshotLease, ResourceMaterializationContract.StatePath), definitions, allowMissingPristine: false);
                var streamed = await ResourceStateContract.ReadOrdinaryStreamAsync(_fs, canonicalSnapshotLease, definitions);
                if (streamed.Result.IsValid)
                    stateIdentity = RequiredResourceRootIdentity(streamed, ResourceMaterializationContract.StatePath);
                return streamed.Result;
            },
            async definitions =>
            {
                if (!streamOrdinaryHistory)
                    return ResourceHistoryState.ParseCanonical(await ReadCanonicalStateForSaveAsync(
                        canonicalSnapshotLease, ResourceMaterializationContract.HistoryPath),
                        definitions, allowMissingPristine: false);
                var streamed = await ResourceHistoryState.ReadOrdinaryStreamAsync(
                    _fs, canonicalSnapshotLease, definitions);
                if (streamed.Result.IsValid)
                    historyIdentity = new(streamed.Length, streamed.Sha256 ??
                        throw new InvalidDataException("Canonical resource history admission has no original fingerprint."));
                return streamed.Result;
            },
            "Canonical save resource authority",
            async path =>
            {
                if (path.Equals(SoulStateArchivePath, StringComparison.Ordinal))
                    return admittedSoul != null ? admittedSoul.Root.ToJsonString() :
                        await ReadCanonicalStateForSaveAsync(canonicalSnapshotLease, path);
                if (companions.TryGetValue(path, out var companion)) return companion.Result?.Json;
                if (!streamOrdinaryOwnerDocuments || !_fs.UsesTrustedLocalWriter(canonicalSnapshotLease, path))
                    return await ReadCanonicalStateForSaveAsync(canonicalSnapshotLease, path);

                // Persisted resource authority remains the required exact
                // current source; its generated canonical output is separate.
                if (path.Equals(CanonicalResourceOwnerAuthorityComposer.AuthorityPath, StringComparison.Ordinal))
                {
                    var original = await CanonicalOwnerTextStream.ReadOrdinaryAsync(_fs, canonicalSnapshotLease, path);
                    ownerDocuments.Add(path, new(OwnerTextIdentity(original), original == null ? null : path));
                    return original?.Text;
                }
                // Existing fixed-member alias handling preserves a single
                // actual case spelling. Bind that physical source in the manifest.
                var member = await ReadOrdinaryOptionalArchiveMemberAsync(path,
                    candidate => CanonicalOwnerTextStream.ReadOrdinaryAsync(_fs, canonicalSnapshotLease, candidate),
                    "Canonical resource owner source");
                ownerDocuments.Add(path, new(OwnerTextIdentity(member.Result), member.SourcePath));
                return member.Result?.Text;
            },
            requirePersistedAuthorityRoot: true);
        return new(authorityJson, historyIdentity, companions.ToDictionary(pair => pair.Key,
            pair => new OptionalSaveMemberAdmission(ItemCompanionIdentity(pair.Key, pair.Value.Result),
                pair.Value.SourcePath), StringComparer.Ordinal), definitionIdentity, stateIdentity, ownerDocuments);
    }

    /// <summary>
    /// Resolves original entry identity exactly first, preserving an existing single case alias without folding distinct payloads.
    /// </summary>
    /// <param name="entries">
    /// The original inventory; typed Linux admission keeps its ordinal keys, while the original reader retains its comparer.
    /// </param>
    /// <param name="path">
    /// The original manifest or schema reference to resolve without renaming an entry.
    /// </param>
    /// <returns>
    /// The exact original entry, its sole case alias, or null when absent; ambiguous aliases are invalid evidence.
    /// </returns>
    private static ZipArchiveEntry? FindOriginalArchiveEntry(
        IReadOnlyDictionary<string, ZipArchiveEntry> entries,
        string path)
    {
        if (entries.TryGetValue(path, out var exact)) return exact;
        ZipArchiveEntry? alias = null;
        foreach (var (candidate, entry) in entries)
        {
            if (!candidate.Equals(path, StringComparison.OrdinalIgnoreCase)) continue;
            if (alias != null)
                throw new InvalidDataException($"Save original reference '{path}' has ambiguous case aliases.");
            alias = entry;
        }
        return alias;
    }

    private static async Task<ResourceArchiveAdmission> ValidateArchivedResourceStateAsync(
        IReadOnlyDictionary<string, ZipArchiveEntry> payloadEntries,
        SoulStateStreamProjection.Result soulProjection)
    {
        var definitionsEntry = RequireOriginalResourceEntry(payloadEntries, ResourceMaterializationContract.DefinitionsPath);
        var stateEntry = RequireOriginalResourceEntry(payloadEntries, ResourceMaterializationContract.StatePath);
        var definitionsRoot = await ReadArchivedResourceRootAsync(definitionsEntry,
            ResourceMaterializationContract.DefinitionsPath,
            (source, length) => ResourceDefinitionCatalog.ParseCanonicalStream(source, length));
        ArchiveMemberIdentity? stateIdentity = null;
        var historyEntry = FindOriginalArchiveEntry(payloadEntries, ResourceMaterializationContract.HistoryPath)
            ?? throw new InvalidDataException(
                $"Save archive is missing mandatory canonical state '{ResourceMaterializationContract.HistoryPath}'.");
        ArchiveMemberIdentity? historyIdentity = null;
        var companions = new Dictionary<string, MortalItemCompanionOwnerStreamProjection.Result?>(StringComparer.Ordinal);
        foreach (var path in CanonicalResourceOwnerAuthorityComposer.MortalItemCompanionPaths)
            companions.Add(path, await ReadArchivedItemCompanionAsync(payloadEntries, path));
        var ownerDocuments = new Dictionary<string, ArchiveMemberIdentity?>(StringComparer.Ordinal);
        _ = await ValidateResourceDocumentsAsync(
            definitionsRoot.Result,
            async definitions =>
            {
                var streamed = await ReadArchivedResourceRootAsync(stateEntry,
                    ResourceMaterializationContract.StatePath,
                    (source, length) => ResourceStateContract.ParseCanonicalStream(source, length, definitions));
                if (streamed.Result.IsValid)
                    stateIdentity = RequiredResourceRootIdentity(streamed, ResourceMaterializationContract.StatePath);
                return streamed.Result;
            },
            async definitions =>
            {
                await using var input = historyEntry.Open();
                using var exact = new ZipEntryExactReadStream(input, historyEntry.Length,
                    historyEntry.Crc32, "Canonical resource history");
                var streamed = ResourceHistoryState.ParseCanonicalStream(exact, historyEntry.Length, definitions);
                if (streamed.Result.IsValid)
                {
                    await exact.CompleteAsync(CancellationToken.None);
                    historyIdentity = new(streamed.Length, streamed.Sha256 ??
                        throw new InvalidDataException("Resource history admission has no original archive fingerprint."));
                }
                return streamed.Result;
            },
            "Save archive resource authority",
            async path =>
            {
                if (path.Equals(SoulStateArchivePath, StringComparison.Ordinal)) return soulProjection.Root.ToJsonString();
                if (companions.TryGetValue(path, out var companion)) return companion?.Json;
                var original = await ReadArchivedOwnerTextAsync(payloadEntries, path);
                ownerDocuments.Add(path, OwnerTextIdentity(original));
                return original?.Text;
            },
            requirePersistedAuthorityRoot: true);
        return new ResourceArchiveAdmission(historyIdentity ??
            throw new InvalidDataException("Resource history admission has no original archive member."),
            companions.ToDictionary(pair => pair.Key, pair => ItemCompanionIdentity(pair.Key, pair.Value),
                StringComparer.Ordinal),
            RequiredResourceRootIdentity(definitionsRoot, ResourceMaterializationContract.DefinitionsPath),
            stateIdentity ?? throw new InvalidDataException("Canonical resource state admission has no original archive member."),
            ownerDocuments);
    }

    private static async Task<MortalItemCompanionOwnerStreamProjection.Result?> ReadArchivedItemCompanionAsync(
        IReadOnlyDictionary<string, ZipArchiveEntry> entries, string path)
    {
        var entry = FindOriginalArchiveEntry(entries, path);
        if (entry == null) return null;
        await using var input = entry.Open();
        using var exact = new ZipEntryExactReadStream(input, entry.Length, entry.Crc32,
            path.Equals(MortalItemCompanionOwnerStreamProjection.JournalPath, StringComparison.Ordinal)
                ? "Canonical item journal owner" : $"Canonical state '{path}'");
        var result = MortalItemCompanionOwnerStreamProjection.Read(exact, entry.Length, path);
        if (result.Sha256 != null) await exact.CompleteAsync(CancellationToken.None);
        return result;
    }

    private static ZipArchiveEntry RequireOriginalResourceEntry(
        IReadOnlyDictionary<string, ZipArchiveEntry> entries, string path) =>
        FindOriginalArchiveEntry(entries, path) ?? throw new InvalidDataException(
            $"Save archive is missing mandatory canonical state '{path}'.");

    private static async Task<CanonicalResourceRootAdmission<TResult>> ReadArchivedResourceRootAsync<TResult>(
        ZipArchiveEntry entry, string path, Func<Stream, long, CanonicalResourceRootAdmission<TResult>> parse)
    {
        await using var input = entry.Open();
        using var exact = new ZipEntryExactReadStream(input, entry.Length, entry.Crc32, $"Canonical state '{path}'");
        var result = parse(exact, entry.Length);
        if (result.Sha256 != null) await exact.CompleteAsync(CancellationToken.None);
        return result;
    }

    private static async Task<CanonicalOwnerTextAdmission?> ReadArchivedOwnerTextAsync(
        IReadOnlyDictionary<string, ZipArchiveEntry> entries, string path)
    {
        var entry = FindOriginalArchiveEntry(entries, path);
        if (entry == null) return null;
        await using var input = entry.Open();
        using var exact = new ZipEntryExactReadStream(input, entry.Length, entry.Crc32, $"Canonical state '{path}'");
        var result = await CanonicalOwnerTextStream.ReadAsync(exact, entry.Length, path);
        await exact.CompleteAsync(CancellationToken.None);
        return result;
    }

    private static async Task<string> ValidateResourceDocumentsAsync(
        ResourceDefinitionCatalogResult definitions,
        Func<ResourceDefinitionCatalog, Task<ResourceStateContractResult>> readStateAsync,
        Func<ResourceDefinitionCatalog, Task<ResourceHistoryStateResult>> readHistoryAsync,
        string authorityName,
        Func<string, Task<string?>> readOwnerDocumentAsync,
        bool requirePersistedAuthorityRoot = false)
    {
        if (definitions.Catalog == null || definitions.Issues.Count != 0)
            ThrowInvalidResourceAuthority(authorityName, definitions.Issues);

        var state = await readStateAsync(definitions.Catalog!);
        var history = await readHistoryAsync(definitions.Catalog!);
        var issues = state.Issues
            .Concat(history.Issues)
            .ToList();
        var owners = await CanonicalResourceOwnerAuthorityComposer.ComposeAsync(
            definitions.Catalog!,
            readOwnerDocumentAsync,
            state.Ledger,
            history.History,
            requirePersistedAuthorityRoot
                ? CanonicalResourceOwnerAuthorityPurpose.ExistingSessionValidation
                : CanonicalResourceOwnerAuthorityPurpose.FinalAfterImage);
        issues.AddRange(owners.Issues);
        if (state.Ledger != null && history.History != null)
        {
            issues.AddRange(history.History.ValidateStateAgreement(state.Ledger));
            if (owners.Authority != null)
                issues.AddRange(owners.Authority.ValidateCanonicalAgreement(
                state.Ledger,
                history.History));
        }
        if (state.Ledger == null || history.History == null || issues.Count != 0)
            ThrowInvalidResourceAuthority(authorityName, issues);
        return owners.CanonicalAuthorityJson ?? throw new InvalidDataException(
            $"{authorityName} did not produce canonical owner authority.");
    }

    private async Task<string?> ReadCanonicalStateForSaveAsync(
        FileSystemManager.CanonicalWriteLease canonicalSnapshotLease,
        string path)
    {
        var bytes = await _fs.ReadFileBytesAsync(canonicalSnapshotLease, path);
        if (bytes == null)
            return null;
        try
        {
            return new UTF8Encoding(
                    encoderShouldEmitUTF8Identifier: false,
                    throwOnInvalidBytes: true)
                .GetString(StripUtf8Bom(bytes).Span);
        }
        catch (DecoderFallbackException exception)
        {
            throw new InvalidDataException(
                $"Canonical resource state '{path}' is not valid UTF-8.",
                exception);
        }
    }

    private static void ThrowInvalidResourceAuthority(
        string authorityName,
        IReadOnlyList<ValidationIssue> issues)
    {
        var codes = issues.Count == 0
            ? "invalid canonical resource root"
            : string.Join(", ", issues.Select(issue => issue.Code).Distinct());
        throw new InvalidDataException($"{authorityName} is incompatible: {codes}.");
    }

    private static async Task<string> ComputeArchiveEntrySha256Async(
        ZipArchiveEntry entry,
        long expectedLength)
    {
        await using var stream = entry.Open();
        using var hash =
            IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[64 * 1024];
        var crc = new ZipPayloadCrc32();
        long total = 0;
        while (true)
        {
            var read = await stream.ReadAsync(buffer);
            if (read == 0)
                break;

            if (expectedLength < 0 || read > expectedLength - total)
            {
                throw new InvalidDataException(
                    $"Save payload '{entry.FullName}' exceeded its advertised expanded length.");
            }

            total += read;
            crc.Append(buffer.AsSpan(0, read));
            hash.AppendData(buffer, 0, read);
        }

        if (total != expectedLength)
        {
            throw new InvalidDataException(
                $"Save payload '{entry.FullName}' did not match its advertised expanded length.");
        }

        // The original platform view can clip decompression to a shorter
        // claimed expanded length. A matching manifested prefix SHA alone
        // does not witness the original ZIP CRC. Check both in the existing
        // single read rather than adding a second decompression.
        if (crc.Value != entry.Crc32)
            throw new InvalidDataException($"Save payload '{entry.FullName}' does not match its declared ZIP CRC-32.");
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static void ValidateArchivedSoulState(
        IReadOnlyList<SaveIntegrityManifestEntry> manifestEntries)
    {
        if (!manifestEntries.Any(entry =>
                entry.Path.Equals(
                    SoulStateArchivePath,
                    StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidDataException(
                $"The mandatory canonical state '{SoulStateArchivePath}' is missing.");
        }
    }

    private static void ValidateSoulStateBytes(byte[] content)
    {
        var root = StrictJsonAuthority.Deserialize<JsonElement>(
            StripUtf8Bom(content),
            SaveManifestJsonOptions,
            "Canonical soul state");
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException(
                $"Canonical state '{SoulStateArchivePath}' must be a JSON object.");
        }

        var hasRealm = root
            .EnumerateObject()
            .Any(property =>
                property.Name.Equals(
                    "currentRealm",
                    StringComparison.OrdinalIgnoreCase) &&
                property.Value.ValueKind == JsonValueKind.String &&
                !string.IsNullOrWhiteSpace(
                    property.Value.GetString()));
        if (!hasRealm)
        {
            throw new InvalidDataException(
                $"Canonical state '{SoulStateArchivePath}' requires non-empty currentRealm.");
        }
    }

    private static ReadOnlyMemory<byte> StripUtf8Bom(byte[] content) =>
        content.Length >= 3 &&
        content[0] == 0xEF &&
        content[1] == 0xBB &&
        content[2] == 0xBF
            ? content.AsMemory(3)
            : content;

    private static bool IsSha256(string? value) =>
        value is { Length: 64 } &&
        value.All(static character =>
            character is >= '0' and <= '9' or
                >= 'a' and <= 'f' or
                >= 'A' and <= 'F');

    // Runtime-only members may already be present in a manifested archive.
    // Preserve their original hash/length admission; skip only new emission
    // and installation. Pending authority belongs to one live request and
    // cannot become authority for the loaded session.
    private static bool IsRuntimeOnlyArchivePath(string entryPath) =>
        entryPath.Equals(GmDaemonRuntimeStatusArchivePath, StringComparison.OrdinalIgnoreCase) ||
        entryPath.Equals(PendingTurnSnapshotAuthority.AuthorityPath, StringComparison.OrdinalIgnoreCase);

    // Save may run before accepted-turn cleanup. Keep recovery evidence in the
    // live workspace, not in a player archive. Do not change archive reading.
    private static bool IsLiveTurnRecoverySaveSource(string entryPrefix, string entryPath) =>
        (entryPrefix is GameStateDirectory or "output" or "lore" &&
         Path.GetFileName(entryPath).Contains(".rollback.", StringComparison.OrdinalIgnoreCase));

    private static bool IsEphemeralArchivePath(string entryPath) =>
        EphemeralControlFiles.Contains(entryPath) ||
        EphemeralPathPrefixes.Any(prefix =>
            entryPath.StartsWith(
                prefix,
                StringComparison.OrdinalIgnoreCase));

    private void DeleteEphemeralArtifacts(string sessionRoot)
    {
        foreach (var relativePath in EphemeralControlFiles)
        {
            var fullPath = Path.Combine(sessionRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(fullPath))
                _fs.DeleteLoadTransactionFile(fullPath);
            else if (Directory.Exists(fullPath))
                _fs.DeleteLoadTransactionDirectory(fullPath);
        }

        foreach (var relativePrefix in EphemeralPathPrefixes)
        {
            var cleanupPath = Path.Combine(sessionRoot, relativePrefix.TrimEnd('/', '\\').Replace('/', Path.DirectorySeparatorChar));
            if (Directory.Exists(cleanupPath))
                _fs.DeleteLoadTransactionDirectory(cleanupPath);
        }
    }

    private sealed record SaveIntegrityManifest(
        int SchemaVersion,
        string Algorithm,
        IReadOnlyList<SaveIntegrityManifestEntry> Entries);

    private sealed record SaveIntegrityManifestEntry(
        string Path,
        long Length,
        string Sha256);

    /// <summary>
    /// Applies autosave retention after confirmed creation, stopping on unresolved publication evidence.
    /// </summary>
    /// <param name="saveDir">
    /// The session-relative autosave directory.
    /// </param>
    /// <param name="maxSaves">
    /// The number of newest archives to retain; negative values are treated as zero.
    /// </param>
    /// <returns>
    /// Completion after bounded image deletions, or an explicit failure for the committed save's follow-up.
    /// </returns>
    private async Task CleanupOldSaves(string saveDir, int maxSaves)
    {
        FileSystemManager.CanonicalWriteLease writeLease;
        try { writeLease = await _fs.AcquireCanonicalWriteLeaseAsync(); }
        catch (SessionReplacedException) { throw; }
        catch (Exception failure) { throw new CoordinatedStatePublicationUncertainException(failure); }
        Exception? retentionFailure = null;
        try
        {
            _fs.ResolveBackupPublicationRecovery(writeLease);
            if (_hooks?.BeforeAutosaveRetentionAsync != null)
                await _hooks.BeforeAutosaveRetentionAsync(writeLease);
            var scope = new TrustedLocalFileScope([_fs.GameSessionPath]);
            var fullDir = _fs.ResolvePath(saveDir);
            scope.ValidateDirectory(fullDir);
            if (!Directory.Exists(fullDir))
                return;

            var files = _fs.EnumerateCanonicalLocalDirectoryFiles(writeLease, saveDir, "*.zip")
                .OrderByDescending(file => File.GetCreationTime(_fs.ResolvePath(file)))
                .Skip(Math.Max(maxSaves, 0))
                .ToArray();

            if (_hooks?.BeforeAutosaveDeletionAsync != null)
                await _hooks.BeforeAutosaveDeletionAsync();

            foreach (var file in files)
            {
                _fs.ResolveBackupPublicationRecovery(writeLease);
                var before = TrustedLocalFileImage.CaptureFile(scope, _fs.ResolvePath(file));
                var outcome = await _fs.PublishLocalImageFilesAsync(writeLease,
                    [new CanonicalLocalImageChange(file, before, TrustedLocalFileImage.FromBytes(null))]);
                if (outcome.Disposition == TrustedLocalPublicationDisposition.Uncertain)
                    throw new CoordinatedStatePublicationUncertainException(outcome.Failure);
                _fs.RequireCommittedLocalPublication(outcome);
                _fs.ResolveBackupPublicationRecovery(writeLease);
            }
        }
        catch (Exception failure)
        {
            retentionFailure = failure;
            throw;
        }
        finally
        {
            try { await writeLease.DisposeAsync(); }
            catch (Exception releaseFailure)
            {
                // Preserve a primary stop decision; a failed release also stops
                // continuation when retention otherwise completed or rolled back.
                if (retentionFailure is CoordinatedStatePublicationUncertainException or SessionReplacedException)
                    retentionFailure.Data["AutosaveRetentionLeaseReleaseFailure"] = releaseFailure;
                else
                    throw new CoordinatedStatePublicationUncertainException(retentionFailure == null
                        ? releaseFailure : new AggregateException(retentionFailure, releaseFailure));
            }
        }
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        return new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
    }
}
