# #1597 T007a — stream the ordinary save integrity manifest

This phase is separate from T005/T006's qualified passive binary
transport. A valid arbitrarily long inventory currently still fails
the fixed 4 MiB manifest preflight. An ordinary writer also creates a
full UTF-16 serialized string and then a UTF-8 copy. Removing only the
reader ceiling is not sufficient.

## Contract to preserve

SaveLoadService's writer produces schemaVersion1, SHA-256 algorithm and
sorted rows under its existing serializer options (indented camelCase,
unsafe-relaxed encoding, ignore null, no BOM). Preserve schema,
serialization and owner/source-completion ordering. Stream encoded
manifest directly to its ZIP entry; the row metadata/inventory still
needs representation, not an additional whole serialized string/byte
array. Manifest itself is not a manifested member.

Current reader first checks original ZIP physical structure and exact
member lengths, archive payload path/topology, mandatory canonical soul,
resource and skill documents. Manifest optional historical behavior
stays unchanged. StrictJsonAuthority's JSON DOM plus Deserialize strictly
rejects duplicates recursively, case-insensitive (including decoded
escape-equivalent names and unknown nested object members). Unknown
properties otherwise have ordinary serializer compatibility; arbitrary
root/row property order, optional UTF-8 BOM, schema/algorithm and
numeric conversion behaviors must be preserved. Do not replace this
with direct DeserializeAsync alone: net8 does not provide equivalent
recursive duplicate handling. Manifest root must be one complete JSON
value within exact advertised length and true stream EOF. Check
truncation/overrun as length corruption, not oversized. No new fixed
manifest size, row-count, or aggregate-name ceiling.

Preserve the exact original case comparer, exact-before-sole-alias
resolution, distinct native names, no duplicate normalized claim,
reference-identity uniqueness, missing/extra manifest rows, exclusions
for ephemeral/manifest, exact integer length, valid SHA syntax, exact
payload hash and coverage. Actual archive entry decompression remains
streamed. If joining rows during parsing, do not let partially parsed
root/late malformed content establish any authority; only complete
root and rows plus exact payload checks are valid. ZIP entry streams
are not guaranteed seekable; opening current manifest and other entry
streams concurrently or repeatedly must be explicitly supported and
verified, otherwise retain necessary parsed row metadata (not full
encoded document) then perform existing hash join. Preserve historical
absence/optional aliases exactly and keep current source/image/lease
revalidation, cancellation/prepare-before-publication. No cross-owner
cache.

An incremental token reader can build on patterns in the already
qualified TrustedLocalFilePublication.FrameMetadata.cs token reader
and JsonSyntaxStream, but frame regions differ (manifest BOM, current
options/UTF-8, exact ZIP stream EOF, compatibility for unknown properties).
Do not refactor unrelated frame consumers in this block without their
own regression qualification. Retain only actual incomplete tokens /
whitespace carry and bounded per-row state. Existing .NET parser needs
largest token/whitespace contiguous input, so report this limitation
and actual memory measurements rather than promising constant memory
for impossible individual values. Semantic path length and hash/number
format remain real structural constraints, not invented file limits.

## Tests first, separate causal evidence

1. Cheap actual normal writer small save, construct a source ZIP with
   valid same manifest claims padded beyond 4 MiB (not a writer-large
   case). Independently verify final JSON and exact unchanged durable
   member lengths/hashes. Actual raw/list/typed Load on old production
   refuses old manifest cap before replacement; retained live marker,
   generation and no transaction journal. Separate malformed controls:
   case- and escape-equivalent duplicate root/row, unknown nested duplicate,
   wrong schema/hash/length/type, missing/extra claim, repeated original
   exact and alias, malformed/trailing/truncated content, BOM/unknown
   nested unique valid fields and order variation. No claims from fake
   declared manifest size. Existing native-name/portable original
   admission tests stay in scope. Use small fixtures for most negatives.
2. Actual normal writer manifest over 4 MiB, not a padded hand-built
   manifest. Reuse already-proven 8193 zero-byte inventory topology with
   longer valid distinct nested names (e.g. three/four components within
   per-component and host max path); check genuine manifest length,
   independently verify all exact entry names and SHA rows, list and
   typed load after removing only owned fixture source. Compare named
   phases, report sampled working set and cumulative allocations
   separately. Don't repeat expensive test just to claim timing gain;
   one actual post-change result plus previous independently distinguished
   inventory result. Tight source identity and no follow-up.
3. Unit/ordinary affected targets official runner, not whole suite; serial
   resource checks with existing disk limits. After exact source review
   and verified candidate closeout, continue T007b save_metadata.json
   reader/writer and remaining semantic consumers.

