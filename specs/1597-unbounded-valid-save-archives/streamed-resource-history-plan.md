# #1597 T008b — unbounded typed canonical resource history

After T008a qualification, resource history is a distinct real growing
semantic document. Do not simply classify it as passive. Old eager
64 MiB per-entry and 512 MiB aggregate still block it.

## Actual consumers and invariants

`ResourceHistoryState.ParseCanonical(string,...)` :180–291 materializes
a complete UTF-16 string and JsonDocument. Whole root is exactly closed
schemaVersion/entries with Ordinal (case-sensitive) recursive decoded
duplicate rules. Every transition is parsed by existing ParseTransition
then existing ValidateTransitions (unique exact/confusable transition,
operation, receipt, coordinate, replay and execution-slot identities,
operation-specific arithmetic and coordinate chains), constructor sorts,
retains frozen indexes and canonical semantic Fingerprint. Retain all
rows. This is not a selective projection or constant-memory guarantee.
Fingerprint is already streaming ordered semantic builder, not string
serialization. Existing serializer WriteTransition canonical order and
number/body semantics must remain exact.

SaveLoadService ordinary Save admission currently reads full history
string after definitions/state, constructs existing state/history and
composes owner authority plus agreement. Save writer streams underlying
original bytes later; use current lease and verify copied original SHA/
length against the parsed history source (as soul). Original recorder
/rollback Save unchanged. Archive admission reads full buffered history,
CRC and exact content; replace only qualified canonical history read
with row stream and retain exact typed object for existing owner/state
agreement. Validate source archive SHA/CRC/length, match fresh staged
image and retain that exact capture plus existing candidate revalidation
(always, no optional profile exception). No extra decode unless required
for fresh authority. No generic path size changes or gameplay changes.

Committed typed Load StateManager.LoadMortalPlayerResourceProjectionAsync
currently reads all three roots as strings and ResourceProjectionService
reparses them, then validates state agreement and projects ordinary UI
rows. Add loaded-specific fresh ordinary lease history stream and typed
projection overload; keep normal general refresh and original recorder
behavior unless separately qualified. Existing ProjectParsed + agreement,
visibility, operations and recent delta remain identical; don't reuse an
old archive authority across publication. Recent delta scans each visible
coordinate; measure actual work before changing; if needed derive exact
last visible change map per immutable operation under same comparer,
not a cross-session cache. This slice does not qualify all general
gameplay resource readers or hot turns.

## Causal qualification first

Use existing genuine MortalLiveSeedBuilder.PrepareAsync with reviewed
test example and actual BuildMortalPlayer resources and persisted owner
authority. Append a natural chain of 75,001 legal alternating energy
spend/gain mutations of 1, one distinct turn, transition, operation,
event and source id per row; keep original capacity binding and
before/after continuity; choose odd count (last spend, visible delta -1).
Update only energy chronology/current in typed ResourceStateLedger;
validate existing ResourceHistoryState.CreateValidated and full
ValidateStateAgreement plus exact canonical owner authority. Use existing
canonical serializer for baseline fixture, avoid parallel graph/repeated
Append O(n²); later stream writer overload if needed and prove exact
canonical bytes. Check actual physical history >64MiB (no giant padding/
declared-only or fake mechanic); small independent real writer fixture
first. No claim 75k actual played turns, only coherent long typed history.

Normal Save/List/typed Load exact actual archive entry/manifest SHA and
length, source identity; older 64MiB descriptor/typed rejection expected
before any live mutation. On GREEN prove cold typed runtime energy row,
recent delta, existing ledger bytes/owner/history exact, replay probes
first/middle/last independently on existing typed data; confirm retained
other health/poise. Exact old generation/live marker and journal on
refusal, current new generation and no debt on success. Record actual
size, elapsed and sampled WS, memory/OOM/disk. One heavy process only.
Keep ordinary malformed/duplicate/replay/continuity and unknown owner
controls; cheap unit parity of stream vs existing string parser,
including root ordering, BOM, malformed rows across token boundaries
and exact semantic fingerprint. No arbitrary new cap, no all-runtime
claim. Use only measured reductions; no compare failed timing to success.

