# T008d2 — shared standalone item companion owner admission

The previous independently verified T008d1 selected DATA mechanism
handles exact item journals. Same owner composer reads all five
standalone root paths (bonds, item text, recipes, journal, quest history);
do not duplicate a mechanism per source. The current raw/list/typed
admission rejects unqualified individual expanded members above 64 MiB.
Test-only baseline on actual ordinary writer archives: two small valid
sources, then the same shapes at >64 MiB, individually. Actual item
text contains canonical itemId/itemName and appended textContent strings;
quest history contains 5000 valid quest identity/outcome narratives,
one exact current item reward and one unavailable prior incarnation
reward with player-facing reason. Existing selected canonical shape,
item/index and quest-reward authority validators run before Save and
after restored Load. Boundary-stress synthetic records, not played events.
Require raw/list/typed causal old budget refusal and unchanged original
archive, old live marker, generation, owner/index/inventory and member
absence. No feature change before causal RED.

After RED, generalize existing projection using one exact current owner
companion registry. Source scanner keeps direct/map/array references,
strict complete UTF8, nested duplicate property refusal, structure,
array ordinal and insertion order. QuestRewardAuthority's unavailable
status logic differs on exact quest_history path: preserve original
status string values matching its shared status-field family at any
object depth and case variant, retaining original first case-insensitive
property occurrence and spellings. Existing scanner alone chooses the
unavailable subtree; no ad hoc skip condition or change to ordinary
quest readers. Other roots retain common scanner conditions only.
Use a single projection implementation, preserve journal diagnostics,
allow exact case alias only via existing optional-member resolution.

Ordinary Save applies streamed admission only to an ordinary source
under its own retained canonical lease and no rollback recorder; retain
existing route for other ownership. Carry operation-local selected DATA
and original source spelling+raw length/SHA through copy-manifest
binding, including absence. Original archive resolves exact path once,
consumes complete source, CRC/length, strict raw framing and SHA;
bind original image for each declared optional source in detached
staging, including absence; retain original-bound stage images for
fresh candidate revalidation/publication. No global cache, no
cached authority/result, no new arbitrary cap; source identity and
each stage/manifest/candidate integrity check are fresh. Selected
DATA is only used by existing owner composition, never installed.
Normal whole quest and item runtime readers still separate.
Retain exact immutable current registry and path/status semantics.

Verification after causal baseline: projection parity all other
roots, actual available/unavailable quest status and case-order
controls at multiple nested levels, invalid UTF8/duplicates, direct
optional source absence/stage change/alias across the new registry.
Real large text and quest same fixture GREEN, journal regression,
existing shared reader and neighboring agreement controls. Independent
source and outcome review. No claim of other owner documents, all
ordinary runtime/UI, or a live accepted turn. No default suite change.

## Later ordinary browser runtime boundary (T008e)
Read-only analysis of exact journal candidate identifies browser menu
load post-commit dashboard, terminal state and old RefreshGameStateAsync
as separate consumers; typed Load is not sufficient. Require exact
assigned generation, refreshed nonblocked/no-follow-up menu and
bundle, expected running validation/no browser_validation_exception,
visible next input. Dashboard error can be advisory: CanContinue
alone is insufficient. Soul summary name fallback and terminalGameOver
state/message must be preserved if extending existing sidecar projection.
Full save-list description is another UI consumer; do not truncate
archive data. Consider distinct preview only if measured and needed.

## Actual causal RED, 2027-01-01

Test-only exact checkpoint `ea480afb2aeacb3806ee69459080c742e1f27826`.
Integration build 236.01 s, 169 warnings, zero errors. Small actual
item text 310 bytes and quest history 702 bytes both canonical shape,
item/current reward authority, actual writer Save, raw accepted/list 1,
typed Committed and exact readback, official 2/2 PASS runner 33.675 s,
TRX SHA-256 `1ae77e26d57df072172fc6c8b998b6582ac680bc5633dd8b05b140e459eb401a`.
Same shapes large actual text 71,634,064 bytes and quest history
72,028,194 bytes, 5,000 valid prose records each. Full targeted fixture
validation and real writer Save completed. Both raw preflight and typed
Load refused the respective exact former expanded-size budget, listing
empty, typed NotLoaded; old generation/live marker/member absence,
inventory/index/owner and source archive remained unchanged. Expected
causal 0/2 RED runner 58.539 s, TRX SHA-256
`602859756c587ab22b83d5cc7c2c8b515aa22705f5dff3e596a84ab7d54fe640`.
No skip, duplicate, timeout or incomplete cleanup; OOM kill counter 0.
Candidate generalization and verification follow; this is not a live
played-game qualification.


## Verified bounded result, 2027-01-01

Exact tested candidate `13a6a8fa5e4fbff02af0d8c1852ccc95ff5c7fc4`
(tree `eee3ab0c7914c1c2ca907209f835ae803c007c81`). Integration build
448.15 s (222 warnings, zero errors) and Unit build 118.31 s (48
warnings, zero errors). All 19 official categories completed serially,
exit 0, no skip/duplicates/timeout, complete runner-owned cleanup:
**425 scoped test executions PASS**, not a whole-game or unique
whole-project count. Independent SOURCE review accepted production
and corrected test oracle: exact current quest case-confusable
reference with first case-insensitive status Available and later
unavailable alias ignored. No production expansion for that oracle.

