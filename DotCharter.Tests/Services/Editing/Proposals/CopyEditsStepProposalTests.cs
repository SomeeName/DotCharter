using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Editing.Sync;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>
///     #1178: the copy-edits step, "Copy edits to another arrangement" as a chart-steps proposal. The fixture's Lead gets a
///     Rhythm that plays the same notes and chords but has no FHP anchors and no hand shapes yet, and Lead's first note has a
///     vibrato Rhythm lacks. A Bass (no string tuned like a guitar string) and a Vocals arrangement are the pairs it refuses.
/// </summary>
public sealed class CopyEditsStepProposalTests
{
    private sealed class Rig
    {
        public Rig(int rhythmLevels = 1)
        {
            MakeLeadClean(F);
            F.Level.Notes.First(n => n.Position == At(0)).Accent = true;
            var rhythm = ChartProjectCloner.CloneArrangement(F.Arrangement);
            rhythm.Name = "Rhythm";
            rhythm.Levels[0].Anchors.Clear();
            rhythm.Levels[0].HandShapes.Clear();
            rhythm.Levels[0].Notes.First(n => n.Position == At(0)).Accent = false;
            // Easier levels below the hardest (each a thin copy), so the step must make them again.
            for (var i = 1; i < rhythmLevels; i++)
            {
                var easier = new ChartLevel();
                foreach (var note in rhythm.Levels[0].Notes.Where(n => n.Position.BeatId % 4 == 0))
                    easier.Notes.Add(new GuitarNote { Position = note.Position, StringIndex = note.StringIndex, Fret = note.Fret });
                rhythm.Levels.Insert(0, easier);
            }

            for (var i = 0; i < rhythm.Levels.Count; i++) rhythm.Levels[i].DifficultyIndex = i;

            F.Project.Arrangements.Add(rhythm);

            var bass = new Arrangement { Name = "Bass", ArrangementType = ArrangementType.Bass, Tuning = ["E", "A", "D", "G"] };
            var bassLevel = new ChartLevel();
            for (var beat = 0; beat < 32; beat += 2) bassLevel.Notes.Add(new GuitarNote { Position = At(beat), StringIndex = 0, Fret = 3 });
            bass.Levels.Add(bassLevel);
            F.Project.Arrangements.Add(bass);
            F.Project.Arrangements.Add(new Arrangement { Name = "Vocals", ArrangementType = ArrangementType.Vocal });

            var state = new ProjectState { ActiveProject = F.Project, ActiveArrangement = F.Arrangement, ActiveLevel = F.Level };
            History = new HistoryService(new FakeAppLogger(), new EditingScope(state));
        }

        public ChartProposalFixture F { get; } = new();
        public HistoryService History { get; }
        public Arrangement Rhythm => F.Project.Arrangements[1];

        public ChartArrangementTarget Lead => new(0, "Lead");
        public ChartArrangementTarget RhythmTarget => new(1, "Rhythm");
        public ChartArrangementTarget BassTarget => new(2, "Bass");
        public ChartArrangementTarget VocalsTarget => new(3, "Vocals");

        public ChartProposalRequest Steps(params ChartOperationStep[] steps) =>
            new(Client, ChartProposalKind.Operations, -1, "", F.Project.GetRevision()) { Operations = steps };

        public ChartProposalVerdict Propose(params ChartOperationStep[] steps) => F.Host.Propose(F.Project, Steps(steps));
    }

    /// <summary>
    ///     Puts the hand on fret 4, not 3, under beats 0 to 7 of Lead (after <see cref="MakeLeadClean" />): on FHP 3
    ///     their notes 5 and 6 sit on ring and pinky alone (D124), so a step that copies them elsewhere adds that finding.
    /// </summary>
    internal static void LiftTheOpeningHand(ChartProposalFixture f) =>
        f.Level.Anchors[f.Level.Anchors.IndexOf(f.Level.Anchors.Single(a => a.Position == At(0)))] = new FretAnchor(At(0), 4, 4);

