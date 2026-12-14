using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Proposals;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>
///     #1181: the editor's chord conversions as chart steps: power chord, merge into chords, split chords, muted strums to
///     chord and remove double-stop chord names. Each is held, changes nothing until Apply, applies as one undo step that
///     one undo takes back, and is refused when it cannot run or the project moved. The fixture's Lead is first made clean
///     (<see cref="CopyEditsStepProposalTests.MakeLeadClean" />) so a step is judged on what it adds.
/// </summary>
public sealed class ChordStepProposalTests
{
    private sealed class Rig
    {
        public Rig()
        {
            CopyEditsStepProposalTests.MakeLeadClean(F);
            F.Project.Arrangements.Add(new Arrangement { Name = "Vocals", ArrangementType = ArrangementType.Vocal });
            var state = new ProjectState { ActiveProject = F.Project, ActiveArrangement = F.Arrangement, ActiveLevel = F.Level };
            History = new HistoryService(new FakeAppLogger(), new EditingScope(state));
        }

        public ChartProposalFixture F { get; } = new();
        public HistoryService History { get; }
        public static ChartArrangementTarget Lead => new(0, "Lead");

        /// <summary>Puts a note where the level keeps it, in position and string order, as an undo puts it back.</summary>
        public void AddNote(GuitarNote note)
        {
            var at = F.Level.Notes.Count(n => n.Position < note.Position || (n.Position == note.Position && n.StringIndex < note.StringIndex));
            F.Level.Notes.Insert(at, note);
        }

        public static ChordStepSpan Span(int from, int to, int? level = null) => new(Lead, level, At(from), At(to));

        public ChartProposalVerdict Propose(params ChartOperationStep[] steps) =>
            F.Host.Propose(F.Project, new ChartProposalRequest(Client, ChartProposalKind.Operations, -1, "", F.Project.GetRevision()) { Operations = steps });

        /// <summary>Held, nothing written while it waits, applied as ONE undo step; undo restores, redo writes it again.</summary>
        public void HoldApplyUndo(Action<ChartLevel> assertApplied, params ChartOperationStep[] steps)
        {
            var before = State();
            var proposal = AssertHeld(Propose(steps));
            Assert.Equal(before, State());

            Assert.Equal(ChartProposalApplyResult.Applied, F.Host.Apply(proposal.Id, F.Project, History));
            Assert.Single(History.GetUndoSteps());
            assertApplied(F.Project.Arrangements[0].Levels[0]);
            var applied = State();
            Assert.NotEqual(before, applied);

            History.Undo();
            Assert.Equal(before, State());
            History.Redo();
            Assert.Equal(applied, State());
        }

        /// <summary>Lead by value: notes, chords with their notes, hand shapes, and the templates with their names.</summary>
        public string State() => string.Join("#", F.Project.Arrangements[0].Levels.Select(l => string.Join("|",
            string.Join(";", l.Notes.OrderBy(n => n.Position).ThenBy(n => n.StringIndex).Select(n => $"{n.Position.BeatId}:{n.StringIndex}:{n.Fret}:{n.Mute}")),
            string.Join(";", l.Chords.Select(c => $"{c.Position.BeatId}:{c.TemplateId}:{string.Join(",", c.ChordNotes.Select(n => $"{n.StringIndex}/{n.Fret}/{n.Mute}"))}")),
            string.Join(";", l.HandShapes.Select(h => $"{h.Position.BeatId}-{h.EndPosition.BeatId}:{h.TemplateId}"))))) + "#" + F.Snapshot()
            + "#" + string.Join(";", F.Project.Arrangements[0].ChordTemplates.Select(t => $"{t.Id}:{t.Name}"));
    }

    [Fact]
    public void PowerChord_TurnsTheNotesInTheRangeIntoPowerChords_AsOneUndoStep()
    {
        var r = new Rig();
        // Room after the chord, so its new hand shape leaves the gap the rules ask for (D15).
        r.F.Level.Notes.Remove(r.F.Level.Notes.Single(n => n.Position == At(21)));

        r.HoldApplyUndo(level =>
        {
            Assert.DoesNotContain(level.Notes, n => n.Position == At(20));
            var chord = Assert.Single(level.Chords, c => c.Position == At(20));
            Assert.Equal([3, 4], chord.ChordNotes.Select(n => n.StringIndex).Order());
            Assert.Contains(level.Notes, n => n.Position == At(22));
        }, new PowerChordStep(Rig.Span(20, 21), Big: false), new GenerateHandShapesStep(Rig.Lead));

        // Alone, the verb leaves the new chord without a hand shape, which the rule check refuses.
        r.History.Undo();
        AssertRejected(r.Propose(new PowerChordStep(Rig.Span(20, 21), Big: false)), Codes.Rules, "D11");
    }