| Official category | PASS | Runner wall | TRX SHA-256 |
|---|---:|---:|---|
| `streamed-item-companion-owner-parser` | 13 | 00:00:30.4101911 | `b5ec3c44e6140ce4b1f7f14d6c9404b63994f85fcd76ec693ff19d722af104f0` |
| `save-archive-item-companion-owner-admission` | 15 | 00:00:43.0876149 | `ca464ea0c5e9e497d2ca62f954e398d15bda5e1d622a2fe9c64a2ee15cd418a4` |
| `save-archive-real-large-item-companion-owner` | 2 | 00:01:00.7198535 | `6877259e3a0a423e6acd5219cc46b7fe982f88765a998530b754aee3b3ff03cf` |
| `mortal-quest-skill-reference` | 19 | 00:01:16.3342733 | `d0ffaa8e09e2060cdf18fe85a890177c5bfa7fd2d83e57ce24546e207a5b5170`<br>`87a700aa78634292c73d4101a683c4fbf587100c39bbcdf3ce92624329e30db1` |
| `streamed-item-journal-owner-parser` | 16 | 00:00:32.8455082 | `324609caf4c88dfc1a17c6f4f69f7a60b7a0368f3afc5563ba3ca7aa2bd1de29` |
| `save-archive-item-journal-owner-admission` | 8 | 00:00:36.8731937 | `f485e5fc2e1b606b55d382020e94973ddf40d2860b1cceedd251b223d5de2cc5` |
| `save-archive-real-large-item-journal-owner` | 1 | 00:00:40.6466853 | `8c6e7c2e3fa241c60152de1e4ca498e7d5759fa92175aa8872e02f2524d406e2` |
| `streamed-item-journal-owner-neighbors` | 6 | 00:00:58.1851952 | `edd8320b9ce3e485919c79e59155895268761ec65cbb63f484fa1d03473b21a9`<br>`677e6aca9672a45a2b145680b750382488ca9407e7646050f19e46876e7af017` |
| `streamed-skill-closure-parser` | 29 | 00:00:29.3139081 | `b7fc731213f3c2437718acce06623420cbf4604dd1fefca8d9275f93ba19e3a6` |
| `save-archive-skill-closure-admission` | 7 | 00:00:43.0819736 | `775ea4dc63ba13c439472ebbe7b414b22bd74cc7a0c5adc7d08e48c1e1549890` |
| `save-archive-real-large-skill-closure` | 1 | 00:00:42.1676350 | `aae7b4f0b0385ca76f3292f16ced63d21bc8b2dd50ca448ef544cb14aa2389cc` |
| `streamed-resource-history-parser` | 10 | 00:00:37.6139085 | `ff5abd711109b1281d464543ae5ec575c2a010b08d74b34ac689e429e78014b7` |
| `resources-state` | 254 | 00:00:56.5005079 | `32b5b4bf3ef3e0603729e2e1bd09b2eb90208b0ab526382a122005e7f77af8b1`<br>`3b8b8961d76bbcd516f0f4a8cf476e7dc3320da3ad94ee494bcab03f472e5611`<br>`070c8fb8a16a05e604ab325c86af548172fc3e1a21cbda52243d13e50c110f76` |
| `save-archive-resource-history-admission` | 3 | 00:00:37.1101039 | `dc5b0725bc40192304172710dfa38c7dd019c24dbedfaa7c11792961b4bb1547` |
| `save-archive-real-large-resource-history` | 1 | 00:01:23.2302878 | `24f4f796c8a487038dbda6e421bf0425fdfc2ff49f202fe2d4e20590cc331ec2` |
| `portable-load-original-admission` | 5 | 00:00:32.1825400 | `10df32ba314acf5403bceccd646981a60fc7767b4dbda1b070e0b0fd9cfb2bc9` |
| `portable-load-alias-admission` | 24 | 00:00:41.7274120 | `838eee900de4e7c63af094045a4952a1f07a576ff68612d6b0c5d0b3ca2f3f12` |
| `save-archive-original-payload-crc` | 3 | 00:00:28.2398065 | `bd3e92479bec8657e96eda612177552cfcf3e9ab3e03eeaab23ebe0c2eb37a67` |
| `save-archive-streamed-soul-admission` | 8 | 00:00:36.7852284 | `d72da8f4b08b4fc73ad8ded30d482996a6e3bb1bd7380c90ff501c0e71bd96cd` |

Actual text 71,634,064 bytes and quest history 72,028,194 bytes,
each 5,000 valid narrative records, both raw accepted/list 1/typed
Committed, original SHA/length and manifest unchanged, exact
inventory/index/persisted owner and current canonical shape/reward
readback. Generation replaced, old live marker retired, no
follow-up or blocked continuation. Both were previously actual raw
and typed refusals on the identical source-specific size budget.
Text sampled elapsed saved 7.215 s / load 14.847 s / readback
17.300 s, sampled working set at Save/Load 1,060,585,472 /
1,586,958,336 bytes. Quest saved 4.815 s / load 11.622 s /
readback 13.383 s, sampled working set 1,847,517,184 /
2,260,004,864 bytes. Not peak values or comparable speedup against
a refused Load. OOM counter 0 in this recovered environment.

The common five-member registry admits only original source DATA
through exact scoped parser/owner logic. The eight direct stage
controls cover each additional root present/absent in manifested
and manifestless variants; four unique-case alias controls and
the actual confusable quest refusal pass. Parser parity covers
all additional roots, exact original quest availability and
case-order at any actual nested object, and malformed/duplicate
and invalid UTF-8. Existing journal, skill and resource history
large admission also requalified. No generic cap removal, raw
diagnostic publication, ordinary runtime or actual played turn
qualification; other resource owner documents/definitions/state
and T008e/T009 remain open.

Independent outcome review parsed all 23 TRX and 19 runner summaries,
confirmed 425 executed/PASS with zero failed/notExecuted/duplicates,
the exact original cap RED and both real GREEN round trips with
canonical readback. Accepted the bounded source/owner change:
physical >64 MiB proof for item text, quest and prior journal
only; bonds/recipes other source/identity controls, not large cases.
