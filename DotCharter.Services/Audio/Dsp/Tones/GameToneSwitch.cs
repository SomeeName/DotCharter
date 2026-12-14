namespace DotCharter.Services.Audio.Dsp.Tones;

/// <summary>
///     Where in a game take the requested tone starts.
///     <para>
///         Before the game switches a tone in, it plays the clip through a quiet path that does nothing but turn it down:
///         two real takes (the stock riff, <c>GameToneSwitchTests</c>) followed the dry clip at a steady
///         <see cref="QuietPathGainDb" /> (within half a dB, 100 ms by 100 ms) and read a drive of about 0.06, and that
///         stretch was sample for sample the same in both takes. So the take and the dry clip are cut into
///         <see cref="WindowSeconds" /> windows, and the take is on the quiet path while each window's level against the dry
///         clip stays within <see cref="ToleranceDb" /> of it. The first window that leaves that band is the switch, and the tone
///         is taken from the window after it, so a crossfade inside the switch window is left out too. Windows
///         where the dry clip is silent tell nothing and are passed over.
///     </para>
///     <para>
///         A tone that happens to sit at the same level is told apart by its drive: a stretch that reads
///         <see cref="QuietPathMaxDrive" /> or more (<see cref="ToneDriveMeter" />) is not the quiet path, even the project's
///         clean tone read 0.27 there. A level-matched tone that is fully linear would still be taken for the quiet path.
///     </para>
/// </summary>
public static class GameToneSwitch
{
    /// <summary>The quiet path's level against the dry clip, in dB (measured on the real takes: -12.1 to -12.6).</summary>
    public const double QuietPathGainDb = -12.3;

    /// <summary>How far a window's level may stray from <see cref="QuietPathGainDb" /> and still be on the quiet path.</summary>
    public const double ToleranceDb = 2.5;

    /// <summary>A stretch at the quiet path's level that reads this drive or more is a tone, not the quiet path.</summary>
    public const double QuietPathMaxDrive = 0.15;

    /// <summary>The window, in seconds.</summary>
    public const double WindowSeconds = 0.1;

    // A dry window below this RMS (-60 dBFS) is silence: its level against the take says nothing.
    private const double SilentRms = 1e-3;

    /// <summary>
    ///     The first sample of <paramref name="take" /> that is the requested tone (0 when the take starts on it), or null when
    ///     the take never leaves the quiet path. <paramref name="dry" /> is the clip that went in, starting at the same time.
    /// </summary>
    public static int? Find(ReadOnlySpan<float> dry, ReadOnlySpan<float> take, int sampleRate)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
        var window = (int)(WindowSeconds * sampleRate);
        var length = Math.Min(dry.Length, take.Length);
        int? switchAt = null;
        var quietWindows = 0;
        for (var start = 0; start + window <= length; start += window)
        {
            var dryRms = Rms(dry.Slice(start, window));
            if (dryRms < SilentRms) continue;
            var gainDb = DbMath.ToDb(Rms(take.Slice(start, window)) / dryRms, -240);
            if (Math.Abs(gainDb - QuietPathGainDb) <= ToleranceDb)
            {
                quietWindows++;
                continue;
            }

            switchAt = start;
            break;
        }

        // Not one window on the quiet path (or a silent clip, which tells nothing): the take starts on the tone.
        if (quietWindows == 0) return 0;
        var quiet = switchAt ?? length;
        // A stretch at the quiet path's level that is driven is the tone itself.
        if (ToneDriveMeter.Measure(dry[..quiet], take[..quiet], sampleRate) >= QuietPathMaxDrive) return 0;
        return switchAt + window;
    }

    private static double Rms(ReadOnlySpan<float> x)
    {
        double sum = 0;
        foreach (var v in x) sum += (double)v * v;
        return Math.Sqrt(sum / x.Length);
    }
}
