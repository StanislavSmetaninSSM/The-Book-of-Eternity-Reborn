using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using BookOfEternityClient.Configuration;
using BookOfEternityClient.Models;
using BookOfEternityClient.Services;
using BookOfEternityClient.Services.GmWorkers;
using BookOfEternityClient.Services.GmRuntime;
using BookOfEternityClient.UI;
using Microsoft.Extensions.Logging;
using Spectre.Console;

namespace BookOfEternityClient.Core;

public partial class GameEngine
{
    private const string PostAcceptedMaterializedStateValidationSource = "пост-материализации принятого хода";
    private const string GmRuntimeUnavailableHarnessSource = "gm_runtime_unavailable";
    private const string GmTerminalWaitTimeoutHarnessSource = "gm_terminal_wait_timeout";
    private const string GmDaemonStatusPath = "game_state/control/gm_daemon_status.json";
    private const string GmBridgeStatusPath = "game_state/control/gm_bridge_status.json";
    private const int GmDaemonTerminalTimeoutGraceSeconds = 15;
    private const int GmDisabledDaemonTimeoutClientFloorSeconds = 900;

    /// <summary>Describes whether the original terminal-signal wait completed or was cancelled; it does not authorize turn acceptance or publication.</summary>
    internal enum TerminalSignalWaitOutcome
    {
        Cancelled,
        Completed
    }

    /// <summary>
    /// Preserves an accepted turn when treatment publication or committed spiritual continuation requires recovery.
    /// </summary>
    /// <param name="disposition">
    /// Actual validation outcome controlling whether the caller must retain the original turn instead of rolling it back.
    /// </param>
    /// <returns>
    /// <see langword="true"/> when the turn is retained. Treatment retries clear terminal signals;
    /// spiritual or completed Mortal recovery preserves the existing correlation and stops gameplay until the session is reentered.
    /// Otherwise, <see langword="false"/> lets the caller settle its ordinary outcome.
    /// </returns>
    private bool PreserveAcceptedTurnForTreatmentPublicationRetry(
        AcceptedTurnValidationDisposition disposition)
    {
        if (disposition is not (
                AcceptedTurnValidationDisposition.RetryablePublicationRearmed or
                AcceptedTurnValidationDisposition.RetryablePublicationHeldBlocked or
                AcceptedTurnValidationDisposition.SpiritualContinuationHeldBlocked or
                AcceptedTurnValidationDisposition.MortalCompletedPublicationHeldBlocked or
                AcceptedTurnValidationDisposition.MortalJointRepairPublicationHeldBlocked or
                AcceptedTurnValidationDisposition.MortalJointRepairCompletionReady or
                AcceptedTurnValidationDisposition.MortalJointRepairTerminalReleased))
        {
            return false;
        }

        if (disposition is AcceptedTurnValidationDisposition.SpiritualContinuationHeldBlocked or
            AcceptedTurnValidationDisposition.MortalCompletedPublicationHeldBlocked or
            AcceptedTurnValidationDisposition.MortalJointRepairPublicationHeldBlocked or
            AcceptedTurnValidationDisposition.MortalJointRepairCompletionReady or
            AcceptedTurnValidationDisposition.MortalJointRepairTerminalReleased)
            _inGame = false;
        else
            ClearReadySignals();
        var message = disposition switch
        {
            AcceptedTurnValidationDisposition.RetryablePublicationRearmed =>
                "[yellow]⚠ Финальная публикация лечения не завершилась. Ход и удержанный ресурс сохранены для повторного terminal signal.[/]",
            AcceptedTurnValidationDisposition.MortalJointRepairTerminalReleased =>
                "[yellow]↩ Совместное исправление отменено. Исходное состояние восстановлено, запрос лечения удалён и удержанный ресурс освобождён.[/]",
            AcceptedTurnValidationDisposition.MortalJointRepairCompletionReady =>
                "[yellow]⚠ Совместный ход готов к завершению только своим владельцем. Исходные данные сохранены.[/]",
            AcceptedTurnValidationDisposition.MortalJointRepairPublicationHeldBlocked =>
                "[yellow]⚠ Совместное исправление смертного хода заблокировано. Текущее состояние оставлено без дальнейшего отката; требуется безопасное восстановление.[/]",
            AcceptedTurnValidationDisposition.MortalCompletedPublicationHeldBlocked =>
                "[yellow]⚠ Уже опубликованное состояние смертного хода сохранено. Повторный ответ не принят; исходный ход удержан для безопасного восстановления.[/]",
            AcceptedTurnValidationDisposition.SpiritualContinuationHeldBlocked =>
                "[yellow]⚠ Духовный ход приостановлен. Состояние хода сохранено. Вернитесь в сессию после устранения ошибки, чтобы продолжить.[/]",
            _ => "[yellow]⚠ Финальная публикация лечения заблокирована безопасно. Ход и удержанный ресурс сохранены; требуется перезапуск или восстановление сессии.[/]"
        };
        AnsiConsole.MarkupLine(message);
        return true;
    }

    // Escape or an absent GM must not turn an already published Mortal owner
    // into an ordinary rollback. Reuse the same signed-partition inspection
    // as actual late/accepted finalization, but grant no completion authority
    // and do not perform recovery writes in a destructive terminal branch.
    private async Task<bool> TryHoldPublishedMortalBeforeDestructiveWaitOutcomeAsync(ValidatedPendingTurnSnapshotContext? frame, string outcome)
    {
        // This new hold applies to the current Mortal progression original.
        // An unrelated afterlife/bootstrap rollback keeps its own existing
        // failure contract even if that separate original becomes unreadable.
        if (frame is null || !RealmSemantics.IsMortalRealm(frame.ProgressionControl?.CurrentRealm)) return false;
        MortalQteDecisionPublication.CurrentPublicationInspection inspection;
        await using (var lease = await _fs.AcquireCanonicalWriteLeaseAsync())
            inspection = await MortalQteDecisionPublication.InspectCurrentAsync(_fs, lease,
                frame.SessionId, frame.RequestId, frame.Payload.ManifestPayloadHash, frame.TurnNumber);
        if (inspection.State is not (MortalQteDecisionPublication.CurrentPublicationState.IntegrityConflict or
            MortalQteDecisionPublication.CurrentPublicationState.VerifiedCompleted)) return false;
        _logger.LogWarning("Mortal completed publication retained before {Outcome}: {Reason}", outcome, inspection.Reason);
        return PreserveAcceptedTurnForTreatmentPublicationRetry(AcceptedTurnValidationDisposition.MortalCompletedPublicationHeldBlocked);
    }

    /// <summary>Runs the genuine response wait and accepted-turn lifecycle under the current session owner.</summary>
    /// <returns>The existing lifecycle continuation result.</returns>
    internal async Task<bool> WaitForGmResponse()
    {
        return await SessionOperationContext.RunParticipatingCurrentSessionAsync(_fs, async () =>
        {
        var sessionGeneration = await CaptureCurrentSessionGenerationAsync();
        var manifest = await LoadPendingTurnSnapshotManifestAsync();
        var snapshotContext = await LoadValidatedPendingTurnSnapshotContextAsync(manifest);
        var rollbackSnapshot = BuildValidatedRollbackSnapshot(snapshotContext);
        PublishAgentConsoleGmWaitingSnapshot(
            PlayerSafeWaitingTitle,
            PlayerSafeWaitingText);
        if (await WaitForTerminalSignalAsync() == TerminalSignalWaitOutcome.Cancelled)
        {
            _pendingMemoryLegacyAwaitingConsumption = false;
            if (await TryHoldPublishedMortalBeforeDestructiveWaitOutcomeAsync(snapshotContext, "wait cancellation")) return false;
            AnsiConsole.MarkupLine($"[yellow]{_loc.T("turn_cancelled")}[/]");
            _fs.AllowBrowserOriginalCleanup();
            _fs.DeleteFile("input/turn_request.json");
            _fs.DeleteFile("ready/turn_complete.json");
            _fs.DeleteFile("ready/turn_error.json");
            if (HasRollbackCapability(rollbackSnapshot))
            {
                await RestorePreTurnBackup(rollbackSnapshot!);
                await CleanupPendingTurnSnapshotAsync();
                CleanupBackup(rollbackSnapshot!);
                AnsiConsole.MarkupLine("[dim]Переходный ход отменён. Мир вернулся к состоянию до этого действия; позднее завершение событий останется отложенным.[/]");
            }
            else
            {
                AnsiConsole.MarkupLine("[dim]Переходный ход отменён. В этом режиме прежнее состояние нельзя вернуть автоматически; позднее завершение событий останется отложенным.[/]");
            }
            return false;
        }

        var terminalSignals = await CaptureBoundTerminalSignalSnapshotAsync();
        await InvokeSessionFinalizationCheckpointAsync(
            SessionFinalizationCheckpoint.TerminalSignalSnapshotCapturedBeforeResolution);
        var terminalOutcome = await ResolveFinalActiveTerminalOutcomeAsync(
            snapshotContext,
            rollbackSnapshot,
            terminalSignals);
        if (terminalOutcome.Kind == "failure")
        {
            _pendingMemoryLegacyAwaitingConsumption = false;
            return false;
        }

        if (terminalOutcome.Kind == "success")
        {
            var signal = terminalOutcome.Signal;
            var expectedTurn = signal?.TurnNumber ?? snapshotContext?.TurnNumber ?? (_gameLoop.TurnNumber + 1);
            OrdinaryAuditPresentation? reviewedPresentation = null;
            OrdinaryHeldFinalizedPresentation? reviewedHeldPresentation = null;
            var validationDisposition =
                await ValidateAcceptedTurnOutcomeWithPresentationAsync(
                    "ответа GM",
                    snapshotContext,
                    rollbackSnapshot,
                    expectedTurn,
                    snapshotContext?.ProgressionControl,
                    presentation => reviewedPresentation = presentation,
                    presentation => reviewedHeldPresentation = presentation);
            if (validationDisposition !=
                AcceptedTurnValidationDisposition.Accepted)
            {
                _pendingMemoryLegacyAwaitingConsumption = false;
                if (PreserveAcceptedTurnForTreatmentPublicationRetry(
                        validationDisposition))
                {
                    return false;
                }
                _fs.AllowBrowserOriginalCleanup();
            _fs.DeleteFile("input/turn_request.json");
                _fs.DeleteFile("ready/turn_complete.json");
                _fs.DeleteFile("ready/turn_error.json");
                ClearTransientOutputFiles();
                await RollbackRejectedAcceptedTurnAsync(
                    rollbackSnapshot,
                    "[yellow]↩ Изменения мира не были приняты; состояние до хода восстановлено.[/]");
                await CleanupPendingTurnSnapshotAsync();
                return false;
            }

            GameResponse? response = null;
            var repairedAfterResponse = false;
            var materialized = false;
            if (reviewedHeldPresentation is not null)
                (materialized, response) = await TryValidateFinalizedOrdinaryHeldPresentationAsync(reviewedHeldPresentation,
                    SessionFinalizationCheckpoint.AcceptedOutcomeValidatedBeforeMaterialization);
            else
            {
                await InvokeSessionFinalizationCheckpointAsync(SessionFinalizationCheckpoint.AcceptedOutcomeValidatedBeforeMaterialization);
                if (await IsOrdinaryAuditPresentationCurrentAsync(reviewedPresentation))
                {
                    _audioService.PlayCue(AudioCue.TurnReady);
                    response = await BuildGameResponseFromFiles();
                    CleanupAfterAcceptedChaosSeaMarkerTurn(snapshotContext?.PlayerAction);
                    await _pendingTurnState.RotateAfterAcceptedTurnAsync();
                    await NormalizeRuntimeUiArtifactsAsync();
                    materialized = await ValidatePostAcceptedMaterializedStateWithRepairLoopAsync(rollbackSnapshot,
                        onRepairStarted: () => repairedAfterResponse = true);
                }
            }
            var (presentationAccepted, refreshBirthAfterRepair) = await PrepareFinalAcceptedAuditPresentationAsync(
                materialized, reviewedPresentation, reviewedHeldPresentation, response, repairedAfterResponse, snapshotContext?.ProgressionControl);
            if (!presentationAccepted)
            {
                if (reviewedHeldPresentation is not null)
                {
                    _pendingMemoryLegacyAwaitingConsumption = false;
                    PreserveAcceptedTurnForTreatmentPublicationRetry(AcceptedTurnValidationDisposition.MortalCompletedPublicationHeldBlocked);
                    return false;
                }
                _pendingMemoryLegacyAwaitingConsumption = false;
                _fs.DeleteFile("ready/turn_complete.json");
                _fs.DeleteFile("ready/turn_error.json");
                var restored = await RollbackRejectedAcceptedTurnAsync(
                    rollbackSnapshot,
                    "[yellow]↩ Изменения мира не были приняты; состояние до хода восстановлено.[/]");
                if (reviewedPresentation is not null)
                {
                    if (!restored) return false;
                    await CleanupCorrelatedRejectedTurnRequestAsync(snapshotContext);
                }
                await CleanupPendingTurnSnapshotAsync();
                return false;
            }

            var retainSourceForQte = false;
            var acceptedAction = snapshotContext?.PlayerAction ?? string.Empty;
            StoryService.AcceptedStoryAppend? acceptedStoryAppend = null;
            if (reviewedHeldPresentation is not null)
            {
                if (!await TryAppendFinalizedOrdinaryHeldConsoleStoryAsync(reviewedHeldPresentation, acceptedAction, response))
                {
                    _pendingMemoryLegacyAwaitingConsumption = false;
                    PreserveAcceptedTurnForTreatmentPublicationRetry(AcceptedTurnValidationDisposition.MortalCompletedPublicationHeldBlocked);
                    return false;
                }
                _gameLoop.IncrementTurn();
                _lastResponse = response;
                _pendingImagePrompt = null;
                if (!await CompleteOrdinaryHeldAcceptedUiAsync(acceptedAction))
                {
                    _pendingMemoryLegacyAwaitingConsumption = false;
                    PreserveAcceptedTurnForTreatmentPublicationRetry(AcceptedTurnValidationDisposition.MortalCompletedPublicationHeldBlocked);
                    return false;
                }
                _audioService.PlayCue(AudioCue.TurnReady);
                if (!retainSourceForQte && HasRollbackCapability(rollbackSnapshot)) CleanupBackup(rollbackSnapshot!);
            }
            else
            {
                await ApplyAcceptedMortalBirthConfirmationsAsync(response, snapshotContext, refreshBirthAfterRepair);
                retainSourceForQte = _fs.FileExists(QteSceneService.QteOfferPath);
                if (!retainSourceForQte && HasRollbackCapability(rollbackSnapshot)) CleanupBackup(rollbackSnapshot!);
                _gameLoop.IncrementTurn();
                if (string.IsNullOrEmpty(response?.Response))
                    _logger.LogWarning("Accepted turn narrative is empty.");
                _lastResponse = response;
                _pendingImagePrompt = null;
                var state = _stateManager.CurrentState;
                acceptedStoryAppend = await _storyService.AppendAcceptedQteSourceTurnAsync(
                    _gameLoop.TurnNumber, state.CurrentRealm ?? "Chaos Sea", state.Incarnation,
                    acceptedAction, response?.Response, state.CurrentLocation, await ExtractStoryEntityRefsAsync(acceptedAction));
            }

            await ProcessMortalProgressionAfterAcceptedTurnAsync();

            if (await CheckLifeTransitions(snapshotContext))
            {
                _pendingMemoryLegacyAwaitingConsumption = false;
                return true;
            }
            await CheckAscensionTrigger();

            await ConsumeAfterlifeReturnProtectionIfNeededAsync(snapshotContext);

            if (await HasPendingMemoryLegacyAwaitingConsumptionAsync())
                await FinalizePendingMemoryLegacyConsumptionAsync();

            _pendingMemoryLegacyAwaitingConsumption = false;

            var qteHandling = await HandleAcceptedQteOfferAsync(response, snapshotContext, acceptedStoryAppend);
            if (qteHandling.EarlyExit)
            {
                if (qteHandling.AwaitingEffectResolution) return true;
                if (retainSourceForQte && HasRollbackCapability(rollbackSnapshot)) CleanupBackup(rollbackSnapshot!);
                await ApplyPendingShiningBlessingRuntimeEffectsAsync(snapshotContext);
                if (await CheckGmIncarnationTrigger(snapshotContext))
                    return true;
                await CleanupAcceptedTurnTerminalArtifactsAsync();
                return true;
            }

            if (retainSourceForQte && HasRollbackCapability(rollbackSnapshot)) CleanupBackup(rollbackSnapshot!);
            _lastResponse = qteHandling.Response;
            _pendingImagePrompt = qteHandling.Response?.ImagePrompt;

            if (IsIncarnationSourceLabel(snapshotContext?.SourceLabel))
                await _worldDirectiveService.MaterializePendingToActiveAsync();

            await ApplyPendingShiningBlessingRuntimeEffectsAsync(snapshotContext);

            if (_stateManager.Settings.AutosaveIntervalTurns > 0 &&
                _gameLoop.TurnNumber % _stateManager.Settings.AutosaveIntervalTurns == 0)
            {
                await _saveLoad.AutosaveAsync(_gameLoop.TurnNumber);
            }

            if (await CheckGmIncarnationTrigger(snapshotContext))
                return true;
            await CleanupAcceptedTurnTerminalArtifactsAsync();
            return true;
        }

        _pendingMemoryLegacyAwaitingConsumption = false;
        ShowTurnErrorMessage(terminalSignals.ErrorJson);
        _fs.AllowBrowserOriginalCleanup();
            _fs.DeleteFile("input/turn_request.json");
        _fs.DeleteFile("ready/turn_error.json");

        if (HasRollbackCapability(rollbackSnapshot))
        {
            await RestorePreTurnBackup(rollbackSnapshot!);
            CleanupBackup(rollbackSnapshot!);
            AnsiConsole.MarkupLine("[yellow]↩ Переходный ход не был принят. Мир вернулся к последнему устойчивому состоянию.[/]");
        }

        await CleanupPendingTurnSnapshotAsync();
        return false;
        });
    }

    /// <summary>
    /// Waits for GM response without side effects (no turn increment, no CheckLifeTransitions).
    /// Used by transition methods that manage their own state.
    /// Returns true if response received, false if cancelled/error.
    /// </summary>
    private async Task<bool> WaitForGmResponseRaw()
    {
        return await SessionOperationContext.RunParticipatingCurrentSessionAsync(_fs, async () =>
        {
        var sessionGeneration = await CaptureCurrentSessionGenerationAsync();
        var manifest = await LoadPendingTurnSnapshotManifestAsync();
        var snapshotContext = await LoadValidatedPendingTurnSnapshotContextAsync(manifest);
        var rollbackSnapshot = BuildValidatedRollbackSnapshot(snapshotContext);
        PublishAgentConsoleGmWaitingSnapshot(
            PlayerSafeWaitingTitle,
            PlayerSafeWaitingText);
        if (await WaitForTerminalSignalAsync() == TerminalSignalWaitOutcome.Cancelled)
        {
            if (await TryHoldPublishedMortalBeforeDestructiveWaitOutcomeAsync(snapshotContext, "wait cancellation")) return false;
            AnsiConsole.MarkupLine($"[yellow]{_loc.T("turn_cancelled")}[/]");
            _fs.AllowBrowserOriginalCleanup();
            _fs.DeleteFile("input/turn_request.json");
            _fs.DeleteFile("ready/turn_complete.json");
            _fs.DeleteFile("ready/turn_error.json");
            if (HasRollbackCapability(rollbackSnapshot))
            {
                await RestorePreTurnBackup(rollbackSnapshot!);
                CleanupBackup(rollbackSnapshot!);
                AnsiConsole.MarkupLine("[dim]Переходный ход отменён. Мир вернулся к состоянию до этого действия; позднее завершение событий останется отложенным.[/]");
            }
            else
            {
                AnsiConsole.MarkupLine("[dim]Переходный ход отменён. В этом режиме прежнее состояние нельзя вернуть автоматически; позднее завершение событий останется отложенным.[/]");
            }
            return false;
        }

        var terminalSignals = await CaptureBoundTerminalSignalSnapshotAsync();
        await InvokeSessionFinalizationCheckpointAsync(
            SessionFinalizationCheckpoint.TerminalSignalSnapshotCapturedBeforeResolution);
        var terminalOutcome = await ResolveFinalActiveTerminalOutcomeAsync(
            snapshotContext,
            rollbackSnapshot,
            terminalSignals);
        if (terminalOutcome.Kind == "failure")
            return false;

        if (terminalOutcome.Kind == "error")
        {
            ShowTurnErrorMessage(terminalSignals.ErrorJson);
            _fs.AllowBrowserOriginalCleanup();
            _fs.DeleteFile("input/turn_request.json");
            _fs.DeleteFile("ready/turn_error.json");

            if (HasRollbackCapability(rollbackSnapshot))
            {
                await RestorePreTurnBackup(rollbackSnapshot!);
                CleanupBackup(rollbackSnapshot!);
                AnsiConsole.MarkupLine("[yellow]↩ Переходный ход не был принят. Мир вернулся к последнему устойчивому состоянию.[/]");
            }

            await CleanupPendingTurnSnapshotAsync();
            return false;
        }

        _audioService.PlayCue(AudioCue.TurnReady);

        return true;
        });
    }

    /// <summary>
    /// Restores the rejected turn's authenticated original state and reports whether restoration completed.
    /// </summary>
    /// <param name="rollbackSnapshot">
    /// Validated original backups; a missing or empty snapshot cannot authorize restoration.
    /// </param>
    /// <param name="playerMessage">
    /// Optional nonempty message displayed after successful restoration.
    /// </param>
    /// <returns>
    /// <see langword="true"/> after restoration and backup cleanup; <see langword="false"/> when authority is absent or restoration fails.
    /// </returns>
    private async Task<bool> RollbackRejectedAcceptedTurnAsync(RollbackSnapshot? rollbackSnapshot, string playerMessage)
    {
        if (!HasRollbackCapability(rollbackSnapshot))
            return false;

        try
        {
            await RestorePreTurnBackup(rollbackSnapshot!);
            CleanupBackup(rollbackSnapshot!);
            if (!string.IsNullOrWhiteSpace(playerMessage))
                AnsiConsole.MarkupLine(playerMessage);
            return true;
        }
        catch (SessionReplacedException)
        {
            throw;
        }
        catch (CoordinatedStatePublicationUncertainException)
        {
            _inGame = false;
            throw;
        }
        catch (Exception exception)
        {
            _inGame = false;
            _logger.LogError(
                exception,
                "Rejected accepted-turn rollback failed; evidence is retained and the session remains stopped.");
            try
            {
                await RunBestEffortFailClosedBookkeepingAsync(
                    "write the rejected accepted-turn rollback failure diagnostic",
                    async () =>
                    {
                        var sessionGeneration = await CaptureCurrentSessionGenerationAsync();
                        var report = new
                        {
                            detectedAtUtc = DateTime.UtcNow.ToString("o"),
                            reason = "Rejected accepted-turn rollback failed; evidence was retained.",
                            exceptionType = exception.GetType().FullName,
                            message = exception.Message,
                            details = exception.ToString()
                        };
                        await WriteValidationRepairFileForSessionAsync(
                            ValidationDiagnosticFailureReportPath,
                            JsonSerializer.Serialize(report, JsonOpts),
                            sessionGeneration);
                    });
            }
            catch (CoordinatedStatePublicationUncertainException uncertainty)
            {
                uncertainty.Data["RejectedAcceptedTurnRollbackFailure"] = exception;
                throw;
            }
            AnsiConsole.MarkupLine(
                "[yellow]⚠ Изменения мира не были приняты. Мир не удалось вернуть к устойчивой точке; продолжение остановлено.[/]");
            return false;
        }
    }

    private async Task ApplyPendingShiningBlessingRuntimeEffectsAsync(ValidatedPendingTurnSnapshotContext? snapshotContext)
    {
        try
        {
            var refreshedManifest = await LoadPendingTurnSnapshotManifestAsync();
            var refreshedSnapshotContext = await LoadValidatedPendingTurnSnapshotContextAsync(refreshedManifest)
                                          ?? snapshotContext;
            var result = await ShiningBlessingEffectState.ApplyAcceptedTurnRuntimeEffectsAsync(
                _fs,
                _gameLoop.TurnNumber,
                ReadPreTurnSnapshotFile(refreshedSnapshotContext, ShiningAbodeState.StatePath),
                ReadPreTurnSnapshotFile(refreshedSnapshotContext, "game_state/npcs/npc_core.json"),
                ReadPreTurnSnapshotFile(refreshedSnapshotContext, "game_state/world/world_events.json"),
                ReadPreTurnSnapshotFile(refreshedSnapshotContext, "game_state/npcs/npc_relationships.json"),
                ReadPreTurnSnapshotFile(refreshedSnapshotContext, "game_state/factions/faction_core.json"));
            if (!result.Success)
            {
                _logger.LogWarning("Не удалось обработать pendingShiningBlessingEffects после accepted turn: {ErrorMessage}", result.ErrorMessage);
                return;
            }

            if (!result.StateChanged)
                return;

            await RefreshRuntimeStateAsync();
            if (result.SummaryLines.Count > 0)
            {
                AnsiConsole.MarkupLine("[gold1]✨ Shining blessing runtime effects:[/]");
                foreach (var line in result.SummaryLines)
                    AnsiConsole.MarkupLine($"  [gold1]•[/] {Markup.Escape(line)}");
                AnsiConsole.WriteLine();
            }
        }
        catch (Exception ex) when (ex is not CoordinatedStatePublicationUncertainException)
        {
            _logger.LogWarning(ex, "Не удалось применить mortal-life consumers для pendingShiningBlessingEffects");
        }
    }

    private string? ReadPreTurnSnapshotFile(ValidatedPendingTurnSnapshotContext? snapshotContext, string relativePath)
    {
        if (snapshotContext?.Payload?.Files == null ||
            !snapshotContext.Payload.Files.TryGetValue(relativePath, out var snapshotPath) ||
            string.IsNullOrWhiteSpace(snapshotPath))
        {
            return null;
        }

        return ReadRelativeTextFromWorkspace(snapshotPath);
    }

    /// <summary>Runs the existing console terminal-signal waiter and joins its owned tasks before returning or propagating failure.</summary>
    /// <returns>The original wait outcome, not evidence of validated turn acceptance or publication authority.</returns>
    internal Task<TerminalSignalWaitOutcome> WaitForTerminalSignalAsync() =>
        WaitForTerminalSignalWithParticipationAsync(null);

    private async Task<TerminalSignalWaitOutcome> WaitForTerminalSignalWithParticipationAsync(
        PendingPlayerActionService.Staged? browserStaged)
    {
        using var cts = new CancellationTokenSource();
        var startTime = DateTime.UtcNow;
        var terminalTimeoutSeconds = await InspectOriginalBrowserWaitAsync(browserStaged, async () =>
        {
            var timeout = await ResolveTerminalSignalTimeoutSecondsAsync();
            await InvokeSessionFinalizationCheckpointAsync(SessionFinalizationCheckpoint.TerminalWaitStarted);
            return timeout;
        });
        var nextRuntimeHealthCheckAt = startTime.AddSeconds(15);

        var waitTask = Task.Run(async () =>
        {
            var browserIdleDelaySeconds = 1;
            var effectiveTimeoutSeconds = terminalTimeoutSeconds ?? ConfiguredTerminalSignalTimeoutSeconds();
            while (!cts.Token.IsCancellationRequested)
            {
                var inspectionOutcome = await InspectOriginalBrowserWaitAsync<TerminalSignalWaitOutcome?>(browserStaged, async () =>
                {
                    await using (var signalInspectionLease = await _fs.AcquireCanonicalWriteLeaseAsync())
                    {
                        await InvokeSessionFinalizationCheckpointAsync(
                            SessionFinalizationCheckpoint.TerminalSignalInspectionLeaseAcquired);
                        if (_fs.FileExists(signalInspectionLease, "ready/turn_complete.json") ||
                            _fs.FileExists(signalInspectionLease, "ready/turn_error.json"))
                        {
                            return TerminalSignalWaitOutcome.Completed;
                        }
                    }

                    // A busy hint is not a missing hint; reconsider it on a later tick.
                    // Ready remains authoritative and is checked before either status poll.
                    terminalTimeoutSeconds ??= await ResolveTerminalSignalTimeoutSecondsAsync();
                    effectiveTimeoutSeconds = terminalTimeoutSeconds ?? ConfiguredTerminalSignalTimeoutSeconds();
                    var now = DateTime.UtcNow;
                    var elapsedSeconds = (int)(now - startTime).TotalSeconds;
                    if (elapsedSeconds >= effectiveTimeoutSeconds)
                    {
                        var errorMessage =
                            $"Мастер не ответил за {effectiveTimeoutSeconds} секунд. Действие будет отменено; проверьте GM daemon/bridge и повторите ход.";
                        if (await TryWriteHarnessTerminalErrorAsync(GmTerminalWaitTimeoutHarnessSource, errorMessage))
                            return TerminalSignalWaitOutcome.Completed;

                        return TerminalSignalWaitOutcome.Cancelled;
                    }

                    if (now >= nextRuntimeHealthCheckAt)
                    {
                        nextRuntimeHealthCheckAt = now.AddSeconds(5);
                        var unavailableReason = await DetectUnavailableGmRuntimeAsync();
                        if (!string.IsNullOrWhiteSpace(unavailableReason))
                        {
                            var errorMessage =
                                $"Мастер недоступен: {unavailableReason} Действие будет отменено; перезапустите GM daemon/bridge и повторите ход.";
                            if (await TryWriteHarnessTerminalErrorAsync(GmRuntimeUnavailableHarnessSource, errorMessage))
                                return TerminalSignalWaitOutcome.Completed;

                            return TerminalSignalWaitOutcome.Cancelled;
                        }
                    }

                    return null;
                });
                if (inspectionOutcome.HasValue) return inspectionOutcome.Value;

                if (browserStaged == null)
                {
                    await Task.Delay(500, cts.Token);
                    continue;
                }

                // A browser poll owns and closes a full original signed scope.
                // Pace only successful idle observations, after that close, so
                // the GM/writer gets a useful opening. Physical contention,
                // Ready priority, configured deadlines and cancellation remain
                // the responsibility of the unchanged original inspection.
                var delay = BrowserOriginalIdleInspectionDelay(browserIdleDelaySeconds,
                    DateTime.UtcNow, startTime, nextRuntimeHealthCheckAt, effectiveTimeoutSeconds);
                browserIdleDelaySeconds = Math.Min(4, browserIdleDelaySeconds * 2);
                cts.Token.ThrowIfCancellationRequested();
                if (delay > TimeSpan.Zero) await Task.Delay(delay, cts.Token);
            }

            return TerminalSignalWaitOutcome.Cancelled;
        }, cts.Token);

        Task? keyTask = null;
        Exception? presentationFailure = null;
        Exception? waitFailure = null;
        Exception? keyFailure = null;
        TerminalSignalWaitOutcome? terminalResult = null;
        var escapeRequested = false;
        try
        {
            await AnsiConsole.Status()
                .Spinner(Spinner.Known.Dots12)
                .SpinnerStyle(Style.Parse("cyan"))
                .StartAsync(_loc.T("thinking"), async ctx =>
                {
                    keyTask = Task.Run(() =>
                    {
                        while (!cts.Token.IsCancellationRequested)
                        {
                            if (_inputSource.KeyAvailable)
                            {
                                var key = _inputSource.ReadKey(intercept: true);
                                if (key.Key == ConsoleKey.Escape)
                                {
                                    escapeRequested = true;
                                    cts.Cancel();
                                    return;
                                }
                            }

                            Thread.Sleep(100);
                        }
                    });

                    while (!waitTask.IsCompleted && !cts.IsCancellationRequested)
                    {
                        var elapsed = (int)(DateTime.UtcNow - startTime).TotalSeconds;
                        if (elapsed < 15)
                            ctx.Status($"[cyan]{_loc.T("thinking")}[/]");
                        else if (elapsed < 120)
                            ctx.Status($"[yellow]⏳ Мир продолжает складывать последствия... ({elapsed}с) (Escape = отменить)[/]");
                        else
                            ctx.Status($"[yellow]⏳ Мир ещё не завершил ход... ({elapsed / 60}мин {elapsed % 60}с) (Escape = отменить)[/]");

                        await Task.Delay(1000);
                    }

                    try
                    {
                        return await waitTask;
                    }
                    catch (OperationCanceledException)
                    {
                        return TerminalSignalWaitOutcome.Cancelled;
                    }
                });

        }
        catch (Exception failure)
        {
            presentationFailure = failure;
        }
        finally
        {
            if (!cts.IsCancellationRequested)
                cts.Cancel();

            // A renderer failure can bypass the delegate's await. Both original
            // tasks still belong to this scope, including a synchronous key read.
            // Cancellation requests settlement; it does not establish settlement.
            try { terminalResult = await waitTask; }
            catch (OperationCanceledException) when (cts.IsCancellationRequested)
            { terminalResult = TerminalSignalWaitOutcome.Cancelled; }
            catch (Exception failure) { waitFailure = failure; }
            try { if (keyTask != null) await keyTask; }
            catch (Exception failure) { keyFailure = failure; }
        }

        var uncertainty = waitFailure as CoordinatedStatePublicationUncertainException
            ?? presentationFailure as CoordinatedStatePublicationUncertainException
            ?? keyFailure as CoordinatedStatePublicationUncertainException;
        if (uncertainty != null)
        {
            RetainSecondaryFailure(uncertainty, "TerminalWaitTaskFailure", waitFailure);
            RetainSecondaryFailure(uncertainty, "TerminalWaitPresentationFailure", presentationFailure);
            RetainSecondaryFailure(uncertainty, "TerminalWaitKeyFailure", keyFailure);
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(uncertainty).Throw();
        }

        // Only the original waiter establishes Completed. Cleanup cancellation
        // and an observed ordinary key/renderer failure cannot reverse that fact.
        if (terminalResult == TerminalSignalWaitOutcome.Completed)
            return escapeRequested ? TerminalSignalWaitOutcome.Cancelled : TerminalSignalWaitOutcome.Completed;

        var originalFailure = presentationFailure ?? waitFailure;
        if (originalFailure != null)
        {
            RetainSecondaryFailure(originalFailure, "TerminalWaitTaskFailure", waitFailure);
            RetainSecondaryFailure(originalFailure, "TerminalWaitKeyFailure", keyFailure);
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(originalFailure).Throw();
        }
        return TerminalSignalWaitOutcome.Cancelled;

        static void RetainSecondaryFailure(Exception original, string key, Exception? secondary)
        {
            if (secondary != null && !ReferenceEquals(original, secondary)) original.Data[key] = secondary;
        }
    }

    private async Task<TerminalSignalSnapshot> CaptureBoundTerminalSignalSnapshotAsync()
    {
        if (_sessionFinalizationHooks?.BeforeBoundTerminalSignalCaptureAsync is { } beforeCapture)
            await _fs.InvokeRecoveryValidationCallbackAsync(beforeCapture);
        await using var signalInspectionLease = await _fs.AcquireCanonicalWriteLeaseAsync();
        return new TerminalSignalSnapshot(
            await _fs.ReadFileAsync(signalInspectionLease, "ready/turn_complete.json"),
            await _fs.ReadFileAsync(signalInspectionLease, "ready/turn_error.json"));
    }

    internal static TimeSpan BrowserOriginalIdleInspectionDelay(int nominalSeconds,
        DateTime now, DateTime startedAt, DateTime nextRuntimeHealthCheckAt, int effectiveTimeoutSeconds)
    {
        // Do not make a scheduling decision establish a terminal outcome.
        // If a deadline became due during closing, the next original poll
        // immediately inspects Ready first, then existing timeout/health rules.
        var nominal = TimeSpan.FromSeconds(Math.Clamp(nominalSeconds, 1, 4));
        var healthRemaining = nextRuntimeHealthCheckAt - now;
        var terminalRemaining = TimeSpan.FromSeconds(effectiveTimeoutSeconds) - (now - startedAt);
        var delay = nominal < healthRemaining ? nominal : healthRemaining;
        if (terminalRemaining < delay) delay = terminalRemaining;
        return delay > TimeSpan.Zero ? delay : TimeSpan.Zero;
    }

    private int ConfiguredTerminalSignalTimeoutSeconds() =>
        Math.Max(15, _stateManager.Settings.GmTimeoutSeconds);

    internal async Task<int?> ResolveTerminalSignalTimeoutSecondsAsync()
    {
        var status = await _fs.PollDiagnosticStatusAsync(GmDaemonStatusPath);
        if (status.Busy) return null;
        var configuredTimeoutSeconds = ConfiguredTerminalSignalTimeoutSeconds();
        var daemonTimeoutSeconds = TryReadActiveDaemonTurnTimeoutSeconds(status.Content);

        if (daemonTimeoutSeconds is int activeDaemonTimeoutSeconds && activeDaemonTimeoutSeconds > 0)
            return Math.Max(configuredTimeoutSeconds, activeDaemonTimeoutSeconds + GmDaemonTerminalTimeoutGraceSeconds);

        if (daemonTimeoutSeconds is int activeDaemonDisabledTimeoutSeconds && activeDaemonDisabledTimeoutSeconds <= 0)
            return Math.Max(configuredTimeoutSeconds, GmDisabledDaemonTimeoutClientFloorSeconds);

        return configuredTimeoutSeconds;
    }

