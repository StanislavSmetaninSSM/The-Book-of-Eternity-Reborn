import type { BrowserApiClient } from '../src/api/client';
import type { BrowserShellState } from '../src/context/ShellContext';
import { loadShellState } from '../src/hooks/loadShellState';
import { describe, expect, it, vi } from 'vitest';
import { createSettingsComponentHarness, flushPromises, nodes, ok } from './helpers/settingsComponentHarness';
import { woundCase } from './helpers/woundCommandFixtures';
import { canDisplaySettledTurnScene, waitForBrowserTurnSettled } from '../src/hooks/waitForBrowserTurnSettled';

describe('the submitted browser turn refresh', () => {
  it('reads only status until current game is settled, despite temporary read refusals', async () => {
    const pending = vi.fn<() => Promise<boolean | null>>()
      .mockResolvedValueOnce(true)
      .mockRejectedValueOnce(new Error('phase preparing'))
      .mockResolvedValueOnce(null)
      .mockResolvedValueOnce(false);
    let now = 0;
    const delays: number[] = [];
    const settled = await waitForBrowserTurnSettled(
      pending, () => true, () => now, async (delay) => { delays.push(delay); now += delay; });
    expect(settled).toBe(true);
    expect(pending).toHaveBeenCalledTimes(4);
    expect(delays).toEqual([2000, 4000, 8000, 10000]);
  });

  it('never completes a refresh after owner replacement during a status request', async () => {
    let current = true;
    const pending = vi.fn(async () => { current = false; return false; });
    expect(await waitForBrowserTurnSettled(pending, () => current, () => 0, async () => {})).toBe(false);
    expect(pending).toHaveBeenCalledTimes(1);
  });

  it('keeps following idle status until the same owner acknowledges a successful scene', async () => {
    const status = vi.fn(async () => false);
    const acknowledge = vi.fn<() => Promise<boolean>>().mockResolvedValueOnce(false).mockResolvedValueOnce(true);
    let now = 0;
    expect(await waitForBrowserTurnSettled(status, () => true, () => now,
      async (delay) => { now += delay; }, acknowledge)).toBe(true);
    expect(status).toHaveBeenCalledTimes(2);
    expect(acknowledge).toHaveBeenCalledTimes(2);
    expect(now).toBe(6000);
  });

  it('does not start a status request for an already retired owner', async () => {
    const status = vi.fn(async () => false);
    expect(await waitForBrowserTurnSettled(status, () => false)).toBe(false);
    expect(status).not.toHaveBeenCalled();
  });

  it('preserves an existing scene when the enqueue-time shell reads all fail', async () => {
    const reject = async () => { throw new Error('temporary'); };
    const api = {
      getMainMenu: reject, getSessionStatus: reject, getGameScreen: reject,
      getAudioSettings: reject, getClientSettings: reject, getCommandCoverage: reject
    } as unknown as BrowserApiClient;
    const previous = { status: 'ready', game: { ok: true } } as BrowserShellState;
    let current = previous;
    await loadShellState(api, next => { current = typeof next === 'function' ? next(current) : next; },
      { current: 0 }, false, () => true, true);
    expect(current).toBe(previous);
  });

  it('can show the accepted scene even when the read reports a write-blocked UI', () => {
    expect(canDisplaySettledTurnScene('blocked')).toBe(true);
    expect(canDisplaySettledTurnScene('ready')).toBe(true);
    expect(canDisplaySettledTurnScene('ready-gm-response')).toBe(false);
    expect(canDisplaySettledTurnScene('pending-gm-turn')).toBe(false);
  });

  it('stops at the monotonic budget and does not mistake unavailability for completion', async () => {
    let now = 0;
    const pending = vi.fn(async () => null);
    expect(await waitForBrowserTurnSettled(pending, () => true, () => now, async (delay) => { now += delay; })).toBe(false);
    expect(now).toBe(900000);
    expect(pending.mock.calls.length).toBeLessThan(94);
  });
});


