using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using DotCharter.Presentation.Contracts.Dialogs;

namespace DotCharter.UI.Controls;

/// <summary>The "nothing matches" row of the gear picker: shown only while no real choice matches the search.</summary>
internal sealed record GearNoMatchChoice() : IToneChoice
{
    public string DisplayName => LocalizationService.Instance["GearPicker_NoMatch"];
}

/// <summary>The closed gear picker: the chosen name and a chevron in a bordered field, drawn from the app's ComboBox brushes.</summary>
internal sealed class GearPickerField : Border
{
    private readonly TextBlock _name = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly List<IDisposable> _state = [];

    public GearPickerField()
    {
        MinHeight = 32;
        BorderThickness = new Thickness(1);
        Padding = new Thickness(10, 0);
        Bind(CornerRadiusProperty, this.GetResourceObservable("ControlCornerRadius"));
        _name.Bind(TextBlock.FontSizeProperty, _name.GetResourceObservable("ControlContentThemeFontSize"));
        _name.Bind(TextBlock.ForegroundProperty, _name.GetResourceObservable("ComboBoxForeground"));
        var chevron = new PathIcon { Width = 12, Height = 12, Margin = new Thickness(8, 0, 0, 0) };
        chevron.Bind(PathIcon.DataProperty, chevron.GetResourceObservable("IconChevronDown"));
        chevron.Bind(PathIcon.ForegroundProperty, chevron.GetResourceObservable("FireTextMuted"));
        var line = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        Grid.SetColumn(chevron, 1);
        line.Children.Add(_name);
        line.Children.Add(chevron);
        Child = line;
        Show(false, false);
    }

    public string? Text { get => _name.Text; set => _name.Text = value; }

    public void Show(bool pointerOver, bool focused)
    {
        foreach (var binding in _state) binding.Dispose();
        _state.Clear();
        var border = focused ? "FireAccentBorder" : pointerOver ? "ComboBoxBorderBrushPointerOver" : "ComboBoxBorderBrush";
        _state.Add(Bind(BackgroundProperty, this.GetResourceObservable(pointerOver ? "ComboBoxBackgroundPointerOver" : "ComboBoxBackground")));
        _state.Add(Bind(BorderBrushProperty, this.GetResourceObservable(border)));
    }
}

/// <summary>
///     The look of the Tone designer's open lists in the Fire design system: <see cref="DeferredChoiceBox" />'s card with the
///     search box on top and its rows, and the popup of <see cref="DeferredAutoCompleteBox" />.
/// </summary>
internal static class GearPickerParts
{
    private const double MaxListHeight = 340;

