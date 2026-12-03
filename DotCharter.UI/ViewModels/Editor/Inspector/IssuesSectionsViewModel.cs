using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace DotCharter.UI.ViewModels.Editor.Inspector;

/// <summary>The Issues tab's sections — the card the pager shows (design D).</summary>
public enum IssuesSection
{
    /// <summary>The active arrangement's findings, the selected finding's fixes and the all-clear state.</summary>
    Findings,

    /// <summary>The project's verdict, a row per arrangement and the export check.</summary>
    Project
}

/// <summary>
///     Which section of the Issues tab is on screen, and what each card's page button has to say. The
///     doors into the tab (the status rail, Tools ▸ Chart quality report, the Sound tab) open a section
///     through <see cref="Open" />.
/// </summary>
public sealed partial class IssuesSectionsViewModel : ObservableObject
{
    private readonly ExportReadinessViewModel _readiness;
    private IssuesSection _section;

    public IssuesSectionsViewModel(ExportReadinessViewModel readiness)
    {
        _readiness = readiness;
        readiness.ProjectArrangementSelected = () => Open(IssuesSection.Findings);
        readiness.PropertyChanged += (_, _) => OnPropertyChanged(nameof(ProjectNeedsAttention));
    }

    public IssuesSection Section => _section;

    public bool IsFindings => _section == IssuesSection.Findings;

    public bool IsProject => _section == IssuesSection.Project;

    /// <summary>The Whole project entry has something to say: a finding in some arrangement, a project that is not ready, or an export finding.</summary>
    public bool ProjectNeedsAttention => _readiness.ProjectNeedsAttention;

    /// <summary>Opens a section.</summary>
    public void Open(IssuesSection section)
    {
        _section = section;
        OnPropertyChanged(nameof(Section));
        OnPropertyChanged(nameof(IsFindings));
        OnPropertyChanged(nameof(IsProject));
    }

    /// <summary>
    ///     A click on a page button. Re-announces the flags even when the section did not change: a
    ///     click on the lit entry unchecks it locally, and its OneWay binding only re-reads on a
    ///     notification.
    /// </summary>
    [RelayCommand]
    private void Choose(IssuesSection section) => Open(section);
}
