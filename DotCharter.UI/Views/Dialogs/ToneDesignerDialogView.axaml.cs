using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.UI.Controls;

namespace DotCharter.UI.Views.Dialogs;

public partial class ToneDesignerDialogView : UserControl
{
    private INotifyPropertyChanged? _observed;
    private IToneDesignerScreen? _screen;

    public ToneDesignerDialogView()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnUndoRedoKey);
        _ = new GearRowDrag(GearSlotList, () => (DataContext as IToneDesignerScreen)?.Editor);
        // A released pointer ends a drag or a pick (one undo step per gesture); leaving a field records a typed key.
        AddHandler(PointerReleasedEvent, (_, _) => (DataContext as IToneDesignerScreen)?.EndEditGesture(), RoutingStrategies.Tunnel | RoutingStrategies.Bubble, true);
        AddHandler(LostFocusEvent, (_, _) => (DataContext as IToneDesignerScreen)?.EndEditGesture(true), RoutingStrategies.Bubble, true);
        AddHandler(ToggleButton.IsCheckedChangedEvent, OnToneMarkChanged, RoutingStrategies.Bubble, true);
    }

    /// <summary>
    ///     A refused tick or star (an untick the chart still needs) must not stay drawn as clicked. The mark says its value
    ///     again, but the binding drops that while the box is still writing, and later sees no change from what it last
    ///     published. So once the click is done, the box is put back to what the mark holds.
    /// </summary>
    private static void OnToneMarkChanged(object? sender, RoutedEventArgs e)
    {
        if (e.Source is not ToggleButton { DataContext: IToneArrangementMark mark } box || box.Name is not ("ToneTick" or "ToneStar")) return;
        Dispatcher.UIThread.Post(() =>
        {
            var held = box.Name == "ToneTick" ? mark.IsTicked : mark.IsDefault;
            if (box.IsChecked != held) box.SetCurrentValue(ToggleButton.IsCheckedProperty, held);
        });
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        _observed?.PropertyChanged -= OnScreenChanged;
        _observed = DataContext as INotifyPropertyChanged;
        _observed?.PropertyChanged += OnScreenChanged;
        _screen?.ImportedTonesListed -= OnImportedTonesListed;
        _screen = DataContext as IToneDesignerScreen;
        _screen?.ImportedTonesListed += OnImportedTonesListed;
    }

    /// <summary>The imported list sits low in the right-hand column: after an import, scroll it into view (after the layout that shows it).</summary>
    private void OnImportedTonesListed(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(() => ImportedTonesCard.BringIntoView(), DispatcherPriority.Loaded);

    /// <summary>An undo, a redo or another tone reloads the gear rows: a gear list left open would belong to the old ones.</summary>
    private void OnScreenChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(IToneDesignerScreen.ProjectTones) or nameof(IToneDesignerScreen.SelectedTone))) return;
        GearSlotList.GetVisualDescendants().OfType<DeferredChoiceBox>().FirstOrDefault(p => p.IsOpen)?.Close();
    }

    /// <summary>
    ///     The main window's undo chord is blocked behind an open dialog, so the designer runs the
    ///     same history itself. A focused TextBox undoes its own text first and marks the key handled
    ///     so this only sees keys nothing else wanted. That includes the gear picker's search box: while the picker
    ///     is open, Ctrl+Z and Ctrl+Y edit the typed search and never the tone.
    /// </summary>
    private void OnUndoRedoKey(object? sender, KeyEventArgs e)
    {
        if (DataContext is not IToneDesignerScreen screen || e.KeyModifiers.HasFlag(KeyModifiers.Alt)) return;
        // Delete on the project tone list removes the definition; in a TextBox / NumericUpDown it edits text
        // (those handle it first and mark it handled; the source check keeps every other control out of it).
        if (e.Key == Key.Delete && e.KeyModifiers == KeyModifiers.None && e.Source is Visual source
            && this.FindControl<ListBox>("ProjectToneList") is { } list && (source == list || list.IsVisualAncestorOf(source))
            && screen.DeleteToneCommand.CanExecute(null))
        {
            screen.DeleteToneCommand.Execute(null);
            e.Handled = true;
            RefocusList(list);
            return;
        }

        if (!e.KeyModifiers.HasFlag(KeyModifiers.Control)) return;
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        var command = e.Key switch
        {
            Key.Z when !shift => screen.UndoCommand,
            Key.Z or Key.Y => screen.RedoCommand,
            _ => null
        };
        if (command is null || !command.CanExecute(null)) return;
        var inList = this.FindControl<ListBox>("ProjectToneList") is { } rows && e.Source is Visual from
                     && (from == rows || rows.IsVisualAncestorOf(from));
        command.Execute(null);
        e.Handled = true;
        if (inList) RefocusList(this.FindControl<ListBox>("ProjectToneList")!);
    }

    /// <summary>The focused row left the tree (a delete, or an undo that rebuilt the list); without focus the next key would never reach this view.</summary>
    private static void RefocusList(ListBox list) =>
        Dispatcher.UIThread.Post(() => list.ContainerFromIndex(Math.Max(list.SelectedIndex, 0))?.Focus(), DispatcherPriority.Loaded);
}
