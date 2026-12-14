using System.ComponentModel;
using DotCharter.Services.Export.Audio;
using ProjectState = DotCharter.Services.State.ProjectState;

namespace DotCharter.Services.Audio.Coordination;

/// <summary>
///     The editor's Rocksmith mix: one switch that plays the balance the GAME
///     plays (<see cref="RocksmithMix" />) IN PLACE OF the editor mix, never on top of it.
///     <para>
///         <b>Nothing the user set is changed.</b> The transport's gain stage asks
///         <see cref="TransportMix" /> from here while it is on; the stem gate
///         (<see cref="RocksmithMixStemGate" />) holds the stem levels, mutes and solos
///         back; the master limiter is an OVERRIDE of the user's own one. Off puts every
///         one of them back as it was.
///     </para>
///     <para>
///         <b>Rebuild.</b> The song, guitar and chart-sound gains are service state the
///         engine already replays, and the limiter override is kept by
///         <c>MasterBusOutputs</c> beside the user's setting and replayed with it.
///     </para>
/// </summary>
public sealed class RocksmithMixState : IDisposable
{
    private readonly IConfigurationService _config;
    private readonly ProjectState _projectState;
    private readonly IAudioDeviceControl _device;
    private readonly RsToneLevelling? _levelling;
    private bool _isOn;
    private int _music;
    private int _instrument;
    private (double Song, double Tone) _last;
    private bool _disposed;

    public RocksmithMixState(IConfigurationService config, ProjectState projectState, IAudioDeviceControl device,
        RsTonePlaybackCoordinator? tones = null)
    {
        _config = config;
        _projectState = projectState;
        _device = device;
        _levelling = tones?.Levelling;
        var app = config.LoadAppConfig();
        _music = app.RocksmithMixMusic;
        _instrument = app.RocksmithMixInstrument;
        _projectState.PropertyChanged += OnProjectStateChanged;
        _projectState.ProjectChanged += Refresh;
        if (app.RocksmithMixEnabled) SetOn(true);
        _last = Levels();
    }

    /// <summary>The mix levels changed while it is on (song volume, sliders, tone path).</summary>
    public event Action? Changed;

    /// <summary>The switch flipped; listeners re-apply (the transport) or restore (the stems).</summary>
    public event Action? ModeChanged;

    public bool IsOn => _isOn;

    /// <summary>The game's Music slider, 0..100.</summary>
    public int Music => _music;

    /// <summary>The game's instrument slider, 0..100.</summary>
    public int Instrument => _instrument;

    /// <summary>
    ///     True while the guitar is heard through the GAME (tonelab), whose output already
    ///     holds the tone's Volume, the gear and the game's instrument slider. Set by the
    ///     owner of the tone preview; null means the own rig.
    /// </summary>
    public Func<bool>? IsToneFromGame { get; set; }

    /// <summary>The song's bank volume: exactly what the export writes (the charter's or the measured value).</summary>
    public double BankVolumeDb => _projectState.ActiveProject?.Chart is { } chart
        ? ProjectVolumes.AudioOrDefault(chart)
        : ProjectVolumes.DefaultAudioVolume;

    /// <summary>The preview's own bank volume, for preview playback.</summary>
    public double PreviewBankVolumeDb => _projectState.ActiveProject?.Chart is { } chart
        ? ProjectVolumes.PreviewOrDefault(chart)
        : ProjectVolumes.DefaultPreviewVolume;

    /// <summary>The song's gain (dB) while the mix is on.</summary>
    public double SongGainDb => RocksmithMix.SongGainDb(BankVolumeDb, _music);

    /// <summary>The preview clip's gain (dB): its own bank volume, the same rule.</summary>
    public double PreviewGainDb => RocksmithMix.SongGainDb(PreviewBankVolumeDb, _music);

    /// <summary>The tone path's linear scale while the mix is on.</summary>
    public double ToneScale => RocksmithMix.ToneScale(_instrument, IsToneFromGame?.Invoke() == true);

    /// <summary>What the transport plays: <paramref name="user" /> while off, the game's balance while on.</summary>
    public TransportMix Resolve(in TransportMix user)
    {
        if (!_isOn) return user;
        var (song, tone) = Levels();
        return RocksmithMix.Mix(song, tone);
    }

    public void SetOn(bool on)
    {
        if (_disposed || on == _isOn) return;
        _isOn = on;
        _config.Update(c => c.RocksmithMixEnabled = on);
        _device.SetMasterLimiterOverride(on ? RocksmithMix.Limiter : null);
        _levelling?.InGameVolumes = on;
        _last = Levels();
        ModeChanged?.Invoke();
    }

    public void SetMusic(int value)
    {
        value = Math.Clamp(value, 0, 100);
        if (value == _music) return;
        _music = value;
        _config.Update(c => c.RocksmithMixMusic = value);
        Refresh();
    }

    public void SetInstrument(int value)
    {
        value = Math.Clamp(value, 0, 100);
        if (value == _instrument) return;
        _instrument = value;
        _config.Update(c => c.RocksmithMixInstrument = value);
        Refresh();
    }

    /// <summary>Re-reads the song volume and the tone path; says <see cref="Changed" /> when a level moved.</summary>
    public void Refresh()
    {
        if (_disposed) return;
        var now = Levels();
        if (now == _last) return;
        _last = now;
        if (_isOn) Changed?.Invoke();
    }

    /// <summary>
    ///     Follows the editor's tone preview: tonelab's output (the preview on, aimed at
    ///     Rocksmith) passes through untouched, and a flip of this switch re-levels the
    ///     project's tones so the own rig plays them at their in-game level.
    /// </summary>
    public IDisposable Watch(ChartTonePreviewController preview, EditorRocksmithTonePreview? rocksmith)
    {
        IsToneFromGame = () => preview.IsDriving && rocksmith?.IsChosen == true;
        PropertyChangedEventHandler changed = (_, _) => Refresh();
        preview.PropertyChanged += changed;
        rocksmith?.PropertyChanged += changed;
        ModeChanged += preview.Refresh;
        return new Unwatch(() =>
        {
            preview.PropertyChanged -= changed;
            rocksmith?.PropertyChanged -= changed;
            ModeChanged -= preview.Refresh;
            IsToneFromGame = null;
        });
    }

    /// <summary>True when the limiter is holding the sum down: the mix would clip in the game.</summary>
    public bool IsLimiting => _isOn && _device.MasterLimiterReductionDb > RocksmithMix.ClipReductionDb;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _projectState.PropertyChanged -= OnProjectStateChanged;
        _projectState.ProjectChanged -= Refresh;
    }

    private (double Song, double Tone) Levels() => (RocksmithMix.DbToLinear(SongGainDb), ToneScale);

    private void OnProjectStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ProjectState.ActiveProject)) Refresh();
    }

    private sealed class Unwatch(Action undo) : IDisposable
    {
        public void Dispose() => undo();
    }
}
