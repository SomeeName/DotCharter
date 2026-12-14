using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using DotCharter.Presentation.Contracts.Dialogs;

namespace DotCharter.Presentation.Fakes.Dialogs;

/// <summary>A services-free <see cref="IGpImportScreen" />; Import answers true, Cancel false.</summary>
public sealed class FakeGpImportScreen : FakeDialog<bool>, IGpImportScreen
{
    private int _mode;
    private bool _replaceTempoMap;
    private bool _importToneChanges = true;

    private FakeGpImportScreen(IReadOnlyList<IGpTrackRow> tracks, int mode = 0, string oldFile = "", bool isBusy = false,
        string error = "", bool replaceTempoMap = false, bool tempoMapLocked = false)
    {
        _replaceTempoMap = replaceTempoMap;
        IsTempoMapLocked = tempoMapLocked;
        Tracks = tracks;
        _mode = mode;
        OldFilePath = oldFile;
        IsBusy = isBusy;
        ErrorMessage = error;
        PickOldFileCommand = Disabled();
        ImportCommand = isBusy || tracks.Count == 0 ? Disabled() : Answer(true);
        CancelCommand = Answer(false);
    }

    public static IReadOnlyList<FakeVariant<IGpImportScreen>> Variants { get; } =
    [
        new(FakeVariantNames.Default, Default),
        new(FakeVariantNames.Empty, Empty),
        new(FakeVariantNames.LongText, LongText),
        new(FakeVariantNames.Full, Full),
        new(FakeVariantNames.Busy, Busy),
        new(FakeVariantNames.Error, Error),
        new("TempoMapLocked", TempoMapLocked),
        new("ReplaceMeasures", ReplaceMeasures)
    ];

    private static readonly IReadOnlyList<string> Arrangements = ["Lead", "Rhythm", "Bass"];

    public static FakeGpImportScreen Default() => new(
    [
        new Track("Lead", true, Arrangements, 0),
        new Track("Rhythm", true, Arrangements, 1),
        new Track("Bass", false, Arrangements, 2)
    ]);

    /// <summary>A score with no playable track.</summary>
    public static FakeGpImportScreen Empty() => new([]);

    /// <summary>Diff-compare with its older file and per-track targets showing.</summary>
    public static FakeGpImportScreen LongText() => new(
    [
        new Track("Leadgitarre (alternative Stimmung, zweites Solo mit Whammy-Effekten)", true,
            ["Leadgitarre mit alternativer Stimmung", "リズムギター（ドロップD・カポ2）"], 0),
        new Track("リズムギター（ドロップD・カポ2）", true,
            ["Leadgitarre mit alternativer Stimmung", "リズムギター（ドロップD・カポ2）"], 1)
    ], 2, @"D:\Tabs\Die Ärzte – Schrei nach Liebe (Liveaufnahme, frühere Fassung von 2019).gp");

    /// <summary>A full band score in technique-only mode: the list scrolls, every row has a target.</summary>
    public static FakeGpImportScreen Full() => new(
    [
        .. Enumerable.Range(1, 16).Select(IGpTrackRow (i) => new Track($"Track {i}", i % 3 != 0, Arrangements, i % 3))
    ], 1);

    /// <summary>The score being parsed: every choice and Import are off.</summary>
    public static FakeGpImportScreen Busy() => new([new Track("Lead", true, Arrangements, 0)], isBusy: true);

    /// <summary>A parse that failed: the reason, inside the dialog.</summary>
    public static FakeGpImportScreen Error() => new([new Track("Lead", true, Arrangements, 0)],
        error: "Guitar Pro import failed: the file is not a Guitar Pro 3–7 score.");

    /// <summary>Add-new over a project whose beat map is locked: the tempo choice shows off, with why.</summary>
    /// <summary>Replace-measures: one track, the range showing, no per-track targets.</summary>
    public static FakeGpImportScreen ReplaceMeasures() => new([new Track("Lead", true, Arrangements, 0)], 3)
    {
        RangeFrom = 141,
        RangeTo = 151
    };

    public static FakeGpImportScreen TempoMapLocked() => new([new Track("Lead", true, Arrangements, 0)], tempoMapLocked: true);

    public bool IsAddNewMode
    {
        get => _mode == 0;
        set => SetMode(0, value);
    }

    public bool IsTechniqueOnlyMode
    {
        get => _mode == 1;
        set => SetMode(1, value);
    }

    public bool IsDiffCompareMode
    {
        get => _mode == 2;
        set => SetMode(2, value);
    }

    public bool IsReplaceMeasuresMode
    {
        get => _mode == 3;
        set => SetMode(3, value);
    }

    public bool ShowsMeasureRange => _mode == 3;

    public bool IsReplaceNotesMode
    {
        get => _mode == 4;
        set => SetMode(4, value);
    }

    public bool ShowsReplaceNotesTarget => _mode == 4;

    public IReadOnlyList<string> ArrangementNames { get; } = ["Lead", "Rhythm", "Bass"];

    public int ReplaceNotesTargetIndex { get; set; }

    public double RangeFrom { get; set; } = 1;

    public double RangeTo { get; set; } = 1;

    public bool RequiresOldFile => _mode == 2;

    public string OldFilePath { get; }

    public ICommand PickOldFileCommand { get; }

    public bool RequiresTargetSelection => _mode is 1 or 2;

    public bool ShowsTempoMapChoice => _mode == 0;

    public bool ShowsKeepTabCopy => _mode is 0 or 4;

    public bool KeepTabCopy { get; set; } = true;

    public string TabCopyNote => "";

    public bool HasTabCopyNote => false;

    public bool ReplaceTempoMap
    {
        get => _replaceTempoMap;
        set => SetProperty(ref _replaceTempoMap, value);
    }

    public bool ImportToneChanges
    {
        get => _importToneChanges;
        set => SetProperty(ref _importToneChanges, value);
    }

    public bool IsTempoMapLocked { get; }

    public bool HasTracks => Tracks.Count > 0;

    public IReadOnlyList<IGpTrackRow> Tracks { get; }

    public bool IsBusy { get; }

    public string ErrorMessage { get; }

    public ICommand ImportCommand { get; }

    public ICommand CancelCommand { get; }

    private void SetMode(int mode, bool on)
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
    }

    private sealed class Track(string name, bool selected, IReadOnlyList<string> targets, int target)
        : ObservableObject, IGpTrackRow
    {
        private bool _isSelected = selected;
        private int _targetIndex = target;

        public string Name { get; } = name;

        public bool IsSelected
        {
            get => _isSelected;
            set => SetProperty(ref _isSelected, value);
        }

        public IReadOnlyList<string> Targets { get; } = targets;

        public int TargetIndex
        {
            get => _targetIndex;
            set => SetProperty(ref _targetIndex, value);
        }
    }
}
