using System.Security.Cryptography;
using System.Collections;
using System.Collections.ObjectModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using BookOfEternityClient.Core;

namespace BookOfEternityClient.Services;

internal static partial class PendingTurnSnapshotPathPresenceV1
{
    private static readonly ReadOnlyCollection<string> LegacyClosedLogicalPaths =
        Array.AsReadOnly(new[]
        {
            "game_state/meta/soul_state.json",
            "game_state/resources/resource_definitions.json",
            "game_state/resources/resource_state.json",
            "game_state/resources/resource_history.json",
            "game_state/resources/resource_owner_authority.json",
            "game_state/meta/afterlife_spiritual_conflict_state.json",
            "game_state/meta/afterlife_entity_profiles.json",
            "game_state/meta/shining_abode_state.json",
            "game_state/core/game_settings.json",
            "game_state/effects/effect_identity_index.json",
            "game_state/wounds/wound_identity_index.json",
            "game_state/wounds/wound_history.json",
            "game_state/player/wounds.json",
            "game_state/npcs/npc_wounds.json",
            "game_state/combat/enemies.json",
            "game_state/combat/allies.json"
        });

    private static readonly ReadOnlyCollection<string> PreviousClosedLogicalPaths =
        Array.AsReadOnly(LegacyClosedLogicalPaths
            .Concat([SpiritualWoundCaptureCheckpointState.StatePath,
                     SpiritualWoundDecisionPendingState.StatePath])
            .ToArray());

    private static readonly ReadOnlyCollection<string> BeforeMortalClosedLogicalPaths =
        Array.AsReadOnly(PreviousClosedLogicalPaths
            .Concat([SpiritualWoundOpportunityReceiptState.StatePath])
            .ToArray());

    private static readonly ReadOnlyCollection<string> BeforeCompletionClosedLogicalPaths =
        Array.AsReadOnly(BeforeMortalClosedLogicalPaths
            .Concat([MortalWoundOccurrenceState.StatePath, MortalWoundOpportunityReceiptState.StatePath])
            .ToArray());

    private static readonly ReadOnlyCollection<string> BeforeDiagnosisClosedLogicalPaths =
        Array.AsReadOnly(BeforeCompletionClosedLogicalPaths.Concat([MortalQteDecisionPublication.StatePath]).ToArray());

    private static readonly ReadOnlyCollection<string> BeforeDiagnosisCombatClosedLogicalPaths =
        Array.AsReadOnly(BeforeDiagnosisClosedLogicalPaths.Concat(AfterlifeWoundTreatmentAuthority.CombatSourcePaths)
            .Distinct(StringComparer.Ordinal).ToArray());

    private static readonly ReadOnlyCollection<string> ClosedLogicalPaths =
        Array.AsReadOnly(BeforeDiagnosisClosedLogicalPaths.Concat([WoundAcceptedTurnSnapshotContract.PendingResolutionPath]).ToArray());

    internal const string MortalNpcSkillsPath = "game_state/npcs/npc_skills.json";
    // Ordinary Mortal publication can create its first skill sidecar. Signed absence must be
    // captured before that write; existing base/combat/diagnosis observation families stay intact.
    private static readonly ReadOnlyCollection<string> MortalNpcSkillClosedLogicalPaths =
        Array.AsReadOnly(ClosedLogicalPaths.Concat([MortalNpcSkillsPath]).ToArray());
    internal static IReadOnlyList<string> MortalNpcSkillLogicalPaths => MortalNpcSkillClosedLogicalPaths;

    // Current Mortal observations prove optional living-world roots absent before a turn.
    // Earlier forms remain readable but grant no new absence authority.
    private static readonly ReadOnlyCollection<string> MortalLivingWorldClosedLogicalPaths =
        Array.AsReadOnly(MortalNpcSkillClosedLogicalPaths.Concat(MortalLivingWorldSource.ObservedPaths)
            .Distinct(StringComparer.Ordinal).ToArray());
    internal static IReadOnlyList<string> MortalLivingWorldLogicalPaths => MortalLivingWorldClosedLogicalPaths;

    // Two currently produced observation forms. A combat projection selects the
    // extra closed read set before capture; this grants no combat permission.
    private static readonly ReadOnlyCollection<string> CombatClosedLogicalPaths =
        Array.AsReadOnly(ClosedLogicalPaths.Concat(AfterlifeWoundTreatmentAuthority.CombatSourcePaths)
            .Distinct(StringComparer.Ordinal).ToArray());

    private static readonly IReadOnlyList<IReadOnlyList<string>> CanonicalDiagnosisForms = BuildCanonicalDiagnosisForms();
    internal static IReadOnlyList<string> ObservedLogicalPaths { get; } = Array.AsReadOnly(CombatClosedLogicalPaths
        .Concat(CanonicalDiagnosisForms.SelectMany(paths => paths)).Concat(MortalLivingWorldClosedLogicalPaths)
        .Distinct(StringComparer.Ordinal).ToArray());

    internal static IReadOnlyList<string> LogicalPaths => ClosedLogicalPaths;
    internal static IReadOnlyList<string> CombatLogicalPaths => CombatClosedLogicalPaths;
    // Earlier authenticated forms remain readable for unrelated work; neither
    // form proves an unobserved original pending-resolution image for diagnosis.
    internal static IReadOnlyList<string> BeforeDiagnosisLogicalPaths => BeforeDiagnosisClosedLogicalPaths;
    internal static IReadOnlyList<string> BeforeDiagnosisCombatLogicalPaths => BeforeDiagnosisCombatClosedLogicalPaths;
    internal static bool HasCombatProjection(JsonObject? projection) =>
        projection?["mode"] is JsonValue value && value.TryGetValue<string>(out var mode) && mode == "combat_self";
    internal static IReadOnlyList<string> GetLogicalPaths(bool includeCombatSources) =>
        includeCombatSources ? CombatClosedLogicalPaths : ClosedLogicalPaths;
    /// <summary>
    /// Gets the closed presence set emitted before private spiritual service roots were observed.
    /// Existing signed turns can still be read for unrelated work.
    /// </summary>
    internal static IReadOnlyList<string> LegacyLogicalPaths => LegacyClosedLogicalPaths;
    /// <summary>
    /// Gets the closed presence set emitted before spiritual opportunity receipts were observed.
    /// Existing signed turns remain readable for unrelated work.
    /// </summary>
    internal static IReadOnlyList<string> PreviousLogicalPaths => PreviousClosedLogicalPaths;
    // Retains the existing unrelated-reader contract; it grants no new Mortal absence.
    internal static IReadOnlyList<string> BeforeMortalLogicalPaths => BeforeMortalClosedLogicalPaths;
    // Prior original turns remain readable; this grants no completion-marker absence.
    internal static IReadOnlyList<string> BeforeCompletionLogicalPaths => BeforeCompletionClosedLogicalPaths;

