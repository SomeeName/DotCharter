using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace DotCharter.Tests.Perf;

/// <summary>
///     The one way a headless test lets a window catch up with its own changes (#1698). Every pass
///     drains the dispatcher, lays the window out and prompts a render; <see cref="Settle" /> repeats
///     that until the layout stops moving, <see cref="Until" /> until a real condition holds. A fixed
///     pass count guesses how long the UI needs and flakes under load, so neither one waits on the
///     wall clock and both stop after a pass cap.
/// </summary>
internal static class HeadlessSettle
{
    /// <summary>Passes every settle runs, stable or not, so a quiet tree still gets its layout rounds.</summary>
    public const int MinPasses = 3;

    /// <summary>Upper bound on passes for <see cref="Settle" />; a tree that still moves then is left as is.</summary>
    public const int MaxPasses = 16;

    /// <summary>One pass: dispatcher jobs, layout, a render prompt.</summary>
    public static void Pass(TopLevel window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    }

    /// <summary>
    ///     Runs passes until the bounds of every visual stay the same between two passes (and at least
    ///     <see cref="MinPasses" /> ran), at most <see cref="MaxPasses" />. Returns the passes used.
    /// </summary>
    public static int Settle(TopLevel window)
    {
        var previous = Signature(window);
        var passes = 0;
        while (passes < MaxPasses)
        {
            Pass(window);
            passes++;
            var current = Signature(window);
            var stable = current == previous;
            previous = current;
            if (stable && passes >= MinPasses) break;
        }

        Dispatcher.UIThread.RunJobs();
        return passes;
    }

    /// <summary>
    ///     Passes until <paramref name="condition" /> holds (checked first, so a current UI costs nothing),
    ///     at most <paramref name="maxPasses" />. Fails with <paramref name="what" /> in the message.
    /// </summary>
    public static int Until(TopLevel window, Func<bool> condition, string what, int maxPasses = RenderQuiescence.DefaultMaxTicks) =>
        RenderQuiescence.WaitUntil(condition, () => Pass(window), () => $"waiting for {what}", maxPasses);

    private static int Signature(TopLevel window)
    {
        var hash = new HashCode();
        foreach (var visual in window.GetVisualDescendants())
        {
            hash.Add(visual.Bounds);
            hash.Add(visual.IsVisible);
        }

        return hash.ToHashCode();
    }
}
