using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DotCharter.Localization;
using DotCharter.UI;
using DotCharter.UI.Controls;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.ViewModels.Editor.Inspector;
using DotCharter.UI.ViewModels.Shell;
using DotCharter.UI.Views.Editor;
using DotCharter.UI.Views.Editor.Inspector;
using DotCharter.UI.Views.Shell;
using DotCharter.UI.Views.Shell.Popovers;
using JuceSharp.AudioIo;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Tests.Perf;

/// <summary>
///     The DAW-style level rows and the fixed-width speed read-out, on the real
///     views over the app's own view models: the Mix pop-up's rows each carry their own M and S and
///     drive the same transport state the old separate buttons did, the pop-up is shorter than the
///     old layout, the Mixer tab's stem rows are the same row control, and the toolbar's speed button
///     keeps one width from 25 % to the maximum in English, German and Japanese. Width-shaped, so
///     this class is in the release's de-DE / ja-JP layout filter.
/// </summary>
[Collection("HeadlessUI")]
public sealed class MixLevelRowsUiPerfSmokeTests
{
    /// <summary>The old pop-up (levels, INPUT LEVEL, MUTE AND SOLO, CLICKS, QUICK BALANCE) measured
    /// 703 px tall in English at 344 px wide (now 384, for the M and S). The new one drops three sections.</summary>
    private const double OldMixPopoverHeight = 703;

    [Fact]
    public Task TheMixPopover_RowsCarryTheirOwnMuteAndSolo_AndItIsShorter() =>
        HeadlessSessionFixture.Dispatch(() =>
        {
            var shell = Shell();
            var t = shell.Transport;
            var mix = new MixPopoverView { DataContext = shell };
            var host = new StackPanel();
            host.Children.Add(mix);
            var window = NarrowWidthLayout.NewWindow(420, 1200, host);
            window.Show();
            var flags = (t.IsMasterMuted, t.IsSongMuted, t.IsSongSoloed, t.IsInputMuted, t.IsInputSoloed, t.IsMidiMuted, t.IsMidiSoloed);
            try
            {
                NarrowWidthLayout.Settle(window);
                NarrowWidthLayout.Capture(window, "mix-popover");
                Assert.True(mix.Bounds is { Width: > 1, Height: > 1 }, $"the Mix pop-up laid out as {mix.Bounds}");
                Assert.True(mix.Bounds.Height < OldMixPopoverHeight - 150,
                    $"the Mix pop-up is {mix.Bounds.Height:0.#} px tall; the old layout was {OldMixPopoverHeight} px and this one should be clearly shorter");

                // Each row's own M and S write exactly the transport flag the old buttons wrote.
                var rows = new (string Row, Func<bool> Mute, Func<bool>? Solo)[]
                {
                    ("MasterRow", () => t.IsMasterMuted, null),
                    ("SongRow", () => t.IsSongMuted, () => t.IsSongSoloed),
                    ("GuitarRow", () => t.IsInputMuted, () => t.IsInputSoloed),
                    ("ChartSoundRow", () => t.IsMidiMuted, () => t.IsMidiSoloed)
                };
                foreach (var (name, mute, solo) in rows)
                {
                    var row = NarrowWidthLayout.Named<MixLevelRow>(mix, name);
                    Assert.True(row.Bounds is { Width: > 1, Height: > 1 }, $"{name} laid out as {row.Bounds}");
                    AssertDrives(row, "MuteButton", mute, name);
                    var soloButton = NarrowWidthLayout.Named<ToggleButton>(row, "SoloButton");
                    if (solo is null) Assert.False(soloButton.IsEffectivelyVisible, $"{name} shows a solo it cannot have");
                    else AssertDrives(row, "SoloButton", solo, name);
                }

                Assert.True(NarrowWidthLayout.Named<MixLevelRow>(mix, "GuitarRow").ShowsMeter, "the guitar row lost its live meter");
                Assert.False(NarrowWidthLayout.Named<ToggleButton>(NarrowWidthLayout.Named<MixLevelRow>(mix, "PanRow"), "MuteButton").IsEffectivelyVisible,
                    "Track pan grew a mute");
            }
            finally
            {
                (t.IsMasterMuted, t.IsSongMuted, t.IsSongSoloed, t.IsInputMuted, t.IsInputSoloed, t.IsMidiMuted, t.IsMidiSoloed) = flags;
                window.Close();
            }
        }, TestContext.Current.CancellationToken);

