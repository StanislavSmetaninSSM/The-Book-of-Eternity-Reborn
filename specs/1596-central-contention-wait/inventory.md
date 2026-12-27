# Common contention inventory (T001, in progress)

Inspected source: 82b69786190ff2f6756fd0d47a58a9365881f519.
This is a boundary audit, not a runtime failure count. All listed gaps
are source observations unless otherwise stated. No native Windows
execution or new Linux tests are claimed here.

## Rules for disposition

* **Acquire**: a verified busy result from the actual atomic acquisition,
  before any irreversible effects. Wait on the same original resource with
  1/2/4/8/16/32/60 seconds, then 60 seconds, cancellation and fresh validation.
* **Yield**: the original must first release any scope needed by its blocker.
  Only a positively closed pre-effect operation may be resumed; distinguish
  this from a new command and a post-effect observation.
* **Resume observation**: original action already has an established effect
  or an unresolved publication record; only the original outcome/readback
  may continue, never the mutating body. A true unknown stays unknown.
* **Defer**: a diagnostic-only poll may return a typed busy observation, not
  absent bytes, successful read or a changed game state.
* **Refuse**: permanent failures, invalid/replaced identity, an unsupported
  namespace, malformed data and lost/unconfirmed operations do not enter an
  unbounded wait. An equal HRESULT/string in a callback or read body does
  not establish an acquisition conflict.

## Physical boundary rows

| Actual boundary | Current behavior and scope | Decision / required evidence |
|---|---|---|
| Core/OrdinaryContentionWait.cs, OpenFile[Async], OpenPublicationFile | Common schedule, exact .NET constructor sharing, callback/revalidation outside catch. | Reuse one policy; test actual open before effect, cancellation, nonsharing and body exception. No authority cache. |
| Core/PhysicalFileAuthority.cs, OpenReadFile | Tagged OriginalProtectedReadSharing only at supported stream acquisition; handle/namespace validation outside. | Preserve protected scope and validate original after waiting. |
| Core/FileSystemManager.cs, ReadFileSnapshotUncachedAsyncT607Original and synchronous snapshot | Exact tagged busy uses common wait after open scope unwinds; additional 50ms fallback by HRESULT, sync only before initial validation. | Trace native parent handle failures and callback provenance; eliminate duplicate broad classifier only with equivalent verified operation result. |
| Core/FileSystemManager.OrdinaryReads.cs, OpenValidatedOrdinaryFile and ordinary bytes sync/async | Exact tagged busy available; legacy finite retry in outer read preparations; DATA/cache paths and writer lease retained. | Audit every caller's lease/root and releaser dependency. Test real held file, cancellation and same original source; no repeated body. |
| Core/FileSystemManager.OrdinaryReadStreams.cs, OpenOrdinaryReadFileCoreAsync | Exact wait is opt-in; image ordinary branch excludes worker, BrowserLocalAccess, original browser; Save/Story callers opt in and hold canonical lease. Read-only image path opts in. Legacy finite path remains. | Do not make all held-lease cases wait blindly. Show blocker can release without this lease; otherwise yield at caller's enclosing original owner. No reread of completed stream. |
| Services/SaveLoadService.cs, ReadOrdinarySaveMetadataWithRetryAsync | Additional short retry around shared stream opening; exact policy already requested. | Classify what remains eligible including former finite errors; use distinct busy from invalid ZIP/unavailable archive, never treat busy as missing/evictable. |
| Core/FileSystemManager.cs, AcquireCanonicalWriteLeaseCoreAsync | Shared wait if explicit bound original callback; otherwise broad IOException 50ms loop before exact final CanonicalLockContention. tryPhysicalLockOnce exists. | Admission boundary decides whether hold/release is safe; preserve try-once/outer owner coordination, narrow actual constructor error. |
| Core/FileSystemManager.cs, AcquireSessionLifecycleLeaseCoreAsync | Exact wait when opted-in; otherwise broad finite constructor loop. Main may already be acquired. | Same hierarchy requirement; no waiting in scope needed by releaser. |
| Core/FileSystemManager.MainRunFence.cs / GmSessionRunPersistence.cs | Staged Main metadata + final record typed busy; readback after rename has separate continuation; existing exact owner progress protocol. | Do not repeat a publication after rename. Keep separate pre-plan compare vs durable readback and original PID/epoch/owner fencing. |
| Core/FileSystemManager.{ImagePublication,LoadReplacement,LoadNamespace,TrustedLocalStorage}.cs | Only confirmed RolledBack outcomes delegate to CanRetryConfirmedRollback; broad legacy finite errors still possible after proved rollback; exact constructor sharing can wait. | Retain rolled-back proof and inspect each failure source. Permanent error is not temporary merely because rollback completed. No committed/unknown replay. |
| Core/FileSystemManager.cs, DeleteFileIfCurrentAuthorityAsync / DeleteFileCore | Broad IOException or UnauthorizedAccessException loop surrounds full operation (before/after hooks, namespace probes, handle open/identity/hash, actual delete). Identity-bound recovery callers supply canonical lease and exact identity+hash. Legacy CompareExchange and standalone Delete record intent outside loop. | Split actual acquisition and effect boundary. Do not simply increase 50ms loop. Test actual pre-effect open busy (Windows), permanent denial one attempt, callback with identical numeric error not busy, replacement identity refusal after release, no mutation-body reentry after failure/unknown. Unchanged successful native delete proof. |
| Core/PhysicalFileAuthority.cs, OpenForRename / TryDeleteFile / MarkOpenedObjectForDeletion | Native Win32 CreateFile error wrapped by CreateIoException into plain IOException with inner Win32Exception; generic HResult does not expose ERROR_SHARING_VIOLATION 32 / ERROR_LOCK_VIOLATION 33. OpenForRename is Windows-only. TryDeleteFile Windows combines acquisition and SetFileInformationByHandle; on Linux File.Delete unlinks an open inode and does not imply sharing refusal. | Tag native errors at the acquisition boundary using actual captured Win32 code, not generic exception/HResult on whole body. Distinguish deletion disposition from acquisition. No Linux claim that native Windows delete was tested. |
| Core/FileSystemManager.BrowserLocalStorage.cs, ReadBrowserStorageEvidence / ReadLocalDarenProfileAsync | Raw ReadAllBytes[Async] under existing canonical lease, namespace and operation validated before/after. Actual users are console rollback, browser manifest/marker/recovery, Daren profile publication and refresh. | Required evidence must not be fabricated absent; classify exact acquisition under owner dependency. Test held evidence/profile while owner and namespace remain current and replacement/postread error controls. |
| Core/FileSystemManager.GenerationSnapshot.cs, ObserveLocalGenerationSnapshot | Exact tag only for cold Load/Init seed without a scope; other callers read below generation fence and cannot recursively invoke that fence. | Central wait must stay below fence or yield caller; no recursive verification. Distinct genuine unheld/held scope tests. |
| Core/FileSystemManager.OrdinaryReads.cs, ReadDirectCurrentValidationTextSync | Three raw fallback text reads deliberately exclude ambiguous inherited/worker/browser admission, while independent current exact owner uses common wait. | These are real validation callers (items/crossrefs). Not safe to put an unlimited wait into exclusion branch; need exact scope or positively closed deferral. |
| Core/FileSystemManager.BrowserOriginalAdmission.cs | Initial pending/manifest tagged constructors only; raw opens for original bytes, receipt history, rollback hash and snapshot hash. Entry point occurs under different admission cuts. | Inventory caller dependency before extending. Pre-admission wait is not permission to retry after recovery, after publication or under an owner required to release. |
| Core/TrustedLocalFilePublication*, WorkerRunLedgerPersistence, GmSessionRunPersistence, ReversibleFilePublication | Raw stages, durable journals, flush, rename, cleanup, readback; many are post-effect. | Classify by exact cut, not syntax. Reopen original readback with immutable plan when proved safe; never replay arbitrary outer publication. |
| BookOfEternityGMBridge/Program.cs, LoadBridgeStartupConfigAsync | Common schedule for exact startup constructor busy; tentative LoadBridgeConfig has broad fallback to default, no authority. | Check actual startup paths; a busy config must not choose different backend, while native launch/transport uncertainty never triggers dispatch retry. |
| tools/gm-relay/relay_contract.py | Python mirror schedule; execution_gate uses native flock/locking on stable, never-unlinked inode; cancellation before publication; read_bounded raw open/read; atomic_write_once writes private stage, fsync, links, unlinks stage. | Preserve exact gate and identity. Python regular open on Linux does not honor .NET advisory locks by itself; must use intended cooperative protocol for shared data. Do not retry entire atomic_write_once after link or cleanup failure. |

