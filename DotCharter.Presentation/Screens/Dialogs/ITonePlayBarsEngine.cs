using DotCharter.Tone.Audio.Abstractions;
using DotCharter.Tone.Audio.ChartSynth;
using DotCharter.Tone.Audio.Reamp;

namespace DotCharter.Presentation.Screens.Dialogs;

/// <summary>What Play bars needs from the audio engine: the DI take or the chart synth, started and stopped.</summary>
public interface ITonePlayBarsEngine
{
    /// <summary>A DI recording is loaded for seat 0, so the bars play from it.</summary>
    bool HasDi { get; }

    /// <summary>The chart synth can play the chart's notes through the rig.</summary>
    bool CanPlaySynth { get; }

    /// <summary>The song transport's speed (the DI take plays at 1).</summary>
    double SynthSpeed { get; }

    /// <summary>Plays the DI take once from <paramref name="fromMs" />.</summary>
    void PlayDi(double fromMs);

    void StopDi();

    /// <summary>Seeks the song transport to <paramref name="fromMs" /> and plays it with the chart synth on.</summary>
    void PlaySynth(double fromMs);

    /// <summary>Pauses the song transport and puts the chart synth back as it was.</summary>
    void StopSynth();
}

/// <summary>The audio service reached through its seams (re-amp, chart synth, transport); the engine renders, this seeks, starts and stops.</summary>
public sealed class TonePlayBarsEngine(IPlaybackTransport transport) : ITonePlayBarsEngine
{
    private const int Player = 0;
    private bool _synthWasOff;

    public bool HasDi => transport is IReampEngine { IsReampAvailable: true } reamp && reamp.HasTake(Player);

    public bool CanPlaySynth => transport is IChartSynthEngine { IsChartSynthAvailable: true };

    public double SynthSpeed => Math.Max(0.1, transport.PlaybackSpeed);

    public void PlayDi(double fromMs)
    {
        if (transport is not IReampEngine reamp) return;
        reamp.SetTakeLoop(Player, false);
        reamp.SeekTake(Player, fromMs / 1000.0);
        reamp.SetTakePlaying(Player, true);
    }

    public void StopDi() => (transport as IReampEngine)?.SetTakePlaying(Player, false);

    public void PlaySynth(double fromMs)
    {
        if (transport is IChartSynthEngine { IsChartSynthEnabled: false } synth)
        {
            _synthWasOff = true;
            synth.SetChartSynthEnabled(true);
        }

        transport.SeekTo(fromMs);
        transport.Play();
    }

    public void StopSynth()
    {
        transport.Pause();
        if (_synthWasOff) (transport as IChartSynthEngine)?.SetChartSynthEnabled(false);
        _synthWasOff = false;
    }
}
