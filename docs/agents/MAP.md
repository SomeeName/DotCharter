# Agent navigation map

Held chart proposals (#1121, part of #1107): `DotCharter.Services/Editing/Proposals/ChartProposalHost.cs`
holds anchor, fingering, chord-name and structure proposals; checks are the `Chart*ProposalValidator`s,
`ChartProposalRuleGate` and `ChartStructureGate`; writes are `ChartSoundProposalApplier` and
`ChartStructureApplier` (one undo step). Tone proposals (#1144) are checked and built by `ToneProposalPlanner`
(`ToneGearPlan` gear and knobs, `ToneBodyEdit` partial edits, `ToneSlotsEdit` the ticked tones and default, `ToneUses`, `ToneRevisions`); read
tools `DotCharter.Mcp/Tools/McpToneReader.cs` (also another file's tones, `OtherTonesAsync` over `Services/Editing/Tones/DotCharterToneFiles.cs`; #1366; `search_tones` and the Tone designer's search row run `Services/Editing/Tones/OtherProjectToneSearch.cs` over the recent projects, read-only, and `propose_tone_import` is a `ToneCreate` carrying `ToneProposalRequest.Import`, #1602), row text `DotCharter.UI/ViewModels/Editor/Inspector/ToneProposalText.cs`.
Measure pictures (#1390): `render_measures` is `DotCharter.Mcp/Tools/McpRenderTool.cs` (registered in `ToolGroups/McpRangeReadGroup.cs`) over `IMcpChartImages`, filled by `DotCharter.UI/Services/McpChartImages.cs` (a detached `ChartRenderer`, `Controls/ChartRenderer.Offscreen.cs`, into one long-lived headless Vulkan renderer made off the UI thread; a detached `ColumnFlowFretboard` into a `RenderTargetBitmap`).
Proposal pictures (#1590): the touched measures of a held chart proposal, before and after. `ChartProposalHost.BuildAfter` (`Proposals/ChartProposalHost.After.cs`) runs it on a copy, `Proposals/ChartTouchedMeasures.cs` names the differing measures (at most 4 stretches of 4), `DotCharter.Mcp/ProposalPictures.cs` draws each stretch twice through `IMcpChartImages` (240 px per measure, 260 high, cached per proposal id and project revision, drawn only when asked); MCP `get_proposal_pictures` is `Tools/McpProposalPictureTool.cs`, the card's "Show pictures" strip `ViewModels/Editor/Inspector/ProposalPictureStrip.cs` (strips, strip, pair) + the `ProposalPictures` block in `Views/Editor/Inspector/ChartProposalsView.axaml`.
Tone clips (#1384): `render_tone_clip` is `DotCharter.Mcp/Tools/McpToneClipTool.cs` over `DotCharter.Services/Audio/Dsp/Tones/ToneClipRenderer.cs` (offline render on `IOfflineRigHost`, never the live device; `ToneClipSignal` the stock riff and the plucked-string synth for a bar range (#1604: `fromMeasure`/`toMeasure` pick the chart's own notes through `ToneClipChartNotes`, or the DI from those bars), `ToneClipSummary` the numbers over `MagnitudeSpectrum.PowerBins`); the edited tone is `Editing/Proposals/ToneEditPreview.cs`.
Tone slots (#1274): `DotCharter.Core/Charts/ToneSlotPlanner.cs` (`ToneSlotPlanner.Plan` gives a `ToneSlotPlan`: Base = default,
then old A to D still ticked or used, then first use, at most 26; `TickNamedTones` ticks an old project's tones on load). Every export writer asks it
through `Services/Export/Rocksmith/RsToneSlots.Resolve` (the `.rscp` keeps the raw A to D fields as the order hint); a tone change or a paste ticks its tone through `Services/Editing/Tones/ArrangementToneTicks.cs`.
Chart-steps proposals (#1176): the allow-list and runner `ChartOperationRegistry.cs`, step records
`ChartOperationContracts.cs`, the clone-and-findings check `ChartOperationGate.cs` (shared finding count
`ChartProposalFindings.cs`, also used by `ChartStructureGate`, one rejection per added finding at its place, #1361; a dry run's preview `ChartChangePreview.cs`, the MCP finding glossary `DotCharter.Mcp/Tools/McpFindingCodes.cs`; findings moved through the steps' time map `ChartGridTimeMap.cs`, #1306), the first step `CopyStructureStepPlanner.cs`, copy edits `CopyEditsStepPlanner.cs` (#1178, MCP read `preview_sync` in `McpCompareTools.Sync`; which kinds of edit and which measures, `Editing/Sync/ArrangementSyncOptions.cs`, shared with the dialog's `ArrangementSyncViewModel`, #1383; over a range the easier levels are made again only in the phrases it touches, `Editing/Improvement/PhraseLevelRebuild.cs`); the
project-wide stamp is `ChartProject.GetRevision`, and a step's place and the content there `ChartOperationFootprint.cs` (#1363: an edit elsewhere does not make it stale; "Apply all" is `ChartProposalHost.ApplyAllAsync`); partial hold (`skipFailingSteps`) and revert by id (#1382) `ChartProposalHost.ProposeRevert` over `ChartProposalRevert.cs`, the step lines read off each contract `ChartStepPlaces.cs`; whole-project steps' declared parts (grid, arrangements, show lights, song details, tones, annotations, bookmarks) `ChartProjectPartsFootprint.cs` + `ChartPartHashes.cs` (#1551); the finished-proposal history kept in the project `Core/Domain/Project/ProposalHistoryEntry.cs` + `Services/Parsing/Rscp/RscpProposalHistory.cs` (`dcProposalHistory`), titles `ChartProposalTitle.cs`, read by `list_proposals` with `history`; the link steps (#1177) `LinkStepContracts.cs` + `LinkStepPlanners.cs` (`unlinkAll`, #1369: `UnlinkAllStepPlanner`); the lyric and vocal-track steps (#1291) `LyricStepContracts.cs` + `LyricStepPlanners.cs` + `VocalTrackStepPlanners.cs`, over `Editing/Lyrics/LyricEdits.cs` (the Lyrics inspector's plan parts) and `State/VocalTrackActions.cs` (MCP reads `McpLyricReader`, contracts and planners `McpLyricSteps.cs`); the show-light, audio-check and song-metadata steps (#1260) `MetadataStepContracts.cs` + `MetadataStepPlanners.cs`; the File menu steps (#1295: RS XML, Guitar Pro and MIDI import, package fields, attach audio, audio from YouTube, separate stems) `FileStepContracts.cs` + `FileStepPlanners.cs`, over `Import/GuitarPro/GpAddNewImport.cs` (also `GpImportApplier`) and, with `arrangement`, the notes-only re-import `Import/GuitarPro/GpNotesReimport.cs` (#1570, also the dialog's "Replace notes" mode) and `Parsing/Midi/MidiDraftImport.cs` (also `PowerToolMaintenance.ApplyMidiDraft`); the audio-command steps run on Apply through `IProjectMediaCommands` (`ChartProposalHost.ApplyAsync`), filled by `DotCharter.UI/ViewModels/Shell/ProjectMediaCommands.cs` (MCP paths `McpFilePaths`, the File ▸ Export tools incl. `export_dcsong` `McpFileExportTools`, `separate_stems` in `McpProposalTools`) (MCP reads `McpMetadataReader`; the `export_rocksmith` tool is `McpExportTool` over `Export/IRocksmithProjectExporter`, which `SaveCompanionService.ExportAsync` implements); the synth play-style step (#1294) `SynthPlayStyleStepPlanner.cs` over `State/SetSynthPlayStyleAction`; the Mixer tab's direct tools (`get_mixer`, `set_synth_instrument`, `set_sound_routing`, `set_eq`, `set_stem`) `Tools/McpMixerTools.cs` over `IMcpMixer`, filled by `DotCharter.UI/ViewModels/Editor/Inspector/MixerMcpBridge.cs` (the tab's own view models); the chord steps (#1181) `ChordStepContracts.cs` + `ChordStepPlanners.cs`; the finding fix and later generators (#1179) `GeneratorStepContracts.cs` + `GeneratorStepPlanners.cs`, over `Editing/Validation/IssueFixPlanner.cs` (the Issues tab's fixes; the anchor moves `AnchorShiftFixes.cs`, the I20 trim and the E06 hand-shape split `HandShapeAnchorFixes.cs`, the doubled chord `DuplicateChordFix.cs`, the I47 slide tail, D25 repeated tone, L17 overlapping shapes, D20, D128 and I21 `MechanicalFixes.cs`, I33/L06/D11 `ChordGripFixes.cs`, I26/D84/D119 `StructureFixes.cs` (#1870, #1874; MCP `fixChart` runs them too when its step carries the checks; Fix chart's Errors group ends with every such fix, `Editing/Maintenance/FindingFixPass.cs`), the D123 slide landing `SlideHandShift.cs` (also the generator's slide pass `FretAnchors/SlideLandingPass.cs`), the D124 finger run `FingerRuns.cs` and the D125-D127 idle FHP changes `FhpRedundancy.cs` (both also the generator's last pass `FretAnchors/FhpTidyPass.cs`), the text `get_findings` shows `IssueFixPreview.cs`; `FixAllStep` is every finding of one code, #1365) and `Editing/ChordShapes/ChordTemplateFingeringBackfill.cs` over `Maintenance/ChordConversions.cs`; the grip and hand-shape steps (#1222) `ShapeStepContracts.cs` + `ShapeStepPlanners.cs`, over `Fixing/TwoFretPairFingering.Plan`, `Maintenance/ChordFlags.cs`, `ChordShapes/GhostGems.cs`, `HandShapeFromSelectionGenerator.Plan`, `HandShapes/HandShapeSuggestionAcceptor.PlanHolding` and `Highway/HandShapeBarCommit.cs` (the highway's drag-and-drop commit on a fixed target); the beat and level steps (#1259) `BeatStepContracts.cs` + `BeatStepPlanners.cs` + `LevelStepPlanners.cs`, over `Editing/Tempo/TempoMapRecalculator.cs`, `BeatDragBounds.cs`, `BeatPropertiesEdit.cs`, `BeatAnchorEdit.cs` (Anchor every measure / Remove all anchors, the menu verbs `Maintenance/BeatAnchorCommands.cs`) and `TempoMapBeats.InsertBeat` / `RemoveBeat`; the event steps (#1257) `EventStepContracts.cs` + `EventStepPlanners.cs`, over `Editing/Events/EventMarkerEdit.cs`, `RsEventCatalog` and `MutateEventPointsAction`; the chord content steps (#1258) `ChordContentStepContracts.cs` + `ChordContentStepPlanners.cs`, over `ChordShapes/ChordShapePlacement.cs`, `ChordTemplateResolver` and `ChordShapes/ShapeEditPlanner.cs`; the chord template steps (#1283) `ChordTemplateStepContracts.cs` + `ChordTemplateStepPlanners.cs`, over `ChordShapes/ChordTemplateSwitch.cs` (the shape pick, shared with `ChordTemplateEditPlanner.SwitchSelection`) and `ChordShapes/ChordShapeEdits.PlanMerge` / `PlanRemoveUnused`; template ids kept on the same shape across one proposal, and templates named by frets, `ChordTemplateRefs.cs` (`IChordTemplateStep`, run by `ChartOperationRegistry.PlanAll`; MCP side `Tools/McpTemplateRefs.cs`, #1369); the editor range-tool steps (#1287: refret, double/half time, hand shapes from let ring) `EditorToolStepContracts.cs` + `EditorToolStepPlanners.cs`, over `Maintenance/RefretRun`, `Tempo/BeatScaleService` and `HandShapes/LetRingHandShapes.Plan`; the selection keys over a range `NoteRangeStepContracts.cs` + `NoteRangeStepPlanners.cs`, over the highway commands through `Highway/HighwayCommands/CapturingHistory`; the project-level steps (#1292) `ProjectStepContracts.cs` + `ProjectStepPlanners.cs` (annotations, bookmarks, ignored findings) and `ArrangementStepPlanners.cs` (arrangement settings, add and delete), read on the MCP side by `DotCharter.Mcp/Tools/McpProjectSteps.cs` / `PlanDelete` / `PlanSplit` / `PlanSetName`, `ChordShapes/GripPins.SetPinned` (shared with `ShapePins`) and `Selection/ChordShapeSuperset.FindContaining` (#1288); the tempo map tool steps (#1290) `TempoToolStepContracts.cs` + `TempoToolStepPlanners.cs`, over `Tempo/BeatGridOffsetEstimator.cs`, `Tempo/Estimate/TempoEstimate.cs` (`TempoEstimateApplier`), `RecordingAlignmentService.PlanApply` and `Maintenance/DefaultStartSilence.cs`, with the MCP reads in `Tools/McpTempoTools.cs`; the hand-shape steps (#1256) `HandShapeStepContracts.cs` + `HandShapeStepPlanners.cs`, over `HandShapes/HandShapeResize.cs` (the wheel's resize and grip rebuild, also `TimelineWheelAdjuster`; the wheel's step past a note is `HandShapes/HandShapeLengthStep.cs`) and `HandShapeSplitter.PlanSplits`; the phrase and section steps (#1289) `PhraseStepContracts.cs` + `PhraseStepPlanners.cs`, over `Editing/Phrases/PhrasePropagation.cs` (also `PhraseIterationPropagationService`) and `Editing/Events/SectionMarkerEdits.cs` (also Stamp section and `MarkerGroupsViewModel`); the structure, anchor and tone-list steps (#1362) `StructureStepContracts.cs` + `StructureStepPlanners.cs` (and the whole-structure step `SetStructureStep`, #1567, `SetStructureStepPlanner.cs`) (over `ChartStructureProposalValidator.TryChange`, `ChartStructureApplier`, `ChartStructureGate.WithAnchors` and `ToneProposalPlanner.Slots`) and `AnchorStepContracts.cs` + `AnchorStepPlanners.cs` (the editor's anchor actions, fret and width checked by `ChartAnchorProposalValidator.CheckFrets`), read on the MCP side by `DotCharter.Mcp/Tools/McpStructureSteps.cs`; hand shapes split at a new phrase start (`splitHandShapesAtMarkers`, #1369) `PhraseStartHandShapeSplits.cs`; the copy-structure options (`emptyPhrasesNoguitar`, `restateAnchors`) `Editing/Structure/StructureCopyExtras.cs`, run by `CopyStructureStepPlanner.cs`; its `fitToTarget` (#1562, also the menu's "Fit to each arrangement") `Editing/Structure/StructureCopyFit.cs` renames copied noguitar markers over notes and moves markers that cut a ringing note, each change a line in the step plan's `Notes` (answer field `notes`); the operation list `ChartOperationRegistry.Describe` (`[ChartOperation]` on each step) and MCP `list_operations` with the field table `Tools/McpStepCatalog.cs` (built from the `[McpStep]` attribute on each `OperationStepOp` in `Tools/McpToolArgs.cs`, #1669, and each step's fields from its own contract in `Tools/McpStepContracts.cs` (`ChartStepArg`, `[JsonDerivedType]` on `op`); `propose_steps` decodes each step into its contract (`ToolGroups/McpProposalGroup.DecodeSteps`, ops read first by `StepOpProbe` so a bad op is refused as before), and each contract plans itself (`ChartStepArg.Plan` over `McpStepContext`, shared reads `Tools/McpStepReads.cs`), the contract and its planner together in one file per family (`Tools/Mcp*Steps.cs`, e.g. `McpLinkSteps.cs`, `McpBeatSteps.cs`, `McpFileSteps.cs`), so a new step is one contract plus its `Plan`, one `[JsonDerivedType]` line and one `[McpStep]` op; the flat `StepSchema` is only propose_steps' input schema; decode errors pinned by `Tests/Mcp/McpStepDecodeTests.cs`; the wire format is frozen by `Tests/Mcp/McpStepWireGoldenTests.cs` and its `Golden/McpStepWire.golden.txt`) and `describe_op` (one step: `McpStepCatalog.Describe`, its detail `Tools/McpStepDetails.cs` + `Tools/McpStepGuide.cs`, its example `Tools/McpStepExamples.cs`, #1385); MCP tool `propose_steps`; row text
`DotCharter.Presentation/Screens/Editor/Inspector/ChartOperationProposalText.cs`.
Guide: [services/chart-proposals.md](services/chart-proposals.md).

MCP server for AI apps (#1122, part of #1107): `DotCharter.Mcp/DotCharterMcpServer.cs` holds the call handler, the
read timeout and the add-on tools (`McpAddOnTool.cs` + `DotCharterMcpServer.SetAddOnTools`, with the tool-list change notice).
The tools are registered per group in `DotCharter.Mcp/ToolGroups/` (`McpToolGroups.All` gives the order, `McpToolContext.cs`
what each group is built over, `McpToolEntry.cs` one tool), pinned per group in `DotCharter.Tests/Mcp/ToolGroups/` with each
tool's byte budget on its row (`DotCharter.Tests/Mcp/McpToolPins.cs`). One line per group below, with a blank line between, so a new tool
edits only its own group's line:

- session (`McpSessionGroup.cs`): `ping` and the app state it reports (`McpAppState`, filled by `DotCharter.UI/Services/McpAppStateSource.cs`, #1369); `wait_idle` `Tools/McpWaitIdleTool.cs`.

- chart-reads (`McpChartReadGroup.cs`): `Tools/McpChartReader.cs`; the compact `get_notes` `Tools/McpNoteReader.cs`.

- range-reads (`McpRangeReadGroup.cs`, #1381): `get_range` `Tools/McpRangeReader.cs`, `get_measure_view` `Tools/McpMeasureView.cs`; `render_measures` as under Measure pictures above.

- review-reads (`McpReviewReadGroup.cs`, #1387): `get_selection` `Tools/McpSelectionReader.cs`, `get_changes` `Tools/McpChangesTool.cs` (over `Services/Editing/Proposals/ChartRevisionKeeper.cs`).

- checks (`McpCheckGroup.cs`): the marker crossings `Tools/McpCrossingsReader.cs`; `score_playability` (#1388) `Tools/McpPlayabilityTool.cs` over `DotCharter.Services/Editing/Proposals/ChartPlayabilityScorer.cs` (the proposal validators, the rule gate's guarded rules, `GripPlayability` and `Core/Fretboard/HandModel.Reach`; bass mode #1427 `Proposals/BassHandWalk.cs`); `get_findings` `Tools/McpFindingsTool.cs`; `suggest_anchors` (#1588) `Tools/McpAnchorSuggestTool.cs` over `Services/Editing/Proposals/AnchorSuggester.cs` (also the `suggestAnchors` step, `SuggestAnchorsStep.cs`); `get_fingering_summary` (#1587) `Tools/McpFingeringSummaryTool.cs` over `Services/Editing/Proposals/ChartFingeringSummary.cs`; `get_level_counts` (#1593) `Tools/McpLevelCountsTool.cs` over `Services/Editing/Proposals/ChartLevelNoteCounts.cs` (notes and chords per phrase and level, `bigJump` / `addsNothing` steps marked).

- tone-reads (`McpToneReadGroup.cs`): `Tools/McpToneReader.cs`, as under the tone proposals above.

- project-reads (`McpProjectReadGroup.cs`): `Tools/McpMetadataReader.cs` (also `get_showlights`, #1551; the show-light steps `ShowlightEditStepPlanner` in `MetadataStepPlanners.cs`; D12's fix and D128 `Editing/Validation/ShowlightFixes.cs` + `Rules/ShowlightRule.cs`, #1549), `Tools/McpRiffReader.cs`, `Tools/McpLyricReader.cs`, `get_mixer` `Tools/McpMixerTools.cs`.

- analysis (`McpAnalysisGroup.cs`, #1180): `Tools/McpCompareTools.cs` (`compare_arrangements` in `Tools/McpCompareTools.Arrangements.cs`) and `Tools/McpAnalysisTools.cs`; the song form `get_song_form` (#1368) `Tools/McpSongFormTool.cs` over `DotCharter.Services/Audio/SongForm/` (`SongFormReading`, `StemLoudnessReader`: declared stems on disk only, decoded once per file version) and the pure `DotCharter.Analysis/Form/` (`SongFormAnalyzer`, `LoudnessFrames`: loudness and onsets); the GP track against an arrangement `diff_tab` (#1571) `Tools/McpTabDiffTool.cs`; the imported tab per measure `get_tab` (#1389) `Tools/McpTabTool.cs` over `Services/Parsing/GuitarPro/GpTabReading.cs` and `ChartProject.GpSourceFile`; the link reads (#1177) `Tools/McpLinkTools.cs` (with `find_near_repeats`, #1584).

- tempo-reads (`McpTempoReadGroup.cs`): `Tools/McpTempoTools.cs`; `get_audio_features` `Tools/McpAudioFeaturesTool.cs` (`McpAudioSource`: song or declared stem) over `DotCharter.Services/Audio/Features/AudioFeatureStore.cs` (one read per file version) and the pure `DotCharter.Analysis/Features/AudioFeatureAnalyzer.cs` (band flux, onsets, chroma, pitch); `get_tempo_curve` `Tools/McpTempoCurveTool.cs` over `Analysis/Features/TempoCurveTracker.cs` (beats, local tempo, downbeats; the steps for `propose_steps`); `get_audio_offsets` `Tools/McpAudioOffsetsTool.cs` and the onset check of `get_recording_alignment` over `Analysis/Features/ChartAudioOffsets.cs` (shift by search, `noMatch` instead of 0); `check_stem_notes` `Tools/McpStemNoteCheckTool.cs`, `probe_stem_pitch` `Tools/McpStemProbeTool.cs` and `find_stem_gaps` `Tools/McpStemGapTool.cs` (stem lookup `Tools/McpStemSource.cs`) over the shared stem analysis for every stem check: `Services/Audio/Features/StemPitchTrackStore.cs` (one `Analysis/Features/StemAnalysis.cs` per stem file version and options: pitch track, plucks, fine pitch), the pure `Analysis/Features/StemPitchTrack.cs`, `StemNoteCheck.cs`, `StemPlucks.cs` (pluck per note, drift), `StemPitchProbe.cs` (candidates, cents, slide shape over `StemFinePitch.cs`, YIN), `StemGapFinder.cs`, `StemTiming.cs` (note or measure off); `suggest_stem_sustains` `Tools/McpStemSustainTool.cs` over `StemSustain.cs`; `find_stem_mutes` `Tools/McpStemMuteTool.cs` over `StemMuteFinder.cs`; `stem_technique_hints` `Tools/McpStemTechniqueTool.cs` over `StemPitchTechniques.cs` and `StemAttackTechniques.cs` (attacks from `StemAttacks.cs`). `check_stem_rhythm` `Tools/McpStemRhythmTool.cs` (pure `StemDrumHits`, `StemRhythmCheck`) and `get_stem_sound` `Tools/McpStemSoundTool.cs` (pure `StemSoundProfile`, also five band powers per frame) and `match_tone_to_recording` `Tools/McpToneMatchTool.cs` (#1597: the chart's notes through a tone via `ToneClipRenderer.RenderMono`, read like the stem with the sound-only `Analysis/Features/StemSoundAnalysis.cs`, pure `ToneSoundMatch`; only the snapshot on the UI thread, #1860), both on `Tools/McpStemSpans.cs` (sections or phrases, measures, attacks) and the shared `StemAnalysis`.

- proposals (`McpProposalGroup.cs`): `Tools/McpProposalTools.cs` (into `ChartProposalHost`; each step's contract plans itself, `Tools/Mcp*Steps.cs`); `wait_proposal` is `McpWaitProposalTool` over `ChartProposalHost.WaitAnsweredAsync`;  cleared-finding rows `Tools/McpClearedFindings.cs`; the step catalogue `Tools/McpStepCatalog.cs` (rows are `[McpStep]` attributes on `OperationStepOp`); `get_proposal_conflicts` and `recheck_proposal` `Tools/McpProposalConflictTools.cs` over `Services/Editing/Proposals/ChartProposalConflicts.cs` (each step's footprint, `ChartOperationFootprint.PerStep`, #1487).

- tone-proposals (`McpToneProposalGroup.cs`): `Tools/McpProposalTools.cs`.

- app-actions (`McpAppActionGroup.cs`): `Tools/McpExportTool.cs`, `Tools/McpMixerTools.cs`, `Tools/McpFileExportTools.cs`; `render_tone_clip` as under Tone clips above; `measure_game_tone` is `Tools/McpGameToneTool.cs` over `Services/Audio/Dsp/Tones/GameToneCheck.cs` (game take via `IGameToneRenderer`, `ToneSoundMeasures`, drive from `ToneDriveMeter`, the quiet stretch before the tone switches in cut off by `GameToneSwitch`, `GameToneComparison`; #1600, #1601, #1863); `start_game_session` / `end_game_session` are `Tools/McpGameSessionTool.cs` over `Tone/Audio/Tonelab/TonelabGameSessionControl.cs` (#1864).

- take-back (`McpTakeBackGroup.cs`): `Tools/McpProposalTools.cs`.

- scratch (`McpScratchGroup.cs`, #1386): `Tools/McpScratchTools.cs` over `Services/Editing/Proposals/ChartScratch.cs` (`ChartScratch`, `ChartScratchStore`; the net change for `scratch_to_proposal` in `ChartScratchNet.cs`, #1414).

Shared by every group: grid spelling `McpGrid.cs`, strict JSON `McpJson.cs`, 40 KB pages `McpPaging.cs` (cursors found again by
content, #1364), the server's pager for reads with no cursor of their own `McpResultPager.cs` and the `requestId` resends
`McpRequestIds.cs` (#1392). The named pipe the app serves it on is `McpPipeHost.cs` (current user only, network denied); the
stdio bridge an AI app starts is `DotCharter.McpBridge/McpBridgeRunner.cs` (its relay and reconnect `BridgeSession.cs`, the exe
rename for updates `BridgeExeRelease.cs`, #1413), and the
pipe name for both is `DotCharter.McpBridge/McpPipeName.cs`. The settings side (#1124): `McpAppServer.cs`
(`Services/Online/AiApps/IAiAppServer`) and `McpOpenChart.cs`, registered in `DotCharter.UI/App.OnlineServices.cs`;
the tab is `Presentation/Screens/Settings/AiAppsSettingsViewModel.cs`. The review block (#1125) is
`DotCharter.UI/ViewModels/Editor/Inspector/ChartProposalsViewModel.cs` (list, Apply, Reject, the review marks and the
status note; `InspectorViewModel.Proposals`; the per-step ticks and notes of "Accept selected" #1589 `ProposalStepChoices.cs` + `ChartProposalsViewModel.Steps.cs`, the host side `ChartProposalHost.ApplySelected` over `ChartPartialAccept.cs`), shown by `Views/Editor/Inspector/ChartProposalsView.axaml` at the top
of `IssuesInspectorView`. User page: `docs/guide/ai-apps.md`. Guide: [services/mcp.md](services/mcp.md).

Pick slide: `Services/Editing/Highway/HighwayCommands/PickSlideCommand.cs` converts,
flips and places through `Services/Parsing/GuitarPro/GpPickScrape.cs`;
`Services/Editing/Highway/HighwayCommands/PickSlideSelectionAction.cs`
restores selection in the same history node.

Let-ring shapes: `DotCharter.Services/Editing/HandShapes/LetRingHandShapes.cs` splits the
selected run on grip changes. `HeldGripBatch.cs` shares grip resolution, ghost masks
and history with `HeldNoteGrips.cs`. `EditorCommands` (the shell's `EditCommands`) routes the
Edit and timeline menu commands through `GlobalEditingCoordinator`; the chord verbs are `MainWindowViewModel.ChordTools`. The shell has no partials (#1765): panes, the gameplay presentation and reset/pop-out live in `ViewModels/Shell/EditorPanelLayout.cs` (`Panels.*`), the chrome flags in `Presentation/Shared/ShellChromeState.cs` (`Chrome.*`), the launch card and song map caption in `ViewModels/Editor/EditorSongSummary.cs` (`SongSummary.*`), the window title in `Presentation/Shared/WindowTitleComposer.cs`, the top-level surface and its doors in `Presentation/Navigation/ShellNavigator.cs` (`Navigator.*`; the shell forwards `SelectedMainTabIndex` and the `Is*Visible` flags), playing a song, Play Mode's stems and the HUD's pause/end in `Presentation/Screens/PlayMode/PlayModeLaunch.cs` (`PlayLaunch.*`), and the one Esc chain in `UI/Input/ShellEscapeChain.cs`.

Untied GP bend releases and ghost tails: `Services/Parsing/GuitarPro/GpBendContinuation.cs`
(one per voice slot in `GpArrangementParser` and per track/voice in `GpLegacyParseState`)
links them to the sound before them, chords as a whole (#806).

Chord slide-outs (flags 4/8, no target pitch): `Services/Parsing/GuitarPro/GpChordSlideOut.cs`
gives a chord's notes one shared distance, called where both importers build the chord (#851).

Dead-note slide-outs: `Services/Parsing/GuitarPro/GpDeadNoteSlide.cs` preserves
GPIF and legacy slide direction, then places muted starts and directional
landings after ties merge and before templates and FHP generation in
`GpPostProcessor.Run`. `GpLegacyParseState` limits mute inheritance to dead-note
tie chains carrying a slide-out marker. `GpImportResult.DeadSlideSounds` keeps
placement provenance through meter conversion; `GpImporter` trims only those
sounds within 1/32 beat of another onset, in levels and notation-only voices.

A symbol→file index for DotCharter. It exists so an agent can answer "where is X"
without reading 200–600 KB of source first. **Read this before grepping the tree.**

It is deliberately NOT auto-loaded — root `AGENTS.md` links here by name. Keep it
terse; if a section grows past a screen, move the detail into the relevant
`docs/agents/<area>/` file and leave a pointer.

**Elapsed song labels:** `DotCharter.Core/Labels/ElapsedTimeLabel.cs` (`Format`)
keeps total hours with selectable fractional precision; `ChartPositionLabel.Time`
and `UI/Controls/Layers/Helpers/RenderStringCache.MmSsFf` use its padded hundredths.

Tone-section ownership: `UI/ViewModels/PlayMode/ToneSections/ToneSectionOwner.cs`
stores `ChartProject.ProjectId`, weak project/arrangement references and a committed replacement
revision (`ProjectState.CommitSongAudio`); audio presence distinguishes first attach, while
path normalization never changes identity. `ToneSectionOwnerSubscription.cs` forwards host
notifications to `ToneSectionsViewModel.RefreshOwner`. Its epoch guards every await,
deferred progress and retained publication callback; `ToneDesignViewModel.Sections.cs`
clears/validates the shared result and owns subscription disposal. The core result carries a
validity callback through Tweak, manual prompt generation, import and matches using its
prior. `UI/ViewModels/PlayMode/ToneMatchCandidateViewModel.cs` owns candidate/block
presentation and retains that callback on selection.

Editor practice controls: `UI/Views/Editor/Preview3DPracticeStripView.axaml`
owns the wrapping practice strip and full-width calibration status row hosted
by `Preview3DView.axaml`; it can be constructed and swept without the Vulkan viewport. Capture prompt retention:
`DotCharter.Tone.Ai/ToneDesignPromptCache.cs` owns the bounded library LRU used
by `ToneDesignPromptBuilder`.

ZIP index preflight: `Services/Infrastructure/Storage/ZipDirectoryBudget.cs` and ZipDirectoryMetadata.cs bound actual ZIP/ZIP64 central-directory records before `ZipArchive`.
Stem durability: `Services/Audio/StemSeparation/Cache/StemCacheStore.cs` publishes
only missing archives and validates every expansion before starting its decoders.
`StemCacheSource.ResolveForStore` forks a key only for verified different audio.
`StemCacheExpansion` commits private decoded stages; `StemFolderProbe` skips incomplete
publications and verifies/clears a completed publication's stale pending marker on reopen.
Both hold the destination's OS file handle exclusion; busy probes skip without waiting.
All three stem writers (separation, `StemIsolator`, `AudioSilenceSplicer`) save through
`StemCacheSource.ResolveForStore`. Checkpoint imports notify `ModelsChanged` after `PublishConvertedCheckpoint`
has published the converted bytes, so settings rows refresh as installed.
`StemModelDownloadPlan.LocalFileName` gives custom models stable identity paths;
`StemModelManager.ResolveInstalledModel` pairs fallback bytes with their descriptor.
Pending practice outputs stay reserved in `LiveTakeStore` through
`LivePlayRunArchive` attachment (`CompleteTake`); rate changes close the take prefix.

EOF evidence: `Services/Audio/LivePlay/LivePlayCompletion.cs` owns the frozen capture mapping and sample horizon on the existing detection worker.

Line numbers drift. Each entry carries a **grep anchor** — trust the anchor, use
the line number as a hint. Sizes below carry their measurement dates and are
rounded on purpose: they tell you how expensive a Read is, nothing more. **Never
carry a number forward — re-measure** (`wc -c`, `grep -c '<data name='`). The
history of how a size got here is in `git log -p` on this file, not in the table.
`DocReferenceLintTests` fails the gate on a dead file path or a dead `*Tests` name
anywhere in `docs/agents/**`, and `SourceFileSizeBudgetTests` fails it when a
source file outgrows its budget; the prose still needs a human.

---

Lyric timing review: `Analysis/Lyrics/LyricAlignmentReview.cs` detects doubtful
spans; `LyricLocalRepair.cs` rechecks them per voiced region of `LyricVocalRegions.cs`.
`LyricSyllableEnds.cs` shares end/cap decisions between app and CLI.
Sheet lines out of place (#1455): the trellis jumps `CtcLineSkip` (`Analysis/Lyrics/CtcForcedAligner.cs`), which lines `LyricAligner.MisplacedLines` + `LyricLineSkipPlan.cs`, their best guess `LyricSkippedLines.cs`. Stretches the aligner could not place (`Unplaced`, #1453): `Analysis/Lyrics/LyricUnplacedStretch.cs` (run of barely heard syllables, last step of `LyricAligner.Align`); the status line names their lines through `Services/Audio/Lyrics/LyricUnplacedLines.cs`; the lyric row marks them in `UI/Controls/Layers/EventLayer.cs` (`LyricUnplacedMark`).
Minimum syllable length + distinct starts (25 ms, #1041): `Core/Domain/Vocals/VocalTiming.cs` (`Normalize` in both RS vocals XML writers, `EnforceMinimum` through `Services/Audio/Lyrics/LyricMinimumTiming.cs`, the LAST step of `LyricAutoSyncService.BuildPhrases`).
Unhyphenated words -> syllables: `Analysis/Lyrics/Syllables/` (`LyricSheetSyllabifier`, `LyricSyllabifier`, `KanaMoraSplitter`, `RomajiMoraSplitter`); `Lyrics/LyricSyllableVowelSnap` (vowel-frame onsets); `Lyrics/LyricHomoglyphs` (look-alike Cyrillic/Greek -> Latin, in `LyricSheetParser.Parse`). Lyric characters for the game: `Services/Parsing/Xml/Vocals/RsLyricText` (inside `RsVocalLyricEncoding.Encode`, both vocal files).
`Core/Domain/Vocals/LyricEvent.cs` stores confidence and reasons; native persistence
is `Services/Parsing/Rscp/LyricReviewSerialization.cs`. Editing clears them:
`Services/State/LyricMutationActions.cs` (`MoveLyricAction`, `ResizeLyricAction`,
`MarkLyricReviewedAction`).

Ignored Issues-tab warnings: `Services/Editing/Validation/FindingIgnores.cs` (the match),
`Services/Parsing/Rscp/RscpIgnoredFindings.cs` (`dcIgnoredFindings`, with the optional `by` / `at`), `Services/State/SetIgnoredFindingsAction.cs`.
Who ignored a finding and when: `IgnoredFinding.By` / `At` (not part of the match), shown on the v3 Issues area's ignored
lines (`IssuesV3ViewModel`). The rules DLC Builder also checks, which export readiness warns about when ignored:
`Services/Editing/Validation/DlcBuilderAlsoChecks.cs` (the one list; `InspectorIssuesViewModel.DlcBuilderIgnored`).

Stem timing: `Services/Audio/Lyrics/VocalStemLocator.cs` resolves the declared vocal
role through `Services/Audio/StemSeparation/StemFolderProbe.cs`; the shared duration
guard is `Services/Audio/StemSeparation/StemTimeBase.cs`. Lyric sync and
`Services/Editing/Tempo/RecordingAlignment/RecordingAlignmentAudio.cs` use it before
trusting stem timestamps (see [services/lyric-autosync.md](services/lyric-autosync.md)).

Place section / Place phrase keys (#1457): `Presentation/Screens/Dialogs/PlaceMarkerViewModel.cs`
(contract `IPlaceMarkerScreen`, view `UI/Views/Dialogs/PlaceMarkerDialogView.axaml`), placement and naming
`Services/Editing/Events/PhraseMarkerEdits.cs`, the repeat-last stamp `SectionStampKey.cs`
([ui/editor-input.md](ui/editor-input.md) § Section and phrase keys).

Manual lyric placement and inline text: `UI/Input/Tools/EventInteractionTool.cs`
opens `Presentation/Screens/Dialogs/LyricInlineEditorViewModel.cs` through
`InlineEditViewModel`; `UI/Views/Editor/InlineEditOverlayView.axaml` hosts the draft.
Placement joins a spanning line or adds one and commits text in one Retain undo step.
The row's clicks, multi-selection and group drag: `UI/Input/Tools/LyricRowInteraction.cs`
(`LyricRowSelection`, `EventInteractionGestures/LyricGroupDrag.cs`, #1446).

Lyric spacing: `Services/Editing/Lyrics/LyricPhraseSpacing.cs` uses note minimum
distance for chart sync, lyric import, drag and wheel. `LyricsInspectorViewModel`
closes gaps in the active track as one history step. The Lyrics tab's review list
is `UI/ViewModels/Editor/LyricSyllableList.cs` (`LyricsInspectorViewModel.Syllables`);
the Song tab's starting-tone chooser is `UI/ViewModels/Editor/StartingToneChoice.cs`
(`Services/Editing/Tones/SetStartingToneAction.cs`); the song's own details are edited only in File ▸ Song
metadata… (#1104). The Riff library's live "Pastes at" / selection
readouts are `UI/ViewModels/Editor/RiffPasteReadouts.cs`, its row stamp
`UI/Converters/RiffLengthConverter.cs`.

Vocal line boundaries: `Services/State/SetLyricPhraseEndAction.cs` joins/splits
containers for `UI/ViewModels/Editor/LyricsInspectorViewModel.cs` (Phrase end
toggle + keybind). `Services/Parsing/Rscp/RscpVocalsParser.cs` normalizes end flags AFTER
restoring explicit phrase containers; see [ui/misc-surfaces/inspector-editing.md](ui/misc-surfaces/inspector-editing.md).

Vocal placeholder insertion: `DotCharter.Services/Editing/Maintenance/VocalInsertion.cs`
builds the single undo action for the lyric, phrase span and end flags;
`ChordEditingMaintenance.cs` keeps the playhead/status facade.
`RefretRun.cs` runs one refret pass over a copy of the live arrangement; `GpSidecarFinish.cs` attaches a GP5 second-voice sidecar for `GpLegacyImporter`.
Arrangements ▸ Convert tuning (#1586): the pure `Services/Editing/Arrangements/TuningConversionService.cs` (a copy in another tuning or string count: `TuningConversionRun` picks each measure's octave and the first placement, `TuningPlacement` the strings, `TuningTemplateMap` the new chord templates, then `IRefretService.RefretRange` per run of moved notes; report types in `TuningConversionReport.cs`), its undo step `ArrangementTuningConversionCommand.cs`, the menu rows `Presentation/Screens/Editor/ConvertTuningMenu.cs` (on `ShellDialogsViewModel.ConvertTuning`, report shown in the text-document dialog) and the MCP step `convertArrangementTuning` (`ConvertArrangementTuningStepPlanner` in `Proposals/ArrangementStepPlanners.cs`).
Chart maintenance is six feature services, each with its own interface and DI singleton (#1666):
`TempoMapMaintenance` (also `IProjectSilencePadding`), `ChartGenerationMaintenance`, `PowerToolMaintenance`,
`ExportFixMaintenance` (the export fixes), `ChordEditingMaintenance` (takes `IChordNamingPolicy`) and
`StructureMaintenance`; their one-undo-step snapshot actions live in `ChartSnapshotUndo.cs`.
`ChartMaintenanceSet` (`ChartMaintenanceSet.cs`) holds all six side by side for `MainWindowViewModel`; the
test harnesses use `TestMaintenance.Create` (tests only); new code takes the one service it needs. The insertion
factory is 1,497 bytes; `NormalizeLyricEndsAction.cs` (920 bytes) normalizes
the resulting collection inside the same undo step and restores the old flags on undo.

Level-generation history: `DotCharter.Services/Editing/Improvement/GeneratedLevelOwners.cs`
keeps working difficulty-slot owners across the generator and publishes its independent values
through them (`GeneratedLevelOwners.Apply`); the value generator remains independent of history.

Structure and polish: `DotCharter.Services/Editing/Structure/StructureMarkerMerge.cs`
merges markers from both stores and counts solo metadata changes;
`Editing/Improvement/ImprovementSpacing.cs` counts spacing/compatibility edits
for `ChartImprovementService` and the Fix chart preview/apply path.
The maintenance partials total 95,491 bytes excluding CR (2026-11-13).

`AmpFxRigViewModel` (`DotCharter.Tone.UI/ViewModels/PlayMode/`) is one file since #1762 (60,914 bytes; it was four partials, 89 KiB). It keeps the bindings and orchestration; the board's lane fold is `RigBoardFold` (segments, lanes, the shared `ReconcileItems` diff), the gear palette is `RigGearCatalog` (chips, groups, badges, stars, `PairTiles`), the segment types are in `RigBoardSegment.cs` and the row types in `RigGearRows.cs`. Tests: `UI/RigBoardFoldTests`, `UI/RigGearCatalogTests`.

`RigDockUnit` spans eight partial files (60,214 normalized bytes, root 22,981 bytes; 2026-11-14). Its capture-column row is the separate `DotCharter.Tone.UI/ViewModels/PlayMode/RigCaptureRow.cs` collaborator; it follows its target parameter to refresh every selection mark. The shrink-only partial ceiling is 59 KiB in `SplitTypePartialRatchetTests`.

Tonelab preview ownership: `DotCharter.Tone/Audio/Tonelab/TonelabPreviewOwnership.cs` orders
pending/accepted preview writers, final-owner restore and offline lease lifetime; audio
routing begins only after acceptance. Details in [services/tonelab-bridge.md](services/tonelab-bridge.md).

Tonelab test clocks and identity reservations: `DotCharter.Tone/Audio/Tonelab/TonelabSession.cs`
(`TimeProvider` forwarded to the pipe client), `TonelabGameLauncher.cs` (`ExitWatch`),
and `DotCharter.Tests/Audio/Tonelab/TonelabMockIdentity.cs` (`Reserve`); details in
[services/tonelab-bridge.md](services/tonelab-bridge.md).

Display spelling: `Core/Labels/TuningDisplayNames` derives string and pitch labels
from arrangement offsets relative to instrument standard; persisted names remain
`TuningUtilities.GetTuningNames`. The inspector and Chord panel share
`ChordTemplateEditorViewModel.DisplayStringInputs` and `AdjacentStringInput`.

## Never Read these whole

A single `Read` of any of these costs more context than the entire task usually
needs. Grep them, or read a slice.

| File | Size | Instead |
|---|---|---|
| `DotCharter.Localization/Resources.resx` | 780,520 bytes (2026-11-18) | 6,421 keys. Grep for the key: `grep -n 'name="Menu_Export' Resources.resx`. Never Read. |
| `DotCharter.Localization/Resources.de-DE.resx` | 822,878 bytes (2026-11-18) | Same. |
| `DotCharter.Localization/Resources.ja-JP.resx` | 902,744 bytes (2026-11-18) | Same. All THREE files must stay in sync — grep all three, edit all three. ja-JP is the biggest on disk because kana and kanji cost three UTF-8 bytes each; size order is never the check, the check is that all three carry the same key NAMES. |
| `DotCharter.Services/Export/Sng/SngFromDomainMapper.cs` | 65,031 bytes (2026-12-08) | The note masks are `Export/Sng/SngNoteMasks.cs`. Grep the conversion method and read a slice. Shared XML/SNG phrase policy is `Export/Rocksmith/RsPhraseExportData.cs`; shared song length is `Export/Rocksmith/RsSongLength.cs`. |
| `JuceSharp/.../dsp/cores/dcdsp_cab_irs.h` | 825.9 KiB (845,707 bytes) | Generated impulse-response float tables. **Zero logic.** Never open. |
| `JuceSharp/.../dsp/cores/dcdsp_acoustic_irs.h` | 95.3 KiB (97,604 bytes) | Same. |
| `DotCharter.UI/Views/PlayMode/PlayModeView.axaml` | 14.5 KiB (14,850 bytes) / 239 lines (2026-11-13; LF) — the SURFACE the Play Mode screens share: the backdrop, each screen declared under its gate, the pause/fail frozen frames, the rig overlay (`RigScreenRoot`, hosting `AmpFxRigView.axaml`) and the deferred hosts. Its style grammar is `Views/PlayMode/PlayModeStyles.axaml`; the screens' ControlThemes are `PlayModeThemes.axaml`, merged by each view that wears one | **Every screen is its own view in `Views/PlayMode/Screens/`** (#294): `LaunchScreenView` (`StartScreenRoot`), `SongSelectView` + `SongSelectDetailRailView`, `GetReadyView` (`TuningCheckScreenRoot`) + `GetReadyCentreView`, `CountdownView`, `PlayingView`, `PauseMenuView`, `FailedView`, `ResultsView` (owns the reveal), `GameplaySettingsView` + one `GameSettings*View` per section pane. Grep the `x:Name` across `Views/PlayMode/`, then read ±100 lines. A screen's names are in its view's namescope — `FindControl` on `PlayModeView` reaches none. **Five screens are `ContentTemplate` bodies under a `ContentControl` host** (`PlayModeView.DeferredScreenHostNames`: settings modal, Get Ready, Pause, Song Select, Results — #648), not constructed before the first frame; the code-behind reaches Song Select and Results through `PlayModeView.SongSelect` / `Results`, lookups that build the body on demand; the rig VIEW is one too (`RigScreenHost`, #194). Features removed 2026-09-19 (History, Trends, Progress hub, Statistics, Calendar, LAN Scoreboard) restore from tag `pre-cut-2026-09`. |
| `DotCharter.Tone.UI/Views/PlayMode/AmpFxRigView.axaml` | 135.9 KiB (139,143 bytes) / 1,655 lines (2026-11-13) — the gear tile and the split region's lane are `RigGearTileTemplate.axaml` / `RigBoardLaneTemplate.axaml`; the rig's own style rules (descendant selectors, Path / Panel marks) are `AmpFxRigStyles.axaml`, `StyleInclude`d first in its Styles (#242). `RigTonesView`'s NAM capture rows are `RigNamRowTemplates.axaml` | Same. The Amp & FX rig, its OWN view since v0.43 so the chart editor's overlay can host it too. **Two top-level bodies share row 1 of `RigScreenRoot` and are mutually exclusive by `IsTonesMode`: `RigFlatBody` (the stage + gear bar in `RigWorkspace`, and the routing map — `RigSignalStrip` wraps its routing rail and `RigBoard`) and `RigTonesMode`, which is ONE `RigTonesView` element (`Views/PlayMode/RigTonesView.axaml`). Its names live in THAT file and its own name scope: `FindControl` from the rig view does not reach them. Grep the `x:Name` and know which file you are in.** |
| Any other `.axaml` view or style under DotCharter.UI, and the tone-rig HTML prototype outside the repo (E:\…\amp-rig-texture-pack\tone-rig\) | 0.6–135.9 KiB each for tracked production markup; measure the external prototype before reading | **Never `cat` or Read one whole.** Grep the `x:Name`, the style class or the CSS selector first, then Read with offset/limit around the hit. |
| `DotCharter.Tone.UI/Views/PlayMode/RigModuleEditorView.axaml` | 13.7 KiB (14,036 bytes) host (the family views are `Views/PlayMode/RigEditors/*.axaml`, picked by `RigEditorTemplateSelector`) | Selected module controls extracted from the rig screen. Root data type `RigDockUnit`; primary/secondary knob projections, model/file/capture/lyrics surfaces, cabinet slots, and hosted `RigPerformanceControlsView`, `RigControlAssignmentView`, `RigMidiControlsView` and `RigNodeMetersView` (which hosts `RigNodeSpectrumView` when its view model has a `Spectrum`). Source guards must follow their own data contexts. |
| `DotCharter.Tone/Audio/Dsp/Tones/tone_gear_data.json` | 143.9 KiB (147,353 bytes) / 1 line (2026-11-13) | Gear catalogue snapshot, **on ONE line** — a slice read is useless. Query it in code. |
| `DotCharter.UI/NamCaptures/*.nam` | 63.7–804.9 KiB | 63 binary neural captures. Never open. |

## Rig, media and practice-history decision owners

Host reconfiguration (#570): `DotCharter.Tone/Audio/Engine/MediaRebuildRecovery.cs`
retains failed rebuild media intent; `DotCharter.Tone/Audio/Vst/VstInputOrder.cs`
replays effect attachment order; `DotCharter.Tone/Audio/Vst/VstChainWork.cs` rejects
obsolete workers after gate admission. Covered by
`DotCharter.Tests/Services/Audio/HostReconfigurationTests.cs`.

| Owner | Pure decisions | Literal state/event table |
|---|---|---|
| `DotCharter.Tone/Audio/Dsp/ToneSessionService.cs` | `DotCharter.Tone/Audio/Dsp/RigPersistenceAuthority.cs`: read/application authority, persisted signature certificate and pending publication; full incomplete rigs stay in the store's serialized `RecoveryRigs` map (`SetRigWithRecovery` / `GetRecoveryRig`) when replaced | `DotCharter.Tests/Audio/Dsp/RigPersistenceAuthorityTests.cs` (36 states x 15 events) |
| `DotCharter.Services/Session/AudioSessionNotifications.cs` | Queued native-clear notifications belong to the project; master waveform notifications also validate the current audio generation | `DotCharter.Tests/Services/Session/ProjectSessionAttachAudioTests.Merge.cs` |
| `DotCharter.Tone/Audio/Engine/MasterMediaPlayer.cs` | `DotCharter.Tone/Audio/Engine/MediaSourceOwnership.cs`: logical published source, queued take candidate and restoration, independent of native source lifetime; I/O remains in `MediaSourceSwap` | `DotCharter.Tests/Services/Audio/MediaSourceOwnershipTests.cs` (31 partitions x 10 events) |
| `DotCharter.Services/Audio/LivePlay/PracticeProfileService.cs` | `DotCharter.Services/Audio/LivePlay/PracticeHistoryTrim.cs`: keep the new recording and protected history; evict only older ordinary sessions | `DotCharter.Tests/Services/Audio/LivePlay/PracticeHistoryTrimTests.cs` (5 protected counts x 2 new-run flags x 2 ordinary-history states) |

## Split types: open the SIBLING, not the root

v0.44 split the nine most-opened types into partial files (seven then, two more since). **Every
partial opens with a one-line `//` header saying what it holds** — `head -1` the candidates,
or just `ls`, and open the ONE you need. Do not read the root to find your way.

**`Infrastructure/SplitTypePartialRatchetTests` is the source of the numbers.** Its
table lists EVERY product type split across three or more partials (the rows here
`RigSampler`, `JuceDspChainService`), each with its exact file set, a ceiling on the
class total and the reason it is still split. The set may only shrink, the ceiling
may only go down, every listed file must open with its `//` header, and a type that
reaches three partials without an entry fails the gate.

`Services/Audio/Coordination/RsToneSummaryBuilder.cs` builds the resolved-tone badge and
conversion-note totals for package playback and project preview. The coordinator keeps
request generations and publication under its prepare gate; only the current request publishes.

`RsTonePlaybackCoordinator` is one file (#1763); its jobs live in collaborators beside it under
`Services/Audio/Coordination/`: `RsToneBoardKeeper` (the player's board snapshot, the
generation-checked restore, the apply gate, and the replay of the driving tone on engine
rebuild), `RsToneApplyQueue` (the latest-wins apply worker), `RsToneDefinitionConverter`
(tone JSON to keyed presets), `RsToneSongEditOverlay` (saved song-tone edits over the package
conversions), `RsToneArrangementTones` (schedule, referenced keys, key spelling),
`RsToneGlidePlan` (the levelling glide's steps) and `RsToneSongPreference` (the per-song tone choice).

The "class total" column is the real size of the type — the summed size of the
files that declare it, CR bytes not counted, as that test measures it: partials
make a file small, they do not make a class small. If you are about to add to one
of these, that total is what you are adding to.

| Type | Root (on disk) | Files | Class total (CR-excluded; 2026-11-13; ceiling in `SplitTypePartialRatchetTests`) | Where to look |
|---|---|---|---|---|
| `DotCharter.Rendering/Data/FrameSnapshot` (split #1766) | 16.7 KiB (17,140 bytes) | 1 (+9 collaborators) | 16.7 KiB (17,140 bytes); with collaborators 84.1 KiB (86,102 bytes) | **Not a partial: the per-frame data plus `Update`, which hands each job to a collaborator built once with the snapshot.** `SnapshotWindowBuilder` (visible window, link landings, technique origins; `FrameSnapshot.BuildSnapshot` / `CollectLinkTargets` forward to it), `SnapshotSoundProjector` (notes, chords, bends), `LinkedTailJoiner` (`JoinLinkedTails`), `SnapshotEventProjector` (events, tones, lyrics, active tone), `ChordTemplateProjector` (latched template table, `FindTemplate`), `SnapshotTimelineProjector` (anchors, beats, hand shapes), `ShowlightProjector` (showlights, chip); shared `SnapshotPositionCache` and `SnapshotSelectionSets`. Each has its own tests in `DotCharter.Tests/Rendering/SnapshotProjection/`; `FrameSnapshotPerfGateTests` pins zero allocation per warm frame. |
| `ViewModels/PlayMode/PlayModeViewModel` | 26.8 KiB (27,433 bytes) | 1 (+ collaborators) | 26.8 KiB (27,433 bytes) | **Not a partial (#1756): builds and wires its collaborators.** Which screen is up is `PlayModeNavigator`; the front door, its detail rail and the song opening are `LaunchScreenViewModel`; the run's setup and Get Ready screen are `GetReadyViewModel`; the countdown, run start, count-in and end watch are `RunStarter`; pause, exits, results, navigation and the Esc walk are `RunController` (`DotCharter.Presentation/Screens/PlayMode/`, with `RunSideEffects`, `InputSignalProbe` and the seams `IRunShell`, `IRunPlayback`, `ILiveRun`, `IRunMeters`, `IPlayModeOverlay`) |
| `DotCharter.Tone/Audio/JuceAudioPlaybackService` (moved from Services 2026-09-26) | 74.8 KiB (76,601 bytes) | 1 (+ collaborators) | 74.8 KiB (76,601 bytes) | **Not a partial since #1755.** The root (⚠ `ReplaceEngineGated` — orchestrates the whole rebuild across media and stems, and calls `Vst/PluginHost` for the plug-ins' teardown, sandbox re-arm and reload; `RegisterEngineStateReplays` lists every piece of seat and master-bus state the host replays; `ApplyAudioConfiguration`, the config apply; media decode/publication, native activation and length reads are `Engine/MediaSourceSwap` with pure ownership decisions in `Engine/MediaSourceOwnership`, rebuild replay is `Engine/MediaRebuildReplay`, file waveforms are generated by `Engine/AudioWaveformGeneration`, VST capture/merge/restore is `Vst/VstRebuildState`), `Audio/Engine/MasterMediaPlayer` (the song source, its ownership and load generations, the media load and operation gates, the rebuild capture and re-open; tests reach it through the internal `Media` property), `Audio/Engine/TransportClock` (play/pause/stop/seek, the speed, the 4 ms position timer and its allocation-free tick, the latency-compensated playhead and the click scheduling; reports through the service's `RaisePositionChanged`), `Audio/Midi/RigMidiInput` (generation-checked rig MIDI controller input) and `Audio/Midi/ChartMidiPlayback` (the chart preview's edge and the MIDI flush) (#1755); `Audio/Vst/PluginHost` owns the guitar chain, the instrument VSTi, the sandbox, `_vstGate` and the rebuild's plug-in steps (`RunEngineSwap`, `TearDownForEngineSwap`, `ReloadAfterEngineSwap`, `RunTeardown`), and `Audio/Midi/ChartMidiRoute` owns the chart MIDI sink, the WinMM device, the program and its gate (#1755); the root file holds the one-line forwards (devices, watchdog, live input, mixer, EQ, stems, `IReampEngine`, `IChartSynthEngine`) (#1755). **Engine-state clusters are collaborators (#838, #387, #696)**, owned by the root and handed the engine through a getter; `Audio/Engine/AudioEngineHost` owns the engine slot, its active config, the playback gate and the engine-config gate (`RunConfigGated`), the create-with-fallback ladder (`BuildEngineAttempts`), the in-place reconfigure and the ordered `EngineStateReplay` lists (`AddSeatState`/`AddMasterBusState`, `ReplaySeatState`/`ReplayAll`, each guarded on its own) (#1755); sandbox lifecycle and recovery share the service's sandbox/VST gates: `Audio/Diagnostics/AudioHealthMonitor` (the dropout/heartbeat log thread), `Audio/AudioDeviceProbeBuilder` (the device watchdog's probe: liveness, presence, the thinned scan, device-list changes), `Audio/ChartSynth/ChartSynthEngineDriver` (the chart synth's request, its push chain and its rebuild replay `ReplayTo`, behind the injectable `IChartSynthBackend` and its native adapter) `Audio/Reamp/ReampTakes` (the per-seat take and `ReplayTakesTo`), the stateless `Audio/Engine/EngineConfigPolicy` (device ids, mirror name, in-place reconfigure, neural-amp check), `Audio/Engine/WasapiDeviceLabels` (WASAPI mode labels and their parse), `Audio/Vst/VstPluginScanner` (the VST3 folder scan) and `Audio/Vst/VstPluginFacts` (editor bring-to-front, instrument latency, Ample path check) (#1686), `Audio/Vst/GuitarVstChain` (the in-process guitar chain: live slots, seat/bypass intent, order, the queued request and its generation; snapshotted and requeued by the rebuild) and `Audio/Vst/Sandbox/VstSandboxHosting` (the four seats, sandbox chain edits, editor/bypass messages, crash reports and per-seat rebuild) (#1686), `Audio/Engine/AudioDeviceCatalog` (device lists, channel counts, process priority and RigConfig → `JuceEngineConfig`), `Audio/Engine/StemPlayer` (the stem set, its user mix, the master-mute flag, the stem load gate, rebuild snapshot/restore) and `Audio/Engine/MasterBusMixer` (master/input/monitor gains and the three filters; `WriteGainsTo`/`WriteFiltersTo` serve live changes and the rebuild replay) (#1755), `Audio/Engine/MasterBusOutputs` (the streaming mirror and master limiter, replayed by `RegisterEngineStateReplays`) and `Audio/Engine/DeviceRateRequests` (the neural-amp and external-insert in-place rate requests, under the host's config gate) (#1686), and `Audio/Midi/ChartMidiPreview` (the chart MIDI preview: scan cursors, note lengths, Ample articulations and the scheduler) and `Audio/Equalizer/MasterBusEq` (the master-bus EQ section, `PushEqTo` and `WriteEqBands`; replayed by `RegisterEngineStateReplays`), `Audio/AudioDeviceWatchdog` (the watchdog timer and tick, loss, in-place reopen and recovery rebuild, behind an `AudioDeviceWatchdogLink`) and `Audio/Engine/LiveInputRouting` (live-input capture reads and the ABI v28 per-player routing state with its one write `WriteRoutingTo`; replayed by `ReplayTo` from `RegisterEngineStateReplays`) (#1755), and `Audio/Vst/Sandbox/VstSandboxSeat` (one child and live/desired slot state per seat, lazy start/teardown and rebuild re-arm), each with its own `VstSandboxRecovery` (crash budget, restart attempts, state sync and health timer behind a `VstSandboxRecoveryLink`; the service keeps `_sandboxGate`/`_vstGate`); the source lints read them with the partials through `DotCharter.Tests/Services/Audio/PlaybackServiceSourceFiles.cs`. `.Sandbox` / `.VstChain` keep the hosting mode switch, the instrument VST and its MIDI sink and forward the rest to those two; `VstSandboxChainEdit` and `VstSandboxShutdown` own independent seat edits and group teardown. The stateless `Engine/PlayheadReadback` owns the audible-position readback, speed-scaled latency conversion and cached native latency readout; the service retains the clocks and cache. The position timer lives in `Engine/TransportClock`: grep `_positionTimer = new Timer`. MIDI connection lifetime state lives in `Midi/RigMidiInput`. |
| `ViewModels/Editor/LivePlayViewModel` | one file, no partials (#1759) | 1 | - | **Redesigned into collaborators, each with one job:** `Presentation/Screens/Editor/LivePlayJudgingSettings` (the nine judging switches, config-backed; `LivePlay.Judging.*`), `LivePlayScoreboard` (score, streak, verdict, timing cue, profile bests; `LivePlay.Scoreboard.*`), `PracticeLoopController` (A/B loop, riff repeater, resume rewind, count-in and pass readouts; `LivePlay.Loops.*`), `DetectionMonitorViewModel` (log, string-confidence strip, missed list; `LivePlay.Monitor.*`); in `DotCharter.Services/Audio/LivePlay/`: `LiveLatencyCalibrator` (offset per device, clap calibration, run refinement), `LivePlayTickWorker` (the worker tick: capture, analyzer, CQT, judging funnel, completion clock; allocation-free, never raises PropertyChanged; owns `FeedbackEvents`/`ResolvedThroughMs`), `LivePlayRun` (start/stop, profile, take and replay, ladder restore, report). The session reaches them through narrow interfaces (`ILiveJudgingSession`, `ILiveRunSession`, `IPracticeLoopSession`); the app's meters and archive through `ILiveRunMeters`/`ILiveRunArchive`. The root keeps `IsActive`, the analyzer lifetime, calibration status and the one UI-thread `ApplyTickUiState` hop. `LivePlayTickUiState`, `LivePlayFeedbackEvent` and `LiveDetectionEntry` live in Services; `LiveStringConfidenceViewModel` in Presentation. Earlier extractions: `LiveTuningDriftMonitor`, `LivePlayMetersViewModel`, `LivePlayRunArchive`, `FirstNoteCountInSchedule`, `LiveInputSignalWatch`, `LiveEventClockMapper`, `LivePlayProfileRecorder`, `LiveMonitorText`, `LivePassReport`. |
| `Views/MainWindow` (code-behind) | 34.5 KiB (35,338 bytes) | 4 | 69.8 KiB (71,479 bytes) | `.Input` `.Docking` `.WindowChrome` (what `WindowState` drives: fullscreen, the maximize glyph, UI scale). **The window CHROME is its own view since #654**: `Views/Shell/WindowChromeView` holds the title bar (`TitleBarRow`, with `MainMenuBarHost`), the back bar and the window caption, their move-drag strips and caption-button handlers; the window hosts it as `WindowChrome` in `TitleContentGrid` row 0 and reaches its rows as `WindowChrome.TitleBarRow` (its own namescope — `FindControl` on the window no longer finds them). The title bar's place switcher (Home / Library / Chart / Rig) is `Views/Shell/TitleBarPlacesView`, put in place by `WindowChromeView.PlaceTitleBarPlaces` over the pure `DotCharter.Presentation/Shared/TitleBarPlacesLayout.cs`; the Settings gear (`TitleSettings`) sits beside the window buttons. They replaced the left activity rail. Shell-MARKUP lints read `MainWindow.axaml` and the chrome view together through `DotCharter.Tests/Infrastructure/MainWindowSource.cs`, which throws if either half goes missing. **Four of its partials are no longer partials**: each shared ZERO or ONE private field with its siblings and each is now a collaborator the window constructs in its ctor — `Views/Shell/MainWindowPrewarm.cs` (⚠ `PrewarmTopLevelViews` — load-bearing for the responsiveness budget; `DeferredChrome<T>` reaches the menu bar, toolbar and status rail, which since #194 are `ContentTemplate` bodies of `MainMenuBarHost` / `EditorToolbarHost` / `StatusBarHost`, like the rig's `ShellRigScreenHost`); `Views/Shell/MainWindowShellLayout.cs` (sheet rows, gameplay-presentation collapse/restore, and `ResetGameplayLayoutMemory`, the single reset entry for panel, dock-placement and geometry snapshots — NOT the same thing as `Layout/MainWindowLayoutController`, which owns the PERSISTED geometry); `Views/Shell/MainWindowCapture.cs` (the `PrintWindow` self-capture behind the pause backdrop and the pedalboard freeze-frame); `Views/Shell/MainWindowDiagnostics.cs` (the startup popup-transparency log line and the `DOTCHARTER_UI_AUTOPILOT` runs, among them `Views/Shell/ShellSwitchProbe.cs`, the shell-switch timing probe). **The 3D-preview and timeline pop-out windows** are `Views/Shell/MainWindowPopOuts.cs` too (both windows and the shutdown latch; `.Docking` keeps one-line forwarders for the XAML click handlers and passes the localized titles). Every floating window (those two pop-outs, Dock float windows through `DotCharterDockFactory.HostWindowCreated`) gets the interface scale and flow direction from `Views/Shell/FloatingWindowShell.cs`. Lints that read the shell source glob `Views/**/MainWindow*.cs` RECURSIVELY for that reason. |
| `App` (composition root) | 40.5 KiB (41,510 bytes) | 1 | 40.5 KiB (41,510 bytes) | One file since #1757: the registration slices and `AppShutdown` are static classes beside it. See the DI section below. |
| `ViewModels/Editor/InspectorViewModel` | 48.0 KiB (49,184 bytes) | 1 (+5 collaborators) | 48.0 KiB (49,184 bytes) | No partials since #1761: the hub of the tab view models, the selection it follows, the bend editors, the repeat verdict and the apply-to-all verbs. Its collaborators: `Inspector/InspectorSelectionState` (the Sound tab's kind, card matrix and summaries), `Inspector/SelectionIssuesFeed` (the 150 ms issue debounce over the `Presentation/Screens/Editor/Inspector/IDebounceTimer` seam, adapter `UI/Platform/DispatcherDebounceTimer`, and the selection's findings), `Presentation/Screens/Editor/Inspector/NoteReadouts` (the note's provenance badges) and `Services/Editing/Highway/SelectionMutationDispatcher` (one undo step per edit, to notes, chords or the ladder's rung). The pure rules are in `DotCharter.Services/Editing/Selection/` (#1761): `NoteFlagAgreement` / `NoteEnumAgreement` / `ChordFlagAgreement` (fold + apply-to-all), `TriState`, `SoundVibrato`, `StringMaskTargets`, `SelectionIssueHits` (the memoized findings filter). The tab view models come in one `InspectorTabs` record and the keyboard's "Apply to" reach is registered without an inspector, both in `DotCharter.UI/InspectorComposition.cs`. **Being split into collaborators**, one cluster per change, each a DI singleton under `ViewModels/Editor/Inspector/` exposed as a property and bound through it: the Notes tab's annotations are `AnnotationsInspectorViewModel` (`Inspector.Annotations`); the FEHLER tab's export readiness is `ExportReadinessViewModel` (`Inspector.ExportReadiness`); the Span card and the rebind warning are `HandShapeEditorViewModel` (`Inspector.HandShapeEditor`, tied back by its `Synced` event); the mask verbs and keyboard readouts are `StringMaskViewModel` (`Inspector.StringMask`); the Issues tab — validation, severity groups, jump / auto-fix, the easier-levels toggle, its fix menu `IssueFixViewModel` (#618) and its AI row `IssueAiViewModel` (#803) — is `InspectorIssuesViewModel` (`Inspector.Issues`, #659, 24 KiB (24,170 bytes), tied back by the narrow `IInspectorIssuesHost` the inspector implements); the Issues tab's section rail (#511: Findings / Whole project / Editor on Fire) is `IssuesSectionsViewModel` (`Inspector.IssuesSections`); what leaving and opening a tab does (the Lyrics draft committed on leaving, the hidden tabs caught up on opening) is `InspectorTabActivation` (a plain class the inspector builds, not DI); the Note pages' staged edits and their one-node Apply (#751; off by default since #805, which writes each edit at once — Settings ▸ Editor turns the Apply step on) are `InspectorStagedEdits` (`Inspector.StagedEdits`, a plain class; its "still in the project" index is `Inspector/ProjectSoundIndex`); the Note pages bound to it — Placement, Selection, note and chord Technique, Bends (`StagedBendsViewModel`), and the footer's Apply / review / leave guard — are `InspectorStagedPages` (`Inspector.Staged`, a plain class; one view model per page under `Inspector/Staged*ViewModel.cs`); the Note footer's playhead time is `InspectorPlayheadClock` (`Inspector.Clock`, a plain sub-VM); the Sound tab's section rail (#601) is `SoundSectionsViewModel` (`Inspector.Sections`) and its next task with nothing selected `SoundNextTaskViewModel` (`Inspector.NextTask`), both plain sub-VMs, not DI; the Library page's searchable template list is `ChordLibraryViewModel` (`Inspector.Library`) and the Findings page is `SelectionFindingsViewModel` (`Inspector.Findings`), plain collaborators (#751 P5). The Note queue (`SoundQueueViewModel`) derives chord work through `DotCharter.Services/Editing/ChordWorkEligibility.cs`, sharing the export projection and the fingering validator's rule; its counts feed the card and unnamed row. Map, what stayed and why, scope ceiling: [ui/misc-surfaces.md](ui/misc-surfaces.md). |
| `DotCharter.Tone.UI/ViewModels/PlayMode/PedalboardViewModel` (moved from UI 2026-09-26) | 61.1 KiB (62,538 bytes) | 1 (+3 files of other types) | 61.1 KiB (62,538 bytes); with `.Node` `.Params` `.BoardColumns` 150.2 KiB (153,854 bytes) | `.Node` (one pedal card) `.Params` `.BoardColumns` (other types). **No partial of the class is left (#1760)**; it keeps the bindings and orchestration over collaborators: undo history, scenes and spillover in `Logic/` (`RigEditHistory`, `RigSceneController` over `IRigSceneHost`, `RigSpilloverSetting`); beside it in `ViewModels/PlayMode/`: `RigChainEditor` (add / duplicate / replace / remove + undo-remove / reorder / drop-to-row, the unit clipboard, over `IRigChainEditHost`), `RigRoutingEditor` (serial / split toolbar), `RigCompareSwitch` (A/B slots), `RigCaptureLibraryIndex` (capture manifests + library choices), `RigNeuralAmpStatusPoll` (bounded namamp badge poll), `RigSeatRoster` (seat list; the repoint stays in the root) and `RigMidiControlRouter` (scene CC / knob CCs / program changes over `IRigMidiTarget`). The root forwards every bound name (`RemoveCommand`, `IsRoutingSerial`, `CompareSlotLabel`, `Seats`, …). **Owned collaborators are declared in the ROOT**: `RigTuner`, `Workspace` (`RigWorkspaceViewModel`, the persisted workspace height — bind `Rig.Workspace.Height`), `Setlists`, `Controls` (shared macro bank), `Tempo` (live delay BPM/tap), `ModuleMeters` / `OutputMeters`. Pinned by `Infrastructure/SourceFileSizeBudgetTests` and `UiViewModelGrowthRatchetTests`; see [ui/pedalboard.md](ui/pedalboard.md). |
| `DotCharter.Services/Audio/LivePlay/LiveNoteMatcher` (split 2026-10-11, #650) | 50.6 KiB (51,809 bytes) | 1 | 50.6 KiB (51,809 bytes) | **Not a partial: three collaborators beside it.** `LiveTechniqueChecks` holds the credited hits whose bend/slide/vibrato the pitch-contour judge (`TechniqueContourJudge`, pure; the contour is `LiveCqtVerifier.JudgeTechnique`) has still to rule on (#645). `LiveExpectedTimeline` BUILDS the expected sounds (`Build` from one level or a per-phrase selector, `BuildPhraseSpans`, `LevelIndexFor`, `AppendLevelRegion`, the template-resolved `ChordShape`); the static `LivePitchAcceptance` holds the pure pitch rules (`Accepts`, `SoundingMidi`, `HarmonicOvertoneSemis`, `MaxBendSemis`, `NeedsTimbreEvidence`, `PitchIsUnreliable`). The matcher keeps run-time judging: `Load`/`Reload` and the reload carry-over, `Rewind*`, `AdvanceTo`, `Offer*`, `Verifies`, grading. Detail: [services/live-play.md](services/live-play.md). |

| `DotCharter.Tone/Audio/Dsp/RsToneConversion/RsToneConverter` (split #1758) | 7.3 KiB (7,505 bytes) | 1 (+9 collaborators) | 7.3 KiB (7,505 bytes); with collaborators 115.8 KiB (118,555 bytes) | **Not a partial: collaborators beside it.** The root keeps the entry points (`Convert`, `ConvertFilled`, `ConvertGear`) and the chain assembly (`AppendGear`: amp, cab + mic, `BuildEffect` routing by catalogue category, then the companion node). Each gear family is its own static class: `RsAmpMapper` (every amp the game ships becomes `rsamp`, its own soundbank chain, #88, with `RsAmpKnobCaveats`; the fallback `amp` for a key the game does not ship; `TrailingGainDb` and `AmpVoicingTrimDb`; per-amp trims are `RsAmpLevelTrims`), `RsCabMapper` (`cab` + `BuildCabMic`), `RsDriveMapper` (distortion/fuzz routing, the drive circuit models, treble booster, bit crusher), `RsTimeEffectMapper` (delay, BBD regen math, reverbs), `RsModulationMapper` (sweeps, rotary, tremolo, vibrato, ring mod, pitch, the chorus pedals through the install's curves `RsFlangerChorus`, #76), `RsDynamicsMapper` (compressors, limiter, multiband, Pedal_Compression and Bass_Pedal_MBComp on the install's curves, #167), `RsFilterMapper` (EQs incl. Rack_StudioEQ, wah, envelope, SVF, Pedal_LoFiFilter, Pedal_BassEmulator, the acoustic simulators incl. #73, and `BuildCompanion`). Shared: `RsKnobMath` (knob → param math, EQ band setters) and `RsParamMap` (clamped params + static pins). Output is pinned bit for bit by `RsToneConverterGoldenTests`. What every RS key becomes: [services/rs-tone-coverage.md](services/rs-tone-coverage.md) (generated). |
| `Controls/Sheet/SheetMusicView` (split #595, #655) | 55.3 KiB (56,677 bytes) | 1 (+2 collaborators) | 55.3 KiB (56,677 bytes); with collaborators 78.3 KiB (80,171 bytes) | **Not a partial: collaborators beside it.** `SheetMusicViewLayers.cs` holds the paint layers — `SheetCanvas` (the chunk canvas), the abstract `SheetOverlayLayer` (the overlays' page-mode state, `SetPageMode` / `SetMetrics`, `Scale` and the ONE `MeasureOverride`) with `CursorOverlay`, `SelectionOverlay` and `HoverOverlay` on it (each keeps only its own state and `Render`), and `SheetDrawOp`. `SheetMusicViewInput.cs` holds the gestures: the pointer handlers on the scroll content (press seeks + selects, drag scrubs at ~60 Hz, double-click inserts, move hovers) and `TryHandleKey` (digits type a fret through `FretDigitAccumulator`, +/− step the note value); `RefreshFretTarget` resets entry when selection, level or mask changes. It calls back into the view's `internal` `SeekToPointer` / `SelectAtPointer` / `UpdateHover` / `TryAddAtPointer`, which keep the hit-testing beside the render state. The pure lookups are `SheetHitIndex.cs`. Render reuse refreshes domain beat mappings; request cancellation and result ownership cover empty charts and refinement (#581), with `ISheetMusicRenderer` as the render boundary. Source lints read the set through `DotCharter.Tests/Infrastructure/SheetMusicViewSource.cs`, which throws on a missing or unlisted `SheetMusicView*.cs`. Rules: [ui/sheet-coordinators-theming.md](ui/sheet-coordinators-theming.md). |
| `Controls/Preview3DRenderDriver` (split #656) | 56.4 KiB (57,754 bytes) | 1 | 56.4 KiB (57,754 bytes); with drain 63.6 KiB (65,144 bytes) | **Not a partial: one collaborator beside it.** `LivePlayFeedbackDrain.cs` is the Live Play half of the snapshot staging: it drains `LivePlayViewModel.FeedbackEvents` into the staging `FrameSnapshot` once per frame and owns what outlives that frame — the `CrowdMeter`, the sticky EARLY/LATE direction and PERFECT/GREAT/GOOD tier (`TimingFlashMath.NextSticky`), the feedback `Seq` — and the `IsGrade` guard (a timing grade moves the cues only: no crowd verdict, no marker). Pure and allocation-free, pinned by `DotCharter.Tests/UI/LivePlayFeedbackDrainTests.cs`; the driver calls it once from `RunSnapshotUpdate` on the render thread (`Preview3DDriverWiringTests`). Source lints read the set through `DotCharter.Tests/Infrastructure/Preview3DRenderDriverSource.cs`, which throws on a missing or unlisted `Preview3DRenderDriver*.cs`. Rules: [ui/rendering-perf-detail.md](ui/rendering-perf-detail.md). |

**Splitting a file silently blinds any lint that locates source BY PATH.**
Thirty-three guards needed repointing in v0.44 and one exclusion would have
inverted. After any split, grep the test project for the old filename. Root
[AGENTS.md](../../AGENTS.md) carries the full rule.

## VST sandbox ownership

| Symbol | File | Responsibility |
|---|---|---|
| `VstSandboxChainEdit` | `DotCharter.Tone/Audio/Vst/Sandbox/VstSandboxChainEdit.cs` | Changed-seat and missing-slot planning, independent failures and cleanup, move-state handoff before unload and aggregate reporting |
| `VstSandboxLoadRejections` | `DotCharter.Tone/Audio/Vst/Sandbox/VstSandboxLoadRejections.cs` | Per-seat rejected/missing-file memory, cleared on entry changes; transport failures remain retryable |
| `VstSandboxShutdown` / `IVstSandboxStopWait` / `VstSandboxStopWait` | `DotCharter.Tone/Audio/Vst/Sandbox/VstSandboxShutdown.cs` | Request every quit before a single shared wait for dispose or mode switch off |
| `VstSandboxSeat` | `DotCharter.Tone/Audio/Vst/Sandbox/VstSandboxSeat.cs` | One child per seat: live slots, desired state, lazy start/teardown, heartbeat and bridge re-arm on rebuild |
| `IVstSandboxHost` | `DotCharter.Tone/Audio/Vst/Sandbox/IVstSandboxHost.cs` | Injectable child lifecycle and unique bridge names, extending `IVstSandboxChannel` |
| `VstSandboxRecovery` / `VstSandboxRecoveryLink` | `DotCharter.Tone/Audio/Vst/Sandbox/VstSandboxRecovery.cs` | Per-seat restart budget, stale-child checks, health timer and state capture/replay |
| `VstSandboxSeatIsolationTests` | `DotCharter.Tests/Services/Audio/VstSandbox/VstSandboxSeatIsolationTests.cs` | Start/unload failures, unchanged backoff/given-up seats and obsolete restart cancellation |
| `VstSandboxRetryStateTests` | `DotCharter.Tests/Services/Audio/VstSandbox/VstSandboxRetryStateTests.cs` | Same-chain retries, desired-state retention through health capture and source crashes during move unload |
| `VstSandboxRejectedLoadTests` | `DotCharter.Tests/Services/Audio/VstSandbox/VstSandboxRejectedLoadTests.cs` | Rejected/missing-only shutdown, unrelated edits and changed-path retries |
| `VstSandboxSeatStateTests` | `DotCharter.Tests/Services/Audio/VstSandbox/VstSandboxSeatStateTests.cs` | Move-state ordering/fallback and failed rebuild re-arm recovery |
| `VstSandboxShutdownTests` | `DotCharter.Tests/Services/Audio/VstSandbox/VstSandboxShutdownTests.cs` | Shared-bound shutdown and requested/unexpected fake exit semantics |
| `VstSandboxPerSeatTests` / `VstSandboxPerSeatFixture` | `DotCharter.Tests/Services/Audio/VstSandbox/VstSandboxPerSeatTests.cs`, `VstSandboxPerSeatFixture.cs` | Fake-child/engine tests of seat ownership, moves, recovery, rebuild and teardown |

## Chord-template panel collaborators (#398)

`ViewModels/Panels/ChordTemplateEditorViewModel` (42.5 KiB (43,555 bytes), one file, no `partial`) keeps the
bindable properties and commands and delegates to plain classes in the same folder. They reach
the panel only through `IChordEditSurface` / `IChordFingerSurface` (`IChordEditSurface.cs`) or
delegates, never the view model itself.

| Type | Owns |
|---|---|
| `ChordFingerDraftEditor` | finger draft: `SetFingerForStrings`, `SetFingerDraftForStrings`, `CommitPendingFingerEdits`, `SnapFretToNeck` |
| `ChordBoxEditHandler` | chord-box gestures: `ToggleNote`, `SetHoveredFret` (typing-run anchor `_fretRunNodeId`), `SetHoveredFinger`, `ClearString` |
| `ChordApplyScopeController` | `SelectedSounds`, `ThisSounds`, `CurrentScope`, `SwitchTargets` |
| `ChordFingeringBatch` | `GenerateAllFingerings`, `SaveAndNextFingering` (commit on the Apply-to rung, then advance only on success), `SelectNextMissingFingering`, `SeekToFirstUsage` |
| `ChordDisplayTemplates` | static: `Resolve` (template shown for a chord), `OverlayNotes` (hand-shape notes onto the rows) |

Tests: `ChordFingerDraftEditorTests` (collaborators over a fake surface) plus the unchanged `Chord*` panel tests.

## Chord shapes tab collaborators (#751)

`DotCharter.Presentation/Screens/Editor/ShapesPanelViewModel` (`IShapePanelScreen`; `.Verbs` holds the per-shape
verbs) keeps the list, the current shape and the Checked page's one confirmation bar, and delegates to plain classes
in the same folder:

| Type | Owns |
|---|---|
| `ShapePanelRowViewModel` | one list line and the Shape page's fields (name draft, No name, issue fix, verbs) |
| `ShapesBulkVerbs` | the ticked lines' bar: Edit together, Merge into one, Delete, Clear |
| `ShapesDragVerbs` | a line dragged onto another picks the merge |
| `ShapeUsesList` | the Uses page: the current shape's chords and hand shapes on the level on screen; a tick IS the selection (a chord and the hand shape covering it tick together), a press selects one use and seeks; `Next` for Next use; `Publish` (Split uses offered while a use stays behind on any level) |

View: `DotCharter.UI/Views/Editor/ShapesPanelView.axaml` (+ `Controls/ShapeRowsList`, `Controls/ShapeCardDrag`).
Pins (#1019): `ShapePins` owns a card's Pin grip and Pin all grips, over the pure
`Services/Editing/ChordShapes/GripPins`.
Tests: `ShapesPanelUsesTests`, `ShapesPanelInspectorTabTests` (a Uses tick keeps the tab), `ShapesPanelPinTests`, `GripPinsTests`, `Perf/ShapesPanel*UiPerfSmokeTests`.

## Style dictionaries: a CONTAINER plus a folder of parts

Five dictionaries became a thin container that `StyleInclude`s an ordered list of
parts in a folder named after it. **Edit the part; the container is only an
include list.**

| Container | Was | Now | Parts in |
|---|---|---|---|
| `Styles/Fire.axaml` | 240 KB | 54.5 KiB (55,794 bytes) | `Styles/Fire/` — 15 (the rig's six `FireRig*` parts hold ControlThemes only since #242; the rig's descendant and Path / Panel rules are view-scoped: `Views/PlayMode/AmpFxRigStyles.axaml`, `RigModuleEditorStyles.axaml`) |
| `Styles/Resources.axaml` | 87 KB | 1.9 KiB (1,985 bytes) | `Styles/Resources/` — 4 |
| `Views/Editor/InspectorStyles.axaml` | 85 KB | 7.1 KiB (7,281 bytes) | `Views/Editor/InspectorStyles/` — 4 (EQ module styles and the pre-D header / footer / card / disclosure classes deleted in #751 P9) |
| `Styles/FireTokens.axaml` | 73 KB | 8.3 KiB (8,483 bytes) | `Styles/FireTokens/` — 4 |
| `Views/Dialogs/DialogStyles.axaml` | 51 KB | 8.3 KiB (8,458 bytes) | `Views/Dialogs/DialogStyles/` — 4 (`GearPicker.axaml`: the Tone designer gear list card) |

**Include ORDER is load-bearing** — a later dictionary wins, so reordering the
include list silently changes which definition applies. `Perf/SplitStyleDictionaryUiPerfSmokeTests`
pins folder ↔ include-list agreement both ways and that every `x:Key` resolves
from a live control.

**A lint that parses one of these with `XDocument.Load` reads an empty
container and passes.** Three did. Use `Tests/Infrastructure/StyleFileText`
(`ReadWithIncludes` / `ElementsWithIncludes`), which follows the includes.

**The COLOUR tokens are a sixth dictionary and live in
`Styles/ColorTokens.axaml`**, merged into `App.axaml`'s `Application.Resources`
(and into `DotCharter.UI.Gallery/App.axaml`, so the gallery renders the
production palette). `ThemeService` writes `Application.Current.Resources[key]`,
which SHADOWS the merged entry — that is what keeps runtime theme switching
working across the split. Pinned by `UI/ThemeTokenDictionaryTests` and
`Perf/ThemeTokenOverrideUiPerfSmokeTests`.

**The screen gallery** — `DotCharter.UI.Gallery/` (assembly `DotCharter.Gallery`),
a standalone Avalonia host for UI screens on fake view models. Screen pages are
DERIVED from the screen catalog (`Pages/Screens/ScreenPages.cs`); only
non-screen pages are listed by hand in `Pages/<Area>/<Area>Pages.cs`. See
`DotCharter.UI.Gallery/AGENTS.md`.

**Screen and dialog machinery (the UI rewrite)** — one line per screen in
`DotCharter.UI/Views/Shell/ScreenCatalog.cs`; hosts `Views/Shell/ScreenHost.cs`
and `Views/Shell/DialogHost.cs`, registered by `Views/Shell/ScreenShellModule.cs`;
`INavigator` / `Navigator` / `BackStack` in `DotCharter.Presentation/Navigation/`,
`IDialogs` / `DialogStack` / `DialogsSlot` in `DotCharter.Presentation/Dialogs/`.
Golden screenshots: `DotCharter.Tests/Perf/ScreenGoldenUiPerfSmokeTests.cs`
(`Invoke-Gate.ps1 -Goldens`), store `DotCharter.Tests/Goldens/ui/`, tool
`tools/agent/Update-Goldens.ps1`. Design and deviations:
[ui/target-architecture.md](ui/target-architecture.md) §§ 3.4, 3.5, 5.1.

**Settings (the first surface on the rewrite)** — the shell
`DotCharter.UI/Views/Settings/SettingsShellView.axaml` over
`DotCharter.Presentation/Screens/Settings/SettingsShellViewModel.cs`, built into
`MainWindow`'s `SettingsHost` by `DotCharter.UI/Views/Settings/SettingsSurface.cs`;
its tabs shown by `DotCharter.UI/Views/Shell/ScreenTabHost.cs`. Every tab is a
screen: `<Tab>SettingsView.axaml` beside the shell, view models in
`DotCharter.Presentation/Screens/Settings/` (the old page and its adapter are
gone since 2026-09-22). Appearance drives the theme and the interface scale
through `DotCharter.Services/Infrastructure/Appearance/` (`IAppearanceTheme`,
`IInterfaceScale`; implemented in `DotCharter.UI/Platform/`). The one rail order, the
tabs each page draws and the groups a split tab moves to another page (`MovedGroups`):
`DotCharter.Presentation/Screens/Settings/SettingsRail.cs`; the rule that the top visible
group of a page has no rule above it: `DotCharter.UI/Views/Settings/SettingsFirstGroup.cs`; the keybind rows:
`KeybindRowCatalog.cs` beside it; the update verbs (manual check, Help-menu door,
startup check, staged-payload recovery): `DotCharter.Services/Update/UpdateCheckFlow.cs`.
`IAppUpdateService` is `Update/GitHubUpdateService.cs` (the release check and the
downloads), which forwards the install half (apply-block reasons, the archive
expansion, the staged-payload record, the updater launch) to `Update/UpdateInstaller.cs`.
The add-a-tab checklist: [ui/settings.md](ui/settings.md).
Harmony hints (#1582, #1583): D132 the bass against the guitar's chord `Services/Editing/Validation/Rules/BassAgainstChordRule.cs`, D133 notes outside the key `Rules/NoteOutsideKeyRule.cs`, both over `Services/Editing/Validation/Harmony/` (`SongHarmony`, `GuitarChords`, `KeyEstimator`, `MelodicLine`, `PitchClasses`); MCP reads them through `get_findings`.

Charting rules (#1391): the charter's own rules are APP settings, never project data:
`DotCharter.Services/Infrastructure/Configuration/ChartingRulesConfig.cs` (`AppConfig.ChartingRules`),
the page `Presentation/Screens/Settings/ChartingRulesSettingsViewModel.cs` + `Views/Settings/ChartingRulesSettingsView.axaml` (the checked rules) + `Views/Settings/ChartingRulesNotesSettingsView.axaml`
(the notes, `IChartingRulesNotesScreen`, drawn last on the page as the tab's `ISettingsTab.TrailingScreen`),
the checks (D118-D122) `Services/Editing/Validation/Rules/ChartingRulesRule.cs`, MCP `get_charting_rules` `DotCharter.Mcp/Tools/McpChartingRules.cs`.
Play Mode's settings window draws these same views, narrowed to curated rows:
the row lists are `DotCharter.Presentation/Screens/Settings/CuratedSettingsSections.cs`
(each tab's row filter is `ISettingsCuratedTab.ShowOnly`), the window's Save / Cancel /
Reset section is `CuratedSettingsViewModel.cs` beside it, its tabs come from
`DotCharter.UI/ViewModels/PlayMode/PlayModeSettingsTabs.cs`, and the markup is
`DotCharter.UI/Views/PlayMode/Screens/GameplaySettingsView.axaml` (#1095).

**The Library** — `DotCharter.UI/Views/Library/LibraryView.axaml` (+ `LibraryRowView`,
the rows' container template) bound to `Contracts/Library/ILibraryScreen` through
`DotCharter.UI/ViewModels/Panels/LibraryScreen.cs` (+ `LibraryScreenParts.cs`: rows,
columns, chips), an adapter over `SongBrowserViewModel`, which keeps the scan, the
filter pass, the covers and the load. Its filter, facet options, counts and orders
are the engine it shares with Song Select, `DotCharter.Presentation/Shared/Library/`
(`LibraryQuery`, `LibraryFacets`, `LibraryFilter`, `LibraryFacetOptions`,
`LibrarySort`, over `ILibrarySong`; table in [ui/song-browser.md](ui/song-browser.md)). Built into
`MainWindow`'s `SongBrowserHost` by `Views/Shell/MainWindowPrewarm.EnsureLibraryCreated`,
not a `ScreenHost`. Fake: `Presentation.Fakes/Library/FakeLibraryScreen.cs`. Rules:
[ui/song-browser.md](ui/song-browser.md). A library song's identity (`lib:<SongKey>`,
read-compatible with the older `psarc:`) is spelled only by
`Services/Library/LibrarySongIdentity.cs`; the index and its rows are
`Services/Library/Index/ILibraryIndex.cs` and `Services/Library/LibrarySongEntry.cs`; the scan is
`Services/Library/LibraryService.cs` over each `ILibraryPackageSource` (`.psarc`, `.dcsong`; #886).

**Screen contracts and fakes (the UI rewrite)** — contracts in
`DotCharter.Presentation/Contracts/<Area>/` (namespace
`DotCharter.Presentation.Contracts.<Area>`, e.g. `ISongSelectScreen`), fakes in
`DotCharter.Presentation.Fakes/<Area>/` (`FakeSongSelectScreen`, each with a
static `Variants` list of `FakeVariant<T>`); the views that bind them stay in
`DotCharter.UI/Views/PlayMode/Redesign/`. The UI never references the fakes.
Rules and their tests: `DotCharter.Presentation/AGENTS.md`; the design:
[ui/target-architecture.md](ui/target-architecture.md).

## Test harnesses

`Perf/PlayModeScreensUiPerfSmokeTests` (10.8 KiB (11,109 bytes) root, 10 files, 148.4 KiB (151,999 bytes) total) and
`Perf/DialogConstructionUiPerfSmokeTests` (15.9 KiB (16,282 bytes) root, 15 files, 169.5 KiB (173,613 bytes) total)
are each ONE partial class over topic files — open the sibling matching your
screen.

`Perf/UiSweep.cs` (102.1 KiB (104,522 bytes)) is deliberately NOT split: `UI/UiSweepCoverageTests`
reads it by path and asserts the text never writes `IsVisible`, so moving the
runner out would leave that guard passing vacuously over the remainder. Splitting
it requires widening that read to `Perf/UiSweep*.cs` in the SAME commit — and
reading [testing/ui-sweep.md](testing/ui-sweep.md) first.

## Standalone tools under `tools/`

Console projects in the solution that reference `DotCharter.Services` the way
the UI does. `AssemblyLayeringTests` is a hand-written table over the eight
LIBRARY assemblies and does not enumerate the solution, so a tool is not a
subject of it — do not add a row there for one.

| Tool | Entry point | What it is |
|---|---|---|
| `tools/rig-dataset/DotCharter.Tools.RigDataset/` | `Program.cs` | Renders the rig-model training corpus. Referenced by `DotCharter.Tests` so `Ai/Dataset/*` can drive a real render in-process. |
| `tools/lyric-sync/DotCharter.LyricSync/` | `Program.cs` → `LyricSyncCommand` | **`dotcharter-lyricsync`**: the lyric aligner for people who chart in Editor on Fire or RSCharter and do not have DotCharter. Stands on `ILyricSyncCore.AlignAsync` (`Services/Audio/Lyrics/LyricSyncCore.cs`), which `LyricAutoSyncService` implements — **a seam, not a fork**, pinned by `LyricSyncSeamTests`. Writes seconds, never beats, but spaces and flags syllables through the app's own fold: `LyricSyncSpacing.Apply` (`Services/Audio/Lyrics/LyricSyncSpacing.cs`) runs `LyricAutoSyncService.BuildPhrases` on a `LyricSyncBeatGrid` (tracked by `BeatMapAnalyzer`, `--bpm`, or a neutral grid with a 30 ms gap), pinned by `LyricSyncSpacingCommandTests` and `LyricSyncEndParityTests`. Users: `tools/lyric-sync/README.md`. Agents: [services/lyric-autosync.md](services/lyric-autosync.md) § the seam. Published by `tools/lyric-sync/Publish-LyricSync.ps1`. |

## Still one big file

| File | Size | How to navigate |
|---|---|---|
| `JuceSharp/.../AudioEngine.cpp` | 181.3 KiB (185,622 bytes) | 13 `// ---` section banners; grep the banner text. |
| `JuceSharp/.../dotcharter_audio.h` | 171.9 KiB (176,069 bytes) | The C ABI (`DCA_ABI_VERSION` 50). Section banners too — `grep -n '^// ---' dotcharter_audio.h` lists them. |

---

## Save / load / export pipeline

Untrusted file references: `DotCharter.Tone/Infrastructure/Storage/FileReferencePolicy`
owns the checks, exposed in Services by `Infrastructure/Storage/ProjectRelativePath`.
`Infrastructure/Storage/ProjectAudioLocator` owns audio resolution and validates
each resolved location before probing it.

**Musical marks Rocksmith has no field for** (#1421): the chart keeps the mark itself (`IGuitarSound.Staccato`,
`Chord.Staccato`), and every Rocksmith-bound reader (RS XML `RsXmlSongWriter`, SNG `SngFromDomainMapper`,
`RsChordDensity`, the EOF companion `EofNoteBuilder`, the 3D preview `SnapshotSoundProjector`) reads it through ONE rule per
mark in `DotCharter.Core/Domain/Guitar/RocksmithMarks.cs` (staccato = accent); the Charter companion maps the
attribute in `Export/Charter/CharterRscpProjection.TranslateMarks`. The Guitar Pro and sheet exports keep the mark.
Pinned by `GpStaccatoImportTests.Gpif_Staccato_SurvivesSaveAndExportsToRocksmithAsAnAccent` and `StaccatoMarkTests`.
The slide-in mark (#1423, `IGuitarSound.SlideIn`: none, from below, from above) works the same way with its own
ONE place, `DotCharter.Core/Domain/Guitar/RocksmithSlideIns.cs`: `ForRocksmith` turns each mark into a short start
note sliding in for the RS XML, SNG, package, EOF and Charter writers; `Sounding` does it on copies, never on the
chart, for the preview synth (`ChartNoteEventBuilder`) and the 3D preview (`Preview3DRenderDriver` through
`UI/Controls/SoundingLevelCache`). The start fret (#1475, `StartFret`) is the charter's `IGuitarSound.SlideInFret`
(`.dcproj` `slideInFret`), else the hand rule (previous FHP + landing finger - 1, read from the level's anchors), else
the `ExportSlideInFretDistance` setting (Settings → Files); the FHP generator alone uses the fixed distance. The 2D timeline
draws the mark itself (`HighwayNoteHeadRenderer.DrawSlideInRamp`, from `RenderNote.SlideIn`); the Inspector edits it on
the note's and the chord's Technique pages and the Selection page (`TechniqueField.SlideIn`, `BulkDraft.SlideIn`); MCP
reads `slideIn` / `slideInFret` in `get_notes` and sets them in a `notes` step. Pinned by `SlideInMarkTests`,
`SlideInStartFretTests`, `SlideInSoundingTests`, `ChartNoteEventBuilderSlideInTests` and `HeadlessSlideInTimelineTests`.
A mark left on a note is I49 (`NoteRule`); its fix and the MCP step `slideInToSlide` (#1548, #1551) are `Editing/Validation/SlideInConversion.cs`
(a linked start note a 16th earlier, same finger, mark cleared; none when a sound is in the way or two frets down leaves no fret), the step in
`EditorToolStepContracts.cs` + `EditorToolStepPlanners.cs`. Pinned by `SlideInConversionTests` and `SlideInToSlideStepProposalTests`.
The tab-import switches per mark (#1478, Settings → Files → Tab import; staccato, accent, left-hand tap, pick scrape,
slide-in mark / start note / ignore) are `GpImportSettings` applied by `Parsing/GuitarPro/GpImportMarks.cs` after the
import's FHP pass; the MCP import keeps every mark (`GpImportSettings.WithEveryMark`). Pinned by `GpImportMarkSwitchTests`.
The pick-scrape mark (#1424, `IGuitarSound.PickScrape`) keeps the scrape's start fret and its landing (`SlideTo`,
unpitched) on the chart and nothing else. `RocksmithMarks.ForRocksmith` spells it the charting convention's way (tap,
tremolo, unpitched slide, ignore, no mute; a hand-set mark with no landing travels 12 frets) inside
`LinkLandingBreakup.Project` (RS XML and SNG) and, through `Export/RocksmithMarkProjection`, for EOF and Charter.
The 3D preview reads that view (`SnapshotSoundProjector`); the 2D timeline sees `NoteFlags.PickScrape` and draws an
amber zigzag (`HighwayNoteHeadRenderer.DrawPickScrapeMark`) instead of a tap and tremolo. The Inspector edits it
(`TechniqueField.PickScrape`, `BulkFlag.PickScrape`), the Pick slide command sets it, MCP reads and sets `pickScrape`,
and the synth plays it as a muted tremolo slide. `GpPickScrape.IsScrape` still accepts the old spelling a project saved
before the mark holds. Pinned by `PickScrapeMarkTests`, `GpPickScrapeImportTests` and `HeadlessPickScrapeTimelineTests`.
The note marks share one Edit ▸ Technique ▸ Marks submenu (Accent, Staccato, Slide-in, Pick slide), mirrored by
`TimelineContextMenuBuilder.MarkRows`, so Technique stays inside `MenuGroupSizeTests`' twelve rows.

Left-hand tap (#1425): `IGuitarSound.LeftHandTap`, per string, no chord flag; `RocksmithMarks.Hopo` = a hammer-on
unless the sound already has one of hammer-on, pull-off or tap (the reference charts write left-hand taps as hammer-ons).
The preview synth and its legato index read it the same way; the 2D timeline draws its own mark (`NoteFlags.LeftHandTap`).
Pinned by `GpLeftHandTapImportTests` and `LeftHandTapMarkTests`.

**Same-pitch string move:** `Services/Editing/Highway/HighwayCommands/StringMoveAnchors.cs`
plans FHP shifts and mixed-span regeneration for `SelectedNoteMutationCommand`;
`Services/Editing/Highway/StringMoveAnchorTests.cs` under `DotCharter.Tests` covers
the sounds, hand shapes, inspector rules and single-step history.

**Bend ownership and timing:** `Services/Editing/SoundTimeMove.cs` moves note/chord
onsets with their absolute bend points (nudge, snap, clipboard/phrase paste).
`Services/Editing/Maintenance/ChordConversions.cs` clones bends on conversion
(`ChordConversionCommands.cs` commits it) and selects the live resulting chords. Export strength policy is
`Services/Export/Rocksmith/RsBendStrength.cs` (XML + SNG, semitones);
`Services/Export/GuitarPro/GpBendCurve.cs` slices bends over written tied beats.
Bend LABELS (one per gesture: "↗Full" at a peak, "↘Full" where a release lands,
"PB Full" on a prebend) come from `DotCharter.Core/Domain/Guitar/BendGestures.cs`,
shared by the 2D timeline (`HighwayNoteHeadRenderer`) and the 3D highway
(`BendRenderer.RenderPeaks`); GP import drops a plain bend's collinear middle point
(`GpNoteParser.AddBendFromProperties`).

The one an agent asks about most.

**Nested undo ownership** - `DotCharter.Core/Charts/ChartSnapshotIdentities.cs`
supplies child tokens to model copies and snapshot restore;
`DotCharter.Services/State/ChordTemplateActions.cs` keeps child collections, and
`DotCharter.Services/Editing/Collisions/SpacingCollateral.cs` keeps bend instances
plus values. `DotCharter.Services/Editing/Collisions/BeatSpacingSnapshot.cs` seals both
sides of enforcement so redo reattaches generated templates.

**Failed bulk mutation** - `Services/Editing/Maintenance/MutationViewState.cs` captures focus, selection, hover and previews for `RunAsSingleUndoStep` rollback. Snapshot identity and history accounting live in `Core/Charts/ChartSnapshotIdentities.cs` and `ChartProjectFootprint.cs`.

**Editor transport** — `UI/ViewModels/Editor/TransportViewModel.cs` (one file since #1764) keeps the bindings and hands the work to: `Services/Audio/Coordination/TransportGainStage.cs` (gain staging, `TransportMix` solo/mute matrix, the shared level snap), `Services/Audio/Coordination/DropTunePedals.cs` (per-seat drop-tune, seat 0 saved), `Services/Audio/Coordination/VstSelectionStore.cs` (saved FX chain + instrument path, legacy migration, VST3 filter), `Tone.UI/ViewModels/Editor/GuitarVstChainController.cs` (the FX chain's slots, seats, reorder, persist and engine push), `Services/Audio/ChartSynth/ChartSoundSettings.cs` (MIDI Out route, synth tone source, MIDI offset, toggle tip) and `Services/Audio/ChartSynth/GeneralMidiPatches.cs`.

**Session restore** — `UI/ViewModels/Editor/EditorSessionMemory.cs` (mix, toggles, speed, grid, tone preview -> `AppConfig.EditorSession`, read by the `TransportViewModel` constructor) and `Services/Session/ProjectViewMemory.cs` (active arrangement, ghosts, stacks, playhead per project -> `AppConfig.ProjectViews`, restored by `ProjectOpener.LoadAudioAndRestoreViewAsync`).

Audio attachment: `Services/Session/AudioAttachment.cs` owns validation and decode;
`AudioAttachmentPublication.cs` owns file rollback, `AudioLoadQueue.cs` serializes
engine work without holding a UI lock across await, and `AttachmentVolumeMeasurement.cs`
measures detached derived values. `ProjectAudioPaths.ForAttachment` determines the
stored audio reference and destination, including when an existing file can be used in place.
`ProjectSessionService` (the facade; `ProjectOpener` opens files, `ProjectAudioLoader` loads audio, `AppConfigStore` owns `AppConfig`, its load/save and the recent list; the three share `SessionGenerations`) owns confirmation,
project/request checks, reference commit and current-playback restoration.

**Save** — `Ctrl+S` / menu / palette / window-close all funnel to one place:

- `DotCharter.Services/Session/ProjectSaver.cs` → `SaveProjectCoreAsync`
  (grep `internal async Task<bool> SaveProjectCoreAsync`). `ProjectSessionService`
  builds the saver and forwards `SaveProjectAsync` / `SaveProjectAsAsync` to
  `SaveWithGuardAsync`; `SaveProjectAsync` returns false if newer edits remain
  dirty, keeping close/replace callers from discarding them. Save continuations
  reject a replaced chart instance before changing session state. Session-side
  bookkeeping (last project, MRU, auto-backup reset) comes back through
  `IProjectSaveHost`.
  `Session/SaveAsMediaReferences` prepares the Save As snapshot's main audio and
  stem references, copies cover art without replacing existing artwork, then
  settles live references only after the project swap succeeds.
  Order is deliberate:
  1. `AssembleProject` + `ChartProjectCloner.Clone` — deep snapshot on the UI
     thread, so the worker serializes an immutable copy (a torn save is
     impossible). **This clone is the ONLY heavy UI-thread step of a save.**
  2. `Task.Run`: `ChartSpacingEnforcer.EnforceProject` over the SNAPSHOT (it
     used to run on the UI thread over the live project — hundreds of ms of
     stall on a big chart; the live project is re-enforced on load and after
     every committed edit, so the file is what needs it) → write a random `<path>.<random>.saving` sibling
     → `AtomicFile.ReplaceWithRetry` (atomic) → apply captured song tone key changes.
     `IProjectDocumentService.PrepareSave` selects the serializer and XML document
     kind from the original destination before the stage is created.
  3. `MarkCleanAt(saveMark)` on the dirty tracker, preserving edits made during
     the write; the `Project saved.` log line carries
     `uiThreadMs / workerEnforceMs / workerWriteMs`, and the `SaveTimed` seam +
     `Services/Session/ProjectSessionSaveThreadingTests` pin the thread shape
  4. Schedule the derived companions on `DetachedCompanionBuilder` after the save.
- **The player's tone edits and instruments follow a SAVED tone rename** (#196):
  `Session/SongToneEditKeyFollow` captures the live project's
  `Editing/Tones/ToneKeyRenameJournal` beside the snapshot, moves the
  `SongToneEditStore` entries in the worker after the swap, and settles the
  journal on the UI thread only when the store agreed. Detail in
  [services/editing-invariants/undo.md](services/editing-invariants/undo.md).
- **Any exception inside that `Task.Run` is reported as "project save failed"** —
  so companion-artifact writers must carry their own try/catch, or a failed
  side-artifact will claim the `.dcproj` didn't save when it did.

Automatic volume adoption is owned by one detached companion work item,
`Export/Audio/ProjectVolumeAdoption`. After the companion measures its own main/clip
snapshot, guarded UI publication copies automatic values/signatures into unchanged
live inputs without dirty/undo state; the next write persists them. No project,
backup or recovery writer waits for this decode. Source and live-input changes
reject adoption, without a settled-input memo; another save can retry once.
Export joins applicable pending prefill under its busy state before cloning/build
options, preserving typed values. `Presentation/Screens/Dialogs/RocksmithExportVolumeInput`
captures the chart start/volume fields and worker source signatures; committing a
different draft start restarts measurement. `RocksmithExportContinuation` guards
run ownership, cancellation and closed/disposed screens after awaits; shown-value
baselines are captured only before users can edit. There is no session-wide refresh observer.

**Project format**: `.dcproj`, XML (not a zip), `chartFormatVersion` 3 — the
RsCharter layout plus DotCharter's `dc*` extensions, so the code keeps the
`Rscp` name. Serializer `DotCharter.Services/Parsing/Rscp/RscpChartSerializer.cs`, resolved by
extension through a **keyed** DI registration (see DI table below). Both
extensions are spelled ONLY in `Parsing/Rscp/ProjectFiles.cs` (`ProjectFiles` for
`.dcproj`, `CharterRscp` for Charter's `.rscp`). A `.rscp` (Charter, or an older
DotCharter build) still opens; its first save writes the `.dcproj` beside it
(`ProjectSaver.SaveFromRscpAsync`; an older DotCharter file is renamed to
`.rscp.bak`). A `.rscp` beside its `.dcproj` is the Charter companion and never
opens in the project's place (`ProjectFiles.PreferProject`). Guarantees:
[../DCPROJ-FORMAT-GUARANTEES.md](../DCPROJ-FORMAT-GUARANTEES.md).
A project's stable identity is `ChartProject.ProjectId` (`<dcProjectId>`, minted
at creation, derived from the bytes of an older file on open).

**Chart folder layout (#725):** `Services/Infrastructure/Storage/ProjectFolderLayout.cs`
owns `export/` and hidden `.dotcharter/`. `Export/ExportCompanionMedia.cs` and
`ExportAssetLink.cs` copy user sources and publish links to rendered cache media
(copy fallback). `Export/Audio/ManagedAudioCache.cs` owns stable WEM/preview slots
under `RocksmithBuildOptions.ProjectDirectory`, independent of package destination.
`Export/Audio/ExportAudioFormats.cs` derives export picker patterns and display
hints from import metadata plus known decoder inputs; `PcmAudioLoader` keeps
open-ended native/ffmpeg decoding and the picker keeps All files.
`Export/Audio/EditorTimedInput.cs` hands ffmpeg the editor's decode of a lossy source, so a
re-encode keeps an MP3's timing (#1496; audio-engine.md § Encoder delay).
`Export/ProjectExportAudio.cs` (`ForSnapshot`) is the working-audio seam for #726,
including export-dialog defaults. `Export/ExportPathDefaults.cs` supplies saved-project
`export/` defaults and exact working-audio resolution. `Export/Rocksmith/RocksmithPackageName.cs`
owns release/test filenames and range/platform order; `RocksmithReleaseName.Rename` follows
version changes only for derived names. `RocksmithTestPackageOwnership.cs` stores saved-project
receipts in `.dotcharter/test-packages/`, validates publication and recycles owned superseded tests.
`Session/ProjectFolderTidy.cs` preserves original backups under unique `backups/`
names, moves stamped-builder XML references and matching key packages on open.
`Session/ProjectTidyNotices.cs` persists one notice per unproven/retained candidate.
Removals go through `Infrastructure/Storage/RecycleBin.cs` and
`WindowsRecycleBinProbe.cs` / `RecycleBinSettings.cs`: unknown volume, quota,
capacity or cloud evidence refuses the silent recycle-only `IFileOperation`.
`RecyclePathSafety.cs` compares resolved long-path cloud identities and rejects
ambiguous mount aliases; Shell copy hooks are disabled with `FOFX_NOCOPYHOOKS`.
Stems stay in place.

**Companion artifacts written in `export/` on every save** (`SaveCompanionService`, plus the
pre-existing XML bundle). All are DERIVED — none may fail a save:

| Artifact | When | Notes |
|---|---|---|
| `<name>.rscp` | inside the save worker, FIRST, right after the `.dcproj` swap | `Export/Charter/` — the Charter-compatible companion: the project XML cut down to `CharterProjectSchema` (an allow-list read from Charter V0.22.44's model), no `dc*` nodes. Charter's own project format, so it goes through `CompanionOwnership` and a Charter project at that name is never overwritten |
| `DTRS XML/` bundle | inside the save worker | `ProjectDocumentService.SaveDlcBuilderXmlBundle` — staged into `DTRS XML.saving`, then `Directory.Move`, so it is never half-populated |
| `<project>.eof` | inside the save worker | Cheap. Also prepares `song.ogg` and `song_preview.ogg` — **EOF resolves its audio relative to the folder the `.eof` is in** and prompts without it |
| `<Artist>_<Title>_v<Version>[_rsxr]_p.psarc` | **detached, after** the save | Slow (SNG + audio copy). Coalesced and staged-then-swapped; owned previous versions/range variants are recycled only after success. `Session/DetachedCompanionBuilder` owns the queue |
| `<project>.rs2dlc` (in `export/`, beside `DTRS XML/`) | inside the save worker, AFTER the bundle | `Export/DlcBuilder/` — the DLC Builder PROJECT that names the bundle's XML through the `DTRS XML\` folder prefix (`Rs2DlcProjectBuilder.InBundle`). Refuses when the bundle is absent; a project file naming missing XML reads as an EMPTY project. **Its `Tones` list carries the project's tone BODIES** (`ChartProject.ToneDefinitions`, each definition's JSON emitted verbatim — it already is DLC Builder's own tone object), and each arrangement carries `BaseTone` + its four slots. Empty ONLY when the project owns no tone definitions; it was empty for every earlier release because the app had no tone bodies to put there, and a `BaseTone` with `Tones: []` is a project DLC Builder cannot build |

**Exporters** (none are DI-registered except `ISaveCompanionService`; the rest are
`new`'d or static):

| Format | Entry point | Invoked from |
|---|---|---|
| RS2014 `.psarc` | `Services/Export/RocksmithPackageBuilder.cs` → `BuildPsarcAsync` (`.StandardPackage.cs`: the stock-only package beside an RS Extended Range one, #898). `Services/Export/PackagePublication.cs` stages the set and rolls back failed publication | `CompanionOwnership.BuildAndRecordReleaseAsync` stamps dialog releases at the `SaveCompanionService` path. `RocksmithTestPackageOwnership.BuildAndCleanUpAsync` recycles superseded tests with matching project receipts after publication |
| RS Extended Range package names | `Services/Export/Rocksmith/ExtendedRangePackageName.cs` → `Apply` (one `_rsxr` before `_p.psarc`) / `IsPsxr` (the dialog's prediction from accepted domain content) | builder adds/removes the tag from its converted SNG decision and confirms a changed picker destination before writing; save companion final swap, export dialog, picker and release/test names; `RsxrPackageNameTests`, `RsxrUiPathTests`, `SaveCompanionServiceTests` |
| `.sng`, manifests, xblock, aggregategraph | `Services/Export/{Sng,Package}/`; `Rocksmith/Rs7Projection`, `Rocksmith/Rs7StringLayout` and `Sng/SngFromDomainMapper` keep one internal slot-order model. `Sng/RsxrSngWriter` writes extended content as positional N-column records; `Sng/RocksmithSngWriter` writes stock content and refuses an extension. `Rocksmith/RsxrStringLayout` owns mappings, tuning limits and XML refusal policy. `Package/RsManifestGenerator` writes positional tuning and markers in manifests and `.hsan`. Details and test owners: [extended-range-export.md](services/export-companions/extended-range-export.md). Generated flat entries and vocal symbols stay pinned by `GeneratedGameTemplatesTests` | the builder |
| Low bass tuning fix (#906) | `Services/Export/Rocksmith/LowBassTuningFix.cs` — a stock four-string Bass path below C1 ships an octave up (+12 every string) at A220 (`CentOffset` −1200) on the converted COPY (`RocksmithBuildOptions.FixLowBassTuning`, applied in `ConvertArrangements`; standard package beside RS Extended Range too). Never a guitar, never an SNXR five-/six-string bass, never the project. The DTRS XML bundle and the `.rs2dlc` bass entry take it too (#1036: `Tuning` +12, `TuningPitch` 220, XML `centOffset` -1200), so DLC Builder's I41 never fires; the dialog's box reaches them through `DlcBuilderProjectSources.FixLowBassTuning`, a save through the config. Option: `AppConfig.ExportFixLowBassTuning` + `ExportDraft.FixLowBassTuning`, the dialog's box and warning | the builder; `LowBassTuningFixTests`, `RocksmithExportDialogViewModelTests.LowBassTuning` |
| `.wem` | `Services/Export/Audio/WemWriter.cs` (Vorbis through JuceSharp's `JuceWemEncoder`, or PCM; **no Wwise**, never ADPCM: the game does not play it, #717) | the builder, for non-`.wem` audio |
| `.bnk` | `Services/Export/Audio/SoundBankWriter.cs` | the builder — **its codec plugin id must match the wem's codec** |
| Editor on Fire `.eof` | `Services/Parsing/Eof/EofExporter.cs` → `ExportToFile` | menu + `SaveCompanionService` |
| Guitar Pro `.gp` | `Services/Export/GuitarPro/GpExporter.cs` | `ExportMenuViewModel.ExportGuitarPro` (`MainWindowViewModel.Export`) |
| DLC Builder `.rs2dlc` | `Services/Export/DlcBuilder/Rs2DlcProjectBuilder.cs` + `Rs2DlcWriter.cs`, the naming/path references in `DlcBuilderProjectFile.cs` | `SaveCompanionService.WriteDlcBuilderProject` (every save, when its setting is on), `DlcBuilderProjectWriter.Write` (the Rocksmith export dialog's "Export DLC Builder project", on request). A chart with RS Extended Range paths gets TWO projects (`Rs2DlcEditions` in `Rs2DlcEdition.cs`, #1036): the standard one (stock paths, plus the `_6String` projection of a 7-/8-string guitar without a name-paired stock twin, `HasStockTwin`; no 5-/6-string bass) and `<name>_rsxr.rs2dlc` (everything, extended guitars at full width via an `_RSXR` sibling when the bundle's own file is the projection; a stock Main on an extended Main's path is Alternate; an owned stale `_rsxr` project is removed once the chart has no extended paths). Stock XML is shared |
| Sheet PDF | `DotCharter.Services/Export/Sheet/SheetPdfExporter.cs` | `ExportMenuViewModel.ExportSheetPdf` (`MainWindowViewModel.Export`) |
| Lyrics `.lrc` / UltraStar `.txt` | `Services/Import/Lyrics/LyricsFileService.cs` (`ILyricsFileService`: size-capped read, parse, build, atomic write, `SuggestFileName`) | `LyricsInspectorViewModel` import/export commands (picker, status text and the play-only guard stay there). Auto-sync is `Services/Editing/Lyrics/LyricAutoSyncRunner.cs` (`ILyricAutoSyncRunner`: model download, audio, beat snapshot, project-identity guard; returns a `LyricAutoSyncRunResult`), both registered in `App.ValidationServices.cs`. Tap-sync is `DotCharter.UI/ViewModels/Editor/LyricTapSession.cs` (the syllable queue, `TapNext`, undo restore / redo reapply, `LyricTapAction`; `LyricTapTarget.cs` purely resolves the current owner of the latest surviving tap in the queued line and its chronological trim target; the session retains earlier tap anchors through deletion, split/join and undo/redo; the VM keeps the armed flag, counters and status text and listens to `Changed`) |
| DotCharter song `.dcsong` | `Services/Package/DcSong/DcSongWriter.cs` behind `DcSongExporter` (`IDcSongExporter`, the one DI-registered exporter here besides the companions) | `ShellDialogsViewModel.OpenDcSongExport` → `DcSongExportViewModel`; format in [services/dcsong-format.md](services/dcsong-format.md). The way back in (File ▸ Open / drop of a `.dcsong`) is `Session/DcSongProjectOpener` → `Package/DcSong/DcSongProjectUnpacker`, routed by `ProjectOpener.LoadFile` |

**Export preview**: `Services/Export/Preview/RocksmithExportPreview.cs` is a dry run of the package's own per-arrangement
preparation (`RocksmithPackageBuilder.PrepareArrangement`, which `ConvertArrangements` also runs) plus the RS XML write and
read-back on a copy, compared with the chart (`ExportChange`: refusals, generated phrases and levels, renamed phrases, copied
anchors, technique fields by reflection, moved/removed notes, events, sections, tuning). Shown by the export dialog's
"What the export changes" section (`Presentation/Screens/Dialogs/RocksmithExportPreviewSection.cs`) and MCP
`get_export_preview` (`Tools/McpExportPreviewTool.cs`). Pinned by `RocksmithExportPreviewTests`.
The tone half (#1599): `Services/Export/Preview/ToneExportPreview.cs` reads each project tone the way the game does,
through `Ai/Generate/RsToneCatalogValidation`'s own `GearFault` / `KnobFault` / `VolumeFault` (no list of its own): the game gear
each piece maps to, unmapped gear, knobs clipped or dropped, the tone volume. Shown by the Tone designer's "In the game" section
(`Presentation/Screens/Dialogs/ToneExportPreviewSection.cs`) and MCP `get_tone_export_preview` (`Tools/McpToneExportPreviewTool.cs`).
Pinned by `ToneExportPreviewTests`.

**Every exporter above refuses play-only content** through
`Export/PlayOnlyExportGuard` (#822); the list it must stay complete against is
`Services/Export/PlayOnlyExportGuardCoverageTests`. Detail in
[services/export-companions.md](services/export-companions.md).

Audio-encoding rules and the two ways to silently ship a silent CDLC:
[docs/agents/services/export-companions.md](services/export-companions.md).

**PSARC write**: `Services/Infrastructure/Psarc/` — `RocksmithKeys` (the user's keys) and
`Write/PsarcWriter` + `Write/PsarcTocEncryptor` (AES-CFB TOC). Big-endian header + TOC; the
SNG/bnk bodies inside are little-endian. **Nothing in this repository reads a
package (#889)**: the reader is an optional plugin (`Services/Plugins/`: it registers an
`ILibraryPackageSource`, an `IPackageToneImporter`, an `IGameInstallReader` and an `IPackageSongConverter`;
File ▸ Import ▸ Convert PSARC to DotCharter song drives the last through
`Presentation/Screens/Dialogs/PackageConversionLauncher`, and the plugin's drag-and-drop exe runs the same converter).

**Writer / reader split (#885, epic #882)**: the writer side is `Services/Export/**` and
`Services/Infrastructure/Psarc/Write/**` and names NO reader type
(`Infrastructure/WriterSideReaderReferenceLintTests`). Shared data lives on the writer side:
the SNG model (`Export/Sng/Model/`: `RocksmithSng`, the `Rs*` records, `RsNoteMask`,
`SngFlags`, `RsExtensionBlock`). Writer halves: `Export/Sng/RocksmithSngWriter`,
`Export/Sng/SngPacker` (zlib + AES-CTR ENCRYPT), `Export/Sng/RsxrSngWriter`,
`Export/Rocksmith/Rs7ChordSidecar` (names + removes old sidecars). The reader halves are the
plugin's (#889), and so are the tests that read writer output back; the writer's evidence here
is byte/SHA-256 pins (`SngWriterBytePinTests`, `RocksmithPackageBytePinTests`,
`RocksmithPlatformPackageTests`). Targeted export verification selects every test class under
`DotCharter.Tests/Services/Export/` plus export-pin owners found elsewhere. Search all test sources
for pinned/SHA-256/hash literals/byte counts/byte-identical/golden comparisons, join partial fixtures
to their test methods, and reconcile every candidate case with test results; record missing or skipped
pins as **NOT RUN** with the reason. Rebuild this inventory each round, including unchanged pins.
A test class whose read-back half moved keeps what both halves share in a partial file named after the class
with a `.Fixtures` suffix, which the plugin's test project links.

**Importers**: `.dcproj`, Charter's `.rscp`, `.xml`, RS2014 XML, Guitar Pro (`.gp*`), `.eof`, `.dcsong` (and a package
through the optional plugin),
YouTube audio (File ▸ Audio ▸ Audio from YouTube, `YoutubeAudioLauncher`; contested), WAV/OGG/MP3/FLAC, LRC, UltraStar, `.bnk`/`.wem`,
`.dds`, MIDI (`.mid`/`.midi` — `Services/Parsing/Midi/` behind
the hosted `MidiImportViewModel` + `MidiImportLauncher`; adds a new draft arrangement; optional beat-grid replacement changes existing timing).

Guitar Pro import carries source ids in `GpImportResult.ArrangementsByTrackId` through
`GpTrackTarget` to `GpImportApplier`; duplicate display names never identify a merge source.
The binary reader buffers voice beats for `GpLegacyBeatTiming` (shared GPIF swing rules)
and uses `GpLegacyMarkers` for unfolded section markers; their DTOs live in `GpLegacyParseModels.cs`.
`GpMasterBarSequence` and `GpDirections` unfold playback. `GpSourceMap` captures
the score's played bars and rehearsal marks for `RscpGpSource` (`dcGpSource` v1); the stored tab copies and links `RscpStoredTabs` (`dcStoredTabs` v1) over `Import/GuitarPro/ProjectTabStore.cs`.
`Services/Editing/Linking/LinkSuggestionFinder.Detect` ranks proposals using
`RankedLinkSuggestions`, `AutoLinkEdges`, and `AutoLinkVerification`.
`LinkDetectionWork` bounds that search. Near repeats (#1584, bars that play a riff except for one or two notes) are `Core/Linking/NearRepeatFinder` over `MeasureContentIndex.SoundTokensFor`, read by the D134 rule `Validation/Rules/NearRepeatRule.cs` and `find_near_repeats`; "Copy bar to near repeats" (#1585: the timeline's right-click, the palette's `edit.copyToNearRepeats`, the `copyToNearRepeats` step) is `Services/Editing/Linking/NearRepeatCopy.cs` over `LinkedRunCopier.Plan` / `PlanSounds`. The palette entry and the right-click verb both run `Presentation/Screens/Editor/NearRepeatCopyCommand` (held by `LinkedMeasuresViewModel.NearRepeats`), which reads the selection through `SelectionSpan` and reports on the status line. `LinkSuggestionCheck` is the one "can these runs link?" answer
the finder and `LinkSuggestionFinder.LinkAll` share (edges, `LinkGroupCreator.Check` = `TryBuild`'s
strict rules, the exact verification): a refused proposal becomes a near match (`RequiresReview`) with a
`LinkMismatch` naming its first difference (`Core/Linking/MeasureContentDifference`), and `LinkAll`
returns `LinkAllResult` with every `LinkSkip`. `LinkGroupText.Mismatch` words it for both dialogs. `LinkGroupsViewModel` runs detection on
a snapshot and maps proposals back to the open arrangements. Chart edits and
project switches cancel an in-flight search. The dialog shows limits and failures
and offers another attempt after interruption.
MIDI's `MidiTempoMap` integrates tempo changes inside beats; `MidiBeatGrid` uses elapsed-time
fractions for chart positions. Format-2 timing events live on `MidiTrackData`; a selected
track uses its own tempo/meter, and All tracks keeps each clock on the first track's grid.

**Paste from Guitar Pro (#1203):** Guitar Pro's Ctrl+C leaves a file drop of a temporary
`.mid` on the system clipboard. `Services/Editing/ExternalPaste/GuitarProClipboardPaste`
reads it at paste time (behind `IClipboardFileSource`, app side `UI/Platform/AvaloniaClipboardFileSource`),
places notes by beats on the chart's grid (`MidiClipPlacement`: one quarter = one chart beat,
strings via `MidiToDraftConverter.AssignStrings` near the hand position at the cursor, pitch bends
to half-step bends) and commits one undo step; a different clip tempo/meter is a status note only.
A `.gp*` file on the clipboard opens the tab import instead. The chart clipboard wins until the
system clipboard changes (`IClipboardService.Copied` + the change stamp). Every user paste goes
through `EditorCommands.PasteAtAsync` (`MainWindowViewModel.EditCommands`) → `ImportMenuViewModel.TryPasteFromOtherAppAsync`.
Tests: `DotCharter.Tests/Services/Editing/ExternalPaste/`.

---

## Tempo map ▸ Tempo ramp (#1476)

`Menu_TempoRamp` in `TempoMapMenu.axaml`, the palette's `tempo.ramp`, the `TempoRamp` keybind and the timeline's right-click on notes (`TimelineContextMenuBuilder.ForSound`) → `ShellDialogsViewModel.OpenTempoRampDialog` (range from `TempoScaleCoordinator.SelectionTimeRange`, else the playhead's measure, through `TempoRampEdit.RangeAround`) → `ITempoRampScreen` / `TempoRampViewModel` (Presentation) → the pure `Services/Editing/Tempo/TempoRampEdit` (one tempo per beat, linear over the music; the end beat goes through `ITempoService.UpdateBpm`) in one `MutateBeatsAction`; an optional start tempo (`TempoRampViewModel.StartBpm`, MCP `startBpm`) is written onto the start beat in the same step. View `Views/Dialogs/TempoRampDialogView`, fake `FakeTempoRampScreen`. Guitar Pro's `<Linear>` tempo automation imports as the same glide (`GpTempoPoint.IsLinear`, `GpBeatMapBuilder.GlideBpm`). The measure row prints a ramp as one "accel. 120 → 140" pill label (`Controls/Layers/Helpers/TempoRampSpans`, `BackgroundLayer.PillBpmChanged`). Beat tempo labels inside a measure: `Controls/Layers/Helpers/BeatBpmLabelPolicy`; the beat-line hover chip: `Editing/Tempo/BeatLineHover`.

## Tempo lane (#1488, #1507)

The timeline's tempo lane, its own row under the measure band: `Editing/Tempo/TempoLaneGeometry` (pure layout and song-wide scale), `Controls/Layers/TempoLaneLayer`, `Editing/Tempo/TempoLane`, `Input/Tools/TempoLaneInteraction`, `Input/Tools/EventInteractionGestures/TempoPointDragGesture`. One edit for every tempo point: `Services/Editing/Tempo/TempoLaneEdit` over `TempoPoints`, used by the lane, the Beat dialog (`BeatViewModel`: transition, keep later beats, delete point, held-by-anchor note) and MCP `setBeat` (`progressive`, `keepLaterBeats`, `deleteTempoPoint`).

## Stem pitch lane (#1640)

The timeline's stem pitch lane, its own row under the tempo lane (`RibbonLanes.StemPitch`, `RibbonLayout.StemPitchY/StemPitchHeight`, off by default; on/off and height persist through `Services/Editing/Tracks/RibbonVisibilityConfig`). State: `Editing/StemPitch/StemPitchLane` (picks the lossless stem by arrangement type, reads it once in the background through `StemPitchTrackStore`, refuses Opus, rebuilds note lines and marks per chart revision). Pure parts: `Analysis/Features/StemPitchMap` (byte levels per semitone, a max-pooled pyramid per zoom, frames shown at their window's middle) and `StemPitchMarks` (the `check_stem_notes` / `find_stem_gaps` verdicts), `Editing/StemPitch/StemPitchNoteLines` (slides as ramps, bends) and `StemPitchLaneGeometry` (rows, mark hits). Drawn by `Controls/Layers/StemPitchLaneLayer`; pointer: `Input/Tools/StemPitchLaneInteraction` and `EventInteractionGestures/StemPitchHeightDragGesture`. Toggles: the lane menu's `LaneStemPitch` and the palette's `view.toggleRowStemPitch`.

## Beat ▸ Fermata (#1489)

The beat's right-click opens the Beat dialog (`BeatViewModel`, `IBeatScreen`, `Views/Dialogs/BeatDialogView`); its Fermata rows (hold by a factor of the beat or by ms, "Keep later beats in place") go through the pure `Services/Editing/Tempo/FermataEdit` in the dialog's one `MutateBeatsAction`. `BeatMarker.HasFermata` (rscp `fermata="T"`) → `RenderBeat.HasFermata` → `BackgroundLayer.DrawFermata` (`Controls/Layers/Helpers/FermataSign`). MCP `fermata` = `FermataStep` / `FermataStepPlanner`. Guitar Pro fermatas import through `GpFermata` and `GpBeatMapBuilder.FermataStretch`; audio sync points through `GpSyncPoint`, `GpTabAudio.IsProjectAudio` and `GpBeatMapBuilder.AlignToSyncPoints` (#1477).

## Tempo map ▸ Estimate BPM (#488)

`Menu_EstimateBpm` in `TempoMapMenu.axaml` → `ShellDialogsViewModel.OpenEstimateBpmDialog` (refuses with the reason; `EstimateBpmDisabledReason` also feeds the palette entry `tempo.estimateBpm`) → `IEstimateBpmScreen` / `EstimateBpmViewModel` (Presentation) → `ITempoEstimateService` (`Services/Editing/Tempo/Estimate/TempoEstimateService`, off-thread, cancellable, over `Analysis/BeatMap/BeatMapAnalyzer`) and the pure `TempoEstimateApplier` (start beat + `ITempoService.UpdateBpm`, one `MutateBeatsAction` undo step). View `Views/Dialogs/EstimateBpmDialogView`, fake `FakeEstimateBpmScreen`.

## A440 reference check (#821)

Measure: the `ReferencePitchRow` in `Views/Dialogs/ArrangementSettingsDialogView` → `IArrangementSettingsScreen.ReferencePitch` (`IReferencePitchPanel`) / `ReferencePitchPanelViewModel` (Presentation; Use fills the dialog's cent offset, Save is the undoable write) → `IReferencePitchService` (`Services/Audio/Tuning/ReferencePitchService`: the instrument's stem already on disk, else the mix; never separates; flattens the result into `ReferencePitchCheck`) → the pure `Analysis/Tuning/ReferencePitchEstimator` (phase-vocoder peak frequencies folded to cents, circular histogram) and `ReferencePitchComparison` (keeps the authored semitones, moves the residual). After File ▸ Attach audio, `ProjectMenuViewModel.AttachAudio` calls `ReferencePitchOffer` (status-rail verb; every disagreeing arrangement in ONE `CompositeAction`). Fake `FakeArrangementSettingsScreen.FakeReferencePitch`.

## Adding a menu item / command

Five files, in this order. Miss one and the command exists but is unreachable.

1. `DotCharter.UI/Views/Shell/Menus/<Name>Menu.axaml` — the `<MenuItem>`, in the
   file of the top-level menu it belongs to (`FileMenu`, `EditMenu`, `TempoMapMenu`,
   `ArrangementsMenu` (Vocals submenu), `ToolsMenu`, `ViewMenu`, `HelpMenu`; #653).
   `Views/Shell/MainMenuView.axaml` only lists those menus on the bar; a NEW
   top-level menu is a new `EditorTopMenu` subclass there plus its element in the
   bar. The menu lints read the bar and every menu file through
   `DotCharter.Tests/Infrastructure/MainMenuSource`, which throws on a menu file
   the bar does not list. **Put it in
   the right GROUP**: since 0.52 every long menu (File, Edit, Tempo Map, View,
   Tools) is one level of submenus, capped at 14 direct entries and with no
   submenu holding fewer than three rows — `UI/MainMenuLocalizationTests` fails
   if a new item breaks either. A new group header needs its own resx key.
   **Tools is grouped by the STEP of charting** (Generate, Fix & clean up, AI,
   Repeats, Tones; `UI/ToolsMenuWorkflowOrderTests` pins the groups and their
   rows, so a new Tools row is added to that test's group list too); chord verbs
   live in Edit ▸ Chord.
2. `DotCharter.UI/ViewModels/Shell/MainWindowViewModel.cs` — a `[RelayCommand]`
   method (source-generated into `XxxCommand`).
3. `DotCharter.UI/ViewModels/CommandPalette/CommandCatalog.cs` — palette entry
   (grep `CommandCatalog.Build`; ids look like `file.saveProject`, `tools.*`).
   **Not optional for a keybound action**: `CommandPaletteCoverageTests` reflects
   over `KeybindConfig` and fails on any `KeyChord` property with no palette row
   unless it is excluded there with a reason.
4. `DotCharter.UI/Input/AppKeybindRegistrar.cs` — only if it needs a keybind.
   Register a `[RelayCommand]` on the shell rather than writing the action
   inline, or the key and the palette end up with two implementations.
   **A keybound row then SHOWS its chord**: `InputGesture="{Binding
   ProjectState.Keybinds.X, Converter={x:Static
   converters:KeyChordToGestureConverter.Instance}}"` (a digit family adds
   `ConverterParameter=<digit>`), never a literal — the binding follows a rebind
   and a replaced table. A toolbar button with a bound verb carries the chord in
   its tooltip (`StringFormatMultiConverter` + a `Toolbar_*_Hint` key).
   `UI/MenuGestureCoverageTests` derives command → chord from the registrar's
   source and fails a row or button that shows none, or the wrong one.
5. **All three** resx files (`Resources.resx` + `Resources.de-DE.resx` +
   `Resources.ja-JP.resx`) — the
   `Menu_*` key. Grep, don't Read.

A dialog additionally needs a VM registered in `App.axaml.cs`, a property on
`DotCharter.UI/ViewModels/Shell/AppDialogService.cs` (which also fixes Esc priority
and `HasOpenDialog`) **and a `RegisterLazy` line in
`DotCharter.UI/Views/Shell/DialogContainerView.axaml.cs`**. Dialog views are built
lazily on the first `IsOpen = true`; without the `RegisterLazy` the view model opens
and NOTHING renders. `PowerToolReachabilityTests` gates all of these hops.

---

## DI composition root

`App` is **one file**, `App.axaml.cs` (#1757: the slices were App partials until then). It keeps the
Avalonia lifecycle hooks and `ConfigureServices(IServiceCollection, JsonConfigurationService)` (grep
`internal static void ConfigureServices`), which dispatches to **nine** topical slices. Every slice is a
static class beside `App` in its own `App.*.cs` file (`AppAudioServices` in `App.AudioServices.cs`, and
so on) — grep `Services(services);` in that method for the live list and order. Each slice registers its
area on an empty collection, and `UI/AppCompositionSliceTests` pins one anchor per slice plus the call
order. Never add an App partial: `Infrastructure/PartialTypeRatchetTests` fails it.

**The startup run is not in `App` either (#1757).** `OnFrameworkInitializationCompleted` only builds an
`AppStartupSequence` (`AppStartupSequence.cs`: config prewarm, container build, service wiring, the main window,
the `StartupPhases:` line via `StartupPhaseTimes`) and calls it. Its collaborators, each a plain class with
its own test: `AppStartupSettings` (`AppStartupSettings.cs`, the AppConfig mirror into ProjectState and the
render statics), `AppThemeSetup` (`AppThemeSetup.cs`), `AppCultureSetup` (`AppCultureSetup.cs`) and `AppCrashHandlers`
(`AppCrashHandlers.cs`, the AppDomain / TaskScheduler / process-exit hooks). They are their own files, not
`App.*.cs`, so they are not App's size (`UiViewModelGrowthRatchetTests`) and do not read `App.Services`:
App hands them `() => Services`. Source-order lints
(`StartupGcHoldTests`, `StartupWorkDeferralTests`, `ReadyToRunProbeTests`) read `AppStartupSequence.cs`.

**Add a registration to the slice that owns it, not to `App.axaml.cs`:**

| Slice file | Holds | Anchor |
|---|---|---|
| `App.AudioServices.cs` | JUCE playback, per-player DSP rigs, tones, stems, Guitar roles (`IGuitarRoleStems`), waveform cache | `AppAudioServices.AddAudioServices` |
| `App.ViewModelServices.cs` | every shell/panel/editor/dialog view model (40 directly registered types), keybind handler, and the forwarding seams onto the one VM instance (`IEditorTransport` → `TransportViewModel`, `IChartEditorSurface` → `ChartEditorViewModel`, `IMessagePrompt` → `MessageDialogViewModel`, `ISongStemSeparation` → `StemSeparationViewModel`) | `AppViewModelServices.AddViewModelServices` |
| `App.EditingServices.cs` | editing/history/power tools, recovery, project session, library | `AppEditingServices.AddEditingServices` |
| `App.OnlineServices.cs` | TONE3000 + NAM captures, GitHub sign-in, app update | `AppOnlineServices.AddOnlineServices` |
| `App.GameplayServices.cs` | profiles, takes, replays, practice | `AppGameplayServices.AddGameplayServices` |
| `App.ValidationServices.cs` | `AppValidationServices`, a static class beside `App` (not a partial: `SplitTypePartialRatchetTests`) — validation rules (the rule list itself is `AppArrangementRules.cs`) + auto-fix, lints, lyrics | `AppValidationServices.AddValidationServices` |
| `App.AiServices.cs` | the tone-design provider slice (secret store, model factory, design service) | `AppAiServices.AddAiServices` |
| `App.MatchServices.cs` | "match a tone from audio": extractor, similarity, offline rig host + renderer, stem isolator, rig sampler, library, matcher, the prior/narrator lane, the sections lane — **and the rig estimator's model DOWNLOADER** (`IRigEstimatorModelDownloadService` → `RigEstimatorModelCatalog` / `RigEstimatorModelInstaller`, installing into `%LOCALAPPDATA%\DotCharter\ai-match\rig-estimator\`, which is `RigEstimatorOnnx.DefaultModelDirectory`). The estimator is handed the INSTALLER's directory, so write-path and read-path cannot drift — [services/ai-match-model.md](services/ai-match-model.md) § Getting the model | `AppMatchServices.AddMatchServices` |
| `App.StateServices.cs` | **keyed chart serializers**, `ProjectState`, the audio coordinators (types in `DotCharter.Services/Audio/Coordination/`, + `IGameplayToneHud`, + `IToneLoudnessMeter` → `RenderedToneLoudnessMeter` over the Match slice's `IOfflineRigHost`, #67), editor tools | `AddKeyedTransient<IChartSerializer, RscpChartSerializer>("rscp")` — **keyed TRANSIENT, not singleton**; resolve with `GetRequiredKeyedService<IChartSerializer>("rscp")` |
| `App.axaml.cs` (tail) | the Presentation AREA modules — `SettingsModule.Register`, `HomeModule.Register` and `OnboardingModule.Register` (the first-run wizard's system check; its two probes, `IGpuRenderProbe` and `INativeEngineProbe`, are registered beside `IGraphicsDeviceSettings` at the top) — plus `IShellDestinations` → `MainWindowViewModel` (Home's cards navigate through it; `ViewModels/Shell/MainWindowViewModel.cs` implements it over `Presentation/Shared/ShellTabs`) | `ConfigureServices`, last block |
| `App.axaml.cs` | rendering/infra/status-bar registrations inline — including the `Platform/` adapters (`IShellLauncher`, `ISystemClipboard`, `IBundledDocuments`, `IExportTargetWriter`, `IArtworkSource`) — plus the seven calls | `ConfigureServices` |
| `App.Plugins.cs` | `AppPlugins`, a static class beside `App` (not a partial: `SplitTypePartialRatchetTests`) — the plugins (#887): `PluginLoader` loads the plugins the build declares on this assembly (`PluginLoader.Declared`; a plugin can register a package library source, the tone importer, the AI tone anchors and the game-install reader), the merge of every module's `IPackageFeatures` into the one registration (none by default), `Activate` (hands the plugin's `IGameInstallReader` to `GameInstall` and its `IPackageToneImporter` to `PackageTones`), and the startup warning for a refused plugin. Called FIRST in `ConfigureServices` so a package source precedes `.dcsong` in the scan order. [services/contested-features.md](services/contested-features.md) § Optional plugins and package features | `AppPlugins.AddPlugins` |
| `App.Shutdown.cs` | `AppShutdown`, a static class beside `App`: `IsExiting`, `TerminateNow`, `TryBeginCleanShutdown`, the clean-shutdown sequence (`RunCleanShutdown`, pinned by `UI/CleanShutdownSequenceTests`), the state the exit paths flush (`Transport`, `ChartSynthInstruments`, set by `App` at startup), kernel32 imports. `App.ReleaseForIsolatedTeardown` stays on `App` (it owns the container field) and calls `AppShutdown.ReleaseProcessWideState` | `AppShutdown.TerminateNow` |

**Nothing outside the composition root reads `App.Services`** except the
XAML-constructed controls and render-path code on the shrink-only allowance list
in `Infrastructure/ServiceLocatorRatchetTests` (view models: none, ever). A class
DI or an owner constructs takes its dependencies through its constructor, as
REQUIRED parameters (`Infrastructure/OptionalDependencyRatchetTests` ratchets
the remaining `IFoo? foo = null` ones per project, #661) — a
`Func<T>` factory when it must not build the service early (`IDiagnosticsDialogService`
is registered with one for its transient `DiagnosticsViewModel`).

**A registration is not a use.** The reachability lints
(`PowerToolReachabilityTests`, `ServiceRegistrationReachabilityTests`) exclude *every*
`App.*.cs` file for exactly this reason — a service registered here and resolved
by nobody is a dead feature that still compiles and still passes its own unit
tests. If you add a slice file, it must match that `App.` exclusion prefix or
those guards start counting your registration as the use they exist to discount.

A new project-file format needs **both** a keyed `IChartSerializer` registration
here **and** a case in the `ext switch` in `ProjectDocumentService.ResolveFormat`
(grep `private static string ResolveFormat`) — the ONE helper both `LoadChart`
and `SaveChart` go through, and it throws `NotSupportedException` on anything
that is not `.dcproj`, `.rscp` or `.xml`.

---

## Where the per-area detail lives

Root [AGENTS.md](../../AGENTS.md) carries the cross-cutting invariants. Per-area
deep reference (read on demand, not auto-loaded):

**Every project `AGENTS.md` is now a ROUTER**, not a reference: it auto-loads for
every agent that opens a file in that project, so it carries the layout table,
the task table, the cross-cutting contracts and a ONE-LINE index of every hard
rule — and each rule's full text sits in a topic file it names. Start at the
router; it tells you the ONE extra file to open for what you are touching.

| Area | Router | Topic files |
|---|---|---|
| UI | `DotCharter.UI/AGENTS.md` | [docs/agents/ui/](ui/) |
| Services | `DotCharter.Services/AGENTS.md` (33.1 KiB (33,911 bytes)) | [docs/agents/services/](services/) — 26 files, plus 6 sub-folders |
| Rendering | `DotCharter.Rendering/AGENTS.md` (v0.56) | [docs/agents/rendering/](rendering/) — 5 files |
| Core | `DotCharter.Core/AGENTS.md` (v0.56) | [docs/agents/core/](core/) — 3 files |
| Tests | `DotCharter.Tests/AGENTS.md` (v0.56) | [docs/agents/testing/](testing/) — the router's detail (`test-layout`, `test-running`, `test-headless-ui-rules`, `test-conventions`, `test-fixtures-and-data`) and the harness files, plus the shared [testing-headless-rendering.md](testing-headless-rendering.md) |
| Analysis | `DotCharter.Analysis/AGENTS.md` (v0.56) | [docs/agents/analysis/](analysis/) — 1 files |
| JuceSharp | `JuceSharp/AGENTS.md` (v0.56) | `JuceSharp/docs/agents/` — 11 files, **inside the submodule** so a standalone clone keeps them |
| Localization | `DotCharter.Localization/AGENTS.md` | none — it is small and single-purpose |

FHP row input: `DotCharter.UI/Input/Tools/FretAnchorInteractionTool.cs` opens
`IFhpEditLauncher` with `FhpRequest.Target` (clicked track + snapped position). The two
FHP editors capture its anchor collection; `DotCharter.Core/Graphics/AnchorSpan.cs` owns
the end time shared by `ChartHitTester` and `SnapshotTimelineProjector.cs`.
