using DotCharter.Services.Editing.Anchors;

namespace DotCharter.Tests.Services.Editing.Validation;

/// <summary>
///     E04 and its fix read the hand position's WIDTH. The owner's case is a stretch: notes
///     on fret 3 under a hand position on fret 3, and a two-note grip fingered 3 on fret 6 and 4 on
///     fret 7 with no finger 1. A 4-wide anchor shows fret 6 as the little finger, so E04 is right to
///     report it, but the fix is to widen the hand position to 5 frets (which shows fret 6 as the
///     ring finger), not to move it to fret 4 and leave the fret-3 notes outside the hand.
/// </summary>
public sealed class IndexFingerAnchorWidthTests
{
    private const int Stretch = 0;

    private static List<BeatMarker> Beats(int count = 16) =>
        [.. Enumerable.Range(0, count).Select(i => new BeatMarker { Time = i * 500.0, Bpm = 120 })];

    /// <summary>
    ///     A hand position on fret 3, <paramref name="width" /> frets wide; single notes on fret 3
    ///     at beats 1 and 3 and the stretch grip at beats 2 and 4.
    /// </summary>
    private static (Arrangement Arr, ChartLevel Level, Chord Chord, FretAnchor Anchor) Owners(int width)
    {
        var arr = new Arrangement();
        var level = new ChartLevel();
        arr.Levels.Add(level);
        arr.ChordTemplates.Add(new ChordTemplate
        {
            Id = Stretch,
            Frets = new Dictionary<int, int> { [2] = 7, [1] = 6 },
            Fingers = new Dictionary<int, int> { [2] = 4, [1] = 3 }
        });
        var anchor = new FretAnchor(new FractionalPosition(0), 3, width);
        level.Anchors.Add(anchor);
        level.Notes.Add(new GuitarNote { Position = new FractionalPosition(1), StringIndex = 3, Fret = 3 });
        level.Notes.Add(new GuitarNote { Position = new FractionalPosition(3), StringIndex = 3, Fret = 3 });
        var chord = AddChord(level, Stretch, 2, (2, 7), (1, 6));
        AddChord(level, Stretch, 4, (2, 7), (1, 6));
        return (arr, level, chord, anchor);
    }

    private static Chord AddChord(ChartLevel level, int templateId, int beat, params (int String, int Fret)[] notes)
    {
        var chord = new Chord { Position = new FractionalPosition(beat), TemplateId = templateId };
        foreach (var (s, f) in notes) chord.ChordNotes.Add(new ChordNote { StringIndex = s, Fret = f });
        level.Chords.Add(chord);
        return chord;
    }

    private static List<ArrangementIssue> E04(Arrangement arr) =>
        [.. new ArrangementValidationService(new FakeAppLogger()).Validate(arr, Beats())
            .Where(i => i.Type == ArrangementIssueType.IndexFingerNotOnAnchorFret)];

    [Fact]
    public void TheOwnersStretch_UnderAFiveWideHandPosition_IsNotFlagged()
    {
        var (arr, level, chord, anchor) = Owners(width: 5);

        Assert.Empty(E04(arr));
        Assert.Null(IndexAnchorRepair.For(arr, level, chord, null, anchor));
    }

    [Fact]
    public void TheOwnersStretch_UnderAFourWideHandPosition_IsFlaggedWithTheWidenFix_InOneUndoStep()
    {
        var (arr, level, chord, anchor) = Owners(width: 4);

        var issue = Assert.Single(E04(arr), i => ReferenceEquals(i.Chord, chord));
        Assert.Contains("on fret 3 is only 4 frets wide", issue.Message, StringComparison.Ordinal);
        Assert.Contains("widen the hand position to 5 frets", issue.Message, StringComparison.Ordinal);

        var repair = IndexAnchorRepair.For(arr, level, chord, null, anchor)!;
        Assert.Equal(5, repair.WidenTo);
        var history = new HistoryService(new FakeAppLogger());
        Assert.True(history.Do(repair.Default(level)!));

        Assert.Equal((3, 5), (anchor.Fret, anchor.Width));
        Assert.Empty(E04(arr));

        history.Undo();
        Assert.False(history.CanUndo);
        Assert.Equal((3, 4), (anchor.Fret, anchor.Width));
    }

