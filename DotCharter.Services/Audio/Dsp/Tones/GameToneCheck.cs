using System.Globalization;
using DotCharter.Tone.Audio.Dsp.RsToneConversion;
using DotCharter.Tone.Audio.Dsp.Tones;
using DotCharter.Tone.Audio.Tonelab;

namespace DotCharter.Services.Audio.Dsp.Tones;

/// <summary>
///     The game's recording of one tone: the samples and their measures, or why there are none. The measures cover the
///     samples from <see cref="MeasuredFrom" /> on, where the requested tone had switched in (<see cref="GameToneSwitch" />).
/// </summary>
public sealed record GameToneTake(float[]? Samples, int SampleRate, ToneSoundMeasures? Measures, string? Refusal, string Detail = "", int MeasuredFrom = 0);

/// <summary>
///     A tone heard in the running game and measured, and compared with DotCharter's own render of it.
///     <para>
///         The game side is <see cref="IGameToneRenderer" /> only: the tone goes to the game the way the in-game preview
///         sends it (<c>tone apply-file</c>), the clip goes through the game's audio exchange offline, and the game's
///         own tone goes back afterwards. It attaches to a game that is already running and never starts one, but it waits
///         for a game that is starting or that restarts itself after a failed tone load (up to <see cref="RestartWait" />),
///         and plays the clip once more after such a restart.
///     </para>
///     <para>
///         Only the part of the take where the requested tone plays is measured: a stretch at the start that still follows
///         the game's quiet, unprocessed path is left out (<see cref="GameToneSwitch" />). A take that never leaves that path
///         is <see cref="GameRenderRefusals.ToneNotHeard" />, and one with less than <see cref="MinMeasured" /> of the clip
///         left after the switch is <see cref="GameRenderRefusals.ToneHeardTooLate" />: no numbers for a tone that was not
///         heard long enough.
///     </para>
///     <para>
///         The DotCharter side is <see cref="ToneClipRenderer" /> on the device-less offline engine, once with the whole
///         tone and once per pedal or rack left out, so the comparison can say which piece explains a difference. The
///         amp and the cabinet are never left out: a tone cannot do without them.
///     </para>
/// </summary>
public sealed class GameToneCheck(IGameToneRenderer game, TimeSpan? restartWait = null)
{
    /// <summary>How long a call waits for a game that is starting or restarting before it gives up.</summary>
    public static readonly TimeSpan RestartWait = TimeSpan.FromMinutes(2);

    /// <summary>How much of the clip must be left after a late switch for the take to be measured.</summary>
    public static readonly TimeSpan MinMeasured = TimeSpan.FromSeconds(1);

    private readonly IGameToneRenderer _game = game ?? throw new ArgumentNullException(nameof(game));
    private readonly TimeSpan _restartWait = restartWait ?? RestartWait;

    /// <summary>The rate the clip must be at: the game's.</summary>
    public int SampleRate => _game.SampleRate;

    /// <summary>Sends <paramref name="tone" /> to the game, plays <paramref name="source" /> through it and measures what comes back.</summary>
    public async Task<GameToneTake> RecordAsync(RsTone tone, ToneClipSource source, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(tone);
        ArgumentNullException.ThrowIfNull(source);
        if (source.SampleRate != _game.SampleRate)
            throw new ArgumentException($"the clip is at {source.SampleRate} Hz; the game takes {_game.SampleRate} Hz", nameof(source));
        var availability = await _game.ConnectAsync(ct).ConfigureAwait(false);
        if (availability.Refusal == GameRenderRefusals.NotReady) availability = await _game.WaitUntilReadyAsync(_restartWait, ct).ConfigureAwait(false);
        if (availability.Refusal is { } refusal) return new GameToneTake(null, _game.SampleRate, null, refusal);
        var result = (await _game.RenderAsync(source.Mono, [tone], ct).ConfigureAwait(false)).Single();
        // A failed load makes the session restart the game: ride that out once and play the clip again.
        var lost = result.Samples is null &&
                   result.Refusal is GameRenderRefusals.ToneNotLoaded or GameRenderRefusals.NotReady or GameRenderRefusals.Stalled or GameRenderRefusals.NoAudioRing;
        if (lost && (await _game.WaitUntilReadyAsync(_restartWait, ct).ConfigureAwait(false)).CanRender)
            result = (await _game.RenderAsync(source.Mono, [tone], ct).ConfigureAwait(false)).Single();
        return result.Samples is { } samples
            ? Measure(samples, source.Mono, _game.SampleRate)
            : new GameToneTake(null, _game.SampleRate, null, result.Refusal ?? GameRenderRefusals.Stalled, result.Detail);
    }

