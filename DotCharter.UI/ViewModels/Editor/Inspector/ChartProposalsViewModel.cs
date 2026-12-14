using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Mcp;
using DotCharter.Presentation.Contracts.Dialogs;
using DotCharter.Presentation.Dialogs;
using DotCharter.Presentation.Screens.Editor.Inspector;
using DotCharter.Services.Editing.Maintenance;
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
///     <para>
///         An applied proposal stays as a row while it can be reverted. Each one has Dismiss, and "Clear finished"
///         dismisses them all; dismissing only hides the row here, the host keeps the proposal and <c>list_proposals</c>
///         still reports it. An applied proposal whose places were edited since cannot be reverted now, so it is folded
///         away: a footer line counts those and shows them on request. The block can be folded to its heading, and a new
///         proposal opens it again.
///     </para>
/// </summary>
public sealed partial class ChartProposalsViewModel : ViewModelBase, IDisposable
{
    private readonly ChartProposalHost _host;
    private readonly ProposalPictureStrips _strips;
    private readonly ProjectState _projectState;
    private readonly ChartEditorViewModel _chartEditor;
    private readonly IHistoryService _history;
    private readonly ILocalizationService _localization;
    private readonly IUiDispatcher _ui;
    private readonly IDialogs _dialogs;
    private readonly IProjectSilencePadding _padding;
    private readonly IProjectMediaCommands _media;
    private readonly HashSet<string> _announced = new(StringComparer.Ordinal);
    private readonly HashSet<string> _dismissed = new(StringComparer.Ordinal);
    private List<ChartProposal> _folded = [];
    private string? _reviewing;
    private int _openToneDesigners;
    private bool _disposed;
    private bool _recheckPosted;

    /// <summary>True while at least one proposal waits; the block shows only then.</summary>
    [ObservableProperty] private bool _hasRows;

    /// <summary>The block's heading, with the count.</summary>
    [ObservableProperty] private string _title = "";

    /// <summary>True while two or more proposals could be applied, so "Apply all" shows.</summary>
    [ObservableProperty] private bool _canApplyAll;

    /// <summary>
    ///     The charter's optional one-line reason, sent with the next Reject or Revert and then cleared; the AI app reads
    ///     it in <c>list_proposals</c>.
    /// </summary>
    [ObservableProperty] private string _reason = "";

    /// <summary>False while the charter folded the block to its heading; a newly arrived proposal opens it again.</summary>
    [ObservableProperty] private bool _isExpanded = true;

    /// <summary>True while the applied proposals that cannot be reverted now are shown as rows too.</summary>
    [ObservableProperty] private bool _showEditedSince;

    /// <summary>True while at least one applied proposal (shown or folded away) could be dismissed: "Clear finished" shows.</summary>
    [ObservableProperty] private bool _hasFinished;

    /// <summary>True while some applied proposals cannot be reverted now: the footer line that shows or hides them is there.</summary>
    [ObservableProperty] private bool _hasEditedSince;

    /// <summary>The footer line's text: how many are folded away, or that a click hides them again.</summary>
    [ObservableProperty] private string _editedSinceText = "";

    /// <summary>The row whose detail shows under (or beside) the list: its summary, its buttons and its change list.</summary>
    [ObservableProperty] private ChartProposalRow? _selectedRow;

    /// <summary>True while the selected row's whole change list shows ("Show all N").</summary>
    [ObservableProperty] private bool _showAllChanges;

