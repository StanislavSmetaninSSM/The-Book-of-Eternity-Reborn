using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using BookOfEternityClient.Configuration;
using BookOfEternityClient.Core;
using BookOfEternityClient.UI;

namespace BookOfEternityClient.Services;

internal static partial class MortalQteDecisionPublication
{
    private const string JointHashDomain = "T070-MORTAL-QTE-JOINT-COMMON-PUBLICATION-V2\n";
    private static readonly string[] JointFields = Fields.Concat(new[] { "jointTreatment", "consumedPrivatePaths", "progression", "outputBinding", "livingWorld" }).ToArray();
    private static readonly string[] JointTreatmentFields = ["operationKey", "attemptId", "requestFingerprint",
        "persistedResultFingerprint", "resourceFinalizationFingerprint", "repairCheckpointFingerprint", "treatmentHistoryOrdinal"];
    private static readonly string[] JointFootprintPaths = FootprintPaths
        .Concat(MortalItemCanonicalProjectionPlanner.ProjectionRootPaths)
        .Concat(CanonicalResourceOwnerAuthorityComposer.SourceAuthorityPaths)
        .Concat(GameEngine.MortalJointInactiveTailPaths)
        .Concat(MortalLivingWorldSource.DomainPaths)
        .Concat([MortalLivingWorldSource.WorldTimePath, MortalLivingWorldSource.ReportPath, MortalLivingWorldSource.HistoryPath])
        .Append(WoundAcceptedTurnSnapshotContract.PendingResolutionPath)
        .Distinct(StringComparer.Ordinal).OrderBy(path => path, StringComparer.Ordinal).ToArray();
    private static readonly object JointHistorySuffixIssuer = new();

    // Diagnostic continuity only. This witness never issues a command, permits
    // resubmission, takes a plan, or substitutes for the fresh physical proof.
    internal sealed class JointCompletedWitness
    {
        private readonly FileSystemManager _files;
        private readonly string _generation;
        private readonly string _fingerprint;
        private readonly string _sessionId;
        private readonly string _requestId;
        private readonly string _snapshotToken;
        private readonly int _turn;
        private JointCompletedWitness(FileSystemManager files, JsonObject root)
        {
            _files = files; _generation = Text(root, "generation"); _fingerprint = JointImmutableFingerprint(root);
            _sessionId = Text(root, "sessionId"); _requestId = Text(root, "requestId");
            _snapshotToken = Text(root, "snapshotToken"); _turn = JointInteger(root, "turn");
        }
        internal static async Task<JointCompletedWitness> ReadAsync(FileSystemManager files,
            FileSystemManager.CanonicalWriteLease lease, string sessionId, string requestId, string snapshotToken, int turn)
        {
            var proof = await ReadCompletedProofAsync(files, lease, ReadInspectionSnapshot(files, lease));
            if (proof.Root["schemaVersion"]?.GetValue<int>() != 2 || Text(proof.Root, "sessionId") != sessionId ||
                Text(proof.Root, "requestId") != requestId || Text(proof.Root, "snapshotToken") != snapshotToken ||
                JointInteger(proof.Root, "turn") != turn)
                throw Invalid("joint_completed_witness_binding");
            return new(files, proof.Root);
        }
        internal async Task ValidateCurrentAsync(FileSystemManager files, FileSystemManager.CanonicalWriteLease lease)
        {
            files.EnsureCanonicalWriteLeaseActive(lease);
            if (!ReferenceEquals(files, _files) || !files.IsCurrentSessionGeneration(lease, _generation))
                throw Invalid("joint_completed_witness_owner");
            var current = await ReadAsync(files, lease, _sessionId, _requestId, _snapshotToken, _turn);
            if (current._fingerprint != _fingerprint) throw Invalid("joint_completed_witness_changed");
        }
    }

    internal static Task<JointCompletedWitness> ReadJointCompletedWitnessAsync(FileSystemManager files,
        FileSystemManager.CanonicalWriteLease lease, string sessionId, string requestId, string snapshotToken, int turn) =>
        JointCompletedWitness.ReadAsync(files, lease, sessionId, requestId, snapshotToken, turn);

    // These current physical reads, rather than the diagnostic witness or a
    // parsed marker, gate post-publication validation and exact continuation.
    internal static async Task<bool> IsCurrentJointCompletedFamilyAsync(FileSystemManager files,
        FileSystemManager.CanonicalWriteLease lease, string sessionId, string requestId, string snapshotToken, int turn)
    {
        var proof = await ReadCompletedProofAsync(files, lease, ReadInspectionSnapshot(files, lease));
        if (proof.Root["schemaVersion"]?.GetValue<int>() != 2) return false;
        RequireJointCompletionTuple(proof, sessionId, requestId, snapshotToken, turn);
        // Past commit and today's permission remain separate. This readonly
        // classification grants no continuation when foreign commands appear.
        return true;
    }

    /// <summary>
    /// Validates the current completed family inside an existing or independently completed source DATA lifetime.
    /// </summary>
    /// <param name="files">
    /// Exact manager whose original readers and source dependencies remain authoritative.
    /// </param>
    /// <param name="lease">
    /// Active caller-owned physical lease; this method neither replaces nor closes it.
    /// </param>
    /// <param name="sessionId">
    /// Expected original session identity.
    /// </param>
    /// <param name="requestId">
    /// Expected original request identity.
    /// </param>
    /// <param name="snapshotToken">
    /// Exact authenticated original token.
    /// </param>
    /// <param name="turn">
    /// Expected original positive turn.
    /// </param>
    /// <returns>
    /// Completion after all original proof and continuation checks and an owning fresh source fence.
    /// An existing outer source or reserved owner retains its original completion responsibility.
    /// </returns>
    internal static async Task ValidateCurrentJointCompletionAsync(FileSystemManager files,
        FileSystemManager.CanonicalWriteLease lease, string sessionId, string requestId, string snapshotToken, int turn)
    {
        using var source = files.BeginSourceDataOperationIfNeeded();
        var proof = await ReadCompletedProofAsync(files, lease, ReadInspectionSnapshot(files, lease));
        RequireJointCompletionTuple(proof, sessionId, requestId, snapshotToken, turn);
        await RequireNoJointContinuationCommandsAsync(files, lease);
        if (source is not null) await source.CompleteAsync();
    }

