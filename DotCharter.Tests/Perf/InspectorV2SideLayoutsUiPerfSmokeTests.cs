using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using DotCharter.Localization;
using DotCharter.Presentation.Fakes;
using DotCharter.Presentation.Fakes.Editor.InspectorV2;
using DotCharter.Presentation.Screens.Editor.InspectorV2;
using DotCharter.UI.Controls.InspectorV3;
using DotCharter.UI.Views.Editor.InspectorV2;
using DotCharter.UI.Views.Editor.InspectorV3;

namespace DotCharter.Tests.Perf;

/// <summary>
///     Inspector v3 side layouts A to D at a real side-dock size (460 × 790) and a short one
///     (380 × 560): every fake sound measures non-zero; C and D stand the board upright; B's tab strip is never
///     below the fold; D keeps the neck in view while Technique scrolls, with the findings strip right under it; the
///     upright neck's cells line up with its strings; and staged edits survive a switch through every side layout.
/// </summary>
[Collection("HeadlessUI")]
public sealed class InspectorV2SideLayoutsUiPerfSmokeTests
{
    private static readonly string[] SideKeys = ["A", "B", "C", "D"];

    public static TheoryData<string, string, int, int> Cases()
    {
        var data = new TheoryData<string, string, int, int>();
        foreach (var key in SideKeys)
        {
            foreach (var variant in FakeInspectorSoundSource.Variants)
            {
                data.Add(key, variant.Name, 460, 790);
                data.Add(key, variant.Name, 380, 560);
            }
        }
        return data;
    }

    private static InspectorLayoutView Layout(string key) =>
        InspectorLayoutViews.All.Single(l => l.Option.Dock == InspectorDock.Side && l.Option.Key == key);

    private static InspectorSoundViewModel Vm(FakeInspectorSoundSource source) =>
        new(source, FakeLocalization.English(), TimeProvider.System);

    private static T Named<T>(Control root, string name) where T : Control =>
        root.GetVisualDescendants().OfType<T>().First(c => c.Name == name);

    private static Rect InWindow(Control control, Window window) =>
        new(control.TranslatePoint(default, window) ?? default, control.Bounds.Size);

    private static void Run(Control view, int width, int height, Action<Window> check)
    {
        var window = new Window { Width = width, Height = height, Content = view };
        window.Show();
        try
        {
            window.UpdateLayout();
            check(window);
        }
        finally
        {
            window.Close();
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task EverySideLayout_MeasuresForEverySound_AndKeepsItsControlsAboveTheFold(string key, string variant, int width, int height) =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var source = FakeInspectorSoundSource.Variants.Single(v => v.Name == variant).Create();
            var view = Layout(key).Create();
            view.DataContext = Vm(source);
            Run(view, width, height, window =>
            {
                var name = $"side {key} / {variant} at {width}x{height}";
                Assert.True(view.Bounds is { Width: > 1, Height: > 1 }, $"{name} laid out as {view.Bounds}");
                if (source.Current.Kind is not (SoundKind.Note or SoundKind.Chord)) return;
                var board = view.GetVisualDescendants().OfType<InspectorV3Board>().First(b => b.IsEffectivelyVisible);
                Assert.True(board.Bounds is { Width: > 1, Height: > 1 }, $"{name}: the board measured {board.Bounds}");
                Assert.Equal(key is "C" or "D", board.IsUpright);
                if (key == "B") Assert.True(Named<StackPanel>(view, "V3TabStrip").Bounds.Height > 1, $"{name}: the tab strip did not measure");
                if (key == "D")
                {
                    var body = InWindow(Named<ScrollViewer>(view, "SideHybridBody"), window);
                    Assert.True(body.Height > 20 && body.Bottom <= height, $"{name}: the Technique pane sits at {body}");
                }
            });
        }, CancellationToken.None);

