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

## Actual causal baseline, 2027-01-01

Exact unchanged-product test checkpoint
`a4782acf8357c08e02c92db35aaf5b8f8b4bbc10`: Integration build zero
errors, 169 warnings, 264.66 s. Actual small 327-byte journal (two legal
entries), original canonical item/index, resource owner and exact actual
Save/list/typed committed Load plus independent canonical readback PASS
1/1 (runner 34.694 s; TRX SHA-256
`d90ee522717079ec6d5fa9ce35d4ab91485bc6fc692d5afb4d65f21cee847a3d`).
Actual large canonical journal 71,674,065 bytes / 5,000 legal narrative
strings; existing current item and journal validators completed, actual
Save succeeded, then raw preflight specifically refused
`game_state/npcs/item_journals.json` former trusted expanded-size
budget. Listing empty, typed NotLoaded, old generation/live marker,
original item/index/owner, old journal absence and source archive
preserved. Test 0/1 expected causal RED (runner 51.158 s; TRX
`9041c1001003af28bd129099e05f1d354f93cf4ce0e9ff30e4226451e1d95972`).
No skip, timeout, duplicate or incomplete owned cleanup. Sample
elapsed fixture 10.157 s, saved 14.183 s, refused Load 14.999 s;
sampled working set after Save 1,618,165,760 and after refusal
1,690,357,760 bytes, not peak or comparable to an admitted Load.
OOM kill counter zero in the recovered environment.

Candidate after RED uses shared canonical token framing and existing
scanner's three reference-property sets, preserving nested structured
paths and order, null vs non-null, actual relevant string content and
full raw syntax/strict duplicate checks. Retains only projection DATA
for resource-owner composition; no global cache or original-journal
replacement. The full existing current journal/item validators are
separate and still read the original. Same optional archive-member
source spelling and copy/stage digest fences generalized from the
previous skill route; original recorder fallback remains. Candidate
verification follows below.


## Final candidate verification, 2027-01-01

Exact tested source checkpoint `0830fa2632109169aa402b9512d13380191daffb`
(tree `f9740bf27438234fe864b896f4961ada8c4930f8`; production commit
`e14ac84b4411d52d506e152b5960164cc2e0b0eb`). Debug Integration build
502.73 s, 222 warnings, zero errors; Unit build 120.75 s, 48 warnings,
zero errors. Independent source and selection review accepted the bounded
candidate, including the additional soul-admission control. All 15
official categories ran serially with exit 0, no skips, duplicate test
IDs, timeouts or incomplete runner-owned cleanup. Reported **376 scoped
test executions PASS** (not a full suite or unique whole-project count).

| Official category | PASS | Runner wall | TRX SHA-256 |
|---|---:|---:|---|
| `streamed-item-journal-owner-parser` | 16 | 00:00:33.9471393 | `bef153a6f83ca98121d310150378506ed900c255b2701e4adf39b349c1d5e6e8` |
| `save-archive-item-journal-owner-admission` | 8 | 00:00:36.7275457 | `ac356501aaba5a68ae8c6509ca86116602493d22eacc23ce88bbeaeee5718ff2` |
| `save-archive-real-large-item-journal-owner` | 1 | 00:00:44.8340893 | `6240896027982c95c8a25c3b8ef65b9e3876e5596f2897004a4ba80e331430c9` |
| `streamed-item-journal-owner-neighbors` | 6 | 00:01:00.5493207 | `81c96b3421f0dd8e2e3618afee47fdf8869f19d87a2f23bb3a50d1a6c7875a4d`<br>`f4572894a63880191f8e6f4b584483ce52cd4e2ad6464a1f9707999f82a22ff6` |
| `streamed-skill-closure-parser` | 29 | 00:00:24.0225023 | `65a27ec8b78c149811f8e3015aa6cd35c56fbeefa271ad5ca2b58105e5f60cfc` |
| `save-archive-skill-closure-admission` | 7 | 00:00:35.7816945 | `082b36dd257b253640ef87572982dbdf40fa1bfb290d59c14234c568cfa5ec34` |
| `save-archive-real-large-skill-closure` | 1 | 00:00:40.1026537 | `fb79c4ad613d540b879c4ba6d232e17563ab0c516bc2770d7529d7047de2b0cf` |
| `streamed-resource-history-parser` | 10 | 00:00:28.8066066 | `331913302e09e8d64f434dd15fcb888da59320234ad06cb8576d41836cc6b8cc` |
| `resources-state` | 254 | 00:01:04.8471978 | `b284832ecada640abfcdbbb6d4b344c756acf6097b7dd9a1cab6565cf232c04e`<br>`d1a7e2fbfba9633a91b8f751751c4df9c2a80cdab9fd872c403da91bfd4c0e11`<br>`5920dbf72cf7c32705914da3edfdceb00344e5551608348e8b4792c11114808f` |
| `save-archive-resource-history-admission` | 3 | 00:00:40.7899270 | `616d8c3d72591fea2e5e21cdd1a7f689f52eea052ec0a958059a36ecd29e8423` |
| `save-archive-real-large-resource-history` | 1 | 00:01:32.7099048 | `676eb4f8146ddff7849e85efb7dca5259306fe92c1a8ff3b1d1e9aaf80171407` |
| `portable-load-original-admission` | 5 | 00:00:31.2924640 | `45a099c1dc7f450088d1f6f573fe7b568f3aec94d1cefa75f95c6c1f4472777d` |
| `portable-load-alias-admission` | 24 | 00:00:34.9746042 | `e3aca65061c1f0e86cc896ec1aea6a3c911e1920515cace17ae0a9765bc4f63a` |
| `save-archive-original-payload-crc` | 3 | 00:00:32.6411859 | `61c77cb160acdc513ec5150412081f5d60e9a6fc73c2d0aceb3846f1316206c1` |
| `save-archive-streamed-soul-admission` | 8 | 00:00:32.3586394 | `6258bea1ba554b2db56e3fa920552d2f032b33b19152cde990785125580ec446` |

Actual large journal fixture 71,674,065 bytes / 5,000 valid narrative
entries, current canonical item/index/owner and original journal
validation passed; actual writer Save, reader raw admission accepted,
list 1, typed Load Committed and full restored source equality,
including unchanged archive, manifest SHA/length, item and index,
new generation, old live-only retirement and no follow-up/block.
Existing full canonical readback also PASS. Recorded elapsed from
fixture start (seconds): fixture 9.315, saved 11.075, loaded 18.542,
restored 18.671, canonical readback 19.864. Sampled working set after
Save 1,529,700,352 and after Load 1,760,952,320 bytes, not peak,
not compared against an earlier refused Load. OOM counter zero in
this recovered environment. Regression actual skill and resource
history fixtures also completed (70,427,532 bytes and 96,545,346 bytes
respectively; exact raw/list/typed admission and readback).

The small and detached tests include manifested and manifestless
narrative/reference change, introduced absent original, unique case
alias and confusable refusal. Parser parity preserves exact scanner
reference paths/ordinals/issues/metrics, strict malformed/duplicate/
UTF-8 refusal and original raw fingerprint. No change to the full
ordinary journal reader, no whole playable continuation claim, no
archive limit exemption for unrelated roots. Companion and remaining
owner paths, config/profile, full ordinary runtime/menu and aggregate
large current-head qualification remain open. No raw diagnostic
artifacts committed or hosted CI dispatched.

Independent outcome review parsed all 18 TRX, matched the 15 category
summaries, 376 actual executed PASS and no skips/failures, independently
confirmed the exact original large-cap RED and same-size actual
committed Load plus canonical readback. Outcome accepted for this
bounded archive/owner scope only.
