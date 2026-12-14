using DotCharter.Core.Signal;

namespace DotCharter.Analysis.Features;

/// <summary>
///     How a ring is read: the note's reference level is its strongest frame within <see cref="ReferenceMs" /> of the
///     attack, and it has stopped where its level falls <see cref="DropDb" /> under that.
/// </summary>
public sealed record StemSustainOptions(double DropDb = -20, double ReferenceMs = 100)
{
    public static StemSustainOptions Default { get; } = new();
}

/// <summary>
///     How long a note really rings in a stem: where the level of its semitone (<see cref="StemPitchTrack" />) falls
///     under a threshold, or where the next note starts. Each frame's window starts at the frame, so a window still holds
///     the end of a note when it starts before it; the end is placed where the Hann window's covered share matches the
///     threshold. Pure.
/// </summary>
public static class StemSustain
{
    /// <summary>
    ///     When the note at <paramref name="attackMs" /> with pitch <paramref name="midi" /> stops ringing, at most
    ///     <paramref name="limitMs" /> (the next note); null when the stem does not play that pitch there.
    /// </summary>
    public static double? RingEndMs(StemPitchTrack track, double attackMs, int midi, double limitMs, StemSustainOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(track);
        options ??= StemSustainOptions.Default;
        if (track.FrameCount == 0 || limitMs <= attackMs) return null;
        var first = track.FrameAt(attackMs);
        var last = track.FrameAt(Math.Min(limitMs, attackMs + options.ReferenceMs));
        var reference = 0f;
        var top = first;
        for (var f = first; f <= last; f++)
        {
            var level = track.Level(f, midi);
            if (level <= reference) continue;
            reference = level;
            top = f;
        }

        if (reference <= 0 || track.LevelDb(top, midi) is not { } db || db < options.DropDb) return null;
        var ratio = DbMath.FromDb(options.DropDb);
        var threshold = reference * ratio;
        var lead = CoveredShare(ratio) * track.WindowMsActual;
        for (var f = top + 1; f < track.FrameCount; f++)
        {
            var end = track.FrameTimeMs(f) + lead;
            if (end >= limitMs) return limitMs;
            if (track.Level(f, midi) < threshold) return Math.Max(attackMs, end);
        }

        return Math.Min(limitMs, track.DurationMs);
    }

    /// <summary>
    ///     The share x of a Hann window a steady tone must fill, from the window's start, for the window to read
    ///     <paramref name="ratio" /> of the tone's full level: the Hann window's running sum x - sin(2 pi x) / (2 pi).
    /// </summary>
    public static double CoveredShare(double ratio)
    {
        if (ratio <= 0) return 0;
        if (ratio >= 1) return 1;
        var (lo, hi) = (0.0, 1.0);
        for (var i = 0; i < 40; i++)
        {
            var mid = (lo + hi) / 2;
            if (mid - Math.Sin(2 * Math.PI * mid) / (2 * Math.PI) < ratio) lo = mid;
            else hi = mid;
        }

        return (lo + hi) / 2;
    }
}