    internal static async Task<WoundAcceptedTurnOutputBindingResult?> TryBindExactJointContinuationAsync(FileSystemManager files,
        FileSystemManager.CanonicalWriteLease lease, string sessionId, string requestId, string snapshotToken, int turn)
    {
        var proof = await ReadCompletedProofAsync(files, lease, ReadInspectionSnapshot(files, lease));
        if (proof.Root["schemaVersion"]?.GetValue<int>() != 2) return null; // old v1 caller unchanged
        RequireJointCompletionTuple(proof, sessionId, requestId, snapshotToken, turn);
        await RequireNoJointContinuationCommandsAsync(files, lease);
        var basis = MortalJointAcceptedOutputBasis.Read(proof.Root["outputBinding"]);
        await RequireExactJointPublicOutputsAsync(files, lease, proof.Root, basis);
        var roots = new Dictionary<string, JsonObject?>(StringComparer.Ordinal);
        foreach (var path in new[] { WoundCarrierCatalog.PlayerPath, WoundCarrierCatalog.NpcPath,
            WoundCarrierCatalog.EnemiesPath, WoundCarrierCatalog.AlliesPath, WoundCarrierCatalog.AfterlifeProfilesPath })
        {
            var bytes = await files.ReadFileBytesAsync(lease, path);
            roots.Add(path, bytes is null ? null : StrictJsonAuthority.Deserialize<JsonObject>(CanonicalJsonUtf8.DecodeOneOptionalBom(bytes),
                SharedJsonOptions.PrettyCamelCaseUnsafeRelaxed, path));
        }
        var carriers = WoundCarrierCatalog.Build(new(roots[WoundCarrierCatalog.PlayerPath], roots[WoundCarrierCatalog.NpcPath],
            roots[WoundCarrierCatalog.EnemiesPath], roots[WoundCarrierCatalog.AlliesPath], roots[WoundCarrierCatalog.AfterlifeProfilesPath]));
        if (carriers.Issues.Count != 0 || proof.Receipt.WoundId is not { } woundId || !carriers.TryResolveOne(woundId, out var occurrence))
            throw Invalid("joint_continuation_acquisition_carrier");
        var sceneBytes = await files.ReadFileBytesAsync(lease, "output/narrative_response.json") ?? throw Invalid("joint_continuation_scene_missing");
        var output = ComposeJointContinuationPresentation(basis, occurrence.Wound, sceneBytes);
        // Bracket detached presentation with the complete physical proof; this
        // reconstructs no plan, request, hold, accepted event vector or command.
        await ValidateCurrentJointCompletionAsync(files, lease, sessionId, requestId, snapshotToken, turn);
        return output;
    }

    private static WoundAcceptedTurnOutputBindingResult ComposeJointContinuationPresentation(
        MortalJointAcceptedOutputBasis basis, WoundMaterializationEnvelope wound, byte[] sceneBytes)
    {
        var scene = StrictJsonAuthority.Deserialize<JsonObject>(CanonicalJsonUtf8.DecodeOneOptionalBom(sceneBytes),
            SharedJsonOptions.PrettyCamelCaseUnsafeRelaxed, "joint continuation scene") ?? throw Invalid("joint_continuation_scene_null");
        var localRef = basis.LocalWoundRef;
        var claim = new WoundAcquisitionNarrationClaim(localRef, wound.Origin.EventRef, wound.Classification.Domain,
            wound.Display.Name, wound.Severity.Rank, wound.Display.AcquisitionNarration);
        var output = WoundPlayerNotification.Compose(new(localRef, wound, claim, Text(scene, "response")));
        return output.Success && output.Notification is { } notification
            ? new([notification], output.Issues) : new(Array.Empty<WoundPlayerNotification>(), output.Issues);
    }

    // The fresh joint proof has already parsed the exact acquired carrier and
    // checked its receipt and all five carrier images. Keep only detached
    // presentation DATA within this invocation; no retained authority/cache.
    private sealed record JointPresentationSource(MortalJointAcceptedOutputBasis Basis,
        WoundMaterializationEnvelope Wound);

    // Story-private observation between its complete fresh applied entry and
    // exit proofs. It grants no authority to append, publish or skip source reads.
    internal sealed class JointStoryPresentationData
    {
        private readonly MortalJointAcceptedOutputBasis _basis;
        private readonly JsonObject _marker;
        private readonly WoundAcceptedTurnOutputBindingResult _output;

        private JointStoryPresentationData(JointPresentationSource source, JsonObject marker)
        {
            _basis = source.Basis;
            _marker = marker.DeepClone().AsObject();
            _output = ComposeJointContinuationPresentation(_basis, source.Wound, _basis.NarrativeBytes);
        }

        internal static JointStoryPresentationData FromFreshProof(object issuer, object proof)
        {
            if (!ReferenceEquals(issuer, JointProgressionPhaseIssuer) || proof is not CompletedProof { Presentation: { } presentation } completed)
                throw Invalid("joint_story_presentation_requires_fresh_proof");
            return new(presentation, completed.Root);
        }

        internal async Task<WoundAcceptedTurnOutputBindingResult> CompareAtBinderAsync(FileSystemManager files,
            FileSystemManager.CanonicalWriteLease lease, byte[] narrative)
        {
            if (!Same(narrative, _basis.NarrativeBytes)) throw Invalid("joint_continuation_changed_scene");
            await RequireNoJointContinuationCommandsAsync(files, lease);
            await RequireExactJointPublicOutputsAsync(files, lease, _marker, _basis);
            return _output;
        }
    }

    private static void RequireJointCompletionTuple(CompletedProof proof,
        string sessionId, string requestId, string snapshotToken, int turn)
    {
        if (proof.Root["schemaVersion"]?.GetValue<int>() != 2 || Text(proof.Root, "sessionId") != sessionId ||
            Text(proof.Root, "requestId") != requestId || Text(proof.Root, "snapshotToken") != snapshotToken || JointInteger(proof.Root, "turn") != turn)
            throw Invalid("joint_continuation_original_tuple");
    }

