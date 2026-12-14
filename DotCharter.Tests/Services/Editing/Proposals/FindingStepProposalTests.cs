using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Fingering;
using DotCharter.Services.Editing.FretAnchors;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Editing.Quality;
using DotCharter.Services.Export.DynamicDifficulty;
using DotCharter.Tests.Services.Editing.Validation;
using DotCharter.UI.ViewModels.Editor.Inspector;
using DotCharter.Services.Editing.ChordShapes;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>
///     #1179, the rest: an Issues-tab finding's Fix, Generate fingerings, Generate FHP for a range and Apply DLC Builder
///     fixes as chart steps. Each is held, writes nothing while it waits, applies as one undo step that one undo takes
///     back, and is refused with a reason when it cannot run. The finding fix makes the very edit the Issues tab's Fix
///     makes (<see cref="IssueFixViewModel.DefaultFix" />), because both plan through <see cref="IssueFixPlanner" />.
/// </summary>
public sealed class FindingStepProposalTests
{
    private static readonly ChartArrangementTarget Lead = new(0, "Lead");
    private static readonly ChartQualityReporter Reporter = new(new ArrangementValidationService(new FakeAppLogger()));

    /// <summary>A host over <paramref name="project" />, with the history the charter's Apply writes into.</summary>
    private sealed class Rig(ChartProject project)
    {
        public ChartProject Project { get; } = project;
        public ChartProposalHost Host { get; } = new(new FingeringGenerationService(), Reporter, new FretAnchorGenerationService());

        public HistoryService History { get; } = new(new FakeAppLogger(), new EditingScope(new ProjectState
        {
            ActiveProject = project, ActiveArrangement = project.Arrangements[0], ActiveLevel = project.Arrangements[0].Levels[0]
        }));

        public ChartProposalVerdict Propose(params ChartOperationStep[] steps) =>
            Host.Propose(Project, new ChartProposalRequest(Client, ChartProposalKind.Operations, -1, "", Project.GetRevision()) { Operations = steps });

        /// <summary>Held, nothing written while it waits, ONE undo step; undo restores, redo writes it again. The applied state.</summary>
        public string HoldApplyUndo(params ChartOperationStep[] steps)
        {
            var before = State(Project);
            var proposal = AssertHeld(Propose(steps));
            Assert.Equal(before, State(Project));

            Assert.Equal(ChartProposalApplyResult.Applied, Host.Apply(proposal.Id, Project, History));
            Assert.Single(History.GetUndoSteps());
            var applied = State(Project);
            Assert.NotEqual(before, applied);

            History.Undo();
            Assert.Equal(before, State(Project));
            History.Redo();
            Assert.Equal(applied, State(Project));
            return applied;
        }
    }

    /// <summary>
    ///     IndexAnchorRepairTests' case on a grid: FHP 2, the 2-3 grip (index on fret 1) strummed at beats 2 and 3 under a
    ///     hand shape, and the agreeing 1-3 grip at beat 6 under FHP 2 again (its own anchor, so moving the first one
    ///     leaves it alone), so re-fingering is the default and moving
    ///     the anchor the alternative.
    /// </summary>
    private static ChartProject IndexOffTheAnchor()
    {
        var project = new ChartProject();
        for (var beat = 0; beat <= 16; beat++)
            project.Beats.Add(new BeatMarker { Time = beat * 500.0, IsMeasure = beat % 4 == 0, BeatsInMeasure = 4 });
        var arrangement = new Arrangement { Name = "Lead", Tuning = ["E", "A", "D", "G", "B", "e"] };
        var level = new ChartLevel();
        arrangement.Levels.Add(level);
        arrangement.ChordTemplates.Add(Grip(0, 2));
        arrangement.ChordTemplates.Add(Grip(1, 1));
        level.Anchors.Add(new FretAnchor(At(0), 2, 4));
        level.Anchors.Add(new FretAnchor(At(5), 2, 4));
        foreach (var (beat, id) in new[] { (2, 0), (3, 0), (6, 1) })
        {
            var chord = new Chord { Position = At(beat), TemplateId = id };
            chord.ChordNotes.Add(new ChordNote { StringIndex = 3, Fret = 2 });
            chord.ChordNotes.Add(new ChordNote { StringIndex = 4, Fret = 3 });
            level.Chords.Add(chord);
        }

        level.HandShapes.Add(new HandShape { TemplateId = 0, Position = At(2), EndPosition = At(4) });
        level.HandShapes.Add(new HandShape { TemplateId = 1, Position = At(6), EndPosition = At(7) });
        project.Arrangements.Add(arrangement);
        return project;

        static ChordTemplate Grip(int id, int index) => new()
        {
            Id = id, Name = "Dyad", Frets = new() { [3] = 2, [4] = 3 }, Fingers = new() { [3] = index, [4] = 3 }
        };
    }

