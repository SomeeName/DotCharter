# The MCP server for AI apps (`DotCharter.Mcp`)

An AI app the user picks (Claude Code, Claude Desktop, any MCP client) reads the chart open
in DotCharter and proposes edits. The app checks each proposal and holds it; only the charter
applies one. Epic #1107; this page covers the server and its tools (#1122), the pipe host and
the bridge exe (#1123), the Settings group with the app wiring (#1124) and the review block in
the Issues tab (#1125). The user page is [docs/guide/ai-apps.md](../../guide/ai-apps.md).

## Where it lives

- **`DotCharter.Mcp`** is the only project that references the MCP SDK
  (`ModelContextProtocol.Core`, no hosting package, no AspNetCore). Layering row:
  Core, Localization, Services, Tone (`AssemblyLayeringTests`, which also pins that no
  other project declares a `ModelContextProtocol*` package).
- The held proposals themselves are `DotCharter.Services/Editing/Proposals/`
  ([chart-proposals.md](chart-proposals.md)); the server only translates.

| File | What it does |
|---|---|
| `DotCharterMcpServer.cs` | the tool table, the server options (name, instructions, tools capability, list and call handlers), the 256 KB request cap and the 64 KB result cap; `Create(ITransport)` makes a server for one client |
| `IMcpOpenChart.cs` | the open chart and the level the editor shows; read on the UI thread only |
| `McpChartScope.cs` | one call's arrangement (index AND name), level, revision, grid and range |
| `McpGrid.cs` | positions as ms plus the grid spelling `measure.beat` or `measure.beat+n/d` (both 1-based); reads the spelling back exactly |
| `McpJson.cs` | camelCase JSON, strict decode (an unknown field, a missing field, a wrong type or a null all refuse), input schemas from the argument records |
| `McpPaging.cs` | pages under 64 KB with `nextCursor`; a cursor is tied to the revision it was read at |
| `McpEnglishText.cs` | English strings for finding messages, whatever the UI language is |
| `Tools/McpChartReader.cs` | the read projections |
| `Tools/McpFindingsTool.cs` | `get_findings`: the quality report, built on a copy off the UI thread |
| `Tools/McpProposalTools.cs` | the proposal tools, `list_proposals` and `withdraw_proposal` |
| `Tools/McpToolArgs.cs`, `Tools/McpToneArgs.cs` | every tool's argument record (its input schema) |
| `Tools/McpToneReader.cs` | the tone read tools: the open project's tones and the gear catalogue the app ships (`RsGearCatalog`), never a Rocksmith install |
| `McpPipeHost.cs` | serves the server on the named pipe, one `McpServer` per connected bridge; `Start` (`Started` / `AlreadyRunning` / `InUse`), `StopAsync`, `DisconnectAllAsync`, `Clients`, `ClientsChanged` |
| `McpPipeName.cs` (linked in from `DotCharter.McpBridge`) | the pipe name, one rule for the app and the bridge |
| `McpAppServer.cs` | `Services/Online/AiApps/IAiAppServer` over the pipe host, for the settings page: start, stop, disconnect, clients, the bridge path (`AppContext.BaseDirectory`), logging under `AppLogCategory.Mcp` |
| `McpOpenChart.cs` | `IMcpOpenChart` over `ProjectState`: the active project and the level the editor shows (the hardest level for another arrangement) |

## The pipe and the bridge

No network listener: an AI app starts `app\DotCharter.McpBridge.exe` as an ordinary stdio MCP
server, and the bridge copies bytes between its stdin/stdout and the app's named pipe.

- **Pipe name** (`McpPipeName`): `DotCharter.Mcp.<user SID>`. With `DOTCHARTER_DATA_ROOT` set, a
  16-hex tag of that folder (normalized and case-blind as `UserDataFolders` reads it) is added, so
  an automated or test launch never takes the user's real pipe. `DOTCHARTER_MCP_PIPE` replaces the
  whole name, for tests only.
- **Security** (`McpPipeHost.CreateSecurity`): the ACL allows the current user alone, denies
  `NT AUTHORITY\NETWORK` (no remote SMB client), is protected from inheritance and names the
  current token's owner as owner. The host builds this ACL itself rather than passing
  `PipeOptions.CurrentUserOnly`, because on the server side that option replaces the ACL it is
  given and the network deny would be lost. The bridge connects with `CurrentUserOnly`, which
  refuses a pipe owned by anyone else. There is no token.
- **One owner**: the first instance is created with `PipeOptions.FirstPipeInstance`, so a second
  DotCharter on the same name gets `McpPipeStart.InUse`. At most `MaxClients` (8) bridges at once.
- **Bridge lifetime** (`McpBridgeRunner`): it connects on the client's first message (2 s). With no
  pipe it answers that request with a JSON-RPC error (`-32000`, "DotCharter is not running, or AI
  apps are off …") and exits 2; a pipe whose ACL refuses this user exits 3 with its own message.
  When the app closes the pipe (`StopAsync`, `DisconnectAllAsync`) or the client closes stdin, the
  bridge exits, so it never holds `app\` open during an update.
- **Shipping**: NativeAOT (~1.6 MB), no first-party references and no MCP SDK (layering row
  `DotCharter.McpBridge` → nothing). `New-Release.ps1`'s `Publish-McpBridge` publishes it like the
  launcher and copies only the exe into `app\`, so the payload manifest lists it and the install's
  top level is unchanged. A dev build (no runtime identifier) gets the managed bridge copied beside
  `DotCharter.exe` by the UI project's `DotCharterCopyMcpBridge` target, so the Settings snippet
  points at a real exe there too.
- **Lints**: `InboundListenerPortTests` allows a named-pipe server only in `McpPipeHost.cs` and the
  VST sandbox, and pins the ACL and first-instance shape of the MCP one.

## Settings and app wiring

- **The setting** is `AppConfig.McpEnabled`, off by default and never restored from a backup
  (`AppConfigBackupFilter.NeverKeys`). Settings ▸ Online & AI ▸ "AI apps (MCP)" is the tab
  `SettingsTabKeys.AiApps` (`Presentation/Screens/Settings/AiAppsSettingsViewModel`, view
  `UI/Views/Settings/AiAppsSettingsView`): the switch, a status line (off, waiting, the connected
  apps by their `initialize` name, or another window holds the pipe), "Copy for Claude Code" and
  "Copy for Claude Desktop" (`Services/Online/AiApps/AiAppSnippets`, through `ISystemClipboard`, with
  the real bridge path) and "Disconnect all".
- **On and off**: the tab's Save calls `AiAppServerSetting.ApplyAsync`, which starts the host or
  stops it (closing the pipe and every bridge). At startup `App` starts it when the setting is on;
  while it is off no pipe exists.
- **DI** (`App.OnlineServices.cs`): `ChartProposalHost`, `IMcpOpenChart`, `DotCharterMcpServer`,
  `McpPipeHost` (IDisposable and IAsyncDisposable; its `Dispose` stops on a pool thread, so the
  container may dispose it on the UI thread) and `IAiAppServer`, the last four on Windows only.
- **Logging**: category `AppLogCategory.Mcp`: on/off, each client's connect and leave (name and
  version), each tool call (name, request and result bytes, ms) and each proposal's verdict (id,
  kind, rejection codes). Never chart contents. The General tab's category toggles leave it as
  the config has it.

## The review block (Issues tab)

- **`ChartProposalsViewModel`** (`DotCharter.UI/ViewModels/Editor/Inspector/`, a DI singleton,
  `InspectorViewModel.Proposals`) is the charter's side of `ChartProposalHost`, and the service that
  drives it in the app. It lists the held and stale proposals, oldest first, one `ChartProposalRow`
  each (client, kind, measures, change count, the stale reason in the UI language). The host raises
  `Changed` on the MCP thread, so the rows are rebuilt through `IUiDispatcher.Post`.
- **Tone rows** (#1144): kind "Tone" with the tone's key, or "Tone slots" with the arrangement, and under the
  summary the first three changes spelled out (`ToneProposalText`); the tooltip has them all. A click moves nothing
  and clears another row's marks, because a tone has no place in the chart.
- **The Tone Designer rule**: Apply on a tone row is refused while the designer is open (`IDialogs.Changed` with
  `IToneDesignerScreen`), the status bar says to close it, and the proposal keeps waiting. The designer writes every
  edit as it is made except a key still being typed, and a change from outside reloads its editor and drops that key.
  Closing writes the key; then Apply checks the proposal against the project as it is, so one for the edited tone
  is stale and one for another tone goes in.
- **Row click** (`ReviewCommand`) switches to the proposal's arrangement and level, seeks to its
  start and publishes `ChartProposalHost.Marks` through `ChartEditorViewModel.PublishReviewHighlight`.
  The marks are cleared when that proposal is applied, rejected or leaves the list.
- **Apply** calls `ChartProposalHost.Apply` with the live project and the editor's history: one undo
  step, or the row turns stale (`StaleChartChanged`, `StaleArrangementGone`, `StaleNoChange`, each
  mapped to its own `Proposals_Stale_*` text) and offers Reject only. **Reject** calls `Reject`.
- **Status note**: a proposal that arrives sets `ProjectState.MainDisplayMessage`
  (`Proposals_Status_Arrived`: "Claude Code proposed fingering for m. 12–20").
- **View**: `Views/Editor/Inspector/ChartProposalsView.axaml`, docked full width above the Issues
  cards in `IssuesInspectorView`. Its frame is hidden while nothing waits, so an empty block has
  no height and the cards keep the tab. Buttons are the cards' own `ColumnFlowButton` (Apply adds
  `ColumnFlowPrimary`), so they keep their neighbours' size.
- The span is measures: a sound plan's end is exclusive (`ChartSoundPlan.Contains`), a structure
  span ends on its last marker.

## Tools

Tools only, no resources or prompts. Read tools carry `readOnlyHint`. Every result is JSON text
with `projectId` and the arrangement's `revision`; with no chart open every tool answers a tool
error. Tools never take file paths.

| Tool | Notes |
|---|---|
| `get_project` | title, artist, length, measures, arrangements (index, name, type, strings, tuning, capo, revision, levels, shown level, note and chord counts) |
| `get_beats` | per measure: start ms, time signature, tempo, beat times |
| `get_structure` | sections and phrases with start, end and iteration |
| `get_sounds` | notes and chords in a range (measures or ms), at most 500 a page |
| `get_chord_templates` | id, frets, fingers, name, display name, arpeggio, use count |
| `get_anchors`, `get_hand_shapes` | FHP anchors; hand-shape spans |
| `get_findings` | the quality report's findings, at most 200 a page, English messages |
| `get_tones` | each project tone: key, name, revision, volume, descriptors, amp, use count; keys used with no tone behind them |
| `get_tone` | one tone in full: volume, descriptors, gear and knob values per slot, where it is used |
| `get_gear_catalog` | the shipped catalogue by type, keys or text: knob keys, units, ranges, defaults; the first page adds the slot rules, the volume range and the descriptors |
| `get_tone_slots` | an arrangement's base, slots A to D and tone changes |
| `list_proposals` | this client's proposals and their status; a held one the chart has moved away from also carries `outOfDate`, the reason its row shows (`ChartProposalHost.OutOfDateReason`) |
| `propose_anchors`, `propose_fingering`, `propose_chord_names`, `propose_structure` | answer `held` with an id, or `rejected` with `{code, reason, at}` rows (`ChartProposalRejectionCodes`) |
| `propose_tone`, `propose_tone_edit`, `propose_tone_rename`, `propose_tone_delete`, `propose_tone_slots` | the same answers; an edit sends only what changes, down to one knob |
| `withdraw_proposal` | takes back one of this client's held or stale proposals |

There is no apply tool. The client's name from its `initialize` message is the proposals' source.

## Threading

Each tool call hops to the UI thread once (`IUiDispatcher.InvokeAsync`) and builds its bounded
projection there. A proposal is resolved there too: the revision is compared with the live
arrangement (`stale-revision`), the grid positions are parsed (`malformed`) and the project is
cloned. `ChartProposalHost.Propose` then checks the clone off the UI thread, one proposal at a
time (a semaphore). The clone has its own revision counter, so the request carries the clone's. A tone proposal has no arrangement:
it quotes the tone's `ToneRevisions.Of`, which is read off the tone's contents and so is the same in the clone.

## Tests

`DotCharter.Tests/Mcp/DotCharterMcpServerTests` runs a real `McpClient` against the server over
two `System.IO.Pipelines` pipes (`McpTestRig`): the pinned tool list, each read tool on
`ChartProposalFixture`, paging and the stale cursor, the no-chart error for every tool, malformed
arguments, the request cap, held and rejected proposals, and the grid spelling. `McpToneToolsTests`
does the same for the tone tools: every kind held, applied, undone and redone, every refusal, and the stale cases.

`DotCharter.Tests/Mcp/McpPipeBridgeTests` starts the REAL bridge exe (hidden, redirected stdio;
the test project references the bridge project so its exe lands beside the tests) against an
in-test `McpPipeHost` on a unique pipe: the live ACL read back (owner, current user only, network
deny), `initialize` + `tools/list` + `get_project` through the bridge with the name derived from a
data root, no host (JSON-RPC error, exit 2), a squatter whose ACL denies this user (exit 3), a
second host on the same name (`InUse`), and the host stopping (the bridge exits), restarting (a
new bridge connects) and disconnecting all clients. Every wait is bounded (20 s).

`DotCharter.Tests/Mcp/McpAppServerTests` drives `McpAppServer` on a real pipe: off means no pipe
exists, on opens it, a client shows by its name, off closes the pipe and the client, the log
lines; plus the bridge path and `McpOpenChart`. `Presentation/Settings/AiAppsSettingsViewModelTests`
covers the tab (off by default, round trip, Save on and off, in use, names, both snippets, search);
`Perf/SettingsConstructionUiPerfSmokeTests` lays the view out on fakes and on the real view model.

`UI/ViewModels/Editor/ChartProposalsViewModelTests` covers the review block on the real host and
`ChartProposalFixture`: empty, a held row (texts, status note), Apply as one undo step and Undo,
Reject, the stale case (Apply writes nothing, Reject only), the review marks, and a proposal from
another thread listed only on the UI thread. `Perf/ChartProposalsBlockUiPerfSmokeTests` lays the
block out in the real Inspector in en-US, de-DE and ja-JP at 480 and 1100 px: no height when empty,
held and stale rows measured, inside the tab, Apply / Reject not overlapping, above the cards (it is
in the release's culture layout filter).
