# The MCP server for AI apps (`DotCharter.Mcp`)

An AI app the user picks (Claude Code, Claude Desktop, any MCP client) reads the chart open
in DotCharter and proposes edits. The app checks each proposal and holds it; only the charter
applies one. Epic #1107; this page covers the server and its tools (#1122), the pipe host and
the bridge exe (#1123), the Settings group with the app wiring (#1124) and the review block in
the Issues tab (#1125). The user page is [docs/guide/ai-apps.md](../../guide/ai-apps.md).

## Where it lives

- **`DotCharter.Mcp`** is the only project that references the MCP SDK
  (`ModelContextProtocol.Core`, no hosting package, no AspNetCore). Layering row:
  Core, Analysis (the audio reads' onset and pitch types), Localization, Services, Tone (`AssemblyLayeringTests`, which also pins that no
  other project declares a `ModelContextProtocol*` package).
- The held proposals themselves are `DotCharter.Services/Editing/Proposals/`
  ([chart-proposals.md](chart-proposals.md)); the server only translates.

| File | What it does |
|---|---|
| `DotCharterMcpServer.cs` | the tool list built from the tool groups, the server options (name, instructions, tools capability, list and call handlers), the 256 KB request cap and the 40 KB result cap (about 25K tokens, where AI apps cut an answer; #1392), the `cursor` field of every server-paged read and the `requestId` field of every change tool; `Create(ITransport)` makes a server for one client |
| `McpToolEntry.cs`, `ToolGroups/` | one served tool (`Read`, `Write`, `Entry`, `Raw`); one file per tool group, `McpToolGroups.All` (their order) and `McpToolContext` (what a group is built over); see [Tools](#tools) |
| `IMcpOpenChart.cs` | the open chart and the level the editor shows; read on the UI thread only |
| `McpChartScope.cs` | one call's arrangement (index AND name), level, revision, grid and range |
| `McpGrid.cs` | positions as ms plus the grid spelling `measure.beat` or `measure.beat+n/d` (both 1-based); reads the spelling back exactly |
| `McpJson.cs` | camelCase JSON, strict decode (an unknown field, a missing field, a wrong type or a null all refuse), input schemas from the argument records |
| `McpPaging.cs` | pages under 40 KB with `nextCursor`, the items getting what the envelope leaves (`Page`); a cursor remembers its page by content (start, count, a hash of the first item and of the page), so the next call finds that page again after an edit elsewhere moved it and goes on after it; an edit inside the page refuses the cursor (#1364) |
| `McpResultPager.cs` | the server's pager for every read with no cursor of its own (#1392): an answer over 40 KB, or a call with `cursor`, has its longest list cut into pages, with `paged` (the list's path and total) and `nextCursor` (the path plus a `McpPaging` cursor). Not `render_measures`: its answer is a few file paths for at most 8 measures and its images ride beside the text |
| `McpRequestIds.cs` | safe resends (#1392): a change call with `requestId` runs once per client; the same id answers the first result (waiting while it runs), other arguments under the same id are refused, a tool error frees the id; the last 512 ids per app run |
| `McpEnglishText.cs` | English strings for finding messages, whatever the UI language is |
| `Tools/McpChartReader.cs` | the read projections |
| `Tools/McpNoteReader.cs` | `get_notes`: every field, or with `compact` position, string, fret and only the set fields (#1364) |
| `Tools/McpCrossingsReader.cs` | `find_marker_crossings`: what a marker at each candidate position would cut, and the phrases it would leave empty (#1364) |
| `Tools/McpPlayabilityTool.cs` | `score_playability` (#1388): candidate plans read on the UI thread, scored off it by `Services/Editing/Proposals/ChartPlayabilityScorer` on a copy |
| `Tools/McpFindingsTool.cs` | `get_findings`: the quality report, built on a copy off the UI thread |
| `Tools/McpExportPreviewTool.cs` | `get_export_preview`: what a Rocksmith export would drop, change or refuse (`Services/Export/Preview/RocksmithExportPreview`), a dry run on a copy off the UI thread; takes `scratch` |
| `Tools/McpProposalTools.cs` | the proposal tools, `list_proposals` and `withdraw_proposal` |
| `Tools/McpProposalConflictTools.cs` | `get_proposal_conflicts` and `recheck_proposal` (#1487) |
| `Tools/McpProposalPictureTool.cs` | `get_proposal_pictures` (#1590): the touched measures of a held chart proposal, before and after, over `ProposalPictures` (nothing drawn until asked; cached per proposal and project revision) |
| `Tools/McpSelectionReader.cs`, `Tools/McpChangesTool.cs` | `get_selection` and `get_changes` (#1387), registered in `ToolGroups/McpReviewReadGroup.cs` |
| `Tools/McpScratchTools.cs` | the scratch tools and the `scratch` argument of the chart reads (#1386); the copy itself is `Services/Editing/Proposals/ChartScratch.cs` |
| `Tools/McpToolArgs.cs`, `Tools/McpToneArgs.cs` | every tool's argument record (its input schema) |
| `Tools/McpCompareTools.cs` | `compare_structure`, `compare_tones`, `compare_chord_names`: arrangement-level comparisons on the UI thread; `preview_sync` (#1178, read-only `ArrangementSoundSync.Preview`); `compare_arrangements` (#1381) in `McpCompareTools.Arrangements.cs` |
| `Tools/McpRangeReader.cs`, `Tools/McpMeasureView.cs` | `get_range` and `get_measure_view` (#1381); registered in `ToolGroups/McpRangeReadGroup.cs` |
| `Tools/McpAnalysisTools.cs` | `compare_fhp`, `diff_arrangements`, `arrangement_overview`: copy on the UI thread, work on the copy off it (`MeasureContentIndex`, `ChartDiffEngine`, `ChartDifficultyEstimator`, the quality report) |
| `Tools/McpSongFormTool.cs` | `get_song_form`: the chart's per-measure patterns on a copy, then off the UI thread the stem loudness (`Services/Audio/SongForm/StemLoudnessReader`, which keeps each decoded stem as 50 ms loudness frames per file version) and `SongFormReading` over the pure `Analysis/Form/SongFormAnalyzer`; `audio: true` adds the presence and onset facts (`LoudnessFrames.Onsets`) |
| `Tools/McpTabTool.cs` | `get_tab`: the imported Guitar Pro tab per measure through `Services/Parsing/GuitarPro/GpTabReading` (the File menu's own import, then the notes grouped by the score's bars); the file comes from `ChartProject.GpSourceFile` (saved on `dcGpSource` as `file`, set by `GpAddNewImport.Apply`) or `path`; the last tab read is kept per file version |
| `Tools/McpTabDiffTool.cs` | `diff_tab` (#1571): a GP track imported in memory (`GpImporter` + `GpAddNewImport.Apply` on a copy, bar n on measure n) diffed with `ChartDiffEngine` against an arrangement; rows get a category (missing, added, otherPitch, otherStringFret, otherRhythm, otherChord, techniques) |
| `Tools/McpArrangementSet.cs`, `Tools/McpAnalysisArgs.cs` | the analysis tools' picked arrangements (index AND name; none = all but vocals), envelope and paging on the project revision; their argument records |
| `Tools/McpLinkTools.cs` | `get_link_groups`, `find_link_suggestions` (`LinkSuggestionFinder` on a copy, off the UI thread) and `find_near_repeats` (`Core/Linking/NearRepeatFinder`, #1584); runs are spelled as the link steps take them |
| `Tools/McpRiffReader.cs` | `get_riffs`: the per-user riff library (`IPhraseCatalogService`, the Riff library panel's own), read with no chart open |
| `Tools/McpRenderTool.cs`, `IMcpChartImages.cs`, `ToolGroups/McpRangeReadGroup.cs` | `render_measures`: the range and hand shape checked on the UI thread, the pictures drawn there through `IMcpChartImages` (the UI's `Services/McpChartImages`), the PNGs written off it; `McpImageAnswer` adds them as MCP image content |
| `Tools/McpToneClipTool.cs` | `render_tone_clip`: tones read on the UI thread, rendered off it through `Services/Audio/Dsp/Tones/ToneClipRenderer` on the offline rig host |
| `Tools/McpGameToneTool.cs` | `measure_game_tone`: a tone played in the running game and measured, optionally against DotCharter's rig (`Services/Audio/Dsp/Tones/GameToneCheck`) |
| `Tools/McpToneMatchTool.cs` | `match_tone_to_recording`: the tone and the chart's notes read on the UI thread; off it the notes rendered through the tone (`ToneClipRenderer.RenderMono`, offline rig host), read by `StemAnalysis` like the stem, compared by `Analysis/Features/ToneSoundMatch` |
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
  It exits when the client closes stdin, or when the app says goodbye
  (`McpPipeName.GoodbyeMethod`, sent by `McpPipeHost.StopAsync` and `DisconnectAllAsync`: AI apps
  turned off, "Disconnect all"). A pipe closed WITHOUT a goodbye (`ReleaseAsync`, which the app's
  shutdown uses through `AiAppServerSetting.ReleaseForShutdown`, or a crash) is waited for (#1413):
  requests meanwhile get a JSON-RPC error saying DotCharter closed, and the bridge reconnects to the
  next DotCharter on the pipe.
- **Reconnect** (`BridgeSession`, #1413): the bridge passes every line through but notes the
  client's `initialize`, `notifications/initialized` and the result of the client's last
  `tools/list` (a SHA-256 of it). On reconnect it replays the initialize under its own id (so the
  new app knows the client's name), asks `tools/list` itself, swallows both answers and sends the
  client `notifications/tools/list_changed` when the new list differs from the one it saw.
  Requests in flight when the pipe dropped are answered with the same error. JSON is read with
  `Utf8JsonReader` / `JsonDocument` only, so the NativeAOT build stays free of trim warnings.
- **The exe during an update** (`BridgeExeRelease`): a running exe cannot be overwritten, so a
  bridge waiting in a split install (an `app` folder with `DotCharter.exe` above it) renames its
  exe to `DotCharter.McpBridge.exe.<pid>.old` and copies it back under its own name; the updater's
  robocopy then replaces the copy. The next bridge to start deletes the `.old` files whose bridge
  has exited. A dev build or a test folder is never touched.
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

In the classic Issues tab the block lists one row per proposal with its short step lines. In the new inspector (`Views/Editor/InspectorV3/InspectorV3IssuesView`) the proposals are a group of lines above the findings, named by the sending app (`Presentation/Screens/Editor/Inspector/ProposalAuthor.cs`; the raw client id muted when unknown); the picked line's detail (`InspectorV3ProposalDetailView`) stands where a finding's detail goes and reads its changes summed up by kind and measure (`ProposalSummary.cs` in the same folder), then "Show all N", Apply / Reject / Revert, then the reason box; a summary or change line goes to its measure (`ChartProposalsViewModel.JumpCommand`, `InspectorV3ProposalsUiPerfSmokeTests`). Each step line is one short line per step (`ChartOperationProposalText`): steps with a line of their own keep it, any other is read off its contract by `Services/Editing/Proposals/ChartStepPlaces.cs` (the step's name in words and the places it names, "split hand shape 34.1 at 34.2+1/2"). Applied proposals that can still be reverted stay in the block with **Revert** in Apply's place (disabled with the reason once their places were edited); Revert holds and applies the revert at once, one undo step. Each applied row also has **Dismiss**, and the heading has **Clear finished** (#1445); both only hide rows in the block (`ChartProposalsViewModel._dismissed`), the host and `list_proposals` keep the proposals. Applied rows that can no longer be reverted fold behind a footer line (`ShowEditedSince`), the heading folds the block (`IsExpanded`, opened again by a new proposal), and `IssuesInspectorView.MeasureOverride` caps the block at `ProposalsShare` of the tab so its rows scroll inside it and the cards keep the rest (`ChartProposalsBlockUiPerfSmokeTests.ManyAppliedProposals_*`).

- **`ChartProposalsViewModel`** (`DotCharter.UI/ViewModels/Editor/Inspector/`, a DI singleton,
  `InspectorViewModel.Proposals`) is the charter's side of `ChartProposalHost`, and the service that
  drives it in the app. It lists the held and stale proposals, oldest first, one `ChartProposalRow`
  each (client, kind, measures, change count, the stale reason in the UI language). The host raises
  `Changed` on the MCP thread, so the rows are rebuilt through `IUiDispatcher.Post`.
- **Chart-steps rows** (#1176): kind "chart steps", no measures, and under the summary the first three steps spelled
  out (`ChartOperationProposalText`, e.g. "Copy sections and phrases from Lead to Bass"); the tooltip numbers them all.
  A click moves nothing. Steps that work in one place (a range, a spot) stay current after an edit elsewhere and
  say `Proposals_Stale_ChartChanged` only once an edit lands in their measures; whole-project steps (grid, tempo,
  measures, silence, whole arrangements) say `Proposals_Stale_ProjectChanged` after any edit (#1363,
  `ChartOperationFootprint`).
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
- **Reason** (#1387): the `ProposalsReason` box under the heading holds an optional one-line reason
  (`ChartProposalsViewModel.Reason`); the next Reject or Revert sends it (`ChartProposalHost.Reject`, `ProposeRevert`)
  and empties the box. `list_proposals` returns it as `reason`.
- **Apply all** (#1363, `ApplyAllCommand`, button `ProposalsApplyAll` right of the heading, shown while two or more
  rows can be applied) calls `ChartProposalHost.ApplyAllAsync`: the held proposals oldest first, each its own undo
  step, stopping at the first that does not go in (it turns stale as with its own Apply; later ones keep waiting).
  The status line says how many went in and names the one it stopped at (`Proposals_Status_AppliedAll*`). Like
  Apply, it is the charter's button: no MCP tool applies anything.
- **Status note**: a proposal that arrives sets `ProjectState.MainDisplayMessage`
  (`Proposals_Status_Arrived`: "Claude Code proposed fingering for m. 12–20").
- **View**: `Views/Editor/Inspector/ChartProposalsView.axaml`, docked full width above the Issues
  cards in `IssuesInspectorView`. Its frame is hidden while nothing waits, so an empty block has
  no height and the cards keep the tab. Buttons are the cards' own `ColumnFlowButton` (Apply adds
  `ColumnFlowPrimary`), so they keep their neighbours' size.
- The span is measures: a sound plan's end is exclusive (`ChartSoundPlan.Contains`), a structure
  span ends on its last marker.

## Tools

Tools only, no resources or prompts. Read tools carry `readOnlyHint`. The server declares
`tools.listChanged` (#1413): `DotCharterMcpServer.SetAddOnTools` / `RemoveAddOnTools` serve an
add-on's `McpAddOnTool`s after the app's own (a name the app already serves is refused), and each
connected client whose last `tools/list` differs from the new list gets
`notifications/tools/list_changed`. A call to a tool or step the served list does not have, or with
arguments the strict decode refuses (an older argument shape), ends with `McpJson.ReloadHint`: reload
the tool list and try again. No add-on serves tools yet; the hook and its tests are in place. Every result is JSON text
with `projectId` and the arrangement's `revision`; with no chart open every tool but `list_operations`, `describe_op` and
`withdraw_proposal` (and `ping`, which answers `projectOpen: false`) answers a tool error. Tools never take file paths.

Project and arrangement revisions are plain numbers from one counter for the whole app run
(`ChartRevisionClock`, #1409): it starts at the launch time in milliseconds times 1000 and every new project,
arrangement and committed edit takes the next number. So a revision is never given to different content, not by
another project, a reopened copy or a later run (unless one run used more than 1000 numbers for every millisecond it
lasted, or the clock was set back). They stay under 2^53, so a JSON reader that keeps numbers as doubles quotes them
back exactly, and nothing saves them. A quoted revision below this run's first one (`propose_*`, `propose_steps`,
`separate_stems`, `get_changes`) is refused with `revision N is from before DotCharter restarted`, the way
`proposalRun` marks proposal ids of an old run (`McpChartScope.EarlierRunReason`). Tone revisions are read off the
tone's contents (`ToneRevisions`) and are not affected.

Each tool group registers its tools in its own file, `DotCharter.Mcp/ToolGroups/Mcp<Group>Group.cs`, built over an
`McpToolContext` (the chart, live or a scratch's copy, and the shared proposal, tempo, scratch and findings tools);
`McpToolGroups.All` lists the groups in tool-list order. Each group's pins live in its own file,
`DotCharter.Tests/Mcp/ToolGroups/<group>.txt` (`McpToolPins`): the tools in order, read or change, whether a call needs
an open chart, the tool's own byte budget for its share of the tool list (`McpDescribeOpToolsTests` checks each tool
against its row; the group's cap is the sum), and a minimal call. A tool that grows raises only its own row's number,
rounded up to the next 64 bytes (never more), so two PRs on different tools of one group do not conflict.
So a new tool touches its group's file, its group's pin file and its group's section below, and two new tools in
different groups merge without a conflict (`tools/agent/Test-McpGroupMerge.ps1` checks that with `git merge-tree`).
A new group adds a file, a row in `McpToolGroups.All`, a pin file and a section here.

### `session`: whether the app is alive and idle

`DotCharter.Mcp/ToolGroups/McpSessionGroup.cs`, pinned in `DotCharter.Tests/Mcp/ToolGroups/session.txt`.

| Tool | Notes |
|---|---|
| `ping` | answered at once, even while the app is busy: `alive`, `uiResponding` (the UI thread answered within `PingWait`, 2 s), `state` (`idle`; `busy`: a status-bar task such as a long command or a save, or the UI thread did not answer; `dialog`: a dialog is open), `projectOpen`, `projectRevision`, `proposalRun` and `chartingRulesOff` (#1428: the `get_charting_rules` ids that are switched off, read from the app settings without the UI thread, so a busy app answers it too). The state comes from `IMcpOpenChart.State`, which the app fills from its dialogs and status bar (`DotCharter.UI/Services/McpAppStateSource.cs`) |
| `wait_idle` | waits until the project revision has not moved and the app state was `idle` for `quietMs` (default 1000, 200 to 10000), at most `timeoutMs` (default 15000, at most 60000); answers `idle` (false when the bound was reached), `waitedMs`, `projectRevision` and `state`. Polls every 100 ms through the same revision and `IMcpOpenChart.State` that `ping` reads; not under the read timeout. `Tools/McpWaitIdleTool.cs` |

### `chart-reads`: the project, beat grid, structure, markers, sounds, templates, anchors, hand shapes

`DotCharter.Mcp/ToolGroups/McpChartReadGroup.cs`, pinned in `DotCharter.Tests/Mcp/ToolGroups/chart-reads.txt`.

| Tool | Notes |
|---|---|
| `get_project` | title, artist, length, measures, `projectRevision` (what `propose_steps` quotes), `audioLengthMs`, `leadingSilenceMs` (silence already added at the start), `firstMeasureMs`, `firstNoteMs` (any arrangement and level), `beatMapLocked`, arrangements (index, name, type, strings, tuning, capo, revision, levels, shown level, note and chord counts) |
| `get_beats` | per measure: start ms, time signature, tempo, beat times, each beat's tempo (`beatBpm`) and the anchor beats (1-based, `anchors`); the beat steps name a beat by `measure` and `beat` as listed here |
| `get_structure` | sections and phrases with start, end and iteration |
| `get_events` | markers in a range (measures or ms): position, section, phrase and the event codes each carries (`RsEventCatalog`: B0, B1, e0, e1, e2, E3, D3, E13); at most 500 a page |
| `get_sounds` | notes and chords in a range (measures or ms), at most 500 a page |
| `get_notes` | the same range with every field of every note and chord note (sustain end as a grid position, all techniques, slide targets, bend points, finger, pick direction), for a `notes` step. `compact: true` gives rows `{at, s, f}` (a chord `{at, c, n: [[string, fret], ...]}`) and, under `t` (a chord note: a third pair item), only the fields that are set, by their full names; `techniques: false` drops `t` as well |
| `get_chord_templates` | id, frets, fingers, name, display name, arpeggio, use count (chords AND hand shapes on every level), and `handShapes`: the starts of the hand shapes holding it. With a range (measures or ms) and `level`, only the templates a chord or hand shape there uses |
| `get_anchors`, `get_hand_shapes` | FHP anchors; hand-shape spans with the chord template each holds (id, frets, fingers, name, arpeggio flag) |

### `range-reads`: one measure range in one call, as data, text or pictures

`DotCharter.Mcp/ToolGroups/McpRangeReadGroup.cs`, pinned in `DotCharter.Tests/Mcp/ToolGroups/range-reads.txt`.

| Tool | Notes |
|---|---|
| `get_range` | one measure range in one answer: `notes` (compact `get_notes` rows), `handShapes`, `anchors`, `chordTemplates` (those used there) and `findings`, each exactly the page the separate read gives for that range. A range that does not fit one answer (40 KB, or a part longer than one page) is refused: read fewer measures |
| `get_measure_view` | up to 4 measures as text, the way a charter reads them: time signature and start, the anchor in force (`(from before)` when set earlier) and the ones inside, each hand shape with its grip and fingers (lowest string first, `x` unplayed, `-` no finger), then the notes and chords in time order with their set fields |
| `render_measures` | read-only, changes no chart data (#1390, `McpRenderTool`): draws `fromMeasure` to `toMeasure` (at most 8, 360 px a measure, 420 px tall) of one arrangement on `level` (left out: the level the other read tools default to, `IMcpOpenChart.ShownLevel`; the answer says which) as the 2D timeline shows it, and with `handShape` (a start as `get_hand_shapes` spells it) the Inspector's fingering board for its grip (frets and finger numbers). PNGs go into `export/renders/` (a temp folder, `temporaryFolder` true, for a project with no file), replacing files of the same name; the answer lists each file's `kind`, `path`, `width`, `height` and `bytes`. `image: true` also sends both as MCP image content when they are 1 MB or less together. **How it draws (UI `Services/McpChartImages`):** the timeline is a DETACHED `ChartRenderer` over the editor's own view models (another arrangement through `OverrideArrangement`; any level other than the one the editor shows through `OffscreenLevel`), with the editor's waveform (`ProjectState.WaveformData` and `ShowWaveform`), rendered by `ChartRenderer.Offscreen.cs` through the real layer stack (no playhead or cursor) into ONE long-lived `HeadlessVulkanTimelineRenderer` (2880 x 420, `RenderCropped` cuts each picture out of it). That is the cheapest correct path: the timeline has no CPU drawing path (Vulkan only), and `RenderTargetBitmap` of a timeline draws nothing because it presents through the compositor. The fingering board is a detached `ColumnFlowFretboard` laid out by hand and drawn into a `RenderTargetBitmap`. Nothing is put into a window and the editor's view and zoom do not move. `McpChartImages` is a DI singleton (`IDisposable`, disposed with the app): the tool awaits `IMcpChartImages.PrepareAsync` before going to the UI thread, which makes the Vulkan device once on a pool thread, so no call makes it on the UI thread. Each draw logs its time (`render_measures: timeline W x H drawn in N ms`, category Mcp) |

### `review-reads`: what the charter has selected and what changed

`DotCharter.Mcp/ToolGroups/McpReviewReadGroup.cs`, pinned in `DotCharter.Tests/Mcp/ToolGroups/review-reads.txt`.

| Tool | Notes |
|---|---|
| `get_selection` | (#1387) the shown arrangement and level, the selected notes, chords, hand shapes, anchors, markers and tone changes (at most 100 of each, `more` past that), the span they cover, and `inspected`: the chord (grip, fingers, the hand shape over it), note or single hand shape the Inspector shows. `IMcpOpenChart.ShownArrangement` and `Selection` (the app's `ISelectionService`) |
| `get_changes` | (#1387) what changed after `sinceRevision`: a copy kept at that project revision (`ChartProposalHost.Revisions`, kept on every apply and every `get_project` of the live chart) diffed with a copy of the chart now off the UI thread by `ChartDiffEngine` (all levels; rows `change`, `kind`, `arrangement`, `level`, `at`, `fields`); chord templates by id (`fromFingers`/`toFingers`, so a fixed fingering is one row, not one per chord), project tones by key, arrangements by name; at most 300 rows a page. Rows are net per spot (#1428): a note removed from one string and a note added on another at the same time with the same pitch (`SoundingPitch.MidiFor`, each side's own tuning) are one `changed` row with `fromString`/`toString`, `fromFret`/`toFret`, `samePitch: true`, a `summary` ("moved from string 2 to string 1, same pitch") and `fields` starting `String`, then `Fret` and whatever else differs; any note row whose finger changed has `fromFinger`/`toFinger`. A revision not kept is a tool error naming the kept ones |

### `checks`: marker crossings, playability, findings, finding codes, charting rules

`DotCharter.Mcp/ToolGroups/McpCheckGroup.cs`, pinned in `DotCharter.Tests/Mcp/ToolGroups/checks.txt`.

| Tool | Notes |
|---|---|
| `find_marker_crossings` | for up to 100 candidate marker positions (grid spellings): the hand shapes, held notes and chord notes (sustained across it) and the arrangement's link placements that run across each one, and the phrases next to it that would start no note or chord (`emptyPhrases`) or would play with no FHP anchor of their own from their start to their first sound (`phrasesWithoutAnchor`, finding E06, `PhraseStartAnchors`) once markers stand at every candidate and existing phrase (`end` null = the song's end) |
| `score_playability` | read-only, proposes nothing (#1388): up to 8 candidates over `fromMeasure` to `toMeasure`, each anchors (`{at, fret, width}`, width 4 when left out, replacing the range's as `propose_anchors` would) and / or fingerings (`{templateId` or `templateFrets, fingers}`, every chord of that grip in the range), plus `current`, the chart as it is. `ChartPlayabilityScorer` checks each with the proposals' own validators (refused: `status: rejected` and the same rows; a plan the chart already has counts as the chart), writes it on a one-level copy as the rule gate does, and reads back: `shifts` and `fretsMoved` (anchor fret changes from the one in force at the start), `largestStretch` (frets the hand opens under one anchor, its width widened to every fretted sound it holds) and `overStretch` (frets past `HandModel.Reach` there, the FHP generator's own limit), `conflicts` (`GripPlayability` faults D114 to D117 per grip, the check the fingering generator never breaks) and `findings` (the gate's guarded rules in the range). `score` = fretsMoved + 2·shifts + 3·overStretch + 10·conflicts + 5·other findings; lower is easier. The FHP generator is a rule walk with no numeric cost, so the score counts what it avoids: a new anchor where the one in force reaches, and a hand wider than its limit. **Bass mode** (#1427; a bass arrangement, or `bass: true`; `bass: false` forces guitar; the reply's `mode` says which): `shifts` and `fretsMoved` come from `BassHandWalk` instead, the fretting hand over the notes: one finger per fret (four frets from the index, `AnchorWidening.ShownFinger`), a slap on the index, a pop out of reach under the ring finger, the same finger through a pitched slide (the hand lands with it, free), an FHP puts the hand on its fret (so a proposal's FHPs cost the shifts they cause, also when they miss the next sound); of every way through the range the walk takes the cheapest (2 per shift plus frets moved, a shortest path over at most four hand places per sound, ties to the lower fret) |
| `suggest_anchors` | read-only, proposes nothing (#1588), the dry run of the `suggestAnchors` step: over `fromMeasure` to `toMeasure` (a phrase's measures) the anchors there now (`current`) next to the smallest set that covers every sound (`suggested`, `{at, fret, width}`) and the guarded findings of the range before and after (`findings`). `AnchorSuggester` takes the FHP generator's walk (`FhpGenerationCommands.PlanRange`, which already folds repeats and bounces) and checks it with `ChartPlayabilityScorer`'s rule gate on a copy; a set that would add a finding the range does not have today is not suggested (`status: none`, `code`, `reason`). `status: suggested` comes with the `step` to send |
| `get_fingering_summary` | read-only (#1587): per phrase of the level (`level`, the shown one when left out), the hardest first, at most `limit` (default 20, 100 at most; `phrases` counts them all): `fretRange` (`low`, `high`), `widestStretch` (frets, `widestStretchAt`, `overStretch` past the generator's limit), `shifts` and `biggestShift` (frets, `biggestShiftAt`; the move into the phrase counts) and the `busiest` one or two measures (`at`, `shifts`, `fretsMoved`, `stretch`). `ChartFingeringSummary` uses `ChartPlayabilityScorer`'s own movement and stretch (the bass hand for a bass arrangement, as `score_playability`; `bass` picks); `score` = fretsMoved + 2·shifts + 3·overStretch orders the phrases |
| `get_level_counts` | read-only (#1593): per phrase, each level's `notes`, `chords` and `added` (sounds over the level below); `jump` marks an uneven step, `bigJump` (adds over half of the top level's sounds) or `addsNothing` (adds none, a higher level still does); phrases whose top level has under 4 sounds are never marked. `unevenOnly` lists only phrases with a marked step; `uneven` counts them. |
| `get_findings` | the quality report's findings, at most 200 a page, English messages; a timed finding has `at` (measure.beat, the nearest 1/192 of a beat) beside `ms`, and `fixFinding`, `ignoreFinding` and `unignoreFinding` take either. A finding between grid points is found again by its `at` because the lookup (`FindingLookup`) also matches the same 1/192 of a beat. `get_annotations` and `get_bookmarks` give `at` the same way. Each row's `fixes` (`available`, `fix`, `preview`, `alternative`, `alternativePreview`) is `IssueFixPreview.Of`, the Issues tab's button and tip text (#1365) |
| `get_finding_codes` | what every finding code means (`code`, `meaning`, `severity`, `rule`), read from the app's own `Validation_*` texts with placeholders as "…" (`Tools/McpFindingCodes.cs`); needs no open chart (#1361) |
| `get_charting_rules` | the charter's own charting rules (#1391): APP settings (`AppConfig.ChartingRules`, `Services/Infrastructure/Configuration/ChartingRulesConfig.cs`), never in a project file. Each checked rule's `id`, `on`, `rule` + `detail` (the Settings row's English text) and the `finding` code it raises (D118-D122, `Services/Editing/Validation/Rules/ChartingRulesRule.cs`), the effect rule's `limit`, `notes`, plain-text rules the AI follows, and `off`: the ids of the rules that are switched off (every rule starts off), with `offNote` saying the checker raises no finding and refuses no proposal for them (#1428; `ping` lists the same ids as `chartingRulesOff`) (`Tools/McpChartingRules.cs`); needs no open chart |

### `tone-reads`: tones, sound summaries and levels, the gear catalogue, tone slots and tone changes

`DotCharter.Mcp/ToolGroups/McpToneReadGroup.cs`, pinned in `DotCharter.Tests/Mcp/ToolGroups/tone-reads.txt`.

| Tool | Notes |
|---|---|
| `get_tones` | each project tone: key, name, revision, volume, descriptors, amp, use count; keys used with no tone behind them. With `project` (a `.dcproj`, `.rscp` or `.dcsong` path, relative to the project folder or full; #1366) the tones saved in that file instead, read off the UI thread through `DotCharterToneFiles` (the Tone designer's import) and never written: no revision or uses, the file's `project` path in the answer |
| `get_tone` | one tone in full: volume, descriptors, gear and knob values per slot, where it is used; with `project`, that tone from another file, without uses, to copy over with `propose_tone` |
| `get_tone_summary` | one tone's sound (#1603, `McpToneSoundTools` over `ToneSoundSummarizer`, on the offline rig `IOfflineRigHost`): `eqCurve` (third-octave points 40 Hz to 16 kHz, dB against the median; white noise through the chain minus its modulation and echo), `gainDb` (calibration phrase in and out), `drive` and `mainDrive` (each unit fed a 223 Hz test tone alone at the level it gets in the chain; it counts at 2 % harmonics or more), `modulation` and `echo` (read from the knobs: depth, mix, rate, time) |
| `get_tone_levels` | the song's tones on the calibration phrase (#1598, `ToneLevelPlan`, measured by `RenderedToneLoudnessMeter`): `lufs`, `peakDbfs`, `truePeakDbtp`, `levelLufs` (with the Volume, the game's model in `RsToneLoudnessPolicy`), `spreadDb`, the `changeDb` and `suggestedVolumeDb` that bring each tone to the median, `spreadAfterDb`, and `proposeToneEdit`: the `propose_tone_edit` arguments that apply it |
| `get_gear_catalog` | the shipped catalogue by type, keys or text: knob keys, units, ranges, defaults; the first page adds the slot rules, the volume range and the descriptors |
| `get_tone_export_preview` | each project tone (or `key`) as the game reads it, nothing written (#1599): per slot the `gameGear` it maps to or `unmapped` (the gate's fault code), `knobs` clipped (`gameValue`, `min`, `max`) or dropped, `volumeDb` and `gameVolumeDb`. `Services/Export/Preview/ToneExportPreview.cs` over the checks of `Ai/Generate/RsToneCatalogValidation` (`GearFault`, `KnobFault`, `VolumeFault`); the Tone designer's "In the game" section (`Presentation/Screens/Dialogs/ToneExportPreviewSection.cs`) shows the same list |
| `get_tone_slots` | an arrangement's `default` tone, its ticked `tones`, the slots export picks (`exported`: `base`, `slots` A to Z, `unslotted` past Z; `ToneSlotPlanner`) and its tone changes |
| `get_tone_changes` | an arrangement's tone changes in time order: `index` (what the tone-change steps name), `at`, `ms`, `tone`, `declared` (the arrangement declares it), `defined` (the project has the tone) |

### `project-reads`: song metadata, audio check spots, annotations, bookmarks, riffs, lyrics, the mixer

`DotCharter.Mcp/ToolGroups/McpProjectReadGroup.cs`, pinned in `DotCharter.Tests/Mcp/ToolGroups/project-reads.txt`.

| Tool | Notes |
|---|---|
| `get_song_metadata` | the metadata the Song metadata dialog edits (title, artist, album, year, preview start as text and ms, charter, genre, version, original-script names, sort names, DLC key), the show-light count and the audio length (#1260) |
| `get_audio_check_spots` | an arrangement's unchecked D110 audio check spots in time order: `index`, `at`, `ms`, `reason` (#1260) |
| `get_annotations` | the project's annotations in list order: `index` (what the annotation steps name), `ms`, `measure`, `kind`, `text`, `resolved` (#1292) |
| `get_bookmarks` | the project's bookmarks: `slot` (0 to 9), `ms`, `measure` (#1292) |
| `get_riffs` | the riff library, newest first: `riff` (the id the riff steps name), `name`, note, chord, hand-shape and anchor counts, `lengthBeats`, and the `source` arrangement (type, strings, tuning, capo); reads no chart (#1289) |
| `get_lyrics` | the vocal tracks (`vocalTrack`, `vocalTrackName`, colour, line and syllable counts) and one track's syllables in time order (the named one, or the first), paged: `line`, `at` / `end` as grid positions and ms, `text`, `wordPart`, `lineEnd`, pitch (null = spoken), auto-sync `review` marks (#1291) |
| `get_mixer` | what the inspector Mixer tab shows (#1294): `playStyle` (project state, `ChartProject.SynthPlayStyle`, guitar and bass rules) and `mixer` (app and session state, through `IMcpMixer`): the synth instrument per family with what the pickers offer and the song tone that overrides it, the sound routing with why a choice is unavailable, the EQ section and its six bands, the stem strips (`original` is the song's own mix). `mixer` is left out when the app has no mixer |

### `analysis`: across arrangements: overview, song form, tab, comparisons, diff, links, sync preview

`DotCharter.Mcp/ToolGroups/McpAnalysisGroup.cs`, pinned in `DotCharter.Tests/Mcp/ToolGroups/analysis.txt`.

| Tool | Notes |
|---|---|
| `arrangement_overview` | per arrangement: difficulty, levels, hardest-level notes and chords, played measures, measures repeated inside it, measures played the same as each compatible arrangement (`LinkCompatibility`) at the same place, linked measures and share, finding counts |
| `get_song_form` | to find a song's sections (#1368). Per measure (`fromMeasure` to `toMeasure`, all when left out): start ms, `pattern` (equal numbers play the same in every picked arrangement, 0 = nothing; the similarity matrix in short form) and `loudnessDb` per stem in the order of `stems`. `repeats`: runs that play again later (longest first, at most 40; a copy never overlaps its original). `boundaries`: suggested section starts where a stem's loudness jumps (two measures before against two after, 12 dB scores 1) or a repeat of 4+ measures starts or ends (0.5), the stronger of two neighbouring bar lines kept. Loudness only from stems the project declares that are on disk; with none, `noStems` says so, and `skippedStems` names declared stems that are missing or carry an offset. It never separates stems, never opens the `.dcstems` cache and writes nothing; each stem is decoded once per file version (size and write time), Opus included, since this is a loudness reading and not note detection. With `audio: true` (#1389) each row also has `vocals` and `guitar` (present when that stem, found by a name holding "vocal" or "guitar", is at least -40 dB in the measure; left out when the song has no such stem), `vocalsDb`, and `onsets` per stem: 50 ms frames at least -45 dB that rise 9 dB over the quieter of the two before, so hits closer than about 100 ms merge. A rough cue for where a part plays, not note detection |
| `get_tab` | the Guitar Pro tab the project was imported from, per chart measure (#1389; at most 32 a call, `nextFromMeasure` pages): `writtenBar`, `pass` on a repeat, `marker` (the bar's section or marker text), `tones` (the written sound switches: track, tone key as the import names it, beat in the bar; gpif only) and per track `notes` as `b<beat> s<string>f<fret>` with techniques, a chord as its notes joined by `+`; a note the tab gives a slide ends with `gpSlide:` and the tab's own `Slide` flag names (`shift`, `legato`, `outDown`, `outUp`, `inFromBelow`, `inFromAbove`, `pickScrapeDown`, `pickScrapeUp`; gpif only, kept by `GpNoteParser.SlideFlags` before the import turns them into slides). Each row also has the bar's `timeSignature`, its written `tempos` (`position` as a share of the bar, `beat`, `bpm`, `linear` = Guitar Pro's ramp flag) and its audio `sync` point (`frameOffset`, `audioMs` with the padding taken off, `modifiedTempo`, `originalTempo`); top-level `audio` gives the audio track's `framePadding` and `paddingMs`, its `embedded` path, `syncPoints`, and `matchesSongAudio` (the song audio is byte for byte the track, `GpTabAudio.MatchesTabAudio`; left out with `songAudio` saying why when the song audio is not on disk) (#1486). Bar n as played is listed on measure n, as the add-new import placed it (with the score's grid or onto a kept one), so a grid that starts later still lines up; `note` says when bar and measure counts differ. The file is the one the last add-new import recorded (`ChartProject.GpSourceFile`, resolved like any path out of a project file; tried beside the project when moved) or `path` (relative to the project folder or full); `unavailable` says why when there is none. Projects imported before #1389 record no file; the `attachTab` step records one (#1428). Read-only |
| `compare_arrangements` | one list in time order of where the picked arrangements differ: `section` and `phrase` rows as `compare_structure` gives them, `anchor` rows (fret and width or null per arrangement, hardest levels) and `tone` rows (the tones `compare_tones` gives), plus how many places of each kind agree |
| `compare_structure`, `compare_tones` | only the sections/phrases or tone changes where the picked arrangements disagree (one value or null per arrangement, in the order of `arrangements`), plus counts, base and slots, and how many places agree; at most 500 rows a page |
| `compare_chord_names` | chord shapes (frets) used under more than one name, within and across arrangements with the same strings, tuning and capo |
| `compare_fhp` | measures two compatible arrangements play the same on their hardest level (`MeasureContentOptions.SoundsOnly`) with a different FHP: where they first differ (`MeasureContentDifference`) |
| `diff_arrangements` | `ChartDiffEngine` between two arrangements' hardest levels: sounds, anchors, hand shapes, mutes, markers, tone changes (chord templates and phrase metadata left out), counts per measure, the header fields that differ |
| `diff_tab` | A Guitar Pro track (recorded tab or `path`, `track` id) against an arrangement's hardest level: missing, added, other pitch/string/fret/rhythm, techniques that did not carry over, counts per category |
| `get_link_groups` | each linked-measure group: `groupId`, letter (`group`), name, placements (arrangement index and name, `fromMeasure`, `toMeasure`, 1-based on the tools' grid); at most 200 a page |
| `find_link_suggestions` | the editor's link suggestions (`LinkSuggestionFinder.Find`, its own work limit) within and across compatible arrangements: name, measures, runs, `fromRepeats`, `join` (an existing group), `nearMatch` with `mismatch` (kind, measure, refusal, difference); counts of linkable and near matches; at most 200 a page |
| `find_near_repeats` | bars that play a riff except for one or two notes (#1584, `NearRepeatFinder` over the hardest level, the link comparison's sound tokens with onsets on a 1/48-beat grid and sustains left out): per group the arrangement, `riff` (the bars that play it exactly, at least two), `copies`, and `nearRepeats` (each odd bar with its `differences`: `at`, `plays`, `riffPlays` as string/fret, `-` for none); exact repeats are never listed; at most 200 groups a page |
| `preview_sync` | what a `copyEdits` step from `from` onto `to` would carry over, changing nothing (`ArrangementSoundSync.Preview`): shared and changed sounds, hand shapes, anchors, templates, by-pitch matching with what stays behind, `openStringsSkipped` (open-string sounds skipped because the capos differ, #1367), the rule pass's counts, and `projectRevision`; optional `features` (any of `techniques`, `fingerings`, `handShapes`, `anchors`; all when left out) and `fromMeasure` / `toMeasure` (1-based, both included; the whole song when left out) preview the same selection a `copyEdits` step takes, echoed back as `selection` (#1383, `CopyEditsCompatibility.OptionsOf`); measures outside the song are a tool error; a refused pair answers `compatible: false` with the code and reason (`CopyEditsCompatibility`). The same arrangement twice is a tool error |

### `tempo-reads`: the Tempo map menu's measurements and the audio itself

`DotCharter.Mcp/ToolGroups/McpTempoReadGroup.cs`, pinned in `DotCharter.Tests/Mcp/ToolGroups/tempo-reads.txt`.

| Tool | Notes |
|---|---|
| `get_beat_grid_alignment` | compares the chart's notes with its own beat grid only, never with the audio (its description says so and points at `get_audio_offsets`): the move Align beat grid to notes suggests (`offsetMs`, median ms off now and after, onsets heard), `suggested` false with too few notes; `alignBeatGrid` applies it |
| `estimate_bpm` | Estimate BPM over the song audio (or `fromMs` to `toMs`): `bpm`, `half`, `double`, `fromMs`, the beat it starts on; `applyBpmEstimate` applies the one picked |
| `get_audio_features` | read-only (`Tools/McpAudioFeaturesTool.cs`): one source over `fromMs` to `toMs` (at most 120 s, 30 s when `toMs` is left out). `source` is `song` (the transport's audio, `McpTempoSources.AudioPath`) or a stem the project declares that is on disk (`AudioFeatureStore.Resolve`: case-blind, `vocals` finds `vocal`; a stem with an offset or missing file is refused with the reason; a stem the song does not have is a tool error naming `separate_stems`; it never separates and never opens the `.dcstems` cache). The source is read once per file version off the UI thread (`Services/Audio/Features/AudioFeatureStore`, the last 6 kept) by the pure `Analysis/Features/AudioFeatureAnalyzer`: log spectral flux (1024-point FFT, 5 ms hop) over the whole spectrum and in `low` (<150 Hz), `mid` (150 Hz-2 kHz) and `high` (>5 kHz), each scaled so 1 is its 99th percentile; `onsets` are peaks largest within 30 ms, 0.1 over the median of the second around them and at least `minStrength` (0.12), timed by a parabola (clicks within ±10 ms, `AudioFeatureAnalyzerTests`); `curve: true` adds rows `[ms, all, low, mid, high]` every `curveHopMs` (5 to 1000, default 10; each the largest frame in its step), paged by the server's pager; `pitchAt` (up to 64 ms times) adds, over `pitchWindowMs` (default 100), the chroma (4096-point frames every 50 ms, index 0 = C), its strongest `pitchClass`, and the `note` / `midi` a five-harmonic sum picks (E1 to C7) with its `confidence`. Usable in a scratch (it reads the live project's audio) |
| `get_tempo_curve` | read-only (`Tools/McpTempoCurveTool.cs`): beat tracking of one source (as `get_audio_features`: song or a declared stem on disk, `fromMs` to `toMs` up to 120 s, `band`) that follows the tempo instead of averaging it, unlike `estimate_bpm`. `Analysis/Features/TempoCurveTracker` is a dynamic programme over the onset strength: each beat earns the strength under it less 0.1, each interval pays a weak prior around 120 BPM, and each change of interval from one beat to the next pays 200 times its squared log ratio (at most 12 % a beat), so a ramp comes through as a ramp and a stray onset does not move the tempo; each beat is then moved onto the strongest onset within 15 ms. Rows `ms`, `bpm` (from the two intervals around it), `confidence`, `downbeat`: a beat whose accent (low-band plus half the whole-spectrum strength) is 1.25 times the median of the 17 beats around it and no less than either neighbour, so odd and changing meters come through as `bars` (`fromMs`, `beats`) and `beatsPerBar` (the most common); with no accents, `downbeatNote` says so. `minBpm` to `maxBpm` (default 50 to 300). With `stepsFromMeasure` to `stepsToMeasure` (and `firstBeatMs`, default the first chart beat's time), `steps.list` holds the `moveBeat` steps (a moved beat becomes an anchor, so the next move leaves it; a beat already in place gets `setBeat` `anchor`) that put those measures' beats, in order, onto the tracked beats from the one nearest `firstBeatMs`, ready for `propose_steps`; measured on a 165 to 230 BPM ramp in 6/4 within ±15 ms (`McpTempoCurveToolTests`) |
| `get_recording_alignment` | Fit the tab's tempo to the recording (whole song, `fromMeasure`, or `fromMs` to `toMs`; `keepAnchors`): an `alignment` id and per section its measures, notes, confidence, `noMatch` (confidence under `RecordingAligner.LowConfidence`; then `meanShiftMs` is left out, never 0), mean shift and `suggested`; `matchedAgainst` names what the aligner listened to (the mix, or the instrument stems summed). Each section also gets an onset check (`McpTempoTools.OnsetCheckAsync`): its notes (every arrangement's hardest level, 2 s around it) matched against the song's onsets by `ChartAudioOffsets` within ±30 s, as `audioOffsetMs` (audio minus chart), `audioMatch` (`matched`, `ambiguous`, `noMatch`) and `audioConfidence`, so a drift of seconds shows where the aligner found nothing; `alignToRecording` applies it |
| `get_audio_offsets` | read-only (`Tools/McpAudioOffsetsTool.cs`): per measure (`fromMeasure` to `toMeasure`, all when left out) of one arrangement (level as `get_notes`), where its notes sit against a source's onsets (`source`, `band` as `get_audio_features`). Each measure's notes and the chart `contextMs` around them (default 4000) are matched by `Analysis/Features/ChartAudioOffsets` within ±`searchMs` (default 10000, at most 120000): every recording-minus-chart difference is a candidate, the 40 most voted (10 ms bins) are scored by F-measure (a chart onset with a recording onset within 30 ms, against the recording onsets under the shifted chart) and refined to the median difference of their pairs; the best needs 0.5 and must beat every shift 60 ms or more away by more than 15 %, or the row is `noMatch` (`ambiguous` with `candidatesMs` when a repeating pattern allows several); an ambiguous row takes the shift nearest the previous measure's when there is one (`followed`). Rows: `chartMs` (the first note, or the bar line), `onsetMs`, `offsetMs` (audio minus chart), `confidence`, `score`, `notes`, `matchedNotes`; `notes: true` adds `noteRows` (each note's nearest onset within 120 ms). `jumps` lists measures whose offset moves more than 30 ms from the last matched one: where drift starts. Measured: a grid 1.5 s early against a click track of its notes reads 1.5 s in every measure (`McpAudioOffsetsToolTests`) |
| `check_stem_notes` | read-only (`Tools/McpStemNoteCheckTool.cs`): one arrangement's struck notes (level as `get_notes`; measures or ms) against a stem on disk (`stem` required; the mix and Opus files are refused, `StemPitchTrackStore.Resolve`). Each note is read `delayMs` (40) after its attack: `ok`, `octave`, `pitch` or `silent`, the note heard and the note / octave up / octave down levels in dB under the window's strongest peak, and `pluckOffsetMs`, the stem's pluck within `pluckToleranceMs` (70) minus the note (null for none, counted as `noPluck`); `drift` is the median pluck offset per 40 s. A pluck beyond `offsetThresholdMs` (20) gives the row `timing` `note` (the note alone is off) or `bar` (its measure shares the offset, so the beat map is off there; `offBars`), from the pure `StemTiming.cs` (a measure counts when it has two plucks or more, its median is beyond the threshold and two thirds agree with it); `sections` gives each section's plucks, early, late and median offset. Only flagged rows (a pitch verdict, no pluck, or off timing) unless `all`. The stem's plucks with no chart note are `find_stem_gaps`'s job (the `onsets` option moved there). Built on the shared stem analysis every stem check reuses: `Services/Audio/Features/StemPitchTrackStore.cs` keeps one `Analysis/Features/StemAnalysis.cs` per stem file version and options (in `McpToolDeps.StemPitchTracks`): the pitch track (`StemPitchTrack.cs`, per frame each semitone's spectrum level and the peak), the plucks (`AudioFeatureAnalyzer` onsets at least `StemPlucks.DefaultMinStrength` 0.5, since a held low note's partials beat into onsets of about 0.3) and a decimated copy for YIN (`StemFinePitch.cs`). `StemNoteCheck.cs` names the lowest octave heard through its fundamental, or its 2nd and 3rd partials; a chord's other notes are no evidence |
| `probe_stem_pitch` | read-only (`Tools/McpStemProbeTool.cs`): one spot (`at` or `ms`) of a stem on disk. `candidates` (MIDI or names, at most 24; default the note heard, its neighbours and octaves) ranked by the sum of fundamental, 2nd and 3rd partial levels over `windowFromMs` to `windowToMs` (30 to 180) after the spot, in dB under the best; `measured` is the median YIN pitch over that window with `cents` off the nearest note; `slide` adds the pitch every 20 ms for 300 ms with `startsOn` and `settlesOn` (`Analysis/Features/StemPitchProbe.cs`) |
| `find_stem_gaps` | read-only (`Tools/McpStemGapTool.cs`): one arrangement and range as `check_stem_notes`. `extraPlucks`: plucks (strength >= `minStrength` 0.5) with no chart note within `toleranceMs` (70) that sound `minLengthMs` (100) and have a pitch; `re-pluck` with the `heldNote` and a `notes` step (set the held note's end, add the re-pluck) when a held chart note covers it, else `extra`. `missingPlucks`: chart notes with no pluck, `legato` (hammer-on, pull-off, tap, unlinked slide target), `same-pitch` (the note before has its pitch; a step deletes it and lengthens that note) or `unexplained`. Suggests only (`Analysis/Features/StemGapFinder.cs`) |
| `suggest_stem_sustains` | read-only (`Tools/McpStemSustainTool.cs`): one arrangement and range as `check_stem_notes`. Per struck note (links and slides skipped, `skippedFixed`), how long the stem rings it (`ringMs`, the pure `StemSustain.cs`): until its semitone's level falls `dropDb` (-20) under its strongest frame in the first 100 ms, or the next note on its string starts; the end is placed where the frame's Hann window covers that share of the note. A ring under `minSustainMs` (300) suggests no sustain; ends round to an eighth of a beat. Lists notes whose sustain differs by over `minDiffMs` (150) unless `all`, and `step`, one `notes` step of `set` edits (`endAt`) for them, for propose_steps; notes the stem does not play are counted as `unheard`. |
| `find_stem_mutes` | read-only (`Tools/McpStemMuteTool.cs`): one arrangement and range as `check_stem_notes`. Hints for muted notes from the pure `StemMuteFinder.cs`: hits (onsets >= `minStrength` 0.5) with no stable pitch, read with YIN 20, 55 and 90 ms after the hit (stable = two clear readings within half a semitone). `pitched-note` when a chart note other than a mute is within `toleranceMs` (70), `no-note` when none; hits at chart mutes are only counted (`alreadyMuted`). Hints only, no steps. A dead hit over a note still ringing reads that note's pitch and is missed. |
| `stem_technique_hints` | read-only (`Tools/McpStemTechniqueTool.cs`): one arrangement and range as `check_stem_notes`; `kinds` (default all; slap and pop only on a bass, asked for on a guitar part they are refused). From the pitch curve (`StemPitchTechniques.cs`, 40 ms YIN every 20 ms, chord notes skipped): between a note and the next on its string with no attack (rise under 3 dB), three or more readings between the two pitches are a `slide` (on the first note, `to` the second), at most one a `legato` hammer-on or pull-off (on the second); an attacked note that starts a semitone or more off and glides on is a slide `from-below`/`from-above`; a wobble of 3.5 to 9 Hz and 15 to 150 cents is `vibrato`, else a rise of 60 cents or more held three readings a `bend` (or `bend-release`). From the attack (`StemAttackTechniques.cs` over `StemAttacks.cs`, 2 ms level and slope blocks read with the shared analysis): `accent`/`ghost` when 6 dB louder or 10 dB softer than the median of up to 8 attacks either side in its phrase; `slap`/`pop` (pop on the two highest strings) when at least 700 Hz bright (RMS frequency of the first 30 ms) and 6 dB sharp (peak over 60 to 100 ms later). Each hint: evidence, confidence, `charted` and, when not charted, the `notes` edit (a slide also links and lasts to its target; a ghost note has no chart mark, a bend on a note without sustain no edit); `step` merges the edits per note for propose_steps. One tool rather than three: every kind reads the same notes, range and stem. |
| `check_stem_rhythm` | read-only (`Tools/McpStemRhythmTool.cs`): per section (`EventPoint.Section`; bars before the first are `(start)`), the arrangement's attacks (notes and chords struck, not tied ends or hammer-ons; `McpStemSpans.Attacks`) against the drum stem's kick and snare hits (`stem`, default `drums`; `StemDrumHits`: a low-band onset is a kick, a mid-band one a snare, the harder-rising band decides when both rise within 25 ms). `agreement` is the share of attacks and hits with a partner within `toleranceMs` (60); `worstBars` (under 0.8, at most 3) with `fitsBetter` when another section's bar fits that bar's attacks by 0.25 more; the section's own `fitsBetter` when another section, laid bar by bar, does. Pure logic in `StemRhythmCheck`. |
| `get_stem_sound` | read-only (`Tools/McpStemSoundTool.cs`): per section (or phrase with `by: phrase`) of a stem (default `guitar`): `drive` (0-1, from crest factor and spectral flatness per 20 ms frame), `brightnessHz` (median centroid), `modulation` (0-1, level or brightness wobble while notes ring), `echo` (0-1, share of free-ringing plucks followed by a quieter repeat) with `echoMs`, `levelDb`. `changes`: boundaries where drive moves 0.2, brightness half an octave or an effect 0.3, placed on the sharpest frame within 4 s. Pure logic in `StemSoundProfile`, read with the rest of `StemAnalysis`. |
| `match_tone_to_recording` | read-only (#1597, `Tools/McpToneMatchTool.cs`): plays the arrangement's notes (`fromMeasure` to `toMeasure`, default all, at most 360 s) through a project tone (`key`) on the plucked-string synth and the offline rig host, reads the result with the same `StemAnalysis` as the stem (default `guitar`, from the shared cache) and compares them per stretch with the pure `ToneSoundMatch`: `distance` (0-1: drive 0.3, brightness octaves 0.2, spectrum shape over five bands 0.2, modulation 0.15, echo 0.15) and `directions` from the tone towards the recording (`more`/`less` `gain` at 0.15 drive, `treble` at 0.35 octave, `bass`/`mids` at 6 dB of shape, `chorus`/`delay` at 0.3). Answers the whole stretch (`match`, with the `tone` and `recording` readings), each section or phrase (`spans`) and each measure (`measures`); a silent side is named instead. The synth's absolute drive reads higher than a soft 4-partial pluck, so compare tones with each other, not one tone's drive with a fixed number. Writes no file. |

### `proposals`: chart proposals and the step catalogue

`DotCharter.Mcp/ToolGroups/McpProposalGroup.cs`, pinned in `DotCharter.Tests/Mcp/ToolGroups/proposals.txt`.

| Tool | Notes |
|---|---|
| `list_proposals` | this client's proposals and their status (`status` lists only one: held, applied, rejected, stale or withdrawn); a held one the chart has moved away from also carries `outOfDate`, the reason its row shows (`ChartProposalHost.OutOfDateReason`); the charter's `reason` for a reject or revert (#1387) and, once applied, `appliedRevision` |
| `get_proposal_conflicts` | `id` of one of this client's held or stale `propose_steps` (or `scratch_to_proposal`) proposals (#1487): `conflicts`, the steps that no longer fit the chart (`step`, `op`, `reason`, `changed`: the parts that changed at its spot, such as `anchors`, `notes` or `beatGrid`, and `spans` in whole measures), and `stillFit`, the step numbers that do. Read off each step's own footprint, taken when the proposal was held (`HeldChartOperations.StepFootprints`, `ChartProposalConflicts`); a step on the whole project conflicts once the project changed |
| `get_proposal_pictures` | `id` of one of this client's held chart proposals; `image` (default true) sends the PNGs after the text, before then after for each stretch (at most 4 stretches of 4 measures, 240 px a measure, 260 px high; over 1 MB none are sent) | `touchedMeasures`, `pictures` (arrangement, level, fromMeasure, toMeasure, truncated, size) |
| `recheck_proposal` | `id` (and `dryRun`) of the same kind of proposal: proposes the steps that still fit as a new proposal, checked as `propose_steps` with `skipFailingSteps`, and withdraws the old one once the new one is held. Answers `replaces`, `withdrawn`, `leftOut` (the step numbers left out) and `proposal`, the usual propose answer |
| `list_operations` | every step `propose_steps` takes, made from the registry (`ChartOperationRegistry.Describe`: the step's name, the sentence and refusal codes of its `[ChartOperation]` attribute) beside the server's own field table (`McpStepCatalog`, which `propose_steps` checks fields against too), plus `commonRefusals`; so the list cannot drift from what the server accepts. Reads no chart, so it answers with no chart open |
| `describe_op` | one step by the name `propose_steps` takes (`name: "powerChord"`, #1385): the registry's sentence, the step's own `detail` (`Tools/McpStepDetails.cs`), the `notes` its family shares (`Tools/McpStepGuide.cs`), its fields, refusals and `commonRefusals`, and an `example` payload. The example is made from the field table and one sample value per field name (`Tools/McpStepExamples.cs`); where a step takes either of two fields it shows the first. `McpDescribeOpToolsTests` sends every registered step's example through `propose_steps`, so a new step without a detail, a sample or a readable example fails the gate. Reads no chart |
| `propose_anchors`, `propose_fingering`, `propose_chord_names`, `propose_structure` | answer `held` with an id, or `rejected` with one `{code, reason, at}` row per problem, all at once (`ChartProposalRejectionCodes`; at most 100, then a `more` row); a row about a chart finding adds `finding` and `meaning` (#1361) |
| `dryRun: true` (every `propose_*` tool and `separate_stems`) | the same checks, nothing held, no id, no revision moves: `checked` or `rejected` with the full list, plus `wouldChange` (per arrangement the hand shapes with template, frets and fingers, the anchors and the templates it would add or remove; `ChartChangePreview`, at most 300 items). For refused chart steps it shows what the steps that could run would change (#1361) |
| `propose_steps` | chart steps (#1176, `ChartOperationRegistry`), quoting `projectRevision` from `get_project`; each step names its arrangements as `{arrangement, arrangementName}`. Its tool description is short (#1385): a paragraph, the step names and a pointer to `describe_op`, so the tool list stays small (the `proposals` group's budget in its pin file, checked by `McpDescribeOpToolsTests`); what each step takes lives in `describe_op`. A step the server cannot read (a field missing, a field it does not take, a field no step has) is refused with its number and `expected shape: ` plus its example, and a planner `malformed` row carries `example` (the row's `Step`, set by `ChartOperationRegistry.PlanAll`). Steps: `copyStructure` (`from`, `to`, optional `emptyPhrasesNoguitar` and `restateAnchors`; #1369, `StructureCopyExtras`: a phrase of `to` with no note or chord on any level after the copy is named `noguitar`, COUNT and END stay; each phrase start of `to` that plays something on a level and has no anchor there gets a copy of the anchor in force, one undo step with the copy), `moveGrid` (`offsetMs` or `firstMeasureAtMs`), `addMeasures` (`count`, `atStart`), `setTempo` (`fromMeasure`, `toMeasure`, `bpm`), `addSilence` (`seconds`, `atStart`; first step only, padded on Apply), `copyEdits` (`from`, `to`; #1178, check it with `preview_sync` first), and the link steps (#1177): `createLink` (`runs`, optional `name`), `linkAll` (`arrangements`), `addLinkPlacement` / `unlink` (`group`, `groupId`, `runs`), `splitLinkGroup` (`group`, `groupId`), `renameLinkGroup` (`group`, `groupId`, `name`), `unlinkAll` (optional `arrangements`; #1369, `UnlinkAllStepPlanner`: every group whose placements are all in those arrangements is deleted, the others lose only the named placements; none named = every group in the project), `copyToNearRepeats` (`arrangement`, `fromMeasure`, optional `editedNotesOnly` and `link`; #1585, `NearRepeatCopy.Plan`, the charting view's "Copy bar to near repeats": that bar copied onto every bar `find_near_repeats` pairs it with, the whole bar or only the differing notes, then linked when asked; each changed bar is a line of the plan's `notes`; nothing nearly repeating it is `step-failed`), and the fix and generator steps (#1179): `fixChart` (`groups`: `errors`, `polish`, `both`; the server adds the app's settings and the audio length), `exportFix` (`arrangement`, `fix`: `autoFix`, `fillFhp`, `generateStructure`), `generateHandShapes`, `generateFhp` (`arrangement`), `generateLevels` (`arrangement`, `count` 2 to 20), `fixFinding` (`arrangement`, `code`, `ms`, optional `level` and `alternative`: one `get_findings` row's Fix through `IssueFixPlanner`, the code the Issues tab runs; the server adds its `ChartQualityReporter`), `fixAll` (`arrangement`, `code`, optional `fromMeasure` + `toMeasure`; #1365, `FixAllStepPlanner`: the report built once, each finding's `IssueFixPlanner.Default` run in time order before the next is planned, findings with no fix passed over, `step-failed` when none has one; with a range the footprint is that range), `generateFingerings` (`arrangement`; the server adds the app's chord naming style), `generateFhpRange` (`arrangement`, `level`, `fromMeasure`, `toMeasure`: Generate FHP for a selection over the sounds of those measures), `dlcBuilderFixes` (`arrangement`; the server adds the app's DLC Builder settings and the audio length), and the chord steps (#1181): `powerChord` (`arrangement`, `level`, `fromMeasure`, `toMeasure`, `big`), `mergeIntoChords`, `splitChords`, `mutedStrumsToChords` (`arrangement`, `level`, `fromMeasure`, `toMeasure`; `level` left out is the hardest, `ChartLevels.Hardest`), `removeDoubleStopNames` (no fields; the server adds the app's `KeepPowerChordNames`), and the grip and hand-shape steps (#1222): `pairFingering` (`arrangement`, `pair` powerChord or twoFretOctave, optional `fingering` indexRing or indexPinky; left out, what one press of the toggle sets), `chordFlag` (the chord span, `flag` split, onlyBox or passOtherNotes, optional `on`; left out, each chord flips as the toggle does), `ghostGems` (the chord span, optional `unghost`), `tappedHarmonic` (the chord span; the server adds the app's `TappedHarmonicFretOffset`), `generateArpeggio` (the chord span; the server adds the app's settings for the spacing pass), `acceptSuggestedArpeggios` (the chord span), and the chord content steps (#1258): `setChordFrets` (`arrangement`, `level`, `at`, `frets`: one entry per string, -1 = not played; reshapes the chord at `at`, promotes the single notes there into a chord, or makes one), `repeatPreviousChord` (`arrangement`, `level`, `at`), `addChordTemplate` (`arrangement`, `name`, `frets`, `fingers`, `arpeggio`; no `fingers` takes the editor's suggestion, a blank `name` the suggested one), `editChordTemplate` (`arrangement`, `templateId`, and any of `name`, `frets`, `fingers`, `arpeggio`: every chord on the template follows), and the chord template steps (#1283): `applyChordTemplate` (`arrangement`, `level`, `fromMeasure` and `toMeasure` or `at`, `templateId`, optional `onlyFromTemplateId`: the chords there and the hand shapes over them point at the template, as the template editor's shape pick does; frets that are not the chord's are `template-frets`), `mergeChordTemplate` (`arrangement`, `fromTemplateId`, `intoTemplateId`: the Chord shapes panel's Merge into, refused with `same-template`, `template-frets`, `template-arpeggio` or `template-unused`), `removeUnusedChordTemplates` (`arrangement`: the panel's Remove unused), `deleteChordTemplate` (`arrangement`, `templateId`; `template-in-use`), `splitChordTemplate` (`arrangement`, `level`, `templateId`, and `fromMeasure`/`toMeasure`, `at` or `positions`; `every-use`), `setChordTemplatePinned` (`arrangement`, `templateId`, `on`; `ghost-grip`), `applySuggestedChordName` (`arrangement`, `templateId`, optional `name`; `no-suggestion`, `not-offered`), `applyContainingShape` (`arrangement`, `level`, `fromMeasure`/`toMeasure` or `at`, `templateId`, `intoTemplateId`; `not-offered`) (#1288, ops 180 to 184); `at` is `measure.beat`, as the read tools spell positions, and the tone-change steps (#1254): `setToneChangeTone` (`arrangement`, `changes` or `positions`, `tone`, optional `declare`), `addToneChange` (`arrangement`, `at` or `ms`, `tone`, optional `declare`), `moveToneChange` (`arrangement`, one of `changes` or `positions`, `at` or `ms`), `removeToneChange` (`arrangement`, `changes` or `positions`), `replaceToneInArrangement` (`arrangement`, `fromTone`, `tone`; #1366, `ReplaceToneInArrangementStepPlanner`: the base and starting tone, slots A to D and the tone list through `ToneKeyEdits.Replace` as a rename does for one arrangement, a slot left naming the same tone as an earlier slot cleared (D24), every tone change on `fromTone` retargeted, and a change that would then switch to the tone already playing removed (D25); `fromTone` may be a key with no tone behind it, `tone` must be a project tone, `unknown-tone` when the arrangement does not use `fromTone`); a tone change is named by its `get_tone_changes` index or its position, the tone is a project tone key (else `unknown-tone`), one the arrangement does not use yet is ticked for it in the same step (`ArrangementToneTicks`; `declare` is still accepted and changes nothing), a place outside 0 to the audio length is `outside-song`, an add onto another change or a move that passes or lands on one is `conflict` (`ToneChangeDrag.IsLegal`, the Tone row drag's rule), and a change on a note (I30) or any other new finding is `rules`; the event steps (#1257, `EventStepContracts.cs` + `EventStepPlanners.cs`, the Event dialog's own `RsEventCatalog` codes and `EventMarkerEdit`'s remove-and-add replacement, `MutateEventPointsAction` for a move): `addEvent` / `editEvent` (`arrangement`, `at`, `events`; add keeps the marker's other codes, edit sets exactly these and keeps foreign codes, section and phrase), `moveEvent` (`arrangement`, `at`, `moveTo`; a section only onto a bar line, never onto a taken beat), `removeEvent` (`arrangement`, `at`, optional `events`; none named = all; a marker left empty goes), positions `measure.beat` on a whole beat of the beat map, an unknown code is `unknown-event`, and the beat and level steps (#1259): `moveBeat` (`measure`, `beat`, `toMs`; the beat drag, `TempoMapRecalculator` within `BeatDragBounds`, then the spacing pass with the app's settings), `setBeat` (`measure`, `beat`, any of `bpm`, `beatsInMeasure`, `noteDenominator`, `anchor`; the Beat dialog's `BeatPropertiesEdit`), `tempoRamp` (`start`, `end` as `measure.beat` on a beat, `bpm`; Tempo map > Tempo ramp, `TempoRampEdit`: one tempo per beat, linear over the music, the beats after `end` at `bpm`), `fermata` (`measure`, `beat`, `ms` or `factor`, optional `keepLaterBeats`; the Beat dialog's fermata hold, `FermataEdit`, #1489), `anchorMeasures` / `clearAnchors` (optional `fromMeasure`, `toMeasure`, left out the whole song; Tempo map > Anchor every measure / Remove all anchors, `BeatAnchorEdit`, #1519: only the anchor flags change), `insertBeat` / `removeBeat` (`measure`, `beat`; `TempoMapBeats.InsertBeat` / `RemoveBeat`, the Tempo map menu's own), `insertMeasures` (`measure`, `count`; Insert measures before that bar at its own signature and spacing), `removeMeasures` (`fromMeasure`, `toMeasure`; Remove beat on each of their beats), `squashLevels` (`arrangement`; Tools > Squash levels), `copyLevel` (`arrangement`, `fromLevel`, `toLevel`, 0-based), `refret` and `handShapesFromLetRing` (a run; Tools > Refret, Tools > Hand shapes from let ring), `doubleTime` and `halfTime` (`fromMeasure`, `toMeasure`; the editor's Double time / Half time), and the selection keys over a run (#1287, `NoteRangeStepContracts.cs` + `NoteRangeStepPlanners.cs`; each takes the editor's own highway command and keeps the action it hands a `CapturingHistory` as the plan): `shiftNotes` (a run, `shift`: fretUp, fretDown, fretUpOctave, fretDownOctave, stringUp, stringDown, stringUpSamePitch, stringDownSamePitch), `noteTechnique` (a run, `technique`: pickSlide, picking, pickingGroup, passOtherNotes, passOtherNotesGroup), `nudgeNotes` (a run, `ms`: whole milliseconds, 1 to 1000 either way; the notes, chords and hand shapes move as the 1 ms / 10 ms keys move them, `overlap` on a collision, `before-zero` at the first beat, and an on-grid sound nudged off the grid is refused by the rule gate, D41), `pasteRange` (a run, `at`, optional `mode` preserve, overwriteSameType or overwriteAll: Duplicate without a mode, the paste settings deciding what replaces; Paste special with one), `applyHandShapeTemplate`, `acceptSuggestedHandShapes` (a run), `nameChords` (a run or `at`, `name`: only those chords are named, on a shape of their own unless they are every use of theirs; the shape editor's "This chord" and "Selected" rungs; every use is `editChordTemplate`), and the phrase and section steps (#1289): `propagatePhrase` (`arrangement`, `level`, `at`: the phrase iteration that starts at `at` copied over every other iteration of that phrase, the Phrases panel's Propagate; no iteration there is `unknown-marker`, none other `no-change`), `stampSection` (`arrangement`, `at`, `section`, optional `phrase`: Stamp section with the marker named; a new marker or the one there replaced, its event codes kept), `renameSection` (`section`, `name`) and `deleteSection` (`section`): the Song tab's Sections list, over every arrangement; a section no marker has is `unknown-marker`, a name Rocksmith does not know `section-name`. The riff library steps (#1289, ops 92 to 95, `RiffStepContracts.cs` + `RiffStepPlanners.cs`; the server adds the app's `IPhraseCatalogService`): `captureRiff` (a run, `name`: the notes and chords of the run, with the hand shapes and the anchor `EditingClipboardCoordinator.PromoteRiffContent` pulls in, stored by `IPhraseCatalogService.Add`; `play-only`, `name-invalid`), `pasteRiff` (`arrangement`, `level`, `at`, and `riff` or `name`: the panel's Paste and paste by name, `PhrasePasteCompatibility` then the highway's drag-and-drop commit with nothing removed; `unknown-riff`, `riff-ambiguous` for a name two riffs share, `riff-does-not-fit` for a blocked fit), `renameRiff` (`riff`, `name`) and `deleteRiff` (`riff`). Capture, rename and delete change the library file on disk, not the chart; they are held and applied like any step, and undo takes them back (delete keeps the file's bytes and writes them back). While a plan is only tried (`ChartOperationRegistry.Plan`, `ChartOperationGate.Check`) `PlanTrial` is on and those steps write nothing. The tempo map tools (#1290, `TempoToolStepContracts.cs` + `TempoToolStepPlanners.cs`): `alignBeatGrid` (optional `offsetMs`; left out, the Align beat grid dialog's own suggestion, `BeatGridOffsetEstimator` rounded to 0.1 ms, `no-estimate` when it has none; then the `moveGrid` planner), `applyBpmEstimate` (`bpm` 30 to 400, optional `fromMs`; `TempoEstimateApplier.Plan` + `Settle` in a `MutateBeatsAction`, the Estimate BPM dialog's Apply), `alignToRecording` (`alignment` from `get_recording_alignment`, optional `sections`; left out, the ones the dialog ticks; `RecordingAlignmentService.PlanApply`, the dialog's Apply; `alignment-stale` once the grid moved), `lockBeatMap` (`locked`), `setDefaultStartSilence` (`seconds` 0 to 600; `DefaultStartSilence.Write`, the menu's write, undone by writing the old setting back; the server adds `IConfigurationService`). The three reads (`get_beat_grid_alignment`, `estimate_bpm`, `get_recording_alignment`, `McpTempoTools`) run the dialogs' services on the transport's current audio, the source the dialogs use (`McpTempoSources`, built in `App.OnlineServices.cs`); an alignment is held under an id (the last 8). `applyBpmEstimate` and `alignToRecording` move the notes with the grid and give the gate their time map (`ChartGridTimeMap`, #1306), so a finding the chart already had moves with its note; a run is `{arrangement, arrangementName, fromMeasure, toMeasure}` and becomes beats on the server (`McpGrid`). The structure, anchor and tone-list steps (#1362, ops 240 to 248, `StructureStepContracts.cs` + `StructureStepPlanners.cs`, `AnchorStepContracts.cs` + `AnchorStepPlanners.cs`, MCP side `McpStructureSteps.cs`) let one proposal do what used to take several (a hand-shape split, a phrase, its section and anchors at several spots, one undo step): `addPhrase`, `removePhrase`, `addSection`, `removeSection` (`arrangement`, `at`, `name`; `addPhrase` also optional `splitHandShapesAtMarkers`) are one `propose_structure` change each, checked by `ChartStructureProposalValidator.TryChange` and written by `ChartStructureApplier`, and an added phrase brings its anchors through `ChartStructureGate.WithAnchors` (`off-grid`, `phrase-name`, `section-name`, `conflict` when a marker of that kind is already there, `unknown-marker` for a remove whose name does not match); `setAnchor` (`arrangement`, optional `level`, `at`, `fret`, optional `width`: a new anchor, its width left out = the one in force before it or 4, as the anchor tool; or the anchor there changed), `moveAnchor` (`at`, `moveTo`), `removeAnchor` (`at`) and `setAnchorWidth` (`at`, `width`) edit one anchor with the editor's own `AddAnchorsAction` / `MutateAnchorsAction` / `RemoveAnchorsAction` and quote no note; fret and width go through `ChartAnchorProposalValidator.CheckFrets`, the `propose_anchors` check (`anchor-below-capo`, `anchor-range`); no anchor at `at`, or one already at `moveTo`, is `anchor-placement`; `setArrangementTones` (`arrangement`, `tones` and / or `default`) is `ToneProposalPlanner.Slots`, the `propose_arrangement_tones` edit. A field another step takes is refused (`ChartStepArg.Check` against `McpStepCatalog`). An unknown `op` is a strict-decode error; the answer is `held` (kind `steps`) or `rejected` `skipFailingSteps: true` (opt-in) holds the steps that run and answers `skipped`, one `{code, reason}` row per left-out step. |

### `tone-proposals`: tone proposals

`DotCharter.Mcp/ToolGroups/McpToneProposalGroup.cs`, pinned in `DotCharter.Tests/Mcp/ToolGroups/tone-proposals.txt`.

| Tool | Notes |
|---|---|
| `propose_tone`, `propose_tone_edit`, `propose_tone_rename`, `propose_tone_delete`, `propose_arrangement_tones` | the same answers; an edit sends only what changes, down to one knob. A new tone or an edit that would hold more than four pedals and racks is `too-many-effects` before Apply (D23, `ToneConventionRule.EffectCount`); an edit that adds none to a tone that already had too many goes through. A key the chart uses with no tone behind it is renamed with revision 0 (`ToneProposalPlanner.RenameUndefined`), so an old import's `Clean 1` becomes a valid key that `propose_tone` then defines; `propose_tone` on such a spaced key is `bad-tone-key` and names the rename (#1366). `get_tones` marks each tone `unused` and lists `usedIn` (arrangement, places, tone-change positions); `propose_tone_delete` with `removeUnused: true` (no key) deletes every unused tone in one undo step, re-decided on the live project at Apply (#1573). Guitar Pro imports make sound names valid keys (`GpToneChanges`, `RsToneAuthoring.SanitizeKey`) |

### `app-actions`: changes outside the chart: exports, Mixer settings, stem separation, tone clips

`DotCharter.Mcp/ToolGroups/McpAppActionGroup.cs`, pinned in `DotCharter.Tests/Mcp/ToolGroups/app-actions.txt`.

| Tool | Notes |
|---|---|
| `export_rocksmith` | not a proposal and not undoable (#1260): builds the open project's package with `SaveCompanionService.ExportAsync` (the companion's build, `IRocksmithProjectExporter`; the same `RocksmithPackageBuilder` the export dialog runs) into the project's own `export/` folder and returns `path` and the build's `warnings`. A tool error when no chart is open, the project has no file yet, the export has blocking errors (all of them, an empty arrangement too, as the dialog) or the package on disk was edited by the charter. Settings for codec, app id, volumes and the DLC Builder steps come from the app config, not from the dialog |
| `set_synth_instrument`, `set_sound_routing`, `set_eq`, `set_stem` | app and session state, so not proposals and not undoable (#1294), like `export_rocksmith`: they apply at once through `IMcpMixer`, which the app fills with `DotCharter.UI/ViewModels/Editor/Inspector/MixerMcpBridge` over the Mixer tab's own setters (`ChartSynthInstrumentViewModel`, `ChartSoundRoutingViewModel`, `EqModuleViewModel`, `StemTrackViewModel`), so the profile/config save, the engine push and the replay on an engine rebuild stay the tab's. The answer says so (`note`) and carries the mixer after the change. A tool error with the tab's reason for a choice it would refuse (no VST instrument, the plugin sandbox, one live input, a model or pickup the pickers do not offer, an EQ value outside `EqLimits`, an unknown stem), for an empty call, with no engine EQ yet, or with no mixer. Stem levels and mutes are saved with the project but, as the faders, mark it changed with no undo step |
| `export_dcsong` | not a proposal and not undoable (#1295): File > Export > DotCharter song through `IDcSongExporter` (probe, then write) over a copy taken on the UI thread, into `export/` only (`McpFilePaths.ExportFile`); `lossless` for FLAC, `stems` false leaves the separated stems out. A tool error when no chart is open, the project has no file yet, no audio, no ffmpeg, or the chart may only be played |
| `separate_stems` | a proposal (#1295): holds one `SeparateStemsStep`. The charter applies it in the app: `ProjectMediaCommands` runs Tools > Separate Stems (`StemSeparationViewModel.SeparateAsync`, saved after). Refused (`StemsRefusal`, checked when proposed and again on Apply) when there is no song audio, ANY archive file exists for the song's cache key (`StemCacheCoordinator.ArchiveFileFor`: current or legacy library name, stale or not, readable or not; stems are never regenerated, replaced or deleted over MCP, the charter redoes them from Tools > Separate Stems), the song already has stems or its `stems/` folder holds files |
| `export_guitar_pro`, `export_eof`, `export_sheet_pdf` | not proposals and not undoable (#1295, `McpFileExportTools`): File > Export's own writers (`GpExporter`, `EofExporter`, `SheetPdfExporter`) over a copy taken on the UI thread, written off it into the project's own `export/` folder only (`McpFilePaths.ExportFile`), replacing a file of the same name there; they return `path` (and for `.eof` what the format could not carry). A tool error when no chart is open, the project has no file yet, the chart has no beats or may only be played, or (Guitar Pro, sheet) a blocking Guitar Pro finding |
| `render_tone_clip` | not a proposal and changes no chart data (#1384, `McpToneClipTool`): renders a short clip through a project tone (`current`) and, with `proposal` (a held `propose_tone_edit` id) or `edit` (`volumeDb`, `gear` as `propose_tone_edit` takes them, nothing proposed), through the edited tone (`proposed`); the edited tone comes from `ToneEditPreview.After`, the planner's own check, so a refused edit is refused here too. Input: `di` (a DI recording, a path like the import steps take; `fromMs`) or, with none, `ToneClipSignal`'s stock riff (plucked strings made in code, no asset), and `source` / `sourceNote` say which. `seconds` 0.5 to 10 (4). `ToneClipRenderer` renders on `IOfflineRigHost` (`NullDeviceRigHost`, the loudness meter's device-less engine; never the live device or rig), drains first like the meter, and writes 16-bit stereo WAVs (`input`, `current`, `proposed`) into `export/tone-clips/` (a temp folder, `temporaryFolder` true, for a project with no file), replacing the last ones. Each clip has a `ToneClipSummary` (`rmsDb`, `peakDb`, magnitude-weighted `centroidHz`, five band levels) and `difference` is proposed minus current. The rig is the tone as converted (`RsToneConverter.ConvertFilled`), before playback's rendered-loudness levelling, and its trailing gain is a loudness estimate, so more amp gain reads clearly brighter but not always louder |
| `measure_game_tone` | not a proposal and changes no chart data (#1600, #1601, `McpGameToneTool`): sends a project tone to the running game the way the in-game preview does and plays the stock riff (`seconds`) or the chart's notes of a bar range through it, via `Services/Audio/Dsp/Tones/GameToneCheck` over `IGameToneRenderer` (`TonelabOfflineRenderer`: `tone apply-file`, the clip through the audio exchange offline, `tone restore`). `ConnectAsync` attaches to a game that is already running (`ProbeAsync`) and never launches one; a game that is starting or restarting after a failed tone load is waited for (`WaitUntilReadyAsync`, `GameToneCheck.RestartWait`) and the clip played once more; a live in-game preview is paused and put back (`TakeOverAudioAsync`); a tone the game did not confirm loaded is `tone-not-loaded` (#1863, #1864); only the part of the take after the game's quiet pre-switch path is measured (`GameToneSwitch`, `measuredFromSeconds` in the answer), and a take that never leaves it, or leaves under 1 s, is `tone-not-heard` / `tone-heard-too-late`. Every refusal (`GameRenderRefusals`) is a tool error with the code and the reason. The answer is `ToneSoundMeasures` (the `ToneClipSummary` numbers plus `ToneDriveMeter` drive: the share of the take that is not coherent with the clip that went in, so clean EQ and cabinets read 0 and clipping reads up to 1; the old crest/flatness drive read exactly 0.5 on real game audio); `saveClip` writes the recording to `export/tone-clips/`. `compareRig` renders the same clip through DotCharter's rig (`ToneClipRenderer.RenderSamples`), whole and with each pedal or rack left out, and `GameToneComparison` reports level, EQ curve (level taken out), centroid and drive differences (DotCharter minus the game) and `suspect`, the piece whose removal closes at least half the gap. Tests: `GameToneComparisonTests`, `GameToneCheckTests`, `McpGameToneToolTests` (clips made in code, a fake game), `ToneDriveMeterTests` and `GameToneSwitchTests` (three short pieces of real game takes) |
| `start_game_session` / `end_game_session` | not proposals, no chart needed (#1864, `McpGameSessionTool` over `IGameToneSession` = `Tone/Audio/Tonelab/TonelabGameSessionControl`): start probes for a running game and otherwise runs `ITonelabSession.LaunchAsync`, the Tone Designer's Start Rocksmith (launcher, mirror, build check), then waits up to `waitSeconds` (120, at most 300) while the game starts or restarts; a start that fails is a tool error with the designer's reason (the en resx strings via `McpEnglishText`). It starts the game only, never DotCharter. End runs `QuitAsync`: a game DotCharter started is quit, one the user started is let go. Tests: `McpGameSessionToolTests` |

### `take-back`: reverting or withdrawing a proposal

`DotCharter.Mcp/ToolGroups/McpTakeBackGroup.cs`, pinned in `DotCharter.Tests/Mcp/ToolGroups/take-back.txt`.

| Tool | Notes |
|---|---|
| `revert_proposal` | `id` of one of this client's applied proposals: holds a revert of it for the charter (`ChartProposalHost.ProposeRevert`), never applies it; refused with `not-revertable` for an unknown, unapplied or already reverted id, a proposal that kept no change (only chart steps with a footprint, the newest 10), or once its places were edited. `list_proposals` shows `reverts` and `revertedBy` |
| `withdraw_proposal` | takes back one of this client's held or stale proposals |

### `scratch`: scratch copies (see Scratch copies below)

`DotCharter.Mcp/ToolGroups/McpScratchGroup.cs`, pinned in `DotCharter.Tests/Mcp/ToolGroups/scratch.txt`.

| Tool | Notes |
|---|---|
| `open_scratch`, `apply_scratch_steps`, `undo_scratch_step`, `snapshot_scratch`, `restore_scratch`, `scratch_to_proposal`, `close_scratch` | a private copy of the chart to try steps on (#1386), below |

There is no apply tool. The client's name from its `initialize` message is the proposals' source.

Template ids within one proposal (#1369, `ChordTemplateRefs`): every step that names a chord template
(`IChordTemplateStep`: `editChordTemplate`, `applyChordTemplate`, `mergeChordTemplate`, `deleteChordTemplate`,
`splitChordTemplate`, `setChordTemplatePinned`, `applySuggestedChordName`, `applyContainingShape`) names it as it was
before the proposal's first step. `ChartOperationRegistry.PlanAll` notes the template behind each id first and swaps in
its current id before each step, so Remove unused or a merge that renumbers the list cannot move a later step onto
another shape; a template an earlier step removed is `unknown-template`. Each id field may be given as frets instead
(`templateFrets`, `onlyFromTemplateFrets`, `fromTemplateFrets`, `intoTemplateFrets`, spelled `x-2-4-4-x-x`, lowest
string first), looked up when the step runs: none is `unknown-template`, two or more `template-ambiguous`, a bad
spelling `malformed`; both an id and frets for one field is a strict-decode error (`McpTemplateRefs`).

`propose_structure` takes `splitHandShapesAtMarkers: true` (#1369): every added or moved phrase carries the app's
settings (`ChartStructureChange.SplitHandShapes`), and `PhraseStartHandShapeSplits.With` adds the editor's Split hand
shape (`HandShapeSplitter.ComputeSplits` + `PlanSplits`, committed through `HandShapeBarCommit`) at each new phrase start
on every level, in the gate's scratch check, the held proposal's apply and the `addPhrase` step alike. Without it a
hand shape held across a new phrase start is refused as finding D18.

## Charter operations

The design pass of epic #1175: every charter operation, and how an AI app reaches it. A row names the tools or
`propose_steps` steps that cover it, or starts with "Left out:" and why.
`DotCharter.Tests/Mcp/McpChordStepToolsTests` fails on a row that names neither a tool nor a step, and on a step that
is in no row. Add the row in the same change as a new tool or step.

| Operation | Over MCP |
|---|---|
| Read the song, arrangements, beats, structure, sounds, templates, anchors, hand shapes, what a marker would cut | `get_project`, `get_beats`, `get_structure`, `get_sounds`, `get_notes`, `get_chord_templates`, `get_anchors`, `get_hand_shapes`, `get_range` (all of a range at once), `get_measure_view` (a measure as text), `find_marker_crossings` |
| Issues tab, quality report | `get_findings` (each warning says whether the charter ignored it) |
| Ignore a warning, stop ignoring it (Issues tab) | `ignoreFinding`, `unignoreFinding` (#1292) |
| Annotations panel: add, edit text or kind, resolve, delete | `get_annotations`; `addAnnotation`, `editAnnotation`, `resolveAnnotation`, `deleteAnnotation` (#1292) |
| Edit > Bookmarks: set here, clear | `get_bookmarks`; `setBookmark`, `clearBookmark` (#1292) |
| Arrangement settings dialog: name, tuning, capo, cent offset, type, subtype | `get_project`; `setArrangementSettings` (#1292) |
| Project > New arrangement, Delete arrangement | `addArrangement`, `deleteArrangement` (#1292; the last arrangement is refused) |
| Arrangements > Convert tuning | `convertArrangementTuning` (#1586; a copy in the new tuning, its report in the step's notes) |
| Compare arrangements | `arrangement_overview`, `compare_arrangements` (structure, anchors and tones in one list), `compare_structure`, `compare_tones`, `compare_chord_names`, `compare_fhp`, `diff_arrangements`, `diff_tab` |
| Find the song's form (no screen; the charter listens) | `get_song_form`, then `propose_structure` or the section steps |
| Edit FHP anchors in a range | `propose_anchors` |
| Add, move, delete one FHP anchor; its fret and width (the anchor tool, the nudge keys) | `get_anchors`; `setAnchor`, `moveAnchor`, `removeAnchor`, `setAnchorWidth` (#1362; no note quoted) |
| Chord fingering (inspector, Fingering panel) | `propose_fingering` |
| Chord names (inspector) | `propose_chord_names` |
| Sections and phrases (add, rename, move, remove) | `propose_structure` |
| One phrase or section added or removed, an arrangement's tone list, inside a steps proposal | `addPhrase`, `removePhrase`, `addSection`, `removeSection`, `setStructure` (#1567: rows of at, name, phraseOnly, one step for a whole layout, optional replace), `setArrangementTones` (#1362) |
| Event dialog: event codes (ticks, crowd cues) on a marker: add, edit, move, remove; list a range | `get_events`, `addEvent`, `editEvent`, `moveEvent`, `removeEvent` |
| Tone Designer: new, edit, rename, delete a tone; the tones an arrangement uses and its default (#1274) | `propose_tone`, `propose_tone_edit`, `propose_tone_rename`, `propose_tone_delete`, `propose_arrangement_tones` |
| Copy structure to other arrangements | `copyStructure` |
| Copy edits to another arrangement | `preview_sync`, `copyEdits` |
| Tempo map: move the grid, Start M1 at | `moveGrid` |
| Tempo map: Add measures (start, end) | `addMeasures` |
| Tempo of a range of measures | `setTempo` |
| Tempo map: Add silence (start, end) | `addSilence` |
| Tempo map: Align beat grid to notes | `get_beat_grid_alignment`, `alignBeatGrid` |
| Tempo map: Estimate BPM (listen, then Apply the estimate, its half or double) | `estimate_bpm`, `applyBpmEstimate` |
| Tempo map: Fit the tab's tempo to the recording | `get_recording_alignment`, `alignToRecording` |
| Tempo map: Lock beat map | `lockBeatMap` |
| Tempo map: Start & end, Default start silence (an app setting) | `setDefaultStartSilence` |
| Link, Link all, add to a group, unlink, unlink all, split, rename | `find_link_suggestions`, `get_link_groups`, `createLink`, `linkAll`, `addLinkPlacement`, `unlink`, `splitLinkGroup`, `renameLinkGroup`, `unlinkAll` |
| Find near repeats, copy a bar to its near repeats | `find_near_repeats`, `copyToNearRepeats` |
| Tools: Fix chart (Auto-fix arrangements, then every fix the Issues tab offers except D110; Improve chart) | `fixChart` |
| An export finding's Fix | `exportFix` |
| Generate hand shapes (arrangement) | `generateHandShapes` |
| Generate FHP (arrangement) | `generateFhp` |
| Generate levels | `generateLevels` |
| Per-finding fixes of the Issues tab (E04 / I46 re-finger, widen or move the anchor; hand-shape gap and the other trims; snap to grid; tone change earlier; #1365: D53 / I42 shift back to the picked note, I20 near the shape's end: the shape ends on the anchor (split when a chord starts there), with the move onto the shape start as the alternative; other I20 and a D51 into a hand shape onto the shape start, I43 landing anchor keeps the sliding finger, #1417: D123 an FHP where a pitched slide lands keeping the sliding finger (SlideHandShift.Plan, the generator's own slide pass), #1426: D124 the FHP moved onto a finger run's lowest note, D125-D127 the idle FHP change removed, E06 hand position restated at the phrase start (the hand shape across it split there first), L15 the doubled chord removed, AnchorShiftFixes, HandShapeAnchorFixes and DuplicateChordFix behind IssueFixPlanner.Placement; get_findings lists each finding's fixes) | `get_findings`, `fixFinding`, `fixAll` |
| Generate fingerings (chord template panel) | `generateFingerings` |
| Generate FHP for a selection | `generateFhpRange` |
| Anchors for a range, the fewest the charting rules allow (no editor verb; #1588) | `suggestAnchors`, `suggest_anchors` |
| Apply DLC Builder fixes | `dlcBuilderFixes` |
| Tools: Generate, Add count-in and end markers (the structure generator) | `exportFix` (with fix generateStructure: the same StructureGenerationService.BuildAction) |
| Generate arpeggio from selection, accept suggested hand shapes as arpeggios | `generateArpeggio`, `acceptSuggestedArpeggios` (the editor's own plans, HandShapeFromSelectionGenerator.Plan and HandShapeSuggestionAcceptor.PlanHolding; the arpeggio commits through the highway's drag-and-drop command on a fixed target, HandShapeBarCommit) |
| Convert to power chord (small, big) | `powerChord` |
| Merge notes into chords | `mergeIntoChords` |
| Split chords into notes | `splitChords` |
| Muted strums to chord | `mutedStrumsToChords` (muted single notes and fully muted chords on another grip after a chord become muted copies of it, #1284) |
| Change the notes of a chord (frets per string); notes to a chord at one position | `setChordFrets` (reshape, promote notes, or make a chord; a whole range is `mergeIntoChords`; read it first with `get_sounds`) |
| Repeat previous chord | `repeatPreviousChord` |
| Chord back to notes | `splitChords` |
| Create or edit a chord template (name, frets, fingers, arpeggio) | `addChordTemplate`, `editChordTemplate` (read the templates first with `get_chord_templates`) |
| Pick an existing shape for chords (template editor dropdown); Chord shapes panel Merge into, Remove unused | `applyChordTemplate` (a range of measures or one position, optionally only the chords on one template), `mergeChordTemplate`, `removeUnusedChordTemplates` |
| Propagate a phrase (Phrases panel, Tools menu); Stamp section; rename or delete a section (Song tab's Sections) | `propagatePhrase`, `stampSection`, `renameSection`, `deleteSection`; the riff library: `get_riffs`, `captureRiff`, `pasteRiff` (by id or by name), `renameRiff`, `deleteRiff` |
| Chord shapes panel Delete, Split off selection, Pin grip; chord panel suggested name and containing shape (#1288) | `deleteChordTemplate`, `splitChordTemplate` (a range, one position or listed positions stand in for the selection), `setChordTemplatePinned`, `applySuggestedChordName`, `applyContainingShape` |
| Remove double-stop chord names | `removeDoubleStopNames` |
| Tools > Refret over a selection | `refret` (a run of measures on one level) |
| Issues tab I49 fix: slide-in mark to a real slide (#1548, #1551) | `slideInToSlide` (a run of measures on one level) |
| Double time, Half time | `doubleTime`, `halfTime` (a range of whole measures) |
| Tools > Hand shapes from let ring | `handShapesFromLetRing` (a run of measures on one level) |
| Fret up / down, an octave up / down, string up / down, string up / down at the same pitch | `shiftNotes` (a run of measures on one level) |
| Pick slide, Toggle bass picking (and group), Toggle pass other notes (and group) | `noteTechnique` |
| Nudge 1 ms / 10 ms earlier or later | `nudgeNotes` |
| Duplicate (key and context menu), Paste special | `pasteRange` (without a mode / with one) |
| Apply hand-shape template to chords, Accept suggested hand shapes | `applyHandShapeTemplate`, `acceptSuggestedHandShapes` |
| Finger thumb / none on a chord | `propose_fingering` (0 = thumb, -1 = none; none on a fretted string is `finger-missing`, L07) |
| Shape editor name with Apply to This chord / Selected | `nameChords` |
| Export > Generate show lights (the export dialog's fix) | `generateShowlights` (an empty set, or with overwrite to replace the set; `get_song_metadata` shows the count) |
| Editing one show light (the timeline's show-light lane) | `get_showlights`, `addShowlight`, `moveShowlight`, `removeShowlight` (by the index `get_showlights` prints) |
| The D110 "Checked" / "All checked" of the Issues tab | `get_audio_check_spots`, `setAudioCheckSpots` (the first spot or all of them; the rule gate does not count D110 moving to the next spot as a new finding) |
| Song metadata dialog: title, artist, album, year, preview start, charter, genre, version, original-script names | `get_song_metadata`, `setSongMetadata` (key signature stays with the dialog) |
| Lyrics: Insert vocal at playhead, drag, wheel resize, the inspector's text box, Mark reviewed, line-end and word-part boxes (W / E keys), Close gaps; a lyrics import's line replacement; Vocals > New / Delete vocal track and Vocal track settings | `get_lyrics`, `addLyric`, `moveLyric`, `resizeLyric`, `setLyricText`, `markLyricReviewed`, `setLyricPhraseEnd`, `setLyricWordPart`, `closeLyricGaps`, `setVocalPhrases`, `addVocalTrack`, `removeVocalTrack`, `setVocalTrackStyle` (a track is named by its index and name, a syllable by its start; #1291). Tap-sync is left out: it needs the song heard |
| Mixer tab, MIDI synth: Playing style card (hand shapes ring, hold over short gaps and how short, reset; per guitar or bass, which the arrangement picks) | `get_mixer`, `setSynthPlayStyle` (one undo step, the card's own action) |
| Mixer tab: synth instrument (model, pickup, coil split), Instrument routing (sound source, route instrument), EQ (on, preset, route, trim, bands), stem strips (level, mute, solo) | `get_mixer`, `set_synth_instrument`, `set_sound_routing`, `set_eq`, `set_stem` (tools, not steps: app and session state that applies at once) |
| Build the Rocksmith package into `export/` | `export_rocksmith` (a tool, not a step) |
| File > Import > Rocksmith XML (an arrangement, vocals or show lights) | `importRsXml` (path: an existing file, relative paths read from the project folder, no network paths; one undo step, as the import card's merge, #1295) |
| Song metadata dialog: DLC key, artist, title and album sort names, cover | `setPackageMetadata` (dlcKey, artistSort, titleSort, albumSort, cover: an image already inside the project folder, stored relative; nothing is copied or written) |
| File > Export > Guitar Pro, Editor on Fire, Sheet music PDF | `export_guitar_pro`, `export_eof`, `export_sheet_pdf` (tools into `export/`, not steps) |
| File > Import > Guitar Pro (add new) | `importGuitarPro` (path, optional tracks, optional replaceGrid, optional keepTab (on unless false: a copy of the file is stored with the project when the proposal is applied): the import's own add-new on a copy, one undo step; a track named like an arrangement the project has gets a number; #1295) |
| Record the tab a project came from (the add-new import does it; projects imported before #1389 have none) | `attachTab` (path: an existing Guitar Pro file; sets ChartProject.GpSourceFile, so get_tab needs no path; one undo step, changes no chart data; #1428) |
| File > Import > MIDI | `importMidi` (path, optional track, includeDrums, replaceGrid, arrangement for the tuning, name: the import's draft arrangement, one undo step) |
| File > Export > DotCharter song | `export_dcsong` (a tool into export/, not a step; the dialog's writer over a copy, optional lossless and stems) |
| File > Attach audio, File > Audio from YouTube | `attachAudio` (path named in the call), `attachYoutubeAudio` (url given in the call): each the only step of its proposal; nothing runs while it waits; on Apply the app runs its own command; not undoable. `attachYoutubeAudio` opens the normal Audio from YouTube dialog with the URL filled in (`YoutubeAudioLauncher.OpenAsync(url)`), so the charter still confirms the rights notice and starts the download; it downloads nothing by itself. YouTube is refused when the build leaves it out |
| Tools > Separate Stems | `separate_stems` (a tool that refuses when the song has any .dcstems archive, else holds a `separateStems` proposal; on Apply the menu's own verb runs, saved after; refused when the song has stems or its stems folder holds files, so nothing is overwritten) |
| File > Import > Editor on Fire | Left out: it creates a NEW project from the .eof (like New project), not an edit of the open chart, and cannot be undone |
| Tone changes: set the tone of one or more, add, move, remove | `get_tone_changes`, `setToneChangeTone`, `addToneChange`, `moveToneChange`, `removeToneChange` |
| Swap one tone for another in an arrangement: base, tone list and every tone change at once (#1366) | `replaceToneInArrangement` |
| Every step with its fields and refusals | `list_operations`; one step in full with an example: `describe_op` |
| Apply or reject a proposal | Left out: only the charter applies (the review block); a client can only `withdraw_proposal` |
| Chord flags (split, only box, pass other notes), ghost gems, tapped harmonic | `chordFlag`, `ghostGems`, `tappedHarmonic` |
| Toggle 1·3 / 1·4 fingering on power chords and two-fret octaves | `pairFingering` |
| Hand shapes: set a bar's start and end, split, merge, remove, a grip from held notes; list them with their templates | `get_hand_shapes`, `setHandShapeSpan`, `splitHandShape`, `mergeHandShapes`, `removeHandShape`, `arpeggioToGrip`, `generateGrip` |
| The D110 "Checked" / "All checked" of a spot the import guessed | Left out: a guessed spot is checked by listening, so neither Fix all nor `fixFinding` applies it |
| Squash levels | `squashLevels` |
| Copy one difficulty level onto another | `copyLevel` |
| Move one beat (beat drag), Beat dialog (tempo, time signature, anchor from a beat on) | `moveBeat`, `setBeat`, `get_beats` |
| Tempo map: Insert or remove a beat, insert measures; remove measures | `insertBeat`, `removeBeat`, `insertMeasures`, `removeMeasures` |
| Tempo map: Tempo ramp (accel. / rit. over a range of beats, one tempo per beat) | `tempoRamp` |
| Beat dialog: Fermata (hold one beat longer, keep later beats in place or not) | `fermata` |
| Tempo map: Anchor every measure, Remove all anchors (only the anchor flags change) | `anchorMeasures`, `clearAnchors` |
| Easier, Harder, Hardest (level buttons) | Left out: they only switch the level the editor shows, nothing changes; every read and step takes a `level` |
| Refret | Left out: not yet a step; a candidate for a later issue of #1175 |
| Align the grid to notes, lock the beat map | Left out: playhead and safety verbs; the beat steps cover the grid by beat and measure |
| Key signature, trim metadata spaces, missing tone definitions | Left out: not yet steps |
| Delete an arrangement or a vocal track, import tabs, MIDI or audio, stem separation, lyric sync | Left out: destructive, file-based or made from audio (the epic's rule) |
| Note entry and editing on the highway: add, delete, move in time, fret or string, sustain, techniques, slides with a target, bends with a preset curve or free points, the vibrato depth, a single note's pick direction, finger and pass other notes, a chord's strum, copy a range to another position, on any level (#1255, #1287) | `notes` (one step, a list of edits: add, delete (a template id or chord index takes one chord of several on a spot), move, set, copy; the editor's own note, chord and hand-shape actions with its spacing pass, so linked measures follow as for a highway edit), read with `get_notes` |

## Scratch copies (#1386)

An AI app can try steps on a private copy before it proposes anything. `open_scratch` copies the open project
(`ChartScratch`, a `retainIdentities: true` clone, like a dry run's) and answers its id. `apply_scratch_steps` takes the
`steps` of `propose_steps` (no revision; its schema stays small and the steps decode as `propose_steps` decodes them, examples included) and runs them on the copy with the same planners (`ChartOperationRegistry.PlanAll`),
all or none; a refused batch leaves the copy as it was and answers the usual `rejected` rows. New findings do not stop a
step there. Every chart read (the names are `Reads` in `Tools/McpScratchTools.cs`, `get_findings` among
them) takes an optional `scratch`: the server strips it and runs the same read tool built over `McpScratchChart` (the
scratch's project, and the audio length, audio file and project file of the project it was copied from: the live chart's
while that project is open, else as `open_scratch` saw them, `ChartScratchMedia`, #1487), so no
reader is duplicated (#1408: every read of the chart, `get_range`, `get_measure_view`, `score_playability`,
`get_song_form`, `render_measures`, `get_tab` and `compare_arrangements` included). The reads that take no `scratch` read
no chart, or only the live editor and its history (`get_selection`, `get_changes`, `estimate_bpm`,
`get_recording_alignment`, whose id only a live step can apply); `McpScratchReadsTests` fails a new read that is in
neither list. A scratch read's cursors, the server pager's and a tool's own, carry the scratch id
(`McpScratchTools.ChartCursor`), so a cursor pages only the chart it came from and is refused on any other.
`render_measures` on a scratch draws the scratch's beat grid (`IMcpChartImages.Timeline`'s `project`) and names its
files with the scratch id, so they never replace the live chart's. `scratch_to_proposal` turns the scratch into ONE normal `propose_steps` proposal against the live
chart, checked as usual (`dryRun` too); applied, it is one undo step. `close_scratch` drops it.

- **Steps, undo and restore points (#1414):** every step run on a scratch gets an id (`s1`, `s2`, ...; `stepIds` in
  the answer). The scratch keeps a copy of the project as it was opened (the base). `undo_scratch_step` drops the last
  step, or `step`: an id, and runs the kept steps again on a fresh copy of the base, each `apply_scratch_steps` call's
  steps together as they first ran; a step that then fails is dropped too and listed in `dropped` with its code and
  reason. `snapshot_scratch` keeps the copy and its steps under a name (at most `ChartScratch.MaxSnapshots`, 8, each a
  `retainIdentities: true` clone; the same name replaces), `restore_scratch` puts them back exactly and keeps the point.
- **How the net change becomes a proposal:** the scratch's kept steps, minus every group of steps that ends where it
  started (`ChartScratchNet`). The steps run one at a time on a copy of the base, and each step's measures
  (`ChartOperationFootprint` spans cut at the bar lines) are hashed just before it runs. After a step, the kept steps
  that share measures with it, directly or through each other, form a group; when every measure of the group hashes
  now as it did before the group's first step there, the group drops out. Steps in other measures may sit in between
  and stay, so a removal, an add elsewhere and a re-add propose only the add (`no-change` when nothing is left). A
  step in between that shares measures joins the group, so when it changed them nothing drops. Only steps with a
  footprint can drop out, and nothing cancels across a whole-project step. The shorter list is run on another copy of
  the base and diffed with the scratch (`ChartDiffEngine` on every arrangement, the beat grid, the places' hash); when
  anything differs, the full list is proposed. It is still proposed as steps re-planned on the live chart, not as a
  diff, because re-planning is what Apply does for every held proposal anyway and a diff would need a second writer
  for every kind of change.
- **When the live chart moved on:** the same footprint check a held proposal gets (#1363). The scratch's
  base copy tells what the proposed steps' spans held when it was copied, and the proposal is refused
  `stale-revision` when the live chart changed there (or at all, for steps that work on the whole project).
- **Limits:** at most `ChartScratchStore.MaxOpen` (4) open at once across clients, each client sees only its own,
  dropped after `IdleLimit` (30 min) without use, at most `ChartScratch.MaxSteps` (1000, #1487) steps, and at most `ChartScratch.MaxBytes` (192 MB, the
  `ChartProjectFootprint` estimate of the base, the copy and every restore point, so the open scratches stay bounded
  while #1326 is open): a step batch that goes over is undone and refused `too-many`, a restore point over it is
  refused. Audio commands are refused on a scratch, add silence only as its first step,
  and riff-library steps write nothing there (`PlanTrial`). Scratches live in memory only and end with the app run;
  nothing reaches the live project, its history or the disk. A closed or expired scratch is released: the store
  drops it, and its read tools sit in a `ConditionalWeakTable` keyed by it.
- **Threading:** scratch steps and scratch reads run on the UI thread, like the live reads, so a read never meets a
  half-changed copy. A large batch therefore costs UI time while it plans.

## Threading

Each tool call hops to the UI thread once (`IUiDispatcher.InvokeAsync`) and builds its bounded
projection there. A proposal is resolved there too: the revision is compared with the live
arrangement (`stale-revision`), the grid positions are parsed (`malformed`) and the project is
cloned. `ChartProposalHost.Propose` then checks the clone off the UI thread, one proposal at a
time (a semaphore). The clone has its own revision counter, so the request carries the clone's. A tone proposal has no arrangement:
it quotes the tone's `ToneRevisions.Of`, which is read off the tone's contents and so is the same in the clone.

**Reads time out (#1369).** A read-only tool waits at most `DotCharterMcpServer.ReadTimeout` (30 s) for the UI thread,
then answers a tool error saying the app is busy and nothing changed. The read itself is not cancelled; it finishes, or
not, on the UI thread, and the next call is served as usual. Before this a read behind a stuck UI thread held the client
for as long as the app stayed stuck (one `get_structure` waited 6 minutes). The read code has no wait of its own, so
that hang was the UI thread being held, not the read. Proposal tools are not timed: they hold nothing until checked.

**Proposal ids carry the app run.** Ids are `p<n>-<RunTag>`: `ChartProposalHost.RunTag` is four random characters new
for each app run, so after a restart an old id never names a new proposal, and `withdraw_proposal` says so.

## Tests

`DotCharter.Tests/Mcp/DotCharterMcpServerTests` runs a real `McpClient` against the server over
two `System.IO.Pipelines` pipes (`McpTestRig`): the pinned tool list (per group, from `McpToolPins`), each read tool on
`ChartProposalFixture`, paging and the stale cursor, the scratch tools (`McpScratchToolsTests`: three steps read back on a scratch and applied as one undo step, the footprint stale check, release after close; `McpScratchUndoTests`: undo of a middle step, remove + re-add proposing nothing, snapshot/restore; `McpScratchReadsTests`: every chart read on a scratch, cursors kept apart; the cap and idle expiry in `Services/Editing/Proposals/ChartScratchStoreTests`), the no-chart error for every tool, malformed
arguments, the request cap, held and rejected proposals, and the grid spelling. `McpToneToolsTests`
does the same for the tone tools (`McpToneClipToolTests` and, on the real offline engine, `McpToneClipNativeRenderTests` for `render_tone_clip`), `McpRenderMeasuresToolTests` for `render_measures` (the real pictures: `Perf/McpChartImagesUiPerfSmokeTests`, pixels with `DOTCHARTER_UI_SWEEP_DUMP=1` and `DOTCHARTER_GPU_TESTS=1`), `McpCompactReadToolsTests` for the compact `get_notes`, cursors across edits and `find_marker_crossings` (and `DotCharterMcpServerTests` covers `propose_steps`: held, stale project, a wrong
target, an unknown op): every kind held, applied, undone and redone, every refusal, and the stale cases.

**Editor parity.** `DotCharter.Tests/Mcp/McpEditorParityTests` reads every editor command from its own source:
the command palette ids (which mirror the shell menus), the keybinds the palette leaves out (`key.Name`) and the
timeline context menu (`ctx.Name` for a row that calls an action directly). Each must sit in exactly one list in
`McpEditorParityTests.Lists.cs`: `Mapped` (id to the step op as `list_operations` spells it, or a tool name, checked
against the real server), `Exceptions` (changes no chart: view, navigation, playback, selection, app files; one-line
reason) or `Gaps` (the MCP parity epic's sub-issue that adds it). When you add an editor command, map it to its MCP
step in the same change, or except it with a reason. `Gaps` only shrinks: when a step lands, move its commands to
`Mapped` and lower `GapCeiling`. Inspector and panel buttons have no registry and are not enumerated yet.

`DotCharter.Tests/Mcp/McpAnalysisToolsTests` runs the analysis tools on the fixture plus a Rhythm copy with known
differences and a Bass: each tool's rows, the overview's counts, a wrong pick, and that none of them changes the chart.

`DotCharter.Tests/Mcp/McpPipeBridgeTests` starts the REAL bridge exe (hidden, redirected stdio;
the test project references the bridge project so its exe lands beside the tests) against an
in-test `McpPipeHost` on a unique pipe: the live ACL read back (owner, current user only, network
deny), `initialize` + `tools/list` + `get_project` through the bridge with the name derived from a
data root, no host (JSON-RPC error, exit 2), a squatter whose ACL denies this user (exit 3), a
second host on the same name (`InUse`), and the host stopping (the bridge exits), restarting (a
new bridge connects) and disconnecting all clients. The app quitting with no goodbye leaves the
bridge waiting; a newer host with one more tool gets the replayed initialize and the client hears
`tools/list_changed`; in a copied split install the waiting bridge frees its exe so it can be
overwritten. Every wait is bounded (20 s). `McpToolListChangedTests` covers the server side:
`tools.listChanged`, add-on tools announced as they come and go, and the reload hint.

`DotCharter.Tests/Mcp/McpAppServerTests` drives `McpAppServer` on a real pipe: off means no pipe
exists, on opens it, a client shows by its name, off closes the pipe and the client, the log
lines; plus the bridge path and `McpOpenChart`. `Presentation/Settings/AiAppsSettingsViewModelTests`
covers the tab (off by default, round trip, Save on and off, in use, names, both snippets, search);
`Perf/SettingsConstructionUiPerfSmokeTests` lays the view out on fakes and on the real view model.

`McpReviewContextToolsTests` (#1387) covers `get_selection`, `get_changes` (a fixed fingering and a moved anchor) and the
reasons and applied revision in `list_proposals`.

`UI/ViewModels/Editor/ChartProposalsViewModelTests` covers the review block on the real host and
`ChartProposalFixture`: empty, a held row (texts, status note), Apply as one undo step and Undo,
Reject, the stale case (Apply writes nothing, Reject only), the review marks, and a proposal from
another thread listed only on the UI thread. `Perf/ChartProposalsBlockUiPerfSmokeTests` lays the
block out in the real Inspector in en-US, de-DE and ja-JP at 480 and 1100 px: no height when empty,
held and stale rows measured, inside the tab, Apply / Reject not overlapping, above the cards (it is
in the release's culture layout filter).
