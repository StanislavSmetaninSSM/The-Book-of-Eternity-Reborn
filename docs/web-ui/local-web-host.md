# Local Web Host

Tracked tasks: #565, #567, #569, #570, #571, #572, #573, #574, #576, #577, #585, #586, #587, #588, #589, #590, #591, #592, #593, #594, #619, #620, #621, #622, #682, #684, #685, #687, #688, #689, #691, #701, #702, #703, #704, #705, #723, #727, #728, #729, #742, #759, #771, #880, #881, #929
Parent epic: #559

## Local-Only Model

The browser UI is a local shell over the same C# game client and the same `game_session` data. It is not a cloud service, does not require an account, and binds to loopback addresses only.

### Ordinary actions with the active console engine (#1553, T069)

An ordinary browser action requires the existing console game engine to be active
for the same session root, with the web host running as its sidecar. The standalone
`--web` host exposes the UI and queues the action; it does not own a second gameplay
engine. Start and continue the console session before using ordinary browser actions.

The console and browser share one pending action slot. The current session generation
and action identity follow that action into the original signed turn request. A busy
slot refuses another submission. Browser input can wake the console player prompt;
unfinished console text remains a draft for the next prompt, including multiline text.
Queued actions can resume after restart. A staged action waits for the original turn's
terminal signal rather than creating a replacement request.

Interrupted preparation or terminal processing stops further actions and preserves
the original evidence. Diagnostic or conflicting terminal signals cannot certify
completion. An accepted receipt is dequeued only after checking original history and
artifact cleanup; a restored receipt also requires exact rollback bytes and the
original GM terminal signal. Do not delete the pending action, snapshot, or ready files
to force a retry. Local cancellation alone does not prove that an external GM worker
has stopped, so it leaves further processing blocked until recovery is established.

This handoff and its receipt are client-owned bookkeeping. The GM's existing original
request, output and terminal contracts remain unchanged; no new GM field or command
is introduced by T069. Lifecycle handoffs such as incarnation and QTE are retained
behind recovery rather than certified through their untyped return values.

Console mode and browser mode are two frontends over one local save/session root. If both modes are launched with the same base path, they read and write the same files under:

```text
<base path>/game_session/
```

Use different base paths only when you intentionally want different local saves.

Default URL:

```text
http://127.0.0.1:8787
```

The host rejects non-loopback bind addresses such as `0.0.0.0`.

## Launch

### Console Mode

Console mode remains the default. From the repository root:

```powershell
dotnet run --project BookOfEternityClient
```

To use an explicit local session root, pass the existing base-path argument:

```powershell
dotnet run --project BookOfEternityClient -- "E:\Games\The Book of Eternity Reborn\BookOfEternityClient"
```

### Browser Mode

From the repository root:

```powershell
dotnet run --project BookOfEternityClient -- --web
```

Use a custom session root with the existing base-path argument:

```powershell
dotnet run --project BookOfEternityClient -- "E:\Games\The Book of Eternity Reborn\BookOfEternityClient" --web
```

Use a custom local URL:

```powershell
dotnet run --project BookOfEternityClient -- --web --web-url http://127.0.0.1:8788
```

Open the printed local URL in the browser, normally:

```text
http://127.0.0.1:8787
```

The URL must stay local. `localhost`, `127.0.0.1`, and other loopback addresses are valid; public bind addresses such as `0.0.0.0` are rejected by the host.

Use the same base path as console mode when you want the browser to continue the same save.

## Frontend Workspace

Issue #701 added `BookOfEternityClient.WebFrontend/`, a Vite + React + TypeScript workspace for the long-term Browser Client. Issue #702 connects that workspace to `LocalWebUiHost`: C# owns the loopback APIs/runtime, and the browser root is served from standalone frontend assets instead of a C# raw-string HTML blob. Issue #704 turns the Vite entry point into the first React app shell with player-facing routes and explicit advanced/debug opt-in. Issue #771 adds a one-command loopback development workflow for running the C# backend and Vite frontend together.

From the repository root:

```powershell
npm install --prefix BookOfEternityClient.WebFrontend
npm ci --prefix BookOfEternityClient.WebFrontend
npm run dev:local --prefix BookOfEternityClient.WebFrontend
npm run dev --prefix BookOfEternityClient.WebFrontend
npm run typecheck --prefix BookOfEternityClient.WebFrontend
npm run build --prefix BookOfEternityClient.WebFrontend
./scripts/test-csharp.ps1 -ListCategories
```

`npm run dev:local` starts the C# local web host at `http://127.0.0.1:8787` with `--web` and starts the Vite development server on loopback, normally `http://127.0.0.1:5173`. Open the Vite URL for hot frontend reload. The Vite proxy forwards `/api` and `/assets` requests to the C# backend at `http://127.0.0.1:8787`, preserving C# runtime authority without broad CORS.

This #771 workflow remains local-only: it does not enable public/LAN binding, `0.0.0.0`, cloud tunnels, telemetry, or an idle-exit workaround. If a backend idle-exit symptom is reproduced later, capture exact logs and use a separate tracked issue.

`npm run dev` binds only the Vite development server to `127.0.0.1`; use it when the backend is already running in another terminal. `npm run build` writes the preferred production asset root:

```text
BookOfEternityClient.WebFrontend/dist/
```

`dist/` is generated and remains git-ignored. When it exists, `LocalWebUiHost` serves the build root: issue #704 makes the preferred root `dist/index.html`, the built React app shell. The copied `dist/local-web-ui-shell.html` is now only a compatibility fallback if a build root lacks `index.html`. Built JS/CSS/media assets under `dist/assets/` are served by the same static-file middleware. During packaged/published builds, present `dist/**` files are copied to the C# output under `wwwroot/browser/` so the host can serve them without source-tree paths.