    /// <summary>Measures <paramref name="samples" /> from where the requested tone switched in, or refuses a take that has too little of it.</summary>
    public static GameToneTake Measure(float[] samples, float[] dry, int sampleRate)
    {
        ArgumentNullException.ThrowIfNull(samples);
        ArgumentNullException.ThrowIfNull(dry);
        if (GameToneSwitch.Find(dry, samples, sampleRate) is not { } from)
        {
            return new GameToneTake(null, sampleRate, null, GameRenderRefusals.ToneNotHeard,
                $"the whole {Seconds(dry.Length, sampleRate)} s followed the game's quiet path");
        }

        var left = dry.Length - from;
        if (from > 0 && left < MinMeasured.TotalSeconds * sampleRate)
        {
            return new GameToneTake(null, sampleRate, null, GameRenderRefusals.ToneHeardTooLate,
                $"the tone switched in after {Seconds(from, sampleRate)} s, leaving {Seconds(Math.Max(0, left), sampleRate)} s of the clip");
        }

        var tone = samples.AsSpan(from);
        return new GameToneTake(samples, sampleRate, ToneSoundMeasures.Measure(tone, tone, sampleRate, dry.AsSpan(from)), null, MeasuredFrom: from);
    }

    private static string Seconds(int samples, int sampleRate) => (samples / (double)sampleRate).ToString("0.0", CultureInfo.InvariantCulture);

    /// <summary>
    ///     Renders <paramref name="source" /> through DotCharter's rig for <paramref name="tone" />, whole and with each
    ///     pedal or rack left out, and compares each render with the game's <paramref name="take" />. The source is padded
    ///     with silence to the take's length, so the game's tail and DotCharter's are measured over the same time, and both
    ///     from the take's <see cref="GameToneTake.MeasuredFrom" />.
    /// </summary>
    public static GameToneComparison CompareWithRig(ToneClipRenderer renderer, RsTone tone, ToneClipSource source, GameToneTake take)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentNullException.ThrowIfNull(tone);
        ArgumentNullException.ThrowIfNull(source);
        if (take.Samples is not { } samples || take.Measures is not { } game) throw new ArgumentException("the take has no recording", nameof(take));
        var mono = new float[Math.Max(source.Mono.Length, samples.Length)];
        source.Mono.CopyTo(mono, 0);
        var padded = source with { Mono = mono };
        var converter = new RsToneConverter();
        ToneSoundMeasures Measure(RsTone t)
        {
            var (left, right) = renderer.RenderSamples(padded, converter.ConvertFilled(t, out _));
            var from = Math.Min(take.MeasuredFrom, left.Length);
            return ToneSoundMeasures.Measure(left.AsSpan(from), right.AsSpan(from), padded.SampleRate, padded.Mono.AsSpan(Math.Min(from, mono.Length)));
        }

        var whole = Measure(tone);
        var without = PiecesLeftOut(tone).Select(p => new ToneGearPieceFit(p.Piece, Measure(p.Without))).ToList();
        return GameToneComparison.Compare(whole, game, without);
    }

    /// <summary>Each pedal and rack of <paramref name="tone" />, named by slot and gear key, and the tone without it.</summary>
    public static IEnumerable<(string Piece, RsTone Without)> PiecesLeftOut(RsTone tone)
    {
        ArgumentNullException.ThrowIfNull(tone);
        foreach (var p in tone.PrePedals) yield return (Name(p), tone with { PrePedals = [.. tone.PrePedals.Where(x => !ReferenceEquals(x, p))] });
        foreach (var p in tone.Racks) yield return (Name(p), tone with { Racks = [.. tone.Racks.Where(x => !ReferenceEquals(x, p))] });
        foreach (var p in tone.PostPedals) yield return (Name(p), tone with { PostPedals = [.. tone.PostPedals.Where(x => !ReferenceEquals(x, p))] });
    }

    private static string Name(RsPedal pedal) => $"{pedal.Role} {pedal.SlotIndex}: {pedal.GearKey}";
}
