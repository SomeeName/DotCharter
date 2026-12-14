using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Proposals;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>
///     #1287: the editor's range tools as steps. refret is Tools ▸ Refret, doubleTime and halfTime are the editor's
///     Double time and Half time, handShapesFromLetRing is Tools ▸ Hand shapes from let ring, each over a range instead
///     of a selection. Each is held, applies as one undo step that one undo takes back, and is refused with its own code
///     when it cannot run.
/// </summary>
public sealed class EditorToolStepProposalTests
{
    // Standard tuning, low E first: the MIDI pitch of each open string.
    private static readonly int[] OpenPitch = [40, 45, 50, 55, 59, 64];

    private static ChartArrangementTarget Lead => new(0, "Lead");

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

        public ChartLevel Level => F.Project.Arrangements[0].Levels[0];

        public ChartProposalVerdict Propose(params ChartOperationStep[] steps) =>
            F.Host.Propose(F.Project, new ChartProposalRequest(Client, ChartProposalKind.Operations, -1, "", F.Project.GetRevision()) { Operations = steps });

        /// <summary>Notes, beats and everything the fixture's own snapshot holds, by value.</summary>
        public string Snapshot() => string.Join("|", F.Snapshot(),
            string.Join(";", Level.Notes.OrderBy(n => n.Position).Select(n => $"{n.Position}:{n.StringIndex}:{n.Fret}:{n.Sustain}")),
            string.Join(";", Level.HandShapes.Select(h => $"{h.Position}-{h.EndPosition}:{h.TemplateId}")),
            string.Join(";", F.Project.Beats.Select(b => $"{b.Time:0.###}:{b.IsMeasure}")));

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

    private static ChordStepSpan Beats(int from, int to) => new(Lead, null, At(from), At(to));

    /// <summary>Notes on beats 28 to 31 on the D string at frets 5 and 7, the one on beat 30 written as the A string's fret 10.</summary>
    internal static void AddClosingRun(ChartProposalFixture f)
    {
        for (var beat = 28; beat < 32; beat++)
        {
            f.Level.Notes.Add(beat == 30 ? new GuitarNote { Position = At(beat), StringIndex = 1, Fret = 10 }
                : new GuitarNote { Position = At(beat), StringIndex = 2, Fret = beat % 2 == 0 ? 5 : 7 });
        }
    }

    private static int Pitch(GuitarNote note) => OpenPitch[note.StringIndex] + note.Fret;

    [Fact]
    public void Refret_MovesAStrayNoteToTheSamePitchNearTheHand_AndLeavesTheRestOfTheChart()
    {
        var r = new Rig();
        // A closing run on the D string (frets 5 and 7) after the last chord, with G3 written on the A string at fret 10.
        AddClosingRun(r.F);
        var outside = r.F.Level.Notes.Where(n => n.Position < At(28)).Select(n => $"{n.StringIndex}:{n.Fret}").ToList();

        r.HoldApplyUndo(() =>
        {
            var moved = r.Level.Notes.Single(n => n.Position == At(30));
            Assert.Equal(55, Pitch(moved));
            Assert.True(moved.Fret < 10, $"the note stayed high: string {moved.StringIndex} fret {moved.Fret}");
            Assert.Equal(outside, r.Level.Notes.Where(n => n.Position < At(28)).Select(n => $"{n.StringIndex}:{n.Fret}"));
        }, new RefretStep(Beats(28, 32)));
    }

    [Fact]
    public void Refret_IsRefusedWhenNothingMoves_OrTheRangeIsEmptyOrBackwards()
    {
        var r = new Rig();
        var before = r.Snapshot();

        AssertRejected(r.Propose(new RefretStep(Beats(28, 32))), Codes.NoChange, "no note or chord");
        AssertRejected(r.Propose(new RefretStep(Beats(8, 4))), Codes.Malformed, "ends before it starts");
        AssertRejected(r.Propose(new RefretStep(new ChordStepSpan(new ChartArrangementTarget(5, "Bass"), null, At(0), At(8)))),
            Codes.UnknownArrangement, "no arrangement");
        AssertRejected(r.Propose(new RefretStep(Beats(20, 24))), Codes.NoChange, "nothing the refret would move");
        Assert.Equal(before, r.Snapshot());
    }

