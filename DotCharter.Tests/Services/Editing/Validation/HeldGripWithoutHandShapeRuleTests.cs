using DotCharter.Services.Editing.ChordShapes;
using static DotCharter.Tests.Services.Editing.Validation.FhpHandFindingsTestKit;

namespace DotCharter.Tests.Services.Editing.Validation;

/// <summary>
///     #1550, I50: single notes that form one held grip but have no hand shape give a hint. A run needs three notes on
///     three strings at one fret each inside a four-fret span, and no hand shape over it; a string that plays two frets
///     is no grip. #1596: two strings taking turns are no grip either, and the fix adds a normal bar (reusing a template
///     with the same frets), with the arpeggio bar as the alternative.
/// </summary>
public sealed class HeldGripWithoutHandShapeRuleTests
{
    private static List<ArrangementIssue> Hints(Arrangement arrangement) => [.. Validate(arrangement).Where(i => i.Code == "I50")];

    private static List<string> Codes(Arrangement arrangement) => [.. Validate(arrangement).Select(i => i.Code).Order()];

    // The notes ring: each sustains one beat, up to the next note.
    private static (Arrangement Arrangement, ChartLevel Level) Grip(params (int String, int Fret)[] notes) => Grip(At(1), notes);

    private static (Arrangement Arrangement, ChartLevel Level) Grip(FractionalPosition sustain, params (int String, int Fret)[] notes)
    {
        var (arrangement, level) = Chart();
        level.Anchors.Add(new FretAnchor(At(0), notes.Min(n => n.Fret), 4));
        for (var i = 0; i < notes.Length; i++)
        {
            Note(level, At(i), notes[i].Fret, notes[i].String);
            level.Notes[i].Sustain = sustain;
        }

        return (arrangement, level);
    }

    // #1596, bar 8.4: frets 9/11/10 held on three strings.
    [Fact]
    public void ThreeNotesOnThreeStringsAtOneFretEach_GiveTheHint_AndTheFixAddsANormalBar()
    {
        var (arrangement, level) = Grip((1, 9), (2, 11), (3, 10));

        var hint = Assert.Single(Hints(arrangement));
        Assert.Same(level.Notes[0], hint.Note);
        var preview = IssueFixPreview.Of(FixedChordNamingPolicy.Default, hint, arrangement, level, Beats)!;
        Assert.Equal("Inspector_IssueFix_AddHandShape", preview.Fix.Key);
        Assert.Equal("Inspector_IssueFix_AddArpeggioHandShape", preview.Alternative!.Key);

        var before = Codes(arrangement).Where(c => c != "I50").ToList();
        var fix = IssueFixPlanner.Default(FixedChordNamingPolicy.Default, hint, arrangement, level, Beats);
        Assert.NotNull(fix);
        fix.Execute();
        Assert.Single(level.HandShapes);
        Assert.False(arrangement.ChordTemplates.First(t => t.Id == level.HandShapes[0].TemplateId).IsArpeggio);
        Assert.Empty(Hints(arrangement));
        Assert.Equal(before, Codes(arrangement));

        fix.Undo();
        Assert.Empty(level.HandShapes);
        Assert.Single(Hints(arrangement));

        var arpeggio = IssueFixPlanner.Alternative(FixedChordNamingPolicy.Default, hint, arrangement, level, Beats);
        Assert.NotNull(arpeggio);
        arpeggio.Execute();
        Assert.True(arrangement.ChordTemplates.First(t => t.Id == level.HandShapes[0].TemplateId).IsArpeggio);
    }

    [Fact]
    public void TheFix_ReusesANormalTemplateWithTheSameFrets()
    {
        var (arrangement, level) = Grip((1, 9), (2, 11), (3, 10));
        var template = new ChordTemplate { Id = 7, Name = "grip", Frets = new() { [1] = 9, [2] = 11, [3] = 10 } };
        arrangement.ChordTemplates.Add(template);
        var templates = arrangement.ChordTemplates.Count;

        IssueFixPlanner.Default(FixedChordNamingPolicy.Default, Assert.Single(Hints(arrangement)), arrangement, level, Beats)!.Execute();

        Assert.Equal(7, Assert.Single(level.HandShapes).TemplateId);
        Assert.Equal(templates, arrangement.ChordTemplates.Count);
    }

    [Fact]
    public void TooFewNotes_OneString_TwoStrings_OrAWideSpan_GiveNoHint()
    {
        Assert.Empty(Hints(Grip((1, 5), (2, 7)).Arrangement));
        Assert.Empty(Hints(Grip((1, 5), (1, 5), (1, 5)).Arrangement));
        Assert.Empty(Hints(Grip((1, 5), (2, 10), (3, 5), (2, 10)).Arrangement));
        // #1596, bar 21.1: D12, G11, D12 is two notes alternating, not a grip.
        Assert.Empty(Hints(Grip((2, 12), (3, 11), (2, 12)).Arrangement));
        Assert.Empty(Hints(Grip((1, 5), (2, 7), (1, 5), (2, 7)).Arrangement));
    }

    [Fact]
    public void AStringThatPlaysTwoFrets_OrANoteAlreadyUnderAHandShape_GivesNoHint()
    {
        var (arrangement, level) = Grip((1, 5), (2, 7), (3, 6), (1, 5));
        Assert.Single(Hints(arrangement));
        level.Notes[3].Hopo = HopoType.PullOff;
        level.Notes[3].Fret = 4;
        Assert.Empty(Hints(arrangement));

        var (covered, coveredLevel) = Grip((1, 5), (2, 7), (3, 6), (1, 5));
        coveredLevel.HandShapes.Add(new HandShape { Position = At(0), EndPosition = At(4), TemplateId = 0 });
        Assert.Empty(Hints(covered));
    }

    // A quick lick on three strings fits one hand position but holds nothing.
    [Fact]
    public void AMelodicLickWhoseNotesDoNotRingTogether_GivesNoHint()
    {
        Assert.Empty(Hints(Grip(FractionalPosition.Zero, (1, 14), (2, 16), (3, 17)).Arrangement));
        Assert.Empty(Hints(Grip(new FractionalPosition(0, new Fraction(1, 4)), (1, 17), (2, 19), (3, 17), (1, 17)).Arrangement));

        var (arrangement, level) = Grip(FractionalPosition.Zero, (1, 17), (2, 19), (3, 17), (1, 17));
        level.Notes[1].Hopo = HopoType.HammerOn;
        level.Notes[2].SlideTo = 19;
        level.Notes[3].BendValues.Add(new BendValue(At(3), 2));
        Assert.Empty(Hints(arrangement));
    }

    [Fact]
    public void AnArpeggioWhoseNotesRingIntoEachOther_StillGivesTheHint()
    {
        Assert.Single(Hints(Grip(At(1), (1, 9), (2, 11), (3, 10)).Arrangement));
        // Sustains longer than the spacing overlap the next note.
        Assert.Single(Hints(Grip(At(3), (1, 9), (2, 11), (3, 10)).Arrangement));

        // One short note in the middle breaks the ring.
        var (arrangement, level) = Grip(At(1), (1, 9), (2, 11), (3, 10), (1, 9));
        level.Notes[1].Sustain = FractionalPosition.Zero;
        Assert.Empty(Hints(arrangement));
    }
}
