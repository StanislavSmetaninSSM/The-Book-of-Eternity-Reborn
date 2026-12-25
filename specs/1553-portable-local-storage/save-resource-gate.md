## WIP: actual Linux relay cold-load scale controls

At source 1c665459, independent fresh console runs used the same accepted-play
parent save with explicitly synthetic lore and an isolated local relay.
64 MiB + 1 and 512 MiB + 1 verified one real dispatch and GM answer, a matching
Ready, one accepted story row, an exact new autosave member, clean temporary
state, a return to the player prompt, and normal native foreground closure.
Neither completed run needed a repair. The original source archive stayed
unchanged. The larger pass used a diagnostic-only launcher and fixture that
waited on real progress through the existing overall budget. The story was
appended at 167.056 s, the prompt returned at 183.296 s, and the process
group settled at 188.164 s. Its client sampled about 233 MB maximum RSS;
descendant RSS was unavailable.

In the prior 512 MiB run the story and verified autosave were already durable,
but the harness initiated closure 10 seconds after the story before the
foreground prompt was observed. Do not count that earlier run as normal
shutdown. The matched fresh run preserved the same production behavior and
waited for the complete original lifecycle. A later no-effect polling
operation diagnosed original canonical-lock contention during cleanup;
the native turn and shutdown still completed with no re-submission.
No gameplay retry, provider API, or production timeout was added.

At 1 GiB + 1 the separate fresh console arm loaded the exact archive and
published a signed request; client exit -9 and daemon exit 1 occurred before
original dispatch. The signal sender and root cause are unverified. No
accepted 1 GiB turn or normal 1 GiB shutdown is claimed. The verified
component-scale cleanup/digest tests do not close this gap.

## WIP: file-backed cleanup after the accepted ordinary turn

The actual after-Ready trace reached two ordinary byte-array before-images
after autosave: an enrolled opaque rollback sibling and the pending snapshot
tree. The 64 MiB + 1 direct cleanup baseline allocated 650,866,112 managed
bytes for the rollback deletion and 517,996,832 for the directory deletion.

Use the existing file-backed journal before-image and absent after-image for
the exact ordinary opaque sibling, and one mixed-image publication for the
exact pending snapshot root when it contains the shallow opaque member.
Other roots, protected/browser/worker routes and the empty-tree path keep
their original handling. The parent generation, whole member set, individual
mutation hooks, and journal and post-commit pruning rules still apply.
No raw delete, cache, or unrelated active file change.

The Linux directory category passed 39/39, with no duplicates and complete
cleanup. New controls cover bounded rollback-sibling deletion, successful
mixed-tree deletion, and exact byte restoration after a reached late
publication cut. This is component/transaction evidence, not a live turn.

## WIP: bounded console reservation evidence after materialization

The accepted 64 MiB trace reached another whole rollback read at the entry
and exit of the real console pending-snapshot reservation. The isolated
physical reservation at 67,108,865 bytes allocated 276,454,664 managed bytes
before and 8,437,720 after; at 1,073,741,825 bytes it now allocated 8,421,256.
These are cumulative allocations, not peak resident memory or live acceptance.

Within each fresh pass, exact trusted opaque rollback siblings store a
SHA-256 observation or absence at their unambiguous canonical coordinate.
The original main, lease, current request, detached signature and generation
remain authoritative. Aliases, browser markers, and non-exact or other inputs
keep original byte reads. Closure independently reads the same sources again
and checks eligibility, dependency identity, status, bytes and hash. No DATA
is cached across entry/exit or across calls. The scope test fixture now
passes the existing asynchronous lookup defaults through reflection so it
exercises the default contract rather than failing before the consumer.

The real trace also reached byte-array before-images for two distinct cleanup
operations after autosave: deletion of a rollback sibling and deletion of the
pending snapshot tree. They are not resolved by these validation changes.
Do not infer a complete large live turn or normal shutdown from these probes.

## WIP: streamed equality for unchanged tracked ordinary lore

The real post-Ready trace reached both current and pending-snapshot whole
reads in the tracked-file comparison. The direct signed 64 MiB + 1 control
allocated 808,432,392 cumulative managed bytes on 32cdfbdd; the same
comparison now allocates 1,883,664 bytes. This does not measure process RSS.

The fresh ordinary comparison retains no DATA across calls: the current
digest, exact enrolled snapshot path, signed expected hash, detached current
authority, and a nonblank decoded prefix from those exact hashed bytes are
required. Existing recovery and physical completion fences still run. No
authorization or result is cached. Scoped DATA, browser, legacy and ambiguous
text comparisons stay on the original path. Unequal bytes can yield the same
text, and a blank prefix is not proof that the whole snapshot is blank; both
use the original comparison.

The Linux runner passed the expanded existing test (1/1, complete cleanup),
including equal text with different BOM/encoding, changed or missing current
data, changed/missing baseline, missing authority, full whitespace and a
nonblank character beyond the prefix. The earlier live trace also reached a
distinct whole rollback read at the entry and exit of the post-materialization
validation reservation; this slice does not qualify the full live 1 GiB turn.

## WIP: bound the actual post-Ready natural original digest

A fresh 64 MiB post-Load diagnostic run used the maintained relay and one new
request. Immediately after Ready, original natural-cycle routing repeatedly
materialized the same unrelated opaque rollback sibling. The actual observed
reader copied it in capture, closure and each physical recheck. Later accepted
validation also read the current and pending snapshot opaque bodies. This is
a runtime trace of active consumers; it does not identify who signaled the
separate 1 GiB client process.

First slice: allow only natural-cycle observed readers to retain a SHA-256
observation (no byte buffer) for exact, trusted, shallow opaque lore rollback
siblings. Preserve ordinal, logical and physical identity, exact owner and
generation, frozen evidence, fresh rehash at each originally required closing
boundary, alias disagreement detection, and all selected/legacy/browser/
protected/repair/export-byte readers. Diagnostics of an opted-in digest row
state its representation explicitly and do not claim that raw bytes were
retained. No new cache across validation boundaries. Separate client-owned
snapshot-byte checks now stream the exact hash for the same narrow ordinary
opaque scope; tracked-file comparisons and hot repair remain separate.

The expanded Linux runner case passed 1/1 (no duplicate IDs, cleanup complete);
the integration build completed with zero errors. In separate physical probes,
the observed natural recheck allocated 5.34 MB for a 64 MiB + 1 byte member;
the client control validator allocated 57.94 MB overall for the same size.
Both paths rejected same-length changes and missing files. The prior live
control accepted turn 2 and saved an exact copy of the opaque member after one
GM repair. It did not run these fixes or prove 1 GiB client acceptance.

## WIP design: terminal progress observes metadata, not payload

After the fixed idle heartbeat allowed actual turn 2 to reach the local relay,
the original helper exited 137 before a GM response. Its final recorded
command was daemon-request-end, not a Ready timeout. Independently, the
post-dispatch terminal-progress baseline used the general tree snapshot, which
materialized three 16,777,217-byte synthetic files into a 67,109,751-byte
response while allocating 440,551,208 managed bytes. This proves an independent
high-cost route, not who sent SIGKILL in the live arm.

Add one fixed-scope read-only terminal-progress action on the existing local
daemon operation. No supplied path, tree, digest, write data or generation
override; the same original lease and bound generation checks remain. Apply
the existing output/state/lore, control and .tmp rules before opening members.
Read length and UTC write ticks from the validated file handle and complete
the existing path/lease/extent fence; do not read payload or retain data
between observations. Preserve the watcher comparisons and keep ordinary
snapshot, witnesses, conditional changes, accepted-turn logic and transport
deadlines unchanged. A malformed result or lost read remains a refusal.
No new cache: length and timestamp exist only for the current observation
and its caller's existing baseline/progress comparison.

RED: the finite metadata action was unknown, and the existing tree baseline
serialized payload. Compare equal member sets at small and large sizes, fresh
length/timestamp changes, scope/exclusion and malformed/no-dispatch controls.
A native live check, when run, starts from a new cold test copy with disk
headroom, never with the already delivered request.

Linux bounded controls on the exact product binary: three enrolled files at
4,097 / 16,777,217 / 1,073,741,825 bytes each produced 256 / 264 / 268 bytes
of response, with 2,879,728 / 2,846,224 / 2,844,312 managed bytes allocated
on request-end. The private control snapshot member was not a metadata row;
ordinary lore and its sibling matched exact length. All three response hashes
matched. These measurements cover the helper exchange, not the full client or
a live accepted turn.

## WIP design: defer the Linux daemon idle presence probe

A 4,097-byte-profile control held the real active Main canonical lease for
17.03 s without submitting a player command. It reproduced the large run's
sequence-zero timeout in the idle heartbeat's status-existence read, before
the child could receive a read, write or dispatch command. The holder settled
on the same original Main. This is independent of the ENOSPC snapshot failure.
The generic transport and its 10 s timeout must not change.

Scope: on the guarded Linux idle path only, opt the existing participating
helper into a one-attempt canonical bootstrap acquisition. Classify only the
original manager's exact open occurrence and supported sharing failure. If
closed on the original Main before Ready and before any body, return a typed
sequence-zero cancellation receipt; no file state, helper context or game
command may be inferred from it. The caller may skip that scheduled status
observation, not count it as posted, and poll afresh later. A lost/malformed
receipt, non-contention I/O or unknown close is still a normal failure, not
deferral. Successful bootstrap still uses the original generation fence and
status observation. Startup, processing and terminal writes stay unchanged.

The eligible window is one original acquisition and its close, not a cached
owner, remembered status, or time-to-live result. After Ready the original
scope and all command rules stay unchanged. Verify with a no-input small
real Main/daemon and known lease hold, a valid and invalid receipt, expiry
without a receipt, and the ordinary status path after release. Keep the
large live and Windows qualifications separate.

Linux control on the packaged candidate: the 4,097-byte cold profile used the
same original active Main and a real 17.62 s hold. Twelve separate idle
observations acknowledged original sequence-zero cancellation, with the same
run/generation and no closing failure. No player or relay command was issued.
The next ordinary heartbeat after release published a fresh running status
without a loop error. The daemon then confirmed its stopped guard/status,
all three terminals exited 0 with EOF and restored modes, and the host
reaped all children without emergency signals. The control driver marks
no requested game turn, not gameplay success. Large post-Load acceptance
and snapshot disk amplification remain open.

## WIP: fresh plain-reader rollback digest, 2026-12-11

