using DotCharter.Services.Editing.Fingering;
using DotCharter.Services.Editing.FretAnchors;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Editing.Quality;
using DotCharter.UI.ViewModels.Editor.Inspector;
using DotCharter.Services.Editing.ChordShapes;

namespace DotCharter.Tests.Services.Editing.Validation;

/// <summary>
///     #1417, D123: a pitched slide that moves the hand while the FHP stays. The reported bass case (FHP 7, a slide from
///     7 to 9, no FHP change) fires; the same chart with an FHP at the slide's end does not; the fix puts that FHP there
///     with no other finding, over the Issues tab, fixFinding and fixAll; and auto FHP on the chart leaves no D123.
/// </summary>
public sealed class SlideHandShiftRuleTests
{
    private const string Code = "D123";

    private static readonly List<BeatMarker> Beats =
    [
        .. Enumerable.Range(0, 33).Select(i => new BeatMarker { Time = i * 500.0, Bpm = 120, IsMeasure = i % 4 == 0, BeatsInMeasure = 4 })
    ];

    private static FractionalPosition At(int beat) => new(beat);

    private static GuitarNote Note(int beat, int s, int fret) => new() { Position = At(beat), StringIndex = s, Fret = fret };

    private static GuitarNote Slide(int beat, int s, int from, int to, bool unpitched = false) => new()
    {
        Position = At(beat), StringIndex = s, Fret = from, Sustain = new FractionalPosition(1),
        SlideTo = to, UnpitchedSlide = unpitched
    };

    /// <summary>The reported bass part: FHP 7, notes on 7, a 7 to 9 slide on beat 2, then 9 and 10 from the new spot.</summary>
    private static (Arrangement Arrangement, ChartLevel Level) Reported()
    {
        var arrangement = new Arrangement { Name = "Bass", Tuning = ["E", "A", "D", "G"] };
        arrangement.EventPoints.Add(new EventPoint { Position = At(0), Phrase = "riff" });
        var level = new ChartLevel();
        arrangement.Levels.Add(level);
        level.Anchors.Add(new FretAnchor(At(0), 7, 4));
        level.Notes.Add(Note(0, 1, 7));
        level.Notes.Add(Note(1, 1, 7));
        level.Notes.Add(Slide(2, 1, 7, 9));
        level.Notes.Add(Note(4, 1, 9));
        level.Notes.Add(Note(5, 1, 10));
        return (arrangement, level);
    }

    private static List<ArrangementIssue> Validate(Arrangement arrangement) =>
        [.. new ArrangementValidationService(new FakeAppLogger()).Validate(arrangement, Beats)];

    [Fact]
    public void TheReportedSlide_Fires_AndAnFhpAtItsEnd_SilencesIt()
    {
        var (arrangement, level) = Reported();
        var finding = Assert.Single(Validate(arrangement), i => i.Code == Code);
        Assert.Same(level.Notes[2], finding.Note);
        Assert.Equal(7, finding.Anchor?.Fret);
        Assert.Equal("This slide moves the hand from fret 7 to 9, but the FHP stays on fret 7.", finding.Message);
        Assert.Equal(InspectorField.Anchor, InspectorIssueFieldMap.Map(finding.Type));
        Assert.DoesNotContain(Validate(arrangement), i => i.Code == "L05");

        level.Anchors.Add(new FretAnchor(At(3), 9, 4));
        Assert.DoesNotContain(Validate(arrangement), i => i.Code == Code);
    }

    [Fact]
    public void AnFhpRestatedOnTheSameFretAtTheEnd_StillFires()
    {
        var (arrangement, level) = Reported();
        level.Anchors.Add(new FretAnchor(At(3), 7, 4));
        Assert.Single(Validate(arrangement), i => i.Code == Code);
    }

    [Fact]
    public void AChordSlide_Fires()
    {
        var (arrangement, level) = Reported();
        level.Notes.RemoveAt(2);
        var chord = new Chord { Position = At(2), TemplateId = -1 };
        chord.ChordNotes.Add(new ChordNote { StringIndex = 1, Fret = 7, SlideTo = 9, Sustain = new FractionalPosition(1) });
        chord.ChordNotes.Add(new ChordNote { StringIndex = 2, Fret = 9, SlideTo = 11, Sustain = new FractionalPosition(1) });
        level.Chords.Add(chord);

        var finding = Assert.Single(Validate(arrangement), i => i.Code == Code);
        Assert.Same(chord, finding.Chord);
    }

    [Fact]
    public void UnpitchedSlides_ASlideInsideAHandShape_AndASlideThatShifts_DoNotFire()
    {
        var (arrangement, level) = Reported();
        level.Notes[2] = Slide(2, 1, 7, 9, unpitched: true);
        Assert.DoesNotContain(Validate(arrangement), i => i.Code == Code);

        (arrangement, level) = Reported();
        level.HandShapes.Add(new HandShape { Position = At(2), EndPosition = At(6), TemplateId = -1 });
        Assert.DoesNotContain(Validate(arrangement), i => i.Code == Code);

        (arrangement, level) = Reported();
        level.Anchors.Add(new FretAnchor(At(3), 8, 4));
        Assert.DoesNotContain(Validate(arrangement), i => i.Code == Code);
    }

