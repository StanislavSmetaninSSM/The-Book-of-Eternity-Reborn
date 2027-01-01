# #1597 T008e — configuration transport and local reviewer preference

## Scope and source finding
Configuration is an optional genuine save member and separately a local preference owner. The existing writer uses a full byte array for config.json; generic archive 64MiB cap rejects legitimate legal layout even though ordinary writer can produce it. Load captures detached config with generic scratch recapture after extraction hook and reads it via File.ReadAllBytes, then reads live and archive through MemoryStream.ToArray before merging. Preserve current case-insensitive strict duplicate JSON checks, defaults, archived unrelated settings, local reviewer preference, BOM, encoding, exact key spelling, unknown fields, line endings and unchanged bytes when same. Do not redesign settings schema, UI preference, or introduce any fixed cap. Distinguish actual large valid format stress from normal gameplay, and platform resource limits.

## Baseline and prospective design
1. Real ordinary writer small UTF16 differing preference PASS; large UTF8 same preference and UTF16 differing preference with 70MiB legal trailing JSON whitespace: exact saved payload and manifest SHA/length, raw archive preflight/list/typed Load, exact old state/source on refusal and exact recovered Config/Runtime on success. Baseline must reproduce actual old cap after ordinary Save.
2. Scope Save config streaming to exact ordinary source handle and manifested SHA/length; preserve explicit optional absence and no fallback into unrelated recorder. Share existing AddOrdinaryFileToArchiveAsync mechanics, with required-vs-optional original semantics; no duplicate reads.
3. Bind original archive config identity (SHA/length with completed CRC) and explicit absence to actual detached stage, not generic pathname recapture. Prefer reusing the admitted manifest row digest when exact original payload is validated; manifestless config still compute exact original digest. Verify original present/absent/stage drift and revalidate under actual publication scope. Config source formatting and encoding not canonical gameplay JSON restriction.
4. Decode existing accepted BOM encodings and strict duplicate/typed settings with source-bound stream instead of multiple full expanded byte copies. Actual semantic whole text/DOM may still be allocated. A changed local preference is an explicit derived postimage, not authoritative original. Reuse normal settings transformation semantics including optional insertion and encoding reversibility; ensure derived candidate exact bytes/length/hash and genuine publication; no rebind to arbitrary mutable live file. For changed preference, consider streaming byte copy around exact token offsets instead of materializing many copies; only do so after precise source/test design, not weakened duplicate checks/encoding. Keep byte-array public/local callers compatible.
5. Direct tests source drift+absence both manifest modes, matching/differing local preference, duplicate/invalid config existing behavior, old missing config preserving local file, UTF8/UTF16 and existing menu tests. Profile mirror and original boundaries unchanged. Use narrow categories and exact PDB/runner evidence. T009 total and remaining entry caps removal and large generic aggregate separate; then live ordinary loaded gameplay across console/browser as previously required.

No production edits before causal actual baseline, no matching arbitrary quota on save. Current T008d4 build/test remains active; this draft sits outside checkout.

Baseline classification: present drift (two exact manifest modes) is a
new failing causal authority test if original implementation commits
the mutated valid stage. Absent introduction is an existing complete
staging namespace refusal control, not a claim of old unsafe commit.
Require no acquisition/publication, source/live exact preservation.

## Causal baseline, 2027-01-01

Exact test-only 66d152eed1df69d7adfea825e590e057565f93dc.
Integration build219.94s, zero errors. Small UTF16 with changed preference
232 bytes accepted/list1/Committed 1/1; absent introduction 2/2
refused by existing scratch namespace fence (not a prior unsafe commit).
Actual writer UTF8 73,400,450 B matching preference and UTF16
73,400,552 B differing preference both rejected at the former per-entry
expanded-size quota, list0/NotLoaded, both preserve archive/current state.
Large2 causal RED, runner30.463s, TRX
5122a14b77fba24aede6a9121f70d2b07866321fbea97bb8816c3c5849b6c902.
Present detached config replaced with valid altered settings, manifested
and manifestless, both old Committed after preparation (not a fixture
error), 0/2 expected refusal, runner31.478s, TRX
0934b0e764891dffc3e71a1367c196c6fa566ab7cca9a3a25dd586d854245a8e.
No skip, duplicates, timeout, incomplete cleanup; OOM0. Candidate
source review bounded PASS, not yet runtime qualified.

Candidate removes multiple expanded source byte arrays and derived
in-memory output; existing whole semantic text/strict DOM and UTF8
token locator remain actual managed-memory/representation constraints,
not an arbitrary configured save limit. The original config digest
comes from the validated original manifest iteration or an explicit
manifestless exact CRC/SHA read. Separate derived sibling image is
tracked along with the original and proven through full scratch namespace
and exact source revalidation; no rewrite of selected save archive.

## Bounded GREEN, 2027-01-01

Exact tested source 44eada3eefc6bdf84b46280b2ba66f27bd117938,
tree 1a16051bbc3f092d8d05bb4962c0132eba8fc38e. Integration
439.83s and unit169.02s builds, both zero errors. Deployed client
DLL SHA-256 6f731b03452c111687b76cd393a127b510b1d441d6615dbd68f3bf1f0e93b301
and PDB 7d36c41424eb9f580e24ae6458e30d40bcb94be840b506049185e040bf2bbc24
identical in both test projects (artifact identity, not separate PDB
source qualification).

All 20 official scoped categories / 21 TRX / 153 executed PASS;
no skips, duplicate IDs, timeout or incomplete owned cleanup. Initial
56: image codec11, small1, absent2, present original2, actual large2,
original admission5, public consumers6, alias24, original CRC3.
Additional 97: browser Load16 (including local reviewer preference),
prepared settings21, console settings13, settings endpoints8, native
names8, complete namespace topology13, public entry6, held browser
autosave source8, large current-turn autosave1, real large owner2 and
resource history1.

Both actual prior configuration caps now accepted/listed1/Committed:
UTF8 73,400,450 B matching local reviewer setting and UTF16 73,400,552 B
with differing choice. Exact installed configuration hash/extent,
unrelated archived data, current local preference, source archive and
generation verified; runner50.230s; TRX SHA-256
843ef3f7f3775bcc4ee1d74d20e7e15f8c06f3d92547a7b7053fc166ee8268dc.
Both previously unsafe valid altered present stages now precise original
digest rejection, NotLoaded before lease, old namespace and original
untouched; TRX 568a985549d079de394982523b7ac993de82416d2d252944a8823c259229a687.
Absent stage introduction also refuses before acquisition. OOM0, ~14GiB
free at end. No new arbitrary config-size quota, no whole-state runtime
or constant-memory claim, no hosted CI or raw diagnostics publication.