After cold Load of an accepted-play archive with a deliberately synthetic
1,073,741,825-byte lore member, the new daemon started and the client eventually
wrote the signed turn-2 request, but the daemon lost its original reply before
relay dispatch. No turn was accepted. The old request is not replayed. A
separate actual snapshot producer/reader control isolated unselected rollback
allocation: selecting only soul allocated 2,675,200 bytes with a 4,097-byte lore
rollback and 137,025,832 bytes with a 67,108,865-byte rollback. This does not
establish the cause of the client process exit or identify the daemon command.

Scope: preserve fresh exact rollback authentication before and after the
ordinary turn projection; use the existing explicit-lease digest for normalized
ordinary opaque lore siblings instead of retaining their byte arrays. Their
bytes can change between fresh boundaries, so reuse the digest implementation,
not a cached outcome. Leave legacy text, protected/browser operations,
observed-source sessions and selected bytes on their original routes. The
focused test uses the existing signing path and source DATA owner, checks the
selected soul plus bounded allocation, and requires same-length drift and
missing rollback to refuse. Daemon lease contention remains a separate test;
no timeout or retry policy change is in this slice.

Linux RED under the declared owner allocated 136,101,672 bytes for the
67,108,865-byte member. The official focused GREEN passed 1/1 with no duplicate,
skip, timeout or cleanup failure. The existing default-reader compatibility
category passed 78/78, including explicit-lease, browser-bound input, legacy
mode and unrelated source drift. In a separate exact producer/reader probe
under an explicit lease and a source DATA owner, allocations were 1,668,200,
1,671,208 and 1,794,888 bytes for 4,097, 67,108,865 and 1,073,741,825 bytes,
respectively. All probes returned exact selected soul bytes, refused
same-length drift and missing backup, and completed the surrounding source
owner. This does not establish the cause of the original daemon loss or
constitute live turn qualification.

## WIP: same-request digest progress, 2026-12-11

Only the first reply to an explicitly opted-in witnessed digest snapshot may
contain progress. The original helper reports cumulative bytes actually added
to SHA-256, with exact sequence and transfer identity, once initially and then
at most once per elapsed second. The caller waits for the final header on that
same connection. Wrong identity, malformed or nonadvancing progress and a
10-second interval without progress still fail closed without replay. Ready,
ordinary snapshot, conditional mutation, response chunks and close keep their
ordinary single-reply behavior. No save size cap or game/network dependency is
added. Progress cannot replace a final checksum, exact extent, fresh closing
witness, or generation and lease validation.

The opt-in uses one rented 256 KiB buffer and one hash per active ordinary file;
no second file read, cross-attempt result cache, or permission reuse is added.
The existing byte readers retain their behavior and do not emit progress.
Byte counts are local to the admitted batch and dropped on completion or
failure. Initial and final witnesses must remain fresh because the after-image
can change between observations.

Linux component evidence: the old PowerShell reader treated the first
progress frame as an outcome. With the candidate reader a frame-controlled
peer completed a single exchange after 10.85 s of forward progress; after
progress followed by silence it timed out without replay. Wrong transfer,
wrong sequence, duplicate, backwards, fractional, mixed outcome/progress,
EOF and unsolicited progress were refused. A separately paced single stream
verified three actual hashed chunks over 10.71 s and exact SHA-256; a stalled
stream reported no bytes. The exact built C# and packaged PowerShell exchanged
a 262,144-byte progress count plus a 696-byte result for two distinct
67,108,865-byte files, verified by independent streamed hashes. A wrong
witness was refused. These are component controls, not a long-running
Main-owned digest exchange or an accepted GM turn.

The actual local wire also carried four positive frames for one dense
3,758,096,385-byte file plus a small sibling and returned a 695-byte final
response at 3.352 s. This is a real large-file observation, not a slow-read
timing comparison. A second local fixture changed the input witness after
digest progress; the final result was matches=false without a digest cohort
and the original local operation closed normally. For an 11.5 s held open,
ordinary snapshot, conditional write with a wrong original witness, and
opted-in digest stalled after initial progress all timed out without replay;
the independent lease was subsequently reacquired. No test attributed a
late mutation commit to a timeout.

Official exact-candidate Linux checks passed: 14 daemon storage cases and
16 ordinary reader cases, no skips or duplicates and complete owned cleanup.
The ordinary reader category was rerun after refreshing the integration build,
because the first combined run had one stale integration binary; both current
test outputs were verified against the changed production PDB source paths.

Still open: Main-owned slow single-file and witness controls, independent
review, explicit cold Load with one real GM action and confirmed autosave,
then normal shutdown. No Windows qualification or merge. Raw diagnostics remain
outside Git.

## WIP: witnessed daemon checksums without transferring file bodies, 2026-12-10

The second daemon snapshot can request digest-only rows with the original
generation and full expected witnesses. The C# owner checks both witness
cuts and hashes each selected ordinary file from its freshly admitted
stream. Digest-only rows cannot satisfy byte/text consumers. The launcher
validates exact representation, membership and generation; tree reads,
mutations, reply clocks and no-replay behavior are unchanged. Bytes remain
available wherever decoded text is actually required, including v3 snapshot
files (v3 rollback is exact bytes); v4 uses exact bytes for both. A shared
path retains bytes if any role requires them. The initially discovered mode
does not authenticate the envelope or accept anything. Digests are not
cached between witness windows and cannot replace a fresh authority check.

Actual packaged PowerShell 7.7.0 and .NET 8.0.34 Linux component probe.
The previous implementation omitted explicitly requested digest rows.
Candidate returned 696 wire bytes for two 67,108,865-byte files and the
request witness; header at 214 ms with filesystem cache eviction requested
and 183 ms on repeat. For two dense 1,073,741,825-byte images the corresponding
response was 695 bytes, matching both independently streamed checksums.
One dense trial failed before the reply was confirmed; its elapsed time was
not captured. A new metered trial took 8,993 ms with eviction requested and
1,910 ms on repeat. A separately pre-read warm control took 2,183 ms. This
does not establish margin under the existing 10-second deadline or a late
lease-release guarantee; do not increase the timer or replay on ambiguity.
Wrong witness was rejected. The actual daemon admission functions accepted the
v3/v4 fixtures, refused a changed or missing rollback, and verified with a
BOM-only change that v3 snapshot hashes decoded text while v4 hashes raw bytes.

The stock Linux `portable-gm-daemon-storage-current-linux` selection passed
14/14, no duplicate or skipped tests and owned cleanup, in 64.395 s.
The previous a502f479 adjacent Linux authority/ordinary-read controls passed
31/31, with all three selected descriptors completed and owned cleanup.

An additional isolated 4,097-byte control injected an 11.5-second delay before
opening the selected rollback file. The original PowerShell caller timed out
at 10.086 s with no replay. After the delay, the original operation ended
on transport loss; an independent quiescence reacquisition succeeded about
1.55 s after the timeout. This bounds observed settlement for that controlled
run, not the moment of release or the cause of the earlier unmetered failure.

No live turn or independent review yet. Resolve the slow-read/header margin
before claiming a reliable first live turn. Preserve the original generation
and lease settlement, and keep timeout observation distinct from the original
operation outcome.

## WIP: fresh ordinary client rollback verification, 2026-12-10

The active ordinary GameEngine authority readback now computes the exact-byte
SHA-256 of each eligible shallow lore rollback sibling directly from its
ordinary opened stream. The same exact coordinate list is derived from the
signed-manifest normalization rules; the digest callback is used only in the
exact-byte mode by the existing authority check. Browser-marked manifests,
protected routes, existing scoped DATA and legacy decoded text retain their
original reads. The ordinary reader shares open, retry, observation and lease
admission with the byte reader. Public recovery, after-attempt hook and
missing/pending quiescent follow-up remain; the digest does not stand in for
byte observations. No prior producer or earlier-attempt hash is reused, nor is a hash taken from a
cache: the file's bytes may have changed between admission points.

Linux .NET 8.0.34 component diagnostics with exact executable PDB sources.
Actual preparation, signed-envelope digest and current request precede the
same client authority readback on baseline and candidate. At 67,108,865 bytes,
managed readback allocation went from 135,782,272 to 1,002,056 bytes. Baseline
readback did not validate at 1,073,741,825 bytes under the diagnostic 512 MiB
managed-heap budget; candidate readback validated at 1,002,888 allocated
bytes. At 4,097, 67,108,865 and 1,073,741,825 bytes the public and declared-lease
routes admitted the exact backup after one fresh open each. Public attempt
observation ran once without duplication; it did not run in the declared-lease
route. A changed byte at the same length and a missing backup were separately
refused at all sizes. The 4,097-byte missing-to-present hook also confirmed one
successful public quiescent follow-up. No accepted GM turn in these checks.

Still open: adjacent official test results and independent review for this
WIP; daemon witnessed digest response, explicit cold Load followed by a live
turn and normal shutdown. The mechanics reader and its ordered observed-byte
retention/recheck can still buffer unrelated rollback members, separately from
this client path. Measure both mechanics modes after the neutral live gate
without weakening the actual-byte contract for selected materialization inputs.

## WIP: stream the original producer's detached rollback SHA-256, 2026-12-10

Original ordinary preparation still rereads the enrolled shallow
`lore/<name>.bin.rollback.<id>` from its original lease before signing.
That read now returns only an exact-byte digest, with the ordinary open,
extent, completion, and session fences. The set is local to this call,
built from the same normalized coordinates that the signer consumes.
A completed capture hash is not reused across admission windows. Browser,
protected, other physical paths and legacy callers retain their original
reader; no envelope format or validation call is changed.

Linux .NET 8.0.34, actual original capture and authority producer. At
67,108,865 bytes, parsed-envelope hash and original rollback digest are
exact; managed allocation in the whole snapshot/authority producer drops
from 146,681,264 to 20,961,544 bytes. With a diagnostic 512 MiB managed
heap budget, the equivalent **producer-only** path at 1,073,741,825 bytes
passed with 20,928,352 managed bytes and exact lengths and digests.
The 4,097-byte control still validates. At 4,097 and 67,108,865 bytes,
the real public validator refuses a same-length change and missing
backup. That public path at 67,108,865 bytes still allocates 135,763,792
bytes; it is not streamed by this patch and was not run at 1 GiB.

