using BookOfEternityClient.Core;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace BookOfEternityClient.Services;

internal sealed class CanonicalBeforeImage
{
    private readonly byte[]? _bytes;

    internal CanonicalBeforeImage(bool existed, byte[]? bytes)
    {
        if (existed == (bytes == null))
        {
            throw new ArgumentException(
                "A present path requires exact bytes and an absent path requires null bytes.",
                nameof(bytes));
        }

        Existed = existed;
        _bytes = bytes?.ToArray();
        Fingerprint = CreateFingerprint(existed, _bytes);
    }

    internal bool Existed { get; }

    internal byte[]? Bytes => _bytes?.ToArray();

    internal string Fingerprint { get; }

    private static string CreateFingerprint(bool existed, byte[]? bytes)
    {
        var prefix = Encoding.UTF8.GetBytes(existed ? "present\0" : "missing\0");
        var payload = new byte[prefix.Length + (bytes?.Length ?? 0)];
        prefix.CopyTo(payload, 0);
        bytes?.CopyTo(payload, prefix.Length);
        return "sha256:" + Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();
    }
}

internal sealed record AcceptedMechanicsAuthorityFingerprints(
    string Definitions,
    string Owners,
    string ResourceState,
    string ResourceHistory,
    string EffectSources,
    string EffectTargets,
    string EffectCarriers,
    string EffectIdentityIndex,
    string AcceptedEvents,
    string Commands,
    string Pending,
    string InternalInputs,
    string WoundCarriers,
    string WoundIdentityIndex,
    string WoundHistory)
{
    internal IEnumerable<KeyValuePair<string, string>> Enumerate()
    {
        yield return new("definitions", Definitions);
        yield return new("owners", Owners);
        yield return new("resourceState", ResourceState);
        yield return new("resourceHistory", ResourceHistory);
        yield return new("effectSources", EffectSources);
        yield return new("effectTargets", EffectTargets);
        yield return new("effectCarriers", EffectCarriers);
        yield return new("effectIdentityIndex", EffectIdentityIndex);
        yield return new("acceptedEvents", AcceptedEvents);
        yield return new("commands", Commands);
        yield return new("pending", Pending);
        yield return new("internalInputs", InternalInputs);
        yield return new("woundCarriers", WoundCarriers);
        yield return new("woundIdentityIndex", WoundIdentityIndex);
        yield return new("woundHistory", WoundHistory);
    }

    internal void Validate()
    {
        foreach (var pair in Enumerate())
        {
            if (!ResourceMaterializationContract.IsAuthorityFingerprint(pair.Value))
            {
                throw new ArgumentException(
                    $"Accepted mechanics authority fingerprint '{pair.Key}' is invalid.",
                    nameof(AcceptedMechanicsAuthorityFingerprints));
            }
        }
    }
}

internal sealed class AcceptedMechanicsPlanBinding
{
    private readonly JsonObject _acceptedEvents;
    private readonly JsonObject _resourceCommands;
    private readonly JsonObject _effectCommands;
    private readonly JsonObject _pendingInput;
    private readonly JsonObject _internalInputs;
    private readonly JsonObject? _woundCommands;
    private readonly WoundAcceptedTurnInput? _woundInput;
    private readonly Dictionary<string, CanonicalBeforeImage> _beforeImages;
    private readonly ReadOnlyDictionary<string, CanonicalBeforeImage> _readOnlyBeforeImages;

    internal AcceptedMechanicsPlanBinding(
        string sessionId,
        string requestId,
        string snapshotToken,
        string realm,
        int turn,
        JsonObject acceptedEvents,
        JsonObject resourceCommands,
        JsonObject effectCommands,
        JsonObject pendingInput,
        JsonObject internalInputs,
        AcceptedMechanicsAuthorityFingerprints authorityFingerprints,
        IReadOnlyDictionary<string, CanonicalBeforeImage> beforeImages,
        JsonObject? woundCommands = null,
        WoundAcceptedTurnInput? woundInput = null)
    {
        SessionId = RequireExact(sessionId, nameof(sessionId));
        RequestId = RequireExact(requestId, nameof(requestId));
        SnapshotToken = RequireExact(snapshotToken, nameof(snapshotToken));
        Realm = realm is "mortal_world" or "chaos_sea" or "shining_abode"
            ? realm
            : throw new ArgumentOutOfRangeException(nameof(realm));
        if (turn <= 0)
            throw new ArgumentOutOfRangeException(nameof(turn));
        Turn = turn;
        _acceptedEvents = Clone(acceptedEvents, nameof(acceptedEvents));
        _resourceCommands = Clone(resourceCommands, nameof(resourceCommands));
        _effectCommands = Clone(effectCommands, nameof(effectCommands));
        _pendingInput = Clone(pendingInput, nameof(pendingInput));
        _internalInputs = Clone(internalInputs, nameof(internalInputs));
        _woundCommands = woundCommands?.DeepClone().AsObject();
        _woundInput = WoundAcceptedTurnData.CloneInput(woundInput);
        AuthorityFingerprints = authorityFingerprints ??
            throw new ArgumentNullException(nameof(authorityFingerprints));
        AuthorityFingerprints.Validate();
        _beforeImages = CloneBeforeImages(beforeImages);
        _readOnlyBeforeImages = new ReadOnlyDictionary<string, CanonicalBeforeImage>(
            _beforeImages);
    }

    internal string SessionId { get; }

    internal string RequestId { get; }

    internal string SnapshotToken { get; }

    internal string Realm { get; }

    internal int Turn { get; }

    internal JsonObject AcceptedEvents => _acceptedEvents.DeepClone().AsObject();

    internal JsonObject ResourceCommands => _resourceCommands.DeepClone().AsObject();

    internal JsonObject EffectCommands => _effectCommands.DeepClone().AsObject();

    internal JsonObject PendingInput => _pendingInput.DeepClone().AsObject();

    internal JsonObject InternalInputs => _internalInputs.DeepClone().AsObject();

    internal JsonObject? WoundCommands => _woundCommands?.DeepClone().AsObject();

    internal WoundAcceptedTurnInput? WoundInput =>
        WoundAcceptedTurnData.CloneInput(_woundInput);

    internal AcceptedMechanicsAuthorityFingerprints AuthorityFingerprints { get; }

    internal IReadOnlyDictionary<string, CanonicalBeforeImage> BeforeImages =>
        CloneReadOnlyBeforeImages(_readOnlyBeforeImages);

    private static string RequireExact(string value, string parameterName) =>
        ResourceMaterializationContract.IsExactIdentifier(value)
            ? value
            : throw new ArgumentException("Expected an exact non-empty identifier.", parameterName);

    private static JsonObject Clone(JsonObject value, string parameterName) =>
        (value ?? throw new ArgumentNullException(parameterName)).DeepClone().AsObject();

    private static Dictionary<string, CanonicalBeforeImage> CloneBeforeImages(
        IReadOnlyDictionary<string, CanonicalBeforeImage> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var clone = new Dictionary<string, CanonicalBeforeImage>(StringComparer.Ordinal);
        foreach (var pair in values)
        {
            ValidatePath(pair.Key, nameof(values));
            ArgumentNullException.ThrowIfNull(pair.Value);
            clone.Add(pair.Key, new CanonicalBeforeImage(pair.Value.Existed, pair.Value.Bytes));
        }
        return clone;
    }

    internal static IReadOnlyDictionary<string, CanonicalBeforeImage> CloneReadOnlyBeforeImages(
        IReadOnlyDictionary<string, CanonicalBeforeImage> values) =>
        new ReadOnlyDictionary<string, CanonicalBeforeImage>(
            values.ToDictionary(
                static pair => pair.Key,
                static pair => new CanonicalBeforeImage(pair.Value.Existed, pair.Value.Bytes),
                StringComparer.Ordinal));

    internal static void ValidatePath(string path, string parameterName)
    {
        if (string.IsNullOrWhiteSpace(path) ||
            !string.Equals(path, path.Trim(), StringComparison.Ordinal) ||
            path.StartsWith("/", StringComparison.Ordinal) ||
            Path.IsPathRooted(path) ||
            path.Contains('\\') ||
            path.Split('/').Any(static segment => segment is "" or "." or ".."))
        {
            throw new ArgumentException(
                "Expected a normalized repository-relative canonical path.",
                parameterName);
        }
    }
}

internal sealed class AcceptedMechanicsInput
{
    private readonly AcceptedMechanicsPlanBinding _binding;
    private readonly ValidationIssue[] _validationIssues;

    internal AcceptedMechanicsInput(
        string SessionId,
        string RequestId,
        string SnapshotToken,
        string Realm,
        int Turn,
        JsonObject AcceptedEvents,
        JsonObject ResourceCommands,
        JsonObject EffectCommands,
        JsonObject PendingInput,
        JsonObject InternalInputs,
        AcceptedMechanicsAuthorityFingerprints AuthorityFingerprints,
        IReadOnlyDictionary<string, CanonicalBeforeImage> BeforeImages,
        IReadOnlyList<ValidationIssue> ValidationIssues,
        AcceptedMechanicsPlanningContext? PlanningContext = null,
        JsonObject? WoundCommands = null,
        WoundAcceptedTurnInput? WoundInput = null)
    {
        _binding = new AcceptedMechanicsPlanBinding(
            SessionId,
            RequestId,
            SnapshotToken,
            Realm,
            Turn,
            AcceptedEvents,
            ResourceCommands,
            EffectCommands,
            PendingInput,
            InternalInputs,
            AuthorityFingerprints,
            BeforeImages,
            WoundCommands,
            WoundInput);
        ArgumentNullException.ThrowIfNull(ValidationIssues);
        _validationIssues = ValidationIssues.ToArray();
        this.PlanningContext = PlanningContext;
    }

    internal string SessionId => _binding.SessionId;

    internal string RequestId => _binding.RequestId;

    internal string SnapshotToken => _binding.SnapshotToken;

    internal string Realm => _binding.Realm;

    internal int Turn => _binding.Turn;

    internal JsonObject AcceptedEvents => _binding.AcceptedEvents;

    internal JsonObject ResourceCommands => _binding.ResourceCommands;

    internal JsonObject EffectCommands => _binding.EffectCommands;

    internal JsonObject PendingInput => _binding.PendingInput;

    internal JsonObject InternalInputs => _binding.InternalInputs;

    internal JsonObject? WoundCommands => _binding.WoundCommands;

    internal WoundAcceptedTurnInput? WoundInput => _binding.WoundInput;

    internal AcceptedMechanicsAuthorityFingerprints AuthorityFingerprints =>
        _binding.AuthorityFingerprints;

    internal IReadOnlyDictionary<string, CanonicalBeforeImage> BeforeImages =>
        _binding.BeforeImages;

    internal IReadOnlyList<ValidationIssue> ValidationIssues =>
        Array.AsReadOnly(_validationIssues.ToArray());

    internal AcceptedMechanicsPlanningContext? PlanningContext { get; }

    internal AcceptedMechanicsInput WithPlanningContext(
        AcceptedMechanicsPlanningContext planningContext)
    {
        ArgumentNullException.ThrowIfNull(planningContext);
        return new AcceptedMechanicsInput(
            SessionId,
            RequestId,
            SnapshotToken,
            Realm,
            Turn,
            AcceptedEvents,
            ResourceCommands,
            EffectCommands,
            PendingInput,
            InternalInputs,
            AuthorityFingerprints,
            BeforeImages,
            ValidationIssues,
            planningContext,
            WoundCommands,
            WoundInput);
    }

    /// <summary>
    /// Extends an unpublished input with one independently authenticated canonical before-image.
    /// </summary>
    /// <param name="path">
    /// Previously unregistered canonical path.
    /// </param>
    /// <param name="image">
    /// Exact original bytes or proved absence for <paramref name="path"/>.
    /// </param>
    /// <returns>
    /// Detached input whose binding includes the additional before-image.
    /// </returns>
    internal AcceptedMechanicsInput WithBeforeImage(string path, CanonicalBeforeImage image)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(image);
        var before = BeforeImages.ToDictionary(static pair => pair.Key,
            static pair => pair.Value, StringComparer.Ordinal);
        if (!before.TryAdd(path, image))
            throw new InvalidOperationException("The canonical before-image path is already registered.");
        return new AcceptedMechanicsInput(SessionId, RequestId, SnapshotToken, Realm, Turn,
            AcceptedEvents, ResourceCommands, EffectCommands, PendingInput, InternalInputs,
            AuthorityFingerprints, before, ValidationIssues, PlanningContext,
            WoundCommands, WoundInput);
    }

    internal AcceptedMechanicsPlanBinding CreateBinding() => new(
        SessionId,
        RequestId,
        SnapshotToken,
        Realm,
        Turn,
        AcceptedEvents,
        ResourceCommands,
        EffectCommands,
        PendingInput,
        InternalInputs,
        AuthorityFingerprints,
        BeforeImages,
        WoundCommands,
        WoundInput);
}

