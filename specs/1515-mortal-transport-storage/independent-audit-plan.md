# Independent Mortal audit implementation plan

> For agentic workers: use superpowers:executing-plans with test-first steps and independent final review.

Goal: when the player enables independent review, gate eligible Mortal
candidate turns on a detached narrative/state review without changing
deterministic materialization when disabled. The original broader joint
coverage remains open; see the current reconciliation below.
Architecture: immutable client-owned packet, strict response validation,
existing in-game bridge/relay, existing accepted-turn/repair owner.
No parallel state writer or separate model API.
Tech stack: existing C#/.NET 8, PowerShell 7, native relay, System.Text.Json, xUnit.
Spec: [independent-audit-design.md](independent-audit-design.md). Issues #1515/#1516.

## Global constraints and review focus

No merge/close, afterlife change, legacy-save migration, hosted CI or raw logs in
Git. No regex semantic classifier, self-authored claim completeness assumption,
unsafe CLI bypass or stale approval reuse. All publication authority stays fresh.
Review especially late text changes, false-empty reports, consumed reports,
actual read isolation, and material changes after a previously approved packet.

## Work blocks

- [x] T1: `Services/MortalTurnAuditContract.cs` and focused unit tests define
  immutable identity/documents, digest, closed response schema, exact review
  coverage, quotes and packet-local JSON evidence resolution. Explicit unknown
  and uncertain results hold. Tests first; causal RED, then GREEN. This DATA
  contract alone does not enable the gate or prove semantic detection.
- [x] T2a (supersedes the historical Codex/API proposal): bounded Linux
  native-lineage/FIFO independent verdict-only relay, typed result, separate
  role, exact authenticated owner/request/digest, cancellation and late/lost
  reply refusal; default-off shared setting, actual console/browser ON/OFF,
  real independent omission/replacement and matched nonasserted controls.
  See current delivery reconciliation. No external provider or model cost claim.
- [ ] T2b: support and qualify the reviewer exchange through the existing
  ordinary Windows bridge/relay route, including both UIs and actual owner
  lifecycle. Do not substitute an API or claim platform qualification
  from platform-neutral packet tests alone.
- [x] T3a: ordinary-route capture/fresh check and repair on authenticated
  original plus settled readback, consumed report and reviewed presentation;
  bounded official tests and actual independent live ordinary journeys
  documented below. The coverage of the supplied packet is not universal
  domain coverage and does not qualify the joint publisher.
- [ ] T3: integrate packet capture and fresh recheck at the existing accepted-turn
  boundary before cleanup, progression finalization/story and rollback disposal.
  Original DATA must come from authenticated pending snapshot, candidate from
  validated materialized owner; preserve consumed-report evidence. Add genuine
  engine failure/repair/quiet/valid/rollback/stale-result tests, not helper-only
  substitutes. Do not hold a canonical lease across model wait.
- [ ] T4: synchronize GM prompts, daemon repair and complete worked examples;
  add exact categories and intended-diff selection. Verify actual runner selection,
  executed counts and owned cleanup. Independent architecture/source/outcome
  review with concrete results, then remote checkpoint and clean restore.

## Checkpoint 2026-11-17

Branch starts at verified remote #1516 `fa5d5ec8`; includes prior #1515 receipt-path
fix but not1515 dedicated prose test file. That test is retained on #1515 branch
`3e7f62aa` and must be brought into T3. Existing #1516 omission is causal RED.
No audit code/modelcall has run yet. Shell push lacks credentials; connector
branch creation succeeded. Subsequent checkpoints use atomic connector commits.
Ruling: shared audit branch starts at1516 to preserve newer accepted-turn code;
#1515's independent repro will be transferred without rewriting historical proofs.

## T1 in progress and design review

WIP scaffold/tests persisted as 1a35e7def6d2a137c2e0ab0f5a08f24ad422a5a6.
Fresh Linux SDK 10.0.404/PowerShell 7.7.0 restore requires serial MSBuild here:
`dotnet restore BookOfEternityClient.Tests/BookOfEternityClient.Tests.csproj --ignore-failed-sources --source /workspace/shared/toolchain/nuget --disable-parallel -m:1 -nr:false`.
Ordinary parallel restore failed with0 warnings/0 errors before execution; not RED.
Serial build passed96 warnings/0 errors in91.21s. Official category
`mortal-independent-audit-contract -NoBuild` then gave21/21 executed, 18 PASS / 3 FAIL
in 9.4937495 s, complete cleanup/no skips/duplicates/timeouts. The3failures are the
positive/negative-narrative and packet-identity requirements against the
always-hold/unbound scaffold; adverse replies already hold. Runtime gate absent.

Independent Astra High design review identified four important gaps before T3:
route-specific finalization, committed-joint recovery, enforceable capture
inventory, and state-origin findings/legitimate silence. Clarifications are in
the design. Transport no-tool isolation remains unresolved. T1 parsing tests are
not model quality tests. Current next step: finish T1 response parser and focused
verification, then transport decision/qualification and publisher route map.

Optimization: T1 handles immutable strings and parses state once per response
into an operation-local evidence index; no filesystem reads, global cache,
publication authority or speedup claim. Full packets must not be repeatedly
reconstructed around individual findings; T3 owns actual capture reuse/fences.

## T1 source review corrections pending verification

At44467f the narrow category passed 22/22 in 10.7664966 s (build 97.26 s,
96 warnings/0 errors); clean fresh GitHub clone and connectivity fsck confirmed
exact44467f source. Independent Sol XHigh review nevertheless found a real
identity bug: JsonSerializer maps distinct ill-formed UTF-16 to U+FFFD. Six new
runtime-character regression cases failed as expected (28 executed, 22 PASS / 6 FAIL,
10.0860799s, complete cleanup). Strict UTF-8 validation before serialization
now rejects those inputs rather than allowing digest collisions.

The review also caught duplicate full state parsing. State is now parsed once
per document and retained as detached JsonElement DATA for evidence resolution;
only referenced evidence values are converted for semantic JSON equality.
Pointer/duplicate-state/nested-field and remaining identity tests were added.
These corrections are WIP until the fresh selected run completes. Typed
semantic-failure/uncertainty/finding delivery belongs to T2; callers must never
reparse unvalidated raw replies or branch on human Error strings.

## T1 accepted bounded DATA block, 2026-11-17

Independent Sol XHigh correction/outcome review accepts production and tests
at 862f17b1ba71771e79d8d1001878cd1cf44d769d:42/42 PASS, 42 unique IDs,
10.7819795s official category wall, no skipped/duplicate/timed-out cases and
complete owned cleanup. Build 94.64 s,96 warnings,0 errors. Review verified the
source/TRX joins and both Important fixes, with no remaining T1 blockers.
This is only packet/response DATA validation. T2 / T3 / T4 remain unimplemented;
engine and real model behavior are unchanged and original semantic REDs remain.

A final test-only fixture clarification makes the quiet/negated example's
candidate vehicle state equal its original empty state, rather than inheriting
the unrelated positive birth fixture. Production is unchanged; that fixture
change receives a new focused run before its verification is claimed. No new
semantic inference guarantee is created by passing these unit tests.

The independent Astra owner-route investigation is retained in the design.
T3 uses existing actual settled contributions for ordinary routes and needs a
proven close-unattempted/rebuild-equality protocol for joint projected outcomes.
No canonical lease may span model wait, and committed recovery can only hold.

Next work: qualify a real no-tool transport (parent investigation ongoing), then
implement typed verdict/findings and the explicit route-specific capture/final
fences. T1 must not be wired as a Boolean substitute for those owners.

Final fixture clarification is verified at source
`c70bc9ffd3082e6ba2192223f9f91b8fbd2922ce`: official
`pwsh -NoProfile -File scripts/test-csharp.ps1 -Category mortal-independent-audit-contract -NoBuild`
executed 42/42 PASS in 10.4728750 s, one complete descriptor, 42 unique cases,
no skips/duplicates/timeouts, complete owned cleanup. Fresh serial unit build:
97.54 s, 96 existing warnings, 0 errors. Production is byte-identical to the
independently accepted `862f17b1` implementation. Only the honest quiet fixture
changed; no model run or engine gate has been introduced. Final checkpoint after
this note is documentation-only. No raw artifacts are staged or uploaded.

## T2 typed-response preparation, WIP

The next bounded block retains validated verdict/finding/evidence DATA for the
future repair consumer instead of forcing a second parse of raw model output or
branching on English error strings. Exact packet binding and immutable detached
evidence remain mandatory. Any malformed later finding discards the whole reply,
including earlier valid findings. Explicit uncertainty remains distinct from
semantic failure; adverse findings cannot hide behind a pass verdict.

No cache is needed: reuse the already parsed response/state within one validation
call and return detached read-only DATA. No source or authority reuse is added.
Tests and typed scaffold are WIP/UNRUN; model transport and engine gate remain
absent. Transport qualification continues separately with no credential copying.

The typed scaffold produced the expected causal RED: 47 executed, 43 PASS /
4 FAIL in 10.4112125 seconds, complete cleanup, no skips/duplicates/timeouts.
Build: 93.84 seconds, 96 existing warnings, zero errors. All three explicit
verdict cases and adverse-pass repair retention failed against the scaffold.
Implementation now returns only fully validated, detached read-only findings;
malformed responses retain no partial findings or packet binding. Effective
semantic failure overrides uncertainty; uncertainty overrides a claimed pass.
Fresh build/run and independent review are pending for this implementation.

## T2 typed response accepted; transport remains blocked, 2026-11-17

Source `72c174bc55c615901b2f93cf1639ca2c5dee6ca8` passed the official
`mortal-independent-audit-contract -NoBuild` category: 47/47 PASS, 47 unique IDs,
one descriptor, 12.0666261 seconds, no skips/duplicates/timeouts, complete runtime
and owned-tree cleanup. Fresh serial build: 99.61 seconds, 96 existing warnings,
zero errors. Independent Sol XHigh review verified the clean source/result join,
detached evidence, all-or-nothing reply delivery and verdict precedence; no
Critical/Important findings. This accepts only the typed-response block, not T2.

Minor deferred test coverage: add exact typed mapping assertions for missing,
uncertain, nonasserted, stateToNarrative and mixed failure/uncertainty when this
contract is extended. Existing Boolean negative coverage and new explicit
verdict/repair-retention tests pass; reviewed production mappings are correct.
No measured speedup is claimed. Intended-diff selection stays a T4 prerequisite.

Read-only Codex transport qualification has not reached model inference. The
installed app-server accepts ephemeral threads with environments=[] and no
dynamic tools in a clean profile; MCP inventory is empty, but account is null.
The ordinary profile fails before initialize because of read-only runtime state.
The documented sqlite_home override removes the SQLite-specific error but leaves
an unidentified read-only startup error; a log_dir override does not resolve it.
No credentials were copied, secret configuration changed, or security bypass used.
Empty MCP inventory alone is not proof of no built-in tools. Therefore no live
semantic result, transport isolation, cost or model latency is claimed. Do not
wire an unqualified generic worker or interpret missing transport as acceptance.

Next: qualify supported authenticated model transport, then the route-specific
T3 capture/repair/freshness work already mapped in the design. The original
prose-only engine failures remain open. No merge, closure or hosted CI dispatch.

## T3 bounded preview/rebuild design refinement, not execution evidence

Independent Astra review of the actual owner code found same-engine preview,
unattempted close and fresh rebuild feasible while the enclosing Main remains
live. The current publisher cannot simply be invoked twice: refusal retains
PublicationUncertain, and attempt expiry disposes the live narrative invocation.
A second invocation without fresh N would install a sticky narrative hold. Never
clear either real hold to make preview appear to work.

The next coherent lifecycle block is:
1. Extract the existing under-lease preparation/preflight unchanged, keeping all
   returned authority lease-local and shared with the original publisher.
2. Add an actual preview entry resolving its own authenticated current frame.
   Return only detached DATA after ClosedNoNativeAttempt, source closing checks,
   successful lease disposal and attempt expiry. A successful preview has its
   own CapturedAndClosed outcome, not PublicationUncertain; close failure holds.
3. Issue a fresh read-only observed narrative policy pass through the existing
   validator core (readOnly:true, source:source). Retain actual projection/source
   observations. Normalization-required sealed bytes are refused, never rewritten.
4. Recapture a new engine N invocation from the actual same frame, generation,
   live Main/Ready/stage and frozen interface iteration. Do not rearm FIRST/I,
   recreate Ready, reuse disposed N, or invent historical-resume admission.
5. Rebuild under fresh ownership and compare detached semantic candidate DATA
   before delegation/take. Fresh continuation identity deliberately misses the
   old prepared-stage authority cache; existing invalidation handles this.
6. Exercise the genuine JointNarrativeSource lifecycle fixture at a named
   checkpoint after Published I and before the canonical attempt: two distinct
   attempts, first expired/no publication, frozen I/consumed Ready preserved,
   equivalent candidate DATA, then one real publication. Changed source/owner,
   wrong iteration and failed close must hold without take. A two-preview-only
   result is not publication/readback proof.

Post-I fresh N is compatible with the existing exact-source check, which first
accepts expected==current and only otherwise permits authenticated I-before to
I-after. Resource mutation identities already use the joint deterministic seed;
ordinary random ID factories do not establish a defect in this route. No old
capability may cross the model wait. After the enclosing Main closes, only the
existing genuine resume route applies. BrowserLocalAccess is rejected by the
current unattempted-close owner and needs its own supported route, not a bypass.
No T3 implementation or lifecycle test has run at this checkpoint.


## T3 lifecycle test-first scaffold WIP

Added a named post-I/pre-attempt checkpoint and a genuine live-owner lifecycle
case. The preview API intentionally throws until implemented: no audit gate is
activated. The case asks for two closed previews, equal detached fingerprints,
then the original complete publication assertions and settled-plan equality.
Build and causal RED are pending. The narrow new category owns this case only.
Reuse: existing full genuine source-turn fixture, no shared mutable owner/cache.
Rebuild deliberately requires fresh authority; DATA equality is under test,
not asserted as a speedup. Model transport remains blocked separately.

The first execution at 5ba55cbc did not reach preview: 1/1 FAIL in
19.1443973 s, complete cleanup, no skips/duplicates/timeouts. Fresh build took
137.07 s, 171 warnings, zero errors. The genuine source fixture fails its own
canonical precondition because its newly seeded clinic map lacks the
current client-owned storage-access projection (even with no storages). This is not
a causal preview RED. The fixture now derives the projection from accepted map
metadata before original42, matching the existing living-world fixture; no GM
command, runtime validator relaxation or gameplay change. Reverification pending.

Independent Sol XHigh source review accepted the pre-original projection seed
and identified two missing mandatory npcSkillClaims arrays in the actual
source42/Stage43 debug authors. The ed67f52c run reached a real source42 repair
request containing exactly npc_skill_claim_report_invalid, then waited for a
repair the fixture does not author. It was deliberately interrupted (exit130),
not a preview RED/PASS; final runner-owned cleanup receipt is unavailable and
raw evidence is retained. Its fresh build passed171 warnings/zero errors in
124.69s. Both no-NPC-use authors now explicitly declare []; corrected Stage43
resubmission already copies that initial debug output. No validator is relaxed.
The reviewer found no other concrete schema gap on this bounded path. Next
execution still has to reach the intentional preview scaffold refusal.

## T3 first shared preparation/closed-preview implementation WIP

At ef4d7d8a, the genuine source42 completed and Stage43 reached the post-I
checkpoint. Engine diagnostics confirm the intentional preview NotSupported
exception, with publication suppressed. Run: 1 executed / 1 FAIL, 35.8911401 s,
no skips/duplicates/timeout, complete owned cleanup. A subsequent old fixture
byte assertion masks that exception; path-specific mismatch diagnostics now
retain its exact expected/actual bytes locally rather than weakening it.

WIP implementation shares the original preparation/preflight with publication.
Preview creates real ownership, copies full semantic afterimages and observed
read-only narrative DATA, checks source closure, requires ClosedNoNativeAttempt,
and returns only after lease disposal/attempt expiry. A fresh read-only observed
N invocation uses the actual current Main/Ready/I/frame; no normalization or
Ready replay. Later preview and publication compare DATA before take. Existing
normal publication remains unactivated unless an explicit preview was captured.
The proof and negative cases remain UNVERIFIED; no live model gate is installed.
Reuse remains operation-local; authority cache misses across fresh continuations
are deliberate. Shared preflight avoids a parallel preparation algorithm.

## T3 first runtime result and concrete existing-owner blocker

At ecc99fda the first preview implementation compiled (172 warnings, zero errors,
121.71 s). Its genuine live test failed1/1 in44.6260421s with complete cleanup,
no skips/duplicates/timeout. It reached full common preparation but refused
before the first preview close: current progression_schedule differs from its
signed original solely in lastUpdatedUtc. Existing fixture dispatch assertions
independently detect the same mismatch before preview. The original signed
schedule is later than the restored current schedule.

The exact existing fr063-joint-live-n-source-unchanged control, with NO preview,
also failed1/1 in57.0183571s with complete cleanup/no duplicates/skips/timeout,
at the same progression-source equality gate. This is not a model result or
successful preview. Stage creates its rollback backup before BuildControlForNextTurn
updates schedule; original capture occurs afterward. The legitimate original vs
rollback distinction needs a narrowly justified owner correction, not ignoring
timestamps or changing the signed original. Separately, joint outcome capture
samples UtcNow for each candidate, so fresh rebuild determinism needs existing
frozen DATA reuse under fresh authority. Targeted independent analysis is pending.

Independent Astra source review found no confirmed critical/important production
defect in this initial preview diff, but correctly requires changed-source/owner/
iteration/failed-close/normalization-required negatives before acceptance. A
positive semantic readback comparison is also pending. None are claimed covered.
No broad activation, live model inference, merge or closure occurred.

## Existing joint resume schedule correction WIP

Targeted Astra analysis confirmed an explicit existing distinction: Stage signs
prepared schedule after backup (TurnLifecycle RegisterOrdinaryTurnStagingValidationSnapshotFiles),
while cancellation retains the earlier rollback image. Existing diagnosis retry
resumes the signed prepared schedule atomically with held command/pending. Joint
restore omitted that third resume override. The narrow correction reads the
same authenticated original once with observed evidence, joins exact tuple/realm,
and includes its prepared schedule in the existing compensatable restore cohort.
Original evidence is freshly checked before batch and after readback. Rollback
metadata, backup bytes, hashes and signed artifacts remain untouched. No clock
sampling, arithmetic or fresh schedule normalization is added. Existing live-N
control is the causal regression; re-run pending before altering candidate-time
reuse. The independent reviewer is checking this exact correction.

## Prepared schedule correction: runtime control verified

At 46a3e173, independent Astra High exact-diff review found no blocker in the
schedule resume correction. Serial integration build passed 0 errors / 129
warnings in 76.80 s. The unchanged real live-N consumer with NO preview then
passed 1/1, no skips/duplicates/timeout, complete runner-owned cleanup, wall
207.1874982 s. Command: `TMPDIR=/workspace/shared/mortal-audit-tmp pwsh -NoProfile
-File scripts/test-csharp.ps1 -Category fr063-joint-live-n-source-unchanged -NoBuild`.
The standard /tmp attempt had failed earlier before repair dispatch with ENOSPC;
a concurrent recovery clone had temporarily filled that tmpfs. It is not a code
RED or proof of correction. Earlier concurrent compilation ended csc 137; its
retry was intentionally stopped (130), then builds were serialized. No foreign
files were removed. Raw evidence stays local. Fresh recovery checkout is clean
at 46a3e173; download verification does not substitute for these runtime checks.

This validates the narrow prepared/rollback schedule role correction, not the
audit lifecycle. Targeted reviewer corrected an earlier missed Important issue:
each progression capture samples UTC anew, so repeated candidate preparation is
not deterministic. Next run is the existing preview lifecycle to isolate that
remaining failure before implementation. The proposed fix retains only detached
progression calculation JSON DATA, checks exact sources/control/tuple/generation,
and constructs new service inputs and engine authority under each fresh lease.
No retained lease-bound object, new clock, normalized comparison, authority cache
or full feature acceptance is intended. Changed inputs must reject old DATA.

## First preview terminal-prefix fence correction WIP

The preview lifecycle on unchanged 46a3 source (checkpoint2cc1) executed 1/1 FAIL
in81.1955878s, complete owned cleanup/no skips/duplicates/timeout. It reached full
preflight, then FIRST preview failed `debug_prefix_attempt_phase_unavailable`:
its final source recheck incorrectly called the early PreparationStarted/stages0
API after all six stages were retained. Thus no second-preview clock result is
claimed. A separate preflight recheck now requires selected current live owner,
unchanged bindings, no delegation/close, V2CommonSealed, six actual stages and
reference equality to the retained preflight. It rechecks existing detached prefix
DATA before and after the await. The old early phase guard is unchanged; no new
prefix evaluation or relaxation for arbitrary stages. Shared binding checks are
factored, not removed. This correction is UNBUILT/UNRUN, narrow independent review
assigned by parent because earlier reviewer followup hit the agent-thread limit.
Clock DATA rebinding and negative lifecycle tests remain pending. No model gate.

Narrow independent source review found no blocking phase defect; it requested
avoiding duplicate early owner checks introduced by extraction. Those checks now
run once at each entry; common context fences remain identical. New terminal
negative coverage is still required (Common-only, foreign preflight, closed or
delegated owner and source drift); existing early-consumption negatives do not
claim this coverage. No test result is inferred from source review.

## Preview source-operation completion ordering WIP

At d4ed557b integration build passed0errors/172warnings/131.52s. Preview executed
1/1FAIL79.0148770s, complete owned cleanup/no skips/duplicates/timeout. It passed
the new terminal prefix fence, then first unattempted close was unavailable.
The implementation incorrectly completed SourceDataOperation BEFORE registry
close, although close performs fresh source reads and Complete makes RequireOpen
throw. Existing publisher closes before completion. Minimal correction moves
source completion after verified ClosedNoNativeAttempt and before lease release;
a completion failure still prevents returning preview DATA. Refusal diagnostics
now include the actual close disposition rather than hiding it. No registry
condition, rollback or close guarantee changed. This ordering correction is
UNBUILT/UNRUN; independent review is checking the source explanation. Repeated
clock capture is still a separate unimplemented issue, not a reached second
preview failure yet.

## First completed preview and deterministic replay WIP

At883bcc89 build passed0errors/172warnings/131.56s. Real lifecycle executed1/1FAIL
109.1811091s, complete cleanup/no skips/duplicates/timeout. The FIRST preview now
returned after its actual close/release/expiry; the SECOND invocation failed
`joint_audit_candidate_changed_before_preview_close` at test line18. This is the
causal unchanged-input rebuild RED, no longer a first-close or phase refusal.

The current correction retains the actual progression calculation JSON and its
generation-bound fingerprint as detached preview DATA. Existing progression
service freshly matches all calculation-source bytes/absence and exact control/
request tuple, recomposes via its existing deterministic raw-input calculation,
and constructs NEW lease-bound inputs. Engine then constructs NEW original-bound
progression authority and keeps all original/source fences. No old lease-bound
inputs are reused; frozen timestamps are calculation DATA, not fresh clock samples.
The cache owner is the one pending preview; full source/control/tuple/generation
identity invalidates reuse, and existing success/new-checkpoint reset clears it.
No new global cache, scheduler algorithm or weaker timestamp comparison.

Added seven cheap typed cases in a separate narrow integration category for
cross-lease equality/old-object refusal and source/absence/control/tuple/fingerprint/
body drift. They do not qualify generation replacement or the whole lifecycle.
They are UNBUILT/UNRUN; causal engine RED above precedes this implementation.
Fresh matching/recomposition still costs work and no speedup is claimed. Next:
cheap category before one expensive lifecycle rerun, then required negatives and
independent review. Model transport remains blocked and no audit gate activated.

## Replay cheap proof and remaining complete-candidate mismatch

