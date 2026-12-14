using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Input;
using DotCharter.Presentation.Dialogs;

namespace DotCharter.Presentation.Contracts.Dialogs;

/// <summary>
///     The Tone designer: the project's own Rocksmith tone definitions (a list, and an
///     editor over the selected one), which tones each arrangement uses and its default
///     tone, and tones imported from another package. Edits are buffered and land as ONE
///     undo step per tone; a tick or a star is one undo step at once. Preview routes the
///     edited tone through the live rig and puts the player's own rig back after.
///     <see cref="IDialogScreen{TResult}.Result" /> is true once closed through Close.
/// </summary>
public interface IToneDesignerScreen : IDialogScreen<bool>
{
    IReadOnlyList<IProjectTone> ProjectTones { get; }

    bool HasProjectTones { get; }

    IProjectTone? SelectedTone { get; set; }

    bool HasSelectedTone { get; }

    /// <summary>The selected tone's editor; its fields mean nothing while <see cref="HasSelectedTone" /> is false.</summary>
    IToneEditor Editor { get; }

    /// <summary>Why Preview, Duplicate and Delete are greyed; empty while all three are live.</summary>
    string ToneActionUnavailableReason { get; }

    bool HasToneActionUnavailableReason { get; }

    /// <summary>A native rig AND a selected tone.</summary>
    bool CanPreviewNow { get; }

    bool IsPreviewOn { get; set; }

    /// <summary>Where Preview is heard: the DotCharter rig (default) or Rocksmith through tonelab.</summary>
    IToneDesignerPreviewTargets PreviewTargets { get; }

    /// <summary>Plays a range of bars of the open arrangement through the live rig.</summary>
    IToneDesignerPlayBars PlayBars { get; }

    /// <summary>The selected tone's measured sound: its EQ curve, gain, drive, modulation and echo.</summary>
    IToneSoundSummaryCard SoundSummary { get; }

    /// <summary>Each instrumental arrangement with a tick and a star per tone: the tones it uses and its default.</summary>
    IReadOnlyList<IToneArrangementRow> Arrangements { get; }

    bool HasArrangements { get; }

    IReadOnlyList<IImportedTone> ImportedTones { get; }

    bool HasImportedTones { get; }

    /// <summary>Raised after an import put tones in <see cref="ImportedTones" />, so the view can scroll the list into view.</summary>
    event EventHandler? ImportedTonesListed;

    /// <summary>What the last import, add or generate did.</summary>
    string ImportStatus { get; }

    ICommand AddToneCommand { get; }

    ICommand DuplicateToneCommand { get; }

    /// <summary>Removes ONLY the selected tone's definition, at once and without a prompt (the Delete key on the list does the same).
    /// Slots, starting tone, declared names and tone changes keep the key. One undo step.</summary>
    ICommand DeleteToneCommand { get; }

    /// <summary>Ctrl+Z while the designer is open: the app's one history, which the main window's chord cannot reach behind a dialog.</summary>
    ICommand UndoCommand { get; }

    /// <summary>Ctrl+Y / Ctrl+Shift+Z while the designer is open.</summary>
    ICommand RedoCommand { get; }

    /// <summary>The user let go of a control or left a field: the next edit is a new undo step (so a drag is one step), and a typed key is recorded when <paramref name="leavingField" />.</summary>
    void EndEditGesture(bool leavingField = false);

    /// <summary>One picker for a package, a tone file or a DLC Builder project, told apart by content. One tone is added at once;
    /// several are listed in <see cref="ImportedTones" /> to choose from. A key clash is named in <see cref="ImportStatus" />.</summary>
    ICommand ImportCommand { get; }

    /// <summary>What <see cref="ImportCommand" /> reads in this build: packages only with the package reader.</summary>
    string ImportTip { get; }

    /// <summary>Writes the selected tone, as it is on screen, to a .tone2014.json or .tone2014.xml file.</summary>
    ICommand ExportToneCommand { get; }

    /// <summary>Copies an imported tone (the parameter, an <see cref="IImportedTone" />) into the project.</summary>
    ICommand AddImportedToProjectCommand { get; }

    /// <summary>Copies every listed tone whose key the project does not have, as ONE undo step; the others are named.</summary>
    ICommand AddAllImportedCommand { get; }

    /// <summary>The search over the tones of the user's other projects; what matches is listed in <see cref="ImportedTones" />.</summary>
    IToneProjectSearch ProjectSearch { get; }

    /// <summary>Opens <see cref="RigImport" />: the closest Rocksmith tone for the rig being played, every loss named.</summary>
    ICommand ImportFromToneRigCommand { get; }

    /// <summary>The open "from tone rig" review over the dialog, or null while none is open.</summary>
    IRigToneImportReview? RigImport { get; }

