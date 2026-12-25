# #1595 Original relay pre-Ready progress under overlapping contention

Base 981b5f1440026b91b1f04ce334d7c9b4a015caeb (includes the #1594 live
turn-2 evidence, not merged). Real Linux FIFO M4 and M5 responses encountered
multi-minute helper admission delays; reducing external status observation
to 60 s did not eliminate the delay. Neither observer starvation nor a
specific internal acquisition site is yet proved.

M5 actual subsequent turn3: exact file main.json occupied for 9.002 seconds,
same inode, original owner. Last real current-generation-wait progress at
14:06:32.528 UTC. PowerShell reply-timeout at 14:06:42.549, original
cancellation once at 42.671, cleanup deadline 51.648, explicit helper kill
exit137 at 51.742 (not an inferred OOM), original bridge lost close-read.
New Main operation refused and daemon exited. No GM delivery for turn3;
accepted turn2 story/journal exact. Normal teardown and full rollback are
unqualified. Distinguish this concrete Ready cancellation from the broader
latency question.

## Bounded reproduction-first work

- Reuse the native Linux FIFO held-Ready success path and real PowerShell
  consumer, one actual original owner, no game/provider replay. Add a separate
  selected case: canonical holder established before helper, wait until actual
  pre-Ready current-generation-wait, then hold exact original Main record
  while releasing the canonical-holder continuation. Preserve original bytes
  and require waiting past 10 seconds, one body/append and original close
  after release, no reply-timeout or uncertain replay. Capture actual progress
  and exact terminal identities with the existing raw diagnostic mechanism.
- Compare original single-holder successes and EOF/malformed/legacy controls.
  If overlap passes, it is evidence against this exact hypothesis; do not
  present a RED or modify production to fit the live symptom. Isolate remaining
  transition/scope gap with actual boundary observations before changing code.
- Retain 1→60 s access backoff, no blanket timeout extension, no second grant
  or replay following uncertain effects, no authority or state-cache bypass.
  Separate physical wait cadence from progress DATA. If fixing the confirmed
  cause, rerun identical RED→GREEN plus impacted controls and real two warm
  turns from exact saved turn2, with a second-turn contention injection,
  original shutdown, final cold Load and exact history.
- Performance: reuse maintained scenario setup and official owning builds, not
  mutable state across test leaves. Fresh lock/record/identity observations are
  needed to prove the exact race; no cached authority or claimed speedup.
  Record durations and named phase evidence, without raw logs in Git.

Current state: SOURCE diagnostic test preparation only, no production changes;
no automated execution yet. No hosted CI, merge, or issue closure.

Fresh owning unit build 8m45.73s (89 existing warnings, zero errors). First
official runner stopped at metadata validation before discovery/execution
because new related-category entry was a string rather than the documented
object. Corrected only that catalog entry; no production or test-body change.
This preparation refusal is not a test RED. Actual test is still unrun.

## Overlap diagnostic outcome (baseline)

Official selected run on unchanged production and test WIP 40f713e1
with catalog correction 49e6b09c: **1/1 PASS**, one planned/executed, no skips,
duplicates or timeout; runner 68.254 s, test 28 s, cleanup complete.
Actual native FIFO scenario: exact original Main record held 13.0066 s,
canonical-holder continuation released after 2 s, 13 observed progress
frames during the initial hold, body append once and original close
confirmed, original holder close confirmed, native guardian driver exit0,
ECHILD true, zero emergency/failure/deadline. No PowerShell reply-timeout.
This rejects the simple overlap-only hypothesis; it does not prove that the
live transition was safe or identify the cause of the six-minute latency.
No production fix has been made. Next diagnostic should instrument the
actual original helper's current-generation bootstrap/validation/recovery
boundary across Ready without introducing a fake wait or extending the
production reply bound. Retain the successful overlap case as a control.

Instrumentation-only candidate: existing DEBUG/opt-in original-operation
nonce and stderr markers identify actual pre-Ready phase entry/return, the
physical acquisition, recovery boundaries, original generation read/release,
and bound callback/Ready. No protocol frame, retry, timeout, cache, lock or
ownership behavior is altered; no per-attempt noise. The already successful
overlap control additionally asserts ordered markers from the same
original managed process/nonce and retains the actual body/close proof.
Fresh build, real marker control and next retained-world diagnostic are UNRUN.

Instrumented owning unit build 10m15.76s, zero errors, 91 warnings (two new
test analyzer warnings subsequently corrected). Runner reported 0/1 due only
to the new exact wall-time assertion: actual holder duration 12.9982908 s
rather than nominal 13.000, still above the 10 s contract. Real native
scenario nevertheless completed successfully with 13 progress frames,
exact original body and close, both holder and original operation joined,
guardian exit0/ECHILD/zero emergency or deadline. Review of the original
stderr independently confirmed every named marker in correct order from
one PID/nonce up through actual Ready. The same debug channel also records
later real command physical acquisitions; those are not part of the one
pre-Ready prefix. Corrected the test oracle only (12.5 s lower bound beyond
10 s, prefix through original Ready, predicate overloads). Fresh test
assembly/official rerun still required; no claimed official GREEN for
this instrumented checkpoint. The actual phase diagnostic can be used
in a retained-world run, since the runtime behavior and original marker
trace were observed, with the separate official oracle outcome preserved.

## Real continuous multi-turn qualification: M6 PASS (2026-12-24)

Instrumented DEBUG client built from 9d563e7b, SHA256
`11bd9664501918af6e1f15be513393b5fa81deca7d925ccd3c61de25493c47f9`,
identical in original client and bridge. The optional diagnostic nonce was
not enabled for this actual run: **no phase-trace evidence is claimed**.
All 479 runtime and eight relay package pins verified (six fresh managed
DLL/PDB files; other runtime and all relay pins unchanged).
This is an ordinary no-trace-overhead Linux FIFO control, not a causal
repair of M5's observed intermittent admission failure.

Actual sole turn2 autosave cold Loaded via ordinary console picker at
22.054 s; exact 2,011-byte story and three-entry journal, source archive
unchanged, player control, no gameplay input after restore. Controlled
disposable-cold-client stop (not a normal cold menu exit).

Within **one new original Main/bridge/daemon/client lifetime**, three
genuine GM relay actions were accepted (no repair): turns 3, 4 and 5,
three distinct request IDs, each actual response executed exactly once
with child exit 0 and IO drained, player control after each.
An exact same-inode original Main-file hold of 9.0014 s preceded turn 4;
the request still reached the actual GM relay, was answered and accepted.
Elapsed fixture times at acceptance: 601.589 s / 968.858 s / 1244.376 s.
No claim of low latency from those bounds. Each new autosave contains
exactly one new story row with the complete preceding prefix bytes
unchanged; journal prior canonical entries unchanged apart from already
permitted empty defaults, exactly one distinctive new thought per turn.
All four archived progression markers advance 2→3→4→5 exactly once;
unrequested Shining ordinals remain 0. No mechanic/resource mutation
was introduced by the neutral Guardian conversation.

Final actual autosave SHA256
`e2236b531d225e8392e5a3b85d347defa288bdbe806bd7193e7f3a107b534c57`.
Story 5,384 bytes, five rows [1,2,3,4,5], SHA256
`0d6874ed380beef93b4850dfe2cee781a4bec3b2b600e212abe469bba2778332`.
Guardian journal six entries, SHA256
`356b14b4a5806e117395be8df329dde0395379601a4ce400e27bf04110aabb30`.
The original turn2 archive hash remains
`bb0398fd012d83520f57774a6a9447b0818253589a3373cab03e34909c57f5fe`.

