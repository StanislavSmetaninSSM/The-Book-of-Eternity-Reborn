# Live Linux relay: 1 GiB cold-load controls

Scope: WIP #1553, unchanged runtime source `1c665459`. The accepted-play
parent save was copied with one synthetic shallow lore file of 1,073,741,825
bytes. Its original archive was not modified. No provider API, production
timeout changes, hosted CI, or published raw diagnostics.

The earlier startup attempts included an invalid terminal-input arm. A
smaller control reproduced unintended input before bridge startup; a
standalone console check isolated it to missing terminal cursor reports in
the disposable test harness. The corrected harness records cursor replies
separately from player actions and rejects unexpected activity before the
first authorized turn. This does not establish the cause of an earlier
client process termination.

- **Startup without a game action:** fresh explicit Load, exact lore digest
  and accepted story, original native bridge Ready and daemon waiting, no
  game action or queued request. Original Main shutdown and same-owner
  daemon settlement verified; three terminals exited 0 with EOF and restored
  settings. Guardian reached ECHILD without an emergency or deadline.
  Wall time 55.284 seconds.
- **Separate fresh live turn:** explicit Load and original startup passed.
  One intended player action, one genuine bridge submission, and one new
  GM reply through the local relay. The original execution finished with
  exit 0 and drained I/O. The matching Ready signaled success for turn 2.
  This is not client acceptance: the daemon then lost its original admission
  and exited 1 before an accepted story row or new autosave. The harness
  attempted one cancellation after observing the daemon exit; it later
  observed client exit -9, with sender unknown. Story and both original
  archive digests remained unchanged. The guardian reached ECHILD without
  an emergency or deadline, but normal foreground shutdown did not qualify.

The earlier full 64 and 512 MiB exercises in
[save-resource-gate.md](save-resource-gate.md) remain valid. For 1 GiB,
diagnose the original post-Ready admission before another scale attempt.
A successful relay response alone does not qualify the accepted turn,
subsequent autosave or return to the player.

## Follow-up: accepted 1 GiB turn and late daemon contention

A fresh instrumented run of the unchanged runtime accepted one turn at the
same archive size without repair. Matching Ready at 112.834 s, story append
at 158.316 s, return to the player at 183.290 s. The new autosave kept exact
story and 1,073,741,825-byte lore contents; the input archive remained
unchanged and both temporary copies were absent. Native Main stop and
foreground EOF were observed, but the daemon did not confirm its normal
terminal status. Do not use process exit 0 alone as daemon settlement.

The first recorded late failure was sequence zero of a new ordinary turn
poll, before its body ran. The physical canonical write lock was busy
during post-story cleanup. The main-loop error status publication then
also failed at its own pre-body acquisition under that same contention.
These are distinct from the previous run's unlocalized pre-acceptance
failure. All observed repair-marker reads returned; the two longest were
6.373 and 4.392 seconds. The nine observed exact digest batches each
witnessed 146 paths and took 1.977–2.631 seconds in the large case. No cached
state or broadened authority is proposed.

The narrow candidate keeps the existing Linux daemon guard and opens its
turn-hint poll with the existing verified pre-body cancellation protocol.
Only a confirmed pre-body physical-lock deferral can skip this poll.
Upon fresh admission all original correlation, pending snapshot and
deduplication checks still run. Unknown admission and failures after the
body starts still propagate; no gameplay action is replayed. Unguarded
behavior and production timeouts are unchanged.

The directed RED refused the busy hint because it opened the generic
bootstrap; the candidate passes busy, unconfirmed, guard refusal,
post-body failure and both normal routes. The six existing idle receipt and
status fixture cases also execute those six source-wrapper cases, sharing
their parsed daemon source. The separate native idle Ctrl-C fixture still
failed its daemon settlement oracle on both the exact parent script and the
candidate (same refusal; owned cleanup completed). It is not counted as a
candidate pass or as proof of a regression.

The candidate's separate fresh 1 GiB run reached matching Ready and exposed
a distinct earlier failure: an already-admitted daemon repair-marker read
lost its reply before the late re-poll. The timed-out command asked for
only the exact repair marker, not a lore digest or a write. The client's
subsequent story and autosave appeared, but it reported a failure while
finishing the action and did not return normally to the player. No
immediate harness cancellation was injected after the observed daemon
failure. The candidate does not handle an already-admitted lost command;
neither current trace qualifies full 1 GiB closure. Preserve both causal
stages and diagnose the repair observer separately.

## Fixed-role repair marker observation

A fresh isolated helper admitted the original scope before a separate
fixture held its actual canonical write lock. The old one-path snapshot
reported a missing or present marker in 28–50 ms without contention and
returned the real marker after a two-second lock hold. With uninterrupted
contention it returned a read refusal after 10.453 s, later than the
PowerShell per-reply bound. This reproduces the timing mechanism in a small
real-helper control, not the exact lock owner of the earlier live loss.

The candidate gives the Linux post-Ready repair observer a fixed, read-only
action. Only refusal at that exact native physical lock open returns a
verified no-observation result. In the held-lock control this took 11 ms
with either a present or missing marker; the original operation stayed
open, and a later fresh observation after release read the actual result.
The existing grace polls may sample again only after a known no-effect
reply; if the final observation was deferred, trajectory says "not run",
not "accepted". Missing, present, unknown transport outcomes, request
correlation, and later authoritative repair remain distinct. Production
timeouts, generation/ownership checks, and publication rules are unchanged.
No cached repair data is reused. Focused Linux categories passed 23/23;
nothing here qualifies Windows or replaces the live scenario.

A fresh live 1 GiB run returned all 26 marker replies (22 verified
deferrals). The daemon kept the repair outcome unknown, and the client
wrote the new story and autosave. A distinct later poll then timed out
writing `turn_processing_finished` during post-story cleanup. This run
did not qualify a normal return to the player or daemon shutdown.

For the late write, a direct RED exercised the actual turn function with
an already-observed key: it sent a finish-status write without starting a
turn. The narrow follow-up emits that status only after turn processing
actually starts. A duplicate or absent hint stays a no-op, while an
entered turn still publishes its original finish status. The processing
flag is released even if publishing status fails. The final focused
Linux set passed 23/23, including these three source routes, with no
duplicate test IDs and complete runner-owned cleanup.

### Complete live Linux control

The combined fixes passed a fresh explicit cold Load of the same accepted
world with the synthetic 1,073,741,825-byte lore file. The real local relay
executed one newly authored GM response with exit 0 and drained I/O. No
repair or ordinary re-submission occurred. Matching Ready was observed at
113.427 s, the single new accepted story row at 154.345 s, and the original
player prompt at 180.505 s. All 26 repair-marker requests returned, including
23 confirmed no-effect deferrals; the daemon did not infer an acceptance
from that observation.

Independent post-run checks matched both live and archived lore length and
SHA-256, exact story bytes in the new autosave, both unchanged input archive
digests, and absence of the pending request, pending snapshot, and rollback
siblings. The new autosave's SHA-256 was
`b71a89fd947fee34b7381e3a4b4cbad4f87ab9fd017e52aa60db8b35b2bf84fb`.
Original Main stop and same-daemon stopped readback were verified; all
three terminals exited 0 with EOF and restored terminal state. The host
guardian reaped the owned processes with no deadline or emergency signals.
Total wall time: 184.194 s.

This qualifies the stated Linux local-relay scenario, not all archive paths,
arbitrary save sizes, the unrelated native idle-stop fixture, or Windows.

## GM story catalogue before dispatch (WIP, 2026-12-12)

The ordinary player request built an exact-count story catalogue even though
the GM reminder only needs discoverable paths, realm/incarnation labels and
the existing scoped lookup. The catalogue read the full story as bytes,
decoded it and accumulated every physical line under the canonical lease.
On Linux, the 13,669,305-byte synthetic story required 74,639,880 managed
bytes allocated for this component. The older gigabyte live proof is for
opaque lore and did not exercise this cost.

This bounded change lists the same validated top-level JSONL paths and
display labels without opening story contents for the GM reminder. The
player-facing catalogue still displays exact physical line counts. No new
cache: directory membership and current generation must be checked freshly;
history bytes are unnecessary for this particular projection. The on-demand
search command and the separate continuity hash, append, Save/Load admission,
and cursor transport are unchanged. No new live, review or merge claim.

Verification at source commit `196c1e29`: the previous Linux binary failed
the component control by opening the story once. The candidate opened it
zero times in both 13,350-byte and 13,669,305-byte cases; managed allocation
was 568,448 bytes in either case. The unrelated player catalogue opened
one story and retained the exact count, 4 or 4,096 respectively. The
latest-turn reader independently returned those values without changing
its read behavior. Allocation is a component-level total, not peak memory
or a complete in-game timing. The official Linux category
`save-runtime-story-turn-streaming` passed 2/2, no skips or duplicates,
with complete owned cleanup; fresh integration build had zero errors.
The result does not qualify a new live relay run, independent review,
the 64 MiB archive limit, or the complete large-history path.

## Ordinary turn history digest (WIP, 2026-12-13)

Staging used to load and re-encode the full chat log and each selected
story file just to calculate the client-owned continuity digest. A production
capture control allocated 85,752,936 managed bytes for 16,776,586 bytes of
synthetic former-incarnation history. The ordinary leased route now uses the
same BOM-aware decoding and a stateful UTF-8 encoder with bounded buffers.
Missing remains distinct from present empty or BOM-only input. The original
open, retry, namespace, extent and lease checks remain in force. Declared DATA,
browser-bound and protected routes keep their original reader. No new cache:
the digest is fresh evidence of the original under the current owner, not a
stable object to reuse across turns. This change is not the separate Save/Load
admission, active-story append, relay paging or browser scalability work.

