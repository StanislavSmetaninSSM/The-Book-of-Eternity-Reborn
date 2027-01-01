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