Whole live runner Success=true, 3/3 accepted/3 player actions,
1252.761 s overall. Original single stop, stopped-within-scope and
OwnedScopeEmpty with no retained authority; client/bridge/daemon exit0,
EOF/restored terminal modes, relay original close acknowledged, RPC helper
exit0 + both EOF, guardian ECHILD driver0, reaped2, zero emergency/failure/
deadline. No repeated submission or file/command access error observed in
this run. Final ordinary cold Load of exact turn5 archive independently
returned player prompt; archive, story and journal SHA256 exact; no new
game action or pending request, soul/realm preserved, controlled cold
fixture stop after exact prompt, terminal restored, native guardian
driver0/ECHILD/zero emergency/failure/deadline. Normal shutdown qualified
for the warm three-turn lifetime, not the deliberate cold fixture stop.

The requested real multi-turn check has passed. #1595 remains open:
prior M5's confirmed intermittent PowerShell original Ready quiet-bound
failure (and long admitted-helper delays) is not explained by this
successful repeat, and there is no production behavior change for it.
Native Windows and other game contours were not run here. The corrected
instrumented focused test oracle is being rebuilt separately; its prior
official timing-only refusal is retained above. Raw diagnostics stay local,
no hosted CI, merge or issue closure.

Corrected instrumentation-only overlap oracle: fresh test-only owning
assembly rebuild 3m06.13s, 45 existing warnings, zero errors; owning
client and test-support client SHA256 unchanged from M6. Official selected
category PASS 1/1, exact single case/descriptor, no skip, duplicate, or
timeout, owned cleanup complete; runner 68.532 s, test 29 s. Actual native
scenario measured 12.99896 s overlapping Main hold, 13 progress frames,
original body append once, original holder and helper close confirmed,
guardian ECHILD/driver0/no emergency/failure/deadline. Real ordered
pre-Ready marker prefix assertion passed under one PID/nonce. This validates
the diagnostic control, not a causal production repair.

Next diagnostic (M7): fresh disposable actual cold Load of the unchanged
same turn2 source archive, same 479 runtime/eight relay pins as successful
M6 and equivalent two live neutral actions (second exact Main hold).
Enable the original DEBUG nonce explicitly and prove that original managed
markers actually arrive. Aim to distinguish pre-physical acquisition,
recovery, generation-read/release or bound-Ready gap if the intermittent
failure recurs. Keep actual production waiting rules, external observer
cadence, owner fences and command counts unchanged. Do not retry an original
uncertain request, and do not infer a cause solely from another PASS. No
third optional action needed for the narrowly matched two-turn diagnostic.

## Matched diagnostic-on repeat (M7): PASS, no recurrence

Fresh actual cold Load from the same immutable turn2 source archive, same
instrumented 479 runtime/eight relay pins, new owner, equivalent first two
real neutral GM actions and second same-inode Main hold 9.00143 s. Explicit
original DEBUG nonce verified in actual PowerShell and bridge DATA. No
additional live status observer or timeout change relative to M6.
Both fresh turn3/4 requests executed once, child exit0/IO drained, no
repairs, accepted at elapsed471.156/763.365 s from fixture start; the
exact original Main record hold did not break delivery or acceptance.
Two actions, two accepted, verified original single stop; whole runner
772.072 s, success true, all client/bridge/daemon exit0/EOF/restored
terminal, original Stopped, guardian driver0 ECHILD zero failures/emergency/
deadline, daemon two turns zero errors. Actual trace contains matching
nonce, healthy PS progress observations, no reply-timeout or original
operation failure. No failure-specific new inner diagnostic was produced.

Original archive2 unchanged. Each new autosave has one new story row,
complete preceding exact prefix, one unique journal entry without prior
meaningful edit, progression 2→3→4. Final M7 actual turn4 archive SHA256
`b75fe8fd905cf311e3b3c732feaf9d00d52909a7cab7d6dcde0cf3255dc97144`,
story 4,138 bytes SHA256
`ba3183c0bd5f2bbb8b5d68b007bc874027660f56ba574236dbf937f30d80d0cf`,
journal five entries SHA256
`27a9f0911552b6d7483753c473e6de98ad8f9c0358dbf8ff52fd38a1f615cc89`.
Separate final cold Load selected exact turn4 archive in the normal
console picker, matched archive/story/journal, returned player control,
no pending/new gameplay action; controlled disposable cold fixture stop
(client143, guardian driver0/ECHILD/zero failures/emergency/deadline).

M6 and M7 thus provide three and two genuine consecutive warm accepted
turns, respectively, in two distinct successful sessions from the same source
archive, each including independent original record
contention and exact persistence/cleanup. Do not equate this with the
single earlier M5 failure being fixed or attribute it to diagnostic
overhead: both trace-off and trace-on controls now succeeded, so the
earlier missing Ready progress remains unisolated. No production behavior
change, no blanket ownership/timeout relaxation, no broader claim. Stop
repeating this matched live setup without a new causal hypothesis; inspect
the actual original Ready wait and recovery boundaries against the prior
failure with focused source/tests. No hosted CI, merge, or issue closure.

Neighbor controls on unchanged instrumented production and corrected
owning test assembly: official bounded runner selected three categories,
16/16 PASS (three current-generation Ready success/EOF/premature cases,
two legacy held-Ready/FIFO cancellation cases, eleven original-command
sharing/EOF/abort/observer cases). All 3 descriptors and 16 planned cases
completed; no skips, duplicate IDs, timeout or incomplete owned cleanup.
Runner 295.482 s. The initial PowerShell -File list syntax was refused
before any work; corrected the invocation to a PowerShell string array
without any source/test changes. This checks neighboring diagnostic-only
instrumentation regressions and retains existing no-replay/authority
boundaries. It is not a new causal fix or all-races qualification.

## Production-only known-worker ledger hypothesis (independent source review)

The passing neutral Main overlap lacks a real retained worker ledger; actual
Linux production Main requires a durable quiescent worker ledger.
`MainAdmission.AcquireAsync` assigns the negotiated record-wait observer
only for the remote path with `!knownWorkers`. A pre-Ready callback first
validates that original Main; the exact tagged sharing catch in
`GmMainOperationClient.Validate` may therefore back off with no progress
when the real production worker ledger exists. The fresh worker quiescence
check remains mandatory, not a reason to grant on cached observation.
This is source evidence and a plausible M5-compatible boundary, **not an
M5 runtime cause proof**.

New narrowly routed production fixture uses the ordinary shipped production
BridgeHost/supervisor, actual FIFO and actually initialized/observed
Quiescent ledger, no fabricated worker inventory. Reuse the held-Ready
overlap and actual PowerShell consumer from the neutral control; independent
Main record holder after witnessed sequence-0 progress, wake/release
canonical-holder continuation; exact unchanged physical record for nominal
13 s and require the helper's exact original remote busy validator
observation, progress, one body/append/original close, exact untouched
quiescent ledger, actual original stop. RED requires evidence of the original
Ready timeout/cancellation (no append, no replay), not a preparation failure
or a synthetic error. DEBUG-only marker on the first *actual tagged* busy
Main record validator reports if the negotiated observer is present, joining
the actual original Active grant; no per-attempt noise or production
wait/protocol/authority change until causal RED. Test-only longer guardian
budget, no production timeout changes.

