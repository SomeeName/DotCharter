using Avalonia;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using DotCharter.Tone.Audio.Tonelab;
using DotCharter.UI.Views.Dialogs;

namespace DotCharter.Tests.Perf;

/// <summary>
///     The Tone Designer footer at the owner's size (about 1450 px wide) while Rocksmith cannot be
///     chosen yet: the reason, "Start Rocksmith" and "Reconnect" show in full, inside the preview
///     panel and left of Done (#1230: the button was cut to "Start Rocksm"). Runs in every culture
///     of the release's layout sweep.
/// </summary>
[Collection("HeadlessUI")]
public sealed class ToneDesignerPreviewLaunchFitUiPerfSmokeTests
{
    private const double OwnerWidth = 1450;
    private const double OwnerHeight = 820;

    [Theory]
    [InlineData(GameToneLaunchFailure.None)]
    [InlineData(GameToneLaunchFailure.SteamNotRunning)]
    [InlineData(GameToneLaunchFailure.IniRefused)]
    public async Task TheReasonAndItsButtons_ShowInFull_LeftOfDone(GameToneLaunchFailure failure)
    {
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var session = new FakeTonelabSession { State = TonelabSessionState.Disconnected, CanLaunch = true, LastLaunchFailure = failure };
            var vm = ToneDesignerPreviewTargetUiPerfSmokeTests.CreateViewModel(session);
            var dialog = new ToneDesignerDialogView { DataContext = vm };

            ToneDesignerPreviewTargetUiPerfSmokeTests.WithLaidOutDialog(dialog, () =>
            {
                var panel = ToneDesignerPreviewTargetUiPerfSmokeTests.Named<StackPanel>(dialog, "PreviewTargetPanel");
                var done = dialog.GetLogicalDescendants().OfType<Button>().Single(b => b.IsDefault);
                var panelRect = RectIn(panel, dialog);
                var doneRect = RectIn(done, dialog);
                Assert.True(panelRect.Right <= doneRect.Left + 0.5, $"the preview panel {panelRect} runs into Done {doneRect}");

                AssertFits(ToneDesignerPreviewTargetUiPerfSmokeTests.Named<TextBlock>(dialog, "InGameReason"), panel);
                AssertFits(ToneDesignerPreviewTargetUiPerfSmokeTests.Named<Button>(dialog, "InGameLaunch"), panel);
                AssertFits(ToneDesignerPreviewTargetUiPerfSmokeTests.Named<Button>(dialog, "InGameReconnect"), panel);
            }, OwnerWidth, OwnerHeight);
            vm.Dispose();
        }, TestContext.Current.CancellationToken);
    }

    /// <summary>Shown, arranged at least as wide as it asked for, and wholly inside the panel (whose MaxWidth clips).</summary>
    private static void AssertFits(Control control, Control panel)
    {
        Assert.True(control.IsEffectivelyVisible, $"{control.Name} is not shown");
        var rect = RectIn(control, panel);
        Assert.True(rect.Width > 1 && rect.Height > 1, $"{control.Name} laid out {rect}");
        Assert.True(control.DesiredSize.Width <= control.Bounds.Width + 0.5,
            $"{control.Name} wants {control.DesiredSize.Width:0.#} px but got {control.Bounds.Width:0.#}");
        Assert.True(rect.Left >= -0.5 && rect.Right <= panel.Bounds.Width + 0.5,
            $"{control.Name} at {rect} is cut off by the {panel.Bounds.Width:0.#} px preview panel");
    }

    private static Rect RectIn(Visual control, Visual ancestor)
    {
        var origin = control.TranslatePoint(default, ancestor);
        Assert.True(origin is not null, $"{(control as Control)?.Name} is not under {(ancestor as Control)?.Name}");
        return new Rect(origin!.Value, control.Bounds.Size);
    }
}
