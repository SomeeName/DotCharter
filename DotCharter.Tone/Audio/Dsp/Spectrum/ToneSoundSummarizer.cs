using DotCharter.Tone.Audio.Dsp.Loudness;
using DotCharter.Tone.Audio.Dsp.RsToneConversion;
using static DotCharter.Tone.Audio.Dsp.RsToneConversion.DcRigTargetCatalog;

namespace DotCharter.Tone.Audio.Dsp.Spectrum;

/// <summary>
///     Builds a <see cref="ToneSoundSummary" /> by rendering test signals through the chain OFFLINE
///     (<see cref="IOfflineToneRenderer" />, never the live engine), so the answer is what the units really do, not
///     a guess from their knobs.
///     <list type="bullet">
///         <item><b>EQ curve:</b> white noise through the chain without its modulation and echo units, its spectrum
///         divided by the input's, per third-octave band. A drive stage is memoryless enough that white noise stays
///         white through it, so the curve is the amp, cab and EQ shaping even on a driven tone.</item>
///         <item><b>Drive:</b> a pure 223 Hz tone through each prefix of that chain; a unit counts as a drive stage
///         when it turns at least <see cref="MinDrivePercent" /> percentage points more of the tone into harmonics.</item>
///         <item><b>Gain:</b> the calibration phrase through the whole rig, loudness out minus loudness in.</item>
///         <item><b>Modulation and echo:</b> read from the units' knobs (the only part not measured: an LFO's depth
///         or a delay's mix has no steady reading on a short render).</item>
///     </list>
///     Analysis of renders only: nothing here runs in the engine or on the audio thread.
/// </summary>
public static class ToneSoundSummarizer
{
    /// <summary>The fewest harmonic percentage points a unit must add to count as a drive stage.</summary>
    public const double MinDrivePercent = 2;

    /// <summary>The lowest and highest band centre the curve reports (Hz).</summary>
    public const double CurveMinHz = 40;

    public const double CurveMaxHz = 16_000;

    private const int SampleRate = CalibrationPhrase.SampleRate;
    private const int Bands = 30; // third octaves, 20 Hz to 20 kHz
    private const int PreRoll = SampleRate / 4; // the rebuilt chain fades in over 10 ms and leaks the dry input meanwhile
    private const int NoiseSamples = 2 * SampleRate;
    private const float NoisePeak = 0.0866f; // uniform, so about -26 dBFS RMS
    private const int SineBin = 19; // on an FFT bin of MagnitudeSpectrum's frame: 19 x 48000 / 4096 = 222.7 Hz
    private const int SineSamples = SampleRate;
    private const float SinePeak = CalibrationPhrase.PeakLinear;
    private const int FundamentalHalfWidth = 3; // the Hann window's main lobe, with a bin to spare
    private const int DrainChunk = SampleRate / 4;
    private const int MaxDrainChunks = 120;

    private static readonly HashSet<string> ModulationTypes = new(StringComparer.Ordinal)
    {
        Tremolo, Chorus, Flanger, Phaser, Vibrato, Rotary, UniVibe, HarmTremolo, Dimension, Doubler, TzFlanger, Barberpole,
        AutoPan, Ensemble, FreqShift, Detune
    };

    private static readonly HashSet<string> EchoTypes = new(StringComparer.Ordinal)
    {
        Delay, TapeDelay, ReverseDelay, Slapback, Multitap, DuckDelay, BbdDelay, RhythmDelay, Reverb, PlateReverb,
        SpringReverb, Shimmer, HallReverb, ConvReverb, GatedReverb, ReverseReverb
    };

    /// <summary>True for a modulation unit (chorus, tremolo, phaser and the like).</summary>
    public static bool IsModulation(string moduleTypeId) => ModulationTypes.Contains(moduleTypeId);

    /// <summary>True for a delay or a reverb.</summary>
    public static bool IsEcho(string moduleTypeId) => EchoTypes.Contains(moduleTypeId);

