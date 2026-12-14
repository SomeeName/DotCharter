using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Localization;
using DotCharter.Services.Audio.Coordination;

namespace DotCharter.Presentation.Screens.Editor;

/// <summary>
///     The charting toolbar's "Rocksmith mix" switch over <see cref="RocksmithMixState" />:
///     the switch, the game's Music and instrument sliders, the shared reason the editor
///     mixer shows while it is on, and the "would clip in the game" warning.
///     <para>
///         <b>The warning</b> reads the master limiter's gain reduction (<see cref="Poll" />,
///         on the view's own clock) and stays lit for <see cref="HoldMs" /> after the
///         limiter last worked, so a single peak is seen.
///     </para>
/// </summary>
public sealed class RocksmithMixViewModel : ObservableObject, IDisposable
{
    /// <summary>How long the warning stays after the limiter last held the mix down.</summary>
    public const long HoldMs = 2000;

    private readonly RocksmithMixState _state;
    private readonly ILocalizationService _text;
    private readonly Func<long> _clockMs;
    private readonly Action? _reapply;
    private long _limitedUntilMs = long.MinValue;
    private bool _isLimiting;

    // reapply: called when the mix that plays changed (the switch, a level), so the transport re-applies it.
    public RocksmithMixViewModel(RocksmithMixState state, ILocalizationService text, Action? reapply = null, Func<long>? clockMs = null)
    {
        _state = state;
        _text = text;
        _reapply = reapply;
        _clockMs = clockMs ?? (() => Environment.TickCount64);
        _state.ModeChanged += OnModeChanged;
        _state.Changed += OnLevelsChanged;
        ResetCommand = new RelayCommand<string>(Reset);
    }

    /// <summary>The state this switch drives.</summary>
    public RocksmithMixState State => _state;

    /// <summary>A slider's double-click: "Music" or "Instrument" back to the owner's profile value.</summary>
    public IRelayCommand<string> ResetCommand { get; }

    public bool IsOn
    {
        get => _state.IsOn;
        set => _state.SetOn(value);
    }

    /// <summary>The game's Music slider (0..100).</summary>
    public double Music
    {
        get => _state.Music;
        set
        {
            _state.SetMusic((int)Math.Round(value));
            OnPropertyChanged();
            OnPropertyChanged(nameof(MusicText));
            OnPropertyChanged(nameof(Tip));
        }
    }

    /// <summary>The game's instrument slider (0..100).</summary>
    public double Instrument
    {
        get => _state.Instrument;
        set
        {
            _state.SetInstrument((int)Math.Round(value));
            OnPropertyChanged();
            OnPropertyChanged(nameof(InstrumentText));
        }
    }

    public string MusicText => _state.Music.ToString(CultureInfo.CurrentCulture);

    public string InstrumentText => _state.Instrument.ToString(CultureInfo.CurrentCulture);

    /// <summary>The mix hit the limiter within the last <see cref="HoldMs" />: it would clip in the game.</summary>
    public bool IsLimiting => _isLimiting;

    /// <summary>What the switch does, the song's gain it plays and, when it clips, the warning first.</summary>
    public string Tip
    {
        get
        {
            var song = double.IsNegativeInfinity(_state.SongGainDb)
                ? "-∞"
                : _state.SongGainDb.ToString("0.0", CultureInfo.CurrentCulture);
            var body = _text["Toolbar_RocksmithMix_Tip"] + "\n\n"
                + string.Format(CultureInfo.CurrentCulture, _text["Toolbar_RocksmithMix_Song"], song,
                    _state.BankVolumeDb.ToString("0.0", CultureInfo.CurrentCulture));
            return _isLimiting ? _text["Toolbar_RocksmithMix_Clipping"] + "\n\n" + body : body;
        }
    }

    /// <summary>The one reason every editor mixer row shows while the switch is on; null while it is off.</summary>
    public string? MixerTip => _state.IsOn ? _text["Mix_RocksmithMixOn"] : null;

    /// <summary>Reads the limiter; call from a UI clock. Cheap while the switch is off.</summary>
    public void Poll()
    {
        var now = _clockMs();
        if (_state.IsLimiting) _limitedUntilMs = now + HoldMs;
        SetLimiting(_state.IsOn && now < _limitedUntilMs);
    }

    public void Dispose()
    {
        _state.ModeChanged -= OnModeChanged;
        _state.Changed -= OnLevelsChanged;
    }

    private void SetLimiting(bool value)
    {
        if (value == _isLimiting) return;
        _isLimiting = value;
        OnPropertyChanged(nameof(IsLimiting));
        OnPropertyChanged(nameof(Tip));
    }

    private void OnModeChanged()
    {
        _reapply?.Invoke();
        _limitedUntilMs = long.MinValue;
        SetLimiting(false);
        OnPropertyChanged(nameof(IsOn));
        OnPropertyChanged(nameof(MixerTip));
        OnPropertyChanged(nameof(Tip));
    }

    private void OnLevelsChanged()
    {
        _reapply?.Invoke();
        OnPropertyChanged(nameof(Tip));
    }

    private void Reset(string? slider)
    {
        if (slider == nameof(Music)) Music = RocksmithMix.DefaultSlider;
        else if (slider == nameof(Instrument)) Instrument = RocksmithMix.DefaultSlider;
    }
}
