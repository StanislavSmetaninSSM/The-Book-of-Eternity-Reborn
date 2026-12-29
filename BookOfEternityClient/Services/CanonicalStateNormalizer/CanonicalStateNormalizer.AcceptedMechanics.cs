using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BookOfEternityClient.Core;
using SpiritualPublicationReceipt = BookOfEternityClient.Services.ValidationService.SpiritualOriginalTurnCapture.SpiritualC4PublicationReceipt;

namespace BookOfEternityClient.Services;

public partial class CanonicalStateNormalizer
{
    private IReadOnlyList<CanonicalLocalFileChange>? _mortalQteCommittedChanges;
    internal abstract record AcceptedMechanicsNormalizationPreflight
    {
        internal sealed record NoPlan : AcceptedMechanicsNormalizationPreflight;

        internal sealed record Validated(
            AcceptedMechanicsPlan Plan,
            AcceptedMechanicsPlanBinding Binding,
            IReadOnlyDictionary<string, CanonicalBeforeImage>
                PublicationAuthorityBeforeImages)
            : AcceptedMechanicsNormalizationPreflight;
    }

    internal sealed class TreatmentResourcePublicationPreflight
    {
        private readonly AcceptedMechanicsNormalizationPreflight.Validated _validated;
        private readonly MortalItemAcceptedTurnNormalizationSnapshot
            _mortalItemSnapshot;

        internal TreatmentResourcePublicationPreflight(
            AcceptedMechanicsNormalizationPreflight.Validated validated,
            MortalItemAcceptedTurnNormalizationSnapshot mortalItemSnapshot)
        {
            _validated = validated ?? throw new ArgumentNullException(nameof(validated));
            _mortalItemSnapshot = mortalItemSnapshot ??
                throw new ArgumentNullException(nameof(mortalItemSnapshot));
        }

        internal AcceptedMechanicsNormalizationPreflight.Validated Validated =>
            _validated;
        internal AcceptedMechanicsPlan Plan => _validated.Plan;
        internal AcceptedMechanicsPlanBinding Binding => _validated.Binding;
        internal MortalItemAcceptedTurnNormalizationSnapshot MortalItemSnapshot =>
            _mortalItemSnapshot;
    }

    internal async Task<AcceptedMechanicsPlan?> NormalizeAcceptedMechanicsAsync(
        IReadOnlyDictionary<string, string>? backups,
        MortalLocationAcceptedTurnPlan? mortalLocationPlan = null)
    {
        if (_writeLease == null)
        {
            var writeLease = await _fs.AcquireCanonicalWriteLeaseAsync();
            CoordinatedStatePublicationUncertainException? publicationFailure = null;
            try
            {
                return await BindTo(writeLease).NormalizeAcceptedMechanicsAsync(
                    backups,
                    mortalLocationPlan);
            }
            catch (CoordinatedStatePublicationUncertainException uncertain)
            {
                publicationFailure = uncertain;
                throw;
            }
            finally
            {
                await CoordinatedStateWriteHelper.ReleaseOwnedLeaseAsync(
                    _fs, writeLease, false, publicationFailure);
            }
        }

        EnsureHeldTreatmentPublicationUsesCoordinator();
        var preflight = await PrevalidateAcceptedMechanicsBeforeNormalizationAsync();
        if (preflight is AcceptedMechanicsNormalizationPreflight.Validated)
        {
            return await PublishAcceptedMechanicsAsync(
                backups,
                mortalLocationPlan,
                preflight,
                normalizedAcceptedCarrierBaselines: false);
        }

        EnsureNoPlanAcceptedMechanicsAuthorityStillAbsent();
        return await WithNoPlanWriteAuthority(_writeLease)
            .PublishAcceptedMechanicsAsync(
                backups,
                mortalLocationPlan,
                preflight,
                normalizedAcceptedCarrierBaselines: false);
    }

