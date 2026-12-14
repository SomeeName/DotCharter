using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Services.Editing.Quality;
using DotCharter.Services.Export.Validation;

namespace DotCharter.UI.ViewModels.Editor.Inspector;

/// <summary>The v3 Issues area's chips: which findings the list shows.</summary>
public enum IssueChip
{
    All,
    Blocking,
    Warnings,
    AutoFixable,
    Ignored
}

/// <summary>One line of the v3 Issues list: a heading ("Blocking", "Warnings") or a finding with its code, words and tail.</summary>
public sealed partial class IssuesV3Line : ObservableObject
{
    private IssuesV3Line(string heading) => Heading = heading;

    private IssuesV3Line(string code, string message, string tail, bool blocking)
    {
        Code = code;
        Message = message;
        Tail = tail;
        IsBlocking = blocking;
    }

    public static IssuesV3Line HeadingOf(string text) => new(text);

    /// <summary>A finding of the arrangement on screen (a group stands for its findings; its tail is "×4").</summary>
    public static IssuesV3Line Of(IssueListRow row, bool blocking, string ignoredBy = "") =>
        new(row.Issue.Code, row.Message, row.IsGroup ? row.CountText : row.Stamp, blocking) { Row = row, IgnoredBy = ignoredBy };

    /// <summary>A finding of the whole-project check.</summary>
    public static IssuesV3Line Of(ProjectFindingRow row) =>
        new(row.Finding.Code, row.Title, row.Stamp, row.Finding.Severity == QualitySeverity.Error) { Project = row };

    public string Heading { get; } = "";
    public bool IsHeading => Heading.Length > 0;
    public bool IsFinding => !IsHeading;
    public string Code { get; } = "";
    public string Message { get; } = "";

    /// <summary>The sound's number, "0:00" (a time) or "×4" (a group).</summary>
    public string Tail { get; } = "";

    public bool IsBlocking { get; }
    public bool IsWarning => IsFinding && !IsBlocking;
    public IssueListRow? Row { get; private init; }
    public ProjectFindingRow? Project { get; private init; }

    /// <summary>An ignored finding's who and when: "Ignored by an AI app (MCP) · 10.12.2026 14:02"; empty for the others.</summary>
    public string IgnoredBy { get; private init; } = "";

    public bool HasIgnoredBy => IgnoredBy.Length > 0;

    [ObservableProperty] private bool _isCurrent;

    public override string ToString() => IsHeading ? Heading : $"{Code} {Message}";
}

/// <summary>
///     The v3 Issues area (the design's list view) over the Issues tab's own lists: the arrangement on screen
///     (<see cref="InspectorIssuesViewModel.Rows" />) or the whole project (<see cref="ProjectFindingsList" />), filtered
///     by the chips (all, what blocks the export, warnings, what has a fix, what is ignored) and split under Blocking and
///     Warnings headings. The current line's detail and every verb are the Issues tab's: jump, its fix menu, ignore,
///     check export, fix chart errors (asked first) and refresh.
/// </summary>
public sealed partial class IssuesV3ViewModel : ObservableObject
{
    private readonly InspectorIssuesViewModel _issues;
    private readonly ExportReadinessViewModel _readiness;
    private readonly ProjectState _state;
    private readonly ILocalizationService _localization;
    private bool _showedIgnored;

    public IssuesV3ViewModel(InspectorIssuesViewModel issues, ExportReadinessViewModel readiness, ProjectState state, ILocalizationService localization)
    {
        _issues = issues;
        _readiness = readiness;
        _state = state;
        _localization = localization;
        issues.Rows.Items.CollectionChanged += OnListChanged;
        issues.PropertyChanged += OnIssuesChanged;
        readiness.ProjectFindings.Items.CollectionChanged += OnListChanged;
        state.PropertyChanged += OnStateChanged;
        Rebuild();
    }

    public ObservableCollection<IssuesV3Line> Lines { get; } = [];

    /// <summary>The Issues tab, for the detail's fix menu and its auto-fix question.</summary>
    public InspectorIssuesViewModel Issues => _issues;

