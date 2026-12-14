using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Proposals;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>
///     #1257: the Event dialog's markers as chart steps: add, edit, move and remove event codes. Each is held, changes
///     nothing until Apply, applies as one undo step that one undo takes back, and is refused with a reason for an unknown
///     code, a position off the song, a missing marker or a taken beat.
/// </summary>
public sealed class EventStepProposalTests
{
    private sealed class Rig
    {
        public Rig()
        {
            CopyEditsStepProposalTests.MakeLeadClean(F);
            var state = new ProjectState { ActiveProject = F.Project, ActiveArrangement = F.Arrangement, ActiveLevel = F.Level };
            History = new HistoryService(new FakeAppLogger(), new EditingScope(state));
        }

        public ChartProposalFixture F { get; } = new();
        public HistoryService History { get; }
        public static ChartArrangementTarget Lead => new(0, "Lead");

        public ChartProposalVerdict Propose(params ChartOperationStep[] steps) =>
            F.Host.Propose(F.Project, new ChartProposalRequest(Client, ChartProposalKind.Operations, -1, "", F.Project.GetRevision()) { Operations = steps });

        /// <summary>The markers by value: position, section, phrase, status and codes.</summary>
        public string State() => string.Join(";", F.Arrangement.EventPoints.OrderBy(e => e.Position)
            .Select(e => $"{e.Position.BeatId}:{e.Section}:{e.Phrase}:{e.Status}:{e.Events}"));

        /// <summary>Held and nothing written while it waits; applied as ONE undo step; undo restores, redo writes it again.</summary>
        public void HoldApplyUndo(string expected, params ChartOperationStep[] steps)
        {
            var before = State();
            var proposal = AssertHeld(Propose(steps));
            Assert.Equal(before, State());

            Assert.Equal(ChartProposalApplyResult.Applied, F.Host.Apply(proposal.Id, F.Project, History));
            Assert.Single(History.GetUndoSteps());
            Assert.Equal(expected, State());

            History.Undo();
            Assert.Equal(before, State());
            History.Redo();
            Assert.Equal(expected, State());
            // Leave the chart as it was, with no history, for the next check.
            History.Undo();
            History.Clear();
        }
    }

    [Fact]
    public void AddEvent_MakesTheMarkerAndAddsToAnExistingOne_AsOneUndoStep()
    {
        var r = new Rig();

        r.HoldApplyUndo("0::intro:None:;16::verse:None:;20:::None:B0,E3", new AddEventStep(Rig.Lead, At(20), ["E3", "B0"]));
        r.HoldApplyUndo("0::intro:None:;16::verse:None:E13", new AddEventStep(Rig.Lead, At(16), ["E13"]));
    }

    [Fact]
    public void AddEvent_IsRefusedForAnUnknownCode_AnOffSongBeat_AnOffGridPosition_NoCodes_AndCodesAlreadyThere()
    {
        var r = new Rig();
        var before = r.State();

        AssertRejected(r.Propose(new AddEventStep(Rig.Lead, At(4), ["X9"])), Codes.UnknownEvent, "\"X9\"");
        AssertRejected(r.Propose(new AddEventStep(Rig.Lead, At(4), ["b0"])), Codes.UnknownEvent, "\"b0\"");
        AssertRejected(r.Propose(new AddEventStep(Rig.Lead, At(99), ["B0"])), Codes.OffGrid, "beat map");
        AssertRejected(r.Propose(new AddEventStep(Rig.Lead, At(-1), ["B0"])), Codes.OffGrid, "beat map");
        AssertRejected(r.Propose(new AddEventStep(Rig.Lead, new FractionalPosition(4, new Fraction(1, 2)), ["B0"])), Codes.OffGrid, "beat map");
        AssertRejected(r.Propose(new AddEventStep(Rig.Lead, At(4), [])), Codes.NoChange, "no event code");
        AssertRejected(r.Propose(new AddEventStep(new ChartArrangementTarget(0, "Rhythm"), At(4), ["B0"])), Codes.UnknownArrangement, "no arrangement");
        Assert.Equal(before, r.State());

        r.F.Arrangement.EventPoints.Add(new EventPoint { Position = At(8), Events = "B0" });
        AssertRejected(r.Propose(new AddEventStep(Rig.Lead, At(8), ["B0"])), Codes.NoChange, "already");
    }