    [Theory]
    [InlineData(460, 790)]
    [InlineData(380, 440)]
    public async Task SideTabs_ScrollTheTabStripIntoReach_UnderATallShape(int width, int height) =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var view = Layout("B").Create();
            view.DataContext = Vm(FakeInspectorSoundSource.Variants.Single(v => v.Name == "EightString").Create());
            Run(view, width, height, window =>
            {
                var scroll = Named<ScrollViewer>(view, "SideTabsScroll");
                scroll.Offset = new Vector(0, 10_000);
                window.UpdateLayout();
                var strip = InWindow(Named<StackPanel>(view, "V3TabStrip"), window);
                var body = InWindow(scroll, window);
                Assert.True(strip.Height > 1 && strip.Bottom <= body.Bottom + 1, $"scrolled to the end, the tab strip sits at {strip}, outside {body}");
            });
        }, CancellationToken.None);

    [Fact]
    public async Task HybridAt460x790_KeepsTheNeckInView_WhileTechniqueScrolls_FindingsRightUnderIt() =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var view = Layout("D").Create();
            view.DataContext = Vm(FakeInspectorSoundSource.Finding());
            Run(view, 460, 790, window =>
            {
                var neck = Named<Border>(view, "SideHybridShape");
                var findings = Named<InspectorV3FindingStripView>(view, "SideHybridStrip");
                var technique = Named<InspectorV3Section>(view, "HybridTechnique");
                var body = Named<ScrollViewer>(view, "SideHybridBody");
                body.Offset = new Vector(0, 10_000);
                window.UpdateLayout();

                var n = InWindow(neck, window);
                var f = InWindow(findings, window);
                var t = InWindow(technique, window);
                Assert.True(n.Top >= 0 && n.Bottom <= 790, $"the neck scrolled to {n}");
                Assert.InRange(f.Top - n.Bottom, 0, 12);
                Assert.True(findings.IsEffectivelyVisible && f.Height > 1, $"the strip measured {f}");
                Assert.True(f.Bottom <= InWindow(body, window).Top + 1, $"the findings ({f}) are not above the scrolling body");
                Assert.True(technique.IsEffectivelyVisible && t.Height > 1, $"Technique measured {t}");
            });
        }, CancellationToken.None);

    [Fact]
    public async Task SideStack_ListsTheSectionsInTheDesignsOrder_AndShowsFullBoardAt460() =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var view = Layout("A").Create();
            view.DataContext = Vm(FakeInspectorSoundSource.Chord());
            Run(view, 460, 790, _ =>
            {
                var order = Named<InspectorV3FlowPanel>(view, "FlowPanel").Children.Where(c => c.IsVisible).Select(c => c.Name).ToList();
                Assert.Equal(["FlowShape", "FlowTechnique", "FlowFindings", "FlowBends"], order);
                var full = Named<Button>(view, "V3ShapeFull");
                Assert.True(full.IsEffectivelyVisible && full.Bounds is { Width: > 1, Height: > 1 }, $"Full board measured {full.Bounds}");
            });
        }, CancellationToken.None);

    [Theory]
    [InlineData("C", true)]
    [InlineData("D", false)]
    public async Task ANoteInSideCOrD_ShowsTheFlowLayoutsSections_WithAStandingBoardInC(string key, bool upright) =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var picked = Layout(key).Option;
            var host = new InspectorV2Host { DataContext = Vm(FakeInspectorSoundSource.Note()), Active = picked };
            Run(host, 460, 790, _ =>
            {
                Assert.Equal(Layout("A").Option, host.Shown);
                var note = host.ViewOf(host.Shown)!.GetVisualDescendants().OfType<InspectorV3NoteView>().Single();
                Assert.Equal(upright, note.IsUpright);
                var board = note.GetVisualDescendants().OfType<InspectorV3Board>().Single();
                Assert.Equal(upright, board.IsUpright);
                Assert.True(board.Bounds is { Width: > 1, Height: > 1 }, $"side {key}: the note's board measured {board.Bounds}");
            });
        }, CancellationToken.None);

    [Fact]
    public async Task ANoteInSideA_ShowsPositionAndFingering_WithLengthOnTheFretRow() =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var view = Layout("A").Create();
            view.DataContext = Vm(FakeInspectorSoundSource.Note());
            Run(view, 460, 790, _ =>
            {
                var order = Named<InspectorV3FlowPanel>(view, "FlowPanel").Children.Where(c => c.IsVisible).Select(c => c.Name).ToList();
                Assert.Equal(["FlowNote", "FlowTechnique", "FlowBends"], order);
                var note = view.GetVisualDescendants().OfType<InspectorV3NoteView>().Single();
                Assert.True(note.Bounds is { Width: > 1, Height: > 1 }, $"the Position section measured {note.Bounds}");
                Assert.False(note.IsLengthOwnRow);
                Assert.True(Named<Grid>(view, "V3TechniqueSlideTo").IsEffectivelyVisible);
            });
        }, CancellationToken.None);

    [Fact]
    public async Task SeveralSoundsInSideA_SetTheFlagsTwoToARow_WithLabelsBesideTheChoices() =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var view = Layout("A").Create();
            view.DataContext = Vm(FakeInspectorSoundSource.Variants.Single(v => v.Name == "Multi").Create());
            Run(view, 460, 790, _ =>
            {
                var setAll = view.GetVisualDescendants().OfType<InspectorV3SetAllView>().Single();
                Assert.True(setAll.Bounds is { Width: > 1, Height: > 1 }, $"Set on all measured {setAll.Bounds}");
                Assert.False(setAll.IsNarrow);
                Assert.Equal(2, setAll.FlagColumns);
                Assert.True(Named<Grid>(view, "V3Move").Bounds is { Width: > 1, Height: > 1 });
            });
        }, CancellationToken.None);

    /// <summary>The design's segments take at least their caption's width, so "Notes and chords" or "Fret-hand" never clip.</summary>
    [Theory]
    [InlineData(InspectorDock.Side, 460, 790)]
    [InlineData(InspectorDock.Side, 380, 560)]
    [InlineData(InspectorDock.Bottom, 600, 524)]
    public async Task SetOnAll_CutsNoCaption(InspectorDock dock, int width, int height) =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var view = InspectorLayoutViews.All.Single(l => l.Option.Dock == dock && l.Option.Key == "A").Create();
            view.DataContext = Vm(FakeInspectorSoundSource.Variants.Single(v => v.Name == "Multi").Create());
            Run(view, width, height, window =>
            {
                var setAll = view.GetVisualDescendants().OfType<InspectorV3SetAllView>().Single();
                var segments = setAll.GetVisualDescendants().OfType<InspectorV3SegPanel>().SelectMany(p => p.Children).ToList();
                Assert.True(segments.Count >= 20, $"found {segments.Count} segments");
                var right = InWindow(setAll, window).Right;
                foreach (var segment in segments)
                {
                    var caption = segment.GetVisualDescendants().OfType<TextBlock>().First();
                    Assert.True(segment.Bounds.Width + 0.5 >= segment.DesiredSize.Width, $"\"{caption.Text}\" is cut: {segment.Bounds.Width:0.#} < {segment.DesiredSize.Width:0.#}");
                    Assert.True(InWindow(segment, window).Right <= right + 0.5, $"\"{caption.Text}\" runs past the section");
                }
            });
        }, CancellationToken.None);

    [Theory]
    [InlineData("C")]
    [InlineData("D")]
    public async Task TheUprightNecksFingers_ArePlainPickCells_AndMeasure(string key) =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var view = Layout(key).Create();
            view.DataContext = Vm(FakeInspectorSoundSource.Chord());
            Run(view, 460, 790, _ =>
            {
                var fingers = Named<Grid>(view, "V3NeckFingers").GetVisualDescendants().OfType<ComboBox>().ToList();
                Assert.Equal(6, fingers.Count);
                var plain = view.FindResource("V3Select");
                Assert.All(fingers, f => Assert.Same(plain, f.Theme));
                Assert.All(fingers, f => Assert.True(f.Bounds is { Width: > 1, Height: > 1 }, $"a finger cell measured {f.Bounds}"));
            });
        }, CancellationToken.None);

    [Theory]
    [InlineData("C")]
    [InlineData("D")]
    public async Task TheUprightNecksCells_LineUpWithItsStrings(string key) =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var view = Layout(key).Create();
            view.DataContext = Vm(FakeInspectorSoundSource.Variants.Single(v => v.Name == "EightString").Create());
            Run(view, 460, 790, window =>
            {
                var board = Named<InspectorV3Board>(view, "V3NeckBoard");
                var names = Named<Grid>(view, "V3NeckNames").GetVisualDescendants().OfType<Button>().ToList();
                var frets = Named<Grid>(view, "V3NeckFrets").GetVisualDescendants().OfType<TextBox>().ToList();
                Assert.Equal(8, names.Count);
                Assert.Equal(8, frets.Count);
                var b = InWindow(board, window);
                var column = (b.Width - board.UprightGutter - 6) / 8;
                for (var i = 0; i < names.Count; i++)
                {
                    var stringX = b.Left + board.UprightGutter + column * (i + 0.5);
                    Assert.InRange(InWindow(names[i], window).Center.X - stringX, -column / 8, column / 8);
                    Assert.InRange(InWindow(frets[i], window).Center.X - stringX, -column / 8, column / 8);
                }
            });
        }, CancellationToken.None);

    [Fact]
    public async Task SideTabs_TheStripStandsInForTheFindingsTab_AndANoteHasTechniqueAndBendsOnly() =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var source = FakeInspectorSoundSource.Finding();
            var view = (InspectorSideTabsView)Layout("B").Create();
            view.DataContext = Vm(source);
            Run(view, 460, 790, window =>
            {
                Assert.True(Named<InspectorV3FindingStripView>(view, "V3TabsStrip").IsEffectivelyVisible);
                Assert.False(Named<Button>(view, "V3TabFindings").IsEffectivelyVisible);
                Assert.True(Named<InspectorV3TechniqueView>(view, "V3TabTechniqueBody").IsEffectivelyVisible);

                source.Show(FakeInspectorSoundSource.Note().Current);
                window.UpdateLayout();
                Assert.Equal(["technique", "bends"], Named<InspectorV3TabsBody>(view, "SideTabsBody").ShownTabs);
                Assert.Equal(LocalizationService.Instance["InspectorV2_Section_PositionFingering"], Named<InspectorV3Section>(view, "V3TabsLeadSection").Title);
            });
        }, CancellationToken.None);

    /// <summary>The design's layout B puts every section of an empty selection or of several sounds in a tab of its own.</summary>
    [Theory]
    [InlineData(FakeVariantNames.Empty, new[] { "nextUp", "readiness", "library" })]
    [InlineData("Multi", new[] { "move", "setAll", "selection" })]
    public async Task SideTabs_NothingAndSeveral_PutEachSectionInATab(string variant, string[] tabs) =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var source = FakeInspectorSoundSource.Variants.Single(v => v.Name == variant).Create();
            var host = new InspectorV2Host { DataContext = Vm(source), Active = Layout("B").Option };
            Run(host, 460, 790, _ =>
            {
                var body = Named<InspectorV3TabsBody>(host, "SideTabsBody");
                Assert.True(body.IsEffectivelyVisible, "side B fell back to layout A");
                Assert.Equal(tabs, body.ShownTabs);
                Assert.False(Named<InspectorV3Section>(host, "V3TabsLeadSection").IsVisible);
                var pane = Named<Border>(host, "V3TabsPane");
                Assert.True(pane.Bounds.Height > 1, "the tab pane has no height");
            });
        }, CancellationToken.None);

    [Fact]
    public async Task SideTabs_ShowAThumbWhenTheBodyScrolls() =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var view = (InspectorSideTabsView)Layout("B").Create();
            view.DataContext = Vm(FakeInspectorSoundSource.Chord());
            Run(view, 380, 420, window =>
            {
                var scroll = Named<ScrollViewer>(view, "SideTabsScroll");
                Assert.True(scroll.Extent.Height > scroll.Viewport.Height + 1, "the body does not scroll at this size");
                scroll.Offset = new Vector(0, 10);
                window.UpdateLayout();
                Assert.True(Named<Border>(view, "SideTabsThumb").IsVisible);
            });
        }, CancellationToken.None);

    [Fact]
    public async Task SwitchingThroughEverySideLayout_KeepsTheStagedEdits() =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var vm = Vm(FakeInspectorSoundSource.Chord());
            var host = new InspectorV2Host { DataContext = vm, Active = InspectorLayoutViews.Options[0] };
            Run(host, 460, 790, window =>
            {
                vm.Pick(new InspectorBoardPick(5, 3, Edit: true));
                vm.Columns.Single(r => r.Index == 2).GhostCommand!.Execute(2);
                var staged = vm.Edits.Count;
                Assert.True(staged >= 2);
                foreach (var key in SideKeys)
                {
                    var option = Layout(key).Option;
                    host.Active = option;
                    window.UpdateLayout();
                    Assert.Equal(staged, vm.Edits.Count);
                    var view = host.ViewOf(option)!;
                    var count = view.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "SoundFooterCount");
                    Assert.True(count.IsEffectivelyVisible, $"side {key}: the footer count is hidden");
                    Assert.Equal(vm.PendingSummary, count.Text);
                }
            });
        }, CancellationToken.None);
}