Linux verification at source commit `abe0ff23`: the real leased capture
matched 24 legacy digest cases, including missing, empty/BOM-only, Cyrillic,
supplementary characters, mixed line endings, malformed encoding, and several
BOM-aware input encodings. For the identical 16,776,586-byte file, capture
allocated 1,637,328 bytes instead of 85,752,936. A separate 67,108,865-byte
history allocated 2,188,232 bytes with the same decoded digest as the control.
These are component allocation totals, not peak memory or relay results.
The fresh build had zero errors. The official Linux
`portable-save-plain-rollback-digest` category passed 1/1 with complete
cleanup and no skips or duplicates; its genuine signed manifest retained
the exact expected story hashes and existing rollback behavior. Archive
admission, actual player/GM relay flow with large JSONL, and independent review
remain unverified by this block.

## Canonical story archive admission (WIP, 2026-12-13)

On the pre-change head an actual ordinary Save wrote exact valid history at
64 MiB and 64 MiB plus one byte. The first archive listed and loaded; the
second became invisible and direct Load refused its history on the size
budget. This change exempts only the exact JSONL names the story writer
produces from the per-member and aggregate expanded-data budgets. Archive
structure, raw path validation, length and member digests, detached staging,
and transactional replacement are unchanged. Noncanonical story names,
legacy JSON, and existing eagerly read documents retain their budgets.
No new cache: each archive still requires fresh byte and authority checks.
This does not claim arbitrary ZIP layouts, live relay, Windows or scalable
active-story append.

Linux verification at `61993016`: real Save/List/Load round trips restored
exact SHA-256 and turn 42 for 67,108,864, 67,108,865, and separately
536,870,913 bytes of bounded-row synthetic Mortal JSONL. The last
component run took 18.37 s end to end and peaked at 102,932 KiB process
RSS; that is not a gameplay timing or a guarantee for every row layout.
A same-length content change in a copied archive was refused due to the
original manifested SHA-256 check, leaving the installed history intact.
The two selected official Linux categories passed 12/12, with no skips
or duplicates and full cleanup. Fresh integration build: zero errors.
No hosted CI, live GM acceptance, native Windows, or independent review
claimed by this checkpoint.

### Next bounded slice: ordinary console story append

Use the actual StoryService writer on a synthetic, LF-terminated Mortal JSONL
with BOM, Unicode and mixed line endings. First compare exact before prefix,
one new row, and allocated memory against the old writer; then inject a cut
after publication and before the commit decision to check exact restoration.

Use the ordinary validated read and the existing file-image journal, not a
direct append. Prepare a detached after-image in bounded chunks and derive
both digests from the same copy of the original prefix. Do not introduce a
history cache: the active story is mutable and the current lease, generation,
length, SHA and publication checks are required again for every append. The
existing journal still reads and writes large images; reduced managed
allocation is not an I/O or elapsed-time speedup claim. Check Linux through
the selected official test category. The browser and QTE witness paths and a
real post-Load relay turn are separate acceptance gates.

Baseline at 2ddb7f66: actual StoryService append preserved the exact
16,916,612-byte synthetic prefix and added one valid Cyrillic/Unicode row,
but allocated 311,792,424 managed bytes (830 ms). The regression fails on
allocation, not on row correctness. Streamed candidate and reached rollback
case are WIP until verified; no normal or live acceptance inferred.

The first streamed candidate proved exact bytes and bounded allocation but
left its private copy on Linux. The descriptor-oriented runtime directory
deletion helper called a Windows-only native entry path; use the existing
owned local staging-tree cleanup used by Save preparation instead. This is
an ordinary cleanup correction, not a change to committed journal recovery.

On corrected source `ddb01f5e`, the matched 16,916,612-byte case allocated
4,805,320 managed bytes and preserved the prefix plus one new row. A separate
537,209,882-byte bounded-row history preserved the exact byte prefix and
one new Cyrillic/Unicode row; managed allocation was 4,788,392 bytes.
The append took 33.546 s, and the entire probe took 37.33 s at 67,756 KiB
peak RSS. Both runs left zero staging descendants. These are single runs
in a shared Linux environment, not an I/O or elapsed-time improvement claim.
The temporary after-image and journal still require disk space proportional
to the history. Abrupt process loss during preparation and stale detached
staging reclamation are not qualified.

The final selected Linux integration category
`save-ordinary-story-image-append` passed 2/2 with no skips or duplicates and
complete runner-owned cleanup. The positive case kept the existing
generation, exact BOM/prefix and one new row. The separate negative reached
MemberPublished before commit, restored the exact original prefix and
generation, and left no journal scratch or detached staging file. Both
previous candidate cases had failed on the residual detached file, not
on content or restoration. Final integration build had zero errors.

Next live gate: establish an accepted-playing checkpoint, then prove exactly
one ordinary console turn on a copy with a deliberately enlarged active JSONL
through the maintained Linux GM relay, comparing the original request, the
one accepted row, player prompt, autosave and owned shutdown. No independent
review, QTE/browser validation, main merge or live large-history turn yet.

## Live active-history gate: ordinary seed and cold preparation, 2026-12-13

On exact runtime source `ddb01f5e`, the maintained Linux NativeLineage
driver created a disposable world with the ordinary Elyara preset, then
submitted one real player action through the local bridge and GM relay.
The authored GM answer and one targeted actor-audit repair each executed
and drained with exit 0. The repair named an existing Guardian journal
command; it did not replay the player action or change the scene. The
client accepted turn 1, stored one story row and a turn-1 autosave, then
returned the player prompt. One original-owner shutdown joined the exact
run; all three terminals exited 0 with EOF and restored terminal state.
The host guardian reaped all owned processes with no deadline or emergency.
Total wall time: 280.757 seconds. No provider API or model credential.

A copy of that actual world was enlarged with bounded synthetic JSONL
rows at the old turn number. The ordinary Save producer wrote an archive
with 67,109,392 exact story bytes; streamed member SHA and source SHA
matched. In the first cold arm, the tester's non-ANSI capture did not
support the save picker, so no game action was sent. A separate ANSI PTY
arm cold-loaded the exact archive and rendered the player prompt, but its
package had been incorrectly deployed inside the replaced game-session
directory. Load succeeded; the launcher file no longer existed at bridge
start. No game action was sent. The repeat uses a clean disposable root
and an immutable package outside the Load replacement namespace. A
successful post-Load turn with this enlarged history remains unclaimed.

### Live Linux turn after explicit cold Load (64 MiB boundary)

The external-package arm also identified an independent setup error:
the archive restored the seed run's configured relay command, and that
original queue correctly refused replay. It sent zero player actions.
Each unsuccessful pre-action arm exited under its guardian; none
established normal logical Main stop. For the decisive run the ordinary
Save producer exported the same exact enlarged story under rebased
disposable relay settings and an external immutable runtime package.
No production settings or archive-format code changed.

The real cold console loaded that archive, verified the exact
67,109,392-byte history, and rendered the player's prompt before starting
Main and daemon. One player action produced signed turn 2 under the same
world session and a new request identity. The real local GM relay handled
one ordinary submission and two targeted validation repairs with the
same request: Guardian audit/journal coverage for the client-advanced
profile, then fresh prose after canonical repair. All consumers exited
0 and drained their I/O. This was not a replay, another player action,
manual Ready marker or provider/API run.

The client accepted exactly one new 745-byte JSONL row, matching the
final authored response; streaming verification matched every prefix
byte and the full story in the real turn-2 autosave. The input save
archive digest remained unchanged. Request, terminal and enrolled
rollback work settled, and the player prompt returned. The original
Main acknowledged one scoped stop, daemon settled, and client/bridge/
daemon each exited 0 with EOF and restored terminal state. Independent
guardian accounting reached ECHILD with no emergency or deadline.
No story staging file remained. Driver wall time was 205.399 s, including
Load, startup, writing, repairs and shutdown; this is not a speedup
measurement. Story prefix SHA-256:
`91ee38d7d5b219f72f1ec102eebb24aaf01ab8c7e76865cf7d8965d310802ffd`.

This is live ordinary-console qualification at the old 64 MiB member
boundary, not a live 512 MiB or 1 GiB active history claim. The previous
512 MiB+ component evidence remains separate. Browser, QTE, independent
review, issue-wide acceptance and merge remain outside this checkpoint.

### Linux live control above 512 MiB: accepted state, teardown WIP

A new ordinary Save produced an actual archive from the accepted turn-1
world with bounded test rows added to its active story. Explicit cold
Load preserved all 536,873,452 story bytes. The same world issued one
new signed turn-2 request, the local bridge/relay delivered a newly
authored GM response, and the original execution exited 0 and drained.
There was no provider API, replay or validation repair.

Independent readback from the durable game state verified the exact old
prefix, one 885-byte turn-2 row with the authored narrative, exact story
digest in the genuine autosave, unchanged input archive, cleared request
and Ready, and no detached story stage. The console did render a fresh
player prompt. The daemon logged one canonical-lock contention during an
idle heartbeat and subsequently resumed publishing heartbeats.

The first observer entered its failure cleanup after the matching story
became visible but before the still-running post-append autosave and
player prompt had settled. It sent one Escape; the later genuine player
prompt is visible in the raw transcript. This run does not qualify the
normal original-owner teardown. A separate fresh repeat retains the same
prefix bytes and production runtime but allows 65 seconds in the test
observer for the player prompt after the matching row. This changes
neither a game timeout nor the restore/acceptance oracle.

### Equal-size repeat: daemon recovery blocker (WIP)

The second attempt used the same exact 536,873,452-byte prefix, a fresh
cold archive, a distinct real player action and a new authored GM
response, with only the off-tree observer's prompt wait extended. Cold
Load, same-world next request, original relay submission, worker
exit/drain, matching Ready and exact data checks passed. A separate
readback verified the unchanged real turn-1 row at the head of the
prefix, one 822-byte new turn-2 row with the executed narrative, the same
story SHA-256 in the genuine autosave, and an unchanged input archive.
Request, Ready, rollback copies and detached story stage were absent
afterward. No repair or ordinary replay was sent.

