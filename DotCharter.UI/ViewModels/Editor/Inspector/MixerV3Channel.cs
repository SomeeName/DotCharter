using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using DotCharter.Presentation.Shared;

namespace DotCharter.UI.ViewModels.Editor.Inspector;

/// <summary>
///     One strip of the v3 Mixer's Levels section: a name, a fader with its dB readout, Mute and Solo. It holds no level
///     of its own; it reads and writes the property it was built over (a transport level or a stem), so a strip and the
///     toolbar's Mix popover move the same value. The song strip without audio is a fader-less strip (<see cref="IsUnattached" />).
/// </summary>
public sealed class MixerV3Channel : ObservableObject, IDisposable
{
    private readonly Func<double> _get;
    private readonly Action<double> _set;
    private readonly Func<bool> _muted;
    private readonly Action<bool> _mute;
    private readonly Func<bool> _soloed;
    private readonly Action<bool>? _solo;
    private readonly string[] _watched;
    private WeakChangeSubscription<MixerV3Channel>? _subscription;

    /// <summary>The fader's foot in dB: everything at or below it is silence (gain 0).</summary>
    public const double MinimumDb = LevelScale.MinimumDb;

    /// <summary>The fader's top: +6 dB, a gain of 2, which every level on the strip can really play (the engine takes up to 4).</summary>
    public static readonly double MaximumDb = LevelScale.MaximumDb;

    /// <summary>Where 0 dB sits on the fader's 0..1 travel. Fixed, so unity is always the same spot.</summary>
    public const double ZeroDbPosition = 0.8;

    /// <summary>The fader's travel: 0 is silence, 1 is <see cref="MaximumDb" />.</summary>
    public const double PositionMinimum = 0;

    public const double PositionMaximum = 1;

    private const double DetentDb = 0.15;

    /// <summary>A position on the fader as a gain in dB: linear in dB below 0 dB (-60 at the foot) and above it (+6 at the top).</summary>
    public static double PositionToDb(double position)
    {
        position = Math.Clamp(position, PositionMinimum, PositionMaximum);
        var db = position <= ZeroDbPosition
            ? (position / ZeroDbPosition - 1) * -MinimumDb
            : (position - ZeroDbPosition) / (PositionMaximum - ZeroDbPosition) * MaximumDb;
        return Math.Abs(db) < DetentDb ? 0 : db;
    }

    /// <summary>The inverse of <see cref="PositionToDb" />.</summary>
    public static double DbToPosition(double db)
    {
        db = Math.Clamp(db, MinimumDb, MaximumDb);
        return db <= 0
            ? (1 + db / -MinimumDb) * ZeroDbPosition
            : ZeroDbPosition + db / MaximumDb * (PositionMaximum - ZeroDbPosition);
    }

    private MixerV3Channel(string name, Func<double> get, Action<double> set, Func<bool> muted, Action<bool> mute,
        Func<bool> soloed, Action<bool>? solo, INotifyPropertyChanged source, string[] watched)
    {
        Name = name;
        _get = get;
        _set = set;
        _muted = muted;
        _mute = mute;
        _soloed = soloed;
        _solo = solo;
        _watched = watched;
        // Weak, and undone by Dispose: the source is a long-lived view model, and a strip nobody unhooked (every
        // rebuild makes new ones) must not stay on its event list.
        _subscription = WeakChangeSubscription<MixerV3Channel>.OnProperty(source, this, static (channel, _, e) =>
        {
            if (e.PropertyName is { } property && Array.IndexOf(channel._watched, property) >= 0) channel.Refresh();
        });
    }

    /// <summary>Stops listening to the level this strip was built over.</summary>
    public void Dispose()
    {
        _subscription?.Dispose();
        _subscription = null;
    }

    /// <summary>The row's name; the owner renames it when the language changes.</summary>
    public string Name { get; private set; }

    /// <summary>Renames the row (a language switch); returns the channel for chaining.</summary>
    public MixerV3Channel WithName(string name)
    {
        Name = name;
        OnPropertyChanged(nameof(Name));
        return this;
    }

