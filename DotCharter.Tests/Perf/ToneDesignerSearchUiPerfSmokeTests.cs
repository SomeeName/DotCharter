using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.VisualTree;
using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Presentation.Dialogs;
using DotCharter.Presentation.Screens.Dialogs;
using DotCharter.Services.Editing;
using DotCharter.Services.Editing.ChordShapes;
using DotCharter.Services.Parsing.Rscp;
using DotCharter.Tone.Audio.Dsp.RsToneConversion;
using DotCharter.Tone.Audio.Dsp.Tones;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Tests.Perf;

/// <summary>
///     #1602: the Tone designer's search row, built the way the app builds it. Two temp projects hold tones; a search by name and one by
///     character list them with song and chain; and every footer control (Preview, its reason, the preview target, Play bars, Done)
///     lies INSIDE the dialog at the capture width and at a narrower one, in the swept culture (en-US, de-DE, ja-JP). Width-shaped, so
///     it is in the release's <c>$HeadlessLayoutFilter</c>.
/// </summary>
[Collection("HeadlessUI")]
public sealed class ToneDesignerSearchUiPerfSmokeTests
{
    [Fact]
    public async Task TheSearchRow_IsLaidOut_ResultsAreListed_AndTheFooterStaysInsideTheDialog() =>
        await HeadlessSessionFixture.Dispatch(Run, CancellationToken.None);

    private static void Run()
    {
        var dir = Directory.CreateTempSubdirectory("dotcharter-tonesearch-ui-").FullName;
        try
        {
            RunIn(dir);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    private static string WriteProject(string dir, string file, string song, string key, string descriptor)
    {
        var tone = RsToneAuthoring.CreateDefaultTone(key, key, RsGearCatalog.Shared) with { ToneDescriptors = [descriptor] };
        var project = new ChartProject();
        project.Chart.SongName = song;
        project.Arrangements.Add(new Arrangement { Name = "Lead", ToneBase = key });
        project.ToneDefinitions.Add(new ToneDefinition { Key = key, Name = key, Json = RsToneJsonWriter.Write(tone) });
        var path = Path.Combine(dir, file);
        new RscpChartSerializer().Save(path, project);
        return path;
    }

    private static ToneDesignerViewModel Open(ChartProject project, params string[] recent)
    {
        var logger = new FakeAppLogger();
        var chain = new FakeDspChainService([]);
        var config = new FakeConfigurationService();
        config.LoadAppConfig().RecentProjects.AddRange(recent.Select(p => new RecentProjectEntry { Path = p, DisplayName = Path.GetFileName(p) }));
        var edit = new ChartEditDialogServices(
            DotCharter.Tests.Presentation.Dialogs.RecordingProxy.Create<IChartEditorSurface>().Proxy, new HistoryService(logger),
            new ProjectState { ActiveProject = project }, config, FakeLocalization.English(), logger, FixedChordNamingPolicy.Default);
        return new ToneDesignerViewModel(edit, new DotCharter.Tests.Infrastructure.FakeFileStorageService(),
            FakeTonelabSession.Targets(new TonePreviewSession(chain, new DcRigApplier(chain))), new DialogMemory(),
            DotCharter.Services.Plugins.PackageFeatures.All, DotCharter.Tests.Presentation.Dialogs.NoOfflineRig.Instance);
    }

    private static void RunIn(string dir)
    {
        var one = WriteProject(dir, "a.dcproj", "Song One", "CleanChorus", "$[35723]CHORUS");
        var two = WriteProject(dir, "b.dcproj", "Song Two", "SoloLead", "$[35724]LEAD");
        var project = SurfaceShowRewarmUiPerfSmokeTests.ToneProject(1, 2);
        var services = new ServiceCollection();
        services.AddSingleton<DialogsSlot>();
        services.AddScoped<IToneDesignerScreen>(_ => Open(project, one, two));
        using var provider = services.BuildServiceProvider();
        SurfaceShowRewarmUiPerfSmokeTests.WithDialogHost(provider, (host, window) =>
        {
            _ = host.ShowAsync<IToneDesignerScreen, bool>();
            HeadlessSettle.Settle(window);
            var view = host.OpenViews[^1];
            var box = view.GetVisualDescendants().OfType<TextBox>().Single(b => b.Name == "ToneSearchBox");
            var chip = view.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "SearchOtherProjectsChip");
            Assert.True(box.Bounds.Width > 0 && box.Bounds.Height > 0, $"the search box measured {box.Bounds}");
            Assert.True(chip.Bounds.Width > 0 && chip.Bounds.Height > 0, $"the search button measured {chip.Bounds}");

            var vm = Assert.IsType<ToneDesignerViewModel>(view.DataContext);
            Assert.Empty(vm.ImportStatus);

            var section = view.GetVisualDescendants().OfType<Border>().Single(g => g.Name == "ToneSearchSection");
            Assert.True(box.GetVisualAncestors().Contains(section) && chip.GetVisualAncestors().Contains(section), "box and button live in the search section");
            Assert.False(view.GetVisualDescendants().OfType<Control>().Any(c => c.Name == "ToneSearchRow"), "no search row is left in the tone list column");
            vm.SelectedTone = vm.ProjectTones[0];
            HeadlessSettle.Settle(window);

            vm.ProjectSearch.Text = "lead";
            chip.Command!.Execute(null);
            HeadlessSettle.Settle(window);
            var byCharacter = Assert.Single(vm.ProjectSearch.Results);
            Assert.Equal("SoloLead", byCharacter.Key);
            Assert.Contains("Song Two", byCharacter.Detail, StringComparison.Ordinal);
            Assert.Empty(vm.ImportedTones);
            Assert.Empty(vm.ImportStatus);
            AssertResultsShareTheSection(view, section, box);
            AssertFooterInside(view, window, 1280);
            Capture(window, "tone-designer-after.png");

            vm.ProjectSearch.Text = "CleanChorus";
            chip.Command.Execute(null);
            HeadlessSettle.Settle(window);
            var byName = Assert.Single(vm.ProjectSearch.Results);
            Assert.Equal("CleanChorus", byName.Key);
            Assert.Contains("Song One", byName.Detail, StringComparison.Ordinal);
            Capture(window, "tone-designer-after-name.png");

            foreach (var width in new double[] { 1100, 900 })
            {
                window.Width = width;
                HeadlessSettle.Settle(window);
                AssertFooterInside(view, window, width);
            }

            host.CloseTop();
            HeadlessSettle.Settle(window);
        });
    }

    /// <summary>The search box, the count and the first result card sit in ONE section (the same parent panel), and the count shows once.</summary>
    private static void AssertResultsShareTheSection(Control view, Border section, TextBox box)
    {
        var results = view.GetVisualDescendants().OfType<ItemsControl>().Single(i => i.Name == "ToneSearchResults");
        var card = results.GetVisualDescendants().OfType<Grid>().First(g => g.Bounds.Height > 0);
        Assert.True(card.GetVisualAncestors().Contains(section), "the first result card is inside the search section");
        Assert.Same(box.GetVisualParent(), results.GetVisualParent());
        var status = view.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "ToneSearchStatus");
        Assert.Same(box.GetVisualParent(), status.GetVisualParent());
        Assert.True(status.IsVisible && status.Bounds.Height > 0, "the count is shown in the section");
        var count = view.GetVisualDescendants().OfType<TextBlock>().Count(t => t.IsVisible && t.Text == status.Text);
        Assert.Equal(1, count);
    }

