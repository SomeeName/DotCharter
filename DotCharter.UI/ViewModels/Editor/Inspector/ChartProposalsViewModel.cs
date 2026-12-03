using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Presentation.Dialogs;
using DotCharter.Services.Editing.Proposals;
using DotCharter.Tone.Diagnostics;
using DotCharter.Tone.UI.ViewModels.Shell;

namespace DotCharter.UI.ViewModels.Editor.Inspector;

/// <summary>
///     The "AI proposals" block at the top of the Issues tab: the proposals an AI app sent that wait
///     in <see cref="ChartProposalHost" /> for the charter. One row each (client, kind, measures, how many
///     changes) with Apply, which writes it as ONE undo step, and Reject. A click on a row goes to its span
///     and marks what it would change (<see cref="ChartEditorViewModel.PublishReviewHighlight" />). A stale
///     row says why and offers Reject only. When a proposal arrives the status bar says so.
///     <para>
///         A tone proposal is a row like the others, with what changes spelled out. It has no place in the chart, so a
///         click moves nothing. While the Tone Designer is open it may hold a tone key that is typed but not yet written,
///         and a change from outside would drop it: Apply is refused then, and the proposal keeps waiting.
///     </para>
///     <para>
///         The host raises <see cref="ChartProposalHost.Changed" /> on the thread that changed it (the MCP
///         server's, for a new proposal), so the rows are rebuilt on the UI thread. The block is empty, and
///         the view takes no space, while nothing waits.
///     </para>
/// </summary>
public sealed partial class ChartProposalsViewModel : ViewModelBase, IDisposable
{
    private readonly ChartProposalHost _host;
    private readonly ProjectState _projectState;
    private readonly ChartEditorViewModel _chartEditor;
    private readonly IHistoryService _history;
    private readonly ILocalizationService _localization;
    private readonly IUiDispatcher _ui;
    private readonly IDialogs _dialogs;
    private readonly HashSet<string> _announced = new(StringComparer.Ordinal);
    private string? _reviewing;
    private int _openToneDesigners;
    private bool _disposed;
    private bool _recheckPosted;

    /// <summary>True while at least one proposal waits; the block shows only then.</summary>
    [ObservableProperty] private bool _hasRows;

    /// <summary>The block's heading, with the count.</summary>
    [ObservableProperty] private string _title = "";

