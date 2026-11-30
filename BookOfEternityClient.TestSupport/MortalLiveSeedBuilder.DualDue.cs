using System.Text.Json;
using System.Text.Json.Nodes;
using BookOfEternityClient.Core;
using BookOfEternityClient.Configuration;
using BookOfEternityClient.Services;

namespace BookOfEternityClient.Tests;

internal static partial class MortalLiveSeedBuilder
{
    // Fresh disposable setup only. Set the clock and canonical baselines together;
    // the ordinary scheduler, not this fixture, must compute the actual due counts.
    internal static async Task SeedOffscreenDualDueAsync(FileSystemManager files)
    {
        await SeedOffscreenActorsAsync(files);
        var time = JsonNode.Parse((await files.ReadFileAsync(MortalLivingWorldSource.WorldTimePath))!)!.AsObject();
        time["dayOfMonth"] = 2;
        time["timeOfDay"] = "08:01";
        time["currentTimeInMinutes"] = 1921;
        await files.WriteFileAtomicAsync(MortalLivingWorldSource.WorldTimePath, time.ToJsonString());
        var schedule = new ProgressionScheduleState
        {
            CurrentRealm = "Mortal World",
            CurrentWorldTimeInMinutes = 1921,
            LastWorldSimulationTimeInMinutes = 1680,
            LastFactionSimulationTimeInMinutes = 480,
            HasAuthoritativeWorldTimeBaseline = true
        };
        await files.WriteFileAtomicAsync(ProgressionScheduleService.SchedulePath,
            JsonSerializer.Serialize(schedule, SharedJsonOptions.PrettyCamelCaseUnsafeRelaxed));
    }
}
