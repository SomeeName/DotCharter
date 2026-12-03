using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;

namespace DotCharter.UI.Views.Settings;

/// <summary>
///     Moves the <c>First</c> class (no rule above it, the short top gap) to the first VISIBLE settings group of a
///     panel. A tab split over several pages hides the groups another page shows, so on Settings ▸ Library or
///     Settings ▸ Colours the group at the top is not the one the markup marked first, and it opened with a stray
///     rule and an extra gap. A view stacked under another one on its page (<see cref="IsStackedBelowProperty" />,
///     set by <c>ScreenTabHost</c>) keeps the rule over its first group, so the two views stay apart.
/// </summary>
public static class SettingsFirstGroup
{
    public const string GroupClass = "SettingsGroup";
    public const string FirstClass = "First";

    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<Panel, bool>("IsEnabled", typeof(SettingsFirstGroup));

    /// <summary>Inherited: true on a view drawn below another one on the same page.</summary>
    public static readonly AttachedProperty<bool> IsStackedBelowProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("IsStackedBelow", typeof(SettingsFirstGroup), inherits: true);

    static SettingsFirstGroup()
    {
        IsEnabledProperty.Changed.AddClassHandler<Panel>(OnEnabledChanged);
        IsStackedBelowProperty.Changed.AddClassHandler<Panel>((panel, _) =>
        {
            if (GetIsEnabled(panel)) Update(panel);
        });
    }

    public static bool GetIsEnabled(Panel panel) => panel.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(Panel panel, bool value) => panel.SetValue(IsEnabledProperty, value);

    public static bool GetIsStackedBelow(Control control) => control.GetValue(IsStackedBelowProperty);

    public static void SetIsStackedBelow(Control control, bool value) => control.SetValue(IsStackedBelowProperty, value);

    private static void OnEnabledChanged(Panel panel, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.NewValue is not true) return;
        HookChildren(panel, panel);
        Update(panel);
    }

    /// <summary>Watches every child's visibility, and the children of a plain panel among them (an Advanced body).</summary>
    private static void HookChildren(Panel root, Panel panel)
    {
        foreach (var child in panel.Children) Hook(root, child);
        panel.Children.CollectionChanged += (_, args) =>
        {
            if (args.Action == NotifyCollectionChangedAction.Add && args.NewItems is { } added)
                foreach (var child in added.OfType<Control>()) Hook(root, child);
            Update(root);
        };
    }

    private static void Hook(Panel root, Control child)
    {
        child.PropertyChanged += (_, args) =>
        {
            if (args.Property == Visual.IsVisibleProperty) Update(root);
        };
        if (child is Panel inner && !inner.Classes.Contains(GroupClass)) HookChildren(root, inner);
    }

    /// <summary>The groups under <paramref name="panel" /> in reading order, each with whether it shows; a group inside a
    /// hidden plain panel (a closed Advanced body) does not.</summary>
    private static IEnumerable<(Control Group, bool Shown)> Groups(Panel panel, bool shown)
    {
        foreach (var child in panel.Children)
        {
            if (child.Classes.Contains(GroupClass)) yield return (child, shown && child.IsVisible);
            else if (child is Panel inner)
                foreach (var nested in Groups(inner, shown && child.IsVisible)) yield return nested;
        }
    }

    /// <summary>Gives <c>First</c> to the first visible group and takes it from every other one; a stacked-below view has none.</summary>
    public static void Update(Panel panel)
    {
        var groups = Groups(panel, true).ToList();
        var first = GetIsStackedBelow(panel) ? null : groups.FirstOrDefault(g => g.Shown).Group;
        foreach (var (group, _) in groups) group.Classes.Set(FirstClass, ReferenceEquals(group, first));
    }
}
