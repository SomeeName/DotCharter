using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;
using DotCharter.Localization;
using DotCharter.Presentation.Screens.Editor.InspectorV2;
using DotCharter.Tests.Perf.InspectorCapture;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.ViewModels.Editor.Inspector;
using DotCharter.UI.Views.Editor;
using DotCharter.UI.Views.Editor.InspectorV3;
using Microsoft.Extensions.DependencyInjection;

namespace DotCharter.Tests.Perf;

/// <summary>
///     #1517 review finding 18: the German words that ran out of room in the v3 Inspector show whole. Song's "Zur
///     Abspielposition", the readiness lines, the EQ's "Anwenden auf" and a strip's "Audio anhängen…", in German on the
///     bottom dock at 600 px (the narrowest bench) and on the side dock.
/// </summary>
[Collection("HeadlessUI")]
public sealed class InspectorV3GermanFitUiPerfSmokeTests
{
    [Theory]
    [InlineData(InspectorDock.Bottom, 600, 524)]
    [InlineData(InspectorDock.Side, 460, 795)]
    public async Task GermanWords_ShowWhole_InSongReadinessAndMixer(InspectorDock dock, int width, int height) =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var localization = LocalizationService.Instance;
            var restoreCulture = localization.ConfiguredCulture;
            var services = InspectorCaptureFixture.Services;
            var state = services.GetRequiredService<ProjectState>();
            var vm = InspectorCaptureFixture.Inspector;
            var layouts = vm.SoundV2.Layouts;
            var (oldProject, oldArrangement) = (state.ActiveProject, state.ActiveArrangement);
            var restoreLayouts = InspectorCaptureFixture.KeepDockLayouts(layouts);
            localization.SetConfiguredCulture("de-DE");
            InspectorCaptureFixture.Seed(state);
            var view = new InspectorView { DataContext = vm };
            var window = InspectorCaptureFixture.NewWindow(width, height, view);
            try
            {
                layouts.SetDock(dock);
                layouts.Selected = layouts.Options.First(o => o.Key == "A");
                window.Show();

                // Song: the current section's detail with its "To playhead" button.
                vm.SelectedTabIndex = InspectorViewModel.SongTabIndex;
                vm.SongOverview.Places.Tab = 0;
                vm.SongOverview.Places.Current = vm.SongOverview.Places.Rows.FirstOrDefault(r => !r.IsStart);
                HeadlessSettle.Settle(window);
                var song = view.GetVisualDescendants().OfType<InspectorV3SongView>().Single();
                AssertWhole(song.Detail, localization["InspectorV3_Song_ToPlayhead"], "the Song detail");

                // Nothing selected: the readiness lines.
                vm.SelectedTabIndex = 0;
                vm.Queue.Refresh();
                HeadlessSettle.Settle(window);
                AssertNoTextCut(view.GetVisualDescendants().OfType<InspectorV3ReadinessView>().Single(r => r.IsEffectivelyVisible), "the readiness lines");

                // Mixer: a strip's "Attach audio…" and the EQ routing's "Apply to".
                vm.SelectedTabIndex = InspectorViewModel.MixerTabIndex;
                vm.MixerSections.ChooseCommand.Execute(MixerSection.Stems);
                HeadlessSettle.Settle(window);
                var mixer = view.GetVisualDescendants().OfType<InspectorV3MixerView>().Single();
                AssertNoTextCut(mixer, "the Stems strips");
                vm.MixerSections.ChooseCommand.Execute(MixerSection.Eq);
                HeadlessSettle.Settle(window);
                AssertNoTextCut(mixer.GetVisualDescendants().OfType<Control>().Single(c => c.Name == "V3EqRouting"), "the EQ routing");
            }
            finally
            {
                window.Close();
                vm.SelectedTabIndex = 0;
                restoreLayouts();
                state.ActiveProject = oldProject;
                state.ActiveArrangement = oldArrangement;
                localization.SetConfiguredCulture(restoreCulture);
                CultureInfo.CurrentUICulture = localization.Culture;
            }
        }, CancellationToken.None);

    private static void AssertWhole(Control root, string caption, string where)
    {
        var control = root.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, caption));
        Assert.True(control.IsEffectivelyVisible, $"'{caption}' is hidden in {where}");
        var text = control.GetVisualDescendants().OfType<TextBlock>().Single();
        Assert.True(OverflowsBox(text, root) is null, $"'{caption}' runs past the right edge of {where}");
    }

    /// <summary>The first box (a button, a border, or <paramref name="root" />) that <paramref name="text" /> sticks out of on the right, which clips it.</summary>
    private static string? OverflowsBox(TextBlock text, Control root)
    {
        foreach (var box in text.GetVisualAncestors().OfType<Control>().TakeWhile(a => !ReferenceEquals(a, root)).Where(a => a is Button or Border).Append(root))
        {
            var right = text.TranslatePoint(new Point(text.Bounds.Width, 0), box)!.Value.X;
            if (right > box.Bounds.Width + 0.5) return box.Name is { Length: > 0 } name ? name : box.GetType().Name;
        }

        return null;
    }

    /// <summary>No shown text in <paramref name="root" /> is cut: no line ends in an ellipsis, and no unwrapped line is wider than its box.</summary>
    private static void AssertNoTextCut(Control root, string where)
    {
        var cut = new List<string>();
        foreach (var text in root.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text)))
        {
            if (text.TextLayout.TextLines.Any(l => l.HasCollapsed)) cut.Add($"'{text.Text}' ends in an ellipsis");
            else if (text.TextWrapping == TextWrapping.NoWrap && text.TextLayout.WidthIncludingTrailingWhitespace > text.Bounds.Width + 0.5)
                cut.Add($"'{text.Text}' needs {text.TextLayout.WidthIncludingTrailingWhitespace:0} px of {text.Bounds.Width:0}");
            else if (OverflowsBox(text, root) is { } box) cut.Add($"'{text.Text}' runs past the right edge of its {box}");
        }

        Assert.True(cut.Count == 0, $"text cut in {where}: " + string.Join("; ", cut));
    }
}
