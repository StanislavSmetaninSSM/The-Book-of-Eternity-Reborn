# #1597 next structural ZIP64 block (planned; not implemented)

Parent scope: [spec.md](spec.md), [plan.md](plan.md). Current A.1 fixed
metadata quotas, exact central directory framing; A.2 actual ordinary
many-member test active. Run this separate block only after the current
bounded owner is settled. No physical 4 GiB or full Load claim from these
tests.

Primary references: PKWARE APPNOTE
https://pkware.cachefly.net/webdocs/casestudies/APPNOTE.TXT sections
4.3.12–16 and 4.5.3; .NET 8 writer
https://raw.githubusercontent.com/dotnet/runtime/v8.0.0/src/libraries/System.IO.Compression/src/System/IO/Compression/ZipArchive.cs
and .NET 10 writer
https://raw.githubusercontent.com/dotnet/runtime/v10.0.0/src/libraries/System.IO.Compression/src/System/IO/Compression/ZipArchive.cs .
Both writers select ZIP64 epilogue at entry count >=65,535, not only >;
the entry ZIP64 representation depends separately on individual sizes /
offsets. Thus separate real-writer count controls from entry metadata,
do not fake a large physical file or assume counts prove entries.

## Z1: actual writer epilogue and exact structure

- Test real .NET ZipArchive low-payload writer fixtures at 65,534 /
  65,535 / 65,536 distinct valid short names. Assert actual classic
  record/sentinels and ZIP64 locator emitted, independently open real
  ZipArchive and verify count/names, then production raw preflight accepts
  with exact original stream position. These few-MiB archives exercise
  actual format, not full world save or physical 4 GiB.
- Avoid repeating the 65k-entry build in every malformed case. Make one
  compact explicitly structural fixture from an actual small ordinary
  ZipArchive, copy central offsets/sizes, add correctly framed ZIP64
  EOCD (fixed prefix12 + declared44 minimum) and locator (20), then
  matching classic sentinels. Confirm independently readable ZipArchive
  and unchanged payload, then mutate one exact structural property:
  absent/wrong locator, out-of-stream record offset, too-short or
  unrepresentable record span, disk/count mismatch, inconsistent
  non-saturated classic fields, wrong central range or count, invalid
  residual framing. Keep separate positive/negative fixture semantics.
- Parse from the already validated classic EOCD location. Required
  locator immediately before classic end, its referenced distinct
  ZIP64 EOCD record fits exactly before locator (including declared
  extensible data, without giant buffer). Single disk only; checked
  signed stream position/length, no integer wrap or trust in declared
  count before minimum record-size/file-span checks. Where classic
  values are non-saturated and extended record is present, require
  coherent values. If the classic values require extended data,
  missing locator is invalid for current supported writer format.
  Use extended central-directory boundary before ZIP64 EOCD (not
  classic EOF); preserve exact signature/framing controls and original
  stream position.
- Recognize an optional locator on an ordinary classic record only
  if the framing lies outside the actual declared central-directory
  range; don't misinterpret an arbitrary signature inside central
  metadata as an epilogue. For actual non-saturated classic values and
  required ZIP64 representation per-entry, ordinary epilogue remains
  valid. No arbitrary record-count cap or allocate from unvalidated count.
- Use actual entry offsets with checked representability and require
  local file header minimum within pre-central-directory range; verify
  advertised compressed data can fit within actual local/data bounds.
  Preserve existing later ZipArchive open/length/hash/path verification
  as separate current evidence; do not duplicate full decompression.

## Z2: independent per-entry ZIP64 extra field

A highly compressible huge entry may require ZIP64 size fields while its
archive remains under 4 GiB and count <65,535. Add actual reader-accepted
small structural fixtures: ordinary EOCD with a central ZIP64 0x0001
extra representation of known small size/offset; size-only, both size
fields, offset-only, independently of archive-level ZIP64. Writer-generated
directory epilogue tests cannot establish these. Use actual small payload
readback through ZipArchive (not fabricated physical large lengths).
Check TLV lengths within declared extra extent and required values in
conditional order (expanded size, compressed size, local header offset,
disk start only when corresponding classic field saturated). Require each
needed field/representation exactly once; reject truncation, duplicate
conflicting required data, unrepresentable values, wrong order/incoherent
range, unsupported nonzero disk, actual out-of-file offset. Skip supported
non-ZIP64 extras with framing intact. Preserve per-member expanded-byte
transitional guard for semantic inputs until separately removed; do not
reject the valid encoding simply because it is ZIP64.

Use narrow separate raw preflight test category, then affected original
metadata/table/entry tests. No user-facing speed or bounded total RAM
claim from metadata: platform ZipArchive materializes O(actual entries),
while raw preflight must not retain duplicate inventory, preallocate
arbitrary count or read entire file. Keep any physical >4 GiB actual
payload test for separate resource-measured work; truthful if not feasible.