    private static async Task RequireNoJointContinuationCommandsAsync(FileSystemManager files, FileSystemManager.CanonicalWriteLease lease)
    {
        foreach (var path in MechanicalCommandPaths)
            if (await files.ReadFileBytesAsync(lease, path) is not null) throw Invalid("joint_continuation_foreign_command: " + path);
    }

    /// <summary>
    /// Successful parsed present history DATA inside one completed proof. The
    /// original parse is the source of the retained value; no caller can
    /// associate an unrelated parsed state with arbitrary text.
    /// </summary>
    internal sealed class CurrentHistoryComparison
    {
        private readonly PendingTurnSnapshotReadAuthority _original;
        private readonly string _text;
        private readonly WoundHistoryParseResult _parsed;

        private CurrentHistoryComparison(PendingTurnSnapshotReadAuthority original, string text, WoundHistoryParseResult parsed)
        {
            _original = original;
            _text = text;
            _parsed = parsed;
        }

        internal static (WoundHistoryParseResult Parsed, CurrentHistoryComparison? Comparison) Parse(
            PendingTurnSnapshotReadAuthority original, string? text)
        {
            var parsed = WoundHistoryState.Parse(text, WoundHistoryState.HistoryPath);
            return (parsed, text is not null && parsed.IsValid ? new(original, text, parsed) : null);
        }

        // Exact decoded present text from the later original reader is still
        // required. Never substitutes a read, issues, fallback or proof verdict.
        internal WoundHistoryParseResult? TryReuse(PendingTurnSnapshotReadAuthority original, string? currentText) =>
            ReferenceEquals(_original, original) && currentText is not null &&
            string.Equals(_text, currentText, StringComparison.Ordinal) ? _parsed : null;
    }

    // A non-authorizing read capability for exactly the validated typed TREAT row.
    // No ordinary adapter caller or parsed marker string can issue it.
    internal sealed class JointHistorySuffixProof
    {
        private readonly WoundHistoryTransition _row;
        private readonly CurrentHistoryComparison? _currentHistory;
        internal JointHistorySuffixProof(object issuer, WoundHistoryTransition row, CurrentHistoryComparison? currentHistory)
        {
            if (!ReferenceEquals(issuer, JointHistorySuffixIssuer)) throw Invalid("joint_history_issuer");
            _row = row;
            _currentHistory = currentHistory;
        }
        internal WoundHistoryParseResult? TryReuseCurrentHistory(PendingTurnSnapshotReadAuthority original, string? currentText) =>
            _currentHistory?.TryReuse(original, currentText);
        internal bool Matches(WoundHistoryTransition row) =>
            (row with { TransitionResult = null }) == (_row with { TransitionResult = null }) &&
            row.TreatmentResult is not null && _row.TreatmentResult is not null &&
            WoundAcceptedTurnFingerprintWriter.CanonicalJson(row.TreatmentResult.ToCanonicalJson()) ==
                WoundAcceptedTurnFingerprintWriter.CanonicalJson(_row.TreatmentResult.ToCanonicalJson());
    }

    internal static async Task<byte[]> CreateJointAsync(FileSystemManager fs, FileSystemManager.CanonicalWriteLease lease,
        MortalJointRepairPublicationTakeReceipt taken, IReadOnlyList<CanonicalLocalFileChange> prepared)
    {
        var probe = AcceptedTurnAuthorityRegistry.ProbeTakenJointRepairPublication(fs, lease, taken);
        if (!probe.IsValid) throw Invalid("joint_taken_receipt");
        var baseline = await CreateAsync(fs, lease, taken.Plan, taken.Common.Binding, prepared) ?? throw Invalid("joint_qte_receipt");
        var root = StrictJsonAuthority.Deserialize<JsonObject>(CanonicalJsonUtf8.DecodeOneOptionalBom(baseline),
            SharedJsonOptions.PrettyCamelCaseUnsafeRelaxed, "owner-produced joint completion") ?? throw Invalid("joint_null");
        var history = WoundHistoryState.Parse(taken.Plan.WoundHistoryAfterImage?.ToJsonString(), WoundHistoryState.HistoryPath);
        var candidates = history.State?.Transitions.Where(row => row.OperationKey == taken.Authority.Request.Coordinates.OperationKey &&
            row.AttemptId == taken.Authority.Request.Coordinates.AttemptId && row.TreatmentResult is not null).ToArray();
        if (!history.IsValid || candidates is not { Length: 1 }) throw Invalid("joint_intended_history");
        var transition = candidates[0];
        var expected = taken.Authority.HistoryResult;
        if (PersistedFingerprint(transition.TreatmentResult!) != PersistedFingerprint(expected)) throw Invalid("joint_intended_result");
        var resource = MortalWoundTreatmentResourceComposer.RecomputePersistedGuaranteedFinalization(transition.TreatmentResult!);
        if (resource is null || resource.Fingerprint != taken.Authority.Finalization.FinalizationFingerprint) throw Invalid("joint_intended_finalization");
        var basis = taken.Authority.OutputBasis;
        var intendedReceipts = MortalWoundOpportunityReceiptState.Parse(
            taken.Plan.OwnerCompanionAfterImages[MortalWoundOpportunityReceiptState.StatePath].ToJsonString(), MortalWoundOpportunityReceiptState.StatePath);
        var intendedReceipt = intendedReceipts.State?.Receipts.SingleOrDefault(value => value.ReceiptId == Text(root, "receiptId"));
        if (!intendedReceipts.IsValid || intendedReceipt is null || intendedReceipt.WoundId != basis.WoundId || intendedReceipt.TransitionId != basis.TransitionId)
            throw Invalid("joint_output_taken_receipt");
        root["schemaVersion"] = 2;
        root["outputBinding"] = basis.ToJson();
        if (basis.InterfacePublication is not null) root["niPublication"] = CreateJointInterfaceSeal(taken);
        root["jointTreatment"] = new JsonObject {
            ["operationKey"] = expected.Request.Coordinates.OperationKey, ["attemptId"] = expected.Request.Coordinates.AttemptId,
            ["requestFingerprint"] = expected.Request.RequestFingerprint, ["persistedResultFingerprint"] = PersistedFingerprint(expected),
            ["resourceFinalizationFingerprint"] = resource.Fingerprint,
            ["repairCheckpointFingerprint"] = taken.Authority.RepairCheckpointFingerprint, ["treatmentHistoryOrdinal"] = transition.Ordinal };
        root["livingWorld"] = taken.Authority.LivingWorld.MarkerDeclaration;
        var footprint = new JsonObject();
        var permittedControls = MechanicalCommandPaths.Append(MortalWoundOpportunityAdapter.DecisionPath).ToHashSet(StringComparer.Ordinal);
        foreach (var change in prepared)
            if (!JointFootprintPaths.Contains(change.RelativePath, StringComparer.Ordinal) && !permittedControls.Contains(change.RelativePath))
                throw Invalid("joint_uncovered_member: " + change.RelativePath);
        foreach (var path in JointFootprintPaths)
        {
            var change = prepared.SingleOrDefault(row => row.RelativePath == path);
            footprint[path] = Digest(change is null ? await fs.ReadFileBytesAsync(lease, path) : change.After);
        }
        if (!prepared.Any(row => row.RelativePath == WoundAcceptedTurnSnapshotContract.PendingResolutionPath && row.After is null))
            throw Invalid("joint_wave_consumption");
        root["publishedFootprint"] = footprint;
        root["consumedPrivatePaths"] = taken.Authority.LivingWorld.Receipt is null
            ? new JsonArray(WoundAcceptedTurnSnapshotContract.PendingResolutionPath)
            : new JsonArray(WoundAcceptedTurnSnapshotContract.PendingResolutionPath, MortalLivingWorldSource.ReportPath);
        root["progression"] = await CreateJointProgressionUnappliedAsync(fs, lease, taken.Authority.Progression);
        root.Remove("fingerprint"); root["fingerprint"] = JointFingerprint(root);
        return SerializePublicationRoot(root);
    }