describe('actual guided command result handler joins the existing queued-turn observer', () => {
  for (const queued of [true, false]) {
    it(queued ? 'follows a confirmed already-queued turn without a second POST' : 'ordinary terminal prompt completion does not start a turn observer', async () => {
      const h = createSettingsComponentHarness();
      h.shell.commandResult = woundCase('confirm');
      const view = h.commandResultView();
      const form = nodes(view.tree).find(node => node.type === 'prompt-form');
      expect(form).toBeDefined();
      const work = form!.props.onSubmit({ preventDefault() {} });
      expect(h.counts().promptPosts).toBe(1);
      const answer = { ...woundCase('result'), queuedGmTurn: queued };
      h.prompt.resolve(ok(answer));
      await work;
      expect(h.followedPromptResults).toEqual(queued ? [answer] : []);
      expect(h.counts()).toMatchObject({ promptPosts: 1, actionPosts: 0, promptCancels: 0, refreshes: queued ? 0 : 1 });
    });
  }
  it('does not POST a remounted form when the shell refuses its occupied submission owner', async () => {
    const h = createSettingsComponentHarness();
    h.shell.commandResult = woundCase('confirm');
    h.shell.beginPromptTurnFollowup = () => null;
    const view = h.commandResultView();
    const form = nodes(view.tree).find(node => node.type === 'prompt-form')!;
    await form.props.onSubmit({ preventDefault() {} });
    expect(h.counts()).toMatchObject({ promptPosts: 0, actionPosts: 0, refreshes: 0 });
  });

  it('hands a confirmed queued reply to the still-current shell even if the user left the prompt tab', async () => {
    const h = createSettingsComponentHarness();
    h.shell.commandResult = woundCase('confirm');
    const view = h.commandResultView();
    const form = nodes(view.tree).find(node => node.type === 'prompt-form')!;
    const work = form.props.onSubmit({ preventDefault() {} });
    view.unmount(); // Route navigation, not command replacement or Load.
    const answer = { ...woundCase('result'), queuedGmTurn: true };
    h.prompt.resolve(ok(answer));
    await work;
    expect(h.followedPromptResults).toEqual([answer]);
    expect(h.counts()).toMatchObject({ promptPosts: 1, actionPosts: 0, refreshes: 0 });
  });

  it('does not follow a late confirmed response after the originating command is replaced', async () => {
    const h = createSettingsComponentHarness();
    h.shell.commandResult = woundCase('confirm');
    const view = h.commandResultView();
    const form = nodes(view.tree).find(node => node.type === 'prompt-form')!;
    const work = form.props.onSubmit({ preventDefault() {} });
    h.shell.commandResult = woundCase('active');
    view.render();
    h.prompt.resolve(ok({ ...woundCase('result'), queuedGmTurn: true }));
    await work;
    expect(h.followedPromptResults).toEqual([]);
    expect(h.counts()).toMatchObject({ promptPosts: 1, actionPosts: 0, refreshes: 0 });
  });
});