    internal static Dictionary<string, bool> Create(
        IReadOnlyDictionary<string, string> files,
        IReadOnlyDictionary<string, string> snapshotFileHashes) =>
        CreateForCombatObservation(files, snapshotFileHashes, includeCombatSources: false);

    internal static Dictionary<string, bool> CreateForCombatObservation(
        IReadOnlyDictionary<string, string> files,
        IReadOnlyDictionary<string, string> snapshotFileHashes,
        bool includeCombatSources) => CreateForPaths(files, snapshotFileHashes, GetLogicalPaths(includeCombatSources));

    internal static Dictionary<string, bool> CreateForObservation(
        IReadOnlyDictionary<string, string> files, IReadOnlyDictionary<string, string> snapshotFileHashes,
        IReadOnlyList<string> paths)
    {
        var keys = paths.ToHashSet(StringComparer.Ordinal);
        if (keys.Count != paths.Count || !(keys.SetEquals(LogicalPaths) || keys.SetEquals(MortalNpcSkillLogicalPaths) || keys.SetEquals(MortalLivingWorldLogicalPaths) || keys.SetEquals(CombatLogicalPaths) || IsCanonicalDiagnosisForm(keys)))
            throw new InvalidDataException("Unknown original source observation family.");
        return CreateForPaths(files, snapshotFileHashes, paths);
    }

    private static Dictionary<string, bool> CreateForPaths(IReadOnlyDictionary<string, string> files,
        IReadOnlyDictionary<string, string> snapshotFileHashes, IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(snapshotFileHashes);

        ValidateCoverageDictionary(files, "files");
        ValidateCoverageDictionary(snapshotFileHashes, "snapshotFileHashes");
        var fileKeys = files.Keys.ToHashSet(StringComparer.Ordinal);
        var hashKeys = snapshotFileHashes.Keys.ToHashSet(StringComparer.Ordinal);
        if (!fileKeys.SetEquals(hashKeys))
        {
            throw new InvalidDataException(
                "Pending-turn snapshot file and hash coverage must agree exactly before presence is observed.");
        }

        var result = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var logicalPath in paths)
        {
            var fileRows = files
                .Where(pair => string.Equals(pair.Key, logicalPath, StringComparison.Ordinal))
                .ToArray();
            var hashRows = snapshotFileHashes
                .Where(pair => string.Equals(pair.Key, logicalPath, StringComparison.Ordinal))
                .ToArray();
            var confusable = files.Keys.Concat(snapshotFileHashes.Keys).Any(key =>
                string.Equals(key, logicalPath, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(key, logicalPath, StringComparison.Ordinal));
            if (confusable || fileRows.Length != hashRows.Length || fileRows.Length > 1)
            {
                throw new InvalidDataException(
                    $"Pending-turn snapshot coverage for '{logicalPath}' is ambiguous or case-confusable.");
            }
            result.Add(logicalPath, fileRows.Length == 1);
        }
        return result;
    }

    private static void ValidateCoverageDictionary(
        IReadOnlyDictionary<string, string> coverage,
        string label)
    {
        var exact = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in coverage)
        {
            if (string.IsNullOrWhiteSpace(pair.Key) ||
                string.IsNullOrWhiteSpace(pair.Value))
            {
                throw new InvalidDataException(
                    $"Pending-turn snapshot {label} coverage contains a blank key or value.");
            }
            if (exact.TryGetValue(pair.Key, out var previous) &&
                !string.Equals(previous, pair.Key, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"Pending-turn snapshot {label} coverage contains confusable keys '{previous}' and '{pair.Key}'.");
            }
            exact[pair.Key] = pair.Key;
        }
    }
}

/// <summary>
/// Reads immutable bytes from the current detached-authority pending-turn snapshot.
/// It never treats the live canonical root as the accepted before-image.
/// </summary>
internal static partial class PendingTurnSnapshotReader
{
    private const int MaximumRequiredPaths = 64;
    private static readonly PendingTurnSnapshotContextSource[] CurrentContextSources =
    {
        new("game_state/control/validation_repair_request.json", IsRepairRequest: true),
        new(LiveTurnPreparationService.TurnRequestPath, IsRepairRequest: false),
        new("ready/turn_complete.json", IsRepairRequest: false)
    };

    internal static PendingTurnSnapshotReadResult ReadCurrent(
        FileSystemManager fs,
        FileSystemManager.CanonicalWriteLease lease,
        IReadOnlyCollection<string> requiredLogicalPaths) =>
        ReadCurrentCore(fs, lease, requiredLogicalPaths, null);

