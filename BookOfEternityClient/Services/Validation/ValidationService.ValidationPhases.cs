using System.Runtime.ExceptionServices;
using BookOfEternityClient.Core;
using BookOfEternityClient.Models;
using Microsoft.Extensions.Logging;

namespace BookOfEternityClient.Services;

public partial class ValidationService
{
    private readonly AsyncLocal<GameStateValidationSelection?> _activeGameStateValidationSelection = new();

    /// <summary>
    /// Executes selected phases under the caller's admission, deferring reporting for a pending-snapshot proof.
    /// </summary>
    /// <param name="selection">
    /// Exact game-state phase and file selection.
    /// </param>
    /// <param name="metaControlShapesOnly">
    /// Whether to run only the existing Meta control-shape component.
    /// </param>
    /// <param name="acceptedStoryAppend">
    /// Optional accepted QTE story proof.
    /// </param>
    /// <param name="jointStoryProof">
    /// Optional Mortal joint story proof.
    /// </param>
    /// <returns>
    /// Ordered issues; a pending-snapshot caller must verify and close before publishing them.
    /// </returns>
    private async Task<List<ValidationIssue>> ValidateGameStateCoreAsync(
        GameStateValidationSelection selection, bool metaControlShapesOnly, StoryService.AcceptedStoryAppend? acceptedStoryAppend,
        StoryService.MortalJointStoryProof? jointStoryProof)
    {
        using var innerTiming1 = _fs.MeasureOperation("GameState.ValidateCoreAsync");
        ArgumentNullException.ThrowIfNull(selection);
        var previousSelection = _activeGameStateValidationSelection.Value;
        var previousGuardianPolicyContext =
            _gameStateValidationGuardianPolicyContextCache.Value;
        var previousGuardianProjectTrackerPolicyContext =
            _gameStateValidationGuardianProjectTrackerPolicyContextCache.Value;
        _activeGameStateValidationSelection.Value = selection;
        _gameStateValidationGuardianPolicyContextCache.Value = null;
        _gameStateValidationGuardianProjectTrackerPolicyContextCache.Value = null;

        try
        {
#if DEBUG
            using var diagnosticOverride = _fs.BrowserDiagnosticSnapshotOverride(_prevalidatedPendingTurnSnapshotOverride != null);
#endif
            _knownCanonicalFactionIdsCache = null;
            _knownCanonicalFactionNamesCache = null;

            var issues = new List<ValidationIssue>();
            var phases = selection.Phases;

            if (metaControlShapesOnly)
                await RunMetaControlShapeReadPhaseAsync(issues);
            else
            {
                await RunCoreValidationPhasesAsync(phases, issues);
                await RunActorAndStateValidationPhasesAsync(phases, issues);
                await RunLifecycleValidationPhasesAsync(phases, issues, acceptedStoryAppend, jointStoryProof);
            }

            if (_pendingSnapshotInvocation.Value == null) LogValidationErrors(issues);
            return issues;
        }
        finally
        {
            _gameStateValidationGuardianPolicyContextCache.Value =
                previousGuardianPolicyContext;
            _gameStateValidationGuardianProjectTrackerPolicyContextCache.Value =
                previousGuardianProjectTrackerPolicyContext;
            _activeGameStateValidationSelection.Value = previousSelection;
        }
    }

    private bool _gameStateSourceReadActive, _gameStateSourceReadInvalidated;

    // Closed, contiguous original actor validators, in their existing order.
    private const GameStateValidationPhase ActorSourceReadPhases =
        GameStateValidationPhase.PlayerStateFiles | GameStateValidationPhase.NpcStateFiles |
        GameStateValidationPhase.SkillContractConsistency | GameStateValidationPhase.TrainingShowcases;

    private static bool IsActorSourceReadBlock(GameStateValidationPhase phases) =>
        phases != GameStateValidationPhase.None && (phases & ~ActorSourceReadPhases) == 0;

    // Closed contiguous accepted-state read-only completeness checks; the
    // original validators still own all typed domain and source semantics.
    private const GameStateValidationPhase MaterializationSourceReadPhases =
        GameStateValidationPhase.AcceptedTurnActorMaterializationCompleteness |
        GameStateValidationPhase.AcceptedTurnFactionMaterializationCompleteness |
        GameStateValidationPhase.AcceptedTurnLocationMaterializationCompleteness |
        GameStateValidationPhase.AcceptedTurnItemMaterializationCompleteness |
        GameStateValidationPhase.AcceptedTurnEffectMaterializationCompleteness |
        GameStateValidationPhase.AcceptedTurnWoundMaterializationCompleteness;