internal sealed class AcceptedMechanicsWoundStageBundle
{
    private readonly WoundAcceptedTurnInput _input;
    private readonly WoundPreparedAcceptedTurnPlan _preparedPlan;
    private readonly WoundEffectBatchAcceptedPlan _effectBatchPlan;
    private readonly WoundAcceptedTurnPlan _finalPlan;
    // Classification of already sealed immutable stages, never publication authority.
    internal bool IsOrdinaryOriginalTurn =>
        _preparedPlan.TreatmentContinuationAuthority is null &&
        _preparedPlan.RecoveryContinuationAuthority is null &&
        _preparedPlan.JointRepairContinuationAuthority is null &&
        _preparedPlan.SpiritualHealingContinuationAuthority is null &&
        _preparedPlan.MortalDiagnosisAuthority is null &&
        _preparedPlan.CombatHealingAuthority is null &&
        _preparedPlan.DraftBefore is null;

    internal AfterlifeWoundHealingPlanner.Continuation? SpiritualHealingContinuation =>
        _preparedPlan.SpiritualHealingContinuationAuthority as AfterlifeWoundHealingPlanner.Continuation;

    internal WoundAcceptedTurnPlanner.MortalDiagnosisContinuation? MortalDiagnosisContinuation =>
        _preparedPlan.MortalDiagnosisAuthority;

    /// <summary>Reads the actual mutually exclusive diagnosis/ordinary procedure companion without cloning its stage.</summary>
    internal object? MortalProcedureContinuation =>
        (object?)_preparedPlan.MortalDiagnosisAuthority ?? _preparedPlan.TreatmentContinuationAuthority;

    /// <summary>Reads detached execution DATA using this bundle's own sealed preparation and effect proof.</summary>
    /// <param name="stages">Detached chronological stage DATA on success.</param>
    /// <returns>True only for the exact private spiritual execution; grants no current publication authority.</returns>
    internal bool TryReadSpiritualHealingExecution(out IReadOnlyList<WoundExecutedBoundary> stages) =>
        _effectBatchPlan.TryReadSpiritualHealingExecution(_preparedPlan, out stages);

    /// <summary>Copies final carrier mutation DATA without copying identity, complete History or transition intents.</summary>
    internal IReadOnlyList<WoundCarrierMutation> FinalMutations => _finalPlan.CarrierContributions
        .SelectMany(static contribution => contribution.Mutations).ToArray();
    private readonly Dictionary<string, EffectAcceptedApplicationResult>
        _applicationResults;
    private readonly Dictionary<string, EffectAcceptedTerminationResult>
        _terminationResults;

    /// <summary>
    /// Validates the complete wound stage handoff and retains detached copies of its data.
    /// </summary>
    /// <param name="input">
    /// The wound input whose binding and full graph must agree with the supplied stages.
    /// </param>
    /// <param name="preparedPlan">
    /// The prepared wound stage to validate against <paramref name="input"/>.
    /// </param>
    /// <param name="effectBatchPlan">
    /// The accepted effect stage to validate against <paramref name="preparedPlan"/>.
    /// </param>
    /// <param name="finalPlan">
    /// The final wound stage to validate against the prepared and effect handoff.
    /// </param>
    internal AcceptedMechanicsWoundStageBundle(
        WoundAcceptedTurnInput input,
        WoundPreparedAcceptedTurnPlan preparedPlan,
        WoundEffectBatchAcceptedPlan effectBatchPlan,
        WoundAcceptedTurnPlan finalPlan)
        : this(input, preparedPlan, effectBatchPlan, finalPlan, null)
    {
    }

    /// <summary>
    /// Copies only this existing joint source's private retained graph through current admission and seal checks.
    /// </summary>
    /// <param name="source">
    /// The already constructed exclusive joint bundle supplying all four private stages.
    /// </param>
    private AcceptedMechanicsWoundStageBundle(AcceptedMechanicsWoundStageBundle source)
        : this(source._input, source._preparedPlan, source._effectBatchPlan, source._finalPlan, source)
    {
    }

    /// <summary>
    /// Applies the common ordered stage validation, cross-checks and deep detachment.
    /// </summary>
    /// <param name="input">
    /// The complete input graph to validate and clone.
    /// </param>
    /// <param name="preparedPlan">
    /// The prepared stage whose current authority and fingerprints must agree with the input.
    /// </param>
    /// <param name="effectBatchPlan">
    /// The effect stage whose accepted results and seals must agree with preparation.
    /// </param>
    /// <param name="finalPlan">
    /// The final graph whose seals, allocations and result maps must agree with the preceding stages.
    /// </param>
    /// <param name="retainedSource">
    /// <see langword="null"/> requests full final replay. Otherwise only the private source constructor supplies
    /// this same existing joint bundle's private graphs for retained-reduction validation.
    /// </param>
    private AcceptedMechanicsWoundStageBundle(
        WoundAcceptedTurnInput input,
        WoundPreparedAcceptedTurnPlan preparedPlan,
        WoundEffectBatchAcceptedPlan effectBatchPlan,
        WoundAcceptedTurnPlan finalPlan,
        AcceptedMechanicsWoundStageBundle? retainedSource)
    {
        using var timingContext = (preparedPlan?.SpiritualHealingContinuationAuthority as
            AfterlifeWoundHealingPlanner.Continuation)?.EnterPassiveTimingContext();
        using var operationTiming = FileSystemManager.MeasureCurrentOperation("WoundBundle.Constructor");
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(preparedPlan);
        ArgumentNullException.ThrowIfNull(effectBatchPlan);
        ArgumentNullException.ThrowIfNull(finalPlan);

        using var inputTiming = FileSystemManager.MeasureCurrentOperation("WoundBundle.InputFingerprint");
        var inputFingerprint = WoundAcceptedTurnFingerprints.ComputeInput(input);
        inputTiming?.Dispose();
        var validatedPrepared = WoundAcceptedTurnPlanCache.ValidatePreparedResult(
            input,
            inputFingerprint,
            new WoundAcceptedTurnPreparationResult(
                preparedPlan,
                Array.Empty<ValidationIssue>()));
        if (!validatedPrepared.Success)
        {
            throw new ArgumentException(
                "The prepared wound stage does not match the full detached input.",
                nameof(preparedPlan));
        }
        var validatedEffect = WoundEffectBatchPlanner.AcceptEffectResult(
            preparedPlan,
            effectBatchPlan.EffectInput,
            new EffectAcceptedTurnPlanningResult(
                effectBatchPlan.EffectPlan,
                Array.Empty<ValidationIssue>()));
        if (!validatedEffect.Success ||
            !string.Equals(
                validatedEffect.Plan!.EffectAcceptedTurnPlanFingerprint,
                effectBatchPlan.EffectAcceptedTurnPlanFingerprint,
                StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "The effect wound stage does not match the full detached preparation.",
                nameof(effectBatchPlan));
        }
        var validatedFinal = retainedSource is null
            ? WoundAcceptedTurnPlanCache.ValidateFinalResult(
                preparedPlan,
                effectBatchPlan,
                new WoundAcceptedTurnPlanningResult(
                    finalPlan,
                    Array.Empty<ValidationIssue>()))
            : WoundAcceptedTurnPlanCache.ValidateRetainedJointFinalResult(retainedSource);
        if (!validatedFinal.Success)
        {
            throw new ArgumentException(
                "The final wound stage does not match the full detached handoff.",
                nameof(finalPlan));
        }
        using var crossChecksTiming = FileSystemManager.MeasureCurrentOperation("WoundBundle.CrossChecksAndDetach");
        RequireEqual(
            inputFingerprint,
            preparedPlan.InputFingerprint,
            nameof(preparedPlan),
            "prepared input");
        RequireEqual(
            WoundAcceptedTurnFingerprints.ComputeBinding(input.Binding),
            preparedPlan.BindingFingerprint,
            nameof(preparedPlan),
            "prepared binding");
        ValidatePreparedInternalAuthority(preparedPlan);

        var preparationFingerprint =
            WoundAcceptedTurnFingerprints.ComputePreparation(preparedPlan);
        RequireEqual(
            preparationFingerprint,
            preparedPlan.WoundPreparationFingerprint,
            nameof(preparedPlan),
            "prepared plan");
        RequireEqual(
            preparationFingerprint,
            effectBatchPlan.WoundPreparationFingerprint,
            nameof(effectBatchPlan),
            "effect preparation handoff");

        var effectInputFingerprint =
            WoundAcceptedTurnFingerprints.ComputeEffectInput(
                preparedPlan,
                effectBatchPlan.EffectInput);
        RequireEqual(
            effectInputFingerprint,
            effectBatchPlan.EffectInputFingerprint,
            nameof(effectBatchPlan),
            "effect input");

        var effectPlanFingerprint =
            WoundAcceptedTurnFingerprints.ComputeEffectPlan(
                preparedPlan,
                effectBatchPlan.EffectInput,
                effectBatchPlan.EffectPlan,
                effectBatchPlan.ApplicationResults,
                effectBatchPlan.TerminationResults);
        RequireEqual(
            effectPlanFingerprint,
            effectBatchPlan.EffectAcceptedTurnPlanFingerprint,
            nameof(effectBatchPlan),
            "effect accepted plan");

        RequireEqual(
            preparedPlan.BindingFingerprint,
            finalPlan.BindingFingerprint,
            nameof(finalPlan),
            "final binding");
        RequireEqual(
            WoundAcceptedTurnFingerprints.ComputeBinding(finalPlan.Binding),
            finalPlan.BindingFingerprint,
            nameof(finalPlan),
            "final binding payload");
        RequireEqual(
            inputFingerprint,
            finalPlan.InputFingerprint,
            nameof(finalPlan),
            "final input");
        RequireEqual(
            preparationFingerprint,
            finalPlan.WoundPreparationFingerprint,
            nameof(finalPlan),
            "final preparation handoff");
        RequireEqual(
            effectInputFingerprint,
            finalPlan.EffectInputFingerprint,
            nameof(finalPlan),
            "final effect-input handoff");
        RequireEqual(
            effectPlanFingerprint,
            finalPlan.EffectAcceptedTurnPlanFingerprint,
            nameof(finalPlan),
            "final effect-plan handoff");
        RequireSequenceEqual(
            preparedPlan.AllocatedWoundIds,
            finalPlan.AllocatedWoundIds,
            nameof(finalPlan),
            "allocated wound identities");
        RequireSequenceEqual(
            preparedPlan.AllocatedTransitionIds,
            finalPlan.AllocatedTransitionIds,
            nameof(finalPlan),
            "allocated wound transition identities");

        var finalFingerprint = WoundAcceptedTurnFingerprints.ComputeFinal(
            preparedPlan,
            effectBatchPlan,
            finalPlan.CarrierContributions,
            finalPlan.IdentityIndexAfterImage,
            finalPlan.HistoryAfterImage,
            finalPlan.TransitionIntents);
        RequireEqual(
            finalFingerprint,
            finalPlan.WoundFinalPlanFingerprint,
            nameof(finalPlan),
            "final wound plan");

        using var detachTiming = FileSystemManager.MeasureCurrentPassiveOperation("WoundBundle.DetachAndSeal");
        _input = WoundAcceptedTurnData.CloneInput(input)!;
        _preparedPlan = WoundAcceptedTurnData.ClonePreparedPlan(preparedPlan)!;
        _effectBatchPlan =
            WoundAcceptedTurnData.CloneEffectBatchPlan(effectBatchPlan)!;
        _finalPlan = WoundAcceptedTurnData.CloneFinalPlan(finalPlan)!;
        _applicationResults = CreateApplicationMap(
            effectBatchPlan.ApplicationResults);
        _terminationResults = CreateTerminationMap(
            effectBatchPlan.TerminationResults);
        InputFingerprint = inputFingerprint;
        WoundPreparationFingerprint = preparationFingerprint;
        EffectInputFingerprint = effectInputFingerprint;
        EffectAcceptedTurnPlanFingerprint = effectPlanFingerprint;
        WoundFinalPlanFingerprint = finalFingerprint;
        BundleFingerprint = ComputeBundleFingerprint(
            preparedPlan,
            inputFingerprint,
            preparationFingerprint,
            effectInputFingerprint,
            effectPlanFingerprint,
            finalFingerprint);
    }

    internal WoundAcceptedTurnInput Input =>
        WoundAcceptedTurnData.CloneInput(_input)!;

    internal WoundPreparedAcceptedTurnPlan PreparedPlan =>
        WoundAcceptedTurnData.ClonePreparedPlan(_preparedPlan)!;

    internal WoundEffectBatchAcceptedPlan EffectBatchPlan =>
        WoundAcceptedTurnData.CloneEffectBatchPlan(_effectBatchPlan)!;

    internal WoundAcceptedTurnPlan FinalPlan =>
        WoundAcceptedTurnData.CloneFinalPlan(_finalPlan)!;

