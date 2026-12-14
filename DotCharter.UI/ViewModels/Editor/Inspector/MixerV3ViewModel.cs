using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using DotCharter.Tone.Audio.ChartSynth;
using DotCharter.Tone.Audio.Equalizer;
using DotCharter.Presentation.Shared;

namespace DotCharter.UI.ViewModels.Editor.Inspector;

/// <summary>
///     The words the v3 Mixer prints over the existing mixer state: each level in dB, the section summaries
///     ("master +0.0 dB", "1 of 6 bands on", "Song · trim 0.0 dB", "Song tones → Guitar") and whether the song has
///     audio at all. It writes nothing: every control in the v3 Mixer binds the transport, the EQ, the stem mixer and the
///     chart sound view models the classic Mixer tab binds, so every edit takes the path it always took.
/// </summary>
public sealed class MixerV3ViewModel : ObservableObject, IDisposable
{
    private static readonly string[] TransportLevels =
    [
        nameof(TransportViewModel.Volume), nameof(TransportViewModel.SongVolume), nameof(TransportViewModel.InputVolume),
        nameof(TransportViewModel.MidiVolume), nameof(TransportViewModel.MidiEnabled), nameof(TransportViewModel.CanPlayChart)
    ];

    private readonly TransportViewModel _transport;
    private readonly ProjectState _state;
    private readonly ILocalizationService _loc;
    private readonly ChartSynthPlayStyleViewModel _playStyle;
    private readonly StemMixerViewModel _stems;
    private readonly MixerV3Channel _song;
    private readonly MixerV3Channel _unattached;
    private readonly MixerV3Channel[] _rest;
    private readonly List<WeakChangeSubscription<MixerV3ViewModel>> _subscriptions = [];
    private WeakChangeSubscription<MixerV3ViewModel>? _eqSubscription;
    private WeakChangeSubscription<MixerV3ViewModel>? _routingSubscription;
    private bool _playsOriginal;
    private EqModuleViewModel? _eq;
    private ChartSoundRoutingViewModel? _routing;

    public MixerV3ViewModel(TransportViewModel transport, ProjectState state, StemMixerViewModel stems, ILocalizationService localization,
        ChartSynthPlayStyleViewModel playStyle)
    {
        _transport = transport;
        _state = state;
        _stems = stems;
        _loc = localization;
        _playStyle = playStyle;
        var t = transport;
        _song = MixerV3Channel.Transport(localization["MixerLevels_Recording"], t, () => t.SongVolume, v => t.SongVolume = v, () => t.IsSongMuted,
            m => t.IsSongMuted = m, () => t.IsSongSoloed, s => t.IsSongSoloed = s,
            nameof(t.SongVolume), nameof(t.IsSongMuted), nameof(t.IsSongSoloed));
        _unattached = MixerV3Channel.Unattached(localization["MixerLevels_Recording"], transport);
        _rest =
        [
            MixerV3Channel.Transport(localization["MixerLevels_Chart"], t, () => t.MidiVolume, v => t.MidiVolume = v, () => t.IsMidiMuted,
                m => t.IsMidiMuted = m, () => t.IsMidiSoloed, s => t.IsMidiSoloed = s,
                nameof(t.MidiVolume), nameof(t.IsMidiMuted), nameof(t.IsMidiSoloed)),
            MixerV3Channel.Transport(localization["MixerLevels_Guitar"], t, () => t.InputVolume, v => t.InputVolume = v,
                () => t.IsInputMuted, m => t.IsInputMuted = m, () => t.IsInputSoloed, s => t.IsInputSoloed = s,
                nameof(t.InputVolume), nameof(t.IsInputMuted), nameof(t.IsInputSoloed)),
            MixerV3Channel.Transport(localization["Toolbar_Master"], t, () => t.Volume, v => t.Volume = v, () => t.IsMasterMuted,
                m => t.IsMasterMuted = m, null, null, nameof(t.Volume), nameof(t.IsMasterMuted))
        ];
        Relabel();
        // A language switch renames the groups and re-words every tooltip, so the rows follow the XAML's own words.
        // The app's localization is process-wide, so every listener is weak: a mixer nobody disposed (many headless
        // tests never dispose their Inspector) must still be collectable, or the localization keeps it and the whole
        // container behind it alive. Dispose unhooks them early.
        _subscriptions.Add(WeakChangeSubscription<MixerV3ViewModel>.OnProperty(localization, this, static (m, s, e) => m.OnLanguageChanged(s, e)));
        _subscriptions.Add(WeakChangeSubscription<MixerV3ViewModel>.OnCollection(stems.Tracks, this, static (m, s, e) => m.OnTracksChanged(s, e)));
        _subscriptions.Add(WeakChangeSubscription<MixerV3ViewModel>.OnProperty(stems, this, static (m, s, e) => m.OnStemsChanged(s, e)));
        RebuildChannels();
        _subscriptions.Add(WeakChangeSubscription<MixerV3ViewModel>.OnProperty(transport, this, static (m, s, e) => m.OnTransportChanged(s, e)));
        _subscriptions.Add(WeakChangeSubscription<MixerV3ViewModel>.OnProperty(state, this, static (m, s, e) => m.OnStateChanged(s, e)));
        _subscriptions.Add(WeakChangeSubscription<MixerV3ViewModel>.OnProperty(playStyle, this, static (m, s, e) => m.OnPlayStyleChanged(s, e)));
    }

