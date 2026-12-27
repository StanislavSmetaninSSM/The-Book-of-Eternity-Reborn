# #1596 Architecture and discovery plan (WIP)

Issue: https://github.com/StanislavSmetaninSSM/The-Book-of-Eternity-Reborn/issues/1596
Base: main b54e1ab8155f73fb338f084087458e4c9c769402
tree 6263d1aa32177187589282cedc1ae75bd58b3327. Branch
1596-central-contention-wait published at that base, exact clean recovery
verified. Use #1516 branch 75f47d8ce77cb376cb71cedca19f4a2f3b45387b as an
independent live consumer after preserving the common changes; it already
contains main plus unrelated WIP. Do not merge either branch without owner.

## Observed failure and distinction

The live Firefox+console+Linux FIFO sequence on #1516 exposed a correlated
GM terminal Ready followed by a client terminalProcessing interval. The
daemon tried an optional diagnostic snapshot and failed with Original
admitted daemon read refused, exiting. The bounded #1516 typed handoff
fixed that exact fatal route; another same-pending read on reentry was
then refused and recovered by main loop. Both are concrete ownership
contention, not proof of an OS sharing violation. Do not widen an OS
exception filter to hide them. #1595's native regular contention controls
are retained; earlier #1516 terminal handoff and uncertainty evidence is
preserved. Separate missing reviewer current-location coverage remains
#1516 and is not the priority here.

## Approach

Existing OrdinaryContentionWait in Core is the existing schedule/classifier
for exact acquisition sharing, confirmed rollback and cancellable opens.
First audit the complete owner/command paths and consolidate at existing
common boundaries, not a retry decorator around an arbitrary effectful
operation.

- Physical: use exact before-effect constructor/acquisition evidence,
  original path/namespace/handle identity and a cancellable schedule.
  Open/acquire atomically; do not turn File.Exists into proof of access.
  Distinguish generic exceptions from sharing. Migrate legacy short loops
  only after proving their real provenance and lock/ownership dependency.
- Logical: a valid, temporarily occupied browser/main/daemon owner is a
  separate typed outcome. At the common admission/transport boundary
  preserve the exact original generation, operation, request and sequence;
  release own scopes before yielding where an independent owner must
  finish. A positively closed, before-effect deferral may await/recheck
  that original; a stale/replaced or uncertain outcome cannot enter this
  wait. Do not invent read DATA or acceptance on a defer.
- Protocol: keep the current shared progress/reply paths for an in-flight
  command; a wait is not a new write, dispatch or new owner. Audit daemon
  optional observations separately from mandatory command admission.
  In-process and cross-process concerns need the same semantics, not a
  duplicated retry policy per route. Exact disposition/close and effect
  proofs survive any wait.

## Discovery inventory (initial, not a completeness claim)

Main has OrdinaryContentionWait and shared open/read/wait helpers plus
legacy retry constants and fallback loops in FileSystemManager,
OrdinaryReads, OrdinaryReadStreams and TrustedLocalStorage. The earlier
logical refusal path spans BrowserOriginalAdmission, MainAdmission,
GmMainParticipatingControl.Daemon, gm_main_operation.ps1 and daemon selected
pending/terminal watchers. Bridge status publisher and FIFO relay queue also
need analysis. Enumerate direct FileStream/File/Directory and command
transport calls, segment by authority (canonical vs auxiliary vs isolated
fixture); existing lock/owner hierarchy defines eligibility. For each
boundary record source and caller, exact phase, effect cutoff, owned
resources, release owner, backoff behavior, negative controls and applicable
test categories. No blind global replacement or claim of unbounded safety.

No new cache is planned. Schedule state is invocation-only timing DATA.
Every actual reacquisition must preserve and revalidate original identity;
reusing authority observations would defeat the fix. Measure actual retries,
wait duration, progress and duplicate effects in targeted stress, avoiding
expensive full-world loads where a real isolated competing process suffices.

## Verification gates

A. Inventory and causal baseline: direct held files and actual typed
   owner handoff. Reproduce failures before implementation.
B. Common physical acquisition and logical owner/command contract, with
   typed before-effect evidence. Cover negative and cancellation controls.
C. Migrate production routes according to inventory. No duplicate policies;
   audit remaining explicit limits/deferrals and justify.
D. Heavy multi-process stress, original owner release and same command
   exactly once. Include invalid data, permanent failure, generation change,
   uncertain write and post-publication failure.
E. Apply the common change to actual #1516 consumer and perform consecutive
   real console/browser turns, reviewer enabled/disabled with independent
   actor roles, actual story/receipt/autosave and normal shutdown.
F. Repeat targeted source and runtime audit, update remaining gaps honestly,
   independent review and remote WIP recovery per development workflow.

Current state: discovery/source audit only. No production code change or
new test execution in #1596 yet.

### Original busy name continuity (WIP, 2026-12-26)

The three independent same-name replacement controls at 981c4fd6 are RED.
The new shared acquisition witness is the physical identity of the leaf
observed before the first busy constructor; fresh name and opened-descriptor
checks are required after the observed hold, not cached authorization.
Linux reuses the existing leaf statx type probe with STATX_INO; Windows uses
the existing native metadata handle/file-id vocabulary (native execution still
required). Neither creates a second byte read, parse, persistent cache or a
new mutation authority. A fresh unadmitted helper seed is not an original
leased read. The witness is invocation-local and discarded on success,
refusal or cancellation. A missing, redirected or different named file
after an actual original hold fails closed, including same-byte replacement.

### Leased materialized read impact and legacy deletion causal RED

Fresh integration build succeeded. The first combined selection stopped at
18 failures in AdmissionDirectoryObservationTests, all at the existing
constructor's explicit Windows-only assertion on Linux; no native behavior
was exercised. Keep those failures distinct, without weakening the fixture.
The separate supported selection passed all 83 planned cases (25 ordinary
read path DATA, 24 source-validation batch, 18 timing, 16 portable readers),
no skips/duplicates/timeout, cleanup complete, wall 44.5548976 s, run
`20261225-160634-623-154-87819388654a479fae38848edf1942a8-categories`.
Four actual ten-source disabled/enabled query comparisons preserved the same
Main, lease validation, and 20 read counts; first/exit queries fell with DATA
reuse (source sync 337/227 and 281/135; source async 407/267 and 351/175;
reserved sync 440/330 and 289/143; reserved async 510/370 and 359/183).
This confirms the existing optimization remains effective; it is not a new
wall-clock speedup claim or native Windows qualification.

The independent actual legacy deletion boundary test has reproduced 21
invocations rather than one on both sides of initial mutation validation
when a different real file is held. The original sharing exception was
genuine, but was not an acquisition of the actual deletion target.
Baseline source 94e33c7e, test-only change; 19 other policy cases pass,
two causal RED, complete selection/cleanup, no timeout, build 178.13 s
89 warnings/0 errors, runner 109.4037824 s, run
`20261225-161057-217-443-c4f9d5f4567644598767a1b13268e433-categories`.
No production correction or native deletion contention qualification yet.

A separate real held-target test with another exclusive FileStream reproduced
premature POSIX removal (deletion already complete before the holder released);
the two earlier unrelated-callback RED cases still repeated 21 times. Baseline
`ca8b9489` with test only: 19 PASS/3 causal FAIL of 22, complete cleanup,
no timeout, build 177.96 s, runner 109.3314244 s, run
`20261225-161738-049-410-74cae560b9844b0eb70236936597e8b8-categories`.

