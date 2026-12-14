using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;
using DotCharter.Presentation.Contracts.Editor;
using DotCharter.Presentation.Screens.Editor.InspectorV2;
using DotCharter.Services.Parsing.Rscp;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.Views.Editor;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Tests.Perf.InspectorCapture;

/// <summary>
///     #1543's review captures: the v3 Chord shapes and Issues areas over a real project with long lists, the first line
///     current and the list scrolled to its end, on the bottom dock (600x524, 1160x770) and the side dock (460x795). The
///     list's own scroller moves when the area has one, else the area's. Opt-in: <c>DOTCHARTER_INSPECTOR_V3_CAPTURE=1</c>,
///     <c>DOTCHARTER_UI_SWEEP_DUMP=1</c> and <c>DOTCHARTER_INSPECTOR_V3_PROJECT</c> (a .dcproj; it is copied first and
///     never written). The PNGs land in <c>DOTCHARTER_INSPECTOR_CAPTURE_OUT</c> as <c>&lt;area&gt;-&lt;dock&gt;-&lt;W&gt;x&lt;H&gt;.png</c>.
/// </summary>
[Collection("HeadlessUI")]
public sealed class InspectorV3StickyColumnsCaptureUiPerfSmokeTests
{
    private static bool Enabled =>
        Environment.GetEnvironmentVariable("DOTCHARTER_INSPECTOR_V3_CAPTURE") == "1" && UiSweepRunner.CaptureEnabled;

    [Fact]
    public async Task CaptureTheListAreas_ScrolledToTheirEnd() =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            Assert.SkipUnless(Enabled, "review capture; set DOTCHARTER_INSPECTOR_V3_CAPTURE=1, DOTCHARTER_UI_SWEEP_DUMP=1 and DOTCHARTER_INSPECTOR_V3_PROJECT");
            var source = Environment.GetEnvironmentVariable("DOTCHARTER_INSPECTOR_V3_PROJECT") ?? "";
            Assert.SkipUnless(File.Exists(source), $"no project at '{source}'");
            var copy = Path.Combine(Path.GetTempPath(), "dc-v3-capture-" + Guid.NewGuid().ToString("N"), "project.dcproj");
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(source, copy);
            var project = new RscpChartSerializer().Load(copy);

            var services = InspectorCaptureFixture.Services;
            var state = services.GetRequiredService<ProjectState>();
            var vm = InspectorCaptureFixture.Inspector;
            var layouts = vm.SoundV2.Layouts;
            var (oldProject, oldArrangement) = (state.ActiveProject, state.ActiveArrangement);
            var restoreLayouts = InspectorCaptureFixture.KeepDockLayouts(layouts);
            try
            {
                var arrangement = project.Arrangements.OrderByDescending(a => a.ChordTemplates.Count).First();
                LengthenLists(arrangement);
                state.ActiveProject = project;
                state.ActiveArrangement = arrangement;
                vm.Issues.RefreshIssues();
                HeadlessIssuePass.Await(vm.Issues);
                foreach (var (dock, width, height) in ((InspectorDock, double, double)[])
                         [(InspectorDock.Bottom, 600, 524), (InspectorDock.Bottom, 1160, 770), (InspectorDock.Side, 460, 795)])
                {
                    foreach (var area in (string[])["shapes", "issues"]) Capture(vm, dock, width, height, area);
                }
            }
            finally
            {
                vm.SelectedTabIndex = 0;
                restoreLayouts();
                state.ActiveProject = oldProject;
                state.ActiveArrangement = oldArrangement;
            }
        }, CancellationToken.None);

    /// <summary>
    ///     Long lists on the copy, as the owner's songs have them: shapes up to 45 (two-string grips no other shape has) and
    ///     70 fretted notes each moved out of a new anchor's reach (each pair of fret and range its own finding), so the Issues list runs past 60 findings.
    /// </summary>
    private static void LengthenLists(Arrangement arrangement)
    {
        var id = arrangement.ChordTemplates.Count == 0 ? 0 : arrangement.ChordTemplates.Max(t => t.Id) + 1;
        for (var k = 0; arrangement.ChordTemplates.Count < 45; k++)
        {
            arrangement.ChordTemplates.Add(new ChordTemplate
            {
                Id = id + k,
                Frets = new Dictionary<int, int> { [3] = 3 + (k % 15), [4] = 5 + (k % 15) + (k / 15) }
            });
        }

        var level = arrangement.Levels.OrderByDescending(l => l.Notes.Count).First();
        var notes = level.Notes.Where(n => n.Fret > 0).DistinctBy(n => n.Position).Take(70).ToList();
        var anchors = level.Anchors.Where(a => notes.All(n => n.Position != a.Position)).ToList();
        for (var i = 0; i < notes.Count; i++)
        {
            var fret = 1 + (i % 15);
            anchors.Add(new FretAnchor(notes[i].Position, fret));
            notes[i].Fret = fret + 5 + (i / 15);
        }

        level.Anchors.Clear();
        foreach (var anchor in anchors.Order()) level.Anchors.Add(anchor);
    }

    private static void Capture(InspectorViewModel vm, InspectorDock dock, double width, double height, string area)
    {
        var layouts = vm.SoundV2.Layouts;
        var view = new InspectorView { DataContext = vm };
        var window = InspectorCaptureFixture.NewWindow(width, height, view);
        try
        {
            layouts.SetDock(dock);
            layouts.Selected = layouts.Options.First(o => o.Key == "A");
            window.Show();
            vm.SelectedTabIndex = area == "shapes" ? InspectorViewModel.ChordShapesTabIndex : InspectorViewModel.IssuesTabIndex;
            HeadlessSettle.Settle(window);
            var (name, prefix) = area == "shapes" ? ("ShapesV3", "V3Shapes") : ("IssuesV3", "V3Issues");
            var shown = window.GetVisualDescendants().OfType<UserControl>().Single(c => c.IsEffectivelyVisible && c.Name == name);
            if (shown.DataContext is IShapePanelScreen { Rows.Count: > 0 } screen) screen.CurrentRow = screen.Rows[0];
            if (area == "issues") vm.Issues.V3.Current = vm.Issues.V3.Lines.FirstOrDefault(l => l.IsFinding);
            HeadlessSettle.Settle(window);

            var scrollers = shown.GetVisualDescendants().OfType<ScrollViewer>().ToList();
            var list = scrollers.FirstOrDefault(s => s.Name == prefix + "ListScroll" && s.VerticalScrollBarVisibility != ScrollBarVisibility.Disabled)
                       ?? scrollers.Single(s => s.Name == prefix + "Scroll");
            for (var i = 0; i < 6; i++)
            {
                list.Offset = new Vector(0, Math.Max(0, list.Extent.Height - list.Viewport.Height));
                HeadlessSettle.Settle(window);
            }

            var lines = area == "shapes" ? ((IShapePanelScreen)shown.DataContext!).Rows.Count : vm.Issues.V3.Lines.Count(l => l.IsFinding);
            Directory.CreateDirectory(InspectorCaptureFixture.OutputDirectory);
            File.AppendAllText(Path.Combine(InspectorCaptureFixture.OutputDirectory, "captures.txt"),
                $"{area} {dock} {width}x{height}: {lines} lines, scrolled {list.Name} to {list.Offset.Y:0} of {list.Extent.Height:0}{Environment.NewLine}");
            InspectorCaptureFixture.Save(window, "", $"{area}-{dock.ToString().ToLowerInvariant()}-{width}x{height}");
        }
        finally
        {
            window.Close();
        }
    }
}