    public ChartProposalsViewModel(ChartProposalHost host, ProjectState projectState, ChartEditorViewModel chartEditor,
        IHistoryService history, ILocalizationService localization, IUiDispatcher ui, IDialogs dialogs, IProjectSilencePadding padding,
        IProjectMediaCommands media, ProposalPictures? pictures = null)
    {
        _strips = new ProposalPictureStrips(pictures, localization, () => projectState.ActiveProject);
        _media = media ?? throw new ArgumentNullException(nameof(media));
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _projectState = projectState ?? throw new ArgumentNullException(nameof(projectState));
        _chartEditor = chartEditor ?? throw new ArgumentNullException(nameof(chartEditor));
        _history = history ?? throw new ArgumentNullException(nameof(history));
        _localization = localization ?? throw new ArgumentNullException(nameof(localization));
        _ui = ui ?? throw new ArgumentNullException(nameof(ui));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        _padding = padding ?? throw new ArgumentNullException(nameof(padding));
        // The rows carry these, and each row's buttons bind them (ChartProposalsView.axaml).
        ReviewCommand = new RelayCommand<ChartProposalRow>(Review);
        ApplyCommand = new AsyncRelayCommand<ChartProposalRow>(ApplyAsync);
        ApplyAllCommand = new AsyncRelayCommand(ApplyAllAsync);
        RejectCommand = new RelayCommand<ChartProposalRow>(Reject);
        ToggleStepsCommand = new RelayCommand<ChartProposalRow>(ToggleSteps);
        TogglePicturesCommand = new RelayCommand<ChartProposalRow>(TogglePictures);
        ApplySelectedCommand = new RelayCommand<ChartProposalRow>(ApplySelected);
        RevertCommand = new AsyncRelayCommand<ChartProposalRow>(RevertAsync);
        DismissCommand = new RelayCommand<ChartProposalRow>(Dismiss);
        ClearFinishedCommand = new RelayCommand(ClearFinished);
        ToggleExpandedCommand = new RelayCommand(() => IsExpanded = !IsExpanded);
        ToggleEditedSinceCommand = new RelayCommand(() => ShowEditedSince = !ShowEditedSince);
        JumpCommand = new RelayCommand<ProposalLine>(Jump);
        ToggleAllChangesCommand = new RelayCommand(() => ShowAllChanges = !ShowAllChanges);
        _host.Changed += OnHostChanged;
        _dialogs.Changed += OnDialogChanged;
        _history.HistoryChanged += OnHistoryChanged;
        if (_localization is INotifyPropertyChanged language) language.PropertyChanged += OnLanguageChanged;
        Refresh();
    }

    /// <summary>Goes to a row's span and marks what Apply would change.</summary>
    public IRelayCommand<ChartProposalRow> ReviewCommand { get; }

    /// <summary>Writes a row's proposal as one undo step (a proposal that adds silence pads the audio first).</summary>
    public IAsyncRelayCommand<ChartProposalRow> ApplyCommand { get; }

    /// <summary>Applies every waiting proposal in order and stops at the first one that does not go in.</summary>
    public IAsyncRelayCommand ApplyAllCommand { get; }

    /// <summary>Throws a row's proposal away.</summary>
    public IRelayCommand<ChartProposalRow> RejectCommand { get; }

    /// <summary>Opens or closes a row's list of steps to tick.</summary>
    public IRelayCommand<ChartProposalRow> ToggleStepsCommand { get; }

    /// <summary>"Accept selected": applies only the ticked steps of the row.</summary>
    public IRelayCommand<ChartProposalRow> ApplySelectedCommand { get; }

    /// <summary>Takes back an applied row's proposal: exactly what it changed, as one undo step.</summary>
    public IAsyncRelayCommand<ChartProposalRow> RevertCommand { get; }

    /// <summary>Hides an applied row's proposal from the block; the host and <c>list_proposals</c> keep it.</summary>
    public IRelayCommand<ChartProposalRow> DismissCommand { get; }

    /// <summary>Dismisses every applied proposal, the folded-away ones included.</summary>
    public IRelayCommand ClearFinishedCommand { get; }

    /// <summary>Folds the block to its heading or opens it again.</summary>
    public IRelayCommand<ChartProposalRow> TogglePicturesCommand { get; }

    public IRelayCommand ToggleExpandedCommand { get; }

    /// <summary>Shows or hides the applied proposals that cannot be reverted now.</summary>
    public IRelayCommand ToggleEditedSinceCommand { get; }

    /// <summary>Goes to the measure of a summary or change line in the detail, as a finding's line does.</summary>
    public IRelayCommand<ProposalLine> JumpCommand { get; }

    /// <summary>Shows or hides the selected row's whole change list.</summary>
    public IRelayCommand ToggleAllChangesCommand { get; }