    private static bool IsMaterializationSourceReadBlock(GameStateValidationPhase phases) =>
        phases != GameStateValidationPhase.None && (phases & ~MaterializationSourceReadPhases) == 0;

    /// <summary>Runs only selected read-only source phases under their actual browser reservation.</summary>
    /// <param name="phase">Exact RequiredFields, CrossReferences, MetaMisc, RealmSegregation, ordinary ClientOwnedControlFiles, closed actor-source mask or closed accepted-materialization mask; arbitrary validators are never admitted.</param>
    /// <param name="issues">Destination receiving ordered findings only after successful physical closing.</param>
    private async Task RunReusableGameStateSourcePhaseAsync(GameStateValidationPhase phase, List<ValidationIssue> issues)
    {
        var invocation = _worldValidationInvocation.Value;
        // Ordinary/held/draft routes and Guardian completion retain their existing reader owners.
        var actorBlock = IsActorSourceReadBlock(phase);
        var materializationBlock = IsMaterializationSourceReadBlock(phase);
        if (invocation is not { GameStateSourceReserved: true } ||
            _guardianMusingsPublication.Value is { Enabled: true, Completion: not null } ||
            actorBlock && !_fs.ActorGameStateSourceReadReuseEnabled ||
            materializationBlock && !_fs.MaterializationGameStateSourceReadReuseEnabled)
        {
            await RunOriginalGameStateSourcePhaseAsync(phase, issues);
            return;
        }
        lock (_worldReadGate)
        {
            if (!ReferenceEquals(_worldReservation, invocation) || invocation.Closed ||
                _gameStateSourceReadActive || _worldReadPhase != null || _metaControlShapeReadPhase != null || _worldOverrideMutations != 0)
                throw new InvalidOperationException("Game-state source validation cannot enter its read phase.");
            _gameStateSourceReadActive = true;
            _gameStateSourceReadInvalidated = false;
        }
        var manifest = _prevalidatedPendingTurnSnapshotOverride;
        FileSystemManager.WorldValidationReadScope? physical = null;
        HashSet<string>? previousIds = null, previousNames = null;
        var previousPolicy = _gameStateValidationGuardianPolicyContextCache.Value;
        var previousProjects = _gameStateValidationGuardianProjectTrackerPolicyContextCache.Value;
        var isolated = false;
        // Skill reference identity replaces matching legacy issues in-place.
        // Preserve the complete pre-block ordered list and publish its corrected
        // copy only after the single original read reservation closes.
        var preservePriorIssues = actorBlock || materializationBlock;
        var localIssues = preservePriorIssues ? new List<ValidationIssue>(issues) : new List<ValidationIssue>();
        Exception? primary = null;
        try
        {
            physical = _fs.BeginGameStateSourceReadReservation();
            if (physical == null)
            {
                await RunOriginalGameStateSourcePhaseAsync(phase, issues);
                return;
            }
            await physical.OpenAsync();
            physical.RequireCurrent();
            lock (_worldReadGate)
            {
                previousIds = _knownCanonicalFactionIdsCache;
                previousNames = _knownCanonicalFactionNamesCache;
                _knownCanonicalFactionIdsCache = null;
                _knownCanonicalFactionNamesCache = null;
                _gameStateValidationGuardianPolicyContextCache.Value = null;
                _gameStateValidationGuardianProjectTrackerPolicyContextCache.Value = null;
                isolated = true;
            }
            await DispatchGameStateSourcePhaseAsync(phase, localIssues);
            RequireWorldCacheAccess();
            if (_gameStateSourceReadInvalidated || !ReferenceEquals(manifest, _prevalidatedPendingTurnSnapshotOverride))
                throw new IOException("Original game-state source snapshot changed before issue publication.");
            physical.RequireFullEndProof();
            physical.RequireNoPublicationDebt();
        }
        catch (Exception error) { primary = error; }
        finally
        {
            if (isolated)
            {
                lock (_worldReadGate)
                {
                    _knownCanonicalFactionIdsCache = previousIds;
                    _knownCanonicalFactionNamesCache = previousNames;
                    _gameStateValidationGuardianPolicyContextCache.Value = previousPolicy;
                    _gameStateValidationGuardianProjectTrackerPolicyContextCache.Value = previousProjects;
                }
            }
            try { if (physical != null) await physical.DisposeAsync(); }
            catch (Exception close)
            {
                if (primary == null) primary = close;
                else try { primary.Data["GameStateSourcePhase.CloseFailure"] = close; } catch { }
            }
            finally { lock (_worldReadGate) _gameStateSourceReadActive = false; }
        }
        if (primary != null) ExceptionDispatchInfo.Capture(primary).Throw();
        physical!.RequireOwnerAfterClose();
        RequireWorldCacheAccess();
        if (_gameStateSourceReadInvalidated || !ReferenceEquals(manifest, _prevalidatedPendingTurnSnapshotOverride))
            throw new IOException("Original game-state source snapshot changed before issue publication.");
        if (preservePriorIssues) issues.Clear();
        issues.AddRange(localIssues);
    }

