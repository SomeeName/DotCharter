using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Parsing.Rscp;
using DotCharter.Services.Parsing.Xml.Song;

namespace DotCharter.Tests.Services.Editing;

/// <summary>
///     #1475: a slide-in starts where the sliding finger was in the hand position before the note (previous FHP + the
///     landing finger - 1), falls back to the fixed distance when the hand does not shift, and the charter can set the
///     start fret on the mark, which wins. The export, the 3D preview and the synth all read the same rule.
/// </summary>
public class SlideInStartFretTests
{
    private static readonly FractionalPosition At = new(4);
    private static readonly FractionalPosition Landing = new(4, new Fraction(1, 4));

    private static GuitarNote Marked(int fret = 12, SlideInDirection direction = SlideInDirection.FromBelow, int? own = null) => new()
    {
        Position = At,
        Sustain = new FractionalPosition(1),
        StringIndex = 5,
        Fret = fret,
        SlideIn = direction,
        SlideInFret = own
    };

    /// <summary>The hand at FHP 7, then FHP 12 on the landing, as the generator writes it (the shift after the start note).</summary>
    private static List<FretAnchor> SevenThenTwelve() => [new(FractionalPosition.Zero, 7), new(Landing, 12)];

    [Fact]
    public void StartFret_FollowsTheHandBeforeTheNote()
    {
        Assert.Equal(7, RocksmithSlideIns.StartFret(Marked(), At, Landing, SevenThenTwelve(), 2, 0));
        // The landing finger counts too: 14 under FHP 12 is the third finger, which was on 9 at FHP 7.
        Assert.Equal(9, RocksmithSlideIns.StartFret(Marked(14), At, Landing, SevenThenTwelve(), 2, 0));
        // A shift written ON the note itself reads the same.
        Assert.Equal(7, RocksmithSlideIns.StartFret(Marked(), At, Landing, [new(FractionalPosition.Zero, 7), new(At, 12)], 2, 0));
    }

    [Fact]
    public void StartFret_WithNoHandShift_OrAShiftTheOtherWay_FallsBackToTheDistance()
    {
        Assert.Equal(10, RocksmithSlideIns.StartFret(Marked(), At, Landing, [new(FractionalPosition.Zero, 12)], 2, 0));
        Assert.Equal(10, RocksmithSlideIns.StartFret(Marked(), At, Landing, [], 2, 0));
        Assert.Equal(14, RocksmithSlideIns.StartFret(Marked(direction: SlideInDirection.FromAbove), At, Landing, SevenThenTwelve(), 2, 0));
    }

    [Fact]
    public void TheCharterStartFret_Wins_UnlessItIsOnTheWrongSide()
    {
        Assert.Equal(9, RocksmithSlideIns.StartFret(Marked(own: 9), At, Landing, SevenThenTwelve(), 2, 0));
        Assert.Equal(9, RocksmithSlideIns.StartFret(Marked(own: 9), 2, 0));
        Assert.Equal(7, RocksmithSlideIns.StartFret(Marked(own: 14), At, Landing, SevenThenTwelve(), 2, 0));
    }

    [Fact]
    public void TheRocksmithXml_PutsTheStartNoteOnTheHandRuleFret()
    {
        var project = new ChartProject();
        for (var i = 0; i < 12; i++)
            project.Beats.Add(new BeatMarker { Time = i * 500.0, Bpm = 120, BeatsInMeasure = 4, NoteDenominator = 4, IsMeasure = i % 4 == 0 });
        var arrangement = new Arrangement();
        var level = new ChartLevel();
        level.Notes.Add(new GuitarNote { Position = new FractionalPosition(1), Sustain = FractionalPosition.Zero, StringIndex = 5, Fret = 8 });
        level.Notes.Add(Marked());
        foreach (var anchor in SevenThenTwelve()) level.Anchors.Add(anchor);
        arrangement.Levels.Add(level);
        project.Arrangements.Add(arrangement);

        var xml = new RsXmlSongWriter().Write(project);

        var notes = xml.Descendants("note").Where(n => n.Parent?.Name == "notes").ToList();
        Assert.Equal(["8", "7", "12"], notes.Select(n => n.Attribute("fret")?.Value));
        Assert.Equal("12", notes[1].Attribute("slideTo")?.Value);
        Assert.Equal(SlideInDirection.FromBelow, level.Notes[1].SlideIn);
    }

    [Fact]
    public void ThePreviewAndSynthCopy_ReadsTheAnchorsToo()
    {
        var sounding = RocksmithSlideIns.Sounding([Marked()], [], [], 0, anchors: SevenThenTwelve());

        Assert.Equal([7, 12], sounding.Notes.Select(n => n.Fret));
    }

    [Fact]
    public void TheStartFret_SurvivesSaveAndLoad_AndCopies_OnlyOnAMarkedSound()
    {
        Assert.Equal("9", RscpSlideIn.FormatFret(Marked(own: 9)));
        Assert.Null(RscpSlideIn.FormatFret(Marked(own: 9, direction: SlideInDirection.None)));
        Assert.Equal(9, RscpSlideIn.ParseFret("9"));
        Assert.Null(RscpSlideIn.ParseFret(null));
        Assert.Equal(9, Marked(own: 9).Clone().SlideInFret);
    }

    [Fact]
    public void ANotesStep_SetsAndClearsTheStartFret_AndRefusesOneOnTheWrongSide()
    {
        var note = Marked();

        Assert.Null(NoteTechniqueWriter.Write(note, At, new NoteTechniques(SlideInFret: 9)));
        Assert.Equal(9, note.SlideInFret);
        Assert.NotNull(NoteTechniqueWriter.Write(note, At, new NoteTechniques(SlideInFret: 13)));
        Assert.Null(NoteTechniqueWriter.Write(note, At, new NoteTechniques(SlideInFret: 0)));
        Assert.Null(note.SlideInFret);

        Assert.Null(NoteTechniqueWriter.Write(note, At, new NoteTechniques(SlideInFret: 9)));
        Assert.Null(NoteTechniqueWriter.Write(note, At, new NoteTechniques(SlideIn: SlideInDirection.None)));
        Assert.Null(note.SlideInFret);
    }
}