    [Fact]
    public void EditEvent_SetsExactlyTheCodes_KeepsSectionPhraseAndForeignCodes_AndNeedsAMarker()
    {
        var r = new Rig();
        r.F.Arrangement.EventPoints.First(e => e.Position == At(16)).Events = "B0,zz";

        r.HoldApplyUndo("0::intro:None:;16::verse:None:e2,zz", new EditEventStep(Rig.Lead, At(16), ["e2"]));

        AssertRejected(r.Propose(new EditEventStep(Rig.Lead, At(12), ["B0"])), Codes.UnknownMarker, "no marker");
        AssertRejected(r.Propose(new EditEventStep(Rig.Lead, At(16), ["nope"])), Codes.UnknownEvent, "\"nope\"");
        AssertRejected(r.Propose(new EditEventStep(Rig.Lead, At(16), ["B0"])), Codes.NoChange, "already");
    }

    [Fact]
    public void MoveEvent_MovesTheMarkerWithItsContent_AndIsRefusedOffSongOnATakenBeatOrASectionOffABarLine()
    {
        var r = new Rig();
        r.F.Arrangement.EventPoints.Add(new EventPoint { Position = At(8), Events = "E3" });
        r.F.Arrangement.EventPoints.Add(new EventPoint { Position = At(12), Section = "verse", Events = "B0" });

        r.HoldApplyUndo("0::intro:None:;9:::None:E3;12:verse::None:B0;16::verse:None:", new MoveEventStep(Rig.Lead, At(8), At(9)));

        AssertRejected(r.Propose(new MoveEventStep(Rig.Lead, At(8), At(99))), Codes.OffGrid, "beat map");
        AssertRejected(r.Propose(new MoveEventStep(Rig.Lead, At(8), At(16))), Codes.Conflict, "already a marker");
        AssertRejected(r.Propose(new MoveEventStep(Rig.Lead, At(20), At(21))), Codes.UnknownMarker, "no marker");
        AssertRejected(r.Propose(new MoveEventStep(Rig.Lead, At(8), At(8))), Codes.NoChange, "already there");
        AssertRejected(r.Propose(new MoveEventStep(Rig.Lead, At(12), At(13))), Codes.OffGrid, "bar line");
    }

    [Fact]
    public void RemoveEvent_TakesNamedCodesOrAll_AndDropsAMarkerLeftEmpty()
    {
        var r = new Rig();
        r.F.Arrangement.EventPoints.Add(new EventPoint { Position = At(8), Events = "B0,B1" });
        r.F.Arrangement.EventPoints.Add(new EventPoint { Position = At(12), Events = "E3" });

        r.HoldApplyUndo("0::intro:None:;8:::None:B1;12:::None:E3;16::verse:None:", new RemoveEventStep(Rig.Lead, At(8), ["B0"]));
        r.HoldApplyUndo("0::intro:None:;8:::None:B0,B1;16::verse:None:", new RemoveEventStep(Rig.Lead, At(12), null));
        r.HoldApplyUndo("0::intro:None:;12:::None:E3;16::verse:None:", new RemoveEventStep(Rig.Lead, At(8), null));

        AssertRejected(r.Propose(new RemoveEventStep(Rig.Lead, At(4), null)), Codes.UnknownMarker, "no marker");
        AssertRejected(r.Propose(new RemoveEventStep(Rig.Lead, At(8), ["X9"])), Codes.UnknownEvent, "\"X9\"");
        AssertRejected(r.Propose(new RemoveEventStep(Rig.Lead, At(16), null)), Codes.NoChange, "already");
        AssertRejected(r.Propose(new RemoveEventStep(Rig.Lead, At(16), ["B0"])), Codes.NoChange, "already");
    }

    [Fact]
    public void EventSteps_AreOnTheRegistry_WithADescriptionAndRefusals()
    {
        var described = ChartOperationRegistry.Default.Describe().Where(i => i.Op.EndsWith("-event", StringComparison.Ordinal)).ToList();

        Assert.Equal(["add-event", "edit-event", "move-event", "remove-event"], described.Select(i => i.Op));
        Assert.All(described, i =>
        {
            Assert.NotEqual("(not described)", i.Description);
            Assert.NotEmpty(i.Refusals);
        });
    }

    private static ChartProposal AssertHeld(ChartProposalVerdict verdict)
    {
        Assert.True(verdict.IsHeld, string.Join("; ", verdict.Rejections.Select(x => $"{x.Code}: {x.Reason}")));
        return verdict.Proposal!;
    }

    private static void AssertRejected(ChartProposalVerdict verdict, string code, string reasonPart)
    {
        Assert.False(verdict.IsHeld, "the proposal was held");
        var rejection = verdict.Rejections.Single();
        Assert.Equal(code, rejection.Code);
        Assert.Contains(reasonPart, rejection.Reason, StringComparison.Ordinal);
    }
}
