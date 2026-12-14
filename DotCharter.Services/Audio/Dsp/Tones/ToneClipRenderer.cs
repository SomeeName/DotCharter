using DotCharter.Services.Ai.Match;
using DotCharter.Services.Export.Audio;
using DotCharter.Tone.Audio.Dsp.RsToneConversion;
using DotCharter.Tone.Audio.Reamp;

namespace DotCharter.Services.Audio.Dsp.Tones;

/// <summary>Where a tone clip's input came from.</summary>
public enum ToneClipSourceKind
{
    /// <summary>A DI recording (a dry guitar signal) the caller named.</summary>
    Di,

    /// <summary>The stock riff (<see cref="ToneClipSignal" />): there was no DI recording to play.</summary>
    Stock,

    /// <summary>The chart's own notes of a bar range, played by the plucked-string synth (<see cref="ToneClipSignal" />).</summary>
    Chart
}

/// <summary>The dry input every version of a tone clip is rendered from: mono samples at their own rate.</summary>
public sealed record ToneClipSource(ToneClipSourceKind Kind, float[] Mono, int SampleRate, string Description)
{
    /// <summary>The stock riff, <paramref name="seconds" /> long.</summary>
    public static ToneClipSource Stock(double seconds) => new(ToneClipSourceKind.Stock, ToneClipSignal.Riff(seconds), ToneClipSignal.SampleRate,
        "no DI recording was given, so the stock riff was used (an E-minor power-chord riff made in code at DI level)");

    /// <summary>
    ///     The stock plucked-string synth playing the chart's own notes of a bar range (<see cref="ToneClipChartNotes" />):
    ///     the clip is as long as the bars and every note starts where the chart has it.
    /// </summary>
    public static ToneClipSource FromChart(ToneClipChartRange range, string description) =>
        new(ToneClipSourceKind.Chart, ToneClipSignal.FromNotes(range.Notes, range.Seconds), ToneClipSignal.SampleRate, description);

    /// <summary>
    ///     <paramref name="seconds" /> of the DI recording at <paramref name="path" />, from <paramref name="fromMs" />,
    ///     decoded to mono by the engine's file decoder (a file read, not the audio device). Throws
    ///     <see cref="InvalidDataException" /> for a file the decoder cannot read or a start past its end.
    /// </summary>
    public static ToneClipSource FromDi(string path, double fromMs, double seconds)
    {
        var (mono, rate) = DiTakeLibrary.LoadMono(path);
        var start = (int)Math.Round(Math.Max(0, fromMs) / 1000 * rate);
        if (start >= mono.Length) throw new InvalidDataException($"'{Path.GetFileName(path)}' ends before {fromMs:0} ms.");
        var length = Math.Min(mono.Length - start, (int)Math.Round(seconds * rate));
        return new ToneClipSource(ToneClipSourceKind.Di, mono.AsSpan(start, length).ToArray(), rate,
            $"the DI recording '{Path.GetFileName(path)}' from {Math.Max(0, fromMs):0} ms");
    }
}

/// <summary>One tone version to render: a label for the file name and the answer, and the rig it converts to.</summary>
public sealed record ToneClipVersion(string Label, DcRigPreset Rig);

/// <summary>One written clip: its label, the WAV file and its summary.</summary>
public sealed record ToneClip(string Label, string Path, ToneClipSummary Summary);

/// <summary>
///     Renders a short clip through one or more tone versions to WAV files, with a <see cref="ToneClipSummary" /> each.
///     <para>
///         <b>Offline only.</b> Every render goes through <see cref="IOfflineRigHost" />, the device-less engine the
///         tone loudness meter and the AI matcher use; it never touches the live audio device or the live rig, so
///         nothing plays aloud and playback is not disturbed.
///     </para>
///     <para>
///         Like the loudness meter, each version starts from silence: a drain through an empty rig first (a removed
///         reverb or delay can ring on in the host), then a quarter second of silence before the clip, left out of the
///         file, while the fresh chain fades in.
///     </para>
///     <para>
///         Files are 16-bit stereo WAV at the input's rate, named <c>&lt;baseName&gt; &lt;label&gt;.wav</c>, and
///         replace a file of the same name. The dry input is written too, as the <c>input</c> clip.
///     </para>
/// </summary>
public sealed class ToneClipRenderer(IOfflineRigHost host)
{
    /// <summary>The label of the dry input's file.</summary>
    public const string InputLabel = "input";

