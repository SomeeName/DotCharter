using System.Globalization;
using DotCharter.Core.Signal;

namespace DotCharter.Analysis.Features;

/// <summary>One candidate pitch at a probed spot: its strength in dB under the strongest candidate (0 = the best) and its rank (1 = the best).</summary>
public sealed record StemCandidate(int Midi, double Db, int Rank);

/// <summary>The pitch measured over a window: the median fine pitch (fractional MIDI), the mean clarity and how many readings had a pitch.</summary>
public sealed record StemMeasuredPitch(double Midi, double Clarity, int Readings);

/// <summary>One step of a slide's shape: the time after the probed spot and the pitch there (null when nothing pitched is heard).</summary>
public sealed record StemGlideStep(double OffsetMs, double? Midi);

/// <summary>
///     Which pitch the stem plays at one spot, the way a charter settles a doubtful note: candidates scored on the
///     semitone track by the sum of their fundamental, 2nd and 3rd partials (a note an octave off or a semitone off
///     lacks some of them), a fine pitch (YIN) in cents over the window, and the pitch in short steps after the spot,
///     which shows where a slide starts and where it settles. Pure.
/// </summary>
public static class StemPitchProbe
{
    /// <summary>The steps a slide's shape is read in, and how long after the spot.</summary>
    public const double GlideStepMs = 20;

    public const double GlideSpanMs = 300;

    // The fine-pitch window each reading integrates over.
    private const double FineWindowMs = 40;

    /// <summary>The candidates ranked by strength from <paramref name="fromMs" /> to <paramref name="toMs" /> (frames whose window starts there).</summary>
    public static IReadOnlyList<StemCandidate> Rank(StemPitchTrack track, double fromMs, double toMs, IEnumerable<int> candidates)
    {
        ArgumentNullException.ThrowIfNull(track);
        var first = track.FrameAt(fromMs);
        var last = Math.Max(first, track.FrameAt(toMs));
        var scored = candidates.Distinct().Select(m => (Midi: m, Strength: Strength(track, first, last, m))).OrderByDescending(c => c.Strength).ThenBy(c => c.Midi).ToList();
        var best = scored.Count == 0 ? 0 : scored[0].Strength;
        return
        [
            .. scored.Select((c, i) => new StemCandidate(c.Midi,
                best <= 0 || c.Strength <= 0 ? StemPitchTrack.FloorDb : DbMath.ToDb(c.Strength / best, StemPitchTrack.FloorDb), i + 1))
        ];
    }

    /// <summary>The fine pitch over a window: a reading every <see cref="GlideStepMs" /> that fits in it (at least one); null when none has a pitch.</summary>
    public static StemMeasuredPitch? Measure(StemAnalysis stem, double fromMs, double toMs)
    {
        ArgumentNullException.ThrowIfNull(stem);
        var readings = new List<StemFineReading>();
        var count = Math.Max(1, (int)Math.Floor((toMs - fromMs - FineWindowMs) / GlideStepMs) + 1);
        for (var i = 0; i < count; i++)
        {
            if (stem.FinePitch(fromMs + i * GlideStepMs, FineWindowMs) is { } r) readings.Add(r);
        }

        if (readings.Count == 0) return null;
        var midis = readings.Select(r => r.Midi).Order().ToList();
        var mid = midis.Count / 2;
        var median = midis.Count % 2 == 1 ? midis[mid] : (midis[mid - 1] + midis[mid]) / 2;
        return new StemMeasuredPitch(median, readings.Average(r => r.Clarity), readings.Count);
    }

    /// <summary>The pitch every <paramref name="stepMs" /> from <paramref name="timeMs" /> for <paramref name="spanMs" />.</summary>
    public static IReadOnlyList<StemGlideStep> Glide(StemAnalysis stem, double timeMs, double spanMs = GlideSpanMs, double stepMs = GlideStepMs)
    {
        ArgumentNullException.ThrowIfNull(stem);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(stepMs);
        var steps = new List<StemGlideStep>();
        for (var offset = 0.0; offset <= spanMs; offset += stepMs) steps.Add(new StemGlideStep(offset, stem.FinePitch(timeMs + offset, FineWindowMs)?.Midi));
        return steps;
    }

    /// <summary>A MIDI number ("40") or a note name ("E2", "F#2", "Bb1"; C4 = 60), or null when it is neither.</summary>
    public static int? ParseNote(string? text)
    {
        var s = text?.Trim() ?? "";
        if (s.Length == 0) return null;
        if (int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var number)) return number <= 127 ? number : null;
        var pc = char.ToUpperInvariant(s[0]) switch
        {
            'C' => 0,
            'D' => 2,
            'E' => 4,
            'F' => 5,
            'G' => 7,
            'A' => 9,
            'B' => 11,
            _ => -1
        };
        if (pc < 0) return null;
        var rest = s[1..];
        if (rest.StartsWith('#')) (pc, rest) = (pc + 1, rest[1..]);
        else if (rest.StartsWith('b')) (pc, rest) = (pc - 1, rest[1..]);
        if (!int.TryParse(rest, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var octave)) return null;
        var midi = (octave + 1) * 12 + pc;
        return midi is >= 0 and <= 127 ? midi : null;
    }

    // The mean over the frames of the fundamental, 2nd and 3rd partial levels.
    private static double Strength(StemPitchTrack track, int first, int last, int midi)
    {
        if (first < 0) return 0;
        var sum = 0.0;
        for (var f = first; f <= last; f++) sum += track.Level(f, midi) + track.Level(f, midi + 12) + track.Level(f, midi + 19);
        return sum / (last - first + 1);
    }
}
