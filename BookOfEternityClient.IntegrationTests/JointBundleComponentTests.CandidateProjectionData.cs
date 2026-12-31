using System.Text.Json;
using BookOfEternityClient.Core;
using BookOfEternityClient.Services;
using Xunit;

namespace BookOfEternityClient.Tests;

public sealed partial class JointBundleComponentTests
{
    [Fact]
    public async Task JointCandidateProjection_ConsumesOneFreshDetachedExpectedBundlePerCall()
    {
        await using var fixture = new Fixture(_output, nameof(JointCandidateProjection_ConsumesOneFreshDetachedExpectedBundlePerCall),
            passiveTimingEvents: true, gzipRecords: true, continuingPassiveTimings: true);
        await fixture.InitializeAsync();
        var bound = await fixture.PrepareBoundJointAsync(reuseStableData: true);
        Assert.True(bound.Success, JsonSerializer.Serialize(bound.Issues));
        var input = Assert.IsType<AcceptedMechanicsInput>(bound.Input);
        var authority = Assert.IsType<WoundAcceptedTurnPlanner.MortalJointRepairCommonAuthority>(bound.Authority);
        var originalBefore = new Dictionary<string, byte[]?>(StringComparer.Ordinal);
        foreach (var path in input.BeforeImages.Keys)
            originalBefore.Add(path, await fixture.Files.ReadFileBytesAsync(fixture.Lease, path));
        var raw = await fixture.CreateCandidateWithFreshDataAsync(input, authority, "JointCandidateProjection.GenuineCandidate");
        Assert.True(raw.Result.Success, JsonSerializer.Serialize(raw.Result.Issues));
        Assert.NotNull(raw.Fence);
        var candidate = Assert.IsType<AcceptedMechanicsPlan>(raw.Result.Plan);
        var finalization = authority.Finalization;
        var bundles = new List<int>();
        using (fixture.Files.EnterOperationTimingContext())
            for (var invocation = 0; invocation < 2; invocation++)
            {
                var phase = "CandidateProjectionFreshBundle" + invocation;
                var offset = fixture.ResetCandidateCapture(phase);
                Assert.Empty(authority.ValidateCandidateProjection(candidate, finalization));
                var counts = fixture.CompleteCandidateCapture(phase, offset);
                Assert.Equal(1, counts.GetValueOrDefault("JointCommonAuthority.HasValidSeal"));
                Assert.True(counts.GetValueOrDefault("WoundPlanCache.ValidatePreparedResult") > 0);
                Assert.True(counts.GetValueOrDefault("WoundEffect.AcceptEffectResult") > 0);
                Assert.True(counts.GetValueOrDefault("WoundPlanner.JointFinalAdmission") > 0);
                bundles.Add(counts.GetValueOrDefault("JointCommonAuthority.Bundle"));
            }
        // An arbitrary synchronous observer can re-enter validation. Its exact
        // original getter sequence is intentionally preserved, not cached.
        var observerBundles = 0;
        using (FileSystemManager.EnterOperationTimingContext((name, boundary, _) =>
            {
                if (name == "JointCommonAuthority.Bundle" && boundary == "begin") observerBundles++;
            }))
            Assert.Empty(authority.ValidateCandidateProjection(candidate, finalization));
        Assert.Equal(3, observerBundles);
        foreach (var row in originalBefore)
            Assert.Equal(row.Value, await fixture.Files.ReadFileBytesAsync(fixture.Lease, row.Key));
        Assert.Equal(new[] { 1, 1 }, bundles);
    }
}
