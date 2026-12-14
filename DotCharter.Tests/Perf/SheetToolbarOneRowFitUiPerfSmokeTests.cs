using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;
using DotCharter.UI.Controls.Sheet;
using DotCharter.UI.Views.Editor;

namespace DotCharter.Tests.Perf;

/// <summary>
///     The sheet music pane keeps its note-value palette and its page / staves / zoom controls on ONE toolbar row
///     when the pane is wide enough, so the score gets the height (#1194). Before, they sat on two half-empty rows.
///     In a narrow pane the right-hand group wraps under the left one, and no control is clipped or painted over
///     another. Run with <c>DOTCHARTER_HEADLESS_CULTURE</c> set to de-DE and ja-JP as well: the labels are the variable.
/// </summary>
[Collection("HeadlessUI")]
public sealed class SheetToolbarOneRowFitUiPerfSmokeTests
{
    private const double PaneHeight = 400;

    [Fact]
    public Task A_normal_width_pane_puts_every_toolbar_control_on_one_row_and_gives_the_score_the_rest() =>
        HeadlessSessionFixture.Dispatch(() =>
        {
            var (window, view) = Open(900);
            try
            {
                NarrowWidthLayout.Capture(window, "sheet-toolbar-one-row-900");
                var boxes = ToolbarBoxes(view);
                var top = boxes.Max(b => b.Top);
                var bottom = boxes.Min(b => b.Bottom);
                NarrowWidthLayout.Report($"sheet toolbar 900: tops {boxes.Min(b => b.Top):F1}..{top:F1}, bottoms {bottom:F1}..{boxes.Max(b => b.Bottom):F1}");
                Assert.True(top < bottom, $"toolbar controls are not on one row: tops up to {top:F1}, bottoms from {bottom:F1}");
                AssertInsideAndApart(view, boxes);

                var sheet = view.GetVisualDescendants().OfType<SheetMusicView>().Single();
                var toolbarBottom = boxes.Max(b => b.Bottom);
                NarrowWidthLayout.Report($"sheet toolbar 900: score height {sheet.Bounds.Height:F1} of {view.Bounds.Height:F1}, toolbar bottom {toolbarBottom:F1}");
                // One row of 20 px buttons plus the group's border and padding is about 26 px; two rows were ~60.
                Assert.True(toolbarBottom <= 40, $"toolbar takes {toolbarBottom:F1} px, expected one row");
                Assert.True(sheet.Bounds.Height >= view.Bounds.Height - 40,
                    $"score is only {sheet.Bounds.Height:F1} px of a {view.Bounds.Height:F1} px pane");
            }
            finally { window.Close(); }
        }, CancellationToken.None);

    [Theory]
    [InlineData(260)]
    [InlineData(420)]
    public Task A_narrow_pane_wraps_the_right_group_without_clipping_or_overlap(double width) =>
        HeadlessSessionFixture.Dispatch(() =>
        {
            var (window, view) = Open(width);
            try
            {
                NarrowWidthLayout.Capture(window, $"sheet-toolbar-one-row-{width}");
                var boxes = ToolbarBoxes(view);
                AssertInsideAndApart(view, boxes);
                var sheet = view.GetVisualDescendants().OfType<SheetMusicView>().Single();
                var sheetTop = sheet.TranslatePoint(default, view)!.Value.Y;
                Assert.True(boxes.All(b => b.Bottom <= sheetTop + 0.5), "a toolbar control hangs over the score");
                Assert.True(sheet.Bounds.Height > 1, "the score got no height");
            }
            finally { window.Close(); }
        }, CancellationToken.None);

    private static (Window Window, SheetMusicPaneView View) Open(double width)
    {
        var view = new SheetMusicPaneView();
        var window = new Window { Width = width, Height = PaneHeight, Content = view };
        window.Show();
        HeadlessSettle.Settle(window);
        Assert.True(view.Bounds.Width > 1 && view.Bounds.Height > 1, "pane measured empty");
        return (window, view);
    }

    private static List<Rect> ToolbarBoxes(SheetMusicPaneView view)
    {
        var controls = view.GetVisualDescendants().OfType<Control>()
            .Where(c => c is Button or ToggleButton or ComboBox)
            .Where(c => c.IsEffectivelyVisible)
            .Where(c => !c.GetVisualAncestors().Any(a => a is Button or ToggleButton or ComboBox or SheetMusicView))
            .ToList();
        // 7 note values, dotted, triplet, clear; page, staves, zoom out / in / reset.
        Assert.Equal(15, controls.Count);
        var boxes = controls.Select(c => new Rect(c.TranslatePoint(default, view)!.Value, c.Bounds.Size)).ToList();
        Assert.All(boxes, b => Assert.True(b.Width > 1 && b.Height > 1, $"toolbar control measured empty: {b}"));
        return boxes;
    }

    private static void AssertInsideAndApart(SheetMusicPaneView view, List<Rect> boxes)
    {
        foreach (var box in boxes)
            Assert.True(box.Left >= -0.5 && box.Right <= view.Bounds.Width + 0.5, $"control clipped by the pane: {box}");
        for (var i = 0; i < boxes.Count; i++)
        {
            for (var j = i + 1; j < boxes.Count; j++)
                Assert.False(boxes[i].Intersects(boxes[j]), $"toolbar controls overlap: {boxes[i]} / {boxes[j]}");
        }
    }
}
