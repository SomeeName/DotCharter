using DotCharter.Services.Editing.ChordShapes;
namespace DotCharter.Tests.Services.Editing.Validation;

/// <summary>
///     The Issues-tab fixes for D53, I42, I20, a D51 into a hand shape, I43, E06 and L15. Each chart has the
///     finding; the fix (<see cref="IssueFixPlanner.Default" />, what the Issues tab, fixFinding and fixAll run) clears it,
///     adds no other finding, and one undo puts the chart back.
/// </summary>
public sealed class AnchorShiftFixesTests
{
    private static readonly List<BeatMarker> Beats =
        [.. Enumerable.Range(0, 32).Select(i => new BeatMarker { Time = i * 500.0, Bpm = 120, IsMeasure = i % 4 == 0, BeatsInMeasure = 4 })];

    private static FractionalPosition At(int beat, int num = 0, int den = 1) =>
        num == 0 ? new FractionalPosition(beat) : new FractionalPosition(beat, new Fraction(num, den));

    private static (Arrangement Arrangement, ChartLevel Level) Chart()
    {
        var arrangement = new Arrangement { Name = "Lead", Tuning = ["E", "A", "D", "G", "B", "e"] };
        arrangement.EventPoints.Add(new EventPoint { Position = At(0), Phrase = "riff" });
        var level = new ChartLevel();
        arrangement.Levels.Add(level);
        return (arrangement, level);
    }

    private static GuitarNote Note(int beat, int s, int fret, HopoType hopo = HopoType.None) =>
        new() { Position = At(beat), StringIndex = s, Fret = fret, Hopo = hopo };

    private static Chord Dyad(int beat, int id, int lowFret)
    {
        var chord = new Chord { Position = At(beat), TemplateId = id };
        chord.ChordNotes.Add(new ChordNote { StringIndex = 2, Fret = lowFret });
        chord.ChordNotes.Add(new ChordNote { StringIndex = 3, Fret = lowFret + 2 });
        return chord;
    }

    private static ChordTemplate Grip(int id, int lowFret) => new()
    {
        Id = id, Name = "", Frets = new() { [2] = lowFret, [3] = lowFret + 2 }, Fingers = new() { [2] = 1, [3] = 3 }
    };

    private static List<ArrangementIssue> Validate(Arrangement arrangement) =>
        [.. new ArrangementValidationService(new FakeAppLogger()).Validate(arrangement, Beats)];

    /// <summary>Fixes the one <paramref name="code" /> finding and checks it is gone, nothing new came, and undo restores.</summary>
    private static void FixClears(Arrangement arrangement, ChartLevel level, string code, Action<ChartLevel>? after = null)
    {
        var before = Validate(arrangement);
        var finding = Assert.Single(before, i => i.Code == code);
        Assert.True(IssueFixPlanner.CanOffer(FixedChordNamingPolicy.Default, finding, arrangement, level, Beats));
        Assert.NotNull(IssueFixPreview.Of(FixedChordNamingPolicy.Default, finding, arrangement, level, Beats));
        var fix = IssueFixPlanner.Default(FixedChordNamingPolicy.Default, finding, arrangement, level, Beats);
        Assert.NotNull(fix);
        var anchorsBefore = string.Join(";", level.Anchors.OrderBy(a => a.Position).Select(a => $"{a.Position}:{a.Fret}"));

        fix.Execute();
        var fixedIssues = Validate(arrangement);
        Assert.DoesNotContain(fixedIssues, i => i.Code == code);
        foreach (var issue in fixedIssues) Assert.Contains(before, i => i.Code == issue.Code);
        after?.Invoke(level);

        fix.Undo();
        Assert.Equal(anchorsBefore, string.Join(";", level.Anchors.OrderBy(a => a.Position).Select(a => $"{a.Position}:{a.Fret}")));
        Assert.Single(Validate(arrangement), i => i.Code == code);
    }

    [Fact]
    public void D53_TheShiftMovesBackToThePickedNote()
    {
        var (arrangement, level) = Chart();
        level.Anchors.Add(new FretAnchor(At(0), 5, 4));
        level.Anchors.Add(new FretAnchor(At(3), 7, 4));
        level.Notes.Add(Note(0, 2, 5));
        level.Notes.Add(Note(2, 2, 7));
        level.Notes.Add(Note(3, 2, 9, HopoType.HammerOn));

        FixClears(arrangement, level, "D53", l => Assert.Contains(l.Anchors, a => a.Position == At(2) && a.Fret == 7));
    }

