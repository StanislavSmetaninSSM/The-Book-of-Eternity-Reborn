# T008d3 — defined and live resource roots, exact streamed admission

Existing current SaveLoadService reads mandatory resource definitions and
state as whole bytes and decoded text; ValidateResourceDocumentsAsync
uses existing typed parsers then streamed history and exact canonical
owner composition. Original archive reading still uses 64 MiB generic
expanded member cap, independent of actual definition/live-entry domain
bounds. ResourceDefinitionCatalog.ParseCanonical invokes
ResourceMaterializationContract.ParseDefinitions: complete strict JSON,
recursive exact duplicate and root closed-object/schema/array/count checks,
then typed per-definition parser and global key/materialization identity
and confusable indexes. ResourceStateContract.ParseCanonical similarly
validates root, state entries and global exact coordinate and latest
transition IDs; unlike definitions it includes all typed row issues when
root has other issues but valid array and size. Domain MaxDefinitions=256
and MaxLiveEntries=20,000 remain unchanged throughout this task. They
are not save byte limits.

## Actual causal fixture before product changes

Use actual MortalLiveSeedBuilder current canonical definitions/state/
history and real owner. Small normal JSON format plus large valid
format-layout stress separately on definitions and state: distribute
70 MiB of legal whitespace between actual rows in the existing root.
No synthetic huge resource identities, no invalid property padding,
no assertion of organic game growth. Current canonical parse, original
definition data, state/history fingerprints and actual owner agreement
verified before and after rewriting layout. Actual writer Save, raw
preflight and list / typed Load, exact original payload and manifest
SHA/size, exact source archive, old generation/state/member absence on
refusal, then exact restored raw and canonical fingerprint/owner
agreement. Authority reserialization is compared semantically to live
authority and exactly to manifest and restored archive bytes. This
does not claim runtime projection, an actual replay invocation or
a live accepted turn. Two small controls then two causal large cases.
Do not apply candidate until exact source-specific cap RED observed.

## Candidate after causal RED

Shared canonical closed array envelope using existing
CanonicalArchiveJsonReader row reads, strict full raw UTF8/JSON/framing,
decoded recursive duplicates, root shape/schema/count and exact raw
SHA. Separate diagnostics in original order (duplicate scan -> closed
root -> schema -> array shape/count; definitions root-invalid means
typed issues are not exposed; state parses valid array even with other
root issues). Retain existing exact duplicate/confusable owner and
transition/definition identity accumulators and work meter by sharing
their per-row methods between old and streamed callers. No separate
typed semantic implementation; only typed immutable DATA and global
indexes retained, no whole source string or whole root DOM. Preserve
domain count limits, finish raw syntax/duplicate detection even on
overrun, do not construct useful authority/fingerprint for invalid
typed or root data. Actual row sizes/counts retained to platform actual
bounds, no replacement arbitrary byte ceiling. Old strict decimal
lexemes, exact string normalization, all canonical values remain:
streaming is not lossy numeric/string conversion.

Ordinary Save with no original rollback recorder and appropriate
trusted local writer per required path reads lease-bound actual original,
complete only admitted source; retain exact raw SHA/length and join
before manifest copy publication, original recorder route and old exact
required source spelling unchanged. Original archive resolves exact or
existing single alias, length/CRC/strict SHA/EOF and actual parsed
definitions/state/history/owner agreement. Original-bound required stage
images retained before detached profile mirror; candidate fresh checks
and publication verify them again. Shared resource composition consumes
already parsed definitions and exact state under originating ownership;
no separate cache or reused authority, no weakened preflight/rollback.
General runtime readers and unrelated owner docs unchanged. Tests for
typed/old parity including duplicate/unknown/root type, domain count,
exact decimal/confusable identifiers/transition, malformed UTF8 and
original stage mutation (manifested/manifestless) with unchanged
source/old generation, plus actual large two and targeted prior
shared history/owner/original/soul/skill/companion controls.

## Actual causal baseline — 2027-01-01

