namespace DotCharter.Services.Audio.Coordination;

/// <summary>
///     The stem mixer as every view model sees it: the engine's own one, except while the
///     Rocksmith mix (<see cref="RocksmithMixState" />) is on. The game plays the song's
///     full original file and no stems, so while it is on every stem is held silent and
///     the original mix plays, and what the user does to a stem (level, mute, solo, the
///     original's mute and level) is only REMEMBERED. Turning it off puts all of that back
///     exactly as stored. Control path only: no audio passes through here.
/// </summary>
public sealed class RocksmithMixStemGate : IStemMixer, IDisposable
{
    private readonly IStemMixer _inner;
    private readonly RocksmithMixState _mix;
    private readonly Lock _lock = new();
    private readonly Dictionary<string, StemSetting> _stems = new(StringComparer.OrdinalIgnoreCase);
    private bool _masterMixMuted;
    private double? _heldSongVolume;

    public RocksmithMixStemGate(IStemMixer inner, RocksmithMixState mix)
    {
        _inner = inner;
        _mix = mix;
        _mix.ModeChanged += OnModeChanged;
        if (_mix.IsOn) HoldStems();
    }

    public double SongVolume
    {
        get
        {
            lock (_lock) return _mix.IsOn && _heldSongVolume is { } held ? held : _inner.SongVolume;
        }
        set
        {
            lock (_lock)
            {
                if (_mix.IsOn) _heldSongVolume = value;
                else _inner.SongVolume = value;
            }
        }
    }

    public bool HasStems => _inner.HasStems;

    public IReadOnlyList<string> LoadedStemNames => _inner.LoadedStemNames;

    public async Task LoadStemsAsync(IReadOnlyList<StemLoadRequest> stems)
    {
        await _inner.LoadStemsAsync(stems).ConfigureAwait(false);
        lock (_lock)
        {
            if (_mix.IsOn) HoldStems();
        }
    }

    public void ClearStems()
    {
        lock (_lock)
        {
            _stems.Clear();
            _masterMixMuted = false;
            _inner.ClearStems();
        }
    }

    public void SetStemVolume(string name, double linearGain) =>
        Remember(name, s => s with { Volume = linearGain }, () => _inner.SetStemVolume(name, linearGain));

    public void SetStemMute(string name, bool muted) =>
        Remember(name, s => s with { Muted = muted }, () => _inner.SetStemMute(name, muted));

    public void SetStemSolo(string name, bool soloed) =>
        Remember(name, s => s with { Soloed = soloed }, () => _inner.SetStemSolo(name, soloed));

    public void SetMasterMixMuted(bool muted)
    {
        lock (_lock)
        {
            _masterMixMuted = muted;
            if (!_mix.IsOn) _inner.SetMasterMixMuted(muted);
        }
    }

    public void Dispose() => _mix.ModeChanged -= OnModeChanged;

    private void Remember(string name, Func<StemSetting, StemSetting> change, Action write)
    {
        lock (_lock)
        {
            _stems[name] = change(_stems.GetValueOrDefault(name, StemSetting.Default));
            if (!_mix.IsOn) write();
        }
    }

    private void OnModeChanged()
    {
        lock (_lock)
        {
            if (_mix.IsOn)
            {
                HoldStems();
                return;
            }

            Restore();
        }
    }

    // Under _lock. The original mix plays, every stem is silent: what the game plays.
    private void HoldStems()
    {
        _inner.SetMasterMixMuted(false);
        foreach (var name in _inner.LoadedStemNames)
        {
            _inner.SetStemSolo(name, false);
            _inner.SetStemMute(name, true);
        }
    }

    // Under _lock. Every stored stem, the original's mute and a level the strip moved meanwhile.
    private void Restore()
    {
        foreach (var name in _inner.LoadedStemNames)
        {
            var s = _stems.GetValueOrDefault(name, StemSetting.Default);
            _inner.SetStemVolume(name, s.Volume);
            _inner.SetStemMute(name, s.Muted);
            _inner.SetStemSolo(name, s.Soloed);
        }

        _inner.SetMasterMixMuted(_masterMixMuted);
        if (_heldSongVolume is { } held) _inner.SongVolume = held;
        _heldSongVolume = null;
    }

    private readonly record struct StemSetting(double Volume, bool Muted, bool Soloed)
    {
        public static readonly StemSetting Default = new(1.0, false, false);
    }
}