    [Fact]
    public Task TheMixPopover_EverySliderStartsAtTheSameX_AndTheLevelSlidersEndAtTheSameX_AndShareOnePercentFormat() =>
        HeadlessSessionFixture.Dispatch(() =>
        {
            var shell = Shell();
            var mix = new MixPopoverView { DataContext = shell };
            var host = new StackPanel();
            host.Children.Add(mix);
            var window = NarrowWidthLayout.NewWindow(420, 1200, host);
            window.Show();
            try
            {
                NarrowWidthLayout.Settle(window);
                var sliders = mix.GetVisualDescendants().OfType<Slider>().Where(s => s.IsEffectivelyVisible).ToList();
                Assert.True(sliders.Count >= 7, $"the Mix pop-up has {sliders.Count} sliders");
                (double Left, double Right) Span(Slider s)
                {
                    var left = s.TranslatePoint(new Point(0, 0), mix)!.Value.X;
                    return (left, left + s.Bounds.Width);
                }

                var spans = sliders.Select(Span).ToList();
                Assert.True(spans.All(s => Math.Abs(s.Left - spans[0].Left) < 0.5),
                    "the sliders do not start at one x: " + string.Join(", ", spans.Select(s => s.Left.ToString("0.#"))));
                var level = new[] { "MasterRow", "SongRow", "GuitarRow", "ChartSoundRow", "PanRow" }
                    .Select(n => Span(NarrowWidthLayout.Named<Slider>(NarrowWidthLayout.Named<MixLevelRow>(mix, n), "RowSlider"))).ToList();
                Assert.True(level.All(s => Math.Abs(s.Right - level[0].Right) < 0.5),
                    "the level sliders do not end at one x: " + string.Join(", ", level.Select(s => s.Right.ToString("0.#"))));

                // One percent format for every read-out: the same text shape and the same fixed-digit control.
                var values = mix.GetVisualDescendants().OfType<TextBlock>()
                    .Where(t => t.IsEffectivelyVisible && t.Text is { Length: > 0 } x && x.Contains('%')).ToList();
                Assert.True(values.Count >= 6, $"found {values.Count} percent read-outs");
                Assert.All(values, v => Assert.IsType<FixedDigitsTextBlock>(v));
                var spaced = values.Select(v => v.Text!.Contains(" %") || v.Text.Contains(' ')).Distinct().ToList();
                Assert.True(spaced.Count == 1, "percent read-outs differ: " + string.Join(", ", values.Select(v => $"\"{v.Text}\"")));
            }
            finally
            {
                window.Close();
            }
        }, TestContext.Current.CancellationToken);

