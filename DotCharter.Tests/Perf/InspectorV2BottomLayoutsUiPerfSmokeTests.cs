using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using DotCharter.Presentation.Fakes;
using DotCharter.Presentation.Fakes.Editor.InspectorV2;
using DotCharter.Presentation.Screens.Editor.InspectorV2;
using DotCharter.UI.Controls;
using DotCharter.UI.Controls.InspectorV3;
using DotCharter.UI.Views.Editor.InspectorV2;
using DotCharter.UI.Views.Editor.InspectorV3;

namespace DotCharter.Tests.Perf;

/// <summary>
///     Inspector v2's bottom layouts B Split, C Dense table and D Hybrid (#1471): each builds, attaches and
///     measures non-zero for every fake sound at the bottom dock's real size; B and D fit it without
///     scrolling (the footer stays inside the view); D drops its board when the height left is short and
///     shows it when there is room; every icon cell and icon header of C and D is named for its tooltip and
///     for screen readers; and switching to and from each layout keeps the staged edits.
/// </summary>
[Collection("HeadlessUI")]
public sealed class InspectorV2BottomLayoutsUiPerfSmokeTests
{
    private static readonly string[] Bottom = ["B", "C", "D"];

    public static TheoryData<string, string> Cases()
    {
        var data = new TheoryData<string, string>();
        foreach (var key in Bottom)
        {
            foreach (var variant in FakeInspectorSoundSource.Variants) data.Add(key, variant.Name);
        }
        return data;
    }

    private static InspectorLayoutView Layout(string key) =>
        InspectorLayoutViews.All.Single(l => l.Option is { Dock: InspectorDock.Bottom } && l.Option.Key == key);

    private static InspectorSoundViewModel Vm(FakeInspectorSoundSource source) =>
        new(source, FakeLocalization.English(), TimeProvider.System);

    private static void Shown(Control view, int width, int height, Action check)
    {
        var window = new Window { Width = width, Height = height, Content = view };
        window.Show();
        try
        {
            window.UpdateLayout();
            check();
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public async Task ANoteInBottomA_PutsItsPositionSectionInAColumn_BesideTechnique() =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var view = InspectorLayoutViews.All.Single(l => l.Option is { Dock: InspectorDock.Bottom, Key: "A" }).Create();
            view.DataContext = Vm(FakeInspectorSoundSource.Note());
            Shown(view, 600, 524, () =>
            {
                Control Named(string name) => view.GetVisualDescendants().OfType<Control>().First(c => c.Name == name);
                var position = Named("FlowNote");
                var technique = Named("FlowTechnique");
                Assert.False(Named("FlowShape").IsVisible);
                Assert.True(position.Bounds is { Width: > 1, Height: > 1 } && Named("V3NoteBoard").Bounds is { Width: > 1, Height: > 1 },
                    $"the Position section measured {position.Bounds}");
                Assert.Equal(position.Bounds.Top, technique.Bounds.Top, 1);
                Assert.True(technique.Bounds.Left >= position.Bounds.Right, $"Technique at {technique.Bounds} overlaps Position at {position.Bounds}");
                Assert.True(view.GetVisualDescendants().OfType<InspectorV3NoteView>().Single().IsLengthOwnRow);
            });
        }, CancellationToken.None);

