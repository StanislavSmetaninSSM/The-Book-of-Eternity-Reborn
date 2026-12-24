# Unified ordinary access contention policy (#1593)

Owner decision 2026-12-24: stop patching individual callers; ordinary
file/command occupancy must wait and retry using one progressively
increasing wait interval. Keep one original operation and never replay
an action whose result is unknown. The game is single-player; this is
availability and consistency, not protection against editing saves.

## Design

A retry policy belongs at the shared acquisition boundary, not at each
validation caller. Centralize recognition of the actual local sharing
failure (Linux .NET errno 11; Windows sharing/lock HRESULT 32/33), and
a per-original-wait progressive schedule (1, 2, 4, 8, 16, 32,
then 60 seconds, retaining 60 thereafter; no exhaustion by a short
arbitrary attempt count for a verified independent holder). Cancel on
explicit caller cancellation or lost original authority. The wait
object holds only its retry number: no cached file data, permission,
session identity, or file handle. Fresh existing path/generation/owner
checks and original progress callbacks execute at the appropriate
retry boundary, not a cached earlier decision.

The common helper provides a sync and async wait, plus an exact
FileStream-constructor entrypoint. Use the latter only where the whole
retry body is a non-effectful open; use the wait entrypoints for
existing typed per-operation lock/probe/CAS deferrals that must unwind
their specific scope first. Ordinary sharing retry is not permission
retry: missing/invalid paths, unrelated IO/ACL failures, failed
post-open reads/writes, unknown commits, and changes of authority
retain their failure and are not reissued. An already submitted
command is never retried; original protocol waits may renew on exact
same-operation progress. Optional idempotent diagnostics that
deliberately defer without a write may preserve that behavior.

Alternatives rejected: generic catch(IOException) around whole
operations could duplicate partially executed effects; huge fixed
timeouts keep the same scattered policy and do not identify whether
the command was ever sent. A universal OS hook cannot know ownership
or operation outcomes. One common acquisition mechanism + explicit
existing state boundaries is the robust route.

## Implementation and evidence plan

1. Establish central `OrdinaryContentionWait` policy under Core,
   with exact sharing classifier and safe FileStream-only open
   variants; unit test progressive capped schedule, real held file
   released after old budget, cancellation and permanent/absent
   errors without repeat. No new package or telemetry.
2. Replace fixed sleep/delay in common ordinary data opens,
   stream opens, diagnostic reads, Main record lock/read and
   guarded heartbeat with one per-original-wait object.
   Preserve existing authority tags and separate physical-scope
   handling. Existing bound and unbound tests plus causal
   guarded heartbeat after canonical lock open are required.
3. Inventory remaining physical file, canonical/lifecycle/Main
   guards, publication journals, save/load, bridge status and
   metadata wait loops. Migrate every eligible independent
   pre-effect wait to the common mechanism, not a per-call
   replacement timeout. Keep deliberate conditional/legacy,
   self-owned and unknown outcomes distinct and document why.
   Reproduce and test at shared boundaries and representative
   real callers, including held-file and command contention.
4. Audit relay/daemon queue pre-dispatch and submitted-command
   progress. Use same backoff for a known no-effect admission
   conflict; while executing, extend only through evidence of
   exact original wait/progress, do not repeat sends. Diagnose
   actual daemon-request-end timeout before changing any limit.
5. Fresh cross-path regression, exact physical contention
   tests, live GM relay with long history, single accepted story
   append/autosave/control/clean shutdown; verify cold Load.
   Native Windows considered independently. Repeat exact owner
   self-audit and continue if new reproducible defects remain.
   Save tested WIP on working branch. No hosted CI, raw diagnostics
   in Git, main merge or issue close until separately authorized.

Performance: no DATA caching is introduced; contention wait backoff
reduces repeated failed opens and authority probes. Fresh
successful acquisition and original effect/close remain unchanged.
No broad lock held across unrelated waits, no retry of the body.

## First bounded checkpoint: Linux common acquisition policy