    [Fact]
    public Task TheMixerTabsStemRows_AreTheSameRowControl_AndTheirMuteAndSoloDriveTheStem() =>
        HeadlessSessionFixture.Dispatch(async () =>
        {
            var services = App.Services ?? throw new InvalidOperationException("the headless app session did not boot.");
            var vm = services.GetRequiredService<InspectorViewModel>();
            var stemMixer = services.GetRequiredService<StemMixerViewModel>();
            var state = services.GetRequiredService<ProjectState>();
            var previousTab = vm.SelectedTabIndex;
            var previousSection = vm.MixerSections.Section;
            var dir = Directory.CreateTempSubdirectory("dotcharter-mix-rows-ui-").FullName;
            Window? window = null;
            try
            {
                NarrowWidthLayout.SeedSong(state);
                var project = state.ActiveProject!;
                project.Stems.Clear();
                foreach (var name in new[] { "drums", "bass", "vocals", "other" })
                {
                    var path = Path.Combine(dir, name + ".wav");
                    var quiet = new float[4410];
                    using (var writer = new WavWriter(path, 44100, 2, WavSampleFormat.Pcm16))
                    {
                        writer.WritePlanar([quiet, quiet]);
                    }

                    project.Stems.Add(new Stem { Name = name, Path = path, Volume = 1.0 });
                }

                stemMixer.Rebuild();
                var view = new InspectorView { DataContext = vm };
                window = NarrowWidthLayout.NewWindow(480, 420, view);
                window.Show();
                vm.SelectedTabIndex = InspectorViewModel.MixerTabIndex;
                vm.MixerSections.ChooseCommand.Execute(MixerSection.Stems);
                await WaitFor(window, () => stemMixer is { HasStems: true, IsRebuilding: false } && stemMixer.Tracks.Count >= 5,
                    "the mixer never loaded the seeded stems");
                NarrowWidthLayout.Capture(window, "mixer-tab-stems");

                var mixer = view.GetVisualDescendants().OfType<MixerInspectorView>().Single();
                Assert.True(mixer.Bounds is { Width: > 1, Height: > 1 }, $"the Mixer tab laid out as {mixer.Bounds}");
                var rows = mixer.GetVisualDescendants().OfType<MixLevelRow>().ToList();
                Assert.Equal(stemMixer.Tracks.Count, rows.Count);
                foreach (var row in rows)
                {
                    var track = (StemTrackViewModel)row.DataContext!;
                    Assert.True(row.Bounds is { Width: > 1, Height: > 1 }, $"{track.DisplayName}'s row laid out as {row.Bounds}");
                    AssertDrives(row, "MuteButton", () => track.IsMuted, track.DisplayName);
                    if (!track.IsMasterMix) AssertDrives(row, "SoloButton", () => track.IsSolo, track.DisplayName);
                }
            }
            finally
            {
                foreach (var track in stemMixer.Tracks)
                    (track.IsMuted, track.IsSolo) = (false, false);
                vm.SelectedTabIndex = previousTab;
                vm.MixerSections.ChooseCommand.Execute(previousSection);
                window?.Close();
                try
                {
                    Directory.Delete(dir, true);
                }
                catch (IOException)
                {
                    // A stem file the engine still holds; the temp folder is the OS's to clear.
                }
            }
        }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("ja-JP")]
    public Task TheSpeedButton_KeepsOneWidth_WhileTheSpeedChanges(string culture) =>
        HeadlessSessionFixture.Dispatch(() =>
        {
            var shell = Shell();
            var localization = LocalizationService.Instance;
            var restore = localization.ConfiguredCulture;
            var previousSpeed = shell.Transport.PlaybackSpeed;
            Window? window = null;
            try
            {
                localization.SetConfiguredCulture(culture);
                var toolbar = new ToolbarView { DataContext = shell };
                window = NarrowWidthLayout.NewWindow(1600, 250, toolbar);
                window.Show();

                var widths = new List<(double Speed, double Width, string Text)>();
                foreach (var speed in new[] { 0.25, 0.7, 1.0, 2.0 })
                {
                    shell.Transport.PlaybackSpeed = speed;
                    NarrowWidthLayout.Settle(window);
                    var button = NarrowWidthLayout.Named<Button>(toolbar, "TempoFlyoutButton");
                    var label = NarrowWidthLayout.Named<TextBlock>(toolbar, "TempoLabel");
                    Assert.True(button.Bounds is { Width: > 1, Height: > 1 }, $"the speed button laid out as {button.Bounds}");
                    widths.Add((speed, button.Bounds.Width, label.Text ?? ""));
                    if (speed is 0.7 or 2.0) NarrowWidthLayout.Capture(window, $"toolbar-speed-{speed * 100:0}-{culture}");
                }

                var first = widths[0].Width;
                Assert.True(widths.All(w => Math.Abs(w.Width - first) < 0.01),
                    $"the speed button changes width as the speed changes ({culture}): " +
                    string.Join(", ", widths.Select(w => $"\"{w.Text}\" = {w.Width:0.##} px")));
            }
            finally
            {
                shell.Transport.PlaybackSpeed = previousSpeed;
                localization.SetConfiguredCulture(restore);
                window?.Close();
            }
        }, TestContext.Current.CancellationToken);

    private static MainWindowViewModel Shell() =>
        (App.Services ?? throw new InvalidOperationException("the headless app session did not boot."))
        .GetRequiredService<MainWindowViewModel>();

    // What a click does to a toggle, then the state it must have reached, both ways.
    private static void AssertDrives(MixLevelRow row, string buttonName, Func<bool> state, string what)
    {
        var button = NarrowWidthLayout.Named<ToggleButton>(row, buttonName);
        Assert.True(button.IsEffectivelyVisible && button.Bounds is { Width: > 1, Height: > 1 }, $"{what}'s {buttonName} laid out as {button.Bounds}");
        var before = state();
        button.IsChecked = !before;
        Dispatcher.UIThread.RunJobs();
        Assert.True(state() != before, $"{what}'s {buttonName} did not change the state it drives");
        button.IsChecked = before;
        Dispatcher.UIThread.RunJobs();
        Assert.True(state() == before, $"{what}'s {buttonName} did not change the state back");
    }

    private static async Task WaitFor(Window window, Func<bool> done, string what)
    {
        var clock = Stopwatch.StartNew();
        while (!done())
        {
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(60), $"Deadlock detector: {what}.");
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        NarrowWidthLayout.Settle(window);
    }
}
