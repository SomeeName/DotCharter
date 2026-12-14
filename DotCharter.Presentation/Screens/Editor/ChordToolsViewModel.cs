using CommunityToolkit.Mvvm.Input;
using DotCharter.Localization;
using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Maintenance;
using DotCharter.Services.State;

namespace DotCharter.Presentation.Screens.Editor;

/// <summary>
///     The chord verbs the Edit, Tools and Arrangement menus, the keys and the command palette run on the selection:
///     chord flags, power chords, merging and splitting, fingering toggles, ghost gems and tapped harmonics, the hand-shape
///     template and the vocal at the playhead. Each verb's outcome goes to the status line as one line.
/// </summary>
public sealed partial class ChordToolsViewModel(IChordEditingMaintenance chords, ProjectState state, ILocalizationService localization)
{
    [RelayCommand]
    private void ApplyHandShapeTemplateToChords() => Show(chords.ApplyHandShapeTemplateToSelectedChords());

    [RelayCommand]
    private void InsertVocalAtPlayhead() => Show(chords.InsertVocalAtPlayhead());

    [RelayCommand]
    private void ToggleChordSplit() => Show(chords.ToggleSelectedChordSplit());

    [RelayCommand]
    private void ToggleChordOnlyBox() => Show(chords.ToggleSelectedChordOnlyBox());

    [RelayCommand]
    private void ToggleChordPassOtherNotes() => Show(chords.ToggleSelectedChordPassOtherNotes());

    [RelayCommand]
    private void ConvertToPowerChordSmall() => Show(chords.ConvertSelectedNotesToPowerChord(big: false));

    [RelayCommand]
    private void ConvertToPowerChordBig() => Show(chords.ConvertSelectedNotesToPowerChord(big: true));

    [RelayCommand]
    private void MergeNotesIntoChord() => Show(chords.MergeSelectedNotesIntoChords());

    [RelayCommand]
    private void ToggleOctaveFingering() => Show(chords.ToggleTwoFretOctaveFingering());

    [RelayCommand]
    private void TogglePowerChordFingering() => Show(chords.TogglePowerChordFingering());

    [RelayCommand]
    private void MutedStrumsToChord() => Show(chords.ConvertMutedStrumsToChords());

    [RelayCommand]
    private void ToggleGhostGems() => Show(chords.ToggleGhostGems());

    [RelayCommand]
    private void TappedHarmonic() => Show(chords.MakeTappedHarmonic());

    [RelayCommand]
    private void SplitChordsIntoNotes() => Show(chords.SplitSelectedChordsIntoNotes());

    private void Show(CommandResult result) => state.Show(result, localization);
}