### Exact causal RED and candidate (2027-01-01 05:05 UTC)

Test-only b7e4fd319257332a82b2fb495446ca547bfdee45, integration
build150.56s, zero errors,169 warnings. Official 12 cases:
11 existing compatibility/strict-claim controls PASS, only the
actual valid padded >4MiB manifest fails at the old size gate,
listing0, actual typed NotLoaded, exact old generation/live marker/
manifest fixture absent/journal absent; writer archive and its original
rows independently parsed and all payload SHA/length checked. Runner
35.619s, no skip/timeout/duplicate, owned cleanup complete. TRX
e9621ff7bd9434c5b3e93ae8be7c2676499939e05333fdc15e75b2f08909e933.
This is not an actual naturally large writer manifest.

Candidate streams writer directly using exact original serializer options
and order. Removes former 4MiB cap for the integrity manifest name
(case-insensitive as existing identity mapping); semantic document byte
ceilings remain. Reads ZIP entries using a small token buffer with exact
advertised length and real stream EOF checks, optional exact UTF-8 BOM,
strict string/number types and original default values; recursive duplicate
name checks on known and unknown object members. Grow only for actual
incomplete input and geometrically refill to avoid byte-at-a-time
rescanning; release oversized carry when possible. Parse rows into the
existing provisional normalized claims dictionary (no full encoded
manifest, DOM, duplicate parsed row list); full root/schema complete
before the original hash/length/claim/reference/coverage join, no
publication authority changes. Two additional large actual token controls
exercise multiple buffer rows and nested duplicate after large token.
Old size-only boundary now permits manifest descriptor >64MiB, old
malformed manifest control has real mandatory roots rather than
size-only refusal. Existing manifested-save authority source guard
follows current parser and existing Load partial without removing
other guard assertions. Source review and fresh GREEN pending.

### Core semantic GREEN and actual writer qualification wave (05:11 UTC)

Candidate exact ac6644403e9c75fad2165f52434fb2fb6ec27f0a,
independent SOURCE bounded PASS. Debug production/integration build
270.47s zero errors,222 warnings. Official manifest admission
16/16 (38.187s runner), original admission5/5 (21.749s), native
names8/8 (25.709s), alias admission24/24 (34.599s). Total53 distinct
scoped checks, no skip/timeout/duplicate/incomplete runner cleanup.
The padded >4MiB valid manifest, old and new compatibility controls,
and actual long token followed by known fields accepted; duplicate,
wrong type, truncated, hash/count, alias controls still refuse.
TRX for first category dc767dd76a1d798a1c68293c357cb659c9584b5cd2cf25d5a147433de5be6831.
OOM2 stable. Not yet naturally generated large writer manifest.

Test-only qualification wave: separate normal Save/list/typed Load
with 5000 distinct long valid nested paths of four components, each
within host component limits and fewer than 8193 entries. Confirm
actual emitted manifest >4MiB, no hand padding; exact original
inventory, digests, restored lengths/names/gen/old-marker/archive
identity. Preserve previous 8193 fixture via its own parameter and
original path lengths/cap historical assertion. Add tiny former
serializer byte-for-byte parity including Unicode path (same prior
record/options string-to-UTF8 encoding), actual invalid UTF8 unknown
string, actual central entry expanded length +/-1 with complete
manifest and a trailing whitespace byte; require typed refusal,
actual raw admission and unchanged generation/state. No product edits
in this wave. Source-review and test execution pending.

### Reached new defect and CRC correction (05:16 UTC)

On test-only 73a175b23ec60b8a2859ac4a60d880d9c0128738,
integration build137.06s zero errors,169 warnings; official
20 cases:19 PASS incl old format byte parity, invalid UTF-8 and
the actual too-long length truncation (central +1); only central -1
of complete JSON followed by an extra real space incorrectly
Committed. Raw admitted/list1, .NET ZipArchiveEntry.Open's deflate
view clipped to declared expanded length, so its EOF concealed
the actual extra space. This is a real correctness hole, not a
fixture or resource limit. No skip/timeout/duplicate, cleanup
complete. Runner40.894s TRX
b9f1aadead13b5b4e27d4280697619d0d44134ede6f5321ddb475830ccb8708e.
The natural writer and subsequent categories did NOT execute in
that stopped chain. Existing 16-case core GREEN remains separate.

