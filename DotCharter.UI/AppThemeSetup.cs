// Theme setup at startup: the user's colour overrides over the one theme, the UI scale, and the chart palette hook.
using Microsoft.Extensions.DependencyInjection;
using DotCharter.UI.Controls.Themes;
using DotCharter.UI.Services;
using DotCharter.UI.Theming;
using ChartEditorViewModel = DotCharter.UI.ViewModels.Editor.ChartEditorViewModel;

namespace DotCharter.UI;

/// <summary>Applies the theme before the main window is constructed, so everything paints right the first time.</summary>
internal static class AppThemeSetup
{
    /// <summary>Applies the theme and the UI scale, and hooks the chart palette; the hook's undo goes to <paramref name="unhooks" />.</summary>
    internal static void Apply(
        IThemeService themeService, AppConfig appConfig, ICollection<Action> unhooks, Func<IServiceProvider?> currentServices)
    {
        // The app has ONE theme (0.62). Community theme packs and the five
        // sibling presets are gone with the picker that selected them, so
        // there is nothing to resolve here any more — only the user's own
        // per-token overrides to lay over it.
        //
        // Applied before the main window is constructed so everything paints
        // correctly first time.
        themeService.ApplyPreset(ThemePresets.Default, StartupOverrides(appConfig));

        // Global UI scale (accessibility): seed before the window is built so it
        // applies its LayoutTransform on first layout.
        //
        // The MANUAL value first, then the mode. Under Auto that number is only
        // a starting point — MainWindow re-derives from its own client height in
        // Loaded, before RestoreOnLoad — but seeding it anyway means a user who
        // switches Auto off gets the factor they last chose rather than 1.0.
        UiScaleController.Set(appConfig.UiScale);
        UiScaleController.SetAutoMode(appConfig.UiScaleAuto);

        // Wire chart-renderer palette (2D Avalonia + 3D Vulkan string colors)
        // to the same theme service so runtime preset changes propagate.
        ChartTheme.Attach(themeService);
        Action redrawOnThemeChange = () => { currentServices()?.GetService<ChartEditorViewModel>()?.RequestRedraw(); };
        ChartTheme.ThemeChanged += redrawOnThemeChange;
        unhooks.Add(() => ChartTheme.ThemeChanged -= redrawOnThemeChange);
    }

    /// <summary>
    ///     The token overrides laid over the theme at startup. The colour-blind-safe string preset (if
    ///     any) is merged OVER the free-form colour overrides so the String* tokens win — the
    ///     fretboard reads these. The saved dictionary is copied, never changed.
    /// </summary>
    internal static Dictionary<string, string> StartupOverrides(AppConfig appConfig)
    {
        var startupOverrides = new Dictionary<string, string>(appConfig.ThemeColorOverrides);
        foreach (var kv in StringColorPresets.GetOverrides(appConfig.StringColorPresetId))
            startupOverrides[kv.Key] = kv.Value;
        return startupOverrides;
    }
}
