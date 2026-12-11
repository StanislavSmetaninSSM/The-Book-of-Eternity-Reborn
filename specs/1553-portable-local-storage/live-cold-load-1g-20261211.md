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