Actual guarded heartbeat RED independently reproduced exact supported
Main record constructor sharing after canonical lock was opened,
baseline status and Main bytes retained, without waiting. The
implementation fixes this at **GmMainOperationClient.Validate**,
not by a second heartbeat-specific retry: every retained remote
validator uses the tagged final-record constructor, checks original
remote liveness, waits through the common schedule, and uses its
original progress callbacks when present. The real heartbeat then
waited for release and published exact new status, retained exact
Main identity/bytes, original confirmed stop and ECHILD/no emergency.

Fresh official selected Unit runs: 4 policy cases; 1 guarded heartbeat;
1 idle record; 1 bound direct validation; 2 unbound direct; 1 bound
read-quiescence; 7 ordinary file reads; 5 protected reads; 2 save stream
metadata reads; 3 config preflight/recovery; 13 replacement physical
lock/identity/control cases; 2 held-ready FIFO. **42/42 PASS** across
12 selected categories, no duplicates/skips/timeouts, complete owned
cleanup. Unit build zero errors. No full live qualification yet; this
is a working-branch checkpoint, not completion.

Remaining work: unify coordinator/status publication and journal
retry boundaries, audit exact proven rollback versus unknown
publication/legacy bounded paths, align Python relay gate's
cross-language wait with common schedule, then diagnose the separate
live daemon-request-end quiet reply timeout (seq376) and re-run an
actual new long-history turn. No claim of all races fixed.

## Second bounded migration candidate

Use the same per-original progressive wait at six exact coordinator
record/Prepared/Running/Stopping/settled proof boundaries, first
bridge status acquisition, browser intent/cold journal opens and
trusted ordinary before-image acquisition. Keep native held-root
renewal on the original terminal and all existing pre-effect/close
fences. Align the independent Python relay queue gate with the same
1..60 second schedule; cross-language deterministic schedule and
physical close holder >3 seconds/cancellation controls are included.

The common policy also owns reattempt eligibility after an explicit
publisher **RolledBack** outcome. Only exact verified sharing now
ignores the old short attempt count; a Committed/Uncertain outcome
never retries, and other existing legacy transient outcomes retain
their bounded count pending separate audit. This is not a retry of an
unknown effect. All four existing publication loops use the shared
policy and their original live revalidation/decision path. The
remaining old fixed-delay branches are restricted to legacy/ambiguous
non-exact paths, including direct deletion; audit them before changing
semantics. Actual current selected Linux verification is pending.


## Owner refinement 2026-12-24 11:16 local

Owner explicitly changed the retry spacing: start with **one second**
and increase to **one minute**. This supersedes the published first
checkpoint's former 50..1000ms schedule; its 42 passes remain
historical evidence only. Policy is now 1, 2, 4, 8, 16, 32, then
60 seconds indefinitely for a positively classified eligible hold.
Both managed and Python implementations follow the same schedule.
Physical reopen does not occur at progress cadence. Separate existing
original-operation progress/held-terminal watchdog pulses may continue
once per second within a long sleep, with no retry of an open or
command. Explicit cancellation stays responsive.

Established optional status publishing now throttles exact no-write
deferrals using the same schedule and retains only the latest
already-frozen DATA until the next eligible original publication.
A new queued timer or request cannot force another physical attempt
before its interval. Seal/cancellation and original owner checks
remain unchanged. The preexisting readback fixture formerly required
multiple rapid attempts; after a failed scheduling observation
(11/12, no actual attempt counted) it now explicitly queues one
genuine original refresh while held and proves an actual attempt
or retained in-flight operation, bounded attempt count, preserved
same owner and exact eventual fresh publication after release.
The failed checkpoint remains recorded, not a pass.

### Minute-policy checkpoint, fresh Linux

Fresh Unit build: 0 errors. All 16 selected categories eventually
passed; 103 distinct cases, 106 actual executions (105 PASS, 1 FAIL).
The initial stop-CAS release case genuinely timed out waiting for
its first original contention pulse under a physical Main hold;
guardian emergency signals were 2. Unchanged source recheck of all
three stop-CAS cases passed on the same actual Linux FIFO route.
This is a recorded intermittent failure, not proven eliminated.
It remains an open investigation and bars final qualification.