Production source remains behaviorally unchanged; new diagnostic marker and
test source, catalog and exact selection are WIP unbuilt/unrun. Preserve
original worker inventory freshness even during any future narrowly scoped
progress fix. No raw diagnostics, hosted CI, merge or issue closure.

First production-only baseline reached actual FIFO and genuine quiescent
ledger sequence1/epochHighWater0/zero entries. Same-inode Running Main
held 13.003753s; original helper sequence0 current-generation-wait
15:49:24.636, 10.129s later actual reply-timeout, one original
readiness-cancel-sent, no body file. **Important fixture defect:** the
desired-success assertion on fewer than two progress frames fired before
the original cancellation could drain after release; fixture then killed
its PowerShell child during finally, so complete original managed helper
busy diagnostic/close was not collected and guardian required three
emergency signals. A busy-no-observer marker in the guardian belongs to
the separate holder's driver process, not the original PowerShell-managed
helper. This reproduces the production timeout symptom but is not yet a
complete joined causal RED or proof of M5's exact trigger. Corrected
the fixture only: let original queued cancellation and owned diagnostics
drain after release before success assertions; on positive path constrain
the busy-with-observer trace to original managed PID/nonce/pin before
`helper-ready-written`, as independently reviewed. No production behavior
changes. Fresh test-support/unit builds and same production RED retry
are required; preserve the first outcome and do not claim clean stop.

**Joined causal RED confirmed** on 2a6c5355 diagnostic production with
de52440f fixture cleanup oracle. Official production category 0/1 (one
actual executed, no runner timeout/duplicate, owned cleanup complete).
Actual original Linux FIFO production Main, genuine worker ledger
Quiescent sequence1/epochHighWater0/zero entries. Record held exact 13.00215
s unchanged, no body while held. Same original managed PID323, nonce and
Active pin f5a6685cab4b4a9c83558d9c7485d6fe: actual sequence-0
current-generation-wait 15:56:18.031461; 18.847289 tagged original Main
record busy **observer absent** before physical canonical open and before
Ready; 28.148934 real PS reply-timeout (10.117s quiet), exactly one
readiness-cancel at28.376302. Original physical scope resumed at33.858535
and helper actual late Ready at34.078304; original cancellation observed
34.255442, managed helper exit0, caller exit1, no body/append/new pin.
Production original stopped with valid scope proof, guardian driver1
(expected scenario RED), ECHILD, zero emergency/failure/deadline. This
reproduces the missing-notification mechanism with actual production
inventory and identifies a genuine failure path, not proof the exact M5
source cut was this one.

Fix candidate: retain existing negotiated per-flow observer on the
original remote Main even with known durable worker inventory, only in
the already eligible non-browser-original, no requested local pin path.
Do not change worker observation required flag, worker ledger checks,
remote identity validation, cancellation input ownership, physical
lock/backoff/delay, output protocol, or guarded local/explicit browser
admissions. The actual tagged busy remote validation still verifies
the same active connection and fresh record before continuation;
`ValidateCore` still performs the existing fresh authoritative quiescent
worker observation after it. No caching of mutable authority or new
physical acquisition. The exact production RED test asserts actual
pre-Ready witness on the same managed pin and unchanged Quiescent
ledger, one body/append/close, normal original stop; neighboring legacy,
neutral, remote worker readmission and original command checks remain
separate. GREEN and live requalification UNRUN.

**GREEN positive confirmed** on b15ae97 candidate: fresh exact owning
unit build 10m11.76s, 89 existing warnings, zero errors; client
SHA256 `12c31045eab18021bf01cdf6a6114001ab0d58d177cf25611edba4c0568e219f`
identical in original client/bridge. Official production category 1/1
PASS, 84.376s runner, one planned/executed, no skip, duplicate, timeout or
incomplete owned cleanup. Actual production FIFO, original real durable
ledger Quiescent seq1/epochHighWater0/zero entries unchanged. Physical
Main held 13.00156s exact bytes, observer-backed actual progress spans
hold (initial 16:09:57.779, last 16:10:12.602; 13 within hold),
no quiet timeout/cancellation. Original managed PID328 Active pin
a343f3f1d4304f68b1ba903949bf7e6b is joined to tagged
busy-observer-present at16:09:58.577 before physical canonical open
16:10:13.598 and original Ready written16:10:13.792. Exactly one
append/body, same original pin/close outcome Completed; original holder
close observed, durable original Stopped/OwnedScopeEmpty, driver0
native guardian ECHILD zero failures/emergency/deadline. This is the same
true production case as joined causal RED, not a latency speedup or
historical M5 exact cut attribution. Independent source review found
no blocking issue, preserving worker/identity/cancellation fences.

Added independent recommended negative at test-source stage: real
production original external managed helper, actual Quiescent ledger
and tagged same-pin Main sharing observation during sequence0 progress,
one explicit sequence1 Cancelled close queued while physical Main
still held, then release; drain original late Ready and same-pin
Cancelled close, zero application command/append/new grant, unchanged
Running record and worker ledger and actual original scoped stop.
No forced quiet timeout, no new grant/behavior change. Separate catalog
category for negative. New test source and its test-only host budget
configuration UNBUILT/UNRUN. Positive GREEN production behavior
unchanged. Neighbor controls and real live requalification still pending.

Explicit cancellation negative confirmed on unchanged production GREEN
binary and new test-only source fc0956e2: fresh owning test-support
49.62s and unit 2m51.94s builds, 25/45 existing warnings, zero errors.
Official `gm-production-ready-worker-ledger-cancel` 1/1 PASS, runner
61.371s, test23s, planned/executed exact, no skip, duplicate, timeout or
incomplete cleanup. Real Production Main/FIFO durable Quiescent worker
ledger sequence1/epochHighWater0/zero entries; exact original managed PID304,
Active pin b195329d77fb4c46942ce2747009d459 and same busy-observer-present
before actual physical canonical open/Ready. Explicit sequence1 Cancelled
queued once during actual held record after observer-backed progress,
further actual progress confirmed before physical release. Late original
Ready, **same pin** Cancelled close outcome2, no closing failure, no body/
append, one Active marker, unchanged signed Main bytes and original
Quiescent inventory, original holder close and actual original scoped stop.
Guardian driver0 ECHILD zero failures/emergency/deadline. This disposition
exercises the intended cancellation/no-replay contract in the newly
observer-enabled production path, not a synthetic timeout.

Next neighboring official regression categories (with risk-based rationale):
neutral overlap and active helper Ready/EOF/premature, legacy held-Ready
cancellation, original command sharing and exact active post-Ready Main
record, same-client retired local→remote worker readmission. No aggregate
suite or new unbounded automatic retries. Post-fix actual two warm live
turns will cold Load the genuine M6 turn5 final archive, proceed in the
same world with new requests and one physical Main hold, then normal
shutdown/exact final restore. This is post-fix acceptance distinct from
the pre-fix M6/M7 baseline controls.

## Post-fix neighboring and live continuation, 2026-12-24

The six-category neighbor selection planned 19 cases on the exact GREEN
production source. First official run: 6 PASS, 1 FAIL, 12 UNRUN. The
legacy held-Ready `coldPrepared: false` scenario expired/refused before
proved post-release acquisition and was inconclusive; the native fixture
required emergency cleanup. It deliberately uses LegacyReadiness (no
negotiated observer, no known workers), so this is not evidence that the
new gate caused a production failure. The original failure and cleanup
are retained in local evidence. Bounded separate rerun of the unfinished
categories passed 14/14, including both legacy held-Ready cases, 11
original-command sharing/progress/EOF/abort checks and one active original
Main record check: 268.023s, no duplicates/skips/timeouts, complete runner
cleanup. Together the distinct neighbor cases are 19/19 PASS across
these two runs; this is not an uninterrupted all-green first run.
The separately executed production ledger causal GREEN and explicit
cancellation negative each remain 1/1 PASS.

