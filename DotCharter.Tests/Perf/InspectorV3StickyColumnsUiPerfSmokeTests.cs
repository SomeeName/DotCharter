using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DotCharter.Presentation.Contracts.Editor;
using DotCharter.Presentation.Screens.Editor.InspectorV2;
using DotCharter.Services.Editing.Selection;
using DotCharter.Tests.Perf.InspectorCapture;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.Views.Editor;
using DotCharter.UI.Views.Editor.InspectorV3;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Tests.Perf;

/// <summary>
///     #1543, the v3 Inspector's list and detail areas in the real Inspector over a chart with long lists (45 extra chord
///     shapes, and the seeded chart's findings): while the detail stands in its card, the area itself does not scroll;
///     the list scrolls on its own under what sits above it (the search box and verbs, the export box and the chips),
///     and the detail card stays in view after the list is scrolled to its end. A wheel notch over the list scrolls the
///     list; over the detail it scrolls the detail only when the detail is taller than its card. When the detail opens
///     under its line instead, the area has exactly one scroller. No area ever nests one up-and-down scroller in
///     another, which is what let the wheel get stuck.
/// </summary>
[Collection("HeadlessUI")]
public sealed class InspectorV3StickyColumnsUiPerfSmokeTests
{
    private const int ExtraShapes = 45;

    public static TheoryData<string, InspectorDock, double, double> Columns()
    {
        var cases = new TheoryData<string, InspectorDock, double, double>();
        foreach (var area in (string[])["shapes", "issues"])
        {
            cases.Add(area, InspectorDock.Bottom, 600, 524);
            cases.Add(area, InspectorDock.Bottom, 1160, 770);
            cases.Add(area, InspectorDock.Side, 460, 795);
        }
        return cases;
    }

    [Theory]
    [MemberData(nameof(Columns))]
    public async Task AfterTheListIsScrolledToItsEnd_TheDetailAndTheListHeaderAreStillInView(string area, InspectorDock dock, double width, double height) =>
        await InArea(area, dock, width, height, (shown, prefix, window) =>
        {
            Assert.Equal(dock == InspectorDock.Bottom, IsBeside(shown));
            var body = Named<ScrollViewer>(shown, prefix + "Scroll");
            var list = Named<ScrollViewer>(shown, prefix + "ListScroll");
            var top = Named<Control>(shown, prefix + "ListTop");
            var card = Named<Border>(shown, prefix + "DetailCard");
            Assert.True(card.IsEffectivelyVisible, $"the {area} detail card is hidden at {width}x{height}");
            Assert.True(list.Extent.Height > list.Viewport.Height + 40,
                $"the {area} list does not overflow (extent {list.Extent.Height}, viewport {list.Viewport.Height})");

            // A virtualizing list learns its true height as it realizes lines, so its end can move once; go there again until it stays.
            for (var i = 0; i < 6 && Math.Abs(list.Offset.Y - (list.Extent.Height - list.Viewport.Height)) >= 1; i++)
            {
                list.Offset = new Vector(0, list.Extent.Height - list.Viewport.Height);
                HeadlessSettle.Settle(window);
            }

            Assert.True(Math.Abs(list.Offset.Y - (list.Extent.Height - list.Viewport.Height)) < 1,
                $"the {area} list stands at {list.Offset.Y}, not at its end {list.Extent.Height - list.Viewport.Height}");
            Assert.True(body.Offset.Y == 0 && body.Extent.Height <= body.Viewport.Height + 0.5,
                $"the {area} area itself scrolls (offset {body.Offset.Y}, extent {body.Extent.Height}, viewport {body.Viewport.Height})");
            AssertInside(card, body, $"the {area} detail card");
            AssertInside(top, body, $"what sits above the {area} list");
            var listTop = list.TranslatePoint(default, body)!.Value.Y;
            Assert.True(top.TranslatePoint(new Point(0, top.Bounds.Height), body)!.Value.Y <= listTop + 0.5,
                $"what sits above the {area} list overlaps the list");
            AssertNoNestedScrollers(shown);
        });

