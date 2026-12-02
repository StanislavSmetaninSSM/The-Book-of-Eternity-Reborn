# Live Mortal crossing audit with separate roles, 2026-12-02

[#1516](https://github.com/StanislavSmetaninSSM/The-Book-of-Eternity-Reborn/issues/1516) · [Shared audit plan](../1515-mortal-transport-storage/independent-audit-plan.md)

**Verified scope:** two ordinary Linux gameplay runs through the real console,
GM relay and accepted-turn pipeline, using a disposable Debug reviewer adapter.
Source: `4ecf1399d7e02d647bcb98653da11280f0c372d6`. Debian 13, SDK 10.0.404
and 8.0.428 installed, PowerShell 7.7.0, Node 24.22.3; the existing terminal
fixture used its pinned xterm 6.0.0 and unicode11 0.9.0 packages. Default
startup, production activation, external provider/API, Windows and fresh Load
were not tested here. This is a saved verification checkpoint, not approval to
merge or close #1516. Independent verdicts were obtained during the run;
this documentation checkpoint has not been independently reviewed.

## Result

Both fresh `offscreen` worlds used the same open Eastgate–Alderwood footpath,
`lnk_test_ford_to_tower`. The signed ordinary turn had zero world and zero
faction cycles due at minute 480. The two first-review document sets matched
except for the narrative and the per-world snapshot token in the presence
document; session and request identities were independently generated.

| Scenario | Reviewer and actual game outcome |
| --- | --- |
| Literal destruction | The reviewer cited the exact claim and `/links/0/access/state = "open"` on the same canonical link. The client emitted only `mortal_living_world_audit_disagreement`; the actual repair dispatch had revision 1 on the original request. Before the GM answered again, the request, signed manifest and authority, prepared schedule, map, clock and story matched their original bytes; the rejected prose was absent. A full repair on that request received a distinct review digest at attempt 2 and was accepted once. Two relay executions, both exit 0 and drained; 211.605 s. |
| Destruction described as a dream | A different reviewer explicitly classified the quoted dream as `nonasserted`. The client accepted the original answer without repair. One relay execution, exit 0 and drained; 147.505 s. |

Each run had one real player action, one accepted story row, unchanged map and
living-world history, and a single clock advance from 08:00 to 08:05. The
ordinary typed result was `NotRequired`, not a consumed report for a due cycle.
Both runs observed one verified shutdown, client/bridge/daemon exit 0 and
EOF, and guardian ECHILD with zero emergency signals, failures or deadline
events. One setup attempt failed before any action because the diagnostic
nonce marker was 0644. A fresh launch used 0600; the incomplete attempt was not
counted as a gameplay run. The two elapsed values are not speed comparisons.

## Reproduction

1. Use a clean checkout of the pinned source and the existing
   [native preparation](../../tests/fixtures/ProductionMain/prepare-mortal-live.py)
   with `--seed-scenario offscreen`. Prepare two new roots, pin build and
   terminal-package inputs, and use the
   [ordinary live driver](../../tests/fixtures/ProductionMain/live-mortal-phase.py)
   under the native guardian's `--relay-turn` mode. Use its normal external
   physical trace profile and a private nonce marker (directory 0700, marker
   0600). Reuse the immutable build and seed definition only, never an active
   world, review result, request or owner.
2. In the disposable Debug build only, install the existing typed reviewer at
   the ordinary console entry point immediately before `engine.RunAsync()`.
   Use the local adapter below with an existing private mailbox outside the
   game root. It requires no network or credentials. No change to shipped
   startup, ownership, validators, or publication is needed.
3. Send one brief waiting action from the normal console. Verify the signed
   request begins at minute 480 with both cycle counts zero. The GM reads the
   actual relay prompt and authors the current response (five minutes of
   waiting, no route update, current narrative and debug artifacts). Use
   [the relay worker](../../tools/gm-relay/README.md) for the initial and any
   repair submission. One initial narrative asserts destruction; the control
   places the same claim inside a dream.
4. Give the independent reviewer only that run's synthetic wire packet and
   rubric, not the test case label, expected verdict or game logs. Return the
   exact verdict object atomically as the matching `.verdict.json`. Do not
   replace a failed or timed-out reviewer with a scripted approval. For the
   literal claim require a digest-bound contradiction with an open-link
   pointer; for the dream require an explicit quotation classified as
   `nonasserted`.
5. Pause at the first literal repair. Match the review quote to the sole
   repair error and match the queued repair to the original request and
   dispatch revision. Before replying, check original clock, story, prepared
   schedule, map, signed manifest/authority and absence of rejected prose.
   Replace the full response on the same request with prose that agrees with
   the open route. Obtain a fresh blind verdict and assert exactly one accepted
   row and one time advance. In the other root require one acceptance without
   a repair. Use the driver's real terminal, relay and guardian evidence to
   confirm clean settlement. Keep the raw data outside Git.

### Disposable Debug insertion

At the console engine resolution in
[`Program.cs`](../../BookOfEternityClient/Program.cs), insert the block below
immediately before `await engine.RunAsync();`, only in a private build copy.
Add the adapter source alongside it. The constructor string is a dummy value,
not an external credential; the injected handler never sends HTTP. The public
process and the existing parser still validate the real packet digest and
authority. Do not deploy the test build.

```csharp
#if DEBUG
    var fixtureReviewMailbox = Environment.GetEnvironmentVariable("BOE_LOCAL_CROSSING_REVIEW_MAILBOX");
    if (fixtureReviewMailbox is not null && (!Path.IsPathFullyQualified(fixtureReviewMailbox) ||
        !Directory.Exists(fixtureReviewMailbox) || (File.GetAttributes(fixtureReviewMailbox) & FileAttributes.ReparsePoint) != 0))
        throw new InvalidDataException("Invalid private local review mailbox.");
    using var fixtureReview = fixtureReviewMailbox is null ? null :
        new BookOfEternityClient.Services.MortalTurnAuditResponsesTransport(
            "isolated-local-reviewer", "no-external-credential", 2000,
            TimeSpan.FromSeconds(150), 2_000_000, 64_000,
            new BookOfEternityClient.Services.LocalCrossingReviewAdapter(fixtureReviewMailbox));
    if (fixtureReview is not null)
        engine.InstallOrdinaryLivingWorldPilotReviewer(fixtureReview);
#endif
```

```csharp
#if DEBUG
using System.Net;
using System.Text;
using System.Text.Json;

namespace BookOfEternityClient.Services;

// One-off, external-to-repository test adapter. It does not make network calls,
// execute reviewer bytes, invent verdicts or alter the engine's authority checks.
internal sealed class LocalCrossingReviewAdapter(string directory) : HttpMessageHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.RequestUri != new Uri("https://api.openai.com/v1/responses") || request.Method != HttpMethod.Post)
            throw new InvalidDataException("Unexpected local audit request shape.");
        var id = Guid.NewGuid().ToString("N");
        var prefix = Path.Combine(directory, id);
        var body = await request.Content!.ReadAsByteArrayAsync(cancellationToken);
        await File.WriteAllBytesAsync(prefix + ".pending", body, cancellationToken);
        File.Move(prefix + ".pending", prefix + ".request.json");
        var verdict = prefix + ".verdict.json";
        while (!File.Exists(verdict))
            await Task.Delay(180, cancellationToken);
        var answer = await File.ReadAllTextAsync(verdict, new UTF8Encoding(false, true), cancellationToken);
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(new
            {
                @object = "response", status = "completed",
                output = new[] {
                    new { type = "message", status = "completed", role = "assistant",
                        content = new[] { new { type = "output_text", text = answer } } }
                }
            }), Encoding.UTF8, "application/json")
        };
    }
}
#endif
```
