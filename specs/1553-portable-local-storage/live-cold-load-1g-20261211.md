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
