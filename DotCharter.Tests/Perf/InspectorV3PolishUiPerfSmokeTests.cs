using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DotCharter.Presentation.Screens.Editor.InspectorV2;
using DotCharter.Services.Editing.Selection;
using DotCharter.Tests.Perf.InspectorCapture;
using DotCharter.UI.Controls.InspectorV3;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.ViewModels.Editor.Inspector;
using DotCharter.UI.Views.Editor;
using DotCharter.UI.Views.Editor.InspectorV2;
using DotCharter.UI.Views.Editor.InspectorV3;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Tests.Perf;

/// <summary>
///     #1532, the owner's polish of the v3 Inspector in the real Inspector over a seeded chart: a note's head keeps the
///     queue picker on its first line and a section summary shows whole or not at all; the bottom A rail stays the narrow
///     icon and caption column however wide the panel grows, and Issues shows no badge at 0; the page keeps its scroll
///     position per area and selection kind across a selection change; the Song strip shows its scrollbar when it has
///     more blocks than room; and the Mixer's strips lie one under the other before any name or value would be cut.
/// </summary>
[Collection("HeadlessUI")]
public sealed class InspectorV3PolishUiPerfSmokeTests
{
    [Theory]
    [InlineData(600, 524)]
    [InlineData(720, 640)]
    [InlineData(1040, 900)]
    public async Task ANotesHead_IsOneLine_AndSectionSummariesShowWholeOrNotAtAll(double width, double height) =>
        await InInspector(InspectorDock.Bottom, width, height, (view, vm, level, selection, window) =>
        {
            InspectorCaptureFixture.Select(selection, level.Notes.Skip(9).First(n => n.Fret > 0));
            vm.SelectedTabIndex = 0;
            HeadlessSettle.Settle(window);

            var head = Shown<InspectorV3HeadPanel>(view, "V3HeadLine");
            var move = Shown<ComboBox>(view, "V3HeadMove");
            Assert.False(head.IsTwoLines, $"a note's head takes two lines at {width} px");
            Assert.True(head.Bounds.Height <= InspectorV3HeadPanel.Row + 0.5, $"a note's head is {head.Bounds.Height} high at {width} px");
            Assert.True(move.Bounds is { Width: > 1, Height: > 1 } && move.Bounds.Y < InspectorV3HeadPanel.Row,
                $"the queue picker stands at {move.Bounds}");

            var sections = view.GetVisualDescendants().OfType<InspectorV3Section>().Where(s => s.IsEffectivelyVisible && s.Summary is { Length: > 0 }).ToList();
            Assert.NotEmpty(sections);
            foreach (var section in sections)
            {
                var summary = section.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == section.Summary);
                if (summary.Opacity == 0) continue;
                var whole = TextWidth(summary);
                Assert.True(summary.Bounds.Width + 0.5 >= whole, $"{section.Name}'s summary '{section.Summary}' is cut to {summary.Bounds.Width} of {whole} px at {width} px");
            }
        });

    [Theory]
    [InlineData(600)]
    [InlineData(1040)]
    [InlineData(1500)]
    public async Task TheBottomRail_StaysNarrowAtEveryWidth_AndIssuesHasNoBadgeAtZero(double width) =>
        await InInspector(InspectorDock.Bottom, width, 524, (view, vm, _, selection, window) =>
        {
            selection.ClearSelections();
            vm.SelectedTabIndex = 0;
            vm.Issues.IssueCount = 0;
            HeadlessSettle.Settle(window);

            var rail = Shown<InspectorV3RailView>(view, "InspectorV3Rail");
            Assert.Equal(InspectorV3RailMode.Column, rail.Mode);
            Assert.Equal(56, rail.Bounds.Width, 0.5);
            var dot = rail.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Ellipse>().Single(e => e.Name == "RailDot");
            Assert.False(dot.IsEffectivelyVisible, "Issues carries a mark with no findings");
            var counts = rail.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && t.Text == "0").ToList();
            Assert.Empty(counts);
            // A caption that says the whole name needs no hover; a shortened one ("Chord") hovers the full name.
            var buttons = rail.GetVisualDescendants().OfType<Button>().ToDictionary(b => b.Name ?? "");
            Assert.Null(ToolTip.GetTip(buttons["Rail0"]));
            Assert.NotNull(ToolTip.GetTip(buttons["Rail1"]));

            vm.Issues.IssueCount = 3;
            HeadlessSettle.Settle(window);
            Assert.True(dot.IsEffectivelyVisible, "Issues has no mark with three findings");
        });

    [Fact]
    public async Task ThePage_KeepsItsScrollPosition_PerSelectionKind_AcrossASelectionChange() =>
        await InInspector(InspectorDock.Bottom, 600, 524, (view, vm, level, selection, window) =>
        {
            var chords = level.Chords.Where(c => c.ChordNotes.Count >= 3).Skip(4).Take(2).ToList();
            var notes = level.Notes.Where(n => n.Fret > 0).Skip(9).Take(2).ToList();
            vm.SelectedTabIndex = 0;
            InspectorCaptureFixture.Select(selection, chords[0]);
            HeadlessSettle.Settle(window);
            var page = PageScroller(view);
            Assert.True(page.Extent.Height > page.Viewport.Height + 100, $"the chord page does not scroll: {page.Extent} in {page.Viewport}");

            page.Offset = new Vector(0, 120);
            HeadlessSettle.Settle(window);
            InspectorCaptureFixture.Select(selection, chords[1]);
            HeadlessSettle.Settle(window);
            AssertKept(120, PageScroller(view));

            // A note keeps its own place: it starts at the top and remembers where it was scrolled to.
            InspectorCaptureFixture.Select(selection, notes[0]);
            HeadlessSettle.Settle(window);
            var notePage = PageScroller(view);
            Assert.Equal(0, notePage.Offset.Y, 0.5);
            var noteY = Math.Min(60, Math.Max(0, notePage.Extent.Height - notePage.Viewport.Height));
            notePage.Offset = new Vector(0, noteY);
            HeadlessSettle.Settle(window);

            InspectorCaptureFixture.Select(selection, chords[0]);
            HeadlessSettle.Settle(window);
            AssertKept(120, PageScroller(view));
            InspectorCaptureFixture.Select(selection, notes[1]);
            HeadlessSettle.Settle(window);
            Assert.Equal(noteY, PageScroller(view).Offset.Y, 0.5);
        });

    /// <summary>The remembered offset, or the page's end when this sound's page is shorter (Japanese words take less room).</summary>
    private static void AssertKept(double offset, ScrollViewer page) =>
        Assert.Equal(Math.Min(offset, page.Extent.Height - page.Viewport.Height), page.Offset.Y, 0.5);

    /// <summary>The seeded song has eight sections: the side dock's strip shows four at a time, the bottom dock's eight.</summary>
    [Theory]
    [InlineData(InspectorDock.Side, 460, 795, true)]
    [InlineData(InspectorDock.Bottom, 600, 524, false)]
    public async Task TheSongStrip_ShowsItsScrollbar_WhenItHasMoreBlocksThanRoom(InspectorDock dock, double width, double height, bool overflows) =>
        await InInspector(dock, width, height, (view, vm, _, selection, window) =>
        {
            selection.ClearSelections();
            vm.SelectedTabIndex = 2;
            vm.SongOverview.Places.Tab = 0;
            HeadlessSettle.Settle(window);

            var song = view.GetVisualDescendants().OfType<InspectorV3SongView>().Single(v => v.IsEffectivelyVisible);
            var strip = song.GetVisualDescendants().OfType<ScrollViewer>().Single(s => s.Name == "V3SongStrip");
            Assert.Equal(overflows, strip.Extent.Width > strip.Viewport.Width + 0.5);
            var bar = strip.GetVisualDescendants().OfType<ScrollBar>().Single(b => b.Orientation == Orientation.Horizontal);
            if (!overflows)
            {
                Assert.False(bar.IsEffectivelyVisible, "the strip shows a scrollbar with nothing more to scroll to");
                return;
            }
            Assert.True(bar.IsEffectivelyVisible && bar.Bounds.Height >= 6, $"the strip's scrollbar is {bar.Bounds} (visible {bar.IsEffectivelyVisible})");
            Assert.False(bar.AllowAutoHide, "the strip's scrollbar shrinks away when the pointer leaves");
            // The bar lies under the blocks' times, not over them.
            var times = strip.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && t.FontFamily.Name.Contains("Mono", StringComparison.OrdinalIgnoreCase)).ToList();
            Assert.NotEmpty(times);
            var barTop = bar.TranslatePoint(default, strip)!.Value.Y;
            Assert.All(times, t => Assert.True(t.TranslatePoint(new Point(0, t.Bounds.Height), strip)!.Value.Y <= barTop + 0.5,
                $"the time '{t.Text}' runs under the scrollbar"));
        });

    /// <summary>#1630: the strip stays where the user scrolled it, even with a selection and more layout passes.</summary>
    [Fact]
    public async Task TheSongStrip_StaysWhereItWasScrolled_WhileLayoutRuns() =>
        await InInspector(InspectorDock.Side, 460, 795, (view, vm, _, selection, window) =>
        {
            selection.ClearSelections();
            vm.SelectedTabIndex = 2;
            vm.SongOverview.Places.Tab = 0;
            vm.SongOverview.Places.Current = vm.SongOverview.Places.Rows[0];
            HeadlessSettle.Settle(window);

            var song = view.GetVisualDescendants().OfType<InspectorV3SongView>().Single(v => v.IsEffectivelyVisible);
            var strip = song.GetVisualDescendants().OfType<ScrollViewer>().Single(s => s.Name == "V3SongStrip");
            var end = strip.Extent.Width - strip.Viewport.Width;
            Assert.True(end > 10, "the strip has nothing to scroll");
            strip.Offset = new Vector(end, 0);
            for (var i = 0; i < 4; i++)
            {
                window.Width += i % 2 == 0 ? 1 : -1;
                HeadlessSettle.Settle(window);
            }

            // A pixel of window width moves the end by about a pixel; snapping back to the selection would be hundreds off.
            Assert.InRange(strip.Offset.X, end - 3, end + 3);
        });

    /// <summary>A plain wheel over the sideways-only strip scrolls it sideways; at its end the page behind scrolls.</summary>
    [Fact]
    public async Task ThePlainWheel_ScrollsTheSongStripSideways_AndPassesOnAtTheEnd() =>
        await InInspector(InspectorDock.Side, 460, 420, (view, vm, _, selection, window) =>
        {
            selection.ClearSelections();
            vm.SelectedTabIndex = 2;
            vm.SongOverview.Places.Tab = 0;
            vm.SongOverview.Places.Current = vm.SongOverview.Places.Rows[0];
            HeadlessSettle.Settle(window);

            var song = view.GetVisualDescendants().OfType<InspectorV3SongView>().Single(v => v.IsEffectivelyVisible);
            var strip = song.GetVisualDescendants().OfType<ScrollViewer>().Single(s => s.Name == "V3SongStrip");
            var end = strip.Extent.Width - strip.Viewport.Width;
            Assert.True(end > 10, "the strip has nothing to scroll");
            var pages = strip.GetVisualAncestors().OfType<ScrollViewer>().Where(s => s.Extent.Height > s.Viewport.Height + 4).ToList();
            Assert.True(pages.Count > 0, "the page behind the strip does not overflow, so passing on cannot be seen");
            var at = strip.TranslatePoint(new Point(strip.Bounds.Width / 2, strip.Bounds.Height / 2), window)
                     ?? throw new Xunit.Sdk.XunitException("the strip is not in the window");
            Assert.True(window.InputHitTest(at) is Visual hit && hit.GetVisualAncestors().Contains(strip), "the strip is not under its own centre");

            strip.Offset = new Vector(0, 0);
            var before = pages.Select(p => p.Offset.Y).ToList();
            window.MouseWheel(at, new Vector(0, -1));
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.True(strip.Offset.X > 5, $"the plain wheel did not scroll the strip ({strip.Offset.X})");
            Assert.Equal(before, pages.Select(p => p.Offset.Y).ToList());

            // Wheel down at the end: nothing left to scroll sideways, so the page gets it.
            strip.Offset = new Vector(end, 0);
            before = pages.Select(p => p.Offset.Y).ToList();
            window.MouseWheel(at, new Vector(0, -1));
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.Equal(end, strip.Offset.X, 0.5);
            Assert.True(pages.Where((p, i) => p.Offset.Y > before[i] + 0.5).Any(), "at the end of the strip the wheel did not reach the page");
        });

    /// <summary>#1630: a new selection still brings its block into view.</summary>
    [Fact]
    public async Task TheSongStrip_BringsTheSelectedBlockIntoView_WhenTheSelectionChanges() =>
        await InInspector(InspectorDock.Side, 460, 795, (view, vm, _, selection, window) =>
        {
            selection.ClearSelections();
            vm.SelectedTabIndex = 2;
            var places = vm.SongOverview.Places;
            places.Tab = 0;
            places.Current = places.Rows[0];
            HeadlessSettle.Settle(window);

            var song = view.GetVisualDescendants().OfType<InspectorV3SongView>().Single(v => v.IsEffectivelyVisible);
            var strip = song.GetVisualDescendants().OfType<ScrollViewer>().Single(s => s.Name == "V3SongStrip");
            Assert.Equal(0, strip.Offset.X, 0.5);
            places.Current = places.Rows[^1];
            HeadlessSettle.Settle(window);

            Assert.True(strip.Offset.X > 10, $"the strip stayed at {strip.Offset.X} for the last block");
        });

    public static TheoryData<double, int> MixerCases()
    {
        var cases = new TheoryData<double, int>();
        foreach (var width in (double[])[600, 860, 1040, 1400])
        {
            foreach (var stems in (int[])[2, 6, 12]) cases.Add(width, stems);
        }
        return cases;
    }

    /// <summary>#1632: on the bottom dock every Levels row (the four group heads and the stems) keeps one compact line, no
    ///     name is cut, and every fader starts at the same x.</summary>
    [Theory]
    [MemberData(nameof(MixerCases))]
    public async Task TheMixer_KeepsEveryLevelRowOnOneLine_WithWholeNamesAndAlignedFaders(double width, int stems) =>
        await WithStems(InspectorDock.Bottom, width, 640, stems, levels =>
        {
            var rows = CompactRows(levels, $"{stems} stems, {width} px");
            // The seed has no audio, so the Recording head is "Attach audio", not a row: the stems, Chart, My guitar and Master.
            Assert.True(rows.Count >= stems + 3, $"only {rows.Count} level rows for {stems} stems");
            Assert.All(rows, lines => Assert.Equal(1, lines));
            var faders = levels.GetVisualDescendants().OfType<InspectorV3MixerRow>().Where(r => r.IsEffectivelyVisible)
                .Select(r => r.Children[1].TranslatePoint(default, levels)!.Value.X).ToList();
            Assert.True(faders.Max() - faders.Min() < 1, $"the faders start between {faders.Min()} and {faders.Max()} px ({stems} stems, {width} px)");
        });

    /// <summary>The side dock keeps twelve stems as compact rows; at 320 px the buttons go under the fader. At 460 px
    ///     English rows keep one line; German's longer names may wrap, which the row checks still cover.</summary>
    [Theory]
    [InlineData(460, false)]
    [InlineData(320, true)]
    public async Task TheSideMixer_HasCompactRows_AndWrapsTheButtonsWhenNarrow(double width, bool wraps) =>
        await WithStems(InspectorDock.Side, width, 795, 12, levels =>
        {
            var lines = CompactRows(levels, $"side, {width} px");
            Assert.True(lines.Count >= 15, $"only {lines.Count} level rows");
            if (wraps || CultureInfo.CurrentUICulture.Name == "en-US") Assert.Equal(wraps, lines.Any(l => l > 1));
        });

    /// <summary>Checks every level row: its name is whole, nothing reaches past its edge, and a one-line row is at most
    ///     30 px tall. Returns each row's line count.</summary>
    private static List<int> CompactRows(Control levels, string where)
    {
        var lines = new List<int>();
        foreach (var row in levels.GetVisualDescendants().OfType<InspectorV3MixerRow>().Where(r => r.IsEffectivelyVisible))
        {
            var name = row.Children[0] as TextBlock ?? row.Children[0].GetVisualDescendants().OfType<TextBlock>().First();
            Assert.True(name.Bounds.Width + 0.5 >= TextWidth(name), $"'{name.Text}' is cut to {name.Bounds.Width} px ({where})");
            foreach (var part in row.Children)
                Assert.True(part.Bounds.Right <= row.Bounds.Width + 0.5, $"a part of '{name.Text}' ends at {part.Bounds.Right} of {row.Bounds.Width} px ({where})");
            if (row.Lines == 1) Assert.InRange(row.Bounds.Height, 24, 30);
            lines.Add(row.Lines);
        }
        return lines;
    }

    /// <summary>Opens the Mixer's Stems tab with <paramref name="stems" /> stem rows under the Recording group, then runs
    ///     <paramref name="check" /> on the Levels section.</summary>
    private static async Task WithStems(InspectorDock dock, double width, double height, int stems, Action<Control> check) =>
        await InInspector(dock, width, height, (view, vm, _, selection, window) =>
        {
            selection.ClearSelections();
            vm.SelectedTabIndex = InspectorViewModel.MixerTabIndex;
            vm.MixerSections.ChooseCommand.Execute(MixerSection.Stems);
            WaitForStemMixer(window);
            var rows = vm.MixerSections.V3!.RecordingRows;
            string[] names = ["Original", "Bass", "Drums", "Other", "Vocals", "Lead", "Rhythm", "Piano", "Crowd", "Guitar", "Keys", "Strings"];
            var added = names.Take(stems).Select(n => MixerV3Channel.Stem(new StemTrackViewModel(new FakeAudioPlaybackService(), new Stem { Name = n, Volume = 1 },
                DotCharter.Localization.LocalizationService.Instance))).ToList();
            try
            {
                foreach (var row in added) rows.Add(row);
                HeadlessSettle.Settle(window);

                var mixer = view.GetVisualDescendants().OfType<InspectorV3MixerView>().Single(v => v.IsEffectivelyVisible);
                check(mixer.GetVisualDescendants().OfType<InspectorV3Section>().Single(c => c.Name == "V3MixerLevels"));
            }
            finally
            {
                foreach (var row in added) rows.Remove(row);
            }
        });

    /// <summary>
    ///     The mixer's channel list is rebuilt from the stem mixer's tracks, and the stem mixer rebuilds on a worker thread
    ///     whenever the project changes (the seed does that, and so does the previous case's restore). A rebuild landing after the
    ///     case inserted its rows wiped them. Pump the UI thread until the rebuild has finished, then insert.
    /// </summary>
    private static void WaitForStemMixer(Window window)
    {
        var stemMixer = InspectorCaptureFixture.Services.GetRequiredService<StemMixerViewModel>();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Dispatcher.UIThread.RunJobs();
        while (stemMixer.IsRebuilding)
        {
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(60), "Deadlock detector: the stem mixer never finished rebuilding.");
            Thread.Sleep(2);
            Dispatcher.UIThread.RunJobs();
        }

        HeadlessSettle.Settle(window);
    }

    private static double TextWidth(TextBlock text) =>
        new FormattedText(text.Text ?? "", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(text.FontFamily, text.FontStyle, text.FontWeight), text.FontSize, null).WidthIncludingTrailingWhitespace;

    private static T Shown<T>(Control root, string name) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name && c.IsEffectivelyVisible);

    /// <summary>The visible Sound layout's page scroller.</summary>
    private static ScrollViewer PageScroller(Control root) =>
        root.GetVisualDescendants().OfType<InspectorV2Host>().Single().GetVisualDescendants().OfType<ScrollViewer>()
            .First(s => s.IsEffectivelyVisible && s.TemplatedParent is null && s.Extent.Height > 0);

    /// <summary>The real Inspector with layout A on <paramref name="dock" /> over the seeded chart, in a window of the given size.</summary>
    private static Task InInspector(InspectorDock dock, double width, double height,
        Action<InspectorView, InspectorViewModel, ChartLevel, ISelectionService, Window> body) =>
        HeadlessSessionFixture.Dispatch(() =>
        {
            var services = InspectorCaptureFixture.Services;
            var state = services.GetRequiredService<ProjectState>();
            var selection = services.GetRequiredService<ISelectionService>();
            var vm = InspectorCaptureFixture.Inspector;
            var layouts = vm.SoundV2.Layouts;
            var (oldProject, oldArrangement) = (state.ActiveProject, state.ActiveArrangement);
            var restoreLayouts = InspectorCaptureFixture.KeepDockLayouts(layouts);
            var level = InspectorCaptureFixture.Seed(state);
            var view = new InspectorView { DataContext = vm };
            var window = InspectorCaptureFixture.NewWindow(width, height, view);
            try
            {
                layouts.SetDock(dock);
                layouts.Selected = layouts.Options.First(o => o.Key == "A");
                window.Show();
                HeadlessSettle.Settle(window);
                body(view, vm, level, selection, window);
            }
            finally
            {
                window.Close();
                selection.ClearSelections();
                vm.SelectedTabIndex = 0;
                restoreLayouts();
                state.ActiveProject = oldProject;
                state.ActiveArrangement = oldArrangement;
            }
        }, CancellationToken.None);
}