The React app shell provides player-facing routes through the #727 taxonomy. The primary chain is `Главная → Игра → Душа → Мир → Журнал → Инвентарь`, matching the game-client order: summary/current scene, character/soul, world/location/map, journal/quests/notes, and inventory/craft. `Медиа` and `Настройки` remain secondary player utility sections. Default player routes load typed state through `src/api/client.ts` (`/api/main-menu`, `/api/session`, `/api/game-screen`, and `/api/audio/settings`); lifecycle dashboard and command coverage data load only after explicit `Расширенный режим` opt-in. The shell remains presentation-only: C# keeps all gameplay/application logic, persistence, validation, local-write coordination, afterlife/mortal contracts, and command execution authority.

Issue #688 makes the React `Медиа` route consume `/api/game-screen.media` and render the gallery, atlas, and QTE state/actions as player-facing sections. Raw media/QTE endpoint diagnostics remain advanced-only.

The normal root is Russian-first and player-facing. Command IDs, `/api/*` details, lifecycle validation internals, command coverage, and slash-command diagnostics stay behind explicit `Расширенный режим` opt-in. Player-visible failures should show short `playerMessage` text first and keep `technicalDetails` in an advanced/details surface.

#738 player-copy boundary: Player UI speaks to the player. Default Browser Client screens should describe the book, current chapter, scene, settings, audio, help, and command results in Russian in-world or plain player-readable language. Implementation comments stay in code, docs, and advanced mode; endpoint names, DTO/API wording, raw command coverage, file paths, validation internals, raw JSON, and debug/repair details require explicit `Расширенный режим` or a technical disclosure. Generated HTML smoke artifacts are local/offline evidence under `TestResults/browser-smoke/` and are not committed.

Issue #685 adds the Browser Client design-system layer. The frontend keeps `src/styles.css` as the single Vite import entrypoint, but the maintainable styling lives under `BookOfEternityClient.WebFrontend/src/styles/`: `tokens.css`, `base.css`, `components.css`, `layout.css`, and `motion.css`. This is a dark-fantasy, Russian-first, player-facing visual system over the same C# local APIs; it must not move gameplay rules, validation, persistence, command execution, or afterlife/mortal contracts into TypeScript.

If no Vite build output exists, `LocalWebUiHost` falls back to the tracked extracted MVP shell:

```text
BookOfEternityClient.WebFrontend/public/local-web-ui-shell.html
```

That fallback keeps `dotnet run --project BookOfEternityClient -- --web` usable while later Browser Client tasks move screens into React. The C# runtime remains authoritative for game rules, persistence, command handling, validation, local-write safety, and afterlife/mortal contracts. TypeScript owns presentation, request state, UI composition, and interaction plumbing only.

## Typed Browser API Contract

Issue #703 adds a typed frontend contract layer under:

```text
BookOfEternityClient.WebFrontend/src/api/contracts.ts
BookOfEternityClient.WebFrontend/src/api/client.ts
BookOfEternityClient.WebFrontend/src/api/contract-fixture-checks.ts
BookOfEternityClient.WebFrontend/src/api/contract-fixtures/
```

`src/api/contracts.ts` contains the hand-written TypeScript DTO/request/result types for the current local browser endpoints. `src/api/client.ts` exposes `BrowserApiClient` methods such as `getMainMenu`, `getSessionStatus`, `getGameScreen`, lifecycle validation, Explorer command calls, prompt-session calls, and QTE calls. React components should consume that typed client rather than scattering raw `fetch()` calls or endpoint-specific untyped JSON parsing.

The contract strategy is checked hand-written types plus fixture guards rather than generated OpenAPI for now. `BrowserApiContractTests` serializes representative C# DTOs with the same web JSON settings as `LocalWebUiHost` and compares them to tracked frontend `contract-fixtures`. `contract-fixture-checks.ts` imports those same fixtures with TypeScript `satisfies` checks, so `npm run typecheck` validates the frontend-visible shape.

Issue #687 adds `BrowserCommandCoverageDto` as the read-only command parity audit contract. It is produced from `ExplorerCommandCatalog` and the shared browser action metadata, then consumed by `src/api/contracts.ts`, `src/api/client.ts`, and `contract-fixtures/command-coverage.json` so new commands must keep an explicit browser UX decision.

Safe contract update workflow:

1. Change the C# DTO/endpoint behavior first; C# remains the runtime authority.
2. Update `src/api/contracts.ts` and, if request flow changes, `src/api/client.ts`.
3. Update the matching `contract-fixtures/*.json` file.
4. Run `./scripts/test-csharp.ps1 -Category browser-api-host` for the C# DTO/host and frontend fixture contracts.
5. Run `./scripts/test-csharp.ps1 -Category frontend-test-workflow` when changing the documented frontend workflow; use `./scripts/test-csharp.ps1 -ListCategories` and `docs/testing.md` to find other affected domains.

The TypeScript client normalizes endpoint failures into `BrowserApiResult<T>` with a player-facing `playerMessage` and optional `technicalDetails`. Default player UI should render `playerMessage`; `technicalDetails` belongs in the explicit Advanced / developer panel.

## Browser Audio And Settings

Issue #684 adds browser-tab music and cue controls without moving audio authority into React. The persistent browser audio panel stays mounted while the player moves between routes, and the `Настройки` route points to the same controls. The local C# host exposes `GET /api/audio/settings`, `POST /api/audio/settings`, and `GET /api/audio/assets/{assetId}`. These endpoints are backed by `BrowserAudioService`, which loads and saves the shared `GameSettings` audio fields (`MusicEnabled`, `MusicVolume`, `SoundEnabled`, and `SoundVolume`) through the existing `StateManager` and applies the settings back to `AudioService` so console and browser preferences stay aligned.

The browser audio catalog is local and safe by construction. Music is discovered from the same local music roots that the C# client already uses, sound cues are discovered from local sound roots, and the browser receives opaque asset IDs plus `/api/audio/assets/{assetId}` URLs. The DTO intentionally exposes no local filesystem paths; malformed IDs, traversal attempts, uncatalogued IDs, unsupported files, and missing audio files return unavailable metadata or 404 responses instead of crashing the shell or leaking paths.

