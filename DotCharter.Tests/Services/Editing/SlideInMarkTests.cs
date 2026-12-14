using DotCharter.Core.Linking;
using DotCharter.Services.Editing.Highway.HighwayCommands;
using DotCharter.Services.Parsing.GuitarPro;
using DotCharter.Services.Parsing.Rscp;
using DotCharter.Services.Parsing.Xml.Song;

namespace DotCharter.Tests.Services.Editing;

/// <summary>
///     The slide-in mark (#1423): the chart keeps "slides in from below / above", and only the Rocksmith-bound output
///     builds the short start note, in one place (<see cref="RocksmithSlideIns" />), at the distance the export setting
///     names.
/// </summary>
public class SlideInMarkTests
{
    private static Arrangement MarkedArrangement(SlideInDirection direction = SlideInDirection.FromBelow, int fret = 7)
    {
        var arrangement = new Arrangement();
        var level = new ChartLevel();
        level.Notes.Add(new GuitarNote
        {
            Position = new FractionalPosition(4),
            Sustain = new FractionalPosition(1),
            StringIndex = 2,
            Fret = fret,
            SlideIn = direction
        });
        arrangement.Levels.Add(level);
        return arrangement;
    }

    [Fact]
    public void AnUnmarkedArrangement_GoesToRocksmithAsTheSameInstance()
    {
        var arrangement = MarkedArrangement(SlideInDirection.None);

        Assert.Same(arrangement, RocksmithSlideIns.ForRocksmith(arrangement));
    }

    [Fact]
    public void ForRocksmith_BuildsAStartNoteThatSlidesIntoTheMarkedNote_AndLeavesTheChartAlone()
    {
        var chart = MarkedArrangement();

        var played = RocksmithSlideIns.ForRocksmith(chart);

        var notes = played.Levels[0].Notes.OrderBy(n => n.Position).ToList();
        Assert.Equal(2, notes.Count);
        var (start, target) = (notes[0], notes[1]);
        Assert.Equal(new FractionalPosition(4), start.Position);
        Assert.Equal(5, start.Fret);
        Assert.Equal(7, start.SlideTo);
        Assert.True(start.LinkNext);
        Assert.Equal(new FractionalPosition(4, new Fraction(1, 4)), target.Position);
        Assert.Equal(new FractionalPosition(0, new Fraction(3, 4)), target.Sustain);
        Assert.All(notes, n => Assert.Equal(SlideInDirection.None, n.SlideIn));

        var kept = Assert.Single(chart.Levels[0].Notes);
        Assert.Equal(SlideInDirection.FromBelow, kept.SlideIn);
        Assert.Equal(new FractionalPosition(4), kept.Position);
        Assert.Same(played, RocksmithSlideIns.ForRocksmith(played));
    }

    [Fact]
    public void FromAbove_StartsAboveTheNote()
    {
        var played = RocksmithSlideIns.ForRocksmith(MarkedArrangement(SlideInDirection.FromAbove));

        Assert.Equal(9, played.Levels[0].Notes.OrderBy(n => n.Position).First().Fret);
    }

    [Theory]
    [InlineData(1, 6)]
    [InlineData(2, 5)]
    [InlineData(3, 4)]
    [InlineData(9, 4)]
    public void TheDistanceSetting_ChangesOnlyTheExport(int distance, int startFret)
    {
        var chart = MarkedArrangement();
        var project = new ChartProject();
        for (var i = 0; i < 12; i++)
            project.Beats.Add(new BeatMarker { Time = i * 500.0, Bpm = 120, BeatsInMeasure = 4, NoteDenominator = 4, IsMeasure = i % 4 == 0 });
        project.Arrangements.Add(chart);

        var xml = new RsXmlSongWriter { SlideInFretDistance = distance }.Write(project);

        var notes = xml.Descendants("level").First().Descendants("note").ToList();
        Assert.Equal(2, notes.Count);
        Assert.Equal(startFret.ToString(System.Globalization.CultureInfo.InvariantCulture), notes[0].Attribute("fret")!.Value);
        Assert.Equal("7", notes[0].Attribute("slideTo")!.Value);
        var kept = Assert.Single(chart.Levels[0].Notes);
        Assert.Equal(SlideInDirection.FromBelow, kept.SlideIn);
    }

    [Fact]
    public void AStartThatWouldLeaveTheNeck_OrAnOpenNote_GetsNoStart()
    {
        Assert.Null(RocksmithSlideIns.StartFret(new GuitarNote { Fret = 2, SlideIn = SlideInDirection.FromBelow }, 2, 0));
        Assert.Null(RocksmithSlideIns.StartFret(new GuitarNote { Fret = 0, SlideIn = SlideInDirection.FromAbove }, 2, 0));
        Assert.Null(RocksmithSlideIns.StartFret(new GuitarNote { Fret = 6, SlideIn = SlideInDirection.FromBelow }, 2, 5));
        Assert.Equal(7, RocksmithSlideIns.StartFret(new GuitarNote { Fret = 9, SlideIn = SlideInDirection.FromBelow }, 2, 5));
    }

