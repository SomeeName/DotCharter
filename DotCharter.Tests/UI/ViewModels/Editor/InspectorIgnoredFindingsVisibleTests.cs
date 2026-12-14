using DotCharter.Services.Editing.Proposals;
using DotCharter.Services.Editing.Quality;
using DotCharter.Tests.Presentation.Dialogs;
using DotCharter.Presentation.Screens.Editor.Inspector;
using DotCharter.UI.ViewModels.Editor.Inspector;

namespace DotCharter.Tests.UI.ViewModels.Editor;

/// <summary>
///     Ignored findings stay visible: the v3 Issues area counts them on its Ignored chip, an ignored line says who
///     ignored it and when, export readiness warns about ignored findings DLC Builder still reports (I43), and a chart
///     proposal's row spells out every step that would ignore a finding, however many steps come before it.
/// </summary>
public sealed class InspectorIgnoredFindingsVisibleTests
{
    private const int Slides = 6;
    private static readonly DateTimeOffset When = new(2026, 12, 10, 13, 2, 0, TimeSpan.Zero);

    [Fact]
    public void IgnoredFindings_StayCounted_AndSayWhoIgnoredThemAndWhen()
    {
        var (harness, vm, v3) = Create();
        vm.RecomputeIssues();

        IgnoreSlides(vm);

        Assert.Equal(Slides, vm.IgnoredIssueCount);
        Assert.Equal(Slides, v3.IgnoredCount);
        Assert.Equal("InspectorV3_Issues_IgnoredChip(6)", v3.IgnoredCaption);
        Assert.All(harness.Project.IgnoredFindings, entry => Assert.Equal((IgnoredFindingSource.Charter, (DateTimeOffset?)When), (entry.By, entry.At)));
        // Hidden from the All chip, listed under the Ignored chip with who and when.
        Assert.DoesNotContain(v3.Lines, l => l.IsFinding && l.Code == "I43");
        v3.Chip = IssueChip.Ignored;
        var ignored = v3.Lines.Where(l => l.IsFinding).ToList();
        Assert.NotEmpty(ignored);
        Assert.All(ignored, l => Assert.StartsWith("InspectorV3_Issues_IgnoredByCharter · ", l.IgnoredBy, StringComparison.Ordinal));
    }

    [Fact]
    public void IgnoredByMcp_SaysSo_AndAnOlderEntrySaysItIsNotRecorded()
    {
        var (harness, vm, v3) = Create();
        vm.RecomputeIssues();
        var slides = vm.Items.Where(i => i.Type == ArrangementIssueType.FingerChangeDuringSlide).ToList();
        harness.Project.IgnoredFindings.Add(FindingIgnores.EntryFor(slides[0], harness.Project, IgnoredFindingSource.Mcp, When));
        harness.Project.IgnoredFindings.Add(FindingIgnores.EntryFor(slides[1], harness.Project));
        vm.RecomputeIssues();

        v3.Chip = IssueChip.Ignored;

        var lines = v3.Lines.Where(l => l.IsFinding).Select(l => l.IgnoredBy).ToList();
        Assert.Contains(lines, text => text.StartsWith("InspectorV3_Issues_IgnoredByMcp · ", StringComparison.Ordinal));
        Assert.Contains("InspectorV3_Issues_IgnoredByUnknown", lines);
    }

    [Fact]
    public void ExportReadiness_WarnsAboutIgnoredFindingsDlcBuilderStillReports()
    {
        var (_, vm, _) = Create();
        vm.RecomputeIssues();
        Assert.False(vm.HasDlcBuilderIgnored);

        // Another warning ignored: DLC Builder does not check it, so nothing to warn about.
        vm.IgnoreIssue(vm.Items.First(i => i.Type != ArrangementIssueType.FingerChangeDuringSlide));
        Assert.Equal(1, vm.IgnoredIssueCount);
        Assert.False(vm.HasDlcBuilderIgnored);

        IgnoreSlides(vm);

        Assert.True(vm.HasDlcBuilderIgnored);
        Assert.Equal([("I43", Slides)], vm.DlcBuilderIgnored);
        Assert.Equal("Inspector_Issues_DlcBuilderIgnoredMany(6, I43)", vm.DlcBuilderIgnoredText);
    }

