using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Localization;
using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Presentation.Dialogs;
using DotCharter.Services.Editing.Maintenance;
using DotCharter.Tone.Diagnostics;
using DotCharter.Tone.Infrastructure.Configuration;
using DotCharter.Tone.Logging;
using DotCharter.Services.State;

namespace DotCharter.Presentation.Screens.Dialogs;

/// <summary>
///     Tools ▸ Generate difficulty levels. The rules live in
///     <c>LevelGenerationService</c>; this dialog asks how many levels and hands
///     the work to <see cref="IPowerToolMaintenance" />, which records it as ONE
///     undoable snapshot. It stays open for the run: the modal scrim and
///     <c>GlobalChordGate</c> are what stop the live project being edited between
///     that snapshot and the apply. It also stays open AFTER a finished run, so the
///     table of notes and chords per phrase and level shows the new levels;
///     the footer button then reads Close.
/// </summary>
public sealed class LevelGenerationViewModel : DialogViewModel<bool>, ILevelGenerationScreen, ICancelableDialog
{
    /// <summary>Rocksmith's own DD ladders top out around here.</summary>
    private const int MaxLevels = 20;

    /// <summary>Stable, so a second run replaces the status-bar pill rather than stacking one.</summary>
    private const string StatusTaskId = "level-generation";

    private readonly IPowerToolMaintenance _maintenance;
    private readonly ILocalizationService _localization;
    private readonly ProjectState _state;
    private readonly IAppLogger _logger;
    private readonly IStatusBarService? _statusBar;
    private double _levelCount = 5;
    private bool _isBusy;
    private double _progress;
    private string _progressLabel = "";
    private bool _generated;
    private IReadOnlyList<string> _levelHeaders = [];
    private IReadOnlyList<ILevelCountRow> _countRows = [];

    public LevelGenerationViewModel(IPowerToolMaintenance maintenance, ProjectState state,
        ILocalizationService localization, IAppLogger logger, IStatusBarService? statusBar = null)
    {
        _maintenance = maintenance;
        _state = state;
        _localization = localization;
        _logger = logger;
        _statusBar = statusBar;
        ApplyCommand = new AsyncRelayCommand(ApplyAsync);
        CancelCommand = new RelayCommand(() => TryCancel());

        // Regenerating over a levelled chart re-derives every level, so say what is replaced.
        if (state.ActiveArrangement is { } arrangement)
        {
            Subtitle = localization.Format("Dialog_GenerateLevels_Subtitle", arrangement.Name, arrangement.Levels.Count);
            logger.Info(AppLogCategory.Editing,
                $"Level-generation dialog opened. Arrangement='{arrangement.Name}', currentLevels={arrangement.Levels.Count}.");
        }

        RefreshCounts();
    }

    public string Subtitle { get; } = "";

    public double LevelCount
    {
        get => _levelCount;
        set => SetProperty(ref _levelCount, value);
    }

    public double Minimum => 2;

    public double Maximum => MaxLevels;

    public bool IsBusy
    {
        get => _isBusy;
        private set => SetProperty(ref _isBusy, value);
    }

    public double Progress
    {
        get => _progress;
        private set => SetProperty(ref _progress, value);
    }

    public string ProgressLabel
    {
        get => _progressLabel;
        private set => SetProperty(ref _progressLabel, value);
    }

    public string CancelLabel => _localization[_generated ? "Action_Close" : "Action_Cancel"];

    public IReadOnlyList<string> LevelHeaders
    {
        get => _levelHeaders;
        private set => SetProperty(ref _levelHeaders, value);
    }

    public IReadOnlyList<ILevelCountRow> CountRows
    {
        get => _countRows;
        private set
        {
            if (SetProperty(ref _countRows, value)) OnPropertyChanged(nameof(HasCounts));
        }
    }

    public bool HasCounts => _countRows.Count > 0;

    public ICommand ApplyCommand { get; }

    public ICommand CancelCommand { get; }

    /// <summary>Refused mid-run: closing would only hide a stall that is still happening.</summary>
    public bool TryCancel()
    {
        if (IsBusy) return false;
        Close(_generated);
        return true;
    }

    /// <summary>Re-reads the counts of the active arrangement: on open, and after a run replaced its levels.</summary>
    private void RefreshCounts()
    {
        var (headers, rows) = LevelCountTable.Build(_state.ActiveArrangement, _localization);
        LevelHeaders = headers;
        CountRows = rows;
    }

    private async Task ApplyAsync()
    {
        if (IsBusy) return;
        var levels = (int)Math.Round(Math.Clamp(LevelCount, Minimum, Maximum));
        var finished = false;

        IsBusy = true;
        Progress = 0;
        ProgressLabel = _localization.Format("Dialog_GenerateLevels_Progress", 0, levels);
        _statusBar?.BeginTask(StatusTaskId, _localization["Status_GeneratingLevels"], indeterminate: false);
        try
        {
            var progress = new Progress<LevelGenerationProgress>(step =>
            {
                Progress = step.Fraction;
                ProgressLabel = _localization.Format("Dialog_GenerateLevels_Progress", step.CompletedLevels, step.TotalLevels);
                _statusBar?.ReportProgress(StatusTaskId, step.Fraction);
            });

            // The outcome goes on ProjectState's status line.
            _state.Show(await _maintenance.GenerateLevelsAsync(levels, progress), _localization);
            finished = true;
            _generated = true;
            RefreshCounts();
            OnPropertyChanged(nameof(CancelLabel));
        }
        finally
        {
            _statusBar?.CompleteTask(StatusTaskId);
            IsBusy = false;
            Progress = 0;
            ProgressLabel = "";
            // A failed run closes; a finished one stays so the refreshed table can be read, and Close answers true.
            if (!finished) Close(false);
        }
    }
}
