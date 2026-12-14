using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Core.Domain.Events;
using DotCharter.Core.Domain.Project;
using DotCharter.Localization;
using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Presentation.Dialogs;
using DotCharter.Services.Editing.Maintenance;
using DotCharter.Services.Editing.Sync;
using DotCharter.Tone.Infrastructure.Configuration;
using DotCharter.Tone.Logging;
using DotCharter.Services.State;

namespace DotCharter.Presentation.Screens.Dialogs;

/// <summary>Arrangement ▸ Sync sounds. One instance per open: the arrangement list is read when it opens.</summary>
public sealed class ArrangementSyncViewModel : DialogViewModel<bool>, IArrangementSyncScreen, ICancelableDialog
{
    private readonly IStructureMaintenance _maintenance;
    private readonly ILocalizationService _localization;
    private readonly ProjectState _state;
    private readonly IAppLogger _logger;
    private readonly IReadOnlyList<Arrangement> _arrangements;
    private readonly IList<BeatMarker> _beats;
    private ArrangementSyncFeatures _features = ArrangementSyncFeatures.All;
    private double _fromMeasure = 1;
    private double _toMeasure;
    private int _sourceIndex = -1;
    private int _targetIndex = -1;
    private string _preview = "";
    private bool _canApply;

    public ArrangementSyncViewModel(ProjectState state, IStructureMaintenance maintenance,
        ILocalizationService localization, IAppLogger logger)
    {
        _maintenance = maintenance;
        _state = state;
        _localization = localization;
        _logger = logger;
        _arrangements = state.ActiveProject?.Arrangements.ToList() ?? [];
        Arrangements = _arrangements.Select(a => a.Name).ToList();
        _beats = state.ActiveProject?.Beats.ToList() ?? [];
        MeasureCount = _beats.Count(b => b.IsMeasure);
        _toMeasure = Math.Max(1, MeasureCount);

        var source = state.ActiveArrangement is { } active && _arrangements.Contains(active)
            ? active
            : _arrangements.FirstOrDefault();
        _sourceIndex = source == null ? -1 : IndexOf(source);
        _targetIndex = IndexWhere(a => !ReferenceEquals(a, source));
        RefreshPreview();

        ApplyCommand = new RelayCommand(Apply);
        CancelCommand = new RelayCommand(() => TryCancel());
        SwapCommand = new RelayCommand(Swap);
        logger.Info(AppLogCategory.Events,
            $"Arrangement sync dialog opened. Source='{Source?.Name}', target='{Target?.Name}'.");
    }

    public IReadOnlyList<string> Arrangements { get; }

    public int SourceIndex
    {
        get => _sourceIndex;
        set
        {
            if (SetProperty(ref _sourceIndex, value)) RefreshPreview();
        }
    }

    public int TargetIndex
    {
        get => _targetIndex;
        set
        {
            if (SetProperty(ref _targetIndex, value)) RefreshPreview();
        }
    }

    public bool CopyTechniques
    {
        get => Has(ArrangementSyncFeatures.Techniques);
        set => SetFeature(ArrangementSyncFeatures.Techniques, value);
    }

    public bool CopyFingerings
    {
        get => Has(ArrangementSyncFeatures.Fingerings);
        set => SetFeature(ArrangementSyncFeatures.Fingerings, value);
    }

    public bool CopyHandShapes
    {
        get => Has(ArrangementSyncFeatures.HandShapes);
        set => SetFeature(ArrangementSyncFeatures.HandShapes, value);
    }

    public bool CopyAnchors
    {
        get => Has(ArrangementSyncFeatures.Anchors);
        set => SetFeature(ArrangementSyncFeatures.Anchors, value);
    }

    public int MeasureCount { get; }

    public double FromMeasure
    {
        get => _fromMeasure;
        set
        {
            if (SetProperty(ref _fromMeasure, value)) RefreshPreview();
        }
    }

    public double ToMeasure
    {
        get => _toMeasure;
        set
        {
            if (SetProperty(ref _toMeasure, value)) RefreshPreview();
        }
    }

    public string Preview
    {
        get => _preview;
        private set => SetProperty(ref _preview, value);
    }

    public bool CanApply
    {
        get => _canApply;
        private set => SetProperty(ref _canApply, value);
    }

    public ICommand ApplyCommand { get; }

    public ICommand CancelCommand { get; }

    public ICommand SwapCommand { get; }

    private Arrangement? Source => At(_sourceIndex);

    private Arrangement? Target => At(_targetIndex);