    public ChartProposalsViewModel(ChartProposalHost host, ProjectState projectState, ChartEditorViewModel chartEditor,
        IHistoryService history, ILocalizationService localization, IUiDispatcher ui, IDialogs dialogs)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _projectState = projectState ?? throw new ArgumentNullException(nameof(projectState));
        _chartEditor = chartEditor ?? throw new ArgumentNullException(nameof(chartEditor));
        _history = history ?? throw new ArgumentNullException(nameof(history));
        _localization = localization ?? throw new ArgumentNullException(nameof(localization));
        _ui = ui ?? throw new ArgumentNullException(nameof(ui));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        // The rows carry these, and each row's buttons bind them (ChartProposalsView.axaml).
        ReviewCommand = new RelayCommand<ChartProposalRow>(Review);
        ApplyCommand = new RelayCommand<ChartProposalRow>(Apply);
        RejectCommand = new RelayCommand<ChartProposalRow>(Reject);
        _host.Changed += OnHostChanged;
        _dialogs.Changed += OnDialogChanged;
        _history.HistoryChanged += OnHistoryChanged;
        if (_localization is INotifyPropertyChanged language) language.PropertyChanged += OnLanguageChanged;
        Refresh();
    }

    /// <summary>Goes to a row's span and marks what Apply would change.</summary>
    public IRelayCommand<ChartProposalRow> ReviewCommand { get; }

    /// <summary>Writes a row's proposal as one undo step.</summary>
    public IRelayCommand<ChartProposalRow> ApplyCommand { get; }

    /// <summary>Throws a row's proposal away.</summary>
    public IRelayCommand<ChartProposalRow> RejectCommand { get; }

    /// <summary>The held and stale proposals, oldest first.</summary>
    public ObservableCollection<ChartProposalRow> Rows { get; } = [];

    /// <summary>Rebuilds the rows from the host; announces a proposal that arrived since the last time.</summary>
    public void Refresh()
    {
        if (_disposed) return;
        var waiting = _host.List().Where(p => p.Status is ChartProposalStatus.Held or ChartProposalStatus.Stale).ToList();
        Rows.Clear();
        foreach (var proposal in waiting) Rows.Add(RowFor(proposal));
        HasRows = Rows.Count > 0;
        Title = _localization.Format("Proposals_Title", Rows.Count);
        Announce(waiting);
        if (_reviewing is { } id && !waiting.Any(p => p.Id == id && p.Status == ChartProposalStatus.Held)) ClearReview();
    }

    /// <summary>Goes to the proposal's span and marks what Apply would change.</summary>
    private void Review(ChartProposalRow? row)
    {
        if (row is null || _projectState.ActiveProject is not { } project) return;
        var proposal = row.Proposal;
        if (proposal.Kind.IsTone())
        {
            if (_reviewing is not null) ClearReview();
            return;
        }

        if (!TryResolve(project, proposal, out var arrangement, out var level)) return;
        if (!ReferenceEquals(_projectState.ActiveArrangement, arrangement)) _projectState.ActiveArrangement = arrangement;
        if (!ReferenceEquals(_projectState.ActiveLevel, level)) _projectState.ActiveLevel = level;
        var marks = _host.Marks(proposal.Id, project);
        _reviewing = marks.Count > 0 ? proposal.Id : null;
        _chartEditor.PublishReviewHighlight(Highlight(arrangement!, level!, marks));
        if (project.Beats.Count > 0) _chartEditor.ExecuteSeek(TimelineMath.CalculateTimeMs(proposal.Start, project.Beats));
    }

    /// <summary>Writes the proposal to the chart as one undo step, or turns it stale when the chart moved on.</summary>
    private void Apply(ChartProposalRow? row)
    {
        if (row is null || row.IsStale || _projectState.ActiveProject is not { } project) return;
        if (row.Proposal.Kind.IsTone() && _openToneDesigners > 0)
        {
            _projectState.MainDisplayMessage = _localization["Proposals_Status_ToneDesignerOpen"];
            return;
        }

        if (_reviewing == row.Proposal.Id) ClearReview();
        var result = _host.Apply(row.Proposal.Id, project, _history);
        if (result == ChartProposalApplyResult.Applied)
            _projectState.MainDisplayMessage = _localization["Proposals_Status_Applied"];
        else if (result == ChartProposalApplyResult.Stale)
            _projectState.MainDisplayMessage = _localization["Proposals_Status_Stale"];
    }

    /// <summary>Throws the proposal away; the chart is not touched.</summary>
    private void Reject(ChartProposalRow? row)
    {
        if (row is null) return;
        if (_reviewing == row.Proposal.Id) ClearReview();
        _host.Reject(row.Proposal.Id);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _host.Changed -= OnHostChanged;
        _dialogs.Changed -= OnDialogChanged;
        _history.HistoryChanged -= OnHistoryChanged;
        if (_localization is INotifyPropertyChanged language) language.PropertyChanged -= OnLanguageChanged;
    }

    private void OnHostChanged(object? sender, EventArgs e)
    {
        if (_ui.CheckAccess()) Refresh();
        else _ui.Post(Refresh);
    }

    private void OnDialogChanged(object? sender, DialogChange change)
    {
        if (change.Contract == typeof(IToneDesignerScreen)) _openToneDesigners = Math.Max(0, _openToneDesigners + (change.IsOpen ? 1 : -1));
    }

    // The chart changed: mark the rows the edit made out of date (and the ones an undo made current again).
    // Nothing runs while no proposal is held, and a burst of edits posts one re-check.
    private void OnHistoryChanged()
    {
        if (_disposed || !HasRows || _recheckPosted) return;
        _recheckPosted = true;
        _ui.Post(Recheck);
    }

    private void Recheck()
    {
        _recheckPosted = false;
        if (_disposed || !HasRows) return;
        if (Rows.Any(r => r.Proposal.Status == ChartProposalStatus.Held && r.StaleText != StaleText(r.Proposal))) Refresh();
        if (_reviewing is { } id && Rows.FirstOrDefault(r => r.Proposal.Id == id) is { IsStale: true }) ClearReview();
    }

    private void OnLanguageChanged(object? sender, PropertyChangedEventArgs e) => _ui.Post(Refresh);

    private void ClearReview()
    {
        _reviewing = null;
        _chartEditor.PublishReviewHighlight(ChordUseHighlight.None);
    }

    // The status bar's one-line note for the newest proposal that was not there before.
    private void Announce(IReadOnlyList<ChartProposal> waiting)
    {
        ChartProposalRow? newest = null;
        foreach (var proposal in waiting.Where(p => _announced.Add(p.Id)))
            newest = Rows.FirstOrDefault(r => r.Proposal.Id == proposal.Id);
        if (newest is null || newest.IsStale) return;
        var key = newest.Proposal.Kind switch
        {
            ChartProposalKind.ToneSlots => "Proposals_Status_ToneSlotsArrived",
            var kind when kind.IsTone() => "Proposals_Status_ToneArrived",
            _ => "Proposals_Status_Arrived"
        };
        _projectState.MainDisplayMessage = _localization.Format(key, newest.Source, newest.KindText, newest.SpanText);
    }

    private ChartProposalRow RowFor(ChartProposal proposal) =>
        new(proposal, KindText(proposal.Kind), proposal.Tone?.Subject ?? SpanText(proposal),
            _localization.Plural("Proposals_Change", "Proposals_Changes", proposal.ChangeCount), StaleText(proposal),
            ReviewCommand, ApplyCommand, RejectCommand)
        {
            DetailText = proposal.Tone is { } tone ? ToneProposalText.Short(tone.Changes, _localization) : "",
            Tip = proposal.Tone is { } all ? ToneProposalText.Full(all.Changes, _localization) : _localization["Proposals_RowTip"]
        };

    private string KindText(ChartProposalKind kind) => _localization[kind switch
    {
        ChartProposalKind.Anchors => "Proposals_Kind_Anchors",
        ChartProposalKind.Fingering => "Proposals_Kind_Fingering",
        ChartProposalKind.ChordNames => "Proposals_Kind_ChordNames",
        ChartProposalKind.Structure => "Proposals_Kind_Structure",
        ChartProposalKind.ToneSlots => "Proposals_Kind_ToneSlots",
        _ => "Proposals_Kind_Tone"
    }];

    private string? StaleText(ChartProposal proposal)
    {
        var reason = proposal.Status == ChartProposalStatus.Stale
            ? proposal.StaleReason ?? ChartProposalHost.StaleChartChanged
            : _projectState.ActiveProject is { } project
                ? _host.OutOfDateReason(proposal.Id, project)
                : null;
        return reason is null ? null : _localization[reason switch
        {
            ChartProposalHost.StaleArrangementGone => "Proposals_Stale_ArrangementGone",
            ChartProposalHost.StaleNoChange => "Proposals_Stale_NoChange",
            ChartProposalHost.StaleToneChanged => "Proposals_Stale_ToneChanged",
            ChartProposalHost.StaleOtherProject => "Proposals_Stale_OtherProject",
            _ => "Proposals_Stale_ChartChanged"
        }];
    }

    // "m. 12–20": the measures the proposal spans. An anchor plan's end is exclusive (ChartSoundPlan.Contains),
    // so an end on a measure line belongs to the measure before it; the other kinds end on their last chord or marker.
    private string SpanText(ChartProposal proposal)
    {
        var beats = _projectState.ActiveProject?.Beats;
        if (beats is null || beats.Count == 0) return "";
        var first = MeasureOf(beats, proposal.Start.BeatId);
        var last = first;
        if (proposal.End is { } end)
        {
            var endBeat = proposal.Kind == ChartProposalKind.Anchors && end.Fraction.Numerator == 0 ? end.BeatId - 1 : end.BeatId;
            last = Math.Max(first, MeasureOf(beats, endBeat));
        }

        return last == first
            ? _localization.Format("Proposals_SpanOne", first)
            : _localization.Format("Proposals_Span", first, last);
    }

    /// <summary>The 1-based measure the beat <paramref name="beatIndex" /> falls in.</summary>
    internal static int MeasureOf(IList<BeatMarker> beats, int beatIndex)
    {
        var measure = beats.Count > 0 && !beats[0].IsMeasure ? 1 : 0;
        var last = Math.Min(beatIndex, beats.Count - 1);
        for (var i = 0; i <= last; i++)
        {
            if (beats[i].IsMeasure) measure++;
        }

        return Math.Max(1, measure);
    }

    private static ChordUseHighlight Highlight(Arrangement arrangement, ChartLevel level, ChartProposalMarks marks)
    {
        var structure = marks.Structure;
        if (structure.Count > 0)
        {
            return ChordUseHighlight.ForEvents(arrangement, structure.Sections, structure.Phrases, structure.Proposed,
                [.. structure.Anchors.Select(a => (a.Level, a.Anchor))]);
        }

        var sounds = marks.Sounds;
        return ChordUseHighlight.ForLevel(arrangement, level, sounds.Chords, sounds.HandShapes, sounds.RemovedAnchors,
            sounds.AddedAnchors);
    }

    private static bool TryResolve(ChartProject project, ChartProposal proposal, out Arrangement? arrangement,
        out ChartLevel? level)
    {
        arrangement = null;
        level = null;
        if (proposal.ArrangementIndex < 0 || proposal.ArrangementIndex >= project.Arrangements.Count) return false;
        var candidate = project.Arrangements[proposal.ArrangementIndex];
        if (!string.Equals(candidate.Name, proposal.ArrangementName, StringComparison.Ordinal)) return false;
        if (proposal.LevelIndex < 0 || proposal.LevelIndex >= candidate.Levels.Count) return false;
        arrangement = candidate;
        level = candidate.Levels[proposal.LevelIndex];
        return true;
    }
}

