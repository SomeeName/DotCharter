using DotCharter.Services.Editing.Proposals;
using DotCharter.Presentation.Screens.Editor.Inspector;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>
///     #1382: the review block says in one short line what each chart step does, read off the step's contract: its name
///     in words and the places it names on the grid, a split as "at", a move as an arrow, a range from start to end.
/// </summary>
public sealed class ChartStepLineTests
{
    private static readonly ChartArrangementTarget Lead = new(0, "Lead");

    [Fact]
    public void Steps_ReadAsOneShortLineEach_FromTheirContract()
    {
        var english = FakeLocalization.English();
        var beats = new ChartProposalFixture().Project.Beats;
        string Line(ChartOperationStep step) => ChartOperationProposalText.Full([step], english, beats)[3..];

        Assert.Equal("split hand shape 3.1 at 3.2+1/2",
            Line(new SplitHandShapeStep(Lead, null, At(8), new FractionalPosition(9, new Fraction(1, 2)), new())));
        Assert.Equal("move FHP anchor 2.1 → 3.1", Line(new MoveAnchorStep(Lead, null, At(4), At(8))));
        Assert.Equal("add event 7.2", Line(new AddEventStep(Lead, At(25), ["B0"])));
        Assert.Equal("remove hand shape 1.3", Line(new RemoveHandShapeStep(Lead, null, At(2))));
    }

    [Fact]
    public void AStepWithNoWordsOfItsOwn_ReadsItsNameAndPlaces()
    {
        var english = FakeLocalization.English();
        var beats = new ChartProposalFixture().Project.Beats;

        Assert.Equal("merge chord template", ChartOperationProposalText.FromContract(new MergeChordTemplateStep(Lead, 1, 2), english, beats));
        Assert.Equal("edit event 5.1", ChartOperationProposalText.FromContract(new EditEventStep(Lead, At(16), ["E3"]), english, beats));
    }

    [Fact]
    public void TheRowGivesEachStepItsOwnLine()
    {
        var english = FakeLocalization.English();
        var beats = new ChartProposalFixture().Project.Beats;

        var text = ChartOperationProposalText.Short([new AddEventStep(Lead, At(24), ["E3"]), new RemoveEventStep(Lead, At(16), null)], english, beats);

        Assert.Equal(["add event 7.1", "remove event 5.1"], text.Split(Environment.NewLine));
    }
}
