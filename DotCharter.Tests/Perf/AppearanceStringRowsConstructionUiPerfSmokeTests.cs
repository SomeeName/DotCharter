using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using DotCharter.Presentation.Screens.Settings;
using DotCharter.Presentation.Shared;
using DotCharter.Services.Infrastructure.Appearance;
using DotCharter.UI.Platform;
using DotCharter.UI.Theming;
using DotCharter.UI.Views.Settings;
using static DotCharter.Tests.Presentation.Settings.AppearanceStubs;

namespace DotCharter.Tests.Perf;

/// <summary>
///     #1087: Settings ▸ Appearance shows the 8th string's colour row right after the 7th's, built
///     from the REAL token catalogue and theme (not a fake list), attached to a window and laid out,
///     and the row measures non-zero. With <c>DOTCHARTER_RIG_CAPTURE_DIR</c> and the capture switch
///     set, it also writes the Strings group before the change (no 8th row, the old 7th label) and
///     after it.
/// </summary>
[Collection("HeadlessUI")]
public sealed class AppearanceStringRowsConstructionUiPerfSmokeTests
{
    private const double TabWidth = 960;

    [Fact]
    public async Task TheEighthStringRow_MeasuresNonZero_RightAfterTheSeventh()
    {
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var localization = FakeLocalization.For(HeadlessSessionFixture.SweptCulture);
            var vm = NewViewModel(new AppearanceTheme(new ThemeService()), localization);
            var tab = new AppearanceSettingsView { DataContext = vm };
            var window = new Window { Width = TabWidth, Height = 900, Content = tab };
            window.Show();
            try
            {
                var rows = LaidOutStringRows(tab, ThemePresets.CustomizableTokens.Count);
                var seventh = rows.FindIndex(r => r.Name == localization["ThemeToken_StringExtra"]);
                Assert.True(seventh >= 0, "the 7th string row was not found");
                Assert.True(seventh + 1 < rows.Count, "no row follows the 7th string");

                var eighth = rows[seventh + 1];
                Assert.Equal(localization["ThemeToken_StringEighth"], eighth.Name);
                Assert.True(eighth.Row.IsEffectivelyVisible && eighth.Row.Bounds is { Width: > 0, Height: > 0 },
                    $"the 8th string row laid out as {eighth.Row.Bounds}");
                var picker = eighth.Row.GetLogicalDescendants().OfType<ColorPicker>().Single();
                Assert.True(picker.Bounds is { Width: > 0, Height: > 0 }, $"its colour picker laid out as {picker.Bounds}");
                Assert.Equal("#787878", eighth.Row.GetLogicalDescendants().OfType<TextBlock>()
                    .Single(t => t.Classes.Contains("ThemeHex")).Text);
            }
            finally
            {
                window.Close();
            }

            CaptureStringsGroup();
        }, CancellationToken.None);
    }

    private static AppearanceSettingsViewModel NewViewModel(IAppearanceTheme theme, FakeLocalization localization)
    {
        var vm = new AppearanceSettingsViewModel(new FakeConfigurationService(), localization, theme, new FakeScale(),
            new SettingsSession());
        vm.Load();
        return vm;
    }

    /// <summary>The colour rows in the order they lay out. The groups stack in a chunked panel
    /// that realizes a heading per turn, so this pumps until every row exists.</summary>
    private static List<(string Name, Border Row)> LaidOutStringRows(Control tab, int expected)
    {
        List<(string Name, Border Row)> rows = [];
        for (var pass = 0; pass < 50; pass++)
        {
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            tab.UpdateLayout();
            rows = [.. tab.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("ThemeToken"))
                .Select(b => (b.GetLogicalDescendants().OfType<TextBlock>().First(t => t.Classes.Contains("SettingTitle")).Text ?? "", b))];
            if (rows.Count >= expected) break;
        }

        Assert.Equal(expected, rows.Count);
        return rows;
    }

    private static void CaptureStringsGroup()
    {
        var dir = Environment.GetEnvironmentVariable("DOTCHARTER_RIG_CAPTURE_DIR");
        if (!UiSweepRunner.CaptureEnabled || string.IsNullOrWhiteSpace(dir)) return;
        Directory.CreateDirectory(dir);
        var culture = HeadlessSessionFixture.SweptCulture;
        foreach (var before in new[] { true, false })
        {
            var localization = FakeLocalization.For(culture);
            var real = new AppearanceTheme(new ThemeService());
            var vm = NewViewModel(before ? new WithoutEighthRow(real) : real, localization);
            if (before && culture.StartsWith("en", StringComparison.OrdinalIgnoreCase))
            {
                // The 7th string's English label before #1087.
                var row = vm.ColorGroups.Cast<AppearanceColorGroupViewModel>().SelectMany(g => g.Rows)
                    .Single(r => r.TokenKey == ThemeTokens.StringExtra);
                row.Refresh("7th string or bass", row.Hex);
            }

            var tab = new AppearanceSettingsView { DataContext = vm };
            // The app's own ground, so the capture reads as it does on screen.
            var ground = new Avalonia.Media.SolidColorBrush(ThemePresets.Default.Colors[ThemeTokens.AppBackground]);
            var window = new Window { Width = TabWidth, Height = 520, Content = tab, Background = ground };
            window.Show();
            try
            {
                var rows = LaidOutStringRows(tab, vm.ColorGroups.Sum(g => g.Items.Count));
                var first = rows.First(r => r.Name == localization["ThemeToken_String1"]).Row;
                var scroller = tab.GetVisualDescendants().OfType<ScrollViewer>().First();
                var top = first.TranslatePoint(new Point(0, 0), (Visual)scroller.Content!)?.Y ?? 0;
                scroller.Offset = new Vector(0, Math.Max(0, top - 80));
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                using var frame = window.CaptureRenderedFrame();
                Assert.NotNull(frame);
                var name = $"settings-appearance-strings-{(before ? "before" : "after")}-{culture}.png";
                frame.Save(Path.Combine(dir, name), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
            }
            finally
            {
                window.Close();
            }
        }
    }

    /// <summary>The real theme with the 8th string's row left out: the tab as it was before #1087.</summary>
    private sealed class WithoutEighthRow(IAppearanceTheme inner) : IAppearanceTheme
    {
        public IReadOnlyList<ThemeTokenEntry> Tokens { get; } = [.. inner.Tokens.Where(t => t.Key != ThemeTokens.StringEighth)];
        public IReadOnlyList<StringPaletteEntry> StringPalettes => inner.StringPalettes;
        public string DefaultStringPaletteId => inner.DefaultStringPaletteId;
        public string GetHex(string tokenKey) => inner.GetHex(tokenKey);
        public void SetHex(string tokenKey, string hex) => inner.SetHex(tokenKey, hex);
        public void ApplyStringPalette(string paletteId) => inner.ApplyStringPalette(paletteId);
        public void ResetColors(string paletteId) => inner.ResetColors(paletteId);
        public void ApplyPersisted(IReadOnlyDictionary<string, string> freeFormOverrides, string paletteId) =>
            inner.ApplyPersisted(freeFormOverrides, paletteId);
        public IReadOnlyDictionary<string, string> FreeFormOverrides(bool excludeStringTokens) =>
            inner.FreeFormOverrides(excludeStringTokens);
    }
}
