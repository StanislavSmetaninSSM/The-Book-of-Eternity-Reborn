# #1594 Guardian thought journal repair defaults

Base: 45856ef3c8e2c96102ffd564ae7f50714e48e5e9, stacked on #1593. Independent defect discovered in the real multi-turn qualification: an accepted minimal canonical repair survives save and ordinary restart, but the next turn produces `guardian_relevant_actor_missing_thought_journal_delta` despite a genuine new thought. The signed before-image lacks optional `eventType`, `consequence`, `attitude`, `intent`, `tags`; the normalizer adds their empty defaults. The validator compares whole canonical JSON objects as the old-entry signatures. A second actual legitimate repair appending another complete current thought receives the same refusal. This is not a proven contention defect.

## Bounded contract

- RED: authenticate the exact prior minimal entry, apply the actual actor-journal normalization plus genuine new first-person thought; assert successful Guardian memory audit. Separately reject missing new entry, old deletion, meaningful summary edit, nonempty optional edit and unknown-field edit.
- GREEN: use the same semantic signature for missing *optional empty defaults* and explicitly empty defaults, only for Guardian structured thought entries. Keep exact values/types of present fields, actor, identity, all meaningful and unknown fields. No authority/cache/validation bypass, no arbitrary history alteration. Never treat default initialization alone as new thought.
- Verification: official bounded category, review exact source/negative controls, actual two-turn relay and exact save/load under the resulting build. Keep raw diagnostics outside Git. Existing default selection is stacked and not automatically qualified; dedicated #1594 selection used locally.
- Performance: reuse already parsed JsonElement; no new cache or external reads. The common full canonical shape keeps its existing signature path; only entries missing optional defaults need the extra projection. Fresh snapshot and current state remain authoritative. No speedup claim.

Current state: RED fixture source prepared; unbuilt/unrun. Production unchanged. No main merge, issue closure or hosted CI.
