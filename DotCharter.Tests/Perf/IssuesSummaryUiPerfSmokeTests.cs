using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DotCharter.Presentation.Screens.Editor.InspectorV2;
using DotCharter.Tests.Perf.InspectorCapture;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.ViewModels.Editor.Inspector;
using DotCharter.UI.Views.Editor;
using DotCharter.UI.Views.Editor.InspectorV3;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Tests.Perf;

/// <summary>
///     The Issues area's summary inside the real Inspector, on both docks: folded by default (the list keeps its
///     room), opened it measures non-zero and stays inside the panel, long section names truncate, and a code chip filters
///     the list. With <c>DOTCHARTER_UI_SWEEP_DUMP=1</c> it writes the collapsed and expanded views, the latter also with many
///     codes and long section names, to <c>%TEMP%\dc-1591\</c>.
/// </summary>
[Collection("HeadlessUI")]
public sealed class IssuesSummaryUiPerfSmokeTests
{
    private const string LongName = "An exceedingly long section name that cannot possibly fit the side dock";

    [Theory]
    [InlineData(InspectorDock.Bottom)]
    [InlineData(InspectorDock.Side)]
    public async Task Summary_IsFoldedByDefault_OpensWithinThePanel_AndAChipFiltersTheList(InspectorDock dock) =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var services = InspectorCaptureFixture.Services;
            var state = services.GetRequiredService<ProjectState>();
            var vm = InspectorCaptureFixture.Inspector;
            var layouts = vm.SoundV2.Layouts;
            var (oldProject, oldArrangement) = (state.ActiveProject, state.ActiveArrangement);
            var restoreLayouts = InspectorCaptureFixture.KeepDockLayouts(layouts);
            var level = InspectorCaptureFixture.Seed(state);
            InspectorCaptureFixture.MakeSlideFingerChanges(level);
            var arrangement = state.ActiveArrangement!;
            arrangement.EventPoints.Clear();
            foreach (var (beat, name) in new[] { (0, "Intro"), (20, LongName), (60, "Chorus"), (100, LongName + " (again)") })
                arrangement.EventPoints.Add(new EventPoint { Position = new FractionalPosition(beat), Section = name });
            HeadlessIssuePass.Refresh(vm);
            var v3 = vm.Issues.V3;
            Assert.NotEmpty(vm.Issues.Items);
            var (width, height) = dock == InspectorDock.Bottom ? (600, 524) : (460, 795);
            var view = new InspectorView { DataContext = vm };
            var window = InspectorCaptureFixture.NewWindow(width, height, view);
            try
            {
                layouts.SetDock(dock);
                layouts.Selected = layouts.Options.First(o => o.Key == "A");
                window.Show();
                vm.SelectedTabIndex = InspectorViewModel.IssuesTabIndex;
                HeadlessSettle.Settle(window);
                var area = view.GetVisualDescendants().OfType<InspectorV3IssuesView>().Single();

                Assert.NotEmpty(v3.Lines);
                // Folded: only the toggle shows, and the list keeps its room.
                AssertMeasured(area, "V3IssuesSummaryToggle", dock);
                Assert.DoesNotContain(area.GetVisualDescendants().OfType<Control>(), c => c.Name == "V3IssuesSummary" && c.IsEffectivelyVisible);
                Capture(window, $"collapsed-{dock}");

                area.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "V3IssuesSummaryToggle").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                HeadlessSettle.Settle(window);

                Assert.True(v3.IsSummaryOpen);
                AssertMeasured(area, "V3IssuesSummary", dock);
                AssertMeasured(area, "V3IssuesSummaryChip", dock);
                AssertMeasured(area, "V3IssuesSummarySectionName", dock);
                AssertInside(area, "V3IssuesSummary");
                Assert.All(area.GetVisualDescendants().OfType<TextBlock>().Where(t => t.Name == "V3IssuesSummarySectionName" && t.IsEffectivelyVisible),
                    t => Assert.True(t.Bounds.Width <= area.Bounds.Width, $"a section name measured {t.Bounds.Width} in {area.Bounds.Width}"));
                Capture(window, $"expanded-{dock}");

