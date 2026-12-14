using DotCharter.Services.Editing;
using DotCharter.Services.Editing.Arrangements;
using DotCharter.Services.Editing.Fingering;
using DotCharter.Services.Editing.FretAnchors;
using DotCharter.Services.Editing.Maintenance;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Editing.Quality;
using DotCharter.Tests.Services.Editing.Validation;
using static DotCharter.Tests.Services.Editing.Proposals.ChartProposalFixture;
using Codes = DotCharter.Services.Editing.Proposals.ChartProposalRejectionCodes;

namespace DotCharter.Tests.Services.Editing.Proposals;

/// <summary>
///     #1292: the project-level steps. Annotations, bookmarks, ignored findings, arrangement settings, and adding and
///     deleting an arrangement, each through the editor's own action. Each is held, writes nothing while it waits,
///     applies as one undo step that one undo takes back, and is refused with its own code when it cannot run.
/// </summary>
public sealed class ProjectStepProposalTests
{
    private static readonly ChartArrangementTarget Lead = new(0, "Lead");
    private static readonly ChartQualityReporter Reporter = new(new ArrangementValidationService(new FakeAppLogger()));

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
            var verdict = Propose(steps);
            Assert.True(verdict.IsHeld, string.Join("; ", verdict.Rejections.Select(x => $"{x.Code}: {x.Reason}")));
            Assert.Equal(before, State(Project));

            Assert.Equal(ChartProposalApplyResult.Applied, Host.Apply(verdict.Proposal!.Id, Project, History));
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

    private static Rig Clean()
    {
        var f = new ChartProposalFixture();
        CopyEditsStepProposalTests.MakeLeadClean(f);
        return new Rig(f.Project);
    }

    private static Rig WithSecondArrangement()
    {
        var rig = Clean();
        var rhythm = ChartProjectCloner.CloneArrangement(rig.Project.Arrangements[0]);
        rhythm.Name = "Rhythm";
        rhythm.ArrangementType = ArrangementType.Rhythm;
        rig.Project.Arrangements.Add(rhythm);
        return rig;
    }

    [Fact]
    public void Annotations_AddEditResolveDelete_AsThePanelDoes()
    {
        var rig = Clean();
        var project = rig.Project;
        project.Annotations.Add(new ChartAnnotation { TimeMs = 1000, Text = "first" });

        rig.HoldApplyUndo(new AddAnnotationStep(500, "  check the bend  ", ChartAnnotationKind.Reminder));
        // The panel's AddAnnotationAction keeps the list in time order and the text trimmed.
        Assert.Equal(["check the bend", "first"], project.Annotations.Select(a => a.Text));
        Assert.Equal(ChartAnnotationKind.Reminder, project.Annotations[0].Kind);

        var fresh = Clean();
        fresh.Project.Annotations.Add(new ChartAnnotation { TimeMs = 1000, Text = "first" });
        fresh.HoldApplyUndo(new EditAnnotationStep(0, "second", ChartAnnotationKind.Mark));
        Assert.Equal(("second", ChartAnnotationKind.Mark), (fresh.Project.Annotations[0].Text, fresh.Project.Annotations[0].Kind));

        fresh = Clean();
        fresh.Project.Annotations.Add(new ChartAnnotation { TimeMs = 1000, Text = "first" });
        fresh.HoldApplyUndo(new ResolveAnnotationStep(0, true));
        Assert.True(fresh.Project.Annotations[0].Resolved);

        fresh = Clean();
        fresh.Project.Annotations.Add(new ChartAnnotation { TimeMs = 1000, Text = "first" });
        fresh.HoldApplyUndo(new DeleteAnnotationStep(0));
        Assert.Empty(fresh.Project.Annotations);
    }

