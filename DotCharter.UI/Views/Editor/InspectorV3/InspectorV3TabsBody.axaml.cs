using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Interactivity;
using DotCharter.Tone.UI.Localization;
using DotCharter.UI.Controls.InspectorV3;
using DotCharter.Presentation.Screens.Editor.InspectorV2;

namespace DotCharter.UI.Views.Editor.InspectorV3;

/// <summary>
///     Layout B's body. Bottom dock: from <see cref="SplitWidth" /> the lead stands left (60 % of the width, at least
///     540 px and leaving the pane 300) and the tabs right; narrower, the lead is the first tab, and the strip shows from
///     <see cref="StripWidth" />. Side dock: lead, strip and pane stack, and the Findings tab gives way to the strip.
///     The lead is a chord's Shape or a note's Position &amp; fingering (whose tabs are Technique and Bends only); with
///     nothing selected or several sounds there is no lead and every section is a tab.
/// </summary>
public partial class InspectorV3TabsBody : UserControl
{
    public const double SplitWidth = 840;
    public const double StripWidth = 560;

    public static readonly StyledProperty<bool> IsSideProperty = AvaloniaProperty.Register<InspectorV3TabsBody, bool>(nameof(IsSide));

    private readonly InspectorV3ShapeView _chordShape = new() { IsCompact = true };

    /// <summary>The lead's body: a chord's Shape table, or a note's Position section.</summary>
    private readonly Panel _shape = new();
    private InspectorSoundViewModel? _vm;
    private string _tab = "";

    public InspectorV3TabsBody()
    {
        InitializeComponent();
        var note = new InspectorV3NoteView();
        _chordShape.Bind(IsVisibleProperty, new Avalonia.Data.Binding(nameof(DotCharter.Presentation.Screens.Editor.InspectorV2.InspectorSoundViewModel.IsChord)));
        note.Bind(IsVisibleProperty, new Avalonia.Data.Binding(nameof(DotCharter.Presentation.Screens.Editor.InspectorV2.InspectorSoundViewModel.IsNote)));
        _shape.Children.Add(_chordShape);
        _shape.Children.Add(note);
        V3TabsLeadHost.Content = _shape;
    }

    public bool IsSide
    {
        get => GetValue(IsSideProperty);
        set => SetValue(IsSideProperty, value);
    }