    [Fact]
    public void DoubleTime_SplitsTheBeatsOfTheMeasure_AndNotesKeepTheirTime()
    {
        var r = new Rig();
        var count = r.F.Project.Beats.Count;
        var times = r.Level.Notes.ToDictionary(n => n, n => n.Position.GetPositionMs(r.F.Project.Beats));

        // Beat 5 widens to its measure, beats 4 to 8.
        r.HoldApplyUndo(() =>
        {
            Assert.Equal(count + 4, r.F.Project.Beats.Count);
            Assert.All(times, t => Assert.Equal(t.Value, t.Key.Position.GetPositionMs(r.F.Project.Beats), 3));
        }, new DoubleTimeStep(At(5), At(6)));
    }

    [Fact]
    public void HalfTime_MergesTheBeatsOfTheMeasure_AndIsRefusedOnALockedBeatMap()
    {
        var r = new Rig();
        var count = r.F.Project.Beats.Count;

        r.HoldApplyUndo(() => Assert.Equal(count - 2, r.F.Project.Beats.Count), new HalfTimeStep(At(28), At(32)));

        var locked = new Rig();
        locked.F.Project.IsBeatMapLocked = true;
        AssertRejected(locked.Propose(new HalfTimeStep(At(28), At(32))), Codes.BeatMapLocked, "locked");
        AssertRejected(locked.Propose(new DoubleTimeStep(At(8), At(4))), Codes.Malformed, "ends before it starts");
    }

    [Fact]
    public void HandShapesFromLetRing_PutsAHandShapeOverTheRingingNotes()
    {
        var r = new Rig();
        // Two notes that ring together over beats 4 to 6.
        var low = r.F.Level.Notes.Single(n => n.Position == At(4));
        low.Sustain = new FractionalPosition(2);
        var high = r.F.Level.Notes.Single(n => n.Position == At(5));
        // Fret 6, inside the FHP's reach (frets 3 to 6): no finger can play fret 7 under that anchor, so its grip would
        // carry E04 however it is fingered. The minted grip follows the anchor (3·4), not the suggestion's index on 5.
        (high.StringIndex, high.Fret, high.Sustain) = (3, 6, new FractionalPosition(1));
        // Nothing after them until the chord on beat 8, so the new hand shape keeps the gap the rules ask for (D15).
        foreach (var gone in r.F.Level.Notes.Where(n => n.Position >= At(6) && n.Position < At(8)).ToList()) r.F.Level.Notes.Remove(gone);
        var shapes = r.F.Level.HandShapes.Count;

        r.HoldApplyUndo(() =>
        {
            Assert.Equal(shapes + 1, r.Level.HandShapes.Count);
            var shape = Assert.Single(r.Level.HandShapes, h => h.Position == At(4));
            var grip = r.F.Arrangement.ChordTemplates.Single(t => t.Id == shape.TemplateId);
            Assert.Equal([(2, 3), (3, 4)], grip.Fingers.OrderBy(f => f.Key).Select(f => (f.Key, f.Value)));
        }, new HandShapesFromLetRingStep(Beats(4, 8)));
    }

    [Fact]
    public void HandShapesFromLetRing_IsRefusedWhenNothingRings()
    {
        var r = new Rig();
        var before = r.Snapshot();

        AssertRejected(r.Propose(new HandShapesFromLetRingStep(Beats(0, 8))), Codes.NoChange, "no let-ring note");
        AssertRejected(r.Propose(new HandShapesFromLetRingStep(Beats(28, 32))), Codes.NoChange, "no note or chord");
        Assert.Equal(before, r.Snapshot());
    }

    [Fact]
    public void EveryEditorToolStep_IsOnTheAllowList()
    {
        Assert.Contains(typeof(RefretStep), ChartOperationRegistry.Default.StepTypes);
        Assert.Contains(typeof(DoubleTimeStep), ChartOperationRegistry.Default.StepTypes);
        Assert.Contains(typeof(HalfTimeStep), ChartOperationRegistry.Default.StepTypes);
        Assert.Contains(typeof(HandShapesFromLetRingStep), ChartOperationRegistry.Default.StepTypes);
    }

    private static void AssertRejected(ChartProposalVerdict verdict, string code, string reasonPart)
    {
        Assert.False(verdict.IsHeld, "the proposal was held");
        var rejection = verdict.Rejections.Single();
        Assert.Equal(code, rejection.Code);
        Assert.Contains(reasonPart, rejection.Reason, StringComparison.Ordinal);
    }
}
