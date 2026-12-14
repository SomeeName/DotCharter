using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Parsing.GuitarPro;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>
///     #1287: the editor's selection keys as steps over a range: fret and string shifts, pick slide, bass picking and pass
///     other notes, millisecond nudges, Duplicate and Paste special, Apply hand-shape template to chords, Accept suggested
///     hand shapes, a chord name on the narrow "Apply to" rungs, and a free bend curve on the notes step. Each is held,
///     applies as one undo step that one undo takes back, and is refused with its own code when it cannot run.
/// </summary>
public sealed class NoteRangeStepProposalTests
{
    private static ChartArrangementTarget Lead => new(0, "Lead");

    private static ChordStepSpan Beats(int from, int to) => new(Lead, null, At(from), At(to));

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
        public ChartLevel Level => F.Level;

        public ChartProposalVerdict Propose(params ChartOperationStep[] steps) =>
            F.Host.Propose(F.Project, new ChartProposalRequest(Client, ChartProposalKind.Operations, -1, "", F.Project.GetRevision()) { Operations = steps });

        public string Snapshot() => string.Join("|", F.Snapshot(),
            string.Join(";", Level.Notes.OrderBy(n => n.Position).ThenBy(n => n.StringIndex).Select(n =>
                $"{n.Position}:{n.StringIndex}:{n.Fret}:{n.Sustain}:{n.BassPicking}:{n.SlideTo}:{n.PickDirection}:{n.LeftHandFinger}:{n.PassOtherNotes}:{n.Vibrato}/{n.VibratoStrength}:{n.SlideIn}:{string.Join(",", n.BendValues.Select(b => $"{b.Position}={b.Step}"))}")),
            string.Join(";", Level.Chords.OrderBy(c => c.Position).Select(c => $"{c.Position}:{c.TemplateId}:{c.PassOtherNotes}:{c.Ignore}:{c.Strum}")),
            string.Join(";", Level.HandShapes.OrderBy(h => h.Position).Select(h => $"{h.Position}-{h.EndPosition}:{h.TemplateId}")));