The 12 actual status initial/seal/restart cases all passed with the
new scheduling fixture. The previously failed readback case held the
real original record 6.001362s; exactly **3** established status
publication attempts, preserved same published owner and original
receipt, fresh subsequent status after release, host exit0. Exact
guarded heartbeat, held-ready native watchdog, 20 reusable relay
cases, all 22 Prepared/Running/settled/late CAS neighbors, all 39
selected storage publication/mutation/journal/CAS cases and four
policy cases passed. Total distinct count includes three stop cases
and two held-ready tests; see exact official local category receipts.
No duplicate, skipped or category timeout in completed passing runs.
This is a working branch checkpoint, not a completion declaration.

Remaining shared-command work: isolate intermittent first pulse loss
and daemon request-end quiet timeout, route all original daemon
read/mutation acquisition through common bound access wait and
original progress callbacks (no resend). Test current long delay
policy through actual new live GM turn, not only fixture categories.

### Original daemon exchange reads, 2026-12-24

Two real PowerShell participating exchanges after Ready reproduced failure
while an independently held target file or physical canonical lock stayed
busy for thirteen seconds. Baseline: 0/2, original response unavailable;
neither action was resent. The common canonical acquisition now carries the
existing negotiated original command observer on its lease, shares the
bound read-quiescence acquisition rather than creating a separate retry
policy, and renews the original response while the exact ordinary snapshot
or stream constructor is blocked. Mutating conditional exchanges use the
same original-command observer. The fixed repair-marker probe remains
optional and before-effect. Physical attempts continue to use the 1–60
second policy; a progress frame is not a new physical attempt. No new DATA
cache, authority, command or publication replay is introduced.

Fresh Linux build: zero errors, 89 warnings; the same two tests passed
(2/2). Each retained the original PowerShell context and exact bytes, with
one request transfer and normal close. See the bounded official regression
and subsequent live relay run separately; the historical long-history
daemon-request-end timeout is not yet qualified as eliminated by these
two cases.

Official fresh Linux selection verification: original participating command
sharing 11/11 (including the two new snapshot cases), terminal progress metadata
18/18, genuine bound public sync read-quiescence 1/1. All three selections
complete, zero duplicate IDs, no timeout, owned-tree cleanup complete. This
does not replace the actual live relay and independent shutdown checks.

### Slow diagnostic publisher, 2026-12-24

Fresh long-history run at d38fc77b (145 MiB, actual Linux FIFO) did not
reach GM dispatch: one submitted action, zero accepted, zero relay request
directories, 693.805s timed-out driver. In the Ready request interval,
4,404 status RPC observations had exactly one semantic status (ignoring
the observation timestamp); the phase emitted 2,121 actual successful
status publications and two deferrals. Native guardian completed with
zero emergency signals, but logical shutdown acceptance was not proved.
Excess unchanged diagnostic publication is directly observed; its causal
relationship to the delayed live dispatch needs a fresh live comparison.

A true native steady-Ready fixture delays each actual publisher by 750 ms
only after initial readiness. Baseline failed: eight actual attempts in
8.009s despite unchanged semantic data and owner. Candidate coalesces
unchanged periodic Ready observations even during an in-flight/queued
publication and begins the two-second quiet interval after actual success.
Explicit and changed snapshots, first readiness, and confirmed no-write
deferrals keep their existing semantics. The optional established writer
uses one exact pre-effect physical try per outer shared progressive wait;
its refused acquisition unwinds. No stored authority or live data cache.
Fresh native normal/slow tests passed 2/2: three attempts in 8.003s and two
attempts in 8.012s respectively, unchanged owner and semantic DATA, fresh
timestamps, and each native guardian retired with zero emergency signals.

The adjacent prewrite category initially exposed a second error: a
sharing-shaped exception intentionally raised after actual member
publication caused an indefinite retry even though it was not a file
constructor failure. Isolated baseline exceeded a 20-second inactivity
bound. Exact publication opens now carry constructor provenance; rollback
alone and an equal HRESULT cannot establish file occupancy. The common
policy waits indefinitely only on a tagged constructor conflict and
verified rollback; existing non-sharing legacy bounded handling remains
separate. Ordinary image/journal opens use the same tagged boundary and
image wait intervals use the common policy. The injected post-member
exception now returns after one rollback (0.328s in the first revised
selection), with unchanged bytes; the held diagnostic lock probes exactly
once and succeeds in a fresh acquisition after release.