    [Theory]
    [InlineData("shapes")]
    [InlineData("issues")]
    public async Task AWheelNotch_OverTheList_ScrollsTheList_AndOverTheDetail_OnlyWhenItOverflows(string area) =>
        await InArea(area, InspectorDock.Bottom, 600, 524, (shown, prefix, window) =>
        {
            var body = Named<ScrollViewer>(shown, prefix + "Scroll");
            var list = Named<ScrollViewer>(shown, prefix + "ListScroll");
            var detail = Named<ScrollViewer>(shown, prefix + "DetailScroll");
            Assert.Equal(0, list.Offset.Y);

            window.MouseWheel(Centre(list, window), new Vector(0, -1));
            HeadlessSettle.Settle(window);
            Assert.True(list.Offset.Y > 0, $"a wheel notch over the {area} list did not scroll it");
            Assert.Equal(0, body.Offset.Y);
            // Every further notch moves on: nothing puts the list back where it was (the wheel never sticks).
            for (var notch = 0; notch < 12; notch++)
            {
                var before = list.Offset.Y;
                window.MouseWheel(Centre(list, window), new Vector(0, -1));
                HeadlessSettle.Settle(window);
                Assert.True(list.Offset.Y > before, $"wheel notch {notch + 2} over the {area} list left it at {list.Offset.Y} (was {before})");
            }

            var listOffset = list.Offset.Y;
            var overflows = detail.Extent.Height > detail.Viewport.Height + 0.5;
            window.MouseWheel(Centre(detail, window), new Vector(0, -1));
            HeadlessSettle.Settle(window);
            Assert.Equal(overflows, detail.Offset.Y > 0);
            Assert.Equal(listOffset, list.Offset.Y);
            Assert.Equal(0, body.Offset.Y);
        });

    [Theory]
    [InlineData("shapes")]
    [InlineData("issues")]
    public async Task UnderItsLine_TheAreaHasExactlyOneScroller_AndTheWheelMovesIt(string area) =>
        await InArea(area, InspectorDock.Side, 460, 440, (shown, prefix, window) =>
        {
            Assert.False(IsBeside(shown));
            Assert.False(Named<Border>(shown, prefix + "DetailCard").IsEffectivelyVisible, $"the {area} detail card shows on a short side dock");
            var scrollers = VerticalScrollers(shown);
            var body = Assert.Single(scrollers);
            Assert.Equal(prefix + "Scroll", body.Name);
            Assert.True(body.Extent.Height > body.Viewport.Height, $"the {area} area does not overflow at 460x440");

            var list = Named<ScrollViewer>(shown, prefix + "ListScroll");
            window.MouseWheel(list.TranslatePoint(new Point(list.Bounds.Width / 2, 20), window)!.Value, new Vector(0, -1));
            HeadlessSettle.Settle(window);
            Assert.True(body.Offset.Y > 0, $"a wheel notch over the {area} list did not scroll the area");
        });

    [Fact]
    public async Task OnAShortBottomDock_TheIssuesHeadFolds_AndTakesAtMostAThirdOfThePanel() =>
        await InArea("issues", InspectorDock.Bottom, 600, 524, (shown, prefix, window) =>
        {
            var issues = Assert.IsType<InspectorV3IssuesView>(shown);
            Assert.True(issues.IsCompact, $"the Issues head is not folded on a {shown.Bounds.Height} px panel");
            var top = Named<Control>(shown, prefix + "ListTop");
            Assert.True(top.Bounds.Height <= shown.Bounds.Height * 0.3,
                $"what sits above the Issues list is {top.Bounds.Height} px of a {shown.Bounds.Height} px panel");
            Assert.False(Named<Control>(shown, prefix + "Export").IsVisible, "the whole export box shows on a short panel");
            var chips = Named<WrapPanel>(shown, prefix + "Chips");
            var chip = chips.Children.OfType<Button>().First(b => b.IsVisible);
            Assert.True(chips.Bounds.Height < chip.Bounds.Height * 1.5, $"the chips take {chips.Bounds.Height} px, more than one row of {chip.Bounds.Height}");

            // A badge opens the whole box.
            var badge = Named<Button>(shown, prefix + "BlockedBadge");
            Assert.True(badge.IsEffectivelyVisible, "the export-blocked badge is hidden while the chart has blocking findings");
            window.MouseDown(Centre(badge, window), MouseButton.Left);
            window.MouseUp(Centre(badge, window), MouseButton.Left);
            HeadlessSettle.Settle(window);
            Assert.True(Named<Control>(shown, prefix + "Export").IsEffectivelyVisible, "a badge click did not open the export box");
        });

