using System.Globalization;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DotCharter.Localization;
using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Presentation.Fakes.Dialogs;
using DotCharter.UI.Views.Dialogs;
using DotCharter.UI.Views.Shell;

namespace DotCharter.Tests.Perf;

/// <summary>
///     The Rocksmith export dialog at a laptop and a desktop window (#214), on every gallery
///     variant: each reason Export is greyed is printed ONCE, in the strip above the footer; the
///     findings scroll with the body (no list scroller nested in it), so the
///     <see cref="FakeRocksmithExportScreen.Full" /> variant (24 findings, a
///     blocked reason and a build result) shows a real number of whole rows without scrolling;
///     the footer is inside the window and nothing is drawn over it; Review report is an
///     outlined Fire button on the summary's line, with its name. Width-shaped, so it is in the
///     release's <c>$HeadlessLayoutFilter</c> (de-DE and ja-JP).
/// </summary>
[Collection("HeadlessUI")]
public sealed class RocksmithExportLayoutUiPerfSmokeTests(ITestOutputHelper output)
{
    public static TheoryData<int, int> Sizes => new() { { 1280, 720 }, { 1920, 1080 } };

    /// <summary>
    ///     Whole finding rows the Full variant must show before any scroll. It is the worst case:
    ///     the reason strip and a three-line build result sit in the fixed band above the footer.
    ///     Measured in en-US / de-DE / ja-JP: at 1280×720 the body viewport is 299–303 px, the
    ///     Validation label and the summary line with its button take 91–92 px and a row 29–31 px, so
    ///     6 rows are whole in all three; at 1920×1080 (an 820 px card, 463–467 px of body) 11–12.
    ///     The floors are those measurements less a row's slack at the larger size. Before #214
    ///     the list was a 150 px scroller under the five-line report and showed 3.
    /// </summary>
    public static TheoryData<int, int, int> SizesWithRows => new() { { 1280, 720, 6 }, { 1920, 1080, 10 } };