    /// <summary>
    ///     The held and stale proposals, oldest first, then the applied ones not dismissed that can still be reverted, and
    ///     (only while <see cref="ShowEditedSince" />) those that cannot be now.
    /// </summary>
    public ObservableCollection<ChartProposalRow> Rows { get; } = [];

    /// <summary>Rebuilds the rows from the host; announces a proposal that arrived since the last time.</summary>
    public void Refresh()
    {
        if (_disposed) return;
        var all = _host.List();
        var waiting = all.Where(p => p.Status is ChartProposalStatus.Held or ChartProposalStatus.Stale).ToList();
        var applied = Revertable(all).Where(p => !_dismissed.Contains(p.Id)).ToList();
        _folded = [.. applied.Where(p => !CanRevert(p))];
        var selected = SelectedRow?.Proposal.Id;
        Rows.Clear();
        foreach (var proposal in waiting) Rows.Add(RowFor(proposal));
        foreach (var proposal in applied.Where(p => ShowEditedSince || !_folded.Contains(p))) Rows.Add(RowFor(proposal));
        Select(Rows.FirstOrDefault(r => r.Proposal.Id == selected) ?? Rows.FirstOrDefault(r => r.IsWaiting) ?? Rows.FirstOrDefault());
        HasRows = Rows.Count > 0;
        CanApplyAll = Rows.Count(r => r.CanApply) > 1;
        HasFinished = applied.Count > 0;
        HasEditedSince = _folded.Count > 0;
        EditedSinceText = ShowEditedSince
            ? _localization["Proposals_HideEditedSince"]
            : _localization.Format("Proposals_ShowEditedSince", _folded.Count);
        Title = _localization.Format("Proposals_Title", waiting.Count);
        ForgetChoices(waiting);
        _strips.Forget(waiting);
        Announce(waiting);
        if (_reviewing is { } id && !waiting.Any(p => p.Id == id && p.Status == ChartProposalStatus.Held)) ClearReview();
    }

