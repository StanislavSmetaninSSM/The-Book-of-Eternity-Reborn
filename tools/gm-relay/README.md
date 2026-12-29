# Maintained developer GM relay

Source/tasks: [#1553](https://github.com/StanislavSmetaninSSM/The-Book-of-Eternity-Reborn/issues/1553)
and [#1559](https://github.com/StanislavSmetaninSSM/The-Book-of-Eternity-Reborn/issues/1559).
Native Windows qualification:
[#1578](https://github.com/StanislavSmetaninSSM/The-Book-of-Eternity-Reborn/issues/1578).
This folder is shared, maintained code: preserve it during packaging/cleanup. It
provides a persistent terminal transport and local worker boundary for real game
sessions and tests with a **separately authorized** AI adapter.
It contains no model client, credentials, network request or provider integration.
It cannot proxy a forbidden endpoint or qualify arbitrary APIs.

## Current Linux support boundary (#1589)

Use the explicit **NativeLineage** owned-terminal route. In the qualified Linux
environment the original helper can retain its own incarnation, hold the root
before release, and transfer the original root pidfd and PTY through inherited
channels. Required kernel/runtime permissions include pidfd operations and
`pidfd_getfd`, PTYs and private local FIFO creation. A fresh AF_UNIX construction
denial (`EPERM` or `EACCES`) may select the inherited/FIFO paths. Later socket
bind/listen failures do not trigger fallback. Clients use the shipped connector
and the original endpoint; they do not reconnect to another owner on failure.
Use a short writable temporary parent: NativeLineage still requires the UTF-8
`<temp>/boe-native-<run>/owner` path to fit 107 bytes before the transport probe,
including when inherited/FIFO transport will be selected.

This is a trusted local launch boundary, not authentication against hostile
same-user/same-process code. Unsupported kernels or security policies must refuse
launch/transfer without releasing an unverified payload. Do not change security
settings, borrow an old PID/status, or treat physical cleanup as a successful
logical stop. SystemdUser/Auto and other unqualified launch environments remain
unavailable under this support claim.

The #1589 Linux verification includes a real independently reviewed, authored GM
turn and complete original shutdown through the ordinary launcher. Its precise
scope and preserved failures are in the
[inherited-channel/integration record](../../specs/1553-portable-local-storage/linux-inherited-fd-stand.md).
A previous run accepted its turn but refused logical shutdown; that result is
preserved as unexplained, not claimed fixed by the later successful run.

The existing Windows ConPTY/named-pipe route is separate: fallback selection is
Linux-only. #1589 ran no Windows runtime qualification and no positive Linux
named-pipe run on a socket-capable host. Source preservation review is not a
replacement for those runtime results. Historical Windows evidence below remains
scoped to its original qualified revision.

## Install and configure for a developer test

Copy the **whole folder** to an absolute path, including the fixed PowerShell
consumer and input profile. No source checkout, SDK or compiler is needed at relay
startup. Dependencies: Python3 (Linux3.12.14 or native Windows3.14.7 qualification),
PowerShell7, and the game's normal .NET8/runtime package and generated session
`game_state/control/gm_turn_helper.bootstrap.ps1`. These are developer relay
dependencies; Python is not a prerequisite for players selecting another CLI.
Native Windows uses an attached console/ConPTY, Windows console APIs and a native
file-lock gate; WSL is not required. Redirected stdin/stdout are not a terminal.
The controlled Windows qualification and remaining boundaries are recorded in
[the Windows plan](../../specs/1553-portable-local-storage/relay-windows-plan.md).

Use the current game session supplied by the game's ordinary owned-terminal
launcher and a new empty queue directory for each relay process. Do not create a
second launcher or borrow an old run's JSON/PID as authority. Example configured
CLI:

```text
/usr/bin/python3 '/absolute/relay/relay_cli.py' --session '/absolute/current game/game_session' --queue '/absolute/new empty queue' --model 'your-model-label'
```

For long-running games the relay has no lifetime submission counter. Ordinary
turns and validation-repair submissions may continue until the queue is closed or
the original run stops. Resource bounds remain explicit and configurable:

```text
--max-paste-bytes 4194304
--max-packet-bytes 16777216
--max-consumer-output-bytes 4194304
--max-response-writes 256
```

The byte limits may be raised up to 268435456 bytes; response writes may be
raised up to 4096. These are local resource guards against unbounded memory,
terminal and process-output retention. They are not gameplay limits. The relay
writes the effective values into every `request.json` under `Limits`, and the
worker/consumer use that retained contract for the matching response.

Set `GmCliLaunchCommand` to that command, `GmBridgeShellWorkingDirectory` to the
same session, and `GmCliInputProfile` to the exact object in `input-profile.json`.
The model label is copied into each request/reply for correlation; the relay
never chooses or invokes a model. Preserve the selected game's command/model
settings outside your separate test profile. Use the existing explicit
NativeLineage route in the qualified Linux environment. SystemdUser/Auto remain
closed pending their separate implementation/manager qualification.

The original M1 terminal/run fence/T042 own dispatch and stop. Readiness is the
observed `NEUTRAL READY`/`RELAY> ` presentation, working is `NEUTRAL WORKING`, and
plain `RELAY ERROR` blocks readiness. Supported input is bounded UTF8 bracketed
paste followed by actual CR. Paste alone never submits. LF is displayed as CRLF
so the Bridge observes the exact multiline composer; stored bytes remain LF.
Unknown sequences/control characters are refused; this is not an arbitrary TUI.
Windows ConPTY maps incoming LF to console CR. Inside bracketed paste only, the
relay maps that CR back to LF; CR outside paste retains its submit meaning.
The console reader uses Unicode APIs, a bounded queue and its original retained
thread handle for cancellation/join before restoring both console modes.
There are no separate prompt character/line limits and no three-submission
session limit. Prompt size is bounded by the configured paste byte limit; request,
prompt, response and witness files use the configured packet byte limit; consumer
stdout/stderr uses the configured output limit; packet writes use the configured
write count. Start with a fresh queue; existing content refuses startup and is
never replayed.

## External worker: exact request and one response

After actual terminal submit, the relay creates `request-N-UUID/` with
`request.json`, exact `prompt.txt` and exact `game-request.json`. The header
also retains the effective `Limits` for this request. Do not treat
the first file or directory appearance as a complete request. The worker API
checks all three, hashes and original turn/pending witnesses. A worker must
receive the actual prompt and read the current game instructions/context before
generating its answer. Model generation and permission to invoke a provider are
the worker's responsibility; fixed synthetic packets are only transport tests.

Credential-free commands (replace paths with this run's real queue/request):

```sh
python3 /absolute/relay/relay_worker.py inspect /absolute/queue/request-N-UUID
python3 /absolute/relay/relay_worker.py answer /absolute/queue/request-N-UUID /absolute/generated-packet.json --adapter your-worker-task-id
python3 /absolute/relay/relay_worker.py close /absolute/queue
```

`inspect` returns the original header, UTF8 prompt and exact game-request text.
`answer` publishes the generated bytes, then the matching reply envelope exactly
once. The tiny `relay_contract.py` API is also available to a local adapter:
`read_request`, `publish_response`, `request_close`, `read_close`. `RelayRequest`
is frozen; it carries bytes/correlation, never a main pin or ownership. Typed
`RelayPending`, `RelayMismatch`, `RelayClosed`, `RelayAnswered` refuse incomplete,
stale/wrong, closed or already answered work. If the relay is already using the
queue gate, `close` waits for that operation to release it before publishing the
close request. Ctrl+C can stop a waiting worker; a close request is not a close
acknowledgement. If execution reserved the gate first, the original response
child may finish once; a close posted first prevents a new reservation.
OS/filesystem publication errors remain errors; do not regenerate an unknown response.
Worker stdout is newline-delimited UTF8 JSON with standard Unicode escapes, so
Windows pipe readers using legacy codepages still recover the exact prompt.
Prompt, game-request and response files retain their original bytes.

Native Windows developer example (existing installed Python and PowerShell7):

```powershell
& 'C:\Python314\python.exe' -B 'C:\relay\relay_cli.py' --session 'C:\test game\game_session' --queue 'C:\test queue' --model 'inert-test-model'
```

Qualification is bounded to synthetic transport. It includes the actual Windows
Bridge in a real outer PTY, manual paste/CR, worker/fixed helper, queue close and
original Job stop. The automated component fixture explicitly opens its already
attached console devices because the redirected test host supplies invalid
standard handles; that setup is not used by the separate ordinary Bridge run.
No model request, accepted gameplay turn or automatic T042 readiness is implied.
The same frozen runtime0067874e also passed the separately executed32-case
[Linux regression](https://github.com/StanislavSmetaninSSM/The-Book-of-Eternity-Reborn/blob/100939f9e07e66d6933af6712e87a86af2206c8e/specs/1553-portable-local-storage/relay-linux-regression-20261008.md),
independently reviewed and accepted by the parent. Windows and Linux evidence
remain separate and do not qualify gameplay or provider compatibility.

Example **synthetic transport-only** packet, no credentials:

```json
{
  "Completion": "turn",
  "Writes": [
    {"Path": "output/response.json", "ExpectedSHA256": "missing",
     "Data": {"message": "synthetic packet for transport test only"}}
  ],
  "FilesModified": ["output/response.json"]
}
```

This demonstrates the existing packet shape, not a valid gameplay response. Real
generated content must satisfy current game schemas/instructions. `ExpectedSHA256`
is the hash of the output actually read by the worker, or `missing`. The fixed
consumer uses the session's actual Read/Write-BoeJson and
Complete-BoeTurn/Complete-BoeValidationRepair functions; it does not evaluate
response scripts. Repair requires `Completion: "repair"` and the original
validation repair request/pending witnesses, not a new turn. No game rules,
receipts/history or accepted-turn semantics change here.

Response and reply use atomic same-directory no-overwrite publication. Only the
writer's own temporary file is removed. A response without reply is an unresolved
winner: never overwrite, salvage, re-submit or issue another model request for
it. Publication is **not** execution/acceptance. The relay rechecks witnesses,
uses the retained request limits, takes an immutable executing snapshot and starts
only the one fixed child.
`execution.json` distinguishes refusal from actual consumer exit/I-O; a zero
exit is still not proof that the game's acceptance/history pipeline accepted a
turn. Check those game outcomes independently. If `started.json` publication fails
after the child was started, the relay keeps that child/request until actual exit
and I/O. The settled record includes `MetadataFailure`, and the presentation stays
`RELAY ERROR`; it never reports false nonexecution or restores readiness. Failure
to persist the subsequent outcome retains an unresolved state without close ACK.

## Close, errors and original cleanup

Ask the queue to close before cancellation/rollback. `close` requests closure;
it does not claim ACK. API close publication and final open-check/immutable
execution-snapshot publication serialize through one stable queue-local
`.execution.lock`: POSIX flock or a Windows one-byte lock. The file remains for the queue lifetime; it is neither a
journal nor ownership. Positively identified contention waits on that same
gate until the holder releases it, or an optional caller-provided cancellation
check aborts before publication. Other open/lock errors or an unconfirmed
release refuse execution/ACK (`RelayGateUnavailable`); an already published
close request is not erased. Cancellation before publication produces no
new execution or close decision (`RelayGateCancelled`).
Legacy direct-file close writers are retained without claiming this stronger
gated ordering; new workers must use the shared API/entrypoint. New execution is
disabled; a child whose start was already
linearized must finish and drain stdout/stderr. `read_close` returns `None` until
`closed.json` confirms ExecutionDisabled + ChildExited + IoDrained, and refuses
inconsistent ACK. A response racing close may remain inert. The CLI remains alive
after ACK until the **original** terminal's scoped stop.

Then use the same original Bridge/fence stop and confirm native reap, terminal
I/O/disposal and Stopped ACK. Queue closure, child/PID/EOF or guardian cleanup
alone never grant logical stop, replacement/load or fresh epoch. Lost ACK,
partial publication, consumer error, unexpected terminal input or ownership loss
retain their typed unresolved/error outcomes; there is no automatic replay.
If forced termination leaves a child unresolved, no close ACK is fabricated;
the retained owner/guardian still has independent cleanup authority.

## Qualification and legacy fixtures

The old `tests/fixtures/ProductionMain/codex-gm-relay.py` and fixed helper are
forwarders to this implementation. For a relocated legacy driver bundle, copy
this whole folder and place the CLI forwarder beside `relay_cli.py`; the old
two-file bundle layout is insufficient. The historical test profile/driver and
accepted r3 artifacts are retained byte-for-byte.

Accepted r3 at `dc1724afe66a9c0f07942e23e33c2af07aed8293` proved one genuinely
generated/applied action and original cleanup. Reusable extraction uses controlled
synthetic packets through real production Bridge/pipe and fixed game helper;
it is not another live model run or Codex/OpenCode compatibility claim. The
focused relay coverage includes a five-request ordinary/repair long-session
scenario, a larger-than-legacy prompt, packets larger than the former 1 MiB
bound, identity/close/recovery failures, a partial-apply retry refusal (a
consumer failure after a physically landed first write makes the same packet
refuse on retry at the read-witness pre-pass, before any further write), and
the fixed consumer. Narrow
categories: `gm-relay-reusable-contract`, `gm-relay-reusable-main`, and directly
affected `gm-relay-transport`/`gm-relay-repair`. Native Windows qualification is
tracked in [#1578](https://github.com/StanislavSmetaninSSM/The-Book-of-Eternity-Reborn/issues/1578);
systemd S2/S3/real manager and future provider adapters remain separate.

### Original GM history pages (#1516)

The active GM request can explicitly inspect the authenticated original
Mortal living-world history without pasting it into a prompt. There is no
state write or game response attached to these commands:

```sh
python3 /absolute/relay/relay_worker.py gm-page /absolute/queue/request-N-UUID /absolute/command.json
```

Use `{"command":"catalog"}` for the source catalogue, then
`{"command":"open","section":"original.history","ordinal":123}` or the exact
`turn`, `sessionId` and `requestId` anchor instead of ordinal.
Continue with `{"command":"next","cursor":"<returned token>"}`. The page
reply includes `Status` and `Data`; refusal is not proof of absence.
Normal complete records are in `records`; an individually oversized canonical
receipt instead returns an empty `records` array and one readable `fragment`
object. Use its `ordinal`, zero-based `index`, `count`, relative byte `offset`,
`byteCount`, `totalBytes`, `recordSHA256`, `chunkSHA256`, and `text`.
Follow the actual returned `next` cursor for all fragments of that ordinal.
Concatenate exact UTF-8 text in byte-offset order, without separators: the
record SHA-256 and total byte count must match. The next token after the final
fragment advances to the next record (or null at EOF). No caller-supplied
offset, other role's cursor or partial complete-record reply is accepted.
The participating helper authenticates only the fixed original history
coordinate, and the active relay indexes the exact physical bytes under
the existing sharing wait. Per-page reads briefly share the same file;
there is no canonical lease held during model deliberation. GM answer,
repair and close retire this role and its tokens. No review-role command
or raw model-selected path is accepted. This route is separate from the
GM response and independent review exchanges. This path has actual Linux
ordinary game qualification, including long histories and oversized receipt
fragments; see [the live cursor evidence](../../specs/1516-mortal-living-world/history-cursor-delivery-plan.md).

### Detached independent reviewer role (#1516)

The role-specific queue contract is implemented for the existing Linux
NativeLineage/FIFO bridge and eligible ordinary Mortal turns. `review-<exchange-id>/`
inside the original relay queue is not a `request-*` GM action. The original
relay owner creates the exchange with a bound run/generation/turn/attempt,
exact detached packet and instructions. A separately selected reviewer context
can inspect the detached packet and submit one raw verdict using:

```sh
python3 /absolute/relay/relay_worker.py review-inspect /absolute/queue/review-EXCHANGE_ID
python3 /absolute/relay/relay_worker.py review-answer /absolute/queue/review-EXCHANGE_ID /absolute/verdict.json --adapter independent-reviewer-task
```

The original role consumes the verdict once; cancellation or original queue
closure refuses a late response. The same stable queue gate arbitrates close,
reply and consumption. The worker cannot use GM `inspect` or `answer` on the
review directory, and no review operation invokes `relay-apply-response.ps1`.
These commands do not themselves launch a reviewer, grant canonical write
access, accept a turn, or establish independent model execution. The version-1
local Linux bridge role and both actual player menus have bounded live
qualification, including same-world enabled/disabled turns, independent
semantic refusal and replacement, and cold Load. Native Windows reviewer
exchange is not yet supported by the current production channel. The
joint/held-treatment publisher is outside the current ordinary review gate.
No separate model API or provider credentials are required.

A version-2 detached packet with an original-role `historySources` catalogue
can use an explicit read-only worker command:

```sh
python3 /absolute/relay/relay_worker.py review-page /absolute/queue/review-EXCHANGE_ID readback.history /absolute/page-command.json
```

For example, the command file can contain
`{"command":"open","section":"readback.history","ordinal":12}`
or `{"command":"open","section":"readback.history","turn":42,"sessionId":"exact-session","requestId":"exact-request"}`.
To continue, use `{"command":"next","cursor":"the-exact-returned-token"}`
with the same section. These commands accept only the catalogue's original
or candidate history section, no arbitrary game path. The raw JSON page
is inside the digest-bound reply's `Page` string; `Status: refused` is an
explicit non-result. The existing relay owns the frozen source and retires
its cursors on verdict, cancellation or role closure. An unread mandatory
source record cannot be used to consume a verdict. The same readable fragment
format applies; all fragments for a required or cited ordinal must actually
be served before that record counts as reviewed. Every cited history record
must also have actually been served by this exchange. Use the section ID and
a pointer of the form `/entries/N/field`; root or whole-array citations are
not admitted. Inventory presence and physical digest remain visible even
when history text is detached. The production native bridge streams exact
original/readback history separately in bounded chunks; the ordinary reviewer
uses compact v2 when present sources are captured. Actual ordinary Linux
console and browser turns have exercised detached pages; the fully settled
browser path reached 8,003 records and exact cold Load (the last fully settled
console sample reached 8,002).
A virtual 1 GiB paging probe does not qualify an entire real 1 GiB game turn.

A maintained relay process admits a reviewer
link only when all four original launch environment fields are set:
`BOE_REVIEWER_LINK_ROOT`, `_RUN`, `_GENERATION`, `_NONCE` (all prefixed
`BOE_REVIEWER_LINK`). The bridge must create a fresh run-specific link directory
and authenticate the original ready receipt against that same terminal owner.
The relay pumps only while the previous GM consumer is settled, and retires
its pending role during original close. Do not set these fields from a GM or
reviewer prompt; absent fields keep normal GM-only relay behavior. An enabled
eligible review is unavailable if this capability cannot be provided; it does
not silently count as a successful review. See the [current delivery
reconciliation](../../specs/1515-mortal-transport-storage/independent-audit-plan.md#current-delivery-reconciliation-2026-12-29).
