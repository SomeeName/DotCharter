using DotCharter.Core.Domain.Vocals;
using DotCharter.Services.Editing.Selection;
using DotCharter.UI.Input.Tools;

namespace DotCharter.Tests.UI.Input.Tools;

/// <summary>
///     Picking several syllables on the lyric row (#1446): Ctrl+click adds or drops one, Shift+click takes
///     the run from the last click across lines, a box takes what it touches, and a line can be taken whole.
///     The scalar <see cref="ISelectionService.SelectedLyric" /> stays inside the set.
/// </summary>
public sealed class LyricRowSelectionTests
{
    private static List<BeatMarker> Beats()
    {
        var beats = new List<BeatMarker>();
        for (var i = 0; i < 16; i++) beats.Add(new BeatMarker { Time = i * 500, Bpm = 120 });
        return beats;
    }

    private static LyricEvent At(int beat, string text) =>
        new() { Position = new FractionalPosition(beat), EndPosition = new FractionalPosition(beat + 1), Text = text };

    private static (List<LyricPhrase> Phrases, LyricEvent[] Lyrics) Track()
    {
        LyricEvent[] lyrics = [At(1, "a"), At(2, "b"), At(4, "c"), At(5, "d"), At(8, "e")];
        List<LyricPhrase> phrases =
        [
            new() { Position = new(1), EndPosition = new(3), Lyrics = [lyrics[0], lyrics[1]] },
            new() { Position = new(4), EndPosition = new(9), Lyrics = [lyrics[2], lyrics[3], lyrics[4]] }
        ];
        return (phrases, lyrics);
    }

    [Fact]
    public void CtrlClickAddsASyllableAndASecondCtrlClickTakesItOut()
    {
        var selection = new SelectionService();
        var (_, l) = Track();
        selection.SelectedLyric = l[0];

        LyricRowSelection.Toggle(selection, selection, l[2]);
        Assert.Equal([l[0], l[2]], selection.SelectedLyrics);
        Assert.Same(l[2], selection.SelectedLyric);

        LyricRowSelection.Toggle(selection, selection, l[2]);
        Assert.Equal([l[0]], selection.SelectedLyrics);
        Assert.Same(l[0], selection.SelectedLyric);
    }

    [Fact]
    public void ShiftClickSelectsTheRunFromTheLastClickAcrossLines()
    {
        var selection = new SelectionService();
        var (phrases, l) = Track();
        selection.SelectedLyric = l[3];

        LyricRowSelection.SelectRange(selection, selection, phrases, l[1]);

        Assert.Equal([l[1], l[2], l[3]], selection.SelectedLyrics);
        // The last click stays the anchor, so a second Shift+click ranges from it again.
        Assert.Same(l[3], selection.SelectedLyric);
        LyricRowSelection.SelectRange(selection, selection, phrases, l[4]);
        Assert.Equal([l[3], l[4]], selection.SelectedLyrics);
    }

    [Fact]
    public void SelectingAPhraseTakesEverySyllableOfThatLine()
    {
        var selection = new SelectionService();
        var (phrases, l) = Track();

        LyricRowSelection.SelectPhrase(selection, selection, phrases[1], additive: false);

        Assert.Equal([l[2], l[3], l[4]], selection.SelectedLyrics);
        Assert.Same(phrases[1], LyricRowSelection.PhraseAt(phrases, Beats(), 2600));
        Assert.Null(LyricRowSelection.PhraseAt(phrases, Beats(), 1700));
    }

    [Fact]
    public void ABoxSelectsWhatItTouchesAndAddsToTheKeptSelection()
    {
        var selection = new SelectionService();
        var (phrases, l) = Track();

        // 1,200 ms (beat 2.4) to 2,200 ms (beat 4.4): b's span reaches into it, c starts inside it.
        LyricRowSelection.SelectSpan(selection, selection, phrases, Beats(), 2200, 1200, []);
        Assert.Equal([l[1], l[2]], selection.SelectedLyrics);

        LyricRowSelection.SelectSpan(selection, selection, phrases, Beats(), 4000, 4100, [l[0]]);
        Assert.Equal([l[0], l[4]], selection.SelectedLyrics);
    }

    [Fact]
    public void PickingLyricsDropsTheNoteLaneSelection()
    {
        var selection = new SelectionService();
        var (_, l) = Track();
        selection.SelectedNotes.Add(new GuitarNote());

        LyricRowSelection.Toggle(selection, selection, l[0]);

        Assert.Empty(selection.SelectedNotes);
        Assert.Equal([l[0]], selection.SelectedLyrics);
    }

    [Fact]
    public void TheScalarAndTheSetStayTogether()
    {
        var selection = new SelectionService();
        var (_, l) = Track();
        LyricRowSelection.Replace(selection, selection, [l[0], l[1], l[2]], l[1]);

        // Setting the scalar to a member keeps the set; to an outsider, makes it the only one.
        selection.SelectedLyric = l[0];
        Assert.Equal(3, selection.SelectedLyrics.Count);
        selection.SelectedLyric = l[4];
        Assert.Equal([l[4]], selection.SelectedLyrics);

        // Dropping the scalar's syllable moves the scalar; selecting a note clears the lyrics.
        LyricRowSelection.Replace(selection, selection, [l[0], l[1]], l[1]);
        selection.SelectedLyrics.Remove(l[1]);
        Assert.Same(l[0], selection.SelectedLyric);
        selection.SelectedNotes.Add(new GuitarNote());
        Assert.Empty(selection.SelectedLyrics);
        Assert.Null(selection.SelectedLyric);
    }
}