    [Theory]
    [InlineData("C", "Multi")]
    [InlineData("D", "Multi")]
    [InlineData("C", FakeVariantNames.Empty)]
    public async Task SeveralSoundsNoneOrANote_ShowTheFlowLayoutsSections_WhateverLayoutIsPicked(string key, string variant) =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var vm = Vm(FakeInspectorSoundSource.Variants.Single(v => v.Name == variant).Create());
            var picked = Layout(key).Option;
            var host = new InspectorV2Host { DataContext = vm, Active = picked };
            Shown(host, 600, 524, () =>
            {
                var flow = InspectorLayoutViews.Options.First(o => o is { Dock: InspectorDock.Bottom, Key: "A" });
                Assert.Equal(flow, host.Shown);
                // the picked layout is not on screen (the host builds only the layout it shows).
                Assert.False(host.ViewOf(picked) is { IsVisible: true });
                var view = host.ViewOf(flow)!;
                var names = variant switch
                {
                    "Multi" => (string[])["FlowMove", "FlowSetAll", "FlowSelection"],
                    "Note" => ["FlowNote", "FlowTechnique"],
                    _ => ["FlowNext", "FlowReadiness", "FlowLibrary"]
                };
                foreach (var name in names)
                {
                    var section = view.GetVisualDescendants().OfType<InspectorV3Section>().Single(c => c.Name == name);
                    Assert.True(section.IsEffectivelyVisible && section.Bounds is { Width: > 1, Height: > 1 }, $"{name} measured {section.Bounds}");
                }
                Assert.DoesNotContain(view.GetVisualDescendants().OfType<InspectorV3Section>(),
                    s => (s.Name is "FlowShape" || s.Name == "FlowTechnique" && variant != "Note") && s.IsVisible);
                if (variant == "Multi") Assert.True(view.GetVisualDescendants().OfType<InspectorV3SetAllView>().Single().IsNarrow);
                if (variant == "Multi")
                {
                    // The design's findings: a pill in the head and a Findings row with Review in Selection.
                    foreach (var name in (string[])["V3HeadMultiFindings", "V3SelectionFindings", "V3SelectionReview"])
                    {
                        var part = host.GetVisualDescendants().OfType<Control>().First(c => c.Name == name);
                        Assert.True(part.IsEffectivelyVisible && part.Bounds is { Width: > 1, Height: > 1 }, $"{name} measured {part.Bounds}");
                    }
                }
            });
        }, CancellationToken.None);

    /// <summary>A note in C or D keeps the picked layout and gets the design's dense note form in place of the string table.</summary>
    [Theory]
    [InlineData("C")]
    [InlineData("D")]
    public async Task ANote_InCOrD_ShowsTheDenseNoteForm(string key) =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var picked = Layout(key).Option;
            var host = new InspectorV2Host { DataContext = Vm(FakeInspectorSoundSource.Note()), Active = picked };
            Shown(host, 600, 524, () =>
            {
                Assert.Equal(picked, host.Shown);
                var view = host.ViewOf(picked)!;
                Control Named(string name) => view.GetVisualDescendants().OfType<Control>().First(c => c.Name == name);
                Assert.False(Named("DenseTable").IsVisible);
                var form = view.GetVisualDescendants().OfType<InspectorV3NoteDenseView>().Single();
                Assert.Equal(key == "D", form.IsHybrid);
                foreach (var name in (string[])["V3NoteDenseStrings", "V3NoteDenseFret", "V3NoteDenseFingers", "V3NoteDensePicks", "V3NoteDenseBoard"])
                {
                    var part = Named(name);
                    Assert.True(part.IsEffectivelyVisible && part.Bounds is { Width: > 1, Height: > 1 }, $"{key}: {name} measured {part.Bounds}");
                }
                var techniques = Named(key == "D" ? "V3NoteDenseRows" : "V3NoteDenseCells");
                Assert.True(techniques.IsEffectivelyVisible && techniques.Bounds is { Width: > 1, Height: > 1 }, $"{key}: the techniques measured {techniques.Bounds}");
                Assert.Equal(key == "D", Named("V3NoteDenseFlags").IsEffectivelyVisible);
            });
        }, CancellationToken.None);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task EveryBottomLayout_MeasuresAtTheDocksSize_AndKeepsItsFooterInView(string key, string variant) =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var source = FakeInspectorSoundSource.Variants.Single(v => v.Name == variant).Create();
            var view = Layout(key).Create();
            view.DataContext = Vm(source);
            Shown(view, 1040, 420, () =>
            {
                var name = $"bottom {key} / {variant} at 1040x420";
                Assert.True(view.Bounds is { Width: > 1, Height: > 1 }, $"{name} laid out as {view.Bounds}");
                var footer = view.GetVisualDescendants().OfType<Control>().Single(p => p.Name == "SoundFooter");
                // The design has no footer bar while nothing is selected.
                if (variant == FakeVariantNames.Empty)
                {
                    Assert.False(footer.IsEffectivelyVisible, $"{name}: a footer shows with nothing selected");
                    return;
                }
                var bottom = footer.TranslatePoint(new Point(0, footer.Bounds.Height), view)!.Value.Y;
                Assert.True(footer.Bounds.Height > 1 && bottom <= view.Bounds.Height + 0.5,
                    $"{name}: the footer ends at {bottom:0.#} in a {view.Bounds.Height:0.#} px view");
            });
        }, CancellationToken.None);

    /// <summary>The design's note head prints the pitch in its string's colour; a chord's name stays plain.</summary>
    [Fact]
    public async Task TheNoteHead_PrintsThePitchInItsStringsColour() =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var source = FakeInspectorSoundSource.Note();
            var vm = Vm(source);
            var view = Layout("A").Create();
            view.DataContext = vm;
            Shown(view, 600, 524, () =>
            {
                var head = view.GetVisualDescendants().OfType<InspectorV3HeadView>().First();
                var expected = DotCharter.UI.Controls.Themes.ChartTheme.StringBrushFor(vm.NoteRow!.Index, vm.Board.Colors).Color;
                Assert.Equal(expected, Assert.IsAssignableFrom<Avalonia.Media.ISolidColorBrush>(head.NameBrush).Color);

                source.Show(FakeInspectorSoundSource.Chord().Current);
                view.UpdateLayout();
                Assert.NotEqual(expected, (head.NameBrush as Avalonia.Media.ISolidColorBrush)?.Color);
            });
        }, CancellationToken.None);

    /// <summary>The design's Position &amp; fingering header carries "Import…", which opens the note's imported values.</summary>
    [Fact]
    public async Task TheNotesPositionSection_OffersImport() =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var view = Layout("A").Create();
            view.DataContext = Vm(FakeInspectorSoundSource.Note());
            Shown(view, 600, 524, () =>
            {
                var import = view.GetVisualDescendants().OfType<InspectorV3ImportButton>().Single(b => b.Name == "FlowNoteImport");
                Assert.True(import.IsEffectivelyVisible && import.Bounds is { Width: > 1, Height: > 1 }, $"Import measured {import.Bounds}");
                import.Open();
                Assert.NotNull(import.Values);
            });
        }, CancellationToken.None);

    /// <summary>
    ///     The design's C ends the Frets / Name line with a Bends picker and puts the findings strip right under the
    ///     table; D's whole-chord panel ends with the compact bends, and both legends name the Ghost column.
    /// </summary>
    [Fact]
    public async Task LayoutsCAndD_ReachChordBends_AndCKeepsTheStripUnderTheTable() =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            foreach (var key in (string[])["C", "D"])
            {
                var view = Layout(key).Create();
                view.DataContext = Vm(FakeInspectorSoundSource.Finding());
                Shown(view, 1000, 524, () =>
                {
                    var foot = view.GetVisualDescendants().OfType<InspectorV3ShapeFootView>().Single();
                    Assert.Equal(key == "C", foot.Bends.IsEffectivelyVisible);
                    if (key == "C") Assert.True(foot.Bends.Bounds is { Width: > 1, Height: > 1 }, $"the Bends picker measured {foot.Bends.Bounds}");
                    var compact = view.GetVisualDescendants().OfType<InspectorV3BendsView>().Where(b => b.IsCompact && b.IsEffectivelyVisible).ToList();
                    Assert.Equal(key == "D" ? 1 : 0, compact.Count);
                    foreach (var bends in compact) Assert.True(bends.Bounds is { Width: > 1, Height: > 1 }, $"D's bends measured {bends.Bounds}");
                    var legend = view.GetVisualDescendants().OfType<ItemsControl>().Single(i => i.Name == "V3DenseLegend");
                    Assert.True(legend.IsEffectivelyVisible, $"{key} hides its legend");
                    Assert.Contains(legend.Items.OfType<SoundColumn>(), c => c.Field == PendingFields.Ghost);
                    if (key != "C") return;
                    var card = view.GetVisualDescendants().OfType<ScrollViewer>().Single(s => s.Name == "DenseScroll");
                    var strip = view.GetVisualDescendants().OfType<Panel>().Single(p => p.Name == "DenseStripHost");
                    var cardBottom = card.TranslatePoint(new Point(0, card.Bounds.Height), view)!.Value.Y;
                    var stripTop = strip.TranslatePoint(default, view)!.Value.Y;
                    Assert.InRange(stripTop - cardBottom, -0.5, 0.5);
                    Assert.True(card.Extent.Height <= card.Viewport.Height + 0.5, "the short table scrolls");
                    Assert.True(view.Bounds.Height - (stripTop + strip.Bounds.Height) > 60, "the strip sits at the bottom, not under the table");
                });
            }
        }, CancellationToken.None);

    /// <summary>D drops the board under the table when the body is too short for it, so the Frets / Name line stays in view.</summary>
    [Theory]
    [InlineData(524, false)]
    [InlineData(900, true)]
    public async Task LayoutD_ShowsTheBoardOnlyWhenItFits(int height, bool board) =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var view = Layout("D").Create();
            view.DataContext = Vm(FakeInspectorSoundSource.Chord());
            Shown(view, 1000, height, () =>
            {
                var dense = view.GetVisualDescendants().OfType<InspectorV3DenseView>().Single(d => d.IsEffectivelyVisible);
                Assert.Equal(board, dense.ShowsBoard);
                var scroll = view.GetVisualDescendants().OfType<ScrollViewer>().Single(s => s.Name == "DenseScroll");
                var foot = view.GetVisualDescendants().OfType<InspectorV3ShapeFootView>().Single();
                var footBottom = foot.TranslatePoint(new Point(0, foot.Bounds.Height), scroll)!.Value.Y;
                Assert.True(footBottom <= scroll.Viewport.Height + 0.5, $"the Frets / Name line ends at {footBottom:0.#} in a {scroll.Viewport.Height:0.#} px body");
            });
        }, CancellationToken.None);

    /// <summary>Bottom B, like side B, gives each section of an empty selection or of several sounds a tab.</summary>
    [Theory]
    [InlineData(FakeVariantNames.Empty, new[] { "nextUp", "readiness", "library" })]
    [InlineData("Multi", new[] { "move", "setAll", "selection" })]
    public async Task LayoutB_NothingAndSeveral_PutEachSectionInATab(string variant, string[] tabs) =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var vm = Vm(FakeInspectorSoundSource.Variants.Single(v => v.Name == variant).Create());
            var host = new InspectorV2Host { DataContext = vm, Active = Layout("B").Option };
            Shown(host, 1040, 420, () =>
            {
                var body = host.GetVisualDescendants().OfType<InspectorV3TabsBody>().Single();
                Assert.True(body.IsEffectivelyVisible, "bottom B fell back to layout A");
                Assert.Equal(tabs, body.ShownTabs);
                var pane = host.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "V3TabsPane");
                Assert.True(pane.Bounds is { Width: > 1, Height: > 1 }, $"the tab pane measured {pane.Bounds}");
            });
        }, CancellationToken.None);

    [Theory]
    [InlineData("C", 1200, true, false)]
    [InlineData("C", 600, false, true)]
    [InlineData("C", 460, false, true)]
    [InlineData("D", 1200, true, false)]
    [InlineData("D", 600, false, true)]
    [InlineData("D", 460, false, true)]
    public async Task LayoutsCAndD_PutTheBoardOrPanelBesideTheTable_OnlyWhenThereIsRoom(string key, int width, bool beside, bool wrapped) =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var view = Layout(key).Create();
            view.DataContext = Vm(FakeInspectorSoundSource.Chord());
            Shown(view, width, 420, () =>
            {
                var dense = view.GetVisualDescendants().OfType<InspectorV3DenseView>().Single();
                Assert.Equal(beside, dense.IsBeside);
                Assert.Equal(wrapped, dense.IsWrapped);
                // C shows its board only beside the table; D's board goes under everything, and at 420 px there is no
                // height for it (LayoutD_ShowsTheBoardOnlyWhenItFits covers the tall case).
                var boards = view.GetVisualDescendants().OfType<InspectorV3Board>().Where(b => b.IsEffectivelyVisible).ToList();
                Assert.Equal(key == "C" && beside ? 1 : 0, boards.Count);
                foreach (var board in boards) Assert.True(board.Bounds is { Width: > 1, Height: > 1 }, $"the board measured {board.Bounds}");
                if (key == "D") Assert.True(view.GetVisualDescendants().OfType<InspectorV3TechniqueView>().Single().Bounds.Height > 1);
            });
        }, CancellationToken.None);

    [Theory]
    [InlineData("C")]
    [InlineData("D")]
    public async Task EveryIconCellAndIconHeader_HasATooltipAndAnAccessibleName(string key) =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var view = Layout(key).Create();
            view.DataContext = Vm(FakeInspectorSoundSource.Chord());
            Shown(view, 1040, 420, () =>
            {
                var table = view.GetVisualDescendants().OfType<StackPanel>().Single(p => p.Name == "V3DenseTable");
                var icons = table.GetVisualDescendants().OfType<InspectorTechniqueGlyph>().Where(g => g.IsEffectivelyVisible).ToList();
                Assert.True(icons.Count > 20, $"the table showed {icons.Count} icons");
                foreach (var icon in icons)
                {
                    var owner = icon.GetVisualAncestors().OfType<Control>()
                        .First(c => c is Button || c.GetValue(ToolTip.TipProperty) is not null);
                    Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(owner)), $"an icon ({icon.Glyph}) has no accessible name");
                    Assert.False(string.IsNullOrWhiteSpace(owner.GetValue(ToolTip.TipProperty) as string), $"an icon ({icon.Glyph}) has no tooltip");
                }
            });
        }, CancellationToken.None);

    [Fact]
    public async Task SwitchingToAndFromEachBottomLayout_KeepsTheStagedEdits() =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var vm = Vm(FakeInspectorSoundSource.Chord());
            var flow = InspectorLayoutViews.Options.First(o => o is { Dock: InspectorDock.Bottom, Key: "A" });
            var host = new InspectorV2Host { DataContext = vm, Active = flow };
            var window = new Window { Width = 1040, Height = 420, Content = host };
            window.Show();
            try
            {
                vm.Pick(new InspectorBoardPick(5, 3, Edit: true));
                var staged = vm.Edits.Staged.ToList();
                Assert.NotEmpty(staged);
                foreach (var key in Bottom)
                {
                    var option = Layout(key).Option;
                    host.Active = option;
                    window.UpdateLayout();
                    Assert.Equal(staged, vm.Edits.Staged);
                    var count = host.ViewOf(option)!.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "SoundFooterCount");
                    Assert.True(count.IsEffectivelyVisible, $"layout {key} does not show the staged count");
                    Assert.Equal(vm.PendingSummary, count.Text);
                    host.Active = flow;
                    window.UpdateLayout();
                    Assert.Equal(staged, vm.Edits.Staged);
                }
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);

    [Theory]
    [InlineData(700, false)]
    [InlineData(960, true)]
    public async Task LayoutB_MakesTheShapeTheFirstTab_WhenTooNarrowToSplit(int width, bool split) =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var view = (InspectorBottomSplitView)Layout("B").Create();
            view.DataContext = Vm(FakeInspectorSoundSource.Chord());
            Shown(view, width, 420, () =>
            {
                var body = view.GetVisualDescendants().OfType<InspectorV3TabsBody>().Single();
                var lead = view.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "V3TabsLead");
                var shapeTab = view.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "V3TabShape");
                Assert.Equal(split, lead.IsEffectivelyVisible);
                Assert.Equal(!split, shapeTab.IsEffectivelyVisible);
                Assert.Equal(split ? "technique" : "shape", body.ActiveTab);
                var shape = view.GetVisualDescendants().OfType<InspectorV3ShapeView>().Single();
                Assert.True(shape.Bounds.Height > 0);
            });
        }, CancellationToken.None);
}