    [Fact]
    public void ProposalSummary_ListsEveryIgnoreFindingStep_EvenPastTheShownSteps()
    {
        var lead = new ChartArrangementTarget(0, "Lead");
        var reporter = new ChartQualityReporter(new ArrangementValidationService(new FakeAppLogger()));
        List<ChartOperationStep> steps = [.. Enumerable.Range(0, ChartOperationProposalText.ShownInRow + 2).Select(_ => (ChartOperationStep)new GenerateFhpStep(lead))];
        steps.Add(new IgnoreFindingStep(lead, "I43", 1234.5, null, reporter));

        var text = ChartOperationProposalText.Short(steps, FakeLocalization.KeysOnly(), []);

        var lines = text.Split(Environment.NewLine);
        Assert.Contains(lines, l => l.StartsWith("Proposals_Step_IgnoreFinding(I43, ", StringComparison.Ordinal) && l.EndsWith(", Lead)", StringComparison.Ordinal));
        // The five shown, the ignore, and the two others counted.
        Assert.Equal(ChartOperationProposalText.ShownInRow + 2, lines.Length);
        Assert.Equal("Proposals_Step_More(2)", lines[^1]);
    }

    private static void IgnoreSlides(InspectorIssuesViewModel vm)
    {
        foreach (var slide in vm.Items.Where(i => i.Type == ArrangementIssueType.FingerChangeDuringSlide).ToList()) vm.IgnoreIssue(slide);
    }

    private static (ChartEditHarness Harness, InspectorIssuesViewModel Vm, IssuesV3ViewModel V3) Create()
    {
        var harness = new ChartEditHarness();
        var level = harness.Project.Arrangements[0].Levels[0];
        for (var i = 0; i < Slides; i++)
            level.Notes.Add(new GuitarNote { Position = new FractionalPosition(i * 2), StringIndex = 1, Fret = 5, SlideTo = 7 });
        var maintenance = RecordingProxy.Create<DotCharter.Services.Editing.Maintenance.ITestMaintenance>().Proxy;
        var readiness = new ExportReadinessViewModel(harness.State, new CheckpointsViewModelTests.FakeDocumentService(),
            harness.Transport, harness.Editor, FakeLocalization.KeysOnly(),
            RecordingProxy.Create<DotCharter.Services.Editing.Maintenance.ITestMaintenance>().Proxy,
            new DotCharter.Presentation.Dialogs.DialogsSlot(), new FakeAppLogger(),
            new ChartQualityReporter(new ArrangementValidationService(new FakeAppLogger())),
            new DotCharter.Tests.Infrastructure.TestUiDispatcher());
        var vm = new InspectorIssuesViewModel(harness.State, harness.Editor, new SlidesAndOneWarning(), maintenance, readiness,
            harness.History, FakeLocalization.KeysOnly(), new GatedInlineDispatcher(), new FakeAppLogger())
        {
            OffThread = work => Task.FromResult(work()),
            Clock = new FixedClock(When)
        };
        return (harness, vm, vm.V3);
    }

    /// <summary>An I43 on every slide note (each its own line: the sentences differ), and one warning of a rule DLC Builder does not check on the first note.</summary>
    private sealed class SlidesAndOneWarning : IArrangementValidationService
    {
        private static readonly ArrangementIssueType Other = Enum.GetValues<ArrangementIssueType>().First(t =>
            t != ArrangementIssueType.FingerChangeDuringSlide && t.GetSeverity() == ArrangementIssueSeverity.Warning && !DlcBuilderAlsoChecks.Covers(t.GetCode()));

        public IReadOnlyList<ArrangementIssue> Validate(Arrangement? arrangement, IList<BeatMarker> beats,
            double? totalAudioLengthMs = null, ChartProject? project = null)
        {
            var notes = arrangement!.Levels[0].Notes;
            List<ArrangementIssue> issues = [new(Other, "another warning", 0, Note: notes[0])];
            issues.AddRange(notes.Select((n, i) => new ArrangementIssue(ArrangementIssueType.FingerChangeDuringSlide, $"Finger changes during slide {i + 1}", i * 500.0, Note: n)));
            return issues;
        }
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