    /// <summary>The finding of <paramref name="code" /> as <c>get_findings</c> lists it: its rule and its time to 0.1 ms.</summary>
    private static QualityFinding Finding(ChartProject project, string code) =>
        Reporter.Build(project).Findings.First(f => f.Code == code && f.Rule is not null && f.TimeMs is not null);

    [Fact]
    public void FixFinding_E04_MakesTheIssuesTabsEdit_AsOneUndoStep()
    {
        var project = IndexOffTheAnchor();
        var finding = Finding(project, "E04");
        var ms = Math.Round(finding.TimeMs!.Value, 1);

        // The Issues tab's own Fix on a copy: the step must make exactly that edit.
        var copy = ChartProjectCloner.Clone(project);
        var copyFinding = Finding(copy, "E04");
        IssueFixViewModel.DefaultFix(FixedChordNamingPolicy.Default, copyFinding.Rule!, copy.Arrangements[0], copyFinding.Level, copy.Beats, copy)!.Execute();

        var applied = new Rig(project).HoldApplyUndo(new FixFindingStep(Lead, "e04", ms, 0, false, Reporter));

        Assert.Equal(State(copy), applied);
        Assert.Equal(2, project.Arrangements[0].Levels[0].Anchors[0].Fret);
        Assert.DoesNotContain(Reporter.Build(project).Findings, f => f.Code == "E04" && f.TimeMs is { } t && Math.Round(t, 1) == ms);
    }

    [Fact]
    public void FixFinding_Alternative_MovesTheAnchorInsteadOfRefingering()
    {
        var project = IndexOffTheAnchor();
        var ms = Math.Round(Finding(project, "E04").TimeMs!.Value, 1);

        new Rig(project).HoldApplyUndo(new FixFindingStep(Lead, "E04", ms, null, true, Reporter));

        Assert.Equal(1, project.Arrangements[0].Levels[0].Anchors[0].Fret);
        Assert.Equal(0, project.Arrangements[0].Levels[0].Chords[0].TemplateId);
    }

    [Fact]
    public void FixFinding_HandShapeGap_TrimsTheShape_AsTheIssuesTabDoes()
    {
        var project = HandShapeGapFixTests.HeldChord();
        var finding = Finding(project, "D15");
        var copy = ChartProjectCloner.Clone(project);
        var copyFinding = Finding(copy, "D15");
        IssueFixViewModel.DefaultFix(FixedChordNamingPolicy.Default, copyFinding.Rule!, copy.Arrangements[0], copyFinding.Level, copy.Beats, copy)!.Execute();
        var step = new FixFindingStep(Lead, "D15", Math.Round(finding.TimeMs!.Value, 1), null, false, Reporter);

        var applied = new Rig(project).HoldApplyUndo(step);

        Assert.Equal(State(copy), applied);
        Assert.True(project.Arrangements[0].Levels[0].HandShapes[0].EndPosition < At(8));
        AssertRejected(new Rig(project).Propose(step with { Alternative = true }), Codes.StepFailed, "no finding");
    }

    [Fact]
    public void FixFinding_IsRefused_ForAFindingThatIsNotThere_OrHasNoSecondFix()
    {
        var project = HandShapeGapFixTests.HeldChord();
        var rig = new Rig(project);
        var ms = Math.Round(Finding(project, "D15").TimeMs!.Value, 1);

        AssertRejected(rig.Propose(new FixFindingStep(Lead, "D15", ms + 250, null, false, Reporter)), Codes.StepFailed, "there is no finding D15");
        AssertRejected(rig.Propose(new FixFindingStep(Lead, "D15", ms, 3, false, Reporter)), Codes.StepFailed, "there is no finding D15");
        AssertRejected(rig.Propose(new FixFindingStep(Lead, "D15", ms, null, true, Reporter)), Codes.StepFailed, "no second fix");
        AssertRejected(rig.Propose(new FixFindingStep(Lead, " ", ms, null, false, Reporter)), Codes.Malformed, "no finding code");
        Assert.Empty(rig.History.GetUndoSteps());
    }