The long Load-status control holds 15.6s (past its old limit); with 1,2,4,
8,16-second steps the next physical probe is about 31s. Its original
fixture's 25-second cancellation and 5-second postrelease deadline were
incompatible with that schedule. Only the fixture deadlines were adjusted
to 45s/20s. It preserves the same hold and exact invalid endpoint refusal.

Final targeted Linux selections for this candidate: policy 4/4, prewrite
26/26, actual steady normal/slow 2/2, ordinary mutation sharing 14/14,
journal target sharing 5/5, original command sharing 11/11. All selected
cases completed, no duplicates or timeout, owned-tree cleanup complete.
This qualifies the bounded cases, not all access routes or a successful
fresh live turn, which must be checked separately.

### Dedicated GM helper original wait, 2026-12-24

Live 145 MiB FIFO turn at 642f7165 reached actual dispatch 14.015s after
the original request (previous phase never dispatched). A newly authored
response was published once but the original initialized helper lost its
reply during admission, so execution failed and no turn was accepted.
No replay; native guardian ECHILD with zero emergency signals, logical
shutdown not qualified. Three actual PowerShell controls reproduced
admission failure for the independently held canonical lock/config and
a read-target command timeout after the original 10-second quiet interval.

The dedicated role now negotiates the same original wait frames and
common acquisition observer rather than inventing another retry policy.
Pre-admission generation observation is shared with cold Load and remains
unadmitted; the exact selected generation is bound/revalidated. Init
and commands use original pending-input ownership and exact sequence
progress; EOF or pipelining is not sharing. The held helper lease carries
only the current request's observer, and close uses the existing original
read-only finalization wait, without repeating any command or grant.
Physical retry intervals and typed rollback/uncertainty rules stay
unchanged. No new provider, authority or cached DATA.

Fresh Linux real dedicated Init-generation, Init-canonical, Init-config,
read-target and write-target checks passed 5/5 with independent 13s holds,
one original body, exact generation and expected bytes. Existing native
current-role regression uncovered two fixture-only limits: its neutral
terminal expired before the third original running-owner helper (actual
server OriginalRootExitRefusal), and 12s was insufficient to join eight
or more case-baseline helper processes. Extended only those fixture
lifetime/aggregate budgets, retaining all assertions. They passed on
repeat. The new genuine remote-owner held admission completed with
original owner retired, unchanged bytes during the hold and actual
publication only after release. Its first scenario succeeded but the
test's strict >=13s clock assertion missed by 2.2ms. The fixture now
enforces the monotonic hold; the exact test passed on repeat. Native
guardian exit0/ECHILD/no emergency for the successful held scenario.

Regression: 17/18 current-role cases passed in the final complete selection;
the eighteenth genuine held-owner scenario passed in its targeted
monotonic-fixture recheck (13.0028825s, same production bytes). Nine
admission-causal cases, one separate role/close neighbor, five dedicated
sharing cases and eleven original participating-command cases all passed
their official selections, no duplicates/timeouts and owned-tree cleanup.
This is 44 distinct successful cases; the earlier failed executions and
fixture limitations remain documented. Fresh live acceptance is pending.

### General periodic status cadence, 2026-12-24

Fresh actual 145 MiB FIFO turn at 6e45b730 reached the relay; a new
response was published exactly once. The helper no longer returned its
previous quiet-timeout error, but no execution/acceptance result arrived
before the 686.498s fixture timeout. In the working OperatorNotReady phase
5,120 status RPC snapshots differed only by timestamp; the phase emitted
2,486 actual successful status publications and 18 deferrals. Native
guardian ended without emergency signals; logical shutdown and game
acceptance are not qualified. Earlier coalescence covered Ready alone.

Actual native RED with manual takeover and 750ms publisher: stable
OperatorNotReady and original owner, 10 attempts/8.012s, baseline failed.
Apply the identical semantic coalescence and actual-success quiet interval
to every established periodic status, not a state-specific list. Explicit,
changed, first and deferred publication routes retain their prior behavior.
Official native cadence 3/3: normal Ready 3/8.003s, slow Ready 2/8.011s,
slow OperatorNotReady 2/8.004s; unchanged semantic status, original owner,
fresh timestamps and complete guardian retirement.