### Z1 test-only RED scaffold (2027-01-01)

Dedicated `SaveArchiveZip64PreflightTests` and
`save-archive-zip64-epilogue-structural` unit category: three actual writer
count-boundary cases, two compact independently reader-accepted valid
epilogues (0/4 bytes extensible sector), fourteen mutated single-disk,
locator/record-length/offset/count/classic coherence/range cases.
Platform-reader byte readback is separate from production raw preflight.
No product change; build/run pending. No per-entry ZIP64 central extra
coverage in this block. Older classic structural and real many-file
Save/list/Load evidence remains unchanged.
Independent SOURCE review flagged that the original four-byte extensible
sector was merely reader-tolerated, not well-framed. Before the RED run,
corrected the valid extended case to a ten-byte block with six-byte
header and four opaque bytes, per APPNOTE 4.3.14.3–4. Added three
structural negatives for short extension header and body over/under-run.
Preserve framed unknown extension data without interpreting it as
authority, skip by checked declared extent; do not allocate based on
its length. The original test-only build succeeded but did not execute
before this precision correction. Final RED fixture 22 cases (three
writer counts, two compact valid epilogues, seventeen malformed).

### Z1 actual RED and candidate (2027-01-01 04:09 UTC)

Official unchanged-production 22/22 executed, 4 exact causal failures
(two real writer 65535/65536 and two independent reader-valid compact
epilogues with 0/10 extension bytes) report the old blanket ZIP64 refusal.
Classic 65534 and all seventeen malformed controls passed.
Runner 28.9547562s, no skip/timeout/duplicate, owned cleanup complete.
Debug test build 68.41s, zero errors, 48 warnings.

New candidate moves the classic/ZIP64 central-directory envelope into a
separate source partial. It preserves the supported single-disk policy,
normal classic metadata and stream position. Where the classic fields
require ZIP64, an actual matching locator is mandatory; if not required,
only look for an optional locator outside the declared classic directory
so incidental signature bytes inside it cannot change routing. Reuse
the already-read EOF tail for locator bytes where available. Validate
unsigned field representability, actual record offset and exact declared
body span up to locator by subtraction, disk and count coherence across
classic/extended metadata, and each correctly framed opaque extensible
block with bounded fixed header (no allocation from claimed body size).
Central-directory range and minimum record-width count are bounded by
the actual end-record position; use long count and remaining-range
arithmetic without overflow or arbitrary quotas. Existing raw per-entry,
optional central signature, exact length/position, transitional byte,
manifest, and later semantic/owner gates retain their roles. Entry
ZIP64 central extra-field handling remains a distinct Z2 RED/GREEN;
this candidate intentionally does not remove that remaining entry
sentinel refusal. Build and GREEN pending, no physical 4 GiB claim.

### Z1 base GREEN and next combined test-only build (04:15 UTC)

Official Z1 22/22 PASS (2s test execution, 25.9317044s runner) and original
classic inventory structural category 12/12 PASS (936ms execution,
24.8473108s runner). No skip, duplicate or timeout; owned cleanup complete.
Owning Debug client/Unit build245.37s, 101 warnings, zero errors. Independent
SOURCE review bounded PASS. The real 65534/65535/65536 writer counts and
independent reader controls pass; unsupported entry-level ZIP64 is not
qualified by this. No physical 4 GiB or gameplay claim.

Before the next product change, add the three independently meaningful Z1
routing positives from source review in the same next test-only unit build:
coherent optional locator with all classic fields ordinary, incidental locator
signature *inside* a correctly framed classic central signature payload,
actual 65535-byte comment moving the required locator outside the EOF tail.
Final Z1 planned 25 cases, no product change needed if these green.

Z2 separate SaveArchiveZip64EntryPreflightTests real tiny writer stream
with independent ordinary EOCD; compact central-only conditional 0x0001
fields using actual writer sizes/offset and byte readback, positive masks
including expanded-only, compressed-only, both, offset, disk, mixed fields,
unknown framed extras before/after, ordinary unknown-only. Thirteen
malformed cases: missing/truncated/overrun/duplicate/unexpected data,
nonzero disk, nonrepresentable size and impossible local offset/compressed
range, and classic invalid metadata. Actual independent ZipArchive reader
acceptance required for each positive before causal RED on product raw
preflight. No fake size measurement or whole archive buffering claim.
Build and run pending; no Z2 production change.

### Z1 final routing GREEN; Z2 causal distinction

Final Z1 25/25 PASS including coherent optional, incidental signature
inside declared directory and maximum comment outside tail; runner
27.7588021s, no skips/timeout/duplicates, owned cleanup complete.

