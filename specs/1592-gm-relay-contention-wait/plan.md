# #1592: Wait for original GM relay contention

Base: #1591 at 65b579201701985a1849591cc9937daa35826ae6.
The diagnostic status reader retries only the actual FileStream constructor's
supported sharing error. Fresh path admission on each attempt; no retained lease
and no retry of reading, format validation, admission protocol or publication.
Propagate IPC caller cancellation and give status acquisition its own 3s/15s
participating/Load deadlines without spending the subsequent original IPC
deadline. Cancellation before the first Load frame is a known refusal, not a
blocked continuation. Explicit browser cancellation cancels pre-send waiting
without cancelling the receipt of an already-started stop. Game-only timeout/health hints skip an exact busy
open and let the authoritative Ready/deadline loop proceed. Retry an explicitly
busy startup timeout hint on later ticks, after checking Ready; truly absent
or invalid hints retain the configured fallback. The relay queue waits on the same gate
through proven pre-effect contention instead of expiring after one second;
shutdown/cancellation remains possible. Recheck close markers behind the gate;
the existing response applier verifies the original request/witnesses before
writing. Other faults and uncertain outcomes remain refusals; no replay.

- [x] Reproduce status-lock and independent queue-lock refusal before changing code.
- [x] Confirm waiting, cancellation, exact data, no pre-release or duplicate
      publication, and original execution/retirement guards.
- [x] Review the delta independently; leave Windows and live-game scope explicit.

Performance: one status open/read on the normal path, no polling while it succeeds.
During sharing contention no bytes are read, no cache is safe for mutable status
or for queue authority, and no response is re-read under the queue gate. Fresh
gate-marker checks are tiny and happen only on acquisition. No state format,
terminal ownership, automation, merge, or CI change. Separate unclassified live
FileNotFoundException is not covered by this fix.


## Linux verification, 2026-12-16

Verified implementation: `3430d25750f6c1f223f4d4e300e8b94ef3c699c`.
Fresh unit and integration builds: zero errors. Independent source re-review
accepted the status budget separation, explicit pre-send cancellation, unchanged
post-send authority, and queue close/one-execution ordering. No new cache,
legacy fallback, workflow, provider, merge, issue closure or raw publication.

- Baseline C# suite: the new held-status test failed with the actual sharing
  error; 13 existing controls passed. The baseline separate worker failed
  while the queue gate was held past one second.
- Fresh built C# and a separate .NET holder: diagnostic poll distinguished
  Busy from Missing; blocking reader stayed pending on 300 ms and 1.25 s
  holds and returned exact UTF-8 status after release. Neither cancelled Load
  path sent a stop frame or blocked the existing continuation.
- Fresh original PTY relay: witnessed native lock contention for over 1.25 s.
  Close acquired/published first, the real relay acknowledged closure and no
  execution reservation, child or apply occurred. The existing child-first
  case still reaches one effect and drains before closure acknowledgement.
- Official category results, distinct: 19 status/Load pre-send; 19 queue/worker
  protocol; 12 actual relay transport/driver; 5 strict original Load protocol;
  9 game terminal-wait cases, including 8 integration scenarios. Total 64
  PASS, no skips; successful runners completed owned cleanup. Real Ready
  completed while the daemon status remained held. After release, the
  disabled-timeout hint still resolved to the original extended budget.
- On two runs, all four older `gm-load-stop-faults` fixtures stopped in
  NamedPipeClientStream.Socket construction with EACCES before reaching the
  intended Load fault; they are unqualified, not counted among the 64. Native
  Windows and a fresh full gameplay turn were not run. The previously seen
  browser idle FileNotFoundException is still unattributed and outside this fix.

The tested production tree was restored in a clean checkout from GitHub before
the test-only relay driver fixture wiring adjustment. That adjustment restores
the module lookup and verifies that a present but undrained receipt refuses
rollback; it does not change production behavior.