Adjacent initial/held/seal cases 11/12 in the first selection and the
remaining exact restart-load-readback case passed in targeted recheck.
Its actual held case had succeeded with no fresh status attempt and the
original operation already in flight. The test oracle is aligned with
the existing fixture: 0..5 fresh attempts, at least one or the original
in-flight operation, exact physical Main hold, unchanged owner/receipt
and successful new publication after release. No production behavior
changed for that fixture correction. Original stop CAS selection 2/3:
release and cancellation passed; legacy stop still intermittently fails
the fixture's demand for a separately openable canonical scope while Main
is held (actual native reap required emergency1 in that run). This is
not marked resolved. It requires causal separation of simultaneous status
publication and stop acquisition before any claim of complete closure.
Fresh live and remaining race audit are pending.

### Fresh live acceptance and isolated stop overlap, 2026-12-24

At 3e9f4232 the fresh original Linux FIFO relay processed one real player
action and one newly authored GM packet (execution exit0, child and IO
joined); the client accepted exactly one turn. The exact original Main
record was independently held 3.00146s. All 152,048,332 original history
bytes are an unchanged prefix; exactly one 1,312-byte row was appended,
152,049,644 bytes total. Autosave story digest matches the live story
(fa3ea35b468404c978c3bad5821dcbdd8398c7223dac93f7a5b1aad78ec0a3eb).
Player control returned, client/bridge/daemon each exited0, one scoped
shutdown with cleanupComplete and no retained authority; native guardian
ECHILD with zero emergency signals and zero failures. Live elapsed
464.814s. This is a 145 MiB Linux console live test, not Windows/browser
or 1 GiB live qualification.

A separate cold root containing only the byte-identical autosave
(archive SHA256 686570aaeee0b724d6ecbeaa88e508abba53d1cd8ed2d05239dc2c5b99832192)
loaded through the real ANSI console menu, restored every story byte,
soul/realm and current player prompt; the original archive was unchanged.
Two earlier fixture menu/terminal capability attempts did not load.
The successful cold Load was verified before its later fixture keyboard
error, so cold normal exit is not claimed; the original live phase's
normal shutdown above is independently verified.

The intermittent stop fixture was split by the actual acquisition order.
The first three cases gate a serial original status refresh before it
acquires canonical authority, after a previous genuine status published.
They exercise exact Main hold, progress-capable/legacy/cancelled stop and
separate physical canonical release. The new overlap case instead gates
the genuine status writer inside its actual canonical lease, holds the
exact original Main record independently, sends one original stop and
proves it waits for the status writer; the fixture then releases Main
without asking its holder to acquire canonical in reverse order. All four
stops passed (actual overlap b33342cca4c142fe991ddc6ad398de4a):
original owner, preserved original bytes before release, single exact
Stopping/Stopped sequence and complete native cleanup. Settled-stop
release/abandoned-peer 2/2 also passed. No production change in this
separation; previous intermittent failed executions remain recorded.
The controlled result demonstrates both ownership orders, not a claim
about every possible Windows or untested filesystem route.

### Default trusted-local settings reads, 2026-12-24

Independent exclusive config.json holders demonstrated two old failures:
ordinary bootstrap and the owned settings snapshot completed/faulted before
3.6 seconds of actual sharing contention ended. The ordinary trusted-local
byte reader now defaults to the shared exact-constructor wait (1, 2, 4, 8,
16, 32, 60 seconds, then 60), under its existing non-worker,
non-browser-original admission. Explicit caller policy and the optional
status probe are unchanged. An untagged numeric failure on that exact-wait
route is not automatically mistaken for an occupied constructor. Fresh
path/lease checks and original config bytes/generation remain required.

Both exact held-config cases passed after the change. Full owning build:
0 errors, 89 warnings. Official NoBuild three-category run: 41/41 (9
ordinary sharing, 13 console settings, 19 prepared browser settings),
zero skips/duplicates, complete owned cleanup, wall 107.680s. This is
Linux unit/controlled process evidence; the 145 MiB actual relay turn
and cold Load above describe the preceding production revision, not a
new run on this settings change. No hosted CI or Windows claim.

