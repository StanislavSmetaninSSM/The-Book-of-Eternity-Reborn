import { describe, expect, it } from 'vitest';
import { createSettingsComponentHarness, deferred, flushPromises, nodes, ok } from './helpers/settingsComponentHarness';

describe('Mortal reviewer setting',()=>{
  it('does not display an uncommitted off choice when the player immediately leaves settings',async()=>{
    const h=createSettingsComponentHarness();
    h.persistedSettings.mortalIndependentReviewerEnabled=true;
    const view=h.settings();
    const find=()=>nodes(view.tree).find(node=>node.type==='input'&&node.props['aria-label']==='Независимый проверяющий ГМа')!;
    expect(find().props.checked).toBe(true);
    find().props.onChange({target:{checked:false}});
    view.render();
    const visiblyEnabled=find().props.checked;
    const explicitPending=nodes(view.tree).some(node=>node.props?.role==='status'&&String(node.props.children).includes('Сохраняется'));
    // Navigation destroys this view before any pending timer or queued write.
    view.unmount();
    const timers=[...h.timers.values()];h.timers.clear();timers.forEach(run=>run());
    await flushPromises();
    expect(h.counts().settingsPosts).toBe(0);
    expect(h.persistedSettings.mortalIndependentReviewerEnabled).toBe(true);
    expect({visiblyEnabled,explicitPending}).toEqual({visiblyEnabled:true,explicitPending:true});
  });


  it('shows default-off and persists both explicit toggles through the settings update',async()=>{
    const h=createSettingsComponentHarness();const view=h.settings();
    const find=()=>nodes(view.tree).find(node=>node.type==='input'&&node.props['aria-label']==='Независимый проверяющий ГМа')!;
    expect(find()).toBeDefined();
    expect(find().props.checked).toBe(false);
    for(const checked of [true,false]){
      find().props.onChange({target:{checked}});
      view.render();
      expect(find().props.checked).toBe(!checked);
      expect(find().props.disabled).toBe(true);
      expect(h.timers.size).toBe(0); // reviewer dispatch does not wait for a debounce timer
      await flushPromises();view.render();view.render();
      expect(h.settingsPatches().at(-1)).toEqual({mortalIndependentReviewerEnabled:checked});
      expect(find().props.checked).toBe(checked);
      expect(find().props.disabled).toBe(false);
    }
    expect(h.counts().settingsPosts).toBe(2);
  });

  it('publishes a confirmed reviewer-only toggle to the real shell without reloading its game and menu',async()=>{
    const h=createSettingsComponentHarness(), provider=h.provider();
    await flushPromises();provider.render();
    Object.assign(h.shell,provider.tree.props.value);
    expect(h.shell.readyState.settings.data.mortalIndependentReviewerEnabled).toBe(false);
    const menu=h.shell.readyState.menu, game=h.shell.readyState.game, session=h.shell.readyState.session;
    const startupReads=h.counts().ordinaryReads, startupSettingsReads=h.counts().settingsReads;
    const view=h.settings();
    const find=()=>nodes(view.tree).find(node=>node.type==='input'&&node.props.id==='mortal-independent-reviewer')!;
    for(const checked of [true,false]) {
      find().props.onChange({target:{checked}});
      await flushPromises();provider.render();Object.assign(h.shell,provider.tree.props.value);view.render();view.render();
      expect(h.counts().ordinaryReads).toBe(startupReads);
      expect(h.counts().settingsReads).toBe(startupSettingsReads);
      expect(h.shell.readyState.settings.data.mortalIndependentReviewerEnabled).toBe(checked);
      expect(h.shell.readyState.menu).toBe(menu);
      expect(h.shell.readyState.game).toBe(game);
      expect(h.shell.readyState.session).toBe(session);
      expect(find().props.checked).toBe(checked);
    }
    view.unmount();
    const reopened=h.settings();
    expect(nodes(reopened.tree).find(node=>node.type==='input'&&node.props.id==='mortal-independent-reviewer')!.props.checked).toBe(false);
    expect(h.counts().settingsPosts).toBe(2);
  });

  it('reconciles an older already-started full settings read without cancelling its other surfaces',async()=>{
    const h=createSettingsComponentHarness(), provider=h.provider();
    await flushPromises();provider.render();Object.assign(h.shell,provider.tree.props.value);
    const stale=deferred<any>();const before={...h.persistedSettings};
    h.holdNextSettingsRead(stale.promise);
    const refresh=h.shell.loadBrowserState();
    await flushPromises();
    const reads=h.counts().ordinaryReads;
    const view=h.settings(),find=()=>nodes(view.tree).find(node=>node.props.id==='mortal-independent-reviewer')!;
    find().props.onChange({target:{checked:true}});
    await flushPromises();provider.render();Object.assign(h.shell,provider.tree.props.value);
    expect(h.shell.readyState.settings.data.mortalIndependentReviewerEnabled).toBe(true);
    expect(h.counts().ordinaryReads).toBe(reads);
    stale.resolve(ok({...before,showGmThoughts:true}));await refresh;
    provider.render();Object.assign(h.shell,provider.tree.props.value);
    expect(h.shell.readyState.settings.data.mortalIndependentReviewerEnabled).toBe(true);
    expect(h.shell.readyState.settings.data.showGmThoughts).toBe(true);
    expect(h.counts().ordinaryReads).toBe(reads);
    expect(h.counts().settingsPosts).toBe(1);
  });

  it('rejects a confirmed response belonging to a shell invalidated by Load',async()=>{
    const h=createSettingsComponentHarness(),provider=h.provider();
    await flushPromises();provider.render();Object.assign(h.shell,provider.tree.props.value);
    const publish=h.shell.beginReviewerSettingPublication();
    expect(publish).toBeTypeOf('function');
    const owner=h.shell.beginLoad();expect(owner).not.toBeNull();
    expect(publish(true,()=>true)).toBe(false);
    h.shell.finishLoad(owner);
    provider.render();Object.assign(h.shell,provider.tree.props.value);
    expect(h.shell.readyState.settings.data.mortalIndependentReviewerEnabled).toBe(false);
  });

  it('does not overlay a confirmed old-generation setting on an externally replaced chapter',async()=>{
    const h=createSettingsComponentHarness(),provider=h.provider();
    await flushPromises();provider.render();Object.assign(h.shell,provider.tree.props.value);
    const oldSettings={...h.persistedSettings}, held=deferred<any>();
    h.holdNextSettingsRead(held.promise);
    h.shell.menu={...h.shell.menu,loadGeneration:'replacement-generation'};
    const refresh=h.shell.loadBrowserState();
    await flushPromises();
    const view=h.settings(),find=()=>nodes(view.tree).find(node=>node.props.id==='mortal-independent-reviewer')!;
    find().props.onChange({target:{checked:true}});
    await flushPromises();
    held.resolve(ok(oldSettings));await refresh;
    provider.render();Object.assign(h.shell,provider.tree.props.value);
    expect(h.shell.readyState.menu.data.loadGeneration).toBe('replacement-generation');
    expect(h.shell.readyState.settings.data.mortalIndependentReviewerEnabled).toBe(false);
    expect(h.counts().settingsPosts).toBe(1);
  });

  it('retains full reconciliation when the dispatched reviewer patch also contains other settings',async()=>{
    const h=createSettingsComponentHarness(),provider=h.provider();
    await flushPromises();provider.render();Object.assign(h.shell,provider.tree.props.value);
    const startupReads=h.counts().ordinaryReads,view=h.settings();
    const language=nodes(view.tree).find(node=>node.type==='select'&&node.props.value==='ru')!;
    expect(language).toBeDefined();
    language.props.onChange({target:{value:'en'}});
    nodes(view.tree).find(node=>node.props.id==='mortal-independent-reviewer')!.props.onChange({target:{checked:true}});
    await flushPromises();provider.render();Object.assign(h.shell,provider.tree.props.value);
    expect(h.settingsPatches().at(-1)).toEqual({language:'en',mortalIndependentReviewerEnabled:true});
    expect(h.counts().ordinaryReads).toBe(startupReads+1);
  });

  it('never displays a delayed old-generation confirmation as effective in the still-mounted settings of the new chapter',async()=>{
    const h=createSettingsComponentHarness(),provider=h.provider();
    await flushPromises();provider.render();Object.assign(h.shell,provider.tree.props.value);
    const view=h.settings(),find=()=>nodes(view.tree).find(node=>node.props.id==='mortal-independent-reviewer')!;
    const oldWrite=deferred<any>();h.holdNextSettingsWrite(oldWrite.promise);
    find().props.onChange({target:{checked:true}});
    await flushPromises();view.render();
    expect(find().props.checked).toBe(false);
    expect(find().props.disabled).toBe(true);
    h.shell.menu={...h.shell.menu,loadGeneration:'new-chapter'};
    await h.shell.loadBrowserState();provider.render();Object.assign(h.shell,provider.tree.props.value);
    view.render();view.render();
    expect(h.shell.readyState.menu.data.loadGeneration).toBe('new-chapter');
    const reads=h.counts().ordinaryReads;
    oldWrite.resolve(ok({...h.persistedSettings,mortalIndependentReviewerEnabled:true}));await flushPromises();
    provider.render();Object.assign(h.shell,provider.tree.props.value);view.render();view.render();
    expect(h.shell.readyState.settings.data.mortalIndependentReviewerEnabled).toBe(false);
    expect(find().props.checked).toBe(false);
    expect(find().props.disabled).toBe(false);
    expect(h.counts().ordinaryReads).toBe(reads);
  });

  it('uses one narrow settings observation when an older full refresh disagrees with a confirmed setting',async()=>{
    const h=createSettingsComponentHarness(),provider=h.provider();
    await flushPromises();provider.render();Object.assign(h.shell,provider.tree.props.value);
    const oldRead=deferred<any>();h.holdNextSettingsRead(oldRead.promise);
    const refresh=h.shell.loadBrowserState();await flushPromises();
    const menuReads=h.counts().ordinaryReads, settingsReads=h.counts().settingsReads;
    const view=h.settings(),find=()=>nodes(view.tree).find(node=>node.props.id==='mortal-independent-reviewer')!;
    find().props.onChange({target:{checked:true}});await flushPromises();
    provider.render();Object.assign(h.shell,provider.tree.props.value);view.render();view.render();
    expect(find().props.checked).toBe(true);
    // A later same-generation local console write may be the reason an
    // already-started full read returns false; do not permanently mask it.
    h.persistedSettings.mortalIndependentReviewerEnabled=false;
    oldRead.resolve(ok({...h.persistedSettings}));await refresh;await flushPromises();
    provider.render();Object.assign(h.shell,provider.tree.props.value);view.render();view.render();
    expect(find().props.checked).toBe(false);
    expect(h.counts().settingsReads).toBe(settingsReads+1);
    expect(h.counts().ordinaryReads).toBe(menuReads);
    expect(h.counts().settingsPosts).toBe(1);
  });

  it('retains the original blocked-settings display until full error reconciliation completes',async()=>{
    const h=createSettingsComponentHarness(),provider=h.provider();
    await flushPromises();provider.render();Object.assign(h.shell,provider.tree.props.value);
    const view=h.settings(),find=()=>nodes(view.tree).find(node=>node.props.id==='mortal-independent-reviewer');
    const reply=deferred<any>(), refresh=deferred<any>();
    h.holdNextSettingsWrite(reply.promise);h.holdNextSettingsRead(refresh.promise);
    find()!.props.onChange({target:{checked:true}});await flushPromises();view.render();
    expect(find()!.props.disabled).toBe(true);
    reply.resolve({ok:false,status:409,kind:'blocked-local-write',message:'blocked',playerMessage:'blocked',payload:{persistenceStatus:'blocked'}});
    await flushPromises();provider.render();Object.assign(h.shell,provider.tree.props.value);view.render();view.render();
    expect(find()).toBeUndefined();
    refresh.resolve(ok({...h.persistedSettings}));await flushPromises();
    provider.render();Object.assign(h.shell,provider.tree.props.value);view.render();view.render();
    expect(find()!.props.checked).toBe(false);
    expect(find()!.props.disabled).toBe(false);
  });
});
