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

## Final Linux verification, 2026-12-16

Production/test source checkpoint `3f511ed9b7254fc361f27e9a2d3fd267d7050593`
was restored into a clean checkout from GitHub. Fresh unit and integration builds
both completed with zero errors. Official `tests/selections/1593-relay-contention.json`:
45/45 passed in six descriptors; no skips, duplicate tests or owned cleanup debt.
Independent review covered each block; the startup holder checked both ownership
and native terminal cleanup, not just completion of the writer task.

- A: bounded busy retry and next-tick deferral used exactly one frozen operation.
  Explicitly uncertain consumer close and uncertain delivery did not repaste.
- B: five launcher sharing probes passed with a separate real file holder.
  Reads waited, original prompt reported zero writes before IPC, no unbound
  mutation was sent, and legacy shutdown did not invoke PID fallback.
- C: the actual writer remained active across the old two-probe window.
  Original preflight succeeded after release; separately, cancellation returned
  without touching the holder and nested current Main returned a typed refusal
  without holding its parent waiting. A direct 300 ms lock/release confirmed
  the same property. Known strict journal refusals and existing idle phase
  tests passed; no full native qualification of all idle-heartbeat call paths.
- D: actual FIFO host waited eleven seconds without publishing early, then
  published and stopped the exact same original owner. Cancellation while
  held produced no first status and authentic same-owner stop after release.
  Later sealing kept the correct pre-seal snapshot and retired the original
  native scope. Reattempts always run fresh original admission; no cached
  authorization or hard-coded success for a previously checked owner.

Native Windows, full new gameplay, and root-cause attribution for the historical
idle FileNotFoundException were not established here. The separate C# status
pre-connect budgets from #1592 (3s participating / 15s Load) are unchanged, as
are post-send IPC deadlines and the existing serialized IPC restart lifecycle.
No merge, issue closure, or hosted build was performed. Raw diagnostics remain
local.

## Follow-up: three pre-send contention reproductions (WIP, 2026-12-16)

Continue #1593 atop verified 748f3cb0. Sequence:
1. Original Main stage: the actual publisher paused at Staged; the participating
   client refused immediately and Load poisoned its live reservation before
   reading the endpoint. Recognize only an exclusively held exact metadata
   staging leaf, outside retained Main or physical access; wait on that leaf
   then repeat strict original admission. Unowned/invalid/orphaned evidence is
   not a success. Any Load failure before frame attempt stays Refused, never
   claiming a successful stop or bypassing immutable identity validation.
2. Status: the native constructor wait was cut off at 3 s in Main and 15 s in
   Load with the publisher still alive. Use cancellable pre-send waiting with
   separate unchanged IPC budgets and fresh original owner checks after the
   wait. Bound only original handshake/close, not harmless sharing.
3. Ordinary dispatch: confirmed zero-write busy budget currently produces a
   correlated terminal error. Defer that exact case with the existing frozen
   prompt operation and fresh pending source; never repeat after uncertainty
   or unconfirmed close. Retain true post-send terminal expiry.

Checks use deterministic existing holder/frozen-delivery fixtures, then select
affected Linux categories. Do not cache owner, generation or authorization:
fresh checks after every actual wait and immediately before IPC. Probe the
exact leaf only whilst busy, avoiding repeated whole namespace traversal.
No hosted CI, merge, raw publication or Windows qualification.

### Follow-up verification, 2026-12-16

Implementation tree: `e5280e0fe6ca3fd291e35d56cd6276969f0e9bb8` /
`a3fd7f36b2f736cd33e98d152cccdf9809dd3393`, verified from a clean GitHub
checkout. Source review accepted the final no-frame boundaries and route guard.
No raw test logs or temporary peers are committed.

- Metadata and Load. The three new Load regression cases originally failed;
  live stage wait/release, cancellation and strict orphan refusal now keep a
  new original reservation available. A missing namespace after a witnessed
  stage refuses rather than becoming NoActiveSession. Known pre-frame
  refusal does not retain a browser/console continuation block or imply the
  bridge stopped. After first frame, original decisions and close rules hold.
- Status and helper admission. Actual held status on Linux survived the old
  3/15-second application pre-connect budgets. The default and dedicated
  PowerShell entry points each stayed pending 11.6 s with no connection on
  the actual Linux FIFO, then one begin/activate/close passed against a
  controlled peer using the exact original owner and close identity. Separate
  Linux SIGINT fixture cancelled pre-frame, while the original writer still
  held status. The peer tests do not qualify a newly accepted game turn.
  Progress frames are informational, emitted at most once per second, and
  neither grant a lease nor extend admitted command/reply deadlines.
- Ordinary dispatch. Exact terminal not-written busy no longer publishes
  false terminal/error evidence. A confirmed top-level close permits the
  unchanged source to retry the identical frozen operation; an unconfirmed
  close quarantines only that exact source. Its independent successor runs;
  the old request is still not replayed. Proven zero-write retry performs
  lesson preparation once, with fresh input/owner checks. Route changes
  cannot cross to clipboard or discard known delivery, and genuine
  post-submission timeouts still apply.

Official Linux verification: fresh Unit and Integration builds both had zero
errors. Between the build's source checkpoint and the verified tree, the only
changed file was the PowerShell daemon script loaded at test runtime. The
bounded selection `tests/selections/1593-pre-send-followup.json` passed
106/106 across eight descriptors (3m 12.829s, no skips, duplicate test IDs,
timeouts, or outstanding owned cleanup). Windows native execution, a new
end-to-end player turn, and attribution of the earlier browser FileNotFound
are not claimed. No merge, issue closure, or hosted CI dispatch.

## Fourth contention audit and repair loop (WIP, 2026-12-16)

Continue from bda019a3. Repeat the owner's explicit audit after each integrated
fix, using real blocked I/O plus proven owner/receipt checks. Do not certify
global absence of races from a source search, a fake reply, or a green suite.

- Scoped shutdown: same-host restart keeps the shell lifecycle gate while the
  new first status waits; original public caller timed out then stopped late
  (native FIFO). Keep one exact request/peer and send bounded progress only
  during known waits. A peer lost before stop admission must not stop later.
- Stable shutdown: confirmed native terminal retirement while durable Main
  still Running after contention. Wait on exact metadata and lifecycle lock
  constructor sharing; don't proceed to native stop without original durable
  stop admission and required drain. Release failed short acquisitions before
  waiting. Preserve genuine uncertainty after an attempted effect and bounded
  native/managed termination gates. No PID fallback, replay, or new authority.
- Load: separately exercise the retained finish/restart reply under delayed
  first status; do not reuse a timed-out command or block recent saves because
  a known current publisher is still progressing. An already submitted command
  never becomes a new attempt on missing response.
- Validation repair and deferred QTE: proven zero-write overlap must not
  fabricate a terminal repair stall, increment a false error, or strand the
  busy claim. Retain the exact frozen operation/state and confirm the original
  close before retry; distinct source can progress. QTE must always clear
  processing in finally, without disguising a genuine status failure.

No source-data/authority cache. Reuse frozen operation bytes and original
guarded decision, not mutable generation/status. Bound periodic probes to the
contended leaf/phase; do not rebuild prompts or rescan whole state inside
waiters. Raw fixtures stay local, no hosted CI or merge. The broad repair
control had 23 failures of 88 exercised, cause/regression not established;
the two existing terminal-stall promotion controls passed.

### Repeat audit: daemon status and replacement admission

- Real daemon helper RED: after strict bootstrap, another process holds the
  exact existing active daemon status file. Running/processing observations
  must not terminate otherwise valid work. A named optional observation may
  defer only before any write, with exact ownership and closing receipt;
  bootstrap, stopped, failure and effect/terminal receipts remain strict.
- Separate Load replacement checkpoints: before Prepared, hold the documented
  lifecycle lock; after the original worker is durably Prepared, hold the
  canonical lock before Running. In each case the exact original finish peer
  must stay pending past 15 s, no second native launch may occur, and release
  must allow one fresh Running owner in the committed generation. If blocked
  before Prepared, still no fresh native process; if blocked at Prepared,
  still no terminal release or Running until the lock actually becomes free.
- Wait only on positively classified constructor sharing of the original lock.
  No reset of native lifecycle deadlines, reissue of the submitted finish,
  broad IOException suppression, or admission of another original.

The exact pre-fix Linux replacement fixture was exercised against 6875ee74:
a held lifecycle lock, a held canonical lock after native preparation, a held
`main.json` at verification of the fresh Running receipt, and a held stopped
predecessor record all failed while the hold was still active. The Running
readback case also interrupted an established status update before recovery;
the observer must defer that exact constructor conflict and actually publish
again with the same owner after release. Raw failures and traces remain local.
No retry of launch or release; a held process that exits no longer emits
progress. A different same-generation stopped predecessor is not adopted.
Participating admission likewise waits only before an original pin or frame;
idle observation may defer instead of blocking authoritative work.

The first integrated native check exposed a second independent watchdog: after
five seconds the Linux supervisor closed the already Prepared child even
though the retained managed Load command was still waiting on the exact lock.
Keep the native watchdog and one-use release. Only actual bound pre-Running
constructor contention can refresh the already held original PID through its
authenticated control channel, with an acknowledgement before extending the
managed deadline. No held child is released by the renewal, no pulse can revive
an expired or exited owner, an old helper keeps its existing deadline, and
other bootstrap/stop deadlines do not change.

Independent half-open checks added: a real staged browser turn still used an
untagged read before admission (one causal failure, five unchanged neighbors
passed on Linux), and a provisional quiescent Main guard reread the record
while newly held (direct actual read errno 11, no IPC or wait). Only a
top-level pre-effect attempt may defer, and the provisional guard is released
before waiting. The next attempt sees the full strict signed preflight again
or refuses any changed exact predecessor. A separate cold Prepared process
fixture checks the five-second native hold independently of retained Load.

The separate real default-cold cut also reproduced the original child gone
after a seven-second hold, with no first status. A cold launch now uses the
same validated local wait and original supervisor renewal, without inventing
an IPC responder when no caller exists. Its native regression stays in the
existing held-ready category so the restart matrix retains its budget.

### 2026-12-23 recovery and cold generation read (WIP)

Recovered the exact remote c4000b5a tree into a new Linux checkout after the
previous environment was reset. Verified the supplied archive checksums;
.NET SDK 10.0.404/8.0.428, runtime 8.0.34 and PowerShell 7.7.0.
Seven independent relay reusable-contract diagnostics passed on that exact
source (close-gate-waits, close-gate-cancel, close-unconfirmed, duplicate,
changed-authority, changed-request, partial-publication); no live model or
gameplay claim. The other exact-tip targeted build/run is separate.

A new isolated friend-assembly probe on c4000b5a observed actual errno 11
from a physically held session-generation/current.json: cold Load with a
null expectation returned Refused before any stop; it did not wait. A later
new reservation was available and original bytes unchanged. This does not
attribute any historic browser FileNotFoundException or prove a normal
atomic writer holds this file.

Change: cold Load only retries exact constructor sharing on the existing
generation reader, outside any original IPC or canonical scope. It keeps
fresh observation, refuses disappearance after a witnessed hold, rechecks
the original Main metadata after waiting, and preserves later in-lease
generation verification. No cache (small changing authority); no new
authority, post-send retry, or broadened exception handling. New protocol
tests cover release, cancellation, and initially missing generation.
Formal regression tests, changed-source build, independent review, and
live long-history verification are pending, not accepted. No CI or merge.


## Cold initial Main admission, 23 December (WIP)

The baseline c4000b5a friend-assembly probe now independently reproduced
a second pre-Prepared refusal: a valid Stopped main.json was exclusively held,
the exact read constructor returned Linux errno 11, and a cold coordinator
with the real local sharing callback but no explicit predecessor completed
with IOException before the file was released (zero wait callbacks).
The Stopped bytes and later guard availability were unchanged.

Cold original launch now takes the same tagged, cancellation-aware final-record
wait as bound restart while holding only its original physical Main guard.
No in-process monitor or canonical lease is retained across that wait. A
witnessed record disappearing is not treated as initial absence; any explicit
stopped predecessor still must match. A launch without the opt-in callback
keeps strict admission. No stage/parse failure or write retry is added.
Release, cancellation and complete namespace disappearance controls are added
to the existing Main fence category. Compilation and runtime verification of
this source change are pending. No native cold child, live turn or Windows
qualification is claimed.

