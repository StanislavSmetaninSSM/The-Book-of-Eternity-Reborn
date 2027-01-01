# #1597 T008a — soul state after transport integrity (planned)

T007b qualifies player-facing metadata, not actual canonical state
documents. The 8 MiB soul and generic 64/512 MiB eager limits are still
transitional. Before changing them, the reached ZipArchiveEntry.Open
length-clipping defect merits two compact causal tests on the existing
ordinary payload hash reader and buffered canonical reader. Direct
writer archive, actual extra final byte, deliberately shorter central
expanded length while original CRC unchanged, manifest updated to the
visible prefix length/SHA. Independent reader verifies the actual
clipped view and original checksum; ordinary Load must refuse before
mutation. If confirmed add CRC to existing required SHA/read pass,
no duplicate decompression or new file-size policy, no claim against
a jointly reauthored length+CRC. Player tampering not a threat model.
Then a distinct soul stream migration.

## Actual typed Save/Load consumers (SOURCE audit)

* Save AddDirectoryToArchive reads full soul bytes for strict original
  ValidateSoulStateBytes: object and nonempty currentRealm
  case-insensitively, recursive case-insensitive duplicate checks.
  Save also uses whole soul via resource owner callback
  ReadCanonicalStateForSaveAsync; Load ValidateSoulStateEntryAsync
  currently reads under 8MiB limit and owner callback does same eager
  read under generic limit. CanonicalResourceOwnerAuthorityComposer
  parses full objects and recursive Ordinal duplicate rules; its
  AfterlifeResourceOwnerComposer uses exactly currentRealm and
  afterlifeCombatProfile.spiritFocusTier. Preserve original exact case
  for consumers (strict admission may accept other casing but
  consumer may then not find property). Other docs and authority paths
  still use their real owner semantics.
* Detached PrepareDetachedLoadProfile only reads whole soul and
  Shining state when optional mirror object exists. Player mirror
  needs currentRealm, inkFeathers scalar or object.current,
  enlightenment scalar or object.experience/level,
  soulProgression.totalExperience/progressPercent/tier,
  afterlifeCombatProfile.artTiers (standard art keys, original spelling).
  Ordinary refresh repairs same projected mirror; no-op preserves
  exact previous mirror bytes; writes still require captured exact
  before-image and original lease. Do not change actual spiritual
  mechanic. Typed Load StateManager refresh requires soulName,
  soulFormDescription, currentRealm, currentIncarnation,
  inkFeathers scalar/object.current, enlightenment.currentTier.
* Main-menu/browser loaded-state validation and dashboard/terminal
  readers still may materialize soul and other docs. Typed Save/list/
  Load + exact runtime projection is only bounded proof, not all menu/
  next-turn consumers. Identify affected scope and continue staged
  canonical-reader migration rather than treating one path safe.

## Design constraints

Reusable incremental UTF-8 JSON selective projection: validate full
syntax/EOF and decoded recursive property duplication even in skipped
unknown fields, preserve exact casing/types/absence/null/default
behavior and genuine numeric semantics. Do not materialize large
unselected arrays, and do not claim constant RAM for single huge
token. Reuse the manifest-style incremental token/CRC mechanisms
only with exact compatibility; avoid refactoring qualified parser
without focused regression. Captured selected projection is DATA
only. Original Save archive bytes copied via source-owning streaming
read, verified actual length/hash, current lease/original complete
and unchanged identity. Any reuse of projection across same immutable
archive is tied to exact raw bytes digest; after detached staging and
committed generation require current byte proof/lease, do not reuse
stale authority across publication. Preserve ordinary optional
profile BOM/permissive/no-op policy for non-load callers, original
transaction and callback semantics, and all existing canonical
resource/skill authority checks. No soul byte rewrite; only original
detached mirror correction where existing logic calls for it.

## Test-first qualification

Actual genuine writer-produced >8MiB soul object with many small
valid unused records (not a giant declared size or huge one token),
required canonical fields, exact present player mirror data +
inkFeathers/enlightenment/artTiers and matching resource owner
projection, assert exact original raw SHA and restored identity, fresh
typed Load and runtime projection, mirror actual values/original
no-op where applicable. Old 8MiB raw refusal is causal RED (Save
currently eager but can still write; if other failures classify).
Separate small known-positive mirror and malformed/duplicate in
skipped array/invalid realm/trailing JSON controls. Keep source identity,
exact generation/old marker/journal and owner callbacks verified.
Record actual sampled/peak only when measured; heavy tests serial
disk-backed roots. Then check actual menu/next-turn consumers if
possible within this scope. No full #1597 completion until further
eager resource/skill/config/profile/other readers and artificial
aggregate constraints are actually resolved.
