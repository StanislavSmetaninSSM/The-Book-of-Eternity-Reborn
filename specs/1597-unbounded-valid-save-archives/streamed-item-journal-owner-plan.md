# Proposed #1597 T008d — growing Mortal item journals in resource-owner archive admission

## Existing actual consumers
`SaveLoadService.ValidateResourceDocumentsAsync` invokes
`CanonicalResourceOwnerAuthorityComposer.ComposeAsync` for both Save
and original archive admission. The composer retains each original
source string within one operation and strictly parses all object
roots (duplicate properties *recursively* rejected). It constructs
`MortalItemCarrierCatalog` with inventory/NPC/location/vehicles/offscreen
storage and five standalone companions. Standalone companion roots do
not establish item occurrences, but their reference vocabulary and
confusable identity findings remain mandatory. The journal itself is
canonical `entries[]` with real item reference plus `journalEntries[]`
(plain narrative strings or valid objects). Other ordinary validators and
readable document UI consult the full original journal; they must not
receive the projection.

`MortalItemCarrierCatalog.Builder.ScanCompanionNode` recursively observes
exact nonempty source strings from case-insensitive direct reference,
reference-array and reference-map property families. Order, property
names, array ordinal and duplicate-reference behavior influence first
identity/confusable findings. The quest-history special unavailable
reward subtree must be deliberately handled when extending to that path;
do not silently use this initial journal proof for quest history or full
owner profiles.

## Initial scope and causal fixture
Real ordinary Save/list/typed Load with a valid canonical item and
matching index from existing MortalItemTestFixture, a genuine
`entries:[{itemId,journalEntries:[...] }]` boundary-stress journal
of many plain narrative strings totaling >64 MiB (not actually played
turns). Existing canonical item validation and relevant item-journal
shape/cross-reference validation before archive; no arbitrary identifier
or invalid unknown property padding. Confirm original owner authority
agreement, actual writer Save, preflight/list/typed causal old cap RED,
old live generation/state/source unchanged, then exact restoration of
journal bytes including item owner/index and source archive hash.
Use a small valid pair first. Four compact detached mutation/optional
presence controls as appropriate; include ignored narrative and actual
reference mutation, manifested and manifestless. Full general runtime
validator may still eagerly materialize full journal: do not claim live
continuation from typed Load.

## Candidate mechanism only after causal RED
Share exact current `CanonicalArchiveJsonReader` token/framing/UTF8/hash
implementation. Add optional string token materialization for selected
references, default unchanged. The journal may consist of one giant
entry with a huge nested journal array; avoid a row DOM of the whole
entry. Stream object fields and arrays with per-object exact duplicate
set, consume all source tokens/strict raw UTF8, require object root and
complete EOF. Preserve structured node layout, keys, order, arrays,
primitive nonnull vs null and exact reference strings consulted by the
existing scanner. Irrelevant narrative scalars become non-string
sentinels only inside transient projection; raw source/archive/staged
file remains complete and unchanged. Do not retain or serialize original
narrative or store projection as game state. Share the scanner's property
families (do not copy an independent policy); preserve map propagation
through nested arrays and distinguish immediate reference-array strings
from nested subarrays. Retain existing scanner's exact traversal/order
by running it on projected shape. Validate parity of actual reference
sets and exact identity conflict diagnostics, including duplicates
nested in ignored payload, case/confusable references, root malformed,
bad raw UTF8, escaped names and mixed reference maps/arrays. Invalid
source never obtains a valid raw fingerprint; ordinary invalid JSON
still follows existing owner invalid-root diagnostic.

Use the same ordinary source lease and copy manifest exact raw
fingerprint/length/presence. Explicit fixed path aliases resolve as in
skill source, with exact Linux source spelling; extract shared generic
optional member admission if helpful, not duplicate a whole owner
mechanism. For original ZIP validate complete raw CRC/length and SHA;
join staged exact canonical path before any owner admission can affect
publication, preserve image in candidate. Existing original recorder
route and full accepted-turn runtime remain unchanged until explicitly
qualified. No generic cap removal for other owner roots yet.
Optimization: retain only selected reference DATA plus structural
skeleton within one operation, no authority cache, complete raw and
fresh staged checks mandatory. Preserve all normal text readers.
