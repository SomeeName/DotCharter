using System.Globalization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Presentation.Dialogs;
using DotCharter.Services.Editing.Collisions;
using DotCharter.Services.Editing.Tempo;
using DotCharter.Services.State;
using DotCharter.Tone.Infrastructure.Configuration;

namespace DotCharter.Presentation.Screens.Dialogs;

/// <summary>
///     Tempo map ▸ Tempo ramp: an accelerando or ritardando over a range of beats, written by
///     <see cref="TempoRampEdit" /> as one <see cref="MutateBeatsAction" /> — the Beat dialog's undo step, so notes follow
///     their beats the same way. One instance per open.
/// </summary>
public sealed class TempoRampViewModel : DialogViewModel<bool>, ITempoRampScreen, IDialogSetup<TempoRampRequest>,
    ICancelableDialog
{
    private readonly ChartEditDialogServices _edit;
    private readonly ITempoService _tempo;
    private readonly RelayCommand _apply;
    private int _startMeasure = 1;
    private int _startBeat = 1;
    private int _endMeasure = 2;
    private int _endBeat = 1;
    private double _targetBpm = 120;
    private double _startBpm = 120;
    private bool _startBpmEdited;
    private string _summaryText = "";
    private bool _canApply;

    public TempoRampViewModel(ChartEditDialogServices edit, ITempoService tempo)
    {
        _edit = edit;
        _tempo = tempo;
        _apply = new RelayCommand(Apply, () => CanApply);
        ApplyCommand = _apply;
        CancelCommand = new RelayCommand(() => TryCancel());
    }

    public int StartMeasure
    {
        get => _startMeasure;
        set
        {
            if (SetProperty(ref _startMeasure, value)) Refresh();
        }
    }

    public int StartBeat
    {
        get => _startBeat;
        set
        {
            if (SetProperty(ref _startBeat, value)) Refresh();
        }
    }

    public int EndMeasure
    {
        get => _endMeasure;
        set
        {
            if (SetProperty(ref _endMeasure, value)) Refresh();
        }
    }

    public int EndBeat
    {
        get => _endBeat;
        set
        {
            if (SetProperty(ref _endBeat, value)) Refresh();
        }
    }

    public double TargetBpm
    {
        get => _targetBpm;
        set
        {
            if (SetProperty(ref _targetBpm, value)) Refresh();
        }
    }

    /// <summary>
    ///     The tempo the ramp starts at. While the user has not typed one it is the tempo already on the start beat, and
    ///     it moves with the start beat; a typed one stays put, and Apply writes it onto the start beat.
    /// </summary>
    public double StartBpm
    {
        get => _startBpm;
        set
        {
            if (Math.Abs(value - _startBpm) < 0.0005) return;
            _startBpm = value;
            _startBpmEdited = true;
            Refresh();
        }
    }

    public string SummaryText
    {
        get => _summaryText;
        private set => SetProperty(ref _summaryText, value);
    }

    public bool CanApply
    {
        get => _canApply;
        private set
        {
            if (SetProperty(ref _canApply, value)) _apply.NotifyCanExecuteChanged();
        }
    }

    public ICommand ApplyCommand { get; }

    public ICommand CancelCommand { get; }

    public void Configure(TempoRampRequest request)
    {
        _startMeasure = request.StartMeasure;
        _startBeat = request.StartBeat;
        _endMeasure = request.EndMeasure;
        _endBeat = request.EndBeat;
        var beats = _edit.Editor.Beats;
        var end = TempoRampEdit.BeatIndexOf(beats, request.EndMeasure, request.EndBeat);
        _targetBpm = end >= 0 ? Math.Round(beats[end].Bpm, 3) : 120;
        Refresh();
        _edit.Logger.Info(AppLogCategory.Events,
            $"Tempo ramp dialog opened. Start=M{request.StartMeasure}.{request.StartBeat}, end=M{request.EndMeasure}.{request.EndBeat}.");
    }

    public bool TryCancel()
    {
        if (!IsClosed) _edit.Logger.Info(AppLogCategory.Events, "Tempo ramp dialog cancelled.");
        Close(false);
        return true;
    }

    /// <summary>Re-reads the start tempo and says what Apply will do, or why it cannot.</summary>
    private void Refresh()
    {
        OnPropertyChanged(nameof(StartMeasure));
        OnPropertyChanged(nameof(StartBeat));
        OnPropertyChanged(nameof(EndMeasure));
        OnPropertyChanged(nameof(EndBeat));
        OnPropertyChanged(nameof(TargetBpm));
        var l = _edit.Localization;
        var beats = _edit.Editor.Beats;
        var start = TempoRampEdit.BeatIndexOf(beats, StartMeasure, StartBeat);
        var end = TempoRampEdit.BeatIndexOf(beats, EndMeasure, EndBeat);
        if (!_startBpmEdited && start >= 0) _startBpm = Math.Round(beats[start].Bpm, 3);
        OnPropertyChanged(nameof(StartBpm));
        if (start < 0 || end < 0)
        {
            SummaryText = start < 0
                ? l.Format("Dialog_TempoRamp_NoBeat", StartMeasure, StartBeat)
                : l.Format("Dialog_TempoRamp_NoBeat", EndMeasure, EndBeat);
            CanApply = false;
            return;
        }

        if (end <= start)
        {
            SummaryText = l["Dialog_TempoRamp_EndBeforeStart"];
            CanApply = false;
            return;
        }

        var from = StartBpm;
        SummaryText = Math.Abs(TargetBpm - from) < 0.0005
            ? l.Format("Dialog_TempoRamp_Steady", Bpm(from))
            : l.Format(TargetBpm > from ? "Dialog_TempoRamp_Accel" : "Dialog_TempoRamp_Rit", Bpm(from), Bpm(TargetBpm));
        CanApply = TempoRampEdit.InRange(TargetBpm) && TempoRampEdit.InRange(StartBpm);
    }

    private static string Bpm(double bpm) => bpm.ToString("0.##", CultureInfo.CurrentCulture);

    private void Apply()
    {
        if (_edit.RefuseIfBeatMapLocked("Tempo ramp"))
        {
            Close(false);
            return;
        }

        var beats = _edit.Editor.Beats;
        var start = TempoRampEdit.BeatIndexOf(beats, StartMeasure, StartBeat);
        var end = TempoRampEdit.BeatIndexOf(beats, EndMeasure, EndBeat);
        var oldBeats = SetBpmViewModel.CloneBeats(beats);
        var newBeats = SetBpmViewModel.CloneBeats(beats);
        double? startBpm = _startBpmEdited ? StartBpm : null;
        if (!TempoRampEdit.Apply(newBeats, start, end, TargetBpm, _tempo, startBpm)) return;

        var done = _edit.History.Do(new MutateBeatsAction(beats, oldBeats, newBeats, () =>
        {
            ChartSpacingEnforcer.EnforceProject(_edit.State.ActiveProject, _edit.Config.LoadAppConfig());
            _edit.Editor.RequestRedraw();
        }));
        _edit.Logger.Info(AppLogCategory.Events,
            $"Tempo ramp applied={done}. Beats {start}..{end}, {newBeats[start].Bpm:0.###} -> {TargetBpm:0.###} BPM, " +
            $"startBpmGiven={_startBpmEdited}.");
        Close(done);
    }
}