    /// <summary>Every footer control, Done included, lies inside the dialog (the card) at the given window width.</summary>
    private static void AssertFooterInside(Control view, Window window, double width)
    {
        // The footer border spans the dialog card edge to edge, so its bounds are the card's horizontal extent.
        var footer = view.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("DialogFooter"));
        var cardBounds = new Rect(footer.TranslatePoint(default, window) ?? default, footer.Bounds.Size);
        Assert.True(cardBounds.Width > 0, $"the dialog measured {cardBounds} at {width}");
        var checkedControls = 0;
        foreach (var control in footer.GetVisualDescendants().OfType<Control>().Where(c => c.IsVisible && c.Bounds.Width > 0 && c.Bounds.Height > 0
                     && (c is Button or ToggleButton or TextBox or TextBlock)))
        {
            var at = control.TranslatePoint(default, window);
            Assert.NotNull(at);
            var bounds = new Rect(at.Value, control.Bounds.Size);
            Assert.True(bounds.Right <= cardBounds.Right + 0.5 && bounds.Left >= cardBounds.Left - 0.5,
                $"footer control {control.GetType().Name} '{control.Name}' at {bounds} sticks out of the dialog {cardBounds} at window width {width}");
            checkedControls++;
        }

        var done = footer.GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("Primary"));
        Assert.True(done.Bounds.Width > 0, "Done measured");
        Assert.True(checkedControls >= 4, $"only {checkedControls} footer controls were checked");
    }

    private static void Capture(Window window, string file)
    {
        var dir = Environment.GetEnvironmentVariable("DOTCHARTER_RIG_CAPTURE_DIR");
        if (!UiSweepRunner.CaptureEnabled || string.IsNullOrWhiteSpace(dir)) return;
        Directory.CreateDirectory(dir);
        var culture = Environment.GetEnvironmentVariable("DOTCHARTER_HEADLESS_CULTURE");
        var name = string.IsNullOrWhiteSpace(culture) ? file : Path.GetFileNameWithoutExtension(file) + "." + culture + ".png";
        using var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        frame.Save(Path.Combine(dir, name), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    }
}