### Enumerated JSON integrity reads, 2026-12-24

The ordinary full-validation scan bypassed FileSystemManager and called
File.ReadAllTextAsync on each enumerated JSON file. Two independent
exclusive holders (malformed game_state and lore JSON) reproduced an
early failed scan while the actual name remained held for 3.6 seconds.
The common fresh direct-text operation now uses the shared exact
FileStream-constructor wait, checks the exact original invocation and
resolved scope/name, retains the original BOM/FileShare.Read decoding
contract and opens once per actual attempt. No source-data cache,
whole-file byte copy, new lease acquisition, fabricated absence or
retry of a completed decode/validation is introduced.

Both hold/release cases now preserve identical validation issue path
and code, original bytes and original scan. Owning build: 0 errors,
89 warnings. The first neighboring phase suite exposed a preexisting
unrelated missing storage_access fixture: the same alias-only test
failed with the previously live-qualified client assembly (SHA256
75e32cb8cf3ae1602a57b83762c07751bf7b38dce6bfefa65f6f77a5b849f75d).
It specifically excludes JsonIntegrity. Its fixture now supplies the
required explicit empty effective-access root for its empty storage
list; no domain validation or original phase selection is weakened.
Rebuild: 0 errors, 45 warnings. Official NoBuild phase and pending
snapshot contracts: 71/71 (35+36), no skips/duplicates/timeouts, complete
owned cleanup, 83.202s. Linux controlled evidence only; fresh actual
relay read/acceptance remains separate.

### Fresh actual relay on settings and JSON-integrity changes, 2026-12-24

At production 60d0a4c8, the first fresh run v12 submitted one actual GM
response but its original consumer did not finish before the unchanged
work limit; no output, execution receipt, accepted row or ordinary
logical stop was established. Driver elapsed 680.43s, native guardian
ECHILD, emergency0/failures0. The late read-record refusal occurred as
the original Main was Stopping; this alone does not prove the cause of
the earlier consumer delay. No response was replayed.

A fresh isolated v13 on the identical build kept the same original
ownership, long-history/acceptance/cleanup oracles and guardian limits.
Only fixture observation was reduced to a status RPC at most once per
second, with a fresh existing diagnostic nonce and read-only sample of
the owned consumer process tree every 15 seconds. Helper children
advanced across the same one original PowerShell response; no repeating
command was submitted. The previous observation loop recorded ~815
status RPCs/min after second 150; the fresh loop ~51/min through second
324. Two fresh runs do not isolate a sole cause of v12.

v13 accepted exactly one newly authored GM response via the genuine
Linux FIFO/native-lineage relay. Queue request-1-e9b5be71cc9a4371a8e0a2bbb2fab30c,
one execution exited0 with child and IO joined. Independent Main
holder held the same inode 3.002179s. All 152,048,332 prior synthetic
history bytes remained an exact prefix (SHA256
5a8afc81142c0ed75851d1f4e1d5a6bac2a90b7e04be49516328567e7a00d618);
one 1,283-byte story row appended, total 152,049,615 bytes, SHA256
a8f9a88c63bcff126e77fb31288e1ff3aa88f442daecd65e68dc550cf1985920.
Autosave's history member independently matches this entire file.
Player control returned, one original shutdown confirmed
stopped-within-scope with cleanupComplete and no retained authority.
Client/bridge/daemon all exit0 with EOF/terminal restored; daemon one
turn, zero errors; guardian ECHILD, no emergency signals, failures or
deadline. Live elapsed 462.619s. This qualifies the actual Linux
console live path at this revision with 145 MiB prior synthetic history;
the previous separate cold Load remains at 3e9f4232, and no new
Windows/browser or whole-feature result is asserted. Raw logs are not
committed.

### Shared raw text consumers, 2026-12-24