## Logical owner and command rows

| Boundary | Evidence and state | Decision |
|---|---|---|
| FileSystemManager.BrowserOriginalAdmission, BrowserOriginalPhaseRefusal | Issuer, generation, actionId, phase, cut fixed; only initial admission/before recovery are tagged pre-effect; Other is excluded. | Deferral only after validating actual original tuple and closing original without uncertainty. No fabricated bytes or durable state. |
| GmMainParticipatingControl.Daemon / gm_main_operation.ps1 Invoke-GmParticipatingConsumer | Existing transport freezes close/outcome; nested use cannot reconnect. Failure path preserves closure receipt and publicationUnknown. | Common command driver must preserve original identity, close, effect and no-replay; never blindly rerun a scriptblock after an exception. |
| game_master_daemon.ps1 optional diagnostics / pending selection | Real #1516 failure: terminalProcessing from an active browser original, after terminal signal. Optional diagnostic killed daemon; narrow prior fix handled first handoff, but repeated same pending read was refused on later loop. | Reproduce on real source; yield optional calls as typed unchanged/temporarily busy and required coordination at original admission, do not assume read success or mark accepted. Prevent same original dispatch twice. |

## Remaining enumeration

The direct source search identified 40+ C# files with raw File/Stream,
including isolated E2E fixture/observation, Load private staging,
image destination, package identity, /proc and systemd/bridge handle
reads. They must be classified by ownership and phase, not blindly
wrapped. Continue through PowerShell native file calls, Python queue
consumers and helper command interfaces. No claim that T001 is complete.

For performance, retain invocation-only backoff state, no extra full
history read/hash per poll, no cache of authority, no diagnostic polling
that restarts work. Record attempts, elapsed wait and actual effect count
from real stress, not merely total suite duration.

## Launcher/relay continuation: first bounded implementation block

* PowerShell launcher `Read-BridgeStatusText` had exact pre-open sharing
  classification but a separate 50 ms polling loop. `Read-GameConfig`
  returned default configuration when the original file was busy.
  The latter is before startup and no command is dispatched. Both now use
  `Open-GmOrdinaryReadFile` in the already shared gm_main_operation.ps1.
  Its schedule mirrors the common C# and Python policy (the legacy Desktop
  shell cannot load the .NET 8 client); it retries only Open, returns absence
  only for the original missing exceptions, and exposes typed pre-open
  deferral. Status wrapper retains original before-IPC marker; unbound
  mutations and dispatch still defer for original identity recheck rather
  than wait and send stale commands. No new read, decode, or IPC replay.
* `Copy-GmCanonicalFile` reads bytes inside an already participating Main
  consumer before destination mutation. Its source may itself be required
  by an owner; classify its real dependency before using the shared helper.
  Worker task file read is an independent proposal producer before worker
  dispatch; need verify original worker task identity and caller lifecycle.
  Worker dry-run output is an effectful private file; do not loop its body.
  Daemon external log append is optional diagnostic, not canonical evidence.
* PowerShell transport command-sharing progress messages represent an in-flight
  original command. They are not new file access retries. Existing bounded
  watcher/poll intervals are not automatically contention waits.
* Python relay reads must distinguish cooperative flock from Python/Linux
  ordinary open that does not itself enforce the .NET sharing convention.
  Stages, link publication, cleanup and closed acknowledgement remain
  separate cuts. This block does not alter Python or logical owner paths.

