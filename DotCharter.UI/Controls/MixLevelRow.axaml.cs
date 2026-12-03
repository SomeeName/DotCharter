using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Media;

namespace DotCharter.UI.Controls;

/// <summary>
///     One mixer level row: label, fader, value, and the row's own mute and solo
///     beside the fader, like a DAW channel.
/// </summary>
/// <remarks>
///     The Mix popover's level rows and the Mixer tab's stem rows are both this
///     control, so a change to how a level row reads lands in both places at once.
///     The row owns no state: <see cref="Value" />, <see cref="IsMuted" /> and
///     <see cref="IsSoloed" /> bind two-way to whatever the host already drove, so
///     a row's M and S write exactly the property the old separate buttons wrote.
/// </remarks>
public partial class MixLevelRow : UserControl
{
    public static readonly StyledProperty<string?> LabelProperty =
        AvaloniaProperty.Register<MixLevelRow, string?>(nameof(Label));

    public static readonly StyledProperty<IBrush?> LabelBrushProperty =
        AvaloniaProperty.Register<MixLevelRow, IBrush?>(nameof(LabelBrush));

    public static readonly StyledProperty<double> LabelWidthProperty =
        AvaloniaProperty.Register<MixLevelRow, double>(nameof(LabelWidth), 84);

    public static readonly StyledProperty<double> ValueProperty =
        AvaloniaProperty.Register<MixLevelRow, double>(nameof(Value), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<double> MinimumProperty =
        AvaloniaProperty.Register<MixLevelRow, double>(nameof(Minimum));

    public static readonly StyledProperty<double> MaximumProperty =
        AvaloniaProperty.Register<MixLevelRow, double>(nameof(Maximum), 1.0);

    public static readonly StyledProperty<double> TickFrequencyProperty =
        AvaloniaProperty.Register<MixLevelRow, double>(nameof(TickFrequency), 0.05);

    public static readonly StyledProperty<bool> IsSnapToTickEnabledProperty =
        AvaloniaProperty.Register<MixLevelRow, bool>(nameof(IsSnapToTickEnabled));

    public static readonly StyledProperty<string?> ValueTextProperty =
        AvaloniaProperty.Register<MixLevelRow, string?>(nameof(ValueText));

    /// <summary>The fader's fill: <c>Song</c>, <c>Guitar</c>, <c>Midi</c> or <c>Pitch</c>
    /// (the <c>Slider.FirePopoverSlider</c> modifier classes).</summary>
    public static readonly StyledProperty<string> AccentProperty =
        AvaloniaProperty.Register<MixLevelRow, string>(nameof(Accent), "Song");

    /// <summary>A fader fill of its own (a stem's identity colour). Set, the fader
    /// wears the Mixer tab's <c>MixerSlider</c>, whose fill is its Foreground; unset,
    /// the <see cref="Accent" /> class picks a popover fill.</summary>
    public static readonly StyledProperty<IBrush?> FaderBrushProperty =
        AvaloniaProperty.Register<MixLevelRow, IBrush?>(nameof(FaderBrush));

    public static readonly StyledProperty<double> ResetValueProperty =
        AvaloniaProperty.Register<MixLevelRow, double>(nameof(ResetValue), double.NaN);

    public static readonly StyledProperty<ICommand?> ResetCommandProperty =
        AvaloniaProperty.Register<MixLevelRow, ICommand?>(nameof(ResetCommand));

    public static readonly StyledProperty<object?> ResetCommandParameterProperty =
        AvaloniaProperty.Register<MixLevelRow, object?>(nameof(ResetCommandParameter));

    public static readonly StyledProperty<bool> HasMuteProperty =
        AvaloniaProperty.Register<MixLevelRow, bool>(nameof(HasMute), true);

    public static readonly StyledProperty<bool> IsMutedProperty =
        AvaloniaProperty.Register<MixLevelRow, bool>(nameof(IsMuted), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<string?> MuteNameProperty =
        AvaloniaProperty.Register<MixLevelRow, string?>(nameof(MuteName));

    public static readonly StyledProperty<bool> HasSoloProperty =
        AvaloniaProperty.Register<MixLevelRow, bool>(nameof(HasSolo), true);

    public static readonly StyledProperty<bool> CanSoloProperty =
        AvaloniaProperty.Register<MixLevelRow, bool>(nameof(CanSolo), true);

    public static readonly StyledProperty<bool> IsSoloedProperty =
        AvaloniaProperty.Register<MixLevelRow, bool>(nameof(IsSoloed), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<string?> SoloNameProperty =
        AvaloniaProperty.Register<MixLevelRow, string?>(nameof(SoloName));

    public static readonly StyledProperty<bool> ShowsMeterProperty =
        AvaloniaProperty.Register<MixLevelRow, bool>(nameof(ShowsMeter));

    public static readonly StyledProperty<double> LevelDbProperty =
        AvaloniaProperty.Register<MixLevelRow, double>(nameof(LevelDb), double.NegativeInfinity);

    public static readonly StyledProperty<string?> MeterTipProperty =
        AvaloniaProperty.Register<MixLevelRow, string?>(nameof(MeterTip));

    /// <summary>Anything that sits after M and S (the stem rows' reset button).</summary>
    public static readonly StyledProperty<object?> TrailingProperty =
        AvaloniaProperty.Register<MixLevelRow, object?>(nameof(Trailing));

    private static readonly string[] Accents = ["Song", "Guitar", "Midi", "Pitch"];

    public MixLevelRow()
    {
        InitializeComponent();
        ApplyAccent();
        ApplyLabelWidth();
    }

    public string? Label { get => GetValue(LabelProperty); set => SetValue(LabelProperty, value); }

    public IBrush? LabelBrush { get => GetValue(LabelBrushProperty); set => SetValue(LabelBrushProperty, value); }

    public double LabelWidth { get => GetValue(LabelWidthProperty); set => SetValue(LabelWidthProperty, value); }

    public double Value { get => GetValue(ValueProperty); set => SetValue(ValueProperty, value); }

    public double Minimum { get => GetValue(MinimumProperty); set => SetValue(MinimumProperty, value); }

    public double Maximum { get => GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }

    public double TickFrequency { get => GetValue(TickFrequencyProperty); set => SetValue(TickFrequencyProperty, value); }

    public bool IsSnapToTickEnabled { get => GetValue(IsSnapToTickEnabledProperty); set => SetValue(IsSnapToTickEnabledProperty, value); }

    public string? ValueText { get => GetValue(ValueTextProperty); set => SetValue(ValueTextProperty, value); }

    public string Accent { get => GetValue(AccentProperty); set => SetValue(AccentProperty, value); }

    public IBrush? FaderBrush { get => GetValue(FaderBrushProperty); set => SetValue(FaderBrushProperty, value); }

    public double ResetValue { get => GetValue(ResetValueProperty); set => SetValue(ResetValueProperty, value); }

    public ICommand? ResetCommand { get => GetValue(ResetCommandProperty); set => SetValue(ResetCommandProperty, value); }

    public object? ResetCommandParameter { get => GetValue(ResetCommandParameterProperty); set => SetValue(ResetCommandParameterProperty, value); }

    public bool HasMute { get => GetValue(HasMuteProperty); set => SetValue(HasMuteProperty, value); }

    public bool IsMuted { get => GetValue(IsMutedProperty); set => SetValue(IsMutedProperty, value); }

    public string? MuteName { get => GetValue(MuteNameProperty); set => SetValue(MuteNameProperty, value); }

    public bool HasSolo { get => GetValue(HasSoloProperty); set => SetValue(HasSoloProperty, value); }

    public bool CanSolo { get => GetValue(CanSoloProperty); set => SetValue(CanSoloProperty, value); }

    public bool IsSoloed { get => GetValue(IsSoloedProperty); set => SetValue(IsSoloedProperty, value); }

    public string? SoloName { get => GetValue(SoloNameProperty); set => SetValue(SoloNameProperty, value); }

    public bool ShowsMeter { get => GetValue(ShowsMeterProperty); set => SetValue(ShowsMeterProperty, value); }

    public double LevelDb { get => GetValue(LevelDbProperty); set => SetValue(LevelDbProperty, value); }

    public string? MeterTip { get => GetValue(MeterTipProperty); set => SetValue(MeterTipProperty, value); }

    public object? Trailing { get => GetValue(TrailingProperty); set => SetValue(TrailingProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == AccentProperty || change.Property == FaderBrushProperty) ApplyAccent();
        else if (change.Property == LabelWidthProperty) ApplyLabelWidth();
        else if (change.Property == LabelBrushProperty) ApplyLabelBrush();
    }

    // The popover fill is a modifier CLASS because a gradient takes no bound stop
    // (FirePopoverBody.axaml, the Slider section); a stem's fill is a brush.
    private void ApplyAccent()
    {
        var own = FaderBrush;
        RowSlider.Classes.Set("FirePopoverSlider", own is null);
        RowSlider.Classes.Set("MixerSlider", own is not null);
        foreach (var accent in Accents)
            RowSlider.Classes.Set(accent, own is null && string.Equals(accent, Accent, StringComparison.Ordinal));
        if (own is null) RowSlider.ClearValue(TemplatedControl.ForegroundProperty);
        else RowSlider.Foreground = own;
    }

    private void ApplyLabelWidth() => RowGrid.ColumnDefinitions[0].Width = new GridLength(LabelWidth);

    // Cleared rather than set to null when unset, so the label keeps its theme colour.
    private void ApplyLabelBrush()
    {
        if (LabelBrush is { } brush) RowLabel.Foreground = brush;
        else RowLabel.ClearValue(TextBlock.ForegroundProperty);
    }
}
