using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Events;
using DotCharter.Services.Editing.Phrases;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Editing.Selection;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>
///     #1289: the phrase and section steps. propagatePhrase is the Phrases panel's Propagate, stampSection is Stamp
///     section with the marker named, renameSection and deleteSection are the Song tab's section rename and delete. Each
///     is held, writes what the editor's own action writes, applies as one undo step that one undo takes back, and is
///     refused with its own code when it cannot run. The Lead's phrase "intro" is made to repeat at beat 20 (a "riff"
///     phrase at beat 8 ends the first one), so the iteration at beat 0 has one other iteration to copy over.
/// </summary>
public sealed class PhraseStepProposalTests
{
    private static ChartArrangementTarget Lead => new(0, "Lead");

    private sealed class Rig
    {
        public Rig()
        {
            CopyEditsStepProposalTests.MakeLeadClean(F);
            CopyEditsStepProposalTests.LiftTheOpeningHand(F);
            F.Arrangement.EventPoints.Add(new EventPoint { Position = At(8), Phrase = "riff" });
            F.Arrangement.EventPoints.Add(new EventPoint { Position = At(20), Phrase = "intro" });
            F.Arrangement.EventPoints.Add(new EventPoint { Position = At(4), Section = "chorus" });
            F.Arrangement.EventPoints.Add(new EventPoint { Position = At(12), Section = "chorus", Phrase = "hook" });
            State = new ProjectState { ActiveProject = F.Project, ActiveArrangement = F.Arrangement, ActiveLevel = F.Level };
            History = new HistoryService(new FakeAppLogger(), new EditingScope(State));
        }

        public ChartProposalFixture F { get; } = new();
        public ProjectState State { get; }
        public HistoryService History { get; }

        /// <summary>The fixture's snapshot plus the notes, which a propagation rewrites.</summary>
        public string Snapshot() => F.Snapshot() + "|" + string.Join(";",
            F.Level.Notes.OrderBy(n => n.Position).ThenBy(n => n.StringIndex).Select(n => $"{n.Position.BeatId}:{n.StringIndex}:{n.Fret}"));

        public ChartProposalVerdict Propose(params ChartOperationStep[] steps) =>
            F.Host.Propose(F.Project, new ChartProposalRequest(Client, ChartProposalKind.Operations, -1, "", F.Project.GetRevision()) { Operations = steps });

        /// <summary>Held, nothing written while it waits, applied as ONE undo step; undo restores, redo writes it again. Returns the applied snapshot.</summary>
        public string HoldApplyUndo(params ChartOperationStep[] steps)
        {
            var before = Snapshot();
            var verdict = Propose(steps);
            Assert.True(verdict.IsHeld, string.Join("; ", verdict.Rejections.Select(x => $"{x.Code}: {x.Reason}")));
            Assert.Equal(before, Snapshot());

            Assert.Equal(ChartProposalApplyResult.Applied, F.Host.Apply(verdict.Proposal!.Id, F.Project, History));
            Assert.Single(History.GetUndoSteps());
            var applied = Snapshot();
            Assert.NotEqual(before, applied);

            History.Undo();
            Assert.Equal(before, Snapshot());
            History.Redo();
            Assert.Equal(applied, Snapshot());
            return applied;
        }

        public string Refusal(params ChartOperationStep[] steps)
        {
            var verdict = Propose(steps);
            Assert.False(verdict.IsHeld);
            return verdict.Rejections[0].Code;
        }
    }

    [Fact]
    public void PropagatePhrase_WritesWhatTheEditorsPropagateWrites_AsOneUndoStep()
    {
        var editor = new Rig();
        var propagation = new PhraseIterationPropagationService(editor.History, new EditingScope(editor.State), new FakeAppLogger());
        var source = PhraseMarkers.Iterations(editor.F.Arrangement).Iterations.Single(i => i.Position == At(0));
        Assert.Equal(1, propagation.PropagateToAllIterations(source));

        var r = new Rig();
        var applied = r.HoldApplyUndo(new PropagatePhraseStep(Lead, null, At(0)));

        Assert.Equal(editor.Snapshot(), applied);
        // The notes and chords from beat 20 on gave way to the notes of beats 0 to 7, and the anchor came along.
        Assert.DoesNotContain(r.F.Level.Chords, c => c.Position >= At(20));
        Assert.Equal(8, r.F.Level.Notes.Count(n => n.Position >= At(20)));
        Assert.Contains(r.F.Level.Anchors, a => a.Position == At(20));
    }