**The repeat did not pass the full live gate.** Before the fresh player
prompt, the daemon logged `Original daemon request or reply unavailable;
no replay`, followed by `IOException; original-connection; AcquireAsync`
when reporting main-loop recovery. The daemon exited 1 and the console
rendered an error pause instead of the fresh prompt. The owned fixture
recorded one genuine player action, stopped the relay, and the guardian
drained the process tree with one emergency signal; normal scoped
teardown was not demonstrated. The already-published row and autosave
were not rolled back. Driver wall time 225.021 s includes this failed
settlement; do not compare it as throughput.

The two arms differ: the first had an independently visible player
prompt but its observer began cleanup before that prompt; the repeat hit
a real daemon admission failure even with the longer observer wait. This
is not a fixed save-size refusal and not evidence that a longer game
timeout or replay would fix it. Next isolate the first failing daemon
operation under the existing original-owner diagnostics, distinguishing
idle heartbeat, request/repair/terminal observation and error-status
reporting. Preserve unknown outcomes and no-replay behavior; do not
suppress arbitrary connection errors. No production patch, main merge,
or whole-feature acceptance in this checkpoint.

### Instrumented Linux repeat above 512 MiB: full console lifecycle passed

A fresh disposable archive still contained the same exact
536,873,452-byte active history, starting with the real accepted turn-1
row and enlarged with bounded synthetic prior-turn rows. Explicit cold
Load returned the prompt. One new player action produced a distinct
signed turn-2 request in the same world. The maintained local bridge
and GM relay delivered a newly authored in-role reply. Its original
consumer exited 0 and drained; no provider API, replay or repair.

A separate streaming readback verified every old history byte, exactly
one new 684-byte row matching the executed GM reply, identical full
story bytes in the genuine turn-2 autosave, and an unchanged input save
archive. Request, Ready, enrolled rollback and staged-story files were
absent. A fresh post-turn player prompt returned. One ordinary exit via
the game menu and the original Main stop settled client, bridge and
daemon, all exit 0, EOF, terminal state restored. The host guardian
confirmed ECHILD without emergency, deadline or failure. Driver wall
time: 196.765 s. This is not a throughput comparison. Final story SHA-256:
`2a894acbebae34e0b836f88572440da97c4340ab2e5128f5d3a908b0327399fb`.

The only diagnostic change was enabling existing original-owner stderr
observations in the disposable run. All 99 typed idle-heartbeat
deferrals closed before the first command (sequence 0, original
Cancelled close observed, no closing failure). They are not lost
requests. The post-Ready correlated repair check reported that repair
status was not yet observable; no repair was published or replayed,
and the client subsequently completed. No fatal transport or status
error occurred and the daemon reported zero errors. Thus the earlier
fatal recovery did not recur, and its original cause remains unknown;
this result does not establish that it was fixed. No production code,
retry policy or timeout changed. No cached current authority was reused.
Browser/QTE, Windows, larger active-history thresholds, independent
review and overall issue acceptance remain separate.

### Active history above 1 GiB: first live arm interrupted by its observer (WIP)

The actual Save producer exported the accepted turn-1 world with bounded
synthetic history rows, for 1,073,742,020 active story bytes. Explicit
cold Load verified that exact prefix and returned the player prompt.
One new signed turn-2 request in the same world reached the maintained
local bridge and GM relay. The newly authored reply executed and drained
with exit 0; the daemon observed correlated terminal success. No
provider API, automatic replay, or repair was used.

The first failure observed by the controller was its own routine
read-only bridge `status` RPC after dispatch: request at 164.211 s,
unconfirmed response at 166.719 s under the fixture's 2-second budget
plus framing allowance. The late response identified a FIFO handshake
cancellation. The fixture entered cleanup, closed the relay, and sent
one Escape at 167.422 s while the gameplay client was still settling.
Only afterward, the daemon's idle heartbeat lost admission before any
command (no confirmed close), then its error-report status write also
failed during shutdown. These later errors do not establish a prior
daemon crash or the cause of the earlier 512 MiB failure. The guardian
reaped its processes without emergency or deadline; normal original
stop was not proved. Post-run the original-length story remained and no
turn-2 autosave existed. This arm does not qualify live acceptance.

Next arm: use a fresh archive and new signed request. Retain original
bridge observations needed to authorize each actual dispatch, but
observe the heavy post-dispatch client phase passively; only a newly
queued relay operation needs a new dispatch observation. Keep terminal,
request lineage, exact data, autosave, fresh prompt and original stop
oracles. Do not alter production limits, retry an ambiguous request or
interpret a delayed status query as a game failure.

### Passive repeat above 1 GiB: actual post-Ready daemon blocker (WIP)

A second fresh cold archive retained the exact 1,073,742,020-byte active
prefix (SHA-256 `ebdaab14f50826a7ec04d6950c3436f30e9cd2fdd7bff96f18eaa69a59342493`).
The real console loaded it, returned the initial prompt, and sent one
distinct signed next request in the same world. The maintained local
bridge and relay executed a newly authored response and drained with
exit 0. There was no repair, replay, or provider API. After the original
dispatch was joined, the fixture did not poll bridge status while
awaiting the client. The daemon again observed correlated terminal
success, with repair status temporarily unknown.

Unlike the first 1 GiB arm, this one produced a real daemon failure
**before** fixture cleanup. The first failed observation was existing
PowerShell reply wait at sequence 752 (`daemon-request-end`, no original
close observed), 10 seconds after terminal success was logged. The
C# failure at that same sequence is `CanonicalLockContention` inside
ordinary `DaemonExchange.SnapshotAsync`, while acquiring its original
physical canonical read-quiescence lock, before the snapshot could read
its data. This was not the idle heartbeat, fixed post-Ready repair-marker
probe, input paste limit, or observer status RPC. The helper recorded
the typed contention shortly after the caller's reply wait expired.
The post-turn status write in `Process-TurnCore` then failed on the
already-lost enclosing operation, masking the initial reply message in
the high-level log. The independent main-loop recovery status attempt
failed too. No request or operation is safe to replay from this state.

After cleanup, a streamed comparison still matched the entire old
prefix and found **no appended row**; no turn-2 autosave was produced
and only the initial player prompt was observed. Reload therefore did
not run. The guardian reaped all owned processes with no emergency or
deadline; normal logical stop was not proved. Driver wall time was
194.196 s. This is a blocked live test, not a completed acceptance.

Next: isolate the exact post-Ready ordinary snapshot caller and verify
a cheap original-owner contention RED around that path. The current
call chain points to post-Ready trajectory collection before the
turn-finished status; the command trace proves the snapshot type and
physical acquisition failure, not the exact requested file or holder.
Keep uncertain outcomes absorbing. A possible correction is to defer
only a genuinely optional observation after a proven no-read/no-write
admission refusal, preserving primary failure reporting and the existing
repair and terminal guards; do not turn unrelated errors into deferrals
or raise timeouts. No production code or cache lifetime changed in
either attempt. Current authority cannot be reused across observations.

### Narrow reproduction: preserve the first post-Ready error (WIP)

The shipped framed Linux helper was exercised against a real held
physical canonical lock in a disposable local scope. Its fixed
`repair-marker` command returned typed no-read deferral in 0.016 s.
An ordinary `snapshot` of the rollback-report path refused the read
after 10.394 s, beyond the PowerShell caller's 10-second response
window. The fixture held the lock through both command replies, then
released it before each explicit close; both local closes completed.
This establishes the timing conflict independently of large history,
not an original-Main acceptance or a claim that a larger timeout fixes
it. A separate original-Main attempt reached its actual helper and pin,
but its external fixture could not acquire the lock non-blockingly
before injection; that attempt provides no additional contention proof.

A focused PowerShell fixture executes actual `Process-TurnCore`,
`Write-GmTrajectoryRecord` and its rollback-event reader with a controlled
repair-marker defer and read exception. It identified the first ordinary
read in this exercised path as the rollback-report presence snapshot.
It reproduced the loss of the original error in two baseline cases
(lost original operation; typed refusal followed by a separate status
error). A standalone status error remained visible. This identifies a
concrete path to the recorded failure, but does not identify the process
holding the lock in the 1 GiB capture.

The narrow source correction preserves the original read error. It
does not attempt a status write through an already-lost original scope;
if the original scope is still available and status publication fails,
it retains that exception separately. With no primary read error,
status failure still propagates. The three scripted cases and all seven
terminal-watcher script modes passed against the actual edited source.
No authority reuse, wait budget, original close, or repair contract
changed. The official category runner, independent review, and a
live retest of the actual lock contention are not yet qualified.

Do not mistake this error-preservation change for the 1 GiB functional
fix. Existing original operation finalization itself needs a fresh
canonical lease; simply skipping trajectory collection or moving it
outside the turn would not prove safe synchronous close under a long
lock. Before choosing that change, measure the original lock holder and
its named operation at the failed phase, then address avoidable hold
time or design a bounded, explicitly observed busy path that preserves
actual generation proof. No new cached authority or broad error
deferral is proposed here.

A bounded setup retry also reproduced the timing gap under a real
original Linux Main. The controlled held lock yielded marker no-effect
deferral in 0.0305 s and the ordinary snapshot refusal in 10.4616 s.
The fixture waited beyond the caller's normal read window only to
observe those actual diagnostic outcomes, then released its artificial
lock before each explicit operation close. Both original pin/close
joins passed. No turn was sent; the single scoped stop and both PTYs
settled normally, with guardian ECHILD and no emergency. This is not a
live turn or proof of finalization under a held lock.

The first official runner attempt failed during build before discovery.
Using the existing offline feed, a new unit build completed with
0 errors and 85 warnings; the official
`gm-daemon-terminal-progress-metadata` selection then passed 17/17 on
Linux, one complete descriptor, no skips or duplicates, complete owned
cleanup (25.898 s runner wall). All production code and tests remained
unchanged from the first-failure-preservation WIP during that rerun.
Independent review and functional 1 GiB acceptance remain open.

### 1 GiB lock-holder trace: client story scans and separate process loss (WIP)

A fresh instrumented Linux live arm used the first-error-preservation
script plus diagnostic-only observations, the existing runtime and the
same exact 1,073,742,020-byte active story. Cold Load passed and one
new signed request in the same world reached the real local relay. A
newly authored GM reply executed and drained with exit 0. No polling
RPC was repeated after dispatch; no repair, replay, or API was used.

