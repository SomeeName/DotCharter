using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using DotCharter.Presentation.Contracts.Editor;
using DotCharter.UI.Controls;
using DotCharter.UI.Views.Editor;

namespace DotCharter.Tests.Perf;

internal static class ShapesPanelCards
{
    /// <summary>The cards on show. A strip container waiting in the list's recycle pool keeps its card visuals: those do not count.</summary>
    internal static IEnumerable<Border> Realized(Control view) =>
        view.GetVisualDescendants().OfType<Border>()
            .Where(b => b.Name == "ShapeCard" && b.DataContext is IShapePanelRow && b.IsEffectivelyVisible);

    internal static Border Card(ShapesPanelView view, IShapePanelRow row)
    {
        HeadlessSettle.Settle(TopLevel.GetTopLevel(view)!);
        var list = view.RowsList;
        var strips = list.Items.Cast<ShapeCardStrip>().ToList();
        var index = strips.FindIndex(s => s.Cards.Any(r => ReferenceEquals(r, row)));
        Assert.True(index >= 0, "the row is absent from the Shapes catalogue");
        list.ScrollIntoView(index);
        HeadlessSettle.Settle(TopLevel.GetTopLevel(view)!);
        var card = Realized(view).Single(c => ReferenceEquals(c.DataContext, row));
        card.BringIntoView(new Rect(0, 0, card.Bounds.Width, Math.Min(card.Bounds.Height, view.Scroll.Viewport.Height)));
        HeadlessSettle.Settle(TopLevel.GetTopLevel(view)!);
        return Realized(view).Single(c => ReferenceEquals(c.DataContext, row));
    }

    internal static void ForEach(ShapesPanelView view, Action<Border> check)
    {
        var offset = view.Scroll.Offset;
        foreach (var row in view.RowsList.SourceRows?.ToArray() ?? []) check(Card(view, row));
        view.Scroll.Offset = offset;
        HeadlessSettle.Settle(TopLevel.GetTopLevel(view)!);
    }
}