    /// <summary>The tab on show: "shape", "technique", "findings" or "bends".</summary>
    public string ActiveTab => _tab;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsSideProperty) Place(Bounds.Width);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        Follow(DataContext as InspectorSoundViewModel);
        Place(Bounds.Width);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Follow(null);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (_vm is null && DataContext is InspectorSoundViewModel vm) Follow(vm);
    }

    private void Follow(InspectorSoundViewModel? vm)
    {
        if (_vm is not null)
        {
            _vm.Shape.PropertyChanged -= OnShapeChanged;
            _vm.PropertyChanged -= OnSoundChanged;
        }
        _vm = vm;
        if (_vm is null) return;
        _vm.Shape.PropertyChanged += OnShapeChanged;
        _vm.PropertyChanged += OnSoundChanged;
    }

    private void OnSoundChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(InspectorSoundViewModel.Kind)) Place(Bounds.Width);
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (e.NewSize.Width != e.PreviousSize.Width) Place(e.NewSize.Width);
    }

    private void OnShapeChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(InspectorSoundShape.HasFindingRows)) Place(Bounds.Width);
    }

    private void Place(double width)
    {
        if (width <= 0) return;
        var hasLead = _vm is null or { HasSound: true };
        var isNote = _vm is { IsNote: true };
        var wide = hasLead && !IsSide && width >= SplitWidth;
        var asTab = hasLead && !IsSide && !wide;
        var host = asTab ? V3TabShapeHost : IsSide ? V3TabsSideHost : V3TabsLeadHost;
        if (host.Content != _shape)
        {
            foreach (var other in (ContentControl[])[V3TabShapeHost, V3TabsSideHost, V3TabsLeadHost]) other.Content = null;
            host.Content = _shape;
        }
        V3TabsLead.IsVisible = wide;
        V3TabsLeadSection.IsVisible = IsSide && hasLead;
        V3TabShape.IsVisible = asTab;
        V3TabsStripHost.IsVisible = hasLead && (IsSide || wide || width >= StripWidth);
        V3TabTechnique.IsVisible = V3TabBends.IsVisible = hasLead;
        V3TabFindings.IsVisible = hasLead && !isNote && !(IsSide && _vm?.Shape.HasFindingRows == true);
        V3TabNextUp.IsVisible = V3TabReadiness.IsVisible = V3TabLibrary.IsVisible = _vm is { IsNothing: true };
        V3TabMove.IsVisible = V3TabSetAll.IsVisible = V3TabSelection.IsVisible = _vm is { IsMulti: true };
        V3TabTechniqueBody.ShowsMatrix = !isNote;
        if (isNote != _leadIsNote) NameLead(isNote);
        V3TabsRoot.RowDefinitions[2].Height = IsSide ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
        _chordShape.IsCompact = !IsSide;
        V3TabsPane.Margin = new Thickness(0, IsSide ? 8 : 0, 0, 0);
        Put(V3TabsLead, 2, 0, 1);
        Put(V3TabsStripHost, IsSide ? 1 : 3, 0, 2);
        Put(V3TabsPane, 2, wide ? 1 : 0, wide ? 1 : 2);
        V3TabsLead.Width = wide ? Math.Clamp(Math.Round(width * 0.6), 540, Math.Max(540, width - 300)) : double.NaN;
        Show(_tab);
    }

    private static void Put(Control control, int row, int column, int span)
    {
        Grid.SetRow(control, row);
        Grid.SetColumn(control, column);
        Grid.SetColumnSpan(control, span);
    }

    private bool? _leadIsNote;
    private InspectorV3ImportButton? _import;

    /// <summary>A note's lead is "Position &amp; fingering" (its tab "Position"), a chord's "Shape".</summary>
    private void NameLead(bool isNote)
    {
        _leadIsNote = isNote;
        V3TabsLeadSection.Bind(InspectorV3Section.TitleProperty, Loc(isNote ? "InspectorV2_Section_PositionFingering" : "InspectorV2_Section_Shape"));
        V3TabsLeadSection.Bind(InspectorV3Section.SummaryProperty, new Binding(isNote ? "Note.Summary" : "Shape.Summary"));
        V3TabsLeadSection.Action = isNote ? _import ??= new InspectorV3ImportButton() : null;
        V3TabShapeText.Bind(TextBlock.TextProperty, Loc(isNote ? "Inspector_Staged_PagePosition" : "InspectorV2_Section_Shape"));
        V3TabShape.Bind(Avalonia.Automation.AutomationProperties.NameProperty, Loc(isNote ? "Inspector_Staged_PagePosition" : "InspectorV2_Section_Shape"));
    }

    private static BindingBase Loc(string key) => (BindingBase)new LocExtension(key).ProvideValue(null!);

    private Control[] Tabs => [V3TabShape, V3TabTechnique, V3TabFindings, V3TabBends, V3TabNextUp, V3TabReadiness, V3TabLibrary, V3TabMove, V3TabSetAll, V3TabSelection];

    private Control[] Bodies => [V3TabShapeHost, V3TabTechniqueBody, V3TabFindingsBody, V3TabBendsBody, V3TabNextUpBody, V3TabReadinessBody,
        V3TabLibraryBody, V3TabMoveBody, V3TabSetAllBody, V3TabSelectionBody];

    private static readonly string[] TabIds = ["shape", "technique", "findings", "bends", "nextUp", "readiness", "library", "move", "setAll", "selection"];

    private void Tab_Click(object? sender, RoutedEventArgs e) => Show(TabIds[Array.IndexOf(Tabs, sender as Control)]);

    /// <summary>The tabs on show now, for tests.</summary>
    public IReadOnlyList<string> ShownTabs => [.. TabIds.Where((_, i) => Tabs[i].IsVisible)];

    private void Show(string tab)
    {
        var tabs = TabIds.Select((id, i) => (Id: id, Button: (Button)Tabs[i], Body: Bodies[i])).ToArray();
        var shown = tabs.Where(t => t.Button.IsVisible).ToList();
        _tab = shown.Any(t => t.Id == tab) ? tab : shown[0].Id;
        foreach (var (id, button, body) in tabs)
        {
            button.Classes.Set("on", id == _tab);
            body.IsVisible = id == _tab;
        }
    }
}
