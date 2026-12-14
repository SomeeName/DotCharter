using System.Globalization;

namespace DotCharter.UI.Editing.Tempo;

/// <summary>
///     Hovering a beat line in the bar row or the tempo lane shows where it is, its tempo and its time signature
///     ("M12.3 · 172.3 BPM · 6/4"). Pure: which beat line the pointer is on, and the words for it.
/// </summary>
public static class BeatLineHover
{
    /// <summary>How close to a beat line, in pixels, the pointer must be to hover it.</summary>
    public const double HitPx = 6.0;

    /// <summary>The beat whose line is nearest <paramref name="timeMs" /> and within <see cref="HitPx" />, or -1.</summary>
    public static int BeatAt(IReadOnlyList<BeatMarker> beats, double timeMs, double pixelsPerMs)
    {
        if (beats.Count == 0 || !(pixelsPerMs > 0) || !double.IsFinite(timeMs)) return -1;
        var lo = 0;
        var hi = beats.Count - 1;
        while (lo < hi)
        {
            var mid = (lo + hi) / 2;
            if (beats[mid].Time < timeMs) lo = mid + 1;
            else hi = mid;
        }

        var best = lo;
        if (lo > 0 && Math.Abs(beats[lo - 1].Time - timeMs) <= Math.Abs(beats[lo].Time - timeMs)) best = lo - 1;
        return Math.Abs(beats[best].Time - timeMs) * pixelsPerMs <= HitPx ? best : -1;
    }

    /// <summary>"M12.3 · 172.3 BPM · 6/4": the measure and beat, the tempo to one decimal, and the time signature.</summary>
    public static string Text(IList<BeatMarker> beats, int index)
    {
        var beat = beats[index];
        var bpm = Math.Round(beat.Bpm, 1).ToString("0.#", CultureInfo.InvariantCulture) + " BPM";
        var sig = beat.BeatsInMeasure.ToString(CultureInfo.InvariantCulture) + "/" +
                  beat.NoteDenominator.ToString(CultureInfo.InvariantCulture);
        return TempoRampEdit.MeasureAndBeatOf(beats, index) is { } at
            ? string.Create(CultureInfo.InvariantCulture, $"M{at.Measure}.{at.Beat} · {bpm} · {sig}")
            : bpm + " · " + sig;
    }
}