    internal string InputFingerprint { get; }

    internal string WoundPreparationFingerprint { get; }

    internal string EffectInputFingerprint { get; }

    internal string EffectAcceptedTurnPlanFingerprint { get; }

    internal string WoundFinalPlanFingerprint { get; }

    internal string BundleFingerprint { get; }

    internal IReadOnlyDictionary<string, EffectAcceptedApplicationResult>
        ApplicationResults =>
        new ReadOnlyDictionary<string, EffectAcceptedApplicationResult>(
            _applicationResults.ToDictionary(
                static pair => pair.Key,
                static pair =>
                    WoundAcceptedTurnData.CloneApplicationResult(pair.Value),
                StringComparer.Ordinal));

    internal IReadOnlyDictionary<string, EffectAcceptedTerminationResult>
        TerminationResults =>
        new ReadOnlyDictionary<string, EffectAcceptedTerminationResult>(
            _terminationResults.ToDictionary(
                static pair => pair.Key,
                static pair =>
                    WoundAcceptedTurnData.CloneTerminationResult(pair.Value),
                StringComparer.Ordinal));

    /// <summary>
    /// Creates another admitted bundle with a detached mutable data graph.
    /// Joint copies repeat current preparation, effect and final admission and graph seals;
    /// their retained final reduction is reused. Other families retain full final replay.
    /// </summary>
    /// <returns>
    /// A distinct validated bundle preserving this bundle's authority references and fingerprints.
    /// </returns>
    internal AcceptedMechanicsWoundStageBundle DetachedCopy()
    {
        using var timingContext = (_preparedPlan.SpiritualHealingContinuationAuthority as
            AfterlifeWoundHealingPlanner.Continuation)?.EnterPassiveTimingContext();
        using var operationTiming = FileSystemManager.MeasureCurrentOperation("WoundBundle.DetachedCopy");
        return _preparedPlan.JointRepairContinuationAuthority is not null &&
            _preparedPlan.TreatmentContinuationAuthority is null &&
            _preparedPlan.RecoveryContinuationAuthority is null
            ? new(this)
            : new(_input, _preparedPlan, _effectBatchPlan, _finalPlan);
    }


    /// <summary>
    /// Damages only the private final-history DATA for a synchronous refusal control.
    /// The returned scope removes its fresh marker without exporting the graph or changing any seal.
    /// </summary>
    /// <returns>
    /// An opaque restorer that must be disposed before normal publication-abort or fixture closing.
    /// </returns>
    internal IDisposable DamageRetainedFinalHistoryForComponent() =>
        _finalPlan.DamagePrivateHistoryForComponent();

    private static Dictionary<string, EffectAcceptedApplicationResult>
        CreateApplicationMap(
            IReadOnlyList<EffectAcceptedApplicationResult> values)
    {
        var result = new Dictionary<string, EffectAcceptedApplicationResult>(
            StringComparer.Ordinal);
        foreach (var value in values)
        {
            ArgumentNullException.ThrowIfNull(value);
            if (!result.TryAdd(
                    value.ApplicationRef,
                    WoundAcceptedTurnData.CloneApplicationResult(value)))
            {
                throw new ArgumentException(
                    "Wound effect application results require unique refs.",
                    nameof(values));
            }
        }
        return result;
    }

    private static Dictionary<string, EffectAcceptedTerminationResult>
        CreateTerminationMap(
            IReadOnlyList<EffectAcceptedTerminationResult> values)
    {
        var result = new Dictionary<string, EffectAcceptedTerminationResult>(
            StringComparer.Ordinal);
        foreach (var value in values)
        {
            ArgumentNullException.ThrowIfNull(value);
            if (!result.TryAdd(
                    value.OperationRef,
                    WoundAcceptedTurnData.CloneTerminationResult(value)))
            {
                throw new ArgumentException(
                    "Wound effect termination results require unique refs.",
                    nameof(values));
            }
        }
        return result;
    }

    private static void RequireEqual(
        string expected,
        string actual,
        string parameterName,
        string stage)
    {
        if (!string.Equals(expected, actual, StringComparison.Ordinal))
        {
            throw new ArgumentException(
                $"The {stage} does not belong to one complete wound stage bundle.",
                parameterName);
        }
    }

    private static void ValidatePreparedInternalAuthority(
        WoundPreparedAcceptedTurnPlan preparedPlan)
    {
        var baseline = preparedPlan.BaselineAuthority;
        RequireEqual(
            preparedPlan.InputFingerprint,
            baseline.PreparedInputFingerprint,
            nameof(preparedPlan),
            "prepared baseline input");
        RequireEqual(
            WoundAcceptedTurnFingerprints.ComputeBaselineAuthority(
                baseline.PreparedInputFingerprint,
                baseline.PreTurnCarriers,
                baseline.PreTurnIdentityIndex,
                baseline.PreTurnHistory),
            baseline.AuthoritySeal,
            nameof(preparedPlan),
            "prepared baseline authority");

        foreach (var batch in preparedPlan.EffectOperationBatches)
        {
            RequireEqual(
                WoundAcceptedTurnFingerprints.ComputeSourceExport(batch),
                batch.SourceExportFingerprint,
                nameof(preparedPlan),
                "prepared source export");
            var transition = batch.TransitionAuthority;
            RequireEqual(
                preparedPlan.JointRepairContinuationAuthority is null ? preparedPlan.InputFingerprint
                    : WoundAcceptedTurnPlanner.ReadJointRepairBatchInputFingerprint(preparedPlan, batch),
                transition.PreparedInputFingerprint,
                nameof(preparedPlan),
                "prepared transition input");
            RequireEqual(
                WoundAcceptedTurnFingerprints.ComputeTransitionAuthority(
                    transition.PreparedInputFingerprint,
                    batch.LocalWoundRef,
                    batch.PreparedWoundId,
                    transition.OpportunityId,
                    transition.OpportunityAuthorityFingerprint,
                    transition.OperationKey,
                    transition.ReadableSummary,
                    transition.MaximumSeverityRank,
                    transition.TransitionKind,
                    transition.CauseKind,
                    transition.ExpectedBeforeFingerprint),
                transition.AuthoritySeal,
                nameof(preparedPlan),
                "prepared transition authority");
        }
    }

    private static void RequireSequenceEqual(
        IReadOnlyList<string> expected,
        IReadOnlyList<string> actual,
        string parameterName,
        string stage)
    {
        if (!expected.SequenceEqual(actual, StringComparer.Ordinal))
        {
            throw new ArgumentException(
                $"The {stage} do not belong to one complete wound stage bundle.",
                parameterName);
        }
    }

    private static string ComputeBundleFingerprint(
        WoundPreparedAcceptedTurnPlan preparedPlan,
        string inputFingerprint,
        string preparationFingerprint,
        string effectInputFingerprint,
        string effectPlanFingerprint,
        string finalFingerprint)
    {
        var fields = new List<string?>
        {
            "book_of_eternity.accepted_mechanics.wound_stage_bundle",
            "1",
            preparedPlan.BindingFingerprint,
            inputFingerprint,
            preparationFingerprint,
            effectInputFingerprint,
            effectPlanFingerprint,
            finalFingerprint,
            preparedPlan.BaselineAuthority.AuthoritySeal,
            preparedPlan.EffectOperationBatches.Count.ToString(
                CultureInfo.InvariantCulture)
        };
        foreach (var batch in preparedPlan.EffectOperationBatches)
        {
            fields.Add(batch.SourceExportFingerprint);
            fields.Add(batch.TransitionAuthority.AuthoritySeal);
        }
        return WoundAcceptedTurnFingerprintWriter.Compute(fields);
    }
}

internal sealed class AcceptedMechanicsPlanningContext
{
    private readonly JsonObject _definitionRoot;
    private readonly JsonObject _effectIdentityRoot;
    private readonly ResourceCapacityIntent[] _capacityTransitions;
    private readonly ResourceOwnerCapacityDraft[] _ownerCapacityDrafts;
    private readonly ResourceOwnerKey[] _terminalOwners;
    private readonly Dictionary<string, JsonObject> _ownerCompanionAfterImages;
    private readonly AcceptedMechanicsOwnerTransition[] _ownerTransitions;
    private readonly IResourceRegisteredSystemOutcomeDraft[] _registeredSystemOutcomes;
    private readonly AcceptedMechanicsWoundStageBundle? _woundStageBundle;
    private readonly MortalWoundCanonicalAnchorPlan? _woundAnchorPlan;
    private readonly AcceptedMechanicsDirectWoundPublicationAuthority?
        _directWoundPublicationAuthority;
    private readonly MortalWoundTreatmentResourcePublicationAuthority?
        _treatmentResourcePublicationAuthority;
    private readonly WoundAcceptedTurnPlanner.MortalJointRepairCommonAuthority?
        _jointRepairCommonAuthority;

