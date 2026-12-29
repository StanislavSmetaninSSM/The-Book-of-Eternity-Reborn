# T024b: role-scoped history cursor implementation plan

> For implementation: use test-driven, independently verifiable blocks and
> the repository's official category runner. See reviewer-activation-plan.md
> (T024b) and spec.md. Do not qualify the whole task from a single block.

**Goal:** an actual independent reviewer and GM can select late history
records through the existing local relay, without passing the complete
history to the model or introducing a total save-size limit.

**Architecture:** capture exact authenticated canonical receipt DATA at the
existing owner boundary, distinguish original and candidate sources, then
stream one frozen bounded-record representation into the original private
role exchange. A role-owned index serves explicit open/next requests from
that frozen source. Each read is read-only; final acceptance checks current
canonical evidence and exact original request/attempt separately.

## Block A: exact current source and streaming detached representation

- [ ] Source/RED: use actual revision-2 canonical
  `game_state/world/mortal_living_world_history.json` (optional BOM,
  entries array), exact original/readback slice and current receipt. Verify
  detached record bytes, canonical physical digest and count; assert one
  exact current record with stable ordinal and distinct original/candidate
  source IDs even if identical bytes. Absent and unknown remain distinct.
- [ ] Implement a small detached source descriptor in
  `MortalOrdinaryLivingWorldAuditPacket.cs` /
  `MortalTurnAuditContract.cs`. Stream records from existing authenticated
  bytes, with the source owner and exact frozen identity. Do not create
  another full-history JSON string, whole-file byte-array copy, or global
  index. Reuse prior validated receipt DATA if and only if exact source
  identity is established. A temporary per-attempt detached stream/index
  may own DATA only; it is not session authority.
- [ ] Prove whole source digest and emitted record mapping, late anchor,
  UTF-8/Russian, duplicate/ambiguous anchor refusal and changed byte
  refusal. Record preparation memory/bytes/time separately from fresh
  mandatory integrity checks. A large individual record that cannot fit
  the page must report an explicit bounded subrecord request; no truncation.

## Block B: real reviewer role channel

- [ ] First RED in maintained actual reviewer link exchange, not a pure
  stand-alone pager: compact packet catalog, separate streamed source
  representation, exact reader command through original role exchange,
  late page plus next, old/foreign cursor refusal, close and cancel.
- [ ] Wire `MortalAuditBridgeChannel.cs`,
  `MortalTurnAuditRelayTransport.cs`, `BridgeHost.Reviewer.cs`,
  `ReviewerLinkLaunch.Exchange.cs` to stream the detached source with
  declared SHA and lengths into that original private link. Compact packet
  remains bounded; stream checks apply to message/record chunks, not the
  total canonical save. Never expose a model-chosen filesystem path; no
  new provider or second model connection. Distinguish partial transfer
  from a usable exchange.
- [ ] Use the current maintained `tools/gm-relay/relay_evidence.py` pager
  or a shared single streaming index for the actual canonical representation.
  Bind it in `relay_review_link.py` for the lifetime of the actual active
  owner/generation/session/request/attempt and section. Production generation
  is an exact string identity, not an invented integer. Expose a closed
  read-only command in `relay_worker.py`: section and ordinal or exact
  turn/session/request open, then an opaque cursor next. A command may
  only read the frozen source of that actual role, returns bounded exact
  data, never reaches the GM applier. Retire on verdict, cancel, repair or
  owner loss, even if bytes remain identical.
- [ ] Update the reviewer instruction and validator. Compact catalog
  alone or copying its digest is not evidence of examination. Required
  current source records must actually be read/represented and exact
  cited pointers validated against native record values and original
  source/attempt. Optional history can be selectively opened; never
  require a model to read gigabytes unnecessarily. A verdict cannot
  claim coverage of unavailable or unexamined mandatory evidence.
- [ ] Native local bridge and actual independent reviewer role read a late
  record and next. Demonstrate repair invalidates the previous binding,
  and review commands cannot cause GM writes. Measure actual stream and
  page bytes, allocation/time and integrity checks. No full-history
  inline fallback counts as a passed capacity gate.

## Block C: distinct GM read route

- [ ] GM reads the exact signed original history slice through its existing
  authorized GM helper/context pack, not through the reviewer handle or
  a raw arbitrary path. Bind a separate role-scoped pager via
  `relay_cli.py` / `relay_worker.py` and existing participating original
  helper. Do not hold canonical authority while model deliberates.
- [ ] Exercise actual GM read late exact anchor/continuation, wrong
  generation/role/attempt/section, cancellation, closed prior turn,
  same bytes on a repair do not preserve cursor. Ordinary mutable GM
  reply remains separate and original one-shot publication unchanged.
- [ ] Deliver synchronized daemon prompt, Rules, Examples and usage
  documentation specifying selection instead of full-file reading.

## Block D: joint qualification

- [x] Real multi-turn mortal game with default-off console/browser menu
  toggles, GM and distinct reviewer using actual cursor route. Linux
  console f57fedc3 and d36ab6e7; Firefox same-save turns42–44 on
  1007f893 (ON/ON/OFF), actual current matched 7f76c5a (ON).
- [ ] Long Russian history including late anchors and repeated reads;
  test size representative of 1 GiB or larger source without interpreting
  message budget as a save limit. Attribute time/memory separately to
  canonical capture, index bind, physical integrity reads and per-page
  lookup; do not count a previous full parse as free.
- [x] Verify current references, NPC goals/movement, threats affecting
  locations, faction projects, no fabricated consequence or public
  discovery, exact final receipt and original normal lifecycle. Reconciled
  with earlier actual turns42–54, console repair and current three-phase
  browser plus matched current live evidence below. Task/main closure
  only when user explicitly directs it.

## Cross-cutting boundaries

No external API or providers. No raw diagnostics in Git/Spaces, no hosted
CI. No global file-size limit and no implicit whole-history model context.
No cache of live authority or blind replay of unknown mutations; waits for
actual file/command contention use existing common backoff. Keep
generation, original/candidate source, role/attempt and final output hashes
distinct; every stage must independently prove its exact claimed scope.

### Current bounded progress (2026-12-28)

The canonical raw record index and compact section catalogue tests are
green. The maintained reviewer link now supports a version-2 catalogue
when the original bridge supplies each named frozen source before its
request header. It owns separate exact original/readback pagers until
the active review is retired. The worker's explicit `review-page` command
publishes a bounded read command to that original role and waits for its
single digest-bound reply with the common backoff. No GM applier route.
Actual maintained-link fixtures exercised late ordinal + continuation,
foreign section cursor refusal, stale prior attempt even with identical
bytes, changed selected source, and explicit refusal of a verdict which
did not read required evidence. A controlled verdict racing the page
poll initially exposed a coverage hole; the check now runs under the
same final verdict-consumption gate, not from a stale outer hint.
All 39 related Python cases pass. These are actual local relay link
functions and worker CLI with a fixture-supplied bridge source, not yet
production client-to-bridge streamed source or actual game cursor
qualification. The indexed source digest and record metadata are
retained as DATA only for that review; no per-page full-history parse.

The production C# Linux FIFO/bridge streaming boundary now admits a
closed v2 history catalogue and copies exact declared raw sources in
bounded 64 KiB chunks, preserving buffered bytes for following
frames. No total history transfer byte cap is imposed. The bridge
publishes each source atomically with exact digest/length before the
role header; it starts the original peer-loss watcher only after all
declared bytes arrive. Missing/truncated/changed sources cannot expose
a partially admitted review, and the old v1 route retains its exact
one-use cancellation/reply-loss contract.

C# link RED: missing source callback previously published a role
header (3 PASS/1 FAIL). GREEN 6/6 link cases including exact streamed
digest, next buffered frame, header-last and mismatch refusal.
The shipped production native bridge/client-channel fixture now
actually streams original/candidate history, a separate maintained
worker reads late ordinal + next and required candidate ordinal, and
the original role returns exact raw verdict once without GM writes.
The actual peer-loss control also cuts a partially streamed history
before header publication. Official focused link/native/reply-loss
categories 8/8, no skip/duplicates/timeouts, complete owned-tree
cleanup, 59.066 s; build 132.20 s, 99 warnings/0 errors. This is the
native client-to-bridge-to-role data path using controlled receipt
records, not a normal accepted game cursor path yet. Next join the
compact packet to the genuine authenticated game history capture and
validate paged citations against the actual records served.

The ordinary runtime's persisted reviewer setting now selects a compact
packet (v2 when at least one genuinely present detached history source
exists). The isolated pilot remains inline v1. The ordinary publisher
records exact original/candidate history counts from its validated history
and receipt append, preserves presence and physical byte hash in the
inventory, and omits full history text from the model envelope. Each
present source has an independent required last ordinal when nonempty.
The original bridge streams those immutable captured bytes, and the
transport requires a positive history-coverage marker from that exchange
before accepting its result. The relay's final verdict-consumption gate
also checks every cited optional history ordinal was actually served.
The client checks exact cited JSON values using one forward native scan
per cited source, retaining only selected records. Whole-array and root
history citations, leading-zero or out-of-range ordinals, foreign values,
and unserved optional citations do not provide valid evidence. Ordinary
reviewed-document inventory still includes the detached section IDs.
This removes full history from the model packet but does not remove the
existing canonical publication/validation allocation costs, nor limit
total save size. Actual normal game, distinct GM cursor and representative
large native history qualification remain outstanding.

The compact ordinary reviewer block is saved at f44b6cfa: focused
packet/contract/transport/link 69/69, native exchange and partial/lost
reply 2/2, actual publisher slice 3/3 with exact compiled source pin,
and maintained Python reviewer/pager 40/40. This is not a live full
game cursor result.

For the GM route, a read-only dedicated helper now projects only the
current authenticated Mortal history presence and exact byte hash from
the signed manifest. The coordinate is not selected history bytes and
does not grant canonical read/write authority. Missing signed presence
is unavailable, never invented absence. An explicit active GM relay
`gm-page` command lazily opens the fixed original snapshot coordinate
under the existing common sharing wait, verifies its physical digest and
indexes its raw records. It uses a short borrowed shared descriptor for
each page as well; no file descriptor, shared lock or canonical lease
remains across model deliberation. The GM mailbox is separate from the
reviewer and mutation response routes. The original answer, closure or
repair retires the page role; an answer winning during source bind cannot
publish a late page. A fresh repair must bind fresh cursors.

The current focused native metadata tests prove present and signed
absent original history without selecting its bytes, including original
helper scope read. Two initial RED tests identified the missing metadata;
a subsequent fixture-only failure exposed an attempt to read its own
held canonical lock while taking a whole-tree snapshot. It was corrected
to close the test's actual scope before examining filesystem bytes; the
final two cases pass, not a production lock retry. Python role/witness
tests prove exact late reads, continuation/foreign role refusal, wrong
digest, source drift, both initial and later page contention with the
existing one-second start, actual worker mailbox and answer-bind race.
Separate synthetic prior-history generation and explicit copy into a
newly owned live seed are test DATA only. The actual browser/relay
multi-turn and long-history exercise remains outstanding.

### First actual joint long-history browser exercise (c96ae46e, 2026-12-28)

The fresh offscreen dual-due fixture explicitly installed 2,000 synthetic
prior receipts (13,193,964 raw UTF-8 bytes, source SHA-256
96f7c40d346196faffb18389aab99b37858f459a224c9497fda779aca63e1395).
Actual Firefox confirmed the enabled reviewer setting and submitted one
genuine action for turn 42. The original maintained GM helper/relay
catalogue returned that exact digest, size and count. The GM opened exact
historical turn/session/request at ordinal 1994, received four records,
then original opaque next returned 1998–1999 and no further cursor.
No history-shaped model request contained the full file. The GM used
the current signed clock and current objects, not historical no-change
reports, to select 13 writes and four private autonomous events. The
original real GM response executed once (exit 0, child exited and I/O
drained, daemon turn completed).

The independent original reviewer role received the compact packet
(digest 78cc5429b02dd475aad62c0098c5d7581bb9ad632d4a15a234d654f8dc2de1de),
actually read mandatory original record 1999 and readback record 2000,
then independently opened original ordinal 1994 and continued to 1999.
It reviewed 23 document/section IDs and produced a PASS with six findings.
All nine declared canonical effects, exact current receipt and report,
clock 1921→1926 and unchanged player location were checked. The raw
verdict was sent once and the original relay recorded its receipt.
The candidate full canonical history was approximately 33 MiB because
the existing client writer escapes the prior Cyrillic text.

**The whole live phase is not PASS.** The client subsequently wrote one
new story row but did not return a fresh cooperative player prompt
within the existing overall test work deadline. The fixture reported
`TimeoutError: fresh cooperative player prompt`, accepted turns 0,
one submitted action, 670.578 s wall; client/daemon settlement was
unconfirmed so no blind shutdown or second action was sent. Native
guardian reported ECHILD, driver exit 1, no emergency signal, no
guardian deadline/failures. Browser sidecar was stopped by fixture
cleanup before the accepted narrative/control check. No p02 continuation
is authorized from this failed fixture; no replay of the existing action.

The physical client lease trace shows 219 completed SessionMutation
leases (43.798 s held, max 23.748), 1,171 publication-read quiescence
leases (3.966 s held, max 0.888), and 77 session-finalization leases
(0.034 s held). Prior short-history clean browser phase at ce3d9344
had 259/1,398/33 corresponding leases and 606.135 s total (including
one GM repair); clean p02 had 221/1,232/38 and 408.833 s. The long
run did not demonstrate a new unresolved physical sharing exception;
there were repeated before-effect contention observations with the
existing progressive wait, and many short original operations. The
counts alone do not identify the dominant operation cost; elapsed time
also includes GM/reviewer work and the original role waits. Do not
attribute the entire difference to the page transport or pretend that
raising a fixture deadline proves performance improved.

Next: profile the actual long-history finalization path with the
existing timing/data reuse machinery and distinguish precise source
capture/hash work from original role waits and repeated admission.
Retain the explicit original-source identity, current integrity checks,
and once-only effects. Re-run from a fresh seed, then a second genuine
same-save turn only after verified normal closure. Preserve separate
proof of actual two-role paging and of gameplay acceptance/normal
control. The current branch remains open; raw diagnostics stay local.

### Focused storage DATA optimization after first live timeout

Observed exact raw prior history was 13.19 MB while the same prior rows
in the appended canonical history became approximately 33 MB because
the whole old tree is reserialized (escaped Cyrillic). The ordinary
publisher also validates the same private prior DATA at preparation
and again when creating the receipt. This is an avoidable source
amplification, not proof of the overall delay's sole cause.

Plan: pass one operation-owned prepared original-history DATA value
from the existing ordinary publication source to receipt construction.
Strictly validate every original receipt exactly once, retaining its
exact source token/tuple index and record count; preserve original
JSON text around the entries-array closing token (one bounded native
scan to find the exact insertion point). Compose the new canonical
receipt with the unchanged declaration/receipt fingerprint algorithms,
and append only that receipt text to the exact prior representation.
Do not parse/serialize every old receipt a second time. The existing
generic deterministic builder remains unchanged in meaning for other
owners. Old source bytes and final candidate remain separately
authenticated by the existing exact readback and fresh closing fences.
The prepared DATA is neither a global cache nor operation, publication
or replay authority; it lives only in the single owned ordinary
publisher, is read-only, and fresh final current bytes remain mandatory.
Tests: non-ASCII prior exact text and whitespace/ordering, byte-bound
native append/count and receipt fingerprints; duplicate, malformed and
changed original still rejected, no mutating caller objects and no
relaxation of joint or ordinary source guards.

The narrow implementation retains authenticated ordinary original text
and validated source-index DATA, not a fresh authority cache. Controlled
receipt-leaf comparison on the same 2,000-row 13,193,964-byte synthetic
prior input, actual .NET client routines, one warmed measurement each:
previous generic double-validation/whole-canonical-serialization path
3.912 s, 1,417,275,736 thread-allocated bytes, output 34,315,295 bytes;
prepared original append 0.478 s, 624,098,888 allocated bytes, output
13,195,296 bytes. Exact native JSON deep equality across the old and new
outputs, including the original receipts and new receipt, was checked.
These are leaf timings/allocations, not total game elapsed or peak
memory. The original string encoding is preserved and the original
fingerprint rules are unchanged. Actual coordinated file publication
still writes its full guarded output; no claim of an in-place disk
mutation. Official receipt/packet selected tests 32/32 including exact
prior non-ASCII text preservation, BOM/absence/empty, malformed and
changed/duplicate source refusal; integration and real re-run remain
separate.

Official integration recheck 55/55: actual ordinary publication 18,
ordinary acceptance/repair/rollback and browser presentation gate 33,
actual detached slice 4 (including a genuine signed non-ASCII prior
history with exact old-text prefix/suffix preserved in the canonical
append and compact source counts 1→2). All three descriptors completed
with no duplicates, skipped cases or timeout; runner wall 335.144 s and
owned-tree cleanup complete. Compiled PDB source checks match the actual
changed receipt service and slice test. This qualifies the narrow
storage change against those paths; actual long-history game replay and
whole task acceptance remain open.

### Optimized actual long-history game: console PASS; browser settlement still open

Runtime d36ab6e7f5f07bb268094519f316a102968ffed1, tree
871ac5ced161c62125fc6372d0d102f8b5deb66a. Fresh seeded Mortal world,
2,000 prior records, 13,193,964 bytes (SHA256
96f7c40d346196faffb18389aab99b37858f459a224c9497fda779aca63e1395).
Actual console turn 42 enabled reviewer through the game setting. GM
used the real relay catalogue and paged the tail (1994–1997, then
1998–1999), authored 13 object writes and four due offscreen events.
The independent reviewer returned PASS over 23 detached documents,
nine exact effects and actual source pages 1999 and 2000 (packet
745cba7c55b31b7cd2fa0cd1323675d2f71c04689096fb2ee47e5d4b0714142a).
One genuine action, one accepted turn, fresh player prompt and normal
client/bridge/daemon/guardian shutdown; elapsed 239.196 seconds.
The original receipt source became 2,001 records / 13,206,984 bytes,
SHA256 ae5d2fc79aae9615134f06bf4f81fc409a55a208e27dd97460e2ea62264144b9.
Old content was preserved without the prior whole-text expansion.

The subsequent actual Firefox turn 43 used the same save and a new
bridge owner. The previous GM cursor was rejected as invalid; the new
catalogue authenticated exactly the previous accepted history and
ordinal 2000. The GM authored six writes with no additional due events,
executed once with exit zero. A separate independent reviewer returned
PASS on 23 documents, including actual original 2000 and readback
2000–2001 (packet
aa5ab34f2bddbb051ef96a81e582f1f825cc51f960a43f2170a2dc6abd84f837).
The old receipt was unchanged, clock advanced 1926→1931, no duplicate
effects. Candidate history 13,208,978 bytes, story row appended. However
the strict driver again failed at fresh cooperative player prompt:
669.086 seconds; accepted count for this phase zero, final settlement
and normal owner shutdown not proven. Guardian reaped driver exit 1,
no emergency or deadline flag. Do not replay this possibly applied
action or count it as a second accepted turn. The optimized storage
path qualifies one actual console turn; browser terminal settlement
remains a separate defect to diagnose with phase-level measurement,
not an assertion of a contention race or a reason to relax acceptance.
No hosted execution or raw diagnostics publication.

#### Browser finalization diagnostic experiment (not a timeout fix)

Both real long-history browser attempts ended after a story row appeared,
without an accepted browser receipt or fresh player control. The second
had an independently accepted reviewer verdict and preserved the previous
receipt exactly. Its canonical lease trace continued after terminal
handoff, but summed hold times do not identify wall-clock latency.
Instrument the existing owned DEBUG browser-admission collector with
finite milestones between story publication and original terminal cleanup:
mortal progression, life/ascension, QTE, return protection, autosave,
incarnation, backup cleanup, accepted terminal artifact cleanup, receipt
and recovery classification. These markers have no production effect,
do not close an acceptance window, and do not grant new authority. No
new cache or retry behavior. Distinguish the warm path from actual late
terminal handoff; a missing marker is not proof that an effect happened.
A separate fixture-only native guardian profile route permits a protective
observation budget of at most 1,020 seconds, preserving the ordinary
750-second route and all original cleanup and acceptance checks. Use
it only for a fresh disposable, measured diagnostic run with the original
relay and reviewer; do not present a longer fixture budget as a gameplay
fix or latency proof. The game/provider budget itself stays unchanged.

Preflight evidence: deterministic new marker test first failed for absent
markers on the original collector. An adjacent preexisting reflection
control then exposed stale arity (four parameters instead of the current
six); corrected test invocation passes explicit null for the optional
batch/observation inputs, preserving the original IO-fault assertions.
All 14 collector unit cases passed, zero skips; Debug build zero errors.
Native guardian control: old binary rejected the new route; new binary
accepted 1,000,000 ms, with normal ECHILD, driver exit zero, no emergency
or deadline; ordinary route refused 1,000,000 and accepted 750,000;
profile refused 1,020,001. These are instrumentation preflight checks,
not an accepted in-game browser turn.

The official collector category then selected 16 cases. First 15/16:
the Meta integration control had an obsolete stack-name assertion.
Both captured original exceptions had identical object identity and their
actual first failing physical frame was
ReadOrdinaryFileProjectionUncachedAsync (the existing shared reader),
not the old snapshot dispatch wrapper. Test-only assertion correction;
all earlier read order/input/issue/exception checks unchanged. The
official rerun passed 16/16, zero skipped/duplicate/timeout, two complete
descriptors, 36.757 seconds runner wall, owned cleanup complete.
The diagnostic browser runtime was prepared from e03d7f35, before this
test-only checkpoint. Its first launch was refused in preflight for a
trailing newline in the action file, before any game process or action
queue was started; guardian ECHILD with driver exit 1. Removed the lone
control byte, preserved refusal evidence and started the actual fresh
phase once. This is not a replay of an accepted or uncertain action.

#### Actual diagnostic Firefox turn 42: complete acceptance, measured bottlenecks

Fresh seeded game with the original 2,000-record / 13,193,964-byte
source and exact runtime e03d7f35. Original request
2d1a4b6cefd24d2a92a9d5492efda0e4, session
seeded_live_mortal_b4f834cde8114dbbbf9eef1e1b4046ea. Firefox actually
enabled reviewer (false→true), submitted exactly one player action.
GM real catalogue/open/next returned ordinals 1994–1999, authored
13 writes / four hidden due events. Relay execution exit zero, child
exited and IO drained. The independent role returned PASS with all
23 exact document IDs, ten findings, nine effects and source ordinals
1999/2000 plus unchanged original 1999 in readback. Packet SHA256
a9f1bff3535ff66d9b1e43fa7b5840f7eb54ae2a1396b0ba549362bf5258302f,
verdict SHA256 dff79d2cc4f840124fc6f6965b3959c0885151656945aee3f64be5453e6b0b5b,
received once. Strict result Success=true; one genuine action, one
accepted turn, actual browser fresh composer/narrative, one shutdown,
client/bridge/daemon exit 0, terminal EOF/restoration, RPC 0/EOF,
guardian ECHILD and driver exit 0 with no failure/emergency/deadline.
Typed original count 2,000→2,001, final source SHA256
a1e7f3a53fde7c7fb4bc098d79603faf50f514e92ebb0f32596d7d870129b569,
receipt sha256:e337fcae8c6705042ea2cf0a99b87243e127c7313db8c9ed945861f781d2b6e9.
Ordinary protective fixture budget would have cut this slow run; the
diagnostic-only elapsed 745.856 s is not a performance fix or qualification
under the original 720 s fixture. Production game timeout unchanged.

Exact client DEBUG collector completed, one accepted window from
terminal-wait-returned to accepted receipt 400.648 s, closed 401.854 s,
zero dropped stages/rows/windows, accounting/diagnostic/export errors or
active frames. Physical acquisitions 1,510, contention one. Markers:
processing owner 0.275 s; story published 262.123; progression +2.448,
life +0.511, ascension +0.201, protection +0.002, QTE +0.422, autosave
+23.530, incarnation +0.573; backup cleanup 91.201; terminal artifact
cleanup 19.014; receipt +0.625 and final classification +1.186 s.
Stage aggregate self wall work in that window: authority/rollback proof
81.059 s, snapshot hash 78.746 s, physical inventory walk 56.027 s;
3,281 snapshot-hash stage invocations, 321,538 member hashes, repeated
observed hash input 52,454,872,665 bytes across the same signed snapshot
set (not unique bytes or overall latency). Read-only RealmSegregation
and ClientOwnedControlFiles had 45.796/26.493 s aggregate self;
existing reserved Meta/CrossReferences much smaller (.742/.456 s).
Completed helper profiles had already hashed ~16 GB of repeated inputs.
Earlier matched physical trace also showed browser client 1,167
PublicationReadQuiescence open→grant intervals totaling 109.554 s vs
console client 322 / 2.577 s; intervals are not a matched whole-game
speed comparison. No evidence of a new sharing crash.

Next: remove avoidable repeated physical work using existing same-owner,
same-lease read/proof scopes and bounded cleanup batches. Preserve current
tuple/generation checks, actual target-by-target identity, fresh opening
and closing proofs, refusal on drift, cancellation, no replay of an
uncertain effect. Do not reuse authority across leases, suppress IO
failures or change ordinary game acceptance/timeout. Validate expensive
groups independently, then repeat actual console and browser in a fresh
long-history world with separate reviewer. Raw captures remain private.

#### First causal optimization: RealmSegregation browser original

The existing ordinary GameState DATA adapter deliberately fell back for
browser originals; the Realm phase consequently reacquired the full
canonical proof repeatedly. The existing World source reservation for
CrossReferences/MetaMisc already has actual original-owner admission,
exclusive read lifetime, original body, fresh full end proof, both-root
publication debt check and closing-owner check. Extend that same closed
selection to RealmSegregation only when its usual control DATA reuse is
enabled and the original-only Guardian completion fallback is not
active. The ordinary control adapter stays the outer owner/statistics;
unsupported/disabled/nonbrowser routes retain the original body. No
cached authority or verdict, no cross-lease reuse, no relaxed hashes.
Causal real browser fixture before source: unchanged and actual forbidden
Mortal guardian mutation, automatic 20/28 proofs versus independently
manually reserved five/five, same ordered issues/read paths and exact
tree in both arms; only cost oracle failed. After source, automatic
five/five, manual five/five, 19/27 recorded reads respectively; forbidden
mutation remained specifically realm_segregation_violation. Official
three actual browser phase descriptors (Realm, CrossRefs, Meta) 6/6,
zero skip/duplicate/timeout, owned cleanup complete, 36.060 s runner wall.
This is proof-count improvement for the isolated genuine phases, not a
live-game elapsed estimate or a broader authority exemption.

#### Second causal optimization: ordinary ClientOwnedControlFiles browser original

With no special accepted-story or joint proof argument, use the same
actual read-only original browser reservation for the existing
ClientOwnedControlFiles body. Preserve the original outer control DATA
adapter, the explicit disabled switch, Guardian completion and
accepted-story/joint consumers' prior routes, and exact fresh proof/debt
and owner checks. Ineligible operations do not reserve this extra phase.
Real browser fixture RED two semantic-equivalent cases (ordinary and
unauthorized GM story creation): automatic 172 physical verifications
versus independent manual five, identical ordered issues, read paths,
canonical tree; only final work oracle failed. GREEN automatic five /
manual five in both, six observed source reads; unauthorized story was
still specifically rejected. Explicit disabled-route controls restored
20 (Realm) and 172 (ClientOwned) proofs versus enabled five each,
preserving ordered findings and actual source reads. Four official actual
browser phase descriptors 10/10, zero duplicate/skip/timeout, cleanup
complete, runner wall 41.137 s. The earlier ordinary control DATA
regression after Realm was 17/17, no skips/duplicates or timeout (29.799 s).
No live elapsed claim yet.