    /// <summary>
    ///     Another chord under the same hand position fingered 1-2 on frets 3 and 4 shows as written at
    ///     width 4; at width 5 the game would show fret 4 as the index too. Widening would change that
    ///     chord, so the move stays the fix and the message does not offer to widen.
    /// </summary>
    [Fact]
    public void WhenWideningWouldChangeAnotherSound_TheMoveFixStays()
    {
        var (arr, level, chord, anchor) = Owners(width: 4);
        arr.ChordTemplates.Add(new ChordTemplate
        {
            Id = 1,
            Frets = new Dictionary<int, int> { [4] = 3, [3] = 4 },
            Fingers = new Dictionary<int, int> { [4] = 1, [3] = 2 }
        });
        AddChord(level, 1, 5, (4, 3), (3, 4));

        Assert.Null(AnchorWidening.Width(arr, level, anchor, arr.ChordTemplates[0]));
        var issue = Assert.Single(E04(arr), i => ReferenceEquals(i.Chord, chord));
        Assert.DoesNotContain("widen", issue.Message, StringComparison.OrdinalIgnoreCase);

        var repair = IndexAnchorRepair.For(arr, level, chord, null, anchor)!;
        Assert.Null(repair.WidenTo);
        Assert.True(new HistoryService(new FakeAppLogger()).Do(repair.Default(level)!));
        Assert.Equal((4, 4), (anchor.Fret, anchor.Width));
    }

    /// <summary>A sound under the NEXT hand position is not under this one, so it does not block.</summary>
    [Fact]
    public void ASoundUnderTheNextHandPosition_DoesNotBlockTheWidening()
    {
        var (arr, level, _, anchor) = Owners(width: 4);
        arr.ChordTemplates.Add(new ChordTemplate
        {
            Id = 1,
            Frets = new Dictionary<int, int> { [4] = 3, [3] = 4 },
            Fingers = new Dictionary<int, int> { [4] = 1, [3] = 2 }
        });
        level.Anchors.Add(new FretAnchor(new FractionalPosition(8), 3, 4));
        AddChord(level, 1, 9, (4, 3), (3, 4));

        Assert.Equal(5, AnchorWidening.Width(arr, level, anchor, arr.ChordTemplates[0]));
    }

    /// <summary>An authored finger 1 still has to sit on the anchor's own fret, as in EOF.</summary>
    [Fact]
    public void AnAuthoredIndexAboveTheAnchorFret_IsStillFlagged_AtAnyWidth()
    {
        var (arr, level, chord, anchor) = Owners(width: 5);
        arr.ChordTemplates[0].Frets[3] = 4;
        arr.ChordTemplates[0].Fingers[3] = 1;

        Assert.Single(E04(arr), i => ReferenceEquals(i.Chord, chord));
        Assert.Null(IndexAnchorRepair.For(arr, level, chord, null, anchor)!.WidenTo);
    }

    /// <summary>
    ///     The detector and the corrector never disagree: for every anchor fret and width around the
    ///     grip, the repair exists exactly when E04 reports, and applying its default leaves no E04.
    /// </summary>
    [Fact]
    public void TheDetectorAndTheCorrector_Agree_OnEveryFretAndWidth()
    {
        for (var fret = 1; fret <= 8; fret++)
        {
            for (var width = 3; width <= 7; width++)
            {
                var (arr, level, chord, anchor) = Owners(width);
                anchor.Fret = fret;
                foreach (var note in level.Notes) note.Fret = fret;

                var flagged = E04(arr).Any(i => ReferenceEquals(i.Chord, chord));
                var repair = IndexAnchorRepair.For(arr, level, chord, null, anchor);
                Assert.True(flagged == (repair != null), $"fret {fret}, width {width}: flagged {flagged}");
                if (repair == null) continue;

                Assert.True(new HistoryService(new FakeAppLogger()).Do(repair.Default(level)!));
                Assert.False(E04(arr).Any(i => ReferenceEquals(i.Chord, chord)),
                    $"fret {fret}, width {width}: still flagged after the fix (now {anchor.Fret}/{anchor.Width})");
            }
        }
    }
}
