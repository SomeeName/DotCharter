using System.Collections.Concurrent;
using System.Globalization;
using DotCharter.Rendering.Data.Render;

namespace DotCharter.UI.Controls.Layers.Helpers;

/// <summary>
///     Finds tempo ramps (accel. / rit.) in the beats in view, so the measure row prints ONE
///     "accel. 120 → 140" label over a ramp instead of a highlighted tempo on every measure of it. A ramp is a run of
///     beats whose tempo keeps moving the same way, beat after beat, at least twice in a row — what a Guitar Pro linear
///     tempo automation and Tempo map ▸ Tempo ramp both write. A single tempo change is not a ramp. Pure, and it
///     allocates nothing per frame: the label strings are cached.
/// </summary>
public static class TempoRampSpans
{
    private static readonly ConcurrentDictionary<long, string> FullLabels = new();
    private static readonly ConcurrentDictionary<long, string> CompactLabels = new();

    /// <summary>
    ///     Fills, for the first <paramref name="count" /> beats, the first and last beat of the ramp each beat belongs to
    ///     (the last one is the beat that reaches the target), or -1 for both. A beat where one ramp ends and the next
    ///     turns back belongs to the next one.
    /// </summary>
    public static void Find(RenderBeat[] beats, int count, int[] rampStartOf, int[] rampEndOf)
    {
        for (var i = 0; i < count; i++) rampStartOf[i] = rampEndOf[i] = -1;
        var i0 = 0;
        while (i0 < count - 1)
        {
            var direction = Direction(beats[i0].Bpm, beats[i0 + 1].Bpm);
            if (direction == 0)
            {
                i0++;
                continue;
            }

            var end = i0 + 1;
            while (end < count - 1 && Direction(beats[end].Bpm, beats[end + 1].Bpm) == direction) end++;
            if (end - i0 >= 2)
            {
                for (var k = i0; k <= end; k++)
                {
                    rampStartOf[k] = i0;
                    rampEndOf[k] = end;
                }
            }

            i0 = end;
        }
    }

    /// <summary>"accel. 120 → 140" or "rit. 140 → 120"; the compact form drops the word.</summary>
    public static string Label(double fromBpm, double toBpm, bool full)
    {
        var from = (long)Math.Round(fromBpm * 100.0);
        var to = (long)Math.Round(toBpm * 100.0);
        var key = (from << 32) | (uint)to;
        var cache = full ? FullLabels : CompactLabels;
        if (cache.TryGetValue(key, out var s)) return s;
        var numbers = Bpm(from) + " → " + Bpm(to);
        s = full ? (to > from ? "accel. " : "rit. ") + numbers : numbers;
        if (cache.Count < 2048) cache.TryAdd(key, s);
        return s;
    }

    private static string Bpm(long hundredths) => (hundredths / 100.0).ToString("0.##", CultureInfo.InvariantCulture);

    private static int Direction(double a, double b) =>
        !MeasurePillPolicy.BpmDiffers(a, b) ? 0 : b > a ? 1 : -1;
}