In this occurrence the rollback report presence snapshot actually
completed, returning missing after 0.557 s. There was no reproduction
of the prior ordinary snapshot response timeout. The test's original
foreground **game client**, not the bridge or daemon, held the exact
physical canonical write lock while its descriptors included both the
story directory and active story. Two sampled, pre-append windows were
8.840 s and 4.157 s, separated by another holder/lease interval. At
each sample the original story was still its initial length and no
detached append image had appeared. This points to the client story
turn-number scan under the state-refresh lease as a candidate, not a
stack capture and not proof those two intervals were one lock hold.
Source inspection finds `StateManager.RefreshGameStateCoreAsync`
awaiting a full maximum-turn scan under its caller's existing
canonical lease; JSONL streaming reduces retained memory but still
decodes/parses every row on every refresh.

The run stopped for a different observed reason: the original client
exited with signal 9 during passive settlement, before the fixture
attempted any cancellation or UI abort. There is no attributed signal
sender or confirmed OOM. The daemon also reported incoming admission
unavailable while writing idle status; this does not prove it caused
the client exit. The guardian reaped the scope without emergency or
deadline. Independent streamed readback of the durable state matched
every old history byte and the input archive, with no new story row,
no turn-2 autosave and no returned post-turn prompt. Normal logical stop
was not proved and the separate cold autosave check had no input.

Next bounded comparison: count the actual story opens, indexed paths,
bytes/rows read and lock-hold/RSS intervals in cheap refresh fixtures
and the exact live route. Check whether ordinary hot refresh can reuse
the already established scoped turn data, with cold entry and
generation changes still deriving turn numbers from exact current
history. Do not hide the independent signal-9 outcome or infer OOM
from the exit code alone. No change to timeout, original close,
reader policy or cache was made in this diagnostic arm.

### StateManager story-turn projection: allocation RED and bounded-reader WIP

Two real StateManager refresh calls on an independent small Linux
fixture opened each of four story files exactly twice, including a
nested JSONL, a legacy JSON array and a malformed JSONL. The active
file was 16,439,357 bytes. Both calls selected 77 and allocated 56.46
and 56.26 MB respectively. Kernel observations counted opens, not
kernel bytes read. An accepted console runtime turn cannot be a
generic substitute: the maintained console test deliberately has
StateManager choosing 1100 from recursive/legacy history while the
current console loop selects 42 from typed top-level JSONL files.
No cross-refresh cache or authority reuse is added by this block.

The exact official StateManager regression reproduced the allocation
problem: 55,478,608 managed bytes for 16,360,834 story bytes with the
correct maximum. A candidate decoder on the same actual JSONL shape
agreed with the old parser in 105/105 exact scalar/error comparisons
across UTF-8 with/without BOM, UTF-16 LE/BE, UTF-32, mixed CR/LF/CRLF,
invalid rows, escaped and repeated property names, numeric alias
edges and a row crossing buffer boundaries. The standalone matched
projection allocated roughly 0.69 MB instead of 53.2 MB per scan;
observed warm parser time was about 101–109 ms versus 218 ms old,
not a claim of live speedup or reduced physical opens.

The WIP production decoder keeps a fresh per-file scan under the
original caller's existing boundary. Decoded chunks and the longest
line's char/UTF-8 buffers are pooled only within that scan and returned
cleared. Full JSON structure is validated, only numeric turn aliases
are projected, and duplicates or uncommon numeric representations
go through the original parser. Legacy JSON, discovery scope,
malformed-file behavior, original generation checks and the separate
console reader are unchanged. There is no new fixed row/file size
limit or persistence format. This narrows processing/allocation but
does not reduce the number of opens. Official GREEN, production
1 GiB run, autosave reload and independent review are pending at this
checkpoint; no browser, QTE, ZIP64 or Windows equivalence is claimed.

The official projection regression passed 1/1 after a fresh build
(0 errors, 85 warnings), with complete ownership cleanup and no skips
or duplicates. It allocated 3,859,072 managed bytes for 16,500,862
story bytes including a long row spanning buffers; the baseline had
allocated 55,478,608 bytes on the almost identical original fixture
before the long row was added. The independent same-input refresh
recheck still opened each of four sources twice, both maxima 77;
managed allocations were 3.78 and 3.52 MB versus 56.46 and 56.26 MB
before. These demonstrate reader allocation reduction, not cache hits
or a wall-clock speedup for a full turn.

### 1 GiB after the projection change: separate large allocation remains

A newly cold-loaded exact 1,073,742,020-byte history reached the new
signed next request in the same world. The local bridge and relay
executed and drained one freshly authored GM reply with exit 0. No
repair, API, replay, or routine post-dispatch status poll. The pinned
client was the new projection build at 24bd66cf20ace731e02c8a4831892e2750d81a32.
The post-Ready holder trace again showed the client's existing story
descriptor, but the process stayed around 200 MiB at that stage.
Later, after the initial observed history-read intervals and before
story append, PID/start-time-qualified samples show RSS climbing
gradually from hundreds of MiB to a peak VmHWM of 3,853,028 KiB.
The client exited with SIGKILL (-9) before fixture cancellation.
There was no attributed signal sender, cgroup OOM proof, or captured
managed stack. Whole-file allocations are a candidate, not a proven
cause of the signal. Guardian cleanup reaped the scope without
emergency or deadline. One ordinary live turn remained unaccepted at
192.993 s. Verified output retained the exact old story and unchanged
input archive; there was no new row, autosave or returned player
prompt. The separate autosave reload was correctly not started.

A distinct source candidate is now concrete: the actual signed manifest
has the 1 GiB story only under `clientOwnedValidationHashes`, not as a
whole saved pending snapshot member. The producer already hashes decoded
history with the bounded `ReadDecodedTextSha256Async` projection; the
receiving ControlFiles validator still calls `ReadFileAsync` then
`ComputeSha256(string)` for that exact story. That call can materialize
raw array, decoded UTF-16 string and re-encoded input to obtain just one
digest. Next, reproduce the allocation on a small real current-history
fixture and reuse the existing BOM-aware digest projection through the
original public/scope freshness semantics. Preserve missing vs empty,
decoded equality, same-length tamper and client-owned story inventory;
do not skip existing control data source/fence behavior or QTE/joint
append witness handling. No causal stack link or fix for this remaining
pre-append allocation is claimed at this checkpoint.

### Ordinary signed history hash projection (WIP)

At parent `3720677e250524be2f256068ebe06d490d5f4686`, a targeted
Linux RED exercised the real signed ClientOwnedControlFiles phase
and its fresh source fence. A 16,783,363-byte UTF-8 BOM story was
opened twice and passed the original content/authority assertions,
but the full phase allocated 243,442,952 managed bytes and failed
the allocation regression. Official `core-control-game-state-data`
executed 15 cases (14 passed, the new allocation case failed, no skips
or duplicates; cleanup complete). Allocation scope includes the
source service and the exit fence, not just the decoder.

This WIP gives the existing ordinary implicit SourceDataOperation an
independent immutable fingerprint DATA shape keyed by exact path, async
history projection family and implicit public reader, under its original
lease, root-version/segment and current generation. First observation
hashes file bytes and BOM-aware decoded text in one opening. The original
fresh exit reopens, hashes exact bytes only, checks extent/absence and
opened-handle timestamp, and still verifies the original generation.
There is no cross-phase reuse, stored verdict or authority; original
mutation, fault, and closing invalidation remain in force. The signed
manifest comparison is still SHA-256 over decoded text re-encoded to UTF-8,
not SHA-256 over on-disk bytes. Browser, QTE and joint routes retain their
old readers for this checkpoint. No save-size or timeout changes.

Targeted GREEN (including same-time raw drift with equal decoded text
and empty-versus-missing) and shared DATA controls are running. Repeat
the real Linux 1 GiB cold Load, local relay reply, accepted row, autosave,
second cold Load and original teardown only after this gate. Independent
review is pending. No live 1 GiB acceptance, general browser/QTE/Windows
qualification, or merge is claimed.

The first 1 KiB reader at `215b617c3f540225d7943367525a96ca7d77a0fd`
passed 16/17 cases in the control category: both new correctness controls
passed, while 11,652,384 allocated bytes still missed the declared
half-extent budget on the same 16,783,363-byte file. No broader category
or live test was reached at that revision. A separate Linux stream-only
comparison on the exact 1,073,742,020-byte input matched both digests for
every buffer tested: the 1 KiB input buffer allocated 107,011,048 bytes
and the 64 KiB buffer 8,366,416 in warm observations (6.490 s vs 3.506 s
in that ordering). This is not a prediction of whole-turn wall time,
and does not include the source exit fence. Only the selected history
decoder's I/O buffer is enlarged; the original producer retains its
existing decoder buffer. The signed digest algorithm and limits are
unchanged. The official selection and live gate remain pending for this
second WIP revision.

The 64 KiB production change at `e35fceaac20f516df9a12736e2722cc4cfdee035`
passed the 16 correctness cases. Its original process-wide allocation
test recorded 53,491,872 bytes in the combined category, but 11,387,816
bytes when rerun alone in its own process with the same input, two opens,
and the same initial/fresh source boundaries. Both missed the initial
half-extent budget; their difference is not attributed to a measured
allocator or to the buffer. The raw+decoded stream-only control on the
same 16,783,363-byte fixture confirmed exact digests with both buffer
sizes; it does not include the rest of ClientOwnedControlFiles.

To distinguish fixed control-phase allocation from growth with history,
the performance test now has a dedicated process/category and two
independent signed cohorts (262,243 and 16,783,363 history bytes). It
warms the path once and measures both full phases including both fresh
opens. The large phase must still allocate less than the input extent,
and growth must be less than one fourth of the increase in history
bytes; the expected cost excludes a full new history allocation even
with substantial fixed phase cost. The adjacent control and shared DATA
categories retain their correctness scope. The measured pair, live
turn and cold autosave reload are pending at this checkpoint.

