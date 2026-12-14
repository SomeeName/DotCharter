namespace DotCharter.Services.Editing.Maintenance;

/// <summary>How Put the first beat at moves the song.</summary>
public enum FirstBeatMove
{
    /// <summary>The first beat is already there.</summary>
    None,

    /// <summary>Silence goes in front of the song.</summary>
    Pad,

    /// <summary>Silence comes off the front of the song.</summary>
    Trim,

    /// <summary>Cutting would reach the music, so silence goes in front and whole measures fill it.</summary>
    AddMeasures
}

/// <summary>
///     What Put the first beat at does.
/// </summary>
/// <param name="Move">Which of the three cases this is.</param>
/// <param name="LeadingMs">The silence added at the start (negative when it is cut off), in ms.
///     Everything timed moves by this much.</param>
/// <param name="Measures">How many whole measures go before the first beat.</param>
public readonly record struct FirstBeatPlan(FirstBeatMove Move, double LeadingMs, int Measures);

/// <summary>
///     Tempo map ▸ Start &amp; end ▸ Put the first beat at: the rule that puts the first
///     downbeat exactly on a chosen time. Pure, so the menu step and new projects share it.
///     <list type="bullet">
///         <item>First beat too early: pad the difference.</item>
///         <item>Too late, and the difference is silence the app put there: cut it.</item>
///         <item>Too late otherwise: cutting would take music with it, so pad a little instead and
///         fill the gap with whole measures, so the earliest new bar line lands on the target.</item>
///     </list>
/// </summary>
public static class FirstBeatPlacement
{
    /// <summary>Closer than this, the first beat already counts as on the target.</summary>
    public const double ToleranceMs = 0.5;

    /// <summary>The plan for a first beat at <paramref name="firstBeatMs" />.</summary>
    /// <param name="firstBeatMs">Where the first beat is now.</param>
    /// <param name="targetMs">Where it should be.</param>
    /// <param name="measureMs">How long one measure added before the first beat is.</param>
    /// <param name="silentLeadMs">How much of the song's start is known to be silence, so it may be cut.</param>
    public static FirstBeatPlan Plan(double firstBeatMs, double targetMs, double measureMs, double silentLeadMs)
    {
        var target = Math.Max(0, targetMs);
        var delta = target - firstBeatMs;
        if (!double.IsFinite(delta) || Math.Abs(delta) < ToleranceMs) return new FirstBeatPlan(FirstBeatMove.None, 0, 0);
        if (delta > 0) return new FirstBeatPlan(FirstBeatMove.Pad, delta, 0);

        var cut = -delta;
        if (cut <= Math.Max(0, silentLeadMs) + 0.001) return new FirstBeatPlan(FirstBeatMove.Trim, delta, 0);
        if (!(measureMs > 0)) return new FirstBeatPlan(FirstBeatMove.None, 0, 0);

        // The fewest whole measures that reach back past the target; the silence makes up the rest.
        var measures = (int)Math.Ceiling((cut - 0.001) / measureMs);
        return new FirstBeatPlan(FirstBeatMove.AddMeasures, Math.Max(0, measures * measureMs - cut), measures);
    }

    /// <summary>
    ///     The silence a new project gets in front of its song, in seconds: the same rule run on a
    ///     song whose grid would start at 0:00, so the first beat lands on the default start silence.
    ///     Zero when new projects are not padded.
    /// </summary>
    public static double NewProjectLeadingSeconds(bool padSilence, double defaultStartSilenceSeconds)
    {
        if (!padSilence) return 0;
        var plan = Plan(0, Math.Max(0, defaultStartSilenceSeconds) * 1000.0, 0, 0);
        return plan.Move == FirstBeatMove.Pad ? plan.LeadingMs / 1000.0 : 0;
    }
}