describe('actual ShellProvider owns guided prompt settlement refresh', () => {
  it('keeps following after leaving the prompt view and publishes only current settled scene', async () => {
    const h = createSettingsComponentHarness();
    h.setTurnObservation(true, 'previous narrative');
    const view = h.provider();
    await flushPromises(); view.render();
    const shell = () => view.tree.props.value;
    expect(shell().gameScreen.narrative.text).toBe('previous narrative');
    const submit = shell().beginPromptTurnFollowup();
    expect(submit({ ...woundCase('result'), queuedGmTurn: true })).toBe(true);
    expect(submit({ ...woundCase('result'), queuedGmTurn: true })).toBe(false);
    shell().clearCommandResult(); // actual Back-to-scene does not retire the queued observation.
    await flushPromises(); view.render();
    expect(h.runNextTimer()).toBe(true);
    await flushPromises(); view.render();
    expect(shell().gameScreen.narrative.text).toBe('previous narrative');
    h.setTurnObservation(false, 'accepted current scene');
    expect(h.runNextTimer()).toBe(true);
    await flushPromises(); view.render();
    expect(shell().gameScreen.narrative.text).toBe('accepted current scene');
    expect(h.counts().actionPosts).toBe(0);
    expect(h.timers.size).toBe(0);
  });

  it('holds a single shell prompt submission across leave-and-return before the original response', async () => {
    const h = createSettingsComponentHarness();
    h.setTurnObservation(false, 'existing scene');
    const view = h.provider(); await flushPromises(); view.render();
    const shell = () => view.tree.props.value;
    const opened = shell().executeCommand('/лечить');
    h.command.resolve(ok(woundCase('confirm')));
    await opened; await flushPromises(); view.render();
    const first = shell().beginPromptTurnFollowup();
    expect(first).not.toBeNull();
    shell().setActiveTab('settings'); shell().setActiveTab('scene'); view.render();
    expect(shell().beginPromptTurnFollowup()).toBeNull();
    first.finish();
    const next = shell().beginPromptTurnFollowup();
    expect(next).not.toBeNull();
    first.finish(); // Stale completion cannot release a successor.
    expect(shell().beginPromptTurnFollowup()).toBeNull();
    next.finish();
    expect(h.counts().actionPosts).toBe(0);
  });

  it('retires the exact interactive result in the shell when queued reply returns after route navigation', async () => {
    const h = createSettingsComponentHarness();
    h.setTurnObservation(true, 'previous scene');
    const view = h.provider(); await flushPromises(); view.render();
    const shell = () => view.tree.props.value;
    const opened = shell().executeCommand('/лечить');
    h.command.resolve(ok(woundCase('confirm')));
    await opened; await flushPromises(); view.render();
    expect(shell().commandResult.interactiveSession).not.toBeNull();
    const publish = shell().beginPromptTurnFollowup();
    shell().setActiveTab('settings'); view.render();
    const terminal = { ...woundCase('result'), queuedGmTurn: true };
    expect(publish(terminal)).toBe(true);
    await flushPromises(); view.render();
    shell().setActiveTab('scene'); view.render();
    expect(shell().commandResult).toMatchObject({ queuedGmTurn: true, interactiveSession: null, state: 'Completed' });
    expect(h.counts().actionPosts).toBe(0);
  });

  it('cannot acquire a fresh prompt transmission owner for the old displayed form after replacement starts', async () => {
    const h = createSettingsComponentHarness();
    h.setTurnObservation(false, 'existing scene');
    const view = h.provider(); await flushPromises(); view.render();
    const shell = () => view.tree.props.value;
    const opened = shell().executeCommand('/лечить');
    h.command.resolve(ok(woundCase('confirm')));
    await opened; await flushPromises(); view.render();
    expect(shell().commandResult.interactiveSession).not.toBeNull();
    const replacement = shell().executeCommand('/replace');
    // The old form remains the displayed data until the replacement returns.
    expect(shell().beginPromptTurnFollowup()).toBeNull();
    await replacement; await flushPromises(); view.render();
  });

  it('refuses old prompt queue delivery as soon as a replacement command starts', async () => {
    const h = createSettingsComponentHarness();
    h.setTurnObservation(false, 'existing scene');
    const view = h.provider(); await flushPromises(); view.render();
    const shell = () => view.tree.props.value;
    const publish = shell().beginPromptTurnFollowup();
    const replacement = shell().executeCommand('/new-command');
    expect(publish({ ...woundCase('result'), queuedGmTurn: true })).toBe(false);
    h.command.resolve(ok(woundCase('active')));
    await replacement; await flushPromises(); view.render();
    expect(h.counts().actionPosts).toBe(0);
    expect(h.timers.size).toBe(0);
  });

  it('refuses stale prompt response after Load retires the originating shell epoch', async () => {
    const h = createSettingsComponentHarness();
    h.setTurnObservation(false, 'existing scene');
    const view = h.provider(); await flushPromises(); view.render();
    const shell = () => view.tree.props.value;
    const publish = shell().beginPromptTurnFollowup();
    const load = shell().beginLoad(); shell().finishLoad(load); view.render();
    expect(publish({ ...woundCase('result'), queuedGmTurn: true })).toBe(false);
    expect(h.timers.size).toBe(0);
    expect(h.counts().actionPosts).toBe(0);
  });
});