    /// <summary>Phrases at beats 0, 8 and 16 under one anchor on fret 12 at beat 0: E06 at beats 8 and 16.</summary>
    private static ChartProject PhrasesWithoutAnchors()
    {
        var project = new ChartProject();
        for (var beat = 0; beat <= 24; beat++)
            project.Beats.Add(new BeatMarker { Time = beat * 500.0, IsMeasure = beat % 4 == 0, BeatsInMeasure = 4 });
        var arrangement = new Arrangement { Name = "Lead", Tuning = ["E", "A", "D", "G", "B", "e"] };
        var level = new ChartLevel();
        arrangement.Levels.Add(level);
        foreach (var (beat, name) in new[] { (0, "a"), (8, "b"), (16, "c") })
            arrangement.EventPoints.Add(new EventPoint { Position = At(beat), Phrase = name });
        level.Anchors.Add(new FretAnchor(At(0), 12, 4));
        foreach (var beat in new[] { 1, 9, 17 }) level.Notes.Add(new GuitarNote { Position = At(beat), StringIndex = 0, Fret = 13 });
        project.Arrangements.Add(arrangement);
        return project;
    }

    /// <summary>Two notes 3.5 ms off the grid (D41), the first with an anchor on it.</summary>
    private static ChartProject OffGridNotes()
    {
        var project = new ChartProject();
        for (var beat = 0; beat <= 24; beat++)
            project.Beats.Add(new BeatMarker { Time = beat * 500.0, IsMeasure = beat % 4 == 0, BeatsInMeasure = 4 });
        var arrangement = new Arrangement { Name = "Lead", Tuning = ["E", "A", "D", "G", "B", "e"] };
        var level = new ChartLevel();
        arrangement.Levels.Add(level);
        foreach (var beat in new[] { 22, 23 })
            level.Notes.Add(new GuitarNote { Position = new FractionalPosition(beat, new Fraction(7, 1000)), StringIndex = 0, Fret = 13 });
        level.Anchors.Add(new FretAnchor(new FractionalPosition(22, new Fraction(7, 1000)), 12, 4));
        project.Arrangements.Add(arrangement);
        return project;
    }

    [Fact]
    public void FixAll_SnapsEveryOffGridNote_TheAnchorFollows_AsOneUndoStep()
    {
        var project = OffGridNotes();
        Assert.Equal(2, Reporter.Build(project).Findings.Count(f => f.Code == "D41"));

        new Rig(project).HoldApplyUndo(new FixAllStep(Lead, "D41", null, null, Reporter));

        var level = project.Arrangements[0].Levels[0];
        Assert.Equal([22, 23], level.Notes.Select(n => n.Position).Select(p => p.BeatId));
        Assert.All(level.Notes, n => Assert.Equal(Fraction.Zero, n.Position.Fraction));
        Assert.Equal(new FractionalPosition(22), Assert.Single(level.Anchors).Position);
    }

    [Fact]
    public void FixAll_FixesEveryFindingOfTheCode_AsOneUndoStep()
    {
        var project = PhrasesWithoutAnchors();
        Assert.Equal(2, Reporter.Build(project).Findings.Count(f => f.Code == "E06"));

        new Rig(project).HoldApplyUndo(new FixAllStep(Lead, "e06", null, null, Reporter));

        Assert.DoesNotContain(Reporter.Build(project).Findings, f => f.Code == "E06");
        Assert.Equal([0, 8, 16], project.Arrangements[0].Levels[0].Anchors.Select(a => a.Position.BeatId).Order());
        Assert.All(project.Arrangements[0].Levels[0].Anchors, a => Assert.Equal(12, a.Fret));
    }