Next bottleneck is genuine original signed rollback cleanup. Actual
isolated original browser restored-terminal fixture reproduced six
separate trusted-local intent publications for six signed backup members,
after identical current bytes and snapshot contents, all exact backups
removed and restored receipt finalized. Only the causal group-work
oracle failed; this proves that the existing cleanup already deletes
the correct members but does so with individual expensive journals.
Investigate a bounded batch through the already existing trusted-local
multi-member publication, preserving the exact owner, original signed
member set and fresh byte before images. A batching eligibility bound
must not reject a large save or change the ordinary fallback.

#### Original rollback cleanup: one bounded group, strict shared retry policy

After the actual six-members/six-intents causal RED, restrict the
optional group to the exact original browser rollback map, active same
owner and caller-owned cleanup lease. Choose a bounded inline subset
(maximum 64 MiB/256 members only for optimization); ineligible or larger
members continue through the existing per-file writer. No save file is
rejected for this selection. The existing publisher receives freshly
read before images checked against the original private signed cleanup
inventory, and existing fresh owner and namespace checks before the
group. Completed members alone are skipped by the old individual loop.
A group failure is not a trigger for individual replay; uncertainty and
session replacement retain their established propagation.

Second causal safety RED: the old per-member route never reached the
second member of one intent. Initial grouping did reach it, but the old
shared classifier retried an injected permanent generic IOException
20 times after verified rollback (legacy finite compatibility, not
unknown outcome). The new group opts into the same shared classifier's
strict setting: exact constructor-tagged sharing still waits on the
existing rising schedule after independently confirmed rollback;
unclassified body/permission failure receives no legacy retry.
Established older callers keep their existing compatibility behavior
until separately qualified. No new retry loop or authority cache.

Actual original browser cleanup GREEN: six signed backup members in
one intent, same exact current/snapshot bytes, all original backup
members absent and genuine restored terminal receipt. Second-member
permanent failure reached once with one intent; every original before
image restored, no active journal, unchanged original pending phase,
no individual replay. Official cleanup plus browser player input and
completed-original recovery categories 20/20, zero duplicate/skip/
timeout, three descriptors complete, owned cleanup complete, 42.819 s.
Final ordinary control DATA regression 17/17, complete and no duplicate/
skip/timeout. These qualify the bounded changes, not whole-game latency.
A further real oversize-member (>64 MiB valid data) fallback fixture
has been authored but is not yet compiled/executed in this checkpoint;
its purpose is explicitly to prove the batching selection does not reject
a larger original file. Fresh living-world browser replay remains next.

#### Causal original-evidence sharing and completion checks

The follow-up uncovered actual constructor sharing failures in three
existing raw browser proof readers (rollback stream, signed snapshot
hash, raw bytes). Six Linux controls first failed: on an occupied
original the three readers immediately threw rather than waiting; after
same-name replacement they also threw the original sharing error
instead of refusing the replacement. No game/command effect was
replayed. A single common raw proof open helper now uses the existing
ordinary contention wait and exact original identity, only retrying
the actual sharing-tagged constructor. Preserve the original special
pending/manifest before-admission typed tuple-reselection routes.
Before-send cancellation/progress and the actual held lease/owner
checks are forwarded; the original reader body and validation errors
are never retried. Other direct original history proof reading uses
the same helper. The existing path and signed hash checks remain.

GREEN first 31/31 unit tests including all six actual occupied original
controls, unchanged release and replacement refusal. Additional
completion causal RED: the real accepted-history physical stream
waited for its occupied original, then the verification callback
renamed that opened member and installed the same bytes at its name;
the old helper returned the callback's true result. Now the waited
open retains a final exact original identity/owner completion check
after the actual byte/hash/history body, before returning its result.
Normal no-wait reader body remains unchanged; no retry after a read
or proof has executed. Final direct unit scope 32/32, zero skips,
including the reached same-byte replacement during verification and
ordinary contention/strict rollback classifier controls, 106 s.
The older reflection control was updated to the current actual
five-argument byte-reader signature; its original length/fault rules
are unchanged.

A genuine separate Linux process holding an original signed snapshot
during the actual browser Realm validation, and the >64 MiB rollback
member fallback, are additional integration fixtures pending their
current owning build/run. The latest verified unit/earlier integration
results do not claim those unexecuted controls. Fresh actual normal-
budget round trip on the optimized browser version remains open.

#### Integration qualification of the original-evidence and cleanup controls

The planned official selection was 42 cases across eight descriptors.
First run completed 26 PASS and stopped on two test-only failures:
the held-proof scope fixture invoked the private four-argument method
with its historic three arguments. No product proof was reached in
those two failed fixtures. Updated only the invocation to supply the
explicit null optional wait context; original assertions unchanged.
The remaining four-descriptor run (including those two) passed 16/16.
Together all 42 distinct selected cases have a current PASS; the first
report remains a FAIL, not retroactively rewritten. Both runners had
complete owned-tree cleanup; no skip, duplicate or timeout. Integration
rebuild after the test correction: zero errors, 79.32 s. Final runner
57.428 s (15-minute category budget).

Actual independent-process signed snapshot hold during Realm
validation passed (8.794 s including a five-second hold); exact original
read completed after release. The existing valid >64 MiB rollback
member remained on the original writer and passed (23.991 s). The
cleanup grouping and late-cut rollback controls also passed. The
current streaming and held-proof budget checks retained their exact
assertions. These are focused integration and unit results, not yet a
fresh ordinary-budget live Firefox turn.

Evidence runs:
20261227-220155-946-97-684eae8165e74d21855dc7417f37087c-categories
(first run, 26 PASS/2 fixture failures);
20261227-220651-426-134-a0e41d670e7849d7b82f49811c3e27f8-categories
(16 PASS). Raw diagnostics remain local.

#### Ordinary-budget matched Firefox live turn 42, 2026-12-28

Exact published runtime/source checkpoint 1007f893791839902d61a1b759a6d90ba992209d.
Ordinary browser fixture (720s total/660s work; no enlarged production or
test deadlines), real Linux native-lineage FIFO relay and Firefox UI.
Same 2,000-row synthetic prior canonical history as the diagnostic run,
13,193,964 bytes, SHA256 96f7c40d346196faffb18389aab99b37858f459a224c9497fda779aca63e1395.
Actual UI choice false→true and one submitted wait action; live GM inspected
catalog, opened 1994 and followed fresh cursor through ordinal1999, then
authored 13 writes / four offscreen events for the exact current request
34bf20a30795496a88bae7d506a4e309 (session
seeded_live_mortal_b5810aa3f89147ae9ee9dc6ac3e309f9, turn42). Exactly
one relay execution, exit0, child exited and IO drained.

Independent detached reviewer PASS, 23/23 document/section IDs, actual
required original ordinal1999, readback2000 and exact preserved prior row,
10 findings. Packet digest
6aa69abaa5d03411af67bf51df7d7995e785c1f18cb23b90a80c2cb45a6873cb,
verdict SHA256 a36c9f09172c0d6d3a7404605716cf3c79958410811212469345ba75db925df1,
published once and matching review received. All nine canonical effects:
captain progress, courier movement via existing route, forest spore threat,
and faction agenda/project. No fabricated player discovery, item change,
duplicate historical effect or new road completion. Player unchanged
in chambers; 1921→1926 (five minutes).

Strict driver SUCCESS: 472.798s, one genuine action, one accepted game
turn and one story row. Typed receipt valid 2000→2001, history after
1a1ac8cc877e39df2f04368ffe9c8c276ad2f517a2124e4f3be02ab87054946f,
receipt fingerprint sha256:ab39b01b8f7dad3d300ee472f815b0ad944ceb771d34b81c5ab46e8223038290.
Real Firefox fresh player control, web host/sidecar exit0, client/bridge/
daemon exit0 EOF/termios, RPC exit0 EOF, one shutdown, native guardian
ECHILD driver0 / no deadline, failures or emergency signals. Result
SHA256 9887efb4422a055b5808d3e7acb5bcddf4b2770d60d70a4dc2cd94289bbfbf8b.
Raw evidence remains local. Same-session continuation and fresh cold
restoration remain to be verified.

Matched profile (complete, zero dropped/accounting/diagnostic errors):
terminal acceptance 249.694s, close251.080s vs prior diagnostic
400.648/401.854s; rollback backup cleanup 3.065 vs91.201s.
1981 full hash stages, 194138 member hashes / 31,671,164,203 repeated
bytes vs prior 3281 stages, 321538 hashes / 52,454,872,665 bytes.
RealmSegregation and ClientOwnedControlFiles each 980 member hashes
(vs 83496 and 46256 respectively), with fresh original proof still
checked. Full elapsed comparison 472.798 vs745.856s includes model
latency and different diagnostic budgets; only phase/mechanical counts
are strictly comparable. Nineteen measured acquisition contentions
resolved; no dropped or unfinished profile. Ordinary second browser
turn is in progress, not claimed accepted.

#### Second actual browser turn and independent archive restoration

Same exact 1007f893 runtime, same retained session/generation, fresh
process and native FIFO owner, ordinary previous-phase evidence joins.
Firefox persisted the explicit reviewer choice true→true and submitted
one additional five-minute wait (turn43, request
c90411d343d149deb5d766ac43a468af). Real GM catalogue 2001 / prior hash
1a1ac8cc877e39df2f04368ffe9c8c276ad2f517a2124e4f3be02ab87054946f,
the old opaque cursor was refused as invalid_cursor, new exact turn42
anchor returned the entire previous receipt equal to the p01 readback.
GM wrote six current outputs once; actual relay exit0, child and IO
closed. No additional cycles due.

Independent second packet PASS, 23 IDs; mandatory original ordinal2000,
readback2001 and additional readback2000 all genuinely served. Complete
turn42 receipt exactly equal original/readback; no new events or effects.
Clock1926→1931; six other canonical document pairs identical, captain,
courier, spores and faction project consequences retained. Packet
2ed2d6f9273331e79dfa28042d7a80facfcdfece9f6b090cfa961c1b5940af6f,
verdict 7c94cdcf45dbebc178f5f20fa6981c393cbbdf954f87f76e4c62d7b2bf172313,
five findings, receipt digest confirmed after one publication.

Second strict driver SUCCESS 461.778s, one genuine action, one accepted
turn, story before exactly prior story after, final story SHA256
f1fa379b34daf0093a93cf2c25280c97c5fbd72023d9d501a1410497fc0a8772,
typed history 2001→2002, SHA256
fdf832af544f3acb23d3542fc89b90ee11f027af47c3cf7584da05b965301ffa,
fingerprint sha256:1aefaed2c37e9057294839c889927d9f7e80a4b37afeda38ff81dae411450325.
Browser fresh player control, all three terminals exit0 EOF/termios,
one shutdown and guardian ECHILD driver0 no failure/deadline/emergency.
Complete profile accepted251.239s/closed252.667s; backup cleanup2.619s,
1923 hash stages /201915 member hashes /30,802,239,015 repeated bytes,
14 contentions, no unfinished or error counters. Strict result SHA256
32dc0daefedb714d85a87ce5a9832fd05b37a40309ce45a4ff750629c7333483.

Actual cold menu Load of the sole copy of turn43 autosave, new isolated
root initially containing only identical archive, config and 707 exact
runtime pins; no copied live world or story. Archive SHA256
82ae50d6d519113fe22acce73f116e94a23d62af683adb6a7357c7bede438e23
unchanged. Restored current player prompt with exact story bytes
(1,235 bytes) and all 2,002 history receipts, last fingerprint exact.
Ten world/NPC/faction files matched archived hashes plus one expected
absent NPC inventory file; exact player soul/realm, no new input,
pending snapshots or ready states. The fixture deliberately stopped
after restored prompt (exit143, termios restored), not a normal game
exit claim; both original live game phases had normal exit0. Cold
result SHA256 d4ea12f764f0813c9c6a3bbaaf8f8a61e9680f7bbbe36dbdf67be8f2050f0cf6;
derived cold fixture SHA256 cf681fbf290698413d9e656ac3080b9c9c2ea6c2c17635795727847b83a119d6.
Raw evidence remains local. Next explicit actual browser disable/no
review dispatch control; no whole-project/Windows/1GiB full game claim.

#### Live explicit browser OFF in third same-save turn

The same pinned 1007f893 product/runtime and ordinary driver started a
third independent phase after prior successful normal shutdown. Actual
Firefox setting true→false, one genuine five-minute wait, turn44,
request 70f61058caf743b9a15cbfc3c66a40fe, same session. GM catalogue
2002, exact prior turn43 receipt from current late anchor matched its
previous readback; stale opaque cursor refused. Six source-local writes,
native relay executed once exit0 / child and I/O closed. Actual clock
1931→1936, no new cycles or events; independent reviewer intentionally
disabled, zero review request directories for the entire phase, no
review verdict/receipt claimed. Strict game acceptance remained active.

Strict SUCCESS 353.596s, one genuine action, one accepted game turn,
actual Firefox regained fresh control; all terminal exit0/EOF/termios,
one normal shutdown, RPC0 EOF and guardian ECHILD driver0, no failures,
deadline or emergency. History 2002→2003 after SHA256
9c8f62e54dcd83e26af52c869fa709ea2928de53b334958943aa154d037072b9,
receipt sha256:4ce6b25f31fcaaff47827f777d97828c9bbbb1545cf42b7bfd2ac860ef68dc45,
story after SHA256 6da848bb96cefeaa41a4a5b65156d6226bc588d5866ddb8c17ccdd07e167c591.
Typed previous story/history fingerprints remained exact. Result SHA256
7db1480cfdd7809196a66d53e62b334091b3e4974f4a6081698f31636433875b.
Complete profile accepted157.909/closed160.252s, backup cleanup2.521s,
1907 hash stages/200235 member hashes/30,539,916,573 repeated bytes,
2 contentions, all error/unfinished counters zero. This OFF phase is a
positive setting/ordinary-game control, not an independent review pass
or a matched ON/OFF latency experiment. All three live phases remained
inside their original ordinary budgets. No change to production timer.

The remaining observed cursor gap is large individual canonical
receipts: a valid record over its page budget was refused, and one
over the former 1 MiB parser threshold prevented even catalog binding.
Proceed to bounded exact readable continuation fragments with
per-fragment verification and complete-record review coverage. This
does not justify a global save size restriction.

#### Oversized canonical receipt continuations (source and test proof)

Causal RED: the former pager refused a valid canonical record larger
than one page and refused catalogue binding beyond the legacy 1 MiB
per-record threshold. Three exact direct controls reached
record_too_large; a separate actual GM mailbox control failed as
refused without executing a turn. Added readable canonical receipt
fragments (legacy JSONL behavior unchanged). Normal complete-record
page shape, 80-hex cursor, exact selected source byte checks and
closed source/role/attempt/section ownership unchanged.

Only an oversized canonical record gets an extra attempt-local index
of exact UTF-8 byte offsets, sizes and SHA256 digests. No decoded
record/chunk content, game authority or verdict is cached. Binding
still validates the complete single record and does not impose a
canonical receipt byte cap; allocation remains proportional to the
largest individual record rather than the whole source. A fragment
frame has empty records plus fragment.text, ordinal, index, count,
offset, byteCount, totalBytes, recordSHA256, chunkSHA256. Continuation
inside a record has a distinct 96-hex authenticated token; final
fragment moves to the next normal record. Selected bytes must
match their indexed exact digest. UTF-8 boundaries and actual string
escaping keep each frame within its byte budget; exact offsets allow
reconstruction without added delimiters. A plain Russian large-record
packing RED (16,611 bytes in a 32,768 budget) was corrected by exact
escape-byte accounting; now the ordinary non-final fragment fills
nearly the entire frame. No extra physical read or digest on normal
selected rows. The existing per-attempt source owner/close invalidates
both token shapes.

Actual review link RED: all fragments were served but the prior
records-only coverage never marked the required ordinal as reviewed.
Count only distinct actually published fragments with matching
record/index in the current owner. Repeating the first fragment or
citing an incomplete record cannot complete a required/cited ordinal.
All complete fragments permit the same original verdict gate. A
verdict cannot grant GM write authority. User-facing GM and reviewer
instructions now explicitly explain readable continuation and complete
coverage. No content assertion from partial or unavailable data.

GREEN real repo Python unittest discovery: 55/55 (7.986s), including
>1 MiB canonical raw record and next ordinary record, actual GM
mailbox read/close (no response execution), actual reviewer-link
partial/duplicate refusal and complete recorded verdict, UTF-8 exact
joining/digests, role/section/attempt token rejection and mutated
fragment refusal. Older JSONL bounds and ordinary exact page tests
continue to pass. C# prompt-only RED 11 PASS/2 FAIL (missing new
fragment.text instructions), not gameplay failures. Product/unit
build zero errors 124.32s, Integration build zero errors 72.07s,
official focused three categories 21/21 PASS, three descriptors,
47.929s; complete cleanup, zero skip/duplicate/timeout. This includes
the actually rendered daemon context and exact reviewer transport.
Official run 20261227-223939-259-570-04a807c99d824d6da6236d114c8afde5-categories.

Retest deterministic virtual canonical 1,085,148,034-byte source /
36,000 rows: independent hash0.758s, bind9.259s, late anchor+next
0.0008s, two reads/60,284 raw bytes, peak RSS35,072 KiB.
No prior history reads on lookup and no materialized whole history
cache; virtual source-only capacity is not full physical game or
single 1 GiB receipt qualification. Separate fresh historical
fixture contains 2,000 entries including a valid 58,798-byte last
receipt (2 exact cursor fragments), full source13,246,164 B
SHA256 724ae165dfd5c48c16ecc8203635c71409decac0f392f86f93e58020dbeeff52.
The previous 1,999 synthetic entries are preserved exactly.
Fragment raw SHA256 e027e9d889715d3c3c31812287a12a7d93bd472599e4933d26898f853dfb72ba.
Actual live GM+independent reviewer with that fresh seed is next;
prior three actual browser turns are the pre-fragment checkpoint,
not claimed as live fragment proof.

#### Actual native FIFO GM and independent reviewer fragment turn

Fresh ordinary-budget Firefox runtime a3fd412846afcbf412ff337d81f8749696bbfb1c,
build manifest SHA256 2212d5f0dd9622da725904f48a55fb41700b08534bc59a26783fd88a952e6feb.
Fixture prior source 2,000 rows/13,246,164 bytes SHA256
724ae165dfd5c48c16ecc8203635c71409decac0f392f86f93e58020dbeeff52;
large final prior receipt 58,798 raw UTF-8 bytes, SHA256
e027e9d889715d3c3c31812287a12a7d93bd472599e4933d26898f853dfb72ba.
Actual Firefox setting false→true, one wait action. Real GM catalogue,
open ordinary ordinal1998, then two actual continuation fragments
ordinal1999, verified chunk digests, exact raw reconstructed record and
prior fingerprint sha256:edb81265bbfff8ef8144fe4e323eb4e9376926c54e6c5a8314be4f9a43077fbe.
Fresh session seeded_live_mortal_b754b396eafc43cb8c7577ea01fd16db,
request 8ac7717101094ccd87abe470abe33ce1 turn42; 13 actual writes/four
offscreen events, relay answer published once, execution exit0 and
child/I/O closed.

Actual separate reviewer read all 23 supplied document/section IDs.
Original and readback ordinal1999 each arrived as two real fragments,
32,250 + 26,548 bytes; concatenated UTF-8 bytes and all chunk/record
hashes matched across both sources. Chunk SHA256
5d27534334a5d70fa3434072d1c366177f31723bb27d08250a6790daa1650ed6 and
ff736958445f9278cd3ba823d1bb5192fdfca3084a82eca368c389cebb653741.
Current required readback ordinal2000 arrived as one actual ordinary
complete record; matches submitted report. Independent PASS, ten
findings, clock1921→1926, unchanged player location/item identity,
captain and courier progress/movement, forest infection/threat and
faction project nine effects, no new public discovery. Packet digest
bc00014829513378dcdbd55c366700520e2e24f45e26a673df480c2943846b7d,
verdict SHA256 a17e2f21db09678260fb208cd303935585ae43b10fd1e0fc15264af0a86eb78e,
published once and exact matching received proof.

Strict actual driver SUCCESS 625.614s, inside ordinary 720s total /
660s work, one genuine player action and one accepted game turn,
typed receipt history 2000→2001, after SHA256
d02336868ac3eb46614da10c52e2c88d472847b77161695603568394fe341a06,
receipt sha256:71817d7d7e1379b686bc40ab8e974483294b47d8ad810031387f1fda1481e16a,
story appended once SHA256 d86f7ae343256551752d315274a977eeab8f746dde8d58b11003d3462d93917f.
Firefox regained fresh control, client/bridge/daemon exit0 EOF and
termios, one shutdown, guardian ECHILD driver0 with no emergency,
failure or deadline; result SHA256
93f10d686a611a8c849e54fe53c3fb36248182567ed7216dda7dac105c5df7cc.
No raw diagnostics published.

Performance attribution: this actual end-to-end run is 625.614s vs
previous472.798s (not an isolated fragment-cost benchmark), with longer
pre-terminal GM operation / status deferral and terminal acceptance
278.829s vs249.694s. Complete zero-error profile, 1205 acquisitions,
0 contention in the client collector, backup cleanup2.985s,
1969 snapshot hash stages /192962 member hashes /
31,583,195,149 repeated bytes, no dropped/unfinished rows. Repeated
integrity proofs, not page transmission, remain the major measured
large-source work. A 1GiB actual whole game is not qualified merely
by the virtual source index result. Continue causal tests of common
lexical read-only validation reservations to reduce repeated full
proof scans, without retaining mutable authority or relaxing closure.

#### Contiguous actor source read reservation: measured causal proof

Latest real fragment profile repeated 1969 complete snapshot hashes for
a 13.25 MB history. The selected closed actor-source validators were
still repeatedly entering the same original proof while reading player,
NPC, skill references and training. The game should not translate a
longer history into repeated expensive validation of an unchanged
original owned by the same lexical source block.

Actual browser-original RED with independent manual reservation:
unchanged actor source and invalid current player/NPC data each
executed exactly the same ordered validation issues and read-path
inventory, with exact retained tree, only the physical-proof oracle
failed (136 vs5). Extended fixture and all skill/training dispatch
produced four causal RED cases, pair124 vs5 and full contiguous
block160 vs5, same completed original evidence and invalid controls.
No artificial timer or model delay measurement. Official extended RED
20261227-225927-198-147-aceac77932ff4b2fa8a4beb058853869-categories,
4/4 expected causal failures, 28.095s.

Reuse the existing browser read-only World source reservation for the
exact closed contiguous selected actor mask, original validator order
unchanged (player, NPC, skill contract, exact skill-reference identity,
training). No new lock family, persisted cache, DATA or processing
authority. Exact actor selection remains under the current live
original and prevalidated manifest, same physical opening and fresh
end/debt/owner closure; isolate existing per-call context caches.
Skill-reference checks replace matching legacy issues, so their
working list retains prior ordered issues and the complete corrected
list publishes only after successful closing. Ordinary, held, draft,
Guardian completion, mutable hook, disabled or unsupported original
paths retain the existing source flow. Source lifetime never extends
beyond this read-only block or across model deliberation.

GREEN four actor causal cases (pair and full, valid/invalid, both arm
orders) all 5/5 subject/manual physical proofs with identical
ordered issues, exact source reads and canonical originals. Mixed
crossrefs/actor/Realm source control: enabled15 vs disabled170
physical proofs, exact issues/reads; mutable hook436 vs436, preserving
original fallback. Official five categories including client-control,
CrossReferences, MetaMisc and Realm: 16/16 PASS, 62.671s, all cleanup
complete, zero skip/duplicate/timeouts. Unit/product build0 errors
129.94s; first integration compiler csc137 (no runtime test); after
releasing compiler server and locally archiving verified old evidence,
standalone Integration rebuild0 errors81.73s.
Result 20261227-230723-623-140-160f6ec754dc49708ef012b2a188b905-categories.
Ordinary Mortal skill reference/ownership/training targeted regression
123/123 PASS, five descriptors, 57.623s, same clean runner conditions,
20261227-230835-409-7-4292d63536124e3a9621dbfd1699fbe4-categories.
This is causal work reduction, not yet a new actual whole-turn speed
measurement or native Windows/Afterlife gameplay qualification.

#### Matched actual actor-source optimization turn

Fresh original product/runtime cec2e30ba1e18edc2d95371bd007be8d1632cfd9,
manifest df65c17a8102de2f936e9afd2a506cebcc67450328ea9c1d3f40afd0187cc2d8.
Same 2,000-record large prior history exact source SHA as the preceding
fragment run. Actual Firefox false→true, one wait, new session
seeded_live_mortal_3df05d57a0404d9ca9894ac5e711f7ac/request
7483d4ea454d4e1eb4477cebfc6bda6a turn42. Real GM reads both exact
prior ordinal1999 fragments, authentic prior fingerprint, 13 writes/
four events current original executed once exit0 with child/I/O
closed. Independent reviewer PASS for 23 actual document/section IDs,
nine findings, original/readback1999 two fragments each (58,798 bytes,
exact same prior SHA), current2000 genuine ordinary readback receipt
equals report. All nine actual canonical effects match, no new public
knowledge, player remains in chambers and clock advances five minutes.
Packet 7578dd377d6dc69ca2ae6c5b44ddaf3fdd93d9bf18e30a19daea6e0e2b4de454,
verdict d6a7a8e3c2ecac54aa6703ae2a588f10930e134a6c4749ffb6702716e8be4bc9,
published once and matching received.

Strict SUCCESS484.095s ordinary budget, 1 genuine action, 1 accepted
turn, typed history2000→2001 SHA256
e46073ceca6b7cf776a5d726a1c3034a15511b61a390d687bba0b22e8bea4e55,
receipt sha256:fde73b2eb830444969187b8bd00d1005baaa83f21bfda67f2ddb4b59d4950f2d,
story one row SHA c249d27485ea905dacdcd4c23fbc41efe8a6b3b542ca06af8a3932b524fb4a0a.
Actual fresh Firefox control, all original terminals exit0 EOF/termios,
one shutdown, guardian ECHILD driver0 no failure/emergency/deadline.
Strict result SHA256
2e86feb348f419850a3547e4c1fa949f084ca03ec54fe0cdcb2a1493b6cda816.

Complete matched client profile: terminal acceptance234.877s/close236.110
vs previous fragment278.829/280.148. Source proof stages1969→1687
(-282); member hashes192962→165326, repeated bytes31,583,195,149→
27,059,852,827 (-4,523,342,322 bytes), actual removed actor phase
proof families at the expected source dispatch, fresh full closure
retained. All diagnostic error/drop/unfinished counters zero,
1138 acquisitions/2 contentions. Backup cleanup3.026s. End-to-end
625.614→484.095s includes different pre-terminal timing and reviewer
wall time, not proof of a pure optimization speedup. Actual repeated
accepted-materialization and unbound original proof stages remain.
No raw diagnostics published. Continue only causal closed read-only
blocks; no broad original-proof bypass.

#### Contiguous accepted-materialization source reservation

After actor block profile, the original read-only accepted completeness
validators for actor, faction, location, item, effect and wound still
performed repeated full physical proofs. Fresh real original fixtures
with an independent manual read reservation both execute the same
exact validator list. Initial test fixture contained an invalid empty
player wound carrier; the proper canonical empty Mortal owner root
corrected that fixture rejection before the causal RED. Actual RED
220 vs5 (normal source) /212 vs5 (retained unconsumed effect+wound
commands), after equality of ordered diagnostics and source reads,
including both specific command-refusal codes and exact canonical
tree. No gameplay effect or command consumption was claimed.
Official causal RED 20261227-232523-606-134-d6f56e1021494e379fcf7de46126dcec-categories,
27.455s, two expected proof-work failures.

Use the existing original browser lexical read-only reservation for
the exact closed contiguous accepted completeness mask, with the
same six original validators in their original order. No new stored
DATA, no persistent authority or verdict cache, no disabled
integrity/rollback checks. Held actual opening, fresh full closing,
no publication debt and original owner-after-close still required.
Ordinary, unsupported, mutable source, explicit disabled and completed
Guardian contexts retain their existing original route. The existing
actor-source block and CrossReferences/MetaMisc/control/Realm scopes
are not widened.