The React shell does not autoplay. The `Настройки` route explains that sound starts after a player gesture and asks the player to click `Включить музыку` before tab-local music is played; cue previews use their own explicit `Проверить подсказку` click. Those user gestures select the main-menu or in-game playlist, apply the persisted volume/mute values, and catch playback failures with a short Russian player-facing notice about the current tab's sound permission. Missing audio files are treated as a normal local-install state: the UI stays usable, the settings still persist, and the game continues without music or sound cues.

Issue #689 adds the player-facing browser settings profile at `GET /api/client/settings` and `POST /api/client/settings`. The endpoint reads and writes the shared `GameSettings` authority for language, difficulty, explicit `ShowGmThoughts`, music/sound controls, and browser presentation preferences, then keeps the GM-readable `game_state/core/game_settings.json` difficulty projection current. Browser accessibility values (`BrowserFontScalePercent`, `BrowserReducedMotion`, `BrowserContrastFriendly`) are stored in the same config and applied by React as presentation classes/custom properties; they do not create separate gameplay logic.

Settings changes from React are serialized through a queue before calling `POST /api/client/settings`. Server-side writes reuse the shared browser settings gate and the local write coordinator with a settings-specific owner, so pending GM turns, rollback artifacts, and active browser prompt/session locks block config and GM-projection writes instead of being overwritten by a settings slider.

The #689 settings DTO deliberately exposes only safe player information: controls, localhost-only status, a short `game_session` locality label, and whether the local GM bridge is enabled. Raw local paths, API keys, CLI launch commands, bridge pipe overrides, provider internals, and other dangerous technical settings must stay out of the default DTO and route; use explicit advanced diagnostics for those details.

For verification, select the audio/settings host and frontend domains:

```bash
pwsh -NoProfile -File ./scripts/test-csharp.ps1 -Category browser-api-host
pwsh -NoProfile -File ./scripts/test-csharp.ps1 -Category frontend-media-audio
```

## Current Browser MVP

Ordinary player startup uses `GET /api/startup-presentation` for a single current-session menu and game presentation. The local handler retains the existing participating Main admission and short physical leases; one detached lifecycle dashboard is passed to both projectors, after the game presentation captured pending-turn visibility. The response contains `menu`, `game`, and `noActiveSession`. Recognized missing game sessions preserve the menu; unavailable detached presentation surfaces are represented as null. Authority, cancellation or publication failures still fail the request. No result is cached across requests, and no gameplay/GM approval is granted by the presentation. The separate menu/game routes and the exact Load continuation endpoint remain available. Ordinary shell refresh retains partial results and advanced diagnostics; Save still confirms its exact destination through the required refreshed surfaces.

The local host exposes:

```text
GET /
GET /api/health
GET /api/session
GET /api/game-screen
GET /api/startup-presentation
GET /api/lifecycle/dashboard
POST /api/lifecycle/validate
GET /api/explorer/command-coverage
POST /api/explorer/command
GET /api/explorer/prompt-sessions/{sessionId}
POST /api/explorer/prompt-sessions/submit
POST /api/explorer/prompt-sessions/cancel
GET /api/media/{mediaId}
GET /api/qte/state
POST /api/qte/offer
POST /api/qte/action
GET /api/audio/settings
POST /api/audio/settings
GET /api/audio/assets/{assetId}
GET /api/client/settings
POST /api/client/settings
```

`/` serves the browser game shell. With a Vite build present, the root is the #704 React app shell and #727 navigation IA: primary player routes follow `Главная → Игра → Душа → Мир → Журнал → Инвентарь`, while media and settings are secondary utility sections. The root defaults to current session/game summaries, the current realm/narrative/status surface, and short Russian guidance. It does not present the raw command console, endpoint hints, lifecycle validation, command coverage, or debug controls as the primary player flow. The default surface includes a primary prose action composer for ordinary player intent; slash commands are intentionally rejected from automatic execution and require a separate explicit `Расширенный режим` opt-in before any technical command/API path is visible.

Issue #728 adds the shared `card → modal/full-panel` detail-surface pattern for detail-rich player data. Compact cards keep `Душа`, `Герой`, and `Локация` readable in the route overview; opening one shows a consistent header with back/fullscreen/close controls, readable sections, player-facing empty/error/loading states, Escape handling, and focus restoration. The pattern consumes existing `/api/game-screen` DTO data only and does not expose raw JSON, command internals, or endpoint lists in default player details. The built-frontend smoke test writes `TestResults/browser-smoke/detail-surfaces.html` as the dependency-light visual smoke artifact for compact cards, opened desktop modal, and mobile full-panel behavior.

Issue #729 adds player-facing Reborn panels for Afterlife, Shining Abode, and Chaos Sea as a UI-only mapping over the existing game-screen state and player-default action metadata. The built-frontend smoke test also writes `TestResults/browser-smoke/reborn-panels.html` as a dependency-light visual smoke artifact for mortal locked and afterlife active states. GM-facing afterlife contract docs were not changed because no runtime contract, pending/control file, validation rule, canonical state surface, or GM-authored behavior changed.

The default surface includes the #683 contextual action menu in the `Мир` route. It is built from C# command metadata in `/api/game-screen`, groups actions into Russian game sections (`Персонаж / Душа`, `Мир`, `Квесты`, `Карта`, `Фракции`, `Хранители`, `Посмертие`, `Бой`, `Архив`, `Настройки`), and hides raw slash command IDs from normal player cards. Read-only actions open their browser result from the card. Mutating actions open the existing browser prompt-session forms, show realm availability, disabled reasons, and warning text, and submit answers through the same C# lifecycle/local-write coordinator used by migrated browser commands.

Issue #742 wires the `Начать новую главу` launcher path to the existing C# `/world_setup` browser command and prompt-session form. React never owns new-game rules: it opens the C# form, renders player-safe fields, submits prompt answers through `/api/explorer/prompt-sessions/submit`, or shows a truthful unavailable state when the menu action is disabled or missing a safe command. The ordinary launcher sanitizes command-result blocks/notifications before rendering so slash commands, endpoints, raw JSON labels, file paths, and client-owned state identifiers remain advanced-only rather than player-default copy.

