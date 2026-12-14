# Tone Designer (UI deep reference)

Extracted verbatim from `DotCharter.UI/AGENTS.md`. **Read this before touching
the Tone Designer dialog, its history actions, or its preview path.**

**Two different surfaces share the word "designer", and this file is the DIALOG
one.** The *Tone Designer dialog* below authors the project's Rocksmith
`Tone2014` definitions (gear slots, knob metadata, which tones each arrangement uses) and
opens from Tools → Tone Designer. The rig's *"Design a tone"* panel is an AI
prompt over the in-house DSP chain and is documented in
[pedalboard/ai-tone-design.md](pedalboard/ai-tone-design.md) — since W4
(2026-09-16) it is the left column of the Amp & FX rig's **Tones mode**, not a
drawer. They share no view, no view model and no service; the only thing they
have in common is that both end up applying a tone through `DcRigApplier`, and
[pedalboard/editor-host.md](pedalboard/editor-host.md) is where the rule about
the THREE owners of that chain lives.

## Tone Designer (in-editor Tone2014 authoring, 0.16 2.6)

- `IToneDesignerScreen` on the dialog host (since 2026-09-22): Presentation's
  `Screens/Dialogs/ToneDesignerViewModel` (+ `.Import.cs`), one instance per open,
  with its editor `ToneEditorViewModel`, `ToneGearSlot`, the rows in
  `ToneDesignerItems.cs` and the preview in `TonePreviewSession`; the view is still
  `Views/Dialogs/ToneDesignerDialogView` (Tools → Tone Designer, palette
  `tools.toneDesigner`, and the export dialog's button, all through `IDialogs`; the
  host draws it above the legacy export dialog). Done answers true and Esc false,
  and BOTH commit what is buffered. Authors the project's
  full Rocksmith tones (`ChartProject.ToneDefinitions`) DLC-Builder-style:
  tone list CRUD, 14 gear slot pickers (amp/cab/pre 1-4/loop 1-4/rack 1-4)
  sliced from `RsGearCatalog.Shared` via the pure `RsToneAuthoring` helpers,
  knob sliders from the catalogue's `RsGearKnob` metadata (enum knobs =
  ComboBox), volume + up to 3 descriptors.
