using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Presentation.Dialogs;
using DotCharter.Presentation.Fakes;
using DotCharter.Presentation.Screens.Dialogs;
using DotCharter.Tests.Services.Editing.Proposals;
using DotCharter.UI.Views.Shell;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Tests.Perf;

/// <summary>
///     Tools ▸ Generate difficulty levels with the notes / chords table, built the way the app builds it: the real
///     <see cref="DialogHost" /> in the real <see cref="DialogContainerView" />, in a shown window, laid out. The table must
///     MEASURE and, at the card's default width and five levels, reach every column: at the 20-level maximum it scrolls sideways
///     with the phrase names frozen, and no header or cell text is wider than its column. Run it under <c>DOTCHARTER_HEADLESS_CULTURE=de-DE</c> and <c>ja-JP</c> too; with
///     <c>DOTCHARTER_RIG_CAPTURE_DIR</c>, <c>DOTCHARTER_LEVELS_CAPTURE=1</c> and <c>DOTCHARTER_UI_SWEEP_DUMP=1</c> it writes
///     <c>1593-level-counts-{5,20}-levels-before.png</c> (the table section hidden, as the dialog was) and <c>-after.png</c>.
/// </summary>
[Collection("HeadlessUI")]
public sealed class LevelGenerationTableUiPerfSmokeTests
{
    private const double HostWidth = 1280;
    private const double HostHeight = 720;
    private const double CellWidth = 52;

    [Fact]
    public async Task TheRealDialog_ShowsEveryColumnOfTheTableWhole_AndMarksTheUnevenCells()
    {
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var fixture = ChartLevelNoteCountsTests.WithLevels((1, 2), (1, 5), (6, 6), (9, 7), (12, 8));
            var state = new ProjectState { ActiveArrangement = fixture.Arrangement };
            var vm = new LevelGenerationViewModel(null!, state, FakeLocalization.For(HeadlessSessionFixture.SweptCulture), new FakeAppLogger());

            WithOpenDialog(() => vm, view =>
            {
                AssertTableWhole("real", view, vm);
                var marked = view.GetVisualDescendants().OfType<Border>().Count(b => b.Classes.Contains("Marked"));
                Assert.Equal(vm.CountRows.SelectMany(r => r.Cells).Count(c => c.IsMarked), marked);
                Assert.True(marked > 0, "the fixture has uneven steps");
                Capture(view, 5);
            });
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task EveryFakeVariant_LaysOut()
    {
        await HeadlessSessionFixture.Dispatch(() =>
        {
            foreach (var variant in FakeScreens.VariantsOf(typeof(ILevelGenerationScreen)))
            {
                var screen = (ILevelGenerationScreen)variant.Create();
                WithOpenDialog(() => screen, view =>
                {
                    var card = view.GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("DialogCard"));
                    Assert.True(card is { Bounds.Width: > 1, Bounds.Height: > 1 }, $"{variant.Name}: the card laid out {card.Bounds}");
                    if (variant.Name != FakeVariantNames.Empty) AssertTableWhole(variant.Name, view, screen);
                    if (variant.Name == FakeVariantNames.Full) Capture(view, screen.LevelHeaders.Count);
                });
            }
        }, TestContext.Current.CancellationToken);
    }

    private static void AssertTableWhole(string variant, Control view, ILevelGenerationScreen screen)
    {
        var culture = HeadlessSessionFixture.SweptCulture;
        var columns = screen.LevelHeaders.Count;
        var rows = screen.CountRows.Count;
        var table = view.FindControl<Control>("CountsTable")!;
        var scroll = view.FindControl<ScrollViewer>("CountsScroll")!;
        var where = $"{variant}/{culture}/{columns} levels";
        Assert.True(table is { Bounds.Width: > 1, Bounds.Height: > 1 }, $"{where}: the table laid out {table.Bounds}");
        Assert.True(scroll.Viewport.Width > 1, $"{where}: the cells have no viewport");

        // Every column exists and its text fits the column, so nothing is cut inside a cell or a header.
        var texts = table.GetVisualDescendants().OfType<TextBlock>().Where(t => !string.IsNullOrEmpty(t.Text)).ToList();
        Assert.True(texts.Count >= columns * (rows + 1), $"{where}: only {texts.Count} texts in the table");
        foreach (var text in texts.Where(t => t.Parent is Border || screen.LevelHeaders.Contains(t.Text)))
        {
            var needed = new FormattedText(text.Text!, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface(text.FontFamily, text.FontStyle, text.FontWeight), text.FontSize, null).Width;
            Assert.True(needed <= CellWidth + 0.5, $"{where}: '{text.Text}' needs {needed:0} px in a {CellWidth:0} px column");
        }

        // Either every column fits, or the cells scroll and the far end can be reached with the header above it.
        Assert.True(scroll.Extent.Width >= columns * CellWidth - 0.5, $"{where}: the cells' extent {scroll.Extent.Width:0} is under {columns} columns");
        scroll.Offset = new Vector(Math.Max(0, scroll.Extent.Width - scroll.Viewport.Width), Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height));
        Dispatcher.UIThread.RunJobs();
        view.UpdateLayout();
        var lastHeader = texts.First(t => t.Text == screen.LevelHeaders[^1]);
        var lastCell = texts.Last(t => t.Text == screen.CountRows[^1].Cells[^1].Text && t.Parent is Border);
        var firstName = texts.First(t => t.Text == screen.CountRows[0].Phrase);
        var lastName = texts.Last(t => t.Text == screen.CountRows[^1].Phrase);
        var tableRight = table.Bounds.Width + 0.5;
        var headerBox = Box(lastHeader, table);
        var cellBox = Box(lastCell, table);
        Assert.True(headerBox.Right <= tableRight && headerBox.Left >= -0.5, $"{where}: after scrolling to the end the last header is out of sight at {headerBox}");
        Assert.True(cellBox.Right <= tableRight && cellBox.Left >= -0.5, $"{where}: the last column cannot be reached, it sits at {cellBox}");
        Assert.True(cellBox.Bottom <= table.Bounds.Height + 0.5, $"{where}: the last row cannot be reached, it sits at {cellBox}");