Recovery verification on exact remote 2261a68f: Unit build 0 errors,
87 warnings; the bounded official gm-load-protocol category passed 8/8
with complete owned cleanup. Independent direct probes against the freshly
compiled exact production DLL passed release (pending while held, same
generation, unchanged bytes), Main replacement and held-source disappearance
(refusal before send, no resurrected bytes, fresh reservation succeeds).
The additional Linux identity regressions are now added to the official
category. A separate c400 baseline integration build completed, but combined
six-category execution yielded zero completed cases, exit 124/first child
137, cleanup complete. It is incomplete evidence, not a product PASS or a
reproduced behavioral failure; isolate the category after CPU contention.

Independent source review accepted the cold initial Main change and its
test design; the altered source and added tests are WIP until compiled and
run. Selection tests/selections/1593-cold-initial-admission.json covers the
exact cold metadata and Load neighbors; no broad suite, hosted CI, live
qualification, Windows qualification or merge. No cache is useful here:
each small authority record must be checked fresh after contention.

A distinct baseline probe established another RED after successful original
coordinator admission and before the first Prepared publication. A physical
hold of main.json caused errno 11 in Publish's initial strict CAS read
before _pending was created, with _planned already assigned. No publication
or child occurred; original Stopped bytes remained, but the live owner
incorrectly became uncertain and retained authority. Do not conflate this
with cold initial read. Next bounded repair must distinguish the initial
zero-effect read, unwind physical scopes before waiting and preserve the
exact original before-image/generation/owner. Frozen publication debt,
second Read in Execute, rename/readback, native held Running transition and
stop/settled publication remain separate causal cuts; no blind replay.


### Initial Prepared CAS contention (23 December, WIP)

The reproduced pre-Prepared CAS failure above is now addressed separately.
Initial tagged final-record constructor contention returns a zero-effect
deferral before setting the pending persistence plan or coordinator planned
record. This is opt-in only for a known original Stopped before-image; an
unexpected record after original absence remains strict. The ordinary strict API
continues to reject invalid preimages; all post-plan Execute/Retry and later
transition failures retain their existing semantics.

A first attempt completes the normal lifecycle/canonical recovery and config
admission exactly once. It freezes the original Prepared identity. If the initial
CAS is busy both physical scopes release successfully before any wait callback.
After each wait, reacquire the original lifecycle and metadata-only canonical
scope; never rerun recovery, config preparation or generation creation.
Require fresh exact generation, original Main CAS preimage and worker conjunction,
including generation and worker checks after any awaited configuration check.
For production, Linux and Windows host callbacks retain the actual config text
(or absence) from original admission, compare fresh under the metadata lease
only after a deferral, and refuse any changed source without preparing a child.
No added normal-path config read. The successful lifecycle scope remains held
through native Prepared/Running/release as in the original launch; cancellation,
invalid generation/config, and physical scope disposal failures do not advance
the original plan. No cache beyond frozen per-start input; metadata and generation
reads are small and authority-sensitive, not reusable. A later second CAS read,
pending stage/rename/readback, and Running/Stopping/Stopped are explicitly not
addressed by this deferral.

New typed Linux cancellation/generation/config cases witness exact constructor
sharing, original Stopped bytes/no stage/no uncertainty, and independently open
both physical lock handles before releasing the holder; real Linux guardian
mode also checks a single actual next native owner/epoch/generation/status and
normal original shutdown after release. New selection 1593-prepared-cas-contention
includes its narrowly scoped category, original held Ready/native-release and
main-run-fence neighbors. Compilation, fresh native execution, independent
review and live long-history run are pending. Windows code is covered by
source design only until real Windows execution, not claimed accepted.

Exact predecessor ff4266b3 verification: 0 compiler errors, 87 warnings;
official two-category selection 27/27 passed, both descriptors complete,
no duplicate test IDs, owned cleanup complete. Three additional direct
cold-open probes (release, cancellation, complete namespace disappearance)
passed against exact ff4266 binary. These results qualify that earlier
bounded cold-initial/Load block, not this newly edited Prepared CAS block.
The existing cold-start fixture at the native Prepared→Running cut also
revealed a separate held-record symptom: exact errno 11 with one live
prepared PID, first-status task completed without publishing, after holder
release the persisted identity remained Prepared and logical cleanup refused.
The guardian reaped the isolated tree without emergency or deadline. Exact
initial fault capture is a separate follow-up; no fix or successful logical
stop is claimed for that native cut here.


Exact 25896fe5 changed-source Unit build: 0 errors, 87 warnings. Separate
actual native initial CAS probe passed both-scope release, prior Stopped
retained, exact next native Running/status and normal original shutdown;
guardian ECHILD/no emergency/failure/deadline. Direct cancellation probe
also passed (waited, no uncertainty, unchanged origin and retired guard).
Official selection: prior held-ready native category 2/2 PASS; new category
3/5, two generation replacement *fixture* failures before the intended
semantic check. The generation authority is serialized PascalCase
GenerationId; the test added a second lower-case generationId property,
making malformed duplicate-key input rather than a valid replacement.
The fixture now preserves the actual original property spelling while
replacing its valid GUID; expected original-generation mismatch remains
strict and all cleanup assertions remain. No production change in this
follow-up. Rebuild/re-execution and 60-case remaining fence category pending.
Fourth real native RED now captured the exact original stack at MarkRunning
initial Publish CAS with held main.json (not the already-completed first
status placeholder). Fifth real original shutdown accepted the exact frame
but replied failure while held, nonce-bound first begin_stop_metadata stack
at initial CAS read, no prior write and unchanged Running. Subsequent
logical disposal failed and guardian needed one emergency signal. Separate
repairs still required; no game, Windows or all-race acceptance.

### Initial Prepared → Running CAS contention (23 December, WIP)

A repeat exact ff4266 native probe with the existing startup diagnostic
captured the real initial CAS constructor error at the MarkRunning
publication (ReadBounded → Publish → LaunchAsync). One native held root
existed, no successful Running/status publication occurred, and subsequent
logical stop refused. The old FirstStatusPublication task was only its
initial already-settled placeholder, not proof of actual status. Independent
guardian physically reaped all children with no emergencies/failures/deadline;
that is not successful logical settlement.

This repair extends only the existing zero-effect initial-CAS deferral from
original known Stopped→Prepared to original Prepared→Running, preserving
the immutable exact Prepared before-image and frozen Running transition.
Both physical scopes release before the initial record wait callback; retain
the same original Main guard and exact native held adapter/PID/run/backend.
Renew the original native held gate only during verified sharing, check
same live native, exact prepared record/acknowledgement and no debt,
invalidation or previously released state before retrying; reacquire lifecycle
and canonical in metadata-only mode. Fresh generation and worker conjunction
remain mandatory; no native re-Prepare, config reread/replay, duplicate release
or adoption. The successful lifecycle lease remains through the one original
release. No cache: immutable per-launch desired transition is not a retained
authority cache. Late Execute reads, stage/rename/readback and stop/settled
metadata publication remain strict, separately investigated.

A new native guardian fixture holds main.json exactly at original held-root
callback, verifies constructor contention and both released physical scopes,
same exact Prepared bytes/no stage, original PID still alive beyond the old
five-second gate, then one Running/status with matching PID and normal
original shutdown. Dedicated selection includes common initial Prepared CAS
and prior unrelated-lock native renewal. Source, runtime and Windows evidence
pending; no full suite, hosted CI or game/long-history qualification.

Exact e6cea388 corrected test-only predecessor: fresh Unit build 0 errors
(43 warnings, unchanged production dependencies pinned). The third
Prepared CAS category now passed 5/5 including both valid generation
replacement cases and the genuine native startup. Direct corrected
generation negative probes also refused the intended valid changed
generation with admission IOException, exact Stopped retained and original
owner retired; prior independent direct native third run remains PASS.

The separate related main-run-fence category was 59/60. Its
StoppedTombstone_ClearRetainsEpochOutsideReplacement test fails while
ClearGameStateAsync holds its own session lifecycle scope: the nested
replacement canonical acquisition tries a second physical Main owner guard
(gm-main-owner.lock), times out with constructor sharing IOException. No
external holder was arranged. Diagnose this distinct self-contention
before claiming any overall acceptance. A fresh standalone comparison of
the prior c400 and e6cea binaries is in progress to verify attribution.
No rerun or pass is claimed for the failing neighbor. The targeted third
block is verified; this fourth Prepared→Running source remains WIP.


### Original lifecycle admission self-contention (23 December, WIP)

The earlier main-run-fence neighbor StoppedTombstone_ClearRetainsEpochOutsideReplacement
failed at nested ClearGameStateAsync → replacement canonical lease →
GmMainOwnerGuard.AcquireAsync with a real constructor sharing error. The
independent friend-assembly probe reproduced both an absent and a valid
Stopped Main namespace with no externally held lock on the exact c400
baseline and e6cea production binaries: four failures errno 11 at about
10.4–10.7 s, original record unchanged and guard subsequently available.
This is not a race with another process: the async entry installed the
lifecycle MainAdmission inside its own async context, so the caller retained
the physical guard but lost the ambient frame required by the nested
canonical acquisition.

The lifecycle and Try lifecycle entrypoints now install their original
MainAdmission synchronously in the actual calling flow. Private async
completion helpers retain the exact existing physical FileStream, owner,
strict admission and original disposal/refusal semantics; no second guard
or retry budget adjustment is introduced. Existing closed-frame pruning
and same-requested-access borrow rules remain: original ordinary access
and metadata-only access do not become interchangeable. Source review
specifically considered initial launch, Prepared→Running metadata-mode
reacquisition and later stop/settlement lifetime. No cache: reused object
is the live original admission, refcounted and freshly validated, not
reused file contents or permission from a prior operation.

New rows of the existing Main fence theory cover absent/Stopped nested
canonical writes, current Try lease, stale Try refusal and entry cancel.
They require physical independent owner open to refuse while original
scope is retained, child canonical MainAdmission shares that exact access,
current generation and prior Main bytes preserved, and a new guard can
acquire after closure. The entry cancel row does not qualify a mid-wait
cancel. Dedicated Unit selection covers the Main fence and native
Prepared/Running/held Ready neighbors; the consumer selection covers
actual public Clear/Load and existing distinct-holder ordering/generation
checks, not a full suite. Source and runtime qualification pending; no
Windows or live game/Save/Load acceptance claim.

### Adjacent contention checkpoints (2026-12-23)

The exact fourth candidate a3077b67 passed its direct actual neutral
native original Running-CAS trace: the same Prepared identity and native
PID survived the original deadline, both physical scopes were available
during the wait, publication occurred only after release, and the original
shutdown completed with host exit 0 and guardian ECHILD/no emergency/no
deadline. Formal runner evidence is separate.

Two distinct old native stop failures are reproducible on ff4266b3:
initial Running-to-Stopping record compare under the expected-owner
shutdown request before the holder releases; and the Stopping-to-Stopped
record compare after the original native exit, before logical settlement.
These are not qualified by the launch correction or the lifecycle
self-guard correction. They require separate targeted fixes, exact owner
continuity, one native effect, and committed-stop completion even if the
requesting peer abandons its connection. No implicit command replay.

The aggregate fourth-block formal runner exposed an independent active
helper Ready failure: an original Active grant waiting at canonical
lock construction expired while the actual exclusive holder remained.
The prior cancelled-readiness scenario must not be counted as passed;
its explicit cancellation proof and ordinary long-wait success need
separate treatment. This is outside the synchronous scope propagation
patch. Run gm-main-run-fence alone first so the known earlier Ready
category does not prevent execution of the new scope regressions;
retain all failure evidence and rerun the broader selection after
the independent wait fix. Two additional storage primitive probes
of the original planned second read and post-rename readback both
recorded actual constructor sharing failures and frozen metadata debt.
They are not initial CAS retries; neither command nor native effect
may be replayed. Further targeted debt qualification remains needed.
The isolated official third/fourth selection completed 6/6 with no
skip, duplicate, timeout or cleanup failure (runner 76.232 seconds).
This qualifies those two categories, not the independent failed Ready row.