    [Fact]
    public void PropagatePhrase_IsRefused_WithoutAnIterationThere_OrAnotherIteration()
    {
        var r = new Rig();

        Assert.Equal(Codes.UnknownMarker, r.Refusal(new PropagatePhraseStep(Lead, null, At(2))));
        Assert.Equal(Codes.NoChange, r.Refusal(new PropagatePhraseStep(Lead, null, At(16))));
        Assert.Equal(Codes.Malformed, r.Refusal(new PropagatePhraseStep(Lead, 5, At(0))));
        Assert.Equal(Codes.UnknownArrangement, r.Refusal(new PropagatePhraseStep(new ChartArrangementTarget(0, "Bass"), null, At(0))));
    }

    [Fact]
    public void StampSection_WritesWhatStampSectionWrites_OverAMarker()
    {
        var editor = new Rig();
        var events = new EventEditingService(editor.State, new SelectionService(), editor.History, new EditingScope(editor.State), new FakeAppLogger());
        events.RememberLastMarker("verse", "verse");
        Assert.True(events.StampLastMarker(At(16)));

        var r = new Rig();
        r.HoldApplyUndo(new StampSectionStep(Lead, At(16), "verse", "verse"));

        Assert.Equal(editor.Snapshot(), r.Snapshot());
    }

    [Fact]
    public void StampSection_IsRefused_OffTheGrid_WithABadName_OrWhenTheMarkerIsAlreadyThat()
    {
        var r = new Rig();

        Assert.Equal(Codes.OffGrid, r.Refusal(new StampSectionStep(Lead, new FractionalPosition(20, new Fraction(1, 2)), "verse", null)));
        Assert.Equal(Codes.SectionName, r.Refusal(new StampSectionStep(Lead, At(20), "not a section", null)));
        Assert.Equal(Codes.PhraseName, r.Refusal(new StampSectionStep(Lead, At(20), "verse", "badé!")));
        Assert.Equal(Codes.NoChange, r.Refusal(new StampSectionStep(Lead, At(4), "chorus", null)));
        Assert.Equal(Codes.UnknownArrangement, r.Refusal(new StampSectionStep(new ChartArrangementTarget(3, "Lead"), At(20), "verse", null)));
    }

    [Fact]
    public void RenameSection_RenamesEveryMarkerOfIt_AsTheSongTabDoes()
    {
        var editor = new Rig();
        Assert.True(editor.History.Do(SectionMarkerEdits.Rename(editor.F.Project, "chorus", "bridge")!));

        var r = new Rig();
        var applied = r.HoldApplyUndo(new RenameSectionStep("chorus", "bridge"));

        Assert.Equal(editor.Snapshot(), applied);
        Assert.Equal(2, r.F.Arrangement.EventPoints.Count(e => e.Section == "bridge"));
    }

    [Fact]
    public void DeleteSection_RemovesItAndKeepsAPhraseOnTheSameMarker()
    {
        var r = new Rig();

        r.HoldApplyUndo(new DeleteSectionStep("chorus"));

        Assert.DoesNotContain(r.F.Arrangement.EventPoints, e => e.Section == "chorus");
        Assert.DoesNotContain(r.F.Arrangement.EventPoints, e => e.Position == At(4));
        Assert.Contains(r.F.Arrangement.EventPoints, e => e.Position == At(12) && e.Phrase == "hook" && e.Section == "");
    }

    [Fact]
    public void SectionSteps_AreRefused_ForAnUnknownSection_OrABadName()
    {
        var r = new Rig();

        Assert.Equal(Codes.UnknownMarker, r.Refusal(new RenameSectionStep("outro", "bridge")));
        Assert.Equal(Codes.SectionName, r.Refusal(new RenameSectionStep("chorus", "not a section")));
        Assert.Equal(Codes.NoChange, r.Refusal(new RenameSectionStep("chorus", "chorus")));
        Assert.Equal(Codes.UnknownMarker, r.Refusal(new DeleteSectionStep("outro")));
    }
}