The shared canonical deletion route now uses only the actual original
pre-effect acquisition: cooperative exclusive FileStream on Linux before
unlink, or native Windows deletion/rename handle with sharing provenance from
the actual Win32 error 32/33. Existing reader witness checks original named
and opened identities; callbacks/receipt/disposition stay outside the
constructor retry, original admission and command observer are retained,
parent scope is released before each common backoff. Private native cleanup
callers retain their existing nonwaiting semantics. No new cache or broad
permission retry. Current candidate ran all 22/22 PASS, including the held
target and both nonreplay tests; build 171.61 s, 89 warnings/0 errors; runner
108.1287887 s, zero duplicate IDs/skips/timeout, complete cleanup, run
`20261225-162347-169-434-f2c7e797661b4a829be4778540bfeaa0-categories`.
The actual hold was another descriptor in the same process. Independent
process hold, same-name replacement, impacted cleanup/storage controls and
native Windows deletion remain separate gates. No full-issue or game claim.

Test-only follow-up on exact runtime `70eedd78` used an actual independent
Python process holding the original inode with exclusive flock. Both cases
passed: normal release (7.0563707 s) and same-byte replacement while the
holder was still alive (7.1086990 s). The current name remained unchanged
through the initial 3.2 s hold; the original held descriptor's SHA-256 was
unchanged, the normal case deleted once after release, the replacement case
refused before holder release and preserved the replacement identity/data.
Both mutation boundary callbacks ran once. The full selected Linux run
passed 165/165 (24 policy, 37 client bootstrap, 27 coordinated publication,
39 directory deletion, 38 worker transaction), no skips/duplicates/timeout,
five complete descriptors and owned-tree cleanup. Build 160.00 s, 89 warnings,
0 errors; runner 158.5915208 s, run
`20261225-162943-790-419-23bf9c8f50174b58a705c3b2f58c3209-categories`.
The raw test data stays outside Git. No prolonged 75-second deletion hold,
native Windows kernel qualification, full game or entire issue claim.

### Protected materialized snapshot original-name wait

Exact test-only legacy scope on `e087580e` reached the actual original
constructor fault and then the old synchronous/asynchronous protected
reader returned normally in all four missing/same-byte-replacement cases
while the old descriptor remained held. Four causal failures, 14 controls
PASS, no timeout, complete cleanup, build 165.92 s, runner 59.1543165 s,
run `20261225-163619-062-456-7cc18f35a5af4b658ea0bd8661659c04-categories`.
The two physical materializers now share one attempt returning an explicit
Busy only from the actual tagged constructor, common original-file witness,
owner and command progress, with fresh admission before and after a wait.
No physical absence or data is returned after a changed occupied name; no
pre/post-open callback, read or completion is retried as a constructor
failure. Existing unbound fresh-read semantics, synchronous attempt hook
contract and asynchronous actual-retry boundary retained.
An initial candidate compile failed seven references from other partial
classes to the old finite constants/classifier; those declarations were
restored for unchanged consumers. The corrected fresh build 171.60 s,
89 warnings/0 errors and official tests passed all 23/23 (18 exact original
read; 5 existing protected wait, cancellation and disposed-lease controls),
no skips/duplicates/timeout, cleanup complete, runner 76.5614565 s, run
`20261225-164234-954-433-4774d9718c544210a5f384f75fd8eb4d-categories`.
Updated existing browser source guard to audit both dispatchers and their
shared actual physical probe/open/identity leaf, retaining the prohibition
on raw File.Exists fallbacks. Its impacted selection is still to be run.
No new cache, native Windows, performance speedup or live game claim.

The updated structural guard and actual Linux source DATA/consumer controls
passed 14/14, including both planned descriptors, no skips/duplicates/timeout
and complete cleanup, runner 23.7529225 s, run
`20261225-164848-158-444-5a7432b94a404ebea10522bc1cfe5e9f-categories`.

### Before-image and original runtime reader causal RED

Two actual public ordinary atomic writes on `8210e90e` reached the second
attempt after an independent process held the real before-image. The held
original was displaced; the current name was either absent or a same-byte
regular replacement. Both operations returned without the required original
identity refusal. 18 existing cases PASS/2 causal FAIL, no timeout or
duplicates, complete cleanup, unit build172.96 s/89 warnings/0 errors,
runner61.8807611 s, run
`20261225-164924-563-915-bcaf7de06f6d4a64a8827a4e3263fc22-categories`.
Do not treat absence or byte equality with a newly named object as permission
to commit the previously occupied original operation.