The isolated signed pair passed on Linux at
`ac81d88a3a983bcaffc50fd312e242142a127e7e` (production source
`e35fceaac20f516df9a12736e2722cc4cfdee035`). The 262,243-byte and
16,783,363-byte histories allocated 10,108,464 and 10,179,472 managed
bytes in the warmed full phase, respectively: +71,008 bytes for
+16,521,120 input bytes. Both phases opened their history exactly twice:
first signed digest and fresh byte-image fence. The negative controls
still reject a byte-only rewrite with equal decoded text and timestamp,
and distinguish changed, empty and absent history. These are process
allocation observations, not peak RSS or whole-turn performance.

The official bounded selection
`scripts/test-csharp.ps1 -SelectionFile tests/selections/1553-control-history-digest.json -Parallelism 1 -NoBuild`
ran 75/75 cases in four descriptors, no skips or duplicate IDs and
complete owned-tree cleanup, in 50.5751091 s. Build has 0 errors/85
warnings on Debian 13 x86-64, SDK 10.0.404, .NET runtime 8.0.34 and
PowerShell 7.7.0. No hosted CI or independent review. The next live
console process uses a pinned client built from the latter production
revision, not the test/documentation-only descendant. It is a fresh
explicit Load of 1,073,742,020 story bytes, including an actual prior
accepted row and inert synthetic scale rows. The acceptance bar is
one newly authored local relay answer accepted exactly once, byte-exact
story prefix and autosave, normal original shutdown, and separate
explicit cold reload of that autosave.

### Post-digest live retry: exact Load and bridge pass; acceptance remains blocked

One attempt exhausted workspace headroom during cold Load (workspace
reached 12 KiB available and an unrelated local index write reported
disk full). The driver timed out before its loaded-prompt observation
at 115.255 s, with zero actions and zero relay replies. No app exception
is attributed from the filesystem observation. Created space by removing
only verified disposable restore clones and losslessly compressing two
older, byte-identical expanded synthetic story copies; archive inputs,
actual game saves and diagnostic journals were retained. No production
size, relay or timeout change.

The fresh retry cold-loaded exactly 1,073,742,020 history bytes via
the real Load menu and reached the player prompt. It staged one genuine
new signed turn 2 in the original world, and the maintained local bridge
executed and drained the new in-role GM answer with exit 0. The sampled
workspace remained above 874,049,536 available bytes through this run,
with about 3.9 GB available after Load. No reply replay or repair answer.

The client's PID-qualified peak VmHWM reached 3,829,156 KiB after relay
response and before append. Client exited with -9 during passive
observation, not a scoped cleanup request. Signal sender and managed
allocation stack are unverified. Zero accepted turns, no new story row or
autosave, and no post-turn player prompt. Original input archive and full
history bytes still match. Driver stopped at 182.686 s. Native guardian
reaped its scope without emergency or deadline, but logical shutdown
assertion did not complete after the client exit. The second Load gate
was not started. Browser, QTE, Windows and ZIP64 remain unqualified.

The isolated ControlFiles optimization is verified only for the ordinary
DATA phase it actually enters. These live timings do not establish
whether that phase ran or which later branch materialized the story.
Use a fresh small live action with branch and opened-story diagnostics to
identify the actual hot path before another 1 GiB retry. Keep the
unscoped public and already-admitted proof routes separate; do not relax
original admission or skip an authenticated history check.

### Original console fallback identified by a smaller real turn (WIP)

A fresh named diagnostic console process explicitly loaded a signed
33,557,138-byte history (real original row plus synthetic scale rows).
The original local relay executed the authored reply on a new signed
turn 2. Exactly one row was accepted; original prefix and input ZIP
were byte-exact, autosave included the final story, and all three
original terminals closed with exit 0, EOF, restored settings and
guardian ECHILD without emergency/deadline. Duration 114.412 s. This
was a narrowly instrumented disposable binary, not the 1 GiB gate.

For that same client and turn, the signed history digest reached the
original public path twice, never the selected DATA branch. The first
validation held no ambient lease initially and used the original
follow-up once (second open under ambient read quiescence); that
digest call allocated 441,222,712 managed bytes cumulatively. The
post-materialization invocation used an existing ambient proof, no
DATA owner, and a single whole snapshot open; its digest call allocated
235,290,672 bytes cumulatively. Both are observed per-call process
deltas, not RSS or identification of the 1 GiB signal sender.

The official bounded test then reproduced growth on two independent
262,243/16,783,363-byte signed pairs. The original no-phase-lease
validation grew by 82,719,936 managed bytes and the original actual
post-materialization validator by 82,537,168; both exceeded the same
8,260,560-byte differential budget. The target case failed as intended,
with complete runner cleanup and no skips/duplicates. Use the selected
original public recovery/follow-up around the same streaming BOM-aware
decoded digest in these fresh ordinary reads. Existing optional DATA
owners, reserved byte read sets, explicit canonical observations, and
browser or accepted QTE/joint story evidence retain their paths. No
extra ownership, cache, host limits or proof changes. The old producer
keeps its default decoder buffer. Official GREEN and full live
requalification are pending.

The scoped change at `ca4cdddc720ae6c2f5fdff43afda2b8f7e222eb7` passed
the bounded five-category selection, 77/77 in 58.5698056 s, no skips
or duplicate IDs, complete cleanup, build with zero errors. In the
signed pairs (262,243 vs 16,783,363 story bytes), the unleased route
allocated 83,485,184 vs 83,475,912 bytes for the complete measured
phase, and post-materialized 53,500,896 vs 53,499,376. Their small
negative deltas are measurement noise, not reductions caused by a
larger file. No measurable history-proportional growth like the
82 MB RED remained. The existing selected DATA pair still used two
opens and allocated 10,171,680 vs 10,283,624, and the actual missing
initial observation followed up and accepted the published history.

### Actual 1 GiB after both original read paths stream: storage pressure

The first live run on the new production client (pinned DLL SHA-256
`782bf77d256b2f8d6bfaa27ab273d8ee9a71fb074f6a0d8ba29a910fb7c4f553`)
cold-loaded the exact story, reached the player prompt, obtained a new
signed next turn and executed the authored local GM relay reply with
exit 0 and drained IO. The PID/start-time-qualified client peak was
233,304 KiB, without the previous multi-GiB memory rise. It reached the
actual story image publication and installed the 705-byte appended
image, but no commit/returned-turn prompt or autosave was observed. The
workspace filled (12,288 bytes available), with the original 2,147,485,373-byte
publication journal, a partial 1,274,617,856-byte commit frame, the
1,073,742,725-byte staged image and the equal-size installed image
coexisting. The tester's final write explicitly failed with ENOSPC.
Guardian reaped the owned processes without emergency/deadline; this
does not complete logical acceptance. Original input ZIP retained;
exact failed-test images were independently checked and losslessly
packed with per-file hashes before retiring just those expanded copies.
No recovery replay and no acceptance inferred from the installed row.

The same-code high-headroom retry starts a fresh original console
session with a separately generated archive and no reused pending
request. Allowing more workspace space is a diagnostic control, not a
new game admission rule. Reducing crash-safe disk-image duplication,
without weakening rollback or durability, remains separate from
proving this Linux turn and its cold autosave reload. Browser, QTE,
native Windows and ZIP64 remain unqualified.

### High-headroom 1 GiB: persisted story and separate explicit reload pass; original daemon lifecycle fails

A fresh original Linux console session with the same production
client and new signed request cold-loaded 1,073,742,020 history bytes.
The actual local bridge submitted, executed and drained one new
authored GM reply with exit 0. The exact original prefix remained
unchanged and one 705-byte turn-2 row matched that request's action
and response. The final 1,073,742,725 story bytes were identical in
the installed history and committed turn-2 autosave. The original
input ZIP remained unchanged. The client peak VmHWM was 233,484 KiB;
the observed workspace minimum free space was 1,922,789,376 bytes.
This arm did not run out of disk space or repeat the prior large RSS
rise. The native driver stopped at 211.768 s.

The ordinary turn's full live acceptance bar remains unmet: the
original daemon exited before the driver's post-turn player-prompt/
logical-shutdown gate. The client showed a failure rather than a
new ready prompt in that original session. An exact daemon
diagnostic on sequence 9 `daemon-request-end` identifies
`DaemonExchange.SnapshotAsync` waiting for the canonical write
lease and failing with `CanonicalLockContention`; PID-bound
observations overlap this with the client holding the lease while
publishing the large story. The first error was retained, its read
was not replayed, and the native guardian physically reaped the
scope with no emergency/deadline. This is not a normal original
logical exit, even though the game persisted an exact autosave.
Do not replace the failed native result with the disk witness.

Independently, a separate fresh console process selected that
actual autosave through the real Load menu (not Continue), returned
to the player prompt, and restored exactly the 1,073,742,725
history bytes, SHA-256
`ae1ebe2a31045de0c86455035a2f3cb9ed676ff53b4ac1e351ff18843cb90f80`.
The archive was unchanged; clean exit 0, EOF, terminal state
restored and guardian ECHILD with no deadline/emergency. Elapsed
46.731 s. No new turn or old request replay during this check.

Next reproduce the daemon's exact post-reply snapshot and closing/
idle behavior with a cheap held ordinary publication, separating a
temporary busy writer from genuinely lost original authority. Do not
simply lengthen the timeout or replay a lost request; keep the original
recovery/finality/owner fences. Re-run the 1 GiB original prompt and
shutdown gate once resolved. Browser, QTE, Windows, ZIP64, lowering the
temporary on-disk image duplication, and independent review are not
qualified by this result. No main merge or hosted CI.

### Scope for the next Linux idle-read correction (WIP)

The highest-headroom run completed its original post-reply trajectory operation
and recorded the exact request in the observed-key set. The later failure was
a new poll's second full snapshot of the same pending input, before duplicate
suppression. A small local test with the actual daemon PowerShell, helper, and
held canonical lock reproduced original-connection loss on that second read.
Another small framed control returned a typed repair-marker deferral promptly,
but lost confirmation on close while the same writer held the lock. Thus an
optional read denial after Ready is not sufficient. The heartbeat's presence
read also reproduced loss under a separately controlled hold, due or not due;
it was not the cause in the highest-headroom production run.

