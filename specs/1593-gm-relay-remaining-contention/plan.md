# #1593: Remaining GM relay contention

Base: reviewed #1592, 4c7d2d95874e717758676df4a37c5be7874b3b9a.
Keep each block independently recoverable and verified. No merge, CI, provider
changes, raw evidence publication, or implicit retries after an unknown effect.

1. Terminal repair: use the existing typed dispatch wait. A positively verified
   zero-write wait expiry can defer the unchanged request to the next daemon
   tick; unknown delivery, replacement and nonavailability refusals retain their
   existing handling. Reuse the existing owner-bound prompt operation and bytes.
2. PowerShell launcher: distinguish genuine sharing on status open from missing,
   malformed or unavailable authority. Wait before IPC without consuming its
   budget or implying stopped. Retain raw status validation and both shells.
3. Browser journal: defer exact prelock contention while preserving full fresh
   selection and original owner/phase/receipt validation. Keep documented strict
   refusals for missing or inconsistent evidence that is not an observed transition.
4. Initial bridge status: true lock contention must not make startup uncertain.
   Preserve the first-published readiness boundary and original start/stop
   ownership; no late publication from a retired owner.

The first block uses the existing per-owner frozen prompt operation; no new cache
or replay state. Extra hashes before each dispatch remain fresh authority checks.
Re-evaluate cost and locks for the next three blocks before changing them.
Historic idle FileNotFoundException is not assigned to any of these findings.

## A. Terminal-repair checkpoint

Reproduced one terminal-repair call ending in dispatch timeout,
and the next unchanged observation suppressing it. Uses the existing dispatch
budget now, unlike the previous immediate branch. If the budget ends with a
matching terminal zero-write response, only a confirmed top-level consumer close
may release the claim. Next tick reads the live source and reuses the original
operation; unknown delivery or unknown close stays claimed. Independent source
review accepted the close boundary. Direct fixture probes cover held/released
delivery, one deferral, no repaste after uncertain close/unknown result, and
ordinary immutable retry. The first official selected run passed 7/7; the
post-review extra close case also passed the actual-function fixture.
No generated lesson cache: no lesson re-run inside the bounded dispatch loop;
a later safe observation can refresh mutable sources if earlier work has ended.

## B. Launcher checkpoint

Baseline inspection returned absent and raw command failed while the exact status
file was held by a separate live process. Shared open helper waits only on exact
sharing for lookup/observation or explicitly identity-bound stop/cancel without
using the IPC budget. Unbound mutations refuse before IPC. Prompt dispatch
returns a frozen-id pre-IPC busy refusal; the daemon verifies current pending
source before reconsidering it. Unknown transport still only queries the same
original. Fixture verifies both waiting paths and the prompt no-write result on
Linux; native Windows is not yet run.


## C. Journal checkpoint

The pre-lock staged prefix refused after 52 ms while the original publisher was
still holding it (raw Linux sharing error); original publication succeeded on
release. Known contention now leaves the unchanged projection and performs
only an asynchronous leaf availability probe outside Main/physical admission.
When it can progress, rerun the complete original preflight before admission;
never approve a journal from the probe, reuse an old browser tuple, or relax the
held recovery checks. Idle observation may skip a busy not-yet-admitted probe.
The deterministic holder now survives both of the old probes; cancellation
keeps the original publisher intact. C# build/integration review pending.

C restriction: never await with an already retained same-root Main ancestor,
requested coordinator access, or active physical lease. Such an invocation gets
only a typed pre-effect refusal; idle observation can defer it. The live-holder
tests separately cover longer hold, cancellation and the retained-Main refusal.

## D. First status checkpoint

Previous native fixture confirmed that a held canonical lock through about ten
seconds failed first status and led to uncertainty. New first status attempts
try the physical open once and release the original operation before waiting;
ordinary status snapshots after startup retain existing backpressure behavior.
Cancellation/seal stops new attempts; previously begun writes are drained and
real faults stay failures. Native fixture holds the original lock for eleven
seconds, requires status still absent, then verifies first publication and
normal shutdown under the same owner. Separate seal fixture captures the exact
before image after its real in-flight writer latch, not an earlier startup
snapshot. Separate host cancellation case requires first status cancellation before
the lock holder releases, no publication, and durable same-owner stop afterward.
Root retirement before the first publication cannot report successful readiness.
Only a recognized pre-effect phase refusal can be retried during startup.
Fresh Linux tests and review pending.