    [Fact]
    public void MergeIntoChords_MakesOneChordOfTheNotesAtOnePosition_AsOneUndoStep()
    {
        var r = new Rig();
        r.F.Level.Notes.Remove(r.F.Level.Notes.Single(n => n.Position == At(21)));
        r.AddNote(new GuitarNote { Position = At(20), StringIndex = 4, Fret = 4 });

        r.HoldApplyUndo(level =>
        {
            Assert.DoesNotContain(level.Notes, n => n.Position == At(20));
            var chord = Assert.Single(level.Chords, c => c.Position == At(20));
            Assert.Equal([3, 4], chord.ChordNotes.Select(n => n.StringIndex).Order());
        }, new MergeIntoChordsStep(Rig.Span(20, 21)), new GenerateHandShapesStep(Rig.Lead));
    }

    [Fact]
    public void SplitChords_TurnsTheChordsInTheRangeIntoNotes_AsOneUndoStep()
    {
        var r = new Rig();

        r.HoldApplyUndo(level =>
        {
            Assert.DoesNotContain(level.Chords, c => c.Position == At(8));
            Assert.Equal([1, 2, 3], level.Notes.Where(n => n.Position == At(8)).Select(n => n.StringIndex).Order());
            Assert.Contains(level.Chords, c => c.Position == At(10));
        }, new SplitChordsStep(Rig.Span(8, 9)));
    }

    [Fact]
    public void MutedStrumsToChords_MakesAMutedCopyOfTheChord_AsOneUndoStep()
    {
        var r = new Rig();
        r.AddNote(new GuitarNote { Position = At(9), StringIndex = 1, Fret = 3, Mute = MuteType.Full });

        r.HoldApplyUndo(level =>
        {
            Assert.DoesNotContain(level.Notes, n => n.Position == At(9));
            var copy = Assert.Single(level.Chords, c => c.Position == At(9));
            Assert.All(copy.ChordNotes, n => Assert.Equal(MuteType.Full, n.Mute));
        }, new MutedStrumsToChordsStep(Rig.Span(8, 10)));
    }

    [Fact]
    public void RemoveDoubleStopNames_ClearsTheNamesOfTwoStringShapes_AsOneUndoStep()
    {
        var r = new Rig();
        var doubleStop = new ChordTemplate { Id = 7, Name = "Gdbl" };
        doubleStop.Frets[2] = 5;
        doubleStop.Frets[3] = 4;
        r.F.Arrangement.ChordTemplates.Add(doubleStop);

        r.HoldApplyUndo(_ =>
        {
            Assert.Equal("", r.F.Project.Arrangements[0].ChordTemplates.First(t => t.Id == 7).Name ?? "");
            Assert.Equal("C5", r.F.Project.Arrangements[0].ChordTemplates.First(t => t.Id == PowerC).Name);
        }, new RemoveDoubleStopNamesStep(KeepPowerChordNames: true));

        // Applied, no two-string shape keeps a name: the same step again changes nothing.
        AssertRejected(r.Propose(new RemoveDoubleStopNamesStep(true)), Codes.NoChange, "no two-string shape");
    }

    [Fact]
    public void WrongTargets_AndEmptyRanges_AreRefused_AndNothingIsHeldOrWritten()
    {
        var r = new Rig();
        var before = r.State();

        AssertRejected(r.Propose(new SplitChordsStep(new ChordStepSpan(new ChartArrangementTarget(0, "Bass"), null, At(8), At(9)))),
            Codes.UnknownArrangement, "no arrangement 0");
        AssertRejected(r.Propose(new SplitChordsStep(new ChordStepSpan(new ChartArrangementTarget(1, "Vocals"), null, At(8), At(9)))),
            Codes.StepFailed, "no notes");
        AssertRejected(r.Propose(new SplitChordsStep(Rig.Span(8, 9, level: 3))), Codes.Malformed, "no level 3");
        AssertRejected(r.Propose(new SplitChordsStep(Rig.Span(9, 8))), Codes.Malformed, "ends before it starts");
        AssertRejected(r.Propose(new SplitChordsStep(Rig.Span(20, 24))), Codes.NoChange, "no chord");
        AssertRejected(r.Propose(new MergeIntoChordsStep(Rig.Span(0, 8))), Codes.NoChange, "two or more");
        AssertRejected(r.Propose(new MutedStrumsToChordsStep(Rig.Span(0, 8))), Codes.NoChange, "no muted strum");
        AssertRejected(r.Propose(new PowerChordStep(Rig.Span(8, 20), Big: true)), Codes.NoChange, "no single note");

        Assert.Equal(before, r.State());
        Assert.DoesNotContain(r.F.Host.List(Client), p => p.Status == ChartProposalStatus.Held);
    }

