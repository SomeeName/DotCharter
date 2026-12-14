using System.Globalization;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DotCharter.Localization;
using DotCharter.Presentation.Screens.Editor.InspectorV2;
using DotCharter.Tests.Perf.InspectorCapture;
using DotCharter.UI.Controls.InspectorV3;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.ViewModels.Editor.Inspector;
using DotCharter.UI.Views.Editor;
using DotCharter.UI.Views.Editor.InspectorV3;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Tests.Perf;

/// <summary>
///     #1632, the approved Mixer redesign in the real view: the Stems, EQ and Chart sound tabs on the side dock (460 px) and
///     the bottom dock (1040 px), with and without stems, in English (and German when dumping). Every visible section and Levels group
///     measures non-zero, the duplicates are gone (Fader levels, the Playback source box, the Audio engine section, the
///     second frequency scale), and the Recording group's Original / Stems switch writes the stem mixer's playback source.
///     With <c>DOTCHARTER_UI_SWEEP_DUMP=1</c> every tab is written to <c>%TEMP%\dc-1632\wired-*.png</c>.
/// </summary>
[Collection("HeadlessUI")]
public sealed class MixerRedesignWiredUiPerfSmokeTests
{
    private static readonly string[] Groups = ["V3LevelsRecording", "V3LevelsChart", "V3LevelsGuitar", "V3LevelsMaster"];

    private static bool Dumping => Environment.GetEnvironmentVariable("DOTCHARTER_UI_SWEEP_DUMP") == "1";