Two actual original legacy Load commit cases with independently held
generation and journal files replaced by identical bytes also reproduced the
same-name defect. Both reached the later existing Linux backend refusal
("Runtime authority overwrite requires a reversible opened-handle replacement
backend") instead of refusing the changed original at read admission; no
claim of real legacy Linux publication. Other 13 cases PASS, 2 causal FAIL,
15/15 planned and executed, no duplicates/timeout, cleanup complete,
integration build110.25 s/124 warnings/0 errors, runner52.6135996 s, run
`20261225-165254-237-257-be623f6b455c453a9702ab153dc10931-categories`.
Both are test-only additions and the original shared witness integration is
pending. Existing native Windows-only early-return controls are not native
qualification; no whole-issue acceptance or game claim.

GREEN original-before-image and leased-runtime witness integration:
ordinary exact mutation before-image uses the existing shared constructor
witness and frozen command binding; missing or different original after
a real hold cannot become a publication input. Protected leased runtime
generation/journal reads use the same witness inside their actual
FileStream acquisition before any opened hook; matching descriptor and
name checked again before and after the read. Optional unleased observation
and typed daemon deferral retain their previous contract. No cache, new
operation authority or retry of a publication/callback.

Fresh unit build172.37 s/89 warnings/0 errors; integration build96.58 s/
124 warnings/0 errors. The selected official run passed 54/54: 14 real
ordinary mutation hold/release/cancel/commit-once controls, 5 protected
wait/cancel controls, 20 exact original reads and before-images, 15
generation/legacy runtime consumers. Five descriptors complete,
zero skipped/duplicate/timeout, owned-tree cleanup complete, runner
346.0722200 s, run
`20261225-165955-501-596-3b2eb86612ef460ca0e2fe4bdfa899d0-categories`.
Both ordinary RED cases now refused before the old holder release with no
publication intent/member/commit and unchanged replacement/original bytes.
Both runtime RED cases now refused changed original while its independent
holder remained alive, zero validated old reader completions, exact held
SHA and current generation/journal unchanged. The two original release
controls still reached the intended later Linux legacy backend refusal,
not a false success; no Windows publication qualification. Next actual
multi-turn relay stress and cold Load on this exact production source.

### Live stress recovery checkpoint (WIP, 2026-12-28 local)

On exact production source `1588c1b4220c8c9f07f1a8c9040df9164a283f34`,
previous independent Linux FIFO live game completed four consecutive original
turn checks. Each had a distinct original request, one accepted reply, one
new story and first-person journal entry, an exact per-turn autosave; no
repair in that four-turn run. Baseline relay execution was 13.711 s. The
second turn held Main physically for 75 s, third held canonical write for
40 s, fourth held Main and canonical write independently for 55 and 75 s
then the actual guardian thought journal for 75 s, with original inode and
bytes preserved. Fourth request `34ac462179364700b8daffa643820884` was
published at 22:23:39.015 UTC on December 25, execution began at
22:23:39.038, the journal holder physically released at 22:24:45.547, and
the zero-exit execution receipt was observed at 22:27:52.553: 187.005 s
post-release. That delay requires causal timing investigation; total game
turn/polling duration is not a substitute for helper execution timing.

Fifth independent request was delivered once, but original execution,
acceptance, normal shutdown and cold Load are unknown after the environment
reset. The old raw roots are absent. Do not replay that original or claim
five passed turns. A separate earlier run required a genuine GM repair and
was not a complete success. Raw diagnostics are not repository content.

Recovery: fresh clone of `1596-central-contention-wait` matched remote
`1588c1b4220c8c9f07f1a8c9040df9164a283f34`, tree
`3dd1499e6960465b92d2fd8c7708ebfb43c9c5ff`; .NET SDK 8.0.428/10.0.404,
PowerShell 7.7.0 and the owner-provided 71-package feed each matched the
Library SHA and both test projects restored. Fresh unit build underway;
next exact existing `gm-relay-preflight-contention` runner selection before
additional independent live stress. Measure actual wait-frame and release
boundaries and common helper phases before interpreting the fourth delay.
No new cache or relaxed identity/effect fence; actual ownership must remain
fresh and is not safely cacheable. No code change, native Windows, full
qualification, merge, or issue closure. Independent review still pending.

### Actual fixed-consumer preflight diagnostic (2026-12-28 local)

Fresh unit build 290.28 s, 89 warnings/0 errors. Official
`gm-relay-preflight-contention` PlanOnly: one exact method, four cases,
17.262 s; execution 360.179 s, **4/4 PASS**, no skip/duplicate/timeout,
complete owned-tree cleanup. Run
`20261227-122440-339-103-b9057c10dbcd4f77b23244f8febbcac9-categories`.
Both actual original witness and target 75-second holds passed unchanged
with 109 and 106 valid dedicated sharing frames respectively; wait-frame
spans 123.044 and 122.182 s, consistent with attempts accumulating to
123 s. Approximate holder-release to completed driver result was 61.5
and 60.9 s (consumer log creation timestamp plus measured hold, rounded;
not exact physical release instrumentation). Changed held target 13.229 s
was refused before publication; held malformed target 13.074 s was accepted
as valid repair without requiring prior JSON parse. Every holder kept its
original inode; every guardian recorded ECHILD, exit 0, no emergency or
deadline. This isolated single-write repair did not reproduce the previous
187.005 s post-release live delay; do not conclude the real six-write game
case is fixed. Next fresh independent live stress with per-command progress
and exact holder-release/child timestamps retained, no replay or new cache.

New independent instrumented five-turn live run (WIP): first two actual original
turns completed. Fresh Release client and bridge have identical client DLL
`b5ece5937c646c83be33be8743fd2754280a7addb1af6602deb0d6ddbdf542b5`,
481 runtime + eight maintained relay pins, exact generated driver. New session
`3dfa1ce2-3855-413c-a514-46a0392d44ff`. Turn 1 baseline request
`d7a5af5d71d24fdb9cd9226fd6a6baf4`: execution receipt delta 24.982 s,
full driver 221.060 s. Turn 2 request `16d8c74d7f27467bbd1c655426d61aeb`:
independent Main holder 75.003 s, same inode and bytes, holder-result timestamp
17:39:49.245774 UTC, Dec 27. Original child start record 17:41:24.731676,
execution0 receipt 17:41:49.611681 (24.880 s), full driver 457.939 s.
Both original replies were composed after inspecting the actual request and
accepted once; story, guardian journal and autosave joined, input qualified;
no repair. This receipt joins observed child exit and output EOF; it is not
an independently timed child exit. Third through fifth, heavy journal
release phases, normal shutdown and cold Load are not yet qualified.

Third actual original turn `f319d48b7cbb4567b5607f8c43f335ad` confirmed:
canonical-write holder 40.000137 s, same inode/bytes; released at
17:43:11.191762 UTC. Child start 17:44:35.116680, execution0 receipt
17:45:25.772473 (50.656 s). First helper close 17:45:10.235651; preflight
close 17:45:13.709888; six writes closed 17:45:15.055197–22.667777;
witnesses 17:45:23.563590; completion 17:45:25.731004. No dedicated sharing
frame in that child (holder had already released). One original reply,
story/journal3/autosave/input joined, total driver elapsed 702.967 s.
Fourth request `d61384b914264c25a314e867ce691aac` is in progress: independent
Main and canonical holders 55.000690/75.000256 s released unchanged, then
separate actual journal holder verified occupied at 17:48:41.936300 UTC.
The one current response was published at 17:48:42.934681 and child start
17:48:42.989450. No fourth receipt or acceptance yet; do not replay.

Fourth actual original turn now fully accepted. Journal holder result
17:49:57.024649 UTC; 75.022524 s, same inode/bytes. Joined execution0
receipt 17:51:11.617779: 148.628329 s from child start, 74.593130 s
from holder result. Helper close 17:48:46.093225, sequence52 dedicated
sharing progress first17:48:49.626580/last17:50:52.666951 (91 frames,
123.040371 s). Preflight close17:50:53.128626, 56.103977 s post-release;
six writer closes17:50:56.304921–17:51:06.688701; final witness at
17:51:08.116698; terminal helper close17:51:11.509351 and execution
receipt 0.108428 s later. These are observed original scope close/receipt
boundaries, not independently measured child exit or output EOF.
This heavy live case matches the 123 s accumulated wait plus measured
18.489 s from preflight close to receipt; old 187.005 s post-release
interval was not reproduced, and its original raw trace was lost.
The actual client joined one original answer, story4/journal4/autosave4,
input qualified; driver elapsed1070.602 s. Fifth dispatched next, not yet
accepted; shutdown and cold Load not yet qualified.

Fifth live request `345e5a576b4e4992a313a3498e926529` completed once:
child start17:54:24.210382 UTC, execution0 receipt17:55:09.716198;
full client driver elapsed1352.201 s. Final story five, guardian journal five,
no repairs; final autosave SHA
`52c51b38d5313c25601d4624facee2a076ae77d76bc1ce555dd1770bd8174df1`.
All five independent actual player actions and originally authored relay
responses accepted once, each story/journal/autosave and returned input
verified. Entire live driver PASS (1356.185 s), one original shutdown
receipt stopped-within-scope, durable Stopped, client/bridge/daemon exit0,
EOF and terminal settings restored; guardian ECHILD, driver0, emergency0,
failures0, deadline false. No external provider dispatch. Raw local only.
Cold Load from an independent copy of final archive is next. No browser or
native Windows qualification; remaining direct-boundary source review,
independent review and #1516 consumer integration remain open.

Independent final archive cold Load PASS. Exact archived turn5 story
`01ec483e548bfc9b6ec9c707def70c2cd476357c541357ac4c3b05c17a59c5e9`
(4642 bytes) and guardian journal
`2e0c1a31f0c2ecdffb0a104c2ed3c362d961229b26bd624d13a81e9d3a310a25`
matched the new isolated loaded state; archive unchanged, exact soul/realm,
current player prompt, no pending/request/ready or new player action. The
cold fixture deliberately stopped after restoring the prompt (exit143,
termios restored), not a second normal game exit; the original full game
already proved normal exit0. Initial separate cold attempt under TERM=dumb
failed before selecting an archive: actual selection prompt required ANSI.
Fresh independent root with TERM=xterm-256color, same exact archived bytes,
all 481 runtime pins and unchanged cold-load script, passed. This is a
fixture environment correction, not a production contention defect or
additional game action. No false claim that every possible contention path
is corrected: continue remaining source-boundary causal verification and
browser/consumer testing before independent issue acceptance.

### Next bounded causal block: held direct validation source continuity

The existing real remote-Main response-validation positive holds inventory
through release, but its direct typed read does not yet pass `OriginalRead`
to the common constructor. Establish two independent Linux cases in the
same category: physically occupy the exact held inventory; reach its second
open hook (proof first open waited), then displace original and either leave
name absent or install identical bytes while original holder remains open.
Observe the direct typed read separately from public validators which may
translate an exception into a rule. Expect identity refusal, no substituted
DATA or false absence, unchanged held bytes and confirmed original remote
close. Preserve positive actual public validator test. If the tests reproduce
wrong bytes/absence, integrate the existing common `OriginalRead` witness in
that eligible bound read only, retaining current logical owner checks. No
new cache, no retries of effects; physical/owner checks must remain fresh.
Do not generalize inherited/ambiguous raw fallback before separate evidence.

Causal RED on test-only `bf86ad50`: actual bound original remote Main
fixtures had exact physical hold, second constructor hook, independent
same-byte replacement/disappearance while held, original displaced bytes,
Main and expected name state intact and exact confirmed remote close. Both
returned DATA incorrectly: replacement returned 322 characters, missing
returned null; neither refused. Existing unchanged public validator control
passed. Fresh build241.39 s/89 warnings/0 errors; PlanOnly three exact cases,
13.616 s; official run 1/3 PASS, 2 intended FAIL, 48.087 s, no skip/duplicate/
timeout and cleanup complete, run
`20261227-130830-986-103-37385cac85ab4ea4bd4658ca01db7938-categories`.
Candidate: reuse existing original leaf witness through common validated
FileStream constructor only for exact already-admitted remote Main, verify
opened name/descriptor on completion, refuse absence after a held original.
No new cache, no authority reuse, no extra payload read. Current unbound and
ineligible inherited routes unchanged. GREEN and affected controls UNRUN.

GREEN on candidate `43023bf8`: corrected fresh unit build269.73 s, 89
warnings/0 errors. Initial shell argument joining two categories was refused
as an unknown literal before any workload; corrected to an explicit PS array.
PlanOnly 2 descriptors/5 cases,20.427 s. Official selection
`gm-main-bound-direct-validation-sharing` and unchanged
`gm-direct-response-validation-sharing`: **5/5 PASS**, zero skip/duplicate/
timeout, owned-tree cleanup complete, 72.060 s; run
`20261227-131527-632-104-a34c04c25dbf4776ad95127b75de4b43-categories`.
Both negative real remote host scenarios reached the same second attempt and
actual replacement/disappearance with held original bytes and exact Main;
now identity refusal before payload consumption, exact original close and
independent owned cleanup. The unchanged bound public two-rule validator,
unbound NPC and inventory controls remain green. No new storage cache or
unnecessary duplicate full read; existing witness carries only fresh physical
identity within an original read, not DATA or command authority. No native
Windows, whole-feature assertion or post-candidate live rerun. Independent
review remains open. Next assess standalone launcher Main-stop identity and
actual relay capture/pre-reservation physical read boundaries with causal tests.

### Next bounded causal block: maintained Python relay game witnesses

The production terminal relay reads mutable game witnesses with raw Python
open/read during original Enter capture and before its one response reservation.
On Linux a raw open does not observe the cooperating .NET FileShare.None flock;
a proper read must not publish a queue or reserve a child during that actual
hold. Add four exact real PTY controls to existing transport category, all
independent roots: held input during capture, held pending authority before
reservation, same-byte replacement during that hold, and close while waiting.
Require one original successful post-release execution or no reservation/child
on original name replacement or prior close; old holder remains unchanged.
Inert helper checks transport/ownership only, not live game acceptance. No
production change before observed causal RED. If verified, share the existing
Python ContentionWait for real OS sharing at the mutable-game-witness reader,
keep immutable queue packet reads and execution gate distinct, retain original
name/descriptor through wait; do not hold queue reservation during wait. Avoid
a repeated full copy of the captured game source by using its already-read
bytes for the exact queue witness and payload. No new limits or cache of
authority; packet bounds and original terminal/close semantics unchanged.

Causal Linux RED: original source at `a4b6f8d8` advanced before the actual
held game witness was released in all four new PTY capture/reservation modes.
Two additional independent real worker-answer modes on an extracted exact
old relay (held publication and close), and capture-close, reproduced the
same premature advance. Each actual independent flock was witnessed; seven
driver REDs, actual guardian ECHILD/emergency0/failure0/deadline false.

Candidate uses a shared `read_original_witness_bounded` on mutable game
witnesses for terminal capture, reservation and worker read/revalidation.
Linux acquires real shared flock before reading; Windows exact native
sharing-open error 32/33 and 128-bit file identity (native execution UNRUN).
Stable held name/descriptor checked before/after data; same-byte replacement
and disappeared originals cannot become substituted input. The existing
Python ContentionWait owns schedule/cancellable waiting, no callbacks can
repeat an already-published packet. Immutable queue reads remain unchanged;
no queue gate or payload-authority cache during witness wait. Actual Enter
can show Working before queue creation; capture publication and close now
serialize only after original reads. Prior close cancels without starting a
child or reporting a failure. Reuse already-read source bytes for capture
SHA/payload and parse input/pending once; worker no longer retains unrelated
witness buffers. Fresh physical owner checks are kept; no new file-size bound.
Seven focused actual PTY/worker controls now pass directly under native
host-guardian (driver0, ECHILD, emergency0/failure0/deadline false); first
candidate had two positive consumer exit1 due preexisting inert fixture
missing the fixed consumer's `Invoke-BoeHelperScope`/hash functions. Only
the transport fixture was corrected to provide its inert scope/hash API,
retaining real physical source checks and actual child/once assertions.
These are local transport tests, not gameplay or Windows evidence. Next
fresh official selections transport, reusable worker, production bridge and
actual repair controls; independent review pending.

Official relay candidate GREEN at `0168f8a0`: fresh unit build275.95 s,
89 warnings/0 errors. PlanOnly 4 descriptors/45 exact cases22.586 s.
Official four-category run **45/45 PASS**, zero skip/duplicates/timeout,
complete owned-tree cleanup, 271.731 s, run
`20261227-133157-183-423-1a573a66f0bf445187046b2152da9cc7-categories`:
3 real repair, 20 reusable worker contracts, 3 relocated production Bridge
neutral consumers and 19 transport/driver checks (including seven new actual
held-source tests). No external provider or native Windows test. Previous
single-write/real five-turn evidence is explicitly on pre-candidate source;
a real consumer rerun and independent review remain needed. No raw evidence
committed; no new cache or performance-speedup claim.

### Next bounded causal block: standalone launcher stop expectation

Actual PS exploratory probe held original Main record, observed real
constructor wait, then renamed original and substituted a distinct valid
run/generation. `Get-OriginalMainStopExpectation` selected the replacement
while original holder remained open. No IPC or PID stop performed. Add
actual source launcher tests: unchanged release; distinct-run replacement;
same-byte replacement; disappearance; retained originalClose identity bypass.
Do not mint a new stop identity after waiting. Candidate direction is to
route only standalone record read through a read-only existing .NET helper
mode, sharing the real C# OrdinaryContentionWait.OriginalRead witness and
bounded Main codec, not duplicating native file-ID logic in PowerShell.
Do not touch existing retained browser/daemon participant identity, dispatch,
physical stop, or PID fallback semantics. Fresh binding after a held
original is forbidden. No new cache or duplicate full read/parse; retain
current root comparison and actual IPC admission as distinct steps.

Repeatable direct actual launcher fixture: release, missing and retained
controls PASS on test-only `8136dad8`; distinct-run replacement and same-byte
replacement RED selected a stop expectation while the original held handle
remained open. Original bytes verified; no IPC or PID stop. The new candidate
keeps the retained identity path unchanged. For standalone observed record,
local `--gm-main-operation --root <root> --stop-expectation` reads only the
bounded Main metadata using the existing C# OriginalRead witness and actual
common ReadBounded core, one codec parse and fresh opened-name/descriptor
checks. Actual sharing only invokes the common schedule and typed original
wait progress. Native PowerShell pipeline consumes progress and a single
result before the unchanged root check; no new owning operation, mutation,
PID or IPC from the helper. Explicit record refusal cannot fall into a
legacy stop. No extra cache; shared existing ReadBounded callers retain
previous behavior. Candidate GREEN/impacted Linux launcher controls UNRUN;
native Windows runtime still unqualified.

Standalone candidate `0df0828d`: fresh unit build323.46 s,89 warnings/
0 errors; direct actual launcher fixtures **5/5 PASS**, including both prior
wrong-target REDs. Exact qualified original remains held for replace/missing;
no IPC or stop issued by fixture. Official initial selection planned 24 cases
in 3 descriptors (19.598 s), but launcher category reported 9 PASS/4 FAIL of
13, 154.305 s, no skip/duplicate/timeout, cleanup complete; run
`20261227-134712-855-558-4882e28c92974838abeae7c7a6029329-categories`.
Five new launcher cases passed. Two existing fixture routes explicitly
hardwire NamedPipe/AF_UNIX and hit actual restricted socket errors 13/1
in this Linux environment; two existing daemon launch fixtures did not
reach Waiting for turns within their old 12-second observation bound.
Do not claim these four passed or attribute all to source change; use the
existing verified FIFO connector and separately diagnose startup timing,
not security bypass. The remaining 11 cases were unrun in that initial
selection and then executed unchanged: metadata-ordering and original
stop-CAS **11/11 PASS**, PlanOnly17.949 s, run59.236 s, no skip/duplicates/
timeout, cleanup complete, run
`20261227-135058-014-104-d30c5527ab7149f8bb562577cde9c620-categories`.
No full launcher category, native Windows or post-candidate game acceptance.

Independent fresh-context review of c5b59205..9ba84c9f: C# direct reader
bounded accepted; two Important relay findings to address before accepting
Python slice. Windows metadata-only handle share all is correct, but data
read must share READ only: a writer with FileShare.Read otherwise permits
reader while still mutating. Native Windows test required, not available
here. Also capture gate can be busy after all source reads; current original
Enter stays on READY/full draft until gate publication, contrary to bridge
15-second submission observation. Actual two isolated gate modes on prior
source reproduced missing Working during the real held gate with ECHILD/
driver1/no emergency/deadline. Render Working immediately upon valid original
Enter while keeping exact draft private, before any source/gate wait. Add
real gate hold >15 s with fresh empty composer/Working/no early queue and
exact one later execution, and close-wins actual gate serialization.
Source-held close tests should call the actual public request_close rather
than write raw marker, to demonstrate no inversion. Reviewer inherited
available configuration, did not modify or build; whole-issue review open.

Review follow-up test-first gate modes: old exact relay `9ba84c9f` both
actual gate-held/close frames remained READY+original pasted draft beyond
3 s, causal driver fail with guardian clean, no actual queue publication.
GREEN gate-held mode will hold 16.25 s (longer than bridge observation
budget), require fresh Working/empty composer within 3 s, no early queue,
then actual one publication and child, and close-wins counterpart. New
native-Windows-only actual writer FileStream(ReadWrite,FileShare.Read)
control requires Python data reader to report actual sharing and return
final same-original bytes only after writer release. Linux cannot execute
this native test; compile/discovery only. Existing three source-wait close
controls use the real public close API now, retaining held source during
its actual gate acquisition and cancellation. No new production edits
in this test-only checkpoint.

Review correction candidate: valid original Enter renders Working before
all source or queue acquisition; exact draft bytes remain private until
single protected publication. No additional prompt/dispatch/retry or early
acceptance. Windows metadata probe retains SHARE_ALL, while GENERIC_READ
payload handle now shares only READ, like existing C# FileShare.Read.
Two actual gate controls now PASS directly (held16.25 s, observed Working
before deadline, no queue under gate, one later execution; prior serialized
close no queue or child). Three actual source-held `request_close` tests
also PASS directly through public gate. All five Linux guardians driver0,
ECHILD, emergency0/failures0/deadline false. Native Windows test UNRUN.
Next fresh official impacted relay categories and native-Windows source
compile/discovery, plus re-review; no whole-feature or live claim.

### Relay correction qualification; launcher fixture follow-up (WIP)

Candidate 92ed03d34396673ce9e9c5f0411ae303b62f45b3: fresh unit
build 347.87 s, 0 errors / 89 warnings. Official Linux four-category
selection completed all 47 cases (3 + 20 + 3 + 21), 47 PASS, zero
skips/duplicates/timeouts, runner wall 352.543 s, complete owned cleanup.
Run 20261227-140229-701-514-8ac2b8ac55e54894adaf367f7ce96ea5-categories.
Independent corrective review accepted immediate Working and exclusive
reader semantics; native Windows eight cases compiled and selected only
(PlanOnly 18.222 s, zero executions), not native qualification.

Separate ordinary launcher fixture correction addresses the four earlier
adverse cases: use shipped existing --gm-bridge-request with exact
published FIFO status and correlated response, or existing typed
BridgeTransportConnector in the relocated consumer driver; no socket
bypass or automatic request replay. Original daemon startup observation
gets a 50 s protective bound, its manifest must contain exactly the 18
current resources and matching shipped/session paths and bytes. Native
guardian budget 70 s applies only to the named ordinary modes. Existing
production code and default selection unchanged. New fixture execution
is pending; earlier adverse results remain recorded above.

Official fresh launcher build at 6a7ca653 (251.80 s, 89 warnings, zero
errors); PlanOnly 13, executed 13, 12 PASS / 1 FAIL, no skips or duplicates,
runner 135.344 s, complete owned cleanup. Run
20261227-141502-581-102-d101552d7c58490ebec1474b64b5fe9c-categories.
Former failing ordinary launcher passed in 11.110 s; daemon launcher and
direct daemon passed in 27.652 and 28.777 s respectively, exact 18 shipped
context resources; all three guardians ECHILD/no emergency/failures/deadline.
The fourth reached genuine FIFO, actual console health and three closed
original pins, then hit the old 8 s daemon-consumer child deadline. Its
original retired; guardian ECHILD, no emergency/failures/deadline. This
is still a failed test, not a passed daemon-consumer contract. The fixture
executes five helper connections plus dispatch/retained/unknown controls;
extend only its child deadline to 50 s, original neutral fixture lifetime and
guardian to 90 s, and retain child stdout/stderr plus measured elapsed on
timeout. No production behavior or user-game timeout changes. Fresh
execution is required, not a retry of any original command.

Fresh 1862f172 launcher regression 12/13 again (unit build 229.84 s,
89 warnings, zero errors; runner 99.289 s, all 13 executed, complete
cleanup, no skips/duplicates/timeouts, run
20261227-142240-591-103-74057a8996b84ae2ade9ffa7e0d10387-categories).
Daemon child completed in 37.812 s but the driver's delayed check of
retained ClosedObserved failed. All five serialized closes carry the
same original identity, outcome Completed, closingFailed=false; actual
QTE completion status nevertheless had errorCount=1. Exact fixture
source/review found omitted Read-QteDaemonEligibility and no-op logger
hid the caught missing-command failure. Its four dispatch observations
also ran outside the real participating context, redundantly creating
helper operations and possibly evicting old closes from the existing
32-record terminal retention. Do not widen retention or hide the error.
Test-only correction uses the exact absent real request/ready names,
actual QTE eligibility and ready definitions, zero error/debt and
positive status checks; four actual dispatch observations use existing
participating consumer scope as in production. Verify 5+4 distinct IDs,
same owner, Completed/no closing failure and actual retained ClosedObserved
before success. No caching required: reuse actual original scope, retain
fresh observations, do not duplicate helpers or game/model work. Earlier
negative run retained; new wiring UNRUN.

Separate causal candidate test: actual Browser original PlayerStateFiles
item_bonds validator receives a current same-turn Common item absent from
its signed pre-turn inventory. The test requires unoccupied rejection,
then independently holds original inventory bytes during the item_bonds
read with actual constructor sharing HRESULT/identity and release, and
requires the same rejection, no bytes changed and completion after release.
Typed scheduling callback disables source cache (does not grant ownership).
No production browser fix or RED claim until actual test executes. New
single category is explicit; all old entries retained.

### Confirmed browser direct-read RED and bounded candidate

At eb64eac2, unit build 114.79 s (89 warnings, zero errors), integration
build 67.38 s (124 warnings, zero errors). Combined PlanOnly 14; actual
browser leaf ran first and failed before launcher selection: 0/1,
runner 23.681 s, complete cleanup, run
20261227-143010-395-155-27a134a24e49431b91ffe1d4f2cf9d5b-categories.
Baseline exact Common bond issue present; actual independent classified
sharing from an occupied original after inventory scan, unchanged tree
and physical identity, then **the exact issue disappeared**. Two
unrelated existing item-contract issues (persisted existedId and
accessoryForSlot) remained; this is causal validation-rule loss, not
proof that the entire malformed fixture or a valid accepted turn passed.
No more valid pre-seal permanent-ID source is fabricated just to remove
those issues; direct exact-data controls use the real original scope.

Separate launcher rerun on the unchanged candidate succeeded: 13/13,
58.568 s runner, all executed, no skip/duplicate/timeout, cleanup complete,
run 20261227-143119-253-7-4989bf6a633e42a38843eae905b1e3a3-categories.
Actual console 3 original ClosedObserved pins, daemon five initial + four
dispatch, all 12 retained distinct Completed/ClosedObserved. Genuine
QTE absent status running, zero error/turn, no diagnostic debt; scoped
retired, guardian ECHILD/no emergency/failure/deadline. Console 1.688 s,
daemon 9.106 s, prior 37.812 s fixture measured different scope/work;
do not claim game speedup. Independent review accepted wiring and test
causality source; native Windows remains unrun.

The new production candidate changes only common direct validation
source admission, not item-specific code: a processing, non-cleanup,
already authenticated original browser scope with exact manager,
participating Main/generation, original stage/pending witness, and no
ambient physical/worker scope may use the existing ordinary constructor
and OriginalRead identity/backoff. Revalidate existing browser owner
before access and across actual sharing; quiescent owner permits null
ActiveGeneration only under the exact original condition. Never acquire
a new write/recovery lease or infer authority from raw file contents.
Keep remote direct and unbound semantics, do not remove ambiguous
inherited-lock refusal/fallback through an unproven retry. Only the
exact FileStream constructor sharing admits a wait, no read-body or
command replay. New actual browser-direct cases retain released original
bytes or reject same-byte replacement/missing under held original.
Negative tests intentionally alter only their disposable owned fixture
and restore original name/identity. No extra source cache; original
owner/stage and inode are fresh fences, not cached authority. New
candidate not built or run yet.

Fresh 2b593fcd integration build 124.20 s, 168 warnings, zero errors;
unit incremental build 34.32 s, 45 warnings, zero errors. Official
three descriptors/9 cases all PASS (browser 4, unbound direct 2,
bound remote direct 3), no skip/duplicate/timeout; owned cleanup complete,
runner 76.873 s; run 20261227-143857-318-155-13d2714b38514a8ca1f03da2ff744949-categories.
The unchanged causal bond oracle is green and actual same-original read
recover/refuse controls passed. Independent review nevertheless found an
Important additional duplicate acquisition: browser.ValidateOwner first
validates exact Main, then Condition.RequireCurrent reopens Main raw
after observing generation. A hold at that second constructor can
still hide DATA. The new test-only stopped original browser fixture
synchronizes a real generation hold, actual common wait progress, a
separate Main-record hold and release. It retains real browser stage,
generation and stopped Main proof; synthetic stopped receipt is only
fixture setup, not a live active-Main claim. Test first, then fix only
the common owner observation, preserving freshness and no recovery/replay.
Direct replacement/missing controls now synchronize to the second real
before-open callback, proving the first actual sharing attempt preceded
mutation instead of relying on timers. Review also requires rejection of
closing/closed remote ancestry for newly eligible source reads.

Separate ordinary backup prepared-guard test-only cases exercise real
create, restore source/target and cleanup before-effect revalidation.
The existing mutation-boundary callback is reached after initial
capture+guard and before the second guard/intent: actual independent
held file, no publication before release, exactly one original commit.
Existing initial before-image cases remain. No production backup
change or causal claim until actual test execution. The two fresh
candidate findings are not yet resolved.

At 6b5a9581, exact clean remote clone readback verified; integration build
131.85 s/168 warnings and unit35.01 s/45 warnings, zero errors. Official
browser 4 PASS/1 FAIL, all 5 executed, 27.310 s runner, complete cleanup,
run 20261227-144553-520-102-a0277524cc6941e08a78b95563f9d9b5-categories.
New stopped browser overlap failed at actual raw FileStream Main record
constructor in GmSessionRunPersistence.ReadBoundedCore →
BrowserOriginalMainCondition.RequireCurrent → ValidateOwner → direct
reader. Generation wait progress had already installed independent
classified Main hold; target unheld. Synchronized direct negative
controls passed. No fabricated sharing exception.

Separate backup guard RED: 6 PASS / 4 FAIL, all 10, 41.318 s,
complete cleanup, no skips, duplicates or timeouts; run
20261227-144631-121-487-fec42bb5edd745878e61f24805d8bd9f-categories.
All initial before-image controls passed. All four prepared-guard cases
(create, restore source, restore target, cleanup) completed prematurely
while an independent classified file holder still occupied exact member
at the 3 s assertion. The previous assertion aborted before capturing
task error or publication counters; do not assert an unobserved exact
exception or side-effect result. Source shows the next prepared callback
uses raw File.ReadAllBytes before the intent. New test asserts actual
zero intents/commits, bytes and generation before the early completion
assertion, and exposes task.Exception on a premature completion.

Common correction candidate (UNBUILT/UNRUN): authenticate the exact
processing browser frame and existing logical owner, reject closing/
metadata/retired remote ancestry, fresh physical generation precedes
one existing exact Main record check. Active scope compares same active
identity and lets existing remote/local owner validate its real record;
quiescent guard supplies the existing fresh guarded-record observation
for exact expected absence/stopped proof. Only exact tagged final-record
constructor can defer to the browser-owned common wait; no duplicate
raw record open, cached owner, new lease or command replay. Remote
default unchanged; new independent browser route defers to outer loop
to repeat physical generation and frame proof each actual retry.
Existing generation reader opt-in for already authenticated direct scope
retains occupied identity and rechecks the original scope through actual
wait; general seed behavior unchanged. Added same-byte generation
replacement test via real wait-progress observer, restoring owned fixture.

Backup correction uses existing streamed exact image matcher at both
pre-effect fences for ordinary lease route. Hash immutable captured
before-image bytes once within this backup operation, then fresh length
and streaming SHA for each member/source-only guard; no second full
payload buffer and no cache of authority. Existing publication and
journal-member digest checks retained; no claimed CPU speedup. New
matcher opt-in uses original occupied identity witness, FileShare.Read
as old File.ReadAllBytes on Windows, exact current named/descriptor
identity at admission/completion (existing other matcher consumers
retain defaults). Exact sharing only with original existing lease,
generation and command progress callback binding; no recovery or intent
during that wait. Restricted browser/worker backup route unchanged.
Added actual prepared source same-byte replacement/missing controls
using original holder and progress callback, no intent/commit before
refusal; no native Windows result. Independent review prompted native
sharing and remote nested-wait corrections before qualification;
fresh review and tests still required.

Independent re-review of d6a62f34 accepted previous Main retry/Windows
matcher corrections structurally, found one compile blocker: missing
third Action parameter on the existing generation wait method declaration.
Fresh build confirmed CS1501/CS0103 (three errors, 17 warnings, 39.83 s),
no test execution. Correct declaration only; source and reported earlier
RED/GREEN evidence preserved. Rebuild exact corrected WIP, then verify.

Corrected 51ed71ac builds: integration125.44 s/168 warnings, unit36.79
s/45 warnings, zero errors. Fresh official browser 6/6 PASS, 27.333 s,
run 20261227-145551-557-104-8c4576a42a404d5a80aa71951ca2aa4f-categories.
Fresh ordinary before-image/prepared guard 12/12 PASS, 42.443 s, run
20261227-145628-057-517-ba3dd5031d5b440fb9854f676f8dd6ef-categories.
Both complete, no skips/duplicates/timeouts, all owned cleanup. Actual
Main generation-overlap waits successfully, same-byte generation and
inventory replacement refuse; all four originally RED guard rows and
both new changed-original guard rows pass, no premature publication.
Separate related regression: 12 descriptors/97 cases all PASS, no
skips/duplicates/timeouts, owned cleanup, 235.221 s runner, run
20261227-145751-203-154-f797e9db4c2d4a86a74eb065cf46c0d0-categories.
Coverage includes bound/unbound direct, browser original/borrow/
freshness/mutation fallback, common policy, ordinary retained Main and
backup API/boundaries/existing API/publication. Native Windows unrun.
Fresh source review corrected only compile declaration after d6a62f34;
no additional source blocker in the bounded corrected review.

Continuity check: the same already demonstrated duplicate raw Main
acquisition remains in the existing independent processing browser
World reservation entry, because its general ValidateOwner has not yet
been consolidated. New test-only variant shares the genuine generation
progress→independent stopped Main hold, enters actual World physical
reservation, reads one source, proves original frame/end/debt and closes.
It is intentionally not a mock or fake owner. Test-only UNRUN; do not
claim a known failure until observed. If confirmed, share the common
independent owner route across same authenticated processing entry
instead of another localized retry; leave ambiguous physical/worker
wait eligibility unchanged. Fresh live browser and console remain due.

At e6b189e0, fresh integration build141.71s, 168 warnings, zero errors.
Official browser 6 PASS / 1 FAIL, all seven executed, complete cleanup,
33.658 s runner, run
20261227-150504-363-432-ace7fe2c5b254fc0887aab974139410e-categories.
New World entry genuinely reproduced same raw Main FileStream exception
during authenticated generation→Main overlap, at
BrowserOriginalMainCondition.RequireCurrent → ValidateOwner →
BeginWorldValidationRead line31 before creating the reservation. Earlier
six direct and generation controls remain green. No physical lease was
held by the newly entered World route before the failed acquisition.

New bounded common consolidation (UNRUN): BrowserOriginalOperationScope's
ValidateOwner and direct reader share one processing-original independent
eligibility and same staged/pending/current exact frame proof, no closing,
metadata, remote retired ancestor, ambient physical or worker authority.
Eligible ordinary World entry now reaches the same existing fresh Main/
generation wait, not another localized exception loop. Construction,
preprocessing, cleanup, actual held physical/worker or foreign/ambiguous
ancestor keep former validation sequence and no newly indefinite wait.
Independent review requires this boundary distinction (do not move
generation before a legacy opaque unbounded owner wait). World full
original frame/read/end/debt/owner-close proof remains unchanged.
No source data caching or authority caching; eligible owner has only one
fresh generation/record acquisition per attempt, rather than duplicate
raw Main. Fresh exact test and related unchanged source controls needed.

Independent review of ca3d33b3 found two eligibility widenings before
execution: same canonical root is not the same issuing FileSystemManager
instance, and BeginCleanup calls ValidateOwner before Cleanup becomes
true (actual after-effect admission). No tests of that broad candidate;
compiles only (integration130.69 s/168 warnings, unit37.02 s/45
warnings, zero errors). Narrow shared owner API further: new wait is
explicit read-only opt-in solely at actual World reservation entry and
its lease-free after-close proof (same manager) and the common scalar
direct reader. Require exact issuing manager for current frame AND
captured original owner; same-root foreign/inherited manager follows
existing fallback, not new authority. Default ValidateOwner (including
cleanup, phase publication, construction/seal, physical read and worker
paths) retains previous sequence, regardless of Cleanup flag.
No changed game contracts or cache. Fresh exact tests and final
postcandidate live run pending.

Final bounded read-only consolidation 8d9931a4: independent re-review
confirms both eligibility fixes; no further blocking source finding.
Integration130.15 s/168 warnings, unit34.32 s/45 warnings, zero errors.
Official 11 descriptors/36 cases all PASS, runner116.608 s; all cases
executed, no skips/duplicates/timeouts, complete owned cleanup.
Run 20261227-151311-092-154-f61e14cae25c4400942d4d1b77a6c608-categories.
All seven actual direct+generation+World overlap controls passed,
including exact original World entry and subsequent physical read/end/
close. Fresh borrow, causal crossrefs/meta, mutable readset drift, failure
close, freshness, mutation fallback, original owner and bound/unbound
direct categories passed. Narrow read-only same-manager explicit
opt-in only; default cleanup/physical/worker remains unchanged.
Earlier 12/12 ordinary before-image/prepared backup and 97/97 related
controls at 51ed71ac remain valid for unchanged backup/policy source;
the latest read-only eligibility selection requalifies the affected
browser/direct routes, not whole branch. Native Windows runtime unrun.

Next final native five-turn stress from this exact production source,
maintained generator/guardian and relay (no provider/API). Independent
Main75 s, canonical40 s, paired canonical75/Main55 and journal75 holds,
one current GM-authored answer per original, exact accepted story,
journal/save, restored input, one retained original shutdown, clean
descendant/stream/terminal closure. Author actual replies only after
reading each current request. Cold Load independently checked if any
new issue. Do not claim live PASS until final native proof. Local
Firefox standard distribution and BiDi local smoke exit0; older
verified frontend archive matches only unchanged #1596 frontend tree,
not #1516 feature frontend. Keep raw diagnostics out of Git and do not
dispatch hosted CI. Separate #1516 real browser reviewer/live-world
qualification remains after this infrastructure work.

### Final fresh native live stress started (WIP)

Actual clean GitHub recovery of 3fa13964
(tree 9a755dc73e280198d83e013e0486a5ed2f920317), production source
identical to accepted 8d9931a4. Fresh Release client and bridge runtime
client DLL both cc7d7a64821b544c7827c57e54de8a9d3996e1ca42b34a4b1ad758136ed60f07,
481 runtime + eight maintained relay pins, exact manifest
b883d329145200bd706ad7fe921769fecd8924e6471d439661fd7e1ae3a2ea3c.
Independent fixture guardian/maintained driver built; actual ordinary
fresh game with configured local FIFO relay, no external model API.
First original session 57f9b27f-f430-42f3-a51e-e2c2f1a32102,
request 8c595ce6f48341708c3a6274d242a83e accepted once at full driver
197.091 s; story/journal1/autosave and return to player prompt joined.
GM's first answer triggered two genuine authoring errors (first-person
memory and strategy benefit/risk formatting). One same-request repair
changed only current journal summary and debug strategies; original GM
and repair consumer both executed once, exit0/I-O drained. Narrative
unchanged; no additional gameplay action or mechanical effect; this is
not a first-pass-authoring claim, nor evidence of sharing failure.
Story SHA311db5706455f57e4cedf081de95f61b199eebd0fc6a3693fde0c0b5de114214,
journal1939aaee1dc08329aef252be309cf1f321710f73046574b592270f8e8ce1c6d0,
autosave76f07a5bfdd5dba61eddacead3feefdd9d97c781df97e093b6576d42aa362ce1.
Second original action next: independent Main record holder exact inode
and bytes observed, duration75 s planned, outcome and turns2–5/normal
shutdown not yet qualified. Do not replay a submitted action.

