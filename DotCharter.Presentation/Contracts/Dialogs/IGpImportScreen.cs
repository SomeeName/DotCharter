using System.ComponentModel;
using System.Windows.Input;
using DotCharter.Presentation.Dialogs;
using DotCharter.Services.Parsing.GuitarPro;

namespace DotCharter.Presentation.Contracts.Dialogs;

/// <summary>Opens <see cref="IGpImportScreen" /> on a score whose track list was read off the UI thread.</summary>
public sealed record GpImportRequest(string FilePath, IReadOnlyList<GpTrackInfo> Tracks)
    : IDialogRequest<GpImportRequest, IGpImportScreen, bool>;

/// <summary>
///     File ▸ Import ▸ Guitar Pro: choose the tracks and how they land — as new
///     arrangements (on the project's tempo map, or on the score's when asked), as techniques folded onto
///     arrangements the project has, or as only what changed since an older
///     version of the score. The score is parsed off the UI thread and applied
///     as ONE undo step; a failure is shown here and leaves the dialog open.
///     <see cref="IDialogScreen{TResult}.Result" /> is true once imported.
/// </summary>
public interface IGpImportScreen : IDialogScreen<bool>
{
    /// <summary>The four modes are one radio group: setting one true clears the others.</summary>
    bool IsAddNewMode { get; set; }

    bool IsTechniqueOnlyMode { get; set; }

    bool IsDiffCompareMode { get; set; }
    /// <summary>One track's bars replace measures <see cref="RangeFrom" /> to <see cref="RangeTo" /> of the
    ///     current arrangement, on the project's tempo map.</summary>
    bool IsReplaceMeasuresMode { get; set; }
    /// <summary>One track's notes and chords replace those of the arrangement at <see cref="ReplaceNotesTargetIndex" />;
    ///     sections, phrases, tones, ignored findings and the markers over unchanged notes stay.</summary>
    bool IsReplaceNotesMode { get; set; }
    /// <summary>Replace-notes shows the arrangement picker.</summary>
    bool ShowsReplaceNotesTarget { get; }
    /// <summary>The project's arrangements, by name, for the replace-notes picker.</summary>
    IReadOnlyList<string> ArrangementNames { get; }
    /// <summary>The picked arrangement in <see cref="ArrangementNames" />; -1 when none.</summary>
    int ReplaceNotesTargetIndex { get; set; }
    /// <summary>Replace-measures shows the range.</summary>
    bool ShowsMeasureRange { get; }
    /// <summary>The first measure to replace, counted from 1.</summary>
    double RangeFrom { get; set; }
    /// <summary>The last measure to replace, included.</summary>
    double RangeTo { get; set; }

    /// <summary>Diff-compare needs the OLDER score as well.</summary>
    bool RequiresOldFile { get; }

    /// <summary>The older score's path; empty while none is picked.</summary>
    string OldFilePath { get; }

    ICommand PickOldFileCommand { get; }

    /// <summary>The merge modes write into an existing arrangement, chosen per track.</summary>
    bool RequiresTargetSelection { get; }

    /// <summary>Only add-new can replace the tempo map, so only it shows the choice.</summary>
    bool ShowsTempoMapChoice { get; }

    /// <summary>
    ///     Add-new: the score's tempo map replaces the project's. Starts ticked only when no
    ///     arrangement has content; unticked, the new arrangements go bar by bar onto the
    ///     project's map.
    /// </summary>
    bool ReplaceTempoMap { get; set; }

    /// <summary>Add-new and replace-notes can keep a copy of the file with the project.</summary>
    bool ShowsKeepTabCopy { get; }

    /// <summary>Keep a copy of the tab with the project. Starts on; off for a file over 50 MB, where ticking it is the confirmation.</summary>
    bool KeepTabCopy { get; set; }

    /// <summary>Why the copy starts off, or what it leaves out (large files); empty when there is nothing to say.</summary>
    string TabCopyNote { get; }

    bool HasTabCopyNote { get; }

    /// <summary>
    ///     Add-new: each track's sound switches import as tone changes, placed by the tone rules. Starts as the
    ///     last import left it (on the first time) and is remembered on import. Shown with the tempo map choice.
    /// </summary>
    bool ImportToneChanges { get; set; }

    /// <summary>The beat map is locked, so it is never replaced: the choice shows disabled, with why.</summary>
    bool IsTempoMapLocked { get; }

    bool HasTracks { get; }

    IReadOnlyList<IGpTrackRow> Tracks { get; }

    /// <summary>True while the score is parsed: every choice and Import are off.</summary>
    bool IsBusy { get; }

    /// <summary>Why the last import failed or was refused; empty otherwise.</summary>
    string ErrorMessage { get; }

    /// <summary>Enabled while at least one track is chosen and nothing is parsing.</summary>
    ICommand ImportCommand { get; }

    /// <summary>Stops a parse in flight (nothing is applied); otherwise closes.</summary>
    ICommand CancelCommand { get; }
}

public interface IGpTrackRow : INotifyPropertyChanged
{
    string Name { get; }

    bool IsSelected { get; set; }

    /// <summary>The project's arrangement names, for the merge modes' target.</summary>
    IReadOnlyList<string> Targets { get; }

    /// <summary>Index into <see cref="Targets" />: the same-named arrangement when there is one, else the first.</summary>
    int TargetIndex { get; set; }
}