Exact unchanged-product test-only checkpoint
`deca2aeef865a4b1292c61e34299f35167afdf9f` (Integration build
234.02 s, 169 warnings, zero errors). Small actual state 1,721 bytes,
3 rows; definitions 6,882 bytes, 9 rows; exact writer Save, raw
accepted/list1/typed Committed, fingerprint/owner agreement and
readback. Official 2/2 PASS 39.522 s, TRX SHA-256
`d2fa6cb6cf6a515d228d6c25e3bbdfda9ffd87f2302ea0ab52864bcc2e2a60dd`.
Large same real canonical rows with legal layout: state 73,403,161
bytes and definitions 73,408,322 bytes. Previous current typed
schema/owner/fingerprint validation, actual writer Save and manifest
completed; raw admission and typed Load failed at the exact old
per-member expanded-size cap, listing 0, NotLoaded and old protected
state/generation/member absence/source archive retained. Expected
causal 0/2 RED runner 46.450 s, TRX SHA-256
`d7f15617530c419d074f84e0d90ccfb23262ca7483d90e1c1873d78e751a8f9c`.
No skip/timeout/duplicate/unclean owner and OOM counter 0.

Candidate includes the specific ordinary loaded-resource projection:
fresh same-lease typed definition and state roots plus previously
streamed history, only when loaded mode and three actual ordinary
writer paths, with existing mixed/non-ordinary fallback. Exact
previous CompleteCanonicalProjection and visibility/owner scope
rules unchanged. Verify the actual loaded energy row and resources
count with original current typed values in the new GREEN fixtures.
No change to general ordinary turn/menu runtime readers, no stored
authority from archive preparation and no gameplay continuation claim.


## Final bounded verification — 2027-01-01

Exact tested candidate `ff70a8a4d00784764ab05ff3ec189488de2c5028`
(tree `5d539a77e513a67b17b20c9f6162312908d309b2`). Integration build
471.71 s (222 warnings, zero errors) and Unit 143.50 s (48 warnings,
zero errors). Independent source review accepted shared row parser,
full wrong-root syntax parity and loaded-only fresh ownership route.
All 21 official categories completed serially, no skip, timeout,
duplicate or incomplete runner-owned cleanup. **450 scoped test
executions PASS**, not unique whole project or full gameplay suite.

