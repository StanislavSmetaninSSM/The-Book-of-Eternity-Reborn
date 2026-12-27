# #1596 — Centralized contention waiting

Source issue: https://github.com/StanislavSmetaninSSM/The-Book-of-Eternity-Reborn/issues/1596

Owner direction (2026-12-26 local): eliminate the shared class of contention
failures for game files and commands, rather than patching each failing caller.
A temporary occupied resource must be awaited and the safe operation retried.
The already specified increasing wait is 1, 2, 4, 8, 16, 32, 60 seconds, then
once per minute. #1516 live materialization is a consumer and remains separate.

## User outcomes

- A normally operating game remains usable when another cooperating process
  temporarily holds a needed file or command owner. Legitimate work proceeds
  once released without requiring the player to resend the turn.
- Simultaneous console, browser, bridge, daemon and reviewer access does not
  terminate a process on an expected transient occupation or produce duplicate
  commands, story entries, accepted turns, or partial publications.
- Read-only observation and optional diagnostics can yield when busy without
  reporting a false missing result, claiming an accepted turn or stopping the
  game. Required actions wait for their actual original operation to become
  eligible. No wait holds a resource needed by the releasing owner.
- Cancellation and actual corruption, access denial, invalid data, replaced
  owner/generation or uncertain mutation outcomes remain distinct. Do not
  retry a command merely because its exception resembles sharing contention.
- Same behavior for console and browser where they share a route. Cross-platform
  contracts retained; report only platforms actually verified.

## Acceptance

1. Inventory production file/admission/IPC boundaries and classify all direct
   access, shared wait usage, finite legacy retry, optional deferral and
   before-effect vs after-effect paths. Justify intentionally separate paths.
2. Converge on the common resource acquisition/wait contract; callers do not
   independently implement the backoff or classify arbitrary errors. Actual
   physical acquire/open is the availability test; a separate existence check
   cannot prove that the later open succeeds.
3. Test release after occupied periods (including more than an initial retry
   and a longer wait), parallel file readers/writers/commands, exact command
   once, cancellation, replacement, permanent errors, unknown effects and
   confirmed rollback. Assert observable progress and no lock inversion.
4. Run focused real multi-turn console and browser workloads with the actual
   Linux FIFO relay, real independent reviewer where #1516 requires it, and
   accepted story/receipt/autosave and returned player control. Stress overlap.
   Trace actual owner and request, not just diagnostic status. Do not claim
   full Windows verification without a native Windows run.
5. Recheck the boundaries after fixes. Persist each bounded block to GitHub
   and verify exact remote recovery. No hosted CI, raw logs or premature
   merge/closure.

Scope: infrastructure/coordination, not gameplay contract or model provider
changes. The mechanism is client/transport-owned, not a new GM authored
mechanic. No GM examples need modification unless an externally observable
GM command contract actually changes.
