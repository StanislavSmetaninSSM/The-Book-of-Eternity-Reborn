import { describe, expect, it } from 'vitest';
import { createSettingsComponentHarness, flushPromises, nodes } from './helpers/settingsComponentHarness';

describe('Mortal reviewer setting',()=>{
  it('shows default-off and persists both explicit toggles through the settings update',async()=>{
    const h=createSettingsComponentHarness();const view=h.settings();
    const find=()=>nodes(view.tree).find(node=>node.type==='input'&&node.props['aria-label']==='Независимый проверяющий ГМа')!;
    expect(find()).toBeDefined();
    expect(find().props.checked).toBe(false);
    for(const checked of [true,false]){
      find().props.onChange({target:{checked}});
      view.render();
      expect(find().props.checked).toBe(checked);
      const pending=[...h.timers.values()];h.timers.clear();pending.forEach(run=>run());
      await flushPromises();view.render();view.render();
      expect(h.settingsPatches().at(-1)).toEqual({mortalIndependentReviewerEnabled:checked});
      expect(find().props.checked).toBe(checked);
    }
    expect(h.counts().settingsPosts).toBe(2);
  });
});