This is a pre-relay component checkpoint, not a game/load/relay result.
Public streamed validation and the daemon's digest-only exchange are
separate. The future cold explicit-Load proof must start without active
Main, verify the restored world, then bind a maintained bridge and daemon
to the new generation before sending the action; active-Main replacement
has distinct receipts. No other scope or independent acceptance claimed.

## WIP: producer-only in-flight autosave exclusions, 2026-12-10

The ordinary and late accepted-turn routes pass their exact backup member
paths and the established session generation to autosave. Archive
preparation matches names under its existing canonical lease with the
native path comparer; a changed generation refuses the scoped save.
Startup recovery is unchanged. No changes to archive-reader admission,
manual saves, cleanup timing, decompression limits or the rollback process.
The set exists only for this operation: reusing it across turns would
require renewed ownership and offers no benefit.

A Linux .NET 8.0.34 component probe used actual capture and Save/List/Load:
67,108,865-byte ordinary lore restored with an exact digest, and an
unenrolled similarly named lore file was preserved. Seven actually enrolled
paths are omitted from both ZIP and manifest; the physical backups were
still intact after save. Stale generation separately refused. An
unmodified old-writer ZIP from 0171ea44 (5,976 bytes, 4,097-byte lore with
its exact before-image) listed and loaded on baseline and candidate, both
members exact. SHA-256:
`974e09e233f43b139d0ac97ef0e69415a33b7e2215dedf9c86bb54079e3f9686`.
No actual GM dispatch, native late-route run, complete default-autosave
journey or retention claim. No independent acceptance or merge.

## WIP: accepted-turn autosave can retain a live rollback copy, 2026-12-10

At source 58094ab01b119bac7507a34e1f162749d32ec0ac, isolated Linux
.NET 8.0.34 verification used the actual engine rollback capture and the
actual autosave producer, picker and explicit load service. The world was
a disposable synthetic Mortal fixture, not a live GM turn.

- The ordinary `lore/scale.bin` member was 67,108,865 bytes. Autosave 41
  committed while its exact enrolled rollback sibling was present. Both
  entries and both manifest digests matched the original. The ZIP was
  136,400 bytes; the picker omitted it, and explicit load refused the
  rollback sibling at the ordinary expanded-entry budget.
- With the enrolled rollback files removed in the fixture before autosave
  42, the 68,498-byte ZIP held the ordinary member but no rollback member
  or digest entry. The picker listed the archive, and a fresh save/load
  service loaded it and restored the exact member digest. The rejected
  load did not change the original lore digest.

The ordinary player-facing acceptance path still calls autosave before
rollback cleanup. Do not move that cleanup before other consumers, broaden
the size exemption to recovery files, or filter arbitrary filenames by
suffix. Evaluate passing the active turn's exact owned rollback paths into
archive preparation under the save lease (including other accepted paths
only where ownership is established). A same-looking unrelated durable
file must remain. No cache is appropriate: the exclusion is per operation,
from current owned paths, not a directory classification reused across
turns. Verify effective autosave and relay configuration after cold Load
because an archive can restore settings. Default autosave plus a real
post-Load GM turn remains unverified; this does not fix retention.

# T032-A resource gate and proposed B1 prerequisite