    private static PendingTurnSnapshotReadResult ReadCurrentCore(
        FileSystemManager fs,
        FileSystemManager.CanonicalWriteLease lease,
        IReadOnlyCollection<string> requiredLogicalPaths,
        OriginalSourceReadSession? sourceSession)
    {
        ArgumentNullException.ThrowIfNull(fs);
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(requiredLogicalPaths);
        fs.EnsureCanonicalWriteLeaseActive(lease);

        var issues = new List<ValidationIssue>();
        var selection = ValidatePathSelection(requiredLogicalPaths, issues);
        if (issues.Count != 0)
            return Failure(issues);

        if (sourceSession is not null && !sourceSession.Begin(issues))
            return Failure(issues);

        // Default reader authority is physical, never provisional operation DATA.
        // The supplied lease already owns quiescence even without ambient flow.
        // Observed sessions retain their separately verified transport/lifetime.
        // Bypass provisional reads without retiring the surrounding owner's
        // pending dependencies; a narrow valid snapshot cannot settle them.
        using var fresh = sourceSession is null ? FileSystemManager.SuppressValidationReuse() : null;

        LiveTurnPendingSnapshotManifest? manifest;
        try
        {
            var manifestJson = sourceSession is null
                ? fs.ReadFileSync(lease, LiveTurnPreparationService.PendingTurnSnapshotManifestPath)
                : sourceSession.ReadManifestText();
            if (string.IsNullOrWhiteSpace(manifestJson) || HasDuplicateJsonProperties(manifestJson))
            {
                manifest = null;
            }
            else
            {
                manifest = JsonSerializer.Deserialize<LiveTurnPendingSnapshotManifest>(
                    manifestJson,
                    LiveTurnPreparationService.ManifestJsonOptions);
            }
        }
        catch (JsonException)
        {
            manifest = null;
        }

        if (manifest is null || manifest.Files is null || manifest.SnapshotFileHashes is null)
        {
            Add(
                issues,
                LiveTurnPreparationService.PendingTurnSnapshotManifestPath,
                "pending_turn_snapshot_reader_manifest_invalid",
                "missing or malformed pending-turn manifest");
            return Failure(issues);
        }

        ValidateNoCaseConfusableCoverage(selection, manifest, issues);
        if (issues.Count != 0)
            return Failure(issues);

        var authorityJson = sourceSession is null
            ? fs.ReadFileSync(lease, PendingTurnSnapshotAuthority.AuthorityPath)
            : sourceSession.ReadDetachedAuthorityText();
        var streamedRollbackPaths = sourceSession is null && lease.BrowserLocalAccess is null &&
                                    manifest.BrowserActionId is null && manifest.BrowserSessionGeneration is null &&
                                    manifest.BrowserOriginalMainCondition is null
            ? PendingTurnSnapshotAuthority.CopyNormalizedRollbackCoordinates(manifest.RollbackBackups)
                .Where(static row => PendingTurnSnapshotAuthority.IsOpaqueLoreRollbackSibling(row.Key, row.Value))
                .Select(static row => row.Value)
                .ToHashSet(StringComparer.Ordinal)
            : null;

        string? ReadFreshExactRollbackHash(string path)
        {
            if (streamedRollbackPaths!.Contains(path) && fs.UsesTrustedLocalWriter(lease, path))
                return fs.ReadExactOrdinarySha256Async(lease, path).GetAwaiter().GetResult();
            var bytes = fs.ReadFileBytesSync(lease, path);
            return bytes == null ? null : Convert.ToHexString(SHA256.HashData(bytes));
        }

        if (!PendingTurnSnapshotAuthority.TryValidateManifestForReaderAuthority(
                manifest,
                authorityJson,
                LiveTurnPreparationService.ManifestHashJsonOptions,
                static value => value.ManifestPayloadHash,
                static (value, hash) => value.ManifestPayloadHash = hash,
                static value => value.SessionId,
                static value => value.RequestId,
                static value => value.TurnNumber,
                static value => value.Files,
                static value => value.SnapshotFileHashes,
                static value => value.ClientOwnedValidationHashes,
                static value => value.RollbackBaselineFiles,
                static value => value.SourceLabel,
                static value => value.RollbackBackups,
                sourceSession is null
                    ? path => fs.ReadFileBytesSync(lease, path)
                    : path => sourceSession.ReadRollbackBytesFromAuthorityCallback(manifest, path),
                out var payload,
                out var authorityFailure,
                exactRollbackHash: sourceSession?.UsesOpaqueRollbackDigests(manifest) == true
                    ? path => sourceSession.ReadExactRollbackHash(manifest, path)
                    : streamedRollbackPaths?.Count > 0 ? ReadFreshExactRollbackHash : null) ||
            payload is null)
        {
            Add(
                issues,
                PendingTurnSnapshotAuthority.AuthorityPath,
                "pending_turn_snapshot_reader_authority_invalid",
                authorityFailure);
            return Failure(issues);
        }

        ValidateOriginalPathPresenceV1(manifest, issues);
        if (issues.Count != 0)
            return Failure(issues);

        if (!string.Equals(
                payload.SnapshotHashMode,
                PendingTurnSnapshotAuthority.ExactSnapshotHashMode,
                StringComparison.Ordinal))
        {
            Add(
                issues,
                PendingTurnSnapshotAuthority.AuthorityPath,
                "pending_turn_snapshot_reader_hash_mode_invalid",
                payload.SnapshotHashMode ?? "legacy text hash mode");
            return Failure(issues);
        }

        var contextReads = CurrentContextSources
            .Select(source => ReadCurrentContext(fs, lease, source, sourceSession))
            .ToArray();
        var invalidContext = contextReads.FirstOrDefault(
            read => read.Status == PendingTurnSnapshotContextStatus.Invalid);
        if (invalidContext is not null)
        {
            Add(
                issues,
                invalidContext.Path,
                "pending_turn_snapshot_reader_context_invalid",
                "an existing lifecycle context is malformed or incomplete");
            return Failure(issues);
        }

        var usableContexts = contextReads
            .Where(read => read.Status == PendingTurnSnapshotContextStatus.Usable)
            .ToArray();
        if (usableContexts.Length == 0)
        {
            Add(
                issues,
                LiveTurnPreparationService.TurnRequestPath,
                "pending_turn_snapshot_reader_context_stale",
                "no authoritative current request context exists");
            return Failure(issues);
        }

        var firstContext = usableContexts[0].Context!;
        if (usableContexts.Skip(1).Any(read =>
                !ContextsMatch(firstContext, read.Context!)))
        {
            Add(
                issues,
                LiveTurnPreparationService.TurnRequestPath,
                "pending_turn_snapshot_reader_context_conflict",
                string.Join(
                    "; ",
                    usableContexts.Select(read =>
                        $"{read.Path}={DescribeContext(read.Context!)}")));
            return Failure(issues);
        }

        if (!usableContexts.All(read => ContextMatches(manifest, read.Context!)))
        {
            Add(
                issues,
                LiveTurnPreparationService.TurnRequestPath,
                "pending_turn_snapshot_reader_context_stale",
                "the authoritative current request context does not match the signed manifest");
            return Failure(issues);
        }

        var realm = NormalizeRealm(manifest.ProgressionControl?.CurrentRealm);
        if (realm.Length == 0)
        {
            Add(
                issues,
                LiveTurnPreparationService.PendingTurnSnapshotManifestPath,
                "pending_turn_snapshot_reader_realm_invalid",
                manifest.ProgressionControl?.CurrentRealm ?? "null");
            return Failure(issues);
        }

        var selectedPaths = ResolveSelectedPaths(
            selection,
            manifest,
            issues,
            out var absentLogicalPaths);
        if (issues.Count != 0)
            return Failure(issues);

        var bytesByPath = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var logicalPath in selectedPaths)
        {
            var fileRows = manifest.Files
                .Where(pair => string.Equals(pair.Key, logicalPath, StringComparison.Ordinal))
                .ToArray();
            var hashRows = manifest.SnapshotFileHashes
                .Where(pair => string.Equals(pair.Key, logicalPath, StringComparison.Ordinal))
                .ToArray();
            if (fileRows.Length != 1 || hashRows.Length != 1)
            {
                Add(
                    issues,
                    logicalPath,
                    "pending_turn_snapshot_reader_coverage_missing",
                    "required logical path is absent or ambiguous in signed snapshot coverage");
                continue;
            }

            var snapshotPath = fileRows[0].Value;
            if (!PendingTurnSnapshotAuthority.IsSafeRelativePath(snapshotPath) ||
                !snapshotPath.StartsWith(
                    LiveTurnPreparationService.PendingTurnSnapshotDirectory + "/",
                    StringComparison.OrdinalIgnoreCase))
            {
                Add(
                    issues,
                    logicalPath,
                    "pending_turn_snapshot_reader_snapshot_path_invalid",
                    snapshotPath);
                continue;
            }

            var bytes = sourceSession is null
                ? fs.ReadFileBytesSync(lease, snapshotPath)
                : sourceSession.ReadSelectedOriginalBytes(logicalPath, snapshotPath);
            if (bytes is null ||
                !string.Equals(
                    PendingTurnSnapshotAuthority.ComputeSnapshotFileHash(payload, bytes),
                    hashRows[0].Value,
                    StringComparison.OrdinalIgnoreCase))
            {
                Add(
                    issues,
                    logicalPath,
                    "pending_turn_snapshot_reader_bytes_mismatch",
                    bytes is null ? "snapshot bytes are missing" : "snapshot bytes do not match their signed hash");
                continue;
            }

            bytesByPath[logicalPath] = bytes.ToArray();
        }