## Fifth target: exact first stop CAS under an ordinary held Main record

A genuine neutral native expected-owner shutdown on ff4266b3 encountered
a real exclusive main.json holder at the first Running-to-Stopping CAS.
The original request returned false before release; user-visible shutdown
could not be confirmed even though eventual physical guardian cleanup
occurred. The original record remained Running. The capture explicitly
separated a constructor errno11 at the initial comparison (no pending
durability debt) from native stop or later metadata debt.

The source change retains the exact original Main owner, transition gate,
shell serialization, original record and acknowledged byte image. Only a
tagged initial record open can release the canonical scope and await the
same original record before closing admission, consuming peer cancellation
or planning durable Stopping/Uncertain. Revalidate exact guard, original
bytes and owner state; no stage or pending plan on this path. Once first
metadata begins, preserve the existing postcommit semantics. Legacy
non-progress peer gets a single original reply; progress-aware peer is
not relabelled as a new shutdown. Existing debt recovery and already
begun state remain strict. No new cache or authority reuse; each comparison
remains fresh, only immutable original before image retained.

Native targeted modes: real holder released while the progress-aware
peer waits, legacy peer same wait with no interim frames, and peer
cancellation before first metadata followed by the independent still
valid original pin and a fresh explicitly requested original shutdown.
All require exact Main owner and original terminal, complete clean
guardian, no duplicate stop/restart, and unchanged Running bytes while
held. Runtime and native Windows qualification pending; the separate
late Stopping-to-Stopped failure and planned second-read/readback debt
remain open. No broad suite, raw log publication, hosted CI or merge.

The sixth original Main lifecycle scope correction was checkpointed at
6781e58b9399c53ce398825164607b4bfcfe6b67. The exact original Clear probe
now terminates in 0.535 s (Stopped) and 0.280 s (absent), compared with
the two previously confirmed self-contention errors around 10.5 s.
Original Stopped bytes/absence and post-close guard availability were
preserved. Official gm-main-run-fence completed 65/65 (21 s cases,
63.795 s runner, cleanup complete, no skip/duplicate/timeout);
the two actual native Prepared/Running predecessor scenarios also passed
separately on the fresh rebuilt same tree. Consumer Save/Load coverage
has a separate run and is not implied by this evidence.

## Seventh target: exact settled-stop compare after real native retirement

A separate actual original native root exited through normal stopping
on ff4266b3, but an exclusive Main record holder introduced after
durable Stopping caused an exact constructor sharing failure before
the initial Stopped plan. Physical guardian ECHILD alone did not
confirm logical closure: the original shutdown receipt was absent
and exact Stopping bytes persisted after release.

After the same original physical retirement proof and actual managed
drain/cleanup/Dispose, freeze the exact proof object, retirement binding,
original terminal, acknowledged Stopping bytes and desired next state.
On only the tagged initial CAS open, unwind canonical and stop lifecycle,
retain original Main guard/serialized shell and closed admission, wait
without treating peer disconnect as cancellation of committed Stopping,
and reenter metadata lifecycle + canonical before checking every original
proof/byte/generation/owner fence and actual root exit. No second native
retirement or new peer command is permitted. Generic metadata debt and
other failed IO do not enter this branch. No cache; immutable original
proof retained, all current checks executed afresh.

Two genuine native scenarios must establish root exit while exact
Stopping remains physically held and both scopes are available.
One receives the same original request receipt after release; the
other abandons that request after committed Stopping and must still
complete Stopped and terminate original host without a second stop.
Require exactly one durable Stopping and Stopped, same identity and
one native start, exact root cleanup and no emergency/deadline.
Native Windows, later planned second-read/readback debt paths and
other Ready-lock failures remain separate and unqualified.

The preceding first-stop checkpoint is 83f53154 (tree bd06191c).
Three separately executed actual native FIFO scenarios all passed:
release while the original Running record was held, legacy plain
receipt, and premetadata peer abandonment followed by a separately
observed exact fresh pin and one shutdown. Each retained original
Running bytes, proved the physical canonical scope free while waiting,
and produced exact original Stopped/host exit0 with guardian ECHILD,
no emergency, no child failures, no deadline. Official selection is a
separate result.

Sixth consumer integration evidence: public Load 4/4 and actual
Clear/rotation consumers 10/10. The five accompanying Unit failures
were independently reproduced on exact unchanged c400 baseline:
four outdated SessionOperationContext fixtures expected Load/Clear
to complete while they retained Main admission, and one browser
source guard still searched for the pre-split protected read method.
These are not regressions from the sixth scope fix; no all-green
consumer category is claimed. Corrected fixtures and the later
actual ordinary 18-second physical-lock wait cases are separate work.

The official fifth dedicated selection also completed 9/9 (135.644 s
runner, no skip/duplicate/timeout, owned-tree cleanup complete);
all 5 Prepared, 1 Running and 3 first-stop cases are qualified on
the exact WIP source. This is not a claim on settled-stop, subsequent
planned CAS waits or all busy-file/command paths.

## Exact retained metadata debt continuation, a3077 RED

Two actual open points fail, after original plan exists. Do not fold into
the earlier zero-effect initial compare wait. Preserve strict legacy Publish
and Retry for unqualified calls. Limit first new implementation to known
existing originals and exact existing transitions already using the tagged
initial-CAS API; absence/create-only path and Windows will need distinct proof.

Storage private state:
- an existing immutable Pending before/after, unique stage and an exact
  wait-phase tag (compare before mutation OR final readback after durable
  fence). Only catch the actual main.json FileStream constructor sharing
  inside those two reads. Tag no earlier scope, classifier, hook, rename,
  stage, flush, directory sync, or read/copy error.
- expose a continuation entry only when the same pending object, unchanged
  encoded before/after and exact saved phase hold. Initial compare busy means
  no pending; late compare busy means pending plus no effect on bytes/stage;
  final readback busy means rename + original durability fences already
  passed. Resume only the indicated phase, never replan, never rerun
  admission callbacks, and for final readback never reflush/rename/rewrite.
- a second busy observation keeps the same plan+phase. Different bytes,
  invalidated original authority, alien stage or non-constructor exception fail
  strict with retained debt. Do not imply the previously explicitly invoked
  debt Retry is a successful native recovery.

Coordinator conditions:
1. Before Prepared, preserve same identity, generation and raw config
   authorization. After a plan is made, no second Prepare/plan, no adoption of
   a new generation. Release both canonical/lifecycle scopes on recorded typed
   contention; fresh original generation, configuration and worker conjunction
   before resuming the exact phase. Do not conflate zero-effect cancellation
   before plan versus planned/committed metadata debt.
2. Prepared-to-Running: keep exact still-held terminal and physical Main guard,
   renew native watchdog under original held proof; current code's
   RequireOriginalPreparedTransition forbids debt, so add a separate
   exact retained-plan guard comparing original _record, _acknowledged,
   _planned, immutable storage token and native liveness. Release only once at
   successfully acknowledged Running. If original authority exits, do not
   resume on another process or abandon unconfirmed debt.
3. Running-to-Stopping: preplan peer cancellation only; once original
   beginMetadata and CloseStopAdmission run, do not apply the old premetadata
   token or reverse decision. Preserve original serialized stop, no duplicate
   admission latch, keep pins and exact Uncertain vs Stopping choice frozen.
4. Stopping-to-Stopped: existing frozen actual retirement proof (same
   terminal, exact native root exited, loops/drain/Dispose done) remains
   authoritative; peer disconnect is not abort. Resume recorded exact phase
   without second native stop or managed retirement. Check both scopes free
   during wait and fresh original metadata/lifecycle when resuming.

Tests:
- Existing direct probe after initial compare's admitPlan with actual exclusive
  holder; verify pending once, old image bytes and stage absence while held.
- Existing direct probe after Renamed with actual exclusive holder; verify
  exactly one rename/flush/dir fence, after image, no stage, no Readback yet.
  Release and verify same plan, one readback, no duplicate durability effects.
- Real native each branch at actual cut, source-only probe insufficient.
- Explicit preplan cancel, postplan peer abandon, altered generation,
  missing/changed exact image, terminal exit and observer failures; these do
  not qualify as ordinary constructor sharing. Existing external peer and
  guardian original identity/cleanup retained. No cache or full replay.

Source draft has four direct storage phase tests and ten actual Linux
native route tests. An independent source review found that an initial
implementation could discard the phase on a strict mismatch and later
let generic Retry adopt a foreign After or restage a previously fenced
image. Corrected by retaining exact Compare provenance until original
Before/no stage passes; durable readback provenance until actual
acknowledgment. Both substitution cases now explicitly call Retry
again and verify debt/phase, unchanged bytes and no duplicate fences,
rename or readback. This is source-only, not compiled or qualified.


## Verified seventh checkpoint: 2267b59f

Official selection six of six passed, no failures, skips, duplicates or timeout;
three completed descriptors, complete owned-tree cleanup, 137.6440826 seconds.
The two independent actual native final-settlement scenarios separately passed
same original scope, no command replay, and host/guardian normal cleanup.
This is not proof of remaining late compare/readback or helper readiness.

# Post-Active original helper Ready: reproduced finite canonical timeout

Actual a3077 official held-ready row, scenario e405b4c46a454e6a9f831fdac9197baa:
one original Active grant at 10:29:58, actual helper canonical constructor
failed before ownership holder release, PS readiness timeout 10:30:07,
cancellation 10:30:08, holder released after cancellation and second real
status callback. No original current-generation acquisition/Ready marker;
terminal closed Failed not Cancelled. Guardian physical cleanup passed but
driver/logical proof failed. Separate cold Prepared neighbor passed. Not
a failure of the fourth metadata CAS patch.

Scope proposal:
- Normal CLI helper after original Main Active admission, before current
  generation bootstrap and before original command body. Use exact physical
  constructor-sharing wait on same admitted original pin, not an operation
  replay, not a new original admission. Existing typed idle bootstrap
  immediate defer (and other try-once pollers) unchanged.
- Use a purpose-named synchronous wrapper on existing
  AcquireCanonicalWriteLeaseWithAmbientAsync; reuse typed open-only wait,
  recheck the same outer Main admission on each exact sharing observation,
  no recovery until original canonical lock actually acquired. Fresh exact
  original generation/owner and worker checks after acquisition.
- Keep original pre-send token/callback distinct. Ordinary helper stdout
  needs a separate fixed seq0 current-generation-wait pulse, representing
  actual post-Active/pre-Ready contention, not Ready or a second grant.
  Wire only to eligible helper. Existing direct internal callers should
  not silently opt into a new command-wait contract unless independently
  qualified. No external providers.
- PowerShell Read-GmOperationReply accepts this exact two-field pulse
  only in helper-ready state, not idle-observation or command/digest/close
  replies; validate exact state/type/sequence. Renew only quiet interval.
  Retain pre-admission pulse policy. Stop-GmTimedOutReadiness may skip
  either exact seq0 pulse in its bounded late Ready/cancel receipt read,
  not reset the overall cleanup deadline. Queued original close after
  activation still belongs to the original immutable command. Do not
  apply pre-IPC cancellation to retained Active pin. Investigate peer
  EOF/loss while lock is held so wait cannot strand a native helper.
- Current old held-ready fixture intentionally releases only when PS
  timeout/cancel and second real status callback; with healthy progress
  that causal trigger should no longer happen. Do not merely raise
  timeout or accept fixture failure. New actual affirmative PS helper
  scenario: hold distinct canonical lock across >10 seconds, see same
  Active grant and genuine wait pulses, release by independent test
  holder, then one original Ready/body/close; no command replay and
  no status errors. Separate explicit cancellation row: same real
  helper connection, queue exact close before Ready, then release, one
  Cancelled close after original ownership. Preserve independent
  true quiet/transport loss timeout cleanup coverage; do not claim
  the old exact forced timeout proof for a healthy progressing helper.
- Existing core busy-file/command APIs with finite ordinary waits are
  additional review targets, not automatically fixed by this helper path.

