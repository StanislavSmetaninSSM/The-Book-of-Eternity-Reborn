# T008d3 — defined and live resource roots, exact streamed admission

Existing current SaveLoadService reads mandatory resource definitions and
state as whole bytes and decoded text; ValidateResourceDocumentsAsync
uses existing typed parsers then streamed history and exact canonical
owner composition. Original archive reading still uses 64 MiB generic
expanded member cap, independent of actual definition/live-entry domain
bounds. ResourceDefinitionCatalog.ParseCanonical invokes
ResourceMaterializationContract.ParseDefinitions: complete strict JSON,
recursive exact duplicate and root closed-object/schema/array/count checks,
then typed per-definition parser and global key/materialization identity
and confusable indexes. ResourceStateContract.ParseCanonical similarly
validates root, state entries and global exact coordinate and latest
transition IDs; unlike definitions it includes all typed row issues when
root has other issues but valid array and size. Domain MaxDefinitions=256
and MaxLiveEntries=20,000 remain unchanged throughout this task. They
are not save byte limits.

## Actual causal fixture before product changes

Use actual MortalLiveSeedBuilder current canonical definitions/state/
history and real owner. Small normal JSON format plus large valid
format-layout stress separately on definitions and state: distribute
70 MiB of legal whitespace between actual rows in the existing root.
No synthetic huge resource identities, no invalid property padding,
no assertion of organic game growth. Current canonical parse, original
definition data, state/history fingerprints and actual owner agreement
verified before and after rewriting layout. Actual writer Save, raw
preflight and list / typed Load, exact original payload and manifest
SHA/size, exact source archive, old generation/state/member absence on
refusal, then exact restored raw and canonical fingerprint/owner
agreement. Authority reserialization is compared semantically to live
authority and exactly to manifest and restored archive bytes. This
does not claim runtime projection, an actual replay invocation or
a live accepted turn. Two small controls then two causal large cases.
Do not apply candidate until exact source-specific cap RED observed.

## Candidate after causal RED

Shared canonical closed array envelope using existing
CanonicalArchiveJsonReader row reads, strict full raw UTF8/JSON/framing,
decoded recursive duplicates, root shape/schema/count and exact raw
SHA. Separate diagnostics in original order (duplicate scan -> closed
root -> schema -> array shape/count; definitions root-invalid means
typed issues are not exposed; state parses valid array even with other
root issues). Retain existing exact duplicate/confusable owner and
transition/definition identity accumulators and work meter by sharing
their per-row methods between old and streamed callers. No separate
typed semantic implementation; only typed immutable DATA and global
indexes retained, no whole source string or whole root DOM. Preserve
domain count limits, finish raw syntax/duplicate detection even on
overrun, do not construct useful authority/fingerprint for invalid
typed or root data. Actual row sizes/counts retained to platform actual
bounds, no replacement arbitrary byte ceiling. Old strict decimal
lexemes, exact string normalization, all canonical values remain:
streaming is not lossy numeric/string conversion.

Ordinary Save with no original rollback recorder and appropriate
trusted local writer per required path reads lease-bound actual original,
complete only admitted source; retain exact raw SHA/length and join
before manifest copy publication, original recorder route and old exact
required source spelling unchanged. Original archive resolves exact or
existing single alias, length/CRC/strict SHA/EOF and actual parsed
definitions/state/history/owner agreement. Original-bound required stage
images retained before detached profile mirror; candidate fresh checks
and publication verify them again. Shared resource composition consumes
already parsed definitions and exact state under originating ownership;
no separate cache or reused authority, no weakened preflight/rollback.
General runtime readers and unrelated owner docs unchanged. Tests for
typed/old parity including duplicate/unknown/root type, domain count,
exact decimal/confusable identifiers/transition, malformed UTF8 and
original stage mutation (manifested/manifestless) with unchanged
source/old generation, plus actual large two and targeted prior
shared history/owner/original/soul/skill/companion controls.