    [Fact]
    public void FixAll_InARange_FixesOnlyTheFindingsThere_AndIsRefusedWhenNoneIsThere()
    {
        var project = PhrasesWithoutAnchors();
        var rig = new Rig(project);

        rig.HoldApplyUndo(new FixAllStep(Lead, "E06", At(8), At(12), Reporter));

        Assert.Equal([0, 8], project.Arrangements[0].Levels[0].Anchors.Select(a => a.Position.BeatId).Order());
        AssertRejected(rig.Propose(new FixAllStep(Lead, "E06", At(20), At(24), Reporter)), Codes.NoChange, "no finding E06 there in \"Lead\"; nothing to fix");
        AssertRejected(rig.Propose(new FixAllStep(Lead, "E06", At(12), At(8), Reporter)), Codes.Malformed, "ends before");
        Assert.Equal(new ChartOperationSpan(Lead, At(8), At(16)),
            Assert.Single(ChartOperationFootprint.Of(project, [new FixAllStep(Lead, "E06", At(8), At(12), Reporter)])!.Spans));
        Assert.Null(ChartOperationFootprint.Of(project, [new FixAllStep(Lead, "E06", null, null, Reporter)]));
    }

    [Fact]
    public void FixFinding_E06_StatesTheAnchorAgain_AndGetFindingsPreviewsIt()
    {
        var project = PhrasesWithoutAnchors();
        var finding = Finding(project, "E06");
        var preview = IssueFixPreview.Of(FixedChordNamingPolicy.Default, finding.Rule!, project.Arrangements[0], finding.Level, project.Beats, project);
        Assert.Equal("Inspector_IssueFix_RestateAnchor", preview!.Fix.Key);

        new Rig(project).HoldApplyUndo(new FixFindingStep(Lead, "E06", Math.Round(finding.TimeMs!.Value, 1), null, false, Reporter));

        Assert.Single(Reporter.Build(project).Findings, f => f.Code == "E06");
    }

    [Fact]
    public void GenerateFingerings_FingersAnUnfingeredGrip_AsOneUndoStep()
    {
        var f = new ChartProposalFixture();
        CopyEditsStepProposalTests.MakeLeadClean(f);
        var bare = WithBareGrip(f);
        var rig = new Rig(f.Project);

        rig.HoldApplyUndo(new GenerateFingeringsStep(Lead, ChordNamingStyle.Eof));

        Assert.Equal(new Dictionary<int, int> { [3] = 1, [4] = 3 }, bare.Fingers);
        AssertRejected(rig.Propose(new GenerateFingeringsStep(Lead, ChordNamingStyle.Eof)), Codes.NoChange, "already fingered");
    }

    /// <summary>A double stop at beat 16 on a template with no fingers and no name: what Generate fingerings fills in.</summary>
    private static ChordTemplate WithBareGrip(ChartProposalFixture f)
    {
        var bare = new ChordTemplate { Id = 7, Name = "", Frets = new() { [3] = 3, [4] = 5 } };
        f.Arrangement.ChordTemplates.Add(bare);
        var chord = f.Level.Chords.First(c => c.Position == At(16));
        chord.TemplateId = 7;
        chord.ChordNotes.Clear();
        chord.ChordNotes.Add(new ChordNote { StringIndex = 3, Fret = 3 });
        chord.ChordNotes.Add(new ChordNote { StringIndex = 4, Fret = 5 });
        return bare;
    }

    [Fact]
    public void GenerateFhpRange_ReplacesOnlyTheAnchorsOfTheRange()
    {
        var f = new ChartProposalFixture();
        CopyEditsStepProposalTests.MakeLeadClean(f);
        f.Level.Anchors.Add(new FretAnchor(At(8), 12, 4));
        var outside = string.Join(",", f.Level.Anchors.Where(a => a.Position != At(8)).Select(a => $"{a.Position.BeatId}@{a.Fret}"));

        // Measures 3 and 4 are beats 8 to 15: the sounds there run from beat 8 to the G5 on 14.
        new Rig(f.Project).HoldApplyUndo(new GenerateFhpRangeStep(new ChordStepSpan(Lead, null, At(8), At(16))));

        var anchors = f.Project.Arrangements[0].Levels[0].Anchors;
        Assert.DoesNotContain(anchors, a => a.Fret == 12);
        Assert.Contains(anchors, a => a.Position == At(8));
        Assert.Equal(outside, string.Join(",", anchors.Where(a => a.Position < At(8) || a.Position > At(14)).OrderBy(a => a.Position)
            .Select(a => $"{a.Position.BeatId}@{a.Fret}")));
        AssertRejected(new Rig(f.Project).Propose(new GenerateFhpRangeStep(new ChordStepSpan(Lead, null, At(28), At(32)))),
            Codes.NoChange, "no note or chord");
    }

