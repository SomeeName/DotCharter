using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DotCharter.Presentation.Contracts.Editor;
using DotCharter.Presentation.Screens.Editor;
using DotCharter.Services.Editing.Selection;
using DotCharter.Services.Editing.Tracks;
using DotCharter.Tests.Perf.Guide;
using DotCharter.Tests.Presentation.Dialogs;
using DotCharter.UI;
using DotCharter.UI.Controls;
using DotCharter.UI.Controls.Themes;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.ViewModels.Editor.Inspector;
using DotCharter.UI.Views.Dialogs;
using DotCharter.UI.Views.Editor;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;

namespace DotCharter.Tests.Perf;

/// <summary>
///     #1088: on a B-E-A-D-G bass the chord box, the chord diagrams and the inspector's fretboards draw
///     the low B in the 7th-string grey (slot 6) and keep the low E red, the same as the timeline. The
///     controls take the layout through <c>ColorLayout</c>; these tests read the colours off what the
///     controls actually draw, both on a bare control and inside the real views bound to the real view
///     models, so a missing binding falls back to the count-only colours and fails here.
/// </summary>
[Collection("HeadlessUI")]
public sealed class LowBBassBoardColourUiPerfSmokeTests
{
    private static readonly string[] BoardControls = ["ChordDiagramControl", "ChordBoxControl", "ColumnFlowFretboard"];

    private static Color LowBGrey => ChartTheme.BaseStringColors[StringColorSlots.SeventhStringSlot];

