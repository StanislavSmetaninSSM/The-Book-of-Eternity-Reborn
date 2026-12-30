# Narrow console startup diagnostic — WIP, 30 December 2026

Related to #1516 / #1515 and the exact broader native production admission
failure at 5448bc9b (see guided-joint-checkpoint.md, 17:09 UTC). This is a
bounded performance investigation, not a new feature or a gameplay change.

The actual console child reached the three-member committed settings journal
at the existing eight-second test deadline. All three declared afterimages
were present and byte-identical; generation was unchanged. File timestamps
from input creation place the UI lock at +7.320s, committed journal at +8.004s,
and saved timeout log +0.164s later (metadata, not stopwatch attribution).
The child's measured elapsed was 8.117s. The failed root remains untouched.
Neither file contention, OOM nor a product regression is established.

Test-only WIP: extend the existing named timer control to require a dedicated
console-startup diagnostic nonce and a finite exact stage set. Invalid/absent
nonce, unknown or per-member timers must not emit. Existing joint diagnostics
remain separate. RED not yet executed. No production source change.

Planned diagnostic-only Debug implementation: observe existing call bounds for
initial recovery classification, bootstrap including separate lease/body,
bound generation confirmation and original owner completion, initial runtime
settings, health and refresh, and settings Open/TryAccept/Save/Prepare. Include
existing trusted publication commit/rebind and cleanup; no per-file output, no
source data, no gameplay/authority/retry behavior changes. Diagnostic stderr
is drained by the original fixture; keep its original deadline and FIFO owner.
No new cache: the currently measured startup phase is indeterminate and the
synchronized and unsynchronized settings paths cross distinct fresh admissions.
Existing synchronized-entry tests prove read-only adoption under pending/foreign
UI writer, exact config bytes, and stale/changed refusal; preserve these.

Use crash5-named-operation-timers for causal RED/GREEN (one additional test in
an existing category). Native console consumer probe must be bounded and not
repeat the full twelve-case production admission, use fresh root, existing
8s child deadline, original owners and cleanup. Tests and independent source
review remain pending; no merge or broader pass claim. Raw diagnostics local.

## Causal RED and diagnostic-only source WIP

Test-only commit 0501ed14e: fresh unit build 181.51s, 48 warnings/0 errors.
Official crash5-named-operation-timers completed all 7 cases, 6 PASS and the
new exact nonce test FAIL at line 132, valid console-stage scope is null.
52.203s runner, no skip/duplicate/timeout, complete owned cleanup, OOM1.
This is the intended diagnostic RED, not a failure of settings publication.

This source WIP adds a separate Debug-only console nonce and exact 15-name
allowlist. Existing named timers and synchronous stderr emitter are reused;
no external delivery, no raw content or per-file/member markers. Each new
scope wraps an existing await/body without altering the original sequence,
lease, callback, exception, retry or outcome. No data cache or new authority.
Fresh build, timer GREEN, source review and actual native probe UNRUN.

## Actual timer GREEN, narrow native probe selection pending

Exact fd449c94 client/bridge/support/unit builds all passed (371.57/24.84/
60.14/249.47s, zero errors), identical deployed client SHA256
ab10dd83c7d77bebc6f0809171af26a83c426911002b4edee909a25245dc6b57.
Official serial timer 7/7 and settings-session 35/35: 42/42 total, 70.661s,
no skips/duplicates/timeout and complete owned cleanup. OOM1 unchanged.
A command-line category array initially refused before any execution; rerun
with correct PowerShell array syntax is the above result.

`gm-main-console-startup-native-diagnostic` owns only the existing real
console/daemon consumer method, not a new test. All previous catalog entries
remain unchanged. This enables the narrow originally planned diagnostic
without rerunning the 12/13-case categories, retains existing 8s console child
bound and 50s daemon child bound, and does not alter the original fixture.
The separate native probe is UNRUN. Source review is still pending.

## Actual narrow native diagnostic, 30 Dec 19:20 UTC

Exact metadata checkpoint d2a90807, source fd449c94. One existing native
case selected/executed; original real FIFO run reached console process and
8.078257s of its unchanged 8s bound. Test FAIL (guardian emergencySignals3;
ECHILD=true, driver1, reaped4, failures0, deadline=false); runner 89.997s,
no skip, duplicate or runner timeout, complete runner-owned cleanup. OOM1
unchanged. Actual installed client SHA256 ab10dd83c7d77bebc6f0809171af26a83c426911002b4edee909a25245dc6b57.
All 39 local stderr diagnostic rows use exactly the fresh nonce and one PID.
Coarse named inclusive elapsed milliseconds:

- ClassifyRecovery 15.981, Bootstrap 1765.184 (body 780.765;
  generation confirmation 54.942; owner completion 37.064; the rest includes
  initial admission/clock/reporting overhead, not a proven extra wire pin).
- InitialRuntimeSettings 6.937, RefreshGameState 458.603.
- HealthSettings 2775.388: SettingsOpen 531.110, TryAccept 646.902
  (Prepare 300.176), Save 1578.666 (Prepare 165.584); three existing journal
  rebinds 0.275/0.186/2.407 and cleanups 17.495/25.350/12.216.
- Health began but did not end before kill; HealthSettings did end. Thus the
  sampled diagnostic completed settings, not the subsequent health sequence.
  Exact retained state has config/projection/mods all present, no active
  trusted-local journal, no UI lock, durable Main Uncertain. No daemon was
  run, no gameplay or Save/Load. Never replay or mutate this root.

Timings are inclusive, do not add nested stages or infer exact speedup against
prior separately sampled failure. Marker output is diagnostic overhead; it is
local and finite coarse sections, no per-file rows. The 8s fixture remains
unqualified: repeat confirms timeout, not sharing violation or OOM. Main
#1516 selected actual guided game remains separate. Next diagnostic should
separate only the unended health tail (notifications, return guard, guardian
request, QTE state, progression schedule and outer closure), or inspect a
measured hot pre-tail stage for safe fresh-DATA reuse. No blind widening of
budgets, no weakening fresh checks, no replay and no new gameplay changes.

## Tail-only diagnostic extension, WIP

The previous actual run is the causal evidence of the diagnostic gap:
HealthSettings ended with complete settings and Health remained open,
so the previously defined stage set cannot localize the later time. Add
only six passive scopes (HealthCore, notification, return guard, guardian
request, QTE health and progression schedule). Health minus HealthCore
includes original participating acquisition/finalization, not a claim
about number of owner wire pins. Keep the exact unchanged game sequence,
conditional scope, original timeout and nonce isolation. Extend the same
closed-name unit control. No production fix or cache is asserted here; no
new game mechanics or data-contract changes. Builds/controls/native UNRUN.
