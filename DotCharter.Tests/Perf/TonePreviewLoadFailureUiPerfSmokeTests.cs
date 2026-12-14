using System.Windows.Input;
using Avalonia.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.UI.Views.Dialogs;

namespace DotCharter.Tests.Perf;

/// <summary>The preview target panel says when Rocksmith never loaded the tone, with a Reconnect beside it.</summary>
[Collection("HeadlessUI")]
public sealed class TonePreviewLoadFailureUiPerfSmokeTests
{
    [Fact]
    public async Task TheLoadFailure_AndItsReconnect_AreLaidOut() =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var panel = new TonePreviewTargetPanel { DataContext = new Targets() };
            var window = NarrowWidthLayout.NewWindow(600, 240, panel);
            try
            {
                window.Show();
                HeadlessSettle.Settle(window);
                var failure = NarrowWidthLayout.Named<TextBlock>(panel, "InGameLoadFailure");
                var reconnect = NarrowWidthLayout.Named<Button>(panel, "InGameLoadReconnect");
                Assert.True(failure.IsEffectivelyVisible);
                Assert.Equal(Targets.Failure, failure.Text);
                Assert.True(failure.Bounds.Width > 0 && failure.Bounds.Height > 0, $"the failure line measured {failure.Bounds}.");
                Assert.True(reconnect.Bounds.Width > 0 && reconnect.Bounds.Height > 0, $"its Reconnect measured {reconnect.Bounds}.");
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);

    private sealed class Targets : ObservableObject, IToneDesignerPreviewTargets
    {
        public const string Failure = "Rocksmith didn't load the tone; you hear the game's fallback. Reconnect restarts the game.";

        public bool IsClone { get => false; set { } }
        public bool IsInGame { get => true; set { } }
        public bool CanUseInGame => true;
        public string InGameUnavailableReason => "";
        public bool HasInGameUnavailableReason => false;
        public string InGameLoadFailure => Failure;
        public bool HasInGameLoadFailure => true;
        public ICommand ReconnectCommand { get; } = new RelayCommand(() => { });
        public bool CanLaunch => true;
        public ICommand LaunchCommand { get; } = new RelayCommand(() => { });
        public string AsioNote => "";
        public bool HasAsioNote => false;
        public string Status => "";
        public bool HasStatus => false;
    }
}