    public bool TryCancel()
    {
        if (!IsClosed) _logger.Info(AppLogCategory.Events, "Arrangement sync dialog canceled.");
        Close(false);
        return true;
    }

    private void Apply()
    {
        if (!CanApply || Source is not { } source || Target is not { } target) return;
        _state.Show(_maintenance.SyncArrangement(source, target, Options()).Result, _localization);
        Close(true);
    }

    private void Swap()
    {
        (_targetIndex, _sourceIndex) = (_sourceIndex, _targetIndex);
        OnPropertyChanged(nameof(SourceIndex));
        OnPropertyChanged(nameof(TargetIndex));
        RefreshPreview();
    }

    private void RefreshPreview()
    {
        if (Source is not { } source || Target is not { } target || ReferenceEquals(source, target))
        {
            Preview = _localization["ArrangementSync_PickTwo"];
            CanApply = false;
            return;
        }

        if (_features == ArrangementSyncFeatures.None)
        {
            Preview = _localization["ArrangementSync_NoFeature"];
            CanApply = false;
            return;
        }

        if (Options() is not { } options)
        {
            Preview = _localization["ArrangementSync_BadRange"];
            CanApply = false;
            return;
        }

        var summary = ArrangementSoundSync.Preview(source, target, options);
        CanApply = summary.WouldChangeAnything;
        var preview = summary.ByPitch ? DescribeByPitch(summary)
            : summary.SharedSounds == 0
            ? _localization["ArrangementSync_NothingShared"]
            : _localization.Format("ArrangementSync_Preview", summary.SharedSounds, summary.SoundsChanged,
                summary.HandShapes, summary.Anchors);
        // A different capo: say how many open-string sounds were skipped, since they sound different there.
        Preview = summary.OpenStringsSkipped == 0
            ? preview
            : preview + "\n" + _localization.Format("ArrangementSync_OpenStringsSkipped", summary.OpenStringsSkipped);
    }

    /// <summary>
    ///     Different strings or tuning: say what carries over AND what stays behind,
    ///     because only the hand travels and re-voiced parts are left alone — except what
    ///     the rule pass carries between occurrences of one re-voiced chord.
    /// </summary>
    private string DescribeByPitch(ArrangementSyncSummary summary)
    {
        var rule = summary.RuleMappings == 0
            ? null
            : _localization.Format("ArrangementSync_PreviewByRule", summary.RuleMappings, summary.RuleFingerings,
                summary.RuleHandShapes, summary.RuleAnchors, summary.RuleConflicts);
        if (summary.SharedSounds == 0) return rule ?? _localization["ArrangementSync_NothingSharedByPitch"];

        var pitch = _localization.Format("ArrangementSync_PreviewByPitch", summary.SharedSounds,
            summary.UnmatchedSounds, summary.SoundsChanged, summary.HandShapes, summary.Anchors,
            summary.HandShapesLeft, summary.AnchorsLeft);
        return rule == null ? pitch : pitch + "\n" + rule;
    }

    /// <summary>The picked kinds of edit and measures; null when the range is not a range of the song.</summary>
    private ArrangementSyncOptions? Options()
    {
        if (MeasureCount == 0) return new ArrangementSyncOptions(_features);
        var range = ArrangementSyncOptions.MeasureRange(_beats, (int)Math.Round(_fromMeasure), (int)Math.Round(_toMeasure));
        return range is { } r ? new ArrangementSyncOptions(_features, r.Start, r.End) : null;
    }

    private bool Has(ArrangementSyncFeatures feature) => (_features & feature) != 0;

    private void SetFeature(ArrangementSyncFeatures feature, bool on)
    {
        var features = on ? _features | feature : _features & ~feature;
        if (features == _features) return;
        _features = features;
        OnPropertyChanged(feature switch
        {
            ArrangementSyncFeatures.Techniques => nameof(CopyTechniques),
            ArrangementSyncFeatures.Fingerings => nameof(CopyFingerings),
            ArrangementSyncFeatures.HandShapes => nameof(CopyHandShapes),
            _ => nameof(CopyAnchors)
        });
        RefreshPreview();
    }

    private Arrangement? At(int index) => index >= 0 && index < _arrangements.Count ? _arrangements[index] : null;

    private int IndexOf(Arrangement arrangement) => IndexWhere(a => ReferenceEquals(a, arrangement));

    private int IndexWhere(Func<Arrangement, bool> match)
    {
        for (var i = 0; i < _arrangements.Count; i++)
            if (match(_arrangements[i])) return i;
        return -1;
    }
}