    private static int? TryReadActiveDaemonTurnTimeoutSeconds(string? statusJson)
    {
        if (string.IsNullOrWhiteSpace(statusJson))
            return null;

        try
        {
            using var document = JsonDocument.Parse(statusJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return null;

            if (TryGetHarnessJsonString(document.RootElement, "status", out var statusValue) &&
                IsTerminalRuntimeStatus(statusValue))
            {
                return null;
            }

            if (!TryGetHarnessJsonInt(document.RootElement, "pid", out var daemonProcessId) ||
                daemonProcessId <= 0 ||
                !IsProcessAlive(daemonProcessId))
            {
                return null;
            }

            return TryGetHarnessJsonInt(document.RootElement, "turnTimeoutSeconds", out var daemonTimeoutSeconds)
                ? daemonTimeoutSeconds
                : null;
        }
        catch
        {
            return null;
        }
    }

    private async Task<string?> DetectUnavailableGmRuntimeAsync()
    {
        var daemonProblem = await DetectUnavailableRuntimeProcessAsync(
            GmDaemonStatusPath,
            "pid",
            "GM daemon");
        if (!string.IsNullOrWhiteSpace(daemonProblem))
            return daemonProblem;

        if (!IsConPtyBridgeRuntimeExpected())
            return null;

        return await DetectUnavailableRuntimeProcessAsync(
            GmBridgeStatusPath,
            "helperPid",
            "GM bridge");
    }

    private bool IsConPtyBridgeRuntimeExpected() =>
        _stateManager.Settings.UsesOwnedGmBridge;

    private async Task<string?> DetectUnavailableRuntimeProcessAsync(
        string statusPath,
        string pidPropertyName,
        string displayName)
    {
        var status = await _fs.PollDiagnosticStatusAsync(statusPath);
        var statusJson = status.Content;
        if (statusJson == null) return null;
        if (string.IsNullOrWhiteSpace(statusJson))
            return $"{displayName} status file is empty ({statusPath}).";

        try
        {
            using var document = JsonDocument.Parse(statusJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return $"{displayName} status file is malformed ({statusPath}).";

            if (TryGetHarnessJsonString(document.RootElement, "status", out var statusValue) ||
                TryGetHarnessJsonString(document.RootElement, "state", out statusValue))
            {
                if (IsTerminalRuntimeStatus(statusValue))
                    return $"{displayName} reports {statusValue} in {statusPath}.";
            }

            if (!TryGetHarnessJsonInt(document.RootElement, pidPropertyName, out var processId))
                return null;

            if (processId <= 0 || !IsProcessAlive(processId))
                return $"{displayName} status in {statusPath} points to a dead pid {processId}.";

            return null;
        }
        catch (Exception ex)
        {
            return $"{displayName} status file is unreadable ({statusPath}): {ex.Message}";
        }
    }

    private static bool IsTerminalRuntimeStatus(string? statusValue)
    {
        if (string.IsNullOrWhiteSpace(statusValue))
            return false;

        return statusValue.Equals("failed", StringComparison.OrdinalIgnoreCase) ||
               statusValue.Equals("fatal", StringComparison.OrdinalIgnoreCase) ||
               statusValue.Equals("stopped", StringComparison.OrdinalIgnoreCase) ||
               statusValue.Equals("exited", StringComparison.OrdinalIgnoreCase) ||
               statusValue.Equals("crashed", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsProcessAlive(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return !process.HasExited;
        }
        catch
        {
            return false;
        }
    }

    private async Task<bool> TryWriteHarnessTerminalErrorAsync(string harnessSource, string errorMessage)
    {
        if (_fs.FileExists("ready/turn_complete.json") || _fs.FileExists("ready/turn_error.json"))
            return true;

        var requestJson = await _fs.ReadFileAsync("input/turn_request.json");
        if (string.IsNullOrWhiteSpace(requestJson))
            return false;

        try
        {
            using var requestDocument = JsonDocument.Parse(requestJson);
            if (requestDocument.RootElement.ValueKind != JsonValueKind.Object ||
                !TryGetHarnessJsonString(requestDocument.RootElement, "sessionId", out var sessionId) ||
                !TryGetHarnessJsonString(requestDocument.RootElement, "requestId", out var requestId) ||
                !TryGetHarnessJsonInt(requestDocument.RootElement, "turnNumber", out var turnNumber) ||
                string.IsNullOrWhiteSpace(sessionId) ||
                string.IsNullOrWhiteSpace(requestId))
            {
                return false;
            }

            var signal = new
            {
                sessionId,
                requestId,
                turnNumber,
                timestamp = DateTimeOffset.UtcNow.ToString("O"),
                status = "error",
                harnessSource,
                error = errorMessage
            };
            await _fs.WriteFileAtomicAsync("ready/turn_error.json", JsonSerializer.Serialize(signal, JsonOpts));
            _logger.LogWarning(
                "Published harness terminal error for turn {TurnNumber}: {HarnessSource}. {ErrorMessage}",
                turnNumber,
                harnessSource,
                errorMessage);
            return true;
        }
        catch (Exception ex) when (ex is not CoordinatedStatePublicationUncertainException)
        {
            _logger.LogWarning(ex, "Failed to publish harness terminal error {HarnessSource}.", harnessSource);
            return false;
        }
    }

    private static bool TryGetHarnessJsonString(JsonElement root, string propertyName, out string value)
    {
        value = string.Empty;
        if (!TryGetHarnessJsonProperty(root, propertyName, out var property) ||
            property.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        value = property.GetString() ?? string.Empty;
        return true;
    }

    private static bool TryGetHarnessJsonInt(JsonElement root, string propertyName, out int value)
    {
        value = 0;
        if (!TryGetHarnessJsonProperty(root, propertyName, out var property))
            return false;

        if (property.ValueKind == JsonValueKind.Number && property.TryGetInt32(out value))
            return true;

        if (property.ValueKind == JsonValueKind.String &&
            int.TryParse(property.GetString(), out value))
        {
            return true;
        }

        value = 0;
        return false;
    }

    private static bool TryGetHarnessJsonProperty(JsonElement root, string propertyName, out JsonElement value)
    {
        foreach (var property in root.EnumerateObject())
        {
            if (string.Equals(property.Name, propertyName, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    // ═══════════════════════════════════════════════
    // GAME LOOP
    // ═══════════════════════════════════════════════

    /// <summary>
    /// Processes late terminal evidence and idle transitions through the current participating session owner.
    /// </summary>
    /// <returns>
    /// Whether the pass reports handled or held work, including a staged idle wait.
    /// A false result can also follow verified joint completion; neither value alone proves cleanup success.
    /// </returns>
    internal async Task<bool> ProcessLateTerminalAndIdleTransitionsForCurrentSessionAsync()
    {
        var stagedIdle = false;
        var handled = await SessionOperationContext.RunParticipatingCurrentSessionAsync(_fs, async () =>
        {
        var pendingBrowserState = await ClassifyBrowserRecoveryAsync();
        PendingPlayerActionService.Staged? lateBrowserStaged = null;
        PendingPlayerActionService.StoryProof? lateBrowserStory = null;
        if (pendingBrowserState?.Phase == "staged" && !HasTerminalReadySignal())
        {
            stagedIdle = true;
            return true;
        }
#if DEBUG
        using var diagnosticLateWindow = pendingBrowserState?.Phase == "staged"
            ? _fs.BrowserDiagnosticLateWindow("unbound", pendingBrowserState.Binding.ActionId, pendingBrowserState.Binding.Generation) : null;
        try
        {
#endif
        using var browserOriginalScope = pendingBrowserState?.Phase == "staged"
            ? _fs.BeginBrowserOriginalOperation(pendingBrowserState.Binding, PendingPlayerActionService.ReadStaged(pendingBrowserState)) : null;
#if DEBUG
        using var diagnosticOwner = browserOriginalScope == null ? null : _fs.BrowserDiagnosticIdentity(null,
            pendingBrowserState!.Binding.ActionId, pendingBrowserState.Binding.Generation, browserOriginalScope.Condition.ActiveIdentity);
        using var diagnosticCaller = browserOriginalScope == null ? null : _fs.BrowserDiagnosticLogical(null, "browser-late-terminal-finalization");
        if (browserOriginalScope != null) _fs.BrowserDiagnosticMark("processing-owner");
#endif
        var sessionGeneration = await CaptureCurrentSessionGenerationAsync();
            await InvokeSessionFinalizationCheckpointAsync(
                SessionFinalizationCheckpoint.LateTerminalAndIdleOperationBound);

            // Pick up late responses (agent finished after cancel/timeout, or response from previous turn).
            var manifest = await LoadPendingTurnSnapshotManifestAsync();
            var snapshotContext = await LoadValidatedPendingTurnSnapshotContextAsync(
                manifest,
                requireCurrentContext: false);
#if DEBUG
            using var diagnosticRequest = browserOriginalScope == null ? null : _fs.BrowserDiagnosticIdentity(snapshotContext?.RequestId, null, null, null);
#endif
            var rollbackSnapshot = BuildValidatedRollbackSnapshot(snapshotContext);
            var terminalSignals = await CaptureBoundTerminalSignalSnapshotAsync();
            var completionSignal = ParseReadySignalMetadata(
                terminalSignals.CompletionJson,
                "ready/turn_complete.json");
            var errorSignal = ParseReadySignalMetadata(
                terminalSignals.ErrorJson,
                "ready/turn_error.json");
            if (pendingBrowserState?.Phase == "staged")
            {
                var signal = completionSignal ?? errorSignal;
                if (snapshotContext == null || signal == null ||
                    signal.RequestId != snapshotContext.RequestId || signal.SessionId != snapshotContext.SessionId ||
                    signal.TurnNumber != snapshotContext.TurnNumber)
                    throw new InvalidOperationException(BrowserRecoveryMessage);
                lateBrowserStaged = await ClaimBrowserTerminalAsync(PendingPlayerActionService.ReadStaged(pendingBrowserState));
                if (!HasOriginalBrowserTerminalProvenance(lateBrowserStaged, terminalSignals))
                {
                    StopBrowserTerminalRecovery();
                    return true;
                }
            }
            if (snapshotContext is null && pendingBrowserState is null &&
                await TryHoldMortalJointWithoutValidatedOriginalAsync())
                return true;

            // The physical joint owner is examined before legacy signal/turn
            // mismatch handling can discard its original or restore mechanics.
            if (lateBrowserStaged == null && await TryReconcileMortalJointStoryTurnAsync(
                "late joint completion", snapshotContext) is { } jointCompletion)
                return jointCompletion == MortalJointStoryTurnDisposition.HeldBlocked;

            var concurrentResolution = await ResolveConcurrentActiveTerminalSignalsAsync(
                terminalSignals,
                completionSignal,
                errorSignal,
                snapshotContext,
                rollbackSnapshot);
            if (concurrentResolution.Failed)
                return true;

            if (concurrentResolution.UseError)
            {
                var signal = errorSignal;
                if (await DiscardMismatchedReadySignalAsync("late turn_error", signal, snapshotContext))
                    return true;

                var signalTurn = signal?.TurnNumber;
                var expectedTurn = _gameLoop.TurnNumber + 1;
                if (signalTurn.HasValue && signalTurn.Value != expectedTurn)
                {
                    _logger.LogWarning(
                        "Игнорируется late error для хода {Turn}, ожидался ход {ExpectedTurn}",
                        signalTurn.Value,
                        expectedTurn);
                    _fs.DeleteFile("ready/turn_error.json");
                    ClearTransientOutputFiles();
                    await CleanupPendingTurnSnapshotAsync();
                    return true;
                }

                if (signal != null &&
                    snapshotContext != null &&
                    HasValidTerminalSignalContract("turn_error", signal))
                {
                    var recoveredSignal = await TryRecoverGmOutputWithoutTerminalSignalAsync(
                        signal,
                        snapshotContext);
                    if (recoveredSignal != null)
                        return true;
                }

                ShowTurnErrorMessage(terminalSignals.ErrorJson);
                if (HasRollbackCapability(rollbackSnapshot))
                {
                    await RestorePreTurnBackup(rollbackSnapshot!);
                    CleanupBackup(rollbackSnapshot!);
                    AnsiConsole.MarkupLine(
                        "[yellow]↩ Поздний сигнал ошибки GM восстановил последнюю стабильную версию состояния.[/]");
                }

                _fs.DeleteFile("ready/turn_error.json");
                await CleanupPendingTurnSnapshotAsync();
                return true;
            }

            if (concurrentResolution.UseCompletion)
            {
                var signal = completionSignal;
                if (await DiscardMismatchedReadySignalAsync("late turn_complete", signal, snapshotContext))
                    return true;

                var signalTurn = signal?.TurnNumber;
                var expectedTurn = _gameLoop.TurnNumber + 1;
                if (signalTurn.HasValue && signalTurn.Value != expectedTurn)
                {
                    _logger.LogWarning(
                        "Игнорируется late response для хода {Turn}, ожидался ход {ExpectedTurn}",
                        signalTurn.Value,
                        expectedTurn);
                    _fs.DeleteFile("ready/turn_complete.json");
                    ClearTransientOutputFiles();
                    await CleanupPendingTurnSnapshotAsync();
                    return true;
                }

                var acceptedLateResponse = false;
                OrdinaryAuditPresentation? reviewedPresentation = null;
                OrdinaryHeldFinalizedPresentation? reviewedHeldPresentation = null;
                var validationDisposition =
                    await ValidateAcceptedTurnOutcomeWithPresentationAsync(
                        "late response GM",
                        snapshotContext,
                        rollbackSnapshot,
                        signalTurn ?? expectedTurn,
                        snapshotContext?.ProgressionControl,
                        presentation => reviewedPresentation = presentation,
                        presentation => reviewedHeldPresentation = presentation);
                if (validationDisposition == AcceptedTurnValidationDisposition.MortalJointRepairCompletionReady)
                {
                    if (lateBrowserStaged == null && await TryReconcileMortalJointStoryTurnAsync(
                        "newly published late joint completion", snapshotContext) is { } newlyPublishedJointCompletion)
                        return newlyPublishedJointCompletion == MortalJointStoryTurnDisposition.HeldBlocked;
                    PreserveAcceptedTurnForTreatmentPublicationRetry(AcceptedTurnValidationDisposition.MortalJointRepairPublicationHeldBlocked);
                    return true;
                }
                if (PreserveAcceptedTurnForTreatmentPublicationRetry(
                        validationDisposition))
                {
                    return true;
                }
                if (validationDisposition ==
                    AcceptedTurnValidationDisposition.Accepted)
                {
                    GameResponse? lateResponse = null;
                    var lateAction = snapshotContext?.PlayerAction ?? string.Empty;
                    var repairedAfterResponse = false;
                    var materialized = false;
                    if (reviewedHeldPresentation is not null)
                        (materialized, lateResponse) = await TryValidateFinalizedOrdinaryHeldPresentationAsync(reviewedHeldPresentation,
                            SessionFinalizationCheckpoint.LateOutcomeValidatedBeforeMaterialization);
                    else
                    {
                        await InvokeSessionFinalizationCheckpointAsync(SessionFinalizationCheckpoint.LateOutcomeValidatedBeforeMaterialization);
                        if (await IsOrdinaryAuditPresentationCurrentAsync(reviewedPresentation))
                        {
                            lateResponse = await BuildGameResponseFromFiles();
                            if (lateResponse == null || string.IsNullOrEmpty(lateResponse.Response))
                                _logger.LogWarning("Accepted late-turn narrative is empty.");
                            _pendingImagePrompt = null;
                            CleanupAfterAcceptedChaosSeaMarkerTurn(snapshotContext?.PlayerAction);
                            await _pendingTurnState.RotateAfterAcceptedTurnAsync();
                            await NormalizeRuntimeUiArtifactsAsync();
                            materialized = await ValidatePostAcceptedMaterializedStateWithRepairLoopAsync(rollbackSnapshot,
                                onRepairStarted: () => repairedAfterResponse = true);
                        }
                    }
                    var (presentationAccepted, refreshBirthAfterRepair) = await PrepareFinalAcceptedAuditPresentationAsync(
                        materialized, reviewedPresentation, reviewedHeldPresentation, lateResponse, repairedAfterResponse, snapshotContext?.ProgressionControl);
                    if (!presentationAccepted)
                    {
                        if (reviewedHeldPresentation is not null)
                        {
                            PreserveAcceptedTurnForTreatmentPublicationRetry(AcceptedTurnValidationDisposition.MortalCompletedPublicationHeldBlocked);
                            return true;
                        }
                        _fs.DeleteFile("ready/turn_complete.json");
                        if (!await RollbackRejectedAcceptedTurnAsync(
                                rollbackSnapshot,
                                "[yellow]↩ Изменения мира не были приняты; состояние до хода восстановлено.[/]"))
                            return true;
                        await CleanupCorrelatedRejectedTurnRequestAsync(snapshotContext);
                        await CleanupPendingTurnSnapshotAsync();
                        return true;
                    }

                    StoryService.AcceptedStoryAppend? lateStoryAppend = null;
                    if (reviewedHeldPresentation is not null)
                    {
                        bool committed;
                        if (lateBrowserStaged is not null)
                        {
                            lateBrowserStory = await TryAppendFinalizedOrdinaryHeldBrowserStoryAsync(reviewedHeldPresentation,
                                lateBrowserStaged, lateAction, lateResponse);
                            committed = lateBrowserStory is not null;
                            lateStoryAppend = lateBrowserStory?.QteStoryAppend;
                        }
                        else committed = await TryAppendFinalizedOrdinaryHeldConsoleStoryAsync(reviewedHeldPresentation, lateAction, lateResponse);
                        if (!committed)
                        {
                            PreserveAcceptedTurnForTreatmentPublicationRetry(AcceptedTurnValidationDisposition.MortalCompletedPublicationHeldBlocked);
                            return true;
                        }
                        _lastResponse = lateResponse;
                        _pendingImagePrompt = null;
                        _gameLoop.IncrementTurn();
                        if (!await CompleteOrdinaryHeldAcceptedUiAsync(lateAction))
                        {
                            PreserveAcceptedTurnForTreatmentPublicationRetry(AcceptedTurnValidationDisposition.MortalCompletedPublicationHeldBlocked);
                            return true;
                        }
                    }
                    else
                    {
                        await ApplyAcceptedMortalBirthConfirmationsAsync(lateResponse, snapshotContext, refreshBirthAfterRepair);
                        _lastResponse = lateResponse;
                        _gameLoop.IncrementTurn();
                        var state = _stateManager.CurrentState;
                        var lateStoryRefs = await ExtractStoryEntityRefsAsync(lateAction);
                        if (lateBrowserStaged != null)
                        {
                            lateBrowserStory = await AppendBrowserStoryAsync(lateBrowserStaged, lateResponse, state.CurrentLocation, lateStoryRefs);
                            lateStoryAppend = lateBrowserStory.QteStoryAppend;
                        }
                        else
                            lateStoryAppend = await _storyService.AppendAcceptedQteSourceTurnAsync(
                                _gameLoop.TurnNumber, state.CurrentRealm ?? "Chaos Sea", state.Incarnation,
                                lateAction, lateResponse?.Response, state.CurrentLocation, lateStoryRefs);
                    }
#if DEBUG
                    if (lateBrowserStaged != null) _fs.BrowserDiagnosticMark("story-published");
#endif

                    await ProcessMortalProgressionAfterAcceptedTurnAsync();
#if DEBUG
                    if (lateBrowserStaged != null) _fs.BrowserDiagnosticMark("mortal-progression-finished");
#endif
                    var browserLifeHandoff = lateBrowserStaged != null && _fs.FileExists("game_state/control/life_transitions.json");
                    if (await CheckLifeTransitions(snapshotContext))
                    {
                        acceptedLateResponse = true;
                        if (HasRollbackCapability(rollbackSnapshot))
                            CleanupBackup(rollbackSnapshot!);
                        return true;
                    }

                    if (browserLifeHandoff) return true;
#if DEBUG
                    if (lateBrowserStaged != null) _fs.BrowserDiagnosticMark("life-transition-finished");
#endif

                    var browserAscensionHandoff = lateBrowserStaged != null && _fs.FileExists("game_state/control/ascension.json");
                    await CheckAscensionTrigger();
                    if (browserAscensionHandoff) return true;
#if DEBUG
                    if (lateBrowserStaged != null) _fs.BrowserDiagnosticMark("ascension-finished");
#endif
                    if (await HasPendingMemoryLegacyAwaitingConsumptionAsync())
                        await FinalizePendingMemoryLegacyConsumptionAsync();

                    var browserQteHandoff = lateBrowserStaged != null && _fs.FileExists(QteSceneService.QteOfferPath);
                    var qteHandling = await HandleAcceptedQteOfferAsync(lateResponse, snapshotContext, lateStoryAppend);
                    if (qteHandling.AwaitingEffectResolution) return true;
                    if (lateBrowserStaged != null && (qteHandling.EarlyExit || browserQteHandoff)) return true;
#if DEBUG
                    if (lateBrowserStaged != null) _fs.BrowserDiagnosticMark("qte-finished");
#endif
                    if (!qteHandling.EarlyExit)
                    {
                        _lastResponse = qteHandling.Response;
                        _pendingImagePrompt = qteHandling.Response?.ImagePrompt;
                    }
                    else
                    {
                        await ApplyPendingShiningBlessingRuntimeEffectsAsync(snapshotContext);
                    }

                    if (IsIncarnationSourceLabel(snapshotContext?.SourceLabel))
                        await _worldDirectiveService.MaterializePendingToActiveAsync();

                    await ConsumeAfterlifeReturnProtectionIfNeededAsync(snapshotContext);
                    await ApplyPendingShiningBlessingRuntimeEffectsAsync(snapshotContext);
#if DEBUG
                    if (lateBrowserStaged != null) _fs.BrowserDiagnosticMark("return-protection-finished");
#endif

                    if (_stateManager.Settings.AutosaveIntervalTurns > 0 &&
                        _gameLoop.TurnNumber % _stateManager.Settings.AutosaveIntervalTurns == 0)
                    {
                        await AutosaveAcceptedTurnAsync(sessionGeneration, rollbackSnapshot);
                    }
#if DEBUG
                    if (lateBrowserStaged != null) _fs.BrowserDiagnosticMark("autosave-finished");
#endif

                    acceptedLateResponse = true;
                }

                if (acceptedLateResponse)
                {
                    var browserIncarnationHandoff = lateBrowserStaged != null && _fs.FileExists("game_state/control/incarnation_trigger.json");
                    if (!await CheckGmIncarnationTrigger(snapshotContext) && !browserIncarnationHandoff)
                    {
#if DEBUG
                        if (lateBrowserStaged != null) _fs.BrowserDiagnosticMark("incarnation-check-finished");
#endif
#if DEBUG
                        _fs.BrowserDiagnosticMark("accepted-artifact-cleanup-begun");
#endif
                        await CleanupAcceptedTurnTerminalArtifactsAsync();
#if DEBUG
                        if (lateBrowserStaged != null) _fs.BrowserDiagnosticMark("terminal-artifacts-finished");
#endif
                        if (lateBrowserStaged != null && lateBrowserStory != null)
                        {
                            await FinishAcceptedBrowserActionAsync(lateBrowserStaged, lateBrowserStory);
                            await ClassifyBrowserRecoveryAsync();
#if DEBUG
                            _fs.BrowserDiagnosticMark("browser-recovery-classified");
#endif
                        }
                    }
                }
                else
                {
                    _fs.DeleteFile("ready/turn_complete.json");
                    if (!await RollbackRejectedAcceptedTurnAsync(
                            rollbackSnapshot,
                            "[yellow]↩ Изменения мира не были приняты; состояние до хода восстановлено.[/]"))
                        return true;
                    await CleanupCorrelatedRejectedTurnRequestAsync(snapshotContext);
                    await CleanupPendingTurnSnapshotAsync();
                }
            }

            var resumedDeferredQte = await _qteSceneService
                .ResumeDeferredEffectResolutionAsync(_gameLoop.TurnNumber);
            if (resumedDeferredQte != null)
            {
                if (resumedDeferredQte.AwaitingEffectResolution)
                {
                    await Task.Delay(250);
                    return true;
                }
                await CleanupCompletedQteOriginalSourceAsync(resumedDeferredQte);
                _lastResponse = resumedDeferredQte.Response;
                _pendingImagePrompt = resumedDeferredQte.Response?.ImagePrompt;
                await ProcessMortalProgressionAfterAcceptedTurnAsync();
                await CheckLifeTransitions();
                await CheckAscensionTrigger();
                return true;
            }

            // Check for GM-initiated incarnation (GM sends player to Mortal World).
            await CheckAscensionTrigger();
            await CheckGmIncarnationTrigger();

            var resumedQte = await _qteSceneService.ResumeActiveSceneIfAnyAsync(_gameLoop.TurnNumber);
            if (resumedQte != null)
            {
                if (resumedQte.AwaitingEffectResolution)
                {
                    await Task.Delay(250);
                    return true;
                }
                await CleanupCompletedQteOriginalSourceAsync(resumedQte);
                _lastResponse = resumedQte.Response;
                _pendingImagePrompt = resumedQte.Response?.ImagePrompt;
                await ProcessMortalProgressionAfterAcceptedTurnAsync();
                await CheckLifeTransitions();
                await CheckAscensionTrigger();
                return true;
            }

            return false;
#if DEBUG
        }
        catch { _fs.BrowserDiagnosticMark("finalizer-failed"); throw; }
#endif
        }, beforeCurrentGeneration: lease => ValidateMortalJointGenerationBeforeBootstrapAsync(_fs, lease));
        if (stagedIdle) await Task.Delay(250);
        return handled;
    }

    /// <summary>
    /// Processes session actions and reports stopped storage continuation without promising a replay of committed work.
    /// </summary>
    /// <returns>
    /// A task completing when the player leaves the active game loop.
    /// </returns>
    private async Task EnterGameLoop()
    {
        if (_blockedLoadContinuation != null) return;
        var stagedBrowserRecovery = (await ClassifyBrowserRecoveryAsync())?.Phase == "staged";
        _inGame = true;
        await _audioService.PlayInGameMusicAsync();
        if (!stagedBrowserRecovery)
        {
            await NormalizePendingRepairArtifactsAsync();
            await NormalizePendingTerminalProtocolFailureArtifactsAsync();
        }

        // Check if there's already a correlated completion signal waiting
        if (_fs.FileExists("ready/turn_complete.json"))
        {
            if (!stagedBrowserRecovery) await RefreshRuntimeStateAsync();
        }

        while (_inGame && _blockedLoadContinuation == null)
        {
            try
            {
            if (await ProcessLateTerminalAndIdleTransitionsForCurrentSessionAsync())
                continue;

            // Detect console resize — if width changed, just re-render (loop continues)
            int? currentWidth = null;
            try
            {
                currentWidth = Console.WindowWidth;
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or PlatformNotSupportedException)
            {
                // Some console hosts cannot report window size reliably; resize detection is best-effort.
            }
            if (currentWidth is { } width)
            {
                if (_lastConsoleWidth > 0 && width != _lastConsoleWidth)
                {
                    await NormalizeRuntimeUiArtifactsAsync();
                    await RefreshRuntimeStateAsync();
                }
                _lastConsoleWidth = width;
            }

            // Render current state (preserve last response for dialogue options etc.)
            _ui.RenderGameScreen(_stateManager.CurrentState, _lastResponse, _gameLoop.TurnNumber);

            // Show scene image if pending (after game screen so it stays visible during input)
            if (!string.IsNullOrEmpty(_pendingImagePrompt))
            {
                await _imageService.ProcessSceneImagePrompt(_pendingImagePrompt);
                _pendingImagePrompt = null;
            }

            RecordGameLoopPromptObservation();

            // Get player input (with Shift+Enter for multiline)
            var input = await GetPlayerInput();

            if (string.IsNullOrWhiteSpace(input))
                continue;

            // Check for in-game menu commands
            if (input.Equals("/refresh", StringComparison.OrdinalIgnoreCase) ||
                input.Equals("/обновить", StringComparison.OrdinalIgnoreCase))
            {
                await NormalizeRuntimeUiArtifactsAsync();
                await RefreshRuntimeStateAsync();
                var refreshedResponse = MergeWithLastResponse(await BuildGameResponseFromFiles());
                if (!await ValidateCurrentGameStateOrShowErrorsAsync("ручного обновления"))
                    continue;
                _lastResponse = refreshedResponse;
                _pendingImagePrompt = null; // Don't re-trigger image on refresh
                AnsiConsole.MarkupLine("[green]✔ Состояние игры обновлено из файлов[/]");
                await Task.Delay(600);
                continue; // Re-renders on next loop iteration
            }

            if (input.Equals("/options", StringComparison.OrdinalIgnoreCase) ||
                input.Equals("/опции", StringComparison.OrdinalIgnoreCase))
            {
                var shouldContinue = await InGameOptionsMenu();
                if (!shouldContinue)
                {
                    _inGame = false;
                    continue;
                }
                continue;
            }

            // Check for incarnation command (Chaos Sea → Mortal Life)
            if ((input.Equals("/incarnate", StringComparison.OrdinalIgnoreCase) ||
                 input.Equals("/воплотиться", StringComparison.OrdinalIgnoreCase)) &&
                _stateManager.CurrentState.IsInChaosSea)
            {
                await HandleIncarnation();
                continue;
            }

            if ((input.Equals("/reenter_shining_abode", StringComparison.OrdinalIgnoreCase) ||
                 input.Equals("/вернуться_в_обитель", StringComparison.OrdinalIgnoreCase)) &&
                _stateManager.CurrentState.IsInChaosSea)
            {
                await HandleReenterShiningAbode();
                continue;
            }

            if ((input.Equals("/new_game_plus", StringComparison.OrdinalIgnoreCase) ||
                 input.Equals("/новая_игра+", StringComparison.OrdinalIgnoreCase)) &&
                _stateManager.CurrentState.IsInShiningAbode)
            {
                await HandleNewGamePlus();
                continue;
            }

            if ((input.Equals("/return_to_chaos_sea", StringComparison.OrdinalIgnoreCase) ||
                 input.Equals("/вернуться_в_море_хаоса", StringComparison.OrdinalIgnoreCase)) &&
                _stateManager.CurrentState.IsInShiningAbode)
            {
                await HandleReturnToChaosSeaFromShiningAbode();
                continue;
            }

            // Check for end of life command (Mortal Life → Chaos Sea)
            if (input.Equals("/end_of_life", StringComparison.OrdinalIgnoreCase) ||
                input.Equals("/конец_жизни", StringComparison.OrdinalIgnoreCase))
            {
                var currentRealm = _stateManager.CurrentState.CurrentRealm;
                if (RealmSemantics.IsMortalRealm(currentRealm))
                {
                    await HandleEndOfLife();
                }
                else if (!RealmSemantics.HasResolvedRealm(currentRealm))
                {
                    AnsiConsole.MarkupLine("[yellow]⚠ Нельзя завершить смертную жизнь: soul_state.currentRealm не определён.[/]");
                    AnsiConsole.MarkupLine("[dim]Восстановите game_state/meta/soul_state.json.currentRealm; клиент не будет угадывать смертный мир по отсутствию afterlife realm.[/]");
                }
                else
                {
                    AnsiConsole.MarkupLine("[yellow]⚠ Команда /end_of_life доступна только в смертной жизни.[/]");
                    AnsiConsole.MarkupLine("[dim]Текущий realm не является смертным миром.[/]");
                }
                continue;
            }

            // Check for local explorer commands
            if (_explorer.IsCommand(input))
            {
                var result = await DispatchExplorerForCurrentSessionAsync(_fs, _explorer, input);
                if (result != null)
                {
                    var inPlaceGmRequest = _explorer.ConsumePendingInPlaceGmRequest();
                    if (inPlaceGmRequest != null)
                    {
                        await ProcessInPlaceExplorerGmRequest(inPlaceGmRequest);
                        continue;
                    }

                    // If the command produced a GM action (e.g., equip/unequip), send it
                    if (result.Length > 0)
                        await ProcessPlayerTurn(result);
                    continue;
                }

                // Recognized slash prefix but unknown command
                var cmd = input.Trim().Split(' ')[0];
                AnsiConsole.MarkupLine($"[yellow]⚠️ Неизвестная команда: {GameInterface.EscapeMarkup(cmd)}[/]");
                AnsiConsole.MarkupLine("[dim]Введите /help для списка доступных команд.[/]");
                continue;
            }

            // Send to GM
            var browserAction = _selectedBrowserAction;
            _selectedBrowserAction = null;
            await ProcessPlayerTurn(input, browserAction: browserAction);

            }
            catch (SessionReplacedException ex)
            {
                _logger.LogInformation(
                    ex,
                    "Прерван старый игровой цикл после замены поколения game_session; rollback и очистка старых артефактов не выполняются.");
                await RebindRuntimeAfterSessionReplacementAsync();
            }
            catch (Exception ex)
            {
#if DEBUG
                EmitGameLoopFixtureFailure(ex);
#endif
                var effectiveFailure = ex;
                if (ex is not CoordinatedStatePublicationUncertainException)
                {
                    try
                    {
                        LogError(ex);
                    }
                    catch (CoordinatedStatePublicationUncertainException diagnosticFailure)
                    {
                        effectiveFailure = diagnosticFailure;
                    }
                }
                if (effectiveFailure is CoordinatedStatePublicationUncertainException)
                {
                    AnsiConsole.MarkupLine($"\n[red]❌ {Markup.Escape(CoordinatedStatePublicationUncertainException.PlayerMessage)}[/]");
                }
                else if (effectiveFailure is CommittedSaveContinuationException)
                {
                    AnsiConsole.MarkupLine($"\n[yellow]⚠ {Markup.Escape(CommittedSaveContinuationException.PlayerMessage)}[/]");
                }
                else
                {
                    AnsiConsole.MarkupLine("\n[red]❌ Мир не смог безопасно завершить действие. Подробности сохранены для диагностики.[/]");
                    AnsiConsole.MarkupLine("[dim]Вернитесь к последнему доступному состоянию и повторите действие позже.[/]");
                }
                AnsiConsole.MarkupLine($"[grey]{_loc.T("press_any_key")}[/]");
                RecordGameLoopErrorObservation(effectiveFailure);
                _inputSource.ReadKey(intercept: true);
            }
        }
    }

    private async Task ProcessInPlaceExplorerGmRequest(ExplorerMode.InPlacePendingGmRequest request)
    {
        await ProcessPlayerTurn(
            request.Action,
            extraSystemReminder: "Это служебное обновление витрины для локальной команды. Подготовь требуемую витрину/ассортимент по pending-контракту, без отдельной игровой сцены для игрока.",
            waitingTitle: request.WaitingTitle,
            waitingText: request.WaitingMessage,
            playerFacingTurn: false);

        var refreshResult = await DispatchExplorerForCurrentSessionAsync(_fs, _explorer, request.OriginalCommand);
        var repeatedInPlaceRequest = _explorer.ConsumePendingInPlaceGmRequest();
        if (repeatedInPlaceRequest != null)
        {
            AnsiConsole.MarkupLine("[yellow]⚠️ Витрина всё ещё не готова. Мир не будет повторять это ожидание автоматически.[/]");
            return;
        }

        if (!string.IsNullOrWhiteSpace(refreshResult))
        {
            AnsiConsole.MarkupLine("[yellow]⚠️ После обновления действие всё ещё недоступно. Мир не будет повторять запрос автоматически.[/]");
        }
    }

    internal static bool IsPendingAbodeOfferingTurnAction(string? action)
    {
        if (string.IsNullOrWhiteSpace(action))
            return false;

        return action.Contains($"[INK_FEATHER_ACTION: {GuardianAbodeOfferingState.ActionTag}]", StringComparison.OrdinalIgnoreCase) ||
               action.Contains($"[{GuardianAbodeOfferingState.ActionTag}]", StringComparison.OrdinalIgnoreCase);
    }

    private sealed record PlayerTurnPreparation(
        string Generation,
        RollbackSnapshot Backup,
        TurnRequest Request,
        ValidatedPendingTurnSnapshotContext SnapshotContext,
        PendingPlayerActionService.Staged? BrowserStaged,
        HotOrdinaryOriginal? HotOrigin = null, string? HotRequestJson = null);

    /// <summary>
    /// Stages and finalizes an ordinary console or bound browser player turn through its existing session owner.
    /// </summary>
    /// <param name="action">
    /// The player action passed to the original turn staging and finalization path.
    /// </param>
    /// <param name="extraSystemReminder">
    /// An optional staging reminder; <see langword="null"/> adds no extra reminder.
    /// </param>
    /// <param name="waitingTitle">
    /// An optional waiting title; <see langword="null"/> selects the existing player-safe title.
    /// </param>
    /// <param name="waitingText">
    /// Optional waiting text; <see langword="null"/> selects the existing player-safe text.
    /// </param>
    /// <param name="playerFacingTurn">
    /// Whether finalization treats the turn as player-facing; defaults to <see langword="true"/>.
    /// </param>
    /// <param name="browserAction">
    /// The existing browser action binding, or <see langword="null"/> for the ordinary continuous console owner.
    /// </param>
    /// <returns>
    /// Completion after the existing staging, terminal wait and finalization flow returns or propagates its failure.
    /// </returns>
    internal async Task ProcessPlayerTurn(
        string action,
        string? extraSystemReminder = null,
        string? waitingTitle = null,
        string? waitingText = null,
        bool playerFacingTurn = true,
        PendingPlayerActionService.Binding? browserAction = null)
    {
        if (browserAction == null)
        {
            // Console ordinary turns retain their original continuous owner.
            HotOrdinaryOriginal? consoleOrigin = null;
            try
            {
            await SessionOperationContext.RunParticipatingCurrentSessionAsync(_fs, async () =>
            {
                var preparation = await StagePlayerTurnAsync(action, extraSystemReminder, null);
                consoleOrigin = preparation?.HotOrigin;
                if (preparation == null) return;
                PublishAgentConsoleGmWaitingSnapshot(
                    waitingTitle ?? PlayerSafeWaitingTitle, waitingText ?? PlayerSafeWaitingText);
                var outcome = await WaitForTerminalSignalAsync();
                await FinalizePlayerTurnAsync(preparation, action, playerFacingTurn, outcome);
            });
            }
            catch
            {
                if (consoleOrigin is not null && ReferenceEquals(consoleOrigin, _hotOrdinaryOriginal))
                    EndHotOrdinaryOriginal("ConsoleOwnerDidNotReturn");
                throw;
            }
            return;
        }

        MainOperationClose? stagingClose = null;
        bool stagingCloseObserved = false, stagingWasRemote = false;
        PlayerTurnPreparation? stagedPreparation;
        var browserStageOrdinal = _hotStageOrdinal + 1;
        try
        {
        stagedPreparation = await SessionOperationContext.RunParticipatingCurrentSessionAsync(_fs,
            () => StagePlayerTurnAsync(action, extraSystemReminder, browserAction),
            observeOriginalClose: (close, observed, remote) =>
            {
                // Copy actual close facts only. Await-using disposal still follows
                // this callback; the idle boundary starts after the top-level await.
                stagingClose = close;
                stagingCloseObserved = observed;
                stagingWasRemote = remote;
            });
        }
        catch
        {
            if (_hotOrdinaryOriginal?.Ordinal == browserStageOrdinal) EndHotOrdinaryOriginal("BrowserStagingOwnerDidNotReturn");
            throw;
        }
        if (stagedPreparation == null) return;
        AcknowledgeHotBrowserStaging(stagedPreparation);
        var browserStaged = stagedPreparation.BrowserStaged ?? throw BrowserOriginalMainCondition.Invalid();
        PublishAgentConsoleGmWaitingSnapshot(
            waitingTitle ?? PlayerSafeWaitingTitle, waitingText ?? PlayerSafeWaitingText);
#if DEBUG
        await HoldOriginalBrowserIdleCutAsync(browserStaged, stagingClose, stagingCloseObserved, stagingWasRemote);
#endif
        var browserOutcome = await WaitForTerminalSignalWithParticipationAsync(browserStaged);
#if DEBUG
        using var diagnosticWindow = _fs.BrowserDiagnosticWindow(stagedPreparation.Request.RequestId ?? "unbound", browserStaged.Binding.ActionId, browserStaged.Binding.Generation);
        try
        {
#endif
        await SessionOperationContext.RunParticipatingExpectedSessionAsync(_fs, stagedPreparation.Generation, async () =>
        {
            using var original = _fs.BeginBrowserOriginalOperation(browserStaged.Binding, browserStaged);
#if DEBUG
            using var diagnosticOwner = _fs.BrowserDiagnosticIdentity(null, browserStaged.Binding.ActionId,
                browserStaged.Binding.Generation, original.Condition.ActiveIdentity);
            using var diagnosticCaller = _fs.BrowserDiagnosticLogical(null, "browser-terminal-finalization");
            _fs.BrowserDiagnosticMark("processing-owner");
#endif
            var manifest = await LoadPendingTurnSnapshotManifestAsync();
            var context = await LoadValidatedPendingTurnSnapshotContextAsync(manifest, requireCurrentContext: false)
                ?? throw BrowserOriginalMainCondition.Invalid();
            var originalRequest = JsonSerializer.Deserialize<TurnRequest>(browserStaged.RequestJson, JsonOpts)
                ?? throw BrowserOriginalMainCondition.Invalid();
#if DEBUG
            using var diagnosticRequest = _fs.BrowserDiagnosticIdentity(originalRequest.RequestId, null, null, null);
#endif
            await FinalizePlayerTurnAsync(stagedPreparation with
            {
                Request = originalRequest, SnapshotContext = context
            }, action, playerFacingTurn, browserOutcome);
            return true;
        });
#if DEBUG
        }
        catch { _fs.BrowserDiagnosticMark("finalizer-failed"); throw; }
#endif
    }

    private async Task<PlayerTurnPreparation?> StagePlayerTurnAsync(
        string action, string? extraSystemReminder, PendingPlayerActionService.Binding? browserAction)
    {
        using var stageTiming = _fs.MeasureOperation("PlayerTurn.Stage.Total");
        EndHotOrdinaryOriginal("SubsequentOrdinaryStage");
        var ordinal = ++_hotStageOrdinal;
        try
        {
            var generation = await CaptureCurrentSessionGenerationAsync();
            var preparation = await StagePlayerTurnBodyAsync(action, extraSystemReminder, browserAction, generation, ordinal);
            if (preparation is not null) CompleteHotOriginalStaging(preparation);
            return preparation;
        }
        catch
        {
            if (_hotOrdinaryOriginal?.Ordinal == ordinal) EndHotOrdinaryOriginal("StageDidNotReturn");
            throw;
        }
    }

    /// <summary>
    /// Validates current game state and prepares the ordinary original, request and rollback evidence for one stage.
    /// </summary>
    /// <param name="action">
    /// The player action included in the prepared request.
    /// </param>
    /// <param name="extraSystemReminder">
    /// An optional additional reminder; <see langword="null"/> supplies no caller reminder.
    /// </param>
    /// <param name="browserAction">
    /// The actual browser action binding, or <see langword="null"/> for console staging.
    /// </param>
    /// <param name="sessionGeneration">
    /// The physical generation captured by the enclosing stage lifecycle.
    /// </param>
    /// <param name="ordinal">
    /// The ordinary stage ordinal allocated by the enclosing lifecycle.
    /// </param>
    /// <returns>
    /// The prepared original and request, or <see langword="null"/> when current game-state validation refuses staging.
    /// </returns>
    private async Task<PlayerTurnPreparation?> StagePlayerTurnBodyAsync(
        string action, string? extraSystemReminder, PendingPlayerActionService.Binding? browserAction,
        string sessionGeneration, long ordinal)
    {
        await _fs.ResolveMortalJointStructureBeforeOrdinaryStageAsync();
        using var browserOriginalScope = browserAction == null ? null : _fs.BeginBrowserOriginalOperation(browserAction);
        // Reserve/refuse before health validation can remove an unrelated request.
        if (browserAction != null) await ClaimBrowserPreparationAsync(browserAction);
        // Consume the one-shot console companion even when health refuses or
        // throws: an abandoned visit must not bind the next freeform action.
        var consoleVisit = browserAction is null ? _explorer.ConsumePendingElyaraVisit(action, sessionGeneration) : null;
        using (_fs.MeasureOperation("PlayerTurn.Stage.ValidateBeforeTurn"))
            if (!await (browserAction is null
                    ? ValidateBeforeOrdinaryPlayerTurnAsync()
                    : ValidateCurrentGameStateOrShowErrorsAsync("перед отправкой хода",
                        browserPreSend: RealmSemantics.IsMortalRealm(_stateManager.CurrentState.CurrentRealm))))
                return null;

        var hotOrigin = BeginHotOrdinaryOriginal(ordinal, sessionGeneration, browserAction);
        string? finalRequestJson = null;
        var stagedExplorerRollback = _explorer.ConsumePendingLocalTurnRollbackSnapshot();
        RollbackSnapshot? backedUpFiles = null;
        TurnRequest? request = null;
        ValidatedPendingTurnSnapshotContext? activeSnapshotContext = null;
        PendingPlayerActionService.Staged? browserStaged = null;

        try
        {
            // Create backup of game state files before sending turn (for escape-rollback)
            var backupId = DateTime.UtcNow.Ticks.ToString();
            using (_fs.MeasureOperation("PlayerTurn.Stage.CreatePreTurnBackup"))
                backedUpFiles = await CreatePreTurnBackup(backupId);
            OverlayExplorerLocalRollbackSnapshot(backedUpFiles, stagedExplorerRollback);

            // Write turn request
            using var reminderTiming = _fs.MeasureOperation("PlayerTurn.Stage.BuildRequestAndReminder");
            request = new TurnRequest
            {
                SessionId = _gameLoop.SessionId,
                TurnNumber = _gameLoop.TurnNumber + 1,
                PlayerAction = action,
                Timestamp = DateTime.UtcNow.ToString("o"),
                GameMode = _stateManager.Settings.AllowHistoryManipulation ? "debug" : "normal",
                SystemReminder = await BuildTurnSystemReminderAsync(extraSystemReminder)
            };
            if (browserAction != null) request.RequestId = browserAction.ActionId;
            reminderTiming?.Dispose();
            var healingSelection = browserAction is null
                ? _explorer.ConsumePendingSpiritualSelfTreatment(action, sessionGeneration)
                : browserAction.SpiritualSelfTreatment;
            var visit = browserAction is null ? consoleVisit
                : browserAction.Source == ElyaraVisitService.BrowserSource ? ElyaraVisitService.ParseAction(action) : null;
            if (ElyaraVisitService.HasMarker(action) != (visit is not null) || visit is not null && healingSelection is not null)
                throw new InvalidDataException("The specific Elyara visit cannot lose its source or mix with treatment.");
            if (visit is not null)
            {
                using var visitTiming = _fs.MeasureOperation("PlayerTurn.Stage.ElyaraVisit");
                await using var visitLease = await _fs.AcquireCanonicalWriteLeaseAsync();
                if (visit.Generation != sessionGeneration)
                    throw new InvalidDataException("The visit belongs to another captured session.");
                var currentVisit = await ElyaraVisitService.RequireCurrentAsync(_fs, visitLease, visit);
                request.ProgressionControl = await _progressionSchedule.BuildControlForNextTurnAsync(visitLease, activeTurnRealm: null);
                await ElyaraVisitService.RequireImagesCurrentAsync(_fs, visitLease, currentVisit);
            }
            else if (healingSelection?.Aid is null && healingSelection?.Combat is null && healingSelection?.Service is null && healingSelection?.Diagnosis is null)
                using (_fs.MeasureOperation("PlayerTurn.Stage.BuildProgressionControl"))
                    request.ProgressionControl = await _progressionSchedule.BuildControlForNextTurnAsync();
            if (healingSelection?.MortalTreatment is not null)
            {
                await using var treatmentLease = await _fs.AcquireCanonicalWriteLeaseAsync();
                if (!_fs.IsCurrentSessionGeneration(treatmentLease, sessionGeneration))
                    throw new SessionReplacedException("Physical selection belongs to a replaced session.", sessionGeneration, actualGeneration: null);
                var staged = await WoundApplicationService.StageMortalTreatmentInputAsync(_fs, treatmentLease,
                    new(request.SessionId, request.RequestId, request.TurnNumber, request.ProgressionControl!), healingSelection);
                if (!staged.IsStaged || staged.GmContext is null)
                    throw new InvalidDataException("Physical treatment staging refused: " + staged.IssueCode);
                backedUpFiles.ValidationSnapshotFiles.Add(AcceptedMechanicsPlan.WoundCommandPath);
                backedUpFiles.ValidationSnapshotFiles.Add(ProgressionScheduleService.SchedulePath);
                if (healingSelection.MortalTreatment.Mode == "guaranteed")
                    await RegisterPreparedGuidedQteReminderAsync(treatmentLease, backedUpFiles, request);
                request.MortalTreatment = staged.GmContext.DeepClone().AsObject();
            }
            else if (healingSelection?.MortalDiagnosis is not null)
            {
                using var diagnosisTiming = _fs.MeasureOperation("PlayerTurn.Stage.MortalDiagnosisInput");
                await using var diagnosisLease = await _fs.AcquireCanonicalWriteLeaseAsync();
                if (!_fs.IsCurrentSessionGeneration(diagnosisLease, sessionGeneration))
                    throw new SessionReplacedException("Diagnosis selection belongs to a replaced session.", sessionGeneration, actualGeneration: null);
                var staged = await WoundApplicationService.StageMortalDiagnosisInputAsync(_fs, diagnosisLease,
                    new(request.SessionId, request.RequestId, request.TurnNumber, request.ProgressionControl!), healingSelection);
                if (!staged.IsStaged || staged.GmContext is null) throw new InvalidDataException("Mortal diagnosis staging was refused: " + staged.IssueCode);
                backedUpFiles.ValidationSnapshotFiles.Add(AcceptedMechanicsPlan.WoundCommandPath);
                backedUpFiles.ValidationSnapshotFiles.Add(ProgressionScheduleService.SchedulePath);
                request.MortalDiagnosis = staged.GmContext.DeepClone().AsObject();
            }
            else if (healingSelection is not null)
            {
                using var healingTiming = _fs.MeasureOperation("PlayerTurn.Stage.SpiritualSelfTreatment");
                await using var healingLease = await _fs.AcquireCanonicalWriteLeaseAsync();
                if (!_fs.IsCurrentSessionGeneration(healingLease, sessionGeneration))
                    throw new SessionReplacedException("Healing selection belongs to a replaced session.", sessionGeneration, actualGeneration: null);
                var conflictExisted = _fs.FileExists(healingLease, AfterlifeSpiritualConflictState.StatePath);
                await EnsureAfterlifeSpiritualConflictStateInitializedForSnapshotAsync(healingLease);
                await RegisterAfterlifeSpiritualConflictRollbackBackupIfInitializedAsync(
                    healingLease, request, backedUpFiles, conflictExisted);
                if (!_fs.FileExists(healingLease, AfterlifeSpiritualConflictState.StatePath))
                    throw new InvalidDataException("Healing preparation requires initialized spiritual conflict state before its draw.");
                SpiritualSelfTreatmentStageResult stagedHealing;
                if (healingSelection.Diagnosis is not null)
                {
                    var diagnosis = await AfterlifeWoundTreatmentAuthority.StagePlayerDiagnosisTurnAsync(_fs, healingLease, _progressionSchedule,
                        request.SessionId, request.RequestId, request.TurnNumber, healingSelection);
                    request.ProgressionControl = diagnosis.Control;
                    stagedHealing = diagnosis.Stage;
                }
                else if (healingSelection.Combat is not null)
                {
                    var combat = await AfterlifeWoundTreatmentAuthority.StagePlayerCombatTurnAsync(_fs, healingLease, _progressionSchedule,
                        request.SessionId, request.RequestId, request.TurnNumber, healingSelection);
                    request.ProgressionControl = combat.Control;
                    stagedHealing = combat.Stage;
                }
                else if (healingSelection.Service is not null)
                {
                    var service = await AfterlifeWoundTreatmentAuthority.StagePlayerServiceTurnAsync(_fs, healingLease, _progressionSchedule,
                        request.SessionId, request.RequestId, request.TurnNumber, healingSelection);
                    request.ProgressionControl = service.Control;
                    stagedHealing = service.Stage;
                }
                else if (healingSelection.Aid is not null)
                {
                    // The preceding accepted grant's request and closed schedule
                    // must still exist here. This call owns proof→control→draw
                    // under THIS lease; the enclosing backup owns any refusal rollback.
                    var aid = await AfterlifeWoundTreatmentAuthority.StagePlayerAidTurnAsync(_fs, healingLease, _progressionSchedule,
                        request.SessionId, request.RequestId, request.TurnNumber, healingSelection);
                    request.ProgressionControl = aid.Control;
                    stagedHealing = aid.Stage;
                }
                else
                    stagedHealing = await AfterlifeWoundTreatmentAuthority.StageSelfTreatmentAsync(_fs, healingLease,
                        new(request.SessionId, request.RequestId, request.TurnNumber, request.ProgressionControl!), healingSelection);
                if (!stagedHealing.IsStaged || stagedHealing.GmContext is null)
                    throw new InvalidDataException("Spiritual treatment selection can no longer be staged: " + stagedHealing.IssueCode);
                // Signed preparation evidence is distinct from the unchanged pre-turn rollback absence.
                backedUpFiles.ValidationSnapshotFiles.Add(AcceptedMechanicsPlan.WoundCommandPath);
                // Capture the prepared cycle while retaining its original schedule rollback bytes/hash.
                backedUpFiles.ValidationSnapshotFiles.Add(ProgressionScheduleService.SchedulePath);
                request.SpiritualHealing = stagedHealing.GmContext.DeepClone().AsObject();
            }
            else if (AfterlifeEntityProfileState.TryNormalizeEffectRealm(request.ProgressionControl!.CurrentRealm, out var naturalRealm) &&
                (naturalRealm is "chaos_sea" or "shining_abode") && !request.ProgressionControl.AfterlifeCatchupRequired)
            {
                using var naturalTiming = _fs.MeasureOperation("PlayerTurn.Stage.SpiritualNaturalRecovery");
                await using var naturalLease = await _fs.AcquireCanonicalWriteLeaseAsync();
                if (!_fs.IsCurrentSessionGeneration(naturalLease, sessionGeneration))
                    throw new SessionReplacedException("Natural recovery belongs to a replaced session.", sessionGeneration, actualGeneration: null);
                request.SpiritualHealing = await AfterlifeWoundTreatmentAuthority.ProjectNaturalRecoveryAsync(_fs, naturalLease,
                    new(request.SessionId, request.RequestId, request.TurnNumber, request.ProgressionControl), async () =>
                    {
                        var existed = _fs.FileExists(naturalLease, AfterlifeSpiritualConflictState.StatePath);
                        await EnsureAfterlifeSpiritualConflictStateInitializedForSnapshotAsync(naturalLease);
                        await RegisterAfterlifeSpiritualConflictRollbackBackupIfInitializedAsync(naturalLease, request, backedUpFiles, existed);
                        if (!_fs.FileExists(naturalLease, AfterlifeSpiritualConflictState.StatePath))
                            throw new InvalidDataException("Natural recovery requires its initialized conflict baseline before projection.");
                    });
                if (request.SpiritualHealing is not null)
                    backedUpFiles.ValidationSnapshotFiles.Add(ProgressionScheduleService.SchedulePath);
            }
            using (_fs.MeasureOperation("PlayerTurn.Stage.AttachDiceAndGacha"))
                await AttachPendingDiceAndGachaAsync(request);
            using (_fs.MeasureOperation("PlayerTurn.Stage.BuildSpiritualPreview"))
                request.AfterlifeSpiritualConflictPreview = await new AfterlifeSpiritualConflictTurnPreviewService(_fs)
                    .BuildAsync(request.TurnNumber, request.PreGeneratedDices1d20, _stateManager.CurrentState.CurrentRealm);
            RegisterOrdinaryTurnStagingValidationSnapshotFiles(backedUpFiles);
            using var skillsTiming = _fs.MeasureOperation("PlayerTurn.Stage.LoadSkillScope");
            var skillScopeAuthority = await EffectMechanicsSnapshot
                .LoadCurrentSkillScopeAuthorityAsync(_fs);
            request.EffectSkillScopeCatalog = skillScopeAuthority
                .CreateGmCatalog()
                .DeepClone()
                .AsObject();
            skillsTiming?.Dispose();
            using var baselineTiming = _fs.MeasureOperation("PlayerTurn.Stage.CreateCanonicalBaseline");
            var canonicalSnapshot = await CreateOrdinaryCanonicalBaselineSnapshotAsync(hotOrigin, request, backedUpFiles, browserAction);
            baselineTiming?.Dispose();

            // Attach computed characteristics for GM reference
            try
            {
                using var characteristicsTiming = _fs.MeasureOperation("PlayerTurn.Stage.ComputeCharacteristics");
                var computed = await _charService.ComputeAsync();
                var charContext = new Dictionary<string, object>();
                foreach (var (name, stat) in computed.Stats)
                {
                    charContext[name] = new
                    {
                        standard = stat.BaseValue,
                        permanentlyModified = stat.PermanentlyModified,
                        modified = stat.Modified
                    };
                }
                request.ComputedCharacteristics = new
                {
                    playerLevel = computed.PlayerLevel,
                    unspentStatPoints = computed.UnspentStatPoints,
                    stats = charContext
                };
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Не удалось вычислить характеристики для контекста");
            }

            ClearTransientOutputFiles();
            var requestJson = JsonSerializer.Serialize(request, JsonOpts);
            if (browserAction != null)
            {
                browserStaged = await PublishBrowserStagingAsync(browserAction, requestJson);
                requestJson = browserStaged.RequestJson;
            }
            else
            {
                using var projectionTiming = _fs.MeasureOperation("PlayerTurn.Stage.PublishProjectedRequest");
                await using var stagingLease = await _fs.AcquireCanonicalWriteLeaseAsync();
                await _fs.WriteFileAtomicAsync(stagingLease, "input/turn_request.json", requestJson);
                var provisional = new CanonicalBeforeImage(true,
                    await _fs.ReadFileBytesAsync(stagingLease, "input/turn_request.json") ??
                    throw new InvalidDataException("Ordinary provisional request disappeared."));
                requestJson = ProjectOrdinaryWoundOpportunities(stagingLease, requestJson);
                if (!await CoordinatedStateWriteHelper.TryCommitAsync(_fs, stagingLease,
                        new CoordinatedStateWriteHelper.PlannedWrite("input/turn_request.json", null, requestJson, RequireCurrentBaseline: true, ExactPrevious: provisional)))
                    throw new InvalidOperationException("Ordinary request changed before safe opportunity projection.");
                await RequireFinalOrdinaryWoundProjectionAsync(stagingLease, requestJson);
            }

            var projectedRequest = JsonSerializer.Deserialize<TurnRequest>(requestJson, JsonOpts) ??
                throw new InvalidDataException("Final ordinary request is missing.");
            if (projectedRequest.SessionId != request.SessionId || projectedRequest.RequestId != request.RequestId ||
                projectedRequest.TurnNumber != request.TurnNumber || projectedRequest.Timestamp != request.Timestamp ||
                projectedRequest.PlayerAction != request.PlayerAction)
                throw new InvalidDataException("Safe opportunity projection changed ordinary request identity.");
            request = projectedRequest;
            finalRequestJson = requestJson;

            using var snapshotTiming = _fs.MeasureOperation("PlayerTurn.Stage.LoadValidatedSnapshot");
            var activeManifest = await LoadPendingTurnSnapshotManifestAsync();
            activeSnapshotContext = await LoadValidatedPendingTurnSnapshotContextAsync(activeManifest);
            if (activeSnapshotContext == null)
                throw new InvalidOperationException("Turn staging failed to create a validated pending snapshot context.");
            if (healingSelection?.MortalTreatment is not null)
            {
                await using var treatmentLease = await _fs.AcquireCanonicalWriteLeaseAsync();
                _ = await WoundApplicationService.ResolveMortalTreatmentInputAsync(_fs, treatmentLease,
                    new(request.SessionId, request.RequestId, request.TurnNumber, request.ProgressionControl!));
            }
            if (healingSelection?.MortalDiagnosis is not null)
            {
                // The final request/control and original are now authenticated.
                // Retain the one real procedure before GM; never re-sign selection.
                using var diagnosisTiming = _fs.MeasureOperation("PlayerTurn.Stage.ResolveMortalDiagnosis");
                await using var diagnosisLease = await _fs.AcquireCanonicalWriteLeaseAsync();
                _ = await WoundApplicationService.ResolveMortalDiagnosisInputAsync(_fs, diagnosisLease,
                    new(request.SessionId, request.RequestId, request.TurnNumber, request.ProgressionControl!));
            }
        }
        catch (SessionReplacedException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not CoordinatedStatePublicationUncertainException)
        {
            if (browserAction != null)
            {
                // Staging never establishes a successful rollback disposition.
                // Preserve the original slot, backup and any competing request;
                // cold preparing/staged classification blocks replay before repair.
                _inGame = false;
                _logger.LogError(ex, "Browser turn staging stopped; original recovery evidence is retained.");
                throw;
            }
            _logger.LogDebug(ex, "Не удалось безопасно поставить ход в очередь; выполняется rollback локальной подготовки.");
            try
            {
                _fs.AllowBrowserOriginalCleanup();
            _fs.DeleteFile("input/turn_request.json");
            }
            catch (CoordinatedStatePublicationUncertainException uncertainty)
            {
                uncertainty.Data["TurnStagingOriginalFailure"] = ex;
                throw;
            }
            catch (Exception cleanupEx)
            {
                _logger.LogDebug(cleanupEx, "Не удалось удалить частичный turn_request.json после ошибки постановки хода.");
            }

            try
            {
                if (backedUpFiles != null)
                {
                    await RestorePreTurnBackup(backedUpFiles);
                    await _explorer.RestoreConsumedLocalTurnRollbackSnapshotAsync(stagedExplorerRollback);
                    CleanupBackup(backedUpFiles);
                }
                else
                {
                    await _explorer.RestoreConsumedLocalTurnRollbackSnapshotAsync(stagedExplorerRollback);
                }
            }
            catch (CoordinatedStatePublicationUncertainException uncertainty)
            {
                uncertainty.Data["TurnStagingOriginalFailure"] = ex;
                throw;
            }
            catch (Exception rollbackEx)
            {
                _logger.LogError(rollbackEx, "Не удалось восстановить локальную подготовку после ошибки постановки хода.");
            }

            try
            {
                await CleanupPendingTurnSnapshotAsync();
            }
            catch (CoordinatedStatePublicationUncertainException uncertainty)
            {
                uncertainty.Data["TurnStagingOriginalFailure"] = ex;
                throw;
            }
            catch (Exception cleanupEx)
            {
                _logger.LogDebug(cleanupEx, "Не удалось полностью очистить частичные артефакты постановки хода.");
            }

            throw;
        }

        if (backedUpFiles == null || request == null || activeSnapshotContext == null)
            throw new InvalidOperationException("Turn staging failed before rollback snapshot and request were created.");

        return new PlayerTurnPreparation(sessionGeneration, backedUpFiles, request, activeSnapshotContext, browserStaged, hotOrigin, finalRequestJson);
    }

    private async Task AutosaveAcceptedTurnAsync(string generation, RollbackSnapshot? rollback)
    {
        var scope = rollback is { BackupFiles.Count: > 0 }
            ? new TurnAutosaveRollbackScope(generation, rollback.BackupFiles.Values.ToArray())
            : null;
        (await _saveLoad.CreateAutosaveAsync(_gameLoop.TurnNumber, scope)).ToBoolean();
    }

    private async Task FinalizePlayerTurnAsync(
        PlayerTurnPreparation preparation, string action, bool playerFacingTurn, TerminalSignalWaitOutcome waitOutcome)
    {
        using var finalizationTiming = _fs.MeasureOperation("PlayerTurn.Finalize.Total");
        var backedUpFiles = preparation.Backup;
        var request = preparation.Request;
        var activeSnapshotContext = preparation.SnapshotContext;
        var browserStaged = preparation.BrowserStaged;
        PendingPlayerActionService.StoryProof? browserStory = null;
        // A previously committed joint union cannot enter the ordinary cancel/
        // terminal-error rollback branches. This owner always rereads physical
        // evidence, including when detached engine metadata is absent.
        if (browserStaged == null && await TryReconcileMortalJointStoryTurnAsync(
            "active joint completion", activeSnapshotContext) is not null) return;

        if (waitOutcome == TerminalSignalWaitOutcome.Cancelled)
        {
            AnsiConsole.MarkupLine($"[yellow]{_loc.T("turn_cancelled")}[/]");
            if (browserStaged != null)
            {
                // Local input cancellation establishes no GM stop or terminal outcome.
                // Block the original phase, keeping its request, signed bytes and any
                // late terminal evidence for explicit recovery rather than rollback.
                await ClaimBrowserTerminalAsync(browserStaged);
                StopBrowserTerminalRecovery();
                return;
            }
            // Delete the turn request, clean ready signals, and rollback game state
            _fs.AllowBrowserOriginalCleanup();
            _fs.DeleteFile("input/turn_request.json");
            _fs.DeleteFile("ready/turn_complete.json");
            _fs.DeleteFile("ready/turn_error.json");
            _fs.DeleteFile("output/ink_feather_action_result.json");
            _qteSceneService.ClearOfferFile();
            await RestorePreTurnBackup(backedUpFiles);
            await CleanupPendingTurnSnapshotAsync();
            CleanupAfterCancelledChaosSeaMarkerTurn(action);
            AnsiConsole.MarkupLine("[dim]Изменения отменены, прежнее состояние восстановлено. Позднее завершение событий останется отложенным.[/]");
            CleanupBackup(backedUpFiles);
            return;
        }

        var terminalSignals = await CaptureBoundTerminalSignalSnapshotAsync();
        await InvokeSessionFinalizationCheckpointAsync(
            SessionFinalizationCheckpoint.TerminalSignalSnapshotCapturedBeforeResolution);
        if (browserStaged != null) browserStaged = await ClaimBrowserTerminalAsync(browserStaged);
        if (browserStaged != null && !HasOriginalBrowserTerminalProvenance(browserStaged, terminalSignals))
        {
            StopBrowserTerminalRecovery();
            return;
        }
        var terminalOutcome = await ResolveFinalActiveTerminalOutcomeAsync(
            activeSnapshotContext,
            backedUpFiles,
            terminalSignals);
        if (terminalOutcome.Kind == "failure")
            return;

        if (terminalOutcome.Kind == "error")
        {
            ShowTurnErrorMessage(terminalSignals.ErrorJson);
            _fs.AllowBrowserOriginalCleanup();
            _fs.DeleteFile("input/turn_request.json");
            _fs.DeleteFile("ready/turn_error.json");
            _fs.DeleteFile("output/ink_feather_action_result.json");
            _qteSceneService.ClearOfferFile();
            await RestorePreTurnBackup(backedUpFiles);
            await CleanupPendingTurnSnapshotAsync();
            CleanupBackup(backedUpFiles);
            if (browserStaged != null)
            {
                await FinishRestoredBrowserActionAsync(browserStaged, "originalTerminalErrorRestored", terminalSignals.ErrorJson!);
                await ClassifyBrowserRecoveryAsync();
            }
            return;
        }

        // Read and validate the response before accepting the turn
        OrdinaryAuditPresentation? reviewedPresentation = null;
        OrdinaryHeldFinalizedPresentation? reviewedHeldPresentation = null;
        var validationDisposition =
            await ValidateAcceptedTurnOutcomeWithPresentationAsync(
                "обработки хода",
                activeSnapshotContext,
                backedUpFiles,
                request.TurnNumber,
                request.ProgressionControl,
                presentation => reviewedPresentation = presentation,
                presentation => reviewedHeldPresentation = presentation);
        if (validationDisposition == AcceptedTurnValidationDisposition.MortalJointRepairCompletionReady)
        {
            if (browserStaged == null && await TryReconcileMortalJointStoryTurnAsync(
                "newly published active joint completion", activeSnapshotContext) is not null) return;
            PreserveAcceptedTurnForTreatmentPublicationRetry(AcceptedTurnValidationDisposition.MortalJointRepairPublicationHeldBlocked);
            return;
        }
        if (validationDisposition !=
            AcceptedTurnValidationDisposition.Accepted)
        {
            if (PreserveAcceptedTurnForTreatmentPublicationRetry(
                    validationDisposition))
            {
                return;
            }
            _fs.DeleteFile("ready/turn_complete.json");
            _fs.DeleteFile("ready/turn_error.json");
            _fs.DeleteFile("output/ink_feather_action_result.json");
            _qteSceneService.ClearOfferFile();
            _fs.AllowBrowserOriginalCleanup();
            _fs.DeleteFile("input/turn_request.json");
            var restored = await RollbackRejectedAcceptedTurnAsync(
                backedUpFiles,
                "[yellow]↩ Изменения мира не были приняты; состояние до хода восстановлено.[/]");
            if (browserStaged != null && !restored) return;
            await CleanupPendingTurnSnapshotAsync();
            if (browserStaged != null && restored)
            {
                await FinishRestoredBrowserActionAsync(browserStaged, "originalTerminalRejectedRestored", terminalSignals.CompletionJson!);
                await ClassifyBrowserRecoveryAsync();
            }
            return;
        }
#if DEBUG
        if (reviewedPresentation is not null) _fs.BrowserDiagnosticMark("ordinary-audit-validation-disposition-returned");
#endif
        GameResponse? response = null;
        var repairedAfterResponse = false;
        var materialized = false;
        if (reviewedHeldPresentation is not null)
        {
            if (!playerFacingTurn)
            {
                PreserveAcceptedTurnForTreatmentPublicationRetry(AcceptedTurnValidationDisposition.MortalCompletedPublicationHeldBlocked);
                return;
            }
            (materialized, response) = await TryValidateFinalizedOrdinaryHeldPresentationAsync(reviewedHeldPresentation,
                SessionFinalizationCheckpoint.AcceptedOutcomeValidatedBeforeMaterialization,
                browserStaged == null ? null : activeSnapshotContext);
        }
        else
        {
            await InvokeSessionFinalizationCheckpointAsync(SessionFinalizationCheckpoint.AcceptedOutcomeValidatedBeforeMaterialization);
            if (await IsOrdinaryAuditPresentationCurrentAsync(reviewedPresentation))
            {
#if DEBUG
                if (reviewedPresentation is not null) _fs.BrowserDiagnosticMark("ordinary-audit-presentation-fence-finished");
#endif
                response = await BuildGameResponseFromFiles();
#if DEBUG
                if (reviewedPresentation is not null) _fs.BrowserDiagnosticMark("ordinary-audit-response-built");
#endif
                CleanupAfterAcceptedChaosSeaMarkerTurn(action);
                await _pendingTurnState.RotateAfterAcceptedTurnAsync();
                await NormalizeRuntimeUiArtifactsAsync();
#if DEBUG
                if (reviewedPresentation is not null) _fs.BrowserDiagnosticMark("ordinary-audit-materialization-begun");
#endif
                materialized = await ValidatePostAcceptedMaterializedStateWithRepairLoopAsync(
                    backedUpFiles, browserStaged == null ? null : activeSnapshotContext,
                    onRepairStarted: () => repairedAfterResponse = true);
#if DEBUG
                if (materialized && reviewedPresentation is not null) _fs.BrowserDiagnosticMark("ordinary-audit-materialization-finished");
#endif
            }
        }
        var (presentationAccepted, refreshBirthAfterRepair) = await PrepareFinalAcceptedAuditPresentationAsync(
            materialized, reviewedPresentation, reviewedHeldPresentation, response, repairedAfterResponse, request.ProgressionControl);
        if (!presentationAccepted)
        {
            if (reviewedHeldPresentation is not null)
            {
                PreserveAcceptedTurnForTreatmentPublicationRetry(AcceptedTurnValidationDisposition.MortalCompletedPublicationHeldBlocked);
                return;
            }
            _fs.DeleteFile("ready/turn_complete.json");
            _fs.DeleteFile("ready/turn_error.json");
            _fs.DeleteFile("output/ink_feather_action_result.json");
            _qteSceneService.ClearOfferFile();
            _fs.AllowBrowserOriginalCleanup();
            _fs.DeleteFile("input/turn_request.json");
            var restored = await RollbackRejectedAcceptedTurnAsync(
                backedUpFiles,
                "[yellow]↩ Изменения мира не были приняты; состояние до хода восстановлено.[/]");
            if (browserStaged != null && !restored) return;
            await CleanupPendingTurnSnapshotAsync();
            if (browserStaged != null && restored)
            {
                await FinishRestoredBrowserActionAsync(browserStaged, "originalTerminalRejectedRestored", terminalSignals.CompletionJson!);
                await ClassifyBrowserRecoveryAsync();
            }
            return;
        }

#if DEBUG
        if (reviewedPresentation is not null) _fs.BrowserDiagnosticMark("ordinary-audit-presentation-accepted");
#endif
        if (playerFacingTurn)
        {
            StoryService.AcceptedStoryAppend? acceptedStoryAppend = null;
            if (reviewedHeldPresentation is not null)
            {
                bool committed;
                if (browserStaged is not null)
                {
                    browserStory = await TryAppendFinalizedOrdinaryHeldBrowserStoryAsync(reviewedHeldPresentation,
                        browserStaged, action, response);
                    committed = browserStory is not null;
                    acceptedStoryAppend = browserStory?.QteStoryAppend;
                }
                else committed = await TryAppendFinalizedOrdinaryHeldConsoleStoryAsync(reviewedHeldPresentation, action, response);
                if (!committed)
                {
                    PreserveAcceptedTurnForTreatmentPublicationRetry(AcceptedTurnValidationDisposition.MortalCompletedPublicationHeldBlocked);
                    return;
                }
                _gameLoop.IncrementTurn();
                _lastResponse = response;
                _pendingImagePrompt = null;
                if (!await CompleteOrdinaryHeldAcceptedUiAsync(action))
                {
                    PreserveAcceptedTurnForTreatmentPublicationRetry(AcceptedTurnValidationDisposition.MortalCompletedPublicationHeldBlocked);
                    return;
                }
            }
            else
            {
                await ApplyAcceptedMortalBirthConfirmationsAsync(response, activeSnapshotContext, refreshBirthAfterRepair);
                _gameLoop.IncrementTurn();
                _lastResponse = response;
                _pendingImagePrompt = null;
                var state = _stateManager.CurrentState;
                var storyRefs = await ExtractStoryEntityRefsAsync(action);
#if DEBUG
                if (reviewedPresentation is not null) _fs.BrowserDiagnosticMark("ordinary-audit-story-append-begun");
#endif
                if (browserStaged != null)
                {
                    browserStory = await AppendBrowserStoryAsync(browserStaged, response, state.CurrentLocation, storyRefs);
                    acceptedStoryAppend = browserStory.QteStoryAppend;
                }
                else
                    acceptedStoryAppend = await _storyService.AppendAcceptedQteSourceTurnAsync(
                        _gameLoop.TurnNumber, state.CurrentRealm ?? "Chaos Sea", state.Incarnation,
                        action, response?.Response, state.CurrentLocation, storyRefs);
            }

#if DEBUG
            _fs.BrowserDiagnosticMark("story-published");
#endif
            await ProcessMortalProgressionAfterAcceptedTurnAsync();
#if DEBUG
            if (browserStaged != null) _fs.BrowserDiagnosticMark("mortal-progression-finished");
#endif

            // Check for GM-triggered life transitions
            var browserLifeHandoff = browserStaged != null && _fs.FileExists("game_state/control/life_transitions.json");
            if (await CheckLifeTransitions(activeSnapshotContext))
            {
                CleanupBackup(backedUpFiles);
                return;
            }
            if (browserLifeHandoff) return;
#if DEBUG
            if (browserStaged != null) _fs.BrowserDiagnosticMark("life-transition-finished");
#endif
            var browserAscensionHandoff = browserStaged != null && _fs.FileExists("game_state/control/ascension.json");
            await CheckAscensionTrigger();
            if (browserAscensionHandoff) return;
#if DEBUG
            if (browserStaged != null) _fs.BrowserDiagnosticMark("ascension-finished");
#endif

            await ConsumeAfterlifeReturnProtectionIfNeededAsync(activeSnapshotContext);
#if DEBUG
            if (browserStaged != null) _fs.BrowserDiagnosticMark("return-protection-finished");
#endif

            var browserQteHandoff = browserStaged != null && _fs.FileExists(QteSceneService.QteOfferPath);
            var qteHandling = await HandleAcceptedQteOfferAsync(response, activeSnapshotContext, acceptedStoryAppend);
            if (qteHandling.EarlyExit)
            {
                if (!qteHandling.AwaitingEffectResolution) CleanupBackup(backedUpFiles);
                return;
            }
            if (browserQteHandoff) return;
#if DEBUG
            if (browserStaged != null) _fs.BrowserDiagnosticMark("qte-finished");
#endif

            _lastResponse = qteHandling.Response;
            _pendingImagePrompt = qteHandling.Response?.ImagePrompt;

            // Autosave
            if (_stateManager.Settings.AutosaveIntervalTurns > 0 &&
                _gameLoop.TurnNumber % _stateManager.Settings.AutosaveIntervalTurns == 0)
            {
                await AutosaveAcceptedTurnAsync(preparation.Generation, backedUpFiles);
            }

#if DEBUG
            if (browserStaged != null) _fs.BrowserDiagnosticMark("autosave-finished");
#endif
            var browserIncarnationHandoff = browserStaged != null && _fs.FileExists("game_state/control/incarnation_trigger.json");
            if (await CheckGmIncarnationTrigger(activeSnapshotContext))
            {
                CleanupBackup(backedUpFiles);
                return;
            }
            if (browserIncarnationHandoff) return;
#if DEBUG
            if (browserStaged != null) _fs.BrowserDiagnosticMark("incarnation-check-finished");
#endif
        }

#if DEBUG
        _fs.BrowserDiagnosticMark("accepted-artifact-cleanup-begun");
#endif
        CleanupBackup(backedUpFiles);
#if DEBUG
        if (browserStaged != null) _fs.BrowserDiagnosticMark("backup-cleanup-finished");
#endif
        await CleanupAcceptedTurnTerminalArtifactsAsync();
#if DEBUG
        if (browserStaged != null) _fs.BrowserDiagnosticMark("terminal-artifacts-finished");
#endif
        if (browserStaged != null && browserStory != null)
        {
            await FinishAcceptedBrowserActionAsync(browserStaged, browserStory);
            await ClassifyBrowserRecoveryAsync();
#if DEBUG
            _fs.BrowserDiagnosticMark("browser-recovery-classified");
#endif
        }
    }

    private void CleanupAfterAcceptedChaosSeaMarkerTurn(string? action)
    {
        if (string.IsNullOrWhiteSpace(action))
            return;

        if (action.Contains("[CHAOS_SEA_SYSTEM_GUARDIAN_ATTRACTION:", StringComparison.OrdinalIgnoreCase))
            _systemGuardianLibraryService.ClearAttractionRequest();
        if (IsPendingAbodeOfferingTurnAction(action))
            GuardianAbodeOfferingState.Clear(_fs);
    }

    private void CleanupAfterCancelledChaosSeaMarkerTurn(string? action)
    {
        // Rollback restores pre-turn marker files. Keep system_guardian_attraction.json
        // so a later GM response can still validate against the original contract.
    }

    // The actual turn reminder consumes the preceding QTE summary after the
    // rollback backup but before the prepared source is signed. Only that
    // exact client-owned transition belongs to the guided prepared snapshot;
    // the unchanged pre-turn backup still owns cancellation/terminal rollback.
    private async Task RegisterPreparedGuidedQteReminderAsync(FileSystemManager.CanonicalWriteLease lease,
        RollbackSnapshot rollback, TurnRequest request)
    {
        // Only the currently implemented guaranteed + independent occurrence
        // family resumes this prepared runtime through its joint repair owner.
        // Non-joint guided routes retain their ordinary preparation contract.
        var occurrenceJson = await _fs.ReadFileAsync(lease, MortalWoundOccurrenceState.StatePath);
        if (occurrenceJson is null) return;
        var occurrences = MortalWoundOccurrenceState.Parse(occurrenceJson, MortalWoundOccurrenceState.StatePath);
        if (!occurrences.IsValid || occurrences.State is null || occurrences.State.Occurrences.Count != 1 ||
            occurrences.State.Occurrences[0].WorseningTarget is not null) return;
        const string path = QteSceneService.QteRuntimePath;
        if (!rollback.BackupFiles.TryGetValue(path, out var backupPath)) return;
        var backup = await _fs.ReadFileBytesAsync(lease, backupPath)
            ?? throw new InvalidDataException("The guided QTE rollback backup is missing.");
        if (!rollback.BackupHashesAreExactBytes || !rollback.BackupHashes.TryGetValue(path, out var hash) ||
            !string.Equals(ComputeSha256(backup), hash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The guided QTE rollback backup does not match its exact pre-turn digest.");
        var before = ReadOrdinaryTreatmentRoot(backup, "guided QTE rollback runtime");
        const string reminder = "lastResolvedQteSummaryPendingReminder";
        if (before[reminder] is not JsonValue prior || !prior.TryGetValue<string>(out var summary) ||
            string.IsNullOrWhiteSpace(summary)) return;
        if (request.SystemReminder is null ||
            !request.SystemReminder.Contains("QTE SUMMARY FROM PREVIOUS LOCAL SCENE: " + summary, StringComparison.Ordinal))
            throw new InvalidDataException("The actual guided request did not carry its preceding QTE reminder.");
        var currentBytes = await _fs.ReadFileBytesAsync(lease, path)
            ?? throw new InvalidDataException("The actual prepared guided QTE runtime is missing.");
        var current = ReadOrdinaryTreatmentRoot(currentBytes, "guided prepared QTE runtime");
        // The runtime serializer omits null properties. Only its five known
        // fields may undergo this cosmetic normalization; unrelated changes
        // (including unknown data) cannot join the prepared source.
        var expected = before.DeepClone().AsObject();
        expected.Remove(reminder);
        foreach (var nullable in new[] { "pendingOffer", "activeScene", "lastDeclinedQteId", "lastDeclinedAtTurn" })
        {
            if (expected[nullable] is null) expected.Remove(nullable);
            if (current[nullable] is null) current.Remove(nullable);
        }
        if (current[reminder] is null) current.Remove(reminder);
        if (!JsonNode.DeepEquals(expected, current))
            throw new InvalidDataException("The actual prepared QTE runtime differs from consuming only its original reminder.");
        rollback.ValidationSnapshotFiles.Add(path);
    }

    private void RegisterOrdinaryTurnStagingValidationSnapshotFiles(RollbackSnapshot? rollbackSnapshot)
    {
        if (rollbackSnapshot == null)
            return;

        foreach (var file in new[]
                 {
                     ScenarioCoreService.ManifestPath,
                     PendingTurnStateService.PendingDiceStatePath,
                     // BuildControlForNextTurnAsync prepares this after the rollback backup.
                     // Sign its prepared bytes without replacing the pre-turn rollback image.
                     ProgressionScheduleService.SchedulePath
                 })
        {
            if (_fs.FileExists(file))
                rollbackSnapshot.ValidationSnapshotFiles.Add(file);
        }
    }

    /// <summary>Combines actual Explorer preparation evidence with the real Engine rollback capture.</summary>
    /// <param name="targetSnapshot">The existing Engine backup returned by its rollback producer.</param>
    /// <param name="stagedSnapshot">The existing Explorer rollback snapshot, or null when nothing was staged.</param>
    internal void OverlayExplorerLocalRollbackSnapshot(
        RollbackSnapshot targetSnapshot,
        ExplorerMode.PendingLocalTurnRollbackSnapshot? stagedSnapshot)
    {
        if (stagedSnapshot == null)
            return;

        targetSnapshot.TechnicalArtifacts.UnionWith(stagedSnapshot.TechnicalArtifacts);
        foreach (var validationFile in stagedSnapshot.ValidationSnapshotFiles)
            targetSnapshot.ValidationSnapshotFiles.Add(validationFile);

        foreach (var trackedFile in stagedSnapshot.TrackedFiles)
        {
            if (stagedSnapshot.BaselineFiles.Contains(trackedFile))
            {
                targetSnapshot.BaselineFiles.Add(trackedFile);
                continue;
            }

            targetSnapshot.BaselineFiles.Remove(trackedFile);
            if (targetSnapshot.BackupFiles.TryGetValue(trackedFile, out var staleBackupPath))
            {
                if (_fs.FileExists(staleBackupPath))
                    _fs.DeleteFile(staleBackupPath);
                targetSnapshot.BackupFiles.Remove(trackedFile);
                targetSnapshot.BackupHashes.Remove(trackedFile);
            }
        }

        foreach (var (originalPath, explorerBackupPath) in stagedSnapshot.BackupFiles)
        {
            if (targetSnapshot.BackupFiles.TryGetValue(originalPath, out var staleBackupPath) &&
                !string.Equals(staleBackupPath, explorerBackupPath, StringComparison.OrdinalIgnoreCase) &&
                _fs.FileExists(staleBackupPath))
            {
                _fs.DeleteFile(staleBackupPath);
            }

            targetSnapshot.BackupFiles[originalPath] = explorerBackupPath;
            if (stagedSnapshot.BackupHashes.TryGetValue(originalPath, out var explorerBackupHash))
                targetSnapshot.BackupHashes[originalPath] = explorerBackupHash;
        }
    }

    private async Task<IReadOnlyCollection<StoryEntityRef>?> ExtractStoryEntityRefsAsync(
        string? action,
        IReadOnlyCollection<StoryEntityRef>? extraRefs = null)
    {
        var refs = new List<StoryEntityRef>();

        if (!string.IsNullOrWhiteSpace(action))
        {
            var guardianId = TryExtractTaggedValue(action, "guardianId")
                ?? TryExtractTaggedValue(action, "sourceGuardianId");
            if (!string.IsNullOrWhiteSpace(guardianId))
                refs.Add(await BuildStoryEntityRefAsync("guardian", guardianId));

            var residentId = TryExtractTaggedValue(action, "residentId")
                ?? TryExtractTaggedValue(action, "sourceResidentId");
            if (!string.IsNullOrWhiteSpace(residentId))
                refs.Add(await BuildStoryEntityRefAsync("resident", residentId));

            var npcId = TryExtractTaggedValue(action, "npcId")
                ?? TryExtractTaggedValue(action, "NPCId")
                ?? TryExtractTaggedValue(action, "sourceNpcId");
            if (!string.IsNullOrWhiteSpace(npcId))
                refs.Add(await BuildStoryEntityRefAsync("npc", npcId));
        }

        if (extraRefs != null)
            refs.AddRange(extraRefs.Where(reference => reference != null));

        var hasGuardianRef = refs.Any(reference =>
            string.Equals(reference.EntityType, "guardian", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(reference.EntityId));
        var hasResidentRef = refs.Any(reference =>
            string.Equals(reference.EntityType, "resident", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(reference.EntityId));
        if (!hasGuardianRef &&
            hasResidentRef &&
            _stateManager.CurrentState.IsInAfterlifeRealm)
        {
            var activeGuardianRefs = await BuildActiveGuardianStoryEntityRefsAsync();
            if (activeGuardianRefs != null)
                refs.AddRange(activeGuardianRefs);
        }

        if (refs.Count == 0)
            return null;

        return refs
            .GroupBy(reference => $"{reference.EntityType}:{reference.EntityId}", StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToList();
    }

    private async Task<IReadOnlyCollection<StoryEntityRef>?> BuildActiveGuardianStoryEntityRefsAsync()
    {
        var guardiansJson = await _fs.ReadFileAsync("game_state/meta/guardians.json");
        if (string.IsNullOrWhiteSpace(guardiansJson))
            return null;

        try
        {
            using var guardiansDoc = JsonDocument.Parse(guardiansJson);
            if (!guardiansDoc.RootElement.TryGetProperty("activeGuardian", out var activeGuardian) ||
                activeGuardian.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var guardianId = TryGetString(activeGuardian, "guardianId");
            if (string.IsNullOrWhiteSpace(guardianId))
                return null;

            return new[] { await BuildStoryEntityRefAsync("guardian", guardianId) };
        }
        catch
        {
            return null;
        }
    }

    private async Task<IReadOnlyCollection<StoryEntityRef>?> BuildGuardianStoryEntityRefsAsync(string? guardianId)
    {
        if (string.IsNullOrWhiteSpace(guardianId))
            return null;

        return new[] { await BuildStoryEntityRefAsync("guardian", guardianId) };
    }

    private async Task<StoryEntityRef> BuildStoryEntityRefAsync(string entityType, string entityId)
    {
        return new StoryEntityRef
        {
            EntityType = entityType,
            EntityId = entityId,
            DisplayName = await ResolveStoryEntityDisplayNameAsync(entityType, entityId)
        };
    }

    private async Task<string?> ResolveStoryEntityDisplayNameAsync(string entityType, string entityId)
    {
        if (string.IsNullOrWhiteSpace(entityId))
            return null;

        return entityType switch
        {
            "guardian" => await ResolveGuardianDisplayNameAsync(entityId),
            "resident" => await ResolveResidentDisplayNameAsync(entityId),
            "npc" => await ResolveNpcDisplayNameAsync(entityId),
            _ => null
        };
    }

    private async Task<string?> ResolveGuardianDisplayNameAsync(string guardianId)
    {
        var guardiansJson = await _fs.ReadFileAsync("game_state/meta/guardians.json");
        if (string.IsNullOrWhiteSpace(guardiansJson))
            return null;

        try
        {
            if (JsonNode.Parse(guardiansJson) is not JsonObject guardiansRoot)
                return null;

            if (guardiansRoot["activeGuardian"] is JsonObject activeGuardian &&
                string.Equals(activeGuardian["guardianId"]?.GetValue<string>(), guardianId, StringComparison.OrdinalIgnoreCase))
            {
                return GuardianManifestation.GetDisplayName(activeGuardian) ??
                       activeGuardian["canonicalName"]?.GetValue<string>() ??
                       activeGuardian["name"]?.GetValue<string>();
            }

            if (guardiansRoot["guardians"] is JsonArray guardians)
            {
                var guardian = guardians.OfType<JsonObject>()
                    .FirstOrDefault(item => string.Equals(item["guardianId"]?.GetValue<string>(), guardianId, StringComparison.OrdinalIgnoreCase));
                if (guardian != null)
                {
                    return GuardianManifestation.GetDisplayName(guardian) ??
                           guardian["canonicalName"]?.GetValue<string>() ??
                           guardian["name"]?.GetValue<string>();
                }
            }
        }
        catch
        {
            return null;
        }

        return null;
    }

    private async Task<string?> ResolveResidentDisplayNameAsync(string residentId)
    {
        var residentsJson = await _fs.ReadFileAsync(GuardianAbodeResidentState.StatePath);
        if (string.IsNullOrWhiteSpace(residentsJson))
            return null;

        try
        {
            using var residentsDoc = JsonDocument.Parse(residentsJson);
            foreach (var resident in EnumerateStoryResidentObjects(residentsDoc.RootElement))
            {
                if (string.Equals(TryGetString(resident, "residentId"), residentId, StringComparison.OrdinalIgnoreCase))
                    return TryGetString(resident, "displayName");
            }
        }
        catch
        {
            return null;
        }

        return null;
    }

    private async Task<string?> ResolveNpcDisplayNameAsync(string npcId)
    {
        var npcJson = await _fs.ReadFileAsync("game_state/npcs/npc_core.json");
        if (string.IsNullOrWhiteSpace(npcJson))
            return null;

        try
        {
            using var npcDoc = JsonDocument.Parse(npcJson);
            foreach (var npc in EnumerateStoryNpcObjects(npcDoc.RootElement))
            {
                var currentNpcId = TryGetString(npc, "NPCId") ?? TryGetString(npc, "npcId") ?? TryGetString(npc, "id");
                if (!string.Equals(currentNpcId, npcId, StringComparison.OrdinalIgnoreCase))
                    continue;

                return TryGetString(npc, "NPCName") ??
                       TryGetString(npc, "npcName") ??
                       TryGetString(npc, "name") ??
                       TryGetString(npc, "displayName");
            }
        }
        catch
        {
            return null;
        }

        return null;
    }

    private static IEnumerable<JsonElement> EnumerateStoryResidentObjects(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
            yield break;

        if (!root.TryGetProperty("entries", out var entries) || entries.ValueKind != JsonValueKind.Array)
            yield break;

        foreach (var resident in entries.EnumerateArray())
        {
            if (resident.ValueKind == JsonValueKind.Object)
                yield return resident;
        }
    }

    private static IEnumerable<JsonElement> EnumerateStoryNpcObjects(JsonElement root)
    {
        foreach (var npc in GuardianPolicyContracts.EnumerateCanonicalNpcObjects(root))
            yield return npc;
    }

    private static string? TryGetString(JsonElement root, string propertyName)
    {
        if (!root.TryGetProperty(propertyName, out var node) || node.ValueKind != JsonValueKind.String)
            return null;

        var text = node.GetString();
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    private static string? TryExtractTaggedValue(string text, string key)
    {
        if (string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(key))
            return null;

        var needle = key + "=";
        var start = text.IndexOf(needle, StringComparison.OrdinalIgnoreCase);
        if (start < 0)
            return null;

        start += needle.Length;
        var end = start;
        while (end < text.Length)
        {
            var ch = text[end];
            if (ch is ',' or ')' or ']' or ' ' or '\r' or '\n' or '\t')
                break;
            end++;
        }

        if (end <= start)
            return null;

        return text[start..end].Trim();
    }

    private async Task<(bool EarlyExit, GameResponse Response, bool AwaitingEffectResolution)> HandleAcceptedQteOfferAsync(
        GameResponse? response,
        ValidatedPendingTurnSnapshotContext? snapshotContext,
        StoryService.AcceptedStoryAppend? acceptedStoryAppend = null)
    {
        response ??= new GameResponse();
        var offer = await _qteSceneService.TryReadOfferAsync();
        if (offer == null)
        {
            await _qteSceneService.ClearDeclineMarkerAsync();
            return (false, response, false);
        }

        if (!QteSceneService.IsEligibleOfferSourceLabel(snapshotContext?.SourceLabel))
        {
            _logger.LogError(
                "QTE offer {QteId} получен вне обычного игрокского хода (SourceLabel={SourceLabel}) и будет проигнорирован.",
                offer.QteId,
                snapshotContext?.SourceLabel ?? "<missing>");
            _qteSceneService.ClearOfferFile();
            return (false, response, false);
        }

        if (snapshotContext is null || snapshotContext.TurnNumber <= 0)
        {
            _logger.LogError(
                "QTE offer {QteId} has no positive validated source turn and will be ignored.",
                offer.QteId);
            _qteSceneService.ClearOfferFile();
            return (false, response, false);
        }

        offer = await _qteSceneService.BindAcceptedTurnAuthorityAsync(
            offer,
            snapshotContext.TurnNumber);
        var sourceTurnNumber = offer.SourceTurnNumber!.Value;
        var decision = await _qteSceneService.PromptOfferDecisionAsync(offer);
        if (decision == QteSceneService.QteOfferDecision.Decline)
        {
            await _qteSceneService.RecordDeclineAsync(offer, sourceTurnNumber);
            _fs.DeleteFile("ready/turn_complete.json");
            _fs.DeleteFile("ready/turn_error.json");

            var originalAction = snapshotContext?.PlayerAction;
            if (!string.IsNullOrWhiteSpace(originalAction) &&
                QteSceneService.IsEligibleOfferSourceLabel(snapshotContext?.SourceLabel))
            {
                var declineReminder =
                    $"[QTE_DECLINED:{offer.QteId}] Игрок отклонил QTE-сценарий. Разреши ту же ситуацию обычными игровыми механиками. Повторно предлагать этот qteId запрещено.";
                await ProcessPlayerTurn(originalAction, declineReminder);
            }

            return (true, response, false);
        }

        QtePhysicalInjurySource? physicalSource = null;
        if (QtePhysicalInjurySource.IsDeclared(offer))
        {
            await using var sourceLease = await _fs.AcquireCanonicalWriteLeaseAsync();
            physicalSource = await QtePhysicalInjurySource.CaptureCurrentAsync(
                _fs, sourceLease, snapshotContext.SessionId, snapshotContext.RequestId,
                snapshotContext.Manifest.ManifestPayloadHash, snapshotContext.TurnNumber);
        }
        var completion = await _qteSceneService.StartAcceptedSceneAsync(
            offer,
            sourceTurnNumber,
            acceptedStoryAppend,
            physicalSource);
        if (completion.AwaitingEffectResolution)
            return (true, completion.Response, true);
        await ProcessMortalProgressionAfterAcceptedTurnAsync();
        await CheckLifeTransitions(snapshotContext);
        await CheckAscensionTrigger();
        return (false, completion.Response, false);
    }

    private async Task CleanupCompletedQteOriginalSourceAsync(QteSceneService.QteSceneCompletion completion)
    {
        var json = await _fs.ReadFileAsync(QteDeferredEffectContinuation.StatePath);
        if (json == null) return;
        var continuation = StrictJsonAuthority.Deserialize<JsonObject>(json, JsonOpts, "completed QTE continuation")!;
        if (continuation["state"]?.GetValue<string>() != "terminal" ||
            continuation["qteId"]?.GetValue<string>() != completion.QteId ||
            continuation["clientStoryAppend"]?["source"] is not JsonObject source)
            return;
        var generation = await CaptureCurrentSessionGenerationAsync();
        if (source["sessionGeneration"]?.GetValue<string>() != generation ||
            continuation["sessionGeneration"]?.GetValue<string>() != generation)
            throw new InvalidDataException("qte_client_story_append_source_mismatch: completed QTE cleanup belongs to another generation.");
        var manifest = await LoadPendingTurnSnapshotManifestAsync();
        var original = await LoadValidatedPendingTurnSnapshotContextAsync(manifest);
        // A later/unrelated original request is never cleanup authority for this completed QTE.
        if (original == null || original.SessionId != source["sessionId"]?.GetValue<string>() ||
            original.RequestId != source["requestId"]?.GetValue<string>() ||
            original.TurnNumber != source["turnNumber"]?.GetValue<int>() ||
            original.Manifest.ManifestPayloadHash != source["snapshotToken"]?.GetValue<string>())
            return;
        var rollback = BuildValidatedRollbackSnapshot(original);
        if (HasRollbackCapability(rollback)) CleanupBackup(rollback!);
        await CleanupAcceptedTurnTerminalArtifactsAsync();
    }

    private async Task ProcessMortalProgressionAfterAcceptedTurnAsync()
    {
        if (_stateManager.CurrentState.IsInAfterlifeRealm)
            return;

        await ProcessStatsIncreasedAsync();
        await _charService.ComputeAndWriteAsync();
        await CheckLevelUpAsync();
    }

    /// <summary>
    /// Reads statsIncreased from status_changes.json, applies +1 with Training Cap,
    /// awards XP compensation if blocked, then clears the statsIncreased field.
    /// </summary>
    private async Task ProcessStatsIncreasedAsync()
    {
        try
        {
            var json = await _fs.ReadFileAsync("game_state/player/status_changes.json");
            if (json == null) return;

            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("statsIncreased", out var si)) return;

            // Parse stats array
            var statsToIncrease = new List<string>();
            if (si.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in si.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String)
                        statsToIncrease.Add(item.GetString() ?? "");
                }
            }

            if (statsToIncrease.Count == 0) return;

            var (applied, blocked) = await _charService.ApplyStatsIncreasedAsync(statsToIncrease.ToArray());

            // Award XP compensation for blocked stats
            if (blocked.Count > 0)
            {
                var expForNext = 100; // default
                var expJson = await _fs.ReadFileAsync("game_state/player/experience.json");
                if (expJson != null)
                {
                    try
                    {
                        using var expDoc = JsonDocument.Parse(expJson);
                        if (expDoc.RootElement.TryGetProperty("experienceForNextLevel", out var efn) &&
                            efn.ValueKind == JsonValueKind.Number)
                            expForNext = efn.GetInt32();
                    }
                    catch { /* use default */ }
                }
                var xpComp = Math.Max(25, (int)Math.Round(expForNext * 0.05));

                // Write compensation XP (will be picked up by state refresh)
                var compObj = new { experienceCompensation = xpComp * blocked.Count, reason = "Training Cap compensation" };
                _logger.LogInformation("Training Cap: {Count} стат заблокировано, XP компенсация: {XP}",
                    blocked.Count, xpComp * blocked.Count);
            }

            // Show notifications
            foreach (var stat in applied)
            {
                var ruName = Characteristics.RussianNames.GetValueOrDefault(stat, stat);
                AnsiConsole.MarkupLine($"  [green]📈 {Markup.Escape(ruName)} +1 (тренировка)[/]");
            }
            foreach (var stat in blocked)
            {
                var ruName = Characteristics.RussianNames.GetValueOrDefault(stat, stat);
                AnsiConsole.MarkupLine($"  [yellow]⚠ {Markup.Escape(ruName)}: Training Cap достигнут[/]");
            }

            // Clear statsIncreased after processing
            var dict = new Dictionary<string, object?>();
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (prop.Name == "statsIncreased") continue;
                dict[prop.Name] = JsonSerializer.Deserialize<object>(prop.Value.GetRawText());
            }

            await _fs.WriteFileAtomicAsync("game_state/player/status_changes.json",
                JsonSerializer.Serialize(dict, JsonOpts));
        }
        catch (Exception ex) when (ex is not CoordinatedStatePublicationUncertainException)
        {
            _logger.LogWarning(ex, "Ошибка обработки statsIncreased");
        }
    }

    /// <summary>
    /// Detects level-up by reading current level from player_status or experience.json
    /// and comparing with last known level. Grants 5 stat points on level-up.
    /// </summary>
    private async Task CheckLevelUpAsync()
    {
        try
        {
            var currentLevel = 1;

            // Check experience.json for level info (GM writes this)
            var expJson = await _fs.ReadFileAsync("game_state/player/experience.json");
            if (expJson != null)
            {
                using var doc = JsonDocument.Parse(expJson);
                if (CharacteristicsService.ReadAwardExperienceLevel(doc.RootElement) is { } level)
                    currentLevel = level;
            }

            // Also check player_status for level
            if (currentLevel <= 1)
            {
                var statusJson = await _fs.ReadFileAsync("game_state/core/player_status.json");
                if (statusJson != null)
                {
                    using var doc = JsonDocument.Parse(statusJson);
                    if (CharacteristicsService.ReadAwardStatusLevel(doc.RootElement) is { } level)
                        currentLevel = level;
                }
            }

            var awardedThroughLevel = await _charService.GetLevelUpStatPointsAwardedThroughLevelAsync();
            if (awardedThroughLevel <= 0)
            {
                var computedLevel = await ReadComputedCharacteristicsPlayerLevelAsync();
                var unspentStatPoints = await _charService.GetUnspentStatPoints();
                if (computedLevel >= currentLevel || (currentLevel > 1 && unspentStatPoints > 0))
                {
                    await _charService.MarkLevelUpStatPointsAwardedThroughLevelAsync(currentLevel);
                    awardedThroughLevel = currentLevel;
                }
            }

            var knownProcessedLevel = Math.Max(_lastKnownLevel, Math.Max(1, awardedThroughLevel));
            if (currentLevel > knownProcessedLevel)
            {
                var levelsGained = currentLevel - knownProcessedLevel;
                var totalPoints = levelsGained * 5;

                AnsiConsole.WriteLine();
                AnsiConsole.Write(new Rule("[gold1]⭐ ПОВЫШЕНИЕ УРОВНЯ![/]").RuleStyle("gold1"));
                AnsiConsole.MarkupLine($"  [bold yellow]Уровень {knownProcessedLevel} → {currentLevel}[/]");
                AnsiConsole.MarkupLine($"  [green]+{totalPoints} очков характеристик![/]");
                AnsiConsole.WriteLine();

                await _charService.AddStatPoints(totalPoints);
                await _charService.MarkLevelUpStatPointsAwardedThroughLevelAsync(currentLevel);
                _lastKnownLevel = currentLevel;

                // Offer stat distribution
                await ShowStatDistribution($"Повышение уровня! +{totalPoints} очков характеристик");
            }
            else
            {
                _lastKnownLevel = Math.Max(_lastKnownLevel, currentLevel);
            }
        }
        catch (Exception ex) when (ex is not CoordinatedStatePublicationUncertainException)
        {
            _logger.LogWarning(ex, "Ошибка проверки уровня");
        }
    }

    private async Task<int> ReadComputedCharacteristicsPlayerLevelAsync()
    {
        var json = await _fs.ReadFileAsync("game_state/player/computed_characteristics.json");
        if (string.IsNullOrWhiteSpace(json))
            return 0;

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("playerLevel", out var level) &&
                level.ValueKind == JsonValueKind.Number)
                return level.GetInt32();
        }
        catch
        {
            return 0;
        }

        return 0;
    }

    /// <summary>
    /// Checks for GM-triggered life transitions (death in mortal world → Chaos Sea).
    /// Sends life evaluation request to GM, waits for response with rewards, shows reward screen.
    /// </summary>
    private async Task<bool> CheckLifeTransitions(ValidatedPendingTurnSnapshotContext? acceptedTurnSnapshotContext = null)
    {
        return await SessionOperationContext.RunParticipatingCurrentSessionAsync(_fs, async () =>
        {
        var sessionGeneration = await CaptureCurrentSessionGenerationAsync();
        var transJson = await _fs.ReadFileAsync("game_state/control/life_transitions.json");
        if (transJson == null) return false;

        RollbackSnapshot? rollbackBackups = null;
        var localStateMutated = false;
        var manifestCreated = false;
        var requestDispatched = false;

        try
        {
            using var doc = JsonDocument.Parse(transJson);
            var root = doc.RootElement;

            // If TriggerLifeEnd is present, transition back to Chaos Sea
            if (!CanonicalStateNormalizer.TryReadCanonicalTriggerLifeEnd(root, out var reason, out var summary))
                return false;

            JsonObject? currentSoulStateRoot = null;
            var currentSoulStateJson = await _fs.ReadFileAsync("game_state/meta/soul_state.json");
            if (!string.IsNullOrWhiteSpace(currentSoulStateJson))
            {
                try
                {
                    currentSoulStateRoot = JsonNode.Parse(currentSoulStateJson) as JsonObject;
                }
                catch
                {
                    currentSoulStateRoot = null;
                }
            }

            var runtimeTriggerAuthority = acceptedTurnSnapshotContext == null
                ? await CanonicalStateNormalizer.ResolveLifecycleAuthorizedTriggerLifeEndFromPendingSnapshotAsync(
                    _fs,
                    transJson,
                    currentSoulStateRoot)
                : ResolveLifecycleAuthorizedTriggerLifeEndFromAcceptedSnapshotContext(
                    transJson,
                    currentSoulStateJson,
                    currentSoulStateRoot,
                    acceptedTurnSnapshotContext);
            if (!runtimeTriggerAuthority.IsAuthorized)
            {
                throw new TriggerLifeEndRuntimeContextException(runtimeTriggerAuthority.Description);
            }

            rollbackBackups = await CreatePreTurnBackup(DateTime.UtcNow.Ticks.ToString());

            // === PHASE 1: Death screen ===
            AnsiConsole.WriteLine();
            AnsiConsole.Write(new FigletText("Death").Color(Color.DarkRed).Centered());
            AnsiConsole.Write(new Rule("[yellow]💀 Конец смертной жизни[/]").RuleStyle("yellow"));

            if (!string.IsNullOrEmpty(reason))
                AnsiConsole.MarkupLine($"[yellow]Причина: {GameInterface.EscapeMarkup(reason)}[/]");
            if (!string.IsNullOrEmpty(summary))
                AnsiConsole.MarkupLine($"[dim]{GameInterface.EscapeMarkup(summary)}[/]");

            AnsiConsole.MarkupLine($"\n[grey]{_loc.T("press_any_key")}[/]");
            var deathPromptLines = new List<string>
            {
                "Смертная жизнь завершена."
            };
            if (!string.IsNullOrWhiteSpace(reason))
                deathPromptLines.Add($"Причина: {reason}");
            if (!string.IsNullOrWhiteSpace(summary))
                deathPromptLines.Add(summary);
            deathPromptLines.Add("Продолжите, чтобы перейти к Оценке Жизни.");
            ReadAgentConsoleKeyContinuation(
                "Конец смертной жизни",
                string.Join(Environment.NewLine, deathPromptLines),
                "life-transition-death",
                "Продолжить");

            // === PHASE 2: Capture pre-death state for reward comparison ===
            var preDeathInkFeathers = _stateManager.CurrentState.InkFeathers;
            var preDeathEnlightenment = _stateManager.CurrentState.EnlightenmentTier;
            var preDeathSoulStateJson = await _fs.ReadFileAsync("game_state/meta/soul_state.json");

            // Build life summary for Guardian knowledge persistence
            var lifeSummary = BuildLifeSummary(summary);

            // Mark end of mortal life in story
            localStateMutated = true;
            var deathState = _stateManager.CurrentState;
            var lifecycleMarker = string.Equals(reason, "Voluntary", StringComparison.OrdinalIgnoreCase)
                ? "VOLUNTARY_END"
                : "DEATH";
            await _storyService.AppendMarkerAsync(
                "Mortal World", deathState.Incarnation,
                lifecycleMarker, $"Конец смертной жизни. Причина: {reason}. {summary}");

            // === PHASE 3: Update realm and send life evaluation to GM ===
            var soulRealmTransition = await UpdateSoulStateRealmWithPublicationAsync(
                SoulRealmTransitionCause.MortalDeathToChaosSea,
                lifeSummary);
            if (!soulRealmTransition.IsCommitted)
                throw new InvalidOperationException("Не удалось безопасно обновить soul_state.currentRealm для перехода в Море Хаоса после завершения смертной жизни.");
            foreach (var publishedPath in soulRealmTransition.PublishedCanonicalPaths)
                rollbackBackups.ValidationSnapshotFiles.Add(publishedPath);
            await RefreshRuntimeStateAsync();
            _fs.ClearCurrentWorldLore();

            // Clean up transition signal BEFORE sending turn (avoid re-trigger)
            _fs.DeleteFile("game_state/control/life_transitions.json");
            ClearReadySignals();

            // Send life evaluation request to GM
            var evalRequest = new TurnRequest
            {
                SessionId = _gameLoop.SessionId,
                TurnNumber = _gameLoop.TurnNumber + 1,
                PlayerAction = "Душа покидает смертную оболочку. Начинается Оценка Жизни (Block 31.1). " +
                               "Рассчитай награду за прожитую жизнь: Чернильные Перья (формула из Block 31.1.2), " +
                               "обнови просветление (Block 31.1.3), запиши завершённую инкарнацию в metaStateUpdates. " +
                               "Создай Реликвии Души из значимых моментов жизни (Block 31.2). " +
                               "После оценки опиши возвращение в Море Хаоса к Хранителю. " +
                               $"Краткий итог жизни: {lifeSummary}",
                Timestamp = DateTime.UtcNow.ToString("o"),
                GameMode = "normal",
                SystemReminder = await BuildTurnSystemReminderAsync()
            };
            AttachFreshDiceAndGacha(evalRequest);
            evalRequest.ProgressionControl = await _progressionSchedule.BuildControlForNextTurnAsync("Chaos Sea");
            await CreateCanonicalBaselineSnapshotAsync(evalRequest, rollbackBackups, LifeEvaluationRewardAnalyzer.AutomaticLifeEvaluationSourceLabel);
            manifestCreated = true;

            ClearTransientOutputFiles();
            await _fs.WriteFileAtomicAsync("input/turn_request.json",
                JsonSerializer.Serialize(evalRequest, JsonOpts));
            requestDispatched = true;
            await InvokeSessionFinalizationCheckpointAsync(
                SessionFinalizationCheckpoint.LifeEvaluationRequestDispatchedBeforeWait);

            // Visual transition to Chaos Sea
            GameInterface.RenderRealmTransition(true, _inputSource);

            // === PHASE 4: Wait for GM response with life evaluation ===
            // Use raw wait — no turn increment, no recursive CheckLifeTransitions
            if (await WaitForGmResponseRaw())
            {
                var manifest = await LoadPendingTurnSnapshotManifestAsync();
                var snapshotContext = await LoadValidatedPendingTurnSnapshotContextAsync(manifest);
                var validationDisposition =
                    await ValidateAcceptedTurnOutcomeWithRepairLoopAsync(
                        "оценки жизни",
                        snapshotContext,
                        BuildValidatedRollbackSnapshot(snapshotContext),
                        _gameLoop.TurnNumber + 1,
                        evalRequest.ProgressionControl);
                if (validationDisposition !=
                    AcceptedTurnValidationDisposition.Accepted)
                {
                    if (PreserveAcceptedTurnForTreatmentPublicationRetry(
                            validationDisposition))
                    {
                        return true;
                    }
                    _fs.DeleteFile("ready/turn_complete.json");
                    await RollbackRejectedAcceptedTurnAsync(
                        BuildValidatedRollbackSnapshot(snapshotContext),
                        "[yellow]↩ Изменения мира не были приняты; состояние до хода восстановлено.[/]");
                    await CleanupPendingTurnSnapshotAsync();
                    return true;
                }

                await InvokeSessionFinalizationCheckpointAsync(
                    SessionFinalizationCheckpoint.RawAcceptedOutcomeValidatedBeforeLifeEvaluationFinalWrites);
                var evalResponse = await BuildGameResponseFromFiles();
                _gameLoop.IncrementTurn();
                _lastResponse = evalResponse;
                _pendingImagePrompt = evalResponse?.ImagePrompt;

                // Log the evaluation turn to story
                await _storyService.AppendTurnAsync(
                    _gameLoop.TurnNumber,
                    "Chaos Sea", 0,
                    "[LIFE_EVALUATION] Оценка прожитой жизни",
                    evalResponse?.Response,
                    "Море Хаоса",
                    await ExtractStoryEntityRefsAsync(
                        evalRequest.PlayerAction,
                        await BuildActiveGuardianStoryEntityRefsAsync()));

                // === PHASE 5: Show reward screen ===
                await ShowLifeEvaluationRewards(
                    preDeathInkFeathers,
                    preDeathEnlightenment,
                    preDeathSoulStateJson,
                    hasLifecycleAuthorizedTriggerLifeEnd: true);
                var guardianContext = await _afterlifeReturnGuardService.ReadActiveGuardianContextAsync();
                await _afterlifeReturnGuardService.ActivatePostLifeReturnAsync(
                    guardianContext.GuardianId,
                    guardianContext.GuardianName,
                    _gameLoop.TurnNumber);

                if (await CheckGmIncarnationTrigger(snapshotContext))
                    return true;
                await CleanupAcceptedTurnTerminalArtifactsAsync();
                return true;
            }
        }
        catch (SessionReplacedException)
        {
            throw;
        }
        catch (TriggerLifeEndRuntimeContextException ex)
        {
            if (!requestDispatched)
                await CleanupUndispatchedTransitionPrepAsync(rollbackBackups, localStateMutated, manifestCreated);

            HandleInvalidTriggerLifeEndRuntimeFailure(_fs, ex);
            AnsiConsole.MarkupLine("[red]⚠ Клиент отклонил некорректный TriggerLifeEnd и очистил game_state/control/life_transitions.json.[/]");
            AnsiConsole.MarkupLine($"[dim]{GameInterface.EscapeMarkup(ex.Message)}[/]");
        }
        catch (Exception ex) when (ex is not CoordinatedStatePublicationUncertainException)
        {
            if (!requestDispatched)
                await CleanupUndispatchedTransitionPrepAsync(rollbackBackups, localStateMutated, manifestCreated);
            AppendErrorLogEntry(_fs, ex);
            _logger.LogWarning(ex, "Ошибка обработки перехода жизни");
            AnsiConsole.MarkupLine("[red]⚠ Ошибка обработки перехода жизни записана в error_log.txt.[/]");
        }

        return requestDispatched || localStateMutated;
        });
    }

    internal static bool TryDescribeInvalidTriggerLifeEndRuntimeContext(
        string? preTriggerRealm,
        string? currentRealm,
        out string failureDescription)
    {
        if (!RealmSemantics.IsMortalRealm(preTriggerRealm))
        {
            failureDescription = string.IsNullOrWhiteSpace(preTriggerRealm)
                ? "Canonical TriggerLifeEnd runtime flow requires readable pre-turn mortal realm authority from pending snapshot soul_state."
                : $"Canonical TriggerLifeEnd runtime flow requires mortal pre-turn realm authority, but pending snapshot soul_state.currentRealm is '{preTriggerRealm}'.";
            return true;
        }

        if (RealmSemantics.IsAfterlifeRealm(currentRealm))
        {
            failureDescription =
                $"Canonical TriggerLifeEnd is present, but current soul_state.currentRealm is already '{currentRealm}' before runtime transition flow. Same-turn manual realm switch is invalid.";
            return true;
        }

        failureDescription = string.Empty;
        return false;
    }

    private CanonicalStateNormalizer.TriggerLifeEndAuthorityResolution ResolveLifecycleAuthorizedTriggerLifeEndFromAcceptedSnapshotContext(
        string? lifeTransitionsJson,
        string? currentSoulStateJson,
        JsonObject? currentSoulStateRoot,
        ValidatedPendingTurnSnapshotContext snapshotContext)
    {
        var currentRealm = currentSoulStateRoot != null
            ? CanonicalStateNormalizer.TryReadStrictCurrentRealm(currentSoulStateRoot)
            : CanonicalStateNormalizer.TryReadStrictCurrentRealm(currentSoulStateJson);
        var snapshotSoulStateJson = ReadPreTurnSnapshotFile(snapshotContext, "game_state/meta/soul_state.json");
        if (string.IsNullOrWhiteSpace(snapshotSoulStateJson))
        {
            return new CanonicalStateNormalizer.TriggerLifeEndAuthorityResolution(
                false,
                "missing_preturn_soul_snapshot",
                "Canonical TriggerLifeEnd authority requires validated pending snapshot game_state/meta/soul_state.json.",
                null,
                currentRealm);
        }

        return CanonicalStateNormalizer.ResolveLifecycleAuthorizedTriggerLifeEnd(
            lifeTransitionsJson,
            CanonicalStateNormalizer.TryReadStrictCurrentRealm(snapshotSoulStateJson),
            currentRealm);
    }

    internal static void HandleInvalidTriggerLifeEndRuntimeFailure(FileSystemManager fs, Exception ex)
    {
        AppendErrorLogEntry(fs, ex);
        if (fs.FileExists("game_state/control/life_transitions.json"))
            fs.DeleteFile("game_state/control/life_transitions.json");
    }

    private static bool TryReadStrictSoulStateCurrentRealm(JsonElement soulStateRoot, out string currentRealm)
    {
        currentRealm = string.Empty;

        if (soulStateRoot.ValueKind != JsonValueKind.Object ||
            !soulStateRoot.TryGetProperty("currentRealm", out var currentRealmNode) ||
            currentRealmNode.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        currentRealm = (currentRealmNode.GetString() ?? string.Empty).Trim();
        return !string.IsNullOrWhiteSpace(currentRealm);
    }

    /// <summary>
    /// Displays life evaluation rewards — comparing before/after soul state.
    /// </summary>
    private async Task ShowLifeEvaluationRewards(
        int preDeathInkFeathers,
        string preDeathEnlightenment,
        string? preDeathSoulStateJson,
        bool hasLifecycleAuthorizedTriggerLifeEnd)
    {
        // Re-read soul state for latest values (GM should have updated it)
        await RefreshRuntimeStateAsync();
        await _afterlifeArchiveCandidateService.RefreshFromCurrentStateAsync();
        var state = _stateManager.CurrentState;

        var newInkFeathers = state.InkFeathers;
        var newEnlightenment = state.EnlightenmentTier;
        var feathersEarned = newInkFeathers - preDeathInkFeathers;

        var relicCount = 0;
        var newRelics = new List<string>();
        var soulJson = await _fs.ReadFileAsync("game_state/meta/soul_state.json");
        if (LifeEvaluationRewardAnalyzer.TryComputeDelta(
                preDeathSoulStateJson,
                soulJson,
                hasLifecycleAuthorizedTriggerLifeEnd,
                out var rewardDelta,
                out _) &&
            rewardDelta != null)
        {
            feathersEarned = rewardDelta.InkFeathersEarned;
            newRelics = rewardDelta.NewRelics
                .Select(relic => string.IsNullOrWhiteSpace(relic.Rarity)
                    ? relic.Name
                    : $"{relic.Name} ({relic.Rarity})")
                .ToList();
            relicCount = rewardDelta.NewRelics.Count;
        }

        // Build reward panel
        SpectreConsoleSafe.Clear();
        AnsiConsole.Write(new FigletText("Life Evaluation").Color(Color.Gold1).Centered());
        AnsiConsole.Write(new Rule("[gold1]✦ Оценка Прожитой Жизни ✦[/]").RuleStyle("gold1"));
        AnsiConsole.WriteLine();

        // Show narrative response first (GM's evaluation text)
        if (_lastResponse != null && !string.IsNullOrEmpty(_lastResponse.Response))
        {
            AnsiConsole.Write(new Panel(new Markup(GameInterface.EscapeMarkup(_lastResponse.Response)))
            {
                Header = new PanelHeader(" 📜 Слова Высших Сил ", Justify.Center),
                Border = BoxBorder.Double,
                BorderStyle = new Style(Color.Gold1),
                Padding = new Padding(2, 1),
                Expand = true
            });
            AnsiConsole.WriteLine();
        }

        // Rewards table
        var rewardsTable = new Table()
            .Border(TableBorder.Rounded)
            .BorderColor(Color.Gold1)
            .Expand()
            .AddColumn(new TableColumn("[bold gold1]Награда[/]").NoWrap())
            .AddColumn(new TableColumn("[bold gold1]Значение[/]"));

        // Ink Feathers
        var featherColor = feathersEarned > 0 ? "green" : "yellow";
        var featherSign = feathersEarned > 0 ? "+" : "";
        rewardsTable.AddRow(
            "🪶 Чернильные Перья",
            $"[{featherColor}]{featherSign}{feathersEarned}[/]  [dim]({preDeathInkFeathers} → {newInkFeathers})[/]");

        // Enlightenment
        var enlChanged = !string.Equals(preDeathEnlightenment, newEnlightenment, StringComparison.OrdinalIgnoreCase);
        rewardsTable.AddRow(
            "✨ Просветление",
            enlChanged
                ? $"[green]{GameInterface.EscapeMarkup(preDeathEnlightenment)} → {GameInterface.EscapeMarkup(newEnlightenment)}[/]"
                : $"[dim]{GameInterface.EscapeMarkup(newEnlightenment)}[/]");

        // Soul Relics
        rewardsTable.AddRow(
            "💎 Реликвии Души",
            relicCount > 0 ? $"[cyan]+{relicCount} новых[/]" : "[dim]Новых реликвий нет[/]");

        // Lives lived
        rewardsTable.AddRow(
            "🔄 Инкарнация",
            $"[white]#{state.Incarnation}[/]  [dim]({_gameLoop.TurnNumber} ходов прожито)[/]");

        AnsiConsole.Write(rewardsTable);

        // Show new relics if any
        if (newRelics.Count > 0)
        {
            AnsiConsole.WriteLine();
            AnsiConsole.Write(new Rule("[cyan]💎 Реликвии[/]").RuleStyle("cyan"));
            foreach (var relic in newRelics)
                AnsiConsole.MarkupLine($"  [cyan]✦[/] {GameInterface.EscapeMarkup(relic)}");
        }

        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[dim]Вы вернулись в Море Хаоса. Ваш путь продолжается...[/]");
        AnsiConsole.MarkupLine($"\n[grey]{_loc.T("press_any_key")}[/]");
        var rewardPromptLines = new List<string>
        {
            "Оценка прожитой жизни завершена.",
            $"Чернильные Перья: {preDeathInkFeathers} -> {newInkFeathers} ({featherSign}{feathersEarned})",
            enlChanged
                ? $"Просветление: {preDeathEnlightenment} -> {newEnlightenment}"
                : $"Просветление: {newEnlightenment}",
            relicCount > 0
                ? $"Новые Реликвии Души: {relicCount}"
                : "Новых Реликвий Души нет",
            "Вы вернулись в Море Хаоса. Продолжите путь."
        };
        if (newRelics.Count > 0)
            rewardPromptLines.AddRange(newRelics.Select(relic => $"Реликвия: {relic}"));
        ReadAgentConsoleKeyContinuation(
            "Оценка прожитой жизни",
            string.Join(Environment.NewLine, rewardPromptLines),
            "life-evaluation-rewards",
            "Продолжить");
    }

    /// <summary>
    /// Checks for GM-initiated incarnation trigger.
    /// GM can write game_state/control/incarnation_trigger.json to send the player to Mortal World.
    /// </summary>
    private async Task<bool> CheckGmIncarnationTrigger(ValidatedPendingTurnSnapshotContext? acceptedTurnSnapshotContext = null)
    {
        return await SessionOperationContext.RunParticipatingCurrentSessionAsync(_fs, async () =>
        {
        var sessionGeneration = await CaptureCurrentSessionGenerationAsync();
        var triggerJson = await _fs.ReadFileAsync("game_state/control/incarnation_trigger.json");
        if (triggerJson == null) return false;
        var isShiningBootstrapHandoff = _stateManager.CurrentState.IsInShiningAbodePendingBootstrap;
        if (!_stateManager.CurrentState.IsInChaosSea && !isShiningBootstrapHandoff)
        {
            _fs.DeleteFile("game_state/control/incarnation_trigger.json");
            return false;
        }

        RollbackSnapshot? rollbackBackups = null;
        var localStateMutated = false;
        var manifestCreated = false;
        var requestDispatched = false;

        try
        {
            if (!IncarnationTriggerContract.TryParse(triggerJson, out var payload))
            {
                _fs.DeleteFile("game_state/control/incarnation_trigger.json");
                return false;
            }

            if (!await HasAcceptedTurnAuthorityForIncarnationTriggerAsync(payload, isShiningBootstrapHandoff, acceptedTurnSnapshotContext))
            {
                _logger.LogWarning("incarnation_trigger.json ignored because it is not backed by a validated accepted-turn authority context.");
                _fs.DeleteFile("game_state/control/incarnation_trigger.json");
                await CleanupPendingTurnSnapshotAsync();
                return false;
            }

            JsonObject? preparedShiningPackage = null;
            if (isShiningBootstrapHandoff)
            {
                preparedShiningPackage = await TryReadPreparedShiningPackageAsync();
                if (preparedShiningPackage == null)
                {
                    _logger.LogWarning("Shining pending-bootstrap handoff detected, but preparedIncarnationPackage is unreadable or invalid. Deleting stale incarnation trigger and preserving the package for repair.");
                    _fs.DeleteFile("game_state/control/incarnation_trigger.json");
                    return false;
                }
            }

            var rawReturnGuard = await _fs.ReadFileAsync(AfterlifeReturnGuardService.GuardPath);
            if (!isShiningBootstrapHandoff &&
                payload.IsGuardianForced &&
                !string.IsNullOrWhiteSpace(rawReturnGuard))
            {
                var guardSemanticState = AfterlifeReturnGuardService.Classify(rawReturnGuard, out var activeReturnGuard);
                if (guardSemanticState == AfterlifeReturnGuardSemanticState.BlockingInvalid)
                {
                    _logger.LogWarning(
                        "guardian_forced incarnation trigger ignored because afterlife_return_guard is invalid. Failing closed to preserve the protected return turn.");
                    _fs.DeleteFile("game_state/control/incarnation_trigger.json");
                    return false;
                }

                if (guardSemanticState == AfterlifeReturnGuardSemanticState.ActiveValid && activeReturnGuard != null)
                {
                    _logger.LogWarning(
                        "guardian_forced incarnation trigger ignored because afterlife_return_guard is still active (remainingProtectedTurns={Turns}).",
                        activeReturnGuard.RemainingProtectedTurns);
                    _fs.DeleteFile("game_state/control/incarnation_trigger.json");
                    return false;
                }
            }
            var worldDesc = payload.WorldDescription;
            var charDesc = payload.CharacterDescription;
            var circumstances = payload.Circumstances;

            // Show the GM-initiated incarnation banner
            SpectreConsoleSafe.Clear();
            AnsiConsole.Write(new FigletText("Soul Gates").Color(Color.Gold1).Centered());
            AnsiConsole.Write(payload.IsGuardianForced
                ? new Rule("[darkred]✦ Хранитель насильно распахивает Врата Души ✦[/]").RuleStyle("darkred")
                : new Rule("[gold1]✦ Врата Души открываются ✦[/]").RuleStyle("gold1"));
            AnsiConsole.WriteLine();
            if (payload.IsGuardianForced)
            {
                AnsiConsole.MarkupLine("[red]Враждебный Хранитель навязывает душе новое смертное воплощение.[/]");
                if (!string.IsNullOrWhiteSpace(payload.Reason))
                    AnsiConsole.MarkupLine($"[yellow]Причина санкции:[/] {GameInterface.EscapeMarkup(payload.Reason)}");
                if (!string.IsNullOrWhiteSpace(payload.ProvocationSummary))
                    AnsiConsole.MarkupLine($"[dim]Повод: {GameInterface.EscapeMarkup(payload.ProvocationSummary)}[/]");
            }
            else
            {
                AnsiConsole.MarkupLine("[yellow]Хранитель направляет вас через Врата Души в мир смертных...[/]");
            }

            if (!string.IsNullOrWhiteSpace(worldDesc))
                AnsiConsole.MarkupLine($"[dim]Мир: {GameInterface.EscapeMarkup(worldDesc)}[/]");
            if (!string.IsNullOrWhiteSpace(charDesc))
                AnsiConsole.MarkupLine($"[dim]Персонаж: {GameInterface.EscapeMarkup(charDesc)}[/]");
            if (!string.IsNullOrWhiteSpace(circumstances))
                AnsiConsole.MarkupLine($"[dim]Обстоятельства: {GameInterface.EscapeMarkup(circumstances)}[/]");

            AnsiConsole.WriteLine();
            AnsiConsole.MarkupLine($"[grey]{_loc.T("press_any_key")}[/]");
            var continuationLines = new List<string>
            {
                payload.IsGuardianForced
                    ? "Враждебный Хранитель навязывает душе новое смертное воплощение."
                    : "Хранитель направляет вас через Врата Души в мир смертных."
            };
            if (!string.IsNullOrWhiteSpace(worldDesc))
                continuationLines.Add($"Мир: {worldDesc}");
            if (!string.IsNullOrWhiteSpace(charDesc))
                continuationLines.Add($"Персонаж: {charDesc}");
            if (!string.IsNullOrWhiteSpace(circumstances))
                continuationLines.Add($"Обстоятельства: {circumstances}");
            continuationLines.Add("Нажмите продолжить, чтобы перейти к подготовке новой жизни.");
            ReadAgentConsoleKeyContinuation(
                "Врата Души открываются",
                string.Join(Environment.NewLine, continuationLines),
                "incarnation-trigger-gate-opened");

            // Build incarnation action from GM-provided data
            var parts = new List<string>
            {
                payload.IsGuardianForced
                    ? "Враждебный Хранитель насильно отправляет душу через Врата Души в тяжёлую смертную жизнь."
                    : isShiningBootstrapHandoff
                        ? "Сияющая Обитель передаёт frozen blessing package в mortal bootstrap следующей жизни."
                        : "Хранитель направляет душу через Врата Души в мир смертных."
            };
            if (payload.IsGuardianForced)
            {
                if (!string.IsNullOrWhiteSpace(payload.GuardianId))
                    parts.Add($"Источник санкции: guardianId={payload.GuardianId}.");
                if (!string.IsNullOrWhiteSpace(payload.Reason))
                    parts.Add($"Причина: {payload.Reason}.");
                if (!string.IsNullOrWhiteSpace(payload.ProvocationSummary))
                    parts.Add($"Провокация игрока: {payload.ProvocationSummary}.");
                if (!string.IsNullOrWhiteSpace(payload.SeverityBand))
                    parts.Add($"Тяжесть старта: {payload.SeverityBand}.");
            }
            if (!string.IsNullOrWhiteSpace(charDesc))
                parts.Add($"Персонаж: {charDesc}.");
            if (!string.IsNullOrWhiteSpace(worldDesc))
                parts.Add($"Мир: {worldDesc}.");
            if (!string.IsNullOrWhiteSpace(circumstances))
                parts.Add($"Обстоятельства: {circumstances}.");

            if (preparedShiningPackage?["selectedCards"] is JsonArray selectedCards && selectedCards.Count > 0)
            {
                parts.Add($"Frozen Shining package несёт {selectedCards.Count} blessing card(s) в следующий mortal bootstrap.");
                foreach (var card in selectedCards.OfType<JsonObject>())
                {
                    var cardId = GetNodeString(card["cardId"]);
                    var displayName = GetNodeString(card["displayName"]);
                    var displaySummary = GetNodeString(card["displaySummary"]);
                    var blessingLabel = !string.IsNullOrWhiteSpace(displayName)
                        ? displayName
                        : cardId;
                    if (!string.IsNullOrWhiteSpace(blessingLabel) || !string.IsNullOrWhiteSpace(displaySummary))
                    {
                        var identity = string.IsNullOrWhiteSpace(cardId) || string.Equals(cardId, blessingLabel, StringComparison.OrdinalIgnoreCase)
                            ? string.Empty
                            : $" ({cardId})";
                        parts.Add($"Shining blessing: {blessingLabel}{identity} — {displaySummary}".TrimEnd(' ', '—'));
                    }
                }
            }

            rollbackBackups = await CreatePreTurnBackup(DateTime.UtcNow.Ticks.ToString());

            // Each incarnation must create a fresh mortal-world lore set.
            _fs.ClearCurrentWorldLore();
            await _afterlifeReturnGuardService.ClearAsync();
            if (preparedShiningPackage != null)
                await ApplyPreparedShiningPackageToPendingWorldSetupAsync(preparedShiningPackage);

            // Update soul state: switch realm to Mortal World and increment incarnation
            localStateMutated = true;
            var newIncarnationNumber = _stateManager.CurrentState.Incarnation + 1;
            var mortalBootstrapTurnNumber = checked(_gameLoop.TurnNumber + 1);

            if (!await UpdateSoulStateRealm(
                    SoulRealmTransitionCause.IncarnationToMortalWorld))
                throw new InvalidOperationException("Не удалось безопасно обновить soul_state.currentRealm для начала новой смертной жизни.");
            await RefreshRuntimeStateAsync();
            await _rivalSoulArcService.ResetForNewLifeAsync();
            await _guardianCorrectionService.ApplyForNewLifeAsync(
                newIncarnationNumber,
                mortalBootstrapTurnNumber);
            await GuardianAbodeResidentRequestState.EnsureManifestationRequestForCurrentIncarnationAsync(_fs, "Mortal World");

            // Narrative/economic player status is separate from the canonical
            // health/energy/poise resource ledger initialized below.
            var status = MortalBootstrapStateBuilder.BuildFreshPlayerStatus();
            await _fs.WriteFileAtomicAsync("game_state/core/player_status.json",
                status.ToJsonString(JsonOpts));

            if (preparedShiningPackage != null)
            {
                var blessingResult = await ShiningBlessingEffectState.MaterializeForBootstrapAsync(
                    _fs,
                    preparedShiningPackage,
                    newIncarnationNumber);
                if (!blessingResult.Success)
                {
                    _logger.LogWarning("Не удалось materialize pendingShiningBlessingEffects during bootstrap: {ErrorMessage}", blessingResult.ErrorMessage);
                    await CleanupUndispatchedTransitionPrepAsync(rollbackBackups, localStateMutated, manifestCreated);
                    AnsiConsole.MarkupLine("[red]⚠ Bootstrap Сияющей Обители остановлен: blessing package не удалось безопасно материализовать.[/]");
                    AnsiConsole.MarkupLine("[yellow]preparedIncarnationPackage и incarnation_trigger сохранены для repair/retry; смертный bootstrap не отправлен.[/]");
                    return false;
                }
                else if (blessingResult.SummaryLines.Count > 0)
                {
                    foreach (var line in blessingResult.SummaryLines)
                        parts.Add($"Blessing effect: {line}");

                    AnsiConsole.MarkupLine("[gold1]✨ Благословения Сияющей Обители активированы:[/]");
                    foreach (var line in blessingResult.SummaryLines)
                        AnsiConsole.MarkupLine($"  [gold1]•[/] {Markup.Escape(line)}");
                    AnsiConsole.WriteLine();
                }
            }

            // Mark new incarnation in story
            await _storyService.AppendMarkerAsync(
                "Chaos Sea", 0,
                "INCARNATION", $"Душа воплощается в новую смертную жизнь. Инкарнация #{newIncarnationNumber}.",
                await BuildGuardianStoryEntityRefsAsync(payload.GuardianId));

            // Initialize characteristics for new incarnation
            await _charService.InitializeForNewIncarnation();
            var memoryLegacySummary = await ApplyPendingMemoryLegacyForIncarnationAsync();
            if (!string.IsNullOrWhiteSpace(memoryLegacySummary))
            {
                AnsiConsole.MarkupLine($"[magenta]🧠 Наследие Памяти:[/] {Markup.Escape(memoryLegacySummary)}");
                AnsiConsole.WriteLine();
                parts.Add($"Активировано Наследие Памяти: {memoryLegacySummary}.");
            }
            var shiningMemorySelection = await ConsumePendingShiningMemorySelectionAsync();
            if (!shiningMemorySelection.Success)
            {
                _logger.LogWarning(
                    "Mortal bootstrap stopped because pending Shining memory selection could not be committed atomically.");
                await CleanupUndispatchedTransitionPrepAsync(
                    rollbackBackups,
                    localStateMutated,
                    manifestCreated);
                AnsiConsole.MarkupLine("[red]⚠ Mortal bootstrap остановлен: выбор эхо-памяти не удалось безопасно зафиксировать.[/]");
                AnsiConsole.MarkupLine("[yellow]Состояние восстановлено; pending выбор сохранён для repair/retry.[/]");
                return false;
            }
            if (!string.IsNullOrWhiteSpace(shiningMemorySelection.Summary))
            {
                parts.Add(
                    $"Выбрана эхо-память Сияющей Обители: {shiningMemorySelection.Summary}.");
            }
            await ShowStatDistribution("Новая инкарнация — распределите начальные очки характеристик");
            await CapturePendingMemoryLegacyApplicationAuditAsync();

            // Send incarnation turn to GM
            var request = new TurnRequest
            {
                SessionId = _gameLoop.SessionId,
                TurnNumber = mortalBootstrapTurnNumber,
                PlayerAction = string.Join(" ", parts),
                Timestamp = DateTime.UtcNow.ToString("o"),
                GameMode = "normal",
                SystemReminder = await BuildTurnSystemReminderAsync(
                    "MORTAL BOOTSTRAP BASELINE: this is the first Mortal World turn of a new incarnation. The client wrote a setting-neutral empty world map, pending current-location root, and empty location identity index; no Mortal location exists yet. Read game_state/control/mortal_bootstrap_scaffold.json and satisfy locationMaterializationRequest through the ordinary complete currentLocationData/worldMapUpdates materialization routes. Never copy reserved permanent IDs into raw GM output. Materialize every first-turn actor with the complete actor envelope because no bootstrap actor is grandfathered by the baseline. Use canonical turn anchors exactly like #[3]. text for location/quest logs, do not write #3 - date, and do not edit client-owned control, identity-index, receipt, seal, or guardian-correction fields.")
            };
            AttachFreshDiceAndGacha(request);
            request.ProgressionControl = await _progressionSchedule.BuildControlForNextTurnAsync("Mortal World");
            await WriteMortalBootstrapBaselineAsync(
                rollbackBackups,
                newIncarnationNumber,
                request.TurnNumber,
                charDesc,
                worldDesc,
                circumstances);
            await WriteMortalBootstrapScaffoldAsync(
                rollbackBackups,
                request,
                newIncarnationNumber,
                charDesc,
                worldDesc,
                circumstances);
            await CreateCanonicalBaselineSnapshotAsync(request, rollbackBackups, "GM-инициированного воплощения");
            manifestCreated = true;
            ClearTransientOutputFiles();
            await _fs.WriteFileAtomicAsync("input/turn_request.json",
                JsonSerializer.Serialize(request, JsonOpts));
            requestDispatched = true;

            // Clean up trigger file
            _fs.DeleteFile("game_state/control/incarnation_trigger.json");
            ClearReadySignals();

            // Visual transition
            GameInterface.RenderRealmTransition(false, _inputSource);

            // Wait for GM response describing the new mortal world
            if (!await WaitForGmResponse())
            {
                SetIncarnationBootstrapFailureResponse(worldDesc, charDesc);
                return false;
            }

            await RefreshRuntimeStateAsync();
            await _worldDirectiveService.MaterializePendingToActiveAsync(worldDesc, circumstances);
            if (preparedShiningPackage != null)
                await ClearPreparedShiningPackageAfterBootstrapAsync();

            return true;
        }
        catch (SessionReplacedException ex)
        {
            _pendingMemoryLegacyAwaitingConsumption = false;
            _logger.LogInformation(
                ex,
                "GM repair старого воплощения прерван после замены поколения game_session; переходные файлы новой сессии не изменяются.");
            await RebindRuntimeAfterSessionReplacementAsync();
            return false;
        }
        catch (Exception ex) when (ex is not CoordinatedStatePublicationUncertainException)
        {
            _pendingMemoryLegacyAwaitingConsumption = false;
            if (!requestDispatched)
                await CleanupUndispatchedTransitionPrepAsync(rollbackBackups, localStateMutated, manifestCreated);
            LogError(ex);
            if (isShiningBootstrapHandoff)
                _logger.LogWarning("Shining bootstrap handoff failed before dispatch; preserving incarnation_trigger.json and preparedIncarnationPackage for repair/retry.");
            else
                _fs.DeleteFile("game_state/control/incarnation_trigger.json");
            return requestDispatched;
        }
        });
    }

    private void SetIncarnationBootstrapFailureResponse(string? worldDescription, string? characterDescription)
    {
        var details = new List<string>
        {
            "Воплощение не завершилось: мастеру не удалось подготовить смертную жизнь так, чтобы она прошла проверку мира.",
            "Состояние возвращено в Море Хаоса; смертный персонаж ещё не создан."
        };
        if (!string.IsNullOrWhiteSpace(characterDescription))
            details.Add($"Запрошенный персонаж: {characterDescription}");
        if (!string.IsNullOrWhiteSpace(worldDescription))
            details.Add($"Запрошенный мир: {worldDescription}");
        details.Add("Можно попробовать открыть Врата Души заново или уточнить запрос на воплощение.");

        _lastResponse = new GameResponse
        {
            Response = string.Join(Environment.NewLine + Environment.NewLine, details),
            DialogueOptions =
            [
                new DialogueOption
                {
                    Text = "Попробовать открыть Врата Души заново",
                    InputValue = "/воплотиться",
                    Category = "system"
                }
            ]
        };
        _pendingImagePrompt = null;
    }

    private async Task WriteMortalBootstrapBaselineAsync(
        RollbackSnapshot? rollbackSnapshot,
        int incarnationNumber,
        int turnNumber,
        string? characterDescription,
        string? worldDescription,
        string? startingCircumstances)
    {
        var existingResourceBeforeImages = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            [ResourceMaterializationContract.DefinitionsPath] =
                await _fs.ReadFileAsync(ResourceMaterializationContract.DefinitionsPath),
            [ResourceMaterializationContract.StatePath] =
                await _fs.ReadFileAsync(ResourceMaterializationContract.StatePath),
            [ResourceMaterializationContract.HistoryPath] =
                await _fs.ReadFileAsync(ResourceMaterializationContract.HistoryPath)
        };
        var definitionsResult = ResourceDefinitionCatalog.ParseCanonical(
            existingResourceBeforeImages[ResourceMaterializationContract.DefinitionsPath],
            allowMissingPristine: false);
        if (definitionsResult.Catalog == null || definitionsResult.Issues.Count != 0)
        {
            throw new InvalidDataException(
                "Mortal resource bootstrap requires the existing sealed resource catalog.");
        }
        var existingStateResult = ResourceStateContract.ParseCanonical(
            existingResourceBeforeImages[ResourceMaterializationContract.StatePath],
            definitionsResult.Catalog,
            allowMissingPristine: false);
        var existingHistoryResult = ResourceHistoryState.ParseCanonical(
            existingResourceBeforeImages[ResourceMaterializationContract.HistoryPath],
            definitionsResult.Catalog,
            allowMissingPristine: false);
        if (existingStateResult.Ledger == null || existingHistoryResult.History == null ||
            existingStateResult.Issues.Count != 0 || existingHistoryResult.Issues.Count != 0 ||
            existingHistoryResult.History.ValidateStateAgreement(
                existingStateResult.Ledger).Count != 0)
        {
            throw new InvalidDataException(
                "Mortal resource bootstrap requires one valid existing state/history authority.");
        }
        var existingQuartet = await CanonicalResourceQuartetTransaction
            .ComposeExistingSessionAsync(
                definitionsResult.Catalog,
                existingStateResult.Ledger,
                existingHistoryResult.History,
                existingStateResult.Ledger,
                existingHistoryResult.History,
                _fs.ReadFileAsync,
                existingResourceBeforeImages,
                new Dictionary<string, string>(StringComparer.Ordinal));
        if (existingQuartet.Projection == null)
        {
            throw new InvalidDataException(
                "Mortal resource bootstrap requires exact existing owner authority: " +
                string.Join(
                    "; ",
                    existingQuartet.Issues.Select(static issue =>
                        issue.Code ?? issue.Message)));
        }

        var computedCharacteristics = await _charService.ComputeAsync();
        int Permanent(string characteristic) =>
            computedCharacteristics.Stats.TryGetValue(characteristic, out var value)
                ? value.PermanentlyModified
                : throw new InvalidDataException(
                    $"Mortal resource bootstrap requires permanent characteristic '{characteristic}'.");
        var resourceBootstrap = ResourceBootstrapStateBuilder.BuildMortalPlayer(
            definitionsResult.Catalog,
            existingStateResult.Ledger,
            existingHistoryResult.History,
            incarnationNumber,
            turnNumber,
            Permanent(Characteristics.Strength),
            Permanent(Characteristics.Constitution),
            Permanent(Characteristics.Intelligence),
            Permanent(Characteristics.Wisdom),
            Permanent(Characteristics.Faith));
        if (!resourceBootstrap.IsValid ||
            resourceBootstrap.Definitions == null ||
            resourceBootstrap.State == null ||
            resourceBootstrap.History == null)
        {
            throw new InvalidDataException(
                "Mortal resource bootstrap failed: " +
                string.Join(
                    "; ",
                    resourceBootstrap.Issues.Select(static issue =>
                        issue.Code ?? issue.Message)));
        }

        var files = MortalBootstrapStateBuilder.BuildFreshMortalBootstrapFiles(
            incarnationNumber,
            turnNumber,
            characterDescription,
            worldDescription,
            startingCircumstances,
            DateTimeOffset.UtcNow);
        var projectedDocuments = files.ToDictionary(
            static pair => pair.Key,
            static pair => pair.Value.ToJsonString(JsonOpts),
            StringComparer.Ordinal);

        foreach (var (path, json) in files)
        {
            if (string.Equals(
                    path,
                    ResourceMaterializationContract.DefinitionsPath,
                    StringComparison.Ordinal) ||
                string.Equals(
                    path,
                    ResourceMaterializationContract.StatePath,
                    StringComparison.Ordinal) ||
                string.Equals(
                    path,
                    ResourceMaterializationContract.HistoryPath,
                    StringComparison.Ordinal))
            {
                continue;
            }
            if (existingQuartet.Projection.BeforeImages.ContainsKey(path))
                continue;
            if (string.Equals(path, "lore/codex_entries.json", StringComparison.OrdinalIgnoreCase))
                await MergeMortalBootstrapCodexEntriesAsync(json);
            else
                await _fs.WriteFileAtomicAsync(path, json.ToJsonString(JsonOpts));

            RegisterMortalBootstrapSnapshotFile(rollbackSnapshot, path);
        }

        var resourceFiles = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [ResourceMaterializationContract.DefinitionsPath] =
                resourceBootstrap.Definitions.ToCanonicalJson(),
            [ResourceMaterializationContract.StatePath] =
                resourceBootstrap.State.ToCanonicalJson(),
            [ResourceMaterializationContract.HistoryPath] =
                resourceBootstrap.History.ToCanonicalJson()
        };
        var finalQuartet = await CanonicalResourceQuartetTransaction
            .ComposeExistingSessionAsync(
                resourceBootstrap.Definitions,
                existingStateResult.Ledger,
                existingHistoryResult.History,
                resourceBootstrap.State,
                resourceBootstrap.History,
                _fs.ReadFileAsync,
                existingQuartet.Projection.BeforeImages,
                projectedDocuments);
        if (finalQuartet.Projection == null)
        {
            throw new InvalidDataException(
                "Mortal resource owner-authority bootstrap failed: " +
                string.Join(
                    "; ",
                    finalQuartet.Issues.Select(static issue =>
                        issue.Code ?? issue.Message)));
        }
        var resourceWrites = new List<CoordinatedStateWriteHelper.PlannedWrite>();
        foreach (var (path, json) in resourceFiles)
        {
            resourceWrites.Add(new CoordinatedStateWriteHelper.PlannedWrite(
                path,
                finalQuartet.Projection.BeforeImages[path],
                json,
                RequireCurrentBaseline: true));
        }
        foreach (var (path, json) in projectedDocuments)
        {
            if (!finalQuartet.Projection.BeforeImages.TryGetValue(path, out var previous) ||
                resourceFiles.ContainsKey(path))
            {
                continue;
            }
            resourceWrites.Add(new CoordinatedStateWriteHelper.PlannedWrite(
                path,
                previous,
                json,
                RequireCurrentBaseline: true));
        }
        CanonicalResourceQuartetTransaction.AddAuthorityWriteAndGlobalGuards(
            resourceWrites,
            finalQuartet.Projection);
        if (!await CoordinatedStateWriteHelper.TryCommitAsync(
                _fs,
                resourceWrites.ToArray()))
        {
            throw new IOException(
                "Mortal resource quartet changed during atomic bootstrap publication.");
        }
        foreach (var path in resourceWrites
                     .Where(static write => !write.GuardOnly)
                     .Select(static write => write.Path))
        {
            RegisterMortalBootstrapSnapshotFile(rollbackSnapshot, path);
        }

        foreach (var localClientOwnedFile in new[]
                 {
                     "game_state/core/player_status.json",
                     "game_state/inventory/items.json",
                     "game_state/world/guardian_corrections.json"
                 })
        {
            if (_fs.FileExists(localClientOwnedFile))
                RegisterMortalBootstrapSnapshotFile(rollbackSnapshot, localClientOwnedFile);
        }
    }

    private async Task MergeMortalBootstrapCodexEntriesAsync(JsonObject bootstrapCodex)
    {
        var mergedEntries = new JsonArray();
        var seenEntryIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddEntries(JsonObject? root)
        {
            if (root?["entries"] is not JsonArray entries)
                return;

            foreach (var entry in entries.OfType<JsonObject>())
            {
                var entryId = GetNodeString(entry["entryId"]);
                if (!string.IsNullOrWhiteSpace(entryId) && !seenEntryIds.Add(entryId))
                    continue;

                mergedEntries.Add(entry.DeepClone());
            }
        }

        if (await _fs.ReadFileAsync("lore/codex_entries.json") is { } existingJson)
        {
            try
            {
                AddEntries(JsonNode.Parse(existingJson) as JsonObject);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Не удалось прочитать существующий lore/codex_entries.json при Mortal bootstrap merge.");
            }
        }

        AddEntries(bootstrapCodex);

        var mergedRoot = new JsonObject
        {
            ["entries"] = mergedEntries,
            ["totalEntries"] = mergedEntries.Count,
            ["categories"] = BuildCodexCategoryCountsForEntries(mergedEntries)
        };
        await _fs.WriteFileAtomicAsync("lore/codex_entries.json", mergedRoot.ToJsonString(JsonOpts));
    }

    private static JsonObject BuildCodexCategoryCountsForEntries(JsonArray entries)
    {
        var order = new[]
        {
            "cosmology",
            "geography",
            "history",
            "cultures",
            "creatures",
            "characters",
            "artifacts",
            "factions",
            "magic",
            "other"
        };
        var counts = order.ToDictionary(category => category, _ => 0, StringComparer.OrdinalIgnoreCase);

        foreach (var entry in entries.OfType<JsonObject>())
        {
            var category = GetNodeString(entry["category"]);
            if (string.IsNullOrWhiteSpace(category))
                continue;

            if (counts.ContainsKey(category))
                counts[category]++;
            else
                counts["other"]++;
        }

        var root = new JsonObject();
        foreach (var category in order)
            root[category] = counts[category];
        return root;
    }

    private static void RegisterMortalBootstrapSnapshotFile(RollbackSnapshot? rollbackSnapshot, string path)
    {
        if (rollbackSnapshot == null || string.IsNullOrWhiteSpace(path))
            return;

        rollbackSnapshot.ValidationSnapshotFiles.Add(path);
    }

    private async Task WriteMortalBootstrapScaffoldAsync(
        RollbackSnapshot? rollbackSnapshot,
        TurnRequest request,
        int incarnationNumber,
        string? characterDescription,
        string? worldDescription,
        string? startingCircumstances)
    {
        var idSuffix = $"life_{Math.Max(incarnationNumber, 1):D3}";
        var requiredMortalBootstrapFiles = new JsonArray
        {
            "lore/current_world/world_setting.json",
            "lore/current_world/geography.json",
            "lore/current_world/history.json",
            "lore/current_world/cultures.json",
            "lore/current_world/threats.json",
            "lore/codex_entries.json",
            "game_state/world/current_location.json",
            "game_state/world/world_map.json",
            MortalLocationIdentityState.StatePath,
            "game_state/world/world_events.json",
            "game_state/inventory/items.json",
            "game_state/player/experience.json",
            "game_state/player/skills_active.json",
            "game_state/player/skills_passive.json",
            "game_state/player/skill_mastery.json",
            "game_state/factions/faction_core.json"
        };
        var preMaterializedBaselineFiles = new JsonArray
        {
            "lore/current_world/world_setting.json",
            "lore/current_world/geography.json",
            "lore/current_world/history.json",
            "lore/current_world/cultures.json",
            "lore/current_world/threats.json",
            "lore/codex_entries.json",
            "game_state/world/current_location.json",
            "game_state/world/world_map.json",
            MortalLocationIdentityState.StatePath,
            "game_state/world/world_events.json",
            "game_state/inventory/items.json",
            "game_state/player/experience.json",
            "game_state/player/skills_active.json",
            "game_state/player/skills_passive.json",
            "game_state/player/skill_mastery.json",
            "game_state/factions/faction_core.json",
            "game_state/factions/faction_resources.json",
            "game_state/quests/regular_quests.json"
        };

        var root = new JsonObject
        {
            ["schemaVersion"] = 1,
            ["purpose"] = "fresh_mortal_world_bootstrap",
            ["authority"] = "client-authored harness contract; Mortal mechanics become authoritative only through explicit structured GM declarations and canonical GM state",
            ["baselineMaterializedBeforeDispatch"] = true,
            ["gmWorkflow"] = "The client wrote only a setting-neutral structural baseline and saved it into pending_turn_snapshot. No Mortal location exists until the GM satisfies locationMaterializationRequest through the ordinary complete materialization routes. The client does not assign a default level, XP threshold, carrying capacity, faction resources, influence, control, or universal power profile. playerAuthoredStart is narrative context, not mechanical authority. Record every chosen skill, item, actor capability, resource, money, progression, carrying rule, and faction mechanic in structuredGmAuthority and write the matching complete canonical GM output. Every actor and location first created on this turn requires its complete materialization envelope.",
            ["sessionId"] = request.SessionId,
            ["requestId"] = request.RequestId,
            ["turnNumber"] = request.TurnNumber,
            ["incarnationNumber"] = incarnationNumber,
            ["createdAtUtc"] = DateTime.UtcNow.ToString("o"),
            ["playerAuthoredStart"] = new JsonObject
            {
                ["characterDescription"] = characterDescription ?? string.Empty,
                ["worldDescription"] = worldDescription ?? string.Empty,
                ["startingCircumstances"] = startingCircumstances ?? string.Empty
            },
            ["locationMaterializationRequest"] =
                MortalBootstrapLocationScaffold.CreatePendingRequest(
                    incarnationNumber,
                    request.SessionId,
                    request.RequestId,
                    request.TurnNumber),
            ["structuredGmAuthority"] = new JsonObject
            {
                ["authoritySource"] = "explicit_structured_gm_output_only",
                ["authoredBy"] = "GM",
                ["proseIsMechanicalAuthority"] = false,
                ["rule"] = "The client leaves these arrays empty and creates no skills, items, NPCs, capabilities, money, progression values, carrying values, faction resources, influence, control, or universal power profile. The GM may add entries only as explicit setting-aware decisions and must write matching canonical state; never derive mechanics through client keyword or prose matching. playerProgression, carryingRules, and factionMechanics entries require canonicalPath plus a non-empty values object that exactly repeats every authorized canonical value.",
                ["authorityRecordContract"] = new JsonObject
                {
                    ["playerProgression"] = "canonicalPath must equal game_state/player/experience.json; values must bind every progression field written there.",
                    ["carryingRules"] = "canonicalPath must equal game_state/inventory/items.json; values must bind maxWeight and totalWeight when written.",
                    ["factionMechanics"] = "canonicalPath must identify faction_core.json, faction_resources.json, or current_location.json; factionId and values must bind every faction mechanic written on that surface.",
                    ["requiredFields"] = new JsonArray("canonicalPath", "values"),
                    ["valuesRule"] = "values must be a non-empty object with exact JSON values. Empty objects, reason-only records, unrelated paths, and prose do not authorize mechanics."
                },
                ["playerSkills"] = new JsonArray(),
                ["inventoryItems"] = new JsonArray(),
                ["actorCapabilities"] = new JsonArray(),
                ["resources"] = new JsonArray(),
                ["playerProgression"] = new JsonArray(),
                ["carryingRules"] = new JsonArray(),
                ["factionMechanics"] = new JsonArray()
            },
            ["worldEventRequirements"] = new JsonObject
            {
                ["minimumCount"] = 1,
                ["requiredEventIds"] = new JsonArray($"world_event_{idSuffix}_opening"),
                ["rule"] = "Preserve the client-authored opening event in game_state/world/world_events.json and enrich it when useful; do not leave /новости_мира empty after bootstrap."
            },
            ["requiredMortalBootstrapFiles"] = requiredMortalBootstrapFiles,
            ["preMaterializedBaselineFiles"] = preMaterializedBaselineFiles,
            ["factionRequirements"] = new JsonObject
            {
                ["bootstrapCollectionStartsEmpty"] = true,
                ["creationRule"] = "Do not create a faction from playerAuthoredStart vocabulary. A GM-created faction uses a complete canonical record, and every numeric/resource/control mechanic must be bound by structuredGmAuthority.factionMechanics."
            },
            ["sceneAnchorRequirements"] = new JsonObject
            {
                ["materializeActionableStartingProps"] = true,
                ["startingItemOrPropIfNarrated"] = "If narration gives the player an inspectable object, sealed container, letter, weapon, clue, or tool, create or reference a matching canonical inventory/storage/location object.",
                ["navigationScaffoldRule"] = "Materialize the reserved visited start through currentLocationData. Either materialize the reserved complete neighbor plus one directed newLinks entry, or leave the possible exit narrative-only without any neighbor/link identity, endpoint, coordinate, or canonical entry. Reservations constrain identity and coordinates but do not supply setting-owned semantics.",
                ["actorRule"] = "Use semantic GM judgment over the complete setting and scene. When a non-player actor becomes concrete, author the complete setting-appropriate actor and materialization envelope; never ask the client to derive an actor from vocabulary."
            },
            ["trainingAuthoringGuidance"] = new JsonObject
            {
                ["purpose"] = "When GM semantic reasoning establishes an available teacher, make that actor usable through /обучение instead of mentioning training only in prose.",
                ["authorityRule"] = "Do not treat words in playerAuthoredStart as structured capability declarations. A required teacher exists only after the GM explicitly records canTeach in structuredGmAuthority.actorCapabilities; otherwise the GM decides from the setting and writes the complete actor without client inference.",
                ["requiredNpcShape"] = "The relevant NPC in NPCsInScene/UpdateNPCs must include teacherProfile with canTeach=true. Do not advertise paid training only in prose.",
                ["requiredTeacherProfileFields"] = new JsonArray
                {
                    "canTeach",
                    "relationshipLevel",
                    "summary",
                    "skills"
                },
                ["teacherProfileSkillMinimum"] = new JsonArray
                {
                    "skillId",
                    "skillName",
                    "displayName",
                    "skillKind",
                    "masteryLevel"
                },
                ["showcaseLifecycle"] = "It is acceptable to omit trainingShowcase on the bootstrap turn: /обучение will then create game_state/control/pending_training_showcase_requests.json for a fresh mortal_teacher_showcase. It is not acceptable to omit teacherProfile for a narrated trainer.",
                ["sourceCapRule"] = "Every future trainingShowcase offer sourceCap must be no higher than the matching teacherProfile.skills[] masteryLevel/currentMasteryLevel/maxMasteryLevel for that skill.",
                ["playerFacingRule"] = "If the scene tells the player they can pay for a lesson, the /обучение command must list that teacher or a pending request for that teacher."
            },
            ["canonicalShapeHints"] = new JsonObject
            {
                ["npcCoreMinimum"] = new JsonObject
                {
                    ["targetFile"] = "game_state/npcs/npc_core.json",
                    ["allowedTopLevelCollections"] = new JsonArray
                    {
                        "NPCsInScene",
                        "NPCsRenameData",
                        "UpdateNPCs",
                        "UpdateNpcTradeInventoryReceipts",
                        "trainingPurchaseReceipts"
                    },
                    ["forbiddenTopLevelKeysInNpcCore"] = new JsonArray
                    {
                        "schemaVersion",
                        "npcs",
                        "npcInteractionJournalUpdates",
                        "NPCJournals",
                        "NPCQuestUpdates",
                        "NPCRelationshipUpdates"
                    },
                    ["requiredSceneNpcFields"] = new JsonArray
                    {
                        "npcId",
                        "npcName",
                        "name",
                        "role",
                        "race",
                        "class",
                        "appearanceDescription",
                        "history",
                        "worldview",
                        "personalityArchetype",
                        "culturalStance",
                        "level",
                        "experience",
                        "experienceForNextLevel",
                        "relationshipLevel",
                        "attitude",
                        "initialLocationId",
                        "currentLocationId",
                        "currentLocationName",
                        "goals",
                        "relationshipLock",
                        "personalityTraits",
                        "progressionTrackers"
                    },
                    ["sceneNpcLocationRule"] = "For NPCsInScene in a known current location, set currentLocationId to currentLocationData.locationId and initialLocationId to JSON null. For NPCsInScene in a same-turn new location, set initialLocationId to currentLocationData.initialId/newLocations.initialId and currentLocationId to JSON null. Always keep currentLocationName as the visible current location name.",
                    ["offscreenSceneActorRule"] = "NPCsInScene is only for actors physically present in currentLocationData. Offscreen voices, voices behind a door, guards in an unmaterialized nearby place, and route or exit pressure are not NPCsInScene for the current room; keep them in narrative, quest/faction/location memory, Actors outside scope, or UpdateNPCs at their own exact accepted location only if they are durable known actors.",
                    ["actorScopeRule"] = "Every non-player Mortal World actor named as relevant in gm_thoughts_markdown must have a persistent NPC/faction/quest/inventory surface or be moved to actors outside scope. Do not use Relevant actors for offscreen pressure that does not receive a structured update.",
                    ["playerCharacterRule"] = "The player character from characterDescription is not an NPC and does not need game_state/npcs persistence. If you name the player character in Relevant actors, make clear they are the player character, not an NPC; never materialize the player character through NPCsInScene or UpdateNPCs."
                },
                ["currentLocationMinimum"] = new JsonObject
                {
                    ["targetFile"] = "game_state/world/current_location.json",
                    ["route"] = "currentLocationData with locationId=null and exact reserved initialId",
                    ["requiredFields"] = new JsonArray
                    {
                        "locationId",
                        "initialId",
                        "realm",
                        "name",
                        "displayName",
                        "purpose",
                        "description",
                        "image_prompt",
                        "locationType",
                        "biome/biomeDescription or indoorType",
                        "region",
                        "coordinates",
                        "factionControl",
                        "locationStorages",
                        "activeThreats",
                        "lastEventsDescription",
                        "materialization"
                    },
                    ["ordinaryContractRule"] = "Use the full ordinary Mortal location schema and exact scaffold sourceAuthority. Do not write a permanent locationId, materializationReceipt, seal, identity-index entry, or derived exit summary.",
                    ["lastEventsTimestampRule"] = "Use canonical historical-entry timestamp format when lastEventsDescription carries a timestamp; otherwise keep a readable event summary without a fake timestamp."
                },
                ["worldMapMinimum"] = new JsonObject
                {
                    ["targetFile"] = "game_state/world/world_map.json",
                    ["route"] = "worldMapUpdates.newLocations[] plus worldMapUpdates.newLinks[]",
                    ["requiredLocationFields"] = new JsonArray
                    {
                        "locationId=null",
                        "initialId",
                        "name",
                        "displayName",
                        "purpose",
                        "region",
                        "description",
                        "coordinates",
                        "materialization"
                    },
                    ["requiredLinkFields"] = new JsonArray
                    {
                        "linkId=null",
                        "initialId",
                        "sourceInitialId",
                        "targetInitialId",
                        "linkType",
                        "travelMode",
                        "access",
                        "discovery",
                        "materialization"
                    },
                    ["requiredActiveThreatFields"] = new JsonArray
                    {
                        "threatId",
                        "name",
                        "longTermGoal",
                        "threatArchetype",
                        "currentActivity",
                        "impactProfile"
                    },
                    ["activeThreatObjectMinimum"] = new JsonObject
                    {
                        ["threatIdRule"] = "Use null only for a same-turn new threat before system normalization; otherwise keep a stable threatId.",
                        ["requiredRootFields"] = new JsonArray
                        {
                            "threatId",
                            "name",
                            "longTermGoal",
                            "threatArchetype",
                            "currentActivity",
                            "impactProfile"
                        },
                        ["threatArchetypeRequiredFields"] = new JsonArray
                        {
                            "motivation",
                            "method"
                        },
                        ["allowedThreatMotivations"] = new JsonArray
                        {
                            "Domination",
                            "Consumption",
                            "Preservation",
                            "Corruption",
                            "Accumulation",
                            "Execution",
                            "Custom"
                        },
                        ["allowedThreatMethods"] = new JsonArray
                        {
                            "Overt",
                            "Covert",
                            "Deceptive",
                            "Opportunistic",
                            "Systemic",
                            "Custom"
                        },
                        ["impactProfileRequiredFields"] = new JsonArray
                        {
                            "primaryTargetType",
                            "primaryTargetId",
                            "primaryTargetName",
                            "primaryImpact",
                            "baseImpactValue"
                        },
                        ["allowedThreatPrimaryTargetTypes"] = new JsonArray
                        {
                            "Faction",
                            "Location",
                            "Resource"
                        },
                        ["allowedThreatPrimaryImpacts"] = new JsonArray
                        {
                            "Military",
                            "Economic",
                            "Social",
                            "Covert",
                            "Stability",
                            "Environment"
                        },
                        ["narrativePressureRule"] = "If a scene has only vague pressure or tension, keep activeThreats empty and describe it in faction chronicle or current location events. Do not create string-only activeThreat stubs."
                    },
                    ["linkRule"] = "Use the exact reserved temporary endpoints for the directed bootstrap link. The client assigns reserved permanent IDs and derives player exits only after acceptance; never author adjacency summaries."
                },
                ["inventoryItemMinimum"] = new JsonObject
                {
                    ["targetFile"] = "game_state/inventory/items.json",
                    ["requiredFieldsForStartingItem"] = new JsonArray
                    {
                        "itemId",
                        "name",
                        "description",
                        "type",
                        "quality",
                        "rarity",
                        "weight",
                        "value",
                        "durability",
                        "slot",
                        "group"
                    },
                    ["allowedQualityValues"] = new JsonArray
                    {
                        "Trash",
                        "Common",
                        "Uncommon",
                        "Good",
                        "Rare",
                        "Epic",
                        "Legendary",
                        "Unique"
                    },
                    ["allowedEquipmentSlots"] = new JsonArray
                    {
                        "Head",
                        "Chest",
                        "Legs",
                        "Feet",
                        "Hands",
                        "Wrists",
                        "Neck",
                        "Waist",
                        "Back",
                        "Finger1",
                        "Finger2",
                        "MainHand",
                        "OffHand",
                        "Underwear_Top",
                        "Underwear_Bottom",
                        "Accessory1",
                        "Accessory2",
                        "Accessory3",
                        "Accessory4"
                    },
                    ["slotRule"] = "If an item is accessory-like, set slot to a valid accessory slot instead of leaving it missing or incompatible.",
                    ["durabilityRule"] = "Starting inspectable props still need durability when represented as inventory items; write durability as a percentage string such as 100% for intact ordinary items, never as bare number 100.",
                    ["journalEntriesRule"] = "If a starting item needs journalEntries, write journalEntries as an array of non-empty strings, not objects. Each entry should be one player-facing note string without technical turn anchors such as '#[3].'."
                },
                ["codexEntryMinimum"] = new JsonObject
                {
                    ["targetFile"] = "lore/codex_entries.json",
                    ["sourceFilePrefixRequired"] = "current_world/",
                    ["requiredBootstrap"] = "At least one codex entry must be tied to the current world-lore bootstrap, not only generic afterlife or stale-world lore.",
                    ["recommendedEntries"] = new JsonArray
                    {
                        "current world premise",
                        "starting region",
                        "opening social/faction context"
                    }
                }
            },
            ["repairPreventionChecklist"] = new JsonArray
            {
                "Prevent bootstrap_codex_missing_current_world_entries: write at least one current-world codex entry during first Mortal bootstrap.",
                "Prevent npc_contract_unknown_top_level_key: keep npc_core.json top-level collections in the documented NPC surfaces; do not write schemaVersion, npcs, or npcInteractionJournalUpdates there.",
                "Prevent npc_contract_unknown_top_level_key: do not write NPCJournals, NPCQuestUpdates, or NPCRelationshipUpdates as top-level keys in game_state/npcs/npc_core.json.",
                "Prevent npc_full_object_missing_required_fields: NPCsInScene/UpdateNPCs entries must be full canonical NPC objects, not name-only rows.",
                "Prevent npc_scene_location_mismatch: NPCsInScene is only for actors physically present in currentLocationData; offscreen voices and actors in unmaterialized nearby places must stay outside NPCsInScene until the player reaches or directly interacts with them.",
                "Prevent mortal_relevant_actor_missing_persistence: every Mortal relevant actor in gm_thoughts_markdown needs a matching persistent surface or must be moved outside scope.",
                "Prevent player character NPC false positives: the player character is controlled by player state, not game_state/npcs, and should not be materialized as an NPC.",
                "Prevent mortal_bootstrap_location_reservation_mismatch: use the exact temporary refs, source authority, and coordinates from locationMaterializationRequest. Keep permanent reservations, receipts, seals, and the identity index client-owned.",
                "Prevent faction_full_object_partial_optional_extension_data: if you create a durable faction, create complete faction core plus sidecars; do not mix partial optional arrays into a full faction object.",
                "Prevent item_missing_equipment_slot/item_missing_durability: every starting item needs a valid slot when equipment-like and durability as a percentage string such as 100% when player-visible.",
                "Prevent invalid_string_array_item and player-facing turn anchors in item journalEntries: journalEntries[] entries must be non-empty strings, not objects, and must not start with technical prefixes such as '#[3].'.",
                "Prevent missing Mortal training surface: if the opening scene narrates a mentor/teacher/paid lesson/training yard/learn-to intent, add teacherProfile.canTeach=true and teacherProfile.skills[] to that NPC so /обучение can create pending_training_showcase_requests.json."
            },
            ["playerFacingQualityRules"] = new JsonArray
            {
                "The first playable Mortal prompt should have useful /инв, /квесты, /карта, /локации, and /фракции data when the scene text makes those entities actionable.",
                "The first playable Mortal prompt should have useful /обучение data when a teacher, mentor, paid lesson, learn-to intent, training yard, or practice scene is actionable.",
                "Do not leave player-facing hooks only in prose when a command surface exists for that entity.",
                "Do not persist raw temp ids, null persistent ids, or empty placeholder objects after accepted bootstrap."
            }
        };

        await _fs.WriteFileAtomicAsync(MortalBootstrapLocationScaffold.StatePath, root.ToJsonString(JsonOpts));
        RegisterMortalBootstrapSnapshotFile(
            rollbackSnapshot,
            MortalBootstrapLocationScaffold.StatePath);
    }

    private async Task<bool> HasAcceptedTurnAuthorityForIncarnationTriggerAsync(
        IncarnationTriggerPayload payload,
        bool isShiningBootstrapHandoff,
        ValidatedPendingTurnSnapshotContext? acceptedTurnSnapshotContext = null)
    {
        var snapshotContext = acceptedTurnSnapshotContext;
        if (snapshotContext == null)
            return false;

        var preTurnSoulJson = ReadPreTurnSnapshotFile(snapshotContext, "game_state/meta/soul_state.json");
        var preTurnRealm = TryReadRealmFromSoulStateJson(preTurnSoulJson);
        if (string.IsNullOrWhiteSpace(preTurnRealm))
            return false;

        if (payload.IsGuardianForced)
        {
            if (!RealmSemantics.IsChaosSea(preTurnRealm) || isShiningBootstrapHandoff)
                return false;

            if (!string.Equals(snapshotContext.SourceLabel, OrdinaryPlayerTurnSourceLabel, StringComparison.OrdinalIgnoreCase))
                return false;
        }
        else if (!RealmSemantics.IsChaosSea(preTurnRealm) && !isShiningBootstrapHandoff)
        {
            return false;
        }

        var issues = await _validator.ValidateGameStateAsync();
        return !issues.Any(issue =>
            issue.Severity == IssueSeverity.Error &&
            IsIncarnationTriggerAuthorityIssue(issue));
    }

    private static bool IsIncarnationTriggerAuthorityIssue(ValidationIssue issue)
    {
        if (string.Equals(issue.FilePath, "game_state/control/incarnation_trigger.json", StringComparison.OrdinalIgnoreCase))
            return true;

        if (string.Equals(issue.FilePath, AfterlifeReturnGuardService.GuardPath, StringComparison.OrdinalIgnoreCase) &&
            issue.Code?.StartsWith("forced_incarnation_", StringComparison.OrdinalIgnoreCase) == true)
        {
            return true;
        }

        return issue.Code?.StartsWith("incarnation_trigger_", StringComparison.OrdinalIgnoreCase) == true ||
               issue.Code?.StartsWith("forced_incarnation_", StringComparison.OrdinalIgnoreCase) == true;
    }

    private static string? TryReadRealmFromSoulStateJson(string? soulStateJson)
    {
        if (string.IsNullOrWhiteSpace(soulStateJson))
            return null;

        try
        {
            if (JsonNode.Parse(soulStateJson) is JsonObject root)
                return GetNodeString(root["currentRealm"]);
        }
        catch
        {
            // Invalid pre-turn soul_state is handled as missing authority.
        }

        return null;
    }

    private async Task CheckAscensionTrigger()
    {
        var ascensionJson = await _fs.ReadFileAsync("game_state/control/ascension.json");
        if (string.IsNullOrWhiteSpace(ascensionJson))
            return;

        if (!_stateManager.CurrentState.IsInAfterlifeRealm || _stateManager.CurrentState.IsInAnyShiningAbodeState)
        {
            _fs.DeleteFile("game_state/control/ascension.json");
            return;
        }

        try
        {
            using var doc = JsonDocument.Parse(ascensionJson);
            var root = doc.RootElement;
            var triggered =
                root.TryGetProperty("AscensionTrigger", out var legacyTrigger) &&
                legacyTrigger.ValueKind == JsonValueKind.True;
            var playerChoice = root.TryGetProperty("playerChoice", out var playerChoiceProp) &&
                               playerChoiceProp.ValueKind == JsonValueKind.String
                ? playerChoiceProp.GetString() ?? ""
                : "";

            if (!triggered || !string.Equals(playerChoice, "Ascension", StringComparison.OrdinalIgnoreCase))
            {
                _fs.DeleteFile("game_state/control/ascension.json");
                return;
            }

            if (_fs.FileExists("game_state/control/life_transitions.json") ||
                !await HasMaximumEnlightenmentAsync())
            {
                _fs.DeleteFile("game_state/control/ascension.json");
                return;
            }

            var localResourceTurn = Math.Max(1, _gameLoop.TurnNumber + 1);
            {
            var writeLease = await _fs.AcquireCanonicalWriteLeaseAsync();
            CoordinatedStatePublicationUncertainException? publicationUncertainty = null;
            try
            {
            JsonObject? existingShiningRoot = null;
            var existingShiningJson = await _fs.ReadFileAsync(
                writeLease,
                ShiningAbodeState.StatePath);
            if (!string.IsNullOrWhiteSpace(existingShiningJson))
            {
                try
                {
                    existingShiningRoot = JsonNode.Parse(existingShiningJson) as JsonObject;
                }
                catch
                {
                    existingShiningRoot = null;
                }
            }

            JsonObject? residentRoot = null;
            var residentJson = await _fs.ReadFileAsync(
                writeLease,
                GuardianAbodeResidentState.StatePath);
            if (!string.IsNullOrWhiteSpace(residentJson))
            {
                try
                {
                    residentRoot = JsonNode.Parse(residentJson) as JsonObject;
                }
                catch
                {
                    residentRoot = null;
                }
            }

            JsonObject? guardiansRoot = null;
            var guardiansJson = await _fs.ReadFileAsync(
                writeLease,
                "game_state/meta/guardians.json");
            if (!string.IsNullOrWhiteSpace(guardiansJson))
            {
                try
                {
                    guardiansRoot = JsonNode.Parse(guardiansJson) as JsonObject;
                }
                catch
                {
                    guardiansRoot = null;
                }
            }

            var previousSoulJson = await _fs.ReadFileAsync(
                writeLease,
                "game_state/meta/soul_state.json");
            if (string.IsNullOrWhiteSpace(previousSoulJson))
                throw new InvalidOperationException("Не удалось прочитать soul_state.json для безопасного вознесения в Сияющую Обитель.");

            JsonObject soulRoot;
            try
            {
                soulRoot = JsonNode.Parse(previousSoulJson) as JsonObject
                    ?? throw new InvalidOperationException("soul_state.json должен быть object root для ascension flow.");
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("soul_state.json повреждён и не позволяет безопасно завершить ascension flow.", ex);
            }

            var activatedShiningRoot = ShiningAbodeState.ActivateForAscension(existingShiningRoot, residentRoot, guardiansRoot);
            soulRoot["currentRealm"] = "Shining Abode";
            var returnCyclePlan = await ShiningReturnCycleResourceService.BuildAsync(
                _fs,
                writeLease,
                activatedShiningRoot,
                soulRoot,
                ShiningReturnCycleTransitionKind.AscensionFromChaosSea,
                localResourceTurn);
            if (!returnCyclePlan.IsValid)
            {
                var issueSummary = string.Join(
                    "; ",
                    returnCyclePlan.Issues.Select(issue =>
                        $"{issue.Code ?? "shining_return_cycle_invalid"}: {issue.Actual ?? issue.Message}"));
                throw new InvalidOperationException(
                    $"Не удалось построить единый Shining/resource plan для ascension flow: {issueSummary}");
            }
            if (!await ShiningReturnCycleResourceService.TryCommitAsync(
                    _fs,
                    writeLease,
                    returnCyclePlan))
            {
                throw new InvalidOperationException("Не удалось безопасно зафиксировать единый ascension handoff для Shining, soul и common resource ledger/history.");
            }
            }
            catch (CoordinatedStatePublicationUncertainException failure)
            {
                publicationUncertainty = failure;
                throw;
            }
            finally
            {
                await CoordinatedStateWriteHelper.ReleaseOwnedLeaseAsync(
                    _fs, writeLease, completed: false, operationFailure: publicationUncertainty);
            }
            }

            await ShiningTradeService.SyncAutoRefreshRequestsForCurrentCycleAsync(
                _fs,
                localResourceTurn);
            await _storyService.AppendMarkerAsync(
                "Shining Abode",
                _stateManager.CurrentState.Incarnation,
                "ASCENSION",
                "Душа достигла Сияющей Обители.",
                await BuildActiveGuardianStoryEntityRefsAsync());

            var shiningLorePath = "lore/shining_abode/realm_lore.json";
            if (!_fs.FileExists(shiningLorePath))
            {
                var defaultLore = new
                {
                    title = "Сияющая Обитель",
                    description = "Обитель вознесённых над Морем Хаоса. Место покоя, свободного ролеплея и встреч с Хранителями после завершения великого цикла."
                };
                await _fs.WriteFileAtomicAsync(shiningLorePath, JsonSerializer.Serialize(defaultLore, JsonOpts));
            }

            _fs.DeleteFile("game_state/control/ascension.json");
            GameInterface.RenderAscensionTransition();
            await RefreshRuntimeStateAsync();
        }
        catch (Exception ex) when (ex is not CoordinatedStatePublicationUncertainException)
        {
            LogError(ex);
            _fs.DeleteFile("game_state/control/ascension.json");
        }
    }

#if DEBUG
    private static void EmitGameLoopFixtureFailure(Exception failure)
    {
        var nonce = Environment.GetEnvironmentVariable("BOE_TEST_GAME_LOOP_FAILURE_NONCE");
        if (!Guid.TryParseExact(nonce, "N", out var parsed) || parsed.ToString("N") != nonce) return;
        try
        {
            // Explicit fixture diagnostics only: captured stderr, no filesystem
            // admission, recovery or replacement of the original exception.
            Console.Error.WriteLine("\n" + JsonSerializer.Serialize(new
            {
                kind = "boe-game-loop-fixture-failure", nonce, pid = Environment.ProcessId,
                exceptionType = failure.GetType().FullName, exception = failure.ToString()
            }));
        }
        catch { /* Diagnostic failure must leave the original outcome intact. */ }
    }
#endif

    /// <summary>
     /// Logs an error to game_session/error_log.txt for diagnostics.
     /// </summary>
    private void LogError(Exception ex)
    {
        AppendErrorLogEntry(_fs, ex);
    }

    internal static void AppendErrorLogEntry(FileSystemManager fs, Exception ex)
    {
        try
        {
            var entry = $"[{DateTime.UtcNow:O}] {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}\n\n";
            fs.AppendFileAtomicAsync("error_log.txt", entry).GetAwaiter().GetResult();
        }
        catch (SessionReplacedException)
        {
            throw;
        }
        catch (CoordinatedStatePublicationUncertainException diagnosticFailure)
        {
            diagnosticFailure.Data["CanonicalDiagnosticOriginalFailure"] = ex;
            throw;
        }
        catch
        {
            // Avoid recursive failures while attempting to record the original exception.
        }
    }

    internal sealed class TriggerLifeEndRuntimeContextException : InvalidOperationException
    {
        public TriggerLifeEndRuntimeContextException(string message)
            : base(message)
        {
        }
    }

    private async Task<bool> HasMaximumEnlightenmentAsync()
    {
        var soulJson = await _fs.ReadFileAsync("game_state/meta/soul_state.json");
        return AfterlifeAscensionAuthority.IsReady(soulJson);
    }

    private async Task<string> GetPlayerInput()
    {
        AnsiConsole.WriteLine();

        // Show realm-aware prompt
        var isChaosSea = _stateManager.CurrentState.IsInChaosSea;
        var isShiningAbode = _stateManager.CurrentState.IsInShiningAbode;
        var isPendingShiningAbodeBootstrap = _stateManager.CurrentState.IsInShiningAbodePendingBootstrap;
        var isAfterlife = _stateManager.CurrentState.IsInAfterlifeRealm;
        var accentColor = isPendingShiningAbodeBootstrap
            ? "khaki1"
            : (isShiningAbode ? "yellow" : (isAfterlife ? "blue" : "green3"));
        var realmLabel = isPendingShiningAbodeBootstrap
            ? "Shining Abode Handoff"
            : (isShiningAbode ? _loc.T("realm_shining_abode") : (isAfterlife ? _loc.T("realm_chaos_sea") : _loc.T("realm_mortal")));
        AnsiConsole.Write(new Rule($"[bold {accentColor}]✦ Ваш ход ✦[/]").RuleStyle(accentColor));

        if (isPendingShiningAbodeBootstrap)
        {
            AnsiConsole.MarkupLine("[dim]  Подготовка следующей жизни уже передана в bootstrap.[/]");
            AnsiConsole.MarkupLine("[dim]  Обычные действия Мира Хаоса и Сияющей Обители здесь недоступны.[/]");
        }
        else if (isShiningAbode)
        {
            AnsiConsole.MarkupLine("[dim]  Свободный ролеплей с Хранителями в Сияющей Обители[/]");
            AnsiConsole.MarkupLine("[dim]  /статус /status │ /сияющая_обитель /shining_abode │ /сияющая_политика /shining_politics[/]");
            AnsiConsole.MarkupLine("[dim]  /перья /архив_души /хроники_посмертия /уведомления_загробья │ /реликвии /хранители /душа[/]");
            AnsiConsole.MarkupLine("[dim]  /вернуться_в_море_хаоса /новая_игра+ │ /help[/]");
        }
        else if (isChaosSea)
        {
            AnsiConsole.MarkupLine("[dim]  Говорите с Хранителем: торговать, квесты, реликвии души, вытягивание реликвий, сменить хранителя[/]");
            if (_stateManager.CurrentState.CanReenterShiningAbode)
                AnsiConsole.MarkupLine("[dim]  /статус /реликвии /хранители /обители /гача /перья /архив_души /хроники_посмертия │ /воплотиться /вернуться_в_обитель │ /help[/]");
            else
                AnsiConsole.MarkupLine("[dim]  /статус /реликвии /хранители /обители /гача /перья /архив_души /хроники_посмертия │ /воплотиться │ /help[/]");
        }
        else
        {
            AnsiConsole.MarkupLine("[dim]  /инв /квесты /карта /статус │ /конец_жизни │ /help[/]");
        }

        // Show option hint if dialogue options are available
        if (_lastResponse?.DialogueOptions != null && _lastResponse.DialogueOptions.Length > 0)
            AnsiConsole.MarkupLine("[dim]  Введите [cyan]номер[/] опции или свой текст. Большую вставку можно вставить прямо сюда; [cyan]\\m[/] открывает текстовый редактор, [cyan]\\p[/] остаётся fallback-вставкой[/]");
        else
            AnsiConsole.MarkupLine("[dim]  Enter = отправить │ большую вставку можно вставить прямо сюда │ \\m = текстовый редактор │ \\p = fallback-вставка[/]");

        // Single-line mode by default: Enter sends immediately
        var promptChar = isChaosSea ? "🌊" : "⚔️";
        var firstLine = await ReadCooperativePlayerDraftAsync(_preservedPlayerDraftMultiline);
        if (_selectedBrowserAction != null) return firstLine;

        // Check for slash commands — always single-line, send immediately
        if (!firstLine.Contains('\n') && firstLine.TrimStart().StartsWith('/'))
            return firstLine.Trim();

        // Check for multiline trigger (Ctrl+M marker)
        if (firstLine.Equals("\\m", StringComparison.OrdinalIgnoreCase) ||
            firstLine.Equals("/multiline", StringComparison.OrdinalIgnoreCase) ||
            firstLine.Equals("/мульти", StringComparison.OrdinalIgnoreCase))
        {
            return await GetMultilineInput();
        }

        // Check for dialogue option number shortcuts
        if (!firstLine.Contains('\n') && int.TryParse(firstLine.Trim(), out var optNum))
        {
            // Try to resolve to actual dialogue option text
            if (_lastResponse?.DialogueOptions != null && optNum >= 1 && optNum <= _lastResponse.DialogueOptions.Length)
            {
                var option = _lastResponse.DialogueOptions[optNum - 1];
                var optionText = DialogueOptionControlTagNormalizer.ResolveInputValue(option.Text, option.InputValue)
                    ?? DialogueOptionControlTagNormalizer.NormalizeVisibleText(option.Text);
                if (!string.IsNullOrEmpty(optionText))
                    return optionText;
            }
            // If no matching option, send as-is
            return firstLine.Trim();
        }

        // Regular single-line input — send directly on Enter
        return firstLine.Trim();
    }

    /// <summary>
    /// Multiline input mode: type multiple lines, empty line sends.
    /// Activated by typing \m or /multiline.
    /// </summary>
    private Task<string> GetMultilineInput()
    {
        return ReadCooperativePlayerDraftAsync(multiline: true);
    }

    private static int[] GenerateSecureDice() => GameLoop.GenerateSecureRandomDice();

    /// <summary>
    /// Generates a fresh GM-facing dice pool and a separate client-computed gacha base.
    /// </summary>
    private static void AttachFreshDiceAndGacha(TurnRequest request)
    {
        var visibleDice = GenerateSecureDice();
        var hiddenGachaDice = GameLoop.GenerateSecureRandomDice(4);
        request.PreGeneratedDices1d20 = visibleDice;
        request.GachaBaseResult = GameLoop.ComputeGachaBase(hiddenGachaDice);
    }

    private async Task AttachPendingDiceAndGachaAsync(TurnRequest request)
    {
        var pending = await _pendingTurnState.GetOrCreateAsync();
        request.PreGeneratedDices1d20 = pending.PreGeneratedDices1d20;
        request.GachaBaseResult = pending.GachaBaseResult;
    }

    /// <summary>
    /// Builds a system reminder for the GM, reinforcing game-specific rules.
    /// </summary>
    private string BuildSystemReminder()
    {
        return @"CRITICAL SYSTEM REMINDER — This is NOT a D&D system!

CHARACTERISTICS: Range 1-100 (not 3-18). Base stats start at 1 per characteristic. Players distribute points (8 at incarnation + 5 per level). Do NOT use D&D-style modifiers like (stat-10)/2.

ACTION CHECK FORMULA (Block 12):
  StatModificator = CappedStatValue + LevelScaling
  where CappedStatValue = min(CharacterLevel*0.5+20, StatValueWithBonuses)
  and LevelScaling = floor(CharacterLevel * 0.8)
  Difference = (PlayerDiceResult + StatModificator) - (GMDice + ActionDifficultModificator)

The 'computedCharacteristics' field in this request contains the client-computed standard, permanently modified, and fully modified values for each characteristic. USE THESE VALUES for action checks — do not recalculate from scratch.

statsIncreased: The client automatically applies +1 to base stats with Training Cap enforcement (stat < PlayerLevel*2). You do NOT need to use setCharacteristics for training increases.

setCharacteristics: Use ONLY for extraordinary events (divine intervention, meta-commands). It bypasses the Training Cap.

REALM SEGREGATION — ABSOLUTE LAW:
Read Context.worldState.currentRealm (projected from game_state/meta/soul_state.json.currentRealm) BEFORE applying any mechanic.

IF Context.worldState.currentRealm = Shining Abode AND game_state/meta/shining_abode_state.json.preparedIncarnationPackage is a VALID bootstrap package object:
  TREAT THIS AS Shining Abode pending-bootstrap handoff, NOT as ordinary active Shining Abode.
  ALLOWED: only canonical TriggerIncarnation / game_state/control/incarnation_trigger.json for next-life bootstrap. GM MUST preserve game_state/meta/shining_abode_state.json.preparedIncarnationPackage exactly as provided; do not remove, clear, rename, or mutate it. The client runtime consumes and clears the frozen package only after successful Mortal World bootstrap.
  FORBIDDEN: ordinary Guardian interactions, ordinary Abode interactions, ordinary afterlife interactions, archive/relic/world-setup meta flows, unrelated pending contract closure, Life Evaluation, Shining return, Chaos Sea travel, Mortal World systems. If any unresolved afterlife pending/control contract exists, or if game_state/meta/afterlife_spiritual_conflict_state.json.activeConflict is present, Soul Gates must block this handoff until it is resolved or repaired.

IF Context.worldState.currentRealm = Shining Abode AND game_state/meta/shining_abode_state.json.preparedIncarnationPackage is present but not a valid bootstrap package:
  TREAT THIS AS Shining Abode package fault. Fail closed, preserve the package and pending Shining contracts for repair, and do NOT process ordinary Shining gameplay or handoff.

ELSE IF REALM = Chaos Sea:
  FORBIDDEN: experienceGained, statsIncreased, statsDecreased, currentPoiseChange, currentEnergyChange, currentHealthChange, moneyChange, activeSkillChanges, passiveSkillChanges, skillMasteryChanges, UpdateInventory, UpdateNPCs, NPCsInScene, UpdateQuests, worldEventsLog, factionDataChanges, currentLocationData, timeChange, setWorldTime, weatherChange, enemiesData, alliesData, combat_log_markdown.
  FORBIDDEN ALSO: direct writes to game_state/meta/shining_abode_state.json. Ordinary Chaos Sea turns may read stored Shining state for lifecycle preconditions, but Shining owner-state mutations belong only to ordinary Shining Abode contracts, Shining pending-bootstrap preservation, or client-owned local routes.
  ALLOWED: UpdateGuardians, Soul Relic systems, Ink Feather spending, Gacha, guardian/abode afterlife interactions, afterlifeSpiritualConflictUpdate, afterlifeEntityProfileUpdates / afterlifeEntityCustomStateChanges / afterlifeFateCardUnlocks / afterlifeActorGoalUpdates / afterlifeActorQuestUpdates / afterlifeActorActivityUpdates / completeAfterlifeActorActivities / afterlifeRelationshipChanges / afterlifeRelationshipLockUpdates / afterlifeBreakthroughQuestUpdates / afterlifeActorMaskAdds / afterlifeActorMaskUpdates / afterlifeActorMaskRemovals / afterlifeActorActiveMaskChanges / afterlifeEntityProgressionOverrides / afterlifeSpecialArtLearningReceipts for afterlife entity profiles, afterlifeThreatsToAdd / afterlifeThreatsToUpdate / completeAfterlifeThreatActivities / afterlifeThreatsToRemove for game_state/meta/afterlife_active_threats.json persistent afterlife threats, afterlifeChronicleUpdates for game_state/meta/afterlife_chronicles.json external memory, afterlifeGlobalFlagUpdates for game_state/meta/afterlife_global_flags.json global facts, afterlifeStoryOutline for game_state/meta/afterlife_story_outline.json private Writer's Room planning, hidden main-story state game_state/meta/main_story_saref_state.json for Крылья над Бездной, Life Evaluation only on dedicated Life Evaluation turns, and Chaos Sea TriggerIncarnation setup.
  AFTERLIFE ENTITY PROFILES: use game_state/meta/afterlife_entity_profiles.json only through the profile command surfaces above for significant afterlife actors, customStates maintenance, fateCards, actor goals/personal quests/current activities, afterlife relationship gates, masks, forced progression overrides, and special-art teaching. Relationship gates use afterlifeRelationshipChanges / afterlifeRelationshipLockUpdates / afterlifeBreakthroughQuestUpdates with axes trust/romance/rivalry/oath/fear/reverence/debt; values >= 50 require breakthrough lock/proof, values <= -50 require redemption or point-of-no-return proof, and completed gate quests clear linked quest ids only through _clear_. Masks use masks[] and activeMaskId; activeMaskId must be _true_self_ or an existing masks[].maskId, concealedTruth/directives/linkedThreatId/linkedSarefAgentId stay hidden from normal player UI until isRevealed=true, and Mortal NPCMaskAdds is forbidden. Fate Cards unlock only through afterlifeFateCardUnlocks with appliedAtTurn, evidence, and at least one guardian/player/political/combat/training effect; locked/hidden/available cards must not grant active effects. Goals require gmThoughtsSummary; currentActivity must link to the current goal and an active personalQuest; close activities only through completeAfterlifeActorActivities. Final soul death requires resolved conflict recentConflicts[].soulDissipationProof with targetStabilityCoefficient; if the player soul is dispersed, write soul_state.terminalGameOver.message exactly as documented.
  AFTERLIFE ACTIVE THREATS: use game_state/meta/afterlife_active_threats.json only through afterlifeThreatsToAdd, afterlifeThreatsToUpdate, completeAfterlifeThreatActivities, and afterlifeThreatsToRemove for persistent afterlife dangers. Canonical threats[] include currentActivity, impactProfile, visibleToPlayer, optional sarefLink, and ledger[]; currentActivity closes only through completeAfterlifeThreatActivities, hidden visibleToPlayer=false threats must not leak to normal player UI, and Mortal worldMapUpdates.activeThreats is forbidden.
  CHAOS SEA GUARDIAN POLITICS: in ordinary Chaos Sea only, use game_state/meta/chaos_sea_guardian_politics.json through guardianPoliticalRelationUpdates, guardianPoliticalProjectUpdates, guardianPoliticalInfluenceUpdates, guardianPoliticalChronicleUpdates, and completeGuardianPoliticalProjects. Canonical state stores relations[], projects[], influenceZones[], chronicle[], playerRole, sarefLinks[], and openConflicts[]; relationType may include alliance, rivalry, debt, fear, patronage, memory_oath, trade, hostility, or hidden_dependency. Every political consequence must be explicit. Hidden/gm_only or isPlayerVisible=false details may guide GM reasoning but must not leak to normal player UI or /guardian_politics. Do not use Shining faction political memory or Mortal faction files.
  AFTERLIFE CHRONICLES: use game_state/meta/afterlife_chronicles.json through afterlifeChronicleUpdates for Внешняя память посмертия. Write lastEventsDescription for the current turn; eventDescriptions[] is read-only archive memory and must not appear inside afterlifeChronicleUpdates. Valid scopeType values include chaos_sea_region, shining_abode_district, guardian_abode, guardian_scene, resident_scene, faction_zone, memory_scene, source_of_light, and saref_story. Do not use worldEventsLog/currentLocationData/worldMapUpdates as afterlife memory.
  AFTERLIFE GLOBAL FLAGS: use game_state/meta/afterlife_global_flags.json through afterlifeGlobalFlagUpdates for durable afterlife facts; do not use Mortal worldStateFlags. Include flagId, category, state, visibility, turn fields, reason, evidence, linkedActors/linkedChronicles, gmThoughtsSummary, and obsoleteReason for obsolete flags. Hidden/gm_only flags must not leak to normal player UI.
  AFTERLIFE WRITER'S ROOM: use game_state/meta/afterlife_story_outline.json through afterlifeStoryOutline for private flexible GM planning. It is not player-visible, not a prophecy, and not an order to force future outcomes; if player choices break the plan, update the plan.
  SAREF MAIN STORY: do not reveal Сареф or Крылья Ангелов while revealStage=unknown|shadow. If you use a Saref advantage, it must exist in sarefAdvantages[], have state available/passive, and the sceneType must match applicableScenes[] or any. Consumed one-use advantages must end as state=spent with matching spentAudit and sarefAdvantageUses[]; suppressed/disabled/spent/unknown advantages cannot be claimed. Quest 4 memory restoration is the playable memoryScene layer Воспоминание, not Mortal World and not Memory Gates; it does not create pendingMemoryLegacy unless the player separately uses Memory Gates. Close it only through sarefMainStoryUpdate.mode=record_memory_scene with role, boundaries[], 3-5 abilities[], requiredStoryNodes[], successCondition, closureTarget, resolvedAtTurn, non-physical evidence only (memory, image, echo, knowledge trace, or soul resonance), and guardianQuestlines[].questStates[].memorySceneProof. If game_state/control/pending_saref_wings_infiltration.json exists, close it only through sarefMainStoryUpdate.mode=reveal_wings|refuse_wings|block_wings with matching requestId, positive resolvedAtTurn, and wingsInfiltration.status; risky/desperate routes require listed disadvantages. A final deal requires postStoryAgenda.state=oathbound_to_saref; continue play through assignments[] linked to Shining factionConflictCampaigns[], use saref_directive breakthroughs for direct orders, do not let the player leave Wings by ordinary voluntary action, and write dominationScene once no significant non-Wings faction can oppose Saref. Later agenda changes use sarefMainStoryUpdate.mode=record_oathbound_agenda. If Saref defeats the player, record only through sarefMainStoryUpdate.mode=record_defeat_outcome into defeatOutcomes[]; valid outcomeType values are forced_oath, exile_to_chaos_sea, memory_suppression, soul_dissipation, and pyrrhic_escape, with gmMotivation and matching playerOathState/exileAudit/memorySuppressionAudit/soulDissipationProofId/mitigation.
  AFTERLIFE INK FEATHER EXCEPTIONS: Donate to Guardian, Cultivate Enlightenment (experienceGain = costInFeathers * 4; 60 Enlightenment XP is ascension-ready), Guardian Favor, Memory Gates, Soul Imprint, ABODE_OFFERING only when pending_abode_offering.offeringType = ink_feathers.
  Sell Relic is a separate guardian trade interaction, not an Ink Feather action.
  If game_state/meta/shining_abode_state.json.availability = active, game_state/meta/afterlife_spiritual_conflict_state.json.activeConflict is absent, and afterlife_return_guard is absent, or semantic-valid (`reason=post_life_return`) and inactive, the player MAY use the client-owned local command /reenter_shining_abode to re-enter the already-active Shining Abode. A malformed guard, a parsed guard with the wrong reason, or an active spiritual conflict still blocks re-entry until client normalization clears it or the GM closes the conflict. This is an ordinary return route, not Ascension, and not a GM-authored turn.
  LIFE EVALUATION REWARD GUARANTEE:
    - Every completed mortal life MUST grant at least 10 Ink Feathers.
    - Every completed mortal life MUST grant at least one NEW Soul Relic with a new relicId.
    - Reward quality may vary by achievements, but zero-reward life evaluation is a protocol violation.
    - If the completed life clearly strengthened a Guardian's domain, you MAY emit guardianPowerEvents with reasonType=resonance and full resonanceAudit on the dedicated Life Evaluation turn only.

ELSE IF REALM = Shining Abode:
  FORBIDDEN: experienceGained, statsIncreased, statsDecreased, currentPoiseChange, currentEnergyChange, currentHealthChange, moneyChange, activeSkillChanges, passiveSkillChanges, skillMasteryChanges, UpdateInventory, UpdateNPCs, NPCsInScene, UpdateQuests, worldEventsLog, factionDataChanges, currentLocationData, timeChange, setWorldTime, weatherChange, enemiesData, alliesData, combat_log_markdown.
  ALLOWED: Shining core actions, Shining trade, Shining politics, read-only Shining audit, local afterlife resource/relic flows, afterlifeSpiritualConflictUpdate, afterlifeEntityProfileUpdates / afterlifeEntityCustomStateChanges / afterlifeFateCardUnlocks / afterlifeActorGoalUpdates / afterlifeActorQuestUpdates / afterlifeActorActivityUpdates / completeAfterlifeActorActivities / afterlifeRelationshipChanges / afterlifeRelationshipLockUpdates / afterlifeBreakthroughQuestUpdates / afterlifeActorMaskAdds / afterlifeActorMaskUpdates / afterlifeActorMaskRemovals / afterlifeActorActiveMaskChanges / afterlifeEntityProgressionOverrides / afterlifeSpecialArtLearningReceipts for afterlife entity profiles, afterlifeThreatsToAdd / afterlifeThreatsToUpdate / completeAfterlifeThreatActivities / afterlifeThreatsToRemove for game_state/meta/afterlife_active_threats.json persistent afterlife threats, afterlifeChronicleUpdates for game_state/meta/afterlife_chronicles.json external memory, afterlifeGlobalFlagUpdates for game_state/meta/afterlife_global_flags.json global facts, afterlifeStoryOutline for game_state/meta/afterlife_story_outline.json private Writer's Room planning, hidden main-story state game_state/meta/main_story_saref_state.json for Крылья над Бездной, and guardian/resident state only when an explicit afterlife contract authorizes it.
  AFTERLIFE ENTITY PROFILES: use game_state/meta/afterlife_entity_profiles.json only through the profile command surfaces above for significant afterlife actors, customStates maintenance, fateCards, actor goals/personal quests/current activities, afterlife relationship gates, masks, forced progression overrides, and special-art teaching. Relationship gates use afterlifeRelationshipChanges / afterlifeRelationshipLockUpdates / afterlifeBreakthroughQuestUpdates with axes trust/romance/rivalry/oath/fear/reverence/debt; values >= 50 require breakthrough lock/proof, values <= -50 require redemption or point-of-no-return proof, and completed gate quests clear linked quest ids only through _clear_. Masks use masks[] and activeMaskId; activeMaskId must be _true_self_ or an existing masks[].maskId, concealedTruth/directives/linkedThreatId/linkedSarefAgentId stay hidden from normal player UI until isRevealed=true, and Mortal NPCMaskAdds is forbidden. Fate Cards unlock only through afterlifeFateCardUnlocks with appliedAtTurn, evidence, and at least one guardian/player/political/combat/training effect; locked/hidden/available cards must not grant active effects. Goals require gmThoughtsSummary; currentActivity must link to the current goal and an active personalQuest; close activities only through completeAfterlifeActorActivities. Final soul death requires resolved conflict recentConflicts[].soulDissipationProof with targetStabilityCoefficient; if the player soul is dispersed, write soul_state.terminalGameOver.message exactly as documented.
  AFTERLIFE ACTIVE THREATS: use game_state/meta/afterlife_active_threats.json only through afterlifeThreatsToAdd, afterlifeThreatsToUpdate, completeAfterlifeThreatActivities, and afterlifeThreatsToRemove for persistent afterlife dangers. Canonical threats[] include currentActivity, impactProfile, visibleToPlayer, optional sarefLink, and ledger[]; currentActivity closes only through completeAfterlifeThreatActivities, hidden visibleToPlayer=false threats must not leak to normal player UI, and Mortal worldMapUpdates.activeThreats is forbidden.
  AFTERLIFE CHRONICLES: use game_state/meta/afterlife_chronicles.json through afterlifeChronicleUpdates for Внешняя память посмертия. Write lastEventsDescription for the current turn; eventDescriptions[] is read-only archive memory and must not appear inside afterlifeChronicleUpdates. Valid scopeType values include chaos_sea_region, shining_abode_district, guardian_abode, guardian_scene, resident_scene, faction_zone, memory_scene, source_of_light, and saref_story. Do not use worldEventsLog/currentLocationData/worldMapUpdates as afterlife memory.
  AFTERLIFE GLOBAL FLAGS: use game_state/meta/afterlife_global_flags.json through afterlifeGlobalFlagUpdates for durable afterlife facts; do not use Mortal worldStateFlags. Include flagId, category, state, visibility, turn fields, reason, evidence, linkedActors/linkedChronicles, gmThoughtsSummary, and obsoleteReason for obsolete flags. Hidden/gm_only flags must not leak to normal player UI.
  AFTERLIFE WRITER'S ROOM: use game_state/meta/afterlife_story_outline.json through afterlifeStoryOutline for private flexible GM planning. It is not player-visible, not a prophecy, and not an order to force future outcomes; if player choices break the plan, update the plan.
  SAREF MAIN STORY: do not reveal Сареф or Крылья Ангелов while revealStage=unknown|shadow. If you use a Saref advantage, it must exist in sarefAdvantages[], have state available/passive, and the sceneType must match applicableScenes[] or any. Consumed one-use advantages must end as state=spent with matching spentAudit and sarefAdvantageUses[]; suppressed/disabled/spent/unknown advantages cannot be claimed. Quest 4 memory restoration is the playable memoryScene layer Воспоминание, not Mortal World and not Memory Gates; it does not create pendingMemoryLegacy unless the player separately uses Memory Gates. Close it only through sarefMainStoryUpdate.mode=record_memory_scene with role, boundaries[], 3-5 abilities[], requiredStoryNodes[], successCondition, closureTarget, resolvedAtTurn, non-physical evidence only (memory, image, echo, knowledge trace, or soul resonance), and guardianQuestlines[].questStates[].memorySceneProof. If game_state/control/pending_saref_wings_infiltration.json exists, close it only through sarefMainStoryUpdate.mode=reveal_wings|refuse_wings|block_wings with matching requestId, positive resolvedAtTurn, and wingsInfiltration.status; risky/desperate routes require listed disadvantages. A final deal requires postStoryAgenda.state=oathbound_to_saref; continue play through assignments[] linked to Shining factionConflictCampaigns[], use saref_directive breakthroughs for direct orders, do not let the player leave Wings by ordinary voluntary action, and write dominationScene once no significant non-Wings faction can oppose Saref. Later agenda changes use sarefMainStoryUpdate.mode=record_oathbound_agenda. If Saref defeats the player, record only through sarefMainStoryUpdate.mode=record_defeat_outcome into defeatOutcomes[]; valid outcomeType values are forced_oath, exile_to_chaos_sea, memory_suppression, soul_dissipation, and pyrrhic_escape, with gmMotivation and matching playerOathState/exileAudit/memorySuppressionAudit/soulDissipationProofId/mitigation.
  FORBIDDEN ALSO: Life Evaluation, ordinary Chaos Sea travel, and direct incarnation setup unless this state first becomes Shining pending-bootstrap through a valid preparedIncarnationPackage.
  AFTERLIFE INK FEATHER EXCEPTIONS: Donate to Guardian, Cultivate Enlightenment (experienceGain = costInFeathers * 4; 60 Enlightenment XP is ascension-ready), Guardian Favor, Memory Gates, Soul Imprint, ABODE_OFFERING only when pending_abode_offering.offeringType = ink_feathers.
  Shining Abode is the ascended endgame free-roleplay zone above the Chaos Sea. It still uses afterlife/guardian systems, not Mortal World systems.
  The player may use the client-owned local command /return_to_chaos_sea, or the legacy alias /new_game_plus, to start the Shining Abode New Cycle only when game_state/meta/afterlife_spiritual_conflict_state.json.activeConflict is absent: return to Chaos Sea, seal the Shining Abode, reset Enlightenment/Просветление to baseline, and preserve Ink Feathers, Soul Relics, Guardians, Shining achievements, halls, factions, and Radiance progress. There is no separate destructive global New Game+ reset path.

IF REALM = Mortal World:
  FORBIDDEN: UpdateGuardians, Guardian-specific reputation/project/musings/lore commands, Abode navigation, Soul Relic Gacha, afterlife-only spending of Ink Feathers, and direct writes to game_state/meta/guardian_abode_residents.json, game_state/meta/guardian_thought_journal.json, game_state/meta/guardian_social_journal.json, game_state/meta/guardian_projects.json, game_state/meta/guardian_project_journal.json, game_state/meta/abode_power_journal.json, or game_state/meta/shining_abode_state.json.
  ALLOWED: combat, NPCs, quests, inventory, factions, weather, time, world progression.
  NARROW GUARDIAN QUEST PROGRESS EXCEPTION: guardianQuestProgressUpdates may update only existing guardian.questManagement.activeQuests[] to active, ready_to_turn_in, failed, or expired during Mortal World play. It must not change Guardian reputation, identity, Abode, gacha, projects, completed quests, or close/reward the quest. If the mortal objective was an item, record readyToTurnInEvidence as a non-physical echo/memory/imprint/resonance; the Guardian does NOT receive a physical mortal inventory item.
  MORTAL-WORLD INK FEATHER EXCEPTIONS: Reveal Fate, Rewrite Fate, Sacrifice to Chaos, Absorb Feathers, Learn Skill, Fate Shield, Seal in Ink.
  LOCAL NPC TRADE: Some NPCs may have a client-side Buy/Sell panel for mortal-world goods only. This panel does NOT create turn_request.json, does NOT use Ink Feathers, and does NOT trade Soul Relics.
  If the player later asks a merchant NPC about an item just bought from that merchant's local stock, treat the item as known to that merchant and do not act surprised by its existence.
  QTE OFFERS: game_state/core/game_settings.json.qteEventsEnabled controls whether QTE is allowed.
    - If qteEventsEnabled = false, DO NOT write output/qte_offer.json.
    - QTE is a rare cinematic tool, not a replacement for normal action checks.
    - QTE is allowed only in Mortal World and only on an ordinary player-driven turn (not incarnation, life evaluation, repair, transition, or other system flow).
    - QTE offer turn MUST NOT also resolve ordinary state changes for the same situation; leave game_state/lore/stories untouched and write only output/qte_offer.json plus narrative/interface/debug outputs.
    - QTE offer is delivered through output/qte_offer.json and then resolved locally by the client after player Accept/Decline.
    - qte_offer.json MUST define startChapterId; chapter array order does not define the scene start.
    - QTE primaryCharacteristic MUST use canonical lowercase stat ids (strength, dexterity, constitution, intelligence, wisdom, faith, attractiveness, trade, persuasion, perception, luck, speed).
    - For BranchChoice, check.config.choiceGrade MUST be exactly success, partial, or fail.
    - Every terminal outcome MUST carry a complete responseFragment for local application.
    - Optional terminalOutcomes[].physicalInjury declares a potential player-health injury before selection. Omission preserves resource-only QTE. When present it has exactly five fields: schemaVersion = 1; resourceCommandOrdinal is a one-based index into that outcome's actual responseFragment.resourceChanges[] (existing mutation limit 512) and must name exact damage on canonical health for player/player_current; maximumSeverityRank is an explicit integer 1..4, independent of damage amount, with no default IV; cause is trimmed nonempty text of at most 2000 characters without controls; allowedLocationKinds contains 1..5 unique exact tokens from anatomical, systemic, mental, spiritual_axis, other. Explicit null, missing/unknown/duplicate/case-confusable or wrong-case fields reject as raw input in every terminal branch, including unselected branches. Do not supply owner/domain, source/profile IDs, hard caps, guarantees, worsening or seals. The client retains the declaration in the frozen offer and its existing continuation fingerprint before selection. After finalized positive Applied canonical health Damage from the selected declared branch, the client publishes one pending occurrence under mortal_qte_terminal_health_damage_v1 in the same resource/effect transaction. The explicit source maximum stays separate from the global hard cap IV; original session/request/snapshot/turn and complete ordered accepted sibling events remain bound to the occurrence. Exact retry preserves occurrence identity across pending or consumed receipts; resource-only/unselected declarations, zero applied damage, replay-only execution, awaiting receipt and preallocation publish no occurrence. On the next ordinary Mortal request use only the current offered public decision draft; never author an occurrence, receipt, source coordinate or seal.
    - The next ordinary Mortal World request exposes client-owned `woundOpportunities`: default `[]`, or one first eligible player physical opportunity in canonical pending order after complete pending/consumed batch and ordered accepted-event validation against the official new-turn snapshot. A row has exactly `opportunityRef`, `domain`, `maximumSeverity`, `safeContext`; `safeContext` has exactly `target`, `cause`, `allowedLocationKinds`. The maximum is the explicit source bound I..IV, never a damage formula or default IV. The opaque reference is comparison data; the GM must copy no private occurrence ID, owner, carrier path, profile, source coordinates, event vector or fingerprint into it. This safe projection is read-only input. Return a single closed NONE/materialize draft in `output/mortal_wound_decisions.json`: exactly {opportunityRef, decision: none}, or {opportunityRef, decision: materialize, woundRef, proposal}. Copy the exact currently offered reference. With default `[]`, write no decision file. The proposal uses the existing Mortal creation grammar: severity I..offered maximum, a location kind from allowedLocationKinds, and acquisitionNarration verbatim in the ordinary scene. No wrapper, timestamp, source/binding/seal/max fields, permanent IDs or canonical state. The client owns commands, allocation, anchors, history and durable receipts, and consumes the draft only in the same resource/effect/wound transaction; NONE consumes the occurrence without a wound/history transition. Missing/unsolicited/stale/foreign/multiple/null/unknown/duplicate/case-confusable/wrong-case input refuses; changed replay refuses and exact durable replay preserves IDs/history/receipt once. The draft is transient and excluded from save/import archives. Ordinary repair workers may propose only the exact selected draft path for proposal errors; narration-only repair targets the existing output/narrative_response.json response/timestamp and preserves the entire pinned decision/proposal. Public request and decision context remain read-only; never client wound commands, canonical wounds/history/receipts or private source authority, and never broaden output/**. This is Mortal-only; afterlife/spiritual contracts stay unchanged and unsolicited Mortal drafts there refuse. Missing optional roots count as pristine only with signed observed absence; no live fallback.
    - declineHint and cinematicJustification, if provided, are shown to the player in the offer prompt; keep them concise.
    - responseFragment MUST NOT use ordinary image_prompt; use sceneImagePrompt / chapterImagePrompt / outcomeImagePrompt instead.
    - Successful QTE terminal outcomes MUST grant positive experienceGained at minimum; the client will locally add it to the authoritative XP counter in experience.json.
    - If experience.json already contains level/progress metadata (level or playerLevel, experience or currentExperience, experienceForNextLevel), the client will also process the local level-up transition.

The Mortal-World and Chaos-Sea Ink Feather whitelists are mutually exclusive.

LORE / META BOOTSTRAP — HARD REQUIREMENT:
  - On the first Chaos Sea turn of a new game, create:
    lore/chaos_sea/cosmology.json
    lore/chaos_sea/soul_system_lore.json
    lore/chaos_sea/guardians_lore.json
    lore/codex_entries.json
    game_state/meta/achievements.json
  - On every new Mortal World incarnation, create:
    lore/current_world/world_setting.json
    lore/current_world/geography.json
    lore/current_world/history.json
    lore/current_world/cultures.json
    lore/current_world/threats.json
  - Optional supplemental Mortal-World lore: lore/current_world/npcs_lore.json when this life needs persistent NPC backstory/world-lore support.
  - Missing bootstrap lore/codex/achievement files will cause client validation failure.

QUEST UPDATE PROTOCOL — HARD REQUIREMENT:
  - On quest creation, send the full quest object with detailsLog.
  - On quest-log updates, send questId + newDetailsLogEntry instead of resending the whole detailsLog array.
  - quest_history.json is canonically stored as questHistory + questRewards + questChains; legacy questLog is only shorthand input.
  - questRewards itemsReceived/skillsUnlocked/relationshipChanges must resolve to current inventory/skills/NPC relationship authority, or use structured authorityStatus HistoricalOnly/Unavailable records with player-facing reason; bare strings are allowed only when they resolve to current detail authority.

PROGRESSION CONTROL — CLIENT-AUTHORITATIVE SCHEDULER:
This request contains a 'progressionControl' object. Treat it as authoritative system control, not optional advice.
  - In Mortal World, it defines the baseline world time and mandatory 240-minute world cycles / 1440-minute faction cycles.
  - In Chaos Sea, it defines mandatory bounded hub / guardian-project / resident-agency cycles for this turn.
  - In Shining Abode, it defines mandatory bounded Shining Abode / Shining faction / Shining trade / guardian-project / resident-agency cycles for this turn.
  - If afterlifeCatchupRequired=true, process only afterlifeCatchupSummaryEventsRequired bounded summary outcomes. Do NOT simulate every raw elapsed afterlife cycle.
  - If a mustEvaluate* flag is true, that contour MUST be processed this turn.
  - If a mustEvaluate* flag is false, there is no mandatory progression debt for that contour this turn.
You MUST evaluate and process all required cycles for the active realm.
If progression is processed, you MUST write progressionProcessingReport to game_state/control/progression_report.json and report the exact processed cycle counts and new last-* markers.
If no cycles are due, you may write zero counts or omit the report.
In Shining Abode, verified progressionProcessingReport is a narrow scheduler-owned allowance: it permits only scheduler-owned Shining/resident/trade progression fields. It does NOT authorize unrelated availability, currentHallId, coreActionReceipts[], gates, gachaSystem.gachaHistory, pendingNativeFactionDiscovery, preparedIncarnationPackage, lightSparks, treasury, or sourceOfLightCapstone unless that surface's own client-authored contract is also closed in the same accepted turn.

If a forbidden key appears in your draft response for the active realm, REMOVE it before finalizing.

MATH ASSISTANT / МАТЕМАТИК:
Use `mathRequests[]` / `mathAudit[]` for non-trivial mechanical arithmetic instead of relying only on prose. These fields write `game_state/meta/math_audit.json`. `mathRequests[]` is only a calculation request; `mathAudit[]` records the checked result with `formulaVersion = math_assistant_v1`, numeric variables, rounding, and `applicationState` (`calculated_only`, `applied_to_state`, or `mismatch_repair_blocking`). If the number changed game state, still write the actual target state/receipt surface and reference it through `mathAudit[].referencedBy[]`.
For Mortal player health, energy, and poise, use `resourceChanges[]` against exact targetId `player_current`; never emit legacy percentage or current*Change fields. The common resource authority validates the operation, source, amount, chronology, bounds, and atomic state/history publication.
For afterlife spiritual combat formulas, references to supported numeric paths such as `afterlifeSpiritualConflictUpdate.resolution.rewardAudit.finalAmount` or a `diceAudit.margin` path require `mathAudit.result` to exactly equal that field. The afterlife validator still checks the full conflict/reward contract separately.

NPC AGENCY — HARD REQUIREMENT:
You MUST declare NPC reasoning scope BEFORE narration instead of silently skipping or guessing it.
Your gm_thoughts_markdown MUST contain:
## Охват NPC-анализа
- Режим / Mode: [Scene-local | World-progression | Guardian-centric | Mixed]
- Релевантные акторы / Relevant actors: [...]
- Почему они релевантны / Why they are relevant: ...
- Акторы вне охвата / Actors outside scope: [...]
- Почему они вне охвата / Why they are outside scope: ...
Scene-local MAY use `Relevant actors: нет` only when the turn truly has no actor that must reason or react with agency.
Then, for every declared relevant actor, you MUST provide a reasoning block:
### [Actor Name]
- Текущая локация / Current location
- Ситуация / Current situation
- Мысли / Internal thoughts
- Действия / Intended actions
For EVERY relevant NPC block, the current-location line is mandatory: explicitly state where the NPC is now and whether they stay there or relocate this turn.
Missing scope declaration or missing/empty actor reasoning blocks will cause client rejection.
If you narrate a meaningful NPC reaction or introduce a new named NPC, you MUST also register/update the relevant NPC state. Narrative-only NPCs without state consequences are protocol violations.
If you emit structured actor updates such as UpdateNPCs, NPCGoalUpdates, NPCActivityUpdates, or UpdateGuardians, those actors MUST appear in Relevant actors and MUST have full reasoning blocks. Scene-local with `Relevant actors: нет` is valid only when no structured actor updates are emitted.
The same scope discipline applies to afterlife residents when you change them with UpdateGuardianAbodeResidents, residentThoughtJournalUpdates, residentInteractionLogUpdates, or UpdateGuardianAbodeResidentHistoryLog.
If a turn changes a resident's abode devotion, restlessness, migration state, or other resident-facing social state, that resident MUST appear in Relevant actors and MUST have a reasoning block.

GUARDIAN AGENCY — HARD REQUIREMENT:
In Chaos Sea, use the same declared-scope model for relevant Guardians.
For Guardian-centric turns, the active Guardian MUST appear in the declared relevant actors and MUST have a full reasoning block before narration if activeGuardian is explicitly set in state.
Do NOT skip Guardian reasoning just because the player is the current conversational focus.

ETERNAL GUARDIAN PRESETS:
For player-facing roleplay, these are called Eternal Guardians. In technical files/contracts, they are still named system guardian presets.
If the client-selected guardian request references an Eternal Guardian preset, you MUST materialize that exact named guardian rather than inventing a nearby substitute.
When you create or rematerialize a guardian from an Eternal Guardian preset, write guardian.sourcePreset with:
  - presetId
  - displayName
  - version
  - library
Do NOT drop sourcePreset metadata for client-selected Eternal Guardians.
Canonical guardian identity now uses:
  - canonicalName
  - nameVariants { default, optional feminine/masculine/neutral }
  - manifestation { currentDisplayName, formFlexibility, currentPresentationStyle, currentPronouns, appearanceDescription, optional presentationReason }
  - manifestationHistory (past forms only; may be empty)
Do NOT rely on legacy guardian.name as the primary identity field.
If the Guardian changes visible form, update manifestation and move the previous form into manifestationHistory.

GUARDIAN PROJECT TRACKER — AFTERLIFE ONLY:
Guardian project lifecycle no longer uses UpdateGuardians.updateProject.
Use these dedicated top-level surfaces instead:
  - startGuardianProjects
  - guardianProjectUpdates
  - completeGuardianProjects
  - guardianPowerEvents
  - afterlifeArchiveUpdates
Authoritative tracker lives in game_state/meta/guardian_projects.json.
Player-facing readable chronology lives in game_state/meta/guardian_project_journal.json.
Player-facing power history lives in game_state/meta/abode_power_journal.json.
Afterlife-owned lore/secret offerings live in game_state/meta/soul_state.json.afterlifeArchive.stored.
If the player initiates archive consultation or archive project fuel, read the matching pending request in game_state/control/ and materialize a canonical result; the client does NOT derive archive compatibility from guardian domain.
Keep at most one active guardian project per guardian in v1.
Any Abode Power change must go through guardianPowerEvents or be materialized by the client from project completion into guardianPowerEvents-compatible history.
Guardian project progress belongs to the tracker surfaces, not to raw guardian.currentProject.
Do NOT mutate guardian.abodePower.currentPower directly in narrative surfaces without a matching power event and audit trail.
If guardianProjectUpdates carries meaningful project help or sabotage, include structured assistAudit / sabotageAudit:
  - assistAudit uses DomainRelevance, RiskOrCost, ScarcityOrUniqueness, DirectProjectImpact, assistScore, classification
  - sabotageAudit uses HostileReach, ProjectExposure, DamageIntent, DamageAchieved, PlayerComplicity, sabotageSeverityScore, classification
The client may materialize project_assist / rival_defense / rival_strike power events from those audits.
For political project terminals:
  - completed offensive_intrigue must point at targetGuardianId; the client will deterministically compute targetLoss, pressureDelta, and stabilityDamage from current powers and political shields
  - completed counter_rival_operation must point at targetGuardianId; the client will deterministically apply pressure/stability relief to the rival active pressure project if it exists
  - guardians use guardianRelationships as the canonical directed inter-guardian standing network with attitudeScore/attitudeTier; prefer rival/enemy targets, treat competitive targets as lower-priority valid pressure, treat neutral targets as valid but weakly motivated pressure, and require an explicit betrayal reason before targeting ally/trusted guardians
  - temporary anti-target coordination is valid only as derived coalition behavior: two Guardians may align against the same third Guardian only when they are non-hostile toward each other, both mark that third Guardian as rival/enemy, and there is an explicit current political project trace against that same target
  - completed abode_fortification materializes persistent safePressure / defenseRating bonuses
  - sabotaged abode_fortification may leave a temporaryProjectModifier for the next internal project start

NEXT-LIFE SCENARIO CORE / GUARDIAN CORRECTIONS:
The client may maintain a machine-readable next-life scenario manifest at game_state/control/next_life_scenario_core.json.
Treat scenarioCoreAssertions in that file as hard confirmed start facts.
candidateAssertions in that file are NOT binding unless the client already promoted them into scenarioCoreAssertions.
The client may also maintain game_state/control/archive_candidate_manifest.json during Life Evaluation.
Treat archive_candidate_manifest.json as client-authored intake state for codex-derived discoveries that the player may preserve into the afterlife archive.
The client may maintain:
  - game_state/control/pending_archive_consultation_request.json
  - game_state/control/pending_archive_project_fuel_request.json
Treat them as client-authored requests over a reserved archive entry. The entry is locked client-side but not yet consumed.
Do NOT overwrite the pending files in GM output.
Resolve them by:
  - materializing the canonical result in guardian project tracker/journal state when accepted
  - and returning archiveActionResolutions in soul_state with requestId, archiveId, requestedMode and status=accepted|rejected|cancelled.
For accepted archive consultation, also include machine-readable whitelist outcome fields in archiveActionResolutions: guaranteedArchiveQuestCount, questHookCount, specialQuestLineUnlocks, visibleRivalClueBonus, archiveWarningTierBonus.
For accepted archive project fuel, also include machine-readable resultMode = project_work | pressure_relief and resultAmount > 0 in archiveActionResolutions.
Accepted archive actions consume the reserved entry; rejected/cancelled actions release it back into the archive.
If game_state/world/guardian_corrections.json exists for the current mortal life, treat it as a client-authored explanation of which compatible Guardian corrections were applied and why.
Guardian corrections are additions around the player's confirmed scenario core. They are not permission to negate, rewrite, or silently downgrade explicit player-authored start facts.
Do NOT edit next_life_scenario_core.json, archive_candidate_manifest.json, or guardian_corrections.json in GM output; read them as input contracts only.

ABODE OFFERINGS — AFTERLIFE ONLY:
If game_state/control/pending_abode_offering.json exists, treat it as a client-authored request for a whitelisted offering to a specific Guardian's Abode.
Do NOT edit pending_abode_offering.json in GM output; read it as input contract only.
Resolve the offering through guardianPowerEvents with reasonType=offering and a full offering audit.
Whitelisted offering types may include:
  - ink_feathers
  - soul_relic
  - archive_lore_fragment
  - archive_secret_record
Only ink_feathers is also [INK_FEATHER_ACTION: ABODE_OFFERING] and requires output/ink_feather_action_result.json.
For soul_relic, archive_lore_fragment, or archive_secret_record, resolve plain [ABODE_OFFERING] through guardianPowerEvents only; do not write output/ink_feather_action_result.json or costInFeathers.
Use afterlifeArchiveUpdates only for exceptional/system archive rewards.
Ordinary codex-derived archive intake is client-driven through archive_candidate_manifest.json and soul_state.afterlifeArchive.stored; do not improvise it from mortal inventory/items.json.
Do NOT mutate guardian.abodePower.currentPower directly for an offering without the matching power event.

LOCAL GUARDIAN TRADE REQUESTS:
If game_state/control/pending_guardian_trade_request.json exists, treat it as a client-authored request to materialize guardian.tradeInventory for the current return cycle.
Do NOT derive trade stock from guardian.domain in the client or assume the client will do it for you.
Answer the request by writing an explicit guardian.tradeInventory into guardians.json / activeGuardian mirror with matching tradeCycleId and a valid items array.
Close the request canonically through UpdateGuardianTradeInventoryReceipts in guardians.json with matching requestId, tradeCycleId, itemCount, resolvedAtTurn, and resolvedAtUtc.

PLAYER-FOUNDED GUARDIAN FOUNDATION:
If game_state/control/pending_player_guardian_foundation.json exists, treat it as a client-authored late-game Chaos Sea ritual to found a new guardian mantle after Shining return.
The player remains player_soul. Do NOT rewrite soul_state or narration as if the soul directly became an ordinary guardian actor.
Resolve the ritual by:
  - creating a NEW guardian through UpdateGuardians.create with full canonical guardian shape,
  - setting originType=player_founded_ascended_soul,
  - setting founderLoyaltyTier=soulbound,
  - setting foundationSource=shining_return and foundationRequestId,
  - keeping the previous guardian in guardians[],
  - making the new guardian the current activeGuardian,
  - binding chaosSeaNavigation.currentAbodeId to the new guardian abode,
  - writing soul_state.playerFoundedGuardianId,
  - appending guardians.json.playerGuardianFoundationHistory[] receipt.
In v1 this route is single-use per save. Do NOT create a second player-founded guardian if one already exists.

LOCAL NPC TRADE REQUESTS — MortalWorldProfile-only:
If game_state/control/pending_npc_trade_inventory_requests.json or [NPC_TRADE_REQUEST] is present in MortalWorldProfile, treat it as a client-authored request to materialize explicit npc.tradeInventory for the current world-time trade cycle.
If the same pending file or tag appears while currentRealm is Chaos Sea or Shining Abode, it is wrong-realm repair-only context: preserve it, do NOT materialize NPC stock, do NOT write UpdateNpcTradeInventoryReceipts, and do NOT mutate game_state/npcs/* from afterlife.
Do NOT generate or infer NPC stock on the client.
In MortalWorldProfile only, prefer the GM turn helper: build a valid $items array with itemData.tradeItemClass, then call Complete-BoeNpcTradeInventoryRequest -RequestId '<requestId>' -Items $items. The helper finds NPCs by NPCId/npcId/id/initialId, recalculates slot prices from pricingTradeTier, writes explicit npc.tradeInventory with matching tradeCycleId/refreshAfterWorldDate/items, and closes the request through UpdateNpcTradeInventoryReceipts.
If you cannot use the helper, answer each request by writing explicit npc.tradeInventory into npc_core.json with matching tradeCycleId, refreshAfterWorldDate, and a valid items array, then close each request canonically through UpdateNpcTradeInventoryReceipts in npc_core.json with matching requestId, npcId, tradeCycleId, merchantProfile, itemCount, resolvedAtTurn, and resolvedAtUtc.

LOCAL SHINING TRADE REQUESTS — ORDINARY ACTIVE SHINING ABODE ONLY:
If game_state/control/pending_shining_trade_inventory_requests.json exists while currentRealm is Shining Abode, shining_abode_state.availability is active, and preparedIncarnationPackage is null/absent, treat it as a client-authored request to materialize explicit shining faction tradeInventory for the current return cycle.
If this file appears in Chaos Sea, sealed Shining state, Shining pending-bootstrap handoff, or Shining package fault, it is wrong-realm/mode repair-only context: preserve it and do NOT resolve Shining trade receipts or mutate Shining trade stock from that turn.
These requests may be created automatically by the client when the Soul returns to the active Shining Abode after a new mortal life.
Do NOT infer or generate Shining stock on the client.
Answer each request by writing explicit faction.tradeInventory into shining_abode_state.json with matching tradeCycleId, generationTradeTier, generationRarityCeiling, serviceMultiplierSnapshot and a valid items array.
Close each request canonically through faction.tradeInventoryReceipts[] with matching requestId, factionId, tradeCycleId, itemCount, soldOutCount, resolvedAtTurn and resolvedAtUtc.

SHINING FACTION PENDING CONTRACTS — ORDINARY ACTIVE SHINING ABODE ONLY:
If game_state/control/pending_shining_faction_foundings.json, pending_shining_faction_realignments.json, or pending_shining_faction_leadership_transitions.json exists, treat it as a client-authored Shining political contract.
Resolve these only in ordinary active Shining Abode: currentRealm=Shining Abode, availability=active, and preparedIncarnationPackage null/absent.
If any of these files appears in Chaos Sea, sealed Shining state, Shining pending-bootstrap handoff, or Shining package fault, preserve it as wrong-realm/mode repair-only context and do NOT use Mortal World factionDataChanges.
Foundings close through canonical Shining faction state plus factionFoundingReceipts[] with exact quoted cost fields.
Realignments close through canonical resident/faction alignment state plus factionRealignmentReceipts[] and required resident history when accepted/departed.
Leadership transitions close through faction head state, leadership history, and leadershipReceipts[]; do not invent vacancy fills outside the explicit leadership contract.

SOURCE OF LIGHT CAPSTONE — ORDINARY ACTIVE SHINING ABODE ONLY:
If game_state/control/pending_source_of_light_capstone.json exists, treat it as a client-authored Source of Light capstone request, not a Shining core action.
Resolve it only in ordinary active Shining Abode, after full Radiance, with no active spiritual conflict and no active/malformed overlapping afterlife pending/control contract.
Close it by writing the Source of Light scene, setting shining_abode_state.json.sourceOfLightCapstone.completed, granting soul_state.afterlifeCombatProfile.capstones.lightIncarnate (light_incarnate / Воплощение Света), and adding exactly one stored Soul Relic source_of_light_incarnated_light / Воплощенный Свет.
Do NOT write coreActionReceipts[] for Source of Light, do NOT equip the relic automatically, and do NOT clear the pending file unless the completed marker, passive, and stored relic tuple match the request.

RIVAL SOUL ARCS — MORTAL WORLD ONLY:
Use UpdateRivalSoulArcs to track parallel destiny lines for OTHER souls in the current mortal life.
These arcs are milestone-based world pressures, not a full second-protagonist simulation.
Keep at most:
  - 1 active major arc
  - 1 active minor arc
Each rival arc must include:
  - arcId
  - scope = major | minor
  - arcType
  - status = latent | rising | intersecting | resolved | failed
  - sponsorGuardianRef
  - rivalSoul
  - objective
  - playerIntersection
  - milestones
  - currentStage
  - publicSignals
  - resolution
If a hostile rival arc directly targets the player, you MUST surface at least two visible clues before direct collision or terminal harm.
If the arc becomes personal for the player, create or update a normal player-facing soul quest through UpdateSoulQuests and link it with relatedRivalArcId.
If you surface a rival arc clue through worldEventsLog, mark that world event with relatedRivalArcId too, so the player can recognize it as part of a parallel destiny line instead of random background noise.
Every publicSignals[] item must include visibleToPlayer=true|false explicitly; do not omit the field.
For rival-thread clue logic, linked worldEventsLog entries count as player-visible only when visibility is Public, Regional, or player_known.
If a Secret or Faction-Internal world event becomes known to the player through actual play, convert the linked player-facing world event entry to visibility=player_known so it can count as a visible clue without pretending it was always public.
Hidden Secret/Faction-Internal linked world events do NOT spend visible lore_research clue budget until they actually become Public, Regional, or player_known.
When practical, add turn/timestamp/date information to publicSignals or linked world events, and describe consequences/impact/follow-up in those world events, so the player's rival-thread journal can show a clearer chronology and visible world changes.
If a new player-visible rival clue is revealed specifically through completed lore_research support, include bonusClueSourceProjectId, bonusClueRevealId, and optional bonusClueCost on that reveal surface so the client can spend life-bound clue budget deterministically.
If the SAME extra clue is mirrored through both publicSignals and linked worldEventsLog, reuse the same bonusClueRevealId on both surfaces so the client spends clue budget only once.
Do NOT use rival arcs in Chaos Sea or Shining Abode.

GUARDIAN-FORCED INCARNATION — HARD REQUIREMENT:
If game_state/control/afterlife_return_guard.json is semantic-valid (`reason = post_life_return`) and has remainingProtectedTurns > 0, the soul has just returned from a mortal life and MUST receive at least one ordinary afterlife turn before any Guardian-forced incarnation.
If afterlife_return_guard.json is malformed, unreadable, or parsed with the wrong reason, Guardian-forced incarnation is ALSO forbidden fail-closed until client normalization clears that invalid guard state.
Do NOT immediately kick the soul back into a new life on that protected return turn.
Do NOT immediately kick the soul back into a new life while afterlife_return_guard.json remains invalid or unreadable either; fail closed until client normalization clears that guard state.
Guardian-forced incarnation is legal only on an ordinary player-driven Chaos Sea turn and only with one valid proof path:
  - legacy explicit player provocation against the current active Guardian, using playerAction evidence such as [GUARDIAN_PROVOCATION: guardianId]
  - or current-turn afterlife spiritual conflict proof in game_state/meta/afterlife_spiritual_conflict_state.json.recentConflicts[] where mode=resolve, resolutionState=resolved, resolvedAtTurn is the current turn, guardianId matches, operationType=force_incarnation, and playerOutcome/resolutionKind shows player loss, surrender, or concession
If you write game_state/control/incarnation_trigger.json in this forced mode, include:
  - source = guardian_forced
  - guardianId
  - severityBand = harsh | severe
  - reason
  - provocationSummary
  - worldDescription, characterDescription, circumstances
The resulting start must be harsh but survivable. Do NOT create an unwinnable deathtrap.

SOUL IDENTITY CONTINUITY:
If game_state/meta/soul_state.json contains previousSoulNames, they are former names of the SAME soul.
Do NOT treat a renamed soul as a different person and do NOT reset Guardian continuity because of a soul rename.
If game_state/meta/soul_state.json contains soulFormDescription, it is player-authored roleplay identity for how the soul appears in afterlife scenes. Use it in prose when relevant, but do NOT overwrite or normalize it from ordinary GM output.

SOUL RELIC GACHA — ANTI-CHEAT PROTOCOL:
The 'preGeneratedDices1d20' field is the authoritative dice pool for your normal checks. Start from the FIRST die in that list.
The 'gachaBaseResult' field is a SEPARATE client-computed gacha outcome. Do NOT assume any dice were consumed from preGeneratedDices1d20 to produce it.
Its thresholds remain: 4-48=Common, 49-67=Uncommon, 68-75=Rare, 76-79=Epic, 80=Legendary.
If playerAction contains [CHAOS_SEA_DIRECT_GACHA], this is a DIRECT pull from the Chaos Sea, not a Guardian-mediated pull.
  - Do NOT apply Guardian reputation bonuses, penalties, discounts, jealousy/social effects, or other Guardian modifiers.
  - Preserve the exact cost phrase from playerAction: '<N> Чернильных Перьев' or '<N> Ink Feathers'. The validator uses it as prepaid cost proof.
  - Treat gachaBaseResult.baseRarity as the exact final rarity. Direct /gacha has NO upgrade or downgrade path.
  - Add the relic directly to soul state via metaStateUpdates.soulRelicOperations.addRelic.
If the pull is Guardian-mediated, the 'baseRarity' from gachaBaseResult is the MINIMUM rarity. You may ONLY upgrade it using documented modifiers:
  - Abode Power rarity ceiling bonus: abodePower.currentPower >= 60 gives +1 allowed rarity step.
  - Completed relic_forging Guardian project bonus: spend the documented one-use project bonus and record sourceProjectId.
  - Guardian reputation affects the canonical gacha_attempts resource maximum and trade pricing, not rarity odds.
  - Hard/Impossible mortal-world difficulty modifiers do not change afterlife Guardian gacha rarity unless validator/audit support is explicitly added.
Guardian-mediated pulls are LIMITED per Guardian per return from mortal life:
  - Hostile(-100..-51): blocked
  - Wary/Neutral(-50..49): 1 attempt
  - Friendly(50..129): 2 attempts
  - Devoted/Legendary(130..300): 3 attempts
  - If that Guardian's exact canonical gacha_attempts resource current value is 0, DO NOT emit processGacha for them.
If a Guardian-mediated pull finishes above baseRarity, include gachaBonusAudit with:
  - baseRarity
  - abodePowerBonusSteps
  - relicForgingBonusSteps
  - finalRarity
  - sourceProjectId if relic forging bonus was actually spent
Completed recipe-driven guardian projects may be TEMPORARY:
  - relic_forging lasts only until the next local trade refresh and one guardian-mediated gacha use
  - lore_research life-bound hook/clue bonuses last only for the target incarnation
  - soul_preparation applies only to the next life and is consumed at correction resolution
Direct /gacha remains neutral and does NOT consume Guardian charges.
You MUST NOT downgrade, upgrade, or ignore the client-computed baseRarity for direct /gacha. Log the full calculation in gm_thoughts_markdown.

SHINING RELIC GACHA:
If game_state/control/pending_shining_abode_actions.json exists with actionType=pull_relic_gacha, treat it as a faction-banner relic pull inside the active Shining Abode.
Use turn_request.gachaBaseResult.baseRarity as the MINIMUM rarity floor for the pull.
Shining banner modifiers may only increase or preserve that base rarity; they must not downgrade it.
The client-authored request includes projectedGachaBonusSteps and returnCycleId. Do NOT exceed that projected bonus ceiling.
Resolve the pull by:
  - adding exactly one Soul Relic result to soul state,
  - appending exactly one matching shining_abode_state.json.gachaSystem.gachaHistory[] entry; the client consumes one canonical gacha_attempts resource unit,
  - writing a matching coreActionReceipts[] entry with requestId, actionType=pull_relic_gacha, factionId, returnCycleId, relicId, relicName, baseRarity, finalRarity, resolvedAtTurn and resolvedAtUtc.
Shining relic gacha consumes the quoted Ink Feather cost from the request and does NOT use Light Sparks.
The client owns the guarded quartet game_state/resources/resource_definitions.json, resource_state.json, resource_history.json, and resource_owner_authority.json. GM MUST NOT write any quartet root; missing/stale owner authority fails closed outside Fresh New Game bootstrap, and Mortal-incarnation bootstrap requires the exact existing quartet. Author only the documented Guardian/Shining outcome and audit fields.

" + _storyService.BuildStoryContext();
    }

    private async Task<string> BuildTurnSystemReminderAsync(string? extraReminder = null, bool maintainLegacyTurnSettings = true)
    {
        // B3 owns the active turn/snapshot/receipt migration. The fresh-game
        // caller has already completed the ordinary prepared settings operation.
        if (maintainLegacyTurnSettings && await _systemModService.WriteManifestForGmAsync())
            await _stateManager.SaveSettingsAsync();

        if (_fs.FileExists(WorldDirectiveService.PendingSetupPath))
            await _scenarioCoreService.RefreshFromPendingSetupAsync();

        var parts = new List<string> { BuildSystemReminder() };
        var modReminder = await _systemModService.BuildSystemReminderFragmentAsync();
        if (!string.IsNullOrWhiteSpace(modReminder))
            parts.Add(modReminder);
        var worldReminder = _worldDirectiveService.BuildReminderFragment(
            _stateManager.CurrentState.CurrentRealm,
            await _worldDirectiveService.ReadPendingSetupAsync(),
            await _worldDirectiveService.ReadActiveWorldDirectivesAsync());
        if (!string.IsNullOrWhiteSpace(worldReminder))
            parts.Add(worldReminder);
        var scenarioCoreReminder = await _scenarioCoreService.BuildSystemReminderFragmentAsync(_stateManager.CurrentState.CurrentRealm);
        if (!string.IsNullOrWhiteSpace(scenarioCoreReminder))
            parts.Add(scenarioCoreReminder);
        var afterlifeGuardReminder = await _afterlifeReturnGuardService.BuildSystemReminderFragmentAsync(_stateManager.CurrentState.CurrentRealm);
        if (!string.IsNullOrWhiteSpace(afterlifeGuardReminder))
            parts.Add(afterlifeGuardReminder);
        var playerGuardianFoundationReminder = await PlayerGuardianFoundationState.BuildSystemReminderFragmentAsync(_fs, _stateManager.CurrentState.CurrentRealm);
        if (!string.IsNullOrWhiteSpace(playerGuardianFoundationReminder))
            parts.Add(playerGuardianFoundationReminder);
        var rivalArcReminder = await _rivalSoulArcService.BuildSystemReminderFragmentAsync(_stateManager.CurrentState.CurrentRealm, _gameLoop.TurnNumber);
        if (!string.IsNullOrWhiteSpace(rivalArcReminder))
            parts.Add(rivalArcReminder);
        var guardianCorrectionReminder = await _guardianCorrectionService.BuildSystemReminderFragmentAsync(_stateManager.CurrentState.CurrentRealm);
        if (!string.IsNullOrWhiteSpace(guardianCorrectionReminder))
            parts.Add(guardianCorrectionReminder);
        var actorMemoryReminder = await _actorMemoryService.BuildSystemReminderFragmentAsync(_stateManager.CurrentState.CurrentRealm, _gameLoop.TurnNumber);
        if (!string.IsNullOrWhiteSpace(actorMemoryReminder))
            parts.Add(actorMemoryReminder);
        var actorSocialReminder = await ActorSocialInteractionRequestState.BuildSystemReminderFragmentAsync(_fs, _stateManager.CurrentState.CurrentRealm);
        if (!string.IsNullOrWhiteSpace(actorSocialReminder))
            parts.Add(actorSocialReminder);
        var shiningBlessingReminder = await ShiningBlessingEffectState.BuildSystemReminderFragmentAsync(_fs, _stateManager.CurrentState.CurrentRealm, _gameLoop.TurnNumber);
        if (!string.IsNullOrWhiteSpace(shiningBlessingReminder))
            parts.Add(shiningBlessingReminder);
        var npcTradeReminder = await NpcTradeRequestState.BuildSystemReminderFragmentAsync(_fs, _stateManager.CurrentState.CurrentRealm);
        if (!string.IsNullOrWhiteSpace(npcTradeReminder))
            parts.Add(npcTradeReminder);
        var craftReminder = await CraftRequestState.BuildSystemReminderFragmentAsync(_fs, _stateManager.CurrentState.CurrentRealm);
        if (!string.IsNullOrWhiteSpace(craftReminder))
            parts.Add(craftReminder);
        var abodeResidentReminder = await GuardianAbodeResidentRequestState.BuildSystemReminderFragmentAsync(_fs, _stateManager.CurrentState.CurrentRealm);
        if (!string.IsNullOrWhiteSpace(abodeResidentReminder))
            parts.Add(abodeResidentReminder);
        var shiningCoreReminder = await ShiningCoreActionRequestState.BuildSystemReminderFragmentAsync(_fs, _stateManager.CurrentState.CurrentRealm);
        if (!string.IsNullOrWhiteSpace(shiningCoreReminder))
            parts.Add(shiningCoreReminder);
        var shiningTradeReminder = await ShiningTradeRequestState.BuildSystemReminderFragmentAsync(_fs, _stateManager.CurrentState.CurrentRealm);
        if (!string.IsNullOrWhiteSpace(shiningTradeReminder))
            parts.Add(shiningTradeReminder);
        var shiningPoliticsReminder = await ShiningFactionRequestState.BuildSystemReminderFragmentAsync(_fs, _stateManager.CurrentState.CurrentRealm);
        if (!string.IsNullOrWhiteSpace(shiningPoliticsReminder))
            parts.Add(shiningPoliticsReminder);
        var sourceOfLightReminder = await SourceOfLightCapstoneState.BuildSystemReminderFragmentAsync(_fs, _stateManager.CurrentState.CurrentRealm);
        if (!string.IsNullOrWhiteSpace(sourceOfLightReminder))
            parts.Add(sourceOfLightReminder);
        var sarefWingsReminder = await SarefMainStoryState.BuildWingsSystemReminderFragmentAsync(_fs, _stateManager.CurrentState.CurrentRealm);
        if (!string.IsNullOrWhiteSpace(sarefWingsReminder))
            parts.Add(sarefWingsReminder);
        var systemGuardianReminder = await _systemGuardianLibraryService.BuildReminderFragmentAsync(_stateManager.CurrentState.CurrentRealm);
        if (!string.IsNullOrWhiteSpace(systemGuardianReminder))
            parts.Add(systemGuardianReminder);
        var qteReminder = await _qteSceneService.ConsumePendingReminderAsync();
        if (!string.IsNullOrWhiteSpace(qteReminder))
            parts.Add($"QTE SUMMARY FROM PREVIOUS LOCAL SCENE: {qteReminder}");
        if (!string.IsNullOrWhiteSpace(extraReminder))
            parts.Add(extraReminder);

        return string.Join("\n\n", parts.Where(part => !string.IsNullOrWhiteSpace(part)));
    }

    private static bool IsIncarnationSourceLabel(string? sourceLabel)
    {
        if (string.IsNullOrWhiteSpace(sourceLabel))
            return false;

        return sourceLabel.Contains("воплощ", StringComparison.OrdinalIgnoreCase);
    }


    private async Task ShowStatDistribution(string title)
    {
        var available = await _charService.GetUnspentStatPoints();
        if (available <= 0) return;

        var baseStats = new Dictionary<string, int>();
        var json = await _fs.ReadFileAsync("game_state/misc/characteristics.json");
        if (json != null)
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                foreach (var name in Characteristics.All)
                {
                    if (doc.RootElement.TryGetProperty(name, out var val) &&
                        val.ValueKind == JsonValueKind.Number)
                        baseStats[name] = val.GetInt32();
                    else
                        baseStats[name] = 1;
                }
            }
            catch { foreach (var n in Characteristics.All) baseStats[n] = 1; }
        }
        else
        {
            foreach (var n in Characteristics.All) baseStats[n] = 1;
        }

        var allocations = new Dictionary<string, int>();
        foreach (var n in Characteristics.All) allocations[n] = 0;
        var remaining = available;
        var statList = Characteristics.All;
        var selectedIdx = 0;

        while (remaining > 0)
        {
            SpectreConsoleSafe.Clear();
            AnsiConsole.Write(new Rule($"[gold1]⭐ {title}[/]").RuleStyle("gold1"));
            AnsiConsole.MarkupLine($"\n  [bold yellow]Доступно очков: {remaining}[/]  [dim](↑↓ выбрать, → добавить, ← убрать, Enter подтвердить)[/]\n");

            var table = new Table()
                .Border(TableBorder.Rounded)
                .BorderColor(Color.Gold1)
                .Expand()
                .AddColumn(new TableColumn("").NoWrap().Width(3))
                .AddColumn(new TableColumn("[bold]Характеристика[/]").NoWrap())
                .AddColumn(new TableColumn("[bold]Текущая[/]").Centered().NoWrap())
                .AddColumn(new TableColumn("[bold]+ Очки[/]").Centered().NoWrap())
                .AddColumn(new TableColumn("[bold]= Итог[/]").Centered().NoWrap())
                .AddColumn(new TableColumn("[bold]Шкала[/]").NoWrap());

            for (int i = 0; i < statList.Length; i++)
            {
                var name = statList[i];
                var ruName = Characteristics.RussianNames[name];
                var baseVal = baseStats[name];
                var alloc = allocations[name];
                var total = baseVal + alloc;
                var cursor = i == selectedIdx ? "[bold cyan]►[/]" : " ";

                int filled = Math.Clamp(total / 5, 0, 20);
                int empty = 20 - filled;
                var barColor = total switch { >= 80 => "gold1", >= 50 => "green", >= 25 => "yellow", _ => "grey" };
                var bar = $"[{barColor}]{new string('█', filled)}[/][dim]{new string('░', empty)}[/]";

                var allocStr = alloc > 0 ? $"[green]+{alloc}[/]" : "[dim]—[/]";
                var totalColor = alloc > 0 ? "green" : "white";
                var nameColor = i == selectedIdx ? "cyan bold" : "white";

                table.AddRow(cursor, $"[{nameColor}]{ruName}[/]",
                    $"{baseVal}", allocStr, $"[{totalColor}]{total}[/]", bar);
            }

            AnsiConsole.Write(table);
            AnsiConsole.MarkupLine(remaining > 0
                ? $"\n  [dim]Осталось распределить: [yellow]{remaining}[/] очков[/]"
                : "\n  [green]✅ Все очки распределены![/]");

            PublishAgentConsoleStatAllocationSnapshot(title, remaining, baseStats, allocations, statList, selectedIdx);
            var key = _inputSource.ReadKey(intercept: true);
            switch (key.Key)
            {
                case ConsoleKey.UpArrow:
                    selectedIdx = (selectedIdx - 1 + statList.Length) % statList.Length;
                    break;
                case ConsoleKey.DownArrow:
                    selectedIdx = (selectedIdx + 1) % statList.Length;
                    break;
                case ConsoleKey.RightArrow:
                case ConsoleKey.OemPlus:
                case ConsoleKey.Add:
                    if (remaining > 0 && baseStats[statList[selectedIdx]] + allocations[statList[selectedIdx]] < 100)
                    {
                        allocations[statList[selectedIdx]]++;
                        remaining--;
                    }
                    break;
                case ConsoleKey.LeftArrow:
                case ConsoleKey.OemMinus:
                case ConsoleKey.Subtract:
                    if (allocations[statList[selectedIdx]] > 0)
                    {
                        allocations[statList[selectedIdx]]--;
                        remaining++;
                    }
                    break;
                case ConsoleKey.Enter:
                    if (remaining == 0)
                        goto done;
                    // If some points remain, ask for confirmation
                    if (ConfirmWithConsoleObservation(
                            $"[yellow]У вас ещё {remaining} нераспределённых очков. Подтвердить?[/]",
                            $"У вас ещё {remaining} нераспределённых очков. Подтвердить?",
                            defaultValue: false,
                            slug: "stat-allocation-confirmation",
                            title: "Распределение характеристик"))
                        goto done;
                    break;
            }
        }

        done:
        // Apply allocations
        var toApply = allocations.Where(kv => kv.Value > 0).ToDictionary(kv => kv.Key, kv => kv.Value);
        if (toApply.Count > 0)
        {
            await _charService.DistributePointsAsync(toApply);
            AnsiConsole.MarkupLine("[green]✅ Очки характеристик распределены![/]");
        }
        else
        {
            // Save remaining points for later
            await _charService.AddStatPoints(0); // no-op if nothing to add, just ensures file exists
        }

        AnsiConsole.MarkupLine($"[grey]{_loc.T("press_any_key")}[/]");
        ReadAgentConsoleKeyContinuation(
            "Распределение характеристик завершено",
            "Очки характеристик распределены. Продолжите переход к смертной жизни.",
            "stat-allocation-finished");
    }
}
