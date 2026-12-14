using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Proposals;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>
///     The synth play-style step (#1294): the Mixer tab's Playing style card as a held proposal. It edits the rules the
///     arrangement plays by (guitar or bass), changes nothing until Apply, applies as one undo step that one undo takes
///     back, and is refused with a reason when it cannot run.
/// </summary>
public sealed class SynthPlayStyleStepProposalTests
{
    private sealed class Rig
    {
        public Rig()
        {
            F.Project.Arrangements.Add(new Arrangement { Name = "Bass", ArrangementType = ArrangementType.Bass, Tuning = ["E", "A", "D", "G"] });
            var state = new ProjectState { ActiveProject = F.Project, ActiveArrangement = F.Arrangement, ActiveLevel = F.Level };
            History = new HistoryService(new FakeAppLogger(), new EditingScope(state));
        }

        public ChartProposalFixture F { get; } = new();
        public HistoryService History { get; }

        public ChartProposalVerdict Propose(params ChartOperationStep[] steps) =>
            F.Host.Propose(F.Project, new ChartProposalRequest(Client, ChartProposalKind.Operations, -1, "", F.Project.GetRevision()) { Operations = steps });

        public string Style()
        {
            static string Of(ChartSynthPlayRules r) => $"{r.HandShapesRing},{r.HoldSingleNoteGaps},{r.SingleNoteGapDivisor},{r.HoldChordGaps},{r.ChordGapDivisor}";
            return $"{Of(F.Project.SynthPlayStyle.Guitar)}|{Of(F.Project.SynthPlayStyle.Bass)}";
        }

        public void HoldApplyUndo(string expected, ChartOperationStep step)
        {
            var before = Style();
            var verdict = Propose(step);
            Assert.True(verdict.IsHeld, string.Join("; ", verdict.Rejections.Select(x => $"{x.Code}: {x.Reason}")));
            Assert.Equal(before, Style());

            Assert.Equal(ChartProposalApplyResult.Applied, F.Host.Apply(verdict.Proposal!.Id, F.Project, History));
            Assert.Single(History.GetUndoSteps());
            Assert.Equal(expected, Style());

            History.Undo();
            Assert.Equal(before, Style());
        }

        public void Refused(string code, string reasonPart, ChartOperationStep step)
        {
            var verdict = Propose(step);
            Assert.False(verdict.IsHeld, "the proposal was held");
            var rejection = verdict.Rejections.Single();
            Assert.Equal(code, rejection.Code);
            Assert.Contains(reasonPart, rejection.Reason, StringComparison.Ordinal);
        }
    }

    private static ChartArrangementTarget Lead => new(0, "Lead");
    private static ChartArrangementTarget Bass => new(1, "Bass");

    [Fact]
    public void A_guitar_arrangement_edits_the_guitar_rules_as_one_undo_step()
    {
        var r = new Rig();
        r.HoldApplyUndo("False,True,4,True,16|True,True,4,True,4",
            new SetSynthPlayStyleStep(Lead, new SynthPlayStyleChange(HandShapesRing: false, ChordGap: 16)));
    }

    [Fact]
    public void A_bass_arrangement_edits_the_bass_rules()
    {
        var r = new Rig();
        r.HoldApplyUndo("True,True,4,True,4|True,False,8,True,4",
            new SetSynthPlayStyleStep(Bass, new SynthPlayStyleChange(HoldSingleNoteGaps: false, SingleNoteGap: 8)));
    }

    [Fact]
    public void Reset_puts_the_rules_back_to_the_defaults()
    {
        var r = new Rig();
        r.F.Project.SynthPlayStyle.Guitar.HoldChordGaps = false;
        r.F.Project.SynthPlayStyle.Guitar.SingleNoteGapDivisor = 32;
        r.HoldApplyUndo("True,True,4,True,4|True,True,4,True,4", new SetSynthPlayStyleStep(Lead, new SynthPlayStyleChange(Reset: true)));
    }

    [Fact]
    public void Refusals_name_their_code()
    {
        var r = new Rig();
        r.Refused(Codes.UnknownArrangement, "no arrangement", new SetSynthPlayStyleStep(new ChartArrangementTarget(5, "Nope"),
            new SynthPlayStyleChange(HandShapesRing: false)));
        r.Refused(Codes.Malformed, "1/n", new SetSynthPlayStyleStep(Lead, new SynthPlayStyleChange(ChordGap: 3)));
        r.Refused(Codes.Malformed, "reset alone", new SetSynthPlayStyleStep(Lead, new SynthPlayStyleChange()));
        r.Refused(Codes.Malformed, "reset alone", new SetSynthPlayStyleStep(Lead, new SynthPlayStyleChange(HandShapesRing: false, Reset: true)));
        r.Refused(Codes.NoChange, "guitar play style", new SetSynthPlayStyleStep(Lead, new SynthPlayStyleChange(HandShapesRing: true)));
        r.Refused(Codes.NoChange, "bass play style", new SetSynthPlayStyleStep(Bass, new SynthPlayStyleChange(Reset: true)));
    }
}
