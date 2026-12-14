using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Core.Domain.Events;
using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Presentation.Dialogs;
using DotCharter.Services.Editing.Collisions;
using DotCharter.Services.Editing.Tempo;
using DotCharter.Services.State;
using DotCharter.Tone.Infrastructure.Configuration;

namespace DotCharter.Presentation.Screens.Dialogs;

/// <summary>
///     One beat of the grid: tempo, time signature, anchor and a fermata hold, and the tempo point's transition,
///     "keep later beats in place" and delete. The Beat dialog and the timeline's tempo lane share it. One instance per open.
/// </summary>
public sealed class BeatViewModel : DialogViewModel<bool>, IBeatScreen, IDialogSetup<BeatRequest>, ICancelableDialog
{
    private readonly ChartEditDialogServices _edit;
    private readonly ITempoService _tempo;
    private BeatMarker? _target;
    private int _index = -1;
    private double _bpm;
    private int _beatsInMeasure;
    private int _noteDenominator;
    private bool _isAnchor;
    private bool _isProgressive;
    private bool _keepLaterBeats;
    private bool _canDeletePoint;
    private string _heldByAnchor = "";
    private bool _holdFermata;
    private double _fermataAmount = DefaultFermataFactor;
    private bool _fermataInMs;
    private bool _keepLaterBeatsInPlace;

    /// <summary>The hold a new fermata starts at: half as long again, a medium Guitar Pro fermata.</summary>
    public const double DefaultFermataFactor = 1.5;

    public BeatViewModel(ChartEditDialogServices edit, ITempoService tempo)
    {
        _edit = edit;
        _tempo = tempo;
        SaveCommand = new RelayCommand(Save);
        CancelCommand = new RelayCommand(() => TryCancel());
        DeletePointCommand = new RelayCommand(DeletePoint);
    }

    public double Bpm
    {
        get => _bpm;
        set => SetProperty(ref _bpm, value);
    }

    public int BeatsInMeasure
    {
        get => _beatsInMeasure;
        set => SetProperty(ref _beatsInMeasure, value);
    }

    public int NoteDenominator
    {
        get => _noteDenominator;
        set => SetProperty(ref _noteDenominator, value);
    }

    public bool IsAnchor
    {
        get => _isAnchor;
        set => SetProperty(ref _isAnchor, value);
    }

    public bool IsProgressive
    {
        get => _isProgressive;
        set => SetProperty(ref _isProgressive, value);
    }

    public bool KeepLaterBeats
    {
        get => _keepLaterBeats;
        set
        {
            if (SetProperty(ref _keepLaterBeats, value)) _edit.State.EditorUi.KeepLaterBeatsInPlace = value;
        }
    }

    public bool CanDeletePoint
    {
        get => _canDeletePoint;
        private set => SetProperty(ref _canDeletePoint, value);
    }

    public ICommand DeletePointCommand { get; }

    public string HeldByAnchor
    {
        get => _heldByAnchor;
        private set => SetProperty(ref _heldByAnchor, value);
    }

    public bool HoldFermata
    {
        get => _holdFermata;
        set => SetProperty(ref _holdFermata, value);
    }

    public double FermataAmount
    {
        get => _fermataAmount;
        set => SetProperty(ref _fermataAmount, value);
    }

    public bool FermataInMs
    {
        get => _fermataInMs;
        set => SetProperty(ref _fermataInMs, value);
    }

    public bool KeepLaterBeatsInPlace
    {
        get => _keepLaterBeatsInPlace;
        set => SetProperty(ref _keepLaterBeatsInPlace, value);
    }

    public ICommand SaveCommand { get; }

    public ICommand CancelCommand { get; }

    public void Configure(BeatRequest request)
    {
        var beat = request.Beat;
        _target = beat;
        _index = request.Index;
        Bpm = beat.Bpm;
        BeatsInMeasure = beat.BeatsInMeasure;
        NoteDenominator = beat.NoteDenominator;
        IsAnchor = beat.IsAnchor;
        var point = TempoPoints.At(TempoPoints.Find(_edit.Editor.Beats), _index);
        IsProgressive = point is { Transition: TempoTransition.Progressive };
        KeepLaterBeats = _edit.State.EditorUi.KeepLaterBeatsInPlace;
        CanDeletePoint = _index > 0 && point is not null;
        HeldByAnchor = HeldBy(_edit.Editor.Beats, _index);
        _edit.Logger.Info(AppLogCategory.Events,
            $"Beat dialog opened. Index={_index}, timeMs={beat.Time:0.###}, bpm={beat.Bpm:0.###}, anchor={beat.IsAnchor}, " +
            $"measure={beat.IsMeasure}, beatsInMeasure={beat.BeatsInMeasure}, denominator={beat.NoteDenominator}.");
    }

    public bool TryCancel()
    {
        if (!IsClosed) _edit.Logger.Info(AppLogCategory.Events, $"Beat dialog closed. TargetIndex={_index}.");
        Close(false);
        return true;
    }