        /// <summary>Held, nothing written while it waits, applied as ONE undo step; undo restores, redo writes it again.</summary>
        public void HoldApplyUndo(Action assertApplied, ChartOperationStep step)
        {
            var before = Snapshot();
            var verdict = Propose(step);
            Assert.True(verdict.IsHeld, string.Join("; ", verdict.Rejections.Select(x => $"{x.Code}: {x.Reason}")));
            Assert.Equal(before, Snapshot());

            Assert.Equal(ChartProposalApplyResult.Applied, F.Host.Apply(verdict.Proposal!.Id, F.Project, History));
            Assert.Single(History.GetUndoSteps());
            assertApplied();
            var applied = Snapshot();
            Assert.NotEqual(before, applied);

            History.Undo();
            Assert.Equal(before, Snapshot());
            History.Redo();
            Assert.Equal(applied, Snapshot());
        }
    }

    private static void AssertRejected(ChartProposalVerdict verdict, string code, string reasonPart)
    {
        Assert.False(verdict.IsHeld, "the proposal was held");
        var rejection = verdict.Rejections.Single();
        Assert.Equal(code, rejection.Code);
        Assert.Contains(reasonPart, rejection.Reason, StringComparison.Ordinal);
    }

    private static GuitarNote NoteAt(Rig r, int beat) => r.Level.Notes.Single(n => n.Position == At(beat));

    [Fact]
    public void ShiftNotes_FretDown_MovesOnlyTheNotesOfTheRange()
    {
        var r = new Rig();
        r.HoldApplyUndo(() =>
        {
            Assert.Equal([4, 5], [NoteAt(r, 0).Fret, NoteAt(r, 1).Fret]);
            Assert.Equal(5, NoteAt(r, 2).Fret);
        }, new ShiftNotesStep(Beats(0, 2), NoteShift.FretDown));

        AssertRejected(r.Propose(new ShiftNotesStep(Beats(28, 32), NoteShift.FretUp)), Codes.NoChange, "no note or chord");
    }

    [Fact]
    public void ShiftNotes_StringUpSamePitch_RefretsForTheNextString()
    {
        var r = new Rig();
        // D string fret 5 is G: on the G string that is the open string.
        r.HoldApplyUndo(() =>
        {
            var note = NoteAt(r, 0);
            Assert.Equal((3, 0), (note.StringIndex, note.Fret));
        }, new ShiftNotesStep(Beats(0, 1), NoteShift.StringUpSamePitch));
    }

    [Fact]
    public void NoteTechnique_PickingAndPassOtherNotes_FlipWhatTheKeysFlip()
    {
        var r = new Rig();
        r.HoldApplyUndo(() =>
        {
            Assert.NotEqual(BassPickingType.None, NoteAt(r, 0).BassPicking);
            Assert.Equal(BassPickingType.None, NoteAt(r, 2).BassPicking);
        }, new NoteTechniqueStep(Beats(0, 2), NoteRangeTechnique.Picking));

        var p = new Rig();
        p.HoldApplyUndo(() => Assert.True(p.F.ChordAt(8).PassOtherNotes), new NoteTechniqueStep(Beats(8, 9), NoteRangeTechnique.PassOtherNotes));
    }

    [Fact]
    public void NoteTechnique_PickSlide_MakesTheNotesPickScrapes()
    {
        var r = new Rig();
        r.HoldApplyUndo(() =>
        {
            Assert.True(GpPickScrape.IsScrape(NoteAt(r, 20)));
            Assert.False(GpPickScrape.IsScrape(NoteAt(r, 22)));
        }, new NoteTechniqueStep(Beats(20, 22), NoteRangeTechnique.PickSlide));
    }

    [Fact]
    public void NudgeNotes_MovesTheRangeByMilliseconds_AndRefusesACollisionOrTheStart()
    {
        var r = new Rig();
        // The first note on the G string sits 10 ms early (1/50 of a 500 ms beat): the nudge puts it back on the beat.
        var early = r.Level.Notes.Single(n => n.Position == At(20));
        early.Position = new FractionalPosition(19, new Fraction(49, 50));
        r.HoldApplyUndo(() => Assert.Equal(At(20), early.Position), new NudgeNotesStep(Beats(19, 20), 10));

        AssertRejected(r.Propose(new NudgeNotesStep(Beats(0, 1), -10)), Codes.BeforeZero, "first beat");
        AssertRejected(r.Propose(new NudgeNotesStep(Beats(1, 2), -500)), Codes.Overlap, "another sound");
        AssertRejected(r.Propose(new NudgeNotesStep(Beats(1, 2), 0)), Codes.Malformed, "ms is 1 to");
    }

    [Fact]
    public void PasteRange_DuplicatesTheRangeAtAnotherPlace_AndPasteSpecialOverwrites()
    {
        var r = new Rig();
        r.HoldApplyUndo(() =>
        {
            Assert.Equal([5, 6], [NoteAt(r, 28).Fret, NoteAt(r, 29).Fret]);
            Assert.Equal(5, NoteAt(r, 0).Fret);
        }, new PasteRangeStep(Beats(0, 2), At(28), null));

        var s = new Rig();
        s.HoldApplyUndo(() =>
        {
            var pasted = s.Level.Notes.Single(n => n.Position == At(4));
            Assert.Equal((3, 3), (pasted.StringIndex, pasted.Fret));
            Assert.Equal(3, s.Level.Notes.Single(n => n.Position == At(5)).StringIndex);
        }, new PasteRangeStep(Beats(20, 22), At(4), PasteSpecialMode.OverwriteAll));

        AssertRejected(r.Propose(new PasteRangeStep(Beats(30, 32), At(0), null)), Codes.NoChange, "no note or chord to paste");
    }

    [Fact]
    public void ApplyHandShapeTemplate_PointsTheChordsAtTheBarsTemplate()
    {
        var r = new Rig();
        var off = r.F.ChordAt(10);
        off.TemplateId = PowerG;
        off.ChordNotes.Clear();
        foreach (var (s, fret) in r.F.TemplateById(PowerG).Frets) off.ChordNotes.Add(new ChordNote { StringIndex = s, Fret = fret });

        r.HoldApplyUndo(() => Assert.Equal(PowerC, r.F.ChordAt(10).TemplateId), new ApplyHandShapeTemplateStep(Beats(8, 13)));
        AssertRejected(r.Propose(new ApplyHandShapeTemplateStep(Beats(0, 8))), Codes.NoChange, "no chord off the template");
    }

    [Fact]
    public void AcceptSuggestedHandShapes_BarsTheSuggestions_NotAsArpeggios()
    {
        var r = new Rig();
        r.F.Level.Notes.Clear();
        foreach (var (beat, s, fret) in new[] { (0, 0, 3), (1, 1, 5), (2, 2, 5), (3, 1, 5) })
            r.F.Level.Notes.Add(new GuitarNote { Position = At(beat), StringIndex = s, Fret = fret });

        r.HoldApplyUndo(() =>
        {
            var bar = Assert.Single(r.Level.HandShapes, h => h.Position < At(8));
            Assert.False(r.F.TemplateById(bar.TemplateId).IsArpeggio);
        }, new AcceptSuggestedHandShapesStep(Beats(0, 8)));

        AssertRejected(r.Propose(new AcceptSuggestedHandShapesStep(Beats(28, 32))), Codes.NoChange, "no suggested hand shape");
    }

    [Fact]
    public void NameChords_NamesOnlyTheChordAtThePosition_OnAShapeOfItsOwn()
    {
        var r = new Rig();
        r.HoldApplyUndo(() =>
        {
            var named = r.F.TemplateById(r.F.ChordAt(18).TemplateId);
            Assert.Equal("C5 (x)", named.Name);
            Assert.NotEqual(PowerC, named.Id);
            Assert.Equal(PowerC, r.F.ChordAt(16).TemplateId);
            Assert.Equal("C5", r.F.TemplateById(PowerC).Name);
        }, new NameChordsStep(new ChordStepSpan(Lead, null, At(18), At(18)), "C5 (x)"));

        AssertRejected(r.Propose(new NameChordsStep(Beats(8, 13), "C5")), Codes.NoChange, "already named");
        AssertRejected(r.Propose(new NameChordsStep(Beats(8, 13), new string('x', 40))), Codes.NameInvalid, "usable chord name");
    }

    [Fact]
    public void NotesSet_BendPoints_LayAFreeCurveOverTheSustain()
    {
        var r = new Rig();
        var points = new[] { new NoteBendPoint(0, 0), new NoteBendPoint(6, 1.5), new NoteBendPoint(12, 1.5) };
        r.HoldApplyUndo(() =>
        {
            var bends = NoteAt(r, 20).BendValues;
            Assert.Equal([0, 1.5, 1.5], bends.Select(b => b.Step));
            // Laid over the sustain as written; the spacing pass then shortens the sustain, and the last point with it.
            Assert.Equal([At(20), At(20) + new FractionalPosition(0, new Fraction(1, 2))], bends.Take(2).Select(b => b.Position));
            Assert.Equal(NoteAt(r, 20).EndPosition, bends[^1].Position);
        }, new NotesStep(Lead, null, [new NoteEdit(NoteEditKind.Set, At(20), 3, EndAt: At(21), Techniques: new NoteTechniques(BendPoints: points))]));

        static NoteEdit Bad(params NoteBendPoint[] p) => new(NoteEditKind.Set, At(20), 3, EndAt: At(21), Techniques: new NoteTechniques(BendPoints: p));
        Assert.Equal(Codes.Malformed, r.Propose(new NotesStep(Lead, null, [Bad(new(6, 1), new(3, 1))])).Rejections.Single().Code);
        Assert.Equal(Codes.Malformed, r.Propose(new NotesStep(Lead, null, [Bad(new(0, 0), new(12, 7))])).Rejections.Single().Code);
    }

    /// <summary>#1423: a notes step sets the slide-in mark, as the Inspector's Slide-in row does.</summary>
    [Fact]
    public void NotesSet_SetsTheSlideInMark()
    {
        var r = new Rig();
        r.HoldApplyUndo(() => Assert.Equal(SlideInDirection.FromBelow, NoteAt(r, 20).SlideIn), new NotesStep(Lead, null, [
            new NoteEdit(NoteEditKind.Set, At(20), 3, Techniques: new NoteTechniques(SlideIn: SlideInDirection.FromBelow))
        ]));
    }

    [Fact]
    public void NotesSet_ReachesTheInspectorsPickDirectionFingerPassOtherNotesAndStrum()
    {
        var r = new Rig();
        var note = new NoteTechniques(PickDirection: PickDirectionType.Down, Finger: 0, PassOtherNotes: true);
        r.HoldApplyUndo(() =>
        {
            var n = NoteAt(r, 20);
            Assert.Equal((PickDirectionType.Down, 0, true), (n.PickDirection, n.LeftHandFinger, n.PassOtherNotes));
            Assert.Equal(PickDirectionType.Up, r.F.ChordAt(8).Strum);
        }, new NotesStep(Lead, null, [
            new NoteEdit(NoteEditKind.Set, At(20), 3, Techniques: note),
            new NoteEdit(NoteEditKind.Set, At(8), Techniques: new NoteTechniques(Strum: PickDirectionType.Up))
        ]));

        Assert.Equal(Codes.Malformed, r.Propose(new NotesStep(Lead, null,
            [new NoteEdit(NoteEditKind.Set, At(8), Techniques: new NoteTechniques(Finger: 1))])).Rejections.Single().Code);
        Assert.Equal(Codes.FingerInvalid, r.Propose(new NotesStep(Lead, null,
            [new NoteEdit(NoteEditKind.Set, At(21), 3, Techniques: new NoteTechniques(Finger: 5))])).Rejections.Single().Code);
    }

    [Fact]
    public void NotesSet_WritesTheVibratoDepthOnlyUnderAVibrato()
    {
        // A vibrato needs a sustain (rule I40), so the note gets one.
        var r = new Rig();
        r.HoldApplyUndo(() => Assert.Equal((true, 80), (NoteAt(r, 20).Vibrato, NoteAt(r, 20).VibratoStrength)),
            new NotesStep(Lead, null, [new NoteEdit(NoteEditKind.Set, At(20), 3, EndAt: At(21), Techniques: new NoteTechniques(Vibrato: true, VibratoStrength: 80))]));

        // Off goes through the editor's own write, so the depth goes with it.
        r = new Rig();
        (NoteAt(r, 20).Vibrato, NoteAt(r, 20).VibratoStrength) = (true, 80);
        r.HoldApplyUndo(() => Assert.Equal((false, 0), (NoteAt(r, 20).Vibrato, NoteAt(r, 20).VibratoStrength)),
            new NotesStep(Lead, null, [new NoteEdit(NoteEditKind.Set, At(20), 3, Techniques: new NoteTechniques(Vibrato: false))]));

        Assert.Equal(Codes.Malformed, r.Propose(new NotesStep(Lead, null,
            [new NoteEdit(NoteEditKind.Set, At(20), 3, Techniques: new NoteTechniques(VibratoStrength: 80))])).Rejections.Single().Code);
        Assert.Equal(Codes.Malformed, r.Propose(new NotesStep(Lead, null,
            [new NoteEdit(NoteEditKind.Set, At(20), 3, Techniques: new NoteTechniques(Vibrato: true, VibratoStrength: -1))])).Rejections.Single().Code);
    }
}
