using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace DotCharter.UI.ViewModels.Editor.Inspector;

/// <summary>
///     The v3 Lyrics area's words over the Lyrics tab (<see cref="LyricsInspectorViewModel" />): the head's state and the
///     three steps' one-line summaries (the raw text, the syllables to review, the syllable being edited). Every verb is
///     the Lyrics tab's own; this only says where things stand.
/// </summary>
public sealed class LyricsV3ViewModel : ObservableObject
{
    private readonly ILocalizationService _localization;

    public LyricsV3ViewModel(LyricsInspectorViewModel lyrics, ILocalizationService localization)
    {
        Lyrics = lyrics;
        _localization = localization;
        lyrics.PropertyChanged += OnLyricsChanged;
        lyrics.Syllables.PropertyChanged += OnSyllablesChanged;
    }

    public LyricsInspectorViewModel Lyrics { get; }

    private int Syllables => Lyrics.Syllables.TotalCount;

    /// <summary>"no lyrics yet", or how many syllables the vocal track holds.</summary>
    public string HeadText => Syllables == 0 ? _localization["InspectorV3_Lyrics_NoLyrics"] : SyllablesText;

    private string SyllablesText => _localization.Plural("InspectorV3_Lyrics_SyllablesOne", "InspectorV3_Lyrics_SyllablesMany", Syllables);

    public bool HasRawText => !string.IsNullOrWhiteSpace(Lyrics.RawLyrics);

    /// <summary>Step 1: "none set", or how many lines the raw text has.</summary>
    public string RawSummary => HasRawText
        ? _localization.Plural("InspectorV3_Lyrics_LinesOne", "InspectorV3_Lyrics_LinesMany", Lyrics.RawLyrics.Split('\n').Count(l => l.Trim().Length > 0))
        : _localization["InspectorV3_Lyrics_NoneSet"];

    /// <summary>Step 2: how many syllables there are to review.</summary>
    public string ReviewSummary => SyllablesText;

    public bool HasSyllables => Syllables > 0;

    /// <summary>Step 3: the syllable being edited, or "none picked".</summary>
    public string EditSummary => Lyrics.HasSelectedLyric ? Lyrics.SelectedLyricText : _localization["InspectorV3_Lyrics_NonePicked"];

    public bool IsShowingAll => Lyrics.Syllables.FilterIndex == LyricSyllableList.ShowAll;
    public bool IsShowingUnreviewed => Lyrics.Syllables.FilterIndex == LyricSyllableList.ShowNeedsReview;

    private void OnLyricsChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(LyricsInspectorViewModel.RawLyrics):
                OnPropertyChanged(nameof(HasRawText));
                OnPropertyChanged(nameof(RawSummary));
                break;
            case nameof(LyricsInspectorViewModel.HasSelectedLyric) or nameof(LyricsInspectorViewModel.SelectedLyricText):
                OnPropertyChanged(nameof(EditSummary));
                break;
        }
    }

    private void OnSyllablesChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(LyricSyllableList.TotalCount):
                OnPropertyChanged(nameof(HeadText));
                OnPropertyChanged(nameof(ReviewSummary));
                OnPropertyChanged(nameof(HasSyllables));
                break;
            case nameof(LyricSyllableList.FilterIndex):
                OnPropertyChanged(nameof(IsShowingAll));
                OnPropertyChanged(nameof(IsShowingUnreviewed));
                break;
        }
    }
}
