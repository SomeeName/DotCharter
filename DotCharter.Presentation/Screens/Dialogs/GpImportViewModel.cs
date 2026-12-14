using DotCharter.Services.Editing.ChordShapes;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Core.Domain.Project;
using DotCharter.Localization;
using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Presentation.Dialogs;
using DotCharter.Services.Import.GuitarPro;
using DotCharter.Services.Infrastructure.Storage;
using DotCharter.Services.Infrastructure.Configuration;
using DotCharter.Tone.Infrastructure.Configuration;
using DotCharter.Tone.Infrastructure.Storage;
using DotCharter.Tone.Logging;
using DotCharter.Services.Parsing.GuitarPro;
using DotCharter.Services.State;

namespace DotCharter.Presentation.Screens.Dialogs;

/// <summary>
///     File ▸ Import ▸ Guitar Pro. One instance per open, on the track list the
///     launcher read. Parsing the score is seconds of work, so it runs off the
///     UI thread; applying it touches the live project, so <see cref="GpImportApplier" />
///     does that on it.
/// </summary>
public sealed partial class GpImportViewModel : DialogViewModel<bool>, IGpImportScreen, IDialogSetup<GpImportRequest>,
    ICancelableDialog
{
    private readonly GpImportApplier _applier;
    private readonly IFileStorageService _storage;
    private readonly IConfigurationService _config;
    private readonly ProjectState _state;
    private readonly IAppLogger _logger;
    private readonly ILocalizationService _localization;
    private readonly AsyncRelayCommand _import;
    private readonly GpImporterFactory _importers;
    private IReadOnlyList<TrackRow> _tracks = [];
    private IReadOnlyList<Arrangement> _arrangements = [];
    private string _filePath = "";
    private GpImportMode _mode = GpImportMode.AddNew;
    private string _oldFilePath = "";
    private string _errorMessage = "";
    private bool _isBusy;
    private bool _replaceTempoMap = true;
    private bool _importToneChanges = true;
    private bool _keepTabCopy = true;
    private string _tabCopyNote = "";
    private bool _isTempoMapLocked;
    private double _rangeFrom = 1;
    private double _rangeTo = 1;
    private int _replaceNotesTarget = -1;
    private CancellationTokenSource? _cts;

    /// <summary>The <c>importers</c> factory is replaceable so a test can hold a parse in flight or make one throw.</summary>
    public GpImportViewModel(GpImportApplier applier, IFileStorageService storage, IConfigurationService config,
        ProjectState state, IAppLogger logger, ILocalizationService localization, GpImporterFactory? importers = null)
    {
        _importers = importers ?? new GpImporterFactory(FixedChordNamingPolicy.Default, config);
        _applier = applier;
        _storage = storage;
        _config = config;
        _state = state;
        _logger = logger;
        _localization = localization;
        _import = new AsyncRelayCommand(ImportAsync, () => !IsBusy && _tracks.Any(t => t.IsSelected));
        PickOldFileCommand = new AsyncRelayCommand(PickOldFileAsync);
        CancelCommand = new RelayCommand(() => TryCancel());
    }

    public bool IsAddNewMode
    {
        get => _mode == GpImportMode.AddNew;
        set => SetMode(GpImportMode.AddNew, value);
    }

    public bool IsTechniqueOnlyMode
    {
        get => _mode == GpImportMode.TechniqueOnly;
        set => SetMode(GpImportMode.TechniqueOnly, value);
    }

    public bool IsDiffCompareMode
    {
        get => _mode == GpImportMode.DiffCompare;
        set => SetMode(GpImportMode.DiffCompare, value);
    }

    public bool IsReplaceMeasuresMode
    {
        get => _mode == GpImportMode.ReplaceMeasures;
        set => SetMode(GpImportMode.ReplaceMeasures, value);
    }

    public bool ShowsMeasureRange => _mode == GpImportMode.ReplaceMeasures;

    public bool IsReplaceNotesMode
    {
        get => _mode == GpImportMode.ReplaceNotes;
        set => SetMode(GpImportMode.ReplaceNotes, value);
    }

    public bool ShowsReplaceNotesTarget => _mode == GpImportMode.ReplaceNotes;

    public IReadOnlyList<string> ArrangementNames { get; private set; } = [];

    public int ReplaceNotesTargetIndex
    {
        get => _replaceNotesTarget;
        set => SetProperty(ref _replaceNotesTarget, value);
    }

    public double RangeFrom
    {
        get => _rangeFrom;
        set => SetProperty(ref _rangeFrom, value);
    }

    public double RangeTo
    {
        get => _rangeTo;
        set => SetProperty(ref _rangeTo, value);
    }

    public bool RequiresOldFile => _mode == GpImportMode.DiffCompare;

    public string OldFilePath
    {
        get => _oldFilePath;
        private set => SetProperty(ref _oldFilePath, value);
    }

    public ICommand PickOldFileCommand { get; }

    public bool RequiresTargetSelection => _mode is GpImportMode.TechniqueOnly or GpImportMode.DiffCompare;

    public bool ShowsTempoMapChoice => _mode == GpImportMode.AddNew;

    public bool ReplaceTempoMap
    {
        get => _replaceTempoMap;
        set => SetProperty(ref _replaceTempoMap, value);
    }

    /// <summary>Add-new and replace-notes can store a copy of the file with the project.</summary>
    public bool ShowsKeepTabCopy => _mode is GpImportMode.AddNew or GpImportMode.ReplaceNotes;

    /// <summary>Store a copy of the tab with the project. On unless the file is too large to store unasked.</summary>
    public bool KeepTabCopy
    {
        get => _keepTabCopy;
        set => SetProperty(ref _keepTabCopy, value);
    }

    /// <summary>Why the copy is off, or what it leaves out; empty when there is nothing to say.</summary>
    public string TabCopyNote
    {
        get => _tabCopyNote;
        private set
        {
            if (SetProperty(ref _tabCopyNote, value)) OnPropertyChanged(nameof(HasTabCopyNote));
        }
    }

    public bool HasTabCopyNote => _tabCopyNote.Length > 0;

    public bool ImportToneChanges
    {
        get => _importToneChanges;
        set => SetProperty(ref _importToneChanges, value);
    }

    public bool IsTempoMapLocked
    {
        get => _isTempoMapLocked;
        private set => SetProperty(ref _isTempoMapLocked, value);
    }

    public bool HasTracks => _tracks.Count > 0;

    public IReadOnlyList<IGpTrackRow> Tracks => _tracks;

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value)) _import.NotifyCanExecuteChanged();
        }
    }

    public string ErrorMessage
    {
        get => _errorMessage;
        private set => SetProperty(ref _errorMessage, value);
    }

    public ICommand ImportCommand => _import;

    public ICommand CancelCommand { get; }

    internal GpImportMode Mode => _mode;

    public void Configure(GpImportRequest request)
    {
        _filePath = request.FilePath;
        _arrangements = [.. _state.ActiveProject?.Arrangements ?? []];
        ReplaceTempoMap = GpImportApplier.DefaultReplacesTempoMap(_state.ActiveProject);
        IsTempoMapLocked = _state.ActiveProject?.IsBeatMapLocked == true;
        ImportToneChanges = _config.LoadAppConfig().GpImportToneChanges;
        PlanTabCopy();
        var names = _arrangements.Select(a => a.Name).ToList();
        ArrangementNames = names;
        OnPropertyChanged(nameof(ArrangementNames));
        var activeIndex = _state.ActiveArrangement is { } active ? _arrangements.ToList().IndexOf(active) : -1;
        ReplaceNotesTargetIndex = activeIndex >= 0 ? activeIndex : names.Count > 0 ? 0 : -1;
        _tracks = [.. request.Tracks.Select(t => new TrackRow(t.Id, t.Name, names, OnTrackChanged))];
        OnPropertyChanged(nameof(Tracks));
        OnPropertyChanged(nameof(HasTracks));
        _import.NotifyCanExecuteChanged();
        _logger.Info(AppLogCategory.Import,
            $"Guitar Pro track list loaded from '{_filePath}'. Tracks={_tracks.Count}: {string.Join(", ", _tracks.Select(t => $"{t.Id}:{t.Name}"))}.");
    }

    /// <summary>A parse in flight is cancelled instead: it cannot be interrupted, but nothing of it is applied.</summary>
    public bool TryCancel()
    {
        if (IsBusy)
        {
            _logger.Info(AppLogCategory.Import, $"Guitar Pro import cancellation requested. File='{_filePath}'.");
            _cts?.Cancel();
            return false;
        }

        if (!IsClosed) _logger.Info(AppLogCategory.Import, $"Guitar Pro import canceled. File='{_filePath}'.");
        Close(false);
        return true;
    }

    private void SetMode(GpImportMode mode, bool on)
    {
        if (!on || _mode == mode) return;
        _mode = mode;
        OnPropertyChanged(nameof(IsAddNewMode));
        OnPropertyChanged(nameof(IsTechniqueOnlyMode));
        OnPropertyChanged(nameof(IsDiffCompareMode));
        OnPropertyChanged(nameof(IsReplaceMeasuresMode));
        OnPropertyChanged(nameof(ShowsMeasureRange));
        OnPropertyChanged(nameof(IsReplaceNotesMode));
        OnPropertyChanged(nameof(ShowsReplaceNotesTarget));
        OnPropertyChanged(nameof(RequiresOldFile));
        OnPropertyChanged(nameof(RequiresTargetSelection));
        OnPropertyChanged(nameof(ShowsTempoMapChoice));
        OnPropertyChanged(nameof(ShowsKeepTabCopy));
    }

    /// <summary>A file over 50 MB is stored only when the box is ticked (that tick is the confirmation); a large .gp is stored without its audio.</summary>
    private void PlanTabCopy()
    {
        KeepTabCopy = true;
        TabCopyNote = "";
        if (ProjectTabStore.TryPlan(_filePath) is not { } plan) return;
        const double mb = 1024.0 * 1024.0;
        if (plan.NeedsConfirm)
        {
            KeepTabCopy = false;
            TabCopyNote = _localization.Format("Dialog_GpImport_KeepTabCopy_Large", Math.Round(plan.BytesToStore / mb));
        }
        else if (plan.StripsAudio)
        {
            TabCopyNote = _localization.Format("Dialog_GpImport_KeepTabCopy_Stripped", Math.Round(plan.Bytes / mb), Math.Round(plan.BytesToStore / mb));
        }
    }

    private void OnTrackChanged() => _import.NotifyCanExecuteChanged();

    private async Task PickOldFileAsync()
    {
        var path = await _storage.OpenFilePickerAsync(_localization["Picker_SelectGpFile"],
            [FilePickerFilters.GuitarPro, FilePickerFilters.AllFiles], _config.LoadAppConfig().LastGpDir);
        if (string.IsNullOrEmpty(path)) return;
        OldFilePath = path;
        _config.RememberDirectory(path, (c, d) => c.LastGpDir = d);
    }

    private async Task ImportAsync()
    {
        if (IsBusy) return;
        ErrorMessage = "";
        var selected = _tracks.Where(t => t.IsSelected).ToList();
        var ids = selected.Select(t => t.Id).ToList();
        var (mode, filePath, oldFilePath, replaceTempoMap) = (_mode, _filePath, _oldFilePath, _replaceTempoMap);
        var keepTabCopy = _keepTabCopy && ShowsKeepTabCopy;
        var projectAudio = ProjectAudioLocator.TryResolve(_state.CurrentProjectPath, _state.ActiveProject?.AudioFileName);
        var range = new GpMeasureRange((int)Math.Round(_rangeFrom), (int)Math.Round(_rangeTo));
        _logger.Info(AppLogCategory.Import,
            $"Guitar Pro import requested. Mode={mode}, file='{filePath}', oldFile='{oldFilePath}', selectedTrackIds={string.Join(",", ids)}, replaceTempoMap={replaceTempoMap}, range={range.From}-{range.To}.");
        if (mode == GpImportMode.DiffCompare && string.IsNullOrEmpty(oldFilePath))
        {
            ErrorMessage = _localization["Status_GpImport_DiffNeedsOldFile"];
            return;
        }

        var importToneChanges = _importToneChanges;
        _config.Update(c => c.GpImportToneChanges = importToneChanges);
        var settings = GpImportSettings.FromConfig(_config.LoadAppConfig()) with
        {
            ImportToneChanges = mode == GpImportMode.AddNew && importToneChanges
        };
        using var cts = new CancellationTokenSource();
        _cts = cts;
        IsBusy = true;
        try
        {
            var parsed = await Task.Run(() =>
            {
                var importer = _importers.Create();
                var sourceIds = mode == GpImportMode.DiffCompare ? importer.GetAvailableTracks(filePath).Select(t => t.Id).ToList() : ids;
                var newer = _importers.Parse(filePath, sourceIds, settings);
                // Hashing the audio is file work, so it runs here, off the UI thread, before the import applies.
                if (mode == GpImportMode.AddNew && replaceTempoMap)
                    newer.Metadata.UsesTabAudio = GpTabAudio.IsProjectAudio(newer.Metadata, filePath, projectAudio);
                var older = mode == GpImportMode.DiffCompare
                    ? _importers.Parse(oldFilePath, importer.GetAvailableTracks(oldFilePath).Select(t => t.Id).ToList(), settings)
                    : null;
                return (Newer: newer, Older: older);
            }, cts.Token);
            cts.Token.ThrowIfCancellationRequested();

            _applier.Apply(mode, filePath, [.. selected.Select(t => new GpTrackTarget(t.Id, t.Name, TargetOf(t, mode)))],
                parsed.Newer, parsed.Older, replaceTempoMap, mode == GpImportMode.ReplaceMeasures ? range : null,
                keepTabCopy: keepTabCopy, allowLargeTabCopy: true);
        }
        catch (OperationCanceledException)
        {
            _logger.Info(AppLogCategory.Import,
                $"Guitar Pro import cancelled before anything was applied. File='{filePath}'.");
            Close(false);
            return;
        }
        catch (Exception ex)
        {
            _logger.Error(AppLogCategory.Import,
                $"Guitar Pro import failed. Mode={mode}, file='{filePath}', selectedTrackIds={string.Join(",", ids)}.", ex);
            ErrorMessage = _localization.Format("Status_GpImportFailed", ex.Message);
            return;
        }
        finally
        {
            IsBusy = false;
            _cts = null;
        }

        Close(true);
    }

    private Arrangement? TargetOf(TrackRow track, GpImportMode mode)
    {
        var index = mode == GpImportMode.ReplaceNotes ? _replaceNotesTarget : track.TargetIndex;
        return index >= 0 && index < _arrangements.Count ? _arrangements[index] : null;
    }
}
