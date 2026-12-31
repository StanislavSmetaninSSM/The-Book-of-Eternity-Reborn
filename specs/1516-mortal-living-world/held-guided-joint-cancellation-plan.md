# #1516 held guided joint cancellation — bounded implementation plan (WIP)

Parent checkpoint: `06c82a5b67fdefe51fba05880766b13573c29f4f`.

**Goal:** A player whose selected independent reviewer has left an otherwise
valid guided joint in Published interface state before common publication can
explicitly abandon the unaccepted turn and continue playing from the prior
accepted turn. Continue must still attempt a fresh independent review, not
turn cancellation into default behavior.

**Evidence:** The actual native p01/p02 pair qualified refusal and cold re-review
of one identical held original (new owner, no new GM/player action, no accepted
turn). It did not qualify cancellation or a gameplay continuation following it.

## Boundaries and implementation sequence

- [ ] RED: actual guided first legal joint, real selected review UNCERTAIN,
  ordinary fresh console main-menu action. Test the conditional
  `cancel_held_mortal_turn` action, then the real menu dispatch (no test-only
  cancellation path). Compare each signed rollback backup to the restored
  canonical original, complete rollback inventory, previous story bytes,
  original request/authority/ready/backup retirement and no new review or
  settlement. A second menu must not expose cancellation. Existing Continue
  regression remains unchanged. Add a dedicated category; actual full
  build + official runner before production edits.
- [ ] Admission: read-only menu hint from current retained guided v3/v2
  Published record, reviewRequired=true, no errors. Menu display is not
  authority, and no expensive common-plan proof/preview is run just to list it.
  On explicit selection use the ordinary participating current generation;
  authenticate current snapshot/manifest/request and exact ready signal,
  compare current published interface/legacy graph, reconstruct actual
  rejected capture, revalidate correction and current held agreement;
  inspect durable common publication partition as NotCommitted. Refuse
  foreign owners, mixed or uncertain publication, active audit/take, wrong
  generation, unknown terminal evidence, and old/unsupported graph versions.
  No guessed verdict or reenactment of GM/player action.
- [ ] Settle through the existing joint pre-plan release owner, not generic
  rollback, acceptance cleanup or re-review. Investigate extending the
  exact token-bound rollback decision with a strictly owner-admitted original
  retirement cohort: same atomic trusted-local decision for complete signed
  baseline restoration, removal of the exact wave/command/draft and the
  original manifest/authority/request/terminal/declared snapshot members.
  Existing release guards and inventory/readback must remain strict:
  differentiate authenticated retired control members from rollback-tracked
  members, compare original before-images before commit and exact after-images
  after, preserve generation and previously accepted story. Only retire
  declared signed artifacts; no wildcard or path-prefix deletion. Refuse
  unsupported/foreign control files and unknown snapshot structure. The
  existing ordinary terminal-release behavior must remain unchanged. An
  optional separate retirement receipt is permissible only if provably
  necessary; no second unguarded destructive operation.
- [ ] Failure semantics: use exact trusted local publication recovery. If
  no decision committed, retain coherent original and confirmed claim (or
  report uncertain). If rollback+retirement committed, do not repeat it.
  The original in-memory token must release its exact prepared claim once;
  a cold process must observe the settled physical before-turn world, with
  no replay or new hold from deleted original. Prove interruption behavior
  including failure around physical commit, readback and claim release.
  Empty snapshot-directory cleanup may only prune known empty structure
  following verified settlement; it must not delete undeclared files.
  A failed refresh cannot authorize a second rollback. Rebind ordinary runtime
  and verify playable next turn and preserved previous QTE.
- [ ] Exercise negative controls: absent/foreign/changed source, changed
  generation, already applied/unknown common partition, wrong ready/original
  and active owner. Verify no destructive writes on refusals and no double
  release; preserve current repair, first-guided and cold Continue controls.
- [ ] Add browser choice through the same participating engine owner, not
  generic web mutation or Load. Independently qualify console and browser
  actual player choice with fresh native owners, no API, both clean exits,
  then a legitimate next action and ordinary Load. Console test alone is not
  browser or native acceptance.

## Performance/authority

Reuse the exact current capture, authenticated original DATA, rollback images
and closed registry invalidation path within their existing owning lease;
do not create another cache or store mutable owner results across calls.
Fresh before/after physical reads and exact publication fences are essential.
Menu display does not reconstruct common plan, consume a take, or re-review.
Keep tests single-root per case, serial, without expanding timeout budgets.
No new gameplay rules, save size limits, external provider, main merge,
issue closure, or raw diagnostic upload.
