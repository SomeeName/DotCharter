using System.Collections;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using DotCharter.Presentation.Contracts.Dialogs;

namespace DotCharter.UI.Controls;

/// <summary>One row of the open list: the choice, its group heading when it starts a group, and the text to highlight.</summary>
internal sealed record ChoiceRow(IToneChoice Choice, string? Heading, string Search, bool IsCurrent);

/// <summary>
///     A drop-down with a search box, for one <see cref="IToneChoice" /> out of a long list.
///     <para>
///         Closed it shows the chosen name and a chevron, and takes no text. A click, Enter, Space, Down or typing
///         opens it: an EMPTY, focused search box over the whole list. Typing filters by a case-insensitive
///         substring of the name or the <see cref="ISearchableChoice.SearchKey" />; Up/Down move, Enter or a click
///         on a row picks it. Escape, clicking away and hiding the field keep the old choice and close the list.
///     </para>
///     <para>
///         The card is built on the first open, so an open of the Tone designer, which rebuilds every gear row,
///         builds none. Only a pick writes <see cref="SelectedItem" />: the list's own selection is just the highlight.
///     </para>
/// </summary>
public sealed class DeferredChoiceBox : Decorator
{
    /// <summary>The choices on offer.</summary>
    public static readonly StyledProperty<IEnumerable?> ItemsSourceProperty =
        AvaloniaProperty.Register<DeferredChoiceBox, IEnumerable?>(nameof(ItemsSource));

    /// <summary>The picked choice, two-way by default like a <see cref="ComboBox" />'s.</summary>
    public static readonly StyledProperty<IToneChoice?> SelectedItemProperty =
        AvaloniaProperty.Register<DeferredChoiceBox, IToneChoice?>(nameof(SelectedItem), defaultBindingMode: BindingMode.TwoWay);

    /// <summary>The hint in the empty search box, and its accessible name.</summary>
    public static readonly StyledProperty<string?> PlaceholderTextProperty =
        TextBox.PlaceholderTextProperty.AddOwner<DeferredChoiceBox>();

    private readonly Panel _root = new();
    private readonly GearPickerField _field = new();
    private Popup? _popup;
    private TextBox? _search;
    private ListBox? _list;
    private bool _pressed;

    static DeferredChoiceBox() => FocusableProperty.OverrideDefaultValue<DeferredChoiceBox>(true);

    public DeferredChoiceBox()
    {
        _root.Children.Add(_field);
        Child = _root;
    }

