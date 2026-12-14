using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Presentation.Dialogs;
using DotCharter.Presentation.Fakes.Dialogs;
using DotCharter.Presentation.Screens.Dialogs;
using DotCharter.Services.Editing.Maintenance;
using DotCharter.Services.Import.GuitarPro;
using DotCharter.Services.Parsing.GuitarPro;
using DotCharter.Tests.Presentation.Dialogs;
using DotCharter.UI.Views.Shell;
using Microsoft.Extensions.DependencyInjection;
using DotCharter.Services.Editing.ChordShapes;

namespace DotCharter.Tests.Perf;

/// <summary>
///     The stored-tab surfaces (#1642), laid out in a shown window: the Guitar Pro import dialog's "Keep a copy of the tab
///     with the project" row (on the real view model, so it starts ticked and hides outside add-new and replace-notes) and the
///     Tabs list in the song details. With <c>DOTCHARTER_UI_SWEEP_DUMP=1</c> both are captured to <c>%TEMP%\dc-1642\</c>.
/// </summary>
[Collection("HeadlessUI")]
public sealed class StoredTabsUiPerfSmokeTests
{
    private const double HostWidth = 1280;
    private const double HostHeight = 900;

    [Fact]
    public async Task TheImportDialog_ShowsTheKeepCopyRow_TickedAndMeasured_AndHidesItOutsideAddNewAndReplaceNotes()
    {
        await HeadlessSessionFixture.Dispatch(() =>
            WithOpenImportDialog((window, view) =>
            {
                Capture(window, "gp-import-keep-copy");
                foreach (var name in new[] { "KeepTabCopyRow", "KeepTabCopyCheck" })
                {
                    var part = view.FindControl<Control>(name);
                    Assert.True(part is { IsEffectivelyVisible: true, Bounds.Width: > 1, Bounds.Height: > 1 }, $"{name} laid out {part?.Bounds}");
                }

                Assert.True(view.FindControl<CheckBox>("KeepTabCopyCheck")!.IsChecked);
                var screen = (IGpImportScreen)view.DataContext!;
                screen.IsTechniqueOnlyMode = true;
                Dispatcher.UIThread.RunJobs();
                Assert.False(view.FindControl<Control>("KeepTabCopyRow")!.IsVisible);
                screen.IsReplaceNotesMode = true;
                Dispatcher.UIThread.RunJobs();
                Assert.True(view.FindControl<Control>("KeepTabCopyRow")!.IsVisible);
            }), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task TheSongDetails_ListTheStoredTabs_WithTheirVersionsAndUsers()
    {
        // Hosted on the real dialog host, so the dialog wears its own styles (a bare view in a window has no theme).
        await HeadlessSessionFixture.Dispatch(() => WithOpenDialog<ISongMetadataScreen>(FakeSongMetadataScreen.Default, (window, view) =>
        {
            var section = view.FindControl<Control>("TabsSection");
            Assert.True(section is { Bounds.Width: > 1, Bounds.Height: > 1 }, $"the Tabs section laid out {section?.Bounds}");
            var list = view.FindControl<ItemsControl>("TabsList")!;
            Assert.True(list is { IsEffectivelyVisible: true, Bounds.Height: > 1 }, $"the Tabs list laid out {list.Bounds}");
            Assert.Single(list.Items);
            Assert.False(view.FindControl<Control>("TabsEmptyText")!.IsVisible);
            // The delete action is a secondary (ghost) button like the dialog's other row actions, not a red block.
            var delete = Descendants(list).OfType<Button>().Single();
            Assert.Contains("FireGhost", delete.Classes);
            Assert.DoesNotContain("Danger", delete.Classes);
            section!.BringIntoView();
            Dispatcher.UIThread.RunJobs();
            Capture(window, "song-details-tabs");
        }), TestContext.Current.CancellationToken);
    }

    private static GpImportViewModel RealScreen()
    {
        var edit = new ChartEditHarness();
        var project = new ChartProject { Bpm = 120 };
        var arrangement = new Arrangement { Name = "Lead" };
        arrangement.Levels.Add(new ChartLevel());
        project.Arrangements.Add(arrangement);
        edit.State.ActiveProject = project;
        edit.State.ActiveArrangement = arrangement;
        var (maintenance, _) = UndoStepProxy.Create<ITestMaintenance>();
        var config = new FakeConfigurationService();
        var applier = new GpImportApplier(edit.State, edit.Editor, edit.Transport, config, maintenance, new FakeAppLogger(), FakeLocalization.English(), FixedChordNamingPolicy.Default);
        var vm = new GpImportViewModel(applier, new FakeFileStorageService(), config, edit.State, new FakeAppLogger(), FakeLocalization.English());
        vm.Configure(new GpImportRequest("score.gp", [new GpTrackInfo { Id = 0, Name = "Lead" }]));
        return vm;
    }

    private static void Capture(Window window, string name)
    {
        if (!UiSweepRunner.CaptureEnabled) return;
        var directory = Path.Combine(Path.GetTempPath(), "dc-1642");
        Directory.CreateDirectory(directory);
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        window.UpdateLayout();
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        frame.Save(Path.Combine(directory, $"{name}-{HeadlessSessionFixture.SweptCulture}.png"), new PngBitmapEncoderOptions());
    }

    private static IEnumerable<Control> Descendants(Control root) =>
        root.GetVisualDescendants().OfType<Control>();

    private static void WithOpenImportDialog(Action<Window, Control> assert) => WithOpenDialog<IGpImportScreen>(RealScreen, assert);

    private static void WithOpenDialog<TScreen>(Func<TScreen> create, Action<Window, Control> assert)
        where TScreen : class, IDialogScreen<bool>
    {
        var services = new ServiceCollection();
        services.AddSingleton<DialogsSlot>();
        services.AddScoped<TScreen>(_ => create());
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
            _ = ((IDialogs)host).ShowAsync<TScreen, bool>();
            Dispatcher.UIThread.RunJobs();
            container.Measure(new Size(HostWidth, HostHeight));
            container.Arrange(new Rect(0, 0, HostWidth, HostHeight));
            assert(window, Assert.Single(host.OpenViews));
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
