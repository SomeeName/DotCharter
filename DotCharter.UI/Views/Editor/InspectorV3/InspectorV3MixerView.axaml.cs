using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using DotCharter.Presentation.Screens.Editor.InspectorV2;
using DotCharter.UI.ViewModels.Editor;
using DotCharter.UI.ViewModels.Editor.Inspector;
using DotCharter.UI.ViewModels.Shell;
using DotCharter.UI.Views.Editor.InspectorV2;

namespace DotCharter.UI.Views.Editor.InspectorV3;

/// <summary>
///     The v3 Mixer area over the Inspector's view model: the Stems / EQ / Chart sound tabs (the classic tab's
///     <see cref="MixerSectionsViewModel" />), each a flowed body. The code-behind places the head's tabs (after the
///     title on the side dock, at the end on the bottom one), stacks the side dock's sections, lines the Levels faders up
///     behind the widest name, and turns the segment and chip clicks into the view models' own setters.
/// </summary>
public partial class InspectorV3MixerView : UserControl
{
    /// <summary>The Response section width from which the six band chips share one row (the design's 480 px).</summary>
    public const double OneChipRow = 480;

    // A row's name starts past a head's icon: 14 px of icon and 6 px of gap (the view's V3LevelIndent).
    private const double NameIndent = 20;

    private InspectorViewModel? _vm;
    private EqModuleViewModel? _eq;
    private System.Collections.ObjectModel.ObservableCollection<MixerV3Channel>? _channels;
    private System.Collections.ObjectModel.ObservableCollection<MixerV3Channel>? _rows;

    public InspectorV3MixerView()
    {
        InitializeComponent();
        InspectorFlowScroll.Attach(StemsScroll, StemsFlow, StemsThumb);
        InspectorFlowScroll.Attach(EqScroll, EqFlow, EqThumb);
        InspectorFlowScroll.Attach(ChartScroll, ChartFlow, ChartThumb);
        EqFlow.SizeChanged += (_, e) => PlaceChips(e.NewSize.Width);
        EqGraph.BandChanged += (_, index) => _eq?.OnBandEditedFromPlot(index);
        EqGraph.BandSelected += (_, index) => _eq?.SelectedIndex = index;
    }