Issue #759 keeps the launcher background art local and reviewable: `BookOfEternityClient.WebFrontend/public/main-menu-bg.webp` is the checked-in dark-fantasy main-menu background, and `BookOfEternityClient.WebFrontend/public/main-menu-bg.source.md` records the Pollinations generation source, prompt/art direction, safety review, and local-runtime boundary. The built-frontend smoke coverage writes `TestResults/browser-smoke/main-menu-background-art.html`, a dependency-light local HTML visual smoke artifact, not an automated screenshot, with desktop and narrow frames showing the main menu background enabled for readability review.

Issue #929 adds the first Browser UI asset catalog at `BookOfEternityClient.WebFrontend/public/browser-ui-assets/catalog.md` and a static local asset batch under `BookOfEternityClient.WebFrontend/public/browser-ui-assets/`. The current batch is deterministic local generated/development artwork because the available image preview tool did not expose retrievable files in this run; the catalog records each asset's surface, aspect ratio, prompt/art direction, provenance, final path, and fallback behavior. Runtime Browser UI loads only committed local files through `src/browserUiAssets.ts`; it does not call Codex, image tools, Pollinations, or remote image services. The built-frontend smoke coverage writes `TestResults/browser-smoke/browser-imagegen-assets.html`, a dependency-light local visual-smoke artifact, not an automated screenshot, with desktop and mobile frames for scene fallback, image-block fallback, and status ambient art.

The #704 React **Advanced / developer panel** is available only through the explicit `Расширенный режим` button. It exposes typed API contract/status diagnostics, lazily loads the lifecycle dashboard after opt-in, and issue #687 adds the read-only command coverage matrix from `GET /api/explorer/command-coverage`. Continue/New Game and slash-prefixed prose input do not open it automatically. The no-build fallback shell (`public/local-web-ui-shell.html`) still contains the older raw command console, migrated command renderer, lifecycle validation controls, QTE probes, and `/api/*` details for development/repair until those tools are rebuilt as React advanced-only components. Both shells keep the normal browser landing page player-facing and do not duplicate game logic in JavaScript.

Normal player-menu errors are short Russian messages. In the React shell, technical exception/HTTP details are only shown after explicit advanced opt-in; the fallback shell may expose them through a `Подробности` disclosure for repair without making them primary player content.

Inside the fallback shell's Advanced / developer panel, the shell includes Russian navigation and a filterable command palette for the major play areas:

- Мир смертных
- Море Хаоса
- Сияющая Обитель
- Духовный бой
- История и архив
- Диагностика

The manual slash-command input remains available for power users. Navigation buttons simply execute the same command API as typed commands, so the browser shell does not fork gameplay logic.

The renderer currently supports these DTO surfaces:

- `text`, `panel`, `table`, `list`, `keyValueGrid`, `message`, `rawJson`, and `image` blocks.
- `notifications` as message cards.
- `actions` as command buttons when an action has a direct command.
- `prompts` as browser form cards when an `interactiveSession` is present, otherwise as read-only prompt cards showing prompt text, kind, requirement flag, and selection options.
- empty, loading, HTTP error, and command failure states.

`/api/health` and `/api/session` return local session metadata: status, local-only flag, base path, `game_session` path, whether the directory exists, and the browser write-owner state. The write state includes:

- `canStartBrowserWrite`: false when a GM turn, rollback/snapshot artifact, or active non-stale UI lock blocks local writes.
- `pendingTurn`: the actionable list of GM-turn and rollback artifacts the player/repair flow must resolve first.
- `localUiLock`: current owner, kind, heartbeat, lease, stale/readable flags, and last operation for stale lock recovery.

`/api/game-screen` returns the read-only game-screen state DTO used by browser smoke tests and the default player-facing game screen. It refreshes the shared `StateManager` and exposes soul summary, player condition, world/location/time/session fields, narrative text, dialogue options, combat log, realm theme, lifecycle/turn state, QTE state, the primary prose action composer metadata, and realm flags such as `isInChaosSea` or `isInAfterlifeRealm`. GM/debug notes stay in the explicit Advanced / developer command surface and are not exposed through the default game-screen DTO. The turn state separates waiting GM turns, ready GM responses, GM-turn errors, pending-turn repair artifacts, validation repair, QTE, ready, and blocked states. This read-only game-screen endpoint is presentation-only: it does not write to `game_session`, does not normalize or delete QTE runtime files, does not start local turns, and does not replace the C# game/application logic with JavaScript rules. The composer currently accepts prose in the UI as the primary player intent surface, but safe browser turn-writing remains a separate lifecycle task; no `turn_request.json` is created from the default screen in this slice.

`/api/lifecycle/dashboard` feeds the browser **Панель состояния**. It combines the same local session status with a lightweight soul summary, pending-turn artifacts, local UI lock state, validation summary, and Russian repair/continue guidance. The browser uses this endpoint to show whether the save is in ordinary play, waiting for a GM turn, ready for accepted-turn processing, blocked by a turn error, or blocked by validation errors. The endpoint is informational: it does not mutate the save.

`POST /api/lifecycle/validate` runs the same `ValidationService` used by console mode and returns grouped validation issues for browser rendering. The response includes total issue/error/warning counts, groups by severity/category/section, and a bounded issue list with file path, code, message, expected/actual values, and repair hints where available. This is the browser lifecycle entrypoint for repair triage; it does not replace the console repair flow yet.

`/api/explorer/command` accepts a JSON body:

```json
{
  "command": "/help",
  "advancedEnabled": false
}
```

