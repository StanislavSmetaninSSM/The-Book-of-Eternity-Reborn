# Plan — #1597 valid archive sizes (WIP 2027-01-01)

Issue [#1597](https://github.com/StanislavSmetaninSSM/The-Book-of-Eternity-Reborn/issues/1597),
exact separately created working branch from #1516 accepted checkpoint
14792cc32517bc7d1738f6835192827cb13cffbb. No main merge/issue closure.

## Source reconnaissance

- `SaveLoadService.cs`: TrustedArchiveBudget at lines 39–58; descriptor
  checks at 701–785 (4 MiB manifest, 8 MiB soul, 64 MiB general,
  512 MiB aggregate, 8192 entries and 2 MiB accumulated UTF-8 names).
  Only writer-named story JSONL, exact Mortal living-world history and
  root lore .bin have explicit streaming size exceptions. The raw central
  preflight (819–1090) repeats thresholds and refuses ZIP64 sentinel
  metadata; later ZipArchive preflight repeats the descriptor selection.
  Both metadata listing (534–544) and ordinary Load call these gates.
- Existing actual selected-source `TrustedLocalFileImage.CaptureFile` and
  `PreparedLoadArchive` are file-backed. Loading.cs:332–442 verifies the
  original inventory/hash, stages using a rented bounded buffer, checks
  advertised expanded length, captures file-backed images. At present it
  separately decompresses for manifest hashes and extraction. Preserve
  the current exact source/current owner revalidation, private staging
  and atomic namespace replacement; explore a same-operation staged
  hash/image only where stable and equivalent rather than a new cache.
- Semantic archive reads at SaveLoadService.cs:1170,1302,1360–1416,
  1503–1542 and .Skills.cs still allocate whole byte buffers/string/JSON
  graphs. Listing metadata, manifest, soul, resource roots/history/owner,
  skills, config, and detached afterlife profile transformation have
  distinct real semantics. Loading.cs:434–440,537–557 and
  StateManager.RefreshGameStateCoreAsync:179–405 include later consumers
  reading whole canonical documents, including chat log, current location,
  soul, resource authority, guardians, profile/settings and output.
  Therefore merely setting maximumLength=long.MaxValue (or deleting
  all limits) would create unsafe allocations and possibly committed
  continuation failure. No new absolute quota will replace them.
- Ordinary Save producer already streams ordinary file data and records
  exact length/hash. Existing save metadata and semantic-document owners
  may still read whole JSON. `save-large-ordinary-member-streaming` proves
  producer only; known opaque lore/story exemptions and accepted T016
  autosave cannot be generalized to every member or 1 GiB whole game.

## Sequence (test first, one bounded owner at a time)

A. Separate raw archive structural preflight from artificial count/name
budgets. Use standards-defined record bounds, checked arithmetic, exact
inventory and actual stream length. Cheap real raw ZIP and descriptor
RED for valid prior-over-limit inventory, with malformed/truncated/count
mismatch/invalid names, path and duplicate negative controls. ZIP64 locator,
EOCD and extra-field parsing in a distinct sub-block with tiny structural
fixtures (actual >4 GiB source only if environment permits); multi-disk
unsupported. Preserve source position. Inventory costs may scale with
actual number of valid members, not a synthetic count-sized allocation.
Do not silently mark large-byte semantic qualification from A.

B. Prove phase-appropriate transport for an actual formerly disallowed
valid durable member and total payload. First trace the complete Save,
list, ordinary Load preparation, publication and restored-state consumer.
Do not widen general buffers just to qualify a byte test. Move byte-size
admission out of structural checks for proven streamed DATA; do not
perpetuate unsound path-by-path exceptions. Audit all actual semantic
read boundaries and keep any remaining transitional guard explicitly open.
Use the existing pooled staging owner, exact immutable source/destination
hash proof and existing fresh checks. Demonstrate a real >64 MiB + 1
member and (if safe) an aggregate that crosses 512 MiB in serial test
environment; no giant sparse file or raw archive in Git. Test one same-root
Save/list/Load with exact source, restored length/hash, generation,
unchanged unrelated old state on negative and no duplicate publication.
Record actual allocations/RSS/elapsed/I/O; do not conflate a physically
large file with valid semantic data after Load.

C. Migrate specifically buffered archive metadata/manifest/semantic
consumers (manifest/metadata first, then source-bound soul/resource/skills
and linked afterlife/config/profile/other refreshed canonical roots per
actual consumer). Use bounded streaming token/entry validation or
transaction-owned disk-backed keyed data where necessary; retain strict
schema, duplicate/UTF-8/closed document, path, role/cross-reference and
authority. Verify actual old gates removed for valid data and no full
archive-payload sized temporary byte copies. Domain-specific schema limits
are not silently changed. Rerun exact related owner/canonical publication
and invalid/abort cases after each slice. Complete only when all arbitrary
archive byte/count/name ceilings are gone.

## Existing test ownership / performance

Inspect `portable-load-original-admission` (old exact budget and raw
central-directory controls), `portable-load-entry` and resource inventory
publication/rollback categories, `save-large-ordinary-member-streaming`,
`save-large-current-turn-autosave`, listing, exact alias and topology
categories. Replace prior arbitrary over-by-one *policy* expectations
only when the corresponding behavior intentionally changes; retain every
structural and semantic failure. Add a separate exact #1597 descriptor
with change hints/responsibility/exclusions, no broad runner selection.
Official Debug runner only for selected integration tests; separate
Release product build as needed, no broad suite or hosted CI.

No cache of leases, proofs or current owners. Existing selected
file-backed image+scratch owner lifetime is one fully prepared candidate
until committed, refused or retained for uncertainty; reuse only immutable
DATA with exact original source, path inventory and stage generation.
Required fresh selected archive/staging/owner revalidation is not redundant
hash work. Large input creation via existing fixture/stream once for each
necessary control; serial actual test under available RAM/disk. System OOM
counter currently 2, current /tmp has ~1.1 GiB available, workspace ~2.1 GiB;
measure again before each heavy step, preserve raw elsewhere, don't change
gameplay limits to accommodate task host.

Independent source reconnaissance accepted these distinctions and identified
the same read/metadata/ZIP64 blockers. Implementation not begun.

### A.1 structural inventory test-only RED preparation

New cheap `BookOfEternityClient.Tests/SaveArchiveInventoryPreflightTests.cs`
owns independent raw reader and descriptor outcomes. The real platform
writer creates distinct zero-byte payload names: 8193 ordinary short
names, and 3000 nested names individually below 255 characters per
component but together >2 MiB. Independently open through ZipArchive,
verify exact order, count, entry length and names; then both raw and
descriptor admission must allow these former metadata quotas, preserving
stream position. No live Save/Load or ZIP64 claim from these small
fixtures. Separate small two-member raw mutation controls require rejection
of under/over-reported count, central directory past EOCD and multi-disk.
The original structural parser may incorrectly accept under-reported count;
observe actual causal RED before deciding the minimal supported correction,
including any legitimate central-directory record framing. Old policy
tests remain unchanged for first RED; adjust only affected old policy cases
during intentional GREEN. Dedicated unit category
`save-archive-inventory-structural`. Test-only checkpoint, build/run pending;
no production behavior modified.

### A.1 causal RED and candidate (2027-01-01 UTC)

Initial official unit descriptor: 8/8 executed, 5 failures (four
exact former count/name refusals at raw and descriptor gates, one
under-reported central file-header count incorrectly accepted), 3
structural negatives passed. Runner 22.6790897s, no skip/timeout/duplicate,
owned cleanup complete. Added the valid optional ZIP central-directory
digital-signature framing control (also parsed by the real writer reader)
and three malformed residual controls before changing production. On
unchanged production official 12/12 executed: 8 causal FAIL (same five
plus three invalid residuals accepted), 4 PASS including legitimate
signature; runner 26.7135529s, no duplicate/timeout, cleanup complete.
The signature is only format metadata, never authentication.

Candidate removes only artificial count/total-name fields and checks at
all three metadata gates. Shared per-entry validation still applies exact
existing transitional expanded-byte policy. Raw preflight processes every
physical central file header once, verifies minimum possible directory
extent for actual count, validates exact framing (optional single
signature record must fill remainder exactly), and restores position.
No descriptor list prior to ZipArchive, no duplicate descriptor array
after it; actual ZipArchive inventory and required later manifest/semantic
checks retain their owners. No new cache or deferred permission. This
removes duplicate metadata allocation, not a claim of elapsed speedup.

Earlier old count/aggregate-name refusal integration oracles (including
invalid quota-only archives lacking mandatory roots) are intentionally
superseded by the specific real-writer positive/structural unit cases.
Retain byte-budget, alternate-data-stream, missing canonical roots,
manifest hash, source/owner/lease and live preservation negatives; exact
existing fixture inventory numbers and related current byte checks stay.
Do not mark T003 actual ordinary Save/list/Load or ZIP64/byte/document
work complete from A.1. Candidate build and selected GREEN pending.

### A.1 verified structural metadata block

Final selected Unit GREEN 12/12, no skip/duplicate/timeout, complete
owned cleanup, runner 27.8914898s (test total 739ms). TRX
20261231-224925-680-9-ac6c0554db3c44bbb54e57a4d44d08e8-categories
SHA256 ce92049463a45651db997f699b5d55c38276465a8a242cdc6f3e4ebcfd863089.
Owning Debug client/Unit build 226.59s, 0 errors (101 warnings);
Integration build 133.13s, 0 errors (168 warnings).
Direct `portable-load-original-admission` 5/5, runner 26.9791600s,
complete cleanup; `save-archive-inventory-neighbor-controls` Integration
6/6 passed, but the old source-string guard initially failed on a missing
next-method name. This is demonstrably pre-existing in exact parent
14792cc: SaveLoadService blob 58e3354b1dccb59817fbddef68f999a4f089a506
lacks IsTransientSaveMetadataOpenException, whereas unchanged guard blob
3c978670e95deb492d5d6cbc9902ccc7ca4d6bf5 still references it. The one-line
test-only delimiter now points at the actual following AddDirectoryToArchive
method; preflight-before-ZipArchive and all physical retained-authority
assertions unchanged. Independently reviewed. Corrected neighbor 7/7 PASS
(6 integration + 1 unit), runner 43.6928603s, no skipped/duplicate/timeouts,
owned cleanup complete. Unit neighbor rebuild 68.90s/0 errors/48 warnings.
No source guard failure concealed; no production behavior changed by that
test correction. OOM counter unchanged (2).

This is structural metadata admission: no hard 8192 count/2 MiB aggregate
name ceilings, no descriptor list/array double buffering and exact record
framing including optional signature. Does not claim full valid many-file
Save/list/Load, ZIP64, 4/8/64/512 byte ceiling removal, or whole physical
1 GiB session. Next atomic block is one actual supported writer archive with
more than 8192 valid tiny durable files; use a shared valid nested path of
~262 bytes per file to also exceed 2 MiB of aggregate name bytes while the
existing manifest remains below its still-transitional 4 MiB cap. Real
ordinary Save, list, inspect manifest, remove only test-created originals,
ordinary typed Load, exact current generation/archive/hash/inventory
readback. Measure phases and memory; if expensive, investigate the actual
existing producer path-claim and publication consumers, not a fabricated
speed comparison. ZIP64 parser tests afterward: real writer 65534/65535/
65536-entry classic/extended epilogues, independently reader-accepted,
and separate entry-size/offset extra field representation; see .NET
runtime ZipArchive source and PKWARE APPNOTE sections 4.3.12–16/4.5.3.

### A.2 actual supported writer inventory — test-only preparation

After exact structural checkpoint 0cfb3f2ed2a4b5e0e8f63aa3069d0d69b7bc5033,
one genuine SaveLoadService integration fixture creates 8193 zero-byte
durable members in its newly owned nested lore subtree, valid individually
short components and >2 MiB of cumulative names. Ordinary Save then actual
list, manifest exact length/empty SHA and path inventory; confirm existing
4 MiB manifest cap remains outside tested input. Delete only fixture-owned
originals, introduce distinct old-live marker, invoke ordinary
LoadGameWithOutcomeAsync with fresh services, require Committed,
no failure/follow-up/block, a different real generation and marker
retirement, exact all 8193 restored files/names and unchanged source
archive hash and library. This is actual full Save/list/Load operation
of tiny file data, not a physical large total-byte/ZIP64 or game-turn claim.
Named fixture/save/list/readback/load/restored phases report elapsed,
allocated bytes, current working set; note limits of available diagnostics.
Use the 10-minute dedicated save-archive-real-many-members category.
The actual Save path currently performs a linear prior manifest path
search per entry. Observe real cost before optimization; do not add a
new cache to improve theoretical count at the expense of owner semantics.
Test-only build/run pending; no new product change in this block.

### A.2 actual supported inventory Save/list/Load PASS (2027-01-01 04:02 UTC)

Exact test-only source checkpoint f2635bff7c11bd551c19c5a93cc12bd2cd9843c5,
independent source PASS, official integration
save-archive-real-many-members 1/1 PASS, test84.6955562s, runner124.5463796s,
no skip/duplicate/timeout and complete owned cleanup; actual test-owned
root independently absent after run. TRX
20261231-230040-277-9-eb5f44df55354b799c8bf52ad6c69ac6-categories,
SHA256 c1aab9aeca81a74745c4796e8e8cc6159cc4970baaa0c0bae9e4a0f60a897c6b.
Debug Integration build131.36s, 169 warnings, 0 errors. The actual ordinary
writer emitted 8193 additional exact durable empty files and >2 MiB of
valid names, current manifest below existing 4 MiB cap, list returned
the genuine archive, every relevant manifest path mapped to the empty
file digest/length. Original test subtree was deleted, and typed actual
Load committed with no follow-up or blocked continuation, new generation,
old live-only marker removed, all 8193 exact restored names/empty lengths,
selected archive hash and library count unchanged. This is whole real
Save/list/Load for the inventory boundary, not live gameplay or a large
physical byte-payload qualification.

Actual recorded timings (from fixture start) 0.333s fixture, 51.618s Save,
51.687s list, 51.861s archive readback, 83.539s Load, 83.695s restored
readback. Cumulative process allocated bytes rose ~6.20GB at Save and
~21.58GB at end across many transient objects; sampled working set
256.9→288.1→293.9→315.6→366.2→377.9 MB, not a measured peak nor a bound on
all allocations. System OOM counter remained 2 and sampled available
memory ~4.8 GB in the test. Existing writer prior path claims scan a
growing list (~33M comparisons) and publication revalidates multiple
physical members across actual owner/decision boundaries. These were
identified; no causal attribution of total allocations/elapsed to a single
subphase yet. No unsafe authority reuse or cache introduced to chase a
speedup. Valid large-count admission now proven; keep separate profiling
of actual named costly operations before optimizing them, not a blanket
runtime-performance claim.

Proceed to the separately planned [ZIP64 structural block](zip64-structural-plan.md).
The former artificial 8192/2 MiB quotas are gone for the supported
classic ZIP format. ZIP64 framing and four transitional expanded
byte/document ceilings remain open.

### Historical large-world evidence to reuse for final qualification

Ancestor #1553 recorded actual Linux console cold Load of
1,073,742,020 bytes of story (synthetic scale rows alongside prior
accepted story), actual relay one accepted 705-byte row, normal
shutdown and separate cold exact autosave Load. Historical source
45c5cd7c, evidence commit 07b89aac858502eebc6f3b4b7d6bce5e35b5830f,
`specs/1553-portable-local-storage/live-cold-load-1g-20261211.md`.
First run 221.721 s, second 50.832 s, sampled client peak 233,320 KiB.
This is historical lineage, not current-head or browser/reviewer/QTE
qualification, and not a 1 GiB compressed ZIP. A separate historical
passive lore 1 GiB source Load (2749181a) had a 1,054,385-byte highly
compressible archive, reached input but normal shutdown unqualified.
Earlier story publication ENOSPC (dd9058b4) saw journal, partial commit,
staged and installed images coexist at about 5.57 GB, 12 KiB free,
no accepted turn. Plan a current-head large run only after semantic
and aggregate admission fixes; inspect actual free capacity through
build, stage/journal and accepted turn, record actual resource evidence,
and distinguish expanded durable bytes, physical archive size, typed
Load and ordinary playable continuation. Do not introduce a new artificial
save threshold or infer a broad qualification from the prior run.