Evidence (Linux PowerShell 7.7; tests with separate physical flock holder):
  RED schedule first delay 50 ms instead of 1000; RED config returned
  while the holder was still active. Both verified before production edit.
  GREEN seven independent probes: actual 1000/2000/4000 ms sleeps, configured
  false preserved after release, status lookup, status request pre-transport,
  exact dispatch not-written/busy, unbound command before IPC, and legacy
  shutdown busy without fallback. Existing three Linux guide cases pass
  (partial profile, missing, malformed). No native Windows execution.
  This is a cheap independent fixture; only the lock acquisition retries,
  no repeated JSON parse or same command, no authority caching. Short
  waits now use real elapsed schedule rather than 50 ms repeated opens.
  Official category neighbors and independent source review still pending;
  no full feature acceptance or main merge. T001 continues, T002 has
  reproduced physical pre-open failures in launcher only; actual logical
  browser owner baseline and broader stress remain outstanding.

### Launcher permanent refusal companion

After the shared-acquisition block at 3987eed1, the outer startup config
catch still covered acquisition and stream read, so a permanent physical
refusal could become default configuration and a new endpoint. RED on
an actual directory at config.json: Start-Bridge reached the guarded
pre-launch Get-RepoRoot cut using fallback config. No host launched.
Move open/read/dispose outside the config decoding fallback; keep genuine
missing and malformed-data defaults. GREEN on Linux: physical refusal
propagates as I/O/permission error, no sleep or pre-launch cut; all four
guide controls pass, and the real held-then-released config still returns
its configured value. No other launcher behavior changed; same existing
common acquire policy and one read/parse. No cache or new lock. Native
Windows and independent review remain pending; not a logical-handoff fix.

### Proven terminal handoff: same original reentry

A daemon read refusal after an already dispatched original action must not
cause the next idle poll to open a competing participant for that action.
The existing main terminal handoff proves client terminalProcessing only
with the exact dispatch/request/generation and the original failed close
receipt; prior code returned without retaining the observed key. RED:
selected-reentry fixture executes actual Process-Turn and Process-TurnCore,
reaches a valid matching handoff once, then feeds a later idle observation
for the same generation/key. It opens another participant (caught before
another command). This reproduces the source-level reentry seen in #1516;
it is not a new whole-game live run.

The common Test-GmClosedOriginalDeferral validates same root, generation,
owner epoch/backend, run/host/boot, pin/operation/close and observed outcome
with no uncertainty or transport loss. The handoff classifier retains the
actual parsed pending key; only after the original close matches does the
outer consumer register it in its existing volatile generation-bound set.
No canonical read/write, no additional command, no accepted outcome; the
usual idle selection can skip reentry and a new generation cannot inherit
the key. Invalid action/generation, changed owner, unconfirmed close, and
before-dispatch controls never register the key. No new cache: existing
volatile dispatch-suppression data, not read or publication authority.

GREEN: extended selected-reentry and next-generation control; complete
daemon-terminal-progress valid PowerShell source fixture passed (all
unchanged handoff/idle/repair/post-Ready controls). Native integration
and actual #1516 browser session still pending. General initial-admission
temporary refusal before sending any command remains separate: the
selected hint may be stale before the first read. That path must yield
after exact zero-effect/closed evidence, not suppress an unprocessed key.

Follow-up exact WIP ad72cee99: fresh unit build 0 errors, 89 warnings,
166.86 seconds. Official PlanOnly discovered 25 cases across
gm-daemon-selected-pending-wait and gm-daemon-terminal-progress-metadata;
official execution 25/25 PASS, zero skips/duplicates, complete owned-tree
cleanup, 35.55 seconds runner wall. First comma-string invocation was
rejected before workload; correct PowerShell array was used. The scripted
reentry and adjacent negative controls execute inside this selection.
No native Windows, native browser session, or whole #1516 acceptance claim.

## Selected pending, before the first snapshot

On 74cd0ca9 the selected idle hint could become stale while the real
browser original enters preparing or terminalProcessing. The first turn
read then raises the typed daemon refusal but the earlier handoff handler
only knows post-dispatch phases. The daemon must not replay, suppress this
request permanently, or hold its participant while waiting.

The actual C# browser issuer now projects the original action, generation,
and phase only for a before-effect refusal on the simple input snapshot;
no DATA, publication, authority change, or general negative-reply retry.
The PS transport preserves that typed refusal, and the selected caller
checks the exact idle key and original owner before a positively observed
failed close. The next admission has the same bounded-increment schedule
(1/2/4/8/16/32/60/60 seconds), using a monotonic advisory deadline outside
the closed participant. The clock is not an authority cache. Every attempt
still authenticates a fresh idle observation, original identity and input;
the wait state does not register an observed turn or dispatch a command.

Source fixture RED on 74cd0ca9: exact preparing refusal escaped the
selected caller instead of yielding after the original close. GREEN:
eight controlled fixture cases (preparing, terminalProcessing, wrong
action/generation/phase, unconfirmed close, changed closing owner,
after-read refusal); valid cases verify all eight delays through the
minute cap and ten individual original closes, with no dispatch or
observed request. The existing seven selected-pending routing scenarios
also pass directly. The terminal-progress valid source cohort ran
successfully before the last two added negative cases (both independently
passed). Real native frame assertions were added to the browser phase
integration test; native build and execution must be verified separately.
This is WIP; startup/restart, unrelated logical cohorts, actual held
browser/live relay, Windows and all remaining physical entries are
not qualified. No hosted CI, raw diagnostic publication, or merge.

### Native phase follow-up and fixture provenance

Saved source block 622c48d3bc8dff0faf4a4b42203fceb6ab1056ae; fresh unit
build 0 errors / 89 warnings, 189.96 s. Official targeted unit selection
`gm-daemon-selected-pending-wait` + `gm-daemon-terminal-progress-metadata`:
25/25 PASS, no skipped or duplicate tests, full runner-owned cleanup,
46.831 s, including all eight new source cases.

Native initial category `gm-daemon-browser-heartbeat-phase`: 0/3, no
skips or duplicates, cleanup complete. The genuine both-cuts observation
and terminalClaim frame assertions (including typed initial refusal)
completed; the old outer status-republication assertion failed because
the isolated fixture had no production periodic status source to present
fresh DATA after the established status backoff. The staged mode additionally
failed the later helper admission.