                // Many codes and long names: a stress view of the same layout (chips added beside the real ones, never kept).
                var real = v3.SummaryChips.Count;
                for (var i = 0; i < 14; i++) v3.SummaryChips.Add(new IssuesSummaryChip($"I{50 + i}", 10 + i, $"I{50 + i} ×{10 + i}", "", null, ""));
                v3.SummarySections.Add(new IssuesSummarySection(LongName + LongName, "123", "I43 ×9, D40 ×5, I50 ×4, I51 ×3, I52 ×2, I53 ×1, I54 ×1", null, ""));
                HeadlessSettle.Settle(window);
                AssertInside(area, "V3IssuesSummary");
                Capture(window, $"expanded-many-{dock}");
                area.GetVisualDescendants().OfType<ScrollViewer>().Single(c => c.Name == "V3IssuesSummaryScroll").ScrollToEnd();
                HeadlessSettle.Settle(window);
                Capture(window, $"expanded-sections-{dock}");
                v3.SummaryChips.Clear();
                v3.IsSummaryOpen = false;
                v3.IsSummaryOpen = true;
                HeadlessSettle.Settle(window);
                Assert.Equal(real, v3.SummaryChips.Count);

                // A chip filters the list to its code.
                var chip = area.GetVisualDescendants().OfType<Button>().First(b => b.Name == "V3IssuesSummaryChip");
                var code = ((IssuesSummaryChip)chip.DataContext!).Code;
                chip.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                HeadlessSettle.Settle(window);
                Assert.Equal(code, v3.CodeFilter);
                Assert.All(v3.Lines.Where(l => l.IsFinding), l => Assert.Equal(code, l.Code));
                chip = area.GetVisualDescendants().OfType<Button>().First(b => b.Name == "V3IssuesSummaryChip" && ((IssuesSummaryChip)b.DataContext!).Code == code);
                chip.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal("", v3.CodeFilter);
            }
            finally
            {
                v3.CodeFilter = "";
                v3.IsSummaryOpen = false;
                window.Close();
                vm.SelectedTabIndex = 0;
                restoreLayouts();
                state.ActiveProject = oldProject;
                state.ActiveArrangement = oldArrangement;
            }
        }, CancellationToken.None);

    private static void AssertMeasured(Control root, string name, InspectorDock dock)
    {
        var shown = root.GetVisualDescendants().OfType<Control>().Where(c => c.Name == name && c.IsEffectivelyVisible).ToList();
        Assert.True(shown.Count > 0, $"no visible {name} on the {dock} dock");
        Assert.All(shown, c => Assert.True(c.Bounds is { Width: > 1, Height: > 1 }, $"{name} measured {c.Bounds} on the {dock} dock"));
    }

    // The named block sits inside the area horizontally: it never pushes the panel wider.
    private static void AssertInside(Control area, string name)
    {
        var block = area.GetVisualDescendants().OfType<Control>().Single(c => c.Name == name);
        var origin = block.TranslatePoint(new Point(0, 0), area)!.Value;
        Assert.True(origin.X >= 0 && origin.X + block.Bounds.Width <= area.Bounds.Width + 0.5, $"{name} spans {origin.X}..{origin.X + block.Bounds.Width} in {area.Bounds.Width}");
    }

    private static void Capture(Window window, string name)
    {
        if (!UiSweepRunner.CaptureEnabled) return;
        var directory = Path.Combine(Path.GetTempPath(), "dc-1591");
        Directory.CreateDirectory(directory);
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        window.UpdateLayout();
        using var frame = window.CaptureRenderedFrame();
        frame?.Save(Path.Combine(directory, $"{name}.png"), new PngBitmapEncoderOptions());
    }
}
