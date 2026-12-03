using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using DotCharter.Presentation.Fakes.Home;
using DotCharter.UI;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.Views.Editor.Inspector;
using DotCharter.UI.Views.Home;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Tests.Perf;

/// <summary>
///     #1097: the views moved off the legacy button and toggle themes build, attach to a real
///     window and measure non-zero, and every button or toggle they hold wears a Fire theme.
///     Home's buttons are checked at rest, hovered and pressed, so a Fire theme whose state
///     rules never reach the presenter shows up here. With <c>DOTCHARTER_UI_SWEEP_DUMP=1</c> and
///     <c>DOTCHARTER_RIG_CAPTURE_DIR</c> set it also writes a PNG per view and state.
/// </summary>
[Collection("HeadlessUI")]
public sealed class FireButtonMigrationUiPerfSmokeTests
{
    private static readonly string[] LegacyThemes = ["SubtleButton", "PrimaryButton", "SecondaryButton", "SegToggle"];

    [Fact]
    public async Task Home_LaysOut_AndItsButtonsWearFireThemesInEveryState() =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var view = new HomeView { DataContext = FakeHomeScreen.Full() };
            var window = new Window { Width = 1280, Height = 760, Content = view };
            window.Show();
            try
            {
                Settle(window);
                Assert.True(view.Bounds is { Width: > 1, Height: > 1 }, $"HomeView laid out as {view.Bounds}");
                var buttons = new[] { "HomeSettings", "HomeCommandPalette", "HomePlayRecent", "HomeOpenChart" }
                    .Select(name => view.FindControl<Button>(name) ?? throw new InvalidOperationException($"{name} is gone"))
                    .ToList();
                foreach (var button in buttons)
                    Assert.True(button.Bounds is { Width: > 1, Height: > 1 }, $"{button.Name} laid out as {button.Bounds}");

                Capture(window, "home-rest.png");
                foreach (var state in new[] { ":pointerover", ":pressed" })
                {
                    foreach (var button in buttons) ((IPseudoClasses)button.Classes).Set(state, true);
                    Settle(window);
                    foreach (var button in buttons)
                        Assert.True(button.Bounds is { Width: > 1, Height: > 1 }, $"{button.Name} collapsed when {state}");
                    Capture(window, $"home{state.Replace(':', '-')}.png");
                    foreach (var button in buttons) ((IPseudoClasses)button.Classes).Set(state, false);
                }

                foreach (var button in buttons) AssertFireTheme(button);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);

    public static TheoryData<Type> SoundViews =>
    [
        typeof(SoundNoteTechniqueView), typeof(SoundChordTechniqueView), typeof(SoundChordAllStringsView),
        typeof(SoundNoteDetailView), typeof(SoundLibraryTemplateView), typeof(SoundShapeView)
    ];

    [Theory]
    [MemberData(nameof(SoundViews))]
    public async Task ASoundView_LaysOut_AndItsTogglesWearTheFireSegment(Type viewType) =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var vm = (App.Services ?? throw new InvalidOperationException("the headless app session did not boot."))
                .GetRequiredService<InspectorViewModel>();
            var view = (Control)Activator.CreateInstance(viewType)!;
            view.DataContext = vm;
            var host = new UserControl { Content = view };
            host.Styles.Add(new Avalonia.Markup.Xaml.Styling.StyleInclude(new Uri("avares://DotCharter/"))
            {
                Source = new Uri("avares://DotCharter/Views/Editor/InspectorStyles.axaml")
            });
            var window = new Window { Width = 420, Height = 900, Content = host };
            window.Show();
            try
            {
                Settle(window);
                Assert.True(view.Bounds is { Width: > 1, Height: > 1 }, $"{viewType.Name} laid out as {view.Bounds}");
                foreach (var toggle in view.GetLogicalDescendantsOfType<ToggleButton>().Where(t => t.Classes.Contains("Seg")))
                    Assert.Equal("FireSegToggle", ThemeKey(toggle));
                // SoundShapeView and SoundInspectorView still hold Subtle/Primary rows; only the
                // retired toggle theme is pinned here (LegacyButtonThemeRatchetTests counts the rest).
                foreach (var toggle in view.GetLogicalDescendantsOfType<ToggleButton>())
                    Assert.NotEqual("SegToggle", ThemeKey(toggle));
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);