    [Theory]
    [InlineData("box")]
    [InlineData("diagram")]
    [InlineData("column")]
    public async Task EachBoard_GivenTheLowBLayout_DrawsTheLowBGrey_AndOtherwiseDoesNot(string kind)
    {
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var chord = new Chord();
            for (var s = 0; s < 5; s++) chord.ChordNotes.Add(new ChordNote { StringIndex = s, Fret = 3 });
            Control Make(StringColorLayout layout) => kind switch
            {
                "box" => new ChordBoxControl { StringCount = 5, Chord = chord, ColorLayout = layout, Width = 220, Height = 120 },
                "diagram" => new ChordDiagramControl { StringCount = 5, Chord = chord, ColorLayout = layout, Width = 88, Height = 86 },
                _ => new ColumnFlowFretboard { StringCount = 5, Chord = chord, ColorLayout = layout, Width = 220, Height = 160 }
            };

            var lowB = LowBBass().Layout;
            Assert.Equal(1, lowB.StringsBelowLowE);
            Assert.Contains(LowBGrey, Drawn(Make(lowB)));
            Assert.DoesNotContain(LowBGrey, Drawn(Make(StringColorLayout.Standard(5))));
        }, CancellationToken.None);
    }

    [Fact]
    public async Task TheInspectorBoards_OnALowBBass_DrawItsLowStringGrey()
    {
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var services = App.Services ?? throw new InvalidOperationException("the headless app session did not boot.");
            var state = services.GetRequiredService<ProjectState>();
            var selection = services.GetRequiredService<ISelectionService>();
            var vm = services.GetRequiredService<InspectorViewModel>();
            var (project, arrangement, level, tab) = (state.ActiveProject, state.ActiveArrangement, state.ActiveLevel, vm.SelectedTabIndex);
            Window? window = null;
            try
            {
                var (bass, _) = LowBBass();
                var chart = new ChartLevel();
                bass.Levels.Add(chart);
                var template = new ChordTemplate { Id = 0, Name = "B5", Frets = new() { [0] = 0, [1] = 2, [2] = 2 } };
                bass.ChordTemplates.Add(template);
                var chord = new Chord { Position = new FractionalPosition(2), TemplateId = 0 };
                foreach (var (s, f) in template.Frets) chord.ChordNotes.Add(new ChordNote { StringIndex = s, Fret = f });
                chart.Chords.Add(chord);
                var shape = new HandShape { TemplateId = 0, Position = new(2), EndPosition = new(4) };
                chart.HandShapes.Add(shape);
                var note = new GuitarNote { Position = new FractionalPosition(6), StringIndex = 0, Fret = 3 };
                chart.Notes.Add(note);
                var song = new ChartProject();
                for (var i = 0; i < 16; i++) song.Beats.Add(new BeatMarker { Time = i * 500.0, Bpm = 120 });
                song.Arrangements.Add(bass);
                state.ActiveProject = song;
                state.ActiveArrangement = bass;
                state.ActiveLevel = chart;
                vm.SelectedTabIndex = 0;

                var view = new InspectorView { DataContext = vm };
                window = new Window { Width = 1400, Height = 900, Content = view };
                window.Show();
                Settle(window);

                selection.ClearSelections();
                selection.SelectedNotes.Add(note);
                Settle(window);
                vm.Sections.ChooseCommand.Execute(SoundSection.Placement);
                Settle(window);
                AssertLowBGrey((ChordBoxControl)Named(view, "PlacementBoard"), "the Placement board");

                selection.ClearSelections();
                selection.SelectedHandShapes.Add(shape);
                Settle(window);
                vm.Sections.ChooseCommand.Execute(SoundSection.Shape);
                Settle(window);
                AssertLowBGrey((ChordBoxControl)Named(view, "SoundShapeBoard"), "the Shape board");

                selection.ClearSelections();
                Settle(window);
                vm.Sections.ChooseCommand.Execute(SoundSection.Library);
                vm.Library.Selected = vm.Library.Entries.First(e => e.Template.Id == template.Id);
                Settle(window);
                AssertLowBGrey((ChordBoxControl)Named(view, "SoundLibraryBoard"), "the Library grip");
            }
            finally
            {
                selection.ClearSelections();
                vm.SelectedTabIndex = tab;
                window?.Close();
                state.ActiveProject = project;
                state.ActiveArrangement = arrangement;
                state.ActiveLevel = level;
                Dispatcher.UIThread.RunJobs();
            }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task TheShapeDialogs_OnALowBBass_DrawItsLowStringGrey()
    {
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var h = new ChartEditHarness();
            var bass = h.Editor.ActiveArrangement!;
            var (_, layout) = LowBBass(bass);
            var b5 = new ChordTemplate { Id = 0, Name = "B5", Frets = new() { [0] = 0, [1] = 2, [2] = 2 } };
            var copy = new ChordTemplate { Id = 1, Name = "B5", Frets = new() { [0] = 0, [1] = 2, [2] = 2 } };
            bass.ChordTemplates.Add(b5);
            bass.ChordTemplates.Add(copy);
            foreach (var (template, beat) in new[] { (b5, 2), (copy, 6) })
            {
                var chord = new Chord { Position = new FractionalPosition(beat), TemplateId = template.Id };
                foreach (var (s, f) in template.Frets) chord.ChordNotes.Add(new ChordNote { StringIndex = s, Fret = f });
                bass.Levels[0].Chords.Add(chord);
            }

            var edit = new ShapeEditViewModel(h.Services, new ChordUseMarks(h.Editor));
            edit.Configure(new ShapeEditRequest(b5, null));
            var cleanup = new ShapeCleanupViewModel(h.Services);
            Assert.NotEmpty(cleanup.Duplicates);
            Assert.Equal(layout, edit.ColorLayout);
            foreach (var (name, dialog) in new (string, Control)[]
                     {
                         ("the Edit shape dialog", new ShapeEditDialogView { DataContext = edit }),
                         ("the Clean up shapes dialog", new ShapeCleanupDialogView { DataContext = cleanup })
                     })
            {
                var window = new Window { Width = 1400, Height = 900, Content = dialog };
                window.Show();
                try
                {
                    Settle(window);
                    var diagrams = dialog.GetVisualDescendants().OfType<ChordDiagramControl>().ToList();
                    Assert.NotEmpty(diagrams);
                    foreach (var diagram in diagrams) AssertLowBGrey(diagram, name);
                }
                finally
                {
                    window.Content = null;
                    window.Close();
                }
            }
        }, CancellationToken.None);
    }

    /// <summary>
    ///     Every board control in a view binds its colour layout, so a view nobody drives above (the
    ///     shapes panel's detail diagram, say) cannot fall back to the count-only colours unnoticed.
    /// </summary>
    [Fact]
    public void EveryBoardInAView_BindsItsColourLayout()
    {
        var views = Path.Combine(TestPaths.RepoRoot(), "DotCharter.UI", "Views");
        var element = new Regex(@"<ctl:(\w+)\b[^>]*>", RegexOptions.Singleline);
        var missing = new List<string>();
        var seen = 0;
        foreach (var file in Directory.EnumerateFiles(views, "*.axaml", SearchOption.AllDirectories))
        {
            foreach (Match m in element.Matches(File.ReadAllText(file)))
            {
                if (!BoardControls.Contains(m.Groups[1].Value)) continue;
                seen++;
                if (!m.Value.Contains("ColorLayout=\"{Binding", StringComparison.Ordinal))
                    missing.Add($"{Path.GetFileName(file)}: {m.Groups[1].Value}");
            }
        }

        Assert.True(seen >= 10, $"found only {seen} board controls in the views — repoint this test");
        Assert.Empty(missing);
    }

    /// <summary>
    ///     The PR's before/after images, opt-in: set <c>DOTCHARTER_LOWB_CAPTURE_DIR</c> (and
    ///     <c>DOTCHARTER_UI_SWEEP_DUMP=1</c> for the chord box). "Before" is the same chart read by
    ///     the count-only rule, which is what every arrangement used before #1088.
    /// </summary>
    [Fact]
    public async Task CaptureLowBBass_TimelineAndChordBox() =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var dir = Environment.GetEnvironmentVariable("DOTCHARTER_LOWB_CAPTURE_DIR");
            if (string.IsNullOrWhiteSpace(dir)) return;
            Directory.CreateDirectory(dir);
            var state = App.Services!.GetRequiredService<ProjectState>();
            var (project, arrangement, level) = (state.ActiveProject, state.ActiveArrangement, state.ActiveLevel);
            try
            {
                foreach (var (name, isBass) in new[] { ("before", false), ("after", true) })
                {
                    var (bass, _) = LowBBass();
                    if (!isBass) bass.ArrangementType = ArrangementType.Lead;
                    bass.Levels.Add(new ChartLevel());
                    for (var s = 0; s < 5; s++)
                    {
                        bass.Levels[0].Notes.Add(new GuitarNote
                        { Position = new FractionalPosition(s + 1), StringIndex = s, Fret = s + 2, Sustain = new FractionalPosition(1) });
                    }

                    var song = new ChartProject();
                    for (var i = 0; i < 17; i++) song.Beats.Add(new BeatMarker { Time = i * 500, Bpm = 120, IsMeasure = i % 4 == 0 });
                    song.Arrangements.Add(bass);
                    state.TotalAudioLengthMs = 8000;
                    state.ActiveProject = song;
                    state.ActiveArrangement = bass;
                    state.ActiveLevel = bass.Levels[0];
                    var logger = new FakeAppLogger();
                    var selection = new SelectionService();
                    var transport = new TransportViewModel(new FakeAudioPlaybackService(), state, new FakeConfigurationService(),
                        FakeLocalization.KeysOnly());
                    var editor = new ChartEditorViewModel(state, transport, new HistoryService(logger), selection,
                        new TempoService(logger), new TrackContextRegistry(state, selection), FakeLocalization.KeysOnly());
                    var renderer = new ChartRenderer { Editor = editor, Transport = transport, PixelsPerMs = 0.2 };
                    var window = new Window { Width = 1200, Height = 360, Content = renderer };
                    window.Show();
                    try
                    {
                        for (var pass = 0; pass < 3; pass++) window.UpdateLayout();
                        var errors = new List<string>();
                        var pixels = GuideChartFrames.Timeline(renderer, 1200, 360, 0, errors.Add);
                        Assert.True(pixels != null, string.Join(Environment.NewLine, errors));
                        using var bitmap = new SKBitmap(new SKImageInfo(1200, 360, SKColorType.Bgra8888, SKAlphaType.Premul));
                        Marshal.Copy(pixels, 0, bitmap.GetPixels(), pixels.Length);
                        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
                        using var stream = File.Create(Path.Combine(dir, $"timeline-{name}.png"));
                        data.SaveTo(stream);
                    }
                    finally
                    {
                        window.Content = null;
                        window.Close();
                    }

                    if (!UiSweepRunner.CaptureEnabled) continue;
                    var chord = new Chord();
                    foreach (var (s, f) in new[] { (0, 2), (1, 4), (2, 4), (3, 2) }) chord.ChordNotes.Add(new ChordNote { StringIndex = s, Fret = f });
                    var box = new ChordBoxControl
                    {
                        StringCount = 5, Chord = chord, TuningNames = bass.Tuning, ColorLayout = StringColorLayout.Of(bass),
                        Width = 260, Height = 140
                    };
                    box.Measure(new Avalonia.Size(260, 140));
                    box.Arrange(new Avalonia.Rect(0, 0, 260, 140));
                    using var target = new RenderTargetBitmap(new Avalonia.PixelSize(260, 140));
                    using (var ctx = target.CreateDrawingContext(true))
                    {
                        ctx.FillRectangle(new SolidColorBrush(Color.Parse("#0E0B15")), new Avalonia.Rect(0, 0, 260, 140));
                        box.Render(ctx);
                    }

                    target.Save(Path.Combine(dir, $"chordbox-{name}.png"), new PngBitmapEncoderOptions());
                }
            }
            finally
            {
                state.ActiveProject = project;
                state.ActiveArrangement = arrangement;
                state.ActiveLevel = level;
            }
        }, CancellationToken.None);

    private static (Arrangement Bass, StringColorLayout Layout) LowBBass(Arrangement? into = null)
    {
        var bass = into ?? new Arrangement { Name = "Bass" };
        bass.ArrangementType = ArrangementType.Bass;
        bass.StringCount = 5;
        bass.Tuning = ["B", "E", "A", "D", "G"];
        bass.TuningPitches.Clear();
        foreach (var step in new[] { -5, -5, -5, -5, -4 }) bass.TuningPitches.Add(new TuningOffset(step));
        var layout = StringColorLayout.Of(bass);
        return (bass, layout);
    }

    private static void AssertLowBGrey(Control board, string at)
    {
        Assert.True(board.Bounds is { Width: > 1, Height: > 1 }, $"{at} laid out as {board.Bounds}");
        Assert.True(Drawn(board).Contains(LowBGrey), $"{at} draws no low-B grey: its colour layout is not bound");
    }

    private static HashSet<Color> Drawn(Control control)
    {
        if (control.Bounds.Width < 1)
        {
            control.Measure(new Avalonia.Size(control.Width, control.Height));
            control.Arrange(new Avalonia.Rect(0, 0, control.Width, control.Height));
        }

        var group = new DrawingGroup();
        using (var ctx = group.Open()) control.Render(ctx);
        var colours = new HashSet<Color>();
        Collect(group, colours);
        return colours;
    }

    private static void Collect(Drawing drawing, HashSet<Color> colours)
    {
        switch (drawing)
        {
            case DrawingGroup g:
                foreach (var child in g.Children) Collect(child, colours);
                break;
            case GeometryDrawing d:
                if (d.Brush is ISolidColorBrush fill) colours.Add(fill.Color);
                if (d.Pen?.Brush is ISolidColorBrush stroke) colours.Add(stroke.Color);
                break;
        }
    }

    private static Control Named(Control root, string name) =>
        root.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Name == name)
        ?? throw new Xunit.Sdk.XunitException($"no control named '{name}' — repoint this test.");

    private static void Settle(Window window)
    {
        for (var i = 0; i < 3; i++)
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }

        Dispatcher.UIThread.RunJobs();
    }
}
