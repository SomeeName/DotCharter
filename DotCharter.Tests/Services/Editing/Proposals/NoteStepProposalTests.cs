using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Anchors;
using DotCharter.Services.Editing.Proposals;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>
///     #1255: the notes step, the editor's own note edits over MCP. Each edit is held, changes nothing until Apply, applies
///     as one undo step that one undo takes back, and is refused for a fret off the neck, a string the arrangement lacks,
///     a sound landing on another, a sound that is not there and a field its kind does not take.
/// </summary>
public sealed class NoteStepProposalTests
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

        public ChartProposalVerdict Propose(params NoteEdit[] edits) => Propose(null, edits);

        public ChartProposalVerdict Propose(int? level, params NoteEdit[] edits) =>
            F.Host.Propose(F.Project, new ChartProposalRequest(Client, ChartProposalKind.Operations, -1, "", F.Project.GetRevision())
            {
                Operations = [new NotesStep(new ChartArrangementTarget(0, "Lead"), level, edits)]
            });

        /// <summary>Held, nothing written while it waits, applied as ONE undo step; undo restores, redo writes it again.</summary>
        public void HoldApplyUndo(Action<ChartLevel> assertApplied, params NoteEdit[] edits)
        {
            var before = State();
            var proposal = AssertHeld(Propose(edits));
            Assert.Equal(before, State());

            Assert.Equal(ChartProposalApplyResult.Applied, F.Host.Apply(proposal.Id, F.Project, History));
            Assert.Single(History.GetUndoSteps());
            assertApplied(F.Level);
            var applied = State();
            Assert.NotEqual(before, applied);

            History.Undo();
            Assert.Equal(before, State());
            History.Redo();
            Assert.Equal(applied, State());
        }

        /// <summary>The level by value: notes with sustain and techniques, chords with their notes, hand shapes.</summary>
        public string State() => string.Join("|",
            string.Join(";", F.Level.Notes.OrderBy(n => n.Position).ThenBy(n => n.StringIndex).Select(Sound)),
            string.Join(";", F.Level.Chords.OrderBy(c => c.Position).Select(c => $"{c.Position}:{c.TemplateId}:{string.Join(",", c.ChordNotes.Select(Sound))}")),
            string.Join(";", F.Level.HandShapes.OrderBy(h => h.Position).Select(h => $"{h.Position}-{h.EndPosition}:{h.TemplateId}")),
            string.Join(";", F.Level.Anchors.OrderBy(a => a.Position).Select(a => $"{a.Position}:{a.Fret}:{a.Width}")));

        private static string Sound(IGuitarSound n) => $"{(n as GuitarNote)?.Position}:{n.StringIndex}:{n.Fret}:{n.Sustain}:{n.Mute}:{n.Hopo}:{n.Harmonic}:" +
                                                       $"{n.SlideTo}:{n.UnpitchedSlide}:{n.Vibrato}:{string.Join("/", n.BendValues.Select(b => $"{b.Position}@{b.Step}"))}";
    }

    private static FractionalPosition Half(int beat) => At(beat) + new FractionalPosition(0, new Fraction(1, 2));

    [Fact]
    public void Add_PutsANoteWithItsTechniques_AsOneUndoStep()
    {
        var r = new Rig();
        r.HoldApplyUndo(level =>
        {
            var note = Assert.Single(level.Notes, n => n.Position == At(28));
            Assert.Equal((1, 5, MuteType.Palm), (note.StringIndex, note.Fret, note.Mute));
        }, new NoteEdit(NoteEditKind.Add, At(28), String: 1, Fret: 5, Techniques: new NoteTechniques(PalmMute: true)));
    }

    [Fact]
    public void Delete_TakesANoteAChordOrARange_AsOneUndoStep()
    {
        var r = new Rig();
        r.HoldApplyUndo(level =>
        {
            Assert.DoesNotContain(level.Notes, n => n.Position == At(2));
            Assert.DoesNotContain(level.Chords, c => c.Position == At(18));
            Assert.DoesNotContain(level.Notes, n => n.Position >= At(20) && n.Position < At(24));
            Assert.Contains(level.Notes, n => n.Position == At(3));
        }, new NoteEdit(NoteEditKind.Delete, At(2), String: 2), new NoteEdit(NoteEditKind.Delete, At(18)),
            new NoteEdit(NoteEditKind.Delete, At(20), Through: At(24)));
    }

    [Fact]
    public void Delete_OneChordOfTwoOnASpot_ByIndexOrTemplate_KeepsTheOther()
    {
        static (Rig Rig, Chord First) Doubled()
        {
            var rig = new Rig();
            var chord = rig.F.Level.Chords.First(c => c.Position == At(18));
            var copy = new Chord { Position = chord.Position, TemplateId = chord.TemplateId };
            copy.CopyChordNotesFrom(chord);
            rig.F.Level.Chords.Add(copy);
            return (rig, chord);
        }

        var (byIndex, first) = Doubled();
        byIndex.HoldApplyUndo(level => Assert.Same(first, Assert.Single(level.Chords, c => c.Position == At(18))),
            new NoteEdit(NoteEditKind.Delete, At(18), Chord: 1));
        var (byTemplate, chord) = Doubled();
        byTemplate.HoldApplyUndo(level => Assert.Single(level.Chords, c => c.Position == At(18)),
            new NoteEdit(NoteEditKind.Delete, At(18), TemplateId: chord.TemplateId));
        var r = byTemplate;
        AssertRejected(r.Propose(new NoteEdit(NoteEditKind.Delete, At(18), Chord: 2)), Codes.UnknownSound);
        AssertRejected(r.Propose(new NoteEdit(NoteEditKind.Delete, At(18), TemplateId: 999)), Codes.UnknownSound);
        AssertRejected(r.Propose(new NoteEdit(NoteEditKind.Delete, At(18), String: 1, Chord: 0)), Codes.Malformed);
        AssertRejected(r.Propose(new NoteEdit(NoteEditKind.Add, At(18), String: 1, Fret: 1, Chord: 0)), Codes.Malformed);
    }

    [Fact]
    public void Move_TakesANoteToAnotherTimeStringAndFret_AndAChordInTime()
    {
        var r = new Rig();
        r.HoldApplyUndo(level =>
        {
            Assert.DoesNotContain(level.Notes, n => n.Position == At(1));
            var note = Assert.Single(level.Notes, n => n.Position == At(28));
            Assert.Equal((1, 4), (note.StringIndex, note.Fret));
            Assert.DoesNotContain(level.Chords, c => c.Position == At(10));
            Assert.Contains(level.Chords, c => c.Position == At(11));
        }, new NoteEdit(NoteEditKind.Move, At(1), String: 2, NewAt: At(28), NewString: 1, NewFret: 4),
            new NoteEdit(NoteEditKind.Move, At(10), NewAt: At(11)));
    }

    // an anchor sitting on a moved note or chord travels with it, in the same undo step.
    [Fact]
    public void Move_ANoteInTime_CarriesTheAnchorOnIt_InOneUndoStep()
    {
        var r = new Rig();
        r.F.Level.Anchors.Add(new FretAnchor(At(21), 3, 4));
        r.HoldApplyUndo(level =>
        {
            Assert.DoesNotContain(level.Anchors, a => a.Position == At(21));
            Assert.Single(level.Anchors, a => a.Position == Half(21) && a.Fret == 3);
            Assert.Equal(3, level.Anchors.Count);
        }, new NoteEdit(NoteEditKind.Move, At(21), String: 3, NewAt: Half(21)));
    }

    [Fact]
    public void Move_AChordInTime_CarriesTheAnchorOnIt()
    {
        var r = new Rig();
        r.F.Level.Anchors.Add(new FretAnchor(At(8), 3, 4));
        r.HoldApplyUndo(level =>
        {
            Assert.DoesNotContain(level.Anchors, a => a.Position == At(8));
            Assert.Single(level.Anchors, a => a.Position == Half(8) && a.Fret == 3);
        }, new NoteEdit(NoteEditKind.Move, At(8), NewAt: Half(8)));
    }

    [Fact]
    public void Move_ANoteWithNoAnchorOnIt_LeavesTheAnchorsAlone()
    {
        var r = new Rig();
        var anchors = r.F.Level.Anchors.Select(a => $"{a.Position}:{a.Fret}").ToList();
        r.HoldApplyUndo(level => Assert.Equal(anchors, level.Anchors.Select(a => $"{a.Position}:{a.Fret}")),
            new NoteEdit(NoteEditKind.Move, At(1), String: 2, NewAt: Half(1)));
    }

    [Fact]
    public void Move_ANoteWhoseAnchorStillGovernsAnotherSound_LeavesTheAnchor()
    {
        var level = new ChartLevel();
        var moving = new GuitarNote { Position = At(0), StringIndex = 2, Fret = 5 };
        var staying = new GuitarNote { Position = At(0), StringIndex = 3, Fret = 5 };
        level.Notes.Add(moving);
        level.Notes.Add(staying);
        level.Anchors.Add(new FretAnchor(At(0), 5, 4));
        Assert.Empty(AnchorCarry.Under(level.Anchors, level.Notes, level.Chords, [moving], [], _ => Half(0)));
        Assert.Single(AnchorCarry.Under(level.Anchors, level.Notes, level.Chords, [moving, staying], [], _ => Half(0)));
    }

    [Fact]
    public void Set_WritesSustainSlideAndBendOnANote_AndTechniquesOnAChord()
    {
        var r = new Rig();
        r.HoldApplyUndo(level =>
        {
            var note = Assert.Single(level.Notes, n => n.Position == At(6));
            Assert.True(note.Sustain > FractionalPosition.Zero);
            Assert.Equal((8, true, true), (note.SlideTo, note.UnpitchedSlide, note.Vibrato));
            Assert.Equal([0.0, 2.0, 2.0], note.BendValues.Select(b => b.Step));
            Assert.All(level.Chords.Single(c => c.Position == At(16)).ChordNotes, n => Assert.Equal(MuteType.Palm, n.Mute));
        }, new NoteEdit(NoteEditKind.Set, At(6), String: 2, EndAt: Half(6),
                Techniques: new NoteTechniques(Vibrato: true, UnpitchedSlideTo: 8, Bend: BendCurvePreset.Bend)),
            new NoteEdit(NoteEditKind.Set, At(16), Techniques: new NoteTechniques(PalmMute: true)));
    }

    [Fact]
    public void Set_APitchedSlideWithNoFhpShift_IsRefusedAsD123()
    {
        var r = new Rig();
        var before = r.State();
        // Beat 2 is fret 5 under the FHP on 3 (width 4): a slide to 6 moves the hand while the FHP stays.
        var verdict = r.Propose(new NoteEdit(NoteEditKind.Set, At(2), String: 2, EndAt: Half(2), Techniques: new NoteTechniques(SlideTo: 6)));
        Assert.False(verdict.IsHeld, "the proposal was held");
        Assert.Contains(verdict.Rejections, x => x.Code == Codes.Rules && x.Finding == "D123");
        Assert.Equal(before, r.State());
    }

    [Fact]
    public void Set_ClearsASlideWithMinusOne()
    {
        var r = new Rig();
        r.F.Level.Notes.Single(n => n.Position == At(3)).SlideTo = 7;
        r.HoldApplyUndo(level => Assert.Null(level.Notes.Single(n => n.Position == At(3)).SlideTo),
            new NoteEdit(NoteEditKind.Set, At(3), String: 2, Techniques: new NoteTechniques(SlideTo: -1)));
    }

    [Fact]
    public void Copy_PastesTheNotesOfARangeAtAnotherPosition()
    {
        var r = new Rig();
        r.HoldApplyUndo(level =>
        {
            Assert.Equal([5, 6, 5, 6], level.Notes.Where(n => n.Position >= At(28)).OrderBy(n => n.Position).Select(n => n.Fret));
            Assert.Equal(4, level.Notes.Count(n => n.Position < At(4)));
        }, new NoteEdit(NoteEditKind.Copy, At(0), Through: At(4), PasteAt: At(28)));
    }

    [Fact]
    public void ALevelByIndex_IsTheLevelEdited()
    {
        var r = new Rig();
        var proposal = AssertHeld(r.Propose(0, new NoteEdit(NoteEditKind.Delete, At(2), String: 2)));
        Assert.Equal(ChartProposalApplyResult.Applied, r.F.Host.Apply(proposal.Id, r.F.Project, r.History));
        Assert.DoesNotContain(r.F.Level.Notes, n => n.Position == At(2));
    }

    [Fact]
    public void TheStep_IsAnEditorGesture_ForLinkedMeasures()
    {
        var r = new Rig();
        var plan = ChartOperationRegistry.Default.Plan(r.F.Project,
            [new NotesStep(new ChartArrangementTarget(0, "Lead"), null, [new NoteEdit(NoteEditKind.Delete, At(2), String: 2)])], out var refused);
        Assert.Null(refused);
        Assert.Equal(LinkPolicy.Propagate, LinkPolicies.Of(plan!.Action));
    }

    public static TheoryData<NoteEdit, string> Refusals => new()
    {
        { new NoteEdit(NoteEditKind.Add, At(28), String: 1, Fret: 25), Codes.FretRange },
        { new NoteEdit(NoteEditKind.Add, At(28), String: 1, Fret: -1), Codes.FretRange },
        { new NoteEdit(NoteEditKind.Add, At(28), String: 6, Fret: 5), Codes.StringRange },
        { new NoteEdit(NoteEditKind.Add, At(0), String: 2, Fret: 5), Codes.Overlap },
        { new NoteEdit(NoteEditKind.Add, At(8), String: 0, Fret: 5), Codes.Overlap },
        { new NoteEdit(NoteEditKind.Move, At(1), String: 2, NewAt: At(2)), Codes.Overlap },
        { new NoteEdit(NoteEditKind.Move, At(1), String: 2, NewFret: 30), Codes.FretRange },
        { new NoteEdit(NoteEditKind.Move, At(1), String: 2, NewString: 9), Codes.StringRange },
        { new NoteEdit(NoteEditKind.Move, At(16), NewAt: At(18)), Codes.Overlap },
        { new NoteEdit(NoteEditKind.Move, At(16), NewFret: 3), Codes.Malformed },
        { new NoteEdit(NoteEditKind.Delete, At(28)), Codes.UnknownSound },
        { new NoteEdit(NoteEditKind.Delete, At(1), String: 2, Fret: 5), Codes.Malformed },
        { new NoteEdit(NoteEditKind.Set, At(1), String: 2, Techniques: new NoteTechniques(SlideTo: 6)), Codes.FretRange },
        { new NoteEdit(NoteEditKind.Set, At(1), String: 2, Techniques: new NoteTechniques(Bend: BendCurvePreset.Bend)), Codes.Malformed },
        { new NoteEdit(NoteEditKind.Set, At(1), String: 2, EndAt: At(0)), Codes.Malformed },
        { new NoteEdit(NoteEditKind.Copy, At(0), Through: At(4), PasteAt: At(2)), Codes.Overlap },
        { new NoteEdit(NoteEditKind.Copy, At(28), Through: At(30), PasteAt: At(4)), Codes.UnknownSound }
    };

    [Theory]
    [MemberData(nameof(Refusals))]
    public void AnEditThatCannotBe_IsRefused_AndChangesNothing(NoteEdit edit, string code)
    {
        var r = new Rig();
        var before = r.State();
        AssertRejected(r.Propose(edit), code);
        Assert.Equal(before, r.State());
    }

    [Fact]
    public void ALevelTheArrangementLacks_IsRefused()
    {
        var r = new Rig();
        AssertRejected(r.Propose(5, new NoteEdit(NoteEditKind.Delete, At(1), String: 2)), Codes.Malformed);
    }

    [Fact]
    public void TheStep_IsOnTheOperationList()
    {
        var info = Assert.Single(ChartOperationRegistry.Default.Describe(), d => d.Op == NotesStep.Name);
        Assert.Contains(Codes.Overlap, info.Refusals);
    }

    private static ChartProposal AssertHeld(ChartProposalVerdict verdict)
    {
        Assert.True(verdict.IsHeld, string.Join("; ", verdict.Rejections.Select(x => $"{x.Code}: {x.Reason}")));
        return verdict.Proposal!;
    }

    private static void AssertRejected(ChartProposalVerdict verdict, string code)
    {
        Assert.False(verdict.IsHeld, "the proposal was held");
        Assert.Equal(code, verdict.Rejections.Single().Code);
    }
}