    /// <summary>
    ///     Each Fire twin with the box, font size and weight the legacy button it replaced
    ///     measured, laid side by side with the legacy theme on 2026-12-01 before the legacy
    ///     themes were deleted (#1097). Columns: the view styles that host it, the theme, the
    ///     classes, the local values the views set, then width, height, font size and weight.
    /// </summary>
    public static TheoryData<string, string, string, string, double, double, double, string> SizeTwins => new()
    {
        // Subtle, Subtle Compact, Subtle Danger, Secondary and Primary.
        { "", "FireGhostButton", "FireGhost Row", "", 139, 33, 13, "Medium" },
        { "", "FireGhostButton", "FireGhost Row Compact", "", 122, 28, 12, "Medium" },
        { "", "DangerButton", "Danger Row", "", 155, 37, 13, "SemiBold" },
        { "", "FireGhostButton", "FireGhost Wide", "", 161, 39, 13, "SemiBold" },
        { "", "FirePrimaryButton", "FirePrimary Wide", "", 161, 39, 13, "SemiBold" },
        // Results' Subtle Compact with a floor, the sheet music toolbar (padding 6,0 on the old
        // Subtle) and Preview3D's GameIcon transport buttons (its view rule padded the old one 8,6).
        { "", "FireGhostButton", "FireGhost Row Compact", "MinWidth=96", 122, 28, 12, "Medium" },
        { "", "FireGhostButton", "FireGhost Row Compact", "MinHeight=20;Padding=5,0;FontSize=@FontSizeXs", 106, 20, 11, "Medium" },
        { "", "FireGhostButton", "FireGhost Row GameIcon", "Padding=7,5;MinWidth=0", 127, 29, 13, "Medium" },
        // The Play Mode menu's Primary under PlayModeStyles.
        { "PlayMode", "FirePrimaryButton", "PlayMenu FirePrimary Wide", "", 182, 41, 15, "SemiBold" },
        // The inspector's Subtle Compact and Primary Compact rows under InspectorStyles.
        { "Inspector", "FireGhostButton", "FireGhost Row Compact", "", 124, 23, 12, "Bold" },
        { "Inspector", "FireGhostButton", "FireGhost Row Compact", "Padding=4,0", 120, 17, 12, "Bold" },
        { "Inspector", "FireGhostButton", "FireGhost Row Compact", "Padding=0", 112, 17, 12, "Bold" },
        { "Inspector", "FireGhostButton", "FireGhost Row Compact Lit", "", 141, 29, 13, "Bold" },
    };

    /// <summary>
    ///     #1097: each Fire size variant lays out to exactly the box, font size and weight of the
    ///     legacy button it replaced, so a view that swapped one for the other kept its layout.
    ///     A scope hosts it in a view's own styles (the inspector restyles its row buttons, Play
    ///     Mode its menu buttons); setters are local values the views set on the button.
    /// </summary>
    [Theory]
    [MemberData(nameof(SizeTwins))]
    public async Task AFireSizeVariant_LaysOutLikeTheLegacyButtonItReplaced(string scope, string theme, string classes, string setters,
        double width, double height, double fontSize, string weight) =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var button = Make(theme, classes, setters);
            var host = new UserControl { Content = button, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };
            if (scope.Length > 0)
            {
                host.Styles.Add(new Avalonia.Markup.Xaml.Styling.StyleInclude(new Uri("avares://DotCharter/"))
                {
                    Source = new Uri(scope == "Inspector" ? "avares://DotCharter/Views/Editor/InspectorStyles.axaml" : "avares://DotCharter/Views/PlayMode/PlayModeStyles.axaml"),
                });
            }

            var window = new Window { Width = 800, Height = 200, Content = new StackPanel { Children = { new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Children = { host } } } } };
            window.Show();
            try
            {
                Settle(window);
                Assert.Equal(fontSize, button.FontSize);
                Assert.Equal(Enum.Parse<Avalonia.Media.FontWeight>(weight), button.FontWeight);
                Assert.True(Math.Abs(button.Bounds.Width - width) < 0.5 && Math.Abs(button.Bounds.Height - height) < 0.5,
                    $"{scope} {classes} {setters} is {button.Bounds.Size}, the legacy button it replaced was {width}x{height}");
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);

    private static Button Make(string theme, string classes, string setters)
    {
        var button = new Button { Content = "Restore checkpoint", Theme = (ControlTheme)Application.Current!.FindResource(theme)! };
        button.Classes.AddRange(classes.Split(' '));
        foreach (var setter in setters.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var (name, value) = (setter[..setter.IndexOf('=')], setter[(setter.IndexOf('=') + 1)..]);
            var resolved = value.StartsWith('@') ? Application.Current!.FindResource(value[1..])! : value;
            switch (name)
            {
                case "Padding": button.Padding = Thickness.Parse((string)resolved); break;
                case "MinHeight": button.MinHeight = double.Parse((string)resolved, System.Globalization.CultureInfo.InvariantCulture); break;
                case "MinWidth": button.MinWidth = double.Parse((string)resolved, System.Globalization.CultureInfo.InvariantCulture); break;
                case "FontSize": button.FontSize = (double)resolved; break;
                default: throw new ArgumentException($"unknown setter {name}");
            }
        }

        return button;
    }

    private static void AssertFireTheme(StyledElement control)
    {
        var key = ThemeKey(control);
        Assert.True(key is not null && key.StartsWith("Fire", StringComparison.Ordinal),
            $"{control.Name} wears {key ?? "no theme"}, not a Fire theme");
    }

    /// <summary>The resource key the control's theme was found under, or null.</summary>
    private static string? ThemeKey(StyledElement control)
    {
        if (control.Theme is not { } theme) return null;
        return LegacyThemes.Concat(["FireSegToggle", "FireGhostButton", "FirePrimaryButton"])
            .FirstOrDefault(key => Application.Current!.TryGetResource(key, null, out var found) && ReferenceEquals(found, theme))
            ?? "an unlisted theme";
    }

    private static void Settle(Window window)
    {
        for (var i = 0; i < 3; i++)
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }

        Dispatcher.UIThread.RunJobs();
    }

    private static void Capture(Window window, string file)
    {
        var dir = Environment.GetEnvironmentVariable("DOTCHARTER_RIG_CAPTURE_DIR");
        if (!UiSweepRunner.CaptureEnabled || string.IsNullOrWhiteSpace(dir)) return;
        Directory.CreateDirectory(dir);
        using var frame = window.CaptureRenderedFrame();
        frame?.Save(Path.Combine(dir, file), new PngBitmapEncoderOptions());
    }
}

file static class LogicalExtensions
{
    public static IEnumerable<T> GetLogicalDescendantsOfType<T>(this Control root) where T : Control =>
        Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(root).OfType<T>();
}