GREEN both causal cases 5/5 subject/manual complete proofs. Mixed
enabled20 vs disabled231 proofs, identical ordered diagnostics and
source reads including real retained command refusal; mutable hook
616 vs616 original fallback. Official 6 categories 20/20 PASS,
83.382s, complete cleanup, zero skip/duplicate/timeout,
run 20261227-233044-493-613-3fa237958d2444dc98394929c473d17c-categories.
Product/unit build0 errors134.78s; standalone Integration0 errors90.87s.
No broad gameplay/spiritual combat/Windows qualification; this is
actual causal bounded source work reduction.

Adjacent ordinary scenario selection surfaced two existing NPC
progression+self-effect failures (66 PASS/2 FAIL, one unrun). Reused
the exact pinned prior runtime/test-support artifacts for cec2e30
and, independently, pre-actor/pre-fragment 1007f893 in isolated
targeted tests; both had the identical two failures. Not an effect
of the new optimization. The test fixture called the entire current
Mortal accepted pipeline but lacked signed original soul, clock,
progression schedule, observed optional-domain absence and matching
original request progression control. Diagnostic improvements exposed
the exact missing coverage and source mismatch; no product authority
or validator was loosened. Targeted test fixture now seeds the actual
canonical Mortal soul/clock and obtains control from the actual
scheduler, captures the existing current Mortal living-world
observation family and uses that exact control in both signed original
and request; all existing other fixture callers retain default
observation behavior. Both original assertions now run including
the reached late-cut and exact rollback: initial two fail outcomes
remain historical evidence. Corrected fixture also 2/2 PASS on the
exact pinned earlier 1007f893 runtime (isolated direct baseline).
Current official targeted3/3 PASS incl wound early refusal
(20261227-234327-500-127-3936ab677f6843a1843d54b2d4d568d9-categories).
Reran entire original adjacent six-category selection: 69/69 PASS,
80.050s, six descriptors, complete cleanup/no skip/duplicate/timeout,
20261227-234445-410-7-41d8cae018614095a17df32b0170b089-categories.
Final test-only integration build0 errors. Raw evidence local.

## Matched live accepted-materialization read block, 2026-12-28

Exact clean remote source `8f03a1f1326b8ac1d6a3e7c2a2d680d771d6feaf`,
tree `3eb024b0608441789db11602ccd495dbfe288b06`. Fresh genuine Firefox
session `seeded_live_mortal_9b6aeed0e8cb4777a1e4c973589718c4`, actual
request/action `80c40e9ddd5548c5a4f81a4ef770cf4d`, turn 42. Same large
history source 2,000 records and 13,246,164 bytes, exact source SHA256
`724ae165dfd5c48c16ecc8203635c71409decac0f392f86f93e58020dbeeff52`.
The actual Firefox setting changed false -> true. GM read ordinary
ordinal 1998 and both successive parts of ordinal 1999 through the
real relay, verified all 58,798 bytes and original receipt fingerprint,
authored 13 current writes and four events, and submitted once.
Native-lineage execution returned 0, child exited, IO drained.

Actual detached independent reviewer verified all 23 document/source IDs
and all nine canonical effects of four events, exact 1921 -> 1926 clock,
no player movement or disclosure of hidden news. Both original and readback
ordinal 1999 required two actual fragments (32,250 + 26,548 bytes);
whole SHA256 `e027e9d889715d3c3c31812287a12a7d93bd472599e4933d26898f853dfb72ba`.
New readback ordinal 2000 was an ordinary page with one record and no next
cursor. Exact reviewer packet
`a68b42eed70af1b4080bce219f2937259d8dcaab80f106e01a8eae5caf7011c6`,
PASS verdict SHA256
`a0a510a60b4fce028154684c0391ef60cdf98703c56026de1b5a798c3d5601a0`,
single publication and exact receipt. Typed accepted history count
2,000 -> 2,001, resulting history SHA256
`9441b1bf1ab98f02da60a10d07f40f875a55e58e942ea4d9289954f5cc8866b9`.
Actual browser return, one action and one accepted turn, no provider calls,
all client/bridge/daemon exit 0 with EOF/termios restoration, RPC exit 0,
one cooperative shutdown, guardian driver 0 / ECHILD / no emergency/deadline.
Strict result PASS at 505.077s, normal unchanged 720/660-second harness
budgets, result SHA256
`1752e2024b32022a3f96f1011ba557616a09f56d0b4d2ddbb584d0466ae7f3a0`.

Matched actor-block baseline (cec2e30) -> current materialization block:
1,687 -> 1,277 full snapshot hash verification stages; 165,326 -> 125,146
member hashes; 27,059,852,827 -> 20,483,368,602 repeated hash bytes
(410 fewer full stages, 40,180 fewer member hashes, 6,576,484,225 fewer
bytes). Same input history, distinct actual session and request. Terminal
accepted 234.877 -> 214.938s; finalizer closed 236.110 -> 216.215s;
autosave 30.718 -> 26.450s. Overall driver wall time was 484.095 ->
505.077s, affected by different human-agent/independent review latency
and actual contention (2 -> 10); no pure end-to-end speedup claimed.
Capture complete, zero drop/accounting/error/active frames. No whole
1GiB game, native Windows or additional cold Load claim for this single
matched case. Earlier exact separate cold Load proof remains distinct.

Next bounded performance question: repeated held recovery checks during
accepted autosave archive preparation; first isolate a causal comparison
using actual held original, same producer, valid source inventory and
exact candidate ZIP manifest. No DATA or authority cache. Keep ordinary
fallback, actual generation/owner, exact wait and immutable archive
candidate contract; no weakening of original full proof on initial,
final or actual admission boundaries. No source implementation claimed.
Raw diagnostics remain local; no hosted CI.

## Bounded held autosave source proof, 2026-12-28

Measured prior genuine browser capture had 466 full proofs at the held
terminalProcessing / SessionMutation / trusted-local-recovery-wrapper
origin in finalization (two more during staged); this identifies a cost
to isolate, not a complete attribution to autosave. The actual private
save producer causal RED prepared and admitted a valid candidate ZIP
without publishing it: 2 -> 14 lore members, 9 -> 21 manifested entries,
26 -> 74 full original proofs, exact byte/hash/inventory and unchanged
session tree. The original validation fixture's explicit processing
owner initially retained the on-disk staged phase; the optimization
intentionally did not select it (5/5 initial causal controls failed
because it fell back). Corrected the save-only fixture to publish the
real terminalProcessing phase through PendingPlayerActionService under
the same actual lease; prior fixtures are unchanged. This establishes
the actual held terminal phase rather than broadening eligibility.

The bounded explicit SaveArchiveSourceReadScope belongs to the actual
browser terminalProcessing autosave's held SessionMutation lease,
original scope identity, unchanged staged request/manifest/authority and
pending phase, same generation and no active worker, local decision,
legacy mutation recorder, external publication or mutable source hooks.
It is only entered when a real rollback scope is supplied. Existing
initial recovery remains; fresh full original proof on entry and close,
current generation and actual owner, exact phase tuple and freshly
checked trusted/legacy publication evidence at each source member
boundary. A newly appeared journal refuses the private candidate and
preserves recovery evidence, with existing uncertainty classification
for trusted debt. No source DATA/authority cache, new ownership, bypass
of sharing wait, replay, or in-window recovery. The ordinary validated
read-only stream retains its existing path, open/length, exact
sharing/backoff and original occupied identity completion checks;
candidate ZIP manifest byte/hash checks, private staging, resource/skill/
soul/config, full candidate admission, publication and error outcomes
remain unchanged. Ordinary/manual, disabled, mutable-hook and unsupported
access use the prior independently recovering reader. Explicit lifetime
closes before the staged candidate is returned, also on failure.

Actual terminal fixture GREEN: 4 -> 4 full proofs for 9 -> 21 manifested
members; independent same-original enabled/disabled comparison 4 vs 42,
all nonmetadata bytes identical. Eight causal cases PASS including
5-second independent native Linux holder (7.105s read, same inode/bytes),
same-byte displacement and absent occupied original refusal and exact
preservation, separate trusted and legacy evidence refusal without
recovery, and mutable-hook fallback. Official 8/8, complete cleanup,
no duplicate/skip, `20261228-001430-039-7-807368b96a684843ad3b261fcc56bd91-categories`
(first descriptor; aggregate stopped at two old engine failures).

The prior 1516 spec already recorded six old engine autosave fixture
failures before publication, independent of the former T016 correction.
Confirmed all six on the pinned preactor 1007f893 product/support
(0/6, player request absent, waiting and late observer not reached).
Test-only correction uses current genuine Mortal seed and actual
ProcessPlayerTurn with one correlated current GM answer; for waiting
and late, interruption preserves the same actual Ready and original
snapshot before calling the real recovered and late consumers.
All six reached their intended real uncertain/committed archive
publication cut, preserving accepted soul/story, original terminal
evidence and changed archive bytes. No uncorrelated private baseline
or old synthetic response. Corrected older large autosave fixture to
match already specified T016 reserved rollback filenames in lore/state/
output (live bytes preserved until Load), durable nonreserved lore and
player-owned mod lookalike preserved, stale generation refusal and
exact cold Load remain. Both corrected groups also PASS 7/7 on exact
pinned earlier DEBUG product/support, independent direct baseline
`autosave-preactor-corrected-fixtures.trx`. No product behavior change
to T016 or those fault contracts. Current official engine 6/6 and
large autosave/ordinary member 2/2 in
`20261228-002046-185-7-73913e55c2c64d7783afc4f3f6903d77-categories`;
the last old sharing fixture then timed out (permanently held file,
obsolete finite-exhaustion oracle; cleanup complete exit124).
Corrected that test-only negative control to replace the actually
occupied original with same bytes on the next attempt, not leave an
eternal synthetic lock. Original release archives exact bytes once;
replacement preserves both originals and refuses archive/staging.
2/2 PASS, 20.735s runner, complete cleanup
`20261228-002704-491-7-e980e3281b95400da7867d8aa2751e14-categories`.
Existing pending-authority archive/Load group 5/5 PASS
`20261228-001659-287-7-2a5477efbcea4dfb80077a79dbd298de-categories`
(first descriptor). Total 23 distinct successful bounded integration
cases across these selections, historical incomplete/failed runs retained,
not a complete suite. Final integration build 0 errors (154 warnings).
Further focused common ordinary reader and save outcome controls and
a fresh matched live browser test remain separate. No main merge, full
issue qualification, Windows or whole 1GiB claim. Raw diagnostics local.

### Common ordinary reader and save closing controls

After restoring exact remote `9fb0297a3e39c454ea4fd978333e07215e49b366`,
fresh unit compilation 0 errors. Existing ordinary sharing reader group
9/9 PASS (31s; release, replacement, absence and independent config
holder). Adjacent bound save group initially 7/10 because three old
assertions expected mutable closing recovery or hiding the original
ordinary failure. The exact earlier pinned preactor product reproduced
all three identical failures (0/3, direct isolated baseline
`autosave-preactor-bound-outcomes.trx`). Current bound finalization is
read-only: the actual already-established committed/uncertain outcome
and conflicting publication journal remain intact, closing reaches its
real hook without a recovery or extra finalization error. Ordinary
primary failure is retained with the distinct closing failure in its
diagnostic data; replacement precedence and escaped-writer contracts
are unchanged. Updated those three test-only oracles to the current
contract and retained exact failure/byte checks, plus real closing
hook and no closing recovery checks. Corrected 3/3 PASS independently
on the same earlier pinned product. Fresh current unit build 0 errors,
48 warnings; current bound outcome 10/10 and save outcome 10/10 PASS,
24.423s runner, exact planned count/cleanup, no skips/duplicates,
`20261228-003411-665-7-cc57318b8f084fe3887f31d6c918c520-categories`.
Common reader 9/9 was
`20261228-003114-803-7-2af83ba5e93b4e3d995916e297b935cf-categories`
(first descriptor; original stale assertions retained). Together with
the 23 bounded integration cases, 52 distinct current controls passed
across the exact selections, not a full suite. This follow-up changes
only tests/catalog/doc; production autosave source remains byte-identical.
Raw evidence local. A fresh real matched browser turn remains next.

## Actual matched autosave-scope proof and strict browser timeout, 2026-12-28

Exact source `fdf5922e73261ac848a567cc03c441c601bfe94e`
(tree `578a0c2fc6169916be5c07da21248d4772ef482f`, same product as9fb0297a).
Fresh actual Firefox source 2,000 records/13,246,164 bytes, session
`seeded_live_mortal_aa783c857725401fabbc71a6cc8bc004`, request/action
`22afcf8a46db43ce9d8f69b93257e720`, turn42. Actual reviewer setting
false->true, one genuine UI action. GM read normal ordinal1998 and both
actual fragments ordinal1999, exact 58,798 bytes, whole SHA256
`e027e9d889715d3c3c31812287a12a7d93bd472599e4933d26898f853dfb72ba`;
fresh 13 writes/four events, one native response execution exit0/IODrained.
Distinct actual independent reviewer checked 23/23 IDs, all nine
canonical effects, no public disclosure/movement, 1921->1926, both
actual prior fragments for original and readback and normal current
2000. Packet `b48e122b96c6709805516ae5fb7d5b2876fc7297019e22275fc4ecee7b7b61d9`,
PASS verdict `d3ef9151748dcbb1013abaf9c3bd4e17b02270a3dbcc5573d96d9f36706da9db`,
single publication and exact received digest.

The engine accepted and finalized the original turn. Independent local
readback after normal process exit: 2,001 canonical history entries and
current receipt exact request/fingerprint
`sha256:8a381a70e91f40399af4a210e37b5e734de084b75ad2415bb8449e2b441bbfdb`,
history SHA `05eb7b761ae737e34492e15f956f7940c46473ee4a30c55ec7901f2c24f14039`;
2 story rows (setup+one new), ready/pending/authority absent. One actual
autosave, ZIP SHA `1858c961d5cee02d9d9d2bc755bd8c2349a696ecb26f366505a7fd2850758072`,
107 manifest members; archived history exact current bytes. These
observations do not substitute for the driver's mandatory fresh browser
composer and typed receipt proof.

Actual complete engine diagnostic capture (zero drops/errors/active
frames) proves autosave source optimization: previous matched8f03a1f1
-> current: 1,277 -> 867 full hash proof stages, 125,146 -> 84,966
member hashes, 20,483,368,602 -> 13,906,872,474 repeated hash bytes
(delta 410/40,180/6,576,496,128). TerminalProcessing held SessionMutation
finalization recovery-wrapper 458 -> 46 (one fresh autosave-source-begin
and one autosave-source-final), 44,884 -> 4,508 member proofs. Autosave
marker 26.450 -> 4.348 seconds (22.102s less), same actual history size;
terminal accepted/closed 224.007/225.375s vs214.938/216.215 due other
work/reviewer latency. These are bounded profile results, not pure
end-to-end speedup.

Strict normal-budget driver FAIL after 667.582s, fresh cooperative
player prompt timeout, 1 genuine action and 0 driver-qualified turns.
The engine's actual accepted marker and clean client/bridge/daemon
exit0/EOF/termios, one scoped shutdown, RPC0 and guardian ECHILD,
no emergency/deadline are preserved separately; browser sidecar
stopped before observing fresh accepted composer, driver exit1.
Result SHA `8b3985249088da4f6082835e7fe61bdaf2b489e0aeaa6e8ece8ae75fe34a69b2`.
No replay of already applied action, no timeout relaxation in this run.
Driver actual native response execution 232.036s vs prior101.746s,
request-to-start35.016 vs49.023s. In the native original daemon helper
during actual response execution: 321 vs68 granted PublicationReadQuiescence
leases under a single same original operation; full helper capture
430 vs164 acquisitions, zero contention both. Unheld full proof stages
431 vs165 and each held read recovery stage425 vs159.
This is a measured distinct upstream excess read/poll signal, not a
proved cause of all slow time or a new sharing failure. Inspect the
actual daemon terminal-wait polling read contract and eliminate
redundant work only at a valid closed boundary, preserving exact
request/owner/generation and no replay, before claiming standard
whole-browser settlement. No whole1GiB or Windows claim. Raw local only.

### Bounded daemon ordinary terminal-wait cohort, 2026-12-28

The strict prior live result remains a timeout at the browser composer;
its accepted turn, single reviewer outcome and autosave are not replayed.
Independent archive verification subsequently checked all 107 entries against
manifest lengths and hashes, CRCs and the exact 16,081,564 bytes of content.
During the original native GM response, the daemon helper acquired 321
PublicationReadQuiescence leases versus 68 in the preceding matched run,
with zero contention. These observations identify repeated poll cost, not
a new file-sharing exception.

A focused production PowerShell wait-loop fixture reproduces seven separate
read batches per ordinary pending/ready/conflict/stale iteration on the
pre-change source. The correction shares the actual initial request observation
with the pending-snapshot declaration read and samples only the correlated
Ready/error pair in the independently witnessed second batch. The terminal
pair is sampled fresh, not expected-frozen; it never survives the iteration.
Original source identity, generation, signed snapshot digest verification,
post-signal source recheck and stale-signal conditional removal are preserved.
Malformed signal retries take new observations outside the witnessed view.
No lease is held across the model or retry delay, no authority is cached,
and no timeout or replay permission changes.

The exact fixture now proves three batches for ordinary pending/ready/
conflict/stale and for Ready appearing between witness batches, two for
source drift, one for missing source, and four for malformed retry,
post-signal drift and the original consumed-terminal case. Official category
runner 20261228-010258-683-7-393aa2ff03144ddebc6483e2722ee986-categories
passed 35/35 (10 new cohort, 7 selected-pending wait and 18 terminal-progress
metadata); there were no skips, duplicates or timeouts. Unit and integration
builds completed with zero errors. These checks do not qualify a new live
browser turn; the next normal-budget matched GM/reviewer run is required.

The additional official mixed prompt-delivery/watcher run
20261228-010805-665-7-118ded1dd44d46799d2b91f67ec6459e-categories
passed 39/39 (9 integration, 26 unit, 4 integration), with all three planned
descriptors complete, no skips or duplicate IDs and complete owned-tree cleanup.
This includes actual retry and original-terminal behavior.

#### Fresh normal-budget browser match and independent cold Load

Exact published runtime/source 7f76c5af54aeea7e21524aeefbeb165bcb5050c2,
tree 434837ae390e9edcdcab2dca6727e6c5fdfc4482. Runtime manifest
a4f6579fde6034ca7c57569c8ec7ff669409f73635994e5e67d7efb405168018
pins 32,285 source and 1,059 output files. Same ordinary browser driver,
same fixture history and original deadline; actual Firefox setting enabled
and one genuine wait action. Session
seeded_live_mortal_38a1e16acda5474da4f03b0d09245b02, request
9deff597111e4f9ea313e4e1c97174d1, turn42.

The live GM read actual normal late page and both fragments of ordinal1999
(58,798 bytes, SHA256
e027e9d889715d3c3c31812287a12a7d93bd472599e4933d26898f853dfb72ba).
The actual response (13 writes, four events) executed once with exit0,
child exited and IO drained. Native response interval 119.758 seconds
versus the prior 232.036-second matched interval. The helper acquired
77 exact same-operation PublicationReadQuiescence leases versus 321 in
the prior interval; one lease begun before the new interval explains 78
disposes. This compares real measured work, not hypothetical total speedup.

Independent verdict PASS, 23/23 IDs, 15 findings, all nine canonical
effects from four events; both original and readback prior ordinal1999
reconstructed independently through the actual private role (two chunks
32,250 + 26,548 bytes each), and current readback ordinal2000 normal.
Packet digest 930efc28fad176bdc3712169aea21b56d702764ce3bb9c2684e1db40d9830885,
verdict fb8e4742e916263fba7928ea21fc143923ad4944ed8c47dfcad73838f7413b1a
published once and identical review-received. Captain progress, courier
movement, forest threat, faction agenda/project confirmed with exact
state and receipt evidence. Player remains in chambers, clock1921→1926,
no invented road completion or public news revelation.

Strict driver SUCCESS 519.369 seconds (prior matched autosave run:
667.582-second strict timeout, not counted as driver success). One
genuine action, one accepted turn42 and one appended story row, fresh
browser composer and control. Browser sidecar/web host/client/RPC exits0,
relay closed, EOF and terminal restoration, one shutdown, guardian ECHILD
driver0 with no deadline, emergency or failure. Result SHA256
f3e150ac46e54faaf4321cf65df7e762fb86dd0d48210d6ce8e1cc2b2c010bcb.
Typed receipt2000→2001, fingerprint
sha256:1708e57e801e6102bfd7c9f0f55495c4f3b767fb5165cc26a22d4a9be965e4b4,
history SHA256 1bfff85033e52a4e0fb6b8a555b0e5f32adb9ffa1e485deae85d662502b02d5b.
Complete profile, zero dropped or error counters, accepted218.301s and
closed220.000s, autosave4.151s, 867 full proofs / 84,966 member hashes /
13,906,875,075 bytes; six client acquisition contentions occurred and
did not abort or duplicate the turn. This is not a claim that contention
never occurs.

Sole autosave SHA256 2aea792d8edb5250c2adbfbb24ae67375bece4cb7930d7557171b34698f26c2d.
All 109 content manifest entries, exact 16,083,615 bytes, and ZIP CRCs
verified; 110 ZIP entries including manifest. Fresh cold menu Load in a
separate empty root with only copied config and archive, using exact pinned
client DLL SHA256
0f856f4608331ce3538f5d15ac3ac319cac28b7af17fc99c38a313326a776ac7.
Original fixture initially selected Load under TERM=dumb, which cannot
show its ANSI selection prompt; actual output demonstrated this, not a
file contention or archive failure. Fresh independent ANSI-capable fixture
(TERM=xterm-256color) passed with no further player action: exact 2,001
history records and final receipt, story787 bytes and exact SHA, all world/
NPC/faction pins and expected absence, same soul/realm, no pending input/
Ready/authority, unchanged archive and restored current player prompt.
Controlled fixture stop exit143 and restored terminal; not a normal
cold-session exit claim. Cold result SHA256
7ca89ebc7b522f3b6789f469d004e10609c7bc15ad8a92b88a6ca755cd832354.

