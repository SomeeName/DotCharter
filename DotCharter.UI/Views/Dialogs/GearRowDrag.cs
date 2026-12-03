using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DotCharter.Presentation.Contracts.Dialogs;

namespace DotCharter.UI.Views.Dialogs;

/// <summary>
///     Moves gear between the rows of the Tone designer's gear list: drag a filled slot's heading line onto another
///     slot, or Alt+Up / Alt+Down on the row. The slot under the pointer is marked as taking or refusing the gear;
///     Escape or a drop outside the list changes nothing. A press selects its row on the release, not on the press,
///     because opening the row moves every row below it from under the pointer.
/// </summary>
internal sealed class GearRowDrag
{
    /// <summary>The class of the part of a row that can be grabbed; the picker and the knobs below it are not.</summary>
    private const string HandleClass = "GearRowHead";

    private const double Threshold = 6;
    private const double EdgeZone = 24;
    private const double ScrollStep = 14;

    private readonly ListBox _list;
    private readonly Func<IToneEditor?> _editor;
    private readonly DispatcherTimer _scroll = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(30) };
    private ListBoxItem? _from;
    private ListBoxItem? _over;
    private IPointer? _pointer;
    private Point _start;
    private Point _at;
    private bool _dragging;

    public GearRowDrag(ListBox list, Func<IToneEditor?> editor)
    {
        _list = list;
        _editor = editor;
        _scroll.Tick += (_, _) => ScrollAtEdge();
        list.AddHandler(InputElement.PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel);
        list.AddHandler(InputElement.PointerMovedEvent, OnMoved, RoutingStrategies.Tunnel);
        list.AddHandler(InputElement.PointerReleasedEvent, OnReleased, RoutingStrategies.Tunnel);
        list.PointerCaptureLost += (_, _) => End();
        list.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        list.DetachedFromVisualTree += (_, _) => End();
    }

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Pointer.Type == PointerType.Touch || !e.GetCurrentPoint(_list).Properties.IsLeftButtonPressed) return;
        if (e.Source is not Visual source || !source.GetSelfAndVisualAncestors().OfType<Control>().Any(c => c.Classes.Contains(HandleClass))) return;
        if (source.FindAncestorOfType<ListBoxItem>(true) is not { } row) return;
        e.Pointer.Capture(_list);
        _from = row;
        _start = _at = e.GetPosition(_list);
        _pointer = e.Pointer;
        // Escape must reach this list while the button is down.
        if (!_list.IsKeyboardFocusWithin) row.Focus(NavigationMethod.Pointer);
        e.Handled = true;
    }

    private void OnMoved(object? sender, PointerEventArgs e)
    {
        if (_from is not { DataContext: IToneGearSlot slot } from) return;
        _at = e.GetPosition(_list);
        if (!_dragging)
        {
            if (!slot.HasGear || Math.Abs(_at.X - _start.X) + Math.Abs(_at.Y - _start.Y) < Threshold) return;
            _dragging = true;
            from.Classes.Add("GearDragged");
            _scroll.Start();
        }

        MarkTarget();
        e.Handled = true;
    }

    private void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_from is not { } from) return;
        var (dragged, target) = (_dragging, _over);
        End();
        e.Handled = true;
        if (!dragged)
        {
            _list.SelectedItem = from.DataContext;
            from.Focus(NavigationMethod.Pointer);
            return;
        }

        if (target?.DataContext is IToneGearSlot to && from.DataContext is IToneGearSlot slot) _editor()?.MoveGear(slot, to);
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (_from is not null && e.Key == Key.Escape)
        {
            End();
            e.Handled = true;
            return;
        }

        if (e.KeyModifiers != KeyModifiers.Alt || e.Key is not (Key.Up or Key.Down)) return;
        if ((e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(true)?.DataContext is not IToneGearSlot slot) return;
        e.Handled = true;
        if (_editor()?.MoveGearBy(slot, e.Key == Key.Down ? 1 : -1) != true) return;
        Dispatcher.UIThread.Post(() => _list.ContainerFromIndex(_list.SelectedIndex)?.Focus(NavigationMethod.Directional), DispatcherPriority.Loaded);
    }

    /// <summary>The row under the pointer, marked as taking or refusing the dragged gear.</summary>
    private void MarkTarget()
    {
        var row = new Rect(_list.Bounds.Size).Contains(_at)
            ? _list.GetRealizedContainers().OfType<ListBoxItem>().FirstOrDefault(r => r.TranslatePoint(default, _list) is { } top && new Rect(top, r.Bounds.Size).Contains(_at))
            : null;
        if (ReferenceEquals(row, _over)) return;
        ClearTarget();
        if (ReferenceEquals(row, _from) || _from?.DataContext is not IToneGearSlot from || row?.DataContext is not IToneGearSlot to) return;
        _over = row;
        var fits = _editor()?.CanMoveGear(from, to) == true;
        row.Classes.Add(fits ? "GearDropOk" : "GearDropNo");
        _list.Cursor = new Cursor(fits ? StandardCursorType.DragMove : StandardCursorType.No);
    }

    private void ClearTarget()
    {
        _over?.Classes.RemoveAll(["GearDropOk", "GearDropNo"]);
        _over = null;
        _list.Cursor = null;
    }

    /// <summary>Fourteen slots overflow the list: holding the gear at its edge scrolls on.</summary>
    private void ScrollAtEdge()
    {
        if (_list.Scroll is not { } scroll) return;
        var by = _at.Y < EdgeZone ? -ScrollStep : _at.Y > _list.Bounds.Height - EdgeZone ? ScrollStep : 0;
        if (by == 0) return;
        scroll.Offset = scroll.Offset.WithY(Math.Clamp(scroll.Offset.Y + by, 0, Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height)));
        MarkTarget();
    }

    private void End()
    {
        if (_from is not { } from) return;
        _from = null;
        _dragging = false;
        _scroll.Stop();
        ClearTarget();
        from.Classes.Remove("GearDragged");
        var pointer = _pointer;
        _pointer = null;
        pointer?.Capture(null);
    }
}
