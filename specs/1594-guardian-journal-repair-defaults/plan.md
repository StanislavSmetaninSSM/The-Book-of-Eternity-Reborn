# #1594 Guardian thought journal repair defaults

Base: 45856ef3c8e2c96102ffd564ae7f50714e48e5e9, stacked on #1593. Independent defect discovered in the real multi-turn qualification: an accepted minimal canonical repair survives save and ordinary restart, but the next turn produces `guardian_relevant_actor_missing_thought_journal_delta` despite a genuine new thought. The signed before-image lacks optional `eventType`, `consequence`, `attitude`, `intent`, `tags`; the normalizer adds their empty defaults. The validator compares whole canonical JSON objects as the old-entry signatures. A second actual legitimate repair appending another complete current thought receives the same refusal. This is not a proven contention defect.

## Bounded contract

- RED: authenticate the exact prior minimal entry, apply the actual actor-journal normalization plus genuine new first-person thought; assert successful Guardian memory audit. Separately reject missing new entry, old deletion, meaningful summary edit, nonempty optional edit and unknown-field edit.
- GREEN: use the same semantic signature for missing *optional empty defaults* and explicitly empty defaults, only for Guardian structured thought entries. Keep exact values/types of present fields, actor, identity, all meaningful and unknown fields. No authority/cache/validation bypass, no arbitrary history alteration. Never treat default initialization alone as new thought.
- Verification: official bounded category, review exact source/negative controls, actual two-turn relay and exact save/load under the resulting build. Keep raw diagnostics outside Git. Existing default selection is stacked and not automatically qualified; dedicated #1594 selection used locally.
- Performance: reuse already parsed JsonElement; no new cache or external reads. The common full canonical shape keeps its existing signature path; only entries missing optional defaults need the extra projection. Fresh snapshot and current state remain authoritative. No speedup claim.

Current state: RED fixture source prepared; unbuilt/unrun. Production unchanged. No main merge, issue closure or hosted CI.

RED confirmed 2026-12-24: fresh local build 168 warnings/0 errors. Official `guardian-journal-repair-defaults` six cases, 5 PASS (all controls), 1 expected FAIL (`defaults-only`, same `guardian_relevant_actor_missing_thought_journal_delta` as real turn). No skips/duplicates, owned cleanup complete. Automatic restore failed before test (0 cases); repeated with existing pinned assets/no-restore fresh build then official NoBuild. The source change now projects *only absent* five documented optional defaults into Guardian structured journal audit signature using exact canonical writer ordering, including preserves every present value and unknown field. No source state mutation, no new read/caching; fully canonical entries keep existing raw canonical signature. GREEN and subsequent live qualification remain UNRUN pending fresh build. This checkpoint does not close #1594 or #1593.

GREEN confirmed on production 5bdb3e2cc560598a0a9bdcbb520c9c2e819d0633: fresh integration build 11m46.42s, 168 preexisting warnings, zero errors; exact app/bridge/integration client SHA256 `4716886194595a700f957097ab20ef63073187ba6a20199ed4bd6e3e0f10bc0b`. Official focused runner 6/6 PASS, all six planned/executed; zero skipped/duplicate/timeouts, owned cleanup complete, wall 52.350s. RED remains separate (5/6). No changed game state data, no authority or caching relaxation.

Actual cold Load of saved turn1 after the original legitimate Guardian repair: copied exact archive SHA256 `815e734854fd99cc16b6c4cfd35c57e22d09a24c3c83b58e9b4d471e2237c4a2`; selected real menu row, exact story 996 bytes SHA256 `3a4eef5c67dccd7e9c1044b11d157b90de249550d6cc6b0e668269361eb14173`, exact journal SHA256 `47adeaa294b1707920e56b7c5c978449cd5871c41f18e3b951cb5ecd5221a610` (documented minimal repaired entry still lacks optional defaults), same soul/realm and player prompt, no next action or pending request; archive/story/journal unchanged after controlled isolated client stop, guardian ECHILD, no emergency/deadline. Cold menu-normal exit is not claimed. Prior disposable fixture menu/ANSI failures are not gameplay failures. Warm qualification from this accepted save is underway on the exact GREEN binary and existing native Linux relay, with original request correlation and no replay. No Windows/native browser qualification, no merge/issue closure/CI. Raw captures local.

## Real retained turn 2 accepted; separate multi-turn readiness failure (2026-12-24)

Using the exact GREEN binary above, the ordinary cold Load of the original
turn-1 archive was continued in the same world through the real Linux FIFO GM
relay. The new response included a genuine first-person Guardian thought.
The only initial repair issue was a GM-authored strategy formatting error
(`actor_brain_missing_strategy_tradeoffs`); **no Guardian journal delta refusal**.
The repair changed only the two strategy lines in debug DATA; no journal, story,
progression or other state mutation. Each original turn/repair relay request
executed once, child exit 0 and IO drained. Client accepted turn 2 and returned
player control; the real autosave was created. Original turn-1 archive unchanged.
The story retained exactly its original 996-byte prefix plus one new row
(2,011 bytes, turns [1,2], SHA256
`906491ed11908cdba980b48a48f9cfe3c613f80c0b760a09335cf70534bbadf6`).
Both prior canonical journal entries survived modulo the five documented empty
defaults, with exactly one new turn-2 entry and no new turn-2 repair entry.
Archive SHA256 `bb0398fd012d83520f57774a6a9447b0818253589a3373cab03e34909c57f5fe`;
journal SHA256 `f9f97e65c0e539fad92b9de323dd9e6ecf9779ba99119691ab1c0e63289767cc`.
The original turn2 request completed in 382.3 s including relay delivery and
response execution; accepted elapsed 824.946 s from fixture startup.
The duration is not a speedup or a clean throughput qualification.

The succeeding actual turn-3 player action (same original owner, exact Main
file held for 9.002 s) produced an actual request but no new GM relay delivery.
An existing current-generation-wait sequence stopped emitting progress;
PowerShell's independent 10 s Ready bound was reached, original cancellation
was attempted once and its separate 10 s cleanup bound expired. The helper
was explicitly killed (137); the original bridge connection then failed at
close-read and further admission refused. The client reported cancellation;
the accepted story and journal remain byte-for-byte identical to turn-2
autosave. Full rollback and normal shutdown are NOT established. Guardian
reaped original children, no emergency/deadline. See #1595 follow-up
diagnosis. No claimed exact trigger for the missing progress yet, no replay,
no blanket timeout change. This gives real #1594 journal correction evidence
but does not complete the requested continuous multi-turn run or qualify all
contention routes. No hosted CI, raw logs, merge or issue closure.
