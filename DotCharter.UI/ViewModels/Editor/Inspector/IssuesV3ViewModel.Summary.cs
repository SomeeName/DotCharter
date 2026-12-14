using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DotCharter.Services.Editing.Quality;

namespace DotCharter.UI.ViewModels.Editor.Inspector;

/// <summary>
///     The Issues area's summary: how many findings each code has and how many each song section holds, each with one
///     sample spot. The counts are <see cref="FindingSummary" />'s, the very ones <c>get_findings</c> with <c>summary</c>
///     gives over MCP. A code chip filters the list to that code; a sample spot jumps to it. Folded by default so the list
///     keeps its room; nothing is counted while it is folded.
/// </summary>
public sealed partial class IssuesV3ViewModel
{
    /// <summary>The code the list is filtered to ("" shows every code).</summary>
    [ObservableProperty] private string _codeFilter = "";

    [ObservableProperty] private bool _isSummaryOpen;

    private bool _rebuilding;

    public ObservableCollection<IssuesSummaryChip> SummaryChips { get; } = [];
    public ObservableCollection<IssuesSummarySection> SummarySections { get; } = [];

    public bool HasSummary => SummaryChips.Count > 0;
    public bool HasSummarySections => SummarySections.Count > 0;

    /// <summary>"Without a time: 3", or empty when every finding has a time.</summary>
    public string SummaryUntimed { get; private set; } = "";

    public bool HasSummaryUntimed => SummaryUntimed.Length > 0;

    public string SummaryCaption => _localization["InspectorV3_Issues_Summary"];

    partial void OnCodeFilterChanged(string value)
    {
        foreach (var chip in SummaryChips) chip.IsOn = chip.Code == value;
        if (!_rebuilding) Rebuild();
    }

    // Clears the filter inside a rebuild (the property's own change would rebuild again).
    private void ResetCodeFilter()
    {
        _rebuilding = true;
        CodeFilter = "";
        _rebuilding = false;
    }

    partial void OnIsSummaryOpenChanged(bool value) => RebuildSummary();

    /// <summary>A chip's click: the list shows only that code; the same chip again shows every code.</summary>
    [RelayCommand]
    private void PickCode(IssuesSummaryChip? chip)
    {
        if (chip is not null) CodeFilter = CodeFilter == chip.Code ? "" : chip.Code;
    }

    /// <summary>A sample spot's click: the finding's place.</summary>
    [RelayCommand]
    private void JumpToSpot(object? spot)
    {
        if (spot is ArrangementIssue issue)
        {
            _issues.JumpToIssue(issue);
        }
        else if (spot is ProjectFindingRow project)
        {
            _readiness.ProjectFindings.Selected = project;
            if (ProjectFindings.JumpCommand.CanExecute(null)) ProjectFindings.JumpCommand.Execute(null);
        }
    }

    // The summary's findings: the arrangement's own list (every finding, not a group's first), or the project check's.
    private List<SummaryFinding> SummaryFindings()
    {
        var beats = _state.Beats;
        var grid = beats.Count >= 2;
        FractionalPosition? PositionOf(double? ms) => grid && ms is { } time && double.IsFinite(time) ? TimelineMath.PositionFromMs(time, beats) : null;
        if (IsProject)
        {
            return [.. _readiness.ProjectFindings.Items.Select(r =>
                new SummaryFinding(r.Finding.Code, false, r.Stamp.Length > 0 ? r.Stamp : null, r.Finding.TimeMs, PositionOf(r.Finding.TimeMs), r))];
        }

        return [.. _issues.Items.Select(i =>
            new SummaryFinding(i.Code, false, i.TimeMs is { } ms ? ChartPositionLabel.Format(beats, ms) : null, i.TimeMs, PositionOf(i.TimeMs), i))];
    }

    private void RebuildSummary()
    {
        SummaryChips.Clear();
        SummarySections.Clear();
        SummaryUntimed = "";
        if (IsSummaryOpen)
        {
            var found = SummaryFindings();
            var sections = IsProject || _state.ActiveArrangement is not { } arrangement
                ? []
                : arrangement.EventPoints.Where(e => e.Section.Length > 0).Select(e => (e.Position, e.Section, "")).ToList();
            var summary = FindingSummary.Build(found, sections);
            foreach (var code in summary.ByCode.Where(c => c.Count > 0))
            {
                SummaryChips.Add(new IssuesSummaryChip(code.Code, code.Count, $"{code.Code} {_localization.Format("Issues_Row_GroupCount", code.Count)}",
                    WithSpot(_localization.Format("InspectorV3_Issues_SummaryFilterTip", code.Code), Spelled(code.First)), code.First?.Source, Spelled(code.First))
                { IsOn = code.Code == CodeFilter });
            }

            if (!IsProject)
            {
                foreach (var section in summary.BySection.Where(s => s.Count > 0))
                {
                    SummarySections.Add(new IssuesSummarySection(SectionName(section), section.Count.ToString(), string.Join(", ",
                        section.Codes.Select(c => $"{c.Key} {_localization.Format("Issues_Row_GroupCount", c.Value)}")), section.First?.Source, Spelled(section.First)));
                }
            }

            if (summary.Untimed > 0) SummaryUntimed = _localization.Format("InspectorV3_Issues_SummaryUntimed", summary.Untimed);
        }

        OnPropertyChanged(nameof(HasSummary));
        OnPropertyChanged(nameof(HasSummarySections));
        OnPropertyChanged(nameof(SummaryUntimed));
        OnPropertyChanged(nameof(HasSummaryUntimed));
    }

    private string SectionName(SectionSummary section) => section.Section.Length == 0
        ? _localization["InspectorV3_Issues_SummaryBeforeFirst"]
        : section.Iteration > 1 ? $"{section.Section} {section.Iteration}" : section.Section;

    private static string WithSpot(string tip, string spot) => spot.Length > 0 ? tip + "\n" + spot : tip;

    private string Spelled(SummarySpot? spot) => spot?.At is { Length: > 0 } at ? _localization.Format("InspectorV3_Issues_SummarySpot", at) : "";
}