    /// <summary>
    /// Resolves recovery before validating a joint completion through a bounded source read set.
    /// </summary>
    /// <param name="fs">
    /// Manager providing the actual original, current files and retained lease admission.
    /// </param>
    /// <param name="lease">
    /// The original active canonical lease; this reader does not take its ownership.
    /// </param>
    /// <param name="inspection">
    /// Earlier inspected original tuple, still compared against the current authenticated snapshot.
    /// </param>
    /// <param name="root">
    /// Private parsed marker that must match the marker recovered before the read-only phase.
    /// </param>
    /// <returns>
    /// The original completion proof only after every original check and an owned fresh source exit succeeds.
    /// </returns>
    private static async Task<CompletedProof> ReadJointCompletedProofAsync(FileSystemManager fs,
        FileSystemManager.CanonicalWriteLease lease, PendingTurnSnapshotReadAuthority inspection, JsonObject root)
    {
        using var t326Proof0 = fs.MeasureOperation("JointProof.RecoverStableMarkerAsync");
        fs.ResolveBackupPublicationRecovery(lease);
        var stableMarker = await fs.ReadFileBytesAsync(lease, StatePath) ?? throw Invalid("joint_marker_missing_after_recovery");
        var recovered = StrictJsonAuthority.Deserialize<JsonObject>(CanonicalJsonUtf8.DecodeOneOptionalBom(stableMarker),
            SharedJsonOptions.PrettyCamelCaseUnsafeRelaxed, "current recovered joint completion");
        if (!JsonNode.DeepEquals(root, recovered)) throw Invalid("joint_marker_recovery_changed");
        t326Proof0?.Dispose();
        return await fs.ReadCleanupCompletedProofDataAsync(lease,
            () => ReadJointCompletedProofDataAsync(fs, lease, inspection, root, stableMarker));
    }