    /// <summary>Preserves the previous completed-Guardian or ordinary DATA adapter route.</summary>
    /// <param name="phase">The same exact closed phase.</param>
    /// <param name="issues">Original ordered destination for unsupported reservation contexts.</param>
    private async Task RunOriginalGameStateSourcePhaseAsync(GameStateValidationPhase phase, List<ValidationIssue> issues)
    {
        // RequiredFields retains its original direct read route outside an
        // eligible browser reservation. Control phases are already inside their
        // original DATA adapter; do not acquire it twice.
        if (phase is GameStateValidationPhase.RequiredFields or GameStateValidationPhase.RealmSegregation or GameStateValidationPhase.ClientOwnedControlFiles ||
            IsActorSourceReadBlock(phase) || IsMaterializationSourceReadBlock(phase) ||
            _guardianMusingsPublication.Value is { Enabled: true, Completion: not null })
            await DispatchGameStateSourcePhaseAsync(phase, issues);
        else await _fs.ReadGameStateDataAsync(async () => { await DispatchGameStateSourcePhaseAsync(phase, issues); return true; });
    }

    /// <summary>Dispatches exactly the supported original read-only validators.</summary>
    /// <param name="phase">A single supported source phase.</param>
    /// <param name="issues">Ordered findings owned by this invocation.</param>
    /// <returns>The actual original validation work.</returns>
    private Task DispatchGameStateSourcePhaseAsync(GameStateValidationPhase phase, List<ValidationIssue> issues) => phase switch
    {
        GameStateValidationPhase.RequiredFields => ValidateRequiredFields(issues),
        GameStateValidationPhase.CrossReferences => ValidateCrossReferences(issues),
        GameStateValidationPhase.MetaMiscStateFiles => ValidateMetaMiscStateFiles(issues),
        GameStateValidationPhase.RealmSegregation => ValidateRealmSegregationAsync(issues),
        GameStateValidationPhase.ClientOwnedControlFiles => ValidateClientOwnedControlFilesAsync(issues),
        var actor when IsActorSourceReadBlock(actor) => RunOriginalActorSourceReadBlockAsync(actor, issues),
        var materialization when IsMaterializationSourceReadBlock(materialization) =>
            RunOriginalMaterializationSourceReadBlockAsync(materialization, issues),
        _ => throw new ArgumentOutOfRangeException(nameof(phase), phase, "Unsupported game-state source phase.")
    };

    private bool IsGameStateValidationInProgress
        => _activeGameStateValidationSelection.Value != null;

    private bool ShouldValidateStateFile(string relativePath)
        => _activeGameStateValidationSelection.Value?.IncludesStateFile(relativePath) ?? true;

