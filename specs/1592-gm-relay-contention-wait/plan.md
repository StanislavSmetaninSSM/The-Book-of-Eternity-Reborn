# #1592: Wait for original GM relay contention

Base: #1591 at 65b579201701985a1849591cc9937daa35826ae6.
The diagnostic status reader retries only the actual FileStream constructor's
supported sharing error. Fresh path admission on each attempt; no retained lease
and no retry of reading, format validation, admission protocol or publication.
Propagate existing caller cancellation. The relay queue waits on the same gate
through proven pre-effect contention instead of expiring after one second;
shutdown/cancellation remains possible. Recheck close markers behind the gate;
the existing response applier verifies the original request/witnesses before
writing. Other faults and uncertain outcomes remain refusals; no replay.

- [ ] Reproduce status-lock and independent queue-lock refusal before changing code.
- [ ] Confirm waiting, cancellation, exact data, no pre-release or duplicate
      publication, and original execution/retirement guards.
- [ ] Review the delta independently; leave Windows and live-game scope explicit.

Performance: one status open/read on the normal path, no polling while it succeeds.
During sharing contention no bytes are read, no cache is safe for mutable status
or for queue authority, and no response is re-read under the queue gate. Fresh
gate-marker checks are tiny and happen only on acquisition. No state format,
terminal ownership, automation, merge, or CI change. Separate unclassified live
FileNotFoundException is not covered by this fix.