        if (issues.Count != 0)
            return Failure(issues);

        // Project only this narrow DATA fact from the already verified manifest
        // and selected bytes. No second read/parse or generic optional widening.
        if (selection.RequiredLogicalPaths.Contains(WoundAcceptedTurnSnapshotContract.PendingResolutionPath, StringComparer.Ordinal) ||
            selection.OptionalLogicalPaths.Contains(WoundAcceptedTurnSnapshotContract.PendingResolutionPath, StringComparer.Ordinal))
            sourceSession?.CapturePendingResolutionObservation(manifest, bytesByPath);
        if (sourceSession is not null && !sourceSession.CloseAndRecheck(issues))
            return Failure(issues);

        return new PendingTurnSnapshotReadResult(
            true,
            new PendingTurnSnapshotReadAuthority(
                manifest.SessionId,
                manifest.RequestId,
                manifest.ManifestPayloadHash,
                manifest.TurnNumber,
                realm,
                manifest.PreGeneratedDices1d20,
                bytesByPath,
                absentLogicalPaths,
                manifest.Files.Keys,
                manifest.ProgressionControl is null ? null : JsonSerializer.SerializeToNode(manifest.ProgressionControl)?.AsObject(),
                MortalHistoryCoordinate(realm, manifest)),
            Array.Empty<ValidationIssue>());
    }

    private static PendingTurnSnapshotValidatedPathSelection ValidatePathSelection(
        IReadOnlyCollection<string> paths,
        ICollection<ValidationIssue> issues)
    {
        var result = new List<string>();
        var optional = new HashSet<string>(StringComparer.Ordinal);
        var requireSignedAbsenceForMissingOptionalPaths = false;
        if (paths is PendingTurnSnapshotPathSelection pathSelection)
        {
            foreach (var path in pathSelection.OptionalLogicalPaths)
                optional.Add(path);
            requireSignedAbsenceForMissingOptionalPaths =
                pathSelection.RequireSignedAbsenceForMissingOptionalPaths;
        }
        var exact = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var yieldedCount = 0;
        foreach (var path in paths)
        {
            yieldedCount++;
            if (yieldedCount > MaximumRequiredPaths)
            {
                Add(
                    issues,
                    LiveTurnPreparationService.PendingTurnSnapshotManifestPath,
                    "pending_turn_snapshot_reader_required_paths_invalid",
                    $"count>{MaximumRequiredPaths}");
                return PendingTurnSnapshotValidatedPathSelection.Empty;
            }
            if (string.IsNullOrWhiteSpace(path) ||
                !string.Equals(path, path.Trim(), StringComparison.Ordinal) ||
                path.Contains('\\') ||
                !PendingTurnSnapshotAuthority.IsSafeRelativePath(path) ||
                !exact.Add(path))
            {
                Add(
                    issues,
                    LiveTurnPreparationService.PendingTurnSnapshotManifestPath,
                    "pending_turn_snapshot_reader_required_paths_invalid",
                    path ?? "null");
                continue;
            }
            result.Add(path);
        }
        if (result.Count == 0)
        {
            Add(
                issues,
                LiveTurnPreparationService.PendingTurnSnapshotManifestPath,
                "pending_turn_snapshot_reader_required_paths_invalid",
                "count=0");
            return PendingTurnSnapshotValidatedPathSelection.Empty;
        }
        if (requireSignedAbsenceForMissingOptionalPaths)
        {
            var observed = PendingTurnSnapshotPathPresenceV1.ObservedLogicalPaths
                .ToHashSet(StringComparer.Ordinal);
            foreach (var path in result.Where(optional.Contains))
            {
                if (observed.Contains(path))
                    continue;
                Add(
                    issues,
                    LiveTurnPreparationService.PendingTurnSnapshotManifestPath,
                    "pending_turn_snapshot_reader_required_paths_invalid",
                    $"observed optional path is outside originalPathPresenceV1: {path}");
            }
            if (issues.Count != 0)
                return PendingTurnSnapshotValidatedPathSelection.Empty;
        }
        return new PendingTurnSnapshotValidatedPathSelection(
            Array.AsReadOnly(result.Where(path => !optional.Contains(path)).ToArray()),
            Array.AsReadOnly(result.Where(optional.Contains).ToArray()),
            requireSignedAbsenceForMissingOptionalPaths);
    }

    private static IReadOnlyList<string> ResolveSelectedPaths(
        PendingTurnSnapshotValidatedPathSelection selection,
        LiveTurnPendingSnapshotManifest manifest,
        ICollection<ValidationIssue> issues,
        out IReadOnlyList<string> absentLogicalPaths)
    {
        var result = new List<string>(
            selection.RequiredLogicalPaths.Count + selection.OptionalLogicalPaths.Count);
        var absent = new List<string>();
        foreach (var path in selection.RequiredLogicalPaths)
        {
            if (!TryResolveExactCoverage(
                    path,
                    manifest,
                    optional: false,
                    requireSignedAbsence: false,
                    issues,
                    out var selected,
                    out _))
            {
                continue;
            }
            if (selected)
                result.Add(path);
        }
        foreach (var path in selection.OptionalLogicalPaths)
        {
            if (!TryResolveExactCoverage(
                    path,
                    manifest,
                    optional: true,
                    selection.RequireSignedAbsenceForMissingOptionalPaths,
                    issues,
                    out var selected,
                    out var observedAbsent))
                continue;
            if (selected)
                result.Add(path);
            if (observedAbsent)
                absent.Add(path);
        }
        absentLogicalPaths = Array.AsReadOnly(
            absent.OrderBy(static path => path, StringComparer.Ordinal).ToArray());
        return Array.AsReadOnly(result.ToArray());
    }

    private static void ValidateOriginalPathPresenceV1(
        LiveTurnPendingSnapshotManifest manifest,
        ICollection<ValidationIssue> issues)
    {
        if (manifest.OriginalPathPresenceV1 is null)
            return;

        var expected = PendingTurnSnapshotPathPresenceV1.LogicalPaths
            .ToHashSet(StringComparer.Ordinal);
        var mortalNpcSkills = PendingTurnSnapshotPathPresenceV1.MortalNpcSkillLogicalPaths.ToHashSet(StringComparer.Ordinal);
        var mortalLivingWorld = PendingTurnSnapshotPathPresenceV1.MortalLivingWorldLogicalPaths.ToHashSet(StringComparer.Ordinal);
        var combat = PendingTurnSnapshotPathPresenceV1.CombatLogicalPaths
            .ToHashSet(StringComparer.Ordinal);
        var legacy = PendingTurnSnapshotPathPresenceV1.LegacyLogicalPaths
            .ToHashSet(StringComparer.Ordinal);
        var previous = PendingTurnSnapshotPathPresenceV1.PreviousLogicalPaths
            .ToHashSet(StringComparer.Ordinal);
        var beforeMortal = PendingTurnSnapshotPathPresenceV1.BeforeMortalLogicalPaths
            .ToHashSet(StringComparer.Ordinal);
        var beforeCompletion = PendingTurnSnapshotPathPresenceV1.BeforeCompletionLogicalPaths
            .ToHashSet(StringComparer.Ordinal);
        var beforeDiagnosis = PendingTurnSnapshotPathPresenceV1.BeforeDiagnosisLogicalPaths.ToHashSet(StringComparer.Ordinal);
        var beforeDiagnosisCombat = PendingTurnSnapshotPathPresenceV1.BeforeDiagnosisCombatLogicalPaths.ToHashSet(StringComparer.Ordinal);
        var actual = manifest.OriginalPathPresenceV1.Keys
            .ToHashSet(StringComparer.Ordinal);
        if (!((manifest.OriginalPathPresenceV1.Count == expected.Count && actual.SetEquals(expected)) ||
              (manifest.OriginalPathPresenceV1.Count == mortalNpcSkills.Count && actual.SetEquals(mortalNpcSkills)) ||
              (manifest.OriginalPathPresenceV1.Count == mortalLivingWorld.Count && actual.SetEquals(mortalLivingWorld)) ||
              (manifest.OriginalPathPresenceV1.Count == combat.Count && actual.SetEquals(combat)) ||
              (manifest.OriginalPathPresenceV1.Count == beforeDiagnosis.Count && actual.SetEquals(beforeDiagnosis)) ||
              (manifest.OriginalPathPresenceV1.Count == beforeDiagnosisCombat.Count && actual.SetEquals(beforeDiagnosisCombat)) ||
              (manifest.OriginalPathPresenceV1.Count == beforeCompletion.Count && actual.SetEquals(beforeCompletion)) ||
              (manifest.OriginalPathPresenceV1.Count == beforeMortal.Count && actual.SetEquals(beforeMortal)) ||
              (manifest.OriginalPathPresenceV1.Count == previous.Count && actual.SetEquals(previous)) ||
              (manifest.OriginalPathPresenceV1.Count == legacy.Count && actual.SetEquals(legacy)) ||
              PendingTurnSnapshotPathPresenceV1.IsCanonicalDiagnosisForm(actual)))
        {
            Add(
                issues,
                LiveTurnPreparationService.PendingTurnSnapshotManifestPath,
                "pending_turn_snapshot_reader_presence_invalid",
                "originalPathPresenceV1 must contain exactly a supported closed logical-path set");
            return;
        }

        foreach (var logicalPath in actual)
        {
            var fileCount = manifest.Files.Keys.Count(key =>
                string.Equals(key, logicalPath, StringComparison.Ordinal));
            var hashCount = manifest.SnapshotFileHashes.Keys.Count(key =>
                string.Equals(key, logicalPath, StringComparison.Ordinal));
            var observedPresent = manifest.OriginalPathPresenceV1[logicalPath];
            var agrees = observedPresent
                ? fileCount == 1 && hashCount == 1
                : fileCount == 0 && hashCount == 0;
            if (agrees)
                continue;
            Add(
                issues,
                logicalPath,
                "pending_turn_snapshot_reader_presence_invalid",
                "signed original-path observation contradicts exact snapshot file/hash coverage");
        }
    }

    private static void ValidateNoCaseConfusableCoverage(
        PendingTurnSnapshotValidatedPathSelection selection,
        LiveTurnPendingSnapshotManifest manifest,
        ICollection<ValidationIssue> issues)
    {
        ValidateNoCaseConfusableCoverage(manifest.Files.Keys, issues);
        ValidateNoCaseConfusableCoverage(manifest.SnapshotFileHashes.Keys, issues);
        var fileKeys = manifest.Files.Keys.ToHashSet(StringComparer.Ordinal);
        var hashKeys = manifest.SnapshotFileHashes.Keys.ToHashSet(StringComparer.Ordinal);
        if (!fileKeys.SetEquals(hashKeys))
        {
            foreach (var path in fileKeys.Except(hashKeys, StringComparer.Ordinal)
                         .Concat(hashKeys.Except(fileKeys, StringComparer.Ordinal)))
            {
                Add(
                    issues,
                    path,
                    "pending_turn_snapshot_reader_coverage_case_mismatch",
                    "signed snapshot file and hash coverage keys do not agree exactly");
            }
        }
        if (issues.Count != 0)
            return;

        foreach (var path in selection.RequiredLogicalPaths.Concat(selection.OptionalLogicalPaths))
        {
            if (manifest.Files.Keys.Any(key =>
                    string.Equals(key, path, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(key, path, StringComparison.Ordinal)) ||
                manifest.SnapshotFileHashes.Keys.Any(key =>
                    string.Equals(key, path, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(key, path, StringComparison.Ordinal)))
            {
                Add(
                    issues,
                    path,
                    "pending_turn_snapshot_reader_coverage_case_mismatch",
                    "signed snapshot coverage contains a confusable path key");
            }
        }
    }

    private static void ValidateNoCaseConfusableCoverage(
        IEnumerable<string> paths,
        ICollection<ValidationIssue> issues)
    {
        var exact = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths)
        {
            if (exact.TryGetValue(path, out var previous) &&
                !string.Equals(previous, path, StringComparison.Ordinal))
            {
                Add(
                    issues,
                    path,
                    "pending_turn_snapshot_reader_coverage_case_mismatch",
                    $"signed snapshot coverage contains confusable keys '{previous}' and '{path}'");
                continue;
            }
            exact[path] = path;
        }
    }

    private static bool TryResolveExactCoverage(
        string path,
        LiveTurnPendingSnapshotManifest manifest,
        bool optional,
        bool requireSignedAbsence,
        ICollection<ValidationIssue> issues,
        out bool selected,
        out bool observedAbsent)
    {
        selected = false;
        observedAbsent = false;
        var fileKeys = manifest.Files.Keys
            .Where(key => string.Equals(key, path, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        var hashKeys = manifest.SnapshotFileHashes.Keys
            .Where(key => string.Equals(key, path, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        var fileExact = fileKeys.Count(key => string.Equals(key, path, StringComparison.Ordinal));
        var hashExact = hashKeys.Count(key => string.Equals(key, path, StringComparison.Ordinal));

        if (fileKeys.Any(key => !string.Equals(key, path, StringComparison.Ordinal)) ||
            hashKeys.Any(key => !string.Equals(key, path, StringComparison.Ordinal)))
        {
            Add(
                issues,
                path,
                "pending_turn_snapshot_reader_coverage_case_mismatch",
                "signed snapshot coverage contains a confusable path key");
            return false;
        }

        if (fileExact == 1 && hashExact == 1)
        {
            selected = true;
            return true;
        }

        if (optional && fileExact == 0 && hashExact == 0)
        {
            if (!requireSignedAbsence)
                return true;
            if (manifest.OriginalPathPresenceV1 is not null &&
                manifest.OriginalPathPresenceV1.TryGetValue(path, out var present) &&
                !present)
            {
                observedAbsent = true;
                return true;
            }
            Add(
                issues,
                path,
                "pending_turn_snapshot_reader_absence_unproven",
                "optional logical path is uncovered without authenticated original absence");
            return false;
        }

        Add(
            issues,
            path,
            "pending_turn_snapshot_reader_coverage_missing",
            optional
                ? "optional logical path has incomplete signed snapshot coverage"
                : "required logical path is absent or ambiguous in signed snapshot coverage");
        return false;
    }

    private static bool HasDuplicateJsonProperties(string json)
    {
        using var document = JsonDocument.Parse(json);
        return HasDuplicateJsonProperties(document.RootElement);
    }

    private static bool HasDuplicateJsonProperties(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var property in element.EnumerateObject())
            {
                if (!names.Add(property.Name) || HasDuplicateJsonProperties(property.Value))
                    return true;
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                if (HasDuplicateJsonProperties(item))
                    return true;
            }
        }

        return false;
    }

    private static PendingTurnSnapshotContextRead ReadCurrentContext(
        FileSystemManager fs,
        FileSystemManager.CanonicalWriteLease lease,
        PendingTurnSnapshotContextSource source,
        OriginalSourceReadSession? sourceSession)
    {
        if (!(sourceSession is null ? fs.FileExists(lease, source.Path) : sourceSession.ProbeCurrentContext(source)))
            return new PendingTurnSnapshotContextRead(
                source.Path,
                PendingTurnSnapshotContextStatus.Missing,
                null);

        var json = sourceSession is null
            ? fs.ReadFileSync(lease, source.Path)
            : sourceSession.ReadCurrentContextText(source);
        if (string.IsNullOrWhiteSpace(json))
            return new PendingTurnSnapshotContextRead(
                source.Path,
                PendingTurnSnapshotContextStatus.Invalid,
                null);

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                HasAmbiguousContextAuthorityProperties(root, source.IsRepairRequest))
            {
                return new PendingTurnSnapshotContextRead(
                    source.Path,
                    PendingTurnSnapshotContextStatus.Invalid,
                    null);
            }

            if (source.IsRepairRequest &&
                root.TryGetProperty("metadataDiagnosticOnly", out var diagnosticNode))
            {
                if (diagnosticNode.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                {
                    return new PendingTurnSnapshotContextRead(
                        source.Path,
                        PendingTurnSnapshotContextStatus.Invalid,
                        null);
                }

                if (diagnosticNode.GetBoolean())
                {
                    return new PendingTurnSnapshotContextRead(
                        source.Path,
                        PendingTurnSnapshotContextStatus.DiagnosticOnly,
                        null);
                }
            }

            if (!root.TryGetProperty("sessionId", out var sessionNode) ||
                sessionNode.ValueKind != JsonValueKind.String ||
                !root.TryGetProperty("requestId", out var requestNode) ||
                requestNode.ValueKind != JsonValueKind.String ||
                !root.TryGetProperty("turnNumber", out var turnNode) ||
                turnNode.ValueKind != JsonValueKind.Number ||
                !turnNode.TryGetInt32(out var turn))
            {
                return new PendingTurnSnapshotContextRead(
                    source.Path,
                    PendingTurnSnapshotContextStatus.Invalid,
                    null);
            }

            var session = sessionNode.GetString() ?? string.Empty;
            var request = requestNode.GetString() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(session) ||
                string.IsNullOrWhiteSpace(request) ||
                turn <= 0)
            {
                return new PendingTurnSnapshotContextRead(
                    source.Path,
                    PendingTurnSnapshotContextStatus.Invalid,
                    null);
            }

            return new PendingTurnSnapshotContextRead(
                source.Path,
                PendingTurnSnapshotContextStatus.Usable,
                new PendingTurnSnapshotRequestContext(session, request, turn));
        }
        catch (JsonException)
        {
            return new PendingTurnSnapshotContextRead(
                source.Path,
                PendingTurnSnapshotContextStatus.Invalid,
                null);
        }
    }

    private static bool HasAmbiguousContextAuthorityProperties(
        JsonElement root,
        bool isRepairRequest)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in root.EnumerateObject())
        {
            var canonicalName = ContextAuthorityPropertyName(
                property.Name,
                isRepairRequest);
            if (canonicalName is null)
                continue;
            if (!string.Equals(property.Name, canonicalName, StringComparison.Ordinal) ||
                !seen.Add(canonicalName))
            {
                return true;
            }
        }

        return false;
    }

    private static string? ContextAuthorityPropertyName(
        string propertyName,
        bool isRepairRequest)
    {
        if (string.Equals(propertyName, "sessionId", StringComparison.OrdinalIgnoreCase))
            return "sessionId";
        if (string.Equals(propertyName, "requestId", StringComparison.OrdinalIgnoreCase))
            return "requestId";
        if (string.Equals(propertyName, "turnNumber", StringComparison.OrdinalIgnoreCase))
            return "turnNumber";
        if (isRepairRequest && string.Equals(
                propertyName,
                "metadataDiagnosticOnly",
                StringComparison.OrdinalIgnoreCase))
        {
            return "metadataDiagnosticOnly";
        }

        return null;
    }

    private static bool ContextsMatch(
        PendingTurnSnapshotRequestContext left,
        PendingTurnSnapshotRequestContext right) =>
        left.TurnNumber == right.TurnNumber &&
        PendingTurnSnapshotAuthority.DoesPendingTurnContextIdMatch(
            left.SessionId,
            right.SessionId) &&
        PendingTurnSnapshotAuthority.DoesPendingTurnContextIdMatch(
            left.RequestId,
            right.RequestId);

    private static string DescribeContext(PendingTurnSnapshotRequestContext context) =>
        $"{context.SessionId}/{context.RequestId}/{context.TurnNumber}";

    private static bool ContextMatches(
        LiveTurnPendingSnapshotManifest manifest,
        PendingTurnSnapshotRequestContext context) =>
        manifest.TurnNumber == context.TurnNumber &&
        PendingTurnSnapshotAuthority.DoesPendingTurnContextIdMatch(
            manifest.SessionId,
            context.SessionId) &&
        PendingTurnSnapshotAuthority.DoesPendingTurnContextIdMatch(
            manifest.RequestId,
            context.RequestId);

    // Fixed original history address, not selection of its actual bytes.
    // The caller must separately verify the exact digest when opening the
    // source. Missing signed presence never becomes inferred absence.
    private static MortalHistorySnapshotCoordinate? MortalHistoryCoordinate(string realm, LiveTurnPendingSnapshotManifest manifest)
    {
        const string path = MortalLivingWorldSource.HistoryPath;
        if (realm != "mortal_world" || manifest.OriginalPathPresenceV1 is null ||
            !manifest.OriginalPathPresenceV1.TryGetValue(path, out var present))
            return null;
        if (!present) return new(false, null);
        if (!manifest.Files.TryGetValue(path, out var address) ||
            !string.Equals(address, LiveTurnPreparationService.PendingTurnSnapshotDirectory + "/" + path, StringComparison.Ordinal) ||
            !manifest.SnapshotFileHashes.TryGetValue(path, out var hash) ||
            !ReviewerBridgeWire.IsHex(hash.ToLowerInvariant(), 64))
            return null;
        return new(true, hash.ToLowerInvariant());
    }

    private static string NormalizeRealm(string? value) => value switch
    {
        "Mortal World" or "mortal_world" => "mortal_world",
        "Chaos Sea" or "chaos_sea" => "chaos_sea",
        "Shining Abode" or "shining_abode" => "shining_abode",
        _ => string.Empty
    };

    private static PendingTurnSnapshotReadResult Failure(
        IEnumerable<ValidationIssue> issues) =>
        new(false, null, Array.AsReadOnly(issues.ToArray()));

    private static void Add(
        ICollection<ValidationIssue> issues,
        string path,
        string code,
        string actual) => issues.Add(new ValidationIssue(
        path,
        IssueSeverity.Error,
        "The current pending-turn snapshot cannot provide immutable reader authority.",
        code: code,
        actor: "Client",
        section: "pending_turn_snapshot_reader",
        expected: "one current detached-authority manifest with exact signed required bytes",
        actual: actual,
        repairHint:
        "Recreate the active turn snapshot through the client; never substitute live or caller-authored bytes."));

    private sealed record PendingTurnSnapshotRequestContext(
        string SessionId,
        string RequestId,
        int TurnNumber);

    private sealed record PendingTurnSnapshotContextSource(
        string Path,
        bool IsRepairRequest);

    private sealed record PendingTurnSnapshotContextRead(
        string Path,
        PendingTurnSnapshotContextStatus Status,
        PendingTurnSnapshotRequestContext? Context);

    private sealed record PendingTurnSnapshotValidatedPathSelection(
        IReadOnlyList<string> RequiredLogicalPaths,
        IReadOnlyList<string> OptionalLogicalPaths,
        bool RequireSignedAbsenceForMissingOptionalPaths)
    {
        internal static PendingTurnSnapshotValidatedPathSelection Empty { get; } = new(
            Array.Empty<string>(),
            Array.Empty<string>(),
            false);
    }

    private enum PendingTurnSnapshotContextStatus
    {
        Missing,
        Invalid,
        DiagnosticOnly,
        Usable
    }
}