It returns an `ExplorerCommandResult` DTO. `advancedEnabled` is optional and must be set only from the explicit browser advanced/debug mode; default player calls leave it false so GM-only raw JSON remains hidden. Chaos Sea Guardian Politics default output also omits rows marked `visibility: hidden`, `visibility: gm_only`, or `isPlayerVisible: false`, preserving only safe summaries and hidden counts. Afterlife Profile and Spiritual Arts browser outputs also gate full `afterlife_entity_profiles.json` diagnostics behind `advancedEnabled` or `ShowGmThoughts`; default `/afterlife_profiles` shows visible goals, visible Fate Cards, known mask/persona summaries, and safe profile summaries without `gmThoughtsSummary`, hidden cards, concealed mask truth, directives, or raw profile JSON. The command API uses the shared Explorer slash-command parser: the raw input is separated into canonical command identity, alias token, arguments, and recognized subcommand where applicable. This means browser calls may use the same base command aliases, argument tails, and supported subcommands as console-oriented command metadata. Browser-executable commands are executed through browser-safe DTO builders; planned, unknown, malformed, or blocked commands return structured `Blocked`/`Failed` DTOs in Russian instead of invoking console-bound handlers.

If a migrated command returns `RequiresInput`, the browser host creates a local prompt session and attaches:

```json
{
  "interactiveSession": {
    "sessionId": "prompt_...",
    "submitEndpoint": "/api/explorer/prompt-sessions/submit",
    "cancelEndpoint": "/api/explorer/prompt-sessions/cancel",
    "requiresLocalUiLock": true,
    "ownerId": "browser:..."
  }
}
```

Prompt sessions let the browser pause, resume by `GET /api/explorer/prompt-sessions/{sessionId}`, submit answers, or cancel. Sessions for potentially mutating local-turn commands acquire the same `game_state/control/local_ui_session_lock.json` ownership used by console mode. Invalid submissions return the original prompts plus validation notifications instead of invoking Spectre.Console.

`POST /api/explorer/prompt-sessions/submit` accepts:

```json
{
  "sessionId": "prompt_...",
  "answers": {
    "world_setup_mode": "create_or_edit",
    "world_title": "Королевство пепельных колоколов"
  }
}
```

For read-only or not-yet-migrated interactive commands, successful submissions complete the browser prompt session and return a DTO containing the accepted answers. Mortal World write commands that reached mutating parity now execute their domain write during prompt submission through the browser local-write coordinator. Domain validation errors keep the prompt session and local UI lock open so the player can correct the form instead of losing the staged input.

`GET /api/media/{mediaId}` serves local image files referenced by browser DTOs. `mediaId` is an opaque id generated by the client; the endpoint revalidates every request and only serves supported image files under approved local media roots:

- `game_session/images/**`
- `game_session/output/**`

It does not accept arbitrary filesystem paths. Traversal, non-media roots, missing files, and unsupported extensions return a bounded Russian JSON error instead of exposing local paths.

`/api/qte/state` exposes the current local QTE state. It returns one of:

- `Offer`: `output/qte_offer.json` is pending and the browser can accept or decline it.
- `Active`: `game_state/control/qte_runtime.json` has an accepted scene and exposes the current chapter/action choices.
- `Completed`: the last submitted action reached a terminal outcome.
- `Declined`, `Failed`, or `NoScene` for the corresponding local states.

`POST /api/qte/offer` accepts `{ "decision": "accept" }` or `{ "decision": "decline" }`. Accepting starts the QTE runtime without invoking console prompts; declining records the decline in the same runtime file and clears the ready signal files.

`POST /api/qte/action` accepts `{ "actionId": "...", "grade": "success|partial|fail" }`. Branch-choice actions can omit `grade`; timed/check actions currently submit the resolved grade from the browser UI. Terminal outcomes use the same local state distributor and normalizer as console QTE. The browser path tolerates pre-existing unrelated validation errors in the save, but still rejects new validation errors introduced by the QTE outcome.

Browser command parity is tracked per command alias, not as a single coarse migrated flag:

- `read-only parity`: the browser can execute the same non-mutating command surface as console and render the shared DTO.
- `interactive form pending`: the browser can parse the command and render status/prompt DTOs, but the full domain write/repair flow is still tracked by the relevant follow-up task.
- `status-only`: the browser shows current state for a command that mutates in console, but intentionally does not perform the mutation yet.
- `mutating parity`: the browser owns the same write path, lock behavior, pending-turn behavior, and rollback behavior as console.
- `planned`, `blocked`, and `console-only temporarily`: the command is known but not browser-executable yet, with an explicit follow-up or reason.

Universal/meta read-only parity currently includes:

- `/help`, `/помощь`
- `/status`, `/статус`
- `/soul`, `/душа`, `/soul_relics`, `/реликвии`, `/afterlife_archive`, `/архив_души`, `/archive_candidates`, `/архив_кандидаты`, `/soul_quests`, `/квесты_души`
- `/codex`, `/кодекс`, `/achievements`, `/достижения`, `/chronicle`, `/хроника`, `/story`, `/рассказ`, `/история`, `/behavior`, `/поведение`, `/lives`, `/жизни`, `/feathers`, `/перья`, `/world_rules`, `/правила_мира`
- `/gallery`, `/галерея`, `/math`, `/математик`, `/gm`, `/гм`, `/debug`, `/отладка`, `/mods`, `/моды`, `/system_guardians`, `/системные_хранители`, `/извечные_хранители`
- `/saref`, `/сареф`, `/saref_story`, `/история_сарефа`, `/wings_of_angels`, `/крылья_над_бездной` as the hidden main-story view. Before the story is discovered, the browser keeps the same no-spoiler answer: `ты пока не знаешь, что искать`.
- `/воспоминание`, `/воспоминание_статус`, `/воспоминание_начать`, `/воспоминание_способности`, plus spaced subcommand forms such as `/воспоминание начать`, as the read-only Saref memory-scene view.

`/gallery` and `/галерея` render saved images from `game_session/images/**` as browser `image` blocks using safe `/api/media/{mediaId}` URLs. Console image behavior is unchanged: console mode still uses the existing image service and external viewer options.