Implementation draft uses explicit ready-wait protocol negotiation in
the shipped ordinary PS helper; legacy 3-arg helper waits on the same
original constructor but emits no new progress, so the existing
diagnostic legacy quiet timeout can still queue one real cancellation
and later observe same original Ready/close. Existing idle observation
and idle one-shot bootstrap remain separate. A post-Active progress
pulse has its own bounded transport writer (a non-draining pipe is not
ordinary file contention). Exactly one original pre-Ready reader detects
EOF; only an exact sequence-1 Cancelled close is permitted before Ready,
not an arbitrary mutation. If queued it is consumed once by the original
Ready body loop; failure before Ready closes original retained admission.

New actual native fixtures: normal shipped PS crosses >12s holder and
executes one append with exact Active/Ready/close IDs; real EOF before
Ready and rejected premature body frame must retire the exact original
Failed close before holder release and leave original owner available
to a fresh exact pin. Legacy genuine quiet timeout and cancellation
fixture retained with explicit no-progress negotiation. PS files parse;
source review found no initial compile/API blocker and recommended
these exact ID joins, premature frame refusal and bounded progress
write, now in the draft. No runtime qualification or live GM claim.


## Ordinary data reader constructor sharing

On exact a3077 client, real exclusive ordinary file holder produced raw errno
11 on async public text (1.518 s), sync text (1.069 s) and lease-bound async
text (1.120 s). All three read exact original bytes after the holder
released and the file was unchanged. Distinct ordinary read data gap,
not Main record, process creation, command replay or absent data.

Use only the existing FileStream-constructor captured sharing exception
from fresh ordinary-file admission. Normal text/bytes/projection reads
and no-backup-recovery streaming open wait without exhausting the short attempt
budget, dispose ordinary path and batch observations before an async
or sync wait, and recheck original path and active lease on every attempt.
The nullable sync reader must neither return null nor report missing
while an exact constructor sharing conflict remains. No read/copy,
decoder, validation hook, close, publication or other IO failure is
introduced into this indefinite waiting path. Preserve existing default-off and backup-recovering streaming callers
and existing diagnostic poll deferral. The latter needs a separate
review: its boundary repeats backup recovery, not just fresh admission. No cache; fresh
read authority remains required, retired observation is not reused.

Current seven-row test draft: real held file async, sync, bound text,
read-only stream, explicit cancellable bytes and explicit cancellable
read-only stream, plus the existing default-off stream refusal.
Hold past old budget, exact pre/post bytes and original lease, no
execution before release; cancellation on same pending read. Sync and no-token bound reads retain the original caller lease; this
does not prove deadlock freedom if a file holder waits on that same
lease. Scope does not qualify backup-recovering streams, protected
transaction readers or all data APIs.


# Actual protected reads fail immediately on Linux sharing

On exact sixth compiled client, actual ReadOriginalFileBytesAsync (declared
canonical write lease) failed errno11 in 27 ms while exact file exclusively
held. Its actual protected synchronous uncached leaf, invoked reflectively
only in the owned diagnostic fixture, failed errno11 in 11 ms. Release
restored exact original bytes in both without changes. The older protected
path's IsTransientReadOpenException is Win32 low-word-only; ordinary data
reader finite wait correction does not fix this separate path.

Proposed narrow correction:
- PhysicalFileAuthority.OpenReadFile optional tagged exact constructor
  sharing only; supported normal Linux errno11/Windows 32/33; no generalized
  open-admission, handle validation, hook, copy, dispose, generation or
  namespace failure retry. Keep flag default-off for unrelated callers.
- Protected async/sync uncached physical leaves opt in to tag, wait only
  on that exact constructor, dispose original parent/stream scope before
  retry, preserve fresh ResolvePath/FileExistsCore/native handle checks.
  Cancellation on async remains original. Synchronous read has no token.
- Thread optional declared lease through existing protected dispatcher,
  wrapper, uncached leaf, ReadValidationSource{Async} without bypassing
  cache or changing route. Revalidate actual declared lease when the
  first observed constructor sharing requires a deferred retry, before
  actual read and before completion, preserving existing fast path when
  uncontended. Do not retain partial data or call copy/complete twice.
  A validation set still owns its existing generation/authority fence.
- A holder in a contradictory same-flow lease must not be turned into
  infinite self-deadlock; review existing caller physical ordering.
  For explicit original bound read keep caller's lease and verify exact
  lifecycle; cannot claim deadlock freedom for someone waiting on that
  same physical scope. Existing synthetic hook failures keep old bounded
  behavior, no indefinite generic IOException retry.
- Tests: real protected async API and explicit protected sync leaf path,
  holder > prior budget, original data unchanged before release and exact
  after release, cancellation in actual async open, actual wrong/disposed
  declared lease during wait refuses. Keep browser source guard no pathname
  absence fallback and canonical stable handle checks. This does not
  qualify write/rename/flush or every protected cache path.

Source draft threads declared lease through protected dispatch and
cache-origin physical source, revalidates only after actual sharing
wait (uncontended path remains existing), and tags only exact protected
FileStream constructor. Added five focused unit rows, including stale declared lease plus disappearance at the deferred open, source draft not
compiled or accepted. This touches methods in FileSystemManager and
OrdinaryReads changed by other drafts: port exact deltas into latest,
not any whole older partial that would discard other corrections.


## Ordinary replacement lock expiry and baseline fixture repair

On exact sixth 6781e58b, actual Main-owner, lifecycle and canonical
physical holders existed 18 seconds and original public Clear returned
HResult11 before release at 12.793, 12.924 and 12.912 seconds. World
sentinel bytes unchanged, distinct later Clear succeeds and guard free
after release. This is separate from the former self-lock fix.

Limit the first opt-in to actual ordinary replacement (Clear, eligible
Load, new game and generation Try). Original independent quiescent
Main/lifecycle/canonical sharing constructors wait; no-effect waiting
does not run recovery or a command a second time. Fresh same record
bytes after original outer guard wait, current Main and exact original
lifecycle open handle revalidated at successful canonical acquisition
before storage recovery. Explicit cancellation is observed before
opening; Load passes its existing cancellation token. Generic errors,
foreign/active owner and existing short / try-once / worker / native
stop modes retain ordinary refusal. Inherited same-flow physical
frames may be parallel work or self-held; keep their existing bounded
acquisition rather than make a self-deadlock permanent or refuse every
valid short concurrent release. Explicit intended lifecycle must be
active and in the original current flow for indefinite canonical wait.
No new cache; authority checks stay fresh. No new command replay.

Six actual independent holder rows verify release/cancel at three
locks, changed Stopped before-image refuses, three same-flow controls
prove bounded/acquirable contract. These are actual physical lock unit
tests, not native bridge/relay qualification. General canonical
mutations and active helper Ready remain additional targets.

Following the sixth scope correction, actual integration Clear/Load
14/14 passed, while five Unit fixtures also failed unchanged on exact
original c400 (baseline direct focused diagnostics): four older
SessionOperationContext tests attempted API Clear/Load while the
bound Main owner deliberately waited for that replacement; the prior
source-guard test looked for a protected read dispatcher in the file
it had already moved out of. The updated tests exercise the real
ordering: actual Load waits at observed physical Main contention,
old original operation finishes first, saved bytes and generation
then replace, and an escaped closed stale context cannot write.
Three active bound tests still exercise actual out-of-band generation
fault injections, including final check and swallowed failure; the
existing external-generation case proves originally pending replacement
cancellation without mutation before injecting the actual fault.
The browser source guard follows dispatcher→wrapper→uncached physical
leaf plus the original async leaf and preserves no pathname-absence
checks. No runtime success claim for the new source draft yet.


## Independent ordinary mutation and original target before-image waits
Actual Linux predecessor pinned assembly from 6781e58b, 4be63135…: separate
roots with true 18-second owners and exact public Write/Append/Delete.
All nine original calls failed during the held interval with HResult 11;
target 1.685–2.067 s, canonical 12.887–13.180 s, Main 12.491–12.663 s.
All original bytes remained after release and independent guards could
be acquired. The new phase is separate from replacement Clear/Load and
from general DATA/protected reader fixes, which do not cover these cuts.

Opt in only the ordinary mutation API and ordinary public atomic write, not
idle/status try-once, worker-purpose, replacement or world reservation.
Before synchronously registering Main and canonical frames, require no
inherited physical scope. Main owner constructor uses the same original
quiescent wait/identity fence from replacement; exact canonical constructor
reuses the original wait callback with fresh same Main validation. Existing
bounded inherited branch cannot turn a same-flow dependency into indefinite
self-wait. No body, recovery, publication or release replay. Only the confirmed ordinary nonworker mutation's trusted local
byte before-image physical constructor opts into the existing tagged exact
sharing observation. Other readers/worker/recovery maintain existing bounds. The optional daemon status probe retains its original
immediate defer. Other paths keep old transient failure semantics; observe
cancellation, verify the same caller's lease and generation each actual
wait, no before-image yet. Return observed absence only under a valid lease.
Do not make post-plan or uncertain mutation retries automatic.

Nine public rows use genuine holders and exact reached hooks (target's
second physical-open boundary), wait beyond old budgets, require no
intent/member/commit while held, then one original commit, bytes and guard
retirement. Three cancellation rows cover the two pre-canonical stages and
original target before-image. Source only; build/test and separate late
publication/recovery cuts remain required.


## Retained ordinary publication target comparisons after durable intent
Actual pinned 6781e58b Linux assembly 4be63135… had three independent real
five-second holds after IntentPublished, MemberStaged, MemberPublished.
Each hit errno 11 through the exact matching constructor. Original public
calls failed as Uncertain after 201/136/66 ms respectively, with one intent,
0/0/1 member publications and no commit. Journal remained after release;
separate explicit recovery returned all three to original bytes. A stop or
access error is not appropriate for an ordinary independent holder.

Wait at the exact target matching FileStream constructor, not at the
publication/recovery call or any write/rename/flush. Existing default
MatchesFile callers retain one-shot behavior; only the current normal
nonworker v1/v2 publisher's post-intent forward comparisons pass original
lease revalidation. Pre-intent admission, Deferred and cold recovery retain
their prior strict behavior pending independent qualification. Revalidate before each fresh name attempt
and after actual successful wait, match current exact length/hash with
the same immutable before/after image. No second digest pass, stage, plan,
or transaction. Scope/path/access failures other than classified actual
constructor sharing remain strict. This is not a general journal region,
namespace or rename contention fix.

Three public actual holder rows preserve the original active journal bytes
during the wait, then publish and commit exactly once. Two substitution
rows modify the target under the holder before release; original unknown
bytes and same active journal must be retained, no commit or replay.
Source draft; no GREEN claim until actual build/runner.

### Original Stopped metadata constructor in ordinary entry
Two actual physical held final-record cuts with original stopped record on
6781e58b (ordinary public Write and Clear) refused after 9ms and 2ms,
respectively, errno 11 while hold lasted four seconds; original data and
record remained. Eligible quiescent owner wait now also permits the exact
top-level metadata constructor tag at preflight/initial read and guarded
readback. Guarded retry drops provisional Main authority, requires original
bytes on re-selection from the same freshly validated read, not a second constructor, never adopts a new active operation. Participating,
nested/closing/try-once and foreign record semantics remain. Separate actual
held replacement and mutation test rows required.

## Original public Load v3: target, protected archive and active region
Pinned 6781e58b actual four independent five-second holds after the v3
IntentPublished or CommitStaged callback produced original Uncertain
in about 1.18–1.35 seconds from Load start, all before holder released.
Target before, selected source boundary and active journal region had
one durable intent/zero members/zero commit; late target after had one
intent/nine members/zero commit. Original state remained or already
published saved bytes, with current active journal retained; explicit
later recovery returned all four to exact original live bytes.
Second actual run included original failure stacks, identifying
NamespaceImageMatches, MatchesNamespaceBoundary, and WriteNew -> region
source OpenRead as the real constructor failures.

Reuse exact constructor-only matching for retained v3 member and
protected boundary; pass same canonical lease revalidation to the
original region source opening in v3 WriteNew. The scratch output can
remain open but is not replayed or re-created; source hash and length
remain exact. Normal non-contended hashing stays single-pass; other
default image readers and journal/command effects stay unchanged.
Five actual test rows cover all four holds and changed selected source;
one intent, original journal bytes and no commit while held; committed
original saved bytes after release, or strict unknown selected-source
refusal, no replay. Cold recovery journal magic/header open and later
rename/delete sharing are separate audit cuts. Source-only.