M8 real console continuation on Linux native-lineage/FIFO, using the
fresh built client SHA256
`12c31045eab18021bf01cdf6a6114001ab0d58d177cf25611edba4c0568e219f`
and an exact 479-file runtime, eight-file relay package: cold menu Load
of the genuine M6 turn5 archive (SHA256
`e2236b531d225e8392e5a3b85d347defa288bdbe806bd7193e7f3a107b534c57`)
restored story and journal exactly, then a new original Main/terminal
RunId `56ae8efb04114c1da3822efb0486a348` and input binding
`05503b8812c5427fa51ac65e6de9f38e` stayed the same through **two
genuine accepted gameplay turns 6 and 7** in world
`df6fc2cf-e674-43dd-ab98-e37401a31eec`, using two actual separately
authored Russian GM responses and no provider API dispatch. Exact
request IDs `b1d949f5488d48c7a98751f75cf6fe91` and
`0b0aa13e499e465c8721067d3ae751e8`; both original fresh prompt
submissions, bound relay executions each exited 0 with I/O drained.
Before the second action, the actual Main record was held on the same
inode for 9.001608s. Both actions were accepted exactly once and control
returned after each. No ready override, manual repair, new logical
owner, duplicate execution or access refusal. Actual request progression
ordinals 5→6→7 for Chaos Sea, guardian projects and resident agency.
The scene remained an informational conversation without invented
mechanics or movement; this is contention/lifecycle qualification,
not all materialization behavior.

Separate archive inspection verified exact prior byte prefixes of story
5→6→7 (5384→6409→7589 bytes), exactly one new story row and one new
unique journal entry per turn with old entries unchanged. Final story
SHA256 `b140833c2a1aa2eb35f2761d0517d307cee8313b2d660cd6ec4d2a9d8da51a0f`;
final journal `39e185fc0185f98f29c1604d82849ea8457198b9f95708e6d9630fe5a63cb2d7`.
Normal warm stop: one original stop attempt, actual Stopped record
same identity, OwnedScopeEmpty; client/bridge/daemon all exit 0, EOF
and terminal modes restored. Daemon settled with two turns, zero errors;
native guardian driver0 ECHILD, zero emergencies/failures/deadline. Total
598.726s. Final separate cold menu Load of the sole actual turn7 autosave
SHA256 `36c28b7eb2909746f7b242542ec400fce4109ab223b630ab6e9e54f62df53043`
restored exact same soul/realm, story and journal; current player prompt
observed, no new action or pending request; archive/story/journal unchanged
after controlled fixture stop (SIGTERM 143 **not** normal client exit).
Its guardian driver0 ECHILD, no emergencies/failures/deadline.

M6/M7 baseline and M8 requalification therefore establish the requested
multi-turn real Linux play and specific contention paths, including the
causal durable-ledger failure and explicit cancellation negative. They do
not prove every possible race, native Windows, the historical M5 exact
cut, unrelated browser 1 GiB performance or entire living-world feature.
No hosted CI, merge, issue closure or raw diagnostic publication.

## Prolonged contention stress requested 2026-12-25 (WIP)

Base verified by a new clean clone: 817063c85f4f378bcaa378ba3d99e3e20a9acd88.
The user requested heavier tests, not another short happy-path smoke.
First bounded block uses the actual production Main with durable Quiescent
worker ledger and original Linux FIFO. Independently fresh positive and
cancel fixtures hold the exact Main record beyond 60 seconds (nominal 75 s)
after actual sequence-0 progress and the canonical holder's admission.
The positive must demonstrate sustained progress across the actual hold
(at least 65 s span), original Active identity, one append and close, no
timeout/early completion, original unchanged ledger/scoped stop. Explicit
cancel holds the actual record another 75 s after the single original
cancel, drains original progress and proves late Ready + same-pin Cancelled
close with zero body. The old short positive/negative remain separate
unchanged controls. Only fixture protection/lifetime is extended; no
production deadline, policy, owner, replay, cache or authority edits.
The original real Unix FIFO is used; no direct unsupported socket substitute.

Performance: reuse immutable prepared source/toolchain and the existing
purpose-specific test setup; each child has its own mutable root and owner.
Fresh record and current worker ledger checks intentionally remain; caching
them would invalidate the actual race evidence. Existing short case
assertions are retained. Full live stress (more consecutive gameplay turns
and different contention points, exact history and save/load, normal stop)
is separately pending; these are protocol-level tests, not gameplay.
Sources, new discrete selection and catalog owner are WIP / unbuilt / unrun
and not independently reviewed yet. No CI, raw logs, merge or issue closure.

First stress execution (fresh unit build 249.09s, 89 warnings/0 errors;
DEBIAN 13.7 x86_64, SDK 10.0.404/8.0.428, runtime8.0.34, PowerShell7.7.0,
71-package verified offline feed): official PlanOnly exactly 3 descriptors /
4 cases. Official selected run on eae87cd3 4/4 PASS, 372.362s, no skips,
duplicates, timeouts or incomplete owned cleanup. Short positive actual
13.0277s and short cancel pass. Long positive actual 74.999884s hold,
72 actual in-window progress frames spanning 74.0238s, no reply-timeout
or cancel, one original body and terminal close. Long explicit cancellation
75.014725s after sending the one Cancelled, 71 progress frames, no body,
original same-pin close and unchanged ledger. All four native guardians
driver0 ECHILD zero failures/emergencies/deadlines. These are actual
same-owner contention controls; not an assertion of production retry
cadence (progress frames are not file reopen attempts).

Independent read-only source review of eae87cd3 confirmed no production
blocker but identified a false-GREEN gap in the new cancellation oracle:
total count plus elapsed could admit an early burst followed by a prolonged
silence and a final frame, and late-reading Ready is not proof of emission
after physical release. Test-only correction now bounds every received
frame to under the 10s PowerShell quiet budget (9s), measures first,
last and maximum gap, joins exact original same-PID/nonce managed Ready
emission to actual release and matching projection. Positive additionally
checks the separate canonical holder's close against original Main
identity. The modified oracle has not been built/run/reviewed yet; the
initial four PASS cases remain separate historical evidence and are
not a proof of sustained cancel progress under the stronger oracle.
No changed production behavior or authority, no cache, fresh observations
necessary for actual contention. No broader game acceptance claimed.

Strengthened oracle run (source 6fded79b, fresh owning build 247.81s,
89 existing warnings/0 errors) official same precise selection **4/4 PASS**,
399.946s wall, complete cleanup, no timeout/duplicates/skips. Long
positive 74.9998246s measured, 71 in-window progress frames over 74.0654874s,
no timeout/cancel, one original append and both original owner closes.
Long cancel 75.0335037s after the one explicit cancellation, 71 received
original frames: first0.9928058s, last75.0317413s, max monotonic
gap1.9990446s (less than 9s). Physical record released at22:09:34.113666 UTC,
actual same-PID/nonce/projection Ready emitted22:10:24.2243003 UTC; that
50.110634s tail is a measured release-to-Ready duration, not a diagnosis
of retry spacing. No body, unchanged original Running record/worker
ledger and exact original scoped stop. All four original native guardians
driver0, ECHILD, zero emergencies/failures/deadline. Short original cases
again passed. This qualifies the prolonged tested protocol path, not
the entire game, hardware/Windows, nor historical slow admissions.