internal sealed class PendingTurnSnapshotReadAuthority
{
    private readonly string? _originalControl;
    /// <summary>Exports full validated original control DATA without granting current permission.</summary>
    internal JsonObject? ReadOriginalControl() => _originalControl is null ? null : JsonNode.Parse(_originalControl)!.AsObject();

    private readonly ReadOnlyDictionary<string, byte[]> _bytesByPath;
    private readonly ReadOnlyCollection<int> _acceptedD20EventValues;
    private readonly ReadOnlyCollection<string> _coveredLogicalPaths;
    private readonly ReadOnlyCollection<string> _absentLogicalPaths;
    private readonly ReadOnlyCollection<string> _declaredOriginalLogicalPaths;

    /// <summary>
    /// Retains selected validated snapshot bytes and separate declared inventory metadata.
    /// </summary>
    /// <param name="sessionId">
    /// Original signed session identifier.
    /// </param>
    /// <param name="requestId">
    /// Original signed request identifier.
    /// </param>
    /// <param name="snapshotToken">
    /// Exact validated manifest payload hash.
    /// </param>
    /// <param name="turnNumber">
    /// Original signed turn number.
    /// </param>
    /// <param name="realm">
    /// Validated original realm.
    /// </param>
    /// <param name="acceptedD20EventValues">
    /// Selected signed die values, or <see langword="null"/> for none.
    /// </param>
    /// <param name="bytesByPath">
    /// Selected exact snapshot bytes; these alone grant selected byte reads.
    /// </param>
    /// <param name="absentLogicalPaths">
    /// Selected paths with validated original absence.
    /// </param>
    /// <param name="declaredOriginalLogicalPaths">
    /// Declared manifest paths, or <see langword="null"/> for no additional metadata. Declaration alone grants no byte or absence authority.
    /// </param>
    internal PendingTurnSnapshotReadAuthority(
        string sessionId,
        string requestId,
        string snapshotToken,
        int turnNumber,
        string realm,
        IReadOnlyList<int>? acceptedD20EventValues,
        IReadOnlyDictionary<string, byte[]> bytesByPath,
        IReadOnlyList<string> absentLogicalPaths,
        IEnumerable<string>? declaredOriginalLogicalPaths = null,
        JsonObject? originalControl = null,
        MortalHistorySnapshotCoordinate? mortalHistorySource = null)
    {
        MortalHistorySource = mortalHistorySource;
        _originalControl = originalControl?.ToJsonString();
        SessionId = sessionId;
        RequestId = requestId;
        SnapshotToken = snapshotToken;
        TurnNumber = turnNumber;
        Realm = realm;
        _acceptedD20EventValues = Array.AsReadOnly(
            acceptedD20EventValues?.ToArray() ?? Array.Empty<int>());
        _coveredLogicalPaths = Array.AsReadOnly(
            bytesByPath.Keys.OrderBy(static path => path, StringComparer.Ordinal).ToArray());
        _absentLogicalPaths = Array.AsReadOnly(
            absentLogicalPaths.OrderBy(static path => path, StringComparer.Ordinal).ToArray());
        _declaredOriginalLogicalPaths = Array.AsReadOnly(
            (declaredOriginalLogicalPaths ?? Array.Empty<string>())
            .OrderBy(static path => path, StringComparer.Ordinal).ToArray());
        _bytesByPath = new ReadOnlyDictionary<string, byte[]>(
            bytesByPath.ToDictionary(
                pair => pair.Key,
                pair => pair.Value.ToArray(),
                StringComparer.Ordinal));
    }

