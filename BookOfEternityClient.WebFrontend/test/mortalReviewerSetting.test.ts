import { describe, expect, it } from 'vitest';
import { createSettingsComponentHarness, flushPromises, nodes } from './helpers/settingsComponentHarness';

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
});
