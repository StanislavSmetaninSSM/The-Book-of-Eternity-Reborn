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
a per-original-wait progressive schedule (50, 100, 200, 400, 800,
then 1000 ms, retaining 1000 thereafter; no exhaustion by a short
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