    public string SessionId { get; }
    public string RequestId { get; }
    public string SnapshotToken { get; }
    public int TurnNumber { get; }
    public string Realm { get; }

    internal MortalHistorySnapshotCoordinate? MortalHistorySource { get; }
    internal IReadOnlyList<int> AcceptedD20EventValues => _acceptedD20EventValues;
    internal IReadOnlyList<string> CoveredLogicalPaths => _coveredLogicalPaths;
    internal IReadOnlyList<string> AbsentLogicalPaths => _absentLogicalPaths;
    /// <summary>
    /// Gets declared manifest paths as detached metadata, without extending selected byte or absence authority.
    /// </summary>
    internal IReadOnlyList<string> DeclaredOriginalLogicalPaths => _declaredOriginalLogicalPaths;

    public byte[] ReadRequiredBytes(string logicalPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logicalPath);
        if (!_bytesByPath.TryGetValue(logicalPath, out var bytes))
            throw new KeyNotFoundException($"Required snapshot path '{logicalPath}' was not validated.");
        return bytes.ToArray();
    }
}

// Authenticated manifest DATA only. Physical source still needs a fresh read
// and exact digest match; no filesystem path or write/canonical permission.
internal sealed record MortalHistorySnapshotCoordinate(bool Present, string? SourceSHA256);