The test-only fixture now drives the production periodic status method
after a real one-second interval, and uses ordinary participating admission
with the exact observed staged identity (not an optional idle admission).
Second category run and diagnostic repetition: 2/3 PASS; only the staged
observer failed. The opt-in local server diagnostic captured exact
`OriginalRootExitRefusal` at `BeginRemoteOperation / CreateOperationPin /
ValidateOriginalLive`, before a new grant; the previous idle observation
had successfully identified the original pending request. The inert CLI
fixture's default alarm is eight seconds and expired before the new
admission. Do not retry a retired root. Use the existing fixture-only
30-second lifetime flag within the existing finite host guard, preserve
actual Stop/cleanup and exact owner/bytes checks. No gameplay or production
timeout is changed. Historical failed category attempts are retained
locally and are not recast as successful tests.

Final fixture-only recompile: 0 errors / 124 warnings, 109.53 s.
Official native selection: 3/3 PASS, no skips/duplicates, complete
runner-owned cleanup, 40.752 s. Actual before-effect read refusal
and original terminalClaim markers, fresh staged original, status
republish, and native root retirement/cleanup all verified in this
bounded fixture. Native test TRX run identity
`20261225-123353-962-2-0e2daee230d2452f9dbccb590991f133-categories`.
Unit and integration combined: 28 targeted tests PASS, not evidence of
whole-project contention, genuine live GM relay, restart, or Windows
qualification. Remaining direct physical entry points and #1516
multi-turn acceptance remain open. No new cache, no raw diagnostic
publication, no merge or closure.

## Paired direct physical evidence readers (WIP)

Actual independent Linux Python flock holder reproductions on 4e253b10:
both ReadLocalDarenProfileAsync and ReadBrowserStorageEvidence faulted
at the original File.ReadAllBytes[Async] constructor while the exact
file was still held and the same canonical lease/generation remained
active. The first evidence test had an invalid synthetic cold recovery
tree and correctly failed before reaching the read. Acquiring the
original lease before introducing fixture-only evidence corrected that
setup; the second actual RED group is 4/6, two exact sharing failures,
no skips/duplicates, complete owned cleanup (32.248 s).

The two readers now share the existing OpenValidatedOrdinaryFile
constructor classification and OrdinaryContentionWait progress schedule.
The original canonical lease excludes a concurrent participating writer;
the test holder is independent and can release without that lease. Each
retry revalidates the original active lease, owner and trusted namespace.
The read is executed only once after admission, FileShare.Read retained,
one output byte array from the admitted handle, no DATA/authority cache,
no retry of copying, hooks, completion or permanent failure. Initial
absence remains distinct; a previously occupied name that disappears
does not become a successful absence. Previously busy redirected
namespace is refused. The byte[] return type is unchanged and imposes
no new game-save size limit.

First shared implementation 6/6 official checks PASS, 36.67 s.
Follow-up preserves lease-before-scope ordering and adds profile
cancellation, disappeared evidence and redirected link refusals,
plus initially absent control for each reader. 9/9 official category
`ordinary-contention-wait-policy` PASS, 54.644 s, no skips or duplicates,
complete runner cleanup; exact result
`20261225-124949-881-2-b01f1b3e56f14c1184fb539d1b586b20-categories`.
The last small explicit null relative-name guard and its test are
not included in that run; fresh build/verification is underway.
No claim yet for the whole recovery route, same-name replacement
out of the canonical protocol, Windows, or live GM game. Next run
the affected browser/Daren protocol consumer/admission categories.
Raw diagnostics remain local; no hosted CI/merge/closure.

Guard follow-up build stopped before tests: MSB6006, Roslyn `csc`
exit 137, 175.72 s, no completed build. The last complete 9/9 pass
is the pre-guard source. Preserve this as WIP and rerun the exact
guard build when resources permit; no tests from the interrupted
build are accepted.

### Exact evidence-reader checkpoint verified (f8ce2df)

The interrupted guard build was not counted. Exact remote f8ce2df01bbafbfb0cf45c325b5a3316438f62e1
was restored cleanly and rebuilt with 0 errors (unit build 172.53 s,
89 warnings). Official `ordinary-contention-wait-policy` matched 5 methods,
9 cases, 9/9 PASS, no skips/duplicates, runner 53.739 s, cleanup complete.
TRX run `20261225-125813-379-2-dd15fe1e2add4cc283c7cf9ec01888ba-categories`.

Fresh integration build 0 errors, 124 warnings, 106.75 s. Official combined
selection `portable-browser-protocol-admission-linux`,
`portable-browser-protocol-consumers-linux`, and
`portable-daren-protocol-consumers-linux`: exact 3 descriptors, 22 methods,
47 cases; 5 + 19 + 23 PASS, no skips/duplicates, 35.363 s official runner,
complete owned cleanup. TRX run
`20261225-131718-155-2-3e9b5c7905304264a79a898b36712bff-categories`.
No Windows, full project or live-game qualification is implied.

### Shared generation observation (TDD WIP)

The generation record is itself an input to the Main/worker lease fence,
so its reader cannot re-enter that fence. Independent Linux `flock` tests
confirmed both held-record bypasses on f8ce2df (leased below-worker-fence
reader and existing helper seed): 4 new real sharing constructor failures,
9 existing PASS, 13 total, no skips/duplicates, 65.422 s, cleanup complete.
Original test-only RED run
`20261225-131942-904-2-f888bedf9a404d658e1dfc41882f026e-categories`.

The new common sync wait uses the exact failed generation constructor and
existing `OrdinaryContentionWait`; the cold-load asynchronous path retains
its original share/cancellation semantics, and the other two retain their
original read/write/delete sharing. No ordinary hot-path work or source
cache is introduced: first observation exactly as before, wait state only
on exact contention. Below the fence validate the original physical lease
and retained progress reader, never acquire a new owner or retry the read
body. A formerly occupied record cannot be interpreted as absent; generation
semantics are still validated by its current original caller. Four selective
Linux scenarios include release and disappearance, with progress/validation
callbacks asserted on the GREEN candidate. Fresh verification is underway;
no new PASS is claimed by this section yet. Raw logs remain outside Git.

GREEN candidate: unit build 0 errors, 89 warnings, 176.76 s; official
`ordinary-contention-wait-policy` exact 6 methods / 13 cases, 13/13 PASS,
0 skips/duplicate IDs, complete owned cleanup, wall 81.942 s. Run
`20261225-132505-653-2-6bf1ea04d55f47bf9dc368c24be3c3b7-categories`.
All four generation cases now wait for the independent holder, emit and
validate original progress while waiting, and return exact original bytes
or reject witnessed disappearance. Impact suites still pending; this is
bounded WIP, not whole-project or native Windows acceptance.