### Final native stress: second and third originals accepted (WIP)

Same original session, second request cef7d9c3d4744a75a378eeec059d54e1:
actual independent Main record holder 75.000119s; same inode and bytes.
One genuine GM response, exit0, child exited, I/O drained, no repair;
accepted story/action and autosave, journal2 and returned prompt.
Cumulative driver421.195s. Story72198c9df67ecaeea57e81025aae0fd8f2752b7c92ff642174523734579a0491,
journal57314ae71af73359507f2d93d6ad47d3aa2a6d2afaf5637fc0ff79379e0ffcb2,
autosavee22f11a747f8e7ad535dc169f34f52b98135a2d9fba1fb80e3559117324d3f0b.

Third request 8af8c9c3fdb642a2bf3197e9d7bd471b:
actual independent canonical-write holder 40.000354s; same inode and
bytes. One genuine GM response, exit0, child exited, I/O drained,
no repair; accepted story/action and autosave, journal3 and returned
prompt. Cumulative driver589.195s.
Story6cc05d7244a47221579854beb92a951baeb0cf699001e4d1bbf94ea2c275cdf7,
journal12e9d4554c54f4f954e3e1ae68c8c027e20ace79bfb0ca301e2d07505c9fbcb6,
autosaveb8296c2ab0fbddc6ce9812d9ee90a59a4952a7e4b24232cc6777c2ec7018b502.
No repeated gameplay action or skipped turn. Fourth paired-holder and
actual response-journal contention, fifth control, shutdown and cold
load remain unqualified. No raw diagnostics committed or hosted CI.

