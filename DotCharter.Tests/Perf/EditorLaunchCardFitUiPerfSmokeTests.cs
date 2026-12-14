using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DotCharter.Localization;
using DotCharter.UI.Controls;
using DotCharter.UI.ViewModels.Shell;
using DotCharter.UI.Views.Shell;

namespace DotCharter.Tests.Perf;

/// <summary>
///     The editor's start card (<see cref="EditorLaunchCardView" />) has to fit
///     the chart area it is shown in, however short that area is (#1526).
///     <para>
///         It did not. The card was one vertical StackPanel, which measures its
///         children with unlimited height, so twelve recent projects made it
///         taller than the chart area. The card is centred, so it ran out of
///         the top and the bottom: with the Inspector docked below the chart
///         the Open recent list was cut mid-entry and the rest could not be
///         reached. Now the recent list sits in a scroll viewer that gets
///         whatever height is left after the hint and the buttons.
///     </para>
///     <para>
///         The host here copies the shape of the real one in MainWindow: a
///         grid with the lane-label gutter on the left and the chart cell on
///         the right. The card has no DataContext (the shell's view model
///         cannot be built headless), so the twelve recent projects are put
///         straight into the list.
///     </para>
///     <para>
///         Set <c>DOTCHARTER_UI_SWEEP_DUMP=1</c> and
///         <c>DOTCHARTER_LAUNCH_CARD_CAPTURE_DIR</c> to save one PNG per size.
///     </para>
/// </summary>
[Collection("HeadlessUI")]
public sealed class EditorLaunchCardFitUiPerfSmokeTests
{
    /// <summary>Window width, window height and chart-area height. The first
    /// three are a tall, a normal and a very short chart area (the Inspector
    /// docked below and dragged tall). The last is a 1280x720 window where
    /// the toolbar, ruler and a docked Inspector take 300 px.</summary>
    private static readonly (double W, double H, double Chart)[] Sizes =
        [(1920, 1080, 700), (1920, 1080, 400), (1920, 1080, 250), (1280, 720, 420)];

    private static readonly string[] Cultures = ["en-US", "de-DE", "ja-JP"];

    private const int RecentCount = 12;

    /// <summary>A pixel of rounding is not an overflow.</summary>
    private const double Tolerance = 0.5;

    [Fact]
    public async Task TheStartCard_FitsTheChartArea_AndItsRecentListScrollsToTheLastEntry()
    {
        var offenders = new List<string>();
        var log = new List<string>();

        await HeadlessSessionFixture.Dispatch(() =>
        {
            var restore = LocalizationService.Instance.ConfiguredCulture;
            try
            {
                foreach (var culture in Cultures)
                {
                    LocalizationService.Instance.SetConfiguredCulture(culture);
                    foreach (var size in Sizes)
                        MeasureOnce(culture, size, offenders, log);
                }
            }
            finally
            {
                LocalizationService.Instance.SetConfiguredCulture(restore);
                CultureInfo.CurrentUICulture = LocalizationService.Instance.Culture;
            }
        }, CancellationToken.None);

        foreach (var line in log) Console.WriteLine(line);

        Assert.True(offenders.Count == 0,
            "The editor start card does not fit its chart area:\n  " + string.Join("\n  ", offenders));
    }

