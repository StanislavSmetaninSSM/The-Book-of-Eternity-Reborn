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
- [ ] Confirm waiting, cancellation, exact data, no pre-release or duplicate
      publication, and original execution/retirement guards.
- [ ] Review the delta independently; leave Windows and live-game scope explicit.

Performance: one status open/read on the normal path, no polling while it succeeds.
During sharing contention no bytes are read, no cache is safe for mutable status
or for queue authority, and no response is re-read under the queue gate. Fresh
gate-marker checks are tiny and happen only on acquisition. No state format,
terminal ownership, automation, merge, or CI change. Separate unclassified live
FileNotFoundException is not covered by this fix.


## WIP checkpoint

Queue test reproduced the actual one-second expiry in a separate contender process
and now passes with a 1.25-second hold; no close artifact existed before release.
Separate cancellation passed with the original lock held and no publication.
The C# baseline failed exactly the new status-open test (1 RED, 13 controls PASS);
current reader and game-wait verification and independent review are pending.
