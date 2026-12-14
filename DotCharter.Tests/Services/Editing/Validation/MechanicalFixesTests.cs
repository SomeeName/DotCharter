using System.Globalization;
using System.Resources;
using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.Editing.Maintenance;

namespace DotCharter.Tests.Services.Editing.Validation;

/// <summary>
///     #1870: findings whose message names the one edit that clears them get a Fix (<see cref="MechanicalFixes" />, D120
///     through <see cref="FhpPlacement" />): the finding is raised, the Issues tab's default fix clears it as one undo
///     step, nothing else moves, and Fix chart's finding pass (<see cref="FindingFixPass" />) runs it too.
/// </summary>
public sealed class MechanicalFixesTests
{
    private readonly List<BeatMarker> _beats = [.. Enumerable.Range(0, 12).Select(i => new BeatMarker { Time = i * 500.0, Bpm = 120 })];

    [Fact]
    public void I47_KeepsTheAnchor_AndShortensTheSlideByA32nd()
    {
        var (arrangement, slide, anchor) = SlideIntoAnchor(new FractionalPosition(1));
        var issue = Single(arrangement, ArrangementIssueType.AnchorCloseToUnpitchedSlide);
        var history = new HistoryService(new FakeAppLogger());

        history.Do(Fix(arrangement, issue));

        // A 32nd of a 4/4 beat is an eighth of the beat.
        Assert.Equal(new FractionalPosition(0, new Fraction(7, 8)), slide.Sustain);
        Assert.Equal(new FractionalPosition(2), anchor.Position);
        Assert.Equal(5, anchor.Fret);
        Assert.Empty(Of(arrangement, ArrangementIssueType.AnchorCloseToUnpitchedSlide));
        history.Undo();
        Assert.Equal(new FractionalPosition(1), slide.Sustain);
        Assert.Single(Of(arrangement, ArrangementIssueType.AnchorCloseToUnpitchedSlide));
    }

    [Fact]
    public void I47_ASlideTooShortToLoseA16th_GetsNoFix()
    {
        var (arrangement, _, _) = SlideIntoAnchor(new FractionalPosition(0, new Fraction(1, 16)));
        var issue = Single(arrangement, ArrangementIssueType.AnchorCloseToUnpitchedSlide);

        Assert.Null(IssueFixPlanner.Default(FixedChordNamingPolicy.Default, issue, arrangement, arrangement.Levels[0], _beats));
    }

    [Fact]
    public void I47_MessageSaysTheSlideIsShortened()
    {
        var resources = new ResourceManager("DotCharter.Localization.Resources", typeof(DotCharter.Localization.LocalizationService).Assembly);
        var text = resources.GetString("Validation_AnchorCloseToUnpitchedSlide", CultureInfo.InvariantCulture);

        Assert.Contains("1/32", text);
        Assert.DoesNotContain("move it slightly later", text);
    }

    [Fact]
    public void D25_RemovesTheRepeatedToneChange_Only()
    {
        var arrangement = WithNotes();
        arrangement.StartingTone = "Clean";
        var other = new ToneChange { Position = new FractionalPosition(4), ToneName = "Lead" };
        arrangement.ToneChanges.Add(new ToneChange { Position = new FractionalPosition(2), ToneName = "Clean" });
        arrangement.ToneChanges.Add(other);
        var issue = Single(arrangement, ArrangementIssueType.RepeatedTone);
        var history = new HistoryService(new FakeAppLogger());

        history.Do(Fix(arrangement, issue));

        Assert.Equal([other], arrangement.ToneChanges);
        Assert.Empty(Of(arrangement, ArrangementIssueType.RepeatedTone));
        history.Undo();
        Assert.Equal(2, arrangement.ToneChanges.Count);
    }

