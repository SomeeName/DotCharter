using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using DotCharter.UI.ViewModels.Shell;

namespace DotCharter.UI.Views.Shell.Menus;

/// <summary>The editor bar's View menu (see <see cref="EditorTopMenu" />).</summary>
public partial class ViewMenu : EditorTopMenu
{
    public ViewMenu() => InitializeComponent();

    /// <summary>View > Inspector layout.</summary>
    internal MenuItem? LayoutMenu() => Items.OfType<MenuItem>().FirstOrDefault(m => m.Classes.Contains("InspectorLayoutMenu"));

    /// <summary>The layout rows of View > Inspector layout, in order.</summary>
    internal List<MenuItem> LayoutRows() =>
        [.. LayoutMenu()?.Items.OfType<MenuItem>().Where(m => m.Classes.Contains("InspectorLayoutRow")) ?? []];

    /// <summary>Gives the layout rows the current dock's layouts (Classic first), the chosen one ticked.</summary>
    internal void FillInspectorLayouts()
    {
        if (DataContext is not MainWindowViewModel vm) return;
        var layouts = vm.Inspector.SoundV2.Layouts;
        var rows = LayoutRows();
        for (var i = 0; i < rows.Count; i++)
        {
            var item = i < layouts.Options.Count ? layouts.Options[i] : null;
            rows[i].IsVisible = item != null;
            rows[i].Header = item?.Caption;
            rows[i].Command = item == null ? null : layouts.ChooseCommand;
            rows[i].CommandParameter = item;
            rows[i].IsChecked = item != null && item == layouts.Selected;
            if (item != null) AutomationProperties.SetName(rows[i], item.Caption);
        }
    }

    private void ViewMenu_SubmenuOpened(object? sender, RoutedEventArgs e)
    {
        if (ReferenceEquals(e.Source, this)) FillInspectorLayouts();
    }
}
