# #1593: Remaining GM relay contention

Base: reviewed #1592, 4c7d2d95874e717758676df4a37c5be7874b3b9a.
Keep each block independently recoverable and verified. No merge, CI, provider
changes, raw evidence publication, or implicit retries after an unknown effect.

1. Terminal repair: use the existing typed dispatch wait. A positively verified
   zero-write wait expiry can defer the unchanged request to the next daemon
   tick; unknown delivery, replacement and nonavailability refusals retain their
   existing handling. Reuse the existing owner-bound prompt operation and bytes.
2. PowerShell launcher: distinguish genuine sharing on status open from missing,
   malformed or unavailable authority. Wait before IPC without consuming its
   budget or implying stopped. Retain raw status validation and both shells.
3. Browser journal: defer exact prelock contention while preserving full fresh
   selection and original owner/phase/receipt validation. Keep documented strict
   refusals for missing or inconsistent evidence that is not an observed transition.
4. Initial bridge status: true lock contention must not make startup uncertain.
   Preserve the first-published readiness boundary and original start/stop
   ownership; no late publication from a retired owner.

The first block uses the existing per-owner frozen prompt operation; no new cache
or replay state. Extra hashes before each dispatch remain fresh authority checks.
Re-evaluate cost and locks for the next three blocks before changing them.
Historic idle FileNotFoundException is not assigned to any of these findings.