Generation impact verification on 414005056: fresh integration build
215.20 s, 168 warnings, 0 errors. Official four-group selection yielded
5 descriptors/40 cases, 39 PASS/1 FAIL, no skips/duplicates, cleanup
complete, 70.382 s. Active helper/current generation/EOF 3/3, original
participating close 2/2, generation snapshot 24/24, integration generation
consumers 7/7. One of four additional unit consumers failed solely because
`Phase42AuthorityBoundaries_KeepStrictClassificationAndBookkeeping` looked
for a private parser and direct parse in the leased wrapper. Exact parent
f8ce2df already used the internal parser and delegated physical reader.
No source guard expectation about strict parsing, physical authority or
ambient bookkeeping was removed; corrected method extraction targets the
actual parser/observer and checks delegation plus the below-fence check.
Original failed run `20261225-133140-932-2-c1fedab0f6fe400eabad6675bb47d0d7-categories`.
After test-only correction, unit build 54.47 s, 45 warnings, 0 errors;
exact `portable-session-generation-consumers` 11/11 PASS, 24.150 s,
no skips/duplicates, cleanup complete, run
`20261225-133432-956-2-bfd6e5ed788e42eb80edfa37b3bf954c-categories`.
Thus the 40 distinct impact cases are passing across the two runs with
the same production source and the corrected source oracle. Historical
failure retained, conditional Windows branches not native qualification.

## Legacy protected runtime text reader (bounded WIP)

Actual Unix independent holder cases for the legacy Load journal and
legacy generation read reached `PhysicalFileAuthority.OpenReadFile`
from `ReadRuntimeText` on 859a56d7 and prematurely failed with the actual
sharing IOException. Official RED 11/13; two new failures, no skips or
duplicates, 28.934 s, complete cleanup; run
`20261225-134052-564-2-970009c846e34ca8b4749619678fd90f-categories`.
The original generic hook-fault refusal remained passing.

One shared `ReadRuntimeText` boundary now receives the exact original
physical lease from authoritative legacy load/worker journal, manifest,
and generation paths. It tags only the exact actual protected constructor
before its opened callback. Stable parent unwinds before the common wait;
original physical lease and already retained Main/command callback are
rechecked; successful original read/body/callback and mutation never replay.
The optional inactive-load reference observation receives no original lease
and remains conservative on unavailable evidence, without false absence.
No new cache or duplicate file read on the noncontention path.

Initial GREEN candidate reached the existing exact Linux reversible
legacy-overwrite backend refusal after release in both targeted cases:
11/13, 36.896 s, complete cleanup, run
`20261225-134652-262-2-d562fa591b3d430bb297ec6c3db29508-categories`.
This was a fixture's unsupported success expectation, not admission failure;
legacy overwrite remains intentionally refused. Test-only correction now
asserts actual original pre-open while held, no completed read before
release, one validated read on release, same exact backend refusal and
unchanged full journal and generation bytes. No Windows path enabled.
Final official category 13/13 PASS, 9 integration + 4 unit, no skips or
duplicates, cleanup complete, 37.328 s; run
`20261225-134949-379-2-96046547080547afae283219a85d933b-categories`.
Unit build 156.83 s, 89 warnings/0 errors; first integration build106.43 s,
124 warnings/0 errors, test-only final integration build99.91 s,
124 warnings/0 errors. This demonstrates both legacy read boundaries and
preserved refusal, NOT Linux legacy commit, native Windows qualification,
worker journal/manifest runtime coverage, or the whole #1596 outcome.
Raw diagnostics remain local. Further same-name identity/owner stress,
worker recovery, archive/read and native deletion audits remain open.

## Original same-name regular-file replacement: causal RED, test-only WIP

Three real Linux controls retain the exclusive holder of the original
inode while atomically replacing its name with a regular file containing
the same bytes. Prior unlink/symlink tests did not cover this. Exact original
and independent replacement device/inode are visibly distinct:
generation 39:405677 -> 39:405679; profile 39:405876 -> 39:405877;
browser evidence 39:405961 -> 39:405962. A legitimate held-file observation
first remained pending, then returned successfully from the replacement
before the original holder released. This reproduces an original identity
continuity gap, not a reported gameplay mutation or general save-tamper
protection requirement. Exact leased originals should refuse replacement.
Official `ordinary-contention-wait-policy` on 3bc09f18 with test-only delta:
13 previously expected PASS, 3 actual RED, 16 total, no skips/duplicates,
complete cleanup, runner101.687 s; run
`20261225-135458-158-2-e27b6d30e5454cefacdadfadc64b56e3-categories`.
Unit build165.71 s, 89 warnings/0 errors. No production fix yet. A common
identity proof needs pre-open metadata observation combined with the
existing per-original wait and post-open validation, without extra hot-path
work where metadata can supply it. Independent helper generation change
must be tested through the original Ready/admission consumer, not inferred
from the seed alone. Windows identity/backends remain unqualified.

### Same-name occupied original read, 2026-12-26 (bounded GREEN)

The previous test-only checkpoint `981c4fd6` produced 13 PASS and
3 causal FAIL: after real separate-process exclusive flock, replacing the
occupied pathname with an unrelated regular file with identical bytes let
the leased generation, registered Daren profile, and declared browser
evidence readers return while the old inode remained held. Each fixture
recorded different physical device/inode identities and exact bytes.

Runtime candidate `a31a0d6a` shares `OrdinaryContentionWait.OriginalRead`
across these three paths. The initial granted leaf metadata witness is
retained only when the actual data constructor reports exact sharing;
reacquisition checks the original name's identity and successful resumed
stream's descriptor before data and at completion. The original lease,
progress, cancellation and namespace checks still run. No policy is added
to an unadmitted helper seed. Missing or redirected original remains
invalid, ordinary release returns the original bytes, and cancellation
does not re-open after release. Linux reuses the existing statx type probe
with inode and device fields; on uncontended leased generation no wait
object or extra Linux syscall is introduced. Windows source uses a
metadata-only sharing-all CreateFile and existing FileIdInfo, but no native
Windows runtime or performance qualification exists. The witness is not
a new authority or persistent cache; mutation and subsequent attempts
require fresh checks.