        // The phrase names are frozen: still whole on the left after scrolling right, and level with their cells.
        var nameBox = Box(firstName, table);
        Assert.True(nameBox.Left is >= -0.5 and < 5, $"{where}: the phrase name scrolled away with the cells, it sits at {nameBox}");
        Assert.True(Math.Abs(Box(lastName, table).Bottom - Box((Control)lastCell.Parent!, table).Bottom) < 3, $"{where}: the last phrase name ({Box(lastName, table)}) is not level with its cells ({Box((Control)lastCell.Parent!, table)}); cells scroll {scroll.Offset} of {scroll.Extent}/{scroll.Viewport}, names {view.FindControl<ScrollViewer>("CountsNamesScroll")?.Offset} of {view.FindControl<ScrollViewer>("CountsNamesScroll")?.Extent}/{view.FindControl<ScrollViewer>("CountsNamesScroll")?.Viewport}");
        scroll.Offset = default;
        Dispatcher.UIThread.RunJobs();
    }

    private static Rect Box(Control child, Control relativeTo) =>
        new(child.TranslatePoint(default, relativeTo) ?? default, child.Bounds.Size);

    private static void Capture(Control view, int levels)
    {
        var dir = Environment.GetEnvironmentVariable("DOTCHARTER_RIG_CAPTURE_DIR");
        if (Environment.GetEnvironmentVariable("DOTCHARTER_LEVELS_CAPTURE") != "1" || !UiSweepRunner.CaptureEnabled || string.IsNullOrWhiteSpace(dir)) return;
        Directory.CreateDirectory(dir);
        var culture = HeadlessSessionFixture.SweptCulture;
        var window = (Window)TopLevel.GetTopLevel(view)!;
        var section = view.FindControl<Control>("CountsSection")!;
        foreach (var after in new[] { false, true })
        {
            section.IsVisible = after;
            Dispatcher.UIThread.RunJobs();
            using var frame = window.CaptureRenderedFrame();
            Assert.NotNull(frame);
            frame.Save(Path.Combine(dir, $"1593-level-counts-{levels}-levels-{(after ? "after" : "before")}.{culture}.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        }

        section.IsVisible = true;
    }

    private static void WithOpenDialog(Func<ILevelGenerationScreen> create, Action<Control> assert)
    {
        var services = new ServiceCollection();
        services.AddSingleton<DialogsSlot>();
        services.AddScoped(_ => create());
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        var host = new DialogHost(provider.GetRequiredService<IServiceScopeFactory>(), ScreenCatalog.Default,
            provider.GetRequiredService<DialogsSlot>());
        var container = new DialogContainerView();
        container.DialogPanel.Children.Clear();
        container.DialogPanel.Children.Add(host);
        var window = new Window { Width = HostWidth, Height = HostHeight, Content = container };
        window.Show();
        try
        {
            _ = ((IDialogs)host).ShowAsync<ILevelGenerationScreen, bool>();
            Dispatcher.UIThread.RunJobs();
            container.Measure(new Size(HostWidth, HostHeight));
            container.Arrange(new Rect(0, 0, HostWidth, HostHeight));
            assert(Assert.Single(host.OpenViews));
            host.CloseTop();
            Dispatcher.UIThread.RunJobs();
        }
        finally
        {
            window.Close();
            host.Dispose();
        }
    }
}