    public static TheoryData<InspectorDock, int, int, bool, string> Cases()
    {
        var cases = new TheoryData<InspectorDock, int, int, bool, string>();
        // German only for the captures: the release's culture sweep already lays the Inspector out in German.
        foreach (var culture in Dumping ? (string[])["en-US", "de-DE"] : ["en-US"])
        {
            foreach (var stems in (bool[])[false, true])
            {
                cases.Add(InspectorDock.Side, 460, 795, stems, culture);
                cases.Add(InspectorDock.Bottom, 1040, 560, stems, culture);
            }
        }
        return cases;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task EveryMixerTab_LaysOutNonZero_WithoutTheOldDuplicates(InspectorDock dock, int width, int height, bool withStems, string culture) =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var localization = LocalizationService.Instance;
            var restoreCulture = localization.ConfiguredCulture;
            var services = InspectorCaptureFixture.Services;
            var state = services.GetRequiredService<ProjectState>();
            var stemMixer = services.GetRequiredService<StemMixerViewModel>();
            var vm = InspectorCaptureFixture.Inspector;
            var layouts = vm.SoundV2.Layouts;
            var (oldProject, oldArrangement, oldAudio) = (state.ActiveProject, state.ActiveArrangement, state.CurrentAudioFileName);
            var restoreLayouts = InspectorCaptureFixture.KeepDockLayouts(layouts);
            localization.SetConfiguredCulture(culture);
            InspectorCaptureFixture.Seed(state);
            var view = new InspectorView { DataContext = vm };
            var window = InspectorCaptureFixture.NewWindow(width, height, view);
            List<StemTrackViewModel> added = [];
            try
            {
                layouts.SetDock(dock);
                layouts.Selected = layouts.Options.First(o => o.Key == "A");
                window.Show();
                state.CurrentAudioFileName = "song.ogg";
                WaitForStemMixer(stemMixer, window);
                if (withStems) added = AddStems(stemMixer);
                vm.SelectedTabIndex = InspectorViewModel.MixerTabIndex;
                vm.MixerSections.ChooseCommand.Execute(MixerSection.Stems);
                HeadlessSettle.Settle(window);

                var mixer = view.GetVisualDescendants().OfType<InspectorV3MixerView>().Single(v => v.IsEffectivelyVisible);
                foreach (var gone in (string[])["V3MixerMonitor", "V3StripsWide", "V3StripsNarrow", "V3ChartEngine"])
                    Assert.DoesNotContain(mixer.GetVisualDescendants().OfType<Control>(), c => c.Name == gone);
                Assert.DoesNotContain(mixer.GetVisualDescendants().OfType<ComboBox>(), c => c.ItemsSource == stemMixer.PlaybackChoices);

                // Stems: the four Levels groups, each a head with its own fader.
                AssertSectionsMeasured(mixer, "V3MixerStemsBody");
                foreach (var group in Groups)
                {
                    var panel = Named<StackPanel>(mixer, group);
                    Assert.True(panel.IsEffectivelyVisible && panel.Bounds is { Width: > 1, Height: > 1 }, $"{group} measured {panel.Bounds}");
                    Assert.Contains(panel.GetVisualDescendants().OfType<Slider>(), s => s.IsEffectivelyVisible && s.Bounds.Width > 1);
                }
                var levels = vm.MixerSections.V3!;
                Assert.All(new[] { levels.Recording, levels.Chart, levels.Guitar, levels.Master }, c => Assert.False(string.IsNullOrEmpty(c.Tip)));
                Assert.Equal(localization["MixerLevels_Recording"], levels.Recording.Name);
                var playback = Named<Control>(mixer, "V3PlaybackRow");
                Assert.Equal(withStems, playback.IsEffectivelyVisible);
                if (withStems)
                {
                    var rows = Named<ItemsControl>(mixer, "V3RecordingRows");
                    Assert.True(rows.Bounds is { Width: > 1, Height: > 1 }, $"the stem rows measured {rows.Bounds}");
                    // No separate Stems card; its waveform switch rides the playback row.
                    Assert.DoesNotContain(mixer.GetVisualDescendants().OfType<Control>(), c => c.Name == "V3MixerStemSet");
                    Assert.True(Named<Control>(mixer, "V3WaveformFollowsMix").IsEffectivelyVisible);
                }
                Capture(window, dock, width, withStems, culture, "levels");

                if (withStems)
                {
                    // The switch writes the setting the Playback source box wrote, and the rows follow it.
                    Click(Named<Button>(mixer, "V3PlayOriginal"));
                    HeadlessSettle.Settle(window);
                    Assert.Equal(StemPlaybackSource.OriginalMix, stemMixer.PlaybackSource);
                    Assert.Contains("on", Named<Button>(mixer, "V3PlayOriginal").Classes);
                    Assert.Single(levels.RecordingRows);
                    Capture(window, dock, width, withStems, culture, "levels-original");
                    Click(Named<Button>(mixer, "V3PlayStems"));
                    HeadlessSettle.Settle(window);
                    Assert.Equal(StemPlaybackSource.Stems, stemMixer.PlaybackSource);
                    Assert.Contains("on", Named<Button>(mixer, "V3PlayStems").Classes);
                    Assert.Equal(added.Count - 1, levels.RecordingRows.Count);
                }

                // EQ: Routing first, On / Solo / Reset in the band's head, one frequency scale (the plot's), real curves.
                vm.MixerSections.ChooseCommand.Execute(MixerSection.Eq);
                HeadlessSettle.Settle(window);
                AssertSectionsMeasured(mixer, "V3MixerEqBody");
                var eqFlow = Named<InspectorV3FlowPanel>(mixer, "EqFlow");
                Assert.Equal("V3EqRouting", eqFlow.Children.OfType<Control>().First(c => c.IsVisible).Name);
                Assert.True(Named<StackPanel>(mixer, "V3EqBandHead").GetVisualChildren().OfType<Button>().Count() == 3);
                var graph = Named<InspectorV3EqGraph>(mixer, "EqGraph");
                Assert.True(graph.Bounds is { Width: > 1, Height: > 1 }, $"the EQ plot measured {graph.Bounds}");
                Assert.Same(vm.Transport.Eq.Section, graph.Section);
                Capture(window, dock, width, withStems, culture, "eq");

                // Chart sound: On / Off in the Instrument head, the VST instrument inside Instrument, Guitar / Bass in Play style's head.
                vm.MixerSections.ChooseCommand.Execute(MixerSection.Midi);
                HeadlessSettle.Settle(window);
                AssertSectionsMeasured(mixer, "V3MixerChartBody");
                var instrument = Named<InspectorV3Section>(mixer, "V3ChartInstrument");
                Assert.Same(Named<Control>(mixer, "V3ChartSoundSwitch"), instrument.Action);
                Assert.Contains(instrument.GetVisualDescendants().OfType<Button>(), b => b.Name == "V3ChartVst");
                Assert.DoesNotContain(Named<InspectorV3Section>(mixer, "V3ChartRouting").GetVisualDescendants().OfType<Button>(), b => b.Name == "V3ChartVst");
                Assert.Same(Named<Control>(mixer, "V3PlayStyleSwitch"), Named<InspectorV3Section>(mixer, "V3ChartPlayStyle").Action);
                Capture(window, dock, width, withStems, culture, "chart");
            }
            finally
            {
                window.Close();
                foreach (var track in added) stemMixer.Tracks.Remove(track);
                if (added.Count > 0) stemMixer.HasStems = false;
                vm.SelectedTabIndex = 0;
                restoreLayouts();
                state.CurrentAudioFileName = oldAudio;
                state.ActiveProject = oldProject;
                state.ActiveArrangement = oldArrangement;
                localization.SetConfiguredCulture(restoreCulture);
                CultureInfo.CurrentUICulture = localization.Culture;
            }
        }, CancellationToken.None);

    /// <summary>The original mix (muted, as with stems it starts) and four stems, as a separated song shows them.</summary>
    private static List<StemTrackViewModel> AddStems(StemMixerViewModel stemMixer)
    {
        var loc = LocalizationService.Instance;
        var audio = new FakeAudioPlaybackService();
        List<StemTrackViewModel> tracks = [new(audio, loc["Mixer_Playback_Original"], true, loc)];
        foreach (var name in (string[])["Vocals", "Drums", "Bass", "Guitar"]) tracks.Add(new(audio, new Stem { Name = name, Volume = 1 }, loc));
        foreach (var track in tracks) stemMixer.Tracks.Add(track);
        stemMixer.HasStems = true;
        return tracks;
    }

    /// <summary>The stem mixer rebuilds on a worker after a project or audio change; a rebuild landing later would wipe the
    ///     tracks the case adds, so pump the UI thread until it is done.</summary>
    private static void WaitForStemMixer(StemMixerViewModel stemMixer, Window window)
    {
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

    private static void AssertSectionsMeasured(InspectorV3MixerView mixer, string body)
    {
        var sections = Named<Control>(mixer, body).GetVisualDescendants().OfType<InspectorV3Section>().Where(s => s.IsEffectivelyVisible).ToList();
        Assert.NotEmpty(sections);
        Assert.All(sections, s => Assert.True(s.Bounds is { Width: > 1, Height: > 1 }, $"{s.Name} measured {s.Bounds} in {body}"));
    }

    private static T Named<T>(Control root, string name) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void Capture(Window window, InspectorDock dock, int width, bool withStems, string culture, string tab)
    {
        if (!Dumping) return;
        var dir = Path.Combine(Path.GetTempPath(), "dc-1632");
        Directory.CreateDirectory(dir);
        using var frame = window.CaptureRenderedFrame();
        frame?.Save(Path.Combine(dir, $"wired-{tab}-{dock.ToString().ToLowerInvariant()}-{width}-{(withStems ? "stems" : "nostems")}-{culture}.png"),
            new PngBitmapEncoderOptions());
    }
}