    /// <summary>The summary of <paramref name="rig" />, or null when a render failed or the renderer is unavailable
    /// (never a summary of silence).</summary>
    public static ToneSoundSummary? Summarize(DcRigPreset rig, IOfflineToneRenderer renderer)
    {
        ArgumentNullException.ThrowIfNull(rig);
        ArgumentNullException.ThrowIfNull(renderer);
        if (!Drain(renderer)) return null;

        var modules = rig.Modules;
        var shaping = Enumerable.Range(0, modules.Count)
            .Where(i => !modules[i].Bypassed && !IsModulation(modules[i].ModuleTypeId) && !IsEcho(modules[i].ModuleTypeId))
            .ToList();

        var curve = MeasureCurve(renderer, [.. shaping.Select(i => modules[i])]);
        if (curve is null) return null;

        var drive = new List<ToneDriveStage>();
        var sine = Sine();
        var chainPercent = 0.0;
        var levelIn = RmsDb(sine);
        for (var n = 1; n <= shaping.Count; n++)
        {
            var index = shaping[n - 1];
            var prefix = Render(renderer, [.. shaping.Take(n).Select(i => modules[i])], sine);
            // The unit ALONE, fed a tone at the level it gets in the chain: a filter after a drive reshapes the
            // harmonics already there but makes none, so only a unit that bends the waveform itself counts.
            var alone = Render(renderer, [modules[index]], Scaled(sine, levelIn - RmsDb(sine)));
            if (prefix is null || alone is null) return null;
            var levelOut = RmsDb(prefix);
            var percent = HarmonicsPercent(alone);
            if (percent >= MinDrivePercent)
                drive.Add(new ToneDriveStage(index, modules[index].ModuleTypeId, Math.Round(percent, 1), Math.Round(levelOut - levelIn, 1)));
            chainPercent = HarmonicsPercent(prefix);
            levelIn = levelOut;
        }

        var phrase = CalibrationPhrase.Samples;
        var wet = Render(renderer, rig, phrase);
        if (wet is null) return null;
        var gain = IntegratedLoudness.Measure(wet, SampleRate) - IntegratedLoudness.Measure(phrase, SampleRate);

        return new ToneSoundSummary(curve, double.IsFinite(gain) ? Math.Round(gain, 1) : -120, drive, Math.Round(chainPercent, 1),
            Effects(modules, IsModulation), Effects(modules, IsEcho));
    }

    private static List<ToneEqPoint>? MeasureCurve(IOfflineToneRenderer renderer, IReadOnlyList<DcRigModule> chain)
    {
        var noise = Noise();
        var output = Render(renderer, chain, noise);
        if (output is null) return null;
        var input = MagnitudeSpectrum.Compute(noise, SampleRate, Bands);
        var wet = MagnitudeSpectrum.Compute(output, SampleRate, Bands);
        var points = new List<ToneEqPoint>();
        for (var b = 0; b < Bands; b++)
        {
            var centre = Math.Sqrt(MagnitudeSpectrum.BandEdgeHz(b, Bands) * MagnitudeSpectrum.BandEdgeHz(b + 1, Bands));
            if (centre is < CurveMinHz or > CurveMaxHz) continue;
            points.Add(new ToneEqPoint(Math.Round(centre), wet[b] - input[b]));
        }

        var median = points.Select(p => p.Db).Order().ElementAt(points.Count / 2);
        return [.. points.Select(p => p with { Db = Math.Round(p.Db - median, 1) })];
    }

    private static List<ToneEffectSummary> Effects(IReadOnlyList<DcRigModule> modules, Func<string, bool> kind)
    {
        var list = new List<ToneEffectSummary>();
        for (var i = 0; i < modules.Count; i++)
        {
            var m = modules[i];
            if (m.Bypassed || !kind(m.ModuleTypeId)) continue;
            list.Add(new ToneEffectSummary(i, m.ModuleTypeId,
                Scaled(m, id => id.StartsWith("depth", StringComparison.Ordinal) || id == "intensity"),
                Scaled(m, id => id is "mix" or "wet" or "blend"),
                Raw(m, "rateHz"), Raw(m, "timeMs")));
        }

        return list;
    }