    public static Border Card(TextBox search, ListBox list, Control field)
    {
        list.Classes.Add("GearPicker");
        list.MaxHeight = MaxListHeight - 40;
        list.Background = Brushes.Transparent;
        list.BorderThickness = default;
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        search.Margin = new Thickness(0, 0, 0, 4);
        DockPanel.SetDock(search, Avalonia.Controls.Dock.Top);
        var body = new DockPanel();
        body.Children.Add(search);
        body.Children.Add(list);
        var card = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(6),
            Child = body
        };
        card.Bind(Border.BackgroundProperty, card.GetResourceObservable("FireSurfaceMenu"));
        card.Bind(Border.BorderBrushProperty, card.GetResourceObservable("FireBorderStrong"));
        card.Bind(Border.BoxShadowProperty, card.GetResourceObservable("FireShadowScreen"));
        Match(card, field);
        field.SizeChanged += (_, _) => Match(card, field);
        return card;
    }

    /// <summary>Gives the box's popup the Fire card chrome and pins it under <paramref name="field" />, its width.</summary>
    public static void StylePopup(AutoCompleteBox box, Control field)
    {
        box.Classes.Add("GearPicker");
        box.HorizontalAlignment = HorizontalAlignment.Stretch;
        box.MaxDropDownHeight = MaxListHeight;
        if (box.GetTemplateDescendants().OfType<Popup>().FirstOrDefault() is not { } popup) return;

        popup.PlacementTarget = field;
        popup.Placement = PlacementMode.BottomEdgeAlignedLeft;
        popup.HorizontalOffset = 0;
        popup.VerticalOffset = 4;
        if (popup.Child is not Border card) return;

        card.Bind(Border.BackgroundProperty, card.GetResourceObservable("FireSurfaceMenu"));
        card.Bind(Border.BorderBrushProperty, card.GetResourceObservable("FireBorderStrong"));
        card.Bind(Border.BoxShadowProperty, card.GetResourceObservable("FireShadowScreen"));
        card.BorderThickness = new Thickness(1);
        card.CornerRadius = new CornerRadius(8);
        card.Padding = new Thickness(4);
        card.MinWidth = 0;
        Match(card, field);
        field.SizeChanged += (_, _) => Match(card, field);
    }

    /// <summary>The card is exactly as wide as the field it drops from.</summary>
    public static void Match(Border card, Control field)
    {
        if (field.Bounds.Width > 0) card.Width = field.Bounds.Width;
    }

    /// <summary>One row: an optional group heading over the <c>GearPickerRow</c> border, which alone wears the highlight and
    /// holds the current-value mark and the name with the typed text highlighted.</summary>
    public static Control Row(IToneChoice choice, string? search, bool isCurrent, string? heading)
    {
        if (choice is GearNoMatchChoice)
        {
            var empty = new TextBlock { Text = choice.DisplayName, FontStyle = FontStyle.Italic, Margin = new Thickness(14, 9), IsHitTestVisible = false };
            empty.Bind(TextBlock.ForegroundProperty, empty.GetResourceObservable("FireTextMuted"));
            return empty;
        }

        var name = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        AddHighlighted(name, choice.DisplayName, search);
        if (isCurrent) name.FontWeight = FontWeight.SemiBold;

        var mark = new Ellipse { Width = 6, Height = 6, VerticalAlignment = VerticalAlignment.Center, IsVisible = isCurrent, Name = "CurrentMark" };
        mark.Bind(Shape.FillProperty, mark.GetResourceObservable("FireAccent"));
        var line = new Grid { ColumnDefinitions = new ColumnDefinitions("14,*") };
        line.Children.Add(mark);
        Grid.SetColumn(name, 1);
        line.Children.Add(name);

        var row = new Border { Child = line };
        row.Classes.Add("GearPickerRow");
        if (string.IsNullOrEmpty(heading)) return row;

        var header = new TextBlock { Text = heading.ToUpperInvariant(), FontSize = 10, FontWeight = FontWeight.SemiBold, Margin = new Thickness(14, 11, 8, 2), Name = "GroupHeading" };
        header.Bind(TextBlock.ForegroundProperty, header.GetResourceObservable("FireTextMuted"));
        var stack = new StackPanel();
        stack.Children.Add(header);
        stack.Children.Add(row);
        return stack;
    }

    /// <summary>The characters of <paramref name="text" /> that match <paramref name="search" /> in the accent colour.</summary>
    private static void AddHighlighted(TextBlock target, string text, string? search)
    {
        var needle = search?.Trim();
        var at = string.IsNullOrEmpty(needle) ? -1 : text.IndexOf(needle, StringComparison.OrdinalIgnoreCase);
        if (at < 0)
        {
            target.Text = text;
            return;
        }

        target.Inlines ??= [];
        if (at > 0) target.Inlines.Add(new Run(text[..at]));
        var hit = new Run(text.Substring(at, needle!.Length)) { FontWeight = FontWeight.Bold };
        hit.Bind(TextElement.ForegroundProperty, target.GetResourceObservable("FireAccent"));
        target.Inlines.Add(hit);
        if (at + needle.Length < text.Length) target.Inlines.Add(new Run(text[(at + needle.Length)..]));
    }
}