    /// <summary>
    ///     Moves Lead's note on beat 20 to fret 7 (after <see cref="MakeLeadClean" />), so the FHP on beat 16 (5.1) needs
    ///     width 5; widening it is then a real change, not a width-only one no note needs (D125).
    /// </summary>
    internal static void LetTheVerseNeedAWiderHand(ChartProposalFixture f) => f.Level.Notes.Single(n => n.Position == At(20)).Fret = 7;

    /// <summary>
    ///     Leaves the fixture's Lead with no finding a copy would carry, even into generated easier levels: two FHP anchors,
    ///     both fret 3 and both on a phrase start (0 and 16, whose sounds every level keeps), the intro notes on frets 5-6 and
    ///     the verse notes on 3-6 inside them, and the open Em on 24 turned into a C5. Without it the copied anchors bring
    ///     Lead's own L05, E04 and D51 into the target and the rule check rightly refuses the proposal.
    /// </summary>
    internal static void MakeLeadClean(ChartProposalFixture f)
    {
        f.Level.Anchors.Clear();
        f.Level.Anchors.Add(new FretAnchor(At(0), 3, 4));
        f.Level.Anchors.Add(new FretAnchor(At(16), 3, 4));
        foreach (var note in f.Level.Notes.Where(n => n.Position < At(8))) note.Fret = 5 + note.Position.BeatId % 2;
        foreach (var note in f.Level.Notes.Where(n => n.Position >= At(20) && n.Position < At(24))) note.Fret = 3 + note.Position.BeatId - 20;
        var em = f.ChordAt(24);
        em.TemplateId = PowerC;
        em.ChordNotes.Clear();
        foreach (var (s, fret) in f.TemplateById(PowerC).Frets) em.ChordNotes.Add(new ChordNote { StringIndex = s, Fret = fret });
    }

    /// <summary>What a copy must change and an undo must bring back on the hardest level, by value.</summary>
    private static string Edits(Arrangement a)
    {
        var level = ChartLevels.Hardest(a)!;
        return string.Join("|",
            string.Join(";", level.Anchors.OrderBy(x => x.Position).Select(x => $"{x.Position.BeatId}:{x.Fret}:{x.Width}")),
            string.Join(";", level.HandShapes.Select(h => $"{h.Position.BeatId}-{h.EndPosition.BeatId}:{h.TemplateId}")),
            string.Join(";", level.Notes.Where(n => n.Accent).Select(n => n.Position.BeatId)),
            a.Levels.Count);
    }

    [Fact]
    public void CopyEdits_IsHeld_AppliesAsOneUndoStep_AndUndoRestoresTheTarget()
    {
        var r = new Rig();
        var preview = ArrangementSoundSync.Preview(r.F.Arrangement, r.Rhythm);
        var rhythmBefore = Edits(r.Rhythm);
        var leadBefore = r.F.Snapshot();

        var proposal = AssertHeld(r.Propose(new CopyEditsStep(r.Lead, r.RhythmTarget)));

        Assert.Equal((1, 1, 2), (preview.SoundsChanged, preview.HandShapes, preview.Anchors));
        Assert.Equal(preview.SoundsChanged + preview.HandShapes + preview.Anchors + preview.Templates, proposal.ChangeCount);
        Assert.Equal(rhythmBefore, Edits(r.Rhythm));
        Assert.Equal(ChartProposalApplyResult.Applied, r.F.Host.Apply(proposal.Id, r.F.Project, r.History));

        Assert.Equal("0:3:4;16:3:4|8-13:0|0|1", Edits(r.Rhythm));
        Assert.Single(r.History.GetUndoSteps());
        Assert.Equal(leadBefore, r.F.Snapshot());
        var applied = Edits(r.Rhythm);

        r.History.Undo();
        Assert.Equal(rhythmBefore, Edits(r.Rhythm));
        r.History.Redo();
        Assert.Equal(applied, Edits(r.Rhythm));
    }