Prove a fixed one-shot idle observation first: original Main admission,
one physical acquisition attempt, fixed pending-request/status observations,
same-generation before/after checks under that lease, release, then the original
operation closes before the observation becomes usable. Only exact constructor
contention can defer; recovery, parsing, loss, and failed close stay distinct.
No raw file DATA, leases or authority are retained across calls. On the script
side, reuse the existing generation-qualified observed-key set for suppression
only, including same-generation volatile observations. Candidate work must pass
all existing fresh request and signed-snapshot checks. Do not qualify heartbeat
write/readback from mere presence. Linux source/component, native Main lifecycle,
and original live turn plus normal shutdown are separate gates. No new timeout.

Candidate checkpoint: the fixed Linux one-shot now shares one idle observation
between the serial status-presence and pending-input consumers. It does not
replace the ordinary signed input, normal status write/readback, or repair
admission. Missing, busy, an unrecognizable key, and an unconfirmed close
remain distinct. No new DATA cache: the original generation-qualified
in-memory suppression set remains the only reusable result; new/different
candidates go through the original participating path. The control reduces
two pending snapshots for an already-observed request to one local read
under the combined preflight, with no subsequent turn scope; there is no
measured overall game speedup claim.

Linux app build: 0 errors, 17 warnings. Unit build: 0 errors, 68 warnings.
Official selected run: 24/24 across terminal-progress and idle-heartbeat,
no skips/duplicates and complete cleanup (28.656 s runner wall). The
local standalone before/held/after trio took 397/224/393 ms including
process start; the busy result contained no DATA and closed before physical
lock release. Separate cold native Main verification observed correctly
closed cancellation of the exact pinned owner (no DATA, outcome Cancelled,
closingFailed=false) when the first probe encountered incidental startup
contention. An over-strict initial expected-observed assertion halted that
fixture before the planned release controls, so the **native sequence
remains unqualified**; normal fixture shutdown nevertheless completed and
no game action was issued. An earlier attempt was blocked by a stale relay
path in the disposable save and is not evidence for the candidate.

Remaining: original native busy then release/real new candidate, lost
owner/replacement, due guarded status publication under contention, and a
fresh actual long-history GM turn through prompt, normal stop and cold
Load. Independent review remains pending. Windows, browser, QTE, ZIP64
and disk amplification are not qualified by this block.

### Native before/busy/after and 32 MiB live turn; daemon stop remains open

A fresh Linux run at `45c5cd7c` used the real console Load menu, original
native Main, maintained bridge and daemon, and a new local GM reply. The
initial observation, a deliberate physical-lock hold, and a new observation
after release used distinct pins under the same native identity. Close
outcomes were Completed, Cancelled (no DATA), Completed in 0.474/0.381/0.417 s.
Only the fixture's no-effect closed deferral could be sampled again. One signed
turn was issued, submitted and accepted once; no repair or replay. The existing
33,557,138-byte story prefix was exact, one 705-byte matching row was appended,
and the same console returned to the player. The exact input archive was
unchanged and the turn-2 autosave matched the new story. A separate cold
menu Load of that autosave matched all 33,557,843 bytes and returned to the
player, with exit 0, EOF and terminal restoration (8.159 s).

The complete 146.138 s live scenario remains unqualified for final daemon
settlement. The original bridge completed its scoped Stop, all three PTYs
exited 0 and restored termios, and the guardian reached ECHILD with no
emergency/deadline. Immediately at shutdown a due heartbeat had already
written `running`; its separate readback was refused at seq3 because
`GmMainOperationClient.Validate` no longer admitted the original owner for
ordinary reading. That operation's close was observed, not transport-lost.
The daemon did not confirm its final stopped status/guard pair. Do not
interpret physical exit as a guard receipt, broadly suppress the refusal,
or reopen an old pin. First qualify the exact heartbeat/readback and
shutdown overlap before spending another 1 GiB run on the same known
terminal gap. A fresh >1 GiB input is prepared, not exercised in this block.
No production code, official selection, or lifecycle order changed.

### Fresh 1 GiB Linux console lifecycle (single accepted turn)

A short controlled original-Main test first held the real due-status reader
after Ready until the same persistent owner entered Stopping. The exact
ordinary readback refusal reproduced. That time the original pin closed, Main
Stop completed, and the daemon did confirm its matching stopped status and
settled guard before all three clean terminal exits. This confirms that the
heartbeat refusal alone does not inevitably cause the earlier 32 MiB missing
settlement. That earlier full-lifecycle failure remains recorded separately.
The diagnostic hook was in an isolated runtime copy, not in this branch or the
long run. No game action was issued in the short control.

The fresh long run used unchanged production source `45c5cd7c`: explicit
console Load, prior accepted story plus synthetic scale entries totaling
1,073,742,020 bytes, and the maintained native local bridge and daemon. A
separate GM role authored a response for one fresh signed request in the same
world. One bridge submission, one executed/drained response, no repair or
replay, one accepted turn. Exactly one 705-byte matching row appended, for
1,073,742,725 bytes. The old complete prefix and input archive were unchanged.
The new story SHA-256 is
`cb9d50902358d885266df85eb0f3fd4bbb49273ad64ea46a50712132e00b538d`.
The original console returned to the player. The exact new story was verified
in the turn-2 autosave. Original Main Stop, same-owner stopped daemon status
and settled guard, all three exit-0/EOF/termios restorations and guardian
ECHILD with no emergency/deadline/failures were independently verified.
Daemon reported one turn, zero errors. Run wall 221.721 s; sampled client
peak 233,320 KiB. This does not quantify total memory or a throughput gain.
Temporary journal/staging amplification remains; no new save-file size cap.

A separate fresh-process Load via the actual menu restored the turn-2
autosave bit-for-bit, returned to the player, and exited normally with
EOF and termios restored. The copied archive remained unchanged.
Reload wall 50.832 s; guardian ECHILD, exit 0, no emergency or deadline.

Scope: one frozen ordinary Linux console journey and a separate cold load
of its own autosave. No merge, full-platform claim, independent review,
browser/QTE, Windows, ZIP64 or broader large-state profile qualification.

### Linux Firefox: exact browser Load; first live browser turn remains blocked

Used the actual local React host in Firefox ESR, with the frontend artifact
from an identical Git frontend subtree and production code from `45c5cd7c`.
No UI fallback, browser-command substitute, model API, or direct HTTP
submission. Separate short/16 MiB inactive-history baseline page loads
returned HTTP 200 for the real menu and game-screen requests; this is not a
performance qualification.

A real cold browser menu Load of the roughly 32 MiB save returned Committed
and a matching generation-bound bundle. No original Main existed during Load,
so the product correctly did not require a separate fresh-Main completion
POST. Two trusted UI clicks, exact 33,557,138-byte history, and playable React
route were verified. A separate load-only control completed with the actual
Firefox and host in owned scope, guardian ECHILD, exit 0, and no emergency.
This was a load of the input save, not a new autosave from the unaccepted turn.

In the live arm the original console engine and native relay started after
that accepted browser Load. One trusted composer click returned HTTP 200 and
created a canonical `browser-composer` action; its ID and generation joined
the signed turn-2 request. Queue acknowledgement was not acceptance.
The ordinary Linux daemon heartbeat published running status, but its
separate canonical readback failed at helper Ready with the typed
`BrowserOriginalPhaseRefusal` before any relay submission. Recovery status
publication and fatal-status publication encountered the same refusal.
First refusal is in current browser original-state admission, not a long
history byte-limit, lag claim, or terminal payload refusal. The trace does
not distinguish preparing from terminalProcessing at that exact instant.

No relay request was issued, no GM response was published or replayed, and
zero turns were accepted. Original history and input archive were exact;
no new autosave. Scoped bridge Stop was confirmed, but the daemon guard
and client shutdown were not; diagnostic guardian reaped the scope with
emergency signals. The retained pending state is not to be retried. Initial
harness-only errors (wrong Python dependency runtime and waiting for an
unrequired completion POST) are separate from this product refusal.

Next: reproduce the original browser phase/heartbeat overlap with a cheap
explicit gate. Compare the existing bridge status publisher's typed
no-effect refusal without weakening current browser generation or recovery
checks. Distinguish a pre-write refusal from committed status with a refused
readback, a lost original pin, unknown outcome and the actual Stop guard.
Do not spend a 1 GiB browser test until a short real browser action reaches
the relay and is accepted. Linux console 1 GiB result above is unchanged;
browser acceptance, QTE, Windows, ZIP64 and independent review remain open.

### Linux Firefox: second live arm locates an earlier refusal

The next disposable Firefox/React journey used the same production source
`45c5cd7c` and a freshly prepared archive of the same 33,557,138-byte
scenario. One trusted composer click created a new signed action under a
new Original generation. No previous action or pending root was replayed.
No request reached the relay, no GM response was issued, and no turn or
autosave was accepted. The archive and history both matched their prior
SHA-256 values exactly.

This time the ordinary running heartbeat received Ready, but its
canonical **write** at sequence 1 was refused by the original browser
phase guard before publication; running status did not advance. Its
sequence-2 Failed close was observed for the exact original pin, without
transport loss or closing failure. In the first journey the write had
succeeded and a separate readback was refused. Subsequent error-status
attempts here failed at initial Ready before an admitted pin was
observed. Those three boundaries are not interchangeable. Neither the
later retained terminalProcessing marker nor passive polling establishes
the exact phase read by the first refused helper.

Scoped bridge Stop succeeded. Daemon exit 1 and client normal shutdown
were not qualified; guardian reaped the scope to ECHILD with zero
emergency signals and no deadline. Driver wall time was 129.749 s while
control tests overlapped startup; this is not a throughput comparison.
Linux official category runner, NoBuild/Parallelism 1:
`gm-daemon-idle-heartbeat` 6/6 (30.297 s wall) and
`c5-original-status-phase` 1/1 (33.915 s wall), no skips or duplicates,
complete runner-owned cleanup. C5 covers the existing bridge status
publisher, not the daemon write/readback contract. Source unchanged;
independent review and a successful live browser turn remain pending.

