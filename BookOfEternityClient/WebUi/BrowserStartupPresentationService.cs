using System.Text.Json;
using BookOfEternityClient.Core;
using Microsoft.Extensions.Logging;

namespace BookOfEternityClient.WebUi;

/// <summary>
/// Captures menu and game presentation in one participating current-session
/// invocation. The single detached dashboard is not stored, and the ordinary
/// short physical leases and exact outer generation/finalization remain intact.
/// </summary>
public sealed class BrowserStartupPresentationService(
    FileSystemManager files,
    LocalWebUiMainMenuService menu,
    BrowserGameScreenService game,
    BrowserLifecycleDashboardService lifecycle,
    ILogger<BrowserStartupPresentationService> logger)
{
    public Task<BrowserStartupPresentationDto> BuildAsync(CancellationToken cancellationToken) =>
        SessionOperationContext.RunParticipatingCurrentSessionAsync(files,
            () => BuildCoreAsync(cancellationToken), earlyCancellation: cancellationToken);

    private async Task<BrowserStartupPresentationDto> BuildCoreAsync(CancellationToken token)
    {
        BrowserGameScreenService.BrowserGameScreenPresentation? presentation = null;
        try
        {
            // The original game route captures player-facing state and pending
            // visibility before the dashboard. Never use a later idle snapshot
            // to disclose a draft that was withheld at this original capture.
            presentation = await game.CapturePresentationAsync(token);
        }
        catch (Exception failure) when (IsDetachedPresentationFailure(failure))
        {
            logger.LogDebug(failure, "Startup game presentation was unreadable.");
        }
        token.ThrowIfCancellationRequested();
        // One actual inspection, same caller, no global cache and no long
        // physical canonical lease across JSON/lore/archive enumeration.
        var dashboard = await lifecycle.BuildDashboardAsync();
        token.ThrowIfCancellationRequested();

        BrowserGameScreenDto? gameState = null;
        bool noActiveSession = false;
        if (presentation != null)
        {
            try { gameState = await game.BuildFromPresentationAsync(presentation, dashboard); }
            catch (BrowserNoActiveSessionException) { noActiveSession = true; }
            catch (Exception failure) when (IsDetachedPresentationFailure(failure))
            {
                logger.LogDebug(failure, "Startup game view was unreadable.");
            }
        }
        token.ThrowIfCancellationRequested();

        BrowserMainMenuDto? menuState = null;
        try { menuState = await menu.BuildFromDashboardAsync(dashboard, token); }
        catch (Exception failure) when (IsDetachedPresentationFailure(failure))
        {
            logger.LogDebug(failure, "Startup menu view was unreadable.");
        }
        token.ThrowIfCancellationRequested();
        return new(menuState, gameState, noActiveSession);
    }

    // Only known presentation parse/format errors permit returning the other
    // surface. Never hide an IO/owner/continuation/cancellation failure as a
    // partially successful current generation.
    private static bool IsDetachedPresentationFailure(Exception failure) =>
        (failure is JsonException or FormatException) &&
        !failure.Data.Contains("MainOperationCloseFailure") &&
        !failure.Data.Contains("SessionFinalizationFailure");
}

/// <summary>Detached ordinary presentation; null surfaces represent unavailable projections.</summary>
public sealed record BrowserStartupPresentationDto(
    BrowserMainMenuDto? Menu, BrowserGameScreenDto? Game, bool NoActiveSession);