    [Fact]
    public void Annotations_AreRefused_WithTheirCodes()
    {
        var rig = Clean();
        rig.Project.Annotations.Add(new ChartAnnotation { TimeMs = 1000, Text = "first", Resolved = true });

        AssertRejected(rig.Propose(new AddAnnotationStep(500, " ", ChartAnnotationKind.Note)), Codes.NameInvalid);
        AssertRejected(rig.Propose(new AddAnnotationStep(-1, "x", ChartAnnotationKind.Note)), Codes.Malformed);
        AssertRejected(rig.Propose(new EditAnnotationStep(3, "x", null)), Codes.UnknownAnnotation);
        AssertRejected(rig.Propose(new EditAnnotationStep(0, "first", ChartAnnotationKind.Note)), Codes.NoChange);
        AssertRejected(rig.Propose(new ResolveAnnotationStep(0, true)), Codes.NoChange);
        AssertRejected(rig.Propose(new DeleteAnnotationStep(-1)), Codes.UnknownAnnotation);
        Assert.Empty(rig.History.GetUndoSteps());
    }

    [Fact]
    public void Bookmarks_SetAndClear_AsEditBookmarksDoes()
    {
        var rig = Clean();
        rig.HoldApplyUndo(new SetBookmarkStep(3, 1500));
        Assert.Equal((3, 1500.0), (rig.Project.Bookmarks.Single().Index, rig.Project.Bookmarks.Single().Time));

        var clear = Clean();
        clear.Project.Bookmarks.Add(new Bookmark { Index = 2, Time = 700 });
        clear.HoldApplyUndo(new ClearBookmarkStep(2));
        Assert.Empty(clear.Project.Bookmarks);

        AssertRejected(clear.Propose(new SetBookmarkStep(SetBookmarkAction.SlotCount, 10)), Codes.BookmarkSlot);
        AssertRejected(clear.Propose(new ClearBookmarkStep(5)), Codes.NoChange);
        AssertRejected(rig.Propose(new SetBookmarkStep(3, 1500)), Codes.NoChange);
    }

    [Fact]
    public void IgnoreFinding_IgnoresAWarning_AsTheIssuesTabDoes_AndUnignoreListsItAgain()
    {
        var project = HandShapeGapFixTests.HeldChord();
        var warning = Reporter.Build(project).Findings.First(f => f.Rule is { } rule && FindingIgnores.IsIgnorable(rule) && f.TimeMs is not null);
        var ms = Math.Round(warning.TimeMs!.Value, 1);
        var rig = new Rig(project);

        rig.HoldApplyUndo(new IgnoreFindingStep(Lead, warning.Code.ToLowerInvariant(), ms, null, Reporter));
        // The very entry the Issues tab's Ignore writes, so the tab hides it.
        var (_, ignored) = FindingIgnores.Partition([.. Reporter.Build(project).Findings.Select(f => f.Rule).OfType<ArrangementIssue>()], project);
        Assert.Contains(ignored, i => i.Code == warning.Code);
        // The entry says an AI app ignored it, and when, so the Issues tab can show who hid it.
        Assert.All(project.IgnoredFindings, entry =>
        {
            Assert.Equal(IgnoredFindingSource.Mcp, entry.By);
            Assert.NotNull(entry.At);
        });
        AssertRejected(rig.Propose(new IgnoreFindingStep(Lead, warning.Code, ms, null, Reporter)), Codes.NoChange);

        var restore = new Rig(project);
        restore.HoldApplyUndo(new UnignoreFindingStep(Lead, warning.Code, ms, null, Reporter));
        Assert.Empty(project.IgnoredFindings);
        AssertRejected(restore.Propose(new UnignoreFindingStep(Lead, warning.Code, ms, null, Reporter)), Codes.NoChange);
        AssertRejected(restore.Propose(new IgnoreFindingStep(Lead, warning.Code, ms + 250, null, Reporter)), Codes.UnknownFinding);
        AssertRejected(restore.Propose(new IgnoreFindingStep(new(0, "Bass"), warning.Code, ms, null, Reporter)), Codes.UnknownArrangement);
    }

