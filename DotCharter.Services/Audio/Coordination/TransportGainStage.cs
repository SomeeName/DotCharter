using DotCharter.Tone.Audio.ChartSynth;

namespace DotCharter.Services.Audio.Coordination;

/// <summary>What a level setter does with an incoming slider value after snapping it.</summary>
public enum LevelSnap
{
    /// <summary>Same value: nothing to do.</summary>
    Unchanged,

    /// <summary>A new value: store it, apply it, announce it.</summary>
    Changed,

    /// <summary>
    ///     Same value once snapped, but the incoming one was off the grid: re-announce so a
    ///     slider that produced an off-grid value is pulled back onto it.
    /// </summary>
    Renotify
}

/// <summary>The editor mixer's levels and its solo/mute matrix, as one value.</summary>
public readonly record struct TransportMix(
    double Master, bool MasterMuted,
    double Song, bool SongMuted, bool SongSoloed,
    double Input, bool InputMuted, bool InputSoloed,
    double ChartSound, bool ChartSoundMuted, bool ChartSoundSoloed)
{
    /// <summary>
    ///     Any channel soloed ⇒ every channel that is NOT soloed is silent,
    ///     whatever its mute flag says. One
    ///     definition, because the tone preview asks the same question the mix
    ///     itself answers — a second copy is how the two come apart.
    /// </summary>
    public bool AnySoloed => SongSoloed || InputSoloed || ChartSoundSoloed;

    public double EffectiveSong => Silenced(SongMuted, SongSoloed) ? 0 : Song;

    public double EffectiveInput => Silenced(InputMuted, InputSoloed) ? 0 : Input;

    public double EffectiveChartSound => Silenced(ChartSoundMuted, ChartSoundSoloed) ? 0.0 : ChartSound;

    public double EffectiveMaster => MasterMuted ? 0 : Master;

    private bool Silenced(bool muted, bool soloed) => muted || (AnySoloed && !soloed);
}

/// <summary>
///     Gain staging of the editor transport: puts a <see cref="TransportMix" /> on the
///     audio service (master, song, input, the VST instrument and the chart synth), and
///     the snapping rule every level setter shares. While the Rocksmith mix is on, the
///     game's balance REPLACES the user's mix here (<see cref="RocksmithMixState.Resolve" />);
///     the user's mix itself is never changed.
/// </summary>
public sealed class TransportGainStage(IAudioPlaybackService audioService, RocksmithMixState? rocksmithMix = null)
{
    /// <summary>Applies the whole mix; <paramref name="hasInstrumentVst" /> says a VST instrument is loaded.</summary>
    public void Apply(in TransportMix userMix, bool hasInstrumentVst)
    {
        var mix = Resolve(userMix);
        var effMidi = mix.EffectiveChartSound;

        audioService.Volume = mix.EffectiveMaster;
        audioService.SongVolume = mix.EffectiveSong;
        audioService.InputVolume = mix.EffectiveInput;
        ApplyInstrumentVolume(effMidi, hasInstrumentVst);
        // Keep the full request for the engine's post-rig boost and rebuild replay.
        if (audioService is IChartSynthEngine synth) synth.ChartSynthGain = (float)effMidi;
    }

    /// <summary>The mix that plays: <paramref name="userMix" />, or the game's balance while the Rocksmith mix is on.</summary>
    public TransportMix Resolve(in TransportMix userMix) => rocksmithMix is null ? userMix : rocksmithMix.Resolve(userMix);

    /// <summary>The VST instrument's level for a chart-sound gain.</summary>
    public void ApplyInstrumentVolume(double gain, bool hasInstrumentVst)
    {
        // The plugin can still be attached after MIDI Out is switched off.
        // Keep its legacy input level without boosting the seat's live guitar.
        audioService.VstInstrumentVolume = hasInstrumentVst && !audioService.IsVstInstrumentEnabled
            ? Math.Min(gain, 1.0)
            : gain;
    }

    /// <summary>
    ///     Snaps <paramref name="incoming" /> to <paramref name="decimals" /> places and says
    ///     what the setter does against <paramref name="current" />. Gains use 3 places;
    ///     playback speed uses 2 (a coarser grid silently ate the fine speed keybind).
    /// </summary>
    public static LevelSnap Snap(double current, double incoming, int decimals, out double snapped)
    {
        snapped = Math.Round(incoming, decimals);
        if (Math.Abs(current - snapped) > 0.0005) return LevelSnap.Changed;
        return Math.Abs(incoming - snapped) > 0.0005 ? LevelSnap.Renotify : LevelSnap.Unchanged;
    }
}
