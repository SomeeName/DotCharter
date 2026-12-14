using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using DotCharter.Presentation.Screens.Editor.InspectorV2;

namespace DotCharter.UI.Views.Editor.InspectorV3;

/// <summary>The shape's Frets / Name / Arpeggio / Double-stop line, shared by the shape section and the dense table.</summary>
public partial class InspectorV3ShapeFootView : UserControl
{
    public InspectorV3ShapeFootView() => InitializeComponent();

    /// <summary>Layout C's Bends picker at the end of the line.</summary>
    public bool ShowsBends
    {
        get => V3FootBends.IsVisible;
        set => V3FootBends.IsVisible = value;
    }

    public InspectorV3BendPicker Bends => V3FootBends;

    /// <summary>Enter in the Frets or Name field stages what was typed; Esc puts the chart's value back.</summary>
    private void Field_KeyDown(object? sender, KeyEventArgs e)
    {
        if (sender is not TextBox box) return;
        if (e.Key == Key.Enter) Commit(box);
        else if (e.Key == Key.Escape) box.Text = box == V3ShapeCode ? (DataContext as InspectorSoundViewModel)?.Shape.Code : (DataContext as InspectorSoundViewModel)?.Name;
        else return;
        e.Handled = true;
    }

    private void Field_LostFocus(object? sender, RoutedEventArgs e)
    {
        if (sender is TextBox box) Commit(box);
    }

    private void Commit(TextBox box)
    {
        if (DataContext is not InspectorSoundViewModel vm) return;
        if (box == V3ShapeCode) vm.Shape.TypeFretsCommand.Execute(box.Text);
        else vm.Options.SetNameCommand.Execute(box.Text);
    }
}