    [Fact]
    public void IgnoreFinding_RefusesAnError()
    {
        var project = HandShapeGapFixTests.HeldChord();
        var errors = Reporter.Build(project).Findings.Where(f => f.Rule is { } rule && !FindingIgnores.IsIgnorable(rule) && f.TimeMs is not null).ToList();
        if (errors.Count == 0)
        {
            // HeldChord carries no error of its own: a level whose note sits on a string past the arrangement's has one.
            project.Arrangements[0].Levels[0].Notes.Add(new GuitarNote { Position = At(1), StringIndex = 9, Fret = 3 });
            errors = [.. Reporter.Build(project).Findings.Where(f => f.Rule is { } rule && !FindingIgnores.IsIgnorable(rule) && f.TimeMs is not null)];
        }

        var first = Assert.IsType<QualityFinding>(errors.FirstOrDefault());
        AssertRejected(new Rig(project).Propose(new IgnoreFindingStep(Lead, first.Code, Math.Round(first.TimeMs!.Value, 1), null, Reporter)),
            Codes.NotIgnorable);
    }

    [Fact]
    public void SetArrangementSettings_WritesWhatTheDialogWrites()
    {
        var rig = Clean();
        var lead = rig.Project.Arrangements[0];
        // The dialog's own path on a copy: its opening fields with the same edits, through ArrangementSettingsEdit.Apply.
        var dialog = ChartProjectCloner.CloneArrangement(lead);
        ArrangementSettingsEdit.Apply(dialog, ArrangementSettingsEdit.Fields(dialog) with
        {
            Name = "Lead 2",
            Capo = 2,
            CentOffset = -50,
            Subtype = ArrangementSubtype.Bonus,
            TuningPresetTouched = true,
            TuningPreset = "Drop D",
            TuningSteps = [-2, 0, 0, 0, 0, 0]
        });

        rig.HoldApplyUndo(new SetArrangementSettingsStep(Lead,
            new ArrangementSettingsChange("Lead 2", null, ArrangementSubtype.Bonus, 2, -50, [-2, 0, 0, 0, 0, 0])));

        Assert.Equal(Settings(dialog), Settings(lead));
        Assert.Equal("E_DROP_D", lead.TuningType);
    }

    [Fact]
    public void SetArrangementSettings_IsRefused_WithItsCodes()
    {
        var rig = Clean();
        // The fixture's Lead states its tuning only in letters; the dialog writes the offsets too, so give them first.
        for (var i = 0; i < 6; i++) rig.Project.Arrangements[0].TuningPitches.Add(new TuningOffset(0));
        ArrangementSettingsChange none = new(null, null, null, null, null, null);
        AssertRejected(rig.Propose(new SetArrangementSettingsStep(Lead, none with { Capo = 25 })), Codes.SettingRange);
        AssertRejected(rig.Propose(new SetArrangementSettingsStep(Lead, none with { CentOffset = 1300 })), Codes.SettingRange);
        AssertRejected(rig.Propose(new SetArrangementSettingsStep(Lead, none with { Tuning = [] })), Codes.SettingRange);
        AssertRejected(rig.Propose(new SetArrangementSettingsStep(Lead, none with { Name = " " })), Codes.NameInvalid);
        AssertRejected(rig.Propose(new SetArrangementSettingsStep(Lead, none with { Type = ArrangementType.Vocal })), Codes.Malformed);
        AssertRejected(rig.Propose(new SetArrangementSettingsStep(Lead, none with { Name = "Lead" })), Codes.NoChange);
        AssertRejected(rig.Propose(new SetArrangementSettingsStep(Lead, none with { Tuning = [0] })), Codes.StringRange);
        AssertRejected(rig.Propose(new SetArrangementSettingsStep(new(0, "Bass"), none with { Capo = 1 })), Codes.UnknownArrangement);
    }