    private void Save()
    {
        if (_edit.RefuseIfBeatMapLocked("Beat dialog save"))
        {
            Close(false);
            return;
        }

        var saved = false;
        if (_target != null && _index >= 0 && _index < _edit.Editor.Beats.Count)
        {
            var applied = Apply(_index);
            if (applied == null) return; // the fermata could not be held: the message says why, the dialog stays open
            saved = applied.Value;
        }

        if (!IsClosed) _edit.Logger.Info(AppLogCategory.Events, $"Beat dialog closed. TargetIndex={_index}.");
        Close(saved);
    }

    /// <summary>The edit as one undo step: true when it went in, false when the history refused it, null when the fermata
    ///     could not be held (nothing changed).</summary>
    private bool? Apply(int index)
    {
        var beats = _edit.Editor.Beats;
        var oldBeats = SetBpmViewModel.CloneBeats(beats);
        var newBeats = SetBpmViewModel.CloneBeats(beats);
        var transition = IsProgressive ? TempoTransition.Progressive : TempoTransition.Constant;
        var recalculated = BeatPropertiesEdit.Apply(oldBeats, newBeats, index,
            new BeatProperties(Bpm, BeatsInMeasure, NoteDenominator, IsAnchor, transition, KeepLaterBeats), _tempo);
        if (HoldFermata)
        {
            var extra = FermataInMs ? FermataAmount : FermataEdit.ExtraMsForFactor(newBeats, index, FermataAmount);
            var held = FermataEdit.Apply(newBeats, index, extra, KeepLaterBeatsInPlace);
            if (held != FermataEditResult.Applied)
            {
                _edit.Logger.Info(AppLogCategory.Events, $"Beat dialog fermata refused. Index={index}, extraMs={extra:0.###}, result={held}.");
                _edit.State.SetMessage(_edit.Localization[FermataRefusalKey(held)], StatusSeverity.Warning);
                return null;
            }
        }

        if (!Commit(beats, oldBeats, newBeats)) return false;

        _edit.Logger.Info(AppLogCategory.Events,
            $"Beat dialog saved. Index={index}, oldTimeMs={oldBeats[index].Time:0.###}, newTimeMs={newBeats[index].Time:0.###}, " +
            $"oldBpm={oldBeats[index].Bpm:0.###}, newBpm={newBeats[index].Bpm:0.###}, anchor={newBeats[index].IsAnchor}, " +
            $"beatsInMeasure={newBeats[index].BeatsInMeasure}, denominator={newBeats[index].NoteDenominator}, " +
            $"recalculated={recalculated}, transition={transition}, keepLaterBeats={KeepLaterBeats}, fermata={HoldFermata}, " +
            $"fermataAmount={FermataAmount:0.###}, inMs={FermataInMs}, fermataKeepLater={KeepLaterBeatsInPlace}.");
        return true;
    }

    // The first anchor after the beat: a tempo change re-spaces the beats up to it and never moves it.
    private string HeldBy(IList<BeatMarker> beats, int index)
    {
        for (var i = index + 1; i < beats.Count; i++)
        {
            if (!beats[i].IsAnchor) continue;
            return TempoRampEdit.MeasureAndBeatOf(beats, i) is { } at
                ? _edit.Localization.Format("Dialog_Beat_HeldByAnchor", at.Measure)
                : "";
        }

        return "";
    }

    private void DeletePoint()
    {
        if (_edit.RefuseIfBeatMapLocked("Beat dialog delete tempo point"))
        {
            Close(false);
            return;
        }

        var beats = _edit.Editor.Beats;
        var deleted = false;
        if (CanDeletePoint && _index < beats.Count)
        {
            var oldBeats = SetBpmViewModel.CloneBeats(beats);
            var newBeats = SetBpmViewModel.CloneBeats(beats);
            deleted = TempoLaneEdit.DeletePoint(newBeats, _index, KeepLaterBeats) && Commit(beats, oldBeats, newBeats);
        }

        _edit.Logger.Info(AppLogCategory.Events,
            $"Beat dialog deleted the tempo point. Index={_index}, deleted={deleted}, keepLaterBeats={KeepLaterBeats}.");
        Close(deleted);
    }

    private bool Commit(IList<BeatMarker> beats, List<BeatMarker> oldBeats, List<BeatMarker> newBeats) =>
        _edit.History.Do(new MutateBeatsAction(beats, oldBeats, newBeats, () =>
        {
            ChartSpacingEnforcer.EnforceProject(_edit.State.ActiveProject, _edit.Config.LoadAppConfig());
            _edit.Editor.RequestRedraw();
        }));

    private static string FermataRefusalKey(FermataEditResult result) => result switch
    {
        FermataEditResult.NoSuchBeat => "Status_Fermata_LastBeat",
        FermataEditResult.BadLength => "Status_Fermata_BadLength",
        FermataEditResult.NothingToHold => "Status_Fermata_NothingToHold",
        _ => "Status_Fermata_NoRoom"
    };
}
