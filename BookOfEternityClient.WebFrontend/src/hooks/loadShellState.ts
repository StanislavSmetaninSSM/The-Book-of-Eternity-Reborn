import type { BrowserApiClient } from '../api/client.js';
import type { BrowserApiFailure, BrowserApiResult, BrowserStartupPresentationDto } from '../api/contracts.js';
import type { BrowserShellState } from '../context/ShellContext.js';
import { settledToResult } from './shellStateResult.js';

export interface ShellRefreshOwner { current: number }
export type PublishShellState = (state: BrowserShellState | ((previous: BrowserShellState) => BrowserShellState)) => void;

// Null surfaces are distinct from the transport result of the joint request.
function startupSurface<K extends 'menu' | 'game'>(
  result: BrowserApiResult<BrowserStartupPresentationDto>, surface: K
): BrowserApiResult<NonNullable<BrowserStartupPresentationDto[K]>> {
  if (!result.ok) return result;
  const data = result.data?.[surface];
  if (data != null) return { ok: true, status: result.status, data: data as NonNullable<BrowserStartupPresentationDto[K]> };
  const noActive = surface === 'game' && result.data?.noActiveSession === true;
  const message = noActive ? 'Активная глава не найдена.' : 'Не удалось подготовить состояние книги.';
  const failure: BrowserApiFailure = { ok: false, status: noActive ? 404 : 500,
    kind: noActive ? 'no-active-session' : 'http-error', message, playerMessage: message };
  return failure;
}

// All settings/audio refreshes share publication ownership in their ShellProvider.
export async function loadShellState(
  browserApi: BrowserApiClient,
  setShellState: PublishShellState,
  publicationOwner: ShellRefreshOwner,
  advancedEnabled: boolean,
  requestIsCurrent: () => boolean = () => true,
  preserveReadyOnFailure = false
): Promise<void> {
  if (!requestIsCurrent()) return;
  const refresh = ++publicationOwner.current;
  const isCurrent = () => publicationOwner.current === refresh && requestIsCurrent();
  setShellState((prev) => prev.status === 'ready' ? prev : { status: 'loading' });

  // One ordinary current-generation presentation for the actual browser
  // client; legacy/mock clients without the method retain their own routes.
  // An issued joint request never falls back to repeat menu/game reads.
  const startup = browserApi.getStartupPresentation?.();
  const results = await Promise.allSettled([
    startup ? startup.then(result => startupSurface(result, 'menu')) : browserApi.getMainMenu(),
    browserApi.getSessionStatus(),
    startup ? startup.then(result => startupSurface(result, 'game')) : browserApi.getGameScreen(),
    browserApi.getAudioSettings(),
    browserApi.getClientSettings(),
    browserApi.getCommandCoverage()
  ]);

  if (!isCurrent()) return;
  const menu = settledToResult(results[0]);
  const session = settledToResult(results[1]);
  const game = settledToResult(results[2]);
  const audio = settledToResult(results[3]);
  const settings = settledToResult(results[4]);
  const commandCoverage = settledToResult(results[5]);

  const allFailed = [menu, session, game, audio, settings, commandCoverage].every((result) => !result.ok && result.kind === 'network-error');

  if (allFailed) {
    setShellState(previous => !isCurrent() || (preserveReadyOnFailure && previous.status === 'ready') ? previous : {
      status: 'error',
      playerMessage: 'Локальная книга недоступна. Убедитесь, что игра запущена.',
      technicalDetails: !menu.ok ? menu.message : 'Запросы к книге не ответили.'
    });
    return;
  }

  const anyNetworkFailed = [menu, session, game, audio, settings, commandCoverage].some((result) => !result.ok && result.kind === 'network-error');

  let lifecycle = null;

  if (advancedEnabled) {
    const advResults = await Promise.allSettled([
      browserApi.getLifecycleDashboard()
    ]);
    lifecycle = settledToResult(advResults[0]);
  }

  if (!isCurrent()) return;
  setShellState({
    status: 'ready',
    connectionStatus: anyNetworkFailed ? 'partial' : 'connected',
    menu,
    session,
    game,
    audio,
    settings,
    lifecycle,
    commandCoverage
  });
}
