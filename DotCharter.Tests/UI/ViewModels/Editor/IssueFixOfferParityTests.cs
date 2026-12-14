using DotCharter.Services.Editing.ChordShapes;
using DotCharter.UI.ViewModels.Editor.Inspector;

namespace DotCharter.Tests.UI.ViewModels.Editor;

/// <summary>
///     #1870: the detail card's Fix button (<see cref="IssueFixViewModel.HasFix" />) shows exactly when the fix check the
///     row's Fix and the Auto-fixable chip read (<see cref="IssueFixPlanner.CanOffer" />) finds one. D12's closing fog had a
///     fix the menu could apply but never showed.
/// </summary>
public sealed class IssueFixOfferParityTests
{
    [Fact]
    public void D12_ClosingFog_ShowsItsFix_AndApplyingItClearsTheFinding()
    {
        var project = FogProject();
        var finding = Assert.Single(Validate(project), i => i.MessageKey == ShowlightFixes.ClosingFogKey);
        var history = new HistoryService(new FakeAppLogger());
        var vm = new IssueFixViewModel(history, FakeLocalization.English(), FixedChordNamingPolicy.Default);

        vm.Offer(finding, project.Arrangements[0], null, project.Beats, project);

        Assert.True(IssueFixPlanner.CanOffer(FixedChordNamingPolicy.Default, finding, project.Arrangements[0], null, project.Beats, project));
        Assert.True(vm.HasFix);
        Assert.Contains("fog", vm.DefaultLabel, StringComparison.OrdinalIgnoreCase);
        vm.ApplyDefaultCommand.Execute(null);
        Assert.DoesNotContain(Validate(project), i => i.MessageKey == ShowlightFixes.ClosingFogKey);
        Assert.False(vm.HasFix);
        history.Undo();
        Assert.Contains(Validate(project), i => i.MessageKey == ShowlightFixes.ClosingFogKey);
    }

    [Fact]
    public void EveryFindingOfAChart_ShowsAFixExactlyWhenTheCheckFindsOne()
    {
        var project = FogProject();
        var arrangement = project.Arrangements[0];
        var level = arrangement.Levels[0];
        arrangement.StartingTone = "Clean";
        arrangement.ToneChanges.Add(new ToneChange { Position = new FractionalPosition(3), ToneName = "Clean" });
        level.Notes.Add(new GuitarNote { Position = new FractionalPosition(2), Fret = 5 });
        level.HandShapes.Add(new HandShape { Position = new FractionalPosition(1), EndPosition = new FractionalPosition(4) });
        level.HandShapes.Add(new HandShape { Position = new FractionalPosition(3), EndPosition = new FractionalPosition(5) });
        var vm = new IssueFixViewModel(new HistoryService(new FakeAppLogger()), FakeLocalization.English(), FixedChordNamingPolicy.Default);

        var findings = Validate(project);
        Assert.True(findings.Count >= 3);
        foreach (var finding in findings)
        {
            var owner = arrangement.Levels.FirstOrDefault(l => finding.HandShape is { } h && l.HandShapes.Contains(h)
                                                               || finding.Note is { } n && l.Notes.Contains(n));
            vm.Offer(finding, arrangement, owner, project.Beats, project);
            Assert.Equal(IssueFixPlanner.CanOffer(FixedChordNamingPolicy.Default, finding, arrangement, owner, project.Beats, project), vm.HasFix);
        }
    }

    [Fact]
    public void D84_TheCardOffersTheJoin_AndApplyingItClearsTheFinding()
    {
        var project = FogProject();
        var arrangement = project.Arrangements[0];
        arrangement.Levels[0].Notes.Add(new GuitarNote { Position = new FractionalPosition(3), Fret = 5 });
        arrangement.EventPoints.Add(new EventPoint { Position = new FractionalPosition(0), Phrase = "noguitar", Section = "noguitar" });
        arrangement.EventPoints.Add(new EventPoint { Position = new FractionalPosition(1), Phrase = "noguitar", Section = "noguitar" });
        arrangement.EventPoints.Add(new EventPoint { Position = new FractionalPosition(3), Phrase = "verse", Section = "verse" });
        var finding = Assert.Single(Validate(project), i => i.Type == ArrangementIssueType.NoGuitarSectionSplit);
        var history = new HistoryService(new FakeAppLogger());
        var vm = new IssueFixViewModel(history, FakeLocalization.English(), FixedChordNamingPolicy.Default);

        vm.Offer(finding, arrangement, arrangement.Levels[0], project.Beats, project);

        Assert.True(vm.HasFix);
        Assert.Contains("noguitar", vm.DefaultLabel, StringComparison.OrdinalIgnoreCase);
        vm.ApplyDefaultCommand.Execute(null);
        Assert.DoesNotContain(Validate(project), i => i.Type == ArrangementIssueType.NoGuitarSectionSplit);
        history.Undo();
        Assert.Contains(Validate(project), i => i.Type == ArrangementIssueType.NoGuitarSectionSplit);
    }

    private static ChartProject FogProject()
    {
        var project = new ChartProject();
        for (var i = 0; i < 12; i++) project.Beats.Add(new BeatMarker { Time = i * 500 });
        var arrangement = new Arrangement();
        arrangement.Levels.Add(new ChartLevel());
        project.Arrangements.Add(arrangement);
        project.Showlights.Add(new Showlight { Type = "FOG_GREEN", Position = new FractionalPosition(2) });
        project.Showlights.Add(new Showlight { Type = "FOG_BLUE", Position = new FractionalPosition(6) });
        project.Showlights.Add(new Showlight { Type = "BEAMS_OFF", Position = new FractionalPosition(1) });
        return project;
    }

    private static List<ArrangementIssue> Validate(ChartProject project) =>
        [.. new ArrangementValidationService(new FakeAppLogger()).Validate(project.Arrangements[0], project.Beats, 5000, project)];
}