/// <summary>One waiting proposal in the review block, its texts already in the UI language.</summary>
public sealed class ChartProposalRow(
    ChartProposal proposal,
    string kindText,
    string spanText,
    string changesText,
    string? staleText,
    IRelayCommand<ChartProposalRow> review,
    IRelayCommand<ChartProposalRow> apply,
    IRelayCommand<ChartProposalRow> reject)
{
    public ChartProposal Proposal { get; } = proposal;

    /// <summary>The AI app that sent it, by the name it gave.</summary>
    public string Source => Proposal.Source;

    public string KindText { get; } = kindText;

    /// <summary>The measures, or the tone (for tone slots the arrangement) it is about.</summary>
    public string SpanText { get; } = spanText;

    public string ChangesText { get; } = changesText;

    /// <summary>What a tone proposal changes, shortened to the first few; empty for the others.</summary>
    public string DetailText { get; init; } = "";

    public bool HasDetail => DetailText.Length > 0;

    /// <summary>The row's tooltip: what a click does, or everything a tone proposal changes.</summary>
    public string Tip { get; init; } = "";

    /// <summary>"fingering · m. 3–5 · 8 changes".</summary>
    public string Summary => SpanText.Length == 0 ? $"{KindText} · {ChangesText}" : $"{KindText} · {SpanText} · {ChangesText}";

    /// <summary>Why it cannot be applied now; null while it is held.</summary>
    public string? StaleText { get; } = staleText;

    public bool IsStale => StaleText is not null;

    public bool CanApply => !IsStale;

    public IRelayCommand<ChartProposalRow> Review { get; } = review;

    public IRelayCommand<ChartProposalRow> Apply { get; } = apply;

    public IRelayCommand<ChartProposalRow> Reject { get; } = reject;
}
