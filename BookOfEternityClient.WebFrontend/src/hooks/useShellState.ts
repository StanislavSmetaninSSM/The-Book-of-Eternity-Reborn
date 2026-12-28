import { useCallback, useRef, useState } from 'react';
import type { BrowserApiResult, BrowserLoadStateDto, LocalWebUiSessionStatus } from '../api/contracts';
import { browserApi } from '../api/client';
import type { BrowserShellState } from '../context/ShellContext';
import { loadShellState, type PublishShellState } from './loadShellState';
import { refreshShellAfterLoad } from './refreshShellAfterLoad';
import { refreshShellAfterSave } from './refreshShellAfterSave';
import { canDisplaySettledTurnScene } from './waitForBrowserTurnSettled';

// This is a detached, confirmed settings field, never cached game-state or
// write authority. A whole-shell response may have started reading before the
// independent settings POST committed; merge only this newer confirmed field.
function withConfirmedReviewer(state: BrowserShellState, generation: string, enabled: boolean): BrowserShellState {
  if (state.status !== 'ready' || !state.settings.ok || !state.menu.ok ||
      state.menu.data.loadGeneration !== generation) return state;
  return { ...state, settings: { ...state.settings,
    data: { ...state.settings.data, mortalIndependentReviewerEnabled: enabled } } };
}

export function useShellState(advancedEnabled: boolean) {
  const [shellState, setShellState] = useState<BrowserShellState>({ status: 'loading' });
  const publicationOwner = useRef(0);
  const reviewerPublication = useRef<{ epoch: number; revision: number; latestWrite: number; generation?: string; enabled?: boolean }>(
    { epoch: 0, revision: 0, latestWrite: 0 });
  const fenceFullPublication = useCallback((): PublishShellState => {
    const { epoch, revision } = reviewerPublication.current;
    return next => setShellState(previous => {
      const state = typeof next === 'function' ? next(previous) : next;
      const current = reviewerPublication.current;
      return state !== previous && current.epoch === epoch && current.revision > revision && current.generation !== undefined && current.enabled !== undefined
        ? withConfirmedReviewer(state, current.generation, current.enabled) : state;
    });
  }, []);
  const currentGeneration = shellState.status === 'ready' && shellState.menu.ok
    ? shellState.menu.data.loadGeneration : null;
  const beginReviewerSettingPublication = useCallback(() => {
    // An unknown/replaced external chapter cannot inherit this narrow result.
    if (!currentGeneration) return undefined;
    const generation = currentGeneration;
    const original = reviewerPublication.current;
    const epoch = original.epoch;
    const write = ++original.latestWrite;
    return (enabled: boolean, isCurrent: () => boolean): boolean => {
      const current = reviewerPublication.current;
      if (!isCurrent() || current.epoch !== epoch || current.latestWrite !== write) return false;
      const revision = ++current.revision;
      current.generation = generation;
      current.enabled = enabled;
      setShellState(previous => {
        const latest = reviewerPublication.current;
        return latest.epoch === epoch && latest.revision === revision
          ? withConfirmedReviewer(previous, generation, enabled) : previous;
      });
      return true;
    };
  }, [currentGeneration]);
  const loadBrowserState = useCallback((isCurrent: () => boolean = () => true, preserveReadyOnFailure = false) => {
    return loadShellState(browserApi, fenceFullPublication(), publicationOwner, advancedEnabled, isCurrent, preserveReadyOnFailure);
  }, [advancedEnabled, fenceFullPublication]);

  const refreshAfterSave = useCallback((createdSaveId: string, isCurrent: () => boolean = () => true) => {
    return refreshShellAfterSave(browserApi, fenceFullPublication(), publicationOwner, advancedEnabled, createdSaveId, isCurrent);
  }, [advancedEnabled, fenceFullPublication]);

  // The final turn refresh is narrow and publishes only successful, current
  // session+scene DATA. A failed scene fetch never erases the previous screen.
  const refreshSettledTurn = useCallback(async (
    session: Extract<BrowserApiResult<LocalWebUiSessionStatus>, { ok: true }>,
    signal: AbortSignal,
    isCurrent: () => boolean,
    turnRefreshToken: number
  ): Promise<boolean> => {
    if (!isCurrent() || shellState.status !== 'ready' || signal.aborted) return false;
    const refresh = ++publicationOwner.current;
    const current = () => isCurrent() && publicationOwner.current === refresh;
    const game = await browserApi.getGameScreen(signal);
    if (!current() || signal.aborted || !game.ok ||
      !canDisplaySettledTurnScene(game.data.turnState.state)) return false;
    setShellState(previous => current() && previous.status === 'ready'
      ? { ...previous, session, game, turnRefreshToken }
      : previous);
    return true;
  }, [shellState.status]);

  const invalidateRefresh = useCallback(() => {
    publicationOwner.current++;
    const current = reviewerPublication.current;
    reviewerPublication.current = { epoch: current.epoch + 1, revision: 0, latestWrite: 0 };
  }, []);
  const refreshAfterLoad = useCallback((generation: string | null, isCurrent: () => boolean, allowNoActiveSession = false, state?: BrowserLoadStateDto | null) =>
    refreshShellAfterLoad(browserApi, fenceFullPublication(), publicationOwner, generation, isCurrent, allowNoActiveSession, state), [fenceFullPublication]);
  return { shellState, loadBrowserState, refreshAfterSave, refreshAfterLoad, refreshSettledTurn, invalidateRefresh, beginReviewerSettingPublication };
}
