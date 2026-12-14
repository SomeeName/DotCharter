using System.Collections.ObjectModel;
using DotCharter.Services.State;

namespace DotCharter.Services.Editing.Lyrics;

/// <summary>
///     The plan parts of the Lyrics inspector's edits, free of its selection: the inspector calls them on the selected
///     syllable and the MCP lyric steps on the one they name, so both make the same undo step.
/// </summary>
public static class LyricEdits
{
    /// <summary>A typed syllable: a trailing <c>-</c> is input syntax for the word part, never stored text.</summary>
    public static (string Text, bool IsWordPart) ParseText(string input)
    {
        var text = input.Trim();
        var wordPart = text.EndsWith('-');
        if (wordPart) text = text[..^1].TrimEnd();
        return (text, wordPart && text.Length > 0);
    }

    /// <summary>
    ///     The text box's commit on <paramref name="lyric" />: a trailing <c>-</c> sets the word part (joining the next
    ///     line when the syllable ends one); null when the draft is the stored text.
    /// </summary>
    public static IChartAction? Rename(IEnumerable<ObservableCollection<LyricPhrase>> trackPhrases, LyricEvent lyric, string draft)
    {
        if (lyric.Text == draft) return null;
        var (text, wordPart) = ParseText(draft);
        return wordPart
            ? LyricWordPartEdit.Create(trackPhrases, lyric, text, true)
            : new RenameLyricAction(lyric, lyric.Text, draft, lyric.IsWordPart, lyric.IsWordPart, lyric.IsPhraseEnd, lyric.IsPhraseEnd);
    }

    /// <summary>The "Line ends here" box on <paramref name="lyric" />, in whichever track owns it; null when none does.</summary>
    public static SetLyricPhraseEndAction? PhraseEnd(IEnumerable<ObservableCollection<LyricPhrase>> trackPhrases, LyricEvent lyric,
        bool isPhraseEnd)
    {
        foreach (var phrases in trackPhrases)
        {
            var phrase = phrases.FirstOrDefault(p => p.Lyrics.Contains(lyric));
            if (phrase != null) return new SetLyricPhraseEndAction(phrases, phrase, lyric, isPhraseEnd);
        }

        return null;
    }

    /// <summary>"Close gaps": each syllable inside a line ends where the spacing rule lets it reach the next one.</summary>
    public static CompositeAction CloseGaps(VocalTrack track, IList<BeatMarker> beats, AppConfig config) =>
        new(LyricPhraseSpacing.InPhraseEnds(track.Phrases, beats, config)
            .Where(change => !change.Lyric.IsSustainShortened && change.Lyric.EndPosition != change.End)
            .Select(change => new ResizeLyricAction(change.Lyric, change.Lyric.EndPosition, change.End)))
        {
            LabelKey = "History_CloseLyricGaps"
        };
}
