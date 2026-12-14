using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DotCharter.Localization;
using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Presentation.Fakes.Dialogs;
using DotCharter.Presentation.Screens.Dialogs;
using DotCharter.Services.Editing.Maintenance;
using DotCharter.Tests.Presentation.Dialogs;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.Views.Dialogs;
using DotCharter.UI.Views.Editor.Inspector;
using DotCharter.UI.Views.Shell;

namespace DotCharter.Tests.Perf;

/// <summary>
///     #494: the merged Start &amp; end dialog and the new Bookmarks dialog, attached to a real window and laid
///     out in every fake variant (the named parts MEASURE non-zero), and the Song tab's Edit song metadata
///     button, which measures and runs the command the shell wired to it. Capture is opt-in (the sweep's).
/// </summary>
[Collection("HeadlessUI")]
public sealed class SmallMovesConstructionUiPerfSmokeTests
{
    private static void Show(Control view, Action<Window> assert, string? capture = null)
    {
        var window = new Window { Width = 1200, Height = 900, Content = DialogHost.Preview(view) };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            assert(window);
            if (capture is null) return;
            Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            NarrowWidthLayout.Capture(window, capture);
        }
        finally
        {
            window.Close();
        }
    }

    private static Control Named(Control view, string name) => view.GetVisualDescendants().OfType<Control>().Single(c => c.Name == name);

    public static TheoryData<string> StartEndVariants()
    {
        var data = new TheoryData<string>();
        foreach (var variant in FakeTempoMapOperationScreen.Variants) data.Add(variant.Name);
        return data;
    }

    public static TheoryData<string> BookmarkVariants()
    {
        var data = new TheoryData<string>();
        foreach (var variant in FakeBookmarksScreen.Variants) data.Add(variant.Name);
        return data;
    }

    [Theory]
    [MemberData(nameof(StartEndVariants))]
    public Task StartEndDialog_EveryVariant_ConstructsAttachesAndMeasures(string variant) =>
        HeadlessSessionFixture.Dispatch(() =>
        {
            // The fakes are English by design; the playhead and first-beat variants open the REAL view model so the capture shows the swept culture.
            object screen = variant switch
            {
                FakeTempoMapOperationScreen.AtPlayheadVariant => OpenReal(TempoMapOperation.InsertMeasuresAtPlayhead),
                FakeTempoMapOperationScreen.FirstBeatVariant => OpenReal(TempoMapOperation.PutFirstBeatAt),
                _ => FakeTempoMapOperationScreen.Variants.Single(v => v.Name == variant).Create()
            };
            var view = new TempoMapOperationDialogView { DataContext = screen };
            Show(view, _ =>
            {
                // The playhead variant serves one verb: its choice row is hidden, not empty.
                var alone = variant == FakeTempoMapOperationScreen.AtPlayheadVariant;
                foreach (var name in alone
                             ? new[] { "DialogGrid", "ValueInput", "BeatsPerMeasureInput", "BeatUnitInput", "BpmInput" }
                             : ["DialogGrid", "OperationInput", "ValueInput"])
                {
                    var control = Named(view, name);
                    Assert.True(control.Bounds is { Width: > 1, Height: > 1 }, $"{variant}: {name} laid out as {control.Bounds}");
                }
                Assert.Equal(!alone, Named(view, "OperationInput").IsEffectivelyVisible);
                Assert.Equal(alone, Named(view, "BpmInput").IsEffectivelyVisible);
            }, $"start-end-dialog-{variant}");
        }, CancellationToken.None);

    private static TempoMapOperationViewModel OpenReal(TempoMapOperation operation)
    {
        var (maintenance, _) = RecordingProxy.Create<ITestMaintenance>();
        var vm = new TempoMapOperationViewModel(maintenance, new ProjectState(), new FakeConfigurationService(), LocalizationService.Instance,
            new FakeAppLogger());
        vm.Configure(new TempoMapOperationRequest(operation));
        return vm;
    }

    [Theory]
    [MemberData(nameof(BookmarkVariants))]
    public Task BookmarksDialog_EveryVariant_ConstructsAttachesAndMeasuresTenRows(string variant) =>
        HeadlessSessionFixture.Dispatch(() =>
        {
            var screen = FakeBookmarksScreen.Variants.Single(v => v.Name == variant).Create();
            var view = new BookmarksDialogView { DataContext = screen };
            Show(view, _ =>
            {
                var list = Named(view, "SlotsList");
                Assert.True(list.Bounds is { Width: > 1, Height: > 1 }, $"{variant}: the slot list laid out as {list.Bounds}");
                var buttons = list.GetVisualDescendants().OfType<Button>().ToList();
                Assert.Equal(30, buttons.Count);
                Assert.All(buttons, b => Assert.True(b.Bounds is { Width: > 1, Height: > 1 }, $"{variant}: a row button laid out as {b.Bounds}"));
            }, $"bookmarks-dialog-{variant}");
        }, CancellationToken.None);

    private static void AssertListFillsCard(SongInspectorView tab, string card, string list, string box, int width, double below = 16)
    {
        var cardControl = Named(tab, card);
        var listBox = Named(tab.FindControl<Control>(list)!, box);
        var bottom = Avalonia.VisualExtensions.TranslatePoint(listBox, new Avalonia.Point(0, listBox.Bounds.Height), cardControl)!.Value.Y;
        Assert.True(cardControl.Bounds.Height - bottom <= below,
            $"{card} list ends at {bottom}, the card is {cardControl.Bounds.Height} high at {width}");
    }

    /// <summary>
    ///     #1104: the Song tab is Sections, Tones and Phrases only. Seeded with real sections and tones,
    ///     every card measures non-zero in a narrow and a wide pane, the song information card and its
    ///     footer are gone, and the three lists are one tab bar whose selected list fills the whole width.
    /// </summary>
    [Theory]
    [InlineData(420)]
    [InlineData(1200)]
    public Task SongTab_ListsTakeTheWholePane(int width) =>
        HeadlessSessionFixture.Dispatch(() =>
        {
            var logger = new FakeAppLogger();
            var state = new ProjectState();
            var history = new HistoryService(logger);
            var project = new ChartProject();
            for (var i = 0; i < 400; i++) project.Beats.Add(new BeatMarker { Time = i * 500.0, IsMeasure = i % 4 == 0 });
            var arrangement = new Arrangement { Name = "Lead", StartingTone = "Clean" };
            var sections = Enumerable.Range(0, 40).Select(i => i % 3 == 0 ? "verse" : "section " + i).ToArray();
            for (var i = 0; i < sections.Length; i++)
                arrangement.EventPoints.Add(new EventPoint { Position = new FractionalPosition(i * 8), Section = sections[i], Phrase = "p" + i });
            foreach (var (bar, tone) in Enumerable.Range(0, 14).Select(i => (i * 8, "Tone " + i)))
                arrangement.ToneChanges.Add(new ToneChange { Position = new FractionalPosition(bar), ToneName = tone });
            project.Arrangements.Add(arrangement);
            state.ActiveProject = project;
            var phrases = new DotCharter.UI.ViewModels.Editor.PhrasesInspectorViewModel(() => arrangement, () => project.Beats, _ => { }, null,
                FakeLocalization.English(), history);
            phrases.Refresh();
            var vm = new SongOverviewViewModel(state, history, logger, FakeLocalization.English(),
                DotCharter.Tests.Presentation.Dialogs.RecordingProxy.Create<DotCharter.Services.Editing.IChartEditorSurface>().Proxy, DotCharter.Tests.Presentation.Dialogs.RecordingProxy.Create<DotCharter.Presentation.Dialogs.IDialogs>().Proxy)
            {
                PhrasesPanel = phrases
            };
            Assert.NotEmpty(vm.SectionsPanel.Groups);
            Assert.NotEmpty(phrases.Phrases);
            var tab = new SongInspectorView { DataContext = vm };
            var scope = new UserControl { Content = tab };
            scope.Styles.Add(new Avalonia.Markup.Xaml.Styling.StyleInclude(new Uri("avares://DotCharter/"))
            {
                Source = new Uri("avares://DotCharter/Views/Editor/InspectorStyles.axaml")
            });
            var window = new Window { Width = width, Height = 720, Content = scope, RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark };
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Assert.Null(tab.FindControl<Control>("SongInfoCard"));
                Assert.Null(tab.FindControl<Control>("SongFooter"));
                Assert.True(tab.Bounds is { Width: > 1, Height: > 1 }, $"the tab laid out as {tab.Bounds}");
                var sectionsCard = Named(tab, "SongSectionsCard");
                Assert.True(sectionsCard.Bounds is { Width: > 1, Height: > 1 }, $"the Sections card laid out as {sectionsCard.Bounds}");
                Assert.True(sectionsCard.Bounds.Height > tab.Bounds.Height * 0.8,
                    $"the Sections card is {sectionsCard.Bounds.Height} high in a {tab.Bounds.Height} pane");
                // ONE tab bar (Sections | Tones | Phrases) at every width, and the selected list fills it.
                var cards = tab.Cards;
                Assert.Equal(3, cards.Pager.Buttons.Count);
                var shown = Assert.Single(cards.ShownCards);
                Assert.Equal("SongSectionsCard", shown.Name);
                Assert.True(Math.Abs(shown.Bounds.Width - cards.Bounds.Width) <= 1,
                    $"the selected list is {shown.Bounds.Width} wide in a {cards.Bounds.Width} pane at {width}");
                AssertListFillsCard(tab, "SongSectionsCard", "SongSectionsList", "MarkerGroups", width);
                NarrowWidthLayout.Capture(window, $"song-tab-sections-{width}");
                tab.ShowCard("SongTonesCard");
                window.UpdateLayout();
                AssertListFillsCard(tab, "SongTonesCard", "SongTonesList", "MarkerGroups", width);
                NarrowWidthLayout.Capture(window, $"song-tab-tones-{width}");
                tab.ShowCard("SongPhrasesCard");
                window.UpdateLayout();
                shown = Assert.Single(cards.ShownCards);
                Assert.Equal("SongPhrasesCard", shown.Name);
                Assert.True(Math.Abs(shown.Bounds.Width - cards.Bounds.Width) <= 1,
                    $"the Phrases list is {shown.Bounds.Width} wide in a {cards.Bounds.Width} pane at {width}");
                AssertListFillsCard(tab, "SongPhrasesCard", "SongPhrasesList", "PhraseGroups", width, below: 48); // the export note sits under the list
                NarrowWidthLayout.Capture(window, $"song-tab-phrases-{width}");
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
}