Fresh official runner on this exact runtime: unit build 177.65 seconds,
89 warnings, 0 errors; 16/16 GREEN, no skips/duplicates, complete cleanup,
runner 103.5323123 seconds. TRX run
`20261225-141943-025-453-4ca897a45449475c84fe318059bc891d-categories`.
Fresh integration build 209.44 seconds, 168 warnings, 0 errors. Seven
direct impact categories (portable-session-generation, its consumers,
gm-active-helper-current-generation-wait,
portable-original-participating-generation-close-linux,
portable-browser-protocol-admission-linux,
portable-browser-protocol-consumers-linux,
portable-daren-protocol-consumers-linux): exact eight descriptors/89
cases PASS (31 unit, 58 integration), no skips, duplicates or timeout;
complete cleanup; runner 110.2984341 seconds, TRX run
`20261225-142537-589-155-8f9f3676256d421dadb51a8ae83af634-categories`.
No new speedup claim, raw logs remain local. This verifies the named
read-boundary block on Linux and its impacted categories, not a live
multi-turn game, Windows, generalized legacy/archive/native deletion,
an independent source review, or whole #1596 convergence.

### Protected exact stream admission (WIP)

On runtime `7ef3ff5a` the test-only checkpoint `732ef37f` gave
1 PASS / 2 causal FAIL in `physical-original-read-contention`: an
independent holder caused the actual PhysicalFileAuthority.OpenReadFile
constructor in OpenExactPhysicalReadFile to exit immediately, before the
opened callback. Both release and same-name replacement scenarios failed
at this same pre-effect boundary; an unrelated actual sharing-shaped
post-open callback still produced one invocation and the original failure.
Runner 19.8291762 seconds, no duplicate/skip, cleanup complete; run
`20261225-143207-629-424-9bd70c9b7c734ff080d4e7ebcb2320f0-categories`,
unit build 167.19 seconds, 0 errors/89 warnings.

Candidate: existing protected OpenReadFile tag plus shared wait and
OriginalRead witness. One admitted handle; release stable parent before
waiting, retain original physical lease/Main/callback identity via the
same capture helper as runtime text, and recheck descriptor/name at
successful retry and completion. The legacy save metadata reader uses
the async wait path directly rather than a finite exception-shaped loop;
worker before-image uses the existing physical lease. No read/body or
publication retries, no additional data cache. Metadata is fresh each
attempt; Linux leaf type and identity use one statx query; unchanged
normal original path still uses original handle and completion proof.
The ordinary metadata caller's separate finite fallback remains to audit.
Native Windows, whole recovery/Load and live play are not qualified.

Protected direct stream GREEN on `746d0b12`: 3/3, runner 29.1844921 s,
0 errors/89 build warnings, build 168.70 s, complete cleanup, no skip or
duplicate, run `20261225-143639-804-419-6c648b87894442d0b008b28f8cdd5aec-categories`.
Three additional actual save-list controls on `fe0e0b88`: legacy
original lease/recovery listing waited on actual held ZIP and returned
one correct entry after release, with original progress and validation;
legacy real post-open sharing-shaped failure consumed one callback and
left archive bytes unchanged. Ordinary listing replayed the post-open
callback **ten** times on an unrelated actual busy file despite the
lower-level stream already owning the exact acquisition wait. Exact run:
5 PASS / 1 causal FAIL, 38.1635110 s, complete cleanup, no skips or
duplicates, `20261225-144129-592-425-af585cb717754fdfb9f995e68e78b6ce-categories`.
Candidate removes the remaining outer numeric exception/finite retry
loop from ordinary save listing; the existing shared stream admission
retains its exact constructor wait. No replay after the callback,
no changes to metadata validation or ZIP data, no new cache. Full
six-case GREEN and affected consumers remain to verify.

Final no-replay candidate `a1105236`: fresh unit build 198.14 s,
89 warnings/0 errors. Official exact 8/8 PASS (six protected/original
and actual legacy/ordinary listing controls; two existing ordinary
Save + metadata held-stream controls that include cold Load), no skips,
duplicate IDs or timeout; complete cleanup, runner 47.8360011 s, run
`20261225-144558-799-439-0bbba10bcaca49ce99bd679b3ae6058c-categories`.
The former ordinary ten-call callback now runs once; actual legacy
archive holds resume correctly. The public/admitted listing currently
exposes no caller cancellation; browser GET has a RequestAborted
signal to carry through, separately from committed browser Load refresh.
Remaining ordinary stream identity, general hot read provenance,
physical mutation/native Windows and actual multi-turn qualification
are not accepted by this result. Integration impact checks pending.

Affected save/worker/runtime consumer pass on `d268120c` runtime:
fresh integration build 239.62 s, 168 warnings/0 errors; official
55 planned cases stopped after 27 results (26 PASS, 1 FAIL).
`portable-save-consumer-contracts` 22/22 runner PASS (nine existing
Windows-only method bodies are not native Linux evidence).
`portable-save-filesystem-callers` 4/5; old expired-link fixture
expected the deletion hook to execute once. It never executed.
The original main `b54e1ab` and current runtime have identical
EnumerateCanonicalLocalDirectoryFiles and CleanupOldSaves path: the
linked leaf is rejected during canonical enumeration, before that hook.
This block's production changes did not touch enumeration/retention.
The test-only candidate now establishes the same expired-candidate
order in the existing pre-enumeration retention hook, requires one
retention/zero deletion, and asserts the precise expired path in the
typed InvalidDataException, committed save/unchanged outside bytes
and existing recovery invariants. This is an oracle correction
candidate, not a production fix. First run
`20261225-145121-369-409-9f19ba7fe8714e36ba017c5377d6d781-categories`
32.6458203 s, cleanup complete, no duplicate/skip; remaining worker
and generation descriptors did not execute. Rerun exact corrected
caller category and previously unrun descriptors; retain this failure.