    [Fact]
    public void CopyEdits_MakesTheEasierLevelsAgain_AndOneUndoPutsThemBack()
    {
        var r = new Rig(rhythmLevels: 3);
        var easierBefore = r.Rhythm.Levels.Take(2).ToList();

        var proposal = AssertHeld(r.Propose(new CopyEditsStep(r.Lead, r.RhythmTarget)));
        Assert.Equal(ChartProposalApplyResult.Applied, r.F.Host.Apply(proposal.Id, r.F.Project, r.History));

        Assert.Equal(3, r.Rhythm.Levels.Count);
        Assert.Equal(2, ChartLevels.Hardest(r.Rhythm)!.Anchors.Count);
        // The generator rebuilds every easier level from the hardest, so the hand-made thin copies are gone.
        Assert.DoesNotContain(r.Rhythm.Levels, l => easierBefore.Any(e => ReferenceEquals(e, l)));
        Assert.Contains(r.Rhythm.Levels.Take(2), l => l.Anchors.Count > 0);

        r.History.Undo();
        Assert.Equal(3, r.Rhythm.Levels.Count);
        Assert.All(r.Rhythm.Levels.Take(2), l => Assert.Empty(l.Anchors));
        Assert.Empty(ChartLevels.Hardest(r.Rhythm)!.Anchors);
    }

    [Fact]
    public void CopyEdits_AndCopyStructure_InOneProposal_AreOneUndoStep()
    {
        var r = new Rig();
        // Lead names the intro a section; Rhythm, copied before, does not.
        r.F.Arrangement.EventPoints[0].Section = "intro";
        var before = Edits(r.Rhythm);

        var proposal = AssertHeld(r.Propose(new CopyEditsStep(r.Lead, r.RhythmTarget), new CopyStructureStep(r.Lead, r.RhythmTarget)));
        Assert.Equal(ChartProposalApplyResult.Applied, r.F.Host.Apply(proposal.Id, r.F.Project, r.History));

        Assert.Equal("intro", r.Rhythm.EventPoints[0].Section);
        Assert.Equal(2, ChartLevels.Hardest(r.Rhythm)!.Anchors.Count);
        Assert.Single(r.History.GetUndoSteps());

        r.History.Undo();
        Assert.Equal("", r.Rhythm.EventPoints[0].Section);
        Assert.Equal(before, Edits(r.Rhythm));
    }

    [Fact]
    public void IncompatibleArrangements_AreRefused_WithTheirCodes()
    {
        var r = new Rig();
        var before = r.F.Snapshot() + "#" + Edits(r.Rhythm);

        AssertRejected(r.Propose(new CopyEditsStep(r.Lead, r.BassTarget)), Codes.ArrangementMismatch, "tuned like");
        AssertRejected(r.Propose(new CopyEditsStep(r.Lead, r.VocalsTarget)), Codes.ArrangementMismatch, "no notes");
        AssertRejected(r.Propose(new CopyEditsStep(r.Lead, r.Lead)), Codes.StepFailed, "onto itself");
        AssertRejected(r.Propose(new CopyEditsStep(r.Lead, new ChartArrangementTarget(1, "Bass"))), Codes.UnknownArrangement, "no arrangement 1");

        Assert.Equal(before, r.F.Snapshot() + "#" + Edits(r.Rhythm));
        Assert.DoesNotContain(r.F.Host.List(Client), p => p.Status == ChartProposalStatus.Held);
    }

    /// <summary>
    ///     #1367: a different capo is allowed. Lead gets a capo on 2 (its frets are absolute, so its fretted notes
    ///     still sound what Rhythm plays); the copy carries the anchors and the accent and skips every sound on an open string.
    /// </summary>
    [Fact]
    public void ADifferentCapo_IsHeld_AndTheCopySkipsOpenStrings()
    {
        var r = new Rig();
        r.F.Arrangement.Capo = 2;
        // The same open string in both: two semitones apart with the capo, so the copy leaves it alone.
        AddOpenNote(r.F.Arrangement, accent: true);
        AddOpenNote(r.Rhythm, accent: false);
        var level = ChartLevels.Hardest(r.F.Arrangement)!;
        var open = level.Notes.Count(n => n.Fret == 0) + level.Chords.Count(c => c.ChordNotes.Any(n => n.Fret <= 2));

        var preview = ArrangementSoundSync.Preview(r.F.Arrangement, r.Rhythm);
        var proposal = AssertHeld(r.Propose(new CopyEditsStep(r.Lead, r.RhythmTarget)));
        Assert.Equal(ChartProposalApplyResult.Applied, r.F.Host.Apply(proposal.Id, r.F.Project, r.History));

        Assert.True(open > 0, "the fixture has no open-string sound to skip");
        Assert.Equal(open, preview.OpenStringsSkipped);
        Assert.StartsWith("0:3:4;16:3:4|", Edits(r.Rhythm), StringComparison.Ordinal);
        Assert.Contains(ChartLevels.Hardest(r.Rhythm)!.Notes, n => n.Position == At(0) && n.Accent);
        Assert.DoesNotContain(ChartLevels.Hardest(r.Rhythm)!.Notes, n => n.Fret == 0 && n.Accent);
    }

