using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Core.Domain.Events;
using DotCharter.Localization;
using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Services.State;
using DotCharter.Tone.Audio.Tonelab;
using DotCharter.Tone.Diagnostics;

namespace DotCharter.Presentation.Screens.Dialogs;

/// <summary>
///     Plays a range of measures of the open arrangement through the live rig. The source is the DI recording
///     when one is loaded (the re-amp take, played from where the bars start), else the chart's own notes on
///     the chart synth, driven by the song transport the way the editor's playback drives it. No audio runs
///     here: the engine renders, this only seeks, starts and stops, and stops at the end of the range.
/// </summary>
public sealed class TonePlayBars : ObservableObject, IToneDesignerPlayBars
{
    private const int DefaultLastMeasure = 4;
    private readonly ProjectState _state;
    private readonly ITonePlayBarsEngine _engine;
    private readonly ILocalizationService _loc;
    private readonly IUiDispatcher _ui;
    private readonly ITonelabScheduler _scheduler;
    private readonly RelayCommand _play;
    private int _from = 1;
    private int _to = DefaultLastMeasure;
    private bool _seeded;
    private bool _isPlaying;
    private bool _usedTake;
    private IDisposable? _end;

    public TonePlayBars(ProjectState state, ITonePlayBarsEngine engine, ILocalizationService loc, IUiDispatcher ui)
        : this(state, engine, loc, ui, TimerTonelabScheduler.Instance)
    {
    }

    internal TonePlayBars(ProjectState state, ITonePlayBarsEngine engine, ILocalizationService loc, IUiDispatcher ui,
        ITonelabScheduler scheduler)
    {
        _state = state;
        _engine = engine;
        _loc = loc;
        _ui = ui;
        _scheduler = scheduler;
        _play = new RelayCommand(Toggle, () => CanPlay || _isPlaying);
    }

    /// <summary>Set by the Tone designer: puts the selected tone on the rig before the bars play.</summary>
    internal Action? BeforePlay { get; set; }

    private IReadOnlyList<BeatMarker> Beats => _state.ActiveArrangement is null ? [] : _state.ActiveProject?.Beats ?? [];

    public int MeasureCount => MeasureStarts(Beats).Count;

    public int FromMeasure
    {
        get
        {
            Seed();
            return _from;
        }
        set
        {
            Seed();
            var from = Math.Clamp(value, 1, Math.Max(1, MeasureCount));
            if (!SetProperty(ref _from, from)) return;
            if (_to < from) SetProperty(ref _to, from, nameof(ToMeasure));
        }
    }

    public int ToMeasure
    {
        get
        {
            Seed();
            return _to;
        }
        set
        {
            Seed();
            var to = Math.Clamp(value, 1, Math.Max(1, MeasureCount));
            if (!SetProperty(ref _to, to)) return;
            if (_from > to) SetProperty(ref _from, to, nameof(FromMeasure));
        }
    }

    public bool IsPlaying => _isPlaying;

    public bool CanPlay => UnavailableReason.Length == 0;

    public string UnavailableReason =>
        _state.ActiveArrangement is null || MeasureCount == 0 ? _loc["Dialog_Tones_PlayBarsNoArrangement"]
        : _engine.HasDi || _engine.CanPlaySynth ? ""
        : _loc["Dialog_Tones_PlayBarsNoSource"];

    public bool HasUnavailableReason => UnavailableReason.Length > 0;

    public ICommand PlayCommand => _play;

    public string PlayLabel => _loc[_isPlaying ? "Dialog_Tones_PlayBarsStop" : "Dialog_Tones_PlayBars"];

    /// <summary>Stops a running range; harmless when none runs.</summary>
    public void Stop()
    {
        if (!_isPlaying) return;
        _end?.Dispose();
        _end = null;
        if (_usedTake) _engine.StopDi();
        else _engine.StopSynth();
        SetPlaying(false);
    }

    private void Toggle()
    {
        if (_isPlaying)
        {
            Stop();
            return;
        }

        if (!CanPlay) return;
        var starts = MeasureStarts(Beats);
        var first = Math.Clamp(FromMeasure, 1, starts.Count);
        var last = Math.Clamp(ToMeasure, first, starts.Count);
        var startMs = TimeOfBeat(starts[first - 1]);
        var endMs = last < starts.Count ? TimeOfBeat(starts[last]) : TimeOfBeat(Beats.Count - 1) + 60000.0 / Math.Max(1, Beats[^1].Bpm);
        BeforePlay?.Invoke();
        _usedTake = _engine.HasDi;
        if (_usedTake) _engine.PlayDi(startMs);
        else _engine.PlaySynth(startMs);

        SetPlaying(true);
        var wallMs = (endMs - startMs) / (_usedTake ? 1.0 : _engine.SynthSpeed);
        _end = _scheduler.Schedule(TimeSpan.FromMilliseconds(Math.Max(1, wallMs)), () => _ui.PostNormal(Stop));
    }

    private double TimeOfBeat(int beat) => Beats[Math.Clamp(beat, 0, Beats.Count - 1)].Time;

    private void SetPlaying(bool value)
    {
        if (!SetProperty(ref _isPlaying, value, nameof(IsPlaying))) return;
        OnPropertyChanged(nameof(PlayLabel));
        _play.NotifyCanExecuteChanged();
    }

    // The default range: the editor's marked loop when there is one, else bars 1 to 4.
    private void Seed()
    {
        if (_seeded || MeasureCount == 0) return;
        _seeded = true;
        var count = MeasureCount;
        _from = 1;
        _to = Math.Min(DefaultLastMeasure, count);
        if (_state.LoopRegion is not { } loop || loop.EndMs <= loop.StartMs) return;
        var starts = MeasureStarts(Beats);
        var from = 1;
        var to = 1;
        for (var i = 0; i < starts.Count; i++)
        {
            var at = TimeOfBeat(starts[i]);
            if (at <= loop.StartMs) from = i + 1;
            if (at < loop.EndMs) to = i + 1;
        }

        _from = from;
        _to = Math.Max(from, to);
    }

    private static List<int> MeasureStarts(IReadOnlyList<BeatMarker> beats)
    {
        var starts = new List<int>();
        for (var i = 0; i < beats.Count; i++)
        {
            if (beats[i].IsMeasure) starts.Add(i);
        }

        if (beats.Count > 0 && (starts.Count == 0 || starts[0] > 0)) starts.Insert(0, 0);
        return starts;
    }
}
