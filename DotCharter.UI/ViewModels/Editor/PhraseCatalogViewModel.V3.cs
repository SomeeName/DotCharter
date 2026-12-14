using System.Globalization;
using DotCharter.UI.Converters;

namespace DotCharter.UI.ViewModels.Editor;

/// <summary>
///     The readouts the v3 Riff library prints, in the design's words: the library's size beside the title, the
///     selected riff's length, what it holds, where it came from and the fit verdict as a tag. They read what the classic
///     pane reads; every verb is the classic pane's command.
/// </summary>
public partial class PhraseCatalogViewModel
{
    /// <summary>How many riffs the library holds, whatever the find box filters ("5").</summary>
    public string LibraryCount => _catalog.Entries.Count.ToString(CultureInfo.CurrentCulture);

    /// <summary>The selected riff's length: "27.75 beats".</summary>
    public string SelectedLength => SelectedEntry is { } entry
        ? RiffLengthConverter.Format(entry.LengthInBeats, _localization, CultureInfo.CurrentCulture)
        : "";

    /// <summary>What the selected riff holds: "15 notes · 0 chords · 0 hand shapes · 1 anchor".</summary>
    public string SelectedContent
    {
        get
        {
            if (SelectedEntry is not { } entry) return "";
            var loc = _localization;
            return string.Join(" · ",
                loc.Plural("PhraseCatalog_Entry_NotesOne", "PhraseCatalog_Entry_NotesFmt", entry.NoteCount),
                loc.Plural("PhraseCatalog_Entry_ChordsOne", "PhraseCatalog_Entry_ChordsFmt", entry.ChordCount),
                loc.Plural("PhraseCatalog_Entry_ShapesOne", "PhraseCatalog_Entry_ShapesFmt", entry.HandShapeCount),
                loc.Plural("PhraseCatalog_Entry_AnchorsOne", "PhraseCatalog_Entry_AnchorsFmt", entry.AnchorCount));
        }
    }

    /// <summary>Where the selected riff came from: "Lead · E A D G B e · capo 0".</summary>
    public string SelectedSource
    {
        get
        {
            if (SelectedEntry is not { } entry) return "";
            var tuning = entry.Source.TuningNames.Count > 0 ? string.Join(" ", entry.Source.TuningNames) : entry.Source.TuningType;
            return _localization.Format("InspectorV3_Riff_SourceFmt", entry.Source.ArrangementName, tuning, entry.Source.Capo);
        }
    }

    /// <summary>The fit verdict as the design's tag ("Fits this arrangement"), or the reason it does not fit.</summary>
    public string FitText => CompatibilityMessage.TrimEnd('.', '。');

    /// <summary>"Pastes at bar 1 · 0:00.0, the playhead."</summary>
    public string PastesAtLine => Readouts is { } readouts ? _localization.Format("InspectorV3_Riff_PastesAt", readouts.PastesAt) : "";

    private void NotifyV3Selection()
    {
        OnPropertyChanged(nameof(SelectedLength));
        OnPropertyChanged(nameof(SelectedContent));
        OnPropertyChanged(nameof(SelectedSource));
        OnPropertyChanged(nameof(FitText));
    }

    private void OnReadoutsChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RiffPasteReadouts.PastesAt)) OnPropertyChanged(nameof(PastesAtLine));
    }
}