    /// <summary>
    ///     "In the game": every project tone as the game will read it, listed on request before any file is written:
    ///     the game gear each piece maps to, gear with no mapping, knobs clipped or dropped, and the tone volume.
    /// </summary>
    IExportPreview ToneExport { get; }

    /// <summary>Commits the pending edit, stops a preview, and closes.</summary>
    ICommand CloseCommand { get; }
}

/// <summary>The selected tone's fields, gear and knobs.</summary>
public interface IToneEditor : INotifyPropertyChanged
{
    /// <summary>An invalid or duplicate key is flagged and never committed.</summary>
    string EditKey { get; set; }

    string EditName { get; set; }

    string KeyError { get; }

    bool HasKeyError { get; }

    /// <summary>The Volume as DLC Builder shows it: the attenuation as a positive number (12.0 for -12 dB; the stored value is the negative dB). Setting clamps to the range.</summary>
    double VolumeAttenuation { get; set; }

    double VolumeAttenuationMin { get; }

    double VolumeAttenuationMax { get; }

    /// <summary>"None" first, then every descriptor Rocksmith knows.</summary>
    IReadOnlyList<IToneChoice> DescriptorOptions { get; }

    IToneChoice Descriptor1 { get; set; }

    IToneChoice Descriptor2 { get; set; }

    IToneChoice Descriptor3 { get; set; }

    /// <summary>Amp, Cabinet, Pre 1–4, Loop 1–4, Rack 1–4.</summary>
    IReadOnlyList<IToneGearSlot> GearSlots { get; }

    IToneGearSlot? SelectedGearSlot { get; set; }

    /// <summary>Why the last move of gear did nothing; empty after one that worked.</summary>
    string GearMoveNote { get; }

    bool HasGearMoveNote { get; }

    /// <summary>Whether <paramref name="to" /> takes the gear of <paramref name="from" /> (and, when filled, the other way round: it swaps).</summary>
    bool CanMoveGear(IToneGearSlot from, IToneGearSlot to);

    /// <summary>Moves gear and its knob values, swapping with a filled target, as ONE undo step; a refusal sets <see cref="GearMoveNote" />.</summary>
    bool MoveGear(IToneGearSlot from, IToneGearSlot to);

    /// <summary>The keyboard's move: to the next slot up (-1) or down (1) that takes the gear.</summary>
    bool MoveGearBy(IToneGearSlot from, int direction);
}

/// <summary>
/// The Tone designer's sound card: the selected tone measured offline through its whole chain
/// (never the live rig), refreshed a moment after each edit.
/// </summary>
public interface IToneSoundSummaryCard : INotifyPropertyChanged
{
    /// <summary>The EQ curve's levels (dB against its median), low band first; empty while no measurement is shown.</summary>
    IReadOnlyList<double> EqCurveDb { get; }

    /// <summary>The curve's frequency span, as "40 Hz – 16 kHz".</summary>
    string EqRangeText { get; }

    /// <summary>A measurement is shown.</summary>
    bool IsReady { get; }

    /// <summary>Measuring, unavailable or failed; empty while <see cref="IsReady" />.</summary>
    string StatusText { get; }

    bool HasStatus { get; }

    string GainText { get; }

    string DriveText { get; }

    string ModulationText { get; }

    string EchoText { get; }
}

/// <summary>
/// The Preview target switch. Rocksmith is selectable only while a tonelab session is
/// ready; otherwise it is shown disabled with <see cref="InGameUnavailableReason" />.
/// <see cref="Status" /> is the last in-game send's result (an error, or the added latency).
/// </summary>
public interface IToneDesignerPreviewTargets : INotifyPropertyChanged
{
    bool IsClone { get; set; }

    /// <summary>Refused (stays false) while <see cref="CanUseInGame" /> is false.</summary>
    bool IsInGame { get; set; }

    bool CanUseInGame { get; }

    string InGameUnavailableReason { get; }

    bool HasInGameUnavailableReason { get; }

    /// <summary>Rocksmith is chosen but the game never played the tone it accepted; empty otherwise.</summary>
    string InGameLoadFailure { get; }

    bool HasInGameLoadFailure { get; }

    /// <summary>Looks for a running Rocksmith with tonelab again (the newest when there are several).</summary>
    System.Windows.Input.ICommand ReconnectCommand { get; }

    /// <summary>A launcher is present (an optional plugin): <see cref="LaunchCommand" /> starts Rocksmith with tonelab.</summary>
    bool CanLaunch { get; }

    System.Windows.Input.ICommand LaunchCommand { get; }

    /// <summary>While Rocksmith is chosen and DotCharter is on ASIO: the game needs the device, so say what to do.</summary>
    string AsioNote { get; }