    private const int DrainChunks = 120;
    private const float SilentLinear = 1e-6f;

    private readonly IOfflineRigHost _host = host ?? throw new ArgumentNullException(nameof(host));

    /// <summary>
    ///     Writes the dry input and one clip per version into <paramref name="folder" /> (created if missing). Throws
    ///     <see cref="InvalidOperationException" /> when the offline engine is not available here.
    /// </summary>
    public IReadOnlyList<ToneClip> Render(ToneClipSource source, IReadOnlyList<ToneClipVersion> versions, string folder, string baseName)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(versions);
        if (!_host.IsAvailable) throw new InvalidOperationException("the offline tone renderer is not available here: " + _host.Describe());
        Directory.CreateDirectory(folder);

        var clips = new List<ToneClip> { Write(folder, baseName, InputLabel, source.Mono, source.Mono, source.SampleRate) };
        foreach (var version in versions)
        {
            var (left, right) = RenderSamples(source, version.Rig);
            clips.Add(Write(folder, baseName, version.Label, left, right, source.SampleRate));
        }

        return clips;
    }

    /// <summary>
    ///     Renders <paramref name="source" /> through <paramref name="rig" /> in memory and returns the middle of the two
    ///     channels; writes no file. Throws <see cref="InvalidOperationException" /> when the offline engine is not
    ///     available here.
    /// </summary>
    public float[] RenderMono(ToneClipSource source, DcRigPreset rig)
    {
        var (left, right) = RenderSamples(source, rig);
        for (var i = 0; i < left.Length; i++) left[i] = 0.5f * (left[i] + right[i]);
        return left;
    }

    /// <summary>
    ///     Renders <paramref name="source" /> through <paramref name="rig" /> from silence, as <see cref="Render" /> does,
    ///     and hands back both channels without writing a file: the drain, then a quarter second of silence before the
    ///     clip, left out of the result. Throws <see cref="InvalidOperationException" /> when the offline engine is not
    ///     available here.
    /// </summary>
    public (float[] Left, float[] Right) RenderSamples(ToneClipSource source, DcRigPreset rig)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(rig);
        if (!_host.IsAvailable) throw new InvalidOperationException("the offline tone renderer is not available here: " + _host.Describe());
        var preRoll = source.SampleRate / 4;
        Drain(source.SampleRate);
        var left = new float[preRoll + source.Mono.Length];
        source.Mono.CopyTo(left.AsSpan(preRoll));
        var right = (float[])left.Clone();
        _host.Render(rig, left, right, source.SampleRate);
        return (Clean(left.AsSpan(preRoll)), Clean(right.AsSpan(preRoll)));
    }

    private static ToneClip Write(string folder, string baseName, string label, float[] left, float[] right, int rate)
    {
        var path = System.IO.Path.Combine(folder, SafeFileName.Make($"{baseName} {label}") + ".wav");
        var samples = new short[left.Length * 2];
        for (var i = 0; i < left.Length; i++)
        {
            samples[2 * i] = ToPcm(left[i]);
            samples[2 * i + 1] = ToPcm(right[i]);
        }

        PcmAudioLoader.WriteWav(path, new PcmAudio(samples, 2, rate));
        return new ToneClip(label, path, ToneClipSummary.Measure(left, right, rate));
    }

    private static short ToPcm(float value) => (short)Math.Round(Math.Clamp(value, -1f, 1f) * short.MaxValue);

    private static float[] Clean(ReadOnlySpan<float> wet)
    {
        var copy = wet.ToArray();
        for (var i = 0; i < copy.Length; i++)
        {
            if (!float.IsFinite(copy[i])) copy[i] = 0f;
        }

        return copy;
    }

    // Silence through an empty rig until whatever an earlier render left ringing has died away (at most 30 s).
    private void Drain(int rate)
    {
        var empty = new DcRigPreset([]);
        var chunk = rate / 4;
        var l = new float[chunk];
        var r = new float[chunk];
        for (var i = 0; i < DrainChunks; i++)
        {
            Array.Clear(l);
            Array.Clear(r);
            _host.Render(empty, l, r, rate);
            var peak = 0f;
            foreach (var v in l) peak = MathF.Max(peak, MathF.Abs(v));
            if (peak < SilentLinear) return;
        }
    }
}
