# Editor keyboard input (UI router)

One file per subject under `editor-input/`. Read the one you need:

- [string-edit-and-chord-verbs.md](editor-input/string-edit-and-chord-verbs.md) — the string-edit mask; splitting a hand shape; the chord-template trap
- [chord-verbs.md](editor-input/chord-verbs.md) — what a keyboard verb means on a CHORD, and how far it reaches: a technique key follows the Inspector's pinned "Apply to" ladder while it is on screen (#604); the chord-template panel's ladder
- [pointer-wheel-and-clicks.md](editor-input/pointer-wheel-and-clicks.md) — the pointer wheel; right-click; double-click, pan aliases and the cursor; the time ruler
- [tools-and-pointer-drag.md](editor-input/tools-and-pointer-drag.md) — the editor tools are transient; what a pointer drag owes the chart; dragging a tone change on the Tone row and Esc cancelling a drag (#881); where the detail lives

## Pick slide

`PickSlide` (`Ctrl+Shift+L`) converts resolved sounds toward the nut, flips an all-scrape
selection, or places one split chord on the two lowest strings at the keyboard pen.
It honours the string mask when choosing sounds, converts a chord as a whole and stays
off the Inspector's "Apply to" ladder. Selection and hand-shape cuts around scrapes share its undo node.
It sets the pick-scrape mark (`IGuitarSound.PickScrape`); the menu row lives in Edit ▸ Technique ▸ Marks.

## Section and phrase keys (#1457)

EOF's chords. `PlaceSection` (`Shift+S`) and `PlacePhrase` (`Shift+P`) open one small hosted dialog
(`IPlaceMarkerScreen`, `Presentation/Screens/Dialogs/PlaceMarkerViewModel.cs`) at the playhead snapped by the
editor's own grid snap, the one notes use (`IChartEditorSurface.SnapToGrid`: the toolbar's Grid snap, and a note
start nearer than the grid line wins), #1467; the "where" line reads `M21 beat 2.5`. Sections pick from the closed Rocksmith list
(last used preselected, typing filters, `SectionNameSearch`) and write through `SectionMarkerWrite`, the
timeline popover's own edit; phrases take free text, prefilled with the next `pN`. A spot that already has
that kind of marker (within `EventMarkerEdit.EventToleranceMs`) opens with its name and Enter renames it: one phrase per spot. `StampSection`
(`Shift+M`) repeats the last section without a dialog (`SectionStampKey`); it and the two dialogs say on
the status line why when they cannot act, never skip silently. Wave 5 of
`JsonConfigurationService.NormalizeKeybinds` moved the old `Shift+S` stamp and leaves a new verb unbound
when its chord is already taken. Tests: `PlaceMarkerViewModelTests`, `SectionStampKeyTests`,
`PhraseMarkerEditsTests`, `Perf/PlaceMarkerDialogUiPerfSmokeTests`. The Phrases row's right-click menu
offers the same phrase dialog for the clicked spot, snapped the same way (`PlaceMarkerRequest.Target`, #1462).

## MIDI controller binds (#310)

A MIDI press is a second door into the SAME verbs: `UI/Input/MidiBindingDispatch`
hears `IMidiTriggerInput.Pressed` (UI thread), looks the trigger up in
`ProjectState.Keybinds.FindMidiVerb` and runs `ChartKeybindHandler.HandleVerb(verb)`
— the action registered under the verb's `KeybindConfig` property name, with the
same open-dialog block and the same usage id as the chord. It routes only where a
key would (`IsChartEditorVisible`, palette closed), so a press while Settings is
learning runs nothing; `MainWindow.RequestChartFrame` redraws after it. A verb whose
chord was cleared still runs from its pad (`HandleVerb` indexes every registration,
bound or not). A new keybind verb is MIDI-bindable for free IF it is registered as
`Register(() => …Keybinds.<Verb>, …)`; a computed-chord family must join
`KeybindConfig.MidiUnbindableVerbs` — `UI/MidiBindingDispatchTests` fails otherwise.
Binds and rebinding UX: [settings.md](settings.md) (the Keybinds tab).

