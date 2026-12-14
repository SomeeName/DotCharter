using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using DotCharter.UI.Views.Editor.InspectorV3;

namespace DotCharter.Tests.Perf;

/// <summary>
///     The v3 rail's pin, as the design places it: at the end of the side dock's top row, at the foot of the side dock's
///     slim column (layouts C and D), and nowhere on the bottom dock.
/// </summary>
[Collection("HeadlessUI")]
public sealed class InspectorV3RailUiPerfSmokeTests
{
    [Theory]
    [InlineData(InspectorV3RailMode.Slim, true, true)]
    [InlineData(InspectorV3RailMode.Top, true, true)]
    [InlineData(InspectorV3RailMode.Slim, false, false)]
    public async Task ThePin_ShowsOnTheSideDockOnly_AtTheFootOfTheSlimColumn(InspectorV3RailMode mode, bool side, bool shown) =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var rail = new InspectorV3RailView { IsSide = side, Mode = mode };
            var row = rail.IsRow;
            var window = new Window
            {
                Width = 460, Height = 795,
                Content = new Panel { Children = { rail } }
            };
            rail.HorizontalAlignment = row ? Avalonia.Layout.HorizontalAlignment.Stretch : Avalonia.Layout.HorizontalAlignment.Left;
            rail.VerticalAlignment = row ? Avalonia.Layout.VerticalAlignment.Top : Avalonia.Layout.VerticalAlignment.Stretch;
            window.Show();
            try
            {
                window.UpdateLayout();
                var pin = rail.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "RailPin");
                Assert.Equal(shown, pin.IsEffectivelyVisible);
                if (!shown) return;
                Assert.True(pin.Bounds is { Width: > 1, Height: > 1 }, $"the pin measured {pin.Bounds}");
                var at = pin.TranslatePoint(new Point(pin.Bounds.Width, pin.Bounds.Height), rail)!.Value;
                // The far end, inside the rail's padding (2 px across the top row, 4 px down the column).
                var gap = row ? rail.Bounds.Width - at.X : rail.Bounds.Height - at.Y;
                Assert.InRange(gap, 0, 4);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
}