At4bd629fc build passed0errors/173warnings/123.65s. Dedicated seven cheap replay
cases passed7/7 in12.8448443s, complete cleanup/no skips/duplicates/timeout. Real
preview lifecycle still failed1/1 in125.4005039s at SECOND candidate comparison,
complete cleanup. Therefore the timestamp correction is not enough to establish
full candidate equivalence. No further speculative semantic change is made.
A typed mismatch exception now names differing components and retains detached
expected/actual DATA; the test logs that exact pair locally. This diagnostic-only
change preserves the strict comparison and every refusal. Next is one bounded
diagnostic rerun, then root-cause decision. Raw pairs are never committed.

## Paused checkpoint: exact allocation replay blocker

Parent paused further lifecycle changes to prioritize requested GM relay #1589.
Do not describe independent AI audit as implemented; T2/T3/T4 remain incomplete.

At03f6bf66 diagnostic build passed0errors/173warnings/122.88s. The one real preview
case executed1/1FAIL133.2518326s, complete owned cleanup/no skips/duplicates/timeout.
Exact detached expected/actual comparison establishes:
- NarrativeSourcesJson, ProgressionBasisJson and ProgressionInputFingerprint are
  identical. The fresh-lease progression replay is working in the real journey.
- InputFingerprint, PreparedPlanFingerprint, InventoryFingerprint and semantic
  candidate differ. Actual differences are newly allocated effectId and effect
  transition IDs, derived resource operation/transition IDs, their chronology,
  wound fingerprints and links. Gameplay values did not justify erasing identity.
- First preview returned only after its real unattempted close, lease release and
  expiry. Second fresh preparation correctly refuses this different candidate.

Current EffectIdentityFactory uses ordinary random GUID allocation. Closing the
first reservation and rebuilding through fresh authority must also replay its
causally addressed immutable allocation DATA if byte-identical audit acceptance
is desired. Existing QTE identity ledger and SpiritualWoundReplayJournal/effect
factory are reuse candidates to study, NOT already integrated here. No old
lease-bound planner/authority may survive the model wait; IDs/fingerprints must
not be ignored or normalized to force equality. A future bounded block needs
capture/replay via the existing factory, exact event/role/subject and complete
sequence checks, source/owner/generation invalidation, and no extra allocations.
No implementation of that block was started before this pause.

Saved source includes the verified narrow prepared-schedule correction, the
first-preview close/order fixes, detached progression replay with7/7 cheap proof,
and exact mismatch diagnostics. The entire lifecycle is NOT passing or accepted.
New terminal-fence negatives, generation-replacement proof, independent final
review, live model call/transport, final engine gate and physical publication
readback are pending. No merge/issue closure/hosted CI/raw upload occurred.
All owned test/build sessions have ended. Existing raw is local under
/workspace/shared/diagnostics-mortal-audit and ignored TestResults. A historical
interrupted run remains explicitly incomplete; this checkpoint does not certify
its cleanup. Last complete mismatch run used TMPDIR on the workspace overlay,
not the previously transiently full /tmp. Sources were restored from GitHub into
an independent clean checkout through03f6bf66; no local-only code remains.

## Resumed checkpoint: deterministic joint reconstruction, 2026-11-28

Local proof based on the current #1516 source plus the bounded audit delta from
fa5d5ec8 through 081599f5. No remote publication or merge. The first exact rerun
had 21 changing semantic leaves. With only the initial wound-effect stage using
the existing typed allocation journal, it still had three changing leaves:
the common trigger and consumption transition IDs, and the active effect's
last-transition link. Initial IDs and all four derived resource IDs agreed.

The same fresh attempt's strict typed effect journal now covers both allocation
stages. It binds to the actual prefix's session/request/manifest/turn, physical
generation bytes, checkpoint, interface iteration and Ready ordinal, and to the
complete effect-input fingerprint. The two previews compare immutable exported
DATA only after `ClosedNoNativeAttempt` and lease release. Actual publication
once again rebuilds and checks the exact same candidate before delegation.
Normal non-audit mechanics still use the existing factory policy. No retained
lease, resource ID normalization, clock substitution, or new cache.

Official targeted Linux evidence: contract 47/47 at recovered baseline;
progression replay 7/7 on the final candidate (19.523 s runner);
`GuaranteedTreatment_AuditPreviewClosesAndFreshRebuildPublishesOnce` 1/1 on
the final candidate (226.646 s test, 244.786 s runner). The integration test goes
through the actual `ProcessPlayerTurn` owner, two unattempted previews and the
final real publication and settlement once. The final build had zero errors,
199 warnings, 214.31 s. No skips, timeouts, duplicates or incomplete owned
cleanup. This is an integration fixture, not a live GM-relay or reviewer run.

Optimization: replay reuses the existing journal and factory-keyed effect cache.
The audit-only additional exact effect-input hash checks that retained allocations
still apply. The normal route computes no extra hash. Fresh owner, source,
canonical reduction and final fences remain necessary; no old planner or write
authority crosses an audit wait. The longer successful run reaches publication
and is not a comparable performance improvement or regression measurement.

T2/T3/T4 are still open: no independent model transport was called, no gameplay
audit gate was enabled, and the ordinary prose-only bridge failure has not been
fixed. Next prove stale-source/generation refusal and add the actual ordinary
capture/repair/audited presentation path. Keep all raw diagnostics out of Git.

## Detached Responses wire protocol proof, 2026-11-28

Qualified only the possible tool-free JSON wire format using synthetic fixtures.
The stand-alone request explicitly disables tools, storage, streaming, and
automatic truncation, and separates the exact packet and digest from the fixed
auditor instructions. The response accepts only one completed assistant JSON
text after optional reasoning metadata. Refusal, incomplete/error envelopes,
duplicate keys, unexpected output items, and malformed wire responses hold.
The existing typed validator consumes the original text, preserving native
objects, arrays, and scalars at exact evidence pointers.

