// The modal Play Mode raises over a screen: the in-game settings window (every section drawn by its Settings view, Save / Cancel, its meter polling).

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DotCharter.Localization;
using DotCharter.Presentation.Dialogs;
using DotCharter.Presentation.Screens.Settings;
using DotCharter.Tests.Presentation.Settings;
using DotCharter.UI.Controls;
using DotCharter.UI.ViewModels.PlayMode;
using DotCharter.UI.Views.PlayMode;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Tests.Perf;

public sealed partial class PlayModeScreensUiPerfSmokeTests
{
    /// <summary>
    ///     The settings window (§6.5, #1095), section by section, over REAL
    ///     Settings tabs. Each section pane is an `IsVisible`-gated sibling
    ///     inside ONE gated overlay and draws a Settings view narrowed to the
    ///     section's rows, so a fault on any of them is invisible until the user
    ///     opens that section, and a view whose styles failed still ARRANGES with
    ///     no size. Every section is switched to, laid out and measured, and its
    ///     Settings view must measure too.
    /// </summary>
    [Fact]
    public async Task SettingsModal_laysOutEverySection_overItsSettingsView()
    {
        using var provider = SettingsModuleTests.Build();
        using var scope = provider.CreateScope();
        // Built here so the test disposes it: the window follows the process-wide
        // localization and would otherwise outlive the dispatch.
        using var sections = new CuratedSettingsViewModel(scope.ServiceProvider.GetServices<ISettingsTab>(),
            PlayModeSettingsSections.All, LocalizationService.Instance, new DialogsSlot(), null);
        await WithView((view, vm) =>
        {
            vm.Settings.OpenGameplaySettingsCommand.Execute(null);
            view.UpdateLayout();

            AssertLaidOut(view, "GameplaySettingsOverlayCard");
            AssertLaidOut(view, "GameSettingsNav");
            AssertLaidOut(view, "GameSettingsResetButton");
            AssertLaidOut(view, "GameSettingsSaveButton");
            AssertLaidOut(view, "GameSettingsCancelButton");
            AssertLaidOut(view, "GameSettingsFullSettingsLink");

            var card = Find(view, "GameplaySettingsOverlayCard");
            Assert.Equal(1020, card.Bounds.Width, 1);
            Assert.Equal(660, card.Bounds.Height, 1);

            var overlay = card.GetVisualAncestors().OfType<Panel>().First(p => p.Name == "GameplaySettingsOverlay");
            var scrim = overlay.GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("FireOverlayScrim"));
            Assert.NotNull(scrim.Background);
            Assert.True(scrim.Bounds.Width > 1 && scrim.Bounds.Height > 1);

            // One rail row per section, each realized and measured.
            var rail = overlay.GetVisualDescendants().OfType<RadioButton>().Where(r => r.Classes.Contains("FireNavRow")).ToList();
            Assert.Equal(vm.Settings.Sections.Items.Count, rail.Count);
            Assert.All(rail, r => Assert.True(r.Bounds is { Width: > 1, Height: > 1 }, $"rail row laid out as {r.Bounds}"));

            var panes = PlayModeView.GameplaySettingsPaneNames;
            Assert.Equal(panes.Length, vm.Settings.Sections.Items.Count);
            for (var section = 0; section < panes.Length; section++)
            {
                vm.Settings.Sections.Select(vm.Settings.Sections.Items[section].Key);
                view.UpdateLayout();

                AssertLaidOut(view, panes[section]);
                var pane = Find(view, panes[section]);
                var settingsViews = pane.GetVisualDescendants().OfType<UserControl>()
                    .Where(c => c.GetType().Namespace == "DotCharter.UI.Views.Settings").ToList();
                Assert.True(settingsViews.Count > 0, $"'{panes[section]}' draws no Settings view");
                Assert.All(settingsViews, v =>
                {
                    Assert.NotNull(v.DataContext);
                    Assert.True(v.Bounds is { Width: > 1, Height: > 1 },
                        $"{v.GetType().Name} in '{panes[section]}' laid out as {v.Bounds} — it rendered nothing");
                });
                foreach (var other in panes.Where(n => n != panes[section]))
                    Assert.False(Find(view, other).IsVisible, $"'{other}' is visible while '{panes[section]}' is selected");
                Assert.False(string.IsNullOrWhiteSpace(vm.Settings.Sections.SelectedTitle));
                AssertNarrowedCleanly(pane, panes[section]);
            }

            // The live levels strip sits above Settings ▸ Audio, outside Save.
            vm.Settings.Sections.Select(SettingsPageKeys.Audio);
            view.UpdateLayout();
            AssertLaidOut(view, "GameSettingsLevels");

            // A search with no hit says so instead of leaving a blank pane.
            vm.Settings.Sections.SearchText = "qzxjvw";
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Background);
            view.UpdateLayout();
            AssertLaidOut(view, "GameSettingsNoResults");
            vm.Settings.Sections.SearchText = "";

            // Every button in the window DOES something; nothing here is decoration.
            foreach (var button in overlay.GetVisualDescendants().OfType<Button>()
                         .Where(b => b.GetType() == typeof(Button))
                         .Where(b => !(b.Name ?? "").StartsWith("PART_", StringComparison.Ordinal))
                         .Where(b => b.IsEffectivelyVisible))
            {
                Assert.True(button.Command != null,
                    $"a button in the settings window ('{button.Name ?? button.Content?.ToString()}') has no command");
            }

            vm.Settings.Sections.CancelCommand.Execute(null);
            view.UpdateLayout();
            Assert.False(vm.Settings.IsGameplaySettingsOpen);
        }, settings: state => new PlayModeSettingsViewModel(state, LocalizationService.Instance, sections));
    }

    /// <summary>
    ///     A section narrowed to some rows must look like a page built for them:
    ///     a hidden row gives its space back (its item container hides too, so a
    ///     two-up grid closes the hole), a group with no row left hides with its
    ///     header, consecutive groups sit a group gap apart, and no label is cut
    ///     short.
    /// </summary>
    private static void AssertNarrowedCleanly(Control pane, string name)
    {
        var shown = pane.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible).ToList();

        foreach (var container in shown.OfType<ContentPresenter>().Where(c => c.GetVisualParent() is Panel && c.Child is { IsVisible: false } && c.Bounds.Height > 0))
            Assert.Fail($"'{name}': an item container stays visible around the hidden row '{container.DataContext}' and keeps its cell ({container.Bounds})");

        var groups = shown.OfType<Border>().Where(b => b.Classes.Contains("SettingsGroup")).ToList();
        foreach (var group in groups)
        {
            var hasRow = group.GetVisualDescendants().OfType<Control>()
                .Any(c => c.IsEffectivelyVisible && c is ToggleButton or ComboBox or RangeBase or TextBox or NumericUpDown or KeybindCaptureBox);
            Assert.True(hasRow, $"'{name}': a group shows its header with no row under it ({group.Bounds})");
        }

        var tops = groups.Select(g => (Top: g.TranslatePoint(default, pane)!.Value.Y, g.Bounds.Height)).OrderBy(g => g.Top).ToList();
        for (var i = 1; i < tops.Count; i++)
        {
            var gap = tops[i].Top - (tops[i - 1].Top + tops[i - 1].Height);
            Assert.True(gap <= 48, $"'{name}': {gap:F0} px of empty space between two groups");
        }

        foreach (var text in shown.OfType<TextBlock>().Where(t => t.TextLayout.TextLines.Any(l => l.HasCollapsed)))
            Assert.Fail($"'{name}': the label '{text.Text}' is cut short at {text.Bounds.Width:F0} px");
    }

    /// <summary>
    ///     The modal's live meter clock: it ticks while the modal is open and
    ///     STOPS when it closes. A Play Mode surface may not leave a clock
    ///     running behind the editor, and this one reads the audio capture ring
    ///     on every tick. Asserted on the poll COUNTER rather than on wall time
    ///     — the view's timer is driven here by calling the same entry point it
    ///     calls, so nothing in the default path is a sleep.
    ///     <para>The CLOCK itself is the view's, and since #658 the open flag it
    ///     follows is announced on <c>PlayModeViewModel.Settings</c>, not on Play
    ///     Mode — so the view must listen THERE. Asserted on the timer's state,
    ///     never on a tick.</para>
    /// </summary>
    [Fact]
    public async Task SettingsModal_pollsItsMetersOnlyWhileOpen()
    {
        await WithView((view, vm) =>
        {
            Assert.False(view.IsMeterClockRunning, "the meter clock runs with the modal closed");
            vm.Settings.OpenGameplaySettingsCommand.Execute(null);
            view.UpdateLayout();
            Assert.True(view.IsMeterClockRunning,
                "the modal opened and the view's meter clock did not start — it is not listening to Settings");

            // Opening polls once so the meter and the chip are populated in the
            // FIRST frame rather than 50 ms later.
            var afterOpen = vm.Settings.GameplaySettingsMeterPolls;
            Assert.True(afterOpen >= 1, "opening the modal did not seed the meters");

            vm.Settings.PollGameplaySettingsMeters();
            Assert.Equal(afterOpen + 1, vm.Settings.GameplaySettingsMeterPolls);

            vm.Settings.IsGameplaySettingsOpen = false;
            view.UpdateLayout();
            Assert.False(view.IsMeterClockRunning, "the meter clock outlived the modal");

            var afterClose = vm.Settings.GameplaySettingsMeterPolls;
            vm.Settings.PollGameplaySettingsMeters();
            Assert.Equal(afterClose, vm.Settings.GameplaySettingsMeterPolls);
        });
    }
}
