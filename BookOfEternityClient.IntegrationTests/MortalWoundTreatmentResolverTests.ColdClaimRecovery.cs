using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using BookOfEternityClient.Services;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed partial class MortalWoundTreatmentResolverTests
{
    [Fact]
    public void ColdClaimRecovery_JointlyResealedRollSourceAndResultRollsBackRegistries()
    {
        var scenario = CreateScenario(
            "procedure_player_natural_one_reserves_oldest_fate_shield",
            "procedure");
        scenario.AcceptedState["acceptedDice"] = new JsonArray(1, 1, 17);
        scenario.AcceptedState["sterileThreadCount"] = 1;
        using var fixture = AcceptedStateFixture.Create(scenario);
        fixture.ReplacePlayerProcedureSkillScopedRollEffectsAndFate(
            "t171_cold_joint_source_result",
            new ProcedureSkillScopedRollEffectSeed("advantage", "all", null));
        var flow = ResolveCurrentTreatment(
            fixture,
            "procedure",
            scenario.OperationKey + "_cold_joint_source_result",
            scenario.RouteId);
        var command = ComposeTreatmentCommand(
            flow,
            "A fully resealed detached source must still fail fresh recovery.");
        var pending = ComposeTreatmentRepairPendingRoot(
            command,
            CreateTreatmentRepairPackets(command.Binding, scenario.Before));
        var request = FindSerializedTreatmentRequest(pending);
        MutateJointRollSourceAndResult(request);
        UpdateSubmittedRequestFingerprint(pending, request);

        var detachedCatalog = Assert.IsType<
            MortalWoundTreatmentPersistedRequestCatalogResult>(
            ParsePersistedRequestCatalog(null, pending, flow.History));
        Assert.True(detachedCatalog.IsValid, DescribeIssues(detachedCatalog.Issues));
        Assert.Single(detachedCatalog.Requests);
        Assert.Single(detachedCatalog.HeldRequests);
        Assert.Empty(detachedCatalog.FinalizedRequests);

        using var coldFixture = CreateColdRootCopy(fixture);
        var coldAcceptedState = Assert.IsType<
            MortalWoundTreatmentAcceptedStateAuthority>(coldFixture.GetAcceptedState());
        ResetProcedureClaimRecoveryOnly(coldFixture);
        File.WriteAllText(
            coldFixture.FileSystem.ResolvePath(
                WoundAcceptedTurnSnapshotContract.PendingResolutionPath),
            pending.ToJsonString());

        var recovery = coldAcceptedState.RestorePersistedTreatmentRequests(
            coldFixture.ReadCurrentHistory());

        Assert.False(recovery.IsValid);
        var mismatch = Assert.Single(recovery.Issues, static issue => string.Equals(
            issue.Code,
            "mortal_wound_treatment_procedure_claim_recovery_fresh_mismatch",
            StringComparison.Ordinal));
        Assert.Equal("procedure_authority", mismatch.Actual);
        Assert.Empty(recovery.Requests);
        Assert.Empty(recovery.HeldRequests);
        Assert.Empty(recovery.FinalizedRequests);

        File.Delete(coldFixture.FileSystem.ResolvePath(
            WoundAcceptedTurnSnapshotContract.PendingResolutionPath));
        var fresh = ResolveCurrentTreatment(
            coldFixture,
            "procedure",
            scenario.OperationKey + "_cold_joint_source_result_fresh",
            scenario.RouteId);
        var freshAuthority = ReadRequiredProperty(fresh.Request, "ModeAuthority");
        Assert.Equal("advantage", Convert.ToString(
            ReadRequiredProperty(freshAuthority, "RollMode")));
        Assert.Equal(
            new[] { 0, 1 },
            ReadIntSequence(ReadRequiredProperty(freshAuthority, "SourceIndices")));
        Assert.Equal("effect_fate_shield_older", ReadPreparedFateEffectId(fresh.Request));
        var freshRequest = Assert.IsType<MortalWoundTreatmentAttemptRequest>(fresh.Request);
        var claim = Assert.Single(freshRequest.ResourceAuthority.Claims);
        Assert.Equal("sterile_thread", claim.AuthorityRef);
        Assert.Equal(1, claim.Quantity);
        Assert.Equal("held", freshRequest.ResourceAuthority.ReservationDisposition);
    }

    [Fact]
    public async Task ColdClaimRecovery_OccupiedPendingSourceWaitsForOriginalValidation()
    {
        if(!OperatingSystem.IsLinux()&&!OperatingSystem.IsWindows())return;
        var scenario=CreateScenario(
            "procedure_player_natural_one_reserves_oldest_fate_shield","procedure");
        scenario.AcceptedState["acceptedDice"]=new JsonArray(1,1,17);
        scenario.AcceptedState["sterileThreadCount"]=1;
        using var fixture=AcceptedStateFixture.Create(scenario);
        fixture.ReplacePlayerProcedureSkillScopedRollEffectsAndFate(
            "cold_occupied_source",new ProcedureSkillScopedRollEffectSeed("advantage","all",null));
        var flow=ResolveCurrentTreatment(fixture,"procedure",
            scenario.OperationKey+"_cold_occupied_source",scenario.RouteId);
        var command=ComposeTreatmentCommand(flow,"A detached mismatched source must be rejected after actual contention.");
        var pending=ComposeTreatmentRepairPendingRoot(command,CreateTreatmentRepairPackets(command.Binding,scenario.Before));
        var request=FindSerializedTreatmentRequest(pending);
        MutateJointRollSourceAndResult(request);
        UpdateSubmittedRequestFingerprint(pending,request);
        using var coldFixture=CreateColdRootCopy(fixture);
        var accepted=Assert.IsType<MortalWoundTreatmentAcceptedStateAuthority>(coldFixture.GetAcceptedState());
        ResetProcedureClaimRecoveryOnly(coldFixture);
        var full=coldFixture.FileSystem.ResolvePath(WoundAcceptedTurnSnapshotContract.PendingResolutionPath);
        File.WriteAllText(full,pending.ToJsonString());
        var original=File.ReadAllBytes(full);
        var history=coldFixture.ReadCurrentHistory();
        using var holder=new FileStream(full,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
        var sharing=Assert.ThrowsAny<IOException>(()=>{
            using var other=new FileStream(full,FileMode.Open,FileAccess.Read,FileShare.Read);
        });
        Assert.True(BookOfEternityClient.Core.FileSystemManager.IsSupportedConstructorSharingFailure(sharing));
        var stopwatch=System.Diagnostics.Stopwatch.StartNew();
        var releaser=Task.Run(async ()=>{
            await Task.Delay(TimeSpan.FromSeconds(3.6));
            try{
                holder.Position=0;var same=new byte[original.Length];holder.ReadExactly(same);
                Assert.Equal(original,same);Assert.Equal(-1,holder.ReadByte());
            }
            finally{holder.Dispose();}
        });
        // Keep the actual original accepted-state invocation on its owning
        // execution flow. An independent holder releases without registry access.
        var recovery=accepted.RestorePersistedTreatmentRequests(history);
        var elapsed=stopwatch.Elapsed;
        await releaser;
        Assert.True(elapsed>=TimeSpan.FromSeconds(3.5),"Original wound recovery returned before the actual held source became available.");
        Assert.False(recovery.IsValid);
        var mismatch=Assert.Single(recovery.Issues,issue=>issue.Code=="mortal_wound_treatment_procedure_claim_recovery_fresh_mismatch");
        Assert.Equal("procedure_authority",mismatch.Actual);
        Assert.Empty(recovery.Requests);Assert.Empty(recovery.HeldRequests);Assert.Empty(recovery.FinalizedRequests);
        Assert.Equal(original,File.ReadAllBytes(full));
    }

    [Fact]
    public void ColdClaimRecovery_FinalizedTombstoneCannotReenterHeldCapacity()
    {
        var scenario = CreateScenario(
            "procedure_player_natural_one_reserves_oldest_fate_shield",
            "procedure");
        using var fixture = AcceptedStateFixture.Create(scenario);
        var flow = ResolveCurrentTreatment(
            fixture,
            "procedure",
            scenario.OperationKey + "_finalized_tombstone",
            scenario.RouteId);
        var request = Assert.IsType<MortalWoundTreatmentAttemptRequest>(flow.Request);
        var capability = Assert.IsType<object>(typeof(AcceptedTurnAuthorityRegistry)
            .GetField(
                "TreatmentResourceRegistryCapability",
                BindingFlags.Static | BindingFlags.NonPublic)!
            .GetValue(null));
        var registry = new MortalWoundTreatmentResourceReservationRegistry();

        var restored = registry.RestoreFinalized(
            capability,
            request,
            request.ResourceAuthority);
        var repeated = registry.RestoreFinalized(
            capability,
            request,
            request.ResourceAuthority);
        var reentered = registry.Reserve(
            capability,
            request.Coordinates,
            request.Mode,
            request.ResourceAuthority);

        Assert.True(restored.IsValid, DescribeIssues(restored.Issues));
        Assert.True(repeated.IsValid, DescribeIssues(repeated.Issues));
        Assert.False(reentered.IsValid);
        Assert.Contains(reentered.Issues, static issue => string.Equals(
            issue.Code,
            "mortal_wound_treatment_resource_reservation_finalized",
            StringComparison.Ordinal));
    }

    [Fact]
    public void ColdClaimRecovery_CommandOnlyCatalogClassifiesHeldRequest()
    {
        var scenario = CreateScenario(
            "procedure_player_natural_one_reserves_oldest_fate_shield",
            "procedure");
        scenario.AcceptedState["sterileThreadCount"] = 1;
        using var fixture = AcceptedStateFixture.Create(scenario);
        var flow = ResolveCurrentTreatment(
            fixture,
            "procedure",
            scenario.OperationKey + "_command_only_held",
            scenario.RouteId);
        PersistTreatmentCommand(
            fixture,
            ComposeTreatmentCommand(flow, "The command owns one durable hold."));

        using var coldFixture = CreateColdRootCopy(fixture);
        var catalog = Assert.IsType<MortalWoundTreatmentPersistedRequestCatalogResult>(
            RestoreCurrentPersistedTreatmentCatalog(coldFixture));

        _ = Assert.Single(AssertValidPersistedCatalog(
            catalog,
            "command-only held origin"));
        Assert.Single(catalog.HeldRequests);
        Assert.Empty(catalog.FinalizedRequests);
        AssertFrozenProjection(catalog.HeldRequests);
        AssertFrozenProjection(catalog.FinalizedRequests);
    }

    [Fact]
    public void ColdClaimRecovery_ExactCommandAndPendingCoalesceAsOneHeldRequest()
    {
        var scenario = CreateScenario(
            "procedure_player_natural_one_reserves_oldest_fate_shield",
            "procedure");
        using var fixture = AcceptedStateFixture.Create(scenario);
        var flow = ResolveCurrentTreatment(
            fixture,
            "procedure",
            scenario.OperationKey + "_command_pending_held",
            scenario.RouteId);
        var command = ComposeTreatmentCommand(
            flow,
            "The repair wave repeats the exact durable request.");
        var pending = ComposeTreatmentRepairPendingRoot(
            command,
            CreateTreatmentRepairPackets(command.Binding, scenario.Before));

        var catalog = Assert.IsType<MortalWoundTreatmentPersistedRequestCatalogResult>(
            ParsePersistedRequestCatalog(command.Root, pending, flow.History));

        _ = Assert.Single(AssertValidPersistedCatalog(
            catalog,
            "exact command/pending held origin"));
        Assert.Single(catalog.HeldRequests);
        Assert.Empty(catalog.FinalizedRequests);
    }

    [Fact]
    public void ColdClaimRecovery_HistoryOnlyCatalogClassifiesFinalizedRequest()
    {
        var scenario = CreateFinalizedOriginRecoveryScenario();
        using var fixture = AcceptedStateFixture.Create(scenario);
        var finalized = ResolveCurrentTreatment(
            fixture,
            "procedure",
            scenario.OperationKey + "_history_only_finalized",
            scenario.RouteId);
        var history = CreatePersistedTreatmentHistory(
            finalized,
            "history_only_finalized");
        var catalog = Assert.IsType<MortalWoundTreatmentPersistedRequestCatalogResult>(
            ParsePersistedRequestCatalog(null, null, history));

        _ = Assert.Single(AssertValidPersistedCatalog(
            catalog,
            "history-only finalized origin"));
        Assert.Empty(catalog.HeldRequests);
        Assert.Single(catalog.FinalizedRequests);
        AssertFrozenProjection(catalog.HeldRequests);
        AssertFrozenProjection(catalog.FinalizedRequests);
    }

    [Fact]
    public void ColdClaimRecovery_HistoryDominatesExactStaleCommandAsFinalized()
    {
        var scenario = CreateFinalizedOriginRecoveryScenario();
        using var fixture = AcceptedStateFixture.Create(scenario);
        var finalized = ResolveCurrentTreatment(
            fixture,
            "procedure",
            scenario.OperationKey + "_history_stale_command_finalized",
            scenario.RouteId);
        var staleCommand = ComposeTreatmentCommand(
            finalized,
            "History must dominate this exact stale command copy.");
        var history = CreatePersistedTreatmentHistory(
            finalized,
            "history_stale_command_finalized");
        var catalog = Assert.IsType<MortalWoundTreatmentPersistedRequestCatalogResult>(
            ParsePersistedRequestCatalog(staleCommand.Root, null, history));

        _ = Assert.Single(AssertValidPersistedCatalog(
            catalog,
            "history plus exact stale command finalized origin"));
        Assert.Empty(catalog.HeldRequests);
        Assert.Single(catalog.FinalizedRequests);
    }

    [Fact]
    public void ColdClaimRecovery_DivergentHistoryAndCommandOriginsConflict()
    {
        const string operationKey = "operation_t068b_divergent_origins";
        var acceptedScenario = CreateScenario(
            "procedure_normal_uses_lowest_free_die",
            "procedure");
        var divergentScenario = CreateScenario(
            "procedure_disadvantage_uses_two_contiguous_dice",
            "procedure");
        using var acceptedFixture = AcceptedStateFixture.Create(acceptedScenario);
        using var divergentFixture = AcceptedStateFixture.Create(divergentScenario);
        var accepted = ResolveCurrentTreatment(
            acceptedFixture,
            "procedure",
            operationKey,
            acceptedScenario.RouteId);
        var history = CreatePersistedTreatmentHistory(
            accepted,
            "divergent_history_origin");
        var divergent = ResolveCurrentTreatment(
            divergentFixture,
            "procedure",
            operationKey,
            divergentScenario.RouteId);
        var command = ComposeTreatmentCommand(
            divergent,
            "A divergent command cannot replace finalized history authority.");

        var catalog = Assert.IsType<MortalWoundTreatmentPersistedRequestCatalogResult>(
            ParsePersistedRequestCatalog(
                command.Root,
                null,
                history));

        AssertInvalidPersistedCatalog(catalog, "divergent history/command origins");
        Assert.Contains(catalog.Issues, static issue => string.Equals(
            issue.Code,
            "mortal_wound_treatment_persisted_coordinate_collision",
            StringComparison.Ordinal));
        Assert.Empty(catalog.HeldRequests);
        Assert.Empty(catalog.FinalizedRequests);
    }

    [Fact]
    public void ColdClaimRecovery_RestoresDiceAndFateBeforeAnyExactRetry()
    {
        var scenario = CreateScenario(
            "procedure_player_natural_one_reserves_oldest_fate_shield",
            "procedure");
        scenario.AcceptedState["acceptedDice"] = new JsonArray(1, 1, 17);
        using var fixture = AcceptedStateFixture.Create(scenario);
        var original = ResolveCurrentTreatment(
            fixture,
            "procedure",
            scenario.OperationKey + "_cold_claim",
            scenario.RouteId);
        var command = ComposeTreatmentCommand(
            original,
            "The durable request must reclaim its dice and Fate evidence first.");
        PersistTreatmentCommand(fixture, command);

        using var coldFixture = CreateColdRootCopy(fixture);
        var restored = Assert.Single(AssertValidPersistedCatalog(
            RestoreCurrentPersistedTreatmentCatalog(coldFixture),
            "cold claim recovery"));

        var competing = ResolveCurrentTreatment(
            coldFixture,
            "procedure",
            scenario.OperationKey + "_competing_before_retry",
            scenario.RouteId);
        Assert.Equal(
            new[] { 1 },
            ReadIntSequence(ReadRequiredProperty(
                ReadRequiredProperty(competing.Request, "ModeAuthority"),
                "SourceIndices")));
        Assert.Equal(
            "effect_fate_shield_newer",
            ReadPreparedFateEffectId(competing.Request));

        var rehydrated = RehydratePersistedTreatment(
            coldFixture,
            "procedure",
            restored);
        Assert.Equal(
            CanonicalValue(original.Resolution),
            CanonicalValue(rehydrated.Resolution));
    }

    [Fact]
    public void ColdClaimRecovery_PreservesExactGapInsteadOfRepackingPersistedClaim()
    {
        var scenario = CreateScenario(
            "procedure_player_natural_one_reserves_oldest_fate_shield",
            "procedure");
        scenario.AcceptedState["acceptedDice"] = new JsonArray(1, 1, 17);
        using var fixture = AcceptedStateFixture.Create(scenario);
        _ = ResolveCurrentTreatment(
            fixture,
            "procedure",
            scenario.OperationKey + "_cancelled_earlier",
            scenario.RouteId);
        var persistedLater = ResolveCurrentTreatment(
            fixture,
            "procedure",
            scenario.OperationKey + "_persisted_later",
            scenario.RouteId);
        Assert.Equal(
            new[] { 1 },
            ReadIntSequence(ReadRequiredProperty(
                ReadRequiredProperty(persistedLater.Request, "ModeAuthority"),
                "SourceIndices")));
        Assert.Equal(
            "effect_fate_shield_newer",
            ReadPreparedFateEffectId(persistedLater.Request));
        var command = ComposeTreatmentCommand(
            persistedLater,
            "Only the later durable request survives the restart.");
        PersistTreatmentCommand(fixture, command);

        using var coldFixture = CreateColdRootCopy(fixture);
        var restored = Assert.Single(AssertValidPersistedCatalog(
            RestoreCurrentPersistedTreatmentCatalog(coldFixture),
            "gapped cold claim recovery"));
        Assert.Equal(
            CanonicalValue(persistedLater.Request),
            CanonicalValue(restored));

        var replacement = ResolveCurrentTreatment(
            coldFixture,
            "procedure",
            scenario.OperationKey + "_fills_released_gap",
            scenario.RouteId);
        Assert.Equal(
            new[] { 0 },
            ReadIntSequence(ReadRequiredProperty(
                ReadRequiredProperty(replacement.Request, "ModeAuthority"),
                "SourceIndices")));
        Assert.Equal(
            "effect_fate_shield_older",
            ReadPreparedFateEffectId(replacement.Request));

        var rehydrated = RehydratePersistedTreatment(
            coldFixture,
            "procedure",
            restored);
        Assert.Equal(
            CanonicalValue(persistedLater.Resolution),
            CanonicalValue(rehydrated.Resolution));
    }

    [Fact]
    public void ColdClaimRecovery_ExactSecondRestoreDoesNotEraseNewLiveClaims()
    {
        var scenario = CreateScenario(
            "procedure_player_natural_one_reserves_oldest_fate_shield",
            "procedure");
        scenario.AcceptedState["acceptedDice"] = new JsonArray(1, 1, 1, 17);
        scenario.AcceptedState["sterileThreadCount"] = 3;
        using var fixture = AcceptedStateFixture.Create(scenario);
        var persisted = ResolveCurrentTreatment(
            fixture,
            "procedure",
            scenario.OperationKey + "_persisted_once",
            scenario.RouteId);
        PersistTreatmentCommand(
            fixture,
            ComposeTreatmentCommand(
                persisted,
                "The durable procedure survives one cold recovery phase."));

        using var coldFixture = CreateColdRootCopy(fixture);
        _ = Assert.Single(AssertValidPersistedCatalog(
            RestoreCurrentPersistedTreatmentCatalog(coldFixture),
            "initial one-shot claim recovery"));

        var liveAfterRecovery = ResolveCurrentTreatment(
            coldFixture,
            "procedure",
            scenario.OperationKey + "_live_after_recovery",
            scenario.RouteId);
        Assert.Equal(
            new[] { 1 },
            ReadIntSequence(ReadRequiredProperty(
                ReadRequiredProperty(liveAfterRecovery.Request, "ModeAuthority"),
                "SourceIndices")));
        Assert.Equal(
            "effect_fate_shield_newer",
            ReadPreparedFateEffectId(liveAfterRecovery.Request));

        _ = Assert.Single(AssertValidPersistedCatalog(
            RestoreCurrentPersistedTreatmentCatalog(coldFixture),
            "idempotent second claim recovery"));

        var nextLive = ResolveCurrentTreatment(
            coldFixture,
            "procedure",
            scenario.OperationKey + "_next_live_after_second_restore",
            scenario.RouteId);
        Assert.Equal(
            new[] { 2 },
            ReadIntSequence(ReadRequiredProperty(
                ReadRequiredProperty(nextLive.Request, "ModeAuthority"),
                "SourceIndices")));
        Assert.Null(ReadPropertyAllowingNull(
            ReadRequiredProperty(nextLive.Request, "ModeAuthority"),
            "PreparedCriticalReaction"));
    }

    [Fact]
    public void ColdClaimRecovery_WoundDependentInvalidationPreservesDurableHold()
    {
        var scenario = CreateScenario(
            "procedure_player_natural_one_reserves_oldest_fate_shield",
            "procedure");
        scenario.AcceptedState["acceptedDice"] = new JsonArray(1, 1, 17);
        scenario.AcceptedState["sterileThreadCount"] = 2;
        using var fixture = AcceptedStateFixture.Create(scenario);
        var persisted = ResolveCurrentTreatment(
            fixture,
            "procedure",
            scenario.OperationKey + "_invalidated_persisted",
            scenario.RouteId);
        PersistTreatmentCommand(
            fixture,
            ComposeTreatmentCommand(
                persisted,
                "The durable resource hold survives wound-cache invalidation."));

        using var coldFixture = CreateColdRootCopy(fixture);
        _ = Assert.Single(AssertValidPersistedCatalog(
            RestoreCurrentPersistedTreatmentCatalog(coldFixture),
            "initial invalidation recovery"));

        TriggerWoundDependentInvalidation(coldFixture);
        _ = Assert.Single(AssertValidPersistedCatalog(
            RestoreCurrentPersistedTreatmentCatalog(coldFixture),
            "exact recovery after wound-dependent invalidation"));

        var remaining = ResolveCurrentTreatment(
            coldFixture,
            "procedure",
            scenario.OperationKey + "_invalidated_remaining",
            scenario.RouteId);
        Assert.Equal(
            new[] { 1 },
            ReadIntSequence(ReadRequiredProperty(
                ReadRequiredProperty(remaining.Request, "ModeAuthority"),
                "SourceIndices")));
        var acceptedState = Assert.IsType<MortalWoundTreatmentAcceptedStateAuthority>(
            coldFixture.GetAcceptedState());
        var overbooked = MortalWoundTreatmentPlanner.PrepareProcedureRequest(
            acceptedState,
            coldFixture.ReadCurrentHistory(),
            coldFixture.ReadCurrentWound(),
            scenario.OperationKey + "_invalidated_overbooked",
            scenario.RouteId,
            coldFixture.AcceptedEventRef(acceptedState));
        Assert.False(overbooked.IsValid);
        Assert.Contains(overbooked.Issues, static issue => string.Equals(
            issue.Code,
            "mortal_wound_treatment_resource_reservation_overbooked",
            StringComparison.Ordinal));
    }

    [Fact]
    public void ColdClaimRecovery_StaleHeldGuaranteedRequestIsFreshRejected()
    {
        var scenario = CreateGuaranteedResourceRegistryScenario(
            quantity: 1,
            includeAlternateRoute: false);
        using var fixture = AcceptedStateFixture.Create(scenario);
        var persisted = ResolveCurrentTreatment(
            fixture,
            "guaranteed",
            scenario.OperationKey + "_stale_held_guaranteed",
            scenario.RouteId);
        PersistTreatmentCommand(
            fixture,
            ComposeTreatmentCommand(
                persisted,
                "A detached guaranteed hold cannot authorize stale current state."));
        fixture.SetCanonicalPlayerHealthForRequirementTest(9);

        using var coldFixture = CreateColdRootCopy(fixture);
        var rejected = coldFixture.ExportCurrent();

        AssertInvalidTypedResult(
            rejected,
            "Authority",
            "stale held guaranteed cold recovery");
        Assert.Contains(
            Assert.IsAssignableFrom<IEnumerable<ValidationIssue>>(
                ReadRequiredProperty(rejected, "Issues")),
            static issue => string.Equals(
                issue.Code,
                "mortal_wound_treatment_procedure_claim_recovery_fresh_mismatch",
                StringComparison.Ordinal));
    }

    [Fact]
    public void ColdClaimRecovery_HeldCourseContinuationRebuildsFreshAuthorityAndRejectsAdvancedClock()
    {
        var scenario = ConfigureCourseCrossScopeResourceQuantity(
            CreateScenario(
                "course_first_milestone_is_ready_at_inclusive_due_time",
                "course"),
            commonQuantity: 9,
            milestoneQuantity: 1);
        using var fixture = AcceptedStateFixture.Create(scenario);
        fixture.SetCanonicalPlayerHealthForRequirementTest(10);
        var first = ResolveCurrentTreatment(
            fixture,
            "course",
            scenario.OperationKey + "_cold_freshness_start",
            scenario.RouteId);
        InstallPublishedCourseStart(fixture, first);

        fixture.RestartForReplay();
        fixture.PrepareNextTurn(43, 480, "cold_course_freshness_ordinal_2");
        var persisted = ResolveCurrentTreatment(
            fixture,
            "course",
            scenario.OperationKey + "_cold_freshness_held",
            scenario.RouteId);
        var persistedRequest = Assert.IsType<MortalWoundTreatmentAttemptRequest>(
            persisted.Request);
        var persistedCourse = Assert.IsType<MortalWoundCourseModeAuthority>(
            persistedRequest.ModeAuthority);
        Assert.Equal(fixture.ReadCurrentWound().Care.ActiveCourseId, persistedCourse.CourseId);
        Assert.Equal(2, persistedCourse.MilestoneOrdinal);
        Assert.Equal(480, persistedCourse.GameTimeAuthority.CurrentTimeInMinutes);
        Assert.Equal("held", persistedRequest.ResourceAuthority.ReservationDisposition);
        Assert.Contains(persistedRequest.ResourceAuthority.Claims, static claim =>
            string.Equals(claim.AuthorityRef, "health", StringComparison.Ordinal) &&
            claim.Quantity == 9);
        PersistTreatmentCommand(
            fixture,
            ComposeTreatmentCommand(
                persisted,
                "The durable second course milestone must remain bound to its course clock."));

        using (var freshColdFixture = CreateColdRootCopy(fixture))
        {
            var catalog = AssertValidPersistedCatalog(
                RestoreCurrentPersistedTreatmentCatalog(freshColdFixture),
                "fresh held course continuation recovery");
            var restored = Assert.IsType<MortalWoundTreatmentAttemptRequest>(
                Assert.Single(catalog, candidate => string.Equals(
                    Assert.IsType<MortalWoundTreatmentAttemptRequest>(candidate)
                        .RequestFingerprint,
                    persistedRequest.RequestFingerprint,
                    StringComparison.Ordinal)));
            var restoredCourse = Assert.IsType<MortalWoundCourseModeAuthority>(
                restored.ModeAuthority);
            Assert.Equal(CanonicalValue(persistedRequest), CanonicalValue(restored));
            Assert.Equal(persistedCourse.CourseId, restoredCourse.CourseId);
            Assert.Equal(2, restoredCourse.MilestoneOrdinal);
            Assert.Equal(480, restoredCourse.GameTimeAuthority.CurrentTimeInMinutes);
        }

        fixture.PrepareNextTurn(44, 960, "cold_course_advanced_clock");
        using var staleColdFixture = CreateColdRootCopy(fixture);
        var rejected = staleColdFixture.ExportCurrent();

        AssertInvalidTypedResult(
            rejected,
            "Authority",
            "held course continuation after the canonical course clock advanced");
        var freshness = Assert.Single(
            Assert.IsAssignableFrom<IEnumerable<ValidationIssue>>(
                ReadRequiredProperty(rejected, "Issues")),
            static issue => string.Equals(
                issue.Code,
                "mortal_wound_treatment_procedure_claim_recovery_fresh_mismatch",
                StringComparison.Ordinal));
        Assert.Equal("accepted_state_fingerprint", freshness.Actual);

        File.Delete(staleColdFixture.FileSystem.ResolvePath(
            AcceptedMechanicsPlan.WoundCommandPath));
        var fresh = ResolveCurrentTreatment(
            staleColdFixture,
            "course",
            scenario.OperationKey + "_cold_freshness_reacquired",
            scenario.RouteId);
        var freshRequest = Assert.IsType<MortalWoundTreatmentAttemptRequest>(fresh.Request);
        Assert.Equal("held", freshRequest.ResourceAuthority.ReservationDisposition);
        Assert.Contains(freshRequest.ResourceAuthority.Claims, static claim =>
            string.Equals(claim.AuthorityRef, "health", StringComparison.Ordinal) &&
            claim.Quantity == 9);
    }

    [Fact]
    public void ColdClaimRecovery_ChangedSecondRestoreConflictsAndPreservesAllRegistries()
    {
        var scenario = CreateScenario(
            "procedure_player_natural_one_reserves_oldest_fate_shield",
            "procedure");
        scenario.AcceptedState["acceptedDice"] = new JsonArray(1, 1, 1, 1, 17);
        scenario.AcceptedState["sterileThreadCount"] = 3;
        using var fixture = AcceptedStateFixture.Create(scenario);
        const string scene = "Only the first durable request belongs to recovery.";
        var persisted = ResolveCurrentTreatment(
            fixture,
            "procedure",
            scenario.OperationKey + "_atomic_persisted",
            scenario.RouteId);
        var unpersisted = ResolveCurrentTreatment(
            fixture,
            "procedure",
            scenario.OperationKey + "_atomic_unpersisted",
            scenario.RouteId);
        var persistedCommand = ComposeTreatmentCommand(persisted, scene);
        var unpersistedCommand = ComposeTreatmentCommand(unpersisted, scene);
        PersistTreatmentCommand(fixture, persistedCommand);

        using var coldFixture = CreateColdRootCopy(fixture);
        var initiallyRestored = Assert.IsType<MortalWoundTreatmentAttemptRequest>(
            Assert.Single(AssertValidPersistedCatalog(
                RestoreCurrentPersistedTreatmentCatalog(coldFixture),
                "initial atomic recovery")));
        Assert.Equal(
            CanonicalValue(persisted.Request),
            CanonicalValue(initiallyRestored));
        Assert.Equal(
            Assert.IsType<MortalWoundTreatmentAttemptRequest>(persisted.Request)
                .ResourceAuthority.ReservationId,
            initiallyRestored.ResourceAuthority.ReservationId);

        var changedRoot = unpersistedCommand.Root.DeepClone().AsObject();
        File.WriteAllText(
            coldFixture.FileSystem.ResolvePath(AcceptedMechanicsPlan.WoundCommandPath),
            changedRoot.ToJsonString());

        var changed = Assert.IsType<MortalWoundTreatmentPersistedRequestCatalogResult>(
            RestoreCurrentPersistedTreatmentCatalog(coldFixture));
        Assert.False(changed.IsValid);
        Assert.Contains(changed.Issues, static issue => string.Equals(
            issue.Code,
            "mortal_wound_treatment_procedure_claim_recovery_conflict",
            StringComparison.Ordinal));

        File.WriteAllText(
            coldFixture.FileSystem.ResolvePath(AcceptedMechanicsPlan.WoundCommandPath),
            persistedCommand.Root.ToJsonString());
        var exactRetry = Assert.IsType<MortalWoundTreatmentAttemptRequest>(
            Assert.Single(AssertValidPersistedCatalog(
                RestoreCurrentPersistedTreatmentCatalog(coldFixture),
                "original attached request after conflicting recovery")));
        Assert.Same(initiallyRestored, exactRetry);
        Assert.Equal(
            CanonicalValue(persisted.Request),
            CanonicalValue(exactRetry));
        Assert.Equal(
            initiallyRestored.ResourceAuthority.ReservationId,
            exactRetry.ResourceAuthority.ReservationId);

        var firstLive = ResolveCurrentTreatment(
            coldFixture,
            "procedure",
            scenario.OperationKey + "_atomic_live_first",
            scenario.RouteId);
        Assert.Equal(
            new[] { 1 },
            ReadIntSequence(ReadRequiredProperty(
                ReadRequiredProperty(firstLive.Request, "ModeAuthority"),
                "SourceIndices")));
        Assert.Equal(
            "effect_fate_shield_newer",
            ReadPreparedFateEffectId(firstLive.Request));
        var secondLive = ResolveCurrentTreatment(
            coldFixture,
            "procedure",
            scenario.OperationKey + "_atomic_live_second",
            scenario.RouteId);
        Assert.Equal(
            new[] { 2 },
            ReadIntSequence(ReadRequiredProperty(
                ReadRequiredProperty(secondLive.Request, "ModeAuthority"),
                "SourceIndices")));
        Assert.Null(ReadPropertyAllowingNull(
            ReadRequiredProperty(secondLive.Request, "ModeAuthority"),
            "PreparedCriticalReaction"));
        var acceptedState = Assert.IsType<MortalWoundTreatmentAcceptedStateAuthority>(
            coldFixture.GetAcceptedState());
        var overbooked = MortalWoundTreatmentPlanner.PrepareProcedureRequest(
            acceptedState,
            coldFixture.ReadCurrentHistory(),
            coldFixture.ReadCurrentWound(),
            scenario.OperationKey + "_atomic_overbooked",
            scenario.RouteId,
            coldFixture.AcceptedEventRef(acceptedState));
        Assert.False(overbooked.IsValid);
        Assert.Contains(overbooked.Issues, static issue => string.Equals(
            issue.Code,
            "mortal_wound_treatment_resource_reservation_overbooked",
            StringComparison.Ordinal));
    }

    private static void TriggerWoundDependentInvalidation(
        AcceptedStateFixture fixture)
    {
        var registry = typeof(AcceptedTurnAuthorityRegistry);
        var getState = Assert.Single(registry.GetMethods(
            BindingFlags.Static | BindingFlags.NonPublic),
            static method =>
                string.Equals(method.Name, "GetState", StringComparison.Ordinal) &&
                method.GetParameters().Length == 2);
        var state = Invoke(
            getState,
            new object?[] { fixture.FileSystem, fixture.Lease });
        var invalidate = Assert.IsAssignableFrom<MethodInfo>(state.GetType().GetMethod(
            "InvalidateWoundAndDependentCore",
            BindingFlags.Instance | BindingFlags.NonPublic));
        _ = invalidate.Invoke(state, null);
    }

    private static void ResetProcedureClaimRecoveryOnly(AcceptedStateFixture fixture)
    {
        var registry = typeof(AcceptedTurnAuthorityRegistry);
        var getState = Assert.Single(registry.GetMethods(
            BindingFlags.Static | BindingFlags.NonPublic),
            static method =>
                string.Equals(method.Name, "GetState", StringComparison.Ordinal) &&
                method.GetParameters().Length == 2);
        var state = Invoke(
            getState,
            new object?[] { fixture.FileSystem, fixture.Lease });
        var reset = Assert.IsAssignableFrom<MethodInfo>(state.GetType().GetMethod(
            "ResetProcedureClaimRecovery",
            BindingFlags.Instance | BindingFlags.NonPublic));
        _ = reset.Invoke(state, null);
    }

    private static void MutateJointRollSourceAndResult(JsonObject request)
    {
        var authority = ReadJsonObject(request, "ModeAuthority");
        var source = ReadJsonObject(authority, "RollSourceAuthority");
        var sourceRow = Assert.IsType<JsonObject>(Assert.Single(Assert.IsType<JsonArray>(source[
            FindJsonPropertyName(source, "Rows")])));
        sourceRow[FindJsonPropertyName(sourceRow, "Contribution")] = "disadvantage";
        var resealedSource = JsonSerializer.Deserialize<EffectDetachedRollSourceAuthority>(
            source.ToJsonString(),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        Assert.NotNull(resealedSource);
        authority[FindJsonPropertyName(authority, "RollSourceAuthority")] =
            JsonNode.Parse(JsonSerializer.Serialize(
                EffectDetachedRollSourceAuthority.Create(resealedSource.Rows),
                new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
        var contribution = Assert.IsType<JsonObject>(Assert.Single(Assert.IsType<JsonArray>(authority[
            FindJsonPropertyName(authority, "RollContributions")])));
        contribution[FindJsonPropertyName(contribution, "Contribution")] =
            "disadvantage";
        authority[FindJsonPropertyName(authority, "RollMode")] = "disadvantage";
        var sourceIndices = Assert.IsType<JsonArray>(authority[
            FindJsonPropertyName(authority, "SourceIndices")]);
        var sourceRolls = Assert.IsType<JsonArray>(authority[
            FindJsonPropertyName(authority, "SourceRolls")]);
        var selected = Enumerable.Range(0, sourceRolls.Count)
            .OrderBy(index => sourceRolls[index]!.GetValue<int>())
            .ThenBy(index => sourceIndices[index]!.GetValue<int>())
            .First();
        authority[FindJsonPropertyName(authority, "SelectedSourceIndex")] =
            sourceIndices[selected]!.GetValue<int>();
        authority[FindJsonPropertyName(authority, "NaturalRoll")] =
            sourceRolls[selected]!.GetValue<int>();
        ResealDetachedProcedureAuthorityAndRequest(request);
    }

    private static void UpdateSubmittedRequestFingerprint(
        JsonObject pending,
        JsonObject request)
    {
        var submitted = Assert.IsType<JsonArray>(pending[
            FindJsonPropertyName(pending, "SubmittedTreatmentRequests")]);
        var row = Assert.IsType<JsonObject>(Assert.Single(submitted));
        row[FindJsonPropertyName(row, "RequestFingerprint")] =
            ReadJsonString(request, "RequestFingerprint");
    }

    [Fact]
    public void ColdClaimRecovery_AcceptedStateIngressRestoresBeforeFirstNewRequest()
    {
        var scenario = CreateScenario(
            "procedure_player_natural_one_reserves_oldest_fate_shield",
            "procedure");
        scenario.AcceptedState["acceptedDice"] = new JsonArray(1, 1, 17);
        using var fixture = AcceptedStateFixture.Create(scenario);
        var persisted = ResolveCurrentTreatment(
            fixture,
            "procedure",
            scenario.OperationKey + "_durable_before_restart",
            scenario.RouteId);
        PersistTreatmentCommand(
            fixture,
            ComposeTreatmentCommand(
                persisted,
                "Accepted-state ingress must recover this request before new work."));

        using var coldFixture = CreateColdRootCopy(fixture);
        var firstNewRequest = ResolveCurrentTreatment(
            coldFixture,
            "procedure",
            scenario.OperationKey + "_first_new_after_restart",
            scenario.RouteId);

        Assert.Equal(
            new[] { 1 },
            ReadIntSequence(ReadRequiredProperty(
                ReadRequiredProperty(firstNewRequest.Request, "ModeAuthority"),
                "SourceIndices")));
        Assert.Equal(
            "effect_fate_shield_newer",
            ReadPreparedFateEffectId(firstNewRequest.Request));
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("newer")]
    public void ColdClaimRecovery_SourceZeroRequiresTheProducerSelectedOldestFate(
        string preparedReaction)
    {
        var scenario = CreateScenario(
            "procedure_player_natural_one_reserves_oldest_fate_shield",
            "procedure");
        scenario.AcceptedState["acceptedDice"] = new JsonArray(1, 1, 17);
        using var fixture = AcceptedStateFixture.Create(scenario);
        var flow = ResolveCurrentTreatment(
            fixture,
            "procedure",
            scenario.OperationKey + "_cold_fate_provenance_" + preparedReaction,
            scenario.RouteId);
        var command = ComposeTreatmentCommand(
            flow,
            "The repair wave carries a fully resealed but producer-impossible Fate claim.");
        var pending = ComposeTreatmentRepairPendingRoot(
            command,
            CreateTreatmentRepairPackets(command.Binding, scenario.Before));
        var request = FindSerializedTreatmentRequest(pending);
        var authority = ReadJsonObject(request, "ModeAuthority");
        Assert.Equal(
            new[] { 0 },
            Assert.IsType<JsonArray>(authority[
                    FindJsonPropertyName(authority, "SourceIndices")])
                .Select(static value => value!.GetValue<int>()));

        if (string.Equals(preparedReaction, "missing", StringComparison.Ordinal))
        {
            authority[FindJsonPropertyName(authority, "PreparedCriticalReaction")] = null;
        }
        else
        {
            var acceptedState = Assert.IsType<MortalWoundTreatmentAcceptedStateAuthority>(
                flow.AcceptedState);
            var newer = acceptedState.EffectMechanics.FateShieldReactionCandidates[1];
            var prepared = ReadJsonObject(authority, "PreparedCriticalReaction");
            prepared[FindJsonPropertyName(prepared, "EffectId")] = newer.EffectId;
            prepared[FindJsonPropertyName(prepared, "TriggerId")] = newer.TriggerId;
            prepared[FindJsonPropertyName(prepared, "AcceptedEffectFingerprint")] =
                newer.AcceptedEffectFingerprint;
            ResealDetachedPreparedReaction(authority);
        }
        ResealDetachedProcedureAuthorityAndRequest(request);

        var submitted = Assert.IsType<JsonArray>(pending[
            FindJsonPropertyName(pending, "SubmittedTreatmentRequests")]);
        var submittedRow = Assert.IsType<JsonObject>(Assert.Single(submitted));
        submittedRow[FindJsonPropertyName(submittedRow, "RequestFingerprint")] =
            ReadJsonString(request, "RequestFingerprint");
        File.WriteAllText(
            fixture.FileSystem.ResolvePath(
                WoundAcceptedTurnSnapshotContract.PendingResolutionPath),
            pending.ToJsonString());

        using var coldFixture = CreateColdRootCopy(fixture);
        var rejected = coldFixture.ExportCurrent();

        AssertInvalidTypedResult(
            rejected,
            "Authority",
            "source-zero producer-impossible Fate claim " + preparedReaction);
        Assert.Contains(
            AsObjects(ReadRequiredProperty(rejected, "Issues"))
                .Select(Assert.IsType<ValidationIssue>),
            static issue => string.Equals(
                issue.Code,
                "mortal_wound_treatment_critical_reaction_restore_mismatch",
                StringComparison.Ordinal));
    }

    [Fact]
    public void ColdClaimRecovery_AdvantageGapPairAllowsOnlyOneHistoricalFateClaim()
    {
        var scenario = CreateScenario(
            "procedure_player_natural_one_reserves_oldest_fate_shield",
            "procedure");
        scenario.AcceptedState["acceptedDice"] = new JsonArray(1, 1, 1, 1, 17);
        scenario.AcceptedState["sterileThreadCount"] = 3;
        using var fixture = AcceptedStateFixture.Create(scenario);
        fixture.ReplacePlayerProcedureRollEffectsAndFate(
            "cold_advantage_gap_provenance",
            "advantage");
        var transient = ResolveCurrentTreatment(
            fixture,
            "procedure",
            scenario.OperationKey + "_transient_advantage_claim",
            scenario.RouteId);
        Assert.Equal(
            new[] { 0, 1 },
            ReadIntSequence(ReadRequiredProperty(
                ReadRequiredProperty(transient.Request, "ModeAuthority"),
                "SourceIndices")));
        Assert.Equal("effect_fate_shield_older", ReadPreparedFateEffectId(
            transient.Request));

        var persisted = ResolveCurrentTreatment(
            fixture,
            "procedure",
            scenario.OperationKey + "_persisted_advantage_claim",
            scenario.RouteId);
        Assert.Equal(
            new[] { 2, 3 },
            ReadIntSequence(ReadRequiredProperty(
                ReadRequiredProperty(persisted.Request, "ModeAuthority"),
                "SourceIndices")));
        Assert.Equal("effect_fate_shield_newer", ReadPreparedFateEffectId(
            persisted.Request));

        var command = ComposeTreatmentCommand(
            persisted,
            "One disappeared advantage pair can explain only one prior Fate claim.");
        var pending = ComposeTreatmentRepairPendingRoot(
            command,
            CreateTreatmentRepairPackets(command.Binding, scenario.Before));
        var request = FindSerializedTreatmentRequest(pending);
        var authority = ReadJsonObject(request, "ModeAuthority");
        authority[FindJsonPropertyName(authority, "PreparedCriticalReaction")] = null;
        ResealDetachedProcedureAuthorityAndRequest(request);
        var submitted = Assert.IsType<JsonArray>(pending[
            FindJsonPropertyName(pending, "SubmittedTreatmentRequests")]);
        var submittedRow = Assert.IsType<JsonObject>(Assert.Single(submitted));
        submittedRow[FindJsonPropertyName(submittedRow, "RequestFingerprint")] =
            ReadJsonString(request, "RequestFingerprint");
        File.WriteAllText(
            fixture.FileSystem.ResolvePath(
                WoundAcceptedTurnSnapshotContract.PendingResolutionPath),
            pending.ToJsonString());

        using var coldFixture = CreateColdRootCopy(fixture);
        var rejected = coldFixture.ExportCurrent();

        AssertInvalidTypedResult(
            rejected,
            "Authority",
            "advantage gap pair overcounted as two historical Fate claims");
        Assert.Contains(
            AsObjects(ReadRequiredProperty(rejected, "Issues"))
                .Select(Assert.IsType<ValidationIssue>),
            static issue => string.Equals(
                issue.Code,
                "mortal_wound_treatment_critical_reaction_restore_mismatch",
                StringComparison.Ordinal));
    }

    [Fact]
    public void ColdClaimRecovery_LowerGapCannotBeReusedForTwoFateSkips()
    {
        var scenario = CreateScenario(
            "procedure_player_natural_one_reserves_oldest_fate_shield",
            "procedure");
        scenario.AcceptedState["acceptedDice"] = new JsonArray(1, 1, 1, 17);
        scenario.AcceptedState["sterileThreadCount"] = 4;
        using var fixture = AcceptedStateFixture.Create(scenario);
        _ = ResolveCurrentTreatment(
            fixture,
            "procedure",
            scenario.OperationKey + "_transient_lower_claim",
            scenario.RouteId);
        var persistedNewer = ResolveCurrentTreatment(
            fixture,
            "procedure",
            scenario.OperationKey + "_persisted_newer",
            scenario.RouteId);
        var persistedWithoutReaction = ResolveCurrentTreatment(
            fixture,
            "procedure",
            scenario.OperationKey + "_persisted_without_reaction",
            scenario.RouteId);
        Assert.Equal(
            new[] { 1 },
            ReadIntSequence(ReadRequiredProperty(
                ReadRequiredProperty(persistedNewer.Request, "ModeAuthority"),
                "SourceIndices")));
        Assert.Equal(
            "effect_fate_shield_newer",
            ReadPreparedFateEffectId(persistedNewer.Request));
        Assert.Equal(
            new[] { 2 },
            ReadIntSequence(ReadRequiredProperty(
                ReadRequiredProperty(persistedWithoutReaction.Request, "ModeAuthority"),
                "SourceIndices")));
        Assert.Null(ReadPropertyAllowingNull(
            ReadRequiredProperty(persistedWithoutReaction.Request, "ModeAuthority"),
            "PreparedCriticalReaction"));

        var newerRequest = Assert.IsType<JsonObject>(WoundResponseInputComposer
            .SerializeMortalWoundTreatmentValue(persistedNewer.Request));
        var forgedRequest = Assert.IsType<JsonObject>(WoundResponseInputComposer
            .SerializeMortalWoundTreatmentValue(persistedWithoutReaction.Request));
        var forgedAuthority = ReadJsonObject(forgedRequest, "ModeAuthority");
        var prepared = ReadJsonObject(
                ReadJsonObject(newerRequest, "ModeAuthority"),
                "PreparedCriticalReaction")
            .DeepClone()
            .AsObject();
        var acceptedState = Assert.IsType<MortalWoundTreatmentAcceptedStateAuthority>(
            persistedNewer.AcceptedState);
        var older = acceptedState.EffectMechanics.FateShieldReactionCandidates[0];
        prepared[FindJsonPropertyName(prepared, "EffectId")] = older.EffectId;
        prepared[FindJsonPropertyName(prepared, "TriggerId")] = older.TriggerId;
        prepared[FindJsonPropertyName(prepared, "AcceptedEffectFingerprint")] =
            older.AcceptedEffectFingerprint;
        forgedAuthority[FindJsonPropertyName(
            forgedAuthority,
            "PreparedCriticalReaction")] = prepared;
        ResealDetachedPreparedReaction(forgedAuthority);
        ResealDetachedProcedureAuthorityAndRequest(forgedRequest);
        var parseIssues = new List<ValidationIssue>();
        Assert.True(
            MortalWoundTreatmentCommandCodec.TryParseRequest(
                forgedRequest,
                "request",
                parseIssues,
                out var parsedForgedRequest),
            DescribeIssues(parseIssues));
        var forged = Assert.IsType<MortalWoundTreatmentAttemptRequest>(
            parsedForgedRequest);
        var persistedNewerModel = Assert.IsType<MortalWoundTreatmentAttemptRequest>(
            persistedNewer.Request);
        var newer = Assert.IsType<MortalWoundProcedureCheckAuthority>(
            persistedNewerModel.ModeAuthority);
        var forgedProcedure = Assert.IsType<MortalWoundProcedureCheckAuthority>(
            forged.ModeAuthority);
        var recovery = new MortalWoundCriticalReactionReservationRegistry();
        var historicallyClaimedEffectIds =
            new HashSet<string>(StringComparer.Ordinal);
        var first = recovery.RestoreExact(
            persistedNewerModel.Coordinates,
            acceptedState.EffectMechanics.FateShieldReactionCandidates,
            newer.PreparedCriticalReaction,
            maximumHistoricallyClaimedOlderCandidates: 1,
            historicallyClaimedEffectIds: historicallyClaimedEffectIds);
        Assert.True(first.IsValid, DescribeIssues(first.Issues));

        var reused = recovery.RestoreExact(
            forged.Coordinates,
            acceptedState.EffectMechanics.FateShieldReactionCandidates,
            forgedProcedure.PreparedCriticalReaction,
            maximumHistoricallyClaimedOlderCandidates: 1,
            historicallyClaimedEffectIds: historicallyClaimedEffectIds);

        Assert.False(
            reused.IsValid,
            "One historical lower d20 gap was incorrectly reused for two Fate skips.");
        Assert.Contains(reused.Issues, static issue => string.Equals(
            issue.Code,
            "mortal_wound_treatment_critical_reaction_restore_mismatch",
            StringComparison.Ordinal));
    }

    [Fact]
    public void ColdClaimRecovery_PreservesAcceptedOrderWhenReleasedLowerSpanIsReused()
    {
        var scenario = CreateScenario(
            "procedure_player_natural_one_reserves_oldest_fate_shield",
            "procedure");
        scenario.AcceptedState["acceptedDice"] = new JsonArray(1, 1, 17);
        scenario.AcceptedState["sterileThreadCount"] = 4;
        using var fixture = AcceptedStateFixture.Create(scenario);

        var transient = ResolveCurrentTreatment(
            fixture,
            "procedure",
            scenario.OperationKey + "_transient_source_zero",
            scenario.RouteId);
        var acceptedEarlier = ResolveCurrentTreatment(
            fixture,
            "procedure",
            scenario.OperationKey + "_accepted_earlier_source_one",
            scenario.RouteId);
        var acceptedState = Assert.IsType<MortalWoundTreatmentAcceptedStateAuthority>(
            acceptedEarlier.AcceptedState);
        var transientRequest = Assert.IsType<MortalWoundTreatmentAttemptRequest>(
            transient.Request);
        var transientProcedure = Assert.IsType<MortalWoundProcedureCheckAuthority>(
            transientRequest.ModeAuthority);
        Assert.True(transientProcedure.ReleaseProvisionalReservations(acceptedState));

        var acceptedLater = ResolveCurrentTreatment(
            fixture,
            "procedure",
            scenario.OperationKey + "_accepted_later_source_zero",
            scenario.RouteId);
        var earlierRequest = Assert.IsType<MortalWoundTreatmentAttemptRequest>(
            acceptedEarlier.Request);
        var laterRequest = Assert.IsType<MortalWoundTreatmentAttemptRequest>(
            acceptedLater.Request);
        Assert.Equal(
            new[] { 1 },
            Assert.IsType<MortalWoundProcedureCheckAuthority>(
                earlierRequest.ModeAuthority).SourceIndices);
        Assert.Equal(
            "effect_fate_shield_newer",
            ReadPreparedFateEffectId(earlierRequest));
        Assert.Equal(
            new[] { 0 },
            Assert.IsType<MortalWoundProcedureCheckAuthority>(
                laterRequest.ModeAuthority).SourceIndices);
        Assert.Equal(
            "effect_fate_shield_older",
            ReadPreparedFateEffectId(laterRequest));

        var reconstructed =
            new MortalWoundProcedureClaimRecoveryCoordinator().Restore(
                acceptedState,
                new[] { earlierRequest, laterRequest });
        Assert.True(reconstructed.IsValid, DescribeIssues(reconstructed.Issues));
        Assert.Equal(
            new[]
            {
                earlierRequest.Coordinates.OperationKey,
                laterRequest.Coordinates.OperationKey
            },
            reconstructed.Requests.Select(static request =>
                request.Coordinates.OperationKey));

        var invalidEarlier = WithInvalidCurrentContextCoordinates(earlierRequest);
        var invalidLater = WithInvalidCurrentContextCoordinates(laterRequest);
        var rejected =
            new MortalWoundProcedureClaimRecoveryCoordinator().Restore(
                acceptedState,
                new[] { invalidEarlier, invalidLater });

        Assert.False(rejected.IsValid);
        var issue = Assert.Single(rejected.Issues);
        Assert.Equal(
            "mortal_wound_treatment_procedure_claim_recovery_stale",
            issue.Code);
        Assert.Equal(
            earlierRequest.Coordinates.OperationKey,
            issue.Actual);
    }

    private static MortalWoundTreatmentAttemptRequest
        WithInvalidCurrentContextCoordinates(
            MortalWoundTreatmentAttemptRequest source)
    {
        var coordinates = MutateAndResealCoordinates(
            source.Coordinates,
            "context_fingerprint");
        var requestFingerprint = MortalWoundTreatmentAttemptRequest.ComputeFingerprint(
            source.Mode,
            coordinates,
            source.MilestoneOrdinal,
            source.RouteSourceWoundFingerprint,
            source.ModeAuthority,
            source.RequirementAuthority,
            source.ResourceAuthority);
        return Assert.IsType<MortalWoundTreatmentAttemptRequest>(
            MortalWoundTreatmentAttemptRequest.RestoreDetached(
                source.Mode,
                coordinates,
                source.MilestoneOrdinal,
                source.RouteSourceWound,
                source.RouteSourceWoundFingerprint,
                source.ModeAuthority,
                source.RequirementAuthority,
                source.ResourceAuthority,
                requestFingerprint));
    }

    private static ResolverScenario CreateFinalizedOriginRecoveryScenario()
    {
        var scenario = CreateScenario(
            "procedure_disadvantage_uses_two_contiguous_dice",
            "procedure");
        scenario.Before["severity"]!["value"] = "III";
        scenario.Before["severity"]!["rank"] = 3;
        scenario.Before["severity"]!["maximumAtCreation"] = "III";
        scenario.Before["consequences"]!["slotBudget"] = 3;
        scenario.AcceptedState["sterileThreadCount"] = 1;
        scenario.Before["treatment"]!["routes"]![0]!["resourcePolicy"]![
            "consumeOn"] = new JsonArray("success");
        return scenario;
    }

    private static object RestoreCurrentPersistedTreatmentCatalog(
        AcceptedStateFixture fixture)
    {
        var acceptedState = fixture.GetAcceptedState();
        return InvokeInstance(
            ExactInstanceMethod(
                acceptedState.GetType(),
                "RestorePersistedTreatmentRequests",
                1),
            acceptedState,
            new object?[] { fixture.ReadCurrentHistory() });
    }
}