    internal AcceptedMechanicsPlanningContext(
        JsonObject definitionRoot,
        ResourceDefinitionCatalog definitions,
        ResourceStateLedger state,
        ResourceHistoryState history,
        ResourceOwnerAuthority owners,
        ResourceMutationSourceCatalog sources,
        ResourceCommandCompositionResult commands,
        JsonObject effectIdentityRoot,
        EffectAcceptedTurnPlan? effectPlan,
        IReadOnlyList<ResourceCapacityIntent>? capacityTransitions = null,
        IReadOnlyList<ResourceOwnerCapacityDraft>? ownerCapacityDrafts = null,
        IReadOnlyList<ResourceOwnerKey>? terminalOwners = null,
        IReadOnlyDictionary<string, JsonObject>? ownerCompanionAfterImages = null,
        IReadOnlyList<AcceptedMechanicsOwnerTransition>? ownerTransitions = null,
        IReadOnlyList<IResourceRegisteredSystemOutcomeDraft>? registeredSystemOutcomes = null,
        ResourcePendingResolutionState? pendingResolutionState = null,
        AcceptedMechanicsIdentityFactory? resourceIdentityFactory = null,
        EffectIdentityFactory? effectIdentityFactory = null,
        int executionSequenceOffset = 0,
        AcceptedMechanicsWoundStageBundle? woundStageBundle = null,
        MortalWoundCanonicalAnchorPlan? woundAnchorPlan = null,
        AcceptedMechanicsDirectWoundPublicationAuthority?
            directWoundPublicationAuthority = null,
        MortalWoundTreatmentResourcePublicationAuthority?
            treatmentResourcePublicationAuthority = null,
        WoundAcceptedTurnPlanner.MortalJointRepairCommonAuthority? jointRepairCommonAuthority = null)
    {
        _definitionRoot = (definitionRoot ?? throw new ArgumentNullException(nameof(definitionRoot)))
            .DeepClone().AsObject();
        Definitions = definitions ?? throw new ArgumentNullException(nameof(definitions));
        State = state ?? throw new ArgumentNullException(nameof(state));
        History = history ?? throw new ArgumentNullException(nameof(history));
        Owners = owners ?? throw new ArgumentNullException(nameof(owners));
        Sources = sources ?? throw new ArgumentNullException(nameof(sources));
        Commands = commands ?? throw new ArgumentNullException(nameof(commands));
        _effectIdentityRoot = (effectIdentityRoot ??
            throw new ArgumentNullException(nameof(effectIdentityRoot))).DeepClone().AsObject();
        EffectPlan = effectPlan;
        _ownerCompanionAfterImages = new Dictionary<string, JsonObject>(
            StringComparer.Ordinal);
        foreach (var pair in ownerCompanionAfterImages ??
                     new Dictionary<string, JsonObject>(StringComparer.Ordinal))
        {
            AcceptedMechanicsPlanBinding.ValidatePath(
                pair.Key,
                nameof(ownerCompanionAfterImages));
            _ownerCompanionAfterImages.Add(
                pair.Key,
                (pair.Value ?? throw new ArgumentNullException(
                    nameof(ownerCompanionAfterImages))).DeepClone().AsObject());
        }
        _ownerTransitions = ownerTransitions?.Select(value =>
            (value ?? throw new ArgumentNullException(nameof(ownerTransitions))).Clone()).ToArray() ??
            Array.Empty<AcceptedMechanicsOwnerTransition>();
        _capacityTransitions = capacityTransitions?.Select(value =>
        {
            ArgumentNullException.ThrowIfNull(value);
            ArgumentNullException.ThrowIfNull(value.Coordinate);
            ArgumentNullException.ThrowIfNull(value.SourceEvidence);
            return value;
        }).ToArray() ?? Array.Empty<ResourceCapacityIntent>();
        _ownerCapacityDrafts = ownerCapacityDrafts?.Select(value =>
        {
            ArgumentNullException.ThrowIfNull(value);
            ArgumentNullException.ThrowIfNull(value.Coordinate);
            ArgumentNullException.ThrowIfNull(value.ResolvedCapacity);
            ArgumentNullException.ThrowIfNull(value.SourceEvidence);
            if (!value.ResolvedCapacity.IsValid ||
                value.ResolvedCapacity.Capacity == null ||
                value.AcceptedMaximum != value.ResolvedCapacity.Capacity.Maximum)
            {
                throw new ArgumentException(
                    "Owner capacity drafts require one exact resolved capacity.",
                    nameof(ownerCapacityDrafts));
            }
            return value;
        }).ToArray() ?? Array.Empty<ResourceOwnerCapacityDraft>();
        _terminalOwners = terminalOwners?.Select(value =>
        {
            ArgumentNullException.ThrowIfNull(value);
            if (!ResourceMaterializationContract.IsExactIdentifier(value.Realm) ||
                !Enum.IsDefined(typeof(ResourceOwnerKind), value.OwnerKind) ||
                !ResourceMaterializationContract.IsExactIdentifier(value.ResourceOwnerId))
            {
                throw new ArgumentException(
                    "Terminal owners require one exact owner key.",
                    nameof(terminalOwners));
            }
            return value;
        }).Distinct().ToArray() ??
            Array.Empty<ResourceOwnerKey>();
        _registeredSystemOutcomes = registeredSystemOutcomes?.Select(value =>
            value ?? throw new ArgumentNullException(nameof(registeredSystemOutcomes))).ToArray() ??
            Array.Empty<IResourceRegisteredSystemOutcomeDraft>();
        PendingResolutionState = pendingResolutionState;
        ResourceIdentityFactory = resourceIdentityFactory;
        EffectIdentityFactory = effectIdentityFactory;
        _woundStageBundle = woundStageBundle?.DetachedCopy();
        _woundAnchorPlan = woundAnchorPlan?.DetachedCopy();
        if (_woundAnchorPlan is not null &&
            (_woundStageBundle is null ||
             !_woundAnchorPlan.AgreesWith(_woundStageBundle)))
        {
            throw new ArgumentException(
                "A canonical wound anchor plan must bind the exact wound stage bundle.",
                nameof(woundAnchorPlan));
        }
        _directWoundPublicationAuthority =
            directWoundPublicationAuthority?.DetachedCopy();
        if (_directWoundPublicationAuthority is not null &&
            (_woundStageBundle is null || _woundAnchorPlan is null ||
             !_directWoundPublicationAuthority.AgreesWith(
                 _woundStageBundle,
                 _woundAnchorPlan)))
        {
            throw new ArgumentException(
                "Direct wound publication authority must bind the exact wound stages and canonical anchor plan.",
                nameof(directWoundPublicationAuthority));
        }
        _treatmentResourcePublicationAuthority =
            treatmentResourcePublicationAuthority;
        if (_treatmentResourcePublicationAuthority is not null &&
            (_woundStageBundle is null || _woundAnchorPlan is not null ||
             !_treatmentResourcePublicationAuthority.HasValidSeal() ||
             !ReferenceEquals(
                 _woundStageBundle.MortalProcedureContinuation,
                 _treatmentResourcePublicationAuthority.ContinuationAuthority) ||
             (_treatmentResourcePublicationAuthority.FinalItemOwnerAuthority is
                  { } finalItemOwners &&
              !string.Equals(
                  Owners.Fingerprint,
                  finalItemOwners.Fingerprint,
                  StringComparison.Ordinal))))
        {
            throw new ArgumentException(
                "Treatment resource publication authority must bind the exact treatment continuation stages.",
                nameof(treatmentResourcePublicationAuthority));
        }
        if (_woundStageBundle?.MortalProcedureContinuation is not null &&
            _treatmentResourcePublicationAuthority is null)
        {
            throw new ArgumentException(
                "A completed treatment continuation plan requires resource publication authority, including not-required finalization.",
                nameof(treatmentResourcePublicationAuthority));
        }
        if (_woundStageBundle?.PreparedPlan.SpiritualHealingContinuationAuthority is { } spiritualAuthority &&
            (_woundAnchorPlan is not null || _directWoundPublicationAuthority is not null || _treatmentResourcePublicationAuthority is not null ||
             spiritualAuthority is not AfterlifeWoundHealingPlanner.Continuation spiritual || !spiritual.PreparedAgrees(_woundStageBundle.PreparedPlan)))
            throw new ArgumentException("Spiritual context requires its actual private wound stages.", nameof(woundStageBundle));
        if (_woundStageBundle?.PreparedPlan.RecoveryContinuationAuthority is { } recoveryAuthority &&
            (_woundAnchorPlan is not null || _directWoundPublicationAuthority is not null ||
             _treatmentResourcePublicationAuthority is not null ||
             !WoundAcceptedTurnPlanner.RecoveryContinuationFinalPlanAgrees(recoveryAuthority, _woundStageBundle)))
            throw new ArgumentException("Recovery context requires its exact private recovery stages.", nameof(woundStageBundle));
        if (executionSequenceOffset < 0)
            throw new ArgumentOutOfRangeException(nameof(executionSequenceOffset));
        ExecutionSequenceOffset = executionSequenceOffset;
        _jointRepairCommonAuthority = jointRepairCommonAuthority;
        if ((_woundStageBundle?.PreparedPlan.JointRepairContinuationAuthority is not null || _jointRepairCommonAuthority is not null) &&
            (_jointRepairCommonAuthority is null || !_jointRepairCommonAuthority.AgreesWithContext(this)))
            throw new ArgumentException("Joint common context requires its complete private union authority.", nameof(jointRepairCommonAuthority));

    }

    internal JsonObject DefinitionRoot => _definitionRoot.DeepClone().AsObject();
    internal ResourceDefinitionCatalog Definitions { get; }
    internal ResourceStateLedger State { get; }
    internal ResourceHistoryState History { get; }
    internal ResourceOwnerAuthority Owners { get; }
    internal ResourceMutationSourceCatalog Sources { get; }
    internal ResourceCommandCompositionResult Commands { get; }
    internal JsonObject EffectIdentityRoot => _effectIdentityRoot.DeepClone().AsObject();
    internal EffectAcceptedTurnPlan? EffectPlan { get; }
    /// <summary>
    /// Gets a detached, fully validated wound bundle when this object contains wound stages.
    /// </summary>
    internal AcceptedMechanicsWoundStageBundle? WoundStageBundle
    {
        get
        {
            using var operationTiming = FileSystemManager.MeasureCurrentOperation("WoundBundle.ContextGetter");
            return _woundStageBundle?.DetachedCopy();
        }
    }
    internal MortalWoundCanonicalAnchorPlan? WoundAnchorPlan =>
        _woundAnchorPlan?.DetachedCopy();
    internal AcceptedMechanicsDirectWoundPublicationAuthority?
        DirectWoundPublicationAuthority =>
        _directWoundPublicationAuthority?.DetachedCopy();
    internal WoundAcceptedTurnPlanner.MortalJointRepairCommonAuthority? JointRepairCommonAuthority =>
        _jointRepairCommonAuthority;

    internal MortalWoundTreatmentResourcePublicationAuthority?
        TreatmentResourcePublicationAuthority =>
        _treatmentResourcePublicationAuthority;

    internal AcceptedMechanicsPlanningContext WithWoundAnchorPlan(
        MortalWoundCanonicalAnchorPlan woundAnchorPlan)
    {
        ArgumentNullException.ThrowIfNull(woundAnchorPlan);
        if (_woundStageBundle is null ||
            !woundAnchorPlan.AgreesWith(_woundStageBundle))
        {
            throw new ArgumentException(
                "A canonical wound anchor plan must bind this planning context's exact wound stage bundle.",
                nameof(woundAnchorPlan));
        }

        return new AcceptedMechanicsPlanningContext(
            DefinitionRoot,
            Definitions,
            State,
            History,
            Owners,
            Sources,
            Commands,
            EffectIdentityRoot,
            EffectPlan,
            CapacityTransitions,
            OwnerCapacityDrafts,
            TerminalOwners,
            OwnerCompanionAfterImages,
            OwnerTransitions,
            RegisteredSystemOutcomes,
            PendingResolutionState,
            ResourceIdentityFactory,
            EffectIdentityFactory,
            ExecutionSequenceOffset,
            _woundStageBundle,
            woundAnchorPlan,
            directWoundPublicationAuthority: null,
            treatmentResourcePublicationAuthority: null,
            jointRepairCommonAuthority: _jointRepairCommonAuthority);
    }

    internal IReadOnlyDictionary<string, JsonObject> OwnerCompanionAfterImages =>
        new ReadOnlyDictionary<string, JsonObject>(
            _ownerCompanionAfterImages.ToDictionary(
                static pair => pair.Key,
                static pair => pair.Value.DeepClone().AsObject(),
                StringComparer.Ordinal));
    internal IReadOnlyList<AcceptedMechanicsOwnerTransition> OwnerTransitions =>
        Array.AsReadOnly(_ownerTransitions.Select(static value => value.Clone()).ToArray());
    internal IReadOnlyList<ResourceCapacityIntent> CapacityTransitions =>
        Array.AsReadOnly(_capacityTransitions.ToArray());
    internal IReadOnlyList<ResourceOwnerCapacityDraft> OwnerCapacityDrafts =>
        Array.AsReadOnly(_ownerCapacityDrafts.ToArray());
    internal IReadOnlyList<ResourceOwnerKey> TerminalOwners =>
        Array.AsReadOnly(_terminalOwners.ToArray());
    internal IReadOnlyList<IResourceRegisteredSystemOutcomeDraft> RegisteredSystemOutcomes =>
        Array.AsReadOnly(_registeredSystemOutcomes.ToArray());
    internal ResourcePendingResolutionState? PendingResolutionState { get; }
    internal AcceptedMechanicsIdentityFactory? ResourceIdentityFactory { get; }
    internal EffectIdentityFactory? EffectIdentityFactory { get; }
    internal int ExecutionSequenceOffset { get; }
}

internal sealed record ResourceAppliedEvent(
    string EventKind,
    string OperationId,
    string EventRef,
    ResourceCoordinate Coordinate,
    decimal Before,
    decimal After,
    decimal AppliedAmount,
    int Turn,
    int ExecutionSequence,
    string SourceFingerprint);

internal sealed class ResourceProjectionInput
{
    private readonly JsonObject _definitions;
    private readonly JsonObject _state;
    private readonly JsonObject _history;

    internal ResourceProjectionInput(
        JsonObject definitions,
        JsonObject state,
        JsonObject history,
        string ownerAuthorityFingerprint)
    {
        _definitions = (definitions ?? throw new ArgumentNullException(nameof(definitions)))
            .DeepClone().AsObject();
        _state = (state ?? throw new ArgumentNullException(nameof(state)))
            .DeepClone().AsObject();
        _history = (history ?? throw new ArgumentNullException(nameof(history)))
            .DeepClone().AsObject();
        if (!ResourceMaterializationContract.IsAuthorityFingerprint(
                ownerAuthorityFingerprint))
        {
            throw new ArgumentException(
                "Expected a lowercase SHA-256 owner-authority fingerprint.",
                nameof(ownerAuthorityFingerprint));
        }
        OwnerAuthorityFingerprint = ownerAuthorityFingerprint;
    }

    internal JsonObject Definitions => _definitions.DeepClone().AsObject();

    internal JsonObject State => _state.DeepClone().AsObject();

    internal JsonObject History => _history.DeepClone().AsObject();

    internal string OwnerAuthorityFingerprint { get; }
}

internal sealed class AcceptedMechanicsWoundPublication
{
    private readonly Dictionary<string, JsonObject> _carrierAfterImages;
    private readonly JsonObject _identityAfterImage;
    private readonly JsonObject _historyAfterImage;