    [Fact]
    public async Task ANarrowIssuesList_TakesThreeFifths_AndGivesEachMessageTheWholeRow() =>
        await InArea("issues", InspectorDock.Bottom, 600, 524, (shown, prefix, _) =>
        {
            var list = Named<Border>(shown, prefix + "ListCard");
            var card = Named<Border>(shown, prefix + "DetailCard");
            Assert.True(list.Bounds.Width >= card.Bounds.Width * 1.4,
                $"the Issues list is {list.Bounds.Width} px beside a {card.Bounds.Width} px detail, not about 3:2");
            Assert.True(list.Bounds.Width < InspectorV3IssuesView.NarrowListBelow, $"the list is {list.Bounds.Width} px, not narrow at 600 px");

            var rows = shown.GetVisualDescendants().OfType<Button>().Where(b => b.Name == "V3IssueRow" && b.IsEffectivelyVisible).Take(5).ToList();
            Assert.NotEmpty(rows);
            foreach (var row in rows)
            {
                var grid = row.GetVisualDescendants().OfType<Grid>().First();
                var message = row.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "V3IssueMessage");
                var tail = row.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "V3IssueTail");
                var code = grid.ColumnDefinitions[0].ActualWidth;
                Assert.True(message.Bounds.Width >= grid.Bounds.Width - code - grid.ColumnSpacing - 1,
                    $"'{message.Text}' gets {message.Bounds.Width} of a {grid.Bounds.Width} px row");
                Assert.True(tail.Bounds.Top >= message.Bounds.Bottom - 0.5, $"the place '{tail.Text}' stands beside its words, not under them");
            }
        });

    /// <summary>The five list and detail areas, on the dock sizes and the short side dock: never two up-and-down scrollers one in the other.</summary>
    [Theory]
    [InlineData("shapes")]
    [InlineData("issues")]
    [InlineData("song")]
    [InlineData("annotations")]
    [InlineData("riffs")]
    public async Task NoArea_NestsOneUpAndDownScrollerInAnother(string area)
    {
        foreach (var (dock, width, height) in ((InspectorDock, double, double)[])
                 [(InspectorDock.Bottom, 600, 524), (InspectorDock.Bottom, 1160, 770), (InspectorDock.Side, 460, 795), (InspectorDock.Side, 460, 440)])
        {
            await InArea(area, dock, width, height, (shown, _, _) => AssertNoNestedScrollers(shown));
        }
    }

    private static void AssertNoNestedScrollers(Control shown)
    {
        foreach (var scroller in VerticalScrollers(shown))
        {
            var outer = scroller.GetVisualAncestors().TakeWhile(a => !ReferenceEquals(a, shown)).OfType<ScrollViewer>().FirstOrDefault(IsVertical);
            Assert.True(outer is null, $"{scroller.Name} scrolls up and down inside {outer?.Name}, which does too");
        }
    }

    private static List<ScrollViewer> VerticalScrollers(Control shown) =>
        [.. shown.GetVisualDescendants().OfType<ScrollViewer>().Where(s => s.IsEffectivelyVisible && s.TemplatedParent is null && IsVertical(s))];

    private static bool IsVertical(ScrollViewer s) => s.VerticalScrollBarVisibility != ScrollBarVisibility.Disabled;

    private static void AssertInside(Control control, ScrollViewer body, string what)
    {
        var y = control.TranslatePoint(default, body)!.Value.Y;
        Assert.True(control.IsEffectivelyVisible && y >= -0.5 && y + control.Bounds.Height <= body.Bounds.Height + 0.5,
            $"{what} stands at {y}..{y + control.Bounds.Height}, outside the area's 0..{body.Bounds.Height}");
    }

    private static Point Centre(Control control, Window window) =>
        control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;

    private static T Named<T>(Control root, string name) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    private static bool IsBeside(Control shown) => shown switch
    {
        InspectorV3ShapesView shapes => shapes.IsBeside,
        InspectorV3IssuesView issues => issues.IsBeside,
        _ => false
    };

    /// <summary>The real Inspector on <paramref name="dock" /> over the seeded chart with the long lists, showing <paramref name="area" /> with a current line.</summary>
    private static Task InArea(string area, InspectorDock dock, double width, double height, Action<UserControl, string, Window> body) =>
        HeadlessSessionFixture.Dispatch(() =>
        {
            var services = InspectorCaptureFixture.Services;
            var state = services.GetRequiredService<ProjectState>();
            var vm = InspectorCaptureFixture.Inspector;
            var layouts = vm.SoundV2.Layouts;
            var (oldProject, oldArrangement) = (state.ActiveProject, state.ActiveArrangement);
            var restoreLayouts = InspectorCaptureFixture.KeepDockLayouts(layouts);
            var level = InspectorCaptureFixture.Seed(state);
            AddShapes(state.ActiveArrangement!);
            if (area == "riffs") InspectorCaptureFixture.SeedRiffs(vm, services.GetRequiredService<ISelectionService>(), level);
            HeadlessIssuePass.Refresh(vm);
            var view = new InspectorView { DataContext = vm };
            var window = InspectorCaptureFixture.NewWindow(width, height, view);
            try
            {
                layouts.SetDock(dock);
                layouts.Selected = layouts.Options.First(o => o.Key == "A");
                window.Show();
                vm.SelectedTabIndex = area switch
                {
                    "shapes" => InspectorViewModel.ChordShapesTabIndex,
                    "issues" => InspectorViewModel.IssuesTabIndex,
                    "song" => InspectorViewModel.SongTabIndex,
                    "annotations" => 5, // the tab after Issues on the rail (InspectorView.axaml)
                    _ => InspectorViewModel.RiffLibraryTabIndex
                };
                HeadlessSettle.Settle(window);

                var (name, prefix) = area switch
                {
                    "shapes" => ("ShapesV3", "V3Shapes"),
                    "issues" => ("IssuesV3", "V3Issues"),
                    "song" => ("SongV3", "V3Song"),
                    "annotations" => ("AnnotationsV3", "V3Ann"),
                    _ => ("RiffsV3", "V3Riff")
                };
                var shown = window.GetVisualDescendants().OfType<UserControl>().Single(c => c.IsEffectivelyVisible && c.Name == name);
                if (shown.DataContext is IShapePanelScreen screen) screen.CurrentRow = screen.Rows[0];
                if (area == "issues") vm.Issues.V3.Current = vm.Issues.V3.Lines.First(l => l.IsFinding);
                HeadlessSettle.Settle(window);
                body(shown, prefix, window);
            }
            finally
            {
                window.Close();
                vm.SelectedTabIndex = 0;
                restoreLayouts();
                state.ActiveProject = oldProject;
                state.ActiveArrangement = oldArrangement;
            }
        }, CancellationToken.None);

    /// <summary>Two-string shapes with frets no other shape has, so the Chord list runs long.</summary>
    private static void AddShapes(Arrangement arrangement)
    {
        var id = arrangement.ChordTemplates.Max(t => t.Id) + 1;
        for (var k = 0; k < ExtraShapes; k++)
        {
            arrangement.ChordTemplates.Add(new ChordTemplate
            {
                Id = id + k,
                Frets = new Dictionary<int, int> { [3] = 3 + (k % 15), [4] = 5 + (k % 15) + (k / 15) }
            });
        }
    }
}