First Z2 unchanged-production run 21 cases, 11 PASS / 10 FAIL. Six
independent reader-accepted sentinel layouts fail the old raw rejection;
three classic malformed/no-required-field/local-range cases were wrongly
accepted. The disk-only sentinel positive failed earlier at the actual
.NET ZipArchiveEntry.Open (Split or spanned archives are not supported).
This is distinct from raw structural admission: combined size/offset/disk
does open; .NET current reader does not handle the isolated disk sentinel
even with valid extension disk zero. Correct the test oracle before
product changes to retain the explicit actual reader limitation and
separately require valid raw single-disk structure. No claim of readable
ordinary Load for this layout. Rebuild/causal RED again before Z2 code.

### Z2 corrected causal RED and candidate (04:21 UTC)

Corrected test-only WIP deb0390c49b74fdb8c358a55f06b3a942920a0b5.
Official entry category 21 cases executed, 10 causal FAIL / 11 PASS,
runner 23.5650636s, complete owned cleanup, no skip/timeout/duplicate.
Six independently reader-readable ZIP64 central conditional layouts and
one valid raw disk-only layout reach the old blanket entry refusal. The
latter has an independently asserted current .NET reader limitation, not a
readable-save claim (ordinary current writer uses single-disk zero). Three
classic malformed entries were not refused. Corrected Debug unit build
65.90s, zero errors/48 warnings.

New product candidate uses one pass over each actual declared central extra
field; fixed 4-byte TLV header and fixed maximum 28-byte ZIP64 conditional
field buffer (format width, not an archive/data quota). Only one 0x0001
record with precisely the required saturated classic fields in APPNOTE
order is accepted; unknown framed extras are skipped, missing/surplus/
duplicate/truncated fields or nonzero resolved disk/unrepresentable
size fail. Use the actual resolved long expanded/compressed lengths and
local offset. Validate minimum local record extent before seeking and
verify actual small local header signature + name/extra widths and
compressed extent before the central directory. Reuse already read
immutable EOF tail bytes if the complete header lies there; otherwise
one fixed small seek/read and restore the central cursor. No second
decompression or declared-size allocation; data descriptor/local sizes
are not incorrectly equated to central sizes. Preserve existing full
payload hash/length and semantic checks, transitional byte budget, exact
central framing and original stream position.
Candidate build/GREEN pending. No actual physical >4 GiB or arbitrary byte
limit removal claimed; current .NET disk-only layout limitation remains explicit.

### Z2 GREEN and local-header controls (2027-01-01 04:29 UTC)

Exact candidate client+Unit Debug build 214.59s, zero errors,
101 warnings. Official Z2 21/21, Z1 25/25, classic original inventory
12/12 PASS (runner26.316/28.907/22.122s). Independent SOURCE review
accepted bounded candidate. Added four source-review controls without
changing production: actual nonseekable ZipArchive writer's data
descriptor preserves bytes and passes raw preflight; corrupt local
signature, variable header metadata overrun, and a compressed range
that fits the coarse bound but overruns after actual metadata are
refused with the original cursor preserved. Final Z2 25/25, official
runner24.542s, test453ms; test-only rebuild66.17s zero errors,
48 warnings. All five invocations (including unchanged Z1 controls
from previous checkpoint) retain separate scope; this block's four
GREEN invocations had no skip, timeout, duplication, or incomplete
runner cleanup. No physical >4 GiB or full ordinary Load claim from
ZIP64 structure alone. Ordinary affected integration and genuine
many-member Save/list/Load are next on the new production preflight.

### Z1/Z2 bounded integration follow-through (2027-01-01 04:35 UTC)

On the exact candidate source independently reviewed and saved at
a60cf6082d506d8a0a8c05166c6ed542bf3fa959, Debug integration build
158.50s, 169 warnings, zero errors. Official original admission 5/5
(runner34.448s), inventory neighbor controls 7/7 (46.815s), ordinary
many-member 1/1 (96.702s) pass with no skips, timeout, duplicate IDs,
or incomplete owner cleanup. Actual Save/list/Load with 8193 additional
files and cumulative names >2MiB restores exact names, lengths,
manifest/archive identity and clean new generation. Fixture/save/list/
readback/load/restored elapsed 0.318/45.258/45.346/45.646/73.854/
74.056 seconds from test start, versus prior 0.333/51.618/51.687/
51.861/83.539/83.695 seconds on the pre-ZIP64 checkpoint (separate
runs, not a causal speedup claim). Sampled final working set377.5MB;
cumulative allocation21.58GB is not resident RAM. OOM counter2 unchanged.
Result TRX fd13b7e6f4d18fbf28e81663acfb2a0b8d8b5e31d2d73742ad1e735352896e5a.
Final distinct structural 62/62 and integration 13/13. This qualifies
T004 structural compatibility, not large semantic documents, physical
>4GiB, or full live gameplay. No main merge or issue closure.
