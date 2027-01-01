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
