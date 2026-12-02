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
- [ ] **Native relay.** In fresh owned roots, use the same unchanged open crossing for a literal contradiction and a non-asserted dream. GM replies come through the real relay; the independent fixture receives only the exact detached review packet. Require evidence-based refusal and successful replacement under a fresh digest in the literal case, one acceptance with no repair in the dream case, and separate clean terminal/daemon settlement for both. A socketless scripted verdict proves startup/transport behavior, not independent semantic judgment.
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
