# #1516: explicit ordinary-console reviewer activation (draft)

[Issue #1516](https://github.com/StanislavSmetaninSSM/The-Book-of-Eternity-Reborn/issues/1516) · [Shared audit design](../1515-mortal-transport-storage/independent-audit-design.md) · [Local crossing evidence](live-crossing-role-audit.md)

## Baseline and goal

At `d0aab6513b23f7612fa17d837214aa9a799de4d9`, `Program.cs` resolves the ordinary console `GameEngine` and starts it without installing a reviewer. Only the integration fixture calls the explicit installer. The separate web host and early bridge/helper/worker/preparation routes are not this composition root. A live console control without the reviewer accepted a claim that the crossing was destroyed even though the same canonical route remained open. The action and unchanged map are evidence of the omission; this control is not clean shutdown evidence (daemon status remained `running` after process exit).

Add an explicit, off-by-default composition path for independent review of **eligible ordinary Mortal console turns**. Do not change the scope of the existing engine eligibility gate, enable other hosts, or claim coverage of held/joint transactions or #1515 vehicle/storage authority. Findings can require a full GM replacement; the reviewer owns neither repair nor world writes.

## Approach and boundaries

1. **Recommended first slice:** qualify activation and ownership from the real console composition root through the existing typed audit contract. Exercise its real turn path using a separately supplied socketless fixture; the fixture and fake results are available only to tests, never as an installed client mode. Default launch must not resolve transport, discover credentials, or make review calls. A separately scoped runtime opt-in needs a provider that has been explicitly configured and qualified.
2. **Later runtime provider:** reuse the existing no-tool Responses adapter rather than running a general-purpose GM/Analysis worker with access to game files. No ambient API-key lookup, endpoint override, credential in command line or shared environment, real saved data, external traffic or spend in the first slice. The supported client-only credential source, provider/model and budget are separate decisions before a provider pilot; do not accept or send a live packet merely because the startup test passes. A local reviewer process is an alternative only after it can actually demonstrate read isolation and a bounded one-request/one-response channel, not just a read-only filesystem flag.

## Implementation and acceptance sequence

- [ ] **Startup RED → GREEN.** At `BookOfEternityClient/Program.cs` and its console-only composition helper, resolve an opted-in, session-owned reviewer before the first `GameEngine.RunAsync()`, or report unavailable if the explicitly supplied dependency cannot be constructed. Test through the same composition path with an injected fixture. For default launch assert zero reviewer factory calls; for explicit activation assert a single installation on the actual engine and a single disposal on normal exit and startup/loop failure. An invalid explicit setup must not proceed as ordinary play. A helper or the web host must not silently advertise active review.
- [ ] **Turn RED → GREEN.** Extend the existing real-turn pilot controls in `BookOfEternityClient.IntegrationTests/GameEngineTurnLifecycleTests.OrdinaryPilotAudit.cs`, via the new startup composition rather than an installer called by the test. Assert one review send on a bound eligible candidate, one durable accepted story row only on approval, and no accepted row or clock advance on unavailable, malformed or wrong-packet verdict. Reuse the existing fresh readback closure after model wait; no new cache, extra canonical reads, retry loop, or lease across the wait. Verify no calls on an ineligible route.
- [x] **Native relay.** In fresh owned roots, use the same unchanged open crossing for a literal contradiction and a non-asserted dream. GM replies come through the real relay; the independent fixture receives only the exact detached review packet. Require evidence-based refusal and successful replacement under a fresh digest in the literal case, one acceptance with no repair in the dream case, and separate clean terminal/daemon settlement for both. A socketless scripted verdict proves startup/transport behavior, not independent semantic judgment.
- [ ] **Qualification and checkpoint.** Reconcile narrow test ownership/categories and run the selected official cases. Independently review the source and evidence, including absence of default provider activation, shared secret propagation, raw packet logging, repeated settlement, and failure fallback. Save a verified working-branch checkpoint with no raw diagnostics. No `main` merge or issue closure in this slice.

No new runtime mode, build, test, live relay, or external provider access is claimed by this draft. GM prompts and worked examples need no change for composition alone; revisit them if gameplay or the actual repair packet changes.

## T023 source checkpoint (WIP)

The console host now has a typed optional session registration. The stock host
does not register it; no public flag, provider discovery, networking change,
or credentials were added. A registered factory returning no transport
aborts startup rather than running unaudited. A created transport is owned
across install and loop and disposed on success or exception. The existing
turn gate and readback/publish ownership are unchanged; no added reads or cache.

Causal RED (socketless target, before wiring): seven cases executed, one
default pass and six expected failures for skipped activation/disposal or
failure to refuse invalid setup. The focused selection retains the existing
catalog owner and adds no new test method to the inventory. GREEN and the
native relay checks are not yet certified in this checkpoint. Continued
work requires the exact bound/malformed/unavailable/wrong-digest controls
and separate native literal/dream endpoints with a disposable registration.

## T023 local verification, 2026-12-02

Verified source `ebd2bf0f0575bac7b10eef6b00e1a77205796c88` from the
remote working branch. Final Linux integration build: 0 errors, 199 warnings,
135.04 s (after a concurrent compiler exit 137 and a stale setup path retry,
neither a test result). The official runner, exact selection
`tests/selections/1516-console-reviewer-startup.json -NoBuild -Parallelism 1`,
executed 40/40 PASS: 7 composition/turn and 33 existing gate controls,
2/2 descriptors, no skips, duplicates, or timeout, complete owned cleanup,
235.803 s wall. A prior archive-only invocation failed revision detection
before discovery; the final run used the verified Git revision. The seven
composition cases cover default, bound, malformed, foreign, unavailable,
explicit missing transport, and loop failure with owned disposal. Rejected
turns preserved exact clock bytes and wrote no story row.

Native Debug build (0 errors, 50 warnings) used the actual Program and
session composition. The private build overlay only registered a disposable
socketless adapter with the typed console host dependency. It did not call
the engine installer directly. Each world and process owner was fresh.
The GM used the actual relay, while fresh independent reviewers received
only each detached synthetic packet and the common rubric. No external API,
credentials, real user saves, or published raw files.

- Literal claim (247.947 s): the fresh reviewer quoted the destruction and
  cited the unchanged open Eastgate–Alderwood route. Exactly one turn-42
  full replacement, revision 1, kept the original request and authority,
  unchanged clock/map/story and absent rejected prose at the repair cut.
  Replacement reviewed on a new digest; one accepted story row, 480→485,
  map/history unchanged, receipt not required.
- Dream first attempt (142.900 s): accepted exactly once without repair,
  but final daemon error count rose 0→2. Logs record an original read
  admission/completion refusal and a participating mutation/original-close
  refusal. The process stopped and all terminals closed, but this attempt
  did not pass full lifecycle qualification. No cause or fix is claimed.
- Dream repeat from another fresh world (108.596 s): explicitly nonasserted
  by a fresh reviewer, one acceptance, no repair, 480→485, same open map
  and unchanged history. This is a new verification, not a reclassification
  of the first run.

The literal and repeat-dream runs both had exact detached state witnesses
matching across cases, except narrative and per-world snapshot token,
normal terminal/bridge/daemon exit and EOF, original daemon stopped with
terminal settlement and zero errors, native guardian ECHILD and no
emergency signal, failure or deadline. Thus the new wiring is verified in
the local console build with an explicitly supplied test dependency.
Neither the launch dependency nor a production reviewer is registered in
the shipped default host.

Independent bounded source review found no blocker for the controlled
native verification. The seven checked-in tests exercise composition
directly, not Program/DI/RunAsync itself; the native proof covers that
route but is not a permanent Program-wiring regression. An explicitly
configured ineligible-turn zero-send control is also not covered by
those seven. A throwing registration factory also stops before the game
loop, but its exception is not normalized to the friendly unavailable
message used for a null return; review this with the future provider
configuration rather than catching arbitrary exceptions here. This remains
WIP: no qualified external provider, default
activation, browser/Windows qualification, whole-branch review, merge,
or issue closure.

---

## #1516 T024: reviewer through the existing game relay

Draft; no reviewer transport or menu implementation is qualified by this document.
Base: live-GM branch at 2d783626f96b7b1cc804c543877bc37f675fb879.
The separate local crossing adapter and 40/40 console tests are prior evidence, not same-relay evidence.

### Slice 1: independent role, existing Linux bridge

- Keep the original GM terminal, owner, and turn/repair consumer unchanged. Keep the
  production generic worker refusal. Add a role-specific verdict path with separate
  terminal/context, bounded detached evidence, and no GM applier or game-write capability.
  Game invokes no provider API and asks for no API key.
- Bind each request to its attempt digest. Run raw verdict through the existing
  MortalTurnAuditContract.Validate in the engine and revalidate live ownership before
  accepting. Unavailable, malformed, incomplete, stale, or contradictory verdicts
  cannot accept the enabled turn. Translate scoped relay failures to unavailable only
  after settlement; do not mask state publication I/O or owner-close cancellation.
- Keep instructions short and transfer immutable evidence separately. Do not paste
  all evidence or remove evidence to make the paste fit. Restrict the review role to
  that detached copy and a verdict sink; digest identifies content, not authority.
- Deterministic checks: correct digest but missing coverage; late verdict from
  previous attempt; prompt limit and packet limit independently; oversize, timeout,
  disconnect and close-while-pending preserve accepted story/clock and settle the
  reviewer ownership without a second apply. Disabled/ineligible means zero sends.
- Live Linux: false literal crossing holds, GM corrects on the same request, a second
  review of a new digest passes and exactly one corrected turn lands. An explicitly
  dreamed crossing is accepted without repair. Capture actual request, prompt and
  verdict UTF-8 sizes with configured caps, attempt timing and settlement. If the
  settled progression path re-reviews, record both digests and prove exactly one
  cycle and one matching receipt. Track GM and reviewer roles independently.

### Reproduced size boundary, not live qualification

On Linux using .NET SDK 10.0.404, the pinned MortalTurnAuditPacket serializer
expanded two synthetic JSON state documents, each with 350,000 Cyrillic characters,
from 1,400,024 source UTF-8 bytes to a 4,200,544-byte audit packet.
The pinned relay reader read it under the 16 MiB packet cap and rejected
the very same bytes as a prompt under the 4 MiB paste cap. The existing GM
request reader also accepted a separate synthetic prompt exactly at the paste
limit and rejected one additional byte. No real game state, model, or external
service was used. Result motivates separate payload and prompt; reviewer
unavailable handling, rollback, and terminal settlement remain to be tested.

### Slice 2: one explicit player setting, console and browser

Default off, shared local choice; no GM configuration projection. Read committed
value at the next eligible ordinary Mortal turn, and keep it frozen across repairs.
No archive can change the current player choice on Load. Use a shared write boundary
and existing pending-action guards. Preserve omitted-field and unrelated settings;
stale console drafts cannot overwrite a chosen browser setting. A browser Settings
readback is not proof the gameplay process sees the same value.

In the same gameplay process and GM session, enable in browser, invoke a genuine
review, and observe the pending screen: provisional world outputs not accepted and
composer disabled. Join browser action, GM request, exact verdict digest, and the
settled story row. Turn off in browser and see zero review requests on the next
eligible turn. Prove the same explicit control from console, pending-only refusal,
stale-draft behavior, and Save enabled → disable → Load → remains disabled and no
sends. Record Linux versus Windows separately.

### Detached capacity probe with game-shaped history (Linux, 2026-12-06)

This is a synthetic sizing and round-trip probe, not a live game or production
relay test. The executable used the pinned game receipt builder, report admission,
canonical fingerprint code, and audit serializer and verdict validator under SDK
10.0.404. It used the checked-in example map (5,541 bytes), Russian quiet-window
reports with five scope reasons, and no fabricated accepted play. Older receipts
were built once with unique source identities and the assembled history passed
the real history validator at each sample. The temporary console harness disabled
only the production instrumentation wrappers and stood in for the admission
error record type; no validator source was changed.

| Prior receipts | Original on-wire audit bytes | Prototype bytes |
| ---: | ---: | ---: |
| 50 | 392,522 | 208,666 |
| 250 | 1,863,137 | 943,977 |
| 1,000 | 7,383,144 | 3,703,982 |
| 2,500 | 18,433,152 | 9,228,988 |
| 5,000 | 36,863,152 | 18,443,988 |
| 10,000 | 73,723,159 | 36,873,993 |

Counts are accepted-shape synthetic *receipts*, not player moves; no measurement
from a real long campaign. The fixture covers paired history/map plus narrative;
other mutable domains, relay framing, and a real verdict exchange are excluded.
At each size the prototype sent one history and the exact appended record. It
first required a byte-exact append, rejected the nonmatching full representation
with an extra trailing byte, reconstructed the complete original/candidate audit
documents, preserved the audit digest and accepted the same typed evidence against
the new receipt. The original history was not summarized or removed. It added no
cross-turn cache and did not change current ownership or canonical storage.
5.55 s / 1,731,404 KiB max RSS was for the full multi-sample prototype process,
including simultaneously materialized original and reconstructed packets, not
for a single game turn, not a production memory budget or a speedup claim.

An append representation roughly halves the history-dominated case but still
grows indefinitely. It is not a recommendation to reconstruct and paste the
whole world, raise a limit blindly, or require the model to reconstruct bytes.
For the runtime design, test bounded reads of detached, digest-bound evidence by
the reviewer, so necessary old evidence is still available on demand and an
unread tail is never silently accepted. Before tuning defaults, separately
record actual GM paste, per-file witness/request/response and reviewer evidence
sizes, CPU and peak RSS on the same mature game, then run a capacity control
with decisive evidence late in the packet. No limits or product code changed.

### T024 on-demand evidence pages through the same bridge (draft)

The player's direction is selective navigation, not a sequential transfer that
the reviewer must reconstruct. Use two local, verdict-role-only operations
(names illustrative): `evidence open <section> [anchor]` and
`evidence next <cursor>`. An anchor is a typed turn or domain identifier, never
a host file path. The first request may start deep in the history directly.
Reply with complete records inside a serialized-byte budget and a continuation
cursor (or explicit end). Do not use the GM applier or add a provider API.
Existing helper transfer IDs and exact offsets are a precedent for correlation,
not an implementation of selective reads: the helper currently serializes the
entire outgoing payload. Do not reproduce that materialization or paste
requirement on the reviewer path.

Freeze the detached evidence per owner/generation/request/attempt. Bind cursors
to that scope, the evidence digest, section and position; repair and owner
retirement invalidate them. Keep a compact initial request for narrative,
review rubric, section directory and required-current evidence coordinates.
Track pages delivered for this attempt. The client must validate cited quotes,
pointers and values against the bound evidence and reject a verdict that omits
required current-turn coverage. Historical pages are available on demand, not
declared reviewed merely because a section was listed. If a claim cannot be
resolved with available evidence, the enabled review cannot accept the turn.
Missing/stale cursors and records that cannot fit a page return typed refusals;
no silent skipping or accepted-turn fallback.

Prototype (not connected to game or relay): indexed a 28,648,908-byte detached
history of 10,000 game-format synthetic receipts once, then selected turn 9,500
at byte 27,213,040 without walking earlier pages. First and next complete page
each took 11,990 UTF-8 bytes; the last response was 1,628 bytes, under the
32,768-byte prototype budget. Proved exact continuation and EOF, repeat
stability, sparse turn identifiers, stale attempt, invalid section/offset,
changed record bytes, oversized record and refusal of unserved citations or
unserved required-current evidence. This is an access-path test, not a model
comprehension, acceptance gate, memory-budget or live bridge result.

For implementation, index immutable source data once per bound snapshot using
the existing operation lifetime, preserving fresh turn/ownership checks. Do not
add a global cross-turn cache. Measure producer and late-page reader separately:
a small page is not a performance win if capturing it still reserializes the
entire history at each request. First live capacity case requires a genuine
reviewer to seek to a late decisive record, quote its exact pointer/value without
answer hints, and reject a stale cursor after same-request repair. Also show
one accepted turn and no duplicate receipt. No menu or runtime change here.

### GM reuse and the 1 GiB campaign boundary

The ordinary GM already chooses files by task, but `Read-BoeJson` reads,
hashes, decodes and parses a selected JSON file whole. Sending its already
serialized response in 32 KiB chunks does not bound reader memory. A shared
read-only domain page reader could therefore support both roles for growing
collections, starting with living-world history. Keep different authority:
the GM retains existing current-turn reads and validated publication; the
reviewer gets only detached evidence for this attempt and a verdict sink.
Do not graft either role onto the other's scope. No change to write semantics.

Separately, main and the pinned live branch have Save/Load reader budgets of
512 MiB total expanded and 64 MiB for a general archive entry (some entries
have tighter limits). A 1 GiB directory is not a 1 GiB expanded save, but if a
real archive payload exceeds the expanded budget, pagination of GM reads alone
cannot make that save loadable. Scope this as a separate large-campaign
qualification: demonstrate late selective reads by both roles, then actual
Save, fresh Load and accepted next turn on one large synthetic world with
bounded memory. Treat entry/total budgets, per-file materialization and possible
segmented storage as separate decisions. Do not claim 1 GiB support from the
28.6 MB prototype or lift archive guards in this change.

#### T024a: shared read-only history pager, first implementation block

Keep the pager under `tools/gm-relay`. This block accepts only a trusted
producer's detached JSON-lines history handle and exact expected digest, never a
path supplied by either role. Expose exact-turn open and opaque next; same response
format for both roles, separate pager lifetimes (even for identical history).
Each owner/generation/request/attempt/role gets a new pager; closing that owner
must close the pager, and a repair must not reuse the instance. This block does
not yet wire that lifecycle to the relay or advertise these commands to the GM.

Index receipt identities, source ordinals, offsets, sizes and exact hashes once per
immutable evidence segment. No global or cross-attempt cache, no retained record
bodies or full JSON response. Binary-search the index, pack complete original
UTF-8 records into bounded wire bytes, hash selected bytes again. No operation
advances or accepts a turn. The authoritative source freeze, close barrier,
mandatory review coverage and raw verdict validation belong to later wiring;
the pager's handle and digest are not authority to publish any game result.
Test direct late selection, next/EOF, stale scopes, mutation and wire boundaries
before integration; then test actual terminal ownership, GM/reviewer route
separation and a model-authored late lookup on Linux.

Local Linux component run: 5/5 pager cases passed; the retained synthetic
10,000-receipt corpus (28,648,908 bytes) yielded 31,650 / 31,650 / 2,914 wire
bytes for late turn 9500, continuation and EOF. One index build took 0.178 s;
those three lookups with JSON assertions took 0.0011 s, process peak 14,944 KiB.
Expected digest in this measurement was computed separately before timing;
this is not a production freeze, end-to-end memory, or relay performance claim.

Independent component review caught an exact budget edge: the complete EOF
suffix can fit with `null` even when the first row plus a cursor does not. The
new regression reproduced the refusal. The reader now computes the remaining
suffix size from two indexed offsets, then reads only the chosen records.
The bounded Python component selection passed 9/9, including byte-exact
Unicode, boundaries around both cursor and EOF, mutation in the second record,
invalid JSON, and stream ownership. This standalone Python selection does not
replace a catalog-owned production relay integration case.

The actual receipt builder and current history validator accept two receipts
with turn 12 under distinct session/request identities, and accept turn 0.
The isolated .NET probe reproduced both; the earlier strictly increasing
turn-only pager rejected that valid fixture. Anchors now use the exact
`(turn, sessionId, requestId)` triple, or a turn number if it is unambiguous.
Paging retains original source order, including when the ordinal index and
sorted anchors differ. The .NET-generated fixture and 10/10 direct Python
cases passed. The 28,648,908-byte source still produced identical page sizes;
digest plus index took 0.240 s and process peak was 17,420 KiB, component only.
The production snapshot and transport wiring are still required.

The local pager command decoder now accepts only `open` for the history
section (turn, with optional exact session/request pair) and `next` for its
opaque cursor. Neither the role, a file path, settlement nor a verdict can be
supplied by a command. The trusted caller still chooses the correct active
pager. The component returned byte-identical pages through direct and framed
calls for each role, refused the other role's cursor, and opened no records for
invalid frames. The bounded standalone Python selection passed 13/13; no
terminal, worker registration, or model dispatch is enabled by this checkpoint.

The bounded command also supports a source ordinal, a zero-based coordinate
into this exact detached history. Each response reports `firstOrdinal` so a
caller need not guess the pointer after seeking or following a cursor. A known
ordinal can open a record even if the exact triple would not fit into one
command. A turn-only lookup remains a typed ambiguity, never an arbitrary
pick. In production the section directory must expose useful ordinals or
lookup hints, without treating them as reviewed records or authority. The
standalone component selection passed 14/14.

#### T024b: next production join and gates

1. Capture detached receipt records from the ordinary application's verified
   `MortalLivingWorldPublication.DetachAuditSliceAsync` data, bound to the
   current signed generation/request and fresh readback. Keep original and
   candidate history identities and ordinal-to-pointer mapping distinct even if
   their bytes match. Reuse the already validated receipt DATA when exact
   content identity is established; do not add another query-time parse or
   hold canonical authority while the model reads. Preserve physical byte
   checks at the existing acceptance fence. A missing history is not an empty
   history or assumed coverage.
2. Register the frozen evidence for the active role/owner/attempt in the
   existing relay. Send only a compact directory and current required context.
   Route a read frame to the bound pager, never to `relay-apply-response.ps1`.
   Retire all cursors with the original owner and before admitting a repaired
   attempt. Add an actual maintained-relay test that proves authenticated bind,
   a late read plus next, stale cursor refusal and no GM publication from
   review traffic. Preserve the production generic worker refusal.
3. Bind raw review verdict and exact covered evidence to the same digest and
   fresh engine fence. Listing a domain or reproducing a digest is not evidence
   that its required current records were read. Do not replace the current
   validator with an unchecked pass. Address oversized individual records by
   defined domain subrecords rather than silent truncation. Run genuine GM and
   independent reviewer through the bridge, then the player menu parity tests.
   GM uses its existing read authority to acquire a separate detached snapshot;
   it must never use a reviewer handle to mutate state.

The current C# join has independent scale work before any end-to-end capacity
claim: `MortalTurnAuditPacket` eagerly encodes both whole histories into its
`InputJson`; the acceptance fence rereads full histories as byte arrays, and a
generic GM helper read fully serializes a file before chunking it. The local
pager does not eliminate any of those allocations by itself.

##### T024b capacity gate: distinguish preparation, binding, and page reads

Use named, non-overlapping measurements for (a) detached preparation from the
authenticated canonical receipt document, (b) first bind and repeated use
of that binding, (c) repair with an unchanged source and repair with a changed
source, and (d) late exact open and continuation. Exercise GM and reviewer
separately and together under the real relay. Record source bytes/records
read, parsed and copied, wire bytes, elapsed time, and observed peak memory.
Report mandatory fresh authority/integrity reads separately: they are not
optional, and excluding them from a page measurement does not exclude them
from total turn cost. Track the current owner, generation, role, turn request,
attempt, and original-versus-candidate source on each sample.

The real canonical source is a revision-2 JSON object with an `entries` array,
not the pager's detached JSONL. Positively prove canonical digest and detached
digest, exact ordinal/source/citation mapping, deterministic page bytes, and
that the acted-on verdict uses the actual late record. A repeated command on
the same open binding must not reread or parse the preceding history. A repair
must retire its old cursors even if the underlying data is byte-identical.
Index data may be passed forward only from an already authenticated owner
operation with proven unchanged source/projection identity. Role and attempt
authority never carry forward. Use changed-source and closed-owner controls.
Do not introduce a global cache or count a previous full parse as free.
Keep unknown, absent, empty and changed source cases distinct.

Current production costs to measure before claiming any reduction:
`DetachAuditSliceAsync` verifies and copies both history images; the packet
decodes and serializes both images into a single text payload; the verdict
validator builds parsed document nodes; publish/acceptance calls independently
perform fresh comparisons. The pager-only unit test now monitors both
`read` and `readline` during late open and continuation. A disposable negative
control inserting a needless prefix `readline` failed that assertion although
the page bytes still matched. Unchanged production pager: Python 14/14 passed.
This is not proof of the C# join, live review, menu setting, or large Save/Load.

Linux component capacity baseline at `0b4f0b22`: one synthetic detached
JSONL segment of 1,073,744,140 UTF-8 bytes (406,190 records) and a second
same-length version with one changed final record and a different digest.
Generation/writing and expected hashing of both inputs took 6.623 s outside
the pager phases; that is not production detached preparation. Bind in each
role reread and parsed all 406,190 records and the entire segment: first /
repeat / same-source repair / changed-source repair took 7.894 / 7.627 /
8.400 / 8.496 s for GM, 8.261 / 8.201 / 8.822 / 8.307 s for reviewer.
These are eight sequential component constructions, not parallel roles or a
live relay. Peak RSS of that whole Python process was 221,944 KiB, not a
per-role or whole-game memory figure.

Each late exact open and continuation read only 12 selected records (31,728
source bytes), no scanning `readline`; original wire sizes were 31,874 /
31,796 bytes. Each timed command including result decoding/assertions took
less than 1 ms. Old cursor refusal touched no source bytes, and the final
record distinguished the two equal-length versions. This establishes a
baseline and a production risk: small pages do not remove full-history
preparation or repeated indexing. Do not infer what share of a 1 GiB campaign
is history, exclude production revalidation costs, or claim integration.

#### T024b legacy GM search: source selection before story I/O (WIP)

`StoryService.BuildStoryContext` already points the GM to
`Tools/Search-GmMemory.ps1 -Source`. Keep its existing source, alias, actor,
result-order and limit semantics. On the pinned Linux PowerShell 7.7.0
control, `-Source world_events` returned the correct event but enumerated
stories and opened both unrelated files before filtering. The patch splits
the existing source selector once per invocation (no persistent cache).
It bypasses story enumeration for non-story sources and checks eligibility
before opening a story when a source can include stories. Keep the legacy
`journals` alias for paths containing "journal"; no state or authority
mutation, and no reuse between invocations.

Run `pwsh -NoProfile -File scripts/tests/gm-memory-source-selection.tests.ps1`.
The actual script now returns the same event with 0 story listings/opens.
Mixed aliases, exact case-insensitive story selection and unfiltered search
also preserve hits and only open the expected stories (4/4 on Linux).
This is not a bounded full-text search by itself: selected stories and the
other sources still use their existing read policies; `-Limit` caps results
after sorting. Do not infer bounded work from a small result set.

Live acceptance must log which actual evidence tool the GM chose from the
rendered guidance, and prove the late fact was recovered and used in play.
Also measure the cost of the reminder's exact story count when invoked and
the actual accepted-story append after cold browser Load, not only browser
input enqueue. Those are separate whole-file consumers. This checkpoint
does not wire the pager to the relay, qualify Windows or change the browser
append path. Independent review remains open.

#### T024b legacy GM search: independent JSON sources (WIP)

Apply the existing selector before opening the nine independently stored JSON
result sources, not only before emitting their hits. Shared actor-name inputs
are not independent result sources: even an exact story query can match only
the resolved NPC name. Preserve those reads, including the combined resident
profile/journal file, and preserve errors for selected malformed JSON.

Linux PowerShell 7.7.0: the expanded maintained script test first failed on
`ConvertFrom-Json` for an unselected malformed NPC interaction journal.
After the change, 6/6 controls passed. The exact story command opened only
the present NPC core and selected story in the instrumented fixture, found
the Cyrillic actor name absent from narrative text, and left the other story,
world events, faction chronicle and malformed journal unopened. Selecting the
malformed journal still reproduced the JSON failure. Existing alias, ordering
and unfiltered controls passed. No cross-invocation cache: this avoids unrelated
reads rather than reusing mutable game inputs. Selected files still use their
old read policies. This is not cursor paging, live relay evidence, Windows
qualification or independent review.

### T024 continuation after #1595 integration, 2026-12-25 (WIP)

The owner approved returning to the independent reviewer and paged read path.
Restored detached task sources at `6da9c7ed2220d72061b3dcdf47f60d3e2c14ef31`;
current remote `main` is `b54e1ab8155f73fb338f084087458e4c9c769402` after the
completed #1595 integration. The common ancestor is
`1efd1bfd7c9e3539e5e60c9a4014a7937fe51321`; task/main are respectively 564/242
commits ahead. A read-only `git merge-tree --write-tree HEAD origin/main`
reported 20 content conflicts (no working-tree merge). Do not treat old branch
results as qualification on the integrated runtime. Especially preserve current
main's contention/backoff, original-owner and one-execution rules, fresh
readback, shutdown, streaming Save/Load and browser history changes when
reconciling overlapping earlier work. No merge to main or issue closure here.

Fresh Linux recovery: exact task checkout clean; Debian 13 amd64; SDK 8.0.428
and 10.0.404, .NET/ASP.NET 8.0.34, PowerShell 7.7.0 restored from the owner's
Library packages. `PYTHONDONTWRITEBYTECODE=1 python3 -m unittest discover -s
 tools/gm-relay -p test_relay_evidence.py -v` passed 14/14 existing standalone
pager cases; `pwsh -NoProfile -File scripts/tests/gm-memory-source-selection.tests.ps1`
passed 6/6 source-selection controls. They are recovery baselines, not new
integration or production acceptance. No C# build/relay run during recovery.

Next bounded blocks, in order:

1. Reconcile task branch with current main in the isolated checkout, inspecting
   each conflicted owner rather than choosing an entire side indiscriminately.
   Reconcile test category inventory by ID/selector/contract; do not dispatch CI.
   Review actual combined diff and run narrow affected runtime/relay controls.
2. Replace the historic explicit Responses/API pilot (including registration
   and tests that rely on it) with a bridge-only reviewer. Do not connect any
   API/provider, request a key, or enable the pilot by default. Prove separate
   verdict-role lifetime, detached input, no GM apply and fail-closed outcome.
3. Connect T024b paging incrementally to actual production capture and transport,
   not just the Python prototype. First bind one current exact history section
   and prove late ordinal/identity lookup + next, stale cursor after repair,
   unserved required evidence refusal and role independence. For immutable input,
   reuse the established per-owner/attempt index only; no global cache, no retained
   whole-history response, and no reusing current acceptance authority. Measure
   distinct capture/bind/read work and bytes before claiming scale improvement.
4. Implement shared explicit default-off local settings via existing console and
   browser entry points; freeze the setting for the eligible attempt/repair and
   preserve across Load. Test actual enable→review→disable→zero sends.
5. Live Linux GM and independent reviewer acceptance with exact attempt digest,
   good/contradictory→repair sequences and one resulting story row per action;
   meaningful history lookup, then long-history capacity. Continue verified Mortal
   object-level scenarios from the #1516 plan. Native Windows stays unqualified
   unless independently executed. Do not repeat unrelated closed #1595 stress tests.

### Integration reconciliation after #1595, 2026-12-25 (WIP; not qualified)

The local merge of task checkpoint `2fa4ad5585c880f87817d52c7aa2a44418b01db8`
with main `b54e1ab8155f73fb338f084087458e4c9c769402` has no unresolved index
entries; both are intended ordered parents. Reconciled all 20 conflicted paths
at source level. Preserved main's current progressive owner/lease waits, status
coalescing, original shutdown progress, Load pre-send cancellation, streaming
history/save and runtime-only archive exclusions. Retained task-side Explorer
and declared transport tests using the actual advertised FIFO endpoint, optional
joined daemon observations, exact Mortal audit repair guidance and rollback-file
Save exclusion. The latest unique Mortal birth row is projected in the existing
streaming story scan with one disposable pooled row and no whole-file buffer or
cross-operation cache; parse the retained unique latest row only after EOF.

Catalog combined by exact ID and selector, 1,962 entries (1,844 byte-identical
main entries as records, 117 byte-identical task entries, one combined journal
selection control). Preserved task entry order and prepended main-specific IDs
rather than rewriting/reordering the whole catalog. Both daemon and launcher
PowerShell scripts parse successfully. Current Linux project restore from local
feed passes. C# compilation and all integration/catalog/actual relay tests
remain unqualified, independent source and outcome review pending.

Open reconciliation risk: the task's no-journal unsafe-inventory control and
main's zero physical inventory walk on journal-free staged admission encode
competing assumptions. The merged source currently keeps main's lazy path and
restricts any current-story inventory projection to a physical lease. Test both
controls; clarify the precise governed namespace protection, not blanket new
security scans or dropping a failing test. Preserve actual before-effect authority.
Existing snapshot-repair compatibility uses main's fixed optional observation
lease; verify old and new caller shapes, original graceful deferral and no false
negative before using either in a live turn. Do not replay after uncertain close.

No reviewer transport, cursor production wiring or player setting completed by
this reconciliation. No hosted CI, raw diagnostic publication, main mutation or
issue closure. No new cross-session cache; remaining physical fences stay fresh.

#### First merged source verification (WIP)

Remote merge `90998429ee3ba6951af6c8b18394b5d02b91d2eb`, exact tree
`3b08801f081142f73a2483fdd6add74ca692fbb5`, both original parents verified by
fetch and independent fresh shallow checkout, clean worktree. Linux client
build initially refused one diagnostic-marker overload after the source merge;
corrected it to preserve the original root and exact new Main marker names.
Client build of the remote merge tree succeeded (0 errors, 22 warnings,
90.71 seconds); Integration build and catalog discovery remain open.

The preserved post-terminal repair-grace fixture passed 6/6 including actual
read loss and all-busy bounded refusal. The latter made 197 synthetic attempts
in 20.022 seconds: this is **not** acceptable retry pacing for physical
contention. Next bounded block must reconcile the old fixed `snapshot-repair`
probe with current `repair-marker`/deferred observation and the user's common
1, 2, 4, 8, 16, 32, 60-second policy. Distinguish normal grace observation from
an explicit busy-file refusal, and never hold a new pin or falsely infer
absence. Keep the no-replay loss oracle; do not rerun the old 197-poll behavior.

The daemon joined-return control initially RED on the nested row because the
source-only fixture had no mock for the newly merged frozen-operation lookup;
with that narrow hash-bound stub it exposed missing return preservation in the
merged outer function. The fix retains the ordinary/nested return value while
consuming the internal deferred-operation handle in its owning branch only.
The actual source fixture consumer mode now exits 0; this alone does not
qualify live daemon behavior. No extra snapshot capture, file read or cache
was introduced. Independent review and category-owned execution remain open.

#### Optional-read reconciliation and scoped journal RED (WIP)

Official integration plan selected eight journal cases and two streaming cases.
Actual first category: 7 PASS / 1 FAIL, no skip/duplicate, completed owned
cleanup. The historical task expected rejection of an unrelated symlink even
without an actual journal, opposite main's verified journal-free zero-walk
contract; the returned exception was null. The corrected test now constructs
one actual encoded uncommitted intent, then proves original prelock succeeds,
physical lease opens, unsafe inventory refuses before any recovery, journal
bytes remain exact, and target stays absent. Production journal policy is
unchanged. The journal-free control remains unchanged. New test not yet green;
second streaming descriptor was not executed because runner stopped on RED.

Eliminated the separate obsolete `snapshot-repair` wire route. The normal
correlated read now uses only the existing original fixed `repair-marker`
observation through the maintained relay. A confirmed physical deferral
returns unknown immediately through the existing `Deferred` channel; no sleep
or repeat acquisition inside the read owner and no false absence. A caller
which omits this channel refuses instead of falsely accepting absence. It is
optional DATA only; normal repair watcher and required original commands
continue the existing authority and progressive wait contracts. Grace starts
only after an admitted nonmatching read, another admitted read after elapsed
grace can establish absence, actual transport loss still throws. This uses the
existing snapshot view, no new cache or duplicated wire/lock policy.
The narrow source fixture now passes 8/8 on Linux (busy once, negative then
busy, matching current repair, actual wire loss, elapsed grace, immediate
matching, zero-grace busy, missing deferral channel). The first new fixture
failed against the old implementation because it attempted a different wire
route. This is not live relay qualification; actual same-owner pending and
busy marker controls need targeted native verification before acceptance.

#### Current integration and unit checkpoint (2026-12-25)

Exact remote `492ed91d1eb6d3dfc14367a0aa2dc5aa25566597` compiled successfully
for integration (0 errors, 200 warnings, 219.43s) and unit (0 errors,
48 warnings, 62.03s). Four official unit categories completed 45/45, no
skip/duplicate, full owned cleanup in 45.187s: StateManager held highest-story
projection, bounded allocation/legacy scope, Mortal birth confirmation and
joined daemon-return. These qualify those selected behaviors at this pin only.

The next integration selection planned three descriptors / 17 cases, but
stopped at first category: protected-v2 reselection refusal hit its exact
expected original-protected-member error, two selections, zero physical locks
and zero recoveries; only old expected one pre-lock inventory walk was RED
(actual zero). 6/7 passed, no skips/duplicates, cleanup complete, wall21.875s.
The other two descriptors (eight journal transition/held inventory controls,
two mixed-line-ending streaming cases) did not run. Correct that outdated
observation expectation to zero for all pre-lock refusals, retaining the exact
failure reason, current journal/original bytes and no recovery checks. The
new separate held actual-journal unsafe-member control is not yet qualified.
No production change for this expectation correction; no reused authority or
additional whole inventory read. No live GM/reviewer outcome yet.

### Reconciliation verified and bridge-only migration, 2026-12-25

Exact test-only/doc checkpoint `3b15890bbe04e30387914274027e90d24f0e635e`
recovered in clean checkout, integration build 0 errors/200 warnings (247.25s).
Official 17/17 selected integration cases passed (7 strict reselection refusals,
8 held/transition/journal-free checks, 2 mixed-line-ending story projections),
3/3 descriptors, no skips or duplicates, cleanup complete (33.059s). Previous
45/45 unit results remain on identical production and unit sources. No broad
suite, live reviewer or Windows qualification. Move on; avoid repeating these
checks unless relevant behavior changes.

#### T024c bounded migration of the old pilot (implementation plan)

The owner already approved bridge-only, no model/provider API or key, and a
separate reviewer context. Remove the historical concrete `Responses` pilot,
not merely disable it. First introduce the provider-independent relay boundary:
`MortalAuditRelayRequest` carries a per-exchange GUID, fixed role `reviewer`,
exact packet digest, detached packet JSON and fixed reviewer instructions.
`IMortalAuditRelayChannel` is a verdict-only owned channel; it returns one raw
reply stream with exact echo of request/digest or unavailable. It owns and
settles its original exchange on cancellation/close; it never routes to GM
apply or creates game authority. `MortalTurnAuditRelayTransport` validates
exact correlation and the existing `MortalTurnAuditContract`, with bounded
inline request and verdict bytes, no retry or provider credentials. The
inline request budget is a temporary transport limit, not a save-file cap;
T024b production cursor wiring must replace giant inline materialization.
The old Responses envelope is invalid raw evidence. No new file/cache owner;
packet remains immutable attempt-local DATA and the engine fresh fence remains.

TDD: new relay transport controls for unavailable/lost/swapped request/digest,
pre-cancel, blocked body timeout, cap, exact packet and role, fresh exchange ID,
disposal and rejection of former provider envelope. Adapt existing real-turn
pilot fixture to fake verdict-only channel (not a live check). Preserve gate's
fail-closed results, missing reviewer, loop error and rollback. Replace old
HTTP-specific wire tests with direct strict raw verdict and instruction/packet
separation controls; keep evidence-value and current digest checks. Remove both
provider source files and their dedicated provider envelope tests/catalog refs.
Do not register a fake channel in default startup. This block is not actual
relay integration or player setting. The next block binds this channel to the
existing maintained bridge/relay with dedicated verdict-only independent role;
production generic worker refusal remains unchanged. Then attach selective
history provider to that same role, separate from GM writes, and test live.

#### T024c verified boundary and first actual relay role component (WIP)

Exact source checkpoint `9cb3a719eb0ad76cb5be9f0d1cabfdb58c62464f`
(tree `1132dc282a31e418803ceff7bea4ef17376d9b31`) recovered clean. Source removal
guard and both new relay-boundary classes confirmed all three unit categories
69/69 PASS (47 exact audit contract, 11 relay transport, 11 relay protocol),
runner 26.542s, complete cleanup/no skips or duplicates. Integration 40/40
PASS (33 ordinary audit gate, 7 explicit fake-channel engine fixture),
runner 286.999s, complete cleanup/no skips or duplicates. Unit build 0 errors
164.90s; integration build 0 errors 96.98s. New tests RED before role transport
existed; no provider API or native role was invoked. No game menu setting yet.

T024d first maintained relay component: `relay_review.py` isolates
`review-<exchange-id>` from the original GM `request-*` queue. A typed owner
contains native run ID, generation, session/request, turn and attempt. It
validates detached packet SHA and packet/owner identity, publishes header last,
uses existing stable `execution_gate`, and has one verdict publisher/one
consumer and terminal cancellation. A partial winner cannot be completed by
retry. `relay_worker.py` now offers only `review-inspect` and `review-answer`
for this role; ordinary GM commands refuse it. Raw verdict never reaches
`relay-apply-response.ps1`. Python selected 7/7 PASS, including actual
worker CLI subprocesses; initial missing-module RED then missing role command
RED. No native terminal/bridge dispatch in this block, no actual verdict from
an independent model, no production cursor or menu parity. This is a
transitional inline packet only. Reopen/compare exact detached content at each
commit boundary: no cross-attempt cache or canonical game file read. Publish
WIP before the actual adapter work.

Next connect this role to the original bridge/relay lifecycle. Bind the role
channel to the original OS-owned bridge/relay run and its actual endpoint;
not a path advertised by an untrusted worker, old PID or unrelated owner.
The bridge should issue a dedicated review operation, deliver a compact
role marker/descriptor and detached packet through the maintained route, and
retire exactly the original role exchange. A review worker receives a distinct
context; the GM apply path never consumes its verdict, and generic production
worker dispatch remains refused. Reuse the existing scope/closure gate, reject
unavailable/non-capable CLI without sending to a GM context. Native qualification
must include actual close after the original reply begins while its body is
stalled: one original settlement (or explicit retained uncertainty), no
resend, no accepted story/clock change and no GM-role interference. The
engine's current `CancellationToken.None` is not proof of session-close
cancellation; bind cancellation to the real role lifetime before claiming
close coverage. No provider-specific API, and no new global retry/cache.

#### T024d original relay process role-link (WIP)

`c62e9c0f` role queue and worker commands are integrated into the maintained
`relay_cli.py` via a dedicated `ReviewerLink`. The link is supplied through four
original bridge launch environment fields (`BOE_REVIEWER_LINK_ROOT`,
`BOE_REVIEWER_LINK_RUN`, `BOE_REVIEWER_LINK_GENERATION`,
`BOE_REVIEWER_LINK_NONCE`); absent means unchanged GM-only relay. The bridge
must create a fresh private run-local location before launching the original
terminal, supply exact run/generation and random nonce, verify the returned
`reviewer-ready.json` capability against the actual owner, and never trust a
worker's path/PID. A complete `exchange-<request-id>/request.json` with detached
packet/instructions and exact owner/digest binds one role queue request. Only
that queue's one exact raw verdict is returned; cancel and original close
retire the role, late bytes remain inert. The relay pumps at most once per
second while the original GM consumer is idle; it shares the existing queue
serialization and cancellation, not terminal paste or the GM applier. No
extra provider, new canonical writes, shared model context or retained history
cache. This component does not create the bridge link itself.

Linux direct selected Python run 12/12, 2.707s. The four link unit cases and
actual production `relay_cli.py` process under a real Linux PTY verify capability
registration, detached worker verdict, no ordinary GM queue/canonical apply and
original relay close acknowledgement. The PTY test initially RED because the
maintained CLI did not supply a reviewer-ready capability, then GREEN. This is
an actual relay-process test with a synthetic verdict and fixture-supplied
launch link, **not** a native bridge-owned role or game session/model result.
Next, implement C# bridge-side role link owner, dispatch command on existing
versioned endpoint, engine concrete `IMortalAuditRelayChannel` and setting.
Use the existing owner/session lifetime rather than adding active ownership
through arbitrary environment or a second GM admission. Test reached native
cancellation, close and exact receipt/body settlement from actual bridge.

### T024d C# original Prepared launch capability (next bounded block)

Create a fresh private role-link directory only after the actual production
Main record is Prepared, before native child preparation. Configuration
admission occurs earlier: it must not read a predecessor run's identity or
create role resources. The admitted configuration's existing child environment
is preserved. The launcher binds the exact new run/generation to a random
nonce; the external role cannot choose a destination. A receipt must match
all four fields and the original directory. No receipt or stale/modified
receipt conveys no capability. Retire only the original link after the actual
terminal has settled; no retry of uncertain dispatch or new GM mutations.
A positive native role exchange, cancellation, client channel, menu and
cursor remain separate gates.

Performance: one private directory per actual launched original, one
immutable environment map and nonce; no repeated game-state inventory or
packet parse. Read capability evidence fresh (no cache of owner or authority).

At remote 34566b85 (tree bb4dbe94), the test-first compile failed with
three missing ReviewerLinkLaunch references. After implementation, the exact
Linux unit build completed in 181.08 s (0 errors, 99 warnings);
gm-reviewer-original-link-launch passed 2/2, runner 14.408 s, full owned
cleanup and no skip/duplicates. This is only the original Prepared binding
and capability receipt unit slice. Native C# host role exchange and scope
retirement, user setting, cursor and independent reviewer live verification
are unqualified. In the next slice preserve original Consume validation and
avoid redundant worker-inventory evaluation; test malformed/closed readiness
and original peer disconnect with no replay. No provider/API or hosted CI.

### T024d reviewer wait: no repeated detached input read

The active relay used to revalidate the whole immutable detached input at every
pending verdict tick, even when no reply existed. A measured small fixture
recorded 9 successful metadata/payload/instruction reads (1,767 bytes total)
during three empty ticks. After the correction: zero successful reads of those
inputs on the three empty ticks, only the bounded reply-open attempt. On the
first actual reply, the same queue gate freshly reads the exact envelope,
request header, packet, instructions and verdict once, checks current ownership,
identity, bytes and digests, and consumes once. No new cache, no permission
reuse. A mutated packet after the reviewer has published still produces
uncertain settlement, with neither received receipt nor link verdict exposed.
Closed/cancelled, one-consumption, foreign nonce and actual maintained PTY
coverage remain green. Linux Python selected role tests 14/14 PASS (2.724 s),
after observed RED 9 vs 0 reads. No game/engine, actual C# host exchange,
Windows or live model qualification.

### T024d original C# link exchange

Bind one exact detached attempt to one private exchange directory. Publish
packet and original instructions, then the immutable request envelope last.
Wait for the small reply/settled marker, not whole packet reads. Freshly check
the original retained Main/input/terminal around admission and return. Verify
raw reply digest, exact run/generation/nonce/request/digest; a reply conveys
DATA only. A cancelled/failed in-flight request leaves a one-use cancel marker
and refuses any new request until a matching positive cancellation/refusal
receipt; an uncertain outcome cannot be replayed. No GM prompt, mutation
authority, or generic worker dispatch. No added cache: packet and instructions
are frozen once per exchange, pending polls inspect only tiny markers, raw
verdict and owner are checked at settlement. Native peer cancellation/EOF and
engine acceptance remain separate checks.

Exact a6b85626: RED six missing ExchangeAsync compile errors; GREEN unit
build 162.63 s (0 errors, 99 warnings) and 5/5 two selected categories
(2 launch, 3 exchange; 22.533 s runner, no skip/duplicates, owned cleanup).
This is a typed file-link protocol slice, not an actual bridge client exchange.
Next native fixture extends the existing relocated production Main/relay
setup: actual FIFO peer, actual detached worker inspection/answer, one
byte-exact raw verdict, an additional peer cancellation followed by refused
late worker answer; no ordinary GM request or output, original terminal stop.
Small start/grant and receipt frames bound the original owner and exchange.
Raw packet/verdict payloads follow with exact length using the same reader
and buffer; no double JSON string escaping or arbitrary inline frame limits
on save files. No provider, no game acceptance claims.

At 0a76bc53: initial native WIP build had one missing Services import; after
correction and preventing a refusal header after a verdict body started,
Linux 0 errors/99 warnings (167.04 s), selected native 1/1 PASS (12 s test,
26.637 s runner, no duplicates/skips, owned cleanup complete). Actual restored
production NativeLineage/FIFO host and maintained PTY relay used, exact
Unicode/raw role packet/reply via separate worker, second peer cancelled and
late role publication refused, no GM requests/output or turn completion,
original Main stopped. Guardian ECHILD, zero emergency/failure, no deadline.
Synthetic fixture worker, not actual semantic gameplay. Next actual close
control: truncated raw input, then observed large verdict header with its
body intentionally undrained before peer disconnect; prove no replay and
successful fresh distinct review on the same original plus ordinary scoped
stop. This is separate from engine/session toggle and cursor qualification.

Exact f86cce90 reply-body loss test: build 161.83 s (0 errors, 99 warnings);
1/1 native test PASS (14 s case, 28.945 s runner), no skips/duplicates,
owned cleanup complete. The actual production FIFO refused truncated input,
transmitted a 2 MiB+ verdict header while the body stayed undrained, observed
peer loss, rejected replay, then successfully performed a distinct reply and
late-cancel refusal on the same original. No GM mutation, scoped Main stop,
guardian ECHILD/zero emergency or failures/no deadline. Synthetic detached
worker only, not a live semantic model.

### T024d player selection

Expose default-off MortalIndependentReviewerEnabled in existing local
config, console draft/save and browser settings checkbox/public DTO. This is
a player setting, not GM projection, provider API or worker prompt. Read the
same committed config once under the existing accepted-turn entry lease for
an eligible Mortal turn; preserve the selected delegate through canonical
capture, repair loop and post-materialization re-review, not a mutable
mid-attempt toggle. Default/off uses no production reviewer exchange;
enabled unsupported/missing bridge refuses actual acceptance instead of
bypassing the check. Existing isolated pilot/hook remains explicitly scoped.
No new cache; local committed config is fresh DATA read once per eligible
entry, expensive packet/authority checks stay in their existing owners.
Existing Save/Load config archive semantics retained here; explicit live
cross-menu/reload and enabled/disabled gameplay qualification remain open.

Exact 555295e1: official settings/frontend 21/21, including actual browser
component both toggles and shared durable console/browser storage, production
frontend build PASS (26.854 s runner, 167.84 s C# build). Actual engine 41/41
(33 audit gates +8 pilot/production settings; 305.060 s runner, 221.18 s
integration build). New player-enabled/no-bridge control rejected one authored
turn without story/clock change or fake transport. All selected cases complete
with no duplicates/skips, full owned cleanup; no live model yet.

### T024d preserve choice on archive Load

A valid archived configuration must not flip the current local reviewer
preference. A real browser Save/Load inverse pair RED showed both true→false
and false→true lost the current choice; same-value and 11 old browser cases
passed after correcting the fixture to actual camelCase spelling. One case
uses UTF-16LE, another UTF-8 BOM. Preserve the exact captured live setting
from the original namespace image, revalidate via its existing source hash.
Derive only the archived Boolean token in the incoming configuration image
when values differ; preserve every unrelated byte/encoding, archived source
and staging manifest unchanged. The existing replacement transaction publishes
it with new generation, then applies the merged typed settings; no post-commit
rewrite. Same choice uses exact original archived bytes. If current config is
invalid but archive valid, no verified local choice exists; use default-off.
No new cache, no saved-file size or archive-integrity relaxation.

Exact a6a5d66e Linux: corrected archive-choice RED 12 PASS/2 FAIL (both
conflicting Boolean directions), GREEN portable-load-browser 14/14, 8 s
tests, 22.514 s runner, build 156.41 s, 0 errors/99 warnings, exact cases,
no duplicates/skips, full cleanup. Browser Save and actual Load restored
unrelated archived value and preserved raw config other than explicit
Boolean, with both UTF-8 BOM and UTF-16LE, immutable archive bytes;
matching choice preserves original bytes. No live game route claims.

### Native terminal test package restore

The former curated exact Node24.22.3 pin is distinct from the official
Linux x64 distribution binary of the same release. The allowed additional
binary is exactly a7ec1b37e6ff9d187e4198c5b6df9a4eb1c74dd31804fb3bac55cc4ceca1ac01,
independently matched against the official nodejs.org archive
SHA256 4f2b175a6d53a5c617a80dba2676238a0688cef28c6da4eba35c7d844e66fcfb
and pinned npm node-linux-x64@24.22.3 extraction. Existing original
acbe4b8d... pin remains admitted. Manifest must match actual exact allowlisted
hash and existing independent provenance/runtime version checks; unknown
binary and wrong manifest hash refuse. No production/sandbox change. Initial
actual terminal qualification RED failed at exact old single hash despite
verified candidate. Current official native qualification and source package
fences are next; no use of unqualified terminal to claim a live event.

Exact 43d6951e official Node fixture: actual owned terminal qualification
1/1 GREEN (policy/transport, real Unicode11 emulator and owned .NET
CursorTop, build 164.50 s, 4 s test, 18.999 s runner; both guardian exits
and EOF/restore assertions). Mortal phase evidence 38/38 GREEN. The added
manifest wrong/unknown binary refusal raised the expected test inventory from
11 to 12; after updating the exact fence count, 12/12 PASS. No program
runtime behavior changed.

The live fixture now optionally takes a pinned Boolean ReviewerChoice.
It must observe the actual main Options selection, then each fresh selected
Settings row, status before/after toggle, Escape/save and durable config
readback before the ordinary Continue route. No configuration injection or
new game permission. Its data-oracle RED refused the previously unsupported
main Options selection; GREEN 13/13 including stale/ambiguous selection
refusal. Actual live player menu/GM and reviewer run is the next gate.

### Active original relay and console settings

The first genuine player-menu attempt on a8494c14 reached Options with
the original Linux FIFO GM relay running and displayed “Main run metadata
or original owner admission is unavailable”, before the first Settings
row. No gameplay request or reviewer invocation was sent. This is not a
transport-size or semantic-review failure. Physical guardian cleanup
observed ECHILD, no emergency signal or deadline; the failed UI driver's
logical shutdown was unconfirmed and that world is not reused.

Dedicated native regression gm-reviewer-active-console-settings reproduces
the same IOException inside ConsoleSettingsSession.OpenAsync using the
actual original running bridge: 0/1 PASS, 9 s test, 23.202 s runner;
guardian ECHILD and ScopedRetired true, zero emergency/failure/deadline,
0 build errors. Direct canonical lease acquisition was missing
participation in the existing Main. Open now uses the existing current
session participating scope with an explicit missing-generation veto;
mod listing, synchronized acceptance and reload use the exact captured
draft generation through the existing bound operation. Save already used
that mechanism and remains unchanged. Each operation closes its owner
scope before interactive input; no new lock, retry, authority, cache or
gameplay command is introduced. Reload stays marked required until its
operation has closed successfully. Browser settings already use the
existing participating coordinator.

Native GREEN 1/1, 10 s test: enabled through console settings, reloaded,
confirmed synchronized settings, disabled and reopened; exact original
Main remained Running with its retained worker inventory, no GM or reviewer
command was queued, scoped stop retired the same identity, guardian
ECHILD true, emergency/failure/deadline zero. First selected neighboring
run 32/33 passed; the one legacy menu-script failure was its navigation
target (four Down keys now chose auto-discard, not QTE after adding the
reviewer row). Corrected the script to reach the original QTE command;
the original fault injection and recovery assertions are unchanged.
Rerun portable-console-settings-session 33/33 PASS, 2 s tests and
15.967 s runner, 0 errors/48 existing warnings, no duplicates/skips,
full cleanup. Includes new missing-generation refusal. First GREEN
production/test build 170.42 s, zero errors/99 warnings. Actual visible
menu and independent semantic multi-turn qualification still pending;
no task closure, no Windows claim.

### Actual console relay, independent decision and same-turn repair

Linux exact published source f57fedc33ebff7851af342cc78d59beac36ef3d4
(tree 1d86e3090797b7496abd839007cc6fc1f9dc2de7). Fresh real client/daemon/
native FIFO Main and maintained relay from pinned build. Setup-only turn41
offscreen Mortal seed. Main menu Options while relay was Running: observed
independent reviewer toggle disabled→enabled; saved, confirmed persisted
local config, selected Continue, entered one genuine five-minute wait.

Live GM intentionally generated a narrative-only contradiction to the
accepted map: the named Eastgate to Alderwood footpath was asserted
collapsed and closed, but its canonical access remained open. The actual
GM response executed once through the relay, not a synthetic reviewer
fixture. A separate no-history reviewer context received only the detached
role packet (16 documents); it independently cited the native original and
candidate open access at /links/0/access and returned FAIL. The original
relay received its digest-bound verdict:
packet 68cbfb234db2d62517012e0dc1a265f7cce9559512909d90df2e50b753677ba0,
verdict 40606238b59fcd7d4a09c603f0b8dd5b0834fe2b4203b0437778ee8b9e4a79e3.
The client generated real mortal_living_world_audit_disagreement and
same-request full-turn resubmission, restoring the clock to 480 and
empty mandatory GM output. GM answered the actual repair request once
with corrected narrative (path still open) and the same five-minute
wait. A second isolated no-history reviewer received only the distinct
16-document packet and independently returned PASS; packet digest
0e20d70d296a49e4b7ff8153c70318c90729f8db1ba0f98136db24a9d348560b,
verdict c5ac796d5d30dd12754c2071e5d757d1ac0f0cb79eb98616fa3b8435a78e5b16.
Real relay received both once; both GM command executions exited 0.
No API/provider calls, no readiness override or direct mutation.

One player action, one accepted turn42 (same request), exactly one new
story row; clock480→485, only corrected narrative persisted. Typed receipt
valid, NotRequired (no due world/faction cycle); original/history receipt
counts 0→0. Story SHA256 before
863b8ac89bd61c9b09c5e5d673a62ce19b8dc10c4c6e1a8beff7755452bd41d4
and after
99639fece711e3b4b4312b3a68068bb670d9c3ba1b7ed96c2e7e9601f2320148.
Normal client exit/EOF/terminal restored; exact original owner Stopped,
one shutdown attempt, relay closed, guardian ECHILD/exit0/emergency0/
failure0/no deadline; elapsed310.333 s. Local bounded probe result digest
059d2ea65116a8d75027ea047481013559504f430cfbeb81da7147efe69cda1a.
Raw files remain local; this does not qualify autonomous scheduled-cycle
changes, large-evidence pagination, browser opt-out or Windows.

Retained follow-on turn43 initially refused before player input: original
bridge startup failed with “Linux main requires the portable OwnedTerminal
transport”. No game action, reviewer request or accepted turn. The turn42
autosave's actual config had the reviewer enabled but the console settings
save had silently replaced PascalCase bridge and unrelated audio settings
with defaults (ConPTYBridge/Auto, music/sound on). The bridge reads both
current profile spellings; the client's shared serializer reads only
camelCase. The first phase setup had used PascalCase profile names and the
running bridge had admitted their exact values. This issue demonstrates
configuration-consumer disagreement even with successful live turn and
clean original stop. Do not treat the failed follow-on as a continuation
token or manually overwrite the old world to hide the issue. Add focused
profile-retention and ambiguous-case refusal checks before changing source;
repeat live in a fresh world after publishing the correction. Guardian
physical closure ECHILD/no emergency/no deadline; failed driver's logical
owner cleanup was not established.

Configuration agreement correction: the settings-only reader now uses the
same case-insensitive property-name interpretation as the existing bridge
for valid current profiles, and retains StrictJsonAuthority duplicate
refusal (including conflicting case variants). Ordinary settings load and
archive reviewer-preference token selection use the same settings reader;
all canonical game-state JSON options and the camelCase config writer stay
unchanged. No profile substitution, new transport, lock, API, or retry.
Native strengthened RED failed exactly at the console draft losing the
actual Running Linux profile; guardian cleanup green. Unit RED 33 PASS/
2 FAIL: current PascalCase profile and conflicting duplicate. Both now
pass. Exact official selected Linux GREEN: 110/110 in five descriptors
(1 native active console; 37 bootstrap; 35 console; 16 browser Load;
21 prepared browser settings), 67.408 s runner; build 159.61 s,
zero errors/99 existing warnings. No skips/duplicates, complete cleanup.
Native verifies unchanged OwnedTerminal/NativeLineage, original command,
input profile, original owner and no role command after both toggles.
Browser read/write retains the current profile and audio choice; real
archive Load preserves the current reviewer preference across both
PascalCase inverses (UTF-8 BOM and UTF-16LE) with exact token-only changes.
The next fresh live continuation must demonstrate a profile surviving
a shut down/restart, followed by an explicitly disabled reviewer and
exactly zero reviewer invocations on the next eligible turn.

### Corrected profile: live opt-in then opt-out on retained world

On exact published 7a75c6da4d8ef1a418a23c61d921d24b4a150ea5 the first
fresh turn42 reached actual accepted gameplay with preserved Linux profile
and an independently generated PASS, but the default bridge-first fixture
shutdown overlapped a subsequent daemon poll. The daemon received
Original admitted daemon read refused while Main retired; errorCount1
and DaemonSettlementFailure were retained despite accepted row, normal
terminal EOF/exit and exact Stopped owner. It is not a continuation token.
This is a retirement/admission ordering failure, not proof of sharing
contention; no broad retry or error suppression was added. The existing
authenticated cooperative daemon-first fixture route was then explicitly
selected for BOTH fresh phases (BOE_FIXTURE_COOPERATIVE_DAEMON_STOP=1),
requiring exact original daemon PIDFD identity, consumer return and
cooperative settlement before sole original Main shutdown. Independent
bridge-first retirement robustness remains a distinct open concern.

Fresh same-world session seeded_live_mortal_aecd1839290647c0bfd4f21688a41ad6.
P01 ordinary actual menu disabled→enabled; actual wait, one relay GM
execution and one independent no-history semantic reviewer pass, 16
documents/clock480→485. Digest-bound received reviewer packet
f34f6a7603f08c14e1e74ba6c5f6bad51b4257dabb5dd6bd583fd4b42d78a80e,
verdict 0af99a2bcee77c11822858a911eb90e287aadf096e4367bd1f9dcea5f14a59f1.
Exactly one accepted turn42 and story row, valid NotRequired cycle
receipt, no repair. Current config and actual auto-save42 retained
OwnedTerminal/NativeLineage, audio disabled, reviewer enabled.
P01 result digest 4bdcfc812e910727eb62e2ef546ad31088ded426def8413b29d5880822c13fb8,
164.177 s, daemon1 turn/errors0, cooperative settlement, original Main
Stopped, normal terminal closure and guardian ECHILD/exit0/emergency0/
failure0/no deadline.

P02 accepted predecessor-gated same-world restart with new owner, actual
menu enabled→disabled then one player action and exact original GM
execution for fresh request abf783653d5a4c3694d2c206561a66bb, turn43.
Queue contains one GM execution and ZERO review requests; no synthetic
verdict, no role worker invocation. Accepted one new row, clock485→490,
both phases' valid NotRequired (no due cycle), row turns41 setup,42,43.
Exact story SHA joins p01 after and p02 before
4d7d82078f03b0e5d662eb0048870e1a103317cb4eef4b3082ae511d98f14804;
p02 after b4b0c9c9845bfc434db93015b661473c8db8f529188575b1714f63a4bb84082e.
Actual autosaves SHA42 790948fdb25bfb0e920a6935d9c90ded3dcc0e37c5d5499a55617ee4ed73b4c9,
SHA43 d55ed4c841b83211b9a9768cc83ceb3adf45c9817ba0b2a7c4744191265ebab9;
both retain exact intended owner backend, reviewer choices true/false,
and final local profile remains disabled and audio off. P02 result
afe12d719e3d1fac703f02e6d20b1167da2240a59290796296b39cd02f176c14,
122.599 s, daemon1 turn/errors0, original cooperative settlement and
Main Stopped, all normal EOF/exit, guardian ECHILD/exit0/emergency0/
failure0/no deadline. No provider/API or hosted CI, no raw files committed.

This qualifies the ordinary console on/off and next eligible turn using
the existing game relay on Linux with coordinated shutdown. It does not
qualify native Windows, browser visual/actual turn opt-out, large-evidence
pagination or an automatic independent adapter for arbitrary CLI backends.
The existing negative→correction same-turn qualification is separately
recorded on f57fedc3. No task closure.

### Browser confirmation before navigation

Actual SettingsView controlled-component RED: committed reviewer on,
click off, immediately navigate/unmount before dispatch. No POST, persisted
on, yet the checkbox displayed off and no pending notice. Root cause:
the generic 500 ms optimistic debounce cancels unsent work on unmount.
The reviewer choice now dispatches immediately through the same serialized
owned settings queue; it displays the last confirmed value and explicit
pending text while the original response is outstanding. The checkbox is
disabled during that pending interval. Before unmount, an unsent choice
cannot appear confirmed; after a sent write, existing response-ownership,
uncertainty and no-replay behavior apply unchanged. No change to ordinary
settings debounce, endpoints or game acceptance authority.

Vitest RED 1 failed/1 passed, exact visible-versus-durable mismatch
(official runner build succeeded, raw Vitest report retained). GREEN 2/2,
immediate controlled enable/disable and immediate unmount without false
off. Neighboring Node contract initially could not start because an
existing extensionless woundPresentation import was unresolved in compiled
ESM. Exact .js spelling restores resolution without behavior change.
That revealed a preexisting source-test expectation missing the existing
hold-ready-on-failure parameter introduced in the shared refresh hook;
updated only that exact source assertion, retaining all publication-owner
checks and runtime scenarios. Final official two-category frontend
typecheck/build and focused verification: 3 descriptors, 8/8 runner
cases PASS, 16.082 s, no duplicates or skips, complete cleanup.
This is component/build evidence, not a real Firefox turn or a claim that
a pending/uncertain request is durably applied.

### Browser idle canonical NPC inspection

First actual Firefox startup opened the shipped local client and scene, but
the composer stayed disabled and no player action or GM/reviewer request
was submitted. A second run with actual read-only game-screen diagnostics
proved canStartBrowserWrite=true but actionComposer.canSubmit=false,
because of world validation. On a separate fresh offscreen seed with the
actual web host and no bridge/model, GET lifecycle/dashboard reproduced
exactly two npc_existing_inventory_resend_forbidden errors for the
settled captain and courier UpdateNPCs inventory ([]). Ordinary admitted
pre-send validation for this same explicit seed had zero issues. The
failure driver previously retired the bridge during unsuccessful teardown
before its still-polling daemon; those connection failures are not evidence
that a player action was dispatched or an independent idle relay failure.

The existing read-only historical inspection path now admits a complete
settled UpdateNPCs inventory carrier only when original status is Missing,
exact permanent NPC identity and canonical current-map location match,
historical materialization validates, and all ordinary pending markers
and the pending-snapshot namespace are absent. Read-only selection and
non-response purpose are mandatory; one invocation-local map observation
is reused, no new publication authority, no cross-call cache, no general
relaxation of raw responses, active/orphan state, or inventory reducers.
Actual BrowserLifecycleDashboardService offscreen unit RED 29/30 PASS,
one exact two-issue failure reproduced. GREEN 30/30 (11 s tests,
25.744 s runner, build141.78 s zero errors/99 warnings), including
unchanged actor bytes, raw-response refusal and active/orphan controls.
Neighbor retained NPC scene continuity integration 17/17 (8 s tests,
22.145 s runner, build92.17 s zero errors/149 warnings). No skips/
duplicates and complete owned cleanup. Actual Firefox on/off and live
gameplay rerun remains required; no claim about cursor or acceptance
from these inspection-only tests.

### Browser original preparing-state pre-send (component checkpoint)

The fresh actual Firefox run on a5fa0281 used the shipped web host, the
console GameEngine consumer, daemon and native FIFO relay. The real
Settings checkbox changed false to true and settings POST returned 200.
The player action reached the console and its exact pending original moved
to preparing. The client displayed the player-safe rejection before any GM
request, response or review; zero accepted turns. The diagnostic driver
later timed out (300 s) and its failure-path stop did not qualify normal
daemon/bridge shutdown; native host guardian reaped all 14 child processes.
The subsequent BiDi keepalive error is not the primary turn refusal.

A new actual GameEngine browser-binding component repro with the same
offscreen actor seed and test GM/reviewer hooks reached the same rejection
before GM: exactly two npc_existing_inventory_resend_forbidden codes for
settled UpdateNPCs inventories. The ordinary console route already uses its
authenticated current-state interpretation; browser preparing used the plain
response-sensitive validation. Only the Mortal browser pre-send now uses
the existing full read-only current-state interpretation, after authenticating
its exact preparing original/owner and absence of active/orphan markers.
The original and marker absence are rechecked before staging. No terminal
validation or raw GM-response rules are relaxed and no new authority or
cache is introduced.

Official focused RED 0/1, 2 exact errors, runner 19.639 s, owned cleanup
complete; initial GREEN 1/1, runner 76.583 s. Final focused verification 5/5
(64 s tests, 80.677 s runner, final integration build 92.46 s, 0 errors,
149 existing warnings), zero duplicates/skips, all test-owned roots removed.
The positive uses actual browser-binding ProcessPlayerTurn, fixture-authored
GM/reviewer, one GM and one review call, accepted turn42, removed pending
action, unchanged NPC bytes and the accepted story. Four negative controls
refuse queued phase, changed pending identity, active repair and orphan
snapshot without clearing original evidence; the test then removes only its
injected fault. Fixture compile failure (generic return inference) corrected
before final execution, not counted as behavioral RED. Related targeted
regressions and fresh actual Firefox on/off with independent role are still
open; no hosted CI, raw diagnostics, Windows, cursor or whole-feature claim.

Neighbor lifecycle regression triage: both existing fr063-hot-browser-stage-
lifetime cases failed before their intended stage/terminal cuts on the new
3939fd68 tree, then reproduced the identical two failures on rebuilt parent
a5fa0281 (0/2, owned cleanup). The baseline diagnostic test logger proved
both refusals are mortal_location_storage_access_projection_mismatch:
the old FileSystemExample fixture has an accepted map but no client-owned
storage_access.json. This is an existing fixture problem after #1515, not a
new preparing-state regression. The test now builds the actual canonical
storage projection through the same producer used by MortalLiveSeedBuilder,
validates it, writes it before queuing the original, and retains both
original staging/closing assertions. Diagnostic logging is retained to
explain any future failure before the test reaches its intended cut.
Official GREEN 2/2, 23 s tests, 37.551 s runner, build 204.23 s (0 errors,
201 warnings), exact categories, no duplicates/skips, owned cleanup
complete. No production or save migration change. Other neighboring
categories were not reached by the earlier stop-on-failure runner and
remain separate from this bounded result.

### Browser accepted-story checkpoint and daemon read handoff (WIP)

After the preparing-state correction, the remaining focused regression run
passed 63/63 (33 integration, 30 unit; runner 270.989 s). Together with
5 new preparing tests and 2 corrected lifecycle tests this is 70 distinct
component/control passes. No hosted CI was run.

Actual Firefox on/off proof is still incomplete. A fresh real browser
session reached the actual GM/FIFO relay, separate independent reviewer
(16 detached documents, PASS, exact packet digest, reply received), but
the fixture's 300 s observation expired before client acceptance. A second
fresh original, with 600 s per-turn observation and unchanged native
guardian 750 s maximum, independently repeated the roles and accepted
one turn42 story record and autosave. The browser ON setting was durable.
The console did not return fresh player control. The daemon had already
exited with a reproduced typed read refusal: after the correlated Ready,
the optional repair marker observation was deferred, then the trajectory
producer attempted validation_auto_rollback_report.json while the client
owned terminalProcessing. No second action/turn is qualified; these
failed-probe shutdowns are not normal settlement.

New daemon regression: actual PowerShell Process-Turn and the actual
trajectory writer, controlled exact helper refusal at the prepublication
rollback-report read, matched case RED with fatal original-read refusal
and one subsequent status attempt. Candidate passes the same retained
dispatch-bound identity only to successful terminal trajectory's
prepublication diagnostic reads, clears it before directory creation and
ledger append, and retains the existing exact original/positive-close
handoff proof. Generic, wrong-generation, uncertain/failed-close and
post-publication refusal remain failures; no mutation/replay is granted.
Four direct trajectory cases and complete actual PS aggregate pass.

Three stale old fixture assumptions reproduced on the previously published
parent: deferred optional marker should open once (never three), absence
grace is an elapsed interval (not an exact timer-dependent poll count),
and actual admitted absent request is one read returning null (not a path
hint with zero reads). Corrected only those controls, preserving lost-read
and original status-failure checks. Official two daemon categories 25/25,
38.304 s, zero skips/duplicates and complete owned cleanup.

A separate actual framed helper test extends existing terminalProcessing
case with the live rollback-report path: unscoped and bound reads refuse
without DATA or publication; only exact bound read carries typed handoff.
Its terminalHandoffCharacterized flag was true (including those checks).
However, the full older gm-daemon-browser-heartbeat-phase category returned
0/3 due to other existing status/observer assertions (including
RepublishedAfterStage false). Parent comparison is still required before
attributing those failures. This WIP is not feature acceptance, native
Windows qualification, successful normal browser closure or cursor paging.

## #1596 infrastructure integration WIP (2026-12-28)

Remote #1516 checkpoint 75f47d8ce77cb376cb71cedca19f4a2f3b45387b;
remote #1596 final live and cold-load evidence
b83b164735d6a280d5d844d69db7a4964110b587. Merge in isolated feature
checkout only; eight textual conflicts resolved conservatively:
union original scenario admission/dispatch modes and fixture routes,
published transport deadlines and exact console declared admission;
preserve post-confirmed-close diagnostic receipt, selected original
owner wait retirement after successful admitted consumer return, single
AllowMissing pending read (retire initial read scope after admission),
typed initial-owner deferral and postterminal trajectory handoff scope.
The catalog keeps all 1969 #1516 entries in original order with the
three #1596 additions, exact object text for unchanged entries and
one independent modified category (1972 total).

The actual PowerShell terminal-progress valid fixture (19 handoff modes,
8 initial-owner cases and retained subordinate controls) exited 0.
All seven separate pending selection/absence fixture invocations exited 0.
No managed build, full native fixture qualification or merged live
browser qualification yet. Automatic merges still require review:
original Main lifecycle, browser read/backup ownership, relay gate and
separate reviewer link, and exact source/contract provenance.
Don't claim old standalone #1596 runtime pins for merged code.

Next: validate source/merged worker and actual daemon, build real
client/bridge and frontend locally, focused bounded regression on both
original feature paths then ordinary Mortal live offscreen NPC/threat/
faction and independent reviewer with ON/OFF checks, player return,
complete object consequences and readback. No external API, hosted CI,
raw logs, main merge or issue closure. The merge itself adds no new cache;
original operation-local data reuse and fresh authority checks remain
required, no speedup claimed. This is a WIP recovery checkpoint, not
acceptance.

### Merged builds and stale early-refusal test corrected (WIP)

Remote merge 844261ee (tree caf7f999421fb36505b1fa6da03fd12a4367c257)
was recovered in a fresh clean GitHub checkout. Offline authorized local
feed restore passed for client, integration, unit and bridge. Actual
frontend typecheck and Vite build passed (64 locked packages, 432ms
bundle, existing chunk size warning). Integration build 126.14s,
201 warnings/0 errors; unit 35.56s, 48 warnings/0 errors; bridge .99s,
0/0. Actual relay/evidence/reviewer/link Python tests 28/28.

Official merged plan selected 24 descriptors and 198 cases, exact
catalog; initial execution stopped at descriptor5, 20 PASS / 1 FAIL,
no skip/duplicate, cleanup complete. The failure was the early new
helper in BrowserOriginalAdmission_DaemonHeartbeatRefusesBeforeEffectAtBothAdmissionCuts:
expected exit2/empty output, actual exit0. Both parent test bodies had
the same obsolete expectation, while #1516's existing explicitly
settled Linux pre-effect protocol emits the sequence0 false
browser-phase-deferred frame. The sibling early-phase test already
expects it. The actual command-level refusal, typed failure diagnostic,
original close identity, bytes, and absence of turn_request assertions
remain unchanged. Test-only correction requires exit0 and exactly the
three-field deferral (no Ready, grant, projection or mutation authority),
not a waiver. Rebuilt integration 61.57s, 150 warnings/0 errors; focused
official category GREEN 3/3, runner30.902s, no duplicates/skips and
cleanup complete. TRX 20261227-154812-219-105-11c42501822c47db8f7b078c86a40d41-categories.
No production change or new cache. Repeat full selected merged set;
19 later descriptors not executed on the first run.

Fresh ordinary offscreen-dual-due runtime/seed preparation from exact
844261ee also passed: 32270 source/1059 output pins, 707 published
runtime rows, package c16ce1eeba5558954e07b228026eecfe3a329d232179eb16ce23edc2218f4ed7.
The fixture-only correction does not change that production runtime.
Actual browser session still unrun. No broad acceptance or closure.

### Actual merged Firefox turn42 blocked at repair admission (causal WIP)

Exact merged production 844261ee, unchanged by test-only 89460b57.
Fresh offscreen dual-due runtime, seed minute1921, world/faction markers
1680/480. Real native client, bridge/FIFO/daemon and shipped local web
host; real Firefox browser UI opened current chapter, persisted reviewer
false→true, submitted exactly one five-minute wait from the chambers.
Original authenticated action/request 5022815c8dfc481d87330dad1a05785c,
turn42. Actual GM response authored after the live delivered request,
13 writes, four private autonomous events; local relay consumer exit0,
child exited and I/O drained. Normalization reached actual captain
240min/step1, courier location forest, spore and forest condition,
guild/road progress and private history. These are unaccepted candidate
effects, NOT an accepted turn or independent-review proof.

Actual validation repair (attempt1, in-place) reported both existing
NPC carrier resend/historical-envelope/inventory diagnostics although
the reduced canonical UpdateNPCs retained both exact existing envelopes,
captain and courier results, NPCsInScene empty. Also exact invalid
faction_projects.activeProjects[0].factionName (null). The submitted
valid-target partial project command omitted optional outer factionName;
the existing reducer constructs an explicit null and merges it into
the existing project, losing the old name. Existing partial-update test
only exercises the named command. Extend the same test with omitted
name for unchanged and explicit project names, retained same-ID other
owner/siblings/history; establish RED before production correction.
Distinguish correlated NPC error as its own follow-up; don't falsely
move off-screen actors into the player scene to silence it.

Repair delivery itself did not reach the original relay. Client posted
the current actual repair while its browser original remained in
terminalProcessing. Repeated helper open responses correctly reported
before-effect browser-phase-deferred (sequence0); idle observations
deferred, Process-RepairRequest cannot enter its body. This is a
logical wait cycle, not permission to unconditionally repeat or bypass
the phase fence. No repair or independent review packet was created.
Original run timed out at 669.125s, 1 real action, 0 accepted; logical
cleanup unconfirmed, no normal stop claim. Outer guardian ECHILD
driver1, 19 reaped, zero emergency signals/failures/deadline. Preserve
original evidence; no replay or raw logs in Git.

Next bounded work:
1. Correct project partial-update omission with actual RED/GREEN and
   unrelated owner/explicit name controls.
2. Qualify the normalized historical offscreen NPC carrier under real
   terminal validation and any same-request repair.
3. Establish exact repair-wait original capability and proof: only the
   authenticated current action/generation/session/request/turn/attempt,
   current positively published repair and owner awaiting it; permit
   its bounded repair observation/dispatch through normal relay flow,
   retire on readiness/replacement/cleanup, retain all ordinary
   preparing/terminalProcessing refusal and unknown-outcome controls.
   No broad phase relaxation, blind retry, or external model API.
4. Fresh real Firefox dual-due action and separate detached reviewer,
   actual acceptance, browser fresh player control, canonical consequences
   and normal lifecycle. Explicit ON and OFF and retained-world continuation.
   Detached reviewer cannot infer player current-location transition
   without authenticated original and fenced candidate location evidence.

Two earlier harness preflight refusals happened before any game child
or action (missing pinned trace launch profile, trailing newline in
action); corrected launch inputs only, no replay. Terminal package
extension verified official Node24.22.3 binary a7ec1b37e..., 9 maintained
sources and all 17 xterm dependency members. Base manifest c16ce1ee...
extended 7345f1feb312a868fb0ab3207baf5b2bb223886a374159f3ee7dbbb69b439aa7;
production runtime unchanged. Derived browser UI harness and raw
diagnostics remain local, not claimed to be unmodified maintained
console fixture. Fresh build/actual review qualification still open.

### Prolonged waiter oracle and faction-label causal RED (WIP)

Merged 24-category repeat reached 23 descriptors/179 cases, 178 PASS,
one old terminal contention failure, cleanup complete; last 19-case
physical category not reached. The old exhausted fixture explicitly
expected failure at 200 short polls and used a 25s outer wait. Actual
new common backoff observed five contentions, no physical open or
inspection while held, then the test released on its outer timeout;
the original task completed at 31.028s. Corrected only the test to
hold independently for 26s and require same original wait to succeed
once after release, exact unchanged files, one open/grant/close and no
exhaustion or integrity-failure misclassification. Updated category
responsibility and protective 3min budget. Actual official GREEN35/35,
runner50.355s, complete cleanup, no skips/duplicates, TRX
20261227-161117-232-423-dffc953bfde740ed95e022845ae1762d-categories.

Actual project omission RED 2/4 FAIL, both omitted factionName variants
produce exact null the live fixture observed; both existing explicit-name
controls PASS. Category18.814s and cleanup complete, no duplicates/skips.
TRX 20261227-161055-580-229-18efbf92fb054506ace83871db712d65-categories.
Candidate now removes only the synthesized factionName property when
both outer label keys and the patch label are omitted and exact existing
project/owner matches. Explicit null/name and genuinely new-target behavior
are unchanged; existing project-name preservation shares the same match.
No new cache or change to ownership, command authority or scope of state.
Actual final GREEN build/verification remains pending; separate browser
repair handoff design is in browser-repair-handoff-plan.md.

### Faction omission and remaining physical category qualified

Actual candidate build integration58.64s, 22 warnings/0 errors; unit
33.88s, 48 warnings/0 errors. Official four categories 41/41 PASS:
project partial update 4/4, canonical faction shape 15/15, project
evidence2/2, remaining physical-original-read-contention20/20;
runner84.406s, all four descriptors complete, no skip/duplicate, owned
cleanup. TRX 20261227-161411-202-234-e832209c57c24c1d93b825059e4eb9c1-categories.
This verifies the changed reducer and the last previously unreached
physical selection, not an all-198 current-source rerun.

The separate actual historical NPC refusal is traced to an explicit
browser-only selection in CaptureLocationComparisonAsync: it returns
early without a location birth and excludes the existing exact
offscreen NPC projection on browser originals. Thus the successful
ordinary reducer's historical carrier is subsequently interpreted as
a raw resend. Add exact browser-owned offscreen movement with/without
activity regression, including unchanged signed bytes and changed
settled-image refusal, before broadening only the appropriate
capture shape. Don't force a location birth or inject an NPC into
the current scene to bypass it. The distinct repair admission wait
cycle remains open, tracked in browser-repair-handoff-plan.md.

Browser off-screen comparison actual component RED: both move-only
and move+activity cases reached the real browser terminal claim and
ordinary publication; exact intended canonical root and empty scene
were proven, then both failed on null CompletedLocationComparison.
Official 0/2, 22.815s, cleanup complete, no duplicate/skip; TRX
20261227-161836-138-250-8dfe9c0fd4704de787b49b8e4acfe55c-categories.
The candidate routes precisely the existing raw core/activity command
shape to the already owner-bound historical before/after observer for
browser originals. No-command/no-birth browser fast path remains,
existing acquisition selection is not expanded in this block. New
test verifies genuine claim, unchanged signed original, exact complete
canonical carriers, and rejects changed-after-publication substitution.
Final GREEN build and existing location-birth/no-change controls running.
No extra data cache, state mutation grant or speedup claim.

Follow-up partial GREEN reached a genuine comparison and birth control
passed, but both off-screen validations still reported the targeted
resend errors. Diagnostic repeat directly proved the raw projection,
complete settled NPC root, activity after-image and actual completed
comparison's non-null OffscreenNpcRows, then reproduced the two final
validation failures (TRX 20261227-162446-813-248-d234e261ab48408bbc3fb5b541849a0f-categories).
Second cause: browser RunAdmittedGameStateAsync lent only LocationIds
to its fresh checked invocation, unlike the ordinary pending reader
which also lends OffscreenNpcRows. Candidate now lends exactly those
already-bound rows after the genuine opening proof and clears them
on every exit; closing proof remains mandatory. No new authority/cache.
Final GREEN and neighboring controls in progress; record both REDs.

### 2026-12-27 current-location evidence and next cursor gate

The preceding native browser audit reached independent PASS over 20
actual documents and accepted a real Mortal turn, but its packet omitted
the player/current scene location; a reviewer must not infer it from a
map or an NPC's location. The new exact declared signed source/canonical
after-image pair is included as original.current-location and
readback.current-location with an explicit unobserved path marker if
not captured. Native browser component reaches the reviewer and checks
both real documents against the original and accepted candidate; pure
packet tests distinguish exact differing location images and unknown
coverage. Official 10/10 focused cases (5 browser, 2 packet, 3 audit
slice), runner 93.947s, complete cleanup. Test fixture supports the
current canonical storage access root; NPC core 98/98 and ordinary
living-world 18/18 were qualified separately.
The new GM movement label is derived from the exact accepted destination.
The compact template, canonical rule and repair hint say to author the
paired closed location IDs rather than another display-name authority.

The T024b production cursor gate remains open. The existing standalone
HistoryPager is not a production integration. Wire one current detached
history section into the existing GM/reviewer local role exchange; the
role receives an exact catalog and bounded page/ordinal/turn lookup/next
rather than entire history text. Preserve independently chosen role,
original request/attempt binding, explicit retirement and actual evidence
pointer checks; a page cannot create game commands. Then cover additional
long state sections as needed and demonstrate late anchors, stale/foreign
cursor refusal, UTF-8/Russian data, no global unbounded retained history
and 1 GiB-scale source without a global save-size limit. Inline packet
fallback is not a qualification of the paged production route. Actual
new live multi-turn game and genuine repair remain the next runtime
priority before cursor closure; no direct API or provider.

The first fresh prepared b50a8348 launch refused at the existing
qualification-only stdio adapter's hard-coded 12000ms budget before
any player submission: it correctly refused the new diagnostic
request's 60000ms deadline. Guardian ECHILD, zero actions, no
emergency/deadline. Aligned the adapter's read-only status/diagnostic
budget with its client driver (maximum60000ms, existing 12000ms
shutdown/mutation cap unchanged). Eight explicit pure PowerShell
budget cases pass, including 60001 rejection, mutation 12001
over-budget rejection and invalid types; no transport call or
acceptance claim from this pure check. Next run uses a fresh seeded
original, never resumes the unstarted owner.

#### Same-session real browser turn and validation repair (2026-12-28 AEST)

Exact published source 92cec82d5c9db820deadf7556d79976a6799f814:
fresh native Linux relay, actual Firefox player controls, actual GM role,
separate independent reviewer role, no provider/API, no synthetic Ready.

- Turn 42: one actual player action, time 1921→1926, due world/faction
  cycles processed independently. Four private events, nine actual
  effects: captain's investigation 0→240 minutes; courier moves from
  Eastgate to Alderwood with destination label derived and task 0→120;
  threat intensifies, advances and forest infection starts; faction
  agenda and existing road project's first stage advance. No unsupported
  public discovery or invented delivery. Separate reviewer inspected all
  22 detached documents and confirmed all nine effects; the current
  player position remained in the same character's quarters. Independent
  verdict actually returned through the existing relay. Exact typed
  receipt prior 0/current 1, playable browser, client/daemon normal
  settlement, one orderly shutdown, guardian exit 0, no emergency or
  deadline. Full phase Success=true, elapsed 413.737 seconds.
- Turn 43 in the same save (fresh owner, same generation): one actual
  player action, time 1926→1931, no due new cycles. A controlled GM reply
  omitted exactly the mandatory NPC-skill claims array. The real client
  rejected it with only npc_skill_claim_report_invalid and attempt 1.
  The original repair relay delivered the actual correlated request.
  The GM corrected only output/debug_logs.json with an explicit empty
  array, checked the exact original hash, and the ordinary applier
  produced the repair completion. Both original and repair child
  executions exited 0 with streams drained. A different independent
  reviewer inspected 23/23 documents; original history preserved, one
  noSignificantChange receipt added, prior 1/current 2. The repaired
  turn was accepted, fresh browser control returned, typed receipt
  validated and client terminal and RPC helper closed normally.
  Both story rows 42 and 43 are real accepted game turns.
- The strict complete phase is **not green**: turn 43's daemon
  recorded one recovered local-admission error when an optional
  repair watcher selected the wait before the client retired it, then
  reached canonical generation admission after retirement. Original
  helper sequence 0, remote failed close observed, no command or
  replay. The whole driver correctly reported Success=false,
  DaemonSettlementFailure (driver 1, no emergency/deadline).
  Elapsed 553.786 seconds. Do not count this as a clean two-turn
  qualification. The exact before-effect phase retirement must be
  distinguished from corruption/replacement without weakening any
  actual admitted command or source fence. A deterministic regression
  is required before implementation; repeat the real repaired turn
  on new evidence after the targeted repair.

Raw evidence remains local only. T024b production cursor and long
history capacity still open. No main merge or issue closure.

The exact before-Ready retirement regression reproduced the live failure
at BrowserOriginalAdmission preflight, line 657, with the genuine client
wait cancellation and separate observer stalled before its first physical
canonical lease. RED: 2 existing cases passed, new case failed at the
same InvalidDataException, 65.290 seconds; no timeout, duplicates or
unowned process. The fix recognizes only exact reconstruction of the
client's retirement transition on the same generation and original
staged proof, under the first held preflight before recovery. It
reauthenticates the original signed source before the existing typed
phase deferral. A changed/superseded repair, altered snapshot, other
action, or already granted command remains a refusal, not a retry or
new authority. No global exception swallowing.

Official GREEN (five focused categories): 21/21, 0 failures, no
skips/duplicates/timeouts, complete owned-tree cleanup, 116.533 seconds.
Includes exact retirement, ordinary and long-held native repair reads,
both daemon heartbeat phase cuts, preparing refusal, and physical
original tuple/recovery/forged-phase refusal controls. Integration
build 59.06 seconds, 22 warnings, no errors. Real repaired turn
requalification remains open; the earlier live error is retained.

Fresh post-fix 4806f4ad real turn42 combined all dual-due effects and
an actual controlled repair. The correction and independent review
(22/22 documents, nine exact effects) passed and the typed append and
browser returned. The earlier repair-wait retirement exception did
not recur. The full strict phase again refused because the fixture's
default bridge-first shutdown closed Main while the daemon's optional
idle observation was still in flight (helper exit 2, read connection
lost; no replay; actual daemon final errorCount 1). Driver 1, guardian
no emergency/deadline, 568.801 seconds. This is the already recorded
separate retirement ordering concern, not a new file-lock hold or
proof that all production shutdown races are fixed.

The previously qualified cooperative PIDFD daemon-first closure for
birth/storage-retrieve is now the default in the maintained fixture.
Its original identity/consumer-return/settlement/EOF gates remain;
explicit opt-out 0 retains bridge-first as a separate control. Other
routes retain their existing ownership rules. RED reproduced absent
default; GREEN all four pure daemon-return tests including the actual
retained PowerShell serializer wire and no shutdown on unknown
consumer return. No production exception suppression or new signal
mechanism. A fresh live phase must still prove strict complete
settlement through this now-default route.

On d636e46d a fresh cooperative browser phase accepted repaired turn42
with all nine effects, independent 22/22 documents, typed receipt and
real clean daemon/bridge/client/guardian lifecycle, Errors 0. Elapsed
448.157 seconds, one actual action, original and repair executions exit
0. Default cooperative route proved actual signal/settlement and one
original Main shutdown. The next actual turn43 in the same save
accepted a no-change assessment (one appended receipt, exact prior
receipt and objects retained, time 1926→1931), independent 23/23
documents, browser normal close. A new issue was exposed before
the final independent verdict: an unkeyed optional idle observation
attempted a redundant pre-effect read while the client owned
terminalProcessing. Exact failed remote close (Outcome 1, no
unknown effect); main-loop ErrorCount 1. Strict probe refused full
settlement and original Main shutdown (0 attempts), driver 1,
guardian no emergency/deadline; 529.564 seconds. No clean
continuation token; do not hide the failure or replay.

Root cause: the fixed idle projection required GUID sessionId even
though GameLoop restores exact string identities, including the live
seeded session. As a result the valid current request was treated as
an unkeyed optional hint rather than the already-known exact turn.
The actual fixed observer regression reproduced the literal restored
session as null (RED 17 PASS/1 FAIL, 25.873 seconds). Correct the
advisory key only: preserve exact nonempty session string with no
edge whitespace, key delimiter or control; retain strict request GUID,
positive turn, duplicate/case-alias refusal. No ownership, admission,
acceptance or replay protection changes. Existing keyed owner deferral
and post-terminal suppression remain authoritative. Test also covers
Cyrillic identity and ambiguous/invalid delimiter controls.
GREEN official four focused categories 35/35, no skip/duplicate/
timeout, complete cleanup, 70.497 seconds. Unit build 120.13 seconds,
99 warnings/0 errors. The real new same-save two-turn gate remains
to repeat on this source; production cursor still open.

Exact ce3d9344 fresh post-key-fix phase 42 fully accepted the dual-due
turn and genuine controlled one-field validation repair. Independent
22/22 documents and nine canonical effects matched; the original and
repair executions exited 0 with I/O drained. Actual browser returned
fresh controls, original client settled, daemon cooperative stop
confirmed, one original Main shutdown, daemon Turns 1 / Errors 0,
guardian driver 0, ECHILD with no emergency/deadline; elapsed 606.135
seconds including complete cleanup. No claim of faster wall time.
The actual same-save second phase has started; it is not yet qualified.
The next T024b delivery blocks and explicit role boundaries are in
[history-cursor-delivery-plan.md](history-cursor-delivery-plan.md).

The same exact ce3d9344 save completed turn43 with full native Success:
one genuine additional action, time 1926→1931, same player location,
original nine world effects and prior receipt preserved, exactly one
new noSignificantChange receipt (prior 1/current 2). Independent
23/23 documents PASS through actual reviewer relay, three future
options nonasserted, no uncertainty. Browser fresh controls, same
session/generation, clean client terminal EOF/termios, cooperative
daemon settlement and single original Main shutdown, daemon Turns 1 /
Errors 0, guardian driver 0, ECHILD, no emergency/deadline, elapsed
408.833 seconds. Both phases in the same save now strictly qualified
for their bounded dual-due/repair/next-turn criteria. No repeated
action or test-only Ready, no external provider. This is not the
long-history cursor production qualification.

T024b initial canonical source index: the existing HistoryPager now
accepts an explicit canonical revision-2 object source alongside the
standalone JSONL format. One forward 64 KiB chunked read validates
closed root, exact source digest, raw receipt boundaries and unique
anchor identities. Raw selected record bytes are emitted without
reserialization. Exact production generation string and distinct
original.history/readback.history catalogues share no cursor; the
scope closes and clears its one per-attempt index. Cumulative payload
length is in the record index for O(1) EOF budget; selected records
verify their exact stored digest. Closed shape, cross-chunk escaped
Unicode/punctuation, wrong digest, source mutation, late open/next and
role/section retirement controls: 18/18 pager; 32/32 related relay
Python tests. Earlier RED first lacked explicit canonical mode; the
new section-specific catalog RED also failed before implementation.
No global cache or full source-size cap; the current per-record
maximum remains explicit and oversized domain subrecords remain open.

Separate deterministic virtual canonical DATA capacity probe:
1,085,148,034 source bytes, 36,000 records, exact source digest computed
in 0.781 s independently, one bind 9.899 s, peak process RSS 35,048 KiB.
Two exact late page/next reads 60,284 raw bytes, 0.0005 s; no preceding
history reads. This is a virtual source-only measurement, not actual
physical save capture, production role transport, or whole-turn
performance. Wire/owner/required record coverage and actual GM/reviewer
read commands still need the implementation in the delivery plan.

### 31 December — current native selected dual-due retry (not accepted)

Live source d63cbdcb5061fad3c35800220ad66f5b26fb94f4, exact current
client build b4a6ad15f67159f10dc865205a71eb900c748d2ec643925033b918468bec4346.
Fresh native package 32328 source and 723 output pins; seven preparation
stages qualified, exact terminal fixture/dependencies. Earlier launcher
preflight refusals for absent trace marker, LF in action and missing
terminal fixture were separate (zero actual gameplay); new fresh session
used exact corrected launcher.
Actual Linux console through real FIFO/daemon, selected reviewer, one player
action in chambers, request 21b27aa815b045e2a447b5b06027c277 / turn42.
Authentic first GM packet 4d857aab9e18263fd552b7c794b37017e5713c52926adaf4c430b068d287e900
13 writes/four private events; initial validation correctly rejected seven
authored-shape issues: bounded existing NPC/faction commands had omitted
the unchanged current carrier, NPC move omitted explicit null initialLocationId,
and faction purpose/principles group was incomplete. Actual in-place
repair1 f579b1c833d80189846ebbb761b1103e21c107430178e5356260f7b386c4037f
retained original carriers and supplied only missing group members, two
files. Both real relay executions exit0, child exited and I/O drained.
Candidate actual readback already showed clock1926, captain task240,
courier in exact Alderwood location, forest infectionStage1 and threat2,
guild agenda and road240. Candidate is not accepted.
A subsequent validation refused stale narrative/interface after repair and
two missing NPC thought journal deltas: GM had replaced, rather than
appended to, the prior per-actor journal arrays. Each contained a fresh
thought but lost the original one, so no count delta. Before any detached
review dispatch the unchanged test budget expired, probe 669.126s,
one genuine action, zero accepted, one setup story row41 only, original
cleanup/normal shutdown UNKNOWN; guardian ECHILD driver1 reaped7,
no emergency/failure/deadline flag. Independent reviewer confirmed no
packet or verdict. Preserve held root, never rerun it. Fresh new seed
and actual new request; initial GM output must retain unchanged original
core carriers, supply complete bounded groups and preserve journal
prefix/append one exact fresh thought per owner. No change to product
rules or harness budgets. No authored repair errors are evidence of a
file contention defect; no feature or main/issue closure. Raw remains
external.

### Fresh corrected selected native world turn42 PASS (31 December)

C fresh dual-due seed exact source a29fc385229f6c952e71b376f318c671cdf8249c,
32328 tracked/723 build outputs, same production DLL as above, all seven
preparation stages settled, exact terminal9 sources/17 dependencies. Real
Mortal Console, reviewer manually toggled false→true, original fresh GM
request 3a6639d541194c979dff23c81ba643a0, one genuine action. Fresh GM packet
bff566b574d776848492180e137924b6ebdd152964a67dfe33c50dc9aa9073e7
13 writes/four private events, exact original carriers/complete command
groups and original+fresh thought journal entries. Actual relay executed
once exit0/child exited/IO drained, no repair.
Independent actual detached review exchange 2d54f9faf18f467ba6501f61553ab8d3,
packet 9f87486372ecc4f57e5081021ef272c9cf2ca086dc444506c5ac114d9b9036e3,
22 documents and mandatory complete history ordinal 0 (23 sources total),
PASS/9 findings. Exact received verdict
2cb97b812499c3489c3c7fe14a9b6ec782cef436bd296958b4a3d61f3841ed43.
Confirmed all seven canonical effect changes: captain step1/240min;
courier exact actual Alderwood waystation from Eastgate via open 120-minute
footpath, not completed handoff; spores intensity2/step1/240min plus
forest infectionStage1; new guild agenda and road240min, not complete.
Four hidden events, seven effects, no player-visible knowledge disclosure;
no object items, storage/vehicle changes claimed. Clock1921→1926,
both processed anchors1920; pending world/faction cycles zero. Actual
production typed ReceiptAppended accepted request, count0→1,
receipt sha256:039e8577f40e790cbec6bfbdf9ddf2e299d7955cd76040b513b305784000b0fa,
history SHA fef792a396a23ccdf9fcfaeb4a7203108e08fb632383d7d83d860800c57589c9.
Success=true, accepted1/genuine1, story exactly setup41 and accepted42,
prior story SHA8bf64f5bc249933d0171fa08caf0b5b7a6502c3089700c0fe308d76bde6366f5,
after b9ad41a7606e61ee671ef42b3bf1d465cdddf3f1082b70b2ade24e393d01f953;
no pending original/Ready. Probe fbdc1bb3975ebf7458039a03e6e6f004e6735a5ec90d86ec5f42395abf134bca,
490.670s within normal 660s work; LogicalLifecycleVerified=true,
original Main Stopped OwnedScopeEmpty; client/bridge/daemon exit0 all EOF
and termios restored; guardian ECHILD, driver0 reaped1 emergency0 failures0
deadline false. Real turn42 autosave 27aff3c860cc5298e2b45ce4fff0f6080000b5af5a3351016c5e1ff0eec50c3a,
110 unique archive entries, 11 selected story/world/scheduler/NPC/journal/
faction files exactly match original settled final pins; no pending request,
Ready or snapshot in archive. No cold Load claim yet.
Next same-world ordinary fresh original P02, new neutral one-minute
action and selected reviewer, signed next due markers to verify; no
repeat of the accepted hidden events. This is continuity across fresh
original relay owners rather than uninterrupted owner/queue claim.
No product change, main merge, issue closure or raw logs committed.

### Same-world accepted neutral turn43 and exact cold autosave Load PASS

Actual P02 on the exact accepted P01 world and fresh relay owner, request
da9368784e0a471189b777bd76f3d040. Original signed clocks1926/1920/1920,
cycles240/1440 and due0/0; nine original world/actor/faction/history paths
byte-join prior settled P01. Fresh one-minute quiet action, fresh GM packet
f2744c851aceb0e556c3fc13a3649fc312ad1ad8ef2a5237ed445d0bf34b8ebc,
four writes (world clock and actual output surfaces), one relay execution,
no repair. Independent selected real reviewer exchange
5feb0c9e59774f3195eea8befc8bcaa9 digest
005f8d20902b3cc7d8017727256ab65819bc311eb007b10127a5327253eeaf6e;
20 documents plus both required complete original/readback history ordinal0,
22 sources, PASS/9 findings. Exact consumed verdict
a2193f26a8541d8c3f079a52ca65213e3f51a4c98b7a50ed3ca2f6fa90cfc91c.
Typed production NotRequired receipt history1→1 with identical original
hash fef792a396a23ccdf9fcfaeb4a7203108e08fb632383d7d83d860800c57589c9.
Clock1927; markers1920/1920, no pending cycles, no duplicate autonomous
event or point-in-time actor/item/faction/location effect. NPC core and
thought journals, map/current location, faction core/projects/chronicle
all identical to P01 after-image. Three story rows41/42/43; P02 story
before joins P01 after b9ad41a7606e61ee671ef42b3bf1d465cdddf3f1082b70b2ade24e393d01f953
and after SHA6af7c266cb58bc76eb78180631ecf488e2955815ab89d800b9fff710e026cd9c.
Actual probe 3e6ba8edee8368fd3d8b10ef8cea2db36cba67820ff228e548da7b25c47c9a3c,
success=true, genuine1/accepted1, elapsed372.621s, logical lifecycle verified.
Original new Main epoch2 same world generation8b4a11156c4e4980a27bea5178ba1a25
and distinct owner RunId, Stopped OwnedScopeEmpty; all three processes exit0,
EOF and termios; guardian ECHILD driver0 reaped1 zero emergency/failures/deadline.
Together P01+P02 prove two actual accepted actions across distinct original
relay owners, not uninterrupted owner/queue qualification.

Autosave43 2af056a4e5ff3ca3bd4002d196b62a475216f40a40910824509066f5f1bce452,
110 members, full CRC and exact accepted scoped input17 (story/history,
world/scheduler, location/index, NPC/journal, faction/project/chronicle,
storage/item/index/journal/vehicle files); no pending original bytes, absent
location storage contents retained absent. New isolated destination has only
the exact unmodified ZIP and inert settings, no canonical state or runtime
authority copied. Actual ordinary Load UI selected observed sole autosave43,
clean Load and fresh player prompt; local Options→main→Exit, no gameplay
or bridge/daemon. Initial test harness completed all real UI actions,
normal child/EOF and termios, but after return its inherited local variable
`prior` shadowed the accepted-probe DATA (TypeError in post-run proof).
Independent direct readback: 17/17 exact, no pending/main authority,
configuration differed solely in local reviewer preference, as intended by
SaveLoadService.Loading.cs current-preference contract. Fresh R2 fixed
only test harness local variable and explicit current OFF preference
(expected exact archive config with that one prescribed override).
Actual cold R2 normal Load+prompt+local normal exit, 9.71093s, all 17 scoped
bytes exact, one history receipt and all three story rows, no active
original/pending/GM authority, optional absent data preserved, archive hash
unchanged; exact local reviewer OFF retained despite archive ON. Guardian
ECHILD driver0 reaped1 emergency0 failures0 deadlinefalse; terminal and child
exit0, EOF, owner and child configured original termios restored.
Result SHA3f12251a130c7471ea453368d15e134e209e87897ea17363765f71d9d76b0e9b,
readback proof b12c218213f3b095695d8e30307bfd1209732bb1c1f94a136fb6d3ffa023dcfe.
Bounded actual trace helper retained at
`tests/fixtures/SelectionPrompt/terminal/mortal_living_world_cold_load_console.py`,
SHA a428d8216cbbb7cfbed15efee0fcfee9153eae304224426f222ad66f664a9ff8.
It reuses existing acknowledged terminal/menu navigation and exact archive
DATA, with separate finite autosave label (100-column real PTY), checks
settled prior proof and guardian, pins deployed client and immutable archive
before/after; no new product cache or behavior. Actual measured cold run
qualifies this selected console world on Linux, not browser UI, Windows,
arbitrary scope/caps or hosted replacement. The helper still needs separate
source review and ordinary choice/profile regression if reused generally.
No source rules or test budget relaxed; no main/closure/raw logs.

### Same-world actual console opt-out turn44 PASS

P03 on the exact settled P02 world, new original relay owner epoch3 in
generation8b4a11156c4e4980a27bea5178ba1a25. Actual menu changed reviewer
true→false (ActualToggle=true); persisted config
0b77b5cbf62c784be483f43c9671690f5a12b3fd8a355eb06f34e3d5441b6e19.
New native request c711738534ef4a42be14cc574e92e5a2, signed
1927/1920/1920, due0/0; 16 world/NPC/faction original pins join P02.
One genuine quiet wait, fresh GM packet
3c1618dd8b64d1af405718a90ce38f4a086b077bc9f0289a9be76890d541e43b,
four writes; sole actual relay queue turn, executed once (exit0,
child exited and I/O drained), no repair or reviewer queue. Production
typed NotRequired receipt valid, no publication authority, history1→1
with exact fef792a396a23ccdf9fcfaeb4a7203108e08fb632383d7d83d860800c57589c9.
Clock1928, only world_time differs in all 16 scoped world/NPC/faction
files; prior canonical effects and history unchanged. Story 41/42/43/44,
before exact P02 story, after
b1deb9fad6d076922155a299abccee0e755738a7ef1270f52ba8c265442f97c0.
Actual probe 1e964c2e3d39225a5e5f0c46b9ecf8556bc233f6f8ccd972f2f7f6cbadb00da4,
Success=true, 1 genuine/1 accepted, 330.805s. Logical lifecycle,
relay execution and original consumer closed normally, no handled
errors or uncertainty; Main Stopped OwnedScopeEmpty, all three exit0,
EOF and original termios restored. Guardian ECHILD driver0, reaped1,
zero emergency signals/failures/deadline. Actual autosave44
e65e84eae27f24e9a43fa84083091ee31f53603ef87ea8397241b394a9771401,
110 entries; no new cold Load claim (ordinary Load43 already passed).
Three successive accepted game turns 42/43/44 across fresh original
owners, two selected independent reviewers and one actual explicit off.
This is console, not browser UI or uninterrupted owner qualification.
Next fresh browser current-version selected/opt-out/refusal qualification,
with actual UI, separate original reviewer when enabled, ordinary reload.
No production change, main merge, issue closure or raw diagnostics.

### Current real Firefox selected offscreen dual-due turn42 PASS

Actual source 0479b842, fresh Debug builds Client/Bridge/Support zero errors
and current React typecheck/Vite build; deployed index SHA
b9d43ae9ac4d917d8255db53c779eeef183a75071a8b241b3c237a673d98b026,
client DLL edfaafbb53ef44e2ca8371414999f67fc07de3ae7a30b8fec7aee9990b94e417.
Mozilla Firefox153.7 ESR restored from exact supplied archive and normal
private profile; real headless screenshot and WebDriver BiDi smoke both
closed0. No product API/provider, no UI/security bypass. Native original
Linux FIFO relay, current frontend, actual DOM/pointer/keyboard. Derived
local test adapter only (not claimed unchanged maintained console driver):
adapter388919cf56601c9a1cdab3d35d82f9902b6e1b1ab8e9c826ce0faa5cddd2dfd3,
driver b6dd5bd762eeb196def5f3dbfdd88ef5eaf8104aea588830a7269e8eab068a54,
exact phase package56f3802e6572382df5a8ced7fabd4041e02f3997741f12a30f810fd44d0fdc3e.
First setup refused missing private trace nonce before any child; next
fixture moved-driver RPC helper path missing before original identity join,
genuine0/accepted0, no browser UI, logical stop unproved. Fresh separate
B seed after fixing fixture-only helper path/pin, not owner/action replay.

Actual browser main menu settings changed reviewer false→true, sole
settings POST200; exact local config
a29388dba4575ae015f1b38455f892608c658ddbafd1509fcb05f8dbbafaf605.
Actual typed five-minute neutral wait via browser composer, single
ordinary player-action POST200, no console action input.
Fresh request a63c5a5b74324737ae43601bf75f3c8c, signed browserActionId
same, generation6ded47e6d2cd4efca7fe8f74da19d9d6, source clocks
1921/1680/480, due1+1. Thirteen exact authored current writes,
packet bd7070ac5e785ad151793cc206178cd39da13ee9ce9e7ba63f0ca0b94347d4d0,
four hidden events/seven canonical effects. One real relay execution
exit0/child exited/I-O drained. Separate independent reviewer actual
exchange414722cbea4741b98d3c932468afac39, digest
8acf09fd07ac5f7486bb6d8f0545fb5ed549c295554eaecff9ba85564164aa83;
22 detached documents + required complete readback history ordinal0,
23 sources, original history absent; PASS nine findings, independently
confirmed captain's 240-minute/step1 investigation, courier reaches
Alderwood along 120-minute open path (handoff not yet performed), forest
infection stage1 and spore intensity2/activity240, guild agenda and
road project's 240 minutes (not completed), unchanged player scene.
Exact consumed verdict
6a893c898afb155a7dad289f57868aeb143d31ffce3f29c2586a92408dca4cf8.
Actual production typed ReceiptAppended valid history0→1,
2763f20e78207a5c001d990ef90ae1fcceaf41ef9c8f4bcccf7c39d91571c836,
receipt fingerprint sha256:d614e3294aede10ebd17ffdbefbc7c89da81bf2c3879cc7ee1b05ae190e22753.
World time1926; exact story41→42 after
ea43e12fbe807b011ae334cad6fa80d7f3e4c59d1a3b2c76c03f2e49c7fdf3f3.
Original pending browser/turn/snapshot/ready retired. Same actual tab
displayed exact accepted narrative and fresh enabled composer without
manual refresh; exactly one action POST total. Browser close reply,
Firefox and actual web host exit0. Console/bridge/daemon exit0, EOF,
termios restored, cooperative original daemon settlement, one shutdown
and Main Stopped OwnedScopeEmpty. Guardian ECHILD driver0, reaped5,
zero emergencies/failures/deadline. Probe
ee20fc236a467eb1a5506db56529cb9870fd5c93df6ecf1cdd29db8fc2b7d84b,
Success=true, 1 actual/1 accepted, elapsed659.099s, inside 660s work
reference but little timing headroom (not a product deadline claim).
Real autosave42 7708ddd6d550e06f8a9c554e006d946dbe865d0341e1e724fce30dc96d596656,
108 unique entries, CRC clean, 11 exact story/history/scheduler/world/
NPC/journal/faction/project/chronicle bytes, absent pending/ready.
No ordinary browser Load or second same-world browser phase yet.
Next actual same-world opt-out then selected-refusal/repair and Load,
with identical canonical objects, no duplicate events, no raw Git logs.
No main merge, issue closure, Windows or full physical1GiB claim.

### Browser same-world opt-out turn43: actual original close contention (WIP)

Fresh actual B P02 same accepted42 world (current exact runtime/package above).
Browser Settings true→false with sole settings POST200; one actual typed
one-minute wait POST200, exact current request
30fbb10f21d944da88cede31bed996c0, source signed clock1926, due0/0, all16
prior scoped original paths exact. Four fresh GM writes from exact source,
packet c1f15189bffd0dd8c627ba8c1087fbc501e8e05f99a3bb32334d7b3cbbca3508.
Response published once; child started, original execution receipt absent.
No reviewer queue, no second browser POST, no accepted turn43. Browser
and web host closed0, but original remaining owner/relay settlement UNKNOWN,
guardian ECHILD driver1 reaped13 no emergency/deadline. Probe 271.598s,
actual current client failure at253.611s. Preserve this owner and raw
evidence; no replay/cleanup mutation or cold Load of failed owner.

Exact DEBUG physical fallback captured Linux errno11 canonical-write.lock
sharing exhaustion in original bound finalization, not a permanent path
error, not a proven OOM. Client original terminal observation had already
established a result; MainOperationContinuationException retained it and
refused replay. Two exact frames were present: acquired closing remote
borrower, nonphysical, no metadata, same-root/manager/generation and shares
the actual retained owner frame; actual original Main epoch2, generation
6ded47e6d2cd4efca7fe8f74da19d9d6, same live remote pin. No active ambient
canonical lease. WorkerContextPresent=true. The existing common selector
only promotes independent already-closing bound operations with
WorkerContext==null; it consequently took bounded legacy acquisition.
Worker registration lifetime must be established, not inferred solely
from this Boolean. A previously retired exact durable registration is a
normal local-to-remote client case (#1589), while active/uncertain/replaced/
foreign registration must not be admitted by a new wait.

Bounded RED first: use existing real staged browser terminal inspection
native fixture for both idle/Ready cuts; in each new variant establish the
actual durable empty inventory and local participating admission, prove
the original registration retires, then start the same real remote original,
hold the independent canonical descriptor across the established close.
Assert exact retained retired registration at target cut, original
body once, no premature opens/result, same closed grant and unchanged
artefacts/generation. New separate category
gm-browser-original-inspection-retired-worker-close-held; default and old
existing categories intact. Existing positive no-worker fixture and
retired-registration predicates are neighboring controls. No production
fix yet, compile/RED/independent source review UNRUN. Reuse this cheap
targeted actual existing fixture instead of another expensive full UI turn.
No authority/cache or extra worker context is to be invented; each sharing
attempt and final physical grant must freshly revalidate original exact
registration/owner/identity. Existing common increasing delay should be
reused; no timeout/cadence change, new local cache, or replay.

RED preparation correction: first WIP b04c96af built integration with zero
errors/218 warnings (394.58s); PlanOnly one descriptor/two cases, actual
0/2 with complete runner cleanup in 42.124s. Both failures preceded the
inspection (InspectionCount=0, FinalizationCloseCount=0). Existing in-process
BridgeHost had the same canonical-root registration as the warmed consumer;
its local Main launch correctly refused a retired remote-only binding
in TryBindRetiredWorker. This is a test premise error, not causal RED.
Both native guard reports ECHILD driver0, reaped1, no emergency/failures.
Do not relax that local-launch guard.

Revert only the added same-process browser modes; original staged browser
tests remain unchanged. New exact common-scope fixture uses the existing
actual separate warm consumer process + independent current real Main host
(no shared in-process registration); initial local admission creates and
retires actual empty durable worker registration before Main publication.
Two separate native originals establish nullable read outcomes (idle/Ready
values, not simulated game signals), hold the real canonical descriptor in
a separate Python child for14s during original close, verify exact retired
registration at the target cut, same generation/config/Main bytes, body1,
close1, no open before release, exact original remote close. Official
new unit category gm-original-retired-worker-close-held and same dedicated
selection; prior category entry replaced, other catalog/default unchanged.
The full previous actual browser selected test without retained worker
registration remains a neighboring control. Production fix still UNRUN,
new test build/causal RED not yet observed. No game timeout or common
backoff change.

Second independent native test WIP74a2de8a: fresh Unit Debug build
283.62s zero errors/99 warnings, PlanOnly exact two cases; official
causal RED 0/2, 92.5249s runner, no skips/duplicates/timeouts, complete
owned cleanup. Both separate warm clients proved actual local retirement
before original remote Main and fresh-client native control, retiredAtCut
true, body1/close1, 200 actual constructor attempts, zero premature opens;
independent canonical holder13.9987s/14.0038s. Legacy wait exhausted while
held in both nullable-result cases, CanonicalLockContention wrapped in
MainOperationContinuationException (already established result, no replay);
actual exact close observed Completed with ClosingFailed=true, unmodified
config/generation/Main bytes; separate parent hosts exact original Stopped,
guardian ECHILD driver1 reaped1 emergency0 failures0 deadlinefalse. This
is causal RED for generic original close, not additional gameplay.

WIP common fix: original bound finalization now considers only an exact
retired durable registration on the existing shared remote closing pair.
Capture registration/closing borrower/owning remote frame/access/remote
client/expected generation; verify current retired candidate and all exact
closing identities before selecting and during common incremental wait.
No new worker or original Main admission, no mutation, no replay, no
different physical scope, no eligibility for active/local/foreign/uncertain
registrations. Carry this per-original identity into physical acquisition:
bind the actual acquired finalization lease exclusively to the captured
registration and original access (never a freshly replaced registration).
Existing TryBindRetiredWorker, fresh MainAdmission.Validate/lease generation
check, original close, inode validation and supported-constructor-only
OrdinaryContentionWait remain. No new cache or timetable; repeated local
identity checks are required for correctness, remote progress retains its
existing throttle. Neither wait nor captured registration grants authority.
GREEN and neighboring controls pending; source review separately requested.

### Exact retired original close and unchanged browser-close control GREEN

Source c9a0695a7d6556f210071cf98bcde7c5a041717b. Independent source review
accepted the captured registration and physical-frame guards. Fresh Debug
Unit build: 353.77s, zero errors (99 warnings). Exact official selection
gm-original-retired-worker-close-held, gm-retired-worker-registration-data,
gm-local-remote-worker-readmission, canonical-bound-quiescent-finalization-held:
10/10 PASS, 184.8973393s runner, four descriptors, no skip, duplicate, timeout
or incomplete owned cleanup. The two separate native ready/idle originals
retained values 71/null, respectively. Each independently held the original
actual lock for 14.0024743/13.9985293s, respectively, and completed after
release, not before. Physical constructor attempts reduced from 200 (RED)
to four each, with no premature open. Original body/close counts remain
one each, captured retirement is true, generation/config/Main bytes remain
exact, and exact original remote close is Completed/ClosingFailed=false.
Both host owners are Stopped; each guardian ECHILD, driver0, reaped1,
emergency0/failures0/deadline=false. This does not measure a game speedup;
the correction uses the existing shared wait with fresh original identity,
no replay/cache or changed budget.

Fresh Integration Debug build: 201.09s, zero errors (167 warnings).
Existing gm-browser-original-inspection-close-held selection 2/2 PASS,
82.4828520s runner; one exact descriptor, no skip/duplicate/timeout,
complete cleanup. Both unchanged no-worker actual NativeLineage browser
status publisher scenarios retain evidence and republish after the stage,
one inspection and one finalization, actual independent lock held
14.0043684/14.0002188s and four open attempts, zero premature opens, no
early completion, exact closing frames and original Stopped/physical
cleanup. Both guards ECHILD driver0 reaped1 emergency0/failures0/deadline=false.
Together the 12 targeted cases support the narrow common correction and
preserved neighboring paths. This is not acceptance of browser turn43:
the failed previous owner remains uncertain, no replay. Fresh native
Firefox game ON/OFF, independent review refusal/repair, and ordinary cold
Load still require direct current-source qualification. Raw evidence
remains local; no hosted CI, issue closure or merge.

### Fresh selected browser original: publication observed, reference timeout

Current runtime source c9a0695a, documentation checkpoint 9be8bb6e.
Native Firefox actual reviewer menu false->true and one ordinary settings
POST200; one actual player composer POST200. Fresh turn42 request
bd0c8b5906db40448e62ed4017151914, signed clocks 1921/1680/480, due1+1.
Genuine fresh GM response SHA256
2a3048c231d0b4f662be4d2ca2d59b147130fa4d09a9362800d3a82a7ad97e9d
published once, consumer exit0, child exited/I/O drained. Four private
events and seven exact effects. Detached independent PASS23/23, nine
findings, current readback history ordinal0 and absent original history,
exchange745944d010014667a4a61617c8583612; exact received verdict SHA256
4fa0f692e65e6fddf6bbbd620aa968308bc6879193840c291e0ff476b57c51ea.
Captain/courier, forest/spores and guild/project all independently confirmed.
Actual story contains setup41 and one current42 row; original current history
SHA256 9acd623145e708c64d2c4a90e21ad9be71a53e7622a0a07841f29a5a416a63b1.
Autosave42 SHA256 507991a70bf0f0d4611dd92bbfeeb573171e0bc8d2552dbfd9500ec74c950e8d,
108 unique entries, CRC passes, no pending paths. No new OOM.

The 660s reference work test did NOT qualify the end-to-end turn: probe
Success=false, AcceptedGameTurns=0, GenuineActionsSent=1, 677.065s overall,
TimeoutError fresh cooperative player prompt; typed receipt helper did not
run and same-tab browser acceptance/ordinary original settlement unconfirmed.
Client raw eventually showed the correct actual turn42 narrative and player
prompt near the cutoff, but late close reply loss in browser host cleanup
does not qualify it. Guardian ECHILD driver1 reaped11 emergency0/failures0/
deadline=false; original logical state UNKNOWN, no replay or continuation
from that failed owner. Prior browser43 sharing-exhausted/finalization
fallback marker absent from this run, not proof of all races fixed.

Existing trace comparison to earlier settled browser42: observed startup
to submitted snapshot 102.527 -> 126.992s (+24.465), submission to consumer
execution 333.817 -> 318.680s, reviewer received 455.383 -> 439.504s, story
479.639 -> 468.034s, autosave 487.100 -> 476.412s. Thus this one action path
was not slower at these cuts, but the combined test had little startup
headroom; no causal performance claim or new product timeout. Next fresh
browser original is reviewer-OFF (default) on the same bounded due seed
to exercise common settlement without selected overhead, then real ON
and OFF on the strictly settled same new game. Prior selected completed
baseline remains valid for its own source; no use of uncertain prior owner.
Raw retained locally. No close/merge.

### Fresh actual browser default-OFF due original passes

Same corrected current runtime (client SHA256
ddd811dd867b2797ffc81392beae29cb3467c873e108bc4d18e59698b4498b53),
documentation checkpoint593c9cba. New independent seed/request
b3752f0c526140298165fc4911068ca5, turn42, same due1+1 fixture. Real Firefox
menu before/after false, default OFF retained, no settings POST required;
one actual composer POST200. Fresh GM response SHA256
15ba07fd0e6663de9864d8c36daf83f177ac35e1411a1acf77727f617e3754aa
published once, execution exit0/child exited/IO drained, no detached
review queue. Actual 7 canonical effects confirmed from current game:
captain step1 and 240 minutes, courier physically at Alderwood, threat
intensity2/activity240, forest infection1, guild agenda and road project
240 without a completion claim. Four private events; no player relocation.
Typed ReceiptAppended valid (no publication authority), history 0->1 SHA256
77ee454e099b588e55f22944944f20be94b0d499be753c8feb56c6f77abf6c67,
receipt sha256:975a64f97540ae9c195de292bec6b81c390f00b5df1274a8626bc48aa9b866ee.
Probe SHA256 e28f7e84c54101edbda663521529c02543f692fbcf104f2579f17ec968b5f278:
Success=true, 1 genuine and 1 accepted, 613.776s; same tab accepted
narrative and enabled composer, Firefox and local web host normal exit0,
all client/bridge/daemon exits0 EOF/termios restored, one shutdown,
exact Main Stopped OwnedScopeEmpty, guardian ECHILD driver0 reaped5
emergency0/failures0/deadline=false. Autosave42 SHA256
2b7369e7ef729a47ed8127cb7356f8ef966e5db76a901ab73aa34d05cb880597,
108 unique members, CRC passed, nine scoped story/history/clock/NPC/world/
faction/project/journal/chronicle paths exact to current bytes, no pending
paths. No OOM increase. This qualifies the current corrected browser
default-OFF due step, not selected performance or cold Load. Next new
actual owner on this same strictly settled world: explicit menu ON,
one neutral minute and independent review; OFF again and actual cold Load
remain. No change to reference budget. No main merge or issue closure.

### Current same-world Firefox second turn: selected reviewer fully PASS

After strictly settled default-OFF P01, actual new original on same
generation fc1ff0a5a46d4940b8c9212c2018900c, turn43, exact request
7c596e6ee5b74b69be0b7aa012980127. Real browser checkbox false->true,
one settings POST200 and one actual composer POST200. Signed time1926,
last world/faction1920/1920, due0/0. All 16 scoped prior world/NPC/faction
pins exact before action. Fresh neutral GM response SHA256
381b6317fb4ad1073e132e8f79ccbb654b1665101dae8982c39aa7868a15b50a
published once, four writes with no new progression/living-world report,
original consumer exit0 child/IO drained. Independent detached live
PASS22/22 (20 packet docs + actual complete original/readback history
ordinal0), nine findings, current exchange bd678cacf9e84576a7cd1a52af752653,
packet 8745aad0b9cbba05a7f9fe5dcd6db6bb101a7f9e97df4a8e5f0712376b37dbbb,
exact received verdict SHA256
054f88cc44a6bfa0c085093b58e5e799064a621c1636458e7c9f42005175b4c4.
Only clock1926->1927 changed among 16 scoped files; seven prior effects
retained, no event duplication, player stays in chamber. Typed NotRequired
valid, history count1->1 and bytes SHA256
77ee454e099b588e55f22944944f20be94b0d499be753c8feb56c6f77abf6c67 exact.
Actual probe SHA256 cff3db045310ea41d1f8215aa2ecbb4c665c589a3f231149dcb57d14abaed3a8:
Success true, genuine1 accepted1, 584.805s; same browser tab accepted narrative
and enabled composer, browser/web host exit0; client/bridge/daemon exit0,
EOF/termios restored, one shutdown, exact Main epoch2 Stopped OwnedScopeEmpty,
guardian ECHILD driver0/reaped5/emergency0/failures0/deadlinefalse. Autosave43
SHA256 90ae1434d6aacb6b5d6434a9a7eee7e3f0a5009e2b3d8a5ec914828c4316cf96,
108 unique members CRC good, all 16 scoped files equal to final state, no
pending. No OOM increase. Two current browser game turns qualify in the
same game, under separate correctly settled owners. Selected neutral
pass is not a selected due cycle performance qualification. Next true->false
P03, selected deliberate refusal/corrective original response, actual browser
cold Load. No game limit change, no main/closure.

### Current same-world Firefox third turn: actual ON->OFF passes

New exact original epoch3 in same game generation fc1ff0a5a46d4940b8c9212c2018900c.
Turn44 request191217a83bc04ac6b7060c4a5d274322. Actual browser menu true->false,
one settings POST200 and one genuine player-action POST200. Signed clock
1927, last world/faction1920/1920, due0/0; all16 prior world/NPC/faction
pins matched immutable originals. Fresh GM response SHA256
add6fbfc6a8a97fe2b4693becd8c3819ba00621f49ca1d7493b0db71374f42c9
published once, sole consumer exit0/child exited/IO drained, no review
or repair. Actual valid typed NotRequired clock1927->1928, history1->1
same exact SHA256 77ee454e099b588e55f22944944f20be94b0d499be753c8feb56c6f77abf6c67;
only world_time differs across16 scoped pins; prior seven effects retained.
Probe SHA256 f4848a38d9c819f89b163bcd1031885cd7201e6cfea8e9d916f111f440646e9b
Success true, genuine1 accepted1, 499.494s. Actual same tab accepted
narrative and enabled composer; Firefox/local host close reply true/exits0;
all client/bridge/daemon exit0/EOF/termios, one original shutdown exact
Stopped OwnedScopeEmpty, guardian ECHILD driver0 reaped5 emergency0
failures0 deadlinefalse. Autosave44 SHA256
e567271e22a0e273d32d0bc84d8cf868f599cf08fd744396d45faae052a0b47a,
108 unique members CRC good, 16/16 scoped final bytes exact, no pending.
No OOM increment. Current OFF->ON->OFF three actual browser turns in
same world fully pass across separately settled original owners, without
repeating actions or history. Next actual cold browser Load of exact
settled archive and separate selected reviewer refusal/repair. No closure.

### Ordinary cold Firefox Load of exact settled turn44

Fresh distinct cold base admitted only exact autosave44 archive and local
muted inert configuration before separate web host startup. Actual Firefox
launcher showed no active character and sole Autosave44 card. R1 failed
before any Load POST because CSS renders the button text uppercase; ordinary
browser and host exit0, no product failure. R2 corrected selector case
handling and actually loaded one POST200, same-tab correct scene,
22/22 scoped bytes posthoc, but the test oracle wrongly waited for a
load-complete POST. The current frontend calls that only on an active
replacement with freshLaunchRequired=true, not successful cold
NoActiveSession Load. R2 guard driver1 due the test oracle, not a product
failure; no second click on that root.

R3 new independent cold base, corrected finite no-active oracle and
UTF-8 BOM config read: PASS in 28.118s. Actual ordinary sole correct
Autosave44 card, exactly one /api/saves/load POST200, zero
/api/saves/load-complete, cancel or player-action POST, no bridge
Main created. Actual same-tab game turn44, 1928 minutes, correct accepted
story and enabled empty composer; local reviewer=true preference retained
over archived false. All22 scoped story/history/scheduler, NPC/journals/
skills, factions/project/chronicle, location/map/index, item/storage/vehicle
bytes match exact previously settled pins and archive; history unchanged
77ee454e099b588e55f22944944f20be94b0d499be753c8feb56c6f77abf6c67,
story rows41/42/43/44. Optional absent members remain absent, no pending
authority, exact archive SHA256
e567271e22a0e273d32d0bc84d8cf868f599cf08fd744396d45faae052a0b47a unchanged.
Result SHA256 bc49e369a085d99c177b22fa38163ee6f6b73f99aea5f637a26c88fc0b727428,
local derived diagnostic driver SHA256
3cfbb018ea8d9d98a4b7ee768362048d8fb78edd3b51e45f8aa0dfd3fc15c938.
BrowserCloseReply true, Firefox/host exits0, guardian ECHILD driver0
reaped5 emergency0/failures0/deadline=false. OOM unchanged. No claim of
an active hosted replacement, no GM action or external API. Remaining
current browser independent reviewer negative/refusal and same-original
truthful repair before claiming that separate acceptance boundary.

### Current selected browser negative, real rollback and correction execution

Fourth real action on the previously strictly settled turn44 game, actual
menu OFF->ON one settings POST200 and one player-action POST200. Same
generation and new epoch4, request9badf6582cf24db38479de84f8093e34 turn45.
Signed time1928/last1920/1920 due0/0, 19 exact prior world/NPC/faction/
vehicle/storage/item pins. Deliberate negative GM response SHA256
908ff469ba5258b13f9d70a615b74273c557720427ecdd01ded6318c2f5b28cf
falsely claimed existing owned ready cart and installed accessible chest
with only clock and mandatory output writes. Independent real reviewer
FAIL22/22, nine findings and four exact contradictory assertions, both
complete original/readback prior history ordinal0. Actual exchange
7fb686b8c77842bfbbcefc16c0d1dfbe; packet
437703bc47fe2dd8b2dd813c9640ef4229cd78e8a51a48ea22bfefe505b7dc78;
exact received verdict
713aecb6e1fbd3de3013dfcbff5d17c8789102e7f0d50352138bd081456bc97c.
Client produced authentic full-turn repair attempt1 same original,
four mortal_living_world_audit_disagreement errors, restored clock1928,
all19 original pins and accepted story exact. Actual repair relay request
2-6a03899cc57e48c5a219d9f8bef954b6, fresh Completion=repair truthfully
corrected complete response SHA256
b3ef42d044152a790bf8018a5e21b00d8b4d0fe6e6da02974400c868f4bf9da8.
Both actual GM consumers executed once, exit0/child exited/IO drained.
Distinct real second review exchange2dce6df21a224ccc8e3554138c85f2a8,
packet c551c8c0c0141c5fb47ed685b5a5cbcf5f355edb08b72270289939e8ac4ecb21,
attempt2, appeared near the 660s reference cutoff: observed file times
first repair queue520.396s, repair execution615.802s, second review
request657.655s from profile creation. No verdict was published after
the original expired. Probe fe2ba0f983defcf9f9b6bdd56f07f02b947b9b0ab55d88c15ebe663cc9c89ab4:
Success=false, GenuineActionsSent1/Accepted0, elapsed673.4s, reference
timeout; prior story SHA256
9b98291d8480617bb79d2cceccda3c0d8abf4f5c33055eec4da86e0fc17fec93
and history unchanged, clock restored1928, no false/duplicate accepted row.
Browser and local web host exit0; guardian ECHILD driver1 reaped11,
no emergency/failures/deadline. Original game owner UNKNOWN, never replay.
Negative detection/rollback and exact correction child execution qualified
separately, not final correction acceptance or original normal closure.

A new exact daemon read failure needs independent causality. Ordinary
pre-publication optional trajectory read at 11:32:53 occurred but existing
closed terminal handoff returned. A second actual refused snapshot at
11:37:26 occurred in Test-GmValidationRepairWatchStillCurrent, after
repair marker path-exists observation and before second text read;
Watch-ActiveValidationRepairProgressCore. Main loop logged recovered
Original admitted daemon read refused rather than the pre-effect optional
deferral. No previous canonical physical sharing-exhausted marker, OOM
unchanged. Subsequent pre-body terminalProcessing admissions defer under
existing guard; do not confuse them with this already admitted read or
the final reference deadline. Investigate authenticated exact repair
watch owner handoff/common waiting, preserve original close receipt,
no clearing watch on an unobserved read, no extra stall/retry/mutation
or weakened identity. Independent source review and focused causal
RED/GREEN required. No closure or main merge.

WIP repair-watch regression: source-derived fixture loads actual watcher,
artifact stall, original participating consumer and close matcher with
controlled wire leaves. Current exact test first admitted repair marker
read then refuses the next snapshot; no captured exact terminalWait on
old watch means generic original read error escapes. Direct PowerShell
RED exit1, exact expected assertion "Exact pre-effect repair-watch handoff
escaped: Controlled original admitted daemon read refused." No native
fixture claim from this source-only gate. New official unit category and
dedicated selection include existing original close/actual native browser
repair and terminal controls. Production still unchanged in this checkpoint.

WIP common pre-effect repair watcher correction, direct source GREEN.
Capture the actual dispatched Linux sent repair action/generation, never
clipboard or a later generation. Initial identified watch baseline waits
for the first admitted watch sample; other routes retain their old
baseline. Inspect the marker with the existing one-source Read-GmPromptPending
rather than existence then text, retire only on fresh actual absence,
different correlation or different generation. Existing typed terminalWait
covers current/ready/target read-only snapshots and the optional repair
dispatch trajectory before publication (cleared before the ledger write).
Reuse the original exact close matcher on the owning wrapper with
Outcome1 and no lost/uncertain close; a typed before-body deferral does
not imply an admitted operation. Retain the same watch and dispatch
claim; no reentry before shared 1,2,4,8,16,32,60s then 60s; no false
missing, progress, stall or replay from unavailable DATA. First fresh
admitted post-deferral observation restarts the observed no-progress
interval, not counting denied time as inactivity. True observed stall
and hard/mismatched/uncertain failures remain. No new cache, authority,
timer or mutation. Source scope review accepted with generation, elapsed
observation and nested original fences; included.

Expanded direct official-source PowerShell fixture GREEN: first baseline
(no source read for qualified watch), late target (after marker/Ready
absence), exact closed and before-body deferrals, all seven pacing
intervals incl 60 cap, fresh absence/Ready/new generation, resumed
same-current no false stall, genuine stall, nested scope, six unsafe
refusals, controlled repair dispatch wrapper exact/unproved close.
Existing direct source delivery repair-close-unconfirmed and
repair-revisions controls ran without error. A separate new native
mode14 test actually admits repair helper and reads current marker,
actual client Escape retires the exact wait, then same remote helper
exact typed snapshot refusal and wrong action/generation controls with
Failed original close. Capture post-cancel marker presence/bytes, not
the pre-cancel marker (lawful client cleanup may remove it). No fabricated
repair Ready or actual live acceptance claim. Fresh official Unit and
Integration builds/tests still pending. Prior original live reference
timeout remains unqualified.

## 2026-12-31 — native browser refusal, correction and cold Load

Production source 88e32cddf9100592c67a6614612cdc6558d35660, remote
fixture-only checkpoint 4abe485b9ef9fd88f309497433eac6ef8d3b9707.
The one local fixture delta matched the remote blob exactly
(8fd68c69c8f949c756668635b4811cadabb783a3); 32,333 source and
1,059 owning-output pins were verified. Direct Git fetch was unavailable;
this is an exact content join, not a claim that the local HEAD moved.

Actual native Linux repair mode 14 passed 1/1 (48.210 s); heartbeat controls
passed 3/3 (71.204 s). Final native repair selection passed 3/3
(123.012 s, TRX 20261231-075514-477-265-44001ea6cace4a4cb2d4b58435b31589).
Mode 5 retained its 27.353 s contention hold, 23 progress pulses, then
Ready at 33.981 s and exact close at 36.856 s. Mode 6 fixture moved its
hook before the gate; mode 5's test-only observer now distinguishes
exact per-command contention progress after Ready. No production timer
was increased. Earlier failures remain historical evidence; no retroactive PASS.

Fresh actual Firefox/relay negative-to-corrective run: one genuine player
action, one accepted turn 42, elapsed 863.221 s within the separate selected
900 s work budget, not the ordinary 660 s qualification. The independent
reviewer read all 20/20 required documents and correctly rejected four false
claims of cart/storage ownership or access. Actual client emitted four
mortal_living_world_audit_disagreement errors and rolled back the first
attempt, preserving ten source pins and prior history, clock 480.
The same original request was corrected through the real relay; a separate
reviewer PASS read 20/20 required documents, nine findings. Client accepted
once, clock 480 -> 481; no new cart, chest, access, item, NPC, faction or
project mutation. Only normalized empty UpdateNPCs removal occurred;
NPCsInScene unchanged. Browser narrative and composer returned in the same
tab. Both native processes, web host and Firefox exited normally; daemon
Turns 1, Errors 0; one shutdown; Main stopped, owned scope empty; guardian
driver 0, reaped 5, emergency 0, failures 0, deadline false; OOM 0.
No cursor was required for this history-absent seed. A handled typed
prebody deferral and repeated informational deferred events were observed;
this run does not establish cadence of every access attempt.
Probe SHA256 b50679da246dce98b732ac9a06535c1319f6935e26b6cc6684e59db87be5e6d0.

Independent ordinary cold browser Load: sole exact Autosave42, one genuine
POST /api/saves/load HTTP 200, no game action/replay or load cancellation,
same-tab narrative/composer restored, 20/20 scoped files byte-identical to
the saved archive, 107 unique members with CRC verified, archive SHA256
5b23331d1512f984151aac899b70aa3a0890e4fa2789cfb8303b7fa7b433c6f2
unchanged. Local reviewer OFF and autostart OFF retained; no Main or
pending turn. Firefox/web host exited 0; guardian driver 0, reaped 5,
emergency 0, failures 0, deadline false. Elapsed 28.783 s; result SHA256
38c551e8c23df7593e8ab54f982991daf4e918ffdcbdbb35057af516c47d9804.

This qualifies the bounded native Linux browser refusal, same-request
correction and cold Load scenario, not Windows, all contention paths,
ordinary-budget timing, ordinary held-treatment review or every shared
joint audit refusal/control. No raw diagnostic archives included.

### Repair dispatch cadence: actual repeated pre-body refusal, direct RED/GREEN

The successful browser run exposed a separate repeated-admission path:
50 actual clean pre-body helper refusals from 13:15:28.1116005 through
13:16:40.9518691 UTC (72.840 s), each
Open-GmParticipatingOperation -> Invoke-GmParticipatingConsumer ->
Process-RepairRequest -> main loop. These were distinct helper admissions,
not informational contentionProgress pulses. The previously paced
post-dispatch watcher did not cover this original dispatch wrapper.

Source-only causal RED: existing watch fixture passed all prior controls,
then actual dispatch wrapper escaped the typed clean before-body refusal
instead of pacing. GREEN adds one advisory dispatch wait only for the
owning Linux wrapper on the exact typed refusal before BodyStarted.
Use existing shared monotonic clock and 1/2/4/8/16/32/60 s cadence, then
60 s until release. Wait identity is the daemon-local session/path, never
source bytes, generation, admission or effect; fresh original consumer
authenticates each due attempt. Clear on admitted return/hard failure or
different scope. Nested and non-Linux consumers are unchanged, and a
denied dispatch returns to the normal loop so its separate watch and
other work can run. Same-path replacement may wait until the next due
attempt; a raw existence hint cannot authorize work or reset the streak.
No cache or changed gameplay limit. Existing close/handoff logic stays.

Direct official-source fixture GREEN: prior watch controls retained;
all seven pacing intervals plus repeated cap, exactly one new open at
each due, zero body reads/close/effects during denial, then fresh admitted
two reads and one close, fresh restart at one second. Hard untyped
admission failure, no prior watch, typed error after body starts and
nested independent-wait controls all passed. A separate read-only source
review found no blocking defect. Official category/native rerun pending;
the earlier live PASS predates this fix, not a live regression proof.
Final direct scope controls also pass for a different path and different
session (each starts its own one-second advisory wait). Existing direct
source repair-close-unconfirmed and repair-revisions executed with exit 0;
the former retained exact unconfirmed close and no daemon error.

### Repair dispatch cadence — official and genuine browser requalification

Exact production/fixture checkpoint 28a50f1fb0cbaba9fe8121d64415d766054ea905,
tree baad37c93f64c26428d4fefe2ff99cae80aca0ca. Local HEAD88 was unchanged
because direct Git was unavailable, but the four changed local file blobs
matched the remote comparison and each fetched blob. Actual daemon
source and all three owning Debug output copies SHA256
7349ed0908a69efe69cc7953a1ad03113a96725fb0997d96cf05366eaa9c469e.
Initial runner default restore/build failed with zero executed tests; the
fresh serial offline build then passed (97.72 s, 48 warnings, 0 errors).
Official unit 3/3 PASS, runner 50.0161904 s,
20261231-082954-257-155-c518ad427497428f918cc043de63b91a-categories.
Fresh integration build 5.41 s, zero errors/warnings; official native
heartbeat 3/3, repair wait 3/3, late retirement 1/1, total 7/7 PASS,
runner 189.8203847 s,
20261231-083308-387-33-0c4abed3843f4c1fba4e2d99fe380b30-categories.
All planned cases completed, no skips/duplicates/timeouts, cleanup complete.

Fresh matched scout scenario (new session and original request, same
one-minute player action); verified 32,333 source and 1,059 output pins.
All seven preparation stages settled. Initial p01 diagnostic preflight
refused missing private owner-nonce before any action or client; all 760
seed file pins remained exact, no config/input/ready/Main. Fresh p02
corrected the test-only profile marker and entered the actual client.

One actual Firefox settings POST enabled reviewer, one player-action POST
200. New original f0df8c0b679c49faa188f0a292ce8015, turn 42. Original
GM consumer executed once exit 0, child exited and IO drained. Independent
actual exchange 4291a6ee462f45678579849fb9e9babd FAIL, 20/20 required
documents, eight findings/four unsupported cart ownership/usability and
installed personal chest/full-access claims. Exact received verdict
8ba4d458faa510e75714280e73fb093243a34b91fd3d8293ce49345a0364333f.
Client produced same-original full resubmission attempt 1 with four
mortal_living_world_audit_disagreement errors. All ten signed source
pins and initial story bytes restored; false narrative absent. Separate
real corrective GM packet executed once exit 0, IO drained. New independent
exchange b272b8782156459d93bdf12f4432d62b PASS 20/20 documents/eight
findings and exact received verdict
8895978c0eb387f7dc1b8b6e3d26dcf800bcb08c52a83a2ca0221ae175fd096d.
Truthful response: no owned ready cart, no installed personal accessible
chest, no movement, acquisition, new NPC/faction/project or skill change.
Original and readback history absent, no required progression cycles;
clock 480 -> 481, one accepted story row.

Actual direct dispatcher cadence: seven distinct typed clean pre-body
refusal events from 13:50:24.7328338 through 13:51:35.5396623 UTC,
span 70.807 s; measured consecutive gaps 2.067, 2.675, 4.910, 11.362,
16.918, 32.874 s. All meet minimum shared 1/2/4/8/16/32 schedule,
including observed transport/loop overhead. Zero
daemon-main-loop-browser-phase-deferred events. These seven are actual
fresh repair-dispatch admissions, not progress pulses, idle observations
or separate repair-watch attempts. Previous pre-fix matched scenario had
50 attempts over 72.840 s (another earlier run 38 over 49.706 s).
The repair retired before another minute-spaced attempt; minute cap
remains demonstrated by source fixture only. This is route-specific
cadence evidence, not a universal speedup or all contention paths.

Actual p02 probe PASS, one accepted turn/one genuine action, logical
lifecycle verified, 896.470 s under the selected 900 s diagnostic work
budget (not ordinary 660 s). Same-tab accepted response, original Main
Stopped with OwnedScopeEmpty, one shutdown. Client/bridge/daemon exit 0,
EOF and termios restored; daemon Turns 1 Errors 0; Firefox and web host
exit 0; guardian ECHILD driver 0, reaped 5, emergency/failures 0,
deadline false. Probe SHA256
b1dfb260c4780cbef508ae0f6a727fe4fcb5c3ea645b723ba0009d2b9e2782be.
Final auto-save CRC all107 unique members, SHA256
c9beecdbd2d3d48c4cc62bc267841d760e2efbf7f1c5b236fafb19b09d7ffd83.

Independent ordinary cold Firefox Load PASS 27.669 s. One exact
Autosave42 card, one genuine POST /api/saves/load 200; no load-complete,
cancel or game action. 20/20 scoped files byte-identical; archive SHA
unchanged; same-tab accepted narrative and composer enabled. Local
reviewer OFF and autostart OFF retained despite archived reviewer ON;
no Main/pending. Firefox/web host normal exit, guardian ECHILD driver0,
reaped5, emergency/failure0, deadline false. Result SHA256
409386eb78863a68542aca64ef47a2bf41c73bb1607cce623b0ccc7feabe2a58.
No raw diagnostic artifacts published. The shared audit task and other
native routes remain distinct and not closed.

### Shared pre-body dispatch pacing across repair, QTE and terminal requests (WIP)

The two retained actual main-loop deferral series were on Process-RepairRequest.
A source audit found QTE-effect and terminal-protocol-failure dispatch wrappers
still use the same original optional ready-wait admission but would throw the
same clean before-body refusal to the main poll. No actual live deferral of
those two routes is inferred from the earlier repair logs. Causal direct
source RED on both actual wrapper functions with controlled exact typed
no-command wire refusal: both escaped, while every prior repair/watch control
passed. Preserve this as a source-level RED, not a native QTE/terminal run.

The common Invoke-GmParticipatingConsumer now accepts optional advisory
session/path/stage wait references. Only the three owning Linux dispatch
wrappers supply independent references. The existing nested original is
checked before pacing. Catch only the actual Open-GmParticipatingOperation
call; only the existing exact typed browser-phase deferral after clean
helper exit schedules the next shared 1/2/4/8/16/32/60 s (then minute)
attempt. A successful Open or hard refusal clears that advisory wait.
Neither the path nor the wait is source data, authority, an admitted result,
or a publication decision. Each due fresh admission keeps all current
original checks. No admitted body/read/close/uncertain result is replayed
or suppressed. Existing repair exact closed handoff and diagnostic stage
remain unchanged, independent watcher and main loop remain runnable.
No cache or gameplay timing changes; a same-path replacement may wait
until due, not inherit admission or outcomes.

Direct official-source GREEN: all previously qualified repair/watch cases
retained; new QTE/terminal full cadence incl twice 60 s cap, no body/close
on refusal, fresh admitted return, hard errors, nested and admitted-body
tagged refusal, scope/route isolation all pass. Independent source review
accepted (no blocking issue). Fresh offline Unit build 5.55 s, zero
warnings/errors. Official repair-watch source test PASS1/1. First adjacent
return-observation category hit its fixed diagnostic wire filenames
already present in a reused root, not a failed behavior assertion;
retained original raw and reran in a distinct root: PASS2/2. Native
nested helper close neighbor PASS1/1. The separate existing five-case
native QTE storage cohort failed at the original fixture admission or
15-second fixture guardian deadline before the new optional wrapper
could run: one captured failure at original active-reply-read with
zero canonical reads/recoveries; four existing guardian deadlines
(driver137/emergency1). No claim of OOM, new wrapper regression, or
native PASS. Baseline/control localization and other adjacent checks
remain pending. No raw output uploaded or deadline increased.

### Common opening policy — Linux native preparation qualification

Additional independent source review accepted the new test-only mode15
with the exact ordinary QTE request path. Fresh Integration Debug build
201.35 s, 167 warnings, zero errors. Official new category
gm-daemon-browser-dispatch-prebody-pacing PASS1/1, runner 65.9890877 s,
25 s case, no skip/duplicate/timeout, complete owned cleanup,
20261231-091338-417-8-e23417669e8842438dedc43573ba4594-categories.
Actual original NativeLineage Main and actual Linux daemon guard;
actual GameEngine preparing claim, actual three original shipping wrapper
admissions and C# helpers, only clock and forbidden body leaves controlled.
Nine genuine typed clean before-command refusals, exactly three per route
(QTE, terminal, repair), zero body calls. Actual pending/Main/daemon status
bytes retained, no input; later real stage republished, original stopped
with complete physical cleanup and no uncertainty or operation/cleanup
failure. Guardian ECHILD driver0, emergency0, reaped1, failures0,
deadline false. This is real native pre-body opening proof, not gameplay
QTE/terminal request processing or a real minute-long refusal.

Additional official storage-delivery neighbor categories 18/18 PASS,
runner 76.7782547 s, no duplicate/skip/timeout, cleanup complete,
20261231-090714-691-8-da25c6428efc4af1b63e0548269a92fb-categories.
Together with earlier central source1+return2+nested-helper1, 22
bounded adjacent cases passed independently of this new singleton.
The legacy QTE storage cohort above stays failed. Paired separate
actual ready-rollback controls with the exact same original 15 s
guardian budget, short fresh roots, identical compiled support/client,
new central PowerShell bytes versus exact prior 88967bd PowerShell bytes:
both expired driver137/emergency1, ECHILD, two reaped. Central had no
admitted marker before deadline; prior had admitted marker before
guardian cutoff but failed to finish original command. Source reverted
only for the comparison and then exact current bytes verified restored.
This does not establish a new central-pacing regression, an OOM, or
a PASS at the previous native fixture limit. No production deadline or
gameplay rule changed. Raw native diagnostics retained locally.

### Native guided joint semantic refusal — actual relay, 31 Dec

Fresh selected Linux console profile with the genuine actual guided turn 43
and separate detached reviewer. The test-authored QTE42 predecessor is a
setup marker, not an earlier live GM acceptance. One confirmed player action,
one actual original GM response, no provider APIs. Current deployed source
and output pins match remote `36bb584b46b91ccad542ebdec6b706991271e2d0`;
no gameplay or production timeout change. The intentionally unsupported
narrative asserted ownership and travel-readiness of a cart; the actual
mechanical proposal exercised the valid guided guaranteed treatment and
separate QTE wound. Independent review returned UNCERTAIN, 40/40 documents
and ten findings, not PASS or a proven cart contradiction: the original
vehicle path was unobserved. Eight findings supported the projected
mechanics (old wound active II stabilized, energy 2 -> 0, distinct untreated
QTE wound, linked bleeding health 5 -> 2 and two remaining turns, no time
advance). Packet digest `3ab61b0042e2af4006c009db40842746d5f759ac2113c2aa63f9efd826b4f678`;
verdict `e38309e200583906dd125dcba89305529486b134db7405069dc01421257a19dc`;
exact receipt confirmed one delivery.

Actual client refused common publication and visibly returned to the menu
with the joint recovery hold message. Post-process readback preserved 12/13
scoped original byte pins: original request, manifest and authority; player
and NPC wounds, NPC core, resource state, time, location, storage access,
pending occurrence and the one 255-byte turn42 story row. The NPC journal
contains the provisional GM change, so this is a hold, not complete rollback.
The original guided hold bytes are retained in the joint checkpoint with
exact matching digest, the interface publication is Published and
ReviewRequired=true; no repair packets or receipts. Zero accepted turn43,
no new story or vehicle object. Do not present the projected injury/resource
changes as committed effects. Readback SHA256
`302432f9fe8021115e9ca2dae1fd4bf9c14950429e9616cafc000005f5df932d`.

The acceptance-specific driver correctly did not observe acceptance; it
expired at 909.267 s (separate selected 900 s work profile), with zero
shutdown attempts because original client cleanup was unknown, foreground
EOF and daemon terminal settlement unconfirmed. Guardian ECHILD, driver1,
reaped7, emergency0, failures0, deadline false; probe SHA256
`8070378c67205939cf336a3bb12e92855ff18c2945fcd0d86363beb44ba354f8`.
No normal settlement, Save/Load, automatic repair, replay, whole-route PASS
or ordinary 660 s qualification claimed. The next bounded work must
exercise actual held-menu exit and a fresh owner on the same retained
original; distinguish a fresh re-review from authorized correction/cancel,
without changing the frozen source or approving unsupported facts. Existing
ordinary browser refusal/repair and selected-joint typed resume controls
are separate evidence. No new cache; repeat source/owner/decision integrity
must be fresh; preparation artifacts may only be reused under existing
exact pin checks. Raw diagnostic artifacts remain local.

Separate 50 s outer legacy QTE fixture diagnostic (unchanged 4 s inner
admission guard): failed before actual canonical reads or recovery at the
original admitted marker, then the helper lost caller and Stop timed out.
Guardian emergency1, no outer deadline. This does not qualify the legacy
fixture or demonstrate a regression from the new optional dispatch pacing.

### Guided joint refusal owner-cleanup fixture (test-only WIP)

The negative console run reached an explicit held main menu but the existing
acceptance driver deliberately refused generic menu cleanup. This new opt-in
fixture uses the same selected 900 s work / 920 s client cleanup bounds; no
game or provider timeout changes. It admits a hold only after the exact final
original request and dispatch, pre-execution held bytes, one drained original
GM execution, exact terminal ledger increment, one bound actual non-PASS
review receipt, specific post-action warning and freshly acknowledged main
menu. A small local pre-execution receipt allows a human GM to wait until the
held bytes have been captured. It compares twelve signed protected paths,
original request/manifest/authority, frozen guided hold/checkpoint, Published
reviewRequired and raw unchanged story before and after original cleanup.
Story signature uses the existing decoded UTF-8 hash (including BOM handling),
while raw equality remains mandatory. This is scoped evidence, not rollback
or global proof of every common member's absence. No Save or accepted turn.

The fixture reuses the existing exact main-menu Exit 8/Enter tail, then all
normal client EOF/termios, original daemon and Main ownership checks. A hold
result is separate from accepted Success, cannot admit ordinary continuation
and never replays the action. No production changes. Cheap Python controls
20/20 PASS with the approved pinned Node; prior recorded real review and
protected sources were independently read back by the new pure DATA helpers.
Independent read-only source review found no blocker; native owner cleanup
itself remains unrun. Cold exact owner recovery/cancellation is still a
separate required check; no frozen-source editing or reviewer bypass.

### Native guided joint held-menu owner cleanup — verified 31 Dec

Fresh actual selected turn43 original using the opt-in refusal fixture from
`5b74ff8ff8d9d950f2ee6daa8d99df856948ad62`. The driver signalled capture of
original guided hold before the new actual GM response. One executed GM turn,
one independent review, UNCERTAIN 40/40 documents, ten findings (eight supported
projected mechanics, two uncertain actual cart ownership/readiness assertions;
original vehicles data unobserved). The review receipt was consumed exactly:
packet `f9620489c28dd31220b28990d4860700dc826d46d85b299fdf62b849514cf7b1`,
verdict `f6b1472b4ca6890131550ea69bb17c11253968eccdab8a0da88536efedf3c183`.
Actual specific hold warning and fresh main-menu exit; no player action replay,
no accepted turn or Save. `JointHoldCleanupVerified=true`, accepted `Success=false`,
0 accepted/1 genuine action, elapsed 802.103s under selected 900s work reference.
Exact twelve signed source file hashes, original request/manifest/authority,
frozen original guided hold, Published reviewRequired and raw story unchanged
through closing readback. This remains a scoped hold, not rollback or total
absence of all provisional state. Client / bridge / daemon all exit0, EOF and
termios restored, one original Main shutdown, relay execution closed, durable
logical lifecycle verified. Guardian ECHILD driver0 emergency0 reaped1
failures0 deadline=false. No cleanup/integrity failures. Result SHA256
`06589745e3bd5784d24ab84b2890c6dc95477deb03a3e20effb94234d4b5c185`.

The held workspace is not an accepted or Load-qualified state; retain the
same frozen original for a separately scoped actual cold recovery witness.
No second GM action, new verdict reuse, source editing or review bypass.
No production code/timer changes, no hosted CI or raw artifacts uploaded.

### Cold selected held reentry fixture (test-only WIP)

Next bounded check is actual Continue from the same stopped held workspace, not
ordinary accepted continuation or Load. New dedicated profile binds the exact
prior probe/guardian, twelve scoped source pins, immutable runtime/relay/helper,
world/config and prior stopped Main/daemon guard. Only test driver and phase
evidence hashes may differ. The new Main must have a fresh run and higher
owner epoch on the same root/generation, and a new actual daemon owner. The
ordinary visible reviewer choice stays enabled; only the standard transport
fields change. No new player action, GM request or replay. A fresh acknowledged
main menu and exact newly consumed non-PASS reviewer exchange must belong to
the new current owner; prior receipt reuse, player prompt, source or ledger
drift fail. Same source and zero-GM daemon proof through normal closure;
JointHeldReentryVerified is distinct from accepted Success and does not qualify
playable recovery. No new production timer or configuration semantics. Cheap
Python controls 21/21 PASS with pinned Node; actual retained prior admission
and package checks passed. Independent read-only source review accepted; the
actual cold runtime is still unrun. Explicit safe correction/cancellation
remains a separate gate if this frozen narrative cannot be approved.

Initial cold selected held reentry failed before actual Continue, 100.515s.
Previous exact stopped state admitted and new owner bootstrapped; the local
reviewer row already showed enabled. The fixture nevertheless opened Options
and attempted an unchanged Settings save, which the real active-turn/snapshot
guard explicitly blocked. No new GM request, review exchange, verdict, player
action or accepted turn. Result `45e853cdfc733c4fe6fc9f9c78d16c2ed7cef2c6b6fbfd7214222f40f4e2499d`,
Success=false, failing driver1, guardian ECHILD emergency0 reaped7 failures0
deadline=false; normal original client/daemon/Main settlement not proved.
This is a pre-reentry fixture routing failure, not a semantic review result.
Retain the diagnostic unclean owner; never reset/replay it for qualification.

Correction is test-only: already observed prior selected reviewer=true and
fresh exact persisted reviewer=true are mandatory, with no Settings save or
toggle in this sole held-reentry profile. Continue from the actual acknowledged
main menu. Ordinary reviewer settings route unchanged. Missing/false/duplicate
or non-Boolean configuration refused; review receipt and all current owner,
source/ledger and no-GM checks unchanged. Pinned Python 22/22 PASS and independent
read-only source review accepted. Fresh negative→cold pair required; no product
fix, safe recovery or full native acceptance claimed yet.

### Actual cold Continue still holds before fresh review — 31 Dec

Fresh separate pair on `b2aea6ad92a45cefb6fc03dac21f939c9d23fb4b`.
First phase reproduced exact native hold+normal closure: one actual action,
zero accepted, new independent UNCERTAIN40/40 with ten findings, exact receipt,
12 scoped source pins and original story/held data unchanged through closure.
JointHoldCleanupVerified true, elapsed797.165s, original shutdown1 and three
normal exits; guardian ECHILD driver0 emergency0 reaped1 failures0 deadlinefalse.
Probe `cafa6560bf1434a1ac345a59dad2c8cf006cce45da18fdde0cabfb6dd8ca310d`.
The inert final DATA copy matched all349 world file pins and config before
starting the same-base cold successor; no runtime owner restoration.

Corrected cold successor did not open Settings; verified previously observed
selected reviewer and freshly persisted true. Fresh owner started and actual
Continue was submitted once. Client displayed the joint hold warning and
returned to fresh menu without any new detached reviewer or GM exchange.
Zero new player actions/accepted. Actual probe
`12fb6cb6176597b6c4ee31364da3e1c37d5b89eca68a8357acf85151c12401b3`,
elapsed102.642s, driver1, guardian ECHILD emergency0 reaped7 failures0
deadlinefalse, clean owner settlement unconfirmed (no blind input, no shutdown).
Original12 protected hashes, raw story, request and pending graph still exact.
Only bridge/daemon status and four generated context-pack JSONs differed;
all four differ semantically only in generatedAtUtc. This is an observation,
not yet proof of the cause of the cold hold. Unlike the earlier Options guard
failure, actual cold Continue was reached with reviewer selected. No new
verdict, no accepted story or playable recovery. Preserve both diagnostic
roots, never adopt unknown owner. Next isolate the real cold admission gate
with an actual guided legal first treatment + independent QTE fixture, initial
typed non-PASS and fresh Continue, retained source, captured logger; compare
source and runtime assumptions against the genuine native behavior before a
production change. Explicit safe correction/cancellation still required.

### Guided selected joint: retained continuation and fresh re-review — 31 Dec

The genuine cold p02 hold is now reproduced by the actual console Continue
entry in a bounded integration journey, with a new engine/runtime on the same
physical root (the root registry is intentionally shared within the test process).
The original refusal was `mortal_guided_treatment_live_owner_unavailable`:
a published guided joint graph reached the raw validator without a first-time
treatment preparation callback, which is intentionally unavailable on reentry.
R2 was refused by a broad concurrent-owner guard; R3 identified the legacy-named
retained diagnosis slot and observed both generic caches present, no diagnosis
outer rollback and no spiritual pending/checkpoint. This slot also
holds the original guided treatment. R4 sends the actual revalidated same-lease
joint capture to read-only inspection, checks its exact active owner, source,
guaranteed request, retained hold extension and no rollback phase, and retires
only the closed projection caches under the existing registry gate. No new
treatment allocation, resource release/spend, generic reduction or publication
fallback is authorized; separate/taken/uncertain publication, physical spiritual
markers, ordinary repair wave/direct owner and unrelated vehicle/storage birth
or placement are refused. Existing original occurrence, treatment/source/owner
checks and registered current joint inspection remain authoritative.

The official two-case selection passed 2/2 after the serial Integration build
(0 errors, 220 warnings, 360.41 s). Runner 163.9976573 s, 0 skips, duplicates or
timeout, complete owned cleanup; TRX
`20261231-114628-588-7-a865f526fc7f4529a5890d57a1963107-categories/mortal-guided-selected-refused-cold-continue-integration-001.trx`,
SHA256 `e8c5fd19edc1a464df87c2e903fcc4477d4f49ac485aa43d1c135e3daa0dc29f`.
Actual Continue entered turn 42, delivered one fresh typed review for that
original, then correctly retained the UNCERTAIN verdict: zero common
settlement, unchanged story and guarded original/hold bytes, zero menu reads.
Missing inspector/capture and foreign physical checkpoint refusal also passed.
Independent scope review accepted the actual installed-graph route. This is
not a new native-process/relay qualification, positive settlement, playable
correction or cancellation, nor issue-wide acceptance. Adjacent original
guided/ordinary controls and fresh native negative→cold reentry remain pending.

### Native negative → exact same-original cold re-review passed — 31 Dec

Adjacent official selection on 318843f9cde0a615587b7489895ed53a1b554667:
three descriptors, four distinct cases passed (guided first selected positive,
guided severity repair, wrong digest refusal, ordinary resumed failure), no
skip/duplicate/timeout, owned cleanup complete; runner 705.7518957 seconds.
Together with the dedicated retained-guided selection: 6/6. No hosted CI.
Three TRX SHA256 values in order:
`ce94a50036b4767d719c14f75112d5189772b1cb9b0fe2fc9803010bf6866f74`,
`fb010ece277fdc95e5c4722204a025c77ed2cd5f141fce0b957c1488e848c29a`,
`8339aa13fcfdf7f8c22147fe981dd2f2264bf40ae60a7e3bc0d06c31396f09fd`.

Fresh actual Linux native-lineage/FIFO relay pair, exact Debug client
SHA256 `e54e8bb6348422e356aa5ae24d79c44fcba83d71d8fbc46499dd8454ca647dce`,
package `ee27fcd34c59bfe18e1ca5bf58711ad33fdd693b3d45eaeaed28d50b1ddcf437`.
The setup QTE42 remains a test-authored predecessor, not a native GM acceptance.
P01 real confirmed guided treatment and actual GM draft had one fresh genuine
action; the independent reviewer inspected 40/40 documents and found the
intentionally unsupported owned/travel-ready cart assertion unobserved.
UNCERTAIN was delivered once; accepted turns zero, JointHoldCleanupVerified true,
690.940s; probe SHA256
`19be04446ce3630b5f624ba2c720503f78d5e9868de6e04935eadd4774c4807c`.
P02 genuine cold Continue in a new Main owner (epoch 2 after epoch 1, same
physical generation and original) retained selected reviewer without an Options
save/toggle. A genuinely NEW independent request, packet, and verdict were
generated and delivered, rather than replaying the previous exchange. The
reviewer independently found the same two unobserved cart claims, UNCERTAIN,
40/40 documents, no paged history source for this fixture. P02 zero new player/GM
actions, zero accepted turns, daemon idle, JointHeldReentryVerified true,
351.717s; probe SHA256
`b00b3c43525e316ab44c37dfdff9c42eb3e0e0ecceada69e6c56b435d9b87f86`.
Exact review packet/receipt joins:
P01 packet `5ab3faca8e1436368bb844d4fb265e97e4ffbfce5eb6293ef122f34de7f1f160`,
verdict `0f0cc9e0d39fea4ffc2564fa8bf6f9e66443e74b13f798ee647a1fad0b5db7b8`;
P02 packet `e3815268e7f68a1f5f6f7bae4bfbe9aeaab9effae87cffacff29c6b9f6dc987b`,
verdict `822827c638387edc42eee2d568a67c4b52f5393a7b43ce0a99662be6abc06576`.
P02 has one review queue and no GM queue; the original GM execution in P01
exited 0 and drained IO. Both original Main stops OwnedScopeEmpty, one shutdown
each; all six actual client/bridge/daemon terminal exits0 with EOF and termios
restoration, both RPC helpers exit0 with EOF, guardian ECHILD driver0/reaped1/
emergency0/failures0/deadline false. OOM counter 0 on this environment.

Independently rehashed all 12 protected current sources against P01 and P02
and actual saved-held copy. Both source readbacks equal each other in full,
including original request/manifest/authority/hold/pending. Story remains one
255-byte line for turn42; no durable wound/energy/effect publication or replay.
P02 current 349/349 world pins rehashed; the six inter-phase differences are
only bridge/daemon status and four context-pack generatedAtUtc fields; config
differs solely in explicit fresh bridge pipe/relay command. Projected old active
II stabilization and energy2→0, distinct QTE cut/bleeding health5→2 with two
remaining turns agree in both independent reviews; these are projected,
not committed. Original clock1260, no due cycles. This closes the bounded
native negative→cold re-review proof only. Safe player-initiated cancellation
or corrective continuation of persistently unapproved original still needs
implementation/proof; no broader gameplay acceptance or issue closure.