Independent SOURCE review recommended precise additional CRC32
verification over every actually read original decoded byte (BOM/
whitespace included, never repeated carried bytes), compare finalized
IEEE ZIP CRC to original ZipArchiveEntry.Crc32 after complete JSON and
declared EOF. It catches the reached clipping with unchanged actual
CRC and independently corrupted central CRC. No second decompress,
no new quota, no unrelated raw local/central/data-descriptor behavior
changed. Known numeric CRC vectors 0, CBF43926, 4A6BECBE (BOM plus
Cyrillic) and 29058C73 (all 256 byte values) tested whole/chunked with
independent zlib values. Qualified view is the exact decoded bytes
exposed by current platform reader and their CRC, not proof of
uncapped physical raw deflate expansion when length and CRC are
jointly reauthored. CRC is format consistency, not cryptographic
authority. Full uncapped compressed-range reading with codec
compatibility would be a distinct change rather than duplicate
decompression. Player save tampering is out of scope; existing
manifest SHA/owner validation remains. Candidate and new controls
pending fresh GREEN.

### Final exact source runtime/structure GREEN; broad prior-source guard separated (05:35 UTC)

On exact CRC candidate daabd75c3235aaf7d7eba6936371a5fc691152a1
independent SOURCE PASS. Debug client/Integration build347.44s,
zero errors /222 warnings. Manifest21/21 official runner42.806s,
TRX b1e4c985fa4d21059e6406df38d34386670495df9bc2f406e5d94dd0574fefc1.
The reached short advertised-length clip now actual NotLoaded,
declared ZIP CRC mismatch; +1 declared size still exact truncation
and central CRC-only corruption refuses before publication. Old
and new valid cases, byte-format parity with Unicode, invalid
UTF-8, duplicate/claim controls passed.

Actual ordinary writer with 5000 valid nested binary names naturally
emits 4,786,278-byte manifest. Official1/1 PASS runner82.129s,
fixture/save/list/archive-readback/load/restored timestamps
0.521/32.978/33.129/33.496/58.408/58.509s, sampled final
working set392.1MB, cumulative allocation17.216GB not resident or peak.
Exact original archive, restored names/zero-length byte SHA rows,
new generation/absence/no follow-up or journal asserted.
TRX 8ce323ad2a36c29bfe412b1c3a5a064d0dab5d297156188309cbe3eb4d1e868a.
Distinct 8193 original fixture1/1 PASS runner106.011s, manifest
3,253,899 bytes, actual restored74.724s, sampled WS370.4MB.
TRX 9ad1d558d1046b67228d6fba08787aa1d506ebc3c506e774cc1489efb84e47e4.
Original admission5/5 runner29.908s, native names8/8 26.806s, alias
24/24 33.779s. All six official integration categories total60/60.

Unit Debug84.25s zero errors/48 warnings. CRC vectors4/4 runner31.946s,
neighbor7/7 runner48.821s, classic12/12 23.826s, entry25/25
27.807s and epilogue25/25 25.395s. All 133 scoped cases above passed
with exact completed selection, no skip, duplicate or timeout and
owned cleanup; OOM counter2 unchanged.

The additional broad Phase43 source guard failed1/1 at its FIRST
canonical writer overload assertion (line742) before any manifest
assertion. Runner24.302s, TRX
1801bd6d643019a1cafeff91c617d61e21db39a12933b40f53422add71e446c2.
Confirmed exact remote pre-manifest b7e4fd319: FileSystemManager.cs
blob6f2c754b8b461827a15f6b89bff71fd91a42b13c identical to current;
its first WriteFileAtomicBytesAsync internal overload already forwards
to WriteOrdinaryFileAtomicBytesAsync. Original broad test blob
4d978c92378bd43dc4178eef2ca850bd5b2656cd contains same first generic
overload selection and order assertion. The mismatch is pre-existing
and outside this manifest modification. Preserve every broad assertion,
including its manifested-save block factored into shared helper,
and add independent focused source guard invoking that same helper
plus exact CRC, writer stream, full manifest-before-hash and claim
coverage checks. Do not claim broad Phase43 passed; no unrelated
product changes. Focused test pending.

### T007a closure (05:38 UTC)

Test-only focused source guard rebuild65.57s zero errors /48 warnings,
official1/1 PASS48ms, runner24.070s, complete owner cleanup, no
skip/duplicate/timeout. Exact original SHA stream, claim coverage,
manifest parse before payload hash, recursive duplicates, CRC, direct
writer and actual Load partial routing are asserted without relying on
the previously stale unrelated broad overload guard, which retains every
assertion. All134 bounded distinct positive/control checks above pass,
plus one documented separate pre-existing broad source guard FAIL.
Production unchanged since daabd75c; final scope T007a only.
Next T007b actual metadata writer/listing, then all remaining semantic
documents; no whole #1597 completion or main merge/issue closure.