    /// <summary>
    /// Executes the complete original joint proof algorithm inside the caller's post-recovery read phase.
    /// </summary>
    /// <param name="fs">
    /// Manager whose original source readers retain their admission and namespace checks.
    /// </param>
    /// <param name="lease">
    /// The same physical lease used for the recovered marker and each live proof guard.
    /// </param>
    /// <param name="inspection">
    /// Original inspected tuple compared with the newly read signed source.
    /// </param>
    /// <param name="root">
    /// Private immutable marker DATA validated by the unchanged proof algorithm.
    /// </param>
    /// <param name="stableMarker">
    /// Exact post-recovery marker bytes compared again at the original final marker fence.
    /// </param>
    /// <returns>
    /// The original DATA proof, which its enclosing source phase must finalize before exposing it.
    /// </returns>
    private static async Task<CompletedProof> ReadJointCompletedProofDataAsync(FileSystemManager fs,
        FileSystemManager.CanonicalWriteLease lease, PendingTurnSnapshotReadAuthority inspection, JsonObject root, byte[] stableMarker)
    {
        using var t326Proof1 = fs.MeasureOperation("JointProof.ValidateSealAndGeneration");
        var outputBasis = MortalJointAcceptedOutputBasis.Read(root["outputBinding"]);
        var fields = outputBasis.InterfacePublication is null ? JointFields : JointFields.Append("niPublication").ToArray();
        if (root.Count != fields.Length || root.Any(row => !fields.Contains(row.Key, StringComparer.Ordinal))) throw Invalid("joint_shape");
        var payload = root.DeepClone().AsObject(); payload.Remove("fingerprint");
        if (Text(root, "fingerprint") != JointFingerprint(payload) || !fs.IsCurrentSessionGeneration(lease, Text(root, "generation")))
            throw Invalid("joint_seal_or_generation");
        t326Proof1?.Dispose();
        using var t326Proof2 = fs.MeasureOperation("JointProof.ReadSourceSnapshot");
        var snapshot = ReadSnapshot(fs, lease);
        t326Proof2?.Dispose();
        using var t326Proof3 = fs.MeasureOperation("JointProof.ValidateSourceBindingAsync");
        if (snapshot.Realm != "mortal_world" || inspection.SessionId != snapshot.SessionId || inspection.RequestId != snapshot.RequestId ||
            inspection.SnapshotToken != snapshot.SnapshotToken || inspection.TurnNumber != snapshot.TurnNumber ||
            Text(root, "sessionId") != snapshot.SessionId || Text(root, "requestId") != snapshot.RequestId ||
            Text(root, "snapshotToken") != snapshot.SnapshotToken || JointInteger(root, "turn") != snapshot.TurnNumber ||
            Text(root, "manifestHash") != Digest(await fs.ReadFileBytesAsync(lease, LiveTurnPreparationService.PendingTurnSnapshotManifestPath)) ||
            Text(root, "authorityHash") != Digest(await fs.ReadFileBytesAsync(lease, PendingTurnSnapshotAuthority.AuthorityPath)) ||
            !ResourceMaterializationContract.IsAuthorityFingerprint(Text(root, "inputFingerprint"))) throw Invalid("joint_original");
        var quartet = ClosedMap(root["originalQuartet"], QuartetPaths);
        foreach (var path in QuartetPaths)
            if (quartet[path]?.GetValue<string>() != Digest(snapshot.ReadRequiredBytes(path))) throw Invalid("joint_original_quartet");
        t326Proof3?.Dispose();
        using var t326Proof4 = fs.MeasureOperation("JointProof.ValidateFootprintAsync");
        var footprint = ClosedMap(root["publishedFootprint"], JointFootprintPaths);
        foreach (var path in JointFootprintPaths)
            if (footprint[path]?.GetValue<string>() != Digest(await fs.ReadFileBytesAsync(lease, path))) throw Invalid("joint_published_footprint: " + path);
        t326Proof4?.Dispose();
        using var t326Proof5 = fs.MeasureOperation("JointProof.ValidateConsumedWaveAsync");
        var livingReport = root["livingWorld"] is JsonObject living ? living["report"] : null;
        var expectedPrivateCount = livingReport is null ? 1 : 2;
        if (root["consumedPrivatePaths"] is not JsonArray privatePaths || privatePaths.Count != expectedPrivateCount ||
            privatePaths[0]?.GetValue<string>() != WoundAcceptedTurnSnapshotContract.PendingResolutionPath ||
            (expectedPrivateCount == 2 && privatePaths[1]?.GetValue<string>() != MortalLivingWorldSource.ReportPath) ||
            await fs.ReadFileBytesAsync(lease, WoundAcceptedTurnSnapshotContract.PendingResolutionPath) is not null ||
            await fs.ReadFileBytesAsync(lease, MortalLivingWorldSource.ReportPath) is not null)
            throw Invalid("joint_wave_present");
        t326Proof5?.Dispose();
        using var t326Proof6 = fs.MeasureOperation("JointProof.ValidateConsumedCommands");
        var allowed = MechanicalCommandPaths.Append(MortalWoundOpportunityAdapter.DecisionPath).ToArray();
        if (root["consumedCommands"] is not JsonArray commands || commands.Count is < 2 or > 4 ||
            commands.Select(node => node?.GetValue<string>()).Distinct(StringComparer.Ordinal).Count() != commands.Count ||
            commands.Any(node => !allowed.Contains(node?.GetValue<string>(), StringComparer.Ordinal)) ||
            !commands.Any(node => node?.GetValue<string>() == MortalWoundOpportunityAdapter.DecisionPath) ||
            !commands.Any(node => node?.GetValue<string>() == AcceptedMechanicsPlan.WoundCommandPath)) throw Invalid("joint_consumed_commands");
        t326Proof6?.Dispose();

        using var t326Proof7 = fs.MeasureOperation("JointProof.ReadOriginalProjection");
        var original = MortalQteWoundOpportunityProjection.ReadSnapshot(fs, lease);
        if (original.SessionId != snapshot.SessionId || original.RequestId != snapshot.RequestId ||
            original.SnapshotToken != snapshot.SnapshotToken || original.TurnNumber != snapshot.TurnNumber || original.Realm != snapshot.Realm)
            throw Invalid("joint_partition_binding");
        t326Proof7?.Dispose();
        using var t326Proof8 = fs.MeasureOperation("JointProof.ValidateTreatmentHistoryAsync");
        var treatment = ClosedMap(root["jointTreatment"], JointTreatmentFields);
        string? liveHistoryText;
        using (fs.HasOperationTimingObserver ? null : fs.MeasureOperation("JointProof.ReadCurrentTreatmentHistoryAsync"))
            liveHistoryText = await fs.ReadFileAsync(lease, WoundHistoryState.HistoryPath);
        WoundHistoryParseResult history;
        CurrentHistoryComparison? currentHistoryComparison = null;
        using (fs.HasOperationTimingObserver ? null : fs.MeasureOperation("JointProof.ParseCurrentTreatmentHistory"))
        {
            if (fs.CanReuseCurrentSourceData && !fs.HasOperationTimingObserver)
                (history, currentHistoryComparison) = CurrentHistoryComparison.Parse(original, liveHistoryText);
            else
                history = WoundHistoryState.Parse(liveHistoryText, WoundHistoryState.HistoryPath);
        }
        WoundHistoryParseResult originalHistory;
        using (fs.HasOperationTimingObserver ? null : fs.MeasureOperation("JointProof.ParseSignedTreatmentHistory"))
            originalHistory = WoundHistoryState.Parse(MortalQteWoundOpportunityProjection.ReadObservedRoot(original, WoundHistoryState.HistoryPath),
                WoundHistoryState.HistoryPath);
        var related = history.State?.Transitions.Where(row => row.OperationKey == Text(treatment, "operationKey") ||
            row.AttemptId == Text(treatment, "attemptId") || row.TreatmentResult?.Request.RequestFingerprint == Text(treatment, "requestFingerprint")).ToArray();
        if (!history.IsValid || !originalHistory.IsValid || related is not { Length: 1 } || related[0].TreatmentResult is not { } result)
            throw Invalid("joint_treatment_history");
        var row = related[0]; var request = result.Request; var coordinates = request.Coordinates;
        if (row.Kind != "treat" || row.OperationKey != coordinates.OperationKey || row.AttemptId != coordinates.AttemptId ||
            row.WoundId != coordinates.WoundId || coordinates.SessionId != snapshot.SessionId || coordinates.RequestId != snapshot.RequestId ||
            coordinates.SnapshotToken != snapshot.SnapshotToken || coordinates.Turn != snapshot.TurnNumber || row.Turn != snapshot.TurnNumber ||
            row.Ordinal != originalHistory.State!.NextOrdinal + 1 || row.Ordinal != JointInteger(treatment, "treatmentHistoryOrdinal") ||
            coordinates.OperationKey != Text(treatment, "operationKey") || coordinates.AttemptId != Text(treatment, "attemptId") ||
            request.RequestFingerprint != Text(treatment, "requestFingerprint") || PersistedFingerprint(result) != Text(treatment, "persistedResultFingerprint") ||
            !originalHistory.State.Transitions.Any(previous => previous.WoundId == row.WoundId) ||
            !ResourceMaterializationContract.IsAuthorityFingerprint(Text(treatment, "repairCheckpointFingerprint"))) throw Invalid("joint_treatment_binding");
        var finalization = MortalWoundTreatmentResourceComposer.RecomputePersistedGuaranteedFinalization(result);
        if (finalization is null || finalization.Fingerprint != Text(treatment, "resourceFinalizationFingerprint")) throw Invalid("joint_finalization");
        t326Proof8?.Dispose();
        using var t326Proof9 = fs.MeasureOperation("JointProof.ValidateResourcesAsync");
        await ValidateJointPublishedResourcesAsync(fs, lease, snapshot, result, finalization);
        t326Proof9?.Dispose();
        using var t326Proof10 = fs.MeasureOperation("JointProof.ValidateReceiptPartition");
        JsonArray offered;
        MortalQteWoundOpportunityProjection.CompletedOriginalComparison? originalComparison = null;
        using (fs.MeasureOperation("JointProof.ProjectOriginalQteData"))
        {
            if (fs.HasOperationTimingObserver)
                offered = MortalQteWoundOpportunityProjection.Project(original);
            else
            {
                using var passive = fs.EnterPassiveOperationTimingContext();
                (offered, originalComparison) = MortalQteWoundOpportunityProjection.CompletedOriginalComparison.Capture(original);
            }
        }
        var issues = new List<ValidationIssue>();
        var suffix = new JointHistorySuffixProof(JointHistorySuffixIssuer, row, currentHistoryComparison);
        if (!MortalWoundOpportunityAdapter.TryReadPublishedJointReceiptPartition(fs, lease, original, suffix, issues, out var receipts) || receipts is null)
            throw Invalid("joint_receipt_partition: " + string.Join(";", issues.Select(issue => issue.Code)));
        var matches = receipts.Receipts.Where(receipt => receipt.SessionId == snapshot.SessionId && receipt.RequestId == snapshot.RequestId &&
            receipt.SnapshotToken == snapshot.SnapshotToken && receipt.Turn == snapshot.TurnNumber && receipt.ReceiptId == Text(root, "receiptId")).ToArray();
        var signed = MortalWoundOccurrenceState.Parse(MortalQteWoundOpportunityProjection.ReadObservedRoot(original, MortalWoundOccurrenceState.StatePath),
            MortalWoundOccurrenceState.StatePath);
        var receipt = matches.Length == 1 ? matches[0] : throw Invalid("joint_receipt_binding");
        var source = signed.State?.Occurrences.SingleOrDefault(occurrence => occurrence.OccurrenceId == receipt.OpportunityId);
        if (!signed.IsValid || source is null || offered.Count != 1 || offered[0]!["opportunityRef"]?.GetValue<string>() != source.OpportunityRef ||
            source.AdapterKind != "qte" || source.Domain != "physical" || source.ProfileKey != "mortal_qte_terminal_health_damage_v1" ||
            source.Owner.Realm != "mortal_world" || source.Owner.OwnerKind != "player" || source.Owner.OwnerId != "player_current" ||
            source.Owner.CarrierPath != WoundCarrierCatalog.PlayerPath || receipt.Decision != "materialize" ||
            Text(root, "receiptFingerprint") != receipt.ReceiptFingerprint || Text(root, "decisionFingerprint") != receipt.DecisionFingerprint ||
            Text(root, "operationKey") != receipt.OperationKey) throw Invalid("joint_qte_source");
        t326Proof10?.Dispose();
        using var t326Proof11 = fs.MeasureOperation("JointProof.ValidateOutputCarriersAsync");
        var basis = MortalJointAcceptedOutputBasis.Read(root["outputBinding"]);
        var carriers = WoundCarrierCatalog.Build(new(
            await ReadOutputCarrier(WoundCarrierCatalog.PlayerPath), await ReadOutputCarrier(WoundCarrierCatalog.NpcPath),
            await ReadOutputCarrier(WoundCarrierCatalog.EnemiesPath), await ReadOutputCarrier(WoundCarrierCatalog.AlliesPath),
            await ReadOutputCarrier(WoundCarrierCatalog.AfterlifeProfilesPath)));
        async Task<JsonObject?> ReadOutputCarrier(string path)
        {
            var bytes = await fs.ReadFileBytesAsync(lease, path);
            return bytes is null ? null : StrictJsonAuthority.Deserialize<JsonObject>(CanonicalJsonUtf8.DecodeOneOptionalBom(bytes),
                SharedJsonOptions.PrettyCamelCaseUnsafeRelaxed, path);
        }
        bool MatchesOriginalOutputReference(WoundMaterializationEnvelope wound)
        {
            // Only the pure projection of this same detached original is retained
            // inside this invocation. All current receipt, carrier and closing
            // checks still run; arbitrary observers retain the original source path.
            if (originalComparison is not null && !fs.HasOperationTimingObserver)
                return originalComparison.Matches(original, receipt, wound, basis.LocalWoundRef);
            using var projection = fs.MeasureOperation("JointProof.ProjectOriginalQteData");
            return MortalQteWoundOpportunityProjection.MatchesMaterializedOutputReference(original, receipt, wound, basis.LocalWoundRef);
        }
        var create = history.State!.Transitions.SingleOrDefault(value => value.TransitionId == receipt.TransitionId && value.Kind == "create");
        if (basis.WoundId != receipt.WoundId || basis.TransitionId != receipt.TransitionId || create is null ||
            create.WoundId != basis.WoundId || create.OperationKey != receipt.OperationKey || carriers.Issues.Count != 0 ||
            !carriers.TryResolveOne(basis.WoundId, out var acquired) ||
            !MatchesOriginalOutputReference(acquired.Wound))
            throw Invalid("joint_output_receipt_source_binding");
        t326Proof11?.Dispose();
        using var t326ProofFirstOutputs = fs.MeasureOperation("JointProof.ValidatePublicOutputsBeforeAsync");
        await RequireExactJointPublicOutputsAsync(fs, lease, root, basis);
        t326ProofFirstOutputs?.Dispose();
        using var t326ProofTail0 = fs.MeasureOperation("JointProof.ValidateInterfaceAsync");
        await RequireJointInterfaceDataAsync(fs, lease, root, basis);
        t326ProofTail0?.Dispose();
        using var t326ProofTail1 = fs.MeasureOperation("JointProof.ValidateInactiveTailAsync");
        await GameEngine.ValidateCurrentMortalJointInactiveTailAsync(fs, lease, snapshot.TurnNumber);
        t326ProofTail1?.Dispose();
        using var t326ProofTail2 = fs.MeasureOperation("JointProof.ValidateProgressionAsync");
        await ReadJointProgressionDataAsync(fs, lease, root);
        t326ProofTail2?.Dispose();
        await MortalJointLivingWorldContribution.ValidateCompletedAsync(fs, lease, root);
        using var t326ProofTail3 = fs.MeasureOperation("JointProof.ValidatePublicOutputsAfterAsync");
        await RequireExactJointPublicOutputsAsync(fs, lease, root, basis);
        t326ProofTail3?.Dispose();
        using var t326ProofTail4 = fs.MeasureOperation("JointProof.ValidateFinalMarkerAsync");
        if (!Same(stableMarker, await fs.ReadFileBytesAsync(lease, StatePath))) throw Invalid("joint_marker_changed_during_proof");
        t326ProofTail4?.Dispose();
        return new(root, receipt, new(basis, acquired.Wound));
    }

