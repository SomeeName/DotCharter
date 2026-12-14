using DotCharter.Services.Parsing.GuitarPro;

namespace DotCharter.Tests.Services.Parsing.GuitarPro;

/// <summary>
///     A slide-in into a chord imports as the slide-in mark on each sliding string (#1423); the chart holds no origin
///     chord. The Rocksmith form (<see cref="RocksmithSlideIns" />) builds the origin: a normal chord with its own hand
///     shape, while the target keeps its own shape, and every origin note sits on its target note's string, on any
///     string count. Only a pick scrape is split into notes.
/// </summary>
public sealed class GpChordSlideInHandShapeTests
{
    [Theory]
    [InlineData(6)]
    [InlineData(7)]
    public void SlideInIntoAChord_OriginAndTargetEachGetAHandShape_AndTheOriginKeepsTheTargetStrings(int strings)
    {
        var arr = new Arrangement { Name = "Bass", StringCount = strings, ArrangementType = ArrangementType.Bass };
        arr.TuningPitches.Clear();
        for (var i = 0; i < strings; i++) arr.TuningPitches.Add(new TuningOffset(0));
        var level = new ChartLevel { DifficultyIndex = 0 };
        arr.Levels.Add(level);
        var target = new Chord { Position = new FractionalPosition(1), NotationDuration = new Fraction(1, 1) };
        target.ChordNotes.Add(Note(strings - 6 + 1, 5));
        target.ChordNotes.Add(Note(strings - 6 + 2, 7));
        level.Chords.Add(target);
        level.Chords.Add(Plain(2, strings - 6 + 1, 5, strings - 6 + 2, 7));

        GpPostProcessor.Run(TestChordNaming.Policy, level, arr);

        Assert.Equal(2, level.Chords.Count);
        Assert.All(level.Chords[0].ChordNotes, n => Assert.Equal((SlideInDirection.FromBelow, null), (n.SlideIn, n.SlideTo)));
        RocksmithSlideIns.ApplyInPlace(arr, level, RocksmithSlideIns.DefaultFretDistance);

        var origin = level.Chords.OrderBy(c => c.Position).First();
        var landed = level.Chords.OrderBy(c => c.Position).Skip(1).First();
        Assert.True(origin.ChordNotes.All(n => n.SlideTo != null));
        Assert.Equal(
            landed.ChordNotes.Select(n => n.StringIndex).OrderBy(s => s),
            origin.ChordNotes.Select(n => n.StringIndex).OrderBy(s => s));
        Assert.False(origin.SplitIntoNotes);
        var originShape = Assert.Single(level.HandShapes, h => h.Position.CompareTo(landed.Position) < 0);
        Assert.Equal(origin.Position, originShape.Position);
        Assert.Equal(origin.TemplateId, originShape.TemplateId);
        Assert.True(originShape.EndPosition.CompareTo(landed.Position) <= 0);
        Assert.Contains(level.HandShapes, h => h.Position.Equals(landed.Position) && h.TemplateId == landed.TemplateId);
    }

    private static ChordNote Note(int s, int fret) => new()
    {
        StringIndex = s,
        Fret = fret,
        Sustain = new FractionalPosition(1),
        SlideTo = GpNoteParser.SlideInFromBelow
    };

    private static Chord Plain(int beat, int s1, int f1, int s2, int f2)
    {
        var chord = new Chord { Position = new FractionalPosition(beat), NotationDuration = new Fraction(1, 1) };
        chord.ChordNotes.Add(new ChordNote { StringIndex = s1, Fret = f1, Sustain = new FractionalPosition(1) });
        chord.ChordNotes.Add(new ChordNote { StringIndex = s2, Fret = f2, Sustain = new FractionalPosition(1) });
        return chord;
    }
}
