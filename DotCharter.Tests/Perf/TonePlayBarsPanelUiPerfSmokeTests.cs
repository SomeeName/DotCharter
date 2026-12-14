using System.Windows.Input;
using Avalonia.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.UI.Views.Dialogs;

namespace DotCharter.Tests.Perf;

/// <summary>The Tone designer's Play bars panel constructs, attaches and lays out its button and both bar fields, and prints its reason when greyed.</summary>
[Collection("HeadlessUI")]
public sealed class TonePlayBarsPanelUiPerfSmokeTests
{
    [Fact]
    public async Task ThePanel_IsLaidOut_WithItsReasonWhenGreyed() =>
        await HeadlessSessionFixture.Dispatch(() =>
        {
            var panel = new TonePlayBarsPanel { DataContext = new Bars() };
            var window = NarrowWidthLayout.NewWindow(600, 200, panel);
            try
            {
                window.Show();
                HeadlessSettle.Settle(window);
                var button = NarrowWidthLayout.Named<Button>(panel, "PlayBarsButton");
                var from = NarrowWidthLayout.Named<TextBox>(panel, "PlayBarsFrom");
                var to = NarrowWidthLayout.Named<TextBox>(panel, "PlayBarsTo");
                var reason = NarrowWidthLayout.Named<TextBlock>(panel, "PlayBarsReason");
                Assert.False(button.IsEffectivelyEnabled);
                Assert.True(reason.IsEffectivelyVisible);
                foreach (var control in new Control[] { button, from, to, reason })
                    Assert.True(control.Bounds.Width > 0 && control.Bounds.Height > 0, $"{control.Name} measured {control.Bounds}.");
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);

    private sealed class Bars : ObservableObject, IToneDesignerPlayBars
    {
        public int FromMeasure { get => 1; set { } }
        public int ToMeasure { get => 4; set { } }
        public bool IsPlaying => false;
        public bool CanPlay => false;
        public string UnavailableReason => "Open an arrangement with a beat map to play its bars.";
        public bool HasUnavailableReason => true;
        public ICommand PlayCommand { get; } = new RelayCommand(() => { }, () => false);
        public string PlayLabel => "Play bars";
    }
}