    public ProjectFindingsList ProjectFindings => _readiness.ProjectFindings;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAll), nameof(IsBlockingChip), nameof(IsWarnings), nameof(IsAutoFixable), nameof(IsIgnored))]
    private IssueChip _chip;

    /// <summary>The whole project rather than the arrangement on screen.</summary>
    [ObservableProperty][NotifyPropertyChangedFor(nameof(IsArrangement))] private bool _isProject;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCurrent), nameof(CurrentRow), nameof(CurrentProject), nameof(IsCurrentBlocking), nameof(Where), nameof(HasArrangementCurrent),
        nameof(HasProjectCurrent), nameof(CanGiveReason))]
    private IssuesV3Line? _current;

    /// <summary>
    ///     Whether the area is on screen (the Issues tab with a v2 layout). Only then does its first line go onto the
    ///     Issues tab's detail and fix menu: those are shared with the classic tab, which must not show a finding the
    ///     charter never picked.
    /// </summary>
    public bool IsShown
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            if (value && Current is { } current) Show(current);
        }
    }

    public bool IsAll => Chip == IssueChip.All;
    public bool IsBlockingChip => Chip == IssueChip.Blocking;
    public bool IsWarnings => Chip == IssueChip.Warnings;
    public bool IsAutoFixable => Chip == IssueChip.AutoFixable;
    public bool IsIgnored => Chip == IssueChip.Ignored;
    public bool IsArrangement => !IsProject;

    public bool HasCurrent => Current is not null;

    /// <summary>The reason box shows for a warning that can be ignored and is not yet.</summary>
    public bool CanGiveReason => CurrentRow is { HasIgnore: true, IsIgnored: false };
    public IssueListRow? CurrentRow => Current?.Row;
    public ProjectFindingRow? CurrentProject => Current?.Project;
    public bool HasArrangementCurrent => CurrentRow is not null;
    public bool HasProjectCurrent => CurrentProject is not null;
    public bool IsCurrentBlocking => Current?.IsBlocking == true;

    public bool HasLines => Lines.Any(l => l.IsFinding);

    /// <summary>The head's count: every finding in the scope.</summary>
    public int Total { get; private set; }

    public int BlockingCount { get; private set; }

    public bool IsExportBlocked => BlockingCount > 0;

    public string AllCaption => _localization.Format("InspectorV3_Issues_All", Total);

    /// <summary>"Ignored 6": how many findings of the arrangement are ignored, so they never just vanish.</summary>
    public string IgnoredCaption => IgnoredCount > 0
        ? _localization.Format("InspectorV3_Issues_IgnoredChip", IgnoredCount)
        : _localization["InspectorV3_Issues_Ignored"];

    public int IgnoredCount => _issues.IgnoredIssueCount;
    public string BlockingCaption => _localization.Format("InspectorV3_Issues_BlockingChip", BlockingCount);

    public string BlockedText => _localization.Plural("InspectorV3_Issues_BlockOne", "InspectorV3_Issues_BlockMany", BlockingCount);

    /// <summary>The arrangement tab's caption: the arrangement on screen.</summary>
    public string ArrangementName => _state.ActiveArrangement?.Name ?? "";

    /// <summary>
    ///     The detail's second line: where the finding is. A finding on a sound says which one, as the design does:
    ///     "Sound 10 of 240 · chord Am · arrangement Lead"; any other finding gives its time.
    /// </summary>
    public string Where => Current switch
    {
        { Row: { } row } => SoundWhere(row.Issue) ?? WhereOf(row.Stamp, ArrangementName),
        { Project: { } project } => WhereOf(project.Stamp, project.ArrangementName),
        _ => ""
    };

    /// <summary>The sound's place among its level's notes and chords (by time) and what it is, or null when the finding is on no sound.</summary>
    private string? SoundWhere(ArrangementIssue issue)
    {
        if (_state.ActiveArrangement is not { } arrangement) return null;
        var sound = issue.Chord ?? (ITimedElement?)issue.Note;
        if (sound is null) return null;
        var level = arrangement.Levels.FirstOrDefault(l => issue.Chord is { } c ? l.Chords.Contains(c) : l.Notes.Contains(issue.Note!));
        if (level is null) return null;
        var position = SoundQueueViewModel.PositionOf(sound);
        var before = level.Notes.Count(n => n.Position < position) + level.Chords.Count(c => c.Position < position);
        var total = level.Notes.Count + level.Chords.Count;
        var kind = issue.Chord is { } chord
            ? arrangement.FindChordTemplate(chord.TemplateId) is { Name.Length: > 0 } template
                ? _localization.Format("InspectorV3_Issues_WhereChord", template.Name)
                : _localization["InspectorV3_Issues_WhereChordUnnamed"]
            : _localization["InspectorV3_Issues_WhereNote"];
        return _localization.Format("InspectorV3_Issues_WhereSound", before + 1, total, kind, ArrangementName);
    }

    private string WhereOf(string stamp, string arrangement) => stamp.Length > 0
        ? _localization.Format("InspectorV3_Issues_Where", stamp, arrangement)
        : _localization.Format("InspectorV3_Issues_WhereArrangement", arrangement);

    partial void OnChipChanged(IssueChip value)
    {
        // The ignored findings are listed only while the Issues tab shows them; the chip shows them and puts the
        // tab back as it found it when another chip is picked.
        if (value == IssueChip.Ignored && !_issues.ShowIgnoredIssues)
        {
            _showedIgnored = true;
            _issues.ShowIgnoredIssues = true;
        }
        else if (value != IssueChip.Ignored && _showedIgnored)
        {
            _showedIgnored = false;
            _issues.ShowIgnoredIssues = false;
        }

        Rebuild();
    }

    partial void OnIsProjectChanged(bool value)
    {
        if (value && !_readiness.HasExportCheckRun) _readiness.CheckExportReadiness();
        Rebuild();
    }

    partial void OnCurrentChanged(IssuesV3Line? oldValue, IssuesV3Line? newValue)
    {
        oldValue?.IsCurrent = false;
        newValue?.IsCurrent = true;
    }

    private void OnListChanged(object? sender, NotifyCollectionChangedEventArgs e) => Rebuild();

    private void OnIssuesChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(InspectorIssuesViewModel.IgnoredIssueCount)) return;
        OnPropertyChanged(nameof(IgnoredCount));
        OnPropertyChanged(nameof(IgnoredCaption));
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ProjectState.ActiveArrangement)) OnPropertyChanged(nameof(ArrangementName));
    }

    /// <summary>Re-reads the scope's findings through the chip; the current line stays where its finding still is.</summary>
    public void Rebuild()
    {
        var all = IsProject ? ProjectLines() : ArrangementLines();
        Total = IsProject ? all.Count : _issues.IssueCount;
        BlockingCount = all.Count(l => l.IsBlocking);
        // A code that is not in the scope cannot stay picked: the list would be empty with no chip to undo it.
        if (CodeFilter.Length > 0 && !all.Any(l => l.IsFinding && l.Code == CodeFilter))
        {
            ResetCodeFilter();
        }

        var shown = all.Where(Passes).ToList();
        var keep = Current;
        Lines.Clear();
        var blocking = shown.Where(l => l.IsBlocking).ToList();
        var warnings = shown.Where(l => !l.IsBlocking).ToList();
        if (blocking.Count > 0) Lines.Add(IssuesV3Line.HeadingOf(_localization["InspectorV3_Issues_HeadBlocking"]));
        foreach (var line in blocking) Lines.Add(line);
        if (warnings.Count > 0) Lines.Add(IssuesV3Line.HeadingOf(_localization["InspectorV3_Issues_HeadWarnings"]));
        foreach (var line in warnings) Lines.Add(line);
        Current = Lines.FirstOrDefault(l => keep is not null && l.IsFinding && Same(l, keep)) ?? Lines.FirstOrDefault(l => l.IsFinding);
        if (IsShown && Current is { } current && !ReferenceEquals(current, keep)) Show(current);
        OnPropertyChanged(nameof(HasLines));
        OnPropertyChanged(nameof(Total));
        OnPropertyChanged(nameof(BlockingCount));
        OnPropertyChanged(nameof(IsExportBlocked));
        OnPropertyChanged(nameof(AllCaption));
        OnPropertyChanged(nameof(IgnoredCaption));
        OnPropertyChanged(nameof(BlockingCaption));
        OnPropertyChanged(nameof(BlockedText));
        RebuildSummary();
    }

    private static bool Same(IssuesV3Line a, IssuesV3Line b) =>
        a.Row is { } row ? b.Row is { } other && ReferenceEquals(row.Issue, other.Issue)
        : a.Project is { } project && b.Project is { } was && ReferenceEquals(project.Finding, was.Finding);

    /// <summary>
    ///     The arrangement's findings. A finding blocks the export when its code is one the export refuses
    ///     (<see cref="InspectorIssueFieldMap.BlocksExport" />, the rule Export readiness counts by), or when the last
    ///     whole-project check found it as an error; the check alone would call everything a warning until it is run.
    /// </summary>
    private List<IssuesV3Line> ArrangementLines()
    {
        var blocks = _readiness.ProjectFindings;
        return
        [
            .. _issues.Rows.Items.Where(r => !r.IsMember)
                .Select(r => IssuesV3Line.Of(r, InspectorIssueFieldMap.BlocksExport(r.Issue.Type) || blocks.Blocks(r.Issue), IgnoredByOf(r)))
        ];
    }

    /// <summary>Who ignored the row's finding and when, as the project stored it; empty when it is not ignored.</summary>
    private string IgnoredByOf(IssueListRow row)
    {
        if (!row.IsIgnored || FindingIgnores.Stored(row.Issue, _state.ActiveProject) is not { } entry) return "";
        var who = _localization[entry.By switch
        {
            IgnoredFindingSource.Charter => "InspectorV3_Issues_IgnoredByCharter",
            IgnoredFindingSource.Mcp => "InspectorV3_Issues_IgnoredByMcp",
            _ => "InspectorV3_Issues_IgnoredByUnknown"
        }];
        var line = entry.At is { } at ? $"{who} · {at.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)}" : who;
        return entry.Reason.Length == 0 ? line : $"{line}\n{_localization.Format("InspectorV3_Issues_IgnoreReasonShown", entry.Reason)}";
    }

    private List<IssuesV3Line> ProjectLines() => [.. _readiness.ProjectFindings.Items.Select(IssuesV3Line.Of)];

    private bool Passes(IssuesV3Line line) => (CodeFilter.Length == 0 || line.Code == CodeFilter) && Chip switch
    {
        IssueChip.Blocking => line.IsBlocking,
        IssueChip.Warnings => !line.IsBlocking,
        IssueChip.AutoFixable => line.Row?.HasFix == true || line.Project?.Finding.Fix is { } fix && fix != ExportFixKind.None,
        IssueChip.Ignored => line.Row?.IsIgnored == true,
        _ => line.Row?.IsIgnored != true
    };

    /// <summary>Puts a line's finding on the detail: the Issues tab's jump fills its fix menu (and seeks there).</summary>
    private void Show(IssuesV3Line line)
    {
        if (line.Row is { } row) _issues.Offer(row.Issue);
        else if (line.Project is { } project) _readiness.ProjectFindings.Selected = project;
    }

    [RelayCommand]
    private void Select(IssuesV3Line? line)
    {
        if (line is not { IsFinding: true }) return;
        Current = line;
        if (line.Row is { } row) _issues.JumpToIssue(row.Issue);
        else Show(line);
    }

    /// <summary>The detail's jump: to the current finding's place.</summary>
    [RelayCommand]
    private void Jump()
    {
        if (Current?.Row is { } row) _issues.JumpToIssue(row.Issue);
        else if (Current?.Project is not null && ProjectFindings.JumpCommand.CanExecute(null)) ProjectFindings.JumpCommand.Execute(null);
    }

    /// <summary>Check export: the whole-project check, run now; the list shows its findings.</summary>
    public void CheckExport()
    {
        _readiness.CheckExportReadiness();
        IsProject = true;
    }

    [RelayCommand]
    private void Refresh()
    {
        _issues.RefreshIssues();
        if (IsProject) _readiness.CheckExportReadiness();
    }
}
