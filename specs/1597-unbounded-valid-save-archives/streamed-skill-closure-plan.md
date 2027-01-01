# #1597 T008c candidate next: current player skill closure archive readers

T008b target actual 96,545,346-byte resource history Save/list/typed Load
PASS, final compatibility still active. Work on next slice only after
that serial run resolves and is recorded. No game skill mechanics change.

## Actual archive consumer audit

SaveLoadService.Skills.cs validates current two canonical player roots:
skills_active.json and skill_mastery.json, read full UTF-16 strings
before archive Save and after archive original admission. The real
ValidationService.CanonicalSkillMastery.cs current closure builds exact
skillName set (trim nonempty names), then existing two mastery
validators. This is not the full active skill object validator or
accepted-turn skill progression. Existing root parsing permits missing
optional roots, requires present valid JSON object, reads exact
last-occurrence property names via JsonElement.TryGetProperty; unknown
root properties are ignored after whole JSON syntax validation.
Active required array rows require object and nonempty skillName; only
skillName can affect this admitted closure. Mastery core
ValidationService.PlayerAndInventory.cs:4309–4410 checks exact row
duplicates, skillName, integers newMasteryLevel,
newCurrentMasteryProgress, newMasteryProgressNeeded, bool
masteryLeveledUp, range and existing name. Separate
SkillReferenceIdentity:105–145 reclassifies exact/confusable
references and retains exact raw skillName and indexed diagnostic
paths. ExactSkillStateRows.Record uses skillName only. Preserve these
algorithms and diagnostics unchanged; no case folding, no accidental
duplicate/root behavior changes. Rows' extra fields do not affect this
closure but may affect separate full gameplay validators, which are
not replaced by these selected data reads.

## Design

Reuse verified bounded-at-one-row reader only after T008b complete;
either parameterize path label or extract generic helper with same
resource history behavior and focused parity regression. Scan all
strict UTF8/JSON syntax and actual bytes, original SHA/length/CRC and
exposed EOF. For ignored whole root properties consume tokens across
chunks rather than materialize unknown arrays. For selected array
read each actual complete row DOM (or selective token walker for
long ignored strings if required by evidence), then retain only
exact fields seen by existing closure; preserve actual value/type
missing/present null/numeric lexical values and last exact property
semantics. Nonobject row/root and wrong array shape remain exact
shape findings; missing roots remain permitted only per existing
closure. Duplicate root same property should not impose new semantic
restriction if old JsonDocument consulted final occurrence; reset
specific projected array per last occurrence, validate all raw JSON.
No invented new file/row/count cap. Preserve raw full file bytes,
not projected replacement. Use one original lease for Save and join
actual archived member SHA/length for each present source, including
optional roots (absent preserved). Typed archive read exact member
with CRC and source fingerprint; selected projection DATA joined to
fresh detached fixed canonical files; retain exact captured images
for existing publication/revalidation, no stale authority.
Original recorder/rollback Save fallback and ordinary non-load
accepted-turn validation remain untouched for initial bounded slice.
Full active profile validators, QTE scope and actor mechanics are not
part of the selected closure.

## Causal tests

Existing MortalCanonicalSkillMasteryTests tests exact/confusable
names, missing roots, malformed, duplicates and range values; parity
with small streaming closure and large ignored fields. Use actual
PortableSaveFixture.Seed (pristine canonical resource roots and Mortal soul,
not a fully materialized MortalLiveSeedBuilder world) and existing validated Active Skill
Object shape (see FileSystemExample/validator_fixtures/
skill_mastery_semantics/fixed/skills_active.json and
MortalSkillProfileContract.ValidateActiveSkillObject). Domain
EffectRollSkillScopeAuthority.MaxSkillsPerTarget128 is not an archive
byte limit; do not create tens of thousands of active skills then
assert playable mechanics. To qualify physical >64MiB skill closure,
use bounded number of complete legal skills with large valid
narrative description strings. Clearly describe fixture as valid
boundary stress, not naturally acquired or played. Match actual
mastery references, exact canonical skill/state/manifest/source
hash and restored bytes, old raw/list/typed NotLoaded before
mutation, then actual GREEN. Include exact/confusable invalid large
fixture (no whole replay required) and stage selected/ignored
content drift refusal normal optional and manifestless controls if
appropriate. Existing core skill mastery validation must not be
weakened or duplicated. Small normal Save/list/typed Load first,
large only if actual causal fixture valid. No full gameplay claim.

## Remaining scope and ordinary UI

Resource definitions/state domain MaxDefinitions256/MaxLiveEntries20000
are mechanics/schema constraints, not archive bytes; preserve them
unless owner specifically changes those mechanics. Further exact
resource owner roots, config, profile and runtime summary paths still
need reader audit; generic 64/512MiB gates are transitional. Also
console LoadSelectedSaveAndRebindRuntimeAsync commits and then
RebindRuntimeAfterSessionReplacementAsync / PrepareLoadedConsoleContinuationAsync
re-read general state and full canonical validation, and browser
LoadSaveCoreAsync/BuildSessionSummaryAsync re-read general state.
Current typed archive tests prove storage+first typed loaded projection,
not full playable UI. General StateManager and full resource validator
still eager; qualify ordinary current local read/loaded canonical
scope separately, with actual existing combined Mortal birth Load
continuation or real browser fixture and explicit resident memory
evidence. Avoid disabling validators or skipping state health.