    bool HasAsioNote { get; }

    string Status { get; }

    bool HasStatus { get; }
}

public interface IToneChoice
{
    string DisplayName { get; }
}

/// <summary>A choice a type-to-filter picker can also find by something other than its name (a gear's catalogue key).
/// A control capability, not a view binding: the picker reads it, no XAML binds it.</summary>
public interface ISearchableChoice : IToneChoice
{
    string SearchKey { get; }
}

/// <summary>A choice a picker lists under a heading (a gear's category). Choices of one group are shown together, headed once;
/// an empty name is no group. A control capability, not a view binding.</summary>
public interface IGroupedChoice : IToneChoice
{
    string GroupName { get; }
}

public interface IProjectTone : INotifyPropertyChanged
{
    string Key { get; }

    string Name { get; }
}

/// <summary>The search over the tones of the other recent projects: a name or a sound (clean, chorus, overdrive, lead, bass), each match listed with its song and chain.</summary>
public interface IToneProjectSearch : INotifyPropertyChanged
{
    string Text { get; set; }

    ICommand Command { get; }

    /// <summary>What the last search found, each with song, chain and users; add one with the screen's AddImportedToProjectCommand.</summary>
    ObservableCollection<IImportedTone> Results { get; }

    bool HasResults { get; }

    /// <summary>The result count (or "nothing found", or the projects that could not be read); empty before the first search.</summary>
    string Status { get; }

    bool HasStatus { get; }
}

public interface IImportedTone
{
    string Key { get; }

    string Name { get; }

    /// <summary>What a search result adds: the song, the chain and who uses the tone; empty for a tone from a file.</summary>
    string Detail { get; }
}

/// <summary>
///     One instrumental arrangement's tones: a mark per tone of the project (and per tone it uses that the project has no
///     body for). Export works out the Rocksmith slots from the ticks (<c>ToneSlotPlanner</c>), so there is no slot to fill.
/// </summary>
public interface IToneArrangementRow : INotifyPropertyChanged
{
    string Name { get; }

    string TypeLabel { get; }

    /// <summary>"Lead: 6 tones": how many tones the arrangement uses, its default included.</summary>
    string ToneCountText { get; }

    /// <summary>Set while the arrangement switches between more than 5 tones: the ones after the 5th only switch with the
    /// Extended Range mod. Empty otherwise.</summary>
    string ExtendedRangeNote { get; }

    bool HasExtendedRangeNote { get; }

    /// <summary>Why the last untick was refused (tone changes still use the tone, or it is the default). Empty otherwise.</summary>
    string RefusalNote { get; }

    bool HasRefusalNote { get; }

    IReadOnlyList<IToneArrangementMark> Tones { get; }
}

/// <summary>One tone in one arrangement: the tick (the arrangement uses it) and the star (its default tone). Both are
/// undoable chart edits. An untick the chart still needs is refused and the row says why.</summary>
public interface IToneArrangementMark : INotifyPropertyChanged
{
    string Key { get; }

    string Name { get; }

    /// <summary>The arrangement uses a key the project has no tone body for.</summary>
    bool IsUndefined { get; }

    bool IsTicked { get; set; }

    /// <summary>Setting true stars the tone (and ticks it); setting false does nothing, as every arrangement keeps a default.</summary>
    bool IsDefault { get; set; }

    /// <summary>The Rocksmith slot export gives the tone ("Base", "Slot A"…), worked out from the ticks, the star and the
    /// tone changes; empty when the arrangement never switches to it.</summary>
    string SlotText { get; }

    bool HasSlot { get; }
}

/// <summary>One gear slot: the gear family's picker and the knobs of the gear picked.</summary>
public interface IToneGearSlot : INotifyPropertyChanged
{
    string Label { get; }

    IReadOnlyList<IToneChoice> Options { get; }

    IToneChoice SelectedOption { get; set; }

    bool HasGear { get; }

    string GearDisplayName { get; }

    IReadOnlyList<IToneKnob> Knobs { get; }

    /// <summary>Gear with no catalogue knobs: its values are carried verbatim.</summary>
    bool ShowNoKnobsHint { get; }
}

/// <summary>One knob: a slider, or a picker for an enum knob.</summary>
public interface IToneKnob : INotifyPropertyChanged
{
    string DisplayName { get; }

    double Minimum { get; }

    double Maximum { get; }

    double Step { get; }

    bool IsEnum { get; }

    IReadOnlyList<string> EnumOptions { get; }

    double Value { get; set; }

    int EnumIndex { get; set; }

    /// <summary>"62%", "-3.5 dB", "1.2 kHz", or the enum's label.</summary>
    string ValueText { get; }
}