    /// <summary>Goes to the proposal's span and marks what Apply would change.</summary>
    private void Review(ChartProposalRow? row)
    {
        if (row is null || _projectState.ActiveProject is not { } project) return;
        Select(row);
        var proposal = row.Proposal;
        if (proposal.Kind.IsTone() || proposal.Kind.IsProjectWide())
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

    /// <summary>
    ///     Writes the proposal to the chart as one undo step, or turns it stale when the chart moved on. One that adds
    ///     silence first runs Tempo map ▸ Add silence, whose own status lines report the padding; when it fails, the
    ///     failure stays on the status line and the proposal keeps waiting.
    /// </summary>
    private async Task ApplyAsync(ChartProposalRow? row)
    {
        if (row is null || row.IsStale || _projectState.ActiveProject is not { } project) return;
        if (row.Proposal.Kind.IsTone() && _openToneDesigners > 0)
        {
            _projectState.MainDisplayMessage = _localization["Proposals_Status_ToneDesignerOpen"];
            return;
        }

        if (_reviewing == row.Proposal.Id) ClearReview();
        var result = await _host.ApplyAsync(row.Proposal.Id, project, _history, _padding, _media);
        if (result == ChartProposalApplyResult.Applied)
            _projectState.MainDisplayMessage = _localization["Proposals_Status_Applied"];
        else if (result == ChartProposalApplyResult.Stale)
            _projectState.MainDisplayMessage = _localization["Proposals_Status_Stale"];
        else if (result == ChartProposalApplyResult.BaseNotApplied)
            _projectState.MainDisplayMessage = _localization["Proposals_Stale_BaseWaiting"];
    }

    /// <summary>
    ///     "Apply all": the held proposals oldest first, each its own undo step, stopping at the first that does not go in
    ///     (it turns stale as with its own Apply, and the ones after it keep waiting). The status line says how many went
    ///     in and names the one it stopped at.
    /// </summary>
    private async Task ApplyAllAsync()
    {
        if (_projectState.ActiveProject is not { } project) return;
        if (_openToneDesigners > 0 && Rows.Any(r => r.CanApply && r.Proposal.Kind.IsTone()))
        {
            _projectState.MainDisplayMessage = _localization["Proposals_Status_ToneDesignerOpen"];
            return;
        }

        if (_reviewing is not null) ClearReview();
        var summaries = Rows.ToDictionary(r => r.Proposal.Id, r => r.Summary, StringComparer.Ordinal);
        var result = await _host.ApplyAllAsync(project, _history, _padding, _media);
        _projectState.MainDisplayMessage = result.StoppedAt is { } stopped
            ? _localization.Format("Proposals_Status_AppliedAllStopped", result.Applied.Count, summaries.GetValueOrDefault(stopped, stopped))
            : _localization.Format("Proposals_Status_AppliedAll", result.Applied.Count);
    }

    /// <summary>
    ///     Revert: the host checks that nothing in the places the proposal changed was edited since, holds the revert and
    ///     it is applied at once, because the charter asked for it here. A refusal says why on the status line.
    /// </summary>
    private async Task RevertAsync(ChartProposalRow? row)
    {
        if (row is null || !row.CanRevert || _projectState.ActiveProject is not { } project) return;
        var verdict = _host.ProposeRevert(project, row.Proposal.Source, row.Proposal.Id, Reason);
        var result = verdict.Proposal is { } revert
            ? await _host.ApplyAsync(revert.Id, project, _history, _padding, _media)
            : ChartProposalApplyResult.Stale;
        if (result == ChartProposalApplyResult.Applied) Reason = "";
        _projectState.MainDisplayMessage = _localization[result == ChartProposalApplyResult.Applied ? "Proposals_Status_Reverted" : "Proposals_Status_RevertRefused"];
    }

    /// <summary>Hides an applied row from the block. Nothing in the chart or the host changes.</summary>
    private void Dismiss(ChartProposalRow? row)
    {
        if (row is not { IsApplied: true }) return;
        _dismissed.Add(row.Proposal.Id);
        Refresh();
    }

    /// <summary>"Clear finished": dismisses every applied proposal, shown or folded away.</summary>
    private void ClearFinished()
    {
        foreach (var proposal in Revertable(_host.List())) _dismissed.Add(proposal.Id);
        Refresh();
    }

    partial void OnShowEditedSinceChanged(bool value) => Refresh();

    partial void OnShowAllChangesChanged(bool value) => OnPropertyChanged(nameof(IsChoosingSteps));

    // The detail follows the row; another proposal starts with its change list folded.
    private void Select(ChartProposalRow? row)
    {
        if (SelectedRow?.Proposal.Id != row?.Proposal.Id) ShowAllChanges = false;
        foreach (var each in Rows) each.IsSelected = ReferenceEquals(each, row);
        SelectedRow = row;
    }

    // A line of the detail: the proposal's own review first (its arrangement and marks), then the line's place.
    private void Jump(ProposalLine? line)
    {
        if (line?.At is not { } at || _projectState.ActiveProject is not { Beats.Count: > 0 } project) return;
        if (SelectedRow is { } row) Review(row);
        _chartEditor.ExecuteSeek(TimelineMath.CalculateTimeMs(at, project.Beats));
    }

    // The applied proposals that keep what they changed, not reverted yet, with no revert waiting; newest last.
    private static IEnumerable<ChartProposal> Revertable(IReadOnlyList<ChartProposal> all) =>
        all.Where(p => p is { Status: ChartProposalStatus.Applied, Applied: not null, RevertedBy: null } &&
            !all.Any(r => r.Revert?.Of == p.Id && r.Status is ChartProposalStatus.Held or ChartProposalStatus.Stale));

    /// <summary>Throws the proposal away with the reason typed, if any; the chart is not touched.</summary>
    private void Reject(ChartProposalRow? row)
    {
        if (row is null) return;
        if (_reviewing == row.Proposal.Id) ClearReview();
        if (_host.Reject(row.Proposal.Id, Reason, _projectState.ActiveProject)) Reason = "";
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
        if (!_disposed) KeepActiveArrangement();
        if (_disposed || !Watching || _recheckPosted) return;
        _recheckPosted = true;
        _ui.Post(Recheck);
    }

    // A deleteArrangement step (or an undo of an addArrangement one) can take away the arrangement the editor shows; the
    // menu's own delete picks a surviving one, so this does too: the first left.
    private void KeepActiveArrangement()
    {
        if (_projectState.ActiveProject is not { Arrangements: [var first, ..] } project) return;
        if (_chartEditor.ActiveArrangement is { } active && !project.Arrangements.Contains(active)) _chartEditor.SetActiveArrangement(first);
    }

    private void Recheck()
    {
        _recheckPosted = false;
        if (_disposed || !Watching) return;
        if (Rows.Any(r => r.Proposal.Status == ChartProposalStatus.Held && r.StaleText != StaleText(r.Proposal)) ||
            Rows.Any(r => r.IsApplied && r.CanRevert != CanRevert(r.Proposal)) ||
            _folded.Any(CanRevert))
        {
            Refresh();
        }
        if (_reviewing is { } id && Rows.FirstOrDefault(r => r.Proposal.Id == id) is { IsStale: true }) ClearReview();
    }

    // Rows to re-check after an edit: the shown ones, and the folded-away ones an undo can make revertable again.
    private bool Watching => HasRows || _folded.Count > 0;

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
        IsExpanded = true;
        var key = newest.Proposal.Kind switch
        {
            ChartProposalKind.ToneSlots => "Proposals_Status_ToneSlotsArrived",
            ChartProposalKind.Operations => "Proposals_Status_OperationsArrived",
            var kind when kind.IsTone() => "Proposals_Status_ToneArrived",
            _ => "Proposals_Status_Arrived"
        };
        _projectState.MainDisplayMessage = _localization.Format(key, newest.Source, newest.KindText, newest.SpanText);
    }