    private static void WithDialog(IRocksmithExportScreen screen, int width, int height, Action<RocksmithExportDialogView, Window> assert)
    {
        var view = new RocksmithExportDialogView { DataContext = screen };
        var window = new Window { Width = width, Height = height, Content = DialogHost.Preview(view) };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            assert(view, window);
        }
        finally
        {
            window.Close();
        }
    }

    private static Rect RectIn(Control control, Visual root) =>
        new(control.TranslatePoint(default, root)!.Value, control.Bounds.Size);

    private static ScrollViewer Body(Control view) =>
        view.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Classes.Contains("DialogBody"));

    [Theory]
    [MemberData(nameof(Sizes))]
    public async Task EachBlockingReason_IsPrintedExactlyOnce_AboveTheFooter(int width, int height)
    {
        var problems = new List<string>();
        await HeadlessSessionFixture.Dispatch(() =>
        {
            foreach (var variant in FakeRocksmithExportScreen.Variants)
            {
                WithDialog(variant.Create(), width, height, (view, window) =>
                {
                    Capture(window, $"rocksmith-export-{variant.Name.ToLowerInvariant()}-{width}x{height}.png");
                    var screen = (IRocksmithExportScreen)view.DataContext!;
                    var at = $"{variant.Name} {width}x{height}";
                    var texts = view.GetVisualDescendants().OfType<TextBlock>()
                        .Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text)).ToList();
                    var reasons = screen.ExportBlockedReason.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    if (screen.IsExportBlocked != reasons.Length > 0) problems.Add($"{at}: IsExportBlocked disagrees with the reason");
                    foreach (var reason in reasons)
                    {
                        var copies = texts.Where(t => t.Text!.Contains(reason, StringComparison.Ordinal)).ToList();
                        if (copies.Count != 1 || copies[0].Name != "ExportBlockedText")
                        {
                            problems.Add($"{at}: \"{reason}\" is printed {copies.Count} times " +
                                         $"({string.Join(", ", copies.Select(c => c.Name ?? "an unnamed TextBlock in a " + c.Parent?.GetType().Name))})");
                        }
                    }

                    var export = view.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ExportButton");
                    if (screen.ExportBlockedReason != (ToolTip.GetTip(export) as string ?? "")) problems.Add($"{at}: Export's tooltip is not the reason");
                    if (!screen.IsExportBlocked) return;
                    var strip = RectIn(view.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "ExportBlockedStrip"), view);
                    var footer = RectIn(view.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("DialogFooter")), view);
                    if (strip.Bottom > footer.Top + 0.5) problems.Add($"{at}: the reason strip {strip} runs into the footer {footer}");
                });
            }
        }, CancellationToken.None);
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Theory]
    [MemberData(nameof(SizesWithRows))]
    public async Task TheFindings_ScrollWithTheBody_AndTheFooterStaysClear(int width, int height, int minWholeRows)
    {
        await HeadlessSessionFixture.Dispatch(() => WithDialog(FakeRocksmithExportScreen.Full(), width, height, (view, window) =>
        {
            var screen = (IRocksmithExportScreen)view.DataContext!;
            var body = Body(view);
            var list = view.GetVisualDescendants().OfType<ListBox>().Single(l => ReferenceEquals(l.ItemsSource, screen.ValidationItems));

            // ONE scroll region: the list never scrolls on its own inside the body.
            Assert.True(double.IsPositiveInfinity(list.MaxHeight), $"the findings list is capped at {list.MaxHeight} px");
            foreach (var inner in list.GetVisualDescendants().OfType<ScrollViewer>())
            {
                Assert.True(inner.Extent.Height <= inner.Viewport.Height + 0.5,
                    $"the findings list scrolls by itself: extent {inner.Extent.Height:0} in a {inner.Viewport.Height:0} px viewport");
            }

            var viewport = RectIn(body, view);
            var rows = list.GetVisualDescendants().OfType<ListBoxItem>().Where(r => r.IsEffectivelyVisible).Select(r => RectIn(r, view)).ToList();
            var whole = rows.Count(r => r.Top >= viewport.Top - 0.5 && r.Bottom <= viewport.Bottom + 0.5);
            output.WriteLine($"{width}x{height}: body viewport {viewport.Height:0} px, {whole} of {screen.ValidationItems.Count} findings whole, " +
                             $"row height {(rows.Count > 0 ? rows[0].Height : 0):0} px, first row at {(rows.Count > 0 ? rows[0].Top - viewport.Top : 0):0} px");
            Assert.True(whole >= minWholeRows, $"{width}x{height}: only {whole} whole finding rows in a {viewport.Height:0} px body");
            Assert.True(screen.ValidationItems.Count > whole,
                $"the Full variant shows all {whole} findings at {width}x{height}: it no longer tests a list longer than the window");

            // The footer: inside the window, below everything else, both actions laid out.
            var footer = RectIn(view.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("DialogFooter")), view);
            var footerInWindow = new Rect(view.TranslatePoint(footer.Position, window)!.Value, footer.Size);
            Assert.True(new Rect(0, 0, width, height).Contains(footerInWindow), $"the footer {footerInWindow} leaves the {width}x{height} window");
            Assert.True(viewport.Bottom <= footer.Top + 0.5, $"the body {viewport} runs into the footer {footer}");
            // The strips between the body and the footer; one inside the body is clipped by its viewport.
            foreach (var strip in view.GetVisualDescendants().OfType<Border>()
                         .Where(b => b.Classes.Contains("DlgStrip") && b.IsEffectivelyVisible && !b.GetVisualAncestors().Contains(body)))
            {
                var r = RectIn(strip, view);
                Assert.True(r.Bottom <= footer.Top + 0.5, $"a strip {r} is drawn over the footer {footer}");
            }

            var actions = view.GetVisualDescendants().OfType<Button>().Where(b => b.Name == "ExportButton" || b.IsCancel).ToList();
            Assert.Equal(2, actions.Count);
            foreach (var action in actions)
            {
                var r = RectIn(action, view);
                Assert.True(r is { Width: > 1, Height: > 1 } && footer.Contains(r), $"{action.Content} laid out at {r}, footer {footer}");
            }
        }), CancellationToken.None);
    }

    /// <summary>
    ///     A plain package comes with a warning box under the package form (the Plain variant): it lays out
    ///     with a size inside the body, its text and its DLC Builder button fit whole (in de-DE and ja-JP
    ///     too, under the release's localized pass), the button is named, and the result line shows
    ///     once a project was written. An encrypted package (every other variant) shows no box.
    /// </summary>
    [Theory]
    [MemberData(nameof(Sizes))]
    public async Task PlainPackageWarning_ShowsOnlyForAPlainPackage_AndItsTextAndButtonFit(int width, int height)
    {
        await HeadlessSessionFixture.Dispatch(() =>
        {
            WithDialog(FakeRocksmithExportScreen.Plain(), width, height, (view, window) =>
            {
                var loc = LocalizationService.Instance;
                var box = view.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "PlainPackageWarning");
                // The Package form sits below the findings: scroll it into view for the picture.
                box.BringIntoView();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Capture(window, $"rocksmith-export-plain-warning-{width}x{height}.png");
                Assert.True(box.IsEffectivelyVisible);
                Assert.True(box.Bounds is { Width: > 100, Height: > 40 }, $"warning box laid out as {box.Bounds}");

                var text = view.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "PlainPackageWarningText");
                Assert.Equal(loc["Dialog_Export_PlainPackageWarning"], text.Text);
                Assert.True(text.Bounds is { Width: > 100, Height: > 12 }, $"warning text laid out as {text.Bounds}");
                Assert.True(text.DesiredSize.Height <= text.Bounds.Height + 0.5, $"warning text is clipped: {text.DesiredSize} in {text.Bounds}");

                var button = view.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ExportDlcBuilderProjectButton");
                Assert.True(button.IsEffectivelyVisible);
                Assert.True(button.Bounds is { Width: > 1, Height: >= 30 }, $"DLC Builder button laid out as {button.Bounds}");
                Assert.Equal(loc["Dialog_Export_DlcBuilderProject"], ControlAutomationPeer.CreatePeerForElement(button).GetName());
                var label = button.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == loc["Dialog_Export_DlcBuilderProject"]);
                Assert.True(label.Bounds.Width + 0.5 >= label.DesiredSize.Width, $"the button label is clipped: {label.DesiredSize} in {label.Bounds}");

                var inBody = RectIn(Body(view), view);
                var b = RectIn(box, view);
                Assert.True(b.Left >= inBody.Left - 0.5 && b.Right <= inBody.Right + 0.5 && b.Top >= inBody.Top - 0.5 && b.Bottom <= inBody.Bottom + 0.5,
                    $"warning {b} is not whole inside the body {inBody}");
                var inner = RectIn(button, view);
                Assert.True(b.Contains(inner), $"the button {inner} leaves the warning {b}");

                var message = view.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "DlcBuilderProjectMessageText");
                Assert.True(message.IsEffectivelyVisible);
                Assert.True(message.DesiredSize.Height <= message.Bounds.Height + 0.5, $"result line is clipped: {message.DesiredSize} in {message.Bounds}");
                Assert.True(b.Contains(RectIn(message, view)), "the result line leaves the warning");
            });
            WithDialog(FakeRocksmithExportScreen.Default(), width, height, (view, _) =>
            {
                Assert.False(view.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "PlainPackageWarning").IsEffectivelyVisible);
                Assert.False(view.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ExportDlcBuilderProjectButton").IsEffectivelyVisible);
            });
        }, CancellationToken.None);
    }

    /// <summary>
    ///     The findings layout converges in every shipped culture at every window width from a small
    ///     laptop to a desktop: each width is laid out on its own, and a measure/arrange cycle throws
    ///     "Infinite layout loop detected" out of <c>UpdateLayout</c>. Every row also
    ///     keeps its Go to and Fix in the same two columns whether it shows them or not, so the links
    ///     line up down the list, and a link a row does not show is blank, not clickable, not focusable.
    /// </summary>
    [Fact]
    public async Task TheFindings_LayOutWithoutALoop_AndTheirLinksLineUp_AtEveryWidthAndCulture()
    {
        var problems = new List<string>();
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var restore = LocalizationService.Instance.ConfiguredCulture;
            try
            {
                foreach (var culture in new[] { "en-US", "de-DE", "ja-JP" })
                {
                    LocalizationService.Instance.SetConfiguredCulture(culture);
                    CultureInfo.CurrentUICulture = LocalizationService.Instance.Culture;
                    var view = new RocksmithExportDialogView { DataContext = FakeRocksmithExportScreen.Full() };
                    var window = new Window { Width = 1000, Height = 1080, Content = DialogHost.Preview(view) };
                    try
                    {
                        for (var width = 1000; width <= 1960; width += 8)
                        {
                            window.Width = width;
                            try
                            {
                                if (!window.IsVisible) window.Show();
                                Dispatcher.UIThread.RunJobs();
                                window.UpdateLayout();
                            }
                            catch (InvalidOperationException e)
                            {
                                // A loop leaves the layout queue spinning: the rest of this culture's sweep says nothing more.
                                problems.Add($"{culture} {width}x1080: {e.Message}");
                                break;
                            }

                            LinksLineUp(view, $"{culture} {width}x1080", problems);
                        }
                    }
                    finally
                    {
                        window.Close();
                    }
                }
            }
            finally
            {
                LocalizationService.Instance.SetConfiguredCulture(restore);
                CultureInfo.CurrentUICulture = LocalizationService.Instance.Culture;
            }
        }, CancellationToken.None);
        Assert.True(problems.Count == 0, string.Join("\n", problems.OrderBy(p => p.Contains("layout loop", StringComparison.Ordinal) ? 0 : 1).Take(20)));
    }

    private static void LinksLineUp(Control view, string at, List<string> problems)
    {
        var list = view.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == "FindingsList");
        var rows = list.GetVisualDescendants().OfType<ListBoxItem>().Where(r => r.IsEffectivelyVisible).ToList();
        var shown = rows.Count(r => r.DataContext is IExportFinding { HasFix: true });
        var absent = rows.Count(r => r.DataContext is IExportFinding { HasFix: false });
        if (shown == 0 || absent == 0) problems.Add($"{at}: the realized rows do not mix rows with and without Fix ({shown} / {absent})");
        foreach (var column in new[] { 3, 4 })
        {
            var lefts = new HashSet<double>();
            foreach (var row in rows)
            {
                var link = row.GetVisualDescendants().OfType<Button>().Single(b => Grid.GetColumn(b) == column);
                lefts.Add(Math.Round(RectIn(link, list).Left, 1));
                var finding = (IExportFinding)row.DataContext!;
                var wanted = column == 3 ? finding.HasTime : finding.HasFix;
                if (link.Bounds.Width < 1) problems.Add($"{at}: a link in column {column} takes no width, so the columns cannot line up");
                if (!wanted && (link.Opacity > 0 || link.IsHitTestVisible || link.Focusable))
                    problems.Add($"{at}: a row's absent link in column {column} can still be seen, clicked or focused");
                if (wanted && (link.Opacity < 1 || !link.IsHitTestVisible))
                    problems.Add($"{at}: a row's link in column {column} is hidden");
            }

            if (lefts.Count != 1) problems.Add($"{at}: the links in column {column} start at {string.Join(", ", lefts)}");
        }
    }

    [Theory]
    [MemberData(nameof(Sizes))]
    public async Task ThePreviewStartField_IsMeasured_InsideTheBody_AndTheFooterStaysClear(int width, int height)
    {
        await HeadlessSessionFixture.Dispatch(() => WithDialog(FakeRocksmithExportScreen.Full(), width, height, (view, window) =>
        {
            var box = view.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "PreviewStartBox");
            Assert.True(box.IsEffectivelyVisible);
            var rect = RectIn(box, view);
            Assert.True(rect.Width > 100 && rect.Height > 10, $"the preview start box measured {rect}");
            var footer = RectIn(view.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("DialogFooter")), view);
            var body = RectIn(Body(view), view);
            Assert.True(rect.Right <= body.Right + 0.5, $"the box {rect} runs past the body {body}");
            Assert.True(body.Bottom <= footer.Top + 0.5, $"the body {body} runs into the footer {footer}");
            Assert.False(view.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "PreviewStartInvalidHint").IsEffectivelyVisible);

            // The row is scrolled into view for the capture; "before" is the same dialog with the row collapsed.
            box.BringIntoView();
            Dispatcher.UIThread.RunJobs();
            Capture(window, $"rocksmith-export-preview-start-after-{width}x{height}.png");
            var row = (Control)box.Parent!;
            row.IsVisible = false;
            window.UpdateLayout();
            Capture(window, $"rocksmith-export-preview-start-before-{width}x{height}.png");
        }), CancellationToken.None);
    }

    /// <summary>#1155: the box beside "Export DLC Builder project" is whole inside the amber box in every variant that shows it.</summary>
    [Theory]
    [MemberData(nameof(Sizes))]
    public async Task TheHardestLevelBox_IsMeasured_InsideTheAmberBox(int width, int height)
    {
        var shown = 0;
        await HeadlessSessionFixture.Dispatch(() =>
        {
            foreach (var variant in FakeRocksmithExportScreen.Variants)
            {
                WithDialog(variant.Create(), width, height, (view, window) =>
                {
                    var box = view.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Name == "DlcBuilderHardestLevelOnlyCheck");
                    if (!box.IsEffectivelyVisible) return;
                    shown++;
                    box.BringIntoView();
                    Dispatcher.UIThread.RunJobs();
                    Capture(window, $"rocksmith-export-hardest-{variant.Name.ToLowerInvariant()}-{width}x{height}.png");
                    var frame = RectIn(view.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "PlainPackageWarning"), view);
                    var button = RectIn(view.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ExportDlcBuilderProjectButton"), view);
                    var rect = RectIn(box, view);
                    Assert.True(rect.Width > 40 && rect.Height > 10, $"the box measured {rect}");
                    Assert.True(frame.Contains(rect), $"{variant.Name}: the box {rect} leaves the frame {frame}");
                    Assert.False(rect.Intersects(button), $"{variant.Name}: the box {rect} covers the button {button}");
                    var text = box.GetVisualDescendants().OfType<TextBlock>().First();
                    Assert.True(text.DesiredSize.Width <= text.Bounds.Width + text.Margin.Left + text.Margin.Right + 0.5, "the label is cut");
                });
            }
        }, CancellationToken.None);
        Assert.True(shown > 0, "no variant shows the box");
    }

    private static void Capture(Window window, string file)
    {
        var dir = Environment.GetEnvironmentVariable("DOTCHARTER_RIG_CAPTURE_DIR");
        if (!UiSweepRunner.CaptureEnabled || string.IsNullOrWhiteSpace(dir)) return;
        Directory.CreateDirectory(dir);
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        frame.Save(Path.Combine(dir, file), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    }
}
