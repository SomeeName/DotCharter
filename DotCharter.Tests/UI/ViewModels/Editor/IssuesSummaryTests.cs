using DotCharter.Services.Editing.Quality;
using DotCharter.Tests.Presentation.Dialogs;
using DotCharter.UI.ViewModels.Editor.Inspector;

namespace DotCharter.Tests.UI.ViewModels.Editor;

/// <summary>
///     The Issues area's summary: folded until opened, then a chip per code with its count and a line per song
///     section; a chip filters the list to its code (and again shows every code); a sample spot is the earliest finding;
///     and the counts are the ones <c>get_findings</c> with <c>summary</c> gives over MCP.
/// </summary>
public sealed class IssuesSummaryTests
{
    // Notes on beats 1, 2, 3 (verse) and 9, 10, 11 (chorus); 500 ms a beat.
    private static readonly int[] NoteBeats = [1, 2, 3, 9, 10, 11];

    [Fact]
    public void Summary_IsFoldedByDefault_AndCountsPerCodeAndPerSectionWhenOpened()
    {
        var (_, vm, v3) = Create();
        vm.RecomputeIssues();

        Assert.False(v3.IsSummaryOpen);
        Assert.Empty(v3.SummaryChips);
        Assert.Empty(v3.SummarySections);

        v3.IsSummaryOpen = true;

        Assert.Equal([("I43", 4), (Other.GetCode(), 2)], v3.SummaryChips.OrderByDescending(c => c.Count).Select(c => (c.Code, c.Count)));
        Assert.Equal(vm.Items.Count, v3.SummaryChips.Sum(c => c.Count));
        Assert.Equal(["verse", "chorus"], v3.SummarySections.Select(s => s.Name));
        Assert.Equal(["3", "3"], v3.SummarySections.Select(s => s.Count));
        Assert.Contains("I43 Issues_Row_GroupCount(3)", v3.SummarySections[1].Codes, StringComparison.Ordinal);
        Assert.DoesNotContain(v3.SummaryChips, c => c.IsOn);
    }

    [Fact]
    public void SampleSpot_IsTheEarliestFindingOfTheCodeAndOfTheSection()
    {
        var (_, vm, v3) = Create();
        vm.RecomputeIssues();
        v3.IsSummaryOpen = true;

        var chip = v3.SummaryChips.Single(c => c.Code == "I43");
        Assert.Equal(500, Assert.IsType<ArrangementIssue>(chip.First).TimeMs);
        Assert.Equal(4500, Assert.IsType<ArrangementIssue>(v3.SummarySections[1].First).TimeMs);
        Assert.StartsWith("InspectorV3_Issues_SummarySpot(", chip.FirstText, StringComparison.Ordinal);

        v3.JumpToSpotCommand.Execute(chip.First);

        Assert.Same(chip.First, vm.IssueDetail.Issue);
    }

    [Fact]
    public void PickingAChip_FiltersTheListToThatCode_AndAgainShowsEveryCode()
    {
        var (_, vm, v3) = Create();
        vm.RecomputeIssues();
        v3.IsSummaryOpen = true;
        var all = v3.Lines.Count(l => l.IsFinding);
        Assert.Equal(6, all);

        var chip = v3.SummaryChips.Single(c => c.Code == Other.GetCode());
        v3.PickCodeCommand.Execute(chip);

        Assert.Equal(Other.GetCode(), v3.CodeFilter);
        Assert.All(v3.Lines.Where(l => l.IsFinding), l => Assert.Equal(Other.GetCode(), l.Code));
        Assert.Equal(2, v3.Lines.Count(l => l.IsFinding));
        Assert.True(v3.SummaryChips.Single(c => c.Code == Other.GetCode()).IsOn);
        // The chips keep counting every code while one is picked.
        Assert.Equal(2, v3.SummaryChips.Count);

        v3.PickCodeCommand.Execute(v3.SummaryChips.Single(c => c.Code == Other.GetCode()));

        Assert.Equal("", v3.CodeFilter);
        Assert.Equal(all, v3.Lines.Count(l => l.IsFinding));
    }