    private async Task<AcceptedMechanicsPlan?> PublishAcceptedMechanicsAsync(
        IReadOnlyDictionary<string, string>? backups,
        MortalLocationAcceptedTurnPlan? mortalLocationPlan,
        AcceptedMechanicsNormalizationPreflight preflight,
        bool normalizedAcceptedCarrierBaselines,
        MortalWoundTreatmentPublicationTakeReceipt? treatmentPublicationReceipt = null,
        SpiritualPublicationReceipt? spiritualPublicationReceipt = null,
        MortalJointRepairPublicationTransaction? jointTransaction = null)
    {
        using var innerTiming1 = _fs.MeasureOperation("MechanicsPublish.PublishAsync");
        ArgumentNullException.ThrowIfNull(preflight);
        if (preflight is AcceptedMechanicsNormalizationPreflight.NoPlan)
        {
            EnsureNoPlanWriteAuthorityActive();
            EnsureNoPlanAcceptedMechanicsAuthorityStillAbsent();
            return null;
        }

        var validated = (AcceptedMechanicsNormalizationPreflight.Validated)preflight;
        if (_writeLease == null)
        {
            throw new InvalidOperationException(
                "Accepted mechanics publication requires the owning canonical write lease.");
        }

        var plan = validated.Plan;
        var spiritualHealing = plan.WoundStageBundle?.PreparedPlan.SpiritualHealingContinuationAuthority as AfterlifeWoundHealingPlanner.Continuation;
        spiritualHealing?.RequireCurrent(_fs, _writeLease);
        var spiritualBatchCommitted = false;
        _mortalQteCommittedChanges = null;
        if (plan.JointRepairCommonAuthority is not null && jointTransaction is null)
            throw new InvalidOperationException("Joint repair common publication requires its distinct owning transaction.");
        if (jointTransaction is not null)
        {
            if (treatmentPublicationReceipt is not null || spiritualPublicationReceipt is not null ||
                !ReferenceEquals(jointTransaction.Receipt.Plan, plan))
                throw new InvalidDataException("Joint publication cannot share or impersonate another receipt family.");
            using var innerTiming2 = _fs.MeasureOperation("MechanicsPublish.ValidateTakenJointInputsAsync");
            await ValidateTakenJointPublicationInputsAsync(jointTransaction.Receipt);
            innerTiming2?.Dispose();
        }
        if (spiritualPublicationReceipt is not null)
        {
            RequireCurrentSpiritualPublication(spiritualPublicationReceipt, plan);
            await ValidateSpiritualRetainedPublicationInputsAsync(spiritualPublicationReceipt);
        }
        else if (plan.LiveWoundProofFingerprint is not null)
        {
            throw new InvalidOperationException(
                "Live spiritual wound publication requires the C4 transaction writer.");
        }
        var treatmentPublicationAuthority =
            plan.TreatmentResourcePublicationAuthority;
        if (treatmentPublicationAuthority is { RequiresCoordinatedSettlement: true } &&
            treatmentPublicationReceipt is null)
        {
            throw new InvalidOperationException(
                "A held Mortal wound-treatment resource publication requires the top-level accepted-turn transaction coordinator.");
        }
        if (treatmentPublicationReceipt is not null &&
            (treatmentPublicationAuthority is not { RequiresCoordinatedSettlement: true } ||
             !AcceptedMechanicsPlanAuthority.IsTakenTreatmentPublicationCurrent(
                 _fs,
                 _writeLease,
                 validated.Binding,
                 plan,
                 treatmentPublicationReceipt)))
        {
            throw new InvalidDataException(
                "The held Mortal wound-treatment resource publication transaction no longer owns this exact plan and binding.");
        }
        try
        {
            if (plan.EffectPlan != null && jointTransaction is null)
            {
                await ValidateEffectPlanPublicationBindingAsync(
                    plan.EffectPlan,
                    normalizedAcceptedCarrierBaselines,
                    plan.WoundStageBundle,
                    allowDirectWoundBootstrap:
                        plan.DirectWoundPublicationAuthority is not null,
                    resourcePublicationAuthority:
                        plan.TreatmentResourcePublicationAuthority,
                    spiritualPublicationReceipt: spiritualPublicationReceipt, commonPlan: plan);
            }

            // Other normalizers may intentionally consume plan before-images. The exact
            // authority roots selected by preflight are never mutable normalization
            // outputs, so bind them again immediately before consuming the handoff.
            using var innerTiming3 = _fs.MeasureOperation("MechanicsPublish.ValidateAuthorityBeforeImagesAsync");
            await ValidateAcceptedMechanicsPublicationAuthorityBeforeImagesAsync(
                validated.PublicationAuthorityBeforeImages);
            innerTiming3?.Dispose();
        }
        catch
        {
            if (treatmentPublicationReceipt is null && spiritualPublicationReceipt is null && jointTransaction is null)
                InvalidateAcceptedMechanicsHandoffs();
            throw;
        }
        try
        {
            using var innerTiming4 = _fs.MeasureOperation("MechanicsPublish.ValidateItemFinalBaselineAsync");
            await ValidateMortalItemFinalPublicationBaselineAsync(plan);
            innerTiming4?.Dispose();
        }
        catch
        {
            // A held publication was already taken by the top-level transaction.
            // Keep its exact handoffs intact so byte-exact compensation can rearm
            // this same plan. A non-held plan still owns its invalidation here.
            if (treatmentPublicationReceipt is null && spiritualPublicationReceipt is null && jointTransaction is null)
                InvalidateAcceptedMechanicsHandoffs();
            throw;
        }
        if (treatmentPublicationReceipt is null && spiritualPublicationReceipt is null && jointTransaction is null &&
            (!AcceptedMechanicsPlanAuthority.TryTakeValidated(
                 _fs,
                 _writeLease,
                 validated.Binding,
                 out var taken) ||
             !taken.Success || taken.Plan == null ||
             !ReferenceEquals(plan, taken.Plan)))
        {
            InvalidateAcceptedMechanicsHandoffs();
            throw new InvalidDataException(
                "Accepted mechanics validated handoff changed before publication.");
        }

        using var innerTiming5 = _fs.MeasureOperation("MechanicsPublish.BuildWrites");
        var (writes, exactItemPublicationAfterImages, deletePaths) =
            await ComposeAcceptedMechanicsWriteDataAsync(plan, spiritualPublicationReceipt);
        innerTiming5?.Dispose();
        IReadOnlyDictionary<string, CanonicalBeforeImage> retainedPublicationBeforeImages;

        var mortalQtePublication = !plan.AwaitsPendingResolution &&
            plan.OwnerCompanionAfterImages.ContainsKey(MortalWoundOpportunityReceiptState.StatePath);
        if (jointTransaction is not null && !mortalQtePublication)
            throw new InvalidDataException("Joint publication cannot fall back to individual ordinary writes without its actual QTE receipt.");
        try
        {
        if (spiritualHealing is not null)
        {
            spiritualHealing.RequireCurrent(_fs, _writeLease);
            spiritualHealing.RequireServicePublication(writes, plan, deletePaths);
            spiritualHealing.Scheduler.ClaimSpiritualTreatmentMutation(_writeLease, spiritualHealing.SchedulerMutation);
            var changes = new List<CanonicalLocalFileChange>();
            foreach (var pair in writes.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                if (!plan.BeforeImages.TryGetValue(pair.Key, out var before))
                    throw new InvalidDataException("Spiritual publication lost an exact original member: " + pair.Key);
                var after = pair.Key == ProgressionScheduleService.SchedulePath
                    ? spiritualHealing.SchedulerMutation.ScheduleAfter.Bytes!
                    : MortalQteDecisionPublication.SerializePublicationRoot(pair.Value);
                changes.Add(new(pair.Key, before.Bytes, after));
            }
            foreach (var path in deletePaths)
            {
                if (writes.ContainsKey(path) || !plan.BeforeImages.TryGetValue(path, out var before))
                    throw new InvalidDataException("Spiritual publication has a missing/conflicting delete: " + path);
                changes.Add(new(path, before.Bytes, null));
            }
            retainedPublicationBeforeImages = await CaptureRetainedPublicationAgreementBeforeImagesAsync(plan, writes.Keys, deletePaths);
            await _fs.VerifySourceDataAsync(_writeLease);
            _fs.RequireCommittedLocalPublication(await _fs.PublishLocalFilesAsync(_writeLease, changes));
            spiritualBatchCommitted = true;
            foreach (var change in changes)
                if (!ExactBytes(await _fs.ReadFileBytesAsync(_writeLease, change.RelativePath), change.After))
                    throw new InvalidDataException("Spiritual common publication readback differs: " + change.RelativePath);
        }
        else if (spiritualPublicationReceipt?.Authority.HasCombatHealing == true)
        {
            var scheduler = new ProgressionScheduleService(_fs,
                Microsoft.Extensions.Logging.Abstractions.NullLogger<ProgressionScheduleService>.Instance);
            var mutation = await scheduler.PrepareCombatOutcomeMutationAsync(_writeLease, spiritualPublicationReceipt.Authority);
            scheduler.ClaimSpiritualTreatmentMutation(_writeLease, mutation);
            var changes = new List<CanonicalLocalFileChange>();
            foreach (var pair in writes.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                if (pair.Key is ProgressionScheduleService.SchedulePath or ProgressionScheduleService.ReportPath or EffectAcceptedTurnInputComposer.WorldTimePath)
                    throw new InvalidDataException("Combat cannot compose a separate world-cycle writer.");
                var root = exactItemPublicationAfterImages.TryGetValue(pair.Key, out var exactRoot) ? exactRoot : pair.Value;
                changes.Add(new(pair.Key, await _fs.ReadFileBytesAsync(_writeLease, pair.Key),
                    MortalQteDecisionPublication.SerializePublicationRoot(root)));
            }
            foreach (var path in deletePaths)
            {
                if (writes.ContainsKey(path) || path is ProgressionScheduleService.SchedulePath or ProgressionScheduleService.ReportPath or EffectAcceptedTurnInputComposer.WorldTimePath)
                    throw new InvalidDataException("Combat has a conflicting consumed member.");
                changes.Add(new(path, await _fs.ReadFileBytesAsync(_writeLease, path), null));
            }
            var original = spiritualPublicationReceipt.Authority.ReadCombatSchedulerOriginal(_fs, _writeLease);
            changes.Add(new(ProgressionScheduleService.SchedulePath, mutation.ScheduleBefore.Bytes, mutation.ScheduleAfter.Bytes));
            changes.Add(new(ProgressionScheduleService.ReportPath, mutation.ReportBefore.Bytes, mutation.ReportAfter.Bytes));
            changes.Add(new(EffectAcceptedTurnInputComposer.WorldTimePath, original.WorldTime.Bytes, original.WorldTime.Bytes));
            retainedPublicationBeforeImages = await CaptureRetainedPublicationAgreementBeforeImagesAsync(plan, writes.Keys, deletePaths);
            await _fs.VerifySourceDataAsync(_writeLease);
            _fs.RequireCommittedLocalPublication(await _fs.PublishLocalFilesAsync(_writeLease, changes));
            spiritualBatchCommitted = true;
            foreach (var change in changes)
                if (!ExactBytes(await _fs.ReadFileBytesAsync(_writeLease, change.RelativePath), change.After))
                    throw new InvalidDataException("Combat common publication differs: " + change.RelativePath);
        }
        else if (mortalQtePublication)
        {
            using var innerTiming6 = _fs.MeasureOperation("MechanicsPublish.PrepareBeforeImages");
            var prepared = new List<CanonicalLocalFileChange>();
            foreach (var pair in writes.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
            {
                var root = exactItemPublicationAfterImages.TryGetValue(pair.Key, out var exactRoot) ? exactRoot : pair.Value;
                prepared.Add(new(pair.Key, await _fs.ReadFileBytesAsync(_writeLease, pair.Key),
                    MortalQteDecisionPublication.SerializePublicationRoot(root)));
            }
            foreach (var path in deletePaths)
            {
                if (writes.ContainsKey(path)) throw new InvalidDataException("A Mortal common member cannot be written and consumed together.");
                prepared.Add(new(path, await _fs.ReadFileBytesAsync(_writeLease, path), null));
            }
            innerTiming6?.Dispose();
            using var innerTiming7 = _fs.MeasureOperation("MechanicsPublish.CreateQtePublicationAsync");
            var completion = jointTransaction is null
                ? await MortalQteDecisionPublication.CreateAsync(_fs, _writeLease, plan, validated.Binding, prepared)
                : await MortalQteDecisionPublication.CreateJointAsync(_fs, _writeLease, jointTransaction.Receipt, prepared);
            innerTiming7?.Dispose();
            using var innerTiming8 = _fs.MeasureOperation("MechanicsPublish.ReadCompletionBeforeImageAsync");
            if (completion is not null)
                prepared.Add(new(MortalQteDecisionPublication.StatePath,
                    await _fs.ReadFileBytesAsync(_writeLease, MortalQteDecisionPublication.StatePath), completion));
            innerTiming8?.Dispose();
            using var innerTiming9 = _fs.MeasureOperation("MechanicsPublish.CaptureAgreementBeforeImagesAsync");
            retainedPublicationBeforeImages = await CaptureRetainedPublicationAgreementBeforeImagesAsync(plan,
                completion is null ? writes.Keys : writes.Keys.Append(MortalQteDecisionPublication.StatePath), deletePaths);
            innerTiming9?.Dispose();
            using var innerTiming10 = _fs.MeasureOperation("MechanicsPublish.PublishLocalBatchAsync");
            jointTransaction?.BindIntendedMembers(JointBatchPublicationIssuer, prepared);
            if (jointTransaction != null) await _fs.VerifySourceDataAsync(_writeLease);
            _fs.RequireCommittedLocalPublication(await _fs.PublishLocalFilesAsync(_writeLease, prepared));
            jointTransaction?.ObserveCommittedBatch(JointBatchPublicationIssuer);
            innerTiming10?.Dispose();
            // Joint compensation belongs exclusively to the typed transaction:
            // the old v1 outer compensation API has no claim/receipt proof.
            if (jointTransaction is null) _mortalQteCommittedChanges = prepared;
            using var innerTiming11 = _fs.MeasureOperation("MechanicsPublish.ReadBackBatchAsync");
            foreach (var change in prepared)
            {
                var actual = await _fs.ReadFileBytesAsync(_writeLease, change.RelativePath);
                if (!ExactBytes(actual, change.After)) throw new InvalidDataException("Mortal common batch readback differs at " + change.RelativePath);
            }
            innerTiming11?.Dispose();
        }
        else
        {
            retainedPublicationBeforeImages = await CaptureRetainedPublicationAgreementBeforeImagesAsync(plan, writes.Keys, deletePaths);
            foreach (var pair in writes.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
            {
                var publicationRoot = exactItemPublicationAfterImages.TryGetValue(pair.Key, out var exactItemRoot) ? exactItemRoot : pair.Value;
                await WriteCanonicalFileAtomicAsync(pair.Key, publicationRoot.ToJsonString(JsonOpts));
            }
            foreach (var path in deletePaths) _fs.DeleteFile(_writeLease, path);
        }

        using var innerTiming12 = _fs.MeasureOperation("MechanicsPublish.ValidateAgreementAsync");
        await ValidateAcceptedMechanicsPublicationAgreementAsync(
            writes,
            exactItemPublicationAfterImages,
            deletePaths,
            retainedPublicationBeforeImages);
        innerTiming12?.Dispose();

        if (plan.AwaitsPendingResolution)
        {
            var pending = plan.PendingAfterImages[ResourcePendingResolutionState.PendingPath]
                ?? throw new InvalidDataException(
                    "Pending accepted mechanics plan has no technical pending after-image.");
            await ReadExactPublishedAfterImageAsync(
                ResourcePendingResolutionState.PendingPath,
                pending);
            await ValidatePublishedWoundAfterImagesAsync(plan, spiritualPublicationReceipt);
        }
        else
        {
            using var innerTiming13 = _fs.MeasureOperation("MechanicsPublish.ValidatePublishedWoundsAsync");
            await ValidatePublishedWoundAfterImagesAsync(plan, spiritualPublicationReceipt);
            innerTiming13?.Dispose();
            using var innerTiming14 = _fs.MeasureOperation("MechanicsPublish.ValidatePublishedOwnerTransitionsAsync");
            await ValidatePublishedOwnerTransitionsAsync(plan);
            innerTiming14?.Dispose();
            using var innerTiming15 = _fs.MeasureOperation("MechanicsPublish.ValidatePublishedResourcesAsync");
            await ValidatePublishedResourceAfterImagesAsync(plan);
            innerTiming15?.Dispose();
        }
        if (spiritualPublicationReceipt is not null)
        {
            RequireCurrentSpiritualPublication(spiritualPublicationReceipt, plan);
            await ValidatePublishedSpiritualReceiptAsync(plan, spiritualPublicationReceipt);
        }
        spiritualHealing?.MarkPublished();
        return plan;
        }
        catch (Exception failure) when (failure is not CoordinatedStatePublicationUncertainException)
        {
            spiritualHealing?.Close();
            if (spiritualBatchCommitted)
                throw new CoordinatedStatePublicationUncertainException(failure);
            // The joint coordinator re-proves its current taken receipt and hold
            // before any rollback. Never run the v1 compensation ahead of it.
            if (jointTransaction is not null) throw;
            try { await CompensateMortalQteCommonPublicationAsync(); }
            catch (CoordinatedStatePublicationUncertainException) { throw; }
            catch (Exception compensation) { throw new AggregateException("Mortal common publication failed and compensation refused.", failure, compensation); }
            throw;
        }
    }

    internal async Task CompensateMortalQteCommonPublicationAsync()
    {
        if (_mortalQteCommittedChanges is not { } published) return;
        var lease = _writeLease ?? throw new InvalidOperationException("Common compensation requires its original held lease.");
        var restore = new List<CanonicalLocalFileChange>();
        foreach (var change in published)
        {
            var current = await _fs.ReadFileBytesAsync(lease, change.RelativePath);
            if (!ExactBytes(current, change.After) && !ExactBytes(current, change.Before))
                throw new InvalidDataException("Mortal common compensation refuses unknown bytes at " + change.RelativePath);
            restore.Add(new(change.RelativePath, current, change.Before));
        }
        _fs.RequireCommittedLocalPublication(await _fs.PublishLocalFilesAsync(lease, restore));
        foreach (var change in restore)
            if (!ExactBytes(await _fs.ReadFileBytesAsync(lease, change.RelativePath), change.After))
                throw new InvalidDataException("Mortal common compensation readback differs at " + change.RelativePath);
        _mortalQteCommittedChanges = null;
    }

    private static bool ExactBytes(byte[]? left, byte[]? right) => left is null ? right is null : right is not null && left.AsSpan().SequenceEqual(right);

    // Pure write DATA assembly (owner transition reads, when applicable, remain
    // under the caller's existing lease). The joint preview has no transitions.
    private async Task<(Dictionary<string, JsonObject> Writes,
        IReadOnlyDictionary<string, JsonNode> ExactItems, string[] Deletes)>
        ComposeAcceptedMechanicsWriteDataAsync(AcceptedMechanicsPlan plan,
            SpiritualPublicationReceipt? spiritualPublicationReceipt)
    {
        var spiritualHealing = plan.WoundStageBundle?.PreparedPlan.SpiritualHealingContinuationAuthority
            as AfterlifeWoundHealingPlanner.Continuation;
        var writes = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        if (!plan.AwaitsPendingResolution)
        {
            AddTreatmentResourceWriteIfChanged(
                plan,
                writes,
                ResourceMaterializationContract.DefinitionsPath,
                plan.DefinitionAfterImage);
            AddTreatmentResourceWriteIfChanged(
                plan,
                writes,
                ResourceMaterializationContract.StatePath,
                plan.StateAfterImage);
            AddTreatmentResourceWriteIfChanged(
                plan,
                writes,
                ResourceMaterializationContract.HistoryPath,
                plan.HistoryAfterImage);
            JsonObject resourceOwnerAfterImage;
            if (spiritualHealing?.HasCanonicalDiagnosisRequirements == true)
                resourceOwnerAfterImage = spiritualHealing.DiagnosisResourceOwnerAfterImage(plan);
            else
            {
            var definitions = ResourceDefinitionCatalog.ParseCanonical(
                plan.DefinitionAfterImage.ToJsonString(),
                allowMissingPristine: false);
            var state = definitions.Catalog == null
                ? null
                : ResourceStateContract.ParseCanonical(
                    plan.StateAfterImage.ToJsonString(),
                    definitions.Catalog,
                    allowMissingPristine: false).Ledger;
            var history = definitions.Catalog == null
                ? null
                : ResourceHistoryState.ParseCanonical(
                    plan.HistoryAfterImage.ToJsonString(),
                    definitions.Catalog,
                    allowMissingPristine: false).History;
            if (definitions.Catalog == null || state == null || history == null)
            {
                throw new InvalidDataException(
                    "Accepted mechanics cannot compose canonical resource owner authority from invalid after-images.");
            }
            resourceOwnerAfterImage = JsonNode.Parse(
                    CanonicalResourceOwnerAuthorityComposer.CreateCanonicalAuthorityJson(
                        plan.OwnerAuthority,
                        state,
                        history))!.AsObject();
            }
            AddTreatmentResourceWriteIfChanged(plan, writes, CanonicalResourceOwnerAuthorityComposer.AuthorityPath, resourceOwnerAfterImage);
            writes[EffectAcceptedTurnPlan.IdentityIndexPath] = plan.EffectIdentityAfterImage;
            foreach (var pair in plan.OwnerCompanionAfterImages)
                writes[pair.Key] = pair.Value;
            foreach (var pair in plan.EffectCarrierAfterImages)
                writes[pair.Key] = pair.Value;
            AddWoundPublicationWrites(plan, writes, spiritualPublicationReceipt);
        }
        foreach (var pair in plan.PendingAfterImages)
        {
            if (pair.Value != null)
                writes[pair.Key] = pair.Value;
        }
        if (!plan.AwaitsPendingResolution)
            await AddOwnerTransitionWritesAsync(plan, writes);

        var exactItemPublicationAfterImages =
            CloneExactTreatmentItemPublicationAfterImages(plan, writes);

        var deletePaths = plan.PendingAfterImages
            .Where(static pair => pair.Value == null)
            .Select(static pair => pair.Key)
            .Concat(plan.ConsumedPaths)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(static path => path, StringComparer.Ordinal)
            .ToArray();
        return (writes, exactItemPublicationAfterImages, deletePaths);
    }

    // The same serialization used by the common writer, before take or writes.
    internal async Task<IReadOnlyDictionary<string, byte[]?>> ComposeProjectedJointAuditMembersAsync(
        JointRepairPublicationPreflight preflight)
    {
        var plan = preflight.Validated.Plan;
        if (plan.JointRepairCommonAuthority is null || plan.AwaitsPendingResolution ||
            plan.OwnerTransitions.Count != 0 || plan.TreatmentResourcePublicationAuthority is not null ||
            plan.SpiritualHealingContinuation is not null)
            throw new InvalidDataException("joint_audit_projection_requires_exact_joint_candidate");
        var (writes, exactItems, deletes) = await ComposeAcceptedMechanicsWriteDataAsync(plan, null);
        var projected = writes.ToDictionary(pair => pair.Key, pair =>
            (byte[]?)MortalQteDecisionPublication.SerializePublicationRoot(
                exactItems.TryGetValue(pair.Key, out var exact) ? exact : pair.Value), StringComparer.Ordinal);
        foreach (var path in deletes)
            if (!projected.TryAdd(path, null))
                throw new InvalidDataException("joint_audit_projection_conflicting_delete: " + path);
        var expected = preflight.Preparation.MemberPaths.Where(path => path != MortalQteDecisionPublication.StatePath);
        if (!projected.Keys.Order(StringComparer.Ordinal).SequenceEqual(expected.Order(StringComparer.Ordinal), StringComparer.Ordinal))
            throw new InvalidDataException("joint_audit_projection_member_inventory_mismatch");
        return projected;
    }

    private static IReadOnlyDictionary<string, JsonNode>
        CloneExactTreatmentItemPublicationAfterImages(
            AcceptedMechanicsPlan plan,
            IReadOnlyDictionary<string, JsonObject> writes)
    {
        var itemAuthority = plan.TreatmentResourcePublicationAuthority?
            .ItemPublicationAuthority;
        if (plan.JointRepairCommonAuthority is { } joint)
        {
            var exact = new Dictionary<string, JsonNode>(StringComparer.Ordinal);
            foreach (var pair in joint.ExactFinalItemRoots)
                if (writes.TryGetValue(pair.Key, out var projected))
                    exact.Add(pair.Key, pair.Value is not null
                        ? MortalItemProjectionRootParser.RestorePublicationRoot(pair.Value, projected, pair.Key)
                        : throw new InvalidDataException("Joint item publication lacks its exact complete root: " + pair.Key));
            return exact;
        }
        if (itemAuthority is null)
            return new Dictionary<string, JsonNode>(StringComparer.Ordinal);

        var objectAfterImages = itemAuthority.PublicationAfterImages;
        var exactAfterImages = itemAuthority.CloneExactPublicationAfterImages();
        if (objectAfterImages.Count != exactAfterImages.Count)
        {
            throw new InvalidDataException(
                "Treatment item publication after-image key sets changed.");
        }

        foreach (var pair in objectAfterImages)
        {
            if (!exactAfterImages.ContainsKey(pair.Key) ||
                !writes.TryGetValue(pair.Key, out var plannedAfterImage) ||
                !JsonNode.DeepEquals(pair.Value, plannedAfterImage))
            {
                throw new InvalidDataException(
                    $"Treatment item publication after-image at '{pair.Key}' changed before normalization.");
            }
        }

        return exactAfterImages;
    }

    private static void AddTreatmentResourceWriteIfChanged(
        AcceptedMechanicsPlan plan,
        IDictionary<string, JsonObject> writes,
        string path,
        JsonObject afterImage)
    {
        if (plan.TreatmentResourcePublicationAuthority is not null &&
            TreatmentResourceBeforeImageMatches(
                plan,
                path,
                afterImage))
        {
            return;
        }

        writes[path] = afterImage;
    }

    private static bool TreatmentResourceBeforeImageMatches(
        AcceptedMechanicsPlan plan,
        string path,
        JsonObject afterImage)
    {
        if (!plan.BeforeImages.TryGetValue(path, out var beforeImage) ||
            !beforeImage.Existed ||
            beforeImage.Bytes is not { Length: > 0 } bytes)
        {
            return false;
        }

        try
        {
            var json = DecodeUtf8Json(bytes);
            return JsonNode.DeepEquals(JsonNode.Parse(json), afterImage);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string DecodeUtf8Json(byte[] bytes)
    {
        var json = Encoding.UTF8.GetString(bytes);
        return json.Length > 0 && json[0] == '\uFEFF'
            ? json[1..]
            : json;
    }

    private async Task<IReadOnlyDictionary<string, CanonicalBeforeImage>>
        CaptureRetainedPublicationAgreementBeforeImagesAsync(
            AcceptedMechanicsPlan plan,
            IEnumerable<string> writePaths,
            IEnumerable<string> deletePaths)
    {
        var producedPaths = new HashSet<string>(writePaths, StringComparer.Ordinal);
        producedPaths.UnionWith(deletePaths);
        var retained = new Dictionary<string, CanonicalBeforeImage>(
            StringComparer.Ordinal);
        foreach (var path in WoundAcceptedTurnSnapshotContract.PublicationAgreementPaths
                     .Concat(plan.TouchedPaths)
                     .Distinct(StringComparer.Ordinal)
                     .Where(path => !producedPaths.Contains(path))
                     .OrderBy(static path => path, StringComparer.Ordinal))
        {
            var bytes = await _fs.ReadFileBytesAsync(_writeLease!, path);
            retained.Add(path, new CanonicalBeforeImage(bytes != null, bytes));
        }

        return retained;
    }

    private async Task ValidateAcceptedMechanicsPublicationAgreementAsync(
        IReadOnlyDictionary<string, JsonObject> writes,
        IReadOnlyDictionary<string, JsonNode> exactItemPublicationAfterImages,
        IReadOnlyList<string> deletePaths,
        IReadOnlyDictionary<string, CanonicalBeforeImage> retainedBeforeImages)
    {
        foreach (var pair in writes.OrderBy(
                     static value => value.Key,
                     StringComparer.Ordinal))
        {
            var publicationRoot = exactItemPublicationAfterImages.TryGetValue(
                pair.Key,
                out var exactItemRoot)
                ? exactItemRoot
                : pair.Value;
            _ = await ReadExactPublishedAfterImageAsync(
                pair.Key,
                publicationRoot);
        }

        foreach (var path in deletePaths)
        {
            if (_fs.FileExists(_writeLease!, path))
            {
                throw new InvalidDataException(
                    $"Accepted mechanics publication retained deleted authority at '{path}'.");
            }
        }

        foreach (var pair in retainedBeforeImages.OrderBy(
                     static value => value.Key,
                     StringComparer.Ordinal))
        {
            var current = await _fs.ReadFileBytesAsync(_writeLease!, pair.Key);
            var expected = pair.Value.Bytes;
            var exact = pair.Value.Existed == (current != null) &&
                        (expected == null
                            ? current == null
                            : current != null && expected.AsSpan().SequenceEqual(current));
            if (!exact)
            {
                throw new InvalidDataException(
                    $"Accepted mechanics publication changed retained authority at '{pair.Key}' after normalization.");
            }
        }
    }

    private async Task<AcceptedMechanicsNormalizationPreflight>
        PrevalidateAcceptedMechanicsBeforeNormalizationAsync()
    {
        if (_writeLease == null)
        {
            throw new InvalidOperationException(
                "Accepted mechanics normalization preflight requires the owning canonical write lease.");
        }
        if (!AcceptedMechanicsPlanAuthority.TryPeekValidated(
                _fs,
                _writeLease,
                out var binding,
                out var peeked))
        {
            EnsureNoPlanAcceptedMechanicsAuthorityStillAbsent();
            return new AcceptedMechanicsNormalizationPreflight.NoPlan();
        }
        if (!peeked.Success || peeked.Plan == null)
            throw new InvalidDataException("Validated accepted mechanics plan is incomplete.");

        try
        {
            await ValidateAcceptedMechanicsBeforeImagesAsync(peeked.Plan);
            IReadOnlyDictionary<string, CanonicalBeforeImage>
                publicationAuthorityBeforeImages;
            if (peeked.Plan.DirectWoundPublicationAuthority is { } directAuthority)
            {
                if (!directAuthority.AgreesWith(binding, peeked.Plan))
                {
                    throw new InvalidDataException(
                        "Accepted mechanics direct wound publication authority does not match the exact validated plan binding, wound stages, anchors, and retained roots.");
                }
                publicationAuthorityBeforeImages =
                    CaptureAcceptedMechanicsDirectWoundBeforeImages(
                        peeked.Plan.BeforeImages);
                ValidateAcceptedMechanicsSnapshotBinding(
                    binding,
                    publicationAuthorityBeforeImages);
            }
            else
            {
                publicationAuthorityBeforeImages =
                    CaptureAcceptedMechanicsSnapshotBeforeImages(
                        peeked.Plan.BeforeImages);
                ValidateAcceptedMechanicsSnapshotBinding(
                    binding,
                    publicationAuthorityBeforeImages);
            }
            return new AcceptedMechanicsNormalizationPreflight.Validated(
                peeked.Plan,
                binding,
                publicationAuthorityBeforeImages);
        }
        catch
        {
            InvalidateAcceptedMechanicsHandoffs();
            throw;
        }
    }

    private void EnsureHeldTreatmentPublicationUsesCoordinator()
    {
        var writeLease = _writeLease ?? throw new InvalidOperationException(
            "Held treatment publication guard requires the owning canonical write lease.");
        if (AcceptedMechanicsPlanAuthority.TryPeekValidated(
                _fs,
                writeLease,
                out _,
                out var peeked) &&
            peeked.Plan?.TreatmentResourcePublicationAuthority is
                { RequiresCoordinatedSettlement: true })
        {
            throw new InvalidOperationException(
                "A held Mortal wound-treatment resource publication requires the top-level accepted-turn transaction coordinator.");
        }
        if (AcceptedMechanicsPlanAuthority.TryPeekValidated(_fs, writeLease, out _, out var joint) &&
            joint.Plan?.JointRepairCommonAuthority is not null)
            throw new InvalidOperationException("Joint repair publication requires its distinct participating-lease transaction coordinator.");
        if (AcceptedMechanicsPlanAuthority.TryPeekSpiritualPublication(_fs, _writeLease, out _))
            throw new InvalidOperationException(
                "Spiritual publication requires the top-level accepted-turn transaction coordinator.");
    }

    private void EnsureNoPlanAcceptedMechanicsAuthorityStillAbsent()
    {
        var writeLease = _writeLease ?? throw new InvalidOperationException(
            "No-plan accepted-mechanics authority requires the owning canonical write lease.");
        if (!AcceptedMechanicsPlanAuthority.HasValidated(_fs, writeLease) &&
            !EffectAcceptedTurnPlanAuthority.TryPeekValidated(
                _fs,
                writeLease,
                out _) &&
            !CanonicalFileExists(ResourceMaterializationContract.CommandPath) &&
            !CanonicalFileExists(EffectAcceptedTurnPlan.CommandPath))
        {
            return;
        }

        InvalidateAcceptedMechanicsHandoffs();
        throw new InvalidDataException(
            "Accepted mechanics command authority requires one validated common plan; it was present at or appeared after the no-plan normalization preflight.");
    }

    private void EnsureNoPlanWriteAuthorityActive()
    {
        if (_normalizationWriteAuthority is not CanonicalNormalizationWriteAuthority.NoPlan noPlan)
        {
            throw new InvalidOperationException(
                "No-plan accepted-mechanics publication requires explicit no-plan normalization authority.");
        }
        var writeLease = _writeLease ?? throw new InvalidOperationException(
            "No-plan accepted-mechanics publication requires the owning canonical write lease.");
        if (!ReferenceEquals(noPlan.WriteLease, writeLease))
        {
            throw new InvalidOperationException(
                "No-plan accepted-mechanics publication authority belongs to another canonical write lease.");
        }
        _fs.EnsureCanonicalWriteLeaseActive(writeLease);
    }

    private void InvalidateAcceptedMechanicsHandoffs()
    {
        var writeLease = _writeLease ?? throw new InvalidOperationException(
            "Accepted-mechanics handoff invalidation requires the owning canonical write lease.");
        AcceptedMechanicsPlanAuthority.InvalidateValidated(_fs, writeLease);
        EffectAcceptedTurnPlanAuthority.InvalidateValidated(_fs, writeLease);
    }

    private static IReadOnlyDictionary<string, CanonicalBeforeImage>
        CaptureAcceptedMechanicsSnapshotBeforeImages(
            IReadOnlyDictionary<string, CanonicalBeforeImage> beforeImages)
    {
        var result = new Dictionary<string, CanonicalBeforeImage>(StringComparer.Ordinal);
        foreach (var path in new[]
                 {
                     PendingTurnSnapshotManifestPath,
                     PendingTurnSnapshotAuthority.AuthorityPath
                 })
        {
            if (!beforeImages.TryGetValue(path, out var beforeImage) ||
                !beforeImage.Existed ||
                beforeImage.Bytes == null)
            {
                throw new InvalidDataException(
                    $"Accepted mechanics preflight requires exact pending snapshot authority bytes at '{path}'.");
            }

            result.Add(
                path,
                new CanonicalBeforeImage(existed: true, beforeImage.Bytes));
        }
        return AcceptedMechanicsPlanBinding.CloneReadOnlyBeforeImages(result);
    }

    internal async Task<TreatmentResourcePublicationPreflight?>
        PrevalidateTreatmentResourcePublicationTransactionAsync()
    {
        var preflight = await PrevalidateAcceptedMechanicsBeforeNormalizationAsync();
        if (preflight is not AcceptedMechanicsNormalizationPreflight.Validated validated ||
            validated.Plan.TreatmentResourcePublicationAuthority is not
                { RequiresCoordinatedSettlement: true })
        {
            return null;
        }

        var mortalItemMode = CaptureMortalItemAcceptedTurnNormalizationMode(
            validated);
        var mortalItemSnapshot = mortalItemMode is
            MortalItemAcceptedTurnNormalizationMode.Validated itemMode
                ? itemMode.Snapshot
                : throw new InvalidOperationException(
                    "Held treatment publication requires one validated Mortal item normalization snapshot.");
        return new TreatmentResourcePublicationPreflight(
            validated,
            mortalItemSnapshot);
    }

    private static IReadOnlyDictionary<string, CanonicalBeforeImage>
        CaptureAcceptedMechanicsDirectWoundBeforeImages(
            IReadOnlyDictionary<string, CanonicalBeforeImage> beforeImages)
    {
        var result = new Dictionary<string, CanonicalBeforeImage>(StringComparer.Ordinal);
        foreach (var path in new[]
                 {
                     PendingTurnSnapshotManifestPath,
                     PendingTurnSnapshotAuthority.AuthorityPath,
                     LiveTurnPreparationService.TurnRequestPath,
                     EffectAcceptedTurnInputComposer.WorldTimePath
                 })
        {
            if (!beforeImages.TryGetValue(path, out var beforeImage) ||
                !beforeImage.Existed ||
                beforeImage.Bytes == null)
            {
                throw new InvalidDataException(
                    $"Accepted mechanics direct wound preflight requires exact retained authority bytes at '{path}'.");
            }

            result.Add(
                path,
                new CanonicalBeforeImage(existed: true, beforeImage.Bytes));
        }
        return AcceptedMechanicsPlanBinding.CloneReadOnlyBeforeImages(result);
    }

    private static void ValidateAcceptedMechanicsSnapshotBinding(
        AcceptedMechanicsPlanBinding binding,
        IReadOnlyDictionary<string, CanonicalBeforeImage> snapshotBeforeImages)
    {
        var manifestJson = DecodeAcceptedMechanicsUtf8(
            snapshotBeforeImages[PendingTurnSnapshotManifestPath].Bytes!);
        var authorityJson = DecodeAcceptedMechanicsUtf8(
            snapshotBeforeImages[PendingTurnSnapshotAuthority.AuthorityPath].Bytes!);
        PendingTurnSnapshotAuthorityManifest? manifest;
        try
        {
            manifest = JsonSerializer.Deserialize<PendingTurnSnapshotAuthorityManifest>(
                manifestJson,
                PendingSnapshotHashJsonOpts);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException(
                "Accepted mechanics preflight pending snapshot manifest is malformed.",
                exception);
        }

        if (manifest == null ||
            !string.Equals(manifest.SessionId, binding.SessionId, StringComparison.Ordinal) ||
            !string.Equals(manifest.RequestId, binding.RequestId, StringComparison.Ordinal) ||
            manifest.TurnNumber != binding.Turn ||
            !string.Equals(
                manifest.ManifestPayloadHash,
                binding.SnapshotToken,
                StringComparison.Ordinal) ||
            !string.Equals(
                PendingTurnSnapshotAuthority.ComputeManifestPayloadHash(
                    manifest,
                    PendingSnapshotHashJsonOpts,
                    static value => value.ManifestPayloadHash,
                    static (value, hash) => value.ManifestPayloadHash = hash),
                binding.SnapshotToken,
                StringComparison.Ordinal) ||
            !PendingTurnSnapshotAuthority.TryReadDetachedAuthorityPayload(
                authorityJson,
                out var detached) ||
            detached == null ||
            !string.Equals(
                detached.SnapshotHashMode,
                PendingTurnSnapshotAuthority.ExactSnapshotHashMode,
                StringComparison.Ordinal) ||
            !string.Equals(
                detached.RollbackHashMode,
                PendingTurnSnapshotAuthority.ExactRollbackHashMode,
                StringComparison.Ordinal) ||
            !string.Equals(detached.SessionId, binding.SessionId, StringComparison.Ordinal) ||
            !string.Equals(detached.RequestId, binding.RequestId, StringComparison.Ordinal) ||
            detached.TurnNumber != binding.Turn ||
            !string.Equals(
                detached.ManifestPayloadHash,
                binding.SnapshotToken,
                StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                "Accepted mechanics preflight requires the exact validated common-plan session and snapshot binding.");
        }
    }

    private async Task ValidateAcceptedMechanicsPublicationAuthorityBeforeImagesAsync(
        IReadOnlyDictionary<string, CanonicalBeforeImage> authorityBeforeImages)
    {
        foreach (var pair in authorityBeforeImages.OrderBy(
                     static value => value.Key,
                     StringComparer.Ordinal))
        {
            var current = await _fs.ReadFileBytesAsync(_writeLease!, pair.Key);
            var expected = pair.Value.Bytes;
            if (current == null ||
                expected == null ||
                !expected.AsSpan().SequenceEqual(current))
            {
                throw new InvalidDataException(
                    "Accepted mechanics publication authority changed after preflight.");
            }
        }
    }

    private static string DecodeAcceptedMechanicsUtf8(byte[] bytes)
    {
        var preamble = Encoding.UTF8.GetPreamble();
        var offset = bytes.AsSpan().StartsWith(preamble) ? preamble.Length : 0;
        return Encoding.UTF8.GetString(bytes, offset, bytes.Length - offset);
    }

    private async Task AddOwnerTransitionWritesAsync(
        AcceptedMechanicsPlan plan,
        IDictionary<string, JsonObject> writes)
    {
        foreach (var pathGroup in plan.OwnerTransitions
                     .GroupBy(static value => value.Path, StringComparer.Ordinal)
                     .OrderBy(static group => group.Key, StringComparer.Ordinal))
        {
            if (writes.ContainsKey(pathGroup.Key))
            {
                throw new InvalidDataException(
                    $"Accepted mechanics has conflicting whole-root and typed owner writes for '{pathGroup.Key}'.");
            }

            var currentJson = await _fs.ReadFileAsync(_writeLease!, pathGroup.Key);
            JsonObject root;
            try
            {
                root = currentJson == null
                    ? throw new InvalidDataException(
                        $"Accepted mechanics owner root '{pathGroup.Key}' disappeared before publication.")
                    : JsonNode.Parse(currentJson) as JsonObject ??
                      throw new InvalidDataException(
                          $"Accepted mechanics owner root '{pathGroup.Key}' is not an object.");
            }
            catch (JsonException exception)
            {
                throw new InvalidDataException(
                    $"Accepted mechanics owner root '{pathGroup.Key}' is malformed.",
                    exception);
            }

            foreach (var transition in pathGroup
                         .OrderBy(static value => value.OwnerRef, StringComparer.Ordinal))
            {
                ApplyOwnerTransition(root, transition);
            }
            writes.Add(pathGroup.Key, root);
        }
    }

    /// <summary>
    /// Applies one validated typed owner transition to a caller-owned detached root.
    /// </summary>
    /// <param name="root">
    /// Mutable detached original owner root; the caller remains responsible for its provenance.
    /// </param>
    /// <param name="transition">
    /// Exact accepted transition to apply without filesystem access.
    /// </param>
    internal static void ApplyOwnerTransition(
        JsonObject root,
        AcceptedMechanicsOwnerTransition transition)
    {
        switch (transition.Kind)
        {
            case AcceptedMechanicsOwnerTransitionKind.MortalNpcCreation:
                ApplyMortalNpcCreationTransition(root, transition);
                return;
            case AcceptedMechanicsOwnerTransitionKind.AfterlifeGuardianGacha:
                ApplyAfterlifeGuardianGachaTransition(root, transition);
                return;
            default:
                throw new InvalidDataException(
                    $"Unsupported accepted mechanics owner transition '{transition.Kind}'.");
        }
    }

    private static void ApplyMortalNpcCreationTransition(
        JsonObject root,
        AcceptedMechanicsOwnerTransition transition)
    {
        var actors = GuardianPolicyContracts.EnumerateCanonicalNpcObjects(root).ToArray();
        var matches = actors.Where(actor =>
                TryReadExactOwnerTransitionString(actor["initialId"], out var initialId) &&
                string.Equals(initialId, transition.OwnerRef, StringComparison.Ordinal))
            .ToArray();
        if (matches.Length != 1)
        {
            throw new InvalidDataException(
                $"Accepted NPC owner ref '{transition.OwnerRef}' resolved {matches.Length} times at publication.");
        }

        var target = matches[0];
        if (!target.ContainsKey("NPCId") || target["NPCId"] != null)
        {
            throw new InvalidDataException(
                $"Accepted NPC owner ref '{transition.OwnerRef}' no longer has a null NPCId.");
        }
        if (target["resourceMaterialization"] is not JsonObject materialization ||
            !JsonNode.DeepEquals(
                materialization,
                transition.ExpectedResourceMaterialization))
        {
            throw new InvalidDataException(
                $"Accepted NPC owner ref '{transition.OwnerRef}' changed its resource materialization before publication.");
        }
        if (target.ContainsKey("currentHealthPercentage") ||
            target.ContainsKey("maxHealthPercentage"))
        {
            throw new InvalidDataException(
                $"Accepted NPC owner ref '{transition.OwnerRef}' regained legacy resource authority before publication.");
        }

        var permanentAlias = ResourceMaterializationContract.BuildConfusableKey(
            transition.PermanentOwnerId);
        foreach (var actor in actors)
        {
            if (ReferenceEquals(actor, target) ||
                !TryReadExactOwnerTransitionString(actor["NPCId"], out var existingNpcId))
            {
                continue;
            }
            if (string.Equals(
                    ResourceMaterializationContract.BuildConfusableKey(existingNpcId),
                    permanentAlias,
                    StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"Accepted NPC permanent ID '{transition.PermanentOwnerId}' became ambiguous before publication.");
            }
        }

        target["NPCId"] = transition.PermanentOwnerId;
        target.Remove("initialId");
        target.Remove("resourceMaterialization");
    }

    private static void ApplyAfterlifeGuardianGachaTransition(
        JsonObject root,
        AcceptedMechanicsOwnerTransition transition)
    {
        var guardian = ResolveExactGuardianTransitionOwner(root, transition.OwnerRef);
        var payload = transition.Payload;
        if (!TryReadExactOwnerTransitionString(
                payload["returnCycleId"],
                out var returnCycleId) ||
            payload["expectedHistoryPrefix"] is not JsonArray expectedPrefix ||
            payload["appendedHistoryEntries"] is not JsonArray appended ||
            appended.Count == 0)
        {
            throw new InvalidDataException(
                $"Accepted Guardian gacha transition for '{transition.OwnerRef}' has an invalid payload.");
        }
        if (guardian["gachaSystem"] is not JsonObject gacha ||
            !TryReadExactOwnerTransitionString(
                gacha["currentReturnCycleId"],
                out var currentCycleId) ||
            !string.Equals(currentCycleId, returnCycleId, StringComparison.Ordinal) ||
            gacha["gachaHistory"] is not JsonArray history)
        {
            throw new InvalidDataException(
                $"Guardian '{transition.OwnerRef}' changed its gacha return-cycle authority before publication.");
        }
        if (gacha.ContainsKey("chargesPerReturn") ||
            gacha.ContainsKey("chargesUsedThisReturn"))
        {
            throw new InvalidDataException(
                $"Guardian '{transition.OwnerRef}' regained legacy gacha counter authority before publication.");
        }
        if (!ArrayHasExactPrefix(history, expectedPrefix) ||
            history.Count != expectedPrefix.Count)
        {
            throw new InvalidDataException(
                $"Guardian '{transition.OwnerRef}' gacha history changed before common publication.");
        }

        foreach (var entry in appended)
            history.Add(entry?.DeepClone());
        ConsumeGuardianGachaCommands(root, transition.OwnerRef, appended.Count);
        if (root["activeGuardian"] is JsonObject activeGuardian &&
            TryReadExactOwnerTransitionString(
                activeGuardian["guardianId"],
                out var activeGuardianId) &&
            string.Equals(activeGuardianId, transition.OwnerRef, StringComparison.Ordinal))
        {
            root["activeGuardian"] = guardian.DeepClone();
        }
    }

    private static JsonObject ResolveExactGuardianTransitionOwner(
        JsonObject root,
        string guardianId)
    {
        if (root["guardians"] is not JsonArray guardians)
            throw new InvalidDataException("Accepted Guardian owner root has no canonical guardians array.");
        var exact = guardians.OfType<JsonObject>().Where(guardian =>
            TryReadExactOwnerTransitionString(
                guardian["guardianId"],
                out var candidateId) &&
            string.Equals(candidateId, guardianId, StringComparison.Ordinal)).ToArray();
        var alias = ResourceMaterializationContract.BuildConfusableKey(guardianId);
        var confusable = guardians.OfType<JsonObject>().Count(guardian =>
            TryReadExactOwnerTransitionString(
                guardian["guardianId"],
                out var candidateId) &&
            string.Equals(
                ResourceMaterializationContract.BuildConfusableKey(candidateId),
                alias,
                StringComparison.Ordinal));
        if (exact.Length != 1 || confusable != 1)
        {
            throw new InvalidDataException(
                $"Accepted Guardian owner '{guardianId}' is no longer exact/confusable-unique.");
        }
        return exact[0];
    }

    private static bool ArrayHasExactPrefix(JsonArray actual, JsonArray expected)
    {
        if (actual.Count < expected.Count)
            return false;
        for (var index = 0; index < expected.Count; index++)
        {
            if (!JsonNode.DeepEquals(actual[index], expected[index]))
                return false;
        }
        return true;
    }

    private static void ConsumeGuardianGachaCommands(
        JsonObject root,
        string guardianId,
        int expectedCount)
    {
        if (root["UpdateGuardians"] is not JsonArray updates)
            return;
        var retained = new JsonArray();
        var consumed = 0;
        foreach (var update in updates)
        {
            if (update is JsonObject command &&
                string.Equals(
                    command["command"]?.GetValue<string>(),
                    "processGacha",
                    StringComparison.Ordinal) &&
                string.Equals(
                    command["guardianId"]?.GetValue<string>(),
                    guardianId,
                    StringComparison.Ordinal))
            {
                consumed++;
                continue;
            }
            retained.Add(update?.DeepClone());
        }
        if (consumed != expectedCount)
        {
            throw new InvalidDataException(
                $"Guardian '{guardianId}' processGacha command count changed before publication.");
        }
        if (retained.Count == 0)
            root.Remove("UpdateGuardians");
        else
            root["UpdateGuardians"] = retained;
    }

    private async Task ValidatePublishedOwnerTransitionsAsync(
        AcceptedMechanicsPlan plan)
    {
        foreach (var pathGroup in plan.OwnerTransitions
                     .GroupBy(static value => value.Path, StringComparer.Ordinal))
        {
            var json = await _fs.ReadFileAsync(_writeLease!, pathGroup.Key);
            JsonObject root;
            try
            {
                root = json == null
                    ? throw new InvalidDataException(
                        $"Published owner root '{pathGroup.Key}' is missing.")
                    : JsonNode.Parse(json) as JsonObject ??
                      throw new InvalidDataException(
                          $"Published owner root '{pathGroup.Key}' is not an object.");
            }
            catch (JsonException exception)
            {
                throw new InvalidDataException(
                    $"Published owner root '{pathGroup.Key}' is malformed.",
                    exception);
            }

            foreach (var transition in pathGroup)
            {
                if (transition.Kind == AcceptedMechanicsOwnerTransitionKind.MortalNpcCreation)
                {
                    var matches = GuardianPolicyContracts.EnumerateCanonicalNpcObjects(root)
                        .Where(actor =>
                            TryReadExactOwnerTransitionString(actor["NPCId"], out var npcId) &&
                            string.Equals(
                                npcId,
                                transition.PermanentOwnerId,
                                StringComparison.Ordinal))
                        .ToArray();
                    if (matches.Length != 1 ||
                        matches[0].ContainsKey("initialId") ||
                        matches[0].ContainsKey("resourceMaterialization"))
                    {
                        throw new InvalidDataException(
                            $"Published NPC owner '{transition.PermanentOwnerId}' did not consume its temporary authority exactly once.");
                    }
                    continue;
                }
                if (transition.Kind == AcceptedMechanicsOwnerTransitionKind.AfterlifeGuardianGacha)
                    ValidatePublishedGuardianGachaTransition(root, transition);
            }
        }
    }

    private static void ValidatePublishedGuardianGachaTransition(
        JsonObject root,
        AcceptedMechanicsOwnerTransition transition)
    {
        var guardian = ResolveExactGuardianTransitionOwner(root, transition.OwnerRef);
        var payload = transition.Payload;
        if (!TryReadExactOwnerTransitionString(
                payload["returnCycleId"],
                out var returnCycleId) ||
            payload["expectedHistoryPrefix"] is not JsonArray prefix ||
            payload["appendedHistoryEntries"] is not JsonArray appended ||
            guardian["gachaSystem"] is not JsonObject gacha ||
            !TryReadExactOwnerTransitionString(
                gacha["currentReturnCycleId"],
                out var currentCycleId) ||
            !string.Equals(currentCycleId, returnCycleId, StringComparison.Ordinal) ||
            gacha["gachaHistory"] is not JsonArray history ||
            history.Count != prefix.Count + appended.Count ||
            !ArrayHasExactPrefix(history, prefix) ||
            gacha.ContainsKey("chargesPerReturn") ||
            gacha.ContainsKey("chargesUsedThisReturn"))
        {
            throw new InvalidDataException(
                $"Published Guardian gacha transition for '{transition.OwnerRef}' is incomplete.");
        }
        for (var index = 0; index < appended.Count; index++)
        {
            if (!JsonNode.DeepEquals(history[prefix.Count + index], appended[index]))
            {
                throw new InvalidDataException(
                    $"Published Guardian gacha history for '{transition.OwnerRef}' does not match the accepted resource plan.");
            }
        }
        if (root["activeGuardian"] is JsonObject activeGuardian &&
            TryReadExactOwnerTransitionString(
                activeGuardian["guardianId"],
                out var activeGuardianId) &&
            string.Equals(activeGuardianId, transition.OwnerRef, StringComparison.Ordinal) &&
            !JsonNode.DeepEquals(activeGuardian, guardian))
        {
            throw new InvalidDataException(
                $"Published active Guardian '{transition.OwnerRef}' is not synchronized.");
        }
    }

    private static bool TryReadExactOwnerTransitionString(
        JsonNode? node,
        out string value)
    {
        value = node is JsonValue jsonValue &&
                jsonValue.TryGetValue<string>(out var text)
            ? text
            : string.Empty;
        return ResourceMaterializationContract.IsExactIdentifier(value);
    }

    private async Task ValidateAcceptedMechanicsBeforeImagesAsync(
        AcceptedMechanicsPlan plan)
    {
        foreach (var pair in plan.BeforeImages.OrderBy(
                     static pair => pair.Key,
                     StringComparer.Ordinal))
        {
            var current = await _fs.ReadFileBytesAsync(_writeLease!, pair.Key);
            var exact = pair.Value.Existed == (current != null) &&
                        (pair.Value.Bytes == null
                            ? current == null
                            : current != null && pair.Value.Bytes.AsSpan().SequenceEqual(current));
            if (!exact)
            {
                AcceptedMechanicsPlanAuthority.InvalidateValidated(
                    _fs,
                    _writeLease!);
                throw new InvalidDataException(
                    $"Accepted mechanics authority at '{pair.Key}' changed after validation.");
            }
        }
    }

    private async Task ValidatePublishedResourceAfterImagesAsync(
        AcceptedMechanicsPlan plan)
    {
        var definitionsJson = await ReadPublishedTreatmentResourceAfterImageAsync(
            plan,
            ResourceMaterializationContract.DefinitionsPath,
            plan.DefinitionAfterImage);
        var stateJson = await ReadPublishedTreatmentResourceAfterImageAsync(
            plan,
            ResourceMaterializationContract.StatePath,
            plan.StateAfterImage);
        var historyJson = await ReadPublishedTreatmentResourceAfterImageAsync(
            plan,
            ResourceMaterializationContract.HistoryPath,
            plan.HistoryAfterImage);
        if (_fs.FileExists(
                _writeLease!,
                ResourceMaterializationContract.CommandPath))
        {
            throw new InvalidDataException(
                "Accepted mechanics left the consumed resource command root published.");
        }

        var definitions = ResourceDefinitionCatalog.ParseCanonical(
            definitionsJson,
            allowMissingPristine: false);
        if (definitions.Catalog == null || definitions.Issues.Count != 0)
            throw InvalidPublishedResource(definitions.Issues);
        var state = ResourceStateContract.ParseCanonical(
            stateJson,
            definitions.Catalog,
            allowMissingPristine: false);
        var history = ResourceHistoryState.ParseCanonical(
            historyJson,
            definitions.Catalog,
            allowMissingPristine: false);
        if (state.Ledger != null && history.History != null)
        {
            var ownerAuthorityRoot = JsonNode.Parse(
                CanonicalResourceOwnerAuthorityComposer.CreateCanonicalAuthorityJson(
                    plan.OwnerAuthority,
                    state.Ledger,
                    history.History))!.AsObject();
            _ = await ReadPublishedTreatmentResourceAfterImageAsync(
                plan,
                CanonicalResourceOwnerAuthorityComposer.AuthorityPath,
                ownerAuthorityRoot);
        }
        var issues = state.Issues.Concat(history.Issues).ToList();
        if (state.Ledger != null && history.History != null)
        {
            issues.AddRange(history.History.ValidateStateAgreement(state.Ledger));
            issues.AddRange(plan.OwnerAuthority.ValidateCanonicalAgreement(
                state.Ledger,
                history.History));
        }
        if (issues.Any(static issue => issue.Severity == IssueSeverity.Error))
            throw InvalidPublishedResource(issues);
    }

    private async Task<string> ReadPublishedTreatmentResourceAfterImageAsync(
        AcceptedMechanicsPlan plan,
        string path,
        JsonObject plannedAfterImage)
    {
        if (plan.TreatmentResourcePublicationAuthority is null ||
            !TreatmentResourceBeforeImageMatches(plan, path, plannedAfterImage))
        {
            return await ReadExactPublishedAfterImageAsync(path, plannedAfterImage);
        }

        var beforeImage = plan.BeforeImages[path];
        var current = await _fs.ReadFileBytesAsync(_writeLease!, path);
        if (current is null ||
            beforeImage.Bytes is null ||
            !beforeImage.Bytes.AsSpan().SequenceEqual(current))
        {
            throw new InvalidDataException(
                $"Accepted mechanics retained resource authority at '{path}' changed during publication.");
        }

        return DecodeUtf8Json(current);
    }

    private async Task<string> ReadExactPublishedAfterImageAsync(
        string path,
        JsonNode plannedAfterImage)
    {
        var current = await _fs.ReadFileBytesAsync(_writeLease!, path);
        var expectedJson = plannedAfterImage.ToJsonString(JsonOpts);
        var body = Encoding.UTF8.GetBytes(expectedJson);
        var preamble = Encoding.UTF8.GetPreamble();
        var expected = new byte[preamble.Length + body.Length];
        Buffer.BlockCopy(preamble, 0, expected, 0, preamble.Length);
        Buffer.BlockCopy(body, 0, expected, preamble.Length, body.Length);
        if (current == null || !current.AsSpan().SequenceEqual(expected))
        {
            throw new InvalidDataException(
                $"Accepted mechanics publication at '{path}' differs from its validated after-image.");
        }
        return expectedJson;
    }

    private static InvalidDataException InvalidPublishedResource(
        IReadOnlyList<ValidationIssue> issues)
    {
        var issue = issues.FirstOrDefault();
        return new InvalidDataException(issue == null
            ? "Accepted mechanics produced an invalid resource after-image."
            : $"Accepted mechanics produced invalid resource state: {issue.Code} at {issue.FilePath}.");
    }
}