    private async Task RunCoreValidationPhasesAsync(
        GameStateValidationPhase phases,
        List<ValidationIssue> issues)
    {
        if (phases.Includes(GameStateValidationPhase.JsonIntegrity))
        {
#if DEBUG
            using var diagnosticPhase = _fs.BrowserDiagnosticLogical("JsonIntegrity", null);
#endif
            using var innerTiming2 = _fs.MeasureOperation("GameState.JsonIntegrity");
            await ValidateJsonIntegrity(issues);
        }
        if (phases.Includes(GameStateValidationPhase.RequiredFiles))
        {
#if DEBUG
            using var diagnosticPhase = _fs.BrowserDiagnosticLogical("RequiredFiles", null);
#endif
            using var innerTiming3 = _fs.MeasureOperation("GameState.RequiredFiles");
            ValidateRequiredFiles(issues);
        }
        if (phases.Includes(GameStateValidationPhase.RequiredFields))
        {
#if DEBUG
            using var diagnosticPhase = _fs.BrowserDiagnosticLogical("RequiredFields", null);
#endif
            using var innerTiming4 = _fs.MeasureOperation("GameState.RequiredFields");
            await RunReusableGameStateSourcePhaseAsync(GameStateValidationPhase.RequiredFields, issues);
        }
        if (phases.Includes(GameStateValidationPhase.LoreBootstrapRequiredFiles))
        {
#if DEBUG
            using var diagnosticPhase = _fs.BrowserDiagnosticLogical("LoreBootstrapRequiredFiles", null);
#endif
            using var innerTiming5 = _fs.MeasureOperation("GameState.LoreBootstrapRequiredFiles");
            await ValidateLoreBootstrapRequiredFilesAsync(issues);
        }
        if (phases.Includes(GameStateValidationPhase.MortalBootstrapPlayerVisibleNames))
        {
#if DEBUG
            using var diagnosticPhase = _fs.BrowserDiagnosticLogical("MortalBootstrapPlayerVisibleNames", null);
#endif
            using var innerTiming6 = _fs.MeasureOperation("GameState.MortalBootstrapPlayerVisibleNames");
            await ValidateMortalBootstrapPlayerVisibleNamesAsync(issues);
        }
        if (phases.Includes(GameStateValidationPhase.MortalBootstrapContentAnchors))
        {
#if DEBUG
            using var diagnosticPhase = _fs.BrowserDiagnosticLogical("MortalBootstrapContentAnchors", null);
#endif
            using var innerTiming7 = _fs.MeasureOperation("GameState.MortalBootstrapContentAnchors");
            await ValidateMortalBootstrapContentAnchorsAsync(issues);
        }
        if (phases.Includes(GameStateValidationPhase.CrossReferences))
        {
#if DEBUG
            using var diagnosticPhase = _fs.BrowserDiagnosticLogical("CrossReferences", null);
#endif
            using var innerTiming8 = _fs.MeasureOperation("GameState.CrossReferences");
            await RunReusableGameStateSourcePhaseAsync(GameStateValidationPhase.CrossReferences, issues);
        }
        if (phases.Includes(GameStateValidationPhase.RivalAndResidentCrossReferences) &&
            !phases.Includes(GameStateValidationPhase.CrossReferences))
        {
#if DEBUG
            using var diagnosticPhase = _fs.BrowserDiagnosticLogical("RivalAndResidentCrossReferences", null);
#endif
            using var innerTiming9 = _fs.MeasureOperation("GameState.RivalAndResidentCrossReferences");
            await ValidateRivalAndResidentCrossReferencesAsync(issues);
        }
        if (phases.Includes(GameStateValidationPhase.SoulStateConsistency))
        {
#if DEBUG
            using var diagnosticPhase = _fs.BrowserDiagnosticLogical("SoulStateConsistency", null);
#endif
            using var innerTiming10 = _fs.MeasureOperation("GameState.SoulStateConsistency");
            await ValidateSoulStateConsistency(issues);
        }
    }