internal sealed record PendingTurnSnapshotReadResult(
    bool Success,
    PendingTurnSnapshotReadAuthority? Snapshot,
    IReadOnlyList<ValidationIssue> Issues);

/// <summary>
/// Internal path-selection envelope for callers that need all mandatory roots plus
/// the exact signed subset of optional canonical roots. It deliberately implements
/// the frozen reader's existing third-parameter contract.
/// </summary>
internal sealed class PendingTurnSnapshotPathSelection : IReadOnlyCollection<string>
{
    private readonly ReadOnlyCollection<string> _allLogicalPaths;

    internal PendingTurnSnapshotPathSelection(
        IEnumerable<string> requiredLogicalPaths,
        IEnumerable<string> optionalLogicalPaths)
        : this(
            requiredLogicalPaths,
            optionalLogicalPaths,
            requireSignedAbsenceForMissingOptionalPaths: false)
    {
    }

    private PendingTurnSnapshotPathSelection(
        IEnumerable<string> requiredLogicalPaths,
        IEnumerable<string> optionalLogicalPaths,
        bool requireSignedAbsenceForMissingOptionalPaths)
    {
        ArgumentNullException.ThrowIfNull(requiredLogicalPaths);
        ArgumentNullException.ThrowIfNull(optionalLogicalPaths);
        RequiredLogicalPaths = Array.AsReadOnly(requiredLogicalPaths.ToArray());
        OptionalLogicalPaths = Array.AsReadOnly(optionalLogicalPaths.ToArray());
        _allLogicalPaths = Array.AsReadOnly(
            RequiredLogicalPaths.Concat(OptionalLogicalPaths).ToArray());
        RequireSignedAbsenceForMissingOptionalPaths =
            requireSignedAbsenceForMissingOptionalPaths;
    }

    internal static PendingTurnSnapshotPathSelection CreateWithObservedOptionalPaths(
        IEnumerable<string> requiredLogicalPaths,
        IEnumerable<string> optionalLogicalPaths) =>
        new(
            requiredLogicalPaths,
            optionalLogicalPaths,
            requireSignedAbsenceForMissingOptionalPaths: true);

    internal IReadOnlyList<string> RequiredLogicalPaths { get; }
    internal IReadOnlyList<string> OptionalLogicalPaths { get; }
    internal bool RequireSignedAbsenceForMissingOptionalPaths { get; }
    public int Count => _allLogicalPaths.Count;
    public IEnumerator<string> GetEnumerator() => _allLogicalPaths.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