Corrected unchanged-runtime oracle at `3974df24`: official
portable-save-filesystem-callers 5/5, portable-session-generation-consumers
13/13, portable-worker-consumers 15/15, exact 33/33 across four
descriptors; no skips/duplicates or timeout; complete cleanup,
50.3474552 s; run
`20261225-145548-868-496-afd89af8f16545dabd6d13660925148e-categories`.
The expired-link preflight assertion now passes with one retention and
zero deletion entry, exact typed refusal, committed archive and preserved
outside sentinel. No production source changed between the original
22/22 save-consumer run and this one. Combined affected selection
55 runner controls GREEN across the two runs; nine pre-existing
Windows-only bodies remain non-native evidence. Initial 26/27 remains
recorded. These results establish no whole-project, Windows or live
gameplay acceptance; source review and remaining cancellation, shared
read/write and command surfaces stay open.

### Read-only menu cancellation (WIP)

Actual Linux loopback host, existing valid save, independent Python flock
and real GET `/api/main-menu`: on `69753c27` unoccupied menu listed
the archive; after holder confirmation the first GET and a second
`/api/health` request were both pending. The client cancelled the
first GET, but the independent second request timed out waiting for the
original server admission before the holder released. Test reached line
66 (successor wait), not setup or an unavailable socket. Official 1/1
causal FAIL; 32.9724677 s, cleanup complete, no skip/duplicate, integration
build 210.94 s/168 warnings/0 errors; run
`20261225-150136-511-385-250ea438f32c4c9ca155e9fc366f70a7-categories`.

Candidate threads the existing RequestAborted signal through only the
read-only GET menu builder and ordinary/admitted archive-listing lease,
exact ordinary/protected constructor wait and bounded metadata reads.
Cancellation escapes the per-archive corrupt-data warning, disposes
the opened stream/owned lease, and leaves original Main completion to
the existing outcome/finalization layer. No action replay, timeout,
poll frequency or changed save/ZIP contract; no persistent DATA cache.
The existing parameterless menu builder and post-commit Load/Save
refresh callers keep non-cancelled completion semantics; no console
UI gesture is invented. Additional ordinary/legacy actual-list
cancellation controls require verified sharing progress before cancel,
zero opened callback or corrupt-save warning, continued holder,
new canonical lease before release and exact normal listing after
release. No Windows or full live qualification from this result.

Exact candidate `37b0b025` GREEN: fresh unit build154.61 s/89
warnings/0 errors, integration build219.58 s/168 warnings/0 errors.
Official browser-save-list-cancellation (one real loopback HTTP)
and physical-original-read-contention (eight) passed 9/9, no skip
or duplicate, timeout false and complete cleanup, runner 54.5355424 s,
run `20261225-150959-633-736-4e3a9660fcae47aba852e9c94fb620eb-categories`.
The successor HTTP health request completed before the independent
holder released; the original menu cancellation did not retain state
admission. Both ordinary/legacy actual archive listing cancellation
controls observed real sharing progress, cancelled with one retained
original and zero opened callbacks/logged corruption, reclaimed the
canonical lease while still held, and subsequently listed the intact
archive normally. Existing no-replay and held-release controls remain
GREEN. This is not native Windows, a committed Load cancellation change,
a complete menu or live-game qualification, nor evidence for every
shared wait consumer. Direct affected browser Load/Save controls follow.

Read-only menu cancellation direct impact on same runtime:
gm-main-browser-bundle, gm-save-stream-metadata-sharing-wait,
portable-load-browser-refresh, portable-load-browser-required-generation,
portable-save-filesystem-callers. Exact 22/22 PASS (15 integration
including real Load/required-generation menu bundle and rollback owner
controls, 7 unit), five descriptors, no skips/duplicate/timeout; complete
cleanup, runner97.2973868 s, run
`20261225-151126-092-154-84b7890c09a242dc87db623a29c4b99d-categories`.
No repeat of a committed Load or weakening of original refresh behavior
was introduced. Existing protected read wait and listing controls stay
GREEN. No build or source change between targeted and impact runtime.
Remaining ordinary read provenance, exact stream identity, broader
physical mutation and live GM/Windows qualification remain open.

### Ordinary snapshot boundary provenance (WIP)

On `5c4d1c30` test-only checkpoint with unchanged runtime, public
ordinary asynchronous ReadFileAsync called a before-open fixture
callback **21 times**, and separately an after-open fixture callback
**21 times**, when each callback encountered an actual sharing refusal
on an unrelated independently named held file. Original requested
source was not held. Equivalent synchronous after-open control made one
call and retained the actual IOException. Official 17 PASS / 2 causal
FAIL, 19 cases, runner103.5598754 s, no skips/duplicates and complete
cleanup; run `20261225-151652-439-422-603461adda0c434e971de8e16f4bf6ca-categories`.
Both failures originate in broad numeric catches outside the actual
FileStream constructor; such callbacks cannot establish original
acquisition contention.

Candidate removes redundant exception-shaped retry from ordinary
snapshot async and sync loops, retaining only their existing shared
exact constructor-sharing result with progressive backoff. Any
unrelated failure propagates once (nullable sync path retains its
explicit data-failure result and completion checks). Original
namespace, lease, callbacks and source snapshots remain authoritative;
retire request-local observations on failure, no new cached DATA,
unbounded unrelated IO retry or source/effect replay. The existing
short-retry owner-specific ordinary stream/physical/image paths are
separate, not silently converted to indefinite waits under other
owners. Tests/impact pending.

Ordinary snapshot provenance candidate `1308aca8`: fresh unit build
161.47 s/89 warnings/0 errors. Official ordinary-contention-wait-policy
19/19 PASS, no skips, duplicates or timeout, complete cleanup, runner
102.3215035 s; run
`20261225-152204-636-453-e1625dbdd62b4504b23ec97ed443a466-categories`.
Both formerly 21-call unrelated async fixture boundaries now run once,
as does the synchronous control. All original independent held-file,
replacement/refusal, cancellation and release controls continue passing.
No new timing gain claimed; exact constructor schedule retained.
Fresh direct ordinary read/cache/timing/consumer impact checks follow.