    [Fact]
    public void L17_EndsThePreviousHandShapeWhereTheNextStarts()
    {
        var arrangement = WithNotes();
        var level = arrangement.Levels[0];
        var first = new HandShape { Position = new FractionalPosition(1), EndPosition = new FractionalPosition(3) };
        var second = new HandShape { Position = new FractionalPosition(2), EndPosition = new FractionalPosition(4) };
        level.HandShapes.Add(first);
        level.HandShapes.Add(second);
        var issue = Single(arrangement, ArrangementIssueType.OverlappingHandShapes);
        var history = new HistoryService(new FakeAppLogger());

        history.Do(Fix(arrangement, issue));

        var trimmed = level.HandShapes.OrderBy(h => h.Position).ToList();
        Assert.Equal(new FractionalPosition(2), trimmed[0].EndPosition);
        Assert.Equal(new FractionalPosition(2), trimmed[1].Position);
        Assert.Equal(new FractionalPosition(4), trimmed[1].EndPosition);
        Assert.Empty(Of(arrangement, ArrangementIssueType.OverlappingHandShapes));
        history.Undo();
        Assert.Single(Of(arrangement, ArrangementIssueType.OverlappingHandShapes));
    }

    [Fact]
    public void D120_MovesTheShiftOntoTheNextNote()
    {
        var arrangement = WithNotes();
        var level = arrangement.Levels[0];
        var anchor = new FretAnchor(new FractionalPosition(1, new Fraction(1, 2)), 7);
        level.Anchors.Add(anchor);
        var issue = ArrangementIssues.Make(ArrangementIssueType.RuleFhpShiftOffNote, "Validation_RuleFhpShiftOffNote", 750, anchor: anchor,
            args: [7]);

        var fix = IssueFixPlanner.Default(FixedChordNamingPolicy.Default, issue, arrangement, level, _beats);

        Assert.NotNull(fix);
        fix.Execute();
        var moved = Assert.Single(level.Anchors);
        Assert.Equal(new FractionalPosition(2), moved.Position);
        Assert.Equal(7, moved.Fret);
    }

    [Fact]
    public void FixChartsFindingPass_RunsTheNewFixes()
    {
        var (arrangement, slide, _) = SlideIntoAnchor(new FractionalPosition(1));
        arrangement.StartingTone = "Clean";
        arrangement.ToneChanges.Add(new ToneChange { Position = new FractionalPosition(3), ToneName = "Clean" });
        var project = new ChartProject();
        foreach (var beat in _beats) project.Beats.Add(beat);
        project.Arrangements.Add(arrangement);
        var pass = new FindingFixPass(new ArrangementValidationService(new FakeAppLogger()), FixedChordNamingPolicy.Default);

        Assert.True(pass.Run(project, 0) >= 2);

        Assert.Empty(Of(arrangement, ArrangementIssueType.AnchorCloseToUnpitchedSlide));
        Assert.Empty(Of(arrangement, ArrangementIssueType.RepeatedTone));
        Assert.True(slide.Sustain < new FractionalPosition(1));
    }

    private (Arrangement Arrangement, GuitarNote Slide, FretAnchor Anchor) SlideIntoAnchor(FractionalPosition sustain)
    {
        var arrangement = WithNotes();
        var level = arrangement.Levels[0];
        var slideEnd = new FractionalPosition(2);
        var slide = new GuitarNote { Position = slideEnd - sustain, Fret = 5, SlideTo = 7, UnpitchedSlide = true, Sustain = sustain };
        level.Notes.Insert(0, slide);
        var anchor = new FretAnchor(slideEnd, 5);
        level.Anchors.Add(anchor);
        return (arrangement, slide, anchor);
    }

    private static Arrangement WithNotes()
    {
        var arrangement = new Arrangement();
        var level = new ChartLevel();
        arrangement.Levels.Add(level);
        level.Notes.Add(new GuitarNote { Position = new FractionalPosition(2), Fret = 5 });
        level.Notes.Add(new GuitarNote { Position = new FractionalPosition(5), Fret = 5 });
        return arrangement;
    }

    private IChartAction Fix(Arrangement arrangement, ArrangementIssue issue) =>
        Assert.IsAssignableFrom<IChartAction>(IssueFixPlanner.Default(FixedChordNamingPolicy.Default, issue, arrangement, arrangement.Levels[0], _beats));

    private ArrangementIssue Single(Arrangement arrangement, ArrangementIssueType type) => Assert.Single(Of(arrangement, type));

    private List<ArrangementIssue> Of(Arrangement arrangement, ArrangementIssueType type) =>
        [.. new ArrangementValidationService(new FakeAppLogger()).Validate(arrangement, _beats).Where(i => i.Type == type)];
}