    /// <summary>Original contiguous actor-source validation order, with no mutation or nested read lifetime.</summary>
    private async Task RunOriginalActorSourceReadBlockAsync(
        GameStateValidationPhase phases, List<ValidationIssue> issues)
    {
        if (phases.Includes(GameStateValidationPhase.PlayerStateFiles))
        {
#if DEBUG
            using var diagnosticPhase = _fs.BrowserDiagnosticLogical("PlayerStateFiles", null);
#endif
            using var innerTiming11 = _fs.MeasureOperation("GameState.PlayerStateFiles");
            await ValidatePlayerStateFiles(issues);
        }
        if (phases.Includes(GameStateValidationPhase.NpcStateFiles))
        {
#if DEBUG
            using var diagnosticPhase = _fs.BrowserDiagnosticLogical("NpcStateFiles", null);
#endif
            using var innerTiming12 = _fs.MeasureOperation("GameState.NpcStateFiles");
            await ValidateNpcStateFiles(issues);
        }
        if (phases.Includes(GameStateValidationPhase.SkillContractConsistency))
        {
#if DEBUG
            using var diagnosticPhase = _fs.BrowserDiagnosticLogical("SkillContractConsistency", null);
#endif
            using var innerTiming13 = _fs.MeasureOperation("GameState.SkillContractConsistency");
            await ValidateSkillContractConsistencyAsync(issues);
        }
        if (phases.Includes(GameStateValidationPhase.SkillContractConsistency) ||
            phases.Includes(GameStateValidationPhase.PlayerStateFiles))
        {
            await ValidateSkillReferenceIdentityAsync(phases, issues);
        }
        if (phases.Includes(GameStateValidationPhase.TrainingShowcases))
        {
#if DEBUG
            using var diagnosticPhase = _fs.BrowserDiagnosticLogical("TrainingShowcases", null);
#endif
            using var innerTiming14 = _fs.MeasureOperation("GameState.TrainingShowcases");
            await ValidateTrainingShowcasesAsync(issues);
        }
    }

    private async Task RunActorAndStateValidationPhasesAsync(
        GameStateValidationPhase phases,
        List<ValidationIssue> issues)
    {
        var actorPhases = phases & ActorSourceReadPhases;
        if (actorPhases != GameStateValidationPhase.None)
            await RunReusableGameStateSourcePhaseAsync(actorPhases, issues);
        if (phases.Includes(GameStateValidationPhase.WorldQuestCombatFactionStateFiles))
        {
#if DEBUG
            using var diagnosticPhase = _fs.BrowserDiagnosticLogical("WorldQuestCombatFactionStateFiles", null);
#endif
            using var innerTiming15 = _fs.MeasureOperation("GameState.WorldQuestCombatFactionStateFiles");
            await ValidateWorldQuestCombatFactionStateFiles(issues);
        }
        if (phases.Includes(GameStateValidationPhase.MetaMiscStateFiles))
        {
#if DEBUG
            using var diagnosticPhase = _fs.BrowserDiagnosticLogical("MetaMiscStateFiles", null);
#endif
            using var innerTiming16 = _fs.MeasureOperation("GameState.MetaMiscStateFiles");
            await RunReusableGameStateSourcePhaseAsync(GameStateValidationPhase.MetaMiscStateFiles, issues);
        }
        else if (phases.Includes(GameStateValidationPhase.GuardianProjectStateFiles))
        {
#if DEBUG
            using var diagnosticPhase = _fs.BrowserDiagnosticLogical("GuardianProjectStateFiles", null);
#endif
            using var innerTiming17 = _fs.MeasureOperation("GameState.GuardianProjectStateFiles");
            await ValidateGuardianProjectStateFilesAsync(issues);
        }
        var materializationPhases = phases & MaterializationSourceReadPhases;
        if (materializationPhases != GameStateValidationPhase.None)
            await RunReusableGameStateSourcePhaseAsync(materializationPhases, issues);
        if (phases.Includes(GameStateValidationPhase.AfterlifeSpiritualConflictState))
        {
#if DEBUG
            using var diagnosticPhase = _fs.BrowserDiagnosticLogical("AfterlifeSpiritualConflictState", null);
#endif
            using var innerTiming24 = _fs.MeasureOperation("GameState.AfterlifeSpiritualConflictState");
            await ValidateAfterlifeSpiritualConflictStateAsync(issues);
        }
        if (phases.Includes(GameStateValidationPhase.SourceOfLightCapstoneGlobalState))
        {
#if DEBUG
            using var diagnosticPhase = _fs.BrowserDiagnosticLogical("SourceOfLightCapstoneGlobalState", null);
#endif
            using var innerTiming25 = _fs.MeasureOperation("GameState.SourceOfLightCapstoneGlobalState");
            await ValidateSourceOfLightCapstoneGlobalStateAsync(issues);
        }
        if (phases.Includes(GameStateValidationPhase.ShiningLeadershipHeadReferences))
        {
#if DEBUG
            using var diagnosticPhase = _fs.BrowserDiagnosticLogical("ShiningLeadershipHeadReferences", null);
#endif
            using var innerTiming26 = _fs.MeasureOperation("GameState.ShiningLeadershipHeadReferences");
            await ValidateShiningLeadershipHeadReferencesAsync(issues);
        }
    }

