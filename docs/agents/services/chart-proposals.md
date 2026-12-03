# Held chart proposals (`DotCharter.Services/Editing/Proposals/`, #1121)

An outside client (an AI app over MCP, epic #1107) never writes the chart. It sends a
**proposal**; the app checks it with its own rules and holds it, and only the charter
applies it (one undo step) or rejects it. This folder is that core. It knows nothing
about MCP: the server, the pipe, the settings and the review block come in later
sub-issues of #1107 and call into it.

Ported from the AI chart pass that was removed in #1106 (tag `pre-ai-chat-removal-2026-12`,
`DotCharter.Services/Ai/Chart/`): the echo check, the rule gate on a scratch copy, the
template-safe writer and the structure writer and gate.

## The chart kinds

| Kind | The client sends | Fixed, echo-checked | Writer |
|---|---|---|---|
| `Anchors` | anchors for `[Start, End)`; they replace the anchors there, the first one at `Start` | every note (position, string, fret) and every chord (position, frets) in the span, exactly | `ChartSoundProposalApplier`; free fingerings in the span follow the new anchors through `ChordFingeringFollower` |
| `Fingering` | fingers (one per string, −1 none) for listed chords | each chord's position and frets; the anchors (a fingering off the anchor's fret is E04 and rejects) | `ChartSoundProposalApplier` |
| `ChordNames` | a name per listed chord | each chord's position and frets | `ChartSoundProposalApplier` |
| `Structure` | add / rename / move / remove of sections and phrases | each touched marker by position AND name; positions on the beat grid (a section on a bar line); Rocksmith names (`RsSectionCatalog`, `RsPhraseName`) | `ChartStructureApplier`; an added or moved phrase brings its E06 anchor in the same step (#606) |

Chords are addressed by position, notes by (position, string), the arrangement by index
AND name (`ChartProposalRequest`), as the old pass's guards were.

## The tone kinds (#1144)

`ToneCreate`, `ToneEdit`, `ToneRename`, `ToneDelete` and `ToneSlots` carry a `ToneProposalRequest`. They go through the
same host: same cap, same strict shape check, same store, one `CompositeAction` per Apply.

- **`ToneProposalPlanner`** checks and builds. It runs when the proposal arrives (on the copy) and AGAIN at Apply on the
  live project, so a tone that was edited, came into use or got its key taken since turns the proposal stale
  (`StaleToneChanged`). The proposal keeps its project's id; another project is `StaleOtherProject`. Slots also compare
  the arrangement's slots with what they were (`HeldToneProposal.SlotsBefore`).
- **Revision**: edit, rename and delete quote `ToneRevisions.Of`, a 52-bit hash of key, name and body.
- **Edits are partial** (`ToneBodyEdit`): they write into the tone's own JSON, so unnamed fields keep their value and
  number text, the ones the app does not model included. Other gear in a slot replaces that whole slot at default knobs.
- **Checks** (`ToneGearPlan`): the app's `RsToneCatalogValidation` over only what the proposal names, so an old fault
  elsewhere in an imported tone does not block an edit. Its `RsToneFaultCodes` are the rejection codes (`unknown-gear`,
  `wrong-gear-type`, `unknown-knob`, `knob-out-of-range`, ...). A knob must belong to the gear in that slot. Nothing is clamped.
- **Rename** is `ToneKeyEdits.PlanRename`: every use follows. **Delete** refuses a tone in use and names the places
  (`ToneUses`, which also counts a use by display name; an edit may not change such a name).
- **Slots** (`ToneSlotsEdit`): only named slots change; the starting tone follows the base. A change that leaves a placed
  tone without one of the four slots is `too-many-tones`.

## Checks, in order (`ChartProposalHost.Propose`)

1. **Cap:** a source holds at most 25 proposals (`MaxHeldPerSource`); past that a new one is
   refused `too-many` and nothing is evicted. Re-counted under the lock when it is held.
2. **Strict shape** (`ChartProposalShape`): a field of another kind set, or one the kind needs
   missing, is `malformed`; more than 1,000 items is `too-large`. **Rejected, never repaired.**
3. **Arrangement and revision:** index + name + level must match (`unknown-arrangement`), and
   the request's `Revision` must equal `Arrangement.GetRevision()` (`stale-revision`): the
   client read the chart before it changed.
4. **Echo** (`ChartAnchorProposalValidator`, `ChartChordProposalValidator`,
   `ChartStructureProposalValidator`): `unknown-sound`, `sound-missing`, `duplicate`,
   `frets-changed`, the finger codes (L06 / L07), the anchor codes (L02, off the neck, not at
   the start), `name-invalid`, `unknown-marker`, `off-grid`, `section-name`, `phrase-name`,
   `conflict`, and `no-change` when nothing would change.
5. **Rules on a scratch copy:** `ChartProposalRuleGate` (anchors, fingering, names) runs the
   inspector's own anchor and finger rules (pinned list, `RulesFor`) before and after the plan
   is executed on a one-level clone; `ChartStructureGate` runs the quality report on a project
   clone, one change at a time. A proposal may not ADD a finding (`rules`); findings the chart
   already had are not its fault.

Codes are `ChartProposalRejectionCodes`; each rejection carries a plain English reason and,
when known, the position.

## Apply, stale, marks

- **Apply is the charter's** (`ChartProposalHost.Apply(id, project, history)`, UI thread):
  the plan is composed into ONE `CompositeAction` (`History_ChartProposal`, link policy
  `ShareFirstChanged` for sounds) and pushed with `IHistoryService.Do`, so Undo works like any
  other edit. There is no apply for a client.
- **Shared templates are never mutated:** a new fingering or name is resolved through
  `IFingeringGenerationService.FindIdenticalTemplate` or minted from a clone, and the chord
  (and a hand shape whose chords all moved the same way) is repointed.
- **Stale:** the guards are re-checked at Apply (the chords' signatures and template ids, the
  echoed notes, the anchors the plan saw; for structure, each touched marker). If the charter
  edited any of them, nothing is written and the proposal turns `Stale`; it can then only be
  rejected or withdrawn.
- **Out of date at once:** `OutOfDateReason(id, project)` reads the same preview without writing, so the review
  block (`ChartProposalsViewModel`) marks a held row when the history changes (one coalesced re-check,
  nothing while no proposal waits). The status stays Held, so an undo that restores the chart makes the row
  current again. A row's span is the chords' own positions; the plan keeps the anchor span for this check.
- **`Marks(id, project)`** reads the same composition without building it: the chords, hand
  shapes and anchors (or markers) Apply would change, for the review highlight.
- `Withdraw(source, id)` takes back only the sender's own held or stale proposal; `Reject(id)`
  is the charter's. Finished proposals are kept for the list, the last 50.

## Threading

The store is locked, so listing, withdrawing and rejecting are safe from any thread.
`Propose` reads the project it is given and writes nothing to it (the gates clone), so a
caller off the UI thread passes a copy taken on the UI thread, as the quality report does
(#690). `Apply` and `Marks` read the live chart: UI thread.

## The MCP server

`DotCharter.Mcp` (#1122) is the first caller: its proposal tools build `ChartProposalRequest`s from
grid positions and call `Propose` on a clone, off the UI thread. See [mcp.md](mcp.md).

## Reachability

`ChartProposalHost` is a DI singleton (`App.OnlineServices.cs`). The MCP server proposes into it
(#1124), and the Issues tab's review block, `ChartProposalsViewModel` (#1125), lists, applies and
rejects; see [mcp.md](mcp.md) § "The review block". `Apply` records one of three stale reasons,
public as `StaleChartChanged`, `StaleArrangementGone` and `StaleNoChange` so the block can say
each in the UI language.

Tests: `DotCharter.Tests/Services/Editing/Proposals/ChartProposalHostTests` (every kind
held → applied as one undo step → undone; each rejection code family; stale at apply; cap;
withdraw and reject), fixture `ChartProposalFixture`. The tone kinds are tested through the MCP client
(`DotCharter.Tests/Mcp/McpToneToolsTests`, fixture `ToneProposalFixture`) and against an open designer
(`DotCharter.Tests/Presentation/Dialogs/ToneDesignerViewModelTests.Proposals.cs`).
