using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using DotCharter.Presentation.Screens.Editor.InspectorV2;

namespace DotCharter.UI.Views.Editor.InspectorV3;

/// <summary>
///     The side dock's upright neck (layouts C and D). Typing a fret into a string's cell stages the whole shape with
///     that one fret changed; picking a finger stages that finger.
/// </summary>
public partial class InspectorV3NeckView : UserControl
{
    public static readonly StyledProperty<int> FretsProperty = AvaloniaProperty.Register<InspectorV3NeckView, int>(nameof(Frets), 7);
    public static readonly StyledProperty<bool> ShowsGhostProperty = AvaloniaProperty.Register<InspectorV3NeckView, bool>(nameof(ShowsGhost));
    public static readonly StyledProperty<double> BoxWidthProperty =
        AvaloniaProperty.Register<InspectorV3NeckView, double>(nameof(BoxWidth), double.PositiveInfinity);

    private bool _syncing;

    public InspectorV3NeckView()
    {
        InitializeComponent();
        var gutter = Gutter(CultureInfo.CurrentUICulture);
        foreach (var row in new[] { V3NeckPager, V3NeckNames, V3NeckFrets, V3NeckFingers, V3NeckGhosts })
            row.ColumnDefinitions[0].Width = new GridLength(gutter);
        V3NeckBoard.UprightGutter = gutter;
    }

    /// <summary>How many frets the board shows: 7 in layout C, 5 in D.</summary>
    public int Frets
    {
        get => GetValue(FretsProperty);
        set => SetValue(FretsProperty, value);
    }

    /// <summary>Layout D's ghost row.</summary>
    public bool ShowsGhost
    {
        get => GetValue(ShowsGhostProperty);
        set => SetValue(ShowsGhostProperty, value);
    }

    /// <summary>The widest the neck gets: 56 px a string plus the gutter, centred in a wider panel.</summary>
    public double BoxWidth
    {
        get => GetValue(BoxWidthProperty);
        set => SetValue(BoxWidthProperty, value);
    }

    /// <summary>The fret-number gutter: wide enough for "Finger" in the user's language.</summary>
    public static double Gutter(CultureInfo culture) => culture.TwoLetterISOLanguageName switch
    {
        "de" => 70,
        "ja" => 56,
        _ => 46
    };

    protected override Size MeasureOverride(Size availableSize)
    {
        if (DataContext is InspectorSoundViewModel vm) BoxWidth = vm.Board.StringCount * 56 + Gutter(CultureInfo.CurrentUICulture) + 6;
        return base.MeasureOverride(availableSize);
    }

    /// <summary>The shape code with string <paramref name="index" /> set to what was typed ("x" or "–" for not played).</summary>
    public static string CodeWith(IReadOnlyList<SoundShapeRow> rows, int index, string typed)
    {
        static string Fret(string text) => text.Trim() is "" or "x" or "X" or "×" or "-" or "–" ? "x" : text.Trim();
        return string.Join(" ", rows.Select(r => Fret(r.Index == index ? typed : r.FretText)));
    }

    private void Fret_KeyDown(object? sender, KeyEventArgs e)
    {
        if (sender is not TextBox { DataContext: SoundShapeRow row } box) return;
        if (e.Key == Key.Enter) Commit(box, row);
        else if (e.Key == Key.Escape) box.Text = row.FretText;
        else return;
        e.Handled = true;
    }

    private void Fret_LostFocus(object? sender, RoutedEventArgs e)
    {
        if (sender is TextBox { DataContext: SoundShapeRow row } box) Commit(box, row);
    }

    private void Commit(TextBox box, SoundShapeRow row)
    {
        if (DataContext is not InspectorSoundViewModel vm || box.Text == row.FretText) return;
        vm.Shape.TypeFretsCommand.Execute(CodeWith(vm.Shape.Rows, row.Index, box.Text ?? ""));
        box.Text = row.FretText;
    }

    private void Finger_Attached(object? sender, VisualTreeAttachmentEventArgs e) => Sync(sender as ComboBox);

    private void Finger_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncing || sender is not ComboBox { SelectedItem: SoundChoice choice } box) return;
        if (!choice.IsSelected && choice.ChooseCommand.CanExecute(choice.Value)) choice.ChooseCommand.Execute(choice.Value);
        Sync(box);
    }

    private void Sync(ComboBox? box)
    {
        if (box?.ItemsSource is not IEnumerable<SoundChoice> choices) return;
        _syncing = true;
        box.SelectedItem = choices.FirstOrDefault(c => c.IsSelected);
        _syncing = false;
    }
}
