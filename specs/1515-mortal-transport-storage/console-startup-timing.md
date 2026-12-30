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
