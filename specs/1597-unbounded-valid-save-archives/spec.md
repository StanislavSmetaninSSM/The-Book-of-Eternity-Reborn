# Feature: valid saves without fixed archive-size limits

Source: [#1597](https://github.com/StanislavSmetaninSSM/The-Book-of-Eternity-Reborn/issues/1597).
Branch: `1597-unbounded-valid-save-archives`, exact parent
`14792cc32517bc7d1738f6835192827cb13cffbb` (verified #1516 working
checkpoint; not a main merge). This task supersedes the fixed archive size
policy of historical #1501 at the owner's later direction.

## Goal

A supported, internally coherent single-player Save must not become
unloadable merely because a long game grows beyond a hardcoded byte,
aggregate or inventory threshold. Save, listing, ordinary Load and the
first ordinary restored-state consumer must agree. A 1 GiB or larger game
is a legitimate scenario; it is not a reason to keep the entire archive
or history in memory. Actual filesystem capacity, format representability,
cancellation and I/O failures remain real constraints, with an accurate
result that preserves the old game until a confirmed publication decision.

The owner has delegated implementation and asked for autonomous work,
separate bounded tests, remote checkpoints, and honest environment limits.
No new arbitrary larger threshold. No arbitrary automatic migration of
obsolete development saves, no spiritual-combat changes, no hosted CI,
no raw game or diagnostic archives in Git, no authorization to force-push,
merge main, or close the issue.

## Required behavior

1. Distinguish structural ZIP admission, streamable durable byte DATA, and
   semantic documents actually consumed by ordinary Load. Do not classify
   valid content as invalid based solely on archive/file/aggregate length,
   number of representable members or total valid member-name bytes.
2. Verify single-disk ZIP/ZIP64 central-directory records, checked offsets,
   declared counts, lengths and actual file bounds before materialization;
   retain exact path topology, spelling rules, duplicate/case collision
   controls, fixed authorities, and declared length/SHA-256 matching.
3. Reuse the existing file-backed selected-source and private staging
   machinery. Stream hash, extraction and publication; do not buffer opaque
   archives or whole histories merely to transport them. Reuse validated
   immutable DATA only within its actual operation and ownership lifetime;
   retain fresh source/generation/effect checks.
4. Migrate buffered semantic consumers incrementally to streaming/token or
   disk-backed processing where a large valid document requires it. Preserve
   strict UTF-8/BOM, duplicates, schema and canonical cross-reference/owner
   validation; no normalization that invents content or ignores invalid
   suffixes. A logical domain limit from a separate explicit game rule is
   different from the Save transport size limit.
5. Negative or cancelled preparation leaves the active game, saved library,
   original owner/generation and published history unchanged. No retries of
   uncertain publication; use the existing contention and owner protocol.
   Historical and malformed obstacles retain clear diagnostics.
6. Test real public Save/list/Load paths using valid data crossing former
   per-member and aggregate thresholds and many members, cheap actual raw
   ZIP64/structural controls, strict semantic mutations and appropriate
   ordinary restored-state checks. Physical large tests are serial and
   sized to actual available resources; no synthetic/virtual claim of full
   physical 1 GiB gameplay.

## Acceptance boundary

An intermediate block must identify exactly which payload families or
semantic consumers it qualifies and which limits remain. Complete #1597
only when the ordinary supported Save/Load paths have no arbitrary
valid-archive-size ceilings. A larger limit/exemption for one path, a
standalone pager, or a green Save without listing/Load is not completion.
