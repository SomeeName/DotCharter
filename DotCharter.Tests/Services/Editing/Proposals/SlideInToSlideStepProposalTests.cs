using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Proposals;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>#1551 item 3: the <c>slideInToSlide</c> step converts the slide-in marks of a range as one undo step.</summary>
public sealed class SlideInToSlideStepProposalTests
{
    private static ChartProposalFixture Rig(out GuitarNote marked)
    {
        var f = new ChartProposalFixture();
        CopyEditsStepProposalTests.MakeLeadClean(f);
        marked = f.Level.Notes.Single(n => n.Position == At(3));
        marked.SlideIn = SlideInDirection.FromBelow;
        // The hand moves where the slide lands, as a slide into a new position does (no D123), and nothing sits after it.
        foreach (var later in f.Level.Notes.Where(n => n.Position > At(3) && n.Position < At(8)).ToList()) f.Level.Notes.Remove(later);
        marked.Fret = 7;
        f.Level.Anchors[0] = new FretAnchor(At(0), 5, 4);
        f.Level.Anchors.Insert(1, new FretAnchor(At(3), 7, 4));
        marked.Sustain = new FractionalPosition(0, new Fraction(1, 2));
        return f;
    }

    private static ChartProposalVerdict Propose(ChartProposalFixture f, ChordStepSpan span) =>
        f.Host.Propose(f.Project,
            new ChartProposalRequest(Client, ChartProposalKind.Operations, -1, "", f.Project.GetRevision()) { Operations = [new SlideInToSlideStep(span)] });

    private static ChordStepSpan Span(int from, int to) => new(new ChartArrangementTarget(0, "Lead"), null, At(from), At(to));

    [Fact]
    public void ConvertsTheMarkedNotesOfTheRange_AsOneUndoStep()
    {
        var f = Rig(out var marked);
        var state = new ProjectState { ActiveProject = f.Project, ActiveArrangement = f.Arrangement, ActiveLevel = f.Level };
        var history = new HistoryService(new FakeAppLogger(), new EditingScope(state));
        var before = f.Snapshot();

        var verdict = Propose(f, Span(0, 8));

        Assert.True(verdict.IsHeld, string.Join("; ", verdict.Rejections.Select(x => $"{x.Code}: {x.Reason}")));
        var held = verdict.Proposal!;
        Assert.Equal(before, f.Snapshot());
        Assert.Equal(ChartProposalApplyResult.Applied, f.Host.Apply(held.Id, f.Project, history));
        Assert.Single(history.GetUndoSteps());
        var start = Assert.Single(f.Level.Notes, n => n.Position == At(3) - new FractionalPosition(0, new Fraction(1, 4)));
        Assert.Equal((marked.Fret - 2, marked.Fret, true), (start.Fret, start.SlideTo ?? -1, start.LinkNext));
        Assert.Equal(SlideInDirection.None, marked.SlideIn);

        history.Undo();
        Assert.Equal(before, f.Snapshot());
        Assert.Equal(SlideInDirection.FromBelow, marked.SlideIn);
    }

    [Fact]
    public void AnEmptyRangeOrNoMark_IsRefusedAsNoChange_AndNothingIsWritten()
    {
        var f = Rig(out _);
        var before = f.Snapshot();

        var verdict = Propose(f, Span(4, 8));

        Assert.False(verdict.IsHeld);
        Assert.Equal(Codes.NoChange, verdict.Rejections.Single().Code);
        Assert.Equal(before, f.Snapshot());
    }
}