    /// <summary>Lets go of every event this view model listens to, the process-wide localization's first.</summary>
    public void Dispose()
    {
        foreach (var subscription in _subscriptions) subscription.Dispose();
        _subscriptions.Clear();
        foreach (var row in RecordingRows) row.Dispose();
        _song.Dispose();
        _unattached.Dispose();
        foreach (var channel in _rest) channel.Dispose();
        _eqSubscription?.Dispose();
        _routingSubscription?.Dispose();
    }

    private void OnLanguageChanged(object? sender, PropertyChangedEventArgs e)
    {
        Relabel();
        RebuildChannels();
    }

    private void OnStemsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(StemMixerViewModel.HasStems)) RebuildChannels();
        else if (e.PropertyName == nameof(StemMixerViewModel.PlaybackSource) && _stems.PlaysOriginalMix != _playsOriginal) RebuildChannels();
    }

    private void OnPlayStyleChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ChartSynthPlayStyleViewModel.CanReset)) OnPropertyChanged(nameof(PlayStyleSummary));
    }

    private void OnRoutingChanged(object? sender, PropertyChangedEventArgs e) => OnPropertyChanged(nameof(ChartRoutingSummary));

    /// <summary>Every level row in the order the Levels groups show them: the recording (or "Attach audio…"), the
    ///     recording's rows (the original mix or the stems), the chart sound, the guitar input, the master.</summary>
    public ObservableCollection<MixerV3Channel> Channels { get; } = [];

    /// <summary>The Recording group's own fader (the whole song), or "Attach audio…" without audio.</summary>
    public MixerV3Channel Recording => HasSongAudio ? _song : _unattached;

    /// <summary>The Recording group's rows: the separated stems, or only the original mix while it plays. Empty without stems.</summary>
    public ObservableCollection<MixerV3Channel> RecordingRows { get; } = [];

    /// <summary>The Chart group's fader: the sound that plays the charted notes.</summary>
    public MixerV3Channel Chart => _rest[0];

    /// <summary>The My guitar group's fader: the live input.</summary>
    public MixerV3Channel Guitar => _rest[1];

    public MixerV3Channel Master => _rest[2];

    /// <summary>The song has separated stems, so the Original / Stems switch shows.</summary>
    public bool HasStems => _stems.HasStems;

    /// <summary>The song has audio but no stems yet, so the Recording group offers to separate them.</summary>
    public bool CanSeparate => HasSongAudio && !_stems.HasStems;

    /// <summary>The stems play (the switch's Stems side).</summary>
    public bool PlaysStems => _stems.PlaybackSource == StemPlaybackSource.Stems;

    /// <summary>The original mix plays (the switch's Original side).</summary>
    public bool PlaysOriginal => _stems.PlaysOriginalMix;

    /// <summary>The switch's Original side: the stem mixer's own playback source, as the old Playback source box set it.</summary>
    public void PlayOriginal() => _stems.PlaybackSource = StemPlaybackSource.OriginalMix;

    /// <summary>The switch's Stems side.</summary>
    public void PlayStems() => _stems.PlaybackSource = StemPlaybackSource.Stems;

    /// <summary>The song has an audio file, so its strip is a fader rather than "Attach audio…".</summary>
    public bool HasSongAudio => !string.IsNullOrEmpty(_state.CurrentAudioFileName);

    public string MasterDb => Db(_transport.Volume);

    public string SongDb => Db(_transport.SongVolume);

    public string InputDb => Db(_transport.InputVolume);

    public string ChartSoundDb => Db(_transport.MidiVolume);

    /// <summary>The Levels section's summary: the master level.</summary>
    public string LevelsSummary => _loc.Format("InspectorV3_Mixer_MasterSummary", MasterDb);

    /// <summary>The Response section's summary: how many of the six bands sound.</summary>
    public string BandsSummary => Eq is { } eq ? _loc.Format("InspectorV3_Mixer_BandsOn", eq.Section.ActiveCount, EqLimits.BandCount) : "";

    /// <summary>The band types without a gain say so beside their slope ("no gain on HP").</summary>
    public string NoGainText => Eq is { } eq ? _loc.Format("InspectorV3_Mixer_NoGain", eq.SelectedBand.TypeLabel) : "";

    /// <summary>The EQ's Routing summary: where the bands apply and the trim.</summary>
    /// <summary>The EQ trim beside its slider, signed like the level readouts.</summary>
    public string EqTrimReadout => Eq is { } eq ? SignedDb(eq.TrimDb) : "";

    public string EqRoutingSummary => Eq is { } eq ? _loc.Format("InspectorV3_Mixer_RoutingSummary", RouteName(eq.Route), eq.TrimText) : "";

    /// <summary>The chart sound's Routing summary: its source, then the seat it enters.</summary>
    public string ChartRoutingSummary => Routing is { } routing ? $"{SourceName(routing.Source)} → {SeatName(routing.SeatRoute)}" : "";

    /// <summary>The Play style section's summary: the song's own rules or the defaults.</summary>
    public string PlayStyleSummary => _loc[_playStyle.CanReset ? "InspectorV3_Mixer_PlayStyleCustom" : "InspectorV3_Mixer_PlayStyleDefault"];

    private EqModuleViewModel? Eq
    {
        get
        {
            if (_eq is null && _transport.Eq is { } eq)
            {
                _eq = eq;
                _eqSubscription = WeakChangeSubscription<MixerV3ViewModel>.OnProperty(eq, this, static (m, s, e) => m.OnEqChanged(s, e));
            }
            return _eq;
        }
    }

    private ChartSoundRoutingViewModel? Routing
    {
        get
        {
            if (_routing is null && _transport.SoundRouting is { } routing)
            {
                _routing = routing;
                _routingSubscription = WeakChangeSubscription<MixerV3ViewModel>.OnProperty(routing, this, static (m, s, e) => m.OnRoutingChanged(s, e));
            }
            return _routing;
        }
    }

    /// <summary>A linear level as the design prints it: a sign, one decimal, "dB"; silence is "−∞ dB".</summary>
    public static string Db(double linear) => LevelScale.Format(linear);

    /// <summary>A gain in dB as the design prints it: always signed, so 0 dB reads "+0.0 dB".</summary>
    public static string SignedDb(double db) => LevelScale.FormatDb(db);

    private string RouteName(EqRoute route) => _loc[route switch
    {
        EqRoute.GuitarIn => "InspectorV3_Mixer_GuitarIn",
        EqRoute.Both => "Inspector_EqRouteBoth",
        _ => "Inspector_EqRouteSong"
    }];

    private string SourceName(ChartSoundSource source) => _loc[source switch
    {
        ChartSoundSource.OwnRig => "Mixer_ChartSynth_ToneSource_OwnRig",
        ChartSoundSource.MyInstrument => "Mixer_ChartSound_Source_MyInstrument",
        ChartSoundSource.InstrumentThroughRig => "Mixer_ChartSound_Source_InstrumentRig",
        _ => "Mixer_ChartSynth_ToneSource_Song"
    }];

    private string SeatName(ChartSoundSeatRoute route) => _loc[route switch
    {
        ChartSoundSeatRoute.BassOnly => "Mixer_ChartSynth_Bass",
        ChartSoundSeatRoute.GuitarOnly => "Mixer_ChartSound_Route_Guitar",
        _ => "Mixer_ChartSound_Route_Both"
    }];

    private void OnTransportChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is null || Array.IndexOf(TransportLevels, e.PropertyName) < 0) return;
        OnPropertyChanged(nameof(MasterDb));
        OnPropertyChanged(nameof(SongDb));
        OnPropertyChanged(nameof(InputDb));
        OnPropertyChanged(nameof(ChartSoundDb));
        OnPropertyChanged(nameof(LevelsSummary));
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ProjectState.CurrentAudioFileName)) return;
        OnPropertyChanged(nameof(HasSongAudio));
        OnPropertyChanged(nameof(Recording));
        OnPropertyChanged(nameof(CanSeparate));
        RebuildChannels();
    }

    private void OnTracksChanged(object? sender, NotifyCollectionChangedEventArgs e) => RebuildChannels();

    private void RebuildChannels()
    {
        _playsOriginal = _stems.PlaysOriginalMix;
        foreach (var old in RecordingRows) old.Dispose();
        RecordingRows.Clear();
        // The rows only with separated stems: without them the mixer's one track is the original mix, which the
        // recording's own fader is. With them the original mix and the stems never sound together, so only the side
        // that plays shows.
        if (_stems.HasStems)
            foreach (var track in _stems.Tracks.Where(t => t.IsMasterMix == _playsOriginal)) RecordingRows.Add(Tipped(RowOf(track)));
        Channels.Clear();
        Channels.Add(Tipped(Recording));
        foreach (var row in RecordingRows) Channels.Add(row);
        foreach (var channel in _rest) Channels.Add(Tipped(channel));
        OnPropertyChanged(nameof(HasStems));
        OnPropertyChanged(nameof(CanSeparate));
        OnPropertyChanged(nameof(PlaysStems));
        OnPropertyChanged(nameof(PlaysOriginal));
    }

    private void Relabel()
    {
        _song.WithName(_loc["MixerLevels_Recording"]).WithTip(_loc["MixerLevels_Recording_Tip"]);
        _unattached.WithName(_loc["MixerLevels_Recording"]).WithTip(_loc["MixerLevels_Recording_Tip"]);
        _rest[0].WithName(_loc["MixerLevels_Chart"]).WithTip(_loc["MixerLevels_Chart_Tip"]);
        _rest[1].WithName(_loc["MixerLevels_Guitar"]).WithTip(_loc["MixerLevels_Guitar_Tip"]);
        _rest[2].WithName(_loc["Toolbar_Master"]).WithTip(_loc["MixerLevels_Master_Tip"]);
    }

    private MixerV3Channel RowOf(StemTrackViewModel track) => MixerV3Channel.Stem(track)
        .WithTip(track.IsMasterMix ? _loc["MixerLevels_Original_Tip"] : _loc.Format("MixerLevels_Stem_Tip", track.DisplayName));

    private MixerV3Channel Tipped(MixerV3Channel channel) =>
        channel.WithSoloTips(_loc["Inspector_Solo"], _loc["InspectorV3_Mixer_MasterSoloTip"]);

    private void OnEqChanged(object? sender, PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(BandsSummary));
        OnPropertyChanged(nameof(NoGainText));
        OnPropertyChanged(nameof(EqRoutingSummary));
        OnPropertyChanged(nameof(EqTrimReadout));
    }
}