    private static double? Scaled(DcRigModule m, Func<string, bool> match)
    {
        var (id, value) = m.Params.FirstOrDefault(p => match(p.Key));
        if (id is null) return null;
        var unit = TryGetParam(m.ModuleTypeId, id, out var spec) && spec.Max > spec.Min ? (value - spec.Min) / (spec.Max - spec.Min) : value;
        return Math.Round(Math.Clamp(unit, 0, 1), 2);
    }

    private static double? Raw(DcRigModule m, string id) => m.Params.TryGetValue(id, out var v) ? Math.Round(v, 2) : null;

    private static float[]? Render(IOfflineToneRenderer renderer, IReadOnlyList<DcRigModule> chain, ReadOnlySpan<float> input)
        => Render(renderer, new DcRigPreset(chain), input);

    private static float[]? Render(IOfflineToneRenderer renderer, DcRigPreset rig, ReadOnlySpan<float> input)
    {
        var left = new float[PreRoll + input.Length];
        input.CopyTo(left.AsSpan(PreRoll));
        if (rig.Modules.Count == 0) return left[PreRoll..];
        var right = (float[])left.Clone();
        if (!renderer.TryRender(rig, left, right, SampleRate)) return null;
        var wet = left[PreRoll..];
        for (var i = 0; i < wet.Length; i++)
        {
            if (!float.IsFinite(wet[i])) wet[i] = 0f;
        }

        return wet;
    }

    /// <summary>Silence through an empty rig until whatever an earlier render left ringing has died away (see
    /// <c>RenderedToneLoudnessMeter</c>). False when the renderer refuses.</summary>
    private static bool Drain(IOfflineToneRenderer renderer)
    {
        var empty = new DcRigPreset([]);
        for (var i = 0; i < MaxDrainChunks; i++)
        {
            var l = new float[DrainChunk];
            var r = new float[DrainChunk];
            if (!renderer.TryRender(empty, l, r, SampleRate)) return false;
            if (l.All(v => MathF.Abs(v) < 1e-6f)) return true;
        }

        return true;
    }

    private static float[] Noise()
    {
        var samples = new float[NoiseSamples];
        var state = 0x2545F491u;
        for (var i = 0; i < samples.Length; i++)
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            samples[i] = NoisePeak * (2f * (state / (float)uint.MaxValue) - 1f);
        }

        return samples;
    }

    private static float[] Scaled(float[] samples, double gainDb)
    {
        var gain = (float)DotCharter.Core.Signal.DbMath.FromDb(gainDb);
        return [.. samples.Select(v => v * gain)];
    }

    private static float[] Sine()
    {
        var hz = SineBin * (double)SampleRate / MagnitudeSpectrum.FrameSize;
        var samples = new float[SineSamples];
        for (var i = 0; i < samples.Length; i++) samples[i] = SinePeak * (float)Math.Sin(2 * Math.PI * hz * i / SampleRate);
        return samples;
    }

    /// <summary>How much of <paramref name="samples" />' power lies outside the test tone's own bins, 0 to 100.</summary>
    internal static double HarmonicsPercent(ReadOnlySpan<float> samples)
    {
        var power = MagnitudeSpectrum.PowerBins(samples);
        double total = 0, fundamental = 0;
        for (var k = 1; k < power.Length; k++)
        {
            total += power[k];
            if (Math.Abs(k - SineBin) <= FundamentalHalfWidth) fundamental += power[k];
        }

        return total <= 0 ? 0 : 100 * (total - fundamental) / total;
    }

    private static double RmsDb(ReadOnlySpan<float> samples)
    {
        var sum = 0.0;
        foreach (var v in samples) sum += v * (double)v;
        return sum <= 0 ? -120 : 10 * Math.Log10(sum / samples.Length);
    }
}
