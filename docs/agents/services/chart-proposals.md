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

## Chart steps: the operation registry (#1176)

`Operations` proposals carry an ordered list of `ChartOperationStep`s instead of one kind's fields (design: epic #1175).
Replaying menu commands was rejected (they read the selection, the playhead, dialogs and audio), and so was one
hand-written validator per kind.

- **Allow-list** (`ChartOperationRegistry`): one `IChartOperationStepPlanner` per step type, each wrapping one existing
  pure entry point and returning an `IChartAction` that has not run, its change count, or a rejection. A step type
  with no planner is `unknown-step`. `ChartOperationRegistry.Default` is the app's list; `ChartProposalHost.Operations`
  lets a test swap it. Stem separation, imports and anything that makes notes from audio stay off the list; notes the
  client names itself are edited through the `notes` step (#1255, below).
- **Targets are explicit**: every step names its arrangements as `ChartArrangementTarget` (index AND name; a mismatch
  is `unknown-arrangement`), and a measure range where the step has one. The proposal itself has arrangement −1, an
  empty name and level 0 (`ChartProposalShape`).
- **Planning** (`ChartOperationRegistry.Plan`): the steps plan in order, each on the result of the ones before (each
  runs as soon as it is planned, and all are undone before `Plan` returns), into ONE `CompositeAction`
  (`History_ChartProposal`). A step that cannot run rejects the whole proposal, its reason prefixed
  `step N (op):`; steps that change nothing at all are `no-change`.
- **Rules** (`ChartOperationGate`): the composite runs on a project clone with the quality report before and after,
  the same finding count `ChartStructureGate` uses (`ChartProposalFindings`). A result that adds a finding is `rules`.
  A step that moves the chart in time sets its plan's `MapMs` (#1306): a tempo change, the Beat dialog and a beat
  drag follow the grid at the same beat positions; insert/remove beat or measures also move later positions by the
  beats added or removed (`ChartGridTimeMap.Following` / `From`); silence at the start adds its length. The registry
  chains the steps' maps (`ChartOperationPlan.MapMs`) and the gate counts the findings the chart had before where that
  map puts them, so a finding that only moved with its note is not new; one the step really adds is still `rules`.
  Steps whose chart keeps its times (move grid, add measures, double/half time) set no map and compare by time as
  before. Every counted finding sits on the chart; the audio-placed D110 reminder is never counted. The sound and
  structure gates move nothing in time and keep strict time keys.
- **Revision**: the request's `Revision` is the PROJECT's `ChartProject.GetRevision()`, bumped by the history on every
  do, merged tick, undo and redo (`ChartEditRevisions`). `ChartProjectCloner.Clone` copies the stamp, so a scratch
  copy quotes the live state. `Propose` refuses a different one (`stale-revision`). After that, an edit only makes the
  proposal stale when it touched what the steps work on (#1363): `ChartOperationFootprint.Of` gives steps that work on
  one arrangement at a spot or over a range (every step with a `ChordStepSpan Span`, the anchor, event, phrase and
  section steps, `setChordFrets`, `removeHandShape`, `notes`) their spans, widened to whole measures, and a hash of what
  the chart held there (notes, chords, anchors, hand shapes, mutes on every level, events, tone changes, phrase
  iterations, the templates in use there, tuning and capo, and the whole beat grid). Any other step (grid, tempo,
  measures, silence, paste, whole arrangements, project settings, imports) gives no span footprint. Those whole-project
  kinds declare the project parts they read and write instead (#1551, `ChartProjectPartsFootprint.PartsOf`: tempo and
  grid steps the grid, every arrangement, show lights, vocals, annotations, bookmarks and link groups; show-light,
  song-detail, tone, section, audio-check, annotation and bookmark steps only theirs), each hashed when held, and the
  proposal is `StaleProjectChanged` only when one of those parts changed. A kind with no declared parts (unknown or
  unclear) keeps the strict check: `StaleProjectChanged` once the revision moved. With a footprint, `OutOfDateReason` says
  `StaleChartChanged` only when the hash differs, and `Apply` then also runs `ChartOperationGate.Check` again on the
  live project, refusing a step that no longer runs, a new finding or a different change count. An undo that restores
  the spans makes the proposal current again. Edits made outside the history (the Tone Designer's direct writes) do
  not move the revision yet; grid, link and tone steps that need them must bump it themselves.
  The part hashes are read once per project revision and shared by every held proposal (`ChartPartHashes`, owned by the
  host; an arrangement is re-scanned only after its own revision moved), so twenty held proposals cost one pass over the
  notes, not twenty. `ProposalStalenessCostTests` logs the time and asserts the read counts. Rejecting or withdrawing a
  proposal notes it in the history and calls `ChartProposalHost.ProjectChanged` (the app marks the project unsaved) without
  moving the revision.
- **Stacked proposals** (#1564): `ChartProposalRequest.BaseId` (MCP `base` on `propose_steps`, `propose_anchors`, `propose_fingering`, `propose_chord_names`, `propose_structure` and `propose_arrangement_tones`: every kind that quotes a project or arrangement revision) names a held chart proposal of the same source, of any of those kinds (cross-kind stacks work, e.g. anchors on structure). The project tone kinds (create, edit, rename, delete) quote a tone's own revision, not the chart's, so they take no base (`bad-base`) and cannot be one. The quoted revision is the LIVE one; the kind's check and its notes/chords quotes run on the clone with the base applied. `ChartProposalHost.BasisOf` clones the project and plans and runs the base (and the held ones it builds on, oldest first) on the clone, as Apply would; the gate, footprints and preview then run on that clone, so the revision still quotes the LIVE project. A base that is unknown, not held, another source's, adds silence or runs an audio command, or no longer plans is `bad-base`. Apply of a stacked proposal before its base is `BaseNotApplied` (nothing written, stays held; `WaitingForBase`, also `outOfDate` in `list_proposals` and `waitingFor` in `wait_proposal`). Rejecting, withdrawing or superseding the base, or the base turning stale at its own Apply, turns every held proposal stacked on it stale (`its base p1-xxxx was rejected`, nested ones `turned stale`; `StaleDependents`). Once the base is applied the stacked one compares its footprint (taken on the clone) with the live chart and applies as usual. Steps must plan the same on the clone as on the live chart afterwards, which is the determinism rule below (a planner runs its action and takes it back, as `CopyStructureStepPlanner` does). Pinned by `ChartProposalStackTests` and `ChartProposalStackKindsTests`.
- **Apply re-plans on the live project** and pushes the composite as one undo step. **Determinism**: a planner must
  plan the same on two equal projects (pinned by planning twice on two clones).
- **Marks**: none; a review click moves nothing (like a tone).

| Step (`Op`) | Wraps | Notes |
|---|---|---|
| `CopyStructureStep` (`copy-structure`) | `StructureMarkerMerge.MergeInto` (the "Copy structure to other arrangements" merge) | from one arrangement onto one other; counted by merging and putting the target back; its action puts the target's markers (same objects), phrase list, iteration phrase ids and phrase infos back on undo. A redo puts back what the first run wrote, with the same marker objects, so later steps of the proposal (planned on those markers) still find them (`CopyStructureLaterStepsTests`). Refused onto itself or from an arrangement with no structure (`step-failed`) |
| `SetStructureStep` (`set-structure`, #1567) | `StructureMarkerStepPlanner` (the add phrase and add section steps) | rows of at, name, phraseOnly; each row is the pair of add steps, planned in order on the chart the rows before leave and all taken back; the action holds those plans' own actions, so a redo writes the same markers; `replace` first removes the arrangement's own phrases and sections; MCP op `setStructure` |
| `CopyEditsStep` (`copy-edits`, #1178) | `ArrangementSoundSync.Apply` (the "Copy edits to another arrangement" sync, with its pitch and rule passes) + `LevelGenerationService.TryGenerate` for the target's easier levels, as `SyncArrangement` does | runs on a project clone; the action is the tempo steps' project snapshot (`TempoMapStepPlan.Snapshot`) wrapped as `CopyEditsAction` (`UnlinkOnDivergence`, the menu's policy). Refused with `arrangement-mismatch` (`CopyEditsCompatibility`: vocals or no level, no string tuned alike; a different capo is allowed, open strings are skipped and counted as `OpenStringsSkipped`, #1367), `no-change` when the target already agrees, `step-failed` onto itself or when the easier levels cannot be made again |

| `MoveBeatGridStep` (`move-grid`) | `BeatGridShift.Apply` (Shift+drag, "Start M1 at") | by `OffsetMs` or so measure 1 starts at `FirstMeasureAtMs` (exactly one); every note keeps its time. Refused, never cut short, when a beat would go before 0:00 (`BeatGridShift.LimitAtZero`) |
| `AddMeasuresStep` (`add-measures`) | `TempoMapBeats.PrependBeats` + `ChartProjectPositions.ShiftAll` / `TempoMapBeats.AppendMeasures` (Tempo map ▸ Add measures) | 1 to 1,000 whole measures; at the start only as many as `MeasuresThatFitBeforeFirstBeat` (more is `before-zero`). After measures added at the end, the MCP spells later steps' positions on the longer grid (`McpGrid.WithMeasuresAppended`), and the chart checks judge D12 at the audio's end (`ChartProposalRequest.AudioLengthMs`) |
| `SetMeasureTempoStep` (`set-tempo`) | the tempo map itself (no menu verb sets a range) | measures `From`..`To` (1-based, a bar line starts one) get the BPM and its spacing; the beats after keep their spacing; the chart follows the beats |
| `AddSilenceStep` (`add-silence`) | planned: `SilenceSpliceTimeline.ShiftForLeadingSilence`; applied: Tempo map ▸ Add silence itself (`IProjectSilencePadding`, `ProjectSilencePadder`) | above 0 and at most 600 s (the menu dialog's range, else `silence-range`); only as the FIRST step (else `step-failed`). See below |
| `GenerateShowlightsStep`, `SetAudioCheckSpotsStep`, `SetSongMetadataStep` (`generate-showlights`, `set-audio-check-spots`, `set-song-metadata`, #1260) | `SetShowlightsAction` over `RsDefaultShowlights.For` (the export fix's entry), `AudioCheckMarks.CheckFirst` / `CheckAll` (`SetAudioCheckSpotsAction`), `SetSongMetadataAction` (the dialog's Save; an artist sort that mirrored the artist follows it) | `MetadataStepPlanners.cs`, contracts in `MetadataStepContracts.cs`. Show lights refuse a project that has some (`conflict`), spots with none and a metadata change that changes nothing refuse `no-change`, a bad year (not four digits), preview start text or control character is `malformed`, a preview start after the audio's end `outside-song`. `ChartProposalFindings.Count` skips D110 (marking the first spot moves it to the next) |
| `AddLyricStep`, `MoveLyricStep`, `ResizeLyricStep`, `SetLyricTextStep`, `MarkLyricReviewedStep`, `SetLyricPhraseEndStep`, `SetLyricWordPartStep`, `CloseLyricGapsStep`, `AddVocalTrackStep`, `RemoveVocalTrackStep`, `SetVocalTrackStyleStep`, `SetVocalPhrasesStep` (#1291) | `VocalInsertion.Create`, `MoveLyricAction`, `ResizeLyricAction`, `Lyrics/LyricEdits` (`Rename`, `PhraseEnd`, `CloseGaps`, shared with the Lyrics inspector), `MarkLyricReviewedAction`, `LyricWordPartEdit`, `AddVocalTrackAction`, `RemoveVocalTrackAction`, `SetVocalTrackStyleAction` (shared with the Vocal track settings dialog), `SetVocalPhrasesAction` | a track is named by index and name (`VocalTrackTarget`), a syllable by its start; refusals `unknown-vocal-track`, `unknown-lyric`, `overlap`, `malformed`; a move keeps the length and may not pass a neighbour |
| `SetSynthPlayStyleStep` (`set-synth-play-style`, #1294) | `SetSynthPlayStyleAction` (the Mixer tab's Playing style card) on `ChartProject.SynthPlayStyle.For(bass)`, where the arrangement's family (`ArrangementInstrument.IsBassPart`) picks the guitar or bass rules | `SynthPlayStyleStepPlanner.cs` (contract and planner). Refuses `unknown-arrangement`, `malformed` (no rule, `reset` with a rule, a gap not in `ChartSynthPlayRules.GapDivisors`) and `no-change` |
| `ImportRsXmlStep`, `SetPackageMetadataStep` (`import-rs-xml`, `set-package-metadata`, #1295, `FileStepContracts.cs` + `FileStepPlanners.cs`) | `RsXmlImporter.Prepare` + `ImportRsXmlAction` (File ▸ Import ▸ Rocksmith XML's card); `SetSongMetadataAction` (the Song metadata dialog's Save) | the import reads a file the MCP server checked exists (unreadable or not RS XML is `malformed`; what it brings in still passes the rule gate); the DLC key is refused as the build refuses a typed key (`RocksmithDlcKey.IsInvalidTypedKey`), the cover must be a project-relative path (the server resolves and checks it inside the project folder) |
| `ImportGuitarProStep`, `ImportMidiStep` (`import-guitar-pro`, `import-midi`, #1295) | `GpImporter` + `GpAddNewImport` (File ▸ Import ▸ Guitar Pro, add new); `MidiFileParser` + `MidiToDraftConverter` + `MidiDraftImport` (File ▸ Import ▸ MIDI); both run on a copy, written back as one undo step (`ImportGuitarProAction`, `ImportMidiAction`, project snapshots) | a file the MCP server checked exists; unknown tracks and unreadable files are `malformed`, a MIDI file with no notes is `no-change`; an imported Guitar Pro track named like an arrangement the project has gets a number |
| `AttachTabStep` (`attach-tab`, #1428, `AttachTabStepPlanner.cs`) | `AttachTabAction`: sets `ChartProject.GpSourceFile` (the file the add-new import records), one undo step | a file the MCP server checked exists with a Guitar Pro extension (`GuitarProClipboardPaste.TabExtensions`), else `malformed`; the same file again is `no-change`; no chart data changes and the file is not read |
| `AttachAudioStep`, `AttachYoutubeAudioStep`, `SeparateStemsStep` (`IProjectMediaStep`, #1295) | planned as a check only (no chart change); on Apply `ChartProposalHost.ApplyAsync` runs the app's own command through `IProjectMediaCommands` (File ▸ Attach audio, File ▸ Audio from YouTube as its dialog with the URL filled in, Tools ▸ Separate Stems only when the song has no stem archive) and writes no undo step; `Apply` throws for them | the only step of its proposal (else `step-failed`); a file named in the call, an https URL given in the call; stems refused when any stem archive exists for the song, the song has stems or its stems folder holds files (checked when proposed and on Apply); a command that does not finish leaves the proposal held (`MediaFailed`) |
| `SetToneChangeToneStep`, `AddToneChangeStep`, `MoveToneChangeStep`, `RemoveToneChangesStep` (`set-tone-change-tone`, `add-tone-change`, `move-tone-change`, `remove-tone-change`, #1254) | `RetargetToneChangesAction`, `AddToneChangesAction`, `MoveToneChangeAction` + `ToneChangeDrag.IsLegal`, `RemoveToneChangesAction`; a tone the arrangement does not declare is declared through `ArrangementToneTicks` (ticks a tone the arrangement does not use yet, as Auto-fix does for D01) | `ToneChangeStepPlanners.cs`. Changes are named by index in time order (`ToneChangeStepPlan.Ordered`) or by position; refusals `unknown-tone-change`, `unknown-tone`, `tone-not-declared` (no `declare`), `too-many-tones` (no free slot), `outside-song`, `conflict`; the gate's finding check covers the editor's tone rules (I30 on a note, D20 to D25) |

**Tempo-map steps** (#1174, `TempoMapStepPlanners.cs`) share `TempoMapStepPlan.Rewrite`: the entry point runs on a
project clone, and the action reconciles that clone into the planned project (`ChartProjectRestorer`, the menu's
project snapshot; link policy `UnlinkOnDivergence`), so one undo puts grid and positions back. Every one is refused on
a locked beat map (`beat-map-locked`), when the first beat would be before 0:00 (`before-zero`) and when a beat would
play outside 20 to 400 BPM where it did not already (`tempo-range`).

**Add silence** (#1174, `AddSilenceStepPlanner`) writes padded audio with ffmpeg, which a planner (pure, re-planned at
Apply) cannot do, so it is split: while the proposal waits only the chart's move is planned (the same snapshot action,
`TempoMapStepPlan.Snapshot`), so the steps after it and the rule check see the chart as it will be, and NO file is
written. `ChartProposalHost.ApplyAsync` (what the review block's Apply calls; the plain `Apply` throws for such a
proposal) re-plans the whole proposal on the live project, then awaits the menu's own Add silence
(`IProjectSilencePadding`, implemented by `TempoMapMaintenance`: same padding of audio and stems, same status lines,
same undo step), then plans the remaining steps on the padded project and pushes them as ONE more undo step. So the
proposal is TWO undo steps; undoing the padding points the project back at the original files, as from the menu. If the
padding fails (`SilenceFailed`) no later step runs, nothing is written, the status line says why and the proposal stays
held. A later step that no longer plans after the padding turns the proposal stale (`StaleAfterSilence`).

**Link steps** (#1177, `LinkStepContracts.cs`, `LinkStepPlanners.cs`) wrap the editor's own link edits, so the link
rules (`LinkCompatibility`, whole measures of one shape, no overlap, equal content under the rule) are never restated.
A run is `LinkRunTarget` (an arrangement by index AND name, `[Start, End)` on the beat grid); a group is
`LinkGroupTarget` (id AND letter; a miss is `unknown-link-group`). Every refusal is `step-failed` with the editor's
reason in English. Their actions are the editor's (`CreateLinkGroupAction`, `SetLinkGroupsAction`,
`AddLinkPlacementAction`, all `LinkPolicy.Retain`). The comparison rule a new group is held to rides in the step
(`MeasureContentOptions`); the MCP server fills it from the app's settings (`LinkSuggestionFinder.RuleFor`).

| Step (`Op`) | Wraps | Notes |
|---|---|---|
| `CreateLinkStep` (`create-link`) | `LinkGroupCreator.TryBuild` (the editor's Link) | runs that already play the same; no name takes the section the first run starts in; edges normalised as the editor does |
| `LinkAllStep` (`link-all`) | `LinkSuggestionFinder.Find` + `LinkAll` | the named arrangements; near matches and runs that no longer qualify are skipped as in the editor; nothing linkable is refused |
| `AddLinkPlacementStep` (`add-link-placement`) | `LinkGroupEdits.AddPlacement` | one per run, in order, each planned on the state the one before leaves |
| `UnlinkStep` (`unlink`) | `LinkGroupEdits.Unlink` | every run must be one of the group's placements (start and end) |
| `SplitLinkGroupStep` (`split-link-group`) | `LinkGroupEdits.SplitByArrangement` | refused for a group in one arrangement |
| `RenameLinkGroupStep` (`rename-link-group`) | `LinkGroupEdits.Rename` | refused for a blank or unchanged name |

**Fix and generator steps** (#1179, `FixStepContracts.cs`, `FixStepPlanners.cs`) wrap the editor's own fixes and
generators; nothing is made from audio. An arrangement is named by index AND name (`unknown-arrangement`); vocals or an
arrangement with no level is `step-failed`; a run that changes nothing is `no-change`.

| Step (`Op`) | Wraps | Notes |
|---|---|---|
| `FixChartStep` (`fix-chart`) | `FixChartRunner.Run` (Tools ▸ Fix chart: Errors = Auto-fix arrangements, Polish = Improve chart) | whole project, on a clone, written back as the menu's project snapshot (`TempoMapStepPlan.Snapshot`, `UnlinkOnDivergence`). The step carries the `AppConfig` and the audio length the menu would read (the MCP server fills both), so Apply plans the same. `None` is `malformed` |
| `ExportFixStep` (`export-fix`) | `ExportFindingFixer.Fix` (an export finding's Fix): `AutoFix`, `FillFhp`, `GenerateStructure` | one arrangement, on a clone, project snapshot (`UnlinkOnDivergence`); `OpenToneDesigner` / `None` are `malformed` |
| `GenerateHandShapesStep` (`generate-hand-shapes`) | `ArrangementHandShapeGenerator.Plan` + `BuildActions` (Generate hand shapes (arrangement)) | the menu's own actions, `ShareFirstChanged` |
| `GenerateFhpStep` (`generate-fhp`) | `FhpGenerationCommands.PlanArrangement` (Generate FHP; the menu calls the same method) | the menu's own composite, `ShareFirstChanged`; the template repoints redraw nothing (no editor) |
| `GenerateLevelsStep` (`generate-levels`) | `LevelGenerationService.TryGenerate` + `GeneratedLevelOwners` + `LevelTemplateOrphans` (the Generate levels dialog) | 2 to 20 levels (the dialog's range, else `malformed`); on a clone, snapshot wrapped in a `ShareFirstChanged` composite as the menu does |
| `FixFindingStep` (`fix-finding`, `GeneratorStepContracts.cs` / `GeneratorStepPlanners.cs`) | `IssueFixPlanner.Default` / `.Alternative` (the Issues tab's Fix; `IssueFixViewModel` and Fix all call the same class) | the finding is looked up in the step's `ChartQualityReporter` (the server's, the one `get_findings` reads) by code (any case), time rounded to 0.1 ms and, when given, level index; none there or no fix (D110 never) is `step-failed`; one plain action, as the menu does |
| `GenerateFingeringsStep` (`generate-fingerings`) | `ChordTemplateFingeringBackfill.Plan` (the chord template panel's Generate fingerings; moved to `Services/Editing/ChordShapes` so both call it) | the naming style rides on the step (the server fills it); `ShareFirstChanged`; the template actions redraw nothing (no editor) |
| `GenerateFhpRangeStep` (`generate-fhp-range`) | `FhpGenerationCommands.PlanRange` (Generate FHP for a selection; the verb calls the same method) | a `ChordStepSpan`; the range is the span's first sound start to its last sound end, as a selection of all of them; no sound or no fretted sound is `no-change` |
| `SuggestAnchorsStep` (`suggest-anchors`, `SuggestAnchorsStep.cs`, #1588) | `AnchorSuggester.Suggest`: `FhpGenerationCommands.PlanRange`, kept only when `ChartPlayabilityScorer` on a copy shows no guarded finding the range lacks today | a `ChordStepSpan`; the same replace as `generate-fhp-range`; refused `step-failed` when it would add a finding, `no-change` when the anchors are already that set or no sound is there; `suggest_anchors` is its dry run |
| `DlcBuilderFixesStep` (`dlc-builder-fixes`) | `ExportFixMaintenance.ApplyDlcBuilderFixes(after, indices, steps, audioLength)` (the menu's own run) | one arrangement, on a clone, project snapshot; the `DlcBuilderSteps` and audio length ride on the step (the server fills them) |

**Chord steps** (#1181, `ChordStepContracts.cs`, `ChordStepPlanners.cs`) wrap the editor's chord conversions. The
verbs read the selection; a step names a `ChordStepSpan` instead: the arrangement (index AND name), a level (an index
into its levels, null = the hardest, `ChartLevels.Hardest`) and the beats `[Start, End)`, and takes every sound of that
level in the span. The planning half of each verb moved into `Maintenance/ChordConversions.cs`, which the verbs
(`ChordConversionCommands`) and the steps both call, so they write the same edit; templates are find-or-create through
`ChordTemplateResolver`. A bad level or an empty span is `malformed`, vocals `step-failed`, nothing to convert `no-change`. Like the verbs, power chord and merge add no hand shape, so alone they add a D11 finding and are `rules`: a client follows them with `generate-hand-shapes` in the same proposal.

| Step (`Op`) | Wraps | Notes |
|---|---|---|
| `PowerChordStep` (`power-chord`) | `ChordConversions.PowerChords` (Convert to power chord, small or big) | the verb's own composite (gesture actions, `Propagate`), wrapped in `StrandedShapes` |
| `MergeIntoChordsStep` (`merge-into-chords`) | `ChordConversions.MergeIntoChords` (Merge into chords) | notes sharing a position, two strings or more |
| `SplitChordsStep` (`split-chords`) | `ChordConversions.SplitIntoNotes` (Split chords into notes) | hand shapes stay |
| `MutedStrumsToChordsStep` (`muted-strums-to-chords`) | `MutedStrumChords.Plan` (Muted strums to chord) | the span's notes are the candidates and the span is the bar's reach |
| `RemoveDoubleStopNamesStep` (`remove-double-stop-names`) | `DoubleStopChordNames.Strip` (Remove double-stop chord names) | whole project, on a clone, project snapshot (`UnlinkOnDivergence`) as the menu; the step carries `KeepPowerChordNames` (the server reads the setting) |

**The operation list** (`ChartOperationRegistry.Describe`, MCP `list_operations`): every step type carries a
`[ChartOperation(description, refusals...)]` attribute and the registry reads it for each planner in its order, plus
`CommonRefusals`. `ChordStepProposalTests.Describe_ListsEveryRegisteredStep_WithADescriptionAndRealRefusalCodes` fails a
step without one or a code that is not a `ChartProposalRejectionCodes` constant.

**Grip and hand-shape steps** (#1222, `ShapeStepContracts.cs`, `ShapeStepPlanners.cs`) wrap the editor's verbs on a
`ChordStepSpan` (or, for the fingering, one arrangement). Each verb's planning half is the code the editor runs, so both
write the same edit.

**Hand shape bar steps** (#1256, `HandShapeStepContracts.cs`, `HandShapeStepPlanners.cs`): `set-hand-shape-span`, `merge-hand-shapes` go through `HandShapes/HandShapeResize.cs` (the span action and the grip rebuild the timeline wheel also builds), `split-hand-shape` through `HandShapeSplitter.PlanSplits` and `generate-grip` through `HandShapeFromSelectionGenerator.Plan` (not an arpeggio), both committed by `HandShapeBarCommit`; `remove-hand-shape` is `RemoveHandShapesAction` wrapped in `StrandedShapes`; `arpeggio-to-grip` (#1572, `ArpeggioToGripStepPlanner.cs`) cuts each arpeggio bar where a string changes fret, gives each part a normal template (an existing one with the same frets and fingers, else one minted once) and commits through `HandShapeBarCommit`, which drops the arpeggio template it leaves unused. A bar is named by its start (`unknown-hand-shape` when none starts there); a resize that would overlap another bar is `conflict`.

| Step (`Op`) | Wraps | Notes |
|---|---|---|
| `PairFingeringStep` (`pair-fingering`) | `TwoFretPairFingering.Plan` (the 1·3 / 1·4 toggles on power chords and two-fret octaves) | null fingering is what one press sets (`Next`); no grip or all already set is `no-change`; template actions redraw nothing |
| `ChordFlagStep` (`chord-flag`) | `ChordFlags.Plan` (split, only box, pass other notes) | null `On` flips each chord as the toggle does; a value sets only the chords that differ |
| `GhostGemsStep` (`ghost-gems`) | `GhostGems.Ghost` / `Unghost` (EOF's Ctrl+G, `GhostGemCommands.Toggle`) | every string of a chord in scope (the step has no string-edit mask); unghost takes the hand shapes that start in the span |
| `TappedHarmonicStep` (`tapped-harmonic`) | `GhostGems.TappedHarmonic` | the fret offset rides on the step (the server reads the setting) |
| `GenerateArpeggioStep` (`generate-arpeggio`) | `HandShapeFromSelectionGenerator.Plan` + `HandShapeBarCommit.Build` (Generate arpeggio from selection) | every sound of the span selected; committed through `CommitHighwayDragDropCommand` on a fixed scope with the spacing pass and the chord / hand shape sync the step's `AppConfig` asks for (the server fills it); `ShapeStepProposalTests` pins that the editor and the step make the same edit |
| `AcceptSuggestedArpeggiosStep` (`accept-suggested-arpeggios`) | `HandShapeSuggestionAcceptor.PlanHolding` + `ArrangementHandShapeGenerator.BuildActions` (Accept suggested as arpeggios) | the suggestions that hold a sound of the span |
| `SetChordFretsStep` (`set-chord-frets`) | `ChordShapePlacement.Plan` with a shape from `ChordTemplateResolver.Resolve` (the Chord shapes palette's click) | frets per string, -1 = not played; chord there reshaped, notes there promoted, else a new chord; the flavour of the chord's own template is kept |
| `RepeatPreviousChordStep` (`repeat-previous-chord`) | `ChordShapePlacement.PlanRepeatPrevious` (Repeat previous chord) | no earlier chord is `step-failed`, the shape already there is `no-change` |
| `AddChordTemplateStep` (`add-chord-template`) | `AddChordTemplatesAction` | no fingers takes `ArrangementFingeringStyle.SetSuggestedFingers`, given fingers pin the template; an existing grip in the same flavour is `no-change` |
| `EditChordTemplateStep` (`edit-chord-template`) | `ShapeEditPlanner.Apply` + `RewriteInPlace` (Edit shape, Every use) | every chord on the template follows; a grip another template holds is refused; ghost-gem templates are refused |
| `ApplyChordTemplateStep` (`apply-chord-template`, #1283, `ChordTemplateStepContracts.cs` + `ChordTemplateStepPlanners.cs`) | `ChordShapes/ChordTemplateSwitch.Build` (the template editor's shape pick, `ChordTemplateEditPlanner.SwitchSelection`) | the chords of the span (a span with `End == Start` is the one position) not already on the template, only those on `OnlyFromTemplateId` when given, and the hand shapes covering them on the same template; a chord the template does not describe (`DescribesChordNotes`) or such a hand shape is `template-frets`; an unknown id is `unknown-template`; a template left with no user goes in the same node (`StrandedShapes`) |
| `MergeChordTemplateStep` (`merge-chord-template`) | `ChordShapeEdits.PlanMerge` (Chord shapes panel, Merge into) | the panel's refusals as codes: `same-template`, `template-frets`, `template-arpeggio`, `template-unused`; the step passes no editor (the plan takes a null one) |
| `RemoveUnusedChordTemplatesStep` (`remove-unused-chord-templates`) | `ChordShapeEdits.PlanRemoveUnused` (Chord shapes panel, Remove unused) | nothing unused is `no-change` |
| `SlideInToSlideStep` (`slide-in-to-slide`, #1551, `EditorToolStepContracts.cs` + `EditorToolStepPlanners.cs`) | `Validation/SlideInConversion.Plan` (the I49 fix) | every note with a slide-in mark in the span; a start note a 16th earlier linked into it, the mark cleared; notes with no room or on an open string keep the mark; nothing convertible is `no-change` |
| `RefretStep` (`refret`, #1287, `EditorToolStepContracts.cs` + `EditorToolStepPlanners.cs`) | `Maintenance/RefretRun.Execute` (Tools > Refret over a selection) | first to last sound of the span on one level; written back as a project snapshot; a refret that moves nothing is `no-change`; the rule gate refuses a refret whose new anchors leave later sounds outside (`L05`, `E04`) |
| `DoubleTimeStep` / `HalfTimeStep` (`double-time`, `half-time`) | `Tempo/BeatScaleService.BuildScaleAction` after `TempoScaleCoordinator.SnapToMeasureBounds` (the editor's Double time / Half time) | the span widens to whole measures as the editor widens a selection; `beat-map-locked`; no beat change is `no-change` |
| `HandShapesFromLetRingStep` (`hand-shapes-from-let-ring`) | `HandShapes/LetRingHandShapes.Plan` (Tools > Hand shapes from let ring; the menu verb runs the same plan) | every note and chord of the span is the selection; nothing ringing past a hand shape is `no-change` |
| `AddAnnotationStep`, `EditAnnotationStep`, `ResolveAnnotationStep`, `DeleteAnnotationStep` (#1292, `ProjectStepContracts.cs` + `ProjectStepPlanners.cs`) | `State/AnnotationActions` (the Annotations panel's own actions) | an annotation is named by its index in `ChartProject.Annotations` (`get_annotations`); an index off the list is `unknown-annotation`, an empty text `name-invalid`, an edit or resolve that changes nothing `no-change` |
| `SetBookmarkStep`, `ClearBookmarkStep` (#1292) | `State/SetBookmarkAction` (Edit > Bookmarks; `SlotCount` is shared with the dialog) | a slot outside 0 to 9 is `bookmark-slot`; a slot already there or already empty `no-change` |
| `IgnoreFindingStep`, `UnignoreFindingStep` (#1292) | `State/SetIgnoredFindingsAction` over `Validation/FindingIgnores.EntryFor` (the Issues tab's Ignore / Stop ignoring) | the finding is found as `fixFinding` finds it (`FindingLookup`); none there is `unknown-finding`, an error `not-ignorable`, already ignored (or not) `no-change` |
| `SetArrangementSettingsStep` (#1292, `ArrangementStepPlanners.cs`) | `Arrangements/ArrangementSettingsEdit.Fields` + `.Apply` and `MutateArrangementSettingsAction` (the settings dialog's Save) | only the named fields change over the dialog's opening fields; a tuning is a touched preset picker, so the tuning type follows the offsets; capo 0-24, cents ±1200, 1-9 strings of ±24 semitones or `setting-range`; fewer strings than a note uses is `string-range` |
| `AddArrangementStep` (#1292) | `ArrangementSettingsEdit.NewArrangement` + `.Apply` and `AddArrangementAction` with no editor (so the view does not switch) | the new arrangement's own findings (it has no notes yet) are not counted by the rule gate: `ChartOperationGate` passes the arrangements that existed before to `ChartProposalFindings.Added` |
| `DeleteArrangementStep` (#1292) | `Maintenance/ChartGenerationMaintenance.RemoveArrangement` (shared with the menu's Delete arrangement) on a project copy, written back as one `TempoMapStepPlan.Snapshot` | the last arrangement is `last-arrangement`; the findings gate keys arrangements by instance (`FindingKey`), so the arrangements after the deleted one keep their findings' keys; the proposals panel moves the editor to the first arrangement left when the one it shows is gone (`ChartProposalsViewModel.KeepActiveArrangement`) |
| `PropagatePhraseStep` (`propagate-phrase`, #1289, `PhraseStepContracts.cs` + `PhraseStepPlanners.cs`) | `Editing/Phrases/PhrasePropagation.Plan` (the plan `PhraseIterationPropagationService` runs for the Phrases panel and Tools > Propagate phrase) | the iteration starting at `At` on the named level (hardest when none); no iteration there is `unknown-marker`, no other iteration `no-change` |
| `StampSectionStep` (`stamp-section`) | `Editing/Events/SectionMarkerEdits.Stamp` (Stamp section's add-or-replace, shared with `EventEditingService.StampLastMarker`) | the section and phrase are named instead of remembered; names checked as a structure proposal checks them (`section-name`, `phrase-name`); a whole beat only (`off-grid`) |
| `RenameSectionStep` (`rename-section`), `DeleteSectionStep` (`delete-section`) | `SectionMarkerEdits.Rename` / `Delete` (the Song tab's Sections list, `MarkerGroupsViewModel`) | over every arrangement; a delete keeps a phrase on the same marker; no marker with the section is `unknown-marker` |
| `DeleteChordTemplateStep` (`delete-chord-template`, #1288) | `ChordShapeEdits.PlanDelete` (Chord shapes panel, Delete) | in use is `template-in-use`; the plan takes a null editor |
| `SplitChordTemplateStep` (`split-chord-template`) | `ChordShapeEdits.PlanSplit` (Split off selection) | the uses on the template starting in the span, or exactly at `Positions`, stand in for the selection; nothing there is `no-change`, every use is `every-use` |
| `SetChordTemplatePinnedStep` (`set-chord-template-pinned`) | `GripPins.SetPinned` (a card's Pin grip, `ShapePins.SetPinned`) | a ghost grip (`GripPins.CanToggle`) is `ghost-grip`; already so is `no-change` |
| `ApplySuggestedChordNameStep` (`apply-suggested-chord-name`) | `NewChordNames.Offers` (the chord panel's suggested names) + `ChordShapeEdits.PlanSetName` | names the template for every use; no offer is `no-suggestion`, a name not offered `not-offered`, the same name `no-change` |
| `ApplyContainingShapeStep` (`apply-containing-shape`) | `ChordShapeSuperset.FindContaining` (the panel's containing-shape offer) + `ChordTemplateSwitch.Build` | the chords on the template in the span and the hand shapes starting there or over them; a target the panel does not offer is `not-offered` |
| `ShiftNotesStep` / `NoteTechniqueStep` (`shift-notes`, `note-technique`, #1287, `NoteRangeStepContracts.cs` + `NoteRangeStepPlanners.cs`) | `SelectedNoteMutationCommands` and `PickSlideCommand` (the fret, string and technique keys), handed a `CapturingHistory` that keeps their action instead of running it | every note and chord of the span is the selection, every string (no string mask); a key that changes nothing is `no-change` |
| `NudgeNotesStep` (`nudge-notes`) | `MoveSelectedInTimeCommand` with `TimeShift.PlanMilliseconds` (the 1 ms / 10 ms nudge keys) | notes, chords and hand shapes starting in the span; `overlap`, `before-zero`; an on-grid nudge adds D41 and the rule gate refuses it |
| `PasteRangeStep` (`paste-range`) | `EditingClipboardCoordinator.CollectOverwriteTargets` and the drag-and-drop commit (`HandShapeBarCommit.Build` over `CommitHighwayDragDropCommand`), as Paste and Paste special commit | no mode = Duplicate's paste (the paste settings choose the parts and whether it replaces) |
| `ApplyHandShapeTemplateStep` / `AcceptSuggestedHandShapesStep` | `ChordEditingMaintenance.HandShapeTemplateTargets` + `SwitchTemplateAction`; `HandShapeSuggestionAcceptor.PlanHolding` (not as arpeggios) | nothing to change is `no-change` |
| `NameChordsStep` (`name-chords`) | `ShapeEditPlanner.Plan` on the `Selection` scope, one plan per shape the chords play, each run while the next plans | a span that ends where it starts is one position; `name-invalid` over 32 characters |


**The notes step (#1255).** `NotesStep` (`notes`, `NoteStepContracts.cs`) carries a list of `NoteEdit`s on one level
(the hardest when none): `Add`, `Delete` (a note, everything at a position, or a range with its hand shapes), `Move`
(a note in time, string and fret; a chord in time with a hand shape starting on it), `Set` (sustain as `EndAt` and
`NoteTechniques`: the paired flags behave like the inspector's chips, a slide target of -1 clears, a bend is a
`BendCurvePreset` laid over the sustain from `Core/Domain/Guitar/BendCurvePresets`, the table the bend editor's
preset buttons read too) and `Copy` (a range shifted by `ClipboardPayload.ShiftedTo`, the paste's own shift).
`NotesStepPlanner` plans each edit on the result of the ones before it (`NoteEditPlans`, `NoteEditChanges`,
`NoteTechniqueWriter`) as the editor's own `AddNotesAction` / `RemoveNotesAction` / `MutateNotesAction` and their
chord and hand-shape kin, each with the level's `ChartSpacingEnforcer` pass, so the step keeps `LinkPolicy.Propagate`
like a highway edit. A `move` in time (note or chord) and the nudge (`MoveSelectedInTimeCommand`) carry the anchor sitting on the old position (`Editing/Anchors/AnchorCarry`) in the same undo step, but only when every note and chord at that tick moves and no anchor holds the target. Refused, never repaired: `fret-range` (0 to `FretLimits.MaxFret`, a slide to its own fret),
`string-range`, `overlap` (a note on that string or a chord already at the target, or a pasted hand shape crossing
one), `unknown-sound`, and `malformed` for a field the edit's kind does not take. `NoteStepProposalTests` pins apply,
undo and every refusal.

**Tempo map tool steps** (#1290, `TempoToolStepContracts.cs`, `TempoToolStepPlanners.cs`) reuse the dialogs' own apply
halves; where the editor only suggests, an MCP read tool returns the suggestion and the step applies it.

| Step (`Op`) | Wraps | Notes |
|---|---|---|
| `AlignBeatGridStep` (`align-beat-grid`) | the `moveGrid` planner (`BeatGridShift.Apply`, what Align beat grid to notes applies) | no offset = the dialog's suggestion (`BeatGridOffsetEstimator`, 0.1 ms); none is `no-estimate` |
| `ApplyBpmEstimateStep` (`apply-bpm-estimate`) | `TempoEstimateApplier.Plan` + `Settle` in a `MutateBeatsAction`, as Estimate BPM's Apply | 30 to 400 BPM; the chart follows the beats, `MapMs` = `ChartGridTimeMap.Following` onto the planned grid |
| `AlignToRecordingStep` (`align-to-recording`) | `RecordingAlignmentService.PlanApply` (shared with the dialog's `Apply`) | carries the held analysis; a moved grid is `alignment-stale`; the chart follows the beats, `MapMs` onto the composed grid |
| `LockBeatMapStep` (`lock-beat-map`) | sets `ChartProject.IsBeatMapLocked` as one undo step | the menu's toggle marks dirty without history; the shell refreshes the checkmark on history changes |
| `SetDefaultStartSilenceStep` (`set-default-start-silence`) | `DefaultStartSilence.Write` (the menu's write) | an app setting: undo writes the old one back; `ChartOperationGate` undoes its scratch run so a check writes nothing |


**Riff library steps** (#1289, `RiffStepContracts.cs`, `RiffStepPlanners.cs`): the Riff library panel's verbs. The step
carries the app's `IPhraseCatalogService` (the MCP server fills it in).

| Step (`Op`) | Wraps | Notes |
|---|---|---|
| `CaptureRiffStep` (`capture-riff`) | `EditingClipboardCoordinator.PromoteRiffContent` (the capture's promotion) + `IPhraseCatalogService.Add` | writes the library, not the chart; undo removes the riff |
| `PasteRiffStep` (`paste-riff`) | `PhrasePasteCompatibility.Evaluate`, `ClipboardPayload.ShiftedTo`, `HandShapeBarCommit.Build` with nothing removed (as `EditingClipboardCoordinator.PastePhrase` commits) | by id, or by a name one riff has (`riff-ambiguous` otherwise); a blocked fit is `riff-does-not-fit` |
| `RenameRiffStep` (`rename-riff`) | `IPhraseCatalogService.Rename` | library only; undo renames back |
| `DeleteRiffStep` (`delete-riff`) | `IPhraseCatalogService.Remove` | library only; the file's bytes are kept so undo writes it back |

The library steps check `PlanTrial.Active`: `ChartOperationRegistry.Plan` and `ChartOperationGate.Check` run every
plan once and undo it, and during that trial a library step writes nothing. Only the charter's Apply, and undo and redo
after it, touch the library.

**Beat and level steps** (#1259, `BeatStepContracts.cs`, `BeatStepPlanners.cs`, `LevelStepPlanners.cs`) name a beat by
its 0-based grid index (the server turns `measure` + `beat` into it). The beat steps go through `TempoMapStepPlan.Rewrite`
like the tempo-map steps (locked map, before 0:00 and the 20 to 400 BPM range are refused there); the level steps write a
project snapshot like Squash levels.

| Step (`Op`) | Wraps | Notes |
|---|---|---|
| `MoveBeatStep` (`move-beat`) | `TempoMapRecalculator.Recalculate` within `BeatDragBounds` (the beat drag's commit), then `ChartSpacingEnforcer` | a time the drag would clamp is `off-grid`, never cut short |
| `SetBeatStep` (`set-beat`) | `BeatPropertiesEdit.Apply` (the Beat dialog's Save, shared with `BeatViewModel`), then `ChartSpacingEnforcer` | a null field keeps the beat's value |
| `InsertBeatStep` / `RemoveBeatStep` (`insert-beat` / `remove-beat`) | `TempoMapBeats.InsertBeat` / `RemoveBeat` (shared with Insert / Remove beat at playhead) | the bar grows or shrinks by a beat; content on a removed beat is deleted |
| `InsertMeasuresStep` (`insert-measures`) | `TempoMapBeats.InsertMeasuresBefore` at `BarTempo` + `ShiftFromBeat` (Insert measures at playhead) | |
| `RemoveMeasuresStep` (`remove-measures`) | `TempoMapBeats.RemoveBeat` on each beat, last first | no editor menu removes measures; this is Remove beat repeated |
| `SquashLevelsStep` (`squash-levels`) | `LevelSquashService.TrySquash` + `LevelTemplateOrphans` (Tools > Squash levels) | one level is `no-change` |
| `CopyLevelStep` (`copy-level`) | `ChartProjectCloner.CloneLevel` restored into the target level | the target keeps its difficulty index; no editor tool does this |

The full list of charter operations, and the ones left out, is mcp.md § Charter operations.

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
   `conflict`, and `no-change` when nothing would change. Every bad item is listed, not only the
   first, each at its own position (#1361); a structure proposal's good changes still go on to step 5.
5. **Rules on a scratch copy:** `ChartProposalRuleGate` (anchors, fingering, names) runs the
   inspector's own anchor and finger rules (pinned list, `RulesFor`) before and after the plan
   is executed on a one-level clone; `ChartStructureGate` runs the quality report on a project
   clone, applying the changes one at a time but judging only the end result, so their order does
   not matter (a section added before its phrase at the same spot is fine, #1322). A proposal
   may not ADD a finding (`rules`); findings the chart already had are not its fault. Each added
   finding is one row at the finding's own place (`ChartProposalFindings.Rejections`, with
   `ChartProposalRejection.Finding` set); only a finding with no time points at the first change
   after which it appeared. Chart steps (`ChartOperationGate`) list every step that cannot run
   (`ChartOperationRegistry.PlanAll` keeps trying the later steps, on the chart without the failed
   ones) and the findings the steps that ran would add.
6. **Dry run** (`ChartProposalRequest.DryRun`): steps 1 (cap excepted) to 5 run the same; nothing
   is held and `ChartProposalVerdict.Preview` (`ChartChangePreview`) lists what would change.
   A preview that hits a stale chart (`ArgumentOutOfRangeException`, `IndexOutOfRangeException`,
   `KeyNotFoundException`) is empty; any other planner failure is a bug: it is logged as a warning with the
   steps and set as `ChartProposalVerdict.PreviewError`, which MCP answers as a tool error (#1671).
   `ChartProposalHost.BuildAfter` does the same: null for a stale chart, otherwise a logged
   `InvalidOperationException` that the picture tool and the inspector strip show as an error.
   A chart-steps proposal also lists the findings it would clear (`ChartOperationPlan.Cleared`, `HeldChartOperations.Cleared`; MCP `clearedFindings` on dry runs, held answers and `list_proposals`), read off the same before/after counts that find added ones (`ChartProposalFindings.Cleared`); #1566. Anchor, fingering, chord-name and structure proposals list theirs too (`ChartProposal.ClearedFindings`, from `ChartProposalRuleGate.Cleared` and `ChartStructureGate.Cleared`); the tone kinds have no finding check, so they list none.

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
- **Apply all** (`ApplyAllAsync(project, history, padding, media)`, #1363): the held proposals oldest first through
  `ApplyAsync`, each its own undo step, stopping at the first that is not applied; `ChartProposalApplyAllResult` lists
  the applied ids and names the one it stopped at with its result. Only the review block calls it.
- **Accept in part** (#1589, `ChartProposalHost.ApplySelected(id, project, history, keptSteps, notes)`, the review block's
  "Choose steps" and "Accept selected"): only for a held chart-steps proposal of several steps that adds no silence and runs
  no audio command. `ChartPartialPlanner` (`ChartPartialAccept.cs`) checks the ticked steps on their own through
  `ChartOperationGate.Check` (findings before and after); a ticked step that no longer plans is refused as `PartialRefused`
  naming it and the unticked step that makes it plan ("step 2 (edit-event) needs step 1 (add-event), which is not ticked"),
  and nothing is written. Otherwise they go in as one undo step, the proposal reads Applied with `ChartProposal.Partial`
  (`Landed` step numbers; `Dropped` step, op and the charter's one-line note), `ChangeCount` is the ticked steps' count, and
  every held proposal stacked on it turns stale ("its base p1-xxxx was partly accepted"). MCP `wait_proposal` and
  `list_proposals` return `partial` (`McpWaitProposalTool.Partial`). Pinned by `ChartProposalPartialAcceptTests` and
  `ChartProposalPartialAcceptUiPerfSmokeTests`.
- **Partial hold** (`ChartProposalRequest.SkipFailingSteps`, opt-in, never the default): when some chart steps cannot
  run, `CheckOperations` plans the steps once more with `ChartOperationRegistry.PlanAll(..., failedSteps)` to learn
  which, checks the rest on their own and holds them; `ChartProposalVerdict.Skipped` lists the left-out steps, one
  rejection each ("step 10 (add-event): ..."). When every step fails, or the rest still add a finding, the whole
  refusal stands.
- **Revert by proposal id** (`ChartProposalRevert.cs`, `ProposeRevert(project, source, id)`): Apply of a chart-steps
  proposal with a footprint keeps a `ChartAppliedChange` on it: a copy of each arrangement the spans name, taken just
  before the write, and the footprint content just after (`ChartOperationFootprint.Over`). Only the newest
  `MaxRevertable` (10) applied proposals keep it. `ProposeRevert` holds a revert proposal (`ChartProposal.Revert`,
  kind Operations, no steps) only while the content in those spans is still as Apply left it; applying it swaps, in
  those spans only, what is there now for what was there before (notes, chords, anchors, hand shapes, fret-hand mutes,
  events, tone changes, phrase iterations; one undo step), so an edit elsewhere survives. A later edit inside the
  spans makes it stale (`StaleEditedSince`) and a new revert is refused with `not-revertable`; so are proposals with
  no footprint (grid, tempo, whole-arrangement and project steps) and the other kinds. The applied proposal then
  carries `RevertedBy`.
- `Withdraw(source, id)` takes back only the sender's own held or stale proposal; `Reject(id, reason)`
  is the charter's. Finished proposals are kept for the list, the last 50.
- **History in the project (#1551).** Each way a proposal ends is noted in `ChartProject.ProposalHistory`
  (`ProposalHistoryEntry`: id, title from `ChartProposalTitle`, created, applied / rejected / discarded / superseded,
  when, charter or MCP), the newest `MaxEntries` (200), saved as the optional `dcProposalHistory` (`RscpProposalHistory`),
  so `list_proposals` with `history` still answers after a restart. Apply and `Reject(id, reason, project)` note the
  charter; `Withdraw(source, id, project)` notes discarded and `Supersede` (recheck_proposal's replacement) superseded,
  both by MCP and on the UI thread. Not undoable chart content; the restorer carries it so a save's clone keeps it.
- **The charter's reason (#1387).** `Reject` and `ProposeRevert` take an optional reason, kept on the proposal as
  `ChartProposal.Reason` (one trimmed line, at most `MaxReasonLength`, `OneLine`); a revert hands its reason to the
  proposal it reverts when it is applied. Each apply sets `AppliedRevision` (the project revision just after) and keeps a
  copy of the project in `ChartProposalHost.Revisions` (`ChartRevisionKeeper.cs`: the newest 8, by project id and
  revision, `retainIdentities: true`), which MCP `get_changes` diffs against the chart now.

## Threading

The store is locked, so listing, withdrawing and rejecting are safe from any thread.
`WaitAnsweredAsync(source, id, timeout)` (MCP `wait_proposal` in `McpWaitProposalTool`, 1-600 s, default 60) waits on
`Changed` with a `TaskCompletionSource`, never polls and holds no thread. It returns once the proposal is applied, rejected or
withdrawn, at once for one already decided, null for an id that is not the sender's, and the proposal as it stands (held or
stale) when the timeout passes. The tool's answer is the state, `appliedRevision` and, for a rejection, the charter's `reason`.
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

Tests: `ProposalPartialHoldAndRevertTests` (nine of ten steps held with the tenth listed as skipped; the default still refuses; a revert puts back exactly the applied change while a later unrelated edit stays, and is refused after an edit in the same place), `ChartStepLineTests` (the one-line step descriptions), `ChartProposalSpanStalenessTests` (#1363: a range proposal kept after an edit elsewhere, stale after one inside, current again after undo; a grid step stale after any edit; Apply all in order, stopping at a conflict), `ChordStepProposalTests` (each chord step held, applied as one undo step, undone and redone; refusals; stale; determinism; the operation list), `FixStepProposalTests` (each fix and generator step held, applied as one undo step, undone and redone; refusals;
stale; determinism; links kept under `ShareFirstChanged`), `TempoMapStepProposalTests` (each tempo step held, applied as one undo step, undone; each refusal; combined steps; stale; determinism), `ChartOperationProposalTests` (chart steps: held, applied as one undo step, undo and redo; a failing step;
off the list; an added finding; a stale project at Propose and at Apply; the revision through the history and the
clone; determinism on two clones; the shape rules). `DotCharter.Tests/Services/Editing/Proposals/ChartProposalHostTests` (every kind
held → applied as one undo step → undone; each rejection code family; stale at apply; cap;
withdraw and reject), fixture `ChartProposalFixture`. The tone kinds are tested through the MCP client
(`DotCharter.Tests/Mcp/McpToneToolsTests`, fixture `ToneProposalFixture`) and against an open designer
(`DotCharter.Tests/Presentation/Dialogs/ToneDesignerViewModelTests.Proposals.cs`).