    /// <summary>An open high E at the very end of the fixture's song, on a beat no other sound uses.</summary>
    internal static void AddOpenNote(Arrangement a, bool accent)
    {
        var level = ChartLevels.Hardest(a)!;
        var at = level.Notes.Select(n => n.Position).Concat(level.Chords.Select(c => c.Position)).Max();
        level.Notes.Add(new GuitarNote { Position = new FractionalPosition(at.BeatId + 1), StringIndex = 5, Fret = 0, Accent = accent });
    }

    [Fact]
    public void APairThatSharesNoSound_IsRefusedAsNoChange()
    {
        var r = new Rig();
        var level = ChartLevels.Hardest(r.Rhythm)!;
        level.Chords.Clear();
        level.Notes.Clear();
        level.Notes.Add(new GuitarNote { Position = At(1), StringIndex = 0, Fret = 12 });

        AssertRejected(r.Propose(new CopyEditsStep(r.Lead, r.RhythmTarget)), Codes.NoChange, "share 0 sound(s)");
    }

    [Fact]
    public void AStaleProjectRevision_IsRefused_AndAHeldCopyGoesStaleAtApply()
    {
        var r = new Rig();
        var step = new CopyEditsStep(r.Lead, r.RhythmTarget);
        AssertRejected(r.F.Host.Propose(r.F.Project, r.Steps(step) with { Revision = r.F.Project.GetRevision() + 1 }), Codes.StaleRevision, "");
        var held = AssertHeld(r.Propose(step));
        r.F.Arrangement.EventPoints[0].Section = "intro";
        var other = AssertHeld(r.Propose(new CopyStructureStep(r.Lead, r.RhythmTarget)));

        Assert.Equal(ChartProposalApplyResult.Applied, r.F.Host.Apply(other.Id, r.F.Project, r.History));

        Assert.Equal(ChartProposalApplyResult.Stale, r.F.Host.Apply(held.Id, r.F.Project, r.History));
        Assert.Empty(ChartLevels.Hardest(r.Rhythm)!.Anchors);
        Assert.Single(r.History.GetUndoSteps());
    }

    [Fact]
    public void Planning_IsDeterministic_TwoClonesPlanAndWriteTheSame()
    {
        var r = new Rig(rhythmLevels: 2);
        ChartOperationStep[] steps = [new CopyEditsStep(r.Lead, r.RhythmTarget)];

        var results = Enumerable.Range(0, 2).Select(_ =>
        {
            var clone = ChartProjectCloner.Clone(r.F.Project);
            var before = Edits(clone.Arrangements[1]);
            var plan = ChartOperationRegistry.Default.Plan(clone, steps, out var rejection);
            Assert.NotNull(plan);
            Assert.Null(rejection);
            Assert.Equal(before, Edits(clone.Arrangements[1]));
            plan!.Action.Execute();
            return (plan.Changes, After: Edits(clone.Arrangements[1]) + "#" + Easier(clone.Arrangements[1]));
        }).ToList();

        Assert.Equal(results[0], results[1]);
    }

    private static string Easier(Arrangement a) => string.Join("/", a.Levels.Take(a.Levels.Count - 1).Select(l =>
        $"{l.Notes.Count}:{l.Chords.Count}:{string.Join(",", l.Anchors.Select(x => $"{x.Position.BeatId}@{x.Fret}"))}"));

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
