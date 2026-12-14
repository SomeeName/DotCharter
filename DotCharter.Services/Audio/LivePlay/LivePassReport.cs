namespace DotCharter.Services.Audio.LivePlay;

/// <summary>
///     What the HUD shows when a loop pass ends: the one-line pass summary, the
///     mistake-replay lines that replace the recent-miss list, and the detection
///     monitor's PASS line. Pure text over the session's pass result, so the
///     Live Play view model only routes it to its tick snapshot.
/// </summary>
public static class LivePassReport
{
    /// <summary>The localized summary: <paramref name="format" /> gets the pass
    /// number and the pass accuracy in percent, rounded to one decimal.</summary>
    public static string Summary(string format, int passCount, double passAccuracy) =>
        string.Format(format, passCount, Math.Round(passAccuracy * 100.0, 1));

    /// <summary>The pass's misses as "mm:ss.f  label" lines, at most
    /// <paramref name="cap" /> of them, in the order the session listed them.</summary>
    public static List<string> MissLines(IReadOnlyList<LivePlayMissInfo> misses, int cap)
    {
        var count = Math.Min(cap, misses.Count);
        var lines = new List<string>(count);
        for (var i = 0; i < count; i++)
            lines.Add($"{LiveMonitorText.TimeLabel(misses[i].TimeMs)}  {misses[i].Label}");
        return lines;
    }

    /// <summary>The detection monitor's PASS line, with the speed-ladder step
    /// when the pass changed the speed.</summary>
    public static string MonitorLine(double playheadMs, int passCount, LivePlayTickResult tick) =>
        $"{LiveMonitorText.TimeTag(playheadMs)} PASS {passCount}  " +
        $"{tick.PassAccuracy * 100.0:0.0}%  judged {tick.PassJudged}" +
        (tick.SpeedChange is { } s ? $"  -> speed {s * 100:0}%" : string.Empty);
}
