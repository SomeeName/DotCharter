using Avalonia.Controls;
using Avalonia.VisualTree;
using DotCharter.Presentation.Screens.Editor.InspectorV2;
using DotCharter.Tests.Perf.InspectorCapture;
using DotCharter.UI;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.ViewModels.Editor.Inspector;
using DotCharter.UI.Views.Editor;
using DotCharter.UI.Views.Editor.InspectorV3;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Tests.Perf;

/// <summary>
///     #1870: in the real inspector, a fixable finding's detail card on the Issues tab shows its Fix button, laid out with
///     a size, and pressing it removes the finding. D12 (no closing fog change) had a fix the menu could apply but the
///     card never drew the button. The Auto-fixable chip keeps exactly the findings whose card offers a Fix.
/// </summary>
[Collection("HeadlessUI")]
public sealed class IssueDetailFixButtonUiPerfSmokeTests
{
    [Fact]
    public async Task D12sDetailCard_ShowsItsFix_AndPressingItRemovesTheFinding() =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var services = App.Services ?? throw new InvalidOperationException("the headless app session did not boot.");
            var state = services.GetRequiredService<ProjectState>();
            var vm = services.GetRequiredService<InspectorViewModel>();
            var previousProject = state.ActiveProject;
            var previousArrangement = state.ActiveArrangement;
            var previousTab = vm.SelectedTabIndex;
            var layouts = vm.SoundV2.Layouts;
            var restoreLayouts = InspectorCaptureFixture.KeepDockLayouts(layouts);
            Window? window = null;
            try
            {
                var project = FogProject();
                state.ActiveProject = project;
                state.ActiveArrangement = project.Arrangements[0];
                layouts.SetDock(InspectorDock.Side);
                layouts.Selected = layouts.Options.First(o => o.Key == "A");
                var view = new InspectorView { DataContext = vm };
                window = NarrowWidthLayout.NewWindow(380, 820, view);
                window.Show();
                vm.SelectedTabIndex = InspectorViewModel.IssuesTabIndex;
                vm.IssuesSections.Open(IssuesSection.Findings);
                HeadlessIssuePass.Refresh(vm);
                var v3 = vm.Issues.V3;
                v3.Rebuild();
                HeadlessSettle.Settle(window);

                // The chip keeps exactly the findings whose card offers a Fix, D12 among them.
                v3.Chip = IssueChip.AutoFixable;
                var fixable = v3.Lines.Where(l => l.IsFinding).ToList();
                Assert.Contains(fixable, l => l.Code == "D12");
                Assert.All(fixable, l => Assert.True(l.Row?.HasFix == true || l.Project != null, $"{l.Code} is under Auto-fixable without a fix"));
                v3.Chip = IssueChip.All;

                var line = v3.Lines.Single(l => l.Code == "D12");
                v3.SelectCommand.Execute(line);
                HeadlessSettle.Settle(window);
                var detail = window.GetVisualDescendants().OfType<InspectorV3IssueDetailView>().Single(d => d.IsEffectivelyVisible);
                var fix = detail.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "V3IssueFix");
                Assert.True(fix.IsEffectivelyVisible, "D12's detail card hides its Fix button.");
                Assert.True(fix.Bounds is { Width: > 1, Height: > 1 }, $"the Fix button laid out as {fix.Bounds}.");
                Assert.Equal(vm.Issues.IssueFix.DefaultLabel, fix.Content);

                Assert.True(fix.Command?.CanExecute(fix.CommandParameter));
                fix.Command!.Execute(fix.CommandParameter);
                HeadlessIssuePass.Refresh(vm);
                v3.Rebuild();
                HeadlessSettle.Settle(window);
                Assert.DoesNotContain(v3.Lines, l => l.Code == "D12");
            }
            finally
            {
                vm.Issues.IssueFix.Offer(null, null, null);
                vm.SelectedTabIndex = previousTab;
                restoreLayouts();
                window?.Close();
                state.ActiveProject = previousProject;
                state.ActiveArrangement = previousArrangement;
            }
        }, CancellationToken.None);

    /// <summary>A chart whose fog ends blue at the song end, with green earlier: D12 asks for a closing fog change.</summary>
    private static ChartProject FogProject()
    {
        var project = new ChartProject();
        for (var i = 0; i < 12; i++) project.Beats.Add(new BeatMarker { Time = i * 500, Bpm = 120 });
        var arrangement = new Arrangement { Name = "Lead" };
        var level = new ChartLevel();
        level.Notes.Add(new GuitarNote { Position = new FractionalPosition(2), Fret = 5 });
        arrangement.Levels.Add(level);
        project.Arrangements.Add(arrangement);
        project.Showlights.Add(new Showlight { Type = "FOG_GREEN", Position = new FractionalPosition(2) });
        project.Showlights.Add(new Showlight { Type = "FOG_BLUE", Position = new FractionalPosition(6) });
        project.Showlights.Add(new Showlight { Type = "BEAMS_OFF", Position = new FractionalPosition(1) });
        return project;
    }
}
