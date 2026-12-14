using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace DotCharter.UI.Platform;

/// <summary>
///     Attached behaviour: a <see cref="Slider" /> that lands on whole steps instead of
///     36.57. Drag and arrow keys snap (see <see cref="SliderSnapMath" />); holding Shift moves
///     in tenths. Set <see cref="StepProperty" /> to the control's own step (any value above
///     zero switches the behaviour on). Only the user's moves are snapped, so a value bound in
///     from an imported tone stays exact until the slider is moved.
/// </summary>
public static class SliderSnap
{
    public static readonly AttachedProperty<double> StepProperty =
        AvaloniaProperty.RegisterAttached<Slider, double>("Step", typeof(SliderSnap));

    private static readonly AttachedProperty<State?> StateProperty =
        AvaloniaProperty.RegisterAttached<Slider, State?>("State", typeof(SliderSnap));

    static SliderSnap() => StepProperty.Changed.AddClassHandler<Slider>(OnStepChanged);

    public static double GetStep(Slider slider) => slider.GetValue(StepProperty);

    public static void SetStep(Slider slider, double value) => slider.SetValue(StepProperty, value);

    private static void OnStepChanged(Slider slider, AvaloniaPropertyChangedEventArgs e)
    {
        if (slider.GetValue(StateProperty) is null) slider.SetValue(StateProperty, new State(slider));
    }

    private sealed class State
    {
        private readonly Slider _slider;
        private bool _pointerDown;
        private bool _fine;
        private bool _writing;

        public State(Slider slider)
        {
            _slider = slider;
            slider.AddHandler(InputElement.PointerPressedEvent, OnPointer, RoutingStrategies.Tunnel, true);
            slider.AddHandler(InputElement.PointerMovedEvent, OnPointer, RoutingStrategies.Tunnel, true);
            slider.AddHandler(InputElement.PointerReleasedEvent, OnPointerEnd, RoutingStrategies.Tunnel, true);
            slider.AddHandler(InputElement.PointerCaptureLostEvent, OnCaptureLost, RoutingStrategies.Tunnel, true);
            slider.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
            slider.PropertyChanged += OnSliderPropertyChanged;
        }

        private bool Enabled => GetStep(_slider) > 0;

        private void OnPointer(object? sender, PointerEventArgs e)
        {
            if (e is PointerPressedEventArgs) _pointerDown = true;
            _fine = (e.KeyModifiers & KeyModifiers.Shift) != 0;
        }

        private void OnPointerEnd(object? sender, PointerReleasedEventArgs e) => _pointerDown = false;

        private void OnCaptureLost(object? sender, PointerCaptureLostEventArgs e) => _pointerDown = false;

        private void OnKeyDown(object? sender, KeyEventArgs e)
        {
            if (!Enabled) return;
            var direction = e.Key switch
            {
                Key.Right or Key.Up => 1,
                Key.Left or Key.Down => -1,
                _ => 0
            };
            if (direction == 0) return;
            Write(SliderSnapMath.Step(_slider.Value, direction, GetStep(_slider), _slider.Minimum, _slider.Maximum,
                (e.KeyModifiers & KeyModifiers.Shift) != 0));
            e.Handled = true;
        }

        private void OnSliderPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (_writing || !_pointerDown || !Enabled || e.Property != RangeBase.ValueProperty) return;
            Write(SliderSnapMath.Snap(_slider.Value, GetStep(_slider), _slider.Minimum, _slider.Maximum, _fine));
        }

        private void Write(double value)
        {
            if (value.Equals(_slider.Value)) return;
            _writing = true;
            try
            {
                _slider.Value = value;
            }
            finally
            {
                _writing = false;
            }
        }
    }
}