The bounded Linux console/browser real relay and independent reviewer
requirements are reconciled with prior three consecutive browser phases and
earlier living-world journey/repair. Physical full-game 1 GiB capture
remains unqualified (the existing 1 GiB-scale pager proof is virtual,
not a physical C# game/save acceptance). Native Windows and shared #1515
independent audit are separate. No hosted execution, raw diagnostics upload,
provider/API, save-file cap, merge or issue closure.

### Physical file pager capacity and next capture boundary

Manual source-only probe `tests/fixtures/ProductionMain/probe-physical-history-cursor.py`
ran through the unchanged production Python HistoryPager on the published
47e66eab source, using an actually allocated 1,085,148,034-byte JSON file
(1,085,149,184 allocated bytes), 36,000 rows, UTF-8 Cyrillic, independently
stream-hashed SHA256 80f6f977cb4780aa6c23b3187e3526e7637ae6102f51ebcb7f1328a86592a740.
The exact physical file was bound separately in GM history, reviewer
original.history and reviewer readback.history roles; bind 10.403/10.295/
11.190s, late exact anchor and next 0.000266/0.001431/0.001015s, exactly
two physical reads and 60,284 bytes each, peak RSS 37,016 KiB. All reads
reached expected exact selected records and closed cursors refused. Whole
file hash and identity unchanged afterward. Result SHA256
73ba30e82a4b776b0294f82f73ca413ae944ae944e7353dae30c75ff707f8a02.
No live game play or C# receipt qualification is inferred from this source
capacity test. The temporary file was deterministic and removed only after
the final hash check; the manual probe is not in the default test selection.

The remaining 1 GiB end-to-end question is materially different: before
transport, `MortalLivingWorldSource` owns complete original/opening arrays;
`MortalLivingWorldReceipt.PreparedOriginalHistory` additionally constructs
a full history string and a validated JsonObject of every receipt;
`DetachAuditSliceAsync` makes two immutable arrays; `ReadOrdinaryLivingWorldAuditFenceAsync`
reads current complete bytes before and after independent review.
`MortalAuditBridgeChannel` already uses 65,536-byte chunks, but only after
capture, and verdict validation still scans the frozen whole source.
The recent physical profile repeats 84,966 member hashes/867 complete proofs
for a 13 MB history. These are separate costs. First measure receipt
preparation/append with a larger actual signed-shape receipt file; then
remove only verified redundant materialization while retaining exact root
shape, strict nested property uniqueness, every declaration/fingerprint,
duplicate source/snapshot rejection, immutable lexical bytes, and fresh
actual authority. A future file-backed immutable source must be owned by
one attempt, not replaced by a live path or cached authority: generation,
source digest and expected lengths, cleanup/cancellation and correct
original/readback identity are mandatory. Keep no lease across model waits.
No save-size cap may substitute for completing these checks.

#### First C# bounded memory experiment: receipt preparation only

Baseline direct existing runtime DLL 0f856f4608331ce3538f5d15ac3ac319cac28b7af17fc99c38a313326a776ac7,
real generator 8,000 valid prior receipts, 35,403,298 bytes, SHA256
3ebc6ef870b7b00a70ee871e09abb305230be08ed2d620f78334a85b02fb0c40.
Three separate processes prepared and appended one valid new receipt with
identical output SHA256 58f39d567f898ddf41839ba3005c064a5158d83c17b4bc395b80ae0850b149e2.
Preparation 2.53/4.27/3.11s, allocated 1.714–1.715GB; additional peak above
initial loaded source 159.05/159.08/163.12MB, all above four times source
141,613,192 bytes. Manual bounded experiment RED: exact append output but
preparation overhead exceeds 4x input. This is a measured intermediate
goal and is not a save size restriction.

Plan: retain the same strict UTF-8 lexical copy and current append
representation for this change; root `Utf8JsonReader` must match exactly
the two current properties (including escape-equivalent duplicate
refusal and original root/array depth). For each entry, use the existing
strict nested property validator on the exact raw byte slice, reuse the
same receipt identity/fingerprint validation routine and exact
duplicate-source/snapshot sets, then release that entry; no full JsonObject
history survives or is built. No skip of validation, cache, change to
publication, error handling or replay authorization. Tests: exact escaped
property root/lexical original and valid second receipt; late nested
duplicate/forged fingerprint, duplicate original, malformed trailing
root and invalid schema. Current generic Build/ValidateHistory remain
as separate callers of the same per-receipt routine. Compare matched
process peak and exact output digest, then real publication/ordinary
audit slice categories. Byte-backed complete current captures and
string/byte output arrays remain separate future work.

The per-entry prepare correction built successfully. Official
receipt-data 37/37 on both pre-change semantic controls and corrected
source (eight additional root/late-record controls), no duplicate, skip
or owned-tree residue; current run
20261228-013905-707-297-3f87319bd4884e27b7bf8bc539b10a70-categories.
Three fresh matched current DLL processes
4dbf105bf74700cf3ee1c07350167bbdf433b0d213b8f5f5eaa6d188211fd031.
All produced the exact previous append digest above, with prep
2.975/2.648/2.712s, allocated 1.633–1.636GB, additional peak
61,362,176 / 61,239,296 / 61,419,520 bytes: each passed the unchanged
4x-source manual limit. Peak through append fell from 339–343MB to
228–229MB in the matched process, no semantic byte change. Not a
general speedup guarantee; CPU elapsed overlaps the prior timings,
and the full string/byte output path remains. This is isolated actual
C# preparation, not complete gameplay or a 1 GiB capture claim.

The integration build completed with zero errors; official mixed run
20261228-014127-422-95-d9f88cb7aed14c4ea5327dcaee7db64c-categories
passed 25/25 (18 actual ordinary publication cases, 3 detached packet
controls, 4 real engine ordinary audit slice cases), all descriptors,
no skipped/duplicate IDs, complete owned-tree cleanup. Together with the
37 receipt DATA cases, 62 focused current checks. The manual matched
process probe sources are retained at
`tests/fixtures/ProductionMain/receipt-memory-probe/`; neither its
synthetic input nor measurement artifacts are published. This checkpoint
does not represent a new live 1 GiB game acceptance or impose any size
limit.

#### Genuine larger-history browser acceptance, late idle reply gap

Exact current published runtime/source ee94908fc471c2019f0289e4841cee3c735ac65b,
tree c0ae2dd1402561c798183dc260e02914e8bb9619, build manifest
776ca8f99686edc9fbf434c42ea30dbc428e55a2120005d3c23bab39b4b76996.
Actual fresh prior 8,000 valid entries, 35,457,673 bytes, SHA256
08eb12a36cdf5c254e57747912f45b3642c48b8011a5917769f5327f3c9eea0e.
Actual original session seeded_live_mortal_683991a1983b4c22b94ef9df6ce744ce,
request8961b54c1996445ca316dcd97c88f5f5, turn42. Normal original
driver and deadlines unchanged. Real GM read ordinal7998 plus both late
7999 fragments (58,802B SHA256
93d4ff3cc1754df15dbed220c253bed912a3276d161de0d9580b51510ab2a1c3),
authored 13 writes/four events, executed once exit0/child exited/IO
drained, native interval109.641s. Independent detached reviewer PASS
23/23 IDs, 15 findings, four events/nine exact object effects, clock
1921→1926, no player movement or unauthorized disclosure, both original/
readback late rows exact, current ordinal8000 normal.
Packet2b2deb61f85783e35f3d7a7ecf5f9c5f7d25d0c5bbb5671258065cbcb894d294,
verdict943e3de25edb65e60e0e04906fa1cc0804fa0a79cf8094ca5ed2f6f16240816e
published once and matching receipt.

One genuine browser action and one accepted turn, one story append,
fresh actual player control, webhost/sidecar/client/RPC exits0, relay
closed and terminal restored. **Overall strict result FAIL** (613.097s):
`CleanupFailure: RuntimeError: Original daemon cooperative settlement
unconfirmed; no Main shutdown`; no Main shutdown attempt, guardian
driver1/ECHILD true, no emergency/deadline. Result SHA256
a7d714927012f7e0a29cdc0d41a270b20582d6e3c9df1191bb064ebdd08a0979.
Actual daemon emitted one main-loop error at 06:55:41 UTC, original
sequence0 idle-observe `Read-GmOperationReply` silence timeout
`Original operation reply unavailable; no replay.` It then stopped and
guard settled, but ErrorCount1 remained. Helper exit0, no stderr,
stdout/stderr read tasks joined; actual late complete reply was not
admitted by the timed-out reader. No non-client physical acquisition
trace in the 06:55:29–43 window; there is not enough evidence to assign
this to a specific file-sharing error. The actual current client
profile is complete, no dropped/error/unfinished counters and zero
client acquisition contention: accepted309.935s/closed311.315s,
autosave5.103s, backup cleanup41.39s vs prior2.771s, 867 full proofs/
84,966 hashes/33,164,251,644 repeated bytes. The helper lost a quiet
window amid larger source processing, not a reason to resend the turn.

Typed receipt8000→8001, fingerprint
sha256:abd7be25bc738d5012a0f2981425749771078d6525a24772e3be3894cc3815a6,
history SHA256 4b3c461cbae6e679dfa7ccfabc6a0a232c99b7a328f0c4cb2bedeef33383d7fc.
One autosave SHA256 2b87707a7740600642449af55e8c389325d492a78c1255fa0c15306f2ae99b74,
all107 exact manifest entries/38,293,078 content bytes and CRC checked.
Input/Ready empty. Fresh isolated copy cold menu Load with exact same
runtime: all8001 history receipts/fingerprint, story hash
c6a1b0dfd7f1db6f90c5ef271689dea1dc547dc3c2239a9bdcda1ffec5062d23,
all world/NPC/faction pins and absence, unchanged archive, exact player
prompt, no further action. Controlled stop143/terminal restored, not
a normal cold-session exit claim. Cold SHA256
5a904250c3601e2a884868c23855124908f5a70791fd65d66e3660cf93c0d955.
This verifies persistence of the accepted action without turning the
failed live cleanup into a pass.

Causal reader reproduction: real child stdout delayed11.5s, original
sequence0 `idle-observe`. Before the adjustment the original
`Read-GmOperationReply` threw the identical unavailable/no-replay
exception after 10s, despite a later original valid reply. The narrow
correction waits on the same pending read of a fixed read-only observer
while its exact child is still alive, using existing step delays
1/2/4/8/16/32/60s; none of these waits creates a new process, operation
or admission or replays a command. A finished child without readable
reply still refuses. Ordinary effectful, Ready and close quiet timeout
semantics remain unchanged; the actual returned idle frame/close still
must satisfy the existing strict protocol. Direct original reader
controls passed late valid frame, effectful timeout, EOF and late
malformed frame. This is a reproduced timeout boundary, not evidence
that the entire prior live cleanup has been fixed. Next fresh normal
8,000-row matched live after official controls; do not replay the
accepted original.

A distinct next size-boundary source observation: SaveLoadService
currently exempts exact story JSONL and opaque lore members, but not
the canonical living-world receipt JSON at 64 MiB expanded member
limit. Reproduce below/above threshold with valid receipt data through
ordinary Save/list/cold Load and unchanged active state; only remove
a confirmed arbitrary ceiling for the exact stream-safe member with
all length/hash/inventory checks preserved. Other remaining document
and aggregate caps require explicit safe streaming qualification.

Official current unit runner
20261228-020500-304-306-78df78dd9b3649f6bf2cc2662c6eb932-categories
passed 30/30: 9 original idle heartbeat, 4 genuine late stdout,
7 selected pending original wait and 10 terminal cohort controls.
All four descriptors complete, zero skipped/duplicate/timeout, owned-tree
cleanup complete; build zero errors, 99 warnings. The actual 8,000-entry
normal-budget rerun is still required for live cleanup confirmation.

#### Corrected idle waiter: second scale run stopped at a different boundary

Exact c9adee983fc7eadc93cdad7c362b612e197b1586, tree
6b258f4ed56298f3170d71a025cd1021c505742d, runtime manifest
eb7169972c4561440ac8038516342c84814af382ef3a77e67a887f8531cd249b.
Same 8,000 valid prior receipts and original strict browser deadlines.
Fresh session seeded_live_mortal_898680324324475a93bd880f8bf0dabc,
request0698710379e74b2aa73ef6cff092829d, one genuine action and exact
two-fragment late source read followed by one native GM answer; exit0,
child exited, I/O drained, 125.301s. No reviewer request appeared.

Strict FAIL 488.845s: driver `status` RPC original correlation
333927ee993e497f9cc924f41d0ba147 sent at401.216s; no reply by461.722s
(60.506s). Previous same retained bridge status call completed at385.185s
(7.222s). `Original shipped RPC response unknown; never replay`.
Client cleanup UNKNOWN, no Main shutdown attempt; webhost and shipped
RPC helper cleanup unconfirmed. Native guardian ECHILD/driver1/
14 emergency signals, no guardian deadline. Result SHA256
d7578c86b090b5f86c88a75e6ae21bbc96c525556b1c6b5b36aa47ac133f6eca.
Do not count this as a successful game turn or replay the old action.

After all fixture processes stopped, observed one materialized but
unaccepted candidate history (35,470,693B SHA256
6fc15ca4eddc91533274134433135445508d9fb0cae5e016e33998e3e6e0ad4c),
original request, Ready and pending manifest/authority still present,
no review queue, story still one setup row and no autosaves. This
uncertain in-flight state is not an accepted turn and is preserved.
The last observed client SessionMutation occurrence746 at07:16:17
was opened/granted without recorded disposal before emergency stop.
Last bridge status data at07:15:46, next status call response was
successful at07:16:45. No output or evidence distinguishes a blocked
client fence/bridge peer lifecycle, system resource delay, or another
cause at this boundary. Do not call it a confirmed file-sharing race,
change a timeout on that basis, bypass unknown-result fences, or
claim the earlier idle waiter native fix passed. Targeted idle
stdout proof remains valid. Isolate status request/cancellation and
actual canonical fence phase before any new full game repetition.

Unchanged connector/steady publication controls on the exact runtime
(wider current source differs only in this evidence) passed 82/82
through official run
20261228-022343-597-7-e822115a4eef4a27b27ae00e4f247438-categories
(80 Linux FIFO/steady contention, 2 held-lock provenance), no skips,
duplicate IDs or owned cleanup residue. This is not reproduction of
the correlated stuck status request; no arbitrary bridge timeout change
or retry of the original caller is justified. Keep that native
fence/status observation open while addressing the independently
confirmed durable history archive-size refusal.

#### Actual archive boundary RED/GREEN

The dedicated ordinary Save/list/fresh Load theory generates a real
revision-2 living-world history using the actual receipt declaration
builder and exact lexical padding to the requested length, not an
invalid opaque blob. It compares exact streamed manifest/member hashes,
the archive itself, the restored current member and failure-state
generation/bytes. Pre-change official run
20261228-023013-434-286-2a09bf7a60df4b94a1951c42be6e8cba-categories
passed 2/3 (history 67,108,863B and writer-named story 67,108,865B);
actual canonical history 67,108,865B / 13,653 valid receipts had been
saved with the exact manifest, but listing returned zero and independent
Load returned NotLoaded with the specific expanded-size budget
InvalidDataException for `game_state/world/mortal_living_world_history.json`.
The preexisting live state and source archive bytes were unchanged;
runner cleanup complete. This is a reproduced artificial limit, not
file sharing or damage.

Correction: classify only the exact canonical durable history member
(ordinal path) alongside existing streamed lore and story members in
the archive preflight/Load budget. Save/extraction/staged publication
continue to stream and authenticate all bytes; this path is not decoded
by the Load profile. No change to names, duplicate/namespace checks,
lengths/hashes, corruption or publication recovery. Nearby wrong-case,
nested and .bak paths retain the existing classification. The descriptor
control also verifies the exact canonical member is not counted toward
the remaining eager-document aggregate budget. This is not a blanket
removal of other unqualified document/metadata budgets.

GREEN official run
20261228-023530-152-8-40358b4512e942869167311d663c6b97-categories
passed 10/10: all three real ordinary boundary cases (including above
64MiB exact member restored and source archive unchanged), seven original
archive/resource/preflight and exact budget controls. Both descriptors
complete, no skipped/duplicates/timeouts, owned-tree cleanup complete;
integration build zero errors, 176 warnings. Whole physical 1GiB
game and next post-load live turn remain unqualified. No raw diagnostics,
hosted CI, main merge or issue closure.

#### Client-only isolation of the large browser audit fence

Test-only `OrdinaryAuditGate_BrowserOriginalLargeHistoryReachesReviewerWithoutHoldingFence`
ran with 8,000 valid prior receipts (ordinary browser original engine,
explicit fixture reviewer only; no external native bridge and no
production independent role). Actual capture verified the exact prior
hash, prior/current counts; the reviewer acquired and disposed a fresh
canonical lease before returning the test verdict, proving the
original audit fence was not retained across that boundary. One GM
fixture response, one review, one progression/story and removal of
pending action/report. Official
20261228-024526-401-277-4b8fdd5aad0b4e83b57dd8aaa8fb32c1-categories
1/1 PASS, duration 6m9s, no skips/duplicates, complete cleanup; build
0 errors. Captured slice elapsed40,273ms, reviewer entry187,660ms,
accepted engine call360,519ms. Metadata-only observer saw committed
history at 07:46:35 UTC and story first published at 07:51:36; the
large client work ultimately completed without any external bridge.
This does not reproduce the status RPC unknown result and does not
qualify actual detached-role behavior: the fixture explicit reviewer
uses inline input. The measured 147.4s from capture to review includes
multiple client validation/read operations and inline packet creation,
not one proven cause. Next attribute precise original read fence/hash
counts versus packet construction under the existing DEBUG collector,
with a smaller controlled physical history first. Only then consider
the existing stable read-only reservation, preserving fresh original
proof, every path and completion/dependency guards. Do not replay a
previous action, discard authority or increase a production timeout.

### WIP: isolate the large browser review interval (2026-12-28 07:58 UTC)

After the independent 8,000-record client-only pass (7450d111), the observed
capture-to-reviewer interval is 147.387 s. Instrument the existing DEBUG-only
browser profile with boundary markers for capture, original fence, packet,
review callback and closing fence. Give the fixed audit fence reads their own
existing collector caller label. Reuse the 8,000-record test body with a separate
2,000-record category to attribute costs cheaply without changing the large
case's inputs, assertions or normal selection. This is a fixture reviewer, not
production independent relay qualification. No production behaviour, cache,
authority, time limit, or effect replay changes; no new per-read observer. Build
and measured result are pending at this WIP checkpoint. Use actual profile
before choosing a stable owned DATA reuse boundary; preserve independent fresh
opening/closing authority and exact original generation.

First moderate fixture result on 1dbb5912: 1/1 PASS, 2m50s test,
166.021s measured client action, capture22.053s → reviewer86.043s.
The diagnostic export was not usable: process-exit JSON ended mid-row and the
collector's existing marker allow-list had not been extended for the new
names. No fine-grained conclusion follows from that run. Retain the ordinary
turn result; correct the DEBUG-only allow-list and explicitly snapshot/verify
the ordered phase markers and export at the end of the moderate fixture while
the owned testhost is still alive. No game change. Revised test pending.

Corrected profile on 49507747: official 1/1 PASS, 2m46s, clean runner.
Complete capture with zero drops/errors/active frames or content calls;
1,420 acquisitions, zero contention. Terminal→accepted 150.494s.
Capture→original audit fence begins 58.867s, original fence 0.257s,
packet construction 0.989s, explicit fixture callback 0.471s, closing fence
0.172s, closing fence→story 64.704s. Two whole GameState validations dominate:
caller processing 85,028 full snapshot hashes/12,962,232,730 bytes,
post-materialization 85,260 hashes/12,997,600,350 bytes. Total 3,573 full proof
invocations/207,234 hashes/31,592,126,565 bytes. This does not establish a
productive optimization target unconditionally: the general lifecycle test
fixture always installs mutable source-read callbacks
(AfterCanonicalReadInitialValidationAsync, AfterCanonicalReadAttemptAsync),
so CanReuseCurrentSourceData correctly refuses the existing browser source
reservations. Actual native 8,000 prior run had only 867 full proofs and 9,800
hashes at each of these two validator callers. Do not remove hook fallback or
optimize all read fences based on this fixture. WIP: compare the same 2,000
input/fixture reviewer with the standard unhooked FileSystemManager, exact
same journey/seed/oracles, separate category and existing scoped diagnostics.
No change to production behaviour. Build/profile pending.

Standard-reader matched 2,000 fixture on 09df1254: official 1/1 PASS
1m05s, no skips/duplicates, exact released fence and accepted story.
Capture complete, zero contention/drops/errors. 729 acquisitions, 821 full
proofs, 47,618 snapshot hashes covering 7,259,205,647 bytes, terminal→accepted
50.609s (hooked 150.494s); total actual action61.160s (hooked161.784s).
Capture→audit begin 10.052s (hooked58.867s), audit original0.323s,
packet1.215s, fixture callback0.693s, closing fence0.163s, close→story15.052s.
Existing production reservations really work: each broad validation caller
5,336 hashes, not the hooked 85k. No production speedup from test refactor.
Remaining selected measured phase RequiredFields: 56 full proof invocations
and 3,248 hashes/495,146,792B at 2,000, 5,488 hashes/2,142,097,888B at
native 8,000, much higher than each already-reserved phase. Its current
resource roots/composer, soul required fields/status checks only read current
DATA; no mutators and no new authority. Candidate bounded reuse is existing
WorldValidationReadScope for this exact phase under active browser original,
prevalidated snapshot, same filesystem owner, original live phase tuple,
generation, held read lease and no mutation/debt, with fresh entry/end/close.
Never borrow across reviewer or another validation phase. Existing mutable
read hooks/unsupported/console routes must retain the exact prior semantics,
not bypass guard or add a new cache. RED fixture uses actual browser original,
same valid canonical resource-root reads and missing-money negative control,
matched explicit physical reservation arm; compare exact source reads, issues,
tree and proof count. Do not touch production until causal RED confirms.

Causal RED on 553dbce9, official 0/2 PASS (2 expected FAIL only at budget
assertion): actual direct RequiredFields 64 full proofs versus 5 under a
manually opened existing World reservation, in both orderings, including
missing-money. Each matched exactly nine source observations (three soul,
player, NPC, definitions/state/history/owner authority), ordered issues
(empty on valid, exact missing-money on negative), whole current tree and
retained original. Build0 errors, runner26.251s, complete cleanup.
WIP production uses existing closed phase reservation dispatch only for
RequiredFields when existing browser/prevalidated and source eligibility
allows it; original RequiredFields direct fallback retained for all unsupported
or mutable-hook contexts (including console), existing owner/publication and
fresh end/close logic unchanged. Added mutable-hook actual fallback control.
No cache, authority or effect changes. GREEN and adjacent tests pending.

GREEN df57ded0: official new3 and related16 (client control, realm,
CrossReferences, original-owner drift and mutation/fallback), all19 PASS,
no skips/duplicates; exact new valid/missing-money proof counts5/5 with
nine unchanged source reads and ordered issues, mutable hook preserves64/5
fallback and exact tree. Complete runner cleanup; independent code review
still separate. Matched standard-reader 2,000 profile also PASS1/1,
complete capture, zero contention, diagnostic errors/drops. RequiredFields
proofs56→10 and hashes3,248→580, source bytes495,146,792→88,419,050
(406,727,742 saved); total proofs821→775, total hashes47,618→44,950,
bytes7,259,205,647→6,852,476,375. Terminal→accepted50.609→46.380s,
whole actual action61.160→57.799s (single pair; not a stable latency estimate).
The two broad validators each reduced5,336→4,002 hashes; all other major
caller proof counts unchanged. No changes to original phase authority,
receipt/history, retry or resource rules. The prevailing actual large
cost is outside this phase. Keep native status transport unknown issue
separate; full 8,000 independent native and game-scale 1GiB remain open.

### WIP: correlate the unresolved original diagnostic RPC (2026-12-28 08:36 UTC)

The prior 8,000 native run m15t had successful status at 385.185s and another
original status attempt at 401.216s without a reply by 461.722s. There is
no proof which part of the request was blocked or which file/owner caused it.
Do not replay or extend the deadline. Next fresh live probe enables strictly
fixture-child stderr milestones: validated original request ID, status read
begin/end, connector begin/finish, original failure and reply flush, plus
DEBUG-only existing shipped connector milestones connect begin/finish, frame
written and response read. No request/status bytes, endpoint, path or game
contents emitted. Fixture passes ID to this process only during the exact
request, existing id/response unchanged; no new commands, protocol, retries,
effects, APIs or budgets. A future stuck request must be assigned to the
observed boundary only, not presumed to be a lock or an accepted action.
The fixture budget script passed before build. Normal transport controls
and current actual live verification pending.

### Native trace result a68d5afb, 2026-12-28 08:59 UTC

80/80 existing FIFO/steady/idle controls PASS and fixture budget PASS,
default transport unchanged. Fresh strict browser 8,000 same prior fixture:
original GM cursor verified 7998 and both 7999 fragments (58,802B);
one actual player action and one GM response, 13 writes/4 events, native
ExitCode0/ChildExited/IoDrained. Native elapsed 309.379s (preceding matched
109.641/125.301s), not stable performance. Fresh independent reviewer
PASS23/23 and 15 findings, verified both prior fragments and current receipt,
nine canonical effects. Its private verdict was ready near the normal
deadline; original reviewer role closed before receipt of that verdict.
No accepted game turn, no replay. Driver strict FAIL669.709s
"One-turn phase ended without actual game acceptance", client cleanup owner
UNKNOWN/shutdown skipped. Guardian ECHILD true, driver1, zero emergency
signals/deadline/failures. Result SHA3684742b1a1ce25d613e6b35a6162c72366ff4d4d035b737dd1c4dbf65bae56c.
All 26 original status RPC attempts fully completed and each had all nine
ordered correlated phase milestones. Prior unknown status failure is not
reproduced; not declared fixed.

Strong current timing lead: 17 native consumer helper close records.
One exact operation1bad400648264abca68c55d8f37352a6 (PID1915)
active-received 08:50:46.149723Z, first actual canonical physical-opened
08:54:50.0292026Z, elapsed243.869s, mutation lease granted at +244.629s
and disposed +245.206s; helper closes +246s. Recovery subphases themselves
are short. During that wait actual traced daemon PID1687 same original
read operation had 147 short PublicationReadQuiescence leases overlapping
92.442s, maximum1.908s; 24 bridge SessionMutation holds totaled12.776s
and numerous other short browser/foreground leases. No single long observed
holder; cumulative delays 1,3,7,15,31,63,123,183,243 seconds closely align
with common 1/2/4/8/16/32/60-second contention retry policy. This is strong
evidence for admission starvation in the named waiting interval, not proof
of every failed open (the diagnostic records only actual opened/exhausted
events). Do not simply shorten wait, raise timeout or replay writes. Next
causally reproduce the original canonical admission with a real writer
and alternating short physical readers; observe actual failed constructor
and original identity, then design a shared cross-process fair handoff
before effect (e.g. a short-lived physical opening gate retained through
original contention so later contenders cannot overtake). Verify nested
owner/callback/generation, no retained publication authority, cancellation,
process exit, permanent errors, old user backoff, no unrelated lock waits.
No game/engine fairness change until RED proves specific mechanism;
this failure is separate from previous status RPC unknown.

WIP causal fairness control: independent Linux Python holder holds the exact
canonical lock; actual bound-wait writer receives constructor sharing refusal
and its first legitimate waiting callback. Release only this holder, and
start a later genuine PublicationReadQuiescence acquisition while the original
writer is still at its controlled wait. Confirm both live acquisitions settle
and observe order, not a stopwatch claim. The cold local Main fixture is
only a minimal first test; if Main already serializes, use exact native
participating owner control. Do not assume new queue/turnstile implementation
before this. Production unchanged; build and run pending.

The initial cold-root check cd7bb6ef passed1/1 (3s); therefore it does not
reproduce the live overtaking topology. Existing cold Main admission already
serializes this particular control. Do not change the common path based on
a passing control. WIP add an actual owned Linux terminal/Main scenario to
the existing native fixture: independent Python physical holder, real
participating-current writer blocked before current generation; once the
constructor sharing callback is reached, release holder; separate
participating-expected read-only original operation takes its own real
PublicationReadQuiescence lease. Observe only exact physical ordering before
generation, and both remote Main close identities/outcomes plus unchanged
Main bytes. Same native guardian and independent owner are real; neutral
scenario is not a game/relay content verdict. No new production code.

Fixture scheduling correction before execution: later reader's launched
signal occurs before entering its separate remote admission, so a future
correct opening handoff cannot deadlock the test while the original
writer is deliberately paused at the contention callback. The actual
physical-opening order and both successful original closes remain oracles.

Native causal RED3cf1ed98: official2 cases, cold1 PASS, actual Main1 FAIL.
Native scenario shows CanonicalOpeningActualSharing=true,
CanonicalOpeningOriginalCloseIdentities=true (two real completed remote
closes), CanonicalOpeningOriginalMainUnchanged=true, order [reader,writer].
Guardian ECHILD, driver1, zero emergency/failures/deadline. This confirms a
later participant may enter the lock before the original waiting writer.

### Shared opening handoff plan (approved autonomous scope)

Alternatives: faster retries violate the requested pacing and still allow
overtaking; slowing daemon polling addresses one source only and cannot
guarantee ordering across other processes; an explicit persisted intent queue
adds cross-process stale-owner/recovery state. Choose a small physical
opening turnstile in the existing runtime lock directory, not a saved game
field. This is not strict arrival-order FIFO for multiple simultaneous
turnstile entrants. It prevents a subsequent original canonical opener
from slipping past the first contender that already owns the turnstile
while awaiting its physical canonical lock.

1. Extend the single physical canonical acquisition entry (FileSystemManager)
   with exact runtime canonical-opening.lock FileShare.None. Existing active
   holder does not need this gate to finish/release; acquire only after Main
   admission, hold until actual canonical file is opened, then dispose before
   recovery, any completion callback or publication. No gate across a game
   operation, data-cache or reviewer. Handle teardown on cancellation/error
   or process death via ordinary FileStream lifetime; do not unlink the
   persistent empty runtime lock name.
2. Gate opening identity/path/parent scope must follow existing stable local
   authority checks. Only exact constructor sharing retries; original
   wait callback and 1/2/4/8/16/32/60 pacing retained. Independent gate
   contenders may wait under same cancellation; inherited incompatible
   frames retain bounded legacy behavior and explicit one-shot probes
   still return the same occurrence-bound typed contention. Keep the
   existing actual canonical constructor, recovery, close and command
   semantics unchanged. Never retry a started effect, permanent error,
   or ambiguity. Never classify gate waiting as actual canonical lease.
3. GREEN genuine native order [writer,reader] with both successful closes,
   unchanged Main, original cold check and existing actual-hold/cancellation/
   owner identity/one-shot controls. Add dedicated gate cancellation and
   process exit/release tests; test legacy nested ordering and callback
   boundaries against actual existing consumers. Do not claim complete
   universal fairness or 1GiB/live scale acceptance from a passing test.
4. Once exact boundary is verified, one fresh live real browser/GM/reviewer
   run with actual proof of the original writer and no recurrence; normal
   limits and one accepted action, successful cleanup/cold Load. If new
   causal issue, isolate it before another expensive run.

Initial GREEN edcda133: exact new5/5 PASS, actual native [writer,reader],
both original closes true and Main unchanged, guardian0/ECHILD. Adjacent
135/135 PASS, including native FIFO81, held-lock2, prewrite24 and general
ordinary wait28, complete no skips/duplicates. Independent source review
identified two issues before broader qualification: on Linux the Windows
handle-name validator is a no-op, so runtime opening gate inode replacement
while held/waiting is not yet refused; and independent no-callback legacy
routes unintentionally gained unbounded gate waits. Neither is an observed
new game failure. Add exact RED controls for both Linux replacement cuts
(original already owns gate vs waiting on a held gate name) and finite
legacy no-callback quiescence while actual gate held. Preserve the caller's
previous finite policy for gate if no original wait callback (one-shot
unchanged); exact original wait callback paths keep user schedule. Use
existing fresh OriginalReadIdentity and OriginalRead sharing provenance
for gate identity, no new authority framework. Verify both old and current
regular lock identities before any canonical physical promotion; no gate
adoption after occupied-name replacement.

Independent-review RED 97e9c835: official5/8 PASS, exactly three new controls
FAIL. Both Linux same-name replacement cuts unexpectedly granted the
canonical lease instead of pre-effect InvalidDataException; no-callback
gate acquisition still pending at 18s rather than previous finite refusal.
WIP corrected gate now keeps existing OriginalRead acquisition identity and
fresh opened/current identity comparison, also recognizes first absent gate
created by another owner without adopting a changed known occupied identity.
This is runtime coordination, not save tamper protection. Gate callback
paths retain original progressive wait; no-callback legacy retains its
previous finite constructor threshold, one-shot unchanged. No original
canonical recovery/authority changes. Reverify all eight and related
native/canonical/control/integration cases; independent re-review.

Re-review source accepted the two prior fixes, with trusted first-create
namespace caveat (when no inode existed at the initial observation, external
replace between creation and busy observation cannot be distinguished from
first normal creation; no protection claim against hostile runtime namespace).
Additional accidental Linux hardlink alias of canonical/opening lock could
self-contend indefinitely. Real independent descriptor flock probe on two
names of one inode reproduced EWOULDBLOCK11. Added explicit identity inequality
before retry/canonical acquisition and a real actual-lock alias control
requiring permanent InvalidDataException before any waiter callback; normal
post-removal acquisition must succeed. Corrected SafeFileHandle overload
compile error in source identity call (initial WIP build failed before tests).
Revised build and all9 controls pending.

Final corrected source2f264c3e official targeted9/9 PASS (17s), including
Linux inode replacement and alias refusals, original finite no-callback,
actual writer-first remote closes, cancellation/process exit, one-shot,
cold order. Independent re-review: no remaining blocker within cooperative
trusted runtime namespace; Windows native verification still separate.
Exact final adjacent attempt: FIFO81+held-lock2+prewrite24 =107/107 PASS;
ordinary-contention-wait-policy descriptor timed out at its original
2-minute category bound before TRX, not a reported test failure, no
duplicates/skips and cleanup complete. This wildcard legitimately includes
our additional ~17s focused tests, including a deliberate ~10s legacy
finite-wait control; pre-change category itself took 110s. Raise this
test-only category budget 2→3 minutes, below owner's 10-minute test limit.
Do not change any game/relay/command or original actual 750s live budget.
Re-run only remaining ordinary descriptor, not the 107 completed cases.

Additional focused review: finite gate alone and finite canonical alone do
not imply one legacy acquisition budget. Current two sequential loops can
spend almost two old 200×50ms budgets. Add two distinct physically held
regular lock descriptors, gate released at 7s, canonical remains held.
No-callback ordinary reader must give exact occurrence-bound finite refusal
within the original combined budget (allowing modest runner margin), not
an extra full physical budget. Both names must differ and later ordinary
acquisition succeeds after release. Causal RED pending; if confirmed share
legacy attempt count, do not alter callback progressive schedule, do not
report gate attempts as canonical descriptor-open attempts. This tests
preservation of the earlier finite legacy route, not a new game timeout.

Causal exact 7a34da57: official 9 PASS / 1 FAIL, selected all10, no skips,
duplicates or runner timeout, cleanup complete. Only combined finite admission
test failed; at 14s it caught TimeoutException instead of occurrence-bound
IOException while distinct original descriptors remained held as designed.
Prior ordinary wildcard rerun after test-only 3m bound: 32/32 PASS (126s
execution, 144.863s runner), so all139 adjacent checks on prior product passed.
The opening gate now reports its own finite retries consumed to the same
acquisition; canonical constructor retains only remaining old retry allowance.
Physical attempt index still counts actual canonical opens; callback/one-shot
ownership, backoff, release ordering, identity and effects remain unchanged.
Fresh ownership observations are required, no cache of the scalar counter or
lock authority. Exact final targeted verification and independent review pending.

Exact product be87a731: build 0 errors / 99 warnings, 175.84s. Official
canonical-opening-fairness 10/10 PASS, no skips, duplicates or timeout;
runner55.997s, owned cleanup complete. Independent final source review
PASS: g=0 retains200 canonical attempts; g=199 admits exactly one final
physical attempt, and total finite retry delays do not exceed199. This
preserves count budget, not a strict wall-clock deadline; scheduling and
ownership checks remain. Progressive callback and one-shot paths remain
unchanged. No new cache, repeated expensive read, authority or effect.
Final ordinary/actual prolonged ownership controls and affected integration
are next, followed by fresh real browser/relay and independent reviewer.

Exact same product final stress selection: official 36/36 PASS, no skips,
duplicate IDs, runner timeout or incomplete cleanup, 456.201s runner.
Ordinary policy 33/33 (133s); real Main/canonical original overlap 1/1
(21s); prolonged actual production Ready owner ledger 2/2 (272s), separate
75-second-hold positive and cancellation cases (136.898s / 135.485s).
This is not a whole live game or a completion of #1516; current full
browser/relay/reviewer qualification is still pending. No Windows claim.

Final same-product affected integration and unit selection (12 categories,
13 descriptors) PASS 86/86; 238.286s wall, all planned rows completed,
no skip/duplicate/timeout; owned cleanup complete. Integration build
0 errors / 205 warnings (202.68s). Exact source checkpoint 37ce0d78
pinned32,293 tracked files and1,059 output files. Fresh real 8000-history
native package staged, original session/GM request are new, terminal/relay
preflights and source/output integrity passed. This is a new one-action
actual Firefox and independent reviewer run with original fixed budgets;
results currently UNRUN/awaited, no previous action replay, no main merge.

Fresh actual 8000 run v (product37ce0d78, exact native terminal/relay package)
strict FAIL at startup: Firefox waited for Continue (45s) and did not
submit any action; 0 genuine actions,0 accepted, no GM/reviewer queue, no
replay. Guardian ECHILD18 reaped, driver exit1, no emergency/failures or
deadline; logical consumer return/normal shutdown not proved. 103.882s.
Previous a68d5a actual web PID406 same startup operations: 415 physical
opens span10.035s and416 span4.809s. New web PID490 415 span22.552s and
416 span21.567s, all842 actual canonical constructors opened on attempt1.
Observed one/two-second gaps between otherwise short canonical leases;
23 gaps >0.8s, often independent short leases (max0.18s in those gaps);
original web operation wait-to-first-open mostly <7ms. Gate waiting is
not counted by existing canonical physical-attempt diagnostic, so this
does not yet establish a full causal breakdown. No game timeout increase.
Remote ordinary source DATA reuse intentionally refuses remote Main.
Main menu and game screen each call lifecycle dashboard and read-only
InspectGameStateAsync; bound dashboard already has a caller-owned lease.
Investigate narrow reuse of one exact ordinary read-only inspection
admission, no cached verdict or authority, no holding across archive or
UI operations, no bypass of pending/current generation verification.
Need independent source review and focused real-open-count causal RED,
then actual unhooked browser verification before any completion claim.
Independent source review rejects a blanket ambient lease around full
InspectGameStateAsync: the ordinary JSON enumeration and public reads can
wait for separately occupied leaves without cancellation, and holding
canonical while that happens would newly block the other process.
Do not weaken those guards or assume the existing bound Save route
authorizes new wide read ownership. Exact web profile (two inspections):
CrossReferences had164 missing followups and400 physical ordinary reads;
other phases also repeat missing observations. Existing remote original
source adapter excludes remote access intentionally. Investigate shared
startup presentation DATA or a narrower proof, not global verdict caching.
First obtain actual per-request browser network milestones and DOM state
at the existing45s launcher boundary, distinguishing application refusal
from a progressing original request. The fixture may observe further
within the unchanged existing175s browser-submit envelope for diagnosis
only, reporting the original45s miss separately, with no game budget
change or automatic replay. Do not call this production startup fix.

Diagnostic-only next fresh native run w, product unchanged, source
checkpoint7ebb6f21. Exact new 8000 session, original45s still missed;
real DOM said loading rather than refusal, only original game-screen GET
pending. Main menu HTTP200 36.26s; game-screen HTTP200 61.846s; actual
Continue appeared61.76s after navigation complete. No UI/action replay.
Reviewer-only setting POST committed HTTP200 in0.608s, then existing
frontend immediately issued a second six-request full shell refresh,
including both costly inspections; actual new player POST once.
Fresh current turn42 GM used actual history7998 and fragmented7999,
13 writes/4 events; original relay execution exit0, child exited and
I/O drained,191.541s (prior309s is not a matched speedup claim).
Independent detached reviewer PASS23/23, four events/nine effects,
current8000 and late fragments read, exact original receipt acknowledged
once (no retry). Story appended exactly one actual player/GM row at
10:36:27 UTC; history8001, final fingerprint
sha256:90b411fd1927cdc7c54e6e196a5d829032b4912a271a2918b2271046b896f31e.
Autosave completed at10:36:40 UTC; ZIP CRC no bad member,108 members,
history35,470,693B and story exact live bytes, no pending runtime entries.
But strict diagnostic FAIL673.886s (fresh cooperative player prompt
timeout), acceptedGameTurns0 according to original terminal oracle;
pending request/action/ready remain, shutdown UNKNOWN, guardian ECHILD
19 reaped,13 emergency signals, no guardian deadline/failure. No replay,
no claim of complete acceptance or cold Load. Exact source, logs and
archive retained locally. Need improve avoidable browser/validation work,
not increase game timers. Independent source review supports a narrow
confirmed single reviewer-only settings response publishing only its
confirmed bool into current shell state, no full refresh in uncontended
success; preserve mixed/failure/warning and existing newer Load/turn/full
publication ownership. In-flight stale full refresh requires explicit
fence or reconciliation. Separately share one actual startup dashboard
between menu and game presentation in one current admitted operation,
not across HTTP requests, retain mirror refresh and draft visibility.

Next source-only fixture: real controlled ShellProvider + SettingsView,
initial six-read startup complete, then confirmed pure reviewer true/false
POSTs. Assert zero additional main-menu loads, existing menu/game/session
references preserved, confirmed global setting and remount exact. Harness
GET settings now returns a detached DTO like real JSON rather than aliasing
mutable persisted fixture. Causal RED before implementation.
Design: narrow confirmed boolean only, no caching of other DTO fields or
world state. Per-ShellProvider settings publication revision fences an
older full refresh result; invalidate on replacement/load, preserve all
other full publications and original failure/mixed/warning reconciliation.
No new lock, external API/provider or game mechanics change.

Initial frontend runner build passed and Vitest 2 existing passed/new1
failed on missing controlled harness import (not causal); fixture now
uses actual waitForBrowserTurnSettled helper. Corrected official causal
RED: Vitest two existing passed, new real-provider test failed exactly
expected one startup main-menu read vs two after confirmed reviewer-only
toggle. No unrelated failure, runner cleanup complete. This is duplicate
work rather than a source-integrity failure.
Implementation is confined to the browser settings publication path.
At actual dispatch capture current shell origin and narrow write identity.
Only singleton boolean patch, saved response with matching returned bool,
no persistence warning, can publish only confirmed flag locally without
new full shell GET. Existing full-load owner is not advanced; revision
fence merges only newer confirmed bool into older in-flight full
publication within same epoch, preserving other fields and current
turn/scene. Load and shell invalidation retire the old witness; stale
response does not start another refresh into a replaced session.
Other/mixed/failure/warning write reconciliation is unchanged. No
game-state cache or new physical lock. Add exact stale read and Load
refusal controls and retain current source guard tests on actual fenced
shared owner. Build/verification/review pending.

First exact generation-bound implementation3a96f4b7: 7/7 target PASS
(build/typecheck,14.660s runner) and 85/85 adjacent settings, Load and
turn-refresh frontend checks PASS (21.817s), cleanup complete.
Independent review found actual reverse-order external generation gap:
the old POST DTO set SettingsView local even if shell rejected generation.
New exact actual mounted component delayed-POST fixture RED (7 PASS,1
FAIL: checkbox true, expected false under new generation). Fix: display
effective narrow confirmation only from guarded shared shell, reconcile
local view when pending clears even with unchanged shell reference.
Known successful settings and menu generation required at dispatch.
Additional review found possible later same-generation external write
while older full fetch is pending; after a disagreement, perform one
narrow settings GET with exact epoch/generation/revision/publication
guards and merge only actual confirmed flag; never another six-read
refresh. Normal confirmed pure success still zero extra GETs. Preserve
other fields even if external read differs. New true/false external
same-generation reconciliation and delayed-generation tests pending.

Delayed local-generation case and same-generation conflict case passed
after implementation cb9e8465 (official9/9 on exact product after one
fixture render-order correction, genuine React effect is applied on the
next harness render). Independent re-review then found an existing error
display regression from using the general pending boolean as effect
trigger: blocked POST could re-display stale previously ready settings
before full reconciliation. Exact delayed409 fixture RED9 PASS/1 FAIL,
expected no reviewer control but old control visible. Replace only
the narrow-success effect trigger with separate completion epoch;
legacy blocked/interrupted/warning/mixed response continues waiting for
actual refreshed state. Narrow conflict GET guards valid boolean and
latest write at deferred publication. Final verification/review pending.

Final exact narrow reviewer product5e07f836 official10/10 PASS (14.893s,
typecheck/build, no skips/duplicates/timeouts, cleanup complete). Final
independent source-only PASS: no general error effect regression, same
generation/epoch/owner narrow reconciliation guards, common success
two boolean values and zero extra menu/settings GETs; no universal
external config subscription or claim beyond actually verified read.
Final adjacent rerun is separate.

Next bounded block: actual first startup pair avoids two independent
full lifecycle dashboard inspections. Do not modify Load replacement
publisher or Save's exact destination/partial readiness contract.
New ordinary local HTTP startup-presentation route should participate
in one original current-generation operation via existing request
admission, explicitly pass one detached current dashboard to existing
menu/game builders. Preserve existing short physical leases, game
presentation capture BEFORE dashboard (including pending draft hiding),
menu ordinary state refresh and archive reads, old standalone routes,
no broad new lock or global verdict/authority cache. Distinct recognized
game no-active and independent menu/game errors, frontend preserves
ordinary Promise.allSettled and advanced diagnostics; no fallback duplicate
reads after issued pair. Seeded actual hosted RED verifies prior two
validation begins and counts physical opens then expects single joint
dashboard with same semantic menu/game DTO; empty chapter case. Frontend
RED checks actual loader joint one invocation, no individual duplicate
requests, partial typed absence and game success on menu failure.
No new implementation until exact RED. Full backend/frontend verification,
new packaged dist pin and actual live strict gate follow.

Exact startup backend causal RED2/2 failed at missing HTTP404 endpoint
after successful existing seeded direct menu+game reads and actual
baseline2 validation starts; empty chapter also expected missing route.
Build0 errors/205 warnings. Mixed runner stopped prerequisite frontend
when integration failed; split separately addressable backend and frontend
categories. Exact frontend RED3/3 (joint called0 rather than1, and old
separate menu incorrectly successful in intended partial pair case).
Implementation now adds one ordinary local GET /api/startup-presentation
under existing state admission and current-generation Main participant.
Existing capture/projectors passed explicit detached dashboard once,
no added broad physical lock, capture pending visibility before dashboard,
menu retains existing refresh/archive, old parallel routes retained.
Known parse/format projection failures permit other surface; cancellation,
IO/ownership/continuation failures propagate rather than unsafe partial.
No-active game remains typed. Frontend one issued joint promise split
inside existing allSettled; no fallback duplicate after issue; separate
settings/session/coverage/advanced and existing Save/Load behavior.
Docs updated; final combined actual host and frontend tests pending.

Exact product cb3032f6 combined official GREEN5/5 (actual hosted2 +
frontend3, runner41.436s; Integration build0 errors/205 warnings,
206.60s, actual frontend typecheck/build). Small warm hosted fixture
same semantic menu/game and one actual validation vs separate2;
actual canonical constructors381→194 (187 fewer, ~49%). This is measured
small fixture, not claimed full live speedup. Independent review found
old dependent fixtures still expected separate HTTP paths. Update
wound actual shell allowlist/data, Save confirmation transport fixture,
Linux startup/Continue observers to five actual GETs and paired route
without changing deadlines or trusted-click/original response oracles,
and representative partial startup DTO fixture + C#/TS type contract.
No change to product source in this fixture block. Shared dashboard is
not an atomic same-turn snapshot: original current-generation and draft
capture/withholding/finalization retained; same-generation game changes
may occur between display reads as in prior ordinary APIs. No gameplay
authority conveyed; write admission remains independent and fresh.
Dirty mirror repair can now precede the shared dashboard (game capture
retains its existing repair); no skip of the menu refresh. Dependent
frontend/unit verification and fresh strict actual packaged game follow.

Fixture review follow-up: joint HTTP200 alone is insufficient for the
old strict startup oracle because a missing game is a valid partial
response. Both Linux StartupProbe and FullC5 observers now require the
original completed response body has menu/game objects and explicitly
noActiveSession=false; no unfinished read, additional GET or weakened
trusted Continue/deadline. Continue observer correlates original completed
CDP request and both response objects. Retain exact five-path
server/browser transport proof and old durations. Save fixtures also
cover paired200 missing menu with game present and missing game with
exact save ID, both must stop continuation. For product pending
presentation, add paired path to existing real staged-turn fixture:
assert both menu/game no write and withheld draft narrative, choices,
image/combat log, no story publication. No production source change.

Broad browser-api-host first descriptor became stuck for minutes in
legacy ExecuteAtomicAsync_LockReleaseFailureDoesNotRollbackCommittedMutation.
Exact owned test directory contains committed.json value=committed and
actual browser-owner UI lock, no next fixture. The test creates
FileShare.None on that lock inside its already-committed callback, then
awaits transaction before its finally releases the same descriptor.
Under the already accepted common wait policy this is a self-deadlocking
test setup, not new startup/product regression. Prior category actually
classified this legacy case native Windows despite broad wildcard.
Fix fixture to circulate the held descriptor independently: wait for
actual blocker and committed bytes, prove transaction still pending after
1.25s, release before awaiting result, require same exactly one write,
success, committed bytes and lock absent. Rename explicit selector and add
narrow Linux target; no production behavior change or external-process
claim. Do not erase historical incomplete broad result. Verify fixture
separately and continue actual startup qualification.
Broad browser-api-host attempt exact older fixture aborted by runner at
636.895s (exit124, owned cleanup complete, no completed descriptor/TRX;
do not report zero failures as pass). Before self-held lock timeout,
console reported five other direct coordinator legacy failures:
kernel32.dll native Windows test on Linux; foreign rewrite expected
InvalidDataException but got typed CoordinatedStatePublicationUncertain
(inner expected-before-image mismatch); uninitialized browser generation;
legacy manifest expected exception but none; durable before-image fixture
expected singleton absent. Those direct rollback/legacy implementations
were unchanged in the new startup/product diff. No historical baseline
claim without rerun; no suppression or weakening here. Distinguish
existing broader storage qualifications from this startup fix.
Separate exact API fixture/contract category and held-lock and paired
staged-audit tests, preserve broad incomplete evidence. Fresh full
strict browser game takes priority after these targeted verifications;
broader unrelated rollback failures remain open, never claim all host
cases passed or native Windows qualified.

### Strict paired startup and bounded terminal polling, 2026-12-28

The exact fresh native Firefox / FIFO session on `e972d6b5` qualified the
original launcher (29.896 seconds against the unchanged 45-second limit);
the joint startup response completed HTTP 200, the reviewer setting was
confirmed without a second full refresh, and one trusted browser action
was submitted. The real GM paged 8,000 records and reassembled record
7,999 from two fragments (58,802 exact bytes). Thirteen authored writes
and four events executed once with exit 0, child exit and drained I/O.
The independent reviewer verified all 23 detached sections, four events
and nine effects, including the original/readback history and unchanged
player location (clock 1,921 to 1,926). The original strict driver
finished before the verdict could be submitted: accepted 0, genuine
actions 1, elapsed 677.022 seconds, timeout and UNKNOWN client/daemon
settlement. Guardian ECHILD reaped 20 with 13 emergency signals. There was
no verdict publication, retry, accepted-turn claim or cold Load. The prior
diagnostic-only outcome is not a substitute.

Actual trace: the original daemon helper made 199 physical opens (all
attempt 1), including 197 repeated normal recovery/evidence sequences.
The client made 979 opens, 44 with attempts greater than one (maximum 42,
SessionFinalization). This demonstrates competing physical activities,
not that all elapsed time was contention or that every busy retry was
caused by a daemon read. The ordinary wait loop was scheduling a complete
three-batch signed pending/terminal cohort every one second.

The new direct production-prefix fixture proved RED on old source:
60 scheduled seconds produced 60 fresh semantic checks / 180 read batches,
and a 17-second deadline produced 17 / 51. The bounded ordinary poll
paces 1, 2, 4, then up to 8 seconds, clamped to the next existing
15-second watchdog cut (also preserving 60-second heartbeat cuts) and
the exact configured sleep budget. It does not change the existing
elapsed-sleep accounting to a different clock, the timeout setting, the
classification or retry of busy files, or any effectful action. Every
poll still independently reads the current signed original and the fresh
terminal cohort, performs the existing source recheck, and releases the
lease before sleep. No cache, retained authority or repeated command is
introduced. The expected paced controls are 10/30 and 5/15 respectively;
native performance and final acceptance require new evidence.

### Fresh paced browser match, accepted history and watchdog handoff

The deployed `fb9de2f3` package had exact source, runtime and browser
asset pins. Real Linux native-lineage/FIFO Firefox launcher completed in
25.829 seconds, with reviewer enabled once and one actual player submission.
The original GM child completed once with exit 0 in 106.803 seconds
(previous strict match 303.377 seconds). Independent detached review
PASS covered all 23 sections, four events and nine actual effects; one
verdict was published and received before acceptance. The client accepted
exactly one action, appended one story row and receipt 8,001, displayed
turn 42 and returned actual player control. Firefox exited 0.
The daemon participating helper had 80 physical opens / 78 full recovery
sequences versus 199 / 197 in the preceding match. The client had 13
opens requiring more than one attempt versus 44; this is actual observed
performance, not proof every possible race has vanished.

The strict result remains incomplete because original daemon consumer
return was not confirmed for shutdown: accepted 1 / genuine 1, elapsed
689.029s, guardian ECHILD with 11 reaps and zero emergency signals, but
no normal owner shutdown qualification. The browser network also recorded
27 session HTTP 500s and one transient 500 each for joint startup,
settings and audio, then fresh successful session/game and player control.
The exact response bodies were not captured, so their cause is still
separate to reproduce, not established by the daemon exception.

The original autosave (2,179,148 bytes, 108 members) passed CRC, exact
story/history and pending-marker absence, archive SHA
817e598db0e07e933b3d3bcecfdbd948fdbc9c884259377a6954730a44c95c2d.
A fresh isolated actual menu Load returned turn 42, clock 1,926 and
player prompt. Post-run raw terminal/state verification matched all
eleven world pins, story, history (8,001 receipts, exact original final
fingerprint) and unchanged copied/original archive with no pending turn.
The first cold fixture entered New Game rather than Load and proved
nothing; the second automatic observer timed out on its selected-row
label even though the actual save list/load/player prompt had occurred.
The post-run proof retains that observer failure and controlled exit,
not a strict harness PASS or normal cold shutdown.

The exact original daemon phase failure was command sequence 500,
`daemon-request-end`, BrowserOriginalPhaseRefusal in the ordinary
payload watchdog's `Get-GameConfig` snapshot after the client had already
entered terminal processing. Its optional status read/write also failed,
but the original participating close was observed. The existing
post-dispatch typed handoff requires the exact sent action/generation;
the watchdog had cleared that identity before its read-only observation.
A direct actual Process-Turn fixture reproduces the generic refusal
and one redundant status write. The script now scopes that same identity
to each pre-effect watchdog read and the exact source recheck only,
clearing it before Stop, terminal publication, heartbeat or other effects.
Six scoped/foreign/close/after-effect controls and exact positive observed-key
checks passed. No new authority or mutation exception suppression.

Independent source review identified another reachable fixed diagnostics
route, terminal-progress, that does not forward the original wait
identity. The actual remote terminalProcessing integration fixture now
contains test-only matching/foreign/no-scope progress requests to prove
that the precise optional metadata read handoff is not yet implemented.
Do not treat these pending RED/GREEN checks or transient browser 500s
as accepted until the exact native/current-source evidence is complete.

The fixed terminal-progress route's real remote terminalProcessing RED was
2/3 (matching scoped metadata response had a null handoff at the actual
child assertion; the two existing cases passed). The old PowerShell fixed
request likewise failed the exact scoped forwarding fixture. The narrow
correction accepts the original fixed action-only shape or an optional
closed exact canonical action/generation identity. No selectors, extra,
duplicate, null or foreign schema fields are accepted. Its before-effect
terminalProcessing refusal uses the same bound identity predicate as
ordinary snapshot refusal; no DATA, mutation decision or authority is
returned on refusal. PowerShell attaches only its current dynamic
post-dispatch read identity and the existing response reader validates it.
The scoped direct test passed, and the actual original remote phase
category passed 3/3 including real preparing, exact terminalProcessing,
foreign action/generation and closed original evidence. The second
independent source review found no remaining fixed watchdog read path;
explicit Stop/report/publication/status paths remain unscoped. Current
focused unit metadata, malformed-packet and paced-iteration retest is
separate from this native proof; a final real game run and browser
read-side failure qualification remain open.

### Original browser read admission wait (WIP, 2026-12-28)

The final daemon fixed-progress checks passed 37/37 unit metadata and
terminal cohort controls, plus the real original phase category 3/3.
The accepted y session's HTTP 500s were independently reproduced by a
focused actual localhost GET: the real /api/session request returned
HTTP 500 before the exact live terminalProcessing owner retired, while
the same test-owned original was restored and cleaned. This is an actual
HTTP failure, not merely an inference from the daemon log.

The first narrow HTTP read admission implementation marks only
health/session, main-menu/startup, game-screen, client settings and
audio settings GET observations. At the original top-level typed
InitialAdmission refusal, before any Main or physical canonical access,
the read waits on the common ordinary 1-second-through-minute policy and
its original cancellation token; no endpoint callback or mutation is
retried. The same actual localhost control passed (pending through
original phase, successful 200 after restoration). No POST or Load
completion/cancel behavior is changed.

Independent review identified a generation replacement gap after the
first wait and a late phase transition after an initially admissible
preflight. Both remain WIP: waiting may not acquire authority/recover a
replacement generation, and a late refusal must not be retried under an
already retained Main/physical lease. Add a clean pre-body original
settlement boundary only for proven read-only requests. Extended
actual HTTP tests now cover each affected GET independently, request
abort with an immediate non-waiting sibling and zero host physical
opens, genuine generation rotation during original wait, and the
late staged preflight-to-terminalProcessing cut. Their causal results
are separate; no browser-wide or new native live PASS is claimed yet.

The extended actual localhost set initially passed 5/7: the session,
settings, audio and joint-startup GETs each waited through the original
terminal owner, and the cancellation case proved zero host physical
opens plus a nonwaiting command-coverage sibling while the original
was still held. The genuine replacement case returned 500 instead of
409; the local late-preflight case had already serialized through the
physical Main guard and returned 200, without the typed-deferral hook.
That local case is therefore a positive serialized control, not evidence
of the suspected remote late refusal.

The replacement correction now reobserves the old existing generation
before a new Main admission even if the pending action has disappeared,
checks the active remote record identity before opening, and selects the
waited generation rather than bootstrapping a new one. The existing
bound pre-recovery generation verification is invoked before the outer
original read body; nested bound callers are not independently reverified
merely because their HTTP request waited earlier. The actual localhost
set passed 7/7: same-owner fresh 200s, cancellation with unrelated sibling,
exact G1-to-G2 replacement conflict and zero host physical opens, and
the local serialized late cut. Independent source review confirmed the
deterministic replacement fence. A further remote late phase fixture is
test-only: an actual admitted remote participant is held before the first
canonical physical open while the original staged owner enters
terminalProcessing. Its outcome must be measured before broadening any
pre-body wait; do not wait while retaining a Main or canonical lease.

The corrected remote fixture reproduced the late failure after native
remote Main admission: the original client claimed terminalProcessing
while an actual HTTP GET was paused before the physical opening gate.
The GET completed early with HTTP 500, without the deferral hook; the
original staged state and cleanup remained intact. The earlier fixture
that paused inside the opening gate was a harness deadlock, not a
causal product result.

The common session-operation admission now permits a marked independent
browser GET to relinquish that already-admitted participant only for an
exact typed pre-effect refusal. An unbound bootstrap loses eligibility
once its physical lease returns (before generation bootstrap), and the
waited route loses eligibility before the original endpoint body.
The remote refusal must have the exact original observed Failed close,
same generation and no closing/finalization debt. The entire original
scope unwinds before the existing 1/2/4/8/16/32/60-second backoff; a
fresh admission binds the waited generation before recovery. No body
replay, new cache, authority reuse, or wait with a retained lease is
introduced. Other callers and post-effect failures retain their
existing decisions.

Final official two-category regression passed all 8/8 cases, including
7 localhost cases and the actual native remote late transition. No
skips, duplicates, timeout or incomplete cleanup; total runner 69.053 s.
The actual remote GET remained pending, reached the deferral hook and
returned 200 after the original owner retired; guardian exit 0, ECHILD,
zero emergency signals, physical cleanup and original stopped true.
Integration build: 0 errors, 205 warnings, 247.09 s. Independent source
review passed. This qualifies the reproduced read-side cuts only; a new
strict full game/browser run and normal shutdown/cold Load still remain.

### New live gate-entrance starvation (WIP, 2026-12-28)

The fresh strict 8,000-history native Firefox run on a43c0ead reached its
first launcher in 33.415 s, toggled the independent reviewer, submitted
one actual player action, and retrieved the final prior record through
the real GM pager. The response was reserved/execution started exactly
once, but the work budget ended before actual acceptance, independent
reviewer publication or confirmed child/IO closure. Genuine 1, accepted
0; elapsed 680.878 s. Guardian reaped 23 with emergency cleanup 14;
normal shutdown remains unproved. Six initial HTTP completions were
200; the action POST did not return, so no final browser observation
qualification follows. Never replay this original action.

Two actual GM mutation helper waits are isolated from the sealed
physical index: PID 1832 remote Active to canonical physical open
126.028 s, while 109 other processes' physical opens completed; PID
2037 waited 125.117 s while 134 other opens completed. The last competing
opens were approximately one second before the original acquired. The
actual post-open recovery plus publication took only about two seconds
in each case. This is not one long-held physical canonical descriptor:
the earlier handoff protects the opened turnstile holder, but not the
original already refused on the turnstile itself.

A new real native owner scenario holds the *opening gate*, rather than
the downstream canonical descriptor, and pauses the exact original
sharing callback. Release the independent holder and admit a later
reader; the original must physically open first. Preserve both exact
remote close identities and unchanged original Main bytes. This is a
test-only source hypothesis until executed.

If causally reproduced, use visible per-occurrence scheduling intents
for the existing callback-authorized indefinite gate wait. A live
ticket requires its exact native owner-file descriptor and a separate
closed ready marker, never PID/time/contents as ownership. New
participants check the earliest eligible visible ticket before and
after opening the physical gate; if it precedes them, release the gate
before waiting. Hold the ticket only through original admission and
release it before canonical recovery/effects. Do not wait under a
queue-registration/probe lock; cancellation/process exit must unblock
the queue without replaying effects. Preserve exact path/handle
identity, existing 1/2/4/8/16/32/60-second cadence and existing finite
budget/one-shot contracts. A failed permanent metadata/authority check
is not a sharing retry. No new authority/cache, no new blocking gate
with the same starvation, no game timeout increase. Guarantee order
from visible ticket publication, not arbitrary strict fairness for
unpublished simultaneous arrivals. Independent source design agrees.

That targeted native RED completed with the *opening-gate* holder,
actual original sharing, both exact positive operation closes and
unchanged original Main; the observed order was reader → writer.
The official runner recorded 1 expected FAIL, 40.502 s, complete
owned-tree cleanup; guardian ECHILD, no emergencies. Thus the first
turnstile can itself be overtaken before admission.

The narrow queue implementation publishes an owner file with a held
native exclusive handle and then a distinct closed ready marker using
an occurrence-local monotonic sequence plus unique nonce. The fast
uncontended path uses fresh small runtime-directory checks, not a cache.
The actual sharing exception from a live earlier ticket is retained;
normal retired metadata deletion never transfers authority. A waiting
callback-authorized original holds its own ticket until canonical
opening; later callers recheck the visual queue under the opened gate
and yield the gate before waiting. Known retired-marker-only Windows
sharing during optional deletion is not a live owner; permanent or
identity failures remain refusals. A missing original owner with an
unchanged ready marker is abandoned; a different non-null owner or
replacement marker is never adopted. Added genuine multiple-waiter
order, cancellation, independent orphan, replacement and alias checks.
Final execution results are pending; no native Windows claim.

Final narrow source and test build succeeded (0 errors, 99 warnings,
217.58 s). Official `canonical-opening-gate-fairness` plus
`canonical-opening-fairness` passed 16/16, no skips/duplicates/timeout,
complete owned cleanup, runner 80.541 s. The actual previously failing
opening-gate scenario now reports writer → reader; the separate native
two-original scenario reports writer → second → reader. Both retain
exact successful original closes and unchanged Main bytes; guardian
ECHILD, zero emergencies. Original canonical-holder control and
legacy/one-shot controls remain green. The cancellation/no-stale-name,
independent-process orphan, ready replacement and alias checks also
passed. Independent final source review found no concrete remaining
normal retirement, cancellation or post-effect replay defect. Broad
adjacent, prolonged and new full runtime outcomes remain separate.

The implementation and narrow proof are saved at ec964d3845c98eb076a01ed12cc7667cff2b7dd4.
A further 45/45 official adjacent/heavy checks passed on its exact code:
ordinary contention policy 37, actual native bound read and overlapping
Main/canonical 1 each, prolonged Ready success/cancel 2, actual relay
target/witness/drift/malformed preflight 4. Runner 842.610 s, complete
owned-tree cleanup, no skips, duplicates or timeout. The held target
and witness retained their original inode for 75.079 and 75.247 s, with
115 sharing-progress frames each and one original consumer exit 0;
the drift control refused with original exit 1, while the malformed
source repair followed its existing qualified exit 0. These were
purposeful separate physical holds, not a new live GM acceptance.
The prolonged original Ready success held 75.112 s without a body
publication while occupied. Integration/browser live results remain
pending. No hosted CI or native Windows qualification.

### Retained closing operation under opening-ticket pressure (WIP)

The following fresh native browser check on a5d12bc9 reached its launcher
in 25.314 s and began the actual original terminal waiter, but reported
a generic game-loop failure before the GM relay dispatched a request.
One genuine player action, accepted 0, elapsed 154.662 s. No response
or reviewer was published. The last original client physical
SessionMutation released at 14:31:19.749 UTC, then no further client
physical open before the failure approximately 10–11 seconds later;
other reads continued. This localized the hypothesis but the actual
game-loop exception was not captured. Neither replay nor an increase
in the original game budget is justified.

An actual neutral remote Main test isolated the common closing route:
the body returned once, a distinct earlier writer had published its
live opening ticket, and the physical opening gate and canonical lock
were both otherwise free. The established operation's mandatory close
failed after 10.590 s with MainOperationContinuationException over the
actual sharing-derived CanonicalLockContention on the earlier owner
file. The observed original close retained Completed but
ClosingFailed=true; the writer completed, the body count remained 1,
and no live ticket remained. The original native guardian cleaned
without emergency. Official causal RED 1 expected FAIL, 36.041 s.

The narrow correction reuses the existing participating finalization
wait only when the exact original same-manager remote Main closing
frame is already acquired, still bound to the expected generation,
shares access with its retained original remote owner, and has no
independent/ambient physical or worker scope. Explicit caller-supplied
finalization progress retains its previous route. Ineligible local,
nested/ambiguous or metadata-only paths retain their existing behavior.
The earlier ticket retains queue priority; no closing mutation,
recovery, new owner, body replay or after-effect cancellation is
introduced. Existing exact finalization validator and generation
verification still run on the original closing lease. Final runtime
and fresh game evidence are pending. A fresh fixture will also enable
the existing dedicated game-loop failure diagnostic, without changing
the game budgets or prior original.

The first correction run proved the original close waited 14.005 s,
the actual writer opened first, and the closing original returned
Completed without ClosingFailed, but its later writer's own close was
still waiting when the neutral fixture's old 42-second deadline canceled
the observation. That is partial evidence, not full PASS. The test-only
fixture lifetime/deadline was increased to contain the intentionally
held interval plus the existing exponential waits; no product or live
game budget changed. The strengthened final native proof held the
earlier visible ticket 14.007 s, both originals completed normally in
physical writer → closing order, body count 1, no residual live ticket,
exact same original Main bytes and both observed close identities.
Guardian exit 0, ECHILD, zero emergency signals. Official 17/17
targeted/adjacent closing and portable Save-bound tests passed,
runner 119.978 s, no skips/duplicates/timeout or cleanup debt. Six
previous queue-specific cases also passed on the unchanged product
correction before fixture-only adjustment. Independent source review
passed, with the stronger non-overtake oracle implemented. Full new
browser game acceptance remains separate.

### Exact opening-ticket retirement wake (WIP)

Fresh strict ab on c4fb59e3 passed original launcher at 26.594 s,
read the 8,000-receipt GM history through the real cursor, and
executed one actual GM response with exit 0, child exit and IO drained.
The response child took 307.443 s. The 678.544-second overall fixture
ended before accepted game turn or independent reviewer packet; the
previous generic client failure did not recur (original failure
diagnostic enabled). Cleanup remains unqualified. No replay or
product deadline extension.

The sealed physical trace identifies 17 original command helpers:
active to first physical open 106.132 s aggregate (maximum 8.748),
body physical disposal to finalization open 130.701 s aggregate
(maximum 15.089), actual own physical holds 38.815 s. Of the 236.833 s
wait intervals, 51.667 s overlap observed other canonical physical
holders, leaving 185.166 s not covered by those observed holders.
This is not an assertion the opening gate was continuously free,
but it isolates substantial scheduling time rather than write work.

The actual native two-ticket performance control held the first
original callback, allowed the next to reach its fourth actual
earlier-ticket scheduling refusal (not a keepalive pulse), then
released the first. The retained first ticket retired, but the next
opening-gate entry waited a further 6.985 s. Both exact original
closes, first → next physical order, unchanged Main and no residual
ticket were proved; guardian clean. Official expected RED 1/1 fail,
47.831 s. This isolates the missed queue-retirement interval.

The new optional native notification is restricted to the exact
earlier live ready marker. It subscribes before the existing original
callback, verifies the same marker identity after subscription and
on notification, and wakes only for confirmed retirement. Event
handlers signal scheduling DATA only; unrelated events, unchanged
markers, missing notification support and overflow fall back to the
same timer. Actual physical gate/canonical sharing still uses the
unmodified 1/2/4/8/16/32/60-second retry cadence, independent of
logical queue scheduling. No grant, new owner, physical lock retained
across waiting, cached authority, effect replay or extra polling is
introduced. Added exact first-retirement-to-next-gate timing,
unrelated-deletion, forced timer fallback and cancellation controls.
Official final Unit GREEN: 20/20 passing across four canonical
opening categories (three new wake/fallback/cancellation cases,
six queue-fairness cases, one original-finalization case and ten
legacy opening cases), zero skipped/duplicate, complete owned-tree
cleanup. Both independent native wake controls retained first → next
physical order, exact original closes, unchanged Main and no live
ticket. The exact observed retirement-to-next-gate gap was 0.000009 s
with notification (not a general latency guarantee), compared to
6.496 s forced timer fallback; unrelated deletion did not wake either.
Build: 0 errors. Fresh actual game and native Windows remain pending.

### Fresh AC real browser run and original idle inspection pacing (2026-12-28)

Exact checkpoint `3bc6ca8a` and 51/51 related integration checks passed
(seven local browser read, eight original refusal, one actual remote
read, 35 terminal wait/diagnostic, no duplicate/skipped/timeout).
A fresh native Firefox session used actual FIFO/native-lineage relay,
one player action, explicit false → true independent-review setting,
and an 8,000-record cursor history. The prior receipt reassembled from
two fragments, 58,802 bytes, exact SHA256. One actual GM response child
completed exit zero with child and I/O closure in 162.214 s, versus
307.443 s in AB. Its 17 helpers had 40.333 s active→first physical
open plus 64.314 s body-disposal→finalization-open (104.647 total,
previously 236.833); own physical holds 28.401 s. These are observed
matched-stage timings, not a guarantee of universal seconds saved.

The fresh independent reviewer published one PASS, received with the
same packet and verdict hashes, all 23 documents/sections, four hidden
world events and nine canonical effects: clock 1921→1926, unchanged
player location, NPC movement/activity, threat and faction activity,
no public disclosure of hidden knowledge. History 8,001 and story
rows 41,42 were present; one turn-42 autosave had 108 archive members,
CRC pass, exact story, ten world files and mutual absent NPC inventory.
The strict fixture nevertheless timed out waiting for the fresh player
prompt after 691.564 s; accepted=0 by that oracle; pending request,
snapshot/authority and original terminal-ready marker were not retired.
Guardian reaped with 13 emergency signals; no normal shutdown or Load
qualification. Do not replay the original action or count this as a
complete accepted live journey. Raw evidence retained privately, not
published.

A confirmed extra source of idle contention: in the actual original
browser terminal wait, every successful no-ready inspection repeats the
full signed original scope, physical acquisition and exact close, with
500 ms fixed delay. A new actual staged original test performed four
real scoped inspection leases, published only the matching terminal
error on the fourth, and proved unchanged generation, exact original
cleanup and no turn advancement. The requested progressive spacing
was RED: actual gaps 0.661/0.710/0.756 s. Initial fixture failures
before any inspection were preserved separately (stale checked-in
storage-access projection); current fixture establishes the existing
canonical client projection before staging.

New narrow browser-only idle cadence 1/2/4 s capped at 4, calculated
only after the whole successful idle inspection including original
close, with fresh time and clamp to existing health/terminal deadlines.
Due deadline starts next actual Ready-first check without sleep; it
does not establish a terminal outcome. The nullable busy timeout hint,
console 500 ms, original ownership and fresh integrity checks, physical
sharing backoff, cancellation and task join remain authoritative. No
new cache, owner, locks or uncertain replay. Added actual RED/GREEN
and 11 deterministic cadence/cap/deadline controls. Independent source
review PASS. Official GREEN: 12/12 new (actual original inspection
gaps 1.214/2.120/4.184 s versus RED 0.661/0.710/0.756, exact original
error settlement/cleanup and deterministic 11 cases), plus 35/35
terminal wait/diagnostic controls, zero skipped/duplicate/timeout and
complete owned-tree cleanup. Build 0 errors. Fresh actual game pending.

### AD live isolation and upstream raw source proof work (2026-12-28)

Exact runtime `85272cd6`, new native Firefox original with the same
8,000-receipt cursor input, one player submission and one actual GM
response child exit zero/child and I/O closed in 150.655 s. Daemon
observed terminal success. The strict native journey nevertheless
failed after 653.062 s: original status RPC returned no connector
completion/request-write marker before its outer 60 s observation
expired. No independent-review queue or accepted story/autosave;
candidate history 8,001, original terminalProcessing request/snapshot/
authority/Ready remained. No replay or cold Load; guardian emergency
cleanup does not qualify normal shutdown. The final sealed trace
corrects the interim observation: the same original PublicationReadQuiescence
lease 762 opened then was granted after 108.661 s, disposed normally;
the next lease also granted/disposed. This is not a permanent lock
and it does not prove the separate FIFO connection-delay cause.

Isolated unhooked production reader 8,000-record browser-client fixture
(no external GM/relay; fixture reviewer) passed with one accepted
turn at 134.223 s, terminal→accepted 117.453 s; collector complete,
717 acquisitions, zero contention, no dropped rows/windows or failed
accounting. 775 full original physical proofs accounted for 69.927 s
raw wall work: snapshot hash 27,031,411,000 bytes and rollback authority
27,031,045,975 bytes, not unique data. Of 79.124 s inclusive preflight
work, the selected upstream raw region had 88 physical proofs (22
per original admission/recovery origin). The timing sums overlap; no
claim that eliminating a count guarantees an equal end-to-end speedup.
A separate real native FIFO control observed four independent status
responses and separate shipped diagnostics during a 75 s held canonical
original; no connector failure, exact original close/Main, no emergency.
This rules out the simplest canonical-occupancy-only theory for that
control, not the historical failure. The exact pre-grant PublicationReadQuiescence
variant and deliberately absent-peer handshake control are separate
qualification pending. Early fixture mode/admission failures preserved.

Matched 2,000-receipt actual client baseline reached the same exact
accepted story, receipt, reviewer fence and cleanup; only the declared
proof limit failed (88 > 70, 66.174 s). The narrow upstream prefix
combines exactly five existing pure read/issue validators: critical
raw state, NPC core, NPC activities, faction core and raw faction
materialization. Location accepted-plan allocations, item/spiritual
registries, mutations, external reviewer and other effects remain out
of this bounded read section. No new cache, source authority or lock
class. Existing browser-processing World/GameState read reservation
provides actual open, exact tuple/current owner, full end proof, debt
checks and close, with ordered returned issues only after successful
close and owner check. Existing borrowed lease/console/mutable-source
hook paths remain scalar. The shared validator snapshot override uses
the existing WorldValidationInvocation monitor and active guard;
competing admitted routes refuse, an attempted withdrawal invalidates
the result, final validation and release are atomic. No cache key,
retention or invalidation outside this one actual owned read; no stale
successful proof permits subsequent publication.

Final exact source isolation 4/4 PASS with passive diagnostic counters:
malformed NPC sidecar yields identical ordered issues, observed paths,
original filesystem bytes and owner; both execution orders 88→5 full
proofs within this prefix, mutable-hook fallback 88→88. The new
validator guard refuses conflicting reservation/replacement and
invalidated withdrawal at atomic completion, leaves no residual scope.
Final official matching 2,000/8,000 unhooked standard reader profiles
2/2 PASS, accepted story, receipt, exact original/fixture-reviewer
fences and normal fixture cleanup. Full upstream raw proofs 88→33
in each; 2,000 total 61.091 s versus baseline 66.174 s. Full 8,000
elapsed 121.353 s versus 134.223 s, 703 vs 717 acquisitions, 720 vs
775 complete physical proofs, no contention or dropped diagnostic
rows/windows; snapshot+rollback bytes 50,225,765,040 vs 54,062,456,975
(3,836,691,935 fewer bytes). Physical verification raw wall work
59.647 s versus 69.927 s. This is actual source-client fixture evidence,
not native independent reviewer/whole game completion. Adjacent eight original reservation guard categories 33/33 PASS.
Precise native controls 2/2 PASS with compiled source PDB joins:
(a) actual explicit PublicationReadQuiescence pre-grant original body
held 75.000260941 s; four independent FIFO status responses
0.075/0.055/0.070/0.064 s and shipped diagnostics while body pending,
exact original read/close/Main, clean guardian zero emergencies;
(b) actual ticket-only native endpoint with no peer, existing internal
five-second cancellation settles within bound despite an outer 60 s
request, exactly one atomic ticket, no application request or replay,
exact local cleanup. These controls do not reproduce historical AD
connector unknown; no change to FIFO behavior and no universal race
claim. The next production-like comparison explicitly disables only
optional high-volume synchronous physical trace, retaining original
actual game/GM/reviewer/acceptance/owner/lifecycle/normal shutdown
oracles and strict budgets; physical trace qualification is separate.
Intermediate mixed-root collector packaging failure and stale source
compile failures preserved; final compiled engine/support/fixture source
hashes verified in PDBs. Independent final source review PASS. Raw
evidence remains private/local; no hosted CI dispatch.

### AE production-like diagnostic comparison: terminal completion still open

The next fresh actual Linux FIFO/Firefox run used the original 45/660/720 s
driver bounds and actual independent reviewer, with only the optional
high-volume physical trace disabled. Its actual launcher took 18.289 s;
one original GM response executed once, child exit 0/IO drained, 128.265 s.
The GM read the actual 8,000-receipt cursor and reconstructed the 58,802-byte
last prior record. The independent reviewer read all 23 sections, returned
PASS for four hidden events and nine canonical effects, and the exact
verdict was received through the relay. Story turns 41/42, 8,001 living
receipts and one CRC-valid autosave (2,179,134 bytes) exist; archived story,
living history and checked world files agree byte-for-byte with the live
files. However, the original player prompt never returned before the
unchanged deadline (675.651 s driver result, genuine action 1, strict
accepted 0, emergency cleanup); original pending player action remains
terminalProcessing, request/manifest/authority and all 98 snapshot files
remain, while all 97 rollback files and ready signals are absent. There
is no normal shutdown or cold Load qualification and no replay. Disabling
the physical observer alone did not resolve finalization; the client
collector did not export a completed window after emergency termination.
No new lock cause is established by those observations.

The previous matched 2,000/8,000-receipt client fixture explicitly disables
autosaves (its autosave marker segment is under 1 ms), so its acceptance
profile does not establish the cost of the real autosave-enabled tail.
A separate standard-reader fixture with real autosave, exact archived
story/history and original cleanup is the next controlled comparison;
no reduction of original owner/authority checks or limit increase.

The new same-profile 8,000-receipt actual-autosave fixture passed 1/1
(official selected case, no skip/duplicate, complete owner cleanup).
It verifies one real autosave, archived story/history exact length and
SHA-256, and absent original pending action/request/snapshot/authority.
The complete collector shows 705 acquisitions, zero contention, terminal
return to accepted receipt 119.716 s; real autosave 3.272 s,
incarnation check 1.316 s, rollback cleanup 5.141 s, terminal-artifact
cleanup 8.453 s, accepted receipt and recovery 0.649 s. The prior
autosave-disabled 8k profile was 703 acquisitions, terminal return to
accepted 105.751 s. This is a bounded client-only comparison (fixture GM
and reviewer); enabling the real autosave alone does not reproduce the
native live timeout. Next isolate competing external admission and
original tail progress with bounded low-volume observations instead of
repeating the same full live run or changing game deadlines.

For the next external comparison, add bounded DEBUG-only original terminal
milestones to the existing owned profile collector. An explicitly separate
milestone nonce must match the validated profile nonce; default/release
routes emit nothing. First known marker per bounded window only, plus
lexical start/close; immutable process/window/request/action/generation/tick
and UTC observation (no game data). In a late window the request can be
unbound before its genuine binding, so correlate by window/action/generation.
Capture follows existing outcome bookkeeping, emits outside the collector
gate and isolates both construction and sink failures. Synchronous optional
terminal output is not claimed timing-neutral. Six precise terminal cleanup
marks distinguish entry, ready removal, request removal, snapshot removal,
training cleanup and contract cleanup; they observe existing completion only.
Lexical finalizer-closed is not proof of actual outer Main closure. Preserve
the unchanged work deadline and correlate observed terminal bytes to actual
driver elapsed to quantify remaining budget on entering cleanup.
Test-first missing-sink RED (14 unit passes, 1 scoped failure), final
diagnostics 18/18 PASS including explicit opt-in/mismatch, deduplication,
sink failure, late request binding and actual original late/Meta controls;
exact compiled PDB source checks and independent final source/derived AF
review passed. No gameplay, release, timeout or ownership change. The
next fresh profile requires the exact owned milestone nonce and keeps the
physical file observer disabled; raw evidence remains private/local.

### AF: exact remaining budget and daemon idle-deferral cadence

The new opt-in marker-enabled 8,000-receipt real-autosave fixture passed
1/1, all 29 emitted marks agreeing exactly with the collector's nonce,
process, window, request/action/generation and ticks. It retains exact
archive story/history and complete original cleanup; 705 acquisitions,
zero contention and 107.631 s terminal return to accepted receipt.
No timing-neutrality assertion.

Fresh AF actual browser/GM/independent reviewer on 9622fe61: one GM child
completed successfully in 117.148 s and the detached reviewer PASS was
received (23/23 sections; four hidden events, nine canonical effects).
The actual observer joined the original request marker bytes to driver
elapsed: terminal wait returned at 302.029 s, reviewer began at 392.793,
reviewer finished at 452.441, story at 495.290, QTE finished at 502.335,
autosave at 507.999, accepted-artifact cleanup began at 509.163, leaving
150.837 s in the unchanged 660 s work bound. No backup-cleanup-finished
mark arrived. The strict run failed at 673.965 s (one action, zero
strict accepted, no normal prompt/close), after confirmed real story
41→42, history 8,001 and CRC-valid exact story/history in one autosave.
All 97 rollback members and 98 snapshot members, pending request,
manifest/authority and ready signal remained. This locates the stall in
the original rollback cleanup path with substantial remaining time; it
does not prove a particular I/O exception or file holder. No replay,
partial cold Load or success claim.

Concurrent daemon evidence: 264 original before-Main typed idle deferrals
(75 after the cleanup marker, mean interarrival 2.194 s). Each actual
new helper launched to observe a still-busy phase. Original terminal
handoff had already returned an observed exact original close; no retry
of the GM. The real native preparing/staged RED independently exercises
the actual serial-loop assignment, authentic current owner and real
before-Main deferrals with a deterministic cadence clock. Seven genuine
helper calls instead of three; one subsequent real staged owner read
(8 total), prior heartbeat and exact staged/request bytes unchanged,
clean guardian zero emergencies. The other two category cases passed.

Narrow daemon-only advisory pacing now skips only repeated typed idle
deferral until due (1, 2, 4, 8, 16, 32, 60 s and capped thereafter),
returns the existing one-field deferred sentinel instead of an absent
observation, and allows at most one early coalesced watcher hint per
continuous deferred streak. A fresh nondeferred read returns actual
data unchanged and clears the wait; genuine errors clear and propagate.
Other repair/QTE/protocol/heartbeat and graceful stop checks retain the
existing serial loop cadence. No retained successful observation, fresh
authority substitution, physical retry, or uncertain-command replay.
Actual native GREEN 3/3, three genuine helper calls and a fourth after
fresh staged hint, identical owner/status/pending evidence and clean
guardian zero emergencies. Deterministic policy controls cover all wait
steps, cap, unrelated repeated hints, refresh and exact original failure.
This proves redundant observer calls are reduced; their causal effect
on the rollback stall remains unproved. Continue with specific rollback
admission/body/close observation before another native comparison. Raw
files remain local and hosted CI is not dispatched.
Official serial idle policy/heartbeat/late-original-reply controls 14/14
PASS, exact compiled test PDB join, no skip/duplicate or owner-cleanup
failure. Independent final source review PASS.
Related selected-pending and original terminal cohort controls 19/19 PASS.
The seven-path bounded daemon pacing checkpoint was published and verified:
702340431d7ec42fcc9121f89d39269077b8f48a.

The next exact 8,000-receipt real-autosave fixture has ten additional
DEBUG-only first-occurrence rollback cuts, including initial original
proof, authority verification, inventory verification, caller-owned lease,
batch/body return, and release. The RED accepted the actual fixture and
matched the archive/cleanup, failing only missing cuts. GREEN 1/1 with
complete original cleanup, archive equality, all 39 terminal marker
nonce/window/identity/tick joins exactly matching collector (705 acquisitions,
zero contention), exact compiled source PDBs, independent source review PASS.
Measured fixture from cleanup begin: allow proof 0.204 s (original
0.082, authority 0.041, inventory 0.082 rounded), subsequent lease
0.647 s, batch return 3.569 s, body return 0.172 s, immediate observed
lease release; entire rollback cut 4.597 s. Batch/body return is not
proof all members were deleted, and a returned owned lease release
does not certify original Main closure. Marks observe the current ordinary
route, not a universal ordering for alternative repair/late/cancel routes.
No production permission, storage behavior, retry or deadline change.
This distinguishes the stalled AF subphase on the next fresh actual run;
no claim that the daemon cadence alone resolved rollback.
The immediate adjacent cleanup/ordering/recovery selection passed 25 of
26 cases. One existing competing-request test refused before its intended
injection (assertion injected=false). The checked-in FileSystemExample
lacks the now-required client-owned effective storage access state;
the actual baseline diagnostic confirms
mortal_location_storage_access_projection_mismatch. Correct only the
fixture's derived projection via the existing canonical builder before
queueing (no production or validation relaxation). The exact competing
request cut now executes and the original three assertions (competing
bytes, preparing original and authority retention) pass. Re-run decoded
state controls 8/8 PASS, including original owner/competing-request
controls; exact PDB source join and owner cleanup. Preserve the original
failed test result separately; no new gameplay acceptance claim.

### AG: required staged observation, not just sparse optional polling

The next fresh AG actual browser/GM run on fe3e7117 reduced repeated idle
process creation but exposed the adverse one-shot admission path: an
actual staged request remained from 18:38:54 UTC; deferred-after-Main
observations continued at 18:39:07/39:41/40:43/41:44/42:46. The original
pending observation eventually succeeded at 18:43:47.812; dispatched
18:43:58. One actual GM response executed child exit 0/IO drained in
130.195 s, but terminal wait returned at 611.879 elapsed with only
48.121 s left, audit slice at 655.603 with 4.397 s left. Strict failed
689.845 s, genuine1/accepted0, no independent reviewer packet, story41
only, candidate history8,001, no autosave, original terminalProcessing
and 97 rollback/98 snapshot members retained. No replay, no normal prompt/
shutdown/Load claim. This is insufficient time before rollback, not a
new observation of the previous rollback subphase. Raw evidence local.

Real native targeted RED: with the actual staged original, an
independent native canonical descriptor held 12 s (second constructor
actually refused), the first genuine daemon helper returned a deferred
reply at 537.6715 ms; after release a separately observed fresh helper
returned exact staged selection. The clean guardian and original
pending/heartbeat/request/owner evidence remained unchanged. This
reproduces the required-observation one-shot mechanism, not a claim of
the entire AG delay's unique cause.

The fixed idle observer may now privately retain exact staged evidence
only from its already successful, original full top-level preflight
and actual matched owning remote Main grant. Optional/absent/queued/
repair or browser-phase refusals retain the previous one-shot path.
Reuse the common independent physical opening/canonical wait on the
same original, validate exact current child owner/generation and
revalidate the same staged pending tuple in the existing child
preflights, not a new authority or cached success. Only a reconstructed
exact same-action staged→terminalProcessing transition (including its
validated repair proof) yields before-effect deferral; foreign/missing/
changed selection cannot be adopted. Exact pre-effect intent-probe busy
still defers as in the original. No mutation/command replay or general
phase-bypass. Real native final GREEN 4/4 (required staged+three prior
heartbeat/phase controls): first required observation returned once
after 15.764 s with actual opening gate physically denied across
three spaced probes while independent holder held. Exact current
staged key/generation returned and original evidence preserved, clean
guardian zero emergencies. No indefinite-wait/graceful parent stop
or full native game claim from this control alone.

The main loop additionally treats a new visible pending-path edge as
a scheduling hint only, not action/generation/ownership or pending
DATA. It can reset background delay once per continuous deferred
streak even if the generic hint was already spent (unknown stat
does not clear presence); repeated/noisy edges cannot reset again.
The actual required helper freshly authenticates its selection.
Deterministic policy RED actual13 vs expected14 calls, final control
16 calls passed including generic+pending separate latches,1→60 cap,
fresh reset and original error; native mode8 consumes generic preparing
hint then uses actual fresh pending-edge hint, four real preparing
probes and fifth exact staged read. Exact compiled PDB source joins
and independent final source PASS. Next isolate legitimate phase
retirement, foreign selection and cancellation under actual original
wait before further fresh native live. No hosted CI/raw diagnostic
upload, Main branch integration or issue closure.

### Native staged observation retirement controls — 2026-12-28

Test-only follow-up to 901d1413; runtime is unchanged. Official
`gm-daemon-staged-observation-retirement` selected and passed all three
native cases (35.423 s runner wall, zero skipped or duplicate cases):

- Legitimate original transition through actual browser terminal claim:
  exact original remote operation closes Cancelled before any selected
  DATA is returned. Its terminalProcessing identity remains intact.
- Actual independent canonical descriptor held and opening gate busy:
  cancellation of the original token while still held closes the exact
  remote operation Failed without DATA; gate releases before the
  competing descriptor, not after a retry or a second observation.
- Test-owned foreign queued slot replacement during original wait:
  refuses changed slot, closes exact original Failed without DATA,
  preserves competing bytes; fixture restores only after helper exit.

Each case independently verified the unchanged original request,
manifest, authority and Main evidence appropriate to its phase, actual
remote close, clean native guardian/owner stop and zero emergencies,
with no uncertain original or publisher/operation/cleanup failures.
Exact compiled integration PDB matches the final test source. These
are bounded actual GameEngine/Bridge controls, not a whole game turn,
GM relay acceptance, graceful parent SIGTERM or cold Load proof.
No production changes, no broader application of retry policy, no
hosted CI or raw diagnostic upload. Next: independent fresh long-history
browser/relay turn with actual GM and reviewer, then terminal closure
and cold Load only from its own verified success.
Adjacent official Unit selection also passed 34/34 over six categories
(139.336 s runner wall, 18 min bound, no duplicate IDs, full
owned-tree cleanup); build 0 errors. Covers required/optional idle
observation, pacing, original reply, active Main, selected pending and
terminal wait cohort. These controls do not replace the native turn.

### AH live browser / 8,000-history checkpoint — 2026-12-28

Fresh exact bba2eb28 source checkpoint and unchanged 901d1413 runtime;
32,303 source / 1,059 output pins, deployed daemon/launcher byte exact,
113 frontend files each. Real Firefox and Linux FIFO/native-lineage,
reviewer ON, no API or hosted CI. Original session
`seeded_live_mortal_9e715c541e3e4097b6763a4c565684e0`, original turn42
`b4e9a960f5f14ebf9985b5f97fa5d1b1`; authenticated staged observation
selected at 19:28:22 UTC, real daemon turn logged 19:28:33. Actual GM
queue at ~19:29:34 and actual cursor proof of 8,000 entries, ord7998
and two fragments of ord7999 (58,802 bytes, exact SHA256
93d4ff3cc1754df15dbed220c253bed912a3276d161de0d9580b51510ab2a1c3).
One current report/GM response: 4 events, 9 canonical effects, 13 writes,
exact original execution exited 0, child exited and I/O drained. The
native terminal handoff retired its original daemon operation after a
read refusal during the current diagnostic: exact same pin/outcome,
reply/stderr joined, close observed, no uncertainty and error count 0→0.
No duplicate/replayed dispatch or accepted-turn claim from these guards.

Independent review PASS 23/23 documents/sections, 15 findings, both
original history fragments reconstructed on each required role,
canonical NPC task/movement, threat/location change and faction project,
clock1921→1926 with unchanged player location; actual matching verdict
receipt joined. Exact original reviewer-finished At525.76 and closing
fence finished At526.94 of 660 s work budget. No later finalization
marker. The original client unexpectedly exited with signal 9 at ~625 s,
before the budget and cleanup; harness recorded elapsed640.810 s,
genuine1/accepted0, guard echild=true/driverExit1/emergency13, no guardian
deadline. No normal prompt/terminal, new story row, autosave or cold Load.
Candidate history8,001, story still41, 97 rollback and 98 snapshot
members retained. Signal origin is not established (memory pressure is
a hypothesis, not a conclusion). Raw evidence retained locally with
2,621 exact archived file hashes; no raw upload or old request replay.
Next isolate post-audit client allocation/latency with real process
resource measurements and exact phase observations, distinguish physical
file contention from resource exhaustion. No new runtime change or
whole feature acceptance from this record.

Archive readback further narrows AH: progression_schedule was committed
at 19:35:43.1227503 UTC, current1926, world/faction anchors1920, both
pending counters0, submitted progression report absent. The subsequent
post-validation materialization/presentation path is not yet localized.
Test-first diagnostics will distinguish successful audit callback return,
repair cleanup, progression, accepted command cleanup, refresh, initial
presentation fence, response building, materialized validation and final
presentation acceptance. Existing bounded DEBUG-only nonce/window marker
sink and no new product authority or timing limits. Native fixture's
existing five-second owned process samples also retain selected numerical
RSS/HWM/anonymous/virtual KiB, system available memory and optional visible
same-namespace cgroup-v2 group memory/event counters (absent remains
unknown, not zero). This is diagnostic DATA, not proof of a PID-specific
OOM kill. No extra access retries or external destinations. No caching
or change to retained audit evidence until measured cause; current
exact authority and closing verifications remain unchanged.
The true 8k autosave fixture RED failed only after accepted story/archive
and cleanup assertions, because the requested additional marker was
absent (145.520 s runner, cleanup complete). Final DEBUG-only GREEN
1/1 (149.782 s runner, 0 duplicates or skips, full owner cleanup,
0 build errors, exact changed-source PDB joins); 51 original window
markers now include the 12 new phase cuts in order. In that fixture,
closing fence → actual audit gate 0.008 s, progression finished at
51.667 s from terminal return, command cleanup 51.935, refresh 53.886,
initial presentation 54.176, response 54.984, materialization began
63.271 and finished 78.550, final presentation78.889, story79.835,
autosave89.780 and accepted receipt105.969. These are actual single
fixture observations, not a latency guarantee or native OOM diagnosis.
Independent source review PASS; Python inert controls reproduced missing
metrics/nested mount RED and passed selected numeric/missing fields,
matching namespace, path/overmount refusal and no-follow metric leaves;
real owned child sample joined exact PID/start ticks and RSS/HWM. The
old inert actual-pump fixture failed on HEAD due to absent console
attribute; test-only console=None restored it, all adjacent inert
controls pass. No product behavior, guard, timeout or replay change.
Next fresh AI native comparison only on exact green remote; no earlier
request reuse or claim of whole feature acceptance.

### AI native memory sample — 2026-12-28

Fresh exact fb5910db diagnostic-only source, 32,303/1,059 pins and real
Firefox/FIFO. Current request `eeec1ecafda7428182d03ee001876bc4` in
`seeded_live_mortal_4685fbabee6a4dbbbe4a2790f67d82b3`; actual GM cursor
8,000 entries, required fragments exact, one response (13 writes, four
events, nine effects), executed once exit0 with I/O drained. Native
terminal wait At305.92, processing owner306.92, ordinary audit slice353.34.
No audit original-fence entry or actual reviewer packet appeared. Client
remained alive through At622.974. Strict failure626.863 s: status RPC
c634f7e9... began At539.315, reported unknown at599.825, no replay or
normal owner closure/accepted prompt/Load. Original consumer still
owned on cleanup; guardian emergency13, echild=true/driverExit1, its
own deadline=false. Candidate history8,001, story41 only, no autosave,
97 rollback/98 snapshot retained. Progression schedule still equals
signed original, report remains. This is an earlier stall than AH.

Actual original client PID20/start9627367 sampled HWM2,234,020 KiB,
RSS max2,232,936 KiB, RssAnon max2,155,420 KiB. RSS increased from
503,612 KiB at307.690 to ~2.1 GiB at352.834 and remained near this
level through last original sample622.974 while system MemAvailable
was roughly1.28–1.34 GiB with zero swap. Visible cgroup event counters
unavailable; no process-specific OOM kill evidence. Earlier status
helper phases took 0.05 s, then 5.715/31.457 s; the final status read
completed in3.04 s, connector began at4.362, connect began7.572 after
the initial phase and there was no connect-finished. This is an original
observed transport uncertainty and multi-phase slowdown, not proof of
a new sharing violation. Raw evidence and exact resource summary local,
2,597 regular archive members verified, no raw upload.

Next: no blind repeat. Use already completed exact 8k profile to isolate
high byte-read/self timing phases; add bounded managed-heap/CPU and
pre-review validation phase measurements under the same owned diagnostic
scope, then a focused real client fixture with controlled memory pressure
and exact no-contention/authority evidence if appropriate. Preserve every
fresh signed proof; reduce provably repeated stable DATA/allocation only
once measured. Distinguish host resource pressure, expensive validation,
and logical/physical wait before changing retry or runtime behavior.

Measured 8k fixture source-proof totals (collector self-time, observed
read bytes, not whole-validator cost) were browser terminal 36.486 s /
12.731 GB and accepted-validation loop 19.717 s / 7.987 GB; this includes
mandatory original proof reads, which must not be cached by path or
weakened. One separately testable heap path immediately after the slice
is generic `ValidateJsonIntegrity`: it enumerates ordinary JSON (including
living-world history), reads the entire decoded text and builds a whole
`JsonDocument` only to discard it. Hypothesis: this is an avoidable large
allocation under native simultaneous load, not yet proven to explain AI
or AH. First test the actual isolated JsonIntegrity selector with a
32+ MiB small-record document and GC allocated-byte bound plus exact
syntax/encoding/late-error and occupied-original parity. If RED confirms
avoidable allocation, keep the existing enumerated original/ordinary
contention open, exact path validations and full consumption. Use a
single streaming syntax check (no retained DOM, no result cache) with
same default JSON options, existing UTF/BOM text decoding and all-space
semantics; carry actual partial token, grow from actual bytes only,
no save-file size limit. If syntax fails, continue draining the same
stream and verify original before reporting the JSON error, with no
replay or suppressing later read/path failure. Existing specialized
receipt, owner, domain and integrity checks unchanged. Compare measured
allocations and fixture phase before any new native full attempt.

Actual exclusive JsonIntegrity RED measured 255,662,296 allocated bytes
for 35,190,031 source bytes (11 other syntax controls PASS). Initial
streaming GREEN measured 1,022,984 bytes on that exact document;
49/49 official adjacent/targeted cases, including actual held-original
and same-name replacement, late I/O precedence, byte preservation and
error message equivalence. Independent review identified a separate
large-token quadratic rescan risk: same .NET8 isolated reader with
scan observer offered 8,602,517,506 bytes in 2,050 parser calls on an
8,388,610-byte token. Geometric accumulation corrected that to
17,793,026/10, but the next actual official allocation check revealed
small-token spill churn (69,005,056 allocated; other 56/57 passed).
Final narrow adjustment parses ordinary short remainders with the next
text chunk, reserving geometric accumulation for a substantial carried
token. Isolated .NET8 control: same large token offered20,963,330/13
(<4×), same 35,190,031-byte small-record file allocated954,456 and
offered35,468,631. Seven malformed split-error controls match exact
JsonDocument message/line/byte. Final official gate repeats both
categories; no publication before verified result. Independent review
confirmed no new owner/permission or release checks. Next compare
the exact previously built 8k actual autosave fixture and final runtime
with sequential five-second process resource observations; this is not
a claim that the generic syntactic scan alone accounts for the native
stall. No raw upload or extra hosted tests.
Final official two-category gate: 57/57 PASS (22 targeted + 35 phase
selection), 53.853 s runner, zero duplicates/skips and complete cleanup.
Actual selected scan allocated1,025,272 bytes for the exact35,190,031
source bytes (99.599% below RED); giant token offered20,963,330 bytes,
13 calls, <4× original. Exact compiled source PDB hashes and final
independent source review PASS. Actual occupied-file waits and replacement
refusal, deferred invalid syntax vs late I/O, BOM/UTF16/UTF32, Unicode
whitespace and exact split error coordinates passed. No new file-size
cap or cached validation success. Next matched old/new actual client
fixture, not a broad acceptance claim.

Sequential matched no-hosted 8k actual client/real-autosave fixture
comparison after the streaming change (same structured fixture GM and
reviewer, same exact profile/markers, old runtime DLL f16c8215... vs
new 75ee1e4c... joined current compiled source). Both original tests
PASS1/1, real archive story/history byte-exact and complete original
cleanup, 705 acquisitions / 0 contention on each, no skips or duplicates.
Baseline largest exact owned dotnet process PID191/start9832290 sampled
HWM3,110,236 KiB; current PID232/start9860055 HWM2,713,376 KiB,
396,860 KiB lower (12.76%). Minimum observed system available memory
2,399,768→2,762,040 KiB. This is non-atomic five-second owned process
sampling, not managed peak or an OOM attribution. Terminal return to
accepted receipt110.485→104.297 s; slice23.271→21.755, audit original
fence started46.204→45.719, materialization67.755→65.442 start and
85.705→79.639 finish, story87.222→81.349, autosave95.860→92.760.
Whole official runner wall148.273→150.306 s (slightly longer; no
whole-run speedup claim). Both source/PDB joins and strict byte oracles
passed. This bounded pair justifies keeping the reduced memory path;
not a claim it resolves all native stalls or SIGKILL. Next fresh actual
native diagnostic comparison with unchanged original work budget and
same exact GM/reviewer/closure requirements; no old request replay.

### Subsequent actual loaded 8,000-record browser turn and cold Load (2026-12-28)

One fresh, strictly qualified native browser phase AJ on runtime d2caa715
(client DLL SHA256 75ee1e4c86cbe91b3b24d121fde30163627f3d67b18ee059bac47be6904645cd)
completed, not a replay of AH or AI. Actual Firefox submitted one ordinary
Mortal action, actual Linux native-lineage/FIFO relay executed the authored
GM answer once (request 275dca2df80348a5a610e008c5aeedc6; child exit 0,
I/O drained). GM and independent reviewer both used the real paged history
transport (8,000 prior records; exact last-record fragments reassembled).
Independent actual review PASS, 23/23 detached documents and 15 findings,
with its received verdict bound to the original review digest. Four events,
nine canonical effects and thirteen declared writes include captain task,
courier movement/activity, location threat/forest state and guild project/
agenda. Original player location unchanged; clock 1921→1926, one due world
and faction cycle each. No extra GM execution or accepted player action.

The strict driver recorded one action/one accepted turn 42, exact original
story append, one receipt (8,000→8,001), accepted world pins, actual autosave
and same-browser player control. Driver wall 607.054 s including human-role
authoring/review; client, bridge, daemon, web and browser-sidecar exit 0,
relay closure, restored terminal, independent guardian echild=true with
zero emergency signals and no deadline. The original client sampled
HWM 2,325,848 KiB and max RSS 2,293,056 KiB; this is non-atomic owned-process
sampling, not managed peak or proof of earlier SIGKILL cause.

Separate real cold Load on that exact autosave:
SHA256 6f9bb11775d83ec04074b7265583433b8b0c3c8e59ebd1e2908299edb8d72131;
loaded exactly 8,001 receipts, final fingerprint
sha256:6f9c4a0c197a7f1ceec864a71c46b46d31d8d41adff24d09e6ba0737cab77aeb,
world and history SHA pins all matched (including absent NPC inventory);
story SHA cddb9e1d4c25e03a44c345b69c51341b24c9765a66476632de3c97ebd2d3d981,
same soul/realm and actual player prompt. Original and copied archive
unchanged; no pending original or additional action. Cold process was
stopped by the fixture after the restored prompt (143), not claimed as
normal cold-client exit. The preceding actual browser game shut down
normally. Local raw evidence retained; no hosted run or raw upload.

This qualifies the exact 8k native ON turn plus separate Load, not an
unbounded/multi-turn or Windows claim. Next actual continuation from the
same settled world with an explicit OFF selection and no-cycle control;
check a fresh action/receipt and cold persistence without replay.

### Exact 8k same-world post-Load OFF turn and second cold Load (2026-12-28)

A retained-world continuation preparation (p02) independently admitted the
accepted turn-42 predecessor and same-generation epoch 2, but its browser
sidecar exited before submit: the fixture was invoked with system Python,
which lacked its already installed websockets dependency. Zero player
actions, zero GM requests, zero accepted turns. The strict fixture refused
logical cleanup without an original consumer-return binding; independent
guardian proved physical containment (echild, driver 1, no emergency or
deadline), not durable Stopped. The retained p02 Running record and raw
evidence are preserved; not a replay, game-content failure or new proven
file-sharing failure. All ten canonical world pins and story stayed exact;
only six generated context/status paths changed. No manual owner reset.

A separate original host (p03) started from the prior genuine cold Load of
turn 42, with all 107 autosave manifest members verified byte-exact and the
original accepted/closed evidence authenticated. The local derived fixture
qualified new root, generation and native owner, with no pending input,
prior Main or daemon authority; it preflighted the correct Python and
websockets 16.0. Actual Firefox selected reviewer true→false, persisted
that choice, and submitted one new five-minute action. The new request
577b823d51684a72b291ac6bfc0796a7 belongs to the same historical game session
and exact prior story, not a retry of the previous action or failed fixture.
Real GM cursor catalogued 8,001 records and read ordinal 8,000 with the
exact previous turn-42 receipt/four events. The new authored packet
8fcaea890ea97a984d58ceabbc612591de0b26b5892ac8de71fa88ed38085da4
executed once, child exit 0, drained I/O. No independent-review exchange,
as configured. No new NPC/faction/location effects were invented.

Strict driver PASS: accepted turn 43, one action, one story append and
actual new autosave; browser retained new player control. Client-checked
NotRequired: exact original 1926→1931, last world/faction 1920/1920,
cycle periods 240/1440; receipt count 8,001→8,001 and identical history
SHA b9c01bad1f84732f85285c7110637f71f6a90f793ff956334637f0e9bfe79a51.
NPC core/activities/journals/inventory absence, map/position, faction
core/projects/chronicles and history all byte-identical to accepted 42.
Story SHA cddb9e1d4c25e03a44c345b69c51341b24c9765a66476632de3c97ebd2d3d981
→235b37b78434925b7d4c41362616e40c6181670863e01005a6535a1c2be2f06a.
Driver 436.471 s; client/bridge/daemon/web/browser-sidecar exit 0,
EOF/termios, logical lifecycle, original relay closure and one shutdown.
Guardian echild=true, driver 0, emergency 0, failure 0, no deadline.

Separate real cold Load of exact turn-43 archive
22a72fbd5a76295ff0ef5ee473f8f2f1877dfb21f5d0420c5fcbfd1d69dbda21:
all 107 manifest members, 11 named world/absence pins, 8,001 private
receipts and last turn-42 receipt, story 1,444 bytes, soul/realm and actual
player prompt verified. Archive unchanged, no pending original or new
action. Cold fixture stopped only after verification (143); prior live
turn 43 has its own normal exit evidence. No raw upload or hosted CI.

These are two consecutive accepted turns in the same historical 8k world
across real fresh-host cold Load, with independent review ON then OFF
and canonical quiet-time nonduplication. They are not a claim of uninterrupted
same-process play, full 1 GiB physical history qualification, native Windows
or issue-wide closure. The earlier broad twelve-turn trajectory remains
separate evidence. Next confirm one further actual due world cycle on
this accepted trajectory; preserve the real accepted history and prior
owners, no blind replay.

### Subsequent retained turn 44: actual canonical finalization contention (OPEN)

A fresh same-generation native owner admitted the exact settled turn-43
world, and actual Firefox toggled independent review OFF→ON before a
new four-hour player action. Actual request
20f9c4c0f2024809a46e41b983d06f45 (SHA256
6d4f2ff73898fec6d09c5fda5adba0f0613d6e471c5323fafdbc76f7fd785ab6).
The GM used actual cursor catalogue 8,001 and exact prior receipt 42,
then submitted one new answer for the newly due world cycle, no new
faction cycle, with two events/four effects/nine writes. Relay answer
SHA256 33e05588364016916d037352b6e9d6693a641fa1259773f9e86b4d525a545b2e
executed once, child exit 0 and I/O drained. This is not acceptance or
a validated semantic package.

Actual client failure, not a hypothetical stress case: original
terminal inspection established a result, then mandatory bound
finalization threw
`MainOperationContinuationException<Nullable<TerminalSignalWaitOutcome>>`
with inner `FileSystemManager.CanonicalLockContention` and actual Linux
IOException opening canonical-write.lock (FileSystemManager.cs 4880/4913;
SessionOperationContext.cs 346/383; GameEngine.TurnLifecycle.cs 514).
No detached independent-review exchange appeared. Genuine action 1,
accepted turn 0, strict driver failed after 264.451 s. Client/bridge/
daemon normal EOF, durable Stopped and logical cleanup were not proved.
Guardian echild=true, driver 1, emergency 13, reaped 20: physical
containment only, not qualified orderly shutdown. Pending exact request,
Ready, snapshot and uncertain original owner preserved without replay.
Previously accepted turn-43 autosave and cold Load evidence are separate
and intact.

The existing c4fb59e3 neutral remote finalization qualification targeted
an earlier visible opening ticket. This later live failure reaches
the actual staged browser terminal-signal close on direct canonical
constructor contention. Investigate why the existing bound-finalization
eligibility fell through to the legacy physical budget; do not assume
the same admission shape or bypass original-owner/generation checks.
First reproduce at the actual staged browser original inspection close
using the existing native Bridge fixture and a separate process holding
the physical canonical lock beyond its legacy budget. Preserve the
established result exactly once, require truthful original close evidence
and no new owner, and maintain negative/permanent/post-effect controls.
No replay, arbitrary mode change, raw upload or hosted CI.

The staged-inspector isolation did **not** reproduce the live failure:
on unchanged runtime 75ee1e4c, a real separate process held the physical
canonical lock 14.000 s during the established inspection close; original
body/close once, successful terminal close and exact original pins.
Official 1/1, guardian normal. Two subsequent full actual terminal waiter
cases (Ready and idle result before subsequent Ready) also both passed
on the same unchanged runtime (2/2, 67.489 s). This rules out the simple
hypothesis that all staged browser finalization direct holds fall through.
Captured actual close frames in each case were acquired, bound closing,
nonphysical, nonmetadata, same manager/generation, with exact retained
remote owner and shared original access. No new grant, body repeat or
early result.

Strengthened those two full-wait cases after independent review:
hooks installed only for the two new test modes; freeze first inspection
before release; assert exact closing frame/owner, >=2 physical open
attempts while the independent owner actually holds the lock, no
premature physical open and original Completed/ClosingFailed=false
close observed. Actual final run on debug-observer-only build
af256df91bf2da2babc3cb92668186ff9085029e5c813134c7edf8d9d63b3470:
2/2, runner 65.306 s, cases 43 s, no duplicate/skip/timeout or cleanup
debt, both 14-second holds, four attempts and zero premature opens;
both guardians normal. PDB checksums joined exact modified production
diagnostic and integration test sources; independent source review
accepted the limited scope. Test-only category budget is five minutes.

The additional DEBUG-only fallback observation captures at the exact
existing fallback-selection point the current bounded frames, original
pin/owner and raw ambient registration predicates. With the existing
nonce it emits on the actual same-manager canonical contention failure
and rethrows that same exception; with the additional matching local
diagnostic nonce it also emits the selected fallback data. Release
compiled out, default-off, no retry, generation, authority, effect or
timeout behavior changed. The acquisition still starts synchronously
from the original caller before the observer awaits its task; no
replacement owner, extra read, cache or grant is added. Synchronous
diagnostic output can affect timing in explicit observation runs.
This is a causal diagnostic checkpoint, not a fix or a live retest
claim. Next use the separately verified turn-43 autosave in a new
isolated original host, a genuinely new player action and exact
diagnostic runtime, preserving the failed original, to locate the
real eligibility difference. No hosted CI or raw upload.

### Further actual diagnostic from accepted cold 43 (not acceptance)

The new nonce-observed build af256df9 started a distinct isolated original
from the exact verified cold-43 archive, with all 107 manifest members
equal, 32,305 source pins/1,059 compiled output pins and six runtime plus
six receipt-helper binary/PDB differences only from the prior package.
Native owner/generation distinct from the failed p04, actual Firefox
OFF→ON and a genuinely new six-hour action submitted once. Request
b4a12c327d614278acedeb2a44458863, SHA
fa2c12ce30eedbcbe7a8ec288fe2524631660fbc27d0c3c0f7b185ab30f19148.
The actual remote terminal waiter returned (383.0 s), entered processing
(383.394) and captured audit slice (419.801); the earlier physical-close
failure did not recur. The selected fallback observer recorded five
ordinary local startup closes only (acquired/bound closing, no remote,
active physical or worker scope). No later remote selection/exhaustion
marker in the client. Thus the exact cause of the intermittent prior
active fallthrough is still unproven; do not claim full contention
convergence.

The new GM relay page commands refused (helper failed to attest); a
separate actual read-only helper invocation returned exit 0, exact
current request/source digest and two observed successful original
closes. A fresh original queue catalog still refused. For this bounded
terminal-close diagnostic—not a new cursor qualification—the GM used
the separate fresh source attestation and the immutable prior actual
cursor record with identical source digest, keeping all refusal bytes
unchanged. New GM answer ec7c8b9c6bb54c9a0ead53ccb1e7ec7e688e84fe351e21c1a4f147933b0097a4
executed once, code 0 and drained I/O. Current pager helper-exit cause
not established; direct helper success is not a valid current relay
page result.

Actual validation then demonstrated a separate authoring distinction
already specified in Phase C: a newly crossed cycle requires
living-world assessment, while the scheduler report for the current
request acknowledges only pre-existing pending debt. The GM had
incorrectly sent worldCyclesProcessed=1 when current request debt was
zero. A genuine same-request repair changed only that report to zero
and unchanged last marker, packet
c558fee9b9f0e769fa8dfb1c0722b62b4db70fd8c2d06ca7923dcec688a29d0f
executed once, code 0 and drained I/O, no original effect resubmission.
Second repair requested fresh output timestamps after the repaired
canonical write but the original budget expired; it was not published.
Next live GM authoring must preflight both independent counts before
sending, including newly crossed/zero-debt, debt/no-new-boundary, and
zero/zero cases.

Strict final driver: 1 genuine action, 0 accepted, 680.616 s, timeout,
relay closed but original client cleanup UNKNOWN and not logical
Stopped. Guardian echild=true, driver 1, emergency 14/reaped 21.
No independent reviewer exchange/verdict; no new autosave. Previous
accepted 43 archive intact, failed evidence retained, no replay.
The diagnostic did not reproduce p04's physical-close failure.

Next common fix must start with a deterministic positive criterion
for the confirmed remaining *independent quiescent bound closing*
fallback visible in the diagnostic, and separate controls for closed
non-owning ambient head versus retained exact remote/guard owner.
A holder must actually own the canonical file beyond the old budget;
retain body/generation/owner, classify only transient constructor
sharing, do not wait under incompatible inherited physical scope, and
never repeat a result or effect. No cache of the fresh authority.

### Causal common independent quiescent bound close correction (WIP)

The diagnostic startup confirmed real independent locally guarded bound
closes still selected the finite fallback. New causal official local
control held the actual canonical lock in a separate Linux process
after an original bound operation established its result. RED: returned
early after 10.473 s/200 constructor attempts with the same typed
MainOperationContinuationException over CanonicalLockContention;
exact body/close count one, generation and sentinel bytes preserved;
official 1/1 expected FAIL, 25.630 s runner and complete owned cleanup.
This establishes the local defect, not the specific live p04 remote
eligibility difference.

The common original finalization entry now also selects the existing
participating close wait for the exact independently retained local
quiescent Main guard: current acquired, bound-closing same-manager
nonphysical/nonmetadata frame, same shared access and original guard
owner by reference (no Remote, coordinator Original, worker or worker
observation), normalized expected generation, no inherited physical/
ambient/worker scope. Original guard and physical closing validation
remain authoritative; the existing exact generation verification
occurs under the final lease. The prior exact remote route remains
unchanged. No new guard/grant, recovery, cache, body replay, retry of
permanent or uncertain effects, or cancellation of an established
close. Actual raw holder must be independent of the closer.

GREEN on runtime 31a97a4a265072f9dad30d95dd0a6aa571c62776541c459e890fc27c88dd8791:
the same controlled holder survived the old finite budget with original
result and one body execution, unchanged generation/sentinel. Exact
unit/PDB source checks for finalization entry, Main admission predicate
and actual test passed. Official local causal + original remote opening
ticket + ordinary portable Save/closing/replacement controls 12/12
PASS, 68.444 s runner, zero duplicates/skips/timeout and complete
cleanup; independent source review PASS. This proves the local route
and preserves the former remote route, not that the full live p04
failure is eliminated. Further direct stale disposed-head and
delayed-generation/physical owner controls are next; preserve the
original close and no new authority. No raw upload or hosted CI.

### Disposed ambient physical head and delayed replacement controls (WIP)

The new independent holder controls retain the previously established
operation until actual release and inspect the same generation and body
count. The delayed raw generation replacement changes only the fixture's
generation document while the independent holder is still active; the
finalization then refuses it without replay (SessionReplacedException).

A separate stale-head reproduction uses actual await-using disposal of
a real canonical physical lease: the caller's copied AsyncLocal head
still identifies the closed non-owning physical frame with the exact
closing parent. No reflection write or invented stack. On f62790c the
control failed with CanonicalLockContention before the holder was
released (10 s); the unchanged-generation and delayed generation
replacement controls passed. Official 2 PASS / 1 causal FAIL,
57.596 s category, complete selection/cleanup, no duplicate or timeout.

Finalization selection now traverses only already closed non-owning
heads, preserving the admission's existing compaction rule. A closed
remote owner is not crossed; the actual new admission still rejects
closed owning remote ancestors of the same root. Live physical/foreign
frames remain ineligible and original same-root/manager/guard/access
and generation validation are unchanged. No added cache or grant,
no replay, no relaxed refusal. Independent source review passed.

GREEN: exact Debug runtime SHA256
94bfb85c975ffb267a95523cc5da326ec1f4840fff6104d56fbb64b1185f25ea,
PDB source checks of selection and tests passed. The original stale
head now waits for actual independent release and retains the same
shared closing owner and generation. The two generation controls
passed with no premature opens and one body/close invocation each.
The actual remote original opening-ticket control and ten ordinary
Save/closing/replacement controls also passed. Official 14/14 PASS,
103.154 s runner, complete selection and owned cleanup, zero skip,
duplicate and timeout. Native browser held-close controls and
physical same-name lock replacement during wait are still next.

Exact same runtime 94bfb85c… was copied to the IntegrationTests output;
current BrowserStatusPhase source PDB verified. Existing native
staged Ready and idle-to-Ready inspection original close controls
2/2 PASS (46 s tests, 66.849 s category, complete selection/owned
cleanup, no skip/duplicate/timeout), no new live turn qualification.

Next physical lock replacement control: actual independent holder of
canonical-write.lock confirms sharing of the original, while the
fixture renames that inode and creates a byte-identical replacement.
No grant is valid on the new physical identity in the outstanding
original acquisition. A later independent attempt may acquire current
identity. Existing gate identity and exact ownership remain in force.
Fresh authority only, no cache; avoid additional repeated namespace
observations if existing gate check can return the current identity.

RED on 6daf2cd1: separate independent Python flock was still alive
when the original waiting canonical acquisition granted one lease
on the byte-identical path replacement (expected zero). Official
1/1 FAIL, 19.060 s category, cleanup complete.

The physical constructor now retains the occupied identity through
the common original-read guard, reusing the opening gate's existing
fresh canonical-name probe on each attempt. On exact sharing it
revalidates the held name before recording identity. Permanent
non-sharing IOException no longer enters the legacy retry branch.
Before grant the opened descriptor matches the observed/current
name, and an additional fresh leaf check after opening handoff
refuses name drift. No cached authority or effect replay; healthy
cost one handle identity and one fresh leaf observation. Linux and
Windows identity code paths retained, Windows execution unqualified.
Independent source review accepted the inner acquisition and
identified a remaining separate outer Stop one-shot retry gap:
it retains the occurrence but not the physical/opening identity
between attempts. This is not closed by the present change and
requires its own stop control; no complete common-wait claim.

GREEN exact Debug runtime
f78d267deed7b8aa404e327b9dc520292b1a60a9602db756a0f4bfb9c8615587,
PDB source checks for all three production files and new test passed.
New physical identity control (no grant while independent original
holder remains live, later fresh acquisition succeeds), existing
opening fairness/identity/cancellation, original closing ticket,
local held finalization and portable Save controls: 25/25 official
PASS, 138.814 s runner, full owned cleanup, no skip/duplicate/timeout.

### Original Stop outer one-shot acquisition identity (WIP)

Real native neutral Main with existing Linux FIFO, independent Python
holder and exact original shutdown wait pulse. After the verified
physical (or opening-gate) constructor failure the fixture replaced
only the occupied lock inode with a byte-identical file while the
original holder remained alive. On exact source 752c6a21 both original
shutdowns incorrectly replied ok=true and advanced the durable Main
record before original release; the native host naturally stopped with
code 0, no second command was sent. Both causal controls failed, 27.180 s
official runner, guardian echild=true / emergency=0 / failures=0 /
deadline=false, owned cleanup complete. Driver result 1 is the exact
oracle failure, not a crash. Fresh build runtime sha256
071da6b6743463a68056567b244254452e6f526ab80104df33123f10a2f20832,
PDB source verified for native driver and both test/runner files.

Correction binds the original opening and physical identities to the
existing Stop occurrence object rather than each one-shot acquisition.
Only real sharing retains the respective identity; an earlier ticket
alone does not claim an occupied gate. A Stop one-shot releases both
scopes before waiting as previously; the subsequent attempt validates
its same retained identity before acquiring current authority. Other
advisory one-shots keep their prior refusal and no retained identity.
No global map, cache, changed wait cadence, effect replay, caller
authority, or protection against arbitrarily hostile save edits.

GREEN exact Debug runtime SHA256
d67a0d2a8564b8fb01bc75131f3ca6f19e56e3584dfa526d23e8b5962ca02df4;
PDB source joins passed, independent source review PASS. Each original
FIFO shutdown now explicitly refuses the changed occupied identity
while the original holder remains alive, no durable stop effect,
exact Running owner unchanged. Only after observed pre-effect
refusal and fixture restoration, a new distinct cleanup stop
completes one Stopping/Stopped pair. Both native hosts naturally
exit 0; guardians echild=true, emergency=0, failures=0,
deadline=false, driver 0. Existing four first-CAS and two
settled-CAS stop cases, physical identity, gate fairness and
original finalization all pass: 20/20 official, 134.093 s runner,
no skipped/duplicate/timed-out cases, complete owned cleanup.
This is not whole actual game/session qualification. The next
same-class audit covers Main owner and session lifecycle
physical acquisition helpers; no new external APIs or CI.

### Main owner and session lifecycle original physical acquisition (WIP)

Using actual separate Linux flock holders and classified constructor
sharing, four controls exercised Main-owner and lifecycle lock
acquisition in existing independent progressive and legacy bounded
modes. The original selected file was replaced with a byte-identical
inode before callback release, while the holder stayed alive. All four
old-source ba2b6c51 cases granted one lease instead of zero; official
4/4 causal FAIL, 17.802 s runner, full selection and cleanup.
Exact core d67a0d2a… and new test PDB verified. No action body or
canonical state was altered by the fixture.

Both physical acquisition loops now share the original-read identity
guard's new fresh occupied-name check and existing opened/current
identity verification with pre-open identity. A true constructor
sharing failure may wait; unrelated failures no longer consume
legacy retry attempts. Independent waits keep the existing central
progressive schedule, bounded incompatible/self-flow admission
retains its pre-existing finite budget/cadence. Neither guard,
directory authority, operation body nor new generation is retried.
Identity observations belong to the single acquisition, not a
cache or broad tamper-protection contract. Further active-owner
checks are separate from acquisition wait identity.

GREEN exact Debug runtime
1388e75fb04fb29ba09ea551592f7572c475f3cb22bacfb15089528802d4ac05,
PDB source joins for changed common owner/lifecycle/identity code
and new controls, independent source review PASS. Four original
physical acquisition controls refuse changed occupied inode before
grant with independent holder still alive, original state unchanged
and later fresh independent acquisition usable. Thirteen prior
ordinary replacement cases (long holders, cancellation, incompatible
same-flow bounded admission and record refusal), two native Stop
identity controls and ten canonical gate fairness/control cases
also pass: official 29/29, 219.624 s runner, full selection and
cleanup, zero skip/duplicate/timeout. No whole live session or
native Windows claim. Return to actual fresh historical world
Load + long-history GM/reviewer continuation to detect genuine
remaining contention under normal game routes.

### Current native browser continuation and memory investigation (2026-12-28)

Fresh actual cold Load of accepted autosave43 on runtime 1388e75f…
(source 204a94b1) proved all 107 archive member bytes, all eleven
world pins (including absence), 8,001 exact history receipts and
story 235b37b7…, archive SHA22a72fbd… unchanged. Separate
observed menu/selected archive confirmations only; no gameplay
input. The existing pinned xterm-headless terminal answered actual
cursor queries, closed normally, termios restored; fixture client
controlled stop 143 is not natural gameplay shutdown. Prior cold
fixture failures were numeric selection without activation, ANSI
capability, raw un-emulated PTY, and compact footer mismatch (zero
game action; archives unchanged). Runtime test package was restored
after Load and matched 707 runtime/19 relay/361 helper file pins.
Descriptor/terminator/package preflights had no started game child.

Actual new Firefox: independent reviewer setting OFF→ON, one genuine
six-hour action from 1931→2291. Request
995f7e1b50e4424fb8517c84f4d17832,
game request SHA256 f364ae9660d037df13ca0da71a2d50af53655ee35d13fe4b23376713a02ce34c.
Current GM role catalog and page ordinal8000 both succeeded on
the actual current queue, 35,470,693 bytes / 8,001 records,
source SHA256 b9c01bad1f84732f85285c7110637f71f6a90f793ff956334637f0e9bfe79a51,
last prior42 receipt confirmed. No prior page substitution. New
GM packet SHA256 80cf4b41e23a0066bf5c408b3ee0b3659cc56d60d480d134b850c4669a8a6cec
(2 events / 4 canonical effects / 8 writes) submitted and executed
once, exit0, child exited / I/O drained. Captain completed ongoing
comparison with complication; spores completed ongoing activity and
forest infection stage 1→2. Courier/faction effects not repeated.
Authentic pre-request scheduler debt zero/zero, so no
progression_report authored; newly due living cycle remains distinct.
Terminal success and processing owner observed 22:47:03–04 UTC.

Client PID32/start10632265 unexpectedly exited -9 before audit
or next finalization marker and before original deadline. Strict
1 action / 0 accepted, 371.431s, reviewer queue absent (independent
observer confirmed), original queue closed and child settled, but
client logical shutdown UNKNOWN, guardian echild=true/emergency13/
deadline=false/driver1. Old autosave intact, no original resend.
No full live acceptance or causal contention failure claimed.

The 72 owned numeric samples show the same client RSS 228104KiB
at292.3s, 568568 at317.4s, 1101408 at322.4s, 1962640 at333.805s;
last live at356.018s RSS/HWM1966688KiB, anonymous1888892KiB,
system available1272288KiB. First observed exit -9 at356.078s,
system available2971932KiB. No swap, and visible kernel-wide
/proc/vmstat oom_kill=6 on subsequent read, but no previous
counter sample, PID attribution, cgroup-v2 mount or readable
kernel log. Earlier separate client stayed alive at >2.13GiB
for sustained interval; no fixed per-process 2GB cap proven.
OOM is a serious hypothesis, not established cause. Raw evidence
archived externally to repository and verified; no raw upload.

Next live driver samples the numeric **global** oom_kill counter
before/during/after the original owned process; missing, malformed
or ambiguous values are UNKNOWN, not zero. Inert source fixture
explicit 6→7 plus duplicate/malformed/absent: RED absent field,
GREEN all checks without starting processes. No system resource
stress or intentional OOM. User permits adjusting separate heavy
verification passes if the cloud environment limit is confirmed;
do not claim full game qualification from a reduced workload.

Causal actual staged browser pending-context allocation control
on unchanged source 204a94b1: one genuine owned context measured
64B vs 8,388,608B exact rollback member, 299,576 vs 17,204,592
managed allocated bytes, growth16,905,016 (budget1,048,576).
Same-length drift refusal and restoration pass. Official expected
FAIL,25.325s, complete cleanup. The first fixture version used
the non-null reflection helper at a valid refusal; fixed only
that fixture assertion before actual allocation RED. This
establishes avoidable whole-content allocation, not the cause
of the actual SIGKILL.

Correction reuses one short actual original browser physical
lease while authenticating the staged context, uses existing
original exact rollback streaming with 64KiB scratch and
exact signed coordinates; every digest freshly validates
live owner, scope and lease, no cached hash or authority.
Release before finalizer/review/materialization; preparing,
cleanup, nonbrowser and other existing paths retain their
admission. Test allocation slope and changed exact backing
bytes before considering any further live run.

At 23:02 UTC the environment's global oom_kill count advanced
6→7 during the subsequent sequential full C# build. Roslyn
integration compiler exited 137 (csc, MSB6006) in that interval,
1,214,836KiB available sampled shortly beforehand and 4,596,256KiB
after. This is strong corroborating evidence that the managed
environment kills resource-heavy workloads; the earlier game's
-9 still lacks contemporaneous PID-linked kernel evidence.
Production client/bridge/TestSupport had built before the compiler
failure; do not classify the interrupted integration build as a
code failure or success. Reuse only the exact PDB-proven owning
outputs and build integration separately without rebuilding
references (-p:BuildProjectReferences=false); do not overlap native
and build phases. User agrees to separate high-load verification
if environment capacity limits it.

Following compiler resource termination, isolated integration build
with exact already PDB-joined dependencies passed (87.75s; global
oom_kill remained7). Candidate allocation control passed with
64B/8,388,608B inputs allocating 4,455,832/4,452,744 bytes
(growth -3,088; fixed whole proof cost retained). A second actual
same-flow held original test exposed that the unguarded candidate
attempted another physical lease 200 times and failed on its own
lock. Official candidate selection 1 PASS/1 causal FAIL,36.585s,
complete cleanup; no additional OOM. Selection now also requires
independent physical acquisition (no active ambient or inherited
physical owner). Already-held entry stays its existing path;
the explicitly declared exact lease can still use the scoped
digest reader. No nested lease or changed bounded self-flow
semantics. Both controls must pass on final runtime.

Final isolated integration build again reproduced environment termination:
csc exited 137/MSB6006 at 23:09 UTC and global oom_kill advanced 7→8.
The temporary mount is memory-backed (4.6 GiB occupied out of 9.73 GiB
host RAM, no swap). Compacting eleven superseded run archives removed
rebuildable runtime/package copies and browser caches, retaining and
rereading 58,802 archive members, exact original/compact SHA256 and
omitted-member manifests locally. Freed 1,393.53 MiB; current failed
live evidence retained untouched. MemAvailable before subsequent build
5,959,912 KiB. Sequential exact final integration build then passed
(100.86s, 0 errors, 157 warnings), oom_kill remained 8 throughout.
Owning client and integration runtime match SHA256
7597b326ba7e4763cdb6b8a160a64383a69bdbe05a1e3de12fa64245ce0041a8;
integration PDB has exact allocation test source checksum.
Official categories browser-original-pending-context-allocation and
gm-browser-original-inspection-close-held: 4/4 passed, no skipped,
duplicate or timeout, owned-tree cleanup complete, 88.3037273s.
Final 64-byte/8,388,608-byte signed rollback allocation was
4,456,672/4,453,344 bytes (growth -3,328, 1 MiB allowed), including
same-length drift rejection and restoration, plus existing held
scope without reacquisition and the two real close-wait variants.
The long-history production browser outcome is not qualified by
these tests. No game/save cap or timeout change; future native
comparison will run without overlapping builds and with memory
telemetry including exact global OOM counter when available.
Sequential isolated unit build also passed (54.81s, 0 errors, 48 warnings)
with the same client SHA256. Official neighboring categories
c5-original-rollback-streaming-contracts,
portable-signed-snapshot-authority-neighbors and
canonical-bound-quiescent-finalization-held: 29/29 passed, 4/4
descriptors, zero skipped, duplicate or timeout, complete owned cleanup,
110.5808343s. Global oom_kill stayed 8 through the entire sequence.
Together these are 33 passing exact targeted/neighboring controls,
not a full live acceptance or whole suite. The owned-process sampler
also distinguishes absent/invalid system counters from numeric OOM
changes; no process attribution is inferred from a global counter.

### Sequential native console comparison after resource recovery (2026-12-28 UTC)

Exact runtime 7597b326 / checkpoint 16244d20; no concurrent build or
Firefox/web host. Cold archive43 recovered 106 exact archived files plus
the one explicitly retained local reviewer preference ON (archive OFF;
all other config keys agreed). All eleven saved world pins, 8001 history
records and prior story were exact. A prior console-only preflight with
debug Main markers scrolling menu headings off refused before player input;
no gameplay request or OOM was inferred from that preflight. Console
toggle qualification remains separate; this comparison reused the
previous actual browser-menu ON setting, not an external API.

Fresh original turn44 request 1cce7df9767c48fb8f2a942a7a18266b,
generation 9ae8b19790c145ecb3eff80a269da3be. Actual GM catalog and
ordinal8000 retrieval through current FIFO/native-lineage relay;
authored response executed exactly once with normal child exit0 and I/O
drain. Independent reviewer exchange cbd5120c78e144d984f31aa1a0fc258e,
digest 0f30ee7f37d81f38d58a3e858648af477fb064244c455121179005d9db7f2739:
actual PASS published once, all 22 required document/section IDs,
including both 8000/8001 records. Actual one accepted turn, one new
story row, one canonical receipt append 8001→8002, one new autosave.
Six-hour clock 1931→2291, one completed NPC captain activity with
complication plus one journal note, threat activity completed and forest
infection stage1→2; same player location, courier, road/faction, items
and prior receipt; no hidden-event narrative leak or new external API.
Receipt sha256:cc25382783762337abc5985937d2d8bcfd24412e636e981b69e66224f9e663d1.
All original client/bridge/daemon processes exited 0, EOF and termios
restore; one original owner stop, relay/daemon and helper settlement.
Maintained relay_phase_cleanup_proved returned true on original raw.
Derived console diagnostic erroneously retained a final browser-only
composite predicate, so raw top-level Success=false / driverExitCode=1
(316.118s) is preserved; no emergency signals, echild true, zero failures
or deadline. This is bounded actual console acceptance and cleanup,
not a whole-harness PASS. Corrected only that extra gate for future
console comparisons, without rerunning the accepted request.
Original probe SHA256 0701aa538713ddd4933f721da3523c97fe5c5f59051bcfc9f0691bcf688b92d5;
guardian SHA256 5ffe5f42a2727df6ed9e2194ec51847282f15c5e307bb3c5f3bafe160b4e1eb0.
Autosave44 SHA256 51b9f613590c30d2d13da32b4cdde46b8db15e88c022b3155c359c9d15f3c511:
fresh actual cold menu Load on exact runtime verified all 109 members
byte-for-byte, all world pins, 8002 receipts, story four rows, fresh player
prompt, archive unchanged. Cold diagnostic proof SHA256
e35c2782536a02285310304dfa75ee16e9a2358a5a6efc0f6012d8877a81d102;
controlled fixture process stop after verification is separate from the
original game's natural shutdown.

62 sampled global OOM counters all 8 (unchanged), minimum system
MemAvailable 2,253,128 KiB, original client measured peak RSS
2,389,968 KiB/HWM 2,788,636 KiB, exact PID/start-time scope. No claim
that prior live SIGKILL PID was proven OOM; isolated compiler OOM was
confirmed and the sequential/memory housekeeping mitigation has now
allowed actual bounded gameplay and cold Load. Long-history browser
and full multi-turn qualification remain separate; no game/save cap,
timeout relaxation, or raw diagnostic publication.

### Next sequential console sample, faction project (2026-12-29 UTC)

Continued only from the previously exactly verified cold Load of archive44
(109 archive members). New original request 1e278f54024d4f7388acb2b589fd8e8d
turn45, generation b14452af0eaa4946b9dd2a1da0920cb8. Actual GM current
catalog 8002 records and ordinal8001 (accepted44), exact unchanged runtime.
Player remains in chambers 18h, 2291→3371. The existing guild's next daily
cycle reached 3360: canonical agenda changed and existing road project
timeSpentMinutes 240→960, currentStep1 and access unchanged, one chronicle.
No invented NPC, duplicated prior activity, route completion or public leak.
Request-time progression pending world1/faction0 remains explicit separate
from newly due living-world event. Original response executed once. Two
genuine validation repairs addressed only GM-authored debug scope: descriptive
faction/prose had been mislisted as NPC actors; after correcting to none,
World-progression mode itself required a nonempty list. Second exact debug
repair used Scene-local with explicit nonparticipating NPC reasoning, as the
validator advised. Both actual repair replies executed once, exit0, no
canonical state effect replay. In future use Scene-local with none for the
player-only scene when faction work is represented separately.

Actual independent review PASS (23/23 document/section IDs, genuine read
of original8001/readback8002 plus exact unchanged prior8001), exchange
c66bf03cad804ca499b4390acfe9cfa3, packet digest
747cc20dedf1bd81eeda970b6956a79ce8415833bdb478386a6a255190790b06.
Review-received exists. Actual story row45 and new autosave45 written,
109 archive member hashes verified, 8003 receipts with exact request45
and receipt fingerprint
sha256:5a0e190531a6a0e8d36fabf61207c426e0a0b06cf65de047e90f02e83df304ee.
Archive SHA256 d688a43894d515fc4d624bd8949160280e0acc11e57e7536a039668117cb75d3.
However strict driver genuine1/accepted0, timeout waiting for fresh cooperative
player prompt at 659.623s; normal owner cleanup not confirmed, shutdown skipped.
Guardian echild true, zero emergency signals/failures, no guardian deadline.
Do not promote this sample to full acceptance or cold Load; no replay of
request45. Original raw probe SHA256
e9250a1c2767b121699b3b22e4a89924e9ff72e69fc2433aeec0291a444d2c22;
guardian SHA256 7e2bc3f002615c05009c3a9339ff7ee869885da5886d69e572695018bd167c04.
131 telemetry samples, global oom_kill8 throughout, min MemAvailable
2,325,496 KiB, no concurrent build/browser. The bounded reviewed faction
consequences and published archive are evidence, but elapsed test budget
was consumed in part by the two GM scope corrections; no game timeout
change or speculative runtime fix. Keep turn44 as the last fully settled
source for the next separate qualification.

### Full actual browser turn45 and exact independent Load (2026-12-29 UTC)

New isolated cold Load from the last settled archive44, not the incomplete
console turn45 or a replay. All 109 original archive members and 8002 history
receipts verified before a genuine Firefox action. Original new request
15417059210547d9b83e2b9d4f5a29f4, generation 750c1f1f1c7e456d8ceb9369f80c7413;
unchanged production-like client SHA256
7597b326ba7e4763cdb6b8a160a64383a69bdbe05a1e3de12fa64245ce0041a8.
Actual Firefox settings showed the already-enabled independent reviewer;
one genuine submit, no toggle claimed in this run. GM read actual original
history catalogue (8002 records, 35,479,639 bytes), ordinal8001 (accepted44).
One original reply executed once, exit0, child exited and I/O drained, no
repair. New 19-hour player-local action, 2291→3431 (day2 14:11 to day3
09:11). The newly due faction agenda changed to survey/drainage while
holding route reopening pending assessment; existing road project advanced
240→1020 minutes, step1 remains, one chronicle. Map, player position, NPC
data and item identity unchanged; hidden event not leaked in public prose.

Independent reviewer PASS 23/23 including original8001 and readback8001/8002
(actual detached role-specific pages), prior receipt unchanged. Exchange
e218e0cd5dee41798d59be26a1bd4f42, packet digest
5cfd5aa047b5005cb47d51df2382338b6bb0f85d2107b06adde7490abb0cae49.
One verdict published and received. Final history 8003 exact receipts,
fingerprint sha256:11cfc95cfef89727b4d0f76a2e8cb1c520ff0d9238149a5e03730d388b66348d,
history SHA256 40ca84d562baa3a6f10f45748aa85b01d3531056a2ae9bd75a03e82cf259cf8f.
Actual same-tab browser fresh player control; accepted1/genuine1, strict
driver PASS 453.183s. Client/bridge/daemon exit0, EOF and termios restored;
Firefox sidecar/web host exit0; daemon one turn/error0, one normal shutdown.
Guardian exit0/echild true, six reaped, no emergencies/failures/deadline.

Raw probe SHA256 c0c618160979b1c2f56c8688d3ae821156f91f8affbd8bed679a817e63421f36;
guardian SHA256 58141d76f1aaa9e3cab52889002bed2fa4698aa31114d5326d708f62539e36a7.
Archive45 SHA256 86424812b59eff9bf7b34420dc07743ca195c95ed92e60f50e30ef67958a5662.
Independent fresh actual menu Load45 succeeded: 109/109 exact manifest
members, 8003 receipts, exact story and world pins, current player prompt,
no further action or archive mutation. Cold fixture stopped under control
after proof (not a separate normal shutdown claim), evidence SHA256
ed5929d1e63e7556d526b5c199776e88032e7cb015acd6ee205b266cd1fc4f8f.
Two initial driver preflight refusals (missing diagnostic owner marker and
newline in action file) occurred before any game owner/action; corrected
before the single actual run, preserved separately. 89 memory samples,
kernel-wide oom_kill8 unchanged, minimum MemAvailable1,928,840KiB,
original client measured HWM2,152,488KiB. No concurrent build; sequential
browser/game and cold Load, no game size cap or timeout change. The browser
result confirms this 8002-record path, not arbitrary 1GiB game saves or
native Windows. Earlier incomplete console45 remains separate evidence.