    /// <summary>The three tab bodies, so the inspector's prewarm realizes the hidden ones.</summary>
    internal IReadOnlyList<Control> Bodies => [V3MixerStemsBody, V3MixerEqBody, V3MixerChartBody];

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        Unhook();
        _vm = DataContext as InspectorViewModel;
        if (_vm is null) return;
        _vm.SoundV2.Layouts.PropertyChanged += OnLayoutsChanged;
        _eq = _vm.Transport.Eq;
        _eq.PropertyChanged += OnEqChanged;
        _channels = _vm.MixerSections.V3?.Channels;
        _channels?.CollectionChanged += OnChannelsChanged;
        _rows = _vm.MixerSections.V3?.RecordingRows;
        _rows?.CollectionChanged += OnChannelsChanged;
        PlaceDock();
        PlaceNames();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (_vm is null && DataContext is InspectorViewModel) OnDataContextChanged(EventArgs.Empty);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Unhook();
        _vm = null;
        base.OnDetachedFromVisualTree(e);
    }

    private void Unhook()
    {
        _vm?.SoundV2.Layouts.PropertyChanged -= OnLayoutsChanged;
        _eq?.PropertyChanged -= OnEqChanged;
        _eq = null;
        _channels?.CollectionChanged -= OnChannelsChanged;
        _channels = null;
        _rows?.CollectionChanged -= OnChannelsChanged;
        _rows = null;
    }

    private void OnChannelsChanged(object? sender, NotifyCollectionChangedEventArgs e) => PlaceNames();

    private void OnLayoutsChanged(object? sender, PropertyChangedEventArgs e) => PlaceDock();

    private void OnEqChanged(object? sender, PropertyChangedEventArgs e) => EqGraph.InvalidateVisual();

    /// <summary>The side dock stacks every section and puts the tabs right after the title.</summary>
    private void PlaceDock()
    {
        var side = _vm?.SoundV2.Layouts.Dock == InspectorDock.Side;
        Grid.SetColumn(V3MixerTabs, side ? 1 : 2);
        var columns = side ? 1 : 3;
        StemsFlow.MaxColumns = columns;
        EqFlow.MaxColumns = columns;
        ChartFlow.MaxColumns = columns;
    }

    /// <summary>
    ///     Every Levels row's name column is as wide as the widest name, past the icon a group head shows (a row's name is
    ///     indented the same), so the faders of all four groups start at the same x. The heads' names are semibold.
    /// </summary>
    private void PlaceNames()
    {
        if (_vm?.MixerSections.V3 is not { } levels) return;
        var bold = new Typeface(FontFamily, FontStyle.Normal, FontWeight.SemiBold);
        var heads = new[] { levels.Recording, levels.Chart, levels.Guitar, levels.Master }.Where(c => c.HasFader).Select(c => Measure(c.Name, bold));
        var rows = levels.RecordingRows.Select(c => Measure(c.Name, new Typeface(FontFamily)));
        V3MixerLevels.Tag = Math.Ceiling(NameIndent + heads.Concat(rows).DefaultIfEmpty(0).Max());
    }

    private double Measure(string text, Typeface typeface) =>
        new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, FontSize, null).WidthIncludingTrailingWhitespace;

    private void PlaceChips(double width)
    {
        if (EqChips.ItemsPanelRoot is Avalonia.Controls.Primitives.UniformGrid grid) grid.Columns = width >= OneChipRow ? 6 : 3;
    }

    private static MixerV3Channel? Channel(object? sender) => (sender as Control)?.DataContext as MixerV3Channel;

    private void OnMute(object? sender, RoutedEventArgs e)
    {
        if (Channel(sender) is { } channel) channel.IsMuted = !channel.IsMuted;
    }

    private void OnSolo(object? sender, RoutedEventArgs e)
    {
        if (Channel(sender) is { } channel) channel.IsSoloed = !channel.IsSoloed;
    }

    /// <summary>A double-click on a strip's dB label puts that fader back to 0 dB, like a double-click on the fader.</summary>
    private void OnDbDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (Channel(sender) is not { } channel) return;
        channel.ResetLevel();
        e.Handled = true;
    }

    /// <summary>The Recording group's switch: the stem mixer's own playback source, which the old Playback source box set.</summary>
    private void OnPlayOriginal(object? sender, RoutedEventArgs e) => _vm?.MixerSections.V3?.PlayOriginal();

    private void OnPlayStems(object? sender, RoutedEventArgs e) => _vm?.MixerSections.V3?.PlayStems();

    private void OnBypass(object? sender, RoutedEventArgs e) => _eq?.IsBypassed = !_eq.IsBypassed;

    private void OnChartSoundOff(object? sender, RoutedEventArgs e) => _vm?.Transport.MidiEnabled = false;

    private void OnChartSoundOn(object? sender, RoutedEventArgs e) => _vm?.Transport.MidiEnabled = true;

    /// <summary>A Sound source chip: the routing's own setter for that source.</summary>
    private void OnSource(object? sender, RoutedEventArgs e)
    {
        if (_vm?.Transport.SoundRouting is not { } routing || sender is not Control { Tag: string source }) return;
        switch (source)
        {
            case "MyInstrument": routing.IsMyInstrument = true; break;
            case "OwnRig": routing.IsOwnRig = true; break;
            case "InstrumentThroughRig": routing.IsInstrumentThroughRig = true; break;
            default: routing.IsSongTones = true; break;
        }
    }

    /// <summary>A Route segment: the routing's own setter for that seat.</summary>
    private void OnRoute(object? sender, RoutedEventArgs e)
    {
        if (_vm?.Transport.SoundRouting is not { } routing || sender is not Control { Tag: string route }) return;
        switch (route)
        {
            case "BassOnly": routing.IsBassOnly = true; break;
            case "GuitarAndBass": routing.IsGuitarAndBass = true; break;
            default: routing.IsGuitarOnly = true; break;
        }
    }

    private void OnPlayStyleGuitar(object? sender, RoutedEventArgs e) => _vm?.SynthPlayStyle.EditingGuitar = true;

    private void OnPlayStyleBass(object? sender, RoutedEventArgs e) => _vm?.SynthPlayStyle.EditingBass = true;

    /// <summary>The VST instrument picker is the Practice tools popover's: this button opens it.</summary>
    private void OnVstInstrument(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this)?.DataContext is MainWindowViewModel shell) shell.Panels.RequestPopover(TransportPopover.Tools);
    }
}