    private AcceptedMechanicsWoundPublication(
        IReadOnlyDictionary<string, JsonObject> carrierAfterImages,
        JsonObject identityAfterImage,
        JsonObject historyAfterImage,
        string? woundStageBundleFingerprint,
        string finalEffectPlanFingerprint,
        string? woundAnchorPlanFingerprint,
        string? liveWoundProofFingerprint)
    {
        ArgumentNullException.ThrowIfNull(carrierAfterImages);
        ArgumentNullException.ThrowIfNull(identityAfterImage);
        ArgumentNullException.ThrowIfNull(historyAfterImage);
        if ((string.IsNullOrWhiteSpace(woundStageBundleFingerprint) &&
             string.IsNullOrWhiteSpace(liveWoundProofFingerprint)) ||
            (!string.IsNullOrWhiteSpace(woundStageBundleFingerprint) &&
             !string.IsNullOrWhiteSpace(liveWoundProofFingerprint)))
        {
            throw new ArgumentException(
                "Expected exactly one wound stage or live proof fingerprint.",
                nameof(woundStageBundleFingerprint));
        }
        if (string.IsNullOrWhiteSpace(finalEffectPlanFingerprint))
        {
            throw new ArgumentException(
                "Expected the exact final effect-plan fingerprint.",
                nameof(finalEffectPlanFingerprint));
        }
        if (woundAnchorPlanFingerprint is not null &&
            !ResourceMaterializationContract.IsAuthorityFingerprint(
                woundAnchorPlanFingerprint))
        {
            throw new ArgumentException(
                "Expected the exact canonical wound anchor-plan fingerprint.",
                nameof(woundAnchorPlanFingerprint));
        }
        _carrierAfterImages = new Dictionary<string, JsonObject>(
            StringComparer.Ordinal);
        foreach (var pair in carrierAfterImages)
        {
            AcceptedMechanicsPlanBinding.ValidatePath(
                pair.Key,
                nameof(carrierAfterImages));
            _carrierAfterImages.Add(
                pair.Key,
                (pair.Value ?? throw new ArgumentNullException(
                    nameof(carrierAfterImages))).DeepClone().AsObject());
        }
        _identityAfterImage = identityAfterImage.DeepClone().AsObject();
        _historyAfterImage = historyAfterImage.DeepClone().AsObject();
        WoundStageBundleFingerprint = woundStageBundleFingerprint;
        FinalEffectPlanFingerprint = finalEffectPlanFingerprint;
        WoundAnchorPlanFingerprint = woundAnchorPlanFingerprint;
        LiveWoundProofFingerprint = liveWoundProofFingerprint;
    }

    internal static AcceptedMechanicsWoundPublication CreateValidated(
        IReadOnlyDictionary<string, JsonObject> carrierAfterImages,
        JsonObject identityAfterImage,
        JsonObject historyAfterImage,
        string woundStageBundleFingerprint,
        string finalEffectPlanFingerprint,
        string? woundAnchorPlanFingerprint,
        AcceptedMechanicsCarrierAssembler.ValidatedPublicationProof proof)
    {
        if (!AcceptedMechanicsCarrierAssembler.IsPublicationProof(proof))
        {
            throw new ArgumentException(
                "Only the typed accepted-mechanics carrier assembler may publish wound roots.",
                nameof(proof));
        }
        return new AcceptedMechanicsWoundPublication(
            carrierAfterImages,
            identityAfterImage,
            historyAfterImage,
            woundStageBundleFingerprint,
            finalEffectPlanFingerprint,
            woundAnchorPlanFingerprint,
            null);
    }

    /// <summary>
    /// Creates a live wound publication only through the common validated carrier assembler.
    /// </summary>
    /// <param name="carrierAfterImages">
    /// Final composed wound carrier roots.
    /// </param>
    /// <param name="identityAfterImage">
    /// Final wound identity index from the actual reducer chain.
    /// </param>
    /// <param name="historyAfterImage">
    /// Final wound history from the actual reducer chain.
    /// </param>
    /// <param name="liveWoundProofFingerprint">
    /// Exact ordered owner-sealed live insertion proof fingerprint.
    /// </param>
    /// <param name="finalEffectPlanFingerprint">
    /// Final completed effect plan fingerprint.
    /// </param>
    /// <param name="proof">
    /// Private validation proof issued only by the common carrier assembler.
    /// </param>
    /// <returns>
    /// Detached typed wound publication bound to the live insertion proof.
    /// </returns>
    internal static AcceptedMechanicsWoundPublication CreateValidatedLive(
        IReadOnlyDictionary<string, JsonObject> carrierAfterImages,
        JsonObject identityAfterImage,
        JsonObject historyAfterImage,
        string liveWoundProofFingerprint,
        string finalEffectPlanFingerprint,
        AcceptedMechanicsCarrierAssembler.ValidatedPublicationProof proof)
    {
        if (!AcceptedMechanicsCarrierAssembler.IsPublicationProof(proof))
            throw new ArgumentException(
                "Only the typed accepted-mechanics carrier assembler may publish wound roots.",
                nameof(proof));
        return new AcceptedMechanicsWoundPublication(
            carrierAfterImages, identityAfterImage, historyAfterImage,
            null, finalEffectPlanFingerprint, null, liveWoundProofFingerprint);
    }

    internal bool HasCarrierAfterImage(string path) => _carrierAfterImages.ContainsKey(path);

    internal IReadOnlyDictionary<string, JsonObject> CarrierAfterImages =>
        new ReadOnlyDictionary<string, JsonObject>(
            _carrierAfterImages.ToDictionary(
                static pair => pair.Key,
                static pair => pair.Value.DeepClone().AsObject(),
                StringComparer.Ordinal));

    internal JsonObject IdentityAfterImage =>
        _identityAfterImage.DeepClone().AsObject();

    internal JsonObject HistoryAfterImage =>
        _historyAfterImage.DeepClone().AsObject();

    internal string? WoundStageBundleFingerprint { get; }

    /// <summary>
    /// Gets the private owner-sealed live wound proof fingerprint when no ordinary stage is the final wound publisher.
    /// </summary>
    internal string? LiveWoundProofFingerprint { get; }

    internal string FinalEffectPlanFingerprint { get; }

    internal string? WoundAnchorPlanFingerprint { get; }

    internal AcceptedMechanicsWoundPublication DetachedCopy() =>
        new(
            _carrierAfterImages,
            _identityAfterImage,
            _historyAfterImage,
            WoundStageBundleFingerprint,
            FinalEffectPlanFingerprint,
            WoundAnchorPlanFingerprint,
            LiveWoundProofFingerprint);
}

internal sealed class AcceptedMechanicsPendingPublicationAuthority
{
    internal AcceptedMechanicsPendingPublicationAuthority(
        AcceptedMechanicsInput input,
        JsonObject pendingState,
        AcceptedMechanicsPlanner.PendingPublicationProof proof)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(pendingState);
        if (!AcceptedMechanicsPlanner.IsPendingPublicationProof(proof))
        {
            throw new ArgumentException(
                "Only the accepted mechanics pending derivation may seal pending publication authority.",
                nameof(proof));
        }
        SessionId = input.SessionId;
        AcceptedRequestId = input.RequestId;
        Turn = input.Turn;
        FullTurnFingerprint =
            AcceptedMechanicsPlanner.CreatePendingFullTurnFingerprint(input);
        SemanticTurnFingerprint =
            AcceptedMechanicsPlanner.CreatePendingSemanticTurnFingerprint(input);
        PendingStateFingerprint = ComputePendingStateFingerprint(pendingState);
    }

    internal string SessionId { get; }

    internal string AcceptedRequestId { get; }

    internal int Turn { get; }

    internal string FullTurnFingerprint { get; }

    internal string SemanticTurnFingerprint { get; }

    internal string PendingStateFingerprint { get; }

    internal bool AgreesWith(AcceptedMechanicsInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return string.Equals(SessionId, input.SessionId, StringComparison.Ordinal) &&
               string.Equals(
                   AcceptedRequestId,
                   input.RequestId,
                   StringComparison.Ordinal) &&
               Turn == input.Turn &&
               string.Equals(
                   FullTurnFingerprint,
                   AcceptedMechanicsPlanner.CreatePendingFullTurnFingerprint(input),
                   StringComparison.Ordinal) &&
               string.Equals(
                   SemanticTurnFingerprint,
                   AcceptedMechanicsPlanner.CreatePendingSemanticTurnFingerprint(input),
                   StringComparison.Ordinal);
    }

    internal static string ComputePendingStateFingerprint(JsonObject pendingState)
    {
        ArgumentNullException.ThrowIfNull(pendingState);
        using var builder = new ResourceFingerprintBuilder(
            "accepted-mechanics-derived-pending-state-v1");
        builder.Append(pendingState.ToJsonString());
        return builder.Build();
    }
}

internal sealed class AcceptedMechanicsPlan
{
    internal const string DefinitionPath = "game_state/resources/resource_definitions.json";
    internal const string StatePath = "game_state/resources/resource_state.json";
    internal const string HistoryPath = "game_state/resources/resource_history.json";
    internal const string WoundCommandPath =
        "game_state/wounds/wound_commands.json";

    private readonly JsonObject _definitionAfterImage;
    private readonly JsonObject _stateAfterImage;
    private readonly JsonObject _historyAfterImage;
    private readonly Dictionary<string, JsonObject> _effectCarrierAfterImages;
    private readonly JsonObject _effectIdentityAfterImage;
    private readonly Dictionary<string, JsonObject?> _pendingAfterImages;
    private readonly JsonObject? _pendingGmPacket;
    private readonly AcceptedMechanicsPendingPublicationAuthority?
        _pendingPublicationAuthority;
    private readonly Dictionary<string, JsonObject> _ownerCompanionAfterImages;
    private readonly AcceptedMechanicsOwnerTransition[] _ownerTransitions;
    private readonly Dictionary<string, CanonicalBeforeImage> _beforeImages;
    private readonly ResourceAppliedEvent[] _resourceEvents;
    private readonly AcceptedMechanicsWoundStageBundle? _woundStageBundle;
    private readonly AcceptedMechanicsWoundPublication? _woundPublication;
    private readonly AcceptedMechanicsDirectWoundPublicationAuthority?
        _directWoundPublicationAuthority;
    private readonly MortalWoundTreatmentResourcePublicationAuthority?
        _treatmentResourcePublicationAuthority;
    private readonly WoundAcceptedTurnPlanner.MortalJointRepairCommonAuthority?
        _jointRepairCommonAuthority;

