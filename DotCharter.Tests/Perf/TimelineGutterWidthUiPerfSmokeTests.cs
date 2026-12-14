using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using DotCharter.Services.Editing.Selection;
using DotCharter.Services.Editing.Tracks;
using DotCharter.UI;
using DotCharter.UI.Controls;
using DotCharter.UI.ViewModels.Editor;
using Microsoft.Extensions.DependencyInjection;
using DotCharter.Services.Editing.ChordShapes;

namespace DotCharter.Tests.Perf;

/// <summary>
///     The label column left of the chart is narrow (<see cref="TimelineGutterMetrics.Width" />),
///     and every label in it still fits: the short row labels at their normal size, the string
///     letters with their numbers, for 4 to 8 strings. Run it under
///     <c>DOTCHARTER_HEADLESS_CULTURE=de-DE</c> and <c>ja-JP</c> too: the labels are localized.
///     With <c>DOTCHARTER_UI_SWEEP_DUMP=1 DOTCHARTER_RIG_CAPTURE_DIR=&lt;dir&gt;</c> each gutter is
///     written to <c>gutter-width-N.png</c>.
/// </summary>
[Collection("HeadlessUI")]
public sealed class TimelineGutterWidthUiPerfSmokeTests
{
    private const int Height = 520;

    [Fact]
    public void TheColumnIsAboutHalfItsOldWidth() =>
        Assert.InRange(TimelineGutterMetrics.Width, 48, 64);

    [Theory]
    [InlineData(4)]
    [InlineData(6)]
    [InlineData(8)]
    public async Task EveryLabel_FitsTheColumn(int stringCount)
    {
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var (editor, arrangement) = CreateEditor(stringCount);
            var ribbon = editor.TrackContexts.GetOrCreate(arrangement).Ribbon;
            ribbon.AutoHideEmpty = false;
            ribbon.ForceTones = ribbon.ForceSections = ribbon.ForcePhrases = true;
            ribbon.ForceLyrics = ribbon.ForceShowlights = true;
            var renderer = new ChartRenderer { Editor = editor };
            var gutter = new TimelineGutterControl { Renderer = renderer, Editor = editor };
            var grid = new Grid { Height = Height };
            grid.ColumnDefinitions.Add(new ColumnDefinition(TimelineGutterMetrics.Column));
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            grid.Children.Add(gutter);
            var window = new Window { Width = 600, Height = Height, Content = grid };
            window.Show();
            try
            {
                for (var pass = 0; pass < 3; pass++) window.UpdateLayout();
                Assert.Equal(TimelineGutterMetrics.Width, gutter.Bounds.Width);
                Assert.True(gutter.Bounds.Height > 1, $"the gutter laid out as {gutter.Bounds}");

                var group = new DrawingGroup();
                using (var ctx = group.Open()) gutter.Render(ctx);
                SaveCapture(gutter, $"gutter-width-{stringCount}.png");

                var labels = gutter.Labels;
                var room = TimelineGutterMetrics.Width - TimelineGutterControl.LabelRightGap;
                foreach (var label in labels)
                {
                    Assert.True(label.TextBounds.Left >= 0 && label.TextBounds.Right <= room + 0.01,
                        $"'{label.Text}' runs to x {label.TextBounds.Right:0.0}, past the {room} px of room");
                    Assert.False(string.IsNullOrWhiteSpace(label.FullName), $"'{label.Text}' has no tooltip");
                }

                // One name and one number per string; no LOW / HIGH words any more.
                var stringLabels = labels.Where(l => l.IsString).ToList();
                Assert.Equal(stringCount * 2, stringLabels.Count);
                foreach (var label in stringLabels)
                {
                    Assert.True(label.TextBounds.Top >= label.Row.Top - 0.5
                        && label.TextBounds.Bottom <= label.Row.Bottom + 0.5,
                        $"string label '{label.Text}' at {label.TextBounds} spills out of its lane {label.Row}");
                }

                // The short row labels fit at their normal size: none had to be drawn smaller.
                var captions = labels.Where(l => !l.IsString).ToList();
                Assert.True(captions.Count >= 8, $"only {captions.Count} row labels were drawn");
                foreach (var caption in captions)
                {
                    Assert.True(caption.Size == TimelineGutterControl.CaptionSize,
                        $"row label '{caption.Text}' only fits at {caption.Size} pt; shorten it");
                }

                // The tooltip names the row under the pointer in full.
                var sections = Assert.Single(captions,
                    c => c.FullName == DotCharter.Localization.LocalizationService.Instance["Ribbon_Sections"]);
                Assert.Equal(sections.FullName, gutter.FullNameAt(sections.Row.Center.Y));
            }
            finally
            {
                window.Content = null;
                window.Close();
            }
        }, CancellationToken.None);
    }

    private static void SaveCapture(Control gutter, string name)
    {
        var dir = Environment.GetEnvironmentVariable("DOTCHARTER_RIG_CAPTURE_DIR");
        if (!UiSweepRunner.CaptureEnabled || string.IsNullOrWhiteSpace(dir)) return;
        Directory.CreateDirectory(dir);
        var size = new PixelSize((int)gutter.Bounds.Width, (int)gutter.Bounds.Height);
        using var target = new RenderTargetBitmap(size);
        using (var ctx = target.CreateDrawingContext(true))
        {
            ctx.FillRectangle(new SolidColorBrush(Color.Parse("#0E0B15")), new Rect(0, 0, size.Width, size.Height));
            gutter.Render(ctx);
        }

        target.Save(Path.Combine(dir, name), new PngBitmapEncoderOptions());
    }

    private static string[] TuningFor(int stringCount) => stringCount switch
    {
        4 => ["E", "A", "D", "G"],
        8 => ["F#", "B", "E", "A", "D", "G", "B", "e"],
        _ => ["E", "A", "D", "G", "B", "e"]
    };

    private static (ChartEditorViewModel Editor, Arrangement Arrangement) CreateEditor(int stringCount)
    {
        var arrangement = new Arrangement
        {
            Name = "Lead", ArrangementType = stringCount == 4 ? ArrangementType.Bass : ArrangementType.Lead,
            StringCount = stringCount, Tuning = TuningFor(stringCount)
        };
        var logger = new FakeAppLogger();
        var state = App.Services?.GetService<ProjectState>() ?? new ProjectState();
        var selection = new SelectionService();
        var config = new FakeConfigurationService();
        var project = new ChartProject();
        arrangement.Levels.Add(new ChartLevel());
        project.Arrangements.Add(arrangement);
        state.ActiveProject = project;
        state.ActiveArrangement = arrangement;
        state.ActiveLevel = arrangement.Levels[0];
        var transport = new TransportViewModel(new FakeAudioPlaybackService(), state, config, FakeLocalization.KeysOnly());
        var tracks = new TrackContextRegistry(state, selection);
        var editor = new ChartEditorViewModel(state, transport, new HistoryService(logger), selection,
            new TempoService(logger), tracks, FakeLocalization.KeysOnly(), FixedChordNamingPolicy.Default);
        return (editor, arrangement);
    }
}