    internal static async Task ValidatePublishedJointAsync(FileSystemManager fs, FileSystemManager.CanonicalWriteLease lease,
        MortalJointRepairPublicationTakeReceipt taken)
    {
        var proof = await ReadCompletedProofAsync(fs, lease, ReadInspectionSnapshot(fs, lease));
        var treatment = ClosedMap(proof.Root["jointTreatment"], JointTreatmentFields);
        if (proof.Root["schemaVersion"]?.GetValue<int>() != 2 ||
            Text(proof.Root, "inputFingerprint") != taken.Plan.InputFingerprint ||
            !JsonNode.DeepEquals(proof.Root["outputBinding"], taken.Authority.OutputBasis.ToJson()) ||
            Text(treatment, "operationKey") != taken.Authority.Request.Coordinates.OperationKey ||
            Text(treatment, "attemptId") != taken.Authority.Request.Coordinates.AttemptId ||
            Text(treatment, "requestFingerprint") != taken.Authority.Request.RequestFingerprint ||
            Text(treatment, "persistedResultFingerprint") != PersistedFingerprint(taken.Authority.HistoryResult) ||
            Text(treatment, "resourceFinalizationFingerprint") != taken.Authority.Finalization.FinalizationFingerprint ||
            Text(treatment, "repairCheckpointFingerprint") != taken.Authority.RepairCheckpointFingerprint ||
            taken.Authority.OutputBasis.InterfacePublication is not null &&
                !JsonNode.DeepEquals(proof.Root["niPublication"], CreateJointInterfaceSeal(taken)))
            throw Invalid("joint_readback_taken_binding");
    }