`/math` and `/математик` are read-only calculator surfaces. They accept a formula plus optional `name=value` variables and return existing DTO block types (`panel`, `keyValueGrid`, `table`, `message`, `rawJson`) with the normalized expression, variables, result, rounding, warnings, and structured error details.

Mortal World read-only parity currently includes:

- `/inv`, `/inventory`, `/инв`, `/инвентарь`
- `/npc`, `/npcs`, `/characters`, `/нпс`, `/персонажи`
- `/quests`, `/квесты`
- `/map`, `/карта`, `/where_am_i`, `/где_я`
- `/factions`, `/фракции`
- `/skills`, `/навыки`, `/stats`, `/статы`, `/характеристики`
- `/world_news`, `/новости_мира`
- `/rival_threads`, `/чужие_нити`
- `/guardian_corrections`, `/коррективы_хранителя`
- `/locations`, `/локации`, `/transport`, `/транспорт`
- `/effects`, `/эффекты`, `/combat`, `/бой`
- `/weather`, `/погода`
- `/books`, `/книги`, `/читать`
- `/storage_access`, `/доступ_к_хранилищам`
- `/interactions`, `/взаимодействия`

`/map` and `/карта` mean the visual map. They return a shared `map` DTO block in addition to the raw JSON repair payloads. Console `/карта` writes `output/map_viewer.html` through the standalone `LocalMapViewerAssets` package. React command results render the same `MapViewDto` as a local SVG atlas with zoom/reset controls, z-level filtering, layer filtering, node selection, legend, and detail cards. New realm projections should extend `LocalMapViewService` and the `MapViewDto`; they should not create a new runtime authority for map state.

`/locations` and `/локации` mean the location list/details flow. Browser command results show current location, adjacent exits, discovered locations, and updated locations, including both root-level `newLocations` / `locationUpdates` and wrapped `worldMapUpdates.newLocations` / `worldMapUpdates.locationUpdates` shapes. Raw JSON remains available as advanced detail, but the default player result must be meaningful without opening raw data.

The DTO is realm-agnostic (`realm`, `nodes`, `links`, `regions`, `layers`, `zLevels`, owner/influence fields) so Mortal World, Chaos Sea, and Shining Abode projections can reuse the same renderer. The map service chooses the projection from `game_state/meta/soul_state.json.currentRealm`: Mortal World reads `game_state/world/current_location.json` and `game_state/world/world_map.json`; Chaos Sea reads `game_state/meta/guardians.json` and builds a non-geographic Guardian Abode constellation from `activeGuardian`, `chaosSeaNavigation.currentAbodeId`, `discoveredAbodes`/`knownAbodes`, and Guardian `abode` data; Shining Abode reads `game_state/meta/shining_abode_state.json` and builds a civic mandala from `halls[]`, `factions[]`, residents, leadership, and projects. It keeps console fallback behavior unchanged and writes no game state.

The map visual direction is a dark-fantasy parchment atlas, not a technical graph. The reusable renderer uses Russian-first controls and labels:

- `Уровень`, `Слой`, `Приблизить`, `Отдалить`, `Сброс`.
- `Легенда карты` with current point, ordinary point, and faction influence swatches.
- parchment texture, ink-like route lines, selected/hover node states, and an empty-state card saying there are no points on the selected level/layer.
- selected node cards with details and faction ownership/influence where the projection can provide them.
- Mortal location cards include available type, region, biome, known/discovered state, description, last events, exits, storage/threat counts, and coordinates. Missing coordinates degrade into stable schematic coordinates and are marked as schematic in the card instead of breaking the viewer.
- The political overlay toggle (`Политическое влияние`) renders existing faction-control data only. Dominant factions come from `location.factionControl[]` and `factions[].controlledTerritories[]`; disputed locations are shown as `Спорная зона` when multiple meaningful influences are close. The viewer uses soft halos/cluster regions rather than pretending to know exact borders.
- Chaos Sea cards show Guardian, domain, reputation, Abode power, residents, projects, available actions, and discovery state when those fields exist. The current Abode is centered and marked as current, the active Guardian is called out in the card, and other discovered Abodes use deterministic constellation coordinates derived from stable ids/domain instead of fake world coordinates.
- Shining Abode cards show hall descriptions, dominant faction ownership, faction strength, leadership, residents, and projects when those fields exist. Factions without a valid `hallId` are grouped under a visible `Без закреплённого зала` fallback instead of disappearing.

Mortal World mutating parity currently includes:

- `/distribute`
- `/companion_directive`
- `/faction_directive`
- `/craft`

These return `ExplorerCommandResult` DTOs with local GM-turn status, target lists, current raw JSON where useful, and input prompts. On submit they use the shared local UI lock and rollback capture before mutating:

- `/distribute`: updates `game_state/misc/characteristics.json` and `game_state/player/stat_points.json`, rejecting unknown stats, non-positive allocations, over-budget spends, and stat values above 100.
- `/companion_directive`: updates `playerCompanionDirective` in `game_state/npcs/npc_core.json` for a matching active companion.
- `/faction_directive`: updates `playerStrategyDirective` in `game_state/factions/faction_core.json` for a player-owned or player-member faction.
- `/craft`: writes `game_state/control/pending_craft_request.json` with `recipeId`, `craftIntent`, source, status, and request id for GM resolution; the next Mortal World turn reminder surfaces the pending craft so the GM does not have to infer it from disk manually.

Chaos Sea read-only parity currently includes:

- `/chaos_sea`, `/море_хаоса`
- `/guardians`, `/хранители`
- `/abode_power`, `/сила_обители`
- `/guardian_projects`, `/проекты_хранителей`
- `/abodes`, `/обители`
- `/gacha`, `/гача`

Chaos Sea mutating parity currently includes:

- `/abode_offering`, `/подношение_обители`
- `/found_guardian_mantle`, `/учредить_хранителя`

These show pending contract state, active GM-turn blockers, target choices, and browser DTO prompts. On submit, the browser uses the shared local write coordinator to create the relevant pending request and to apply local resource consumption where the console flow also does it, including Ink Feather spends, Soul Relic consumption, and Archive-entry consumption.