- **The BODY is the owner's mockup (`Editor Dialogs.dc.html`, `tone()`), rebuilt
  in 0.51** — a 1160 px card over a 560 px body of THREE columns: 196 px of
  project tones (+ Add / Duplicate / Delete under them), the flexible editor
  (key + name, volume, descriptors, then the 14 gear slots), and a 360 px
  scrolling column for the ARRANGEMENT TONE CARDS and the IMPORTED TONE
  DEFINITIONS. Those last two used to be collapsed `Expander`s under the editor,
  i.e. the two things the dialog exists to produce were the two things it hid;
  do not put them back behind a disclosure.
  - **The 560 px is a WISH, not a size (#210).** The body is
    `ToneDesignerBody`, a `Controls/YieldingHeightDecorator` with
    `PreferredHeight="560"`: it asks for 560 whatever the content (the card keeps
    its height as tones come and go) and takes what the clamped card leaves it.
    A plain `Height="560"` here, as the last child of the card's `DockPanel`, was
    arranged 560 tall in the ~430 px a 1280×720 window leaves and painted over
    the subtitle and Done. At 1920×1080 the body is 560 either way (captures
    byte-identical). Pinned by `Perf/DialogWindowFitUiPerfSmokeTests`, which also
    holds every other hosted dialog to the same head / body / footer relation at
    1280×720.
  - **The footer row has no spare width.** A footer that wraps onto a second line
    takes its height from the body once the card is clamped: in German, "Play
    bars" dropped a line and a 1920×1080 window lost 2 px of the 560. Preview's
    greyed reason (`ToneActionReason`) therefore stands UNDER the toggle in
    `PreviewColumn`, not beside it (`UI/ToneDesignerReasonMarkupTests`). Run
    `DialogWindowFitUiPerfSmokeTests` in de-DE and ja-JP after any footer change.
  - **The gear PICKER is per row now, revealed by
    `$parent[ListBoxItem].IsSelected`, not one shared ComboBox re-pointed at the
    selected slot.** That shared box is what made an `ItemsSource` swap write
    null through `SelectedGearSlot.SelectedOption` (owner-reported crash
    2026-07-19); the view model's null guard stays as the belt to this brace.
    If that ancestor binding ever fails to resolve, every row stays collapsed
    and the dialog silently becomes a read-only list of gear — a working layout
    with the feature gone, which is why
    `Perf/DialogConstructionUiPerfSmokeTests
    .ToneDesigner_LaysOutThreeColumns_MarksItsRows_AndOpensThePickedGearSlot`
    asserts exactly one picker is visible and that it follows the selection.
  - **The gear picker is a drop-down with a search box (#6, #1143):** the selected row's picker is
    `DotCharter.UI/Controls/DeferredChoiceBox.cs`. Closed it is a field (`GearPickerField`) that shows the
    chosen gear and takes no text. A click, Enter, Space, Down, F4 or typing opens a `Popup` (built on the
    first open, so opening the dialog builds none) with an EMPTY, focused search box over the whole list;
    "(empty)" is a row like any other and never text. Typing filters by a case-insensitive substring of the
    display name OR the gear key (`ISearchableChoice.SearchKey`; a separate interface because
    `ContractBindingLintTests` wants every `IToneChoice` member bound by XAML). Up/Down/Page move, Enter or a
    tap on a row picks; Escape, Tab and a click elsewhere keep the old choice. Only a pick writes
    `SelectedItem`; the list's own selection is just the highlight. The list closes when its row folds away, and
    the dialog closes it when an undo, a redo or another tone reloads the rows (#1151). While it is open Ctrl+Z and
    Ctrl+Y belong to the search box and never reach the tone, also with nothing typed. Knob enum pickers stay `ComboBox`es.
    Pinned by `Perf/ToneDesignerGearSearchUiPerfSmokeTests` and `Perf/ToneDesignerGearRemoveUiPerfSmokeTests`.
  - **Gear moves between slots (#1143):** drag a filled row's heading line onto another slot, or press
    Alt+Up / Alt+Down on the row (`Views/Dialogs/GearRowDrag.cs`; pointer capture, not OS drag and drop). The
    rules are `ToneEditorViewModel.MoveGear.cs`: both slots must accept what they end up with, a filled target
    swaps, the knob values travel, and it is one undo step. The row under the pointer wears `GearDropOk` or
    `GearDropNo`, and a refusal is written under the list (`GearMoveNote`). A press on the heading selects its
    row on the RELEASE, because opening a row moves the rows below it. Pinned by
    `Perf/ToneDesignerGearDragUiPerfSmokeTests` and `ToneDesignerViewModelTests.ExportAndMove.cs`.
  - **The list is a Fire card (#329):** `Views/Dialogs/DialogStyles/GearPicker.axaml`
    (class `GearPicker`, included from `DialogStyles.axaml`) styles the rows; `GearPickerParts.cs`
    builds the card at the field's width, heads each group outside the row's highlight (`GearPickerRow`;
    `IGroupedChoice`, implemented by
    `ToneGearOption`), marks the picked gear, highlights the typed text in the rows and shows a
    `GearPicker_NoMatch` row (`GearNoMatchChoice`) when nothing matches. Pinned by the two
    #329 facts in `Perf/ToneDesignerGearSearchUiPerfSmokeTests`.
  - **Delete removes ONLY the definition (#447, like DLC Builder):** no prompt. `DeleteToneCommand` (button, or the Delete key on
    the `ProjectToneList`) is one `UpsertToneDefinitionAction`; slots, starting tone, declared names and tone changes keep the key
    (export validation / `ToneKeyRepair` report the undefined key). The dialog binds Ctrl+Z / Ctrl+Y / Ctrl+Shift+Z itself
    (`ToneDesignerDialogView.axaml.cs`, `UndoCommand`/`RedoCommand`: the main window chord is blocked behind a dialog).
    Pinned by `Perf/ToneDesignerDeleteKeysUiPerfSmokeTests` and `ToneDesignerViewModelTests`.
  - It speaks the shared dialog grammar (`Views/Dialogs/DialogStyles.axaml`) and
    added three marks to it that the vocabulary lacked: `ListBox.DlgList` (a
    list whose rows are PICKED — container chrome neutralized so the row's own
    `Border.DlgListRow` carries hover/focus/selected), `TextBlock.DlgRowMeta`
    (+`.Dim`, the mono fact at the end of a row — what is loaded in this slot,
    `(empty)` quieter) and `Border.DlgTag`. `Button.DlgLink` also learned
    `ToggleButton` for the footer's two-state "Preview" — an Avalonia type
    selector matches its type EXACTLY, so `Button.DlgLink` never reached it.
- **An open costs its ROWS (#141, #173).** The view model is new on every open,
  so every list row is rebuilt every time: the arrangement cards, the gear
  rows and the selected slot's knobs. `ArrangementToneRows` virtualizes, so only the cards
  the column shows are built (`Perf/SurfaceShowRewarmUiPerfSmokeTests.TheToneDesigner_BuildsOnlyTheArrangementCardsItsColumnShows`).
  Until #1275 each card held five slot fields (`DeferredAutoCompleteBox`, #173); a card is
  now a tick and a star per tone, plain `CheckBox` / `ToggleButton` rows.
  - Measured before #1275 (with the slot fields), headless, Debug, steady state, on a busy box (medians of 15 opens,
    two runs): 2 arrangements / 5 tones 133-285 ms before, 96-162 ms after;
    6 arrangements / 27 tones 143-197 ms before, 93-103 ms after. A slot's first
    focus costs ~7-10 ms (30-50 ms the first time in the process). What is left
    is the layout of the new rows; the view model and `ShowAsync` together are
    ~4 ms. The release build's `Surface 'Dialog IToneDesignerScreen' shown in N
    ms` log line is the number to judge.
  - Two levers measured and NOT taken: building each gear row's picker only when
    the row opens (a `ContentControl` whose template is never applied while
    hidden) saved two `ComboBox`es and nothing measurable, because the gear list
    already virtualizes; and keeping the view model or its rows across opens
    fights the hosted dialog's one-instance-per-open contract
    ([dialogs/hosted-dialogs.md](dialogs/hosted-dialogs.md)). Recycling does not
    save the rows either: Avalonia 12 clears a recycled container's content
    (dropping its template child) and takes it out of the tree.
- **Volume matches DLC Builder:** a `NumericUpDown` (`VolumeInput`, 0.1..36, F1) and a `Slider` (`VolumeSlider`)
  between a quiet and a loud speaker icon, both over `Editor.VolumeAttenuation` — the POSITIVE number
  (12.0 for -12 dB). The stored value stays `Editor.VolumeDb` (negative dB, the Rocksmith body); the
  attenuation is the same buffered edit seen from the other sign, so it flushes as one history action.
- **History granularity rule:** gear/knob/volume/descriptor edits BUFFER in the
  editor and flush as ONE `UpsertToneDefinitionAction` (body re-serialized by
  `RsToneJsonWriter`) on tone switch / dialog close — never per-knob history
  actions. Add/duplicate/delete/"Add to project" commit immediately.
- **Tone ticks and the default star (#1275), no slot row.** Each arrangement card
  (`ToneDesignerArrangementItem`, one `ToneDesignerToneMark` per project tone, then one per
  ticked name the project has no body for, marked with the Song tab's words) shows a tick
  (the arrangement uses the tone, `Arrangement.ToneNames`) and a star (its default,
  `ToneBase` + `StartingTone`). Each is ONE undo step at once, built by
  `ArrangementToneTicks` (Services: `TickAction`, `UntickAction`, `DefaultAction`). An
  untick the chart still needs (tone changes switch to it, or it is the default) is
  refused: the card's `RefusalNote` says why, and the box shows the tick again (the binding drops the
  mark's re-raised value while the box writes, so `ToneDesignerDialogView.OnToneMarkChanged` puts the box back
  after the click; the edits themselves are `ToneMarkEdits`). Starring
  an unticked tone ticks it; the old default stays ticked. The card counts the tones
  (`Dialog_Tones_ToneCount`) and, past `ToneSlotPlan.TonesWithoutMod` switched tones,
  says the rest need the Extended Range mod. Export works the slots out with
  `ToneSlotPlanner` (#1274), and each tone wears the slot it will get (`ToneSlotTag`,
  `ToneDesignerArrangementItem.SlotText`: "Base", "Slot A".."Slot Z", "Base, Slot A" for an
  imported default that also sits in A, "No slot" past Z, nothing for a tone no change
  switches to), so what the old Base/A-D row showed is still on screen. All actions in `DotCharter.Services/Editing/Tones/`;
  pinned by `ToneDesignerViewModelTests.Ticks.cs` and
  `Perf/DialogConstructionUiPerfSmokeTests.ToneDesigner_ShowsATickAndAStarPerTone_AndARefusedUntickSaysWhy`.
  The event dialog's tone picker lists only the arrangement's ticked tones, then
  "Add tone…" (`EventViewModel.AddTone`: a new default tone, ticked, one undo step).
- **A KEY edit is a rename of the tone EVERYWHERE (#181).**
  `CommitPendingEdit` hands a changed key to `ToneKeyEdits.PlanRename` with the
  buffered body as the replacement, so the definition, every arrangement's slots,
  starting tone and declared names, and every tone change move as ONE undo step;
  the cards then read the arrangements again. Rules and
  the collision policy: [../services/editing-invariants/undo.md](../services/editing-invariants/undo.md).
  `ToneDesignerViewModelTests.A_key_edit_renames_the_tone_everywhere_as_one_undo_step`.
- **Preview contract (mirror of `RsTonePlaybackCoordinator`):** the Preview
  toggle converts the edited tone via `RsToneConverter.ConvertFilled` and
  applies it with the DI `DcRigApplier` off the UI thread (latest-wins version
  counter); the user's chain is snapshotted ONCE per preview session and
  restored verbatim on preview-off AND on dialog close — never leave the
  preview rig behind; the host disposing the dialog restores it too.
  **Live edits reach the chart's playback (#139):** every buffered change is handed
  to `IChartToneLiveEdit` (the shell's `ToneRigViewModel`, coalesced at Background
  priority) under the tone's COMMITTED key, and `ChartTonePreviewController`
  re-prepares the project's tones with that body laid over the committed one, so
  the tone at the playhead — Volume included — is heard as it is edited. Not while
  this dialog's own Preview holds the rig (two writers, one rig); closing ends it.
  `ToneDesignerViewModelTests.AnEdit_IsHeardLive_UnderTheCommittedKey_UntilTheDesignerCloses`.
  **The target is switchable (tonelab):** "Preview in: DotCharter rig / Rocksmith"
  (`TonePreviewTargets`, the view model's preview argument, routes to the chosen one);
  both targets implement `ITonePreviewTarget` and keep this contract, and Rocksmith is disabled with its reason until a tonelab session is
  ready — [../services/tonelab-bridge.md](../services/tonelab-bridge.md).
  `NullDspChainService` ⇒ `TonePreviewSession.IsAvailable` false, the toggle is
  greyed with its reason. VM logic is headless-testable (`ToneDesignerViewModelTests`
  over `FakeDspChainService`; `TonePreviewSession.OffThreadRunner` is the inline-run
  test seam).
- The imported-tones list (an import that held several tones) is a session-only passthrough for the
  export, kept in `DialogMemory.ImportedTones` for the project it was imported for
  (held weakly) and read back by the export dialog through
  `DialogMemory.ImportedToneBodiesFor(project)` — the authored set overlays it at
  build time. Ticks and stars land on the arrangements at once, and the export reads the
  arrangements. "Add to project" and "Add all" copy bodies verbatim into the project.
  The card shows only while the list holds something.
- **One "Import…" button (`ImportCommand`, #1143)** with one file picker. DotCharter's own files go first, by extension
  (#1187): `DotCharterToneFiles` (Services) reads a `.dcsong` through the untrusted `DcSongPackage` and a `.dcproj` /
  `.rscp` through the project parser, and takes the project's tone definitions. No add-on, nothing written. For
  everything else the CONTENT says what the file is:
  `ToneFileImport.IsBinaryAsync` sends a binary file to the package reader (`PackageTones`; the tree holds no
  container magic, #892), and
  `RsToneFileReader` (Tone) tells a tone JSON body, `Tone2014` XML (either DataContract namespace) and a
  `.rs2dlc` project's `Tones` array apart. Without the package reader the picker and the tip leave packages
  out, and a package picked anyway is refused in words. One tone is added at once, several go to the
  imported-tones list; every add is ONE undo step, and a key the project owns is skipped and named in
  `ImportStatus`. A bad file is a status line + log.
- **"Export…" (`ExportToneCommand`)** commits the buffered edit and writes the selected tone through
  `ToneFileExport` (Services): the stored JSON body, or for an `.xml` name `RsToneXmlWriter`'s Toolkit
  `Tone2014` XML (alphabetical element order is the format; pedal skins are not in it).
- **The rail is three rows of two** (`ToneRailActions`): Add / From tone rig, Duplicate / Delete, Import /
  Export; Undo and Redo are icons beside the PROJECT TONES caption. The first column is content-sized so no
  label clips in German or Japanese (`DialogConstructionUiPerfSmokeTests.ToneDesigner_TheRail_IsThreeRows_AndNothingIsClipped`).

## The sound card (#1603)

The right column starts with the selected tone's measured sound: a small EQ curve (`Controls/SoundSummaryCurve`) and
rows for gain, drive, modulation and echo. `ToneSoundSummaryCardViewModel` (Presentation) converts the edited tone
(`Editor.BuildTone`) and hands it to `Tone/Audio/Dsp/Spectrum/ToneSoundSummarizer` on the offline rig
(`IOfflineRigHost`, never the live chain) 300 ms after the last edit; only the newest request lands. Without the
native engine the card says so. The same summary is `get_tone_summary` over MCP. Smoke test:
`Perf/ToneSoundSummaryCardUiPerfSmokeTests`.

## From the tone rig (the inverse of `RsToneConverter`)

**"From tone rig…"** (`ImportFromToneRigCommand`, beside Add) builds the closest
catalogue-valid Rocksmith tone for the rig being played and opens a review over the dialog
before anything is written.
The flow is its own collaborator, `Screens/Dialogs/ToneDesignerRigImport` (the designer holds it
lazily and hands it a `ToneDesignerRigImportHost`), not more partial of the view model. The
review is modal, so the fake's `WithRigImportOpen()` is deliberately NOT a `Variants` entry (it
covers the footer every variant is graded on); `RigToneImportReviewUiPerfSmokeTests` lays it out.

- **No second mapping.** `DotCharter.Tone/Audio/Dsp/RsToneConversion/RigToRsToneConverter`
  answers each rig module with the catalogue gear whose FORWARD conversion
  (`RsToneConverter.ConvertGear`) lands on the same module and model (`RigToRsGearIndex`, built
  per catalogue + overrides + game tables), then searches that gear's knobs inside their
  catalogue ranges until the forward conversion reproduces the module's params
  (`RigToRsKnobSearch`: per-knob grid, a stepped ternary or golden-section refinement, snapped to
  the knob's step, never clamped after the fact). Ties: exact model, longest run (cab + mic
  layer), a pedal over a rack before the amp, closest params, guitar gear over its `Bass_` twin.
- **Every loss is named** (`RigToneLossKind`, worded by `RigToneImportReviewViewModel.LossKey`):
  a NAM capture (a catalogue amp stands in at default knobs), an external IR, bypassed or
  unreached modules, split routing, a second amp/cabinet, a rack moved behind the cabinet, a
  nearest model, knobs below 95 % match. A rail over four slots REFUSES the tone (Accept greyed,
  `RigImport_Refused`) until the user unticks gear. Tested by `RigToRsToneConverterTests`
  (round trip for every ✅ gear in rs-tone-coverage.md, comparing the forward conversion: many
  cabinets and some pedals are indistinguishable from each other on the rig and come back as
  a twin).
- **The rig is the player's own** (`TonePreviewSession.CurrentRig`: the restore point while
  Preview holds the chain). The conversion runs off the UI thread
  (`ToneDesignerViewModel.RigImportRunner`).
- **Accept is ONE undo step** through `Services/Editing/Tones/RigToneImport`: a new tone
  (`ToneRig`, made unique) declared in Base when it is empty, else the first free A–D slot; or
  the edited tone's body replaced in place (key, name, slots untouched). The catalogue gate
  (`RsToneCatalogValidation.Require`) runs first and refuses, never repairs.
- The review is its own view, `Views/Dialogs/RigToneImportReviewPanel.axaml`, hosted in a
  `ContentControl` over the card (a closed review is no control). Not a fake variant: it covers
  the footer every variant is graded on; `Perf/RigToneImportReviewUiPerfSmokeTests` lays it out.
- **Not done:** a closeness measured by RENDERING both chains (`MatchScale`) — the score shown is
  the param match through the forward converter; the VST chain is not read (it is not part of
  the DSP chain the snapshot sees); and the rig's own "Send to Tone Designer" entry point.

