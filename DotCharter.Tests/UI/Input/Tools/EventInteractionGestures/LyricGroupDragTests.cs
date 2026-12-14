using DotCharter.Core.Domain.Vocals;
using DotCharter.Services.Editing.Lyrics;
using DotCharter.UI.Input.Tools.EventInteractionGestures;

namespace DotCharter.Tests.UI.Input.Tools.EventInteractionGestures;

/// <summary>
///     Moving several selected syllables together (#1446): the group stops at the nearest syllable outside
///     the selection, its own syllables never block it, the gaps between them stay, and one undo puts all
///     of it back, the lines' own bounds included.
/// </summary>
public sealed class LyricGroupDragTests
{
    private static readonly FractionalPosition Sixteenth = new(new Fraction(1, 16));

    private static readonly AppConfig Config = new()
    {
        MinNoteDistanceMode = MinNoteDistanceMode.BeatFraction,
        MinNoteDistanceDivisor = 16
    };

    private static readonly FractionalPosition MinimumLength = LyricPhraseSpacing.MinimumLength(16);

    private static List<BeatMarker> Beats()
    {
        var beats = new List<BeatMarker>();
        for (var i = 0; i < 16; i++) beats.Add(new BeatMarker { Time = i * 500, Bpm = 120 });
        return beats;
    }

    private static LyricEvent At(int beat, int end, string text, bool phraseEnd = false) => new()
    {
        Position = new FractionalPosition(beat), EndPosition = new FractionalPosition(end), Text = text, IsPhraseEnd = phraseEnd
    };

    private static LyricPhrase Line(params LyricEvent[] lyrics) => new()
    {
        Position = lyrics[0].Position, EndPosition = lyrics[^1].EndPosition, Lyrics = [.. lyrics]
    };

    /// <summary>a | b (end) || c d | e (end): b, c and d are selected, across the line break.</summary>
    private static (List<LyricPhrase> Phrases, LyricEvent A, LyricEvent B, LyricEvent C, LyricEvent D, LyricEvent E) Track()
    {
        var a = At(1, 2, "a");
        var b = At(2, 3, "b", phraseEnd: true);
        var c = At(4, 5, "c");
        var d = At(5, 6, "d");
        var e = At(8, 9, "e", phraseEnd: true);
        return ([Line(a, b), Line(c, d, e)], a, b, c, d, e);
    }

    private static FractionalPosition? Clamp(List<LyricPhrase> phrases, LyricEvent[] members, FractionalPosition desired) =>
        LyricGroupDrag.ClampShift(phrases, members, desired, Beats(), Config, MinimumLength);

    [Fact]
    public void OwnSyllablesNeverBlockTheGroup()
    {
        var (phrases, _, b, c, d, _) = Track();

        // c lands where d was and d where c's successor would be: a single drag of c would stop at d.
        Assert.Equal(new FractionalPosition(1), Clamp(phrases, [b, c, d], new FractionalPosition(1)));
    }

    [Fact]
    public void TheGroupStopsAtTheNextSyllableOutsideIt()
    {
        var (phrases, _, b, c, d, _) = Track();

        // d may start no later than e (beat 8) less the gap and the minimum length.
        var shift = Clamp(phrases, [b, c, d], new FractionalPosition(3));

        Assert.Equal(new FractionalPosition(8) - Sixteenth - MinimumLength - new FractionalPosition(5), shift);
    }

    [Fact]
    public void TheGroupStopsAtThePreviousSyllableOutsideIt()
    {
        var (phrases, a, b, c, d, _) = Track();

        // b may start no earlier than a's start plus the minimum length and the gap: a stays in front.
        var shift = Clamp(phrases, [b, c, d], new FractionalPosition(-1));

        Assert.Equal(a.Position + MinimumLength + Sixteenth - b.Position, shift);
    }

    [Fact]
    public void TheMoveKeepsTheGapsBetweenTheSelectedSyllables()
    {
        var (phrases, a, b, c, d, e) = Track();
        var shift = Clamp(phrases, [b, c, d], new FractionalPosition(1))!.Value;

        var plan = LyricGroupDrag.Build(phrases, [b, c, d], shift, Beats(), Config, MinimumLength);
        LyricGroupDrag.Apply(plan);

        Assert.Equal((new FractionalPosition(3), new FractionalPosition(4)), (b.Position, b.EndPosition));
        Assert.Equal((new FractionalPosition(5), new FractionalPosition(6)), (c.Position, c.EndPosition));
        Assert.Equal(new FractionalPosition(6), d.Position);
        // The last syllable of the run fills up to e, as a single drag does.
        Assert.Equal(e.Position - Sixteenth, d.EndPosition);
        Assert.Equal(new FractionalPosition(1), a.Position);
        Assert.Equal(new FractionalPosition(8), e.Position);
    }

    /// <summary>A selection with unselected syllables between its parts: the tightest part decides for all.</summary>
    [Fact]
    public void AnUnselectedSyllableBetweenTheSelectedOnesBoundsTheWholeGroup()
    {
        var (phrases, a, b, _, _, e) = Track();

        // a and e are selected, b to d are not. e has room to the right, but a stops before b.
        var shift = Clamp(phrases, [a, e], new FractionalPosition(1));

        Assert.Equal(b.Position - Sixteenth - MinimumLength - a.Position, shift);
    }

    [Fact]
    public void OneUndoPutsTheWholeGroupBack()
    {
        var (phrases, a, b, c, d, e) = Track();
        var before = phrases.SelectMany(p => p.Lyrics).Select(l => (l.Position, l.EndPosition)).ToList();
        var bounds = phrases.Select(p => (p.Position, p.EndPosition)).ToList();
        var shift = Clamp(phrases, [b, c, d], new FractionalPosition(1))!.Value;
        var plan = LyricGroupDrag.Build(phrases, [b, c, d], shift, Beats(), Config, MinimumLength);
        var history = new HistoryService(new FakeAppLogger());

        Assert.True(history.Do(new CompositeAction(LyricGroupDrag.Actions(phrases, plan))));

        Assert.Equal(new FractionalPosition(3), b.Position);
        Assert.Equal(new FractionalPosition(6), d.Position);
        // The first line's last syllable and the second line's first moved: their line bounds follow.
        Assert.Equal(new FractionalPosition(4), phrases[0].EndPosition);
        Assert.Equal(new FractionalPosition(5), phrases[1].Position);
        Assert.Single(history.GetUndoSteps());

        history.Undo();

        Assert.Equal(before, phrases.SelectMany(p => p.Lyrics).Select(l => (l.Position, l.EndPosition)).ToList());
        Assert.Equal(bounds, phrases.Select(p => (p.Position, p.EndPosition)).ToList());
        Assert.Same(a, phrases[0].Lyrics[0]);
        Assert.Same(e, phrases[1].Lyrics[^1]);
    }

    [Fact]
    public void ANeighbourInTheSameLineFollowsTheGroupsFirstSyllable()
    {
        var a = At(1, 2, "a");
        var b = At(2, 3, "b");
        var c = At(3, 4, "c", phraseEnd: true);
        List<LyricPhrase> phrases = [Line(a, b, c)];

        var plan = LyricGroupDrag.Build(phrases, [b, c], new FractionalPosition(1), Beats(), Config, MinimumLength);

        var neighbour = Assert.Single(plan.NeighbourEnds);
        Assert.Same(a, neighbour.Lyric);
        Assert.Equal(new FractionalPosition(3) - Sixteenth, neighbour.End);
    }
}