Shining Abode browser surfaces currently include:

- `/shining_abode`, `/сияющая_обитель`
- `/shining_politics`, `/сияющая_политика`
- `/shining_treasury`, `/казначейство`
- `/source_of_light`, `/источник_света`

`/shining_treasury` and `/source_of_light` have browser mutating parity. Treasury submit operations can deposit, withdraw, claim interest, and exchange through the shared Shining treasury service. Source of Light submit creates the client-owned `game_state/control/pending_source_of_light_capstone.json` request after the same unlock and pending-contract blockers used by console mode.

Saref/Wings story browser surfaces currently include:

- `/сареф найти_крылья`, `/saref find_wings`: mutating parity for creating `game_state/control/pending_saref_wings_infiltration.json` after the same Shining Abode, route-unlock, pending-turn, and local UI lock checks as console mode.
- `/сареф преимущество`, `/saref use_advantage`: browser form that returns a GM-facing `SAREF_ADVANTAGE_USE` payload for spending a discovered Saref advantage in the surrounding turn.
- `/сареф конфронтация`, `/saref confrontation`: browser form that returns a GM-facing `SAREF_FINAL_CONFRONTATION` payload for resolving the final Saref scene through `sarefMainStoryUpdate`.
- `/сареф разорвать_клятву`, `/saref break_oath`: browser form that returns a GM-facing `SAREF_OATH_BREAK` payload for the oath-break arc.
- `/сареф поручение`, `/saref agenda`: browser form that returns a GM-facing `SAREF_OATHBOUND_AGENDA` payload for post-deal Wings assignments.

Only `/сареф найти_крылья` writes a local pending contract directly. The other Saref action forms mirror console route-tag behavior: they produce structured GM-action payloads and rely on the accepted-turn response to mutate canonical story state.

Afterlife combat and entity browser surfaces currently include:

- `/afterlife_profiles`, `/профили_загробья`
- `/afterlife_inbox`, `/уведомления_загробья`
- `/spiritual_conflict`, `/духовный_конфликт`
- `/spiritual_combat_log`, `/журнал_духовного_боя`
- `/spiritual_combat_help`, `/духовный_бой`
- `/spiritual_arts`, `/духовные_искусства`

`/afterlife_inbox` and `/spiritual_arts` have browser mutating parity. Inbox submit can mark one notification or all notifications read. Spiritual Arts submit can upgrade standard arts, learned special arts from `afterlife_entity_profiles.json`, or `spirit_focus` with Чернильные Перья or, in Shining Abode, Искры Света while respecting active-conflict and pending-contract blockers.
Default `/afterlife_profiles` is player-facing: it omits full profile raw JSON plus hidden actor motivations, hidden Fate Cards, and unrevealed mask internals. The same command may include the full diagnostic profile JSON only when the browser request sets `advancedEnabled=true` or shared settings have `ShowGmThoughts=true`.

Lifecycle/local-turn browser surfaces currently include:

- `/validate`, `/валидация`: runs the same `ValidationService` as the console command and renders grouped issues.
- `/world_setup`, `/настройка_мира`: shows `incarnation_world_setup.json`, `next_life_scenario_core.json`, current realm, and browser prompts for editing or clearing. On submit, `create_or_edit` writes `game_state/control/incarnation_world_setup.json` and refreshes `game_state/control/next_life_scenario_core.json`; `clear` deletes both.
- `/spiritual_action`, `/духовное_действие`: shows active afterlife conflict state, response surface, and prompts for the player's spiritual action route tag. Submit returns a structured GM-action payload (`AFTERLIFE_SPIRITUAL_ACTION`) for the surrounding turn flow; it does not directly mutate canonical state by itself, matching the console command's route-tag behavior.

Every migrated local-turn protocol result includes a `Локальный ход / GM-turn protocol` panel. It reports whether these artifacts exist:

- `input/turn_request.json`
- `ready/turn_complete.json`
- `ready/turn_error.json`
- `game_state/control/pending_turn_snapshot.json`
- `game_state/control/pending_turn_snapshot/`
- `game_state/control/explorer_local_turn_rollback/`

If any active GM-turn or rollback/snapshot artifact exists, local-turn command DTOs return `Pending` so the browser can observe the long-running or late-response state without invoking console-only prompts.

Interactive prompt submission is active in the current browser shell. Migrated Mortal World, Chaos Sea, Shining Abode, and afterlife combat/entity write commands above commit local files directly from forms where the console command writes local state. QTE offer/scene/action protocol is available through the `/api/qte/*` endpoints and the “Проверить QTE” shell panel.

## Session Lock And Pending Turns

The shared save/session model means local writes must not happen concurrently from two UI owners. The lock file is:

```text
game_state/control/local_ui_session_lock.json
```

Current rules:

- Read-only command DTOs may render while another UI owner holds the lock.
- Mutating console commands acquire or refresh the lock before writing local state.
- Browser write flows use the shared browser write coordinator: it checks pending-turn artifacts, acquires or refreshes the local UI lock, captures rollback baselines for targeted files, restores those files on failed staging, and releases the lock after the write attempt.
- Browser local-turn DTOs create interactive prompt sessions that can collect, validate, resume, submit, and cancel prompt answers. The shared prompt layer does not yet perform every domain-specific file write; those write paths are migrated command-by-command.
- Browser QTE endpoints write through the QTE runtime and state distributor; do not run the same QTE flow simultaneously in console and browser.

If the browser shows `Pending`, inspect the local-turn panel. It normally means one of these artifacts exists:

- `input/turn_request.json`
- `ready/turn_complete.json`
- `ready/turn_error.json`
- `game_state/control/pending_turn_snapshot.json`
- `game_state/control/pending_turn_snapshot/`
- `game_state/control/explorer_local_turn_rollback/`

Finish, accept, cancel, or repair the pending GM turn before starting another local write flow.