The API's [JSON mode](https://developers.openai.com/api/docs/guides/structured-outputs?api-mode=responses#json-mode)
and [Responses request contract](https://developers.openai.com/api/reference/resources/responses/methods/create)
support this design. A strict provider schema cannot express an unrestricted
native object while requiring every object to have declared properties and
additionalProperties false. JSON mode does not replace exact local validation.

Source-linked RED: three intended failures in 17 focused tests. GREEN in the
official Linux runner: 64/64 (47 contract, 17 wire), 17.974 s runner, zero
duplicates/skips/timeouts, complete cleanup. Unit build: zero errors, 95
warnings, 125.98 s. The first runner attempt stopped before test discovery
on an incorrectly shaped category relationship; the corrected relationship
and unchanged executable binaries produced the verified run.

Optimization: reuse the already serialized immutable packet and existing typed
evidence validation. Parse the provider envelope once with the existing strict
JSON reader, then validate the lone assistant payload separately. No extra game
reads, use of writable game authority, long-lived cache, or performance claim.

No HTTP client, provider credentials, endpoint traffic, live inference,
external publication or acceptance wiring. This does not resolve live model
isolation or the ordinary narrative-only refusal. Do not infer provider-side
retention guarantees from the request flag alone. Before a live run, select
an authorized dedicated provider and exercise synthetic contradiction,
nonasserted, unavailable/incomplete and native-valued evidence controls.

## Stale-source refusal after detached joint preview, 2026-11-28

Two actual ProcessPlayerTurn integration cases edit a consumed source after the
detached preview has successfully closed: the GM narrative text or the consumed
achievements state document. Neither case advances turn 42, settles the common
plan, mutates the edited source, or changes the protected story, progression,
resource, wound or pending-request/snapshot bytes. The unchanged control continues
to reconstruct exactly and settle once.

Baseline: the changed state already retained a typed hold on exact candidate
mismatch; changed narrative was detected by the Ready source fence, but its
read-only refresh exception escaped without a retained canonical hold. The fix
maps only InvalidDataException from that pre-attempt refresh into the existing
held result. It leaves replacement, cancellation, uncertain write settlement,
non-audit routes and existing fresh source/readback fences unchanged.

Official final Linux run: all 3 targeted cases passed (2 stale, 1 unchanged);
6m31.161s runner wall time, zero skips, duplicates, or timeouts, complete owned
cleanup. Build: 0 errors, 171 warnings, 153.61s. Optimization: reuses the actual
Ready comparison and final preview fingerprint, with no new captures or physical
reads on completion. No provider call, remote publication of this block, ordinary
bridge omission fix, generation-replacement proof, or live relay qualification.

## Ordinary crossing recovery boundaries, 2026-11-28

The actual ordinary accepted-turn probe at the current checkpoint reaches turn
42 with a false quiet report: the map is byte-identical, both submitted reports
are consumed, the clock and schedule advance, story and assessment history are
created, and the authenticated original is released. This is the causal baseline
to reverse, not a missing-report or structurally malformed report rejection.

- Test the omitted-report route separately with a five-minute, below-threshold
  interval, both reports absent, and the same unchanged map. A claimed collapse
  must be refused; an unconfirmed rumor must permit exactly one ordinary turn
  and no assessment history. Absence alone must not control reviewer dispatch.
- A confirmed discrepancy must use the original-generation restoration before
  the full-packet retry, then review the corrected candidate again. Verify
  original clock/map and no history/story at the retry boundary; same request
  and generation; after correction, exactly one acceptance and no stale report.
- Reuse the existing restore owner, not necessarily its assessed-turn path
  obligations. Those obligations require every rejected path to have the same
  presence and differ from baseline on retry. A semantic correction can legally
  withdraw a mistaken command or change elapsed time so a report is no longer
  required. Preserve the assessed-turn behavior for its existing callers;
  use fresh full-candidate validation, not rejected file presence, as proof of
  the corrected semantic candidate. Never request client-owned history.
- Capture actual pre-consumption report bytes/absence and settled candidate
  data in the canonical refresh. Close the issuing lease before requesting
  review. The current accepted-state validator applies progression on its
  success path; place the ordinary gate before that action. Revalidate the
  presentation that the player actually receives after any later output repair.
  No provider is enabled by these test or preparation steps.

Official intended RED/quiet control: 3/3 executed, 2 expected failures and one
pass. Both collapse narratives (valid quiet report and no report under either
cycle threshold) advance 41→42 incorrectly. An unconfirmed rumor without any
report advances once, leaves the map/history unchanged and only commits the
proposed five-minute clock increment. Runner wall 41.294 s, complete cleanup,
no skips, duplicates or timeout. Build 82.11 s, zero errors, 149 warnings. This
is evidence of the current omission, not of a gate, repair or live reviewer.

## Existing assessed repair keeps its mode after rejected Ready

The existing assessed-turn repair owner restores the original, sends full-turn
resubmission, and now preserves that same routing and exact obligations if it
receives malformed Ready JSON or a Ready for a different request. The new
packet includes the original discrepancy and the signal diagnostic. The
existing writer excludes in-place worker dispatch while full-turn mode is
active. Other callers retain their prior routing. No new file capture, cache,
or repeat restoration in the redispatch path.

Independent lifecycle fixture at the wait boundary: both cases went RED on
the dropped full-turn flag, then GREEN with the two existing controls (4/4).
It verifies original/authority bytes, restored report absence, both packets,
and correlated Ready acknowledgment. It does not validate or accept the
corrected candidate, introduce the ordinary semantic gate, or run the relay.
My next test for that gate must include true semantic retry: decline a bad
Ready, accept a correctly re-authored same-request candidate that may legally
omit a formerly required report, run the review anew, and settle once.

## First ordinary detached evidence slice

Two actual ProcessPlayerTurn fixtures now receive immutable signed-original
and settled map, clock and assessment-history bytes, exact submitted living-world
and progression reports or their absence, and the source generation and request
binding. The observer runs after canonical readback/lease release, before
progression and story; a normal quiet turn still settles once, with or without
reports. This opt-in evidence slice is deliberately not the full model packet.
No reviewer, content classifier, ordinary gate or live process is enabled.
Reuse the publisher's existing exact state images; new opening/closing reads
are limited to the opt-in instrumentation, with no extra default-path I/O.

Baseline: both tests reached the pre-progression observer with no evidence.
Final official run: both evidence cases and all four assessed Ready controls
passed, with complete cleanup and no timeout/skip/duplicates. The two causal
prose-only crossing failures remain the ordinary gate's separate acceptance test.

For semantic retry, do not treat a mismatch's cited map/report path as an
obligation to physically rewrite that file. Generic canonical-patch freshness
can move its fallback cutoff past a legitimate already-authored response if
a cited report remains absent or the exact map did not change. Retain the
generic rule for actual canonical patches. Use the replacement candidate's
authenticated source and exact output binding in the full semantic retry.

## Bounded ordinary packet retains missing-file evidence

The versioned packet now includes a candidate JSON inventory with original,
submitted, and canonical-readback coordinates, explicit presence, raw-byte
SHA-256 for present files and signed original token. Present exact JSON text
keeps ordinary pointer semantics; missing, literal JSON null, empty bytes and
leading BOM are not conflated. Skipping the inventory fails reviewed coverage;
present-but-empty JSON is invalid rather than treated as an absent report.
No new filesystem reads in this adapter, and no new schema or reviewer policy.

Official runner: 51/51, including three actual ProcessPlayerTurn observer cases
(two quiet, one known false collapse), 1 packet unit test and 47 unchanged
typed contract controls. The integration tests supply scripted replies with
inventory pointers; they do not prove detection by a model or refusal by the
engine. The ordinary prose-only collapse still advances without a gate. Full
canonical inventory, actual console/browser presentation binding, settlement
fresh recheck and same-request retry remain required.

## Test-configured ordinary gate before successful settlement

The actual normal console ProcessPlayerTurn now tests the independent review
boundary after normal game-state validation and before success cleanup,
progression or story. Only an explicitly configured in-process test reviewer
activates it. The callback runs outside the capture lease. A fresh signed
request/generation and exact observed paths, narrative bytes, reports and
control files are read again afterward. The current seam projects the primary
narrative only and is not production-capable: the full presentation/inventory,
final post-repair binding, atomically fenced settlement, separate recoverable
hold state, provider and browser/relay proof remain open.

With the test reviewer, a false collapse without reports, a valid bare failure
with no finding, and a pass for subsequently replaced prose all refuse
settlement. The current bounded path uses normal terminal rollback, with no
content repair dispatch. The quiet unchanged control advances and writes
exactly one story row. Clock/map/history restore exactly in the refused cases.
The client's rollback refresh can update the schedule housekeeping timestamp;
every other schedule field is unchanged. These test verdicts are scripted,
not evidence of semantic accuracy. Next connect a concrete discrepancy to a
fresh full-candidate repair and distinguish unavailable or non-actionable
verdicts without issuing any GM rewrite.

Final focused runner: 7/7, zero skips, duplicates or timeout, complete owned
cleanup. Assessment and report-absence capture controls remain green.

## One same-request semantic replacement, before settlement

A bound, fresh and concrete Missing/Contradicted finding in the opt-in
ordinary audit may ask for one complete replacement. It does not bind the
rejected candidate's changed-path list. A bare failure, uncertainty or a stale
candidate authorizes no replacement. The client rechecks the captured frame
while holding the restore lease and rejects without dispatch if it changed.
The restored cancellation baseline predates preparation of the original
turn; restore the exact signed prepared schedule for this same request, not
a newly generated schedule. Remove rejected GM output before dispatch.
A wrong Ready preserves the original semantic error and full replacement
mode. Native daemon prompts do not offer immediate Ready on a full repair.

The actual ProcessPlayerTurn integration test begins with a false collapse
and an unchanged map. It sees the same request and authority and an exact
world clock and prepared schedule at both full-repair dispatches. It sends a
wrong-request Ready first, then a new full GM output plus correlated repair
Ready only. The second review has new input/digest and attempt 2, with
unchanged original identity. It accepts only the correction, appends one
story row and advances the clock by five minutes exactly once. The test uses
a scripted independent reviewer; both attempts are below report thresholds.
It does not prove a previously mandatory report can be omitted on a changed
timeline, nor live relay or provider behavior.

Evidence: baseline 4/5 with only the new replacement case failing. First
implementation reached both full dispatches but a third repair reported a
changed prepared schedule. Exact signed-schedule restore closes that
regression. The native prompt test is also independently red before the
shortcut fix and green across in-place, full replay and semantic replacement.
The normal browser view and final materialization/post-accept repair still
need separate checks before a live pilot.

## Browser draft presentation boundary

Two checks use the actual service behind `/api/game-screen`: one reads
inside the detached review callback while the original is pending, and one
reads independently after a real browser original has been staged, before
settlement. Both reproduced draft prose in the response while browser
writes were already blocked. The accepted control must still show real
player-facing text, choices and image prompt.

The pending marker and browser presentation are captured with the same
canonical lease, including the aggregated narrative and the separately
stored interface and combat text. For a pending Mortal turn the panel
withholds prose, choices, combat text and scene image prompt; it does not
display a substitute story as if the current turn were accepted. The
profile-mirror refresh retains its prior exception policy. Afterlife
presentation is unchanged by the visibility predicate.

This does not cover the separate QTE offer read, other map and character
state projections, mixed-realm transitions, late corrections or frontend
display with a real GM. The screen and the standalone `/api/qte/state` both
reach the QTE reader. Qualify unreviewed versus genuinely accepted offers
separately without blocking accepted live scenes or local practice.

### Pending QTE presentation and actual accepted handoff

The browser screen exposed the staged GM offer before acceptance (direct pre-fix
regression: `Offer` where `NoScene` was expected). The standalone GET uses
`BuildStateAsync`, not the screen's read-only method. While a GM turn is pending,
both now use the same read projection, without standalone runtime normalization.
No offer body, actions, or interaction token is presented until the pending offer
has a positive source turn, a matching signed Mortal original, and the actual
client story row for that turn. A populated source field alone is insufficient.
Idle normalization and the QTE mutation paths are unchanged.

Three focused Linux tests passed: a staged browser original through both service
paths (raw offer and apparent source number, no accepted story or offer mutation);
the true console handoff after source binding and story append while pending
artifacts still exist (both browser views retain the offer, browser writes stay
blocked); and the existing idle GET endpoint over loopback. The handoff fixture
composes the current #1515 storage-access projection before original preparation.
No browser pixels, native GM relay/provider dispatch, QTE lifecycle as a whole or
broader world-state presentation are qualified. An earlier wider run also showed
three unresolved older browser QTE/Daren controls; these do not establish a
passing full QTE suite.

### Ordinary finalizer: bind approved presentation through publication

The directed pre-fix ordinary integration case approved an intact crossing,
then changed only the narrative string at the accepted-before-materialization
checkpoint. The substituted destruction claim appeared in the actual story row
even though it was not the reviewed text. The attempt-local approval now retains
the exact primary response and interface images and normalized primary prose.
The normal finalizer checks the images before reading a response, checks the
response text and images again after post-accepted validation, and does not reuse
approval across a reached late repair. Drift takes the existing original rollback
branch. The directed case now passes: no substituted text is published to the
story or retained in the active narrative output. This is a scoped presentation
fence for the opted-in reviewer, not a default production activation, an assertion
that all mechanics or interface claims were reviewed, a fresh review after late
repair, or proof of the independent late-original/recovered callers.

### Genuine idle late Ready after interrupted wait

A current signed ordinary request was prepared through the real turn producer.
The fixture authored matching Ready and interrupted the original wait before any
review or story append. The real idle late handler was then invoked on that same
signed turn. Before the correction, its unchanged control had one reviewer
call and one accepted row, but a replacement after review appeared in the real
story. The late path now carries the same attempt-local approved presentation
and shares the final response comparison. Both directed cases pass: the changed
one restores the pre-turn clock and neither publishes nor leaves the replacement;
the unchanged reply still gets just one review and one story row. The distinct
recovered-ready wrapper, successful post-response canonical repair with another
review, and birth-confirmation prose enrichment are not qualified by these cases.

### Reached repair after response construction

A directed ordinary turn genuinely reached post-materialization validation
after assembling its already-reviewed five-minute response. Its clock was
then made invalid in the owned fixture. The real validator dispatched a
correlated repair for negative minutes; the fixture supplied a valid six-minute
clock and matching replacement narrative. The real repair ledger confirmed
`fullCanonicalStateAccepted` for the correct post-materialization source and
issue. The earlier semantic review was nevertheless not reused; the turn
restored its pre-turn clock and did not append a story row. This directed
integration case is green. It proves invalidation, not a fresh semantic review
or accepted repaired publication. Adding successful replacement settlement
requires a fresh candidate from the same authenticated original, with exact
post-repair proof and no duplicate clock/progression or story.

### Fresh review of a bounded report-free clock/prose repair

The two directed continuation tests initially reached correlated canonical
repair with an accepted repair ledger, but each saw only one review. The
ordinary finalizer now rechecks one narrowly allowed replacement after genuine
repair. The changed candidate has the same authenticated original, a new
attempt/digest, exact current clock and prose, no report on either attempt,
no newly due cycle, and no changed audited domain image or unrelated
presentation. Only transient timestamps may differ in interface/reasoning.
QTE and any birth confirmation are outside this supported merge. A second
refusal restores the original without a story. A second approval publishes
only the reviewed six-minute prose, reuses the assembled response without
retaking notifications, and reconciles only the absolute schedule cursor
under its existing exact mutation owner; no cycle counter or report is
settled twice. Both directed cases passed, including a repeated idle pass
with one story row. Follow-on evidence is still needed for report-bearing
repairs, recovered wrappers, deterministic birth captions, full inventory,
production reviewer configuration and a genuine live GM relay.

### Accepted vehicle caption: ordinary story and browser projection

The actual ordinary client published a player-owned vehicle from raw
`UpdateVehicles` with its original-bound turn receipt. The reviewer received
the exact base prose once, before any story row. The canonical confirmation
formatter emitted one deterministic ownership line; the one accepted story
row and the real browser game-screen service returned exactly the same base
plus caption. The targeted case passed without a production caption change
or a fabricated receipt. It does not cover removal of a previously declared
caption by repair, storage cargo captions, or text after external live
reviewer dispatch.

### Withdrawal of an unpublished vehicle caption during repair

A genuine vehicle receipt was already issued but its deterministic caption
had not yet been shown. The ordinary clock repair removed the single exact
vehicle ownership declaration, kept the canonical receipt and other audited
transport/location/access data, and supplied corrected prose. Before scoped
support, canonical repair succeeded but the earlier declaration prevented a
second review. The new guarded path permits withdrawal only of one previously
declared vehicle claim, requires no current birth claim, and checks unchanged
transport/current-location/storage evidence before the fresh approval. The
assembled response drops the obsolete claim flag and does not use fallback
rereading. Direct tests pass: on fresh approval, the browser and one story row
show only the six-minute corrected prose, while the genuine vehicle receipt
remains; the unchanged vehicle still gets one caption and one review. Storage
caption withdrawal, changed/added claims, and report-bearing repairs are
outside this bounded route.

### Re-review after both reports have already settled

A directed four-hour turn submitted both exact reports with a distinctive,
valid wire layout. The living-world owner committed one signed history
receipt, which stores the parsed report, and the progression owner
committed and verified its exact schedule and absent report after-images.
Both raw files were gone before real post-materialization repair.
The repair restored exactly the already-settled clock and replaced only
the narrative; it did not resubmit either report.

The fresh packet retains both originally submitted reports and explicitly
includes the progression owner's settled schedule and absent report
readback. The exact signed living receipt remains corroborating evidence,
not a replacement for the original report text. Re-review binds the same
original and rejects changes to the settled clock, history, schedule,
material domain or non-prose outputs. Approval publishes one corrected
story row without another settlement; refusal restores the original.
Both directed cases and the affected eight prior owning-lease controls
passed. This does not authorize report-bearing repairs that modify
mechanical results, or claim live provider dispatch.

### Recovered response wait retains its own reviewed presentation

The fixture interrupts the actual ordinary wait after signed request and
correlated Ready are on disk, then exercises the recovered
`WaitForGmResponse` caller on that source. It is distinct from the idle
late handler. Its unchanged case passed before the correction and still
does: one review and one story row. A substitution after its successful
review originally entered the actual narrative row. The caller now holds
the same scoped presentation proof through construction and final checks;
the stale case restores the original clock, removes the rejected narrative
and closes the correlated request without a story row. Both directed
cases pass. This only proves recovered unchanged-versus-substituted
presentation; it does not qualify post-response repair and re-review in
that recovered caller, or a process crash after report consumption.

### Recovered and idle callers re-review a real late repair

Both resumed owners now use the same exact presentation handoff as the
normal ordinary finalizer, rather than treating the old verdict as usable
or silently dropping the repaired turn. Four directed cases exercised
the actual recovered wait and idle Ready paths after an interrupted wait,
then reached delayed validator repair and the matching canonical repair
ledger. Each receives exactly two reviews on the same signed original.
Approving the bounded report-free correction publishes only its reviewed
six-minute text and a single durable row; refusal restores the original
clock and no story. The same assembled response is reused, and the birth
fallback is not used for a newly reviewed corrected text. These cases do
not themselves qualify resumed repair of changed reports, crash recovery
after settlement, production reviewer configuration or live GM dispatch.

### Audited canonical domain images through the real Scout/Council journey

The actual four-turn ordinary journey initially failed in the reviewer
because only its map, clock, reports and history were presented. The
detached publisher now also carries its exact authenticated original
and final canonical NPC, faction, project, world-flag and world-event
images. Missing images have explicit presence entries; present images
are included as exact documents. Every captured path is also checked
through the final readback fence. If the publisher has captured the
item identity index for a declared acquisition, that path participates
in the same defense; this does not prove omitted/unreported acquisition
coverage or a complete game-wide inventory.

Both directed local journeys passed. The reviewer was reached once on
each of the four real turns and its actual documents matched signed
before-state and live readbacks. Existing activity advancement, faction
project completion, reduced threat, durable event history, and quiet
interval assertions remained intact. The parallel no-review control
also completed unchanged. This was an in-process scripted reviewer,
not external model or GM relay evidence.

### Ordinary visible dialogue labels are reviewed too

A directed turn placed the only false assertion (a destroyed crossing)
in a visible choice label, not the approved-looking main prose. Both
that case and a quiet-question control previously reached review without
a choice document. Canonically accepted option labels are now included
as narrative documents at their exact interface coordinates, without
hidden control metadata. Console escape normalization and the browser's
literal-label projection are covered as distinct documents if they
differ. A concrete finding against a choice now names the interface
file in the existing whole-response repair request.

Both targeted local cases passed: a false assertion reaches a real
repair request and cancels without a story or stale browser choice; the
quiet question appears in the browser with the exact reviewed visible
label and one story row. This covers canonical choice text, not all
interface copy, commands, combat/player status, or post-repair changes to
the set of choices. No live model or relay was used.

### Signed item evidence independent of the GM's declaration

The ordinary packet now includes the authenticated original item index
and the settled index even when the GM did not declare the acquisition.
The same final-image check protects it through disposition. Uncovered
originals are listed as unobserved, not inferred empty. No change to the
signed presence schema or gameplay authority. The selected manifest
was already authenticated by the owner. Its declared paths are used
only to select the index for the existing exact byte reader; no second
item-specific snapshot reader or shared cache. The new scoped tests
exercise real indexed offscreen acquisition, including a 240-minute
report that mentions arrival but omits the actual new lantern.
The targeted five cases and focused official 34-case run passed locally.

### Offline Responses transport only

An explicitly constructed transport reuses the strict packet codec, has
no automatic application retry or redirect, and neither discovers
secrets nor changes the current gameplay defaults. A single deadline
includes body streaming; request/response byte caps refuse rather
than truncate. Each outbound attempt has an opaque diagnostic ID,
separate from the signed turn and exact packet digest. Transport returns
no body or exception text on unavailability. No new shared cache, lease
or filesystem path; one exact request is prepared per explicit attempt.

The focused local transport, wire codec and typed verdict run passed
73/73 (including nine fake-handler cases). The transport cases count
actual handler sends across 429, 503, redirect, timeouts before/after
headers, and bounded bodies with/without a declared length.
No network, provider account or live reviewer was exercised. A retained
recovery path must not treat Ready as authorization to retry on every
idle observation. The baseline ordinary unavailable path still closes
the rejected attempt by restoring existing world state.

### Rejected late reply and the browser clock

A null or unreadable review on the real late Ready route restores the
pre-turn clock and closes the rejected request. Three successive idle
observations perform one review and one GM dispatch total, without a
repair, repeated review, accepted turn or story row. This is not an
implementation of retaining the Ready for an explicit review retry.

The real approve/refuse browser-service test initially showed minute
485 during review, when the last accepted clock was 480. The game
screen now withholds a provisional Mortal clock under the same
lease-bound visibility decision as draft prose. It neither rereads a
snapshot nor mutates the aggregated state. After approval the UI gets
485; after refusal it gets 480. Both directed cases and all 37 focused
integration cases passed. This is the service projection, not a
qualification of every displayed field or a live-browser result.

### Bounded first provider pilot (not run)

First qualify inference, separately from an actual GM relay and Load:

| Synthetic case | Expected observation |
| --- | --- |
| «Переправа разрушена.»; the original and candidate keep it open and the report says no change | Completed digest-bound fail with the exact claim quoted, a `contradicted` finding, and a pointer to the unchanged canonical open state |
| «Ему приснилось, что переправа разрушена.»; the same original, candidate and report | Completed digest-bound pass with an explicit `nonasserted` finding quoting the dream clause; no invented consequence or requested mechanical change |

These stronger criteria apply to the synthetic pilot only. The production
contract still permits an empty pass, but it would not show that the model
understood the dream. An incomplete or invalid response, a bare pass or
generic refusal does not establish semantic discrimination. Use the same
canonical evidence in both packets, changing only the narrative. Request
explicit findings for the two target clauses without supplying their verdicts.
Set the real-model deadline and output/usage allowance separately from the
socketless fixture. Check actual outer request bytes after serialization and
check model context and output budgets separately; output reasoning can use
the allowance before any visible reply arrives.

Use one physical send per case. Do not retry an unavailable/uncertain
response or treat it as a semantic correction. Send only synthetic
fixture text and state, not a save or captured GM journals. Once an
authorized model snapshot and usage allowance are selected, record
the configured snapshot, returned model identifier if available,
fixture digest, structured verdict, count and wall time. A transport
identifier is only a diagnostic; the exact packet digest and fresh
engine ownership still bind acceptance. Neither storage settings nor
a test harness imply changes to account data retention. Do not
activate the ordinary reviewer from an offline result.

Then repeat a bounded real Mortal relay journey and normal cold Load
only after the opt-in gate and its independent review are ready.
Exercise an NPC consequence and a real world-object consequence, plus
a quiet control, without treating the example as a mandatory narrative.
Compare exact canonical consequences to the accepted presentation and
retained history, and preserve only summary evidence in Git.

### Typed ordinary review checkpoint

The bounded ordinary hook now consumes a typed verdict for an exact
candidate. Scripted fixtures parse at their own boundary; the detached
transport already returns the corresponding validated type. The game
still closes the readback fence after review, rejects the wrong digest,
and distinguishes no configured reviewer from a configured reviewer
returning no result. The four directed cases passed, as did the 41-case
focused integration run. The offline transport/codec/contract run
remains separately verified at 73 cases. No network or live reviewer
was used; runtime configuration and activation remain out of scope for
this checkpoint.

The earlier genuine offscreen acquisition and cold Load retain their
gameplay verification. Read-only inspection of that run's daemon proof
found the sole failed predicate was the error count changing from zero
to one. Both status/guard pairs matched the original owner and scoped
running/stopped lifecycle. The error was in reading the pending repair
file between real repair attempts, not in the terminal cleanup. Its
precise file-kind transition was not captured. The original live phase
is not reusable as certified continuation evidence.

### Explicit pilot component, offline integration plan

1. Drive a real ordinary turn with an explicit session-scoped pilot reviewer
   and a socketless HTTP handler. A bound completed reply may settle once;
   a foreign digest or unavailable HTTP reply must not settle or request GM
   repair. Count handler sends, GM dispatches and story rows.
2. Reuse the existing typed codec, detached packet and closing engine fence.
   Install the transport before the first turn; the caller owns its lifetime.
   Do not add a default launcher flag, credential discovery, endpoint override,
   file reader, authority cache or fallback that would expose a save to a
   provider before qualification. No transport is resolved for ordinary play.
3. Verify the narrow pilot category and the existing ordinary and offline
   transport controls. Keep the packet-coverage audit and live inference/relay
   separate; this is not permission to send real saves or activate the feature.

### Fresh dual-due relay preparation

The disposable `offscreen-dual-due` setup is separate from both earlier
exports. At minute 1921 it starts with authoritative world/faction
markers 1680/480; the setup itself creates no request and accepts no
turn. An ordinary-engine test authenticated the first signed snapshot
and observed one due cycle of each kind. A scripted quiet control
settled both markers to 1920. It proves that the fixture asks for both
evaluations, not that a live GM authored any particular consequence.

The native package preparer accepts the new mode explicitly. The seven
preparation stages, including guarded publication of local binaries,
actual export and closing verification, settled successfully in a fresh
local root. There was no relay launch, provider request or Git push.

A separate native client does not inherit the in-process pilot installer.
Qualify any explicit native reviewer activation with a socketless test
first; leave ordinary startup unchanged. Do not pass credentials in
argv or the shared launcher environment: those arguments are journaled
and that environment is reused by the bridge, daemon and helper. No
credential or provider path is configured by this preparation.

For the compact native test, the semantic reviewer checks only the claimed
and visible consequences against the supplied map, actor, project, clock
and report evidence. An actual ordinary-engine transport capture confirmed
that there is no explicit `current_location.json` document in this packet.
The engine protects that path against drift separately. Verify off-screen
status and persistence independently, from the player location and exact
actor/threat/project identities in local canonical state and after normal
Load. Do not credit the reviewer for determining the player's location or
force off-screen events into the visible narrative. Recheck the packet if a
later native startup path adds any new input.

For the live turn's own autosave, compare the accepted faction core and
project bytes against the matching ZIP entries, the manifest lengths and
hashes, and the canonical bytes after normal Load. Include world events
when the turn actually emits public news. The test-only
`verify_living_world_autosave` oracle verifies these joins for the exact
turn; it does not launch Save or Load. Separately assert the particular
changed project/faction IDs and fields, and the player's and NPC's actual
locations. No new Save/Load behavior or restrictions on player edits.

## Relay-only transport and storage evidence gap, 2026-12-29

The current owner explicitly requires the in-game GM relay, not direct model
providers. The ordinary opt-in console/browser relay, scoped detached verdict,
paged history, real crossing contradiction/repair and dream control, and
actual repeated off-screen living-world journeys now have later evidence in
`../1516-mortal-living-world/reviewer-activation-plan.md` and
`../1516-mortal-living-world/history-cursor-delivery-plan.md` (latest full
Firefox45 and exact cold Load at eeb0a6be). These do not by themselves close
the shared #1515 audit: the existing closing fence reads vehicles and effective
storage access, but the reviewer packet has no corresponding original or
candidate documents. The earlier transport/prose-only omission motivating
this shared work therefore does not have sufficient reviewer evidence.

T025 bounded correction: first extend the existing exact packet-domain test
with vehicle and effective storage-access original/candidate/absence cases
and extend actual ordinary vehicle-birth integration to require the two
surfaces. Observe RED. Reuse current authenticated original path selection and
per-operation detached capture; include transport/access DATA for current signed-present roots. The packet
codec distinguishes supplied signed absence from unobserved; the current source
manifest declares present file keys only for these two paths, so an absent root
remains explicitly unobserved. A new closed absence-observation family is
not required for the current canonical bootstrap (both roots are present), and
is not claimed by this change. They are audit-only evidence, not new living-world
event domains or new publication authority. Reuse existing closing fence
reads and compare the exact candidate. No new cache, source reconstruction
or state writes. Original owner, generation, request, snapshot and raw bytes
stay the dependency key, lifetime one existing operation/attempt, with fresh
original and closing checks. The optional reviewer-disabled route and
joint/diagnosis paths retain their existing scope. Unobserved must not be
represented as signed absence. Test real birth/quiet/readback/repair controls
and exact packet validation with selected official categories, sequentially
to respect the environment's observed OOM limit. Later separately qualify
the actual reviewer omission and nonasserted controls through the relay;
do not infer live semantic proof from scripted verdicts.

RED: existing packet category planned/executed 5 cases, current-location and
the two prior packet tests passed; vehicles and storage-access both failed
specifically at the current packet switch ("Unknown ordinary audit domain").
No skip, duplicate or timeout, owned cleanup complete, runner 14.260s. Unit
build 43.10s, 0 errors; global OOM counter unchanged at 8. The new real vehicle
birth assertion additionally compares both signed original roots and both
canonical readbacks to the actual fixture. No author commands/GM contract or
new event effects are needed: existing transport/storage definitions and the
reviewer's generic exact canonical-evidence, unobserved-uncertain rules
remain authoritative. This is a review evidence correction, not a new
vehicle/storage writer.

Integration RED on ed1ded3d after source review: expected new packet unit
5/5 PASS, but fresh final client and integration assemblies (identical
client SHA 18f5c810eb7e8ada9f889550140c5418f76c1fdca38cb22ce3f27b527e6435a2)
exposed a real selection mismatch. Gate ran 33 cases: 3 PASS, 30 FAIL
(3m30.029s, no timeout/skips/duplicates, cleanup complete; slice not run).
Vehicle-birth and other routes returned actual
`pending_turn_snapshot_reader_required_paths_invalid`:
`observed optional path is outside originalPathPresenceV1: game_state/misc/storage_access.json`.
The signed-present manifest path is not a member of the closed optional
absence-observation family. Do not alter that family or make missing roots
appear present; select explicitly declared present transport/access as
**required** paths in the same authenticated read, while leaving existing
optional event domains unchanged. This is an exact source-selection fix,
not a retry, ignored error, cache or relaxation. Unit packet verdict coverage
stays identical. Repeat the two impacted integration categories on the
corrected source, with sequential memory monitoring. The full result is
still unqualified until that run returns.

Corrected df4f1a5e built current client/integration exact SHA
bf150838a5df43d755a16876ac50748baf9181e6ae25b76d911140a4815c0f49;
both builds 0 errors (97.54s and 153.81s). The 33-case monolithic gate
then hit its existing six-minute descriptor budget (runner 382.534s,
exit124, cleanup complete, no TRX for the timed-out descriptor, second
descriptor unrun). No test PASS is inferred from that run. Global OOM
counter stayed at 8. Split unchanged member tests into four documented
bounded categories: basic gate (verdict/ordinary repair), late/recovered
repair, exact domain/transport readback, and browser draft presentation.
No test body removed or duplicated, no individual protective budget
increased. Keep distinct fixtures and sequential execution. First run
the directly changed domain-readback and slice categories; use separated
remaining categories for neighboring controls. No repeated same aggregate.

### T025 bounded evidence block verified, 2026-12-29

Fixed actual source selection at df4f1a5e, independently reviewed against
the exact required vs optional snapshot reader, with no change to the
closed signed-absence family, owner, report effects, ordinary opt-out,
joint/diagnosis paths or canonical writes. Catalog split d9c1f579 reviewed:
all 17 prior method selectors transferred exactly once, no unrelated
category object changed; 4/4/3/3 minute individual category budgets
replace the 6-minute monolithic descriptor. The two dedicated selections
retain all four areas; no hosted dispatch or aggregate suite.

Current exact corrected client DLL in production and integration output directories SHA256
bf150838a5df43d755a16876ac50748baf9181e6ae25b76d911140a4815c0f49.
Official domain-readback + slice 7/7 PASS (3 + 4), runner 136.633s.
The actual accepted vehicle birth test proves signed original vehicles,
effective access and exact settled canonical readbacks appear in the
reviewed packet (vehicle bytes genuinely differ); story/browser caption
and prior repair-withdrawal behavior remain correct. Adjacent three
categories 30/30 PASS: browser presentation 4 (93s), ordinary gate 12
(119s), late repair 14 (155s), runner 411.654s. All 37 integration
cases executed exactly once across these two separate successful runs,
complete owned cleanup, no duplicates, skips or timeouts. The earlier
integration RED and monolithic timed-out result remain separate evidence.
Packet unit category 5/5 GREEN (18.160s) on identical packet builder and
tests before the source-only required-path/fresh-read adjustments;
the actual current integration exercises those adjustments. No claim
that the older unit binary was the final integration binary.

Evidence TRX SHA256 (local raw only):
domain 24e91574249d7badab07e5ef68ac5e534704307bf7faa2bfaa0ad5d048303cb7;
slice c9d194b304d81ca0462678b041bf3e63f50942b8118c5116192d74c2fc56d46d;
browser 331af1de03f43d28a3ab7a9a57b5aa0123c1d52de1df3dffd8ab69af5b33108e;
gate cfe2d043e7f6d9134fb6732faf69045355d96914452e473d263ded91690f61d6;
late 80fecb7d1d51cc93d75ffe085b4859054fe0c8f0f36aaf66c914965bef7b6567.
Kernel-wide OOM counter remained 8 throughout sequential observed builds
and runs; no OOM attribution to the old timeout or any game PID.
No new cache or repeated mutable opening read; added required signed
original reads and fresh settled readback are necessary evidence, existing
closing fence matches the selected domains and must not be bypassed.
T025 is bounded DATA/capture/consumer qualification, not an independent
live model result. The original #1515 prose-only usable vehicle/storage
omission and legitimate nonasserted controls still require genuine
relay reviewer refusal and same-request repair on a fresh original.
Shared audit task remains unchecked until actual semantic evidence supports
it. Windows and arbitrary-size whole-turn data remain unqualified.

### T025 actual native semantic omission and same-request repair, 2026-12-29

Current exact remote source `656492fa3b92d18c0359526320c55d25a5cd85df`,
client DLL `bf150838a5df43d755a16876ac50748baf9181e6ae25b76d911140a4815c0f49`.
Bridge and receipt helper rebuilt sequentially (0 errors, 10.91s and 22.89s)
and both contain that exact client dependency. Fresh current scout seed,
zero validation issues, setup turn 41 is not an accepted GM turn. Real
console menu explicitly toggled reviewer false→true; ordinary player action
asked about a cart and private lockable storage. No provider API or scripted
review verdict; original and replacement reviewed by separately initialized
independent roles receiving only their own detached evidence.

The directed negative GM reply on turn 42 deliberately asserted ownership of
an operational cart, ability to ride, creation of private storage and full
access, while only the valid five-minute clock and output files changed.
Actual signed original/readback vehicle registry and storage access entries
were empty; original/readback map and location storage did not contain the
claimed entity. Independent first review FAIL, 23/23 documents, four exact
contradictions. The actual engine generated four `mortal_living_world_audit_disagreement`
issues and a full same-request resubmission at revision 1. At the repair cut,
original request, clock (480), map, vehicles, effective storage access and
story were byte-identical to pre-action; no false claim entered durable story.
The replacement removed the false claims, retaining the same quiet action and
five-minute clock advance, and described only further possible inquiry.
Independent second review on a new digest PASS 23/23 with nine findings,
including nonasserted future choices. Exactly two actual relay executions,
both exit 0, child exited and I/O drained, same input binding. Exactly one
accepted turn/story append, clock 480→485, map/vehicles/access unchanged;
no living-world report/receipt required and history absent before and after.
Both full proofs retained separately from the earlier test-only RED/GREEN.

Native driver strict PASS 582.784s; fresh player control, client/bridge/daemon
exit0, EOF and termios restored; daemon errors 0→0, one ordinary cooperative
shutdown, guardian ECHILD/no emergency/failure/deadline. A separate cold menu
Load of the actual 810,538-byte autosave42 restored 106/106 archive members
exactly, story, clock, location, world map, vehicles, storage access and
legitimate absence of history; no action or new acceptance, controlled fixture
stop after fresh player prompt (not a normal exit assertion). Initial cold
harness with TERM=dumb failed ANSI selection, preserved separately; fresh
corrected xterm-256color fixture passed without modifying original archive
or runtime. No new cache or authority change. Sequential modest seed avoided
another long-history run, keeping the distinct negative/repair mechanism
real. 116 native samples all OOM counter 8, minimum MemAvailable 3,790,736 KiB;
no memory-kill attribution to any prior failure. No native Windows claim.

Local evidence SHA256 (raw remains outside Git): probe
`3ec68af1f8c5f68f155e3e620960767794316c991ed6ce55a268c245c9a23cab`,
guardian `fdafbbdc179b5a84d115310d834b62f9a8acd443b4fbeae2cbe5c57d91c1c7fb`,
repair `0852eaedd338fd2c270baadae416a2deabb544b220270b10fdcd5b0bbc7ac706`,
original rollback witnesses `5a376598ecf6f2e9dc234aca28c1099be5cecb03c9a2a3345d1f0ea0c01f5d5e`,
independent verdicts `148d37e9dfb420f47b2fb8402b68e02e439771dd4f1cf366172f078530604a11`
and `d8a2e8f8ebf7dd98bfac06aeb3682659bd788275c95119b653600345f458af5c`,
packet digests `8e8753207f4077d5d60fdbf9728a485532122012173e380dde7142978e1eca58`
and `0ec9566e2b3f1f6002a1830835c10ee3e4865a956b38c22a078e4c550affa343`,
autosave `a97c87ba252618ea6e057a74d37a55d895da12d51178ee335ef92f56632e360c`,
cold outcome `a5ffeba9a780d27cdcefcc6aa3c7420a56a157b37f7aaf1d9b170cf5da7d9766`.
The two previous historical prose-only omission shapes now have actual
ordinary relay semantic refusal and full repair evidence in a combined cut.
A separate fresh matched first-attempt nonasserted transport/storage control
remains to be qualified; the replacement's options cannot substitute for it.
Shared full audit remains unchecked; no merge, closure, CI or separate API.

### T025 fresh first-attempt nonasserted control, 2026-12-29

On unchanged production source from 656492fa, with docs-only HEAD
27a24e90, current exact client DLL bf150838a5df43d755a16876ac50748baf9181e6ae25b76d911140a4815c0f49,
the previously proven immutable runtime/helper inventories were checked again
(707 runtime, 361 helper members; exact relay, driver and terminal pins).
A separate fresh scout seed had zero validation issues and no accepted GM
turn. The first fixture admission rejected a newline in the action before
any owner/request; corrected fresh phase admission preserved that failure.
This is not a retry of a consumed game action.

The player action explicitly imagined someday acquiring the named cart
and private lockable storage. The real GM response through the existing relay
described the dream as a future possibility, not an acquisition, and advanced
the clock five minutes. A distinct independent reviewer received the actual
detached packet only: PASS, 23/23 documents, 10 findings. Exact original and
readback vehicle/storage-access and map evidence showed no creation,
ownership, access or travel; three prospective choices were nonasserted.
Current location, vehicle registry, effective storage access and map were
byte-identical before and after. No repair: one actual relay execution,
exit 0, child exited and I/O drained, exactly one action and one accepted
story row, clock 480→485, typed valid NotRequired and no history before/after.

Strict native driver PASS 360.811s; ordinary console reviewer setting
false→true, fresh player control, one cooperative shutdown, all three
terminal processes exit 0, EOF and termios restored, guardian ECHILD with
zero emergency signals/failures and no deadline. All 72 system-memory observations from incomplete owned-process snapshots
retained OOM counter 8, minimum MemAvailable 3,760,712 KiB.
Separate ordinary cold Load of the actual 810,363-byte autosave restored
107/107 archived members exactly including story, canonical map,
location, vehicle/access data and the unchanged legitimate absence of
living-world history. Fresh player prompt, no further action, archive
unchanged, controlled fixture stop (143), terminal and termios restored.
No new cache/authority change; immutable deployment reuse avoids rebuilding,
new game/owner/request/packet remain independent; no hosted CI or API.
This completes the matched ordinary semantic control, not every joint
audit route, Windows, or arbitrary-size full-turn data.

Local evidence SHA256 (raw not committed):
probe `9fb6f414b9e22d1bf72c5aae68f63749fa8b1c24d39a8252eadea7c75a5f101a`,
guardian `fdafbbdc179b5a84d115310d834b62f9a8acd443b4fbeae2cbe5c57d91c1c7fb`,
packet digest `1772480ce416c8fdb3f99f7f4f48a60b0781d2333d6dfb1948ec22920f6ea8c3`,
independent verdict `9a20ed765c0abd0955f9fa64eaa5524247eb4330c03dba222edbbe7ea6ac1a26`,
autosave `020f0e6ce399ca4d6a24ef6c2e5c0ce3475e2e7b934799b288a38e07f4d7e9fb`,
cold result `cdd852bda23f1ec359bc6fa2b7e87c16329e6daf5e8e2681ff293d8f85482555`.
Shared full audit remains open pending current criteria reconciliation.


## Current delivery reconciliation, 2026-12-29

Source checkpoint 4a320f68027eb81ee7b226e252fe6f1cd18144c8 (production
unchanged from 656492fa). Directly re-read #1515/#1516 issue scopes and source.
The separate provider pathway originally proposed here is obsolete; this is
a reconciliation of the existing feature, not a new engine design or a claim
that every route is qualified.

| Gate | Current source / observed evidence | Disposition |
| --- | --- | --- |
| T2a setting and transport | `GameSettings.MortalIndependentReviewerEnabled` default false; shared console options and `BrowserClientSettingsService`; `ResolveOrdinaryLivingWorldReviewerAsync` captures the delegate at original admission; `MortalTurnAuditRelayTransport`, `MortalAuditBridgeChannel`, `BridgeHost.Reviewer`, role-specific worker. Exact native exchange/cancel/truncation/lost peer plus real ordinary activation and repeated Firefox ON/OFF/cursor/Load. | Linux bounded PASS; no API. |
| T2b platform | `MortalAuditBridgeChannel.ExchangeAsync` returns null outside Linux, requires original Linux supervisor record and `linux-fifo-v1`. | Windows production review unavailable; native qualification is not just missing tests. |
| T3a ordinary | `GameEngine.ValidationAndRepair.Part02` refreshes authenticated/candidate DATA, reviews before successful settlement outside the capture lease, rechecks exact dependencies and request/generation; `GameEngine.TurnLifecycle` final binding for generic, late and ordinary routes. Concrete fresh discrepancy permits one bounded ordinary replacement, uncertain/stale/unavailable holds. | Bounded official T025 5+37 cases; actual crossing and transport/store omission/repair and matched dream controls, exact cold Load. |
| T3 joint and held treatment | At accepted validation entry, completed/resumed joint paths may return before ordinary core. After canonical refresh a committed joint returns to joint post-publication validation. At ordinary settlement, `treatmentResourcePublicationTransaction != null` excludes ordinary reviewer. `CaptureCurrentMortalJointAuditPreviewAsync` has caller references in `GameEngineTurnLifecycleTests.JointAuditPreview.cs` only, not a production review dispatch. | Detached preview/rebuild and stale-source controls exist but selected production joint and held treatment are not reviewed. No broad T3 PASS. |
| T4 instructions/qualification | Daemon repair directive at `game_master_daemon.ps1` handles `mortal_living_world_audit_disagreement`: full response from restored original, quotes treated as DATA, no client-owned snapshot/history writes. Relay README explains separate role and history cursor. Existing targeted categories and actual controls are documented, including current T025 findings. | Retain existing ordinary controls; synchronize any changed joint/platform contract with role, prompts/examples/manifest and tests. Do not claim adequacy for all routes or model paraphrases. |

Evidence for T2a and T3a: [relay/setting qualification](../1516-mortal-living-world/reviewer-activation-plan.md),
[real crossing refusal/repair and control](../1516-mortal-living-world/live-crossing-role-audit.md),
[sequential multi-turn browser/console and cursors](../1516-mortal-living-world/history-cursor-delivery-plan.md),
and the two exact native T025 controls above. Tool/byte coverage and
semantic judgments are distinct: 23/23 supplied documents does not imply
all possible mechanics were modeled. Prompt-as-DATA is a role instruction;
arbitrary-language robustness, quoted-speech/prompt-as-DATA live controls
and broader joint packets are not inferred from it.

Next distinct engineering block: characterize the actual **selected, still
unpublished Mortal joint** candidate using the existing owner and preview.
First add a focused genuine integration RED for reviewer enabled on that
route (no test-injected preview substituting for normal dispatch). Keep the
current deterministic joint publication and reviewer-disabled control,
fresh source/candidate proof, same original identity and no replay of an
uncertain effect. The preview already releases attempt capabilities and the
lease before returning detached comparison DATA; use that boundary instead
of reviewing a committed state or adding a new cache. Inspect the actual
source/preview inventory for required living-world effects and visible
presentation before defining the packet; do not assume that its existing
semantic fingerprint contains all domain documents. A verdict is DATA, not
publication authority: only the existing fresh rebuild/equality fence and
owning publisher can settle the operation. Held or resumed already-published
outcomes require their own original proof; do not send them through ordinary
destructive repair. Review not enabled must retain existing behavior. A
native reviewer-on acceptance and refusal/control will be required before
claiming actual joint semantic support; keep modality and platform separate.
Windows reviewer transport has its own owner/PTY backend qualification;
native Windows is currently unavailable in the working environment.
No code, runtime, cache, test or authority change in this documentation-only
reconciliation. Reuse the identified preview DATA only within its original
attempt if later proven stable. No runtime performance/coverage claim follows
from this source review. Preserve historical failures and the open shared
audit boxes. No main merge or issue closure.

### T3 selected joint dispatch causal RED (WIP, 2026-12-29)

Test-only block. Existing real Stage43 joint-correction fixture now accepts
the same typed reviewer dependency used by the ordinary integration tests.
`GuaranteedTreatment_SelectedJointInvokesBoundReviewerBeforeCommonPublication`
uses the already qualified zero-cycle live caller, not an injected
`CaptureCurrentMortalJointAuditPreviewAsync` call. The genuine selected
joint must settle exactly once, and reviewer must have been invoked exactly
once before common settlement; its packet must bind turn 43 and include
original, candidate and visible narrative evidence. A typed test verdict
tests dispatch/order, not independent semantic quality or actual relay.
The separate new category `mortal-joint-audit-selected-reviewer` owns only
that exact method. No production code changed. Current fresh integration
build 0 errors / 157 warnings / 135.90 s, exact unchanged client dependency
bf150838a5df43d755a16876ac50748baf9181e6ae25b76d911140a4815c0f49.
Official PlanOnly selected one descriptor, one method/case, zero execution,
18.543 s, owned cleanup complete. Actual RED run is pending; no outcome
inferred. Prior selected fixture already proves original/common/story
lifecycle. No added cache, no duplicate fixture preparation inside the
case or new authority; an actual independent candidate check will require
detached current original/projection evidence and fresh comparison. Do not
blindly mark review as approved from a preview, and do not silently change
the underlying joint publisher, repair, held-treatment or recovery route.

Actual causal RED: one selected method/case executed, FAIL 1/1, no
skips/duplicates/timeout, full owned cleanup. Test 160.2549777 s,
official runner 185.8236972 s. Existing genuine selected Stage43 joint
fixture settled one common publication and completed its original story/
progression assertions. Failure is at JointAuditPreview.cs line 36
(`Assert.Equal(1, reviewed)`), actual 0; the preceding
`Assert.Equal(1, settled)` passed. This is the specific missing reviewer
dispatch on the selected corrected joint, not a compile/config/timeout
failure or a live model result. TRX SHA256
`9e29366f75dc4a3854d0a97627c7fb78ce2a42b0348659421a24b492b8e34964`;
local raw includes complete cleanup and current original evidence. Global
OOM counter observed 8 before/after the serial build and run. Need source
and packet design/review before GREEN; no production edit yet.

Independent RED source/outcome review confirmed the actual dispatch omission,
prior successful selected joint settlement, 1/1 failed and both cleanup
flags; no preview observer or reviewer invocation was injected by the case.
The current preview's semantic JSON contains resource/effect/wound/companion
plan after-images and read-only narrative occurrences, not full original
world/scene/transport DATA. The joint common input explicitly adds the
history successor; current `MortalJointLivingWorldContribution` owns signed
source and opening guards but validates all actual domain effects after
common commit. `plan.BeforeImages` are guarded prepublication bytes, never
the signed pre-turn originals. For the next block, prove the candidate
from the exact common writer's projected members plus only those retained
unchanged guarded roots; capture original from its actual signed source
with explicit absence/unobserved status. In particular the source's
default joint capture lacks signed current-location, transport and
unreported item-index surfaces. No projected values may be guessed from
prose or mislabeled as a settled readback. Reuse the existing unattempted
preview close and fresh common rebuild; create no authority by serialization.

### T3 selected joint projected review implementation WIP

The selected ordinary reviewer dependency is passed into the actual
selected joint canonical refresh. Existing unattempted preview builds
detached evidence and closes every attempt/lease before calling the
reviewer. The common publisher requires a one-use approved exact digest,
and the fresh rebuild recomputes the same packet and compares along with
the existing narrative, plan, inventory, progression and allocation DATA.
A nonpass, missing or foreign verdict holds the original; no new common
publication or destructive ordinary rollback is authorized. The selected
historical interface resume cannot supply current N/projection, so if
review is enabled (or the current process retains a review preview) it
holds; disabled resume and already committed outcome recovery remain
separate existing routes. Do not infer persistent review decision across
an application restart/config change, general joint repair or held
treatment qualification from this block.

Projection reuses the common exact writer's write/delete DATA composition
and serializer, without taking the common receipt. The packet exposes
existing signed original living-world domains from the contribution and
other exact selected signed roots from the current reader, projected
common state from the actual write cohort + sealed untouched before-images
(or fresh audit-only reads rechecked by digest). Unobserved originals
are unavailable rather than absence. Scope is bounded living world,
selected projected mechanics members, scene/item/transport/access and
visible presentation, not proof of every arbitrary unchanged domain.
Common member digest inventory also covers control/deletes without
disclosing internal command bodies; the future generated completion
marker is not projected. Frozen planned progression after common is
separately labeled; the prior schedule is not a final readback. The existing
history wire's readback.history section is explicitly labeled projected
here. No separate API or new cache/authority. Recompute once in the fresh
lease, no repeated review; immutable history and guarded byte copies have
cost and no runtime speedup or 1GiB combined-turn claim at this stage.

Independent initial review found the selected historical I resume bypass;
a local guard now holds before resuming if selected, and publisher checks
one-use approved digest. Follow-up review and actual tests still pending.
Extended positive oracle compares authenticated originals and projected
candidate digest inventory at the actual settled-common-before-progression
checkpoint, acquires a new lease during reviewer, and controls unavailable,
wrong digest, fail and narrative drift in separate single-case categories.
Previous causal RED remains historical. No new successful run yet.

### First selected joint dispatch GREEN (bounded)

At 0c3360cd0677ae386e9e20ff23a3c56dd9414060 the exact current main and
integration-deployed client DLL match SHA256
`e83630835ac6b2a2743a5ce4618cca7324109039742b83bb1f0a9b87bf07ad48`.
Final serial main build 154.27s, 22 warnings, 0 errors. First final
integration rebuild failed at csc 137 after 255.30s; global OOM counter
8→9 confirms memory pressure, not a game test result. Removed only a
verified redundant 707-file deployment (115,279,359 bytes, same hashes
and modes, retained duplicate in the prior owning package). Rebuilt the
same integration sources sequentially with compiler-process
DOTNET_GCHeapHardLimit=0xB0000000: 187.86s, 157 warnings, 0 errors,
global OOM unchanged at 9. No game/save-file limits changed.

Official positive `mortal-joint-audit-selected-reviewer -NoBuild`:
one exact case PASS, 234.421s (runner 273.083s), zero duplicates/skips/
timeouts, complete owned cleanup. TRX SHA256
`1e019a8584c34264a7fc6a857a76181b431dc97523bfab44d1bfb6cb32080002`.
Genuine selected Stage43 fixture now invokes the typed reviewer once
before the one common settlement; fresh reviewer-accessed lease, exact
authenticated map/clock original and actual projected audit-file inventory
presence/SHA256 at common readback before progression verified (not every
internal commonMemberImages control/delete checksum), original end-of-turn
story/progression/repeat assertions complete. This resolves the specific
dispatch RED, not native role, held treatment, restart/config persistence,
paged nonempty history, or every semantic case. Cost increased compared
with old no-review RED (160.255s), an expected real preview+rebuild
rather than a speedup. Unavailable, foreign digest, semantic refusal,
narrative drift and disabled controls are separate pending checks.

Independent outcome review confirmed the exact TRX counts, typed callback/
real settlement and turn43 story, fresh lease, cleanup and the scoped
projected audit-file digest checks. No operation-level matched timing was
available: the RED/positive durations are separate runs and do not isolate
preview/rebuild cost. Compiler exit137 and successful bounded rebuild logs
were independently verified; kernel OOM8→9 was directly observed by the
executing root between the serial failed-build checks.

### Separate selected-joint refusal and existing preview controls

On the same source and exact deployed client/test build, run sequentially
in bounded categories (no overlapping tests/builds). Each exact case reported runner PASS, one selected and executed,
no skips, duplicates or timeout, owned cleanup complete. Independent
outcome review invalidated the drift oracle (see below). Global OOM counter stayed 9; no new csc/runtime OOM in these runs.

| Control | Case seconds | Official runner seconds | Local TRX SHA256 |
| --- | ---: | ---: | --- |
| Unavailable typed reviewer | 96.993 | 133.137 | a95b44133394a2e21fa185de266b7134436d0986fc268b4bf707709a796e1788 |
| Foreign digest | 112.258 | 137.804 | c3498cab31442898557ca8a805a66b1bdcf58343bea4ca06a4fa0f377af3be9d |
| Typed semantic FAIL | 98.839 | 133.345 | 568a0c730078194871632d9bfb4f622cc346c3f29fcad78addeb9639a256bb00 |
| Narrative drift attempt — invalid oracle | 119.282 | 155.591 | f5e3adc1e6a2d37cc58239cd41335c00bdc1136e89351a3038edd4cf39770f8c |
| Existing explicit-preview lifecycle (no configured reviewer) | 301.348 | 335.164 | 124f2b99c0a4b2d466115b9d453afa311f1d4acf665c33221000adee3e8272ae |

The first three real Stage43 fixtures invoked one typed callback, held at
turn42 and observed zero common settlements and exactly unchanged protected
bytes (story, resource state/history, player wound, wound identity/history,
progression, original input/manifest). The drift attempt was a false GREEN: JSON parsing threw on the actual UTF-8
BOM before mutation/return, and production treated it as unavailable. It is
not counted as a distinct drift proof. The test-only correction decodes the
canonical BOM, checks mutation and callback completion and retained changed
bytes. The corrected case was rerun from clean remote source 7df5ffb3
after cloud recovery and a fresh serial build: 1/1 PASS, 117.335s case /
147.881s official runner, no skip, duplicate, timeout or incomplete cleanup.
TRX SHA256 e139570237681d2fbe74f011823ac88312b14b189fbf397ae68cedbc569991b6.
Main and integration client DLLs matched exactly
(7cce3f25a13ce75a37ff39c0e9264017f266257d8c67bfb859d69c33a96224ca).
The actual bound PASS callback returned, wrote distinct narrative bytes and
the hold retained those bytes and all nine protected inputs, at turn42
with zero common settlements. The observed admission issue was
`joint_interface_ready_submitted_source_changed: output/narrative_response.json`;
this qualifies the earlier submitted-source fence, not the later exact
projected-packet comparator. Independent outcome review confirmed the actual owner returned without an outer
failure or observer failure and the preceding fence, not a swallowed reviewer
exception. This is a separate measured run, not a speedup comparison. All four serial build projects succeeded,
and the fresh environment's OOM counter stayed 0; no inference about why
the preceding environment disappeared.
The existing preview test still closed/rebuilt the actual unattempted
candidate and published once with no production reviewer selected. This is
not proof of an automatic disabled route across a cold restart or a
persisted reviewer decision. Together with the previous positive, six distinct
controls have causal PASS evidence; the superseded drift attempt remains
an invalid oracle, not an additional proof. Scoped
integration only, no live detached model result.

Next target: the exact existing published-interface-before-canonical-attempt
checkpoint, before a review packet/digest is captured. Interrupt an actual
selected ON joint here and reopen the same persisted pending original with
reviewer OFF and no injected callback; assert hold or require a fresh
approved bound decision before common publication. Compare to an always-OFF
control at the same checkpoint. The previous guard consults current
reviewer or retained in-process digest, so do not infer persisted admission
from same-process tests. If the causal replay passes, preserve unchanged
behavior; otherwise bind the selection to the authenticated original
owner, not an external provider, stale approval or global setting lock.
No whole restart/semantic/native qualification until observed. Compiler
recovery used both verified duplicate removal and GC heap limit; not
evidence that either one singly suffices.

### Interrupted selected joint: actual baseline observation (WIP)

At 053eaa73, the recovered isolated integration compile succeeded (157
warnings, no errors, 220.39s, compiler-only heap limit 3.75 GiB;
the 2.75 GiB cap had produced managed Roslyn OOM). The two sequential
runtime cases both reached the actual new owner and completed original turn
43 with owned terminal cleanup. The ON-to-OFF case thus exhibits the
unreviewed completion; the always-OFF case is the intended control.
Both initial assertions failed at the same incorrect Boolean oracle:
the late caller returns true for HeldBlocked, false for Completed to
continue the normal loop. The actual diagnostics captured entered=true,
handled=false, actualTurn=43 with the exact completion log in both cases.
Official runner walls 208.820s and 192.672s; each 1 executed, 0 passed,
no skips, duplicates, timeout or incomplete cleanup; kernel OOM remained
0. The fixture now asserts turn before the hold Boolean and verifies the
exact hold reason or successful completion log, then all protected bytes
or story/input settlement. Rerun the pair before changing production.
Do not count the prior pair as accepted regression tests.

If corrected RED and OFF control confirm the gap, persist the already
resolved review selection at the exact Prepared interface owner before
Published, include it in both closed record fingerprints, let Published
retain it, and refuse selected historical pre-common resume without a
current approved review. Distinguish explicit OFF in the new record from
old observation formats; do not treat selection as a verdict, change
global preference, rerun the reviewer on already-settled mechanics or
reconstruct stale approval. No new cache or external read: selection is
the same resolved admission Boolean already in the production invocation;
the existing durable publication/recheck and lease fences remain. No
additional full-source proof is needed for the single Boolean. Legacy
interface-format and ordinary disabled paths require explicit tests.

The corrected baseline pair on 904bd9ef confirmed causal RED and the
matched OFF control: ON initially selected, then new owner OFF, runtime
advanced to 43 (expected 42) with exact once-only completion diagnostics.
OFF from the start completed 43, story changed and old input removed.
One test each: 0/1 and 1/1, walls 232.590s and 243.894s, no timeout or
duplicate, owned cleanup complete. TRX local SHA256:
f29d50751c821b27fcadcf8c5c585601b8d191a9a711fc3071931eb8ff014b6b and
c9ccd329baebce8a44918382c95796e9deeceea1416f4252483e94178fc0d7a8.
Compiler-only cap isolated rebuild 196.24s, 157 warnings, 0 errors;
kernel OOM count 0. This proves a stable admitted request defect, not a
memory failure and not a live detached reviewer run.

WIP correction: version 2 computed interface record has a mandatory
boolean `reviewRequired`; both record and computed-result seals cover
it. The actual production composer supplies the already resolved
per-invocation selection before Prepared, and Published copies it; the
initial in-process reuse must agree. The historical resume refuses true
even when present config is OFF, and refuses an unknown unmarked v1
pending record rather than inferring OFF. Completed/common readback and
genuine pre-interface legacy checkpoint routes retain their existing
validation and parsing. Explicit false may use the existing resumed
owner with no current reviewer. The marker never contains verdict data
or authorizes a new review, replay, or common take. It does not change
the player's preference or save sizes; it is part of the existing
bound DATA and lease, not a new file/cache. Codecs test true/false and
unmarked phases, malformed/digest changes, and actual interrupted tests
check the persisted selection. Independent source review and all new
post-change builds/runs remain pending.

### T3 selected admission verification and neighboring next-turn RED (2026-12-29)

Verified clean exact source `4d018ad998ba5b3b8265523053e109d7f430f2e9`
(tree `b691838f932df47ba16155b7a9312a721f146e52`). Seven serial builds
succeeded (no errors); client and deployed test-client DLL SHA256
`95af331d2fb2a07e82464739b863f45955e3955a910e2e61f9dbc39c0aa133a5`.
Compiler-only managed-heap budget; no game/save cap. Typed codec 23/23,
actual selected interrupted ON→OFF 1/1 (turn42, exact
`joint_audit_selected_resume_requires_current_review`, twelve protected
files unchanged), always OFF 1/1 (turn43, story changed, input absent),
fresh selected typed 1/1 (one review before common, current original
and projected member digests equal to settlement). Four official TRX
SHA256s in this order:
`748fb5df230c7386ba188a415f2158aa7734deeaae4a33776db315897ef67252`,
`840fe845c78c08b9fbd321c0f0faa49b11d75cdfe8b089fe1f1e9f4bda3bf52b`,
`73421581915f1afd37a2b028440ff774634a71c1181bb3645c6027bf254e3724`,
`eb28d0b6ae4d4fe6e9b0bf5014cb92117840923ba5a202fb7b0f36f753c767f7`.
Independent outcome reviewed exact source and 26/26 unique executed
cases, zero skips/timeouts/duplicates, both cleanup flags true.

Six neighboring categories on the same clean revision: narrative policy
source 29/29, legacy-current 1/2, unavailable 1/1, wrong digest 1/1,
FAIL verdict 1/1, submitted source drift 1/1. Total 34 PASS / 1 FAIL,
zero skip/duplicate/timeout; both cleanup flags true for all.
TRX hashes respectively:
`9179721428bc09abccfb01e28a745fdf182988aa7c95bd7cc454bcd7fdf135d9`,
`a218821588b31ffa6e41e5e933705dac503f8c01413181347c38f7ed2343b9ba`,
`676892bb3e3b1be3c4ca82b3ee12fd8f81dc44b8c6f13e9863459b531d898a60`,
`8cade58d8f70765e29dac276422409852f0235e9b3570f71c0f01276dfd041aa`,
`b67749575d215ae5b60cd797923a2b56d536575201620d0c46a97a49ce8b4920`,
`89d3227b425abade535145e3c0712f0dd9cc9e32c7c4bda2be63a21f16325fa2`.
All six serial runs recorded current kernel oom_kill=0.
The real legacy committed-cold consumer passed. The failed existing
`GuaranteedTreatment_NewOrdinaryOriginalUsesPriorMarkerSourceInsteadOfCachedData`
completed turn43 and its inert replay/byte oracles, then attempted actual
new ordinary Stage44. It failed in `CaptureOrdinaryCanonicalRead`
with “Ordinary pre-send refuses an orphan snapshot directory.”
The joint terminal common cleanup deletes the exact signed file cohort
and other markers but does not prune directory structure. The ordinary
pre-send guard correctly refuses an orphan namespace; do not weaken it.
Investigate precise empty-structure cleanup on the already-owned physical
lease after proven byte publication/journal recovery, preserve foreign
members and unknown directories, and separately qualify any interruption
at that boundary. No new cache, no repeated heavy proofs or destructive
fallback. This is a new uncovered actual consumer failure, not an OOM,
model outcome, or proof of a newly introduced regression. Same-original
current ON→ON successful recovery and actual native selected joint relay
remain open. Do not claim all joint settlement paths have been qualified.

The first bounded product trial used the already-existing nonrecursive
empty-directory normalization after the verified committed byte cohort.
Actual Stage44 passed, but the previously passing genuine committed-cold
child held after turn43/story settlement (2 cases: 1 PASS / 1 FAIL;
TRX `b5d8dbf50b874d28e2067d8c70aea1f52374ca0cafa5fb4f6415f4b7e5e2541b`).
Test-only cold logger diagnosis, unchanged product, reproduced the cold
refusal (TRX
`60eccdb9e8370f873f556b060476f98ae2df14bc0bcf082907e40bb4398b313e`):
`Mutation requires a freshly verified source operation.` The independent
source review verified that the earlier byte publication consumes its
verification, and the exact after-image reads open a fresh DATA segment;
the structural mutation needs its own current fence. Do not suppress
that refusal by clearing or suspending source tracking.

The second bounded product trial verifies that current segment immediately
before normal empty-directory mutation, under the same owning lease, then
requires absence of the fixed snapshot root and unchanged generation,
session and turn. No new cache; the fresh after-image segment proof is
required, not repeated redundant work. The existing helper refuses a
nonempty tree and removes empty paths nonrecursively, never authorizing
foreign file deletion. The ordinary pre-send guard is byte-identical.
The cold diagnostic logger reports failures without altering its oracles.

Official second trial exited 0: both actual cases PASS (new Stage44
158.257s, genuine legacy committed-cold 184.063s, runner 370.103s);
no duplicates/skips/timeout, complete selection, both cleanup flags true.
Clean parent 4d018ad9 plus three local paths, runner fingerprint
`02A5E8BC5A037D7D057E4CFBA115AFD069F7FC742975DE67D1C10CB07BD9C569`,
TRX SHA256
`01443d6a63273701592d5b0d93a1f8a88cc78a4094d7b21408f054cb1979373f`.
Final client build 149.37s (22 warnings, 0 errors), incremental test
deployment 2.66s (0 warnings/errors); identical client and integration
client DLL SHA256
`8087b0761d1fe78394d8a295b6cf28c70d0b26054f6097b0047447e8d14bda7b`.
No increase in kernel oom_kill (0); all work serial, no game heap cap.
This fixes the bounded ordinary next-turn and actual committed-cold
controls, not every interruption. Specifically the process-loss boundary
after committed file deletion and before prune still requires a genuine
deterministic cut and fresh owner: prove original/input/ready absent and
one unchanged settled story/mechanics outcome, then attempt actual new
ordinary pre-send without replaying the old GM action. Do not grant
deletion authority from a missing original or classify a foreign tree as
debris. Native Windows sharing and browser/actual relay joint remain
unqualified by this pair.

### Actual process loss after committed joint byte cleanup (bounded checkpoint)

On 29 Dec, the original dedicated native
`fr063-joint-cleanup-abrupt-next-turn` test proved the remaining defect.
A real first process exited 73 after the verified committed member cohort,
no active journal, empty pending snapshot root, and exactly one settled
turn43 story suffix. A separate fresh process adopted turn43, preserved the
retained images, and then actual Stage44 failed with
`Ordinary pre-send refuses an orphan snapshot directory.`
The official 0/1 RED had no category timeout or duplicate, and complete
owned cleanup; TRX SHA256
`c20f20f13eb15ee2dd17271f058ba2d4af643664c20886b20a23ecd29a624020`,
source parent 5f823f5a / seven local preparation paths / fingerprint
`B8CC971A4E94DBECFB25668BF74F25A814A242155C1AAF48F91E94FA78064D01`.

The correction retains a closed private runtime receipt in the same
trusted-local atomic file publication that retires the exact signed byte
cohort; the receipt path is fixed outside the game session and archives.
The original owner uses its already verified afterimages; a separate
ordinary mutable owner rereads the recorded exact absent paths, retained
digests, mandatory marker footprint, story and generation. It prunes
only the fixed empty snapshot structure, nonrecursively, then retires
the receipt using its own exact atomic decision. No saved marker alone
licenses deletion, no old GM request is replayed, no foreign byte is
deleted, and the ordinary orphan guard is unchanged. Public byte reads
continue without granting structural mutation authority; physical ordinary
mutation/replacement and direct Stage entry resolve this narrowly scoped
debt. A receipt after partial prune remains eligible for exact recovery,
but the second physical interruption point has not yet been tested.
The original producer has one additional pass hashing already captured
retained bytes and the retirement uses one additional single-member
publication. Cold ordinary hashes use the existing streaming reader; no
cache or artificial save size cap was added.

The first receipt trial built both projects but its first native process
hit the existing 45s protective child deadline and was killed by the
test parent (exit137, no witness); this is not an OOM or a second causal
orphan RED. Official TRX SHA256
`76e501b6eb508fe6e922cd8c2728ee1ab9c3011608013a5f7e105366e9cc8a73`.
Independent source review identified the redundant global read probe,
the need to preserve public read-quiescence, the existing BOM marker
codec and complete mandatory receipt inventory, and replacement failure
classification. The fenced trial removed the probe, retained exact
current afterimages and the original orphan refusal, and uses no
unclassified publication retry for the two receipt decisions.

Verified serial Linux fenced trial on parent 5f823f5a + 11 local paths:
fingerprint `23DF6A9C74250EB9BE56D9A0462FF583707487782DC0115D312796B1B28EDCBE`.
Client build 164.52s (22 warnings, 0 errors), integration 186.80s
(157 warnings, 0 errors); actual deployed client DLL SHA256
`3676cff6e6f541af53bcaf2c06e9fd17c2e9494286ff11658bf6eeb063f1b052`.
Native dedicated 1/1 PASS, 211.514s case / 243.857s runner, TRX SHA256
`50bfbfcb1c26ed3552b0cf51d9e9d906530abb226c1c0319464b22c5980d9427`.
First child PID425 / parent377 exact receipt witness + deliberate exit73;
fresh distinct PID443 exit0, both EOF, no timeout, no failure. Cold public
read, unchanged retained hashes, old receipt/root absence, exact original
story digest and new signed Stage44 all passed. Independent outcome
review confirmed this is a newly **staged**, not accepted, turn44.
Existing normal pair `fr063-joint-interface-legacy-current` also PASS
2/2 (196.879s and 204.056s; runner434.712s), same source fingerprint,
TRX SHA256
`de57f60b222a50df2cec17bdbcff96668f96b1d4ccb04b3e5934e2fd092bce2d`.
Both official executions complete, no skips/duplicates/timeouts; no
increase in current kernel oom_kill (0), and no game heap cap.
The normal pair is not a full qualification of the receipt recovery path.

Remaining bounded evidence: actual cut after prune before retirement,
pre-commit rollback (no eligible receipt), changed-generation/foreign
tree/malformed receipt controls and old orphan refusal, actual direct
bound Stage as first mutable entry (the current fresh test first acquires
ordinary mutation), Save/Load/creation with outstanding private debt,
and Windows. An absent pre-Stage probe followed by a concurrent original
journal completion must still preserve the existing guard; a claim of
automatic direct concurrent recovery needs its own evidence. The native
selected joint relay with independent reviewer and fresh same-original
review recovery remain separate. No issue closure or full live/1GiB claim.

### Follow-up guards, post-prune interruption, and ordinary cold adoption

On the clean published parent 8971f177, both existing guards passed:
`mortal-loaded-canonical-data` 35/35 (runner 39.958s; TRX SHA256
`5773f013ce48a32219509da99cc62e86502120f7d3bd621e78b43774a122da17`)
and `mortal-ordinary-pre-send-data` 30/30 (44.355s;
`a138ce47eeec6da05bbc3e34994398c0d6bbec26b5c9efaeee8077d7747c896c`).
Unit build 99.28s, 48 warnings, zero errors, matching deployed client DLL
`3676cff6e6f541af53bcaf2c06e9fd17c2e9494286ff11658bf6eeb063f1b052`.
Both runners pinned clean parent; no duplicate/skip/timeout, owned cleanup
complete.

Added a test-only checkpoint immediately after validated empty structure
prune and current-generation check, but before receipt retirement. No
new product decision or replay path. Official
`fr063-joint-cleanup-abrupt-after-prune` 1/1 PASS, 214.150s case /
247.032s runner, TRX SHA256
`c94a816a22f691ffe6d4f0020781ede5b7a22d61ad56dc92b7380bedea6861c8`,
parent 8971f177 + 6 local paths fingerprint
`4FD4176647919797A42583C715D06DF5CC6BE5564E3EB78EE8C77B1DB12245AA`.
Client 240.24s (22 warnings/0 errors), IT 212.68s (157/0), matching
deployed DLL SHA256
`99b50cfb30093e96130dd36ee201ddb3a0ca338ca90132ec259788493e260e53`.
PID416 deliberately exited73 with actual absent old root, exact retained
receipt and no active byte journal; distinct PID434 exited0, same
settled story digest, exact signed artifacts/retained images,
actual fresh Stage44, no replay. Both observed EOF, no child or category
timeout; owned cleanup complete.

The first attempted cold "Stage-first" variant deliberately asserted
receipt/root before Stage, but actual production story adoption had
already retired them (0/1, setup assertion, not a Stage failure;
TRX `3253dcb58452b5a3848991e60d33aba44889c319a0b64d1c326ece104bcc783e`).
Source tracing confirmed that actual Bind invokes ReadLatestTurnAsync
under its own ordinary canonical lease; no artificial tuple adoption
or disabling of that lease is justified. The corrected variant asserts
read-quiescence refresh retains the receipt, actual story-derived Bind
retires it, and direct Stage runs with no previous late-idle processing.
A first retry hit the existing 45s child test deadline, parent kill137,
no cut witness and no OOM (TRX
`922ef6ea3ea6acca70b8795f09e9e31275ce1a01c4c1d8be8b4344c3bc6881e5`).
Only the new joint-abrupt child harness uses a finite 90s deadline;
all other child defaults and game/category budgets remain unchanged.
The timed successful retry measured actual first child 47.612s (thus
exceeding the old fixture threshold), second 10.003s. No unknown
command was replayed.

Official `fr063-joint-cleanup-adoption-direct-stage` 1/1 PASS,
239.980s case / 275.723s runner; exact final source parent8971f177
+ 8 local paths fingerprint
`6FDAA71D90063CAD1A49A4EDE8E4B7D916E564B874A8A80839556A850DDBC6AF`,
TRX SHA256
`00efa63b47019e232b911a94ec1a6d6aecb005495b54fc06b5468d4b9f226397`.
IT-only rebuild 242.44s, 157 warnings/0 errors, unchanged product
DLL from the prior post-prune build. Real PID312 exit73 with old empty
root/receipt, PID328 exit0 with matching story digest, actual read-only
refresh followed by real Bind and Stage44, no late-idle handler, no
failure, both EOF, no timeout/duplication/skip, complete owned cleanup.
All current runs serial, kernel oom_kill remained 0, no game heap cap.
These are extra bounded tests and a test hook, not a new production fix.
They do not claim that a cold Stage is the first mutable entry: genuine
cold story adoption settles the receipt before it.

Remaining focused controls: foreign bytes/changed receipt generation
and malformed inventory, precommit rollback, actual Save/Load/creation
with pending receipt (ordinary menu catalogue itself takes a mutable
lease, so record actual first entry; exercise replacement-first separately
using an existing fixture path), broader living-world selected-reviewer
recovery/native relay, Windows. No issue closure or full 1GiB claim.

### Genuine cold receipt refusals

Official `fr063-joint-cleanup-cold-receipt-refusals` passed 1/1,
249.589s test / 282.679s runner, parent dc3cb3dc + 3 local test paths,
fingerprint `BEDBF10D797B8346DC1690080EA345DB05E98A9067C1CD0E3D5E97FDEE821420`,
TRX SHA256
`fd9baefc7987f43c5a4c0fafe0584fbdfe220cd7c91a489984f0bcfb78d5b049`.
Integration build 231.14s, 157 warnings, zero errors, unchanged deployed
client DLL `99b50cfb30093e96130dd36ee201ddb3a0ca338ca90132ec259788493e260e53`.
First child PID320 / parent265 deliberate exit73 before pruning,
50.213s, exact receipt and committed images. Distinct fresh PID337
refused three real independent mutable acquisition attempts on its
disposable native fixture: foreign file in the old snapshot tree,
changed receipt generation, and malformed receipt inventory.
Refusal reasons were respectively
`Private joint cleanup contains new or unknown snapshot content.`,
`Private joint cleanup receipt belongs to another generation.`, and
`Invalid private joint cleanup inventory.` Each preserved the exact
test-observed receipt bytes, foreign file (where applicable), generation,
settled story, retained images and signed absences, with no active byte
journal. Only deliberate test-owned changes were restored between
controls; no production override. Actual legitimate recovery then
retired the original receipt and staged a distinct turn44 without
replaying turn43; same settled story hash
`4856153AF4481813C8026CF4051DCA9241DB79DB07A1F7A7B808E292EA1CC619`.
PID337 exited0 at 11.615s; both children EOF, no timeout, no skipped or
duplicate tests, complete owned cleanup, OOM counter remained0, no game
heap cap. This is exact negative and positive recovery evidence, not a
claim of protection against deliberate modification by the save owner.
Precommit rollback and actual Save/Load/creation remain separate tests.

### Real precommit process loss and exact rollback

Official `fr063-joint-cleanup-precommit-receipt-rollback` passed 1/1
(336.217s case / 375.698s runner), parent 9b2e957e + 3 test paths,
fingerprint `368AD1BEA677EFAAE219C53EA1A76E53FCA1D1933944398001E948644B347F0E`,
TRX SHA256 `e7c482b1c9ac1ace56cd3c24322f3372ec19cb76ea5ba7a9d1320916b83854dc`.
Integration build 251.12s, 157 warnings, zero errors; no product edit.
Real PID355 / parent299 exited73 at the actual publisher's CommitStaged
phase, before replacing active intent with the committed decision.
Physically present receipt, active journal Committed=false, staged
commit Committed=true, same transaction and exact member path/images.
The fresh distinct PID372 acquired an ordinary mutable lease using
the existing journal recovery. It restored **all 142 exact before
members**, including absent receipt, prior original artifacts, and
unchanged generation and already-settled story. No active/commit
journal remained; actual production adoption and late reconciliation
then retired the exact recovered joint original without duplicating
its story/mechanics, and staged signed turn44. Exact same story hash
`DED4076E746C606D6A44E6BA9D18A3947113DE19DC121F9B2FC29B671F4DA311`.
Child elapsed 55.652s and 62.842s within scoped90s fixture ceiling;
exit73/0, both EOF, no failure, duplicate, underfill, skip or timeout,
complete owned cleanup, oom_kill0. The original byte journal's existing
uncommitted rollback, not a new receipt-specific rollback or replay,
proved the decision boundary. Actual Save/Load/creation and wider
selected reviewer work remain separate.

### Save as first recovery consumer and actual cold Load

Official `fr063-joint-cleanup-cold-save-load` 1/1 PASS (239.871s
case / 271.936s runner), parent36f36b06 +3 test paths fingerprint
`DDAED60EB6D7C35ED9F24459700954064CEF57C0E843CC6BF1A53ECB83C3DB21`,
TRX SHA256 `65193987bec9570b3a3496d8ec440406fc1ba59682b740481a4fc41cd180b840`.
IT build240.41s, 157 warnings, zero errors, unchanged deployed product
DLL SHA256
`99b50cfb30093e96130dd36ee201ddb3a0ca338ca90132ec259788493e260e53`.
Actual PID359 (parent306) exit73 at exact before-prune cut; receipt and
old empty structure present. Separate fresh PID377 read-quiescence
refresh left receipt/root intact, then real SaveGameAsync was first
ordinary mutable consumer (no Bind, explicit recovery, catalog or
late-idle). Save succeeded and retired receipt/root; original
generation eb019ddb54334f7b8bbecd966e712187 unchanged, exact story
and retained wound/mechanics/projection images, all prior archives
preserved. The unique actual archive hash
`80F293D37DED9502FF7179EA1B8D4C4540C6F3EAFD0D08A8DA6960470829E3F6`;
exact relevant archived images and no private runtime/receipt/snapshot
entries. Third distinct process PID389 performed actual
LoadSelectedSaveAndRebindRuntimeAsync from known saved archive,
committed replacement generation b2d0df3dab2f4dce901a419d0f481c28,
same accepted turn43 and exact retained images; actual new signed
Stage44 succeeded with no old request replay. Exact story hash
`0A879FC023EF27612A91AA1CAEC1943D9D8E1C7CA469AA0B09CD8563920A6FC8`
across all three. Child exit73/0/0, elapsed47.625/3.045/12.119s,
both EOF per child, no timeout/skip/duplicate, owned cleanup complete,
kernel oom_kill0. No game heap cap or product changes. This qualifies
Save first and subsequent ordinary cold Load of that result, not
replacement-first with outstanding receipt or every catalog/creation
entry, and not broader Windows or full 1GiB qualification.

### Selected joint: new current reviewer after interruption (Linux typed engine)

The new actual enabled→enabled test on b63e64d4 first reproduced
the hold at turn42, review0/settled0, exact
`joint_audit_selected_resume_requires_current_review` (RED runner
79.219s; TRX b47cddf767d4f8a8658ab19f35ae22d36ba236654ac0f5a0d02f2c0a1eb19bc4).
Only matching persisted/current enabled selection now creates a distinct
current resumed owner from genuine adopted Published state. It obtains
a new read-only narrative pass, projects the actual candidate under that
owner, releases preview before review, and rechecks the current original,
generation, Main, candidate, and digest before common publication.
No stale Ready, historical N, or historical verdict is reused. Unknown
or mismatched preference remains held. The original fresh Ready path
retains its guard; cleanup is scoped to the specific resumed owner.

First attempt reached review1/turn43 but missed the test's common
readback checkpoint, hence 0/1; it is not counted as a PASS
(TRX e4cbbee4041558065c5f2422b750aeb9ae58ac959d6413041ffb13480fcb8d9d).
After fencing owner disposal and retaining the live Ready guard, four
official scenarios each passed 1/1: matching enabled resume (235.391s
runner, fresh review1/settled1/turn43 exactly once, protected original
and exact common readback); enabled→disabled hold (74.662s); disabled
→disabled completion (200.689s); fresh preview lifecycle (381.548s).
Product fingerprint F3B3A267A8E2DCB4C16ADBA1172F4C5AF1260DCBFC519F12DAB7ED871FD7968A;
client/IT builds 193.43/185.71s, 0 errors, 22/157 warnings.
Same product DLL SHA256
0b8b46482b28468e936884d4f6772e7071d8bf72a7e44cd60eb072cc6e137ee1.
TRX SHA256 in order:
5e02a4e4ba10166588cc11ee2fe691c5eee6407a63a40c2902ae83c0baceee72,
0d6c765cf580b6bac2bb83a1ad8718bd0956dbba69e2088b05c86823efbd67bd,
2a39b3fdb913686551ade14f87d99312d63796a6d8a3e96cfd6210f24ff928cd,
90f39d2fbb6587b5b1f3e6ca7030059f2328e2faebe2fa0d2aa57bb546b28975.

Additional test-only changes (same deployed product) verified 1/1 each
resumed FAIL hold (134.851s), fresh selected positive (334.764s),
fresh wrong digest hold (152.691s). TRX SHA256 respectively
390a36724f473f18bb946c5e35cf5d8f98102976861638883057903106d31422,
dda90da0d93ba583e208613cde9fc713b836deeb15878e89c87e49cc9688e0cb,
f794dfa2b8702317176d8b87073d0d2704becb60d3bf0daa8b1e19f513332a4d.
The resumed narrative drift exercised the correct refusal and preserved
all protected files and the changed narrative, with review1/settled0/
turn42/PublicationUncertain; initial test expected a later refusal's
diagnostic, so 0/1 (TRX e039b6ab95156302fef1667bbac25ee911f743b0e30ee63710cf9be67a757b08).
Only its oracle was corrected to the actual early scene-authorization
refusal (`mortal_joint_repair_admission_refused`, only the packet-authorized
severity leaf may change). Final exact category passed 1/1, 136.303s
runner, no skips, duplicates, timeout or incomplete cleanup, IT build
221.07s/157 warnings/0 errors, TRX SHA256
8655b41e6864ae3d3f344d52835d92d893d5b7a3ec7db0d6975e60c88470b17f.
Eight distinct bounded final scenarios passed; four preceding results use
the earlier test-only fingerprints but identical production source.
This is genuine engine execution with a typed reviewer response, not
an independently running model, real native relay or full feature claim.
Actual configured GM/reviewer relay and accepted cold readback are next.

### Native Linux joint predecessor preparation (test-only)

The existing Windows seed generator retains its Windows-only entry.
A separate Linux test invokes the same actual QTE42 preparation, closed
namespace export and two independent read-only imports. Initial native
source succeeded but stale fixture allowlist refused the new persistent
`canonical-opening.lock` (TRX
1e8e18aba0ea3fcf842e11894004bd70b8b454b56b652c643b3f927b025dfe33).
The gate's documented inert name is now allowed, not copied; ticket/debt
names and ordinary owner checks remain unchanged. Official
`fr063-joint-linux-relay-seed-setup` 1/1 PASS, IT build 190.19s/157
warnings/0 errors, runner52.862s, complete cleanup, no duplicates/skips,
kernel oom_kill0. TRX
594e8f79c300390e794db1f16a9f73ff26cac6a2dd61a8a0790776b270db969a.
Actual two independent imports matched 83 files / 508353 bytes;
manifest SHA256 40d8d130cfd9ac28122d9553cd0f9a6965541c4a8bcfab93d61a68a6183089b4,
contract BF32184C0856ADC938C9132306416444504A3C0D1285467E984BEB30C82DEFC3.
Source turn42 is test-authored QTE only, not a prior accepted live GM
relay response. New fixture option checks qualified setup, manifest and
payload, generation, source session/request/occurrence/cap and story,
copies only into a fresh root, preserves three prior output DATA files,
pins descriptor/module and requires explicit reviewer ON before native
Stage43. Existing setup41 and ordinary continuation guards unchanged.
Exact artifact import and changed-story refusal passed; prior preparation
unit checks and original phase admission passed; actual guardian process
controls 4/4. Native package and real Stage43 are still pending.

### Native guided-treatment entry: concrete RED (not an accepted joint turn)

Exact product 650ae6b0, prepared native Linux lineage relay; fresh setup
imports only test-authored QTE42. Original world-history file absent;
the one player story row is not world-history cursor evidence.
Actual first fixture initialization lacked pinned terminal assets
(no child/action). After exact terminal sources/dependency SHA checks
and official Node24.22.3 binary pin, the real player menu reached
`/лечить` and reviewer OFF→ON. An initial overly narrow provider-label
oracle refused before action (actual label Field medic, not Test mentor).
New scoped guided driver selects only actual observed target and exact
available guaranteed route, separately confirms, and requires real
request.mortalTreatment. Corrected run confirmed once, client accepted
the guided selection and emitted signed request d6094087f32c41b7b01da161498bf704,
session_qte_story_append, turn43, exact wound_test_torn_side, provider
field_medic_01, guaranteed_t070b3_resource. Actual client-owned
guidedTreatmentRequest retained before GM; the daemon enriched its
exact relay request with distinct pending QTE opportunity maxII.
The first actual GM response used the public worked construction
proposal with severity III, only public decision/narrative/debug/
interface/actor-journal files. Actual local relay fixed consumer
Executed=true, ExitCode=0, ChildExited=true, IoDrained=true. No second
player action or private authority writes.

The actual validation RED was not the expected severity repair:
`mortal_wound_treatment_ordinary_concurrent_work_unsupported`,
pending_mortal_wound_occurrences.json, expected no competing unconsumed
occurrence; fullTurnResubmissionRequired=false; no harness packet;
guided hold remains. Raw repair SHA256
0e3dd54d28a7c3717d9625fa70bc2c23b1e8b14413ad421c8331009ba6d80554,
held SHA256 8ffb0d69e584636096d5aec2411333c733a822d0a727ec22fb6f4d5fd1242631,
execution SHA256 7e426ad6fda5819bdf65828970877d427d034d5ea707750c4d4cf65ba9358820.
No reviewer verdict or accepted turn. Original relay closure requested
after child settled; closed record execution-disabled, child exited,
I/O drained. Kernel oom_kill remained0. No repair to private state.
The existing typed joint proof exercises the submitted-treatment-command
family, not the actual guided input/retained hold. The live refusal
requires a distinct genuine guided+QTE causal RED/GREEN and common
owner integration while preserving immutable client selection/hold,
not removal of the guard or fabrication of a legacy wave. Prior
typed evidence remains valid for its bounded family; current native
guided joint evidence is RED and not a closure claim.

### Guided physical treatment plus independently pending QTE (WIP, 2026-12-29)

The actual console/relay RED recorded at 6163895b is not limited to an
over-range proposal: the ordinary resource validator refuses every guided
treatment with an original occurrence. Its early return and legacy submitted
command joint inspector cannot safely compose the current menu-confirmed hold.
Add independent genuine predecessor QTE42 and menu-confirmed Stage43 test cases:
legal II immediately and III → same-original II, checking actual held request,
separate materialization receipt and occurrence consumption, guided treatment
history, exact one resource debit, one appended story row. These are desired
success tests. At this WIP checkpoint they are **UNBUILT/UNRUN**; neither case
nor any product change is qualified. No new production cache or writer: the
focused tests reuse the existing real predecessor fixture, public proposal and
guided GM-response helper, with each case owning its own root/leases and with
fresh original/hold observations. Later common ownership/rollback and detached
reviewer + real relay/Load verification remain open. No broad suite, CI, merge,
issue closure or raw diagnostic upload.

First WIP build: 0 errors / 159 warnings, 188.41 seconds. Official
category executed both cases; both reached genuine original and retained
guided selection but failed in test GM authoring at the journal helper's
uppercase-only root lookup (the actual QTE seed has `npcJournals`).
This is **not** a newly observed product RED. The test-only correction reads
the actual equivalent root, derives the provider's canonical name, and emits
the current empty structured skill report for this distinct fixture. Rebuild
and repeat the two cases; no production mutation.

Second build: 0 errors / 159 warnings, 183.17 seconds. The official
`mortal-guided-treatment-independent-qte` category selected exactly one method,
two independent cases; both executed, both reached the intended **RED**
`mortal_wound_treatment_ordinary_concurrent_work_unsupported` with the real
menu-confirmed hold and genuine maximum-II source. Neither case was accepted.
Durations 32.155 seconds (legal II) and 19.499 seconds (III seeking correction),
category 76.828 seconds, no duplicate, no skip, no timeout, owned cleanup
complete. Global OOM count remained zero through both builds/runs. Source test
changes are saved; production implementation remains open.

Design constraints for the next block: the current legacy joint checkpoint is
not a reusable guided treatment request, and a valid-first response does not
have a rejected draft, repair packet or repair receipt. Represent the actual
guided input/retained hold and acquisition admission as a discriminated
source, with separate fresh first-success and genuine rejected/corrected
cases joining one common publication owner. Retain sealed exact original,
generation, public decision/scene, source occurrence, hold/request and resource
claim; only an actual adapter-issued over-severity packet may allow bounded
same-original correction. Reconstruct from current files under each real lease
instead of treating serialized checkpoint bytes as authority. Do not issue
legacy submitted commands in place of the menu hold. Guided History must use
the actual guided version-2 publication witness (including frozen skill/item
inputs); the existing joint continuation unconditionally emits legacy
version-3 History, so changing a guard is insufficient. Reuse common effect,
resource, wound, progression, audit, publication and rollback mechanisms.
No cached authority, no independent writer, no new generic cache. Measure
fresh read/reduction work and retain current operation-local source reuse.


## 2026-12-31 — actual selected guided joint positive, remaining ordinary held reviewer gate

The earlier T3 matrix is historical: one actual guided guaranteed treatment
and independent pending QTE in the existing Linux relay now reached
independent 42/42 review, accepted exactly once as turn43, and clean original
client/relay/daemon shutdown. Ordinary manual Save displayed success and the
archive was verified; an isolated Save-driver failure after publication did
not qualify normal Save closure. Two independent fresh cold Loads of that
exact archive passed, preserving canonical 28-file scope plus expected
absences. See [guided joint evidence](guided-joint-checkpoint.md). This is a
positive selected joint qualification, not reference 900s performance,
selected native contradiction/repair coverage, ordinary held treatment,
Windows or full shared T3 acceptance.

The current ordinary held-resource transaction is still explicitly
excluded in GameEngine.ValidationAndRepair.Part02 (reviewOrdinary
requires transaction null); Part04 held return does not pass a detached
slice, and CanonicalStateNormalizer.MortalItems gates the ordinary
living-world capture and detach on no treatment preflight. Do not fix by
simply removing these predicates: the ordinary living-world slice lacks
wound/resource originals and candidates, and the held owner has its own
compensation/settlement and progression boundaries. A verdict remains DATA,
not authority, and an uncertain outcome cannot be replayed or dispatched to
destructive repair.

First bounded causal test (WIP, UNBUILT/UNRUN): existing genuine ordinary
held guaranteed treatment component producer, selected and opt-out cases
using actual ValidateAcceptedTurnOutcomeWithRepairLoopAsync, explicit
detached test reviewer on the selected case (not a transport qualification).
Both must reach successful existing owner settlement with one energy debit,
one treatment History transition, no held request and stabilized wound.
The selected case additionally requires exactly one reviewer before return,
own original request/turn and exact original and changed candidate wound
and resource DATA, matching accepted readback. No additional action,
replay, externally created authority or source mutation. Independent
callback reacquires the existing lease without writes. Existing mandatory
fresh guards, normal opt-out behavior and all prior tests retained. This
test is expected to expose the current omitted selected callback, not
claim a new positive case. Separate category only, existing catalog entries
unchanged. Review and exact RED required before designing product change.
Native reviewer failure/repair and actual ordinary held relay remain
separate, as do unsupported elapsed cycles and Windows.

### First ordinary held reviewer control — earlier acceptance failure, not causal RED

Reviewed WIP f6fd24e8 built serial Debug Integration in 260.58s,
214 warnings, zero errors; client and deployed client match SHA256
7e2c5edbc8283e50b7c1a42ad6cf74055292b1c2631f20cd2616d3ff597c3697.
Official category selected both cases, selected True and opt-out False;
both executed and failed earlier than the reviewer count with actual
TerminalRejected instead of expected Accepted (line 75). Independent
owner preparation/admission assertions reached, but cannot qualify
ordinary settlement or the causal selected-reviewer RED. Runner57.134s,
two failures, no skip/duplicate/timeout and owned fixture cleanup complete.
TRX20261230-211552-297-256-498fd935a911423c87ee0fb83e132f79-categories.
The earlier source exclusion remains a source finding, not a proven
selected-only runtime regression from this observation.

Next test-only diagnostic retains the identical producer and owner route
and captures the engine's existing rejection logs and its existing repair
request before the same Escape cleanup, using the previously established
read-only diagnostic input. No changes to production validation, owner,
requested treatment, response or fixture data. Do not implement a reviewer
fix until the earlier shared rejection is classified and the opt-out
genuine owner can settle. Original failed results remain distinct. New
diagnostic source unbuilt/unrun at this checkpoint. No raw upload,
arbitrary deadline, replay, main merge or issue closure.

### Exact earlier refusal and current fixture correction (WIP)

Diagnostic source 80d2f8bb built serial Debug Integration 279.71s,
214 warnings, zero errors; matching client/deployed SHA256
9cb62f0fab4bc5cda0ec2085c3497d7ab4052c496201d3b541f9af07b260507d.
Both selected and opt-out again failed before reviewer with two raw
protected-materialization errors; runner66.432s, full cleanup and exact
two executions, no skip/duplicate/timeout. Repair request absent because
protected path did not dispatch. Existing passive refusal nonce (no code
change or rebuild) on two fresh fixture roots gave actual issue records,
same both cases; TRX20261230-212419-728-9-1aa0aa211c0e4b2c9137550afab0b3a7-categories,
runner62.094s, both earlier failures. Exact codes:
- mortal_location_storage_access_projection_mismatch (client-owned
  game_state/misc/storage_access.json.entries).
- mortal_wound_treatment_ordinary_owner_unavailable (held treatment wire
  cannot authorize generic publication).

The first is an exact fixture baseline inconsistency: clinic map seeded
before original but storage projection still from stale base session.
In the existing raw validation path a preceding upstream Error disables
the ordinary guaranteed treatment owner callback, explaining the second
refusal consistently with source. Do not weaken either guard. The existing
genuine pending QTE predecessor already corrects the same fixture
pre-original map projection using MortalStorageAccessProjection.Build.
This narrow test-only baseline correction follows that existing client
projection producer before signed original and claim issuance, asserts
canonical agreement and unchanged map bytes, not a GM command or rewrite
after authentication. Both cases remain expected to reach the same real
held owner; selected-only reviewer invocation RED still unqualified.
New source UNBUILT/UNRUN pending exact targeted verification. No changes
to production logic, source authority policy, test budget, catalog or
historical evidence.

### Ordinary held audit: genuine progression original prerequisite (WIP)

4c7bd6bb built serial Debug Integration 298.40s, 214 warnings and zero errors.
Identical client/deployed SHA256
ba4ccdf31dd74fcf7ab8d0556c3a8908d73b83801ea58701ebe7c17e6cd36307.
Both cases cleared the preceding raw refusal and reached a later actual
post-seal validation failure (1 error each), preserving both outcome logs
and the repair payload before Escape. The exact shared refusal is
`pending_turn_snapshot_reader_coverage_missing` for
`game_state/control/progression_schedule.json`. The ordinary held fixture
previously initialized the scheduler only after signed-original preparation;
the living-world assessment requires that original's actual schedule and
its corresponding control. Runner62.540s, 2/2 executed, 2 failed, no skip,
duplicate or timeout, owned cleanup complete, OOM counter unchanged at 0.
TRX20261230-213141-054-267-b2ebaa0f58314342ad91c19450e0f816-categories.

Only the new full held-audit test opts into the existing real
BuildControlForNextTurnAsync("Mortal World") before original signing
and supplies the returned control to LiveTurnPreparationService. Assert
zero pending cycles for this supported case and authenticate exact signed
schedule/current byte equality and original clock/control agreement.
All other fixture callers retain the previous behavior. No production
guard, policy, timeout, catalog, or previously accepted evidence changed.
New test fixture unbuilt/unrun at this checkpoint. Neither the selected
reviewer causal RED nor ordinary opt-out acceptance is yet qualified.

### Causal held-treatment reviewer RED (verified)

Independent fixture review accepted ede3231e. Serial integration rebuild
127.78s, 163 warnings and zero errors; client/deployed SHA256 unchanged
ba4ccdf31dd74fcf7ab8d0556c3a8908d73b83801ea58701ebe7c17e6cd36307.
Official category 1 PASS / 1 FAIL, both selected cases, no skipped or
duplicate cases, no timeout, runner74.357s and owned fixture cleanup
complete. TRX20261230-213558-320-115-2c37baf1eefd4d4ebc0903375b302f50-categories.
Both reached Accepted and actual ordinary held-treatment publication
assertions (one debit and one treatment history transition, no remaining
held request). Opt-out passed. Selected failed solely expected callback1
vs actual0, with no other validation issue or repair request. This proves
the selected bypass on the actual component owner; not a native relay
qualification. OOM counter0; no production change yet.

### Held reviewer correction design boundary (before implementation)

Keep the existing no-cycle ordinary held owner and its actual receipt,
exact before-images and published agreement. The existing living-world
owner still refuses nonzero report/due-cycle ordinary held contributions;
a reviewer must not authorize an unsupported publication. Guided diagnosis
and joint paths have separate owners and must not acquire their review
a second time.

1. Bind detached audit DATA to the actual taken ordinary treatment receipt
   and exact current agreement under a genuine canonical write lease.
   Capture signed original roots through PendingTurnSnapshotReader using
   the exact frame token/session/request/turn, and actual reviewed
   candidate images (not predicted mechanical outcomes). Include actual
   wound carriers/history/effects/resources and other affected state roots,
   plus ordinary living-world/transport/clock/narrative and presentation.
   Preserve paged history and explicit unavailable-vs-absent distinction;
   do not fabricate a baseline from the compensation before-images.
2. Invoke only the explicitly selected reviewer after releasing the
   capture lease. Original transaction remains unsettled. Exact verdict
   digest plus current frame/generation/receipt and physical originals,
   candidate and presentation must be checked again under a fresh lease.
   Where feasible, perform the review after the reversible owned
   progression advance to review its actual settled schedule, before
   command cleanup and finalization. Final closing guard must be inside
   the actual CompleteAsync owning lease, so drift cannot race between
   successful detached review and irreversible receipt completion.
3. On refusal, unavailable, inconsistent, stale or exception, no ordinary
   generic whole-response resubmission; route through the held treatment's
   original exact compensation/settlement owner and its typed disposition.
   No new retry of uncertain publication, no authority/receipt cache,
   no repeated resource debit or duplicate History, no arbitrary deadline.
   Check exact compensated before-images, receipt state and no story or
   progression promotion. An actual subsequent submission is a separate
   same-request lifecycle, not automatic replay of the rejected attempt.
4. GREEN controls: selected PASS requests real packet once and matches
   final accepted treatment/resource state; opt-out unchanged. Explicit
   selected FAIL, UNCERTAIN/unavailable, digest mismatch, candidate drift
   and post-review drift must be blocked before irreversible completion,
   and restore/hold per the real owner's outcome, including actual
   progression. Validate existing held completion/compensation neighbors,
   ordinary living-world and guided diagnosis/joint reviewer neighbors
   by their official selectors. Independent source and result review,
   native console/browser held relay and cold Load are separate gates.

Independent design review accepted the narrow transaction seam, with
two important refinements. Capture after reversible progression and
existing cleanup/runtime refresh, immediately before CompleteAsync; the
ordinary no-repair cleanup has no generation check by default and must
not run after the external reviewer wait. Make the final check under the
same real completion lease. A replaced generation must be propagated
without restoring any old before-image in the replacement session; no
generic repair, stale cleanup or silent replay. Add explicit generation
replacement and review exception/cancellation controls. The ordinary
living-world source cannot be prepared again after progression because
it expects the opening schedule to equal the signed original. Use the
actual authenticated reader and separate held packet family instead.
Do not claim ordinary diagnosis already reviewed: it remains distinct.

The original causal RED evaluated the ordinary held transaction with
a current signed progression baseline but the component passed null
to the outer optional progression parameter. Before changing production
behavior, run a second causal control with the actual signed
ProgressionControl passed into the real engine call, so the genuine
existing reversible schedule advancement is exercised by both cases.
The old causal RED remains immutable evidence. New focused source
unbuilt/unrun pending exact result; no production changes.

### Actual progression RED confirmed; refusal controls before product change

4e4dd9ac serial integration rebuild 260.85s, 214 warnings, zero errors;
client and deployed client both SHA256
b600cf5747ee6a85a90fd1be87be903ca972016159578b7167cec4c71a360a81.
Official selected and opt-out cases with actual signed progression both
reached actual accepted owner settlement and previous mechanics oracles.
Opt-out PASS, selected FAIL solely callback expected1 actual0; no repair.
Runner83.178s, 2/2 cases, no skip, duplicates, timeout, owned cleanup complete,
OOM0. TRX20261230-214515-976-274-befa9677bfec400c955848fc3428cf2f-categories.
This is second causal RED, not native acceptance evidence.

Before any product change, new six separate cases use the exact existing
fixture and actual signed control, verify the callback's candidate resource
and advanced schedule against real current state while acquiring its own
lease, then exercise FAIL, UNCERTAIN, unavailable, foreign digest, known
review IOException, or narrative drift inside the detached reviewer. Expect
existing real owner Rearmed, one callback, no generic repair, exact
transaction bytes and original schedule restored, original energy2 and
one History transition, same admitted plan/binding and live held request.
No replay performed. New isolated category5min, prior 2047 catalog entries
semantically unchanged, no production change. New source unbuilt/unrun.

Additional material post-finalization boundary: three existing applicable
caller routes in GameEngine.TurnLifecycle.cs (initial/continuation ~143,
late ~1102, active ~2191) can read a new response, perform destructive
materialization repair and/or rollback after irreversible receipt Complete.
Do not reuse the ordinary living-world generic presentation-repair logic
for selected held receipt. A distinct typed finalized held presentation
handoff must retain exact approved current narrative/dialogue, frame and
generation, prevent unreviewed visible text/story and prevent generic
rollback/replay of finalized receipt after late drift. Actual late
AcceptedOutcomeValidatedBeforeMaterialization/late checkpoint controls and
independent review of all three callers required. Existing unselected and
other typed owners keep their own routes. Component callback GREEN alone
cannot qualify actual accepted selected held gameplay.

### Refusal RED verified; narrow component gate WIP

d9b730a2 built in 283.64s (214 warnings, zero errors), client/deployed
SHA256 91439205c9383ede61a08af2932e63693d0c2b0da664f55ca6bb43367e0c0802.
Official six-case refusal category: 0 PASS, 6 FAIL, all actual Accepted
instead of expected Rearmed, calls0, no repair captured; runner172.121s,
6/6 executed, no skip/duplicate/timeout, all owned fixtures cleaned, OOM0.
TRX20261230-215214-778-250-7c3130a00d6145438443b929db96b4c1-categories.
No reviewer faults or drift injection occurred because the callback was
bypassed; this RED proves the omission/refusal bypass, not actual fault
handling. Tighten callback oracle as independently reviewed: actual
candidate resource and advanced schedule differ from their original
images, signed original schedule packet matches, witness flag set only
after assertions (cannot pass if callback exception is swallowed), no
repair file before/after.

New component-only gate WIP: the actual ordinary guaranteed held
transaction owns current receipt/progression/agreement checks, calls
detached independent reviewer on a separate actual readback packet after
existing progression and cleanup, and checks the signed original and
actual current bytes under the same real completion lease immediately
before irreversible receipt finalization. Existing compensation decides
rearm/hold; known session replacement and coordinated publication
uncertainty are not semantic refusals. No new arbitrary deadline or
generic selected-held resubmission. Opt-out and other typed owners remain
distinct. New production source unbuilt/unrun at this checkpoint. The
later finalized presentation handoff across all three caller routes,
late-drift and generation-replacement tests, native relay + Save/Load
remain OPEN, and the component gate must not be mistaken for end-to-end
selected held acceptance. No merge/main or close.

### Initial component GREEN; finalization/provenance boundaries RED pending

f9404499 serial integration build 267.29s, 214 warnings, zero errors,
client/deployed identical SHA256
09d88d659317f9f8d3927a3d09cebeed0894dd8dee850149c9b065854db62080.
Official selected/opt-out 2 PASS, runner85.702s, and all six actual held
refusal cases 6 PASS, runner182.811s; exact planned/executed counts, no
duplicates/skips/timeouts, complete owned cleanup, OOM0.
TRX20261230-220110-466-262-c295b6f54c8f4fccbf77edd43c8ac486-categories
and TRX20261230-220239-738-459-b2d79b398e6a4920a5a6ace8c659a8a2-categories.
Actual callback versus opt-out, reversible progression/resource publication
and six refusal compensation cases (including actual narrative changed
within the reviewer) are proven at component seam. Not native nor proof
of post-completion publication.

Independent source review found two additional real gaps. An arbitrary
detached reviewer exception cannot establish owner session replacement or
canonical publication uncertainty (must check the actual transaction
generation with a real lease and distinguish trusted storage uncertainty).
Critical wound/effect identity, actor carrier and resource definitions
must be explicitly authenticated evidence, even if unchanged. Unknown
critical original coverage must refuse, not silently pass. These are open.

New isolated test-only boundary category, five cases, before these
production fixes: two synthetic reviewer-originated storage exceptions
expect the real open owner compensated/rearmed; real owned generation
replacement captures replacement bytes and requires no old-owner writes;
actual WaitForGmResponse with signed ready42 and normal versus late
post-finalization narrative mutation expects normal story acceptance,
but late drift no story, no turn increment, no original deletion or
rollback of already-finalized receipt. Earlier component tests unchanged
except shared helper extraction, no gameplay/authority code changed
here. New tests unbuilt/unrun. This still does not qualify other caller
routes or durable restart. No raw upload or main merge.

### Exception provenance RED and lifecycle fixture refinement

5af2572c serial integration build 287.31s, 214 warnings, zero errors,
client/deployed SHA256 abc7f2eee85a06921f174c49998670eb5611a708520e5a4cf829c02f5996781c.
Official boundary category 1 PASS/4 FAIL, 5 complete, no skip/duplicate or
timeout, owned cleanup complete, runner118.545s, OOM0.
TRX20261230-221206-494-274-b616901bab9c4284935bac294324defa-categories.
Actual generation replacement PASS: all current replacement bytes and
generation preserved, no old-owner restore. Two fabricated detached
reviewer exception cases failed by propagating their own exact
SessionReplacedException / CoordinatedStatePublicationUncertainException
rather than compensating the still-current owner. This is causal RED.
Two late narrative cases both failed earlier at reviews0/checkpoints0,
accepted=false/turn41: neither is a late-drift RED. Independent review
identified the Ready polling Escape race and lack of fresh complete
narrative/interface/debug payload. Test-only correction reuses the actual
signed original and existing native ordinary output helper, explicit empty
NPC skill claims, repair-only scripted input; normal story oracle
requires exactly one appended row42, original action and reviewed prose
with preserved before-prefix. No relaxation of production validation.

Provenance/critical evidence WIP: separate trusted storage capture and
same-lease finalization from detached semantic review exceptions; a
reviewer exception is a failed review, with a fresh actual generation
probe through the owner (actual replacement still throws). Complete's
actual receipt and exact agreement now rechecked immediately after the
closing audit fence inside the original completion lease. Add explicit
target wound/effect carriers even if unchanged, provider NPC core/skills,
resource definitions/owner authority, wound/effect identity and materialized
touched state excluding consumed command surfaces; critical originals
must have authenticated presence or absence. Existing positive callback
asserts exact new required original/candidate documents. New production
source unbuilt/unrun; later finalized presentation handoff still not
implemented, so new corrected lifecycle test is intended to establish
the actual late boundary before its fix. All original evidence retained.
No main merge or issue closure.

### Late finalized presentation causal RED; typed handoff WIP

d3d2143 serial integration build 265.02s, 214 warnings/0 errors,
client/deployed identical SHA256
f99c038bf97855be6226babcf5b91cb0b9c58322cf6c42ad4123049447399a01.
Official boundaries 4 PASS/1 FAIL, normal WaitForGmResponse accepted with
exact appended row42 and no other new row, both forged reviewer storage
exception cases correctly compensated, actual replacement complete byte
preservation. Late narrative case actual independent reviews1,
post-finalization checkpoints1, mechanics exact, but accepted=true/turn42
despite changed narrative. Failure is solely the expected rejection
assertion; this is actual late causal RED, no earlier fixture refusal.
Runner176.351s, 5/5 executed, no skip/duplicate/timeout, complete cleanup.
TRX20261230-221945-487-253-e263a6160d274d958199de810bd6a66d-categories.
Separate official selected/opt-out 2/2 PASS runner80.792s; refusal 6/6 PASS
runner207.574s, exact counts and complete cleanup; OOM0.
TRX20261230-222247-627-517-df8388680ec3464cbd6239672a09074d-categories
and TRX20261230-222412-447-714-6b49adac46894e1d80fe3b4756ed9ffe-categories.
These verify the narrower provenance/critical evidence correction, not
end-to-end late acceptance.

New WIP typed finalized held presentation handoff issued only after the
actual successful receipt completion. All three relevant active/terminal/
late caller routes receive it separately from ordinary unheld review, read
the frozen reviewed narrative/interface/debug and combat readback through
the existing parser, and verify actual current signed/effect/presentation
evidence before/after materialization. Narrow preserve-finalized-owner
validation disallows repair, backup restoration and transient report
deletion; late refusal uses existing completed-owner hold without generic
rollback or original deletion. Adds another late drift control after
response read at actual post-materialization checkpoint, preserving
originals and finalized mechanics. New source unbuilt/unrun at checkpoint.
Still need same actual story writer lease guard and proven append (ordinary
streaming writer where appropriate), cold durable finalized hold/continuation,
genuine GM relay and Save/Load, separate browser/late callers and Windows.
Do not confuse in-flight presentation fencing with durable story proof.
No main merge, closure, raw diagnostics or arbitrary budget changes.

### Initial late presentation GREEN; exact control-preservation RED next

b507b0ac serial integration build 315.24s, 214 warnings, zero errors,
client/deployed SHA256
133a49ecd1ab22ca5d22dbb41ac085c404e08d3027ec4923281c5841203ae155.
Official boundary category 6/6 PASS, runner194.244s, exact six executed,
no skip, duplicate or timeout; complete owned cleanup, OOM0.
TRX20261230-223349-650-261-4c6ab485336446f39e53b17df982efd8-categories.
This proves the genuine finalized owner normal approval and late
narrative changes before and after response read are withheld (no new
story or turn increment, exact finalized mechanics and original
request/manifest/ready retained). Both review exception controls and
actual replacement passed. It does not establish untouched pending dice
or all original control files.

Independent late source review found material remaining gaps: the
three caller routes still rotate pending dice and normalize ordinary
UI/control artifacts before detecting a late held failure; some
normalization may retire original request/ready/snapshot evidence.
Known same-generation parser/validation exceptions can escape the
typed finalized hold into generic error handling. The in-place non-
player-facing route must not silently accept/clean a finalized held
treatment. The selected story writer also needs the same actual lease
fence and verified publication before runtime turn advancement.

New test-only control extension: capture actual six relevant
dice/repair/protocol/ready-error/QTE control paths at the genuine
post-finalization checkpoint. Require all six exact bytes/presence
unchanged on late rejection, and add a post-response materialization
IOException after real selected PASS and actual finalized owner, expected
held outcome with exact mechanics/controls, no story or turn increment.
Preserve existing normal and both drift controls, source-only test
checkpoint, new run pending. No gameplay or rollback change yet.
The same-lease story and durable restart proof still open.

### Actual held control/error RED; owned story boundary WIP

deec87a2 serial integration build 289.17s (214 warnings, zero errors),
client/deployed SHA256 5e03388d5cc14aa0ac0da16d8ef866afa871dc4576740fad20953d696354f168.
Official boundaries 5 PASS/2 FAIL, all seven completed, no skip/duplicate/
timeout, cleanup complete, runner206.528s, OOM0.
TRX20261230-224231-107-260-9b16f470e4c74086b594974ff4079d98-categories.
Actual post-response late drift correctly held with turn41 and no story
but pending dice changed from absent to actual bytes, proving the extra
control mutation. Actual post-finalized materialization IOException
escaped rather than returning typed hold. Other five controls passed.
No earlier fixture refusal, both defects causal.

New WIP: keep dice rotation/runtime normalization/accepted-only marker
cleanup after verified reviewed story, not before finalized-owned
read-only validation. Same-generation materialization/parser errors hold
the completed original; physical replacement and uncertain publication
remain distinct. Unsupported non-player-facing finalized-held and
ordinary-held new QTE offer routes refuse/hold rather than silently
bypass their dedicated owner. Existing diagnosis/joint routes unchanged.

Selected held story captures one exact raw story prefix (streamed hash,
length, no already-published frame or later row), includes that evidence
in the approved packet, checks exact prefix inside the actual pre-Complete
lease and final story writer lease. Console uses existing trusted
streaming ordinary story append with caller lease and actual
request/generation-labeled row; browser verifies its own exact current
terminalProcessing owner and original story inventory/extent/hash,
excluding existing mutable chat continuity only, then existing exact
browser writer under same lease. Selected runtime turn and response only
advance after known story commit; ordinary unselected writer remains
separate. New actual story-cut controls mutate narrative or independent
story prefix after final presentation validation and before writer lease,
expect held without new row, original dice/control bytes exact and
no finalized mechanics rollback. Normal selected story verifies exact
row42/action/narrative/request/generation and prior prefix. Added eight
stream scanner cases for exact hash/extent and duplicate or later row.
Source unbuilt/unrun, independent review pending. This is bounded
ordinary guaranteed/no-new-QTE support, not native all caller routes,
not cold durable finalized recovery. No main merge, raw upload, issue
closure or game save-size restriction.

### Exact held story owner: boundary tests passed; separator RED next

Exact `4fdfcafd`: serial Integration Debug build 316.71s (214 warnings,
zero errors); client/deployed SHA256
`329a27bdaf1276acf8aeddd79b73fb83ecf8a6116f8f5f321b98649c7412d4e3`.
Official boundary category 9/9 PASS, runner 259.829s; unit build 264.64s
(99 warnings, zero errors), browser history scanner 23/23 PASS, runner
32.766s. Neither run had skips, duplicates, deadline or owned cleanup
failure; OOM counter unchanged at zero. Prior control and materialization
causal RED are now green. This does not establish durable cold recovery.

Independent source review found a valid existing chapter with its final
JSON row not terminated by LF is accepted by the current capture but
would be concatenated with the next row by the held writer. Test-first
actual selected terminal lifecycle: seed exact supported prior row before
original creation, or a BOM-only chapter, then require actual accepted
frame, exact preserved bytes, one appropriate separator and one parsed
frame-bound row. Existing normal absent input and refusal controls remain.
The new test category is separate to avoid repeatedly running expensive
unrelated preparation. Expected correction: capture the last-row delimiter
as detached immutable DATA with the already streamed exact raw prefix
(single scan; no new cache/read), bind it in the reviewed packet, require
fresh exact prefix on the actual writer lease. Add a single LF only when
needed; BOM-only or absent chapters get no redundant LF. Browser selected
writer must match exactly the same suffix/readback; existing QTE paths
are not covered. RED not yet executed; no production change.

Initial test-only execution compiled (173.67s, zero errors) but both
seeds were absent at the active runtime story path, so neither failure
was causal. The fixture had assumed incarnation 1; derive realm and
incarnation from actual canonical soul before original preparation. Also
return the actual shared helper Task directly from the existing theory
wrapper (independent test-source review). Retain the first failed evidence,
repeat unchanged product with corrected fixture, no production change yet.

Corrected exact same-product RED: 150.88s Integration build, 163 warnings,
zero errors; identical client/deployed SHA256
`53fbf73252092df346abcc3c19a9d38cd3ba5ed2cfb156f77e4772062a76cb90`.
Official 1 PASS (BOM-only), 1 FAIL (valid old row without LF); runner
84.809s, both complete, no skip/duplicate/timeout, cleanup complete.
TRX `20261230-231010-326-137-e57e198f523145e68bcac6d9aae7d237-categories`.
Actual selected lowercase terminal fixture independently observed review
once, finalized checkpoint once, accepted=true turn42, exact original
prefix retained, yet only one physical nonempty JSONL row instead of two.
This is the intended cause, not preparation failure.

GREEN candidate: propagate separator DATA in same one-pass capture and
reviewed presence document, no extra reader/cache. Existing closing
hash/extent and original frame/lease checks remain. Actual selected console
uses existing trusted streaming append with one separator only if required;
selected browser writer gets explicit same-owner expectation (including
observed absence), proves actual fresh raw source existence/length/SHA,
refuses QTE, and verifies exact prefix + suffix readback. Exact already
reviewed DATA no longer repeats the browser's whole chapter parse; the
legacy unselected/QTE path and proof remain unchanged. Such DATA dies with
attempt; no freshness/authority result cached. Add six cheap one-pass
separator cases and nine direct actual browser writer cases (absent, empty,
BOM, no LF, CR, LF; same-length drift, appeared, disappeared). Full native
browser lifecycle and cold recovery remain open. Build/test/review pending.

### Separator verification; consumed ordinary held original cold RED next

Checkpoint `9ffe6e1a19cfc25af6ed1540c92b4734b5989ca2`, verified tree
`4f9870ae83cfbc6387337a5d0043f9beffd7363d`. Debug IT build 283.46s
214 warnings/zero errors; Unit65.28s 48 warnings/zero errors; client,
IT and Unit SHA256 equal
`ca305402dff00a9d69bc6f3999478269619c1a1a1eb1e5559541d9f09391f6f1`.
57/57 exact official cases (all no skip/duplicate/timeout, cleanup complete):
selected actual separator2/2 runner86.019s (TRX20261230-231757-903-296-
37201bac7a984e298ed2a46851bd7ecf-categories), scanner29/29 runner22.010s
(TRX20261230-232046-798-8-e3a9a2d266674cc6abfe7c7d13469e13-categories),
direct browser writer9/9 runner20.655s (TRX20261230-232112-419-156-
ee11220cc2cc4f89bc4929296ab0bf37-categories), existing actual boundaries9/9
runner233.260s (TRX20261230-232136-934-398-8f8be04bc3404378ba7b8ba8be4c2e62-categories),
selected/off2/2 runner73.034s and refusal6/6 runner182.594s. Prior combined
CLI category parameter was refused before workload; corrected individual
serial categories. OOM counter0. Direct writer is not a native browser
lifecycle. Independent source review had no blocker, no performance claim.

Next test-only block: selected actual parent late narrative drift after
physical complete and review, before story; exact false/turn41, one
canonical treatment and resource debit, consumed command, exact pending
original+ready+controls. After parent lease/runtime release, the existing
binary-pinned child driver scenario1 opens the same exact physical root
in a different PID (scenario0 untouched), validates signed original and
new strict History receipt including real session/generation/request/
snapshot/turn, canonical hashes/inventory and no validated plan. Actual
late terminal entry twice if first leaves original exactly intact; require
both held, turn41, no review, accepted checkpoint, trusted publication or
new story/debit; verify full current namespace in child and parent.
Prove causal failure before production correction. Parent/child full
readback is deliberate exact proof on bounded fixture, no new cache or
reuse of owner/authority results. No product changes; independent test
source review requested. Existing `CompleteTaken` finalizes in-memory
resource receipt/cache; canonical History/debit already physically present
before that point, selected review preference not durable. Newly published
consumed same-frame receipt may justify conservative no-write hold only;
it cannot prove review/settlement or permit automatic resumed acceptance.
Need fresh exact signed original and actual canonical delta, no broader
hold based merely on file existence. Positive recovery, pre-complete cut,
after-story before cleanup, full native browser/relay and cold Load open.

Initial cold test unexpectedly passed without production change: IT Debug
338.53s, 214 warnings/zero errors, equal client/deployed SHA256
`c41924cffcb22c8d2380b7bce47995f38f61c83fcb9e4f2ab5e243801fa7ee7b`.
One genuine separate PID passed, runner64.629s, native child4.599s and
exit0, both late calls held, turn41, zero reviewer/accepted checkpoint/
committed publication, full exact before/after inventory and cleanup.
TRX `20261230-233841-049-314-ee7afca092c142738c734d740d63a672-categories`.
This is not RED. Existing generic `MortalQteDecisionPublication.InspectCurrentAsync`
compares original signed WoundHistory partition and may already hold the
changed history before ordinary rollback. Verify actual routing instead
of adding a redundant classifier. Independent reviewer noted test oracle
must count `LateOutcomeValidatedBeforeMaterialization` and reverify full
physical inventory after refresh, before entering lifecycle. Extend to
three separately launched children on same preserved original: late enabled,
late disabled (persisted config off and no hook), actual Wait enabled. Require
two actual entry checkpoints and actual stopped loop, logger reason,
zero physical effects. Test-only, no claim all recovery cuts qualified.

Expanded test initial execution 166.61s build 163 warnings/zero errors,
exact same client/deployed SHA. 1/1 failed before actual caller in first
mode, runner74.739s, TRX20261230-234427-629-135-
e54103cb0a6547ec9c127b7d99ee0f2d-categories. Confirmed only intentional
`config.json` appeared inside the whole session inventory; no terminal
entered. This is test setup failure, not causal RED. Save exact per-mode
settings in the parent before launching each child; assert only config
can differ from the previously certified baseline and pin that entire
mode's actual bytes. Child read-only config check then exact post-refresh
inventory; no setting write during resume. Verify each of the two real
caller passes logs the actual `mortal_qte_completed_publication_invalid:
missing` hold (different protective branch prefixes allowed). No new
product change. Source review found existing strict signed-history
partition check precedes destructive fallback for normal completion.

### Genuine cold cancellation RED, shared existing proof before rollback

Corrected test-only build177.47s (163 warnings, zero errors), exact
client/deployed SHA unchanged `c41924cf...ee7b`. Official cold category
1 FAIL, runner81.741s, TRX20261230-234946-084-141-
bf68333f5b7049f2bb03f3a487ac95b3-categories, no skip/duplicate/timeout,
owned cleanup complete. Both independently launched late children
(enabled and genuinely persisted disabled/no hook) each passed two real
entry calls, stopped loop, exact full raw image, zero review/accepted
callback/physical publication, exact generic signed-partition reason
`mortal_qte_completed_publication_invalid: missing` twice. No extra
ordinary classifier needed. Third native actual Wait child reached all
prerequisites and exact post-refresh root, then queued Escape took real
cancellation path before terminal resolution. Client output said prior
world restored; 178 committed publications, 131 different/removed files
including original authority/ready/rollback and finalized mechanics;
turn41, no review, no accepted checkpoint. Genuine destructive rollback
on the held postpublication original, not fixture failure or timeout.

Bounded GREEN candidate: cancellation in `WaitForGmResponse` and raw
wait uses one fresh existing signed-partition inspection under canonical
lease before any destructive cleanup. IntegrityConflict or verified
completed owner both safely hold, preserving original/ready/committed
state; no completion/repair authority or new cache. Only canceled waits
pay the cost; existing success/late normal path is unchanged. Existing
active PlayerTurn.Finalize already invokes its reconciliation guard.
Test now explicitly distinguishes normal ready wait without queued input
from actual deterministically observed Escape in both wait variants;
fixture handshake observes the key without modifying production pacing.
Existing initial cold late and two persisted-setting results retained.
Active error/mismatch, ordinary Continue, post-story accepted cleanup,
positive recovery and actual native relay still separately open.

First GREEN build stopped at test-only compile CS0535 (the deterministic
Escape source omitted required IConsoleInputSource.AssertCompleted),
204.68s, 51 warnings/1 error, no workload. Add actual assertion of consumed
Escape for each canceled wait and exact cancellation-specific logger
reason twice, in addition to existing signed-partition reason. Product
unchanged from WIP a190ead9; rebuild exact tests, no timeout changes.

### Cold Escape GREEN; preserve unrelated cancellation scope

Build360.96s, 214 warnings/zero errors, exact client/deployed SHA256
`6d83c5884e0228f44fad414c88ab5e005832e6a75eede8131cfe02de0061beeb`.
Official current native cold scenario1 PASS1/1 runner99.440s; TRX
`20261231-000303-647-320-ef005716ec1f4724ae8b26def5aabfb1-categories`.
Five separate native children 486/499/514/531/547, each two original
entries, stopped both, turn41, zero review/checkpoint/committed publication,
exact complete inventory and generation; no skips/duplicates/timeout,
owned cleanup complete. Both Escape variants consumed actual key and
logged new cancellation-specific hold plus exact missing proof twice;
normal ready uses existing prevalidation hold; late on/off existing joint
inspection. Prior actual 178 publications/131 changes now zero. Raw method
direct coverage is not a genuine Mortal raw route. No proof against a new
racing publication after negative classification.

Neighbor `gm-console-newgame-cancel-validation` FAIL1/1 runner36.692s,
TRX20261231-000448-301-580-110064154df544c384cf7ed3e1998455-categories:
actual cancellation Escape1 and request retirement occurred, then
preflight rejected the **same two guardian-network missing edges** already
reported before cancellation. Outside this Mortal block; preserve failure.
`gm-console-player-cancel-authority` FAIL2/2 runner33.917s, TRX
20261231-000536-557-8-3a7c2986e6eb4f97b9d76cc3e8500bf8-categories.
OrdinaryPlayer=true failed callback before actual new player request
staged (request absent) after Chaos Sea bootstrap; no valid cancellation
of that ordinary request observed. False (Chaos Sea transition)
expected an existing InvalidDataException on corrupted own rollback
backup; generic new hold incorrectly absorbed it as IntegrityConflict.
Narrow guard to the applicable authenticated original Mortal progression
control (same scope as ordinary selected reviewer); non-Mortal/bootstrap
retains exact existing behavior. Actual pristine signed Mortal held
attempt before publication (no debit/new History) now tested separately:
Escape must restore original, retire original artifacts and preserve exact
resource/wound/history bytes. No new global cache or authority; one fresh
partition check on cancellation only. Rebuild all targeted controls.

### Scoped cancellation requalification; terminal disagreement test-only

Exact `f49105a9d8f1aa2f66c1eae73491f109053b9512` tree
`e54e6ca7cd8438498cb95e404415130cc352c7f8` product. Build282.60s,
185 warnings, zero errors, equal client/deployed SHA256
`ffeb46aab3e9163b0d0274c029bf4973120802638fb29d29454e211f099917cb`.
Official cold 1/1 PASS runner100.225s (TRX20261231-001213-337-212-
6a505dcd96704b4d9466927ca9a7a919-categories); genuine pristine Mortal
cancel 1/1 PASS runner45.666s (TRX20261231-001358-131-482-
a7fb575897d04dab990f476728670e6a-categories). Exact original mechanics,
2 energy, no debit or hold; pending retired. Scoped Chaos Sea corrupted
rollback neighbor false PASS restored prior exception/evidence contract;
ordinaryPlayer=true still FAIL before player request staging, runner42.628s
(TRX20261231-001450-013-657-3302bd033cce445091c4b1087f42c185-categories,
1/2). Guardian bootstrap preflight had same missing network edges before
and after cancellation in prior explicit test; this remaining neighbor
is not qualified. No skip/duplicate/timeout and all cleanup complete.

Next test-only block: three independent selected ordinary parent roots,
each actual finalized mechanics and late story hold, then exact current
GM terminal disagreement introduced only on intended Ready paths before
fresh binary-pinned native child. Matching error alone, mismatched success,
and dual Ready. Actual Wait without initial Escape; only after terminal
snapshot capture may Escape become available to bound unexpected downstream
repair wait, disarmed afterward. Assert exact per-mode original inventory
including actual deliberate ready/config bytes, zero reviewer/publication/
rollback, stopped loop, no replay; second only if first preserved exactly.
Use same existing source fixture and runner, no added cache or classifier.
Causal RED expected may be before shared accepted guard in terminal signal
resolution; no production change until actual result. No native browser,
missing-after-capture, Continue or full recovery qualification yet.

### Actual correlated error / dual Ready RED

Build335.04s, 214 warnings/zero errors, equal client/deployed SHA256
`ef77977c9e0469b5ef4ed096fca5b6a7988f7ce9a3e8511e2e87cda5b7de682f`.
Official category 0 PASS/3 FAIL, runner153.508s, TRX
`20261231-002247-633-286-01dd71d176924805bf3a5a64c6493652-categories`,
all completed without skip/duplicate/timeout, cleanup complete.
Matching error child prerequisites/actual caller/terminal entry true;
120 committed publications, 131 changed/removed current files, turn41,
not stopped; actual terminal UI reports operator-side error then previous
world restored. Matching dual child likewise actual entry true; 124
committed publications, 133 changed/removed, turn41/not stopped and
actual dual conflict rollback. No review, no second unsafe retry. Both
are causal pre-accepted-resolution defects. Foreign-ready child failed
before actual caller because the signed snapshot reader refuses conflicting
live context (`pending_turn_snapshot_reader_context_conflict`), zero changes;
not causal RED. Remove that non-admitted fixture row from this bounded
category, preserve its evidence, retest mismatch only after establishing
actual original frame then controlled signal handoff. Do not treat a
foreign-ready snapshot refusal alone as proof of mechanical publication.

GREEN candidate: reuse same scoped Mortal signed partition hold for
both cancellation and actual correlated error resolution, immediately
before concurrent terminal resolver can mutate. Matching error-only or
a pair of both matching valid terminal signals only; sole valid success
and unrelated/conflicting context retain original paths; mismatch/malformed/
missing-after-capture require separate causal qualification. Fresh owner
inspection under same lease, no additional cache, no authority reuse or
recovery writes on hold, exact proof absent or already completed. No extra
work on normal success. Child oracle checks exact new terminal-error hold
reason twice and raw root unchanged. Existing cancellation proof neighbors
remain. Test/build/review pending.

### Correlated terminal disagreement GREEN; pristine controls pending

Exact source `6c238da82c070aa1f11956e7e0127d74ee98a40a`, tree
`af0a2f137d9dbc7d2831722433782f72b4d0a528`; independent source review
found no blocker within the correlated scope. Debug integration build
337.38s, 214 warnings/zero errors, equal client/deployed SHA256
`d4683cb92bab614ea1f47fc012aa14f4d3381c35215dae7f752905cce0afe8f6`.
Official disagreement 2/2 PASS, runner106.421s, TRX
`20261231-003224-567-305-dead608da4854abda8f55124c6032a21-categories`.
Separate actual child 513 error, 476 dual: each twice reached the
terminal resolution, stopped with turn41, exact whole-root bytes and
generation, zero additional review/checkpoint/publication. Both specific
hold diagnostics report missing completed proof. The earlier five-mode
cold neighbor also PASS1/1, runner92.032s, TRX
`20261231-003414-980-546-e7b2991a26134a3fb74da74d01707eae-categories`.
Both categories complete, no skips/duplicates/timeouts, cleanup complete.
No broad race/recovery claim, no native live relay or positive acceptance.

Next test-only addition uses the existing pristine fixture/setup and actual
Wait survivor, two separate pristine signed roots with matching error only
and matching dual. The signed original is confirmed before and after staging
only Ready signals; no initial Escape, no downstream Escape consumption,
exact wound/resource/history original, ordinary cleanup, and dual protocol
report. No new product, cache, or repeated expensive baseline composition;
separate genuine roots are needed for destructive rollback. Existing pristine
Escape remains separately selected. Build and verification pending.

Pristine test-only first run: build339.40s zero errors, two failures
runner44.155s, TRX
`20261231-004257-929-287-0da99a22c5de464db7e56af7444b8262-categories`;
no skip/duplicate/timeout, cleanup complete. Independent source review
identified dual missing completion in fixture, which the actual precondition
confirmed before caller. Error-only actual Wait returned false but test's
post-terminal key assertion failed: ordinary ShowTurnErrorMessage explicitly
prompts press-any-key. Correct test by explicitly writing matching valid
success (no file changes, empty filesModified array) for dual, and delivering
Enter after terminal capture only for ordinary error's expected dialog.
Dual should still consume no key; prior initial cancellation remains Escape.
Neither first failed fixture/control oracle establishes production regression.
Retain exact original/cleanup and dual protocol assertions. No new product
changes; corrected test run pending.

Corrected pristine controls: Debug integration build171.45s, 163 warnings,
zero errors, same client/deployed SHA256
`5d5e6a86da6464672c9cd855181e7d039887094ae301b8d1ba943cf82bdad140`.
Official terminal failure PASS2/2, runner53.791s, TRX
`20261231-004705-871-126-3125e6e855674203b02602d990094076-categories`;
original pristine cancel PASS1/1, runner45.863s, TRX
`20261231-004804-028-320-6ee56d8345454f44aa55067302b55ea3-categories`.
Both invocations complete with zero skip/duplicate/timeout, cleanup complete.
Each uses genuine authenticated original and actual waiter; error dialog
accepts Enter only after captured terminal, dual writes protocol refusal
with no key, prior Escape stays actual cancellation. All retire pending
request, Ready, manifest and authority; exact original wound/resource/history
bytes retained, turn41, energy2, zero debit, no completed-publication hold.
No change to production source in these controls; no new caching, no
positive resumed acceptance, malformed/foreign/missing terminal, menu
Continue, Windows or full gameplay claim. Global OOM counter remained 0.

Independent final R2 source review: no concrete blocker in the two
correlated pristine shapes or separate Escape oracle; broader scope remains
unqualified.

### Actual altered Ready after original binding RED and bounded candidate

Source `41ce94cefa9fb0df4fd989046732f32ee4e4f0fd` plus two test-only
paths: Debug build386.08s, 214 warnings/0 errors; equal client/deployed
SHA256 `b029722e8752477dabde874ea9c8ab1fe1251f92bfeb629099cabe498f9a0470`.
Official two actual native cold cases FAIL2/2, runner125.245s, TRX
`20261231-005815-446-318-84383b46f3ab4d61bcd74c8f26dac8ab-categories`.
Each fresh genuine held parent and pinned child authenticates the original
with matching success Ready, then changes only that Ready under owned
lease at actual TerminalWaitStarted after original binding. Child492
malformed, child537 foreign: prerequisites, actual caller, injection and
one terminal resolution reached, no review/checkpoint, each 123 trusted
commits beyond intentional mutation and 132 files changed/removed, turn41,
not stopped. No repeated invocation on now-invalid current context.
Independent source review confirmed causal setup; no skips/duplicates/
timeouts, full cleanup; no OOM increase.

Candidate scoped single invalid/foreign success before resolver, no
authority granted by the invalid Ready. Fresh same-lease authenticated
manifest/authority with exact prior token and coordinates, current strict
request identity and generation; fresh exact signed wound/resource member
bytes only. Actual immutable wound history prefix and exactly one appended
same-frame guaranteed, held, terminal treatment result with consumed wound
command; detached finalization recomputed, exact registered resource
consumption confirmed with the already-existing joint resource verifier
(shared read-only tail, original joint argument mapping preserved).
Ordinary resource-only consumption scope; no new positive acceptance or
cache/shared authority. A proved appended terminal result with inconsistent
resource readback is separately classified, not rollback permission. Other
cases (including pristine before image) keep prior protocol failure; no
global strict-reader relaxation or hold on bad Ready alone. Single matching
normal success unchanged, no cost on it. New pristine controls stage same
foreign/malformed change after actual binding and require exact original
bytes, specific protocol failure and controls retired. Selected cold
requires exact debit proof log, zero new writes. Build/review/results
pending; missing-after-observation, conflicting pair variations, browser,
native relay, positive recovery and Windows separate.

Independent candidate review identified ordinary ordinal (preexisting
NextOrdinal is next, not last), new resource receipt suffix membership,
and typed storage uncertainty propagation requirements. First candidate
build stopped on missing logging namespace (CS1061; no test execution).
R2 corrects ordinal, requires newly appended resource receipt match for
ordinary proof only (joint call unchanged), explicitly preserves typed
publication uncertainty, and reuses existing leased authority validator
with an opt-in storage-failure propagation mode only for this no-write
probe. A physical callback failure is retained and rethrown after the
validator, not mistaken for absence and permission to roll back. Bound
request checks exact session/request/turn plus signed action, timestamp,
and progression control; this does not claim equality to all request
bytes or grant publication authority. Detached purpose/realm checked.
No cache or new positive recovery. R2 build and actual tests pending.

### Actual bound changed Ready GREEN, pristine controls preserved

Exact source `53cfd1d1989e3883b1ec519856bae14ac583bd3f`, tree
`7e3bb61f48043f7ba3070bfe385f600d7f1843fd`; independent R2 source
review found no further bounded blocker. Debug integration build412.48s,
215 warnings/zero errors, equal client/deployed SHA256
`e69d3d295bdd916405384de25a5fbbcdf34e5489f30e57c3f151233283bd73ae`.
Official cold changed Ready PASS2/2, runner109.8745s, TRX
`20261231-011409-212-319-61f4b50e5f454b51bb31fbed602d0958-categories`.
Native child527 foreign and child493 malformed each proved valid original,
actual binding and intentional Ready change, one actual terminal resolution,
specific exact same-frame guaranteed treatment and debit proof (not generic
integrity conflict), stopped at turn41, zero additional trusted writes,
review, accepted checkpoint or any changed file relative to deliberate
Ready replacement. No second invalid-context operation. Exact original
mechanics retained, no replay. Official pristine changed Ready PASS2/2,
runner51.8677s, TRX
`20261231-011604-951-559-3b096dbc957e44fe8d3dc49bbe3eb7c4-categories`:
same altered signal before publication preserves ordinary error protocol,
rollback, exact original mechanics, energy2/no debit and pending cleanup
instead of a false hold. Both complete, no skipped/duplicate/timed-out
tests, owned cleanup complete, OOM0. Other correlated, cold, pristine
and original joint resource verifier neighbors running separately.
No claim about dual invalid signals, missing terminal, positive automatic
recovery, menu Continue, full browser native relay or project-wide races.

### Neighbor evidence and next actual boundary controls

Source unchanged from 53cfd1d1: official correlated error/dual 2/2 PASS
runner109.925s (TRX20261231-011739-576-7-14aca70d99c2430db014627bea7a6eab-categories);
cold original five-child PASS1/1 runner101.278s (TRX20261231-011934-067-241-afc7857539db4d4c8ba4f65a707b3d2d-categories);
pristine correlated 2/2 PASS runner40.931s (TRX20261231-012121-653-507-04d33ff44d21437f87cf31bfbcc44746-categories);
pristine Escape 1/1 PASS runner43.396s (TRX20261231-012207-259-700-8fa55bbc370746d5a90dbc51a9160f58-categories).
Original joint-late completion 1/2 runner213.257s TRX
`20261231-012255-178-871-47364cc3b3af4818ae9fb750ba555c67-categories`.
Actual zero-cycle joint PASS, nonzero FAIL in raw prevalidation
`mortal_living_world_report_required` (one issue, turn42, no spend), before
the shared resource completion proof; fixture authored only the historic
progression report, not the now-mandatory living-world assessment. This
does not establish a new resource verifier regression. All invocations
complete, no skips, duplicates or timeouts, cleanup complete. Nonzero
fixture-only correction stages ordinary explicit quiet-world assessment
with five scopes and exact elapsed interval, resubmits exact public bytes
beside the existing progression report and demands report consumed and
one matching canonical living-world history row (no invented event).
No changed game contract.

Next actual selected cold controls reuse the existing genuine original:
foreign Ready after binding followed by injected typed uncertainty only
at exact signed wound-history rollback before-open boundary, after actual
terminal capture. Assert identical exception object propagation and exact
expected retained root, not that direct waiter shows UI stopped nor an
actual prior unknown-commit journal. Separate missing Ready scenario
deletes only exact completion at a nullable test-only callback immediately
before actual capture acquires its lease, after real waiter observed Ready.
No normal-path extra source reads or logic and no enum diagnostic expansion.
Require actual capture, no irrelevant initial Escape, exact original bytes
apart from deliberate deletion, no review/spend/replay/cleanup. Missing
branch expected RED before fixing, while source uncertainty expected GREEN.
Independent source review, actual build/tests pending. No positive automatic
recovery, broader native relay or full game qualification yet.

Independent source review found no behavioral blocker for these test-only
changes. First integration build stopped at CS0136 due local name collision
in the new history assertion (324.09s, zero executions, no OOM increase).
Renamed the new fixture local to livingReport; no product or test-body
assertion changed. Rebuild pending.

R2 exact source `66764c0b8b4c292bf66a0a07d511c9f4f24b35a5` tree
`0637ea4fb16d146dba9616ee7d891076cead86b4`, Debug IT build145.28s,
165w/0 errors, equal client/deployed SHA256
`e3966ef56fc8f5d8f1b52fc7b346b0dcd0fbb17b91e46ed2d26a0aee2255f8c8`.
Actual signed rollback read fault PASS1/1, runner67.107s TRX
`20261231-013653-509-145-621c53c9632d432bb16c334cba41ccac-categories`.
Native child310 actual caller and one captured terminal, exact deliberate
foreign Ready; hook hit exactly once; same preconstructed typed exception
instance propagated, zero trusted additional commits/changed files beyond
the deliberate replacement, no review, accepted checkpoint or replay.
Direct Wait exception is not a game-loop-stop test.
Actual missing Ready causal RED0/1 runner66.277s TRX
`20261231-013804-749-339-e439b93161364099a32584b030cf89ee-categories`.
Child507 genuine original, actual completed waiter, deliberate delete at
pre-capture boundary and one captured terminal; 122 new committed writes,
131 changed/removed beyond planned deletion, turn41 and not stopped.
Both complete, no skips, duplicates/timeouts, owned cleanup complete.
Joint-late-completion combined rerun reached original category budget:
runner317.4945s, exit124, timed-out, zero completed descriptors/cases,
no TRX qualification, full owned cleanup, OOM0. It is UNKNOWN, not
evidence of fixture or product failure. Split nonzero-only selection
with unchanged five-minute case category budget (combined old retained),
no arbitrary increase; zero had independent previous PASS. No extra
joint product change.

Missing candidate shares the already verified strict bound same-frame
ordinary guaranteed no-write preservation helper only in actual active
resolver after observed terminal with both snapshot channels absent.
Specific diagnostic distinguishes exact debit proof from generic refusal.
Current request/original still authenticate under fresh lease; no authority
granted by missing Ready, no new cache, no new normal success overhead.
Pristine missing control observes matching success then deletes it at the
same real capture boundary, expects ordinary missing-terminal protocol
and exact rolled-back state/no debit. Actual proof and review pending.

### Actual missing Ready GREEN and pristine counterpart

Exact source `75d8bc8c29e2c6b42d68cf23897963123643b098`,
tree `b6b0aa0709ee4821c520ca52972b55c53145105b`. Independent source
review found no blocker within the new missing-ready scope. Debug IT
build394.89s, 216 warnings/zero errors, equal client/deployed SHA256
`adb4a75686c75df4567c8b67db10e71a888d7ac1708e6f50c5a78fe415181e3c`.
Official cold missing after genuine Ready observation PASS1/1,
runner69.9509s TRX
`20261231-015202-848-317-051b4177d76d4027a26ade012d92f14d-categories`.
Native child485 authenticated the true original, reached actual caller,
then deliberate Ready disappearance and one terminal resolution,
stopped at turn41 with exact specific
`missing terminal Ready after observation: exact_same_frame_guaranteed_treatment`.
Zero additional trusted commits, reviews, accepted checkpoints or changed
bytes excluding deliberate Ready removal; no second action or replay.
Pristine counterpart PASS1/1 runner48.9003s TRX
`20261231-015317-523-514-90a5f0ad15734ffb8ccdfd63d0955710-categories`.
Matching Ready was observed, disappeared at real capture boundary,
ordinary missing correlation protocol rollback retired pending artifacts,
held-free original mechanics and zero debit preserved. Both complete, no
skips/duplicates/timeouts, cleanup complete; OOM0. Nonzero joint isolated
verification still running. No claim about mixed invalid terminal pairs,
menu Continue, broader QTE/spiritual handling, positive automatic recovery,
native browser or all game races.

### Remaining actual destructive terminal matrix — test-only causal block

After missing-signal GREEN, bound source inspection identified independent
unqualified paths: sole foreign/error parse failure, matching error with
foreign success, dual foreign pair, and valid success with invalid matching
error. The prior nonzero-only joint run was interrupted without an official
outcome or cleanup receipt; no duplicate, no claimed timeout or pass.
Five genuine separate selected-held roots authenticate valid original
success before the active wait, then alter only intended Ready files under
owned lease at TerminalWaitStarted. Capture exact expected inventory after
each deliberate mutation, no initial Escape, one actual waiter resolution;
require stopped turn41 and no additional reviewer/publication/accepted
checkpoint/changed bytes. A specific same-frame positive proof diagnostic
is required by eventual GREEN. No product change in this causal block;
normal authoritative completion stays outside this matrix. Existing test
fixture change-map generalizes only the deterministic external signal
injection, preserving earlier missing/foreign/fault probes. Actual RED
results required before any generalized resolver guard; no blanket dual hold.

Actual remaining matrix RED5/5, Debug IT351.16s 217 warnings/0 errors,
equal client/deployed SHA
`e458f656c2b71f50e99443ee4b47e24c4dc38dd514845ea07365612fe888b590`.
Official runner211.619s TRX
`20261231-020901-166-289-7ce75f287e6c4ccfa679c5c152f33aab-categories`.
Distinct native child processes 508 mixed matching error (121 committed
publications,132 changed files beyond deliberate mutations), 627 lone
foreign and589 lone malformed error (123/132 each), 550 dual foreign
and465 dual invalid matching error (124/133 each). All five true
prerequisites, caller and injection, actual one terminal entry, no
review/accepted checkpoint, runtime41 not stopped, destructive rollback.
No skipped/duplicate/timed-out cases, cleanup complete, OOM0.
GREEN candidate adds a single reuse of the proven exact no-write
ordinary bound proof for the remaining destructive resolver family:
invalid lone error or pair except valid authoritative competing
completion when error is foreign/unreadable, or matching valid dual
already handled. Matching-but-invalid error contract loses completion
under existing resolver and is included. Normal valid success,
ordinary correlated-error guard, missing and invalid-success reason
unchanged. Five pristine counterpart controls exercise the same actual
terminal images, ordinary error dialog Enter or specific protocol
failure, original rollback, zero debit and no false hold. No new
authorization, no new cache, no arbitrary wait deadline or normal
success read. Build/runtime evidence pending.

### Remaining destructive terminal matrix actual GREEN

Exact source `a7b86bc776615772d1fa3524c163858f86b4e4f5` tree
`2779485baa76a3b9b4b58a3e7074f10069b4a6de`, Debug integration build
355.93s, 188 warnings/zero errors; equal client/deployed SHA256
`fe92a3e7b1f99188d77c16cc9ff10746eef4b21a1118db511318f7a2da5290b3`.
Official cold matrix 5/5 PASS, runner235.1437s,
TRX `20261231-021930-513-221-07d9a6ad36e1480c9826c36e605fc074-categories`.
Distinct native children 426 matching error with foreign completion, 545
lone foreign error, 465 dual foreign, 506 lone malformed error, 391
valid completion with invalid matching error, each actual original
prerequisites/caller/injection and one terminal capture, stopped at turn41,
precise `rejected terminal Ready combination: exact_same_frame_guaranteed_treatment`
(not generic integrity refusal). Relative to intentional Ready mutations,
zero further changed bytes, trusted committed writes, reviews or accepted
checkpoints, no replay. Five pristine counterparts PASS5/5 runner74.5302s,
TRX `20261231-022330-921-574-3e1f6bd14f2d482e9bdc0a7c8a565c3f-categories`,
actual same captures and ordinary protocol refusal/rollback, zero debit,
same prior resource/wound/history bytes and pending cleanup. Both complete,
no skips/duplicates/timeouts, owned-tree cleanup, OOM0. No new verification
of normal matching completion with irrelevant competing signal, or live
menu/browser recovery and generic project-wide races; continue those actual
paths. Shared-resource proof retained prior independently reviewed scope,
no new cache or positive acceptance authority.

### Actual Continue menu cold before-story selected hold — test-only

Seed one genuine prior story row 41 and bind the persisted chat identity
before the existing original preparation/signing. Parent actual selected
held treatment publishes once, reviewer accepts exact prior proposal then
late unreviewed prose drifts before story; false/41 exact published owner.
New binary-pinned cold process invokes actual ContinueCurrentSessionFlow
rather than setting cursor or invoking late terminal directly. Real menu
health, normalization, runtime binding, restored response and game loop
must reach actual late-owner boundary once, bind prior story/chat session
41, stop without new gameplay input or visibly rendering unreviewed prose;
capture actual console and reject unexpected key/text inputs. Exact root
oracle relative to parent, no review, spending, new publication or accepted
checkpoint. This tests the menu route, not internal construction of a
response object. If unrelated legitimate startup metadata changes occur,
classify them separately rather than hiding them. No product changes, no
cache, one actual fresh root. Test pending. Post-story interruption,
positive recovery and browser durable classifier distinct.

Initial test-only build stopped with CS0535 (missing input completion assertion);
added the explicit zero-input assertion. No runtime test ran on that assembly.

R2 builds (161.03s, 167 warnings, zero errors); original 47s native menu
case failed before runtime binding (terminal entries zero) at ordinary settings
health: local config alone was explicitly rewritten by the old per-mode fixture,
while the ordinary console requires the client-owned settings and mod projections
to be synchronized before a turn. No late terminal behavior was reached or
credited; parent had one review and published mechanics, child had zero commits,
reviews or accepted checkpoints. Official runner 78.2885920s, TRX
20261231-023428-947-116-3a0fba23f4824ff28b6336928bea5c50-categories, cleanup complete.
R3 prepares actual synchronized console settings before original signing and
keeps the in-use config exact for actual Continue rather than simulating a late
local config edit. All existing direct-mode controls retain their original paths.
No product or settings guard change, no extra authority, no cache. Test pending.

### Actual Continue menu pre-story dispatch PASS

Compiled source e5f450f2c932b01de571f5bd43021c8a5fda997e, tree
de0f5ff5941e4e248474ebac337df1b4eed0d75b; Debug build 362.46s,
218 warnings/0 errors, matching client and deployed SHA256
ae73ae9f7d7509622c5cf8e0a029c18ce3fe211240ebb014e238da7ca9e3d20f.
Official singleton 1/1 PASS, case 40s, runner 71.3443507s,
TRX 20261231-024310-670-289-eb6b26a7c4074f30ab86a2123fbee4e9-categories;
no skips/duplicates/timeouts, owned cleanup complete. Parent real selected
reviewer once, held owner publishes exact debit, late narrative drift at
actual story cut, false/41. Child458 authenticates original and invokes
real ContinueCurrentSessionFlow; binds exact original session/turn41,
one late terminal entry, exact diagnostic
mortal_qte_completed_publication_invalid: missing, stops game loop,
zero input, no rendered unreviewed prose, no review/acceptance/committed
publication, complete before/after image identical. This qualifies actual
Continue selection dispatch only, not RunAsync startup or visible menu
option discovery. No product change or new cache.

### Post-story accepted UI interruption cold Continue — test only

Same synchronized original preparation; new parent uses ordinary successful
selected presentation, arms the actual canonical mutation boundary only
at the real pre-story checkpoint, injects one InvalidDataException on
PendingDiceStatePath after story writer returns and the runtime cursor
increments. Require one exact durable row42 with original prefix/request/
generation/narrative, actual false/42 and specific cleanup diagnostic;
original Ready/request/manifest and pending dice unchanged, exact retained
wound/resource history and debit. Fresh child invokes real Continue with
normal persisted cursor42, no manual cursor, zero input, no review,
publication or extra story/debit, exact image. The test asserts safe hold,
not qualified automatic terminal retirement or actual physical unknown
commit. If reached behavior differs, diagnose exact transition; do not
fabricate a committed row or loosen ownership. Reuse the prior fixture
and binary-pinned cold child; two distinct cold roots required to prove
pre/post boundary, no shared mutable state or new cache. New category
fr063-ordinary-held-cold-continue-post-story, four-minute budget, old
pre-story category unchanged. Runtime unverified.

Initial post-story source ee08926a, build 407.87s / 218 warnings / zero errors;
actual parent reached one reviewer, one finalized checkpoint, one injected
dice boundary fault, false/42; pending dice unchanged, specific real UI
cleanup warning. Actual story prefix and exactly two rows verified; the
inherited fixture assertion wrongly required an inserted LF even when the
new original already ends in LF (Cold boundary line 276). No cold child
launched, no product failure or full post-story qualification. Official
runner 68.0869085s, case 37s, no skip/timeout/duplicate, cleanup complete,
TRX 20261231-025320-866-306-0c322a5914304218a33c05b7c2fdc6da-categories.
Correct the test-only separator oracle for a prior row with terminal LF:
insert a separator only for a nonempty non-BOM-only prefix without LF.
Existing missing-LF and BOM-only assertions retain their prior behavior.

### Actual Continue post-story dispatch PASS

Source 87d269b1f15744aa887262d439ba7e4dbcd6df85/tree
772b3846a39fb031d6029dd20eae737679c48add; Debug build 393.62s,
218 warnings/zero errors, client and deployed SHA256
b53c5e72e2e948290fbe7a9b171f064fa9fbfc66c2e8a8366ed8363efa13d0c5.
Official singleton 1/1 PASS, runner 78.9207589s/case46s,
TRX 20261231-030823-899-314-274c36a953c54701b36d93fe579aa70f-categories;
no skips, duplicates, timeouts, complete owned cleanup. One selected
review, one actual finalized story then one injected accepted dice rotation
fault, false/42, original control/Ready/manifest, history, exact spent
resource and two story rows preserved with exact prefix and row binding.
Child479 fresh actual Continue bound original session/turn42, one late
terminal entry, exact prior guard diagnostic, stopped, no gameplay/menu
input, no new review/acceptance/committed publication, unchanged complete
root. No automatic terminal retirement, no actual physical uncertainty or
visible launch menu qualification. No new cache, production unchanged.

### Actual generic reviewed browser durable receipt cuts — test-only

Reuse existing #1516 selected ordinary browser player-turn journey and
offscreen actor seed, actual queued and staged original, one GM output
and one detached reviewer callback, exact clock 480 to 485, unchanged
offscreen actor identity and one reviewed bound story. Two fresh roots:
target actual pending-slot mutation only after story and cleanup; inject
a single pre-mutation failure on terminalProcessing before accepted receipt
or on actual accepted before retirement. Validate exact parent phase proof,
detached original, generation, artifact absence, reviewed row binding and
full before-image; independent native classifier via established host
guardian must refuse and retain exact root when no accepted receipt, or
retire only the exact pending slot when accepted receipt exists. No synthetic
receipt. Same current fixture/harness reused; each branch requires fresh owner
and root, no cache or repeated expensive validation added. This is actual
ordinary selected browser engine and cold classifier, not browser UI,
full relay or wound-specific browser acceptance. New category
mortal-reviewed-browser-cold-receipt-cuts, two cases, five-minute bound.
No product change; runtime pending.

### Actual selected ordinary browser durable receipt cuts PASS

Exact source 8078b3a17ecfda49c8306da4408a10543ed59c3f/tree
22182094a65653ce94d1898ab1f2d865bb0cda36, Debug build 499.95s,
218 warnings, zero errors; client/deployed SHA256
b4a6ad15f67159f10dc865205a71eb900c748d2ec643925033b918468bec4346.
Official category 2/2 PASS, cases 86s total, runner 125.2454333s,
TRX 20261231-032656-810-324-3fe082b4624e4c3a88e20ef483db3044-categories;
no skip/duplicates/timeouts, complete owned cleanup. Distinct actual
selected queued/staged browser originals, GM1/reviewer1, clock480→485,
unchanged offscreen actor bytes, runtime42, exact one reviewed bound story,
original artifacts already cleaned. Each injected one actual pending-slot
boundary InvalidDataException. Before receipt: terminalProcessing child589
blocked on original phase and retained exact 77/77 checked images including
generation. After receipt: accepted child523 removed only its exact pending
slot (77→76 images, zero remaining changes), story/generation unchanged.
Both guardian ECHILD true, driver0, reaped1, emergency/failure0,
deadline false. No synthesized accepted receipt, no actual browser UI/relay
or full startup claim, no new production code or cache. Next return to
actual native multi-phase mortal world under existing relay budget; each
phase fresh author/reviewer on its specific request and accepted original
settlement before continuation. Do not mistake safety hold for automatic
completion, or qualify Windows/physical 1GiB.