    /// <summary>Original accepted completeness checks, read-only and in the existing order.</summary>
    private async Task RunOriginalMaterializationSourceReadBlockAsync(
        GameStateValidationPhase phases, List<ValidationIssue> issues)
    {
        if (phases.Includes(GameStateValidationPhase.AcceptedTurnActorMaterializationCompleteness))
        {
#if DEBUG
            using var diagnosticPhase = _fs.BrowserDiagnosticLogical("AcceptedTurnActorMaterializationCompleteness", null);
#endif
            using var innerTiming18 = _fs.MeasureOperation("GameState.AcceptedTurnActorMaterializationCompleteness");
            await ValidateAcceptedTurnActorMaterializationCompletenessAsync(issues);
        }
        if (phases.HasFlag(
                GameStateValidationPhase.AcceptedTurnFactionMaterializationCompleteness))
        {
#if DEBUG
            using var diagnosticPhase = _fs.BrowserDiagnosticLogical("AcceptedTurnFactionMaterializationCompleteness", null);
#endif
            using var innerTiming19 = _fs.MeasureOperation("GameState.AcceptedTurnFactionMaterializationCompleteness");
            await ValidateAcceptedTurnFactionMaterializationCompletenessAsync(issues);
        }
        if (phases.HasFlag(
                GameStateValidationPhase.AcceptedTurnLocationMaterializationCompleteness))
        {
#if DEBUG
            using var diagnosticPhase = _fs.BrowserDiagnosticLogical("AcceptedTurnLocationMaterializationCompleteness", null);
#endif
            using var innerTiming20 = _fs.MeasureOperation("GameState.AcceptedTurnLocationMaterializationCompleteness");
            await ValidateAcceptedTurnCanonicalMortalLocationMaterializationAsync(issues);
        }
        if (phases.HasFlag(
                GameStateValidationPhase.AcceptedTurnItemMaterializationCompleteness))
        {
#if DEBUG
            using var diagnosticPhase = _fs.BrowserDiagnosticLogical("AcceptedTurnItemMaterializationCompleteness", null);
#endif
            using var innerTiming21 = _fs.MeasureOperation("GameState.AcceptedTurnItemMaterializationCompleteness");
            await ValidateAcceptedTurnCanonicalMortalItemMaterializationAsync(issues, null);
        }
        if (phases.HasFlag(
                GameStateValidationPhase.AcceptedTurnEffectMaterializationCompleteness))
        {
#if DEBUG
            using var diagnosticPhase = _fs.BrowserDiagnosticLogical("AcceptedTurnEffectMaterializationCompleteness", null);
#endif
            using var innerTiming22 = _fs.MeasureOperation("GameState.AcceptedTurnEffectMaterializationCompleteness");
            await ValidateAcceptedTurnCanonicalEffectMaterializationAsync(issues, null);
        }
        if (phases.HasFlag(
                GameStateValidationPhase.AcceptedTurnWoundMaterializationCompleteness))
        {
#if DEBUG
            using var diagnosticPhase = _fs.BrowserDiagnosticLogical("AcceptedTurnWoundMaterializationCompleteness", null);
#endif
            using var innerTiming23 = _fs.MeasureOperation("GameState.AcceptedTurnWoundMaterializationCompleteness");
            await ValidateAcceptedTurnCanonicalWoundMaterializationAsync(
                issues,
                writeLease: null);
        }
    }