Stale lock recovery:

- First close the other console/browser instance if it is still running.
- If `local_ui_session_lock.json` has an old `heartbeatAtUtc` beyond its `leaseSeconds`, a different owner may replace it on the next mutating command.
- If a malformed lock is fresh, it blocks mutation. If it is stale by file timestamp and no UI process is active, it may be replaced or deleted during repair.
- Do not delete a fresh lock just to force a command; that risks two frontends writing the same save at once.

See also `docs/web-ui/local-ui-session-lock.md` for the lock-file shape and ownership rules.

See also `docs/web-ui/browser-parity-checklist.md` for the manual shell parity checklist used when changing browser navigation, forms, progress states, QTE, media, and raw JSON rendering.

## Automated Browser Smoke And Parity Verification

Issue #705 defines the frontend-aware local and CI verification pipeline. Install frontend dependencies, then select the affected domains. The category runner builds frontend assets before built-host smoke tests so `BookOfEternityClient.WebFrontend/dist/index.html` exists and the C# host serves the same assets that will be packaged in CI. Use `./scripts/test-csharp.ps1 -ListCategories` and `docs/testing.md` to find other domains and result artifacts:

```powershell
npm ci --prefix BookOfEternityClient.WebFrontend
./scripts/test-csharp.ps1 -Category browser-api-host
./scripts/test-csharp.ps1 -Category browser-command-parity
```

On MSYS/bash shells the same command uses slash paths:

```bash
npm ci --prefix BookOfEternityClient.WebFrontend
pwsh -NoProfile -File ./scripts/test-csharp.ps1 -Category browser-api-host
pwsh -NoProfile -File ./scripts/test-csharp.ps1 -Category browser-command-parity
```

`browser-api-host` launches `LocalWebUiHost` against the built Vite `dist/` directory, verifies the root shell, SPA route fallback, `/api/main-menu`, `/api/session`, `/api/game-screen`, and confirms missing `/api/*` and `/assets/*` requests stay real 404 responses instead of being swallowed by the HTML fallback. The smoke writes practical HTML/network/navigation diagnostics to `TestResults/browser-smoke/`: `root.html`, `game-route.html`, `main-menu.json`, `session.json`, `game-screen.json`, `network.json`, `first-screen-visual-qa.html`, `navigation-ia.html`, `detail-surfaces.html`, and `reborn-panels.html`.

GitHub Actions uploads those files as the `browser-smoke-artifacts` artifact when present. `navigation-ia.html` is the dependency-light visual smoke artifact for desktop/mobile player navigation. Issue #723 adds `first-screen-visual-qa.html`, a dependency-light HTML visual smoke artifact for the default Browser Client first screen. It has explicit desktop/mobile frames and should be reviewed against the old React UI/UX reference only: central launcher, primary CTA, polished cards, tabs/sections, and save/config actions. It is not automated PNG screenshots; it is local/offline and has no external API key required, keeping CI offline-friendly until a future tracked task selects browser screenshot automation.

Regression checklist: primary CTA; no technical hero copy; no repeated unavailable alerts; no emoji route icons; advanced debug secondary behind explicit opt-in. Guard tests: `BrowserVisualQa_DocumentsFirstScreenArtifactAndRegressionChecklist` and `LocalWebHostDocs_DocumentBrowserVisualQaArtifactWorkflow`.

Select the affected browser category before changing browser root/menu/session/game-screen state, lifecycle dashboards, command migration metadata, prompt sessions, QTE, media, or command rendering:

```powershell
./scripts/test-csharp.ps1 -Category browser-api-host
./scripts/test-csharp.ps1 -Category browser-command-parity
```

On MSYS/bash shells the same command uses slash paths:

```bash
pwsh -NoProfile -File ./scripts/test-csharp.ps1 -Category browser-api-host
pwsh -NoProfile -File ./scripts/test-csharp.ps1 -Category browser-command-parity
```

`browser-api-host` covers the local host root page, main menu, session status, read-only game-screen state, lifecycle dashboard, command DTO execution, and browser prompt/form submission. `browser-command-parity` guards command metadata so every Explorer command definition carries an explicit browser UX decision instead of relying on a silent default. For QTE or media changes, select their listed browser and frontend categories as well.

## Temporary Browser Limitations

The browser is no longer just a read-only shell, but several flows remain intentionally console-only or browser-status-only until their write UX is fully migrated:

- Interactive multi-step prompt submission is available as a browser prompt-session protocol. Some domain-specific local-turn writes still return accepted answers only; console mode remains the complete path until each write command is migrated.
- `/spiritual_action` returns the same route-tag payload shape as the console command, but the browser shell does not yet provide a full typed turn composer around that payload. Use the returned JSON/text as the GM-action payload for the active turn flow until the broader browser game shell is completed.
- Saref/Wings action forms are migrated as local pending creation or GM-action payloads, but the browser shell does not yet provide a full typed turn composer around those payloads.
- Browser gallery display is migrated for saved local files. Entity-specific image generation, regeneration, cleanup, and export actions remain console-command behavior until their own browser forms are migrated.

These limitations are intentional migration boundaries, not separate game rules. Console and browser still use the same local `game_session` data.

## Troubleshooting

- Browser cannot connect: confirm the process is still running and open the exact loopback URL printed at startup, usually `http://127.0.0.1:8787`.
- Port already in use: launch with `--web-url http://127.0.0.1:<free port>`.
- Host rejects the URL: use `localhost` or `127.0.0.1`; the local web host refuses non-loopback addresses.
- Browser shows a different save: restart browser mode with the same base path you use for console mode.
- Command stays `Pending`: resolve the active GM turn or remove stale pending-turn artifacts only after confirming no GM response is still expected.
- Mutating command is blocked by a local UI session lock: close the other UI owner or wait for the lease to expire; inspect `game_state/control/local_ui_session_lock.json` before repair.
- A command says it is status-only or not fully interactive in browser: run the same command in console mode for the complete workflow until that browser write path is migrated.

