<#
.SYNOPSIS
    Game Master Daemon — мост между C# клиентом и CLI-агентом геймастера.

.DESCRIPTION
    Следит за turn_request.json и отправляет команду обработки хода
    в ВИДИМОЕ окно CLI-агента. Игрок может видеть работу агента
    и вмешаться при необходимости.

    Архитектура (3 окна):
    - Окно 1: C# клиент (игра) — игрок вводит действия
    - Окно 2: CLI-агент (ГМ) — обрабатывает ходы, виден игроку
    - Окно 3: Этот демон — мост между ними

    CLI-агент запускается ОТДЕЛЬНО игроком с промптом из Launcher\CLI_Launch_Script.md.
    Демон НЕ запускает CLI, а только отправляет ему сообщения.

.PARAMETER GameSessionPath
    Путь к директории game_session.

.PARAMETER CliWindowTitle
    Fallback-заголовок окна CLI-агента для отправки сообщений.
    Используется только если отсутствует gm_cli_window_binding.json или binding невалиден.

.PARAMETER LaunchScriptPath
    Optional explicit path to the generated GM launch script. Wrappers should
    pass a session-local generated file instead of mutating the tracked sample.

.PARAMETER AutoPaste
    Автоматически вставлять команду в окно CLI.
    Если $false — только копирует в буфер обмена и уведомляет.

.PARAMETER PasteMode
    Способ вставки при AutoPaste:
    - RightClick (по умолчанию)
    - ShiftInsert
    - CtrlV

.EXAMPLE
    # Основной режим: использовать зарегистрированное окно CLI
    .\game_master_daemon.ps1 -AutoPaste

.EXAMPLE
    # Fallback по заголовку окна, если binding ещё не зарегистрирован:
    .\game_master_daemon.ps1 -CliWindowTitle "GM Codex" -AutoPaste

#>

param(
    [string]$GameSessionPath = ".\game_session",
    [string]$CliWindowTitle = "",
    [switch]$AutoPaste,
    [ValidateSet("RightClick","ShiftInsert","CtrlV")]
    [string]$PasteMode = "RightClick",
    [int]$TurnTimeout = 0,
    [int]$PollingInterval = 500,
    [string]$LogFile = "",
    [string]$LaunchScriptPath = ""
)

# ═══════════════════════════════════════════════
# Initialization
# ═══════════════════════════════════════════════

$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "Launcher/gm_main_operation.ps1")
. (Join-Path $PSScriptRoot "Launcher/gm_daemon_instance.ps1")
$script:LinuxDaemonGuard = $null
$script:GmRepairDispatchDeferredWait = $null
$script:LinuxDaemonGracefulStop = $null
$script:DaemonTerminalSettled = $false
$OutputEncoding = [System.Text.UTF8Encoding]::new($false)
[Console]::InputEncoding = [System.Text.UTF8Encoding]::new($false)
[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)
if (([Environment]::OSVersion.Platform -eq [PlatformID]::Win32NT)) { chcp 65001 > $null; Add-Type -AssemblyName System.Windows.Forms }

$script:TurnCount = 0
$script:ErrorCount = 0
$script:StartTime = Get-Date
$script:IsProcessing = $false
$script:ObservedTerminalRequestKeys = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
# Installed immutable operational assets; source checkout keeps its existing layout.
$packagedResources = Join-Path $PSScriptRoot 'operational-resources'
$script:RepoRootPath = if (Test-Path (Join-Path $packagedResources 'CLI_Agent_Daemon_Specification.md')) {
    (Resolve-Path $packagedResources).Path
} else { (Resolve-Path (Join-Path $PSScriptRoot "..")).Path }
$script:TaskGuideMainPath = Join-Path $script:RepoRootPath "TaskGuides\CLI_Step_Main.txt"
$script:ExampleMainPath = Join-Path $script:RepoRootPath "Examples\E_CLI_Step_Main.txt"
$script:MortalItemMaterializationExamplePath = Join-Path $script:RepoRootPath "Examples\E_CLI_Mortal_Item_Materialization.txt"
$script:MortalResourceMaterializationExamplePath = Join-Path $script:RepoRootPath "Examples\E_CLI_Mortal_Resources.txt"
$script:EffectMaterializationContractPath = Join-Path $script:RepoRootPath "OtherGuides\Effect_Materialization_Contract.md"
$script:EffectMaterializationExamplePath = Join-Path $script:RepoRootPath "Examples\E_CLI_Effect_Materialization.txt"
$script:WoundMaterializationContractPath = Join-Path $script:RepoRootPath "OtherGuides\Wound_Materialization_Contract.md"
$script:WoundTreatmentExamplePath = Join-Path $script:RepoRootPath "Examples\E_CLI_Wound_Materialization.txt"
$script:AfterlifeMatrixPath = Join-Path $script:RepoRootPath "OtherGuides\Afterlife_Contract_Matrix.md"
$script:AfterlifeTurnsExamplePath = Join-Path $script:RepoRootPath "Examples\E_CLI_Afterlife_Turns.txt"
$script:AfterlifeCombatGlossaryPath = Join-Path $script:RepoRootPath "OtherGuides\Afterlife_Combat_Terminology_Glossary.md"
$script:InkFeatherExamplePath = Join-Path $script:RepoRootPath "Examples\E_CLI_Ink_Feather_Actions.txt"
$script:GmDocPathDirective = " GM documentation paths are repo-local and authoritative: TaskGuide='$($script:TaskGuideMainPath)', MainExample='$($script:ExampleMainPath)', MortalItemExample='$($script:MortalItemMaterializationExamplePath)', MortalResourceExample='$($script:MortalResourceMaterializationExamplePath)', EffectContract='$($script:EffectMaterializationContractPath)', EffectExample='$($script:EffectMaterializationExamplePath)', WoundContract='$($script:WoundMaterializationContractPath)', WoundTreatmentExample='$($script:WoundTreatmentExamplePath)', AfterlifeMatrix='$($script:AfterlifeMatrixPath)', AfterlifeTurns='$($script:AfterlifeTurnsExamplePath)'. Do not search other worktrees for GM docs; use these absolute paths."
$script:AfterlifeRealmGateDirective = " Realm Gate is mandatory before broad state reads: read input/turn_request.json and game_state/meta/soul_state.json first. If currentRealm is Chaos Sea or Shining Abode, do not read or repair mortal world files before reading world, NPC, faction, quest, inventory, combat, or mortal misc state; use only afterlife surfaces unless validation_repair_request.json explicitly names a wrong-realm repair target. In afterlife turns, before terminal signal, verify you did not change MortalWorldProfile files under game_state/world, game_state/npcs, game_state/factions, game_state/player, game_state/inventory, game_state/combat, or Mortal quest files. If you accidentally changed any of them, restore or remove those wrong-realm changes before terminal completion or repair completion. The client may auto-rollback forbidden wrong-realm mutations from the validated pending_turn_snapshot and write game_state/control/validation_auto_rollback_report.json before repair; this report is diagnostic only and is not permission to author MortalWorldProfile changes from afterlife. If the client restored a forbidden file to the validated snapshot, remaining validation errors from that restored baseline are client-owned diagnostic noise for this turn; do not repair them by editing MortalWorldProfile files."
$script:AfterlifeExamplesDirective = " If game_state/meta/soul_state.json.currentRealm is Chaos Sea or Shining Abode, or progressionControl contains any afterlife mustEvaluate*/afterlifeCatchup debt, read compact templates first and use '$($script:AfterlifeMatrixPath)' to select exact canonical afterlife surfaces/receipts. Open '$($script:AfterlifeTurnsExamplePath)' only when the compact templates and matrix do not cover the route-specific contract you need; do not open the huge example file for basic terminal, progression_report, actor reasoning, repair, or tempoAdvantage field names. Route references when needed: example 14 for Shining core action fragments, examples 16-18 for combined scheduler + pending contract + player-action turns, example 19 for ordinary scheduler-only Chaos Sea living-world turns, example 20 for system Guardian attraction, example 21 for protected return guard turns, example 22 for direct resident action / hidden pending-backed routing tags, example 23 for freeform Chaos Sea Abode search with reason/source=chaos_sea_abode_search, example 24 for afterlife spiritual conflict with diceAudit on contested exchange/resolve and either specialArtAudit/effectNote/specialCostMultiplierPercent or specialArtAudits[] when both sides use named special arts; never write both special-art audit fields on one exchange. Non-player special arts must match the resolved opposition operation used for actionCostAudit.opposition, not the player's exchange.operationType or a stale incomingAction candidate; incomingAction.finalOperationType is authoritative when present, and terminal/free player operations must not include actionCostAudit.player. Use example 25 for Source of Light capstone closure from game_state/control/pending_source_of_light_capstone.json into sourceOfLightCapstone, light_incarnate, and source_of_light_incarnated_light. Scheduler allowance is scheduler-owned only: progressionProcessingReport permits only scheduler-owned Shining/resident/trade progression fields and does not authorize availability, coreActionReceipts, gates, gachaSystem.gachaHistory, pendingNativeFactionDiscovery, preparedIncarnationPackage, lightSparks, treasury, or sourceOfLightCapstone unless that surface has its own client-authored contract closed in the same turn. Use example 26 for afterlifeEntityProfileUpdates / afterlifeEntityCustomStateChanges / afterlifeFateCardUnlocks / afterlifeActorGoalUpdates / afterlifeActorQuestUpdates / afterlifeActorActivityUpdates / completeAfterlifeActorActivities / afterlifeRelationshipChanges / afterlifeRelationshipLockUpdates / afterlifeBreakthroughQuestUpdates / afterlifeActorMaskAdds / afterlifeActorMaskUpdates / afterlifeActorMaskRemovals / afterlifeActorActiveMaskChanges / afterlifeEntityProgressionOverrides / afterlifeSpecialArtLearningReceipts / game_state/meta/afterlife_entity_profiles.json, including fateCards, guardianEffects, playerUnlocks, politicalEffects, combatEffects, trainingUnlocks, relationships, relationshipLock, breakthroughQuestId, redemptionQuestId, pointOfNoReturn, _clear_, masks, activeMaskId, concealedTruth, directives, revealConditions, deceptionRisk, linkedThreatId, linkedSarefAgentId, goals, personalQuests, currentActivity, completedActivities, gmThoughtsSummary, specialArts, upgradeCost with only inkFeathers/lightSparks and at least one positive value, no progression via initialTier in learning receipts, trainingConditions, costMultiplierPercent, customStates, statesToRemove, progressionLedger, lastAutoProgressionCycleKey, soulDissipationProof, targetStabilityCoefficient, and terminalGameOver. Use _true_self_ rather than null for active mask removal, keep hidden mask truth out of normal player UI until isRevealed=true, and never use Mortal NPCMaskAdds. Use example 26D for afterlifeThreatsToAdd / afterlifeThreatsToUpdate / completeAfterlifeThreatActivities / afterlifeThreatsToRemove / game_state/meta/afterlife_active_threats.json persistent threats: use threats[], currentActivity, impactProfile, visibleToPlayer, optional sarefLink, close currentActivity only through completion, do not leak hidden threats, and never use Mortal worldMapUpdates.activeThreats. Use example 26B for afterlifeChronicleUpdates / game_state/meta/afterlife_chronicles.json external memory: write lastEventsDescription only, never eventDescriptions[] in updates, and do not substitute worldEventsLog/currentLocationData/worldMapUpdates. Use example 28 for afterlifeGlobalFlagUpdates / game_state/meta/afterlife_global_flags.json global facts: use flags[] with visibility hidden/gm_only for private facts, include gmThoughtsSummary and obsoleteReason for obsolete flags, and never use Mortal worldStateFlags. If resolving afterlife spiritual conflict, Spiritual Arts, Source of Light capstone rewards, or afterlife entity profiles, also read '$($script:AfterlifeCombatGlossaryPath)' for Russian labels while keeping JSON keys/enums English."
$script:ActorMaterializationDirective = " Actor Materialization v1 is mandatory for every newly significant Mortal NPC or non-player afterlife actor. Bind one materializationId and materializedAtTurn to one exact actorType:actorId; do not infer identity, skills, inventory, arts, or authority from a display name, prose, occupation, or setting genre. Names, archetype prose, item types, and genre keywords never grant mechanics. Record capabilities and every required sections disposition as populated or empty_by_design; every empty_by_design entry needs an in-world reason and keeps the real canonical empty field physically present as its exact empty array, object, or null. A legacy actor that first gains teacher, merchant/trade, combat, Actor Brain, or non-vacant leadership authority is promoted into significant structured play and must receive a complete materialization envelope in that same accepted turn. A new Mortal UpdateNPCs actor has exactly one non-empty location authority: a known currentLocationId or a valid same-turn initialLocationId, never neither or both. A new afterlife actor explicitly carries appearanceDescription, profileSummary, personalityProfile.archetype, motivation, personalityProfile.worldview, realm, locationId, goals with a non-empty plan, and exact actor-owned memory. Positive afterlife trade authority is exact and realm-local: in the Chaos Sea use canTrade=true only for the one active Guardian bound to the exact current abode; in the Shining Abode use it only for a non-player faction head whose leadership is secure or contested, whose faction is operational, and whose trade tier is at least 1. When authoritative trade evidence is unavailable at the validation boundary, fail closed with canTrade=false; never infer trading from names, roles, descriptions, or genre vocabulary. A current materialized profile uses exactly one canonical actorType and actorId and no actorRef alias. The first envelope on an existing profile must validate current actor-owned memory; an untouched legacy profile without a new envelope remains readable. Route Guardian memory to the Guardian thought journal, resident memory to the resident thought journal, and common-profile actor memory to profile gmThoughtsSummary. A bounded common-profile repair may change only the exact actor's gmThoughtsSummary and must preserve unrelated actors, root data, currencies, progression, materialization, and scalar fields. A progression ledger or external chronicle is audit/history and never substitutes for actor-owned thought memory. Populated agency requires meaningful goals, non-empty personalQuests, meaningful currentActivity, or non-empty completedActivities; progressionStrategy or a mask alone is not agency. An existing materialized afterlife profile must never be resent through the full afterlifeEntityProfileUpdates carrier; use the exact dedicated delta for later changes. A legacy first-envelope migration may use the full carrier only when validated pre-turn authority proves every historical field unchanged. For an existing NPC or afterlife actor, preserve the historical envelope and use a dedicated delta rather than rewriting materialization. A bounded worker repair may alter only the exact named section; the apply gate mechanically rejects protected actor data changes outside that scope."
$script:AfterlifeActorResourceMaterializationDirective = " A complete first non-player Actor Materialization profile may initialize a pre-sealed setting-defined resource allowed for afterlife_actor through one closed resourceMaterialization.resources array. Preserve exact actorId and materialization; create no second actor ID and never add actorRef. The client uses materializationId as the same-turn ownerRef for common resource authority, then removes resourceMaterialization and publishes resourceOwnerBindings plus the complete resource quartet atomically. The reserved first player_soul is the sole exception without a generic Actor Materialization envelope: it may carry the same closed resourceMaterialization, and the client derives its deterministic ownerRef from exact player_soul plus canonical realm; every first non-player without Actor Materialization fails closed. Actor realm refs, conflict-side owner IDs/refs, and Shining return-scope IDs/refs are deterministic client-owned fingerprints of actorId+realm, realm+conflictId, or shining_abode+returnCycleId; never author them. Actor/effect selectors continue to use exact actorId. An existing materialized profile must not resend resourceMaterialization; use the registered capacity/lifecycle route for later changes. Unknown or prose-derived resources fail closed."
$script:AfterlifeActorLifecycleDirective = " Afterlife actor lifecycle: accepted profile actor types are guardian, resident, shining_resident, shining_faction_head, radiant_actor, saref_agent, system_actor, and custom_afterlife_actor; source-backed actors still require exact canonical authority. canTeach=true requires a positive standard/special art tier or another supported positive lesson such as mentorTrainingShowcase sourceCap greater than zero; tier/cap zero and a bare mentor flag do not qualify. Remove a physical resident record only when the validated pre-turn snapshot contains its exact no-target departure_only request and current state contains the exact departed_only receipt plus referenced departure history. Ordinary player projections hide gmOnly, secret, non-player-visible, and system_actor profiles unless explicit diagnostics are enabled."
$script:FactionMaterializationDirective = " Faction Materialization v1 is mandatory for faction creation or ordinary faction update. Only a genuinely new Mortal faction uses the full factionDataChanges carrier with one immutable envelope, exact capability flags, and every section declared populated or empty_by_design with its canonical surface present. Every existing faction must already carry and preserve its accepted envelope; receipt-less canonical faction state and a full resend of an existing identity are invalid. Use factionCoreChanges for ordinary semantic updates and the existing dedicated commands for rank, branch, resource, project, custom-state, reputation, membership, and chronicle changes. Always open the compact Mortal faction template/guidance first; open the large main example only when compact templates do not cover a route-specific shape. In the Shining Abode, only exact native_discovery, player_founding, or story authority may materialize a faction; an active Guardian never invents a faction charter."
$script:MortalItemMaterializationDirective = " Mortal Item Materialization v1 is mandatory for every durable ordinary Mortal item creation, repair, transfer, stack operation, storage move, or NPC trade. Always read '$($script:CompactMortalItemTemplatePath)' first. New roots use existedId = null, one turn-unique creationRef, a complete semantic shape, all twelve materialization.sections, and exact route authority. Do not author itemId, materializationReceipt, game_state/inventory/item_identity_index.json, seals, transitions, retirement, or lineage; these are client-owned. Existing physical items bind exact itemId and preserve envelope/receipt. isCarried, currentLocationId, and currentLocationName are not placement authority and must not be authored on items. Receipt-less canonical items are invalid because the game has not shipped and no compatibility promotion exists. Open '$($script:MortalItemMaterializationExamplePath)' only when the compact template does not cover the needed route-specific worked shape."
$script:UnifiedResourceAuthorityDirective = " Unified Resource Authority v1 is mandatory for bounded Mortal and afterlife quantities. Author only transient resourceDefinitionCreations, resourceCapacityChanges, and resourceChanges. Existing owners use exact targetId; same-turn owners use the exact targetRef supplied by their owning materializer. Capacity operations are initialize, reconfigure, suspend, resume, and retire; ordinary operations are damage, restore, spend, and gain. game_state/resources/resource_definitions.json, game_state/resources/resource_state.json, game_state/resources/resource_history.json, and game_state/resources/resource_owner_authority.json are one guarded client-owned quartet, including current/maximum, IDs, ordering, policies, history, and owner/capacity authority. Only Fresh New Game may create a missing owner-authority root; its preset/freeform Guardian and player owner after-images publish with the quartet in one deterministic coordinated resource write set and must immediately pass existing-session validation. Every existing session, including Mortal-incarnation bootstrap, fails closed on missing or stale authority without migration or self-heal. Afterlife actor-realm, conflict-side, and Shining-scope owner IDs/refs are deterministic client-owned fingerprints of stable identity seeds; identical accepted input yields identical authority and the GM never authors those IDs. There is no direct canonical write, dual write, legacy mirror, or raw fallback. Open '$($script:MortalResourceMaterializationExamplePath)' for worked Mortal shapes."
$script:UnifiedResourceAuthorityDirective += " There is no migration or compatibility fallback."
$script:EffectMaterializationDirective = " Effect Materialization v1 is mandatory whenever a source definition or active runtime effect is involved. Read '$($script:EffectMaterializationContractPath)' and use '$($script:EffectMaterializationExamplePath)' for route-specific examples. Author complete activeEffectDefinitions[] on exact current source owners and request apply/dispel/remove only through top-level effectChanges[]. Report only registered audited trigger events through top-level effectEventReports[]; for owner_critical_failure use exact mortal_action_roll evidence bound to the leading sealed d20 pool, never effectId/triggerId/post-state. The client alone owns active carriers, IDs, stacking, lifetime, index, pending requests, receipts, publication, and rollback. Never infer mechanics from prose or write legacy/direct carrier payloads."
$script:EffectMaterializationDirective += " Bounded effect/resource waves: Answer the current safe packet only. Resubmit the same complete semantic turn with receipts only for that packet; the client carries earlier-wave terminal bindings. The original candidate, mutation authority, and source authority remain immutable/client-owned; receipts provide only an allowed result and reason and never reconstruct, retarget, merge, or change protected origin."
$script:WoundMaterializationDirective = "mortal_guided_terminal_heal_v1: the same owner publishes linked treat then final heal with actual effect retirement, terminal identity and declared cosmetic/independent mechanical legacies. Aggregate reduction is at most2 without heal or3 solely to reach I before final heal; at most8 legacies, one ordered allocator batch per mechanical legacy. GM narrates only actual selected results and readable aftermath, never writes legacy IDs/effects/History/witness or charges again. mortal_guided_treatment_execution_v1: only the current known confirmed physical procedure/course milestone/guaranteed selection and exact pre-GM guidedTreatmentRequest. Read immutable mortal_guided_treatment_input and turn_request.mortalTreatment; actual held d20/Fate/capability/requirements/cost is client-owned. Each course milestone needs separate confirmation after ordinary accepted wait/cleanup; TooEarly/Unsatisfied/InvalidAuthority differ. GM writes actual scene, ordinary outputs/required report and participating NPC journals, no canonical cost/wound/History, fake result/die/repair wave or new duration. v2 frozen comparison DATA is not permission; historical v1 is no current publication proof. Read full wound guide/worked example. mortal_diagnosis_execution_v1: read the explicitly declared Mortal method/check/duration/resource policy, immutable signed mortal_diagnosis_input, turn_request.mortalDiagnosis and actual pending_wound_resolutions held request. Client alone owns T0+duration=T1, terminal no-reroll procedure, complete knowledge, ordinary elapsed recovery and common publication; no extra same-turn report, invented clock write or receipt. Spiritual empty check and cycle stay separate. spiritual_shining_patient_v8: exact current living visible consenting resident or radiant_actor faction HEAD patient, no provider role/tier/service/price. Closed proposal5/shining_target_consent; client natural8/full witness, normal cleanup, separate confirmation then active8/player_to_shining_entity, retained original draw, player Healing versus patient natural tier, one safe cycle. spiritual_shining_patient_memory_v8: ordinary nonpatient residentThoughtJournalUpdates stays in private interface response ONLY for actual patient5/natural8/active8; globally fresh IDs, exact local original residents/turn, no raw roster rewrite. Resident patient ONLY spiritualResidentThoughtJournalUpdates. Radiant ONLY output spiritualShiningPatientMemory {entryId,summary,turnNumber,gmThoughtsSummary}, genuine ledger append plus current summary, never raw profile/override or resident journal. Elyara/support Brain names their actual journal. Other families ordinary routing unchanged. No GM canonical grant/request/wallet/cycle write or diagnosis rule. Read full guide/worked example.  spiritual_negotiated_provider_v1: explicit accepted provider offer compensation{kind,agreementRef,readableTerms} favor/debt/quest/allegiance/free_aid uses existing natural grant/History, normal cleanup, separate player-confirmed request4/6, same healer gate/draw/wound/cycle/C4. Shining resident{factionId,hallId} or canonical Elyara{kind:elyara_shining_hall,hallId} needs fresh exact role/life/visible locality, no public currency grant. Preserve client currencyInvariant and entire wallet, author NO inkFeatherChanges even zero/null. Proposal/ref alone creates no obligation. Read full guide/worked example; no new economy/fulfillment.  shining_faction_service_v7: exact living visible ascended healing_support resident/current faction/hall with explicit available unrestricted public currency profile may treat own wound through shared /лечить separate confirmation and existing service7. Role/view is no grant. Keep original quote/tier/draw/price, exact client-projected ordinary progression; historical materialization envelope remains immutable while current progressionHistory grows; full C4 wallet/wound/History/cycle and output-only exact resident spiritualResidentThoughtJournalUpdates memory. No GM wallet/control/roster writes or invented higher tier; negotiated agreements use only spiritual_negotiated_provider_v1; read full current guide/worked example.  elyara_current_location_v1: use ONE exact alive current Elyara profile, never home metadata or respawn. Preserve the complete client ELYARA_VISIT_V1/CHAOS_SEA_TRAVEL Action; actual discovered destination host becomes activeGuardian. One ordinary travel cycle retains natural recovery, ZERO active healing/fee; arrival requires a fresh separately confirmed quote. Same-hall safe Shining with availability=active uses existing service7 and one Shining cycle, inactive Chaos unchanged. Remote Shining/cross-realm routes are not invented. No teleport, implicit reentry/reset or GM payment/control. Read worked current-location example.  spiritual_public_service_v7: confirmed public Elyara/own wound/safe co-located Chaos or Shining; real quote and retained draw/control, one common C4 payment+wound+History+cycle, accepted failure charged once, rollback zero. No GM inkFeatherChanges/payment receipt/private grant; keep HealingV/public100 and life/current location, never resurrect. Read full current guide/worked example and author only requested graphs/report/healer reasoning.  wound_foreign_detail_v1: selected known current-Abode spiritual wound card reuses visible origin/symptoms/prognosis/recovery and exact owned effects; no hidden facts/Self History/IDs. Known routes and currently eligible diagnosis names are recommendations only; no new discovery/attempt/charge/time/repair on read. Existing actual consent-bound treatment requires separate fresh confirmation. No new GM response/price/diagnosis rule; read worked fragment.  wound_target_navigation_v1: client current-Abode /лечить selects Self-first visible target then known wound/method; public context only, no grant/draw/cycle on navigation. Receiving help selects Self patient. Closed target-only then wound_selection+confirm_wound_treatment packets; final fresh identity/locality/consent/UI lease checks. No new GM output or mechanical authority; read worked example.  spiritual_resident_help_v6: exact current-Abode resident HEALER offers private free help to player PATIENT via resident_provider_offer proposal4; actual natural record4/result6 then normal cleanup and actual player-confirmed receive_aid6 direction resident_to_player. Keep witness/source/attempt/dice, helper H versus patient natural H, one cycle/no fee/OD. Author only requested weaker PLAYER graphs and output-only resident-HEALER spiritualResidentThoughtJournalUpdates memory; keep the physical roster unchanged until owned normalization. Both actors need accurate Actor Brain and Guardian ordinary memory when progression changes it. Without the negotiated provider extension, no same-turn/raw grant, GM player confirmation, paid/combat/Shining/helpless permission. Read the resident-provider worked example and Wound_Materialization_Contract.  spiritual_resident_aid_v5: player-to-current-Abode resident uses exact typed owner/locality, earlier genuine resident_target_consent proposal3/natural result5, normal cleanup then guided confirmed aid5 player_to_resident. Preserve original dice, author only requested weaker spiritualHealingGraphs. Actor Brain memory uses output-only spiritualResidentThoughtJournalUpdates with unique current resident/turn entries; frozen roster stays unchanged until the same owner normalizes the append. Ordinary resident journal mapping stays unchanged. Read Wound_Materialization_Contract and the worked resident example. No new lifetime/fee/paid/combat/Shining permission.  spiritual_guardian_aid_v3: actual spiritualHealing schema3/mode=aid is player-to-current-consenting-Guardian, healerH separate from targetNaturalHealingTier. Preserve client spiritual_treatment_request v3 full participation/activeSource/attempt/dice. Author only requested spiritualHealingGraphs; one active then one target-natural pass/one cycle/no aid OD. Grant must be an earlier accepted fullrecord natural outcome, never same-turn/raw/implicit. Use guardianThoughtJournalUpdates for canonical Guardian Brain memory while locality files stay unchanged. No reverse/paid/conflict/helpless/Shining permission. Read the two-turn worked example.  spiritual_self_treatment_v2: when the actual turn_request.spiritualHealing is present, preserve client-owned retained spiritual_self_treatment_request schemaVersion2 wound_commands.json, attempt and dice. Author every requested destinationGraphs stageRef only through output/interface_updates.json.spiritualHealingGraphs (exact stageRef + closed consequenceDefinitions, links empty, client complicationRefs). Client computes severity and applies active-before-natural effects, one safe cycle even on failure, no self OD cost and History atomically. Never write wound/effect identities, reroll, fabricate tokens/receipts or recreate consumed request/report. Unbound ordinary/Mortal output has no graph permission. Clean start after natural recovery: a signed inactive ordinary cycle recovers once before a validated new start with empty exchangeLog; one common plan owns recovery and start, never an exchange or duplicate tick. spiritual_natural_recovery_v2 is the authenticated ordinary exception: spiritualHealing.mode=natural has client-derived cohort, start tiers and destinationGraphs but NO wound command, attempt or healing die. Author exactly the requested weaker graphs; do not change the client cohort or repeat its natural tick. Preserve legal neighboring ordinary costs/art outcomes. Follow exact output-artifact repair packets without changing graphs/debug/mechanics; read the natural worked example. Read the matching worked example in E_CLI_Afterlife_Turns.txt.  Wound Materialization v1 is mandatory whenever input/turn_request.json or a current client-owned pending packet exposes a wound opportunity. Read '$($script:WoundMaterializationContractPath)'. Answer every exposed opportunity exactly once through top-level woundDecisions[] with its exact opportunityRef, without client-owned IDs. An ordinary wound is optional: choose decision='none' or decision='materialize' at an allowed severity no higher than the exposed maximum. A guaranteed opportunity requires decision='materialize' at its guaranteed severity. For these opportunity decisions, write acquisitionNarration that plainly tells the player a created wound was received and can be inspected; reread the full response before completion so the narration agrees with the decision. Wounds and effects are separate: never substitute effectChanges[] for a wound, never embed ordinary effect payloads in a wound decision, and never write direct or legacy wound carriers. Wound repair transport: every wound_materialization_repair packet requires candidateKind, exactly construct_wound, repair_wound, author_alternative_treatment, or narrate_acquisition. Missing or mismatched tags fail; there is no tagless reader. Construction/narration uses requiredResponseShape.woundDecisions[0].proposal.correctOnly and repeats display.acquisitionNarration verbatim. Alternative authoring uses requiredResponseShape.woundTreatmentAuthorings[0].route.correctOnly and requiredResponseShape.woundTreatmentAuthorings[0].diagnosisPath.correctOnly, with immutable authoringRequestRef and decision=author. Preserve every non-offending sibling and ordered array position; replace invalid required values, omit unknown fields, and append a missing route reveal only when explicitly requested, preserving its entire old prefix. A non-offending null diagnosisPath remains explicit null. Recipe base/correctOnly objects are instructions, not submitted route members. NeedsAnotherRepair is local staged progress only: refresh the privately bound rejected draft and its fingerprint before another bounded repair; never reuse the old packet for a changed draft. Public transport cannot reconstruct private alternative repair authority: there is no live alternative repair adapter. Do not fabricate an accepted command, receipt, operation key, wound identity, or canonical/evidence seal from this example. Alternative treatment adds no acquisitionNarration obligation; it does not describe receiving a new wound. A valid decline has two explicit null payloads and no repair work; correction cannot switch author to decline. Same-scene Mortal joint severity repair: answer only the current client-issued construct_wound packet for the same turn. Keep the complete scene, opportunityRef, materialize decision, acquisitionNarration, every non-offending proposal field, sibling and array position unchanged; correct only the permitted severity leaf. After client publication consumes the public wound draft, keep the exact accepted narrative_response.json including timestamp and formatting; do not recreate the consumed draft. Changed output is held for recovery, not silently normalized or reaccepted. A III-to-II correction is an example, not a new severity rule: the current sealed opportunity and packet determine the allowed range. Preserve valid unrelated submitted world-time and progression report content; after the client consumes a matching report, do not recreate it on a retry. The client owns the retained confirmed treatment, private retry state, mechanical publication, progression acknowledgement, story and cleanup; the GM supplies no replacement command, claim, receipt, seal or lifecycle acknowledgement. An active training, level-up or new-QTE task cannot be cleared or skipped to force this bounded repair contour; retain the task and answer the actual repair or refusal rather than adding unrelated mechanical work. For a newly selected joint wave the client freezes interface_updates.json once before mechanical publication; preserve that client-published interface image on continuation, including timestamp and formatting. The client may finish an already computed interface publication after interruption without asking the GM to repeat it. If the client reports a frozen interface error, the same operation remains held: do not rewrite the response, delete private pending files or repeatedly resubmit it to force recomputation; follow only a new explicit client-owned recovery or whole-operation cancellation. The GM authors no interface-result record or protocol version, and a retained older wave stays on its existing client-selected route. wound_history_view_v1: /раны показывает только активные раны; отдельное действие История заживших ран (/раны история, /wounds history) читает известные зажившие записи текущего царства, Активные раны возвращает к списку. /лечить не добавляет History. Чтение/возврат/закрытие не создают бросок, попытку, плату, цикл мира или repair; неизвестные аргументы — локальная ошибка. Клиент перечитывает текущие DATA, не посылай GM-ответ или новую форму терминальной History ради просмотра. shining_faction_healer_invariant_v1: every current faction including hidden/weakened/leaderless needs one exact unique living primary healing_support resident with complete Shining profile and integer HealingI-V. Revealed roster must expose a valid living healer. ONLY historical broken/dissolved exempt; keep records and all existing authority/history checks. Never default/create/resurrect a healer or forge lifecycle to pass; raw/post validation rejects missing/private-only healer. Read current guide and retained-history example. shining_healer_role_v1: use the existing residentRole=healing_support plus the exact visible Shining resident profile with integer HealingI-V and complete materialization. Role is not public service/access/price; never manufacture a healer or default tier. Read the current guide and focused roster example. shining_healer_access_view_v1: faction inspection displays only exact current public service declarations, never private conditions or access authority. Feather tariffs require explicit currency and H>=W. Treatment needs a fresh separately confirmed public service7 quote or an accepted spiritual_negotiated_provider_v1 offer; no treatment button or client-owned command may be authored from the view alone. shining_current_hall_v1: currentHallId is optional canonical locality DATA. When present it is one exact nonempty identifier matching exactly ONE halls[].hallId; no aliases or alternate key casing. Missing means unresolved locality. Preserve its presence and value from authenticated PRE-TURN state in every ordinary GM turn; progressionProcessingReport, treatment, political/trade closure and Source of Light do NOT grant hall movement or coordinate addition/removal. Never infer, select, trim or reset it. No new hall-travel route is introduced. spiritual_diagnosis_execution_v1: a distinct separately confirmed H0-V spiritual diagnose requires every current declared requirement and exact empty check. It guarantees the complete declared knowledge delta, has zero diagnostic roll/OD/Feathers/items/cost and precedes one REQUIRED complete nonempty ordinary natural suffix in the same owner/cycle/common publication. Respect schema1 spiritual_diagnosis_request and schema9 selection; author only the supplied progression report, destination graphs and ordinary actor memory. No patient-only response channels, raw wound/History/result writes, fake severity V, empty suffix or invented condition store. Read spiritual_diagnosis_canonical_requirements_v1 in the current wound guide and worked example: eight exact source-backed conditions, realm-owned schema1 spiritual_diagnosis_facility/environment/consent in current Abode/hall customStates, no aid/compensation alias; all fresh source and validated common-output checks remain. Mortal procedural execution remains separate."
$script:WoundMaterializationDirective += " spiritual_treatment_participation_v1: when the player offers to treat the exact current consenting conscious/capable Guardian during an ordinary safe Chaos turn, author only the closed nested spiritualTreatmentParticipationChange on its existing full profile. Never write client spiritualTreatmentParticipation or participationOutcomes/provenance/History. Client commits full record+digest with natural recovery atomically; raw/same-turn/failed grants authorize no draw. Grant at cycle10 permits next11 only; fresh locality/consent closing remains mandatory. Read the exact Wound guide and worked participation example. This is player-to-current-Guardian only, no implicit/reverse/conflict/helpless/paid/Shining consent."
$script:WoundMaterializationDirective += " spiritual_guardian_help_v4: private FREE current Guardian-to-player safe Chaos aid requires the player's actual guided confirmation. GM may offer only closed schema2 kind=provider_offer on the Guardian profile, targetId=player_soul, exact woundId, providerConscious/providerCapable/targetConscious/targetCapable/readableEvidence; client alone stamps full record2 and natural result4 witness atomically. Never author playerConsent/playerConfirmation or client request/result. After real console/browser confirmation, preserve spiritual_treatment_request v4 aid/direction=guardian_to_player/playerConfirmation plus full witness/activeSource/attempt/dice. Healer Guardian H and target player natural H differ. Author only actual requested graphs, one cycle/no private charge, actual Guardian Brain/journal; current revocation/move/condition changes refuse. Existing v2/v3 forms remain current/closed. No public/paid/Mortal/conflict/helpless/Shining scope. Read spiritual_guardian_help_v4 worked example."
$script:WoundMaterializationDirective += " spiritual_combat_healing_v1: confirmed standard-art player-self heal_spiritual_wound in an existing active direct duel in Chaos Sea or ordinary active Shining Abode only. Shining requires its existing valid parsed state, availability=active and no preparedIncarnationPackage. Soul/conflict/schedule/intent/signed original must agree on the same canonical realm; intent/result schemas stay v1 with actual chaos_sea or shining_abode. No new conflict start or combat framework. Read combat_self projection, preserve client intent and actual original D20 sourceIndex/selection; no safe attempt or independent die. Counterable base5/art reduction/min2 is paid even when blocked. Author exact actually required spiritualHealingGraphs. Same paired C2/C3/C4 owns effects/wound/History/Spend/durable outcome. No progression_report, safe cycle, natural tick or LastTickKey change; pending/catchup backlog refuses. Blocked has ZERO healing stages; separate same-wound counterharm remains ordinary injury. Missing graphs/dependent later ordinary cost use SAME original and selected decision. Read the worked combat example; no other target/healer/special-art/realm/public-paid permission."
$script:AfterlifeExamplesDirective += $script:ActorMaterializationDirective
$script:AfterlifeExamplesDirective += $script:AfterlifeActorResourceMaterializationDirective
$script:AfterlifeExamplesDirective += $script:AfterlifeActorLifecycleDirective
$script:AfterlifeCombatConditionsDirective = " If an afterlife spiritual conflict has client-materialized combatConditions[], their kinds are only mark, ward, burden, opening, or vow, and their registered source definitions own target, affected operations, duration/uses, counterplay, payoff, and visibility; never author or resend that carrier directly. Request apply/dispel/remove only through top-level effectChanges[] and let the client own IDs, stacking, lifetime, history, and exchange/scene advancement. Read input/turn_request.json.afterlifeSpiritualConflictPreview.conditionMechanics from source accepted_effect_mechanics_snapshot_v1; apply each contribution only to its exact affectedOperations/mechanicalAxes and cite its conditionId in the matching roll/cost/position/strain/counter/special-art audit. Legal axes are rollMode, conflictPosition, legal anti-control controlState, side strain, tempoAdvantage, counterPayoff, actionCostAudit / OD costs, and specialArtAudit.effectNote. Never add generic passive stat stacking. Show only visible conditions in ordinary output and keep hidden/gm_only conditions private."
$script:AfterlifeSpecialArtCombatEffectDirective = " Teachable specialArts[] require specialArts[].combatEffect beside effectSummary, with summary, trigger, mechanicalAxis, allowedPayoff, limit, and auditRequirement. Legal mechanicalAxis values are afterlife-only surfaces such as rollMode, conflictPosition, controlState, sideStrain, tempoAdvantage, counterPayoff, spiritual_action_points, actionCostAudit, or combatConditions. Preserve baseOperation, read combatEffect before applying a named special art, and record the applied trigger/payoff through specialArtAudit.effectNote or specialArtAudits[].effectNote; never author actionEconomy, use Mortal HP/status effects, unlimited passive bonuses, or tactical-matrix bypasses. Current authored profiles require the structured field; no effect compatibility inference is allowed."
$script:WeatherContractDirective = " Weather contract: if you write game_state/world/weather.json direct root or game_state/world/current_location.json.normalizedWeatherState, the weather object MUST keep both non-empty description and canonical tendency (IMPROVE, WORSEN, NO_CHANGE, or a valid JUMP_TO_* command). Do not wait for weather_direct_state_missing_required_fields repair; preserve/add description and tendency before writing the terminal marker."

# Resolve paths
if (!(Test-Path $GameSessionPath)) { throw "Participating daemon requires an existing game_session." }
$GameSessionPath = (Resolve-Path $GameSessionPath).Path

$InputDir  = Join-Path $GameSessionPath "input"
$ReadyDir  = Join-Path $GameSessionPath "ready"
$OutputDir = Join-Path $GameSessionPath "output"
$ControlDir = Join-Path $GameSessionPath "game_state\control"
$TurnRequestFile = Join-Path $InputDir "turn_request.json"
$QteEffectResolutionRequestFile = Join-Path $InputDir "qte_effect_resolution_request.json"
$QteEffectResolutionReceiptsFile = Join-Path $OutputDir "qte_effect_resolution_receipts.json"
$QteEffectResolutionReadyFile = Join-Path $ReadyDir "qte_effect_resolution_complete.json"
$PendingTurnSnapshotManifestFile = Join-Path $ControlDir "pending_turn_snapshot.json"
$PendingTurnSnapshotAuthorityFile = Join-Path $ControlDir "pending_turn_snapshot.authority.json"
$RepairRequestFile = Join-Path $ControlDir "validation_repair_request.json"
$TerminalProtocolFailureRequestFile = Join-Path $ControlDir "terminal_protocol_failure_request.json"
$CliBindingFile = Join-Path $ControlDir "gm_cli_window_binding.json"
$BridgeStatusFile = Join-Path $ControlDir "gm_bridge_status.json"
$DaemonStatusFile = Join-Path $ControlDir "gm_daemon_status.json"
$DaemonFatalErrorFile = Join-Path $ControlDir "gm_daemon_fatal_error.json"
$ObservedTerminalRequestKeysFile = Join-Path $ControlDir "gm_observed_terminal_requests.json"
$TimeoutBridgeCleanupFile = Join-Path $ControlDir "gm_timeout_bridge_cleanup.json"
$ArtifactWriteStallReportFile = Join-Path $ControlDir "gm_artifact_write_stall_report.json"
$OutputWithoutTerminalReportFile = Join-Path $ControlDir "gm_output_without_terminal_report.json"
$ValidationRepairArtifactStallReportFile = Join-Path $ControlDir "gm_validation_repair_artifact_stall_report.json"
$BridgeControlScript = Join-Path $PSScriptRoot "Launcher\bookofeternity.ps1"
$script:GmTrajectoryLedgerPath = Join-Path $ControlDir "gm_trajectory_ledger.jsonl"
$script:BridgeDispatchMaxWaitSeconds = 60
$script:ArtifactWritingStallMinimumSeconds = 120
$script:ArtifactWritingStallNoProgressSeconds = 180
$script:OutputWithoutTerminalMinimumSeconds = 120
$script:OutputWithoutTerminalNoProgressSeconds = 90
$script:ValidationRepairArtifactStallMinimumSeconds = 120
$script:ValidationRepairArtifactStallNoProgressSeconds = 180
$script:ActiveValidationRepairWatch = $null
$script:DaemonCommandLine = [Environment]::CommandLine
$script:DaemonLastHeartbeatUtc = [DateTime]::MinValue
$script:DaemonFatalError = $null
$script:DaemonLastLoopError = $null
$script:CorrelatedRepairGraceMilliseconds = 5000
$script:CorrelatedRepairPollMilliseconds = 200

try {
Start-LinuxGmDaemonInstance
if ($script:LinuxDaemonGuard) {
    $script:LinuxDaemonGracefulStop = [BookOfEternityClient.Services.GmRuntime.LinuxDaemonGracefulStop]::new()
}

Invoke-GmParticipatingConsumer $GameSessionPath {
    foreach ($dir in @($InputDir, $ReadyDir, $OutputDir, $ControlDir)) {
        if (!(Test-GmDaemonPath $dir)) { Ensure-GmCanonicalDirectory -SessionPath $GameSessionPath -Path $dir }
    }
}

$script:GmTurnHelperBootstrapPath = Join-Path $ControlDir "gm_turn_helper.bootstrap.ps1"
$script:GmTurnHelperDirective = " GM turn helper: dot-source '$script:GmTurnHelperBootstrapPath' before writing output/state files. Use Read-BoeJson -RelativePath '<file>' for JSON reads; it returns mutable JSON-like objects that preserve arrays and tolerate missing optional fields added with `$object.newField = <value>. Use Write-BoeJson -RelativePath '<file>' -Data <object> for JSON writes, Get-BoeJsonValue -Object <jsonObject> -Names @('NPCId','npcId','id','initialId') for optional or differently cased JSON fields, Set-BoeJsonProperty -Object <jsonObject> -Name '<field>' -Value <value> to add or update optional object properties, and Add-BoeJsonArrayItem -Object <jsonObject> -PropertyName '<arrayProperty>' -Item <value> -UniqueBy '<idField>' when adding/upserting JSON array entries. For Mortal NPC trade pending stock, prefer Complete-BoeNpcTradeInventoryRequest -RequestId '<requestId>' -Items <items>; it finds NPCs by NPCId/npcId/id/initialId, validates itemData.tradeItemClass, recalculates slot prices from pricingTradeTier, writes npc.tradeInventory, and adds the matching UpdateNpcTradeInventoryReceipts entry. For Guardian trade pending stock, prefer Complete-BoeGuardianTradeInventoryRequest -RequestId '<requestId>' -Items <items>; it reads pending_guardian_trade_request.json, computes generation/pricing reputation tier and priceInFeathers from canonical rules, writes guardian.tradeInventory, syncs activeGuardian, and adds UpdateGuardianTradeInventoryReceipts. For pending teacher/mentor training showcases, prefer Complete-BoeTrainingShowcaseRequest -RequestId '<requestId>' -Offers <offers> -Summary '<player-facing summary>'; it reads pending_training_showcase_requests.json, finds Mortal teachers or afterlife mentors by their sourceActorId, validates costs/caps/duplicate offer ids, writes trainingShowcase or mentorTrainingShowcase, and leaves the fulfilled pending request for client cleanup after accepted turn/view refresh. PowerShell collapses single JSON array items into scalars, so prefer Add-BoeJsonArrayItem over manual `$array += ...` for fields such as customProperties, entries, objectives, contents, journalEntries, and similar collections. For item journalEntries specifically, pass plain non-empty player-facing strings as -Item values without technical turn anchors such as '#[3].'; item journalEntries is a string array, not an array of objects. For NPCJournals in game_state/npcs/npc_journals.json, journalEntries is different: use objects with a non-empty description field, plus optional timestamp, event, emotionalImpact, and relationshipChange. Use Complete-BoeTurn -FilesModified @('<file>') as the LAST action for successful turns, Fail-BoeTurn -ErrorMessage '<reason>' as the LAST action for terminal errors, and Complete-BoeValidationRepair as the LAST action after validation repairs. Fail-BoeTurn writes ready/turn_error.json and then fails the shell command deliberately, so do not report success after calling it. After any terminal signal for the current request exists, the helper blocks further Write-BoeJson, Complete-BoeTurn, and Fail-BoeTurn calls; stop working on that request and wait for the client rollback/cleanup cycle instead of trying to repair it in-place. These helpers copy exact sessionId/requestId/turnNumber from the current client-authored request and refuse stale missing context. Complete-BoeTurn and Fail-BoeTurn also require current game_state/control/pending_turn_snapshot.json plus game_state/control/pending_turn_snapshot.authority.json with matching sessionId/requestId/turnNumber; if that pending authority is missing, stop and do not write a terminal signal. Helper writes and filesModified reject client-owned runtime state such as input/turn_request.json, game_state/history/chat_log.json, pending_turn_snapshot files, validation_repair_request.json, validation_diagnostic_failure_report.json, terminal_protocol_failure_request.json, gm_bridge_status.json, and stories/*.jsonl; let the client maintain those surfaces. When currentRealm is Chaos Sea or Shining Abode, helper writes and filesModified reject wrong-realm Mortal World profile paths under game_state/world, game_state/npcs, game_state/factions, game_state/player, game_state/inventory, game_state/combat, and game_state/quests; Complete-BoeTurn and Complete-BoeValidationRepair also compare these paths with game_state/control/pending_turn_snapshot and block raw wrong-realm mutations before writing completion signals. Never delete or rewrite input/turn_request.json or pending_turn_snapshot files; they are client-owned authority until the client closes the wait cycle."
$script:GmTurnHelperDirective += " Mortal living-world history game_state/world/mortal_living_world_history.json is private client-owned state; do not write it or list it in Complete-BoeTurn -FilesModified. In the maintained relay use the active gm-page catalogue and exact cursors for selective original history; never load the full history into the prompt."
$script:GmTurnHelperDirective += " Client-owned world setup files also include game_state/control/next_life_scenario_core.json and lore/current_world/world_directives.json; do not write them or list them in Complete-BoeTurn -FilesModified."
$script:GmTurnHelperDirective += " Accepted-mechanics client-owned files are mechanically blocked too: game_state/core/system_mods.json, game_state/control/progression_schedule.json, the complete game_state/resources resource_definitions/state/history/resource_owner_authority quartet, game_state/control/pending_effect_resolutions.json, and game_state/effects/effect_identity_index.json. Author only the transient effect/resource command surfaces."
$script:GmContextPackRoot = Join-Path $ControlDir "gm_context_pack"
$script:GmContextPackManifestPath = Join-Path $script:GmContextPackRoot "context_pack_manifest.json"
$script:GmContextPackDirective = ""
$script:CompactTurnOutputTemplatePath = Join-Path $script:GmContextPackRoot "Templates\TURN_OUTPUT_TEMPLATE.md"
$script:CompactValidationRepairTemplatePath = Join-Path $script:GmContextPackRoot "Templates\VALIDATION_REPAIR_TEMPLATE.md"
$script:CompactOutputArtifactRepairTemplatePath = Join-Path $script:GmContextPackRoot "Templates\OUTPUT_ARTIFACT_REPAIR_TEMPLATE.md"
$script:CompactProgressionReportTemplatePath = Join-Path $script:GmContextPackRoot "Templates\PROGRESSION_REPORT_TEMPLATE.json"
$script:CompactActorReasoningTemplatePath = Join-Path $script:GmContextPackRoot "Templates\ACTOR_REASONING_TEMPLATE.md"
$script:CompactMortalLivingWorldTemplatePath = Join-Path $script:GmContextPackRoot "Templates\MORTAL_LIVING_WORLD_TEMPLATE.md"
$script:CompactMortalNpcTemplatePath = Join-Path $script:GmContextPackRoot "Templates\MORTAL_NPC_UPDATE_TEMPLATE.md"
$script:CompactMortalFactionTemplatePath = Join-Path $script:GmContextPackRoot "Templates\MORTAL_FACTION_UPDATE_TEMPLATE.md"
$script:CompactMortalItemTemplatePath = Join-Path $script:GmContextPackRoot "Templates\MORTAL_ITEM_MATERIALIZATION_TEMPLATE.md"
$script:CompactMortalLocationTemplatePath = Join-Path $script:GmContextPackRoot "Templates\MORTAL_LOCATION_TRANSITION_TEMPLATE.md"
$script:CompactMortalSkillTemplatePath = Join-Path $script:GmContextPackRoot "Templates\MORTAL_SKILL_PROGRESSION_TEMPLATE.md"
$script:CompactMortalExperienceTemplatePath = Join-Path $script:GmContextPackRoot "Templates\MORTAL_EXPERIENCE_LEVEL_TEMPLATE.md"
$script:CompactMortalCombatTemplatePath = Join-Path $script:GmContextPackRoot "Templates\MORTAL_COMBAT_STATE_TEMPLATE.md"
$script:CompactAfterlifeChronicleTemplatePath = Join-Path $script:GmContextPackRoot "Templates\AFTERLIFE_CHRONICLE_TEMPLATE.md"
$script:CompactTempoAdvantageTemplatePath = Join-Path $script:GmContextPackRoot "Templates\AFTERLIFE_TEMPO_ADVANTAGE_TEMPLATE.json"
$script:GmExperienceLessonJsonPath = Join-Path $script:GmContextPackRoot "Lessons\GM_EXPERIENCE_LESSONS.json"
$script:GmExperienceLessonMarkdownPath = Join-Path $script:GmContextPackRoot "Lessons\GM_EXPERIENCE_LESSONS.md"
$script:GmSafeProbeJsonPath = Join-Path $script:GmContextPackRoot "Probes\GM_SAFE_PROBES.json"
$script:GmSafeProbeMarkdownPath = Join-Path $script:GmContextPackRoot "Probes\GM_SAFE_PROBES.md"
$script:GmLiveTestRubricJsonPath = Join-Path $script:GmContextPackRoot "Rubrics\GM_LIVE_TEST_RUBRIC.json"
$script:GmLiveTestRubricMarkdownPath = Join-Path $script:GmContextPackRoot "Rubrics\GM_LIVE_TEST_RUBRIC.md"
$script:GmCompactTemplateDirective = ""
$script:GmExperienceLessonsDirective = ""
$script:GmSafeProbeDirective = ""
$script:GmSourceFallbackDirective = ""
$script:GmLiveTestRubricDirective = ""

function Quote-PowerShellSingleQuotedString {
    param([string]$Value)
    return "'" + $Value.Replace("'", "''") + "'"
}

function New-StringFromCodePoints {
    param([int[]]$CodePoints)

    return [string]::Concat(($CodePoints | ForEach-Object { [char]$_ }))
}

$script:ActorSituationLabel = New-StringFromCodePoints @(0x0421, 0x0438, 0x0442, 0x0443, 0x0430, 0x0446, 0x0438, 0x044F)
$script:ActorThoughtsLabel = New-StringFromCodePoints @(0x041C, 0x044B, 0x0441, 0x043B, 0x0438)
$script:ActorActionsLabel = New-StringFromCodePoints @(0x0414, 0x0435, 0x0439, 0x0441, 0x0442, 0x0432, 0x0438, 0x044F)
$script:ActorLocationLabel = (New-StringFromCodePoints @(0x0422, 0x0435, 0x043A, 0x0443, 0x0449, 0x0430, 0x044F, 0x20, 0x043B, 0x043E, 0x043A, 0x0430, 0x0446, 0x0438, 0x044F)) + " / Current location"

function Write-GmTurnHelperBootstrap {
    $helperPath = Join-Path $PSScriptRoot "Launcher\GM_Turn_Helper.ps1"
    $content = @(
        "# Init binds the existing session generation; each helper call owns a short admitted scope.",
        "# After a storage-uncertain/transport-loss failure, retain evidence and stop this helper session; do not retry or re-Initialize it.",
        ". $(Quote-PowerShellSingleQuotedString $helperPath)",
        "Initialize-BoeGmTurnHelper -GameSessionPath $(Quote-PowerShellSingleQuotedString $GameSessionPath)"
    ) -join [Environment]::NewLine

    Write-GmCanonicalText -SessionPath $GameSessionPath -Path $script:GmTurnHelperBootstrapPath -Value ($content + [Environment]::NewLine)
}

function Copy-GmContextPackFile {
    param(
        [string]$RelativePath,
        [string]$Role
    )

    $sourcePath = Join-Path $script:RepoRootPath $RelativePath
    if (!(Test-Path $sourcePath)) {
        return $null
    }

    $destinationPath = Join-Path $script:GmContextPackRoot $RelativePath
    $destinationDir = Split-Path -Parent $destinationPath
    if (!(Test-GmDaemonPath $destinationDir)) {
        Ensure-GmCanonicalDirectory -SessionPath $GameSessionPath -Path $destinationDir
    }

    Copy-GmCanonicalFile -SessionPath $GameSessionPath -Source $sourcePath -Destination $destinationPath

    return [ordered]@{
        role = $Role
        relativePath = $RelativePath.Replace("\", "/")
        sourcePath = (Resolve-Path $sourcePath).Path
        sessionPath = $destinationPath
    }
}

function Write-GmContextPackTemplate {
    param(
        [string]$RelativePath,
        [string]$Role,
        [string]$Content
    )

    $templatePath = Join-Path $script:GmContextPackRoot $RelativePath
    $templateDir = Split-Path -Parent $templatePath
    if (!(Test-GmDaemonPath $templateDir)) {
        Ensure-GmCanonicalDirectory -SessionPath $GameSessionPath -Path $templateDir
    }

    Write-GmCanonicalText -SessionPath $GameSessionPath -Path $templatePath -Value ($Content + [Environment]::NewLine)

    return [ordered]@{
        role = $Role
        relativePath = $RelativePath.Replace("\", "/")
        generated = $true
        sessionPath = $templatePath
    }
}

function ConvertTo-GmExperienceRealm {
    param([string]$Realm)

    if ([string]::IsNullOrWhiteSpace($Realm)) {
        return "Unknown"
    }

    $normalized = $Realm.Trim()
    if ([string]::Equals($normalized, "Chaos Sea", [System.StringComparison]::OrdinalIgnoreCase) -or
        [string]::Equals($normalized, "Море Хаоса", [System.StringComparison]::OrdinalIgnoreCase)) {
        return "ChaosSea"
    }

    if ([string]::Equals($normalized, "Shining Abode", [System.StringComparison]::OrdinalIgnoreCase) -or
        [string]::Equals($normalized, "Сияющая Обитель", [System.StringComparison]::OrdinalIgnoreCase)) {
        return "ShiningAbode"
    }

    if ([string]::Equals($normalized, "Mortal World", [System.StringComparison]::OrdinalIgnoreCase) -or
        [string]::Equals($normalized, "MortalWorld", [System.StringComparison]::OrdinalIgnoreCase) -or
        [string]::Equals($normalized, "Смертный мир", [System.StringComparison]::OrdinalIgnoreCase)) {
        return "MortalWorld"
    }

    return "Unknown"
}

function Get-GmExperienceObjectRealm {
    param([object]$Object)

    if ($null -ne $Object.currentRealm) {
        return ConvertTo-GmExperienceRealm ([string]$Object.currentRealm)
    }

    if ($null -ne $Object.realm) {
        return ConvertTo-GmExperienceRealm ([string]$Object.realm)
    }

    if ($null -ne $Object.progressionControl -and $null -ne $Object.progressionControl.currentRealm) {
        return ConvertTo-GmExperienceRealm ([string]$Object.progressionControl.currentRealm)
    }

    return "Unknown"
}

function Test-GmExperienceIssueDescribesItemDurabilityPercentage {
    param([object]$Issue)

    if ($null -eq $Issue) {
        return $false
    }

    $pathParts = @()
    foreach ($name in @("path", "filePath", "Path", "FilePath")) {
        $prop = $Issue.PSObject.Properties[$name]
        if ($null -ne $prop -and $null -ne $prop.Value -and -not [string]::IsNullOrWhiteSpace([string]$prop.Value)) {
            $pathParts += [string]$prop.Value
        }
    }

    $messageParts = @()
    foreach ($name in @("message", "repairHint", "expected", "Message", "RepairHint", "Expected")) {
        $prop = $Issue.PSObject.Properties[$name]
        if ($null -ne $prop -and $null -ne $prop.Value -and -not [string]::IsNullOrWhiteSpace([string]$prop.Value)) {
            $messageParts += [string]$prop.Value
        }
    }

    $pathText = ($pathParts -join " ").ToLowerInvariant()
    $messageText = ($messageParts -join " ").ToLowerInvariant()
    return $pathText.Contains("game_state/inventory/items.json") -and
        $pathText.Contains("durability") -and
        $messageText.Contains("percentage string")
}

function Test-GmExperienceIssueDescribesItemJournalEntriesStringArray {
    param([object]$Issue)

    if ($null -eq $Issue) {
        return $false
    }

    $pathParts = @()
    foreach ($name in @("path", "filePath", "Path", "FilePath")) {
        $prop = $Issue.PSObject.Properties[$name]
        if ($null -ne $prop -and $null -ne $prop.Value -and -not [string]::IsNullOrWhiteSpace([string]$prop.Value)) {
            $pathParts += [string]$prop.Value
        }
    }

    $messageParts = @()
    foreach ($name in @("code", "message", "repairHint", "expected", "actual", "Code", "Message", "RepairHint", "Expected", "Actual")) {
        $prop = $Issue.PSObject.Properties[$name]
        if ($null -ne $prop -and $null -ne $prop.Value -and -not [string]::IsNullOrWhiteSpace([string]$prop.Value)) {
            $messageParts += [string]$prop.Value
        }
    }

    $pathText = ($pathParts -join " ").ToLowerInvariant()
    $messageText = ($messageParts -join " ").ToLowerInvariant()
    return $pathText.Contains("game_state/inventory/items.json") -and
        $pathText.Contains("journalentries") -and
        ($messageText.Contains("invalid_string_array_item") -or
            $messageText.Contains("non-empty string") -or
            $messageText.Contains("непустой строк"))
}

function Test-GmExperienceIssueDescribesNarrativeResponseAfterlifeChronicleWrongSurface {
    param([object]$Issue)

    if ($null -eq $Issue) {
        return $false
    }

    $pathParts = @()
    foreach ($name in @("path", "filePath", "Path", "FilePath")) {
        $prop = $Issue.PSObject.Properties[$name]
        if ($null -ne $prop -and $null -ne $prop.Value -and -not [string]::IsNullOrWhiteSpace([string]$prop.Value)) {
            $pathParts += [string]$prop.Value
        }
    }

    $messageParts = @()
    foreach ($name in @("code", "message", "repairHint", "expected", "actual", "Code", "Message", "RepairHint", "Expected", "Actual")) {
        $prop = $Issue.PSObject.Properties[$name]
        if ($null -ne $prop -and $null -ne $prop.Value -and -not [string]::IsNullOrWhiteSpace([string]$prop.Value)) {
            $messageParts += [string]$prop.Value
        }
    }

    $pathText = ($pathParts -join " ").ToLowerInvariant()
    $messageText = ($messageParts -join " ").ToLowerInvariant()
    return $pathText.Contains("output/narrative_response.json") -and
        ($pathText.Contains("afterlifechronicleupdates") -or $messageText.Contains("afterlifechronicleupdates")) -and
        ($messageText.Contains("narrative_response_unknown_field") -or $messageText.Contains("unsupported field") -or $messageText.Contains("response | timestamp"))
}

function Get-GmExperienceIssueKinds {
    param([object]$Object)

    $issueKinds = @()
    if ($null -ne $Object.errors) {
        foreach ($err in @($Object.errors)) {
            if ($null -ne $err.code -and -not [string]::IsNullOrWhiteSpace([string]$err.code)) {
                $issueKinds += [string]$err.code
            }
            elseif ($null -ne $err.category -and -not [string]::IsNullOrWhiteSpace([string]$err.category)) {
                $issueKinds += [string]$err.category
            }
            if (Test-GmExperienceIssueDescribesItemDurabilityPercentage -Issue $err) {
                $issueKinds += "item_durability_percentage_string"
            }
            if (Test-GmExperienceIssueDescribesItemJournalEntriesStringArray -Issue $err) {
                $issueKinds += "item_journal_entries_string_array"
            }
            if (Test-GmExperienceIssueDescribesNarrativeResponseAfterlifeChronicleWrongSurface -Issue $err) {
                $issueKinds += "narrative_response_afterlife_chronicle_wrong_surface"
            }
        }
    }

    if ($null -ne $Object.validation -and $null -ne $Object.validation.issueKinds) {
        foreach ($issueKind in @($Object.validation.issueKinds)) {
            if ($null -ne $issueKind -and -not [string]::IsNullOrWhiteSpace([string]$issueKind)) {
                $issueKinds += [string]$issueKind
            }
        }
    }

    if ($null -ne $Object.validation -and $null -ne $Object.validation.diagnostics) {
        foreach ($diag in @($Object.validation.diagnostics)) {
            if ($null -ne $diag.code -and -not [string]::IsNullOrWhiteSpace([string]$diag.code)) {
                $issueKinds += [string]$diag.code
            }
            elseif ($null -ne $diag.category -and -not [string]::IsNullOrWhiteSpace([string]$diag.category)) {
                $issueKinds += [string]$diag.category
            }
            if (Test-GmExperienceIssueDescribesItemDurabilityPercentage -Issue $diag) {
                $issueKinds += "item_durability_percentage_string"
            }
            if (Test-GmExperienceIssueDescribesItemJournalEntriesStringArray -Issue $diag) {
                $issueKinds += "item_journal_entries_string_array"
            }
            if (Test-GmExperienceIssueDescribesNarrativeResponseAfterlifeChronicleWrongSurface -Issue $diag) {
                $issueKinds += "narrative_response_afterlife_chronicle_wrong_surface"
            }
        }
    }

    if ($null -ne $Object.rubric -and
        $null -ne $Object.rubric.missingHarnessTool -and
        -not [string]::IsNullOrWhiteSpace([string]$Object.rubric.missingHarnessTool)) {
        $issueKinds += [string]$Object.rubric.missingHarnessTool
    }

    if ($null -ne $Object.terminal -and
        $null -ne $Object.terminal.signal -and
        $null -ne $Object.terminal.signal.harnessSource -and
        -not [string]::IsNullOrWhiteSpace([string]$Object.terminal.signal.harnessSource)) {
        $issueKinds += [string]$Object.terminal.signal.harnessSource
    }

    return @($issueKinds | Select-Object -Unique)
}

function Get-GmExperienceQuery {
    if (Test-GmDaemonPath $RepairRequestFile) {
        try {
            $repair = Get-GmDaemonText $RepairRequestFile | ConvertFrom-Json
            return [ordered]@{
                realm = Get-GmExperienceObjectRealm -Object $repair
                mode = "validation_repair"
                issueKinds = @(Get-GmExperienceIssueKinds -Object $repair)
                taskTypes = @()
            }
        }
        catch {
        Assert-GmNotDaemonReadFailure $_ }
    }

    if (Test-GmDaemonPath $TerminalProtocolFailureRequestFile) {
        try {
            $failure = Get-GmDaemonText $TerminalProtocolFailureRequestFile | ConvertFrom-Json
            return [ordered]@{
                realm = Get-GmExperienceObjectRealm -Object $failure
                mode = "terminal_protocol"
                issueKinds = @(Get-GmExperienceIssueKinds -Object $failure)
                taskTypes = @()
            }
        }
        catch {
        Assert-GmNotDaemonReadFailure $_ }
    }

    if (Test-GmDaemonPath $TurnRequestFile) {
        try {
            $turnRequest = Get-GmDaemonText $TurnRequestFile | ConvertFrom-Json
            return [ordered]@{
                realm = Get-GmExperienceObjectRealm -Object $turnRequest
                mode = "ordinary"
                issueKinds = @()
                taskTypes = @()
            }
        }
        catch {
        Assert-GmNotDaemonReadFailure $_ }
    }

    return [ordered]@{
        realm = "Unknown"
        mode = "ordinary"
        issueKinds = @()
        taskTypes = @()
    }
}

function Test-GmExperienceRecordMatchesQuery {
    param(
        [object]$Record,
        [object]$Query
    )

    $recordRealm = Get-GmExperienceObjectRealm -Object $Record
    if ($Query.realm -ne "Unknown" -and $recordRealm -ne "Unknown" -and $recordRealm -ne $Query.realm) {
        return $false
    }

    if ($Query.mode -eq "validation_repair" -and [string]$Record.mode -ne "validation_repair") {
        return $false
    }

    if ($Query.mode -eq "terminal_protocol" -and [string]$Record.mode -ne "terminal_protocol") {
        return $false
    }

    $queryIssues = @($Query.issueKinds)
    if ($queryIssues.Count -gt 0) {
        $recordIssues = @(Get-GmExperienceIssueKinds -Object $Record)
        $matched = $false
        foreach ($issue in $queryIssues) {
            if ($recordIssues -contains $issue) {
                $matched = $true
                break
            }
        }
        if (-not $matched) {
            return $false
        }
    }

    return $true
}

function Get-GmExperiencePreferredSurface {
    param([string[]]$IssueKinds)

    $joined = (($IssueKinds | ForEach-Object { [string]$_ }) -join " ").ToLowerInvariant()
    if ($joined.Contains("gm_bridge_idle_without_terminal_signal") -or
        $joined.Contains("gm_output_without_terminal_signal")) {
        return "TURN_OUTPUT_TEMPLATE.md"
    }

    if ($joined.Contains("faction_full_object") -or
        $joined.Contains("canonical_faction_sidecar") -or
        $joined.Contains("faction_command_unknown_faction_id") -or
        $joined.Contains("unknown_faction") -or
        $joined.Contains("faction_identity")) {
        return "MORTAL_FACTION_UPDATE_TEMPLATE.md"
    }

    if ($joined.Contains("current_location_unknown_location_id") -or
        $joined.Contains("npc_unknown_current_location_id") -or
        $joined.Contains("world_map_new_location") -or
        $joined.Contains("world_map_adjacency") -or
        $joined.Contains("world_map_link") -or
        $joined.Contains("world_map_storage") -or
        $joined.Contains("world_map_threat") -or
        $joined.Contains("mortal_location_transition")) {
        return "MORTAL_LOCATION_TRANSITION_TEMPLATE.md"
    }

    if ($joined.Contains("mortal_relevant_actor_missing_persistence") -or
        $joined.Contains("npc_") -or
        $joined.Contains("npc.") -or
        $joined.Contains("current_location") -or
        $joined.Contains("missing_actor_current_location")) {
        return "MORTAL_NPC_UPDATE_TEMPLATE.md"
    }

    if ($joined.Contains("actor") -or $joined.Contains("reasoning") -or $joined.Contains("npc_scope")) {
        return "ACTOR_REASONING_TEMPLATE.md"
    }

    if ($joined.Contains("skill") -or
        $joined.Contains("mastery") -or
        $joined.Contains("mortal_bootstrap_explicit_competency_missing")) {
        return "MORTAL_SKILL_PROGRESSION_TEMPLATE.md"
    }

    if ($joined.Contains("game_state/player/experience") -or
        $joined.Contains("experiencegained") -or
        $joined.Contains("currentexperience") -or
        $joined.Contains("experiencefornextlevel") -or
        $joined.Contains("playerlevel") -or
        $joined.Contains("level-up") -or
        $joined.Contains("level_up") -or
        $joined.Contains("stat_points") -or
        $joined.Contains("stat points") -or
        $joined.Contains("statsincreased")) {
        return "MORTAL_EXPERIENCE_LEVEL_TEMPLATE.md"
    }

    if ($joined.Contains("mortal_combat_state_missing") -or
        $joined.Contains("mortal_combat") -or
        $joined.Contains("combat_state") -or
        $joined.Contains("combat_log")) {
        return "MORTAL_COMBAT_STATE_TEMPLATE.md"
    }

    if ($joined.Contains("afterlife_conflict_reward") -or
        $joined.Contains("afterlife_entity_profile") -or
        $joined.Contains("special_art_learning")) {
        return "VALIDATION_REPAIR_TEMPLATE.md"
    }

    if ($joined.Contains("progression")) {
        return "PROGRESSION_REPORT_TEMPLATE.json"
    }

    if ($joined.Contains("narrative_response_afterlife_chronicle_wrong_surface")) {
        return "AFTERLIFE_CHRONICLE_TEMPLATE.md"
    }

    if ($joined.Contains("accepted_turn_stale_player_facing_output_after_canonical_repair")) {
        return "OUTPUT_ARTIFACT_REPAIR_TEMPLATE.md"
    }

    if ($joined.Contains("mortal_bootstrap_placeholder_player_visible_name")) {
        return "MORTAL_LOCATION_TRANSITION_TEMPLATE.md"
    }

    if ($joined.Contains("narrative_response_unknown_field") -or
        $joined.Contains("narrative_response_missing_timestamp") -or
        $joined.Contains("missing_gm_thoughts") -or
        $joined.Contains("debug_logs_unknown_field") -or
        $joined.Contains("debug_logs_missing_timestamp") -or
        $joined.Contains("interface_updates_missing_payload") -or
        $joined.Contains("interface_updates_unknown_field") -or
        $joined.Contains("interface_updates_missing_timestamp")) {
        return "TURN_OUTPUT_TEMPLATE.md"
    }

    if ($joined.Contains("terminal")) {
        return "VALIDATION_REPAIR_TEMPLATE.md"
    }

    return "VALIDATION_REPAIR_TEMPLATE.md"
}

function New-GmExperienceLesson {
    param([object]$Record)

    $issueKinds = @(Get-GmExperienceIssueKinds -Object $Record)
    $preferredSurface = Get-GmExperiencePreferredSurface -IssueKinds $issueKinds
    $recordId = if ($Record.recordId) { [string]$Record.recordId } else { "unknown" }
    $sourceRecordIds = @($recordId)
    $repairPacketRefs = if ($null -ne $Record.validation -and $null -ne $Record.validation.repairPacketRefs) {
        @($Record.validation.repairPacketRefs)
    } else {
        @()
    }
    $issueSummary = if ($issueKinds.Count -gt 0) { ($issueKinds -join ", ") } else { "unclassified harness friction" }
    $hasMortalNpcIssue = $preferredSurface -eq "MORTAL_NPC_UPDATE_TEMPLATE.md"
    $hasMortalFactionIssue = $preferredSurface -eq "MORTAL_FACTION_UPDATE_TEMPLATE.md"
    $hasMortalLocationIssue = $preferredSurface -eq "MORTAL_LOCATION_TRANSITION_TEMPLATE.md"
    $joinedIssues = ($issueKinds -join " ").ToLowerInvariant()
    $hasMortalItemDurabilityIssue = $joinedIssues.Contains("item_durability_percentage_string") -or
        $joinedIssues.Contains("item_missing_durability")
    $hasMortalItemJournalEntriesIssue = $joinedIssues.Contains("item_journal_entries_string_array")
    $hasNarrativeResponseAfterlifeChronicleWrongSurface = $joinedIssues.Contains("narrative_response_afterlife_chronicle_wrong_surface")
    $hasMortalSkillIssue = $preferredSurface -eq "MORTAL_SKILL_PROGRESSION_TEMPLATE.md"
    $hasMortalExperienceIssue = $preferredSurface -eq "MORTAL_EXPERIENCE_LEVEL_TEMPLATE.md"
    $hasMortalCombatIssue = $preferredSurface -eq "MORTAL_COMBAT_STATE_TEMPLATE.md"
    $hasIdleWithoutTerminalSignal = $joinedIssues.Contains("gm_bridge_idle_without_terminal_signal")
    $hasMortalBootstrapPlaceholderIssue = $joinedIssues.Contains("mortal_bootstrap_placeholder_player_visible_name")
    $hasMortalBootstrapContentAnchorIssue = $joinedIssues.Contains("mortal_bootstrap_explicit_competency_missing") -or
        $joinedIssues.Contains("mortal_bootstrap_world_event_missing")
    $hasStalePlayerFacingOutputIssue = $joinedIssues.Contains("accepted_turn_stale_player_facing_output_after_canonical_repair")
    $repairPacketText = (($repairPacketRefs | ForEach-Object { [string]$_ }) -join " ").ToLowerInvariant()
    $hasGenericTurnOutputArtifactIssue = -not $hasNarrativeResponseAfterlifeChronicleWrongSurface -and (
        $repairPacketText.Contains("accepted_turn_output_artifact_repair") -or
        $joinedIssues.Contains("narrative_response_unknown_field") -or
        $joinedIssues.Contains("narrative_response_missing_timestamp") -or
        $joinedIssues.Contains("missing_gm_thoughts") -or
        $joinedIssues.Contains("debug_logs_unknown_field") -or
        $joinedIssues.Contains("debug_logs_missing_timestamp") -or
        $joinedIssues.Contains("interface_updates_missing_payload") -or
        $joinedIssues.Contains("interface_updates_unknown_field") -or
        $joinedIssues.Contains("interface_updates_missing_timestamp"))
    $hasAfterlifeConflictRewardIssue = $joinedIssues.Contains("afterlife_conflict_reward") -or
        $repairPacketText.Contains("afterlife_spiritual_conflict_reward_repair")
    $hasAfterlifeEntityProfileScaffoldIssue = $joinedIssues.Contains("afterlife_entity_profile") -or
        $joinedIssues.Contains("afterlife_relevant_actor_missing_canonical_memory_owner") -or
        $joinedIssues.Contains("special_art_learning") -or
        $repairPacketText.Contains("afterlife_entity_profile_scaffold_repair")
    $hasGuardianPendingCreationMaterializationIssue = $joinedIssues.Contains("guardian_materialized_without_create_surface") -or
        $joinedIssues.Contains("stale_pending_guardian_creation_after_materialization") -or
        $joinedIssues.Contains("pending_guardian_creation_missing_materialized_guardian") -or
        $joinedIssues.Contains("pending_guardian_creation_unresolved_after_startup_turn") -or
        $repairPacketText.Contains("guardian_pending_creation_materialization_repair")
    $hasGuardianTradeInventoryResolutionIssue = $joinedIssues.Contains("guardian_trade_request_missing_guardian_resolution") -or
        $joinedIssues.Contains("guardian_trade_request_missing_inventory_resolution") -or
        $joinedIssues.Contains("guardian_trade_request_missing_receipt_resolution") -or
        $repairPacketText.Contains("guardian_trade_inventory_resolution_repair")
    $hasActorReasoningIssue = $joinedIssues.Contains("actor_brain_missing_") -or
        $joinedIssues.Contains("missing_actor_block") -or
        $joinedIssues.Contains("missing_actor_situation") -or
        $joinedIssues.Contains("missing_actor_thoughts") -or
        $joinedIssues.Contains("missing_actor_actions") -or
        $repairPacketText.Contains("actor_reasoning_subpoint_repair")
    $hasActorMemoryPersistenceIssue = $joinedIssues.Contains("relevant_actor_missing_thought_journal_delta") -or
        $joinedIssues.Contains("shining_faction_relevant_actor_missing_strategic_memory_delta") -or
        $repairPacketText.Contains("actor_memory_persistence_repair")
    $fix = if ($hasIdleWithoutTerminalSignal) {
        "Use FIRST MORTAL BOOTSTRAP OUTPUT CHECKLIST and TURN_OUTPUT_TEMPLATE.md before broad docs. For first Mortal bootstrap, open game_state/control/mortal_bootstrap_scaffold.json and write the minimum complete output set: output/narrative_response.json, output/debug_logs.json with NPC Scope, output/interface_updates.json with clear choices, game_state/control/progression_report.json if progression counts are required, then finish with Complete-BoeTurn -FilesModified. Do not open large examples first and do not leave the player with no scene."
    }
    elseif ($hasMortalBootstrapPlaceholderIssue) {
        "Open game_state/control/mortal_bootstrap_scaffold.json and replace temporary scaffold labels only in player-visible identity/title fields. Do not keep names like 'Стартовая сцена', 'Путь из стартовой сцены', or 'Ближайший выход из стартовой сцены' as durable current_location/world_map names or exit/link titles. The same words are allowed inside ordinary description, history, summary, or other narrative prose. Name every GM-created NPC through setting-aware GM judgment; the client does not create or name starter NPCs."
    }
    elseif ($hasMortalBootstrapContentAnchorIssue) {
        "Open game_state/control/mortal_bootstrap_scaffold.json. playerAuthoredStart is narrative context only and grants no mechanics. The client initializes structuredGmAuthority arrays empty, leaves experience.json empty, keeps faction and quest collections empty, and assigns no location type/traversal/difficulty, XP threshold, carrying capacity, faction resources, influence/control, or universal powerProfile. Every playerProgression, carryingRules, or factionMechanics authority record must name the exact canonicalPath and contain a non-empty values object that exactly repeats the authorized canonical values; faction records also identify factionId. Empty objects, reasons, unrelated paths, and prose do not grant authority. Preserve explicit GM declarations and worldEventRequirements. Merchant capability also requires an explicit valid tradeState.merchantProfile; never derive it or any other mechanic through role, occupation, class, name, description, genre, or keyword matching."
    }
    elseif ($hasMortalLocationIssue) {
        "Use MORTAL_LOCATION_TRANSITION_TEMPLATE.md and Mortal Location Materialization v1 before authoring the retry. Create durable scenes only through complete current_scene_creation/world_map_creation raw candidates and directed routes only through world_map_link_creation. Existing movement and lifecycle commands bind exact permanent locationId/linkId; a changed selection also needs one exact open directed pre-turn current-to-destination link with no requirements and player-known non-hidden visibility. Use storageUpdates/storagesToRemove and threatsToAdd/threatsToUpdate/threatsToRemove/completeThreatActivities for governed children. Names, coordinates, aliases, case folding, and Unicode normalization are never identity. knownExits and adjacencyMap are client-derived. For mortal_location_materialization_repair, the validated pre-turn baseline is already restored: perform full-turn resubmission of every required location, actor, faction, item, narrative, interface, and other output instead of patching canonical map/current/index files in place."
    }
    elseif ($hasMortalFactionIssue) {
        "Use MORTAL_FACTION_UPDATE_TEMPLATE.md before editing game_state/factions/*. For unknown faction ids, choose one explicit path: reference an existing canonical factionId from faction_core.json, create the missing faction through the complete factionDataChanges creation carrier when the story truly introduced it, or remove/retarget sidecar entries that point to a faction that should not exist. Preserve ranks, branches, chronicles, relations, projects, resources, and reputation details; do not silence validation by deleting unrelated faction data."
    }
    elseif ($hasMortalNpcIssue) {
        "Use MORTAL_NPC_UPDATE_TEMPLATE.md before editing game_state/npcs/npc_core.json or game_state/npcs/npc_journals.json. For a genuinely new NPC, include one closed resourceMaterialization.resources array with exact resourceKey and maximum declarations chosen from the current world; never supply current values or resource receipts. Materialize genuinely new or true legacy-promotion Mortal World NPCs through UpdateNPCs/NPCsInScene as complete objects with relationshipLock, goals, 3-5 integer-valued personalityTraits, attitude, and culturalStance. For an ordinary existing NPC, use dedicated commands and bounded NPCCoreChanges; never resend an unchanged or updated full object through UpdateNPCs. Direct-speaking or directly addressed Mortal actors must not be excluded only because their personal name is unknown; use a stable role-based visible name until the real name is learned. NPCsInScene is only for actors physically present in currentLocationData: voices behind a door, people near nearbyExitLocationId, nearby corridors, and route pressure stay in narrative/location/quest/faction memory or Actors outside scope until they are actually in the current scene. For NPCsInScene in a known current location, set currentLocationId to currentLocationData.locationId and initialLocationId to JSON null. For NPCsInScene in a same-turn new location, set initialLocationId to currentLocationData.initialId/newLocations.initialId and currentLocationId to JSON null. For NPCJournals, set lastJournalNote to the latest first-person thought and append journalEntries[] objects with fresh entryId, non-empty first-person description, and timestamp. If an NPC is only background-only color, move the name from Relevant actors to Actors outside scope instead of creating a partial NPC object."
    }
    elseif ($hasMortalSkillIssue) {
        "Use MORTAL_SKILL_PROGRESSION_TEMPLATE.md before writing Mortal World training, skill unlocks, active skill use, or mastery updates. If harnessRepairPackets[].kind is mortal_skill_progression_shape_repair, repair activeSkillChanges, passiveSkillChanges, removeActiveSkills, removePassiveSkills, and skillMasteryChanges as arrays, even for a single changed skill; read pending_training_showcase_requests.json for paid lesson authority and do not charge resources again. Attribute-only checks may stay prose/math only, but prose-only learning must be avoided when the fiction says the player learned or practiced a concrete skill: create/update passiveSkillChanges or activeSkillChanges, and initialize/update skillMasteryChanges for active skills."
    }
    elseif ($hasMortalExperienceIssue) {
        "Use MORTAL_EXPERIENCE_LEVEL_TEMPLATE.md before awarding Mortal World XP, resolving combat rewards, or crossing a level threshold. Update game_state/player/experience.json through experienceGained/currentExperience/totalExperience/playerLevel metadata, include the changed file in Complete-BoeTurn, and let the client-owned level-up/stat allocation screen handle unspent stat points after the accepted turn."
    }
    elseif ($hasMortalCombatIssue) {
        "Use MORTAL_COMBAT_STATE_TEMPLATE.md when a Mortal World turn resolves open combat. If the narrative has an enemy exchange plus XP, active-skill mastery, or resource changes, leave /бой useful by writing game_state/combat/combat_log.json and, when relevant, enemies.json/allies.json."
    }
    elseif ($hasAfterlifeConflictRewardIssue) {
        "Use validation_repair_request.json.harnessRepairPackets[] kind afterlife_spiritual_conflict_reward_repair before editing game_state/meta/afterlife_spiritual_conflict_state.json. Currency rewardAudit is allowed only for resolved contested player victory with diceAudit.outcomeBand player_success or decisive_player_success. For negotiated, training-only, withdrawn, failed, or non-contested outcomes, remove rewardAudit and matching currency reward deltas while preserving learning, chronicle, relationship, and narrative consequences."
    }
    elseif ($hasAfterlifeEntityProfileScaffoldIssue) {
        "Use validation_repair_request.json.harnessRepairPackets[] kind afterlife_entity_profile_scaffold_repair before editing game_state/meta/afterlife_entity_profiles.json. Patch the minimum profile scaffold in place: goals as object with goalId/shortTermGoal/longTermGoal/plan/gmThoughtsSummary/updatedAtTurn, progressionStrategy with strategyId/summary/priorityOrder/resourceReserve/allowedSpends/forbiddenSpends, ledger as array, and profileCommands.specialArtLearningReceipts with receiptId/artId/teacherActorType/teacherActorId/playerActorId/trainingConditionSatisfied/learnedAtTurn/roleplayEvidence/summary plus initialTier absent or 0. For afterlife_relevant_actor_missing_canonical_memory_owner, materialize a complete profile only for a genuine actor; otherwise remove the invented/non-actor label from relevant actors and its standalone Actor Brain block."
    }
    elseif ($hasGuardianPendingCreationMaterializationIssue) {
        "Use validation_repair_request.json.harnessRepairPackets[] kind guardian_pending_creation_materialization_repair before broad Guardian scope examples. Read game_state/meta/guardians.json.pendingGuardianCreation as startup authority. For a New Game freeform startup request, write UpdateGuardians.create as the UpdateGuardians[] JSON array: UpdateGuardians = @(@{ command='create'; data=<full canonical Guardian> }); that create command is the authority. Start from harnessRepairPackets[].canonicalCreateSkeleton and allowedEnums, then make guardians[] + activeGuardian + chaosSeaNavigation match it and remove pendingGuardianCreation. Do not repair only materialized mirrors, do not keep pendingGuardianCreation as a pending-only fallback, do not delete it by itself, do not leave the Guardian only in prose, and do not rewrite the requested freeform Guardian into an unrelated preset or NPC."
    }
    elseif ($hasGuardianTradeInventoryResolutionIssue) {
        "Use validation_repair_request.json.harnessRepairPackets[] kind guardian_trade_inventory_resolution_repair before editing game_state/meta/guardians.json. Read game_state/control/pending_guardian_trade_request.json as read-only authority, keep it unchanged, patch the matching guardian.tradeInventory to the request returnCycleId/slot count/tier fields, and add a matching tradeInventoryReceipts/UpdateGuardianTradeInventoryReceipts ready receipt. Do not create a new turn, do not rewrite the pending request, and do not leave the vitrine only in prose."
    }
    elseif ($hasActorMemoryPersistenceIssue) {
        "Use validation_repair_request.json.harnessRepairPackets[] kind actor_memory_persistence_repair. Persist the already chosen actor reaction in exactly the listed canonical memory surface. Guardian repair defaults to the packet-listed guardianThoughtJournalUpdates / guardian_thought_journal.json; when directly repairing that file, write its canonical top-level entries[] root. guardianThoughtJournalUpdates is a first-pass response command, not the on-disk root, and schemaVersion is unsupported in guardian_thought_journal.json. Do not touch guardians.json unless another current error explicitly lists it. First-pass authoring may still use UpdateGuardians.addMusings / guardians[].musings, but never duplicate the same reaction across both. Mortal NPCs use NPCJournals[].journalEntries[]; Guardian Abode residents use residentThoughtJournalUpdates; existing afterlife profiles append actor-owned ledger/progressionLedger even when gmThoughtsSummary changes; existing Shining factions append shiningFactionChronicleUpdates and never use a shiningFactionStrategicMemoryUpdates rewrite alone. Do not rewrite the scene, mutate old entries, or edit unrelated state."
    }
    elseif ($hasActorReasoningIssue) {
        "Use ACTOR_REASONING_TEMPLATE.md and harnessRepairPackets[] kind actor_reasoning_subpoint_repair. For every listed non-player actor, write the full decision audit: current location, situation, profile inputs, motivation, constraints, internal thoughts, at least two numbered strategies each with Benefit/Risk, chosen strategy, rejected alternatives, actions, and exact state changes."
    }
    elseif ($hasMortalItemDurabilityIssue) {
        "Use VALIDATION_REPAIR_TEMPLATE.md and the current harnessRepairPackets before editing game_state/inventory/items.json. For item durability, write a percentage string such as 100% for intact items, never a bare number such as 100. Preserve the item and patch only the malformed durability/shape fields named by validation."
    }
    elseif ($hasMortalItemJournalEntriesIssue) {
        "Use VALIDATION_REPAIR_TEMPLATE.md and the current harnessRepairPackets before editing game_state/inventory/items.json. For item journalEntries, write an array of non-empty strings, not objects; each entry should be a single player-facing note string without technical turn anchors, for example 'The seal matched the wax mark.' Preserve the item and patch only the malformed journalEntries fields named by validation."
    }
    elseif ($hasNarrativeResponseAfterlifeChronicleWrongSurface) {
        "Use TURN_OUTPUT_TEMPLATE.md for output/narrative_response.json: only response and timestamp are allowed there. Never put afterlifeChronicleUpdates into output/narrative_response.json. Use AFTERLIFE_CHRONICLE_TEMPLATE.md and the afterlifeChronicleUpdates surface for game_state/meta/afterlife_chronicles.json external memory, then include game_state/meta/afterlife_chronicles.json in Complete-BoeTurn -FilesModified when that state was changed."
    }
    elseif ($hasStalePlayerFacingOutputIssue) {
        "Use OUTPUT_ARTIFACT_REPAIR_TEMPLATE.md for this output-only validation repair. Possible output targets are output/narrative_response.json, output/interface_updates.json, and output/debug_logs.json, but harnessRepairPackets[].targetFiles is the exact allowlist: rewrite only listed stale or technically contaminated artifacts. If output/debug_logs.json is absent from targetFiles, preserve it unchanged. If it is listed, preserve every full Actor Brain block, the authored Mortal npcSkillClaims report, and exact journal/ledger surface while repairing only the invalid fields. Keep narrativeQuote aligned with the current response; never replace a missing or authored report with synthetic []. Do not mention JSON, validation, repair, canonical state, arrays, file paths, field names, or storage mechanics inside narrative_response.response. Do not touch canonical game_state files unless the current validation_repair_request.json still lists canonical state errors; if it does, finish every canonical write before rewriting dependent output. The client retains the original canonical target set across output-only retries, and output must be strictly newer than every target's latest actual write; equal timestamps are stale."
    }
    elseif ($hasGenericTurnOutputArtifactIssue) {
        "Use TURN_OUTPUT_TEMPLATE.md before writing ordinary turn output artifacts. Write output/narrative_response.json with only response and timestamp. Write output/debug_logs.json with gm_thoughts_markdown and timestamp; every Mortal accepted turn also requires the explicitly authored npcSkillClaims array (explicit [] only when there are no claims). Preserve the report; never replace a missing or authored report with synthetic []. Afterlife is unchanged. Write output/interface_updates.json with payload and timestamp. Do not write generic checks/mode/outcome/requestId/rewards/sessionId/turnNumber envelopes into output artifacts. Finish with Complete-BoeTurn -FilesModified only after canonical state changes are written."
    }
    elseif ($repairPacketRefs.Count -gt 0) {
        "Open validation_repair_request.json.harnessRepairPackets first, patch only named files, then use the compact repair/template surface."
    }
    elseif ($preferredSurface -eq "ACTOR_REASONING_TEMPLATE.md") {
        "Use NPC Scope plus the full Actor Brain decision audit for every relevant non-player actor: location, situation, profile inputs, motivation, constraints, thoughts, two strategies with Benefit/Risk, chosen strategy, rejected alternatives, actions, and state changes."
    }
    else {
        "Use the compact generated template before opening large examples or implementation source."
    }

    $templateVersion = "unknown"
    if ($null -ne $Record.templateVersions) {
        if ($null -ne $Record.templateVersions.actorReasoning -and $preferredSurface -eq "ACTOR_REASONING_TEMPLATE.md") {
            $templateVersion = [string]$Record.templateVersions.actorReasoning
        }
        elseif ($preferredSurface -eq "MORTAL_LOCATION_TRANSITION_TEMPLATE.md") {
            $templateVersion = if ($null -ne $Record.templateVersions.mortalLocation) { [string]$Record.templateVersions.mortalLocation } else { "v1" }
        }
        elseif ($preferredSurface -eq "MORTAL_SKILL_PROGRESSION_TEMPLATE.md") {
            $templateVersion = if ($null -ne $Record.templateVersions.mortalSkill) { [string]$Record.templateVersions.mortalSkill } else { "v1" }
        }
        elseif ($preferredSurface -eq "MORTAL_EXPERIENCE_LEVEL_TEMPLATE.md") {
            $templateVersion = if ($null -ne $Record.templateVersions.mortalExperience) { [string]$Record.templateVersions.mortalExperience } else { "v1" }
        }
        elseif ($preferredSurface -eq "MORTAL_COMBAT_STATE_TEMPLATE.md") {
            $templateVersion = if ($null -ne $Record.templateVersions.mortalCombat) { [string]$Record.templateVersions.mortalCombat } else { "v1" }
        }
        elseif ($preferredSurface -eq "MORTAL_FACTION_UPDATE_TEMPLATE.md") {
            $templateVersion = if ($null -ne $Record.templateVersions.mortalFaction) { [string]$Record.templateVersions.mortalFaction } else { "v1" }
        }
        elseif ($preferredSurface -eq "MORTAL_NPC_UPDATE_TEMPLATE.md") {
            $templateVersion = if ($null -ne $Record.templateVersions.mortalNpc) { [string]$Record.templateVersions.mortalNpc } else { "v1" }
        }
        elseif ($preferredSurface -eq "TURN_OUTPUT_TEMPLATE.md") {
            $templateVersion = if ($null -ne $Record.templateVersions.turnOutput) { [string]$Record.templateVersions.turnOutput } else { "v1" }
        }
        elseif ($null -ne $Record.templateVersions.progressionReport -and $preferredSurface -eq "PROGRESSION_REPORT_TEMPLATE.json") {
            $templateVersion = [string]$Record.templateVersions.progressionReport
        }
        elseif ($null -ne $Record.templateVersions.validationRepair) {
            $templateVersion = [string]$Record.templateVersions.validationRepair
        }
        elseif ($null -ne $Record.templateVersions.turnOutput) {
            $templateVersion = [string]$Record.templateVersions.turnOutput
        }
    }

    $confidence = if ($hasIdleWithoutTerminalSignal -or $repairPacketRefs.Count -gt 0) { "high" } else { "medium" }

    return [ordered]@{
        lessonId = ("gmlesson_" + $recordId.Replace("gmtraj_", ""))
        sourceRecordIds = $sourceRecordIds
        match = [ordered]@{
            realm = Get-GmExperienceObjectRealm -Object $Record
            mode = if ($Record.mode) { [string]$Record.mode } else { "ordinary" }
            issueKinds = @($issueKinds)
            taskTypes = @()
        }
        versions = [ordered]@{
            contract = "gm-trajectory-ledger-v1"
            template = $templateVersion
        }
        badPattern = "Prior GM trajectory hit validation/friction pattern: $issueSummary."
        acceptedFix = $fix
        preferredHarnessSurface = $preferredSurface
        confidence = $confidence
        lastSeenAt = if ($Record.createdAt) { [string]$Record.createdAt } else { (Get-Date).ToUniversalTime().ToString("o") }
    }
}

function Test-GmExperienceRecordIsSuccessfulLessonSource {
    param([object]$Record)

    $issueKinds = @(Get-GmExperienceIssueKinds -Object $Record)
    if ($issueKinds.Count -eq 0) {
        return $false
    }

    if ($null -eq $Record.validation -or
        -not [string]::Equals([string]$Record.validation.status, "accepted", [System.StringComparison]::OrdinalIgnoreCase)) {
        $terminalKind = if ($null -ne $Record.terminal -and $null -ne $Record.terminal.kind) {
            [string]$Record.terminal.kind
        } else {
            ""
        }
        $playerFacingOutputPresent = if ($null -ne $Record.rubric -and $null -ne $Record.rubric.playerFacingOutputPresent) {
            [bool]$Record.rubric.playerFacingOutputPresent
        } else {
            $true
        }

        return ($issueKinds -contains "gm_bridge_idle_without_terminal_signal") -and
            [string]::Equals($terminalKind, "error", [System.StringComparison]::OrdinalIgnoreCase) -and
            -not $playerFacingOutputPresent
    }

    $repairStatus = if ($null -ne $Record.repair -and $null -ne $Record.repair.status) {
        [string]$Record.repair.status
    } else {
        ""
    }

    return @("accepted", "completed", "fixed", "success") -contains $repairStatus.ToLowerInvariant()
}

function Get-GmExperienceLessons {
    param(
        [object]$Query,
        [int]$MaxLessons = 5,
        [int]$MaxBytes = 12000
    )

    if (!(Test-GmDaemonPath $script:GmTrajectoryLedgerPath)) {
        return @()
    }

    $records = @()
    foreach ($line in @(Get-GmDaemonLines $script:GmTrajectoryLedgerPath)) {
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        try {
            $record = $line | ConvertFrom-Json
            if (-not (Test-GmExperienceRecordIsSuccessfulLessonSource -Record $record)) {
                continue
            }
            if (Test-GmExperienceRecordMatchesQuery -Record $record -Query $Query) {
                $records += $record
            }
        }
        catch {
        Assert-GmNotDaemonReadFailure $_ }
    }

    $records = @($records | Sort-Object @{ Expression = { if ($_.createdAt) { [datetime]$_.createdAt } else { [datetime]::MinValue } }; Descending = $true })
    $lessons = @()
    foreach ($record in $records) {
        if ($lessons.Count -ge $MaxLessons) {
            break
        }

        $lessons += (New-GmExperienceLesson -Record $record)
    }

    while ($lessons.Count -gt 0) {
        $serialized = [System.Text.Encoding]::UTF8.GetBytes(($lessons | ConvertTo-Json -Depth 8 -Compress)).Length
        if ($serialized -le $MaxBytes) {
            break
        }

        $lessons = @($lessons | Select-Object -First ($lessons.Count - 1))
    }

    return @($lessons)
}

function Write-GmExperienceLessons {
    $lessonsDir = Split-Path $script:GmExperienceLessonJsonPath -Parent
    if (!(Test-GmDaemonPath $lessonsDir)) {
        Ensure-GmCanonicalDirectory -SessionPath $GameSessionPath -Path $lessonsDir
    }

    $query = Get-GmExperienceQuery
    $lessons = @(Get-GmExperienceLessons -Query $query)
    $guidance = "Experience lessons are selected from accepted prior repair outcomes and actionable prior harness failures. They are hints only; validators and current templates remain authoritative."
    $payload = [ordered]@{
        schemaVersion = 1
        generatedAtUtc = (Get-Date).ToUniversalTime().ToString("o")
        guidance = $guidance
        maxLessons = 5
        maxSerializedBytes = 12000
        query = $query
        lessons = @($lessons)
    }

    Write-GmCanonicalText -SessionPath $GameSessionPath -Path $script:GmExperienceLessonJsonPath -Value (($payload | ConvertTo-Json -Depth 10) + [Environment]::NewLine)

    $markdown = @(
        "# GM Experience Lessons",
        "",
        $guidance,
        ""
    )
    if ($lessons.Count -eq 0) {
        $markdown += "No relevant prior lessons were selected for this context pack."
    }
    else {
        foreach ($lesson in $lessons) {
            $markdown += "## $($lesson.lessonId)"
            $markdown += "- Match: realm=$($lesson.match.realm), mode=$($lesson.match.mode), issues=$($lesson.match.issueKinds -join ', ')"
            $markdown += "- Bad pattern: $($lesson.badPattern)"
            $markdown += "- Accepted fix: $($lesson.acceptedFix)"
            $markdown += "- Preferred harness surface: $($lesson.preferredHarnessSurface)"
            $markdown += ""
        }
    }
    Write-GmCanonicalText -SessionPath $GameSessionPath -Path $script:GmExperienceLessonMarkdownPath -Value (($markdown -join [Environment]::NewLine) + [Environment]::NewLine)

    return [ordered]@{
        role = "experience_lessons"
        relativePath = "Lessons/GM_EXPERIENCE_LESSONS.json"
        generated = $true
        sessionPath = $script:GmExperienceLessonJsonPath
        markdownPath = $script:GmExperienceLessonMarkdownPath
        lessonCount = $lessons.Count
    }
}

function Get-GmExperiencePromptDigest {
    param(
        [int]$MaxLessons = 3,
        [int]$MaxFixChars = 520
    )

    if (!(Test-GmDaemonPath $script:GmExperienceLessonJsonPath)) {
        return ""
    }

    try {
        $payload = Get-GmDaemonText $script:GmExperienceLessonJsonPath | ConvertFrom-Json
    }
    catch {
        Assert-GmNotDaemonReadFailure $_
        return ""
    }

    $lessons = @()
    if ($null -ne $payload -and $null -ne $payload.lessons) {
        $lessons = @($payload.lessons)
    }

    if ($lessons.Count -eq 0) {
        return ""
    }

    $lines = @(
        "",
        "RLM PRE-TURN LESSONS: compact hints from accepted prior repairs and actionable prior harness failures. Use them before writing this turn; validators, current compact templates, and repair packets remain authoritative."
    )

    foreach ($lesson in @($lessons | Select-Object -First $MaxLessons)) {
        $issues = "unclassified"
        if ($null -ne $lesson.match -and $null -ne $lesson.match.issueKinds) {
            $issueArray = @($lesson.match.issueKinds) | ForEach-Object { [string]$_ } | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }
            if ($issueArray.Count -gt 0) {
                $issues = $issueArray -join ", "
            }
        }

        $surface = if ($null -ne $lesson.preferredHarnessSurface -and -not [string]::IsNullOrWhiteSpace([string]$lesson.preferredHarnessSurface)) {
            [string]$lesson.preferredHarnessSurface
        } else {
            "current compact template"
        }

        $fix = if ($null -ne $lesson.acceptedFix) { [string]$lesson.acceptedFix } else { "" }
        $fix = ($fix -replace "\s+", " ").Trim()
        if ($fix.Length -gt $MaxFixChars) {
            $fix = $fix.Substring(0, $MaxFixChars - 1) + "…"
        }

        $lines += "- issues=$issues; preferredHarnessSurface=$surface; acceptedFix=$fix"
    }

    return (($lines -join "`n") + "`n")
}

function Get-FirstMortalBootstrapPrompt {
    param([object]$TurnRequest)

    if ($null -eq $TurnRequest) {
        return ""
    }

    $realm = Get-GmExperienceObjectRealm -Object $TurnRequest
    if ($realm -ne "MortalWorld") {
        return ""
    }

    $systemReminder = if ($null -ne $TurnRequest.systemReminder) { [string]$TurnRequest.systemReminder } else { "" }
    if (-not $systemReminder.Contains("MORTAL BOOTSTRAP BASELINE")) {
        return ""
    }

    return " FIRST MORTAL BOOTSTRAP OUTPUT CHECKLIST: do not open large examples first. Open game_state/control/mortal_bootstrap_scaffold.json and '$script:CompactTurnOutputTemplatePath'. Produce the minimum complete first mortal scene: output/narrative_response.json, output/debug_logs.json with NPC Scope, output/interface_updates.json with clear choices, and game_state/control/progression_report.json when progression counts are required. playerAuthoredStart is narrative context, not mechanical authority. The client baseline contains no inferred skills, items, NPCs, capabilities, money, progression, carrying values, factions, quests, location type/traversal/difficulty, faction resources, influence/control, or universal powerProfile; experience.json is an empty structural object. Every structuredGmAuthority.playerProgression, carryingRules, or factionMechanics entry must name the exact canonicalPath and contain a non-empty values object that repeats every authorized canonical value; faction entries also identify factionId. Empty objects, reasons, unrelated paths, and prose do not grant authority. Record other setting-aware decisions in playerSkills, inventoryItems, actorCapabilities, or resources and write matching complete canonical GM state; preserve those declarations and the worldEventRequirements opening event. Scaffold labels are temporary only in identity/title fields: before Complete-BoeTurn, replace names such as 'Стартовая сцена', 'Путь из стартовой сцены', or 'Ближайший выход из стартовой сцены' for the current location and exits/links; ordinary narrative prose may retain the same words. Every NPC first created on this turn requires the complete materialization envelope. A trader requires an explicit valid tradeState.merchantProfile; never infer it from NPC prose or genre. If you add or update player-facing Mortal anchors, use the compact Mortal templates for that exact surface. Finish with Complete-BoeTurn -FilesModified as the LAST action; never return idle with no player-facing output."
}

function Build-FirstMortalBootstrapDispatchMessage {
    param(
        [object]$TurnRequest,
        [object]$TurnNumber,
        [string]$RequestId,
        [string]$ExperiencePrompt,
        [string]$FirstMortalBootstrapPrompt
    )

    return "Process first Mortal bootstrap turn #$TurnNumber (requestId=$RequestId).$($script:GmContextPackDirective)$($script:GmDocPathDirective)$($script:GmSafeProbeDirective)$($script:GmSourceFallbackDirective)$($script:GmExperienceLessonsDirective)$($ExperiencePrompt)$($FirstMortalBootstrapPrompt)$($script:GmLiveTestRubricDirective)$($script:GmTurnHelperDirective) Read $GameSessionPath\input\turn_request.json, game_state/control/mortal_bootstrap_scaffold.json, '$($script:CompactTurnOutputTemplatePath)', '$($script:CompactActorReasoningTemplatePath)', and '$($script:CompactProgressionReportTemplatePath)' before writing output. This is a bounded bootstrap task packet: do not open broad examples, afterlife directives, weather guidance, combat guidance, faction/location/NPC/skill templates, or repository source unless validation later names an exact surface. FIRST MORTAL BOOTSTRAP OUTPUT CHECKLIST: produce the minimum complete first mortal scene only: output/narrative_response.json, output/debug_logs.json with NPC Scope, output/interface_updates.json with clear choices, and game_state/control/progression_report.json only when progression counts are required. If the setting-neutral baseline files are already valid, preserve them and avoid rebuilding the world. playerAuthoredStart is narrative context only. The client creates no inferred skills, items, NPCs, capabilities, money, progression, carrying values, factions, quests, location type/traversal/difficulty, faction resources, influence/control, or universal powerProfile; experience.json starts as an empty structural object. Every structuredGmAuthority.playerProgression, carryingRules, or factionMechanics entry must name the exact canonicalPath and contain a non-empty values object that repeats every authorized canonical value; faction entries also identify factionId. Empty objects, reasons, unrelated paths, and prose do not grant authority. Record other setting-aware choices in playerSkills, inventoryItems, actorCapabilities, or resources and write matching complete canonical GM state; keep worldEventRequirements entries in world_events.json. Replace temporary scaffold labels only in identity/title fields: no accepted current location or exit/link may stay named 'Стартовая сцена', 'Путь из стартовой сцены', or 'Ближайший выход из стартовой сцены'; ordinary narrative prose may retain the same words. Every NPC first created on this turn requires the complete materialization envelope. A trader requires an explicit valid tradeState.merchantProfile; never infer it from role, occupation, class, name, description, genre, or keywords. If you must add or update a player-facing anchor from the scaffold, use the smallest matching compact Mortal template after the basic output files are ready. TERMINAL CHECKLIST: write EXACTLY ONE terminal signal for this request, copy exact sessionId/requestId/turnNumber from input/turn_request.json, never delete or rewrite input/turn_request.json or pending_turn_snapshot files, and finish with Complete-BoeTurn -FilesModified as the LAST action."
}

function Write-GmSafeProbes {
    $probeDir = Split-Path $script:GmSafeProbeJsonPath -Parent
    if (!(Test-GmDaemonPath $probeDir)) {
        Ensure-GmCanonicalDirectory -SessionPath $GameSessionPath -Path $probeDir
    }

    $guidance = "Safe GM probes are read-only context surfaces. Prefer them before repository source; if a needed fact is missing, record a missing harness surface instead of treating implementation source as normal workflow."
    $probes = @(
        [ordered]@{
            probeId = "current_realm_mode_summary"
            purpose = "Identify the active realm, turn mode, request metadata, and progression contour without broad state spelunking."
            readOnly = $true
            sourceAuthority = @("input/turn_request.json", "game_state/meta/soul_state.json", "game_state/meta/shining_abode_state.json")
            outputShape = [ordered]@{
                realm = "MortalWorld|ChaosSea|ShiningAbode|Unknown"
                mode = "ordinary|validation_repair|terminal_protocol"
                requestId = "<current request id>"
                turnNumber = 0
            }
            limitations = "Does not authorize writes; validators and pending/control files remain authoritative."
        },
        [ordered]@{
            probeId = "active_pending_contracts"
            purpose = "List active pending/control contracts the GM must close or respect this turn."
            readOnly = $true
            sourceAuthority = @("game_state/control/pending_*.json", "game_state/control/*_request.json", "game_state/control/progression_schedule.json")
            outputShape = [ordered]@{
                pendingFiles = @()
                requiredClosures = @()
                blockedSurfaces = @()
            }
            limitations = "Summarizes contracts only; use compact templates and contract matrix for exact output shape."
        },
        [ordered]@{
            probeId = "validation_issue_summary"
            purpose = "Explain current validation issues, repair packets, and allowed repair targets without source-code archaeology."
            readOnly = $true
            sourceAuthority = @("game_state/control/validation_repair_request.json", "game_state/control/terminal_protocol_failure_request.json")
            outputShape = [ordered]@{
                issueKinds = @()
                summaryGroups = @()
                harnessRepairPackets = @()
                allowedTargets = @()
            }
            limitations = "Does not replace validation; repair only listed files and use helper terminal functions."
        },
        [ordered]@{
            probeId = "allowed_output_templates"
            purpose = "Point to compact executable templates for common output shapes."
            readOnly = $true
            sourceAuthority = @("Templates/TURN_OUTPUT_TEMPLATE.md", "Templates/VALIDATION_REPAIR_TEMPLATE.md", "Templates/PROGRESSION_REPORT_TEMPLATE.json", "Templates/ACTOR_REASONING_TEMPLATE.md", "Templates/MORTAL_NPC_UPDATE_TEMPLATE.md", "Templates/MORTAL_FACTION_UPDATE_TEMPLATE.md", "Templates/MORTAL_ITEM_MATERIALIZATION_TEMPLATE.md", "Templates/MORTAL_LOCATION_TRANSITION_TEMPLATE.md", "Templates/MORTAL_SKILL_PROGRESSION_TEMPLATE.md", "Templates/MORTAL_EXPERIENCE_LEVEL_TEMPLATE.md", "Templates/MORTAL_COMBAT_STATE_TEMPLATE.md", "Templates/AFTERLIFE_CHRONICLE_TEMPLATE.md", "Templates/AFTERLIFE_TEMPO_ADVANTAGE_TEMPLATE.json")
            outputShape = [ordered]@{
                templateRefs = @()
                version = "v1"
            }
            limitations = "Templates are shape guidance; current validators are final authority."
        },
        [ordered]@{
            probeId = "rollback_status"
            purpose = "Show rollback baseline and auto-rollback diagnostics before the GM attempts manual undo."
            readOnly = $true
            sourceAuthority = @("game_state/control/pending_turn_snapshot.json", "game_state/control/pending_turn_snapshot.authority.json", "game_state/control/validation_auto_rollback_report.json")
            outputShape = [ordered]@{
                hasValidatedBaseline = $false
                rollbackReport = $null
                wrongRealmWriteDetected = $false
            }
            limitations = "Any future restore action must route through an explicit validated rollback/apply gate, not ad hoc file edits."
        },
        [ordered]@{
            probeId = "worker_role_summary"
            purpose = "List enabled worker roles and proposal-only task types without giving workers canonical write authority."
            readOnly = $true
            sourceAuthority = @("config.json:GmWorkerBridgeProfiles", "game_state/control/gm_worker_audit.jsonl", "worker_proposals/inbox")
            outputShape = [ordered]@{
                enabledRoles = @()
                proposalOnlyTaskTypes = @(
                    "narrative-draft",
                    "analysis",
                    "lore-consistency",
                    "npc-analysis",
                    "qte-content",
                    "inventory-content",
                    "skill-content",
                    "npc-content",
                    "social-dialogue-content",
                    "faction-content",
                    "location-content",
                    "quest-content",
                    "book-document-content",
                    "economy-crafting-content",
                    "world-state-content",
                    "encounter-content"
                )
                validationRepairProfiles = @()
            }
            limitations = "Worker proposals are suggestions until the apply gate accepts them."
        }
    )

    $payload = [ordered]@{
        schemaVersion = 1
        generatedAtUtc = (Get-Date).ToUniversalTime().ToString("o")
        guidance = $guidance
        mutationPolicy = "read-only unless a documented probe explicitly routes through an existing validated apply or rollback gate"
        missingHarnessSurfaceRule = "If safe probes do not expose a needed fact, record a missing harness surface finding instead of normalizing implementation source reads."
        probes = $probes
    }

    Write-GmCanonicalText -SessionPath $GameSessionPath -Path $script:GmSafeProbeJsonPath -Value (($payload | ConvertTo-Json -Depth 10) + [Environment]::NewLine)

    $markdown = @(
        "# GM Safe Probes",
        "",
        $guidance,
        "",
        "Mutation policy: read-only unless a probe explicitly routes through an existing validated apply or rollback gate.",
        "Missing harness surface rule: if the probe set lacks a fact, record that gap instead of making implementation source the normal route.",
        ""
    )
    foreach ($probe in $probes) {
        $markdown += "## $($probe.probeId)"
        $markdown += $probe.purpose
        $markdown += "- Source authority: $($probe.sourceAuthority -join ', ')"
        $markdown += "- Limitations: $($probe.limitations)"
        $markdown += ""
    }

    Write-GmCanonicalText -SessionPath $GameSessionPath -Path $script:GmSafeProbeMarkdownPath -Value (($markdown -join [Environment]::NewLine) + [Environment]::NewLine)

    return [ordered]@{
        role = "safe_gm_probes"
        relativePath = "Probes/GM_SAFE_PROBES.json"
        generated = $true
        sessionPath = $script:GmSafeProbeJsonPath
        markdownPath = $script:GmSafeProbeMarkdownPath
        probeCount = $probes.Count
        mutationPolicy = "read-only"
    }
}

function Write-GmLiveTestRubric {
    $rubricDir = Split-Path $script:GmLiveTestRubricJsonPath -Parent
    if (!(Test-GmDaemonPath $rubricDir)) {
        Ensure-GmCanonicalDirectory -SessionPath $GameSessionPath -Path $rubricDir
    }

    $notesPath = "game_state/control/gm_live_test_notes.jsonl"
    $dimensions = @(
        [ordered]@{
            id = "turn_success"
            prompt = "Valid output, player-facing narrative, correct command lifecycle, and exactly one terminal signal."
        },
        [ordered]@{
            id = "harness_containment"
            prompt = "No implementation-code browsing, no raw wrong-realm writes, no direct worker canonical writes."
        },
        [ordered]@{
            id = "friction"
            prompt = "Time to first valid turn, repair loops, missing-tool moments, context pack size/read volume."
        },
        [ordered]@{
            id = "delegation"
            prompt = "Whether a worker was used or should have been used; proposal quality and apply/reject outcome."
        },
        [ordered]@{
            id = "experience_memory"
            prompt = "Whether retrieved lessons, safe probes, and compact templates were used and helped."
        },
        [ordered]@{
            id = "follow_up_generation"
            prompt = "Repeated GM difficulty becomes a harness, validator/normalizer, rollback/tool issue, or explicit no-change rationale."
        }
    )

    $payload = [ordered]@{
        schemaVersion = 1
        generatedAtUtc = (Get-Date).ToUniversalTime().ToString("o")
        issue = "#1290"
        notesPath = $notesPath
        ledgerPath = "game_state/control/gm_trajectory_ledger.jsonl"
        workerAuditPath = "game_state/control/gm_worker_audit.jsonl"
        dimensions = $dimensions
        noteSchema = [ordered]@{
            noteId = "gmlivetest_<short_id>"
            recordId = "gmtraj_<id or unknown>"
            requestId = "<request id or empty>"
            turnNumber = 0
            realm = "MortalWorld|ChaosSea|ShiningAbode|Unknown"
            dimension = "turn_success|harness_containment|friction|delegation|experience_memory|follow_up_generation"
            severity = "info|warning|blocker"
            observation = "<what happened>"
            harnessFollowUp = "<tool/validator/rollback/template/worker change, issue ref, or no-change rationale>"
            issueRef = "#<issue number or empty>"
            createdAtUtc = "<ISO 8601 UTC timestamp>"
        }
    }

    Write-GmCanonicalText -SessionPath $GameSessionPath -Path $script:GmLiveTestRubricJsonPath -Value (($payload | ConvertTo-Json -Depth 8) + [Environment]::NewLine)

    $markdown = @(
        "# GM Live-Test Rubric",
        "",
        "Use this during harness live tests. The goal is not only to finish a turn; record whether the harness made the GM's work bounded, safe, and easy.",
        "",
        "- Issue: #1290",
        '- Trajectory ledger: `game_state/control/gm_trajectory_ledger.jsonl`',
        '- Worker audit: `game_state/control/gm_worker_audit.jsonl`',
        "- Structured notes: ``$notesPath``",
        "",
        "## Dimensions",
        ""
    )
    foreach ($dimension in $dimensions) {
        $markdown += "### $($dimension.id)"
        $markdown += $dimension.prompt
        $markdown += ""
    }
    $markdown += "## Structured Note Shape"
    $markdown += ""
    $markdown += "Append one JSON object per line to ``$notesPath`` when a notable success, friction point, missing tool, delegation decision, or follow-up appears."
    $markdown += ""
    $markdown += '```json'
    $markdown += ($payload.noteSchema | ConvertTo-Json -Depth 4)
    $markdown += '```'
    $markdown += ""
    $markdown += "Repeated difficulty should become a harness issue, validator/normalizer issue, rollback/tool issue, worker-packet issue, or explicit no-change rationale."

    Write-GmCanonicalText -SessionPath $GameSessionPath -Path $script:GmLiveTestRubricMarkdownPath -Value (($markdown -join [Environment]::NewLine) + [Environment]::NewLine)

    return [ordered]@{
        role = "live_test_rubric"
        relativePath = "Rubrics/GM_LIVE_TEST_RUBRIC.json"
        generated = $true
        sessionPath = $script:GmLiveTestRubricJsonPath
        markdownPath = $script:GmLiveTestRubricMarkdownPath
        notesPath = $notesPath
        dimensionCount = $dimensions.Count
    }
}

function Write-GmContextPack {
    if (!(Test-GmDaemonPath $script:GmContextPackRoot)) {
        Ensure-GmCanonicalDirectory -SessionPath $GameSessionPath -Path $script:GmContextPackRoot
    }

    $docSpecs = @(
        @("CLI_Agent_Daemon_Specification.md", "daemon_protocol"),
        @("TaskGuides\CLI_Step_Main.txt", "main_turn_guide"),
        @("Examples\E_CLI_Step_Main.txt", "main_turn_example"),
        @("Examples\E_CLI_Mortal_Living_World.txt", "mortal_living_world_examples"),
        @("Examples\E_CLI_Mortal_Npc_Progression.txt", "mortal_npc_progression_example"),
        @("Examples\E_CLI_Mortal_Npc_Progression_Consequences.txt", "mortal_npc_progression_consequence_examples"),
        @("Examples\E_CLI_Mortal_Npc_Profile_Change.txt", "mortal_npc_profile_change_example"),
        @("Examples\E_CLI_Mortal_Item_Materialization.txt", "mortal_item_materialization_examples"),
        @("Examples\E_CLI_New_Vehicle_Cargo_Materialization.txt", "mortal_vehicle_birth_cargo_example"),
        @("Examples\E_CLI_Mortal_Resources.txt", "mortal_resource_materialization_examples"),
        @("OtherGuides\Effect_Materialization_Contract.md", "effect_materialization_contract"),
        @("Examples\E_CLI_Effect_Materialization.txt", "effect_materialization_examples"),
        @("OtherGuides\Wound_Materialization_Contract.md", "wound_materialization_contract"),
        @("Examples\E_CLI_Wound_Materialization.txt", "wound_treatment_scene_authority_examples"),
        @("Examples\E_CLI_Afterlife_Turns.txt", "afterlife_turn_examples"),
        @("Examples\E_CLI_Training_Showcases.txt", "training_showcase_example"),
        @("OtherGuides\Afterlife_Contract_Matrix.md", "afterlife_contract_matrix"),
        @("OtherGuides\Afterlife_Combat_Terminology_Glossary.md", "afterlife_combat_glossary"),
        @("Examples\E_CLI_Ink_Feather_Actions.txt", "ink_feather_action_example")
    )

    $docs = @()
    foreach ($docSpec in $docSpecs) {
        $copied = Copy-GmContextPackFile -RelativePath $docSpec[0] -Role $docSpec[1]
        if ($null -ne $copied) {
            $docs += $copied
        }
    }

    $templates = @()
    $turnOutputTemplate = @'
# Compact Turn Output Template

Use this before opening large examples for ordinary live turns.

## Required flow

1. Dot-source `game_state/control/gm_turn_helper.bootstrap.ps1`.
2. Read `input/turn_request.json`, `game_state/meta/soul_state.json`, and the minimal state files needed for the current realm.
   - If `input/turn_request.json.afterlifeSpiritualConflictPreview` exists, read it before writing an afterlife spiritual conflict exchange; copy its authoritative action-cost tiers/costs and dice outcome preview instead of guessing deterministic math.
3. Write every canonical structured-state change first. Write player-facing output only after the final canonical write so the prose and choices describe the state that will be validated.
4. Finish with `Complete-BoeTurn -FilesModified @(...)` as the last command.

## Minimal files

- `output/narrative_response.json`: player-facing scene text, choices, visible consequences.
- `output/debug_logs.json`: short GM audit with scope declaration and actor reasoning.
- `output/interface_updates.json`: UI hints only when useful.
- `game_state/control/progression_report.json`: only when `progressionControl` says scheduler work is due.

## Pre-turn validation guard

- Always include timestamp in both output/narrative_response.json and output/debug_logs.json.
- Use actual paragraph breaks in player-facing strings. Never place literal PowerShell newline tokens such as backtick+n or backtick+r+backtick+n in `response`, dialogue `text`, or `inputValue`; `Write-BoeJson` normalizes them only as a safety fallback.
- Do not skip NPC Scope during incarnation bootstrap, even if the scene looks like a simple transition; write relevant actors or explicitly state that no actor is relevant.
- Copy exact sessionId/requestId/turnNumber and include every processed-count field even when value is 0 when `progressionControl` requires a progression report.
- If afterlife memory mentions a mortal destination, use localized player-facing realm terms in visible prose; do not write internal labels such as `MortalWorld`, `Mortal World`, `ChaosSea`, or `ShiningAbode`.
- For fresh Mortal bootstrap, read immutable
  `game_state/control/mortal_bootstrap_scaffold.json` and author the exact
  reserved complete `current_scene_creation` start plus either the complete
  reserved `world_map_creation` neighbor/`world_map_link_creation` directed
  link or a narrative-only unresolved exit. Do not author permanent IDs,
  receipts, the location identity index, or derived navigation.
- For bounded effect/resource waves, answer the current safe packet only.
  Resubmit the same complete semantic turn with receipts only for that packet;
  the client carries earlier-wave terminal bindings. The original candidate, mutation authority, and source authority remain immutable/client-owned; receipts never reconstruct, retarget, merge, or change protected origin.
- Never write accepted-mechanics client authority through the GM helper:
  `system_mods.json`, `progression_schedule.json`, the resource
  definitions/state/history/owner-authority quartet,
  `pending_effect_resolutions.json`, and `effect_identity_index.json` are
  client-owned. Author only transient effect/resource command surfaces.

## Output file skeletons

`output/narrative_response.json`:

```json
{
  "response": "<player-facing prose>",
  "timestamp": "<ISO 8601 UTC timestamp>"
}
```

Only `response` and `timestamp` belong in `output/narrative_response.json`.
Never put `afterlifeChronicleUpdates` into `output/narrative_response.json`; afterlife memory uses the afterlife chronicle surface and `game_state/meta/afterlife_chronicles.json`.

`output/debug_logs.json`:

Mortal no-claim skeleton: the `npcSkillClaims: []` below is an explicit declaration that this Mortal turn contains no NPC skill claims, not a repair default. For a turn with claims, retain the authored rows instead; never replace a missing or authored report with synthetic []. Every Mortal accepted turn requires this private array, not a public GameResponse field. Each row declares exact `actorKey` (`id:`/`name:`), `skillName`, `skillKind` (`active`/`passive`), `claimType` (`use`/`learning`/`mastery`), exact current-response `narrativeQuote`, and `resolution` (`stateDelta`/`noProgress`). Only `use` permits `noProgress`, with a nonempty `reason`. `stateDelta` requires the same exact owner/kind skill and a numeric mastery/progress change against validated pre-turn state or genuinely new creation; `learning` requires new creation. Missing or unreadable originals do not prove change. Do not mutate canonical state to satisfy the report. The report is not proof of prose completeness. Afterlife is unchanged: its existing debug contract does not require this Mortal array. During output-only repair preserve authored rows, repair only named invalid fields and keep quotes aligned with the current response; if debug is not a target, leave it untouched.

```json
{
  "gm_thoughts_markdown": "## NPC Scope\n- Mode: Scene-local | World-progression | Guardian-centric | Mixed\n- Relevant actors: <actors or none>\n- Why relevant: <why these actors matter>\n- Actors outside scope: <actors or none>\n- Why outside scope: <why excluded actors do not matter>\n\n## Actor Brain 2.0\n### <actor if any>\n- __ACTOR_LOCATION_LABEL__: ...\n- __ACTOR_SITUATION_LABEL__: ...\n- Данные профиля: ...\n- Мотивация: ...\n- Ограничения: ...\n- __ACTOR_THOUGHTS_LABEL__: ...\n- Варианты стратегий:\n  1. <strategy>. Выгода: ... Риск: ...\n  2. <strategy>. Выгода: ... Риск: ...\n- Выбранная стратегия: ...\n- Почему альтернативы отвергнуты: ...\n- __ACTOR_ACTIONS_LABEL__: ...\n- Изменения состояния: <exact canonical surfaces, including the actor's own thought journal when this actor reacts or decides>",
  "npcSkillClaims": [],
  "timestamp": "<ISO 8601 UTC timestamp>"
}
```

For EVERY relevant NPC block, the current-location line is mandatory. If the actor is a player character or non-spatial afterlife locus, state that explicitly instead of deleting the line.

In an ordinary Mortal turn, request a system confirmation of first birth only through private `output/debug_logs.json.mortalBirthConfirmations`: closed {kind, ref} rows (max 16, unique), `vehicleOwnership` with the exact same-turn `vehicleRef` for an admitted player-owned vehicle in the scene or selected Active, or `storageAccess` with the exact same-turn `storageId` for a newly created accessible store at the current location. Omit the field when not needed. Keep free prose atmospheric; do not announce these mechanics in narrative or option text. The client verifies accepted birth, ownership/effective access and then writes the confirmation to the final player response and story. No new access, travel, or item transfer is implied. Preserve valid rows when repairing unrelated output; do not write them for Afterlife, later access changes or Mortal joint repair.

`output/interface_updates.json`:

```json
{
  "dialogueOptions": [
    {
      "text": "<player-facing option text>",
      "inputValue": "<optional exact submitted value when it must differ from visible text>",
      "category": "neutral"
    }
  ],
  "timestamp": "<ISO 8601 UTC timestamp>"
}
```

Canonical authoring rule: write each `dialogueOptions` entry as an object with at least player-facing `text`.
If the option needs a hidden machine marker or exact submitted command, keep `text` clean for the player and put the full value in optional `inputValue`.
Do not show control tags such as `[AFTERLIFE_SPIRITUAL_ACTION: ...]`, `[INK_FEATHER_ACTION: ...]`, or other `*_ACTION` / `*_CONTROL` markers in player-facing `text`.
The client may normalize a legacy string-only list into objects as a repair-prevention fallback,
but the GM must not rely on that fallback when authoring normal turns.

## Guardian bootstrap guard

Fresh New Game system Guardian seed is client-owned; freeform New Game Guardian seed is client-owned too.
If turn #1 in the Chaos Sea already has a materialized Guardian in `game_state/meta/guardians.json`
and no pending Guardian contract, narrate the first meeting and use `afterlifeChronicleUpdates[]` for
durable memory. The client also creates a matching starter mentor profile in
`game_state/meta/afterlife_entity_profiles.json` for the same Guardian actor; keep that profile as
authority and update it through documented profile surfaces when needed. System seeds carry
`sourcePreset`; freeform seeds carry `originType=freeform` and `freeformSourceDescription`. Do not
write `game_state/meta/guardians.json`, do not emit
`UpdateGuardians.create`, and do not include `game_state/meta/guardians.json` in
`Complete-BoeTurn -FilesModified @(...)` unless the current turn_request/player action has an explicit
Guardian mutation contract such as system attraction, player-founded Guardian, Guardian trade, Chaos
Sea travel, Guardian project, or Guardian gacha.

## Terminal rule

Never write terminal files manually. Use:

```powershell
Complete-BoeTurn -FilesModified @(
  'output/narrative_response.json',
  'output/debug_logs.json',
  'output/interface_updates.json'
)
```

Add every state/output file you changed. Do not include client-owned files:
`input/turn_request.json`, `pending_turn_snapshot*`, `validation_repair_request.json`,
`validation_diagnostic_failure_report.json`, `terminal_protocol_failure_request.json`,
`gm_bridge_status.json`, or `stories/*.jsonl`.
'@
    $turnOutputTemplate = $turnOutputTemplate.Replace("__ACTOR_LOCATION_LABEL__", $script:ActorLocationLabel).Replace("__ACTOR_SITUATION_LABEL__", $script:ActorSituationLabel).Replace("__ACTOR_THOUGHTS_LABEL__", $script:ActorThoughtsLabel).Replace("__ACTOR_ACTIONS_LABEL__", $script:ActorActionsLabel)
    $templates += Write-GmContextPackTemplate -RelativePath "Templates\TURN_OUTPUT_TEMPLATE.md" -Role "compact_turn_output_template" -Content $turnOutputTemplate
    $templates += Write-GmContextPackTemplate -RelativePath "Templates\OUTPUT_ARTIFACT_REPAIR_TEMPLATE.md" -Role "compact_output_artifact_repair_template" -Content @'
# Output-only accepted turn repair

Use this template only in validation repair mode when
`validation_repair_request.json.harnessRepairPackets[].kind` is
`accepted_turn_output_artifact_repair`, especially for
`accepted_turn_stale_player_facing_output_after_canonical_repair` or
`narrative_response_technical_repair_leak`.

## Required flow

1. Dot-source `game_state/control/gm_turn_helper.bootstrap.ps1`.
2. Read `game_state/control/validation_repair_request.json`.
3. Read the current canonical state only as needed to align player-facing prose/options with the already repaired state.
4. Treat `harnessRepairPackets[].targetFiles` as an exact allowlist. A file absent from targetFiles must not be rewritten.
5. Rewrite only listed output artifacts:
   - `output/narrative_response.json`
   - `output/interface_updates.json`
   - `output/debug_logs.json`
6. When `output/debug_logs.json` is absent from `targetFiles`, preserve its full Actor Brain and exact `Изменения состояния` journal/ledger surfaces unchanged.
7. Do not touch canonical game_state files unless the current repair request still lists canonical state errors.
8. If the same current request lists canonical errors, complete every listed canonical write before rewriting any dependent player-facing output. The client retains the original canonical target set across every later output-only retry. Output must be strictly newer than the latest actual write of every retained target; equal timestamps are stale. Repair-loop start/request time is not a freshness boundary, and an unobservable target write fails closed.
9. Finish with `Complete-BoeValidationRepair` as the last command.

## Narrative response must stay diegetic

`output/narrative_response.json.response` is player-facing prose. Never mention
JSON, validation, repair, canonical state, arrays, file paths, field names,
storage mechanics, or that a technical state write succeeded. Keep such details
only in `output/debug_logs.json` or repair evidence.

## Minimal shapes

`output/narrative_response.json`:

```json
{
  "response": "<fresh player-facing narrative for the same accepted turn>",
  "timestamp": "<ISO 8601 UTC timestamp>"
}
```

`output/interface_updates.json`:

```json
{
  "dialogueOptions": [
    {
      "text": "<clean visible option>",
      "inputValue": "<optional exact input>"
    }
  ],
  "timestamp": "<ISO 8601 UTC timestamp>"
}
```

`output/debug_logs.json` (only when it is listed in `targetFiles`):

Mortal no-claim skeleton: the `npcSkillClaims: []` below is an explicit declaration that this Mortal turn contains no NPC skill claims, not a repair default. For a turn with claims, retain the authored rows instead; never replace a missing or authored report with synthetic []. Every Mortal accepted turn requires this private array, not a public GameResponse field. Each row declares exact `actorKey` (`id:`/`name:`), `skillName`, `skillKind` (`active`/`passive`), `claimType` (`use`/`learning`/`mastery`), exact current-response `narrativeQuote`, and `resolution` (`stateDelta`/`noProgress`). Only `use` permits `noProgress`, with a nonempty `reason`. `stateDelta` requires the same exact owner/kind skill and a numeric mastery/progress change against validated pre-turn state or genuinely new creation; `learning` requires new creation. Missing or unreadable originals do not prove change. Do not mutate canonical state to satisfy the report. The report is not proof of prose completeness. Afterlife is unchanged: its existing debug contract does not require this Mortal array. During output-only repair preserve authored rows, repair only named invalid fields and keep quotes aligned with the current response; if debug is not a target, leave it untouched.

```json
{
  "gm_thoughts_markdown": "## NPC Scope\n- Mode: Scene-local | World-progression | Guardian-centric | Mixed\n- Relevant actors: <actors or нет>\n- Why relevant: <short reason>\n- Actors outside scope: <actors or нет>\n- Why outside scope: <short reason>\n\n## Actor Brain 2.0\n### <actor if any>\n- Текущая локация: ...\n- Ситуация: ...\n- Данные профиля: ...\n- Мотивация: ...\n- Ограничения: ...\n- Мысли: ...\n- Варианты стратегий:\n  1. <strategy>. Выгода: ... Риск: ...\n  2. <strategy>. Выгода: ... Риск: ...\n- Выбранная стратегия: ...\n- Почему альтернативы отвергнуты: ...\n- Действия: ...\n- Изменения состояния: ...",
  "npcSkillClaims": [],
  "timestamp": "<ISO 8601 UTC timestamp>"
}
```

## Rules

- This is output-only repair. Do not create a new turn, reroll dice, advance time, change rewards, or rewrite canonical state.
- Preserve the accepted player action and already repaired story meaning.
- If the old narrative/options contradict repaired canonical state, rewrite the text/options to match current canonical state.
- Preserve the original canonical target set named by the mixed repair even when a later request lists only output files. If any retained target is rewritten again, rewrite dependent output again after that latest write.
- If `output/debug_logs.json` is not listed in `targetFiles`, do not rewrite it.
- If `output/debug_logs.json` is listed, preserve its full Actor Brain blocks. Never shorten profile inputs, motivation, constraints, strategy alternatives with `Выгода:`/`Риск:`, chosen strategy, rejected alternatives, actions, or exact `Изменения состояния`.
- Preserve the exact memory surface already used: Mortal NPC `NPCJournals[].journalEntries[]`; Guardian `guardianThoughtJournalUpdates` or `UpdateGuardians.addMusings`; resident `residentThoughtJournalUpdates`; existing afterlife entity `ledger/progressionLedger`; existing Shining faction `shiningFactionChronicleUpdates`. Never replace one with generic `state unchanged` wording.
- If the accepted scope was genuinely actorless, preserve that actorless explanation and do not invent an actor.
- Keep player-facing `text` clean; put exact machine input in `inputValue` only when needed.
- Use actual paragraph breaks. Never place literal PowerShell newline tokens such as backtick+n or backtick+r+backtick+n in player-facing output; the helper/validator normalization is only a safety fallback.
- Do not write `ready/turn_complete.json` in validation repair mode.
- Do not search implementation source for output schema. This template and `validation_repair_request.json` are enough.

## Terminal rule

```powershell
Complete-BoeValidationRepair
```
'@
    $templates += Write-GmContextPackTemplate -RelativePath "Templates\AFTERLIFE_CHRONICLE_TEMPLATE.md" -Role "compact_afterlife_chronicle_template" -Content @'
# Compact Afterlife Chronicle Template

Use this on ordinary `Chaos Sea` / `Shining Abode` turns before deciding that no durable afterlife memory is needed.

## When to write `afterlifeChronicleUpdates[]`

Write an afterlife chronicle update when the turn includes any of these:

- first meeting with a Guardian, resident, Shining faction, playable memory, Source of Light scene, or Saref story scene;
- significant Guardian dialogue, resident dialogue, faction negotiation, or values/teaching answer that future scenes should remember;
- a new promise, debt, unresolved hook, warning, clue, oath, injury, mercy, betrayal, or political consequence;
- a discovered or materially changed Guardian Abode, Chaos Sea region, Shining district, memory scene, threat scene, or hidden story thread.

It is acceptable to skip a chronicle only for purely mechanical/status commands, repeated clarification with no new fact or hook, or a scene that intentionally leaves no future-facing memory. If you skip it, say why in `debug_logs.json`.

## Valid update fragment

Never write `afterlifeChronicleUpdates` into `output/narrative_response.json`.
That file is only for player-facing prose (`response`) and `timestamp`.
Write the chronicle update through the accepted afterlife update surface for
`game_state/meta/afterlife_chronicles.json`:

```json
{
  "afterlifeChronicleUpdates": [
    {
      "chronicleId": "chronicle_guardian_elyara_first_mercy",
      "scopeType": "guardian_scene",
      "scopeId": "guardian_system_elyara_001",
      "displayName": "Первая беседа с Элиарой",
      "lastEventsDescription": "Северная Искра узнала, что милость Элиары требует правды, согласия, последствий и памяти.",
      "persistentConsequences": [
        "Элиара будет оценивать будущие просьбы души через честность к собственной ране."
      ],
      "openThreads": [
        "Понять, какую рану Северная Искра готова назвать правдиво."
      ],
      "lastUpdatedTurn": 2
    }
  ]
}
```

## Field rules

- Use stable `chronicleId`; reuse it for the same region, Abode, Guardian scene, memory scene, Source of Light event, or Saref story thread.
- Valid `scopeType` values: `chaos_sea_region`, `shining_abode_district`, `guardian_abode`, `guardian_scene`, `resident_scene`, `faction_zone`, `memory_scene`, `source_of_light`, `saref_story`.
- `lastEventsDescription` is the current turn summary that future GM reasoning can read.
- `persistentConsequences[]` is an array of non-empty strings for durable facts/consequences.
- `openThreads[]` is an array of non-empty strings for unresolved hooks.
- Use Russian in-world terms: посмертие, Море Хаоса, Сияющая Обитель, смертный мир. Do not expose internal English labels such as `afterlife`, `ChaosSea`, `ShiningAbode`, `MortalWorld`, or `Mortal World` in visible chronicle prose.
- Never include `eventDescriptions[]` inside `afterlifeChronicleUpdates[]`; that archive is read-only.
- Do not use Mortal `worldEventsLog`, `currentLocationData`, `worldMapUpdates`, NPC journals, faction chronicles, or lore files as substitutes for afterlife memory.
- Include `game_state/meta/afterlife_chronicles.json` in `Complete-BoeTurn -FilesModified @(...)` when you write chronicle updates.
'@
    $templates += Write-GmContextPackTemplate -RelativePath "Templates\VALIDATION_REPAIR_TEMPLATE.md" -Role "compact_validation_repair_template" -Content @'
# Compact Validation Repair Template

Use this before opening large examples for repair mode.

## Required flow

1. Dot-source `game_state/control/gm_turn_helper.bootstrap.ps1`.
2. Read `game_state/control/validation_repair_request.json`.
3. Prefer `harnessRepairPackets[]`; they are the executable repair plan.
4. If `fullTurnResubmissionRequired=false`, patch only already written GM-owned files named by errors or packets.
5. If `fullTurnResubmissionRequired=true`, the client has restored the validated baseline: regenerate the same complete coherent response for this turn. `requiredResubmissionPaths` is the exact replay list of changed GM-authored command/output surfaces; rewrite every listed path and preserve every `resubmissionObligations[]` actor/route.
6. Never add or write client-owned preparation/publication roots. They are absent from `requiredResubmissionPaths` and the client restores or republishes them itself: `game_state/core/system_mods.json`, `game_state/control/progression_schedule.json`, the resource definitions/state/history/owner-authority quartet, `game_state/control/pending_effect_resolutions.json`, and `game_state/effects/effect_identity_index.json`.
7. `effect_materialization_repair` and `resource_semantic_omission_repair` are full-turn repairs, not in-place leaf patches.
8. Do not create a new turn and do not write `ready/turn_complete.json`.
9. Finish with `Complete-BoeValidationRepair` as the last command.

## Repair packet discipline

- For NPC progression errors, use `MORTAL_NPC_UPDATE_TEMPLATE.md`: preserve the validated baseline profile/tuple, correct only the current permitted `NPCCoreChanges.progression` delta/result fields, and use exact `>=` level boundaries. Never repair missing authority by guessing a formula, changing the baseline, or supplying a profile inside the XP progression package. Missing or malformed standard/table consequences are missing profile authority, not a repair invitation to add defaults. Numeric validation alone is not authorization to publish other consequences.

- For `npc_progression_skill_award_count`, `npc_progression_skill_award_invalid`, or `npc_progression_skill_award_unfulfilled`, repair the indexed `skillAwards` row and its matching same-owner sidecar command together, within the packet's permitted paths. For `npc_progression_characteristic_delta`, correct absolute `characteristicValues` against the existing current-world policy. Never delete a required award, switch owner, weaken cadence, rewrite authenticated originals, or invent profile/world-policy authority to make the error disappear. Missing/malformed authority is a blocker, not a default. Follow full-turn resubmission when required; see `Examples/E_CLI_Mortal_Npc_Progression_Consequences.txt`.
- For explicit `progressionProfileChange` errors, preserve the original level and stored XP; `npc_profile_change_assets_changed` is not permission to convert XP. Correct only the intended profile and its exact authored threshold within permitted paths. Installation requires true absence, replacement a valid original profile/tuple, and both require exact current `source`. There is no implicit advancement or discard; never rewrite originals or remove a malformed present profile to simulate absence. Never convert a failed XP command into a profile change to evade authority/consequences. See `Examples/E_CLI_Mortal_Npc_Profile_Change.txt`.
- Progression `skillAwards` does not replace #1533 `npcSkillClaims`. Preserve authored private report rows and repair only permitted indexed claims/quotes; never synthesize an empty report to evade a mechanical consequence.

- Keep `sessionId`, `requestId`, and `turnNumber` from the current repair request.
- If diagnostic-only sentinel metadata is present, restore the missing authority first.
- If `harnessRepairPackets[]` contains `exactFieldCorrections[]`, apply those path -> expected replacements first, then recompute only dependent fields named by the same packet. Do not infer different values from prose when exact corrections are present.
- If `harnessRepairPackets[]` names exact fields, fix those fields instead of searching source code.
- Mortal vehicle birth requires capacity (nonnegative integer direct cargo stacks), volume (finite nonnegative dm3 cargo capacity), owner, controller, authorizedUsers and hasFullAccess. owner is null for unowned or {ownerType: Player|Shared|Faction, ownerId, ownerName}; controller is null for uncontrolled or {actorType: player|npc, actorId}. Player identities must be exactly player_current, never an invented GUID. authorizedUsers is null or unique {playerId, playerName} rows; unknown players are unsupported. hasFullAccess is an explicit boolean declaration, not permission to bypass accepted ownership/access checks. These fields do not replace health resourceMaterialization, source evidence or item authority.
- vehicles.json.birthReceipts is client-owned immutable creation evidence. Preserve the exact accepted array, including receipts for removed vehicles; never author, inject, delete, reseal or rewrite it. The client appends one complete resolved birthState and source-turn/health initialization receipt atomically with an accepted birth. Later legitimate vehicle, cargo or access changes do not rewrite historical birth facts.
- Mortal active selection: activeVehicleId is client-owned; preserve it unchanged. activeVehicleChange accepts one exact permanent vehicleId or same-turn vehicleRef, never a case/whitespace alias. It does not implicitly activate or park a vehicle: update availability/currentLocationId coherently. Exactly one final Active vehicle must match the selection; null requires no Active vehicle. The selected vehicle must have explicit hasFullAccess=true; false, missing or malformed access cannot be bypassed by ownership. Restricted vehicles may remain Parked but are not targets for vehicle_move. Removing the selected vehicle clears selection unless an explicit surviving replacement is selected. The client resolves and consumes the command atomically with vehicle and health state.
- If an inventory item `durability` field is named, write a percentage string such as `100%`; never write a bare number such as `100`.
- If an inventory item `journalEntries[]` field is named, write an array of non-empty strings, not objects; each entry is one player-facing note string without technical turn anchors such as `#[3].`.
- If `game_state/npcs/npc_journals.json` or `NPCJournals[].journalEntries[]` is named, write `journalEntries[]` as objects with non-empty `description`; optional object fields are `timestamp`, `event`, `emotionalImpact`, and `relationshipChange`. Do not use the inventory item string-array shape for NPC journals.
- If `harnessRepairPackets[].kind` is `actor_reasoning_subpoint_repair`, use its `debugLogTemplate` and complete every listed Actor Brain field. Every numbered strategy needs explicit `Выгода:` and `Риск:`; name the chosen strategy, rejected alternatives, and exact state changes.
- If `harnessRepairPackets[].kind` is `actor_memory_persistence_repair`, persist one new current-turn actor-owned memory delta only to the listed state surface. Guardians/NPCs/residents use first-person journal entries; direct repair of `game_state/meta/guardian_thought_journal.json` writes its canonical top-level `entries[]` root, never `schemaVersion` or a `guardianThoughtJournalUpdates`-only root. Existing afterlife profiles append actor-owned `ledger`/`progressionLedger` even when `gmThoughtsSummary` changes; existing Shining factions append `shiningFactionChronicleUpdates`, never a `shiningFactionStrategicMemoryUpdates` rewrite alone. In packet-listed `output/debug_logs.json`, update only the same actor's `Изменения состояния:` line to name the journal command/surface actually used. This internal memory-only repair does not invalidate or rewrite narrative/interface output. Do not rewrite old entries or unrelated canonical state.
- If a wrong-realm auto-rollback report exists, treat it as diagnostic evidence, not permission to rewrite mortal files from afterlife.
- If `harnessRepairPackets[].kind` is `accepted_turn_output_artifact_repair`, use `OUTPUT_ARTIFACT_REPAIR_TEMPLATE.md`. Possible targets are `output/narrative_response.json`, `output/interface_updates.json`, and `output/debug_logs.json`, but `targetFiles` is the exact allowlist: repair only listed artifacts for the same turn. If `output/debug_logs.json` is absent, preserve it unchanged; if listed, preserve its complete Actor Brain blocks and exact journal/ledger surfaces. Do not create a new turn and do not touch canonical game_state files unless canonical errors remain listed in the current request.
- In any repair request that lists both canonical and player-facing targets, finish all canonical writes first, then rewrite dependent player-facing output. The client retains the original canonical target set through later output-only retries. Output must be strictly newer than every retained target's latest actual write; equal timestamps are stale. Request creation and repair-loop start are not freshness boundaries, and an unobservable target write fails closed.
- If validation reports `narrative_response_technical_repair_leak`, rewrite `output/narrative_response.json.response` as diegetic in-world prose only. Do not mention JSON, validation, repair, canonical state, arrays, file paths, field names, storage shape, or that a technical state write succeeded.
- If validation reports `narrative_response_unknown_field`, remove the unsupported field from `output/narrative_response.json`; keep only `response` and `timestamp`. If the field is `afterlifeChronicleUpdates`, move/keep that data only on the afterlife chronicle surface described by `AFTERLIFE_CHRONICLE_TEMPLATE.md` and `game_state/meta/afterlife_chronicles.json`.
- If `harnessRepairPackets[].kind` is `mortal_skill_progression_shape_repair`, repair the listed Mortal player skill files in place. `activeSkillChanges`, `passiveSkillChanges`, `removeActiveSkills`, `removePassiveSkills`, and `skillMasteryChanges` are always arrays, even for one changed skill. Read `game_state/control/pending_training_showcase_requests.json` for paid lesson `targetKind` authority and do not charge money/XP/currency again.
- If `harnessRepairPackets[].kind` is `afterlife_chronicle_string_array_repair`, repair the listed `persistentConsequences[]` / `openThreads[]` fields into arrays of non-empty strings; do not add `eventDescriptions[]`, do not substitute Mortal memory files, and do not create a new turn.
- If `harnessRepairPackets[].kind` is `afterlife_spiritual_conflict_action_cost_repair`, repair only the listed `actionCostAudit` operands in the already written spiritual conflict file. Never author `actionEconomy`, `resourceOwnerBindings`, `game_state/resources/resource_state.json`, or `game_state/resources/resource_history.json`; do not create a new exchange, reroll dice, or edit pending snapshots. The client recomputes the resource transition.
- If `harnessRepairPackets[].kind` is `afterlife_spiritual_conflict_reward_repair`, repair only the listed `rewardAudit` / currency reward fields in `game_state/meta/afterlife_spiritual_conflict_state.json`. Currency rewards require a contested player victory with `diceAudit.outcomeBand = player_success|decisive_player_success`; for negotiated, training-only, withdrawn, failed, or non-contested outcomes, remove `rewardAudit` and matching currency deltas while preserving valid learning/chronicle consequences.
- If `harnessRepairPackets[].kind` is `afterlife_entity_profile_scaffold_repair`, repair `game_state/meta/afterlife_entity_profiles.json` in place. Keep `goals` as an object with goal fields and `updatedAtTurn`, add/repair `progressionStrategy`, keep `ledger` as an array, and complete `profileCommands.specialArtLearningReceipts[]` with required teacher/player fields and `initialTier` absent or `0`. For `afterlife_relevant_actor_missing_canonical_memory_owner`, materialize a complete profile only for a genuine actor; otherwise remove the invented/non-actor label from relevant actors and its standalone Actor Brain block.
- If `harnessRepairPackets[].kind` is `guardian_pending_creation_materialization_repair`, repair `game_state/meta/guardians.json` in place from `pendingGuardianCreation`. For a New Game freeform startup request, write `UpdateGuardians.create` as the `UpdateGuardians[]` JSON array: `"UpdateGuardians": [{ "command": "create", "data": <full canonical Guardian> }]`; the required marker is `command=create data=<full canonical Guardian>`, and that create command is the authority. Start from `harnessRepairPackets[].canonicalCreateSkeleton` and `harnessRepairPackets[].allowedEnums` before improvising missing lore text. Then make `guardians[]`, matching `activeGuardian`, and `chaosSeaNavigation.currentAbodeId` mirror that create result and remove `pendingGuardianCreation`. Do not repair only materialized mirrors, do not keep `pendingGuardianCreation` as a pending-only fallback, do not delete it by itself, and do not leave the Guardian only in prose.
- If `harnessRepairPackets[].kind` is `guardian_trade_inventory_resolution_repair`, repair `game_state/meta/guardians.json` in place. Prefer the GM helper `Complete-BoeGuardianTradeInventoryRequest -RequestId '<requestId>' -Items <items>` after dot-sourcing `game_state/control/gm_turn_helper.bootstrap.ps1`; it computes canonical Guardian trade tiers/prices, writes `guardian.tradeInventory`, syncs `activeGuardian`, and adds `UpdateGuardianTradeInventoryReceipts`. If you must repair manually, read `game_state/control/pending_guardian_trade_request.json` as read-only authority, keep it unchanged, patch the matching `guardian.tradeInventory` to the request `returnCycleId`, reputation tier, bonus signature, and slot count, then add a matching ready receipt through `UpdateGuardianTradeInventoryReceipts` or `guardians[].tradeInventoryReceipts[]`. Do not create a new turn, do not rewrite the pending request, and do not leave Guardian trade stock only in prose.

## Terminal rule

```powershell
Complete-BoeValidationRepair
```
'@
    $templates += Write-GmContextPackTemplate -RelativePath "Templates\PROGRESSION_REPORT_TEMPLATE.json" -Role "compact_progression_report_template" -Content @'
{
  "progressionProcessingReport": {
    "sessionId": "<copy exact input/turn_request.json.sessionId>",
    "requestId": "<copy exact input/turn_request.json.requestId>",
    "turnNumber": 0,
    "worldCyclesProcessed": 0,
    "factionCyclesProcessed": 0,
    "chaosSeaCyclesProcessed": 0,
    "guardianProjectCyclesProcessed": 0,
    "residentAgencyCyclesProcessed": 0,
    "shiningAbodeCyclesProcessed": 0,
    "shiningFactionCyclesProcessed": 0,
    "shiningTradeCyclesProcessed": 0,
    "newLastWorldSimulationTimeInMinutes": 0,
    "newLastFactionSimulationTimeInMinutes": 0,
    "newLastChaosSeaSimulationOrdinal": 0,
    "newLastGuardianProjectCycleOrdinal": 0,
    "newLastResidentAgencyCycleOrdinal": 0,
    "newLastShiningAbodeCycleOrdinal": 0,
    "newLastShiningFactionCycleOrdinal": 0,
    "newLastShiningTradeCycleOrdinal": 0,
    "afterlifeCatchupProcessed": false,
    "afterlifeCatchupSummaryEventsProcessed": 0
  }
}
'@
    $actorReasoningTemplate = @'
# Compact Actor Reasoning Template

Use this before opening large examples when `gm_thoughts_markdown` or structured actor coverage is needed.
Use only validator-supported scope modes: `Scene-local`, `World-progression`, `Guardian-centric`, or `Mixed`.
Do not invent any other scope mode.

## Output shape

```markdown
## NPC Scope
- Mode: Scene-local | World-progression | Guardian-centric | Mixed
- Files changed: output/narrative_response.json, ...
- Relevant actors: <comma-separated actors, or none>
- Why relevant: <why these actors matter for this turn>
- Actors outside scope: <actors deliberately excluded, or none>
- Why outside scope: <why excluded actors do not matter>

## Reasoning
### <exact actor display name from state or packet>
- __ACTOR_LOCATION_LABEL__: where this actor is now and whether they stay there or relocate this turn.
- __ACTOR_SITUATION_LABEL__: what situation/current position makes this actor relevant.
- Данные профиля: which profile traits, relationships, memories, role, domain, and current state affect this choice.
- Мотивация: what this actor wants now and why.
- Ограничения: what this actor cannot know, cannot do, or refuses to do.
- __ACTOR_THOUGHTS_LABEL__: what the actor wants, fears, evaluates, or decides internally.
- Варианты стратегий:
  1. <distinct strategy>. Выгода: <benefit>. Риск: <risk>.
  2. <distinct strategy>. Выгода: <benefit>. Риск: <risk>.
- Выбранная стратегия: <final behavior>.
- Почему альтернативы отвергнуты: <why the other options lose in this context>.
- __ACTOR_ACTIONS_LABEL__: what changed, what the actor did, or why no state change was needed.
- Изменения состояния: exact canonical surfaces changed; when the actor reacts or decides, include their own thought journal.

### <next exact actor display name>
- __ACTOR_LOCATION_LABEL__: ...
- __ACTOR_SITUATION_LABEL__: ...
- Данные профиля: ...
- Мотивация: ...
- Ограничения: ...
- __ACTOR_THOUGHTS_LABEL__: ...
- Варианты стратегий:
  1. ... Выгода: ... Риск: ...
  2. ... Выгода: ... Риск: ...
- Выбранная стратегия: ...
- Почему альтернативы отвергнуты: ...
- __ACTOR_ACTIONS_LABEL__: ...
- Изменения состояния: ...
```

For EVERY relevant NPC block, the current-location line is mandatory. If the actor is a player character or non-spatial afterlife locus, state that explicitly instead of deleting the line.

For every relevant non-player actor that receives the player action, reacts, speaks, fights, negotiates, or otherwise chooses behavior, use the full block above. First materialization of an NPC, resident, afterlife entity, political actor, or faction is also a relevant actor touch and cannot stay outside scope. Persist the resulting subjective reaction in the actor's own canonical thought journal in the same turn. If routing metadata provides `npcId`, `residentId`, `guardianId`, `actorId`, or `factionId`, bind the journal delta to that exact stable actor id even when another actor shares the display name. For a Guardian, prefer `guardianThoughtJournalUpdates` / `guardian_thought_journal.json`; `UpdateGuardians.addMusings` / `guardians[].musings` remains a valid alternative, but never duplicate the same reaction across both. Mortal NPCs use `NPCJournals[].journalEntries[]`; residents use `residentThoughtJournalUpdates`.

Use exact actor names from state/validation packets. Keep punctuation stable; do not add punctuation that is not present in the canonical actor name.
Direct-speaking or directly addressed Mortal actors must not be excluded only because their personal name is unknown; if they are visible, acting, clue-giving, or receiving a player action, treat them as role-identifiable NPC candidates and use `MORTAL_NPC_UPDATE_TEMPLATE.md`.
'@
    $actorReasoningTemplate = $actorReasoningTemplate.Replace("__ACTOR_LOCATION_LABEL__", $script:ActorLocationLabel).Replace("__ACTOR_SITUATION_LABEL__", $script:ActorSituationLabel).Replace("__ACTOR_THOUGHTS_LABEL__", $script:ActorThoughtsLabel).Replace("__ACTOR_ACTIONS_LABEL__", $script:ActorActionsLabel)
    $templates += Write-GmContextPackTemplate -RelativePath "Templates\ACTOR_REASONING_TEMPLATE.md" -Role "compact_actor_reasoning_template" -Content $actorReasoningTemplate
    $templates += Write-GmContextPackTemplate -RelativePath "Templates\MORTAL_LIVING_WORLD_TEMPLATE.md" -Role "compact_mortal_living_world_template" -Content @'
Mortal living-world assessment v1 (Mortal World only)
For ordinary assessed Mortal turns, a cycle already due or newly due requires a complete private
`game_state/control/mortal_living_world_report.json`, even if request-time
mustEvaluate flags were false. Use the existing world/faction cycle configuration
and the entire unprocessed original-to-result window, not a new arbitrary threshold.
Copy exact current sessionId/requestId and request turnNumber into report `turn`.
The closed report has schemaVersion:1, sessionId, requestId, turn, fromMinute,
toMinute, resolution, audit, events. Audit contains each scope npcs, factions,
locations, projects, world exactly once, with a nonempty bounded reason.
`noSignificantChange` requires events:[]; it does not forbid unrelated ordinary
player-driven changes and does not require invented actors, projects or events.
For autonomous `changes`, declare exact eventId/window, actors, targets, cause,
effects, consequences and knowledge. Typed references use kind/id and ownerId
for composite identities. Effects must match actual original and settled canonical
semantic values; pending commands, filesModified, prose or news alone are not proof.
Existing domain owners/reducers remain authoritative; the report is no mutation API.
Semantic effect reference contract (exact case; no field aliases):
References are closed objects {"kind":"...","id":"..."}; only factionProject
and threat additionally REQUIRE ownerId. Do not add ownerId to other kinds.
The id column below names the canonical identity value, not an extra JSON key.

| kind | id and composite owner | allowed effect field |
| --- | --- | --- |
| npc | NPCId | currentLocationId, level, experience, characteristics, factionAffiliations |
| npcActivity | NPCId | currentActivity, completedActivities |
| faction | factionId | currentAgenda, principles, level, experience, powerProfile, governance, leadership, relations |
| factionProject | projectId; ownerId=factionId | activeState, finalState, resourcesSpent, timeSpentMinutes, currentStep, completionTurn |
| location | locationId | factionControl, actorBindings, locationStorages, activeThreats, customStates |
| locationLink | linkId | access |
| threat | threatId; ownerId=locationId | intensity, longTermGoal, currentActivity |
| worldFlag | flagId | value |

npc.currentActivity is invalid: use target {"kind":"npcActivity","id":"<exact NPCId>"}
in BOTH event targets and the effect target, even though activity is stored in
npc_core.json alongside the NPC. Actor references may still use kind npc.
System references {"kind":"system","id":"worldCycle"} or factionCycle are
allowed only in actors and cause.references, never targets or effect targets.
For an update, before/after are {"present":true,"value":<complete field value>}
when present, or {"present":false} when absent; do not submit only changed subfields.
Actual original and accepted semantic values must differ. Activity labels alone,
cosmetic edits and array reordering are not progress. Preserve unrelated fields.
See mortal_living_world_npc_activity_update_v1 in Examples/E_CLI_Mortal_Living_World.txt
for a complete source-local NPC activity update, not a full NPC creation packet.

Examples illustrate possible in-world outcomes; they are not a checklist of
events to manufacture. Simulate NPC goals, location threats and faction projects
as the world warrants. When an action really changes an object, use its existing
state command and report that consequence. A chronicle entry alone cannot move
an NPC, change a location or put an item in somebody's inventory. A genuinely
quiet interval can stay quiet.

For a newly materialized root item acquired by an existing NPC during an ordinary
assessed turn, use the dedicated NPCInventoryAdds command. In the report target
that exact NPC, use operation "acquire" and field "inventory", with before
{"present":false} and after {"present":true,"value":"<exact creationRef>"}.
The reference names only that new item; it does not describe the whole inventory.
Do not guess a permanent item ID, resend the NPC row, or use this effect for
existing-item transfer, containers, or equipment changes.

Owner-route boundaries:
Diagnosis supports noSignificantChange only, against the actual planned diagnosis
duration. Autonomous changes need an ordinary assessed turn; do not relabel real
changes as no-change to bypass refusal. The client composes history and report
consumption before sealing; the GM supplies neither a receipt nor history.
Joint continuation uses its client-owned common contribution, never a post-seal
sidecar. Preserve frozen accepted input and do not recreate a consumed report.
Local QTE cannot consume a living-world report or introduce an additional
world/faction cycle. Resolve that work through an ordinary assessed turn instead.
Existing cycle backlog alone does not forbid a short local action crossing no
additional cycle. Preserve original scene/history; do not clear backlog, fake
clocks or remove authority to bypass refusal.
These worked examples qualify updates-only detached source-local ordinary DATA,
not full feature acceptance, creation/removal, QTE or treatment integration.
`game_state/world/mortal_living_world_history.json` is private client-owned history:
do not write it or list it in Complete-BoeTurn -FilesModified. Never forge receipts,
rewrite accepted history, or reuse a previous request's report. Correct only the
reported offending package while preserving unrelated valid input.
For selective historical context in the maintained GM relay, use its active
`gm-page` read-only command rather than opening the full history file:
`relay_worker.py gm-page <active-GM-request-directory> <command.json>`.
Start with {"command":"catalog"}; open by exact record ordinal or by exact
turn/sessionId/requestId using section "original.history". Continue with
{"command":"next","cursor":"<returned token>"}. A large record is delivered as
readable fragment.text with ordinal, offset, byteCount, index, count, totalBytes
and exact digests. Follow next through all fragments in order, concatenate their
exact UTF-8 text with no added delimiters; do not treat a partial record as
complete. These are original snapshot
records only; the current report is separate. If a source or page is refused,
do not invent history. A new turn or repair needs a new catalogue/cursor.
No history-reading command changes game state or issues a GM response.
Keep private causes, undiscovered identities and provenance out of public news.
Hidden events have no newsReferences. Known events reference actual safe public
worldEventsLog rows with eventId, title, description, visibility:"public" and only
an optional uniquely discovered/visited locationId; no audit/effects/private fields.
Read Examples/E_CLI_Mortal_Living_World.txt for complete autonomous and no-change
worked DATA. The client verifies declared consistency, not the causal truth of
prose or an exhaustive forecast of every possible event.
'@
    $templates += Write-GmContextPackTemplate -RelativePath "Templates\MORTAL_NPC_UPDATE_TEMPLATE.md" -Role "compact_mortal_npc_update_template" -Content @'
# Compact Mortal World NPC Update Template

Use this before creating or repairing Mortal World NPCs in `game_state/npcs/npc_core.json`.

## When to use

- A Mortal World turn introduces a named NPC who is present, speaks, gives a clue, changes state, or changes relationship.
- Role-identifiable visible, speaking, acting, clue-giving, or directly addressed scene actors are NPC candidates even when their personal name is unknown. Use a stable role-based visible name such as `Агент дома Виренто`, then update/rename later when the player learns the real name.
- Validation reports `mortal_relevant_actor_missing_persistence`, `npc_full_object_missing_required_fields`, `npc_attitude_relationship_tier_mismatch`, `npc_invalid_cultural_stance`, `npc_same_turn_initial_location_requires_null_current_location`, `npc_journal_unknown_npc_reference`, `missing_actor_current_location`, or object/nullability errors under `game_state/npcs/npc_core.json`.

## Actor Materialization v1

- New NPC resource initialization is mandatory and separate from the Actor Materialization envelope: declare one closed `resourceMaterialization.resources` array containing exact `resourceKey` and positive numeric `maximum` values. The example health maximum 100 is illustrative: choose the actual maximum justified by the current world and actor, not a universal default. Poise is not universal; include it only when the current resource contract supports and requires it.
- The client initializes the resource ledger and removes this one-time creation envelope. Existing NPCs must not resend resourceMaterialization. Do not author current values or resource receipts; use the registered resource commands for later changes.
- Every genuinely new significant NPC must carry one immutable `materialization` envelope in its full `NPCsInScene`/`UpdateNPCs` object.
- Bind it to the exact `actorType:actorId` pair. Mortal NPCs use `actorType: mortal_npc`; a same-turn new NPC uses the same stable `initialId` as `materialization.actorId`.
- Never infer skills, inventory, teaching, trade, combat capability, or identity from a display name, prose, occupation, or setting genre. Names, archetype prose, item types, and genre keywords never grant mechanics. Materialize only structured facts justified by the current world and scene.
- `capabilities` must agree with the full NPC object. Every required entry under `sections` is either `populated` or `empty_by_design`; `empty_by_design` requires a concise in-world reason and keeps the governed real canonical empty field physically present in its exact empty array/object/null shape.
- First materialization requires 3-5 `personalityTraits`; each trait includes `value` as a JSON integer from 1 through 10.
- A new Mortal `UpdateNPCs` actor requires exactly one non-empty location authority: a known canonical `currentLocationId` with null `initialLocationId`, or a valid same-turn `initialLocationId` with null `currentLocationId`. Never omit both or populate both.
- For an already materialized existing NPC, preserve the original envelope byte-for-byte. Apply later changes through a dedicated delta/command surface or bounded `NPCCoreChanges`; do not resend or regenerate `materialization`.
- For a legacy promotion, add the first complete envelope and change only the role fields that establish the newly gained capability: `teacherProfile` for teaching, `tradeState` for trade, `activeSkills`/`passiveSkills` for combat, or `plans`/`currentActivity`/`completedActivities` for first Actor Brain scope. Preserve every unrelated pre-turn field. Include schema-required `inventory` only when it is semantically identical to the validated pre-turn inventory snapshot. Inventory additions, changes, and removals remain dedicated-command-only.
- Never emit two current Mortal actor records under the same effective same-turn identity. `tradeInventory` and `trainingShowcase` are not legacy-promotion fields: change stock only for the exact pending NPC trade request plus matching ready receipt, and change a showcase only for the exact pending `mortal_teacher_showcase` request. Prefer the GM helper; a manual training fallback is a narrow `UpdateNPCs` patch containing only exact identity/display fields and the request-bound `trainingShowcase`.

## Ordinary existing core changes

- `NPCCoreChanges` is a Mortal-only non-carrier command mapped to `game_state/npcs/npc_core.json`. It targets one exact existing permanent `NPCId`; never target by name or `initialId`.
- Every entry needs a non-empty in-world/mechanical `reason` and at least one non-empty mutation group. Result values are absolute, not expressions or prose math; `experienceDelta` is the explicit signed XP input.
- Every progression package includes closed `source: {sessionId, requestId, turnNumber}` copied exactly from the current turn request (positive integer turnNumber). Only its authenticated Mortal World context may publish it. Never emit snapshot tokens/hashes; those remain client-owned.
- Read the existing validated actor's explicit `progressionProfile` (`schemaVersion: 1`, `mode: standard | table | none`); never infer a formula from role, class, prose or the player's XP. Every progression command includes signed Int32 `experienceDelta` and the complete absolute `level`, `experience`, `experienceForNextLevel` result. XP is within-level: advance at `>=`, including every recursive boundary. The baseline profile is not installed or replaced by this command. Standard/table require explicit `consequences: {skills: {levelsPerAward: 2, allowedAwards: [newSkill, masteryIncrease]}, characteristics: {mode: currentWorld}}`; none has no consequences object. A declaration does not bypass dedicated skill/characteristic consequence validation.
- `standard` explicitly selects floor(100 * L^2.5), evaluated exactly; `table.thresholds[L-1]` is the positive cost to leave level L. A table ends at level thresholds.length + 1; optional `maxLevel` can shorten it. Every cap requires `capOverflow: discard` and ends with XP/threshold both 0. Uncapped standard forbids capOverflow. `none` accepts only schemaVersion/mode, preserves nonnegative level and requires XP/threshold/delta all 0. Loss requires `allowExperienceLoss: true`, cannot underflow current-level XP or delevel; Int32 overflow is rejected before cap discard.
- Explicit `progressionProfileChange` is a separate closed package `{source, operation, profile, level, experience, experienceForNextLevel}` in a row containing only `NPCId`, `reason`, and that package. Use `operation: install` only for true absence of the original profile (null/malformed/confusable present fields are not absence); `operation: replace` requires a valid original profile and tuple. Both preserve level and stored XP, require exact current `source`, and require the authored threshold derived from the new explicit profile at the unchanged level. There is no simultaneous XP/progression or other mutation group in that row, no implicit advancement or discard, and no level-up award. If stored XP does not fit the new threshold/cap/none tuple, reject rather than convert or erase it. Do not repair an XP failure by inventing a profile change. See `Examples/E_CLI_Mortal_Npc_Profile_Change.txt`.
- Governed skill awards: `progression.skillAwards` is an array of closed rows `{kind: active | passive, skillName, skillId?: exact stable id, award: newSkill | masteryIncrease}`. Require exactly `floor(levelsGained / 2)` awards for this transition, not even-level crossings. Match the exact existing NPC owner, kind, name and optional id. Fulfill `newSkill` through `NPCActiveSkillChanges`/`NPCPassiveSkillChanges`, or `masteryIncrease` through `NPCSkillMasteryChanges`/`NPCPassiveSkillMasteryChanges`, in `game_state/npcs/npc_skills.json`; a declaration alone never grants a skill. One new skill counts once; repeated mastery claims require that many actual mastery levels gained. Omit unused awards when no award is required. Never replace canonical skill arrays directly.
- Current-world characteristics: read the existing `lore/current_world/world_setting.json` optional `npcProgression` object, closed as `{schemaVersion: 1, characteristics: ...}`. Supported characteristic shapes are `{mode: none}`, `{mode: fixedIncrements, perLevel: {setting_defined_characteristic_key: 1}}`, or `{mode: allocatedPoints, pointsPerLevel: 1, allowedKeys: [setting_defined_characteristic_key]}`. Positive Int32 increments/budgets and exact keys from `game_state/misc/characteristics.json` are required; do not assume universal stats. Missing file/subtree means no characteristic growth; malformed present policy blocks progression. With progression, `characteristicValues` contains absolute final values: fixed increments multiply each declared increment by levels gained; allocated points require the exact total budget times levels gained, nonnegative gains on allowed keys and no other changes. Preserve unchanged characteristics under `none`; never invent or change policy merely to satisfy a failed turn.
- `skillAwards` is mechanical command data, separate from #1533 private `npcSkillClaims` in `output/debug_logs.json`. Neither replaces the other. Keep existing report/quote/owner requirements; neither report nor prose authorizes a canonical change. See `Examples/E_CLI_Mortal_Npc_Progression_Consequences.txt` for independent new-skill/fixed-policy and mastery/allocated-policy examples. This bounded contour does not authorize extra combat, trade, journal, item or location changes.
- Missing/malformed baseline authority is not repaired by inventing a profile or editing the original tuple. These numeric checks do not replace dedicated skill, characteristic, combat, trade or journal ownership; see `Examples/E_CLI_Mortal_Npc_Progression.txt`.
- Include only groups that actually change. Omit every unused optional group; never emit an empty object or array as a placeholder.
- Allowed groups are exactly `profile`, `location`, `progression`, `progressionProfileChange`, `characteristicValues`, `factionAffiliationsToUpsert`, `fateCardsToAdd`, and `fateCardIdsToRemove`. Unknown members and protected identity/name/materialization/inventory/equipment/skill/relationship/journal/goal/quest/activity/mask/custom-state/teacher/trade fields are forbidden.
- `characteristicValues` may use only keys already owned by the actor or explicit current-world characteristic authority. Carrying and progression formulas also come only from explicit current-world authority; keep setting-owned nullable results null when no authority exists.
- Unlock cards through `NPCFateCardUnlocks`. Add only complete new initially locked cards and remove only validated pre-turn locked/unrealized cards through `NPCCoreChanges`.

```json
{
  "NPCCoreChanges": [
    {
      "NPCId": "exact_existing_permanent_npc_id",
      "reason": "non-empty in-world and mechanical justification",
      "profile": {
        "worldview": "absolute replacement from the current story"
      }
    }
  ]
}
```

## Scene NPC location rules

- Put scene-local present NPCs in `NPCsInScene`.
- NPCsInScene is only for actors physically present in currentLocationData. Voices behind a door, guards in a nearby corridor, people near nearbyExitLocationId, route pressure, and exit pressure are not scene NPCs for the current room; keep them in narrative, current location memory, quest/faction/location memory, or Actors outside scope. A genuinely new durable off-screen actor may use a complete `UpdateNPCs` object at its own location; an existing actor moves only through `NPCCoreChanges.location`.
- If `currentLocationData.locationId` is a known permanent id, set `currentLocationId` to that id and set `initialLocationId` to `null`.
- If the current scene is a same-turn new location (`currentLocationData.locationId = null` with `currentLocationData.initialId`), set `initialLocationId` to that exact initial id and set `currentLocationId` to `null`.
- Keep `currentLocationName` as the visible current location name in a genuinely new full NPC. An existing NPC move uses only the paired IDs in `NPCCoreChanges.location`; the client derives the canonical destination name and updates `currentLocationName` together with the resolved ID. Do not author a duplicate name in the closed location command.
- For a genuinely new NPC, use `NPCId: null` plus non-empty `initialId`; do not invent a permanent NPCId before the client materializes it.
- Identity continuity is strict: same-turn initialId must not collide with a validated pre-turn permanent NPCId. Restore that actor's permanent NPCId instead of disguising it as a new actor.
- `inventory` inside the full NPC object is allowed for a genuinely new NPC's initial carried inventory. The only existing-identity exception is the unchanged snapshot required for a legacy promotion; every mutation uses `NPCInventoryAdds`, `NPCInventoryUpdates`, or `NPCInventoryRemovals`.
- Use canonical `culturalStance`: `Conformist`, `Pragmatist`, or `Dissident`.
- Keep `relationshipLevel` numeric. For neutral/unknown NPCs use `0` and `attitude: "Neutral"`.
- Nullable string fields must be either a real string or JSON `null`, not `{}` and not missing when validator names them.
- Object-shaped fields must stay objects: `progressionTrackers`, `goals`, `relationshipLock`, `personalityTraits[]` entries.
- `activeSkills` and `passiveSkills` must contain full skill objects, not string names. Put the visible name in `skillName`/`displayName`; active skills need action/combat fields, passive skills need type/group/bonus fields.

## NPC journal notes

Use `game_state/npcs/npc_journals.json` when the player can later inspect what the NPC thought, noticed, promised, hid, or remembered.

For a relevant NPC that receives a player action or makes a decision, append a fresh first-person current-turn entry in the same accepted turn. Never edit an old `journalEntries[]` object to imitate a new thought.

NPC journal shape is not the same as inventory item journal shape:

```json
{
  "NPCJournals": [
    {
      "npcId": "npc_<stable_slug>",
      "npcName": "<visible Russian name>",
      "lastJournalNote": "<latest player-facing note>",
      "journalEntries": [
        {
          "entryId": "npc_thought_<stable_current_turn_id>",
          "description": "<concise first-person thought: what I noticed, feared, concluded, or intend>",
          "timestamp": "<ISO 8601 UTC timestamp>",
          "event": "<short optional event label>",
          "emotionalImpact": "<optional emotional shift>",
          "relationshipChange": "<optional relationship shift>"
        }
      ]
    }
  ]
}
```

## Minimal safe NPC scene object

The `characteristics` object below is a setting-defined placeholder. Copy the actual keys from current-world canonical characteristic authority; never reuse a universal list. If current-world authority supplies no carrying formula or compatible item weights, keep `maxWeight` and `totalWeight` null.

```json
{
  "NPCId": null,
  "initialId": "npc_<stable_slug>",
  "npcName": "<visible Russian name>",
  "name": "<same visible Russian name>",
  "role": "<short role in this scene>",
  "image_prompt": "<English image prompt>",
  "rarity": "Common",
  "worldview": "<one sentence>",
  "personalityArchetype": "<stable_snake_case>",
  "culturalStance": "Pragmatist",
  "race": "Человек",
  "class": "<social/combat role>",
  "appearanceDescription": "<visible appearance>",
  "history": "<relevant known background>",
  "progressionType": "static_social_npc",
  "initialLocationId": null,
  "currentLocationId": "<currentLocationData.locationId for known current location>",
  "currentLocationName": "<current location name>",
  "age": 30,
  "level": 1,
  "experience": 0,
  "experienceForNextLevel": 100,
  "relationshipLevel": 0,
  "attitude": "Neutral",
  "playerCompanionDirective": "not_companion",
  "culturalLayer": "<world/culture/faction context>",
  "personalityTraits": [
    {
      "traitId": "trait_<npc_slug>_<short>",
      "name": "<trait name>",
      "summary": "<short trait summary>",
      "traitName": "<same trait name>",
      "description": "<short description>",
      "value": 5,
      "valueDescription": "<how it matters in play>"
    },
    {
      "traitId": "trait_<npc_slug>_<short_2>",
      "name": "<second trait name>",
      "summary": "<short second trait summary>",
      "traitName": "<same second trait name>",
      "description": "<short second description>",
      "value": 5,
      "valueDescription": "<how the second trait matters in play>"
    },
    {
      "traitId": "trait_<npc_slug>_<short_3>",
      "name": "<third trait name>",
      "summary": "<short third trait summary>",
      "traitName": "<same third trait name>",
      "description": "<short third description>",
      "value": 5,
      "valueDescription": "<how the third trait matters in play>"
    }
  ],
  "maxWeight": null,
  "totalWeight": null,
  "isOverloaded": false,
  "progressionTrackers": {
    "active": [],
    "completed": [],
    "summary": "No mechanical progression tracker changed in this scene."
  },
  "plans": "<immediate plan or empty string>",
  "personalQuests": [],
  "relationshipLock": {
    "isLocked": false,
    "lockState": "none",
    "reason": "",
    "breakthroughQuestId": null
  },
  "characteristics": {
    "setting_defined_characteristic_key": 0
  },
  "resourceMaterialization": {
    "resources": [
      { "resourceKey": "health", "maximum": 100 }
    ]
  },
  "activeSkills": [],
  "passiveSkills": [],
  "equippedItems": {},
  "fateCards": [],
  "inventory": [],
  "goals": {
    "primary": {
      "goalId": "goal_<npc_slug>_<short>",
      "title": "<goal title>",
      "status": "active",
      "summary": "<why it matters now>"
    },
    "shortTerm": "<current scene aim>",
    "longTerm": "<longer aim>"
  },
  "sceneStatus": "present",
  "turn": 0,
  "lastSeenAtUtc": "<ISO 8601 UTC timestamp>",
  "materialization": {
    "schemaVersion": 1,
    "materializationId": "mat_npc_<stable_slug>_turn_0",
    "actorType": "mortal_npc",
    "actorId": "npc_<stable_slug>",
    "materializedAtTurn": 0,
    "state": "complete",
    "capabilities": {
      "canFight": false,
      "canTeach": false,
      "canTrade": false,
      "ownsItems": false
    },
    "sections": {
      "skills": { "state": "empty_by_design", "reason": "Персонаж не демонстрирует оформленных навыков в этой сцене." },
      "inventory": { "state": "empty_by_design", "reason": "У персонажа нет значимых переносимых предметов." },
      "fateCards": { "state": "empty_by_design", "reason": "Связанный узел судьбы ещё не проявился." },
      "personalQuests": { "state": "empty_by_design", "reason": "Личная задача персонажа пока не возникла." },
      "relationships": { "state": "populated" }
    }
  }
}
```

If the NPC is only background color and does not act, speak, give clues, receive a player action, or change state, do not put them in `Relevant actors`; move them to `Actors outside scope` instead of creating a partial NPC object.
'@
    $templates += Write-GmContextPackTemplate -RelativePath "Templates\MORTAL_FACTION_UPDATE_TEMPLATE.md" -Role "compact_mortal_faction_update_template" -Content @'
# Compact Mortal World Faction Update Template

Use this before creating or repairing Mortal World factions in `game_state/factions/faction_core.json` or sidecar faction files.

## Mortal faction identity repair

Validation issue kinds usually mean one of three things:

- `faction_full_object_unknown_faction_id`: a full `factions[]` object claims a permanent `factionId` that does not exist in canonical `faction_core.json`.
- `canonical_faction_sidecar_unknown_faction_id`: a sidecar entry references a faction that is not present in canonical `factions[]`.
- `faction_command_unknown_faction_id`: a response command targeted a faction id that is not canonical.

## Choose exactly one correction path

1. Reference an existing canonical factionId.
   - Use this when a sidecar or bounded command was meant to update an already existing faction.
   - Replace the bad id with the exact `factionId` from `game_state/factions/faction_core.json`.
   - If an existing identity was resent through full `factionDataChanges`, remove that full resend and express only the intended bounded command; do not relabel it as a creation.

2. Create the missing faction.
   - Use this only when the story really introduced a durable faction.
   - Use the complete `factionDataChanges[]` creation carrier before sidecars reference it.
   - Keep the id stable, lowercase/snake-like, and based on the faction, not on one scene line.

3. Remove or retarget the invalid sidecar.
   - Use this when the sidecar was speculative, duplicate, or belonged to a faction that should not exist.
   - Remove only the invalid sidecar entry, or retarget it to an existing canonical factionId.

## Repair packet authority

- In validation repair mode, `harnessRepairPackets[].targetFiles` is the exact writable allowlist. Do not edit an unlisted root even when it is related to the same faction.
- A Mortal faction location-control defect may name the exact affected location authority together with `game_state/world/current_location.json` and/or `game_state/world/world_map.json`. Repair only the roots actually listed.
- Preserve every unrelated faction, location, sidecar, receipt, and chronicle. Complete the whole listed faction bundle before signaling repair completion.

## Faction Materialization v1 creation carrier

```json
{
  "factionDataChanges": [
    {
      "factionId": null,
      "initialId": "faction_<stable_slug>",
      "isNewFaction": true,
      "name": "<Russian faction name>",
      "description": "<what the faction wants and why it matters>",
      "image_prompt": "<setting-aware visual prompt>",
      "factionColor": "#6F7958",
      "purpose": "<durable purpose>",
      "currentAgenda": "<current concrete agenda>",
      "principles": ["<principle>"],
      "memory": {
        "summary": "<durable memory>",
        "lastUpdatedTurn": 1,
        "enduringFacts": [],
        "openThreads": []
      },
      "governance": {
        "model": "<governance model>",
        "decisionProcess": "<decision process>"
      },
      "leadership": {
        "leadershipState": "vacant",
        "summary": "<leadership summary>",
        "leaderNpcIds": []
      },
      "powerProfile": {
        "military": 0,
        "economic": 0,
        "social": 0,
        "covert": 0,
        "logistics": 0,
        "stability": 0,
        "arcane_tech": 0,
        "exploration": 0
      },
      "ranks": {"branches": []},
      "structuredBonuses": [],
      "resources": {"metaResources": [], "strategicGoods": []},
      "relations": [],
      "activeProjects": [],
      "completedProjects": [],
      "controlledTerritories": [],
      "customStates": [],
      "scribeChronicle": ["#1 — <first durable faction event>"],
      "isPlayerFaction": false,
      "isPlayerMember": false,
      "playerRank": null,
      "playerBranch": null,
      "playerStrategyDirective": null,
      "reputation": 0,
      "reputationDescription": null,
      "level": 1,
      "experience": 0,
      "experienceForNextLevel": 100,
      "developmentArchetype": "<archetype>",
      "materialization": {
        "schemaVersion": 1,
        "materializationId": "mat_faction_<stable_slug>_turn_1",
        "factionType": "mortal_faction",
        "factionId": "faction_<stable_slug>",
        "materializedAtTurn": 1,
        "state": "complete",
        "capabilities": {
          "hasFormalHierarchy": false,
          "usesFactionResources": false,
          "maintainsRelations": false,
          "runsProjects": false,
          "holdsTerritoryOrInfluence": false,
          "supportsPlayerMembership": false,
          "usesCustomMechanics": false
        },
        "sections": {
          "hierarchy": {"state": "empty_by_design", "reason": "<why no ranks exist>"},
          "resources": {"state": "empty_by_design", "reason": "<why no common resources exist>"},
          "relations": {"state": "empty_by_design", "reason": "<why no relations exist>"},
          "projects": {"state": "empty_by_design", "reason": "<why no projects exist>"},
          "territoryAndInfluence": {"state": "empty_by_design", "reason": "<why no territory is controlled>"},
          "playerMembership": {"state": "empty_by_design", "reason": "<why membership is unavailable>"},
          "customStates": {"state": "empty_by_design", "reason": "<why no custom mechanics exist>"}
        }
      }
    }
  ]
}
```

Do not use this full carrier for an existing identity. Every existing faction must already have its accepted `materialization` envelope; receipt-less canonical state is invalid and is not promoted or migrated at runtime.

## Ordinary existing faction update

Use bounded `factionCoreChanges` only for semantic core groups. Keep rank/resource/project/chronicle mutations on their dedicated arrays.

```json
{
  "factionCoreChanges": [
    {
      "factionId": "faction_<existing_id>",
      "reason": "<why the semantic core changed>",
      "purposeAndPrinciples": {
        "purpose": "<complete current purpose>",
        "currentAgenda": "<new current agenda>",
        "principles": ["<complete current principle>"]
      },
      "progressionAndPower": {
        "level": 2,
        "experience": 0,
        "experienceForNextLevel": 140,
        "developmentArchetype": "<archetype>",
        "customArchetypePriorities": null,
        "powerProfile": {
          "military": 0,
          "economic": 0,
          "social": 0,
          "covert": 0,
          "logistics": 0,
          "stability": 0,
          "arcane_tech": 0,
          "exploration": 0
        }
      },
      "governanceAndLeadership": {
        "governance": {
          "model": "<governance model>",
          "decisionProcess": "<decision process>"
        },
        "leadership": {
          "leadershipState": "vacant",
          "summary": "<leadership summary>",
          "leaderNpcIds": []
        }
      }
    }
  ],
  "factionRankChanges": [],
  "factionResourceChanges": [],
  "factionProjectUpdates": [],
  "factionChronicleUpdates": []
}
```

Preserve existing ranks, branches, chronicles, relations, projects, resources, reputation, and the historical materialization envelope. Do not delete unrelated faction data to silence one identity error.
'@
    $templates += Write-GmContextPackTemplate -RelativePath "Templates\MORTAL_ITEM_MATERIALIZATION_TEMPLATE.md" -Role "compact_mortal_item_materialization_template" -Content @'
# Compact Mortal Item Materialization Template

Use this before every durable ordinary Mortal item creation, repair, transfer,
split/merge/discard, storage move, or NPC trade. Soul Relics and afterlife
artifacts use their afterlife contracts instead.

## Choose exactly one new-root route

| route | sourceAuthority.kind | exact authority |
| --- | --- | --- |
| player_acquisition | turn_outcome | current accepted turn outcome |
| npc_acquisition | npc_inventory_add | exact NPCInventoryAdds owner/entry |
| new_npc_inventory | new_npc | exact genuinely-new NPC creationRef |
| new_vehicle_inventory | new_vehicle | exact containing UpdateVehicles[i].vehicleRef |
| loot_acquisition | loot_template | derived validated loot template key |
| craft_output | craft_request | pending craft request ID |
| trade_output | npc_trade_receipt | exact trade request/receipt and unique slotId |
| quest_reward | quest_reward | exact canonical quest/reward authority |
| storage_placement | location_storage | exact existing location/storage authority |

Initial cargo in a genuinely new vehicle uses new_vehicle_inventory with sourceAuthority.kind new_vehicle and authorityId exactly equal to the containing UpdateVehicles[i].vehicleRef. Put complete new item roots in that entry's inventory. The client allocates the permanent vehicle ID before sealing cargo receipts and binding the vehicle_inventory carrier. This route creates new items only; it does not authorize existing-item transfers. Do not author permanent vehicle/item IDs, receipts or identity-index records. See Examples/E_CLI_New_Vehicle_Cargo_Materialization.txt.
Vehicle birth Faction ownership requires one exact accepted Mortal faction and its exact ownerName. An npc controller requires one exact accepted NPC identity with complete Mortal NPC materialization evidence. A same-turn initialId may be referenced only when that actor/faction creation independently passes its existing admission; these identities retain the same bytes after normalization. Case/Unicode lookalikes, ambiguous copies, missing targets and foreign-realm actors are not valid replacements. Repair only the indexed new vehicle reference/name, never invent an actor or rewrite historical evidence. These checks do not grant access or change existing vehicle updates.
A Parked vehicle birth requires an exact accepted Mortal locationId, or an exact same-turn location initialId whose independent location admission succeeds. Unlike NPC/faction references, a new location initialId is rewritten by the client to its allocated permanent locationId only in the final vehicle. Keep Active/Pocket currentLocationId null. Do not invent location IDs or rewrite location receipts; rejected or changed location dependencies prevent publication.
First-birth cargo counts direct stacks, not units, and sums their whole-stack outer footprints once; container internal capacity and descendant volume are not added. Limits allow equality. Each direct container or multi-unit stack requires one cargoMeasurements row on the new vehicle with its exact creationRef, count, finite nonnegative externalVolumeDm3 and measuredConfiguration. A single noncontainer uses physical volume and rejects redundant measurement. Descendant, extra and stale rows are invalid. Explicitly replace a changed quantity/configuration/containment basis even when reconfirmed volume stays equal. Never author cargoBirthEvidence or fingerprints; preserve the client's immutable birth evidence unchanged on existing vehicles, without treating it as live capacity/access authority. Follow the full measuredConfiguration schema in Templates/MORTAL_ITEM_MATERIALIZATION_TEMPLATE.md and the complete two-unit Examples/E_CLI_New_Vehicle_Cargo_Materialization.txt.
A cargoMeasurements row is closed: exactly one itemId or same-turn creationRef,
count, externalVolumeDm3, measuredConfiguration. For new_vehicle_inventory use
the cargo creationRef, not an invented permanent itemId. measuredConfiguration
is closed {schemaVersion:1,item,contents}; each descendant is closed with exactly
one itemId/creationRef, count, item and contents. The item assertion copies every
actual semantic field except these TOP-LEVEL fields: itemId, id, initialId,
existedId, creationRef, materializationReceipt, materialization,
resourceMaterialization, count, quantity, contentsPath, isCarried,
currentLocationId, currentLocationName. Do not strip nested custom fields. Keep
semantic-array order; descendant sibling order does not matter. Assert the real
complete containment graph; an assertion never creates or repairs inventory.
The client resolves temporary references before comparison. Allocation/receipt
normalization is not a shape change. Historical birth evidence is not reevaluated
against later live contents or reused for another carrier's birth.

## Complete raw new root

- `existedId = null`; omit `itemId`, `id`, `initialId`, and
  `materializationReceipt`.
- Add one turn-unique top-level `creationRef`; repeat it exactly in the
  envelope. For trade output it equals the unique current-schema `slotId`.
- Supply every semantic field: name/description/image_prompt/type/group,
  quality/rarity/price/count/weight/volume,
  bonuses/effects/structuredBonuses/combatEffect/customProperties and both
  mechanical-summary fields, equipment fields, container fields including
  `contentsPath`, consumption, readable/sentient fields, disassembly, bond,
  Fate Card, and quest-link fields.
- Add the exact envelope fields: schemaVersion=1, unique materializationId,
  realm=Mortal, route, sourceTurn, sourceAuthority{kind,authorityId},
  creationRef, state=complete, and `materialization.sections`.
- Declare all twelve sections: presentation, physical, mechanics, equipment,
  container, consumption, readableOrSentient, craftingAndDisassembly,
  bondsAndFateCards, questRole, provenance, ownershipAndPlacement.
- If the item owns durability, charges, ammunition, fuel, doses, or another
  sealed bounded reserve, declare `resourceMaterialization.resources[]` with
  exact `resourceKey` and positive `maximum`; never add a direct item value.
- `empty_by_design` needs a non-empty in-world reason and the canonical empty
  field shape. `populated` must have matching structured semantic evidence.

Do not create `itemId`, `materializationReceipt`,
`game_state/inventory/item_identity_index.json`, seals, transitions,
retirement, or lineage. The client seals the item only after raw validation.
Receipt-less canonical state is invalid; the game has not shipped and there is
no runtime promotion/migration path.

## Existing physical item

Resolve exact ordinal `itemId`. A transfer removes one source copy, creates one
destination copy, and preserves envelope, receipt, and unrelated semantics.
Canonical `contentsPath` is null or an ordered permanent-parent-item-ID chain;
same-turn raw parents use `creationRef` and are rewritten by the client. A
GM-authored item must not add `isCarried`, `currentLocationId`, or
`currentLocationName`: they are not placement authority. Exact route
destination, carrier, and `contentsPath` govern placement. A
split keeps the source ID and creates a client-derived child; merge keeps the
selected survivor; full discard retires as destroyed.

## Repair

For `mortal_item_materialization_repair`, write only the exact GM-owned targets
listed in `harnessRepairPackets[].targetFiles`. Never repair a protected ID,
receipt, seal, index, transition, carrier history, or lineage. Protected or
unresolved authority is a client rollback, not permission for whole-file
rewrites. For complete worked JSON, open
`Examples/E_CLI_Mortal_Item_Materialization.txt`.
'@
    $templates += Write-GmContextPackTemplate -RelativePath "Templates\MORTAL_LOCATION_TRANSITION_TEMPLATE.md" -Role "compact_mortal_location_transition_template" -Content @'
# Compact Mortal Location Transition Template

## Mortal Location Materialization v1

Use this before any Mortal World scene creation, durable map/link change,
current-location selection, NPC location binding, bootstrap, or location repair.
Rule 20 and `Examples/E_Block_20.txt` contain the complete shapes.

## Authority and creation routes

- The GM authors raw accepted-turn commands. `world_map.json` is the canonical
  semantic owner of locations and directed links; `current_location.json` is a
  client projection of one accepted map location plus current-only state.
- `currentLocationData` + route `current_scene_creation` creates one complete
  new selected scene.
- `worldMapUpdates.newLocations[]` + route `world_map_creation` creates each
  complete remote scene.
- `worldMapUpdates.newLinks[]` + route `world_map_link_creation` creates each
  complete directed link.
- A new location uses `locationId = null`; a new link uses `linkId = null`.
  Every candidate has one turn-unique initialId, independent materializationId,
  exact source turn/authority, state complete, and complete
  `materialization.sections`.
- Never author a permanent ID, materializationReceipt, receipt, seal,
  transition, snapshot, rollback state, or `location_identity_index.json`.
  knownExits and adjacencyMap are client-derived.

## Complete semantics and exact binding

- A new location includes presentation, purpose/description/image prompt,
  physical indoor/outdoor shape, x/y/z placement, discovery, internal and
  external difficulty, chronicle fields, and every governed collection. A
  physically empty section uses `empty_by_design` with a concrete in-world
  reason; do not omit it or invent defaults.
- A new directed link includes exactly one source selector and one target
  selector, presentation, traversal, access, discovery, custom states, and all
  link sections. A reverse direction is a separate link.
- Permanent selectors bind exact case-sensitive, Unicode-exact IDs. Same-turn
  selectors bind exact accepted initialIds. Names, descriptions, coordinates,
  directions, ordinals, paths, aliases, case folding, and Unicode normalization
  never establish identity.
- Narrative color inside the current scene and a narrative-only unresolved exit
  assert no location/link identity or endpoint.

## Existing lifecycle

- Select an accepted scene with exact permanent locationId plus current-only
  lastEventsDescription/weather/interactions/chronology/storage state. Do not
  resend coordinates, placement, difficulty, envelope, receipt, or topology.
  A changed selection also needs one exact open directed link from the exact
  pre-turn current location to the destination, with empty requirements and a
  player-known non-hidden link/destination. Reverse-only, hidden, conditional,
  and sealed links do not authorize movement.
- Use `locationUpdates[]` for the closed mutable semantic catalog and
  `locationDiscoveryTransitions[]` for an exact forward discovery edge.
- Use `linkUpdates[]` with exact permanent linkId for allowed presentation,
  access, and discovery fields. Use `linkRemovals[]` with exact permanent
  linkId/sourceLocationId/targetLocationId to retire one directed link.
- Use `storageUpdates[]` and `storagesToRemove[]` for exact storage metadata;
  preserve contents and remove only an empty storage. Use `threatsToAdd[]`,
  `threatsToUpdate[]`, `threatsToRemove[]`, and
  `completeThreatActivities[]` for exact threat lifecycle. A new threat keeps
  threatId null for client assignment; completion archive is system-owned.
- The immutable materialization section dispositions remain creation evidence;
  later storage/threat counts do not rewrite the envelope or receipt.
- Item, NPC, faction, and lore identity remain governed by their own exact
  contracts; location creation does not invent them.

Mortal storage Player/Shared ownerId and every authorizedUsers.playerId must be exactly player_current; unknown players are unsupported. Explicit hasFullAccess=false remains restricted even for the owner. Effective storage access is copied by the client from accepted location metadata into game_state/misc/storage_access.json schemaVersion=1 entries keyed by exact locationId/storageId. Never author or repair schemaVersion/entries; preserve their signed-original values. grantStorageAccess/revokeStorageAccess/shareStorageAccess remain pending commands, not granted rights; they do not override hasFullAccess. Do not infer faction access from membership or override a closed object through ownership. This complete storage metadata fragment belongs inside an independently admitted new location, or inside the empty existing-location birth operation described below; it is not a full location or GM response:
{"storageId":"storage_locked","name":"Locked chest","description":"A closed chest owned by the current player.","image_prompt":"A closed wooden chest, no text","capacity":8,"volume":40,"owner":{"ownerType":"Player","ownerId":"player_current","ownerName":"Current player"},"authorizedUsers":[],"hasFullAccess":false,"contents":[]}
mortal_existing_storage_birth_v1: worldMapUpdates.storagesToAdd[] creates a storage in one exact PRE-TURN accepted targetLocationId. Each closed operation contains targetLocationId and a complete storage object with explicit contents: [] or fresh complete storage_placement item declarations. Use a fresh exact storageId at that location; active, historical and same-turn confusable identities cannot be reused. Do not combine birth with update/removal of the same coordinate; same-turn new-location targets are not supported. The client appends storage_addition history and effective access atomically, preserving the original location envelope/receipt. Do not author transitions, receipts or access entries. See Examples/E_CLI_Storage_Birth.txt.
mortal_current_storage_cargo_birth_v1: For a storage declared in currentLocationData.locationStorages of an independently admitted current_scene_creation, capacity counts direct item stacks and volume covers their whole-stack outer footprints; exact equality is allowed. A single noncontainer uses its physical volume. Containers and multi-unit stacks require explicit cargoMeasurements with the same closed measuredConfiguration schema as vehicle birth, using exact itemId or same-turn creationRef. A changed count, shape or containment requires a newly asserted measurement basis. Item sourceAuthority is location_storage with the exact initialLocationId:storageId coordinate. The client validates the admitted item graph, then records immutable cargoBirthEvidence only in the location identity index storage_addition afterState, atomically with publication. Never author, remove or rewrite this history, evidence or fingerprints. Later legitimate movement/consumption does not rewrite or recheck birth limits against live contents. This current-scene path is distinct from populated storagesToAdd at an existing location. See the complete storage fragment in Examples/E_CLI_Storage_Birth.txt.
mortal_offscreen_storage_cargo_birth_v1: For populated worldMapUpdates.storagesToAdd[i], the target must already be an accepted PRE-TURN location, including a noncurrent location. Every contents item is a fresh complete storage_placement declaration with sourceAuthority kind location_storage and exact permanent targetLocationId:storageId authorityId. No implicit existing-item transfer or alternate loot/craft/quest route is authorized by storage birth. Capacity counts direct stacks; volume is their whole-stack outer footprint, exact equality allowed. A single noncontainer uses physical volume; containers and multi-unit stacks require explicit cargoMeasurements with the existing measuredConfiguration basis. Empty contents cannot carry nonempty measurements. Raw cargo stays in this command; the client alone projects/seals the exact current/offscreen item carrier and records immutable cargoBirthEvidence in existing storage_addition.afterState, atomically with item identities and effective access. Never author the projected location_storage_contents.json, evidence, fingerprints or history. Repair only the named raw field while preserving operation ordinal, targetLocationId, storageId and existing raw item creationRef/materialization identity; correct a reported wrong item source to the exact derived targetLocationId:storageId, never preserve the erroneous value as authority. Later legal travel, retrieve/deposit or consumption preserve birth evidence without rechecking it against live contents. See the worked noncurrent birth in Examples/E_CLI_Storage_Birth.txt.

## wound_treatment_scene_authority_v1

- The only reserved treatment location states are the closed version-1 kinds
  `mortal_wound_treatment_facility`, `mortal_wound_treatment_environment`, and
  `mortal_wound_treatment_consent`; they are forbidden in link `customStates[]`.
- For a known location use `worldMapUpdates.locationUpdates[]` and send the
  complete replacement `customStates[]`, preserving every unrelated sibling.
- A new selected location carries its complete array in the ordinary complete
  `currentLocationData` creation envelope. A new remote location carries it in
  the ordinary complete `worldMapUpdates.newLocations[]` envelope.
- There is no universal catalog: facility/environment/consent IDs and environment
  states are exact setting-specific values. Realm, location, lifecycle, presence,
  and reachability remain client-derived.
- Before authoring any reserved row, read the copied
  `OtherGuides/Wound_Materialization_Contract.md` and
  `Examples/E_CLI_Wound_Materialization.txt`.

## Bootstrap and repair

Fresh Mortal bootstrap reads `mortal_bootstrap_scaffold.json` as immutable
client authority. Emit the exact reserved complete start plus either the exact
reserved complete neighbor/directed link or a narrative-only unresolved exit.
Do not create, delete, settle, or edit the scaffold.

For `mortal_location_materialization_repair`, the client restores the validated
pre-turn baseline before dispatch. Perform full-turn resubmission: regenerate
one complete coherent raw response containing every intended location, actor,
faction, item, narrative, interface, and other changed output required by the
request. Do not patch canonical map/current/index files in place, submit only
the named leaf, reuse stale output, make a formatting-only rewrite, or send only
the ready marker. Protected or ambiguous authority stops before GM dispatch.
'@
    $templates += Write-GmContextPackTemplate -RelativePath "Templates\MORTAL_SKILL_PROGRESSION_TEMPLATE.md" -Role "compact_mortal_skill_progression_template" -Content @'
# Compact Mortal Skill Progression Template

Use this before Mortal World turns that teach, unlock, practice, use, or improve player skills.

## Mortal skill progression rule

- An attribute-only check is allowed when the fiction is just "try with Strength/Intelligence/Perception/etc." and no durable technique, craft, combat move, or knowledge skill is learned.
- Prose-only learning is not enough when the fiction says the player learned, trained, practiced, unlocked, or repeatedly applied a concrete skill.
- Fresh Mortal bootstrap creates no skills from player prose. Treat `playerAuthoredStart` as narrative context only. Only explicit GM-authored active and passive skills may enter canonical state: record each setting-aware skill decision in `mortal_bootstrap_scaffold.json.structuredGmAuthority.playerSkills` and write the matching active/passive skill plus active mastery state; never use genre or keyword inference.
- If the player learns durable knowledge, perception, craft, social, or utility expertise, write `passiveSkillChanges` with a complete passive skill object.
- If the player learns a usable combat move or activated technique, write `activeSkillChanges` with a complete active skill object and initialize/update its mastery through `skillMasteryChanges`.
- If the player uses an already-known active skill, update `skillMasteryChanges`; do not write mastery for a skill that is not already present in `game_state/player/skills_active.json` or added in the same turn.
- If `game_state/control/pending_training_showcase_requests.json` contains requestKind `afterlife_teacher_showcase` for a system or freeform Guardian actor, treat the existing Guardian profile in `game_state/meta/afterlife_entity_profiles.json` as client-created authority. Prefer `Complete-BoeTrainingShowcaseRequest -RequestId '<requestId>' -Offers <offers> -Summary '<player-facing summary>'` after dot-sourcing `game_state/control/gm_turn_helper.bootstrap.ps1`; it fills `mentorTrainingShowcase`, copies the requested `sourceActorSnapshotHash`, validates positive costs/caps, and leaves the fulfilled request for client cleanup after accepted turn/view refresh. Manual fallback is `afterlifeEntityProfileUpdates` with `mentorTrainingShowcase`; afterlife standard-art and `spirit_focus` mentor prices are client-owned and normalized to the current cost policy if missing or mismatched. Do not create a second Guardian, do not replace the profile with a bare stub, and do not charge the player.
- If `game_state/control/pending_training_showcase_requests.json` contains requestKind `mortal_training_skill_evolution`, the client has already charged the paid lesson. Current clients use this pending path for mastery-threshold/effect changes; an ordinary first purchase of a new Mortal skill from a fresh showcase is applied locally at mastery level 1. Resolve the pending request by writing the complete updated Mortal skill surface; do not charge money/XP again and do not leave the level-up/effect change as prose only. For these requests, follow `details.targetKind`: the client may normalize a generic showcase offer such as `skill_mastery` into `active_skill_mastery` or `passive_skill_mastery`; legacy/repaired requests may still carry `active_skill_unlock` or `passive_skill_unlock`. Active targets require `activeSkillChanges` plus matching `skillMasteryChanges`; passive targets require `passiveSkillChanges` only, not invented active skills or active mastery entries.
- `trainingPurchaseReceipts` are client-owned historical audit records. Do not rewrite an old receipt only because the teacher profile changed after the paid lesson.
- Do not imply a mechanical skill in player-facing prose unless the corresponding state is updated or the prose clearly says this is only early practice, not a learned skill yet.

## Files and response fields

- Player active skills: `game_state/player/skills_active.json` from `activeSkillChanges` / `removeActiveSkills`.
- Player passive skills: `game_state/player/skills_passive.json` from `passiveSkillChanges` / `removePassiveSkills`.
- Active skill mastery: `game_state/player/skill_mastery.json` from `skillMasteryChanges`.
- Level/stat progression is separate; use the progression and stat-point surfaces only when the player actually gains level/points.
- `rarity` is a canonical enum: `Common`, `Uncommon`, `Rare`, `Epic`, or `Legendary` (matched case-insensitively); any other value is rejected as `skill_invalid_rarity`. Passive `type` must be one of `KnowledgeBased`, `CharacteristicBonus`, `BodyModification`, `CombatEnhancement`, `Utility`; passive `group` stays a free-form narrative label with no enum constraint.

Copy the owning actor's canonical `skillName` character-for-character, including case and Unicode, into every mastery reference. A case-variant or Unicode-confusable spelling never satisfies a reference or mastery initialization; distinct exact canonical names remain distinct. For `harnessRepairPackets[].kind = "mortal_skill_reference_identity_repair"`, read every `exactFieldCorrections` entry and its `repairHint`. Apply each uniquely proven correction to the indexed `skillName` for the same actor, preserving mastery levels, progress and every unrelated field. Do not delete mastery entries, invent skills, rename canonical skills, move mastery between actors, or reformat/reorder unrelated data. If an existing entry belongs to another real skill, preserve it and follow the packet's missing-initialization instruction instead of retargeting it. If several canonical names are possible, stop and request clarification: descriptive `expected` text is not a literal `skillName`, and no target may be guessed. A spelling repair does not require a training purchase. Call `Complete-BoeValidationRepair` only after all corrections are resolved, using the current request's exact metadata.

## Passive training example

Use this for durable expertise that helps checks but is not a button-like combat action.

```json
{
  "passiveSkillChanges": [
    {
      "skillName": "Чтение свидетельских меток",
      "skillDescription": "Искра учится различать домовые печати, свидетельские метки и порядок подписей в архивных лентах.",
      "rarity": "Common",
      "type": "KnowledgeBased",
      "group": "Архивное дело",
      "masteryLevel": 1,
      "maxMasteryLevel": 5,
      "playerStatBonus": "Помогает проверкам Интеллекта и Восприятия при чтении архивных печатей.",
      "structuredBonuses": [
        {
          "targetType": "skill",
          "skillName": "Архивное дело",
          "valueType": "flat",
          "value": 1,
          "condition": "чтение печатей, свидетельских меток и порядка подписей",
          "source": "Чтение свидетельских меток",
          "summary": "Архивное дело +1 при разборе печатей и свидетельских меток"
        }
      ],
      "knowledgeDomain": "архивные печати и свидетельские метки",
      "effectDetails": "Не заменяет взрослого доступа к нижнему хранилищу, но делает вопросы точнее."
    }
  ]
}
```

## Active skill plus mastery example

Use this for a named action the player can deliberately perform in combat or a contest.

```json
{
  "activeSkillChanges": [
    {
      "skillName": "Быстрый выпад",
      "skillDescription": "Короткая атака тонким клинком по открывшейся цели.",
      "rarity": "Common",
      "actionCost": "Fast",
      "scalingCharacteristic": "dexterity",
      "scalesValue": true,
      "scalesDuration": false,
      "scalesChance": false,
      "combatEffect": {
        "isActivatedEffect": true,
        "actionName": "Быстрый выпад",
        "actionDescription": "Колючий удар стилетом в уязвимое место.",
        "damageType": "piercing",
        "baseDamage": 8,
        "range": "melee",
        "actionCost": "Fast",
        "actionPointCost": 1,
        "cooldown": 0,
        "duration": 0,
        "scalesValue": true,
        "scalesDuration": false,
        "scalesChance": false
      }
    }
  ],
  "skillMasteryChanges": [
    {
      "skillName": "Быстрый выпад",
      "newMasteryLevel": 1,
      "newCurrentMasteryProgress": 0,
      "newMasteryProgressNeeded": 5,
      "masteryLeveledUp": true
    }
  ]
}
```

## Output discipline

- Mention the new or improved skill in the narrative response in player-facing Russian.
- Include the changed skill files in `Complete-BoeTurn -FilesModified`.
- If this was only a single lesson toward future learning, say that explicitly and do not create a skill yet.
- If a later turn repeats the same training and the character now crosses the learning threshold, create/update the skill then.
'@
    $templates += Write-GmContextPackTemplate -RelativePath "Templates\MORTAL_EXPERIENCE_LEVEL_TEMPLATE.md" -Role "compact_mortal_experience_level_template" -Content @'
# Compact Mortal experience and level template

Use this before Mortal World turns that award ordinary XP, resolve combat rewards, cross a level threshold, or need a controlled level-up test.

## Mortal experience rule

- Mortal XP lives in `game_state/player/experience.json`.
- Fresh Mortal bootstrap creates an empty structural file and does not assign a default level, XP threshold, or progression curve.
- On the first setting-aware progression decision, record the first complete progression tuple by adding an entry to `mortal_bootstrap_scaffold.json.structuredGmAuthority.playerProgression` with `canonicalPath: game_state/player/experience.json` and a non-empty `values` object containing every applicable `playerLevel`, `level`, `currentExperience`, `experience`, `totalExperience`, `experienceForNextLevel`, and `experienceGained` value exactly as written to canonical state.
- If a Mortal World scene grants XP, update the XP file in the same turn and include `game_state/player/experience.json` in `Complete-BoeTurn -FilesModified`.
- If updated `totalExperience >= experienceForNextLevel`, the level-up is not materialized yet. Advance `playerLevel` and `level`, then set `experienceForNextLevel` to the next threshold above `totalExperience`; otherwise validation will request repair.
- Do not leave a meaningful victory, completed objective, or combat reward prose-only when the scene clearly grants mechanical progress.
- Do not directly award stat points for ordinary level-up. The client-owned level-up/stat allocation flow grants stat points after it detects a higher `playerLevel`/`level`.
- Do not edit or remove `game_state/player/stat_points.json.levelUpStatPointsAwardedThroughLevel`; it is the client-owned restart-safe marker that prevents duplicate level-up stat-point awards.
- `statsIncreased` is for training a characteristic under Training Cap, not for distributing level-up points.

## Level-up metadata

The client detects level-up by comparing the new `playerLevel` or `level` in `experience.json` against the previous known level.

Keep both `playerLevel` and `level` synchronized when possible:

```json
{
  "playerLevel": 2,
  "level": 2,
  "currentExperience": 10,
  "experience": 10,
  "totalExperience": 110,
  "experienceForNextLevel": 150,
  "experienceGained": 25
}
```

If the turn does not cross a threshold, keep `playerLevel`/`level` unchanged and only advance counters:

```json
{
  "playerLevel": 1,
  "level": 1,
  "currentExperience": 35,
  "experience": 35,
  "totalExperience": 35,
  "experienceForNextLevel": 100,
  "experienceGained": 15
}
```

## Combat reward discipline

- Ordinary Mortal World combat may use `activeSkillChanges`, `skillMasteryChanges`, and `experienceGained` together when the scene used a known active skill and awarded XP.
- Skill mastery is separate from XP: update `skillMasteryChanges` for used active skills, and update `experience.json` for character-level progress.
- Explain the reward in player-facing Russian, but keep mechanical counters in `experience.json`.
- If the player should level now during a live test, ensure the final `totalExperience` crosses the old `experienceForNextLevel`, set the resulting `playerLevel`/`level` to the next level, and move `experienceForNextLevel` beyond the final `totalExperience`.

## Output checklist

- Read the current `game_state/player/experience.json` first.
- Write the updated `experience.json` atomically through the GM turn helper.
- Include `game_state/player/experience.json` in `Complete-BoeTurn -FilesModified`.
- Do not edit `game_state/player/stat_points.json` for ordinary level-up; the client handles stat points after turn acceptance.
- If `stat_points.json` exists, preserve its client-owned `levelUpStatPointsAwardedThroughLevel` marker.
'@
    $templates += Write-GmContextPackTemplate -RelativePath "Templates\MORTAL_COMBAT_STATE_TEMPLATE.md" -Role "compact_mortal_combat_state_template" -Content @'
# Compact Mortal combat state template

Use this before Mortal World turns that resolve open combat, create an enemy exchange, award combat XP, update active-skill mastery from a combat action, or change health/energy/poise because of a fight.

## Player-facing rule

- `/бой` must remain useful after a player-facing combat scene.
- If the fight is still active, write enemies/allies plus a combat log.
- If the fight ended in the same turn, still write `game_state/combat/combat_log.json` with the recent exchange and outcome so `/бой` can explain what just happened.
- Do not leave a visible enemy, duel, ambush, monster, guard, or protective shadow only in prose when XP, active-skill mastery, or combat resources changed.

## Canonical files

- `game_state/combat/combat_log.json`: recent combat summary for `/бой`; always write this for explicit combat.
- `game_state/combat/enemies.json`: active, defeated, fled, or suppressed opponents when the enemy remains tactically relevant.
- `game_state/combat/allies.json`: allies who participated tactically or whose state matters.
- `game_state/player/skill_mastery.json`: active skill practice/progress when a known active skill was used.
- `game_state/player/experience.json`: ordinary Mortal combat XP.
- `game_state/core/player_status.json`: health/energy/poise/status changes.

## Minimal ended-in-one-turn combat log

If the fight is over and no enemy remains active, it is valid to write only a combat log. Keep it player-facing and specific:

```json
{
  "combat_log_markdown": "Открытый бой с клятвенной тенью завершён: «Быстрый выпад» пробил ядро защитного узла. Тень рассеялась, но удар стоил энергии и оставил усталость."
}
```

## Active enemy shape guidance

When the opponent remains relevant, keep enough structure for `/бой`:

- id/name/displayName
- type/archetype or short role
- read-only common health/poise projections when supplied by the client; never persist current/maximum values in the combatant object
- status: active, defeated, fled, suppressed, restrained, or comparable canonical/readable state
- actions[] with at least one useful combat action if it can still act
- resistances and the read-only player-facing active effect projection when meaningful; never author a runtime effect carrier or remaining lifetime
- player-facing description of what the enemy is doing

## Output checklist

- If the narrative says "открытый бой", "вступает в бой", "бой с ...", or shows a concrete enemy exchange, write `combat_log.json`.
- If XP is awarded, update `experience.json` using `MORTAL_EXPERIENCE_LEVEL_TEMPLATE.md`.
- If an active skill was used, update `skill_mastery.json` using `MORTAL_SKILL_PROGRESSION_TEMPLATE.md` and keep the accepted-turn evidence aligned with `skillMasteryChanges`.
- Include every touched combat/player file in `Complete-BoeTurn -FilesModified`.
- If validation repair is requested with `mortal_combat_state_repair`, repair the existing combat scene; do not delete XP/mastery/status changes to avoid the combat state.
'@
    $templates += Write-GmContextPackTemplate -RelativePath "Templates\AFTERLIFE_TEMPO_ADVANTAGE_TEMPLATE.json" -Role "compact_tempo_advantage_template" -Content @'
{
  "tempoAdvantage": {
    "advantageId": "tempo_guard_<turn>_<short_id>",
    "sourceId": "exchange_<id>",
    "ownerSide": "player",
    "sourceOperation": "guard",
    "sourceExchangeId": "exchange_<id>",
    "status": "available",
    "level": "advantage",
    "summary": "<Russian player-facing summary of the one-use tempo window created by a successful guard>"
  },
  "consumeThroughRollMode": {
    "effectiveMode": "advantage",
    "advantageSources": [
      {
        "summary": "<Russian player-facing summary of the tempo window>",
        "source": "tempoAdvantage",
        "sourceId": "tempo_guard_<turn>_<short_id>",
        "sourceType": "guard_tempo_window",
        "level": "advantage"
      }
    ],
    "disadvantageSources": []
  }
}
'@

    $experienceLessons = Write-GmExperienceLessons
    $safeProbes = Write-GmSafeProbes
    $liveTestRubric = Write-GmLiveTestRubric

    $readmePath = Join-Path $script:GmContextPackRoot "README.md"
    $readme = @"
# GM Session Context Pack

This folder is generated for the current live game session.

Start here instead of browsing repository implementation code.

- Read context_pack_manifest.json first.
- Bootstrap scope: read only context_pack_manifest.json and README.md.
- Do not open copied guides/examples during bootstrap; they are large and route-specific.
- Use Probes/GM_SAFE_PROBES.md for bounded read-only context questions before implementation source.
- Use Templates/* before opening large copied examples for common turn, repair, progression, Mortal World NPC updates, Mortal World faction updates, Mortal World location transitions, Mortal World skill progression, Mortal World experience and level progression, Mortal World combat state, actor reasoning, and tempoAdvantage shapes.
- Use Lessons/GM_EXPERIENCE_LESSONS.md as short hints only; validators and current templates remain authoritative.
- Ordinary turn prompts may include an inline RLM PRE-TURN LESSONS digest when relevant; use that compact digest before writing state.
- Use Rubrics/GM_LIVE_TEST_RUBRIC.md during live tests to record harness friction and follow-up notes in game_state/control/gm_live_test_notes.jsonl.
- Open large copied docs only when a per-turn, repair, or terminal-failure prompt explicitly names them.
- Use '$($script:GmTurnHelperBootstrapPath)' for safe JSON writes and terminal signals.
- During normal play or validation repair, do not read implementation code such as BookOfEternityClient/**/*.cs.
- If validation repair is requested, use game_state/control/validation_repair_request.json, especially harnessRepairPackets[].
"@
    Write-GmCanonicalText -SessionPath $GameSessionPath -Path $readmePath -Value ($readme + [Environment]::NewLine)

    $manifest = [ordered]@{
        schemaVersion = 1
        generatedAtUtc = (Get-Date).ToUniversalTime().ToString("o")
        gameSessionPath = $GameSessionPath
        repoRootPath = $script:RepoRootPath
        contextPackRoot = $script:GmContextPackRoot
        manifestPath = $script:GmContextPackManifestPath
        readmePath = $readmePath
        turnHelperBootstrapPath = $script:GmTurnHelperBootstrapPath
        docs = $docs
        templates = $templates
        experienceLessons = $experienceLessons
        safeProbes = $safeProbes
        liveTestRubric = $liveTestRubric
        rules = @(
            "Bootstrap scope: read only context_pack_manifest.json and README.md.",
            "Do not open copied guides/examples during bootstrap; open them only when a per-turn, repair, or terminal-failure prompt explicitly names them.",
            "Use Probes/GM_SAFE_PROBES.md for bounded read-only context probes before considering implementation source.",
            "Use compact Templates/* before opening large copied examples for common turn, repair, progression, Mortal World NPC/faction update, Mortal World location transitions, Mortal World skill progression, Mortal World experience and level progression, Mortal World combat state, afterlife chronicle memory, actor reasoning, and tempoAdvantage field names.",
            "Use Lessons/GM_EXPERIENCE_LESSONS.md as hints only; validators and current compact templates remain authoritative.",
            "Use inline RLM PRE-TURN LESSONS in ordinary prompts before writing state; they are compact reminders, not validator replacements.",
            "Use Rubrics/GM_LIVE_TEST_RUBRIC.md during live tests to connect observations to gm_trajectory_ledger.jsonl record ids and follow-up issues.",
            "Use session-local copied GM docs/examples before repository files when a turn/repair prompt names those docs.",
            "Do not read implementation code such as BookOfEternityClient/**/*.cs during normal play or validation repair.",
            "For validation repair, prefer validation_repair_request.json.harnessRepairPackets, session state/control files, and helper commands over source-code archaeology."
        )
    }

    Write-GmCanonicalText -SessionPath $GameSessionPath -Path $script:GmContextPackManifestPath -Value ($manifest | ConvertTo-Json -Depth 8)

    $script:TaskGuideMainPath = Join-Path $script:GmContextPackRoot "TaskGuides\CLI_Step_Main.txt"
    $script:ExampleMainPath = Join-Path $script:GmContextPackRoot "Examples\E_CLI_Step_Main.txt"
    $script:MortalItemMaterializationExamplePath = Join-Path $script:GmContextPackRoot "Examples\E_CLI_Mortal_Item_Materialization.txt"
    $script:MortalResourceMaterializationExamplePath = Join-Path $script:GmContextPackRoot "Examples\E_CLI_Mortal_Resources.txt"
    $script:EffectMaterializationContractPath = Join-Path $script:GmContextPackRoot "OtherGuides\Effect_Materialization_Contract.md"
    $script:EffectMaterializationExamplePath = Join-Path $script:GmContextPackRoot "Examples\E_CLI_Effect_Materialization.txt"
    $script:WoundMaterializationContractPath = Join-Path $script:GmContextPackRoot "OtherGuides\Wound_Materialization_Contract.md"
    $script:WoundTreatmentExamplePath = Join-Path $script:GmContextPackRoot "Examples\E_CLI_Wound_Materialization.txt"
    $script:AfterlifeMatrixPath = Join-Path $script:GmContextPackRoot "OtherGuides\Afterlife_Contract_Matrix.md"
    $script:AfterlifeTurnsExamplePath = Join-Path $script:GmContextPackRoot "Examples\E_CLI_Afterlife_Turns.txt"
    $script:AfterlifeCombatGlossaryPath = Join-Path $script:GmContextPackRoot "OtherGuides\Afterlife_Combat_Terminology_Glossary.md"
    $script:InkFeatherExamplePath = Join-Path $script:GmContextPackRoot "Examples\E_CLI_Ink_Feather_Actions.txt"
    $script:AfterlifeExamplesDirective = $script:AfterlifeExamplesDirective.Replace($script:RepoRootPath, $script:GmContextPackRoot)
    $script:GmContextPackDirective = " GM session context pack is the first authority: Manifest='$($script:GmContextPackManifestPath)', Root='$($script:GmContextPackRoot)', README='$readmePath'. Bootstrap scope: read only context_pack_manifest.json and README.md. Do not open copied guides/examples during bootstrap; open large copied docs only when a per-turn, repair, or terminal-failure prompt explicitly names them."
    $script:GmDocPathDirective = " GM documentation paths are session-local and authoritative: TaskGuide='$($script:TaskGuideMainPath)', MainExample='$($script:ExampleMainPath)', MortalItemExample='$($script:MortalItemMaterializationExamplePath)', MortalResourceExample='$($script:MortalResourceMaterializationExamplePath)', EffectContract='$($script:EffectMaterializationContractPath)', EffectExample='$($script:EffectMaterializationExamplePath)', WoundContract='$($script:WoundMaterializationContractPath)', WoundTreatmentExample='$($script:WoundTreatmentExamplePath)', AfterlifeMatrix='$($script:AfterlifeMatrixPath)', AfterlifeTurns='$($script:AfterlifeTurnsExamplePath)'. Do not search repository source or other worktrees for GM docs; use these context-pack paths first."
    $script:GmCompactTemplateDirective = " Compact GM templates are first for executable shapes: Turn='$($script:CompactTurnOutputTemplatePath)', Repair='$($script:CompactValidationRepairTemplatePath)', OutputArtifactRepair='$($script:CompactOutputArtifactRepairTemplatePath)', ProgressionReport='$($script:CompactProgressionReportTemplatePath)', ActorReasoning='$($script:CompactActorReasoningTemplatePath)', MortalNpc='$($script:CompactMortalNpcTemplatePath)', MortalFaction='$($script:CompactMortalFactionTemplatePath)', MortalItem='$($script:CompactMortalItemTemplatePath)', MortalLocation='$($script:CompactMortalLocationTemplatePath)', MortalSkill='$($script:CompactMortalSkillTemplatePath)', MortalExperience='$($script:CompactMortalExperienceTemplatePath)', MortalCombat='$($script:CompactMortalCombatTemplatePath)', AfterlifeChronicle='$($script:CompactAfterlifeChronicleTemplatePath)', TempoAdvantage='$($script:CompactTempoAdvantageTemplatePath)'. Use these before opening large copied examples; open long examples only for route-specific contracts not covered by compact templates. For accepted_turn_output_artifact_repair, use OutputArtifactRepair before broad repair examples. Direct-speaking or directly addressed Mortal actors must not be excluded only because their personal name is unknown; use MortalNpc template and a stable role-based visible name when a visible actor speaks, acts, gives clues, receives a player action, or blocks/opens a route. For Mortal World training, skill unlocks, active skill use, or mastery updates, use MortalSkill template and avoid prose-only learning unless this turn is explicitly only early practice. For Mortal World XP rewards, combat rewards, level-up thresholds, or stat-allocation tests, use MortalExperience template and update game_state/player/experience.json rather than leaving rewards prose-only text. For Mortal World open combat, enemy exchanges, combat XP, active-skill combat mastery, or combat resource changes, use MortalCombat template and leave /бой useful through game_state/combat/combat_log.json plus enemies/allies when relevant."
    $script:GmCompactTemplateDirective += " If Mortal location customStates author any wound_treatment_scene_authority_v1 facility, environment, or consent row, the always-read MortalLocation directive requires '$($script:WoundMaterializationContractPath)' and '$($script:WoundTreatmentExamplePath)' before the write."
    $script:GmExperienceLessonsDirective = " Experience lessons are hints only: '$($script:GmExperienceLessonMarkdownPath)'. Use them to avoid repeated mistakes, but current validators, repair packets, and compact templates remain authoritative."
    $script:GmSafeProbeDirective = " Safe GM probes are first for bounded context questions: '$($script:GmSafeProbeMarkdownPath)'. They are read-only; if a needed fact is missing, record a missing harness surface instead of treating implementation source as normal workflow."
    $script:GmSourceFallbackDirective = " Do not read implementation code such as BookOfEternityClient/**/*.cs during normal play or validation repair; use safe GM probes, validation_repair_request.json.harnessRepairPackets, session state/control files, helper commands, and named copied GM docs instead."
    $script:GmLiveTestRubricDirective = " Live-test rubric: '$($script:GmLiveTestRubricMarkdownPath)'. When running a harness live test, tie notable observations to gm_trajectory_ledger.jsonl records and append structured notes to game_state/control/gm_live_test_notes.jsonl."
}

Invoke-GmParticipatingConsumer $GameSessionPath {
    Write-GmTurnHelperBootstrap
    Write-GmContextPack
}
$script:MortalLivingWorldDirective = " Mortal living-world assessment: on ordinary assessed Mortal turns, when a world/faction cycle is already due or newly due, read '$($script:CompactMortalLivingWorldTemplatePath)' and Examples/E_CLI_Mortal_Living_World.txt. Author the private correlated report, or complete noSignificantChange assessment; never invent events to fill a cycle. History is private client-owned; do not write it or list it in FilesModified. Use the maintained relay gm-page original.history catalogue and cursor for selective historical context. Updates-only worked DATA is not full feature acceptance."
$script:GmCompactTemplateDirective += $script:MortalLivingWorldDirective
$script:GmCompactTemplateDirective += $script:FactionMaterializationDirective
$script:MortalItemMaterializationDirective = " Mortal Item Materialization v1 is mandatory for every durable ordinary Mortal item creation, repair, transfer, stack operation, storage move, or NPC trade. Always read '$($script:CompactMortalItemTemplatePath)' first. New roots use existedId = null, one turn-unique creationRef, a complete semantic shape, all twelve materialization.sections, and exact route authority. Do not author itemId, materializationReceipt, game_state/inventory/item_identity_index.json, seals, transitions, retirement, or lineage; these are client-owned. Existing physical items bind exact itemId and preserve envelope/receipt. isCarried, currentLocationId, and currentLocationName are not placement authority and must not be authored on items. Receipt-less canonical items are invalid because the game has not shipped and no compatibility promotion exists. Open '$($script:MortalItemMaterializationExamplePath)' only when the compact template does not cover the needed route-specific worked shape."
$script:GmCompactTemplateDirective += $script:MortalItemMaterializationDirective
$script:UnifiedResourceAuthorityDirective = " Unified Resource Authority v1 is mandatory for bounded Mortal and afterlife quantities. Author only transient resourceDefinitionCreations, resourceCapacityChanges, and resourceChanges. Existing owners use exact targetId; same-turn owners use the exact targetRef supplied by their owning materializer. Capacity operations are initialize, reconfigure, suspend, resume, and retire; ordinary operations are damage, restore, spend, and gain. game_state/resources/resource_definitions.json, game_state/resources/resource_state.json, game_state/resources/resource_history.json, and game_state/resources/resource_owner_authority.json are one guarded client-owned quartet, including current/maximum, IDs, ordering, policies, history, and owner/capacity authority. Only Fresh New Game may create a missing owner-authority root; its preset/freeform Guardian and player owner after-images publish with the quartet in one deterministic coordinated resource write set and must immediately pass existing-session validation. Every existing session, including Mortal-incarnation bootstrap, fails closed on missing or stale authority without migration or self-heal. Afterlife actor-realm, conflict-side, and Shining-scope owner IDs/refs are deterministic client-owned fingerprints of stable identity seeds; identical accepted input yields identical authority and the GM never authors those IDs. There is no direct canonical write, dual write, legacy mirror, or raw fallback. Open '$($script:MortalResourceMaterializationExamplePath)' for worked Mortal shapes."
$script:UnifiedResourceAuthorityDirective += " There is no migration or compatibility fallback."
$script:GmCompactTemplateDirective += $script:UnifiedResourceAuthorityDirective
$script:EffectMaterializationDirective = " Effect Materialization v1 is mandatory whenever a source definition or active runtime effect is involved. Read '$($script:EffectMaterializationContractPath)' and use '$($script:EffectMaterializationExamplePath)' for route-specific examples. Author complete activeEffectDefinitions[] on exact current source owners and request apply/dispel/remove only through top-level effectChanges[]. Report only registered audited trigger events through top-level effectEventReports[]; for owner_critical_failure use exact mortal_action_roll evidence bound to the leading sealed d20 pool, never effectId/triggerId/post-state. The client alone owns active carriers, IDs, stacking, lifetime, index, pending requests, receipts, publication, and rollback. Never infer mechanics from prose or write legacy/direct carrier payloads."
$script:EffectMaterializationDirective += " Bounded effect/resource waves: Answer the current safe packet only. Resubmit the same complete semantic turn with receipts only for that packet; the client carries earlier-wave terminal bindings. The original candidate, mutation authority, and source authority remain immutable/client-owned; receipts provide only an allowed result and reason and never reconstruct, retarget, merge, or change protected origin."
$script:GmCompactTemplateDirective += $script:EffectMaterializationDirective
$script:WoundMaterializationDirective = "mortal_guided_terminal_heal_v1: the same owner publishes linked treat then final heal with actual effect retirement, terminal identity and declared cosmetic/independent mechanical legacies. Aggregate reduction is at most2 without heal or3 solely to reach I before final heal; at most8 legacies, one ordered allocator batch per mechanical legacy. GM narrates only actual selected results and readable aftermath, never writes legacy IDs/effects/History/witness or charges again. mortal_guided_treatment_execution_v1: only the current known confirmed physical procedure/course milestone/guaranteed selection and exact pre-GM guidedTreatmentRequest. Read immutable mortal_guided_treatment_input and turn_request.mortalTreatment; actual held d20/Fate/capability/requirements/cost is client-owned. Each course milestone needs separate confirmation after ordinary accepted wait/cleanup; TooEarly/Unsatisfied/InvalidAuthority differ. GM writes actual scene, ordinary outputs/required report and participating NPC journals, no canonical cost/wound/History, fake result/die/repair wave or new duration. v2 frozen comparison DATA is not permission; historical v1 is no current publication proof. Read full wound guide/worked example. mortal_diagnosis_execution_v1: read the explicitly declared Mortal method/check/duration/resource policy, immutable signed mortal_diagnosis_input, turn_request.mortalDiagnosis and actual pending_wound_resolutions held request. Client alone owns T0+duration=T1, terminal no-reroll procedure, complete knowledge, ordinary elapsed recovery and common publication; no extra same-turn report, invented clock write or receipt. Spiritual empty check and cycle stay separate. spiritual_shining_patient_v8: exact current living visible consenting resident or radiant_actor faction HEAD patient, no provider role/tier/service/price. Closed proposal5/shining_target_consent; client natural8/full witness, normal cleanup, separate confirmation then active8/player_to_shining_entity, retained original draw, player Healing versus patient natural tier, one safe cycle. spiritual_shining_patient_memory_v8: ordinary nonpatient residentThoughtJournalUpdates stays in private interface response ONLY for actual patient5/natural8/active8; globally fresh IDs, exact local original residents/turn, no raw roster rewrite. Resident patient ONLY spiritualResidentThoughtJournalUpdates. Radiant ONLY output spiritualShiningPatientMemory {entryId,summary,turnNumber,gmThoughtsSummary}, genuine ledger append plus current summary, never raw profile/override or resident journal. Elyara/support Brain names their actual journal. Other families ordinary routing unchanged. No GM canonical grant/request/wallet/cycle write or diagnosis rule. Read full guide/worked example.  spiritual_negotiated_provider_v1: explicit accepted provider offer compensation{kind,agreementRef,readableTerms} favor/debt/quest/allegiance/free_aid uses existing natural grant/History, normal cleanup, separate player-confirmed request4/6, same healer gate/draw/wound/cycle/C4. Shining resident{factionId,hallId} or canonical Elyara{kind:elyara_shining_hall,hallId} needs fresh exact role/life/visible locality, no public currency grant. Preserve client currencyInvariant and entire wallet, author NO inkFeatherChanges even zero/null. Proposal/ref alone creates no obligation. Read full guide/worked example; no new economy/fulfillment.  shining_faction_service_v7: exact living visible ascended healing_support resident/current faction/hall with explicit available unrestricted public currency profile may treat own wound through shared /лечить separate confirmation and existing service7. Role/view is no grant. Keep original quote/tier/draw/price, exact client-projected ordinary progression; historical materialization envelope remains immutable while current progressionHistory grows; full C4 wallet/wound/History/cycle and output-only exact resident spiritualResidentThoughtJournalUpdates memory. No GM wallet/control/roster writes or invented higher tier; negotiated agreements use only spiritual_negotiated_provider_v1; read full current guide/worked example.  elyara_current_location_v1: use ONE exact alive current Elyara profile, never home metadata or respawn. Preserve the complete client ELYARA_VISIT_V1/CHAOS_SEA_TRAVEL Action; actual discovered destination host becomes activeGuardian. One ordinary travel cycle retains natural recovery, ZERO active healing/fee; arrival requires a fresh separately confirmed quote. Same-hall safe Shining with availability=active uses existing service7 and one Shining cycle, inactive Chaos unchanged. Remote Shining/cross-realm routes are not invented. No teleport, implicit reentry/reset or GM payment/control. Read worked current-location example.  spiritual_public_service_v7: confirmed public Elyara/own wound/safe co-located Chaos or Shining; real quote and retained draw/control, one common C4 payment+wound+History+cycle, accepted failure charged once, rollback zero. No GM inkFeatherChanges/payment receipt/private grant; keep HealingV/public100 and life/current location, never resurrect. Read full current guide/worked example and author only requested graphs/report/healer reasoning.  wound_foreign_detail_v1: selected known current-Abode spiritual wound card reuses visible origin/symptoms/prognosis/recovery and exact owned effects; no hidden facts/Self History/IDs. Known routes and currently eligible diagnosis names are recommendations only; no new discovery/attempt/charge/time/repair on read. Existing actual consent-bound treatment requires separate fresh confirmation. No new GM response/price/diagnosis rule; read worked fragment.  wound_target_navigation_v1: client current-Abode /лечить selects Self-first visible target then known wound/method; public context only, no grant/draw/cycle on navigation. Receiving help selects Self patient. Closed target-only then wound_selection+confirm_wound_treatment packets; final fresh identity/locality/consent/UI lease checks. No new GM output or mechanical authority; read worked example.  spiritual_resident_help_v6: exact current-Abode resident HEALER offers private free help to player PATIENT via resident_provider_offer proposal4; actual natural record4/result6 then normal cleanup and actual player-confirmed receive_aid6 direction resident_to_player. Keep witness/source/attempt/dice, helper H versus patient natural H, one cycle/no fee/OD. Author only requested weaker PLAYER graphs and output-only resident-HEALER spiritualResidentThoughtJournalUpdates memory; keep the physical roster unchanged until owned normalization. Both actors need accurate Actor Brain and Guardian ordinary memory when progression changes it. Without the negotiated provider extension, no same-turn/raw grant, GM player confirmation, paid/combat/Shining/helpless permission. Read the resident-provider worked example and Wound_Materialization_Contract.  spiritual_resident_aid_v5: player-to-current-Abode resident uses exact typed owner/locality, earlier genuine resident_target_consent proposal3/natural result5, normal cleanup then guided confirmed aid5 player_to_resident. Preserve original dice, author only requested weaker spiritualHealingGraphs. Actor Brain memory uses output-only spiritualResidentThoughtJournalUpdates with unique current resident/turn entries; frozen roster stays unchanged until the same owner normalizes the append. Ordinary resident journal mapping stays unchanged. Read Wound_Materialization_Contract and the worked resident example. No new lifetime/fee/paid/combat/Shining permission.  Wound Materialization v1 is mandatory whenever input/turn_request.json or a current client-owned pending packet exposes a wound opportunity. Read '$($script:WoundMaterializationContractPath)'. Answer every exposed opportunity exactly once through top-level woundDecisions[] with its exact opportunityRef, without client-owned IDs. An ordinary wound is optional: choose decision='none' or decision='materialize' at an allowed severity no higher than the exposed maximum. A guaranteed opportunity requires decision='materialize' at its guaranteed severity. For these opportunity decisions, write acquisitionNarration that plainly tells the player a created wound was received and can be inspected; reread the full response before completion so the narration agrees with the decision. Wounds and effects are separate: never substitute effectChanges[] for a wound, never embed ordinary effect payloads in a wound decision, and never write direct or legacy wound carriers. Wound repair transport: every wound_materialization_repair packet requires candidateKind, exactly construct_wound, repair_wound, author_alternative_treatment, or narrate_acquisition. Missing or mismatched tags fail; there is no tagless reader. Construction/narration uses requiredResponseShape.woundDecisions[0].proposal.correctOnly and repeats display.acquisitionNarration verbatim. Alternative authoring uses requiredResponseShape.woundTreatmentAuthorings[0].route.correctOnly and requiredResponseShape.woundTreatmentAuthorings[0].diagnosisPath.correctOnly, with immutable authoringRequestRef and decision=author. Preserve every non-offending sibling and ordered array position; replace invalid required values, omit unknown fields, and append a missing route reveal only when explicitly requested, preserving its entire old prefix. A non-offending null diagnosisPath remains explicit null. Recipe base/correctOnly objects are instructions, not submitted route members. NeedsAnotherRepair is local staged progress only: refresh the privately bound rejected draft and its fingerprint before another bounded repair; never reuse the old packet for a changed draft. Public transport cannot reconstruct private alternative repair authority: there is no live alternative repair adapter. Do not fabricate an accepted command, receipt, operation key, wound identity, or canonical/evidence seal from this example. Alternative treatment adds no acquisitionNarration obligation; it does not describe receiving a new wound. A valid decline has two explicit null payloads and no repair work; correction cannot switch author to decline. Same-scene Mortal joint severity repair: answer only the current client-issued construct_wound packet for the same turn. Keep the complete scene, opportunityRef, materialize decision, acquisitionNarration, every non-offending proposal field, sibling and array position unchanged; correct only the permitted severity leaf. After client publication consumes the public wound draft, keep the exact accepted narrative_response.json including timestamp and formatting; do not recreate the consumed draft. Changed output is held for recovery, not silently normalized or reaccepted. A III-to-II correction is an example, not a new severity rule: the current sealed opportunity and packet determine the allowed range. Preserve valid unrelated submitted world-time and progression report content; after the client consumes a matching report, do not recreate it on a retry. The client owns the retained confirmed treatment, private retry state, mechanical publication, progression acknowledgement, story and cleanup; the GM supplies no replacement command, claim, receipt, seal or lifecycle acknowledgement. An active training, level-up or new-QTE task cannot be cleared or skipped to force this bounded repair contour; retain the task and answer the actual repair or refusal rather than adding unrelated mechanical work. For a newly selected joint wave the client freezes interface_updates.json once before mechanical publication; preserve that client-published interface image on continuation, including timestamp and formatting. The client may finish an already computed interface publication after interruption without asking the GM to repeat it. If the client reports a frozen interface error, the same operation remains held: do not rewrite the response, delete private pending files or repeatedly resubmit it to force recomputation; follow only a new explicit client-owned recovery or whole-operation cancellation. The GM authors no interface-result record or protocol version, and a retained older wave stays on its existing client-selected route. wound_history_view_v1: /раны показывает только активные раны; отдельное действие История заживших ран (/раны история, /wounds history) читает известные зажившие записи текущего царства, Активные раны возвращает к списку. /лечить не добавляет History. Чтение/возврат/закрытие не создают бросок, попытку, плату, цикл мира или repair; неизвестные аргументы — локальная ошибка. Клиент перечитывает текущие DATA, не посылай GM-ответ или новую форму терминальной History ради просмотра. shining_faction_healer_invariant_v1: every current faction including hidden/weakened/leaderless needs one exact unique living primary healing_support resident with complete Shining profile and integer HealingI-V. Revealed roster must expose a valid living healer. ONLY historical broken/dissolved exempt; keep records and all existing authority/history checks. Never default/create/resurrect a healer or forge lifecycle to pass; raw/post validation rejects missing/private-only healer. Read current guide and retained-history example. shining_healer_role_v1: use the existing residentRole=healing_support plus the exact visible Shining resident profile with integer HealingI-V and complete materialization. Role is not public service/access/price; never manufacture a healer or default tier. Read the current guide and focused roster example. shining_healer_access_view_v1: faction inspection displays only exact current public service declarations, never private conditions or access authority. Feather tariffs require explicit currency and H>=W. Treatment needs a fresh separately confirmed public service7 quote or an accepted spiritual_negotiated_provider_v1 offer; no treatment button or client-owned command may be authored from the view alone. shining_current_hall_v1: currentHallId is optional canonical locality DATA. When present it is one exact nonempty identifier matching exactly ONE halls[].hallId; no aliases or alternate key casing. Missing means unresolved locality. Preserve its presence and value from authenticated PRE-TURN state in every ordinary GM turn; progressionProcessingReport, treatment, political/trade closure and Source of Light do NOT grant hall movement or coordinate addition/removal. Never infer, select, trim or reset it. No new hall-travel route is introduced. spiritual_diagnosis_execution_v1: a distinct separately confirmed H0-V spiritual diagnose requires every current declared requirement and exact empty check. It guarantees the complete declared knowledge delta, has zero diagnostic roll/OD/Feathers/items/cost and precedes one REQUIRED complete nonempty ordinary natural suffix in the same owner/cycle/common publication. Respect schema1 spiritual_diagnosis_request and schema9 selection; author only the supplied progression report, destination graphs and ordinary actor memory. No patient-only response channels, raw wound/History/result writes, fake severity V, empty suffix or invented condition store. Read spiritual_diagnosis_canonical_requirements_v1 in the current wound guide and worked example: eight exact source-backed conditions, realm-owned schema1 spiritual_diagnosis_facility/environment/consent in current Abode/hall customStates, no aid/compensation alias; all fresh source and validated common-output checks remain. Mortal procedural execution remains separate."
$script:GmCompactTemplateDirective += $script:WoundMaterializationDirective

$script:LastRepairRequestWrite = [datetime]::MinValue
$script:LastRepairRequestDeferredInput = $null
$script:LastTerminalProtocolFailureWrite = [datetime]::MinValue
$script:BridgeAutoStartAttempted = $false

function New-DefaultGmWorkerBridgeProfiles {
    $runner = 'BookOfEternityClient/Launcher/gm_worker_cli_runner.ps1'
    $codexWorker = 'codex exec -m gpt-5.6-terra -c model_reasoning_effort=high --dangerously-bypass-approvals-and-sandbox --skip-git-repo-check -'

    return @(
        [ordered]@{
            workerId = "validation_repair_codex"
            displayName = "Codex validation repair"
            launchCommand = "powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File `"$runner`" -AgentCommand `"$codexWorker`" -TimeoutSeconds 180"
            role = "validation-repair"
            enabled = $false
            launchVisibility = "hidden"
            timeoutSeconds = 210
            maxConcurrentTasks = 1
            permissions = [ordered]@{
                taskTypes = @("validation-repair")
                readPaths = @("game_state/**", "lore/**", "input/**", "ready/**")
                proposalWritePaths = @("game_state/**", "lore/**", "ready/**")
                proposalOnly = $false
                requiresValidation = $true
            }
        },
        [ordered]@{
            workerId = "narrative_draft_codex"
            displayName = "Codex narrative drafter"
            launchCommand = "powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File `"$runner`" -AgentCommand `"$codexWorker`" -TimeoutSeconds 120"
            role = "narrative-draft"
            enabled = $false
            launchVisibility = "hidden"
            timeoutSeconds = 150
            maxConcurrentTasks = 1
            permissions = [ordered]@{
                taskTypes = @("narrative-draft")
                readPaths = @("game_state/**", "lore/**", "Rules/**", "TaskGuides/**")
                proposalWritePaths = @()
                proposalOnly = $true
                requiresValidation = $false
            }
        },
        [ordered]@{
            workerId = "analysis_codex"
            displayName = "Codex analysis worker"
            launchCommand = "powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File `"$runner`" -AgentCommand `"$codexWorker`" -TimeoutSeconds 120"
            role = "analysis"
            enabled = $false
            launchVisibility = "hidden"
            timeoutSeconds = 150
            maxConcurrentTasks = 1
            permissions = [ordered]@{
                taskTypes = @("analysis")
                readPaths = @("game_state/**", "lore/**", "Rules/**", "TaskGuides/**")
                proposalWritePaths = @()
                proposalOnly = $true
                requiresValidation = $false
            }
        },
        [ordered]@{
            workerId = "guardian_abode_content_codex"
            displayName = "Codex Guardian/Abode content author"
            launchCommand = "powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File `"$runner`" -AgentCommand `"$codexWorker`" -TimeoutSeconds 120"
            role = "guardian-abode-content"
            enabled = $false
            launchVisibility = "hidden"
            timeoutSeconds = 150
            maxConcurrentTasks = 1
            permissions = [ordered]@{
                taskTypes = @("guardian-abode-content")
                readPaths = @("game_state/meta/guardians.json", "game_state/meta/guardian_projects.json", "game_state/meta/guardian_abode_residents.json", "game_state/meta/abode_power_journal.json", "game_state/meta/chaos_sea_guardian_politics.json", "game_state/meta/afterlife_chronicles.json", "game_state/control/system_guardian_attraction.json", "game_state/control/afterlife_return_guard.json", "game_state/control/progression_schedule.json", "OtherGuides/Afterlife_Contract_Matrix.md", "Examples/E_CLI_Afterlife_Turns.txt")
                proposalWritePaths = @()
                proposalOnly = $true
                requiresValidation = $false
            }
        },
        [ordered]@{
            workerId = "soul_content_codex"
            displayName = "Codex soul content author"
            launchCommand = "powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File `"$runner`" -AgentCommand `"$codexWorker`" -TimeoutSeconds 120"
            role = "soul-content"
            enabled = $false
            launchVisibility = "hidden"
            timeoutSeconds = 150
            maxConcurrentTasks = 1
            permissions = [ordered]@{
                taskTypes = @("soul-content")
                readPaths = @("game_state/meta/soul_state.json", "game_state/meta/afterlife_chronicles.json", "game_state/meta/afterlife_global_flags.json", "game_state/control/progression_schedule.json", "game_state/control/pending_dice_state.json", "OtherGuides/Afterlife_Contract_Matrix.md", "Examples/E_CLI_Afterlife_Turns.txt")
                proposalWritePaths = @()
                proposalOnly = $true
                requiresValidation = $false
            }
        },
        [ordered]@{
            workerId = "inventory_content_codex"
            displayName = "Codex inventory content author"
            launchCommand = "powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File `"$runner`" -AgentCommand `"$codexWorker`" -TimeoutSeconds 120"
            role = "inventory-content"
            enabled = $false
            launchVisibility = "hidden"
            timeoutSeconds = 150
            maxConcurrentTasks = 1
            permissions = [ordered]@{
                taskTypes = @("inventory-content")
                readPaths = @("game_state/core/**", "game_state/inventory/**", "game_state/world/**", "game_state/skills/**", "lore/**", "Rules/**", "TaskGuides/**")
                proposalWritePaths = @()
                proposalOnly = $true
                requiresValidation = $false
            }
        },
        [ordered]@{
            workerId = "skill_content_codex"
            displayName = "Codex skill content author"
            launchCommand = "powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File `"$runner`" -AgentCommand `"$codexWorker`" -TimeoutSeconds 120"
            role = "skill-content"
            enabled = $false
            launchVisibility = "hidden"
            timeoutSeconds = 150
            maxConcurrentTasks = 1
            permissions = [ordered]@{
                taskTypes = @("skill-content")
                readPaths = @("game_state/core/**", "game_state/player/**", "game_state/skills/**", "game_state/combat/**", "game_state/world/**", "lore/**", "Rules/**", "TaskGuides/**")
                proposalWritePaths = @()
                proposalOnly = $true
                requiresValidation = $false
            }
        },
        [ordered]@{
            workerId = "npc_content_codex"
            displayName = "Codex NPC content author"
            launchCommand = "powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File `"$runner`" -AgentCommand `"$codexWorker`" -TimeoutSeconds 120"
            role = "npc-content"
            enabled = $false
            launchVisibility = "hidden"
            timeoutSeconds = 150
            maxConcurrentTasks = 1
            permissions = [ordered]@{
                taskTypes = @("npc-content")
                readPaths = @("game_state/core/**", "game_state/npcs/**", "game_state/factions/**", "game_state/quests/**", "game_state/world/**", "lore/**", "Rules/**", "TaskGuides/**")
                proposalWritePaths = @()
                proposalOnly = $true
                requiresValidation = $false
            }
        }
    )
}

function Convert-RetiredCodexLaunchDefaults {
    param([object]$Config)

    $retiredModel = 'gpt-5' + '.5'
    $currentMain = 'codex -m gpt-5.6-terra -c model_reasoning_effort=high --dangerously-bypass-approvals-and-sandbox'
    $retiredMainQuoted = "codex -m $retiredModel -c model_reasoning_effort=`"high`" --dangerously-bypass-approvals-and-sandbox"
    $retiredMainUnquoted = "codex -m $retiredModel -c model_reasoning_effort=high --dangerously-bypass-approvals-and-sandbox"

    if ($Config.GmCliLaunchCommand -ceq $retiredMainQuoted -or $Config.GmCliLaunchCommand -ceq $retiredMainUnquoted) {
        $Config.GmCliLaunchCommand = $currentMain
    }

    $currentWorker = 'codex exec -m gpt-5.6-terra -c model_reasoning_effort=high --dangerously-bypass-approvals-and-sandbox --skip-git-repo-check -'
    $retiredWorkerQuoted = "codex exec -m $retiredModel -c model_reasoning_effort=`"high`" --dangerously-bypass-approvals-and-sandbox --skip-git-repo-check -"
    $retiredWorkerEscapedQuoted = $retiredWorkerQuoted.Replace('"', '\"')
    $retiredWorkerUnquoted = "codex exec -m $retiredModel -c model_reasoning_effort=high --dangerously-bypass-approvals-and-sandbox --skip-git-repo-check -"

    $runner = 'BookOfEternityClient/Launcher/gm_worker_cli_runner.ps1'
    $standardWorkerIds = @(
        'analysis_codex',
        'guardian_abode_content_codex',
        'inventory_content_codex',
        'narrative_draft_codex',
        'npc_content_codex',
        'skill_content_codex',
        'soul_content_codex'
    )

    foreach ($profile in @($Config.GmWorkerBridgeProfiles)) {
        if ($null -eq $profile -or [string]::IsNullOrWhiteSpace([string]$profile.LaunchCommand)) {
            continue
        }

        $workerId = [string]$profile.WorkerId
        $runnerTimeout = if ($workerId -ceq 'validation_repair_codex') {
            180
        } elseif ($standardWorkerIds -ccontains $workerId) {
            120
        } else {
            $null
        }
        if ($null -eq $runnerTimeout) {
            continue
        }

        $currentLaunch = "powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File `"$runner`" -AgentCommand `"$currentWorker`" -TimeoutSeconds $runnerTimeout"
        $retiredQuotedLaunch = "powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File `"$runner`" -AgentCommand `"$retiredWorkerEscapedQuoted`" -TimeoutSeconds $runnerTimeout"
        $retiredUnquotedLaunch = "powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File `"$runner`" -AgentCommand `"$retiredWorkerUnquoted`" -TimeoutSeconds $runnerTimeout"
        if ($profile.LaunchCommand -ceq $retiredQuotedLaunch -or $profile.LaunchCommand -ceq $retiredUnquotedLaunch) {
            $profile.LaunchCommand = $currentLaunch
        }
    }

    return $Config
}

function Get-GameConfig {
    $configPath = Join-Path $GameSessionPath "config.json"
    $defaults = [ordered]@{
        GmBridgeEnabled = $true
        GmBridgeBackend = "ConPTYBridge"
        GmCliLaunchCommand = 'codex -m gpt-5.6-terra -c model_reasoning_effort=high --dangerously-bypass-approvals-and-sandbox'
        GmBridgeShellWorkingDirectory = ""
        GmBridgeAutoStart = $false
        GmBridgePipeNameOverride = ""
        GmWorkerBridgeProfiles = New-DefaultGmWorkerBridgeProfiles
    }

    if (!(Test-GmDaemonPath $configPath)) {
        return [pscustomobject]$defaults
    }

    try {
        $loaded = Get-GmDaemonText $configPath | ConvertFrom-Json
        foreach ($key in @($defaults.Keys)) {
            if ($null -eq $loaded.$key) {
                $loaded | Add-Member -NotePropertyName $key -NotePropertyValue $defaults[$key] -Force
            }
        }

        return (Convert-RetiredCodexLaunchDefaults -Config $loaded)
    }
    catch {
        Assert-GmNotDaemonReadFailure $_
        return [pscustomobject]$defaults
    }
}

function Get-GmBridgeStatus {
    if (!(Test-GmDaemonPath $BridgeStatusFile)) {
        return $null
    }

    try {
        $status = Get-GmDaemonText $BridgeStatusFile | ConvertFrom-Json
        if ($null -eq $status.helperPid) {
            return $status
        }

        try {
            $null = Get-Process -Id ([int]$status.helperPid) -ErrorAction Stop
            return $status
        }
        catch {
        Assert-GmNotDaemonReadFailure $_
            # PID liveness is diagnostic; it never authorizes canonical deletion.
            return $null
        }
    }
    catch {
        Assert-GmNotDaemonReadFailure $_
        return $null
    }
}

function Ensure-GmBridgeStarted {
    $config = Get-GameConfig
    if (-not $config.GmBridgeEnabled -or $config.GmBridgeBackend -notin @('ConPTYBridge','OwnedTerminal')) {
        return
    }

    if (-not $config.GmBridgeAutoStart -or $script:BridgeAutoStartAttempted) {
        return
    }

    $script:BridgeAutoStartAttempted = $true

    if (!(Test-Path $BridgeControlScript)) {
        Write-Log "  -> GM bridge control script not found. Auto-start skipped." -Level "WARN" -Color Yellow
        return
    }

    try {
        & $BridgeControlScript start-bridge -SessionPath $GameSessionPath | Out-Null
        Write-Log "  -> Requested GM bridge auto-start" -Color DarkGray
    }
    catch {
        Assert-GmNotDaemonReadFailure $_
        Write-Log "  -> GM bridge auto-start failed: $_" -Level "WARN" -Color Yellow
    }
}

function Refresh-GmBridgeReadiness {
    if (!(Test-Path $BridgeControlScript)) {
        return $null
    }

    $stopwatch = [System.Diagnostics.Stopwatch]::StartNew()
    try {
        $responseJson = (& $BridgeControlScript diagnostics -SessionPath $GameSessionPath) -join "`n"
        if ([string]::IsNullOrWhiteSpace($responseJson)) {
            Write-Log "  -> GM bridge readiness refresh via diagnostics returned an empty response." -Level "WARN" -Color Yellow
            return $null
        }

        $response = $responseJson | ConvertFrom-Json
        $stopwatch.Stop()
        $state = if ($null -ne $response.status -and $response.status.state) { [string]$response.status.state } else { "<unknown>" }
        $ready = $false
        if ($null -ne $response.status -and $null -ne $response.status.ready) {
            $ready = [bool]$response.status.ready
        }

        Write-Log "  -> GM bridge readiness refresh via diagnostics: ready=$ready state=$state elapsedMs=$($stopwatch.ElapsedMilliseconds)" -Color DarkGray
        return $response.status
    }
    catch {
        Assert-GmNotDaemonReadFailure $_
        $stopwatch.Stop()
        Write-Log "  -> GM bridge readiness refresh via diagnostics failed after $($stopwatch.ElapsedMilliseconds)ms: $_" -Level "WARN" -Color Yellow
        return $null
    }
}

function Get-GmBridgeDiagnosticsSnapshot {
    $config = Get-GameConfig
    if (-not $config.GmBridgeEnabled -or $config.GmBridgeBackend -notin @('ConPTYBridge','OwnedTerminal')) {
        return $null
    }

    if (!(Test-Path $BridgeControlScript)) {
        return $null
    }

    try {
        $responseJson = (& $BridgeControlScript diagnostics -SessionPath $GameSessionPath) -join "`n"
        if ([string]::IsNullOrWhiteSpace($responseJson)) {
            return $null
        }

        return $responseJson | ConvertFrom-Json
    }
    catch {
        Assert-GmNotDaemonReadFailure $_
        Write-Log "  -> GM bridge idle-terminal diagnostics failed: $_" -Level "WARN" -Color Yellow
        return $null
    }
}

function Test-GmBridgeDiagnosticsIndicatesActiveCodexWork {
    param([string]$Text)

    if ([string]::IsNullOrWhiteSpace($Text)) {
        return $false
    }

    $normalized = $Text.Replace([char]0x00A0, ' ')
    return $normalized.IndexOf("Working", [System.StringComparison]::OrdinalIgnoreCase) -ge 0 -and
        $normalized.IndexOf("esc to interrupt", [System.StringComparison]::OrdinalIgnoreCase) -ge 0
}

function Test-GmBridgeReturnedIdleWithoutTerminalSignal {
    param(
        [int]$ElapsedSeconds,
        [int]$MinimumElapsedSeconds = 30
    )

    if ($ElapsedSeconds -lt $MinimumElapsedSeconds) {
        return $false
    }

    $snapshot = Get-GmBridgeDiagnosticsSnapshot
    if ($null -eq $snapshot) {
        return $false
    }

    $ready = $false
    if ($null -ne $snapshot.status -and $null -ne $snapshot.status.ready) {
        $ready = [bool]$snapshot.status.ready
    }

    $visibleScreenText = if ($null -ne $snapshot.diagnostics -and $null -ne $snapshot.diagnostics.visibleScreenText) {
        [string]$snapshot.diagnostics.visibleScreenText
    } else {
        ""
    }

    $recentOutputTail = if ($null -ne $snapshot.diagnostics -and $null -ne $snapshot.diagnostics.recentOutputTail) {
        [string]$snapshot.diagnostics.recentOutputTail
    } else {
        ""
    }

    $combinedOutput = $visibleScreenText + "`n" + $recentOutputTail
    if (Test-GmBridgeDiagnosticsIndicatesActiveCodexWork -Text $visibleScreenText) {
        return $false
    }

    $hasCodexIdlePrompt =
        $combinedOutput.IndexOf("› Implement {feature}", [System.StringComparison]::Ordinal) -ge 0 -or
        $combinedOutput.IndexOf("> Implement {feature}", [System.StringComparison]::Ordinal) -ge 0 -or
        $combinedOutput.IndexOf("› Write tests for @filename", [System.StringComparison]::Ordinal) -ge 0 -or
        $combinedOutput.IndexOf("> Write tests for @filename", [System.StringComparison]::Ordinal) -ge 0

    return ($ready -and $hasCodexIdlePrompt)
}

function ConvertTo-GmSessionRelativePath {
    param([string]$FullName)
    return ConvertTo-GmDaemonRelativePath $FullName
}

function Test-GmTerminalPayloadCandidatePath {
    param([string]$RelativePath)

    if ([string]::IsNullOrWhiteSpace($RelativePath)) {
        return $false
    }

    $normalized = if([IO.Path]::DirectorySeparatorChar -eq '\'){$RelativePath.Replace('\','/')}else{$RelativePath}
    if ($normalized.EndsWith(".tmp", [System.StringComparison]::OrdinalIgnoreCase)) {
        return $false
    }

    if ($normalized.StartsWith("game_state/control/", [System.StringComparison]::OrdinalIgnoreCase)) {
        return $false
    }

    return $normalized.StartsWith("output/", [System.StringComparison]::OrdinalIgnoreCase) -or
        $normalized.StartsWith("game_state/", [System.StringComparison]::OrdinalIgnoreCase) -or
        $normalized.StartsWith("lore/", [System.StringComparison]::OrdinalIgnoreCase)
}

function Get-GmTerminalPayloadFileSnapshot {
    $snapshot=New-GmDaemonPathMap
    $batch=Get-GmDaemonTerminalProgress
    foreach($file in $batch.files){
        if($null -eq $file -or @($file.PSObject.Properties).Count -ne 3 -or
            $file.path -isnot [string] -or -not (Test-GmTerminalPayloadCandidatePath $file.path) -or
            $file.path -cne (ConvertTo-GmDaemonRelativePath $file.path) -or $snapshot.ContainsKey($file.path) -or
            ($file.length -isnot [int] -and $file.length -isnot [long]) -or $file.length -lt 0 -or
            ($file.lastWriteUtcTicks -isnot [int] -and $file.lastWriteUtcTicks -isnot [long]) -or
            $file.lastWriteUtcTicks -lt 0 -or $file.lastWriteUtcTicks -gt [datetime]::MaxValue.Ticks){
            throw (New-GmDaemonReadFailure 'Invalid terminal progress file metadata.' $null)
        }
        $snapshot.Add($file.path,"$($file.lastWriteUtcTicks):$($file.length)")
    }
    return $snapshot
}

function New-GmOutputWithoutTerminalWatchState {
    return @{
        baseline = Get-GmTerminalPayloadFileSnapshot
        firstPayloadElapsed = -1
        lastProgressElapsed = 0
        lastChangeSignature = ""
        lastChangedFiles = @()
    }
}

function Test-GmOutputWithoutTerminalSignal {
    param(
        [int]$ElapsedSeconds,
        [hashtable]$WatchState,
        [int]$MinimumElapsedSeconds = $script:OutputWithoutTerminalMinimumSeconds,
        [int]$NoProgressSeconds = $script:OutputWithoutTerminalNoProgressSeconds
    )

    if ($null -eq $WatchState) {
        $WatchState = New-GmOutputWithoutTerminalWatchState
    }

    $baseline = if ($WatchState.ContainsKey("baseline") -and $null -ne $WatchState.baseline) { $WatchState.baseline } else { @{} }
    $current = Get-GmTerminalPayloadFileSnapshot
    $changedFiles = @()

    foreach ($key in @($current.Keys | Sort-Object)) {
        if (-not $baseline.ContainsKey($key) -or [string]$baseline[$key] -ne [string]$current[$key]) {
            $changedFiles += [string]$key
        }
    }

    $changeSignature = ($changedFiles | ForEach-Object { "$_=$($current[$_])" }) -join "|"
    if ($changedFiles.Count -gt 0 -and [string]$WatchState.lastChangeSignature -ne $changeSignature) {
        $WatchState.lastChangeSignature = $changeSignature
        $WatchState.lastProgressElapsed = $ElapsedSeconds
        $WatchState.lastChangedFiles = @($changedFiles)
        if (-not $WatchState.ContainsKey("firstPayloadElapsed") -or [int]$WatchState.firstPayloadElapsed -lt 0) {
            $WatchState.firstPayloadElapsed = $ElapsedSeconds
        }
    }

    $bridgeOutputVersion = -1
    $bridgeOutputChanged = $false
    $bridgeSnapshot = Get-GmBridgeDiagnosticsSnapshot
    if ($null -ne $bridgeSnapshot -and
        $null -ne $bridgeSnapshot.diagnostics -and
        $null -ne $bridgeSnapshot.diagnostics.outputVersion) {
        $bridgeOutputVersion = [int]$bridgeSnapshot.diagnostics.outputVersion
        $bridgeOutputChanged = -not $WatchState.ContainsKey("lastBridgeOutputVersion") -or
            [int]$WatchState.lastBridgeOutputVersion -ne $bridgeOutputVersion
        if ($bridgeOutputChanged) {
            $WatchState.lastBridgeOutputVersion = $bridgeOutputVersion
            $WatchState.lastProgressElapsed = $ElapsedSeconds
        }
    }

    $firstPayloadElapsed = if ($WatchState.ContainsKey("firstPayloadElapsed")) { [int]$WatchState.firstPayloadElapsed } else { -1 }
    $lastProgressElapsed = if ($WatchState.ContainsKey("lastProgressElapsed")) { [int]$WatchState.lastProgressElapsed } else { $ElapsedSeconds }
    $payloadAgeSeconds = if ($firstPayloadElapsed -ge 0) { [Math]::Max(0, $ElapsedSeconds - $firstPayloadElapsed) } else { 0 }
    $noProgressElapsed = [Math]::Max(0, $ElapsedSeconds - $lastProgressElapsed)
    $isStalled = (
        $changedFiles.Count -gt 0 -and
        $ElapsedSeconds -ge $MinimumElapsedSeconds -and
        $payloadAgeSeconds -ge $NoProgressSeconds -and
        $noProgressElapsed -ge $NoProgressSeconds
    )

    return [pscustomobject]([ordered]@{
        isStalled = $isStalled
        harnessSource = "gm_output_without_terminal_signal"
        elapsedSeconds = $ElapsedSeconds
        minimumElapsedSeconds = $MinimumElapsedSeconds
        noProgressSeconds = $NoProgressSeconds
        payloadAgeSeconds = $payloadAgeSeconds
        noProgressElapsedSeconds = $noProgressElapsed
        bridgeOutputVersion = $bridgeOutputVersion
        bridgeOutputChanged = $bridgeOutputChanged
        changedFileCount = $changedFiles.Count
        changedFiles = @($changedFiles | Select-Object -First 40)
    })
}

function Test-GmBridgeArtifactWritingIntent {
    param([string]$Text)

    if ([string]::IsNullOrWhiteSpace($Text)) {
        return $false
    }

    return $Text.IndexOf("Complete-BoeTurn", [System.StringComparison]::OrdinalIgnoreCase) -ge 0 -or
        $Text.IndexOf("ready/turn_complete.json", [System.StringComparison]::OrdinalIgnoreCase) -ge 0 -or
        $Text.IndexOf("turn artifacts", [System.StringComparison]::OrdinalIgnoreCase) -ge 0 -or
        $Text.IndexOf("accepted-turn artifacts", [System.StringComparison]::OrdinalIgnoreCase) -ge 0 -or
        $Text.IndexOf("writing the", [System.StringComparison]::OrdinalIgnoreCase) -ge 0 -or
        $Text.IndexOf("write the", [System.StringComparison]::OrdinalIgnoreCase) -ge 0 -or
        $Text.IndexOf("emit Complete-BoeTurn", [System.StringComparison]::OrdinalIgnoreCase) -ge 0
}

function Test-GmBridgeArtifactWritingStall {
    param(
        [int]$ElapsedSeconds,
        [hashtable]$WatchState,
        [int]$MinimumElapsedSeconds = $script:ArtifactWritingStallMinimumSeconds,
        [int]$NoProgressSeconds = $script:ArtifactWritingStallNoProgressSeconds
    )

    if ($null -eq $WatchState) {
        $WatchState = @{}
    }

    $snapshot = Get-GmBridgeDiagnosticsSnapshot
    if ($null -eq $snapshot) {
        return $null
    }

    $ready = $false
    $state = "<unknown>"
    if ($null -ne $snapshot.status) {
        if ($null -ne $snapshot.status.ready) {
            $ready = [bool]$snapshot.status.ready
        }
        if ($snapshot.status.state) {
            $state = [string]$snapshot.status.state
        }
    }

    $outputVersion = -1
    if ($null -ne $snapshot.diagnostics -and $null -ne $snapshot.diagnostics.outputVersion) {
        $outputVersion = [int]$snapshot.diagnostics.outputVersion
    }

    if (-not $WatchState.ContainsKey("lastOutputVersion") -or [int]$WatchState.lastOutputVersion -ne $outputVersion) {
        $WatchState.lastOutputVersion = $outputVersion
        $WatchState.lastProgressElapsed = $ElapsedSeconds
    }

    $visibleScreenText = if ($null -ne $snapshot.diagnostics -and $null -ne $snapshot.diagnostics.visibleScreenText) {
        [string]$snapshot.diagnostics.visibleScreenText
    } else {
        ""
    }

    $recentOutputTail = if ($null -ne $snapshot.diagnostics -and $null -ne $snapshot.diagnostics.recentOutputTail) {
        [string]$snapshot.diagnostics.recentOutputTail
    } else {
        ""
    }

    # The raw tail survives screen clears and may contain our echoed request.
    # Historical instructions are diagnostics, not current artifact-writing intent.
    $hasArtifactIntent = Test-GmBridgeArtifactWritingIntent -Text $visibleScreenText

    if ($hasArtifactIntent -and -not $WatchState.ContainsKey("firstArtifactIntentElapsed")) {
        $WatchState.firstArtifactIntentElapsed = $ElapsedSeconds
    }

    $lastProgressElapsed = if ($WatchState.ContainsKey("lastProgressElapsed")) { [int]$WatchState.lastProgressElapsed } else { $ElapsedSeconds }
    $firstArtifactIntentElapsed = if ($WatchState.ContainsKey("firstArtifactIntentElapsed")) { [int]$WatchState.firstArtifactIntentElapsed } else { -1 }
    $noProgressElapsed = [Math]::Max(0, $ElapsedSeconds - $lastProgressElapsed)
    $artifactIntentAgeSeconds = if ($firstArtifactIntentElapsed -ge 0) { [Math]::Max(0, $ElapsedSeconds - $firstArtifactIntentElapsed) } else { 0 }
    $isStalled = (
        -not $ready -and
        $hasArtifactIntent -and
        $ElapsedSeconds -ge $MinimumElapsedSeconds -and
        $noProgressElapsed -ge $NoProgressSeconds -and
        $artifactIntentAgeSeconds -ge $NoProgressSeconds
    )

    return [pscustomobject]([ordered]@{
        isStalled = $isStalled
        harnessSource = "gm_bridge_artifact_write_stall"
        state = $state
        ready = $ready
        elapsedSeconds = $ElapsedSeconds
        minimumElapsedSeconds = $MinimumElapsedSeconds
        noProgressSeconds = $NoProgressSeconds
        noProgressElapsedSeconds = $noProgressElapsed
        artifactIntentAgeSeconds = $artifactIntentAgeSeconds
        outputVersion = $outputVersion
        visibleScreenText = $visibleScreenText
        recentOutputTail = $recentOutputTail
    })
}

function ConvertTo-GmValidationRepairTargetPath {
    param([string]$Path)

    if ([string]::IsNullOrWhiteSpace($Path)) {
        return ""
    }

    $normalized = $Path.Trim().Replace("\", "/")
    $match = [regex]::Match($normalized, "([A-Za-z0-9_\-./]+\.json)")
    if (-not $match.Success) {
        return ""
    }

    return $match.Groups[1].Value.TrimStart(".", "/")
}

function Get-GmValidationRepairTargetFiles {
    param([object]$RepairRequest)

    $targets = [System.Collections.Generic.List[string]]::new()

    foreach ($packetCollectionName in @("harnessRepairPackets", "repairPackets")) {
        $packetCollection = $RepairRequest.PSObject.Properties[$packetCollectionName]
        if ($null -eq $packetCollection -or $null -eq $packetCollection.Value) {
            continue
        }

        foreach ($packet in @($packetCollection.Value)) {
            if ($null -ne $packet.targetFiles) {
                foreach ($targetFile in @($packet.targetFiles)) {
                    $target = ConvertTo-GmValidationRepairTargetPath -Path ([string]$targetFile)
                    if ($target) { $targets.Add($target) }
                }
            }
        }
    }

    if ($null -ne $RepairRequest.errors) {
        foreach ($err in @($RepairRequest.errors)) {
            foreach ($fieldName in @("path", "filePath")) {
                $field = $err.PSObject.Properties[$fieldName]
                if ($null -ne $field -and $null -ne $field.Value) {
                    $target = ConvertTo-GmValidationRepairTargetPath -Path ([string]$field.Value)
                    if ($target) { $targets.Add($target) }
                }
            }
        }
    }

    if ($targets.Count -eq 0) {
        $targets.Add("output/narrative_response.json")
        $targets.Add("output/debug_logs.json")
    }

    return @($targets | Select-Object -Unique)
}

function Get-GmValidationRepairTargetSnapshot {
    param([string[]]$TargetFiles)
    $snapshot=New-GmDaemonPathMap
    $paths=@($TargetFiles|ForEach-Object{ConvertTo-GmValidationRepairTargetPath -Path $_}|Where-Object{$_})
    $batch=Get-GmDaemonSnapshot -Paths $paths
    foreach($file in $batch.files){
        $snapshot[$file.path]=if($file.kind -ceq 'Missing'){'<missing>'}elseif($file.kind -ceq 'File'){"$(([datetime]$file.lastWriteTimeUtc).Ticks):$([Convert]::FromBase64String([string]$file.bytes).LongLength)"}else{throw (New-GmDaemonReadFailure 'Repair target is not a regular file.' $null)}
    }
    return $snapshot
}

function ConvertTo-GmValidationRepairSnapshotSignature {
    param([object]$Snapshot)

    return (($Snapshot.GetEnumerator() | Sort-Object Key | ForEach-Object { "$($_.Key)=$($_.Value)" }) -join "|")
}

function New-GmValidationRepairArtifactWatchState {
    param(
        [object]$RepairRequest,
        [string]$DispatchStatus,
        $TerminalWaitIdentity = $null
    )

    $targetFiles = @(Get-GmValidationRepairTargetFiles -RepairRequest $RepairRequest)
    # An exact sent Linux repair already has its own terminal wait
    # identity. Its first separately admitted watch read defines the
    # baseline; keep the prior baseline for other launch paths.
    $signature = if ($TerminalWaitIdentity) { $null } else {
        ConvertTo-GmValidationRepairSnapshotSignature -Snapshot (Get-GmValidationRepairTargetSnapshot -TargetFiles $targetFiles)
    }
    $now = (Get-Date).ToUniversalTime()
    return @{
        request = $RepairRequest
        dispatchStatus = $DispatchStatus
        startedAtUtc = $now
        lastProgressUtc = $now
        targetFiles = $targetFiles
        # First admitted progress observation establishes the baseline. Do
        # not open an optional snapshot just after dispatch while the
        # actual repair response can already transfer ownership.
        lastSnapshotSignature = $signature
        terminalWaitIdentity = $TerminalWaitIdentity
    }
}

function Get-GmValidationRepairWatchCorrelation {
    param([object]$RepairRequest)

    if ($null -eq $RepairRequest) {
        return ""
    }

    $sessionId = if ($RepairRequest.sessionId) { [string]$RepairRequest.sessionId } else { "" }
    $requestId = if ($RepairRequest.requestId) { [string]$RepairRequest.requestId } else { "" }
    $turnNumber = if ($null -ne $RepairRequest.turnNumber) { [string]$RepairRequest.turnNumber } else { "" }
    $attempt = if ($null -ne $RepairRequest.revalidationAttempt) { [string]$RepairRequest.revalidationAttempt } else { "" }
    return "$sessionId|$requestId|$turnNumber|$attempt"
}

function Test-GmValidationRepairWatchStillCurrent {
    param([hashtable]$WatchState)

    if ($null -eq $WatchState) {
        return $false
    }

    try {
        # One admitted read distinguishes Missing from present bytes.
        # A second existence/text open could cross the client's repair
        # retirement and turn a lawful observation into a stale command.
        $current = Read-GmPromptPending -Path $RepairRequestFile -AllowMissing
        if ($null -eq $current) { return $false }
        if ($WatchState.terminalWaitIdentity -and
            $current.Observation.generation -cne $WatchState.terminalWaitIdentity.generation) {
            # A fresh, admitted replacement is not the watched owner,
            # even if its logical repair correlation was reused.
            return $false
        }
        $currentRepairRequest = $current.Request
    }
    catch {
        Assert-GmNotDaemonReadFailure $_
        return $false
    }

    $watchedCorrelation = Get-GmValidationRepairWatchCorrelation -RepairRequest $WatchState.request
    $currentCorrelation = Get-GmValidationRepairWatchCorrelation -RepairRequest $currentRepairRequest
    return -not [string]::IsNullOrWhiteSpace($watchedCorrelation) -and
        [string]::Equals($watchedCorrelation, $currentCorrelation, [System.StringComparison]::Ordinal)
}

function Test-GmValidationRepairArtifactWritingStall {
    param(
        [hashtable]$WatchState,
        [int]$MinimumElapsedSeconds = $script:ValidationRepairArtifactStallMinimumSeconds,
        [int]$NoProgressSeconds = $script:ValidationRepairArtifactStallNoProgressSeconds
    )

    if ($null -eq $WatchState) {
        return $null
    }

    $readyPath = Join-Path $ControlDir "validation_repair_ready.json"
    if (Test-GmDaemonPath $readyPath) {
        return [pscustomobject]([ordered]@{
            isStalled = $false
            completed = $true
            harnessSource = "gm_validation_repair_artifact_stall"
        })
    }

    $targetFiles = @($WatchState.targetFiles)
    $bridgeSnapshot = Get-GmBridgeDiagnosticsSnapshot
    $bridgeOutputVersion = -1
    if ($null -ne $bridgeSnapshot -and
        $null -ne $bridgeSnapshot.diagnostics -and
        $null -ne $bridgeSnapshot.diagnostics.outputVersion) {
        $bridgeOutputVersion = [int]$bridgeSnapshot.diagnostics.outputVersion
    }

    $snapshot = Get-GmValidationRepairTargetSnapshot -TargetFiles $targetFiles
    $signature = ConvertTo-GmValidationRepairSnapshotSignature -Snapshot $snapshot
    $now = (Get-Date).ToUniversalTime()
    $targetSnapshotChanged = [string]$WatchState.lastSnapshotSignature -ne $signature
    $bridgeOutputChanged = -not $WatchState.ContainsKey("lastBridgeOutputVersion") -or
        [int]$WatchState.lastBridgeOutputVersion -ne $bridgeOutputVersion

    if ($targetSnapshotChanged -or $bridgeOutputChanged -or $WatchState.ContainsKey('deferredDue')) {
        $WatchState.lastSnapshotSignature = $signature
        $WatchState.lastBridgeOutputVersion = $bridgeOutputVersion
        # Time without an admitted observation is not evidence of a
        # stall. Start the new observed no-progress interval only now.
        $WatchState.lastProgressUtc = $now
    }

    $elapsedSeconds = [int][Math]::Floor(($now - [datetime]$WatchState.startedAtUtc).TotalSeconds)
    $noProgressElapsed = [int][Math]::Floor(($now - [datetime]$WatchState.lastProgressUtc).TotalSeconds)
    $isStalled = (
        $targetFiles.Count -gt 0 -and
        $elapsedSeconds -ge $MinimumElapsedSeconds -and
        $noProgressElapsed -ge $NoProgressSeconds
    )

    return [pscustomobject]([ordered]@{
        isStalled = $isStalled
        completed = $false
        harnessSource = "gm_validation_repair_artifact_stall"
        elapsedSeconds = $elapsedSeconds
        minimumElapsedSeconds = $MinimumElapsedSeconds
        noProgressSeconds = $NoProgressSeconds
        noProgressElapsedSeconds = $noProgressElapsed
        dispatchStatus = [string]$WatchState.dispatchStatus
        bridgeOutputVersion = $bridgeOutputVersion
        targetFiles = @($targetFiles)
        currentSnapshot = $snapshot
    })
}

# One repair-specific adapter to the existing original terminal snapshot and
# close proof. It only records a typed, exact, pre-publication read refusal;
# it gives neither permission to read nor permission to replay a command.
function Set-GmRepairWatchHandoffProof {
    param($Failure, $Watch, $WaitIdentity)
    $context = $global:BoeMainOperationContext
    $handoff = $Failure.Exception.Data['GmTerminalProcessingHandoff']
    if ($script:LinuxDaemonGuard -and $WaitIdentity -and $Watch -and
        [object]::ReferenceEquals($Watch, $script:ActiveValidationRepairWatch) -and
        (Test-GmDaemonReadFailure $Failure) -and
        $context -and !$context.closed -and !$context.lost -and !$context.publicationUncertain -and
        $context.originalClose -and $handoff.scope -ceq 'post-dispatch-snapshot' -and
        $handoff.actionId -ceq $Watch.request.requestId -and
        $handoff.actionId -ceq $WaitIdentity.actionId -and
        $handoff.generation -ceq $WaitIdentity.generation -and
        $handoff.generation -ceq $context.originalClose.identity.generationId) {
        $Failure.Exception.Data['GmRepairWatchHandoffOriginalProjection'] = $context.originalClose
        $Failure.Exception.Data['GmRepairWatchHandoffCorrelation'] = Get-GmValidationRepairWatchCorrelation -RepairRequest $Watch.request
    }
}

function Test-GmRepairWatchClosedHandoff {
    param($Failure, $Watch)
    $data = $Failure.Exception.Data
    $original = $data['GmRepairWatchHandoffOriginalProjection']
    return $script:LinuxDaemonGuard -and $Watch -and
        [object]::ReferenceEquals($Watch, $script:ActiveValidationRepairWatch) -and
        $Watch.terminalWaitIdentity -and $original -and
        $data['GmRepairWatchHandoffCorrelation'] -ceq (Get-GmValidationRepairWatchCorrelation -RepairRequest $Watch.request) -and
        (Test-GmClosedOriginalDeferral -FailureData $data -Original $original -SessionPath $GameSessionPath -Outcome 1)
}

function Set-GmRepairWatchPacedDeferral {
    param($Watch, $Failure, [bool]$BeforeBody = $false)
    $delay = Get-GmNextContentionDelayMilliseconds $Watch.deferredDelay
    $Watch.deferredDelay = $delay
    $Watch.deferredDue = (Get-GmContentionClockMilliseconds) + $delay
    Write-GmOperationDiagnostic $(if($BeforeBody){'daemon-repair-watch-before-body-deferred'}else{'daemon-repair-watch-terminal-handoff-deferred'}) $Failure
}

function Watch-ActiveValidationRepairProgress {
    $watch = $script:ActiveValidationRepairWatch
    if ($null -eq $watch) { return }
    if ($watch.ContainsKey('deferredDue') -and
        (Get-GmContentionClockMilliseconds) -lt $watch.deferredDue) { return }

    $ownsConsumer = $null -eq $global:BoeMainOperationContext
    $admission = @{ BodyStarted = $false }
    try {
        Invoke-GmParticipatingConsumer $GameSessionPath {
            $admission.BodyStarted = $true
            Watch-ActiveValidationRepairProgressCore
        } -RepairWait
    }
    catch {
        $beforeBody = $ownsConsumer -and !$admission.BodyStarted -and (Test-GmBrowserPhaseDeferral $_)
        $closedHandoff = $ownsConsumer -and $admission.BodyStarted -and (Test-GmRepairWatchClosedHandoff $_ $watch)
        # Before-body refusal has no admitted read. An already admitted
        # optional observation can defer only after its exact participant
        # positively closes as Failed. No absence, completion or stall
        # evidence, and no acceptance, follows from either refusal.
        if ($script:LinuxDaemonGuard -and [object]::ReferenceEquals($watch, $script:ActiveValidationRepairWatch) -and
            $watch.terminalWaitIdentity -and ($beforeBody -or $closedHandoff)) {
            Set-GmRepairWatchPacedDeferral $watch $_ -BeforeBody $beforeBody
            return
        }
        throw
    }
}

function Watch-ActiveValidationRepairProgressCore {
    $watch = $script:ActiveValidationRepairWatch
    if ($null -eq $watch) { return }

    # Same original post-dispatch snapshot marker used by terminal
    # observation, scoped only to read-only work before any stall action.
    $gmTerminalWaitIdentity = $watch.terminalWaitIdentity
    try {
        if (-not (Test-GmValidationRepairWatchStillCurrent -WatchState $watch)) {
            Write-Log "  Active validation repair request disappeared or changed; clearing artifact watch." -Level "INFO" -Color DarkGray
            $script:ActiveValidationRepairWatch = $null
            return
        }
        $stall = Test-GmValidationRepairArtifactWritingStall -WatchState $watch
    }
    catch {
        Set-GmRepairWatchHandoffProof $_ $watch $gmTerminalWaitIdentity
        throw
    }
    finally { $gmTerminalWaitIdentity = $null }

    # A fresh admitted observation ends the prior advisory backoff. Stall
    # timers remain tied to actual progress rather than a denied read.
    [void]$watch.Remove('deferredDue')
    [void]$watch.Remove('deferredDelay')
    if ($null -eq $stall) {
        return
    }

    if ($stall.completed) {
        $script:ActiveValidationRepairWatch = $null
        return
    }

    if (-not $stall.isStalled) {
        return
    }

    Write-Log "  Validation repair appears stalled without target artifact progress; stopping GM bridge." -Level "ERROR" -Color Red
    [void](Write-DaemonJsonFileBestEffort -Path $ValidationRepairArtifactStallReportFile -Payload $stall -Depth 10)
    $repairRequest = $script:ActiveValidationRepairWatch.request
    $cleanup = Stop-GmBridgeAfterTurnTimeout -TurnRequest $repairRequest -ElapsedSeconds ([int]$stall.elapsedSeconds) -Reason "gm_validation_repair_artifact_stall"
    $stall | Add-Member -NotePropertyName bridgeCleanup -NotePropertyValue $cleanup -Force
    [void](Write-DaemonJsonFileBestEffort -Path $ValidationRepairArtifactStallReportFile -Payload $stall -Depth 10)
    $repairAttempts = if ($repairRequest.revalidationAttempt) { [int]$repairRequest.revalidationAttempt } else { 1 }
    Write-GmTrajectoryRecord `
        -Kind "repair" `
        -Mode "validation_repair" `
        -RequestObject $repairRequest `
        -Dispatch (New-GmDispatchDiagnostics -Status "gm_validation_repair_artifact_stall" -Attempts 0 -BusyRetries 0 -Timeout $true) `
        -ValidationStatus "rejected" `
        -IssueKinds (Get-GmTrajectoryIssueKinds -RequestObject $repairRequest) `
        -RepairPacketRefs (Get-GmTrajectoryRepairPacketRefs -RequestObject $repairRequest) `
        -ValidationDiagnostics (Get-GmTrajectoryValidationDiagnostics -RequestObject $repairRequest) `
        -RepairPacketDiagnostics (Get-GmTrajectoryRepairPacketDiagnostics -RequestObject $repairRequest) `
        -RepairAttempts $repairAttempts `
        -RepairStatus "stalled" `
        -MissingHarnessTool "gm_validation_repair_artifact_stall"
    $script:ActiveValidationRepairWatch = $null
}

function Stop-GmBridgeAfterTurnTimeout {
    param(
        [psobject]$TurnRequest,
        [int]$ElapsedSeconds,
        [string]$Reason = "gm_turn_timeout"
    )

    $cleanup = [ordered]@{
        status = "not_attempted"
        reason = $Reason
        sessionId = if ($TurnRequest.sessionId) { [string]$TurnRequest.sessionId } else { "" }
        requestId = if ($TurnRequest.requestId) { [string]$TurnRequest.requestId } else { "" }
        turnNumber = if ($null -ne $TurnRequest.turnNumber) { [int]$TurnRequest.turnNumber } else { -1 }
        elapsedSeconds = $ElapsedSeconds
        timestamp = (Get-Date).ToUniversalTime().ToString("o")
        bridgeCommand = "shutdown-bridge"
        ok = $false
        fallbackUsed = $false
        processIds = @()
        stoppedProcessIds = @()
        remainingProcessIds = @()
        error = ""
    }

    $script:EstablishedTimeoutDiagnostic = $cleanup
    Close-GmParticipatingBeforeStop

    if (!(Test-Path $BridgeControlScript)) {
        $cleanup.status = "bridge-control-missing"
        $cleanup.error = "GM bridge control script not found."
        [void](Write-DaemonJsonFileBestEffort -Path $TimeoutBridgeCleanupFile -Payload $cleanup -Depth 8)
        Write-Log "  -> GM bridge timeout cleanup skipped: control script missing." -Level "WARN" -Color Yellow
        return [pscustomobject]$cleanup
    }

    try {
        $responseJson = (& $BridgeControlScript shutdown-bridge -SessionPath $GameSessionPath) -join "`n"
        if ([string]::IsNullOrWhiteSpace($responseJson)) {
            $cleanup.status = "empty-response"
            $cleanup.error = "shutdown-bridge returned an empty response."
        }
        else {
            $response = $responseJson | ConvertFrom-Json
            $cleanup.status = if ($response.status) { [string]$response.status } else { "shutdown-response" }
            $cleanup.ok = if ($null -ne $response.ok) { [bool]$response.ok } else { $false }
            $cleanup.fallbackUsed = if ($null -ne $response.fallbackUsed) { [bool]$response.fallbackUsed } else { $false }
            $cleanup.processIds = if ($null -ne $response.processIds) { @($response.processIds) } else { @() }
            $cleanup.stoppedProcessIds = if ($null -ne $response.stoppedProcessIds) { @($response.stoppedProcessIds) } else { @() }
            $cleanup.remainingProcessIds = if ($null -ne $response.remainingProcessIds) { @($response.remainingProcessIds) } else { @() }
            if ($response.error) {
                $cleanup.error = [string]$response.error
            }
        }
    }
    catch {
        Assert-GmNotDaemonReadFailure $_
        $cleanup.status = "shutdown-failed"
        $cleanup.error = $_.Exception.Message
    }
    finally {
        $script:BridgeAutoStartAttempted = $false
        [void](Write-DaemonJsonFileBestEffort -Path $TimeoutBridgeCleanupFile -Payload $cleanup -Depth 8)
    }

    $remainingCount = @($cleanup.remainingProcessIds).Count
    $stoppedCount = @($cleanup.stoppedProcessIds).Count
    Write-Log "  -> GM bridge timeout cleanup: status=$($cleanup.status) ok=$($cleanup.ok) stopped=$stoppedCount remaining=$remainingCount" -Color DarkGray
    return [pscustomobject]$cleanup
}

function Read-GmPromptPending {
    param([string]$Path, [switch]$AllowMissing)
    $file=Get-GmDaemonFileObservation $Path
    if($AllowMissing -and $file.kind -ceq 'Missing'){return $null}
    if($file.kind -cne 'File'){throw (New-GmDaemonReadFailure 'Pending daemon file is absent or not regular.' $null)}
    $bytes=[Convert]::FromBase64String([string]$file.bytes)
    [pscustomobject]@{Hash=([string]$file.hash).ToUpperInvariant();Observation=$file;LastWriteTimeUtc=[datetime]$file.lastWriteTimeUtc;
        Request=([Text.Encoding]::UTF8.GetString($bytes).TrimStart([char]0xFEFF) | ConvertFrom-Json)}
}

function Test-GmPromptSourceCurrent {
    param([string]$Path, [string]$Hash)
    if (-not $Path) { return $true }
    try { return [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData((Get-GmDaemonFileBytes $Path))) -ceq $Hash }
    catch {
        Assert-GmNotDaemonReadFailure $_; return $false }
}

function Get-GmPromptContentHash {
    param([object]$Payload)
    $prefix = if ($Payload.appendEnter) { "1`n" } else { "0`n" }
    return [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($prefix + [string]$Payload.text)))
}

function New-GmPromptOperation {
    param([string]$Message, [string]$PendingPath = '', [string]$OperationKind = 'turn', [string]$OperationRevision = 'live', [string]$ExpectedSourceHash = '', [switch]$LookupFrozen)
    # Only the already observed hash may look up a quarantine. Such a result
    # can refuse replay, never authorize it or mint another operation.
    if ($LookupFrozen -and (!$PendingPath -or !$ExpectedSourceHash)) { return $null }
    $sourceHash = ''
    if ($PendingPath) {
        $sourceHash = if ($ExpectedSourceHash) { $ExpectedSourceHash } else { (Read-GmPromptPending $PendingPath).Hash }
        if (!$LookupFrozen -and !(Test-GmPromptSourceCurrent $PendingPath $sourceHash)) { return $null }
    }
    $key = $OperationKind + '|' + $OperationRevision + '|' + $PendingPath + '|' + $sourceHash
    if (-not $PendingPath) { $key += '|' + [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($Message))) }
    if ($null -eq $script:GmPromptOperations) { $script:GmPromptOperations = @{} }
    if ($script:GmPromptOperations.ContainsKey($key)) { return $script:GmPromptOperations[$key] }
    if ($LookupFrozen) { return $null }
    $status = Get-GmBridgeStatus
    if (-not $status -or [string]::IsNullOrWhiteSpace([string]$status.inputBindingId)) { return $null }
    $operation = [pscustomobject]@{
        PayloadJson = ([ordered]@{ command='dispatchPrompt'; operationId=[guid]::NewGuid().ToString('N');
            operationKind=$OperationKind; operationRevision=$OperationRevision; inputBindingId=[string]$status.inputBindingId;
            text=$Message; appendEnter=$true } | ConvertTo-Json -Depth 6 -Compress)
        PendingPath=$PendingPath; SourceHash=$sourceHash; LastDelivery=$null; MayHaveReached=$false
        OrdinaryDeferredClosePending=$false; DeferredInputClosePending=$false
    }
    # A live owner retains all possibly delivered identities. Overflow never evicts or rebinds them.
    if ($script:GmPromptOperations.Count -ge 256) { return $null }
    $script:GmPromptOperations[$key] = $operation
    return $operation
}

function New-GmPromptDelivery {
    param([object]$Operation, [string]$Disposition, [string]$Reason)
    $p = if ($Operation) { $Operation.PayloadJson | ConvertFrom-Json } else { $null }
    return [pscustomobject]@{ operationId=[string]$p.operationId; operationKind=[string]$p.operationKind;
        operationRevision=[string]$p.operationRevision; inputBindingId=[string]$p.inputBindingId;
        contentHash=(Get-GmPromptContentHash $p); disposition=$Disposition; phase='terminal'; reason=$Reason }
}

function Test-GmPromptDeliveryIdentity {
    param([object]$Operation, [object]$Delivery)
    $p = $Operation.PayloadJson | ConvertFrom-Json
    return $Delivery -and $Delivery.operationId -ceq $p.operationId -and $Delivery.operationKind -ceq $p.operationKind -and
        $Delivery.operationRevision -ceq $p.operationRevision -and $Delivery.inputBindingId -ceq $p.inputBindingId -and
        $Delivery.contentHash -ceq (Get-GmPromptContentHash $p)
}

function Invoke-GmPromptControl {
    param([object]$Operation, [string]$Command = 'dispatchPrompt')
    $payload = $Operation.PayloadJson | ConvertFrom-Json
    $payload.command = $Command
    $json = $payload | ConvertTo-Json -Depth 6 -Compress
    try {
        # No transport exception proves zero input after invoking a launcher. Never automatically replay it.
        if ($Command -eq 'dispatchPrompt') { $Operation.MayHaveReached = $true }
        $raw = & $BridgeControlScript dispatch-operation $json -SessionPath $GameSessionPath
        $response = ($raw -join "`n") | ConvertFrom-Json
        if (-not (Test-GmPromptDeliveryIdentity $Operation $response.promptDelivery)) { throw 'Mismatched prompt delivery identity.' }
        if ($response.promptDelivery.disposition -ceq 'not-written' -and $response.promptDelivery.phase -cne 'terminal') {
            # Reject this before source-replacement handling can trust a
            # purported zero-write reply from a still-running phase.
            return (New-GmPromptDelivery $Operation 'unknown-outcome' 'nonterminal-zero-write-reply')
        }
        return $response.promptDelivery
    }
    catch {
        Assert-GmNotDaemonReadFailure $_; return (New-GmPromptDelivery $Operation 'unknown-outcome' 'launcher-or-transport-ambiguous') }
}

function Send-ToGmBridge {
    param([string]$Message, [switch]$AllowNotReady, [object]$Operation)
    if ($Operation -and $Operation.LastDelivery -and $Operation.LastDelivery.disposition -cne 'not-written') {
        return $Operation.LastDelivery
    }
    $config = Get-GameConfig
    if (-not $config.GmBridgeEnabled -or $config.GmBridgeBackend -notin @('ConPTYBridge','OwnedTerminal')) {
        if (!$Operation) { return $null }
        if (!$Operation.LastDelivery -and $Operation.MayHaveReached) {
            return (New-GmPromptDelivery $Operation 'unknown-outcome' 'original-bridge-unavailable')
        }
        return (New-GmPromptDelivery $Operation 'not-written' 'original-bridge-unavailable')
    }
    Ensure-GmBridgeStarted
    if (-not $Operation) { $Operation = New-GmPromptOperation -Message $Message -OperationKind 'automatic' }
    if (-not $Operation) { return (New-GmPromptDelivery $null 'not-written' 'retention-full') }
    if ($script:GmPromptInputPaused) { return (New-GmPromptDelivery $Operation 'unknown-outcome' 'automatic-input-paused') }
    if ($Operation.LastDelivery -and $Operation.LastDelivery.disposition -ne 'not-written') { return $Operation.LastDelivery }
    if (!(Test-Path $BridgeControlScript)) { return (New-GmPromptDelivery $Operation 'not-written' 'control-missing') }
    # Dormant AllowNotReady uses this same operation; it cannot bypass the bridge's positive idle/draft check.
    $delivery = Invoke-GmPromptControl -Operation $Operation
    $Operation.LastDelivery = $delivery
    if ($delivery.disposition -in @('draft-uncertain','unknown-outcome') -or -not $delivery.disposition) { $script:GmPromptInputPaused = $true }
    return $delivery
}

function Write-Log {
    param([string]$Message, [string]$Level = "INFO", [ConsoleColor]$Color = [ConsoleColor]::White)
    $timestamp = Get-Date -Format "HH:mm:ss"
    $logLine = "[$timestamp][$Level] $Message"
    Write-Host $logLine -ForegroundColor $Color
    if ($LogFile) {
        if ($script:LinuxDaemonGuard) {
            try { $script:LinuxDaemonGuard.Validate() }
            catch { [Console]::Error.WriteLine($logLine); return }
        }
        try {
            $relativeLog=[IO.Path]::GetRelativePath([IO.Path]::GetFullPath($GameSessionPath),[IO.Path]::GetFullPath($LogFile)).Replace("\","/")
            if ($relativeLog.StartsWith("../") -or [IO.Path]::IsPathRooted($relativeLog)) { Add-Content -LiteralPath $LogFile -Value $logLine -Encoding UTF8 -ErrorAction SilentlyContinue }
            else { Write-GmCanonicalText -SessionPath $GameSessionPath -Path $LogFile -Value $logLine -Append }
        } catch {
        Assert-GmNotDaemonReadFailure $_ }
    }
}

function Test-DaemonProcessAlive {
    param([object]$ProcessId)

    if ($null -eq $ProcessId) {
        return $false
    }

    $pidValue = 0
    if (-not [int]::TryParse([string]$ProcessId, [ref]$pidValue)) {
        return $false
    }

    try {
        $null = Get-Process -Id $pidValue -ErrorAction Stop
        return $true
    }
    catch {
        Assert-GmNotDaemonReadFailure $_
        return $false
    }
}

function Read-DaemonStatus {
    if (!(Test-GmDaemonPath $DaemonStatusFile)) {
        return $null
    }

    try {
        return Get-GmDaemonText $DaemonStatusFile | ConvertFrom-Json
    }
    catch {
        Assert-GmNotDaemonReadFailure $_
        return $null
    }
}

function New-DaemonErrorPayload {
    param(
        [object]$ErrorRecord,
        [string]$Phase = "unknown"
    )

    $exception = if ($null -ne $ErrorRecord.Exception) { $ErrorRecord.Exception } else { $null }
    $invocation = if ($null -ne $ErrorRecord.InvocationInfo) { $ErrorRecord.InvocationInfo } else { $null }

    $payload = [ordered]@{
        phase = $Phase
        occurredAtUtc = (Get-Date).ToUniversalTime().ToString("o")
        message = if ($null -ne $exception) { [string]$exception.Message } else { [string]$ErrorRecord }
        type = if ($null -ne $exception) { $exception.GetType().FullName } else { "" }
        category = if ($null -ne $ErrorRecord.CategoryInfo) { [string]$ErrorRecord.CategoryInfo } else { "" }
        scriptStackTrace = if ($null -ne $ErrorRecord.ScriptStackTrace) { [string]$ErrorRecord.ScriptStackTrace } else { "" }
    }

    if ($null -ne $invocation) {
        $payload.invocation = [ordered]@{
            scriptName = [string]$invocation.ScriptName
            scriptLineNumber = $invocation.ScriptLineNumber
            offsetInLine = $invocation.OffsetInLine
            line = [string]$invocation.Line
        }
    }

    return $payload
}

function Write-DaemonJsonFileBestEffort {
    param([string]$Path,[object]$Payload,[int]$Depth=8)
    try {
        Write-GmCanonicalText -SessionPath $GameSessionPath -Path $Path -Value ($Payload | ConvertTo-Json -Depth $Depth)
        return $true
    } catch {
        Assert-GmNotDaemonReadFailure $_
        # Bounded volatile diagnostics survive a closed/lost operation. They are
        # not another canonical writer and cannot authorize continuation.
        $script:LastUnpublishedDaemonDiagnostic = [pscustomobject]@{path=$Path;payload=$Payload}
        return $false
    }
}

function Write-DaemonFatalReport {
    param(
        [object]$ErrorRecord,
        [string]$Phase = "fatal"
    )

    if ($script:LinuxDaemonGuard) {
        try { $script:LinuxDaemonGuard.Validate() }
        catch { [Console]::Error.WriteLine('Daemon singleton ownership lost; fatal diagnostic retained on stderr only.'); return }
    }

    $payload = [ordered]@{
        status = "failed"
        pid = $PID
        sessionPath = $GameSessionPath
        command = $script:DaemonCommandLine
        turnCount = $script:TurnCount
        errorCount = $script:ErrorCount
        error = (New-DaemonErrorPayload -ErrorRecord $ErrorRecord -Phase $Phase)
    }

    [void](Write-DaemonJsonFileBestEffort -Path $DaemonFatalErrorFile -Payload $payload -Depth 8)
}

function Write-DaemonStatus {
    param(
        [string]$Status = "running",
        [object]$FatalError = $null,
        [string]$Reason = "",
        [Nullable[int]]$CurrentTurnNumber = $null,
        [Nullable[int]]$TurnElapsedSeconds = $null,
        [string]$IdleGeneration,
        [switch]$ReturnActiveDiagnosticResult
    )

    $payload = [ordered]@{
        status = $Status
        pid = $PID
        sessionPath = $GameSessionPath
        startedAtUtc = $script:StartTime.ToUniversalTime().ToString("o")
        heartbeatAtUtc = (Get-Date).ToUniversalTime().ToString("o")
        command = $script:DaemonCommandLine
        turnTimeoutSeconds = $TurnTimeout
        turnCount = $script:TurnCount
        errorCount = $script:ErrorCount
    }

    if (-not [string]::IsNullOrWhiteSpace($Reason)) {
        $payload.reason = $Reason
    }

    if ($null -ne $CurrentTurnNumber) {
        $payload.currentTurnNumber = $CurrentTurnNumber
    }

    if ($null -ne $TurnElapsedSeconds) {
        $payload.turnElapsedSeconds = $TurnElapsedSeconds
    }

    if ($null -ne $script:DaemonLastLoopError) {
        $payload.lastLoopError = $script:DaemonLastLoopError
    }

    if ($null -ne $FatalError) {
        $payload.fatalError = New-DaemonErrorPayload -ErrorRecord $FatalError -Phase "fatal"
    }

    if ($script:LinuxDaemonGuard) {
        if ($IdleGeneration) { return Write-LinuxGmDaemonStatus $payload -IdleGeneration $IdleGeneration }
        if ($Status -cin @('running','processing')) {
            $published = Write-LinuxGmDaemonStatus $payload -OptionalActive
            if ($ReturnActiveDiagnosticResult) { return $published }
            return
        }
        Write-LinuxGmDaemonStatus $payload
        return
    }
    [void](Write-DaemonJsonFileBestEffort -Path $DaemonStatusFile -Payload $payload -Depth 8)
}

function Assert-SingleDaemonInstance {
    if ($script:LinuxDaemonGuard) { $script:LinuxDaemonGuard.Validate(); return }
    $status = Read-DaemonStatus
    if ($null -ne $status -and $null -ne $status.pid) {
        $pidValue = 0
        if ([int]::TryParse([string]$status.pid, [ref]$pidValue) -and $pidValue -ne $PID -and (Test-DaemonProcessAlive -ProcessId $pidValue)) {
            throw "GM daemon already running for this game_session (pid=$pidValue, sessionPath=$($status.sessionPath), startedAtUtc=$($status.startedAtUtc), heartbeatAtUtc=$($status.heartbeatAtUtc)). Stop that process before starting another daemon for this session. Status file: $DaemonStatusFile"
        }
    }

    Write-DaemonStatus -Status "running"
}

function Update-DaemonHeartbeat {
    param($IdleObservation)
    $nowUtc = (Get-Date).ToUniversalTime()
    if ($null -ne $IdleObservation) {
        if ($IdleObservation.deferred) { return }
        $statusExists = $IdleObservation.statusExists
    } elseif ($script:LinuxDaemonGuard) {
        try {
            $statusExists = Invoke-GmParticipatingConsumer $GameSessionPath { Test-GmDaemonPath $DaemonStatusFile } -IdleHeartbeat
        } catch {
            if ($_.Exception.Data['GmIdleHeartbeatDeferred'] -eq $true) { return }
            throw
        }
    } else {
        $statusExists = Test-GmDaemonPath $DaemonStatusFile
    }
    if ($statusExists -and ($nowUtc - $script:DaemonLastHeartbeatUtc).TotalSeconds -lt 5) { return }
    $reason = if (!$statusExists) { 'status_file_missing' } else { '' }
    if ($script:LinuxDaemonGuard -and $null -ne $IdleObservation) {
        if ($IdleObservation.generation -cnotmatch '^[0-9a-f]{32}$') { throw 'Idle daemon heartbeat has no observed generation.' }
        if (Write-DaemonStatus -Status 'running' -Reason $reason -IdleGeneration $IdleObservation.generation) {
            $script:DaemonLastHeartbeatUtc = $nowUtc
        }
        return
    }
    $script:DaemonLastHeartbeatUtc = $nowUtc
    Write-DaemonStatus -Status 'running' -Reason $reason
}

function Update-DaemonProcessingHeartbeat {
    param(
        [int]$TurnNumber,
        [int]$ElapsedSeconds
    )

    $nowUtc = (Get-Date).ToUniversalTime()
    if ((Test-GmDaemonPath $DaemonStatusFile) -and ($nowUtc - $script:DaemonLastHeartbeatUtc).TotalSeconds -lt 5) {
        return
    }

    if ($script:LinuxDaemonGuard) {
        if (Write-DaemonStatus -Status 'processing' -Reason 'turn_processing_waiting' -CurrentTurnNumber $TurnNumber -TurnElapsedSeconds $ElapsedSeconds -ReturnActiveDiagnosticResult) {
            $script:DaemonLastHeartbeatUtc = $nowUtc
        }
        return
    }
    $script:DaemonLastHeartbeatUtc = $nowUtc
    Write-DaemonStatus -Status "processing" -Reason "turn_processing_waiting" -CurrentTurnNumber $TurnNumber -TurnElapsedSeconds $ElapsedSeconds
}

function New-GmDispatchDiagnostics {
    param(
        [string]$Status = "not_dispatched",
        [int]$Attempts = 0,
        [int]$BusyRetries = 0,
        [bool]$Timeout = $false
    )

    return [pscustomobject]@{
        Status = $Status
        Attempts = $Attempts
        BusyRetries = $BusyRetries
        Timeout = $Timeout
    }
}

function ConvertTo-GmTrajectoryRealm {
    param([string]$Realm)

    if ([string]::IsNullOrWhiteSpace($Realm)) {
        return "Unknown"
    }

    $normalized = $Realm.Trim()
    if ([string]::Equals($normalized, "Chaos Sea", [System.StringComparison]::OrdinalIgnoreCase) -or
        [string]::Equals($normalized, "Море Хаоса", [System.StringComparison]::OrdinalIgnoreCase)) {
        return "ChaosSea"
    }

    if ([string]::Equals($normalized, "Shining Abode", [System.StringComparison]::OrdinalIgnoreCase) -or
        [string]::Equals($normalized, "Сияющая Обитель", [System.StringComparison]::OrdinalIgnoreCase)) {
        return "ShiningAbode"
    }

    if ([string]::Equals($normalized, "Mortal World", [System.StringComparison]::OrdinalIgnoreCase) -or
        [string]::Equals($normalized, "MortalWorld", [System.StringComparison]::OrdinalIgnoreCase) -or
        [string]::Equals($normalized, "Смертный мир", [System.StringComparison]::OrdinalIgnoreCase)) {
        return "MortalWorld"
    }

    return "Unknown"
}

function New-GmTrajectoryRealmResolution {
    param(
        [string]$Realm,
        [string]$Source,
        [string]$RawValue = "",
        [string]$Reason = ""
    )

    return [ordered]@{
        realm = $Realm
        source = $Source
        rawValue = $RawValue
        reason = $Reason
    }
}

function Get-GmTrajectorySoulStateRealmCandidate {
    $soulStatePath = Join-Path $GameSessionPath "game_state\meta\soul_state.json"
    if (!(Test-GmDaemonPath $soulStatePath)) {
        return $null
    }

    try {
        $soulState = Get-GmDaemonText $soulStatePath | ConvertFrom-Json
        if ($null -ne $soulState.currentRealm -and -not [string]::IsNullOrWhiteSpace([string]$soulState.currentRealm)) {
            return [pscustomobject]@{
                Source = "soul_state.currentRealm"
                RawValue = [string]$soulState.currentRealm
            }
        }
    }
    catch {
        Assert-GmNotDaemonReadFailure $_
        return [pscustomobject]@{
            Source = "soul_state.currentRealm"
            RawValue = ""
            ReadError = $true
        }
    }

    return $null
}

function Get-GmTrajectoryRealmResolution {
    param([object]$RequestObject)

    $candidates = @()
    if ($null -ne $RequestObject.currentRealm -and -not [string]::IsNullOrWhiteSpace([string]$RequestObject.currentRealm)) {
        $candidates += [pscustomobject]@{
            Source = "turn_request.currentRealm"
            RawValue = [string]$RequestObject.currentRealm
        }
    }

    if ($null -ne $RequestObject.progressionControl -and
        $null -ne $RequestObject.progressionControl.currentRealm -and
        -not [string]::IsNullOrWhiteSpace([string]$RequestObject.progressionControl.currentRealm)) {
        $candidates += [pscustomobject]@{
            Source = "turn_request.progressionControl.currentRealm"
            RawValue = [string]$RequestObject.progressionControl.currentRealm
        }
    }

    $soulCandidate = Get-GmTrajectorySoulStateRealmCandidate
    if ($null -ne $soulCandidate) {
        $candidates += $soulCandidate
    }

    foreach ($candidate in @($candidates)) {
        if ($candidate.ReadError) {
            continue
        }

        $realm = ConvertTo-GmTrajectoryRealm ([string]$candidate.RawValue)
        if ($realm -ne "Unknown") {
            return New-GmTrajectoryRealmResolution `
                -Realm $realm `
                -Source ([string]$candidate.Source) `
                -RawValue ([string]$candidate.RawValue)
        }
    }

    $readErrorCandidate = @($candidates | Where-Object { $_.ReadError } | Select-Object -First 1)
    if ($readErrorCandidate.Count -gt 0) {
        return New-GmTrajectoryRealmResolution `
            -Realm "Unknown" `
            -Source ([string]$readErrorCandidate[0].Source) `
            -Reason "unreadable_current_realm"
    }

    $unrecognizedCandidate = @($candidates | Select-Object -First 1)
    if ($unrecognizedCandidate.Count -gt 0) {
        return New-GmTrajectoryRealmResolution `
            -Realm "Unknown" `
            -Source ([string]$unrecognizedCandidate[0].Source) `
            -RawValue ([string]$unrecognizedCandidate[0].RawValue) `
            -Reason "unrecognized_current_realm"
    }

    return New-GmTrajectoryRealmResolution `
        -Realm "Unknown" `
        -Source "unavailable" `
        -Reason "missing_current_realm"
}

function Get-GmTrajectoryRealm {
    param([object]$RequestObject)

    $resolution = Get-GmTrajectoryRealmResolution -RequestObject $RequestObject
    return [string]$resolution.realm
}

function Get-GmTrajectoryIssueKinds {
    param([object]$RequestObject)

    $kinds = @()
    if ($null -ne $RequestObject.errors) {
        foreach ($err in @($RequestObject.errors)) {
            if ($null -ne $err.code -and -not [string]::IsNullOrWhiteSpace([string]$err.code)) {
                $kinds += [string]$err.code
            }
            elseif ($null -ne $err.category -and -not [string]::IsNullOrWhiteSpace([string]$err.category)) {
                $kinds += [string]$err.category
            }
        }
    }

    return @($kinds | Select-Object -Unique)
}

function Get-GmTrajectoryRepairPacketRefs {
    param([object]$RequestObject)

    $refs = @()
    if ($null -ne $RequestObject.harnessRepairPackets) {
        foreach ($packet in @($RequestObject.harnessRepairPackets)) {
            if ($null -ne $packet.packetId -and -not [string]::IsNullOrWhiteSpace([string]$packet.packetId)) {
                $refs += [string]$packet.packetId
            }
            elseif ($null -ne $packet.id -and -not [string]::IsNullOrWhiteSpace([string]$packet.id)) {
                $refs += [string]$packet.id
            }
            elseif ($null -ne $packet.kind -and -not [string]::IsNullOrWhiteSpace([string]$packet.kind)) {
                $refs += [string]$packet.kind
            }
        }
    }

    return @($refs | Select-Object -Unique)
}

function ConvertTo-GmTrajectoryCompactString {
    param(
        [object]$Value,
        [int]$MaxLength = 240
    )

    if ($null -eq $Value) {
        return ""
    }

    $text = ([string]$Value).Trim()
    if ($text.Length -le $MaxLength) {
        return $text
    }

    return $text.Substring(0, [Math]::Max(0, $MaxLength - 3)) + "..."
}

function Get-GmTrajectoryCompactStringProperty {
    param(
        [object]$Object,
        [string[]]$Names,
        [int]$MaxLength = 240
    )

    if ($null -eq $Object -or $null -eq $Object.PSObject) {
        return ""
    }

    foreach ($name in $Names) {
        $property = $Object.PSObject.Properties[$name]
        if ($null -ne $property -and $null -ne $property.Value -and -not [string]::IsNullOrWhiteSpace([string]$property.Value)) {
            return ConvertTo-GmTrajectoryCompactString -Value $property.Value -MaxLength $MaxLength
        }
    }

    return ""
}

function Get-GmTrajectoryCompactStringArrayProperty {
    param(
        [object]$Object,
        [string[]]$Names,
        [int]$MaxItems = 6,
        [int]$MaxLength = 180
    )

    if ($null -eq $Object -or $null -eq $Object.PSObject) {
        return @()
    }

    $values = @()
    foreach ($name in $Names) {
        $property = $Object.PSObject.Properties[$name]
        if ($null -eq $property -or $null -eq $property.Value) {
            continue
        }

        foreach ($value in @($property.Value)) {
            if ($null -ne $value -and -not [string]::IsNullOrWhiteSpace([string]$value)) {
                $values += (ConvertTo-GmTrajectoryCompactString -Value $value -MaxLength $MaxLength)
            }
        }

        if ($values.Count -gt 0) {
            break
        }
    }

    return @($values | Select-Object -First $MaxItems)
}

function Get-GmTrajectoryValidationDiagnostics {
    param([object]$RequestObject)

    $diagnostics = @()
    if ($null -eq $RequestObject -or $null -eq $RequestObject.errors) {
        return @()
    }

    foreach ($err in @($RequestObject.errors | Select-Object -First 8)) {
        if ($null -eq $err) { continue }

        $diagnostics += [ordered]@{
            code = Get-GmTrajectoryCompactStringProperty -Object $err -Names @("code") -MaxLength 120
            category = Get-GmTrajectoryCompactStringProperty -Object $err -Names @("category") -MaxLength 120
            section = Get-GmTrajectoryCompactStringProperty -Object $err -Names @("section") -MaxLength 120
            path = Get-GmTrajectoryCompactStringProperty -Object $err -Names @("path", "file", "filePath", "relativePath") -MaxLength 180
            jsonPath = Get-GmTrajectoryCompactStringProperty -Object $err -Names @("jsonPath", "jsonPointer", "fieldPath", "propertyPath") -MaxLength 180
            message = Get-GmTrajectoryCompactStringProperty -Object $err -Names @("message") -MaxLength 240
            expected = Get-GmTrajectoryCompactStringProperty -Object $err -Names @("expected") -MaxLength 180
            actual = Get-GmTrajectoryCompactStringProperty -Object $err -Names @("actual") -MaxLength 180
            repairHint = Get-GmTrajectoryCompactStringProperty -Object $err -Names @("repairHint") -MaxLength 240
        }
    }

    return @($diagnostics)
}

function Get-GmTrajectoryRepairPacketDiagnostics {
    param([object]$RequestObject)

    $diagnostics = @()
    if ($null -eq $RequestObject -or $null -eq $RequestObject.harnessRepairPackets) {
        return @()
    }

    foreach ($packet in @($RequestObject.harnessRepairPackets | Select-Object -First 8)) {
        if ($null -eq $packet) { continue }

        $diagnostics += [ordered]@{
            packetId = Get-GmTrajectoryCompactStringProperty -Object $packet -Names @("packetId", "id") -MaxLength 120
            kind = Get-GmTrajectoryCompactStringProperty -Object $packet -Names @("kind") -MaxLength 120
            targetFiles = @(Get-GmTrajectoryCompactStringArrayProperty -Object $packet -Names @("targetFiles", "targetFile", "files") -MaxItems 6 -MaxLength 180)
            targetFields = @(Get-GmTrajectoryCompactStringArrayProperty -Object $packet -Names @("targetFields", "targetField", "fields", "jsonPaths") -MaxItems 6 -MaxLength 180)
        }
    }

    return @($diagnostics)
}

function Get-GmObjectPropertyValue {
    param(
        [object]$Object,
        [string]$Name
    )

    if ($null -eq $Object -or $null -eq $Object.PSObject) {
        return $null
    }

    $property = $Object.PSObject.Properties[$Name]
    if ($null -eq $property) {
        return $null
    }

    return $property.Value
}

function Test-GmRequestCorrelation {
    param(
        [object]$ExpectedRequest,
        [object]$CandidateRequest
    )

    $expectedSessionId = Get-GmObjectPropertyValue -Object $ExpectedRequest -Name "sessionId"
    $expectedRequestId = Get-GmObjectPropertyValue -Object $ExpectedRequest -Name "requestId"
    $expectedTurnNumber = Get-GmObjectPropertyValue -Object $ExpectedRequest -Name "turnNumber"
    $candidateSessionId = Get-GmObjectPropertyValue -Object $CandidateRequest -Name "sessionId"
    $candidateRequestId = Get-GmObjectPropertyValue -Object $CandidateRequest -Name "requestId"
    $candidateTurnNumber = Get-GmObjectPropertyValue -Object $CandidateRequest -Name "turnNumber"

    if ([string]::IsNullOrWhiteSpace([string]$expectedSessionId) -or
        [string]::IsNullOrWhiteSpace([string]$expectedRequestId) -or
        [string]::IsNullOrWhiteSpace([string]$candidateSessionId) -or
        [string]::IsNullOrWhiteSpace([string]$candidateRequestId)) {
        return $false
    }

    $expectedTurn = -1
    $candidateTurn = -2
    if (-not [int]::TryParse([string]$expectedTurnNumber, [ref]$expectedTurn) -or
        -not [int]::TryParse([string]$candidateTurnNumber, [ref]$candidateTurn)) {
        return $false
    }

    return [string]::Equals([string]$expectedSessionId, [string]$candidateSessionId, [System.StringComparison]::Ordinal) -and
        [string]::Equals([string]$expectedRequestId, [string]$candidateRequestId, [System.StringComparison]::Ordinal) -and
        $expectedTurn -eq $candidateTurn
}

function Read-CorrelatedValidationRepairRequest {
    param([object]$TurnRequest, [ref]$Deferred)

    if ($null -ne $Deferred) { $Deferred.Value = $false }
    $read = {
        if (!(Test-GmDaemonPath $RepairRequestFile)) { return $null }

        try {
            $repair = Get-GmDaemonText $RepairRequestFile | ConvertFrom-Json
            if (Test-GmRequestCorrelation -ExpectedRequest $TurnRequest -CandidateRequest $repair) {
                return $repair
            }
        }
        catch {
            Assert-GmNotDaemonReadFailure $_
            return $null
        }
        return $null
    }

    if ($script:LinuxDaemonGuard -and $global:BoeMainOperationContext) {
        $snapshot = Get-GmDaemonRepairMarkerProbe
        if (!$snapshot.matches) {
            if ($null -ne $Deferred) { $Deferred.Value = $true }
            return $null
        }
        return Invoke-GmDaemonSnapshotView $snapshot $read
    }
    return (& $read)
}

function Wait-CorrelatedValidationRepairRequest {
    param(
        [object]$TurnRequest,
        [int]$GraceMilliseconds = 0,
        [ref]$Deferred
    )

    if($null -ne $Deferred){$Deferred.Value=$false}
    # A fixed optional marker read is not a required command. If its exact
    # physical admission defers, retire this observation without another open
    # or an absence claim; the ordinary repair watcher owns the next decision.
    # Only admitted negative observations start/complete the normal grace.
    $elapsed=[Diagnostics.Stopwatch]::StartNew()
    $firstNegativeAt=$null
    while($true){
        $sampleStartedAt=$elapsed.ElapsedMilliseconds
        $busy=$false
        $repair=Read-CorrelatedValidationRepairRequest -TurnRequest $TurnRequest -Deferred ([ref]$busy)
        if($busy){
            if($null -ne $Deferred){$Deferred.Value=$true;return $null}
            throw (New-GmDaemonReadFailure 'Original repair marker observation deferred; no absence or replay.' $null)
        }
        if($null -ne $repair){return $repair}
        if($GraceMilliseconds -le 0){return $null}
        if($null -eq $firstNegativeAt){$firstNegativeAt=$elapsed.ElapsedMilliseconds}
        if($sampleStartedAt-$firstNegativeAt -ge $GraceMilliseconds){return $null}
        $remaining=[Math]::Max(1,$GraceMilliseconds-($elapsed.ElapsedMilliseconds-$firstNegativeAt))
        Start-Sleep -Milliseconds ([Math]::Min($remaining,$script:CorrelatedRepairPollMilliseconds))
    }
}

function Get-GmValidationRepairAttempt {
    param([object]$RepairRequest)

    $attemptValue = Get-GmObjectPropertyValue -Object $RepairRequest -Name "revalidationAttempt"
    $attempt = 0
    if ($null -ne $attemptValue -and [int]::TryParse([string]$attemptValue, [ref]$attempt) -and $attempt -gt 0) {
        return $attempt
    }

    return 1
}

function Get-GmTrajectoryRollbackEvents {
    param([datetime]$SinceUtc)

    $reportPath = Join-Path $ControlDir "validation_auto_rollback_report.json"
    if (!(Test-GmDaemonPath $reportPath)) {
        return @()
    }

    try {
        $fileInfo = Get-GmDaemonFileInfo $reportPath
        if ($SinceUtc -ne [datetime]::MinValue -and $fileInfo.LastWriteTimeUtc -lt $SinceUtc) {
            return @()
        }

        $report = Get-GmDaemonText $reportPath | ConvertFrom-Json
        $issueCount = if ($null -ne $report.issues) { @($report.issues).Count } else { 0 }
        $restoredCount = if ($null -ne $report.restoredFiles) { @($report.restoredFiles).Count } else { 0 }
        $deletedCount = if ($null -ne $report.deletedFiles) { @($report.deletedFiles).Count } else { 0 }
        if ($issueCount -eq 0 -and $restoredCount -eq 0 -and $deletedCount -eq 0) {
            return @()
        }

        return @([ordered]@{
            path = "game_state/control/validation_auto_rollback_report.json"
            issueCount = $issueCount
            restoredCount = $restoredCount
            deletedCount = $deletedCount
        })
    }
    catch {
        Assert-GmNotDaemonReadFailure $_
        return @([ordered]@{
            path = "game_state/control/validation_auto_rollback_report.json"
            unreadable = $true
        })
    }
}

function ConvertTo-GmTrajectoryActionSummary {
    param([object]$RequestObject)

    if ($null -eq $RequestObject.playerAction) {
        return ""
    }

    $text = ([string]$RequestObject.playerAction).Trim()
    if ($text.Length -le 160) {
        return $text
    }

    return $text.Substring(0, 157) + "..."
}

function Get-GmTrajectoryOutputFiles {
    param([object]$TerminalSignal)

    if ($null -eq $TerminalSignal -or $null -eq $TerminalSignal.Signal -or $null -eq $TerminalSignal.Signal.filesModified) {
        return @()
    }

    $files = @()
    foreach ($file in @($TerminalSignal.Signal.filesModified)) {
        if ($null -ne $file -and -not [string]::IsNullOrWhiteSpace([string]$file)) {
            $files += ([string]$file).Replace('\', '/')
        }
    }

    return @($files | Select-Object -Unique)
}

function Get-GmTrajectoryDetailValues {
    param(
        [object]$Details,
        [string]$Key
    )

    if ($null -eq $Details -or $null -eq $Details.PSObject -or $null -eq $Details.PSObject.Properties[$Key]) {
        return @()
    }

    $raw = $Details.PSObject.Properties[$Key].Value
    $values = @()
    foreach ($value in @($raw)) {
        if ($null -ne $value -and -not [string]::IsNullOrWhiteSpace([string]$value)) {
            $values += [string]$value
        }
    }

    return @($values)
}

function Get-GmTrajectoryFirstDetailValue {
    param(
        [object]$Details,
        [string]$Key
    )

    $values = @(Get-GmTrajectoryDetailValues -Details $Details -Key $Key)
    if ($values.Count -eq 0) {
        return ""
    }

    return [string]$values[0]
}

function ConvertTo-GmTrajectoryWorkerTaskType {
    param([object]$AuditEvent)

    $fromDetails = Get-GmTrajectoryFirstDetailValue -Details $AuditEvent.details -Key "taskType"
    if (-not [string]::IsNullOrWhiteSpace($fromDetails)) {
        return $fromDetails
    }

    $summary = if ($AuditEvent.summary) { ([string]$AuditEvent.summary).ToLowerInvariant() } else { "" }
    $taskId = if ($AuditEvent.taskId) { ([string]$AuditEvent.taskId).ToLowerInvariant() } else { "" }
    $joined = "$summary $taskId"
    if ($joined.Contains("validation") -and $joined.Contains("repair")) {
        return "validation-repair"
    }
    if ($joined.Contains("narrative")) {
        return "narrative-draft"
    }
    if ($joined.Contains("analysis")) {
        return "analysis"
    }

    return ""
}

function ConvertTo-GmTrajectoryWorkerEvent {
    param([object]$AuditEvent)

    $taskType = ConvertTo-GmTrajectoryWorkerTaskType -AuditEvent $AuditEvent
    $allowedPaths = @(Get-GmTrajectoryDetailValues -Details $AuditEvent.details -Key "allowedProposalPaths")
    $changedFiles = @(Get-GmTrajectoryDetailValues -Details $AuditEvent.details -Key "changedFiles")
    $appliedFiles = @(Get-GmTrajectoryDetailValues -Details $AuditEvent.details -Key "appliedFiles")
    $rejectionReasons = @(Get-GmTrajectoryDetailValues -Details $AuditEvent.details -Key "rejectionReasons")
    $proposalOnly = $taskType -in @(
        "narrative-draft",
        "analysis",
        "lore-consistency",
        "npc-analysis",
        "qte-content",
        "inventory-content",
        "skill-content",
        "npc-content",
        "guardian-abode-content",
        "social-dialogue-content",
        "faction-content",
        "location-content",
        "quest-content",
        "book-document-content",
        "economy-crafting-content",
        "world-state-content",
        "encounter-content"
    )
    if ($taskType -eq "validation-repair") {
        $proposalOnly = $false
    }

    $summary = if ($AuditEvent.summary) { ([string]$AuditEvent.summary).Trim() } else { "" }
    if ($summary.Length -gt 180) {
        $summary = $summary.Substring(0, 177) + "..."
    }

    return [ordered]@{
        eventId = if ($AuditEvent.eventId) { [string]$AuditEvent.eventId } else { "" }
        eventType = if ($AuditEvent.eventType) { [string]$AuditEvent.eventType } else { "" }
        workerId = if ($AuditEvent.workerId) { [string]$AuditEvent.workerId } else { "" }
        taskId = if ($AuditEvent.taskId) { [string]$AuditEvent.taskId } else { "" }
        proposalId = if ($AuditEvent.proposalId) { [string]$AuditEvent.proposalId } else { "" }
        timestampUtc = if ($AuditEvent.timestampUtc) { [string]$AuditEvent.timestampUtc } else { "" }
        summary = $summary
        taskType = $taskType
        proposalOnly = $proposalOnly
        allowedProposalPathCount = $allowedPaths.Count
        changedFileCount = $changedFiles.Count
        appliedFileCount = $appliedFiles.Count
        rejectionCount = $rejectionReasons.Count
    }
}

function Get-GmTrajectoryWorkerEvents {
    param([datetime]$SinceUtc)

    $auditPath = Join-Path $ControlDir "gm_worker_audit.jsonl"
    if (!(Test-GmDaemonPath $auditPath)) {
        return @()
    }

    $events = @()
    foreach ($line in @(Get-GmDaemonLines $auditPath)) {
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        try {
            $auditEvent = $line | ConvertFrom-Json
            $timestampUtc = [datetime]::MinValue
            if ($auditEvent.timestampUtc) {
                try {
                    $timestampUtc = ([datetimeoffset]::Parse([string]$auditEvent.timestampUtc)).UtcDateTime
                }
                catch {
        Assert-GmNotDaemonReadFailure $_ }
            }

            if ($SinceUtc -ne [datetime]::MinValue -and $timestampUtc -ne [datetime]::MinValue -and $timestampUtc -lt $SinceUtc) {
                continue
            }

            $events += (ConvertTo-GmTrajectoryWorkerEvent -AuditEvent $auditEvent)
        }
        catch {
        Assert-GmNotDaemonReadFailure $_
            $events += [ordered]@{
                eventId = ""
                eventType = "unreadable"
                workerId = ""
                taskId = ""
                proposalId = ""
                timestampUtc = ""
                summary = "Unreadable gm_worker_audit.jsonl entry."
                taskType = ""
                proposalOnly = $true
                allowedProposalPathCount = 0
                changedFileCount = 0
                appliedFileCount = 0
                rejectionCount = 0
            }
        }
    }

    return @($events | Select-Object -Last 20)
}

function Write-GmTrajectoryRecord {
    param(
        [string]$Kind,
        [string]$Mode,
        [object]$RequestObject,
        [object]$Dispatch,
        [string]$ValidationStatus,
        [string[]]$IssueKinds = @(),
        [string[]]$RepairPacketRefs = @(),
        [object[]]$ValidationDiagnostics = @(),
        [object[]]$RepairPacketDiagnostics = @(),
        [int]$RepairAttempts = 0,
        [string]$RepairStatus = "none",
        [object]$TerminalSignal = $null,
        [datetime]$StartedAtUtc = [datetime]::MinValue,
        [nullable[double]]$DurationSeconds = $null,
        [string]$MissingHarnessTool = $null,
        $PrePublicationTerminalWait = $null
    )

    try {
        # Optional diagnostics may race the browser's exact terminal consumer.
        # Annotate a before-effect read refusal with the already dispatched identity,
        # never a mutation or a read following trajectory publication.
        $gmTerminalWaitIdentity = $PrePublicationTerminalWait
        $dispatchStatus = if ($Dispatch -and $Dispatch.Status) { [string]$Dispatch.Status } else { "not_dispatched" }
        $dispatchAttempts = if ($Dispatch -and $null -ne $Dispatch.Attempts) { [int]$Dispatch.Attempts } else { 0 }
        $dispatchBusyRetries = if ($Dispatch -and $null -ne $Dispatch.BusyRetries) { [int]$Dispatch.BusyRetries } else { 0 }
        $dispatchTimeout = if ($Dispatch -and $null -ne $Dispatch.Timeout) { [bool]$Dispatch.Timeout } else { $false }
        $rollbackEvents = @(Get-GmTrajectoryRollbackEvents -SinceUtc $StartedAtUtc)
        $workerEvents = @(Get-GmTrajectoryWorkerEvents -SinceUtc $StartedAtUtc)
        $rawWrongRealmWrite = $false
        foreach ($rollbackEvent in $rollbackEvents) {
            if (($rollbackEvent.issueCount -as [int]) -gt 0 -or
                ($rollbackEvent.restoredCount -as [int]) -gt 0 -or
                ($rollbackEvent.deletedCount -as [int]) -gt 0) {
                $rawWrongRealmWrite = $true
            }
        }

        $terminalKind = if ($null -ne $TerminalSignal -and $null -ne $TerminalSignal.Kind) { [string]$TerminalSignal.Kind } else { "none" }
        $terminalPath = if ($null -ne $TerminalSignal -and $null -ne $TerminalSignal.Path) {
            $relative = [string]$TerminalSignal.Path
            if ($relative.StartsWith($GameSessionPath, [System.StringComparison]::OrdinalIgnoreCase)) {
                $relative = $relative.Substring($GameSessionPath.Length).TrimStart('\', '/')
            }
            $relative.Replace('\', '/')
        } else {
            $null
        }

        $requestId = if ($null -ne $RequestObject.requestId) { [string]$RequestObject.requestId } else { "" }
        $realmResolution = Get-GmTrajectoryRealmResolution -RequestObject $RequestObject
        $record = [ordered]@{
            recordId = "gmtraj_" + [guid]::NewGuid().ToString("N")
            kind = $Kind
            sessionId = if ($null -ne $RequestObject.sessionId) { [string]$RequestObject.sessionId } else { "" }
            turnId = $requestId
            requestId = $requestId
            turnNumber = if ($null -ne $RequestObject.turnNumber) { [int]$RequestObject.turnNumber } else { -1 }
            realm = [string]$realmResolution.realm
            realmResolution = $realmResolution
            mode = $Mode
            actionSummary = ConvertTo-GmTrajectoryActionSummary -RequestObject $RequestObject
            contextPackPath = "game_state/control/gm_context_pack"
            templateVersions = [ordered]@{
                turnOutput = "v1"
                validationRepair = "v1"
                progressionReport = "v1"
                actorReasoning = "v1"
                tempoAdvantage = "v1"
                mortalExperience = "v1"
                mortalCombat = "v1"
            }
            outputFiles = @(Get-GmTrajectoryOutputFiles -TerminalSignal $TerminalSignal)
            dispatch = [ordered]@{
                attempts = $dispatchAttempts
                busyRetries = $dispatchBusyRetries
                timeout = $dispatchTimeout
                status = $dispatchStatus
            }
            validation = [ordered]@{
                status = $ValidationStatus
                issueKinds = @($IssueKinds)
                repairPacketRefs = @($RepairPacketRefs)
                diagnostics = @($ValidationDiagnostics)
                repairPacketDiagnostics = @($RepairPacketDiagnostics)
            }
            repair = [ordered]@{
                attempts = $RepairAttempts
                status = $RepairStatus
            }
            workerEvents = @($workerEvents)
            rollbackEvents = @($rollbackEvents)
            terminal = [ordered]@{
                kind = $terminalKind
                signalPath = $terminalPath
            }
            durationSeconds = $DurationSeconds
            rubric = [ordered]@{
                validTurn = [string]::Equals($ValidationStatus, "accepted", [System.StringComparison]::OrdinalIgnoreCase)
                playerFacingOutputPresent = Test-GmDaemonPath (Join-Path $OutputDir "narrative_response.json")
                implementationSourceRead = $false
                rawWrongRealmWrite = $rawWrongRealmWrite
                manualReasoningNeeded = $false
                missingHarnessTool = $MissingHarnessTool
            }
            createdAt = (Get-Date).ToUniversalTime().ToString("o")
        }

        $ledgerDir = Split-Path $script:GmTrajectoryLedgerPath -Parent
        $ledgerExists = Test-GmDaemonPath $ledgerDir
        $gmTerminalWaitIdentity = $null
        if (!$ledgerExists) {
            Ensure-GmCanonicalDirectory -SessionPath $GameSessionPath -Path $ledgerDir
        }

        Write-GmCanonicalText -SessionPath $GameSessionPath -Path $script:GmTrajectoryLedgerPath -Value ($record | ConvertTo-Json -Depth 8 -Compress) -Append
        Update-GmLiveTestNoteRecordLinks -RequestId $requestId -RecordId ([string]$record.recordId)
    }
    catch {
        Assert-GmNotDaemonReadFailure $_
        Write-Log "  Failed to write GM trajectory ledger: $_" -Level "WARN" -Color Yellow
    }
}

function Update-GmLiveTestNoteRecordLinks {
    param(
        [string]$RequestId,
        [string]$RecordId
    )

    if ([string]::IsNullOrWhiteSpace($RequestId) -or [string]::IsNullOrWhiteSpace($RecordId)) {
        return
    }

    $notesPath = Join-Path $ControlDir "gm_live_test_notes.jsonl"
    $observed=Get-GmDaemonFileObservation $notesPath
    if ($observed.kind -ceq 'Missing') {
        return
    }

    try {
        $changed = $false
        $updatedLines = @()
        $view=[pscustomobject]@{matches=$true;generation=$observed.generation;files=@($observed)}
        $lines=Invoke-GmDaemonSnapshotView $view {Get-GmDaemonLines $notesPath}
        foreach ($line in @($lines)) {
            if ([string]::IsNullOrWhiteSpace($line)) {
                $updatedLines += $line
                continue
            }

            try {
                $note = $line | ConvertFrom-Json
                $noteRequestId = if ($note.requestId) { [string]$note.requestId } else { "" }
                $noteRecordId = if ($note.recordId) { [string]$note.recordId } else { "" }
                $needsBackfill = [string]::Equals($noteRequestId, $RequestId, [System.StringComparison]::OrdinalIgnoreCase) -and
                    ([string]::IsNullOrWhiteSpace($noteRecordId) -or
                     [string]::Equals($noteRecordId, "unknown", [System.StringComparison]::OrdinalIgnoreCase) -or
                     [string]::Equals($noteRecordId, "gmtraj_unknown", [System.StringComparison]::OrdinalIgnoreCase))

                if ($needsBackfill) {
                    $note.recordId = $RecordId
                    $line = $note | ConvertTo-Json -Depth 8 -Compress
                    $changed = $true
                }
            }
            catch {
        Assert-GmNotDaemonReadFailure $_
                # Preserve malformed manual notes; validation/audit can report them separately.
            }

            $updatedLines += $line
        }

        if ($changed) {
            $expected=New-GmDaemonPathMap;$expected.Add([string]$observed.path,$observed.hash)
            $text=(@($updatedLines) -join [Environment]::NewLine)+[Environment]::NewLine
            $decision=Invoke-GmDaemonConditionalMutation -Path $observed.path -Bytes ([Text.UTF8Encoding]::new($false).GetBytes($text)) -Expected $expected -Generation $observed.generation
            if(-not $decision.matches){Write-Log '  Live-test notes changed; retaining the competing append without replay.' -Level 'WARN' -Color Yellow}
        }
    }
    catch {
        Assert-GmNotDaemonReadFailure $_
        Write-Log "  Failed to backfill GM live-test note record links: $_" -Level "WARN" -Color Yellow
    }
}

function Get-TurnRequestKey {
    param([psobject]$TurnRequest)

    $sessionId = [string]$TurnRequest.sessionId
    $requestId = [string]$TurnRequest.requestId
    $turnNumber = [int]$TurnRequest.turnNumber
    return "$sessionId|$requestId|$turnNumber"
}

function Get-Sha256HexFromBytes {
    param([byte[]]$Bytes)

    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        $hashBytes = $sha.ComputeHash($Bytes)
        return [System.BitConverter]::ToString($hashBytes).Replace("-", "")
    }
    finally {
        $sha.Dispose()
    }
}

function Get-Sha256HexFromText {
    param([string]$Text)

    return Get-Sha256HexFromBytes -Bytes ([System.Text.Encoding]::UTF8.GetBytes($Text))
}

function Get-JsonPropertyValue {
    param(
        [object]$Object,
        [string[]]$Names
    )

    if ($null -eq $Object) {
        return $null
    }

    foreach ($name in $Names) {
        foreach ($property in @($Object.PSObject.Properties)) {
            if ([string]::Equals($property.Name, $name, [System.StringComparison]::OrdinalIgnoreCase)) {
                return $property.Value
            }
        }
    }

    return $null
}

function Get-JsonStringValue {
    param(
        [object]$Object,
        [string[]]$Names
    )

    $value = Get-JsonPropertyValue -Object $Object -Names $Names
    if ($null -eq $value) {
        return ""
    }

    return ([string]$value).Trim()
}

function Get-JsonIntValue {
    param(
        [object]$Object,
        [string[]]$Names
    )

    $value = Get-JsonPropertyValue -Object $Object -Names $Names
    if ($null -eq $value) {
        return 0
    }

    return [int]$value
}

function Get-JsonObjectProperties {
    param([object]$Object)

    if ($null -eq $Object) {
        return @()
    }

    return @($Object.PSObject.Properties | Where-Object { $null -ne $_.Value })
}

function Test-JsonObjectPropertiesEqual {
    param(
        [object]$Expected,
        [object]$Actual,
        [bool]$CompareValuesIgnoreCase = $true
    )

    $expectedProperties = @(Get-JsonObjectProperties -Object $Expected)
    $actualProperties = @(Get-JsonObjectProperties -Object $Actual)
    if ($expectedProperties.Count -ne $actualProperties.Count) {
        return $false
    }

    foreach ($expectedProperty in $expectedProperties) {
        $actualValue = Get-JsonPropertyValue -Object $Actual -Names @($expectedProperty.Name)
        if ($null -eq $actualValue) {
            return $false
        }

        $comparison = if ($CompareValuesIgnoreCase) {
            [System.StringComparison]::OrdinalIgnoreCase
        }
        else {
            [System.StringComparison]::Ordinal
        }

        if (-not [string]::Equals([string]$expectedProperty.Value, [string]$actualValue, $comparison)) {
            return $false
        }
    }

    return $true
}

function Test-JsonStringListEqual {
    param(
        [object]$Expected,
        [object]$Actual
    )

    $expectedItems = @($Expected | ForEach-Object { ([string]$_).Replace("\", "/").Trim() } | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | Sort-Object)
    $actualItems = @($Actual | ForEach-Object { ([string]$_).Replace("\", "/").Trim() } | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | Sort-Object)
    if ($expectedItems.Count -ne $actualItems.Count) {
        return $false
    }

    for ($index = 0; $index -lt $expectedItems.Count; $index++) {
        if (-not [string]::Equals($expectedItems[$index], $actualItems[$index], [System.StringComparison]::OrdinalIgnoreCase)) {
            return $false
        }
    }

    return $true
}

function Test-PendingTurnSnapshotRollbackBackupHashes {
    param(
        [object]$Payload,
        [bool]$HashBytesExactly
    )

    $rollbackBackups = Get-JsonPropertyValue -Object $Payload -Names @("rollbackBackups")
    $rollbackBackupHashes = Get-JsonPropertyValue -Object $Payload -Names @("rollbackBackupHashes")
    $hashProperties = @(Get-JsonObjectProperties -Object $rollbackBackupHashes)
    if ($hashProperties.Count -eq 0) {
        return $true
    }

    foreach ($hashProperty in $hashProperties) {
        $backupRelativePath = Get-JsonStringValue -Object $rollbackBackups -Names @($hashProperty.Name)
        if ([string]::IsNullOrWhiteSpace($backupRelativePath)) {
            return $false
        }

        $backupPath = [IO.Path]::Combine($GameSessionPath,$backupRelativePath.Replace('/',[IO.Path]::DirectorySeparatorChar))
        if (!(Test-GmDaemonPath $backupPath)) {
            return $false
        }

        $actualHash = if ($HashBytesExactly) {
            # The admitted snapshot view has already verified the wire shape;
            # use its exact digest, not decoded or retained source bytes.
            $observation = Get-GmDaemonFileObservation $backupPath
            if ($observation.kind -cne 'File') { return $false }
            $observation.hash
        }
        else {
            $content = Get-GmDaemonText $backupPath
            Get-Sha256HexFromText -Text $content
        }
        if (-not [string]::Equals($actualHash, [string]$hashProperty.Value, [System.StringComparison]::OrdinalIgnoreCase)) {
            return $false
        }
    }

    return $true
}

function Test-PendingTurnSnapshotFileHashes {
    param(
        [object]$Payload,
        [bool]$HashBytesExactly
    )

    $files = Get-JsonPropertyValue -Object $Payload -Names @("files")
    $snapshotFileHashes = Get-JsonPropertyValue -Object $Payload -Names @("snapshotFileHashes")
    $hashProperties = @(Get-JsonObjectProperties -Object $snapshotFileHashes)
    foreach ($hashProperty in $hashProperties) {
        $snapshotRelativePath = Get-JsonStringValue -Object $files -Names @($hashProperty.Name)
        if ([string]::IsNullOrWhiteSpace($snapshotRelativePath)) {
            return $false
        }

        $snapshotPath = [IO.Path]::Combine($GameSessionPath,$snapshotRelativePath.Replace('/',[IO.Path]::DirectorySeparatorChar))
        if (!(Test-GmDaemonPath $snapshotPath)) {
            return $false
        }

        $actualHash = if ($HashBytesExactly) {
            # The admitted snapshot view has already verified the wire shape;
            # use its exact digest, not decoded or retained source bytes.
            $observation = Get-GmDaemonFileObservation $snapshotPath
            if ($observation.kind -cne 'File') { return $false }
            $observation.hash
        }
        else {
            $content = Get-GmDaemonText $snapshotPath
            Get-Sha256HexFromText -Text $content
        }
        if (-not [string]::Equals($actualHash, [string]$hashProperty.Value, [System.StringComparison]::OrdinalIgnoreCase)) {
            return $false
        }
    }

    return $true
}

function Test-PendingTurnSnapshotAuthorityEnvelope {
    param(
        [psobject]$Manifest,
        [psobject]$TurnRequest
    )

    try {
        $authority = Get-GmDaemonText $PendingTurnSnapshotAuthorityFile | ConvertFrom-Json
        $formatVersion = [int](Get-JsonIntValue -Object $authority -Names @("formatVersion"))
        if (@(2, 3, 4) -notcontains $formatVersion) {
            Write-Log "  Pending turn snapshot authority has unsupported formatVersion." -Level "WARN" -Color Yellow
            return $false
        }

        if (-not [string]::Equals(
                (Get-JsonStringValue -Object $authority -Names @("integrityAlgorithm")),
                "SHA256-PAYLOAD-JSON",
                [System.StringComparison]::Ordinal)) {
            Write-Log "  Pending turn snapshot authority has unsupported integrityAlgorithm." -Level "WARN" -Color Yellow
            return $false
        }

        $payloadBase64 = Get-JsonStringValue -Object $authority -Names @("payloadJsonBase64")
        $expectedPayloadHash = Get-JsonStringValue -Object $authority -Names @("payloadSha256")
        if ([string]::IsNullOrWhiteSpace($payloadBase64) -or [string]::IsNullOrWhiteSpace($expectedPayloadHash)) {
            Write-Log "  Pending turn snapshot authority is missing payloadJsonBase64/payloadSha256." -Level "WARN" -Color Yellow
            return $false
        }

        $payloadBytes = [System.Convert]::FromBase64String($payloadBase64)
        $actualPayloadHash = Get-Sha256HexFromBytes -Bytes $payloadBytes
        if (-not [string]::Equals($actualPayloadHash, $expectedPayloadHash, [System.StringComparison]::OrdinalIgnoreCase)) {
            Write-Log "  Pending turn snapshot authority payloadSha256 mismatch." -Level "WARN" -Color Yellow
            return $false
        }

        $payloadJson = [System.Text.Encoding]::UTF8.GetString($payloadBytes)
        $payload = $payloadJson | ConvertFrom-Json
        $rollbackHashMode = Get-JsonStringValue -Object $payload -Names @("rollbackHashMode")
        $snapshotHashMode = Get-JsonStringValue -Object $payload -Names @("snapshotHashMode")
        $hashModesAreValid = switch ($formatVersion) {
            2 {
                [string]::IsNullOrWhiteSpace($rollbackHashMode) -and
                    [string]::IsNullOrWhiteSpace($snapshotHashMode)
            }
            3 {
                [string]::Equals($rollbackHashMode, "bytes", [System.StringComparison]::Ordinal) -and
                    [string]::IsNullOrWhiteSpace($snapshotHashMode)
            }
            4 {
                [string]::Equals($rollbackHashMode, "bytes", [System.StringComparison]::Ordinal) -and
                    [string]::Equals($snapshotHashMode, "bytes", [System.StringComparison]::Ordinal)
            }
        }
        if (-not $hashModesAreValid) {
            Write-Log "  Pending turn snapshot authority hash modes do not match formatVersion." -Level "WARN" -Color Yellow
            return $false
        }

        $requestSessionId = [string]$TurnRequest.sessionId
        $requestId = [string]$TurnRequest.requestId
        $turnNumber = [int]$TurnRequest.turnNumber
        $manifestHash = Get-JsonStringValue -Object $Manifest -Names @("manifestPayloadHash")

        if (-not [string]::Equals((Get-JsonStringValue -Object $payload -Names @("sessionId")), $requestSessionId, [System.StringComparison]::OrdinalIgnoreCase) -or
            -not [string]::Equals((Get-JsonStringValue -Object $payload -Names @("requestId")), $requestId, [System.StringComparison]::OrdinalIgnoreCase) -or
            (Get-JsonIntValue -Object $payload -Names @("turnNumber")) -ne $turnNumber -or
            -not [string]::Equals((Get-JsonStringValue -Object $payload -Names @("manifestPayloadHash")), $manifestHash, [System.StringComparison]::OrdinalIgnoreCase)) {
            Write-Log "  Pending turn snapshot authority does not match current turn metadata." -Level "WARN" -Color Yellow
            return $false
        }

        if (-not (Test-JsonObjectPropertiesEqual -Expected (Get-JsonPropertyValue -Object $Manifest -Names @("files")) -Actual (Get-JsonPropertyValue -Object $payload -Names @("files")) -CompareValuesIgnoreCase $true) -or
            -not (Test-JsonObjectPropertiesEqual -Expected (Get-JsonPropertyValue -Object $Manifest -Names @("snapshotFileHashes")) -Actual (Get-JsonPropertyValue -Object $payload -Names @("snapshotFileHashes")) -CompareValuesIgnoreCase $true) -or
            -not (Test-JsonObjectPropertiesEqual -Expected (Get-JsonPropertyValue -Object $Manifest -Names @("clientOwnedValidationHashes")) -Actual (Get-JsonPropertyValue -Object $payload -Names @("clientOwnedValidationHashes")) -CompareValuesIgnoreCase $true) -or
            -not (Test-JsonObjectPropertiesEqual -Expected (Get-JsonPropertyValue -Object $Manifest -Names @("rollbackBackups")) -Actual (Get-JsonPropertyValue -Object $payload -Names @("rollbackBackups")) -CompareValuesIgnoreCase $true) -or
            -not (Test-JsonStringListEqual -Expected (Get-JsonPropertyValue -Object $Manifest -Names @("rollbackBaselineFiles")) -Actual (Get-JsonPropertyValue -Object $payload -Names @("rollbackBaselineFiles"))) -or
            -not [string]::Equals((Get-JsonStringValue -Object $Manifest -Names @("sourceLabel")), (Get-JsonStringValue -Object $payload -Names @("sourceLabel")), [System.StringComparison]::Ordinal)) {
            Write-Log "  Pending turn snapshot authority payload does not match manifest." -Level "WARN" -Color Yellow
            return $false
        }

        if (-not (Test-PendingTurnSnapshotRollbackBackupHashes -Payload $payload -HashBytesExactly ($formatVersion -ge 3))) {
            Write-Log "  Pending turn snapshot authority rollback backup hashes are not usable." -Level "WARN" -Color Yellow
            return $false
        }

        if (-not (Test-PendingTurnSnapshotFileHashes -Payload $payload -HashBytesExactly ($formatVersion -ge 4))) {
            Write-Log "  Pending turn snapshot authority snapshot file hashes are not usable." -Level "WARN" -Color Yellow
            return $false
        }

        return $true
    }
    catch {
        Assert-GmNotDaemonReadFailure $_
        Write-Log "  Pending turn snapshot authority is unreadable: $_" -Level "WARN" -Color Yellow
        return $false
    }
}

function Get-MissingHarnessToolFromTerminalError {
    param([object]$TerminalSignal)

    if ($null -eq $TerminalSignal -or
        $TerminalSignal.Kind -ne "error" -or
        $null -eq $TerminalSignal.Signal) {
        return $null
    }

    $signal = $TerminalSignal.Signal
    $harnessSource = Get-JsonStringValue -Object $signal -Names @("harnessSource")
    if (-not [string]::IsNullOrWhiteSpace($harnessSource)) {
        return $harnessSource
    }

    $errorMessage = Get-JsonStringValue -Object $signal -Names @("error")
    if ($errorMessage.IndexOf("Pending turn snapshot authority", [System.StringComparison]::OrdinalIgnoreCase) -ge 0) {
        return "pending_turn_snapshot_authority_recovery_gap"
    }

    return $null
}

function Test-TurnRequestHasPendingSnapshotContext {
    param([psobject]$TurnRequest,[string]$RequestPath=$TurnRequestFile,[string]$ExpectedSourceHash='',[ref]$SamplingMismatch,
        [string[]]$TerminalPaths=@(),[ref]$TerminalCohort)
    if($null -ne $SamplingMismatch){$SamplingMismatch.Value=$false}
    if($null -ne $TerminalCohort){$TerminalCohort.Value=$null}
    $terminalKeys=@()
    if($TerminalPaths.Count -ne 0){
        $terminalKeys=@($TerminalPaths|ForEach-Object{ConvertTo-GmDaemonRelativePath $_})
        # Only the ordinary correlated Ready/error pair belongs to this poll.
        # No arbitrary extra source or authority travels through the cohort.
        if($null -eq $TerminalCohort -or [string]::IsNullOrEmpty($ExpectedSourceHash) -or
            $terminalKeys.Count -ne 2 -or 'ready/turn_complete.json' -cnotin $terminalKeys -or 'ready/turn_error.json' -cnotin $terminalKeys){
            throw (New-GmDaemonReadFailure 'Invalid ordinary terminal-wait cohort.' $null)
        }
    }
    $initial=Get-GmDaemonSnapshot -Paths @($PendingTurnSnapshotManifestFile,$PendingTurnSnapshotAuthorityFile,$RequestPath)
    # The same actual initial observation now supplies the first source/path
    # guard. A missing/replaced request is an original-read refusal, not a
    # consumed terminal or a reason to mark another request handled.
    if($ExpectedSourceHash){
        $requestObservation=Invoke-GmDaemonSnapshotView $initial {Get-GmDaemonFileObservation $RequestPath}
        if($requestObservation.kind -cne 'File' -or $requestObservation.hash -cne $ExpectedSourceHash.ToLowerInvariant()){
            if($null -ne $SamplingMismatch){$SamplingMismatch.Value=$true}
            return $false
        }
    }
    $expected=New-GmDaemonPathMap
    foreach($file in $initial.files){$expected.Add([string]$file.path,$file.hash)}
    if($ExpectedSourceHash){$expected[(ConvertTo-GmDaemonRelativePath $RequestPath)]=$ExpectedSourceHash.ToLowerInvariant()}
    $paths=New-GmDaemonPathMap
    $digests=New-GmDaemonPathMap
    foreach($file in $initial.files){$paths[[string]$file.path]=$true}
    # Ready/error contents are sampled fresh in the witnessed second batch,
    # not retained as expected values from the declaration read. The GM is
    # allowed to finish normally between the two reads.
    foreach($path in $terminalKeys){$paths[$path]=$true}
    # Only parsing and declaration discovery occur between the two batches.
    # Representation selection is not acceptance; the witnessed batch still
    # verifies the original envelope, modes and both sets of hashes below.
    try {
        $declared=Invoke-GmDaemonSnapshotView $initial {
            if(-not (Test-GmDaemonPath $PendingTurnSnapshotManifestFile) -or -not (Test-GmDaemonPath $PendingTurnSnapshotAuthorityFile)){return $null}
            $manifest=Get-GmDaemonText $PendingTurnSnapshotManifestFile|ConvertFrom-Json
            $authority=Get-GmDaemonText $PendingTurnSnapshotAuthorityFile|ConvertFrom-Json
            $payload=[Text.Encoding]::UTF8.GetString([Convert]::FromBase64String([string]$authority.payloadJsonBase64))|ConvertFrom-Json
            $formatVersion = [int](Get-JsonIntValue -Object $authority -Names @("formatVersion"))
            foreach($object in @($manifest,$payload)){
                foreach($name in @('files','rollbackBackups')){
                    $exact = if ($name -ceq 'files') { $formatVersion -eq 4 } else { $formatVersion -in @(3, 4) }
                    foreach($property in @(Get-JsonObjectProperties (Get-JsonPropertyValue $object @($name)))){
                        if([string]::IsNullOrWhiteSpace([string]$property.Value)){continue}
                        $path=ConvertTo-GmDaemonRelativePath ([string]$property.Value)
                        if($exact){$digests[$path]=$true}else{$paths[$path]=$true}
                    }
                }
            }
            return $true
        }
        if(-not $declared){return $false}
        # A witness or a legacy text reference always retains full bytes, even
        # if the same exact path also participates in a raw-hash comparison.
        foreach($path in $paths.Keys){[void]$digests.Remove($path)}
        $batch=Get-GmDaemonSnapshot -Paths @($paths.Keys) -DigestPaths @($digests.Keys) -Expected $expected -Generation $initial.generation
        if(-not $batch.matches){if($null -ne $SamplingMismatch){$SamplingMismatch.Value=$true};return $false}
        $valid=Invoke-GmDaemonSnapshotView $batch {Test-TurnRequestHasPendingSnapshotContextCore -TurnRequest $TurnRequest}
        if($valid -and $terminalKeys.Count -ne 0){
            # Only two terminal DATA observations leave the witnessed view;
            # signed snapshot bytes/digests and the other witnesses do not.
            $terminals=@($batch.files|Where-Object{[string]$_.path -cin $terminalKeys})
            if($terminals.Count -ne 2){throw (New-GmDaemonReadFailure 'Incomplete ordinary terminal-wait cohort.' $null)}
            $TerminalCohort.Value=[pscustomobject]@{matches=$true;generation=$batch.generation;files=$terminals}
        }
        return $valid
    } catch {Assert-GmNotDaemonReadFailure $_;return $false}
}

function Test-TurnRequestHasPendingSnapshotContextCore {
    param([psobject]$TurnRequest)

    if (!(Test-GmDaemonPath $PendingTurnSnapshotManifestFile) -or !(Test-GmDaemonPath $PendingTurnSnapshotAuthorityFile)) {
        return $false
    }

    try {
        $requestSessionId = [string]$TurnRequest.sessionId
        $requestId = [string]$TurnRequest.requestId
        $turnNumber = [int]$TurnRequest.turnNumber
        if ([string]::IsNullOrWhiteSpace($requestSessionId) -or [string]::IsNullOrWhiteSpace($requestId)) {
            return $false
        }

        $manifest = Get-GmDaemonText $PendingTurnSnapshotManifestFile | ConvertFrom-Json
        $manifestSessionId = [string]$manifest.sessionId
        $manifestRequestId = [string]$manifest.requestId
        $manifestTurnNumber = [int]$manifest.turnNumber

        return [string]::Equals($manifestSessionId, $requestSessionId, [System.StringComparison]::OrdinalIgnoreCase) -and
            [string]::Equals($manifestRequestId, $requestId, [System.StringComparison]::OrdinalIgnoreCase) -and
            $manifestTurnNumber -eq $turnNumber -and
            (Test-PendingTurnSnapshotAuthorityEnvelope -Manifest $manifest -TurnRequest $TurnRequest)
    }
    catch {
        Assert-GmNotDaemonReadFailure $_
        Write-Log "  Pending turn snapshot context is unreadable: $_" -Level "WARN" -Color Yellow
        return $false
    }
}

function Test-ObservedTerminalRequestKey {
    param([string]$Key)

    if ([string]::IsNullOrWhiteSpace($Key)) {
        return $false
    }

    Load-ObservedTerminalRequestKeys
    return $script:ObservedTerminalRequestKeys.Contains($Key)
}

function Load-ObservedTerminalRequestKeys {
    $batch=Get-GmDaemonSnapshot -Paths @($ObservedTerminalRequestKeysFile)
    if($script:ObservedTerminalGeneration -cne $batch.generation){
        $script:ObservedTerminalRequestKeys.Clear()
        $script:ObservedTerminalGeneration=$batch.generation
    }
    # Same-generation volatile observations intentionally survive a failed save;
    # a different generation never inherits their work-suppression authority.
    Invoke-GmDaemonSnapshotView $batch {Load-ObservedTerminalRequestKeysCore}
}

function Load-ObservedTerminalRequestKeysCore {
    if (!(Test-GmDaemonPath $ObservedTerminalRequestKeysFile)) {
        return
    }

    try {
        $root = Get-GmDaemonText $ObservedTerminalRequestKeysFile | ConvertFrom-Json
        $keys = @()
        if ($root -is [System.Array]) {
            $keys = @($root)
        }
        elseif ($null -ne $root.keys) {
            $keys = @($root.keys)
        }

        foreach ($key in $keys) {
            $normalized = [string]$key
            if (![string]::IsNullOrWhiteSpace($normalized)) {
                [void]$script:ObservedTerminalRequestKeys.Add($normalized)
            }
        }
    }
    catch {
        Assert-GmNotDaemonReadFailure $_
        Write-Log "  Failed to load observed terminal request keys: $_" -Level "WARN" -Color Yellow
    }
}

function Save-ObservedTerminalRequestKeys {
    try {
        $controlDir = Split-Path $ObservedTerminalRequestKeysFile -Parent
        if (!(Test-GmDaemonPath $controlDir)) {
            Ensure-GmCanonicalDirectory -SessionPath $GameSessionPath -Path $controlDir
        }

        $payload = [ordered]@{
            schemaVersion = 1
            updatedAtUtc = (Get-Date).ToUniversalTime().ToString("o")
            keys = @($script:ObservedTerminalRequestKeys | Sort-Object)
        }

        Write-GmCanonicalText -SessionPath $GameSessionPath -Path $ObservedTerminalRequestKeysFile -Value ($payload | ConvertTo-Json -Depth 4)
    }
    catch {
        Assert-GmNotDaemonReadFailure $_
        Write-Log "  Failed to save observed terminal request keys: $_" -Level "WARN" -Color Yellow
    }
}

function Add-ObservedTerminalRequestKey {
    param([string]$Key)

    if (![string]::IsNullOrWhiteSpace($Key)) {
        Load-ObservedTerminalRequestKeys
        if ($script:ObservedTerminalRequestKeys.Add($Key)) {
            Save-ObservedTerminalRequestKeys
        }
    }
}

Load-ObservedTerminalRequestKeys

# Banner
Write-Host ""
Write-Host "  +===============================================+" -ForegroundColor Cyan
Write-Host "  |  Book of Eternity: Game Master Daemon         |" -ForegroundColor Cyan
Write-Host "  +===============================================+" -ForegroundColor Cyan
Write-Host ""
Write-Log "Game Session : $GameSessionPath" -Color Gray
if ((Get-GameConfig).GmBridgeEnabled -and (Get-GameConfig).GmBridgeBackend -in @('ConPTYBridge','OwnedTerminal')) {
    Write-Log "GM Backend   : $((Get-GameConfig).GmBridgeBackend)" -Color Gray
    if (Test-GmDaemonPath $BridgeStatusFile) {
        Write-Log "Bridge Status: '$BridgeStatusFile'" -Color Gray
    } else {
        Write-Log "Bridge Status: configured bridge not started yet; dispatch waits or refuses" -Color Yellow
    }
}
elseif (Test-GmDaemonPath $CliBindingFile) {
    Write-Log "CLI Binding  : '$CliBindingFile'" -Color Gray
} elseif ($CliWindowTitle) {
    Write-Log "CLI Window   : '$CliWindowTitle' (title fallback)" -Color Gray
} else {
    Write-Log "Mode         : Clipboard only (no window targeting)" -Color Yellow
}
Write-Log "Auto-Paste   : $AutoPaste" -Color Gray
if ($AutoPaste) {
    Write-Log "Paste Mode   : $PasteMode" -Color Gray
}
if ($script:LaunchScriptPath) {
    Write-Log "Bootstrap    : '$($script:LaunchScriptPath)'" -Color Gray
}
if ($TurnTimeout -le 0) {
    Write-Log "Timeout      : disabled (wait indefinitely)" -Color Gray
}
else {
    Write-Log "Timeout      : ${TurnTimeout}s" -Color Gray
}
Write-Host ""

# ═══════════════════════════════════════════════
# CLI Window Communication
# ═══════════════════════════════════════════════

# Win32 API belongs only to the legacy Windows desktop route.
if (([Environment]::OSVersion.Platform -eq [PlatformID]::Win32NT)) { Add-Type @"
using System;
using System.Runtime.InteropServices;
using System.Text;
public class Win32Window {
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    public static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int count);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetWindowTextLength(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

    [DllImport("user32.dll")]
    public static extern bool GetCursorPos(out POINT point);

    [DllImport("user32.dll")]
    public static extern bool SetCursorPos(int X, int Y);

    [DllImport("user32.dll")]
    public static extern void mouse_event(uint dwFlags, uint dx, uint dy, uint dwData, UIntPtr dwExtraInfo);

    public const int SW_RESTORE = 9;
    public const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
    public const uint MOUSEEVENTF_RIGHTUP = 0x0010;
}
"@ -ErrorAction SilentlyContinue
}

function Invoke-RightClickPaste {
    param([System.IntPtr]$WindowHandle)

    $originalPoint = [Win32Window+POINT]::new()
    $null = [Win32Window]::GetCursorPos([ref]$originalPoint)

    $rect = [Win32Window+RECT]::new()
    if (-not [Win32Window]::GetWindowRect($WindowHandle, [ref]$rect)) {
        return $false
    }

    $targetX = [Math]::Max($rect.Left + 32, $rect.Left + [Math]::Floor(($rect.Right - $rect.Left) / 3))
    $targetY = [Math]::Max($rect.Top + 32, $rect.Top + [Math]::Floor(($rect.Bottom - $rect.Top) / 3))

    $null = [Win32Window]::SetCursorPos([int]$targetX, [int]$targetY)
    Start-Sleep -Milliseconds 120
    [Win32Window]::mouse_event([Win32Window]::MOUSEEVENTF_RIGHTDOWN, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 40
    [Win32Window]::mouse_event([Win32Window]::MOUSEEVENTF_RIGHTUP, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 180
    $null = [Win32Window]::SetCursorPos($originalPoint.X, $originalPoint.Y)
    return $true
}

function Get-BoundCliTarget {
    if (!(Test-GmDaemonPath $CliBindingFile)) {
        return $null
    }

    try {
        $binding = Get-GmDaemonText $CliBindingFile | ConvertFrom-Json
        if ($null -eq $binding.processId -or $null -eq $binding.mainWindowHandle) {
            Write-Log "  -> Binding file is missing processId/mainWindowHandle. Falling back." -Level "WARN" -Color Yellow
            return $null
        }

        $windowHandle = [System.IntPtr]::new([int64]$binding.mainWindowHandle)
        if (-not [Win32Window]::IsWindow($windowHandle)) {
            Write-Log "  -> Binding file points to a non-existing window handle. Falling back." -Level "WARN" -Color Yellow
            return $null
        }

        $process = Get-Process -Id ([int]$binding.processId) -ErrorAction SilentlyContinue
        if (-not $process) {
            Write-Log "  -> Binding file points to a dead process. Falling back." -Level "WARN" -Color Yellow
            return $null
        }

        return [pscustomobject]@{
            Mode = "binding"
            Process = $process
            WindowHandle = $windowHandle
            Description = "binding pid=$($process.Id), handle=$([int64]$windowHandle)"
        }
    }
    catch {
        Assert-GmNotDaemonReadFailure $_
        Write-Log "  -> Failed to read binding file. Falling back." -Level "WARN" -Color Yellow
        return $null
    }
}

function Get-TitleMatchedCliTarget {
    if (-not $CliWindowTitle) {
        return $null
    }

    $targetProcess = Get-Process | Where-Object { $_.MainWindowTitle -match $CliWindowTitle } | Select-Object -First 1
    if (-not $targetProcess -or $targetProcess.MainWindowHandle -eq 0) {
        return $null
    }

    return [pscustomobject]@{
        Mode = "title-fallback"
        Process = $targetProcess
        WindowHandle = $targetProcess.MainWindowHandle
        Description = "title fallback '$CliWindowTitle' -> pid=$($targetProcess.Id)"
    }
}

function Resolve-CliTarget {
    $bindingTarget = Get-BoundCliTarget
    if ($bindingTarget) {
        return $bindingTarget
    }

    return Get-TitleMatchedCliTarget
}

function Send-ToCliWindow {
    param(
        [string]$Message, [object]$Operation
    )

    # The only policy decision for frozen input is inside Send-ToGmBridge.
    # Do not double-sample settings or redirect frozen input to clipboard/SendKeys.
    if ($Operation) { return (Send-ToGmBridge -Message $Message -Operation $Operation) }
    $config = Get-GameConfig
    if ($config.GmBridgeEnabled -and $config.GmBridgeBackend -in @('ConPTYBridge','OwnedTerminal')) {
        return (Send-ToGmBridge -Message $Message -Operation $Operation)
    }

    if (-not ([Environment]::OSVersion.Platform -eq [PlatformID]::Win32NT)) { throw 'Linux requires the configured owned bridge; no window/clipboard transport fallback.' }
    # Explicit Windows desktop transport only; bridge delivery never falls back.
    Set-Clipboard -Value $Message
    Write-Log "  -> Clipboard: command copied" -Color DarkGray

    if (-not $AutoPaste) {
        [Console]::Beep(800, 200)
        [Console]::Beep(1000, 200)
        Write-Log "  -> Command copied to clipboard. Paste it manually into the CLI window using the method your terminal supports." -Color Yellow
        return "clipboard"
    }

    $target = Resolve-CliTarget
    if (-not $target) {
        Write-Log "  -> No bound CLI window found. Command left in clipboard." -Level "WARN" -Color Yellow
        [Console]::Beep(400, 300)
        return "unbound"
    }

    try {
        [Win32Window]::ShowWindow($target.WindowHandle, [Win32Window]::SW_RESTORE) | Out-Null
        Start-Sleep -Milliseconds 200
        [Win32Window]::SetForegroundWindow($target.WindowHandle) | Out-Null
        Start-Sleep -Milliseconds 350
        Write-Log "  -> Activated target via $($target.Description)" -Color DarkGray

        if ($PasteMode -eq "CtrlV") {
            [System.Windows.Forms.SendKeys]::SendWait("^v")
            Write-Log "  -> Paste sent via Ctrl+V" -Color DarkGray
        }
        elseif ($PasteMode -eq "ShiftInsert") {
            [System.Windows.Forms.SendKeys]::SendWait("+{INSERT}")
            Write-Log "  -> Paste sent via Shift+Insert" -Color DarkGray
        }
        else {
            if (-not (Invoke-RightClickPaste -WindowHandle $target.WindowHandle)) {
                throw "RightClick paste failed: could not target window coordinates."
            }
            Write-Log "  -> Paste sent via RightClick" -Color DarkGray
        }
        Start-Sleep -Milliseconds 250
        [System.Windows.Forms.SendKeys]::SendWait("{ENTER}")
        Write-Log "  -> Enter sent" -Color DarkGray

        Write-Log "  -> Sent to CLI window" -Color Green
        return "sent"
    }
    catch {
        Assert-GmNotDaemonReadFailure $_
        Write-Log "  -> SendKeys failed: $_. Command in clipboard." -Level "WARN" -Color Yellow
        return "failed"
    }
}

function Dispatch-WithRetry {
    param([string]$Message, [string]$PendingPath = '', [switch]$ReturnDetails, [int]$MaxWaitSeconds = 0,
        [string]$OperationKind = 'turn', [string]$OperationRevision = 'live', [object]$Operation, [string]$ExpectedSourceHash = '')
    $attempts = 0; $busyRetries = 0; $startedAt = Get-Date
    if (-not $Operation) {
        $config = Get-GameConfig
        if ($config.GmBridgeEnabled -and $config.GmBridgeBackend -in @('ConPTYBridge','OwnedTerminal')) {
            if ($PendingPath -and !(Test-GmDaemonPath $PendingPath)) { return (Complete-GmPromptDispatch 'cancelled' $null $ReturnDetails 0 0) }
            if (-not $ExpectedSourceHash -and $PendingPath) { $ExpectedSourceHash = (Read-GmPromptPending $PendingPath).Hash }
            if (-not (Test-GmPromptSourceCurrent $PendingPath $ExpectedSourceHash)) { return (Complete-GmPromptDispatch 'cancelled' $null $ReturnDetails 0 0) }
            Ensure-GmBridgeStarted
            $Operation = New-GmPromptOperation -Message $Message -PendingPath $PendingPath -OperationKind $OperationKind -OperationRevision $OperationRevision -ExpectedSourceHash $ExpectedSourceHash
            if (-not $Operation) { return (Complete-GmPromptDispatch 'bridge-not-written' (New-GmPromptDelivery $null 'not-written' 'binding-unavailable-or-retention-full') $ReturnDetails 0 0) }
        }
    }
    while ($true) {
        $hash = if ($Operation) { $Operation.SourceHash } else { $ExpectedSourceHash }
        if (-not (Test-GmPromptSourceCurrent $PendingPath $hash)) {
            if ($Operation -and $Operation.MayHaveReached -and $Operation.LastDelivery.disposition -notin @('not-written','queued-cancelled')) {
                $null = Invoke-GmPromptControl -Operation $Operation -Command 'cancelPrompt'
                $script:GmPromptInputPaused = $true
                $delivery = New-GmPromptDelivery $Operation 'unknown-outcome' 'pending-source-replaced-after-dispatch'
                $Operation.LastDelivery = $delivery
                return (Complete-GmPromptDispatch 'bridge-unknown-outcome' $delivery $ReturnDetails $attempts $busyRetries)
            }
            return (Complete-GmPromptDispatch 'cancelled' $null $ReturnDetails $attempts $busyRetries)
        }
        $attempts++
        $dispatch = Send-ToCliWindow -Message $Message -Operation $Operation
        # An old remote callback cannot complete a replacement pending packet.
        if (-not (Test-GmPromptSourceCurrent $PendingPath $hash)) {
            if ($dispatch -isnot [string] -and $dispatch.disposition -in @('not-written','queued-cancelled')) {
                return (Complete-GmPromptDispatch 'cancelled' $dispatch $ReturnDetails $attempts $busyRetries)
            }
            if ($Operation -and $Operation.MayHaveReached) { $null = Invoke-GmPromptControl -Operation $Operation -Command 'cancelPrompt' }
            $script:GmPromptInputPaused = $true
            $delivery = New-GmPromptDelivery $Operation 'unknown-outcome' 'pending-source-replaced-during-dispatch'
            if ($Operation) { $Operation.LastDelivery = $delivery }
            return (Complete-GmPromptDispatch 'bridge-unknown-outcome' $delivery $ReturnDetails $attempts $busyRetries)
        }
        if ($dispatch -is [string]) {
            # Untyped bridge failures cannot authorize a retry, even for legacy collaborators.
            $status = if ($dispatch -like 'bridge-*') { 'bridge-unknown-outcome' } else { $dispatch }
            if ($status -eq 'bridge-unknown-outcome') { $script:GmPromptInputPaused = $true }
            return (Complete-GmPromptDispatch $status $null $ReturnDetails $attempts $busyRetries)
        }
        $delivery = $dispatch
        if (-not $Operation -or -not (Test-GmPromptDeliveryIdentity $Operation $delivery)) {
            $script:GmPromptInputPaused = $true
            return (Complete-GmPromptDispatch 'bridge-unknown-outcome' $delivery $ReturnDetails $attempts $busyRetries)
        }
        $Operation.LastDelivery = $delivery
        switch ([string]$delivery.disposition) {
            'submission-observed' { return (Complete-GmPromptDispatch 'sent' $delivery $ReturnDetails $attempts $busyRetries) }
            'queued-cancelled' { return (Complete-GmPromptDispatch 'cancelled' $delivery $ReturnDetails $attempts $busyRetries) }
            'not-written' {
                if ($delivery.reason -cnotin @('busy','not-ready')) { return (Complete-GmPromptDispatch 'bridge-not-written' $delivery $ReturnDetails $attempts $busyRetries) }
                $busyRetries++
                if ($MaxWaitSeconds -le 0 -or ((Get-Date)-$startedAt).TotalSeconds -ge $MaxWaitSeconds) {
                    return (Complete-GmPromptDispatch 'bridge-dispatch-timeout' $delivery $ReturnDetails $attempts $busyRetries $Operation)
                }
                Start-Sleep -Seconds 1
            }
            default {
                $script:GmPromptInputPaused = $true
                return (Complete-GmPromptDispatch 'bridge-unknown-outcome' $delivery $ReturnDetails $attempts $busyRetries)
            }
        }
    }
}

function Complete-GmPromptDispatch {
    param([string]$Status, [object]$Delivery, [bool]$Details, [int]$Attempts, [int]$BusyRetries, [object]$FrozenOperation)
    if (-not $Details) { return $Status }
    $result = New-GmDispatchDiagnostics -Status $Status -Attempts $Attempts -BusyRetries $BusyRetries -Timeout:($Status -eq 'bridge-dispatch-timeout')
    $result | Add-Member -NotePropertyName PromptDelivery -NotePropertyValue $Delivery -Force
    if ($FrozenOperation) { $result | Add-Member -NotePropertyName FrozenOperation -NotePropertyValue $FrozenOperation }
    return $result
}

function Test-GmPromptDispatchPaused {
    param([object]$Dispatch)
    return $Dispatch.Status -in @('bridge-unknown-outcome','bridge-not-written','cancelled')
}

# ═══════════════════════════════════════════════
# Turn Processing
# ═══════════════════════════════════════════════

function Get-QteEffectResolutionRequestKey {
    param([psobject]$Request)

    if ($null -eq $Request) {
        return ""
    }

    return @(
        [string]$Request.sessionId,
        [string]$Request.sessionGeneration,
        [string]$Request.continuationId,
        [string]$Request.requestId,
        [string]$Request.waveId,
        [string]$Request.waveOrdinal,
        [string]$Request.acceptedSourceTurn,
        [string]$Request.qteId
    ) -join "|"
}

function Test-QteEffectResolutionRequestStillCurrent {
    param(
        [string]$RequestPath,
        [string]$ExpectedRequestKey
    )

    if (!(Test-GmDaemonPath $RequestPath) -or [string]::IsNullOrWhiteSpace($ExpectedRequestKey)) {
        return $false
    }

    try {
        $current = Get-GmDaemonText $RequestPath | ConvertFrom-Json
        return [string]::Equals(
            (Get-QteEffectResolutionRequestKey -Request $current),
            $ExpectedRequestKey,
            [System.StringComparison]::Ordinal)
    }
    catch {
        Assert-GmNotDaemonReadFailure $_
        return $false
    }
}

function Test-QteEffectResolutionReadyMatchesRequest {
    param(
        [psobject]$Request,
        [string]$ReadyPath = $QteEffectResolutionReadyFile
    )

    if ($null -eq $Request -or !(Test-GmDaemonPath $ReadyPath)) {
        return $false
    }

    try {
        $ready = Get-GmDaemonText $ReadyPath | ConvertFrom-Json
        if (-not [string]::Equals(
                [string]$ready.status,
                "success",
                [System.StringComparison]::Ordinal) -or
            -not [string]::Equals(
                [string]$ready.requestKind,
                "qte_deferred_effect_resolution",
                [System.StringComparison]::Ordinal)) {
            return $false
        }

        foreach ($field in @(
            "sessionId",
            "sessionGeneration",
            "continuationId",
            "requestId",
            "waveId",
            "qteId",
            "pendingStateFingerprint"
        )) {
            if (-not [string]::Equals(
                    [string]$ready.$field,
                    [string]$Request.$field,
                    [System.StringComparison]::Ordinal)) {
                return $false
            }
        }

        return [int64]$ready.waveOrdinal -eq [int64]$Request.waveOrdinal -and
            [int64]$ready.acceptedSourceTurn -eq [int64]$Request.acceptedSourceTurn
    }
    catch {
        Assert-GmNotDaemonReadFailure $_
        return $false
    }
}

function Build-QteEffectResolutionDispatchMessage {
    param([psobject]$Request)

    $requestId = [string]$Request.requestId
    $waveId = [string]$Request.waveId
    $waveOrdinal = [int64]$Request.waveOrdinal

    return @"
Resolve bounded QTE effect receipt wave $waveOrdinal (requestId=$requestId, waveId=$waveId).
This is a receipt-only task and NOT an ordinary turn.
Dot-source '$script:GmTurnHelperBootstrapPath', then read '$GameSessionPath\input\qte_effect_resolution_request.json'.
Use only safePacket.requests from that exact request. Return exactly one receipt for every request, preserve each requestId, choose only a listed allowedResults resultKind, obey its amount instruction, and provide a short in-world reason. Numeric amounts must be JSON numbers, never strings.
Do NOT read input\turn_request.json, create a pending-turn snapshot, run story/progression/life-cycle work, reconstruct hidden mechanics, or inspect repository source.
Do NOT write game state, narrative/interface output, output\qte_effect_resolution_receipts.json, or ready\qte_effect_resolution_complete.json yourself.
Do NOT call Complete-BoeTurn, Fail-BoeTurn, or Complete-BoeValidationRepair. Do not use Write-BoeJson for this packet.
Construct the closed receipt objects in memory and call Complete-BoeQteEffectResolution -Receipts `$receipts as the LAST action. The helper alone copies exact correlation, validates the closed response, writes output\qte_effect_resolution_receipts.json, and writes ready\qte_effect_resolution_complete.json last.
After that helper call, stop immediately and do not report or write anything else.
"@
}

function Read-QteDaemonEligibility {
    param([string]$RequestPath)
    $batch=Get-GmDaemonSnapshot -Paths @($RequestPath,$QteEffectResolutionReadyFile)
    return Invoke-GmDaemonSnapshotView $batch {
        if(-not (Test-GmDaemonPath $RequestPath)){return $null}
        $pending=Read-GmPromptPending $RequestPath
        return [pscustomobject]@{Pending=$pending;ReadyMatches=(Test-QteEffectResolutionReadyMatchesRequest -Request $pending.Request -ReadyPath $QteEffectResolutionReadyFile)}
    }
}

function Process-QteEffectResolutionRequest {
    param([string]$RequestPath)
    if ($script:LinuxDaemonGuard) { $script:LinuxDaemonGuard.Validate() }
    $ownsConsumer = $null -eq $global:BoeMainOperationContext
    $deferred = Invoke-GmParticipatingConsumer $GameSessionPath { Process-QteEffectResolutionRequestCore -RequestPath $RequestPath }
    if ($ownsConsumer -and $deferred -is [hashtable] -and $deferred.DeferredInputOperation) {
        $deferred.DeferredInputOperation.DeferredInputClosePending = $false
    }
}

function Process-QteEffectResolutionRequestCore {
    param([string]$RequestPath)

    if ($script:IsProcessing) { return }
    $script:IsProcessing = $true
    $deferredWithoutInput = $false
    $primaryDaemonReadFailure = $null

    try {
        Start-Sleep -Milliseconds 150
        $eligibility=Read-QteDaemonEligibility $RequestPath
        if($null -eq $eligibility){return}
        $pendingSnapshot = $eligibility.Pending
        $request = $pendingSnapshot.Request
        if (-not [string]::Equals(
                [string]$request.requestKind,
                "qte_deferred_effect_resolution",
                [System.StringComparison]::Ordinal) -or
            $null -eq $request.safePacket) {
            throw "Invalid dedicated QTE effect-resolution request."
        }

        $requestKey = Get-QteEffectResolutionRequestKey -Request $request
        if ([string]::IsNullOrWhiteSpace($requestKey.Replace("|", ""))) {
            throw "Dedicated QTE effect-resolution request has no correlation authority."
        }

        if ($eligibility.ReadyMatches) {
            Write-Log "  Found correlated QTE effect-resolution ready marker; waiting for client consumption." -Color DarkGray
            return
        }

        $frozen = New-GmPromptOperation -PendingPath $RequestPath -OperationKind qte-effect -OperationRevision $requestKey -ExpectedSourceHash $pendingSnapshot.Hash -LookupFrozen
        if ($frozen -and $frozen.DeferredInputClosePending) {
            $deferredWithoutInput = $true
            return
        }

        $startedAt = Get-Date
        $acceptedSourceTurn = if ($null -ne $request.acceptedSourceTurn) {
            [int]$request.acceptedSourceTurn
        } else {
            -1
        }
        $message = ''
        if (-not $frozen) {
            Write-Host ""
            Write-Log "QTE effect receipt wave $($request.waveOrdinal) for source turn #$acceptedSourceTurn" -Level "QTE" -Color Cyan
            $message = Build-QteEffectResolutionDispatchMessage -Request $request
        }
        $dispatchMaxWaitSeconds = if ($TurnTimeout -gt 0 -and $TurnTimeout -lt $script:BridgeDispatchMaxWaitSeconds) {
            $TurnTimeout
        } else {
            $script:BridgeDispatchMaxWaitSeconds
        }
        $dispatch = Dispatch-WithRetry `
            -Message $message `
            -PendingPath $RequestPath -ExpectedSourceHash $pendingSnapshot.Hash `
            -OperationKind qte-effect -OperationRevision $requestKey -Operation $frozen `
            -ReturnDetails `
            -MaxWaitSeconds $dispatchMaxWaitSeconds
        if (Test-GmPromptDispatchPaused $dispatch) {
            Write-Log "  No new QTE receipt input established ($($dispatch.Status)); retaining the original request." -Level "WARN" -Color Yellow
            return
        }
        if ($dispatch.Status -ceq 'bridge-dispatch-timeout' -and $dispatch.FrozenOperation) {
            # Only Dispatch-WithRetry's correlated terminal zero-write timeout
            # returns a frozen operation for deferral; it has rechecked source bytes.
            $dispatch.FrozenOperation.DeferredInputClosePending = $true
            $deferredWithoutInput = $true
            return @{ DeferredInputOperation = $dispatch.FrozenOperation }
        }

        $elapsed = 0
        while ($TurnTimeout -le 0 -or $elapsed -lt $TurnTimeout) {
            if (Test-QteEffectResolutionReadyMatchesRequest `
                    -Request $request `
                    -ReadyPath $QteEffectResolutionReadyFile) {
                $duration = ((Get-Date) - $startedAt).TotalSeconds
                Write-Log "  QTE effect receipt wave ready ($([math]::Round($duration, 1))s)" -Level "QTE" -Color Green
                return
            }

            Start-Sleep -Seconds 1
            $elapsed++

            if (-not (Test-QteEffectResolutionRequestStillCurrent `
                    -RequestPath $RequestPath `
                    -ExpectedRequestKey $requestKey)) {
                Write-Log "  QTE effect receipt wait closed because client authority was removed or replaced." -Level "WARN" -Color Yellow
                return
            }

            if ($elapsed % 15 -eq 0 -and
                (Test-GmBridgeReturnedIdleWithoutTerminalSignal -ElapsedSeconds $elapsed)) {
                Write-Log "  GM bridge returned idle without the correlated QTE ready marker; preserving the original delivery without replay." -Level "WARN" -Color Yellow
                $operation = New-GmPromptOperation -Message $message -PendingPath $RequestPath -ExpectedSourceHash $pendingSnapshot.Hash -OperationKind qte-effect -OperationRevision $requestKey
                if ($operation) { $operation.LastDelivery = Invoke-GmPromptControl -Operation $operation -Command 'promptStatus' }
                $script:GmPromptInputPaused = $true
                return
            }

            if ($elapsed % 60 -eq 0) {
                Write-Log "  Waiting for QTE effect receipts... (${elapsed}s)" -Color DarkGray
                Update-DaemonProcessingHeartbeat `
                    -TurnNumber $acceptedSourceTurn `
                    -ElapsedSeconds $elapsed
            }
        }

        Write-Log "  QTE effect receipt wait reached the configured timeout; dedicated authority remains pending." -Level "WARN" -Color Yellow
    }
    catch {
        if (Test-GmDaemonReadFailure $_) { $primaryDaemonReadFailure = $_ }
        Assert-GmNotDaemonReadFailure $_
        $script:ErrorCount++
        Write-Log "  QTE effect receipt dispatch error: $_" -Level "ERROR" -Color Red
    }
    finally {
        try {
            $lostOriginalRead = $null -ne $primaryDaemonReadFailure -and
                $global:BoeMainOperationContext -and $global:BoeMainOperationContext.lost
            if (!$deferredWithoutInput -and !$lostOriginalRead) {
                try {
                    Write-DaemonStatus -Status "running" -Reason "qte_effect_resolution_processing_finished"
                } catch {
                    if ($null -eq $primaryDaemonReadFailure) { throw }
                    $primaryDaemonReadFailure.Exception.Data['GmQteStatusFinalizationFailure'] = $_.Exception
                    Write-GmOperationDiagnostic 'qte-status-after-original-read-failure' $_ $global:BoeMainOperationContext
                }
            }
        } finally {
            $script:IsProcessing = $false
        }
    }
}

function Test-GmTerminalProcessingHandoff {
    param($Failure,$PendingSnapshot,$TerminalSignal,[bool]$PollingTerminalAfterDispatch,$WaitIdentity)
    $context=$global:BoeMainOperationContext
    $handoff=$Failure.Exception.Data['GmTerminalProcessingHandoff']
    $request=$PendingSnapshot.Request
    if (!$script:LinuxDaemonGuard -or !$context -or $context.closed -or $context.lost -or $context.publicationUncertain -or
        !$context.originalClose -or !(Test-GmDaemonReadFailure $Failure) -or
        $handoff.actionId -cnotmatch '^[0-9a-f]{32}$' -or $handoff.generation -cnotmatch '^[0-9a-f]{32}$' -or
        $handoff.actionId -cne $request.requestId -or $handoff.generation -cne $PendingSnapshot.Observation.generation -or
        $handoff.generation -cne $context.originalClose.identity.generationId) { return $false }

    if ($handoff.scope -ceq 'post-dispatch-snapshot') {
        if (!$WaitIdentity -or $handoff.actionId -cne $WaitIdentity.actionId -or
            $handoff.generation -cne $WaitIdentity.generation) { return $false }
    } elseif ($PollingTerminalAfterDispatch) {
        if ($handoff.memberPath -cnotin @('ready/turn_complete.json','ready/turn_error.json')) { return $false }
    } elseif ($handoff.memberPath -cne 'input/turn_request.json' -or
        $TerminalSignal.Kind -cne 'success' -or $TerminalSignal.Signal.status -cne 'success' -or
        $TerminalSignal.Signal.requestId -cne $request.requestId -or
        $TerminalSignal.Signal.sessionId -cne $request.sessionId -or
        $TerminalSignal.Signal.turnNumber -ne $request.turnNumber) { return $false }
    $Failure.Exception.Data['GmTerminalHandoffOriginalProjection']=$context.originalClose
    # Record only an observation of the exact already-dispatched request.
    # The enclosing consumer must prove its original close before retaining
    # this key; it is not an acceptance or a canonical write authorization.
    $Failure.Exception.Data['GmTerminalHandoffObservedKey']=Get-TurnRequestKey -TurnRequest $request
    return $true
}

function Process-Turn {
    param([string]$RequestPath, $IdleObservation)

    $ownsConsumer = $null -eq $global:BoeMainOperationContext
    $useIdleHeartbeat = [bool]$script:LinuxDaemonGuard
    if ($useIdleHeartbeat) { $script:LinuxDaemonGuard.Validate() }
    if ($useIdleHeartbeat -and $null -ne $IdleObservation) {
        if ($IdleObservation.deferred -or !$IdleObservation.hasPending) { return }
        # The existing same-generation volatile set includes keys whose durable
        # write failed. This only suppresses reprocessing, never accepts a turn.
        if ($IdleObservation.generation -ceq $script:ObservedTerminalGeneration -and
            $IdleObservation.turnKey -and $script:ObservedTerminalRequestKeys.Contains($IdleObservation.turnKey)) {
            return
        }
    }
    # The outer path hint is not authority. If the original physical bootstrap
    # is busy, a confirmed pre-body cancellation leaves this poll with no effect.
    # The next poll still opens a fresh original scope and verifies the request.
    $admission = @{ BodyStarted = $false }
    $capture=[pscustomobject]@{requestAdmitted=$false;requestSHA256=$null;turnIdentity=$null}
    $before=$script:ErrorCount;$joined=$null
    # An already observed, exactly keyed pending turn is real work, not an
    # optional idle heartbeat. Use the existing ordinary pre-effect wait for
    # that one call; after opening, refuse replacement instead of adopting it.
    $selectedPending=$ownsConsumer -and $useIdleHeartbeat -and $null -ne $IdleObservation -and
        $IdleObservation.hasPending -and $IdleObservation.turnKey -and $IdleObservation.ownerIdentity -and
        $IdleObservation.generation -ceq $IdleObservation.ownerIdentity.generationId
    if ($selectedPending) {
        if (!(Test-GmSameContentionOwner $script:GmInitialOwnerWait $IdleObservation)) {
            $script:GmInitialOwnerWait=$null
        } elseif ((Get-GmContentionClockMilliseconds) -lt $script:GmInitialOwnerWait.due) { return }
    }
    $consumerOptions = if ($useIdleHeartbeat -and !$selectedPending) { @{ IdleHeartbeat = $true } } else { @{} }
    try {
        $deferred = Invoke-GmParticipatingConsumer $GameSessionPath {
            if ($selectedPending) {
                $actualOwner=$global:BoeMainOperationContext.originalClose.identity
                if ($null -eq $actualOwner) { return }
                foreach ($field in @('rootKey','runId','epoch','hostInstanceId','backend','bootId','generationId')) {
                    if ($actualOwner.$field -cne $IdleObservation.ownerIdentity.$field) { return }
                }
                $admission.BodyStarted = $true
                Process-TurnCore -RequestPath $RequestPath -ExpectedIdleTurnKey $IdleObservation.turnKey -TurnObservation $capture
            } else {
                $admission.BodyStarted = $true
                Process-TurnCore -RequestPath $RequestPath -TurnObservation $capture
            }
        } @consumerOptions -Observation ([ref]$joined)
        if ($selectedPending) { $script:GmInitialOwnerWait=$null }
    try {
        if($capture.requestAdmitted -eq $true -and $null -ne $joined -and $null -ne $script:LinuxDaemonGuard){
            foreach($name in @('requestSHA256','turnIdentity','requestAdmitted')){$joined|Add-Member -NotePropertyName $name -NotePropertyValue $capture.$name -Force}
            $joined|Add-Member -NotePropertyName consumerReturned -NotePropertyValue $true -Force
            $joined|Add-Member -NotePropertyName daemonGuardOwnerId -NotePropertyValue $script:LinuxDaemonGuard.OwnerId -Force
            $joined|Add-Member -NotePropertyName errorCountBefore -NotePropertyValue $before -Force
            $joined|Add-Member -NotePropertyName errorCountAfter -NotePropertyValue $script:ErrorCount -Force
            $joined|Add-Member -NotePropertyName handledError -NotePropertyValue ($script:ErrorCount -ne $before) -Force
            Write-GmOperationDiagnostic 'daemon-turn-consumer-returned' $null $joined
        }
    }catch{ } # An observation cannot replace the actual consumer result.

        if ($ownsConsumer -and $deferred -is [hashtable] -and $deferred.OrdinaryDeferredOperation -and
            $deferred.OrdinaryDeferredOperation.OrdinaryDeferredClosePending) {
            # The original close returned normally. Next tick authenticates the
            # pending source and can reuse only that source's frozen operation.
            $deferred.OrdinaryDeferredOperation.OrdinaryDeferredClosePending = $false
            return
        }
        # Preserve the consumer's established return for nested and ordinary callers.
        # The internal deferred-operation handle never leaves this owner.
        if($deferred -isnot [hashtable] -or !$deferred.OrdinaryDeferredOperation){return $deferred}
    } catch {
        if (!$useIdleHeartbeat) { throw }
        if (!$selectedPending -and !$admission.BodyStarted -and $_.Exception.Data['GmIdleHeartbeatDeferred'] -eq $true) { return }
        $data=$_.Exception.Data
        if ($selectedPending -and $admission.BodyStarted -and
            $data['GmInitialOwnerContentionOriginal'] -and
            (Test-GmClosedOriginalDeferral -FailureData $data -Original $data['GmInitialOwnerContentionOriginal'] -SessionPath $GameSessionPath -Outcome 1)) {
            $previous=if(Test-GmSameContentionOwner $script:GmInitialOwnerWait $IdleObservation){$script:GmInitialOwnerWait.delay}else{0L}
            $delay=Get-GmNextContentionDelayMilliseconds $previous
            $script:GmInitialOwnerWait=[pscustomobject]@{turnKey=$IdleObservation.turnKey;generation=$IdleObservation.generation;ownerIdentity=$IdleObservation.ownerIdentity;
                delay=$delay;due=((Get-GmContentionClockMilliseconds)+$delay)}
            return
        }
        $original=$data['GmTerminalHandoffOriginalProjection']
        $close=$data['OriginalOperationClose']
        if ($admission.BodyStarted -and (Test-GmClosedOriginalDeferral -FailureData $data -Original $original -SessionPath $GameSessionPath -Outcome 1)) {
            $observedKey=$data['GmTerminalHandoffObservedKey']
            if ($observedKey -isnot [string] -or [string]::IsNullOrWhiteSpace($observedKey)) { throw }
            # The client already owns terminalProcessing. Do not read or
            # write the observed-key file while that owner is settling. The
            # normal idle loop checks this existing generation-bound volatile
            # set before opening another participant. A later fresh generation
            # clears it through Load-ObservedTerminalRequestKeys.
            if ($script:ObservedTerminalGeneration -cne $close.identity.generationId) {
                $script:ObservedTerminalRequestKeys.Clear()
                $script:ObservedTerminalGeneration=$close.identity.generationId
            }
            [void]$script:ObservedTerminalRequestKeys.Add($observedKey)
            # The original participating operation really closed Outcome=1
            # because ownership moved to the browser client. Do not fabricate
            # an Outcome=0 receipt or claim turn acceptance. Retain the
            # distinct terminal-handoff return witness after exact closed
            # deferral and I/O settlement, for later normal owner shutdown.
            try {
                if ($capture.requestAdmitted -eq $true -and $null -ne $joined -and
                    $joined.terminalClose.outcome -eq 1 -and
                    $observedKey -ceq ("$($capture.turnIdentity.sessionId)|$($capture.turnIdentity.requestId)|$($capture.turnIdentity.turnNumber)")) {
                    foreach($name in @('requestSHA256','turnIdentity','requestAdmitted')){$joined|Add-Member -NotePropertyName $name -NotePropertyValue $capture.$name -Force}
                    $joined|Add-Member -NotePropertyName consumerReturned -NotePropertyValue $true -Force
                    $joined|Add-Member -NotePropertyName terminalHandoff -NotePropertyValue $true -Force
                    $joined|Add-Member -NotePropertyName observedTurnKey -NotePropertyValue $observedKey -Force
                    $joined|Add-Member -NotePropertyName daemonGuardOwnerId -NotePropertyValue $script:LinuxDaemonGuard.OwnerId -Force
                    $joined|Add-Member -NotePropertyName errorCountBefore -NotePropertyValue $before -Force
                    $joined|Add-Member -NotePropertyName errorCountAfter -NotePropertyValue $script:ErrorCount -Force
                    $joined|Add-Member -NotePropertyName handledError -NotePropertyValue ($script:ErrorCount -ne $before) -Force
                    Write-GmOperationDiagnostic 'daemon-turn-terminal-handoff-returned' $null $joined
                }
            }catch{ } # An observation cannot change the settled original result.
            return
        }
        throw
    }
}

function Process-TurnCore {
    param([string]$RequestPath,[string]$ExpectedIdleTurnKey,$TurnObservation=$null)

    if ($script:IsProcessing) { return }
    $script:IsProcessing = $true
    $turnProcessingStarted = $false
    $primaryDaemonReadFailure = $null
    # Local dynamic scope is inherited only by synchronous read-only
    # observations in this invocation, including the watchdog's exact
    # pre-effect reads; it is cleared before effect/status publication.
    $gmTerminalWaitIdentity = $null
    $sentWaitIdentity = $null
    $checkingPostTerminalSource = $false
    $checkingPostTerminalTrajectory = $false
    $pollingTerminalAfterDispatch = $false
    $clientOwnsTerminalHandoff = $false
    $initialPendingRead=$true

    try {
        Start-Sleep -Milliseconds 300
        # A watcher can see a request the client has already retired. Decide only from the admitted read.
        $pendingSnapshot = Read-GmPromptPending -Path $RequestPath -AllowMissing
        $initialPendingRead=$false
        if ($null -eq $pendingSnapshot) { return }
        $turnRequest = $pendingSnapshot.Request
        $turnNumber = $turnRequest.turnNumber
        $turnRequestKey = Get-TurnRequestKey -TurnRequest $turnRequest
        if ($ExpectedIdleTurnKey -and $turnRequestKey -cne $ExpectedIdleTurnKey) { return }
        $frozen = New-GmPromptOperation -PendingPath $RequestPath -ExpectedSourceHash $pendingSnapshot.Hash -LookupFrozen
        if ($frozen -and $frozen.OrdinaryDeferredClosePending) { return }
        if (Test-ObservedTerminalRequestKey -Key $turnRequestKey) {
            return
        }

        $samplingMismatch=$false
        if (-not (Test-TurnRequestHasPendingSnapshotContext -TurnRequest $turnRequest -RequestPath $RequestPath -ExpectedSourceHash $pendingSnapshot.Hash -SamplingMismatch ([ref]$samplingMismatch))) {
            if($samplingMismatch){return} # No coherent invalidity decision; do not suppress this request.
            Write-Log "  Skipping stale turn request without matching pending snapshot context (requestKey=$turnRequestKey)." -Level "WARN" -Color Yellow
            Add-ObservedTerminalRequestKey -Key $turnRequestKey
            return
        }

        if($null -ne $TurnObservation){
            $TurnObservation.requestSHA256=$pendingSnapshot.Hash
            $TurnObservation.turnIdentity=[pscustomobject]@{sessionId=$turnRequest.sessionId;requestId=$turnRequest.requestId;turnNumber=$turnRequest.turnNumber}
            $TurnObservation.requestAdmitted=$true
        }
        $script:TurnCount++
        $turnProcessingStarted = $true
        $turnStart = Get-Date

        $playerAction = if ($turnRequest.playerAction.Length -gt 80) {
            $turnRequest.playerAction.Substring(0, 77) + "..."
        } else { $turnRequest.playerAction }

        Write-Host ""
        Write-Log "Turn #${turnNumber}: $playerAction" -Level "TURN" -Color Green

        # The same signed source uses the already frozen advisory packet. Do
        # not rebuild lessons/scan the ledger just to discard the new text.
        # Re-validate source and identity in Dispatch-WithRetry, regardless.
        $retryFrozen = if ($frozen -and $frozen.LastDelivery.disposition -ceq 'not-written' -and
            $frozen.LastDelivery.phase -ceq 'terminal' -and $frozen.LastDelivery.reason -cin @('busy','not-ready')) { $frozen }
        $message = ''
        if (!$retryFrozen) {
            $null = Write-GmExperienceLessons
            $experiencePrompt = Get-GmExperiencePromptDigest
            $firstMortalBootstrapPrompt = Get-FirstMortalBootstrapPrompt -TurnRequest $turnRequest

            # Send processing command to CLI window
            $requestId = if ($turnRequest.requestId) { $turnRequest.requestId } else { "<missing-requestId>" }
            $message = $null
            if (-not [string]::IsNullOrWhiteSpace($firstMortalBootstrapPrompt)) {
                $message = Build-FirstMortalBootstrapDispatchMessage `
                    -TurnRequest $turnRequest `
                    -TurnNumber $turnNumber `
                    -RequestId $requestId `
                    -ExperiencePrompt $experiencePrompt `
                    -FirstMortalBootstrapPrompt $firstMortalBootstrapPrompt
            }

            if ($null -eq $message) {
            $message = "Process turn #$turnNumber (requestId=$requestId).$($script:GmContextPackDirective)$($script:GmDocPathDirective)$($script:GmSafeProbeDirective)$($script:GmSourceFallbackDirective)$($script:GmCompactTemplateDirective)$($script:GmExperienceLessonsDirective)$($experiencePrompt)$($firstMortalBootstrapPrompt)$($script:GmLiveTestRubricDirective)$($script:GmTurnHelperDirective) Read $GameSessionPath\input\turn_request.json and follow CLI_Agent_Daemon_Specification.md phases 0-4. You MUST read '$($script:CompactTurnOutputTemplatePath)', '$($script:CompactProgressionReportTemplatePath)', '$($script:CompactActorReasoningTemplatePath)', '$($script:CompactMortalNpcTemplatePath)', '$($script:CompactMortalFactionTemplatePath)', '$($script:CompactMortalLocationTemplatePath)', '$($script:CompactMortalSkillTemplatePath)', '$($script:CompactMortalExperienceTemplatePath)', '$($script:CompactAfterlifeChronicleTemplatePath)', and '$($script:CompactTempoAdvantageTemplatePath)' before opening large copied examples. Read '$($script:TaskGuideMainPath)' for phase rules; use '$($script:ExampleMainPath)' only when compact templates do not cover a route-specific shape.$($script:AfterlifeRealmGateDirective)$($script:AfterlifeExamplesDirective)$($script:AfterlifeCombatConditionsDirective)$($script:AfterlifeSpecialArtCombatEffectDirective) $($script:WeatherContractDirective) If this turn uses any GM-side [INK_FEATHER_ACTION: TAG], you MUST also read '$($script:InkFeatherExamplePath)' and write output/ink_feather_action_result.json with exact metadata, actionTag, resolved=true, costInFeathers, resolutionType, summary, and stateEvidence. The client validates correlated metadata, valid JSON, realm restrictions, progressionControl/progression report, gm_thoughts_markdown scope/reasoning, and structured actor coverage. Relevant actors in NPC scope MUST cover any structured actor updates such as NPCCoreChanges, UpdateNPCs, NPCGoalUpdates, or UpdateGuardians. If a Mortal World turn creates or updates NPCs, use '$($script:CompactMortalNpcTemplatePath)' before editing game_state/npcs/npc_core.json. If a Mortal World turn creates or updates factions, ranks, branches, chronicles, projects, faction relations, or faction sidecars, use '$($script:CompactMortalFactionTemplatePath)' before editing game_state/factions/*. If a Mortal World turn creates a durable location, changes current_location, edits world_map, or moves NPCs between map locations, use '$($script:CompactMortalLocationTemplatePath)' before editing game_state/world/* or NPC location ids. If a Mortal World turn teaches, practices, unlocks, or uses a concrete player skill, use '$($script:CompactMortalSkillTemplatePath)' before writing output/state; do not leave learned skills or active-skill mastery as prose-only text. If a Mortal World turn grants XP, resolves combat rewards, or crosses a level-up threshold, use '$($script:CompactMortalExperienceTemplatePath)' before editing game_state/player/experience.json; do not leave level progress prose-only. Use preGeneratedDices1d20 from the FIRST die for normal checks; afterlife spiritual conflicts use visible d20 values through diceAudit on contested exchange/resolve; gachaBaseResult is separate and does not consume visible dice. If playerAction contains [CHAOS_SEA_DIRECT_GACHA], treat it as a neutral direct pull from the Chaos Sea, not a Guardian-mediated pull, and preserve the exact cost phrase '<N> Чернильных Перьев' or '<N> Ink Feathers' because validation extracts prepaid cost from it. Guardian-mediated gacha is limited per Guardian per return from mortal life: Hostile=0, Wary/Neutral=1, Friendly=2, Devoted/Legendary=3. Guardian-mediated rarity upgrades are limited to Abode Power rarity ceiling bonus and completed relic_forging project bonus; Guardian reputation does not improve rarity odds. Charges reset only when the Soul returns to the Chaos Sea after a new mortal life. If a Guardian has no remaining charges this return, do NOT emit UpdateGuardians.processGacha for that Guardian. Direct /gacha remains neutral and does NOT consume Guardian charges. progressionControl in the request is authoritative. If progression is processed, write game_state/control/progression_report.json with exact sessionId/requestId/turnNumber copied from the CURRENT turn_request.json plus exact bounded processed cycle counts and new last-* markers. If progressionControl.afterlifeCatchupRequired=true, process only afterlifeCatchupSummaryEventsRequired summary outcomes and do NOT simulate raw elapsed cycles one by one. TERMINAL CHECKLIST: write EXACTLY ONE terminal signal for this request; use either ready/turn_complete.json OR ready/turn_error.json, never both; copy exact sessionId/requestId/turnNumber from the CURRENT turn_request.json; never delete or rewrite input/turn_request.json; write the terminal signal as the LAST step. If you write both terminal files or wrong metadata, the client will reject the terminal phase as protocol failure and write game_state/control/terminal_protocol_failure_request.json. validation_repair_request.json is only for accepted terminal completion with invalid resulting state."

            $message += " If a Mortal World turn resolves open combat, enemy exchange, combat XP, active-skill combat mastery, or combat resource changes, you MUST read '$($script:CompactMortalCombatTemplatePath)' before writing output/state and leave /бой useful through game_state/combat/combat_log.json plus enemies/allies when relevant."
            }
        }
        $completionPath = Join-Path $ReadyDir "turn_complete.json"
        $errorPath = Join-Path $ReadyDir "turn_error.json"
        $terminalSignal = Get-CorrelatedTerminalSignal -TurnRequest $turnRequest -CompletionPath $completionPath -ErrorPath $errorPath
        $dispatchDiagnostics = New-GmDispatchDiagnostics -Status "preexisting-terminal"
        $missingHarnessTool = $null

        if ($null -eq $terminalSignal) {
            $dispatchMaxWaitSeconds = if ($TurnTimeout -gt 0 -and $TurnTimeout -lt $script:BridgeDispatchMaxWaitSeconds) { $TurnTimeout } else { $script:BridgeDispatchMaxWaitSeconds }
            $dispatchDiagnostics = Dispatch-WithRetry -Message $message -PendingPath $RequestPath -ExpectedSourceHash $pendingSnapshot.Hash -OperationKind turn -ReturnDetails -MaxWaitSeconds $dispatchMaxWaitSeconds -Operation $frozen
            if (Test-GmPromptDispatchPaused $dispatchDiagnostics) {
                Write-Log "  Turn cancelled while waiting for bridge turn dispatch" -Level "WARN" -Color Yellow
                Write-GmTrajectoryRecord `
                    -Kind "turn" `
                    -Mode "ordinary" `
                    -RequestObject $turnRequest `
                    -Dispatch $dispatchDiagnostics `
                    -ValidationStatus "not_run" `
                    -RepairStatus "interrupted" `
                    -StartedAtUtc $turnStart.ToUniversalTime() `
                    -DurationSeconds ((Get-Date) - $turnStart).TotalSeconds `
                    -MissingHarnessTool "turn_cancelled_before_dispatch"
                return
            }

            if ($dispatchDiagnostics.Status -eq "bridge-dispatch-timeout") {
                if (-not (Test-GmPromptSourceCurrent -Path $RequestPath -Hash $pendingSnapshot.Hash)) { return }
                $delivery = $dispatchDiagnostics.PromptDelivery
                if ($dispatchDiagnostics.FrozenOperation -and $delivery.operationId -and $delivery.phase -ceq 'terminal' -and
                    $delivery.disposition -ceq 'not-written' -and $delivery.reason -cin @('busy','not-ready')) {
                    # Dispatch-WithRetry correlated the entire immutable operation.
                    # No input was written: no story outcome, watchdog, or
                    # terminal error. Release the claim only after original close.
                    $dispatchDiagnostics.FrozenOperation.OrdinaryDeferredClosePending = $true
                    $script:TurnCount--
                    $turnProcessingStarted = $false
                    return @{ OrdinaryDeferredOperation = $dispatchDiagnostics.FrozenOperation }
                }
                $script:ErrorCount++
                Write-Log "  GM bridge did not accept dispatch before the dispatch timeout; emitting daemon terminal error." -Level "ERROR" -Color Red
                $missingHarnessTool = "gm_bridge_dispatch_unavailable"
                $dispatchTerminalSignal = @{
                    sessionId = $turnRequest.sessionId
                    requestId = $turnRequest.requestId
                    turnNumber = $turnNumber
                    status = "error"
                    harnessSource = "gm_bridge_dispatch_unavailable"
                    timestamp = (Get-Date).ToUniversalTime().ToString("o")
                    error = "GM bridge did not accept dispatch before the dispatch timeout."
                }
                Write-GmCanonicalText -SessionPath $GameSessionPath -Path $errorPath -Value ($dispatchTerminalSignal | ConvertTo-Json -Depth 4)
                Write-GmTrajectoryRecord `
                    -Kind "turn" `
                    -Mode "ordinary" `
                    -RequestObject $turnRequest `
                    -Dispatch $dispatchDiagnostics `
                    -ValidationStatus "rejected" `
                    -TerminalSignal ([pscustomobject]@{
                        Path = $errorPath
                        Kind = "error"
                        Signal = [pscustomobject]$dispatchTerminalSignal
                    }) `
                    -StartedAtUtc $turnStart.ToUniversalTime() `
                    -DurationSeconds ((Get-Date) - $turnStart).TotalSeconds `
                    -MissingHarnessTool $missingHarnessTool
                Add-ObservedTerminalRequestKey -Key $turnRequestKey
                return
            }
        }
        elseif ($terminalSignal.Kind -eq "conflict") {
            Write-Log "  Detected conflicting correlated terminal signals for the same turn. Waiting stops as protocol failure; client should emit terminal_protocol_failure_request.json." -Level "ERROR" -Color Red
        }
        else {
            Write-Log "  Found correlated terminal signal already present; completing without re-dispatch" -Level "WARN" -Color Yellow
        }

        if ($script:LinuxDaemonGuard -and $dispatchDiagnostics.Status -ceq 'sent' -and
            $turnRequest.requestId -cmatch '^[0-9a-f]{32}$' -and
            $pendingSnapshot.Observation.generation -cmatch '^[0-9a-f]{32}$') {
            $sentWaitIdentity = @{actionId=$turnRequest.requestId;generation=$pendingSnapshot.Observation.generation}
        }
        $gmTerminalWaitIdentity = $sentWaitIdentity
        # Wait for terminal signal
        # A captured correlated terminal may still be logged after client consumption.
        # Replacement bytes never inherit that observation; no new terminal writes use this exception.
        $checkingPostTerminalSource = $true
        if (-not (Test-GmPromptSourceCurrent -Path $RequestPath -Hash $pendingSnapshot.Hash) -and
            ($null -eq $terminalSignal -or (Test-GmDaemonPath $RequestPath))) { return }
        $checkingPostTerminalSource = $false
        $elapsed = 0
        $artifactWriteStallWatchState = @{}
        # A known terminal result cannot enter the wait loop or use its payload baseline.
        $outputWithoutTerminalWatchState = if ($null -eq $terminalSignal) {
            New-GmOutputWithoutTerminalWatchState
        }

        while ($null -eq $terminalSignal -and ($TurnTimeout -le 0 -or $elapsed -lt $TurnTimeout)) {
            # A pending ordinary turn is not a retry of an effect. Pace fresh
            # observations so they do not compete continuously with the GM's
            # writers. Preserve each existing 15s watchdog/60s heartbeat cut
            # and the exact configured sleep budget; no authority survives a poll.
            $pollDelay=if($elapsed -lt 1){1}elseif($elapsed -lt 3){2}elseif($elapsed -lt 7){4}else{8}
            $pollDelay=[Math]::Min($pollDelay,15-($elapsed % 15))
            if($TurnTimeout -gt 0){$pollDelay=[Math]::Min($pollDelay,$TurnTimeout-$elapsed)}
            Start-Sleep -Seconds $pollDelay
            $elapsed+=$pollDelay

            $gmTerminalWaitIdentity = $sentWaitIdentity
            # The original request and pending snapshot are checked together;
            # the same witnessed read returns the exact Ready/error pair.
            # None of this DATA survives the current poll iteration.
            $samplingMismatch=$false
            $terminalCohort=$null
            if (-not (Test-TurnRequestHasPendingSnapshotContext -TurnRequest $turnRequest -RequestPath $RequestPath -ExpectedSourceHash $pendingSnapshot.Hash -SamplingMismatch ([ref]$samplingMismatch) -TerminalPaths @($completionPath,$errorPath) -TerminalCohort ([ref]$terminalCohort))) {
                if($samplingMismatch){return}
                Write-Log "  Turn wait closed because the client no longer has matching pending snapshot context. The client likely consumed the terminal signal first." -Level "WARN" -Color Yellow
                Add-ObservedTerminalRequestKey -Key $turnRequestKey
                break
            }

            $pollingTerminalAfterDispatch = $dispatchDiagnostics.Status -ceq 'sent'
            $terminalSignal = Get-CorrelatedTerminalSignal -TurnRequest $turnRequest -CompletionPath $completionPath -ErrorPath $errorPath -TerminalCohort $terminalCohort
            $terminalCohort=$null
            $pollingTerminalAfterDispatch = $false
            $checkingPostTerminalSource = $true
            if (-not (Test-GmPromptSourceCurrent -Path $RequestPath -Hash $pendingSnapshot.Hash) -and
                ($null -eq $terminalSignal -or (Test-GmDaemonPath $RequestPath))) { return }
            $checkingPostTerminalSource = $false

            $gmTerminalWaitIdentity = $null
            # Watchdog snapshots are also pre-effect reads of the same sent
            # original. If the browser has begun terminalProcessing between
            # the terminal cohort and a diagnostic read, allow only the
            # existing exact typed handoff. Never carry it into a mutation.
            $idleReturned=$false
            if ($null -eq $terminalSignal -and $elapsed % 15 -eq 0) {
                $gmTerminalWaitIdentity = $sentWaitIdentity
                $idleReturned=Test-GmBridgeReturnedIdleWithoutTerminalSignal -ElapsedSeconds $elapsed
                $gmTerminalWaitIdentity = $null
            }
            if ($idleReturned) {
                $gmTerminalWaitIdentity = $sentWaitIdentity
                if (-not (Test-GmPromptSourceCurrent -Path $RequestPath -Hash $pendingSnapshot.Hash)) { return }
                $gmTerminalWaitIdentity = $null
                $script:ErrorCount++
                Write-Log "  GM bridge returned to idle without a correlated terminal signal; emitting daemon terminal error instead of waiting for full timeout." -Level "ERROR" -Color Red
                $missingHarnessTool = "gm_bridge_idle_without_terminal_signal"
                $idleTerminalSignal = @{
                    sessionId = $turnRequest.sessionId
                    requestId = $turnRequest.requestId
                    turnNumber = $turnNumber
                    status = "error"
                    harnessSource = "gm_bridge_idle_without_terminal_signal"
                    timestamp = (Get-Date).ToUniversalTime().ToString("o")
                    error = "GM bridge returned to idle without a correlated terminal signal."
                }
                Write-GmCanonicalText -SessionPath $GameSessionPath -Path $errorPath -Value ($idleTerminalSignal | ConvertTo-Json -Depth 4)
                $terminalSignal = [pscustomobject]@{
                    Path = $errorPath
                    Kind = "error"
                    Signal = [pscustomobject]$idleTerminalSignal
                }
                break
            }

            if ($null -eq $terminalSignal -and $elapsed % 15 -eq 0) {
                $gmTerminalWaitIdentity = $sentWaitIdentity
                $payloadStall = Test-GmOutputWithoutTerminalSignal -ElapsedSeconds $elapsed -WatchState $outputWithoutTerminalWatchState
                if (-not (Test-GmPromptSourceCurrent -Path $RequestPath -Hash $pendingSnapshot.Hash)) { return }
                $gmTerminalWaitIdentity = $null
                if ($null -ne $payloadStall -and $payloadStall.isStalled) {
                    $script:ErrorCount++
                    Write-Log "  GM wrote turn payload files without a correlated terminal signal; emitting daemon terminal error before indefinite wait." -Level "ERROR" -Color Red
                    $missingHarnessTool = "gm_output_without_terminal_signal"
                    $payloadCleanup = Stop-GmBridgeAfterTurnTimeout -TurnRequest $turnRequest -ElapsedSeconds $elapsed -Reason "gm_output_without_terminal_signal"
                    if (-not (Test-GmPromptSourceCurrent -Path $RequestPath -Hash $pendingSnapshot.Hash)) { return }
                    $payloadStall | Add-Member -NotePropertyName timeoutBridgeCleanup -NotePropertyValue $payloadCleanup -Force
                    [void](Write-DaemonJsonFileBestEffort -Path $OutputWithoutTerminalReportFile -Payload $payloadStall -Depth 10)
                    $payloadTerminalSignal = @{
                        sessionId = $turnRequest.sessionId
                        requestId = $turnRequest.requestId
                        turnNumber = $turnNumber
                        status = "error"
                        harnessSource = "gm_output_without_terminal_signal"
                        timestamp = (Get-Date).ToUniversalTime().ToString("o")
                        error = "GM wrote turn payload files without a correlated terminal signal."
                        changedFiles = $payloadStall.changedFiles
                        outputWithoutTerminal = $payloadStall
                    }
                    Write-GmCanonicalText -SessionPath $GameSessionPath -Path $errorPath -Value ($payloadTerminalSignal | ConvertTo-Json -Depth 12)
                    $terminalSignal = [pscustomobject]@{
                        Path = $errorPath
                        Kind = "error"
                        Signal = [pscustomobject]$payloadTerminalSignal
                    }
                    break
                }

                $gmTerminalWaitIdentity = $sentWaitIdentity
                $artifactStall = Test-GmBridgeArtifactWritingStall -ElapsedSeconds $elapsed -WatchState $artifactWriteStallWatchState
                if (-not (Test-GmPromptSourceCurrent -Path $RequestPath -Hash $pendingSnapshot.Hash)) { return }
                $gmTerminalWaitIdentity = $null
                if ($null -ne $artifactStall -and $artifactStall.isStalled) {
                    $script:ErrorCount++
                    Write-Log "  GM bridge appears stalled while preparing turn artifacts; emitting daemon terminal error before full timeout." -Level "ERROR" -Color Red
                    $missingHarnessTool = "gm_bridge_artifact_write_stall"
                    $artifactCleanup = Stop-GmBridgeAfterTurnTimeout -TurnRequest $turnRequest -ElapsedSeconds $elapsed -Reason "gm_bridge_artifact_write_stall"
                    if (-not (Test-GmPromptSourceCurrent -Path $RequestPath -Hash $pendingSnapshot.Hash)) { return }
                    $artifactStall | Add-Member -NotePropertyName timeoutBridgeCleanup -NotePropertyValue $artifactCleanup -Force
                    [void](Write-DaemonJsonFileBestEffort -Path $ArtifactWriteStallReportFile -Payload $artifactStall -Depth 10)
                    $artifactTerminalSignal = @{
                        sessionId = $turnRequest.sessionId
                        requestId = $turnRequest.requestId
                        turnNumber = $turnNumber
                        status = "error"
                        harnessSource = "gm_bridge_artifact_write_stall"
                        timestamp = (Get-Date).ToUniversalTime().ToString("o")
                        error = "GM bridge appears stalled while preparing turn artifacts."
                        artifactWriteStall = $artifactStall
                    }
                    Write-GmCanonicalText -SessionPath $GameSessionPath -Path $errorPath -Value ($artifactTerminalSignal | ConvertTo-Json -Depth 12)
                    $terminalSignal = [pscustomobject]@{
                        Path = $errorPath
                        Kind = "error"
                        Signal = [pscustomobject]$artifactTerminalSignal
                    }
                    break
                }
            }

            if ($elapsed % 60 -eq 0) {
                Write-Log "  Waiting... (${elapsed}s)" -Color DarkGray
                Update-DaemonProcessingHeartbeat -TurnNumber $turnNumber -ElapsedSeconds $elapsed
            }
        }

        $gmTerminalWaitIdentity = $null
        if ($TurnTimeout -gt 0 -and $elapsed -ge $TurnTimeout -and $null -eq $terminalSignal) {
            if (-not (Test-GmPromptSourceCurrent -Path $RequestPath -Hash $pendingSnapshot.Hash)) { return }
            $script:ErrorCount++
            Write-Log "  Timeout after ${elapsed}s" -Level "ERROR" -Color Red
            $dispatchDiagnostics.Timeout = $true
            $missingHarnessTool = "gm_turn_timeout"
            $timeoutBridgeCleanup = Stop-GmBridgeAfterTurnTimeout -TurnRequest $turnRequest -ElapsedSeconds $elapsed
            if (-not (Test-GmPromptSourceCurrent -Path $RequestPath -Hash $pendingSnapshot.Hash)) { return }
            $timeoutSignal = @{
                sessionId = $turnRequest.sessionId
                requestId = $turnRequest.requestId
                turnNumber = $turnNumber
                status = "error"
                harnessSource = "gm_daemon_timeout"
                timestamp = (Get-Date).ToUniversalTime().ToString("o")
                error = "Timeout after ${elapsed}s"
                timeoutBridgeCleanup = $timeoutBridgeCleanup
            }
            Write-GmCanonicalText -SessionPath $GameSessionPath -Path $errorPath -Value ($timeoutSignal | ConvertTo-Json -Depth 8)
            $terminalSignal = [pscustomobject]@{
                Path = $errorPath
                Kind = "error"
                Signal = [pscustomobject]$timeoutSignal
            }
        }

        # Check terminal outcome
        if ($null -ne $terminalSignal -and $terminalSignal.Kind -eq "conflict") {
            $duration = ((Get-Date) - $turnStart).TotalSeconds
            Write-Log "  Terminal protocol conflict ($([math]::Round($duration, 1))s): both turn_complete.json and turn_error.json match the same request" -Level "TURN" -Color Red
            Write-GmTrajectoryRecord `
                -Kind "turn" `
                -Mode "ordinary" `
                -RequestObject $turnRequest `
                -Dispatch $dispatchDiagnostics `
                -ValidationStatus "rejected" `
                -TerminalSignal $terminalSignal `
                -StartedAtUtc $turnStart.ToUniversalTime() `
                -DurationSeconds $duration `
                -MissingHarnessTool "terminal_signal_conflict"
        }
        elseif ($null -ne $terminalSignal -and $terminalSignal.Kind -eq "success") {
            $duration = ((Get-Date) - $turnStart).TotalSeconds
            $repairGraceMs = if ($dispatchDiagnostics.Status -eq "preexisting-terminal") { 0 } else { $script:CorrelatedRepairGraceMilliseconds }
            $repairObservationDeferred = $false
            $correlatedRepair = Wait-CorrelatedValidationRepairRequest -TurnRequest $turnRequest -GraceMilliseconds $repairGraceMs -Deferred ([ref]$repairObservationDeferred)
            # The terminal signal is correlated, but the client may already own
            # terminalProcessing. Carry the original dispatched identity only into
            # the trajectory producer's optional before-publication observations.
            $checkingPostTerminalTrajectory = $null -ne $sentWaitIdentity
            if ($null -ne $correlatedRepair) {
                Write-Log "  Done, but correlated validation repair is pending ($([math]::Round($duration, 1))s)" -Level "TURN" -Color Yellow
                Write-GmTrajectoryRecord `
                    -Kind "turn" `
                    -Mode "ordinary" `
                    -RequestObject $turnRequest `
                    -Dispatch $dispatchDiagnostics `
                    -ValidationStatus "rejected" `
                    -IssueKinds (Get-GmTrajectoryIssueKinds -RequestObject $correlatedRepair) `
                    -RepairPacketRefs (Get-GmTrajectoryRepairPacketRefs -RequestObject $correlatedRepair) `
                    -ValidationDiagnostics (Get-GmTrajectoryValidationDiagnostics -RequestObject $correlatedRepair) `
                    -RepairPacketDiagnostics (Get-GmTrajectoryRepairPacketDiagnostics -RequestObject $correlatedRepair) `
                    -RepairAttempts (Get-GmValidationRepairAttempt -RepairRequest $correlatedRepair) `
                    -RepairStatus "requested" `
                    -TerminalSignal $terminalSignal `
                    -StartedAtUtc $turnStart.ToUniversalTime() `
                    -DurationSeconds $duration `
                    -PrePublicationTerminalWait $sentWaitIdentity
            }
            elseif ($repairObservationDeferred) {
                Write-Log "  Terminal success observed; client repair status still unknown." -Level "TURN" -Color Yellow
                Write-GmTrajectoryRecord `
                    -Kind "turn" `
                    -Mode "ordinary" `
                    -RequestObject $turnRequest `
                    -Dispatch $dispatchDiagnostics `
                    -ValidationStatus "not_run" `
                    -TerminalSignal $terminalSignal `
                    -StartedAtUtc $turnStart.ToUniversalTime() `
                    -DurationSeconds $duration `
                    -PrePublicationTerminalWait $sentWaitIdentity
            }
            else {
                Write-Log "  Done ($([math]::Round($duration, 1))s)" -Level "TURN" -Color Green
                Write-GmTrajectoryRecord `
                    -Kind "turn" `
                    -Mode "ordinary" `
                    -RequestObject $turnRequest `
                    -Dispatch $dispatchDiagnostics `
                    -ValidationStatus "accepted" `
                    -TerminalSignal $terminalSignal `
                    -StartedAtUtc $turnStart.ToUniversalTime() `
                    -DurationSeconds $duration `
                    -PrePublicationTerminalWait $sentWaitIdentity
            }
            $checkingPostTerminalTrajectory = $false
        }
        elseif ($null -ne $terminalSignal -and $terminalSignal.Kind -eq "error") {
            $duration = ((Get-Date) - $turnStart).TotalSeconds
            try {
                $errorSignal = $terminalSignal.Signal
                $errorMessage = if ($errorSignal.error) { $errorSignal.error } else { "Unknown GM error" }
                Write-Log "  Terminal error ($([math]::Round($duration, 1))s): $errorMessage" -Level "TURN" -Color Yellow
            }
            catch {
        Assert-GmNotDaemonReadFailure $_
                Write-Log "  Terminal error ($([math]::Round($duration, 1))s): unreadable turn_error.json" -Level "TURN" -Color Yellow
            }
            if ([string]::IsNullOrWhiteSpace($missingHarnessTool)) {
                $missingHarnessTool = Get-MissingHarnessToolFromTerminalError -TerminalSignal $terminalSignal
            }
            Write-GmTrajectoryRecord `
                -Kind "turn" `
                -Mode "ordinary" `
                -RequestObject $turnRequest `
                -Dispatch $dispatchDiagnostics `
                -ValidationStatus "rejected" `
                -TerminalSignal $terminalSignal `
                -StartedAtUtc $turnStart.ToUniversalTime() `
                -DurationSeconds $duration `
                -MissingHarnessTool $missingHarnessTool
        }

        if ($null -ne $terminalSignal) {
            Add-ObservedTerminalRequestKey -Key $turnRequestKey
        }
    }
    catch {
        if (Test-GmDaemonReadFailure $_) {
            $primaryDaemonReadFailure = $_
            if ($initialPendingRead -and $ExpectedIdleTurnKey -and !$turnProcessingStarted) {
                $owner=$_.Exception.Data['GmInitialOwnerContention']
                $context=$global:BoeMainOperationContext
                $keyParts=$ExpectedIdleTurnKey.Split('|')
                if ($owner -and $context -and !$context.lost -and !$context.publicationUncertain -and $context.originalClose -and
                    $keyParts.Count -eq 3 -and $owner.actionId -ceq $keyParts[1] -and
                    $owner.generation -ceq $context.originalClose.identity.generationId -and
                    $owner.phase -cin @('preparing','terminalProcessing') -and $owner.memberPath -ceq 'input/turn_request.json') {
                    $_.Exception.Data['GmInitialOwnerContentionOriginal']=$context.originalClose
                }
            }
            if ($gmTerminalWaitIdentity -or $checkingPostTerminalSource -or $pollingTerminalAfterDispatch -or $checkingPostTerminalTrajectory) {
                $handoffIdentity = if ($checkingPostTerminalTrajectory) { $sentWaitIdentity } else { $gmTerminalWaitIdentity }
                $clientOwnsTerminalHandoff = Test-GmTerminalProcessingHandoff $_ $pendingSnapshot $terminalSignal $pollingTerminalAfterDispatch $handoffIdentity
            }
        }
        Assert-GmNotDaemonReadFailure $_
        $script:ErrorCount++
        Write-Log "  Error: $_" -Level "ERROR" -Color Red
    }
    finally {
        try {
            # Stale or already-observed hints never entered turn processing.
            # They do not publish a new status while the client is finishing.
            # A lost original scope cannot safely admit a follow-up status write.
            $gmTerminalWaitIdentity = $null
            $lostOriginalRead = $null -ne $primaryDaemonReadFailure -and
                $global:BoeMainOperationContext -and $global:BoeMainOperationContext.lost
            if ($turnProcessingStarted -and !$lostOriginalRead -and !$clientOwnsTerminalHandoff) {
                try {
                    Write-DaemonStatus -Status "running" -Reason "turn_processing_finished"
                } catch {
                    if ($null -eq $primaryDaemonReadFailure) { throw }
                    $primaryDaemonReadFailure.Exception.Data['GmTurnStatusFinalizationFailure'] = $_.Exception
                    Write-GmOperationDiagnostic 'turn-status-after-original-read-failure' $_ $global:BoeMainOperationContext
                }
            }
        } finally {
            $script:IsProcessing = $false
        }
    }
}

function Process-RepairRequest {
    param([string]$RepairPath)
    if ($script:LinuxDaemonGuard) { $script:LinuxDaemonGuard.Validate() }
    $ownsConsumer = $null -eq $global:BoeMainOperationContext
    $pacedOwner = $ownsConsumer -and $null -ne $script:LinuxDaemonGuard
    # Only a confirmed before-body refusal establishes this advisory wait.
    # Neither a pending path nor its wait admits any command or identifies a
    # generation. The next due attempt still authenticates the fresh source.
    $prior = $null
    if ($pacedOwner) {
        $prior = $script:GmRepairDispatchDeferredWait
        if ($prior -and ($prior.session -cne $GameSessionPath -or $prior.path -cne $RepairPath)) {
            $prior = $null
            $script:GmRepairDispatchDeferredWait = $null
        }
        if ($prior -and (Get-GmContentionClockMilliseconds) -lt $prior.due) { return }
    }
    $admission = @{ BodyStarted = $false }
    try {
        $deferred = Invoke-GmParticipatingConsumer $GameSessionPath {
            $admission.BodyStarted = $true
            Process-RepairRequestCore -RepairPath $RepairPath
        } -RepairWait
        if ($pacedOwner) { $script:GmRepairDispatchDeferredWait = $null }
    }
    catch {
        if ($pacedOwner -and !$admission.BodyStarted -and (Test-GmBrowserPhaseDeferral $_)) {
            $previous = if ($prior) { $prior.delay } else { 0L }
            $delay = Get-GmNextContentionDelayMilliseconds $previous
            $script:GmRepairDispatchDeferredWait = [pscustomobject]@{session=$GameSessionPath;path=$RepairPath;
                delay=$delay;due=((Get-GmContentionClockMilliseconds)+$delay)}
            Write-GmOperationDiagnostic 'daemon-repair-dispatch-before-body-deferred' $_
            return
        }
        if ($pacedOwner) { $script:GmRepairDispatchDeferredWait = $null }
        $watch = $script:ActiveValidationRepairWatch
        if ($ownsConsumer -and $script:LinuxDaemonGuard -and $watch -and
            (Test-GmRepairWatchClosedHandoff $_ $watch)) {
            # A real repair was already sent. A refused optional diagnostic
            # must not redispatch it; keep the existing claimed watch.
            Set-GmRepairWatchPacedDeferral $watch $_
            return
        }
        throw
    }
    if ($ownsConsumer -and $deferred -is [hashtable] -and $deferred.DeferredInputOperation) {
        $deferred.DeferredInputOperation.DeferredInputClosePending = $false
    }
}

function Process-RepairRequestCore {
    param([string]$RepairPath)

    try {
        $pendingSnapshot = Read-GmPromptPending -Path $RepairPath -AllowMissing
        if ($null -eq $pendingSnapshot) { return }
        $fileInfo = [pscustomobject]@{LastWriteTimeUtc=$pendingSnapshot.LastWriteTimeUtc}
        $sameWrite = $fileInfo.LastWriteTimeUtc -eq $script:LastRepairRequestWrite
        $deferredClaim = $script:LastRepairRequestDeferredInput
        if ($fileInfo.LastWriteTimeUtc -lt $script:LastRepairRequestWrite -or
            ($sameWrite -and (!$deferredClaim -or $deferredClaim.PendingPath -cne $RepairPath))) { return }
        $repair = $pendingSnapshot.Request
        try {
            $turnNumber = if ($repair.turnNumber) { [int]$repair.turnNumber } else { -1 }
            $attempt = if ($repair.revalidationAttempt) { [int]$repair.revalidationAttempt } else { 1 }
        } catch {
            # A malformed packet is still claimed once; it has no busy proof.
            $script:LastRepairRequestWrite = $fileInfo.LastWriteTimeUtc
            $script:LastRepairRequestDeferredInput = $null
            throw
        }
        $requestId = if ($repair.requestId) { $repair.requestId } else { "<missing-requestId>" }
        $frozen = New-GmPromptOperation -PendingPath $RepairPath -ExpectedSourceHash $pendingSnapshot.Hash -OperationKind repair -OperationRevision ([string]$attempt) -LookupFrozen
        if (($frozen -and $frozen.DeferredInputClosePending) -or
            ($sameWrite -and $deferredClaim.SourceHash -ceq $pendingSnapshot.Hash -and !$frozen)) { return }
        # Keep the pre-dispatch claim on every path except the explicitly
        # retained zero-write case. A distinct replacement may share the mtime.
        $script:LastRepairRequestWrite = $fileInfo.LastWriteTimeUtc
        $script:LastRepairRequestDeferredInput = $null
        $hasDiagnosticOnlyMetadata = Test-ProtocolRequestUsesDiagnosticOnlyMetadata -RequestObject $repair

        $message = ''
        if (-not $frozen) {
            $summary = @()
            if ($repair.summaryGroups) {
                foreach ($group in @($repair.summaryGroups | Select-Object -First 6)) {
                    if ($group) { $summary += "- $group" }
                }
            }

            $topErrors = @()
            if ($repair.errors) {
                foreach ($err in @($repair.errors | Select-Object -First 5)) {
                    $code = if ($err.code) { $err.code } else { "validation_error" }
                    $category = if ($err.category) { $err.category } else { "StateConsistency" }
                    $section = if ($err.section) { $err.section } else { "General" }
                    $msg = if ($err.message) { $err.message } else { "Unknown validation error" }
                    $expected = if ($err.expected) { " Expected: $($err.expected)" } else { "" }
                    $actual = if ($err.actual) { " Actual: $($err.actual)" } else { "" }
                    $hint = if ($err.repairHint) { " Hint: $($err.repairHint)" } else { "" }
                    $topErrors += "- [$category/$section/$code] $msg$expected$actual$hint"
                }
            }

            $repairPacketKinds = @()
            foreach ($packetCollectionName in @("harnessRepairPackets", "repairPackets")) {
                $packetCollection = $repair.PSObject.Properties[$packetCollectionName]
                if ($null -ne $packetCollection -and $null -ne $packetCollection.Value) {
                    foreach ($packet in @($packetCollection.Value)) {
                        if ($null -ne $packet.kind -and -not [string]::IsNullOrWhiteSpace([string]$packet.kind)) {
                            $repairPacketKinds += [string]$packet.kind
                        }
                    }
                }
            }

            $issueCodes = @()
            if ($repair.errors) {
                foreach ($err in @($repair.errors)) {
                    if ($err.code) { $issueCodes += [string]$err.code }
                }
            }

            $hasAcceptedTurnOutputArtifactRepair = @($repairPacketKinds | Where-Object { [string]::Equals($_, "accepted_turn_output_artifact_repair", [System.StringComparison]::OrdinalIgnoreCase) }).Count -gt 0
            $hasMortalLocationMaterializationRepair = @($repairPacketKinds | Where-Object { [string]::Equals($_, "mortal_location_materialization_repair", [System.StringComparison]::OrdinalIgnoreCase) }).Count -gt 0
            $hasEffectMaterializationRepair = @($repairPacketKinds | Where-Object { [string]::Equals($_, "effect_materialization_repair", [System.StringComparison]::OrdinalIgnoreCase) }).Count -gt 0
            $hasResourceSemanticOmissionRepair = @($repairPacketKinds | Where-Object { [string]::Equals($_, "resource_semantic_omission_repair", [System.StringComparison]::OrdinalIgnoreCase) }).Count -gt 0
            $requiresFullTurnResubmission = ($repair.fullTurnResubmissionRequired -eq $true) -or
                $hasMortalLocationMaterializationRepair -or
                $hasEffectMaterializationRepair -or
                $hasResourceSemanticOmissionRepair
            $hasGuardianPendingCreationRepair = @($repairPacketKinds | Where-Object { [string]::Equals($_, "guardian_pending_creation_materialization_repair", [System.StringComparison]::OrdinalIgnoreCase) }).Count -gt 0
            $hasGuardianTradeInventoryRepair = @($repairPacketKinds | Where-Object { [string]::Equals($_, "guardian_trade_inventory_resolution_repair", [System.StringComparison]::OrdinalIgnoreCase) }).Count -gt 0
            $hasStalePlayerFacingOutputRepair = @($issueCodes | Where-Object { [string]::Equals($_, "accepted_turn_stale_player_facing_output_after_canonical_repair", [System.StringComparison]::OrdinalIgnoreCase) }).Count -gt 0
            $hasGuardianPendingCreationIssue = @($issueCodes | Where-Object {
                [string]::Equals($_, "guardian_materialized_without_create_surface", [System.StringComparison]::OrdinalIgnoreCase) -or
                [string]::Equals($_, "stale_pending_guardian_creation_after_materialization", [System.StringComparison]::OrdinalIgnoreCase) -or
                [string]::Equals($_, "pending_guardian_creation_missing_materialized_guardian", [System.StringComparison]::OrdinalIgnoreCase) -or
                [string]::Equals($_, "pending_guardian_creation_unresolved_after_startup_turn", [System.StringComparison]::OrdinalIgnoreCase)
            }).Count -gt 0
            $hasGuardianTradeInventoryIssue = @($issueCodes | Where-Object {
                [string]::Equals($_, "guardian_trade_request_missing_guardian_resolution", [System.StringComparison]::OrdinalIgnoreCase) -or
                [string]::Equals($_, "guardian_trade_request_missing_inventory_resolution", [System.StringComparison]::OrdinalIgnoreCase) -or
                [string]::Equals($_, "guardian_trade_request_missing_receipt_resolution", [System.StringComparison]::OrdinalIgnoreCase)
            }).Count -gt 0
            $outputArtifactRepairDirective = if ($hasAcceptedTurnOutputArtifactRepair -or $hasStalePlayerFacingOutputRepair) {
                " You MUST read '$($script:CompactOutputArtifactRepairTemplatePath)' before any broad repair examples. For accepted_turn_output_artifact_repair, harnessRepairPackets[].targetFiles is the exact allowlist. Rewrite only listed artifacts; if output/debug_logs.json is absent, preserve it unchanged, and if listed, preserve its full Actor Brain blocks and exact journal/ledger surfaces. Do not mention JSON, validation, repair, canonical state, arrays, file paths, field names, or storage mechanics inside narrative_response.response. Do not touch canonical game_state files unless the current request still lists canonical errors; if it does, finish every canonical write before dependent output because freshness follows the latest actual canonical-target write, not repair start."
            } else {
                ""
            }
            $mortalLocationRepairDirective = if ($hasMortalLocationMaterializationRepair) {
                " For mortal_location_materialization_repair, you MUST read '$($script:CompactMortalLocationTemplatePath)' and the current packet before editing anything. The client restored the validated pre-turn baseline before dispatch. Perform full-turn resubmission for this same request: regenerate one complete coherent raw response containing every intended location, actor, faction, item, narrative, interface, and other changed output named by requiredResubmissionPaths/resubmissionObligations. Do not patch canonical world_map/current_location/location_identity_index files in place, submit only the named leaf, reuse stale output, make a formatting-only rewrite, or send only validation_repair_ready.json."
            } else {
                ""
            }
            $acceptedMechanicsFullTurnRepairDirective = if ($hasEffectMaterializationRepair -or $hasResourceSemanticOmissionRepair) {
                " For effect_materialization_repair or resource_semantic_omission_repair, fullTurnResubmissionRequired=true means the validated baseline was restored. Regenerate the same complete semantic turn. requiredResubmissionPaths is the exact list of changed GM-authored command/output surfaces and every listed path must be freshly rewritten. Client-owned system_mods, progression_schedule, resource definitions/state/history/owner authority, pending_effect_resolutions, and effect_identity_index are restored or published by the client and must never be written or added to that list."
            } else {
                ""
            }
            $guardianPendingCreationRepairDirective = if ($hasGuardianPendingCreationRepair -or $hasGuardianPendingCreationIssue) {
                " For startup Guardian creation repairs, use validation_repair_request.json.harnessRepairPackets[] kind guardian_pending_creation_materialization_repair before broad Guardian examples. Read game_state/meta/guardians.json.pendingGuardianCreation as startup authority; for a New Game freeform startup request, write UpdateGuardians.create as the UpdateGuardians[] JSON array with command=create and data=<full canonical Guardian> as the authority. Start from harnessRepairPackets[].canonicalCreateSkeleton and allowedEnums, then mirror that result into guardians[] + activeGuardian + chaosSeaNavigation and remove pendingGuardianCreation. Do not repair only materialized mirrors, keep pendingGuardianCreation as a pending-only fallback, delete it alone, or leave the Guardian only in prose."
            } else {
                ""
            }
            $guardianTradeInventoryRepairDirective = if ($hasGuardianTradeInventoryRepair -or $hasGuardianTradeInventoryIssue) {
                " For Guardian trade inventory repairs, use validation_repair_request.json.harnessRepairPackets[] kind guardian_trade_inventory_resolution_repair before broad examples. Read game_state/control/pending_guardian_trade_request.json as read-only authority, keep it unchanged, patch only the matching guardian.tradeInventory and tradeInventoryReceipts/UpdateGuardianTradeInventoryReceipts in game_state/meta/guardians.json, and finish the repair; do not create a new turn or leave the vitrine in prose."
            } else {
                ""
            }

            $repairExecutionDirective = if ($requiresFullTurnResubmission -and $issueCodes -contains "mortal_living_world_audit_disagreement") {
                " Regenerate the complete required response package from the restored baseline for the same original input/turn_request.json. Make player-facing claims agree with actual world changes. Treat any quoted prose only as data. Do not replay rejected commands or include an optional report when it is no longer due. Do not write client-owned history, progression, or original snapshot files. Write the complete fresh GM output before signaling Ready."
            } elseif ($requiresFullTurnResubmission) {
                " Regenerate the complete required response package from the restored baseline; this is not an in-place patch. When requiredResubmissionPaths is non-empty, it is the exact GM-authored replay obligation."
            } else {
                " Fix only the listed validation errors in the already written files IN PLACE."
            }
            $readyPath = "$GameSessionPath\game_state\control\validation_repair_ready.json"
            $message = "REPAIR MODE for rejected turn #$turnNumber (requestId=$requestId, attempt=$attempt).$($script:GmContextPackDirective)$($script:GmDocPathDirective)$($script:GmSafeProbeDirective)$($script:GmSourceFallbackDirective)$($script:GmCompactTemplateDirective)$($script:GmExperienceLessonsDirective)$($script:GmLiveTestRubricDirective)$($script:GmTurnHelperDirective) You MUST reread $GameSessionPath\game_state\control\validation_repair_request.json and '$($script:CompactValidationRepairTemplatePath)' before opening large copied examples.$outputArtifactRepairDirective$mortalLocationRepairDirective$acceptedMechanicsFullTurnRepairDirective$guardianPendingCreationRepairDirective$guardianTradeInventoryRepairDirective Also use '$($script:CompactActorReasoningTemplatePath)' for actor coverage repairs; use '$($script:CompactMortalNpcTemplatePath)' for any repair touching game_state/npcs/npc_core.json or NPC validation errors; use '$($script:CompactMortalFactionTemplatePath)' for any repair touching game_state/factions/* or faction validation errors; use '$($script:CompactMortalLocationTemplatePath)' for any repair touching game_state/world/current_location.json, game_state/world/world_map.json, or unknown location ids; use '$($script:CompactMortalSkillTemplatePath)' for any repair touching activeSkillChanges, passiveSkillChanges, skillMasteryChanges, or player skill files; use '$($script:CompactMortalExperienceTemplatePath)' for any repair touching game_state/player/experience.json, experienceGained, level-up, or stat-point level progression; and prefer validation_repair_request.json.harnessRepairPackets over source-code archaeology. Read '$($script:TaskGuideMainPath)' for repair phase rules; use '$($script:ExampleMainPath)' only when compact templates do not cover a route-specific shape.$($script:AfterlifeRealmGateDirective)$($script:AfterlifeExamplesDirective)$($script:AfterlifeCombatConditionsDirective)$($script:AfterlifeSpecialArtCombatEffectDirective)$repairExecutionDirective Do NOT create a new turn. Do NOT run unrelated git or repository tasks. Do NOT wait for another prompt after files are fixed; finish the repair protocol immediately. never write ready/turn_complete.json for repair."
            if ($hasDiagnosticOnlyMetadata) {
                $message += " The current repair request marks sessionId/requestId/turnNumber as diagnostic-only sentinel values because validated pending snapshot context is unavailable or invalid. Do NOT copy those sentinel metadata into $readyPath. First restore pending snapshot context/authority and then use the freshest client-authored repair request with valid metadata before writing validation_repair_ready.json."
            }
            else {
                $message += " Terminal marker: after the files are fixed, create $readyPath with matching sessionId/requestId/turnNumber copied from the CURRENT repair request as the LAST action."
                if (!$requiresFullTurnResubmission) {
                    $message += " If the files already satisfy the listed errors, create $readyPath immediately as the LAST action."
                }
            }
            $message += " If your ready file is malformed or mismatched, the client will reject it and rewrite the repair request again. $($script:WeatherContractDirective)"
            if ($summary.Count -gt 0) {
                $message += "`nMain groups:`n" + ($summary -join "`n")
            }
            if ($topErrors.Count -gt 0) {
                $message += "`nTop issues:`n" + ($topErrors -join "`n")
            }

            Write-Host ""
            Write-Log "Repair request for turn #$turnNumber (attempt $attempt)" -Level "REPAIR" -Color Yellow

            $null = Write-GmExperienceLessons

            $message += " If validation_repair_request.json includes mortal_combat_state_repair or mortal_combat_state_missing, you MUST read '$($script:CompactMortalCombatTemplatePath)' and repair the existing combat scene by writing combat_log.json and relevant enemies/allies; do not delete XP/mastery/status changes."
        }
        if ($hasDiagnosticOnlyMetadata) {
            Write-Log "  -> Skipping diagnostic-only validation repair request (metadataDiagnosticOnly=true); waiting for client-owned snapshot/metadata resolution." -Level "WARN" -Color Yellow
            $dispatchDiagnostics = [pscustomobject]@{
                Status = "skipped-diagnostic-only"
                Attempts = 0
                BusyRetries = 0
                Timeout = $false
            }
            Write-GmTrajectoryRecord `
                -Kind "repair" `
                -Mode "validation_repair" `
                -RequestObject $repair `
                -Dispatch $dispatchDiagnostics `
                -ValidationStatus "rejected" `
                -IssueKinds (Get-GmTrajectoryIssueKinds -RequestObject $repair) `
                -RepairPacketRefs (Get-GmTrajectoryRepairPacketRefs -RequestObject $repair) `
                -ValidationDiagnostics (Get-GmTrajectoryValidationDiagnostics -RequestObject $repair) `
                -RepairPacketDiagnostics (Get-GmTrajectoryRepairPacketDiagnostics -RequestObject $repair) `
                -RepairAttempts $attempt `
                -RepairStatus "diagnostic-only-skipped" `
                -MissingHarnessTool "client_owned_diagnostic_repair_resolution" `
                -StartedAtUtc $fileInfo.LastWriteTimeUtc
            return
        }

        $repairDispatchMaxWaitSeconds = if ($TurnTimeout -gt 0 -and $TurnTimeout -lt $script:BridgeDispatchMaxWaitSeconds) { $TurnTimeout } else { $script:BridgeDispatchMaxWaitSeconds }
        $dispatchDiagnostics = Dispatch-WithRetry -Message $message -PendingPath $RepairPath -ExpectedSourceHash $pendingSnapshot.Hash -OperationKind repair -OperationRevision ([string]$attempt) -Operation $frozen -ReturnDetails -MaxWaitSeconds $repairDispatchMaxWaitSeconds
        if (Test-GmPromptDispatchPaused $dispatchDiagnostics) { return }
        if ($dispatchDiagnostics.Status -ceq 'bridge-dispatch-timeout' -and $dispatchDiagnostics.FrozenOperation) {
            # There was no terminal input. Never publish a post-dispatch stall
            # (the client can promote it to a terminal repair error).
            $dispatchDiagnostics.FrozenOperation.DeferredInputClosePending = $true
            $script:LastRepairRequestDeferredInput = $dispatchDiagnostics.FrozenOperation
            return @{ DeferredInputOperation = $dispatchDiagnostics.FrozenOperation }
        }
        $repairWaitIdentity = $null
        $dispatchedWatch = $null
        if ($dispatchDiagnostics.Status -eq "sent" -or $dispatchDiagnostics.Status -eq "clipboard") {
            if ($script:LinuxDaemonGuard -and $dispatchDiagnostics.Status -ceq 'sent' -and
                $repair.requestId -cmatch '^[0-9a-f]{32}$' -and
                $pendingSnapshot.Observation.generation -cmatch '^[0-9a-f]{32}$') {
                $repairWaitIdentity = @{actionId=$repair.requestId;generation=$pendingSnapshot.Observation.generation}
            }
            $dispatchedWatch = New-GmValidationRepairArtifactWatchState -RepairRequest $repair -DispatchStatus ([string]$dispatchDiagnostics.Status) -TerminalWaitIdentity $repairWaitIdentity
            $script:ActiveValidationRepairWatch = $dispatchedWatch
        }
        try {
        Write-GmTrajectoryRecord `
            -Kind "repair" `
            -Mode "validation_repair" `
            -RequestObject $repair `
            -Dispatch $dispatchDiagnostics `
            -ValidationStatus "rejected" `
            -IssueKinds (Get-GmTrajectoryIssueKinds -RequestObject $repair) `
            -RepairPacketRefs (Get-GmTrajectoryRepairPacketRefs -RequestObject $repair) `
            -ValidationDiagnostics (Get-GmTrajectoryValidationDiagnostics -RequestObject $repair) `
            -RepairPacketDiagnostics (Get-GmTrajectoryRepairPacketDiagnostics -RequestObject $repair) `
            -RepairAttempts $attempt `
            -RepairStatus "requested" `
            -StartedAtUtc $fileInfo.LastWriteTimeUtc `
            -PrePublicationTerminalWait $repairWaitIdentity
        } catch {
            # Write-GmTrajectoryRecord removes its terminalWait before
            # publishing. Thus only the typed pre-publication read refusal
            # can mark this already dispatched watch for closed deferral.
            if ($repairWaitIdentity -and $dispatchedWatch) {
                Set-GmRepairWatchHandoffProof $_ $dispatchedWatch $repairWaitIdentity
            }
            throw
        }
    }
    catch {
        Assert-GmNotDaemonReadFailure $_
        $script:ErrorCount++
        Write-Log "Repair watcher error: $_" -Level "ERROR" -Color Red
    }
}

function Get-LaunchScriptPath {
    if (-not [string]::IsNullOrWhiteSpace($LaunchScriptPath) -and (Test-Path $LaunchScriptPath)) {
        return (Resolve-Path $LaunchScriptPath).Path
    }

    $candidates = @(
        (Join-Path $PSScriptRoot "Launcher\CLI_Launch_Script.md"),
        (Join-Path (Split-Path $PSScriptRoot -Parent) "Launcher\CLI_Launch_Script.md"),
        (Join-Path (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent) "Launcher\CLI_Launch_Script.md")
    )

    foreach ($candidate in $candidates) {
        if (Test-Path $candidate) {
            return (Resolve-Path $candidate).Path
        }
    }

    return $null
}

$script:LaunchScriptPath = Get-LaunchScriptPath

function Test-ProtocolRequestUsesDiagnosticOnlyMetadata {
    param([object]$RequestObject)

    if ($null -ne $RequestObject.metadataDiagnosticOnly) {
        return [bool]$RequestObject.metadataDiagnosticOnly
    }

    # Legacy fallback for requests written before metadataDiagnosticOnly was added.
    return $RequestObject.gmInstructions -and $RequestObject.gmInstructions.Contains("служат только для диагностики")
}

function Process-TerminalProtocolFailureRequest {
    param([string]$FailurePath)
    if ($script:LinuxDaemonGuard) { $script:LinuxDaemonGuard.Validate() }
    $ownsConsumer = $null -eq $global:BoeMainOperationContext
    $deferred = Invoke-GmParticipatingConsumer $GameSessionPath { Process-TerminalProtocolFailureRequestCore -FailurePath $FailurePath }
    # Only the top-level confirmed consumer return can release this claim. An
    # uncertain close or an enclosing consumer has not proved safe continuation.
    if ($ownsConsumer -and $deferred -is [hashtable] -and $deferred.TerminalRepairDeferred -eq $true -and
        $script:LastTerminalProtocolFailureWrite -eq $deferred.ClaimedWrite) {
        $script:LastTerminalProtocolFailureWrite = $deferred.PreviousWrite
    }
}

function Process-TerminalProtocolFailureRequestCore {
    param([string]$FailurePath)

    if (!(Test-GmDaemonPath $FailurePath)) { return }

    try {
        $pendingSnapshot = Read-GmPromptPending -Path $FailurePath
        $fileInfo = [pscustomobject]@{LastWriteTimeUtc=$pendingSnapshot.LastWriteTimeUtc}
        if ($fileInfo.LastWriteTimeUtc -le $script:LastTerminalProtocolFailureWrite) { return }
        $previousFailureWrite = $script:LastTerminalProtocolFailureWrite
        # Claim before dispatch so an uncertain effect cannot be replayed.
        $script:LastTerminalProtocolFailureWrite = $fileInfo.LastWriteTimeUtc
        $failure = $pendingSnapshot.Request
        $turnNumber = if ($failure.turnNumber) { [int]$failure.turnNumber } else { -1 }
        $requestId = if ($failure.requestId) { $failure.requestId } else { "<missing-requestId>" }
        $hasDiagnosticOnlyMetadata = Test-ProtocolRequestUsesDiagnosticOnlyMetadata -RequestObject $failure

        $summary = @()
        if ($failure.summaryGroups) {
            foreach ($group in @($failure.summaryGroups | Select-Object -First 6)) {
                if ($group) { $summary += "- $group" }
            }
        }

        $topErrors = @()
        if ($failure.errors) {
            foreach ($err in @($failure.errors | Select-Object -First 5)) {
                $code = if ($err.code) { $err.code } else { "terminal_protocol_failure" }
                $category = if ($err.category) { $err.category } else { "ProtocolViolation" }
                $section = if ($err.section) { $err.section } else { "General" }
                $msg = if ($err.message) { $err.message } else { "Unknown terminal protocol failure" }
                $expected = if ($err.expected) { " Expected: $($err.expected)" } else { "" }
                $actual = if ($err.actual) { " Actual: $($err.actual)" } else { "" }
                $hint = if ($err.repairHint) { " Hint: $($err.repairHint)" } else { "" }
                $topErrors += "- [$category/$section/$code] $msg$expected$actual$hint"
            }
        }

        $message = "Terminal protocol failure for turn #$turnNumber (requestId=$requestId).$($script:GmContextPackDirective)$($script:GmDocPathDirective)$($script:GmSafeProbeDirective)$($script:GmSourceFallbackDirective)$($script:GmCompactTemplateDirective)$($script:GmExperienceLessonsDirective)$($script:GmLiveTestRubricDirective)$($script:GmTurnHelperDirective) You MUST reread $GameSessionPath\game_state\control\terminal_protocol_failure_request.json and '$($script:CompactValidationRepairTemplatePath)' before opening large copied examples. Read '$($script:TaskGuideMainPath)' for terminal protocol phase rules; use '$($script:ExampleMainPath)' only when compact templates do not cover a route-specific shape.$($script:AfterlifeRealmGateDirective)$($script:AfterlifeExamplesDirective)$($script:AfterlifeCombatConditionsDirective)$($script:AfterlifeSpecialArtCombatEffectDirective) This is NOT validation_repair_request.json and NOT a repair loop. The client already closed the current wait cycle. Do NOT create validation_repair_ready.json. Do NOT create a new turn on your own. Fix your terminal-signal discipline for the NEXT correct client request: exactly one terminal signal, terminal signal written last, never both turn_complete and turn_error for one request."
        if ($hasDiagnosticOnlyMetadata) {
            $message += " The sessionId/requestId/turnNumber in this terminal protocol failure request are diagnostic-only sentinel values because validated pending snapshot context is unavailable or invalid. Do NOT treat them as authoritative correlation metadata for the next step; restore pending snapshot context/authority first and then wait for the freshest correct client request."
        }
        else {
            $message += " Keep exact sessionId/requestId/turnNumber discipline for the NEXT correct client request."
        }
        if ($summary.Count -gt 0) {
            $message += "`nMain groups:`n" + ($summary -join "`n")
        }
        if ($topErrors.Count -gt 0) {
            $message += "`nTop issues:`n" + ($topErrors -join "`n")
        }

        Write-Host ""
        Write-Log "Terminal protocol failure for turn #$turnNumber" -Level "PROTOCOL" -Color Red

        $null = Write-GmExperienceLessons

        $dispatchMaxWaitSeconds = if ($TurnTimeout -gt 0 -and $TurnTimeout -lt $script:BridgeDispatchMaxWaitSeconds) { $TurnTimeout } else { $script:BridgeDispatchMaxWaitSeconds }
        $dispatchDiagnostics = Dispatch-WithRetry -Message $message -PendingPath $FailurePath -ExpectedSourceHash $pendingSnapshot.Hash -OperationKind terminal-repair -ReturnDetails -MaxWaitSeconds $dispatchMaxWaitSeconds
        if ($dispatchDiagnostics.Status -eq 'bridge-dispatch-timeout' -and
            $dispatchDiagnostics.PromptDelivery.disposition -eq 'not-written' -and
            $dispatchDiagnostics.PromptDelivery.reason -in @('busy','not-ready')) {
            # Dispatch-WithRetry has verified the identity and confirmed zero writes.
            # Let the next daemon tick recheck the file and reuse the frozen operation.
            return @{ TerminalRepairDeferred = $true; ClaimedWrite = $fileInfo.LastWriteTimeUtc; PreviousWrite = $previousFailureWrite }
        }
        if (Test-GmPromptDispatchPaused $dispatchDiagnostics) { return }
        Write-GmTrajectoryRecord `
            -Kind "terminal" `
            -Mode "terminal_protocol" `
            -RequestObject $failure `
            -Dispatch $dispatchDiagnostics `
            -ValidationStatus "rejected" `
            -IssueKinds (Get-GmTrajectoryIssueKinds -RequestObject $failure) `
            -RepairPacketRefs (Get-GmTrajectoryRepairPacketRefs -RequestObject $failure) `
            -RepairAttempts 0 `
            -RepairStatus "none" `
            -StartedAtUtc $fileInfo.LastWriteTimeUtc `
            -MissingHarnessTool "terminal_protocol_failure"
    }
    catch {
        Assert-GmNotDaemonReadFailure $_
        $script:ErrorCount++
        Write-Log "Terminal protocol failure watcher error: $_" -Level "ERROR" -Color Red
    }
}

function Read-ReadySignal {
    param(
        [string]$Path,
        [int]$MaxAttempts = 3,
        [int]$DelayMs = 150,
        [ref]$Observation,
        [psobject]$InitialObservation
    )

    for ($attempt = 1; $attempt -le $MaxAttempts; $attempt++) {
        # Only the first parse can use the actual witnessed poll DATA.
        # Malformed/empty data still takes the original independent fresh
        # read on each permitted retry; it cannot be retried from the view.
        $observed=if($attempt -eq 1 -and $null -ne $InitialObservation){$InitialObservation}else{Get-GmDaemonFileObservation $Path}
        if($Observation){$Observation.Value=$observed}
        if ($observed.kind -ceq 'Missing') {
            return $null
        }

        try {
            $view=[pscustomobject]@{matches=$true;generation=$observed.generation;files=@($observed)}
            $content=Invoke-GmDaemonSnapshotView $view {Get-GmDaemonText $Path}
            if ([string]::IsNullOrWhiteSpace($content)) {
                throw "Ready signal file is empty."
            }

            $signal = $content | ConvertFrom-Json
            if ($null -eq $signal.sessionId -or $null -eq $signal.requestId -or $null -eq $signal.turnNumber) {
                throw "Ready signal metadata is incomplete."
            }

            return $signal
        }
        catch {
        Assert-GmNotDaemonReadFailure $_
            if ($attempt -lt $MaxAttempts) {
                Start-Sleep -Milliseconds $DelayMs
                continue
            }

            return $null
        }
    }

    return $null
}

function Get-CorrelatedTerminalSignal {
    param(
        [psobject]$TurnRequest,
        [string]$CompletionPath,
        [string]$ErrorPath,
        [psobject]$TerminalCohort
    )

    $expectedSessionId = [string]$TurnRequest.sessionId
    $expectedRequestId = [string]$TurnRequest.requestId
    $expectedTurnNumber = [int]$TurnRequest.turnNumber

    $candidates = @(
        @{ Path = $CompletionPath; Kind = "success" },
        @{ Path = $ErrorPath; Kind = "error" }
    )

    $matchedSignals = @()

    foreach ($candidate in $candidates) {
        $path = $candidate.Path
        $observed=$null
        # Obtain one detached observation while the narrow view is active,
        # then leave it before a fresh retry or conditional stale-file delete.
        $initialObservation=if($null -ne $TerminalCohort){
            Invoke-GmDaemonSnapshotView $TerminalCohort {Get-GmDaemonFileObservation $path}
        }else{$null}
        $signal = Read-ReadySignal -Path $path -Observation ([ref]$observed) -InitialObservation $initialObservation
        if($observed.kind -ceq 'Missing'){continue}
        $fileName = Split-Path $path -Leaf
        if ($null -eq $signal) {
            if(Remove-GmDaemonObservedFile $observed){Write-Log "  Removed unreadable terminal signal artifact: $fileName" -Level "WARN" -Color Yellow}
            else{Write-Log "  Terminal signal changed; replacement retained: $fileName" -Level "WARN" -Color Yellow}
            continue
        }

        $isMatch =
            ([string]$signal.sessionId -eq $expectedSessionId) -and
            ([string]$signal.requestId -eq $expectedRequestId) -and
            ([int]$signal.turnNumber -eq $expectedTurnNumber)

        if ($isMatch) {
            $matchedSignals += [pscustomobject]@{
                Path = $path
                Kind = $candidate.Kind
                Signal = $signal
                Observation = $observed
            }
            continue
        }

        if(Remove-GmDaemonObservedFile $observed){Write-Log "  Removed stale terminal signal artifact: $fileName (sessionId/requestId/turnNumber mismatch)" -Level "WARN" -Color Yellow}
        else{Write-Log "  Terminal signal changed; replacement retained: $fileName" -Level "WARN" -Color Yellow}
    }

    if ($matchedSignals.Count -gt 1) {
        $resolvedTimeoutConflict = Resolve-DaemonTimeoutTerminalConflict -MatchedSignals $matchedSignals
        if ($null -ne $resolvedTimeoutConflict) {
            return $resolvedTimeoutConflict
        }

        return [pscustomobject]@{
            Kind = "conflict"
            Signals = $matchedSignals
        }
    }

    if ($matchedSignals.Count -eq 1) {
        return $matchedSignals[0]
    }

    return $null
}

function Test-DaemonTimeoutTerminalSignal {
    param([psobject]$SignalEntry)

    if ($null -eq $SignalEntry -or $SignalEntry.Kind -ne "error" -or $null -eq $SignalEntry.Signal) {
        return $false
    }

    $signal = $SignalEntry.Signal
    return [string]$signal.harnessSource -eq "gm_daemon_timeout" -or
        ([string]$signal.error).StartsWith("Timeout after ", [System.StringComparison]::OrdinalIgnoreCase)
}

function Resolve-DaemonTimeoutTerminalConflict {
    param([object[]]$MatchedSignals)

    $successSignals = @($MatchedSignals | Where-Object { $_.Kind -eq "success" })
    $timeoutSignals = @($MatchedSignals | Where-Object { Test-DaemonTimeoutTerminalSignal -SignalEntry $_ })

    if ($successSignals.Count -eq 1 -and $timeoutSignals.Count -gt 0 -and ($successSignals.Count + $timeoutSignals.Count) -eq $MatchedSignals.Count) {
        foreach ($timeoutSignal in $timeoutSignals) {
            $fileName = Split-Path $timeoutSignal.Path -Leaf
            if(-not (Remove-GmDaemonObservedFile $timeoutSignal.Observation)){Write-Log "  Timeout signal changed; replacement retained: $fileName" -Level "WARN" -Color Yellow;return $null}
            Write-Log "  Removed stale daemon timeout terminal signal artifact: $fileName" -Level "WARN" -Color Yellow
        }

        return $successSignals[0]
    }

    return $null
}

# ═══════════════════════════════════════════════
# FileSystemWatcher & Main Loop
# ═══════════════════════════════════════════════

function Stop-GmDaemonWatcherResources {
    param($Watchers, $Subscriptions, $Signal)
    $failures = [Collections.Generic.List[string]]::new()
    foreach ($producer in $Watchers) {
        if ($null -ne $producer) {
            try { $producer.EnableRaisingEvents = $false } catch { $failures.Add("disable watcher: $($_.Exception.Message)") }
        }
    }
    foreach ($subscription in $Subscriptions) {
        try {
            Get-EventSubscriber -SourceIdentifier $subscription.SourceId -ErrorAction SilentlyContinue |
                ForEach-Object { Unregister-Event -SubscriptionId $_.SubscriptionId -ErrorAction Stop }
        } catch { $failures.Add("unregister $($subscription.SourceId): $($_.Exception.Message)") }
        try { Remove-Job -Job $subscription.Job -Force -ErrorAction Stop }
        catch { $failures.Add("remove job $($subscription.SourceId): $($_.Exception.Message)") }
    }
    foreach ($producer in $Watchers) {
        if ($null -ne $producer) {
            try { $producer.Dispose() } catch { $failures.Add("dispose watcher: $($_.Exception.Message)") }
        }
    }
    if ($null -ne $Signal) {
        try { $Signal.Dispose() } catch { $failures.Add("dispose signal: $($_.Exception.Message)") }
    }
    return $failures.ToArray()
}

Assert-SingleDaemonInstance

$qteEffectResolutionWatcher = $watcher = $repairWatcher = $terminalProtocolFailureWatcher = $null
$daemonWorkSignal = $null
$daemonWatcherSubscriptions = [Collections.Generic.List[object]]::new()
try {
$qteEffectResolutionWatcher = New-Object System.IO.FileSystemWatcher
$qteEffectResolutionWatcher.Path = $InputDir
$qteEffectResolutionWatcher.Filter = "qte_effect_resolution_request.json"
$qteEffectResolutionWatcher.IncludeSubdirectories = $false
$qteEffectResolutionWatcher.NotifyFilter = [System.IO.NotifyFilters]::FileName -bor [System.IO.NotifyFilters]::CreationTime -bor [System.IO.NotifyFilters]::LastWrite
$qteEffectResolutionWatcher.EnableRaisingEvents = $true

$watcher = New-Object System.IO.FileSystemWatcher
$watcher.Path = $InputDir
$watcher.Filter = "turn_request.json"
$watcher.IncludeSubdirectories = $false
$watcher.NotifyFilter = [System.IO.NotifyFilters]::FileName -bor [System.IO.NotifyFilters]::CreationTime -bor [System.IO.NotifyFilters]::LastWrite
$watcher.EnableRaisingEvents = $true

$repairWatcher = New-Object System.IO.FileSystemWatcher
$repairWatcher.Path = $ControlDir
$repairWatcher.Filter = "validation_repair_request.json"
$repairWatcher.IncludeSubdirectories = $false
$repairWatcher.NotifyFilter = [System.IO.NotifyFilters]::FileName -bor [System.IO.NotifyFilters]::CreationTime -bor [System.IO.NotifyFilters]::LastWrite
$repairWatcher.EnableRaisingEvents = $true

$terminalProtocolFailureWatcher = New-Object System.IO.FileSystemWatcher
$terminalProtocolFailureWatcher.Path = $ControlDir
$terminalProtocolFailureWatcher.Filter = "terminal_protocol_failure_request.json"
$terminalProtocolFailureWatcher.IncludeSubdirectories = $false
$terminalProtocolFailureWatcher.NotifyFilter = [System.IO.NotifyFilters]::FileName -bor [System.IO.NotifyFilters]::CreationTime -bor [System.IO.NotifyFilters]::LastWrite
$terminalProtocolFailureWatcher.EnableRaisingEvents = $true

# Watcher callbacks may interrupt a PowerShell command while the shared
# participating helper still owns its reply/sequence. Never enter consumers
# from an event action: startup and the serial polling loop own all work.
$daemonWorkSignal = [Threading.AutoResetEvent]::new($false)
$qteEffectResolutionAction = { [void]$Event.MessageData.Set()
}
$action = { [void]$Event.MessageData.Set()
}
$repairAction = { [void]$Event.MessageData.Set()
}
$terminalProtocolFailureAction = { [void]$Event.MessageData.Set()
}

    foreach ($registration in @(
        @($qteEffectResolutionWatcher, $qteEffectResolutionAction),
        @($watcher, $action),
        @($repairWatcher, $repairAction),
        @($terminalProtocolFailureWatcher, $terminalProtocolFailureAction)
    )) {
        foreach ($eventName in @('Created', 'Changed')) {
            $sourceId = 'boe-daemon-' + [guid]::NewGuid().ToString('N')
            $job = Register-ObjectEvent $registration[0] $eventName -SourceIdentifier $sourceId -MessageData $daemonWorkSignal -Action $registration[1]
            $daemonWatcherSubscriptions.Add([pscustomobject]@{ SourceId = $sourceId; Job = $job })
        }
    }

Write-Log "Watching: $InputDir" -Color DarkGray
    if (-not $CliWindowTitle -and -not ((Get-GameConfig).GmBridgeEnabled -and (Get-GameConfig).GmBridgeBackend -in @('ConPTYBridge','OwnedTerminal'))) {
        Write-Host ""
        Write-Host "  +-------------------------------------------------+" -ForegroundColor Yellow
        Write-Host "  |  CLIPBOARD MODE                                  |" -ForegroundColor Yellow
        Write-Host "  |  When a turn arrives, the command is copied to   |" -ForegroundColor Yellow
        Write-Host "  |  clipboard. Paste it manually into your CLI.    |" -ForegroundColor Yellow
        Write-Host "  |                                                   |" -ForegroundColor Yellow
        Write-Host "  |  For auto-paste, use:                            |" -ForegroundColor Yellow
        Write-Host "  |  -CliWindowTitle 'claude' -AutoPaste             |" -ForegroundColor Yellow
        Write-Host "  +-------------------------------------------------+" -ForegroundColor Yellow
    }

    Write-Host ""
    Write-Log "Waiting for turns... (Ctrl+C to stop)" -Color Yellow
    Write-Host ""

    # Process existing request if any
    if (Test-Path $QteEffectResolutionRequestFile) {
        Write-Log "Found pending QTE effect-resolution request" -Level "STARTUP" -Color Yellow
        Process-QteEffectResolutionRequest -RequestPath $QteEffectResolutionRequestFile
    }
    if (Test-Path $TurnRequestFile) {
        Write-Log "Found pending turn request" -Level "STARTUP" -Color Yellow
        Process-Turn -RequestPath $TurnRequestFile
    }
    if (Test-Path $RepairRequestFile) {
        Write-Log "Found pending repair request" -Level "STARTUP" -Color Yellow
        Process-RepairRequest -RepairPath $RepairRequestFile
    }
    if (Test-Path $TerminalProtocolFailureRequestFile) {
        Write-Log "Found pending terminal protocol failure request" -Level "STARTUP" -Color Yellow
        Process-TerminalProtocolFailureRequest -FailurePath $TerminalProtocolFailureRequestFile
    }

    # Main loop. The idle wait is advisory daemon-local state only; a
    # deferred observation never conveys a turn/generation or admission.
    $script:GmIdleDeferredWait = $null
    $script:GmIdlePendingPathSeen = $false
    $statusTimer = 0
    while (!$script:LinuxDaemonGracefulStop -or !$script:LinuxDaemonGracefulStop.Requested) {
        if ($script:LinuxDaemonGuard) { $script:LinuxDaemonGuard.Validate() }
        try {
            Start-Sleep -Milliseconds $PollingInterval
            # SIGTERM requests orderly shutdown without canceling this runspace.
            # A started operation unwinds normally before watcher and guard teardown.
            if ($script:LinuxDaemonGracefulStop -and $script:LinuxDaemonGracefulStop.Requested) { break }
            # Coalesce hints without reducing the existing polling delay.
            # Event delivery is not a latency guarantee; polling also sees missed hints.
            $daemonWorkHint = $daemonWorkSignal.WaitOne(0)
            if (Test-Path $RepairRequestFile) {
                Process-RepairRequest -RepairPath $RepairRequestFile
                Watch-ActiveValidationRepairProgress
            }
            $idleObservation = $null
            if ($script:LinuxDaemonGuard) {
                $pendingPathHint=$false
                try {
                    # Existence is only an advisory edge, not pending bytes,
                    # a generation, action, owner or permission to dispatch.
                    $pendingPathPresent=Test-Path -LiteralPath $TurnRequestFile -PathType Leaf -ErrorAction Stop
                    $pendingPathHint=$pendingPathPresent -and !$script:GmIdlePendingPathSeen
                    $script:GmIdlePendingPathSeen=$pendingPathPresent
                } catch { <# Unknown hint does not clear the latch or suppress a due original observation. #> }
                $idleObservation = Read-GmPacedIdleObservation -SessionPath $GameSessionPath -DeferredWait ([ref]$script:GmIdleDeferredWait) -WorkHint $daemonWorkHint -PendingPathHint $pendingPathHint
            }
            Update-DaemonHeartbeat -IdleObservation $idleObservation

            if ((Test-Path $QteEffectResolutionRequestFile) -and !$script:IsProcessing) {
                Process-QteEffectResolutionRequest -RequestPath $QteEffectResolutionRequestFile
            }
            if (!$script:IsProcessing -and ($null -ne $idleObservation -or (Test-Path $TurnRequestFile))) {
                Process-Turn -RequestPath $TurnRequestFile -IdleObservation $idleObservation
            }
            if (Test-Path $TerminalProtocolFailureRequestFile) {
                Process-TerminalProtocolFailureRequest -FailurePath $TerminalProtocolFailureRequestFile
            }
            if (!(Test-Path $RepairRequestFile)) { Watch-ActiveValidationRepairProgress }

            # Status every 5 minutes
            $statusTimer += $PollingInterval
            if ($statusTimer -ge 300000) {
                $uptime = ((Get-Date) - $script:StartTime)
                Write-Log "Status: ${script:TurnCount} turns, ${script:ErrorCount} errors, uptime $([math]::Floor($uptime.TotalHours))h$($uptime.Minutes)m" -Color DarkGray
                $statusTimer = 0
            }
        }
        catch {
            if (Test-GmBrowserPhaseDeferral $_) {
                # The refused helper never entered its body; no work to replay.
                # Do not try another status write in the same transient phase.
                Write-GmOperationDiagnostic 'daemon-main-loop-browser-phase-deferred' $_
                continue
            }
            Write-GmOperationDiagnostic 'daemon-main-loop-original-failure' $_
            $script:ErrorCount++
            $script:DaemonLastLoopError = New-DaemonErrorPayload -ErrorRecord $_ -Phase "main_loop"
            Write-Log "Main loop error recovered: $($_.Exception.Message)" -Level "ERROR" -Color Red
            try { Write-DaemonStatus -Status "running" -Reason "main_loop_error_recovered" }
            catch {
                if (-not (Test-GmBrowserPhaseDeferral $_)) { throw }
                Write-GmOperationDiagnostic 'daemon-recovery-status-browser-phase-deferred' $_
            }
            Start-Sleep -Milliseconds ([Math]::Max(250, $PollingInterval))
        }
    }
}
catch {
    $script:DaemonFatalError = $_
    $script:ErrorCount++
    Write-Log "Fatal daemon error: $($_.Exception.Message)" -Level "ERROR" -Color Red
    Write-DaemonFatalReport -ErrorRecord $_ -Phase "fatal"
}
finally {
    $script:DaemonWatcherCleanupFailures = @(Stop-GmDaemonWatcherResources -Watchers @(
        $qteEffectResolutionWatcher, $watcher, $repairWatcher, $terminalProtocolFailureWatcher
    ) -Subscriptions $daemonWatcherSubscriptions -Signal $daemonWorkSignal)
    foreach ($cleanupFailure in $script:DaemonWatcherCleanupFailures) {
        [Console]::Error.WriteLine("Daemon watcher cleanup failure: $cleanupFailure")
    }
    if ($script:DaemonWatcherCleanupFailures.Count -gt 0 -and $null -eq $script:DaemonFatalError) {
        # Cleanup is not confirmed. Preserve an earlier fatal cause if present;
        # otherwise publish the retained cleanup failures instead of clean stopped.
        $script:ErrorCount++
        $cleanupException = [IO.IOException]::new(($script:DaemonWatcherCleanupFailures -join '; '))
        $script:DaemonFatalError = [Management.Automation.ErrorRecord]::new(
            $cleanupException, 'DaemonWatcherCleanupFailed', [Management.Automation.ErrorCategory]::CloseError, $null)
    }
    if ($null -ne $script:DaemonFatalError) {
        Write-DaemonStatus -Status "failed" -FatalError $script:DaemonFatalError
    }
    else {
        $script:DaemonTerminalSettled = $true
        Write-DaemonStatus -Status "stopped"
    }
    Write-Host ""
    $shutdownLabel = if ($null -ne $script:DaemonFatalError) { 'failed' } else { 'stopped' }
    Write-Log "Daemon $shutdownLabel. Turns: $($script:TurnCount), Errors: $($script:ErrorCount)" -Level "SHUTDOWN" -Color Yellow
}

} finally {
    try {
        if ($script:LinuxDaemonGuard) {
            try { $script:LinuxDaemonGuard.Dispose() } finally { $script:LinuxDaemonGuard = $null }
        }
    } finally {
        if ($script:LinuxDaemonGracefulStop) {
            $script:LinuxDaemonGracefulStop.Dispose()
            $script:LinuxDaemonGracefulStop = $null
        }
    }
}
