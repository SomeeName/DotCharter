using DotCharter.Services.Editing;
using DotCharter.Services.Editing.FretAnchors;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Editing.Quality;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>
///     #1176: chart-steps proposals through the operation registry. The fixture's Lead (phrases "intro" on 0 and
///     "verse" on 16) gets a Bass with notes from beat 16 (so its first phrase stays empty, I25) and anchors but no structure, and the history is scoped to the project
///     so every committed edit moves the project's revision.
/// </summary>
public sealed class ChartOperationProposalTests
{
    private sealed class Rig
    {
        public Rig()
        {
            Bass.Levels.Add(BassLevel);
            for (var beat = 16; beat < 32; beat += 2)
                BassLevel.Notes.Add(new GuitarNote { Position = At(beat), StringIndex = 0, Fret = 3 });
            BassLevel.Anchors.Add(new FretAnchor(At(0), 1, 4));
            BassLevel.Anchors.Add(new FretAnchor(At(16), 1, 4));
            F.Project.Arrangements.Add(Bass);
            var state = new ProjectState { ActiveProject = F.Project, ActiveArrangement = F.Arrangement, ActiveLevel = F.Level };
            History = new HistoryService(new FakeAppLogger(), new EditingScope(state));
        }

        public ChartProposalFixture F { get; } = new();
        public Arrangement Bass { get; } = new() { Name = "Bass", Tuning = ["E", "A", "D", "G"] };
        public ChartLevel BassLevel { get; } = new();
        public HistoryService History { get; }

        public ChartArrangementTarget Lead => new(0, "Lead");
        public ChartArrangementTarget BassTarget => new(1, "Bass");

        public ChartProposalRequest Steps(params ChartOperationStep[] steps) =>
            new(Client, ChartProposalKind.Operations, -1, "", F.Project.GetRevision()) { Operations = steps };

        public ChartProposalVerdict Propose(ChartProposalRequest request, ChartProposalHost? host = null) =>
            (host ?? F.Host).Propose(F.Project, request);
    }

    /// <summary>A step only the tests know: removes Lead's anchor at beat 16, where the phrase "verse" starts (E06).</summary>
    private sealed record DropVerseAnchorStep : ChartOperationStep
    {
        public override string Op => "drop-verse-anchor";
    }

    private sealed class DropVerseAnchorPlanner : IChartOperationStepPlanner
    {
        public Type StepType => typeof(DropVerseAnchorStep);

        public ChartOperationStepPlan Plan(ChartProject project, ChartOperationStep step)
        {
            var level = project.Arrangements[0].Levels[0];
            var anchor = level.Anchors.Single(a => a.Position == At(16));
            return new ChartOperationStepPlan(new RemoveAnchor(level, anchor), 1, null);
        }

        private sealed class RemoveAnchor(ChartLevel level, FretAnchor anchor) : IChartAction
        {
            public void Execute() => level.Anchors.Remove(anchor);

            public void Undo() => level.Anchors.Add(anchor);
        }
    }

