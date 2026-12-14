namespace DotCharter.Services.Audio.Dsp.Tones;

/// <summary>
///     The stock riff a tone clip plays when there is no DI recording to play: a short E-minor power-chord riff,
///     made in code with plucked-string synthesis (Karplus-Strong), so no audio asset ships with it. The same call
///     always gives the same samples, so two tone versions are always heard on exactly the same input. It peaks at
///     <see cref="PeakLevel" />, about where a guitar's DI signal sits.
/// </summary>
public static class ToneClipSignal
{
    /// <summary>The rate the riff is made at.</summary>
    public const int SampleRate = 48_000;

    /// <summary>The riff's peak, linear (about -9 dBFS, a typical DI level).</summary>
    public const float PeakLevel = 0.35f;

    private const double StepSeconds = 0.25; // eighth notes at 120 BPM
    private const float Damping = 0.996f;
    private const float PickSoftness = 0.25f;
    private const float PickupCutoffHz = 3000f;
    private const double MinRingSeconds = 0.5;

    // One bar of eighth notes, as MIDI notes sounding together: E5, E5, G5, A5, then single notes up and back.
    private static readonly int[][] Pattern =
    [
        [40, 47, 52], [40, 47, 52], [43, 50, 55], [45, 52, 57],
        [40], [43], [45], [47]
    ];

    /// <summary>The riff, mono, <paramref name="seconds" /> long (the bar repeats).</summary>
    public static float[] Riff(double seconds)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(seconds);
        var length = (int)Math.Round(seconds * SampleRate);
        var output = new float[length];
        var random = new Random(1384);
        var step = (int)(StepSeconds * SampleRate);
        for (int start = 0, index = 0; start < length; start += step, index++)
        {
            var chord = Pattern[index % Pattern.Length];
            var ring = Math.Min(length - start, step * 2);
            foreach (var note in chord) Pluck(output, start, ring, note, random);
        }

        return Finish(output);
    }

    /// <summary>
    ///     The same pluck synthesis played from a chart: each note sounds at its onset (milliseconds from the clip's start)
    ///     and rings for its own length, at least half a second. The clip is <paramref name="seconds" /> long.
    /// </summary>
    public static float[] FromNotes(IReadOnlyList<ToneClipNote> notes, double seconds)
    {
        ArgumentNullException.ThrowIfNull(notes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(seconds);
        var length = (int)Math.Round(seconds * SampleRate);
        var output = new float[length];
        var random = new Random(1384);
        foreach (var note in notes)
        {
            var start = (int)Math.Round(note.OnsetMs / 1000 * SampleRate);
            if (start < 0 || start >= length) continue;
            var ring = (int)Math.Round(Math.Max(MinRingSeconds, note.RingMs / 1000) * SampleRate);
            Pluck(output, start, Math.Min(length - start, ring), note.Midi, random);
        }

        return Finish(output);
    }

    // The pickup and the cable roll the top end off; one gentle low-pass stands in for both. Then the peak is set.
    private static float[] Finish(float[] output)
    {
        var k = 1f - MathF.Exp(-2f * MathF.PI * PickupCutoffHz / SampleRate);
        var state = 0f;
        for (var i = 0; i < output.Length; i++) output[i] = state += k * (output[i] - state);

        var peak = 0f;
        foreach (var v in output) peak = MathF.Max(peak, MathF.Abs(v));
        if (peak > 0)
        {
            var scale = PeakLevel / peak;
            for (var i = 0; i < output.Length; i++) output[i] *= scale;
        }

        return output;
    }

    // Adds one plucked string: a noise burst in a delay line one period long, averaged and damped on each pass.
    private static void Pluck(float[] output, int start, int length, int midiNote, Random random)
    {
        var hz = 440.0 * Math.Pow(2, (midiNote - 69) / 12.0);
        var period = Math.Max(2, (int)Math.Round(SampleRate / hz));
        var line = new float[period];
        // A soft pick: the burst is smoothed twice, so the string starts mellow, as a guitar's DI does.
        var soft = 0f;
        var softer = 0f;
        for (var i = 0; i < period; i++)
        {
            soft += PickSoftness * ((float)(random.NextDouble() * 2 - 1) - soft);
            softer += PickSoftness * (soft - softer);
            line[i] = softer;
        }

        for (var i = 0; i < length; i++)
        {
            var at = i % period;
            var next = line[(at + 1) % period];
            var value = line[at];
            output[start + i] += value;
            line[at] = Damping * 0.5f * (value + next);
        }
    }
}