    private ChartProposalRow RowFor(ChartProposal proposal)
    {
        var beats = _projectState.ActiveProject?.Beats ?? [];
        var applied = proposal.Status == ChartProposalStatus.Applied;
        var changes = proposal switch
        {
            { Tone: { } tone } => [.. ToneProposalText.Full(tone.Changes, _localization).Split(Environment.NewLine).Select(t => new ProposalLine(t, null))],
            { Operations: { } steps } => ProposalSummary.StepLines(steps.Steps, _localization, beats, JumpCommand),
            _ => []
        };
        return new(proposal, KindText(proposal.Kind), proposal.Tone?.Subject ?? (proposal.Operations is null ? SpanText(proposal) : ""),
            _localization.Plural("Proposals_Change", "Proposals_Changes", proposal.Operations?.Steps.Count ?? proposal.ChangeCount), applied ? null : StaleText(proposal),
            ReviewCommand, ApplyCommand, RejectCommand)
        {
            DetailText = proposal switch
            {
                { Tone: { } tone } => ToneProposalText.Short(tone.Changes, _localization),
                { Operations: { } steps } => ChartOperationProposalText.Short(steps.Steps, _localization, beats),
                { Revert: { } revert } => _localization.Format("Proposals_RevertOf", revert.Of),
                _ => ""
            },
            Author = ProposalAuthor.Of(proposal.Source),
            WhenText = proposal.Created == default ? "" : proposal.Created.ToLocalTime().ToString("t", System.Globalization.CultureInfo.CurrentCulture),
            Groups = GroupLines(proposal, beats),
            Changes = changes,
            ShowAllText = _localization.Plural("Proposals_ShowAllOne", "Proposals_ShowAll", changes.Count),
            Tip = proposal switch
            {
                { Tone: { } tone } => ToneProposalText.Full(tone.Changes, _localization),
                { Operations: { } steps } => ChartOperationProposalText.Full(steps.Steps, _localization, beats),
                _ => _localization["Proposals_RowTip"]
            },
            IsApplied = applied,
            Choices = ChoicesFor(proposal, beats),
            Pictures = _strips.For(proposal),
            TogglePictures = TogglePicturesCommand,
            ToggleSteps = ToggleStepsCommand,
            ApplySelected = ApplySelectedCommand,
            CanRevert = applied && CanRevert(proposal),
            AppliedText = applied ? _localization[CanRevert(proposal) ? "Proposals_AppliedRevertable" : "Proposals_AppliedEditedSince"] : null,
            Revert = RevertCommand,
            Dismiss = DismissCommand
        };
    }

