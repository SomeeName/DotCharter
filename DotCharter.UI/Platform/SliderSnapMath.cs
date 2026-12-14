namespace DotCharter.UI.Platform;

/// <summary>
///     The value rules behind <see cref="SliderSnap" />, pure so a test can pin them.
///     A normal move lands on a whole step (or the control's own coarser step); a fine move
///     (Shift) lands on tenths. A value nobody has moved is never passed through here, so an
///     imported 36.57 stays exact until the user touches the slider.
/// </summary>
public static class SliderSnapMath
{
    /// <summary>Fine moves (Shift) are always this big.</summary>
    public const double FineStep = 0.1;

    /// <summary>Below this range a whole step is too coarse, so the control's own step is used.</summary>
    private const double WholeStepMinRange = 10;

    /// <summary>The grid a normal move lands on: the control's step when it is coarser than 1, else whole numbers.</summary>
    public static double NormalStep(double controlStep, double minimum, double maximum)
    {
        var own = controlStep > 0 ? controlStep : 1;
        return maximum - minimum < WholeStepMinRange ? Math.Min(own, 1) : Math.Max(own, 1);
    }

    /// <summary>Snaps a value a pointer produced.</summary>
    public static double Snap(double value, double controlStep, double minimum, double maximum, bool fine)
    {
        var snapped = fine ? RoundTenths(value) : OnGrid(value, NormalStep(controlStep, minimum, maximum), minimum);
        return Math.Clamp(snapped, minimum, maximum);
    }

    /// <summary>The value after one arrow key press. <paramref name="direction" /> is +1 or -1.</summary>
    public static double Step(double value, int direction, double controlStep, double minimum, double maximum, bool fine)
    {
        if (fine) return Math.Clamp(RoundTenths(value + (direction * FineStep)), minimum, maximum);
        var step = NormalStep(controlStep, minimum, maximum);
        var origin = GridOrigin(step, minimum);
        var index = (value - origin) / step;
        var nearest = Math.Round(index);
        // On the grid already: one step. Off it (an imported 36.57): the next grid point that way.
        var target = Math.Abs(index - nearest) < 1e-9
            ? nearest + direction
            : direction > 0 ? Math.Ceiling(index) : Math.Floor(index);
        return Math.Clamp(RoundDrift(origin + (target * step)), minimum, maximum);
    }

    private static double OnGrid(double value, double step, double minimum)
    {
        var origin = GridOrigin(step, minimum);
        return RoundDrift(origin + (Math.Round((value - origin) / step) * step));
    }

    // A coarser knob step counts from the knob's minimum, like the catalogue; whole numbers count from zero.
    private static double GridOrigin(double step, double minimum) => step > 1 ? minimum : 0;

    // Strips floating-point residue (0.30000000000000004) without disturbing a knob's own fine step.
    private static double RoundDrift(double value) => Math.Round(value, 6);

    private static double RoundTenths(double value) => Math.Round(value, 1);
}