    [Fact]
    public void DlcBuilderFixes_PutsTheExportsLevelsIntoTheProject_AsOneUndoStep()
    {
        var f = new ChartProposalFixture();
        CopyEditsStepProposalTests.MakeLeadClean(f);
        var steps = DlcBuilderSteps.FromConfig(new AppConfig()) with { ApplyFixes = true, GenerateDynamicDifficulty = true };

        // Hand shapes first, as before Generate levels: every chord then has one, so the easier levels add no D11.
        new Rig(f.Project).HoldApplyUndo(new GenerateHandShapesStep(Lead), new DlcBuilderFixesStep(Lead, steps, 16_000));

        Assert.True(f.Project.Arrangements[0].Levels.Count > 1);
        AssertRejected(new Rig(f.Project).Propose(new DlcBuilderFixesStep(Lead, steps, double.NaN)), Codes.Malformed, "audio length");
    }

    [Fact]
    public void WrongTargets_AreRefused_AndPlanningTwiceOnTwoCopiesWritesTheSame()
    {
        var f = new ChartProposalFixture();
        CopyEditsStepProposalTests.MakeLeadClean(f);
        f.Level.Anchors.Add(new FretAnchor(At(8), 12, 4));
        WithBareGrip(f);
        var bass = new ChartArrangementTarget(0, "Bass");
        var rig = new Rig(f.Project);
        AssertRejected(rig.Propose(new GenerateFingeringsStep(bass, ChordNamingStyle.Eof)), Codes.UnknownArrangement, "no arrangement 0");
        AssertRejected(rig.Propose(new DlcBuilderFixesStep(bass, DlcBuilderSteps.FromConfig(new AppConfig()), 0)), Codes.UnknownArrangement, "no arrangement 0");
        AssertRejected(rig.Propose(new FixFindingStep(bass, "E04", 0, null, false, Reporter)), Codes.UnknownArrangement, "no arrangement 0");

        ChartOperationStep[] steps = [new GenerateFhpRangeStep(new ChordStepSpan(Lead, null, At(8), At(16))), new GenerateFingeringsStep(Lead, ChordNamingStyle.Eof)];
        var results = Enumerable.Range(0, 2).Select(_ =>
        {
            var clone = ChartProjectCloner.Clone(f.Project);
            var plan = ChartOperationRegistry.Default.Plan(clone, steps, out var rejection);
            Assert.True(plan is not null, rejection?.Reason);
            plan!.Action.Execute();
            return (plan.Changes, State(clone));
        }).ToList();
        Assert.Equal(results[0], results[1]);
    }

    /// <summary>Lead's levels by value: notes, chords, anchors, hand shapes and every template's frets, fingers and name.</summary>
    private static string State(ChartProject project)
    {
        var lead = project.Arrangements[0];
        return string.Join("#", lead.Levels.Select(l => string.Join("|",
                   string.Join(";", l.Notes.Select(n => $"{n.Position.BeatId}.{n.Position.Fraction.Numerator}/{n.Position.Fraction.Denominator}:{n.StringIndex}:{n.Fret}:{n.Sustain.BeatId}")),
                   string.Join(";", l.Chords.Select(c => $"{c.Position.BeatId}:{c.TemplateId}")),
                   string.Join(";", l.Anchors.OrderBy(a => a.Position).Select(a => $"{a.Position.BeatId}.{a.Position.Fraction.Numerator}/{a.Position.Fraction.Denominator}:{a.Fret}:{a.Width}")),
                   string.Join(";", l.HandShapes.Select(h => $"{h.Position.BeatId}-{h.EndPosition.BeatId}:{h.TemplateId}")))))
               + "#" + string.Join(";", lead.ChordTemplates.Select(t =>
                   $"{t.Id}:{t.Name}:{string.Join(",", t.Frets.OrderBy(x => x.Key))}:{string.Join(",", t.Fingers.OrderBy(x => x.Key))}"));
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