| Official category | PASS | Runner wall | TRX SHA-256 |
|---|---:|---:|---|
| `streamed-resource-root-parser` | 36 | 00:00:29.3545936 | `514d1ff41dc1cc79ac8ecafcddef1e47f3c68e5df8f807274716c784b2e1c326` |
| `save-archive-resource-root-admission` | 6 | 00:00:45.7493637 | `d8efe9c1420bbe29992e785c34c2363c28c5b9bca2b743a08117872d7582951a` |
| `save-archive-real-large-resource-root` | 2 | 00:01:00.3641896 | `1584ce6ab34583f06bd654bfe175425b8e7c5f053d211b08f5f1609713b1da20` |
| `streamed-resource-history-parser` | 10 | 00:00:31.2150763 | `6aa004fae1dfae0312c50a1e441cce3078fb912441b90b417db9a5201296e1af` |
| `resources-state` | 254 | 00:01:00.2666153 | `d17f83d712017ccab3cc48fd9cd31cb18d8010005c52600199a8a8333e7ed6d1`<br>`5152552ea7a6ceafe1cede58d9644c1c71faee85da782b828f3cc76c9a28bfc1`<br>`14aac004bad52c4c5c4222bcf1c957ad31d9483e8344964a486211fc916b4950` |
| `save-archive-resource-history-admission` | 3 | 00:00:37.3341946 | `4992c75d57d84022916dbe1c82bea00db06d4bc21ec19dd37ee0f68d16ac811a` |
| `save-archive-real-large-resource-history` | 1 | 00:01:23.5474039 | `0c18ac36c4ad8d1e1b164ad61460fd1060d00a3c7e4364782117f24542f14c10` |
| `portable-load-original-admission` | 5 | 00:00:34.0758908 | `0f84bc2f7ce533bb5f21fdc9029062615e5fae4d74e15ba78d519c57dd775c1c` |
| `portable-load-alias-admission` | 24 | 00:00:44.1165260 | `bac80256980198b05d3b849913411b82917aa528a034ac18796c93f09db42433` |
| `save-archive-original-payload-crc` | 3 | 00:00:32.6723096 | `5c5e9183595623fc8147013e1d563501f649a329d04d7acaa0f651c5c373289e` |
| `save-archive-streamed-soul-admission` | 8 | 00:00:40.2582253 | `3ddce3fdd6dce3cab62e4dc79752e25b11b2fe67ec9b6478e0b10ca45bc1330d` |
| `streamed-skill-closure-parser` | 29 | 00:00:34.3995792 | `f0847dcf382862b21b7693889b50c9e7995b45977a1a62c2b38ef323683af669` |
| `save-archive-skill-closure-admission` | 7 | 00:00:49.1556246 | `438b2885b48fc5d0d72f87c5967552c39d15f99005163782123379b360ec0f9f` |
| `save-archive-real-large-skill-closure` | 1 | 00:00:49.7369842 | `5de6dfb232bb908d353e6411de6a62b22071b25b0787ac56aa70f9f36315162b` |
| `streamed-item-companion-owner-parser` | 13 | 00:00:37.1241251 | `2d9722733b1796172ca6643cbcc329c8c3e0ec2938010dfa9b01a96963e5942b` |
| `save-archive-item-companion-owner-admission` | 15 | 00:00:52.4847009 | `d59a35d168ffe5df64b4b8c6be7352042ff8ff8f5958387a6f964810f05a0a01` |
| `save-archive-real-large-item-companion-owner` | 2 | 00:00:59.6530947 | `0b348871aeaaaf9791f79df042a982d105921b3e617d3262d5a9d7bca7bdee6b` |
| `streamed-item-journal-owner-parser` | 16 | 00:00:26.7628483 | `09bd931e10b773f5ffe1e18f89dd16063284ec45145ac9d9174059cb64da1983` |
| `save-archive-item-journal-owner-admission` | 8 | 00:00:40.8254039 | `e0c20e9a80410dc83da20805fa9eb0891e8d13545c8c748d69afe6ca20b5cd42` |
| `save-archive-real-large-item-journal-owner` | 1 | 00:00:51.8647500 | `dbabe0619dfe5da5c4972ae9c92b874c3cf9d6680879f188a119b4b5b0fe993c` |
| `streamed-item-journal-owner-neighbors` | 6 | 00:01:03.7156880 | `7c997efa7c644add5325ba8b9774e6fd4d492ced7cd98ac95dcbc05d7f35c728`<br>`2fe0fc4b6cebdc861fbd7cdfbe3756d176f479ecab0412bc38946b5c1c31fea5` |

Actual state 73,403,161 bytes / 3 genuine state entries and definitions
73,408,322 bytes / 9 genuine definitions, enlarged solely by valid
JSON formatting (not organic game growth). Both same prior RED
fixtures now raw accepted, list 1, typed Committed, new generation,
old live marker retired, exact source/archive/manifest/restore,
original state/history fingerprints and recomposed owner agreement.
Loaded actual Mortal player projection available, energy current/max
equal to original typed ledger, 3 resource rows. Existing typed
canonical readback passed. State sampled elapsed saved 8.935 s /
load 17.725 s / readback 19.089 s, sampled working set after Save
722,497,536 and after Load 1,108,480,000 bytes. Definitions saved
4.234 s / load 12.488 s / readback 14.135 s, working set after Save
1,318,551,552 and after Load 1,664,081,920 bytes. No peak or direct
comparison against refused baseline. OOM counter zero in current
recovered environment.

36 parser checks exercise old/new exact root/typed diagnostics,
domain limits, arbitrary decimal/duplicate/Unicode identity semantics,
malformed UTF8/extent, actual BOM and partial value reads. Six direct
checks include both small actual archives and four independent
manifested/manifestless required detached source drift refusals,
before lease/publication. Existing resource history/skill/companion/
journal real large controls requalified. Fresh loaded root projection
consumes three current exact ordinary files under the same lease;
non-ordinary/mixed route and all ordinary runtime consumers unchanged.
No raw diagnostic publication, no hosted CI, broader owner roots and
general byte caps/config/profile/ordinary runtime/large live checks
remain open.

Independent final review parsed the 24 TRX and 21 runner summaries:
450 executed/PASS, no failed or notExecuted, exact prior causal
cap refusal and same fixture committed Load and loaded resource
projection readback. Accepted this named source/owner and initial
loaded-resource projection scope only, not normal next-turn gameplay.