    [Fact]
    public void TheFix_PutsTheFhpWhereTheSlideLands_KeepingTheSlidingFinger()
    {
        var (arrangement, level) = Reported();
        FixClears(arrangement, level, [(0, 7), (3, 9)]);
    }

    [Fact]
    public void WhenTheHandComesBack_TheSlideIsPlayedWithAHigherFinger_AndLandsWhereItStarted()
    {
        var (arrangement, level) = Reported();
        level.Notes.Add(Note(6, 1, 7));
        level.Notes.Add(Note(7, 1, 8));
        FixClears(arrangement, level, [(0, 7), (2, 5), (3, 7)]);
    }

    [Fact]
    public void WhenAHigherFingerDoesNotFitTheStart_TheStartFhpIsStatedAgainWhereTheHandComesBack()
    {
        var (arrangement, level) = Reported();
        level.Notes.Add(new GuitarNote { Position = At(2), StringIndex = 0, Fret = 10 });
        level.Notes.Add(Note(6, 1, 7));
        level.Notes.Add(Note(7, 1, 8));
        FixClears(arrangement, level, [(0, 7), (3, 9), (6, 7)]);
    }

    [Fact]
    public void AutoFhp_OnTheReportedChart_LeavesNoD123()
    {
        var (arrangement, level) = Reported();
        level.Notes.Add(Note(6, 1, 7));
        level.Notes.Add(Note(7, 1, 8));
        var generated = new FretAnchorGenerationService().GenerateAnchors(level, bassArrangement: true);
        level.Anchors.Clear();
        foreach (var anchor in generated) level.Anchors.Add(anchor);

        Assert.DoesNotContain(Validate(arrangement), i => i.Code == Code);
    }

    [Fact]
    public void FixFinding_AndFixAll_OverTheProposalSteps_PlaceTheLandingFhp()
    {
        var reporter = new ChartQualityReporter(new ArrangementValidationService(new FakeAppLogger()));
        var target = new ChartArrangementTarget(0, "Bass");
        foreach (var fixAll in new[] { false, true })
        {
            var project = Project();
            var host = new ChartProposalHost(new FingeringGenerationService(), reporter, new FretAnchorGenerationService());
            var history = new HistoryService(new FakeAppLogger());
            var finding = reporter.Build(project).Findings.First(f => f.Code == Code && f.TimeMs is not null);
            ChartOperationStep step = fixAll
                ? new FixAllStep(target, "d123", null, null, reporter)
                : new FixFindingStep(target, Code, Math.Round(finding.TimeMs!.Value, 1), null, false, reporter);

            var request = new ChartProposalRequest("Test client", ChartProposalKind.Operations, -1, "", project.GetRevision())
            {
                Operations = [step]
            };
            var verdict = host.Propose(project, request);
            Assert.True(verdict.IsHeld, string.Join("; ", verdict.Rejections.Select(x => $"{x.Code}: {x.Reason}")));
            Assert.Equal(ChartProposalApplyResult.Applied, host.Apply(verdict.Proposal!.Id, project, history));

            Assert.DoesNotContain(reporter.Build(project).Findings, f => f.Code == Code);
            Assert.Contains(project.Arrangements[0].Levels[0].Anchors, a => a.Position == At(3) && a.Fret == 9);
        }

        static ChartProject Project()
        {
            var project = new ChartProject();
            foreach (var b in Beats)
                project.Beats.Add(new BeatMarker { Time = b.Time, Bpm = b.Bpm, IsMeasure = b.IsMeasure, BeatsInMeasure = 4 });
            project.Arrangements.Add(Reported().Arrangement);
            return project;
        }
    }

    /// <summary>
    ///     The default fix (what the Issues tab, fixFinding and fixAll run) clears the one D123, leaves the
    ///     <paramref name="expected" /> anchors (beat, fret), adds no finding of another code, and one undo restores.
    /// </summary>
    private static void FixClears(Arrangement arrangement, ChartLevel level, (int Beat, int Fret)[] expected)
    {
        var before = Validate(arrangement);
        var finding = Assert.Single(before, i => i.Code == Code);
        Assert.True(IssueFixPlanner.CanOffer(FixedChordNamingPolicy.Default, finding, arrangement, level, Beats));
        Assert.Equal("Inspector_IssueFix_ReanchorSlide", IssueFixPreview.Of(FixedChordNamingPolicy.Default, finding, arrangement, level, Beats)!.Fix.Key);
        var fix = IssueFixPlanner.Default(FixedChordNamingPolicy.Default, finding, arrangement, level, Beats);
        Assert.NotNull(fix);
        string Anchors() => string.Join(";", level.Anchors.OrderBy(a => a.Position).Select(a => $"{a.Position.BeatId}:{a.Fret}:{a.Width}"));
        var anchorsBefore = Anchors();

        fix.Execute();
        var after = Validate(arrangement);
        Assert.DoesNotContain(after, i => i.Code == Code);
        foreach (var issue in after) Assert.Contains(before, i => i.Code == issue.Code);
        Assert.Equal(string.Join(";", expected.Select(e => $"{e.Beat}:{e.Fret}:4")), Anchors());

        fix.Undo();
        Assert.Equal(anchorsBefore, Anchors());
    }
}
