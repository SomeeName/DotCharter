using DotCharter.Tests.Services.Editing.Validation;
using DotCharter.UI.ViewModels.Editor.Inspector;
using DotCharter.Services.Editing.ChordShapes;

namespace DotCharter.Tests.UI.ViewModels.Editor;

/// <summary>
///     #1067: the D15 fix button and its tip name the gap the way the finding does, from the user's
///     minimum note distance setting, instead of a fixed "32nd note".
/// </summary>
public sealed class IssueFixTrimToGapLabelTests
{
    private static List<ArrangementIssue> Validate(ChartProject project, AppConfig config) =>
    [
        .. new ArrangementValidationService(new FakeAppLogger(),
                ArrangementValidationService.DefaultRules(new FakeConfigurationService { AppConfig = config }))
            .Validate(project.Arrangements[0], project.Beats, null)
    ];

    [Theory]
    [InlineData(MinNoteDistanceMode.MeasureFraction, 16, "1/16 measure")]
    [InlineData(MinNoteDistanceMode.BeatFraction, 8, "1/8 beat")]
    public void TheHandShapeFix_NamesTheConfiguredGap(MinNoteDistanceMode mode, int divisor, string gap)
    {
        var project = HandShapeGapFixTests.HeldChord();
        var arr = project.Arrangements[0];
        var config = new AppConfig { MinNoteDistanceMode = mode, MinNoteDistanceDivisor = divisor };
        var issue = Assert.Single(Validate(project, config), i => i.Type == ArrangementIssueType.HandShapeGap);
        var vm = new IssueFixViewModel(new HistoryService(new FakeAppLogger()), FakeLocalization.English(), FixedChordNamingPolicy.Default);

        vm.Offer(issue, arr, arr.Levels[0], project.Beats, project);

        Assert.True(vm.HasFix);
        Assert.Equal($"End it {gap} before the next note", vm.DefaultLabel);
        Assert.Contains($"ends {gap} before the next note or chord", vm.DefaultTip);
        Assert.DoesNotContain("32nd", vm.DefaultLabel + vm.DefaultTip);
    }
}