    private static async Task RequireExactJointPublicOutputsAsync(FileSystemManager files, FileSystemManager.CanonicalWriteLease lease,
        JsonObject marker, MortalJointAcceptedOutputBasis basis)
    {
        if (basis.InterfacePublication is { } result && !MortalJointInterfacePublication.BytesEqual(result.AfterBytes,
                await files.ReadFileBytesAsync(lease, MortalJointInterfacePublication.InterfacePath)))
            throw Invalid("joint_continuation_changed_interface");
        var current = await files.ReadFileBytesAsync(lease, "output/narrative_response.json");
        if (!Same(current, basis.NarrativeBytes)) throw Invalid("joint_continuation_changed_scene");
        var draft = await files.ReadFileBytesAsync(lease, MortalWoundOpportunityAdapter.DecisionPath);
        if (draft is not null && Text(marker, "decisionPayloadFingerprint") != ComputeDecisionPayloadFingerprint(draft))
            throw Invalid("joint_continuation_changed_decision");
    }

    private static Task ValidateJointPublishedResourcesAsync(FileSystemManager fs, FileSystemManager.CanonicalWriteLease lease,
        PendingTurnSnapshotReadAuthority original, MortalWoundTreatmentPersistedResult result,
        MortalWoundTreatmentResourceComposer.PersistedGuaranteedFinalizationProof finalization) =>
        ValidatePublishedTreatmentResourcesAsync(fs, lease, () => original.ReadRequiredBytes(ResourceMaterializationContract.HistoryPath),
            original.TurnNumber, result, finalization);