    /// <summary>The song strip of a project without audio: "none attached" and "Attach audio…" instead of a fader.</summary>
    public bool IsUnattached { get; private init; }

    public bool HasFader => !IsUnattached;

    /// <summary>The fader position in dB, clamped to the fader; it writes the linear gain the level always held.</summary>
    public double Value
    {
        get => LevelScale.GainToFaderDb(_get());
        set
        {
            if (Math.Abs(value - Value) < 1e-6) return;
            value = Math.Clamp(value, MinimumDb, MaximumDb);
            _set(LevelScale.DbToGain(value));
            Refresh();
        }
    }

    /// <summary>The slider's value: where the level sits on the 0..1 travel (0 dB at <see cref="ZeroDbPosition" />).</summary>
    public double Position
    {
        get => DbToPosition(Value);
        set => Value = PositionToDb(value);
    }

    /// <summary>The fader back to 0 dB (a gain of 1); mute and solo stay.</summary>
    public void ResetLevel() => Value = 0;

    public string DbText => MixerV3ViewModel.Db(_get());

    public bool IsMuted
    {
        get => _muted();
        set
        {
            if (value == _muted()) return;
            _mute(value);
            Refresh();
        }
    }

    /// <summary>The master has no solo: there is nothing to solo it against.</summary>
    public bool CanSolo => _solo is not null;

    /// <summary>The Solo chip's tooltip: what Solo does, or, where it is switched off, why (the master and the full mix
    /// have nothing to solo against).</summary>
    public string SoloTip { get; private set; } = "";

    /// <summary>The row's short tooltip: what this level changes ("The separated drums", "Your live input").</summary>
    public string Tip { get; private set; } = "";

    /// <summary>Sets <see cref="Tip" />; returns the channel for chaining.</summary>
    public MixerV3Channel WithTip(string tip)
    {
        Tip = tip;
        OnPropertyChanged(nameof(Tip));
        return this;
    }

    /// <summary>Sets <see cref="SoloTip" /> from the two words the owner passes; returns the channel for chaining.</summary>
    public MixerV3Channel WithSoloTips(string solo, string noSolo)
    {
        SoloTip = CanSolo ? solo : noSolo;
        OnPropertyChanged(nameof(SoloTip));
        return this;
    }

    public bool IsSoloed
    {
        get => _soloed();
        set
        {
            if (_solo is null || value == _soloed()) return;
            _solo(value);
            Refresh();
        }
    }

    /// <summary>A level on the transport (song, chart sound, guitar input, master), watched through its property names.</summary>
    public static MixerV3Channel Transport(string name, TransportViewModel transport, Func<double> get, Action<double> set, Func<bool> muted,
        Action<bool> mute, Func<bool>? soloed, Action<bool>? solo, params string[] watched) =>
        new(name, get, set, muted, mute, soloed ?? (() => false), solo, transport, watched);

    /// <summary>A separated stem's strip, over its <see cref="StemTrackViewModel" />.</summary>
    public static MixerV3Channel Stem(StemTrackViewModel track) =>
        new(track.DisplayName, () => track.VolumeLinear, v => track.VolumeLinear = v, () => track.IsMuted, m => track.IsMuted = m,
            () => track.IsSolo, track.IsMasterMix ? null : s => track.IsSolo = s, track,
            [nameof(StemTrackViewModel.VolumeLinear), nameof(StemTrackViewModel.IsMuted), nameof(StemTrackViewModel.IsSolo)]);

    /// <summary>The song strip while no audio is attached.</summary>
    public static MixerV3Channel Unattached(string name, INotifyPropertyChanged source) =>
        new(name, () => 0, _ => { }, () => false, _ => { }, () => false, null, source, []) { IsUnattached = true };

    private void Refresh()
    {
        OnPropertyChanged(nameof(Value));
        OnPropertyChanged(nameof(Position));
        OnPropertyChanged(nameof(DbText));
        OnPropertyChanged(nameof(IsMuted));
        OnPropertyChanged(nameof(IsSoloed));
    }
}