Implementation design: streaming row envelope may use a common bounded
reader after separate focused verification; do not disturb qualified
manifest/soul code without tests. Use per-row JsonDocument and same
ParseTransition/FindDuplicateProperties logic, then existing validations.
Preserve root semantic errors and exact Ordinal property identity,
schema integer, entries array, strict full syntax/EOF, strict UTF-8
and original raw SHA/length. Row can exceed normal buffer, grow only by
actual required bytes, no claimed size allocation or arbitrary byte cap.
EOF/CRC through ZipEntryExactReadStream, trusted ordinary read
Complete/Abandon for Save/loaded runtime. Existing typed indexes scale
with actual transition count; later disk-backed design only if measured
need, no claim all 1GiB resource histories fit RAM.

Implementation refinement for later review: consider a bounded
incremental envelope reader using Utf8JsonReader state and
JsonDocument.TryParseValue(ref reader, out doc) for each complete
array element. On incomplete value do not advance the committed reader
state/offset; compact/grow from actual retained row bytes, then retry.
Once complete, dispose row DOM immediately after existing typed parse.
Keep raw JSON number/spelling and existing parser diagnostics without
round-tripping numeric values through floating point. Strict UTF-8
validation of all bytes (incremental Decoder with bounded character
scratch) preserves current original UTF8Encoding throw-on-invalid
semantics even for portions not semantically decoded. The raw fingerprint
and complete length/EOF/CRC are updated while reading, no oversized
length-driven allocation. No immediate refactor of the already qualified
soul/manifest readers; if shared utility extraction is later justified,
prove original behavior first. Resource history root schema is Ordinal
case sensitive (unlike soul/manifest case-insensitive). For invalid
input preserve closed-field/duplicate and existing domain issue codes
where applicable; malformed source may fail early but never publish.

Call-site shape: refactor only SaveLoadService.ValidateResourceDocumentsAsync
private interface from eager history JSON to a history-reader callback
receiving the single already parsed definitions catalog; state and owner
validation still exact and unchanged. For ordinary Save callback parse
leased original history stream, keep raw fingerprint as immutable DATA
and require actual archived member match (never merely check parser's own
copy). Legacy original/rollback callback retains existing string reader.
Archive callback uses actual ZipEntryExactReadStream + CRC; return bounded
raw history length/SHA alongside soul projection from ValidateArchiveStructureAsync
after both original checks; do not carry the entire typed history across
detached publication. During typed Load stage capture mandatory history
image and compare original hash, retain exact image with candidate
revalidation and copy authority; no optional mirror condition. For
StateManager loaded path parse fresh leased history with exact definitions
used by same projection and maintain ResourceProjectionService's full
ValidateStateAgreement and ProjectParsed; no repeated definition read
or stale history reused after commit. General refresh remains unchanged
until subsequently qualified. Measure actual memory behavior; avoid
double decode unless needed for actual identity/authority checks.

Initial test-only compile at 06:57 UTC found two C# scope-local name
collisions (history and row, CS0136). Rename archive-local variables
only, preserving every fixture/assertion and production source.

Small initial runtime baseline on df31ef4a reached actual Save/list/Load
Committed of 7,351 bytes and exact state/definitions/history, but failed
test line113 comparing live authority raw SHA to the already deliberately
recomposed archive authority. Existing Save excludes the old authority
member and serializes reconstructed semantic authority as canonical UTF-8,
unlike fs's BOM-bearing ordinary writer. Match semantic live authority
to actual archive document plus manifest exact raw SHA/length, then
require restored raw SHA equal the archive. Keep original live bytes
check on refusal. No product change; small test must pass before large.