## 2027-01-01 — bounded target outcome, compatibility still running

Production checkpoint `5078963b42f50d58166eadc87529a2360639a443`:
read the selected existing closure using the shared canonical row reader,
strict UTF-8 and complete source JSON syntax. Retain exact fields, raw
source CRC/SHA-256/length, optional-source presence, allowed unique
Linux case alias with its actual spelling and current lease, and exact
detached stage images; existing accepted-turn and original recorder paths
keep their prior authorities. Independent source and alias reviews passed.
No cache of authority; only source projection DATA within the existing
operation. Complete original and fresh stage byte verification remain
necessary, not redundant semantic re-parses.

Causal baseline `bc7babe8a1fdb50f3162568147816aeb1c5aca49`: actual
small Save/list/typed Load passed. Actual schema-valid 64-skill active
file (70,427,532 bytes) saved with exact mastery, but preflight and
typed Load rejected its former expanded-size budget, list was empty,
old live generation/state/source remained unchanged. This baseline
was captured before the cloud environment reset; compact findings and
TRX identity `e960bbd8fa7733bff2478387ca5ab483f837206936f2b52c06f0c428f69e6064`
are retained, not the raw diagnostic file.

Exact new source restored from Git and fresh Linux builds completed.
Qualification at WIP `dfd340e162eeb3bb57f8178d50094e6c856dcbde`,
same production as above:

- Parser parity, strict UTF-8, malformed shape and raw source fingerprint:
  29/29 PASS (runner 26.716 s; TRX SHA-256
  `8038427671f0890bbafbe2741720aa59adc57d7a5b1c5db807cd0a8b6456e937`).
- Actual small Save/list/typed Load, four coherent stage mutation refusals
  (both active and mastery, manifested and manifestless), valid unique
  alias and inconsistent alias refusal: 7/7 PASS (runner 40.749 s; TRX
  `ad60b256f2541f766db5c1a14529edabfdee7325f7e8e9ceff5b4f57884300ab`).
- Actual same 70,427,532-byte active file with 64 legal complete skills
  and matching mastery: 1/1 PASS (runner 45.903 s; TRX
  `52241c22c3bc1a3e9c3c3db911bca1478d50401cc9089ff7b77563bff29eba6b`).
  Raw preflight accepted, one listed archive, typed Load committed,
  original archive/manifest and restored file hashes and lengths matched,
  independent existing closure remained valid. Source and active live
  state were checked separately. Sample cumulative elapsed: fixture
  5.664 s, Save 7.874 s, Load 14.294 s, restored 14.407 s, independent
  closure readback 14.644 s. Process working set sampled after Save
  930,521,088 bytes and after Load 1,373,491,200 bytes, not peak or a
  constant memory/speedup claim. No skip, duplicate, timeout or incomplete
  owned cleanup in these three categories. OOM kill counter stayed zero
  in the new environment.

Two older accepted-refresh regression runs each had nine integration
passes and four failures before the skill assertion: first legacy
string hash versus current exact bytes, then missing signed Mortal
realm and living-world source. Test-only corrections preserve the
existing assertions and original authorities, using actual backup bytes
and a genuine current clock/schedule/control plus closed original
observation set. The five older Save/Load checks passed in those runs;
the older complete category and affected reader/resource controls are
still being rerun. No whole-issue or ordinary playable continuation
claim. Large mastery physical boundary remains untested; this test
contains 64 exact mastery rows with the large active file, not naturally
played or acquired skills.

### Final compatibility result (same product and fixture source)

All 369 scoped executions passed: selected parser 29, target 7+1,
canonical skill closure 32, shared resource history parser 10,
resources-state 254, actual small resource history/stage 3, actual
large resource history 1, portable original admission 5, alias
admission 24, original ZIP payload CRC 3. All category runners
completed their planned membership, with no skips, duplicate IDs,
timeouts or incomplete owned cleanup. The canonical lifecycle category
now passed 13 integration + 19 unit after the test-only original-source
correction (runner 73.960 s), including the four previously stale tests.
It does not establish general runtime or QTE behavior.

The real 96,545,346-byte / 75,004-row resource history passed again
on the shared renamed reader (runner 96.680 s; TRX SHA-256
`d1956fbd9ee84d7f71fa788db2fdfb199fde1badc0572fa1b392c0a7375e5491`).
Raw admission accepted, one listed archive, typed Load committed,
same original/restore hashes and replay. Sampled elapsed Load
58.802 s and working set 768,405,504 bytes; measurements are not
a comparative speed claim. OOM kill counter in the recovered cloud
remained zero; actual free workspace disk at final check 15 GiB.
The direct skill target and affected existing categories are qualified
for this bounded slice. Generic semantic and aggregate limits remain.
