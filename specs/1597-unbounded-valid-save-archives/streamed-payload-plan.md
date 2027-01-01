# #1597 T005/T006 — separate actual byte and aggregate controls

The two structural ZIP64 gates are qualified; neither proves a physical
4 GiB payload or the removal of all size ceilings. The next evidence
must use the public Save, ordinary library listing, and typed Load
with independent receipt and restored bytes, not only descriptors.

## Consumption audit

Independent source review found the existing archive/extraction/publication
transport bounded: SaveLoadService.Loading.cs PrepareLoadArchiveAsync
validates the exact captured archive, hashes its manifested members,
then streams extraction using a pooled fixed buffer; prepared images and
the namespace replacement are file-backed. After extraction, however,
PrepareDetachedLoadProfile materializes profile/soul/Shining Abode and
config is read whole. The archived metadata, soul, resource definitions/
state/history and their owner lookups, and canonical skills are also
buffered. StateManager refresh materializes fixed state and output JSON
plus resource projection; its story detection enumerates all stories
JSON/JSONL and still materializes legacy JSON or individual records.
The actual console continuation validates loaded canonical state; its
generic game_state/lore JSON integrity pass streams syntax but many domain
readers remain eager. Browser uses the typed load plus refreshed view.
Do not use FixedLoadStatePaths as an exhaustive consumption inventory.

Therefore qualify a non-document class of ordinary passive binary data
in the actual durable lore namespace (nested paths included), rather than
adding a bespoke exception for the fixture's exact name or changing the
global IsOpaqueLoreBinary used in turn/snapshot validation. All raw and
canonical path/identity/hash/length guards stay in effect. Require canonical
lexical paths and a real passive binary member, not aliases into state,
not unknown JSON/JSONL, not unqualified canonical documents or arbitrary
paths. Keep the existing temporary semantic document ceilings for this
stage. Subsequent semantic migration and overall elimination of artificial
limits remains required (T007/T008/T009).

## Causal physical checks

- T005: a nested ordinary binary lore member of 64 MiB + 1 byte (real
  source, nonzero distinct tail), actually saved by the normal writer.
  Confirm exact entry length/manifest SHA, visible library listing,
  remove only the fixture's own original source, create live-only sentinel,
  fresh service and typed Load. Require committed exact new generation,
  no follow-up/block/debt, exact restored size and SHA via streaming,
  old marker absent, archive hash unchanged. Before changing code, old
  refusal must occur at the raw advertised-size gate, not fixture validity.
- T006: nine separate binary members of 57 MiB (513 MiB), each below
  64 MiB, all individually identified and manifested; old failure at
  the aggregate threshold separately, not per-entry. Same exact
  Save/list/Load controls. No fake virtual numbers or same run credited
  twice. Existing malformed paths and remaining semantic limits must
  still be refused in bounded neighboring controls.

Heavy cases separately and serially. Fixture root must be on disk,
not /tmp tmpfs; choose a fresh owned workspace TMPDIR with current
free bytes checked, no other expensive action. Zero-filled/sparse
source with nonzero markers keeps compressed archive small; the
actual Load must still write and hash all 513 MiB. Remove source
before Load only in the owned fixture. Check workspace and OOM
counters at each phase; genuine resource exhaustion remains a
resource limit, never a behavior PASS. No new immutable-result cache:
raw validation, staged identity and generation revalidation retained.

### Actual causal RED (2027-01-01 04:42 UTC)

Test-only remote f6283d5bfcad75c2ed1ee97d0602ef6a6c599cea,
Debug Integration build155.98s zero errors,169 warnings. Exact two
distinct official singleton cases reached normal Save, independent
manifest/hash/readback, listing and actual typed Load, followed by
unchanged live marker/generation and journal absence on refusal.
One 67,108,865-byte member: raw and actual Load refuse with
"exceeds its trusted expanded-size budget", list0, NotLoaded.
Test2.10s measured interior, runner31.548s, TRX
b3f2d033ca5f9ad414ccd10e2ea46a67fe669f0b1597bb82c73c4f584af83ec6.
Nine 59,768,832-byte members (537,919,488 total):
raw and actual Load refuse with "exceeds the trusted aggregate durable
expanded-size budget", list0, NotLoaded; measured interior10.263s,
runner38.289s, TRX
e65d4711f3ace41eced880ccf11029da4683e7c9365931f2efc1cb446989b57f.
Both expected causal FAIL1/1, no skip/timeout/duplicate, runner cleanup
complete. Sparse input was actual file length, full bytes hashed/read
via genuine writer; no materialized Load in RED. Workspace disk
available ~2.17GB, OOM2 unchanged.

Candidate confines newly streamed passive nested binary lore class to
archive admission; preserve prior global top-level opaque-lore predicate
and all turn/snapshot uses unchanged. New canonical nested predicate
checks exact prefix/suffix, component shape, no empty/dot/dotdot,
backslash or surrounding whitespace, requires a nonempty stem; late
canonical path/topology/hash/ownership checks remain intact. No new
semantic-document exemptions. Exact old semantic limit and unresolved
alias boundary controls remain and nested valid members now positive;
assert the global predicate still rejects nested members. Candidate
SOURCE review and new builds/GREEN pending.

### Verified bounded GREEN (2027-01-01 04:54 UTC)

Exact source d00c9cd97215551b4c9cedda90e5454f236d2fe1,
independent source bounded PASS; no blocker. Windows-specific
trailing-dot component normalization is a separate existing final
path/topology concern, not Windows qualification. Debug client/
Integration build300.11s zero errors,222 warnings.
Official singleton physical member PASS1/1 runner49.480s,
raw accepted/list1/Committed, phases fixture/save/readback+list/
Load/restored 0.149/1.069/1.617/6.867/7.045s. TRX SHA
b67e1795faecfa5df885b5090e6e8ac06cd32080cdc7fc6688c4125f077770c7.
Official distinct physical aggregate PASS1/1 runner60.685s, nine
57MiB members, exact physical streamed restored 513MiB; phases
1.224/5.181/6.923/27.254/28.853s. Raw accepted/list1/Committed;
actual bytes, names, digests, original archive unchanged, new
generation, old marker absent, no follow-up/block/journal. TRX SHA
e06eeea3dee45b09fc495a04964a9b02e8efbabf39dd4176df194ddab21e5fb7.
Final sampled aggregate working set269MB, cumulative allocation105.64MB,
disk free1.629GB after restored bytes from2.168GB prior; not a peak
memory or disk-pressure proof. Same normal cleanup returned disk space;
no new OOM kills (counter2).

Original admission5/5 runner30.270s includes current semantic and
nested alias admission boundaries. Subsequent Unit rebuild84.71s,
zero errors,48 warnings. Neighbor7/7 runner50.639s; classic12/12
26.875s; ZIP64 entry25/25 23.347s; epilogue25/25 27.233s. All
seven GREEN categories no skip, timeout, duplicate case or incomplete
runner cleanup. Total distinct scoped checks76/76. T005/T006
qualified for passive nested binary only. Temporary eager semantic
4/8/64/512MiB policy still remains; next T007 streaming manifest/readers.
No whole-issue, >4GiB physical, actual full console gameplay or
Windows qualification claimed. No merge or issue closure.