## Verified original late Main metadata phases: e37587ff
Fresh official Linux build 0 errors, 89 warnings, 11:49.77. Selection
1593-late-cas-phase-contention.json: 25/25, 5/5 descriptors; no skip,
failure, duplicates, timeout or incomplete owned cleanup; wall 266.3772029s.
The ten actual native late-phase cases and four exact primitive cases
passed; earlier Prepared/Running/Stopping/Settled eleven cases passed.
Independent native Running compare and abandoned Settled readback also
passed with exact original phase, same native owner, physical scopes
released, no replay, host exit 0 and guardian ECHILD with zero emergency,
failure or deadline. This does not qualify active helper Ready or ordinary
file changes/live GM. Current remaining real failures are independently
recorded in their source-only follow-up plans.

## Ordinary Save snapshot stream and save-list metadata exact holds
Actual source-pinned 6781e58b causal tests used independent true file
holders opened by the original BeforeCanonicalReadOpen callback, not
a deadline before reaching the operation. Save member actual constructor
held at 2.644 seconds, original Save returned false at 3.851 seconds;
existing archive metadata actual constructor held at 55 ms, original
ordinary list returned zero at 628 ms. Both failed while real holder
continued for four more seconds, exact bytes unchanged; separate later
Save succeeded and listing returned one. Initial noncausal Save hold
released before original read and was not counted as a failure.

Only actual Save snapshot member opts explicitly into exact constructor-only
wait on backup-recovering streams; ordinary save metadata also opts into
the exact wait without changing its existing unrelated bounded retries.
Default-off caller retains immediate exact sharing refusal; unrelated image/story backup streams retain previous bounded retry. Earlier reviewed read-only path remains independently opted in. Existing
initial and successful final backup recovery boundaries preserved; no
re-execution per exact sharing wait, current lease/binding and pending
decision reverified. Missing after a real wait revalidates/reconciles
once before reporting absence. No archive entry/read/hash/write replay.
Separate two actual Public Save/List tests hold exact source at existing
read boundary, original bytes and result pending until release, then
require the same Save and cold Load or the original visible archive.
Source draft; no runtime GREEN yet.

Independent rereview accepted the exact guarded bytes callback and narrow
nonworker ordinary before-image opt-in. A further compound-hold concern:
if an independent final Main record holder starts during actual canonical
sharing, the new validation callback must not turn exact Main constructor
sharing into an immediate error. The callback retains the same Main
admission and polls only the tagged exact final record with cancellation,
without catching authority/shape failure. New actual regression scenario
causally enters the first canonical wait, holds original Stopped record
during next retry, releases record then canonical, expects one original
commit. This is a source review finding, not previously observed runtime
failure. Source-only until tests.

## Public ordinary byte compare/exchange held original target
Actual pinned 6781e58b physical target held four seconds, three independent
public ordinary byte CAS cases: replacement 2477ms, deletion 2000ms,
wrong-expected 1881ms, all IOException errno11 before holder release.
Original bytes unchanged, separate later CAS returned Applied, Applied,
Conflict respectively. Source-only correction opts in only the public
ordinary before-image exact constructor wait before a single expected-image
comparison. Nonworker/no prepared validation only, internal worker
reservation and prepared namespace default unchanged. Three real held test
cases require no plan/commit while holder remains, then one original
successful comparison publication or an unmodified Conflict.

## Cold ordinary recovery from actual retained publication evidence
Actual pinned predecessor 6781e58b: independent true v1 write/v3 Load
pending publication retained after original failure. In four fresh
canonical acquisitions held existing active journal or target for four
seconds. Exact sharing on header or target comparison produced raw
IOException at 273/300/196/556ms respectively. Original journal and
held bytes retained; separate later acquisition settled exact prior
bytes and removed journal. Failure stacks identify HasNamespaceJournalMagic
or Preflight/PreflightNamespace before any recovery effect.
Only eligible independent ordinary quiescent nonworker canonical
acquisition opts into exact cold pre-effect constructor wait under same
canonical admission. Initial header/format decode/complete target preflight
remain authoritative, no replay; caller cancellation before recovery
mutation retains original journal. Once recovery effects begin preserved
existing strict semantics; deferred worker, active browser, other recovery
paths unchanged. Six tests create actual interrupted child publications
(v1/v3 first member), physically hold original exact journal/target,
verify no recovery effect while held, proper cancel or one original recovery,
exact old generation/session/byte inventory. Source-only, separate actual
full qualification needed.

## Ordinary story append and create-only image exact source waits
Pinned 6781e58b causal actual open boundary holds four more seconds:
StoryService reached at154ms, returned at1622ms normally but original
story still had exactly one row (second omitted); image reached at120ms,
failed at1615ms errno11 and did not create destination. Exact source bytes
intact, separate later append created row2 and later image exactly copied.
The story is particularly consequential because the public service logs
and suppresses ordinary failure. Explicitly opt the already ordinary
nonworker/nonbrowser story stream and eligible create-only image capture
into exact constructor sharing wait. Earlier backup recovery boundary
semantics unchanged; no rehash/replay/duplicate row. Two genuine held
source cases require no publication while held, then exact prior story
prefix plus one real appended row or exact independent image and one
intent/commit. Source-only, not a live GM proof.

## Retained ordinary local Main record validation after admission
Actual current dd21 assembly daded50b... triggered a genuine independent
Main Stopped record holder four seconds at AfterCanonicalWriteLockOpened,
BeforeCanonicalReadOpen and IntentPublished. Original write failed at
89/45/93ms: raw IOException in first two, Uncertain after single durable
intent in third; no commit, data and original record unchanged. Third
retained journal, separate later recovery cleared debt. Current first
constructor-wait fixes alone therefore did not qualify these late cuts.
Scope only newly acquired independent unbound ordinary nonworker local
quiescent admission, no browser/active/remote or inherited guard. Retain
the one exact fresh guarded validated absent/stopped record; exact tagged
constructor may wait in pure revalidation on same original physical
guard, no body/recovery replay, no changed stopped identity adoption.
Reuse existing bounded directory DATA on successful no-contention
validation; after actual holder observe fresh directory phase. Existing
explicit tagged preadmission/intent deferral is not swallowed. Token
observed while waiting before initial recovery, no new token cancellation
after first admission validation and recovery start.
Six actual rows cover all three held cuts, changed stopped record
pre-effect refusal, true pre-recovery cancellation and cancellation/release join.
Independent review required final token check immediately before clearing the pre-effect wait token; added. Exact source-only
draft until real run. Active GM record/pin validation and replacement
lifecycle still require distinct actual audit.

## Bridge status native test protective budget
Current dd21 combined official run reached 6 browser and 3 helper cases
passed, then the 12-case original status native descriptor exhausted its
3-minute category budget. Lane message reported 30-minute timeout but
wall 353.0418671 seconds and descriptor exit 137; eight actual native
scenario artifacts before termination confirmed host/guardian exit 0
(status stop-abandoned, seal-contention, stop-restart, restart-lifecycle,
stop-stable, restart-prepared, initial-cancelled, initial-contention).
No TRX for interrupted category, no official full PASS. Increase only
that category protective metadata to 10 minutes per requested testing
budget, leave all test bodies, selector, production limits and CI dispatch
unchanged. Run it separately. Other independent dd21 descriptors rerun
without changing compiled outputs. Source notes only, actual full proof pending.

## Ordinary Clear / tree / backup before-images
Current exact dd21 assembly daded50b... real held constructor callbacks
for public Clear, ordinary directory deletion, backup create, backup
restore source or target, backup cleanup. All six failed independently
with errno11 at about 1.1–1.2s before actual four-second file holder released.
No intent or commit, original bytes, target/backup and generation retained.
Explicit only those ordinary nonbrowser/nonworker consumer before-image
calls use exact constructor sharing wait; retain existing selected set,
before-image, source guard, generation and publication contract. No
generic worker reader change or automatic mutation retry. Six causal
physical holder tests require no intent/commit while held, again exact
selected data and generation, then one original publish and intended
tree/Clear/backup effect. Late source guard/rename and actual cold recovery
are different cutpoints; source-only until runtime.

### dd21 v3 fixture follow-up owner correction
Actual official five v3 cases ran after source+target hold. Substitution
passed. Four positive cases reached committed decision but correctly
reported ContinuationBlocked in follow-up because the newly constructed
SaveLoadService used StateManager from the fixture seed manager instead
of the original loader's exact FileSystemManager. Two independent current
assembly reruns captured the same committed disposition, exact saved
bytes, no active journal, one original intent/commit and explicit
EnsurePhysicalCanonicalWriteLease refusal in StateManager.RefreshGameStateAsync.
The fixture now creates StateManager from the loader's own manager before
calling real Load. No production relaxation or skipped postcommit assertion.
Corrected direct current assembly proof: all four independently held cases returned Committed, blocked=false, followup=false, plan1/member9/commit1, saved bytes and no active journal, elapsed 6.199–6.282s. Official corrected fixture rerun remains required.


### WIP: after-Ready original PowerShell command sharing, 2026-12-23
Cumulative dd21 actual official: mutation/replacement 27/27, remaining
ordinary read/journal/protected/Save 19/19, old consumer set 26/27 (one
stale source-only assertion searched for generic lifecycle acquisition
rather than actual replacement lifecycle). Original 9/9 browser and
ready cases and partial native status remain as recorded. No hosted CI.

Two distinct real-process REDs against the exact dd21 compiled helper and
matching PowerShell source: original Ready, one append seq1, actual
exclusive target or canonical-write.lock held 13 seconds. Original bytes
unchanged while held. The original append ultimately produced exactly
first/second once, but PowerShell returned reply-unavailable/lost with
sequence 1 and process exit1, not confirmed close. Native guardian
reported ECHILD, no emergency/failure/deadline in each. Target 19.769s,
canonical 16.218s. Extending a blanket request timeout does not fix this.

Negotiate command-sharing-wait only for ordinary write/append/delete/
directory, on the original observed constructor wait. Exact original
sequence and action, no grant, no reconnect/resend. Original acquisition,
before-image and journal compare retain the same owner. The same pending
stdin reader observes EOF or a prematurely queued command, not a second
reader; genuine quiet remains a separate 10-second failure. No cache or
authority reuse; existing exact read and journal validation remain fresh,
and progress emission is throttled at one second per command. No broad
daemon/worker/remote scope change. Tests require two real PowerShell runs
beyond old quiet budget and original helper EOF before mutation.
Independent SOURCE review found a late retry hazard and release/EOF race.
Abort now uses nonretryable InvalidDataException; pulse-transport failure
also marks the original receiver abandoned before any final reply. Recheck
the pending input on successful acquisition/open and existing exact journal
comparison after a wait. The fourth test forces actual late sharing,
releases the holder at typed abort so rollback can succeed and asserts no
second intent or member. Repeat source review accepted the corrected wait/abort boundaries. Two
real-process fixture seeds explicitly use bytes rather than BOM-adding
text API. Compile and execution are pending at WIP.

### WIP: original explicit close after an established command, 2026-12-23
Separate actual dd21 RED: one append seq1 completes, then ordinary
PowerShell sends original close seq2 while independent canonical-write.lock
is really held for 13.011s. Append bytes unchanged once (first/second);
PowerShell exits1, lost, MainOperationContinuationException / original reply
unavailable. 20.792s total; guardian ECHILD, one reaped and zero emergency,
failure or deadline. The issue is close finalization, not another mutation.

Only the valid negotiated immutable original close can request its exact
command-sharing-wait on an actual canonical constructor sharing failure.
The existing bound closing frame and finalization lease are retained, no
recovery or effects are authorized. Closing-mode validation is fresh once
per progress interval and after successful acquisition; the same original
generation and close are checked and existing outcome captured. Progress
transport loss remains failure and cannot trigger an unbounded second
response, reopening or replay. No change to legacy, generic bound body,
worker or browser callers; no cache. The third real PowerShell case holds
canonical after an already-established append and before close, verifies
same bytes, one body, one original seq2 receipt. Source/compile/run pending.