    private static void MeasureOnce(
        string culture, (double W, double H, double Chart) size, List<string> offenders, List<string> log)
    {
        var (width, height, chartHeight) = size;
        var tag = $"{culture} {width:0}x{height:0} chart {chartHeight:0}";

        var view = new EditorLaunchCardView();
        var recents = Enumerable.Range(1, RecentCount)
            .Select(i => new RecentProjectItem(
                $"C:/Songs/Project {i:00}.dcproj", $"Recent project {i:00} - a song with a longer name",
                static _ => Task.CompletedTask))
            .ToList();

        // Chrome above the chart (toolbar, ruler, and the Inspector, which
        // here is folded into the same band), then the chart row: the gutter
        // with the lane labels and the chart cell that hosts the card.
        var chart = new Grid
        {
            ColumnDefinitions = [new(TimelineGutterMetrics.Column), new(GridLength.Star)]
        };
        var gutter = new Border();
        chart.Children.Add(gutter);
        Grid.SetColumn(view, 1);
        chart.Children.Add(view);

        var root = new Grid { RowDefinitions = new RowDefinitions($"{height - chartHeight},*") };
        Grid.SetRow(chart, 1);
        root.Children.Add(chart);

        var window = new Window { Width = width, Height = height, Content = root };
        window.Show();
        try
        {
            var list = view.GetLogicalDescendants().OfType<ItemsControl>().First();
            list.ItemsSource = recents;
            root.Measure(new Size(width, height));
            root.Arrange(new Rect(0, 0, width, height));
            window.UpdateLayout();

            var card = view.GetLogicalDescendants().OfType<Border>().First(b => b.Name == "LaunchCardSurface");
            Assert.True(card.Bounds is { Width: > 1, Height: > 1 }, $"{tag}: the card measured {card.Bounds}");

            var chartCell = new Rect(TimelineGutterMetrics.Width, height - chartHeight,
                width - TimelineGutterMetrics.Width, chartHeight);

            var cardRect = BoundsIn(card, root);
            log.Add($"[start card] {tag}: card {cardRect.Width:0}x{cardRect.Height:0} at y {cardRect.Y:0}");
            if (!Inside(cardRect, chartCell))
            {
                offenders.Add($"{tag}: the card spans {Fmt(cardRect)}, outside the chart area {Fmt(chartCell)} " +
                              "(the lane-label gutter counts as outside)");
            }

            // The hint and the three buttons must always show in full.
            var hint = card.GetLogicalDescendants().OfType<TextBlock>().First();
            var verbs = card.FindControl<WrapPanel>("LaunchVerbs") ?? card.GetLogicalDescendants().OfType<WrapPanel>().First();
            foreach (var (name, control) in new (string, Control)[] { ("hint", hint), ("buttons", verbs) })
            {
                var rect = BoundsIn(control, root);
                if (!Inside(rect, chartCell)) offenders.Add($"{tag}: the {name} spans {Fmt(rect)}, outside the chart area");
            }

            var scroller = list.FindAncestorOfType<ScrollViewer>();
            if (scroller is null)
            {
                offenders.Add($"{tag}: the recent list is not inside a scroll viewer, so the entries below the " +
                              "card's bottom edge cannot be reached");
                Capture(window, culture, size);
                return;
            }

            var viewport = BoundsIn(scroller, root);
            if (!Inside(viewport, chartCell))
                offenders.Add($"{tag}: the recent list's viewport spans {Fmt(viewport)}, outside the chart area");

            // The last entry that shows before scrolling must show in full or
            // be clipped by the list itself, never by the chart area.
            var visible = Entries(list).Where(e => BoundsIn(e, root).Intersects(viewport)).ToList();
            if (visible.Count == 0)
                offenders.Add($"{tag}: not one recent entry shows; the list got {viewport.Height:0} px");
            else if (!Inside(BoundsIn(visible[^1], root).Intersect(viewport), chartCell))
                offenders.Add($"{tag}: the last visible recent entry is outside the chart area");

            Capture(window, culture, size);

            scroller.ScrollToEnd();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();

            var last = Entries(list).LastOrDefault();
            if (last is null || list.ItemCount != RecentCount)
            {
                offenders.Add($"{tag}: the list holds {list.ItemCount} entries, expected {RecentCount}");
                return;
            }

            var lastRect = BoundsIn(last, root);
            log.Add($"[start card] {tag}: list viewport {viewport.Height:0} px, last entry after scroll at {Fmt(lastRect)}");
            if (!Inside(lastRect, viewport) || !Inside(lastRect, chartCell))
            {
                offenders.Add($"{tag}: after scrolling to the end the last entry spans {Fmt(lastRect)}, " +
                              $"not inside the list viewport {Fmt(viewport)}");
            }
        }
        finally
        {
            window.Close();
        }
    }

    private static IEnumerable<Control> Entries(ItemsControl list) =>
        list.GetRealizedContainers().Where(c => c.IsVisible);

    private static Rect BoundsIn(Visual visual, Visual root)
    {
        var origin = visual.TranslatePoint(default, root) ?? default;
        return new Rect(origin, visual.Bounds.Size);
    }

    private static bool Inside(Rect inner, Rect outer) =>
        inner.X >= outer.X - Tolerance && inner.Y >= outer.Y - Tolerance &&
        inner.Right <= outer.Right + Tolerance && inner.Bottom <= outer.Bottom + Tolerance;

    private static string Fmt(Rect r) => $"x {r.X:0}..{r.Right:0}, y {r.Y:0}..{r.Bottom:0}";

    private static void Capture(Window window, string culture, (double W, double H, double Chart) size)
    {
        if (!UiSweepRunner.CaptureEnabled) return;
        var directory = Environment.GetEnvironmentVariable("DOTCHARTER_LAUNCH_CARD_CAPTURE_DIR");
        if (string.IsNullOrEmpty(directory)) return;
        Directory.CreateDirectory(directory);
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        window.UpdateLayout();
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        frame.Save(Path.Combine(directory, $"start-card-{culture}-{size.W:0}x{size.H:0}-chart{size.Chart:0}.png"),
            new PngBitmapEncoderOptions());
    }
}
