using System.Globalization;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using DotCharter.Presentation.Contracts.Editor;
using DotCharter.Presentation.Fakes.Editor;
using DotCharter.UI.Controls.InspectorV3;
using DotCharter.UI.Views.Editor.InspectorV3;

namespace DotCharter.Tests.Perf;

/// <summary>
///     The v3 Chord area (InspectorV3ShapesView) on the fake shapes screen: built, attached and laid out. From 500 px of
///     inner width the current shape's detail stands in its own card beside the list; narrower but tall, the same card
///     stands under the list; else it opens under the current line. Either way its board measures non-zero, and a line clicked becomes the current shape.
/// </summary>
[Collection("HeadlessUI")]
public sealed class InspectorV3ShapesUiPerfSmokeTests
{
    [Theory]
    [InlineData(600, 524, true, true)]
    [InlineData(860, 760, true, true)]
    [InlineData(460, 795, false, true)]
    [InlineData(380, 440, false, false)]
    public async Task TheDetail_StandsBesideTheListWhenWide_UnderTheListWhenTall_AndUnderTheCurrentLineOtherwise(int width, int height, bool beside,
        bool inCard) =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var screen = FakeShapePanelScreen.Default();
            var view = new InspectorV3ShapesView { DataContext = screen };
            var window = new Window { Width = width, Height = height, Content = view };
            window.Show();
            try
            {
                window.UpdateLayout();
                view.Place();
                window.UpdateLayout();
                Assert.Equal(beside, view.IsBeside);
                var board = view.Detail.GetVisualDescendants().OfType<InspectorV3Board>().Single();
                Assert.True(board.Bounds is { Width: > 1, Height: > 1 }, $"the board measured {board.Bounds} at {width}x{height}");
                var host = view.Detail.FindAncestorOfType<ContentControl>();
                Assert.Equal(inCard ? "V3ShapesBesideHost" : "V3ShapeInlineHost", host?.Name);

                var rows = view.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("li")).ToList();
                Assert.True(rows.Count > 2, $"only {rows.Count} lines");
                rows[2].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Same(rows[2].DataContext, screen.CurrentRow);
                view.Place();
                window.UpdateLayout();
                if (!inCard) Assert.Same(view.Detail, rows[2].GetVisualParent()!.GetVisualDescendants().OfType<ContentControl>().Single(c => c.Name == "V3ShapeInlineHost").Content);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);

    [Fact]
    public async Task TheDetail_MovesToTheCard_EvenWhenItsRowLeftTheListWithoutLettingGo() =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var view = new InspectorV3ShapesView { DataContext = FakeShapePanelScreen.Default() };
            var window = new Window { Width = 900, Height = 800, Content = view };
            view.Width = 380;
            view.Height = 440;
            window.Show();
            try
            {
                window.UpdateLayout();
                view.Place();
                window.UpdateLayout();
                var held = view.Detail.FindAncestorOfType<ContentControl>();
                Assert.Equal("V3ShapeInlineHost", held?.Name);
                // The list drops the row that holds the detail: it is no longer a visual descendant of the list.
                var container = held!.GetVisualAncestors().Single(a => a.GetVisualParent() is Panel panel && panel.GetVisualAncestors().OfType<ItemsControl>().Any());
                ((Panel)container.GetVisualParent()!).Children.Remove((Control)container);
                Assert.DoesNotContain(held, view.FindControl<ItemsControl>("V3ShapesRows")!.GetVisualDescendants());
                view.Width = 860;
                view.Height = 760;
                window.UpdateLayout();
                view.Place();
                window.UpdateLayout();
                Assert.True(view.IsBeside);
                Assert.Equal("V3ShapesBesideHost", view.Detail.FindAncestorOfType<ContentControl>()?.Name);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);

    [Fact]
    public async Task TheTabs_PickAllOrNeedsAttention() =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            IShapePanelScreen screen = FakeShapePanelScreen.Default();
            var view = new InspectorV3ShapesView { DataContext = screen };
            var window = new Window { Width = 600, Height = 524, Content = view };
            window.Show();
            try
            {
                window.UpdateLayout();
                // The wording comes from the view's own format strings (the resx), so any language reads the same counts.
                string Format(string name, int count) => string.Format(CultureInfo.CurrentCulture, view.FindControl<TextBlock>(name)!.Text!, count);
                var attention = screen.Rows.Count(r => r.HasIssue);
                Assert.True(attention > 0, "the fixture has no shape that needs attention");
                Assert.Equal(Format("V3ShapesAllFormat", screen.Rows.Count), view.FindControl<Button>("V3ShapesAll")!.Content);
                Assert.Equal(Format("V3ShapesAttentionFormat", attention), view.FindControl<Button>("V3ShapesAttention")!.Content);
                view.FindControl<Button>("V3ShapesAttention")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.True(screen.ShowAttentionOnly);
                Assert.Equal(Format("V3ShapesAttentionFormat", attention), view.FindControl<Button>("V3ShapesAttention")!.Content);
                view.FindControl<Button>("V3ShapesAll")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.False(screen.ShowAttentionOnly);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
}