### WIP: retained CLI helper Main-record sharing, 2026-12-23
Two actual physical stopped-root REDs: the same real native fixture's
durable Stopped root, exact dd21 helper proc reached Ready, independent
main.json holder kept four seconds. Seq1 append failed while held, then
close seq2 failed; exact first row untouched, no duplicate, guardian
ECHILD no emergency/failure/deadline. Diagnostic nonce reproduced raw
IOException from GmSessionRunPersistence.ReadBounded via MainAdmission.
Validate, EnsureMainBeforeRecovery and original acquisition. Not a new
admission timeout, no replacement occurred. The remote direct and native
fixture preparations attempted while the compiler ran did not reach the
held active cut; they are NOT behavior evidence. Remote Validate currently
uses the same raw Read in its existing original-grant consistency check.

For the negotiated actual CLI helper only, retain the exact stopped/absent
record observation of its actual local guard, or same live original
remote grant. Nested admission copies only the original immutable record
and original observer owner, never a new grant. The record selector
revalidates the current exact bytes or remote identity/liveness after
constructor-only sharing and after successful physical acquisition. No
metadata-stage, malformed, missing-new-identity, worker/browser or
unnegotiated wait widening; no recovery/publication replay. The scoped
observer renews exact pre-Ready, ordinary command, daemon-request-end
record verification and explicit close progress. Mutable current record
checks remain fresh; immutable observation belongs only to the original
helper physical guard scope. No parallel data cache or background keepalive.
On the current helper test fixture, hold the stopped Main record after
Ready for both original append and explicit close, and replace it under
actual held scope as a negative control. The separate native Active test
retains real Running record after ready for 13s, then exact original
grant/one append/one close/scoped stop. No provider or game claim from
neutral host. Independent review identified manager-wide observer scope interference
and pre-Ready EOF/pipe IOException retry after generation bootstrap intent.
Observer is now a per-flow owned scope with captured original reference,
and the new pre-Ready record callback maps peer/pipe abort to nonretryable
InvalidDataException. A cheap independent-flow test exercises overlap and
original observer retention. Source re-review accepted the scoped observer and nonretryable peer abort; native fixture startup remains an independent preparation boundary. Build and new native execution still pending.

The exact preceding 2ad command-only block built with 0 errors, 89 warnings
and passed all four official cases (run 20261223-081502-200-206-e6df8bcc88da418bb215faf32040e35e, runner wall 82.216s); no skip, duplicate or
owned cleanup failure. Subsequent 304d serial Unit and bounded batches
remain separate; no main merge or hosted execution.


### Relay queue documentation recheck, 2026-12-23
The maintained Python execution gate already waits on its original stable
queue-local lock through positively classified sharing contention; the
README's one-second limit was historical, not current code. Existing
close-gate-waits and close-gate-cancel isolated fixtures both exit0.
A separate actual POSIX holder kept the same .execution.lock inode for
13.0008s: original worker remained pending, no close request/ACK while
held; after release one close request published, no false ACK, original
contender exit0, same inode. The documentation-only correction does not
change execution, publication, ownership or resource limits. No cache or
new computation. Independent source review accepted this wording; close
request uses the same gate without an optional cancellation callback.
Managed native/Windows and gameplay acceptance separate.


### WIP: ordinary StateManager turn projection, 2026-12-23
Two actual original public RefreshGameStateAsync REDs against the exact
dd21 assembly (PowerShell real StateManager and manager, not simulation):
warm highest chapter 77, separate lower chapter 2; independent exact
physical exclusive FileStream/flock holder on highest chapter. Both
JSONL and JSON refresh returned success with turn 2 while holder held
and all bytes unchanged; after release separate fresh refresh returned
77. JSONL command result 0.153s / holder 0.409s; JSON 0.071s / holder
0.254s; actual native guardian ECHILD, no emergency/failure/deadline.

Use the state refresh's existing active canonical lease with the existing
read-only ordinary stream (constructor wait and original completion/
abandonment), once per selected chapter. Keep recursive JSON/JSONL
discovery, existing typed turn parsers, BOM and bounded JSONL ArrayPool
behavior; retain the old caller-bound/browser/worker/read-only and legacy recorder/recovery
reader, which isn't qualified by these ordinary public cases. No new cache, no second
open, no altered gameplay identity or generic read retry. The two tests
hold the changed highest chapter through actual constructor contention,
require previous aggregate intact while held, exact chapter bytes and
correct updated max after release. Existing bounded-allocation/scope case
must rerun. Initial review caught the caller-bound browser and read-only scope widening;
opt-in now only from the public owned ordinary refresh, final generation
check before CurrentState even if stories absent. Independent re-review accepted the narrowed scope. JSON fallback uses
the same raw-path authority and BOM/UTF-8 semantics via StreamReader.
Build and run pending.


### Test platform boundary, 2026-12-23
Exact preceding 304d Unit build passed (0 errors, 89 warnings, 12m47s).
Official A 16/16 PASS (cold journal6, story/image2, original commands
including explicit close5, byte CAS3) runner 194.489s, complete/no duplicate,
run 20261223-083037-262-302-424a89dfa18e4e70bdc7f0b50d37c7fe.
B Main fence65/65 and retained ordinary Main6/6 PASS; QTE mutation24/26,
two actual move rows refused at existing SupportsDescriptorBoundCreateOnlyPublication
before actual writer boundary on Linux. The guard is intentionally Windows-only;
this is not a new contention failure or qualification. B runner 127.059s.
C ordinary consumer6/6 and namespace5/5 PASS (corrected StateManager fixture),
11 total, runner94.816s. No skips, duplicates, cleanup failures in these runs.

Keep the original two successful descriptor-bound writer pause rows under
an explicit native Windows category; do not make them Linux no-op passes,
force unsupported capability or alter production. Retain existing QTE
supported rows; one separate Linux refusal test requires exact staging,
no destination/no writer boundary, and same-lease later borrowed proof.
Neither the new Linux refusal nor Windows success has yet executed;
Windows remains unqualified. No new cache, no expensive independent work
duplicated; same existing writer test body reused. Independent source review accepted the split and exact staging byte assertion.


### WIP: direct current response-validation reads, 2026-12-23
Two actual public ValidateResponse REDs using exact dd21 compiled
validator via PowerShell, actual independent exclusive current file
holder (original file bytes untouched). For NPC rename, warm and fresh
after release produced npc_rename_unknown_old_name; while npc_core held,
validation completed with no issue (0.548s; hold 0.694s). For inventory
equipment and partial Common item bond update, warm and after release
produced item_bond_level_forbidden_for_non_rare_quality and
equipment_change_missing_auto_unequip; held items.json returned only
equipment_change_unknown_item_reference (2.345s; hold 2.783s).
Both original native guardians report ECHILD, zero emergency/failure/deadline.

Only the independent direct-current fallback uses fresh validated ordinary
FileStream open and positive constructor-sharing wait. Preserve its old
FileShare.Read/UTF-8+BOM text semantics without a second full byte buffer,
new lease, recovery or implicit DATA cache. Revalidate the exact current
name on each actual constructor retry and completion; current text is not
immutable, so no cache. Existing same-turn and World phase routes stay
unchanged; caller-retained bound, browser, worker or ambient physical
paths preserve their old fallback and are separately unqualified. Existing
NPC, equipment and item quality decisions unchanged; two causal xUnit
public-response cases require no premature decision and exact prior
issue codes/bytes. No gameplay rule change. Independent review caught that another same-root manager may inherit a
physical Main scope despite no local ambient lease; now the existing
same-root physical ancestry guard excludes that flow. Two tests witness
the exact original open boundary under the holder, not just task entry.
Independent source re-review accepted scope and exact test boundary. Build/run pending.

### Dec 23 late active bridge-status record validation (open)

The original Active helper after-Ready contention run at 9c0f981f
(TestResults run 20261223-090903, native scenario c8693d2d...) proved one
original append and completed close after the 13-second physical holder
released. It still failed overall: the independently scheduled bridge-status
writer had entered its trusted local writer, then its fresh
EnsureWorkerPurposePublication -> ValidateAccess read of main.json threw
Linux errno 11. The status publisher became uncertain and the same owner's
shutdown was refused. Guardian reported ECHILD, zero emergency/failures and
no deadline; no normal shutdown claimed. This is a different cut from
pre-body status acquisition, which was already addressed.

Retain the existing original status publication pin during admitted writer
checks; retry only the tagged final-record constructor without retrying the
publication or changing the record/owner/generation. Recheck live original
pin, guard, worker conjunction and root exit on each actual wait. Existing
pre-recovery diagnostic deferral still unwinds its original operation; other
RunOperation consumers and nonsharing failures are unchanged. No cache:
current record and authority are mutable and fresh validation is essential.
Use the same actual native owner/fixture, arm the existing mutation boundary
after helper Ready, then hold the exact Running record so status and helper
are both tested; expect original append/close, healthy original status,
normal original shutdown and exact scope cleanup. Test-only neutral hooks do
not alter production launch. No additional expensive fixture preparation.

Separate 9c0f981f idle-heartbeat test failed on its old same-thread held
required stopped status oracle. The instrumented 25-second standalone
control reached that exact stage after all optional/foreign controls and
then stalled because the original caller could not release its own file.
Use an independent holder with finite release, old bytes unchanged during
the hold, required stopped command returning only following release, exact
same-owner settled status. No new runtime change for this fixture; retain
all earlier optional and foreign status checks. New verification pending.

## Test-oracle follow-up after the real status writer GREEN (2026-12-23)

Exact 1d4c97c4 Unit build passed (0 errors/89 warnings, 12:36), Integration
build passed (0 errors/124 warnings, 7:04). Real original Main helper / parallel
status mutation physical 13s hold: 1/1 PASS, 31s test / 77.9s runner, clean
normal shutdown and ownership cleanup; direct response 2/2, ordinary/protected
reads 12/12, native readiness 6/6, independent response consumers 23/23 and
idle 8/8 passed. The terminal progress group reached 17/18; old valid fixture
hit its own 12s xUnit guard. The exact original standalone scenario passed
in 21.518s, including all nested assertions. Actual separate immutable delivery
neighbors 18/18 passed, including ordinary/repair/QTE/terminal busy and unknown
close controls. Old static prompt source tests reported four failures (5/9
passed); 26 behavior rows were not executed because the runner stops on a failed
descriptor. These are not new access-error reproductions.

The follow-up preserves the existing one-argument neutral fixture method for
old reflection drivers; only the new hook-bearing fixture uses a distinct method.
Static tests now address the actual wrapper/core and preserve the exact original
close, proved-zero-write deferral versus genuine non-deferred terminal refusal,
and canonical timeout publication after cleanup and source recheck. Seven
directly affected static source selectors move from the broad helper category to
a bounded category; no default selection or production PowerShell change.
Independent review and fresh selected runtime evidence remain pending.

Performance: the terminal-progress valid fixture had 17 redundant parses of
the same immutable daemon source in 25 nested checks. Pass the already parsed
AST, local to this invocation; standalone child calls still parse their own
current source. No production cache or live authority reuse; all original
function extraction/fixtures and assertions execute. Matched standalone elapsed
15.627s versus 21.518s, both exit 0; not a general production speed claim.
A protective 45s process bound only for that valid fixture preserves the 12s
bounds of the six single negative scenarios. No GM wait limit changed.

## Existing negotiated transport fixture correction (2026-12-23)

Exact 8e2902ba baseline passed 65/73 selected cases. Two real launcher
fixture rows and six native Main rows were stopped before their intended
behavior by legacy direct named pipe connections on this Linux executor.
The user confirmed the project already supplies the correct local
transport. This is not eight gameplay failures or a reason to change the
host or the transport implementation.

The fixtures now use the original listener's advertised typed endpoint
and existing BridgeTransportConnector. They preserve every request,
operation identity, close outcome and cleanup assertion; named-pipe
behavior remains available when the listener actually selects it.
The relocated PowerShell function-only launcher fixture also resolves
its original trusted repository build root, rather than swallowing the
missing resolver as an unknown dispatch. No production source change.

