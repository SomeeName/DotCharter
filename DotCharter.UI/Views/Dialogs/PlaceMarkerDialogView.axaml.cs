using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace DotCharter.UI.Views.Dialogs;

/// <summary>Place section / Place phrase. Up and Down in the name box walk the section list, so the keys never leave the box.</summary>
public partial class PlaceMarkerDialogView : UserControl
{
    public PlaceMarkerDialogView()
    {
        InitializeComponent();
        NameBox.AddHandler(KeyDownEvent, OnNameKeyDown, RoutingStrategies.Tunnel);
    }

    private void OnNameKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Down or Key.Up) || !ChoiceList.IsVisible || ChoiceList.ItemCount == 0) return;
        var next = ChoiceList.SelectedIndex + (e.Key == Key.Down ? 1 : -1);
        ChoiceList.SelectedIndex = Math.Clamp(next, 0, ChoiceList.ItemCount - 1);
        ChoiceList.ScrollIntoView(ChoiceList.SelectedIndex);
        e.Handled = true;
    }
}