    [Fact]
    public void AddArrangement_AddsTheDialogsNewArrangement_AtTheEnd()
    {
        var rig = Clean();
        var expected = ArrangementSettingsEdit.NewArrangement(1);
        ArrangementSettingsEdit.Apply(expected, ArrangementSettingsEdit.Fields(expected) with { Type = ArrangementType.Bass, Subtype = ArrangementSubtype.Bonus });

        rig.HoldApplyUndo(new AddArrangementStep(new ArrangementSettingsChange(null, ArrangementType.Bass, ArrangementSubtype.Bonus, null, null, null)));

        Assert.Equal(2, rig.Project.Arrangements.Count);
        Assert.Equal(Settings(expected), Settings(rig.Project.Arrangements[1]));
        Assert.Equal("Arrangement 2", rig.Project.Arrangements[1].Name);
        AssertRejected(rig.Propose(new AddArrangementStep(new ArrangementSettingsChange(null, null, null, -1, null, null))), Codes.SettingRange);
    }

    [Fact]
    public void DeleteArrangement_RemovesIt_AsTheMenuDoes_AndNeverTheLast()
    {
        var rig = WithSecondArrangement();
        var rhythm = rig.Project.Arrangements[1];
        var expected = ChartProjectCloner.Clone(rig.Project, retainIdentities: true);
        Assert.True(ChartGenerationMaintenance.RemoveArrangement(expected, 0));

        rig.HoldApplyUndo(new DeleteArrangementStep(Lead));

        Assert.Equal(expected.Arrangements.Select(Settings), rig.Project.Arrangements.Select(Settings));
        Assert.Same(rhythm, rig.Project.Arrangements[0]);
        AssertRejected(rig.Propose(new DeleteArrangementStep(new(0, "Rhythm"))), Codes.LastArrangement);
        AssertRejected(Clean().Propose(new DeleteArrangementStep(Lead)), Codes.LastArrangement);
        AssertRejected(rig.Propose(new DeleteArrangementStep(new(4, "Rhythm"))), Codes.UnknownArrangement);
    }

    [Fact]
    public void TheProjectSteps_AreOnTheList_WithTheirRefusals()
    {
        var listed = ChartOperationRegistry.Default.Describe().ToDictionary(i => i.Op);
        foreach (var (op, code) in new[]
                 {
                     (AddAnnotationStep.Name, Codes.NameInvalid), (EditAnnotationStep.Name, Codes.UnknownAnnotation),
                     (ResolveAnnotationStep.Name, Codes.UnknownAnnotation), (DeleteAnnotationStep.Name, Codes.UnknownAnnotation),
                     (SetBookmarkStep.Name, Codes.BookmarkSlot), (ClearBookmarkStep.Name, Codes.BookmarkSlot),
                     (IgnoreFindingStep.Name, Codes.NotIgnorable), (UnignoreFindingStep.Name, Codes.UnknownFinding),
                     (SetArrangementSettingsStep.Name, Codes.SettingRange), (AddArrangementStep.Name, Codes.SettingRange),
                     (DeleteArrangementStep.Name, Codes.LastArrangement)
                 })
        {
            Assert.Contains(code, listed[op].Refusals);
        }
    }

    private static string Settings(Arrangement a) =>
        $"{a.Name}|{a.ArrangementType}|{a.Subtype}|{a.Capo}|{a.CentOffset}|{a.StringCount}|{a.TuningType}|{string.Join(",", a.Tuning)}|"
        + string.Join(",", a.TuningPitches.Select(t => t.Step)) + $"|{a.Levels.Count}";

    /// <summary>What these steps change, by value: annotations, bookmarks, ignored findings and each arrangement's settings.</summary>
    private static string State(ChartProject project) => string.Join("#",
        string.Join(";", project.Annotations.Select(a => $"{a.TimeMs}:{a.Text}:{a.Kind}:{a.Resolved}")),
        string.Join(";", project.Bookmarks.Select(b => $"{b.Index}:{b.Time}")),
        string.Join(";", project.IgnoredFindings.Select(i => $"{i.Code}:{i.Message}:{i.Subject}")),
        string.Join(";", project.Arrangements.Select(Settings)));

    private static void AssertRejected(ChartProposalVerdict verdict, string code)
    {
        Assert.False(verdict.IsHeld, "the proposal was held");
        Assert.Equal(code, verdict.Rejections.Single().Code);
    }
}