    [Fact]
    public void ACodeTheScopeNoLongerHas_IsNotLeftPicked()
    {
        var (harness, vm, v3) = Create();
        vm.RecomputeIssues();
        v3.IsSummaryOpen = true;
        v3.PickCodeCommand.Execute(v3.SummaryChips.Single(c => c.Code == Other.GetCode()));

        // The whole-project check has no such finding: the list must not stay empty behind a chip nobody can see.
        v3.IsProject = true;

        Assert.Equal("", v3.CodeFilter);
        Assert.Equal(v3.Lines.Count(l => l.IsFinding), v3.ProjectFindings.Items.Count);
        Assert.NotNull(harness);
    }

    [Fact]
    public void Counts_AreTheSharedSummarys_SoMcpAndTheTabAgree()
    {
        var (harness, vm, v3) = Create();
        vm.RecomputeIssues();
        v3.IsSummaryOpen = true;
        var beats = harness.State.Beats;
        var found = vm.Items.Select(i => new SummaryFinding(i.Code, false, "", i.TimeMs, TimelineMath.PositionFromMs(i.TimeMs!.Value, beats))).ToList();
        var sections = harness.Project.Arrangements[0].EventPoints.Select(e => (e.Position, e.Section, "")).ToList();

        var shared = FindingSummary.Build(found, sections);

        Assert.Equal(shared.ByCode.Select(c => (c.Code, c.Count)), v3.SummaryChips.Select(c => (c.Code, c.Count)));
        Assert.Equal(shared.BySection.Select(s => s.Count.ToString()), v3.SummarySections.Select(s => s.Count));
    }

    private static readonly ArrangementIssueType Other = Enum.GetValues<ArrangementIssueType>().First(t =>
        t != ArrangementIssueType.FingerChangeDuringSlide && t.GetSeverity() == ArrangementIssueSeverity.Warning && !DlcBuilderAlsoChecks.Covers(t.GetCode()));

    private static (ChartEditHarness Harness, InspectorIssuesViewModel Vm, IssuesV3ViewModel V3) Create()
    {
        var harness = new ChartEditHarness();
        var arrangement = harness.Project.Arrangements[0];
        arrangement.EventPoints.Add(new EventPoint { Position = new FractionalPosition(0), Section = "verse" });
        arrangement.EventPoints.Add(new EventPoint { Position = new FractionalPosition(8), Section = "chorus" });
        var level = arrangement.Levels[0];
        foreach (var beat in NoteBeats)
            level.Notes.Add(new GuitarNote { Position = new FractionalPosition(beat), StringIndex = 1, Fret = 5 });
        var maintenance = RecordingProxy.Create<DotCharter.Services.Editing.Maintenance.ITestMaintenance>().Proxy;
        var readiness = new ExportReadinessViewModel(harness.State, new CheckpointsViewModelTests.FakeDocumentService(),
            harness.Transport, harness.Editor, FakeLocalization.KeysOnly(), maintenance,
            new DotCharter.Presentation.Dialogs.DialogsSlot(), new FakeAppLogger(),
            new ChartQualityReporter(new ArrangementValidationService(new FakeAppLogger())),
            new DotCharter.Tests.Infrastructure.TestUiDispatcher());
        var vm = new InspectorIssuesViewModel(harness.State, harness.Editor, new Findings(), maintenance, readiness,
            harness.History, FakeLocalization.KeysOnly(), new GatedInlineDispatcher(), new FakeAppLogger())
        {
            OffThread = work => Task.FromResult(work())
        };
        return (harness, vm, vm.V3);
    }

    /// <summary>An I43 on the notes of beats 1, 9, 10 and 11, another warning on those of beats 2 and 3 (each sentence differs, so each is a line).</summary>
    private sealed class Findings : IArrangementValidationService
    {
        public IReadOnlyList<ArrangementIssue> Validate(Arrangement? arrangement, IList<BeatMarker> beats,
            double? totalAudioLengthMs = null, ChartProject? project = null)
        {
            var notes = arrangement!.Levels[0].Notes;
            return
            [
                .. notes.Select((n, i) => new ArrangementIssue(NoteBeats[i] is 2 or 3 ? Other : ArrangementIssueType.FingerChangeDuringSlide, $"Finding {i + 1}",
                    NoteBeats[i] * 500.0, Note: n))
            ];
        }
    }
}