Next: stronger real console live fixture in dedicated disposable fresh
world under one original Main, five sequential genuine player actions:
first baseline, second Main file held nominal75s, third canonical-write
lock held40s, fourth overlapping Main55s/canonical75s before action and
target guardian journal75s before original GM response publication, fifth
clean recovery control. Require each separately witnessed contention,
unique request/session/operation binding, at most one original response
per request (only genuine repair may produce another distinct operation),
one new story/journal entry and exact autosave after every action,
all terminal receipts and final separate exact cold Load. No synthetic
game acceptance or direct API dispatch. Test-only guardian gets a
separate explicit bounded stress mode, existing production and old
fixture deadlines unchanged. Fresh mutable root, old authority checks
remain; no cache. The explicit generator
`tests/fixtures/ProductionMain/derive-live-stress-driver.py` pins the exact
reviewed baseline driver and guardian and creates the local harness without
copying mutated game state. The three test fixture source files and their
syntax/inert checks are WIP; actual game session, contention joins and
final restore are pending. Record actual reached phases; a timed holder
alone is not proof that the game tried to acquire the file.

### Real stress phase S1: partial actual gameplay, fixture failure and cold red

On exact previously reviewed production build (source 6fded79b; client
SHA256 52b814a0c427d526ef8e1bf73dc132211a18802832573257cda962a418c6f999),
actual native-lineage FIFO original RunId 6427d50460ad4b3f9f9fd6e7b59a1276,
world f8a7f07e-d680-472f-b765-8b7e75e0d843, three different original GM
requests accepted as turns 1–3 in one warm owner. Story previous prefixes,
one journal entry and current autosave matched after each. Turn2 actual
Main occupied 75.0003347s, turn3 actual canonical-write.lock occupied
40.0008829s; second exclusive probe refused both, same inode/bytes at
release. Turn2 first request present 158.916s after action; measured
admission/preparation tail not causally apportioned. Turn3 accepted at
928.743s. Original real daemon three turns/0 errors. The planned fourth
action was NOT sent: the external fixture acquired Main then its
independent canonical try-lock returned EAGAIN because the game already
owned that file. Fixture aborted before action, not a production
game-access failure. Normal client/bridge/daemon exit0, EOF, restored modes,
one original Stopped/OwnedScopeEmpty, guardian ECHILD zero emergencies,
failures/deadline, driver1 for fixture partial outcome. Never claim 5/5.
Fix fixture to acquire the complete set with independent positive
contention proof, release any partial owned holders before retrying
1→60s with bounded test preparation; no game operation sent while
waiting. Tiny separate local lock-set fixture proved two busy attempts,
3.001s acquisition wait, first lock available during partial failure, and
both exact unchanged files independently released after full acquisition.
No production changes to address the fixture.