    private static string Structure(Arrangement a) => string.Join("|",
        string.Join(";", a.EventPoints.OrderBy(e => e.Position).Select(e => $"{e.Position.BeatId}:{e.Section}:{e.Phrase}:{e.Status}")),
        string.Join(";", a.Phrases),
        string.Join(";", a.PhraseIterations.Select(i => $"{i.Position.BeatId}:{i.PhraseId}")),
        string.Join(";", a.PhraseInfos.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key}:{kv.Value.MaxDifficulty}:{kv.Value.Solo}")));

    [Fact]
    public void CopyStructure_IsHeld_AppliedAsOneUndoStep_AndUndoRestoresTheTarget()
    {
        var r = new Rig();
        r.Bass.EventPoints.Add(new EventPoint { Position = At(8), Section = "riff" });
        var marker = r.Bass.EventPoints[0];
        var bassBefore = Structure(r.Bass);
        var leadBefore = r.F.Snapshot();

        var proposal = AssertHeld(r.Propose(r.Steps(new CopyStructureStep(r.Lead, r.BassTarget))));

        Assert.Equal(ChartProposalKind.Operations, proposal.Kind);
        Assert.Equal(2, proposal.ChangeCount);
        Assert.Equal(bassBefore, Structure(r.Bass));
        Assert.Equal(ChartProposalMarks.None, r.F.Host.Marks(proposal.Id, r.F.Project));
        Assert.Null(r.F.Host.OutOfDateReason(proposal.Id, r.F.Project));

        Assert.Equal(ChartProposalApplyResult.Applied, r.F.Host.Apply(proposal.Id, r.F.Project, r.History));

        Assert.Equal(["intro", "verse"], r.Bass.EventPoints.Where(e => e.Phrase.Length > 0).Select(e => e.Phrase));
        Assert.Equal("riff", r.Bass.EventPoints.Single(e => e.Position == At(8)).Section);
        Assert.Single(r.History.GetUndoSteps());
        Assert.Equal(leadBefore, r.F.Snapshot());
        var applied = Structure(r.Bass);

        r.History.Undo();
        Assert.Equal(bassBefore, Structure(r.Bass));
        Assert.Same(marker, Assert.Single(r.Bass.EventPoints));
        r.History.Redo();
        Assert.Equal(applied, Structure(r.Bass));
    }

    [Fact]
    public void CopyStructure_NamesEmptyPhrasesNoguitar_AndRestatesTheAnchorAtEachPhraseStart_WhenAsked()
    {
        var r = new Rig();
        r.BassLevel.Anchors.RemoveAt(1);
        var bassBefore = Structure(r.Bass) + Anchors(r.BassLevel);
        var step = new CopyStructureStep(r.Lead, r.BassTarget) { EmptyPhrasesNoguitar = true, RestateAnchors = true };

        var proposal = AssertHeld(r.Propose(r.Steps(step)));
        Assert.Equal(bassBefore, Structure(r.Bass) + Anchors(r.BassLevel));
        Assert.Equal(ChartProposalApplyResult.Applied, r.F.Host.Apply(proposal.Id, r.F.Project, r.History));

        // The intro plays nothing on the bass, the verse does from beat 16 on.
        Assert.Equal(["noguitar", "verse"], r.Bass.EventPoints.Where(e => e.Phrase.Length > 0).Select(e => e.Phrase));
        var restated = Assert.Single(r.BassLevel.Anchors, a => a.Position == At(16));
        Assert.Equal((1, 4), (restated.Fret, restated.Width));
        Assert.Single(r.History.GetUndoSteps());
        r.History.Undo();
        Assert.Equal(bassBefore, Structure(r.Bass) + Anchors(r.BassLevel));
    }

    [Fact]
    public void CopyStructure_WithoutRestateAnchors_IsRefused_ForThePhraseStartWithNoAnchor()
    {
        var r = new Rig();
        r.BassLevel.Anchors.RemoveAt(1);

        var verdict = r.Propose(r.Steps(new CopyStructureStep(r.Lead, r.BassTarget)));

        Assert.False(verdict.IsHeld);
        Assert.Contains(verdict.Rejections, x => x.Code == Codes.Rules && x.Reason.Contains("E06", StringComparison.Ordinal));
    }

    private static string Anchors(ChartLevel level) =>
        "|" + string.Join(";", level.Anchors.Select(a => $"{a.Position.BeatId}:{a.Fret}:{a.Width}"));

    [Fact]
    public void AFailingStep_RejectsTheWholeProposal_AndNamesTheStep()
    {
        var r = new Rig();
        var good = new CopyStructureStep(r.Lead, r.BassTarget);

        var renamed = r.Propose(r.Steps(good, new CopyStructureStep(r.Lead, new ChartArrangementTarget(1, "Rhythm"))));
        var self = r.Propose(r.Steps(new CopyStructureStep(r.Lead, r.Lead)));
        var empty = r.Propose(r.Steps(new CopyStructureStep(r.BassTarget, r.Lead)));

        AssertRejected(renamed, Codes.UnknownArrangement);
        Assert.StartsWith("step 2 (copy-structure):", renamed.Rejections[0].Reason, StringComparison.Ordinal);
        AssertRejected(self, Codes.StepFailed);
        AssertRejected(empty, Codes.StepFailed);
        Assert.Empty(r.F.Host.List());
        Assert.Empty(r.Bass.EventPoints);
    }

    [Fact]
    public void AStepOffTheAllowList_IsRefused()
    {
        var r = new Rig();

        AssertRejected(r.Propose(r.Steps(new DropVerseAnchorStep())), Codes.UnknownStep);
    }

    [Fact]
    public void AResultThatAddsAFinding_RejectsTheProposal_AndLeavesTheChart()
    {
        var r = new Rig();
        var host = new ChartProposalHost(r.F.Fingering, new ChartQualityReporter(new ArrangementValidationService(new FakeAppLogger())),
            new FretAnchorGenerationService())
        {
            Operations = new ChartOperationRegistry([new DropVerseAnchorPlanner()])
        };
        var before = r.F.Snapshot();

        var verdict = r.Propose(r.Steps(new DropVerseAnchorStep()), host);

        AssertRejected(verdict, Codes.Rules);
        Assert.Equal(before, r.F.Snapshot());
    }

    [Fact]
    public void AProposalMadeAgainstAnOlderProject_IsRefused_AndOneHeldGoesStaleAtApply()
    {
        var r = new Rig();
        var steps = new CopyStructureStep(r.Lead, r.BassTarget);
        AssertRejected(r.Propose(r.Steps(steps) with { Revision = r.F.Project.GetRevision() + 1 }), Codes.StaleRevision);
        var held = AssertHeld(r.Propose(r.Steps(steps)));
        var names = AssertHeld(r.Propose(r.F.Request(ChartProposalKind.ChordNames) with { Chords = [r.F.Chord(8, name: "C5 power")] }));

        // Any committed edit, here another proposal applied through the history, moves the project's revision.
        var revision = r.F.Project.GetRevision();
        Assert.Equal(ChartProposalApplyResult.Applied, r.F.Host.Apply(names.Id, r.F.Project, r.History));
        Assert.NotEqual(revision, r.F.Project.GetRevision());

        Assert.Equal(ChartProposalHost.StaleProjectChanged, r.F.Host.OutOfDateReason(held.Id, r.F.Project));
        Assert.Equal(ChartProposalApplyResult.Stale, r.F.Host.Apply(held.Id, r.F.Project, r.History));
        Assert.Equal(ChartProposalHost.StaleProjectChanged, r.F.Host.List().Single(p => p.Id == held.Id).StaleReason);
        Assert.Empty(r.Bass.EventPoints);
        Assert.Single(r.History.GetUndoSteps());
    }

    [Fact]
    public void TheProjectRevision_MovesOnDoUndoAndRedo_AndACopyCarriesIt()
    {
        var r = new Rig();
        var plan = ChartOperationRegistry.Default.Plan(r.F.Project, [new CopyStructureStep(r.Lead, r.BassTarget)], out _)!;
        var revisions = new List<long> { r.F.Project.GetRevision() };

        r.History.Do(plan.Action);
        revisions.Add(r.F.Project.GetRevision());
        r.History.Undo();
        revisions.Add(r.F.Project.GetRevision());
        r.History.Redo();
        revisions.Add(r.F.Project.GetRevision());

        Assert.Equal(revisions.Count, revisions.Distinct().Count());
        Assert.Equal(r.F.Project.GetRevision(), ChartProjectCloner.Clone(r.F.Project).GetRevision());
    }

    [Fact]
    public void Planning_IsDeterministic_TwoClonesPlanAndWriteTheSame()
    {
        var r = new Rig();
        r.Bass.EventPoints.Add(new EventPoint { Position = At(16), Section = "verse" });
        r.F.Arrangement.PhraseInfos["verse"] = new PhraseInfo(0, solo: true);
        ChartOperationStep[] steps = [new CopyStructureStep(r.Lead, r.BassTarget), new CopyStructureStep(r.BassTarget, r.Lead)];

        var results = Enumerable.Range(0, 2).Select(_ =>
        {
            var clone = ChartProjectCloner.Clone(r.F.Project);
            var before = Structure(clone.Arrangements[1]) + "#" + Structure(clone.Arrangements[0]);
            var plan = ChartOperationRegistry.Default.Plan(clone, steps, out var rejection);
            Assert.NotNull(plan);
            Assert.Null(rejection);
            Assert.Equal(before, Structure(clone.Arrangements[1]) + "#" + Structure(clone.Arrangements[0]));
            plan!.Action.Execute();
            return (plan.Changes, After: Structure(clone.Arrangements[1]) + "#" + Structure(clone.Arrangements[0]));
        }).ToList();

        Assert.Equal(results[0], results[1]);
        Assert.Contains("verse:", results[0].After, StringComparison.Ordinal);
    }

    [Fact]
    public void TheOtherKinds_RefuseStepsAndStepsRefuseTheirFields()
    {
        var r = new Rig();
        var step = new CopyStructureStep(r.Lead, r.BassTarget);

        AssertRejected(r.Propose(r.F.Request(ChartProposalKind.Structure) with
        {
            Structure = [new ChartStructureChange(ChartStructureOp.Rename, ChartStructureKind.Phrase, At(16), "verse", null, "chorus")],
            Operations = [step]
        }), Codes.Malformed);
        AssertRejected(r.Propose(r.Steps(step) with { ArrangementIndex = 0, ArrangementName = "Lead" }), Codes.Malformed);
        AssertRejected(r.Propose(r.Steps()), Codes.Malformed);
        AssertRejected(r.Propose(r.Steps(step) with { Chords = [r.F.Chord(8, name: "C5")] }), Codes.Malformed);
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