    [Fact]
    public void I42_TheShiftMovesOffThePullOffOntoItsPickedNote()
    {
        var (arrangement, level) = Chart();
        level.Anchors.Add(new FretAnchor(At(0), 5, 4));
        level.Anchors.Add(new FretAnchor(At(3), 7, 4));
        level.Notes.Add(Note(0, 2, 5));
        level.Notes.Add(Note(2, 2, 9));
        level.Notes.Add(Note(3, 2, 7, HopoType.PullOff));

        FixClears(arrangement, level, "I42", l => Assert.Contains(l.Anchors, a => a.Position == At(2) && a.Fret == 7));
    }

    [Fact]
    public void I20_TheAnchorMovesOntoTheStartOfTheHandShape()
    {
        var (arrangement, level) = Chart();
        arrangement.ChordTemplates.Add(Grip(0, 7));
        level.Anchors.Add(new FretAnchor(At(0), 5, 4));
        level.Anchors.Add(new FretAnchor(At(3), 7, 4));
        level.Notes.Add(Note(0, 2, 5));
        level.Chords.Add(Dyad(2, 0, 7));
        level.Chords.Add(Dyad(3, 0, 7));
        level.HandShapes.Add(new HandShape { TemplateId = 0, Position = At(2), EndPosition = At(4) });

        FixClears(arrangement, level, "I20", l => Assert.Contains(l.Anchors, a => a.Position == At(2) && a.Fret == 7));
    }

    [Fact]
    public void D51_IntoAHandShape_TheAnchorMovesOntoTheShapeStart()
    {
        var (arrangement, level) = Chart();
        arrangement.ChordTemplates.Add(Grip(0, 7));
        level.Anchors.Add(new FretAnchor(At(0), 5, 4));
        level.Anchors.Add(new FretAnchor(At(1, 1, 2), 7, 4));
        level.Notes.Add(Note(0, 2, 5));
        level.Notes.Add(Note(1, 2, 5));
        level.Chords.Add(Dyad(3, 0, 7));
        level.HandShapes.Add(new HandShape { TemplateId = 0, Position = At(2), EndPosition = At(4) });

        FixClears(arrangement, level, "D51", l => Assert.Contains(l.Anchors, a => a.Position == At(2) && a.Fret == 7));
    }

    [Fact]
    public void I43_TheLandingAnchorKeepsTheSlidingFinger()
    {
        var (arrangement, level) = Chart();
        level.Anchors.Add(new FretAnchor(At(0), 4, 4));
        level.Anchors.Add(new FretAnchor(At(3), 7, 4));
        level.Notes.Add(new GuitarNote { Position = At(2), StringIndex = 2, Fret = 5, SlideTo = 7, Sustain = new FractionalPosition(1) });
        level.Notes.Add(Note(4, 2, 8));

        FixClears(arrangement, level, "I43", l => Assert.Contains(l.Anchors, a => a.Position == At(3) && a.Fret == 6));
    }

    [Fact]
    public void E06_TheHandPositionIsStatedAgainAtThePhraseStart()
    {
        var (arrangement, level) = Chart();
        arrangement.EventPoints.Add(new EventPoint { Position = At(8), Phrase = "riff2" });
        level.Anchors.Add(new FretAnchor(At(0), 12, 4));
        level.Notes.Add(Note(1, 0, 12));
        level.Notes.Add(Note(9, 0, 13));

        FixClears(arrangement, level, "E06", l => Assert.Contains(l.Anchors, a => a.Position == At(8) && a.Fret == 12));
    }

    [Fact]
    public void L15_TwoIdenticalChords_KeepsTheOneOnTheHandShapesTemplate()
    {
        var (arrangement, level) = Chart();
        arrangement.ChordTemplates.Add(Grip(0, 7));
        var named = Grip(1, 7);
        named.Name = "A5";
        arrangement.ChordTemplates.Add(named);
        level.Anchors.Add(new FretAnchor(At(0), 7, 4));
        level.Chords.Add(Dyad(2, 0, 7));
        level.Chords.Add(Dyad(2, 1, 7));
        level.HandShapes.Add(new HandShape { TemplateId = 1, Position = At(2), EndPosition = At(3) });

        FixClears(arrangement, level, "L15", l => Assert.Equal(1, Assert.Single(l.Chords).TemplateId));
    }

    [Fact]
    public void NoFix_WhenTheSoundsInBetweenDoNotFitTheMovedAnchor()
    {
        var (arrangement, level) = Chart();
        level.Anchors.Add(new FretAnchor(At(0), 5, 4));
        level.Anchors.Add(new FretAnchor(At(3), 7, 4));
        level.Notes.Add(Note(0, 2, 5));
        level.Notes.Add(Note(1, 2, 7));
        level.Notes.Add(Note(2, 1, 5));
        level.Notes.Add(Note(3, 2, 9, HopoType.HammerOn));

        var finding = Assert.Single(Validate(arrangement), i => i.Code == "D53");
        Assert.Null(IssueFixPlanner.Placement(FixedChordNamingPolicy.Default, finding, arrangement, level, Beats));
    }
}