A separate actual cold menu Load of the sole S1 turn3 autosave
c5dcdad044beb9362319f27fc2d262e51494e5805eec12ed0d7553d31808df58
returned current player prompt and exact soul/realm, story2911 bytes
4b0ea9e12aa16cb10572b34db8d728d262d7a3513e82d049cc0e827b8daab0d6
and exact journal
30a68c8aa6531366843656344e61c18783472db8f00787ef9cfd586e9c1edccc.
The stricter cold invariant FAILED: ZIP includes and fresh Load installs
pending_turn_snapshot.authority.json (62231 bytes), signed old turn3
authority while pending manifest/directory/request/ready are absent.
Original warm cleanup had removed the sidecar. Actual cold fixture
driver1, ECHILD no emergency; no fourth action. Source confirms
SaveLoadService ephemeral exclusions omit this exact path; archive
enumeration emits it before lifecycle cleanup, Load installs it, while
GameEngine cleanup explicitly removes it. This is a Save/Load boundary
defect adjacent to the current stress task (#1553/#1595), not evidence of
a new file-sharing exception in gameplay.

Before changing production, add precise targeted tests for manual and
autosave omission without altering live sidecar, actual occupied sidecar
not delaying an original save, and historical currently emitted
manifested member verified (including corrupt bytes refusal) but never
installed. Same strategy as existing daemon runtime status exclusion,
preserving original archive hash/length evidence; do not add a cache
or relax current authorization, size, or publication boundaries.
The new source fixture, recovery preflight from exact cold result and
new integration tests are WIP, unbuilt/unrun. Do not run live continuation
from the stale installed authority; correct archive boundary and verify
cold loading the exact preserved original archive, then five new
sequential true turns under one new original owner and fresh final cold
Load. Keep old actual archive bytes untouched. No hosted CI, raw data,
merge or issue closure.

Actual targeted integration RED on unchanged production source 39253463:
fresh build383.04s, 168 warnings/0 errors; official selected 5 planned /
5 run, **4 FAIL, 1 PASS**, wall62.388s, complete owned cleanup, no
duplicates/skips/timeouts. Auto/manual both emitted exact pending authority
member (Assert.Null failed), valid manifested old member installed into
fresh Load (Assert.False failed), and exclusive sidecar hold caused the
same original save to wait (test31s; release then settled original Save).
The corrupt-manifest-byte negative passed. This proves both the archive
bug and unnecessary sharing wait on an entirely runtime-only member.

Minimal production fix: existing daemon-status runtime-only classifier
now also recognizes the exact PendingTurnSnapshotAuthority.AuthorityPath.
Archive emission skips it before any file open/hash; load extraction
skips it only after existing archive manifest validation completes.
Existing daemon status and all other path admission/size/length/hash,
current live sidecar, snapshot cleanup and ownership are unchanged.
This preserves verification of actually emitted prior system test
archives, not a new migration system. No GM-facing mechanics or
authored contract changed; no prompt/example updates needed. No cache:
remove an unnecessary source read; retain all existing fresh durable
reads and original archive validation. After fix, cold and resumed
fixture pin the exact same freshly built client/bridge hash and unchanged
relay, not stale prior production binaries. WIP until fresh GREEN and
exact live cold/resume. No broader race or all-platform claim.

GREEN on exact fix cb79ea9a: fresh integration build327.64s
(168 existing warnings, 0 errors). Official selected integration
`1595-pending-authority-archive.json`: **9/9 PASS** (five new and four
daemon controls), wall46.493s, no skips, duplicates, timeout or
incomplete owned cleanup. Actual occupied-sidecar save case0.373s
instead of baseline 31s test (different executed work; not a matched
speedup benchmark); original Save completed while physical sidecar
remained held, new ZIP omitted it and unchanged live bytes verified.
Both manual/autosave omit sidecar, valid old manifested archive installs
only durable data, corrupt original member still refused with newer
world bytes unchanged. No regression to daemon runtime member rules.
Fresh actual client and bridge client DLL SHA256
`e7f1783d7a39bd2554d7979eb782378d342dca4fdee3d7b17c1731213cc32a61`.

Real cold requalification on that exact client: copied unmodified
original S1 autosave turn3 c5dcdad044beb9362319f27fc2d262e51494e5805eec12ed0d7553d31808df58
into distinct fresh isolated root, selected actual ordinary Load, current
player prompt returned, exact 2911-byte story and journal restored.
The previously failing pending authority invariant now passes: no
pending manifest, authority, input request or terminal ready/error,
archive/story/journal unchanged before and after controlled fixture
stop143 (not ordinary exit). Guardian driver0 ECHILD, zero emergency,
failure, deadline. Independent source review remains separate from these
verified runtime tests. Next S2 actual retained-world five consecutive
turns under one new original owner, including pair and target stress,
clean recovery and fresh final cold restore. No merge/issue closure.

### S2 actual relay contention failure (not a fixture false positive)

Strict cold requalification passed; new original RunId
5bfa102f3701469baccfc1a4abcb0709, same world session. Before fourth
action actual complete lock set: Main 55.000254588s, canonical write
75.000330029s, both second exclusive probes refused, same original
inodes and bytes at each staggered release. Real request
d2231d38f83e4410a35c339cc446537d reached maintained FIFO relay, unique
authored GM packet submitted exactly once. Before answer publication
actual target guardian_thought_journal.json was physically held
(intended75s; fixture cancelled early following real failure). The
real fixed consumer exited 1:
`System.IO.IOException`, actual managed FileStream open of that exact
target by Get-FileHash at tools/gm-relay/relay-apply-response.ps1:34.
The analogous direct raw witness hash also exists at line23. This is
a genuine bypass of negotiated original helper sharing behavior,
not a timer or absent file, and not the same prior archive defect.
No fourth accepted turn or replay. Current input cancellation settled;
original turn3 story/journal exact, no pending request/manifest/authority;
one original Main Stopped/OwnedScopeEmpty, bridge/daemon exit0,
client foreground interrupt -2 (not normal menu exit), guardian
driver1 ECHILD zero emergency/failure/deadline. Daemon errorCount0
does not override the real consumer ExitCode1.

Plan: first real maintained consumer reproductions with actual helper,
physical target and original witness occupation 75s and changed target
13s (exact current expected witness must refuse). Dedicated helper
currently already negotiates request-end sharing progress, validates
original generation and keeps single reader; use existing managed
Read-BoeJson/read baseline for target data and managed exact hash
for small existing relay request/control witnesses, rather than raw
Get-FileHash. Initial all-target preflight stays before writes;
supplied original witnesses remain validated at actual each writer.
Avoid a duplicate complete target read/hash (already parsed by helper).
No separate retry loop, broader production timeout, replay, or authority
relaxation. New source-test fixture uses an independent owned root and
real helper, with no live model and no new reflection. Exact actual
S2 is causal RED; targeted source tests WIP/unbuilt/unrun. Next
fresh source test failure before production changes, then targeted
GREEN, related relay repair and original production consumer controls,
and S3 fresh actual cold continuation from S1 original archive; no retry
of failed S2 request identity. No hosted CI, raw logs, merge/closure.

Targeted actual maintained consumer RED on 1dc1cec0: fresh unit
build267.04s / 89 warnings / 0 errors. Official category
gm-relay-preflight-contention exactly3/3 FAIL (wall47.878s, cleanup
complete) for the identified cause, not setup. Target and drift
fixtures exited on raw Get-FileHash line34 while real target held;
independent request-witness fixture exited on exact occupied
input/turn_request.json Get-FileHash line23 (2.293s into actual hold).
All native guardians ECHILD zero emergency/failures/deadline, driver1
causal red. No partial effect or terminal before these refusals.

Narrow source candidate routes original witness hashing through
existing managed Get-BoeFileSha256, and all initial target checks
through one original Invoke-BoeHelperScope read admission; existing
Read-BoeJson exact original baseline hash suffices without another
full target read. No direct raw Get-FileHash or unmanaged exists
probe in fixed relay. All target validations still happen before first
write. Each existing Write-BoeJson gets original exact request and
target hash witnesses and rechecks under the actual writer; removed
redundant preliminary witness checks outside the writer, not the
fresh publication fence. Final witness check remains before terminal
completion. Existing helper's negotiated command sharing already
waits; opted-in diagnostic records only real validated progress
frames, no protocol change, delay/timeout alteration or extra cache.
Control witnesses already bounded by relay packet transport; target
JSON parsing uses its previous single managed read, existing baseline
DATA is detached and fresh validation still required. Resume fixture
may now carry exactly the fixed relay apply script change; other seven
maintained relay assets must remain exact. Same exact cold-tested
client in app and bridge still required. WIP, unbuilt/unrun; next
official same stress and related actual consumer tests.

### S3 preliminary GREEN, exact live continuation in progress

Candidate 13810045 (managed relay preflight) fresh build 254.03s,
zero errors, 89 warnings. Official preflight 3/3 PASS (4m53s, no
duplicate/skip; exact controls):
- original target held 75.205706241s, original consumer exit 0, 108
  actual negotiated sharing progress frames;
- original input witness held 75.180600722s, consumer exit 0, 116
  progress frames;
- changed target held 13.039346254s, 14 frames, exact original witness
  refused after release, no write/repair ready. Same inode in all.
These are independent isolated maintained-consumer executions, not
accepted gameplay. All owned native guardians and runner cleanup clean.

Neighbor repair initially refused at original helper bootstrap before
preflight because the legacy test did not initialize a canonical root.
Fixture-only correction uses existing typed storage bootstrap; protective
guardian mode/range and process bounds now match actual fixture work.
The intermediate incorrect guardian range returned exit64 (no scenario);
retained as harness evidence, never counted as gameplay failure. Three
exact repair neighbors PASS at corrected fixture (actual repair, stale
repair, helper signature). Similarly three relocated production worker
controls initially failed at a test-only hardcoded NamedPipeClientStream
before reaching the consumer (Linux socket EACCES); corrected only these
three tests to use their actual published status endpoint with original
Main RunId preserved, the existing BridgeTransportConnector and exact
same control bodies. No production transport or gameplay authority
change. Protective test-only consumer observation 25s, guardian 70s;
no new command retries. Official 3/3 PASS via genuine FIFO, including
expected consumer refusal, normal/multiline successful packet and
original scoped retirement; 2m28s tests/3m23.448s runner, no missing,
duplicate or timeout, cleanup complete. Runtime source unchanged.
Together these qualify 9 distinct targeted preflight and neighbor
controls on this candidate, not a full suite. Independent source review
reported no blocking finding on these production changes.

Actual cold restore of original S1 turn3 archive repeated on runtime
client/bridge shared SHA256
18768485dd00432b329fff93c97a0c74fc42bf5269d5a1913d7481ce674a5b75:
exact story 2911 bytes/journal, source archive unchanged, no transient
authority/input/ready; controlled post-prompt fixture stop143, native
guardian ECHILD driver0 no emergency/deadline/failure. Same world
f8a7f07e-d680-472f-b765-8b7e75e0d843, original new Main
7f44138e93b841919c0cf58cd854203a. The actual S3 game accepted turn4
(request 212d7ba7da274c6b986d5880b41229d9) after simultaneous actual
Main55s/canonical75s and then journal75.000658973s hold (same bytes
and inode). Actual original relay execution0, story and journal append,
autosave4, player prompt; archive has no transient authority. A clean
turn5 (e87a799791d54afcb889a3e21b2bf4ff) accepted in same world and
owner, exactly once, autosave5. Turn6 request is distinct and has
reached original relay after canonical55.005091892s and journal
45.000147885s. Original relay execution0, client acceptance is still
in progress. No result claimed for later turns or S3 cleanup. Continue
normal live play, then exact cold Load, and review to close scope.
No raw diagnostic publication, hosted CI, merge or issue closure.

### S3 all five actual turns accepted; original lifecycle RED remains

Turns4–8 all accepted exactly once in one original live world/owner, with
five distinct request IDs, real maintained relay exit0, player prompts,
byte-preserved story prefix and one unique new Guardian journal entry
per turn, exact autosave contents; all five new archives omit transient
pending authority. Turn6 canonical55.005091892s and journal45.000147885s
same inode/bytes, accepted; turn7 Main75.000111154s same inode/bytes,
accepted (ce46ff848b24426b98bed2deffbce65b); turn8 clean accepted
(ce49a831b4b045f6bb2c1c23f07d36de). All five completed at 1657.19s.
Final archive SHA c1f52e9f601772b244fc70dac66da3697474823b5c91bb9d62712255364cbd87;
story9db3a3a1fb9e99cc05bb0abe2bac7272a4241f54df2ce6d2871e838176cdf05c
(7524 bytes), journal4f15ea3d118043f860c3026afb10e559617ed8a40177929483435e96b24907ba.
Fresh independent cold menu Load matched all three digests and original
archive bytes; current player prompt and absent pending manifest/
authority/input/terminal markers. Controlled fixture stop143, native
guardian driver0/ECHILD/no emergency or deadline. No further action.
This is genuine cold continuity, not evidence of original S3 stop.

S3 relay execution closure confirmed, client menu exit0/EOF, but single
original scoped shutdown returned ok:false after ~5s; exact
BOE_MAIN_STOP_FAILURE first stage pin_drain_timeout in
GmSessionRunCoordinator.BeginStopAsync (actual pin count1; drain incomplete,
owner closed, not yet uncertain, original durable Stopping, lifecycle
absent, input drain incomplete). No durable Stopped, normal bridge/
daemon exit or EOF, no retry. Native guardian ECHILD driver1 zero
emergency/failures/deadline; original logical lifecycle unqualified.
The game launcher already negotiates waitForContention, while this
stress fixture's old scoped shutdown used the legacy request. Source
review confirms BeginStopAsync drains for five seconds even with the
negotiated progress callback. Next isolate real production FIFO active
pin and one negotiated stop, explicit original release (75s) and loss
control (13s), then only fix confirmed behavior. No force or adoption
of the S3 original owner; future independent trials start from known
settled S1 or an independently loaded save under new root/protocol.

### Exact repair bytes (additional discovered regression)

A source check found that using Read-BoeJson merely to calculate a
target witness accidentally required already-valid JSON at repair time.
New original target-malformed case physically holds exact invalid JSON
for13s, then the same packet should repair it with exact byte witness.
On the previously verified source, new case RED at ConvertFrom-Json
unexpected end token 'entries' after actual sharing progress; three
prior cases PASS, 4 total, wall6m7s (native guardian ECHILD driver1,
zero emergency/failures/deadline). No terminal or partial mutation.
The narrow correction reads only existing managed Get-BoeFileSha256 for
both request witnesses/targets, with their original missing sentinel;
no parse or retained redundant target baseline. Every Write-BoeJson
still receives and independently validates the exact explicit original
request/target hashes under the actual writer. Same read scope and
ordering, no cache, new retry, authority or broadening beyond prior
exact-byte repair contract. Independent official GREEN 4/4 on corrected
source (5m29s tests, 5m53.967s runner, no duplicates, complete cleanup):
target75.129905862s /117 frames, witness75.158571832s /115 frames,
target drift13.136352647s /14 frames /exact refusal, malformed target
13.133353643s /14 frames /consumer0 and exact corrected JSON+ready.
All original inodes held, four native guardians driver0/ECHILD/zero
emergency/failure/deadline. Real fixed consumer, no live GM claim.
Optional generated follow-up fixture adds two fresh consecutive turns
after exact settled cold resume and one negotiated original stop; same
short per-frame quiet budget, independent outer fixture-only observation
window. Generated source syntax verified; this follow-up is UNRUN.
No hosted CI, raw diagnostics, main merge or task closure.

### Negotiated stop and the original active pin

Isolated source tests reproduced the same real S3 timeout with the
**production** negotiated scoped shutdown through its actual FIFO,
one actually activated original remote pin, one original stop
operation, durable owner and quiescent real worker ledger. Both
positive75s and loss13s desired cases FAILED on old source in ~5s
before the pin was released/lost; exact ack ok:false "The operation
has timed out.", pin_drain_timeout Pins=1. Original pin closed
during RED fixture cleanup, no replacement request. Official 0/2
(37s tests, 61.926s runner, two native guardians driver1/ECHILD no
emergency/deadline/failures). The setup-only missing namespace
build errors were corrected before this causal execution.

Production correction confined to negotiated progress-capable original
stop after durable closure: await same original pin completion task,
wake on actual close, keep the original peer's negotiated one-second
progress pulse while pending. No filesystem acquisition or lease held
during the pin wait; no new pin, command, stop pass, transition,
publication or authority/retry. Clearly lost/unresolved original pin
or actual terminal authority loss refuses and retains original
uncertainty; a progress failure is distinct. Legacy unnegotiated
protocol retains its existing five-second refusal behavior.
The next original lifecycle lease and native stop/confirmation fences
are unmodified.

Fresh build 293.89s / 89 warnings / 0 errors. Actual positive control
PASS: original pin retained 75.1584912s after durable Stopping;
63 validated correlated progress frames, maximum gap2.0828537s.
Same actual FIFO pin ClosedObserved once and same one stop ack ok,
native scoped cleanup complete and durable Stopped with OwnedScopeEmpty,
host exit0 and native guardian driver0/ECHILD, zero emergencies,
failures/deadline. Negative separately reached intentional original
connection loss after 13.0045876s,10 progress frames, max2.0095904s;
same original reply ok:false "Original active pin drain is unresolved.",
durable Stopping same identity, no StopEvidence, actual close-read
and pin_drain_unresolved diagnostics. However test-owned host cleanup
join had a short observation timeout and guardian emergency3, so
negative overall FAIL and is not a clean fixture qualification.
No production claim for lost-peer normal exit. A separate test-only
explicit original scoped physical teardown after validated logical
refusal is prepared to close precisely this disposable intentionally
unresolved fixture; no second bridge stop or logical retirement claim,
same durable refusal checked after cleanup. Fresh fixture build117.09s
/70 warnings/0 errors. Official final same positive/negative and
neighbor selection running; result not yet claimed.

Final two-turn independent live follow-up uses exact settled original
S1 turn3 archive in a fresh owner/root (never S3 uncertain owner).
Candidate runtime exact shared app/bridge client SHA
faf39678bfea0f0d13c0acf92e5aeb687e85f78e74746522369c70b364bdd7a1.
Cold load matches prior story/journal/archive, no transient authority
and controlled fixture exit143, native guardian clean. First follow-up
startup fixture failed before any game action or bridge launch because
menu rendered at14s beyond old12s observation. Increased only fixture
startup menu observation to45s and reran independent fresh exact cold
restore, no replay of a game operation. S4 on final runtime running, one
new actual turn4 request 6fbdec11611644cca59a456ce535d6e1, distinct
action and GM packet published once after physically held Main/canonical
pair and target journal. Player acceptance/second turn/stop/final
cold restore are pending; no whole lifecycle claim. No hosted CI,
raw diagnostic upload, main merge or issue closure.

### Final production negotiated drain and live S4 acceptance

At exact production source and corrected negative fixture, official
gm-production-stop-active-pin-drain **2/2 PASS** (2m18s tests,
2m58.821s runner, 0 skipped/duplicates, cleanup complete).
Positive: one original active pin retained75.200328s after Stopping,
61 correlated progress frames, maximum gap2.0120748s; exact original
close, one original scoped stop, Stopped/OwnedScopeEmpty, host exit0.
Negative: intentionally lost original connection after13.0103211s,
11 correlated progress frames, max gap2.0034784s; original stop
refused "Original active pin drain is unresolved" with same original
identity and no Stopped receipt. The isolated fixture independently
physically cleaned ONLY its own original controlled terminal after
the verified logical negative; retained durable Uncertain, no
StopEvidence. Both native guardians ECHILD driver0 zero emergency/
deadline/failures. No product claim that a lost original command
can be marked successfully completed. No repeated scoped stop.

S4 actual maintained Linux FIFO relay **2/2 consecutive genuine
accepted turns**, exact final runtime app and bridge client SHA
faf39678bfea0f0d13c0acf92e5aeb687e85f78e74746522369c70b364bdd7a1,
driver SHA0e55031f157878c24bd86a5910ab0ba07d8bed5dccd53ee4dbb2f7758dc51125.
New original Main8c504090c9704973979f7d0f6562fca6; distinct world
continuation from S1 exact cold archive, not reusing uncertain S3 owner.
- Turn4 6fbdec11611644cca59a456ce535d6e1: Main55.001053346s and
  canonical75.000409936s simultaneous staggered hold, then journal
  75.000115758s before new distinct GM answer; all exact same inode/
  bytes at release. Original real relay execution0, no duplicate,
  one exact story row/journal entry, autosave and player prompt.
- Turn5 67ae8a2832434846be1af08caffd1dfc: clean subsequent turn,
  same world and original owner, fresh action/GM packet once,
  original relay execution0, autosave and exact story/journal append.
Both new ZIPs exclude transient pending authority. One negotiated
shutdown; relay original queue closed and execution joined, original
Main Stopped with OwnedScopeEmpty, client/bridge/daemon each exit0,
EOF and terminal restoration. Daemon final turnCount2/errorCount0,
same guard identity settled. Native guardian driver0 ECHILD, zero
emergency, failure, deadline. Total live driver670.78s.
Fresh independent cold Load final archive:
42a5ed36d535b595b3a71699a72fb36cfd3c3b1ca25819af37f100f3b9556a5d;
story e14aca365aa8a5b05cf021d243bd5ebc5b46dc6c9490e95f14ca5081a1cfb57a
(4812 bytes), journal b57c01fdd1780817d63599689b5e9f4df42b37834d07afaf8024a8712b55b37b.
Exact archive unchanged, original soul/realm, fresh player prompt,
no input, pending manifest/authority or ready/error signal, controlled
fixture stop143 not a further normal game exit; guardian driver0
ECHILD no emergency/deadline/failure. Original S4 normal cessation
is independently proven above. Together with S1 three and S3 five
accepted turns this covers repeated same-world actions, actual
physical contention, original receipt/closure, cold restore and
intentional stale/lost refusal. Native Windows remains unqualified.

A neighboring historical coordinated idle-daemon test under parallel
final live load stopped before its actual operation: startup/Waiting
observation expired30s with no terminal bytes, no signal or scoped
shutdown reached. Guardian emergency3 in that failed fixture; no
pass or product contention cause inferred. Separate existing
CAS/legacy diagnostics in progress, followed by independent daemon
check without competing game work. No claim of exhaustive absence of
all races or whole suite/Windows; no hosted CI, merge or issue close.

Existing scoped-stop neighbors on the exact final production candidate:
settled-record CAS2/2, pre-metadata stop CAS4/4, legacy diagnostic
neighbors4/5, 10/11 total (1m31.229s runner, cleanup complete). The
single remaining old pin-timeout diagnostic test expects native
retirement / downstream Confirm refusal despite unresolved pin. It
also fails identically on the pre-pin-fix production binaries restored
from the actual RED fixture (shared client SHA
7d0bd7de03356410df5dd235709309ca5904d9ae4df46a993f6971730eb29fd5):
same original TimeoutException, coordinator uncertainty true, native
proof absent, original durable Stopping; guardian ECHILD driver1 zero
emergency/deadline/failures. Thus it is a pre-existing stale diagnostic
oracle, not a new negotiated wait regression. Updating only the old
test oracle to assert the actual first/only legacy timeout, preserved
owner/pin, input closure, no native retirement before pin resolution
and first exception provenance; no runtime code changes.
The standalone historical coordinated daemon fixture repeated its
prior startup-only failure at30s, but actual original daemon status
was running and heartbeat/context preparation observed before its
Waiting line. No actual stop or signal reached. Test-only protective
startup/operation windows now accommodate real daemon startup, and
coordinated fixture invokes the existing production negotiated stop
instead of its obsolete legacy frame. No game/bridge timeout or
process behavior changed. Both revised fixture controls pending
build/verification; actual S4 and six CAS cases remain established.

### Final adjacent diagnostic and foreground wrapper boundary

Fresh test-fixture build only, 267.48s, zero errors/89 warnings.
Corrected old diagnostic category 5/5 PASS (17s tests /49.204s
runner, no skips/duplicates, cleanup complete): actual original
pin-timeout is the first AND current same exception, no native proof
on timeout, actual retained original Stopping record and closed
admission, then the separate fixture cleanup after release preserves
first exception provenance and actual owner_uncertain predicate.
Legacy unnegotiated protocol unchanged in production; source prior
binary reproduced the stale oracle exactly. No logical success
manufactured for that control.

Corrected coordinated daemon probe now actually reaches its purpose:
original production daemon Waiting at44.826789s (old30s fixture
deadline had excluded it), live original pin observed, one negotiated
scoped shutdown ack ok with matching durable Stopped BEFORE the
single foreground interrupt at46.312659s. Same daemon guard and
status terminal settled; status stopped turnCount0/errorCount0;
PTY EOF48.994797s, terminal flags restored, native guardian ECHILD
zero emergency/failure/deadline. **The overall historical wrapper
test still FAILS its independent strict process-exit assertion**:
outer `bookofeternity.ps1 start-daemon visible` foreground wrapper
returned code1 on the intentional Ctrl+C despite the daemon settlement
and original Main stop. Do not count it as green or infer a physical
file-access conflict. This is a distinct launcher interruption-status
boundary, not a failed original stop or data-integrity failure.
The S4 real direct foreground daemon, client and bridge all separately
exited0, with exact final archive restored. No production change
to wrapper or masking of this strict test. The corrected test
fixture keeps its original exit0 requirement and now reaches the
actual check. Record for separate launcher qualification.

Final exact-production relay neighbor rerun after test-only fixture
updates: repair3/3 and relocated production FIFO worker3/3, original
controlled failure, normal and multiline original closure; 6/6
PASS (29s + 1m23s tests; 2m31.227s runner, no skips/duplicates or
timeout, owned cleanup complete). Across the bounded final related
contracts: preflight4, relay repair/reusable6, negotiated active
pin drain/loss2, original settled/pre-metadata CAS6, legacy
diagnostics5 = **23 distinct passing selected cases**, separate
from the actual live multi-turn scenarios and cold restores.
The adjacent launcher Ctrl+C outer exit1 remains explicitly
unqualified as recorded above despite logical and daemon-state
settlement. No exhaustion/universal-race guarantee, Windows
qualification, hosted build, merge or issue closure claimed.