    internal AcceptedMechanicsPlan(
        string inputFingerprint,
        JsonObject definitionAfterImage,
        JsonObject stateAfterImage,
        JsonObject historyAfterImage,
        IReadOnlyDictionary<string, JsonObject> effectCarrierAfterImages,
        JsonObject effectIdentityAfterImage,
        IReadOnlyDictionary<string, JsonObject?> pendingAfterImages,
        IReadOnlyDictionary<string, JsonObject> ownerCompanionAfterImages,
        IReadOnlyDictionary<string, CanonicalBeforeImage> beforeImages,
        IReadOnlyList<string> touchedPaths,
        IReadOnlyList<string> consumedPaths,
        AcceptedMechanicsAuthorityFingerprints authorityFingerprints,
        IReadOnlyList<ResourceAppliedEvent> resourceEvents,
        ResourceProjectionInput projectionInput,
        ResourceOwnerAuthority ownerAuthority,
        EffectAcceptedTurnPlan? effectPlan,
        IReadOnlyList<AcceptedMechanicsOwnerTransition>? ownerTransitions = null,
        JsonObject? pendingGmPacket = null,
        AcceptedMechanicsPendingPublicationAuthority? pendingPublicationAuthority = null,
        AcceptedMechanicsWoundStageBundle? woundStageBundle = null,
        AcceptedMechanicsCarrierCompositionResult? carrierComposition = null,
        SpiritualLiveWoundCompletion? liveWoundCompletion = null,
        AcceptedMechanicsDirectWoundPublicationAuthority?
            directWoundPublicationAuthority = null,
        MortalWoundTreatmentResourcePublicationAuthority?
            treatmentResourcePublicationAuthority = null,
        WoundAcceptedTurnPlanner.MortalJointRepairCommonAuthority? jointRepairCommonAuthority = null)
    {
        if (!ResourceMaterializationContract.IsAuthorityFingerprint(inputFingerprint))
            throw new ArgumentException("Expected a lowercase SHA-256 plan fingerprint.", nameof(inputFingerprint));
        InputFingerprint = inputFingerprint;
        _definitionAfterImage = Clone(definitionAfterImage, nameof(definitionAfterImage));
        _stateAfterImage = Clone(stateAfterImage, nameof(stateAfterImage));
        _historyAfterImage = Clone(historyAfterImage, nameof(historyAfterImage));
        _effectCarrierAfterImages = CloneObjects(effectCarrierAfterImages, nameof(effectCarrierAfterImages));
        _effectIdentityAfterImage = Clone(effectIdentityAfterImage, nameof(effectIdentityAfterImage));
        _pendingAfterImages = CloneNullableObjects(pendingAfterImages, nameof(pendingAfterImages));
        _pendingGmPacket = pendingGmPacket?.DeepClone().AsObject();
        _pendingPublicationAuthority = pendingPublicationAuthority;
        _ownerCompanionAfterImages = CloneObjects(ownerCompanionAfterImages, nameof(ownerCompanionAfterImages));
        _ownerTransitions = ownerTransitions?.Select(value =>
            (value ?? throw new ArgumentNullException(nameof(ownerTransitions))).Clone()).ToArray() ??
            Array.Empty<AcceptedMechanicsOwnerTransition>();
        _beforeImages = CloneBeforeImages(beforeImages, nameof(beforeImages));
        AuthorityFingerprints = authorityFingerprints ??
            throw new ArgumentNullException(nameof(authorityFingerprints));
        AuthorityFingerprints.Validate();
        ArgumentNullException.ThrowIfNull(resourceEvents);
        _resourceEvents = resourceEvents
            .OrderBy(static value => value.Turn)
            .ThenBy(static value => value.ExecutionSequence)
            .ThenBy(static value => value.EventKind, StringComparer.Ordinal)
            .ThenBy(static value => value.OperationId, StringComparer.Ordinal)
            .ToArray();
        ProjectionInput = projectionInput ?? throw new ArgumentNullException(nameof(projectionInput));
        OwnerAuthority = ownerAuthority ?? throw new ArgumentNullException(nameof(ownerAuthority));
        EffectPlan = effectPlan;
        _woundStageBundle = woundStageBundle?.DetachedCopy();
        LiveWoundProofFingerprint = liveWoundCompletion?.ProofFingerprint;
        if (carrierComposition is { Success: false })
        {
            throw new ArgumentException(
                "A failed carrier composition cannot be published.",
                nameof(carrierComposition));
        }
        var woundPublication = carrierComposition?.WoundPublication;
        var mortalNoneComposition = _woundStageBundle is not null && liveWoundCompletion is null &&
            _pendingGmPacket is null && carrierComposition is not null && woundPublication is null &&
            _ownerCompanionAfterImages.ContainsKey(MortalWoundOpportunityReceiptState.StatePath) &&
            _woundStageBundle.FinalPlan.TransitionIntents.Count == 0 &&
            _woundStageBundle.FinalPlan.AllocatedWoundIds.Count == 0 &&
            _woundStageBundle.FinalPlan.AllocatedTransitionIds.Count == 0 &&
            _woundStageBundle.FinalPlan.CarrierContributions.Count == 0 &&
            JsonNode.DeepEquals(_woundStageBundle.FinalPlan.IdentityIndexAfterImage, _woundStageBundle.Input.PreTurnIdentityIndex) &&
            JsonNode.DeepEquals(_woundStageBundle.FinalPlan.HistoryAfterImage, _woundStageBundle.Input.PreTurnHistory) &&
            ObjectMapsEqual(_effectCarrierAfterImages, carrierComposition.EffectCarrierAfterImages) &&
            ObjectMapsEqual(_ownerCompanionAfterImages, carrierComposition.OwnerCompanionAfterImages) &&
            directWoundPublicationAuthority is null && treatmentResourcePublicationAuthority is null;
        if ((_woundStageBundle is null && liveWoundCompletion is null &&
             carrierComposition is not null) ||
            ((_woundStageBundle is not null || liveWoundCompletion is not null) &&
             carrierComposition is null &&
             _pendingGmPacket is null) ||
            (_pendingGmPacket is not null && carrierComposition is not null) ||
            (_pendingGmPacket is not null && liveWoundCompletion is not null) ||
            (carrierComposition is not null && woundPublication is null && !mortalNoneComposition) ||
            (liveWoundCompletion is not null &&
             woundPublication?.LiveWoundProofFingerprint !=
                 liveWoundCompletion.ProofFingerprint))
        {
            throw new ArgumentException(
                "A complete wound plan requires one successful typed carrier composition; a pending-only plan may retain stages but cannot expose one.",
                nameof(woundStageBundle));
        }
        IsMortalReceiptOnlyWoundPublication = mortalNoneComposition;
        _woundPublication = woundPublication?.DetachedCopy();
        _directWoundPublicationAuthority =
            directWoundPublicationAuthority?.DetachedCopy();
        if (_directWoundPublicationAuthority is not null &&
            (_pendingGmPacket is not null || _woundStageBundle is null ||
             _woundPublication?.WoundAnchorPlanFingerprint is null))
        {
            throw new ArgumentException(
                "Direct wound publication authority requires one completed anchored wound publication and cannot authorize a pending plan.",
                nameof(directWoundPublicationAuthority));
        }
        _treatmentResourcePublicationAuthority =
            treatmentResourcePublicationAuthority;
        if (_treatmentResourcePublicationAuthority is not null &&
            (_pendingGmPacket is not null || _woundStageBundle is null ||
             _woundPublication?.WoundAnchorPlanFingerprint is not null ||
             !_treatmentResourcePublicationAuthority.HasValidSeal() ||
             !ReferenceEquals(
                 _woundStageBundle.MortalProcedureContinuation,
                 _treatmentResourcePublicationAuthority.ContinuationAuthority) ||
             (_treatmentResourcePublicationAuthority.FinalItemOwnerAuthority is
                  { } finalItemOwners &&
              !string.Equals(
                  OwnerAuthority.Fingerprint,
                  finalItemOwners.Fingerprint,
                  StringComparison.Ordinal))))
        {
            throw new ArgumentException(
                "Treatment resource publication authority requires the exact completed treatment continuation plan.",
                nameof(treatmentResourcePublicationAuthority));
        }
        if (_woundStageBundle?.MortalProcedureContinuation is not null &&
            _treatmentResourcePublicationAuthority is null)
        {
            throw new ArgumentException(
                "A completed treatment continuation plan requires resource publication authority, including not-required finalization.",
                nameof(treatmentResourcePublicationAuthority));
        }
        if (_woundStageBundle?.PreparedPlan.SpiritualHealingContinuationAuthority is { } spiritualAuthority &&
            (_woundPublication?.WoundAnchorPlanFingerprint is not null || _directWoundPublicationAuthority is not null || _treatmentResourcePublicationAuthority is not null ||
             spiritualAuthority is not AfterlifeWoundHealingPlanner.Continuation spiritual || !spiritual.PreparedAgrees(_woundStageBundle.PreparedPlan)))
            throw new ArgumentException("Spiritual context requires its actual private wound stages.", nameof(woundStageBundle));
        if (_woundStageBundle?.PreparedPlan.RecoveryContinuationAuthority is { } recoveryAuthority &&
            (_pendingGmPacket is not null || _directWoundPublicationAuthority is not null ||
             _treatmentResourcePublicationAuthority is not null ||
             _woundPublication?.WoundAnchorPlanFingerprint is not null ||
             !WoundAcceptedTurnPlanner.RecoveryContinuationFinalPlanAgrees(recoveryAuthority, _woundStageBundle)))
            throw new ArgumentException("Recovery publication requires its exact completed recovery stages.", nameof(woundStageBundle));
        _jointRepairCommonAuthority = jointRepairCommonAuthority;
        if ((_woundStageBundle?.PreparedPlan.JointRepairContinuationAuthority is not null || _jointRepairCommonAuthority is not null) &&
            (_pendingGmPacket is not null || _jointRepairCommonAuthority is null || _woundPublication is null ||
             _treatmentResourcePublicationAuthority is not null || _directWoundPublicationAuthority is not null ||
             !_jointRepairCommonAuthority.AgreesWith(_woundStageBundle, _jointRepairCommonAuthority.Anchors, OwnerAuthority) ||
             _woundPublication.WoundAnchorPlanFingerprint != _jointRepairCommonAuthority.Anchors.Fingerprint))
            throw new ArgumentException("Joint common plan requires its exact complete anchored union authority.", nameof(jointRepairCommonAuthority));
        if (_woundStageBundle is not null && liveWoundCompletion is null &&
            _woundPublication is not null &&
            carrierComposition is not null)
        {
            var final = _woundStageBundle.FinalPlan;
            if (!ObjectMapsEqual(
                    _effectCarrierAfterImages,
                    carrierComposition.EffectCarrierAfterImages) ||
                !ObjectMapsEqual(
                    _ownerCompanionAfterImages,
                    carrierComposition.OwnerCompanionAfterImages) ||
                EffectPlan is null ||
                !string.Equals(
                    _woundStageBundle.BundleFingerprint,
                    _woundPublication.WoundStageBundleFingerprint,
                    StringComparison.Ordinal) ||
                !string.Equals(
                    WoundAcceptedTurnFingerprints
                        .ComputeAcceptedEffectPlanPayload(EffectPlan),
                    _woundPublication.FinalEffectPlanFingerprint,
                    StringComparison.Ordinal) ||
                (_woundPublication.WoundAnchorPlanFingerprint is null &&
                 (!JsonNode.DeepEquals(
                     final.IdentityIndexAfterImage,
                     _woundPublication.IdentityAfterImage) ||
                  !JsonNode.DeepEquals(
                      final.HistoryAfterImage,
                      _woundPublication.HistoryAfterImage))))
            {
                throw new ArgumentException(
                    "Wound publication and all carrier maps must equal one proof-bound composition for the exact wound stages and final effect plan; competing or drifted effect/wound producers are forbidden.",
                    nameof(woundStageBundle));
            }
        }
        if (liveWoundCompletion is not null &&
            (carrierComposition is null || _woundPublication is null ||
             !ObjectMapsEqual(_effectCarrierAfterImages,
                 carrierComposition.EffectCarrierAfterImages) ||
             !ObjectMapsEqual(_ownerCompanionAfterImages,
                 carrierComposition.OwnerCompanionAfterImages) ||
             EffectPlan is null ||
             !liveWoundCompletion.MatchesEffects(EffectPlan) ||
             WoundAcceptedTurnFingerprints.ComputeAcceptedEffectPlanPayload(
                 EffectPlan) != liveWoundCompletion.FinalEffectFingerprint ||
             _woundPublication.FinalEffectPlanFingerprint !=
                 liveWoundCompletion.FinalEffectFingerprint ||
             _woundPublication.WoundAnchorPlanFingerprint is not null ||
             !JsonNode.DeepEquals(liveWoundCompletion.FinalState.Identity,
                 _woundPublication.IdentityAfterImage) ||
             !JsonNode.DeepEquals(liveWoundCompletion.FinalState.History,
                 _woundPublication.HistoryAfterImage)))
            throw new ArgumentException(
                "Live wound publication must equal one owner-sealed chain and its typed common composition.",
                nameof(liveWoundCompletion));
        TouchedPaths = NormalizePaths(touchedPaths, nameof(touchedPaths));
        ConsumedPaths = NormalizePaths(consumedPaths, nameof(consumedPaths));
        ValidatePendingResolutionPublication();
        ValidateWholeRootProducerConflicts();
        ValidatePathCoverage();
        PreparedPlanFingerprint =
            AcceptedMechanicsPlanFingerprints.ComputePrepared(this);
    }

    internal string InputFingerprint { get; }

    internal JsonObject DefinitionAfterImage => _definitionAfterImage.DeepClone().AsObject();

    internal JsonObject StateAfterImage => _stateAfterImage.DeepClone().AsObject();

    internal JsonObject HistoryAfterImage => _historyAfterImage.DeepClone().AsObject();

    internal IReadOnlyDictionary<string, JsonObject> EffectCarrierAfterImages =>
        ReadOnlyObjects(_effectCarrierAfterImages);

    internal JsonObject EffectIdentityAfterImage => _effectIdentityAfterImage.DeepClone().AsObject();

    internal IReadOnlyDictionary<string, JsonObject?> PendingAfterImages =>
        ReadOnlyNullableObjects(_pendingAfterImages);

    internal bool AwaitsPendingResolution => _pendingGmPacket != null;

    internal JsonObject? PendingGmPacket => _pendingGmPacket?.DeepClone().AsObject();

    internal AcceptedMechanicsPendingPublicationAuthority?
        PendingPublicationAuthority => _pendingPublicationAuthority;

    internal IReadOnlyDictionary<string, JsonObject> OwnerCompanionAfterImages =>
        ReadOnlyObjects(_ownerCompanionAfterImages);

    internal IReadOnlyList<AcceptedMechanicsOwnerTransition> OwnerTransitions =>
        Array.AsReadOnly(_ownerTransitions.Select(static value => value.Clone()).ToArray());

    internal IReadOnlyDictionary<string, CanonicalBeforeImage> BeforeImages =>
        AcceptedMechanicsPlanBinding.CloneReadOnlyBeforeImages(_beforeImages);

    internal IReadOnlyList<string> TouchedPaths { get; }

    internal IReadOnlyList<string> ConsumedPaths { get; }

    internal AcceptedMechanicsAuthorityFingerprints AuthorityFingerprints { get; }

    internal IReadOnlyList<ResourceAppliedEvent> ResourceEvents =>
        Array.AsReadOnly(_resourceEvents.ToArray());

    internal ResourceProjectionInput ProjectionInput { get; }

    internal ResourceOwnerAuthority OwnerAuthority { get; }

    internal EffectAcceptedTurnPlan? EffectPlan { get; }

    /// <summary>Tests the sealed stage family without cloning the immutable wound bundle.</summary>
    internal bool HasWoundStageBundle => _woundStageBundle is not null;

    /// <summary>Classifies sealed original-turn stages without cloning or granting authority.</summary>
    internal bool HasOrdinaryOriginalTurnWoundStages => _woundStageBundle?.IsOrdinaryOriginalTurn == true;

    /// <summary>
    /// Gets a detached, fully validated wound bundle when this object contains wound stages.
    /// </summary>
    internal AcceptedMechanicsWoundStageBundle? WoundStageBundle
    {
        get
        {
            using var operationTiming = FileSystemManager.MeasureCurrentOperation("WoundBundle.PlanGetter");
            return _woundStageBundle?.DetachedCopy();
        }
    }

