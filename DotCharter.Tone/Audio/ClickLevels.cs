using JuceSharp;

namespace DotCharter.Tone.Audio;

/// <summary>
///     The metronome and clap levels (ABI v53) that
///     <see cref="JuceAudioPlaybackService" /> owns. The engine keeps them only
///     for its own lifetime, so the service pushes them again onto every engine
///     it builds (<c>ReapplyMasterBusStateLocked</c>); an in-place device reopen
///     keeps the same engine and so keeps them. Also fires the "play now" clicks,
///     so every click call of the service goes through one place.
/// </summary>
/// <remarks>
///     Latency calibration listens for the clap's echo, so while it measures it
///     holds the clap at the built-in level (<see cref="HoldFullClap(Func{JuceAudioEngine})" />). The
///     user's level stays stored and comes back when the last hold ends. Every
///     engine write runs under <c>_writeOrder</c>, so a slider moved during a hold
///     and the hold's end cannot reach the engine in the wrong order. The levels
///     themselves sit under <c>_gate</c>, which never stays held across an engine
///     call or a caller's callback.
/// </remarks>
internal sealed class ClickLevels
{
    private readonly Lock _gate = new();
    private readonly Lock _writeOrder = new();
    private float _metronome = 1f;
    private float _clap = 1f;
    private int _fullClapHolds;

    /// <summary>The metronome level, 0 (silent) to 1 (the built-in level).</summary>
    public float Metronome
    {
        get { lock (_gate) return _metronome; }
    }

    /// <summary>The user's clap level, 0 (silent) to 1 (the built-in level).</summary>
    public float Clap
    {
        get { lock (_gate) return _clap; }
    }

    /// <summary>Stores both levels (clamped to 0..1, NaN as 1) and writes them to
    /// the engine when there is one; with none yet, the next engine gets them.</summary>
    public void Set(double metronome, double clap, JuceAudioEngine? engine)
    {
        lock (_writeOrder)
        {
            lock (_gate)
            {
                _metronome = Clamp(metronome);
                _clap = Clamp(clap);
            }

            PushTo(engine);
        }
    }

    /// <summary>Writes the stored levels to <paramref name="engine" />, if any.</summary>
    public void PushTo(JuceAudioEngine? engine)
    {
        if (engine != null) PushTo((group, gain) => engine.SetClickGain(group, gain));
    }

    /// <summary>The write itself, as a delegate so a test can watch it.</summary>
    internal void PushTo(Func<JuceClickGroup, float, bool> setGain)
    {
        lock (_writeOrder)
        {
            float metronome, clap;
            lock (_gate)
            {
                metronome = _metronome;
                clap = _fullClapHolds > 0 ? 1f : _clap;
            }

            try
            {
                setGain(JuceClickGroup.Metronome, metronome);
                setGain(JuceClickGroup.Clap, clap);
            }
            catch (ObjectDisposedException) { /* the engine went away; the next one gets the levels */ }
        }
    }

    /// <summary>
    ///     Plays the clap at the built-in level until the returned handle is
    ///     disposed; the user's level then goes back to the engine. Holds nest,
    ///     and disposing a handle twice ends it only once.
    /// </summary>
    public IDisposable HoldFullClap(Func<JuceAudioEngine?> engine) =>
        HoldFullClap(() => PushTo(engine()));

    /// <summary>The hold, with the push as a delegate so a test can watch it.</summary>
    internal IDisposable HoldFullClap(Action push)
    {
        lock (_writeOrder)
        {
            lock (_gate) _fullClapHolds++;
            push();
        }

        return new Release(() =>
        {
            lock (_writeOrder)
            {
                lock (_gate) _fullClapHolds--;
                push();
            }
        });
    }

    /// <summary>Fires one click now on <paramref name="engine" />, if any.</summary>
    public static void Play(JuceAudioEngine? engine, JuceClickType type)
    {
        try { engine?.PlayClick(type); } catch { /* ignored */ }
    }

    private static float Clamp(double level) => double.IsNaN(level) ? 1f : (float)Math.Clamp(level, 0.0, 1.0);

    private sealed class Release(Action release) : IDisposable
    {
        private Action? _release = release;

        public void Dispose() => Interlocked.Exchange(ref _release, null)?.Invoke();
    }
}
