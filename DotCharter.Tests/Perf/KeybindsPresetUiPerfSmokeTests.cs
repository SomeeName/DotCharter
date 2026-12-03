using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using DotCharter.Presentation.Screens.Settings;
using DotCharter.Services.Infrastructure.Input;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using DotCharter.Presentation.Fakes.Settings;
using DotCharter.UI.Views.Settings;

namespace DotCharter.Tests.Perf;

/// <summary>
///     Settings ▸ Keybinds with the preset picker (#1109), built for real,
///     attached to a window and laid out: the three preset buttons, the
///     "Custom (based on …)" line and the note naming the actions a preset left
///     without a key must all measure, and the picker row must fit the tab's
///     width in every language (German and Japanese are the long ones).
/// </summary>
[Collection("HeadlessUI")]
public sealed class KeybindsPresetUiPerfSmokeTests
{
    private const double TabWidth = 960;
    private const double TabHeight = 1400;

    [Fact]
    public async Task ThePresetPicker_ShowsThreePresets_AndFitsTheTab()
    {
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var tab = new KeybindsSettingsView { DataContext = FakeKeybindsSettingsScreen.Default() };
            WithLaidOutTab(tab, () =>
            {
                var picker = AssertMeasured(tab, "KeybindPresetPicker");
                var presets = PresetButtons(tab);
                Assert.Equal(3, presets.Count);
                Assert.All(presets, p => Assert.True(p.Bounds.Width > 40 && p.Bounds.Height > 20, $"a preset button measured {p.Bounds}"));
                Assert.Single(presets, p => p.IsChecked == true);
                AssertInsideTab(tab, picker);
                Assert.False(Named(tab, "KeybindPresetStatus").IsEffectivelyVisible, "an unedited preset says nothing");
                Assert.False(Named(tab, "KeybindPresetUnbound").IsEffectivelyVisible, "DotCharter leaves no action without a key");
            });
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ACustomisedPreset_SaysSo_AndNamesTheActionsWithoutAKey()
    {
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var tab = new KeybindsSettingsView { DataContext = FakeKeybindsSettingsScreen.PresetCustom() };
            WithLaidOutTab(tab, () =>
            {
                var status = AssertMeasured(tab, "KeybindPresetStatus");
                var unbound = AssertMeasured(tab, "KeybindPresetUnbound");
                AssertInsideTab(tab, status);
                AssertInsideTab(tab, unbound);
                Assert.True(PresetButtons(tab)[1].IsChecked == true, "Charter is the picked preset");
            });
        }, CancellationToken.None);
    }

    [Fact]
    public async Task ThePresetPicker_IsHiddenInMidiMode()
    {
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var tab = new KeybindsSettingsView { DataContext = FakeKeybindsSettingsScreen.MidiLive() };
            WithLaidOutTab(tab, () => Assert.False(Named(tab, "KeybindPresetPanel").IsEffectivelyVisible));
        }, CancellationToken.None);
    }

    /// <summary>
    ///     With <c>DOTCHARTER_UI_SWEEP_DUMP=1</c>, the real page over the real view
    ///     model, once per preset, to <c>DOTCHARTER_RIG_CAPTURE_DIR</c> (else the
    ///     system temp folder): the screenshots of #1109.
    /// </summary>
    [Fact]
    public async Task Capture_EachPreset()
    {
        if (Environment.GetEnvironmentVariable(UiSweepRunner.CaptureEnvVar) != "1") return;
        var dir = Environment.GetEnvironmentVariable("DOTCHARTER_RIG_CAPTURE_DIR") is { Length: > 0 } d ? d : Path.GetTempPath();
        Directory.CreateDirectory(dir);
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var cfg = new FakeConfigurationService();
            var state = new ProjectState { Keybinds = cfg.Keybinds };
            using var vm = new KeybindsSettingsViewModel(cfg, state, new NoDispatch(), FakeLocalization.English(), new FakeMidiTriggerInput());
            var tab = new KeybindsSettingsView { DataContext = vm };
            var window = new Window { Width = TabWidth, Height = 700, Content = tab };
            // The app's own ground, as the gallery capture does; a bare window is white.
            if (window.TryFindResource("AppBackground", out var ground) && ground is IBrush brush) window.Background = brush;
            window.Show();
            try
            {
                foreach (var option in vm.Presets)
                {
                    option.IsSelected = true;
                    window.UpdateLayout();
                    using var frame = window.CaptureRenderedFrame();
                    File.AppendAllText(Path.Combine(dir, "keybinds-preset-unbound.txt"),
                        $"{option.Label}: {string.Join(", ", KeybindPresets.Table(state.Keybinds.Preset).Unbound)}{Environment.NewLine}");
                    frame?.Save(Path.Combine(dir, $"keybinds-preset-{((KeybindPresetOptionViewModel)option).Preset}.png"), new PngBitmapEncoderOptions());
                }
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    private sealed class NoDispatch : IKeybindDispatch
    {
        public void RefreshBinds() { }

        public string? DescribeBinding(KeyChord chord) => null;
    }

    private static List<RadioButton> PresetButtons(Control tab) =>
        [.. Named(tab, "KeybindPresetPicker").GetVisualDescendants().OfType<RadioButton>()];

    private static void AssertInsideTab(Control tab, Control control)
    {
        var right = control.TranslatePoint(new Point(control.Bounds.Width, 0), tab)?.X ?? double.MaxValue;
        Assert.True(right <= TabWidth + 0.5, $"{control.Name} ends at {right:F0}, past the tab's {TabWidth} px");
    }

    private static Control Named(Control tab, string name) =>
        tab.GetLogicalDescendants().OfType<Control>().FirstOrDefault(c => c.Name == name)
        ?? throw new Xunit.Sdk.XunitException($"no control named {name}");

    private static Control AssertMeasured(Control tab, string name)
    {
        var control = Named(tab, name);
        Assert.True(control.IsEffectivelyVisible, $"{name} is hidden");
        Assert.True(control.Bounds.Width > 1 && control.Bounds.Height > 1, $"{name} measured {control.Bounds}");
        return control;
    }

    private static void WithLaidOutTab(Control tab, Action assert)
    {
        var window = new Window { Width = TabWidth, Height = 900, Content = tab };
        window.Show();
        try
        {
            tab.Measure(new Size(TabWidth, TabHeight));
            tab.Arrange(new Rect(0, 0, TabWidth, TabHeight));
            assert();
        }
        finally
        {
            window.Close();
        }
    }
}
