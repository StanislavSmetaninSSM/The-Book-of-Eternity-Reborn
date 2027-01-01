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