    internal bool IsMortalReceiptOnlyWoundPublication { get; }

    // Inspect the sealed private family without cloning/revalidating the complete bundle.
    // Publication still requires the owner's current lease and original-source proof.
    internal AfterlifeWoundHealingPlanner.Continuation? SpiritualHealingContinuation =>
        _woundStageBundle?.SpiritualHealingContinuation;

    // Read the actual sealed companion without detaching the entire stage bundle.
    internal WoundAcceptedTurnPlanner.MortalDiagnosisContinuation? MortalDiagnosisContinuation =>
        _woundStageBundle?.MortalDiagnosisContinuation;

    /// <summary>
    /// Gets the ordered owner-sealed live wound proof fingerprint, when present.
    /// </summary>
    internal string? LiveWoundProofFingerprint { get; }

    internal bool HasWholeCarrierAfterImage(string path) =>
        _ownerCompanionAfterImages.ContainsKey(path) || _effectCarrierAfterImages.ContainsKey(path) ||
        _woundPublication?.HasCarrierAfterImage(path) == true;

    internal IReadOnlyDictionary<string, JsonObject> WoundCarrierAfterImages =>
        _woundPublication?.CarrierAfterImages ??
        new ReadOnlyDictionary<string, JsonObject>(
            new Dictionary<string, JsonObject>(StringComparer.Ordinal));

    internal JsonObject? WoundIdentityAfterImage =>
        _woundPublication?.IdentityAfterImage;

    internal JsonObject? WoundHistoryAfterImage =>
        _woundPublication?.HistoryAfterImage;

    internal string? WoundAnchorPlanFingerprint =>
        _woundPublication?.WoundAnchorPlanFingerprint;

    internal AcceptedMechanicsDirectWoundPublicationAuthority?
        DirectWoundPublicationAuthority =>
        _directWoundPublicationAuthority?.DetachedCopy();

    internal WoundAcceptedTurnPlanner.MortalJointRepairCommonAuthority? JointRepairCommonAuthority =>
        _jointRepairCommonAuthority;

    internal MortalWoundTreatmentResourcePublicationAuthority?
        TreatmentResourcePublicationAuthority =>
        _treatmentResourcePublicationAuthority;

    internal string PreparedPlanFingerprint { get; }

    private void ValidatePendingResolutionPublication()
    {
        if (_pendingGmPacket is null)
        {
            if (_pendingPublicationAuthority is not null)
            {
                throw new ArgumentException(
                    "A non-pending plan cannot expose pending publication authority.",
                    nameof(_pendingPublicationAuthority));
            }
            return;
        }
        if (_pendingPublicationAuthority is null)
        {
            throw new ArgumentException(
                "A pending accepted plan requires exact accepted-turn publication authority.",
                nameof(_pendingPublicationAuthority));
        }
        var exactTouched = new HashSet<string>(StringComparer.Ordinal)
        {
            DefinitionPath,
            StatePath,
            HistoryPath,
            CanonicalResourceOwnerAuthorityComposer.AuthorityPath,
            EffectAcceptedTurnPlan.IdentityIndexPath,
            ResourcePendingResolutionState.PendingPath
        };
        if (_pendingAfterImages.Count != 1 ||
            _effectCarrierAfterImages.Count != 0 ||
            _ownerCompanionAfterImages.Count != 0 ||
            _ownerTransitions.Length != 0 ||
            _resourceEvents.Length != 0 ||
            ConsumedPaths.Count != 0 ||
            !exactTouched.SetEquals(TouchedPaths))
        {
            throw new ArgumentException(
                "A pending accepted plan may carry only the one technical pending write and no publish/delete mechanics.",
                nameof(_pendingAfterImages));
        }
        if (_woundStageBundle is not null &&
            (EffectPlan is null ||
             !string.Equals(
                 WoundAcceptedTurnFingerprints.ComputeAcceptedEffectPlanPayload(
                     EffectPlan),
                 WoundAcceptedTurnFingerprints.ComputeAcceptedEffectPlanPayload(
                     _woundStageBundle.EffectBatchPlan.EffectPlan),
                 StringComparison.Ordinal)))
        {
            throw new ArgumentException(
                "A pending wound plan must retain the exact sealed wound effect stage.",
                nameof(EffectPlan));
        }
        if (!_pendingAfterImages.TryGetValue(
                ResourcePendingResolutionState.PendingPath,
                out var pendingRoot) ||
            pendingRoot is null ||
            !TouchedPaths.Contains(
                ResourcePendingResolutionState.PendingPath,
                StringComparer.Ordinal))
        {
            throw new ArgumentException(
                "A pending accepted plan requires one non-null touched technical pending after-image.",
                nameof(_pendingAfterImages));
        }

        var definitions = ResourceDefinitionCatalog.ParseCanonical(
            _definitionAfterImage.ToJsonString(),
            allowMissingPristine: false);
        if (!definitions.IsValid || definitions.Catalog is null)
        {
            throw new ArgumentException(
                "A pending accepted plan requires a canonical resource definition catalog.",
                nameof(_definitionAfterImage));
        }
        var pending = ResourcePendingResolutionState.ParseCanonical(
            pendingRoot.ToJsonString(),
            definitions.Catalog,
            allowMissingPristine: false);
        if (!pending.IsValid ||
            pending.State is null ||
            pending.State.Requests.Count == 0 ||
            !JsonNode.DeepEquals(
                _pendingGmPacket,
                pending.State.BuildSafeGmPacket()))
        {
            throw new ArgumentException(
                "A pending accepted plan requires canonical active requests and their exact safe GM packet.",
                nameof(_pendingGmPacket));
        }
        if (!string.Equals(
                pending.State.SessionId,
                _pendingPublicationAuthority.SessionId,
                StringComparison.Ordinal) ||
            pending.State.Requests.Any(request =>
                !string.Equals(
                    request.SessionId,
                    _pendingPublicationAuthority.SessionId,
                    StringComparison.Ordinal) ||
                !string.Equals(
                    request.AcceptedRequestId,
                    _pendingPublicationAuthority.AcceptedRequestId,
                    StringComparison.Ordinal) ||
                request.RequestTurn != _pendingPublicationAuthority.Turn ||
                !string.Equals(
                    request.FullTurnFingerprint,
                    _pendingPublicationAuthority.FullTurnFingerprint,
                    StringComparison.Ordinal) ||
                !string.Equals(
                    request.SemanticTurnFingerprint,
                    _pendingPublicationAuthority.SemanticTurnFingerprint,
                    StringComparison.Ordinal)) ||
            !string.Equals(
                AcceptedMechanicsPendingPublicationAuthority
                    .ComputePendingStateFingerprint(
                        pending.State.ToCanonicalRoot()),
                _pendingPublicationAuthority.PendingStateFingerprint,
                StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "A pending accepted plan must belong to the exact session, request, turn, and full and semantic accepted-turn fingerprints.",
                nameof(_pendingPublicationAuthority));
        }
    }

    private void ValidatePathCoverage()
    {
        if (_woundStageBundle is not null &&
            !WoundAcceptedTurnSnapshotContract.HasCompleteBeforeImages(
                _beforeImages,
                out var missingWoundAuthorityPath))
        {
            throw new ArgumentException(
                $"Wound accepted mechanics path '{missingWoundAuthorityPath}' has no exact before-image.",
                nameof(BeforeImages));
        }

        var touched = new HashSet<string>(TouchedPaths, StringComparer.Ordinal);
        var required = new HashSet<string>(StringComparer.Ordinal)
        {
            DefinitionPath,
            StatePath,
            HistoryPath,
            CanonicalResourceOwnerAuthorityComposer.AuthorityPath,
            EffectAcceptedTurnPlan.IdentityIndexPath
        };
        required.UnionWith(_effectCarrierAfterImages.Keys);
        if (_woundPublication is not null)
        {
            required.UnionWith(_woundPublication.CarrierAfterImages.Keys);
            required.Add(WoundIdentityState.StatePath);
            required.Add(WoundHistoryState.HistoryPath);
        }
        required.UnionWith(_pendingAfterImages.Keys);
        required.UnionWith(_ownerCompanionAfterImages.Keys);
        required.UnionWith(_ownerTransitions.Select(static value => value.Path));
        required.UnionWith(ConsumedPaths);
        foreach (var path in required)
        {
            if (!touched.Contains(path))
                throw new ArgumentException($"Plan path '{path}' is not declared touched.", nameof(TouchedPaths));
        }
        foreach (var path in TouchedPaths)
        {
            if (!_beforeImages.ContainsKey(path))
                throw new ArgumentException($"Plan path '{path}' has no exact before-image.", nameof(BeforeImages));
        }
    }

    private void ValidateWholeRootProducerConflicts()
    {
        var producers = new Dictionary<string, string>(StringComparer.Ordinal);
        AddProducers(
            new[] { DefinitionPath, StatePath, HistoryPath },
            "resource",
            producers);
        AddProducers(
            new[] { CanonicalResourceOwnerAuthorityComposer.AuthorityPath },
            "resource owner authority",
            producers);
        AddProducers(
            new[] { EffectAcceptedTurnPlan.IdentityIndexPath },
            "effect identity",
            producers);
        AddProducers(_effectCarrierAfterImages.Keys, "effect", producers);
        if (_woundPublication is not null)
        {
            AddProducers(
                new[]
                {
                    WoundIdentityState.StatePath,
                    WoundHistoryState.HistoryPath
                },
                "wound identity/history",
                producers);
            AddProducers(_woundPublication.CarrierAfterImages.Keys, "wound", producers);
        }
        AddProducers(_ownerCompanionAfterImages.Keys, "owner", producers);
        AddProducers(
            _ownerTransitions
                .Select(static value => value.Path)
                .Distinct(StringComparer.Ordinal),
            "transition",
            producers);
        AddProducers(
            _pendingAfterImages
                .Where(static pair => pair.Value is not null)
                .Select(static pair => pair.Key),
            "pending",
            producers);
        AddProducers(
            _pendingAfterImages
                .Where(static pair => pair.Value is null)
                .Select(static pair => pair.Key)
                .Concat(ConsumedPaths)
                .Distinct(StringComparer.Ordinal),
            "delete",
            producers);
    }

    private static void AddProducers(
        IEnumerable<string> paths,
        string producer,
        IDictionary<string, string> producers)
    {
        foreach (var path in paths)
        {
            if (producers.TryGetValue(path, out var existing))
            {
                throw new ArgumentException(
                    $"Plan path '{path}' has competing {existing} and {producer} whole-root producers.",
                    nameof(paths));
            }
            producers.Add(path, producer);
        }
    }

    private static JsonObject Clone(JsonObject value, string parameterName) =>
        (value ?? throw new ArgumentNullException(parameterName)).DeepClone().AsObject();

    private static Dictionary<string, JsonObject> CloneObjects(
        IReadOnlyDictionary<string, JsonObject> values,
        string parameterName)
    {
        ArgumentNullException.ThrowIfNull(values, parameterName);
        var result = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var pair in values)
        {
            AcceptedMechanicsPlanBinding.ValidatePath(pair.Key, parameterName);
            result.Add(pair.Key, Clone(pair.Value, parameterName));
        }
        return result;
    }

    private static Dictionary<string, JsonObject?> CloneNullableObjects(
        IReadOnlyDictionary<string, JsonObject?> values,
        string parameterName)
    {
        ArgumentNullException.ThrowIfNull(values, parameterName);
        var result = new Dictionary<string, JsonObject?>(StringComparer.Ordinal);
        foreach (var pair in values)
        {
            AcceptedMechanicsPlanBinding.ValidatePath(pair.Key, parameterName);
            result.Add(pair.Key, pair.Value?.DeepClone().AsObject());
        }
        return result;
    }

    private static Dictionary<string, CanonicalBeforeImage> CloneBeforeImages(
        IReadOnlyDictionary<string, CanonicalBeforeImage> values,
        string parameterName)
    {
        ArgumentNullException.ThrowIfNull(values, parameterName);
        var result = new Dictionary<string, CanonicalBeforeImage>(StringComparer.Ordinal);
        foreach (var pair in values)
        {
            AcceptedMechanicsPlanBinding.ValidatePath(pair.Key, parameterName);
            ArgumentNullException.ThrowIfNull(pair.Value);
            result.Add(
                pair.Key,
                new CanonicalBeforeImage(pair.Value.Existed, pair.Value.Bytes));
        }
        return result;
    }

    private static IReadOnlyDictionary<string, JsonObject> ReadOnlyObjects(
        IReadOnlyDictionary<string, JsonObject> values) =>
        new ReadOnlyDictionary<string, JsonObject>(values.ToDictionary(
            static pair => pair.Key,
            static pair => pair.Value.DeepClone().AsObject(),
            StringComparer.Ordinal));

    private static IReadOnlyDictionary<string, JsonObject?> ReadOnlyNullableObjects(
        IReadOnlyDictionary<string, JsonObject?> values) =>
        new ReadOnlyDictionary<string, JsonObject?>(values.ToDictionary(
            static pair => pair.Key,
            static pair => pair.Value?.DeepClone().AsObject(),
            StringComparer.Ordinal));

    private static bool ObjectMapsEqual(
        IReadOnlyDictionary<string, JsonObject> first,
        IReadOnlyDictionary<string, JsonObject> second) =>
        first.Count == second.Count &&
        first.All(pair => second.TryGetValue(pair.Key, out var value) &&
            JsonNode.DeepEquals(pair.Value, value));

    private static IReadOnlyList<string> NormalizePaths(
        IReadOnlyList<string> paths,
        string parameterName)
    {
        ArgumentNullException.ThrowIfNull(paths, parameterName);
        foreach (var path in paths)
            AcceptedMechanicsPlanBinding.ValidatePath(path, parameterName);
        return Array.AsReadOnly(paths
            .Distinct(StringComparer.Ordinal)
            .OrderBy(static path => path, StringComparer.Ordinal)
            .ToArray());
    }
}

