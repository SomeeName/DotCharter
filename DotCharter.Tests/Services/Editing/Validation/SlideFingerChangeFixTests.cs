using DotCharter.Services.Editing.Fingering;
using DotCharter.Services.Editing.FretAnchors;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Editing.Quality;
using DotCharter.Services.Editing.ChordShapes;

namespace DotCharter.Tests.Services.Editing.Validation;

/// <summary>
///     #1561, I43: a slide that changes finger gets a one-click fix. It picks the smallest anchor change: the anchor at
///     the slide's end moved, the one at its start removed, or that one moved. It clears the finding, adds no finding
///     of another code, is one undo step, and also runs through the fixAll step.
/// </summary>
public sealed class SlideFingerChangeFixTests
{
    private const string Code = "I43";

    private static readonly List<BeatMarker> Beats =
    [
        .. Enumerable.Range(0, 33).Select(i => new BeatMarker { Time = i * 500.0, Bpm = 120, IsMeasure = i % 4 == 0, BeatsInMeasure = 4 })
    ];

    private static FractionalPosition At(int beat) => new(beat);

    private static GuitarNote Note(int beat, int fret) => new() { Position = At(beat), StringIndex = 1, Fret = fret };

    private static GuitarNote Slide(int beat, int from, int to) => new()
    {
        Position = At(beat), StringIndex = 1, Fret = from, Sustain = new FractionalPosition(1), SlideTo = to
    };

    private static (Arrangement Arrangement, ChartLevel Level) Chart((int Beat, int Fret)[] anchors, params GuitarNote[] notes)
    {
        var arrangement = new Arrangement { Name = "Bass", Tuning = ["E", "A", "D", "G"] };
        arrangement.EventPoints.Add(new EventPoint { Position = At(0), Phrase = "riff" });
        var level = new ChartLevel();
        arrangement.Levels.Add(level);
        foreach (var (beat, fret) in anchors) level.Anchors.Add(new FretAnchor(At(beat), fret, 4));
        foreach (var note in notes) level.Notes.Add(note);
        return (arrangement, level);
    }

    // The slide 8 to 12 starts on finger 2 under fret 7 and lands on finger 3 under fret 10; the notes after fit 11.
    private static (Arrangement, ChartLevel) EndMoves() =>
        Chart([(0, 7), (3, 10)], Note(0, 7), Slide(2, 8, 12), Note(4, 11), Note(5, 12));

    // Finger 2 to 3 again, but the notes after the slide need fret 10 to stay: the start anchor goes down instead.
    private static (Arrangement, ChartLevel) StartMoves() =>
        Chart([(0, 7), (3, 10)], Note(0, 7), Slide(2, 8, 12), Note(4, 10), Note(5, 12));

    // The anchor at beat 1 puts the slide on finger 1; the one before it (fret 6) puts it on finger 2 like the landing.
    private static (Arrangement, ChartLevel) StartRemoved() =>
        Chart([(0, 6), (1, 7), (3, 8)], Note(0, 6), Note(1, 7), Slide(2, 7, 9), Note(4, 8));

    private static List<ArrangementIssue> Validate(Arrangement arrangement) =>
        [.. new ArrangementValidationService(new FakeAppLogger()).Validate(arrangement, Beats)];

    [Fact]
    public void TheEndAnchorMoves_WhenTheNotesAfterTheSlideFit()
    {
        var (arrangement, level) = EndMoves();
        FixClears(arrangement, level, [(0, 7), (3, 11)]);
    }

    [Fact]
    public void TheStartAnchorMoves_WhenMovingTheEndAnchorWouldPushNotesOut()
    {
        var (arrangement, level) = StartMoves();
        FixClears(arrangement, level, [(0, 6), (3, 10)]);
    }

    [Fact]
    public void TheStartAnchorIsRemoved_WhenTheOneBeforeKeepsTheFinger()
    {
        var (arrangement, level) = StartRemoved();
        FixClears(arrangement, level, [(0, 6), (3, 8)]);
    }

    [Fact]
    public void WhenNoChangeFits_NoFixIsOffered()
    {
        var (arrangement, level) = Chart([(0, 7), (3, 10)], Note(0, 7), Slide(2, 8, 12), Note(4, 10), Note(5, 12), Note(1, 10));
        var finding = Assert.Single(Validate(arrangement), i => i.Code == Code);
        Assert.Null(IssueFixPlanner.Default(FixedChordNamingPolicy.Default, finding, arrangement, level, Beats));
    }

    [Fact]
    public void FixAll_OverTheProposalSteps_ClearsTheFinding()
    {
        var reporter = new ChartQualityReporter(new ArrangementValidationService(new FakeAppLogger()));
        var (arrangement, level) = StartMoves();
        var project = new ChartProject();
        foreach (var b in Beats)
            project.Beats.Add(new BeatMarker { Time = b.Time, Bpm = b.Bpm, IsMeasure = b.IsMeasure, BeatsInMeasure = 4 });
        project.Arrangements.Add(arrangement);
        var host = new ChartProposalHost(new FingeringGenerationService(), reporter, new FretAnchorGenerationService());
        var history = new HistoryService(new FakeAppLogger());
        Assert.Contains(reporter.Build(project).Findings, f => f.Code == Code);

        var request = new ChartProposalRequest("Test client", ChartProposalKind.Operations, -1, "", project.GetRevision())
        {
            Operations = [new FixAllStep(new ChartArrangementTarget(0, "Bass"), "i43", null, null, reporter)]
        };
        var verdict = host.Propose(project, request);
        Assert.True(verdict.IsHeld, string.Join("; ", verdict.Rejections.Select(x => $"{x.Code}: {x.Reason}")));
        Assert.Equal(ChartProposalApplyResult.Applied, host.Apply(verdict.Proposal!.Id, project, history));
        Assert.DoesNotContain(reporter.Build(project).Findings, f => f.Code == Code);
        Assert.Contains(level.Anchors, a => a.Position == At(0) && a.Fret == 6);
    }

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