Unit build: 0 errors, 70 warnings, 4:24.80. Official native Main 6/6 PASS
(105.689s runner), every actual descriptor linux-fifo-v1, no duplicate,
original guardian ECHILD and no emergency/failure/deadline. C5 original
run admission 8/8 PASS (86.419s). Prompt delivery integration 9/9 and
unit 24/26 passed before the root resolver correction; the two failed
functional cases had no socket exception. Exact targeted two-case
follow-up after resolver correction: 2/2 PASS (14s cases / 53.879s
runner; complete cleanup, no duplicates), including one original
paste/submit and held-input unknown without duplicate submit.
No Windows or feature-wide/live-game qualification implied. Next:
preserve the two independently reproduced browser constructor-sharing
failures as causal test work; the long-history live turn remains open.

## Original browser tuple after an independent sharing hold (open)

Two separate real native stopped-original browser staging paths on exact
8e2902ba failed (0/2, complete test-owned cleanup): the final Main record
constructor in CaptureBrowserCondition after successful admission, and
the pending action constructor in preflight before opening admission.
Each fixture proved the OS sharing failure on its own exact held file and
released the holder after three seconds; neither minted a remote pin.
These are actual access failures, not the unrelated socket fixture issue.

For the signed quiescent stopped condition already verified under the
original top-level participating guard, retain only that observed
condition. Revalidate the actual guard, fresh exact final record and
current generation; wait on the tagged exact constructor only, without
reacquiring the owner, reusing mutable authority or replaying writes. The
fresh validated read supplies both the condition and original identity;
do not duplicate the physical record open. Exclude other access modes,
workers, closing and a held canonical physical scope.

For the original pre-admission pending-action constructor, tag only the
exact positively identified sharing failure. Wait on the same call's
pre-send cancellation; reselect the full original tuple before admission,
and refuse if an observed busy pending file disappeared instead of
treating it as an empty root. No generic IOException recovery, no new
grant while waiting. Add separate deletion-after-hold controls to prove
a genuine logical refusal and surviving original bytes. Other independent
browser/active-owner/storage phases are not qualified by these rows.

Full current build and exact four-case positive/negative category, old
six-case quiescent neighbor, and relevant original-sharing checks pending.
No production gameplay or current player-visible behavior changed.

Initial current build: 0 errors/168 warnings, 16:14.04. Both prior causal
sharing failures passed their actual native same-owner resume checks
(14.133s and 11.643s), and the intentional pending disappearance control
passed. All six prior quiescent neighbor cases passed (50s cases,
100.169s runner). The remaining stopped-record disappearance control
actually waited, refused, preserved the signed tuple and minted no
remote pin; it received the exact required-main-leaf FileNotFoundException
because the fixture deliberately removed that leaf between trusted
namespace observation and the next open. The test now accepts only that
precise missing-original-path refusal in addition to its existing
InvalidDataException, never a sharing or unrelated IO exception.
Reverify all four controls after this test-only oracle correction.

Two separate proposed next causal tests exercise a held original
manifest before admission and a long independent quiescent Main guard.
They are isolated in c5-original-browser-other-preopen-sharing; they
may fail on the current source and do not weaken the four earlier
controls. Do not claim a fix without observing the actual result.

The corrected four original-sharing cases all passed (4/4, 49s cases,
97.782s runner). Pending recovery 2/2, recovery admission 9/9, review
refusals 4/4, journal reselection refusals 7/7, fresh core consumers 22/22,
and fresh prompt-delivery 35/35 passed; all runner-owned cleanup completed.
The two separate new actual cases failed as predicted, on the exact
manifest constructor and original owner lock respectively. Both genuine
physical contention witnesses had no remote pin and no cleanup failure.
Published bounded WIP fd968375, not main or global qualification.

Next candidate: when reading the exact original manifest before Main
admission, carry an already-read pending witness through a positively
typed constructor hold; do not accept a different or missing pending
witness or a disappeared manifest. Reselect and validate the whole
signed tuple. The independent quiescentStopped participating guard may
use the existing exact constructor wait, with cancellation and full
fresh guarded-record and condition comparison. Never wait with an
ambient active or physical scope, and never replay a sent action.
Add three separate negative controls for disappearance of the manifest,
drift of the pending witness during the manifest hold, and disappearance
of the stopped Main record while waiting for the independent guard.
These changes are unverified until the actual five-case category and
affected neighbors pass. No additional API, hosted CI, or live proof.

First five-case build succeeded, 0 errors/168 warnings, 15:45.36.
Manifest and all three intentional refusal controls passed (4/5).
Long guard case reached successful original admission after actual holder
release (waited=true), then the test itself attempted an extra separate
read of the guard file while its own new production admission exclusively
held it. The IOException originated in the test's File.ReadAllBytes, not
GmMainOwnerGuard.AcquireAsync. Keep exact same original signed record,
pending and manifest assertions; additionally assert the actual new
guard is exclusively held during admission, then compare its bytes
only after the admission disposes it. Reverify the five actual cases.

Final re-run after the test-only guard observation correction: exact
five-case category PASS 5/5, 69s cases / 109.880s runner, no skip,
duplicate, deadline or incomplete cleanup. In the long guard case
the original admission succeeded after release, held its own
exclusive guard, then disposed and left guard bytes unchanged.
Fresh six neighboring categories passed 4/4, 6/6, 2/2, 9/9, 4/4, 7/7
respectively, total 37 current category-case executions and clean
owned trees. Integration build 0 errors/124 warnings, 7:02.63.
Actual re-run identity 20261223-145143-359-207-ef779030d23649388613e098f7aa9c33-categories.
This qualifies only the specific local Linux scenarios; live long
history, other contention cuts, Windows and broader scope stay open.

## Actual long-history delivery investigation (open)

At verified d7e8cdc on Linux, a fresh real console relay phase with
152,048,332 synthetic history bytes established Running, Ready, daemon
bootstrap and Continue. The first run hit a fixture-only pre-Running
10-second observation deadline before sending any action, creating
a close record that the correctly fresh-queue relay refused. A fresh
independent phase used a 60-second fixture startup observation window;
guardian and total production/test bounds remained unchanged.

The fresh phase sent one original game action; exact main.json was held
3.0011s on its original inode, current signed request appeared and was
retained. No relay request, GM answer or acceptance before the 660s work
bound. Bridge and daemon exited normally, guardian ECHILD and no
emergency; foreground EOF was unconfirmed after controlled cleanup.
The actual bridge emitted 1838 published status observations and one
deferred publication; daemon emitted 11 typed original pre-body idle
heartbeat deferrals, 263 idle-observe helper closure observations, zero
turns/errors. Do not attribute every deferral or foreground cleanup
failure to one cause. No accepted story row or Save/Load qualification.

Add independent causal controls with separate scope: actual neutral
steady status publication count, and actual Process-Turn AST route from
a positively selected pending key. The latter direct fixture currently
fails selected/replacement/unknown (all still use optional try-once
bootstrap) and passes the unkeyed/deferred controls. The route test is
not native physical contention proof. Preserve complete prior authority,
fresh selection and no retry after uncertain/sent outcomes.

Actual neutral native Ready status causal control failed the intended
budget: 32 publisher attempts in 8.008s, five observed timestamps,
semantic state and original owner unchanged, original Scoped Stopped
and transport removal confirmed; guardian ECHILD/no emergency/deadline
or cleanup failure. This measures avoidable contention pressure, not
the complete cause of the live dispatch delay. Direct selected-route
RED 3/5 and source-drift RED; unkeyed/deferred/source-absent controls
passed. Fresh previous source idle heartbeat 8/8, core consumers 22/22,
and prompt delivery 35/35 passed. Initial unit build 0 errors/89 warnings.

Candidate: unchanged periodic diagnostic snapshots alone coalesce
using a 2s monotonic heartbeat window, with exact serialized semantic
comparison excluding only timestamp under the original owner. Initial,
explicit and changed semantic status queue immediately; preserve existing
no-argument direct source entry and all real publication validation.
No cached authority or namespace. In-memory timestamp remains refreshed.

An independently authenticated, exactly keyed pending observation now
chooses the existing ordinary original admission wait rather than optional
try-once idle admission. Retain the observed owner identity and generation,
freshly compare before dispatch, and verify the same request key after
waiting; changed/absent source cannot open frozen dispatch lookup. Unkeyed,
deferred, optional heartbeat and unconfirmed outcomes keep old meanings.
Existing private nonce diagnostics distinguish idle observation results.
Direct source fixture candidate 7/7; actual native and official runner
tests pending. No live success claim, no broader game contract change.

Candidate actual matched steady observation: 4 publisher attempts over
8.008s versus 32 over an identical 8.008s control, four distinct timestamps,
unchanged semantic status/owner, original Stopped and endpoint removed.
Guardian clean, 1/1 PASS. Exact ordinary selected-route category 7/7,
idle heartbeat 8/8, held-ready FIFO 2/2, native Main 6/6, fresh core
22/22 and prompt delivery 35/35 passed; complete runner-owned cleanup.
Status initial/seal neighboring category 11/12: one genuine held
restart-load-readback scenario still needs resolution. The held Main
record physically denied reads for ~6s and original receipt remained,
but fixture observed zero new publisher callback attempts under that
hold rather than the required two. Do not infer successful contention
handling from zero attempts. Preserve this causal requirement; diagnose
unsettled/deferred vs confirmed steady publication before re-running.
Fresh Unit build 0 errors/72 warnings; Integration build 0 errors.
No live acceptance claim. Only working-branch WIP publication.

WIP a8ca7097 saves the 92 passed category-case executions and the one
held-readback RED separately. Tighten the periodic coalescing gate:
only a settled, unchanged Ready diagnostic is eligible. Actual in-flight,
pending, logically refused or deferred publications keep the prior
next-observation retry behavior, with original physical validation.
Non-Ready states retain the old observation cadence. Do not change the
held-readback fixture or its two real attempts assertion for this first
follow-up. Reverify against the original category.

Follow-up test result: actual steady Ready 3 publisher attempts in
8.011s, four distinct timestamps, unchanged semantic owner, original
Stopped and endpoint removed. Unchanged original initial/seal category
PASS 12/12. In the previously failing held restart-load-readback case
the exact original Main record physically denied reads for 6.0004s;
24 established publisher attempts were observed during that hold,
original published owner and original receipt retained, no premature
settlement; native guardian ECHILD, exit0, no failures/deadline/emergency.
No test oracle changed. Existing held-ready FIFO 2/2, native Main 6/6,
selected pending 7/7 passed; all cleanup complete. Unit build 0 errors.
This is bounded Linux causal qualification, not proof of live delivery.

## Live delivery succeeded; exact post-Active observation race (open)

At 928f991 the third actual isolated Linux console relay run published
the real turn request, observed pending, dispatched the original prompt,
and one authored GM response executed exactly once, child exit0 / I/O
drained. Player-facing narrative was accepted: the original 152,048,332
history bytes matched their SHA-256, exactly one 1,488-byte row was
appended, resulting 152,049,820 bytes matched the unique autosave member.
Canonical Guardian journal, chronicle and progression were materialized.
Cold independent real console Load of the produced archive restored the
exact history hash and soul/realm and returned player control. The
automated foreground shutdown observation was not fully qualified:
the initial live fixture required a fresh player prompt within ten
seconds of story append, before the actual autosave finished about 22s
later; prompt appeared in the real transcript. Independent cold-load
fixture had actual ANSI menu-exit observation errors after successful
Load. Do not label the original driver success or foreground EOF.
Both game bridge and daemon stopped normally; raw diagnostic retention
is external to Git. Sender did not replay or invoke an external API.

One actual recovered daemon error happened during the precise 3s
original main.json hold. Active original pin appeared at 21:17:24.161;
the idle observer then failed IOException / ReadBounded at
21:17:24.310, while the original holder released at 21:17:27.134.
This was before actual request publication, not the cancellation
cleanup. The daemon later handled the turn once. Preserve this as
a real post-Active optional read contention gap, not a claim of full
race freedom. Add a deterministic actual native control after the
physical canonical open under idle observation, holding exactly the
existing Main record, with exact signed record/fixture pending bytes
and a fresh observation after release. Expected benign typed original
deferral and close, not unconfirmed transport loss. Test-only RED first.