    private void TogglePictures(ChartProposalRow? row)
    {
        if (row?.Pictures is not { } strip) return;
        _ = strip.ToggleAsync();
        OnPropertyChanged(nameof(IsChoosingSteps));
    }

    private bool CanRevert(ChartProposal proposal) =>
        proposal.Applied is { } change && _projectState.ActiveProject is { } project && ChartProposalRevert.StillAsApplied(project, change);

    private string KindText(ChartProposalKind kind) => _localization[kind switch
    {
        ChartProposalKind.Anchors => "Proposals_Kind_Anchors",
        ChartProposalKind.Fingering => "Proposals_Kind_Fingering",
        ChartProposalKind.ChordNames => "Proposals_Kind_ChordNames",
        ChartProposalKind.Structure => "Proposals_Kind_Structure",
        ChartProposalKind.ToneSlots => "Proposals_Kind_ToneSlots",
        ChartProposalKind.Operations => "Proposals_Kind_Operations",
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
            _ when reason.StartsWith(ChartProposalHost.StaleBasePrefix, StringComparison.Ordinal) => "Proposals_Stale_BaseGone",
            _ when reason.StartsWith(ChartProposalHost.WaitingBasePrefix, StringComparison.Ordinal) => "Proposals_Stale_BaseWaiting",
            ChartProposalHost.StaleArrangementGone => "Proposals_Stale_ArrangementGone",
            ChartProposalHost.StaleNoChange => "Proposals_Stale_NoChange",
            ChartProposalHost.StaleToneChanged => "Proposals_Stale_ToneChanged",
            ChartProposalHost.StaleOtherProject => "Proposals_Stale_OtherProject",
            ChartProposalHost.StaleProjectChanged => "Proposals_Stale_ProjectChanged",
            ChartProposalHost.StaleAfterSilence => "Proposals_Stale_AfterSilence",
            _ => "Proposals_Stale_ChartChanged"
        }];
    }

    // "m. 12–20": the measures the proposal spans.
    private string SpanText(ChartProposal proposal) => Measures(proposal) switch
    {
        null => "",
        var (first, last) when last == first => _localization.Format("Proposals_SpanOne", first),
        var (first, last) => _localization.Format("Proposals_Span", first, last)
    };

    // An anchor plan's end is exclusive (ChartSoundPlan.Contains), so an end on a measure line belongs to the measure
    // before it; the other kinds end on their last chord or marker.
    private (int First, int Last)? Measures(ChartProposal proposal)
    {
        var beats = _projectState.ActiveProject?.Beats;
        if (beats is null || beats.Count == 0) return null;
        var first = ProposalSummary.MeasureOf(beats, proposal.Start.BeatId);
        if (proposal.End is not { } end) return (first, first);
        var endBeat = proposal.Kind == ChartProposalKind.Anchors && end.Fraction.Numerator == 0 ? end.BeatId - 1 : end.BeatId;
        return (first, Math.Max(first, ProposalSummary.MeasureOf(beats, endBeat)));
    }

    // The detail's summary: chart steps grouped by kind and measure; any other proposal is one line of its own kind.
    private IReadOnlyList<ProposalLine> GroupLines(ChartProposal proposal, IList<BeatMarker> beats)
    {
        if (proposal.Revert is { } revert) return [new ProposalLine(_localization.Format("Proposals_RevertOf", revert.Of), null)];
        if (proposal.Operations is { } steps)
            return ProposalSummary.Lines(ProposalSummary.Group(ProposalSummary.Changes(steps.Steps, beats)), _localization, JumpCommand);
        var at = proposal.Kind.IsTone() || proposal.Kind.IsProjectWide() ? (FractionalPosition?)null : proposal.Start;
        var span = at is null ? null : Measures(proposal);
        var group = new ProposalChangeGroup(ProposalSummary.KindOf(proposal.Kind), proposal.ChangeCount, span?.First, span?.Last, at);
        return ProposalSummary.Lines([group], _localization, JumpCommand);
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

/// <summary>One proposal in the review list, its texts already in the UI language; the selected one fills the detail.</summary>
public sealed partial class ChartProposalRow(
    ChartProposal proposal,
    string kindText,
    string spanText,
    string changesText,
    string? staleText,
    IRelayCommand<ChartProposalRow> review,
    IRelayCommand<ChartProposalRow> apply,
    IRelayCommand<ChartProposalRow> reject) : ObservableObject
{
    /// <summary>True for the row whose detail shows.</summary>
    [ObservableProperty] private bool _isSelected;

    public ChartProposal Proposal { get; } = proposal;

    /// <summary>The AI app that sent it, by the name it gave.</summary>
    public string Source => Proposal.Source;

    /// <summary>The app's own name for a known client id, else the id as it came (shown muted).</summary>
    public ProposalAuthor Author { get; init; } = ProposalAuthor.Of(proposal.Source);

    public bool IsRawAuthor => !Author.IsKnown;

    /// <summary>When it arrived, as a local time of day; empty when the host gave no time.</summary>
    public string WhenText { get; init; } = "";

    /// <summary>The readable summary: the changes grouped by kind, with the measures each group spans.</summary>
    public IReadOnlyList<ProposalLine> Groups { get; init; } = [];

    /// <summary>Every change on its own line, behind "Show all N".</summary>
    public IReadOnlyList<ProposalLine> Changes { get; init; } = [];

    public bool HasChanges => Changes.Count > 0;

    public string ShowAllText { get; init; } = "";

    /// <summary>True when Reject or Revert can send a reason: the reason box shows under the buttons.</summary>
    public bool TakesReason => IsWaiting || CanRevert;

    public string KindText { get; } = kindText;

    /// <summary>The measures, or the tone (for tone slots the arrangement) it is about.</summary>
    public string SpanText { get; } = spanText;

    public string ChangesText { get; } = changesText;

    /// <summary>The row's tooltip: what a click does, or everything a tone proposal changes.</summary>
    public string Tip { get; init; } = "";

    /// <summary>What a tone proposal changes, shortened to the first few; empty for the others.</summary>
    public string DetailText { get; init; } = "";

    public bool HasDetail => DetailText.Length > 0;

    /// <summary>"fingering · m. 3–5 · 8 changes".</summary>
    public string Summary => SpanText.Length == 0 ? $"{KindText} · {ChangesText}" : $"{KindText} · {SpanText} · {ChangesText}";

    /// <summary>Why it cannot be applied now; null while it is held.</summary>
    public string? StaleText { get; } = staleText;

    public bool IsStale => StaleText is not null;

    /// <summary>An applied proposal shown so it can be reverted; it has Revert, no Apply or Reject.</summary>
    public bool IsApplied { get; init; }

    /// <summary>True while it waits for the charter (held or stale): Reject shows.</summary>
    public bool IsWaiting => !IsApplied;

    /// <summary>True when an applied row can be reverted now; false once its places were edited since.</summary>
    public bool CanRevert { get; init; }

    /// <summary>An applied row's note: "Applied", or why it cannot be reverted now.</summary>
    public string? AppliedText { get; init; }

    public bool HasAppliedText => AppliedText is not null;

    public bool CanApply => !IsStale && !IsApplied;

    /// <summary>The steps to tick, for a held proposal of several chart steps; null for any other.</summary>
    public ProposalStepChoices? Choices { get; init; }

    /// <summary>True when the row offers "Choose steps".</summary>
    public bool CanChoose => Choices is not null && !IsStale;

    public IRelayCommand<ChartProposalRow>? ToggleSteps { get; init; }

    /// <summary>The before/after pictures strip of a held chart proposal; null for any other row.</summary>
    public ProposalPictureStrip? Pictures { get; init; }

    public IRelayCommand<ChartProposalRow>? TogglePictures { get; init; }

    public IRelayCommand<ChartProposalRow>? ApplySelected { get; init; }

    public IAsyncRelayCommand<ChartProposalRow>? Revert { get; init; }

    /// <summary>Hides an applied row from the block; shown only on applied rows, beside Revert.</summary>
    public IRelayCommand<ChartProposalRow>? Dismiss { get; init; }

    public IRelayCommand<ChartProposalRow> Review { get; } = review;

    public IRelayCommand<ChartProposalRow> Apply { get; } = apply;

    public IRelayCommand<ChartProposalRow> Reject { get; } = reject;
}