Next: isolate both no-effect boundaries in a deterministic daemon test
with original closure evidence, and pair it with a guarded write plus
exact byte readback that cannot straddle two separate admissions. Continue
to require fresh owner/generation checks and actual Stop settlement.
Do not soften unexpected, unconfirmed, or partially published failures.
No new cache or timeout is justified by the current evidence.

### Deterministic Linux daemon heartbeat admission control

Test-only WIP. The actual GameEngine claims the original browser
`preparing` phase while an ordinary shipping daemon-operation helper
already holds Ready. It first commits exact running-status bytes; the
new write during preparation is refused before publication. The helper
reports no publication outcome, then returns its exact Failed close:
same pin, close, operation and original owner; an observed close, not a
lost or invented receipt. A separate fresh helper at the same pause
returns the typed browser refusal before any Ready frame or admitted
pin. The committed status bytes, exact pending action and absent staged
request survive both refusals. The existing bridge publisher independently
still defers at preparing, publishes once staging advances, and reaches
original scoped Stop and guardian cleanup.

The fixture reuses actual C5 preparation and native lifecycle scaffolding
with independent roots rather than replaying the Firefox failures or
building full play state. No runtime code, timeout, authority, or cache
changed. A successful control proves the refusal contract, not an idle
heartbeat fix, terminalProcessing, a live browser turn or acceptance.
Next: make a fixed optional running-status publication prove exact
readback under one ordinary canonical hold; distinguish only the typed
no-effect/pre-pin or confirmed-close results from loss/uncertainty.
Preserve mandatory startup/terminal status and original phase checks.

Linux x86-64 (Debian 13), SDK 10.0.404, runtime 8.0.34, PowerShell 7.7.0:
`dotnet build BookOfEternityClient.IntegrationTests/BookOfEternityClient.IntegrationTests.csproj --no-restore -m:1 -v:q`
final incremental build 81.01 s, 124 warnings/0 errors. Official
`scripts/test-csharp.ps1`, explicit categories
`gm-daemon-browser-heartbeat-phase` and `c5-original-status-phase`,
`-NoBuild -Parallelism 1`: 2/2, 29.016 s wall, no skips/duplicates,
owned-tree cleanup complete (test bodies 4 s and 3 s). Earlier isolation
without the prior committed-status control passed 1/1. Independent
review, product change and live Firefox replay on a fresh action remain
pending; no hosted CI.

### Stock Linux idle daemon deferral at the actual browser preparation cut

The official two-category selection ran the production PowerShell bootstrap
and background heartbeat around an actual GameEngine preparation claim.
Original production RED: 2 controls passed, the new workflow failed with the
original typed phase refusal before Ready (exit 2 from the helper, exit 1
from the daemon workflow). The test entered preparing and left the prior
status intact. Owned native cleanup completed; selection wall 30.446 s.

The guarded idle path now uses one original Main admission and the existing
canonical lease for ordinary status publication and exact byte readback. Only
an issuer-typed, positively pre-effect preparing/terminalProcessing refusal
can defer; after a grant this also requires the exact observed cancellation
close. The retained daemon guard and observed generation stay fenced.
Publication uncertainty, cleanup, lost authority and post-effect readback
errors are not deferrals. Ordinary startup, terminal status, and generic
admission are unchanged. The stock idle observer can decline with no DATA
before a grant or after its own exact cancellation close. No cache or timeout
changed; heartbeat status remains fresh.

Final controlled GREEN: 3/3 selected integration cases, 33.954 s wall,
no skips/duplicates, complete owned cleanup. The queued guarded status
refresh reached disk; at real preparing both the due refresh and fresh idle
poll deferred without replacing status or advancing its timestamp, while
a deliberately stale generation refused. Original bridge publication resumed
after staging; controlled original Stop and native cleanup passed. PDB
checksums match the five touched C# client files and the changed integration
fixture. Build 2:39.17, 167 warnings and zero errors. Adjacent unit categories
and the new real Firefox turn are separate verification, not established by
this checkpoint. Old pending requests were not replayed.

Adjacent official Linux unit checks: 45/45 across idle heartbeat,
terminal progress metadata and Linux daemon singleton DATA, no skips or
duplicates, complete owned cleanup. The first pass exposed a source-only
fixture using a placeholder generation and a status stub without a result.
The fixture now supplies two exact generation IDs, checks forwarding, and
distinguishes an uncommitted refresh from an accepted one. No production
source changed after the exact 3/3 integration and PDB verification.

### Short real Firefox recheck after the idle-status fix

The runtime was built and source-pinned at the revised Linux idle path;
the follow-up fixture-only checkpoint is e4fc392c. One disposable Firefox
tab used the actual Load menu to restore the original 33,557,138-byte
history and submitted one browser composer action. The current turn 2
request was staged and captured. There was no relay request, submitted GM
answer, accepted story row, or autosave. The original archive, active
history and its prefix match their preflight SHA-256 values. This is not
live acceptance, a 1 GiB browser check, or a throughput measurement.

The daemon stayed up past the earlier heartbeat cut. The new staged wait
first surfaced a client preflight refusal inside
`EnumerateOriginalBrowserPhysicalFiles`, before the original Main lease
for terminal-signal observation. The exact changing member in that walk
was not captured. During client cleanup, a separate preflight reached the
publisher's `intent.tmp` and got a real sharing refusal in
`HasNamespaceJournalMagic`. The earlier idle observation also lost its
reply; its helper stderr was not retained in that failure record, so it
is not attributed to either client exception. Reproduce the two known
boundaries separately before changing admission or running Firefox again.

Total arm 157.758 s, client error observed at 94.338 s. Original bridge
Stop and relay IO drain were verified; client repeatedly reached its error
pause and neither its normal EOF nor the daemon's exact terminal settlement
was established. The outer guardian reached ECHILD with zero emergency
signals and no deadline. Do not resume or replay this staged request.
All raw records remain private.

### Controlled selected intent sharing and staged delivery check

A genuine publisher holds its own canonical lease and an exclusive stream
on the selected staged intent through the browser's first read attempt. On
the original implementation the new case refused with the exact constructor
sharing error at the journal prefix read, then the same publisher committed
and released its lease. Both previous transition cases passed (2/3 RED);
no timeout or unowned writer is used as evidence.

The Linux pre-lease prefix read now allows one fresh selection only for
constructor sharing failure on the exact staged intent. It uses the
existing file-access retry delay; no accepted decision or publication is
replayed. A second sharing failure still refuses. The existing disappearance
handling, exact journal validation, generation checks, protected member
checks, and held physical proof remain in force.

Verified 13/13 targeted Linux integration tests with owned-tree cleanup.
This includes three journal races, seven strict refusal cases, and three
original daemon/bridge controls. Stock staged observation verified the
generation and request key, preserved pending/request/status bytes, and
bootstrapped the real staged request after the independent bridge republish
witness. Exact changed production and fixture sources match the build PDB.
Idle observer failures now retain nonce-gated helper diagnostic context after
the existing join without changing admission or replaying a request.

This fixes the separately reproduced sharing edge, not the earlier inventory
refusal in the Firefox run. No new Firefox request or acceptance is claimed.

### Separate journal-free staged recovery inventory control

The staged acquisition retained the exact original request and generation
and selected no journal, yet the timing observer counted four eager whole
session recovery-inventory walks (3/4 RED in the journal-transition
category, owned cleanup complete). This establishes redundant work on a
real staged path, not the identity of the missing entry in the earlier
Firefox run.

The recovery projection now starts that existing walk only if an
uncommitted decoded journal reaches protected-member comparison. Stock
completed-receipt and owner validation are unchanged. The dedicated
journal-free case now observes zero walks; the actual protected v2 journal
refusal still observes one and refuses, before physical acquisition,
without running recovery or changing retained evidence. Six other strict
refusals have no walk. All 14 focused Linux integration cases passed,
with owned-tree cleanup and exact PDB/source pins for the affected code
and fixture. This control is not a live browser acceptance.

### Fresh short Firefox turn reached original relay execution

On the journal-free inventory change, a fresh original Firefox tab loaded the
33,557,138-byte seed and submitted one new turn 2. The controller observed
delivery to the signed original relay, and the local authored response was
published once for that exact request. The relay child executed it with exit
0, child exited, and I/O drained; the resulting turn-complete signal reported
success for the same request. No external provider call, readiness override,
or old pending request replay was used.

The original daemon then failed during its post-signal source recheck
(`Process-TurnCore` / `Test-GmPromptSourceCurrent`). On the same original
helper, the `daemon-request-end` snapshot command was refused before
recovery under the browser phase guard. Its attempted status write also
received an original phase refusal. A subsequent ordinary admission for
error/status handling failed; the daemon exited 1. The retained browser
state is `terminalProcessing`; this shows where the handoff stopped,
not a successful client finalization. No story row, autosave, accepted text
in the original tab, or subsequent cold load was observed. Original archive
and installed history hashes remain unchanged. Do not replay this request.

Elapsed 214.866 s, exit 1. Original bridge exit 0, EOF and termios
restoration were observed; relay closed. The controller attempted one
cleanup cancellation after the daemon exit. Client normal exit/EOF and
daemon terminal settlement were not verified. The outer guardian reached
ECHILD without emergency signals or a deadline. The exact controlled next
step is the original daemon's read/status behavior at the
correlated-terminal to client-processing boundary, separately from the
already reproduced inventory and journal cases. Raw diagnostics are private.

### Controlled original terminal handoff

A staged browser turn on the original Linux helper observed a correlated
synthetic success signal. The actual GameEngine claimed terminal processing.
The same admitted helper's source snapshot was refused with no DATA or
publication; its ordinary status write was also refused. It returned a
positively observed Failed close for the original pin and operation. The
request, signal, status and pending evidence remained exact. This is a
controlled boundary, not a replay of the failed Firefox turn.

