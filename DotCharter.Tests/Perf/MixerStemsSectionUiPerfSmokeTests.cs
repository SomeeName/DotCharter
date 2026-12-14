using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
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
///     The Mixer's Stems tab with stems, in a narrow side pane (380 px) and a wide bottom pane (1150 px), in English,
///     German and Japanese. The Levels card holds everything: the Original mix / Stems switch on its first row (with
///     "Waveform follows mix" beside it), Reset levels in its head, the guitar roles under the stem rows. There is no
///     second card, and a card alone in its row fills the width, so the pane never shows a half-empty column. With the
///     Rocksmith mix on, the reason stays readable above the disabled faders. With <c>DOTCHARTER_UI_SWEEP_DUMP=1</c> every
///     case is written to <c>%TEMP%\dc-1806\*.png</c>.
/// </summary>
[Collection("HeadlessUI")]
public sealed class MixerStemsSectionUiPerfSmokeTests
{
    private static bool Dumping => Environment.GetEnvironmentVariable("DOTCHARTER_UI_SWEEP_DUMP") == "1";

    public static TheoryData<InspectorDock, int, int, string, bool> Cases()
    {
        var cases = new TheoryData<InspectorDock, int, int, string, bool>();
        foreach (var culture in (string[])["en-US", "de-DE", "ja-JP"])
        {
            cases.Add(InspectorDock.Side, 380, 795, culture, false);
            cases.Add(InspectorDock.Bottom, 1150, 560, culture, false);
        }
        cases.Add(InspectorDock.Side, 380, 795, "en-US", true);
        cases.Add(InspectorDock.Bottom, 1150, 560, "en-US", true);
        return cases;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task StemsTab_IsOneFullWidthLevelsCard(InspectorDock dock, int width, int height, string culture, bool rocksmithMix) =>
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
                added = AddStems(stemMixer);
                vm.Transport.RocksmithMix.IsOn = rocksmithMix;
                vm.SelectedTabIndex = InspectorViewModel.MixerTabIndex;
                vm.MixerSections.ChooseCommand.Execute(MixerSection.Stems);
                HeadlessSettle.Settle(window);
                Capture(window, dock, width, culture, rocksmithMix);

                var mixer = view.GetVisualDescendants().OfType<InspectorV3MixerView>().Single(v => v.IsEffectivelyVisible);
                var flow = Named<InspectorV3FlowPanel>(mixer, "StemsFlow");
                var sections = flow.Children.OfType<InspectorV3Section>().Where(s => s.IsVisible).ToList();
                Assert.NotEmpty(sections);
                Assert.All(sections, s => Assert.True(s.Bounds is { Width: > 1, Height: > 1 }, $"{s.Name} measured {s.Bounds}"));

                // No half-empty columns: a card alone in its row fills the width.
                foreach (var section in sections)
                {
                    var beside = sections.Any(o => o != section && o.Bounds.Top < section.Bounds.Bottom && section.Bounds.Top < o.Bounds.Bottom);
                    if (beside) continue;
                    Assert.True(section.Bounds.Width >= flow.Bounds.Width - 1,
                        $"{section.Name} stands alone in its row but is {section.Bounds.Width} of {flow.Bounds.Width} px wide ({width} px pane)");
                }

                // One Levels card, no separate Stems card; the switch leads it, Reset levels sits in its head.
                var levels = Named<InspectorV3Section>(mixer, "V3MixerLevels");
                Assert.Equal(flow.Bounds.Width, levels.Bounds.Width, 0.5);
                Assert.DoesNotContain(mixer.GetVisualDescendants().OfType<Control>(), c => c.Name == "V3MixerStemSet");
                Assert.Same(Named<Control>(mixer, "V3ResetLevels"), levels.Action);
                var playback = Named<Control>(mixer, "V3PlaybackRow");
                var recording = Named<Control>(mixer, "V3LevelsRecording");
                Assert.True(playback.IsEffectivelyVisible && playback.Bounds is { Width: > 1, Height: > 1 }, $"the switch row measured {playback.Bounds}");
                Assert.True(Top(playback, levels) < Top(recording, levels), "the Original / Stems switch must come before the Recording group");
                Assert.True(IsInside(Named<Control>(mixer, "V3WaveformFollowsMix"), playback), "Waveform follows mix belongs on the switch row");
                Assert.True(IsInside(Named<Control>(mixer, "V3GuitarRoles"), recording), "the guitar roles belong with the stem rows");
                Assert.True(Top(Named<Control>(mixer, "V3RecordingRows"), levels) < Top(Named<Control>(mixer, "V3GuitarRoles"), levels));

                // The Rocksmith mix: the reason stays readable (enabled, measured) above the faders it disables.
                var reason = Named<TextBlock>(mixer, "V3RocksmithMixReason");
                Assert.Equal(rocksmithMix, reason.IsEffectivelyVisible);
                var faders = recording.GetVisualDescendants().OfType<Slider>().Where(s => s.IsEffectivelyVisible).ToList();
                Assert.NotEmpty(faders);
                Assert.All(faders, s => Assert.Equal(!rocksmithMix, s.IsEffectivelyEnabled));
                if (rocksmithMix)
                {
                    Assert.True(reason.IsEffectivelyEnabled && reason.Bounds is { Width: > 1, Height: > 1 }, $"the reason measured {reason.Bounds}");
                    Assert.Equal(localization["Mix_RocksmithMixOn"], reason.Text);
                    Assert.True(Top(reason, levels) < Top(playback, levels));
                    Assert.False(Named<Control>(mixer, "V3ResetLevels").IsEffectivelyEnabled);
                }
            }
            finally
            {
                window.Close();
                vm.Transport.RocksmithMix.IsOn = false;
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

    /// <summary>The stem mixer rebuilds on a worker after an audio change; pump the UI thread until it is done, so a late
    ///     rebuild cannot wipe the tracks the case adds.</summary>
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

    private static double Top(Visual control, Visual root) => control.TranslatePoint(default, root)?.Y ?? double.NaN;

    private static bool IsInside(Visual control, Visual parent) => control.GetVisualAncestors().Contains(parent);

    private static T Named<T>(Control root, string name) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    private static void Capture(Window window, InspectorDock dock, int width, string culture, bool rocksmithMix)
    {
        if (!Dumping) return;
        var dir = Path.Combine(Path.GetTempPath(), "dc-1806");
        Directory.CreateDirectory(dir);
        using var frame = window.CaptureRenderedFrame();
        frame?.Save(Path.Combine(dir, $"stems-{dock.ToString().ToLowerInvariant()}-{width}-{culture}{(rocksmithMix ? "-rsmix" : "")}.png"),
            new PngBitmapEncoderOptions());
    }
}
