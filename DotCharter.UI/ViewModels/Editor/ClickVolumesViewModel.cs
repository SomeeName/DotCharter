using CommunityToolkit.Mvvm.ComponentModel;

namespace DotCharter.UI.ViewModels.Editor;

/// <summary>
///     The "Metronome volume" and "Clap volume" sliders, shown in the Mix
///     popover and in the in-game audio settings. Each is a percent, 0 (silent) to
///     100 (the built-in level). A change goes to the audio engine at once and is
///     saved to the app config once the slider rests for <see cref="SaveDelay" />,
///     so a drag writes the config once, not on every step. The saved levels are
///     sent once when this is built, so they apply from the start. Disposing it
///     saves a change that is still waiting, so closing the app straight after a
///     drag keeps the new level.
/// </summary>
public sealed class ClickVolumesViewModel : ObservableObject, IDisposable
{
    /// <summary>How long a slider must rest before its level is saved.</summary>
    internal static readonly TimeSpan SaveDelay = TimeSpan.FromMilliseconds(400);

    private readonly IPlaybackTransport _transport;
    private readonly IConfigurationService _config;
    private readonly Timer _saveTimer;
    private int _metronome;
    private int _clap;
    private int _savePending;
    private int _disposed;

    public ClickVolumesViewModel(IPlaybackTransport transport, IConfigurationService config)
    {
        _transport = transport;
        _config = config;
        var cfg = config.LoadAppConfig();
        _metronome = Clamp(cfg.MetronomeVolumePercent);
        _clap = Clamp(cfg.ClapVolumePercent);
        _saveTimer = new Timer(_ => FlushPendingSave());
        Push();
    }

    /// <summary>Metronome level in percent, 0 to 100.</summary>
    public int MetronomeVolume
    {
        get => _metronome;
        set
        {
            if (!SetProperty(ref _metronome, Clamp(value))) return;
            Push();
            ScheduleSave();
        }
    }

    /// <summary>Clap level in percent, 0 to 100.</summary>
    public int ClapVolume
    {
        get => _clap;
        set
        {
            if (!SetProperty(ref _clap, Clamp(value))) return;
            Push();
            ScheduleSave();
        }
    }

    /// <summary>Saves both levels now if a change is waiting; the timer calls it, a test may too.</summary>
    internal void FlushPendingSave()
    {
        if (Interlocked.Exchange(ref _savePending, 0) == 0) return;
        _config.Update(c =>
        {
            c.MetronomeVolumePercent = _metronome;
            c.ClapVolumePercent = _clap;
        });
    }

    /// <summary>Saves a change that is still waiting, then stops the timer.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _saveTimer.Dispose();
        FlushPendingSave();
    }

    private void ScheduleSave()
    {
        Volatile.Write(ref _savePending, 1);
        // Once disposed there is no timer left to wait on, so save straight away.
        if (Volatile.Read(ref _disposed) != 0)
        {
            FlushPendingSave();
            return;
        }

        _saveTimer.Change(SaveDelay, Timeout.InfiniteTimeSpan);
    }

    private void Push() => _transport.SetClickVolumes(_metronome / 100.0, _clap / 100.0);

    private static int Clamp(int percent) => Math.Clamp(percent, 0, 100);
}