Native causal RED reproduced on exact previous production: after the
real canonical constructor, independent FileShare.None proved the
exact Main record blocked. Actual idle original operation failed
IOException from GmSessionRunPersistence.ReadBounded via
GmMainOperationClient.Validate. Both original record/pending bytes
preserved and native original Stopped/endpoint removal established;
guardian ECHILD/no emergency/timeout/failures, driver1 due causal RED.
The fresh Unit build succeeded (0 errors/89 warnings). No speculative
causal attribution to all previous errors.

The candidate uses the existing per-flow participating Main record
wait for the fixed read-only idle observer, on its own original Active
grant. Exact supported tagged final-record constructor sharing waits
and revalidates the same original pin/guard; no observation or recovery
is replayed, and no broad IOException is suppressed. Actual launcher
accepts the existing exact sequence-zero current-generation-wait DATA
progress from idle-observe as well as helper-ready; final reply remains
once. Existing pre-effect typed deferrals, malformed or missing record,
unconfirmed caller, and earlier no-IPC cancellation semantics remain.
Test expectation is stricter: actual observer waits until holder releases,
then returns one exact pending observation and confirmed Completed
original close, preserves bytes, and a distinct fresh observation under
the same owner also succeeds. This is actual native verification pending.

Current native wait control PASS 1/1: actual physical Main hold
established after real canonical open; observer returned only after
release, emitted three exact sequence-zero original wait progress
frames, preserved record and pending bytes, returned exact original
pending key and Completed close, then a distinct fresh pin under the
same original owner returned the same key and Completed close.
Original terminal Stopped, endpoint removed; native guardian ECHILD,
driver0 and no failure/emergency/deadline. Independent existing
neighbors idle heartbeat 9/9 (including actual PowerShell subprocess
progress frame and wrong-action/sequence controls), terminal progress
18/18, selected pending 7/7, held-ready FIFO 2/2, native Main 6/6,
steady status 1/1. Total 44 current category-case executions, complete
owned cleanup. Unit build succeeded (0 errors/89 warnings).
Previously failing actual RED retained and not reclassified as pass.
Next: fresh real live turn with bounded fixture autosave/prompt observer,
exact independent accepted row/Load and normal foreground shutdown,
then repeat broader contention audit. No main merge.

## Fourth actual live phase: canonical read-quiescence contention (open)

At 3b355a8 the new actual console run held original main.json 3.012s,
selected the actual pending request and passed it through the relay.
One freshly authored GM response executed once, child exit0 and I/O
drained; the previous daemon observation connection loss was not
observed in this run. But before actual acceptance, foreground
validation failed on a supported physical sharing IOException from
canonical-write.lock, through ReadObservedFileSyncCoreT607Original's
second AcquirePublicationReadQuiescenceLeaseAsync, then detached pending
request authority and afterlife actor materialization continuity.
No accepted story row or autosave from this run. This is an actual
different race, not fixture prompt timeout or cleanup-induced error.
The prior accepted 145MiB row and exact independent cold Load remain
separate valid evidence; no global qualification.

New actual native causal test under original bound active Main uses
existing public sync read initial absence, independent canonical lock
holder 18s beyond former bound, and fixture-only fresh source before
release. Verify physical denial, wait, exact returned fresh bytes,
unchanged original Main record, and confirmed original Completed close.
Test-only RED first. Do not mask arbitrary IO or any actual recovery
failure; reject inherited conflicting physical scope, changed original
owner or generation instead of adopting replacement authority.

Actual neutral NativeLineage RED reproduced the precise failure:
initial absence hook reached, independent canonical lock physically
contended, original remote close confirmed and exact Main bytes
preserved; public sync follow-up raised CanonicalLockContention after
the old bounded attempts instead of waiting for its original holder.
Original terminal Stopped/endpoint removed, guardian ECHILD/no
emergency/deadline/failures, driver1 due causal RED. Fresh Unit build
0 errors/89 warnings; one actual case failed, no duplicate/cleanup error.

Candidate limits the existing exact physical constructor sharing wait
to a bound independent read-quiescence caller with an already acquired
ordinary remote Main and matching session generation, no browser or
worker context and no inherited physical admission. Recheck same
original access and generation during wait and after physical
acquisition before canonical recovery, retain prior fresh source read.
Other ambiguous or inherited scopes keep existing behavior. No new
permission, command replay, cache, or generic exception handling.
Fresh exact native and affected source-reader controls pending.

Current actual native public sync follow-up PASS: initial absence hook
and physical independent canonical lock denial confirmed, waited
past prior budget (18s holder), exact new fixture source returned,
same original remote Completed close observed, original durable Main
bytes unchanged. Original Stopped/endpoint removed; guardian ECHILD,
driver0/no failures/emergency/deadline. Actual old RED remains separate.
Fresh source and native neighbors PASS core shared consumers 22/22,
Linux operation source DATA 8/8, idle-active-record 1/1,
held-ready FIFO 2/2 and native Main 6/6. All owned cleanup complete,
40 current category-case executions PASS; fresh Unit build 0 errors.
No broad qualification or main merge. Live acceptance rerun pending.

### 2026-12-23: original live Linux FIFO verification and renewed audit

Exact published cf929f8 source/compiled Linux native package: actual
console + managed bridge + PowerShell daemon with the existing
FIFO/NativeLineage transport. Independent holder retained the exact
original main.json for 3.001315 seconds, then released it. A new real
GM response was authored from the current request (no replay or external
API). Exactly one genuine input and one accepted turn; the daemon
reported one turn and zero errors. Existing 152,048,332 story bytes
remained the exact prefix, one row appended (152,049,732 total); the
real autosave and current story SHA256 both
1e5e2c9b88a31ef438e3e6971944cdfbe4dd55f81cc77003d48040c7ce4b0914.
Player control returned. Normal client, original bridge and daemon
exit 0, one shutdown, EOF, termios restored, guardian ECHILD with no
emergency, deadline or failure. This qualifies this actual Linux
path, not every contention path or Windows.

Separate cold console Load through the real picker returned the
current player prompt, same soul/realm, same 152,049,732 story bytes
and SHA256, unchanged original archive. The external operator fixture
then selected Load again instead of the main-menu exit; subsequent
fixture timeout and exit 143 do not qualify cold-path normal shutdown.
No busy-file error was observed in that cold restoration.

Renewed audit: tentative production config read catches constructor
sharing as default settings before admitted canonical config snapshot.
A held actual config at startup can therefore result in a preflight
refusal despite correct unchanged configured bytes. This is a new
hypothesis, not yet a qualified runtime failure. Test one native
production start with a real independent exact-file hold, no child or
Prepared before release, and original configured child afterward.
No caching: config can change until admission, and the existing
admitted read/recheck must remain authoritative.

The exact native startup test reproduced RED: supported constructor
sharing held, unchanged config, no Prepared/child, but original start
returned PlatformNotSupportedException (portable OwnedTerminal
required) before the 3s holder released. Two existing settled
rollback/unknown controls independently passed. Build 0 errors/89
warnings, category executed 3/3 (2 PASS, 1 causal FAIL), cleanup
complete and no duplicates. Candidate changes only the two ordinary
production preflight call sites to an asynchronous, cancelable
constructor-only sharing wait, with the existing original wait pulse
where applicable. No retry of opened-file reads, parsing, or effect.
Established-owner cached readers and the fresh admitted config
read/revalidation are unchanged. Linux actual and preflight refusal
neighbors are next; Windows native execution remains unqualified.

Actual candidate GREEN: all 3/3 config-recovery Linux cases passed.
The exact physical config constructor remained denied; the original
single start remained pending during the hold, no Prepared/child was
created during it, released unchanged bytes launched the same
configured native child and Running owner, and its original scoped
stop completed. Guardian ECHILD/driver0, zero emergency/failure/deadline.
All seven preflight refusal neighbors passed; 10/10 total executed,
zero skips/duplicates, complete cleanup. Fresh Unit build 0 errors
(72 warnings). These results qualify the bounded startup preflight
correction on Linux only, not all relaunch phases or all contention.
Further source/runtime audit stays open. No raw diagnostics committed.

Renewed race audit after startup correction: the direct current validation
reader still retains its old raw read when a bound session is present.
The production response validator is also used for QTE response fragments.
Test separately the public response validator within a genuine original
remote Main operation (not QTE acceptance): compare two real known
inventory validation outcomes before and after an independently held
exact item file. Do not broaden wait across an owned/ambiguous physical,
browser or worker scope; no cache because this is current validation.
Only if this actual bound independent path loses outcomes under a
physical holder, correct that specific boundary.

Actual bound direct inventory RED reproduced exactly: original validator
baseline had item_bond_level_forbidden_for_non_rare_quality and
equipment_change_missing_auto_unequip; with real independent exact
inventory constructor held, it returned only
equipment_change_unknown_item_reference before release. Original
remote Completed close, untouched Main/file bytes, native Stopped
and endpoint removed; guardian ECHILD, no emergency/deadline/failures.
Fresh build succeeded; one actual case failed.

Candidate permits the existing ordinary direct validated file reader
only for an acquired matching bound independent original remote
Main/generation (in addition to its existing unbound route). The
original Main access remains retained and is freshly rechecked at
retry and completion after an exact sharing wait. Physical/worker/
browser/local-guard or ambiguous scope retains previous behavior;
no new admission, read/effect replay, cache or generic retry.
Actual native and unbound/direct and read-quiescence neighbors needed.

First candidate remains RED on the same actual bound validator:
both expected rules still lost, no wait; exact bound close and both
source images preserved. This is not a passed fix. First record the
suppressed reader exception on the still-held file only after the
original early failed result; the diagnostic cannot turn that result
green. Do not guess which eligibility or fresh-validation cut failed.

The diagnostic exposes the actual suppressed exception at the first
candidate's exact post-sharing predicate, before current.Validate:
the source suggests a stale closed AsyncLocal head because
initial selection skips closed frames. Candidate now
selects and retains the exact first *live* frame (skipping closed
frames only); same object/access/generation is required after a
wait, and an active foreign/unacquired frame never permits borrowing
an earlier grant. Retain the genuine physical-sharing test, original
close and immutable source comparisons. This remains a candidate
until actual native execution passes.

Fresh native bound direct validation GREEN: exact independent
inventory constructor held, original validator waited, both original
rule codes identical to baseline, exact inventory and durable Main
bytes unchanged and original remote Completed close confirmed.
Original Stopped/endpoint removed; guardian ECHILD/driver0,
zero emergency/failure/deadline. Unbound direct controls 2/2 and
prior bound read-quiescence control 1/1 also passed, total 4/4
actual Linux category cases with no duplicates/skips; complete
runner-owned cleanup and fresh Unit build (0 errors). This resolves
that direct bound independent case only. Further recheck required;
no QTE full-run or native Windows claim. Raw evidence stays local.

### 2026-12-24: cumulative live recheck, two separate findings

Remote f7c4b8d8, exact fresh 145 MiB Linux FIFO real console/daemon/
managed bridge. First fresh attempt executed one authored answer,
but the game correctly rejected four output-contract mistakes
(first-person journal, debug timestamp, explicit journal surface
and separate outside-scope reason). Its repair request arrived too
late; closed queue refused the answer without replay. No accepted
turn. This is an authored GM error, NOT evidence of an access race.

Second fresh attempt supplied a corrected independent answer to the
new original request. A real 3.004676s same-inode hold of main.json
caused an actual daemon error in TryRefreshRunningStatus (exact
file in use). The later original relay consumer also failed with an
unresolved daemon request-end close, no retry; first captured
active-close-reply-read TaskCanceledException in Linux FIFO, then
sequence376 original participating caller lost before terminal
close, later fresh helper refusals. Causal relation between the two
errors is not proven. Driver accepted 0 turns, exit1, normal
logical shutdown not qualified; guardian ECHILD, no emergency/
deadline/process cleanup failures. Preserve prior accepted evidence
separately, no blanket success.

Next deterministic native test focuses on the actual guarded
heartbeat, not the already fixed idle observation: retain its
same-root guard, baseline exact status, hold exact original Main
record after canonical lock open and verify one original heartbeat
waits, publishes exact next status, original confirmed close, same
Main bytes. Only source-equivalent internal same-root manager seam
is added for the existing test hook; no new authority or fix yet.
New heartbeat category only; no cache, inputs live and mutate.
Investigate unresolved original close separately after this case.