Source: [#1553](https://github.com/StanislavSmetaninSSM/The-Book-of-Eternity-Reborn/issues/1553). Active [plan](plan.md#active-t032-a--ordinary-save-creation), preserved [source reconciliation](save-creation-cutover.md), approved [spec](spec.md). **2026-10-02: technical design accepted at `7cd1985b`; T032-A1 is an implementation candidate, not complete prerequisite/save acceptance.** Execute through Spec Kit/Superpowers TDD after the coordinator's technical gate. Full T031/T032 and load remain open.

## Evidence and decision

Current native continuation: the normal acquisition observer is wired and the owned
14 cold-process cases passed on Windows at `ecf0a923`. Added type/link cases and actual
v2 resource qualification are in progress. Linux implementation is authorized, but
native Linux execution remains unverified. The current plan records exact evidence;
the later historical import/scaffold paragraphs describe their named earlier sources.

Choose **bounded file-backed images inside the existing B1 decision before save cutover**. Do not adapt SaveGame by reading the whole completed ZIP into `CanonicalLocalFileChange.After`.

The existing producer constructs a disk ZIP and reads one payload at a time. Its ordinary reader temporarily owns a MemoryStream plus `ToArray`, so the producer is not constant-memory with respect to individual entry size. The producer does not apply `TrustedArchiveBudget`: 8,192 entries / 64 MiB per entry / 512 MiB expanded are reader limits, not a producer limit or compressed archive ceiling. README prerequisites, the active spec/plan/quickstart and save/storage code declare no numerical minimum RAM. This inspection does not invent one or claim that unlimited production can succeed on finite resources.

[Measurements](recovery/evidence/save-resource-qualification/measurements.json) at saved `a7709934e070825470857c587f1e585811443c70` plus the exact catalog packet used unchanged runtime blobs from accepted `fc3f8bb9`. Test/probe source is unchanged from the fresh successful build at `1789cd32`; the later checkpoint adds only causal evidence and plan. Three exploratory cases passed their measurement/invariant assertions in **1:21.1184474**, exit 0, 3/3, with complete owned cleanup. This is not three successful portable saves or qualification of the full supported envelope.

| Requested filler minus 64 KiB reserve | Closed ZIP bytes | Producer allocation / peak RSS bytes | B1 allocation / peak RSS bytes | B1 result and reached phase |
|---|---:|---:|---:|---|
| 64 MiB | 67,067,038 | 136,272,752 / 209,547,264 | 649,346,576 / 619,175,936 | Committed; retained commit for a separate cold recovery process |
| 128 MiB | 134,196,570 | 270,671,840 / 344,866,816 | 537,685,016 / 328,445,952 | RolledBack; OOM in `WriteBase64Minimized` during initial `SerializeToUtf8Bytes`, before IntentStaged |
| 512 MiB | 536,973,722 | 1,076,420,520 / 548,077,568 | 537,527,216 / 592,400,384 | Uncertain; OOM in `Image.FromBytes` cloning, before a prepared journal or IntentStaged |

Allocation totals are cumulative bytes, not live/peak memory. Peak RSS comes from each child process; parent samples and timings are preserved separately. Producer allocation is measured after synthetic seed generation through its completed archive cut/finally; process peak includes startup and seeding. The near-512 MiB archive has **536,815,500 expanded bytes / 16 entries**, passing the actual reader budget, while the ZIP itself exceeds 512 MiB. Its closure/hash/budget inspection is measured separately in the report. The deliberate cut prevents final publication; the known Linux scratch-cleanup failure is recorded and fixture-owned cleanup follows. No complete old Windows save peak is claimed.

The 64 MiB candidate's **separate-process normal canonical acquisition** recovered committed evidence with 358,482,760 allocated bytes and 414,064,640 peak RSS. The two larger attempts left no active journal/destination and a separate process admitted the root. All three preserved the complete candidate hash, exact generation, three preexisting manual/autosave/checkpoint sentinels, and absence of sibling publication scratch. Retained committed debt was deliberately induced with a non-transient exception at Committed; no retry counts were disguised. The existing Uncertain result at near-512 MiB remains Uncertain in the evidence; later no-debt acquisition is a separate observation.

The same **experiment** limits applied only to each owned child, never the build/discovery runner: managed heap 768 MiB (`DOTNET_GCHeapHardLimit=0x30000000`), sampled RSS stop 1 GiB, recursive owned fixture-disk stop 3 GiB, 120-second deadline, one child at a time. Child startup verifies GC reports exactly 805,306,368 available bytes. The [official .NET documentation](https://learn.microsoft.com/en-us/dotnet/core/runtime-config/garbage-collector#heap-hard-limit) specifies hexadecimal environment encoding and process-start initialization. RSS/disk are sampled protective checks, not kernel quotas. No safety stop was hit. Existing official tools were reused; HOME/home/CODEX_HOME were unchanged, all three opt-outs and processor count one were inherited. No huge generated fixture entered Git.

The old final move was inspected beyond the Linux gate: `MoveRuntimeFileIntoCanonicalSessionAsync(RuntimeStagedFile, ...)` validates handle/path/link, flushes, calls `RenameOpenedObjectRelative` and disposes. That rename allocates filename/native metadata and checks handle/path/link again. This overload neither reads/hashes the whole ZIP nor returns a physical receipt. These are source-derived costs, not native measurement. The resource comparison measures actual ZIP production and actual unchanged B1 publication/cold deserialization independently.

## Chosen transport, same transaction protocol

A completed disk ZIP remains the save candidate. Introduce an internal read-only image abstraction with presence, exact length, SHA-256 and a validated sequential reader; existing byte-array callers retain their existing API and byte snapshot semantics. A file image must be captured only from an explicitly approved scope, reject links/wrong types, and revalidate length/hash while copying. It never grants authority to mutate its source. Candidate mutation/disappearance before durable intent rejects without authorizing a destination overwrite.

Use a **self-contained version-2 framing in the same B1 active journal**, keeping the existing `trusted-local-publication-v1` root and active/intent/commit filenames, one decision, phase order, derived sibling stage/undo names, lease/generation guards and complete conflict preflight. The historical `.json` filename need not determine the encoding; distinguish the framed version by an exact magic/version prefix before decoding. Keep v1 JSON handling explicit and unchanged for existing byte-only consumers and old supported evidence. Do not reinterpret v1 evidence as v2, create a parallel journal, or automatically discard unknown formats.

The proposed v2 frame is fixed magic/version plus checked header length, strict metadata and contiguous raw before/after image regions. Metadata contains transaction ID, committed flag, generation before/after, member paths and each image's presence/length/hash/relative region offset. The payload region is owned by the journal itself. Region offsets are relative to the payload start, so changing the committed flag does not change image identities. Every region reader must use the parsed payload start of its current intent/active/commit image after metadata length changes; never reuse an old absolute offset. Validate checked arithmetic, exact file length, region order/non-overlap/coverage, presence-vs-zero-byte distinctions, unique properties/members, current generation schema and complete image hashes before any mutation/recovery cleanup. Unknown/truncated/corrupt framing, metadata or payload in the authoritative active journal retains evidence. Temporary filenames follow the explicit authority matrix below, not a competing journal-decoding rule.

Serialization writes metadata and copies each source in bounded chunks directly into intent.tmp, verifies hashes/lengths, flushes/closes it, then atomically publishes active. Only that completed journal can authorize member mutation. After intent, sibling stage/undo creation reads exact regions from the durable active journal; disposable save scratch is never the recovery copy. Commit writes a complete bounded-copy commit.tmp containing the same regions with committed metadata, flushes/closes, then atomically replaces active. Keep active until all sibling and journal scratch cleanup finishes. No image sidecars/pre-intent image directories are introduced, so interrupted preparation has only the existing disposable intent.tmp and cannot orphan new evidence.

The current temp/active authority matrix remains exact for both formats:

- No active and no commit.tmp: a confined ordinary intent.tmp is disposable, even if partial, malformed or unknown-format. Validation means namespace/path/type validation, not successful journal decoding; no live mutation could have been authorized
- No active but commit.tmp exists: block and retain it, whatever its content format
- Valid active v1 or v2: its validated decision alone governs recovery. The contents/formats of intent.tmp and commit.tmp are not competing authority. Remove those ordinary temporary files only after complete active/member/generation/type preflight and the required rollback/committed cleanup
- Unknown or malformed active, unexpected namespace entries, linked/wrong-type journal/member/scratch paths: block and retain evidence before recovery mutation
- Unresolved original legacy evidence still uses its original supported handler or blocks before B1 admission

Cold decoding must not materialize the entire journal or image. Frame/header reads are bounded by validated file ranges; parse only metadata, then represent images by validated journal regions. Hash/match/stage/rollback copy through a fixed-size buffer. Metadata memory remains proportional to member/path metadata, not image bytes; read only the strictly capped metadata header after bounded framing checks so a corrupt header length cannot cause a whole-bundle allocation. This is a required codec property, not an invitation to weaken duplicate/unknown-member detection. Any parser budget needed for malformed metadata must be justified by the actual v2 producer shape and recorded during review; it must not impose a smaller ZIP payload limit. All source-image, journal input/output and sibling stage/undo streams close before the applicable Windows by-name rename or deletion; no region reader outlives the journal version it describes.

Tradeoff: a small explicit codec/format branch and additional journal disk I/O replace whole-image memory/base64 amplification. There are still two complete journal copies during commit and one sibling stage per current member, as in B1; this is process-crash recovery, not power-loss durability. Keep normal byte-only publications on v1 until their own need justifies migration. The v2 path shares B1's decision/recovery engine and outcome model rather than duplicating a second transaction implementation.

## Bounded prerequisite steps and interfaces

The first bounded source block is only the internal image abstraction, strict v2 codec, shared B1 streaming match/stage/rollback and canonical image-member adapter, with its tests. SaveGame/browser/profile/listing/autosave cutover remains the subsequent capability after this prerequisite is proved and independently reviewed.

1. Add focused image/codec tests and owners before source edits. Production homes: `Core/TrustedLocalFileImage.cs` for validated image sources/regions and `Core/TrustedLocalFilePublication.Journal.cs` for the versioned codec; make the existing publisher partial only as needed. Keep `TrustedLocalFileChange` and `CanonicalLocalFileChange` byte APIs intact. Preserve original generation decoding, including BOM encodings, case-insensitive fields and supported extensions. Add an image-member overload consumed by ordinary save preparation; absence is an image, never an empty array. Proposed shape: `TrustedLocalImageChange(string Path, TrustedLocalFileImage Before, TrustedLocalFileImage After)` and corresponding canonical relative member type. Exact C# signatures must be source-checked when first scaffolded
2. Generalize shared B1 matching/stage/rollback to exact length plus streaming SHA/copy; preserve publication phases, typed outcomes, retries and complete preflight. Route file images to v2, byte-only input to original v1. Save preparation returns the exact destination, closed image and owned cleanup lifetime; no publication in a prepare callback and no second canonical lease
3. Verify v2 pending/committed cold recovery through separate owned processes and normal public canonical acquisition, with crash cuts at intent staging/publication, member staging/publication, commit staging/commit and cleanup. Delete disposable candidate scratch after intent in the fixture to prove the journal alone restores before/after bytes. Include interrupted rollback, zero/BOM/non-UTF8/absent images, multi-member/generation ordering, identical existing create collision, hard-linked outside sentinels, later-member unknown bytes and wrong type/link/FIFO/generation conflicts. Assert actual hook reach and exact retained evidence before earlier-member mutation
4. Preserve original v1 pending and committed fixtures at immutable bytes and use the original supported handler; unknown or corrupt authoritative active evidence blocks; version-mismatched temporary contents follow the exact matrix above. Select narrow original B1 compatibility cases by actual changed contracts, not accepted T030-F/T030-G cohorts or a broad canonical/save/load matrix. Use focused codec malformed/truncated/overflow/duplicate/unknown-region cases, including cold paths
5. Repeat the bounded resource experiment against the new adapter/codec at the same input sizes and child bounds, including cold pending and committed recovery. Include a large file-backed before-image and separate-process interrupted rollback, not only create-to-absence. Measure image-size-dependent allocations through actual publication, Matches/hash reads and cold recovery, reporting metadata memory separately; assert complete declared bytes/generation/library and cleanup. This verifies the chosen workload on declared experiment resources, not an invented product RAM floor or an unlimited archive guarantee
6. Save the prerequisite source/evidence remotely, verify exact applied/normal identities, request coordinator-owned independent review, then complete the already planned save/browser/profile/listing/outcome/autosave capability. Frontend handler/transport tests are selected if DTOs change; native work belongs to the coordinator and must exercise real image-stream closure, active replacement, sibling rename and cold cleanup at the exact source. No browser GUI, load, Daren, full receipts/gameplay or B4/B5 expansion

## T032-A1 implementation decisions

The first codec candidate uses exact `BOELP2\r\n` magic, an eight-byte little-endian signed header length, a strict UTF-8 JSON metadata header, then contiguous raw regions. It bounds the metadata header to 1 MiB before allocating or decoding it and uses 64 KiB image copy/hash buffers. This is **not a compressed/expanded ZIP or image limit**: lengths/offsets are checked 64-bit values. The immediate save producer declares one archive plus at most one generation member. Even two [32,767-character extended Windows paths](https://learn.microsoft.com/en-us/windows/win32/fileio/maximum-file-path-limitation), each pessimistically escaped to six JSON bytes per character, occupy under 400 KiB including their fixed descriptor fields. No larger member-set producer is cut over here; a future such producer needs its own metadata qualification. Existing byte-only v1 producers retain their original encoding/admission. Generation documents retain their original BOM-aware, case-insensitive, extension-tolerant decoder; their metadata allocation is distinct from bulk image copying and must remain visible in resource reports.

The frame serializer writes bounded metadata directly to the new journal stream and patches only its private length slot before image copies/flush; only the completed file is published. The recognized-v2 reader allocates only the validated bounded header, using the existing strict duplicate/unknown-property parser, and validates every region hash by streaming. Intent/commit readers are rebound to their own payload start/whole-file length after renames, and temporary readers close before by-name operations. The code remains a candidate until the scoped GREEN/cold/resource/original-v1 checks and independent review complete.

The nonmatching-magic dispatch gap was reproduced in three separate bounded cold processes: 128 MiB framed evidence with unknown/partial/JSON-looking magic reached legacy `File.ReadAllBytes` and OOM under a 64 MiB child heap. The original v1 reordered/256 KiB-whitespace control passed. The candidate correction inspects the first JSON object/property/value prefix with a fixed 98-byte property-name buffer derived from the six supported v1 field names; it streams arbitrary JSON whitespace and permits every supported first-property order/escape. Unknown binary prefixes block before the legacy whole-file reader. Plausible v1 retains its original strict decoder and original memory characteristics; this is not a claim that legacy JSON images are now stream-backed. [Causal dispatch RED](recovery/evidence/save-stream-dispatch-red/manifest.json) remains distinct from the already completed [4/4 correction GREEN](recovery/evidence/save-stream-dispatch-green/manifest.json) at tested `26c0327c`, verified by subsequent source/artifact readback. Both predate the 02:08 UTC platform restriction recorded in the plan; this source-only block neither reruns nor extends that diagnostic.

## Gate status

Causal RED is [remotely preserved](recovery/evidence/save-entry-causal-red/manifest.json): two actual entry failures at completed archive publication/private scratch cleanup, separate from the earlier [fixture-seed failure](recovery/evidence/save-entry-fixture-failure/manifest.json). Resource planning executed zero tests; resource execution measured three isolated cases. At the frozen `0ebe3910` design/evidence review, no production file differed from accepted `fc3f8bb9`. The subsequent image/codec/adapter WIP is tracked in the active plan. The concrete proposed choice is file-backed v2 image framing inside the existing B1 decision, with original v1 recovery retained. Independent actual Astra XHigh review of frozen `0ebe3910` approved the prerequisite/sequence conditional on the temp-versus-active wording correction, and separately approved causal/resource evidence as an engineering gate. It verified all four original bundles and exact source/trees without execution; the later `cc6cde0e` discovery supplement was not part of that independent inspection. This revision records the required matrix and focused proof clarifications. Scoped independent Astra XHigh rereview accepted the corrected matrix at `7cd1985b`, and the coordinator opened the first prerequisite block. Image/codec/adapter implementation is active; complete prerequisite and later save capability acceptance remain open.

## Original-v1 fixture data and bounded compatibility status — 2026-10-02

[Independent pending and committed fixture data](recovery/fixtures/original-v1-source-derived/README.md) now transcribes the accepted byte-only contract at `fc3f8bb9c9e36408c85cf37bbea9f35cb890a972`, with immutable source/blob provenance, journal and payload hashes, exact generation images and isolated-path normalization. This is source-derived data, not output from an executed historical binary. Independent actual Astra XHigh read-only review accepted this bounded data/provenance/status block at `92bd725f` with no finding. Static JSON/base64/hash checks and that data review alone did not close step 4 or prove reader compatibility. Subsequently the separately authorized two valid-data cases passed on unchanged isolated runtime `26c0327c`, tested `d4460793` plus carrier; independent Astra XHigh accepted source/evidence at `bd23ad76` and final docs/proof at `c94469e8`, no findings. [Exact evidence and main integration limits](plan.md#t032-a1-v1--accepted-isolated-compatibility-main-integration-wip) close only T032-A1-V1. Broader step 4 negative/format and complete prerequisite verification remain open. The existing two v1 smoke cases synthesize inputs through the shared new `Header` helper and remain separate evidence.

The original data block changed no production source, test body, shared crash host/fixture, recovery observer or execution selector. This later source/evidence integration imports the accepted original-v1 test and its exact narrow owner; production and all preexisting tests/fixture/host bytes remain unchanged. The later 14-case cold scaffold is still unbuilt/unrun/unowned; its observer is unwired and catalog discovery remains incomplete. Cold v2 recovery, large-before-image restoration, actual v2 resource envelope, remaining generation/adapter boundaries and coordinator-owned Windows stream lifetime remain unproved or incomplete. The isolated 174/10461 audit does not close main's deliberately retained scaffold ownership/discovery gap. No new build, application, test, discovery, benchmark or native operation runs here. Whole-document generation allocation remains explicit. Full SaveGame/client cutover and prerequisite acceptance stay gated.

## Ordinary create-only adapter slice — 2026-10-02

[T032-A1-CREATE](plan.md#t032-a1-create--accepted-isolated-collision-main-integration) independently accepts the one ordinary identical-name collision at isolated `ee17c13d`, with exact source/evidence now imported to main. Its first create commits and second absent-before create rejects while preserving exact bytes/generation/library and cleanup. The tiny ZIP is container-valid only. No production fix, interruption/fault/malformed/resource workload or native stream-close proof is supplied. The isolated 175/10462 zero-test audit does not audit main's retained 14-case unowned scaffold. This satisfies only that bounded ordinary collision item; all separate-process recovery/large-BEFORE, full preflight/conflict/rollback-cleanup, actual v2 resource and native Windows gates above remain required before independent prerequisite acceptance and SaveGame cutover. See the [concise continuation](save-task-handoff.md).

## T032-LARGE-SAVE: no arbitrary save or archive-member size ceilings (WIP)

Owner decision, 2026-12-06; independent from #1516 relay page size. A correct
save must not be rejected merely for its total size, a member's expanded
size, or compressibility. Preserve format, topology, declared length,
hash, and atomic active-session replacement safeguards. Temporary disk
exhaustion must not silently truncate a successful save or replace the
active session after a failed Load.

- [ ] First slice: use the existing lease-owned ordinary read stream for
  durable members. Fold manifest SHA-256 and exact byte count into the
  single chunked copy, with the same path and current-lease completion
  checks. Keep parsed soul/config/resource/mastery semantics unchanged in
  this slice. Measurable target: actual Save of a 72 MiB + 1 opaque member
  without allocating even one complete member, with exact archived length
  and digests. RED data and native checks pending.
- [ ] Review streaming extraction and admission. Preserve preflight
  single-disk and structural checks and add correct ZIP64 handling; do not
  merely delete the legacy 32-bit sentinels. Replace the arbitrary aggregate,
  member and compression-ratio ceilings only on file-backed paths that
  prove exact length while writing and do not commit partial staging.
- [ ] Close the whole-document semantic readers separately (metadata,
  manifest, soul, settings, resource/mastery and downstream state refresh).
  Derive metadata validation from format/claimed identities, not from a cap
  on legitimate bytes. Exercise actual Save -> cold Load -> next accepted
  turn for an expanded payload of at least 1 GiB; preserve the old active
  save at an induced failure cut. Windows qualification is separate.

Performance boundary: the read is owned by the current Save's canonical
lease and ordinarily opened file. Copy and SHA-256 use the same bytes; there
is no reusable cross-operation DATA key or separate cache. Writer mutations,
lease closure, failure or publication-recovery transitions cannot reuse a
previous stream. Completion revalidates the current file/lease after the copy.
File-backed publication and source revalidation retain their independent
transactional reads: a successful copy is not publication authority.

Causal RED at `310b626b4f4b087c23ab12ebb74ff118ddb17cfc`: the real ordinary
SaveGame succeeded for a 75,497,473-byte member but allocated 157,495,656
managed bytes within SaveGame. The official single-category test reached
the allocation assertion: 1 run, 1 failure, no skips/duplicates, 10.396 s
runner wall and complete owned cleanup (Linux, .NET runtime 8.0.34). The
prior build/discovery environment failures ran zero tests and are not RED.
This is cumulative managed allocation, not peak working-set memory.

The correction now opens the existing lease-owned stream for opaque members,
checks exact open length during copy and on completion, builds the SHA-256
claim from the copied bytes, and explicitly abandons a failed read. ZIP
format and all Load admission constraints are unchanged. GREEN, manifest
roundtrip assertions, affected portable save regression controls and
independent review are pending.

The pinned streamed producer (306d9c24) Passed 1/1 on Linux through the
official bounded runner: 72 MiB + 1 byte, exact entry bytes/hash/manifest, and
overall allocation below the size of that member. Baseline RED allocated
157,495,656 bytes. Fresh build 2:18.91, 0 errors; case runner 10.694 s, no
duplicates or skips, full owned cleanup. This is not an end-to-end Load or
a production speed claim. An earlier wrapper build failure ran zero tests.

Independent review found a separate Save regression: the streamed path lacks
the old transient source-open retry for Windows sharing/lock failures and Linux
errno 11. Do not treat the allocation result as acceptance. A new focused
released/exhausted real-file-lock regression is selected separately; no result
yet. Restore the old filesystem-layer retry policy only until the validated
source is open, before creating a ZIP entry. Do not replay after output starts.
Measure typical many-member saves too: the ordinary stream runs additional
fresh recovery checks, which cannot be removed merely to improve a benchmark.

Linux sharing RED at faef0d75 reproduced the one-open regression in both live
file-lock cases (2/2 failed the expected attempt-count assertion, complete
cleanup). The new opt-in stream policy reuses the same native transient-open
classification, 20 retries and 50 ms delay only before opening the ZIP entry.
Path and active lease are rechecked on each attempt; no read, successful
output or completion is retried. Metadata and original physical routes do
not opt in. Verification against this change is pending.

Focused Linux verification GREEN on exactly 4a795ab1 after fresh serial build
(2:22.22, 0 errors): 3/3 official cases, 16.637 s runner time, no skips or
duplicates, owned cleanup complete. Large payload retains exact length and
hash with bounded allocation. A lock that clears permits Save; an exhausted
lock refuses without a published archive or leftover staging. Independent
source re-review found no blocker for the bounded retry fix. No Windows,
post-open shrink, representative many-member timing, ZIP64 admission or
Save → cold Load → next-turn result is claimed. Raw diagnostics are local.

### Player-visible admission and cold continuity (WIP, 2026-12-07)

An archive accepted by a direct path is not enough. Enumerate it via
`GetAvailableSavesAsync`, then select the same filename and metadata from
the actual Load menu in a fresh process. Console and browser consume the
same listing service. The reader currently runs raw ZIP preflight and the
expanded/ratio budget before decoding metadata, and enumeration omits
archives when that read fails.

Establish causal controls independently for compression ratio (a 2 MiB
ordinary Save, well below either byte limit), expanded member size,
aggregate expanded size, and ZIP64 trailer versus central-member extra
fields. Use small standards-valid ZIP64 fixtures for format coverage.
The compression-only Save/list test is authored but unrun; it verifies
that ordinary Save returned success and the real compressed member crossed
only the ratio bar before asking for the real player list. No production
behavior changed in this checkpoint.

For the expanded 1 GiB or larger campaign journey, put a valid maximum
turn near the end of a sizable real story, verify restored file digests,
then verify the game loop uses that maximum and accepts exactly the next
turn. The StateManager refresh and GameEngine runtime binding each derive
a maximum: the former reads whole JSON/JSONL files; the latter follows
StoryService, whose current read builds a whole-byte image and a line list.
A one-pass scalar scan can permit operation-local reuse only for the same
proven session, owner/generation and unchanged story source set. Do not
share a listing result across Load or reuse stale turn state after a write.
Record prior-session preservation at an induced staging failure separately.
No cold consumer, runtime turn, Windows, or independent review result yet.

Causal Linux RED at a4db414b: serial build 2:14.58, 0 errors (167 existing
warnings). The official selection executed its one case; ordinary Save and
ZIP size/ratio assertions succeeded, then listing returned no entries
(`Assert.Single`, line 823). Case 0.771 s, runner 14.322 s, no skips,
duplicates, timeout or remaining owned processes. Confirmed the list gap
without reaching either expanded-size limit or calling Load. No change to
archive admission or runtime and no independent review yet.

#### Compression-only correction and inventory follow-up (WIP)

Remove the 200:1 refusal from shared archive admission while leaving current
member/aggregate ceilings, count, name budget, structural and exact
length/integrity guards unchanged. Tighten the positive service case to
select from enumeration, replace the active test payload, and recover the
exact original length and SHA-256 through a fresh SaveLoadService. This is
not a fresh process or a next-turn test. The former ratio-only refusals
tested a policy now superseded by owner direction; unrelated budget negatives
remain. There is no new cache or repeated production success-path read.
The existing format and per-member streamed/hash validation remain.
Build, focused verification and independent review are pending.

Separately test valid short-name saves at 8,192 and 8,193 actual ZIP entries
including metadata/manifest. Use tiny durable files to isolate count; measure
the 2 MiB UTF-8 name-sum gate separately with legal path components. Verify
list and Load, not just producer success. Record many-member Save cost before
changing its linear duplicate-path checks. Any indexed set must preserve the
current Windows/fixed-path case-insensitivity, Linux ordinary exact identity
and current archive-creation lifetime. Do not claim these tests or complete
inventory admission from the separate 1 GiB workload.

Focused Linux GREEN on `47d815c6`: serial build 2:04.73, 0 errors
(167 existing warnings). Official selections `save-list-compressible-ordinary-member`
and `portable-load-original-admission` completed 8/8; wall 19.407 s, no skips,
duplicates or timeout, all owned processes cleaned up. The listed archive
replaced the changed active file and restored exact length and SHA-256. This
is committed-byte evidence, not fresh-process/client readiness. Independent
source review found no production blocker for the ratio-only slice. Before
integration, reselect affected CI cases for the overall candidate. Fresh
client qualification must also verify the typed Load result shows no
failure, cleanup follow-up or continuation block. Inventory limits, expanded
size limits, ZIP64, real cold client and Windows remain outside this result.

#### Isolated admission boundaries and cold-continuation controls (WIP)

Linux, baseline `9f54bc96` (production code `47d815c6`). Invoked the
existing `ValidateTrustedArchiveBeforeMaterialization(Stream)` on real
generated ZIPs through a standalone PowerShell reflection probe. The
exact boundary on the left was accepted, and the right was refused by
the listed gate:

| Gate | Accepted | Refused |
| --- | ---: | ---: |
| Entries | 8,192 | 8,193 |
| Ordinary member, expanded bytes | 67,108,864 | 67,108,865 |
| Aggregate durable expanded bytes | 536,870,912 | 536,870,913 |
| Total UTF-8 entry-name bytes | 2,097,152 | 2,097,153 |

The aggregate probe used eight members at 64 MiB plus a separate one-byte
member in the refused case; no member exceeded its individual bound. The
name probe used 4,096 one-byte members and varied only the last path length.
No game metadata or manifest is needed to exercise this raw preflight.
Separately, .NET ZipArchive extracted the exact single one-byte lore member
from a valid single-disk ZIP64 trailer fixture; the client preflight
refused it specifically as ZIP64. The equivalent ordinary ZIP passed.
A member-level ZIP64 extra-field fixture is still needed.

These are causal probes, not ordinary Save, menu listing, extraction,
client cold-load or official category-run results. The next behavioral
case must use a real Save, list its metadata and verify exact bytes
through typed Load. Do not change exact declared-length, digest, path,
owner, staging, or rollback rules when lifting fixed budgets.

A compact probe of the existing StateManager JSONL scan returned 42
from turns 41, 42, -1. Put the actual realm marker after the largest
positive turn in the large valid story; assert both refreshed state and
runtime bind agree, then verify exactly one next accepted live turn.
Current readers differ for malformed rows and property casing: preserve
their respective contracts or document any intentional change separately.
Include a valid resource-rich cold path backed by the canonical resource
fixture and ledger/history agreement. Verify the exact signed visible
delta with a later capacity transition and an unrelated resource transition
present. Measure history parse, agreement and lookup before selecting reuse;
a large opaque fixture does not exercise them. No optimization, fresh client
qualification, or Windows run is claimed here. Raw probe files remain local.

#### Ordinary member boundary regression (WIP, not run)

Extend the existing Save → list → typed Load regression to run both an
ordinary highly compressible 2 MiB control and an independent 64 MiB + 1
ordinary member. Isolate the member ceiling below the aggregate gate,
then require Committed with no failure, follow-up or continuation block,
plus exact restored length and digest. The fixture streams both hashes
and never retains the whole payload; no shared mutable roots or cache.
The code and older admission negatives are unchanged in this checkpoint.

Linux RED on `a21ef7ad`: serial build 2:17.55, 0 errors, 167 existing
warnings. Official selection executed both cases: 2 MiB passed typed Load;
64 MiB + 1 saved successfully and met the archive assertions, then
enumeration omitted it (Assert.Single at line 831). Runner wall 14.325 s,
zero skips, duplicates or timeouts; owned-tree cleanup complete.

Remove the general 64 MiB member ceiling from the admission gate for
streamed ordinary payloads. The 4/8 MiB manifest/soul bounds and existing
64 MiB metadata and canonical JSON decoder bounds remain, as do aggregate,
inventory/name, format, path, hash and exact staged-length controls. Guard
the unchanged aggregate budget before addition for long descriptors.
Replace the superseded ordinary-size-only negative with exact aggregate
and overflow checks. The existing two-pass digest/staging flow is unchanged:
no new cache, shared fixture or removal of a fresh integrity check. The next
official run will verify both ordinary members and the original admission
controls. This correction has not yet been verified or independently
reviewed; it is not large-world, ZIP64, live-turn or Windows evidence.

The broad patch at `deb5b003` passed 9/9 Linux checks in 23.810 s
(no skips, duplicates or timeouts; complete cleanup; build 2:15.05 with
0 errors). Independent review found the test set did not cover eager
staged settings and profile reads or post-commit full story reads. This
overbroad admission is superseded, not accepted.

The new exception applies only to opaque top-level `lore/*.bin` payloads,
using exact normalized relative spelling with no child separators. The
earlier ceilings remain for all other files. Descriptor controls cover
settings, unresolved case aliases, story/profile JSON and nested binary
paths. No new cache; existing stream/integrity and checked aggregate
rules still apply. The ordinary turn-backup code may read the entire lore
payload later; this scope is Save/List/Load, not a large campaign or a
next-turn speedup. Narrowed patch build, tests and rereview are pending.

Narrowed Linux result on `fba7188a`: fresh serial build 2:24.90,
0 errors, 167 existing warnings. Official categories
`save-list-compressible-ordinary-member,portable-load-original-admission`:
9/9 in 26.046 s, no skips/duplicates/timeouts, complete owned cleanup.
The 67,108,865-byte lore binary was listed and restored with exact SHA-256
and length, Committed and no continuation blocker. The descriptor control
kept the old limits for eager documents and non-qualified paths.
Independent source rereview found no blocker for this narrow archive change.
No Windows, live post-Load turn, 1 GiB, or general limit-removal claim.
Next measure and remove eager reads that prevent broader admission,
including the duplicate history scan before runtime bind and the
per-turn lore backup. Keep stable data reuse local to the owning read.

#### StateManager JSONL scalar scan (WIP)

Use the framework's async line enumerator instead of materializing all
lines when StateManager only needs the maximum turn. No cache, change to
source scope, schema, malformed-file handling, or authority reuse. Other
readers (ordinary JSON, GameEngine/StoryService, browser story append,
resources, lore backup and the detached relay) are unchanged.

Standalone Linux baseline on the verified ordinary-load build:
95,436,880-byte JSONL, 40,960 regular rows plus max and trailing marker;
largest record 2,328 UTF-8 bytes excluding newline. The actual private
scalar method returned 42, engine method time 1.640 s, whole PowerShell
process peak RSS 211,224 KiB. Compact UTF-8 BOM/Cyrillic/mixed LF/CRLF inputs
returned 43 for a complete final max without LF and 42 before a terminal
realm marker. No relay parser or per-record transport limit is used here.
The new official integration cases verify both valid formats and disregard
the invalid file's earlier high turn without changing casing rules. Build,
official integration, independent review and same-input comparison pending.

Verified Linux on `13b14d1d`: fresh serial build 2:22.07 (0 errors,
167 existing warnings); official `save-story-turn-streaming` and
`save-list-compressible-ordinary-member` passed 4/4, runner 22.082 s,
no skips/duplicates/timeouts and complete cleanup. Independent review
found no blocker: both framework routes use the same decoder, BOM and
sharing; disposal on error and the entire failed file's exclusion remain.
The stream now stays open during parsing rather than buffering first.

Same 95,436,880-byte input in four fresh, interleaved PowerShell
processes, identical max turn 42 throughout. Prior peak whole-process
RSS 213,756 and 211,064 KiB; streaming 106,532 and 107,216 KiB.
Prior method elapsed 0.662 and 0.791 s; streaming 1.083 and 0.920 s.
This isolated scan used roughly half the peak memory but was not faster.
It still reads every byte and allocates individual lines, so the largest
record matters. It is not complete Load/Windows/live-turn evidence.
Before integration, reconcile the official selection against the whole PR.

#### Continue and runtime bind typed story maximum (WIP)

Keep GameEngine's participating-session boundary and move its maximum-only
read to StoryService instead of invoking the presentation inventory and
then reopening its files. The new max reader opens each top-level JSONL
once on the active canonical lease through the existing ordinary stream
(open-only sharing retry, Complete/Abandon, fresh session verification).
Old list and story views retain line counts and lastN. Shared discovery
keeps the top-level glob, order and story-scope validation; shared typed
decoder keeps case-insensitive names and per-row failure/skip behavior.
BOM detection and last line without LF match prior text decoding.
No retained source or authorization cache. Serial parsing stays per
line rather than retaining all typed entries; no largest-line bound.
Ordinary I/O failure yields no max from the incomplete file; invalid
authority remains visible. The StateManager recursive compatibility scan
is unchanged and cannot substitute for GameEngine's scoped typed max.

The Continue/bind test observes canonical reads, contrasting higher
StateManager-only nested/legacy material with a malformed higher typed
row and a correct top-level max. The separate staged browser menu
control preserves nonmutation evidence. Baseline two reads per eligible
file identified by source; not yet a measured reduction. Linux build,
both paths, and independent authority review are pending. No new
archive allowance, true large client journey or live turn is claimed.

Before running the candidate, source comparison found an extra recovery
call in the shared backup/save stream route. The previous StoryService
local byte read did not attempt that recovery. Keep it on the original
save and backup entry point; expose a read-only ordinary stream operation
that verifies session and file authority without recovery at the same
boundaries, keeps open-only retry, and shares physical opening/completion.
The staged menu control now creates and checks an actual story read while
proving the browser state tree unchanged. The earlier broad stream caller
is superseded and was not tested or accepted.

Verified Linux on `f8b87aeb`: serial build 2:15.82, 0 errors,
167 existing warnings. Official `save-runtime-story-turn-streaming`,
`portable-story-read-export-linux`, and
`save-list-compressible-ordinary-member`: 14/14 in 30.141 s, no
skips/duplicates/timeouts and complete cleanup. Actual Continue and
runtime bind each observed exactly one canonical opening of each of
two top-level stories, max 42. StateManager independently scanned the
compatibility inputs and resolved 1100. A staged browser description
read its actual top-level story once without changing the recovery tree.
Existing list/read/export and opaque binary Save/List/Load remained green.
Independent source review found no blockers; opening and finalization
retain fresh file/session checks and no new ordinary backup recovery.
Observations count typed file opens, not separate StateManager scans,
physical byte totals, elapsed read cost or lease duration. User-facing
full story list/export, ordinary JSON, browser history append and
prior-turn backup are outside this change. No large-archive limit,
cold Load journey, live accepted turn or Windows result is implied.

### 2026-12-08: browser story writer resource baseline (WIP)

The ordinary browser finalizer routes via `AppendBrowserStoryAsync` to
`StoryService.AppendOriginalBrowserTurnAsync`, under the pending-action lease.
The late browser terminal route uses the same adapter. The console finalizer
uses a different QTE-aware story entry point. The writer reads and parses the
prior history to detect action/generation duplicates, the trusted ordinary
append creates before/after byte images again, and the writer verifies and
hashes a complete readback. Accepted browser recovery separately rereads the
story and validates the prefix proof and unique bound row; its current proof
length is an `int`. These are distinct from the startup scans.

An isolated Linux probe used the actual writer on the unchanged `de0d01a7`
runtime assembly: real local writer and current canonical lease, a typed
browser binding, no QTE offer, one disposable world/process per size. Fixture
history contained monotonically numbered UTF-8 JSONL rows with Cyrillic text,
a BOM, and LF endings. The positive control checked prior prefix SHA-256,
the exact appended row, the proof's complete-prefix digest and length, and
the row's action ID and generation. A second invocation with the same binding
was refused and left the exact story bytes and generation unchanged.

| Prior history bytes / rows | Writer wall | Managed allocation delta | Process peak when writer returned |
|---|---:|---:|---:|
| 16,778,160 / 8,193 | 1.051 s | 471,178,400 bytes | 472,465,408 bytes |
| 67,110,039 / 32,758 | 3.443 s | 1,877,789,200 bytes | 1,667,805,184 bytes |

Allocation is cumulative over the writer interval; process peak includes the
preceding fixture/admission work. Neither number is live browser memory or a
Cold Load + turn result. No real queued browser action, terminal recovery,
QTE proof, autosave, UI, GM relay, or Windows was executed by this probe.
No code or size constraints were changed. Independent review remains open.

For subsequent implementation keep the existing owner/lease and atomic
publication, exact prefix/row proof, and refusal on duplicate or malformed
input. Address replay validation as a separate consumer, including lengths
beyond signed 32-bit range, without weakening it to a digest supplied by an
untrusted caller. Reuse operation-owned prefix DATA only when its path,
generation, file identity, exact byte count and digest join the active writer;
final installation/readback must remain fresh. Do not treat a cross-turn
history cache or an append that bypasses the existing writer as the fix.

### 2026-12-08: aggregate admission for streamed lore binaries (WIP)

RED on `f48c2313`: an actual Save with one 536,870,913-byte top-level lore
binary and normal current-world state wrote one ZIP successfully, but the
actual picker returned no entries. The typed admission independently returned
the exact aggregate durable expanded-size refusal. The archive was removed
with its disposable local test root.

Exclude only the already qualified opaque `lore/<name>.bin` payloads from the
512 MiB aggregate allowance. The route uses the same exact lowercase shallow
path predicate as the existing per-member exception. This changes neither
admission of ordinary JSON, config, story or other still-eager members nor
their aggregate ceiling. Archive path, central-directory, per-entry exact
expanded length, manifest hash, stage/namespace revalidation and generation
checks are unchanged. No reuse or cache; the opaque bytes still go through
verified streaming. Time the existing staged-readback markers separately
from extraction on the future full-scale run.

The existing compressible-member category now includes a genuine Save,
picker and fresh-manager Load with a 512 MiB + 1 byte lore member, byte-exact
SHA-256 and committed outcome assertions. The descriptor test confirms that
this exception does not consume or relax the allowance for other members.
GREEN, independent review, full cold process continuation, hard disk failure,
Windows and a live relay turn are not yet qualified in this checkpoint.

GREEN at `82e97512`: fresh Linux build 2:05.26, 0 errors, 167 existing
warnings. Official `save-list-compressible-ordinary-member` and
`portable-load-original-admission`: 10/10, 40.031 s, complete selection and
cleanup, no skips/duplicates/timeouts. The 536,870,913-byte Save/List/Load
case took 19.951 s including its independent readback hash. It used a fresh
manager, not a cold client process. A separate typed run on that build
committed and restored identical bytes at the same size: Load 13.085 s,
extraction milestone 3.324 s, the two service revalidation intervals
0.463/0.385 s and both manager start-to-candidate markers 0.394/0.456 s
(the latter include preceding generation/recovery work). No retry observed.
These are logical validation intervals on a compressible fixture, not
physical I/O measurements or a speedup claim. Other archive limits, the
1 GiB continuation and the reviewer gate remain open.

### 2026-12-08: typed Linux Load over 1 GiB and real file-write refusal cuts (WIP)

At `e81d8312` (unchanged runtime from `82e97512`), a disposable ext4
root received an ordinary Save with one highly compressible 1,073,741,825-byte
top-level lore binary. The actual picker listed it. After replacing the live
member with short text, a fresh manager opened the same archive and returned
Committed with no follow-up or continuation block. The restored length and
independent streamed SHA-256 matched. In this run: 30.723 s for the entire
probe, 23.104 s for Load, 8.265 s to extraction, 92,448 KiB child peak RSS.
The four post-preparation candidate intervals were 0.769/0.755 s and
0.738/0.744 s (manager intervals include preceding recovery/generation
work). Ext4 available capacity, sampled every 150 ms, decreased by about
4.00 GiB at the lowest observed point and returned to within 20 KiB of
baseline after cleanup; that is a volume observation, not an exact per-file
physical peak or a requirement for every filesystem.

On a separate tmpfs fixture with a 1,048,589-byte after-image and a
524,295-byte before-image, CommitStaged observed all four live physical names:
1,048,589-byte extracted and installed files, plus 1,597,368-byte active and
1,597,367-byte staged frames (5,291,913 total logical bytes). In two separate
fixture processes a Linux per-process file-size limit triggered actual
kernel write refusal without consuming shared space. During extraction Load
returned NotLoaded without publishing intent. A limit armed after the intent
was durable allowed live installation but stopped commit-frame writing;
Load returned RolledBack before staging the decision, with failure retained
as follow-up and continuation not blocked. Both cuts retained the exact live
inventory, file hashes, generation and source ZIP. Checked scratch and
journal artifacts were cleaned. This is EFBIG, not ENOSPC, disk quota or
uncertain-decision cold recovery.

No gameplay, product code, cap or cache changed in this block. Narrow
independent source read of `82e97512` found no blocking regression in its
existing shallow ordinal predicate and non-exempt aggregate checks. The
1 GiB workload does not qualify a cold game process or the next live turn,
nor Windows, ZIP64, arbitrary save shapes, or other remaining guards.

### Autosave retention counts hidden archives (Linux causal RED, WIP)

Disposable worlds, exact runtime and integration build at `50d2545d`.
The typed autosave at turn 40 was listed and restored its saved marker.
The typed autosave at turn 41 then committed without a reported failure;
its ZIP had 8,193 entries and 1,261,040 expanded bytes. It was hidden by
ordinary picker admission at the current 8,192-entry preflight cap. At
MaxAutosaves=1 this replaced the sole listed archive with zero listed
archives. A small valid turn-41 control kept normal one-slot rollover.

At MaxAutosaves=2, both physical files survived turn 41 but only 40 was
listed. A small valid turn 42 committed and listed, yet retention deleted
40 and retained hidden 41. A small valid 43 then displaced 41; both 42
and 43 were listed and independently restored their own marker through
typed Load. Physical creation order was verified at each transition.
No real saves were touched. This is not a new limit removal or a fix.

Checking only the incoming archive before pruning misses the second
failure. Before changing runtime, reproduce both cases as regressions
with the existing save/cleanup owner; include the valid 43 control,
retention-lease failure controls, and distinguish physical inventory from
admission and complete Load. If the entry cap is lifted before this test
runs, use a fixture still excluded by the current admission contract.
Evaluate retention against the admitted set under the existing cleanup
lease, using the ordinary metadata reader rather than the public picker
loop or a full Load. An unavailable or refused member is not automatic
deletion authority. Preserve fresh image/identity checks before cleanup
publication; decide explicitly how to bound retained inadmissible data
without consuming playable slots or silently deleting an unknown file.
Only classify when pruning is possible, once per archive per cleanup
decision as needed; carry no cached admission across leases or changes.
The cold app and next real GM relay turn remain separate outstanding gates.

### Explicit cold console Load over 1 GiB (Linux WIP)

On unchanged runtime `6c892d33`, the actual Save producer wrote a manual
archive from a validated synthetic Mortal bootstrap with a 1,073,741,825-byte
shallow opaque lore binary. A new .NET console process with no active world,
no bridge and only that archive plus muted local settings selected the
exact ScaleProbe row through the actual main-menu Load option (not Continue).
The client printed committed Load and returned to the Mortal player prompt.
Selection took 11.649 s from launch and Load submission to prompt took
32.712 s. The separate Load observation bound was 120 s; this is a fixture
bound, not a new product timeout. Child peak RSS was 133,240 KiB.

After stopping the owned client without submitting a turn, an independent
1 MiB-chunk observer checked the archived member through EOF/CRC and the
installed file against the exact manifest length and SHA-256. Digest:
`6d9bfe50425f2dfe4e2ac07efee1f0bc9d567348ad4aed62704ffe6f5884e9a8`.
The original archive (1,054,385 bytes) matched its prelaunch digest. The
observer took 4.041 s, peak 25,092 KiB, separate from the client. No pending
request/repair or GM owner artifacts appeared in this profile. This is
explicit cold restoration and return to input, not a normal shutdown:
the isolated observer run stopped its own process at the prompt. The old
small-archive menu-exit automation did not qualify on this path. A genuinely
played world's first accepted live relay turn and normal closure remain
unproven. No product source, archive guard, bridge or gameplay changed.

### First player action after cold Load: Linux causal RED (WIP)

At runtime `2749181a` (unchanged Save/Load code from the preceding
checkpoint), two disposable console processes each explicitly loaded the
same synthetic Mortal bootstrap shape, with a 4,097-byte or a
1,073,741,825-byte lore member. In each run a 512 MiB managed-heap ceiling
was deliberately set for the diagnostic process only. Each received one
ordinary player action after the Load confirmation and fresh player
prompt. The small control produced the exact turn-1 request, pending
snapshot and authority file in 2.323 s. The large client emitted its
preparation error and produced none of the three files. Its game diagnostic
records OutOfMemoryException at MemoryStream capacity construction via
CreateOrdinaryReadBuffer, ReadOpenedOrdinarySnapshotAsync and
CreatePreTurnBackup. This is an in-process read before bridge dispatch,
not a bridge limit, game timeout, or a measured unrestricted-memory result.
The observer's 45-second wait for a signed request is not the time of the
failure. No action was repeated, no response was supplied, and neither
process accepted a turn.

A separate exact working-build NativeLineage smoke check used the ordinary
Linux launcher, the maintained local relay and an empty queue. It reached
Running and Ready, accepted the original identity-scoped shutdown and
exited 0; the native host guardian verified ECHILD, no emergency signals,
deadline or failures. That check sent no game request and is not the
post-Load live run. No API or provider connection was added.

Next production slice: bound memory in ordinary rollback capture without
excluding valid lore or bypassing the original canonical lease. Keep the
legacy/browser transaction routes unchanged unless separately qualified.
Use existing ordinary stream open, sharing retries and Complete/Abandon
fences and the trusted file-image publication machinery; do not copy
directly to a canonical rollback name or cache ownership across leases.
Snapshot publication and repair restoration have separate eager readers.
Check exact captured bytes/digest, rollback replacement/admission, partial
cleanup and corrupt later-member refusal before counting the next real
relay turn. This checkpoint changes no production code or limits.

### Ordinary opaque lore rollback capture: bounded-memory candidate (WIP)

Only ordinary shallow lore binaries enter the existing file-image publisher
for an absent rollback name. Browser-local/legacy routes, other member
shapes and an existing backup keep the previous writer. The ordinary
stream uses the existing sharing-open retries and Complete/Abandon.
Its SHA-256 is retained for this one capture under the caller's existing
lease; it is not an authority or cross-operation cache. The image publisher
still independently compares length and digest when it reads the source,
checks the current generation and validates the declared absent destination.
No new scratch directory, history limits, read policy, or recovery path.

Before the candidate, actual Linux engine capture of 67,108,865 bytes
produced the exact sibling but allocated 652,825,576 managed bytes.
With the candidate, the same entry point allocated 4,482,848 managed
bytes; the original, recorded and published digests matched. A separate
1,073,741,825-byte case under a diagnostic 512 MiB managed heap allocated
4,514,224 managed bytes; the same exact comparison passed. Same-length
source mutation after the initial read was rejected by the image publisher
as uncertainty and did not publish a backup. Evaluate whether a detached
candidate is warranted to preserve ordinary failure classification and
bound repeated physical reads. The original publisher's rejection/cleanup
semantics are not bypassed here. These are focused current-engine
component probes, not a throughput claim or an accepted live turn.

Pending: named integration checks and independent review, actual cold
Load -> signed request -> accepted relay turn -> normal closure. Signed
snapshot construction, repair obligation/resubmission comparison (exact
and semantic JSON), and restoration are separate; they still have eager
paths. For the eventual repair test, use an unchanged large lore member
and one genuinely changed small GM-owned member, and preserve the
Unobservable disposition and the legacy decode fallback. Windows unrun.

### Pending turn snapshot member capture (WIP)

At parent `58f197c9`, the first post-Load action on Linux got past
rollback capture with 1,073,741,825 bytes of lore and then exhausted the
diagnostic 512 MiB managed heap when the snapshot producer tried to
read its chosen member into a byte array. No request reached the relay.
A focused run against that same member method on 67,108,865 bytes
copied exactly but allocated 651,860,664 managed bytes and failed its
allocation assertion.

The candidate uses the same create-only image publisher for an ordinary
shallow binary lore member in the pending snapshot. It preserves the
choice of current path for validation-only members and otherwise uses
the rollback path when one is recorded. A missing chosen source leaves
both maps untouched, even if its other counterpart exists. Browser and
legacy owners, occupied destinations, and other members keep the previous
writer. Map and callback publication still follow the completed write.
The digest is taken from the actual selected source and is reused for
the snapshot map only after the image publisher independently validates
length, digest, current generation, and the absent destination. No
authority/cache crosses the lease. A same-length change that invalidates
the source may still surface the publisher's conservative uncertainty.

On Linux a fresh build (51.88 s, 0 errors, 17 warnings; both changed
source digests present in its PDB) passed these focused component probes:
67,108,865 bytes from the rollback source (3,516,264 managed bytes);
the same size from current rather than rollback (3,512,896 bytes);
absent current with rollback still present (no map or snapshot);
1,073,741,825 bytes from rollback under the diagnostic 512 MiB managed
heap (3,547,512 managed bytes). Each present copy matched exact length,
recorded SHA-256 and an independent streamed read of the destination.
The original pre-turn rollback producer also still copied 67,108,865
bytes exactly (4,508,904 managed bytes). These are component probes,
not signed staging or accepted gameplay; no raw logs are committed.

The remaining ordinary preparation reads are separate: creating
detached authority and rebuilding it on ordinary authenticated readback
after request projection. Both must freshly hash the actual rollback
backing file without buffering opaque lore. Preserve the legacy text
path and each admission mode, including ordinary public read recovery
and its conditional followup. First verify that the actual stage returns
a validated context on the large input, not just that the request file
appears. A cold Load followed by an accepted relay turn and normal
closure, repair/restore coverage, named integration and independent
review remain open. No Windows run.

### Local GM daemon admission scale: bounded causal RED (WIP)

Linux baseline: clean `be0c60b66502de001e773e448d4b636e6e8a8f89`,
.NET 8.0.34, PowerShell 7.7.0 (fresh client build 45.24 s, 17 warnings,
0 errors). This isolates the existing participating daemon storage
exchange used by the pre-dispatch second read. It is not a GM provider
request, prompt-size measurement, or full daemon/relay verdict.

A disposable session with an exact small request witness and two
8,388,609-byte evidence files (pending snapshot and rollback sibling)
returned a 22,370,332-byte response. The C# exchange allocated
125,023,432 managed bytes during request-end, separate from transmission.
The actual packaged PowerShell reader and participating helper, with the
observed generation carried into the evidenced read, returned both
files and the request. The receiver allocated 741,180,664 managed bytes
in 2.445 s across chunk handling, reassembly, JSON and verification.
A wrong request witness was refused; the C# endpoint then returned a
17-byte mismatch response rather than the batch. Allocated bytes are
cumulative, not a peak-RSS or peak-heap estimate.

With two 67,108,865-byte evidence files the C# exchange reached
request-end (273-byte query) and exhausted a deliberate diagnostic
512 MiB managed heap before a response header. No game action was
dispatched. Independently, the watcher-shaped tree request
(output, game_state and lore) with three 8,388,609-byte lore copies
returned 33,555,315 bytes and allocated 220,646,008 managed bytes on
the C# side; the actual watcher only consumes time and length for its
filtered paths. This tests the tree exchange, not the live stall
timer. For the intended two 1,073,741,825-byte images, Base64 alone
would be 2,863,311,536 bytes, before the current single UTF-8 response
array's JSON overhead. This last figure is computed, not a failed
one-GiB daemon run.

Next: complete client-side signing/readback separately, then qualify
the maintained daemon with an explicit fresh digest observation for
byte-hashed backing files. Keep the manifest/request/authority byte
witnesses and generation checks before and after as now; reject
missing or changed backing files, malformed/overlapping observations,
and wrong hash/format. Keep full-data consumers unchanged and retain
legacy decoded-text behavior for the modes that use it. The watcher
needs a separate metadata-only observation, not a weakened digest.
Check the real packaged PowerShell+client pair on thin and paired
inputs, document bytes transferred and closure, then qualify the full
cold Load, dispatched relay turn, acceptance, and normal exit. No
API, production source, test selectors, or packet ceiling changed.

### Skip the unused settlement watcher baseline (WIP)

The coupled daemon still reads the output, game_state and lore trees
when it must watch a submitted turn. It no longer initializes that
watcher after capturing a correlated terminal result, since this route
cannot enter the wait loop. The initial snapshot admission, exact
current-request checks, terminal/repair reporting, observed-key handling
and final status are unchanged. No memoization: each genuine wait still
takes its own current baseline, and the other source observations keep
their original lifetime and freshness. No timeout or dispatch changes.

A PowerShell 7.7 component probe executed the original daemon's exact
turn function and watcher entry points with controlled I/O. On 6bb24aef,
preexisting success, success with repair, error and conflict each took
one unused tree read without dispatch or a poll (four causal failures).
With this guard all four take zero tree reads; each still emits a
correlated report and observation, and restores running status. The
submitted control still takes one baseline, dispatches once, polls once,
admits the request twice, and preserves repair grace. This is not the
full native or live relay; a production metadata-only watcher remains
separate. Running wait elapsed still counts sleep/poll iterations, not
synchronous verification or baseline wall time. Keep both clocks visible
in the later shaped and live gates before changing timer semantics.

### Live baseline and post-Load daemon status refusal (2026-12-11, Linux WIP)

At runtime e5863f1d, a disposable ordinary Chaos Sea game was created with the
built-in Elyara preset. The maintained local NativeLineage bridge sent one
real player request to the relay; Лориан read the actual request and authored
the GM reply. Client acceptance joined the executed reply to exactly one new
story row and the turn-1 autosave preserved those exact story bytes. Client,
bridge and daemon exited 0 with EOF; the original Main stop and daemon
settlement were acknowledged, and the host guardian reached ECHILD without
deadline, failures or emergency signals. This small control used no size
payload, API, provider call or simulated accept.

A derived test copy of that autosave preserves the accepted story. It adds an
inert 1,073,741,825-byte shallow lore binary and uses only test-local launch
settings; the original archive is unchanged. A new console process used
explicit Load (not Continue, no active Main at selection), opened the exact
turn-1 picker row and returned to the player prompt. The original accepted
story and streamed lore length/digest matched before a fresh native bridge
reached Ready. Its new daemon then stopped with
`Fresh guard cannot adopt preexisting daemon status.` The previous autosave
had archived `game_state/control/gm_daemon_status.json`, restored byte-exact
by Load (SHA-256
`daaa963825508e2f3f7172301f3f71c7a545115d3464494f64ca9efb849662dd`). No new
player action was sent. The original bridge verified logical stop; the
daemon exited 1 and ordinary client/daemon settlement was not qualified;
the host guardian reported ECHILD, without deadline or emergency. Earlier
fixture-only ANSI, temporary-volume/observer and package-placement attempts
do not qualify as production failures or successes.

Preserve the daemon's fresh guard. New Save must not enroll that runtime
status; historical archives keep their existing full manifest and digest
checks, including the old member, then must not stage that member as game
state. Do not reclassify it for original archive manifest admission. The
change should reuse that existing source validation, not re-read a validated
member for disposal or cache the current status. Successful post-Load
dispatch, client acceptance and the new autosave are separate gates.

Focused official Linux category `portable-save-daemon-status`: baseline
1/4 passed (mutated historical payload refused); 3/4 failed at the expected
runtime-path assertions (manual Save, autosave, valid historical Load).
The narrow candidate passes 4/4 with complete runner-owned cleanup and no
skips or duplicates. It does not mutate live status on Save, and keeps
historical archives listable with original digest checks, unchanged archive
bytes and exact ordinary restored data. No change to daemon guard,
production archive limits, unrelated lifecycle files or historical format.
The candidate is WIP, not independently reviewed or merged.