Real independent exclusive holders reproduced three early failures:
user preset manifest and dossier reads silently omitted the known
Guardian, and Mortal wound persisted-request recovery returned before
the held source became available. Hold was 3.6 seconds, validated by
an actual competing FileStream failure. The direct text entrypoints
now share the same synchronous/asynchronous exact-constructor wait;
FileShare.Read and BOM-aware decoding remain unchanged, and completed
reads/callbacks/domain decisions are not repeated. The existing
enumerated integrity reader delegates to it with its exact path/owner
checks. The two preset readers, validation's preset manifest lookup,
and external backup text fallback use the common ordinary direct
reader; the wound reader retains the original accepted-state lease
and coordinates and checks the exact path/authority around the open.
No new cache, publication, state rule, or cross-owner recovery.

Both preset sources still produce the same descriptor and text after
release; wound recovery still rejects the genuine original
procedure-authority mismatch, instead of misclassifying contention as
a malformed recovery, with no altered source bytes or accepted claims.
Initial baseline 3/3 FAIL after a test-only nested type correction;
candidate selected integration 6/6 PASS, owning build 0 errors,
168 warnings. Rebuilt unit assembly 0 errors, 45 warnings. Official
three-category run 52/52 (8 direct text, 9 ordinary read/stream, 35
phase selection), 0 skips/duplicates/timeouts and complete owned
cleanup, wall 154.182s. Added dedicated catalog/explicit selection,
no hosted CI or default selection mutation. This qualifies the
changed Linux readers and exact wound/preset controls, not native
Windows, arbitrary external write retries, or whole-feature acceptance.
The previous actual v13 was before this consolidation; fresh live
verification is separate.

### Bounded shipped live-fixture observation, 2026-12-24

The tracked one-turn test fixture also had a provider status RPC on
every fast loop pass, and parsed the entire existing story on every
observation. The actual v13 custom fixture already used a bounded
status cadence and suffix-only observation. The shipped fixture now
uses one-second status requests with immediate current-terminal/error
observations retained; its story candidate probe first checks size,
seeks only to the original byte extent when the file grows, and does
not equate a partial row or observed rename with acceptance. The
original exact final prefix/row proof and existing time/ownership
bounds remain unchanged. No production game, relay or file access
policy changed in this fixture-only checkpoint.

Inert execution of the actual observer code: five status RPCs for 500
simulated fast passes; unchanged 145 MiB extent opens zero times, an
appended row reads only that row, partial and disappeared sources do
not qualify. Existing receipt/close check and all 11 phase contract
checks passed. Corrected the older inert current-wait AST boundary
(the old baseline reproduced a NameError before any provider wait);
client error and process exit detected at 0.1s, stale client output
does not qualify before the original fake deadline. Old pinned raw
trace archives are absent from the checkout and were not retrieved or
reconstructed; separately tested the actual updated acceptance AST
against the local genuine v13 accepted row/current terminal trace:
exact positive, wrong action, missing prompt, retained request and
foreign delivery checks all passed. That is evidence against the
current trace, not a claim that the old missing-archive tests ran.

### Actual final common-reader live, cold Load, and explicit fixture ordering

At production e9fb672d (fixture-only descendant 6926e726), a fresh
145 MiB console run v14 used the same compiled client in the app,
bridge and unit output (SHA256
bc2f75249746a6ef14f6b2d95f774852f07cb6fe25d6a80c56daa052a06fc10b).
One newly authored actual GM response through the existing Linux
FIFO/native-lineage relay executed once, exit0, child/IO joined.
One accepted turn; exact independent original Main hold 3.007740s
on the same inode. Prior 152,048,332 history bytes remained identical
(prefix SHA256 e884835c162cc96fd72f5e3982161b641e09e8cb2f229d95f085a29205157fe9);
one 1,187-byte row appended, total 152,049,519 bytes (SHA256
44a6882926d809a6d3ede41358de38e4a2793a8802d2b79616f774d6413b3e10).
Autosave member and whole history matched. Player control returned;
one original stop, stopped-within-scope, complete cleanup/no retained
authority; client/bridge/daemon exit0 EOF/terminal restored and native
guardian ECHILD, no emergency signals/failures/deadline. Live elapsed
566.101s. A separate isolated actual ANSI cold Load selected the sole
byte-identical autosave (SHA256
fab77c495ca776dbb5761c4f482a3a15eb7114f746ef386dfec6064da243a865).
At 34.176s the current player prompt returned with exact soul, realm
and all 152,049,519 story bytes; archive unchanged. No further player
action was sent. Controlled fixture stop exited143, terminal restored
and guardian ECHILD/emergency0/failures0; exact story/archive still
unchanged after stop. Cold restoration is not a claim of a normal
cold menu exit; the actual v14 live normal stop was independently proved.

