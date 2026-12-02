using BookOfEternityClient.Core;
using BookOfEternityClient.Services;

namespace BookOfEternityClient.Configuration;

// A console host may explicitly supply a reviewer for one engine session.
// The stock host does not register this delegate.
internal delegate MortalTurnAuditResponsesTransport? OrdinaryConsoleAuditRegistration();

internal sealed class OrdinaryConsoleAuditUnavailableException()
    : Exception("The explicitly configured independent Mortal reviewer is unavailable.");

internal static class OrdinaryConsoleAuditSession
{
    internal static async Task RunAsync(GameEngine engine, Func<Task> run,
        OrdinaryConsoleAuditRegistration? registration = null)
    {
        if (registration is null)
        {
            await run();
            return;
        }

        using var reviewer = registration() ?? throw new OrdinaryConsoleAuditUnavailableException();
        engine.InstallOrdinaryLivingWorldPilotReviewer(reviewer);
        await run();
    }
}