    [Fact]
    public void AStaleProjectRevision_IsRefused_AndAHeldStepGoesStaleAtApply()
    {
        var r = new Rig();
        var step = new SplitChordsStep(Rig.Span(8, 9));
        var stale = new ChartProposalRequest(Client, ChartProposalKind.Operations, -1, "", r.F.Project.GetRevision() + 1) { Operations = [step] };
        AssertRejected(r.F.Host.Propose(r.F.Project, stale), Codes.StaleRevision, "");
        var held = AssertHeld(r.Propose(step));
        var other = AssertHeld(r.Propose(new SplitChordsStep(Rig.Span(10, 11))));

        Assert.Equal(ChartProposalApplyResult.Applied, r.F.Host.Apply(other.Id, r.F.Project, r.History));
        var afterOther = r.State();

        Assert.Equal(ChartProposalApplyResult.Stale, r.F.Host.Apply(held.Id, r.F.Project, r.History));
        Assert.Equal(afterOther, r.State());
        Assert.Single(r.History.GetUndoSteps());
    }

    [Fact]
    public void Planning_IsDeterministic_TwoClonesPlanAndWriteTheSame()
    {
        var r = new Rig();
        r.AddNote(new GuitarNote { Position = At(22), StringIndex = 4, Fret = 6 });
        ChartOperationStep[] steps =
            [new PowerChordStep(Rig.Span(20, 21), false), new MergeIntoChordsStep(Rig.Span(22, 23)), new SplitChordsStep(Rig.Span(8, 13))];

        var results = Enumerable.Range(0, 2).Select(_ =>
        {
            var clone = ChartProjectCloner.Clone(r.F.Project);
            var plan = ChartOperationRegistry.Default.Plan(clone, steps, out var rejection);
            Assert.True(plan is not null, rejection?.Reason);
            plan!.Action.Execute();
            var level = clone.Arrangements[0].Levels[0];
            return (plan.Changes, string.Join(";", level.Chords.Select(c => $"{c.Position.BeatId}:{c.TemplateId}")),
                string.Join(";", clone.Arrangements[0].ChordTemplates.Select(t => $"{t.Id}:{string.Join(",", t.Frets)}")));
        }).ToList();

        Assert.Equal(results[0], results[1]);
    }

    /// <summary>
    ///     The operation list a client reads is the registry itself: every step on it is described with its name, a
    ///     sentence and refusal codes that exist, in the list's order, and nothing else is listed.
    /// </summary>
    [Fact]
    public void Describe_ListsEveryRegisteredStep_WithADescriptionAndRealRefusalCodes()
    {
        var codes = typeof(ChartProposalRejectionCodes).GetFields().Where(f => f.IsLiteral).Select(f => (string)f.GetRawConstantValue()!).ToHashSet();
        var described = ChartOperationRegistry.Default.Describe();

        Assert.Equal(ChartOperationRegistry.Default.StepTypes.OrderBy(t => t.Name), described.Select(d => d.StepType).OrderBy(t => t.Name));
        Assert.Equal(described.Count, described.Select(d => d.Op).Distinct().Count());
        Assert.All(described, d =>
        {
            Assert.NotEqual("(not described)", d.Description);
            Assert.NotEmpty(d.Refusals);
            Assert.All(d.Refusals, code => Assert.Contains(code, codes));
        });
        Assert.All(ChartOperationRegistry.CommonRefusals, code => Assert.Contains(code, codes));
        Assert.Contains(described, d => d.Op == PowerChordStep.Name);
        Assert.Contains(described, d => d.Op == RemoveDoubleStopNamesStep.Name);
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