    [Fact]
    public void AChordSlidingInOnTwoStrings_GetsAStartChordFingeredLikeTheChord_WithItsOwnHandShape()
    {
        var arrangement = new Arrangement();
        arrangement.ChordTemplates.Add(new ChordTemplate { Id = 0, Frets = { [3] = 12, [4] = 12 }, Fingers = { [3] = 3, [4] = 3 } });
        var level = new ChartLevel();
        var chord = new Chord { Position = new FractionalPosition(2), TemplateId = 0 };
        chord.ChordNotes.Add(new ChordNote { StringIndex = 3, Fret = 12, Sustain = new FractionalPosition(1), SlideIn = SlideInDirection.FromBelow });
        chord.ChordNotes.Add(new ChordNote { StringIndex = 4, Fret = 12, Sustain = new FractionalPosition(1), SlideIn = SlideInDirection.FromBelow });
        level.Chords.Add(chord);
        level.HandShapes.Add(new HandShape { Position = new FractionalPosition(2), EndPosition = new FractionalPosition(3), TemplateId = 0 });
        arrangement.Levels.Add(level);

        var played = RocksmithSlideIns.ForRocksmith(arrangement);

        var chords = played.Levels[0].Chords.OrderBy(c => c.Position).ToList();
        Assert.Equal(2, chords.Count);
        var startTemplate = played.ChordTemplates.Single(t => t.Id == chords[0].TemplateId);
        Assert.Equal(10, startTemplate.Frets[3]);
        Assert.Equal(3, startTemplate.Fingers[3]);
        Assert.All(chords[0].ChordNotes, cn => Assert.Equal(12, cn.SlideTo));
        var shapes = played.Levels[0].HandShapes.OrderBy(h => h.Position).ToList();
        Assert.Equal(2, shapes.Count);
        Assert.Equal(chords[1].Position, shapes[1].Position);
        Assert.Single(arrangement.ChordTemplates);
    }

    [Fact]
    public void TheMarkSurvivesASaveAndLoad_AndAnOlderFileLoadsUnmarked()
    {
        Assert.Equal(SlideInDirection.FromBelow, RscpSlideIn.Parse(RscpSlideIn.Format(SlideInDirection.FromBelow)));
        Assert.Equal(SlideInDirection.FromAbove, RscpSlideIn.Parse(RscpSlideIn.Format(SlideInDirection.FromAbove)));
        Assert.Null(RscpSlideIn.Format(SlideInDirection.None));
        Assert.Equal(SlideInDirection.None, RscpSlideIn.Parse(null));
    }

    [Fact]
    public void TheGuitarProSentinel_BecomesTheMark_NotAStartNote()
    {
        var level = new ChartLevel();
        level.Notes.Add(new GuitarNote { Position = new FractionalPosition(1), Sustain = new FractionalPosition(1), Fret = 7, SlideTo = GpNoteParser.SlideInFromAbove });
        level.Notes.Add(new GuitarNote { Position = new FractionalPosition(2), Sustain = new FractionalPosition(1), Fret = 0, SlideTo = GpNoteParser.SlideInFromBelow });

        Assert.Equal(1, GpPostProcessor.MarkSlideIns(level));

        Assert.Equal(2, level.Notes.Count);
        Assert.All(level.Notes, n => Assert.Null(n.SlideTo));
        Assert.Equal(SlideInDirection.FromAbove, level.Notes[0].SlideIn);
        Assert.Equal(SlideInDirection.None, level.Notes[1].SlideIn);
    }

    [Fact]
    public void TheToggle_StepsNoneBelowAboveNone()
    {
        Assert.Equal(SlideInDirection.FromBelow, SelectedNoteMutationCommands.NextSlideIn(SlideInDirection.None));
        Assert.Equal(SlideInDirection.FromAbove, SelectedNoteMutationCommands.NextSlideIn(SlideInDirection.FromBelow));
        Assert.Equal(SlideInDirection.None, SelectedNoteMutationCommands.NextSlideIn(SlideInDirection.FromAbove));
    }

    [Fact]
    public void CopiesAndTheLinkingKey_CarryTheMark()
    {
        var note = new GuitarNote { Fret = 5, SlideIn = SlideInDirection.FromAbove };
        Assert.Equal(SlideInDirection.FromAbove, note.Clone().SlideIn);

        var a = MarkedArrangement();
        var b = MarkedArrangement(SlideInDirection.FromAbove);
        var beats = new List<BeatMarker>();
        for (var i = 0; i < 12; i++) beats.Add(new BeatMarker { Time = i * 500.0, Bpm = 120, BeatsInMeasure = 4, NoteDenominator = 4, IsMeasure = i % 4 == 0 });
        var keyA = MeasureContentIndex.ForHardestLevel(a, beats, MeasureContentOptions.Detection).KeyFor(1);
        var keyB = MeasureContentIndex.ForHardestLevel(b, beats, MeasureContentOptions.Detection).KeyFor(1);
        Assert.NotEqual(keyA, keyB);
    }
}
