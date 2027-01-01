# #1597 T007b — ordinary save-library metadata (planned)

T007a is the integrity manifest, not player-facing save metadata.
ReadSaveMetadataStreamAsync still loads save_metadata.json into a whole
byte[] plus copy under the transitional 64MiB entry/512MiB aggregate
budget. Writer also serializes metadata to whole string + UTF8 byte[]
before adding its manifested length and SHA. No arbitrary ceiling is
appropriate for a correct save because this metadata is a stream
consumer; its actual semantic fields still need CLR string values for
display. Large description display and entire browser response memory
are separate from typed save-library listing, not claimed qualified by
this task's stream alone.

## Boundaries

- Keep raw structural archive preflight before ZipArchive inventory
  materialization and the same existing authenticated ordinary/original
  open, cancellation, Complete/Abandon and exact owner validation. Only
  admit the actual root metadata member whose reader is migrated;
  preserve exact historical entry lookup and case behavior.
- Use a nonseekable length-verifying ZIP payload read wrapper (sync and
  async, preserve caller cancellation). Count actual bytes against
  advertised length; refuse early EOF, overflow, trailing bytes after the
  declared extent (probe real EOF); zero-length reads do not establish
  end. Caller confirms complete decoded stream end before returning
  typed metadata. Reuse stream-pattern existing ManifestTokenReader or
  extract only a proven shared transport helper if worthwhile without
  touching semantic contract. Use JsonSerializer.DeserializeAsync with
  the original SaveMetadataJsonOptions (case-insensitive, ordinary
  serializer duplicate and unknown behavior; do not silently replace
  this with manifest's strict duplicate policy). Preserve optional BOM,
  all field defaults/types, invalid JSON and missing-entry behavior.
- Stream the writer's SaveMetadata record using original JsonOpts,
  through a hashing/counting output stream so exact emitted length and
  SHA match the subsequent manifest. Add the claim only after successful
  serialization and closing the exact ZIP entry. No extra whole copy;
  no retry or reuse of a partially processed entry. Preserve same
  CreateEntry compression and source/lifecycle/snapshot behavior.
  No fixed size substitutions; serializer may naturally allocate the
  largest actual string. Retain other eager semantic bounds until their
  real consumers are migrated.

## Tests

1. Existing GetAvailableSavesAsync_RejectsOversizedMetadataThroughTrustedBudget
   builds actual valid >64MiB JSON with harmless trailing whitespace and
   asserted old rejection. Change to desired positive causal RED and
   confirm exact size and independent JSON metadata (known fields); use
   actual normal writer archive with metadata rewrite and corresponding
   manifest length/hash updated for typed ordinary Load, independently
   verify true selected archive and exact loaded root metadata bytes.
   Existing old list-only case not mislabeled full valid save. Separate
   malformed metadata, nonexact advertised expanded bytes, BOM, case
   and unknown/duplicate compatibility and ordinary cancellation.
2. Real ordinary writer with large actual description (64MiB+small
   nonzero marker) where viable under measured RAM; Verify actual metadata
   member >64MiB, exact independent SHA in manifest, typed listing
   exact description fields, normal Load/restored metadata SHA, no
   debt/old marker, exact generation/archive. Do not use fake declaration
   or claim browser UI can render huge field. Test old-format byte parity
   on small regular description and Unicode.
3. Existing affected archive/portable alias guards, exact official
   runner categories, one heavy job at a time, disk TMPDIR if needed.
   If environment cannot hold a legitimate very long string, document
   evidence, split and avoid arbitrary product cap. T008 still needs
   soul/resource/skill/profile and loaded-state readers before all
   fixed valid archive limits can be removed.

### Actual causal RED and candidate (2027-01-01 05:45 UTC)

Test-only remote 2809fd4093a0e123bbbf101d38f3b3a1db3e73ae,
Debug Integration build140.00s zero errors/169 warnings. Actual valid
writer archive with metadata JSON padded by physical 64MiB; independent
literal JSON and exact manifest claim length/SHA recomputed, emitted
67,109,206-byte metadata. Current raw/list/typed Load confirms old
expanded-size gate, list0 and NotLoaded; original state marker,
generation, source hash and journal verified. Four independent
serializer compatibility/invalid listing controls PASS, only intended
padded case FAIL. Runner31.611s TRX
28a24efd80a0f6f8014fcd10ca1e6485a2ffc11fe9077c81a97b7335b9a5e9c9.
Separate actual normal writer uses 64Mi+1-char description with final
Cyrillic marker, naturally emits 67,109,174-byte metadata; independent
entry hash/length exact, raw/list/typed Load again exact member cap,
list0/NotLoaded and retained original. Runner30.265s TRX
70713b853a83d041ebe4b6185e1f98aa0a6eb4dc364de19412840a85a2ebbbba.
Observed sampled WS664.7MB (not peak), no new OOM2; disk-backed owned
TMPDIR, no skip/timeout/duplicate, cleanup complete both. Source review
bounded PASS. Actual huge description semantic output mandatory to
return typed metadata; browser rendering not claimed.

New candidate directly serializes original metadata DTO/options
through per-entry counting+SHA stream, recording manifest claim only
after successful exact ZIP entry close. Read path uses unchanged
raw preflight and archive owner, async original metadata serializer
with same options through a nonseekable stream bounded by real
advertised extent plus CRC before completed return, actual EOF probe,
cancellation propagation and caller-owned input. Only exact root
metadata name (matching existing ZipArchive.GetEntry behavior)
joins the qualified streamed class, not aliases or other semantic
documents. No new cap/authority/cache or duplicate decompression.
Retain original plain serializer duplicate behavior, not manifest
StrictJsonAuthority. Old list-only valid >64MiB assertion now
desired accepted with exact metadata/name/path; original actual
invalid controls retain refusal, unknown/unresolved metadata aliases
remain under generic temporary budget. Added tiny exact former
serializer parity, actual short/long central and CRC-only corruption
listing refusals and old temporary-sharing listing consumer. Source
review and fresh GREEN pending.

### T007b verified bounded GREEN (2027-01-01 06:00 UTC)

Exact product 1175b3d5b51906a4a403781161953c4b3c060334,
independent SOURCE PASS. Debug production/Integration build301.11s
zero errors/222 warnings. Actual padded admission10/10 official
runner38.744s, TRX
7ed1636e568450652e05753992eae379ac22bcf8dd3c0b49a9025fdfc0158830.
The actual 67,109,206-byte padded metadata is raw accepted/list1/
Committed; list1.198s, load4.634s, restored4.738s, sampled final WS
269.5MB. Exact semantic fields, old serializer format with Unicode,
ordinary last-duplicate/unknown/BOM behavior, wrong types/trailing/
malformed and actual CRC/length corruptions, original sharing wait
all verified in scoped category.

Actual ordinary writer naturally emits 67,109,175-byte metadata
from genuine 64Mi+1-character description. Raw admitted, list1 exact
full description, typed Load Committed, original source, metadata
SHA/length and restored bytes, new generation, old marker absent,
no journal/follow-up/block. Official1/1 runner31.723s, TRX
a09e8b181c79eeb45a98f57d0345dccb5898fc3cd323f4f93b718959487d1a21.
Actual list2.367s, Load5.765s, restored5.919s from fixture readback;
sampled final WS801.1MB (not peak; typed output includes huge string).
No browser enormous field rendering or constant RAM claim. The
previous RED sampled memory did not perform actual load, so not
a directly comparable memory-speedup baseline.

Other official categories: manifest21/21 runner34.536s, original
admission5/5 25.394s, native names8/8 27.728s, alias24/24 35.525s.
Unit build85.27s 0 errors/48 warnings; neighbor7/7 53.969s
(includes updated former metadata listing control), classic12/12
25.314s, CRC4/4 24.196s, focused manifest src1/1 25.367s.
Total 93 scoped passed, each complete selection, no skip/TIMEOUT/
duplicates or incomplete runner-owned cleanup. OOM2 unchanged,
disk-backed private test roots, source reviewed independently.
Exact story and other semantic limits were not modified. T007a/b
qualified in their actual archive/typed Load paths; T008a additional
transport CRC causal controls and soul consumers planned separately.
No whole #1597 completion, main merge, issue closure, hosted CI or
raw diagnostic upload.