    // Shared read-only verification of the exact registered treatment debit;
    // the caller independently authenticates its original and result. This
    // neither reconstructs a live reservation nor authorizes any publication.
    private static async Task ValidatePublishedTreatmentResourcesAsync(FileSystemManager fs, FileSystemManager.CanonicalWriteLease lease,
        Func<byte[]> readOriginalHistory, int turn, MortalWoundTreatmentPersistedResult result,
        MortalWoundTreatmentResourceComposer.PersistedGuaranteedFinalizationProof finalization, bool requireNewReceiptSuffix = false)
    {
        using var t326Resources0 = fs.MeasureOperation("JointProofResources.ReadDefinitionsAsync");
        var definitions = ResourceDefinitionCatalog.ParseCanonical(await fs.ReadFileAsync(lease, ResourceMaterializationContract.DefinitionsPath), false);
        if (definitions.Catalog is not { } catalog || !definitions.IsValid) throw Invalid("joint_resource_definitions");
        t326Resources0?.Dispose();
        using var t326Resources1 = fs.MeasureOperation("JointProofResources.ReadStateHistoryAsync");
        var state = ResourceStateContract.ParseCanonical(await fs.ReadFileAsync(lease, ResourceMaterializationContract.StatePath), catalog, false);
        var history = ResourceHistoryState.ParseCanonical(await fs.ReadFileAsync(lease, ResourceMaterializationContract.HistoryPath), catalog, false);
        if (state.Ledger is not { } ledger || history.History is not { } transitions || state.Issues.Count != 0 || history.Issues.Count != 0 ||
            transitions.ValidateStateAgreement(ledger).Count != 0) throw Invalid("joint_resource_agreement");
        t326Resources1?.Dispose();
        using var t326Resources2 = fs.MeasureOperation("JointProofResources.ValidateHistoryPrefix");
        var originalHistory = ResourceHistoryState.ParseCanonical(CanonicalJsonUtf8.DecodeOneOptionalBom(
            readOriginalHistory()), catalog, false);
        if (originalHistory.History is not { } prior || originalHistory.Issues.Count != 0) throw Invalid("joint_original_resource_history");
        var priorRows = JsonNode.Parse(prior.ToCanonicalJson())!.AsObject()["entries"]!.AsArray();
        var currentRows = JsonNode.Parse(transitions.ToCanonicalJson())!.AsObject()["entries"]!.AsArray();
        if (currentRows.Count < priorRows.Count || priorRows.Where((value, index) => !JsonNode.DeepEquals(value, currentRows[index])).Any())
            throw Invalid("joint_resource_history_prefix");
        var resourceConsumptions = finalization.Consumptions.Where(value => value.Kind == "resource_quantity").ToArray();
        if (transitions.Transitions.Skip(prior.Transitions.Count).Count(row => row.Phase == ResourceMutationPhase.RegisteredSystemOutcome &&
                row.Operation == ResourceTransitionOperation.Spend) != resourceConsumptions.Length) throw Invalid("joint_registered_spend_inventory");
        t326Resources2?.Dispose();
        using var t326Resources3 = fs.MeasureOperation("JointProofResources.ComposeOwnersAsync");
        var owners = await CanonicalResourceOwnerAuthorityComposer.ComposeAsync(catalog, path => fs.ReadFileAsync(lease, path), ledger, transitions,
            CanonicalResourceOwnerAuthorityPurpose.FinalAfterImage);
        if (owners.Authority is null || owners.Issues.Count != 0) throw Invalid("joint_resource_owner");
        t326Resources3?.Dispose();
        using var t326Resources4 = fs.MeasureOperation("JointProofResources.ValidateConsumptions");
        foreach (var consumption in resourceConsumptions)
        {
            if (!ResourceDefinitionCatalog.TryParseOwnerKind(consumption.OwnerKind, out var kind)) throw Invalid("joint_resource_kind");
            var owner = owners.Authority.Resolve(new ResourceOwnerRequest(consumption.Realm, kind, consumption.AuthorityRef, consumption.OwnerId, null));
            if (!owner.Success || owner.Entry is null) throw Invalid("joint_resource_owner_coordinate");
            var coordinate = new ResourceCoordinate(owner.Entry.Key.Realm, owner.Entry.Key.OwnerKind, owner.Entry.Key.ResourceOwnerId, consumption.AuthorityRef);
            var receiptRows = requireNewReceiptSuffix ? transitions.Transitions.Skip(prior.Transitions.Count) : transitions.Transitions;
            var matches = receiptRows.Where(row => row.Turn == turn &&
                row.Phase == ResourceMutationPhase.RegisteredSystemOutcome && row.Operation == ResourceTransitionOperation.Spend &&
                row.Coordinate == coordinate && row.RequestedAmount == consumption.Quantity && row.AppliedAmount == consumption.Quantity &&
                row.Outcome == ResourceTransitionOutcome.Applied && row.ReceiptId is null && row.OriginKind == "registered_system_outcome" &&
                row.OriginId == row.EventRef && row.SourceEvidence.SourceId == row.EventRef &&
                row.BeforeState is not null && row.AfterState is not null && row.SourceEvidence.SourceKind == "registered_system_outcome" &&
                row.AfterState.Current == row.BeforeState.Current - consumption.Quantity &&
                row.SourceEvidence.AuthorityFingerprint == WoundAcceptedTurnFingerprintWriter.Compute(new string?[] {
                    "book_of_eternity.mortal_wound_treatment.resource_publication_source", "1",
                    result.Request.ResourceAuthority.AcceptedStateFingerprint, result.Request.RequestFingerprint, result.Receipt.ResultFingerprint,
                    finalization.Fingerprint, consumption.IntentFingerprint, row.EventRef,
                    $"{coordinate.Realm}/{ResourceDefinitionCatalog.GetOwnerKindToken(coordinate.OwnerKind)}/{coordinate.ResourceOwnerId}/{coordinate.ResourceKey}",
                    row.BeforeState.Current.ToString(CultureInfo.InvariantCulture), row.AfterState.Current.ToString(CultureInfo.InvariantCulture) })).ToArray();
            if (matches.Length != 1) throw Invalid("joint_resource_consumption_receipt");
            var transition = matches[0];
            if (!catalog.TryResolveExact(consumption.AuthorityRef, out var definition) || definition is null) throw Invalid("joint_resource_definition");
            var sources = ResourceMutationSourceCatalog.Create(new[] { new ResourceMutationSourceExport("registered_system_outcome",
                transition.EventRef, transition.SourceEvidence.AuthorityFingerprint, ResourceMutationSourceState.Active, SameTurn: true) });
            var route = sources.Catalog?.Resolve(new ResourceMutationSourceRequest("registered_system_outcome", transition.EventRef, ResourceOperation.Spend),
                definition, coordinate);
            if (route is not { IsValid: true, Route: not null } || transition.Priority != route.Route.Priority ||
                transition.PolicyFingerprint != route.Route.PolicyBinding.AuthorityFingerprint) throw Invalid("joint_resource_policy");
        }
    }

    private static string PersistedFingerprint(MortalWoundTreatmentPersistedResult result) =>
        WoundAcceptedTurnFingerprintWriter.Compute(new[] { "book_of_eternity.mortal_joint_repair.persisted_result.v2",
            WoundAcceptedTurnFingerprintWriter.CanonicalJson(result.ToCanonicalJson()) });
    private static int JointInteger(JsonObject root, string field) => root[field] is JsonValue value && value.TryGetValue<int>(out var number)
        ? number : throw Invalid("joint_integer_" + field);
    private static string JointFingerprint(JsonObject root) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        JointHashDomain + WoundAcceptedTurnFingerprintWriter.CanonicalJson(root))));
}