The final ordinary selection initially completed 31 of 109 planned
cases (30 PASS, 1 FAIL, clean runner ownership). The sole failed
held-ready DATA provenance assertion was an actual test ordering race:
first callback 07:41:35.9991512, original deferred RestoreRefused at
07:41:36.0020215, and the second real queued status was only updated
at 07:41:36.0797991. Cancellation ClosedObserved and original full
stop passed; the asserted KeepNewer was not causally available yet.
The fixture now holds the first dequeued immutable callback until the
second distinct real queue acknowledges newer DATA, and releases the
test gate on all exits. The oracle requires the exact original queued
timestamp and newer DATA before decision, not simply any deferral.
No production/runtime policy change. Fixture-only support and unit
builds 0 errors, 25 and 45 warnings respectively; isolated official
recheck 2/2, no skips/duplicates, complete owned cleanup, wall 74.799s.
Actual f92004383f174c9696faa9fa6fab81e8 first snapshot updated
07:47:06.8948509, newer 07:47:06.9911444, KeepNewer decision
07:47:07.0058559; same original actual cancellation/stop proved.
Remaining selection descriptors are a separate final recheck. Neither
failure nor successful fixture correction is an unqualified Windows
or whole-engine guarantee.

### Final repeated contention audit on the current Linux build, 2026-12-24

The requested repeat check was performed after the latest actual
v14 acceptance and cold Load. Production remains e9fb672d; later commits
only changed test observation/causal synchronization and evidence.
The official ordinary selection's 109 distinct cases are covered by
the first four completed groups (29), corrected deterministic held-ready
fixture (2), and the eleven remaining descriptors (78/78, wall 687.013s).
The first failed fixture iteration remains recorded and was not silently
counted as a pass. Additional dedicated read/data/policy group:
58/58, 10 descriptors, wall 361.992s. Dedicated native group: 63/63,
14 descriptors, wall 797.005s. The latter includes actual steady status,
original daemon/helper admissions, selected pending request route, dedicated
and original command progress, prepared/running/late metadata CAS, first
and settled original stop, and bound reads. All completed groups report
complete owned-tree cleanup, zero skips/duplicates/timeouts.

Independent aggregation of current-build TRX UnitTestResult IDs,
substituting the corrected 2-case held-ready descriptor for its original
failed descriptor (not adding both), gives **230 distinct PASS / 0
remaining failed / 0 duplicate IDs**: 29 + 2 + 78 + 58 + 63. Tests are
case evidence, not 230 independent bug discoveries or one unbroken
all-green runner invocation. Actual live v14 and exact cold Load are
independent real local process evidence as above.

Final source sweep found no additional ordinary current game-state
raw text constructor bypass eligible for the shared wait. Sync/async
ordinary reads, retained exact command/owner and canonical acquisition,
protected supported leaf reads, journal staging/rollback-confirmed
publication, Load/Save/clear, active relay status and legitimate stop
progress have distinct existing ownership fences and shared delays
1, 2, 4, 8, 16, 32, 60s, then 60s. Waiting only replaces confirmed eligible
physical sharing; unknown/committed commands are not replayed, and
original keepalive is not a new physical open. Raw immutable packaged
metadata, private extraction staging, OS identity/fixture files,
optional cosmetic summaries and external output export are not
ordinary mutable current-state contention. Ambiguous inherited/borrowed
scopes and long-lived process-owner exclusion must not become
indefinite self-waits; legacy/unsupported physical Windows mutation
routes remain separately bounded or fail closed. Native Windows
competing-handle execution was not run here. No global mathematical
guarantee, no hosted CI, no additional browser/1 GiB qualification,
no main merge or issue closure. Within the tested supported Linux
contours, this final repeat found no new genuine occupied-file/command
failure requiring a further correction.