Direct snapshot impact on unchanged `1a165b4a` runtime:
integration build212.49 s, 168 warnings/0 errors. First selected
62-case run stopped at 33 results, 32 PASS/1 platform refusal, cleanup
complete, runner27.5131449 s, no duplicates/skips; run
`20261225-152756-627-421-f38c66edc5ae4bb7b80721a1dc0eda7c-categories`.
core-ordinary-read-path-data 25/25 (actual query reduction, fresh
classification, no stale DATA), fr063-ordinary-read-section-consumers
integration7/8. The sole failure was the explicit Windows OS assertion
of ReadFileBytesAsync_ParentReplacedByJunctionAfterOpenFailsClosed,
before actual junction setup; its before-open sibling returns early
on Linux. Keep the Windows test and failure, not a Linux qualification.
The remaining original descriptors were unrun in that command.

Equivalent directly affected Linux-capable portable-ordinary-readers
(including the prior brief-hold control and bounded FIFO refusal) plus
fr063-ordinary-read-section-timing-controls passed exact 34/34 on the
same builds, no skips/duplicates, complete cleanup, runner31.7250133 s,
run `20261225-152904-159-155-b4722dc6b9b64e938ea5e89ca323d4bc-categories`.
This includes 18 timing/nullable/authority controls and 15 unit
ordinary-reader/cancellation/byte/owner controls; one previously
executed brief hold is repeated. No source changes, cache widening,
new performance claim or Windows acceptance. The original native-only
junction gap remains explicit.

### Ordinary canonical stream identity (WIP)

Two actual independent-holder controls on `ca79919d` (unchanged
runtime) entered the exact leased ordinary stream wait, moved the
still-occupied original to a retained sibling, then either left the
original name absent or installed a separate readable regular file
with the same bytes. In both scenarios the original stream returned
without InvalidDataException while the displaced old object was still
provably occupied; replacement and false absence both violate the
retained original read. Official 8 PASS/2 causal FAIL of 10, runner
50.0750429 s, cleanup complete, no skips or duplicates, run
`20261225-153444-356-437-459e253f82504e30a3283b4c75a2d498-categories`.
This deliberately changes a fixture outside the cooperating writer
contract; no claim of hostile player-save protection.

Candidate shares the existing OriginalRead witness for the exact
ordinary-stream wait. The common validated ordinary constructor now
checks the resumed descriptor/name before returning to a caller,
outside the constructor-sharing catch. Stream retry requires original
name, exact owner callback identities and actual shared hold; no false
absence after occupation, no broad secondary numeric retry for the
exact-wait route. Completion rechecks the original witness. No new
persistent cache or data read; Linux initial leaf uses existing
statx type probe with identity on declared exact wait, Windows
metadata path remains unqualified. The original finite/owner-specific
non-exact fallback is unchanged; no indefinite wait added under
its release dependencies. Tests and impact pending.

Exact ordinary stream candidate `bb1cd4c0` GREEN: fresh unit build
232.87 s, 89 warnings/0 errors. Official physical-original-read-contention
10/10, gm-save-stream-metadata-sharing-wait 2/2, ordinary-contention-wait-policy
19/19: 31/31 across three descriptors, no skips, duplicates or timeout;
complete cleanup, runner161.7421573 s, run
`20261225-154032-763-455-64b0c117c7ff498fb7e1585ab406258c-categories`.
Both old-holder rename/disappearance/replacement controls refused
before old holder release; existing actual ordinary Save and list,
cold Load, cancellation, protected original and generation/evidence
controls still pass. This is a bounded original-stream proof,
not broad live game qualification or permission to reject
unrelated player changes. Direct story/image/save/refresh/HTTP
impact checks follow.

Direct ordinary-stream impacts on the unchanged `114ecc5a` runtime:
browser-save-list-cancellation 1, gm-ordinary-story-image-sharing-wait
2, portable-save-filesystem-callers 5, portable-save-read-refresh 9,
save-ordinary-story-image-append 2. Exact 19/19 PASS, five descriptors,
no skips, duplicates or timeout, cleanup complete, runner67.6285258 s,
run `20261225-154814-299-426-a694d0956c03482781251f5e24c897e3-categories`.
Real HTTP cancellation, held ordinary story/image source, existing
hardlink/read completion/refresh debt and two bounded story append/
rollback memory controls remain accepted. No broad speedup, live GM
or Windows qualification. Next original identity across explicitly
leased direct materialized ordinary snapshots remains unverified.

### Leased direct materialized ordinary snapshot (WIP)

Four causal RED cases on `05b2a84f` test-only checkpoint, unchanged
runtime. Real separate-process held original, explicitly leased
actual sync/async ordinary bytes reads and existing passive source
fault event proving the exact data constructor encountered sharing.
While displaced original remained held, the original name was absent
or replaced by separately readable same-byte file. All four returned
without required InvalidDataException before release, including
false absence; 10 PASS/4 FAIL, 14 cases, cleanup complete, no
skips/duplicates, runner54.3843008 s, unit build175.39 s/89 warnings/
0 errors, run
`20261225-155341-733-418-badc1881128241db9d057f8cdcbc7cc7-categories`.

Candidate reuses common OriginalRead only for explicitly leased
materialized snapshot reads. The captured leaf witness is fresh at the
actual constructor: Linux existing statx type probe requests inode and
device; active source batch uses its existing positive-directory DATA
for ancestors, never cached leaf identity. Fresh original leaf probe
retains real batch request/query accounting and no persistent data.
On a confirmed hold, the batch/path observation is retired; retries
revalidate original name and refuse disappearance. The shared
constructor checks reopened descriptor before callback, caller checks
after callback/completion before reporting physical snapshot.
Unbound current-value observations retain original semantics,
ordinary reads still copy/parse once, no cache or optimization claim
without direct read-path/timing verification. Native Windows metadata
cost and actual junction controls remain unqualified. Tests pending.

Materialized leased read candidate `3c897b47` GREEN: fresh unit
build172.72 s/89 warnings/0 errors; ordinary-contention-wait-policy
19/19 and physical-original-read-contention 14/14, exact 33/33,
no skips/duplicates/timeout and complete cleanup, runner147.6382010 s,
run `20261225-155901-340-393-ee86cbb86f5649059a70fc8db5117c3f-categories`.
All four prior actual leased snapshot name-loss controls now refused
before holder release and did not declare physical absence or data;
other original streams, cancellation and no-callback-replay still
pass. Direct DATA/cache/timing/reader impact checks follow;
Windows identity metadata cost and full game remain unqualified.