    public IEnumerable? ItemsSource
    {
        get => GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    public IToneChoice? SelectedItem
    {
        get => GetValue(SelectedItemProperty);
        set => SetValue(SelectedItemProperty, value);
    }

    public string? PlaceholderText
    {
        get => GetValue(PlaceholderTextProperty);
        set => SetValue(PlaceholderTextProperty, value);
    }

    public bool IsOpen => _popup?.IsOpen == true;

    /// <summary>The card with the search box and the list; null until the first open.</summary>
    internal Popup? Popup => _popup;

    internal TextBox? SearchBox => _search;

    internal ListBox? List => _list;

    /// <summary>Whether <paramref name="choice" /> belongs in the list for <paramref name="search" />: a
    /// case-insensitive substring of its name or key; everything while nothing is typed.</summary>
    internal static bool Matches(IToneChoice choice, string? search)
    {
        var needle = search?.Trim();
        return string.IsNullOrEmpty(needle)
               || choice.DisplayName.Contains(needle, StringComparison.OrdinalIgnoreCase)
               || (choice is ISearchableChoice { SearchKey: var key } && key.Contains(needle, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Opens the list whole, or filtered by text typed on the closed field, with the caret in the search box.</summary>
    public void Open(string typed = "")
    {
        if (IsOpen || !IsEffectivelyEnabled) return;
        var popup = _popup ??= Build();
        _search!.Text = typed;
        _search.CaretIndex = typed.Length;
        Refresh();
        popup.IsOpen = true;
    }

    /// <summary>Closes the list and picks nothing.</summary>
    public void Close()
    {
        if (_popup is { } popup) popup.IsOpen = false;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SelectedItemProperty) _field.Text = SelectedItem?.DisplayName;
        if (change.Property == IsPointerOverProperty || change.Property == IsFocusedProperty) _field.Show(IsPointerOver, IsFocused);
        if (change.Property == ItemsSourceProperty && IsOpen) Refresh();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Close();
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!IsOverField(e) || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _pressed = true;
        Focus(NavigationMethod.Pointer);
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_pressed) return;
        _pressed = false;
        if (!IsOverField(e)) return;
        Open();
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || IsOpen || e.KeyModifiers != KeyModifiers.None) return;
        if (e.Key is not (Key.Enter or Key.Space or Key.Down or Key.F4)) return;
        Open();
        e.Handled = true;
    }

    protected override void OnTextInput(TextInputEventArgs e)
    {
        base.OnTextInput(e);
        if (e.Handled || IsOpen || string.IsNullOrWhiteSpace(e.Text)) return;
        Open(e.Text);
        e.Handled = true;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    /// <summary>Over the closed field itself; the open card's events come through here too.</summary>
    private bool IsOverField(PointerEventArgs e) =>
        e.Source is Visual source && (source == _field || _field.IsVisualAncestorOf(source))
                                  && new Rect(_field.Bounds.Size).Contains(e.GetPosition(_field));

    private IEnumerable<IToneChoice> Items() => ItemsSource?.OfType<IToneChoice>() ?? [];

    private Popup Build()
    {
        _search = new TextBox { Name = "GearSearch", PlaceholderText = PlaceholderText };
        AutomationProperties.SetName(_search, PlaceholderText);
        _search.TextChanged += (_, _) => Refresh();
        _list = new ListBox
        {
            Focusable = false,
            ItemTemplate = new FuncDataTemplate<ChoiceRow>((row, _) =>
                row is null ? new TextBlock() : GearPickerParts.Row(row.Choice, row.Search, row.IsCurrent, row.Heading))
        };
        AutomationProperties.SetName(_list, AutomationProperties.GetName(this));
        _list.ContainerPrepared += (_, e) =>
            AutomationProperties.SetName(e.Container, (_list.Items[e.Index] as ChoiceRow)?.Choice.DisplayName);
        _list.AddHandler(TappedEvent, OnRowTapped);
        var card = GearPickerParts.Card(_search, _list, this);
        // Tunnel: these keys belong to the open list and must reach neither the search box nor the dialog around it.
        card.AddHandler(KeyDownEvent, OnListKeyDown, RoutingStrategies.Tunnel);
        var popup = new Popup
        {
            PlacementTarget = this,
            Placement = PlacementMode.BottomEdgeAlignedLeft,
            VerticalOffset = 4,
            IsLightDismissEnabled = true,
            Child = card
        };
        popup.Opened += (_, _) =>
        {
            _search.Focus();
            if (_list.SelectedItem is { } row) _list.ScrollIntoView(row);
            LayoutUpdated += CloseWhenHidden;
        };
        popup.Closed += (_, _) => LayoutUpdated -= CloseWhenHidden;
        _root.Children.Add(popup);
        return popup;
    }

    /// <summary>A popup stays up when the row it belongs to folds away, so the field looks after every layout while it is open.</summary>
    private void CloseWhenHidden(object? sender, EventArgs e)
    {
        if (!IsEffectivelyVisible) Close();
    }

    /// <summary>The choices that match, in group order, each group headed once; the picked one, else the first, is highlighted.</summary>
    private void Refresh()
    {
        if (_list is null) return;
        var search = _search?.Text?.Trim() ?? "";
        var rows = new List<ChoiceRow>();
        foreach (var group in Items().Where(c => Matches(c, search)).GroupBy(c => (c as IGroupedChoice)?.GroupName ?? ""))
        {
            var heading = group.Key.Length > 0 ? group.Key : null;
            foreach (var choice in group)
            {
                rows.Add(new ChoiceRow(choice, heading, search, Equals(choice, SelectedItem)));
                heading = null;
            }
        }

        var found = rows.Count > 0;
        if (!found) rows.Add(new ChoiceRow(new GearNoMatchChoice(), null, "", false));
        _list.ItemsSource = rows;
        _list.SelectedItem = found ? rows.FirstOrDefault(r => r.IsCurrent) ?? rows[0] : null;
    }

    private void OnRowTapped(object? sender, TappedEventArgs e)
    {
        if ((e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(true)?.DataContext is not ChoiceRow row) return;
        e.Handled = true;
        Pick(row);
    }

    private void OnListKeyDown(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape or Key.Tab:
                Close();
                Focus();
                break;
            case Key.Enter:
                if (_list?.SelectedItem is ChoiceRow row) Pick(row);
                break;
            case Key.Down:
                Step(1);
                break;
            case Key.Up:
                Step(-1);
                break;
            case Key.PageDown:
                Step(8);
                break;
            case Key.PageUp:
                Step(-8);
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    private void Step(int by)
    {
        if (_list is not { SelectedIndex: >= 0 } list) return;
        list.SelectedIndex = Math.Clamp(list.SelectedIndex + by, 0, list.ItemCount - 1);
        list.ScrollIntoView(list.SelectedIndex);
    }

    private void Pick(ChoiceRow row)
    {
        if (row.Choice is GearNoMatchChoice) return;
        Close();
        Focus();
        if (!Equals(SelectedItem, row.Choice)) SetCurrentValue(SelectedItemProperty, row.Choice);
    }

    /// <summary>A combo box with a value: what a screen reader reads, opens and sets by name.</summary>
    private sealed class Peer(DeferredChoiceBox owner) : ControlAutomationPeer(owner), IExpandCollapseProvider, IValueProvider
    {
        public ExpandCollapseState ExpandCollapseState => Field.IsOpen ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed;

        public bool ShowsMenu => true;

        public bool IsReadOnly => !Field.IsEffectivelyEnabled;

        public string? Value => Field.SelectedItem?.DisplayName;

        private DeferredChoiceBox Field => (DeferredChoiceBox)Owner;

        public void Expand() => Field.Open();

        public void Collapse() => Field.Close();

        public void SetValue(string? value)
        {
            var match = Field.Items().FirstOrDefault(c => string.Equals(c.DisplayName, value, StringComparison.OrdinalIgnoreCase));
            if (match is not null) Field.SetCurrentValue(SelectedItemProperty, match);
        }

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ComboBox;

        protected override string GetClassNameCore() => nameof(ComboBox);
    }
}