### Exact test-only RED and bounded candidate, 2027-01-01 07:06 UTC

50a780bbda8dd5be4a7323a1402dc639319f7520, tree
199966680de6f3137c382126956f4efa318e6f48, integration build154.17s
0 errors/169 warnings. Small actual producer PASS1/1, 7,351 bytes/6
rows, raw accepted and listed, Committed, exact restored bytes,
energy runtime rows and actual replay exact/conflict. Runner32.845s,
TRX a2d845926adb24ff035da2217b64f3b24fb374e15976d3d99c67469f7c78c43c.
Large actual coherent 75,004 rows, 96,545,346 bytes, normal Save
produced exact original history/manifest and semantic recomposed owner.
Old raw and typed admission refused specific trusted expanded-size
budget, listing empty, NotLoaded preserves source and prior generation,
state/owner/live marker; no journal. Expected FAIL1/1 runner47.372s,
TRX c90b780ae476b5193f836a83be36d133af641e1f70beb0bd23e800762cf4ac65.
Sampled fixture8546ms/970.0MB, saved20162ms/1063.5MB,
refused Load22962ms/1787.9MB, not peak or comparable successful Load.
No skips, duplicates, timeouts, incomplete cleanup, OOM2 unchanged.

Candidate follows plan: per-real-row parse with previous domain
validators, immutable typed indexes complete, raw source/ZIP CRC
and stage hash mandatory, new loaded-specific fresh lease typed UI
projection. Explicit parser and two coherent stage drift controls
(manifested/legacy) supplement original small and large assertions.
Old original recorder route remains. No arbitrary new threshold or
constant-memory claim; remaining generic semantic budgets open.

### T008b final bounded GREEN (2027-01-01)

Exact source 055d71845117f77085b2ea137a41b98071a9461b, tree
0eb2cd17ce69ab678ef4cd47e25d9f7bd49c4708, independent actual
SOURCE PASS. Integration Debug build284.54s 0 errors/222 warnings.
Three target cases PASS (small ordinary closure and two coherent
detached original-history drift cases, manifested/manifestless,
both NotLoaded prepared=0, exact original generation/state/authority,
archive/source and owned cleanup). Runner39.269s, TRX SHA256
8a18a9ecc8e7b3b2b41dc94f90ea77df1fea0c5ee1c6e6f7ac839bfd669666f4.
Actual 96,545,346-byte 75,004 row natural typed fixture (75,001
synthetic coherent spend/gain transitions, not played turns) PASS1/1
actual ordinary writer, raw accepted, listed1, typed Load Committed
no blocker/followup, exact state/history/definitions and archived
owner payload plus fresh resource row and independent exact/conflict
replay. Runner78.748s TRX SHA256
79a852c1eb882269b34081459c066018d6709606e19d0313ad5421fb5af693b2.
Sampled fixture9860ms/971.5MB, saved20170ms/995.9MB,
loaded45306ms/761.1MB, restored45568ms/761.3MB, independent old
string-based replay oracle54214ms/1304.4MB. Not memory peaks or
comparison to unsuccessful old capped Load. Typed history indexes
retain all actual rows; a single enormous row may grow a real buffer.
Unit Debug build92.65s zero errors/48 warnings. New parser10/10
runner29.165s; existing resources-state254/254 actual cases (3
descriptors, discovery estimated251, completed254, runner complete
with zero duplicate IDs) 49.831s. Public Load6/6 52.611s, original
admission5/5 29.821s, aliases24/24 42.266s, payload CRC3/3 23.320s.
The affected streamed-soul admission recheck8/8 also passed.
All 314 scoped executions PASS; no skip, duplicate test IDs,
timeout or incomplete cleanup, OOM2 unchanged, disk5.1GiB free.
This qualifies actual archive/typed loaded resource history and
its affected neighboring contracts, not ordinary general refresh
or later live gameplay. No other generic document cap removed.
