# Tone Designer (UI deep reference)

Extracted verbatim from `DotCharter.UI/AGENTS.md`. **Read this before touching
the Tone Designer dialog, its history actions, or its preview path.**

**Two different surfaces share the word "designer", and this file is the DIALOG
one.** The *Tone Designer dialog* below authors the project's Rocksmith
`Tone2014` definitions (gear slots, knob metadata, arrangement tone slots) and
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
  scrolling column for the ARRANGEMENT TONE SLOTS and the IMPORTED TONE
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
  so every list row is rebuilt every time: the arrangement slot cards, the gear
  rows and the selected slot's knobs. Two things keep that inside the budget:
  - `ArrangementSlotRows` virtualizes, so only the cards the column shows are
    built (`Perf/SurfaceShowRewarmUiPerfSmokeTests.TheToneDesigner_BuildsOnlyTheSlotCardsItsColumnShows`).
  - **Each slot is a `DotCharter.UI/Controls/DeferredAutoCompleteBox.cs`, not an
    `AutoCompleteBox` (#173).** At rest it is a bordered `TextBlock` drawn from the
    Fluent TextBox resource keys (pixel-identical in a capture); the first focus,
    by Tab or click, builds the real box in place, moves the focus into its
    `TextBox` and takes itself out of the tab order. `Text` relays both ways,
    `ItemsSource` is handed over, `AutomationProperties.Name` is copied, and at
    rest its own peer is a named Edit with a value pattern. An `AutoCompleteBox`
    is a templated `TextBox` plus a popup, ~10 ms each in Debug, five per card:
    most of what an open cost. Pinned by
    `Perf/ToneDesignerSlotEditorUiPerfSmokeTests` (an open, first or second,
    builds no `AutoCompleteBox`; a focused slot is the real box, keeps its name,
    height and tab order, edits the row, offers completion and commits on Done).
    `UI/AccessibleNameTests` lists it among the row input controls, so it must
    carry `AutomationProperties.Name` like any input.
  - Measured headless, Debug, steady state, on a busy box (medians of 15 opens,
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
  actions. Add/duplicate/delete/"Add to project" commit immediately. Slot
  assignment (per-arrangement Base/A–D rows, a `DeferredAutoCompleteBox` over the
  authored keys) flushes on close as `AssignArrangementTonesAction` — sets
  the slots plus the DERIVED `ToneNames` (distinct non-empty A–D) and
  `StartingTone` (follows base), and deliberately touches nothing when the
  row wasn't edited (imported ToneNames orderings survive). All actions in
  `DotCharter.Services/Editing/Tones/ToneDefinitionActions.cs`; undo works and the dirty
  tracker picks the edits up like any other chart action.
- **A KEY edit is a rename of the tone EVERYWHERE (#181).**
  `CommitPendingEdit` hands a changed key to `ToneKeyEdits.PlanRename` with the
  buffered body as the replacement, so the definition, every arrangement's slots,
  starting tone and declared names, and every tone change move as ONE undo step;
  The rename then `RetargetSlotRows` the
  open slot cards to the new key, or `CommitSlotAssignments` would read
  the stale row text as an edit and write the old key back on close. Rules and
  the collision policy: [../services/editing-invariants/undo.md](../services/editing-invariants/undo.md).
  `ToneDesignerViewModelTests.A_key_edit_renames_the_tone_everywhere_as_one_undo_step`.
- **A slot naming a key the project has no tone for is MARKED in place (#195).**
  `ToneDesignerArrangementItem.IsTone{Base,A,B,C,D}Undefined` read the designer's
  live `ProjectTones` (key match, trim- and case-insensitive, like the Song tab's
  mark) and follow the slot text as it is typed; `OnTonesChanged` re-asks every
  row after an add, a key edit or a delete. The view puts the dialog grammar's
  notice strip (`Border.DlgStrip.Notice`, the twin of the Inspector's
  `FieldIssue.Warn`) under the field, with the Song tab's words
  (`Inspector_Tones_NotDefined` / `…Tip`). Pinned by
  `ToneDesignerViewModelTests.A_slot_naming_an_undefined_key_is_marked_and_the_mark_follows_the_tones`
  and `Perf/DialogConstructionUiPerfSmokeTests.ToneDesigner_MarksTheSlotThatNamesAnUndefinedKey_AndOnlyThatOne`.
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
  build time. The per-arrangement slot rows need no passthrough any more: they are
  committed to the arrangements when the designer closes, and the export reads the
  arrangements. "Add to project" and "Add all" copy bodies verbatim into the project.
  The card shows only while the list holds something.
- **One "Import…" button (`ImportCommand`, #1143)** with one file picker. The CONTENT says what the file is:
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

