using System.Text.Json;
using System.Text.Json.Nodes;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed partial class JointBundleComponentTests
{
    /// <summary>
    /// Requires actual deterministic stage replay reduction while retaining fresh admission and damaged-history refusal.
    /// </summary>
    /// <returns>
    /// Completion after the genuine issuer integration, semantic source counts and normal owned fixture closing.
    /// </returns>
    [Fact]
    public async Task JointSemanticData_ReusesStageSourcesAndPreservesRefusals()
    {
        await using var fixture = new Fixture(_output, nameof(JointSemanticData_ReusesStageSourcesAndPreservesRefusals), passiveTimingEvents: true);
        await fixture.InitializeAsync();
        _ = await fixture.PrepareJointStagesAsync();
        await fixture.AssertSemanticStageReuseAsync();
    }

    private sealed partial class Fixture
    {
        /// <summary>
        /// Executes the real preparation and final stages eight times in one selected whole-operation cache lifetime.
        /// </summary>
        /// <returns>
        /// Completion after unchanged fresh admission, warm-data refusal controls and the successful-return source fence.
        /// </returns>
        internal async Task AssertSemanticStageReuseAsync()
        {
            var bundle = _jointBundle ?? throw new InvalidOperationException("A genuine joint binding is required.");
            using var source = Files.BeginSourceDataOperationIfNeeded();
            Assert.NotNull(source);
            Dictionary<string, int> counts;
            using (Files.EnterOperationTimingContext())
            {
                var offset = ResetCandidateCapture("SemanticStageSources");
                for (var i = 0; i < 8; i++)
                {
                    Assert.True(WoundAcceptedTurnPlanner.JointRepairPreparedAgrees(bundle.PreparedPlan));
                    var result = WoundAcceptedTurnPlannerCore.Finalize(bundle.PreparedPlan,
                        new WoundEffectBatchPlanningResult(bundle.EffectBatchPlan, Array.Empty<ValidationIssue>()));
                    Assert.True(result.Success, JsonSerializer.Serialize(result.Issues));
                    Assert.Equal(bundle.WoundFinalPlanFingerprint, result.Plan!.WoundFinalPlanFingerprint);
                }
                counts = CompleteCandidateCapture("SemanticStageSources", offset);
                Assert.True(counts.GetValueOrDefault("WoundPlanner.FinalizationHandoff") >= 8);
                Assert.True(counts.GetValueOrDefault("WoundPlanner.JointFinalAdmission") >= 8);
                // These are observational source counts, not a reuse or timing
                // target. Every successful fixed-shape structural capture still
                // performs all three original serializations.
                var resolutionCaptures = counts.GetValueOrDefault("TreatmentSemantic.CaptureResolutionJson");
                Assert.True(resolutionCaptures >= 8);
                Assert.Equal(resolutionCaptures, counts.GetValueOrDefault("TreatmentSemantic.CaptureOwnedJson"));
                Assert.Equal(resolutionCaptures, counts.GetValueOrDefault("TreatmentSemantic.CaptureDefinitionFactsJson"));
                Assert.True(counts.GetValueOrDefault("TreatmentSemantic.CaptureCurrent") >= resolutionCaptures);
                // The retained eight-call trace identifies eight detached effect-plan
                // copies and seven effect-input copies inside each real handoff,
                // not in fixture construction. The full measured phase has 80
                // plan/payload and 88 input copies before same-call DATA reuse.
                // Keep the eight original handoffs and fresh admissions above;
                // require a reduction in repeated copies, not in those checks.
                Assert.InRange(counts.GetValueOrDefault("WoundData.CloneEffectPlan"), 24, 48);
                Assert.InRange(counts.GetValueOrDefault("WoundFingerprint.AcceptedEffectPayload"), 24, 48);
                Assert.InRange(counts.GetValueOrDefault("WoundData.CloneEffectInput"), 24, 56);
                Assert.Equal(1, counts.GetValueOrDefault("JointPreparation.Replay"));
                Assert.Equal(1, counts.GetValueOrDefault("JointFinal.Reduce"));
                // The eight original final admissions must still compare the actual
                // current effect input. Only the deterministic expected-input build
                // may be reused inside this existing source DATA operation.
                Assert.True(counts.GetValueOrDefault("JointEffectInput.Compose") >= 8);
                var actual = bundle.EffectBatchPlan.EffectInput;
                Assert.False(WoundAcceptedTurnPlanner.JointRepairEffectInputAgrees(bundle.PreparedPlan,
                    actual with { SessionId = actual.SessionId + "_foreign" }));
                Assert.True(WoundAcceptedTurnPlanner.JointRepairEffectInputAgrees(bundle.PreparedPlan, actual));
                Assert.Equal(1, counts.GetValueOrDefault("JointEffectInput.Build"));

                // The original fresh path must remain equivalent when reuse is
                // explicitly disabled, and must not remember a wrong actual input.
                var freshOffset = ResetCandidateCapture("SemanticEffectFresh");
                using (Files.GetCurrentSemanticDataOperation()!.ForceFresh())
                {
                    Assert.True(WoundAcceptedTurnPlanner.JointRepairEffectInputAgrees(bundle.PreparedPlan, actual));
                    Assert.False(WoundAcceptedTurnPlanner.JointRepairEffectInputAgrees(bundle.PreparedPlan,
                        actual with { SessionId = actual.SessionId + "_foreign" }));
                }
                var freshCounts = CompleteCandidateCapture("SemanticEffectFresh", freshOffset);
                Assert.Equal(2, freshCounts.GetValueOrDefault("JointEffectInput.Build"));
                Assert.True(WoundAcceptedTurnPlanner.JointRepairEffectInputAgrees(bundle.PreparedPlan, actual));
                AssertJointHandoffDataControls(bundle);
                AssertEffectCompositionStructureControls(bundle);
                AssertPreparedAgreementReadControls(bundle);
                AssertWarmSemanticCopyContracts(bundle);
            }
            await source.CompleteAsync();
        }

        /// <summary>
        /// Checks the real handoff against its original observer-driven path, including refusal precedence
        /// and a changed input whose own seal has been recomputed.
        /// </summary>
        private void AssertJointHandoffDataControls(AcceptedMechanicsWoundStageBundle bundle)
        {
            var prepared = bundle.PreparedPlan;
            var effects = bundle.EffectBatchPlan;
            Assert.False(effects.HasDeferredReactions);
            Assert.True(WoundAcceptedTurnPlanner.CanReuseJointHandoffData(prepared));
            var envelope = new WoundEffectBatchPlanningResult(effects, Array.Empty<ValidationIssue>());

            string Capture(WoundEffectBatchPlanningResult candidate, bool observer)
            {
                IDisposable? scope = observer ?
                    FileSystemManager.EnterOperationTimingContext((_, _, _) => { }) : null;
                using (scope)
                {
                    Assert.Equal(!observer, WoundAcceptedTurnPlanner.CanReuseJointHandoffData(prepared));
                    var refused = WoundAcceptedTurnPlannerCore.ValidateFinalizationHandoff(prepared, candidate,
                        out var accepted, out var applications, out var recovery);
                    return JsonSerializer.Serialize(new
                    {
                        Issues = refused?.Issues.Select(i => new { i.Code, i.Message }).ToArray(),
                        Accepted = accepted?.EffectAcceptedTurnPlanFingerprint,
                        Applications = applications?.Select(a => a.ApplicationRef).ToArray(),
                        Recovery = recovery
                    });
                }
            }

            var valid = Capture(envelope, false);
            Assert.Equal(valid, Capture(envelope, true));
            using (var parsed = JsonDocument.Parse(valid))
            {
                Assert.Equal(JsonValueKind.Null, parsed.RootElement.GetProperty("Issues").ValueKind);
                Assert.Equal(effects.EffectAcceptedTurnPlanFingerprint, parsed.RootElement.GetProperty("Accepted").GetString());
            }

            var upstream = new ValidationIssue(EffectAcceptedTurnPlan.CommandPath, IssueSeverity.Error,
                "Joint handoff control upstream refusal.", "joint_handoff_control_failed");
            var malformed = new[]
            {
                new WoundEffectBatchPlanningResult(effects, null!),
                new WoundEffectBatchPlanningResult(effects, new ValidationIssue[] { null! }),
                new WoundEffectBatchPlanningResult(null, Array.Empty<ValidationIssue>()),
                new WoundEffectBatchPlanningResult(effects, new[] { upstream })
            };
            foreach (var candidate in malformed)
            {
                var refused = Capture(candidate, false);
                Assert.Equal(refused, Capture(candidate, true));
                Assert.Contains("wound_plan_effect_handoff_invalid", refused, StringComparison.Ordinal);
            }
            var foreign = WoundEffectBatchAcceptedPlan.Create(prepared,
                effects.EffectInput with { SessionId = effects.EffectInput.SessionId + "_foreign" },
                effects.EffectPlan, effects.ApplicationResults, effects.TerminationResults);
            var foreignEnvelope = new WoundEffectBatchPlanningResult(foreign, Array.Empty<ValidationIssue>());
            var foreignRefusal = Capture(foreignEnvelope, false);
            Assert.Equal(foreignRefusal, Capture(foreignEnvelope, true));
            Assert.Contains("wound_plan_effect_handoff_invalid", foreignRefusal, StringComparison.Ordinal);
            Assert.Equal(valid, Capture(envelope, false));
        }

        /// <summary>
        /// A raw source definition change with unchanged canonical seal must select
        /// a distinct input. An invalid declared source seal still fails the
        /// original fresh admission even after warming the expected fingerprint.
        /// </summary>
        private void AssertEffectCompositionStructureControls(AcceptedMechanicsWoundStageBundle bundle)
        {
            var prepared = bundle.PreparedPlan;
            var batch = Assert.Single(prepared.EffectOperationBatches);
            var source = batch.SourceExport;
            var definitions = source.Definitions.ToArray();
            Assert.NotEmpty(definitions);
            var first = definitions[0].Definition;
            Assert.True(first.Count > 1);
            var reordered = new JsonObject(first.Reverse().Select(pair =>
                KeyValuePair.Create(pair.Key, pair.Value?.DeepClone())));
            Assert.NotEqual(first.ToJsonString(), reordered.ToJsonString());
            definitions[0] = new WoundEffectSourceDefinition(definitions[0].DefinitionKey, reordered);
            var changedSource = new WoundEffectSourceExport(source.SchemaVersion, source.Kind,
                source.SourceId, source.SourceRef, source.State, source.Materializable, source.Realm,
                source.Owner, source.CausalEventRef, source.EventSemanticFingerprint,
                source.OpportunityId, source.OpportunityAuthorityFingerprint, definitions);
            WoundPreparedAcceptedTurnPlan Variant(string declaredSeal) => new(
                prepared.Binding, prepared.BindingFingerprint, prepared.InputFingerprint,
                prepared.WoundPreparationFingerprint, prepared.AllocatedWoundIds, prepared.AllocatedTransitionIds,
                prepared.PreparedWounds,
                [new WoundEffectOperationBatch(batch.LocalWoundRef, batch.PreparedWoundId, changedSource,
                    batch.RootApplications, batch.TerminalOperations, batch.RootLineageAuthority,
                    declaredSeal, batch.TransitionAuthority)],
                prepared.BaselineAuthority, jointRepairContinuationAuthority: prepared.JointRepairContinuationAuthority);

            var changed = Variant(batch.SourceExportFingerprint);
            Assert.Equal(WoundAcceptedTurnFingerprints.ComputePreparation(prepared),
                WoundAcceptedTurnFingerprints.ComputePreparation(changed));
            var actual = bundle.EffectBatchPlan.EffectInput;
            var direct = WoundAcceptedTurnFingerprints.ComputeEffectInput(changed,
                WoundAcceptedTurnPlanner.ComposeJointRepairEffectInput(changed)) ==
                WoundAcceptedTurnFingerprints.ComputeEffectInput(changed, actual);
            var offset = ResetCandidateCapture("SemanticEffectRawDefinition");
            Assert.Equal(direct, WoundAcceptedTurnPlanner.JointRepairEffectInputAgrees(changed, actual));
            Assert.Equal(direct, WoundAcceptedTurnPlanner.JointRepairEffectInputAgrees(changed, actual));
            Assert.True(WoundAcceptedTurnPlanner.JointRepairEffectInputAgrees(prepared, actual));
            var counts = CompleteCandidateCapture("SemanticEffectRawDefinition", offset);
            Assert.Equal(1, counts.GetValueOrDefault("JointEffectInput.Build"));

            var invalid = Variant(batch.SourceExportFingerprint + "_wrong");
            var originalRefusal = Assert.Throws<InvalidDataException>(() =>
                WoundAcceptedTurnPlanner.ComposeJointRepairEffectInput(invalid));
            var warmRefusal = Assert.Throws<InvalidDataException>(() =>
                WoundAcceptedTurnPlanner.JointRepairEffectInputAgrees(invalid, actual));
            Assert.Equal(originalRefusal.Message, warmRefusal.Message);
            Assert.True(WoundAcceptedTurnPlanner.JointRepairEffectInputAgrees(prepared, actual));
        }

        /// <summary>
        /// Measures real getter work inside eight independent prepared-agreement calls,
        /// retaining actual seal checks, invalid candidate rejection and opaque observer parity.
        /// </summary>
        private void AssertPreparedAgreementReadControls(AcceptedMechanicsWoundStageBundle bundle)
        {
            var prepared = bundle.PreparedPlan;
            Assert.True(WoundAcceptedTurnPlanner.CanReuseJointHandoffData(prepared));
            var offset = ResetCandidateCapture("JointPreparedAgreementEightCalls");
            for (var i = 0; i < 8; i++)
                Assert.True(WoundAcceptedTurnPlanner.JointRepairPreparedAgrees(prepared));
            var counts = CompleteCandidateCapture("JointPreparedAgreementEightCalls", offset);

            var ids = prepared.AllocatedWoundIds.ToArray();
            ids[0] += "_wrong";
            var invalid = new WoundPreparedAcceptedTurnPlan(prepared.Binding, prepared.BindingFingerprint,
                prepared.InputFingerprint, prepared.WoundPreparationFingerprint, ids,
                prepared.AllocatedTransitionIds, prepared.PreparedWounds, prepared.EffectOperationBatches,
                prepared.BaselineAuthority, jointRepairContinuationAuthority: prepared.JointRepairContinuationAuthority);
            Assert.False(WoundAcceptedTurnPlanner.JointRepairPreparedAgrees(invalid));
            using (FileSystemManager.EnterOperationTimingContext((_, _, _) => { }))
            {
                Assert.False(WoundAcceptedTurnPlanner.CanReuseJointHandoffData(prepared));
                Assert.False(WoundAcceptedTurnPlanner.JointRepairPreparedAgrees(invalid));
                Assert.True(WoundAcceptedTurnPlanner.JointRepairPreparedAgrees(prepared));
            }
            Assert.True(WoundAcceptedTurnPlanner.JointRepairPreparedAgrees(prepared));

            Assert.Equal(8, counts.GetValueOrDefault("JointPreparation.PreparedAgrees"));
            Assert.True(counts.GetValueOrDefault("JointContinuation.ValidateSeal") >= 8);
            Assert.Equal(8, counts.GetValueOrDefault("JointPreparedAgreement.ReadWounds"));
            Assert.Equal(8, counts.GetValueOrDefault("JointPreparedAgreement.ReadBatches"));
            Assert.Equal(8, counts.GetValueOrDefault("JointPreparedAgreement.ReadInput"));
            Assert.Equal(8, counts.GetValueOrDefault("JointPreparedAgreement.ReadOutcome"));
        }

        /// <summary>
        /// Rechecks independent returned DATA and damaged private history against warmed expected reduction DATA.
        /// </summary>
        /// <param name="bundle">
        /// The genuinely issued stage bundle whose normal unpublished reservation remains owned by this fixture.
        /// </param>
        private void AssertWarmSemanticCopyContracts(AcceptedMechanicsWoundStageBundle bundle)
        {
            var expected = ReadBundleView(bundle);
            var copy = bundle.DetachedCopy();
            MutateReturnedBundleData(copy);
            Assert.Equal(expected, ReadBundleView(copy));
            Assert.Equal(expected, ReadBundleView(bundle));
            using (bundle.DamageRetainedFinalHistoryForComponent())
            {
                var fullFailure = Assert.Throws<ArgumentException>(() =>
                    new AcceptedMechanicsWoundStageBundle(bundle.Input, bundle.PreparedPlan,
                        bundle.EffectBatchPlan, bundle.FinalPlan));
                var copyFailure = Assert.Throws<ArgumentException>(() => bundle.DetachedCopy());
                Assert.Equal("finalPlan", fullFailure.ParamName);
                Assert.Equal(fullFailure.ParamName, copyFailure.ParamName);
                Assert.Equal(fullFailure.Message, copyFailure.Message);
            }
            Assert.Equal(expected, ReadBundleView(bundle.DetachedCopy()));
            CloseJointReservation();
            AcceptedMechanicsWoundStageBundle? fullAfterAbort = null, copyAfterAbort = null;
            var fullError = Record.Exception(() => fullAfterAbort = new(bundle.Input, bundle.PreparedPlan,
                bundle.EffectBatchPlan, bundle.FinalPlan));
            var copyError = Record.Exception(() => copyAfterAbort = bundle.DetachedCopy());
            Assert.Equal(fullError?.GetType(), copyError?.GetType());
            Assert.Equal(fullError?.Message, copyError?.Message);
            if (fullError is null)
            {
                Assert.Equal(expected, ReadBundleView(fullAfterAbort!));
                Assert.Equal(expected, ReadBundleView(copyAfterAbort!));
            }
        }
    }
}