    private async Task RunLifecycleValidationPhasesAsync(
        GameStateValidationPhase phases,
        List<ValidationIssue> issues,
        StoryService.AcceptedStoryAppend? acceptedStoryAppend, StoryService.MortalJointStoryProof? jointStoryProof)
    {
        if (phases.Includes(GameStateValidationPhase.LifeEvaluationRewardCycle))
        {
#if DEBUG
            using var diagnosticPhase = _fs.BrowserDiagnosticLogical("LifeEvaluationRewardCycle", null);
#endif
            using var innerTiming27 = _fs.MeasureOperation("GameState.LifeEvaluationRewardCycle");
            await ValidateLifeEvaluationRewardCycleAsync(issues);
        }
        if (phases.Includes(GameStateValidationPhase.NoLifeEvaluationRewardsOnTriggerTurn))
        {
#if DEBUG
            using var diagnosticPhase = _fs.BrowserDiagnosticLogical("NoLifeEvaluationRewardsOnTriggerTurn", null);
#endif
            using var innerTiming28 = _fs.MeasureOperation("GameState.NoLifeEvaluationRewardsOnTriggerTurn");
            await ValidateNoLifeEvaluationRewardsOnTriggerTurnAsync(issues);
        }
        if (phases.Includes(GameStateValidationPhase.GuardianResonancePowerEvents))
        {
#if DEBUG
            using var diagnosticPhase = _fs.BrowserDiagnosticLogical("GuardianResonancePowerEvents", null);
#endif
            using var innerTiming29 = _fs.MeasureOperation("GameState.GuardianResonancePowerEvents");
            await ValidateGuardianResonancePowerEventsAsync(issues);
        }
        if (phases.Includes(GameStateValidationPhase.ShiningTreasuryClientOwnedState))
        {
#if DEBUG
            using var diagnosticPhase = _fs.BrowserDiagnosticLogical("ShiningTreasuryClientOwnedState", null);
#endif
            using var innerTiming30 = _fs.MeasureOperation("GameState.ShiningTreasuryClientOwnedState");
            await ValidateShiningTreasuryClientOwnedStateAsync(issues);
        }
        if (phases.Includes(GameStateValidationPhase.AfterlifeActiveThreatPreTurnContinuity))
        {
#if DEBUG
            using var diagnosticPhase = _fs.BrowserDiagnosticLogical("AfterlifeActiveThreatPreTurnContinuity", null);
#endif
            using var innerTiming31 = _fs.MeasureOperation("GameState.AfterlifeActiveThreatPreTurnContinuity");
            await ValidateAfterlifeActiveThreatPreTurnContinuityAsync(issues);
        }
        if (phases.Includes(GameStateValidationPhase.AfterlifeGlobalFlagPreTurnContinuity))
        {
#if DEBUG
            using var diagnosticPhase = _fs.BrowserDiagnosticLogical("AfterlifeGlobalFlagPreTurnContinuity", null);
#endif
            using var innerTiming32 = _fs.MeasureOperation("GameState.AfterlifeGlobalFlagPreTurnContinuity");
            await ValidateAfterlifeGlobalFlagPreTurnContinuityAsync(issues);
        }
        if (phases.Includes(GameStateValidationPhase.ClientOwnedControlFiles))
        {
#if DEBUG
            using var diagnosticPhase = _fs.BrowserDiagnosticLogical("ClientOwnedControlFiles", null);
#endif
            using var innerTiming33 = _fs.MeasureOperation("GameState.ClientOwnedControlFiles");
            var originalOnly = jointStoryProof != null ||
                _guardianMusingsPublication.Value is { Enabled: true, Completion: not null };
            // Accepted-story and joint proof consumers retain their existing
            // original nested authority route, not this closed no-argument phase.
            var useSourceReservation = !originalOnly && acceptedStoryAppend == null &&
                _fs.ControlGameStateDataReuseEnabled;
            await _fs.ReadControlGameStateDataAsync(realm: false, originalOnly: originalOnly,
                () => useSourceReservation
                    ? RunReusableGameStateSourcePhaseAsync(GameStateValidationPhase.ClientOwnedControlFiles, issues)
                    : ValidateClientOwnedControlFilesAsync(issues, acceptedStoryAppend, jointStoryProof));
        }
        if (phases.Includes(GameStateValidationPhase.RealmSegregation))
        {
#if DEBUG
            using var diagnosticPhase = _fs.BrowserDiagnosticLogical("RealmSegregation", null);
#endif
            using var innerTiming34 = _fs.MeasureOperation("GameState.RealmSegregation");
            var originalOnly = _guardianMusingsPublication.Value is { Enabled: true, Completion: not null };
            await _fs.ReadControlGameStateDataAsync(realm: true, originalOnly: originalOnly,
                () => originalOnly || !_fs.ControlGameStateDataReuseEnabled
                    ? ValidateRealmSegregationAsync(issues)
                    : RunReusableGameStateSourcePhaseAsync(GameStateValidationPhase.RealmSegregation, issues));
        }
    }

    private void LogValidationErrors(List<ValidationIssue> issues)
    {
        foreach (var issue in issues.Where(i => i.Severity == IssueSeverity.Error))
            _logger.LogWarning("Ошибка валидации: [{File}] {Message}", issue.FilePath, issue.Message);
    }
}
