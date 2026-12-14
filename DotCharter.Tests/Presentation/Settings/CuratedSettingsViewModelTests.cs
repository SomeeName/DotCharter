using DotCharter.Localization;
using DotCharter.Presentation.Contracts.Settings;
using DotCharter.Presentation.Dialogs;
using DotCharter.Presentation.Screens.Settings;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Tests.Presentation.Settings;

/// <summary>
///     #1095: Play Mode's settings window is a curated subset of the Settings pages, drawn by their views over their
///     tabs, and it saves the way Settings does.
/// </summary>
public sealed class CuratedSettingsViewModelTests
{
    /// <summary>Every row the window shows is a row of the Settings page the section is named after, so it carries
    /// that page's label key and is drawn by that page's control.</summary>
    [Fact]
    public void EveryPlayModeRow_IsARowOfTheSettingsPageItIsFiledUnder()
    {
        using var provider = SettingsModuleTests.Build();
        using var scope = provider.CreateScope();
        var tabs = scope.ServiceProvider.GetServices<ISettingsTab>().ToDictionary(t => t.Key, StringComparer.Ordinal);

        var wrong = new List<string>();
        var count = 0;
        foreach (var section in PlayModeSettingsSections.All)
        {
            Assert.Contains(SettingsRail.Entries, e => e.Key == section.PageKey);
            foreach (var (tabKey, rows) in section.Rows)
            {
                if (!section.Entry.Tabs.Contains(tabKey)) wrong.Add($"{tabKey} is not drawn on {section.PageKey}");
                var groups = tabs[tabKey].SearchGroups;
                var onPage = Enumerable.Range(0, groups.Count).Where(i => SettingsRail.PageOf(tabKey, i) == section.PageKey)
                    .SelectMany(i => groups[i].Rows).Select(r => r.Key).ToHashSet(StringComparer.Ordinal);
                foreach (var row in rows ?? onPage)
                {
                    count++;
                    if (!onPage.Contains(row)) wrong.Add($"{row} is not a row of Settings ▸ {section.PageKey}");
                }
            }
        }

        Assert.True(wrong.Count == 0, string.Join("; ", wrong));
        Assert.True(count >= 50, $"only {count} rows in the Play Mode window");
    }

    [Fact]
    public void ASection_ShowsOnlyItsRows_AndClosingGivesSettingsItsWholePageBack()
    {
        using var provider = SettingsModuleTests.Build();
        using var scope = provider.CreateScope();
        using var window = Window(scope);
        window.Open();

        window.Select(SettingsPageKeys.Display);
        var graphics = (IGraphicsSettingsScreen)window.GraphicsTab!;
        Assert.DoesNotContain("graphics.maxFps", graphics.HiddenKeys);
        Assert.DoesNotContain("graphics.bloom", graphics.HiddenKeys);
        Assert.Contains("graphics.msaa", graphics.HiddenKeys);
        Assert.Contains("graphics.visualLead", graphics.HiddenKeys);
        Assert.True(window.IsDisplay);
        var appearance = (IAppearanceSettingsScreen)window.AppearanceTab!;
        Assert.DoesNotContain("appearance.uiScale", appearance.HiddenKeys);
        Assert.Contains("appearance.stringPalette", appearance.HiddenKeys);
        Assert.Contains("appearance.group.1", appearance.HiddenKeys);

        window.CancelCommand.Execute(null);
        Assert.Empty(graphics.HiddenKeys);
    }

    [Fact]
    public async Task Edits_WaitForSave_AndCancelPutsThemBack()
    {
        using var provider = SettingsModuleTests.Build();
        using var scope = provider.CreateScope();
        var config = scope.ServiceProvider.GetRequiredService<IConfigurationService>();
        using var window = Window(scope);
        var closed = 0;
        window.Closed += (_, _) => closed++;
        var before = config.LoadAppConfig().GameplayMetronomeEnabled;

        await OpenSettledAsync(window);
        var play = (PlaySettingsViewModel)window.PlayTab!;
        play.GameplayMetronomeEnabled = !before;
        Assert.True(window.HasUnsavedChanges);
        Assert.Equal(before, config.LoadAppConfig().GameplayMetronomeEnabled);

        window.CancelCommand.Execute(null);
        Assert.Equal(1, closed);
        Assert.Equal(before, play.GameplayMetronomeEnabled);
        Assert.Equal(before, config.LoadAppConfig().GameplayMetronomeEnabled);

        await OpenSettledAsync(window);
        play.GameplayMetronomeEnabled = !before;
        window.SaveCommand.Execute(null);
        Assert.Equal(2, closed);
        Assert.False(window.HasUnsavedChanges);
        Assert.Equal(!before, config.LoadAppConfig().GameplayMetronomeEnabled);
    }

    [Fact]
    public void Search_NarrowsToMatchingSections_AndSaysWhenNothingMatches()
    {
        using var provider = SettingsModuleTests.Build();
        using var scope = provider.CreateScope();
        using var window = Window(scope);
        window.Open();
        window.Select(SettingsPageKeys.Play);

        window.SearchText = LocalizationService.Instance["Settings_Graphics_Bloom"];
        Assert.Equal(SettingsPageKeys.Display, window.SelectedPage);
        Assert.False(window.HasNoResults);

        window.SearchText = "zzzz-no-such-setting";
        Assert.True(window.HasNoResults);
    }

    /// <summary>The window listens for a language switch without being held by it: the localization service outlives
    /// every app, so a strong handler pinned an undisposed window and, through its views, the app that drew it
    /// (<c>Perf/IsolatedAppReleaseUiPerfSmokeTests</c> failed after <c>PlayModeScreensUiPerfSmokeTests</c>).</summary>
    [Fact]
    public void AnUndisposedWindow_IsNotKeptAliveByTheLocalizationService()
    {
        var localization = FakeLocalization.English();
        var window = Abandon(localization);

        for (var i = 0; i < 3; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(window.IsAlive, "the localization service still holds a window nobody disposed");
        GC.KeepAlive(localization);
    }

    /// <summary>The weak subscription still relabels the window on a language switch.</summary>
    [Fact]
    public void ALanguageSwitch_StillRelabelsTheUnsavedText()
    {
        var localization = FakeLocalization.English();
        using var window = new CuratedSettingsViewModel([], [], localization, new DialogsSlot(), null);
        var raised = new List<string?>();
        window.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        localization.SwitchTo("de-DE");

        Assert.Contains(nameof(CuratedSettingsViewModel.UnsavedChangesText), raised);
    }

    /// <summary>
    ///     Opens the window and waits for the Audio tab's device probe to land. The test dispatcher runs posted work
    ///     inline, so the probe's landing runs on a pool thread and moves the device rows while this thread reads the
    ///     unsaved count: Save could rebaseline mid-landing and still count the rows as an edit (#1214). The real app
    ///     lands the probe on the UI thread, so only the test needs to wait.
    /// </summary>
    private static async Task OpenSettledAsync(CuratedSettingsViewModel window)
    {
        window.Open();
        var audio = (AudioSettingsViewModel)window.AudioTab!;
        await BoundedWait.ForAsync(audio.DeviceProbe, "the Audio tab's device probe", TestContext.Current.CancellationToken);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static WeakReference Abandon(ILocalizationService localization) =>
        new(new CuratedSettingsViewModel([], [], localization, new DialogsSlot(), null));
    private static CuratedSettingsViewModel Window(IServiceScope scope) =>
        new(scope.ServiceProvider.GetServices<ISettingsTab>(), PlayModeSettingsSections.All, LocalizationService.Instance,
            new DialogsSlot(), null);
}
