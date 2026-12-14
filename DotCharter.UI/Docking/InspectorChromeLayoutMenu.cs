using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;
using Dock.Avalonia.Controls;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.ViewModels.Shell;
using DotCharter.UI.Views.Editor;

namespace DotCharter.UI.Docking;

/// <summary>
///     Puts the Inspector's layout choice (Classic and the v2 layouts) into the menu behind the
///     small arrow in the Inspector pane's title row, next to pin and close. The title row
///     belongs to Dock, so the rows are added each time that menu opens, and only while the
///     pane under it is the Inspector. The tab header stays free for the tabs' captions.
/// </summary>
internal static class InspectorChromeLayoutMenu
{
    /// <summary>The name of the title row's menu button in Dock's template.</summary>
    internal const string MenuButtonName = "PART_MenuButton";

    private static readonly object Marker = new();
    private static bool _installed;

    /// <summary>
    ///     Wires the Inspector's title row: the layout rows in its menu, and one pin. At the side the
    ///     Inspector has its own pin (SideInspectorPinButton), so Dock's auto-hide pin is taken out of
    ///     its title row there; the remaining pin is the one that docks it properly.
    /// </summary>
    public static void Wire(DockLayoutController dock, SideInspectorViewModel side)
    {
        Install();
        dock.SetPaneCanPin("Inspector", !side.IsAtSide);
        side.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SideInspectorViewModel.IsAtSide)) dock.SetPaneCanPin("Inspector", !side.IsAtSide);
        };
    }

    /// <summary>Hooks every Dock title row, docked or floating. Safe to call more than once.</summary>
    public static void Install()
    {
        if (_installed) return;
        _installed = true;
        TemplatedControl.TemplateAppliedEvent.AddClassHandler<ToolChromeControl>((chrome, e) => Hook(chrome, e.NameScope));
    }

    private static void Hook(ToolChromeControl chrome, INameScope scope)
    {
        if (scope.Find<Button>(MenuButtonName) is not { Flyout: MenuFlyout menu }) return;
        menu.Opening += (_, _) => Fill(chrome, menu);
    }

    /// <summary>Adds the layout rows to <paramref name="menu" /> when <paramref name="chrome" /> holds the Inspector.</summary>
    internal static void Fill(ToolChromeControl chrome, MenuFlyout menu)
    {
        foreach (var old in menu.Items.OfType<Control>().Where(c => c.Tag == Marker).ToList()) menu.Items.Remove(old);
        if (menu.ItemsSource != null) return;
        var inspector = chrome.GetVisualDescendants().OfType<InspectorView>().FirstOrDefault();
        if (inspector?.DataContext is not InspectorViewModel vm) return;

        // The header combo's own (localized) name: "Layout".
        var caption = AutomationProperties.GetName(inspector.FindControl<ComboBox>("InspectorLayoutPicker")!);
        var layouts = new MenuItem { Header = caption, Tag = Marker, Name = "InspectorChromeLayoutMenu" };
        AutomationProperties.SetName(layouts, caption);
        InspectorView.FillLayoutMenu(layouts, vm.SoundV2.Layouts);
        menu.Items.Add(new Separator { Tag = Marker });
        menu.Items.Add(layouts);
    }
}