internal static class AcceptedMechanicsPlanFingerprints
{
    private const string Version = "1";
    private const string InputDomain =
        "book_of_eternity.accepted_mechanics.input";
    private const string PreparedDomain =
        "book_of_eternity.accepted_mechanics.prepared_plan";
    private const string PlanningInputDomain =
        "book_of_eternity.accepted_mechanics.planning_input";

    internal static string ComputeInput(AcceptedMechanicsPlanBinding binding)
    {
        using var timing = FileSystemManager.MeasureCurrentPassiveOperation("MechanicsFingerprint.Binding");
        ArgumentNullException.ThrowIfNull(binding);
        var fields = new List<string?>
        {
            InputDomain,
            Version,
            binding.SessionId,
            binding.RequestId,
            binding.SnapshotToken,
            binding.Realm,
            Number(binding.Turn),
            Canonical(binding.AcceptedEvents),
            Canonical(binding.ResourceCommands),
            Canonical(binding.EffectCommands),
            Canonical(binding.PendingInput),
            Canonical(binding.InternalInputs)
        };
        AppendOptionalJson(fields, binding.WoundCommands);
        var woundInput = binding.WoundInput;
        fields.Add(woundInput is null ? null : "present");
        fields.Add(woundInput is null
            ? null
            : WoundAcceptedTurnFingerprints.ComputeInput(woundInput));
        AppendAuthorities(fields, binding.AuthorityFingerprints);
        using (FileSystemManager.MeasureCurrentPassiveOperation("MechanicsFingerprint.Binding.BeforeImages"))
            AppendBeforeImages(fields, binding.BeforeImages);
        return WoundAcceptedTurnFingerprintWriter.Compute(fields);
    }

    internal static string ComputePrepared(AcceptedMechanicsPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var fields = new List<string?>
        {
            PreparedDomain,
            Version,
            plan.InputFingerprint,
            Canonical(plan.DefinitionAfterImage),
            Canonical(plan.StateAfterImage),
            Canonical(plan.HistoryAfterImage)
        };
        AppendAuthorities(fields, plan.AuthorityFingerprints);
        AppendObjectMap(fields, plan.EffectCarrierAfterImages);
        fields.Add(Canonical(plan.EffectIdentityAfterImage));
        AppendNullableObjectMap(fields, plan.PendingAfterImages);
        AppendOptionalJson(fields, plan.PendingGmPacket);
        AppendPendingPublicationAuthority(
            fields,
            plan.PendingPublicationAuthority);
        AppendObjectMap(fields, plan.OwnerCompanionAfterImages);
        AppendOwnerTransitions(fields, plan.OwnerTransitions);
        AppendResourceEvents(fields, plan.ResourceEvents);
        fields.Add(Canonical(plan.ProjectionInput.Definitions));
        fields.Add(Canonical(plan.ProjectionInput.State));
        fields.Add(Canonical(plan.ProjectionInput.History));
        fields.Add(plan.ProjectionInput.OwnerAuthorityFingerprint);
        fields.Add(plan.OwnerAuthority.Fingerprint);
        AppendEffectPlan(fields, plan.EffectPlan);
        AppendWoundStages(fields, plan.WoundStageBundle);
        fields.Add(plan.LiveWoundProofFingerprint);
        fields.Add(plan.WoundAnchorPlanFingerprint);
        fields.Add(plan.DirectWoundPublicationAuthority?.Fingerprint);
        fields.Add(plan.TreatmentResourcePublicationAuthority?.AuthorityFingerprint);
        if (plan.JointRepairCommonAuthority is { } jointCommon)
        { fields.Add("mortal_joint_repair_common"); fields.Add(jointCommon.Fingerprint); }
        AppendObjectMap(fields, plan.WoundCarrierAfterImages);
        AppendOptionalJson(fields, plan.WoundIdentityAfterImage);
        AppendOptionalJson(fields, plan.WoundHistoryAfterImage);
        AppendBeforeImages(fields, plan.BeforeImages);
        AppendOrdered(fields, plan.TouchedPaths);
        AppendOrdered(fields, plan.ConsumedPaths);
        return WoundAcceptedTurnFingerprintWriter.Compute(fields);
    }

    private static void AppendPendingPublicationAuthority(
        ICollection<string?> fields,
        AcceptedMechanicsPendingPublicationAuthority? authority)
    {
        if (authority is null)
        {
            fields.Add(null);
            return;
        }
        fields.Add("present");
        fields.Add(authority.SessionId);
        fields.Add(authority.AcceptedRequestId);
        fields.Add(authority.Turn.ToString(CultureInfo.InvariantCulture));
        fields.Add(authority.FullTurnFingerprint);
        fields.Add(authority.SemanticTurnFingerprint);
        fields.Add(authority.PendingStateFingerprint);
    }

    internal static string ComputePlanningInput(AcceptedMechanicsInput input)
    {
        using var timing = FileSystemManager.MeasureCurrentPassiveOperation("MechanicsFingerprint.PlanningInput");
        ArgumentNullException.ThrowIfNull(input);
        var fields = new List<string?>
        {
            PlanningInputDomain,
            Version,
            ComputeInput(input.CreateBinding())
        };
        if (input.PlanningContext?.JointRepairCommonAuthority is { } jointCommon)
        { fields.Add("mortal_joint_repair_common"); fields.Add(jointCommon.Fingerprint); }
        AppendWoundStages(fields, input.PlanningContext?.WoundStageBundle);
        fields.Add(input.PlanningContext?.WoundAnchorPlan?.Fingerprint);
        fields.Add(
            input.PlanningContext?.DirectWoundPublicationAuthority?.Fingerprint);
        fields.Add(
            input.PlanningContext?.TreatmentResourcePublicationAuthority
                ?.AuthorityFingerprint);
        return WoundAcceptedTurnFingerprintWriter.Compute(fields);
    }

    private static void AppendWoundStages(
        ICollection<string?> fields,
        AcceptedMechanicsWoundStageBundle? bundle)
    {
        if (bundle is null)
        {
            fields.Add(null);
            return;
        }
        fields.Add("present");
        var input = bundle.Input;
        var prepared = bundle.PreparedPlan;
        var effect = bundle.EffectBatchPlan;
        var final = bundle.FinalPlan;
        fields.Add(WoundAcceptedTurnFingerprints.ComputeInput(input));
        fields.Add(WoundAcceptedTurnFingerprints.ComputePreparation(prepared));
        fields.Add(WoundAcceptedTurnFingerprints.ComputeEffectInput(
            prepared,
            effect.EffectInput));
        fields.Add(WoundAcceptedTurnFingerprints.ComputeEffectPlan(
            prepared,
            effect.EffectInput,
            effect.EffectPlan,
            effect.ApplicationResults,
            effect.TerminationResults));
        fields.Add(WoundAcceptedTurnFingerprints.ComputeFinal(
            prepared,
            effect,
            final.CarrierContributions,
            final.IdentityIndexAfterImage,
            final.HistoryAfterImage,
            final.TransitionIntents));
        fields.Add(bundle.BundleFingerprint);
    }

    private static void AppendEffectPlan(
        ICollection<string?> fields,
        EffectAcceptedTurnPlan? plan)
    {
        if (plan is null)
        {
            fields.Add(null);
            return;
        }
        fields.Add("present");
        fields.Add(WoundAcceptedTurnFingerprints
            .ComputeAcceptedEffectPlanPayload(plan));
    }

    private static void AppendAuthorities(
        ICollection<string?> fields,
        AcceptedMechanicsAuthorityFingerprints value)
    {
        var entries = value.Enumerate()
            .OrderBy(static pair => pair.Key, StringComparer.Ordinal)
            .ToArray();
        fields.Add(Number(entries.Length));
        foreach (var pair in entries)
        {
            fields.Add(pair.Key);
            fields.Add(pair.Value);
        }
    }

    private static void AppendBeforeImages(
        ICollection<string?> fields,
        IReadOnlyDictionary<string, CanonicalBeforeImage> values)
    {
        fields.Add(Number(values.Count));
        foreach (var pair in values.OrderBy(
                     static pair => pair.Key,
                     StringComparer.Ordinal))
        {
            fields.Add(pair.Key);
            fields.Add(pair.Value.Existed ? "present" : "missing");
            fields.Add(pair.Value.Bytes is null
                ? null
                : Convert.ToBase64String(pair.Value.Bytes));
        }
    }

    private static void AppendObjectMap(
        ICollection<string?> fields,
        IReadOnlyDictionary<string, JsonObject> values)
    {
        fields.Add(Number(values.Count));
        foreach (var pair in values.OrderBy(
                     static pair => pair.Key,
                     StringComparer.Ordinal))
        {
            fields.Add(pair.Key);
            fields.Add(Canonical(pair.Value));
        }
    }

    private static void AppendNullableObjectMap(
        ICollection<string?> fields,
        IReadOnlyDictionary<string, JsonObject?> values)
    {
        fields.Add(Number(values.Count));
        foreach (var pair in values.OrderBy(
                     static pair => pair.Key,
                     StringComparer.Ordinal))
        {
            fields.Add(pair.Key);
            AppendOptionalJson(fields, pair.Value);
        }
    }

    private static void AppendOwnerTransitions(
        ICollection<string?> fields,
        IReadOnlyList<AcceptedMechanicsOwnerTransition> values)
    {
        fields.Add(Number(values.Count));
        foreach (var value in values)
            fields.Add(Canonical(value.ToFingerprintNode()));
    }

    private static void AppendResourceEvents(
        ICollection<string?> fields,
        IReadOnlyList<ResourceAppliedEvent> values)
    {
        fields.Add(Number(values.Count));
        foreach (var value in values)
        {
            fields.Add(value.EventKind);
            fields.Add(value.OperationId);
            fields.Add(value.EventRef);
            fields.Add(value.Coordinate.Realm);
            fields.Add(value.Coordinate.OwnerKind.ToString());
            fields.Add(value.Coordinate.ResourceOwnerId);
            fields.Add(value.Coordinate.ResourceKey);
            fields.Add(value.Before.ToString("G29", CultureInfo.InvariantCulture));
            fields.Add(value.After.ToString("G29", CultureInfo.InvariantCulture));
            fields.Add(value.AppliedAmount.ToString(
                "G29",
                CultureInfo.InvariantCulture));
            fields.Add(Number(value.Turn));
            fields.Add(Number(value.ExecutionSequence));
            fields.Add(value.SourceFingerprint);
        }
    }

    private static void AppendOptionalJson(
        ICollection<string?> fields,
        JsonObject? value)
    {
        fields.Add(value is null ? null : "present");
        if (value is not null)
            fields.Add(Canonical(value));
    }

    private static void AppendOrdered(
        ICollection<string?> fields,
        IReadOnlyList<string> values)
    {
        fields.Add(Number(values.Count));
        foreach (var value in values)
            fields.Add(value);
    }

    private static string? Canonical(JsonNode? value) =>
        WoundAcceptedTurnFingerprintWriter.CanonicalJson(value);

    private static string Number(int value) =>
        value.ToString(CultureInfo.InvariantCulture);
}

internal sealed record AcceptedMechanicsPlanningResult
{
    private readonly ValidationIssue[] _issues;

    internal AcceptedMechanicsPlanningResult(
        AcceptedMechanicsPlan? plan,
        IReadOnlyList<ValidationIssue> issues)
    {
        Plan = plan;
        ArgumentNullException.ThrowIfNull(issues);
        _issues = issues.ToArray();
    }

    public AcceptedMechanicsPlan? Plan { get; }

    public IReadOnlyList<ValidationIssue> Issues =>
        Array.AsReadOnly(_issues.ToArray());

    public bool Success => Plan != null && Issues.Count == 0;
}