### Final native five-original contention stress and cold Load accepted

Fourth request f78c4ba9812d4ff8a0365b9d6712c46d, same original session:
actual independent overlapping Main55.000303s and canonical75.000079s,
then guardian-thought journal75.000329s during the genuine response.
All three holders preserved exact acquired inode and bytes. GM packet
published only after journal holder readiness, consumed once, exit0 and
I/O drained, no repair. Exactly one accepted story/action, journal4,
autosave and prompt. Cumulative driver950.451s.
Story4a485c83954379d44449fe1380f61f2144c9e569a531dee83f92548dff1f4a04,
journal077b6eb946a88cdf4518e284c02dc4b6cab7357f738e031994b6310f60584c4a,
autosavedeafa994446bc8d4d3d39a9006b67a83d26ce6358528b0aeaed56e7e8c34bbd3.

Fifth original request 091f01dc285f4ad7828560d9dd1a02d2 accepted once,
no repair and no imposed holder. Cumulative driver1069.243s. Exact
five distinct requested actions, five accepted stories, five journal
entries, five matching autosave stories, no replay, skip, or duplicates.
One first-turn GM authoring repair (documented above); four later
originals first-pass. All six real consumer executions exit0 and drain.
Fresh native five-turn stress completed successfully in 1072.286s:
ordinary client, bridge and daemon each exit0 with stream EOF and termios
restored, relay closed, one logical stop (owned-native-scope empty),
RPC helper exit0 and both EOFs. Outer guardian ECHILD, driver0, reaped1,
zero emergency signals, failures or deadline. No external provider calls.

Independent cold ordinary menu Load in a new empty fixture with only
the fifth autosave and same exact Release runtime: current player prompt
restored with exact soul and realm, no further action, no pending request,
snapshot or ready artifacts. Final story SHA
91e632a998a3b60a0cdb8c76e297a514401edcf4e4ef53e04f520c03776dc71f,
journal adf1e78ae5aa0807f5976d67044ce566caad9a2ba45ca60e2ae7437c04017311,
archive 68ae2782adeb73838ce8f4310ec46ba1ba6853611d1872a5a8d99804b8f6ada3
remain identical after controlled cold-fixture stop, client143 (not a
normal exit claim for that separate fixture), termios restored. Full
five-turn original session itself exited normally as above. These
qualify the tested native relay/contention/save paths on Linux, not
universal race absence, Windows, mortal living-world semantics or #1516
independent browser reviewer. No hosted CI, no raw diagnostics committed,
no main mutation or issue closure in this checkpoint.