The separate daemon behavior fixture was RED on the matching handoff:
the original failure propagated and a finish status write was attempted.
GREEN yields only for the correlated post-success source recheck on the
same action and generation, and only after the same original Failed close
is positively observed. There is no DATA result, accepted trajectory,
second dispatch, or follow-up status write in this case. Wrong action,
wrong generation, changed owner and unconfirmed close still fail. Normal
read/admission, startup, terminal status and uncertain decisions retain
their existing behavior. The production marker is emitted only on the
exact pre-effect terminal-processing refusal of the original prompt
source snapshot, not on a generic read or a status write.

Fifteen targeted Linux integration cases passed. The affected production
C# and controlled fixture match their PDB source checksums. The direct
PowerShell behavior fixture passed all five cases. This checkpoint does
not claim any new Firefox acceptance or autosave.

### Fresh Firefox after the source-recheck handoff fix

The controlled source-recheck fix (767b10c4) was deployed to a new original
Firefox run with the exact built web and client binaries and daemon script.
Cold Load and one real composer action reached the original signed relay
submission. The single response for that exact new request executed with
exit 0, child exit and drained I/O. Its same-request turn-complete signal
said success. No external provider call or replay was used.

This time the first refused daemon read was earlier: `Read-ReadySignal`
within `Get-CorrelatedTerminalSignal` during post-dispatch polling, before
the source recheck that the previous controlled fix covers. Original helper
command 399 was the snapshot end with a browser phase refusal; the same
helper's status write 400 also refused. The daemon exited during provider
wait. Retained client phase is terminalProcessing. This is zero accepted
turns, no new story row, no autosave, no accepted original tab rendering.
Both seed archive and installed history hashes are unchanged. Do not
resume or replay this old request.

Elapsed 214.271 s, outer guardian ECHILD, no emergency or deadline.
Original relay execution closed; daemon settlement and client normal exit
are not established. A separate controlled readiness-poll behavior case
reaches this earlier no-DATA refusal. It failed on the original behavior
before the next candidate change. Raw diagnostics remain private.

### Controlled earlier readiness-poll handoff

The separate daemon behavior case with an already sent original request
and a refusal while polling ready evidence was RED on the previous
source-recheck fix: it propagated the read error and attempted one
follow-up status write. The new restricted case allows the stock
post-dispatch readiness poll to yield on the exact client-owned
terminal-processing refusal of either ready member. It carries no read
DATA or terminal outcome. Other paths, unbound action/generation, lost
or changed owner, and unconfirmed original close do not yield. A
successful terminal read remains required before treating the original
response as a terminal signal; this case does not mark acceptance.

The actual GameEngine/helper test now checks both the ordinary prompt
snapshot and ready-member snapshot after the terminal claim, with exact
member path/action/generation and the same positively observed Failed
close. Ordinary status mutation remains a refusal. Seven PowerShell
behavior cases and all 22 selected category cases passed. The changed
client C# and integration fixture match their PDB source checksums.
These controls do not yet establish acceptance in a fresh Firefox run.

### Fresh Firefox acceptance and independent cold autosave Load

With the readiness-poll handoff fix (8a33b879), a new genuine Firefox
composer action reached the signed original relay once. The game accepted
one turn. The 33,557,138-byte prefix retained its exact SHA-256, followed
by exactly one matching turn 2 record of 807 bytes (33,557,945 bytes
total). Current request ID and player action match the appended record.
The original manual archive remained exact. There was one autosave with
the exact story; relay execution was closed. All three original
participants (client, daemon, bridge) exited 0 with real EOF and terminal
restoration. The guardian observed ECHILD and no deadline, emergency
signal or guardian failure.

This is a game acceptance and closed-runtime pass, not a full original-tab
proof. The controller exit 1 came after acceptance: Firefox BiDi rejected
the test driver's optional reload argument `ignoreCache`, so the original
tab did not produce an accepted-text witness. This does not prove that
the original tab did or did not render. Overall arm 281.233 s. Do not
repeat that accepted request to obtain a missing view.

A separately launched Firefox and web host opened a byte-exact copy of
the single original autosave, using two native trusted UI clicks and
the ordinary Load path. The committed Load installed all 33,557,945
accepted story bytes with the same SHA-256 in a clean root. No action
was submitted during this cold check. No 1 GiB run was attempted.

### Supported same-tab reload control and independent repeat

A separate local Firefox BiDi control verified that reload without the
unsupported optional argument retains the exact original tab. A fresh
short turn then used that corrected test driver. It did not replay the
earlier accepted request. The newly signed request reached the original
relay and its sole response executed successfully, but the browser game
did not accept this new turn. The history and original archive remained
exact and there was no autosave or accepted text to verify in its tab.
The earlier accepted turn and separate exact cold autosave Load remain
verified; repeatability and the original-tab witness remain open.

The new concrete refusal was command 388, the witnessed multi-member
`Get-GmDaemonSnapshot` batch in
`Test-TurnRequestHasPendingSnapshotContext` during the post-dispatch
wait. This is earlier than readiness polling and the source recheck,
not another unsupported browser command. The same original helper
then refused status write 389; its daemon exited during provider wait.
The relay closed. Client cleanup and daemon settlement were not
established; outer guardian ECHILD with no emergency and no deadline.
Elapsed 191.693 s. Preserve the fresh request and do not retry it in
place. No additional Firefox run until the read-only post-dispatch
observation cohort is tested as a scope, with same-owner/action/generation
binding and positively observed original closure. Raw evidence remains
private.

### Bounded post-dispatch observation cohort (Linux)

The previous one-file characterizations did not cover the witnessed pending
snapshot. A controlled execution of the stock turn worker reached the second
pending-context observation after dispatch and reproduced the propagated
refusal plus one optional finish-status write. The revised worker marks only
its read-only wait observations after successful dispatch, and still requires
the original helper's positively observed matching Failed close before yielding.
The previously correlated terminal path keeps its separate source check.
The marker is not data, a terminal signal, successful read, or acceptance.
Admission, source witnesses, writes, and undecided failures remain strict.

Fresh builds passed, all three changed C# source checksums matched their PDBs,
and the official Linux selection `1553-daemon-terminal-wait-cohort.json`
passed 22/22 with complete owned-tree cleanup. The original helper test
exercises a genuine browser terminal claim, a witnessed multi-member batch
with a digest member, no-DATA refusal, matching/incorrect/unmarked identity,
strict status write refusal, and the original Failed close. Script controls
also cover early input, pending context, ready, post-signal input, and absent,
changed or failed close evidence. The guard adds no reread, cache, replay,
wait budget, or additional storage work: phase metadata comes from the
existing refusal. No new live browser, 1 GiB browser or Windows result is
claimed by this checkpoint.

### Live Firefox over the scoped cohort: accepted, original-tab timing open

At `cd7cbd84`, a fresh Firefox composer action joined one exact signed turn
request `015b642fed964aafa0be0c99d6e037fa`, one relay submission and one
answer execution (exit 0, drained). The actual post-signal input snapshot was
refused at helper command 407 while the client owned terminal processing.
The original helper returned a positively observed Failed close at 408,
without the optional finish-status write or transport loss. The daemon kept
polling and the client accepted the turn, without a repeated request or reply.
The input archive and 33,557,138-byte history prefix stayed exact: one 807-byte
row, 33,557,945 total bytes, SHA-256
`daba62f616bcbd96ff4e4a879d8de49bc4e7e0dc1f798cf968d99ab54dce4b8c`.
The one autosave carried identical history. A separate fresh Firefox loaded
that exact autosave with two trusted clicks, a committed Load and byte-exact
history, without submitting an action. Client, daemon and bridge all closed
with exit 0, EOF and termios restored; guardian reached ECHILD without
emergency, failure or deadline.

The original-tab witness is still unproven. The observer gave up after 300
seconds waiting for the engine acceptance file, before its supported reload
step; matching history appeared at 403.083 seconds from driver start.
The complete controller ended at 451.049 seconds with exit 1 solely for
the missing tab witness. Before attested dispatch (223.221 seconds after
first observing the signed request), the harness issued 986 bridge status
RPCs and 15 observed original bootstrap attempts deferred on canonical
sharing. Those RPCs run the bridge automation refresh and can enqueue
a status-file publication. This is a measured observer confounder, not
proof of the sole cause. The next controlled browser attempt will only
query that RPC when a fresh queue entry needs its original dispatch
attestation; no production timeout or launch policy change is indicated.
No 1 GiB browser, QTE, or Windows claim follows from this result.

### Queue-gated Firefox observer: same-tab display after one reload

A fresh Linux Firefox run on unchanged runtime code `cd7cbd84` submitted
one new signed request `1abbaae0bb3b479c9a500fc9e52d9000` through the composer,
executed one GM relay answer, accepted one turn, and returned player control.
The original story prefix stayed exact (33,557,138 bytes); exactly one
807-byte matching row was appended. Full story SHA-256:
`250a07d5058419facc692ebafe97d206ff40101b52edeefe06714bbbd71fc43e`.
The source save was unchanged. The single autosave contained identical history
and was committed in a separate cold Firefox Load with exact bytes and no
additional action.

After acceptance the observer looked for a unique excerpt from the accepted
narrative inside the original tab's scene paragraphs. The excerpt was not
visible at the pre-reload observation. It was visible after one supported
reload of that same tab, without another composer submission. This proves
same-tab display after reload, not automatic post-turn rendering. It does
not measure how long the unchanged tab might eventually take to refresh.

The observer only queried bridge status for a queued request awaiting its
original attestation. The signed-observation-to-attestation interval was
106.754 s (one status RPC, eight original readiness deferrals in the run)
versus the preceding 223.221 s (986 RPCs, 15 deferrals). The matched story
row appeared at 280.441 s from driver start and the whole run completed
in 345.713 s. This comparison is observational, not proof of the sole
cause of the latency or lock contention. Client, daemon and bridge each
exited 0 with EOF and restored terminal settings; guardian observed ECHILD
without emergency, failure or deadline. No production adjustment, 1 GiB
browser run, QTE run, or Windows result is claimed here.
