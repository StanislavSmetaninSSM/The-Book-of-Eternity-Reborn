import type { BrowserApiClient } from '../src/api/client';
import type { BrowserShellState } from '../src/context/ShellContext';
import { loadShellState } from '../src/hooks/loadShellState';
import { describe, expect, it, vi } from 'vitest';

const ok = (data: unknown) => ({ ok: true as const, status: 200, data });
function fixture(pair: unknown, advanced = false) {
  const menu = { session: { canContinue: true }, loadGeneration: 'generation' };
  const game = { world: { turnNumber: 41 } };
  const api = {
    getStartupPresentation: vi.fn(async () => ok(pair)),
    getMainMenu: vi.fn(async () => ok(menu)),
    getGameScreen: vi.fn(async () => ok(game)),
    getSessionStatus: vi.fn(async () => ok({})),
    getAudioSettings: vi.fn(async () => ok({})),
    getClientSettings: vi.fn(async () => ok({})),
    getCommandCoverage: vi.fn(async () => ok({})),
    getLifecycleDashboard: vi.fn(async () => ok({ diagnostic: true }))
  };
  let state: BrowserShellState = { status: 'loading' };
  const run = () => loadShellState(api as unknown as BrowserApiClient,
    next => { state = typeof next === 'function' ? next(state) : next; },
    { current: 0 }, advanced);
  return { api, run, state: () => state, menu, game };
}

describe('shared ordinary startup presentation', () => {
  it('uses one joint response and does not repeat menu or game reads, preserving advanced diagnostics', async () => {
    const menu = { session: { canContinue: true }, loadGeneration: 'generation' };
    const game = { world: { turnNumber: 41 } };
    const f=fixture({menu,game,noActiveSession:false},true);await f.run();
    expect(f.api.getStartupPresentation).toHaveBeenCalledTimes(1);
    expect(f.api.getMainMenu).not.toHaveBeenCalled();
    expect(f.api.getGameScreen).not.toHaveBeenCalled();
    expect(f.api.getLifecycleDashboard).toHaveBeenCalledTimes(1);
    const state=f.state();expect(state.status).toBe('ready');
    if(state.status==='ready'){
      expect(state.menu).toEqual(ok(menu));expect(state.game).toEqual(ok(game));
      expect(state.lifecycle).toEqual(ok({diagnostic:true}));
    }
  });

  it('preserves the menu and typed no-active-session when the game is absent, without duplicate requests',async()=>{
    const menu = { session: { canContinue: false }, loadGeneration: 'generation' };
    const f=fixture({menu,game:null,noActiveSession:true});await f.run();
    expect(f.api.getStartupPresentation).toHaveBeenCalledTimes(1);
    expect(f.api.getMainMenu).not.toHaveBeenCalled();expect(f.api.getGameScreen).not.toHaveBeenCalled();
    const state=f.state();expect(state.status).toBe('ready');
    if(state.status==='ready'){
      expect(state.menu).toEqual(ok(menu));
      expect(state.game).toMatchObject({ok:false,status:404,kind:'no-active-session'});
      expect(state.commandCoverage).toEqual(ok({}));
    }
  });

  it('retains a successful game when menu presentation is unavailable',async()=>{
    const game={world:{turnNumber:41}};const f=fixture({menu:null,game,noActiveSession:false});
    await f.run();const state=f.state();expect(state.status).toBe('ready');
    if(state.status==='ready'){
      expect(state.menu).toMatchObject({ok:false,status:500,kind:'http-error'});
      expect(state.game).toEqual(ok(game));
    }
    expect(f.api.getMainMenu).not.toHaveBeenCalled();
    expect(f.api.getGameScreen).not.toHaveBeenCalled();
  });
});
